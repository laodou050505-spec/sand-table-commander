using System.IO;
using System.Reflection;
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
        public static readonly Vector3 SeatEye = new Vector3(0f, 0.48f, 0.94f);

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
                var applyEra = typeof(EraLook).GetMethod("Apply", BindingFlags.Instance | BindingFlags.NonPublic);

                // 2. 中古（剑盾）欧美卡通主战场全景 & 近景特写
                Settings.EraOverride = -1;
                Settings.Era = 0;
                if (eraLook && applyEra != null) applyEra.Invoke(eraLook, new object[] { 0 });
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

                // 45° 立体生态浮岛奇观全景：完整展现 6 层倒锥岩壁、青蓝魔晶、双悬空飞瀑直泻云海与环绕卫星小浮岛
                var panoPos = new Vector3(1.08f, 0.48f, 1.56f);
                var panoLook = new Vector3(0f, -0.10f, -0.02f);
                Shot(Path.Combine(outDir, "02c_island_panorama.png"), panoPos, panoLook, 50f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));

                // 中古卡通主战场近景（3/4 电影视角聚焦宏伟城墙、中央铁钉大城门、门前锤盾攻城阵、右侧云梯与城头红军弓手）
                var medClosePos = board.transform.TransformPoint(new Vector3(-0.18f, 0.145f, 0.17f));
                var medCloseLook = board.transform.TransformPoint(new Vector3(-0.01f, 0.045f, -0.095f));
                Shot(Path.Combine(outDir, "02b_medieval_closeup.png"), medClosePos, medCloseLook, 44f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));

                // 2f. 真实 45 秒模拟高潮战况实时大片（重锤破门瞬间 + 步兵爬梯登城肉搏 + 弓矢齐发 + 骑士绕翼/穿门冲锋）
                if (armPrev) armPrev.gameObject.SetActive(false);
                CaptureSiegeLiveBattle(board.transform, outDir);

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

                // 3. 深空（战役主打）沙盘全景 + 4. 深空兵种近景特写
                Settings.Era = 4;
                if (eraLook && applyEra != null) applyEra.Invoke(eraLook, new object[] { 4 });
                var spacePreview = BuildEraPreview(board.transform, "space");
                if (armPrev) armPrev.gameObject.SetActive(false);
                Seat(Path.Combine(outDir, "03_board_space.png"), 54f);

                // 兵种近景：贴近我军前排与骑兵/机甲
                var closePos = board.transform.TransformPoint(new Vector3(0.18f, 0.14f, 0.42f));
                var closeLook = board.transform.TransformPoint(new Vector3(-0.02f, 0.04f, 0.16f));
                Shot(Path.Combine(outDir, "04_troops_closeup.png"), closePos, closeLook, 40f, 1600, 1000, new Color(0.12f, 0.13f, 0.16f));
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
                    (id: "kd_guard", x: -16.0f, z: 4.5f, yaw: -25f, poseT: 0.22f, scale: 1.32f),
                    (id: "cl_guardian", x: -23.0f, z: 2.8f, yaw: 30f, poseT: 0.35f, scale: 1.32f),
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

                // 贴近双英雄特写（略抬机位确保两英雄双脚全露不被山坡遮腿，延长视线完整带出蓝顶哨塔城堡与燃烧骑士火盆）
                var camPos = board.TransformPoint(new Vector3(-0.140f, 0.125f, 0.245f));
                var lookAt = board.TransformPoint(new Vector3(-0.225f, 0.048f, -0.02f));
                Shot(Path.Combine(outDir, "07_hero_slice_showcase.png"), camPos, lookAt, 44f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));
            }
            finally
            {
                Object.DestroyImmediate(showcaseRoot);
            }
        }

        static void CaptureLiveCombatAction(Transform board, string outDir)
        {
            var root = new GameObject("__LiveCombatShowcase");
            root.transform.SetParent(board, false);
            try
            {
                // 在战场中央暖米石板广场展示两组无底座英雄动态：
                // 左侧双雄全速奔跑冲锋（Tripo_run），右侧双雄持剑斧高位凌空猛劈硬撼（Tripo_slash：左蛮右骑外展武器与面容，盾牌收于外后侧）
                var actors = new[]
                {
                    (id: "kd_guard",    x:  6.2f, z: 3.8f, yaw: -75f, clip: "Tripo_run",   t: 0.24f, scale: 1.38f),
                    (id: "cl_guardian", x:  0.8f, z: 3.8f, yaw:  95f, clip: "Tripo_run",   t: 0.42f, scale: 1.38f),
                    (id: "cl_guardian", x: -3.6f, z: 1.5f, yaw: -58f, clip: "Tripo_slash", t: 0.24f, scale: 1.42f),
                    (id: "kd_guard",    x: -7.6f, z: 1.5f, yaw:  58f, clip: "Tripo_slash", t: 0.24f, scale: 1.42f),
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
                        var clip = rig.rider.Get(ac.clip) ?? DemoFigures.Clip("troops", ac.id, ac.clip) ?? DemoFigures.Clip("troops", ac.id, "Ready1H");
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

                // 相机设在战场前方石板路上方近距斜仰角：近看 4 名无底座英雄跑动/劈砍全姿，远眺燃烧骑士雕像火盆 + 暖米石桥与秋林
                var camPos = board.TransformPoint(new Vector3(-0.015f, 0.068f, 0.175f));
                var lookAt = board.TransformPoint(new Vector3(-0.018f, 0.022f, 0.01f));
                Shot(Path.Combine(outDir, "08_live_combat_action.png"), camPos, lookAt, 45f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        static void CaptureSiegeLiveBattle(Transform board, string outDir)
        {
            var view = Object.FindFirstObjectByType<BattleView>(FindObjectsInactive.Include);
            if (!view)
            {
                Debug.LogWarning("[WTCapture] 未找到 BattleView，跳过 09_siege_battle_live.png 拍摄");
                return;
            }
            var oldEra = Settings.Era;
            try
            {
                Settings.Era = 0;
                var terrain = new BoardTerrain(40.0);
                var plan = Deploy.DefaultPlan(Scenario.DefaultArmies, terrain, 34.0);
                var (battle, _) = Scenario.SetupBattle(Scenario.DefaultArmies, null, seed: 7, distance: 34.0, plan: plan, terrain: terrain);
                var ai = new WarTable.Sim.AI(battle);
                var allGroups = new System.Collections.Generic.List<string>(Groups.All);
                ai.SetOrder(0, allGroups, Orders.Auto, 0, 0, 0);
                ai.SetOrder(1, allGroups, Orders.Auto, 0, 0, 0);

                view.Build(battle, board);
                var wall = terrain.Wall;
                const float dt = 1f / 30f;
                float afterBreak = -1f;

                for (int step = 0; step < 720; step++)
                {
                    ai.Update(dt);
                    battle.Step(dt);
                    view.Sync(dt, battle.Events);

                    if (wall != null && !wall.GateClosed)
                    {
                        if (afterBreak < 0f) afterBreak = 0f;
                        else afterBreak += dt;
                        if (afterBreak >= 2.35f) break;
                    }
                    else if (battle.Time >= 18.0)
                    {
                        break;
                    }
                }

                if (wall != null && view.gateView)
                    view.gateView.SetInstantState(wall.GateHp, wall.GateMaxHp, !wall.GateClosed);

                foreach (var ps in board.GetComponentsInChildren<ParticleSystem>(true))
                    if (ps.gameObject.activeInHierarchy) ps.Simulate(0.35f, true, false);

                var camPos = board.TransformPoint(new Vector3(0.22f, 0.24f, 0.27f));
                var lookAt = board.TransformPoint(new Vector3(0.01f, 0.045f, -0.105f));
                Shot(Path.Combine(outDir, "09_siege_battle_live.png"), camPos, lookAt, 54f, 1600, 1000, new Color(0.48f, 0.76f, 0.96f));
                Debug.Log($"[WTCapture] 攻城实时战况已拍 t={battle.Time:F2}s gateClosed={wall?.GateClosed}");
            }
            finally
            {
                view.Clear();
                if (view.gateView) view.gateView.ResetGate();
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
                bool onWall = BoardMap.SiegeEnabled && d.team == 1 && !d.mounted && Mathf.Abs(b.z - BoardMap.WallZ) < 1.0f;
                foreach (var s in Troops.LineSlots(b))
                {
                    float x = s.x + (onWall ? 0f : ((float)rnd.NextDouble() - 0.5f) * 0.25f);
                    float z = s.y + (onWall ? 0f : ((float)rnd.NextDouble() - 0.5f) * 0.25f);
                    var (pos, up) = onWall
                        ? (new Vector3(x, BoardMap.WallTopY, z) * BoardMap.Yard, Vector3.up)
                        : ArmyPreview.Ground(x, z);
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
