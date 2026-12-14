using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.Game
{
    /// <summary>
    /// 纯正欧美奇幻 MR 三大巨物奇观演出系统（高精 Tripo FBX 骨骼动画 + WarTable/MagicVfx 多层体积特效）：
    ///   1. 巨神 Boss（ObsidianColossus）：Mixamo 23 骨完整挥锤/蓄力/受剑僵直状态机 + 流动岩浆预警弧 + 焦黑裂地底盘 + 反向菲涅尔熔岩气浪穹顶；
    ///   2. 占旗召唤巨龙（SkyDragon）：16 骨飞龙振翅俯冲掠阵 + Alpha 暗烟包裹底层锥 + 双层流动扭曲龙息锥；
    ///   3. 星门造兵星穹裂隙流星空降：0.22m 半空 3 层深渊暗核/星云旋臂/精细符文环 + 3 条螺旋弧线流光彗尾流星 + 地面暗印/半球气浪罩/精雕圣印。
    /// </summary>
    public class MrMythicSpectacle : MonoBehaviour
    {
        public WarGame game;
        public int ColossusClipCount { get; private set; }
        public int DragonClipCount { get; private set; }

        Transform boardRoot;
        bool built;

        Material matColossus, matHammer, matDragonBlue, matDragonRed, matGold;
        Material matSoftAdd, matFlareAdd, matLavaBeam, matConeBeam, matDragonSmoke, matTelegraphFlow, matImpactSeal;
        Material matColDark, matColDome, matStaggerA, matStaggerB;
        readonly List<Material> ownedMaterials = new();

        Texture2D softGlowTex, flowBeamTex, noiseTex, starVortexTex, sealImpactTex, portalRingTex, darkRiftTex, flareTex;
        Mesh beamConeMesh, beamCylinderMesh, domeMesh, meteorStreakMesh, discMesh, crossFlareMesh;
        MaterialPropertyBlock mpb;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int OuterColorId = Shader.PropertyToID("_OuterColor");
        static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
        static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
        static readonly int DissolveId = Shader.PropertyToID("_Dissolve");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        static readonly int FlashId = Shader.PropertyToID("_Flash");

        // ── 1. 黑曜熔岩巨神
        Transform colossusRoot, colVisual, hammerHeadAnchor, hammerChargeOrb, hammerChargeDisc, chestWeakCore;
        Transform colImpactRoot, colImpactDark, colImpactDome, colImpactPlume, colImpactDisc1, colImpactDisc2;
        Transform colStaggerSeal, colStaggerDiscA, colStaggerDiscB;
        FigureAnimator colAnim;
        string colFirstClipName = "";
        readonly List<Renderer> colRenderers = new();
        LineRenderer colTelegraphArc;
        float colAwakenProgress;
        float colChannelElapsed;
        float colStrikeTimer = -1f;
        float colImpactAge = -1f;
        bool colImpactFired;
        float colStaggerLeft;
        float colInterruptAge;
        bool colAwakenedShown;
        bool colChanneling;
        Vector3 colTargetLocal;

        // ── 2. 圣蓝 / 赤炎奇幻巨龙
        Transform dragonRoot, dragonVisual, dragonMuzzleBone, dragonBreathRoot, breathSmokeCone, breathConeOuter, breathConeInner, breathGroundDisc;
        FigureAnimator dragonAnim;
        string dragonFirstClipName = "";
        readonly List<Renderer> dragonRenderers = new();
        bool dragonPlaying;
        float dragonElapsed, dragonScorchTimer;
        const float DragonDuration = 3.4f;
        Vector3 dragonEntryLocal, dragonSweepStartLocal, dragonSweepEndLocal, dragonExitLocal;
        bool dragonTeamBlue;

        // ── 3. 星门造兵：半空星穹裂隙与螺旋流光空降
        class PortalSlot
        {
            public Transform Root, PortalDarkCore, CoreVortex, PortalRuneRing;
            public readonly Transform[] Meteors = new Transform[3];
            public readonly Transform[] MeteorStreaks = new Transform[3];
            public Transform ImpactDarkMark, ImpactDome, ImpactDisc;
            public Material DarkCoreMat, VortexMat, RuneRingMat, ImpactDarkMat, ImpactDomeMat, ImpactDiscMat;
            public readonly Material[] StreakMats = new Material[3];
            public readonly Vector3[] LandOffsets = new Vector3[3];
            public bool Active, Dropped;
            public float Elapsed;
            public Color ColA, ColB, DarkCol;
        }
        readonly List<PortalSlot> portalPool = new();
        const float PortalDuration = 1.55f;
        const float PortalHeightY = 0.22f;

        /// <summary>绑定当前沙盘根节点并按需延迟构建三大奇观（全部关闭实时阴影）。</summary>
        public void EnsureBuilt(Transform board)
        {
            if (!board) return;
            if (boardRoot != board)
            {
                boardRoot = board;
                if (colossusRoot) colossusRoot.SetParent(board, false);
                if (colImpactRoot) colImpactRoot.SetParent(board, false);
                if (dragonRoot) dragonRoot.SetParent(board, false);
                if (dragonBreathRoot) dragonBreathRoot.SetParent(board, false);
                foreach (var p in portalPool) if (p.Root) p.Root.SetParent(board, false);
            }
            if (built) return;
            built = true;
            mpb = new MaterialPropertyBlock();
            BuildSharedMaterials();
            BuildColossus();
            BuildDragon();
            for (int i = 0; i < 3; i++) portalPool.Add(BuildPortalSlot(i));
            HideAll();
        }

        public void HideAll()
        {
            colAwakenedShown = false;
            colAwakenProgress = 0f;
            colChanneling = false;
            colChannelElapsed = 0f;
            colStrikeTimer = -1f;
            colImpactAge = -1f;
            colImpactFired = false;
            colStaggerLeft = 0f;
            if (colossusRoot) { colossusRoot.gameObject.SetActive(false); colossusRoot.localScale = Vector3.one; }
            if (colImpactRoot) colImpactRoot.gameObject.SetActive(false);

            dragonPlaying = false;
            dragonElapsed = 0f;
            if (dragonRoot) dragonRoot.gameObject.SetActive(false);
            if (dragonBreathRoot) dragonBreathRoot.gameObject.SetActive(false);

            foreach (var p in portalPool)
            {
                p.Active = false;
                p.Dropped = false;
                if (p.Root) p.Root.gameObject.SetActive(false);
            }
        }

        public void TriggerColossusAwaken(Transform board, double simX, double simZ)
        {
            EnsureBuilt(board);
            if (!colossusRoot) return;
            colAwakenedShown = true;
            colAwakenProgress = 0.01f;
            colossusRoot.gameObject.SetActive(true);
            colossusRoot.localPosition = new Vector3(-(float)simX * BoardMap.Yard, 0.01f, (float)simZ * BoardMap.Yard);
            Vector3 lookDir = Vector3.zero - colossusRoot.localPosition;
            lookDir.y = 0f;
            colossusRoot.localRotation = lookDir.sqrMagnitude > 0.001f ? Quaternion.LookRotation(lookDir.normalized, Vector3.up) : Quaternion.identity;
            PlayColossus(1.05f, true, "Cheer", "Tripo_victory_celebration", "Ready2H", "Stand");
            if (game && game.hitFx && boardRoot)
            {
                float ty = SampleTerrainLocalY(simX, simZ);
                Vector3 baseW = boardRoot.TransformPoint(new Vector3(-(float)simX * BoardMap.Yard, ty, (float)simZ * BoardMap.Yard));
                game.hitFx.BurstPortalDrop(baseW, new Color(1.0f, 0.44f, 0.12f, 1f), BoardScale());
            }
        }

        public bool FollowCampaignBoss(Transform board, Transform figure, Sim.Agent boss)
        {
            if (!colVisual || !colossusRoot) return false;
            if (!colAwakenedShown) TriggerColossusAwaken(board, boss.X, boss.Z);
            colossusRoot.localPosition = figure.localPosition;
            colossusRoot.localRotation = figure.localRotation;
            colossusRoot.localScale = Vector3.one * 0.20f;
            if (colChanneling) colTargetLocal = figure.localPosition;
            return true;
        }

        public void TriggerColossusTelegraph(Transform board, double simX, double simZ)
        {
            EnsureBuilt(board);
            if (!colossusRoot) return;
            if (!colAwakenedShown) TriggerColossusAwaken(board, -66.0, -72.0);
            colChanneling = true;
            colChannelElapsed = 0f;
            float ty = SampleTerrainLocalY(simX, simZ);
            colTargetLocal = new Vector3(-(float)simX * BoardMap.Yard, ty + 0.01f, (float)simZ * BoardMap.Yard);
        }

        public void TriggerColossusStrike(Transform board)
        {
            EnsureBuilt(board);
            colChanneling = false;
            colStrikeTimer = 0.95f;
            colImpactFired = false;
        }

        public void TriggerColossusInterrupt(Transform board)
        {
            EnsureBuilt(board);
            colChanneling = false;
            colStrikeTimer = -1f;
            colStaggerLeft = 4.5f;
            colInterruptAge = 0f;
        }

        public void TriggerDragonStrike(Transform board, int team, double sweepX, double startZ, double endZ)
        {
            EnsureBuilt(board);
            if (!dragonRoot) return;
            dragonTeamBlue = team == 0;
            float lx = Mathf.Clamp(-(float)sweepX * BoardMap.Yard, -0.58f, 0.58f);
            float lz0 = Mathf.Clamp((float)startZ * BoardMap.Yard, -0.62f, 0.34f);
            float lz1 = Mathf.Clamp((float)endZ * BoardMap.Yard, -0.62f, 0.34f);
            if (Mathf.Abs(lz1 - lz0) < 0.18f)
            {
                float dir = dragonTeamBlue ? -1f : 1f;
                lz0 = Mathf.Clamp(-dir * 0.28f, -0.62f, 0.34f);
                lz1 = Mathf.Clamp(dir * 0.28f, -0.62f, 0.34f);
            }
            float ty0 = SampleTerrainLocalY(sweepX, lz0 / BoardMap.Yard);
            float ty1 = SampleTerrainLocalY(sweepX, lz1 / BoardMap.Yard);

            float sweepH = 0.31f;
            dragonSweepStartLocal = new Vector3(lx, ty0 + sweepH, lz0);
            dragonSweepEndLocal = new Vector3(lx, ty1 + sweepH, lz1);
            float sideSign = lx >= 0f ? -1f : 1f;
            dragonEntryLocal = new Vector3(lx + sideSign * 0.18f, 0.72f, Mathf.Clamp(lz0 - Mathf.Sign(lz1 - lz0) * 0.16f, -0.76f, 0.25f));
            dragonExitLocal = new Vector3(lx - sideSign * 0.24f, 0.78f, Mathf.Clamp(lz1 + Mathf.Sign(lz1 - lz0) * 0.10f, -0.76f, 0.36f));

            var dMat = dragonTeamBlue ? matDragonBlue : matDragonRed;
            foreach (var mr in dragonRenderers)
                if (mr) mr.sharedMaterial = dMat;

            if (matConeBeam)
            {
                Color cOuter = dragonTeamBlue ? new Color(0.22f, 0.80f, 1.0f, 1f) : new Color(1.0f, 0.38f, 0.08f, 1f);
                Color cCore = dragonTeamBlue ? new Color(0.90f, 0.99f, 1.0f, 1f) : new Color(1.0f, 0.92f, 0.42f, 1f);
                if (matConeBeam.HasProperty(OuterColorId)) matConeBeam.SetColor(OuterColorId, cOuter);
                if (matConeBeam.HasProperty(CoreColorId)) matConeBeam.SetColor(CoreColorId, cCore);
            }
            if (matDragonSmoke)
            {
                Color sOuter = dragonTeamBlue ? new Color(0.14f, 0.20f, 0.28f, 1f) : new Color(0.08f, 0.07f, 0.07f, 1f);
                Color sCore = dragonTeamBlue ? new Color(0.28f, 0.46f, 0.62f, 1f) : new Color(0.28f, 0.14f, 0.06f, 1f);
                if (matDragonSmoke.HasProperty(OuterColorId)) matDragonSmoke.SetColor(OuterColorId, sOuter);
                if (matDragonSmoke.HasProperty(CoreColorId)) matDragonSmoke.SetColor(CoreColorId, sCore);
            }

            dragonElapsed = 0f;
            dragonScorchTimer = 0f;
            dragonPlaying = true;
            dragonRoot.gameObject.SetActive(true);
            if (dragonBreathRoot) dragonBreathRoot.gameObject.SetActive(false);
            PlayDragon(1.45f);
            if (dragonAnim) dragonAnim.Tick(0.02f);
            ApplyDragon(0f, 0.02f);
        }

        public void TriggerReinforcePortal(Transform board, int team, string kind, double simX, double simZ)
        {
            EnsureBuilt(board);
            PortalSlot? slot = null;
            for (int i = 0; i < portalPool.Count; i++)
                if (!portalPool[i].Active) { slot = portalPool[i]; break; }
            slot ??= portalPool[0];

            float ty = SampleTerrainLocalY(simX, simZ);
            slot.Root.localPosition = new Vector3(-(float)simX * BoardMap.Yard, ty, (float)simZ * BoardMap.Yard);
            slot.Elapsed = 0f;
            slot.Active = true;
            slot.Dropped = false;
            if (team == 0)
            {
                slot.ColA = kind == "siege" ? new Color(1.0f, 0.78f, 0.24f, 1f) : new Color(0.26f, 0.82f, 1.0f, 1f);
                slot.ColB = new Color(1.0f, 0.94f, 0.62f, 1f);
                slot.DarkCol = new Color(0.04f, 0.09f, 0.22f, 1f);
            }
            else
            {
                slot.ColA = new Color(1.0f, 0.30f, 0.14f, 1f);
                slot.ColB = new Color(1.0f, 0.72f, 0.22f, 1f);
                slot.DarkCol = new Color(0.18f, 0.04f, 0.03f, 1f);
            }
            float fwd = team == 0 ? -1f : 1f;
            slot.LandOffsets[0] = new Vector3(0f, 0.01f, fwd * 0.010f);
            slot.LandOffsets[1] = new Vector3(-0.018f, 0.01f, -fwd * 0.008f);
            slot.LandOffsets[2] = new Vector3(0.018f, 0.01f, -fwd * 0.008f);

            SyncSlotMaterialsTheme(slot);
            slot.Root.gameObject.SetActive(true);
            ApplyPortal(slot, 0f);
        }

        float BoardScale() => boardRoot && boardRoot.lossyScale.x > 1e-4f ? boardRoot.lossyScale.x / BoardMap.BoardScale : 1f;

        void Update()
        {
            if (!built) return;
            float dt = Time.deltaTime;

            if (colAwakenedShown && colossusRoot)
            {
                colAwakenProgress = Mathf.Min(1f, colAwakenProgress + dt * 0.75f);
                if (colStrikeTimer > 0f) colStrikeTimer = Mathf.Max(0f, colStrikeTimer - dt);
                if (colStaggerLeft > 0f)
                {
                    colStaggerLeft = Mathf.Max(0f, colStaggerLeft - dt);
                    colInterruptAge += dt;
                }
                UpdateColossusAnim(dt);
                UpdateColossusImpactVfx(dt);
            }

            if (dragonPlaying && dragonRoot)
            {
                dragonElapsed += dt;
                float u = dragonElapsed / DragonDuration;
                if (u >= 1f)
                {
                    dragonPlaying = false;
                    dragonRoot.gameObject.SetActive(false);
                    if (dragonBreathRoot) dragonBreathRoot.gameObject.SetActive(false);
                }
                else
                {
                    PlayDragon(1.45f);
                    if (dragonAnim) dragonAnim.Tick(dt);
                    ApplyDragon(u, dt);
                }
            }

            for (int i = 0; i < portalPool.Count; i++)
            {
                var p = portalPool[i];
                if (!p.Active) continue;
                p.Elapsed += dt;
                float u = p.Elapsed / PortalDuration;
                if (u >= 1f)
                {
                    p.Active = false;
                    p.Root.gameObject.SetActive(false);
                }
                else
                {
                    ApplyPortal(p, u);
                }
            }
        }

        Material MakeMagicMat(string mName, Texture2D mainTex, Vector4 scroll, float distort, float fresnel, float invFresnel,
            Vector4 vFade, float radialFade, float corePower, float intensity, float edgeGlow, Color outerCol, Color coreCol, bool alphaBlend, int queue)
        {
            var sh = Shader.Find("WarTable/MagicVfx") ?? Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh) { name = mName, renderQueue = queue, enableInstancing = true };
            if (m.HasProperty(MainTexId)) m.SetTexture(MainTexId, mainTex);
            if (m.HasProperty(BaseMapId)) m.SetTexture(BaseMapId, mainTex);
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
            if (m.HasProperty(OuterColorId)) m.SetColor(OuterColorId, outerCol);
            if (m.HasProperty(CoreColorId)) m.SetColor(CoreColorId, coreCol);
            if (m.HasProperty(EdgeColorId)) m.SetColor(EdgeColorId, Color.Lerp(outerCol, coreCol, 0.5f));
            if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, Color.white);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)(alphaBlend ? BlendMode.OneMinusSrcAlpha : BlendMode.One));
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
            ownedMaterials.Add(m);
            return m;
        }

        void BuildSharedMaterials()
        {
            var shMini = Shader.Find("WarTable/StylizedMini") ?? Shader.Find("WarTable/MiniLit") ?? Shader.Find("Universal Render Pipeline/Lit");
            var shSoft = Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");

            softGlowTex = CreateSoftGlowTex();
            flowBeamTex = CreateFlowBeamTex(256);
            noiseTex = CreateSeamlessNoiseTex(256);
            starVortexTex = CreateVortexTex(256);
            sealImpactTex = CreateImpactSealTex(512);
            portalRingTex = CreatePortalRuneRingTex(512);
            darkRiftTex = CreateDarkRiftTex(256);
            flareTex = CreateFlareTex(128);

            beamConeMesh = BuildConeBeamMesh(24, 0.14f, 1.0f);
            beamCylinderMesh = BuildConeBeamMesh(24, 0.85f, 1.15f);
            domeMesh = BuildHemisphereDomeMesh(24, 10);
            meteorStreakMesh = BuildMeteorStreakMesh(24);
            discMesh = BuildDiscMesh(36);
            crossFlareMesh = BuildCrossFlareMesh();

            Material LoadAssetMat(string matName, string texResPath, Color baseTint, Color shadowTint, Color rimTint, float gloss, Color emisTint, float modelH = 1.0f)
            {
                var m = new Material(shMini) { name = matName, enableInstancing = true };
                var tex = Resources.Load<Texture2D>(texResPath);
                if (tex && m.HasProperty(BaseMapId)) m.SetTexture(BaseMapId, tex);
                if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, baseTint);
                if (m.HasProperty("_ShadowColor")) m.SetColor("_ShadowColor", shadowTint);
                if (m.HasProperty("_RimColor")) m.SetColor("_RimColor", rimTint);
                if (m.HasProperty("_RimStrength")) m.SetFloat("_RimStrength", 0.45f);
                if (m.HasProperty("_Gloss")) m.SetFloat("_Gloss", gloss);
                if (m.HasProperty("_Ambient")) m.SetFloat("_Ambient", 0.68f);
                if (m.HasProperty("_ModelHeight")) m.SetFloat("_ModelHeight", modelH);
                if (m.HasProperty(EmissionColorId)) m.SetColor(EmissionColorId, emisTint);
                ownedMaterials.Add(m);
                return m;
            }

            matColossus = LoadAssetMat("M_ObsidianColossus", "Mythic/ObsidianColossus/albedo",
                Color.white, new Color(0.24f, 0.26f, 0.38f), new Color(1.0f, 0.52f, 0.18f), 0.28f, new Color(0.03f, 0.008f, 0f), 2.18f);
            matHammer = LoadAssetMat("M_ColossusHammer", "Mythic/ColossusHammer/albedo",
                Color.white, new Color(0.22f, 0.24f, 0.36f), new Color(1.0f, 0.58f, 0.20f), 0.42f, new Color(0.04f, 0.01f, 0f), 1.48f);
            matDragonBlue = LoadAssetMat("M_SkyDragonBlue", "Mythic/SkyDragon/albedo",
                Color.white, new Color(0.20f, 0.28f, 0.48f), new Color(0.45f, 0.92f, 1.0f), 0.28f, new Color(0.02f, 0.05f, 0.10f), 1.0f);
            matDragonRed = LoadAssetMat("M_SkyDragonRed", "Mythic/SkyDragon/albedo",
                new Color(0.92f, 0.34f, 0.22f), new Color(0.24f, 0.06f, 0.08f), new Color(1.0f, 0.48f, 0.14f), 0.26f, new Color(0.06f, 0.01f, 0.005f), 1.0f);
            matGold = LoadAssetMat("M_MeteorGold", "Mythic/Skyblade/albedo",
                new Color(1.0f, 0.82f, 0.32f), new Color(0.45f, 0.28f, 0.08f), new Color(1.0f, 0.95f, 0.65f), 0.68f, new Color(0.65f, 0.32f, 0.05f), 1.0f);

            matSoftAdd = new Material(shSoft) { name = "M_MythicSoftAdd", enableInstancing = true, renderQueue = 3210 };
            if (matSoftAdd.HasProperty(MainTexId)) matSoftAdd.SetTexture(MainTexId, softGlowTex);
            matSoftAdd.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            matSoftAdd.SetInt("_DstBlend", (int)BlendMode.One);
            matSoftAdd.SetInt("_ZWrite", 0);
            ownedMaterials.Add(matSoftAdd);

            matFlareAdd = new Material(shSoft) { name = "M_MythicStarFlare", enableInstancing = true, renderQueue = 3218 };
            if (matFlareAdd.HasProperty(MainTexId)) matFlareAdd.SetTexture(MainTexId, flareTex);
            matFlareAdd.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            matFlareAdd.SetInt("_DstBlend", (int)BlendMode.One);
            matFlareAdd.SetInt("_ZWrite", 0);
            ownedMaterials.Add(matFlareAdd);

            // 巨神熔岩柱、焦黑冲击底盘、反向菲涅尔熔岩气浪穹顶、流动预警弧、封禁圣环
            matLavaBeam = MakeMagicMat("M_ColossusLavaBeam", flowBeamTex,
                new Vector4(-0.20f, 2.20f, 0.30f, 2.80f), 0.13f, 2.0f, 0f, new Vector4(0.08f, 0.45f, 0f, 0f), 0f,
                1.85f, 1.50f, 2.0f, new Color(1.0f, 0.34f, 0.06f), new Color(1.0f, 0.92f, 0.44f), alphaBlend: false, queue: 3213);

            matColDark = MakeMagicMat("M_ColossusImpactDark", darkRiftTex,
                new Vector4(0f, 0f, 0.08f, -0.06f), 0.03f, 0f, 0f, Vector4.zero, 1.0f,
                4.6f, 1.0f, 0f, new Color(0.06f, 0.04f, 0.04f), new Color(1.0f, 0.36f, 0.08f), alphaBlend: true, queue: 3182);

            matColDome = MakeMagicMat("M_ColossusImpactDome", flowBeamTex,
                new Vector4(0.18f, 1.2f, -0.25f, 1.6f), 0.12f, 0f, 2.3f, new Vector4(0.14f, 0f, 0f, 0f), 0f,
                1.8f, 1.35f, 2.2f, new Color(1.0f, 0.34f, 0.08f), new Color(1.0f, 0.88f, 0.42f), alphaBlend: false, queue: 3216);

            matTelegraphFlow = MakeMagicMat("M_ColossusTelegraphFlow", flowBeamTex,
                new Vector4(-2.6f, 0f, -3.2f, 0f), 0.10f, 0f, 0f, Vector4.zero, 0f,
                1.8f, 1.55f, 0f, new Color(1.0f, 0.24f, 0.04f), new Color(1.0f, 0.84f, 0.30f), alphaBlend: false, queue: 3215);

            matStaggerA = MakeMagicMat("M_ColossusStaggerA", sealImpactTex,
                new Vector4(0f, 0f, 0.10f, -0.08f), 0.02f, 0f, 0f, Vector4.zero, 1.0f,
                1.8f, 1.15f, 0f, new Color(0.32f, 0.86f, 1f), new Color(0.92f, 0.99f, 1f), alphaBlend: false, queue: 3214);
            matStaggerB = MakeMagicMat("M_ColossusStaggerB", sealImpactTex,
                new Vector4(0f, 0f, -0.10f, 0.08f), 0.02f, 0f, 0f, Vector4.zero, 1.0f,
                1.8f, 1.10f, 0f, new Color(1f, 0.84f, 0.30f), new Color(1f, 0.96f, 0.78f), alphaBlend: false, queue: 3214);

            // 巨龙流动扭曲焰锥 + Alpha 暗烟底层包裹锥
            matConeBeam = MakeMagicMat("M_DragonFlowCone", flowBeamTex,
                new Vector4(0.22f, -2.60f, -0.35f, -3.20f), 0.18f, 1.9f, 0f, new Vector4(0.14f, 0.24f, 0f, 0f), 0f,
                1.9f, 1.55f, 1.8f, new Color(0.24f, 0.82f, 1.0f), new Color(0.90f, 0.99f, 1.0f), alphaBlend: false, queue: 3214);

            matDragonSmoke = MakeMagicMat("M_DragonDarkSmoke", flowBeamTex,
                new Vector4(-0.16f, -1.80f, 0.24f, -2.20f), 0.16f, 1.5f, 0f, new Vector4(0.12f, 0.26f, 0f, 0f), 0f,
                4.6f, 1.0f, 0f, new Color(0.12f, 0.18f, 0.24f), new Color(0.28f, 0.48f, 0.62f), alphaBlend: true, queue: 3210);

            matImpactSeal = MakeMagicMat("M_MythicImpactSeal", sealImpactTex,
                Vector4.zero, 0.02f, 0f, 0f, Vector4.zero, 1.0f,
                1.85f, 1.30f, 2.0f, Color.white, new Color(1.0f, 0.96f, 0.78f), alphaBlend: false, queue: 3215);
        }

        void OnDestroy()
        {
            if (softGlowTex) DestroyImmediate(softGlowTex);
            if (flowBeamTex) DestroyImmediate(flowBeamTex);
            if (noiseTex) DestroyImmediate(noiseTex);
            if (starVortexTex) DestroyImmediate(starVortexTex);
            if (sealImpactTex) DestroyImmediate(sealImpactTex);
            if (portalRingTex) DestroyImmediate(portalRingTex);
            if (darkRiftTex) DestroyImmediate(darkRiftTex);
            if (flareTex) DestroyImmediate(flareTex);
            if (beamConeMesh) DestroyImmediate(beamConeMesh);
            if (beamCylinderMesh) DestroyImmediate(beamCylinderMesh);
            if (domeMesh) DestroyImmediate(domeMesh);
            if (meteorStreakMesh) DestroyImmediate(meteorStreakMesh);
            if (discMesh) DestroyImmediate(discMesh);
            if (crossFlareMesh) DestroyImmediate(crossFlareMesh);
            foreach (var m in ownedMaterials)
                if (m) DestroyImmediate(m);
            ownedMaterials.Clear();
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

        GameObject SpawnRiggedModel(string resPath, string name, Transform parent, Material mat, List<Renderer> collect)
        {
            var pf = Resources.Load<GameObject>(resPath);
            GameObject go;
            if (pf)
            {
                go = Instantiate(pf, parent, false);
                go.name = name;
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
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                go.name = name + "_Fallback";
                var col = go.GetComponent<Collider>(); if (col) DestroyImmediate(col);
                go.transform.SetParent(parent, false);
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                collect?.Add(r);
            }
            return go;
        }

        void BuildColossus()
        {
            colossusRoot = new GameObject("ObsidianColossusBoss").transform;
            if (boardRoot) colossusRoot.SetParent(boardRoot, false);

            var go = SpawnRiggedModel("Mythic/ObsidianColossus/model", "ColossusMesh", colossusRoot, matColossus, colRenderers);
            colVisual = go.transform;
            colVisual.localScale = Vector3.one * 0.26f;

            var grip = FindDeep(colVisual, "GripR") ?? FindDeep(colVisual, "RightHand");
            if (grip)
            {
                var hammerGo = SpawnRiggedModel("Mythic/ColossusHammer/model", "ColossusHammer", grip, matHammer, colRenderers);
                if (grip.name != "GripR")
                {
                    hammerGo.transform.localPosition = new Vector3(0f, 0.06f, 0f);
                    hammerGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                }

                hammerHeadAnchor = new GameObject("HammerHeadAnchor").transform;
                hammerHeadAnchor.SetParent(hammerGo.transform, false);
                hammerHeadAnchor.localPosition = new Vector3(0f, 1.05f, 0f);

                hammerChargeOrb = CreateCustomMesh("HammerChargeOrb", crossFlareMesh, matFlareAdd, hammerHeadAnchor, Vector3.zero, Vector3.one * 0.30f);
                hammerChargeDisc = CreateCustomMesh("HammerChargeSeal", discMesh, matImpactSeal, hammerHeadAnchor, Vector3.zero, new Vector3(0.24f, 1f, 0.24f));
                hammerChargeOrb.gameObject.SetActive(false);
                hammerChargeDisc.gameObject.SetActive(false);
            }

            var animTarget = go.GetComponentInChildren<Animator>(true)?.gameObject ?? go;
            if (!animTarget.GetComponent<Animator>()) animTarget.AddComponent<Animator>();
            colAnim = animTarget.GetComponent<FigureAnimator>() ?? animTarget.AddComponent<FigureAnimator>();
            colAnim.upperRoot = "mixamorig:Spine";
            var loadedClips = Resources.LoadAll<AnimationClip>("Mythic/ObsidianColossus/model");
            colAnim.clips = loadedClips;
            ColossusClipCount = loadedClips != null ? loadedClips.Length : 0;
            if (ColossusClipCount > 0)
            {
                colFirstClipName = ClipShortName(loadedClips[0]);
                colAnim.Init();
                PlayColossus(1f, false, "Ready2H", "Stand", "Tripo_idle");
                colAnim.Tick(0.02f);
            }

            // 胸口蓄力弱点核心：巨神蓄力期间高速脉动，明确告知玩家可用天剑劈巨神核心或红圈打断
            var chestBone = FindDeep(colVisual, "Spine2") ?? FindDeep(colVisual, "Spine1");
            if (chestBone)
                chestWeakCore = CreateCustomMesh("ColossusChestCore", crossFlareMesh, matFlareAdd, chestBone, new Vector3(0f, 0.04f, 0.28f), Vector3.one * 0.48f);
            else
                chestWeakCore = CreateCustomMesh("ColossusChestCore", crossFlareMesh, matFlareAdd, colVisual, new Vector3(0f, 1.28f, 0.38f), Vector3.one * 0.45f);
            chestWeakCore.gameObject.SetActive(false);

            // 蓄力预警连接锤头与红圈的流动岩浆能量弧
            var arcGo = new GameObject("ColossusTelegraphArc");
            arcGo.transform.SetParent(colossusRoot, false);
            colTelegraphArc = arcGo.AddComponent<LineRenderer>();
            colTelegraphArc.useWorldSpace = false;
            colTelegraphArc.sharedMaterial = matTelegraphFlow ? matTelegraphFlow : matSoftAdd;
            colTelegraphArc.positionCount = 16;
            colTelegraphArc.startWidth = 0.014f;
            colTelegraphArc.endWidth = 0.028f;
            colTelegraphArc.startColor = Color.white;
            colTelegraphArc.endColor = Color.white;
            colTelegraphArc.shadowCastingMode = ShadowCastingMode.Off;
            colTelegraphArc.receiveShadows = false;
            colTelegraphArc.enabled = false;

            // 天剑打断时周身显现的精致双封禁圣印盘
            colStaggerSeal = new GameObject("ColossusStaggerSeal").transform;
            colStaggerSeal.SetParent(colossusRoot, false);
            colStaggerSeal.localPosition = new Vector3(0f, 0.28f, 0f);
            colStaggerDiscA = CreateCustomMesh("StaggerDiscA", discMesh, matStaggerA, colStaggerSeal, Vector3.zero, new Vector3(0.17f, 1f, 0.17f));
            colStaggerDiscB = CreateCustomMesh("StaggerDiscB", discMesh, matStaggerB, colStaggerSeal, Vector3.zero, new Vector3(0.20f, 1f, 0.20f));
            colStaggerDiscA.localRotation = Quaternion.Euler(24f, 0f, 14f);
            colStaggerDiscB.localRotation = Quaternion.Euler(-24f, 0f, -14f);
            colStaggerSeal.gameObject.SetActive(false);

            // 巨神重砸命中落点：焦黑熔岩地裂底盘 + 反向菲涅尔熔岩气浪穹顶 + 顶柔化流光喷柱 + 双层熔岩冲击圣印
            colImpactRoot = new GameObject("ColossusLavaImpactRoot").transform;
            if (boardRoot) colImpactRoot.SetParent(boardRoot, false);
            colImpactDark = CreateCustomMesh("LavaDarkPit", discMesh, matColDark, colImpactRoot, Vector3.up * 0.0025f, new Vector3(0.16f, 1f, 0.16f));
            colImpactDome = CreateCustomMesh("LavaShockDome", domeMesh, matColDome, colImpactRoot, Vector3.up * 0.002f, Vector3.one * 0.05f);
            colImpactPlume = CreateCustomMesh("LavaPlume", beamCylinderMesh, matLavaBeam, colImpactRoot, Vector3.zero, new Vector3(0.055f, 0.22f, 0.055f));
            colImpactDisc1 = CreateCustomMesh("LavaDisc1", discMesh, matImpactSeal, colImpactRoot, Vector3.up * 0.004f, new Vector3(0.16f, 1f, 0.16f));
            colImpactDisc2 = CreateCustomMesh("LavaDisc2", discMesh, matImpactSeal, colImpactRoot, Vector3.up * 0.006f, new Vector3(0.12f, 1f, 0.12f));
            colImpactRoot.gameObject.SetActive(false);
        }

        string ResolveColossusClip(params string[] candidates)
        {
            if (!colAnim || !colAnim.Ready) return null;
            foreach (var c in candidates)
                if (!string.IsNullOrEmpty(c) && colAnim.Get(c) != null) return c;
            return colFirstClipName;
        }

        void PlayColossus(float speed, bool once, params string[] candidates)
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

        void UpdateColossusAnim(float dt)
        {
            float rise = Mathf.SmoothStep(-0.56f, 0f, colAwakenProgress);
            float t = Time.time;

            float flash = 0f;
            Color emis = new Color(0.03f, 0.008f, 0f);
            bool chargeOn = false;
            bool staggerOn = false;

            if (colStaggerLeft > 0f)
            {
                staggerOn = true;
                if (colInterruptAge < 1.3f)
                    PlayColossus(1.05f, true, "CombatCritical", "CombatWound");
                else
                    PlayColossus(0.95f, false, "CombatWound", "Parry2H", "Ready2H");
                colVisual.localPosition = new Vector3(Mathf.Sin(t * 24f) * 0.007f, rise - 0.025f, -0.02f);
                colVisual.localRotation = Quaternion.Euler(-10f, 0f, 0f);
                flash = colStaggerLeft > 4.0f ? Mathf.Clamp01((colStaggerLeft - 4.0f) * 2f) : 0f;
                emis = new Color(0.06f, 0.18f, 0.38f);
                colTelegraphArc.enabled = false;
            }
            else if (colStrikeTimer > 0f)
            {
                float elapsedStrike = 0.95f - colStrikeTimer;
                float slamU = Mathf.Clamp01(elapsedStrike / 0.42f);
                float clipT = Mathf.Lerp(0.58f, 1.14f, slamU * (2f - slamU));
                PlayColossusTime("Chop2H", clipT, 0.06f);
                colVisual.localPosition = new Vector3(0f, rise, 0.045f * Mathf.Sin(Mathf.Min(1f, elapsedStrike / 0.5f) * Mathf.PI));
                colVisual.localRotation = Quaternion.Euler(slamU < 0.7f ? 10f * slamU : 0f, 0f, 0f);
                emis = new Color(0.30f, 0.08f, 0.01f);
                colTelegraphArc.enabled = false;

                if (!colImpactFired && colStrikeTimer <= 0.71f)
                {
                    colImpactFired = true;
                    TriggerColossusGroundExplosion();
                }
            }
            else if (colChanneling)
            {
                colChannelElapsed += dt;
                float holdT = colChannelElapsed < 0.78f
                    ? Mathf.Lerp(0.05f, 0.58f, Mathf.SmoothStep(0f, 1f, colChannelElapsed / 0.78f))
                    : 0.58f + Mathf.Sin(t * 20f) * 0.028f;
                PlayColossusTime("Chop2H", holdT, 0.14f);

                Vector3 localAim = colossusRoot.InverseTransformPoint(boardRoot.TransformPoint(colTargetLocal));
                Vector3 dir = localAim; dir.y = 0f;
                float yawPull = dir.sqrMagnitude > 0.001f ? Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg : 0f;
                colVisual.localPosition = new Vector3(0f, rise, 0f);
                colVisual.localRotation = Quaternion.Euler(0f, Mathf.Clamp(yawPull, -25f, 25f), 0f);
                float pulse = 0.65f + 0.35f * Mathf.Sin(t * 10f);
                emis = new Color(0.22f * pulse, 0.06f * pulse, 0.01f);
                chargeOn = true;

                colTelegraphArc.enabled = true;
                Vector3 handStart = hammerHeadAnchor
                    ? colossusRoot.InverseTransformPoint(hammerHeadAnchor.position)
                    : new Vector3(0.08f, 0.44f + rise, 0.12f);
                int cnt = colTelegraphArc.positionCount;
                for (int i = 0; i < cnt; i++)
                {
                    float u = i / (float)(cnt - 1);
                    Vector3 p = Vector3.Lerp(handStart, localAim, u);
                    float env = Mathf.Sin(u * Mathf.PI);
                    p.y += env * 0.24f + Mathf.Sin(t * 22f + i * 1.5f) * 0.008f * env;
                    p.x += Mathf.Cos(t * 17f + i * 1.9f) * 0.007f * env;
                    colTelegraphArc.SetPosition(i, p);
                }
            }
            else if (colAwakenProgress < 0.99f)
            {
                PlayColossus(1.05f, true, "Cheer", "Tripo_victory_celebration", "Ready2H");
                colVisual.localPosition = new Vector3(0f, rise, 0f);
                colVisual.localRotation = Quaternion.identity;
                colTelegraphArc.enabled = false;
            }
            else
            {
                PlayColossus(0.90f, false, "Ready2H", "Stand", "Tripo_idle");
                colVisual.localPosition = new Vector3(0f, rise + Mathf.Sin(t * 2.2f) * 0.004f, 0f);
                colVisual.localRotation = Quaternion.identity;
                colTelegraphArc.enabled = false;
            }

            if (colAnim) colAnim.Tick(dt);

            if (hammerChargeOrb)
            {
                if (hammerChargeOrb.gameObject.activeSelf != chargeOn) hammerChargeOrb.gameObject.SetActive(chargeOn);
                if (chargeOn)
                {
                    float sc = 0.28f + 0.08f * Mathf.Sin(t * 14f);
                    hammerChargeOrb.localScale = Vector3.one * sc;
                    hammerChargeOrb.localRotation = Quaternion.Euler(t * 140f, t * 220f, 0f);
                    mpb.Clear();
                    mpb.SetColor(BaseColorId, new Color(1.0f, 0.68f, 0.22f, 0.90f));
                    var mr = hammerChargeOrb.GetComponent<MeshRenderer>();
                    if (mr) mr.SetPropertyBlock(mpb);
                }
            }
            if (hammerChargeDisc)
            {
                if (hammerChargeDisc.gameObject.activeSelf != chargeOn) hammerChargeDisc.gameObject.SetActive(chargeOn);
                if (chargeOn)
                {
                    hammerChargeDisc.localRotation = Quaternion.Euler(t * 180f, t * 110f, 0f);
                    mpb.Clear();
                    mpb.SetColor(BaseColorId, new Color(1.0f, 0.44f, 0.12f, 0.82f));
                    var mr = hammerChargeDisc.GetComponent<MeshRenderer>();
                    if (mr) mr.SetPropertyBlock(mpb);
                }
            }
            if (chestWeakCore)
            {
                if (chestWeakCore.gameObject.activeSelf != chargeOn) chestWeakCore.gameObject.SetActive(chargeOn);
                if (chargeOn)
                {
                    float corePulse = 0.85f + 0.28f * Mathf.Sin(t * 16f);
                    chestWeakCore.localScale = Vector3.one * (0.45f * corePulse);
                    chestWeakCore.localRotation = Quaternion.Euler(t * 90f, t * 210f, t * 60f);
                    mpb.Clear();
                    mpb.SetColor(BaseColorId, Color.Lerp(new Color(0.28f, 0.92f, 1.0f, 0.95f), new Color(1.0f, 0.84f, 0.25f, 0.98f), 0.5f + 0.5f * Mathf.Sin(t * 12f)));
                    var mr = chestWeakCore.GetComponent<MeshRenderer>();
                    if (mr) mr.SetPropertyBlock(mpb);
                }
            }
            if (colStaggerSeal)
            {
                if (colStaggerSeal.gameObject.activeSelf != staggerOn) colStaggerSeal.gameObject.SetActive(staggerOn);
                if (staggerOn)
                {
                    float sAlpha = Mathf.Clamp01(colStaggerLeft);
                    colStaggerSeal.localPosition = new Vector3(0f, 0.28f + rise, 0f);
                    colStaggerDiscA.localRotation = Quaternion.Euler(24f, t * 160f, 14f);
                    colStaggerDiscB.localRotation = Quaternion.Euler(-24f, -t * 130f, -14f);
                    if (matStaggerA) matStaggerA.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.76f * sAlpha));
                    if (matStaggerB) matStaggerB.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.68f * sAlpha));
                }
            }

            if (colRenderers.Count > 0)
            {
                mpb.Clear();
                mpb.SetColor(EmissionColorId, emis);
                mpb.SetFloat(FlashId, flash);
                foreach (var mr in colRenderers) if (mr) mr.SetPropertyBlock(mpb);
            }
        }

        void TriggerColossusGroundExplosion()
        {
            if (colImpactRoot)
            {
                colImpactRoot.localPosition = colTargetLocal;
                colImpactRoot.gameObject.SetActive(true);
                colImpactAge = 0f;
            }
            if (game && game.hitFx && boardRoot)
                game.hitFx.BurstLavaImpact(boardRoot.TransformPoint(colTargetLocal), BoardScale());
        }

        void UpdateColossusImpactVfx(float dt)
        {
            if (colImpactAge < 0f || !colImpactRoot) return;
            colImpactAge += dt;
            float u = colImpactAge / 0.82f;
            if (u >= 1f)
            {
                colImpactAge = -1f;
                colImpactRoot.gameObject.SetActive(false);
                return;
            }
            float ease = 1f - (1f - u) * (1f - u);
            float fade = Mathf.Clamp01(1f - u);

            if (colImpactDark)
            {
                float dRad = Mathf.Lerp(0.06f, 0.24f, ease);
                colImpactDark.localScale = new Vector3(dRad, 1f, dRad);
                colImpactDark.localRotation = Quaternion.Euler(0f, u * 35f, 0f);
                if (matColDark) matColDark.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.88f * Mathf.Pow(fade, 0.85f)));
            }
            if (colImpactDome)
            {
                float domeU = Mathf.Clamp01(u / 0.72f);
                bool dVis = domeU < 0.99f;
                colImpactDome.gameObject.SetActive(dVis);
                if (dVis)
                {
                    float dEase = 1f - (1f - domeU) * (1f - domeU);
                    float domeRad = Mathf.Lerp(0.05f, 0.25f, dEase);
                    colImpactDome.localScale = new Vector3(domeRad, domeRad * 0.62f, domeRad);
                    colImpactDome.localRotation = Quaternion.Euler(0f, domeU * 110f, 0f);
                    if (matColDome)
                    {
                        matColDome.SetFloat(DissolveId, Mathf.Pow(domeU, 1.25f));
                        matColDome.SetColor(BaseColorId, new Color(1f, 1f, 1f, (1f - domeU) * 0.92f));
                    }
                }
            }
            if (colImpactPlume)
            {
                float plumeU = Mathf.Clamp01(u / 0.68f);
                colImpactPlume.gameObject.SetActive(plumeU < 0.99f);
                if (plumeU < 0.99f)
                {
                    float r = Mathf.Lerp(0.048f, 0.115f, ease);
                    float h = Mathf.Lerp(0.07f, 0.24f, ease) * (1f - 0.35f * plumeU);
                    colImpactPlume.localScale = new Vector3(r, h, r);
                    colImpactPlume.localRotation = Quaternion.Euler(0f, colImpactAge * 210f, 0f);
                    if (matLavaBeam)
                    {
                        matLavaBeam.SetFloat(DissolveId, Mathf.Pow(plumeU, 1.3f));
                        matLavaBeam.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.82f * (1f - plumeU)));
                    }
                }
            }
            if (colImpactDisc1)
            {
                float d1 = Mathf.Lerp(0.07f, 0.25f, ease);
                colImpactDisc1.localScale = new Vector3(d1, 1f, d1);
                colImpactDisc1.localRotation = Quaternion.Euler(0f, u * 120f, 0f);
                mpb.Clear();
                mpb.SetColor(BaseColorId, new Color(1f, 0.42f, 0.08f, fade * 0.82f));
                var r1 = colImpactDisc1.GetComponent<MeshRenderer>();
                if (r1) r1.SetPropertyBlock(mpb);
            }
            if (colImpactDisc2)
            {
                float d2 = Mathf.Lerp(0.04f, 0.20f, u);
                colImpactDisc2.localScale = new Vector3(d2, 1f, d2);
                colImpactDisc2.localRotation = Quaternion.Euler(0f, -u * 95f, 0f);
                mpb.Clear();
                mpb.SetColor(BaseColorId, new Color(1f, 0.86f, 0.34f, fade * 0.78f));
                var r2 = colImpactDisc2.GetComponent<MeshRenderer>();
                if (r2) r2.SetPropertyBlock(mpb);
            }
        }

        void BuildDragon()
        {
            dragonRoot = new GameObject("MythicDragonBoss").transform;
            if (boardRoot) dragonRoot.SetParent(boardRoot, false);

            var go = SpawnRiggedModel("Mythic/SkyDragon/model", "SkyDragonMesh", dragonRoot, matDragonBlue, dragonRenderers);
            dragonVisual = go.transform;
            dragonVisual.localScale = Vector3.one * 0.54f;

            var animTarget = go.GetComponentInChildren<Animator>(true)?.gameObject ?? go;
            if (!animTarget.GetComponent<Animator>()) animTarget.AddComponent<Animator>();
            dragonAnim = animTarget.GetComponent<FigureAnimator>() ?? animTarget.AddComponent<FigureAnimator>();
            dragonAnim.upperRoot = "";
            var loadedClips = Resources.LoadAll<AnimationClip>("Mythic/SkyDragon/model");
            dragonAnim.clips = loadedClips;
            DragonClipCount = loadedClips != null ? loadedClips.Length : 0;
            if (DragonClipCount > 0)
            {
                dragonFirstClipName = ClipShortName(loadedClips[0]);
                dragonAnim.Init();
                PlayDragon(1.45f);
                dragonAnim.Tick(0.02f);
            }
            dragonMuzzleBone = FindDeep(dragonVisual, "BreathMuzzle") ?? FindDeep(dragonVisual, "Head");

            // Alpha 暗烟包裹底层锥 + 双层流动扭曲锥形龙息 + 地面扫掠火焰法阵盘
            dragonBreathRoot = new GameObject("DragonBreathVfxRoot").transform;
            if (boardRoot) dragonBreathRoot.SetParent(boardRoot, false);
            breathSmokeCone = CreateCustomMesh("DragonBreathSmoke", beamConeMesh, matDragonSmoke, dragonBreathRoot, Vector3.zero, Vector3.one);
            breathConeOuter = CreateCustomMesh("DragonBreathOuter", beamConeMesh, matConeBeam, dragonBreathRoot, Vector3.zero, Vector3.one);
            breathConeInner = CreateCustomMesh("DragonBreathInner", beamConeMesh, matConeBeam, dragonBreathRoot, Vector3.zero, Vector3.one);
            breathGroundDisc = CreateCustomMesh("DragonBreathGroundDisc", discMesh, matImpactSeal, dragonBreathRoot, Vector3.zero, new Vector3(0.095f, 1f, 0.095f));
        }

        void PlayDragon(float speed)
        {
            if (!dragonAnim || !dragonAnim.Ready) return;
            string chosen = dragonAnim.Get("DragonFly") != null ? "DragonFly" : dragonFirstClipName;
            if (!string.IsNullOrEmpty(chosen))
                dragonAnim.Lower.Play(chosen, speed: speed, once: false, fade: 0.10f);
        }

        void ApplyDragon(float u, float dt)
        {
            Vector3 pos, nextPos;
            float visScale = 1f;
            float bank = 0f;

            Vector3 EvalPath(float p)
            {
                if (p < 0.22f)
                {
                    float t0 = p / 0.22f;
                    float e = Mathf.SmoothStep(0f, 1f, t0);
                    Vector3 mid = Vector3.Lerp(dragonEntryLocal, dragonSweepStartLocal, 0.5f) + Vector3.up * 0.08f;
                    return (1f - e) * (1f - e) * dragonEntryLocal + 2f * (1f - e) * e * mid + e * e * dragonSweepStartLocal;
                }
                if (p < 0.76f)
                {
                    float t1 = (p - 0.22f) / 0.54f;
                    Vector3 l = Vector3.Lerp(dragonSweepStartLocal, dragonSweepEndLocal, t1);
                    l.y -= Mathf.Sin(t1 * Mathf.PI) * 0.045f;
                    return l;
                }
                float t2 = Mathf.Clamp01((p - 0.76f) / 0.24f);
                float e2 = t2 * t2;
                Vector3 mid2 = Vector3.Lerp(dragonSweepEndLocal, dragonExitLocal, 0.5f) + Vector3.up * 0.09f;
                return (1f - e2) * (1f - e2) * dragonSweepEndLocal + 2f * (1f - e2) * e2 * mid2 + e2 * e2 * dragonExitLocal;
            }

            pos = EvalPath(u);
            nextPos = EvalPath(Mathf.Min(1f, u + 0.02f));
            if (u < 0.22f)
            {
                visScale = Mathf.Lerp(0.42f, 1.0f, Mathf.SmoothStep(0f, 1f, u / 0.22f));
                bank = (dragonSweepStartLocal.x - dragonEntryLocal.x) > 0f ? -18f * (1f - u / 0.22f) : 18f * (1f - u / 0.22f);
            }
            else if (u < 0.76f)
            {
                float swU = (u - 0.22f) / 0.54f;
                bank = Mathf.Sin(swU * Mathf.PI * 2f) * 11f;
            }
            else
            {
                float exU = (u - 0.76f) / 0.24f;
                visScale = Mathf.Lerp(1.0f, 0.14f, exU);
                bank = (dragonExitLocal.x - dragonSweepEndLocal.x) > 0f ? -24f * exU : 24f * exU;
            }

            dragonRoot.localPosition = pos;
            dragonVisual.localScale = Vector3.one * (0.54f * visScale);

            Vector3 fwd = nextPos - pos;
            if (fwd.sqrMagnitude > 1e-6f)
                dragonRoot.localRotation = Quaternion.LookRotation(fwd.normalized, Vector3.up) * Quaternion.Euler(0f, 0f, bank);

            bool breathing = u >= 0.24f && u <= 0.74f && boardRoot;
            if (dragonBreathRoot && dragonBreathRoot.gameObject.activeSelf != breathing)
                dragonBreathRoot.gameObject.SetActive(breathing);
            if (!breathing) return;

            Vector3 muzzleLocal = dragonMuzzleBone
                ? boardRoot.InverseTransformPoint(dragonMuzzleBone.position)
                : pos + dragonRoot.localRotation * new Vector3(0f, -0.02f, 0.17f);
            Vector3 fwdXZ = new Vector3(fwd.x, 0f, fwd.z);
            fwdXZ = fwdXZ.sqrMagnitude > 1e-6f ? fwdXZ.normalized : Vector3.forward;
            Vector3 hitXZ = new Vector3(muzzleLocal.x, 0f, muzzleLocal.z) + fwdXZ * 0.16f;
            float groundY = SampleTerrainLocalY(-hitXZ.x / BoardMap.Yard, hitXZ.z / BoardMap.Yard) + 0.008f;
            Vector3 groundLocal = new Vector3(hitXZ.x, groundY, hitXZ.z);

            Vector3 ray = groundLocal - muzzleLocal;
            float dist = Mathf.Max(0.05f, ray.magnitude);
            Quaternion coneRot = Quaternion.FromToRotation(Vector3.up, ray.normalized);
            float bPulse = 0.88f + 0.22f * Mathf.Sin(u * 46f);
            float breathFade = u < 0.29f ? (u - 0.24f) / 0.05f : u > 0.67f ? Mathf.Clamp01((0.74f - u) / 0.07f) : 1f;

            if (breathSmokeCone)
            {
                breathSmokeCone.localPosition = muzzleLocal;
                breathSmokeCone.localRotation = coneRot;
                breathSmokeCone.localScale = new Vector3(0.112f * bPulse, dist, 0.112f * bPulse);
                if (matDragonSmoke) matDragonSmoke.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.72f * breathFade));
            }

            breathConeOuter.localPosition = muzzleLocal;
            breathConeOuter.localRotation = coneRot;
            breathConeOuter.localScale = new Vector3(0.092f * bPulse, dist, 0.092f * bPulse);

            breathConeInner.localPosition = muzzleLocal;
            breathConeInner.localRotation = coneRot;
            breathConeInner.localScale = new Vector3(0.042f * bPulse, dist, 0.042f * bPulse);

            mpb.Clear();
            mpb.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.68f * breathFade));
            var mrOut = breathConeOuter.GetComponent<MeshRenderer>();
            if (mrOut) mrOut.SetPropertyBlock(mpb);

            mpb.Clear();
            mpb.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.92f * breathFade));
            var mrIn = breathConeInner.GetComponent<MeshRenderer>();
            if (mrIn) mrIn.SetPropertyBlock(mpb);

            Color discTint = dragonTeamBlue ? new Color(0.28f, 0.86f, 1.0f, 0.82f * breathFade) : new Color(1.0f, 0.46f, 0.14f, 0.84f * breathFade);
            breathGroundDisc.localPosition = groundLocal;
            float dSz = 0.098f * bPulse;
            breathGroundDisc.localScale = new Vector3(dSz, 1f, dSz);
            breathGroundDisc.localRotation = Quaternion.Euler(0f, u * 420f, 0f);
            mpb.Clear();
            mpb.SetColor(BaseColorId, discTint);
            var dMr = breathGroundDisc.GetComponent<MeshRenderer>();
            if (dMr) dMr.SetPropertyBlock(mpb);

            dragonScorchTimer += dt;
            if (dragonScorchTimer >= 0.09f)
            {
                dragonScorchTimer = 0f;
                if (game && game.hitFx)
                    game.hitFx.BurstDragonScorch(boardRoot.TransformPoint(groundLocal), dragonTeamBlue, BoardScale());
            }
        }

        PortalSlot BuildPortalSlot(int idx)
        {
            var slot = new PortalSlot();
            slot.Root = new GameObject("ReinforcePortal_" + idx).transform;
            if (boardRoot) slot.Root.SetParent(boardRoot, false);

            Color defA = new(0.26f, 0.82f, 1.0f, 1f);
            Color defB = new(1.0f, 0.94f, 0.62f, 1f);
            Color defDark = new(0.04f, 0.09f, 0.22f, 1f);

            // 1) 半空 0.22m 三层星穹裂隙（Alpha 深渊核 + 扭曲星云旋臂 + 精细刻度符文外环，告别悬浮大轮胎与塑料直筒）
            slot.DarkCoreMat = MakeMagicMat($"M_PortalDarkCore_{idx}", darkRiftTex,
                new Vector4(0f, 0f, -0.14f, 0.10f), 0.07f, 0f, 0f, Vector4.zero, 1.0f,
                4.6f, 1.0f, 0f, defDark, defA * 0.48f, alphaBlend: true, queue: 3180);
            slot.VortexMat = MakeMagicMat($"M_PortalVortex_{idx}", starVortexTex,
                new Vector4(0f, 0f, 0.14f, -0.10f), 0.045f, 0f, 0f, Vector4.zero, 1.0f,
                1.75f, 1.35f, 2.0f, defA, defB, alphaBlend: false, queue: 3190);
            slot.RuneRingMat = MakeMagicMat($"M_PortalRuneRing_{idx}", portalRingTex,
                new Vector4(0f, 0f, -0.16f, 0.12f), 0.015f, 0f, 0f, Vector4.zero, 1.0f,
                1.65f, 1.40f, 2.2f, defB, Color.white, alphaBlend: false, queue: 3193);

            slot.PortalDarkCore = CreateCustomMesh("PortalDarkCore", discMesh, slot.DarkCoreMat, slot.Root, new Vector3(0f, PortalHeightY + 0.003f, 0f), new Vector3(0.088f, 1f, 0.088f));
            slot.CoreVortex = CreateCustomMesh("PortalVortex", discMesh, slot.VortexMat, slot.Root, new Vector3(0f, PortalHeightY, 0f), new Vector3(0.098f, 1f, 0.098f));
            slot.PortalRuneRing = CreateCustomMesh("PortalRuneRing", discMesh, slot.RuneRingMat, slot.Root, new Vector3(0f, PortalHeightY - 0.004f, 0f), new Vector3(0.112f, 1f, 0.112f));

            // 2) 3 颗螺旋弧线流光流星核 + 3D 螺旋渐变流光彗尾网格（告别僵硬 LineRenderer 直线与橘圆锥）
            for (int m = 0; m < 3; m++)
            {
                slot.Meteors[m] = CreateCustomMesh("MeteorStar_" + m, crossFlareMesh, matFlareAdd, slot.Root, new Vector3(0f, PortalHeightY, 0f), Vector3.one * 0.022f);

                slot.StreakMats[m] = MakeMagicMat($"M_PortalMeteorStreak_{idx}_{m}", flowBeamTex,
                    new Vector4(0f, -3.2f, 0.20f, -2.6f), 0.08f, 0f, 0f, new Vector4(0.32f, 0.06f, 0f, 0f), 0f,
                    1.6f, 1.45f, 0f, defA, defB, alphaBlend: false, queue: 3195);
                slot.MeteorStreaks[m] = CreateCustomMesh("MeteorStreak_" + m, meteorStreakMesh, slot.StreakMats[m], slot.Root, new Vector3(0f, PortalHeightY, 0f), new Vector3(0.0085f, 0.0085f, 0.115f));
            }

            // 3) 触地三层高质感呈现：Alpha 压地魔印 + 反向菲涅尔半球气浪罩 + 512px 精雕召唤圣印
            slot.ImpactDarkMat = MakeMagicMat($"M_PortalImpactDark_{idx}", darkRiftTex,
                new Vector4(0f, 0f, 0.08f, -0.06f), 0.025f, 0f, 0f, Vector4.zero, 1.0f,
                4.6f, 1.0f, 0f, new Color(0.06f, 0.06f, 0.08f), defA * 0.55f, alphaBlend: true, queue: 3183);
            slot.ImpactDomeMat = MakeMagicMat($"M_PortalImpactDome_{idx}", flowBeamTex,
                new Vector4(0.22f, -1.2f, -0.28f, -1.6f), 0.11f, 0f, 2.3f, new Vector4(0.14f, 0f, 0f, 0f), 0f,
                1.85f, 1.30f, 2.2f, defA, defB, alphaBlend: false, queue: 3197);
            slot.ImpactDiscMat = MakeMagicMat($"M_PortalImpactDisc_{idx}", sealImpactTex,
                new Vector4(0f, 0f, 0.12f, -0.10f), 0.018f, 0f, 0f, Vector4.zero, 1.0f,
                1.85f, 1.25f, 2.0f, defA, defB, alphaBlend: false, queue: 3196);

            slot.ImpactDarkMark = CreateCustomMesh("ImpactDarkMark", discMesh, slot.ImpactDarkMat, slot.Root, Vector3.up * 0.0025f, new Vector3(0.095f, 1f, 0.095f));
            slot.ImpactDome = CreateCustomMesh("ImpactDome", domeMesh, slot.ImpactDomeMat, slot.Root, Vector3.up * 0.002f, Vector3.one * 0.03f);
            slot.ImpactDisc = CreateCustomMesh("ImpactSealDisc", discMesh, slot.ImpactDiscMat, slot.Root, Vector3.up * 0.005f, new Vector3(0.115f, 1f, 0.115f));
            return slot;
        }

        static void SyncSlotMaterialsTheme(PortalSlot slot)
        {
            static void Apply(Material m, Color outer, Color core, Color edge)
            {
                if (!m) return;
                if (m.HasProperty(OuterColorId)) m.SetColor(OuterColorId, outer);
                if (m.HasProperty(CoreColorId)) m.SetColor(CoreColorId, core);
                if (m.HasProperty(EdgeColorId)) m.SetColor(EdgeColorId, edge);
            }

            // 芯色保持深色（只掺一点队伍色）：否则能量最高的圆心反被染成金褐色，读不出深渊
            Apply(slot.DarkCoreMat, slot.DarkCol, Color.Lerp(slot.DarkCol, slot.ColA, 0.18f), slot.ColA);
            Apply(slot.VortexMat, slot.ColA, slot.ColB, slot.ColB);
            Apply(slot.RuneRingMat, slot.ColB, Color.white, slot.ColA);
            for (int m = 0; m < 3; m++)
                Apply(slot.StreakMats[m], slot.ColA, slot.ColB, slot.ColB);
            Apply(slot.ImpactDarkMat, new Color(0.05f, 0.05f, 0.07f), slot.ColA * 0.60f, slot.ColB);
            Apply(slot.ImpactDomeMat, slot.ColA, slot.ColB, slot.ColB);
            Apply(slot.ImpactDiscMat, slot.ColA, slot.ColB, slot.ColB);
        }

        static Vector3 EvalMeteorPath(PortalSlot s, int idx, float fallU)
        {
            float baseAng = idx * (Mathf.PI * 2f / 3f) + 0.45f;
            float spiralAng = baseAng + (1f - fallU) * 1.65f;
            float topR = 0.044f * (1f - fallU * 0.55f);
            Vector3 start = new(Mathf.Cos(spiralAng) * topR, PortalHeightY - 0.01f, Mathf.Sin(spiralAng) * topR);
            float ease = fallU * fallU;
            Vector3 p = Vector3.Lerp(start, s.LandOffsets[idx], ease);
            // 中段略微沿螺旋外切膨出形成优雅弧线
            float arcEnv = Mathf.Sin(fallU * Mathf.PI);
            p.x += Mathf.Cos(spiralAng + 0.8f) * 0.020f * arcEnv;
            p.z += Mathf.Sin(spiralAng + 0.8f) * 0.020f * arcEnv;
            return p;
        }

        void ApplyPortal(PortalSlot s, float u)
        {
            float portalAlpha = u < 0.18f ? Mathf.SmoothStep(0f, 1f, u / 0.18f) : u > 0.68f ? Mathf.Clamp01(1f - (u - 0.68f) / 0.30f) : 1f;
            float pScale = Mathf.Lerp(0.20f, 1.0f, Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, u / 0.24f)));
            float portalDissolve = u < 0.18f ? (1f - u / 0.18f) * 0.65f : u > 0.66f ? Mathf.Clamp01((u - 0.66f) / 0.30f) : 0f;
            bool riftVis = portalAlpha > 0.01f;

            if (s.PortalDarkCore)
            {
                s.PortalDarkCore.gameObject.SetActive(riftVis);
                if (riftVis)
                {
                    s.PortalDarkCore.localScale = new Vector3(0.088f * pScale, 1f, 0.088f * pScale);
                    s.PortalDarkCore.localRotation = Quaternion.Euler(0f, -u * 120f, 0f);
                    s.DarkCoreMat.SetFloat(DissolveId, portalDissolve);
                    // 共享噪声图为 sRGB，噪声调制偏低，实测暗核等效不透明度仅约 0.35；倍率 >1 交给着色器 saturate 截顶
                    s.DarkCoreMat.SetColor(BaseColorId, new Color(1f, 1f, 1f, portalAlpha * 1.6f));
                }
            }
            if (s.CoreVortex)
            {
                s.CoreVortex.gameObject.SetActive(riftVis);
                if (riftVis)
                {
                    s.CoreVortex.localScale = new Vector3(0.098f * pScale, 1f, 0.098f * pScale);
                    s.CoreVortex.localRotation = Quaternion.Euler(0f, -u * 340f, 0f);
                    s.VortexMat.SetFloat(DissolveId, portalDissolve);
                    s.VortexMat.SetColor(BaseColorId, new Color(1f, 1f, 1f, portalAlpha * 0.88f));
                }
            }
            if (s.PortalRuneRing)
            {
                s.PortalRuneRing.gameObject.SetActive(riftVis);
                if (riftVis)
                {
                    s.PortalRuneRing.localScale = new Vector3(0.112f * pScale, 1f, 0.112f * pScale);
                    s.PortalRuneRing.localRotation = Quaternion.Euler(0f, u * 210f, 0f);
                    s.RuneRingMat.SetFloat(DissolveId, portalDissolve);
                    s.RuneRingMat.SetColor(BaseColorId, new Color(1f, 1f, 1f, portalAlpha * 0.90f));
                }
            }

            float fallU = Mathf.Clamp01((u - 0.12f) / 0.43f);
            bool meteorVis = u >= 0.12f && u <= 0.60f;
            for (int m = 0; m < 3; m++)
            {
                var tr = s.Meteors[m];
                var sk = s.MeteorStreaks[m];
                if (tr) tr.gameObject.SetActive(meteorVis);
                if (sk) sk.gameObject.SetActive(meteorVis);
                if (!meteorVis) continue;

                Vector3 curPos = EvalMeteorPath(s, m, fallU);
                Vector3 nextPos = EvalMeteorPath(s, m, Mathf.Min(1f, fallU + 0.04f));
                Vector3 dir = nextPos - curPos;
                if (dir.sqrMagnitude < 1e-7f) dir = Vector3.down;
                dir.Normalize();

                float fadeTail = fallU < 0.12f ? fallU / 0.12f : fallU > 0.85f ? Mathf.Clamp01((1f - fallU) / 0.15f) : 1f;
                if (tr)
                {
                    tr.localPosition = curPos;
                    tr.localRotation = Quaternion.Euler(u * 260f, u * 340f, m * 45f);
                    float mSc = 0.022f * (0.35f + 0.65f * fadeTail);
                    tr.localScale = Vector3.one * mSc;
                    mpb.Clear();
                    mpb.SetColor(BaseColorId, Color.Lerp(s.ColB, Color.white, 0.35f) * fadeTail);
                    var mMr = tr.GetComponent<MeshRenderer>();
                    if (mMr) mMr.SetPropertyBlock(mpb);
                }
                if (sk)
                {
                    sk.localPosition = curPos;
                    sk.localRotation = Quaternion.LookRotation(dir, Vector3.up);
                    float len = Mathf.Lerp(0.035f, 0.115f, Mathf.Clamp01(fallU * 1.8f)) * (0.45f + 0.55f * fadeTail);
                    sk.localScale = new Vector3(0.0085f, 0.0085f, len);
                    s.StreakMats[m].SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.90f * fadeTail));
                }
            }

            if (u >= 0.55f && !s.Dropped)
            {
                s.Dropped = true;
                float bs = BoardScale();
                if (game && game.hitFx)
                    game.hitFx.BurstPortalDrop(s.Root.position, s.ColA, bs);
            }

            float impU = Mathf.Clamp01((u - 0.54f) / 0.44f);
            bool impVis = impU > 0.005f && impU < 0.99f;
            float impEase = 1f - (1f - impU) * (1f - impU);
            float impFade = Mathf.Clamp01(1f - impU);

            if (s.ImpactDarkMark)
            {
                s.ImpactDarkMark.gameObject.SetActive(impVis);
                if (impVis)
                {
                    float dSz = Mathf.Lerp(0.035f, 0.105f, impEase);
                    s.ImpactDarkMark.localScale = new Vector3(dSz, 1f, dSz);
                    s.ImpactDarkMark.localRotation = Quaternion.Euler(0f, impU * 30f, 0f);
                    s.ImpactDarkMat.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.82f * impFade));
                }
            }
            if (s.ImpactDome)
            {
                float domeU = Mathf.Clamp01(impU / 0.72f);
                bool dVis = impVis && domeU < 0.99f;
                s.ImpactDome.gameObject.SetActive(dVis);
                if (dVis)
                {
                    float domeEase = 1f - (1f - domeU) * (1f - domeU);
                    float domeRad = Mathf.Lerp(0.025f, 0.115f, domeEase);
                    s.ImpactDome.localScale = new Vector3(domeRad, domeRad * 0.65f, domeRad);
                    s.ImpactDome.localRotation = Quaternion.Euler(0f, domeU * 95f, 0f);
                    s.ImpactDomeMat.SetFloat(DissolveId, Mathf.Pow(domeU, 1.3f));
                    s.ImpactDomeMat.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.88f * (1f - domeU)));
                }
            }
            if (s.ImpactDisc)
            {
                s.ImpactDisc.gameObject.SetActive(impVis);
                if (impVis)
                {
                    float dSz = Mathf.Lerp(0.035f, 0.130f, impEase);
                    s.ImpactDisc.localScale = new Vector3(dSz, 1f, dSz);
                    s.ImpactDisc.localRotation = Quaternion.Euler(0f, impU * 140f, 0f);
                    s.ImpactDiscMat.SetFloat(DissolveId, impU > 0.50f ? Mathf.Clamp01((impU - 0.50f) / 0.50f) : 0f);
                    s.ImpactDiscMat.SetColor(BaseColorId, new Color(1f, 1f, 1f, 0.78f * impFade));
                }
            }
        }

        Transform CreateCustomMesh(string name, Mesh mesh, Material mat, Transform parent, Vector3 pos, Vector3 scale)
        {
            var go = new GameObject(name);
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

        static Mesh BuildConeBeamMesh(int segs, float topFrac, float botFrac)
        {
            var m = new Mesh { name = "MythicBeamCone" };
            var v = new Vector3[(segs + 1) * 2];
            var u = new Vector2[(segs + 1) * 2];
            var c = new Color[(segs + 1) * 2];
            var t = new int[segs * 6];
            for (int i = 0; i <= segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                v[i * 2] = new Vector3(cs * topFrac, 0f, sn * topFrac);
                v[i * 2 + 1] = new Vector3(cs * botFrac, 1f, sn * botFrac);
                u[i * 2] = new Vector2((float)i / segs, 0f);
                u[i * 2 + 1] = new Vector2((float)i / segs, 1f);
                c[i * 2] = Color.white;
                c[i * 2 + 1] = Color.white;
                if (i < segs)
                {
                    int k = i * 2, ti = i * 6;
                    t[ti] = k; t[ti + 1] = k + 1; t[ti + 2] = k + 2;
                    t[ti + 3] = k + 1; t[ti + 4] = k + 3; t[ti + 5] = k + 2;
                }
            }
            m.vertices = v; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        /// <summary>平滑向外法线半球网格（供反向菲涅尔气浪穹顶使用）。</summary>
        static Mesh BuildHemisphereDomeMesh(int segs, int rings)
        {
            var m = new Mesh { name = "MythicHemisphereDome" };
            int cols = segs + 1;
            int rows = rings + 1;
            var v = new Vector3[cols * rows];
            var n = new Vector3[cols * rows];
            var u = new Vector2[cols * rows];
            var c = new Color[cols * rows];
            var t = new int[segs * rings * 6];
            for (int r = 0; r <= rings; r++)
            {
                float fy = r / (float)rings;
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
                    u[idx] = new Vector2(i / (float)segs, fy);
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

        /// <summary>十字立体双交叉 3D 螺旋弧形渐细流光彗尾网格（z=-1 尾尖 → z=0 头部星核）。</summary>
        static Mesh BuildMeteorStreakMesh(int segs)
        {
            var m = new Mesh { name = "MythicMeteorStreak" };
            int cols = 3;
            int rows = segs + 1;
            var v = new Vector3[rows * cols * 2];
            var u = new Vector2[rows * cols * 2];
            var c = new Color[rows * cols * 2];
            var t = new int[segs * 2 * 6 * 2];

            for (int plane = 0; plane < 2; plane++)
            {
                int pVertOff = plane * rows * cols;
                for (int i = 0; i <= segs; i++)
                {
                    float f = i / (float)segs; // 0=尾尖(-Z), 1=头部(0)
                    float z = Mathf.Lerp(-1.0f, 0f, f);
                    float w = Mathf.Lerp(0.18f, 1.0f, Mathf.Pow(f, 0.65f)) * (f > 0.92f ? Mathf.Lerp(1f, 0.35f, (f - 0.92f) / 0.08f) : 1f);
                    float curveX = Mathf.Sin((1f - f) * Mathf.PI) * 1.25f;
                    float curveY = Mathf.Cos((1f - f) * Mathf.PI * 0.5f) * 0.45f - 0.45f;
                    Vector3 cen = new(curveX, curveY, z);
                    Vector3 side = plane == 0 ? Vector3.right : Vector3.up;

                    int b = pVertOff + i * cols;
                    v[b] = cen - side * w;
                    v[b + 1] = cen;
                    v[b + 2] = cen + side * w;
                    u[b] = new Vector2(0f, f);
                    u[b + 1] = new Vector2(0.5f, f);
                    u[b + 2] = new Vector2(1f, f);

                    float coreA = Mathf.Pow(f, 1.15f);
                    c[b] = new Color(0.6f, 0.6f, 0.6f, 0f);
                    c[b + 1] = new Color(1f, 1f, 1f, coreA);
                    c[b + 2] = new Color(0.6f, 0.6f, 0.6f, 0f);
                }
            }

            int ti = 0;
            for (int plane = 0; plane < 2; plane++)
            {
                int pVertOff = plane * rows * cols;
                for (int i = 0; i < segs; i++)
                    for (int s = 0; s < 2; s++)
                    {
                        int k = pVertOff + i * cols + s;
                        t[ti++] = k; t[ti++] = k + cols; t[ti++] = k + 1;
                        t[ti++] = k + 1; t[ti++] = k + cols; t[ti++] = k + cols + 1;
                    }
            }
            m.vertices = v; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static Mesh BuildDiscMesh(int segs)
        {
            var m = new Mesh { name = "MythicDiscMesh" };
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

        static Mesh BuildCrossFlareMesh()
        {
            var m = new Mesh { name = "MythicCrossFlare" };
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
            m.triangles = new[]
            {
                0,1,2, 0,2,3,
                4,5,6, 4,6,7,
                8,9,10, 8,10,11
            };
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static Texture2D CreateSoftGlowTex()
        {
            var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float dx = (x - 31.5f) / 31.5f, dy = (y - 31.5f) / 31.5f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 1.6f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            tex.Apply();
            return tex;
        }

        static Texture2D CreateFlowBeamTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            var px = new Color[s * s];
            float[] freqs = { 3f, 6f, 9f, 13f };
            float[] phases = { 0.3f, 1.8f, 3.1f, 0.9f };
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
                        float w = Mathf.Sin(aU * freqs[k] + phases[k] + Mathf.Sin(v * Mathf.PI * 2f * (k % 2 + 1)) * 0.5f);
                        ribbons += Mathf.Pow(Mathf.Clamp01(w * 0.5f + 0.5f), 2.5f) * 0.32f;
                    }
                    float ripple = 0.74f + 0.26f * Mathf.Cos(v * Mathf.PI * 4f - u * Mathf.PI * 4f);
                    float val = Mathf.Clamp01((0.28f + ribbons) * ripple);
                    px[y * s + x] = new Color(val, val, val, val);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateSeamlessNoiseTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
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

        /// <summary>与着色器 smoothstep 同义：x 在 e0→e1 间做 0→1 的 Hermite 过渡。
        /// 注意 Mathf.SmoothStep(a, b, t) 是“在 a 与 b 之间插值”，返回值落在 [a, b]，不能拿来做边缘衰减。</summary>
        static float SmoothEdge(float e0, float e1, float x) { float t = Mathf.Clamp01((x - e0) / (e1 - e0)); return t * t * (3f - 2f * t); }

        static Texture2D CreateDarkRiftTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MythicDarkRift256" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                for (int x = 0; x < s; x++)
                {
                    float nx = (x - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    if (r > 0.96f) { px[y * s + x] = Color.clear; continue; }
                    float ang = Mathf.Atan2(ny, nx);
                    float swirl = 0.52f + 0.48f * Mathf.Sin(ang * 4f + r * 14f);
                    float wisp = 0.65f + 0.35f * Mathf.Cos(ang * 7f - r * 11f);
                    float edge = Mathf.Clamp01(1f - SmoothEdge(0.38f, 0.94f, r));
                    float coreVeins = Mathf.Exp(-Mathf.Pow(r * 2.2f, 2f)) * 0.25f + swirl * wisp * 0.22f;
                    float val = Mathf.Clamp01(edge * (0.54f + coreVeins));
                    px[y * s + x] = val > 0.004f ? new Color(val, val, val, val) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateVortexTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                for (int x = 0; x < s; x++)
                {
                    float nx = (x - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    if (r > 0.96f) { px[y * s + x] = Color.clear; continue; }
                    float ang = Mathf.Atan2(ny, nx);
                    float spiralA = 0.56f + 0.44f * Mathf.Sin(ang * 5f + r * 16f);
                    float spiralB = 0.62f + 0.38f * Mathf.Cos(ang * 3f - r * 11f);
                    float edge = Mathf.Clamp01(1f - SmoothEdge(0.68f, 0.96f, r));
                    float ring = Mathf.Exp(-Mathf.Pow((r - 0.76f) * 9f, 2f)) * 0.58f;
                    // 中心挖空：叠加金光只走中外圈旋臂，让下层 Alpha 暗核在圆心露出深渊感
                    float hollow = SmoothEdge(0.10f, 0.46f, r);
                    float val = Mathf.Clamp01((Mathf.Pow(Mathf.Clamp01(1f - r), 1.2f) * spiralA * spiralB * 0.88f * hollow + ring) * edge);
                    px[y * s + x] = val > 0.004f ? new Color(val, val, val, val) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        /// <summary>512×512 高精哥特刻度星环（中心留空配高空暗渊裂隙）。</summary>
        static Texture2D CreatePortalRuneRingTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "PortalRuneRing512" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                for (int x = 0; x < s; x++)
                {
                    float nx = (x - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    if (r > 0.96f || r < 0.54f) { px[y * s + x] = Color.clear; continue; }
                    float ang = Mathf.Atan2(ny, nx);
                    float outer = Mathf.Exp(-Mathf.Pow((r - 0.87f) * 56f, 2f));
                    float inner = Mathf.Exp(-Mathf.Pow((r - 0.72f) * 60f, 2f)) * 0.90f;
                    float ticks = (r > 0.73f && r < 0.86f) ? Mathf.Pow(Mathf.Clamp01(Mathf.Cos(ang * 24f)), 18f) * 0.82f : 0f;
                    float pips = (r > 0.74f && r < 0.85f) ? Mathf.Pow(Mathf.Clamp01(Mathf.Cos(ang * 6f)), 32f) * 0.95f : 0f;
                    float edge = Mathf.Clamp01(1f - SmoothEdge(0.86f, 0.96f, r));
                    float val = Mathf.Clamp01(Mathf.Max(outer, Mathf.Max(inner, Mathf.Max(ticks, pips))) * edge);
                    px[y * s + x] = val > 0.004f ? new Color(val, val, val, val) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        /// <summary>512×512 精雕哥特召唤圣印纹理（用于地面展开圣印、巨神封禁环与龙息扫掠印记）。</summary>
        static Texture2D CreateImpactSealTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "MythicImpactSeal512" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                for (int x = 0; x < s; x++)
                {
                    float nx = (x - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    if (r > 0.96f) { px[y * s + x] = Color.clear; continue; }
                    float ang = Mathf.Atan2(ny, nx);
                    float outer = Mathf.Exp(-Mathf.Pow((r - 0.86f) * 52f, 2f));
                    float mid = Mathf.Exp(-Mathf.Pow((r - 0.73f) * 58f, 2f)) * 0.88f;
                    float petalR = 0.56f + 0.14f * Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 6f)), 1.6f);
                    float petals = Mathf.Exp(-Mathf.Pow((r - petalR) * 54f, 2f)) * 0.82f;
                    float inner = Mathf.Exp(-Mathf.Pow((r - 0.40f) * 54f, 2f)) * 0.72f;
                    float glyphs = (r > 0.74f && r < 0.85f) ? Mathf.Pow(Mathf.Clamp01(Mathf.Cos(ang * 20f)), 16f) * 0.78f : 0f;
                    float spokes = (r > 0.14f && r < 0.74f) ? Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 6f)), 28f) * 0.52f : 0f;
                    float edge = Mathf.Clamp01(1f - SmoothEdge(0.84f, 0.96f, r));
                    float halo = Mathf.Exp(-Mathf.Pow((r - 0.78f) * 8.5f, 2f)) * 0.18f;
                    float val = Mathf.Clamp01((Mathf.Max(outer, Mathf.Max(mid, Mathf.Max(petals, Mathf.Max(inner, Mathf.Max(glyphs, spokes))))) + halo) * edge);
                    px[y * s + x] = val > 0.004f ? new Color(val, val, val, val) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateFlareTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                for (int x = 0; x < s; x++)
                {
                    float nx = (x - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float core = Mathf.Pow(Mathf.Clamp01(1f - r), 2.6f);
                    float d1 = (nx + ny) * 0.7071f, d2 = (nx - ny) * 0.7071f;
                    float hRay = Mathf.Exp(-Mathf.Abs(ny) * 15f) * Mathf.Clamp01(1f - Mathf.Abs(nx));
                    float vRay = Mathf.Exp(-Mathf.Abs(nx) * 15f) * Mathf.Clamp01(1f - Mathf.Abs(ny));
                    float diag = (Mathf.Exp(-Mathf.Abs(d1) * 20f) + Mathf.Exp(-Mathf.Abs(d2) * 20f)) * Mathf.Clamp01(1f - r * 1.1f) * 0.58f;
                    float a = Mathf.Clamp01(core * 0.86f + (hRay + vRay) * 0.74f + diag);
                    px[y * s + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        float SampleTerrainLocalY(double simX, double simZ)
        {
            if (game && game.Battle?.Terrain != null)
                return (float)game.Battle.Terrain.Height(simX, simZ) * BoardMap.Yard;
            return 0.014f;
        }
    }
}
