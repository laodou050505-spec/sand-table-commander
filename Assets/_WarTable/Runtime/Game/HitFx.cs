using System.Collections.Generic;
using UnityEngine;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 欧美奇幻四层打击与爆破特效体系：
    ///   1) Flare 层（128×128 十字八芒星耀斑瞬间爆发，Additive 炫目闪光）；
    ///   2) Spark 层（128×128 拉伸高速流光刃火花，带金属抛射弧线）；
    ///   3) Ember 层（128×128 缓升飘逸魔法余烬，配合 Noise 扰动轻盈盘旋消散）；
    ///   4) ScorchDecal 层（256×256 放射裂地纹 + 焦土外晕 + 灼热余烬贴花）+ Ring 地面扩散冲击波。
    /// 全部池化复用并严控同屏发射数，确保 XR 72+ FPS 零 GC 掉帧。
    /// </summary>
    public class HitFx : MonoBehaviour
    {
        public Material mat;
        ParticleSystem ps;
        ParticleSystem sparkPs, flarePs, emberPs, dustPs;
        Material sparkMat, flareMat, emberMat, dustMat;
        Texture2D sparkTex, flareTex, emberTex, dustTex;
        readonly Dictionary<int, Agent> byId = new();
        Battle idsFor;
        static readonly Color Spark = new(1f, 0.90f, 0.45f), Clash = new(0.88f, 0.94f, 1f),
            FoeDown = new(1f, 0.56f, 0.18f), OursDown = new(0.28f, 0.68f, 1f),
            Rout = new(0.96f, 0.95f, 0.9f), Gold = new(1f, 0.84f, 0.25f),
            LavaOrange = new(1.0f, 0.44f, 0.10f), LavaCore = new(1.0f, 0.88f, 0.42f),
            ScorchTint = new(0.14f, 0.10f, 0.08f, 0.62f);
        const float TrailEvery = 0.3f;
        float trailT;

        // ── 限时地面裂地焦痕 / 能量印记贴花池（最多 16 个，Zero-GC，3.2 秒渐隐回收）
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

        void OnDestroy()
        {
            if (sparkMat) Destroy(sparkMat);
            if (flareMat) Destroy(flareMat);
            if (emberMat) Destroy(emberMat);
            if (dustMat) Destroy(dustMat);
            if (decalMat) Destroy(decalMat);
            if (sparkTex) Destroy(sparkTex);
            if (flareTex) Destroy(flareTex);
            if (emberTex) Destroy(emberTex);
            if (dustTex) Destroy(dustTex);
            if (decalTex) Destroy(decalTex);
            if (decalQuad) Destroy(decalQuad);
        }

        void Build()
        {
            ps = gameObject.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main; main.loop = true; main.playOnAwake = true; main.maxParticles = 2400;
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

            BuildSparkLayer();
            BuildFlareLayer();
            BuildEmberLayer();
            BuildDustLayer();
        }

        Material MakeAdditiveParticleMat(string name, Texture2D tex, int renderQueue)
        {
            var sh = Shader.Find("WarTable/SoftParticle") ?? (mat ? mat.shader : Shader.Find("Universal Render Pipeline/Unlit"));
            var m = new Material(sh) { name = name, enableInstancing = true, renderQueue = renderQueue };
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            return m;
        }

        void BuildSparkLayer()
        {
            if (sparkPs) return;
            sparkTex = new Texture2D(128, 128, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "HitSparkTex128" };
            for (int y = 0; y < 128; y++)
            {
                float ny = (y - 63.5f) / 63.5f;
                for (int x = 0; x < 128; x++)
                {
                    float nx = (x - 63.5f) / 63.5f;
                    // 尖锋高速刀刃拖尾火花：中心白亮锐线 + 外周柔和渐隐晕光
                    float dist = Mathf.Sqrt(nx * nx * 2.7f + ny * ny * 0.90f);
                    float halo = Mathf.Pow(Mathf.Clamp01(1f - dist), 2.1f);
                    float core = Mathf.Exp(-nx * nx * 22f - ny * ny * 3.1f) * .95f;
                    float a = Mathf.Clamp01(halo * 0.72f + core);
                    float hot = Mathf.Clamp01(core + halo * .32f);
                    sparkTex.SetPixel(x, y, new Color(1f, .78f + hot * .22f, .55f + hot * .45f, a));
                }
            }
            sparkTex.Apply();

            sparkMat = MakeAdditiveParticleMat("M_HitFxSparkStreak", sparkTex, 3230);

            var child = new GameObject("HitSparkStreaks");
            child.transform.SetParent(transform, false);
            sparkPs = child.AddComponent<ParticleSystem>();
            sparkPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var sm = sparkPs.main;
            sm.loop = true; sm.playOnAwake = true; sm.maxParticles = 1600;
            sm.simulationSpace = ParticleSystemSimulationSpace.World;
            sm.gravityModifier = .51f;
            sm.startLifetime = 0.40f; sm.startSpeed = 0f; sm.startSize = 0.008f;
            var em = sparkPs.emission; em.enabled = false;
            var shMod = sparkPs.shape; shMod.enabled = false;
            var col = sparkPs.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, .38f),
                              new GradientColorKey(new Color(1f,.57f,.30f),1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(.92f,.4f), new GradientAlphaKey(0f,1f) });
            col.color = g;
            var sr = child.GetComponent<ParticleSystemRenderer>();
            sr.sharedMaterial = sparkMat;
            sr.renderMode = ParticleSystemRenderMode.Stretch;
            sr.lengthScale = 2.15f;
            sr.velocityScale = .035f;
            sr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            sr.receiveShadows = false;
            sparkPs.Play();
        }

        void BuildFlareLayer()
        {
            if (flarePs) return;
            flareTex = new Texture2D(128, 128, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "HitFlareTex128" };
            for (int y = 0; y < 128; y++)
            {
                float ny = (y - 63.5f) / 63.5f;
                for (int x = 0; x < 128; x++)
                {
                    float nx = (x - 63.5f) / 63.5f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float core = Mathf.Pow(Mathf.Clamp01(1f - r), 2.5f);
                    float d1 = (nx + ny) * 0.7071f;
                    float d2 = (nx - ny) * 0.7071f;
                    float hRay = Mathf.Exp(-Mathf.Abs(ny) * 14f) * Mathf.Clamp01(1f - Mathf.Abs(nx));
                    float vRay = Mathf.Exp(-Mathf.Abs(nx) * 14f) * Mathf.Clamp01(1f - Mathf.Abs(ny));
                    float diagRays = (Mathf.Exp(-Mathf.Abs(d1) * 18f) + Mathf.Exp(-Mathf.Abs(d2) * 18f)) * Mathf.Clamp01(1f - r * 1.1f) * 0.62f;
                    float a = Mathf.Clamp01(core * 0.92f + (hRay + vRay) * 0.78f + diagRays);
                    // 保留亮芯，收短对角星芒，让外围光晕自然过渡到队色。
                    float glow = Mathf.Exp(-r * r * 6f);
                    a = Mathf.Lerp(a, Mathf.Clamp01(core + glow * 0.32f + hRay * 0.68f + vRay * 0.38f + diagRays * 0.24f), BoardLook.GrimLevel);
                    flareTex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            flareTex.Apply();

            flareMat = MakeAdditiveParticleMat("M_HitFxStarFlare", flareTex, 3240);

            var child = new GameObject("HitStarFlares");
            child.transform.SetParent(transform, false);
            flarePs = child.AddComponent<ParticleSystem>();
            flarePs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var fm = flarePs.main;
            fm.loop = true; fm.playOnAwake = true; fm.maxParticles = 320;
            fm.simulationSpace = ParticleSystemSimulationSpace.World;
            fm.startLifetime = 0.24f; fm.startSpeed = 0f; fm.startSize = 0.05f;
            var em = flarePs.emission; em.enabled = false;
            var sh = flarePs.shape; sh.enabled = false;
            var col = flarePs.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.86f, 0.82f, 0.78f), 1f) },
                      new[] { new GradientAlphaKey(0.55f, 0f), new GradientAlphaKey(1f, 0.09f),
                              new GradientAlphaKey(0.28f, 0.46f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = flarePs.sizeOverLifetime; sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.35f), new Keyframe(0.22f, 1.15f), new Keyframe(1f, 0.45f)));
            var fr = child.GetComponent<ParticleSystemRenderer>();
            fr.sharedMaterial = flareMat;
            fr.renderMode = ParticleSystemRenderMode.Billboard;
            fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fr.receiveShadows = false;
            flarePs.Play();
        }

        void BuildEmberLayer()
        {
            if (emberPs) return;
            emberTex = new Texture2D(128, 128, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "HitEmberTex128" };
            for (int y = 0; y < 128; y++)
            {
                float ny = (y - 63.5f) / 63.5f;
                for (int x = 0; x < 128; x++)
                {
                    float nx = (x - 63.5f) / 63.5f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float soft = Mathf.Pow(Mathf.Clamp01(1f - r), 2.2f);
                    float hot = Mathf.Pow(Mathf.Clamp01(1f - r * 2.1f), 2.0f) * 0.75f;
                    float a = Mathf.Clamp01(soft * 0.85f + hot);
                    float c = Mathf.Clamp01(0.82f + hot * 0.3f);
                    emberTex.SetPixel(x, y, new Color(c, c, 1f, a));
                }
            }
            emberTex.Apply();

            emberMat = MakeAdditiveParticleMat("M_HitFxMagicEmber", emberTex, 3235);

            var child = new GameObject("HitMagicEmbers");
            child.transform.SetParent(transform, false);
            emberPs = child.AddComponent<ParticleSystem>();
            emberPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var emm = emberPs.main;
            emm.loop = true; emm.playOnAwake = true; emm.maxParticles = 600;
            emm.simulationSpace = ParticleSystemSimulationSpace.World;
            emm.gravityModifier = -0.14f;
            emm.startLifetime = 0.85f; emm.startSpeed = 0f; emm.startSize = 0.008f;
            var em = emberPs.emission; em.enabled = false;
            var sh = emberPs.shape; sh.enabled = false;
            var noise = emberPs.noise;
            noise.enabled = true;
            noise.strength = 0.09f;
            noise.frequency = 2.4f;
            noise.scrollSpeed = 0.65f;
            noise.octaveCount = 1;
            var col = emberPs.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(1f, 0.35f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = emberPs.sizeOverLifetime; sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.9f, 1f, 0.1f));
            var er = child.GetComponent<ParticleSystemRenderer>();
            er.sharedMaterial = emberMat;
            er.renderMode = ParticleSystemRenderMode.Billboard;
            er.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            er.receiveShadows = false;
            emberPs.Play();
        }

        void BuildDustLayer()
        {
            if (dustPs) return;
            // 128×128 多层柔散岩尘云雾团贴图：Alpha-Blend 压实接地体量感，彻底破除日光下全叠加过曝惨白
            dustTex = new Texture2D(128, 128, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "HitDustTex128" };
            for (int y = 0; y < 128; y++)
            {
                float ny = (y - 63.5f) / 63.5f;
                for (int x = 0; x < 128; x++)
                {
                    float nx = (x - 63.5f) / 63.5f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);
                    float billow = 0.84f + 0.16f * Mathf.Sin(ang * 3f + r * 4f) * Mathf.Cos(ang * 5f - 1.2f);
                    float soft = Mathf.Pow(Mathf.Clamp01(1f - r * 1.04f), 1.85f) * billow;
                    // Unity's SmoothStep interpolates endpoints. Normalize the radial
                    // range first, and break up the edge with two noise scales.
                    float edge = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.64f, .98f, r));
                    float cloud = Mathf.PerlinNoise(nx * 3f + 5f, ny * 3f + 8f);
                    float fine = Mathf.PerlinNoise(nx * 9f + 8f, ny * 9f + 4f);
                    soft *= .38f + cloud * .92f + fine * .38f;
                    float a = Mathf.Clamp01(soft * edge);
                    float shade = Mathf.Clamp01(0.86f + 0.14f * (1f - r) + 0.08f * ny);
                    dustTex.SetPixel(x, y, new Color(shade, shade * 0.97f, shade * 0.92f, a));
                }
            }
            dustTex.Apply();

            var sh = Shader.Find("WarTable/SoftParticle") ?? (mat ? mat.shader : Shader.Find("Universal Render Pipeline/Unlit"));
            dustMat = new Material(sh) { name = "M_HitFxAlphaDust", enableInstancing = true, renderQueue = 3215 };
            if (dustMat.HasProperty("_MainTex")) dustMat.SetTexture("_MainTex", dustTex);
            if (dustMat.HasProperty("_BaseColor")) dustMat.SetColor("_BaseColor", Color.white);
            if (dustMat.HasProperty("_SrcBlend")) dustMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (dustMat.HasProperty("_DstBlend")) dustMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);

            var child = new GameObject("HitAlphaDustWaves");
            child.transform.SetParent(transform, false);
            dustPs = child.AddComponent<ParticleSystem>();
            dustPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var dm = dustPs.main;
            dm.loop = true; dm.playOnAwake = true; dm.maxParticles = 400;
            dm.simulationSpace = ParticleSystemSimulationSpace.World;
            dm.gravityModifier = 0f;
            dm.startLifetime = 0.78f; dm.startSpeed = 0f; dm.startSize = 0.04f;
            var em = dustPs.emission; em.enabled = false;
            var shMod = dustPs.shape; shMod.enabled = false;
            var noise = dustPs.noise;
            noise.enabled = true;
            noise.strength = .009f;
            noise.frequency = 1.8f;
            noise.scrollSpeed = 0.55f;
            noise.octaveCount = 1;
            var col = dustPs.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.72f, 0.18f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sz = dustPs.sizeOverLifetime; sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.35f, 1.05f), new Keyframe(1f, 1.45f)));
            var dr = child.GetComponent<ParticleSystemRenderer>();
            dr.sharedMaterial = dustMat;
            dr.renderMode = ParticleSystemRenderMode.Billboard;
            dr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            dr.receiveShadows = false;
            dustPs.Play();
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

        void SparkBurst(Vector3 at, Color c, int n, float speed, float size, float life, float k, float spreadUp = 0.65f, Vector3 direction = default)
        {
            if (!sparkPs) BuildSparkLayer();
            if (!sparkPs.isPlaying) sparkPs.Play();
            var ep = new ParticleSystem.EmitParams { startColor = c, applyShapeToPosition = false };
            for (int i = 0; i < n; i++)
            {
                var v = Random.onUnitSphere;
                v.y = Mathf.Abs(v.y) * spreadUp + 0.25f;
                ep.position = at;
                // Let the first sparks rise past the silhouettes even in a crowded rank.
                // Keep the remaining sparks low and aligned with the impact.
                bool high = i < 2 && direction.sqrMagnitude > .001f;
                var axis = high ? Vector3.up * 1.8f + v + direction * .35f : v + direction;
                ep.velocity = axis.normalized * (speed * (high ? 1.32f : Random.Range(.55f, 1.15f)) * k);
                ep.startSize = size * Random.Range(0.65f, 1.25f) * k;
                ep.startLifetime = life * Random.Range(0.65f, 1.15f);
                sparkPs.Emit(ep, 1);
            }
        }

        void FlareBurst(Vector3 at, Color c, float size, float life, float k)
        {
            if (!flarePs) BuildFlareLayer();
            if (!flarePs.isPlaying) flarePs.Play();
            // 保留阵营色，按时代调整闪光的白热程度和衰减速度。
            switch (Settings.Era)
            {
                case 1: life *= 1.22f; size *= 0.90f; break;
                case 2: life *= 0.58f; size *= 0.76f; c = Color.Lerp(c, Color.white, 0.32f); break;
                case 3: life *= 0.72f; c = Color.Lerp(c, new Color(0.73f, 0.95f, 1f), 0.25f); break;
                case 4: size *= 0.85f; life *= 0.78f; break;
            }
            var ep = new ParticleSystem.EmitParams
            {
                startColor = c,
                applyShapeToPosition = false,
                position = at,
                velocity = Vector3.zero,
                startSize = size * k,
                startLifetime = life,
                rotation = Random.Range(0f, 45f),
            };
            flarePs.Emit(ep, 1);
        }

        /// <summary>生成飘升缓旋魔法余烬星尘。</summary>
        public void EmberBurst(Vector3 at, Color c, int n, float spread, float speedUp, float size, float life, float k)
        {
            if (!ps) Build();
            if (!emberPs) BuildEmberLayer();
            if (!emberPs.isPlaying) emberPs.Play();
            var ep = new ParticleSystem.EmitParams { startColor = c, applyShapeToPosition = false };
            for (int i = 0; i < n; i++)
            {
                Vector2 rnd = Random.insideUnitCircle * (spread * k);
                ep.position = at + new Vector3(rnd.x, Random.Range(0.004f, 0.025f) * k, rnd.y);
                ep.velocity = new Vector3(rnd.x * 0.8f, speedUp * Random.Range(0.65f, 1.35f) * k, rnd.y * 0.8f);
                ep.startSize = size * Random.Range(0.65f, 1.35f) * k;
                ep.startLifetime = life * Random.Range(0.75f, 1.25f);
                emberPs.Emit(ep, 1);
            }
        }

        /// <summary>沿圆环向外翻滚炸开 Alpha-Blend 岩尘烟浪。</summary>
        public void DustBurst(Vector3 at, Color col, int n, float ringRadius, float speedOut, float speedUp, float size, float life, float k)
        {
            if (!ps) Build();
            if (!dustPs) BuildDustLayer();
            if (!dustPs.isPlaying) dustPs.Play();
            Color soil = Settings.Era switch
            {
                1 => new Color(0.22f, 0.20f, 0.22f, col.a),
                2 => new Color(0.54f, 0.43f, 0.31f, col.a),
                3 => new Color(0.44f, 0.47f, 0.52f, col.a),
                4 => new Color(0.31f, 0.20f, 0.15f, col.a),
                _ => col
            };
            col = Color.Lerp(col, soil, 0.48f);
            if (Settings.Era >= 3) { life *= 0.54f; size *= 0.72f; }
            var ep = new ParticleSystem.EmitParams { applyShapeToPosition = false };
            for (int i = 0; i < n; i++)
            {
                float a = (i / (float)Mathf.Max(1, n)) * Mathf.PI * 2f + Random.Range(-0.28f, 0.28f);
                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                float rOff = ringRadius * Random.Range(0.65f, 1.15f) * k;
                ep.position = at + dir * rOff + Vector3.up * (Random.Range(0.004f, 0.014f) * k);
                ep.velocity = (dir * (speedOut * Random.Range(0.70f, 1.28f)) + Vector3.up * (speedUp * Random.Range(0.60f, 1.30f))) * k;
                float shade = Random.Range(0.84f, 1.08f);
                ep.rotation = Random.Range(0f,360f);
                ep.startColor = new Color(col.r * shade, col.g * shade, col.b * shade, col.a);
                ep.startSize = size * Random.Range(0.78f, 1.28f) * k;
                ep.startLifetime = life * Random.Range(0.78f, 1.18f);
                dustPs.Emit(ep, 1);
            }
        }

        // ── 阵亡/爆破地面光环（LineRenderer 池），0.7 秒淡出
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
            ApplyRing(i, 0f);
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

            // 256×256 精密地面裂纹纹理：放射锯齿裂隙 + 焦土外晕 + 灼热中心余烬环
            decalTex = new Texture2D(256, 256, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "HitDecalTex256" };
            for (int y = 0; y < 256; y++)
            {
                for (int x = 0; x < 256; x++)
                {
                    float nx = (x - 127.5f) / 127.5f, ny = (y - 127.5f) / 127.5f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);
                    // 扭曲裂隙与焦边共用同一片噪声，避免贴花呈规则螺旋。
                    float grain = Mathf.PerlinNoise(13f + nx * 8f, 21f + ny * 8f);
                    float warp = Mathf.PerlinNoise(5f + nx * 3f, 9f + ny * 3f) - 0.5f;
                    float radius = r + warp * 0.24f + (grain - 0.5f) * 0.09f;
                    float fissure = Mathf.Abs(Mathf.Sin(ang * 6f + warp * 3f + grain));
                    float crack = Mathf.Clamp01(1f - fissure * 5f) * Mathf.Clamp01(1.4f - r * 1.5f);
                    float soot = Mathf.Clamp01(1f - radius * 1.35f);
                    float rim = Mathf.Clamp01(1f - Mathf.Abs(radius - 0.51f) * 12f) * grain;
                    float a = Mathf.Clamp01(soot * (0.6f + grain) + crack + rim * 0.72f) * Mathf.Clamp01((1f - r) * 6f);
                    float lum = Mathf.Clamp01(0.82f + rim * 0.35f - crack * 0.52f);
                    decalTex.SetPixel(x, y, new Color(lum, lum * 0.96f, lum * 0.90f, a));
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

        /// <summary>生成限时地面裂地焦痕/魔力印记贴花（不占粒子上限、自动淡出回收）。</summary>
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

        /// <summary>箭楼重弩箭命中瞬间轻星芒耀斑 + 火星溅射。</summary>
        public void BurstBoltHit(Vector3 worldPos, bool blueTeam, float k)
        {
            if (!ps) Build();
            if (!ps.isPlaying) ps.Play();
            Color col = blueTeam ? new Color(0.35f, 0.88f, 1f) : LavaOrange;
            FlareBurst(worldPos, col, 0.036f, 0.16f, k);
            SparkBurst(worldPos, col, 7, 0.48f, 0.0046f, 0.26f, k, 0.6f);
        }

        /// <summary>黑曜巨神重锤砸地爆破：Alpha 火山灰尘浪 + 克制耀斑 + 熔岩飞星 + 缓升余烬 + 深焦坑。</summary>
        public void BurstLavaImpact(Vector3 groundWorldPos, float k)
        {
            if (!ps) Build();
            if (!ps.isPlaying) ps.Play();
            DustBurst(groundWorldPos, new Color(0.18f, 0.14f, 0.12f, 0.85f), 16, 0.028f, 0.18f, 0.055f, 0.058f, 0.92f, k);
            FlareBurst(groundWorldPos + Vector3.up * (0.042f * k), LavaCore, 0.12f, 0.18f, k);
            SparkBurst(groundWorldPos + Vector3.up * (0.02f * k), LavaOrange, 26, 0.94f, 0.0064f, 0.50f, k, 1.05f);
            SparkBurst(groundWorldPos + Vector3.up * (0.02f * k), LavaCore, 14, 0.78f, 0.0052f, 0.40f, k, 1.15f);
            EmberBurst(groundWorldPos + Vector3.up * (0.02f * k), LavaCore, 18, 0.068f, 0.16f, 0.0068f, 0.98f, k);
            Ring(groundWorldPos, LavaOrange, k * 2.0f);
            ScorchDecal(groundWorldPos, new Color(0.14f, 0.05f, 0.02f, 0.86f), 0.115f, k);
        }

        /// <summary>奇幻巨龙吐息沿途灼烧/极寒翻滚烟尘 + 克制耀斑 + 飞溅火星 + 飘升余烬。</summary>
        public void BurstDragonScorch(Vector3 groundWorldPos, bool blueTeam, float k)
        {
            if (!ps) Build();
            if (!ps.isPlaying) ps.Play();
            Color col = blueTeam ? new Color(0.32f, 0.88f, 1f) : new Color(1f, 0.44f, 0.12f);
            Color core = blueTeam ? new Color(0.84f, 0.96f, 1f) : LavaCore;
            Color smokeCol = blueTeam ? new Color(0.24f, 0.34f, 0.44f, 0.72f) : new Color(0.16f, 0.14f, 0.13f, 0.78f);
            DustBurst(groundWorldPos, smokeCol, 6, 0.016f, 0.11f, 0.042f, 0.042f, 0.68f, k);
            FlareBurst(groundWorldPos + Vector3.up * (0.024f * k), core, 0.058f, 0.16f, k);
            SparkBurst(groundWorldPos + Vector3.up * (0.015f * k), core, 9, 0.66f, 0.0052f, 0.34f, k, 0.75f);
            EmberBurst(groundWorldPos + Vector3.up * (0.015f * k), col, 8, 0.042f, 0.14f, 0.0055f, 0.72f, k);
            ScorchDecal(groundWorldPos, blueTeam ? new Color(0.08f, 0.18f, 0.28f, 0.62f) : new Color(0.14f, 0.06f, 0.02f, 0.68f), 0.060f, k);
        }

        /// <summary>天剑落剑贯地大爆发：Alpha-Blend 岩尘气浪 + 纤细放射火星 + 长寿命金色余烬 + 干脆瞬闪耀斑 + 焦灼裂纹。</summary>
        public void BurstSkybladeImpact(Vector3 groundWorldPos, bool blueTeam, float k)
        {
            if (!ps) Build();
            if (!ps.isPlaying) ps.Play();
            Color pri = blueTeam ? new Color(0.26f, 0.88f, 1f) : LavaOrange;
            Color dustTint = blueTeam ? new Color(0.28f, 0.26f, 0.24f, 0.82f) : new Color(0.24f, 0.16f, 0.12f, 0.84f);
            DustBurst(groundWorldPos, dustTint, 18, 0.032f, 0.20f, 0.052f, 0.056f, 0.90f, k);
            FlareBurst(groundWorldPos + Vector3.up * (0.045f * k), Gold, 0.125f, 0.16f, k);
            SparkBurst(groundWorldPos + Vector3.up * (0.02f * k), Gold, 18, 1.08f, 0.0062f, 0.50f, k, 1.15f);
            SparkBurst(groundWorldPos + Vector3.up * (0.02f * k), pri, 10, 0.92f, 0.0054f, 0.44f, k, 0.98f);
            EmberBurst(groundWorldPos + Vector3.up * (0.02f * k), Gold, 26, 0.088f, 0.16f, 0.0062f, 1.35f, k);
            ScorchDecal(groundWorldPos, blueTeam ? new Color(0.10f, 0.14f, 0.20f, 0.82f) : new Color(0.16f, 0.08f, 0.04f, 0.82f), 0.125f, k);
        }

        /// <summary>星门造兵流星空降触地爆发：轻尘波浪 + 细腻飞星 + 飘升星烬 + 柔和暗印。</summary>
        public void BurstPortalDrop(Vector3 groundWorldPos, Color col, float k)
        {
            if (!ps) Build();
            if (!ps.isPlaying) ps.Play();
            DustBurst(groundWorldPos, new Color(0.24f, 0.25f, 0.28f, 0.72f), 10, 0.020f, 0.13f, 0.040f, 0.040f, 0.72f, k);
            FlareBurst(groundWorldPos + Vector3.up * (0.026f * k), Color.Lerp(col, Gold, 0.55f), 0.085f, 0.15f, k);
            SparkBurst(groundWorldPos + Vector3.up * (0.015f * k), Gold, 12, 0.70f, 0.0050f, 0.38f, k, 0.95f);
            EmberBurst(groundWorldPos + Vector3.up * (0.015f * k), col, 12, 0.050f, 0.14f, 0.0052f, 0.86f, k);
            ScorchDecal(groundWorldPos, new Color(col.r * 0.22f, col.g * 0.22f, col.b * 0.25f, 0.64f), 0.056f, k);
        }

        void ApplyDecalFade(int i, float u)
        {
            var mr = decals[i]; if (!mr) return;
            float fade = Mathf.Clamp01(1f - u * u);
            var c = decalCol[i];
            float heat = Mathf.Clamp01(1f - u * 5f);
            c = Color.Lerp(c, c.b > c.r ? new Color(0.19f, 0.61f, 0.86f, c.a) : new Color(0.95f, 0.32f, 0.055f, c.a), heat * heat);
            c.a *= fade;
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

        /// <summary>令牌插进沙盘：扬起一小撮土色尘 + 一圈地面光环。</summary>
        public void Dust(Vector3 at, float k)
        {
            if (!ps) Build();
            if (!ps.isPlaying) ps.Play();
            Burst(at, new Color(0.72f, 0.6f, 0.42f), 18, 0.28f, 0.014f, 0.65f, k);
            Ring(at + Vector3.up * 0.002f, new Color(1f, 0.82f, 0.45f), k);
        }

        void Flash(Vector3 at, Color c, float size, float life, float k)
        {
            var ep = new ParticleSystem.EmitParams { startColor = c, applyShapeToPosition = false, position = at, velocity = Vector3.zero, startSize = size * k, startLifetime = life };
            ps.Emit(ep, 1);
        }

        static Vector3 GroundWorld(Battle b, double x, double z, System.Func<double, double, double, Vector3> toWorld)
        {
            double gy = (b.Terrain != null ? b.Terrain.Height(x, z) : 0.0) + 0.08;
            return toWorld(x, gy, z);
        }

        /// <summary>每帧把这一帧的战斗事件变成四层奇幻打击特效。k = 沙盘缩放。</summary>
        public void Play(List<BattleEvent> events, Battle b, System.Func<double, double, double, Vector3> toWorld, float k, BattleView view)
        {
            if (b == null) return;
            if (!ps) Build();
            // 溃逃中的兵：头顶每 0.3 秒冒一缕骨白色的烟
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
                    tp.startSize = 0.020f * k; tp.startLifetime = 0.8f;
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
                        // The table enlarges figures relative to simulation coordinates.
                        // Anchor the glint to the rendered torso instead of the feet.
                        var at = toWorld(h.X, h.Y, h.Z);
                        if (view && view.Views.TryGetValue(h.Target, out var victim) && victim.Rig &&
                            h.Part != HitPart.Mount && victim.Root.activeInHierarchy)
                        {
                            var chest = victim.Rig.GetSocket(SocketId.Chest);
                            if (chest)
                            {
                                var head = victim.Rig.GetSocket(SocketId.Head);
                                at = head ? Vector3.Lerp(chest.position, head.position, .54f) : chest.position;
                            }
                        }
                        Vector3 bias = Vector3.zero;
                        if (byId.TryGetValue(h.Attacker, out var source))
                        {
                            bias = at - toWorld(source.X, source.Y, source.Z);
                            bias.y = 0f;
                            bias = bias.normalized * .72f;
                            at -= bias * (.011f * k);
                        }
                        bool heavy = h.Killed || h.Crush || h.Damage > 15;
                        bool blunt = h.Kind == HitKind.Bump || h.Kind == HitKind.Kick;
                        Color hot = Settings.Era == 4 ? new Color(.55f,.83f,1f) : new Color(1f,.78f,.46f);
                        if (!blunt)
                        {
                            FlareBurst(at, new Color(1f,.93f,.77f), heavy ? .039f : .026f, .10f, k);
                            SparkBurst(at, hot, heavy ? 7 : 4, heavy ? .55f : .42f,
                                heavy ? .0048f : .0041f, heavy ? .17f : .145f, k, .85f, bias);
                        }
                        if (heavy || blunt)
                            DustBurst(GroundWorld(b,h.X,h.Z,toWorld), new Color(.55f,.44f,.31f,.52f),
                                h.Killed ? 5 : 3, .005f, .043f, .018f, h.Killed ? .043f : .030f, .42f, k);
                        break;
                    }
                    case BlockEvent bl:
                    {
                        var at = toWorld(bl.X, bl.Y, bl.Z);
                        FlareBurst(at, Clash, .024f, .095f, k);
                        SparkBurst(at, Clash, 5, .40f, .0033f, .135f, k);
                        break;
                    }
                    case CommanderEvent ce when b.Commander[ce.Team].HasValue && byId.TryGetValue(b.Commander[ce.Team].Value, out var cm):
                    {
                        var at = toWorld(cm.X, cm.Y + 2.5, cm.Z);
                        var gPos = GroundWorld(b, cm.X, cm.Z, toWorld);
                        FlareBurst(at, new Color(1f,.84f,.57f), .060f, .18f, k);
                        SparkBurst(at, Gold, 9, .43f, .004f, .16f, k);
                        DustBurst(gPos, new Color(.54f,.46f,.34f,.58f), 7, .010f, .067f, .025f, .045f, .52f, k);
                        break;
                    }
                    case RoutEvent re when byId.TryGetValue(re.AgentId, out var ra):
                    {
                        var at = toWorld(ra.X, ra.Y + 2.2, ra.Z);
                        Flash(at, Rout, 0.055f, 0.35f, k);
                        Burst(at, Rout, 14, 0.26f, 0.016f, 0.72f, k);
                        break;
                    }
                    case HammerSlamEvent hs:
                    {
                        var gPos = GroundWorld(b, hs.X, hs.Z, toWorld);
                        Ring(gPos, Gold, k * 1.45f);
                        ScorchDecal(gPos, ScorchTint, 0.062f, k);
                        FlareBurst(gPos + Vector3.up * (0.02f * k), Gold, 0.095f, 0.24f, k);
                        SparkBurst(gPos + Vector3.up * (0.01f * k), Gold, 14, 0.74f, 0.0065f, 0.40f, k);
                        EmberBurst(gPos + Vector3.up * (0.01f * k), LavaCore, 9, 0.042f, 0.13f, 0.0056f, 0.65f, k);
                        break;
                    }
                    case AmbushEvent ab:
                    {
                        var at = toWorld(ab.X, ab.Y, ab.Z);
                        var emCol = new Color(0.45f, 1f, 0.74f);
                        FlareBurst(at, emCol, 0.064f, 0.22f, k);
                        SparkBurst(at, new Color(0.55f, 1f, 0.82f), 10, 0.60f, 0.0052f, 0.32f, k);
                        EmberBurst(at, emCol, 8, 0.032f, 0.12f, 0.0050f, 0.55f, k);
                        break;
                    }
                    case SpearRootEvent sr:
                    {
                        var gPos = GroundWorld(b, sr.X, sr.Z, toWorld);
                        Ring(gPos, OursDown, k * 1.15f);
                        FlareBurst(toWorld(sr.X, sr.Y, sr.Z), OursDown, 0.048f, 0.18f, k);
                        SparkBurst(toWorld(sr.X, sr.Y, sr.Z), Clash, 8, 0.44f, 0.0046f, 0.30f, k);
                        break;
                    }
                    case TowerTauntEvent tt:
                    {
                        Ring(GroundWorld(b, tt.X, tt.Z, toWorld), Gold, k * 1.10f);
                        break;
                    }
                    case StructureHitEvent sh when sh.Destroyed:
                    {
                        var gPos = GroundWorld(b, sh.X, sh.Z, toWorld);
                        FlareBurst(toWorld(sh.X, sh.Y + 2.5, sh.Z), Gold, 0.13f, 0.30f, k);
                        SparkBurst(gPos + Vector3.up * (0.02f * k), LavaOrange, 24, 0.86f, 0.0075f, 0.52f, k);
                        EmberBurst(gPos + Vector3.up * (0.02f * k), Gold, 16, 0.068f, 0.16f, 0.0068f, 0.86f, k);
                        ScorchDecal(gPos, ScorchTint, 0.085f, k);
                        Ring(gPos, Gold, k * 1.55f);
                        Ring(gPos + Vector3.up * 0.005f, FoeDown, k * 2.0f);
                        break;
                    }
                    case AltarCaptureEvent ac:
                    {
                        var acCol = ac.Team == 0 ? OursDown : FoeDown;
                        var gp = GroundWorld(b, ac.X, ac.Z, toWorld);
                        Ring(gp, acCol, k * 1.85f);
                        EmberBurst(gp, acCol, 12, 0.05f, 0.14f, 0.006f, 0.72f, k);
                        break;
                    }
                    case RunePickupEvent rp:
                    {
                        var rc = rp.RuneId == "haste" ? new Color(0.35f, 0.92f, 1f) : Gold;
                        Ring(GroundWorld(b, rp.X, rp.Z, toWorld), rc, k * 1.35f);
                        break;
                    }
                }
        }
    }
}
