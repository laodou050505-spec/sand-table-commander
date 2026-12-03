using System.Collections.Generic;
using UnityEngine;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 打击反馈（11-08 用户：攻击看着像站在那里没打中，要有明显的反馈）：
    /// 命中 = 一撮火星；格挡 = 灰白火花；阵亡 = 炸开一团（敌人倒下金色、我军倒下蓝灰，一眼看出谁在掉人）；
    /// 溃逃（11-08）= 头顶冒一团骨白色的烟，逃跑途中头顶一直飘一缕，敌我都有。
    /// 一个粒子系统 Emit 到事件位置，世界空间、带重力，0.3–0.6 秒消失。
    /// </summary>
    public class HitFx : MonoBehaviour
    {
        public Material mat;
        ParticleSystem ps;
        readonly Dictionary<int, Agent> byId = new();
        Battle idsFor;
        static readonly Color Spark = new(1f, 0.90f, 0.45f), Clash = new(0.88f, 0.94f, 1f),
            FoeDown = new(1f, 0.56f, 0.18f), OursDown = new(0.28f, 0.68f, 1f),
            Rout = new(0.96f, 0.95f, 0.9f), Gold = new(1f, 0.84f, 0.25f),
            ScorchTint = new(0.14f, 0.10f, 0.08f, 0.62f);
        const float TrailEvery = 0.3f;
        float trailT;

        // ── 限时地面焦痕 / 能量印记贴花池（最多 16 个，Zero-GC，3.2 秒渐隐回收）
        const int DecalCount = 16;
        const float DecalLife = 3.2f;
        readonly MeshRenderer[] decals = new MeshRenderer[DecalCount];
        readonly float[] decalT = new float[DecalCount];
        readonly Color[] decalCol = new Color[DecalCount];
        readonly float[] decalScale = new float[DecalCount];
        int decalNext;
        Mesh decalQuad;
        Material decalMat;
        MaterialPropertyBlock decalMpb;
        Texture2D decalTex;

        void Build()
        {
            ps = gameObject.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main; main.loop = true; main.playOnAwake = true; main.maxParticles = 3000;   // 一直运行（不自动发射，只 Emit）——不循环的话 5 秒后停掉，之后发的粒子不显示
            main.simulationSpace = ParticleSystemSimulationSpace.World; main.gravityModifier = 0.35f;
            main.startLifetime = 0.45f; main.startSpeed = 0f; main.startSize = 0.005f;
            var em = ps.emission; em.enabled = false;
            var sh = ps.shape; sh.enabled = false;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient(); g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                                              new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.9f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = ps.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 1, 1, 0.3f));
            var r = GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = mat; r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            ps.Play();
        }

        void Burst(Vector3 at, Color c, int n, float speed, float size, float life, float k)
        {
            var ep = new ParticleSystem.EmitParams { startColor = c, applyShapeToPosition = false };
            for (int i = 0; i < n; i++)
            {
                var v = Random.onUnitSphere; v.y = Mathf.Abs(v.y) * 0.8f + 0.3f;
                ep.position = at; ep.velocity = v * speed * Random.Range(0.5f, 1f) * k;
                ep.startSize = size * Random.Range(0.6f, 1.2f) * k; ep.startLifetime = life * Random.Range(0.7f, 1.1f);
                ps.Emit(ep, 1);
            }
        }

        // ── 阵亡光环：地上从小到大扩开一圈（LineRenderer 池），0.7 秒淡出
        const int RingCount = 24, RingSeg = 32; const float RingLife = 0.7f;
        readonly LineRenderer[] rings = new LineRenderer[RingCount];
        readonly float[] ringT = new float[RingCount];
        readonly Vector3[] ringC = new Vector3[RingCount];
        readonly Color[] ringCol = new Color[RingCount];
        readonly float[] ringK = new float[RingCount];
        int ringNext;

        void Ring(Vector3 c, Color col, float k)
        {
            int i = ringNext; ringNext = (ringNext + 1) % RingCount;
            if (!rings[i])
            {
                var l = new GameObject("KillRing" + i).AddComponent<LineRenderer>(); l.transform.SetParent(transform, false);
                l.sharedMaterial = mat; l.useWorldSpace = true; l.loop = true; l.positionCount = RingSeg;
                l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; l.receiveShadows = false;
                rings[i] = l;
            }
            ringT[i] = Time.time; ringC[i] = c; ringCol[i] = col; ringK[i] = k;
            ApplyRing(i, 0f);   // 生成当帧就摆好（新建的 LineRenderer 默认宽 1 米，不先设会糊一大片白）
            rings[i].gameObject.SetActive(true);
        }

        void BuildDecalResources()
        {
            if (decalQuad) return;
            decalQuad = new Mesh { name = "HitFxDecalQuad" };
            decalQuad.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, 0.5f), new Vector3(-0.5f, 0f, 0.5f)
            };
            decalQuad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            decalQuad.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            decalQuad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            decalQuad.RecalculateNormals();

            decalTex = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 64; y++)
            {
                for (int x = 0; x < 64; x++)
                {
                    float nx = (x - 31.5f) / 31.5f, ny = (y - 31.5f) / 31.5f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);
                    float rays = 0.84f + 0.16f * Mathf.Sin(ang * 9f);
                    float core = Mathf.Clamp01(1f - r / rays);
                    float ring = Mathf.Exp(-Mathf.Pow((r - 0.62f) * 6.5f, 2f)) * 0.45f;
                    float a = Mathf.Clamp01(core * core * 0.85f + ring);
                    decalTex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            decalTex.Apply();

            var sh = Shader.Find("WarTable/SoftParticle");
            decalMat = new Material(sh ? sh : mat.shader) { name = "M_HitFxDecal" };
            if (decalMat.HasProperty("_MainTex")) decalMat.SetTexture("_MainTex", decalTex);
            if (decalMat.HasProperty("_SrcBlend")) decalMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (decalMat.HasProperty("_DstBlend")) decalMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            decalMpb = new MaterialPropertyBlock();
        }

        /// <summary>生成限时地面焦痕/魔力光斑贴花（不占粒子上限、自动淡出回收）。</summary>
        public void ScorchDecal(Vector3 groundPos, Color col, float radius, float k)
        {
            BuildDecalResources();
            int i = decalNext; decalNext = (decalNext + 1) % DecalCount;
            if (!decals[i])
            {
                var go = new GameObject("ScorchDecal" + i);
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = decalQuad;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = decalMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                decals[i] = mr;
            }
            var mrObj = decals[i];
            mrObj.transform.position = groundPos + Vector3.up * 0.0028f;
            mrObj.transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            float sz = radius * 2f * k;
            mrObj.transform.localScale = new Vector3(sz, 1f, sz);
            decalT[i] = Time.time;
            decalCol[i] = col;
            decalScale[i] = sz;
            mrObj.gameObject.SetActive(true);
            ApplyDecalFade(i, 0f);
        }

        void ApplyDecalFade(int i, float u)
        {
            var mr = decals[i]; if (!mr) return;
            float fade = Mathf.Clamp01(1f - u * u);
            var c = decalCol[i]; c.a *= fade;
            // 用局部透明渐隐与轻微收缩兼顾顶点色 Shader 的渐隐效果
            float pop = u < 0.1f ? Mathf.Lerp(0.45f, 1f, u / 0.1f) : Mathf.Lerp(1f, 0.85f, u);
            mr.transform.localScale = new Vector3(decalScale[i] * pop, 1f, decalScale[i] * pop);
            decalMpb.Clear();
            decalMpb.SetColor("_Color", c);
            decalMpb.SetColor("_BaseColor", c);
            mr.SetPropertyBlock(decalMpb);
        }

        void Update()
        {
            for (int i = 0; i < RingCount; i++)
            {
                var l = rings[i]; if (!l || !l.gameObject.activeSelf) continue;
                float u = (Time.time - ringT[i]) / RingLife;
                if (u >= 1f) { l.gameObject.SetActive(false); continue; }
                ApplyRing(i, u);
            }
            for (int i = 0; i < DecalCount; i++)
            {
                var d = decals[i]; if (!d || !d.gameObject.activeSelf) continue;
                float u = (Time.time - decalT[i]) / DecalLife;
                if (u >= 1f) { d.gameObject.SetActive(false); continue; }
                ApplyDecalFade(i, u);
            }
        }

        void ApplyRing(int i, float u)
        {
            {
                var l = rings[i];
                float e = 1f - (1f - u) * (1f - u);
                float r = Mathf.Lerp(0.01f, 0.075f, e) * ringK[i];
                for (int j = 0; j < RingSeg; j++)
                {
                    float a = Mathf.PI * 2f * j / RingSeg;
                    l.SetPosition(j, ringC[i] + new Vector3(Mathf.Cos(a) * r, 0.002f, Mathf.Sin(a) * r));
                }
                l.widthMultiplier = 0.008f * ringK[i] * (1f - 0.5f * u);
                var c = ringCol[i]; c.a = 1f - u;
                l.startColor = l.endColor = c;
            }
        }

        /// <summary>令牌插进沙盘：扬起一小撮土色尘 + 一圈地面光环（11-10）。</summary>
        public void Dust(Vector3 at, float k)
        {
            if (!ps) Build();
            if (!ps.isPlaying) ps.Play();
            Burst(at, new Color(0.72f, 0.6f, 0.42f), 22, 0.28f, 0.016f, 0.7f, k);
            Ring(at + Vector3.up * 0.002f, new Color(1f, 0.82f, 0.45f), k);
        }

        void Flash(Vector3 at, Color c, float size, float life, float k)
        {
            var ep = new ParticleSystem.EmitParams { startColor = c, applyShapeToPosition = false, position = at, velocity = Vector3.zero, startSize = size * k, startLifetime = life };
            ps.Emit(ep, 1);
        }

        /// <summary>每帧把这一帧的战斗事件变成特效。k = 沙盘缩放（世界尺寸跟着沙盘变）。</summary>
        public void Play(List<BattleEvent> events, Battle b, System.Func<double, double, double, Vector3> toWorld, float k)
        {
            if (b == null) return;
            if (!ps) Build();
            // 溃逃中的兵：头顶每 0.3 秒冒一缕骨白色的烟，一路跑一路飘（逃跑本身照旧）
            if (Time.time - trailT >= TrailEvery)
            {
                trailT = Time.time;
                if (!ps.isPlaying) ps.Play();
                var tp = new ParticleSystem.EmitParams { startColor = new Color(Rout.r, Rout.g, Rout.b, 0.85f), applyShapeToPosition = false };
                foreach (var a in b.Agents)
                {
                    if (!a.Routed || !a.Alive || a.Gone) continue;
                    tp.position = toWorld(a.X, a.Y + (a.Mount != null && a.Mount.Alive ? 3.2 : 2.3), a.Z);
                    tp.velocity = new Vector3(Random.Range(-0.01f, 0.01f), 0.12f, Random.Range(-0.01f, 0.01f)) * k;
                    tp.startSize = 0.022f * k; tp.startLifetime = 0.8f;   // 11-08 用户看不到 → 放大一倍
                    ps.Emit(tp, 1);
                }
            }
            if (events == null || events.Count == 0) return;
            if (!ps.isPlaying) ps.Play();
            if (idsFor != b) { byId.Clear(); idsFor = b; }
            if (byId.Count != b.Agents.Count) { byId.Clear(); foreach (var a in b.Agents) byId[a.Id] = a; }
            foreach (var e in events)
                switch (e)
                {
                    case HitEvent h:
                    {
                        var at = toWorld(h.X, h.Y, h.Z);
                        if (h.Killed)
                        {
                            bool foe = byId.TryGetValue(h.Target, out var t) && t.Team == 1;
                            var c = foe ? FoeDown : OursDown;
                            var gPos = toWorld(h.X, h.Y - 1.3, h.Z);
                            // 欧美卡通明快打击波：双圈冲击波 + 限时焦痕贴花 + 高饱和火星粒子
                            Ring(gPos, c, k * 1.15f);
                            ScorchDecal(gPos, new Color(c.r * 0.45f, c.g * 0.45f, c.b * 0.45f, 0.52f), 0.038f, k);
                            Flash(at, c, 0.11f, 0.3f, k);
                            Burst(at, c, 32, 0.45f, 0.022f, 0.78f, k);
                            Burst(at, Spark, 14, 0.55f, 0.014f, 0.45f, k);
                        }
                        else
                        {
                            bool heavy = h.Damage > 15;
                            Flash(at, Spark, heavy ? 0.048f : 0.035f, 0.15f, k);
                            Burst(at, Spark, heavy ? 14 : 8, heavy ? 0.42f : 0.34f, 0.015f, 0.4f, k);
                            if (heavy) ScorchDecal(toWorld(h.X, h.Y - 1.3, h.Z), ScorchTint, 0.032f, k);
                        }
                        break;
                    }
                    case BlockEvent bl: Burst(toWorld(bl.X, bl.Y, bl.Z), Clash, 8, 0.3f, 0.012f, 0.32f, k); break;
                    case CommanderEvent ce when b.Commander[ce.Team].HasValue && byId.TryGetValue(b.Commander[ce.Team].Value, out var cm):
                    {
                        // 主将重创/阵亡：三重金色光环 + 地面焦痕裂纹贴花 + 冲击火星
                        var at = toWorld(cm.X, cm.Y + 2.5, cm.Z);
                        Flash(at, Gold, 0.16f, 0.52f, k);
                        Burst(at, Gold, 44, 0.6f, 0.022f, 1.0f, k);
                        ScorchDecal(toWorld(cm.X, cm.Y - 1.3, cm.Z), ScorchTint, 0.068f, k);
                        for (int r = 0; r < 3; r++) Ring(toWorld(cm.X, cm.Y - 1.3 + r * 0.01, cm.Z), Gold, k * (1.1f + r * 0.55f));
                        break;
                    }
                    case RoutEvent re when byId.TryGetValue(re.AgentId, out var ra):
                    {
                        // 崩溃的那一下：头顶一团骨白色的烟往上冒（不是光环——光环是阵亡）
                        var at = toWorld(ra.X, ra.Y + 2.2, ra.Z);
                        Flash(at, Rout, 0.09f, 0.4f, k);
                        Burst(at, Rout, 22, 0.32f, 0.024f, 0.85f, k);
                        break;
                    }
                    case HammerSlamEvent hs:
                    {
                        var gPos = toWorld(hs.X, hs.Y + 0.05, hs.Z);
                        Ring(gPos, Gold, k * 1.45f);
                        ScorchDecal(gPos, ScorchTint, 0.062f, k);
                        Burst(gPos, Spark, 22, 0.52f, 0.020f, 0.65f, k);
                        break;
                    }
                    case AmbushEvent ab:
                    {
                        var at = toWorld(ab.X, ab.Y, ab.Z);
                        Flash(at, new Color(0.45f, 1f, 0.72f), 0.10f, 0.28f, k);
                        Burst(at, new Color(0.45f, 1f, 0.72f), 16, 0.44f, 0.016f, 0.48f, k);
                        break;
                    }
                    case SpearRootEvent sr:
                    {
                        var gPos = toWorld(sr.X, sr.Y - 1.0, sr.Z);
                        Ring(gPos, OursDown, k * 1.15f);
                        Burst(toWorld(sr.X, sr.Y, sr.Z), Clash, 12, 0.38f, 0.014f, 0.42f, k);
                        break;
                    }
                    case TowerTauntEvent tt:
                    {
                        Ring(toWorld(tt.X, tt.Y - 1.0, tt.Z), Gold, k * 1.10f);
                        break;
                    }
                    case StructureHitEvent sh when sh.Destroyed:
                    {
                        var gPos = toWorld(sh.X, sh.Y + 0.2, sh.Z);
                        Flash(toWorld(sh.X, sh.Y + 2.5, sh.Z), Gold, 0.18f, 0.55f, k);
                        Burst(gPos, Gold, 40, 0.62f, 0.024f, 0.95f, k);
                        ScorchDecal(gPos, ScorchTint, 0.085f, k);
                        Ring(gPos, Gold, k * 1.55f);
                        Ring(gPos + Vector3.up * 0.005f, FoeDown, k * 2.0f);
                        break;
                    }
                    case AltarCaptureEvent ac:
                    {
                        Ring(toWorld(ac.X, 1.4, ac.Z), ac.Team == 0 ? OursDown : FoeDown, k * 1.85f);
                        break;
                    }
                    case RunePickupEvent rp:
                    {
                        Ring(toWorld(rp.X, 1.4, rp.Z), rp.RuneId == "haste" ? new Color(0.35f, 0.92f, 1f) : Gold, k * 1.35f);
                        break;
                    }
                }
        }
    }
}
