using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.Game
{
    /// <summary>
    /// MR 破界巨物奇观扩展系统（两大震撼实机大招，零新增 Shader 复用 Android 已验证管线，采用防过曝深邃着色）：
    ///   1. 2 米泰坦熔岩巨刃穿顶贯岛（TriggerTitanBlade）：
    ///      - 客厅天花板撕裂 3 层紫红雷暴漩涡裂隙；
    ///      - 1.55×1.48 倍暗铁熔岩巨刃斜劈贯入沙盘，硕大剑尖完全刺穿浮空岛底部露在客厅空气中；
    ///      - 6 道蓝白锯齿高压雷霆电弧从天花板裂隙劈至沙盘并从穿底剑尖四射；
    ///      - 上橘金火光 + 下冷蓝电光双 PointLight、浓橙红冲击波与 24 块飞溅碎岩。
    ///   2. 1.9 米等身黑曜熔岩巨神破墙砸锤（TriggerColossusTitan）：
    ///      - 沙盘正后方客厅墙面撕开 1.7m 竖立暗红深渊裂隙门；
    ///      - 1.92 米等身黑曜巨神（23 骨完整动作）破墙升起正面直视玩家，高举 1.38 倍熔岩符文巨锤蓄力；
    ///      - 16 段流动岩浆预兆弧连向棋盘 + 重锤猛砸激发 0.88m 破界熔岩热浪环 + 28 块飞溅碎岩 + 焦黑裂坑。
    /// </summary>
    public class MrMegalithSpectacles : MonoBehaviour
    {
        const float BladeDuration = 4.6f;
        const float BladeImpactU = 0.26f;
        const float CeilingH_XR = 1.20f;
        const float CeilingH_Desktop = 1.15f;
        const int BladeDebrisCount = 24;
        const int BladeLightningCount = 6;

        const float ColDuration = 6.2f;
        const float ColImpactU = 0.54f;
        const int ColDebrisCount = 28;

        public HitFx hitFx;
        public SkyUltimateSpectacle shakeHost;

        Transform boardRoot;
        float currentBoardScale = 1f;
        float currentCeilingH = CeilingH_XR;

        // ── 共享程序化资源与防过曝材质收集
        readonly List<Material> ownedMaterials = new();
        MaterialPropertyBlock mpb;
        Texture2D darkRiftTex, riftSealTex, craterTex, flowTex, noiseTex, rockAlbedoTex, rockEmisTex;
        Mesh discMesh, domeMesh, sonicRingMesh, rockMesh, sphereMesh;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int OuterColorId = Shader.PropertyToID("_OuterColor");
        static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
        static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
        static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int ImpactPulseId = Shader.PropertyToID("_ImpactPulse");

        // ════════════════════════════════════════════════════════════════════════
        //  奇观 A：2 米泰坦熔岩巨刃穿顶贯岛
        // ════════════════════════════════════════════════════════════════════════
        GameObject bladeRootGo;
        Transform bladeRig, bladeAxis, bladeBodyRoot;
        Transform bladeRiftDark, bladeRiftOuter, bladeRiftVolt;
        Transform bladeWarnOuter, bladeWarnInner;
        Transform bladeCrater, bladeImpactDome, bladeWaveRing;
        Light bladeTopLight, bladeBottomLight;

        Material bladeSwordMat, bladeRiftDarkMat, bladeRiftOuterMat, bladeRiftVoltMat;
        Material bladeWarnOuterMat, bladeWarnInnerMat, bladeCraterMat, bladeDomeMat, bladeWaveMat;
        Material bladeLightningMat, bladeRockMat;

        readonly LineRenderer[] bladeBolts = new LineRenderer[BladeLightningCount];
        readonly Transform[] bladeDebrisTransforms = new Transform[BladeDebrisCount];
        readonly Vector3[] bladeDebrisVels = new Vector3[BladeDebrisCount];
        readonly Vector3[] bladeDebrisAxes = new Vector3[BladeDebrisCount];
        readonly float[] bladeDebrisScales = new float[BladeDebrisCount];
        readonly Material[] bladeDebrisMats = new Material[BladeDebrisCount];
        readonly List<Renderer> bladeSwordRenderers = new();

        bool bladeBuilt, bladePlaying, bladeImpactFired;
        float bladeElapsed = -1f;
        float bladeNextBoltT, bladeNextEmberT;

        // ════════════════════════════════════════════════════════════════════════
        //  奇观 B：1.9 米等身黑曜熔岩巨神桌后破墙举锤重砸
        // ════════════════════════════════════════════════════════════════════════
        GameObject colRootGo;
        Transform colRig, colPortalRoot, colPortalDark, colPortalOuter, colPortalSmoke;
        Transform colActorRoot, colVisual, hammerHeadAnchor, hammerChargeOrb, hammerDiscA, hammerDiscB;
        Transform colLegL, colLegR;
        Transform colWarnOuter, colWarnInner, colImpactAnchor;
        static readonly Vector3 TinyLegScale = new Vector3(0.0001f, 0.0001f, 0.0001f);
        Transform colCrater, colImpactDome, colWaveRing;
        Light colFireLight;

        FigureAnimator colAnim;
        string colFirstClipName = "";
        LineRenderer colTelegraphArc;

        Material colCharMat, colHammerMat, colPortalDarkMat, colPortalOuterMat, colPortalSmokeMat;
        Material colWarnOuterMat, colWarnInnerMat, colCraterMat, colDomeMat, colWaveMat;
        Material colTelegraphMat, colHammerOrbMat, colHammerDiscMat;

        readonly List<Renderer> colRenderers = new();
        readonly Transform[] colDebrisTransforms = new Transform[ColDebrisCount];
        readonly Vector3[] colDebrisVels = new Vector3[ColDebrisCount];
        readonly Vector3[] colDebrisAxes = new Vector3[ColDebrisCount];
        readonly float[] colDebrisScales = new float[ColDebrisCount];
        readonly Material[] colDebrisMats = new Material[ColDebrisCount];

        bool colBuilt, colPlaying, colChargePeakLogged, colImpactFired;
        float colElapsed = -1f;
        float colLastAnimTickU;
        float colCurrentU;
        Vector3 colTargetMeters;

        /// <summary>触发 2 米泰坦熔岩巨刃穿顶贯岛奇观。</summary>
        public void TriggerTitanBlade(Transform board, Vector3 localTarget = default, bool isXr = true)
        {
            if (!board) return;
            PrepareShared();
            BuildBladeIfNeeded();

            boardRoot = board;
            currentCeilingH = isXr ? CeilingH_XR : CeilingH_Desktop;
            currentBoardScale = board.lossyScale.x > 1e-4f ? (board.lossyScale.x / BoardMap.BoardScale) : 1f;
            float invScale = board.lossyScale.x > 1e-4f ? (BoardMap.BoardScale / board.lossyScale.x) : 1f;

            // 生成 24 块飞溅碎石抛物线初速度
            var rng = new System.Random((int)(Time.realtimeSinceStartup * 1000f) ^ 0x4A19);
            for (int i = 0; i < BladeDebrisCount; i++)
            {
                float ang = i / (float)BladeDebrisCount * Mathf.PI * 2f + (float)(rng.NextDouble() - 0.5) * 0.28f;
                float hSpd = 0.28f + (float)rng.NextDouble() * 0.56f;
                float vSpd = 0.44f + (float)rng.NextDouble() * 0.68f;
                bladeDebrisVels[i] = new Vector3(Mathf.Cos(ang) * hSpd, vSpd, Mathf.Sin(ang) * hSpd);
                bladeDebrisAxes[i] = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f).normalized;
                if (bladeDebrisAxes[i].sqrMagnitude < 1e-4f) bladeDebrisAxes[i] = Vector3.up;
                bladeDebrisScales[i] = 0.024f + (float)rng.NextDouble() * 0.022f;
            }

            bladeRootGo.transform.SetParent(board, false);
            Vector3 p = localTarget == default ? new Vector3(0f, 0.012f, 0.02f) : localTarget + Vector3.up * 0.012f;
            bladeRootGo.transform.localPosition = p;
            bladeRootGo.transform.localRotation = Quaternion.identity;
            bladeRootGo.transform.localScale = Vector3.one * invScale;

            if (bladeRiftDark) bladeRiftDark.localPosition = new Vector3(0f, currentCeilingH + 0.014f, 0f);
            if (bladeRiftOuter) bladeRiftOuter.localPosition = new Vector3(0f, currentCeilingH, 0f);
            if (bladeRiftVolt) bladeRiftVolt.localPosition = new Vector3(0f, currentCeilingH - 0.014f, 0f);

            bladeRootGo.SetActive(true);
            bladeElapsed = 0f;
            bladeNextBoltT = 0f;
            bladeNextEmberT = 0f;
            bladeImpactFired = false;
            bladePlaying = true;
            ApplyBladeProgress(0f);

            Debug.Log($"[WT-MEGA-BLADE] Trigger target={localTarget} ceilingH={currentCeilingH:F2} isXr={isXr}");
        }

        /// <summary>触发 1.9 米等身黑曜熔岩巨神桌后破墙举锤重砸奇观。</summary>
        public void TriggerColossusTitan(Transform board, Vector3 localTarget = default, bool isXr = true)
        {
            if (!board) return;
            PrepareShared();
            BuildColossusIfNeeded();

            boardRoot = board;
            currentBoardScale = board.lossyScale.x > 1e-4f ? (board.lossyScale.x / BoardMap.BoardScale) : 1f;
            float invScale = board.lossyScale.x > 1e-4f ? (BoardMap.BoardScale / board.lossyScale.x) : 1f;

            // 将沙盘本地目标转为真实米制相对偏移，巨神始终站在沙盘后外侧 z=-0.76m 正面面向玩家
            Vector3 baseAnchorLocal = new Vector3(0f, 0.012f, 0f);
            Vector3 targetDeltaLocal = (localTarget == default ? new Vector3(0f, 0.012f, 0.02f) : localTarget + Vector3.up * 0.012f) - baseAnchorLocal;
            colTargetMeters = targetDeltaLocal / Mathf.Max(invScale, 1e-4f);

            var rng = new System.Random((int)(Time.realtimeSinceStartup * 1000f) ^ 0x7B31);
            for (int i = 0; i < ColDebrisCount; i++)
            {
                float ang = i / (float)ColDebrisCount * Mathf.PI * 2f + (float)(rng.NextDouble() - 0.5) * 0.25f;
                float hSpd = 0.26f + (float)rng.NextDouble() * 0.58f;
                float vSpd = 0.40f + (float)rng.NextDouble() * 0.66f;
                colDebrisVels[i] = new Vector3(Mathf.Cos(ang) * hSpd, vSpd, Mathf.Sin(ang) * hSpd);
                colDebrisAxes[i] = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f).normalized;
                if (colDebrisAxes[i].sqrMagnitude < 1e-4f) colDebrisAxes[i] = Vector3.up;
                colDebrisScales[i] = 0.026f + (float)rng.NextDouble() * 0.025f;
            }

            colRootGo.transform.SetParent(board, false);
            colRootGo.transform.localPosition = baseAnchorLocal;
            colRootGo.transform.localRotation = Quaternion.identity;
            colRootGo.transform.localScale = Vector3.one * invScale;

            if (colWarnOuter) colWarnOuter.localPosition = colTargetMeters + Vector3.up * 0.004f;
            if (colWarnInner) colWarnInner.localPosition = colTargetMeters + Vector3.up * 0.0055f;
            if (colImpactAnchor) colImpactAnchor.localPosition = colTargetMeters;

            colRootGo.SetActive(true);
            colElapsed = 0f;
            colLastAnimTickU = 0f;
            colChargePeakLogged = false;
            colImpactFired = false;
            colPlaying = true;
            PlayColossusClip(1.05f, true, "Mixamo_ColossusRoar", "Cheer", "Tripo_victory_celebration", "Ready2H", "Stand");
            if (colAnim) colAnim.Tick(0.02f);
            ApplyColossusProgress(0f, 0.016f);

            Debug.Log($"[WT-MEGA-COLOSSUS] Trigger target={localTarget} isXr={isXr}");
        }

        /// <summary>立刻停止并隐藏所有破界巨物扩展演出节点。</summary>
        public void HideAndReset()
        {
            HideBladeOnly();
            HideColossusOnly();
        }

        void HideBladeOnly()
        {
            bladePlaying = false;
            bladeElapsed = -1f;
            if (bladeTopLight) bladeTopLight.enabled = false;
            if (bladeBottomLight) bladeBottomLight.enabled = false;
            if (bladeRootGo) bladeRootGo.SetActive(false);
        }

        void HideColossusOnly()
        {
            colPlaying = false;
            colElapsed = -1f;
            if (colFireLight) colFireLight.enabled = false;
            if (colTelegraphArc) colTelegraphArc.enabled = false;
            if (colRootGo) colRootGo.SetActive(false);
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (bladePlaying && bladeElapsed >= 0f)
                UpdateTitanBlade(dt);
            if (colPlaying && colElapsed >= 0f)
                UpdateColossusTitan(dt);
        }

        void LateUpdate()
        {
            if (!colPlaying || !colActorRoot) return;

            // 彻底收拢下肢隐入后墙传送门之后，避免浮空岛桌底露脚
            if (colLegL) colLegL.localScale = TinyLegScale;
            if (colLegR) colLegR.localScale = TinyLegScale;

            // 物理防穿桌底硬安全阀：抬升底座以确保重锤下沿始终落在沙盘表面之上
            if (hammerHeadAnchor && colRig && colCurrentU >= 0.35f && colCurrentU <= 0.78f)
            {
                float headY = colRig.InverseTransformPoint(hammerHeadAnchor.position).y;
                if (headY < 0.22f)
                    colActorRoot.localPosition += Vector3.up * (0.22f - headY);
            }
        }

        void OnDestroy()
        {
            if (bladeRootGo) DestroyImmediate(bladeRootGo);
            if (colRootGo) DestroyImmediate(colRootGo);

            foreach (var m in ownedMaterials)
                if (m) DestroyImmediate(m);
            ownedMaterials.Clear();

            if (darkRiftTex) DestroyImmediate(darkRiftTex);
            if (riftSealTex) DestroyImmediate(riftSealTex);
            if (craterTex) DestroyImmediate(craterTex);
            if (flowTex) DestroyImmediate(flowTex);
            if (noiseTex) DestroyImmediate(noiseTex);
            if (rockAlbedoTex) DestroyImmediate(rockAlbedoTex);
            if (rockEmisTex) DestroyImmediate(rockEmisTex);

            if (discMesh) DestroyImmediate(discMesh);
            if (domeMesh) DestroyImmediate(domeMesh);
            if (sonicRingMesh) DestroyImmediate(sonicRingMesh);
            if (rockMesh) DestroyImmediate(rockMesh);
            if (sphereMesh) DestroyImmediate(sphereMesh);
        }

        // ════════════════════════════════════════════════════════════════════════
        //  奇观 A 更新与构建：2 米泰坦熔岩巨刃穿顶贯岛
        // ════════════════════════════════════════════════════════════════════════
        void UpdateTitanBlade(float dt)
        {
            bladeElapsed += dt;
            float u = bladeElapsed / BladeDuration;
            if (u >= 1f)
            {
                HideBladeOnly();
                return;
            }

            // 每 0.055s 刷新 6 道蓝白锯齿雷霆电弧
            if (bladeElapsed >= bladeNextBoltT)
            {
                bladeNextBoltT = bladeElapsed + 0.055f;
                RefreshBladeLightning(u);
            }

            // 贯入驻留期沿剑脊与穿底剑尖持续洒出熔岩火星
            if (u >= BladeImpactU && u <= 0.80f && bladeElapsed >= bladeNextEmberT)
            {
                bladeNextEmberT = bladeElapsed + 0.065f;
                if (!hitFx) hitFx = FindAnyObjectByType<HitFx>();
                if (hitFx && bladeBodyRoot)
                {
                    float kScale = boardRoot && boardRoot.lossyScale.x > 1e-4f ? boardRoot.lossyScale.x / BoardMap.BoardScale : 1f;
                    Vector3 alongPos = bladeBodyRoot.TransformPoint(new Vector3(0f, Random.Range(0.06f, 0.95f), 0f));
                    hitFx.EmberBurst(alongPos, new Color(1.0f, 0.45f, 0.10f, 1f), 3, 0.032f, 0.16f, 0.0068f, 0.90f, kScale);
                }
            }

            // 撞击瞬间引爆沙盘沉震 + 粒子大爆发 + 打印 [WT-MEGA-BLADE] Impact!
            if (u >= BladeImpactU && !bladeImpactFired)
            {
                bladeImpactFired = true;
                Debug.Log("[WT-MEGA-BLADE] Impact!");

                if (shakeHost && boardRoot)
                    shakeHost.PulseBoardShake(boardRoot, 0.55f, 0.0055f);

                if (!hitFx) hitFx = FindAnyObjectByType<HitFx>();
                if (hitFx && bladeRootGo)
                {
                    float kScale = boardRoot && boardRoot.lossyScale.x > 1e-4f ? boardRoot.lossyScale.x / BoardMap.BoardScale : 1f;
                    Vector3 gPos = bladeRootGo.transform.position;
                    hitFx.BurstSkybladeImpact(gPos, false, kScale * 1.45f);
                    hitFx.DustBurst(gPos, new Color(0.22f, 0.14f, 0.10f, 0.86f), 22, 0.045f, 0.28f, 0.072f, 0.085f, 1.25f, kScale * 1.25f);
                    hitFx.EmberBurst(gPos + Vector3.up * (0.04f * kScale), new Color(1.0f, 0.46f, 0.10f, 1f), 32, 0.16f, 0.34f, 0.009f, 1.75f, kScale * 1.25f);
                }
            }

            ApplyBladeProgress(u);
        }

        void BuildBladeIfNeeded()
        {
            if (bladeBuilt) return;
            bladeBuilt = true;

            Color deepCrimson = new Color(0.90f, 0.14f, 0.02f, 1f);
            Color moltenGold = new Color(1.0f, 0.56f, 0.08f, 1f);
            Color darkVoid = new Color(0.05f, 0.01f, 0.09f, 1f);
            Color arcBlue = new Color(0.35f, 0.80f, 1.0f, 1f);
            Color arcWhite = new Color(0.84f, 0.95f, 1.0f, 1f);

            // 巨刃材质：深熔岩暗铁 + 高亮橘金轮廓（零纯白过曝）
            var swShader = Shader.Find("WarTable/SkybladeVfx") ?? Shader.Find("WarTable/StylizedMini") ?? Shader.Find("Universal Render Pipeline/Lit");
            bladeSwordMat = new Material(swShader) { name = "M_TitanBlade_Vfx", enableInstancing = true };
            var swTex = Resources.Load<Texture2D>("Mythic/Skyblade/albedo");
            if (swTex && bladeSwordMat.HasProperty("_BaseMap")) bladeSwordMat.SetTexture("_BaseMap", swTex);
            if (bladeSwordMat.HasProperty(BaseColorId)) bladeSwordMat.SetColor(BaseColorId, new Color(0.58f, 0.50f, 0.48f, 1f));
            if (bladeSwordMat.HasProperty("_ShadowColor")) bladeSwordMat.SetColor("_ShadowColor", new Color(0.12f, 0.06f, 0.08f, 1f));
            if (bladeSwordMat.HasProperty("_RimColor")) bladeSwordMat.SetColor("_RimColor", new Color(1.0f, 0.45f, 0.08f, 1f));
            if (bladeSwordMat.HasProperty("_RimStrength")) bladeSwordMat.SetFloat("_RimStrength", 1.35f);
            if (bladeSwordMat.HasProperty("_RuneGlowColor")) bladeSwordMat.SetColor("_RuneGlowColor", new Color(1.0f, 0.50f, 0.08f, 1f));
            if (bladeSwordMat.HasProperty("_DissolveEdgeColor")) bladeSwordMat.SetColor("_DissolveEdgeColor", new Color(1.0f, 0.48f, 0.08f, 1f));
            if (bladeSwordMat.HasProperty("_Gloss")) bladeSwordMat.SetFloat("_Gloss", 0.72f);
            if (bladeSwordMat.HasProperty("_Ambient")) bladeSwordMat.SetFloat("_Ambient", 0.62f);
            if (bladeSwordMat.HasProperty("_SweepSpeed")) bladeSwordMat.SetFloat("_SweepSpeed", 6.5f);
            if (bladeSwordMat.HasProperty(DissolveId)) bladeSwordMat.SetFloat(DissolveId, 0f);
            if (bladeSwordMat.HasProperty(ImpactPulseId)) bladeSwordMat.SetFloat(ImpactPulseId, 0f);
            ownedMaterials.Add(bladeSwordMat);

            // 天花板 3 层紫红雷暴裂隙（暗核强制 AlphaBlend，外环压低过曝并调浓橙红）
            bladeRiftDarkMat = MakeMagicMat("M_BladeRiftDark", darkRiftTex, new Vector4(0f, 0f, -0.14f, 0.12f),
                0.08f, 0f, 0f, Vector4.zero, 1.0f, 3.2f, 1.0f, 0f, darkVoid, new Color(0.45f, 0.06f, 0.12f, 1f), moltenGold, alphaBlend: true, queue: 3180);
            bladeRiftOuterMat = MakeMagicMat("M_BladeRiftOuter", riftSealTex, new Vector4(0f, 0f, 0.16f, -0.12f),
                0.03f, 0f, 0f, Vector4.zero, 1.0f, 2.2f, 0.88f, 1.8f, deepCrimson, new Color(0.95f, 0.28f, 0.03f, 1f), moltenGold, alphaBlend: false, queue: 3190);
            bladeRiftVoltMat = MakeMagicMat("M_BladeRiftVolt", riftSealTex, new Vector4(0f, 0f, -0.22f, 0.18f),
                0.025f, 0f, 0f, Vector4.zero, 1.0f, 2.2f, 1.20f, 1.8f, new Color(0.55f, 0.18f, 0.92f, 1f), arcBlue, arcWhite, alphaBlend: false, queue: 3192);

            // 地面预警双盘 + 焦黑裂坑 + 浓橙红冲击波环与小穹顶
            bladeWarnOuterMat = MakeMagicMat("M_BladeWarnOuter", riftSealTex, new Vector4(0f, 0f, 0.12f, -0.10f),
                0.015f, 0f, 0f, Vector4.zero, 1.0f, 2.2f, 1.15f, 1.6f, deepCrimson, moltenGold, moltenGold, alphaBlend: false, queue: 3186);
            bladeWarnInnerMat = MakeMagicMat("M_BladeWarnInner", riftSealTex, new Vector4(0f, 0f, -0.18f, 0.14f),
                0.018f, 0f, 0f, Vector4.zero, 1.0f, 2.2f, 1.20f, 1.6f, new Color(0.95f, 0.25f, 0.04f, 1f), moltenGold, moltenGold, alphaBlend: false, queue: 3187);
            bladeCraterMat = MakeMagicMat("M_BladeCraterDark", craterTex, new Vector4(0f, 0f, 0.06f, -0.05f),
                0.02f, 0f, 0f, Vector4.zero, 1.0f, 3.4f, 1.0f, 0f, new Color(0.06f, 0.015f, 0.015f, 1f), deepCrimson, moltenGold, alphaBlend: true, queue: 3183);
            bladeDomeMat = MakeMagicMat("M_BladeImpactDome", flowTex, new Vector4(0.22f, -1.2f, -0.32f, -1.6f),
                0.14f, 0f, 2.4f, new Vector4(0.10f, 0f, 0f, 0f), 0f, 2.2f, 1.10f, 1.8f, deepCrimson, moltenGold, moltenGold, alphaBlend: false, queue: 3200);
            bladeWaveMat = MakeMagicMat("M_BladeGroundWave", flowTex, new Vector4(0.25f, 0.9f, -0.28f, -1.3f),
                0.11f, 0f, 0f, Vector4.zero, 0f, 2.1f, 1.22f, 1.9f, deepCrimson, moltenGold, moltenGold, alphaBlend: false, queue: 3202);

            // 锯齿雷霆电弧材质（WarTable/SoftParticle）
            var shSoft = Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
            bladeLightningMat = new Material(shSoft) { name = "M_BladeLightningArc", renderQueue = 3216, enableInstancing = true };
            if (bladeLightningMat.HasProperty("_SrcBlend")) bladeLightningMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (bladeLightningMat.HasProperty("_DstBlend")) bladeLightningMat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (bladeLightningMat.HasProperty(BaseColorId)) bladeLightningMat.SetColor(BaseColorId, new Color(0.70f, 0.92f, 1.0f, 1f));
            ownedMaterials.Add(bladeLightningMat);

            bladeRockMat = MakeRockMaterial("M_TitanBladeDebrisRock");

            bladeRootGo = new GameObject("TitanBladeSpectacleRoot");
            bladeRig = bladeRootGo.transform;

            bladeAxis = new GameObject("TitanBladeAxis").transform;
            bladeAxis.SetParent(bladeRig, false);
            bladeAxis.localRotation = Quaternion.Euler(6f, 0f, -13f);

            // 天花板 3 层紫红雷暴裂隙
            bladeRiftDark = CreateMeshNode("BladeSkyRiftDark", discMesh, bladeRiftDarkMat, bladeAxis, new Vector3(0f, currentCeilingH + 0.014f, 0f), new Vector3(0.80f, 1f, 0.80f));
            bladeRiftOuter = CreateMeshNode("BladeSkyRiftOuter", discMesh, bladeRiftOuterMat, bladeAxis, new Vector3(0f, currentCeilingH, 0f), new Vector3(0.78f, 1f, 0.78f));
            bladeRiftVolt = CreateMeshNode("BladeSkyRiftVolt", discMesh, bladeRiftVoltMat, bladeAxis, new Vector3(0f, currentCeilingH - 0.014f, 0f), new Vector3(0.55f, 1f, 0.55f));

            // 2 米泰坦巨刃主体（剑尖位于局部 y=0，向上伸展）
            bladeBodyRoot = new GameObject("TitanBladeMeshRoot").transform;
            bladeBodyRoot.SetParent(bladeAxis, false);
            var swordPf = Resources.Load<GameObject>("Mythic/Skyblade/model");
            if (swordPf)
            {
                var swObj = Instantiate(swordPf, bladeBodyRoot, false);
                swObj.name = "TitanBladeHighMesh";
                swObj.transform.localPosition = Vector3.zero;
                swObj.transform.localScale = new Vector3(1.55f, 1.48f, 1.55f);
                foreach (var c in swObj.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
                foreach (var mr in swObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.sharedMaterial = bladeSwordMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    bladeSwordRenderers.Add(mr);
                }
            }
            else
            {
                var fb = GameObject.CreatePrimitive(PrimitiveType.Cube);
                fb.name = "TitanBladeFallback";
                var col = fb.GetComponent<Collider>(); if (col) DestroyImmediate(col);
                fb.transform.SetParent(bladeBodyRoot, false);
                fb.transform.localPosition = new Vector3(0f, 0.90f, 0f);
                fb.transform.localScale = new Vector3(0.28f, 1.80f, 0.07f);
                var mr = fb.GetComponent<MeshRenderer>();
                mr.sharedMaterial = bladeSwordMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                bladeSwordRenderers.Add(mr);
            }

            // 6 道高压蓝白锯齿雷霆电弧
            for (int i = 0; i < BladeLightningCount; i++)
            {
                var bGo = new GameObject("TitanBladeLightning_" + i);
                bGo.transform.SetParent(bladeAxis, false);
                var lr = bGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.sharedMaterial = bladeLightningMat;
                lr.positionCount = 12;
                lr.startWidth = i < 4 ? 0.016f : 0.013f;
                lr.endWidth = 0.007f;
                lr.startColor = new Color(0.82f, 0.96f, 1.0f, 0.95f);
                lr.endColor = new Color(0.35f, 0.80f, 1.0f, 0.88f);
                lr.shadowCastingMode = ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.enabled = false;
                bladeBolts[i] = lr;
            }

            // 地面预警双盘 + 焦黑裂印 + 冲击穹顶 + 破界热浪环
            bladeWarnOuter = CreateMeshNode("BladeWarnOuter", discMesh, bladeWarnOuterMat, bladeRig, Vector3.up * 0.004f, new Vector3(0.28f, 1f, 0.28f));
            bladeWarnInner = CreateMeshNode("BladeWarnInner", discMesh, bladeWarnInnerMat, bladeRig, Vector3.up * 0.0055f, new Vector3(0.18f, 1f, 0.18f));
            bladeCrater = CreateMeshNode("BladeGroundCrater", discMesh, bladeCraterMat, bladeRig, Vector3.up * 0.0035f, new Vector3(0.36f, 1f, 0.36f));
            bladeImpactDome = CreateMeshNode("BladeImpactDome", domeMesh, bladeDomeMat, bladeRig, Vector3.up * 0.002f, Vector3.one * 0.05f);
            bladeWaveRing = CreateMeshNode("BladeWaveRing", sonicRingMesh, bladeWaveMat, bladeRig, Vector3.up * 0.008f, Vector3.one * 0.05f);

            // 24 块飞溅碎石
            for (int i = 0; i < BladeDebrisCount; i++)
            {
                var dm = new Material(bladeRockMat) { name = "M_BladeDebris_" + i };
                ownedMaterials.Add(dm);
                bladeDebrisMats[i] = dm;
                bladeDebrisTransforms[i] = CreateMeshNode("BladeDebris_" + i, rockMesh, dm, bladeRig, Vector3.zero, Vector3.one * 0.03f);
                bladeDebrisTransforms[i].gameObject.SetActive(false);
            }

            // 上橘金火光 + 下冷蓝电光双 PointLight
            bladeTopLight = CreatePointLight("BladeTopFireLight", bladeRig, new Vector3(0f, 0.35f, 0f), new Color(1.0f, 0.45f, 0.10f, 1f), 2.6f);
            bladeBottomLight = CreatePointLight("BladeBottomBoltLight", bladeRig, new Vector3(0f, -0.45f, 0f), new Color(0.25f, 0.72f, 1.0f, 1f), 2.4f);
        }

        void RefreshBladeLightning(float u)
        {
            bool visible = u >= 0.06f && u <= 0.78f;
            float fade = u > 0.65f ? Mathf.Clamp01(1f - (u - 0.65f) / 0.13f) : SmoothEdge(0.06f, 0.13f, u);
            float swordTipY = u < 0.14f
                ? currentCeilingH + 0.10f
                : u < BladeImpactU
                    ? Mathf.Lerp(currentCeilingH + 0.10f, -0.52f, Mathf.Pow((u - 0.14f) / (BladeImpactU - 0.14f), 1.9f))
                    : -0.52f;

            for (int b = 0; b < BladeLightningCount; b++)
            {
                var lr = bladeBolts[b];
                if (!lr) continue;

                bool showBolt = visible && (b < 4 || u >= BladeImpactU);
                lr.enabled = showBolt;
                if (!showBolt) continue;

                Color cStart = new Color(0.84f, 0.96f, 1.0f, fade * 0.95f);
                Color cEnd = new Color(0.35f, 0.80f, 1.0f, fade * 0.82f);
                lr.startColor = cStart;
                lr.endColor = cEnd;

                int count = lr.positionCount;
                if (b < 4)
                {
                    // 上段 4 道：天花板裂隙环沿剑身劈至沙盘表面
                    float ang = b * (Mathf.PI * 0.5f) + Time.unscaledTime * 2.1f;
                    Vector3 p0 = new Vector3(Mathf.Cos(ang) * 0.38f, currentCeilingH - 0.02f, Mathf.Sin(ang) * 0.38f);
                    float endY = Mathf.Max(0.02f, swordTipY + 0.08f);
                    Vector3 p1 = new Vector3(Mathf.Cos(ang + 0.45f) * 0.16f, endY, Mathf.Sin(ang + 0.45f) * 0.16f);

                    for (int k = 0; k < count; k++)
                    {
                        float t = k / (float)(count - 1);
                        Vector3 pos = Vector3.Lerp(p0, p1, t);
                        if (k > 0 && k < count - 1)
                        {
                            float amp = Mathf.Sin(t * Mathf.PI) * 0.095f;
                            pos += new Vector3(Random.Range(-amp, amp), Random.Range(-amp * 0.5f, amp * 0.5f), Random.Range(-amp, amp));
                        }
                        lr.SetPosition(k, pos);
                    }
                }
                else
                {
                    // 下段 2 道：从穿出浮空岛底部的剑尖向四周客厅空气狂跳电弧
                    float ang = (b - 4) * Mathf.PI + Random.Range(-0.8f, 0.8f);
                    Vector3 p0 = new Vector3(0f, -0.44f, 0f);
                    Vector3 p1 = new Vector3(Mathf.Cos(ang) * Random.Range(0.28f, 0.52f), Random.Range(-0.56f, -0.22f), Mathf.Sin(ang) * Random.Range(0.28f, 0.52f));
                    for (int k = 0; k < count; k++)
                    {
                        float t = k / (float)(count - 1);
                        Vector3 pos = Vector3.Lerp(p0, p1, t);
                        if (k > 0 && k < count - 1)
                        {
                            float amp = Mathf.Sin(t * Mathf.PI) * 0.075f;
                            pos += new Vector3(Random.Range(-amp, amp), Random.Range(-amp, amp), Random.Range(-amp, amp));
                        }
                        lr.SetPosition(k, pos);
                    }
                }
            }
        }

        void ApplyBladeProgress(float u)
        {
            // 1. 天花板 3 层紫红雷暴裂隙（u=0~0.78 撕裂翻涌，随后溶解闭合）
            float riftFade = u < 0.10f ? SmoothEdge(0f, 0.10f, u) : u > 0.72f ? Mathf.Clamp01(1f - SmoothEdge(0.72f, 0.90f, u)) : 1f;
            float riftScale = Mathf.Lerp(0.24f, 1.0f, SmoothEdge(0f, 0.14f, u));
            float riftDissolve = u > 0.72f ? Mathf.Clamp01((u - 0.72f) / 0.18f) : 0f;

            if (bladeRiftDark)
            {
                bool vis = riftFade > 0.01f;
                bladeRiftDark.gameObject.SetActive(vis);
                if (vis)
                {
                    bladeRiftDark.localScale = new Vector3(0.80f * riftScale, 1f, 0.80f * riftScale);
                    bladeRiftDark.localRotation = Quaternion.Euler(0f, -u * 130f, 0f);
                    bladeRiftDarkMat.SetFloat(DissolveId, riftDissolve);
                    SetRendererColor(bladeRiftDark, new Color(1f, 1f, 1f, riftFade * 0.95f));
                }
            }
            if (bladeRiftOuter && bladeRiftVolt)
            {
                bool vis = riftFade > 0.01f;
                bladeRiftOuter.gameObject.SetActive(vis);
                bladeRiftVolt.gameObject.SetActive(vis);
                if (vis)
                {
                    bladeRiftOuter.localScale = new Vector3(0.78f * riftScale, 1f, 0.78f * riftScale);
                    bladeRiftVolt.localScale = new Vector3(0.55f * riftScale, 1f, 0.55f * riftScale);
                    bladeRiftOuter.localRotation = Quaternion.Euler(0f, u * 165f, 0f);
                    bladeRiftVolt.localRotation = Quaternion.Euler(0f, -u * 230f, 0f);
                    bladeRiftOuterMat.SetFloat(DissolveId, riftDissolve);
                    bladeRiftVoltMat.SetFloat(DissolveId, riftDissolve);
                    SetRendererColor(bladeRiftOuter, new Color(1f, 1f, 1f, riftFade * 0.92f));
                    SetRendererColor(bladeRiftVolt, new Color(1f, 1f, 1f, riftFade * 0.92f));
                }
            }

            // 2. 地面收缩预警法阵
            bool showWarn = u < BladeImpactU + 0.05f;
            if (bladeWarnOuter && bladeWarnInner)
            {
                bladeWarnOuter.gameObject.SetActive(showWarn);
                bladeWarnInner.gameObject.SetActive(showWarn);
                if (showWarn)
                {
                    float wT = Mathf.Clamp01(u / BladeImpactU);
                    float wFade = u > BladeImpactU ? Mathf.Clamp01(1f - (u - BladeImpactU) / 0.05f) : SmoothEdge(0f, 0.06f, u);
                    float rOut = Mathf.Lerp(0.32f, 0.16f, wT);
                    float rIn = Mathf.Lerp(0.22f, 0.10f, wT);
                    bladeWarnOuter.localScale = new Vector3(rOut, 1f, rOut);
                    bladeWarnInner.localScale = new Vector3(rIn, 1f, rIn);
                    bladeWarnOuter.localRotation = Quaternion.Euler(0f, u * 210f, 0f);
                    bladeWarnInner.localRotation = Quaternion.Euler(0f, -u * 300f, 0f);
                    SetRendererColor(bladeWarnOuter, new Color(1f, 1f, 1f, wFade * 0.92f));
                    SetRendererColor(bladeWarnInner, new Color(1f, 1f, 1f, wFade * 0.92f));
                }
            }

            // 3. 2 米泰坦巨刃主体穿顶贯岛
            if (bladeBodyRoot)
            {
                bool showSword = u >= 0.05f && u <= 0.98f;
                bladeBodyRoot.gameObject.SetActive(showSword);
                if (showSword)
                {
                    float swY, swDissolve = 0f, pulse = 0f, swScale = 1f;
                    if (u < 0.14f)
                    {
                        float p = SmoothEdge(0.05f, 0.14f, u);
                        swY = Mathf.Lerp(currentCeilingH + 0.16f, currentCeilingH - 0.12f, p);
                        swScale = Mathf.Lerp(0.45f, 1.0f, p);
                    }
                    else if (u < BladeImpactU)
                    {
                        float slam = (u - 0.14f) / (BladeImpactU - 0.14f);
                        swY = Mathf.Lerp(currentCeilingH - 0.12f, -0.52f, Mathf.Pow(slam, 1.9f));
                        pulse = slam > 0.65f ? (slam - 0.65f) / 0.35f : 0f;
                    }
                    else if (u < 0.78f)
                    {
                        float hold = (u - BladeImpactU) / (0.78f - BladeImpactU);
                        swY = -0.52f + Mathf.Sin(hold * 46f) * (1f - hold) * 0.0045f;
                        pulse = Mathf.Pow(1f - hold, 1.8f) * 1.15f;
                    }
                    else
                    {
                        float dU = Mathf.Clamp01((u - 0.78f) / 0.20f);
                        swY = -0.52f;
                        swDissolve = dU;
                        pulse = 0.20f * (1f - dU);
                    }

                    bladeBodyRoot.localPosition = new Vector3(0f, swY, 0f);
                    bladeBodyRoot.localRotation = Quaternion.Euler(0f, 32f, 0f);
                    bladeBodyRoot.localScale = Vector3.one * swScale;

                    if (bladeSwordMat)
                    {
                        if (bladeSwordMat.HasProperty(DissolveId)) bladeSwordMat.SetFloat(DissolveId, swDissolve);
                        if (bladeSwordMat.HasProperty(ImpactPulseId)) bladeSwordMat.SetFloat(ImpactPulseId, pulse);
                    }
                }
            }

            // 4. 上下双 PointLight 照亮整个房间与岛底剑尖
            float lightRatio = u < BladeImpactU
                ? Mathf.Lerp(0.25f, 0.65f, SmoothEdge(0.06f, BladeImpactU, u))
                : u < 0.75f
                    ? Mathf.Lerp(1.0f, 0.38f, (u - BladeImpactU) / (0.75f - BladeImpactU))
                    : Mathf.Clamp01(1f - (u - 0.75f) / 0.22f) * 0.38f;
            if (bladeTopLight)
            {
                bladeTopLight.enabled = lightRatio > 0.02f;
                bladeTopLight.range = 2.6f * currentBoardScale;
                bladeTopLight.intensity = 7.5f * lightRatio;
            }
            if (bladeBottomLight)
            {
                bool bOn = u >= BladeImpactU - 0.02f && lightRatio > 0.02f;
                bladeBottomLight.enabled = bOn;
                bladeBottomLight.range = 2.4f * currentBoardScale;
                bladeBottomLight.intensity = 5.5f * lightRatio;
            }

            // 5. 地面焦黑裂印 + 冲击波穹顶 + 0.78m 冲出桌沿热浪环
            if (bladeCrater)
            {
                float cU = Mathf.Clamp01((u - BladeImpactU) / (1f - BladeImpactU));
                bool cVis = cU > 0.001f && cU < 0.99f;
                bladeCrater.gameObject.SetActive(cVis);
                if (cVis)
                {
                    float pop = cU < 0.06f ? Mathf.Lerp(0.45f, 1f, cU / 0.06f) : 1f;
                    float fade = cU > 0.72f ? Mathf.Clamp01(1f - (cU - 0.72f) / 0.28f) : 1f;
                    bladeCrater.localScale = new Vector3(0.36f * pop, 1f, 0.36f * pop);
                    SetRendererColor(bladeCrater, new Color(1f, 1f, 1f, 0.95f * fade));
                }
            }
            if (bladeImpactDome)
            {
                float dU = Mathf.Clamp01((u - BladeImpactU) / 0.22f);
                bool dVis = dU > 0.001f && dU < 0.99f;
                bladeImpactDome.gameObject.SetActive(dVis);
                if (dVis)
                {
                    float ease = 1f - (1f - dU) * (1f - dU);
                    float rad = Mathf.Lerp(0.06f, 0.44f, ease);
                    bladeImpactDome.localScale = new Vector3(rad, rad * 0.56f, rad);
                    bladeImpactDome.localRotation = Quaternion.Euler(0f, dU * 110f, 0f);
                    bladeDomeMat.SetFloat(DissolveId, Mathf.Pow(dU, 1.35f));
                    SetRendererColor(bladeImpactDome, new Color(1f, 1f, 1f, (1f - dU) * 0.92f));
                }
            }
            if (bladeWaveRing)
            {
                float wU = Mathf.Clamp01((u - BladeImpactU) / 0.20f);
                bool wVis = wU > 0.001f && wU < 0.99f;
                bladeWaveRing.gameObject.SetActive(wVis);
                if (wVis)
                {
                    float ease = 1f - (1f - wU) * (1f - wU);
                    float rad = Mathf.Lerp(0.06f, 0.78f, ease);
                    bladeWaveRing.localScale = new Vector3(rad, 0.025f, rad);
                    bladeWaveRing.localRotation = Quaternion.Euler(0f, wU * 150f, 0f);
                    bladeWaveMat.SetFloat(DissolveId, Mathf.Clamp01(wU * 1.15f - 0.08f));
                    SetRendererColor(bladeWaveRing, new Color(1f, 1f, 1f, (1f - wU) * 0.94f));
                }
            }

            // 6. 24 块飞溅熔岩碎石
            float postSec = (u - BladeImpactU) * BladeDuration;
            UpdateDebrisArray(u >= BladeImpactU, postSec, 1.65f, Vector3.zero,
                bladeDebrisTransforms, bladeDebrisVels, bladeDebrisAxes, bladeDebrisScales);
        }

        // ════════════════════════════════════════════════════════════════════════
        //  奇观 B 更新与构建：1.9 米等身黑曜熔岩巨神桌后破墙举锤重砸
        // ════════════════════════════════════════════════════════════════════════
        void UpdateColossusTitan(float dt)
        {
            colElapsed += dt;
            float u = colElapsed / ColDuration;
            if (u >= 1f)
            {
                HideColossusOnly();
                return;
            }
            ApplyColossusProgress(u, dt);
        }

        void BuildColossusIfNeeded()
        {
            if (colBuilt) return;
            colBuilt = true;

            Color deepCrimson = new Color(0.90f, 0.14f, 0.02f, 1f);
            Color moltenGold = new Color(1.0f, 0.56f, 0.08f, 1f);
            Color abyssVoid = new Color(0.06f, 0.015f, 0.015f, 1f);

            var shMini = Shader.Find("WarTable/StylizedMini") ?? Shader.Find("Universal Render Pipeline/Lit");
            colCharMat = LoadStylizedMat(shMini, "M_MegaColossusChar", "Mythic/ObsidianColossus/albedo",
                new Color(0.10f, 0.04f, 0.05f, 1f), new Color(1.0f, 0.36f, 0.06f, 1f), 1.45f, 0.28f, 0.58f, 2.18f);
            colHammerMat = LoadStylizedMat(shMini, "M_MegaColossusHammer", "Mythic/ColossusHammer/albedo",
                new Color(0.10f, 0.04f, 0.05f, 1f), new Color(1.0f, 0.42f, 0.08f, 1f), 1.45f, 0.42f, 0.62f, 1.48f);

            colPortalDarkMat = MakeMagicMat("M_ColPortalDark", darkRiftTex, new Vector4(0f, 0f, -0.14f, 0.12f),
                0.08f, 0f, 0f, Vector4.zero, 1.0f, 3.2f, 1.0f, 0f, abyssVoid, new Color(0.45f, 0.05f, 0.02f, 1f), moltenGold, alphaBlend: true, queue: 3180);
            colPortalOuterMat = MakeMagicMat("M_ColPortalOuter", riftSealTex, new Vector4(0f, 0f, 0.16f, -0.12f),
                0.03f, 0f, 0f, Vector4.zero, 1.0f, 2.2f, 0.78f, 1.8f, deepCrimson, new Color(0.95f, 0.24f, 0.03f, 1f), moltenGold, alphaBlend: false, queue: 3190);
            colPortalSmokeMat = MakeMagicMat("M_ColPortalSmoke", darkRiftTex, new Vector4(0f, 0f, 0.10f, 0.10f),
                0.10f, 0f, 0f, Vector4.zero, 1.0f, 3.6f, 0.95f, 0f, abyssVoid, deepCrimson, moltenGold, alphaBlend: true, queue: 3179);

            colWarnOuterMat = MakeMagicMat("M_ColWarnOuter", riftSealTex, new Vector4(0f, 0f, 0.14f, -0.10f),
                0.015f, 0f, 0f, Vector4.zero, 1.0f, 2.2f, 1.15f, 1.6f, deepCrimson, moltenGold, moltenGold, alphaBlend: false, queue: 3186);
            colWarnInnerMat = MakeMagicMat("M_ColWarnInner", riftSealTex, new Vector4(0f, 0f, -0.18f, 0.14f),
                0.018f, 0f, 0f, Vector4.zero, 1.0f, 2.2f, 1.22f, 1.7f, deepCrimson, moltenGold, moltenGold, alphaBlend: false, queue: 3187);

            colCraterMat = MakeMagicMat("M_ColCraterDark", craterTex, new Vector4(0f, 0f, 0.06f, -0.05f),
                0.02f, 0f, 0f, Vector4.zero, 1.0f, 3.4f, 1.0f, 0f, abyssVoid, deepCrimson, moltenGold, alphaBlend: true, queue: 3183);
            colDomeMat = MakeMagicMat("M_ColImpactDome", flowTex, new Vector4(0.22f, -1.2f, -0.32f, -1.6f),
                0.14f, 0f, 2.3f, new Vector4(0.10f, 0f, 0f, 0f), 0f, 2.2f, 1.12f, 1.9f, deepCrimson, moltenGold, moltenGold, alphaBlend: false, queue: 3200);
            colWaveMat = MakeMagicMat("M_ColGroundWave", flowTex, new Vector4(0.26f, 0.95f, -0.30f, -1.3f),
                0.11f, 0f, 0f, Vector4.zero, 0f, 2.1f, 1.24f, 2.0f, deepCrimson, moltenGold, moltenGold, alphaBlend: false, queue: 3202);

            colTelegraphMat = MakeMagicMat("M_ColTelegraphArc", flowTex, new Vector4(-2.6f, 0f, -3.2f, 0f),
                0.10f, 0f, 0f, Vector4.zero, 0f, 2.1f, 1.25f, 0f, deepCrimson, moltenGold, moltenGold, alphaBlend: false, queue: 3214);
            colHammerOrbMat = MakeMagicMat("M_ColHammerOrb", flowTex, new Vector4(0.30f, -1.5f, -0.35f, 1.8f),
                0.16f, 0f, 1.8f, Vector4.zero, 0f, 2.2f, 1.22f, 0f, deepCrimson, moltenGold, moltenGold, alphaBlend: false, queue: 3212);
            colHammerDiscMat = MakeMagicMat("M_ColHammerDisc", riftSealTex, new Vector4(0f, 0f, 0.20f, -0.18f),
                0.02f, 0f, 0f, Vector4.zero, 1.0f, 2.1f, 1.20f, 1.8f, deepCrimson, moltenGold, moltenGold, alphaBlend: false, queue: 3211);

            colRootGo = new GameObject("MegaColossusSpectacleRoot");
            colRig = colRootGo.transform;

            // 1. 沙盘后墙竖立暗红深渊裂隙门 (z=-1.04m, 绕 X 轴旋转 90° 面向 +Z 玩家)
            colPortalRoot = new GameObject("ColossusWallPortal").transform;
            colPortalRoot.SetParent(colRig, false);
            colPortalRoot.localPosition = new Vector3(0f, 0.52f, -1.04f);
            colPortalRoot.localRotation = Quaternion.Euler(90f, 0f, 0f);
            colPortalSmoke = CreateMeshNode("ColPortalSmoke", discMesh, colPortalSmokeMat, colPortalRoot, new Vector3(0f, -0.02f, 0f), new Vector3(0.975f, 1f, 0.975f));
            colPortalDark = CreateMeshNode("ColPortalDark", discMesh, colPortalDarkMat, colPortalRoot, Vector3.zero, new Vector3(0.85f, 1f, 0.85f));
            colPortalOuter = CreateMeshNode("ColPortalOuter", discMesh, colPortalOuterMat, colPortalRoot, new Vector3(0f, 0.015f, 0f), new Vector3(0.825f, 1f, 0.825f));

            // 2. 1.9 米等身黑曜巨神骨骼主体（置于沙盘后墙面裂隙前 z=-1.04m、下肢收拢隐藏于传送门与沙盘之后，正面朝 +Z 直视玩家）
            colActorRoot = new GameObject("ColossusTitanActor").transform;
            colActorRoot.SetParent(colRig, false);
            colActorRoot.localPosition = new Vector3(0f, -1.48f, -1.04f);
            colActorRoot.localRotation = Quaternion.identity;

            var colPf = Resources.Load<GameObject>("Mythic/ObsidianColossus/model");
            if (colPf)
            {
                var go = Instantiate(colPf, colActorRoot, false);
                go.name = "ColossusTitanMesh";
                colVisual = go.transform;
                colVisual.localScale = Vector3.one * 0.88f; // 2.18m × 0.88 = ~1.92m
                StripCollidersAndShadows(go, colCharMat, colRenderers);
                colLegL = FindDeep(colVisual, "mixamorig:LeftUpLeg") ?? FindDeep(colVisual, "LeftUpLeg");
                colLegR = FindDeep(colVisual, "mixamorig:RightUpLeg") ?? FindDeep(colVisual, "RightUpLeg");

                var grip = FindDeep(colVisual, "GripR") ?? FindDeep(colVisual, "RightHand");
                if (grip)
                {
                    var hmPf = Resources.Load<GameObject>("Mythic/ColossusHammer/model");
                    if (hmPf)
                    {
                        var hmGo = Instantiate(hmPf, grip, false);
                        hmGo.name = "MegaColossusHammer";
                        hmGo.transform.localScale = Vector3.one * 0.82f;
                        if (grip.name != "GripR")
                        {
                            hmGo.transform.localPosition = new Vector3(0f, 0.06f, 0f);
                            hmGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                        }
                        StripCollidersAndShadows(hmGo, colHammerMat, colRenderers);

                        hammerHeadAnchor = new GameObject("MegaHammerHeadAnchor").transform;
                        hammerHeadAnchor.SetParent(hmGo.transform, false);
                        hammerHeadAnchor.localPosition = new Vector3(0f, 1.05f, 0f);
                    }
                }

                var animTarget = go.GetComponentInChildren<Animator>(true)?.gameObject ?? go;
                if (!animTarget.GetComponent<Animator>()) animTarget.AddComponent<Animator>();
                colAnim = animTarget.GetComponent<FigureAnimator>() ?? animTarget.AddComponent<FigureAnimator>();
                colAnim.upperRoot = "mixamorig:Spine";
                var loadedClips = Resources.LoadAll<AnimationClip>("Mythic/ObsidianColossus/model");
                colAnim.clips = loadedClips;
                if (loadedClips != null && loadedClips.Length > 0)
                {
                    colFirstClipName = ClipShortName(loadedClips[0]);
                    colAnim.Init();
                }
            }
            else
            {
                // 纯程序化兜底占位（防止缺失资产时报错）
                var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.name = "ColossusFallback";
                var c = go.GetComponent<Collider>(); if (c) DestroyImmediate(c);
                go.transform.SetParent(colActorRoot, false);
                go.transform.localPosition = new Vector3(0f, 0.96f, 0f);
                go.transform.localScale = new Vector3(0.65f, 0.96f, 0.50f);
                colVisual = go.transform;
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = colCharMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                colRenderers.Add(r);
            }

            if (!hammerHeadAnchor)
            {
                hammerHeadAnchor = new GameObject("MegaHammerHeadAnchorFallback").transform;
                hammerHeadAnchor.SetParent(colActorRoot, false);
                hammerHeadAnchor.localPosition = new Vector3(0.32f, 1.35f, 0.25f);
            }
            hammerChargeOrb = CreateMeshNode("MegaHammerChargeOrb", sphereMesh, colHammerOrbMat, hammerHeadAnchor, Vector3.zero, Vector3.one * 0.20f);
            hammerDiscA = CreateMeshNode("MegaHammerDiscA", discMesh, colHammerDiscMat, hammerHeadAnchor, Vector3.zero, new Vector3(0.28f, 1f, 0.28f));
            hammerDiscB = CreateMeshNode("MegaHammerDiscB", discMesh, colHammerDiscMat, hammerHeadAnchor, Vector3.zero, new Vector3(0.20f, 1f, 0.20f));
            hammerChargeOrb.gameObject.SetActive(false);
            hammerDiscA.gameObject.SetActive(false);
            hammerDiscB.gameObject.SetActive(false);

            // 3. 16 段流动岩浆预兆弧
            var arcGo = new GameObject("MegaColossusTelegraphArc");
            arcGo.transform.SetParent(colRig, false);
            colTelegraphArc = arcGo.AddComponent<LineRenderer>();
            colTelegraphArc.useWorldSpace = false;
            colTelegraphArc.sharedMaterial = colTelegraphMat;
            colTelegraphArc.positionCount = 16;
            colTelegraphArc.startWidth = 0.022f;
            colTelegraphArc.endWidth = 0.042f;
            colTelegraphArc.startColor = Color.white;
            colTelegraphArc.endColor = Color.white;
            colTelegraphArc.shadowCastingMode = ShadowCastingMode.Off;
            colTelegraphArc.receiveShadows = false;
            colTelegraphArc.enabled = false;

            // 4. 沙盘砸击落点层：预警双法阵 + 焦黑裂坑 + 浓橙熔岩穹顶 + 0.88m 破界热浪环 + 28 碎石
            colWarnOuter = CreateMeshNode("ColWarnOuter", discMesh, colWarnOuterMat, colRig, Vector3.up * 0.004f, new Vector3(0.30f, 1f, 0.30f));
            colWarnInner = CreateMeshNode("ColWarnInner", discMesh, colWarnInnerMat, colRig, Vector3.up * 0.0055f, new Vector3(0.20f, 1f, 0.20f));

            colImpactAnchor = new GameObject("ColImpactAnchor").transform;
            colImpactAnchor.SetParent(colRig, false);
            colCrater = CreateMeshNode("ColGroundCrater", discMesh, colCraterMat, colImpactAnchor, Vector3.up * 0.0035f, new Vector3(0.46f, 1f, 0.46f));
            colImpactDome = CreateMeshNode("ColImpactDome", domeMesh, colDomeMat, colImpactAnchor, Vector3.up * 0.002f, Vector3.one * 0.05f);
            colWaveRing = CreateMeshNode("ColGroundWaveRing", sonicRingMesh, colWaveMat, colImpactAnchor, Vector3.up * 0.008f, Vector3.one * 0.05f);

            var colRockMat = MakeRockMaterial("M_ColossusDebrisRock");
            for (int i = 0; i < ColDebrisCount; i++)
            {
                var dm = new Material(colRockMat) { name = "M_ColDebris_" + i };
                ownedMaterials.Add(dm);
                colDebrisMats[i] = dm;
                colDebrisTransforms[i] = CreateMeshNode("ColDebris_" + i, rockMesh, dm, colImpactAnchor, Vector3.zero, Vector3.one * 0.03f);
                colDebrisTransforms[i].gameObject.SetActive(false);
            }

            // 5. 巨神动态炽红火光 PointLight
            colFireLight = CreatePointLight("ColossusFirePointLight", colRig, new Vector3(0f, 0.38f, -0.35f), new Color(1.0f, 0.34f, 0.06f, 1f), 3.0f);
        }

        void ApplyColossusProgress(float u, float dt)
        {
            float t = Time.unscaledTime;

            // 1. 背后竖立暗红深渊裂隙门（u=0~0.20 撕开，u=0.76~0.98 溶解闭合）
            float portalFade = u < 0.14f ? SmoothEdge(0f, 0.14f, u) : u > 0.76f ? Mathf.Clamp01(1f - SmoothEdge(0.76f, 0.96f, u)) : 1f;
            float portalScale = u < 0.20f ? Mathf.Lerp(0.25f, 1.0f, SmoothEdge(0f, 0.20f, u)) : 1f;
            float portalDissolve = u > 0.76f ? Mathf.Clamp01((u - 0.76f) / 0.20f) : 0f;

            if (colPortalRoot)
            {
                bool pVis = portalFade > 0.01f;
                colPortalRoot.gameObject.SetActive(pVis);
                if (pVis)
                {
                    colPortalSmoke.localScale = new Vector3(0.975f * portalScale, 1f, 0.975f * portalScale);
                    colPortalDark.localScale = new Vector3(0.85f * portalScale, 1f, 0.85f * portalScale);
                    colPortalOuter.localScale = new Vector3(0.825f * portalScale, 1f, 0.825f * portalScale);
                    colPortalDark.localRotation = Quaternion.Euler(0f, u * 140f, 0f);
                    colPortalOuter.localRotation = Quaternion.Euler(0f, -u * 180f, 0f);
                    colPortalDarkMat.SetFloat(DissolveId, portalDissolve);
                    colPortalOuterMat.SetFloat(DissolveId, portalDissolve);
                    colPortalSmokeMat.SetFloat(DissolveId, portalDissolve);
                    SetRendererColor(colPortalSmoke, new Color(1f, 1f, 1f, portalFade * 0.92f));
                    SetRendererColor(colPortalDark, new Color(1f, 1f, 1f, portalFade * 0.96f));
                    SetRendererColor(colPortalOuter, new Color(1f, 1f, 1f, portalFade * 0.94f));
                }
            }

            // 2. 四阶段黑曜巨神升降 + 骨骼动作 + 挥锤猛砸（收拢下肢不露悬脚、锤头稳落沙盘表面不穿桌底）
            colCurrentU = u;
            float actorY;
            float forwardPitch = 0f;
            float forwardZ = -1.04f;
            bool chargeOn = false;
            Color emis = new Color(0.18f, 0.05f, 0.01f, 1f);
            AnimationClip mixSlamClip = colAnim && colAnim.Ready ? colAnim.Get("Mixamo_ColossusSlam") : null;

            if (u < 0.20f)
            {
                // 阶段 1：破墙升起
                float p = SmoothEdge(0f, 0.20f, u);
                actorY = Mathf.Lerp(-1.48f, -0.78f, p);
                PlayColossusClip(1.05f, true, "Mixamo_ColossusRoar", "Cheer", "Tripo_victory_celebration", "Ready2H", "Stand");
                emis = new Color(0.24f, 0.06f, 0.01f, 1f);
            }
            else if (u < 0.48f)
            {
                // 阶段 2：高举巨锤蓄力（Chop2H / Mixamo_ColossusSlam 停举蓄力帧 + 微颤）
                actorY = -0.78f;
                float cU = (u - 0.20f) / 0.28f;
                if (mixSlamClip)
                {
                    float peakT = mixSlamClip.length * 0.45f;
                    float holdT = cU < 0.45f
                        ? Mathf.Lerp(0.04f, peakT, SmoothEdge(0f, 0.45f, cU))
                        : peakT + Mathf.Sin(t * 22f) * 0.020f;
                    PlayColossusTime("Mixamo_ColossusSlam", holdT, 0.14f);
                }
                else
                {
                    float holdT = cU < 0.45f
                        ? Mathf.Lerp(0.05f, 0.52f, SmoothEdge(0f, 0.45f, cU))
                        : 0.52f + Mathf.Sin(t * 22f) * 0.020f;
                    PlayColossusTime("Chop2H", holdT, 0.14f);
                }
                chargeOn = true;
                float pulse = 0.65f + 0.35f * Mathf.Sin(t * 14f);
                emis = new Color(0.42f * pulse, 0.10f * pulse, 0.02f, 1f);

                if (!colChargePeakLogged && u >= 0.38f)
                {
                    colChargePeakLogged = true;
                    Debug.Log("[WT-MEGA-COLOSSUS] ChargePeak");
                }
            }
            else if (u < 0.58f)
            {
                // 阶段 3：雷霆重砸（适度前倾 4° + Chop2H 截停在 0.76 确保锤头落在桌面之上不穿底）
                actorY = -0.78f;
                float sU = (u - 0.48f) / 0.10f;
                float slamEase = sU * (2f - sU);
                if (mixSlamClip)
                    PlayColossusTime("Mixamo_ColossusSlam", Mathf.Lerp(mixSlamClip.length * 0.45f, mixSlamClip.length * 0.78f, slamEase), 0.05f);
                else
                    PlayColossusTime("Chop2H", Mathf.Lerp(0.52f, 0.76f, slamEase), 0.05f);
                forwardPitch = sU < 0.72f ? 4f * slamEase : Mathf.Lerp(4f, 2f, (sU - 0.72f) / 0.28f);
                forwardZ = -1.04f + 0.05f * Mathf.Sin(sU * Mathf.PI);
                emis = new Color(0.68f, 0.16f, 0.02f, 1f);

                if (!colImpactFired && u >= ColImpactU)
                {
                    colImpactFired = true;
                    Debug.Log("[WT-MEGA-COLOSSUS] Impact!");
                    if (shakeHost && boardRoot)
                        shakeHost.PulseBoardShake(boardRoot, 0.65f, 0.0062f);

                    if (!hitFx) hitFx = FindAnyObjectByType<HitFx>();
                    if (hitFx && colImpactAnchor)
                    {
                        Vector3 gPos = colImpactAnchor.position;
                        hitFx.BurstLavaImpact(gPos, currentBoardScale * 1.45f);
                        hitFx.DustBurst(gPos, new Color(0.20f, 0.12f, 0.09f, 0.88f), 26, 0.048f, 0.30f, 0.078f, 0.092f, 1.35f, currentBoardScale * 1.30f);
                        hitFx.EmberBurst(gPos + Vector3.up * (0.04f * currentBoardScale), new Color(1.0f, 0.40f, 0.08f, 1f), 36, 0.18f, 0.38f, 0.0095f, 1.85f, currentBoardScale * 1.30f);
                    }
                }
            }
            else
            {
                // 阶段 4：压锤威慑停顿约 1s 后从 u=0.74 沉回深渊
                float sinkU = u > 0.74f ? SmoothEdge(0.74f, 0.98f, u) : 0f;
                actorY = Mathf.Lerp(-0.78f, -1.52f, sinkU);
                forwardPitch = Mathf.Lerp(2f, 0f, SmoothEdge(0.58f, 0.78f, u));
                if (mixSlamClip)
                    PlayColossusTime("Mixamo_ColossusSlam", mixSlamClip.length * 0.78f, 0.10f);
                else
                    PlayColossusTime("Chop2H", 0.76f, 0.10f);
                emis = new Color(Mathf.Lerp(0.45f, 0.12f, sinkU), Mathf.Lerp(0.11f, 0.03f, sinkU), 0.01f, 1f);
            }

            if (colActorRoot)
            {
                colActorRoot.gameObject.SetActive(u < 0.99f);
                colActorRoot.localPosition = new Vector3(0f, actorY, forwardZ);
                colActorRoot.localRotation = Quaternion.Euler(forwardPitch, 0f, 0f);
            }

            if (colAnim)
            {
                float stepDt = Mathf.Max(dt, (u - colLastAnimTickU) * ColDuration);
                colLastAnimTickU = u;
                colAnim.Tick(Mathf.Clamp(stepDt, 0.001f, 0.1f));
            }

            if (colRenderers.Count > 0)
            {
                mpb.Clear();
                mpb.SetColor(EmissionColorId, emis);
                foreach (var mr in colRenderers) if (mr) mr.SetPropertyBlock(mpb);
            }

            // 锤头蓄力球 & 双符文盘 + 16 段流动岩浆预兆弧 + 警告双法阵
            if (hammerChargeOrb && hammerDiscA && hammerDiscB)
            {
                hammerChargeOrb.gameObject.SetActive(chargeOn);
                hammerDiscA.gameObject.SetActive(chargeOn);
                hammerDiscB.gameObject.SetActive(chargeOn);
                if (chargeOn)
                {
                    float sOrb = 0.18f + 0.04f * Mathf.Sin(t * 22f);
                    hammerChargeOrb.localScale = Vector3.one * sOrb;
                    hammerDiscA.localRotation = Quaternion.Euler(t * 210f, t * 130f, 0f);
                    hammerDiscB.localRotation = Quaternion.Euler(-t * 170f, t * 240f, 0f);
                }
            }
            if (colTelegraphArc)
            {
                colTelegraphArc.enabled = chargeOn;
                if (chargeOn && hammerHeadAnchor)
                {
                    Vector3 p0 = colRig.InverseTransformPoint(hammerHeadAnchor.position);
                    Vector3 p1 = colTargetMeters + Vector3.up * 0.02f;
                    Vector3 mid = (p0 + p1) * 0.5f + Vector3.up * 0.38f;
                    int cnt = colTelegraphArc.positionCount;
                    for (int i = 0; i < cnt; i++)
                    {
                        float f = i / (float)(cnt - 1);
                        Vector3 bez = (1f - f) * (1f - f) * p0 + 2f * (1f - f) * f * mid + f * f * p1;
                        colTelegraphArc.SetPosition(i, bez);
                    }
                }
            }
            bool showWarn = u >= 0.16f && u <= ColImpactU + 0.04f;
            if (colWarnOuter && colWarnInner)
            {
                colWarnOuter.gameObject.SetActive(showWarn);
                colWarnInner.gameObject.SetActive(showWarn);
                if (showWarn)
                {
                    float wT = Mathf.Clamp01((u - 0.16f) / (ColImpactU - 0.16f));
                    float wFade = u > ColImpactU ? Mathf.Clamp01(1f - (u - ColImpactU) / 0.04f) : SmoothEdge(0.16f, 0.24f, u);
                    float rOut = Mathf.Lerp(0.36f, 0.18f, wT);
                    float rIn = Mathf.Lerp(0.24f, 0.11f, wT);
                    colWarnOuter.localScale = new Vector3(rOut, 1f, rOut);
                    colWarnInner.localScale = new Vector3(rIn, 1f, rIn);
                    colWarnOuter.localRotation = Quaternion.Euler(0f, u * 220f, 0f);
                    colWarnInner.localRotation = Quaternion.Euler(0f, -u * 320f, 0f);
                    SetRendererColor(colWarnOuter, new Color(1f, 1f, 1f, wFade * 0.92f));
                    SetRendererColor(colWarnInner, new Color(1f, 1f, 1f, wFade * 0.92f));
                }
            }

            // 3. 动态火光 PointLight（蓄力攀升至 6.5，撞击爆发 9.5）
            if (colFireLight)
            {
                float lint;
                Vector3 lpos;
                if (u < 0.20f)
                {
                    lint = Mathf.Lerp(1.0f, 3.2f, u / 0.20f);
                    lpos = new Vector3(0f, 0.42f, -0.50f);
                }
                else if (u < ColImpactU)
                {
                    float ct = (u - 0.20f) / (ColImpactU - 0.20f);
                    lint = Mathf.Lerp(3.2f, 6.5f, ct);
                    lpos = Vector3.Lerp(new Vector3(0f, 0.46f, -0.45f), colTargetMeters + Vector3.up * 0.28f, ct);
                }
                else
                {
                    float pt = (u - ColImpactU) / (1f - ColImpactU);
                    lint = pt < 0.15f
                        ? Mathf.Lerp(6.5f, 9.5f, pt / 0.15f)
                        : 9.5f * Mathf.Pow(1f - Mathf.Clamp01((pt - 0.15f) / 0.85f), 1.85f);
                    lpos = colTargetMeters + Vector3.up * Mathf.Lerp(0.22f, 0.10f, pt);
                }
                colFireLight.enabled = lint > 0.05f;
                colFireLight.transform.localPosition = lpos;
                colFireLight.range = 3.0f * currentBoardScale;
                colFireLight.intensity = lint;
            }

            // 4. 沙盘砸地爆裂：0.46m 焦黑裂坑 + 0.56m 熔岩穹顶 + 0.88m 冲出桌沿热浪环 + 28 碎石
            if (colCrater)
            {
                float cU = Mathf.Clamp01((u - ColImpactU) / (1f - ColImpactU));
                bool cVis = cU > 0.001f && cU < 0.99f;
                colCrater.gameObject.SetActive(cVis);
                if (cVis)
                {
                    float pop = cU < 0.06f ? Mathf.Lerp(0.45f, 1f, cU / 0.06f) : 1f;
                    float fade = cU > 0.65f ? Mathf.Clamp01(1f - (cU - 0.65f) / 0.35f) : 1f;
                    colCrater.localScale = new Vector3(0.46f * pop, 1f, 0.46f * pop);
                    SetRendererColor(colCrater, new Color(1f, 1f, 1f, 0.95f * fade));
                }
            }
            if (colImpactDome)
            {
                float dU = Mathf.Clamp01((u - ColImpactU) / 0.24f);
                bool dVis = dU > 0.001f && dU < 0.99f;
                colImpactDome.gameObject.SetActive(dVis);
                if (dVis)
                {
                    float ease = 1f - (1f - dU) * (1f - dU);
                    float rad = Mathf.Lerp(0.06f, 0.56f, ease);
                    colImpactDome.localScale = new Vector3(rad, rad * 0.58f, rad);
                    colImpactDome.localRotation = Quaternion.Euler(0f, dU * 110f, 0f);
                    colDomeMat.SetFloat(DissolveId, Mathf.Pow(dU, 1.35f));
                    SetRendererColor(colImpactDome, new Color(1f, 1f, 1f, (1f - dU) * 0.94f));
                }
            }
            if (colWaveRing)
            {
                float wU = Mathf.Clamp01((u - ColImpactU) / 0.22f);
                bool wVis = wU > 0.001f && wU < 0.99f;
                colWaveRing.gameObject.SetActive(wVis);
                if (wVis)
                {
                    float ease = 1f - (1f - wU) * (1f - wU);
                    float rad = Mathf.Lerp(0.06f, 0.88f, ease);
                    colWaveRing.localScale = new Vector3(rad, 0.026f, rad);
                    colWaveRing.localRotation = Quaternion.Euler(0f, wU * 160f, 0f);
                    colWaveMat.SetFloat(DissolveId, Mathf.Clamp01(wU * 1.15f - 0.08f));
                    SetRendererColor(colWaveRing, new Color(1f, 1f, 1f, (1f - wU) * 0.95f));
                }
            }

            float postSec = (u - ColImpactU) * ColDuration;
            UpdateDebrisArray(u >= ColImpactU, postSec, 1.75f, Vector3.zero,
                colDebrisTransforms, colDebrisVels, colDebrisAxes, colDebrisScales);
        }

        string ResolveColossusClip(params string[] candidates)
        {
            if (!colAnim || !colAnim.Ready) return null;
            foreach (var c in candidates)
                if (!string.IsNullOrEmpty(c) && colAnim.Get(c) != null) return c;
            return colFirstClipName;
        }

        void PlayColossusClip(float speed, bool once, params string[] candidates)
        {
            string chosen = ResolveColossusClip(candidates);
            if (string.IsNullOrEmpty(chosen)) return;
            colAnim.Upper.Play(chosen, speed: speed, once: once, fade: 0.18f);
            if (colAnim.Lower != colAnim.Upper)
                colAnim.Lower.Play(chosen, speed: speed, once: once, fade: 0.18f);
        }

        void PlayColossusTime(string clipName, float clipTime, float fade = 0.12f)
        {
            string chosen = ResolveColossusClip(clipName, "Chop2H", "Swing2H_R", "Ready2H");
            if (string.IsNullOrEmpty(chosen)) return;
            colAnim.Upper.Play(chosen, time: clipTime, fade: fade);
            if (colAnim.Lower != colAnim.Upper)
                colAnim.Lower.Play(chosen, time: clipTime, fade: fade);
        }

        // ════════════════════════════════════════════════════════════════════════
        //  共享构建工具（防过曝 MagicVfx、程序化岩球与熔岩裂纹纹理）
        // ════════════════════════════════════════════════════════════════════════
        void PrepareShared()
        {
            if (mpb != null) return;
            mpb = new MaterialPropertyBlock();

            CreateLavaRockTextures(512, out rockAlbedoTex, out rockEmisTex);
            darkRiftTex = CreateDarkRiftTex(256);
            riftSealTex = CreateRiftSealTex(512);
            craterTex = CreateCraterTex(256);
            flowTex = CreateBeamFlowTex(256);
            noiseTex = CreateSeamlessNoiseTex(256);

            rockMesh = BuildCraggyRockSphereMesh(3, 0.18f);
            sphereMesh = BuildCraggyRockSphereMesh(2, 0.0f);
            discMesh = BuildDiscMesh(44);
            domeMesh = BuildHemisphereDomeMesh(28, 12);
            sonicRingMesh = BuildSonicRingMesh(36, 0.44f, 1.0f, 0.16f);
        }

        Material MakeMagicMat(string mName, Texture2D mainTex, Vector4 scroll, float distort, float fresnel, float invFresnel,
            Vector4 vFade, float radialFade, float corePower, float intensity, float edgeGlow,
            Color outerCol, Color coreCol, Color edgeCol, bool alphaBlend, int queue)
        {
            var sh = Shader.Find("WarTable/MagicVfx") ?? Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (sh && sh.name != "WarTable/MagicVfx")
                Debug.LogWarning($"[WT-MEGA] MagicVfx fallback to {sh.name} ({mName})");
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
            if (m.HasProperty(OuterColorId)) m.SetColor(OuterColorId, outerCol);
            if (m.HasProperty(CoreColorId)) m.SetColor(CoreColorId, coreCol);
            if (m.HasProperty(EdgeColorId)) m.SetColor(EdgeColorId, edgeCol);
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, Color.white);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)(alphaBlend ? BlendMode.OneMinusSrcAlpha : BlendMode.One));
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            ownedMaterials.Add(m);
            return m;
        }

        Material MakeRockMaterial(string mName)
        {
            var shMini = Shader.Find("WarTable/StylizedMini") ?? Shader.Find("Universal Render Pipeline/Lit");
            var m = new Material(shMini) { name = mName, enableInstancing = true };
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", rockAlbedoTex);
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, Color.white);
            if (m.HasProperty("_ShadowColor")) m.SetColor("_ShadowColor", new Color(0.12f, 0.05f, 0.05f, 1f));
            if (m.HasProperty("_RimColor")) m.SetColor("_RimColor", new Color(1.0f, 0.42f, 0.08f, 1f));
            if (m.HasProperty("_RimStrength")) m.SetFloat("_RimStrength", 1.35f);
            if (m.HasProperty("_Ambient")) m.SetFloat("_Ambient", 0.35f);
            if (m.HasProperty("_Gloss")) m.SetFloat("_Gloss", 0.18f);
            if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", rockEmisTex);
            if (m.HasProperty(EmissionColorId)) m.SetColor(EmissionColorId, new Color(2.2f, 0.72f, 0.14f, 1f));
            ownedMaterials.Add(m);
            return m;
        }

        Material LoadStylizedMat(Shader shMini, string matName, string texPath, Color shadowCol, Color rimCol, float rimStr, float gloss, float amb, float modelH)
        {
            var m = new Material(shMini) { name = matName, enableInstancing = true };
            var tex = Resources.Load<Texture2D>(texPath);
            if (tex && m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, Color.white);
            if (m.HasProperty("_ShadowColor")) m.SetColor("_ShadowColor", shadowCol);
            if (m.HasProperty("_RimColor")) m.SetColor("_RimColor", rimCol);
            if (m.HasProperty("_RimStrength")) m.SetFloat("_RimStrength", rimStr);
            if (m.HasProperty("_Gloss")) m.SetFloat("_Gloss", gloss);
            if (m.HasProperty("_Ambient")) m.SetFloat("_Ambient", amb);
            if (m.HasProperty("_ModelHeight")) m.SetFloat("_ModelHeight", modelH);
            if (m.HasProperty(EmissionColorId)) m.SetColor(EmissionColorId, new Color(0.16f, 0.04f, 0.01f, 1f));
            ownedMaterials.Add(m);
            return m;
        }

        void UpdateDebrisArray(bool activePhase, float postSec, float lifeSec, Vector3 originOffset,
            Transform[] transforms, Vector3[] vels, Vector3[] axes, float[] scales)
        {
            const float Gravity = 1.48f;
            for (int i = 0; i < transforms.Length; i++)
            {
                var t = transforms[i];
                if (!t) continue;
                if (!activePhase || postSec < 0f || postSec >= lifeSec)
                {
                    t.gameObject.SetActive(false);
                    continue;
                }
                float f = postSec / lifeSec;
                float fadeScale = scales[i] * Mathf.Clamp01(1f - f * f);
                if (fadeScale < 0.002f) { t.gameObject.SetActive(false); continue; }

                Vector3 pos = originOffset + vels[i] * postSec + new Vector3(0f, -0.5f * Gravity * postSec * postSec + 0.035f, 0f);
                t.gameObject.SetActive(true);
                t.localPosition = pos;
                t.localScale = Vector3.one * fadeScale;
                t.localRotation = Quaternion.AngleAxis(postSec * 520f, axes[i]);

                float heat = Mathf.Lerp(2.2f, 0.14f, SmoothEdge(0.10f, 0.85f, f));
                mpb.Clear();
                mpb.SetColor(EmissionColorId, new Color(1.0f * heat, 0.34f * heat, 0.05f * heat, 1f));
                var dmr = t.GetComponent<MeshRenderer>();
                if (dmr) dmr.SetPropertyBlock(mpb);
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

        static Transform CreateMeshNode(string n, Mesh mesh, Material mat, Transform parent, Vector3 pos, Vector3 scale)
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

        static Light CreatePointLight(string n, Transform parent, Vector3 localPos, Color col, float range)
        {
            var go = new GameObject(n);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.shadows = LightShadows.None;
            l.color = col;
            l.range = range;
            l.intensity = 0f;
            l.enabled = false;
            return l;
        }

        static void StripCollidersAndShadows(GameObject go, Material mat, List<Renderer> collect)
        {
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = true;
                collect?.Add(r);
            }
        }

        static string ClipShortName(AnimationClip c)
        {
            if (!c) return "";
            int bar = c.name.LastIndexOf('|');
            return bar >= 0 ? c.name.Substring(bar + 1) : c.name;
        }

        static Transform FindDeep(Transform t, string exactOrSuffix)
        {
            if (t.name == exactOrSuffix || t.name.EndsWith(":" + exactOrSuffix)) return t;
            foreach (Transform c in t)
            {
                var hit = FindDeep(c, exactOrSuffix);
                if (hit) return hit;
            }
            return null;
        }

        static float SmoothEdge(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / (e1 - e0));
            return t * t * (3f - 2f * t);
        }

        // ── 程序化网格与纹理生成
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
                    verts[i] = n * (1f + cragAmp * (0.58f * f1 + 0.28f * f2 + 0.14f * f3));
                }
                else
                {
                    verts[i] = n;
                }
                cols[i] = Color.white;
            }

            var mesh = new Mesh { name = cragAmp > 0f ? "MegaCraggyRockMesh" : "MegaSphereMesh" };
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
            var m = new Mesh { name = "MegaDiscMesh" };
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

        static Mesh BuildSonicRingMesh(int segs, float innerR, float outerR, float domeLift)
        {
            var m = new Mesh { name = "MegaSonicRingMesh" };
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
                float uu = (float)i / segs;
                u[i] = new Vector2(uu, 0f);
                u[cols + i] = new Vector2(uu, 0.5f);
                u[cols * 2 + i] = new Vector2(uu, 1f);
                c[i] = new Color(1f, 1f, 1f, 0f);
                c[cols + i] = Color.white;
                c[cols * 2 + i] = new Color(1f, 1f, 1f, 0f);
            }
            int ti = 0;
            for (int i = 0; i < segs; i++)
            {
                int i0 = i, i1 = i + 1, m0 = cols + i, m1 = cols + i + 1, o0 = cols * 2 + i, o1 = cols * 2 + i + 1;
                t[ti++] = i0; t[ti++] = m0; t[ti++] = i1;
                t[ti++] = i1; t[ti++] = m0; t[ti++] = m1;
                t[ti++] = m0; t[ti++] = o0; t[ti++] = m1;
                t[ti++] = m1; t[ti++] = o0; t[ti++] = o1;
            }
            m.vertices = v; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static Mesh BuildHemisphereDomeMesh(int segs, int rings)
        {
            var m = new Mesh { name = "MegaImpactDomeMesh" };
            int cols = segs + 1;
            var v = new Vector3[cols * (rings + 1)];
            var u = new Vector2[cols * (rings + 1)];
            var c = new Color[cols * (rings + 1)];
            var t = new int[segs * rings * 6];
            for (int r = 0; r <= rings; r++)
            {
                float fy = r / (float)rings;
                float phi = fy * Mathf.PI * 0.5f;
                float rad = Mathf.Cos(phi);
                float y = Mathf.Sin(phi);
                for (int i = 0; i <= segs; i++)
                {
                    float a = i * (Mathf.PI * 2f / segs);
                    int idx = r * cols + i;
                    v[idx] = new Vector3(Mathf.Cos(a) * rad, y, Mathf.Sin(a) * rad);
                    u[idx] = new Vector2((float)i / segs, fy);
                    c[idx] = new Color(1f, 1f, 1f, fy < 0.08f ? fy / 0.08f : 1f);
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

        static void CreateLavaRockTextures(int s, out Texture2D albedo, out Texture2D emis)
        {
            albedo = new Texture2D(s, s, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "MegaRockAlbedo" };
            emis = new Texture2D(s, s, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "MegaRockEmis" };
            var pxA = new Color[s * s];
            var pxE = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float v = y / (float)s * Mathf.PI * 2f;
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)s * Mathf.PI * 2f;
                    float c1 = Mathf.Abs(Mathf.Sin(u * 4f + Mathf.Sin(v * 3f) * 1.1f) + Mathf.Cos(v * 4f - Mathf.Cos(u * 2f) * 0.9f)) * 0.5f;
                    float c2 = Mathf.Abs(Mathf.Sin(u * 7f - v * 5f + 0.8f)) * 0.7f + Mathf.Abs(Mathf.Cos(u * 5f + v * 8f)) * 0.3f;
                    float crack = Mathf.Clamp01(Mathf.Exp(-c1 * c1 * 18f) * 0.85f + Mathf.Exp(-c2 * c2 * 24f) * 0.65f);
                    float grain = 0.5f + 0.3f * Mathf.Sin(u * 13f + v * 9f) + 0.2f * Mathf.Cos(u * 19f - v * 17f);
                    float lum = Mathf.Lerp(0.11f, 0.28f, grain) * (1f - 0.55f * crack);
                    pxA[y * s + x] = Color.Lerp(new Color(lum * 1.18f, lum * 0.88f, lum * 0.78f, 1f), new Color(0.88f, 0.28f, 0.05f, 1f), crack * 0.72f);
                    float eVal = Mathf.Pow(crack, 1.35f);
                    pxE[y * s + x] = new Color(eVal, eVal * 0.72f, eVal * 0.35f, 1f);
                }
            }
            albedo.SetPixels(pxA); albedo.Apply(true, true);
            emis.SetPixels(pxE); emis.Apply(true, true);
        }

        static Texture2D CreateDarkRiftTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MegaDarkRift" };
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

        static Texture2D CreateRiftSealTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MegaRiftSeal" };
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

        static Texture2D CreateCraterTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MegaCrater" };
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
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "MegaFlow" };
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
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "MegaNoise" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float v = y / (float)s * Mathf.PI * 2f;
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)s * Mathf.PI * 2f;
                    float c = Mathf.Clamp01(0.5f
                        + 0.24f * Mathf.Sin(u * 2f + Mathf.Cos(v * 2f))
                        + 0.16f * Mathf.Cos(v * 3f - Mathf.Sin(u * 3f))
                        + 0.10f * Mathf.Sin(u * 5f + v * 5f));
                    px[y * s + x] = new Color(c, c, c, c);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }
    }
}
