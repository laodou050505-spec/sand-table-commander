using UnityEngine;

namespace WarTable.Game
{
    /// <summary>
    /// 时代的场景差异（11-11 用户：哥特和原来区别不大，场景至少地面要不一样）。
    /// 哥特时代：草地换成焦灰荒原（灰黑焦土 + 枯苔），干草换成锈红尘土，土路换成黑煤渣，河床偏冷灰；布景件整体压暗、偏冷。
    /// 用 MaterialPropertyBlock 改，不动共享材质；封面上切换时代时沙盘立刻跟着变。
    /// </summary>
    public class EraLook : MonoBehaviour
    {
        public Renderer terrain;
        /// <summary>中古秋日暖金奇幻主战场的新版手绘地表贴图（确保跨时代切回时完整还原）。</summary>
        public Texture2D autumnGrassTex, autumnDryTex, autumnRoadTex, autumnRockTex, autumnSandTex;
        /// <summary>12-08 战锤写实微缩地台（BoardLook.Grim）：写实植绒枯苔 / 枯草 / 车辙泥路 / 页岩 / 卵石河床（项目里原有的写实贴图）。</summary>
        public Texture2D grimGrassTex, grimDryTex, grimRoadTex, grimRockTex, grimSandTex;
        /// <summary>哥特时代的地表贴图（焦土），替换青草贴图。</summary>
        public Texture2D ashTex;
        /// <summary>未来时代的地表贴图（月尘），没有就先用焦土。</summary>
        public Texture2D moonTex;
        public Texture2D moonDry, moonRoad, moonSand;
        /// <summary>现代时代的地表贴图（11-13 用户：注意地面的样子）：夏末干草原 / 营地干土 / 碎石路（Tools/make_modern_ground.py）。</summary>
        public Texture2D modTex, modDry, modRoad;
        /// <summary>深空风格的地表贴图（11-13，样图 C）：小行星风化层 / 铁矿砂 / 钢甲板路（Tools/make_space_ground.py）。</summary>
        public Texture2D spcTex, spcDry, spcRoad;
        /// <summary>河水：未来时代调成偏青发亮的“冷却液渠”。</summary>
        public Renderer water;
        /// <summary>布景件（帐篷、房子、树…）：哥特时代压暗、偏冷。</summary>
        public Renderer[] props;
        /// <summary>按时代换材质（11-11 用户：哥特不一定还要红蓝，旗帜也要换）：帅旗、帐篷、三角旗等。下标对齐。</summary>
        public Renderer[] swapR; public Material[] swapMed, swapGoth, swapFut;   // swapFut：未来时代（11-12），空项退回中古
        public Material[] swapMod;   // 现代时代（11-13），空项退回中古
        public Material[] swapSpc;   // 深空风格（11-13），空项退回中古
        /// <summary>按时代换网格（王国圆帐的条纹是顶点色：哥特版另存一份换了色的网格）。</summary>
        public MeshFilter[] meshF; public Mesh[] meshMed, meshGoth, meshFut, meshMod;
        /// <summary>浮岛岩体、底部晶簇、瀑布、天穹、云海渲染器（随时代风格同步变幻，如深空熔岩浮空陨石岛）。</summary>
        public Renderer[] islandRocks, islandCrystals, waterfalls, clouds, siegeWalls;
        public GameObject[] satProps;
        public Renderer skyDome;
        EraOnly[] eraOnly;
        int applied = -1;
        bool appliedGrim;
        MaterialPropertyBlock mpb;

        // Loaded together on first use. Retain the original terrain for chapters
        // with their own soil, and for scenes missing the scan set.
        Texture2D meadow, meadowN, verge, vergeN, loam, loamN, track, trackSurface;

