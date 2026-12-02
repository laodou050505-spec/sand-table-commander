using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// MOBA 策略沙盘运行时视图：同步防御箭楼与主堡血量/拒马加固/坍塌废墟、塔顶巨弩转向与火焰弩箭弹道、
    /// 中央古战场战旗升降变色以及河道双战备补给营显隐。
    /// </summary>
    public class MobaArenaView : MonoBehaviour
    {
        [Serializable]
        public class StructVisual
        {
            public string id;
            public Transform root;
            public GameObject intactGroup, rubbleGroup, shieldDome;
            public Transform hpBarRoot, hpBarFill, turretPivot;
            public Renderer hpFillRenderer;
            public ParticleSystem hitBurst, destroyBurst;
            [HideInInspector] public float fillBaseScaleX = 1f;
        }

        [Serializable]
        public class RuneVisual
        {
            public string id;
            public Transform propGroup;
            public Vector3 restLocalPos;
        }

        class ActiveBolt
        {
            public GameObject go;
            public Vector3 from, to;
            public float age, duration;
        }

        public List<StructVisual> structures = new();
        public Renderer altarRingRenderer;
        public Transform altarBanner;
        public Renderer altarBannerRenderer;
        public float altarBannerBaseY = 0.036f;
        public float altarBannerTopY = 0.068f;
        public List<RuneVisual> runes = new();
        public Material beamOursMat, beamFoeMat;
        public Material boltWoodMat, boltSteelMat, boltFireMat;

        readonly Dictionary<string, StructVisual> byId = new();
        readonly List<ActiveBolt> bolts = new();
        MaterialPropertyBlock hpMpb;
        MaterialPropertyBlock altarMpb;
        float animTime;

        void Awake() => IndexStructures();

        void IndexStructures()
        {
            byId.Clear();
            foreach (var sv in structures)
            {
                if (sv == null || string.IsNullOrEmpty(sv.id)) continue;
                if (sv.hpBarFill && sv.fillBaseScaleX == 1f) sv.fillBaseScaleX = sv.hpBarFill.localScale.x;
                byId[sv.id] = sv;
            }
        }

        /// <summary>战局重置或截图收尾时还原全部箭楼/主堡/战旗高台/补给营初始完好状态。</summary>
        public void ResetArena()
        {
            if (byId.Count != structures.Count) IndexStructures();
            foreach (var b in bolts)
                if (b.go) DestroyImmediate(b.go);
            bolts.Clear();

            foreach (var sv in structures)
            {
                if (sv == null) continue;
                if (sv.intactGroup) sv.intactGroup.SetActive(true);
                if (sv.rubbleGroup) sv.rubbleGroup.SetActive(false);
                bool hasReinforce = sv.id != null && (sv.id.StartsWith("crystal") || sv.id.EndsWith("2"));
                if (sv.shieldDome) sv.shieldDome.SetActive(hasReinforce);
                if (sv.hpBarRoot) sv.hpBarRoot.gameObject.SetActive(false);
                SetBarVisual(sv, 1f);
            }
            UpdateAltarVisual(-1, 0.0);
            foreach (var rv in runes)
                if (rv != null && rv.propGroup) { rv.propGroup.gameObject.SetActive(true); rv.propGroup.localPosition = rv.restLocalPos; }
        }

        /// <summary>同步模拟层每帧事件：巨弩转向与火焰弩箭飞行、建筑受击坍塌、战旗升降与补给显隐。</summary>
        public void SyncFromSim(MobaState moba, List<BattleEvent> events, float dt)
        {
            if (moba == null) return;
            if (byId.Count != structures.Count) IndexStructures();
            animTime += dt;

            // 1) 更新并回收空中飞行的火焰巨弩箭
            for (int i = bolts.Count - 1; i >= 0; i--)
            {
                var ab = bolts[i];
                ab.age += dt;
                float u = ab.duration > 1e-4f ? ab.age / ab.duration : 1f;
                if (u >= 1f)
                {
                    if (ab.go) DestroyImmediate(ab.go);
                    bolts.RemoveAt(i);
                }
                else if (ab.go)
                {
                    UpdateBoltTransform(ab, u);
                }
            }

            if (events != null)
            {
                foreach (var e in events)
                {
                    if (e is TowerShotEvent ts)
                        SpawnBolt(ts);
                    else if (e is StructureHitEvent sh && byId.TryGetValue(sh.StructureId, out var sv))
                    {
                        if (sv.hitBurst && !sh.Destroyed) sv.hitBurst.Play();
                        if (sh.Destroyed && sv.destroyBurst) sv.destroyBurst.Play();
                    }
                }
            }

            ApplySnapshot(moba);
        }

        /// <summary>按实时模拟快照静帧同步外观（同样可供无头截图工具调用）。</summary>
        public void ApplySnapshot(MobaState moba)
        {
            if (moba == null) return;
            if (byId.Count != structures.Count) IndexStructures();

            foreach (var st in moba.Structures)
            {
                if (!byId.TryGetValue(st.Id, out var sv)) continue;
                bool alive = !st.Destroyed;
                if (sv.intactGroup) sv.intactGroup.SetActive(alive);
                if (sv.rubbleGroup) sv.rubbleGroup.SetActive(!alive);
                if (sv.shieldDome) sv.shieldDome.SetActive(alive && st.Shielded(moba));

                float ratio = st.MaxHp > 0 ? Mathf.Clamp01((float)(st.Hp / st.MaxHp)) : 0f;
                if (sv.hpBarRoot) sv.hpBarRoot.gameObject.SetActive(alive && ratio < 0.999f);
                SetBarVisual(sv, ratio);
            }

            UpdateAltarVisual(moba.Altar.Owner, moba.Altar.Progress);

            foreach (var r in moba.Runes)
            {
                foreach (var rv in runes)
                {
                    if (rv == null || rv.id != r.Id || !rv.propGroup) continue;
                    rv.propGroup.gameObject.SetActive(r.Active);
                    if (r.Active)
                    {
                        float sway = Mathf.Sin(animTime * 2.2f + (r.Id == "haste" ? 0f : 1.5f)) * 4f;
                        rv.propGroup.localPosition = rv.restLocalPos;
                        rv.propGroup.localRotation = Quaternion.Euler(0f, sway, 0f);
                    }
                }
            }
        }

        void SpawnBolt(TowerShotEvent ts)
        {
            var from = new Vector3(-(float)ts.FromX, (float)ts.FromY, (float)ts.FromZ) * BoardMap.Yard;
            var to = new Vector3(-(float)ts.ToX, (float)ts.ToY, (float)ts.ToZ) * BoardMap.Yard;
            var flat = to - from;
            float len = flat.magnitude;
            if (len < 1e-4f) return;

            // 让防御箭楼顶端的巨弩同步转向朝向目标
            if (!string.IsNullOrEmpty(ts.StructureId) && byId.TryGetValue(ts.StructureId, out var sv) && sv.turretPivot)
            {
                var xz = new Vector3(flat.x, 0f, flat.z);
                if (xz.sqrMagnitude > 1e-6f)
                    sv.turretPivot.localRotation = Quaternion.LookRotation(xz.normalized, Vector3.up);
                from = transform
                    ? transform.InverseTransformPoint(sv.turretPivot.position) + new Vector3(0f, 0.35f * BoardMap.Yard, 0f)
                    : sv.turretPivot.position + new Vector3(0f, 0.35f * BoardMap.Yard, 0f);
            }

            float Y = BoardMap.Yard;
            var root = new GameObject("MobaBallistaBolt");
            root.transform.SetParent(transform, false);

            // 实体中世纪火焰重弩箭（木杆 + 钢箭簇 + 烈焰箭芯 + 尾羽）
            Material mWood = boltWoodMat ? boltWoodMat : (ts.Team == 0 ? beamOursMat : beamFoeMat);
            Material mSteel = boltSteelMat ? boltSteelMat : mWood;
            Material mFire = boltFireMat ? boltFireMat : (ts.Team == 0 ? beamOursMat : beamFoeMat);
            Material mFeather = ts.Team == 0 ? beamOursMat : beamFoeMat;

            AddBoltPart(root.transform, "Shaft", PrimitiveType.Cylinder, mWood,
                new Vector3(0f, 0f, -0.45f * Y), new Vector3(0.26f * Y, 1.35f * Y, 0.26f * Y), Quaternion.Euler(90f, 0f, 0f));
            AddBoltPart(root.transform, "Head", PrimitiveType.Cube, mSteel,
                new Vector3(0f, 0f, 0.98f * Y), new Vector3(0.46f * Y, 0.24f * Y, 0.62f * Y), Quaternion.Euler(0f, 45f, 0f));
            AddBoltPart(root.transform, "FireTrail", PrimitiveType.Cube, mFire,
                new Vector3(0f, 0f, -1.25f * Y), new Vector3(0.38f * Y, 0.38f * Y, 2.05f * Y), Quaternion.Euler(0f, 0f, 45f));
            AddBoltPart(root.transform, "Fletch", PrimitiveType.Cube, mFeather,
                new Vector3(0f, 0f, -1.75f * Y), new Vector3(0.64f * Y, 0.14f * Y, 0.72f * Y), Quaternion.identity);

            var ab = new ActiveBolt { go = root, from = from, to = to, age = 0.095f, duration = 0.30f };
            UpdateBoltTransform(ab, ab.age / ab.duration);
            bolts.Add(ab);
        }

        static void AddBoltPart(Transform p, string n, PrimitiveType shape, Material mat, Vector3 lp, Vector3 ls, Quaternion lr)
        {
            var g = GameObject.CreatePrimitive(shape);
            var col = g.GetComponent<Collider>();
            if (col) DestroyImmediate(col);
            g.name = n;
            g.transform.SetParent(p, false);
            g.transform.localPosition = lp;
            g.transform.localScale = ls;
            g.transform.localRotation = lr;
            var r = g.GetComponent<MeshRenderer>();
            if (r)
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (mat) r.sharedMaterial = mat;
            }
        }

        static void UpdateBoltTransform(ActiveBolt ab, float u)
        {
            float t = Mathf.Clamp01(u);
            float tNext = Mathf.Clamp01(u + 0.06f);
            float arc = 1.15f * BoardMap.Yard;
            Vector3 p0 = Vector3.Lerp(ab.from, ab.to, t) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * arc);
            Vector3 p1 = Vector3.Lerp(ab.from, ab.to, tNext) + Vector3.up * (Mathf.Sin(tNext * Mathf.PI) * arc);
            ab.go.transform.localPosition = p0;
            Vector3 dir = (p1 - p0);
            if (dir.sqrMagnitude > 1e-8f) ab.go.transform.localRotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
        }

        void SetBarVisual(StructVisual sv, float ratio)
        {
            if (!sv.hpBarFill) return;
            if (sv.fillBaseScaleX <= 1e-6f) sv.fillBaseScaleX = sv.hpBarFill.localScale.x;
            float sx = Mathf.Max(0.0001f, sv.fillBaseScaleX * ratio);
            var s = sv.hpBarFill.localScale;
            sv.hpBarFill.localScale = new Vector3(sx, s.y, s.z);
            var lp = sv.hpBarFill.localPosition;
            sv.hpBarFill.localPosition = new Vector3(-(sv.fillBaseScaleX - sx) * 0.5f, lp.y, lp.z);

            if (sv.hpFillRenderer)
            {
                hpMpb ??= new MaterialPropertyBlock();
                sv.hpFillRenderer.GetPropertyBlock(hpMpb);
                Color col = ratio > 0.5f
                    ? Color.Lerp(new Color(0.95f, 0.78f, 0.16f), new Color(0.28f, 0.88f, 0.36f), (ratio - 0.5f) * 2f)
                    : Color.Lerp(new Color(0.92f, 0.22f, 0.18f), new Color(0.95f, 0.78f, 0.16f), ratio * 2f);
                hpMpb.SetColor("_BaseColor", col);
                sv.hpFillRenderer.SetPropertyBlock(hpMpb);
            }
        }

        void UpdateAltarVisual(int owner, double progress)
        {
            Color neutral = new Color(0.76f, 0.64f, 0.38f);
            Color blue = new Color(0.18f, 0.48f, 0.86f);
            Color red = new Color(0.78f, 0.20f, 0.16f);
            float absP = Mathf.Clamp01((float)Math.Abs(progress));
            Color col = owner == 0 ? blue
                      : owner == 1 ? red
                      : progress < 0 ? Color.Lerp(neutral, blue, absP)
                      : Color.Lerp(neutral, red, absP);

            if (altarRingRenderer)
            {
                altarMpb ??= new MaterialPropertyBlock();
                altarRingRenderer.GetPropertyBlock(altarMpb);
                altarMpb.SetColor("_BaseColor", col * 0.85f);
                altarMpb.SetColor("_EmissionColor", Color.black);
                altarRingRenderer.SetPropertyBlock(altarMpb);
            }
            if (altarBannerRenderer)
            {
                altarMpb ??= new MaterialPropertyBlock();
                altarBannerRenderer.GetPropertyBlock(altarMpb);
                altarMpb.SetColor("_BaseColor", col);
                altarMpb.SetColor("_ShadowColor", col * 0.42f);
                altarBannerRenderer.SetPropertyBlock(altarMpb);
            }
            if (altarBanner)
            {
                float hoist = owner >= 0 ? 1f : absP;
                var lp = altarBanner.localPosition;
                altarBanner.localPosition = new Vector3(lp.x, Mathf.Lerp(altarBannerBaseY, altarBannerTopY, hoist), lp.z);
            }
        }
    }
}
