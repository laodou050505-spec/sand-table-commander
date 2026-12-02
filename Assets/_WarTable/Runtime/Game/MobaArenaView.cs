using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// MOBA 策略沙盘运行时视图：同步防御外塔与主城水晶血量/护盾/坍塌废墟、塔炮能量光束、
    /// 中央战魂圣泉祭坛占领变色以及河道双神符刷新旋转。
    /// </summary>
    public class MobaArenaView : MonoBehaviour
    {
        [Serializable]
        public class StructVisual
        {
            public string id;
            public Transform root;
            public GameObject intactGroup, rubbleGroup, shieldDome;
            public Transform hpBarRoot, hpBarFill, crystalOrb;
            public Renderer hpFillRenderer;
            public ParticleSystem hitBurst, destroyBurst;
            [HideInInspector] public float fillBaseScaleX = 1f;
        }

        [Serializable]
        public class RuneVisual
        {
            public string id;
            public Transform orb;
            public Vector3 restLocalPos;
        }

        class ActiveBeam
        {
            public GameObject go;
            public float life;
        }

        public List<StructVisual> structures = new();
        public Renderer altarRingRenderer;
        public Transform altarCrystal;
        public List<RuneVisual> runes = new();
        public Material beamOursMat, beamFoeMat;

        readonly Dictionary<string, StructVisual> byId = new();
        readonly List<ActiveBeam> beams = new();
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

        /// <summary>战局重置或截图收尾时还原全部塔/水晶/祭坛/神符初始完好状态。</summary>
        public void ResetArena()
        {
            if (byId.Count != structures.Count) IndexStructures();
            foreach (var beam in beams)
                if (beam.go) DestroyImmediate(beam.go);
            beams.Clear();

            foreach (var sv in structures)
            {
                if (sv == null) continue;
                if (sv.intactGroup) sv.intactGroup.SetActive(true);
                if (sv.rubbleGroup) sv.rubbleGroup.SetActive(false);
                bool isCrys = sv.id != null && sv.id.StartsWith("crystal");
                if (sv.shieldDome) sv.shieldDome.SetActive(isCrys);
                if (sv.hpBarRoot) sv.hpBarRoot.gameObject.SetActive(false);
                SetBarVisual(sv, 1f);
            }
            UpdateAltarVisual(-1, 0.0);
            foreach (var rv in runes)
                if (rv != null && rv.orb) { rv.orb.gameObject.SetActive(true); rv.orb.localPosition = rv.restLocalPos; }
        }

        /// <summary>同步模拟层每帧事件：塔炮光束、建筑受击坍塌、祭坛归属、神符显隐与浮动动画。</summary>
        public void SyncFromSim(MobaState moba, List<BattleEvent> events, float dt)
        {
            if (moba == null) return;
            if (byId.Count != structures.Count) IndexStructures();
            animTime += dt;

            // 1) 更新并淡出旧防御塔炮光束
            for (int i = beams.Count - 1; i >= 0; i--)
            {
                beams[i].life -= dt;
                if (beams[i].life <= 0f)
                {
                    if (beams[i].go) DestroyImmediate(beams[i].go);
                    beams.RemoveAt(i);
                }
            }

            if (events != null)
            {
                foreach (var e in events)
                {
                    if (e is TowerShotEvent ts)
                        SpawnBeam(ts);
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

                if (sv.crystalOrb && alive)
                    sv.crystalOrb.Rotate(Vector3.up, 38f * Time.unscaledDeltaTime, Space.Self);
            }

            UpdateAltarVisual(moba.Altar.Owner, moba.Altar.Progress);
            if (altarCrystal)
                altarCrystal.Rotate(Vector3.up, 32f * 0.03f, Space.Self);

            foreach (var r in moba.Runes)
            {
                foreach (var rv in runes)
                {
                    if (rv == null || rv.id != r.Id || !rv.orb) continue;
                    rv.orb.gameObject.SetActive(r.Active);
                    if (r.Active)
                    {
                        float bob = Mathf.Sin(animTime * 3.0f + (r.Id == "haste" ? 0f : 1.6f)) * (0.35f * BoardMap.Yard);
                        rv.orb.localPosition = rv.restLocalPos + new Vector3(0f, bob, 0f);
                        rv.orb.Rotate(Vector3.up, 2.2f, Space.Self);
                    }
                }
            }
        }

        void SpawnBeam(TowerShotEvent ts)
        {
            var from = new Vector3(-(float)ts.FromX, (float)ts.FromY, (float)ts.FromZ) * BoardMap.Yard;
            var to = new Vector3(-(float)ts.ToX, (float)ts.ToY, (float)ts.ToZ) * BoardMap.Yard;
            var span = to - from;
            float len = span.magnitude;
            if (len < 1e-4f) return;

            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            var col = go.GetComponent<Collider>();
            if (col) DestroyImmediate(col);
            go.name = "MobaTowerBeam";
            go.transform.SetParent(transform, false);
            go.transform.localPosition = (from + to) * 0.5f;
            go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, span.normalized);
            go.transform.localScale = new Vector3(0.32f * BoardMap.Yard, len * 0.5f, 0.32f * BoardMap.Yard);

            var mr = go.GetComponent<MeshRenderer>();
            if (mr)
            {
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                var mat = ts.Team == 0 ? beamOursMat : beamFoeMat;
                if (mat) mr.sharedMaterial = mat;
            }
            beams.Add(new ActiveBeam { go = go, life = 0.24f });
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
            if (!altarRingRenderer) return;
            altarMpb ??= new MaterialPropertyBlock();
            altarRingRenderer.GetPropertyBlock(altarMpb);
            Color neutral = new Color(0.96f, 0.78f, 0.28f);
            Color blue = new Color(0.24f, 0.68f, 1.0f);
            Color red = new Color(1.0f, 0.28f, 0.24f);
            Color col = owner == 0 ? blue
                      : owner == 1 ? red
                      : progress < 0 ? Color.Lerp(neutral, blue, Mathf.Clamp01((float)(-progress)))
                      : Color.Lerp(neutral, red, Mathf.Clamp01((float)progress));
            altarMpb.SetColor("_BaseColor", col);
            altarMpb.SetColor("_EmissionColor", col * 0.65f);
            altarRingRenderer.SetPropertyBlock(altarMpb);
        }
    }
}