        void ApplyFieldGround()
        {
            if (!meadow)
            {
                Texture2D Load(string name) => Resources.Load<Texture2D>("FieldGround/" + name);
                meadow = Load("Meadow");
                meadowN = Load("MeadowNormal");
                verge = Load("Verge");
                vergeN = Load("VergeNormal");
                loam = Load("Loam");
                loamN = Load("LoamNormal");
                track = Load("Track");
                trackSurface = Load("TrackSurface");
            }
            if (!meadow || !meadowN || !verge || !vergeN || !loam || !loamN ||
                !track || !trackSurface) return;
            mpb.SetFloat("_ScanGround", 1f);
            mpb.SetTexture("_GrassTex", meadow);
            mpb.SetTexture("_GrassNorm", meadowN);
            mpb.SetTexture("_DryTex", verge);
            mpb.SetTexture("_DryNorm", vergeN);
            mpb.SetTexture("_DirtTex", loam);
            mpb.SetTexture("_DirtNorm", loamN);
            mpb.SetTexture("_TrackColor", track);
            mpb.SetTexture("_TrackSurface", trackSurface);
            mpb.SetColor("_GrassColor", new Color(.64f, .79f, .66f));
            mpb.SetColor("_GrassColor2", new Color(.79f, .84f, .65f));
            mpb.SetColor("_DryColor", new Color(.95f, 1.06f, 1.18f));
            mpb.SetColor("_DirtColor", new Color(.93f, .87f, .79f));
        }

        Vector4 expedition;
        public void SetExpedition(Vector4 stage)
        {
            if (expedition == stage) return;
            expedition = stage;
            applied = Settings.Era;
            appliedGrim = BoardLook.Grim;
            Apply(applied);
        }

        void Update()
        {
            if (Settings.Era == applied && BoardLook.Grim == appliedGrim) return;
            applied = Settings.Era;
            appliedGrim = BoardLook.Grim;
            Apply(applied);
        }

        /// <summary>写实画风下布景材质本身已经压暗压饱和，哥特时代的整体压暗只保留一半（否则发黑），冷色偏向保留。</summary>
        static Color GothTint(Color c) => BoardLook.Grim ? Color.Lerp(c, Color.white, 0.5f) : c;

#if UNITY_EDITOR
        public void PreviewEra(int era) => Apply(era);
#endif

