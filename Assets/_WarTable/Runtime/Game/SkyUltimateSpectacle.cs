using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.Game
{
    /// <summary>
    /// 4A「桌顶高空破界大招」3A 奇幻重制演出系统（7 层立体体积特效）：
    ///   1. 11° 动感斜劈轴（避开顶部 HUD 遮挡，0.38m 大天使圣剑完整入画不砍头）；
    ///   2. 顶端高空暗渊裂隙（Alpha-Blend）+ 双层 512×512 精雕哥特花窗星盘；
    ///   3. 柔边流线剑气帘（Warp/Fresnel 收束不挡剑体）+ 2 条 3D 螺旋刀气光带（非 LineRenderer 细线）；
    ///   4. 3 道破空音爆环随剑刃经过高度依次爆开溶解；
    ///   5. 地面 Alpha-Blend 焦灼岩裂底坑 + 反向菲涅尔立体冲击波半球穹顶 + 贴地锐刃震波环 + 克制星印；
    ///   6. 剑身 WarTable/SkybladeVfx 流光符文贯地脉冲 + 自剑尖向上灼金熔解退场 + 持续上升余烬；
    ///   7. 沙盘本体防晕 3mm 震动，彻底清除 18 根海胆尖刺与死白荧光管过曝。
    /// </summary>
    public class SkyUltimateSpectacle : MonoBehaviour
    {
        const float Duration = 2.6f;
        const float SkyH = 0.36f;

        public HitFx hitFx;

        Transform boardRoot;
        Vector3 boardRestLocalPos;
        float boardRestScaleX;
        bool hasBoardRest;

        GameObject rootGo;
        Transform rig, slashAxis;
        Transform skyRiftDark, outerCircle, innerStar, portalCore;
        Transform slashVeil, helixRibbonA, helixRibbonB;
        readonly Transform[] sonicRings = new Transform[3];
        Transform groundCraterDark, impactDome, groundWaveRing, groundSeal, impactFlare;
        Transform swordRoot, swordBlade, swordRuneCore;

        readonly List<MeshRenderer> swordMetalRenderers = new();
        readonly List<MeshRenderer> swordGlowRenderers = new();
        readonly List<Material> ownedMaterials = new();

        Material swordMat, skyRiftMat, sealOuterMat, sealInnerMat, veilMat, helixMatA, helixMatB;
        readonly Material[] sonicMats = new Material[3];
        Material craterDarkMat, impactDomeMat, groundWaveMat, groundSealMat, addMat;

        Texture2D magicSealTex, darkRiftTex, craterDarkTex, beamFlowTex, noiseTex, flareTex;
        Mesh discMesh, crossFlareMesh, veilMesh, helixMeshA, helixMeshB, sonicRingMesh, domeMesh;

        MaterialPropertyBlock mpb;
        float elapsed = -1f;
        float nextEmberT;
        float shakeLeft, shakeDur, shakeAmp;

        Color primaryCol = new(0.24f, 0.85f, 1.0f, 1f);
        Color accentCol = new(1.0f, 0.84f, 0.28f, 1f);
        Color coreHotCol = new(0.94f, 0.99f, 1.0f, 1f);
        Color darkRiftCol = new(0.05f, 0.10f, 0.22f, 1f);
        bool playing;
        bool lastAllyBlue = true;
        bool impactTriggered;

        static readonly float[] SonicPopU = { 0.230f, 0.265f, 0.295f };
        static readonly float[] SonicHeights = { 0.27f, 0.17f, 0.08f };
        static readonly float[] SonicMaxRadii = { 0.16f, 0.19f, 0.22f };

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int OuterColorId = Shader.PropertyToID("_OuterColor");
        static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
        static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
        static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
        static readonly int RimColorId = Shader.PropertyToID("_RimColor");
        static readonly int RuneGlowColorId = Shader.PropertyToID("_RuneGlowColor");
        static readonly int ImpactPulseId = Shader.PropertyToID("_ImpactPulse");
        static readonly int DissolveEdgeColorId = Shader.PropertyToID("_DissolveEdgeColor");

        bool CanRestoreBoardRest()
            => boardRoot && hasBoardRest
            && boardRoot.lossyScale.x <= 10f
            && Mathf.Abs(boardRoot.lossyScale.x - boardRestScaleX) < 0.05f
            && (boardRoot.localPosition - boardRestLocalPos).sqrMagnitude < 0.02f;

        /// <summary>触发破塔/震地防晕微震（仅晃沙盘本体几毫米，避开 1:1 沉浸模式与位移中沙盘防传送/防眩晕）。</summary>
        public void PulseBoardShake(Transform board, float duration = 0.35f, float amplitude = 0.0032f)
        {
            if (!board || board.lossyScale.x > 10f) return;
            if (!hasBoardRest || boardRoot != board || shakeLeft <= 0f || !CanRestoreBoardRest())
            {
                if (CanRestoreBoardRest() && shakeLeft > 0f) boardRoot.localPosition = boardRestLocalPos;
                boardRoot = board;
                boardRestLocalPos = board.localPosition;
                boardRestScaleX = board.lossyScale.x;
                hasBoardRest = true;
            }
            shakeDur = Mathf.Max(0.05f, duration);
            shakeLeft = Mathf.Max(shakeLeft, shakeDur);
            shakeAmp = Mathf.Max(shakeAmp, amplitude);
        }

        /// <summary>按沙盘本地坐标触发一次 2.6 秒高空破界天剑演出（支持典藏黄金天剑主题）。</summary>
        public void Trigger(Transform board, Vector3 localTarget = default, bool allyBlue = true, bool goldenCollector = false)
        {
            if (!board) return;
            Prepare(board, localTarget, allyBlue, goldenCollector);
            elapsed = 0f;
            nextEmberT = 0f;
            shakeLeft = 0f;
            impactTriggered = false;
            playing = true;
            ApplyProgress(0f);
        }

        /// <summary>供编辑器截图直接定格高潮帧。</summary>
        public void PreviewStaticAt(Transform board, float progress01, bool allyBlue = true, Vector3 localTarget = default)
        {
            if (!board) return;
            Prepare(board, localTarget, allyBlue);
            playing = false;
            elapsed = -1f;
            impactTriggered = false;
            ApplyProgress(Mathf.Clamp01(progress01));
        }

        /// <summary>清理或隐藏演示节点并安全还原沙盘微震偏移。</summary>
        public void HideAndReset()
        {
            playing = false;
            elapsed = -1f;
            shakeLeft = 0f;
            if (CanRestoreBoardRest())
                boardRoot.localPosition = boardRestLocalPos;
            hasBoardRest = false;
            if (rootGo) rootGo.SetActive(false);
        }

        void Update()
        {
            bool anyShake = shakeLeft > 0f;
            if (anyShake) shakeLeft = Mathf.Max(0f, shakeLeft - Time.deltaTime);

            if (playing && elapsed >= 0f)
            {
                elapsed += Time.deltaTime;
                float u = elapsed / Duration;
                if (u >= 1f)
                {
                    HideAndReset();
                    return;
                }
                if (u >= 0.29f && !impactTriggered)
                {
                    impactTriggered = true;
                    if (!hitFx) hitFx = FindAnyObjectByType<HitFx>();
                    if (hitFx && rootGo)
                    {
                        float kScale = boardRoot && boardRoot.lossyScale.x > 1e-4f ? boardRoot.lossyScale.x / BoardMap.BoardScale : 1f;
                        hitFx.BurstSkybladeImpact(rootGo.transform.position, lastAllyBlue, kScale);
                    }
                }
                // 剑身驻留与熔解期间沿剑脊持续飘起细碎金色圣辉余烬
                if (u >= 0.34f && u <= 0.88f && elapsed >= nextEmberT)
                {
                    nextEmberT = elapsed + 0.07f;
                    if (!hitFx) hitFx = FindAnyObjectByType<HitFx>();
                    if (hitFx && swordRoot)
                    {
                        float kScale = boardRoot && boardRoot.lossyScale.x > 1e-4f ? boardRoot.lossyScale.x / BoardMap.BoardScale : 1f;
                        Vector3 alongBlade = swordRoot.TransformPoint(new Vector3(0f, Random.Range(0.08f, 0.62f), 0f));
                        hitFx.EmberBurst(alongBlade, Color.Lerp(accentCol, primaryCol, 0.35f), 3, 0.028f, 0.14f, 0.0052f, 0.85f, kScale);
                    }
                }

                ApplyProgress(u);

                // 命中瞬间仅轻轻晃动沙盘本体 3mm，绝对不晃玩家视角（切模式/大位移后自动让位给 TrayRig）
                if (CanRestoreBoardRest())
                {
                    if (u >= 0.29f && u <= 0.56f)
                    {
                        float s = (1f - (u - 0.29f) / 0.27f) * 0.0032f;
                        boardRoot.localPosition = boardRestLocalPos + new Vector3(
                            Mathf.Sin(elapsed * 78f) * s * 0.45f,
                            Mathf.Cos(elapsed * 95f) * s,
                            Mathf.Cos(elapsed * 66f) * s * 0.45f);
                    }
                    else if (!anyShake)
                    {
                        boardRoot.localPosition = boardRestLocalPos;
                    }
                }
            }

            if (anyShake && boardRoot && hasBoardRest && (!playing || elapsed < 0f || elapsed / Duration < 0.29f || elapsed / Duration > 0.56f))
            {
                if (shakeLeft <= 0f || !CanRestoreBoardRest())
                {
                    shakeLeft = 0f;
                    shakeAmp = 0f;
                    if (CanRestoreBoardRest()) boardRoot.localPosition = boardRestLocalPos;
                    hasBoardRest = false;
                }
                else
                {
                    float s = (shakeLeft / Mathf.Max(0.01f, shakeDur)) * shakeAmp;
                    float t = Time.unscaledTime;
                    boardRoot.localPosition = boardRestLocalPos + new Vector3(
                        Mathf.Sin(t * 72f) * s * 0.45f,
                        Mathf.Cos(t * 88f) * s,
                        Mathf.Cos(t * 64f) * s * 0.45f);
                }
            }
        }

        void OnDestroy()
        {
            if (CanRestoreBoardRest()) boardRoot.localPosition = boardRestLocalPos;
            if (rootGo) DestroyImmediate(rootGo);
            foreach (var m in ownedMaterials)
                if (m) DestroyImmediate(m);
            ownedMaterials.Clear();
            if (magicSealTex) DestroyImmediate(magicSealTex);
            if (darkRiftTex) DestroyImmediate(darkRiftTex);
            if (craterDarkTex) DestroyImmediate(craterDarkTex);
            if (beamFlowTex) DestroyImmediate(beamFlowTex);
            if (noiseTex) DestroyImmediate(noiseTex);
            if (flareTex) DestroyImmediate(flareTex);
            if (discMesh) DestroyImmediate(discMesh);
            if (crossFlareMesh) DestroyImmediate(crossFlareMesh);
            if (veilMesh) DestroyImmediate(veilMesh);
            if (helixMeshA) DestroyImmediate(helixMeshA);
            if (helixMeshB) DestroyImmediate(helixMeshB);
            if (sonicRingMesh) DestroyImmediate(sonicRingMesh);
            if (domeMesh) DestroyImmediate(domeMesh);
        }

        void Prepare(Transform board, Vector3 localTarget, bool allyBlue, bool goldenCollector = false)
        {
            if (CanRestoreBoardRest() && boardRoot != board) boardRoot.localPosition = boardRestLocalPos;
            boardRoot = board;
            boardRestLocalPos = board.localPosition;
            boardRestScaleX = board.lossyScale.x;
            hasBoardRest = board.lossyScale.x <= 10f;
            lastAllyBlue = allyBlue;

            if (allyBlue && goldenCollector)
            {
                primaryCol = new Color(1.0f, 0.76f, 0.16f, 1f);
                accentCol = new Color(1.0f, 0.94f, 0.52f, 1f);
                coreHotCol = new Color(1.0f, 0.98f, 0.82f, 1f);
                darkRiftCol = new Color(0.14f, 0.08f, 0.03f, 1f);
            }
            else if (allyBlue)
            {
                primaryCol = new Color(0.20f, 0.76f, 1.0f, 1f);
                accentCol = new Color(1.0f, 0.82f, 0.28f, 1f);
                coreHotCol = new Color(0.88f, 0.96f, 1.0f, 1f);
                darkRiftCol = new Color(0.04f, 0.09f, 0.22f, 1f);
            }
            else
            {
                primaryCol = new Color(1.0f, 0.36f, 0.14f, 1f);
                accentCol = new Color(1.0f, 0.72f, 0.24f, 1f);
                coreHotCol = new Color(1.0f, 0.90f, 0.62f, 1f);
                darkRiftCol = new Color(0.18f, 0.04f, 0.03f, 1f);
            }

            BuildIfNeeded();
            SyncThemeColors();

            rootGo.transform.SetParent(board, false);
            float invScale = board.lossyScale.x > 1e-4f ? (BoardMap.BoardScale / board.lossyScale.x) : 1f;
            float localH = 0.012f;
            Vector3 p = localTarget == default ? new Vector3(0f, localH, 0.02f) : localTarget + Vector3.up * localH;
            rootGo.transform.localPosition = p;
            rootGo.transform.localRotation = Quaternion.identity;
            rootGo.transform.localScale = Vector3.one * invScale;
            rootGo.SetActive(true);
        }

        void SyncThemeColors()
        {
            void SetTheme(Material m, Color outer, Color core, Color edge)
            {
                if (!m) return;
                if (m.HasProperty(OuterColorId)) m.SetColor(OuterColorId, outer);
                if (m.HasProperty(CoreColorId)) m.SetColor(CoreColorId, core);
                if (m.HasProperty(EdgeColorId)) m.SetColor(EdgeColorId, edge);
            }

            SetTheme(skyRiftMat, darkRiftCol, primaryCol * 0.45f, primaryCol);
            SetTheme(sealOuterMat, primaryCol, accentCol, accentCol);
            SetTheme(sealInnerMat, accentCol, coreHotCol, primaryCol);
            SetTheme(veilMat, primaryCol, coreHotCol, accentCol);
            SetTheme(helixMatA, primaryCol, coreHotCol, accentCol);
            SetTheme(helixMatB, accentCol, coreHotCol, primaryCol);
            for (int i = 0; i < sonicMats.Length; i++)
                SetTheme(sonicMats[i], i == 1 ? accentCol : primaryCol, coreHotCol, accentCol);

            SetTheme(craterDarkMat, new Color(0.06f, 0.05f, 0.05f, 1f), primaryCol * 0.55f, accentCol);
            SetTheme(impactDomeMat, primaryCol, accentCol, coreHotCol);
            SetTheme(groundWaveMat, accentCol, coreHotCol, primaryCol);
            SetTheme(groundSealMat, primaryCol, accentCol, accentCol);

            if (swordMat)
            {
                if (swordMat.HasProperty(RimColorId)) swordMat.SetColor(RimColorId, Color.Lerp(primaryCol, Color.white, 0.25f));
                if (swordMat.HasProperty(RuneGlowColorId)) swordMat.SetColor(RuneGlowColorId, Color.Lerp(primaryCol, accentCol, 0.25f));
                if (swordMat.HasProperty(DissolveEdgeColorId)) swordMat.SetColor(DissolveEdgeColorId, Color.Lerp(accentCol, primaryCol, 0.30f));
                if (swordMat.HasProperty(BaseColorId)) swordMat.SetColor(BaseColorId, lastAllyBlue ? Color.white : new Color(1.0f, 0.82f, 0.72f, 1f));
            }
        }

        Material MakeMagicMat(string mName, Texture2D mainTex, Vector4 scroll, float distort, float fresnel, float invFresnel,
            Vector4 vFade, float radialFade, float corePower, float intensity, float edgeGlow, bool alphaBlend, int queue)
        {
            var sh = Shader.Find("WarTable/MagicVfx") ?? Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh) { name = mName, renderQueue = queue, enableInstancing = true };
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", mainTex);
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", mainTex);
            if (m.HasProperty("_NoiseTex")) m.SetTexture("_NoiseTex", noiseTex);
            // Clamp 径向贴图（暗渊/星盘/圣印）边缘是全透明像素：主 UV 一旦随 _Time 平移滚出 0~1，
            // 几十秒后整片只采到透明边缘、整个圆盘“隐形”。这类贴图只允许噪声层流动，旋转交给 transform。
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

            magicSealTex = CreateMagicSealTex(512);
            darkRiftTex = CreateDarkRiftTex(256);
            craterDarkTex = CreateCraterDarkTex(256);
            beamFlowTex = CreateBeamFlowTex(256);
            noiseTex = CreateSeamlessNoiseTex(256);
            flareTex = CreateFlareTex(256);

            discMesh = BuildDiscMesh(40);
            crossFlareMesh = BuildCrossFlareMesh();
            veilMesh = BuildFunnelVeilMesh(28, 6);
            helixMeshA = BuildHelixRibbonMesh(48, 1.65f, 0.088f, 0.026f, 0.014f, 0f);
            helixMeshB = BuildHelixRibbonMesh(48, 1.65f, 0.088f, 0.026f, 0.014f, Mathf.PI);
            sonicRingMesh = BuildSonicRingMesh(36, 0.42f, 1.0f, 0.18f);
            domeMesh = BuildHemisphereDomeMesh(28, 12);

            var shSoft = Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
            addMat = new Material(shSoft) { name = "M_SkyUltimateFlare", renderQueue = 3212, enableInstancing = true };
            if (addMat.HasProperty("_SrcBlend")) addMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (addMat.HasProperty("_DstBlend")) addMat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (addMat.HasProperty("_MainTex")) addMat.SetTexture("_MainTex", flareTex);
            ownedMaterials.Add(addMat);

            // 顶端裂隙（Alpha 深渊 + 哥特双盘）
            skyRiftMat = MakeMagicMat("M_SkyRiftDark", darkRiftTex, new Vector4(0f, 0f, -0.14f, 0.10f),
                0.08f, 0f, 0f, Vector4.zero, 1.0f, 4.6f, 1.0f, 0f, alphaBlend: true, queue: 3180);
            sealOuterMat = MakeMagicMat("M_SkySealOuter", magicSealTex, new Vector4(0f, 0f, 0.12f, -0.10f),
                0.018f, 0f, 0f, Vector4.zero, 1.0f, 1.8f, 1.25f, 2.2f, alphaBlend: false, queue: 3190);
            sealInnerMat = MakeMagicMat("M_SkySealInner", magicSealTex, new Vector4(0f, 0f, -0.16f, 0.12f),
                0.020f, 0f, 0f, Vector4.zero, 1.0f, 1.7f, 1.30f, 2.2f, alphaBlend: false, queue: 3192);

            // 中段剑气帘与双螺旋丝带
            veilMat = MakeMagicMat("M_SkySlashVeil", beamFlowTex, new Vector4(0.18f, -2.4f, -0.25f, -2.8f),
                0.14f, 2.3f, 0f, new Vector4(0.18f, 0.35f, 0f, 0f), 0f, 2.2f, 1.15f, 2.0f, alphaBlend: false, queue: 3188);
            helixMatA = MakeMagicMat("M_SkyHelixRibbonA", beamFlowTex, new Vector4(0f, -2.2f, 0.22f, -2.6f),
                0.10f, 0f, 0f, new Vector4(0.12f, 0.16f, 0f, 0f), 0f, 1.8f, 1.30f, 2.2f, alphaBlend: false, queue: 3194);
            helixMatB = MakeMagicMat("M_SkyHelixRibbonB", beamFlowTex, new Vector4(0f, -2.5f, -0.24f, -2.9f),
                0.10f, 0f, 0f, new Vector4(0.12f, 0.16f, 0f, 0f), 0f, 1.8f, 1.25f, 2.2f, alphaBlend: false, queue: 3195);

            for (int i = 0; i < 3; i++)
            {
                sonicMats[i] = MakeMagicMat("M_SkySonicRing_" + i, beamFlowTex, new Vector4(0.15f, -0.6f, -0.2f, 0.5f),
                    0.09f, 0f, 0f, Vector4.zero, 0f, 1.9f, 1.25f, 2.4f, alphaBlend: false, queue: 3196 + i);
            }

            // 地面焦坑 + 反向菲涅尔气浪穹顶 + 地面震波 + 底层圣印
            craterDarkMat = MakeMagicMat("M_SkyCraterDark", craterDarkTex, new Vector4(0f, 0f, 0.08f, -0.06f),
                0.02f, 0f, 0f, Vector4.zero, 1.0f, 4.8f, 1.0f, 0f, alphaBlend: true, queue: 3182);
            impactDomeMat = MakeMagicMat("M_SkyImpactDome", beamFlowTex, new Vector4(0.20f, -1.1f, -0.35f, -1.6f),
                0.12f, 0f, 2.4f, new Vector4(0.12f, 0f, 0f, 0f), 0f, 1.9f, 1.25f, 2.4f, alphaBlend: false, queue: 3198);
            groundWaveMat = MakeMagicMat("M_SkyGroundWave", beamFlowTex, new Vector4(0.25f, 0.8f, -0.30f, -1.1f),
                0.11f, 0f, 0f, Vector4.zero, 0f, 1.8f, 1.30f, 2.4f, alphaBlend: false, queue: 3199);
            groundSealMat = MakeMagicMat("M_SkyGroundSeal", magicSealTex, new Vector4(0f, 0f, 0.14f, -0.10f),
                0.022f, 0f, 0f, Vector4.zero, 1.0f, 2.0f, 1.05f, 2.0f, alphaBlend: false, queue: 3186);

            // 大剑专属材质：WarTable/SkybladeVfx
            var swShader = Shader.Find("WarTable/SkybladeVfx") ?? Shader.Find("WarTable/StylizedMini") ?? Shader.Find("Universal Render Pipeline/Lit");
            swordMat = new Material(swShader) { name = "M_SkybladeVfx", enableInstancing = true };
            var swordTex = Resources.Load<Texture2D>("Mythic/Skyblade/albedo");
            if (swordTex && swordMat.HasProperty("_BaseMap")) swordMat.SetTexture("_BaseMap", swordTex);
            if (swordMat.HasProperty(BaseColorId)) swordMat.SetColor(BaseColorId, Color.white);
            if (swordMat.HasProperty("_ShadowColor")) swordMat.SetColor("_ShadowColor", new Color(0.18f, 0.22f, 0.36f, 1f));
            if (swordMat.HasProperty("_RimStrength")) swordMat.SetFloat("_RimStrength", 0.90f);
            if (swordMat.HasProperty("_Gloss")) swordMat.SetFloat("_Gloss", 0.72f);
            if (swordMat.HasProperty("_Ambient")) swordMat.SetFloat("_Ambient", 0.68f);
            if (swordMat.HasProperty("_SweepSpeed")) swordMat.SetFloat("_SweepSpeed", 6.5f);
            if (swordMat.HasProperty(DissolveId)) swordMat.SetFloat(DissolveId, 0f);
            if (swordMat.HasProperty(ImpactPulseId)) swordMat.SetFloat(ImpactPulseId, 0f);
            ownedMaterials.Add(swordMat);

            mpb = new MaterialPropertyBlock();

            rootGo = new GameObject("SkyUltimateSpectacleRoot");
            rig = rootGo.transform;

            // 11° 动感斜劈轴容器（避开正上 HUD 遮挡，挥砍轨迹更具张力）
            slashAxis = new GameObject("SkySlashAxis").transform;
            slashAxis.SetParent(rig, false);
            slashAxis.localPosition = Vector3.zero;
            slashAxis.localRotation = Quaternion.Euler(4f, 0f, -11f);

            // ① 顶端高空暗渊裂隙 + 精雕双层哥特星盘
            skyRiftDark = CreateCustomMesh("SkyRiftDark", discMesh, skyRiftMat, slashAxis, new Vector3(0f, SkyH + 0.004f, 0f), new Vector3(0.21f, 1f, 0.21f));
            outerCircle = CreateCustomMesh("SkyOuterSealDisc", discMesh, sealOuterMat, slashAxis, new Vector3(0f, SkyH, 0f), new Vector3(0.22f, 1f, 0.22f));
            innerStar = CreateCustomMesh("SkyInnerSealDisc", discMesh, sealInnerMat, slashAxis, new Vector3(0f, SkyH - 0.010f, 0f), new Vector3(0.145f, 1f, 0.145f));
            portalCore = CreateCustomMesh("PortalCore", crossFlareMesh, addMat, slashAxis, new Vector3(0f, SkyH - 0.008f, 0f), Vector3.one * 0.055f);

            // ② 中段柔边剑气帘 + 3D 螺旋刀气光带（随大剑沿斜轴下劈）
            slashVeil = CreateCustomMesh("SkySlashVeil", veilMesh, veilMat, slashAxis, Vector3.zero, new Vector3(0.082f, SkyH, 0.082f));
            helixRibbonA = CreateCustomMesh("SkyHelixRibbonA", helixMeshA, helixMatA, slashAxis, Vector3.zero, Vector3.one);
            helixRibbonB = CreateCustomMesh("SkyHelixRibbonB", helixMeshB, helixMatB, slashAxis, Vector3.zero, Vector3.one);

            // ③ 3 道破空音爆环
            for (int i = 0; i < 3; i++)
                sonicRings[i] = CreateCustomMesh("SkySonicRing_" + i, sonicRingMesh, sonicMats[i], slashAxis, new Vector3(0f, SonicHeights[i], 0f), Vector3.one * 0.01f);

            // ④ 0.38m 完整入画的大天使圣剑（沿斜劈轴贯穿入地）
            swordRoot = new GameObject("SacredGiantSword").transform;
            swordRoot.SetParent(slashAxis, false);
            var swordPf = Resources.Load<GameObject>("Mythic/Skyblade/model");
            if (swordPf)
            {
                var swObj = Instantiate(swordPf, swordRoot, false);
                swObj.name = "SkybladeHighMesh";
                swObj.transform.localPosition = Vector3.zero;
                swObj.transform.localScale = Vector3.one * 0.38f;
                foreach (var c in swObj.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
                foreach (var mr in swObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.sharedMaterial = swordMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    swordMetalRenderers.Add(mr);
                }
            }
            else
            {
                swordBlade = CreateSwordPart(PrimitiveType.Cube, "BladeMain", swordRoot, new Vector3(0f, 0.19f, 0f), new Vector3(0.030f, 0.36f, 0.010f), true);
                swordRuneCore = CreateSwordPart(PrimitiveType.Cube, "RuneCore", swordRoot, new Vector3(0f, 0.20f, 0f), new Vector3(0.014f, 0.30f, 0.014f), false);
            }

            // ⑤ 地面焦灼裂坑 + 立体冲击波半球穹顶 + 贴地冲击波 + 地裂圣印 + 干脆瞬闪星芒
            groundCraterDark = CreateCustomMesh("GroundCraterDark", discMesh, craterDarkMat, rig, Vector3.up * 0.003f, new Vector3(0.23f, 1f, 0.23f));
            groundSeal = CreateCustomMesh("GroundSealDisc", discMesh, groundSealMat, rig, Vector3.up * 0.0045f, new Vector3(0.22f, 1f, 0.22f));
            impactDome = CreateCustomMesh("ImpactShockDome", domeMesh, impactDomeMat, rig, Vector3.up * 0.002f, Vector3.one * 0.04f);
            groundWaveRing = CreateCustomMesh("GroundWaveRing", sonicRingMesh, groundWaveMat, rig, Vector3.up * 0.007f, Vector3.one * 0.04f);
            impactFlare = CreateCustomMesh("ImpactStarFlare", crossFlareMesh, addMat, rig, Vector3.up * 0.032f, Vector3.one * 0.01f);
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

            // ① 顶端高空暗渊裂隙 + 精雕哥特双层星盘
            float portalFade = u < 0.16f ? Mathf.SmoothStep(0f, 1f, u / 0.16f) : u > 0.72f ? Mathf.SmoothStep(1f, 0f, (u - 0.72f) / 0.26f) : 1f;
            float portalScale = Mathf.Lerp(0.30f, 1.0f, Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, u / 0.22f)));
            float portalDissolve = u > 0.68f ? Mathf.Clamp01((u - 0.68f) / 0.27f) : 0f;

            if (skyRiftDark)
            {
                bool riftVis = portalFade > 0.01f;
                skyRiftDark.gameObject.SetActive(riftVis);
                if (riftVis)
                {
                    skyRiftDark.localScale = new Vector3(0.21f * portalScale, 1f, 0.21f * portalScale);
                    skyRiftDark.localRotation = Quaternion.Euler(0f, -u * 90f, 0f);
                    skyRiftMat.SetFloat(DissolveId, portalDissolve);
                    SetRendererColor(skyRiftDark, new Color(1f, 1f, 1f, portalFade * 0.88f));
                }
            }

            if (outerCircle && innerStar)
            {
                bool sealVis = portalFade > 0.01f;
                outerCircle.gameObject.SetActive(sealVis);
                innerStar.gameObject.SetActive(sealVis);
                if (sealVis)
                {
                    outerCircle.localScale = new Vector3(0.22f * portalScale, 1f, 0.22f * portalScale);
                    innerStar.localScale = new Vector3(0.145f * portalScale, 1f, 0.145f * portalScale);
                    outerCircle.localRotation = Quaternion.Euler(0f, u * 130f, 0f);
                    innerStar.localRotation = Quaternion.Euler(0f, -u * 210f, 0f);
                    sealOuterMat.SetFloat(DissolveId, portalDissolve);
                    sealInnerMat.SetFloat(DissolveId, portalDissolve);
                    SetRendererColor(outerCircle, new Color(1f, 1f, 1f, portalFade * 0.85f));
                    SetRendererColor(innerStar, new Color(1f, 1f, 1f, portalFade * 0.90f));
                }
            }

            if (portalCore)
            {
                float coreA = portalFade * (u >= 0.22f && u <= 0.42f ? 0.95f : 0.45f);
                portalCore.gameObject.SetActive(coreA > 0.02f);
                portalCore.localScale = Vector3.one * (0.055f * portalFade);
                portalCore.localRotation = Quaternion.Euler(0f, u * 180f, 0f);
                SetRendererColor(portalCore, Color.Lerp(primaryCol, accentCol, 0.4f) * coreA);
            }

            // ② 中段柔边剑气帘 + 3D 螺旋刀气光带（仅贯剑时刻透亮包裹，随后迅速溶解，绝不遮挡圣剑轮廓）
            float veilOn = u >= 0.16f && u <= 0.52f ? 1f : 0f;
            float veilAlpha = u < 0.16f ? 0f : u < 0.25f ? (u - 0.16f) / 0.09f : u < 0.36f ? 1f : Mathf.Clamp01(1f - (u - 0.36f) / 0.16f);
            float veilDissolve = u > 0.35f ? Mathf.Clamp01((u - 0.35f) / 0.17f) : 0f;
            bool showVeil = veilOn > 0.5f && veilAlpha > 0.01f;
            if (slashVeil)
            {
                slashVeil.gameObject.SetActive(showVeil);
                if (showVeil)
                {
                    float colH = u < 0.30f ? Mathf.Lerp(0.08f, SkyH, (u - 0.16f) / 0.14f) : SkyH;
                    slashVeil.localPosition = new Vector3(0f, SkyH - colH, 0f);
                    slashVeil.localScale = new Vector3(0.082f, colH, 0.082f);
                    slashVeil.localRotation = Quaternion.Euler(0f, u * 180f, 0f);
                    veilMat.SetFloat(DissolveId, veilDissolve);
                    SetRendererColor(slashVeil, new Color(1f, 1f, 1f, veilAlpha * 0.48f));
                }
            }

            float helixAlpha = u < 0.14f ? 0f : u < 0.24f ? (u - 0.14f) / 0.10f : u < 0.42f ? 1f : Mathf.Clamp01(1f - (u - 0.42f) / 0.20f);
            float helixDissolve = u > 0.40f ? Mathf.Clamp01((u - 0.40f) / 0.22f) : 0f;
            bool showHelix = helixAlpha > 0.01f && u <= 0.62f;
            if (helixRibbonA && helixRibbonB)
            {
                helixRibbonA.gameObject.SetActive(showHelix);
                helixRibbonB.gameObject.SetActive(showHelix);
                if (showHelix)
                {
                    helixRibbonA.localScale = new Vector3(1f, SkyH, 1f);
                    helixRibbonB.localScale = new Vector3(1f, SkyH, 1f);
                    helixRibbonA.localRotation = Quaternion.Euler(0f, u * 540f, 0f);
                    helixRibbonB.localRotation = Quaternion.Euler(0f, u * 540f, 0f);
                    helixMatA.SetFloat(DissolveId, helixDissolve);
                    helixMatB.SetFloat(DissolveId, helixDissolve);
                    SetRendererColor(helixRibbonA, new Color(1f, 1f, 1f, helixAlpha * 0.72f));
                    SetRendererColor(helixRibbonB, new Color(1f, 1f, 1f, helixAlpha * 0.68f));
                }
            }

            // ③ 3 道破空音爆环随下劈依次爆开溶解
            for (int i = 0; i < 3; i++)
            {
                var ring = sonicRings[i];
                if (!ring) continue;
                float ru = (u - SonicPopU[i]) / 0.14f;
                bool rVis = ru > 0.001f && ru < 1.0f;
                ring.gameObject.SetActive(rVis);
                if (!rVis) continue;
                float ease = 1f - (1f - ru) * (1f - ru);
                float rad = Mathf.Lerp(0.030f, SonicMaxRadii[i], ease);
                ring.localScale = new Vector3(rad, 0.025f * (1f - 0.4f * ru), rad);
                ring.localRotation = Quaternion.Euler(0f, ru * (i % 2 == 0 ? 150f : -150f), 0f);
                sonicMats[i].SetFloat(DissolveId, Mathf.Clamp01(ru * 1.15f - 0.1f));
                SetRendererColor(ring, new Color(1f, 1f, 1f, (1f - ru) * 0.88f));
            }

            // ④ 0.38m 完整入画圣剑 + 贯地脉冲 + 自剑尖向上灼热溶解退场
            if (swordRoot)
            {
                bool showSword = u >= 0.04f && u <= 0.96f;
                if (swordRoot.gameObject.activeSelf != showSword) swordRoot.gameObject.SetActive(showSword);
                if (showSword)
                {
                    float swY, swSpin;
                    float swScale = 1.0f;
                    float swordDissolve = 0f;
                    float pulse = 0f;

                    if (u < 0.21f)
                    {
                        float p = Mathf.SmoothStep(0f, 1f, (u - 0.04f) / 0.17f);
                        swY = Mathf.Lerp(SkyH + 0.03f, SkyH - 0.05f, p);
                        swScale = Mathf.Lerp(0.42f, 1.0f, p);
                        swSpin = p * 40f;
                    }
                    else if (u < 0.33f)
                    {
                        float slam = (u - 0.21f) / 0.12f;
                        swY = Mathf.Lerp(SkyH - 0.05f, -0.015f, slam * slam);
                        swSpin = 40f;
                        pulse = slam > 0.7f ? (slam - 0.7f) / 0.3f : 0f;
                    }
                    else if (u < 0.66f)
                    {
                        float hold = (u - 0.33f) / 0.33f;
                        swY = -0.015f + Mathf.Sin(hold * 38f) * (1f - hold) * 0.003f;
                        swSpin = 40f;
                        pulse = Mathf.Pow(1f - hold, 2.0f) * 1.15f;
                    }
                    else
                    {
                        float dU = Mathf.Clamp01((u - 0.66f) / 0.29f);
                        swY = -0.015f;
                        swSpin = 40f;
                        swordDissolve = dU;
                        pulse = 0.25f * (1f - dU);
                    }

                    swordRoot.localPosition = new Vector3(0f, swY, 0f);
                    swordRoot.localRotation = Quaternion.Euler(0f, swSpin, 0f);
                    swordRoot.localScale = Vector3.one * swScale;

                    if (swordMat)
                    {
                        if (swordMat.HasProperty(DissolveId)) swordMat.SetFloat(DissolveId, swordDissolve);
                        if (swordMat.HasProperty(ImpactPulseId)) swordMat.SetFloat(ImpactPulseId, pulse);
                    }
                    foreach (var gr in swordGlowRenderers)
                        SetRendererColor(gr.transform, Color.Lerp(primaryCol, accentCol, 0.5f) * (1.2f + pulse));
                }
            }

            // ⑤ 地面暗渊焦灼岩裂底坑（Alpha-Blend 稳压路面）
            if (groundCraterDark)
            {
                float cU = Mathf.Clamp01((u - 0.285f) / 0.675f);
                bool cVis = cU > 0.001f && cU < 0.99f;
                groundCraterDark.gameObject.SetActive(cVis);
                if (cVis)
                {
                    float pop = cU < 0.08f ? Mathf.Lerp(0.35f, 1f, cU / 0.08f) : 1f;
                    float cFade = cU > 0.68f ? Mathf.Clamp01(1f - (cU - 0.68f) / 0.32f) : 1f;
                    float rad = 0.23f * pop;
                    groundCraterDark.localScale = new Vector3(rad, 1f, rad);
                    groundCraterDark.localRotation = Quaternion.Euler(0f, 18f, 0f);
                    SetRendererColor(groundCraterDark, new Color(1f, 1f, 1f, 0.90f * cFade));
                }
            }

            // ⑥ 立体冲击波半球穹顶（反向菲涅尔亮边 + 中心通透）
            if (impactDome)
            {
                float dU = Mathf.Clamp01((u - 0.29f) / 0.35f);
                bool dVis = dU > 0.001f && dU < 0.99f;
                impactDome.gameObject.SetActive(dVis);
                if (dVis)
                {
                    float ease = 1f - (1f - dU) * (1f - dU);
                    float rad = Mathf.Lerp(0.04f, 0.28f, ease);
                    impactDome.localScale = new Vector3(rad, rad * 0.62f, rad);
                    impactDome.localRotation = Quaternion.Euler(0f, dU * 95f, 0f);
                    impactDomeMat.SetFloat(DissolveId, Mathf.Pow(dU, 1.35f));
                    SetRendererColor(impactDome, new Color(1f, 1f, 1f, (1f - dU) * 0.92f));
                }
            }

            // ⑦ 贴地锐刃震波环 + 克制地裂圣印 + 干脆瞬闪星芒
            if (groundWaveRing)
            {
                float wU = Mathf.Clamp01((u - 0.29f) / 0.23f);
                bool wVis = wU > 0.001f && wU < 0.99f;
                groundWaveRing.gameObject.SetActive(wVis);
                if (wVis)
                {
                    float ease = 1f - (1f - wU) * (1f - wU);
                    float rad = Mathf.Lerp(0.04f, 0.30f, ease);
                    groundWaveRing.localScale = new Vector3(rad, 0.015f, rad);
                    groundWaveRing.localRotation = Quaternion.Euler(0f, wU * 140f, 0f);
                    groundWaveMat.SetFloat(DissolveId, Mathf.Clamp01(wU * 1.15f - 0.08f));
                    SetRendererColor(groundWaveRing, new Color(1f, 1f, 1f, (1f - wU) * 0.95f));
                }
            }

            if (groundSeal)
            {
                float sU = Mathf.Clamp01((u - 0.29f) / 0.53f);
                bool sVis = sU > 0.001f && sU < 0.99f;
                groundSeal.gameObject.SetActive(sVis);
                if (sVis)
                {
                    float ease = 1f - (1f - sU) * (1f - sU);
                    float rad = Mathf.Lerp(0.06f, 0.22f, ease);
                    groundSeal.localScale = new Vector3(rad, 1f, rad);
                    groundSeal.localRotation = Quaternion.Euler(0f, sU * 90f, 0f);
                    groundSealMat.SetFloat(DissolveId, sU > 0.52f ? Mathf.Clamp01((sU - 0.52f) / 0.48f) : 0f);
                    SetRendererColor(groundSeal, new Color(1f, 1f, 1f, Mathf.Pow(1f - sU, 1.1f) * 0.65f));
                }
            }

            if (impactFlare)
            {
                float fU = Mathf.Clamp01((u - 0.285f) / 0.115f);
                bool showFlare = fU > 0.001f && fU < 0.99f;
                impactFlare.gameObject.SetActive(showFlare);
                if (showFlare)
                {
                    float fs = fU < 0.22f ? Mathf.Lerp(0.025f, 0.145f, fU / 0.22f) : Mathf.Lerp(0.145f, 0.02f, (fU - 0.22f) / 0.78f);
                    float fa = fU < 0.18f ? fU / 0.18f : Mathf.Pow(1f - (fU - 0.18f) / 0.82f, 1.4f);
                    impactFlare.localScale = Vector3.one * fs;
                    impactFlare.localRotation = Quaternion.Euler(0f, fU * 120f, 0f);
                    SetRendererColor(impactFlare, Color.Lerp(accentCol, Color.white, 0.35f) * (fa * 0.90f));
                }
            }
        }

        Transform CreateCustomMesh(string n, Mesh mesh, Material mat, Transform parent, Vector3 pos, Vector3 scale)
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

        static Mesh BuildDiscMesh(int segs)
        {
            var m = new Mesh { name = "SkySealDisc" };
            var v = new Vector3[segs + 2];
            var u = new Vector2[segs + 2];
            var c = new Color[segs + 2];
            var t = new int[segs * 3];
            v[0] = Vector3.zero;
            u[0] = new Vector2(0.5f, 0.5f);
            c[0] = Color.white;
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

        /// <summary>上宽下尖、纵向 6 环细分的流线剑气收束帘网格。</summary>
        static Mesh BuildFunnelVeilMesh(int segs, int rings)
        {
            var m = new Mesh { name = "SkyFunnelVeil" };
            int cols = segs + 1;
            int rows = rings + 1;
            var v = new Vector3[cols * rows];
            var u = new Vector2[cols * rows];
            var c = new Color[cols * rows];
            var t = new int[segs * rings * 6];
            for (int r = 0; r <= rings; r++)
            {
                float fy = r / (float)rings;
                float rad = Mathf.Lerp(0.28f, 1.05f, Mathf.Pow(fy, 0.72f));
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

        /// <summary>3D 螺旋俯冲剑气绸带（横向顶点 Alpha 柔隐 + 首尾收尖）。</summary>
        static Mesh BuildHelixRibbonMesh(int segs, float turns, float rTop, float rBot, float halfW, float phaseRad)
        {
            var m = new Mesh { name = "SkyHelixRibbon" };
            int cols = 3; // 左沿(alpha=0), 中脊(alpha=1), 右沿(alpha=0)
            int rows = segs + 1;
            var v = new Vector3[rows * cols];
            var n = new Vector3[rows * cols];
            var u = new Vector2[rows * cols];
            var c = new Color[rows * cols];
            var t = new int[segs * 2 * 6];
            for (int i = 0; i <= segs; i++)
            {
                float f = i / (float)segs; // 0=底端, 1=顶端
                float ang = phaseRad + f * turns * Mathf.PI * 2f;
                float cs = Mathf.Cos(ang), sn = Mathf.Sin(ang);
                float r = Mathf.Lerp(rBot, rTop, Mathf.Pow(f, 0.75f));
                float taper = Mathf.Sin(f * Mathf.PI);
                float hw = halfW * (0.28f + 0.82f * taper);
                Vector3 center = new(cs * r, f, sn * r);
                Vector3 outN = new Vector3(cs, 0.25f, sn).normalized;
                Vector3 bi = Vector3.Cross(outN, new Vector3(-sn * r, 0.45f, cs * r).normalized).normalized;
                if (bi.sqrMagnitude < 1e-4f) bi = Vector3.up;

                int b = i * cols;
                v[b] = center - bi * hw;
                v[b + 1] = center + outN * (hw * 0.25f);
                v[b + 2] = center + bi * hw;

                n[b] = n[b + 1] = n[b + 2] = outN;
                u[b] = new Vector2(0f, f);
                u[b + 1] = new Vector2(0.5f, f);
                u[b + 2] = new Vector2(1f, f);

                c[b] = new Color(0.55f, 0.55f, 0.55f, 0f);
                c[b + 1] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.35f + 0.65f * taper));
                c[b + 2] = new Color(0.55f, 0.55f, 0.55f, 0f);
            }
            int ti = 0;
            for (int i = 0; i < segs; i++)
                for (int s = 0; s < 2; s++)
                {
                    int k = i * cols + s;
                    t[ti++] = k; t[ti++] = k + cols; t[ti++] = k + 1;
                    t[ti++] = k + 1; t[ti++] = k + cols; t[ti++] = k + cols + 1;
                }
            m.vertices = v; m.normals = n; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateBounds();
            return m;
        }

        /// <summary>内外边缘均带 Alpha=0 柔边与中脊微拱的音爆气环。</summary>
        static Mesh BuildSonicRingMesh(int segs, float innerR, float outerR, float domeLift)
        {
            var m = new Mesh { name = "SkySonicRing" };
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

                c[i] = new Color(0.7f, 0.7f, 0.7f, 0f);
                c[cols + i] = Color.white;
                c[cols * 2 + i] = new Color(0.7f, 0.7f, 0.7f, 0f);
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

        /// <summary>平滑半球气浪穹顶（供反向菲涅尔亮边穹顶使用）。</summary>
        static Mesh BuildHemisphereDomeMesh(int segs, int rings)
        {
            var m = new Mesh { name = "SkyHemisphereDome" };
            int cols = segs + 1;
            int rows = rings + 1;
            var v = new Vector3[cols * rows];
            var n = new Vector3[cols * rows];
            var u = new Vector2[cols * rows];
            var c = new Color[cols * rows];
            var t = new int[segs * rings * 6];
            for (int r = 0; r <= rings; r++)
            {
                float fy = r / (float)rings; // 0=贴地底圈, 1=穹顶
                float lat = fy * Mathf.PI * 0.5f;
                float ringR = Mathf.Cos(lat);
                float h = Mathf.Sin(lat);
                for (int i = 0; i <= segs; i++)
                {
                    float a = i * (Mathf.PI * 2f / segs);
                    float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                    int idx = r * cols + i;
                    Vector3 p = new(cs * ringR, h, sn * ringR);
                    v[idx] = p;
                    n[idx] = p.normalized;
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
            m.vertices = v; m.normals = n; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildCrossFlareMesh()
        {
            var m = new Mesh { name = "SkyCrossFlare" };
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

        /// <summary>与着色器 smoothstep 同义：x 在 e0→e1 间做 0→1 的 Hermite 过渡。
        /// 注意 Mathf.SmoothStep(a, b, t) 是“在 a 与 b 之间插值”，返回值落在 [a, b]，不能拿来做边缘衰减。</summary>
        static float SmoothEdge(float e0, float e1, float x) { float t = Mathf.Clamp01((x - e0) / (e1 - e0)); return t * t * (3f - 2f * t); }

        /// <summary>512×512 高精哥特雕花星盘纹章（双细金圈 + 24 符文齿 + 12 瓣尖拱花窗 + 星辰连线）。</summary>
        static Texture2D CreateMagicSealTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "SkyMagicSeal512" };
            var px = new Color[s * s];

            static float DistSeg(float px0, float py0, float ax, float ay, float bx, float by)
            {
                float vx = bx - ax, vy = by - ay;
                float l2 = vx * vx + vy * vy;
                float t = l2 > 1e-6f ? Mathf.Clamp01(((px0 - ax) * vx + (py0 - ay) * vy) / l2) : 0f;
                float dx = px0 - (ax + vx * t), dy = py0 - (ay + vy * t);
                return Mathf.Sqrt(dx * dx + dy * dy);
            }

            Vector2[] hexA = new Vector2[6];
            Vector2[] hexB = new Vector2[6];
            for (int k = 0; k < 6; k++)
            {
                float a0 = k * (Mathf.PI * 2f / 6f);
                float a1 = a0 + Mathf.PI / 6f;
                hexA[k] = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * 0.70f;
                hexB[k] = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * 0.70f;
            }

            for (int y = 0; y < s; y++)
            {
                float v = (y + 0.5f) / s * 2f - 1f;
                for (int x = 0; x < s; x++)
                {
                    float u = (x + 0.5f) / s * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    if (r > 0.96f) { px[y * s + x] = Color.clear; continue; }

                    float ang = Mathf.Atan2(v, u);
                    float outerRing = Mathf.Exp(-Mathf.Pow((r - 0.87f) * 54f, 2f));
                    float secRing = Mathf.Exp(-Mathf.Pow((r - 0.74f) * 62f, 2f)) * 0.92f;
                    float innerRing = Mathf.Exp(-Mathf.Pow((r - 0.44f) * 58f, 2f)) * 0.80f;

                    // 12 瓣哥特尖拱花瓣曲线
                    float petalR = 0.60f + 0.14f * Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 6f)), 1.6f);
                    float petals = Mathf.Exp(-Mathf.Pow((r - petalR) * 58f, 2f)) * 0.84f;

                    // 24 处精致星辰刻度符文齿 + 12 处高亮锚点节点
                    float ticks = (r > 0.75f && r < 0.86f) ? Mathf.Pow(Mathf.Clamp01(Mathf.Cos(ang * 24f)), 18f) * 0.78f : 0f;
                    float nodes = 0f;
                    for (int k = 0; k < 6; k++)
                    {
                        float dA = Mathf.Sqrt((u - hexA[k].x) * (u - hexA[k].x) + (v - hexA[k].y) * (v - hexA[k].y));
                        nodes = Mathf.Max(nodes, Mathf.Exp(-Mathf.Pow(dA * 34f, 2f)) * 0.95f);
                        int n = (k + 2) % 6;
                        nodes = Mathf.Max(nodes, Mathf.Exp(-Mathf.Pow(DistSeg(u, v, hexA[k].x, hexA[k].y, hexA[n].x, hexA[n].y) * 76f, 2f)) * 0.68f);
                        int n2 = (k + 2) % 6;
                        nodes = Mathf.Max(nodes, Mathf.Exp(-Mathf.Pow(DistSeg(u, v, hexB[k].x, hexB[k].y, hexB[n2].x, hexB[n2].y) * 82f, 2f)) * 0.56f);
                    }
                    float centerStar = (r < 0.44f) ? Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 6f)), 32f) * Mathf.Clamp01(1f - r / 0.44f) * 0.52f : 0f;
                    float edgeFade = Mathf.Clamp01(1f - SmoothEdge(0.84f, 0.96f, r));
                    float halo = Mathf.Exp(-Mathf.Pow((r - 0.79f) * 8.5f, 2f)) * 0.18f;

                    float val = Mathf.Clamp01((Mathf.Max(outerRing, Mathf.Max(secRing, Mathf.Max(innerRing, Mathf.Max(petals, Mathf.Max(ticks, Mathf.Max(nodes, centerStar)))))) + halo) * edgeFade);
                    px[y * s + x] = val > 0.004f ? new Color(val, val, val, val) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        /// <summary>256×256 暗渊星空裂隙纹理（深厚漩涡云幕，外缘丝滑淡出，衬出高空撕裂空间深度）。</summary>
        static Texture2D CreateDarkRiftTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "SkyDarkRift256" };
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
                    float swirl = 0.52f + 0.48f * Mathf.Sin(ang * 4f + r * 14f);
                    float wisp = 0.65f + 0.35f * Mathf.Cos(ang * 7f - r * 11f);
                    float edge = Mathf.Clamp01(1f - SmoothEdge(0.38f, 0.94f, r));
                    float coreVeins = Mathf.Exp(-Mathf.Pow(r * 2.2f, 2f)) * 0.25f + swirl * wisp * 0.22f;
                    float val = Mathf.Clamp01(edge * (0.52f + coreVeins));
                    px[y * s + x] = val > 0.004f ? new Color(val, val, val, val) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        /// <summary>256×256 地面焦灼岩裂底坑纹理（暗沉碎裂岩心 + 放射细锯齿裂纹，压在沙盘地上）。</summary>
        static Texture2D CreateCraterDarkTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "SkyCraterDark256" };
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
                    float crackA = Mathf.Pow(Mathf.Abs(Mathf.Sin(ang * 6f + r * 7f)), 16f) * Mathf.Clamp01(1f - r * 1.04f);
                    float crackB = Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 11f - r * 5f)), 20f) * Mathf.Clamp01(1f - r * 1.15f) * 0.8f;
                    float pit = Mathf.Pow(Mathf.Clamp01(1f - r * 1.08f), 1.65f) * 0.68f;
                    float edgeFade = Mathf.Clamp01(1f - SmoothEdge(0.62f, 0.94f, r));
                    // 坑心 0.55~0.68 压黑浓，裂纹缝隙 0.88~0.98 交由 _CorePower=4.8 映射余温亮脉
                    float val = Mathf.Clamp01(Mathf.Max(pit, Mathf.Max(crackA, crackB) * 0.98f) * edgeFade);
                    px[y * s + x] = val > 0.004f ? new Color(val, val, val, val) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateBeamFlowTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "SkyBeamFlow256" };
            var px = new Color[s * s];
            float[] freqs = { 3f, 5f, 8f, 11f, 14f };
            float[] phases = { 0.4f, 1.7f, 2.9f, 0.8f, 4.1f };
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
                        float w = Mathf.Sin(aU * freqs[k] + phases[k] + Mathf.Sin(v * Mathf.PI * 2f * (k % 2 + 1)) * 0.45f);
                        ribbons += Mathf.Pow(Mathf.Clamp01(w * 0.5f + 0.5f), 2.8f) * 0.28f;
                    }
                    float vRipple = 0.72f + 0.28f * Mathf.Sin(v * Mathf.PI * 4f + u * Mathf.PI * 4f);
                    float val = Mathf.Clamp01((0.26f + ribbons) * vRipple);
                    px[y * s + x] = new Color(val, val, val, val);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateSeamlessNoiseTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "SkyNoise256" };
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
                        + 0.10f * Mathf.Sin(u * 5f + v * 5f)
                        + 0.06f * Mathf.Cos(u * 7f - v * 6f);
                    float c = Mathf.Clamp01(n);
                    px[y * s + x] = new Color(c, c, c, c);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateFlareTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "SkyFlare256" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                for (int x = 0; x < s; x++)
                {
                    float nx = (x - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float core = Mathf.Pow(Mathf.Clamp01(1f - r), 2.8f);
                    float d1 = (nx + ny) * 0.7071f, d2 = (nx - ny) * 0.7071f;
                    float rayH = Mathf.Exp(-Mathf.Abs(ny) * 16f) * Mathf.Clamp01(1f - Mathf.Abs(nx));
                    float rayV = Mathf.Exp(-Mathf.Abs(nx) * 16f) * Mathf.Clamp01(1f - Mathf.Abs(ny));
                    float rayD = (Mathf.Exp(-Mathf.Abs(d1) * 21f) + Mathf.Exp(-Mathf.Abs(d2) * 21f)) * Mathf.Clamp01(1f - r * 1.1f) * 0.58f;
                    float a = Mathf.Clamp01(core * 0.85f + (rayH + rayV) * 0.74f + rayD);
                    px[y * s + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        Transform CreateSwordPart(PrimitiveType type, string n, Transform parent, Vector3 pos, Vector3 scale, bool isMetal, Quaternion? rot = null)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = n;
            var col = go.GetComponent<Collider>();
            if (col) DestroyImmediate(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            if (rot.HasValue) go.transform.localRotation = rot.Value;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = isMetal && swordMat ? swordMat : addMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            if (isMetal) swordMetalRenderers.Add(mr);
            else swordGlowRenderers.Add(mr);
            return go.transform;
        }
    }
}
