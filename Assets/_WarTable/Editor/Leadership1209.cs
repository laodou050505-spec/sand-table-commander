using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 12-09 领导反馈一次性重建（可反复运行）：
    ///   1. 布景按 PropBuilder.Compose 重新构图（12-10 按用户圈的示范改成 6 处小景：大件压阵、中件紧围、小件外散、碎石朝战场拖尾，其余空出来）；
    ///   2. 地形网格原地重算高度（布景脚下的平台跟着新位置走；网格资源和场景引用不变，不用整块重搭沙盘）；
    ///   3. 草簇重撒（边缘减量）；
    ///   4. 重新套战锤写实涂装（GrimDioramaOverhaul.ApplyAll：重建布景后被替换掉的显隐引用要重连）；
    ///   5. 烘焙地面光影（BoardLightBaker）。
    /// 批处理：-executeMethod WarTable.EditorTools.Leadership1209.Run
    /// </summary>
    public static class Leadership1209
    {
        const string ScenePath = "Assets/_WarTable/Scenes/Board.unity";

        [MenuItem("WarTable/海外风格工具/12-09 布景构图 + 地形 + 烘焙光影")]
        public static void Run()
        {
            AssetDatabase.Refresh();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var board = GameObject.Find(BoardBuilder.Root);
            if (!board) { Debug.LogError("[1209] 找不到沙盘根节点"); return; }

            // 1 + 2：地形按新布局与自然丘陵重算，同步重建精简后的 MOBA 墙塔草与静态兵阵高度
            BoardMap.Pads = PropBuilder.ComputePads();
            RegenTerrain(board.transform);
            MobaArenaBuilder.Build(board.transform);
            ArmyPreview.Build();
            // 布景（PropBuilder.Build 自己只删除重建 Props，并重建 Ambient 飞鸟 / 粒子）
            PropBuilder.Build();
            // 3：草簇
            var oldScatter = board.transform.Find("Scatter");
            if (oldScatter) Object.DestroyImmediate(oldScatter.gameObject);
            BoardMap.Pads = PropBuilder.ComputePads();
            ScatterBuilder.Build(board.transform);
            EditorSceneManager.MarkSceneDirty(board.scene);
            EditorSceneManager.SaveScene(board.scene);

            // 4：写实涂装（会重新打开并保存场景）
            GrimDioramaOverhaul.ApplyAll();

            // 5：烘焙
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            board = GameObject.Find(BoardBuilder.Root);
            BoardLightBaker.Bake(board.transform);
            // 6：重新装配玩法（布景重建后 EraLook.props / WarGame.fieldStandards 引用的是旧物件；打包时 WTBuild 也会跑这一步）
            GameSetup.Setup();
            EditorSceneManager.MarkSceneDirty(board.scene);
            EditorSceneManager.SaveScene(board.scene);
            Debug.Log("[1209] 布景构图 + 地形 + 草簇 + 写实涂装 + 烘焙光影 完成");
        }

        /// <summary>12-09 对照近景：风车、四边布景带、飞鸟（WT_SHOT_DIR，默认 /tmp/wt_1209_shots）。不保存场景。</summary>
        public static void Shots()
        {
            string dir = System.Environment.GetEnvironmentVariable("WT_SHOT_DIR");
            if (string.IsNullOrEmpty(dir)) dir = "/tmp/wt_1209_shots";
            System.IO.Directory.CreateDirectory(dir);
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var board = GameObject.Find(BoardBuilder.Root).transform;
            // 只留沙盘、主光、天空（封面、巨型机甲、战役地图卷轴都挂在沙盘上空，挡镜头）
            foreach (var r in board.gameObject.scene.GetRootGameObjects())
                if (r.transform != board && r.name != "Sun" && r.name != BoardBuilder.Preview) { Debug.Log($"[1209-dbg] 藏起根节点 {r.name}"); r.SetActive(false); }
            var prev = GameObject.Find(BoardBuilder.Preview);
            if (prev) foreach (Transform c in prev.transform) if (c.GetComponentInChildren<Renderer>(true) && !c.name.Contains("Sky")) c.gameObject.SetActive(false);
            var look = board.GetComponent<BoardLook>(); if (look) look.Apply();
            var era = board.GetComponentInChildren<WarTable.Game.EraLook>(true);
            var apply = typeof(WarTable.Game.EraLook).GetMethod("Apply", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            WarTable.Settings.EraOverride = -1; WarTable.Settings.Era = 0;
            if (era && apply != null) apply.Invoke(era, new object[] { 0 });
            var blm = board.GetComponent<BoardLightMap>(); if (blm) blm.Push();
            Vector3 L(float x, float y, float z) => board.TransformPoint(new Vector3(x, y, z) * BoardMap.Yard);
            var bg = new Color(0.36f, 0.36f, 0.38f);
            float H(float x, float z) => BoardMap.Height(x, z);
            // 临时摆放战争机器（帝国重型蒸汽坦克）供全景与特写抓图，不保存进场景
            GameObject previewTankHolder = null;
            var tankPf = AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/Imperial_SteamTank.prefab");
            if (tankPf)
            {
                previewTankHolder = new GameObject("__TmpSteamTankShot");
                var st = previewTankHolder.AddComponent<WarTable.Game.SteamTankController>();
                st.ForcePreviewPose(board, tankPf);
                float gyT = H(-5.5f, 34.0f);
                WTCapture.Shot($"{dir}/g_steam_tank_close.png", L(-12.5f, gyT + 6.8f, 22.0f), L(-5.5f, gyT + 2.4f, 34.0f), 42f, 1600, 1000, bg);
                WTCapture.Shot($"{dir}/g_steam_tank_side.png", L(5.5f, gyT + 3.8f, 31.5f), L(-5.5f, gyT + 2.2f, 34.0f), 40f, 1600, 1000, bg);
            }
            // 风车
            WTCapture.Shot($"{dir}/a_windmill.png", L(-52f, H(-71f, 45f) + 16f, 30f), L(-71f, H(-71f, 45f) + 4f, 45f), 40f, 1600, 1000, bg);
            WTCapture.Shot($"{dir}/a_windmill_side.png", L(-60f, H(-71f, 45f) + 9f, 62f), L(-71f, H(-71f, 45f) + 4f, 45f), 44f, 1600, 1000, bg);
            WTCapture.Shot($"{dir}/a_windmill_back.png", L(-86f, H(-71f, 45f) + 12f, 60f), L(-71f, H(-71f, 45f) + 4f, 45f), 44f, 1600, 1000, bg);   // 12-10 背面叶片（单面帆布）
            // 四边布景带（从场内斜俯看出去）
            WTCapture.Shot($"{dir}/b_edge_near.png", L(0f, 34f, 20f), L(0f, 0f, 60f), 62f, 1600, 1000, bg);
            WTCapture.Shot($"{dir}/b_edge_far.png", L(0f, 34f, -20f), L(0f, 0f, -60f), 62f, 1600, 1000, bg);
            WTCapture.Shot($"{dir}/b_edge_left.png", L(30f, 34f, 0f), L(68f, 0f, 0f), 62f, 1600, 1000, bg);
            WTCapture.Shot($"{dir}/b_edge_right.png", L(-30f, 34f, 0f), L(-68f, 0f, 0f), 62f, 1600, 1000, bg);
            // 12-10：整盘俯视 + 每处小景近看（和用户圈的示范图对照：大中小、松紧、拖尾）
            WTCapture.Shot($"{dir}/d_overview.png", L(0f, 150f, 70f), L(0f, 0f, -4f), 62f, 1800, 1100, bg);
            var _ = PropBuilder.Layout;   // 让构图跑一遍，Vignettes 才有数据
            int vi = 0;
            foreach (var v in PropBuilder.Vignettes)
            {
                var inward = new Vector2(-v.x, -v.y).normalized;
                float gy = H(v.x, v.y);
                WTCapture.Shot($"{dir}/e_vig{vi}.png", L(v.x + inward.x * 20f, gy + 15f, v.y + inward.y * 20f), L(v.x + inward.x * 2f, gy + 1.5f, v.y + inward.y * 2f), 48f, 1600, 1000, bg);
                vi++;
            }
            // 深空风格：岩丘上的坠毁舰体、村口那一组（12-10 修过悬空 / 重叠）
            if (era && apply != null)
            {
                WarTable.Settings.EraOverride = 4; apply.Invoke(era, new object[] { 4 });
                WTCapture.Shot($"{dir}/f_space_wreck.png", L(-52f, H(-68.5f, -48.5f) + 10f, -36f), L(-68.5f, H(-68.5f, -48.5f) + 1f, -48.5f), 44f, 1600, 1000, bg);
                WTCapture.Shot($"{dir}/f_space_chapel.png", L(-56f, 14f, 6f), L(-73f, 1f, -1f), 46f, 1600, 1000, bg);
                WarTable.Settings.EraOverride = -1; apply.Invoke(era, new object[] { 0 });
            }
            // 飞鸟：跑一遍 Start + 几帧 Update，镜头对准一只
            var flocks = board.GetComponentsInChildren<BirdFlock>(true);
            var start = typeof(BirdFlock).GetMethod("Start", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var upd = typeof(BirdFlock).GetMethod("Update", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            foreach (var f in flocks) { if (!f.gameObject.activeInHierarchy) continue; start?.Invoke(f, null); for (int k = 0; k < 3; k++) upd?.Invoke(f, null); }
            var bird = flocks.Length > 0 && flocks[0].transform.childCount > 0 ? flocks[0].transform.GetChild(0) : null;
            if (bird)
            {
                var bp = bird.position;
                WTCapture.Shot($"{dir}/c_bird_close.png", bp + board.TransformDirection(new Vector3(0.03f, 0.015f, 0.05f)), bp, 40f, 1600, 1000, bg);
                WTCapture.Shot($"{dir}/c_birds_mid.png", bp + board.TransformDirection(new Vector3(0.12f, 0.06f, 0.22f)), bp - board.up * 0.06f, 50f, 1600, 1000, bg);
            }
            var tmpTankNode = board.Find("WarMachine_ImperialSteamTank");
            if (tmpTankNode) Object.DestroyImmediate(tmpTankNode.gameObject);
            if (previewTankHolder) Object.DestroyImmediate(previewTankHolder);
            Debug.Log($"[1209] 近景对照图 → {dir}（飞鸟群 {flocks.Length}）");
        }

        /// <summary>穿模巡检（批处理用：先打开场景，PropBuilder.ClipAuditMenu 自己不开场景）。</summary>
        public static void Audit()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            // WT_NO_COMPOSE=1：关掉构图、按原摆放表重摆一遍再巡检 = 改动前的基线（不存盘）
            if (System.Environment.GetEnvironmentVariable("WT_NO_COMPOSE") == "1")
            {
                PropBuilder.ComposeEnabled = false;
                BoardMap.Pads = PropBuilder.ComputePads();
                PropBuilder.Build();
            }
            string rep = PropBuilder.ClipAudit();
            Debug.Log("[1209-巡检] " + (string.IsNullOrWhiteSpace(rep) ? "全部通过（没有穿模 / 出框 / 压河压路）" : "\n" + rep));
        }

        /// <summary>只重新装配玩法并保存（布景重建之后）。</summary>
        public static void Rewire()
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            GameSetup.Setup();
            var board = GameObject.Find(BoardBuilder.Root);
            EditorSceneManager.MarkSceneDirty(board.scene);
            EditorSceneManager.SaveScene(board.scene);
            Debug.Log("[1209] 玩法重新装配完成");
        }

        /// <summary>地形网格（规则网格，见 BoardBuilder.BuildTerrain）原地重算顶点高度 / 法线 / 地表权重，碰撞体同步。</summary>
        static void RegenTerrain(Transform board)
        {
            var t = board.Find("Terrain");
            var mf = t ? t.GetComponent<MeshFilter>() : null;
            var mesh = mf ? mf.sharedMesh : null;
            if (!mesh) { Debug.LogWarning("[1209] 没找到地形网格，跳过"); return; }
            int N = (int)typeof(BoardBuilder).GetField("N", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static).GetRawConstantValue();
            float HX = BoardMap.HalfX, HZ = BoardMap.HalfZ, Y = BoardMap.Yard;
            int NX = Mathf.RoundToInt(N * HX / HZ), NZ = N;
            if (mesh.vertexCount != (NX + 1) * (NZ + 1)) { Debug.LogWarning($"[1209] 地形顶点数对不上（{mesh.vertexCount}），跳过"); return; }
            var v = new Vector3[mesh.vertexCount];
            var nrm = new Vector3[v.Length];
            var col = new Color[v.Length];
            float step = 2 * HZ / NZ, e = step * 0.5f;
            for (int j = 0; j <= NZ; j++)
                for (int i = 0; i <= NX; i++)
                {
                    float x = -HX + i * step, z = -HZ + j * step;
                    int k = j * (NX + 1) + i;
                    v[k] = new Vector3(x, BoardMap.Height(x, z), z) * Y;
                    float hx = BoardMap.Height(x + e, z) - BoardMap.Height(x - e, z), hz = BoardMap.Height(x, z + e) - BoardMap.Height(x, z - e);
                    nrm[k] = new Vector3(-hx, 2 * e, -hz).normalized;
                    col[k] = BoardMap.Weights(x, z, nrm[k]);
                }
            mesh.vertices = v; mesh.normals = nrm; mesh.colors = col;
            mesh.RecalculateBounds();
            EditorUtility.SetDirty(mesh);
            var mc = t.GetComponent<MeshCollider>();
            if (mc) { mc.sharedMesh = null; mc.sharedMesh = mesh; }
            AssetDatabase.SaveAssets();
            Debug.Log($"[1209] 地形网格按新布景平台重算：{v.Length} 顶点");
        }
    }

    /// <summary>
    /// 沙盘地面烘焙光影（见 Runtime/BoardLightMap）：逐像素从地面朝太阳打 5 条略散开的射线（软影）+ 12 条短半球射线（AO），
    /// 挡光物 = 中世纪时代显示中的静态网格（布景、城墙、主堡、树、石头、草丛、地形自身）；
    /// 不含草簇、水、烟火、飞鸟、兵，也不含 MOBA 里会被打掉 / 会转动的建筑（塔倒了不能留个影子在地上，它们本来就投实时阴影）。
    /// 射线只打临时碰撞体（专用层 30 地形 / 31 挡光物），不受场景里原有碰撞体影响。
    /// </summary>
    public static class BoardLightBaker
    {
        public const string TexPath = "Assets/_WarTable/Art/Generated/BoardLight.png";
        const int TerrainLayer = 30, CasterLayer = 31;
        const float SunLen = 0.9f, AoLen = 0.04f, Lift = 0.0008f, SunSpreadDeg = 3.8f;
        static readonly string[] Skip = { "Armies", "Preview", "Water", "River", "Scatter", "Ambient", "Bird", "Smoke", "Flame", "Fire", "Cloud", "Mist", "Foam", "Decal", "Ember", "Ash", "Leaves", "Spark", "Burst", "Glow", "Halo", "Ring", "Shadow", "Fx", "FX", "HpBar", "Label", "Sign", "Badge",
            "IntactGroup", "RubbleGroup", "StructHpBar", "BallistaTurret", "SupplyProps", "AltarBannerPivot", "Waterfall", "Fall" };

        [MenuItem("WarTable/海外风格工具/只烘焙沙盘地面光影")]
        public static void BakeMenu()
        {
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);
            var board = GameObject.Find(BoardBuilder.Root);
            if (!board) return;
            Bake(board.transform);
            EditorSceneManager.MarkSceneDirty(board.scene);
            EditorSceneManager.SaveScene(board.scene);
        }

        [MenuItem("WarTable/地形/烘焙五时代光影")]
        public static void BakeAll() => BakeEras(0);

        [MenuItem("WarTable/海外风格工具/烘焙哥特至深空地面光影")]
        public static void BakeOtherEras() => BakeEras(1);

        static void BakeEras(int first)
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);
            var board = GameObject.Find(BoardBuilder.Root).transform;
            var look = board.GetComponentInChildren<WarTable.Game.EraLook>(true);
            var original = Settings.Era;
            try
            {
                for (int era = first; era < Settings.Eras; era++)
                {
                    look.PreviewEra(era);
                    Bake(board, era);
                }
            }
            finally { look.PreviewEra(original); }
        }

        static bool Skipped(Transform t, Transform board, int era)
        {
            for (var c = t; c && c != board; c = c.parent)
            {
                foreach (var k in Skip) if (c.name.IndexOf(k, System.StringComparison.Ordinal) >= 0) return true;
                var eo = c.GetComponent<WarTable.Game.EraOnly>();
                if (eo && !eo.ActiveIn(era)) return true;
            }
            return false;
        }

        [MenuItem("WarTable/地形/烘焙征战野战与攻城光影")]
        public static void BakeCampaign()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);
            var board = GameObject.Find(BoardBuilder.Root).transform;
            var scenery = Object.FindAnyObjectByType<Campaign.CampaignScenery>(FindObjectsInactive.Include);
            var terrain = board.Find("Terrain").GetComponent<MeshFilter>();
            var arena = board.GetComponentInChildren<Game.MobaArenaView>(true).gameObject;
            var fort = board.Find("SiegeFortress").gameObject;
            var look = terrain.GetComponent<Game.EraLook>();
            var original = terrain.sharedMesh;
            bool arenaOn = arena.activeSelf, fortOn = fort.activeSelf;
            try
            {
                look.PreviewEra(0);
                arena.SetActive(false);
                fort.SetActive(false);
                terrain.sharedMesh = scenery.field;
                Bake(board, 0, "BoardLight_Field");
                terrain.sharedMesh = scenery.siege;
                fort.SetActive(true);
                Bake(board, 0, "BoardLight_Siege");
            }
            finally
            {
                terrain.sharedMesh = original;
                arena.SetActive(arenaOn);
                fort.SetActive(fortOn);
                look.PreviewEra(Settings.Era);
            }
        }

        public static void Bake(Transform board, int era = 0, string campaignMap = null)
        {
            int W = era == 0 ? 1024 : 768, H = W;
            string output = campaignMap != null ? $"Assets/_WarTable/Resources/{campaignMap}.png" : era == 0 ? TexPath : $"Assets/_WarTable/Resources/BoardLight_{era}.png";
            var sunGo = GameObject.Find("Sun");
            var sun = sunGo ? sunGo.GetComponent<Light>() : null;
            if (!sun) { Debug.LogError("[BoardLight] 没有主光 Sun"); return; }
            // 沙盘本地的“朝太阳”方向（主光跟着沙盘转，本地方向恒定）
            Vector3 toSun = -board.InverseTransformDirection(sun.transform.forward).normalized;

            // LOD 只取第 0 级（各级网格都是激活的，全拿会重复挡光、白白多算）
            var lodSkip = new HashSet<Renderer>();
            foreach (var lg in board.GetComponentsInChildren<LODGroup>(false))
            {
                var lods = lg.GetLODs();
                for (int li = 1; li < lods.Length; li++) foreach (var r in lods[li].renderers) if (r) lodSkip.Add(r);
            }
            var terrainTr = board.Find("Terrain");
            var tmp = new GameObject("__BoardLightColliders");
            int casters = 0;
            bool hitBack = Physics.queriesHitBackfaces;
            try
            {
                Physics.queriesHitBackfaces = false;
                foreach (var mr in board.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (!mr.enabled || !mr.gameObject.activeInHierarchy || lodSkip.Contains(mr)) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    if (!mf || !mf.sharedMesh || mf.sharedMesh.vertexCount < 3) continue;
                    bool isTerrain = mr.transform == terrainTr ||
                        (mr.transform.IsChildOf(terrainTr) && mf.sharedMesh.name.StartsWith("TerrainRidge_"));
                    if (!isTerrain && Skipped(mr.transform, board, era)) continue;
                    var mat = mr.sharedMaterial;
                    if (!isTerrain && mat && (mat.renderQueue >= 2450 && !mat.name.Contains("Bush") || mat.name.Contains("Tuft") || mat.name.Contains("Water"))) continue;   // 透明件、草片不挡光（草丛叶团是裁切材质，照样挡）
                    var go = new GameObject("c") { layer = isTerrain ? TerrainLayer : CasterLayer };
                    go.transform.SetParent(tmp.transform, false);
                    go.transform.SetPositionAndRotation(mr.transform.position, mr.transform.rotation);
                    go.transform.localScale = mr.transform.lossyScale;
                    go.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                    casters++;
                }
                Physics.SyncTransforms();
                int maskT = 1 << TerrainLayer, maskAll = maskT | (1 << CasterLayer);
                const QueryTriggerInteraction QI = QueryTriggerInteraction.Ignore;

                float Y = BoardMap.Yard, x0 = -BoardMap.HalfX, z0 = -BoardMap.HalfZ, sx = 2f * BoardMap.HalfX / W, sz = 2f * BoardMap.HalfZ / H;
                var sunL = new float[W * H];
                var aoL = new float[W * H];
            var bounce = new float[W * H];
                // 太阳射线：中心 + 四个微偏方向（太阳盘软边）
                var tan = Vector3.Cross(toSun, Vector3.up).normalized; var bit = Vector3.Cross(toSun, tan);
                float sp = Mathf.Tan(SunSpreadDeg * Mathf.Deg2Rad);
                var sunDirs = new[] { toSun, (toSun + tan * sp).normalized, (toSun - tan * sp).normalized, (toSun + bit * sp).normalized, (toSun - bit * sp).normalized };
                for (int k = 0; k < sunDirs.Length; k++) sunDirs[k] = board.TransformDirection(sunDirs[k]);
                // 12 个余弦分布半球方向（z 轴朝上，黄金角排布），按像素旋转打散
                const int HN = 12;
                var hemi = new Vector3[HN];
                for (int k = 0; k < HN; k++)
                {
                    float u1 = (k + 0.5f) / HN, phi = k * 2.39996f, r = Mathf.Sqrt(u1);
                    hemi[k] = new Vector3(r * Mathf.Cos(phi), r * Mathf.Sin(phi), Mathf.Sqrt(1f - u1));
                }
                var up = board.up; float top = 0.2f;
                var t0 = System.DateTime.Now;
                int noGround = 0;
                for (int j = 0; j < H; j++)
                {
                    if (j % 64 == 0) EditorUtility.DisplayProgressBar("烘焙沙盘光影", $"{j}/{H}", j / (float)H);
                    for (int i = 0; i < W; i++)
                    {
                        float x = x0 + (i + 0.5f) * sx, z = z0 + (j + 0.5f) * sz;
                        // 地面点：从上往下只打地形网格（和画面上的三角面完全一致）
                        var above = board.TransformPoint(new Vector3(x * Y, 0f, z * Y)) + up * top;
                        if (!Physics.Raycast(above, -up, out var g, top * 2f, maskT, QI)) { sunL[j * W + i] = 1f; aoL[j * W + i] = 1f; noGround++; continue; }
                        var n = g.normal;
                        var p = g.point + n * Lift;
                        int vis = 0;
                        foreach (var d in sunDirs)
                            if (!Physics.Raycast(p, d, SunLen, maskAll, QI)) vis++;
                        sunL[j * W + i] = vis / (float)sunDirs.Length;
                        var tx = Vector3.Cross(n, Mathf.Abs(Vector3.Dot(n, board.right)) < 0.9f ? board.right : board.forward).normalized; var ty = Vector3.Cross(n, tx);
                        float rot = (((i * 73856093) ^ (j * 19349663)) & 1023) / 1024f * 6.2832f, cr = Mathf.Cos(rot), srt = Mathf.Sin(rot);
                        float occ = 0f, indirect = 0f;
                        foreach (var hd in hemi)
                        {
                            float hx = hd.x * cr - hd.y * srt, hy = hd.x * srt + hd.y * cr;
                            var dl = tx * hx + ty * hy + n * hd.z;
                            if (!Physics.Raycast(p, dl, out var hit, 0.13f, maskAll, QI)) continue;
                            occ += Mathf.Max(0, 1f - hit.distance / AoLen);
                            // One diffuse bounce from nearby sun-facing surfaces.
                            float light = Vector3.Dot(hit.normal, sunDirs[0]);
                            if (light > 0 && !Physics.Raycast(hit.point + hit.normal * Lift, sunDirs[0], SunLen, maskAll, QI))
                                indirect += light * (1f - hit.distance / 0.13f);
                        }
                        aoL[j * W + i] = 1f - Mathf.Clamp01(occ / HN * 1.45f) * 0.54f;
                        bounce[j * W + i] = Mathf.Clamp01(4f * indirect / HN);
                    }
                }
                EditorUtility.ClearProgressBar();
                // [1 2 1] 模糊：受光 1 遍（保留影子边缘），AO 3 遍（去噪点）
                Blur(sunL, W, H);
                for (int pass = 0; pass < 3; pass++) { Blur(aoL, W, H); Blur(bounce, W, H); }
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false, true);
                var px = new Color32[W * H];
                for (int k = 0; k < px.Length; k++) px[k] = new Color32((byte)Mathf.RoundToInt(Mathf.Clamp01(sunL[k]) * 255), (byte)Mathf.RoundToInt(Mathf.Clamp01(aoL[k]) * 255), (byte)Mathf.RoundToInt(bounce[k] * 255), 255);
                tex.SetPixels32(px); tex.Apply();
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(output));
                System.IO.File.WriteAllBytes(output, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(output);
                var ti = (TextureImporter)AssetImporter.GetAtPath(output);
                ti.sRGBTexture = false; ti.mipmapEnabled = true; ti.wrapMode = TextureWrapMode.Clamp; ti.filterMode = FilterMode.Trilinear; ti.anisoLevel = 4;
                ti.textureCompression = TextureImporterCompression.Compressed; ti.maxTextureSize = 1024;
                var android = ti.GetPlatformTextureSettings("Android");
                android.overridden = true; android.maxTextureSize = 1024; android.format = TextureImporterFormat.ASTC_6x6;
                ti.SetPlatformTextureSettings(android);
                ti.SaveAndReimport();

                if (era == 0 && campaignMap == null)
                {
                    var blm = board.GetComponent<BoardLightMap>();
                    if (!blm) blm = board.gameObject.AddComponent<BoardLightMap>();
                    blm.map = AssetDatabase.LoadAssetAtPath<Texture2D>(output);
                    // 地形本地坐标 = 沙盘本地（米）
                    blm.rect = new Vector4(x0 * Y, z0 * Y, 1f / (2f * BoardMap.HalfX * Y), 1f / (2f * BoardMap.HalfZ * Y));
                    blm.Push();
                    EditorUtility.SetDirty(blm);
                }
                float avgSun = 0, avgAo = 0; foreach (var f in sunL) avgSun += f; foreach (var f in aoL) avgAo += f;
                Debug.Log($"[BoardLight] 烘焙完成 {W}×{H}，挡光网格 {casters} 个，没打到地面 {noGround} 像素，用时 {(System.DateTime.Now - t0).TotalSeconds:0} 秒；平均受光 {avgSun / sunL.Length:0.00}，平均 AO {avgAo / aoL.Length:0.00} → {output}");
            }
            finally
            {
                Physics.queriesHitBackfaces = hitBack;
                EditorUtility.ClearProgressBar();
                Object.DestroyImmediate(tmp);
            }
        }

        static void Blur(float[] a, int w, int h)
        {
            var b = new float[a.Length];
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int l = Mathf.Max(i - 1, 0), r = Mathf.Min(i + 1, w - 1);
                    b[j * w + i] = (a[j * w + l] + 2 * a[j * w + i] + a[j * w + r]) * 0.25f;
                }
            for (int j = 0; j < h; j++)
                for (int i = 0; i < w; i++)
                {
                    int d = Mathf.Max(j - 1, 0), u = Mathf.Min(j + 1, h - 1);
                    a[j * w + i] = (b[d * w + i] + 2 * b[j * w + i] + b[u * w + i]) * 0.25f;
                }
        }
    }
}
