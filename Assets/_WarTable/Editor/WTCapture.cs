using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using WarTable.Campaign;
using WarTable.Game;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>编辑器截图：临时相机渲染到 PNG。默认机位 = 坐在桌前的玩家（眼睛离桌面约 42 cm、离沙盘中心约 62 cm）。</summary>
    public static class WTCapture
    {
        public static readonly Vector3 SeatEye = new Vector3(0f, 0.62f, 1.18f);

        public static string Shot(string path, Vector3 pos, Vector3 lookAt, float fov = 50f, int w = 1600, int h = 1000, Color? bg = null)
        {
            var go = new GameObject("__wtcap");
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.transform.position = pos;
                cam.transform.rotation = Quaternion.LookRotation(lookAt - pos);
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 80f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = bg ?? new Color(0.48f, 0.76f, 0.96f);
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
                cam.targetTexture = rt;
                cam.Render(); // 先预热一帧确保新激活物体 Shader 变体与纹理完成 GPU 上传
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, tex.EncodeToPNG());
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
                return path;
            }
            finally { Object.DestroyImmediate(go); }
        }

        public static string Seat(string path, float fov = 55f) => Shot(path, SeatEye, new Vector3(0f, -0.02f, -0.06f), fov);

        /// <summary>一键实拍当前项目五组核心视觉风格参考图（封面 / 中古沙盘 / 深空沙盘 / 兵种近景 / 战役地图）。</summary>
        [MenuItem("WarTable/工具/实拍当前风格总览图")]
        public static void CaptureStyleAudit()
        {
            int previousOverride = Settings.EraOverride;
            Settings.EraOverride = -1;
            int previousEra = Settings.Era;
            try { CaptureStyles(); }
            finally
            {
                Settings.Era = previousEra;
                Settings.EraOverride = previousOverride;
            }
        }

        static void CaptureStyles()
        {
            string outDir = System.Environment.GetEnvironmentVariable("WT_SHOT_DIR");
            if (string.IsNullOrEmpty(outDir)) outDir = Path.GetFullPath("Logs/StyleAudit");
            Directory.CreateDirectory(outDir);

            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);
            var cover = GameObject.Find(CoverBuilder.Root);
            var board = GameObject.Find(BoardBuilder.Root);
            var preview = GameObject.Find(BoardBuilder.Preview);

            // 1. 封面主界面（重甲英雄 + 远景压阵机甲 + 立体标题 + 拼贴菜单）
            if (cover)
            {
                if (board) board.SetActive(false);
                cover.SetActive(true);
                var mc = cover.GetComponent<MenuCover>();
                if (mc) mc.PoseIntro(10f);
                var cPos = cover.transform.position;
                var cFwd = cover.transform.forward;
                var eyePos = cPos + cFwd * 0.88f + Vector3.up * 0.04f;
                // EditMode 模拟运行时：将背后巨型机甲退移至远景侧后方并点亮专用灯光，绝不遮挡前面菜单
                var tb = cover.GetComponentInChildren<TitanBackdrop>(true);
                Vector3? oldTPos = null; Quaternion? oldTRot = null; Vector3? oldTScale = null;
                if (tb && tb.model)
                {
                    oldTPos = tb.model.localPosition; oldTRot = tb.model.localRotation; oldTScale = tb.model.localScale;
                    tb.PreviewAt(eyePos, -cFwd);
                }
                // 封面本地 +Z 朝玩家
                Shot(Path.Combine(outDir, "01_cover.png"),
                    eyePos,
                    cPos + Vector3.up * 0.02f,
                    54f, 1600, 1000, new Color(0.10f, 0.13f, 0.19f));
                if (tb && tb.model && oldTPos.HasValue)
                {
                    tb.model.localPosition = oldTPos.Value;
                    tb.model.localRotation = oldTRot.Value;
                    tb.model.localScale = oldTScale.Value;
                }
                cover.SetActive(false);
            }

            if (board)
            {
                board.SetActive(true);
                var blook = board.GetComponent<BoardLook>();
                if (blook) blook.Apply();
                if (preview) preview.SetActive(true);
                var eraLook = board.GetComponentInChildren<EraLook>(true);

                // 2. 中古（剑盾）欧美卡通主战场全景 & 近景特写
                Settings.EraOverride = -1;
                Settings.Era = 0;
                if (eraLook) eraLook.PreviewEra(0);
                var armPrev = board.transform.Find(ArmyPreview.Root);
                if (armPrev) Object.DestroyImmediate(armPrev.gameObject);
                ArmyPreview.Build();
                armPrev = board.transform.Find(ArmyPreview.Root);
                if (armPrev) armPrev.gameObject.SetActive(true);
                // EditMode 下手动步进一帧粒子模拟，让骑士火盆焰烟、瀑布白沫与秋日落叶直接显现
                foreach (var ps in board.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (ps.gameObject.activeInHierarchy) ps.Simulate(1.1f, true, true);
                }
                Seat(Path.Combine(outDir, "02_board_medieval.png"), 54f);

                // 45° 立体生态浮岛奇观全景：完整展现 1.4× 超大主岛岩壁、青蓝魔晶、双悬空飞瀑与环绕卫星小浮岛
                var panoPos = new Vector3(1.34f, 0.60f, 1.92f);
                var panoLook = new Vector3(0f, -0.14f, -0.02f);
                Shot(Path.Combine(outDir, "02c_island_panorama.png"), panoPos, panoLook, 52f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));

                // 中古卡通主战场近景（斜俯视角聚焦西路弩炮箭楼、石砌矮墙、战鼓补给营、Bush_A 灌木与中央战旗高台）
                var medClosePos = board.transform.TransformPoint(new Vector3(-0.48f, 0.22f, 0.34f));
                var medCloseLook = board.transform.TransformPoint(new Vector3(-0.22f, 0.04f, -0.02f));
                Shot(Path.Combine(outDir, "02b_medieval_closeup.png"), medClosePos, medCloseLook, 50f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));

                // 2f. MOBA 真实模拟高潮战况全景（防御塔常驻血条 + 鎏金盾徽 + 火焰弩箭 + 兵线团战 + HUD 战略栏）
                if (armPrev) armPrev.gameObject.SetActive(false);
                CaptureMobaLiveBattle(board.transform, outDir);
                CaptureMobaGameplayHud(board.transform, outDir);

                // 2d. 欧美卡通标杆切片超清特写 + 2e. 活体奔跑与剑斧硬撼交锋动态实拍（临时隐藏大军阵列）
                CaptureHeroSliceShowcase(board.transform, outDir);
                CaptureLiveCombatAction(board.transform, outDir);
                if (armPrev) armPrev.gameObject.SetActive(true);

                // 2c. 4A 桌顶高空破界大招实机定格展示（魔法阵 + 天剑光柱 + 冲击波 + 碎晶）
                var skyTmp = new GameObject("__TempSkyUlt").AddComponent<SkyUltimateSpectacle>();
                skyTmp.PreviewStaticAt(board.transform, 0.42f, true, new Vector3(-0.04f, 0f, 0.04f));
                Shot(Path.Combine(outDir, "06_sky_ultimate_4a.png"),
                    SeatEye + new Vector3(0f, -0.02f, 0.16f),
                    board.transform.TransformPoint(new Vector3(-0.02f, 0.14f, 0.02f)),
                    58f, 1600, 1000, new Color(0.12f, 0.16f, 0.24f));
                skyTmp.HideAndReset();
                Object.DestroyImmediate(skyTmp.gameObject);

                // 五时代同机位检查，使用对应时代的队伍，避免中古预览遮挡。
                if (armPrev) armPrev.gameObject.SetActive(false);
                string[] folders = { null, "gothic", "modern", "future" };
                for (int era = 1; era < folders.Length; era++)
                {
                    Settings.Era = era;
                    if (eraLook) eraLook.PreviewEra(era);
                    var units = BuildEraPreview(board.transform, folders[era]);
                    Seat(Path.Combine(outDir, $"02_era_{folders[era]}.png"), 54f);
                    if (units) Object.DestroyImmediate(units);
                }

                // 3. 深空（战役主打）沙盘全景 + 4. 深空兵种近景特写
                Settings.Era = 4;
                if (eraLook) eraLook.PreviewEra(4);
                var spacePreview = BuildEraPreview(board.transform, "space");
                Seat(Path.Combine(outDir, "03_board_space.png"), 54f);

                // 兵种近景：贴近我军前排与骑兵/机甲
                var closePos = board.transform.TransformPoint(new Vector3(0.24f, 0.16f, 0.54f));
                var closeLook = board.transform.TransformPoint(new Vector3(0.02f, 0.04f, 0.25f));
                Shot(Path.Combine(outDir, "04_troops_closeup.png"), closePos, closeLook, 42f, 1600, 1000, new Color(0.12f, 0.13f, 0.16f));
                if (spacePreview) Object.DestroyImmediate(spacePreview);

                // 5. 战役作战地图（西式奇幻纸质军事地图 + 航线 + 编成表）
                var hidden = new System.Collections.Generic.List<GameObject>();
                foreach (Transform c in board.transform)
                {
                    if (c.name == "Frame" || !c.gameObject.activeSelf) continue;
                    hidden.Add(c.gameObject); c.gameObject.SetActive(false);
                }
                var mapGo = new GameObject("__TempCampMap");
                mapGo.transform.SetParent(board.transform, false);
                mapGo.transform.localScale = Vector3.one / BoardMap.BoardScale;
                mapGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                mapGo.transform.localPosition = new Vector3(0f, 0.004f / BoardMap.BoardScale, 0f);
                var cmap = mapGo.AddComponent<CampaignMap>();
                var run = CampaignRules.NewRun(42);
                cmap.Build(run, CampaignRules.DefaultMuster(run));
                Seat(Path.Combine(outDir, "05_campaign_map.png"), 54f);
                Object.DestroyImmediate(mapGo);
                foreach (var g in hidden) if (g) g.SetActive(true);
            }

            Debug.Log("[WTCapture] 风格总览截图完成 → " + outDir);
        }

        static void CaptureHeroSliceShowcase(Transform board, string outDir)
        {
            var showcaseRoot = new GameObject("__HeroSliceShowcase");
            showcaseRoot.transform.SetParent(board, false);
            try
            {
                // 把新版蓝方队长 kd_guard 与新版红方领主 cl_guardian 摆在右侧开阔草坡与石路旁（四分之三正面向玩家相机），视线延长线上正好完整带出山丘上的新版哨塔城堡 Watchtower_Ruin
                var specs = new[]
                {
                    (id: "kd_guard", x: -22.0f, z: 4.8f, yaw: -25f, poseT: 0.22f, scale: 1.32f),
                    (id: "cl_guardian", x: -26.8f, z: 2.6f, yaw: 30f, poseT: 0.35f, scale: 1.32f),
                };
                foreach (var sp in specs)
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{DemoFigures.PrefabDir}/{sp.id}.prefab");
                    if (!pf) continue;
                    var (pos, up) = ArmyPreview.Ground(sp.x, sp.z);
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(pf, showcaseRoot.transform);
                    DemoFigures.Pose(go, sp.id, sp.poseT);
                    var ik = go.GetComponentInChildren<FigureHandIK>(true);
                    if (ik)
                    {
                        var rig = go.GetComponent<FigureRig>();
                        ik.Init(rig ? rig.figure : go.transform);
                        ik.Apply(0.016f, rig ? rig.figure : go.transform, go.transform.forward, false, null, 0f);
                    }
                    go.transform.localPosition = pos;
                    go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, sp.yaw, 0);
                    go.transform.localScale = Vector3.one * sp.scale;
                }
                ArmyPreview.ReleaseGround();

                // 贴近双英雄特写（略抬机位确保两英雄双脚全露，避开中路补给营，延长视线完整带出箭楼、灌木、圣崖哨塔与燃烧火盆）
                var camPos = board.TransformPoint(new Vector3(-0.185f, 0.115f, 0.205f));
                var lookAt = board.TransformPoint(new Vector3(-0.245f, 0.040f, -0.02f));
                Shot(Path.Combine(outDir, "07_hero_slice_showcase.png"), camPos, lookAt, 44f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));
            }
            finally
            {
                Object.DestroyImmediate(showcaseRoot);
            }
        }

        /// <summary>
        /// 12-08 材质分区遮罩验收：WT_SHOT_MASK=kd_footman,cl_warrior（逗号分隔），每个兵种一张 11_mask_&lt;id&gt;.png，
        /// 从左到右 = 正面·色度猜测 | 正面·Alpha 遮罩 | 背面·色度猜测 | 背面·Alpha 遮罩（猜测版用临时克隆材质把 _MatMask 关掉）。
        /// 批处理：-executeMethod WarTable.EditorTools.WTCapture.CaptureMaskCompare（WT_SHOT_DIR 指定输出目录）。
        /// </summary>
        public static void CaptureMaskCompare()
        {
            string outDir = System.Environment.GetEnvironmentVariable("WT_SHOT_DIR");
            if (string.IsNullOrEmpty(outDir)) outDir = Path.GetFullPath("Logs/StyleAudit");
            Directory.CreateDirectory(outDir);
            var ids = (System.Environment.GetEnvironmentVariable("WT_SHOT_MASK") ?? "kd_footman,cl_warrior").Split(',');
            GrimDioramaOverhaul.RefreshMatMasks();   // 先把刚烘焙好遮罩的兵种材质切到 _MatMask=1

            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);
            var cover = GameObject.Find(CoverBuilder.Root);
            if (cover) cover.SetActive(false);
            var boardGo = GameObject.Find(BoardBuilder.Root);
            if (!boardGo) { Debug.LogError("[WTCapture] 找不到棋盘根节点"); return; }
            boardGo.SetActive(true);
            var board = boardGo.transform;
            var blook = boardGo.GetComponent<BoardLook>();
            if (blook) blook.Apply();
            Settings.EraOverride = -1;
            Settings.Era = 0;
            var eraLook = boardGo.GetComponentInChildren<EraLook>(true);
            if (eraLook) eraLook.PreviewEra(0);
            var armPrev = board.Find(ArmyPreview.Root);
            if (armPrev) armPrev.gameObject.SetActive(false);

            foreach (var rawId in ids)
            {
                string id = rawId.Trim();
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{DemoFigures.PrefabDir}/{id}.prefab");
                if (!pf) { Debug.LogWarning($"[WTCapture] 缺少预制体 {id}"); continue; }
                var root = new GameObject("__MaskCompare");
                root.transform.SetParent(board, false);
                var temps = new System.Collections.Generic.List<Material>();
                try
                {
                    var slots = new[] { (x: -2.4f, yaw: 198f, guess: true), (x: -0.8f, yaw: 198f, guess: false), (x: 0.8f, yaw: 18f, guess: true), (x: 2.4f, yaw: 18f, guess: false) };   // 预制体 +Z 背对本机位：yaw≈180 才是正面
                    foreach (var s in slots)
                    {
                        var (pos, up) = ArmyPreview.Ground(s.x, 25.3f);
                        var go = (GameObject)PrefabUtility.InstantiatePrefab(pf, root.transform);
                        go.transform.localPosition = pos;
                        go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, s.yaw, 0);
                        go.transform.localScale = Vector3.one * 1.4f;
                        var fig = go.transform.Find("Figure");
                        if (fig) fig.rotation = Quaternion.FromToRotation(fig.up, board.up) * fig.rotation;
                        var rig = go.GetComponent<FigureRig>();
                        if (rig && rig.rider)
                        {
                            var clip = DemoFigures.Clip("troops", id, "Ready1H") ?? rig.rider.Get("Idle") ?? DemoFigures.Clip("troops", id, "Idle");
                            if (clip) clip.SampleAnimation(rig.rider.gameObject, 0.2f * Mathf.Max(0.1f, clip.length));
                        }
                        if (!s.guess) continue;
                        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                        {
                            var mats = r.sharedMaterials;
                            for (int i = 0; i < mats.Length; i++)
                            {
                                if (!mats[i] || !mats[i].HasProperty("_MatMask")) continue;
                                var c = new Material(mats[i]);
                                c.SetFloat("_MatMask", 0f);
                                temps.Add(c);
                                mats[i] = c;
                            }
                            r.sharedMaterials = mats;
                        }
                    }
                    ArmyPreview.ReleaseGround();

                    Bounds b = default;
                    bool has = false;
                    foreach (var r in root.GetComponentsInChildren<Renderer>())
                    {
                        if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
                    }
                    if (!has) continue;
                    var dir = board.TransformDirection(new Vector3(0f, 0.22f, 1f)).normalized;
                    float halfW = Mathf.Max(b.extents.x, b.extents.z) * 1.12f;
                    float dist = halfW / Mathf.Tan(0.5f * 2f * Mathf.Atan(Mathf.Tan(0.5f * 30f * Mathf.Deg2Rad) * 1.6f));
                    Shot(Path.Combine(outDir, $"11_mask_{id}.png"), b.center + dir * dist, b.center, 30f, 1600, 1000, new Color(0.30f, 0.31f, 0.33f));
                }
                finally
                {
                    Object.DestroyImmediate(root);
                    foreach (var m in temps) Object.DestroyImmediate(m);
                }
            }
            Debug.Log("[WTCapture] 材质遮罩对照截图完成 → " + outDir);
        }

        /// <summary>
        /// 12-08 MR 1:1 放大模式（TrayRig.LifeScale ≈ 91 倍）真人视角验收：站在蓝方内城门石道 (0, 40.5) 眼高 1.65 m 望向红方。
        /// 输出 12_immersive.png（平视）与 12_immersive_ground.png（看脚前 4 m）。12-08 试过随缩放加密地面平铺：PICO 级角分辨率下石子缩到亚像素、
        /// 还出横向重复条纹，反而更糊，已撤回——放大模式下原平铺的大颗粒反而更清楚。
        /// 批处理：-executeMethod WarTable.EditorTools.WTCapture.CaptureImmersive（WT_SHOT_DIR 指定输出目录）。
        /// </summary>
        public static void CaptureImmersive()
        {
            string outDir = System.Environment.GetEnvironmentVariable("WT_SHOT_DIR");
            if (string.IsNullOrEmpty(outDir)) outDir = Path.GetFullPath("Logs/StyleAudit");
            Directory.CreateDirectory(outDir);
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);
            var cover = GameObject.Find(CoverBuilder.Root);
            if (cover) cover.SetActive(false);
            var boardGo = GameObject.Find(BoardBuilder.Root);
            if (!boardGo) { Debug.LogError("[WTCapture] 找不到棋盘根节点"); return; }
            boardGo.SetActive(true);
            var board = boardGo.transform;
            var blook = boardGo.GetComponent<BoardLook>();
            if (blook) blook.Apply();
            Settings.EraOverride = -1;
            Settings.Era = 0;
            var eraLook = boardGo.GetComponentInChildren<EraLook>(true);
            if (eraLook) eraLook.PreviewEra(0);
            var armPrev = board.Find(ArmyPreview.Root);
            if (armPrev) Object.DestroyImmediate(armPrev.gameObject);
            ArmyPreview.Build();

            float s = WarTable.XR.TrayRig.LifeScale;
            board.position = Vector3.zero;
            board.rotation = Quaternion.identity;
            board.localScale = Vector3.one * (BoardMap.BoardScale * s);
            float Y = BoardMap.Yard;
            Vector3 Local(float x, float z) => new Vector3(x, BoardMap.Height(x, z), z) * Y;
            var feet = board.TransformPoint(Local(0f, 40.5f));
            var eye = feet + Vector3.up * 1.65f;
            var look = board.TransformPoint(Local(0f, 10f)) + Vector3.up * 1.2f;
            var lookDown = feet + board.TransformDirection(Vector3.back) * 4f;
            Shot(Path.Combine(outDir, "12_immersive.png"), eye, look, 70f, 1600, 1000, new Color(0.48f, 0.52f, 0.56f));
            Shot(Path.Combine(outDir, "12_immersive_ground.png"), eye, lookDown, 70f, 1600, 1000, new Color(0.48f, 0.52f, 0.56f));
            // 12-08 回头看己方主堡（蓝方主堡在 (0, 49)，石座半径 3.6 码）：约 7 米处全景 + 约 3 米处近看墙面（70° / 1600 像素 ≈ PICO 的角分辨率）
            var keepMid = board.TransformPoint(Local(0f, 49f)) + Vector3.up * 3.2f;
            var eyeKeep = board.TransformPoint(Local(3.0f, 41.0f)) + Vector3.up * 1.65f;
            Shot(Path.Combine(outDir, "12_immersive_keep.png"), eyeKeep, keepMid, 70f, 1600, 1000, new Color(0.48f, 0.52f, 0.56f));
            var eyeNear = board.TransformPoint(Local(1.2f, 43.4f)) + Vector3.up * 1.65f;
            Shot(Path.Combine(outDir, "12_immersive_keep_near.png"), eyeNear, keepMid + Vector3.down * 0.8f, 70f, 1600, 1000, new Color(0.48f, 0.52f, 0.56f));
            // 12-09 第三人称跟随：站在首发骑士 (0, 29) 身后 4 码，脚下金色光圈标出被跟的兵
            var ringGo = UnitFollow.MakeRing(board);
            ringGo.transform.localPosition = new Vector3(0f, BoardMap.Height(0f, 29f) + 0.08f, 29f) * Y;
            var unitChest = board.TransformPoint(Local(0f, 29f)) + Vector3.up * 1.1f;
            var eyeFollow = board.TransformPoint(Local(0.8f, 33f)) + Vector3.up * 1.65f;
            Shot(Path.Combine(outDir, "13_immersive_follow.png"), eyeFollow, unitChest + board.TransformDirection(Vector3.back) * 6f, 70f, 1600, 1000, new Color(0.48f, 0.52f, 0.56f));
            Object.DestroyImmediate(ringGo);
            Debug.Log($"[WTCapture] 1:1 放大模式截图完成 scale={s:0.0} → " + outDir);
        }

        static void CaptureLiveCombatAction(Transform board, string outDir)
        {
            var root = new GameObject("__LiveCombatShowcase");
            root.transform.SetParent(board, false);
            try
            {
                // 在战场中央暖米石板广场展示两组无底座英雄动态：
                // 左侧双雄全速奔跑冲锋（Tripo_run），右侧双雄持剑斧高位凌空猛劈硬撼（Tripo_slash：左蛮右骑外展武器与面容，盾牌收于外后侧）
                // WT_SHOT_PAIR=蓝,红（如 kd_footman,cl_warrior）：换成指定兵种对（12-08 写实兵种试点验收用）
                string blueId = "kd_guard", redId = "cl_guardian";
                var pair = System.Environment.GetEnvironmentVariable("WT_SHOT_PAIR");
                if (!string.IsNullOrEmpty(pair) && pair.Contains(","))
                {
                    var ps2 = pair.Split(',');
                    blueId = ps2[0].Trim(); redId = ps2[1].Trim();
                }
                var actors = new[]
                {
                    (id: blueId, x:  5.8f, z: 26.2f, yaw: -75f, clip: "Tripo_run",   t: 0.24f, scale: 1.38f),
                    (id: redId,  x:  0.8f, z: 26.2f, yaw:  95f, clip: "Tripo_run",   t: 0.42f, scale: 1.38f),
                    (id: redId,  x: -3.4f, z: 24.4f, yaw: -58f, clip: "Tripo_slash", t: 0.24f, scale: 1.42f),
                    (id: blueId, x: -7.2f, z: 24.4f, yaw:  58f, clip: "Tripo_slash", t: 0.24f, scale: 1.42f),
                };

                Vector3 clashPos = Vector3.zero;
                int clashCount = 0;
                foreach (var ac in actors)
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{DemoFigures.PrefabDir}/{ac.id}.prefab");
                    if (!pf) continue;
                    var (pos, up) = ArmyPreview.Ground(ac.x, ac.z);
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(pf, root.transform);
                    go.transform.localPosition = pos;
                    go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, ac.yaw, 0);
                    go.transform.localScale = Vector3.one * ac.scale;

                    var fig = go.transform.Find("Figure");
                    if (fig) fig.rotation = Quaternion.FromToRotation(fig.up, board.up) * fig.rotation;

                    var rig = go.GetComponent<FigureRig>();
                    if (rig && rig.rider)
                    {
                        // 没有 Tripo 预设动作的兵种（写实重生成只带原版 50 段）退回原版同类动作
                        string alt = ac.clip == "Tripo_run" ? "Run" : "Chop1H";
                        var clip = rig.rider.Get(ac.clip) ?? DemoFigures.Clip("troops", ac.id, ac.clip)
                                   ?? rig.rider.Get(alt) ?? DemoFigures.Clip("troops", ac.id, alt) ?? DemoFigures.Clip("troops", ac.id, "Ready1H");
                        if (clip) clip.SampleAnimation(rig.rider.gameObject, ac.t * Mathf.Max(0.1f, clip.length));
                        var ik = rig.rider.GetComponent<FigureHandIK>();
                        if (ik)
                        {
                            ik.Init(fig ? fig : go.transform);
                            ik.Apply(0.016f, fig ? fig : go.transform, go.transform.forward, false, null, 0f);
                        }
                    }

                    if (ac.clip == "Tripo_slash")
                    {
                        clashPos += pos;
                        clashCount++;
                    }
                }
                ArmyPreview.ReleaseGround();

                // 在右侧剑斧交锋点缀柔和透明火星四溅粒子特效（避免硬边几何球体）
                if (clashCount > 0)
                {
                    var spGo = new GameObject("ClashSpark");
                    spGo.transform.SetParent(root.transform, false);
                    spGo.transform.localPosition = clashPos / clashCount + new Vector3(0f, 0.018f, 0.004f);

                    var puff = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_WarTable/Art/Generated/SoftPuff.png");
                    var sparkMat = new Material(Shader.Find("WarTable/SoftParticle"));
                    if (puff) sparkMat.SetTexture("_MainTex", puff);
                    sparkMat.SetColor("_BaseColor", Color.white);
                    sparkMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    sparkMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);

                    var ps = spGo.AddComponent<ParticleSystem>();
                    var main = ps.main;
                    main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                    main.simulationSpace = ParticleSystemSimulationSpace.Local;
                    main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.42f);
                    main.startSpeed = new ParticleSystem.MinMaxCurve(0.022f, 0.055f);
                    main.startSize = new ParticleSystem.MinMaxCurve(0.0014f, 0.0038f);
                    main.startColor = new ParticleSystem.MinMaxGradient(
                        new Color(1f, 0.94f, 0.55f, 0.95f),
                        new Color(1f, 0.45f, 0.12f, 0.95f));
                    main.maxParticles = 32;

                    var sh = ps.shape;
                    sh.shapeType = ParticleSystemShapeType.Sphere;
                    sh.radius = 0.002f;

                    var em = ps.emission;
                    em.rateOverTime = 0f;
                    em.SetBursts(new[] { new ParticleSystem.Burst(0f, 22) });

                    var col = ps.colorOverLifetime;
                    col.enabled = true;
                    var grad = new Gradient();
                    grad.SetKeys(
                        new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.55f, 0.15f), 1f) },
                        new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0f, 1f) });
                    col.color = grad;

                    var psRenderer = spGo.GetComponent<ParticleSystemRenderer>();
                    psRenderer.sharedMaterial = sparkMat;
                    psRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    psRenderer.receiveShadows = false;

                    ps.Simulate(0.14f, true, true);
                }

                // 相机设在南高地开阔广场正上方近距斜角：无障碍近看 4 名无底座英雄全姿冲锋拼杀，背后映衬石墙垛口、中央战旗高台与氏族要塞主堡
                var camPos = board.TransformPoint(new Vector3(-0.015f, 0.088f, 0.375f));
                var lookAt = board.TransformPoint(new Vector3(-0.015f, 0.030f, 0.180f));
                Shot(Path.Combine(outDir, "08_live_combat_action.png"), camPos, lookAt, 46f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static void CaptureMobaLiveBattle(Transform board, string outDir)
        {
            var view = Object.FindFirstObjectByType<BattleView>(FindObjectsInactive.Include);
            if (!view)
            {
                Debug.LogWarning("[WTCapture] 未找到 BattleView，跳过 09_moba_battle_live.png 拍摄");
                return;
            }
            var oldEra = Settings.Era;
            try
            {
                Settings.Era = 0;
                var terrain = new BoardTerrain(BoardMap.Half);
                var plan = Deploy.DefaultPlan(Scenario.DefaultArmies, terrain, 48.0);
                var (battle, _) = Scenario.SetupBattle(Scenario.DefaultArmies, null, seed: 7, distance: 48.0, plan: plan, terrain: terrain);
                var ai = new WarTable.Sim.AI(battle);
                var allGroups = new System.Collections.Generic.List<string>(Groups.All);
                ai.SetOrder(0, allGroups, Orders.Auto, 0, 0, 0);
                ai.SetOrder(1, allGroups, Orders.Auto, 0, 0, 0);

                view.Build(battle, board);
                const float dt = 1f / 30f;
                int towerShotsSeen = 0;

                // 步进至约 18~28 秒，确保双路箭楼巨弩发射火焰弩箭、战旗高台激烈争夺且有充足同屏交火
                for (int step = 0; step < 900; step++)
                {
                    ai.Update(dt);
                    battle.Step(dt);
                    view.Sync(dt, battle.Events);

                    bool shotThisStep = false;
                    foreach (var ev in battle.Events)
                        if (ev is TowerShotEvent) { towerShotsSeen++; shotThisStep = true; }

                    if (battle.Time >= 18.0 && (shotThisStep || battle.Time >= 26.0))
                        break;
                }

                var camPos = board.TransformPoint(new Vector3(0.10f, 0.46f, 0.56f));
                var lookAt = board.TransformPoint(new Vector3(-0.04f, 0.02f, -0.04f));
                if (battle.Moba != null && view.mobaView)
                {
                    var eyeGo = new GameObject("__TmpMobaEye");
                    eyeGo.transform.position = camPos;
                    view.mobaView.ApplySnapshot(battle.Moba, eyeGo.transform);
                    Object.DestroyImmediate(eyeGo);
                }

                foreach (var ps in board.GetComponentsInChildren<ParticleSystem>(true))
                    if (ps.gameObject.activeInHierarchy) ps.Simulate(0.35f, true, false);

                Shot(Path.Combine(outDir, "09_moba_battle_live.png"), camPos, lookAt, 56f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));
                Debug.Log($"[WTCapture] MOBA 实时策略战况已拍 t={battle.Time:F2}s, 塔炮发射={towerShotsSeen}");
            }
            finally
            {
                view.Clear();
                if (view.mobaView) view.mobaView.ResetArena();
                Settings.Era = oldEra;
            }
        }

        static void CaptureMobaGameplayHud(Transform board, string outDir)
        {
            var view = Object.FindFirstObjectByType<BattleView>(FindObjectsInactive.Include);
            var wg = Object.FindFirstObjectByType<WarGame>(FindObjectsInactive.Include);
            if (!view || !wg) return;

            var oldEra = Settings.Era;
            var createdHud = false;
            var hud = wg.hud ? wg.hud : Object.FindFirstObjectByType<BattleHUD>(FindObjectsInactive.Include);
            if (!hud)
            {
                hud = new GameObject("__TmpBattleHUD").AddComponent<BattleHUD>();
                hud.game = wg;
                createdHud = true;
            }
            var sky = wg.skyUltimate ? wg.skyUltimate : Object.FindFirstObjectByType<SkyUltimateSpectacle>(FindObjectsInactive.Include);
            bool createdSky = false;
            if (!sky) { sky = new GameObject("__TmpSky").AddComponent<SkyUltimateSpectacle>(); createdSky = true; }

            var eyeGo = new GameObject("__TmpHudEye");
            try
            {
                Settings.Era = 0;
                var terrain = new BoardTerrain(BoardMap.Half);
                var plan = Deploy.DefaultPlan(Scenario.DefaultArmies, terrain, 48.0);
                var (battle, _) = Scenario.SetupBattle(Scenario.DefaultArmies, null, seed: 7, distance: 48.0, plan: plan, terrain: terrain);
                var ai = new WarTable.Sim.AI(battle);
                var cmd = new WarTable.Command.BattleCommand(battle, ai, plan.Blocks, () => battle.Deploying = false);
                cmd.Exec("fight");

                // 给蓝方配齐高光战况：军功 100 满能天剑就绪、多支部队点指不同 MOBA 目标、拆毁一座塔
                var redW1 = battle.Moba!.Structures.Find(s => s.Id == "tower_1_w1")!;
                var mtStruct = cmd.MobaTargetAt(new WarTable.Command.P2(redW1.Cx, redW1.Cz));
                var mtAltar = cmd.MobaTargetAt(new WarTable.Command.P2(battle.Moba.Altar.Cx, battle.Moba.Altar.Cz));
                if (mtStruct.HasValue) cmd.ExecMobaOrder(Groups.Inf, mtStruct.Value);
                if (mtAltar.HasValue) cmd.ExecMobaOrder(Groups.Cav, mtAltar.Value);

                view.Build(battle, board);
                const float dt = 1f / 30f;
                for (int i = 0; i < 660; i++)
                {
                    ai.Update(dt);
                    battle.Step(dt);
                    view.Sync(dt, battle.Events);
                }
                battle.Moba.AddMerit(0, 100.0);
                cmd.Say(Loc.T("say.ultCast"), true);

                var camPos = new Vector3(0f, 0.56f, 1.08f);
                var lookAt = board.TransformPoint(new Vector3(0f, 0.05f, -0.06f));
                eyeGo.transform.position = camPos;
                eyeGo.transform.LookAt(lookAt);

                if (view.mobaView) view.mobaView.ApplySnapshot(battle.Moba, eyeGo.transform);
                if (wg.field)
                {
                    wg.field.board = board;
                    wg.field.view = view;
                    wg.field.Tick(cmd, false, null);
                }

                // 叠加天剑高空魔法阵+光柱实景展示（偏向东翼高地前，与居中战略 HUD 错落映衬不互相遮挡）
                sky.PreviewStaticAt(board, 0.42f, true, new Vector3(-0.34f, 0.015f, -0.18f));

                hud.game = wg;
                hud.CaptureOverride = (battle, cmd, (float)battle.Time, false);
                hud.CaptureRefreshNow(eyeGo.transform);

                foreach (var ps in board.GetComponentsInChildren<ParticleSystem>(true))
                    if (ps.gameObject.activeInHierarchy) ps.Simulate(0.35f, true, false);

                Shot(Path.Combine(outDir, "10_moba_gameplay_hud.png"), camPos, lookAt, 56f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));
                Debug.Log($"[WTCapture] MOBA 战略 HUD + 战术点指 + 天剑高光已拍 t={battle.Time:F2}s");
            }
            finally
            {
                hud.CaptureOverride = null;
                if (hud && !createdHud) hud.gameObject.SetActive(false);
                if (createdHud && hud) Object.DestroyImmediate(hud.gameObject);
                sky.HideAndReset();
                if (createdSky && sky) Object.DestroyImmediate(sky.gameObject);
                if (wg.field) wg.field.HideAll();
                Object.DestroyImmediate(eyeGo);
                view.Clear();
                if (view.mobaView) view.mobaView.ResetArena();
                Settings.Era = oldEra;
            }
        }

        static GameObject BuildEraPreview(Transform board, string eraFolder)
        {
            var root = new GameObject("__EraPreview_" + eraFolder);
            root.transform.SetParent(board, false);
            var rnd = new System.Random(7);
            foreach (var b in Troops.Opening)
            {
                var d = Troops.Get(b.troop);
                var path = DemoFigures.PrefabPath(b.troop, eraFolder);
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>(path)
                         ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{DemoFigures.PrefabDir}/{b.troop}.prefab");
                if (!pf) continue;
                foreach (var s in Troops.LineSlots(b))
                {
                    float x = s.x + ((float)rnd.NextDouble() - 0.5f) * 0.25f;
                    float z = s.y + ((float)rnd.NextDouble() - 0.5f) * 0.25f;
                    var (pos, up) = ArmyPreview.Ground(x, z);
                    float yaw = (d.team == 0 ? 180f : 0f) + ((float)rnd.NextDouble() - 0.5f) * 10f;
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(pf, root.transform);
                    DemoFigures.Pose(go, b.troop, (float)rnd.NextDouble() * 0.6f);
                    go.transform.localPosition = pos;
                    go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, yaw, 0);
                    var fig = go.transform.Find("Figure");
                    if (fig) fig.rotation = Quaternion.FromToRotation(fig.up, go.transform.parent.up) * fig.rotation;
                }
            }
            ArmyPreview.ReleaseGround();
            return root;
        }
    }
}