        void Apply(int era)
        {
            bool gothic = era == 1, future = era == 3, modern = era == 2, space = era == 4;
            bool grim0 = era == 0 && BoardLook.Grim;   // 12-08：中古主战场 = 战锤写实微缩涂装地台
            // 按时代选择布景对应的地面阴影与环境遮蔽
            var blm = transform.root.GetComponentInChildren<BoardLightMap>(true);
            if (blm) blm.SetEra(era, expedition.x > 0.5f, expedition.y > 0.5f);
            mpb ??= new MaterialPropertyBlock();
            if (terrain)
            {
                mpb.Clear();
                mpb.SetFloat("_SurfaceEra", era);
                if (grim0)
                {
                    // 灰橄榄枯苔植绒 + 枯黄败草 + 深褐车辙湿泥路 + 冷青黑页岩 + 潮湿卵石河床（贴图本身写实，倍率只做压暗偏色）
                    if (grimGrassTex) mpb.SetTexture("_GrassTex", grimGrassTex);
                    if (grimDryTex) mpb.SetTexture("_DryTex", grimDryTex);
                    if (grimRoadTex) mpb.SetTexture("_DirtTex", grimRoadTex);
                    if (grimRockTex) mpb.SetTexture("_RockTex", grimRockTex);
                    if (grimSandTex) mpb.SetTexture("_SandTex", grimSandTex);
                    mpb.SetColor("_GrassColor", new Color(0.62f, 0.62f, 0.54f));
                    mpb.SetColor("_GrassColor2", new Color(0.70f, 0.63f, 0.52f));
                    mpb.SetColor("_DryColor", new Color(0.52f, 0.48f, 0.42f));
                    mpb.SetColor("_DirtColor", new Color(0.55f, 0.49f, 0.45f));
                    mpb.SetColor("_RockColor", new Color(0.70f, 0.76f, 0.80f));
                    mpb.SetColor("_SandColor", new Color(0.60f, 0.58f, 0.56f));
                    if (expedition.x <= 1f) ApplyFieldGround();
                }
                else if (era == 0)
                {
                    // 阴面偏冷，草尖与田埂保留干草本色。
                    if (autumnGrassTex) mpb.SetTexture("_GrassTex", autumnGrassTex);
                    if (autumnDryTex) mpb.SetTexture("_DryTex", autumnDryTex);
                    if (autumnRoadTex) mpb.SetTexture("_DirtTex", autumnRoadTex);
                    if (autumnRockTex) mpb.SetTexture("_RockTex", autumnRockTex);
                    if (autumnSandTex) mpb.SetTexture("_SandTex", autumnSandTex);
                    mpb.SetColor("_GrassColor", new Color(0.60f, 0.74f, 0.70f));
                    mpb.SetColor("_GrassColor2", new Color(0.73f, 0.77f, 0.65f));
                    mpb.SetColor("_DryColor", new Color(0.81f, 0.73f, 0.64f));
                    mpb.SetColor("_DirtColor", new Color(0.92f, 0.88f, 0.82f));
                    mpb.SetColor("_RockColor", new Color(0.90f, 0.92f, 0.98f));
                    mpb.SetColor("_SandColor", new Color(0.94f, 0.90f, 0.82f));
                }
                if (gothic)
                {
                    if (ashTex) mpb.SetTexture("_GrassTex", ashTex);
                    mpb.SetColor("_GrassColor", new Color(0.95f, 1.04f, 1.12f));   // 焦土贴图本身很暗，提亮
                    mpb.SetColor("_GrassColor2", new Color(0.96f, 0.98f, 1.03f));
                    mpb.SetColor("_DryColor", new Color(0.57f, 0.48f, 0.45f));     // 锈红尘土
                    mpb.SetColor("_DirtColor", new Color(0.44f, 0.47f, 0.52f));   // 煤渣路
                    mpb.SetColor("_SandColor", new Color(0.62f, 0.64f, 0.68f));
                    mpb.SetColor("_RockColor", new Color(0.62f, 0.6f, 0.6f));
                }
                if (future)
                {
                    // 未来（样图 A：月面基地）。11-12 用户：第一版地面（焦土换色成灰颗粒、路还是土路）不好看 →
                    // 整套换贴图（Tools/make_future_ground.py）：月壤（带小陨石坑）/ 玄武岩碎屑 / 六边形地砖路 / 冷灰碎石；
                    // 贴图自己带颜色，各层倍率在 1 左右（第一版 1.5 过曝成雪地）
                    if (moonTex) mpb.SetTexture("_GrassTex", moonTex);
                    if (moonDry) mpb.SetTexture("_DryTex", moonDry);
                    if (moonRoad) mpb.SetTexture("_DirtTex", moonRoad);
                    if (moonSand) mpb.SetTexture("_SandTex", moonSand);
                    // 12-18：进一步压深冷蓝星尘月壤深度，让白甲光棱军团与地面拉开清晰明暗层次
                    mpb.SetColor("_GrassColor", new Color(0.52f, 0.55f, 0.64f));
                    mpb.SetColor("_GrassColor2", new Color(0.42f, 0.45f, 0.54f));
                    mpb.SetColor("_DryColor", new Color(0.70f, 0.74f, 0.82f));
                    mpb.SetColor("_DirtColor", moonRoad ? new Color(0.62f, 0.66f, 0.76f) : new Color(0.28f, 0.30f, 0.38f));
                    mpb.SetColor("_SandColor", new Color(0.58f, 0.63f, 0.72f));
                    mpb.SetColor("_RockColor", new Color(0.40f, 0.43f, 0.52f));
                }
                if (modern)
                {
                    // 现代（样图 A：夏末干草原 + 碎石土路）
                    if (modTex) mpb.SetTexture("_GrassTex", modTex);
                    if (modDry) mpb.SetTexture("_DryTex", modDry);
                    if (modRoad) mpb.SetTexture("_DirtTex", modRoad);
                    // 12-18：消除 Era 2 地面偏白发粉感，沉稳压暗 1.5 档注入野战橄榄草沙层次
                    mpb.SetColor("_GrassColor", new Color(0.56f, 0.64f, 0.50f));
                    mpb.SetColor("_GrassColor2", new Color(0.68f, 0.66f, 0.48f));
                    mpb.SetColor("_DryColor", new Color(0.62f, 0.60f, 0.50f));
                    mpb.SetColor("_DirtColor", new Color(0.58f, 0.55f, 0.50f));
                    mpb.SetColor("_RockColor", new Color(0.66f, 0.66f, 0.64f));
                }
                if (space)
                {
                    // 深空（样图 C：小行星）：青草 → 炭灰风化层（带小撞击坑），干草 → 锈橙铁矿砂，土路 → 钢甲板路，河床 / 岩石压成冷深灰。
                    // 地面比未来的月壤暗一档（未来 ≈ 中灰），钢蓝白甲和焦红甲都衬得出来；没出贴图时退回未来的月面贴图
                    if (spcTex || moonTex) mpb.SetTexture("_GrassTex", spcTex ? spcTex : moonTex);
                    if (spcDry || moonDry) mpb.SetTexture("_DryTex", spcDry ? spcDry : moonDry);
                    if (spcRoad || moonRoad) mpb.SetTexture("_DirtTex", spcRoad ? spcRoad : moonRoad);
                    if (moonSand) mpb.SetTexture("_SandTex", moonSand);
                    // 进对局看：钢蓝白甲的我军站在冷灰地面上不显眼（同色相）→ 地面再压暗一档、偏暖褐，冷色的甲和暖色的地分开
                    mpb.SetColor("_GrassColor", new Color(0.66f, 0.62f, 0.59f));
                    mpb.SetColor("_GrassColor2", new Color(0.6f, 0.53f, 0.48f));
                    mpb.SetColor("_DryColor", new Color(0.9f, 0.86f, 0.84f));
                    mpb.SetColor("_DirtColor", new Color(0.6f, 0.63f, 0.7f));   // 甲板路要比风化层暗一档，不然两者一样亮、路看不出来
                    mpb.SetColor("_SandColor", new Color(0.62f, 0.56f, 0.52f));
                    mpb.SetColor("_RockColor", new Color(0.42f, 0.42f, 0.46f));
                }
                mpb.SetVector("_Expedition", expedition);
                // A common road, riverbed and stone keep the campaign grounded in the same world.
                if (expedition.x == 2)
                {
                    if (ashTex) mpb.SetTexture("_GrassTex", ashTex);
                    mpb.SetColor("_GrassColor", new Color(0.77f, 0.87f, 0.88f));
                    mpb.SetColor("_GrassColor2", new Color(0.69f, 0.77f, 0.79f));
                    mpb.SetColor("_DryColor", new Color(0.44f, 0.48f, 0.45f));
                    mpb.SetColor("_DirtColor", new Color(0.47f, 0.47f, 0.48f));
                }
                if (expedition.x == 3)
                {
                    if (spcDry) mpb.SetTexture("_DryTex", spcDry);
                    if (modTex) mpb.SetTexture("_GrassTex", modTex);
                    mpb.SetColor("_GrassColor", new Color(0.52f, 0.47f, 0.44f));
                    mpb.SetColor("_GrassColor2", new Color(0.49f, 0.52f, 0.51f));
                    mpb.SetColor("_DryColor", new Color(0.55f, 0.49f, 0.43f));
                    mpb.SetColor("_DirtColor", new Color(0.48f, 0.41f, 0.39f));
                }
                terrain.SetPropertyBlock(mpb);
                if (Application.isPlaying && (Application.platform == RuntimePlatform.Android || XR.MRInput.Sim))
                {
                    if (!terrain.TryGetComponent<TableSurface>(out var cache))
                        cache = terrain.gameObject.AddComponent<TableSurface>();
                    cache.Refresh(terrain);
                }
                var ridge = terrain.transform.Find("Landscape/TerrainRidge_" + era);
                if (ridge && ridge.TryGetComponent<MeshRenderer>(out var surface))
                    surface.SetPropertyBlock(mpb);
                var gorge = terrain.transform.Find("Landscape/TerrainRidge_Riverbank");
                if (gorge && gorge.TryGetComponent<MeshRenderer>(out var rock))
                {
                    mpb.Clear();
                    mpb.SetFloat("_SurfaceEra",era);
                    rock.SetPropertyBlock(mpb);
                }
            }
            if (water)
            {
                mpb.Clear();
                mpb.SetFloat("_SurfaceEra", era);
                if (gothic || modern)
                {
                    mpb.SetColor("_ShallowColor", gothic ? new Color(0.26f, 0.27f, 0.30f, 0.8f) : new Color(0.36f, 0.36f, 0.24f, 0.68f));
                    mpb.SetColor("_DeepColor", gothic ? new Color(0.055f, 0.064f, 0.086f, 0.96f) : new Color(0.10f, 0.17f, 0.155f, 0.93f));
                    mpb.SetFloat("_RippleStrength", gothic ? 0.08f : 0.12f);
                }
                // 未来星尘：深邃星际冷蓝能量渠，去除高饱和亮青泳池水感
                if (future)
                {
                    mpb.SetColor("_ShallowColor", new Color(0.14f, 0.34f, 0.52f, 0.78f));
                    mpb.SetColor("_DeepColor", new Color(0.025f, 0.085f, 0.19f, 0.96f));
                    mpb.SetColor("_SkyColor", new Color(0.32f, 0.46f, 0.66f, 1f));
                    mpb.SetColor("_FoamColor", new Color(0.54f, 0.76f, 0.94f, 1f));
                }
                // 深空：河道 = 一道缓缓流动的熔渣（余烬矿帮的名字由来），暗橙红、不过曝
                else if (space) { mpb.SetColor("_ShallowColor", new Color(1f, 0.4f, 0.04f, 0.85f)); mpb.SetColor("_DeepColor", new Color(0.42f, 0.07f, 0.01f, 0.97f)); }
                else if (grim0)
                {
                    // 写实：浑浊深青黑微缩树脂水，天光与泡沫都收敛（去掉泳池青）
                    mpb.SetColor("_ShallowColor", new Color(0.19f, 0.24f, 0.23f, 0.62f));
                    mpb.SetColor("_DeepColor", new Color(0.035f, 0.062f, 0.068f, 0.95f));
                    mpb.SetColor("_SkyColor", new Color(0.40f, 0.44f, 0.48f, 1f));
                    mpb.SetColor("_FoamColor", new Color(0.52f, 0.52f, 0.48f, 1f));
                }
                else if (era == 0)
                {
                    // 秋日主战场：通透翡翠青碧水潭与暖白浪花泡沫
                    mpb.SetColor("_ShallowColor", new Color(0.22f, 0.78f, 0.72f, 0.45f));
                    mpb.SetColor("_DeepColor", new Color(0.05f, 0.36f, 0.42f, 0.90f));
                    mpb.SetColor("_SkyColor", new Color(0.84f, 0.94f, 1.0f, 1f));
                }
                water.SetPropertyBlock(mpb);
            }
            // 只属于某个时代的布景（哥特版教堂 / 排屋 / 钟楼 / 枯树和它们的中古原件）
            // 每次切换都重新找（只在换时代时跑一次）：缓存的话，编辑器里重摆布景后拿到的是已销毁的旧物体，什么都切不动
            eraOnly = (terrain && terrain.transform.parent ? terrain.transform.parent : transform).GetComponentsInChildren<EraOnly>(true);
            foreach (var e in eraOnly) if (e) e.gameObject.SetActive(e.ActiveIn(era));
            if (swapR != null)
                for (int i = 0; i < swapR.Length; i++)
                    if (swapR[i]) { var m = gothic ? swapGoth[i] : future && swapFut != null && i < swapFut.Length ? swapFut[i] : modern && swapMod != null && i < swapMod.Length ? swapMod[i] : space && swapSpc != null && i < swapSpc.Length ? swapSpc[i] : null; if (!m) m = swapMed[i]; if (m) swapR[i].sharedMaterial = m; }
            if (meshF != null)
                for (int i = 0; i < meshF.Length; i++)
                    if (meshF[i]) { var m = gothic ? meshGoth[i] : future && meshFut != null && i < meshFut.Length ? meshFut[i] : modern && meshMod != null && i < meshMod.Length ? meshMod[i] : null; if (!m) m = meshMed[i]; if (m) meshF[i].sharedMesh = m; }
            if (props != null)
                foreach (var r in props)
                {
                    if (!r) continue;
                    r.GetPropertyBlock(mpb); mpb.Clear();
                    if (gothic) mpb.SetColor("_WorldTint", GothTint(new Color(0.7f, 0.72f, 0.8f)));
                    else if (space && r.transform.parent && r.transform.parent.name.Contains("Bridge")) mpb.SetColor("_WorldTint", new Color(0.46f, 0.44f, 0.50f));
                    else if (future || space) mpb.SetColor("_WorldTint", new Color(0.86f, 0.9f, 1f));
                    r.SetPropertyBlock(mpb);
                }

            // 浮岛本体岩壁、魔晶、飞瀑、晴空天穹与云海按时代统一切换
            if (islandRocks != null)
                foreach (var r in islandRocks)
                {
                    if (!r) continue;
                    r.GetPropertyBlock(mpb); mpb.Clear();
                    if (space) mpb.SetColor("_WorldTint", new Color(0.56f, 0.32f, 0.40f));
                    else if (gothic) mpb.SetColor("_WorldTint", GothTint(new Color(0.68f, 0.70f, 0.78f)));
                    else if (future) mpb.SetColor("_WorldTint", new Color(0.84f, 0.88f, 1.0f));
                    r.SetPropertyBlock(mpb);
                }
            if (islandCrystals != null)
                foreach (var r in islandCrystals)
                {
                    if (!r) continue;
                    r.GetPropertyBlock(mpb); mpb.Clear();
                    if (space)
                    {
                        mpb.SetColor("_BaseColor", new Color(1.0f, 0.44f, 0.10f));
                        mpb.SetColor("_EmissionColor", new Color(0.95f, 0.28f, 0.04f));
                    }
                    else if (gothic)
                    {
                        mpb.SetColor("_BaseColor", new Color(0.76f, 0.34f, 0.88f));
                        mpb.SetColor("_EmissionColor", new Color(0.55f, 0.18f, 0.65f));
                    }
                    r.SetPropertyBlock(mpb);
                }
            if (waterfalls != null)
                foreach (var r in waterfalls)
                {
                    if (!r) continue;
                    r.GetPropertyBlock(mpb); mpb.Clear();
                    if (space)
                    {
                        mpb.SetColor("_ShallowColor", new Color(1.0f, 0.46f, 0.06f, 0.94f));
                        mpb.SetColor("_DeepColor", new Color(0.44f, 0.08f, 0.01f, 0.98f));
                        mpb.SetColor("_FoamColor", new Color(1.0f, 0.82f, 0.26f, 1f));
                        mpb.SetFloat("_Emissive", 0.85f);
                    }
                    else if (future)
                    {
                        mpb.SetColor("_ShallowColor", new Color(0.42f, 0.92f, 1.0f, 0.86f));
                        mpb.SetColor("_DeepColor", new Color(0.06f, 0.44f, 0.65f, 0.95f));
                        mpb.SetFloat("_Emissive", 0.35f);
                    }
                    else if (grim0)
                    {
                        mpb.SetColor("_ShallowColor", new Color(0.34f, 0.40f, 0.40f, 0.86f));
                        mpb.SetColor("_DeepColor", new Color(0.07f, 0.11f, 0.12f, 0.95f));
                        mpb.SetColor("_FoamColor", new Color(0.70f, 0.70f, 0.66f, 1f));
                        mpb.SetFloat("_Emissive", 0f);
                    }
                    r.SetPropertyBlock(mpb);
                }
            if (skyDome)
            {
                mpb.Clear();
                if (BoardLook.Grim && era < 3)
                {
                    mpb.SetFloat("_DistantHills", modern ? 0.30f : 0.44f);
                    mpb.SetFloat("_UseEnvSky", gothic ? 0.40f : 0.68f);
                }
                if (space || future)
                {
                    mpb.SetFloat("_StarField", space ? 1f : 0.48f);
                    mpb.SetFloat("_CloudOpacity", 0f);
                }
                if (space)
                {
                    mpb.SetColor("_ZenithColor", new Color(0.04f, 0.05f, 0.12f));
                    mpb.SetColor("_MidColor", new Color(0.09f, 0.10f, 0.22f));
                    mpb.SetColor("_HorizonColor", new Color(0.22f, 0.15f, 0.26f));
                    mpb.SetColor("_LowerColor", new Color(0.05f, 0.06f, 0.13f));
                    mpb.SetColor("_SunColor", new Color(0.90f, 0.46f, 0.22f));
                }
                else if (future)
                {
                    mpb.SetColor("_ZenithColor", new Color(0.018f, 0.026f, 0.055f));
                    mpb.SetColor("_MidColor", new Color(0.07f, 0.105f, 0.16f));
                    mpb.SetColor("_HorizonColor", new Color(0.21f, 0.28f, 0.36f));
                    mpb.SetColor("_LowerColor", new Color(0.06f, 0.09f, 0.14f));
                }
                else if (modern && BoardLook.Grim)
                {
                    mpb.SetColor("_HorizonColor", new Color(0.72f, 0.68f, 0.57f));
                    mpb.SetColor("_LowerColor", new Color(0.34f, 0.36f, 0.35f));
                }
                else if (grim0)
                {
                    // 写实：阴沉的战场天色（只在桌面预览 / 编辑器里看得到，MR 是透视）

                    mpb.SetColor("_ZenithColor", new Color(0.19f, 0.22f, 0.26f));
                    mpb.SetColor("_MidColor", new Color(0.36f, 0.38f, 0.40f));
                    mpb.SetColor("_HorizonColor", new Color(0.56f, 0.53f, 0.49f));
                    mpb.SetColor("_LowerColor", new Color(0.20f, 0.20f, 0.21f));
                    mpb.SetColor("_SunColor", new Color(0.92f, 0.80f, 0.60f));
                }
                else if (gothic)
                {
                    mpb.SetColor("_ZenithColor", new Color(0.16f, 0.20f, 0.32f));
                    mpb.SetColor("_MidColor", new Color(0.32f, 0.36f, 0.48f));
                    mpb.SetColor("_HorizonColor", new Color(0.58f, 0.56f, 0.60f));
                    mpb.SetColor("_LowerColor", new Color(0.165f, 0.18f, 0.22f));
                }
                skyDome.SetPropertyBlock(mpb);
            }
            if (clouds != null)
                foreach (var r in clouds)
                {
                    if (!r) continue;
                    r.GetPropertyBlock(mpb); mpb.Clear();
                    if (space) mpb.SetColor("_WorldTint", new Color(0.24f, 0.20f, 0.36f));
                    else if (gothic) mpb.SetColor("_WorldTint", new Color(0.58f, 0.60f, 0.68f));
                    r.SetPropertyBlock(mpb);
                }
            if (siegeWalls != null)
                foreach (var r in siegeWalls)
                {
                    if (!r) continue;
                    r.GetPropertyBlock(mpb); mpb.Clear();
                    string mname = r.sharedMaterial ? r.sharedMaterial.name : "";
                    if (space)
                    {
                        if (mname.Contains("Bush"))
                        {
                            mpb.SetColor("_BaseColor", new Color(0.14f, 0.60f, 0.72f));
                            mpb.SetColor("_ShadowColor", new Color(0.06f, 0.22f, 0.36f));
                            mpb.SetColor("_EmissionColor", new Color(0.05f, 0.30f, 0.42f));
                        }
                        else if (mname.Contains("Rock"))
                        {
                            mpb.SetColor("_BaseColor", new Color(0.30f, 0.34f, 0.44f));
                            mpb.SetColor("_ShadowColor", new Color(0.12f, 0.14f, 0.22f));
                        }
                        else if (mname.Contains("SiegeRoof") || mname.Contains("SiegeBanner") || mname.Contains("BlueRoof"))
                        {
                            mpb.SetColor("_BaseColor", new Color(0.18f, 0.34f, 0.58f));
                            mpb.SetColor("_ShadowColor", new Color(0.08f, 0.14f, 0.28f));
                            mpb.SetColor("_EmissionColor", new Color(0.10f, 0.40f, 0.64f));
                        }
                        else if (mname.Contains("RedRoof"))
                        {
                            mpb.SetColor("_BaseColor", new Color(0.56f, 0.18f, 0.26f));
                            mpb.SetColor("_ShadowColor", new Color(0.22f, 0.08f, 0.14f));
                            mpb.SetColor("_EmissionColor", new Color(0.36f, 0.08f, 0.14f));
                        }
                        else if (mname.Contains("SiegeWood") || mname.Contains("MobaWood") || mname.Contains("DrumSkin") || mname.Contains("AltarBanner"))
                        {
                            mpb.SetColor("_BaseColor", new Color(0.32f, 0.36f, 0.44f));
                            mpb.SetColor("_ShadowColor", new Color(0.14f, 0.16f, 0.24f));
                        }
                        else if (mname.Contains("MobaIron") || mname.Contains("Kingdom_Gatehouse") || mname.Contains("Clan_Stronghold"))
                        {
                            mpb.SetColor("_BaseColor", new Color(0.50f, 0.56f, 0.68f));
                            mpb.SetColor("_ShadowColor", new Color(0.18f, 0.22f, 0.34f));
                        }
                        else if (mname.Contains("Stone") || mname.Contains("Deck") || mname.Contains("Trim"))
                        {
                            var spaceWallTex = spcRoad ? spcRoad : moonRoad;
                            mpb.SetFloat("_BumpScale", 0f);
                            mpb.SetFloat("_Gloss", 0.54f);
                            if (spaceWallTex) mpb.SetTexture("_BaseMap", spaceWallTex);
                            mpb.SetColor("_BaseColor", new Color(0.68f, 0.74f, 0.84f));
                            mpb.SetColor("_ShadowColor", new Color(0.24f, 0.28f, 0.40f));
                        }
                        else
                        {
                            mpb.SetColor("_WorldTint", new Color(0.46f, 0.54f, 0.66f));
                        }
                    }
                    else if (future && moonRoad && (mname.Contains("Stone") || mname.Contains("Deck") || mname.Contains("Trim")))
                    {
                        mpb.SetTexture("_BaseMap", moonRoad);
                        mpb.SetColor("_BaseColor", new Color(0.72f, 0.83f, 0.96f));
                        mpb.SetFloat("_BumpScale", 0f);
                        mpb.SetFloat("_Gloss", 0.38f);
                    }
                    else if (modern && (mname.Contains("Stone") || mname.Contains("Deck")))
                    {
                        mpb.SetColor("_WorldTint", new Color(0.86f, 0.86f, 0.76f));
                        mpb.SetFloat("_Desat", 0.65f);
                        mpb.SetFloat("_Gloss", 0.05f);
                    }
                    else if (gothic) mpb.SetColor("_WorldTint", GothTint(new Color(0.62f, 0.64f, 0.72f)));
                    else if (future) mpb.SetColor("_WorldTint", new Color(0.86f, 0.90f, 1.0f));
                    r.SetPropertyBlock(mpb);
                }
            if (satProps != null)
                foreach (var g in satProps)
                    if (g) g.SetActive(!(future || space));
        }
    }
}
