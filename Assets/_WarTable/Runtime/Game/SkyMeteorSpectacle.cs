using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.Game
{
    /// <summary>
    /// MR 破顶天穹巨型陨石天劫演出系统（7 层立体体积奇观）：
    ///   1. 客厅天花板撕裂紫黑炽红异界时空裂隙 + 向下倾泻的雷暴暗红光柱；
    ///   2. 沙盘地面炽红多层收缩预警法阵（引导玩家抬头看天，等待天陨降临）；
    ///   3. 程序化多频噪点 3D 崎岖巨石（外层焦黑玄武岩熔岩龟裂 + 内核液态火芯 + 外围灼烧热气罩）；
    ///   4. 1.15m 双层翻滚烈焰尾柱 + 4 道破空音爆云环 + 实时动态火光 PointLight 照红全沙盘与客厅环境；
    ///   5. 1.3s 加速压迫下坠轨迹（Pow 2.15 重力曲线，清晰追视陨石穿破音爆环压顶砸落）；
    ///   6. 撞击破界大爆发：0.58m 火焰冲击波穹顶 + 0.82m 冲出桌沿热浪环 + 32 块飞溅碎岩冲向客厅空气 + 3 团翻涌火焰蘑菇烟球；
    ///   7. 0.44m 焦黑熔岩弹坑持续余温散热冷却 + 防晕 5.2mm 沙盘重击微震。
    /// </summary>
    public class SkyMeteorSpectacle : MonoBehaviour
    {
        const float Duration = 4.2f;
        const float ImpactU = 0.40f;
        const float CeilingH_XR = 1.18f;
        const float CeilingH_Desktop = 1.15f;
        const int DebrisCount = 32;
        const int SonicCount = 4;

        public HitFx hitFx;
        public SkyUltimateSpectacle shakeHost;

        Transform boardRoot;
        GameObject rootGo;
        Transform rig, meteorAxis;

        // 1. 破顶裂隙与倾泻光柱
        Transform skyRiftDark, skyRiftGlowOuter, skyRiftGlowInner, skyBeam;
        // 2. 地面收缩预警
        Transform warnOuter, warnInner, warnCore;
        // 3. 巨型陨石本体 + 火芯 + 热气罩 + 双层尾柱
        Transform meteorRoot, meteorShell, meteorHotCore, meteorHeatAura;
        Transform trailOuter, trailInner;
        // 4. 4 道破空音爆云环 + 动态点光源
        readonly Transform[] sonicRings = new Transform[SonicCount];
        Light firePointLight;
        // 5. 撞击破界爆炸层 + 32 碎石 + 3 蘑菇烟球 + 焦黑弹坑
        Transform groundCrater, impactDome, groundWaveRing, impactFlare;
        readonly Transform[] mushroomClouds = new Transform[3];
        readonly Transform[] debrisTransforms = new Transform[DebrisCount];
        readonly Vector3[] debrisVels = new Vector3[DebrisCount];
        readonly Vector3[] debrisSpinAxes = new Vector3[DebrisCount];
        readonly float[] debrisScales = new float[DebrisCount];

        readonly List<Material> ownedMaterials = new();
        Material shellMat, hotCoreMat, heatAuraMat, trailOuterMat, trailInnerMat;
        Material skyRiftDarkMat, skyRiftOuterMat, skyRiftInnerMat, skyBeamMat;
        Material warnOuterMat, warnInnerMat, warnCoreMat;
        readonly Material[] sonicMats = new Material[SonicCount];
        Material craterMat, impactDomeMat, groundWaveMat, addMat;
        readonly Material[] cloudMats = new Material[3];
        readonly Material[] debrisMats = new Material[DebrisCount];

        Texture2D rockAlbedoTex, rockEmisTex, riftSealTex, darkRiftTex, craterTex, flowTex, noiseTex, flareTex;
        Mesh rockMesh, discMesh, funnelBeamMesh, trailConeMesh, domeMesh, sonicRingMesh, crossFlareMesh, sphereMesh;

        MaterialPropertyBlock mpb;
        float elapsed = -1f;
        float nextTrailEmberT;
        float currentCeilingH = CeilingH_XR;
        float currentBoardScale = 1f;
        bool playing;
        bool impactTriggered;
        bool lastAllyBlue = true;

        static readonly float[] SonicPopU = { 0.175f, 0.245f, 0.305f, 0.355f };
        static readonly float[] SonicHeightRatios = { 0.80f, 0.56f, 0.33f, 0.13f };
        static readonly float[] SonicMaxRadii = { 0.24f, 0.28f, 0.33f, 0.38f };

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int OuterColorId = Shader.PropertyToID("_OuterColor");
        static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
        static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
        static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        /// <summary>按沙盘本地坐标触发一次 4.2 秒破顶巨型陨石演出。</summary>
        public void Trigger(Transform board, Vector3 localTarget = default, bool allyBlue = true, bool isXr = true)
        {
            if (!board) return;
            Prepare(board, localTarget, allyBlue, isXr);
            elapsed = 0f;
            nextTrailEmberT = 0f;
            impactTriggered = false;
            playing = true;
            ApplyProgress(0f);
            Debug.Log($"[WT-METEOR] Trigger target={localTarget} ceilingH={currentCeilingH:F2} isXr={isXr}");
        }

        /// <summary>供编辑器或验收脚本定格检查高潮帧（如坠落与撞击瞬间）。</summary>
        public void PreviewStaticAt(Transform board, float progress01, bool allyBlue = true, Vector3 localTarget = default, bool isXr = true)
        {
            if (!board) return;
            Prepare(board, localTarget, allyBlue, isXr);
            playing = false;
            elapsed = -1f;
            impactTriggered = false;
            ApplyProgress(Mathf.Clamp01(progress01));
        }

        /// <summary>立刻停止并隐藏全部陨石演出节点。</summary>
        public void HideAndReset()
        {
            playing = false;
            elapsed = -1f;
            if (firePointLight) firePointLight.enabled = false;
            if (rootGo) rootGo.SetActive(false);
        }

        void Update()
        {
            if (!playing || elapsed < 0f) return;

            elapsed += Time.deltaTime;
            float u = elapsed / Duration;
            if (u >= 1f)
            {
                HideAndReset();
                return;
            }

            // 坠落轨迹期沿陨石尾部持续洒出炽热火星与烟尘
            if (u >= 0.10f && u <= ImpactU && elapsed >= nextTrailEmberT)
            {
                nextTrailEmberT = elapsed + 0.045f;
                if (!hitFx) hitFx = FindAnyObjectByType<HitFx>();
                if (hitFx && meteorRoot)
                {
                    float kScale = boardRoot && boardRoot.lossyScale.x > 1e-4f ? boardRoot.lossyScale.x / BoardMap.BoardScale : 1f;
                    hitFx.EmberBurst(meteorRoot.position, new Color(1.0f, 0.45f, 0.12f, 1f), 4, 0.045f, 0.22f, 0.0085f, 0.90f, kScale);
                }
            }

            // 撞击瞬间的沙盘沉震 + 粒子大爆发 + 余烬溅射
            if (u >= ImpactU && !impactTriggered)
            {
                impactTriggered = true;
                Debug.Log("[WT-METEOR] Impact!");
                if (shakeHost && boardRoot)
                    shakeHost.PulseBoardShake(boardRoot, 0.55f, 0.0052f);

                if (!hitFx) hitFx = FindAnyObjectByType<HitFx>();
                if (hitFx && rootGo)
                {
                    float kScale = boardRoot && boardRoot.lossyScale.x > 1e-4f ? boardRoot.lossyScale.x / BoardMap.BoardScale : 1f;
                    Vector3 gPos = rootGo.transform.position;
                    hitFx.BurstSkybladeImpact(gPos, false, kScale * 1.45f);
                    hitFx.DustBurst(gPos, new Color(0.22f, 0.14f, 0.10f, 0.88f), 24, 0.045f, 0.28f, 0.075f, 0.085f, 1.25f, kScale * 1.3f);
                    hitFx.EmberBurst(gPos + Vector3.up * (0.04f * kScale), new Color(1.0f, 0.48f, 0.12f, 1f), 36, 0.16f, 0.34f, 0.0095f, 1.85f, kScale * 1.25f);
                }
            }

            ApplyProgress(u);
        }

        void OnDestroy()
        {
            if (rootGo) DestroyImmediate(rootGo);
            foreach (var m in ownedMaterials)
                if (m) DestroyImmediate(m);
            ownedMaterials.Clear();

            if (rockAlbedoTex) DestroyImmediate(rockAlbedoTex);
            if (rockEmisTex) DestroyImmediate(rockEmisTex);
            if (riftSealTex) DestroyImmediate(riftSealTex);
            if (darkRiftTex) DestroyImmediate(darkRiftTex);
            if (craterTex) DestroyImmediate(craterTex);
            if (flowTex) DestroyImmediate(flowTex);
            if (noiseTex) DestroyImmediate(noiseTex);
            if (flareTex) DestroyImmediate(flareTex);

            if (rockMesh) DestroyImmediate(rockMesh);
            if (discMesh) DestroyImmediate(discMesh);
            if (funnelBeamMesh) DestroyImmediate(funnelBeamMesh);
            if (trailConeMesh) DestroyImmediate(trailConeMesh);
            if (domeMesh) DestroyImmediate(domeMesh);
            if (sonicRingMesh) DestroyImmediate(sonicRingMesh);
            if (crossFlareMesh) DestroyImmediate(crossFlareMesh);
            if (sphereMesh) DestroyImmediate(sphereMesh);
        }

        void Prepare(Transform board, Vector3 localTarget, bool allyBlue, bool isXr)
        {
            boardRoot = board;
            lastAllyBlue = allyBlue;
            currentCeilingH = isXr ? CeilingH_XR : CeilingH_Desktop;

            BuildIfNeeded();
            SyncColors();

            // 每次触发时为 32 块飞溅碎石生成全新零 GC 抛物初速度（直接冲出桌沿散落客厅空气）
            var rng = new System.Random((int)(Time.realtimeSinceStartup * 1000f) ^ (allyBlue ? 0x1357 : 0x2468));
            for (int i = 0; i < DebrisCount; i++)
            {
                float ang = (float)(i / (float)DebrisCount * Mathf.PI * 2.0 + (rng.NextDouble() - 0.5) * 0.28);
                float horizSpeed = (float)(0.26 + rng.NextDouble() * 0.54);
                float vertSpeed = (float)(0.42 + rng.NextDouble() * 0.68);
                debrisVels[i] = new Vector3(Mathf.Cos(ang) * horizSpeed, vertSpeed, Mathf.Sin(ang) * horizSpeed);
                debrisSpinAxes[i] = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f).normalized;
                if (debrisSpinAxes[i].sqrMagnitude < 1e-4f) debrisSpinAxes[i] = Vector3.up;
                debrisScales[i] = (float)(0.025 + rng.NextDouble() * 0.024);
            }

            rootGo.transform.SetParent(board, false);
            float invScale = board.lossyScale.x > 1e-4f ? (BoardMap.BoardScale / board.lossyScale.x) : 1f;
            currentBoardScale = board.lossyScale.x > 1e-4f ? (board.lossyScale.x / BoardMap.BoardScale) : 1f;
            float localH = 0.012f;
            Vector3 p = localTarget == default ? new Vector3(0f, localH, 0.02f) : localTarget + Vector3.up * localH;
            rootGo.transform.localPosition = p;
            rootGo.transform.localRotation = Quaternion.identity;
            rootGo.transform.localScale = Vector3.one * invScale;

            // 根据当前天花板高度排布 4 道音爆环
            for (int i = 0; i < SonicCount; i++)
                if (sonicRings[i])
                    sonicRings[i].localPosition = new Vector3(0f, currentCeilingH * SonicHeightRatios[i], 0f);

            // 更新天花板破洞与向下光柱挂点
            if (skyRiftDark) skyRiftDark.localPosition = new Vector3(0f, currentCeilingH + 0.015f, 0f);
            if (skyRiftGlowOuter) skyRiftGlowOuter.localPosition = new Vector3(0f, currentCeilingH, 0f);
            if (skyRiftGlowInner) skyRiftGlowInner.localPosition = new Vector3(0f, currentCeilingH - 0.014f, 0f);
            if (skyBeam)
            {
                float beamH = Mathf.Min(1.05f, currentCeilingH * 0.62f);
                skyBeam.localPosition = new Vector3(0f, currentCeilingH - beamH, 0f);
                skyBeam.localScale = new Vector3(0.46f, beamH, 0.46f);
            }

            rootGo.SetActive(true);
        }

        void SyncColors()
        {
            void SetTheme(Material m, Color outer, Color core, Color edge)
            {
                if (!m) return;
                if (m.HasProperty(OuterColorId)) m.SetColor(OuterColorId, outer);
                if (m.HasProperty(CoreColorId)) m.SetColor(CoreColorId, core);
                if (m.HasProperty(EdgeColorId)) m.SetColor(EdgeColorId, edge);
            }

            Color riftPurple = lastAllyBlue ? new Color(0.14f, 0.04f, 0.24f, 1f) : new Color(0.18f, 0.03f, 0.08f, 1f);
            Color fireOrange = new Color(1.0f, 0.36f, 0.06f, 1f);
            Color fireGold = new Color(1.0f, 0.78f, 0.22f, 1f);
            Color hotWhite = new Color(1.0f, 0.96f, 0.80f, 1f);
            Color emberRed = new Color(0.95f, 0.16f, 0.04f, 1f);

            SetTheme(skyRiftDarkMat, new Color(0.04f, 0.01f, 0.07f, 1f), emberRed * 0.6f, fireOrange);
            SetTheme(skyRiftOuterMat, lastAllyBlue ? new Color(0.55f, 0.14f, 0.85f, 1f) : emberRed, fireGold, hotWhite);
            SetTheme(skyRiftInnerMat, emberRed, hotWhite, fireGold);
            SetTheme(skyBeamMat, riftPurple, fireOrange * 0.85f, fireGold);

            SetTheme(warnOuterMat, emberRed, fireGold, hotWhite);
            SetTheme(warnInnerMat, fireOrange, hotWhite, fireGold);
            SetTheme(warnCoreMat, fireOrange, hotWhite, fireGold);

            SetTheme(hotCoreMat, fireOrange, hotWhite, fireGold);
            SetTheme(heatAuraMat, emberRed, fireOrange, fireGold);
            SetTheme(trailOuterMat, emberRed, fireOrange, fireGold);
            SetTheme(trailInnerMat, fireOrange, hotWhite, fireGold);

            for (int i = 0; i < SonicCount; i++)
                SetTheme(sonicMats[i], i % 2 == 0 ? fireGold : fireOrange, hotWhite, hotWhite);

            SetTheme(craterMat, new Color(0.05f, 0.03f, 0.03f, 1f), emberRed * 0.85f, fireGold);
            SetTheme(impactDomeMat, fireOrange, hotWhite, fireGold);
            SetTheme(groundWaveMat, fireOrange, hotWhite, fireGold);

            for (int i = 0; i < 3; i++)
                SetTheme(cloudMats[i], i == 2 ? new Color(0.18f, 0.09f, 0.07f, 1f) : emberRed, fireGold, hotWhite);
        }

        Material MakeMagicMat(string mName, Texture2D mainTex, Vector4 scroll, float distort, float fresnel, float invFresnel,
            Vector4 vFade, float radialFade, float corePower, float intensity, float edgeGlow, bool alphaBlend, int queue)
        {
            var sh = Shader.Find("WarTable/MagicVfx") ?? Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh) { name = mName, renderQueue = queue, enableInstancing = true };
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", mainTex);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", mainTex);
            if (m.HasProperty("_NoiseTex")) m.SetTexture("_NoiseTex", noiseTex);
            if (mainTex && mainTex.wrapMode == TextureWrapMode.Clamp) { scroll.x = 0f; scroll.y = 0f; }
            if (m.HasProperty("_ScrollSpeed")) m.SetVector("_ScrollSpeed", scroll);
            if (m.HasProperty("_Distort")) m.SetFloat("_Distort", distort);
            if (m.HasProperty("_FresnelPower")) m.SetFloat("_FresnelPower", fresnel);
            if (m.HasProperty("_InvFresnel")) m.SetFloat("_InvFresnel", invFresnel);
            if (m.HasProperty("_VFade")) m.SetVector("_VFade", vFade);
            if (m.HasProperty("_RadialFade")) m.SetFloat("_RadialFade", radialFade);
            if (m.HasProperty("_CorePower")) m.SetFloat("_CorePower", corePower);
            if (m.HasProperty("_Intensity")) m.SetFloat("_Intensity", intensity);
            if (m.HasProperty("_Dissolve")) m.SetFloat("_Dissolve", 0f);
            if (m.HasProperty("_DissolveSoft")) m.SetFloat("_DissolveSoft", 0.16f);
            if (m.HasProperty("_EdgeGlow")) m.SetFloat("_EdgeGlow", edgeGlow);
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, Color.white);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)(alphaBlend ? BlendMode.OneMinusSrcAlpha : BlendMode.One));
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            ownedMaterials.Add(m);
            return m;
        }

        void BuildIfNeeded()
        {
            if (rootGo) return;

            mpb = new MaterialPropertyBlock();

            CreateLavaRockTextures(512, out rockAlbedoTex, out rockEmisTex);
            riftSealTex = CreateRiftSealTex(512);
            darkRiftTex = CreateDarkRiftTex(256);
            craterTex = CreateCraterTex(256);
            flowTex = CreateBeamFlowTex(256);
            noiseTex = CreateSeamlessNoiseTex(256);
            flareTex = CreateFlareTex(256);

            rockMesh = BuildCraggyRockSphereMesh(3, 0.18f);
            sphereMesh = BuildCraggyRockSphereMesh(2, 0.0f);
            discMesh = BuildDiscMesh(44);
            funnelBeamMesh = BuildFunnelBeamMesh(32, 6);
            trailConeMesh = BuildTrailConeMesh(28, 6);
            domeMesh = BuildHemisphereDomeMesh(28, 12);
            sonicRingMesh = BuildSonicRingMesh(36, 0.44f, 1.0f, 0.16f);
            crossFlareMesh = BuildCrossFlareMesh();

            // 焦黑熔岩岩石壳材质（复用经过 Android 实测稳健的 WarTable/StylizedMini）
            var miniShader = Shader.Find("WarTable/StylizedMini") ?? Shader.Find("Universal Render Pipeline/Lit");
            shellMat = new Material(miniShader) { name = "M_MeteorBasaltShell", enableInstancing = true };
            if (shellMat.HasProperty("_BaseMap")) shellMat.SetTexture("_BaseMap", rockAlbedoTex);
            if (shellMat.HasProperty("_BaseColor")) shellMat.SetColor("_BaseColor", Color.white);
            if (shellMat.HasProperty("_ShadowColor")) shellMat.SetColor("_ShadowColor", new Color(0.14f, 0.06f, 0.06f, 1f));
            if (shellMat.HasProperty("_RimColor")) shellMat.SetColor("_RimColor", new Color(1.0f, 0.45f, 0.10f, 1f));
            if (shellMat.HasProperty("_RimStrength")) shellMat.SetFloat("_RimStrength", 1.35f);
            if (shellMat.HasProperty("_Ambient")) shellMat.SetFloat("_Ambient", 0.35f);
            if (shellMat.HasProperty("_Gloss")) shellMat.SetFloat("_Gloss", 0.18f);
            if (shellMat.HasProperty("_EmissionMap")) shellMat.SetTexture("_EmissionMap", rockEmisTex);
            if (shellMat.HasProperty(EmissionColorId)) shellMat.SetColor(EmissionColorId, new Color(2.6f, 0.86f, 0.18f, 1f));
            ownedMaterials.Add(shellMat);

            // 炽热内核与大气热罩
            hotCoreMat = MakeMagicMat("M_MeteorHotCore", flowTex, new Vector4(0.35f, -1.6f, -0.4f, 1.9f),
                0.15f, 0f, 0f, Vector4.zero, 0f, 2.2f, 2.0f, 0f, alphaBlend: false, queue: 3170);
            heatAuraMat = MakeMagicMat("M_MeteorHeatAura", flowTex, new Vector4(-0.25f, 2.1f, 0.3f, -2.4f),
                0.18f, 0f, 2.5f, Vector4.zero, 0f, 1.8f, 1.55f, 0f, alphaBlend: false, queue: 3195);

            // 长 1.15m 双层烈焰尾柱
            trailOuterMat = MakeMagicMat("M_MeteorTrailOuter", flowTex, new Vector4(0.22f, 2.4f, -0.28f, 2.9f),
                0.18f, 1.9f, 0f, new Vector4(0.06f, 0.48f, 0f, 0f), 0f, 2.0f, 1.55f, 1.8f, alphaBlend: false, queue: 3188);
            trailInnerMat = MakeMagicMat("M_MeteorTrailInner", flowTex, new Vector4(-0.18f, 3.1f, 0.25f, 3.6f),
                0.14f, 1.4f, 0f, new Vector4(0.05f, 0.40f, 0f, 0f), 0f, 2.6f, 1.85f, 2.2f, alphaBlend: false, queue: 3192);

            // 天花板裂隙 + 倾泻雷暴光柱
            skyRiftDarkMat = MakeMagicMat("M_MeteorRiftDark", darkRiftTex, new Vector4(0f, 0f, -0.16f, 0.12f),
                0.09f, 0f, 0f, Vector4.zero, 1.0f, 4.2f, 1.2f, 0f, alphaBlend: true, queue: 3180);
            skyRiftOuterMat = MakeMagicMat("M_MeteorRiftOuter", riftSealTex, new Vector4(0f, 0f, 0.18f, -0.14f),
                0.03f, 0f, 0f, Vector4.zero, 1.0f, 1.8f, 1.45f, 2.2f, alphaBlend: false, queue: 3190);
            skyRiftInnerMat = MakeMagicMat("M_MeteorRiftInner", riftSealTex, new Vector4(0f, 0f, -0.22f, 0.18f),
                0.035f, 0f, 0f, Vector4.zero, 1.0f, 1.9f, 1.55f, 2.4f, alphaBlend: false, queue: 3192);
            skyBeamMat = MakeMagicMat("M_MeteorSkyBeam", flowTex, new Vector4(0.12f, -1.8f, -0.18f, -2.3f),
                0.12f, 2.1f, 0f, new Vector4(0.45f, 0.18f, 0f, 0f), 0f, 2.1f, 1.25f, 0f, alphaBlend: false, queue: 3182);

            // 地面预警双法阵
            warnOuterMat = MakeMagicMat("M_MeteorWarnOuter", riftSealTex, new Vector4(0f, 0f, 0.12f, -0.10f),
                0.015f, 0f, 0f, Vector4.zero, 1.0f, 2.0f, 1.35f, 1.8f, alphaBlend: false, queue: 3186);
            warnInnerMat = MakeMagicMat("M_MeteorWarnInner", riftSealTex, new Vector4(0f, 0f, -0.18f, 0.14f),
                0.018f, 0f, 0f, Vector4.zero, 1.0f, 2.1f, 1.45f, 2.0f, alphaBlend: false, queue: 3187);
            warnCoreMat = MakeMagicMat("M_MeteorWarnCore", darkRiftTex, new Vector4(0f, 0f, 0.15f, 0.12f),
                0.04f, 0f, 0f, Vector4.zero, 1.0f, 2.4f, 1.35f, 0f, alphaBlend: false, queue: 3185);

            // 4 道破空音爆云环
            for (int i = 0; i < SonicCount; i++)
                sonicMats[i] = MakeMagicMat("M_MeteorSonic_" + i, flowTex, new Vector4(0.20f, -0.7f, -0.22f, 0.6f),
                    0.10f, 0f, 0f, Vector4.zero, 0f, 1.9f, 1.45f, 2.2f, alphaBlend: false, queue: 3196 + i);

            // 地面弹坑 + 冲击波穹顶 + 超大贴地热浪环 + 3 蘑菇烟球 + 星芒
            craterMat = MakeMagicMat("M_MeteorCrater", craterTex, new Vector4(0f, 0f, 0.08f, -0.06f),
                0.025f, 0f, 0f, Vector4.zero, 1.0f, 4.4f, 1.35f, 0f, alphaBlend: true, queue: 3183);
            impactDomeMat = MakeMagicMat("M_MeteorImpactDome", flowTex, new Vector4(0.24f, -1.3f, -0.35f, -1.8f),
                0.15f, 0f, 2.5f, new Vector4(0.10f, 0f, 0f, 0f), 0f, 1.9f, 1.45f, 2.4f, alphaBlend: false, queue: 3200);
            groundWaveMat = MakeMagicMat("M_MeteorGroundWave", flowTex, new Vector4(0.28f, 1.0f, -0.32f, -1.4f),
                0.12f, 0f, 0f, Vector4.zero, 0f, 1.8f, 1.55f, 2.4f, alphaBlend: false, queue: 3202);

            for (int i = 0; i < 3; i++)
                cloudMats[i] = MakeMagicMat("M_MeteorMushroom_" + i, flowTex, new Vector4(0.18f, -1.2f, -0.22f, -1.5f),
                    0.18f, 1.3f, 0f, Vector4.zero, 0f, 2.2f, 1.40f, 2.0f, alphaBlend: false, queue: 3204 + i);

            var shSoft = Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
            addMat = new Material(shSoft) { name = "M_MeteorFlare", renderQueue = 3214, enableInstancing = true };
            if (addMat.HasProperty("_SrcBlend")) addMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (addMat.HasProperty("_DstBlend")) addMat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (addMat.HasProperty("_MainTex")) addMat.SetTexture("_MainTex", flareTex);
            ownedMaterials.Add(addMat);

            rootGo = new GameObject("SkyMeteorSpectacleRoot");
            rig = rootGo.transform;

            // 倾角 12°~14° 动感斜角坠落轴（既让玩家抬头看破顶裂隙，也让正前方平视视角完整追击砸落全貌）
            meteorAxis = new GameObject("SkyMeteorAxis").transform;
            meteorAxis.SetParent(rig, false);
            meteorAxis.localPosition = Vector3.zero;
            meteorAxis.localRotation = Quaternion.Euler(10f, 0f, -16f);

            // 1. 天花板撕裂异界裂隙
            skyRiftDark = CreateMeshNode("MeteorSkyRiftDark", discMesh, skyRiftDarkMat, meteorAxis, new Vector3(0f, currentCeilingH + 0.015f, 0f), new Vector3(0.58f, 1f, 0.58f));
            skyRiftGlowOuter = CreateMeshNode("MeteorSkyRiftOuter", discMesh, skyRiftOuterMat, meteorAxis, new Vector3(0f, currentCeilingH, 0f), new Vector3(0.62f, 1f, 0.62f));
            skyRiftGlowInner = CreateMeshNode("MeteorSkyRiftInner", discMesh, skyRiftInnerMat, meteorAxis, new Vector3(0f, currentCeilingH - 0.014f, 0f), new Vector3(0.42f, 1f, 0.42f));
            skyBeam = CreateMeshNode("MeteorSkyBeam", funnelBeamMesh, skyBeamMat, meteorAxis, new Vector3(0f, currentCeilingH - 0.85f, 0f), new Vector3(0.46f, 0.85f, 0.46f));

            // 2. 地面收缩预警
            warnOuter = CreateMeshNode("MeteorWarnOuter", discMesh, warnOuterMat, rig, Vector3.up * 0.004f, new Vector3(0.24f, 1f, 0.24f));
            warnInner = CreateMeshNode("MeteorWarnInner", discMesh, warnInnerMat, rig, Vector3.up * 0.0055f, new Vector3(0.16f, 1f, 0.16f));
            warnCore = CreateMeshNode("MeteorWarnCore", discMesh, warnCoreMat, rig, Vector3.up * 0.003f, new Vector3(0.14f, 1f, 0.14f));

            // 3. 巨型陨石本体 + 内核 + 热气罩 + 尾柱
            meteorRoot = new GameObject("MeteorBodyRoot").transform;
            meteorRoot.SetParent(meteorAxis, false);
            meteorShell = CreateMeshNode("MeteorRockShell", rockMesh, shellMat, meteorRoot, Vector3.zero, Vector3.one * 0.165f); // 直径 ~0.33m
            meteorHotCore = CreateMeshNode("MeteorHotCore", sphereMesh, hotCoreMat, meteorRoot, Vector3.zero, Vector3.one * 0.155f);
            meteorHeatAura = CreateMeshNode("MeteorHeatAura", sphereMesh, heatAuraMat, meteorRoot, Vector3.zero, Vector3.one * 0.205f);

            trailOuter = CreateMeshNode("MeteorTrailOuter", trailConeMesh, trailOuterMat, meteorRoot, Vector3.zero, new Vector3(0.21f, 1.15f, 0.21f));
            trailInner = CreateMeshNode("MeteorTrailInner", trailConeMesh, trailInnerMat, meteorRoot, Vector3.zero, new Vector3(0.135f, 0.92f, 0.135f));

            // 4. 4 道音爆云环 + 动态火光点光源
            for (int i = 0; i < SonicCount; i++)
                sonicRings[i] = CreateMeshNode("MeteorSonicRing_" + i, sonicRingMesh, sonicMats[i], meteorAxis, new Vector3(0f, currentCeilingH * SonicHeightRatios[i], 0f), Vector3.one * 0.02f);

            var lightGo = new GameObject("MeteorFirePointLight");
            lightGo.transform.SetParent(rig, false);
            firePointLight = lightGo.AddComponent<Light>();
            firePointLight.type = LightType.Point;
            firePointLight.shadows = LightShadows.None;
            firePointLight.color = new Color(1.0f, 0.42f, 0.10f, 1f);
            firePointLight.range = 2.6f;
            firePointLight.intensity = 0f;
            firePointLight.enabled = false;

            // 5. 撞击焦坑 + 冲击波穹顶 + 破界大热浪环 + 星芒 + 蘑菇烟球 + 32 碎石
            groundCrater = CreateMeshNode("MeteorGroundCrater", discMesh, craterMat, rig, Vector3.up * 0.0035f, new Vector3(0.22f, 1f, 0.22f));
            impactDome = CreateMeshNode("MeteorImpactDome", domeMesh, impactDomeMat, rig, Vector3.up * 0.002f, Vector3.one * 0.05f);
            groundWaveRing = CreateMeshNode("MeteorGroundWaveRing", sonicRingMesh, groundWaveMat, rig, Vector3.up * 0.008f, Vector3.one * 0.05f);
            impactFlare = CreateMeshNode("MeteorImpactFlare", crossFlareMesh, addMat, rig, Vector3.up * 0.045f, Vector3.one * 0.02f);

            for (int i = 0; i < 3; i++)
                mushroomClouds[i] = CreateMeshNode("MeteorMushroomCloud_" + i, sphereMesh, cloudMats[i], rig, Vector3.up * 0.04f, Vector3.one * 0.06f);

            for (int i = 0; i < DebrisCount; i++)
            {
                var dm = new Material(shellMat) { name = "M_MeteorDebris_" + i };
                ownedMaterials.Add(dm);
                debrisMats[i] = dm;
                debrisTransforms[i] = CreateMeshNode("MeteorDebris_" + i, rockMesh, dm, rig, Vector3.zero, Vector3.one * 0.03f);
                debrisTransforms[i].gameObject.SetActive(false);
            }
        }

        void SetRendererColor(Transform t, Color col)
        {
            if (!t) return;
            var mr = t.GetComponent<MeshRenderer>();
            if (!mr) return;
            mpb.Clear();
            mpb.SetColor(BaseColorId, col);
            mr.SetPropertyBlock(mpb);
        }

        void ApplyProgress(float u)
        {
            if (!rootGo) return;

            // 1. 天花板时空裂隙（u=0.00~0.58 持续撕裂翻涌，撞击后逐渐闭合）
            float riftFade = u < 0.11f ? SmoothEdge(0f, 0.11f, u) : u > 0.44f ? Mathf.Clamp01(1f - SmoothEdge(0.44f, 0.62f, u)) : 1f;
            float riftScale = Mathf.Lerp(0.22f, 1.0f, SmoothEdge(0f, 0.15f, u));
            float riftDissolve = u > 0.44f ? Mathf.Clamp01((u - 0.44f) / 0.18f) : 0f;

            if (skyRiftDark)
            {
                bool vis = riftFade > 0.01f;
                skyRiftDark.gameObject.SetActive(vis);
                if (vis)
                {
                    skyRiftDark.localScale = new Vector3(0.72f * riftScale, 1f, 0.72f * riftScale);
                    skyRiftDark.localRotation = Quaternion.Euler(0f, -u * 120f, 0f);
                    skyRiftDarkMat.SetFloat(DissolveId, riftDissolve);
                    SetRendererColor(skyRiftDark, new Color(1f, 1f, 1f, riftFade * 0.94f));
                }
            }
            if (skyRiftGlowOuter && skyRiftGlowInner)
            {
                bool vis = riftFade > 0.01f;
                skyRiftGlowOuter.gameObject.SetActive(vis);
                skyRiftGlowInner.gameObject.SetActive(vis);
                if (vis)
                {
                    skyRiftGlowOuter.localScale = new Vector3(0.78f * riftScale, 1f, 0.78f * riftScale);
                    skyRiftGlowInner.localScale = new Vector3(0.54f * riftScale, 1f, 0.54f * riftScale);
                    skyRiftGlowOuter.localRotation = Quaternion.Euler(0f, u * 160f, 0f);
                    skyRiftGlowInner.localRotation = Quaternion.Euler(0f, -u * 240f, 0f);
                    skyRiftOuterMat.SetFloat(DissolveId, riftDissolve);
                    skyRiftInnerMat.SetFloat(DissolveId, riftDissolve);
                    SetRendererColor(skyRiftGlowOuter, new Color(1f, 1f, 1f, riftFade * 0.95f));
                    SetRendererColor(skyRiftGlowInner, new Color(1f, 1f, 1f, riftFade));
                }
            }
            if (skyBeam)
            {
                float beamA = u < 0.10f ? SmoothEdge(0.02f, 0.10f, u) : u > 0.36f ? Mathf.Clamp01(1f - (u - 0.36f) / 0.12f) : 1f;
                bool bVis = beamA > 0.01f;
                skyBeam.gameObject.SetActive(bVis);
                if (bVis)
                {
                    skyBeam.localRotation = Quaternion.Euler(0f, u * 200f, 0f);
                    skyBeamMat.SetFloat(DissolveId, u > 0.36f ? Mathf.Clamp01((u - 0.36f) / 0.12f) : 0f);
                    SetRendererColor(skyBeam, new Color(1f, 1f, 1f, beamA * 0.72f));
                }
            }

            // 2. 地面收缩预警法阵（u=0.00~ImpactU 不断收缩升温）
            bool showWarn = u < ImpactU + 0.04f;
            if (warnOuter && warnInner && warnCore)
            {
                warnOuter.gameObject.SetActive(showWarn);
                warnInner.gameObject.SetActive(showWarn);
                warnCore.gameObject.SetActive(showWarn);
                if (showWarn)
                {
                    float wT = Mathf.Clamp01(u / ImpactU);
                    float pulse = 0.75f + 0.25f * Mathf.Sin(u * 48f);
                    float wFade = u > ImpactU ? Mathf.Clamp01(1f - (u - ImpactU) / 0.04f) : SmoothEdge(0f, 0.06f, u);
                    float rOut = Mathf.Lerp(0.27f, 0.14f, wT);
                    float rIn = Mathf.Lerp(0.18f, 0.09f, wT);
                    warnOuter.localScale = new Vector3(rOut, 1f, rOut);
                    warnInner.localScale = new Vector3(rIn, 1f, rIn);
                    warnCore.localScale = new Vector3(rOut * 0.9f, 1f, rOut * 0.9f);
                    warnOuter.localRotation = Quaternion.Euler(0f, u * 220f, 0f);
                    warnInner.localRotation = Quaternion.Euler(0f, -u * 320f, 0f);
                    SetRendererColor(warnOuter, new Color(1f, 1f, 1f, wFade * 0.92f));
                    SetRendererColor(warnInner, new Color(1f, 1f, 1f, wFade * 0.95f));
                    SetRendererColor(warnCore, new Color(1f, 1f, 1f, wFade * pulse * 0.75f));
                }
            }

            // 3. 巨型陨石本体与尾柱下坠（u=0.08~0.42）
            Vector3 meteorWorldOrLocalPos = new Vector3(0f, currentCeilingH, 0f);
            float meteorAlpha = 0f;
            if (meteorRoot)
            {
                bool showMeteor = u >= 0.07f && u <= ImpactU + 0.035f;
                meteorRoot.gameObject.SetActive(showMeteor);
                if (showMeteor)
                {
                    float tFall = Mathf.Clamp01((u - 0.09f) / (ImpactU - 0.09f));
                    float easeFall = Mathf.Pow(tFall, 1.65f);
                    float curY = u < 0.09f
                        ? currentCeilingH + 0.06f
                        : Mathf.Lerp(currentCeilingH, 0.055f, easeFall);
                    float popScale = u < 0.14f ? Mathf.Lerp(0.32f, 1.0f, SmoothEdge(0.07f, 0.14f, u)) : 1.0f;
                    float postFade = u > ImpactU ? Mathf.Clamp01(1f - (u - ImpactU) / 0.035f) : 1.0f;
                    meteorAlpha = postFade;

                    meteorWorldOrLocalPos = new Vector3(0f, curY, 0f);
                    meteorRoot.localPosition = meteorWorldOrLocalPos;
                    meteorRoot.localScale = Vector3.one * popScale;

                    // 岩石壳高转速翻滚 + 熔岩裂纹随撞击逼近越来越炽亮
                    if (meteorShell)
                    {
                        meteorShell.localRotation = Quaternion.Euler(u * 520f, u * 780f, u * 310f);
                        float emisPow = Mathf.Lerp(2.2f, 3.8f, tFall);
                        mpb.Clear();
                        mpb.SetColor(EmissionColorId, new Color(1.0f * emisPow, 0.36f * emisPow, 0.08f * emisPow, 1f));
                        var mr = meteorShell.GetComponent<MeshRenderer>();
                        if (mr) mr.SetPropertyBlock(mpb);
                    }
                    if (meteorHotCore)
                    {
                        meteorHotCore.localRotation = Quaternion.Euler(-u * 360f, u * 450f, 0f);
                        SetRendererColor(meteorHotCore, new Color(1f, 1f, 1f, postFade * 0.95f));
                    }
                    if (meteorHeatAura)
                    {
                        meteorHeatAura.localScale = Vector3.one * (0.205f + 0.015f * Mathf.Sin(u * 60f));
                        SetRendererColor(meteorHeatAura, new Color(1f, 1f, 1f, postFade * 0.85f));
                    }

                    // 1.15m 翻滚烈焰尾柱随加速不断拉长
                    float trailLenRatio = Mathf.Lerp(0.28f, 1.0f, SmoothEdge(0.08f, 0.24f, u));
                    float trailFade = postFade * SmoothEdge(0.08f, 0.14f, u);
                    if (trailOuter)
                    {
                        trailOuter.localScale = new Vector3(0.21f, 1.15f * trailLenRatio, 0.21f);
                        trailOuter.localRotation = Quaternion.Euler(0f, u * 480f, 0f);
                        SetRendererColor(trailOuter, new Color(1f, 1f, 1f, trailFade * 0.88f));
                    }
                    if (trailInner)
                    {
                        trailInner.localScale = new Vector3(0.135f, 0.92f * trailLenRatio, 0.135f);
                        trailInner.localRotation = Quaternion.Euler(0f, -u * 620f, 0f);
                        SetRendererColor(trailInner, new Color(1f, 1f, 1f, trailFade * 0.95f));
                    }
                }
            }

            // 4. 4 道空间破空音爆云环
            for (int i = 0; i < SonicCount; i++)
            {
                var ring = sonicRings[i];
                if (!ring) continue;
                float ru = (u - SonicPopU[i]) / 0.16f;
                bool rVis = ru > 0.001f && ru < 1.0f;
                ring.gameObject.SetActive(rVis);
                if (!rVis) continue;
                float ease = 1f - (1f - ru) * (1f - ru);
                float rad = Mathf.Lerp(0.055f, SonicMaxRadii[i], ease);
                ring.localScale = new Vector3(rad, 0.032f * (1f - 0.35f * ru), rad);
                ring.localRotation = Quaternion.Euler(0f, ru * (i % 2 == 0 ? 180f : -180f), 0f);
                sonicMats[i].SetFloat(DissolveId, Mathf.Clamp01(ru * 1.12f - 0.08f));
                SetRendererColor(ring, new Color(1f, 1f, 1f, (1f - ru) * 0.92f));
            }

            // 实时火光 PointLight（随下坠逼近沙盘不断增亮，撞击瞬间峰值染红全沙盘与墙面，随后余温衰减）
            if (firePointLight)
            {
                float lightInt;
                Vector3 lightLocalPos;
                if (u < ImpactU)
                {
                    float tFall = Mathf.Clamp01((u - 0.08f) / (ImpactU - 0.08f));
                    lightInt = Mathf.Lerp(1.2f, 5.8f, tFall * tFall);
                    lightLocalPos = meteorAxis.localRotation * new Vector3(0f, Mathf.Max(0.16f, meteorWorldOrLocalPos.y * 0.72f), 0f);
                }
                else
                {
                    float postU = (u - ImpactU) / (1f - ImpactU);
                    lightInt = postU < 0.12f
                        ? Mathf.Lerp(5.8f, 9.5f, postU / 0.12f)
                        : 9.5f * Mathf.Pow(1f - Mathf.Clamp01((postU - 0.12f) / 0.88f), 2.1f);
                    lightLocalPos = Vector3.up * Mathf.Lerp(0.18f, 0.08f, postU);
                }
                firePointLight.enabled = lightInt > 0.05f;
                firePointLight.transform.localPosition = lightLocalPos;
                firePointLight.range = 2.6f * currentBoardScale;
                firePointLight.intensity = lightInt;
            }

            // 5. 撞击焦黑熔岩弹坑（直径 0.44m，u=0.40~1.00 余温慢慢冷却）
            if (groundCrater)
            {
                float cU = Mathf.Clamp01((u - ImpactU) / (1f - ImpactU));
                bool cVis = cU > 0.001f && cU < 0.99f;
                groundCrater.gameObject.SetActive(cVis);
                if (cVis)
                {
                    float pop = cU < 0.06f ? Mathf.Lerp(0.45f, 1f, cU / 0.06f) : 1f;
                    float fade = cU > 0.65f ? Mathf.Clamp01(1f - (cU - 0.65f) / 0.35f) : 1f;
                    float rad = 0.22f * pop; // 半径 0.22m -> 直径 0.44m
                    groundCrater.localScale = new Vector3(rad, 1f, rad);
                    groundCrater.localRotation = Quaternion.Euler(0f, 24f, 0f);
                    float coolHeat = Mathf.Lerp(1.55f, 0.35f, SmoothEdge(0.05f, 0.85f, cU));
                    craterMat.SetColor(CoreColorId, new Color(1.0f, 0.26f, 0.05f, 1f) * coolHeat);
                    SetRendererColor(groundCrater, new Color(1f, 1f, 1f, 0.94f * fade));
                }
            }

            // 6. 巨型火焰冲击波穹顶（半径扩至 0.58m）+ 超大贴地热浪冲击波环（扩至 0.82m 冲出沙盘边缘）
            if (impactDome)
            {
                float dU = Mathf.Clamp01((u - ImpactU) / 0.26f);
                bool dVis = dU > 0.001f && dU < 0.99f;
                impactDome.gameObject.SetActive(dVis);
                if (dVis)
                {
                    float ease = 1f - (1f - dU) * (1f - dU);
                    float rad = Mathf.Lerp(0.06f, 0.58f, ease);
                    impactDome.localScale = new Vector3(rad, rad * 0.58f, rad);
                    impactDome.localRotation = Quaternion.Euler(0f, dU * 110f, 0f);
                    impactDomeMat.SetFloat(DissolveId, Mathf.Pow(dU, 1.4f));
                    SetRendererColor(impactDome, new Color(1f, 1f, 1f, (1f - dU) * 0.96f));
                }
            }

            if (groundWaveRing)
            {
                float wU = Mathf.Clamp01((u - ImpactU) / 0.22f);
                bool wVis = wU > 0.001f && wU < 0.99f;
                groundWaveRing.gameObject.SetActive(wVis);
                if (wVis)
                {
                    float ease = 1f - (1f - wU) * (1f - wU);
                    float rad = Mathf.Lerp(0.06f, 0.82f, ease); // 直接冲出桌沿悬在客厅空气中
                    groundWaveRing.localScale = new Vector3(rad, 0.025f, rad);
                    groundWaveRing.localRotation = Quaternion.Euler(0f, wU * 160f, 0f);
                    groundWaveMat.SetFloat(DissolveId, Mathf.Clamp01(wU * 1.15f - 0.08f));
                    SetRendererColor(groundWaveRing, new Color(1f, 1f, 1f, (1f - wU) * 0.98f));
                }
            }

            if (impactFlare)
            {
                float fU = Mathf.Clamp01((u - ImpactU) / 0.12f);
                bool fVis = fU > 0.001f && fU < 0.99f;
                impactFlare.gameObject.SetActive(fVis);
                if (fVis)
                {
                    float fs = fU < 0.22f ? Mathf.Lerp(0.05f, 0.28f, fU / 0.22f) : Mathf.Lerp(0.28f, 0.02f, (fU - 0.22f) / 0.78f);
                    float fa = fU < 0.16f ? fU / 0.16f : Mathf.Pow(1f - (fU - 0.16f) / 0.84f, 1.35f);
                    impactFlare.localScale = Vector3.one * fs;
                    impactFlare.localRotation = Quaternion.Euler(0f, fU * 140f, 0f);
                    SetRendererColor(impactFlare, new Color(1.0f, 0.82f, 0.38f, 1f) * (fa * 0.95f));
                }
            }

            // 3 团翻涌上升火焰蘑菇烟球
            for (int i = 0; i < 3; i++)
            {
                var cl = mushroomClouds[i];
                if (!cl) continue;
                float cU = Mathf.Clamp01((u - (ImpactU + i * 0.028f)) / 0.42f);
                bool cVis = cU > 0.001f && cU < 0.99f;
                cl.gameObject.SetActive(cVis);
                if (!cVis) continue;
                float riseH = Mathf.Lerp(0.05f + i * 0.03f, 0.34f + i * 0.14f, 1f - (1f - cU) * (1f - cU));
                float rScale = Mathf.Lerp(0.075f, 0.165f + i * 0.035f, SmoothEdge(0f, 0.55f, cU));
                cl.localPosition = new Vector3((i - 1) * 0.03f, riseH, (i % 2 == 0 ? 1f : -1f) * 0.02f);
                cl.localScale = new Vector3(rScale * 1.15f, rScale * 0.85f, rScale * 1.15f);
                cl.localRotation = Quaternion.Euler(0f, cU * (90f + i * 45f), 0f);
                cloudMats[i].SetFloat(DissolveId, SmoothEdge(0.32f, 0.98f, cU));
                SetRendererColor(cl, new Color(1f, 1f, 1f, Mathf.Pow(1f - cU, 1.15f) * 0.86f));
            }

            // 32 块燃烧飞溅碎岩块（抛物线冲出沙盘边缘，空中翻滚冷却熄灭）
            float postSec = (u - ImpactU) * Duration;
            const float Gravity = 1.45f;
            for (int i = 0; i < DebrisCount; i++)
            {
                var dtT = debrisTransforms[i];
                if (!dtT) continue;
                bool dVis = u >= ImpactU && postSec < 1.65f;
                if (!dVis) { dtT.gameObject.SetActive(false); continue; }

                float f = postSec / 1.65f;
                Vector3 pos = debrisVels[i] * postSec + new Vector3(0f, -0.5f * Gravity * postSec * postSec + 0.035f, 0f);
                float fadeScale = debrisScales[i] * Mathf.Clamp01(1f - f * f);
                if (fadeScale < 0.002f) { dtT.gameObject.SetActive(false); continue; }

                dtT.gameObject.SetActive(true);
                dtT.localPosition = pos;
                dtT.localScale = Vector3.one * fadeScale;
                dtT.localRotation = Quaternion.AngleAxis(postSec * 520f, debrisSpinAxes[i]);
                float heat = Mathf.Lerp(2.4f, 0.15f, SmoothEdge(0.10f, 0.85f, f));
                mpb.Clear();
                mpb.SetColor(EmissionColorId, new Color(1.0f * heat, 0.35f * heat, 0.06f * heat, 1f));
                var dmr = dtT.GetComponent<MeshRenderer>();
                if (dmr) dmr.SetPropertyBlock(mpb);
            }
        }

        Transform CreateMeshNode(string n, Mesh mesh, Material mat, Transform parent, Vector3 pos, Vector3 scale)
        {
            var go = new GameObject(n);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go.transform;
        }

        /// <summary>生成多阶细分 Icosphere 并叠加三频 3D 凹凸噪点，形成崎岖粗犷的玄武岩巨石。</summary>
        static Mesh BuildCraggyRockSphereMesh(int subdivisions, float cragAmp)
        {
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            var verts = new List<Vector3>
            {
                new Vector3(-1,  t,  0).normalized, new Vector3( 1,  t,  0).normalized,
                new Vector3(-1, -t,  0).normalized, new Vector3( 1, -t,  0).normalized,
                new Vector3( 0, -1,  t).normalized, new Vector3( 0,  1,  t).normalized,
                new Vector3( 0, -1, -t).normalized, new Vector3( 0,  1, -t).normalized,
                new Vector3( t,  0, -1).normalized, new Vector3( t,  0,  1).normalized,
                new Vector3(-t,  0, -1).normalized, new Vector3(-t,  0,  1).normalized
            };
            var tris = new List<int>
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
                1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
                4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
            };

            var midCache = new Dictionary<long, int>();
            int GetMid(int i1, int i2)
            {
                long a = Mathf.Min(i1, i2), b = Mathf.Max(i1, i2);
                long key = (a << 32) | (uint)b;
                if (midCache.TryGetValue(key, out int idx)) return idx;
                Vector3 m = ((verts[i1] + verts[i2]) * 0.5f).normalized;
                idx = verts.Count;
                verts.Add(m);
                midCache[key] = idx;
                return idx;
            }

            for (int s = 0; s < subdivisions; s++)
            {
                var next = new List<int>(tris.Count * 4);
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                    int ab = GetMid(a, b), bc = GetMid(b, c), ca = GetMid(c, a);
                    next.Add(a); next.Add(ab); next.Add(ca);
                    next.Add(b); next.Add(bc); next.Add(ab);
                    next.Add(c); next.Add(ca); next.Add(bc);
                    next.Add(ab); next.Add(bc); next.Add(ca);
                }
                tris = next;
            }

            var uvs = new Vector2[verts.Count];
            var cols = new Color[verts.Count];
            for (int i = 0; i < verts.Count; i++)
            {
                Vector3 n = verts[i].normalized;
                uvs[i] = new Vector2(0.5f + Mathf.Atan2(n.z, n.x) / (Mathf.PI * 2f), 0.5f + Mathf.Asin(Mathf.Clamp(n.y, -1f, 1f)) / Mathf.PI);

                if (cragAmp > 0f)
                {
                    float f1 = Mathf.Sin(n.x * 3.8f + n.y * 2.7f) * Mathf.Cos(n.z * 3.4f - n.x * 1.9f);
                    float f2 = Mathf.Sin(n.y * 7.5f - n.z * 6.2f) * Mathf.Sin(n.x * 6.9f + n.y * 4.1f);
                    float f3 = Mathf.Cos(n.x * 13f + n.y * 11f - n.z * 12f);
                    float disp = 1f + cragAmp * (0.58f * f1 + 0.28f * f2 + 0.14f * f3);
                    verts[i] = n * disp;
                }
                else
                {
                    verts[i] = n;
                }
                cols[i] = Color.white;
            }

            var mesh = new Mesh { name = cragAmp > 0f ? "CraggyMeteorRockMesh" : "MeteorSphereMesh" };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, new List<Vector2>(uvs));
            mesh.SetColors(new List<Color>(cols));
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildDiscMesh(int segs)
        {
            var m = new Mesh { name = "MeteorDisc" };
            var v = new Vector3[segs + 2];
            var u = new Vector2[segs + 2];
            var c = new Color[segs + 2];
            var t = new int[segs * 3];
            v[0] = Vector3.zero; u[0] = new Vector2(0.5f, 0.5f); c[0] = Color.white;
            for (int i = 0; i <= segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                v[i + 1] = new Vector3(cs, 0f, sn);
                u[i + 1] = new Vector2(0.5f + cs * 0.5f, 0.5f + sn * 0.5f);
                c[i + 1] = Color.white;
                if (i < segs) { t[i * 3] = 0; t[i * 3 + 1] = i + 2; t[i * 3 + 2] = i + 1; }
            }
            m.vertices = v; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static Mesh BuildFunnelBeamMesh(int segs, int rings)
        {
            var m = new Mesh { name = "MeteorSkyBeamCone" };
            int cols = segs + 1, rows = rings + 1;
            var v = new Vector3[cols * rows];
            var u = new Vector2[cols * rows];
            var c = new Color[cols * rows];
            var t = new int[segs * rings * 6];
            for (int r = 0; r <= rings; r++)
            {
                float fy = r / (float)rings;
                float rad = Mathf.Lerp(0.32f, 1.0f, Mathf.Pow(fy, 0.8f));
                for (int i = 0; i <= segs; i++)
                {
                    float a = i * (Mathf.PI * 2f / segs);
                    int idx = r * cols + i;
                    v[idx] = new Vector3(Mathf.Cos(a) * rad, fy, Mathf.Sin(a) * rad);
                    u[idx] = new Vector2((float)i / segs, fy);
                    c[idx] = Color.white;
                }
            }
            int ti = 0;
            for (int r = 0; r < rings; r++)
                for (int i = 0; i < segs; i++)
                {
                    int k = r * cols + i;
                    t[ti++] = k; t[ti++] = k + cols; t[ti++] = k + 1;
                    t[ti++] = k + 1; t[ti++] = k + cols; t[ti++] = k + cols + 1;
                }
            m.vertices = v; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        /// <summary>向陨石尾端（+Y 方向）伸展并收尖的长尾烈焰锥网格。</summary>
        static Mesh BuildTrailConeMesh(int segs, int rings)
        {
            var m = new Mesh { name = "MeteorFlameTrailCone" };
            int cols = segs + 1, rows = rings + 1;
            var v = new Vector3[cols * rows];
            var u = new Vector2[cols * rows];
            var c = new Color[cols * rows];
            var t = new int[segs * rings * 6];
            for (int r = 0; r <= rings; r++)
            {
                float fy = r / (float)rings;
                float rad = Mathf.Lerp(1.0f, 0.12f, Mathf.Pow(fy, 0.78f));
                for (int i = 0; i <= segs; i++)
                {
                    float a = i * (Mathf.PI * 2f / segs);
                    int idx = r * cols + i;
                    v[idx] = new Vector3(Mathf.Cos(a) * rad, fy, Mathf.Sin(a) * rad);
                    u[idx] = new Vector2((float)i / segs, fy);
                    c[idx] = new Color(1f, 1f, 1f, Mathf.Clamp01(1f - fy * 0.65f));
                }
            }
            int ti = 0;
            for (int r = 0; r < rings; r++)
                for (int i = 0; i < segs; i++)
                {
                    int k = r * cols + i;
                    t[ti++] = k; t[ti++] = k + cols; t[ti++] = k + 1;
                    t[ti++] = k + 1; t[ti++] = k + cols; t[ti++] = k + cols + 1;
                }
            m.vertices = v; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static Mesh BuildSonicRingMesh(int segs, float innerR, float outerR, float domeLift)
        {
            var m = new Mesh { name = "MeteorSonicRing" };
            int cols = segs + 1;
            float midR = Mathf.Lerp(innerR, outerR, 0.45f);
            var v = new Vector3[cols * 3];
            var u = new Vector2[cols * 3];
            var c = new Color[cols * 3];
            var t = new int[segs * 12];
            for (int i = 0; i <= segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                v[i] = new Vector3(cs * innerR, 0f, sn * innerR);
                v[cols + i] = new Vector3(cs * midR, domeLift, sn * midR);
                v[cols * 2 + i] = new Vector3(cs * outerR, 0f, sn * outerR);
                u[i] = new Vector2((float)i / segs, 0.1f);
                u[cols + i] = new Vector2((float)i / segs, 0.55f);
                u[cols * 2 + i] = new Vector2((float)i / segs, 0.95f);
                c[i] = new Color(0.75f, 0.75f, 0.75f, 0f);
                c[cols + i] = Color.white;
                c[cols * 2 + i] = new Color(0.75f, 0.75f, 0.75f, 0f);
            }
            int ti = 0;
            for (int r = 0; r < 2; r++)
                for (int i = 0; i < segs; i++)
                {
                    int k = r * cols + i;
                    t[ti++] = k; t[ti++] = k + cols; t[ti++] = k + 1;
                    t[ti++] = k + 1; t[ti++] = k + cols; t[ti++] = k + cols + 1;
                }
            m.vertices = v; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static Mesh BuildHemisphereDomeMesh(int segs, int rings)
        {
            var m = new Mesh { name = "MeteorDome" };
            int cols = segs + 1, rows = rings + 1;
            var v = new Vector3[cols * rows];
            var n = new Vector3[cols * rows];
            var u = new Vector2[cols * rows];
            var c = new Color[cols * rows];
            var t = new int[segs * rings * 6];
            for (int r = 0; r <= rings; r++)
            {
                float fy = r / (float)rings;
                float lat = fy * Mathf.PI * 0.5f;
                float ringR = Mathf.Cos(lat), h = Mathf.Sin(lat);
                for (int i = 0; i <= segs; i++)
                {
                    float a = i * (Mathf.PI * 2f / segs);
                    Vector3 p = new(Mathf.Cos(a) * ringR, h, Mathf.Sin(a) * ringR);
                    int idx = r * cols + i;
                    v[idx] = p; n[idx] = p.normalized;
                    u[idx] = new Vector2((float)i / segs, fy); c[idx] = Color.white;
                }
            }
            int ti = 0;
            for (int r = 0; r < rings; r++)
                for (int i = 0; i < segs; i++)
                {
                    int k = r * cols + i;
                    t[ti++] = k; t[ti++] = k + cols; t[ti++] = k + 1;
                    t[ti++] = k + 1; t[ti++] = k + cols; t[ti++] = k + cols + 1;
                }
            m.vertices = v; m.normals = n; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildCrossFlareMesh()
        {
            var m = new Mesh { name = "MeteorCrossFlare" };
            m.vertices = new[]
            {
                new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f),
                new Vector3(0f, -1f, -1f), new Vector3(0f, -1f, 1f), new Vector3(0f, 1f, 1f), new Vector3(0f, 1f, -1f),
                new Vector3(-1f, 0f, -1f), new Vector3(1f, 0f, -1f), new Vector3(1f, 0f, 1f), new Vector3(-1f, 0f, 1f)
            };
            m.uv = new[]
            {
                new Vector2(0,0), new Vector2(1,0), new Vector2(1,1), new Vector2(0,1),
                new Vector2(0,0), new Vector2(1,0), new Vector2(1,1), new Vector2(0,1),
                new Vector2(0,0), new Vector2(1,0), new Vector2(1,1), new Vector2(0,1)
            };
            var cols = new Color[12];
            for (int i = 0; i < 12; i++) cols[i] = Color.white;
            m.colors = cols;
            m.triangles = new[] { 0,1,2, 0,2,3, 4,5,6, 4,6,7, 8,9,10, 8,10,11 };
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static float SmoothEdge(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        /// <summary>程序化生成 512×512 焦黑龟裂玄武岩基底图与深邃高温熔岩裂缝自发光遮罩图。</summary>
        static void CreateLavaRockTextures(int s, out Texture2D albedo, out Texture2D emis)
        {
            albedo = new Texture2D(s, s, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "MeteorRockAlbedo512" };
            emis = new Texture2D(s, s, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "MeteorRockEmis512" };
            var pxA = new Color[s * s];
            var pxE = new Color[s * s];

            for (int y = 0; y < s; y++)
            {
                float v = y / (float)s * Mathf.PI * 2f;
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)s * Mathf.PI * 2f;
                    // 多频叠加 Voronoi/正弦伪龟裂网
                    float c1 = Mathf.Abs(Mathf.Sin(u * 4f + Mathf.Sin(v * 3f) * 1.1f) + Mathf.Cos(v * 4f - Mathf.Cos(u * 2f) * 0.9f)) * 0.5f;
                    float c2 = Mathf.Abs(Mathf.Sin(u * 7f - v * 5f + 0.8f)) * 0.7f + Mathf.Abs(Mathf.Cos(u * 5f + v * 8f)) * 0.3f;
                    float crack = Mathf.Exp(-c1 * c1 * 18f) * 0.85f + Mathf.Exp(-c2 * c2 * 24f) * 0.65f;
                    crack = Mathf.Clamp01(crack);

                    float grain = 0.5f + 0.3f * Mathf.Sin(u * 13f + v * 9f) + 0.2f * Mathf.Cos(u * 19f - v * 17f);
                    float rockLum = Mathf.Lerp(0.11f, 0.28f, grain) * (1f - 0.55f * crack);
                    Color rockCol = new(rockLum * 1.18f, rockLum * 0.88f, rockLum * 0.78f, 1f);
                    Color seamTint = new(0.88f, 0.28f, 0.05f, 1f);
                    pxA[y * s + x] = Color.Lerp(rockCol, seamTint, crack * 0.72f);

                    float eVal = Mathf.Pow(crack, 1.35f);
                    pxE[y * s + x] = new Color(eVal, eVal * 0.78f, eVal * 0.42f, 1f);
                }
            }
            albedo.SetPixels(pxA); albedo.Apply(true, true);
            emis.SetPixels(pxE); emis.Apply(true, true);
        }

        static Texture2D CreateRiftSealTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MeteorRiftSeal512" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y + 0.5f) / s * 2f - 1f;
                for (int x = 0; x < s; x++)
                {
                    float nx = (x + 0.5f) / s * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    if (r > 0.96f) { px[y * s + x] = Color.clear; continue; }
                    float ang = Mathf.Atan2(ny, nx);
                    float outer = Mathf.Exp(-Mathf.Pow((r - 0.86f) * 48f, 2f));
                    float inner = Mathf.Exp(-Mathf.Pow((r - 0.62f) * 52f, 2f)) * 0.88f;
                    float arcs = Mathf.Pow(Mathf.Abs(Mathf.Sin(ang * 8f + r * 9f)), 14f) * SmoothEdge(0.25f, 0.88f, r) * 0.85f;
                    float spikes = (r > 0.62f && r < 0.86f) ? Mathf.Pow(Mathf.Clamp01(Mathf.Cos(ang * 16f)), 12f) * 0.75f : 0f;
                    float fade = Mathf.Clamp01(1f - SmoothEdge(0.84f, 0.96f, r));
                    float val = Mathf.Clamp01(Mathf.Max(outer, Mathf.Max(inner, Mathf.Max(arcs, spikes))) * fade);
                    px[y * s + x] = val > 0.004f ? new Color(val, val, val, val) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateDarkRiftTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MeteorDarkRift256" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y + 0.5f) / s * 2f - 1f;
                for (int x = 0; x < s; x++)
                {
                    float nx = (x + 0.5f) / s * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    if (r > 0.96f) { px[y * s + x] = Color.clear; continue; }
                    float ang = Mathf.Atan2(ny, nx);
                    float swirl = 0.52f + 0.48f * Mathf.Sin(ang * 5f + r * 16f);
                    float edge = Mathf.Clamp01(1f - SmoothEdge(0.42f, 0.94f, r));
                    float val = Mathf.Clamp01(edge * (0.62f + swirl * 0.30f));
                    px[y * s + x] = val > 0.004f ? new Color(val, val, val, val) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateCraterTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MeteorCrater256" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y + 0.5f) / s * 2f - 1f;
                for (int x = 0; x < s; x++)
                {
                    float nx = (x + 0.5f) / s * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    if (r > 0.96f) { px[y * s + x] = Color.clear; continue; }
                    float ang = Mathf.Atan2(ny, nx);
                    float cA = Mathf.Pow(Mathf.Abs(Mathf.Sin(ang * 7f + r * 8f)), 14f) * Mathf.Clamp01(1f - r * 1.02f);
                    float cB = Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 13f - r * 6f)), 18f) * Mathf.Clamp01(1f - r * 1.12f) * 0.85f;
                    float pit = Mathf.Pow(Mathf.Clamp01(1f - r * 1.04f), 1.45f) * 0.72f;
                    float fade = Mathf.Clamp01(1f - SmoothEdge(0.65f, 0.95f, r));
                    float val = Mathf.Clamp01(Mathf.Max(pit, Mathf.Max(cA, cB)) * fade);
                    px[y * s + x] = val > 0.004f ? new Color(val, val, val, val) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateBeamFlowTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "MeteorFlow256" };
            var px = new Color[s * s];
            float[] freqs = { 3f, 5f, 8f, 13f };
            float[] phases = { 0.4f, 1.9f, 3.1f, 0.7f };
            for (int y = 0; y < s; y++)
            {
                float v = y / (float)s;
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)s;
                    float aU = u * Mathf.PI * 2f;
                    float ribbons = 0f;
                    for (int k = 0; k < freqs.Length; k++)
                    {
                        float w = Mathf.Sin(aU * freqs[k] + phases[k] + Mathf.Sin(v * Mathf.PI * 2f * (k % 2 + 1)) * 0.55f);
                        ribbons += Mathf.Pow(Mathf.Clamp01(w * 0.5f + 0.5f), 2.5f) * 0.34f;
                    }
                    float ripple = 0.72f + 0.28f * Mathf.Sin(v * Mathf.PI * 4f + u * Mathf.PI * 4f);
                    float val = Mathf.Clamp01((0.28f + ribbons) * ripple);
                    px[y * s + x] = new Color(val, val, val, val);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateSeamlessNoiseTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "MeteorNoise256" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float v = y / (float)s * Mathf.PI * 2f;
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)s * Mathf.PI * 2f;
                    float n = 0.5f
                        + 0.24f * Mathf.Sin(u * 2f + Mathf.Cos(v * 2f))
                        + 0.16f * Mathf.Cos(v * 3f - Mathf.Sin(u * 3f))
                        + 0.10f * Mathf.Sin(u * 5f + v * 5f);
                    float c = Mathf.Clamp01(n);
                    px[y * s + x] = new Color(c, c, c, c);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateFlareTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MeteorFlare256" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                for (int x = 0; x < s; x++)
                {
                    float nx = (x - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float core = Mathf.Pow(Mathf.Clamp01(1f - r), 2.6f);
                    float rayH = Mathf.Exp(-Mathf.Abs(ny) * 14f) * Mathf.Clamp01(1f - Mathf.Abs(nx));
                    float rayV = Mathf.Exp(-Mathf.Abs(nx) * 14f) * Mathf.Clamp01(1f - Mathf.Abs(ny));
                    float a = Mathf.Clamp01(core * 0.90f + (rayH + rayV) * 0.72f);
                    px[y * s + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }
    }
}
