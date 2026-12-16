using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 12-08 画风方向：「童话手办」→「战锤实体涂装战棋」（写实微缩模型涂装，亮客厅 MR 里有树脂 / 金属 / 石雕的厚重实物感）。
    /// 一键应用 Phase 1 + 底座 / 控制台 / 主堡的写实化，不碰任何玩法与数值：
    ///   1. BoardLook：写实涂装开关（_GrimMini）、墨洗暗部、棱边磨损、压饱和压环境光；
    ///   2. 主光改约 38° 左侧斜主光（偏前一点，正面仍读得清）+ 硬朗投影，三色环境光换阴天冷暖灰；
    ///   3. 全库布景材质写实重涂（绝对值，可反复运行不叠加）：玄武岩灰砖城堡箭楼、发黑铸铁、暗青铜、枯苔灌木、枯褐树冠、做旧帆布…；
    ///   4. 地台：EraLook 换回写实植绒 / 车辙泥路 / 页岩 / 卵石河床贴图；
    ///   5. 去掉卡通白云、卫星浮岛、悬崖蓝晶簇、岛外飞瀑 → 换「黑胡桃木雕花底座 + 铆钉铁箍 + 铁包角 + 岩层截面 + 河道树脂截面」实体战棋台；
    ///   6. 秋日红金落叶 → 低空飘灰 + 零星余烬。
    /// 回退：BoardLook.grimMini 拉到 0 即恢复卡通着色与原布景显隐（材质重涂需要 git 还原或重跑 StylizedArtOverhaul）。
    /// </summary>
    public static class GrimDioramaOverhaul
    {
        const string ScenePath = "Assets/_WarTable/Scenes/Board.unity";
        const string MeshDir = "Assets/_WarTable/Art/Generated";

        // 底座断面（沙盘本地坐标，米）：TrayRig.lift = 5.2 cm，底面 −5.1 cm 正好落在真实桌面上
        const float LedgeY = -0.032f;     // 岩层截面底 / 胡桃木台阶顶（低于河床 −2.8 cm）
        const float LedgeOut = 0.010f;    // 台阶外伸
        const float ChamferOut = 0.0125f, ChamferY = -0.0345f;
        const float BandTop = -0.0355f, BandBot = -0.0405f, BandOut = 0.0137f;   // 铆钉铁箍
        const float FaceBot = -0.049f, BottomY = -0.051f, BottomOut = 0.011f;

        [MenuItem("WarTable/海外风格工具/一键切换战锤微缩写实涂装 (Grim Diorama)")]
        public static void ApplyAll()
        {
            AssetDatabase.Refresh();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var board = GameObject.Find(BoardBuilder.Root);
            if (!board) { Debug.LogError("[GrimDiorama] 找不到沙盘根节点 " + BoardBuilder.Root); return; }
            var preview = GameObject.Find(BoardBuilder.Preview);

            // 1. 底座 + 显隐分组
            var frame = board.transform.Find("Frame");
            var plinth = BuildPlinth(frame ? frame : board.transform);
            var embers = BuildAshAndEmbers(board.transform);
            var cartoon = new List<GameObject>();
            void Cart(Transform t) { if (t && !cartoon.Contains(t.gameObject)) cartoon.Add(t.gameObject); }
            if (frame) { Cart(frame.Find("IslandCliffBody")); Cart(frame.Find("IslandCrystals")); }
            if (preview) { Cart(preview.transform.Find("Clouds")); Cart(preview.transform.Find("SatelliteIslands")); }
            var falls = board.transform.Find("Waterfalls");
            if (falls)
                foreach (var n in new[] { "MainCliffWaterfall", "MainCrestMist", "MainBottomMist", "RightSpringWaterfall", "RightSpringMist" })
                    Cart(falls.Find(n));   // 落出岛外的飞瀑：实体底座上不存在“崖外”，只留山上的叠瀑
            var leaves = FindDeep(board.transform, "AutumnLeaves");
            if (leaves) Cart(leaves);

            // 2. BoardLook（电影级冷暖分离写实参数：自然冷青阴影 + 破云天穹 IBL + ACES 电影色调）
            var look = board.GetComponent<BoardLook>() ?? board.AddComponent<BoardLook>();
            look.grimMini = 1f;
            look.washColor = new Color(0.14f, 0.165f, 0.21f, 1f);
            look.edgeWear = 0.06f;
            look.washDepth = 0.24f;
            look.stylizedCartoon = 0f;
            look.dryBrush = 0f;
            look.rim = 0.06f;
            look.ambient = 0.53f;
            look.saturation = 0.88f;
            look.brightness = 1.0f;
            look.textureContrast = 1.0f;
            look.envIntensity = 0.78f;
            look.acesOn = 1.0f;
            look.exposure = 0.96f;
            SetupRealismTextures(look);
            look.grimOnly = new[] { plinth, embers };
            look.cartoonOnly = cartoon.ToArray();
            look.Apply();
            EditorUtility.SetDirty(look);

            // 3. 主光 + 环境光（约 29.5° 电影级低角度午后暖日光 + 清透冷蓝天空环境散射，兼顾体积感与暗部层次）
            var sunGo = GameObject.Find("Sun");
            var sun = sunGo ? sunGo.GetComponent<Light>() : null;
            if (sun)
            {
                sun.intensity = 1.51f;
                sun.color = new Color(1.0f, 0.945f, 0.865f);
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.84f;
                sun.shadowBias = 0.0025f;
                sun.shadowNormalBias = 0.012f;
                // 约 29.5° 仰角、从玩家左前侧斜打：长投影与体积雕塑反差，阴面由冷蓝天穹自然托底
                sun.transform.rotation = Quaternion.LookRotation(new Vector3(0.84f, -0.52f, -0.26f));
                EditorUtility.SetDirty(sun);
                EditorUtility.SetDirty(sun.transform);
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.60f, 0.67f);
            RenderSettings.ambientEquatorColor = new Color(0.47f, 0.47f, 0.46f);
            RenderSettings.ambientGroundColor = new Color(0.32f, 0.295f, 0.26f);

            // 4. Phase 2：Tripo 重生成的写实主模型（主堡 / 要塞 / 灌丛 / 树）→ 同 GUID 预制体重建，主堡按新足印重新适配
            int rebuilt = RebuildGrimModels();
            if (rebuilt > 0) RefitKeeps(board.transform);
            rebuilt += RebuildGrimTroops();

            // 5. 材质写实重涂 + 法线贴图绑定 + 地台贴图
            int sharp = SharpenBoardTextures();
            Debug.Log($"[GrimDiorama] 地面 / 城墙 / 主堡贴图清晰度设置更新 {sharp} 张（PICO：ASTC 4x4、16× 各向异性）");
            int painted = RepaintMaterials();
            int normBound = BindNormalMapsToMaterials(board.transform);
            Debug.Log($"[GrimDiorama] 写实法线贴图与立方环境绑定完成：共配置 {normBound} 枚材质");
            KeepStoneDetail(board.transform);
            var el = board.GetComponentInChildren<EraLook>(true);
            if (el)
            {
                el.grimGrassTex = BoardBuilder.Tex("grass_turf");
                el.grimDryTex = BoardBuilder.Tex("dry_turf");
                el.grimRoadTex = BoardBuilder.Tex("dirt_path");
                el.grimRockTex = BoardBuilder.Tex("rock_face");
                el.grimSandTex = BoardBuilder.Tex("river_bed");
                EditorUtility.SetDirty(el);
                typeof(EraLook).GetMethod("Apply", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(el, new object[] { 0 });
            }

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            Debug.Log($"[GrimDiorama] 战锤微缩写实涂装已应用：重涂 {painted} 枚材质，重建写实模型 {rebuilt} 件，实体底座 + 余烬，隐藏卡通件 {cartoon.Count} 个。");
        }

        // ------------------------------------------------------------------ Phase 2 写实模型

        /// <summary>(预制体, P2 模型目录, 目标高度 m, 偏航)：与 StylizedArtOverhaul 的秋日表同一套高度 / 朝向，只换模型源。</summary>
        static readonly (string pf, string model, float h, float yaw)[] GrimP2 =
        {
            ("Kingdom_Gatehouse", "Kingdom_Gatehouse", 0.092f, 180f),
            ("Clan_Stronghold", "Clan_Stronghold", 0.095f, 180f),
            ("Bush_A", "Bush_A", 0.018f, 0f),
            ("Tree_Oak_A", "Tree_Oak_A", 0.078f, 0f),
            ("Tree_Oak_B", "Tree_Oak_A", 0.068f, 45f),
            ("Tree_Pine_A", "Tree_Pine_A", 0.088f, 0f),
            ("Tree_Pine_B", "Tree_Pine_A", 0.092f, 30f),
            ("Windmill", "Windmill", 0.088f, 264f),   // 12-10 用户：旧卡通风车顶盖开洞、叶片穿屋顶 → 战锤写实版重生成（高度沿用 0.088；朝向按网格实测风轮方位差 +84° 校正，正对沙盘东南）
            // 12-11 MJ 全套边缘建筑与地标升级（沿用 StylizedArtOverhaul 同等目标高度与朝向）
            ("Watchtower_Ruin", "Watchtower_Ruin", 0.095f, 180f),
            ("Chapel", "Chapel", 0.068f, 0f),
            ("Ruined_Arch", "Ruined_Arch", 0.056f, 0f),
            ("KnightStatue_Brazier", "KnightStatue_Brazier", 0.072f, 180f),
            ("Bridge_Stone", "Bridge_Stone", 0.024f, 90f),
            ("Cottage_B", "Cottage_B", 0.044f, 0f),
            ("Cottage_C", "Cottage_B", 0.046f, 0f),
            ("Wagon_Supply", "Wagon_Supply", 0.024f, 0f),
            ("Market_Stall", "Market_Stall", 0.028f, 0f),
            ("Imperial_SteamTank", "Imperial_SteamTank", 0.056f, 135f),
        };

        /// <summary>同时兼容 GPT 原写实目录与 Midjourney 写实目录的已装配标记。</summary>
        static bool GrimModelReady(string model) =>
            System.IO.File.Exists($"ArtSource/Grim/models/{model}/assembled.txt")
            || System.IO.File.Exists($"ArtSource/GrimMJ/models/{model}/assembled.txt");

        /// <summary>只重建 Blender 已装配的写实模型；没有就什么都不动。</summary>
        static int RebuildGrimModels()
        {
            int n = 0;
            AssetDatabase.Refresh();
            foreach (var (pf, model, h, yaw) in GrimP2)
            {
                if (!GrimModelReady(model)) continue;
                StylizedArtOverhaul.RebuildP2PrefabFromFBX(pf, model, h, yaw);
                n++;
            }
            return n;
        }

        /// <summary>写实重生成的兵种（Blender grimchar / grimchar_mj 已装配 → Demo/troops/&lt;兵种&gt;.fbx 已覆盖）：刷新材质贴图 + 重建预制体（GUID 不变，挂点 / IK 照旧）。</summary>
        static int RebuildGrimTroops()
        {
            int n = 0;
            // 写实兵器（Blender grimprop 已覆盖 Demo/props/<名>.fbx）：贴图换新，预制体里的武器是模型实例，跟着 FBX 自动更新
            foreach (var pid in new[] { "arming_sword", "clan_axe" })
                if (System.IO.File.Exists($"ArtSource/Grim/models/{pid}/assembled.txt"))
                    StylizedArtOverhaul.RefreshDemoMaterial("props", pid);
            foreach (var d in Troops.All)
            {
                if (!GrimTroop(d.id)) continue;
                StylizedArtOverhaul.RefreshDemoMaterial("troops", d.id);
                if (StylizedArtOverhaul.RebuildTroopPrefab(d.id)) n++;
            }
            if (n > 0) Debug.Log($"[GrimDiorama] 写实兵种预制体重建 {n} 个");
            return n;
        }

        static bool GrimTroop(string id) => id.StartsWith("sk_")   // 12-15 军需处现成皮肤（skins_20261215，写实 P2）
                                            || System.IO.File.Exists($"ArtSource/Grim/chars/models/{id}/assembled.txt")
                                            || System.IO.File.Exists($"ArtSource/GrimMJ/chars/models/{id}/assembled.txt")
                                            || System.IO.File.Exists($"ArtSource/Grim/models/{id}/assembled.txt");   // 兵器

        /// <summary>主堡模型换了以后足印不同：按 MobaArenaBuilder 同一规则（半径 ×1.05，缩放 0.72~1.24，底面落 1.15 码台基）重新摆放。</summary>
        static void RefitKeeps(Transform board)
        {
            const float Y = BoardMap.Yard;
            var arena = FindDeep(board, MobaArenaBuilder.Root);
            var structs = arena ? arena.Find("Structures") : null;
            if (!structs) { Debug.LogWarning("[GrimDiorama] 找不到 MOBA 主堡节点，跳过主堡适配"); return; }
            foreach (var st in BoardMap.MobaTowers)
            {
                if (!st.IsCrystal) continue;
                var intact = structs.Find($"{st.Id}/IntactGroup");
                var kGo = intact ? intact.Find(st.Team == 0 ? "KingdomMainKeep" : "ClanMainStronghold") : null;
                if (!kGo) continue;
                kGo.localScale = Vector3.one;
                kGo.localPosition = Vector3.zero;
                var rs = kGo.GetComponentsInChildren<Renderer>(true);
                if (rs.Length == 0) continue;
                // 在 intact 的本地空间量包围盒（不受沙盘整体缩放影响）
                Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
                foreach (var r in rs)
                {
                    var b = r.bounds;
                    for (int c = 0; c < 8; c++)
                    {
                        var p = intact.InverseTransformPoint(new Vector3(c % 2 == 0 ? b.min.x : b.max.x, (c / 2) % 2 == 0 ? b.min.y : b.max.y, c / 4 == 0 ? b.min.z : b.max.z));
                        lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                    }
                }
                float halfXZ = Mathf.Max(hi.x - lo.x, hi.z - lo.z) * 0.5f / Y;
                float fit = Mathf.Clamp(st.Radius * 1.05f / Mathf.Max(0.5f, halfXZ), 0.72f, 1.24f);
                kGo.localScale = Vector3.one * fit;
                kGo.localPosition = new Vector3(0f, 1.15f * Y - lo.y * fit, 0f);
                EditorUtility.SetDirty(kGo);
                Debug.Log($"[GrimDiorama] 主堡 {kGo.name} 重新适配：足印半径 {halfXZ:F2} 码 → 缩放 {fit:F2}");
            }
        }

        /// <summary>批处理：应用后直接实拍风格总览（输出目录取环境变量 WT_SHOT_DIR）。</summary>
        public static void ApplyAndCapture()
        {
            ApplyAll();
            WTCapture.CaptureStyleAudit();
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            var go = GameObject.Find(name);
            return go ? go.transform : null;
        }

        // ------------------------------------------------------------------ 材质

        /// <summary>(材质名, 底色, 压饱和, 光泽)：全部绝对值。光泽 ≥ ~0.45 在写实着色里按金属走 GGX。</summary>
        static readonly (string name, Color col, float desat, float gloss)[] Repaint =
        {
            // MOBA 城墙 / 箭楼 / 主堡：深灰风化玄武岩砖、发黑铸铁、帝国深钴蓝瓦 / 混沌血红瓦、暗金
            ("M_MobaStone", new Color(0.64f, 0.64f, 0.66f), 0.55f, 0.12f),
            ("M_MobaDeck", new Color(0.62f, 0.61f, 0.60f), 0.50f, 0.12f),
            ("M_MobaTrim", new Color(0.56f, 0.58f, 0.60f), 0.40f, 0.12f),
            ("M_MobaWood", new Color(0.46f, 0.37f, 0.29f), 0.35f, 0.14f),
            ("M_MobaIron", new Color(0.30f, 0.31f, 0.33f), 0.30f, 0.55f),
            ("M_MobaBlueRoof", new Color(0.14f, 0.20f, 0.33f), 0f, 0.22f),
            ("M_MobaRedRoof", new Color(0.38f, 0.10f, 0.08f), 0f, 0.22f),
            ("M_MobaGold", new Color(0.56f, 0.42f, 0.20f), 0f, 0.52f),
            ("M_MobaAltarRing", new Color(0.42f, 0.36f, 0.27f), 0.2f, 0.20f),
            ("M_MobaAltarBanner", new Color(0.62f, 0.50f, 0.33f), 0.3f, 0.12f),
            ("M_MobaDrumSkin", new Color(0.62f, 0.55f, 0.44f), 0.2f, 0.12f),
            ("M_SiegeStone", new Color(0.48f, 0.48f, 0.50f), 0.5f, 0.12f),
            ("M_Kingdom_Gatehouse", new Color(0.64f, 0.64f, 0.66f), 0.45f, 0.14f),
            ("M_Clan_Stronghold", new Color(0.60f, 0.55f, 0.53f), 0.35f, 0.14f),
            ("M_Watchtower_Ruin", new Color(0.60f, 0.60f, 0.62f), 0.5f, 0.12f),
            ("M_Wall_Stone", new Color(0.62f, 0.62f, 0.64f), 0.5f, 0.10f),
            ("M_Bridge_Stone", new Color(0.60f, 0.60f, 0.62f), 0.5f, 0.10f),
            ("M_Ruined_Arch", new Color(0.62f, 0.62f, 0.64f), 0.5f, 0.10f),
            ("M_Standing_Stones", new Color(0.62f, 0.63f, 0.65f), 0.5f, 0.10f),
            ("M_Chapel", new Color(0.62f, 0.60f, 0.58f), 0.5f, 0.10f),
            ("M_KnightStatue_Brazier", new Color(0.58f, 0.54f, 0.48f), 0.35f, 0.46f),
            ("M_Hero_Statue", new Color(0.58f, 0.54f, 0.48f), 0.35f, 0.42f),
            ("M_StdStone", new Color(0.36f, 0.36f, 0.37f), 0.2f, 0.12f),
            ("M_StdGold", new Color(0.56f, 0.42f, 0.20f), 0f, 0.60f),
            ("M_StdIron", new Color(0.20f, 0.20f, 0.22f), 0f, 0.60f),
            ("M_Brass", new Color(0.52f, 0.40f, 0.22f), 0f, 0.60f),
            // 植被：枯苔灌木、枯褐树冠、暗松（去掉橙红童话树）
            ("M_Bush_A", new Color(0.70f, 0.74f, 0.56f), 0.35f, 0.06f),
            ("M_MobaBushA", new Color(0.30f, 0.36f, 0.22f), 0.2f, 0.06f),
            ("M_Tree_Oak_A", new Color(0.50f, 0.48f, 0.38f), 0.62f, 0.06f),
            ("M_Tree_Oak_B", new Color(0.50f, 0.48f, 0.38f), 0.62f, 0.06f),
            ("M_Tree_Pine_A", new Color(0.55f, 0.58f, 0.48f), 0.50f, 0.06f),
            ("M_Tree_Pine_B", new Color(0.55f, 0.58f, 0.48f), 0.50f, 0.06f),
            ("M_Tree_Dead", new Color(0.62f, 0.58f, 0.54f), 0.30f, 0.06f),
            ("M_Tufts", new Color(0.92f, 0.96f, 0.88f), 0.14f, 0.04f),
            ("M_Haystack", new Color(0.62f, 0.56f, 0.46f), 0.45f, 0.06f),
            ("M_Rock_A", new Color(0.62f, 0.66f, 0.70f), 0.5f, 0.10f),
            ("M_Rock_B", new Color(0.62f, 0.66f, 0.70f), 0.5f, 0.10f),
            ("M_Cliff_Cluster", new Color(0.62f, 0.66f, 0.70f), 0.5f, 0.10f),
            // 村落 / 营地：暗褐木瓦、做旧帆布、发黑木料
            ("M_Cottage_B", new Color(0.62f, 0.56f, 0.50f), 0.55f, 0.10f),
            ("M_Cottage_C", new Color(0.62f, 0.56f, 0.50f), 0.55f, 0.10f),
            ("M_Windmill", new Color(0.62f, 0.58f, 0.54f), 0.5f, 0.10f),
            ("M_Market_Stall", new Color(0.64f, 0.58f, 0.52f), 0.5f, 0.10f),
            ("M_Imperial_SteamTank", new Color(0.84f, 0.84f, 0.86f), 0.10f, 0.48f),
            ("M_Tent_Kingdom_B", new Color(0.70f, 0.66f, 0.60f), 0.45f, 0.06f),
            ("M_Tent_Clan_A", new Color(0.70f, 0.66f, 0.60f), 0.45f, 0.06f),
            ("M_Tent_Clan_B", new Color(0.70f, 0.66f, 0.60f), 0.45f, 0.06f),
            ("M_Pavilion", new Color(0.72f, 0.68f, 0.62f), 0.45f, 0.06f),
            ("M_Palisade_Clan", new Color(0.56f, 0.50f, 0.44f), 0.35f, 0.10f),
            ("M_Wagon_Supply", new Color(0.64f, 0.58f, 0.52f), 0.45f, 0.10f),
            ("M_Barrels_Crates", new Color(0.64f, 0.58f, 0.52f), 0.45f, 0.10f),
            ("M_Woodpile", new Color(0.64f, 0.58f, 0.52f), 0.45f, 0.10f),
        };

        /// <summary>
        /// 材质分区遮罩：贴图 Alpha 里烘焙了钢 / 黄铜 / 皮肤 / 皮木 / 布（Tools/stylized_pipeline/grim_material_mask.py 写 matmask.txt）
        /// → StylizedMini 的 _MatMask=1 改读 Alpha、不再按色度猜。Blender 重组装会把贴图覆盖回 RGB：源图没有 Alpha 时自动退回色度猜测。
        /// </summary>
        static bool ApplyMatMask(Material m, string id)
        {
            var bm = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap") : null;
            var ti = bm ? AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(bm)) as TextureImporter : null;
            // 现成皮肤 sk_<兵种> 的遮罩在 skins_20261215/<兵种>/
            string maskTxt = id.StartsWith("sk_") ? $"ArtSource/Grim/skins_20261215/{id.Substring(3)}/matmask.txt" : $"ArtSource/Grim/chars/models/{id}/matmask.txt";
            bool hasMask = ti != null && ti.DoesSourceTextureHaveAlpha() && System.IO.File.Exists(maskTxt);
            if (hasMask && (ti.alphaIsTransparency || ti.alphaSource != TextureImporterAlphaSource.FromInput))
            {
                ti.alphaIsTransparency = false;          // 否则 Unity 会把 Alpha=0（钢）处的颜色当透明边去膨胀改写
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.SaveAndReimport();
            }
            if (id.StartsWith("sk_"))
            {
                // 现成皮肤：不开分区 PBR（会把暗钢照成亮银），只开布料染色（见 DemoFigures.SkinMaterial）
                m.SetFloat("_MatMask", 0f);
                if (m.HasProperty("_ClothMask")) m.SetFloat("_ClothMask", hasMask ? 1f : 0f);
                return hasMask;
            }
            m.SetFloat("_MatMask", hasMask ? 1f : 0f);
            return hasMask;
        }

        /// <summary>
        /// 12-08 PICO 实机反馈：建筑和地面贴图不够清楚。地面 / 城墙 / 主堡贴图在安卓上从 ASTC 6x6 换成 4x4（块更小、细节更清楚，
        /// 1K 贴图每张多约 0.6 MB），16× 各向异性（桌面斜视的地面和墙面最吃这个），最大尺寸放到源图尺寸（城墙 12-08 重生成为 2K）。
        /// </summary>
        static int SharpenBoardTextures()
        {
            var paths = new List<string>
            {
                "Assets/_WarTable/Art/Textures/Grim/grim_castle_wall.png",
                "Assets/_WarTable/Art/Textures/Grim/grim_dressed_stone.png",
                "Assets/_WarTable/Art/Models/P2/Kingdom_Gatehouse/albedo.png",
                "Assets/_WarTable/Art/Models/P2/Clan_Stronghold/albedo.png",
                "Assets/_WarTable/Art/Models/P2/Watchtower_Ruin/albedo.png",
                "Assets/_WarTable/Art/Models/P2/Chapel/albedo.png",
                "Assets/_WarTable/Art/Models/P2/Ruined_Arch/albedo.png",
                "Assets/_WarTable/Art/Models/P2/KnightStatue_Brazier/albedo.png",
                "Assets/_WarTable/Art/Models/P2/Bridge_Stone/albedo.png",
                "Assets/_WarTable/Art/Models/P2/Cottage_B/albedo.png",
                "Assets/_WarTable/Art/Models/P2/Wagon_Supply/albedo.png",
                "Assets/_WarTable/Art/Models/P2/Market_Stall/albedo.png",
                "Assets/_WarTable/Art/Models/P2/Imperial_SteamTank/albedo.png",
                "Assets/_WarTable/Art/Models/P2/Windmill/albedo.png",
            };
            foreach (var n in new[] { "grass_turf", "dry_turf", "dirt_path", "rock_face", "river_bed" }) paths.Add($"Assets/_WarTable/Art/Textures/{n}.png");
            foreach (var n in new[] { "autumn_grass", "autumn_dry", "flagstone_road", "cliff_rock", "river_bed" }) paths.Add($"Assets/_WarTable/Art/Textures/Stylized/stylized_{n}.png");
            int changed = 0;
            foreach (var p in paths)
            {
                var ti = AssetImporter.GetAtPath(p) as TextureImporter;
                if (ti == null) continue;
                ti.GetSourceTextureWidthAndHeight(out int w, out int h);
                int max = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(w, h)), 256, 2048);
                var android = ti.GetPlatformTextureSettings("Android");
                bool dirty = ti.anisoLevel != 16 || ti.maxTextureSize != max || !ti.mipmapEnabled
                             || !android.overridden || android.format != TextureImporterFormat.ASTC_4x4 || android.maxTextureSize != max;
                if (!dirty) continue;
                ti.anisoLevel = 16;
                ti.mipmapEnabled = true;
                ti.maxTextureSize = max;
                android.overridden = true;
                android.maxTextureSize = max;
                android.format = TextureImporterFormat.ASTC_4x4;
                ti.SetPlatformTextureSettings(android);
                ti.SaveAndReimport();
                changed++;
            }
            return changed;
        }

        const string StoneDetailTex = "Assets/_WarTable/Art/Textures/Grim/grim_stone_detail.png";
        /// <summary>细石纹一格在真人比例下多少米；强度（±13% 标准差 × 2 × 强度 的明暗起伏）。</summary>
        const float StoneDetailTile = 2.0f, StoneDetailStrength = 0.85f;

        /// <summary>
        /// 12-08 PICO 反馈“建筑贴图不够清楚”：放大模式（真人比例）下主堡贴图约 8 mm / 像素，3 米外看砖面一片光滑。
        /// 两座主堡的 MiniLit 开 _STONE_DETAIL，叠 Tools/stylized_pipeline/grim_stone_detail.py 生成的细石纹（本地程序生成，无缝、线性灰度均值 0.5）。
        /// 平铺倍数按场景里主堡 LOD0 网格实测：真人比例下每个贴图 UV 单位对应多少米 ÷ 一格米数（P2 主堡 UV 密度各处一致 ±10%）。
        /// 只有这两枚材质多一次贴图采样；桌面模式下细石纹缩到最小 mip ≈ 0.5，颜色不变。
        /// 批处理：-executeMethod WarTable.EditorTools.GrimDioramaOverhaul.ApplyKeepDetail
        /// </summary>
        [MenuItem("WarTable/海外风格工具/主堡近看细石纹")]
        public static void ApplyKeepDetail()
        {
            AssetDatabase.Refresh();
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var board = GameObject.Find(BoardBuilder.Root);
            if (!board) { Debug.LogError("[GrimDiorama] 找不到沙盘根节点 " + BoardBuilder.Root); return; }
            int n = KeepStoneDetail(board.transform);
            AssetDatabase.SaveAssets();
            Debug.Log($"[GrimDiorama] 主堡细石纹：{n} 枚材质");
        }

        static int KeepStoneDetail(Transform board)
        {
            var ti = AssetImporter.GetAtPath(StoneDetailTex) as TextureImporter;
            if (ti == null) { Debug.LogWarning("[GrimDiorama] 缺细石纹图 " + StoneDetailTex + "（先跑 grim_stone_detail.py）"); return 0; }
            var android = ti.GetPlatformTextureSettings("Android");
            if (ti.sRGBTexture || ti.anisoLevel != 8 || ti.wrapMode != TextureWrapMode.Repeat || !ti.mipmapEnabled || ti.maxTextureSize != 1024
                || !android.overridden || android.format != TextureImporterFormat.ASTC_4x4)
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = false;                       // 线性：均值 0.5 才真的是“不改颜色”
                ti.mipmapEnabled = true;
                ti.anisoLevel = 8;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.filterMode = FilterMode.Trilinear;
                ti.maxTextureSize = 1024;
                android.overridden = true;
                android.maxTextureSize = 1024;
                android.format = TextureImporterFormat.ASTC_4x4;
                ti.SetPlatformTextureSettings(android);
                ti.SaveAndReimport();
            }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(StoneDetailTex);
            var toLocal = board.worldToLocalMatrix;
            int done = 0;
            foreach (var name in new[] { "M_Kingdom_Gatehouse", "M_Clan_Stronghold" })
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>($"Assets/_WarTable/Art/Materials/{name}.mat");
                if (!m || !m.HasProperty("_DetailMap")) continue;
                // 场景里用这枚材质、三角面最多的那个网格 = LOD0
                MeshFilter best = null;
                foreach (var mr in board.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.sharedMaterial != m) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    if (mf && mf.sharedMesh && (!best || mf.sharedMesh.triangles.Length > best.sharedMesh.triangles.Length)) best = mf;
                }
                if (!best) { Debug.LogWarning($"[GrimDiorama] 场景里没找到用 {name} 的主堡网格"); continue; }
                var mesh = best.sharedMesh; var v = mesh.vertices; var uv = mesh.uv; var tri = mesh.triangles;
                var mtx = toLocal * best.transform.localToWorldMatrix;
                double area = 0, uvArea = 0;
                for (int t = 0; t < tri.Length; t += 3)
                {
                    Vector3 a = mtx.MultiplyPoint3x4(v[tri[t]]), b = mtx.MultiplyPoint3x4(v[tri[t + 1]]), c = mtx.MultiplyPoint3x4(v[tri[t + 2]]);
                    area += Vector3.Cross(b - a, c - a).magnitude * 0.5;
                    Vector2 p = uv[tri[t]], q = uv[tri[t + 1]], r = uv[tri[t + 2]];
                    uvArea += Mathf.Abs((q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x)) * 0.5;
                }
                if (uvArea <= 0) continue;
                // 沙盘本地 1 米 = 真人比例 0.9144 / Yard 米
                float metersPerUv = (float)System.Math.Sqrt(area / uvArea) * 0.9144f / BoardMap.Yard;
                float scale = metersPerUv / StoneDetailTile;
                m.SetTexture("_DetailMap", tex);
                m.SetFloat("_DetailScale", scale);
                m.SetFloat("_DetailStrength", StoneDetailStrength);
                m.SetFloat("_StoneDetail", 1f);
                m.EnableKeyword("_STONE_DETAIL");
                EditorUtility.SetDirty(m);
                done++;
                Debug.Log($"[GrimDiorama] {name}：真人比例每 UV 单位 {metersPerUv:0.0} 米（贴图约 {metersPerUv / 2048f * 1000f:0.0} mm/像素）→ 细石纹平铺 ×{scale:0.0}");
            }
            return done;
        }

        /// <summary>只刷新兵种材质的 _MatMask（烘焙完遮罩后用，不必整套重跑）。批处理：-executeMethod WarTable.EditorTools.GrimDioramaOverhaul.RefreshMatMasks</summary>
        [MenuItem("WarTable/海外风格工具/刷新兵种材质分区遮罩")]
        public static void RefreshMatMasks()
        {
            AssetDatabase.Refresh();
            int masked = 0, total = 0;
            foreach (var guid in AssetDatabase.FindAssets("M_Demo_ t:Material", new[] { "Assets/_WarTable/Art/Materials" }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (!m || !m.name.StartsWith("M_Demo_") || !m.HasProperty("_MetalBoost")) continue;
                total++;
                if (ApplyMatMask(m, m.name.Substring("M_Demo_".Length))) masked++;
                EditorUtility.SetDirty(m);
                AssetDatabase.SaveAssetIfDirty(m);
            }
            Debug.Log($"[GrimDiorama] 材质分区遮罩：{masked}/{total} 枚兵种材质改读 Alpha");
        }

        static int RepaintMaterials()
        {
            int n = 0, demo = 0, masked = 0;
            const string dir = "Assets/_WarTable/Art/Materials";
            foreach (var (name, col0, desat0, gloss) in Repaint)
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>($"{dir}/{name}.mat");
                if (!m) { Debug.LogWarning("[GrimDiorama] 缺材质 " + name); continue; }
                // 已换成 Phase 2 写实重生成模型的：贴图本身就是做旧涂装，底色 / 压饱和只轻轻收一下
                bool regen = GrimModelReady(name.Substring(2));
                Color col;
                float desat;
                if (regen)
                {
                    // 按贴图实测直方图分级校色：修正塑料青蓝松树与偏亮白石材，还原本真欧洲自然风物色泽
                    col = name switch
                    {
                        "M_Tree_Pine_A" or "M_Tree_Pine_B" => new Color(0.88f, 0.84f, 0.54f),
                        "M_Tree_Oak_A" or "M_Tree_Oak_B"   => new Color(0.76f, 0.82f, 0.66f),
                        "M_Bush_A"                         => new Color(0.72f, 0.78f, 0.64f),
                        "M_Bridge_Stone"                   => new Color(0.52f, 0.51f, 0.48f),
                        "M_Ruined_Arch"                    => new Color(0.64f, 0.64f, 0.62f),
                        "M_KnightStatue_Brazier"           => new Color(0.78f, 0.77f, 0.75f),
                        "M_Wagon_Supply"                   => new Color(0.74f, 0.72f, 0.68f),
                        _                                  => new Color(0.88f, 0.88f, 0.88f),
                    };
                    desat = name switch
                    {
                        "M_Tree_Pine_A" or "M_Tree_Pine_B" => 0.22f,
                        "M_Tree_Oak_A" or "M_Tree_Oak_B"   => 0.18f,
                        "M_Bush_A"                         => 0.20f,
                        "M_Bridge_Stone" or "M_Ruined_Arch" => 0.20f,
                        _                                  => 0.10f,
                    };
                }
                else
                {
                    col = col0;
                    desat = desat0;
                }
                m.SetColor("_BaseColor", col);
                if (m.HasProperty("_Desat")) m.SetFloat("_Desat", desat);
                if (m.HasProperty("_Gloss")) m.SetFloat("_Gloss", gloss);
                if (m.HasProperty("_GlossSize")) m.SetFloat("_GlossSize", gloss > 0.4f ? 48f : 24f);
                if (name == "M_Tufts")
                {
                    if (m.HasProperty("_RimStrength")) m.SetFloat("_RimStrength", 0.14f);
                    if (m.HasProperty("_RimColor")) m.SetColor("_RimColor", new Color(0.72f, 0.78f, 0.52f));
                    if (m.HasProperty("_Ambient")) m.SetFloat("_Ambient", 0.68f);
                }
                else
                {
                    if (m.HasProperty("_RimStrength")) m.SetFloat("_RimStrength", gloss > 0.4f ? 0.30f : 0.18f);
                    if (m.HasProperty("_RimColor")) m.SetColor("_RimColor", new Color(0.66f, 0.68f, 0.72f));
                    if (m.HasProperty("_Ambient")) m.SetFloat("_Ambient", 0.5f);
                }
                if (m.HasProperty("_ShadowColor")) m.SetColor("_ShadowColor", new Color(0.17f, 0.155f, 0.14f));
                // 12-10 用户：风车背面叶片只剩框架。Tripo 生成的帆布是单面片，背面剔除后从塔后看不见；MiniLit 背面会翻法线，双面画就行
                if (name == "M_Windmill" && m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f);
                EditorUtility.SetDirty(m);
                AssetDatabase.SaveAssetIfDirty(m);
                n++;
            }

            // MOBA 城墙 / 箭楼石材：卡通奶油方砖 → 写实手涂花岗岩方石 + 粗凿玄武岩压顶（Textures/Grim，没生成就保持原贴图）
            foreach (var (mat, tex) in new[] { ("M_MobaStone", "Grim/grim_castle_wall"), ("M_MobaDeck", "Grim/grim_castle_wall"), ("M_MobaTrim", "Grim/grim_dressed_stone") })
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>($"{dir}/{mat}.mat");
                var t = BoardBuilder.Tex(tex);
                if (!m || !t) continue;
                m.SetTexture("_BaseMap", t);
                m.SetColor("_BaseColor", new Color(0.92f, 0.92f, 0.92f));   // 贴图本身已是低饱和写实灰石，不再靠底色压
                m.SetFloat("_Desat", 0.15f);
                EditorUtility.SetDirty(m);
                AssetDatabase.SaveAssetIfDirty(m);
            }

            // 帅旗 / 三角旗（FlagWave）：暗部换墨洗，环境光收一点，有贴图的旗面压一档亮度（旗面不吃全局饱和度），保留帝国钴蓝暗金 / 混沌血红骨白的阵营色
            // 兵种（StylizedMini 的 M_Demo_*，全部时代）：轻度压饱和，卡通高饱和甲漆 → 做旧涂装；阵营色仍分得清
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { dir }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (!m || !m.shader) continue;
                if (m.shader.name == "WarTable/FlagWave")
                {
                    if (m.HasProperty("_ShadowColor")) m.SetColor("_ShadowColor", new Color(0.20f, 0.18f, 0.16f));
                    if (m.HasProperty("_Ambient")) m.SetFloat("_Ambient", 0.5f);
                    if (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap")) m.SetColor("_BaseColor", new Color(0.80f, 0.78f, 0.76f));
                }
                else if (m.name.StartsWith("M_Demo_") && m.HasProperty("_Desat") && m.HasProperty("_MetalBoost"))   // StylizedMini（按属性认，不依赖着色器名：批处理里着色器偶尔还没编译完）
                {
                    // 写实重生成的兵种贴图本身就是做旧涂装，只轻收；卡通原版压 0.22
                    string mid = m.name.Substring("M_Demo_".Length);
                    m.SetFloat("_Desat", GrimTroop(mid) ? 0.06f : 0.22f);
                    if (ApplyMatMask(m, mid)) masked++;
                    demo++;
                }
                else continue;
                EditorUtility.SetDirty(m);
                AssetDatabase.SaveAssetIfDirty(m);
                n++;
            }
            Debug.Log($"[GrimDiorama] 兵种材质压饱和 {demo} 枚，其中 {masked} 枚改读 Alpha 材质分区遮罩");

            // 地形 / 河水 / 瀑布材质的默认值（运行时 EraLook 还会按时代覆盖）
            var terrain = AssetDatabase.LoadAssetAtPath<Material>($"{dir}/M_Terrain.mat");
            if (terrain)
            {
                terrain.SetFloat("_Ambient", 0.5f);
                terrain.SetFloat("_NoiseAmount", 0.45f);
                terrain.SetFloat("_ShadeSoft", 0.6f);
                terrain.SetColor("_ShadowColor", new Color(0.17f, 0.155f, 0.14f));
                EditorUtility.SetDirty(terrain);
            }
            BoardBuilder.Mat("M_RiverWater", "WarTable/ResinWater", mm =>
            {
                mm.SetColor("_ShallowColor", new Color(0.19f, 0.24f, 0.23f, 0.62f));
                mm.SetColor("_DeepColor", new Color(0.035f, 0.062f, 0.068f, 0.95f));
                mm.SetColor("_SkyColor", new Color(0.48f, 0.56f, 0.64f, 1f));
                mm.SetColor("_FoamColor", new Color(0.52f, 0.52f, 0.48f, 1f));
                mm.SetFloat("_Gloss", 160f);
                mm.SetFloat("_RippleStrength", 0.16f);
            });
            BoardBuilder.Mat("M_Waterfall", "WarTable/Waterfall", mm =>
            {
                mm.SetColor("_ShallowColor", new Color(0.34f, 0.40f, 0.40f, 0.86f));
                mm.SetColor("_DeepColor", new Color(0.07f, 0.11f, 0.12f, 0.95f));
                mm.SetColor("_FoamColor", new Color(0.70f, 0.70f, 0.66f, 1f));
                mm.SetFloat("_Emissive", 0f);
            });
            BoardBuilder.Mat("M_WaterfallMist", "WarTable/SoftParticle", mm => mm.SetColor("_BaseColor", new Color(0.66f, 0.68f, 0.68f, 0.5f)));
            return n;
        }

        /// <summary>导入并配置写实阴云环境立方图（grim_war_env）及 7 张无缝切线法线贴图（Android ASTC 4x4 + Trilinear）。</summary>
        static void SetupRealismTextures(BoardLook look)
        {
            const string envPath = "Assets/_WarTable/Art/Textures/Grim/grim_war_env.png";
            var envTi = AssetImporter.GetAtPath(envPath) as TextureImporter;
            if (envTi != null)
            {
                var envSet = new TextureImporterSettings();
                envTi.ReadTextureSettings(envSet);
                var envAnd = envTi.GetPlatformTextureSettings("Android");
                bool dirty = envTi.textureType != TextureImporterType.Default
                             || envTi.textureShape != TextureImporterShape.TextureCube
                             || envSet.generateCubemap != TextureImporterGenerateCubemap.AutoCubemap
                             || envSet.cubemapConvolution != TextureImporterCubemapConvolution.Specular
                             || !envSet.seamlessCubemap
                             || !envTi.mipmapEnabled
                             || envTi.filterMode != FilterMode.Trilinear
                             || envTi.maxTextureSize != 512
                             || !envAnd.overridden || envAnd.format != TextureImporterFormat.ASTC_4x4 || envAnd.maxTextureSize != 512;
                if (dirty)
                {
                    envTi.textureType = TextureImporterType.Default;
                    envTi.textureShape = TextureImporterShape.TextureCube;
                    envTi.sRGBTexture = true;
                    envTi.mipmapEnabled = true;
                    envTi.filterMode = FilterMode.Trilinear;
                    envTi.anisoLevel = 8;
                    envTi.maxTextureSize = 512;
                    envTi.ReadTextureSettings(envSet);
                    envSet.generateCubemap = TextureImporterGenerateCubemap.AutoCubemap;
                    envSet.cubemapConvolution = TextureImporterCubemapConvolution.Specular;
                    envSet.seamlessCubemap = true;
                    envTi.SetTextureSettings(envSet);
                    envAnd.overridden = true;
                    envAnd.maxTextureSize = 512;
                    envAnd.format = TextureImporterFormat.ASTC_4x4;
                    envTi.SetPlatformTextureSettings(envAnd);
                    envTi.SaveAndReimport();
                }
                look.envCubemap = AssetDatabase.LoadAssetAtPath<Cubemap>(envPath);
            }

            string[] normNames =
            {
                "grass_turf_n", "dry_turf_n", "dirt_path_n", "rock_face_n", "river_bed_n",
                "grim_castle_wall_n", "grim_dressed_stone_n"
            };
            foreach (var nn in normNames)
            {
                string np = $"Assets/_WarTable/Art/Textures/Grim/{nn}.png";
                var nti = AssetImporter.GetAtPath(np) as TextureImporter;
                if (nti == null) continue;
                var nand = nti.GetPlatformTextureSettings("Android");
                bool dirty = nti.textureType != TextureImporterType.NormalMap
                             || !nti.mipmapEnabled || nti.anisoLevel != 8
                             || nti.wrapMode != TextureWrapMode.Repeat || nti.maxTextureSize != 1024
                             || !nand.overridden || nand.format != TextureImporterFormat.ASTC_4x4 || nand.maxTextureSize != 1024;
                if (!dirty) continue;
                nti.textureType = TextureImporterType.NormalMap;
                nti.mipmapEnabled = true;
                nti.anisoLevel = 8;
                nti.wrapMode = TextureWrapMode.Repeat;
                nti.filterMode = FilterMode.Trilinear;
                nti.maxTextureSize = 1024;
                nand.overridden = true;
                nand.maxTextureSize = 1024;
                nand.format = TextureImporterFormat.ASTC_4x4;
                nti.SetPlatformTextureSettings(nand);
                nti.SaveAndReimport();
            }
        }

        /// <summary>将地表 5 层法线贴图及古堡砖石法线贴图绑定到对应材质，并确保城墙程序网格拥有切线向量。</summary>
        static int BindNormalMapsToMaterials(Transform board)
        {
            const string dir = "Assets/_WarTable/Art/Materials";
            const string grimTexDir = "Assets/_WarTable/Art/Textures/Grim";
            int count = 0;

            var terrain = AssetDatabase.LoadAssetAtPath<Material>($"{dir}/M_Terrain.mat");
            if (terrain)
            {
                foreach (var (prop, file) in new[]
                {
                    ("_GrassNorm", "grass_turf_n"),
                    ("_DryNorm", "dry_turf_n"),
                    ("_DirtNorm", "dirt_path_n"),
                    ("_RockNorm", "rock_face_n"),
                    ("_SandNorm", "river_bed_n")
                })
                {
                    var nt = AssetDatabase.LoadAssetAtPath<Texture2D>($"{grimTexDir}/{file}.png");
                    if (nt && terrain.HasProperty(prop)) terrain.SetTexture(prop, nt);
                }
                if (terrain.HasProperty("_NormalStrength")) terrain.SetFloat("_NormalStrength", 1.15f);
                EditorUtility.SetDirty(terrain);
                AssetDatabase.SaveAssetIfDirty(terrain);
                count++;
            }

            var wallMats = new HashSet<Material>();
            foreach (var (matName, normFile) in new[]
            {
                ("M_MobaStone", "grim_castle_wall_n"),
                ("M_MobaDeck", "grim_castle_wall_n"),
                ("M_MobaTrim", "grim_dressed_stone_n")
            })
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>($"{dir}/{matName}.mat");
                var nt = AssetDatabase.LoadAssetAtPath<Texture2D>($"{grimTexDir}/{normFile}.png");
                if (!m || !nt) continue;
                if (m.HasProperty("_BumpMap")) m.SetTexture("_BumpMap", nt);
                if (m.HasProperty("_BumpScale")) m.SetFloat("_BumpScale", 1.1f);
                if (m.HasProperty("_UseNormalMap")) m.SetFloat("_UseNormalMap", 1f);
                m.EnableKeyword("_NORMALMAP");
                EditorUtility.SetDirty(m);
                AssetDatabase.SaveAssetIfDirty(m);
                wallMats.Add(m);
                count++;
            }

            if (board && wallMats.Count > 0)
            {
                int fixedTan = 0;
                foreach (var mr in board.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var sm = mr.sharedMaterial;
                    if (!sm || !wallMats.Contains(sm)) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    var mesh = mf ? mf.sharedMesh : null;
                    if (!mesh || mesh.uv == null || mesh.uv.Length != mesh.vertexCount) continue;
                    if (mesh.tangents == null || mesh.tangents.Length != mesh.vertexCount)
                    {
                        mesh.RecalculateTangents();
                        EditorUtility.SetDirty(mesh);
                        fixedTan++;
                    }
                }
                if (fixedTan > 0) Debug.Log($"[GrimDiorama] 为 {fixedTan} 个城墙/箭楼网格补全切线向量以启用法线贴图");
            }

            return count;
        }

        // ------------------------------------------------------------------ 实体底座

        class MB
        {
            public readonly List<Vector3> v = new();
            public readonly List<Vector2> uv = new();
            public readonly List<Color> c = new();
            public readonly List<int>[] t = { new(), new(), new(), new() };
            public int V(Vector3 p, Vector2 u, Color col) { v.Add(p); uv.Add(u); c.Add(col); return v.Count - 1; }
            public void Tri(int sm, int a, int b, int d, Vector3 want)
            {
                var n = Vector3.Cross(v[b] - v[a], v[d] - v[a]);
                if (Vector3.Dot(n, want) < 0) (b, d) = (d, b);
                t[sm].Add(a); t[sm].Add(b); t[sm].Add(d);
            }
            public void Quad(int sm, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector2 u0, Vector2 u1, Vector2 u2, Vector2 u3, Vector3 want, Color? col = null)
            {
                var cc = col ?? Color.white;
                int a = V(p0, u0, cc), b = V(p1, u1, cc), d = V(p2, u2, cc), e = V(p3, u3, cc);
                Tri(sm, a, b, d, want); Tri(sm, a, d, e, want);
            }
            public void Box(int sm, Vector3 ctr, Vector3 size, Vector2 uvMin, Vector2 uvMax)
            {
                var h = size * 0.5f;
                Vector3 P(float x, float y, float z) => ctr + new Vector3(x * h.x, y * h.y, z * h.z);
                Vector2 A = uvMin, B = new(uvMax.x, uvMin.y), C = uvMax, D = new(uvMin.x, uvMax.y);
                Quad(sm, P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), A, B, C, D, Vector3.forward);
                Quad(sm, P(1, -1, -1), P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), A, B, C, D, Vector3.back);
                Quad(sm, P(1, -1, 1), P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), A, B, C, D, Vector3.right);
                Quad(sm, P(-1, -1, -1), P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), A, B, C, D, Vector3.left);
                Quad(sm, P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), P(-1, 1, -1), A, B, C, D, Vector3.up);
                Quad(sm, P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), A, B, C, D, Vector3.down);
            }
        }

        /// <summary>黑胡桃木雕花底座 + 铆钉铁箍 + 铁包角 + 岩层截面 + 河道树脂截面（一个网格、四个子网格 = 4 次绘制）。</summary>
        static GameObject BuildPlinth(Transform parent)
        {
            var old = parent.Find("GrimPlinth");
            if (old) Object.DestroyImmediate(old.gameObject);
            float Y = BoardMap.Yard, EX = BoardMap.HalfX * Y, EZ = BoardMap.HalfZ * Y;
            var mb = new MB();
            const int SM_STRATA = 0, SM_WALNUT = 1, SM_IRON = 2, SM_RESIN = 3;

            // 四条边：(外法线, 沿边方向, 到中心距离, 半边长)，沿边从 −半长 走到 +半长
            var sides = new[] { (Vector3.forward, Vector3.right, EZ, EX), (Vector3.right, Vector3.back, EX, EZ), (Vector3.back, Vector3.left, EZ, EX), (Vector3.left, Vector3.forward, EX, EZ) };
            float perimU = 0f;
            foreach (var (o, a, dist, half) in sides)
            {
                // ---- 岩层截面：顶沿严格跟着地形边缘起伏（山峰处高、河口处低），顶上一层深褐土壤
                const int S = 96;
                var soil = new Color(0.58f, 0.47f, 0.37f);
                int prevTop = -1, prevSoil = -1, prevRock = -1, prevBot = -1;
                int prevRT = -1, prevRB = -1;
                for (int k = 0; k <= S; k++)
                {
                    float s = Mathf.Lerp(-half, half, k / (float)S);
                    var p = o * dist + a * s;
                    float top = BoardMap.Height(p.x / Y, p.z / Y) * Y - 0.0004f;
                    top = Mathf.Max(top, LedgeY + 0.003f);
                    float soilY = Mathf.Max(top - 0.005f, LedgeY + 0.002f), rockY = Mathf.Max(top - 0.0068f, LedgeY + 0.001f);
                    float u = (perimU + s + half) * 9f;
                    int iTop = mb.V(new Vector3(p.x, top, p.z), new Vector2(u, top * 9f), soil * 0.9f);
                    int iSoil = mb.V(new Vector3(p.x, soilY, p.z), new Vector2(u, soilY * 9f), soil);
                    int iRock = mb.V(new Vector3(p.x, rockY, p.z), new Vector2(u, rockY * 9f), Color.white);
                    int iBot = mb.V(new Vector3(p.x, LedgeY, p.z), new Vector2(u, LedgeY * 9f), new Color(0.8f, 0.8f, 0.8f));
                    if (k > 0)
                    {
                        mb.Tri(SM_STRATA, prevTop, iTop, iSoil, o); mb.Tri(SM_STRATA, prevTop, iSoil, prevSoil, o);
                        mb.Tri(SM_STRATA, prevSoil, iSoil, iRock, o); mb.Tri(SM_STRATA, prevSoil, iRock, prevRock, o);
                        mb.Tri(SM_STRATA, prevRock, iRock, iBot, o); mb.Tri(SM_STRATA, prevRock, iBot, prevBot, o);
                    }
                    prevTop = iTop; prevSoil = iSoil; prevRock = iRock; prevBot = iBot;

                    // ---- 河道树脂截面：地形低于水面的一段，用深青黑树脂把缺口封到水面高度
                    float water = BoardMap.WaterLevel * Y;
                    bool wet = top < water - 0.0005f;
                    if (wet)
                    {
                        var rc = new Color(1f, 1f, 1f);
                        int rT = mb.V(new Vector3(p.x, water, p.z) + o * 0.0003f, new Vector2(u, 1f), rc);
                        int rB = mb.V(new Vector3(p.x, top, p.z) + o * 0.0003f, new Vector2(u, 0f), rc * 0.6f);
                        if (prevRT >= 0) { mb.Tri(SM_RESIN, prevRT, rT, rB, o); mb.Tri(SM_RESIN, prevRT, rB, prevRB, o); }
                        prevRT = rT; prevRB = rB;
                    }
                    else prevRT = prevRB = -1;
                }

                // ---- 胡桃木台阶 + 倒角 + 雕花立面 + 底倒角（45° 斜接：断面点外伸 u 时，沿边端点 = 半长 + u）
                Vector3 E(float outU, float y, float sign) => o * (dist + outU) + a * (sign * (half + outU)) + Vector3.up * y;
                float len = 2f * half;
                var plain = new Vector2(0.5f, 0.965f);   // 雕花贴图顶上一条素面木边
                mb.Quad(SM_WALNUT, E(0f, LedgeY, -1), E(0f, LedgeY, 1), E(LedgeOut, LedgeY, 1), E(LedgeOut, LedgeY, -1),
                    new Vector2(0f, 0.95f), new Vector2(len * 6f, 0.95f), new Vector2(len * 6f, 0.985f), new Vector2(0f, 0.985f), Vector3.up);
                mb.Quad(SM_WALNUT, E(LedgeOut, LedgeY, -1), E(LedgeOut, LedgeY, 1), E(ChamferOut, ChamferY, 1), E(ChamferOut, ChamferY, -1),
                    plain, plain + Vector2.right * len * 6f, plain + Vector2.right * len * 6f, plain, (o + Vector3.up).normalized);
                // 雕花立面（铁箍以下）：雕花带 4:1，立面高 ≈ 0.86 cm → 每 3.4 cm 一组卷草
                float fh = BandBot - FaceBot, rep = fh * 4f;
                mb.Quad(SM_WALNUT, E(ChamferOut, ChamferY, -1), E(ChamferOut, ChamferY, 1), E(ChamferOut, BandBot, 1), E(ChamferOut, BandBot, -1),
                    plain, plain + Vector2.right * len * 6f, plain + Vector2.right * len * 6f, plain, o);
                mb.Quad(SM_WALNUT, E(ChamferOut, BandBot, -1), E(ChamferOut, BandBot, 1), E(ChamferOut, FaceBot, 1), E(ChamferOut, FaceBot, -1),
                    new Vector2(0f, 0.92f), new Vector2((len + 2f * ChamferOut) / rep, 0.92f), new Vector2((len + 2f * ChamferOut) / rep, 0.06f), new Vector2(0f, 0.06f), o);
                mb.Quad(SM_WALNUT, E(ChamferOut, FaceBot, -1), E(ChamferOut, FaceBot, 1), E(BottomOut, BottomY, 1), E(BottomOut, BottomY, -1),
                    plain, plain + Vector2.right * len * 6f, plain + Vector2.right * len * 6f, plain, (o - Vector3.up).normalized);

                // ---- 铆钉铁箍：一圈略凸出的发黑铁带（铆钉饰条 4:1，带高 5 mm → 每 2 cm 一颗菱形铆钉）
                float bh = BandTop - BandBot, brep = bh * 4f;
                float bl = len + 2f * BandOut;
                mb.Quad(SM_IRON, E(BandOut, BandTop, -1), E(BandOut, BandTop, 1), E(BandOut, BandBot, 1), E(BandOut, BandBot, -1),
                    new Vector2(0f, 1f), new Vector2(bl / brep, 1f), new Vector2(bl / brep, 0f), new Vector2(0f, 0f), o);
                var ironPlain = new Vector2(0.03f, 0.5f);
                mb.Quad(SM_IRON, E(ChamferOut, BandTop, -1), E(ChamferOut, BandTop, 1), E(BandOut, BandTop, 1), E(BandOut, BandTop, -1),
                    ironPlain, ironPlain, ironPlain, ironPlain, Vector3.up);
                mb.Quad(SM_IRON, E(ChamferOut, BandBot, -1), E(ChamferOut, BandBot, 1), E(BandOut, BandBot, 1), E(BandOut, BandBot, -1),
                    ironPlain, ironPlain, ironPlain, ironPlain, Vector3.down);

                perimU += len;
            }
            // 底面封口
            float RX = EX + BottomOut, RZ = EZ + BottomOut;
            var pl = new Vector2(0.5f, 0.965f);
            mb.Quad(SM_WALNUT, new Vector3(-RX, BottomY, -RZ), new Vector3(RX, BottomY, -RZ), new Vector3(RX, BottomY, RZ), new Vector3(-RX, BottomY, RZ), pl, pl, pl, pl, Vector3.down);

            // ---- 四角铁包角（L 形，盖住铁箍上下的整段立面，带一排铆钉）
            const float leg = 0.034f, th = 0.0018f;
            float top0 = ChamferY + 0.0005f, bot0 = FaceBot - 0.0005f, hgt = top0 - bot0, cy = (top0 + bot0) * 0.5f;
            float OX = EX + BandOut, OZ = EZ + BandOut;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    mb.Box(SM_IRON, new Vector3(sx * (OX + th * 0.5f - leg * 0.5f), cy, sz * (OZ + th * 0.5f)), new Vector3(leg, hgt, th), new Vector2(0.1f, 0.1f), new Vector2(0.6f, 0.9f));
                    mb.Box(SM_IRON, new Vector3(sx * (OX + th * 0.5f), cy, sz * (OZ + th * 0.5f - leg * 0.5f)), new Vector3(th, hgt, leg), new Vector2(0.1f, 0.1f), new Vector2(0.6f, 0.9f));
                    // 包角顶上一枚压在台阶上的铁角片
                    mb.Box(SM_IRON, new Vector3(sx * (EX + LedgeOut * 0.5f), LedgeY + 0.0006f, sz * (EZ + LedgeOut * 0.5f)), new Vector3(LedgeOut + 0.002f, 0.0012f, LedgeOut + 0.002f), new Vector2(0.02f, 0.45f), new Vector2(0.05f, 0.55f));
                }

            var m = new Mesh { name = "GrimPlinth", indexFormat = IndexFormat.UInt32 };
            m.subMeshCount = 4;
            m.SetVertices(mb.v); m.SetUVs(0, mb.uv); m.SetColors(mb.c);
            for (int i = 0; i < 4; i++) m.SetTriangles(mb.t[i], i);
            m.RecalculateNormals(); m.RecalculateBounds();
            string path = $"{MeshDir}/GrimPlinth.asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(path)) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);

            var strata = BoardBuilder.Mat("M_GrimStrata", "WarTable/MiniLit", mm =>
            {
                mm.SetTexture("_BaseMap", BoardBuilder.Tex("rock_face"));
                mm.SetColor("_BaseColor", new Color(0.50f, 0.47f, 0.44f));
                mm.SetFloat("_UseVertexColor", 1f);
                mm.SetFloat("_Desat", 0.3f);
            });
            var walnut = BoardBuilder.Mat("M_GrimWalnut", "WarTable/MiniLit", mm =>
            {
                mm.SetTexture("_BaseMap", BoardBuilder.Tex("carved_trim"));
                mm.SetColor("_BaseColor", new Color(0.62f, 0.52f, 0.46f));
                mm.SetFloat("_UseVertexColor", 0f);
                mm.SetFloat("_Desat", 0.15f);
            });
            var iron = BoardBuilder.Mat("M_GrimIron", "WarTable/MiniLit", mm =>
            {
                mm.SetTexture("_BaseMap", BoardBuilder.Tex("rivet_trim"));
                mm.SetColor("_BaseColor", new Color(0.62f, 0.58f, 0.54f));
                mm.SetFloat("_UseVertexColor", 0f);
                mm.SetFloat("_Desat", 0.55f);
            });
            var resin = BoardBuilder.Mat("M_GrimResinFront", "WarTable/MiniLit", mm =>
            {
                mm.SetTexture("_BaseMap", Texture2D.whiteTexture);
                mm.SetColor("_BaseColor", new Color(0.07f, 0.10f, 0.105f));
                mm.SetFloat("_UseVertexColor", 1f);
                mm.SetFloat("_Desat", 0f);
            });
            // BoardBuilder.Mat 会对 MiniLit 套一遍卡通 Look（亮边光、紫暗部）→ 这里再写回写实参数
            void Grim(Material mm, float gloss, float rim)
            {
                mm.SetFloat("_Gloss", gloss); mm.SetFloat("_GlossSize", 40f);
                mm.SetFloat("_RimStrength", rim); mm.SetColor("_RimColor", new Color(0.62f, 0.64f, 0.68f));
                mm.SetColor("_ShadowColor", new Color(0.17f, 0.155f, 0.14f));
                mm.SetFloat("_Ambient", 0.5f);
                EditorUtility.SetDirty(mm);
            }
            Grim(strata, 0.06f, 0.10f); Grim(walnut, 0.30f, 0.16f); Grim(iron, 0.58f, 0.22f); Grim(resin, 0.80f, 0.20f);

            var go = new GameObject("GrimPlinth");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = new[] { strata, walnut, iron, resin };
            r.shadowCastingMode = ShadowCastingMode.On;
            r.receiveShadows = true;
            return go;
        }

        // ------------------------------------------------------------------ 飘灰与余烬

        /// <summary>低空飘灰（灰白，慢）+ 零星上升余烬（橙，叠加）：两套粒子合计 ≤ 40 颗，替换秋日红金落叶。</summary>
        static GameObject BuildAshAndEmbers(Transform board)
        {
            var parentT = board.Find(AmbientBuilder.Root) ?? board;
            var old = parentT.Find("GrimAshEmbers");
            if (old) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject("GrimAshEmbers");
            root.transform.SetParent(parentT, false);
            var smoke = AssetDatabase.LoadAssetAtPath<Material>("Assets/_WarTable/Art/Materials/M_Smoke.mat");
            var flame = AssetDatabase.LoadAssetAtPath<Material>("Assets/_WarTable/Art/Materials/M_Flame.mat");

            ParticleSystem Make(string name, float y, Material mat)
            {
                var go = new GameObject(name);
                go.transform.SetParent(root.transform, false);
                go.transform.localPosition = new Vector3(0f, y, 0f);
                go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                var ps = go.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.playOnAwake = true; main.prewarm = true;
                var r = go.GetComponent<ParticleSystemRenderer>();
                r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
                var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(1.5f, 1.25f, 0.05f);
                return ps;
            }

            // 飘灰：灰白小絮，缓慢斜飘下落
            var ash = Make("Ash", 0.12f, smoke);
            {
                var main = ash.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(6f, 10f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.002f, 0.006f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.0016f, 0.0032f);
                main.maxParticles = 26;
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.62f, 0.60f, 0.57f, 0.55f), new Color(0.40f, 0.39f, 0.37f, 0.5f));
                var em = ash.emission; em.rateOverTime = 3f;
                var vel = ash.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.Local;
                vel.x = new ParticleSystem.MinMaxCurve(-0.004f, 0.008f); vel.y = new ParticleSystem.MinMaxCurve(-0.003f, 0.003f); vel.z = new ParticleSystem.MinMaxCurve(0f, 0f);
                var col = ash.colorOverLifetime; col.enabled = true;
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                          new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0.8f, 0.75f), new GradientAlphaKey(0f, 1f) });
                col.color = g;
            }
            // 余烬：贴地生成、缓慢上升、闪烁熄灭（叠加混合，零光源开销）
            var emb = Make("Embers", 0.006f, flame);
            {
                emb.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                var main = emb.main;
                main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4.5f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.006f, 0.014f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.0009f, 0.0017f);
                main.maxParticles = 14;
                main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.55f, 0.18f, 0.9f), new Color(0.95f, 0.32f, 0.08f, 0.85f));
                var em = emb.emission; em.rateOverTime = 3f;
                var noise = emb.noise; noise.enabled = true; noise.strength = 0.006f; noise.frequency = 1.6f; noise.scrollSpeed = 0.4f;
                var col = emb.colorOverLifetime; col.enabled = true;
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.8f, 0.4f), 0f), new GradientColorKey(new Color(0.9f, 0.25f, 0.06f), 1f) },
                          new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
                col.color = g;
            }
            return root;
        }
    }
}
