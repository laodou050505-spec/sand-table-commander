using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using WarTable.Command;
using WarTable.Game;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 桌面实机自动化试玩与体检脚本：
    /// 1) 检测到 /tmp/wt_run_playtest.flag 或从菜单触发后，自动打开 Board.unity、聚焦 Game 视图并进入 Play Mode；
    /// 2) 实机走完封面 -> 布阵（检查默认第一眼视角 + 沙盘全景）-> 战略点指 -> 开战 -> 局中伏击/补给抢夺 ->
    ///    天剑爆发 -> 中后期推塔全流程，对每阶段真实 GameView 截屏；
    /// 3) 统计 FPS、Console Error/Exception 与战况指标写入 /tmp/wt_playtest_report.txt，并在结束时保留在舒适的布阵可玩局面。
    /// </summary>
    [InitializeOnLoad]
    public static class LivePlaytest
    {
        const string FlagFile = "/tmp/wt_run_playtest.flag";
        const string SessionKey = "WT_LIVE_PLAYTEST_PENDING";
        const string ShotDir = "/Users/mengmeile/.gemini/antigravity/brain/fa20dc8d-bd2c-4928-be65-ba9c2b3e912c/shots_playtest";
        const string ReportFile = "/tmp/wt_playtest_report.txt";

        static bool s_flagHandled;

        static LivePlaytest()
        {
            Debug.Log("[LivePlaytest] 静态构造注册 EditorApplication.update 监听");
            EditorApplication.update -= CheckAutoStart;
            EditorApplication.update += CheckAutoStart;
        }

        static void CheckAutoStart()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (EditorApplication.isPlaying && SessionState.GetBool(SessionKey, false))
                {
                    SessionState.SetBool(SessionKey, false);
                    Debug.Log("[LivePlaytest] 已进入 Play Mode，启动 LivePlaytestRunner");
                    LaunchRunner();
                }
                return;
            }

            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;

            if (!s_flagHandled && File.Exists(FlagFile))
            {
                s_flagHandled = true;
                Debug.Log("[LivePlaytest] 检测到自动试玩标记文件，准备触发 StartPlaytest");
                try { File.Delete(FlagFile); } catch { }
                StartPlaytest();
            }
        }

        [MenuItem("WarTable/测试/启动 MOBA 实机自动试玩")]
        public static void StartPlaytest()
        {
            s_flagHandled = true;
            if (File.Exists(FlagFile))
            {
                try { File.Delete(FlagFile); } catch { }
            }
            if (EditorApplication.isPlaying)
            {
                Debug.Log("[LivePlaytest] StartPlaytest: 已处于 Play Mode");
                return;
            }

            Debug.Log("[LivePlaytest] StartPlaytest: 打开 Board.unity 并进入 Play Mode");
            if (EditorSceneManager.GetActiveScene().path != "Assets/_WarTable/Scenes/Board.unity")
                EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);

            var gvType = typeof(Editor).Assembly.GetType("UnityEditor.GameView");
            if (gvType != null)
            {
                var gv = EditorWindow.GetWindow(gvType);
                gv.Focus();
            }

            SessionState.SetBool(SessionKey, true);
            EditorApplication.isPlaying = true;
        }

        static void LaunchRunner()
        {
            if (UnityEngine.Object.FindAnyObjectByType<LivePlaytestRunner>()) return;
            var go = new GameObject("[LivePlaytestRunner]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            var runner = go.AddComponent<LivePlaytestRunner>();
            runner.BeginRun(ShotDir, ReportFile);
        }
    }

    /// <summary>Play Mode 下的实机驱动与截图体检组件。</summary>
    public sealed class LivePlaytestRunner : MonoBehaviour
    {
        string outDir;
        string reportPath;

        int frames;
        float fpsAcc;
        float minFps = 999f;
        readonly List<float> fightFpsSamples = new(4096);
        int fightFrames;
        float fightFpsAcc;
        float fightMinFps = 999f;
        bool capturingShot;
        string peakRenderStats = "未采集";
        WarGame gameRef;
        readonly List<string> runtimeErrors = new();
        readonly List<string> notes = new();

        int seenTowerShots, seenSlams, seenTaunts, seenRoots, seenAmbushes, seenRunes, seenAltarCaptures, seenUltimates, seenEnemyIntents, seenReinforcements;
        int seenDragons, seenColossusAwakens, seenColossusTelegraphs, seenColossusStrikes, seenColossusInterrupts;
        int maxStealthedCount;
        WarGame eventSubGame;

        public void BeginRun(string shotDir, string reportFile)
        {
            outDir = shotDir;
            reportPath = reportFile;
            Directory.CreateDirectory(outDir);
            Application.logMessageReceived += OnLog;
            StartCoroutine(RunRoutine());
        }

        void OnDestroy()
        {
            Application.logMessageReceived -= OnLog;
            if (eventSubGame) eventSubGame.OnBattleEvent -= HandleBattleEvent;
        }

        void HandleBattleEvent(BattleEvent ev)
        {
            switch (ev)
            {
                case TowerShotEvent: seenTowerShots++; break;
                case HammerSlamEvent: seenSlams++; break;
                case TowerTauntEvent: seenTaunts++; break;
                case SpearRootEvent: seenRoots++; break;
                case AmbushEvent: seenAmbushes++; break;
                case RunePickupEvent: seenRunes++; break;
                case AltarCaptureEvent: seenAltarCaptures++; break;
                case CommanderUltimateEvent: seenUltimates++; break;
                case EnemyIntentEvent: seenEnemyIntents++; break;
                case ReinforceSummonEvent: seenReinforcements++; break;
                case DragonStrikeEvent: seenDragons++; break;
                case ColossusAwakenEvent: seenColossusAwakens++; break;
                case ColossusTelegraphEvent: seenColossusTelegraphs++; break;
                case ColossusStrikeEvent: seenColossusStrikes++; break;
                case ColossusInterruptEvent: seenColossusInterrupts++; break;
            }
        }

        void OnLog(string cond, string trace, LogType type)
        {
            if (type is LogType.Error or LogType.Exception or LogType.Assert)
                runtimeErrors.Add($"[{type}] {cond}");
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt > 1e-4f)
            {
                float inst = 1f / dt;
                frames++;
                fpsAcc += dt;
                if (frames > 15 && inst < minFps) minFps = inst;

                var game = gameRef ? gameRef : (gameRef = FindAnyObjectByType<WarGame>());
                if (!capturingShot && game && game.Now == WarGame.Phase.Fight)
                {
                    fightFrames++;
                    fightFpsAcc += dt;
                    if (fightFrames > 5)
                    {
                        fightFpsSamples.Add(inst);
                        if (inst < fightMinFps) fightMinFps = inst;
                    }
                }
            }
        }

        void LateUpdate()
        {
            var game = gameRef ? gameRef : (gameRef = FindAnyObjectByType<WarGame>());
            var b = game ? game.Battle : null;
            if (b == null) return;
            int stealthNow = 0;
            foreach (var a in b.Agents) if (a.Alive && !a.Gone && a.Stealthed) stealthNow++;
            if (stealthNow > maxStealthedCount) maxStealthedCount = stealthNow;
        }

        IEnumerator CaptureShot(string fileName, WarGame game)
        {
            capturingShot = true;
            string fullPath = Path.Combine(outDir, fileName);
            if (File.Exists(fullPath)) File.Delete(fullPath);
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(fullPath);

            float waited = 0f;
            while (waited < 2.2f && (!File.Exists(fullPath) || new FileInfo(fullPath).Length < 2048))
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!File.Exists(fullPath) || new FileInfo(fullPath).Length < 2048)
            {
                // 若 macOS GameView 被系统遮挡导致 ScreenCapture 延迟，使用主视角相机渲染同分辨率兜底确保有画面审阅
                var cam = FlyCam.View(game && game.previewCamera ? game.previewCamera : Camera.main);
                if (cam)
                {
                    var rt = new RenderTexture(1600, 1000, 24, RenderTextureFormat.ARGB32);
                    var prev = cam.targetTexture;
                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(1600, 1000, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, 1600, 1000), 0, 0);
                    tex.Apply();
                    File.WriteAllBytes(fullPath, tex.EncodeToPNG());
                    RenderTexture.active = null;
                    cam.targetTexture = prev;
                    Destroy(rt);
                    Destroy(tex);
                    notes.Add($"{fileName}: 使用 FlyCam RenderTexture 兜底抓取");
                }
            }
            yield return null;
            capturingShot = false;
        }

        IEnumerator RunRoutine()
        {
            yield return null;
            var game = FindAnyObjectByType<WarGame>();
            if (!game)
            {
                runtimeErrors.Add("场景中未找到 WarGame 组件！");
                WriteReport(null, 0);
                yield break;
            }
            eventSubGame = game;
            game.OnBattleEvent += HandleBattleEvent;

            // 1. 封面阶段（等待开场动画展示完整）
            yield return new WaitForSecondsRealtime(2.2f);
            yield return CaptureShot("pt_01_cover.png", game);

            // 2. 进入中古 MOBA 单局布阵：验证未完成教学时地面高亮/虚线正常弹出、桌面默认俯瞰机位、齐整铭牌与右台纹章
            bool prevTutDone = Tutorial.Done;
            Tutorial.Done = false;
            Settings.Era = 0;
            game.Begin();
            yield return new WaitForSecondsRealtime(1.0f);
            yield return CaptureShot("pt_02a_deploy_rawcam.png", game);
            Tutorial.Done = prevTutDone;

            var fly = FindAnyObjectByType<EditorFlyCam>();
            if (fly)
            {
                var pLocal = game.board ? game.board.InverseTransformPoint(fly.transform.position) : fly.transform.position;
                notes.Add($"默认桌面布阵机位(boardLocal)=({pLocal.x:F2}, {pLocal.y:F2}, {pLocal.z:F2})");
            }

            // 3. 布阵阶段 4 分队策略分工点指：攻城队+远程队直取红西一塔、奇兵队夺中央战旗、枪阵队扼守蓝东外塔前卡口草丛
            var cmd = game.Command;
            var moba = game.Battle?.Moba;
            if (cmd != null && moba != null)
            {
                var redW1 = moba.Structures.Find(s => s.Id == "tower_1_w1");
                if (redW1 != null)
                {
                    var mtS = cmd.MobaTargetAt(new P2(redW1.Cx, redW1.Cz));
                    if (mtS.HasValue)
                    {
                        cmd.ExecMobaOrder(Groups.Inf, mtS.Value);
                        cmd.ExecMobaOrder(Groups.Arch, mtS.Value);
                    }
                }
                var mtA = cmd.MobaTargetAt(new P2(moba.Altar.Cx, moba.Altar.Cz));
                if (mtA.HasValue) cmd.ExecMobaOrder(Groups.Cav, mtA.Value);

                var blueE1 = moba.Structures.Find(s => s.Id == "tower_0_e1");
                if (blueE1 != null && moba.Bushes.Count > 0)
                {
                    MobaBushZone eastGateBush = moba.Bushes[0];
                    double bestD = double.MaxValue;
                    foreach (var bz in moba.Bushes)
                    {
                        double d = (bz.Cx - blueE1.Cx) * (bz.Cx - blueE1.Cx) + (bz.Cz - blueE1.Cz) * (bz.Cz - blueE1.Cz);
                        if (d < bestD) { bestD = d; eastGateBush = bz; }
                    }
                    var mtH = cmd.MobaTargetAt(new P2(eastGateBush.Cx, eastGateBush.Cz));
                    if (mtH.HasValue) cmd.ExecMobaOrder(Groups.Ha, mtH.Value);
                }
            }
            yield return new WaitForSecondsRealtime(0.6f);
            yield return CaptureShot("pt_03_deploy_orders.png", game);

            // 4. 按下开战，真实流速观察前期交锋（至 sim t >= 16.5s：含黑曜巨神 15s 破地参战呈现）
            game.StartFight();
            float deadline = Time.realtimeSinceStartup + 35f;
            while (game.Battle != null && game.Battle.Time < 16.5 && !game.Battle.Winner.HasValue && Time.realtimeSinceStartup < deadline)
                yield return null;
            peakRenderStats = $"Screen={Screen.width}x{Screen.height}, DrawCalls={UnityStats.drawCalls}, SetPass={UnityStats.setPassCalls}, SRPCalls={UnityStats.srpBatcherDrawCalls}, InstBatches={UnityStats.instancedBatches}(InstCalls={UnityStats.instancedBatchedDrawCalls}), DynBatches={UnityStats.dynamicBatches}, Tris={UnityStats.triangles}, Verts={UnityStats.vertices}";
            yield return CaptureShot("pt_04_fight_early.png", game);

            // 4b. 近景拉近镜头检查前线士兵动作、双手武器 IK、刀光与火花特效
            if (fly && game.board && game.Battle != null && !game.Battle.Winner.HasValue)
            {
                Vector3 focusLocal = new Vector3(0.32f, 0.02f, -0.05f);
                Agent pick = null;
                foreach (var a in game.Battle.Agents)
                {
                    if (!a.Alive || a.Gone || AgentOps.Mounted(a)) continue;
                    if (a.Action.Kind == "attack") { pick = a; break; }
                    if (pick == null && AgentOps.SpeedOf(a) > 0.5) pick = a;
                }
                if (pick != null)
                    focusLocal = new Vector3(-(float)pick.X, (float)pick.Y + 1.2f, (float)pick.Z) * BoardMap.Yard;
                Vector3 targetW = game.board.TransformPoint(focusLocal);
                Vector3 eyeW = game.board.TransformPoint(focusLocal + new Vector3(0.08f, 0.14f, 0.22f));
                fly.Look(eyeW, targetW);
                yield return null;
                yield return CaptureShot("pt_04b_troops_closeup.png", game);
                fly.Look(game.board.TransformPoint(new Vector3(0f, 0.72f, 1.18f)), game.board.TransformPoint(new Vector3(0f, 0.02f, -0.04f)));
                yield return null;
            }

            // 5. 局中实时沙盘点指（sim t >= 19.5s 伏击+抢补给+35功召援 -> pt_05；随后等待约 29s 巨神蓄力 + 5.5s 砸地高潮抓拍 pt_05b）
            deadline = Time.realtimeSinceStartup + 20f;
            while (game.Battle != null && game.Battle.Time < 19.5 && !game.Battle.Winner.HasValue && Time.realtimeSinceStartup < deadline)
                yield return null;
            cmd = game.Command;
            moba = game.Battle?.Moba;
            bool didSummon = false;
            if (cmd != null && moba != null && !game.Battle!.Winner.HasValue)
            {
                var bush = moba.Bushes[2];
                var mtB = cmd.MobaTargetAt(new P2(bush.Cx, bush.Cz));
                if (mtB.HasValue) cmd.ExecMobaOrder(Groups.Arch, mtB.Value);

                var activeRune = moba.Runes.Find(r => r.Active) ?? moba.Runes.Find(r => r.Id == "haste");
                if (activeRune != null)
                {
                    var mtR = cmd.MobaTargetAt(new P2(activeRune.Cx, activeRune.Cz));
                    if (mtR.HasValue) cmd.ExecMobaOrder(Groups.Cav, mtR.Value);
                }

                float summonDeadline = Time.realtimeSinceStartup + 8f;
                while (game.Battle != null && !game.Battle.Winner.HasValue
                    && game.Battle.Moba != null && game.Battle.Moba.Economy[0].Gold < 45.0
                    && game.Battle.Time < 21.5 && Time.realtimeSinceStartup < summonDeadline)
                    yield return null;

                if (game.Battle != null && game.Battle.Moba != null && !game.Battle.Winner.HasValue)
                {
                    double goldNow = game.Battle.Moba.Economy[0].Gold;
                    var planNow = game.Battle.Moba.ActiveEnemyPlan;
                    int lane = planNow == MobaState.EnemyPlanKind.PushEast ? 1 : -1;
                    didSummon = goldNow >= 45.0 && cmd.SummonReinforcement("spear", lane);
                    int cInf = cmd.CountGroup(Groups.Inf), cArch = cmd.CountGroup(Groups.Arch), cCav = cmd.CountGroup(Groups.Cav), cHa = cmd.CountGroup(Groups.Ha);
                    notes.Add($"45金造兵(t={game.Battle.Time:F2}s): ok={didSummon}, lane={lane}, 军费={goldNow:F1}, 蓝主力=[攻:{cInf},远:{cArch},奇:{cCav},枪:{cHa}]");
                }
            }
            yield return CaptureShot("pt_05_fight_tactics.png", game);

            // 等待黑曜巨神约 29s 开始蓄力 + 5.5s 重砸触发 ColossusStrikeEvent 并在 0.28s 爆炸高潮点抓拍熔岩爆破
            int strikesBefore = seenColossusStrikes;
            float slamDeadline = Time.realtimeSinceStartup + 24f;
            while (game.Battle != null && !game.Battle.Winner.HasValue && seenColossusStrikes == strikesBefore && Time.realtimeSinceStartup < slamDeadline)
                yield return null;
            if (seenColossusStrikes > strikesBefore)
                yield return new WaitForSecondsRealtime(0.28f);
            yield return CaptureShot("pt_05b_colossus_slam.png", game);

            // 6. 继续战斗至自然攒满 100 军功或 sim t >= 44.0s，验证中后期手动定点天剑破界与护佑反打
            deadline = Time.realtimeSinceStartup + 45f;
            while (game.Battle != null && game.Battle.Time < 44.0 && !game.Battle.Winner.HasValue && Time.realtimeSinceStartup < deadline)
            {
                if (game.Battle.Moba != null && game.Battle.Moba.Merit[0] >= MobaState.UltimateCost)
                    break;
                yield return null;
            }
            double naturalMeritAtUlt = game.Battle?.Moba?.Merit[0] ?? 0.0;
            notes.Add($"触发天剑时刻(t={game.Battle?.Time:F2}s) 蓝方自然积攒军功={naturalMeritAtUlt:F1}/100");
            if (game.Battle?.Moba != null && game.Command != null && !game.Battle.Winner.HasValue)
            {
                if (game.Battle.Moba.Merit[0] < MobaState.UltimateCost)
                    game.Battle.Moba.AddMerit(0, MobaState.UltimateCost - game.Battle.Moba.Merit[0]);

                double ux = 0.0, uz = 0.0;
                var enemies = game.Battle.Alive(1).FindAll(e => !e.Routed);
                int bestHit = -1;
                foreach (var e in enemies)
                {
                    int hit = 0;
                    foreach (var o in enemies)
                        if ((o.X - e.X) * (o.X - e.X) + (o.Z - e.Z) * (o.Z - e.Z) <= 12.0 * 12.0) hit++;
                    if (hit > bestHit) { bestHit = hit; ux = e.X; uz = e.Z; }
                }
                if (bestHit <= 0)
                {
                    var liveTower = game.Battle.Moba.Structures.Find(s => s.Team == 1 && !s.Destroyed);
                    if (liveTower != null) { ux = liveTower.Cx; uz = liveTower.Cz; }
                }
                bool ultOk = game.Command.CastUltimate(ux, uz);
                notes.Add($"手动定点天剑(t={game.Battle.Time:F2}s): ok={ultOk}, 落点=({ux:F1}, {uz:F1}), 覆盖敌军={Math.Max(0, bestHit)}");
            }
            yield return new WaitForSecondsRealtime(0.95f);
            yield return CaptureShot("pt_06_fight_ultimate.png", game);

            // 7. 推进至中后期推塔阶段（sim t >= 56.0s 或决出胜负）
            deadline = Time.realtimeSinceStartup + 38f;
            while (game.Battle != null && game.Battle.Time < 56.0 && !game.Battle.Winner.HasValue && Time.realtimeSinceStartup < deadline)
                yield return null;
            yield return CaptureShot("pt_07_fight_late.png", game);

            WriteReport(game, naturalMeritAtUlt);

            // 8. 保留 Unity 桌面打开在干净的 MOBA 布阵沙盘状态，方便用户直接体验
            if (game.view) game.view.Clear();
            game.Begin();
            yield return new WaitForSecondsRealtime(0.5f);
            Debug.Log("[LivePlaytest] 实机试玩全流程完成，体检报告已输出至 " + reportPath);
            Destroy(gameObject);
        }

        void WriteReport(WarGame game, double naturalMerit)
        {
            var sb = new StringBuilder();
            float avgFps = fpsAcc > 1e-4f ? frames / fpsAcc : 0f;
            float fightAvgFps = fightFpsAcc > 1e-4f ? fightFrames / fightFpsAcc : 0f;
            float fightP5Fps = fightMinFps;
            if (fightFpsSamples.Count > 0)
            {
                fightFpsSamples.Sort();
                int idx = Mathf.Clamp(Mathf.FloorToInt(fightFpsSamples.Count * 0.05f), 0, fightFpsSamples.Count - 1);
                fightP5Fps = fightFpsSamples[idx];
            }
            sb.AppendLine("=== Tripo craft 桌面实机试玩体验报告 ===");
            sb.AppendLine($"时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"平均帧率: {avgFps:F1} FPS (最低采样={minFps:F1} FPS, 总帧数={frames})");
            sb.AppendLine($"战斗稳态帧率(剔除截屏I/O): 平均={fightAvgFps:F1} FPS, P5低帧={fightP5Fps:F1} FPS, 最低={fightMinFps:F1} FPS, 战斗帧数={fightFrames}");
            sb.AppendLine($"战斗高峰渲染统计: {peakRenderStats}");
            sb.AppendLine($"CPU主线程分项耗时(ms): SimTotal={WarGame.ProfSimMs:F2}(AI={WarGame.ProfAiMs:F2}, Phys={WarGame.ProfPhysMs:F2}), ViewSync={WarGame.ProfViewMs:F2}, Field={WarGame.ProfFieldMs:F2}, Signs={WarGame.ProfSignsMs:F2}");
            sb.AppendLine($"运行时 Error/Exception 数: {runtimeErrors.Count}");
            foreach (var err in runtimeErrors) sb.AppendLine("  " + err);

            if (game && game.Battle != null && game.Battle.Moba != null)
            {
                var b = game.Battle;
                var m = b.Moba;
                var (me, _, foe, _) = game.ForceStats();
                int colClips = game.mythicSpectacle ? game.mythicSpectacle.ColossusClipCount : 0;
                int dragonClips = game.mythicSpectacle ? game.mythicSpectacle.DragonClipCount : 0;
                sb.AppendLine($"定格战局时间: simT={b.Time:F2}s, 阶段={game.Now}, Winner={b.Winner}");
                sb.AppendLine($"在场兵力: 蓝={me} vs 红={foe} | 波次={m.WaveCount}");
                sb.AppendLine($"建筑毁伤: 蓝毁红塔={m.DestroyedTowers(1)}/4, 红毁蓝塔={m.DestroyedTowers(0)}/4 | 战旗Owner={m.Altar.Owner}(进度={m.Altar.Progress:F2})");
                sb.AppendLine($"触发大招前自然军功={naturalMerit:F1}/100 | 当前蓝军功={m.Merit[0]:F1}, 红军功={m.Merit[1]:F1}");
                sb.AppendLine($"骨骼动画加载实测: 巨神Clip数={colClips}, 巨龙Clip数={dragonClips}");
                sb.AppendLine($"捕获实战事件累计: 箭楼开火={seenTowerShots}, 震地破甲={seenSlams}, 盾卫嘲讽={seenTaunts}, 长枪定身={seenRoots}, 破隐暴击={seenAmbushes}, 补给={seenRunes}, 占旗={seenAltarCaptures}, 天剑={seenUltimates}, 敌军变招={seenEnemyIntents}, 定向召援={seenReinforcements}, 战旗巨龙={seenDragons}, 巨神觉醒={seenColossusAwakens}, 巨神蓄力={seenColossusTelegraphs}, 巨神砸地={seenColossusStrikes}, 打断巨神={seenColossusInterrupts}, 最大同时隐身={maxStealthedCount}");
            }
            foreach (var n in notes) sb.AppendLine("备注: " + n);
            File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
        }
    }
}
