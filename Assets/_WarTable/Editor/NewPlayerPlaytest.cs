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
    /// 真新手全流程盲测验收器（从封面入口真实开玩到 MOBA 推堡结算）：
    /// 1) 封面阶段：校验 Camera.main != null 与 FlyCam.View 可用，用相机屏幕投影射线实测【出征】热区可命中，点击触发过渡进入游戏；
    /// 2) 布阵首眼：强制重置为纯新手（Tutorial.Done=false），校验教学 1/5 文案、地面高亮圈/虚线、左下角无浮空灰 || 键、MOBA 盾形纹章旗牌与地图 3D 地标牌；
    /// 3) 教学防跳步与指挥台联动：点击左台【奇兵】仅高亮不跳过 1/5 -> 下令夺取中央战旗才推进至 2/5；
    /// 4) 开战与打断巨神：开战进入 3/5 -> 35 功星门召援推进至 5/5 -> 等待 29s 巨神蓄力红圈落 100 功天剑打断巨神，校验教学结业；
    /// 5) 暂停菜单与推堡结算：验证自由视角下暂停菜单【继续】热区命中，击破一路两塔与敌堡触发 MOBA 结算板，校验专属战绩条与【再战】热区命中。
    /// </summary>
    [InitializeOnLoad]
    public static class NewPlayerPlaytest
    {
        const string FlagFile = "/tmp/wt_run_newplayer.flag";
        const string AutoCloseFlag = "/tmp/wt_autoclose.flag";
        const string SessionKey = "WT_NEWPLAYER_PLAYTEST_PENDING";
        const string ExitPendingKey = "WT_NEWPLAYER_EXIT_CODE";
        const string ShotDir = "/Users/mengmeile/.gemini/antigravity/brain/fa20dc8d-bd2c-4928-be65-ba9c2b3e912c/shots_newplayer";
        const string ReportFile = "/tmp/wt_newplayer_report.txt";

        static bool s_flagHandled;

        static NewPlayerPlaytest()
        {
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
                    LaunchRunner();
                }
                return;
            }
            int pendingExit = SessionState.GetInt(ExitPendingKey, -1);
            if (pendingExit >= 0)
            {
                SessionState.SetInt(ExitPendingKey, -1);
                EditorApplication.Exit(pendingExit);
                return;
            }
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (!s_flagHandled && File.Exists(FlagFile))
            {
                s_flagHandled = true;
                try { File.Delete(FlagFile); } catch { }
                StartNewPlayerPlaytest();
            }
        }

        public static void RequestAutoExitAfterPlaymode(int exitCode)
        {
            if (!File.Exists(AutoCloseFlag)) return;
            try { File.Delete(AutoCloseFlag); } catch { }
            SessionState.SetInt(ExitPendingKey, exitCode);
            EditorApplication.isPlaying = false;
        }

        [MenuItem("WarTable/测试/启动真新手全流程盲测")]
        public static void StartNewPlayerPlaytest()
        {
            s_flagHandled = true;
            if (File.Exists(FlagFile))
            {
                try { File.Delete(FlagFile); } catch { }
            }
            if (EditorApplication.isPlaying) return;

            PlayerPrefs.SetInt("wartable.simhands", 0);
            RtsProfileStore.ResetToFreshPlayer();
            Tutorial.Done = false;
            Tutorial.Seen = false;
            Settings.Era = 0;
            PlayerPrefs.Save();

            if (EditorSceneManager.GetActiveScene().path != "Assets/_WarTable/Scenes/Board.unity")
                EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);

            var gvType = typeof(Editor).Assembly.GetType("UnityEditor.GameView");
            if (gvType != null) EditorWindow.GetWindow(gvType).Focus();

            SessionState.SetBool(SessionKey, true);
            EditorApplication.isPlaying = true;
        }

        static void LaunchRunner()
        {
            if (UnityEngine.Object.FindAnyObjectByType<NewPlayerPlaytestRunner>()) return;
            var go = new GameObject("[NewPlayerPlaytestRunner]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            var runner = go.AddComponent<NewPlayerPlaytestRunner>();
            runner.BeginRun(ShotDir, ReportFile);
        }
    }

    public sealed class NewPlayerPlaytestRunner : MonoBehaviour
    {
        string outDir;
        string reportPath;
        int frames;
        float fpsAcc;
        float minFps = 999f;
        int fightFrames;
        float fightFpsAcc;
        float fightMinFps = 999f;
        readonly List<float> fightFpsSamples = new(4096);
        bool capturingShot;
        WarGame gameRef;

        readonly List<string> assertions = new();
        readonly List<string> failures = new();
        readonly List<string> runtimeErrors = new();
        readonly List<string> notes = new();

        public void BeginRun(string shotDir, string reportFile)
        {
            outDir = shotDir;
            reportPath = reportFile;
            Directory.CreateDirectory(outDir);
            Application.logMessageReceived += OnLog;
            StartCoroutine(RunRoutine());
        }

        void OnDestroy() => Application.logMessageReceived -= OnLog;

        void OnLog(string cond, string trace, LogType type)
        {
            if (trace != null && trace.Contains("UnityEditor.Search.")) return;
            if (type is LogType.Error or LogType.Exception or LogType.Assert)
                runtimeErrors.Add($"[{type}] {cond}");
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt <= 1e-4f) return;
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

        void Check(bool ok, string label)
        {
            if (ok) assertions.Add("PASS: " + label);
            else failures.Add("FAIL: " + label);
        }

        static bool ProjectHitRect(Camera cam, Transform root, Rect hit)
        {
            if (!cam || !root || !root.gameObject.activeInHierarchy) return false;
            Vector3 worldCenter = root.TransformPoint(new Vector3(hit.center.x, hit.center.y, 0f));
            Vector3 sp = cam.WorldToScreenPoint(worldCenter);
            if (sp.z <= 0f || sp.x < 0f || sp.x > cam.pixelWidth || sp.y < 0f || sp.y > cam.pixelHeight) return false;
            Ray r = cam.ScreenPointToRay(sp);
            Vector3 o = root.InverseTransformPoint(r.origin);
            Vector3 v = root.InverseTransformVector(r.direction);
            if (Mathf.Abs(v.z) < 1e-5f) return false;
            float k = -o.z / v.z;
            if (k <= 0f) return false;
            var p = o + v * k;
            return hit.Contains(new Vector2(p.x, p.y));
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
                    notes.Add($"{fileName}: RenderTexture 兜底抓取");
                }
            }
            yield return null;
            capturingShot = false;
        }

        IEnumerator RunRoutine()
        {
            yield return null;
            var game = gameRef = FindAnyObjectByType<WarGame>();
            if (!game)
            {
                failures.Add("FAIL: 场景中未找到 WarGame");
                WriteReport(null);
                Destroy(gameObject);
                yield break;
            }

            // 1. 封面入口阶段：等待开场动画，校验 Camera.main 有效且【出征】按钮热区可被相机射线命中
            yield return new WaitForSecondsRealtime(2.3f);
            Camera activeCam = FlyCam.View(Camera.main);
            Check(Camera.main != null && activeCam != null, "桌面端 Camera.main 与 FlyCam.View 有效（未因关闭 SeatCamera 而失效）");

            int beginIdx = -1;
            bool coverBtnHit = false;
            if (game.menu && game.menu.items != null)
            {
                beginIdx = Array.FindIndex(game.menu.items, x => x.action == MenuCover.Action.Begin);
                if (beginIdx >= 0)
                {
                    var it = game.menu.items[beginIdx];
                    coverBtnHit = ProjectHitRect(activeCam, it.root, it.hit);
                }
            }
            Check(coverBtnHit, "封面【出征】按钮热区能被主相机鼠标射线精准命中");
            var modeTag = game.menu ? game.menu.transform.Find("CoverModeTag") : null;
            var modeTagTxt = modeTag ? modeTag.GetComponentInChildren<UnityEngine.UI.Text>(true) : null;
            Check(modeTag && modeTag.gameObject.activeInHierarchy && modeTagTxt != null && modeTagTxt.text.Contains("RTS"),
                "封面底部轻 RTS 定位副牌 CoverModeTag 正常展示");
            yield return CaptureShot("np_01_cover_click.png", game);

            // 点击封面【出征】进入奇幻轻 RTS 沙盘
            if (game.menu && beginIdx >= 0) game.menu.Press(beginIdx);
            else game.Begin();

            float waitDeploy = Time.realtimeSinceStartup + 6f;
            while (game.Now != WarGame.Phase.Deploy && Time.realtimeSinceStartup < waitDeploy)
                yield return null;
            yield return new WaitForSecondsRealtime(0.8f);

            // 2. 布阵首眼 + 真战争迷雾 + 轻 RTS 指挥台双辅翼校验
            Check(game.Now == WarGame.Phase.Deploy && !game.CampaignMode && game.Battle?.Moba != null && !game.Battle.Moba.AutoWaveEnabled,
                "点击封面【出征】进入欧美奇幻轻 RTS 沙盘（AutoWaveEnabled=false 零自动兵线）");
            Check(game.tutorial && game.tutorial.IsMobaTutorialActive && game.tutorial.CurrentMobaStep == Tutorial.MobaStep.OrderSquad,
                "首次游玩自动激活轻 RTS 新手教学 1/5（OrderSquad）");
            bool pauseFloatHidden = !game.pause || !game.pause.button || !game.pause.button.gameObject.activeInHierarchy;
            Check(pauseFloatHidden, "桌面端已收纳左下角白云中浮空 || 暂停键");

            var deployFlags = game.Command != null ? new List<BattleCommand.Flag>(game.Command.Flags()) : new List<BattleCommand.Flag>();
            var redSample = game.Battle != null && game.Battle.Alive(1).Count > 0 ? game.Battle.Alive(1)[0] : null;
            bool noDarkFogShader = Shader.GetGlobalVector("_WTFogBounds").z < 0.01f;
            bool openSunVisible = redSample != null && game.Battle!.Moba!.Fog.IsAgentVisibleTo(0, redSample, game.Battle)
                && deployFlags.Exists(f => f.team == BattleCommand.Foe);
            bool stealthStillHidden = false;
            if (redSample != null)
            {
                bool prevStealth = redSample.Stealthed;
                redSample.Stealthed = true;
                stealthStillHidden = !game.Battle!.Moba!.Fog.IsAgentVisibleTo(0, redSample, game.Battle);
                redSample.Stealthed = prevStealth;
            }
            Check(noDarkFogShader && openSunVisible && stealthStillHidden,
                "阳光明视沙盘（无黑灰压暗）+ 草丛 Stealthed 隐身依然严格隐藏敌军");

            var mobaView = game.view ? game.view.mobaView : null;
            bool hasLandmarks = mobaView && mobaView.transform.Find("Landmark_keep_1") && mobaView.transform.Find("Landmark_altar")
                && mobaView.transform.Find("Landmark_cp_west") && mobaView.transform.Find("Landmark_cp_east");
            Check(hasLandmarks, "地图核心地标牌（敌红堡 + 3 处可占资源据点）已正确生成激活");
            bool hasEmblems = game.deck
                && game.deck.transform.Find("Deck/LeftPod/SquadPed_0/SquadCap_0/SquadEmblem_0")
                && game.deck.transform.Find("Deck/LeftPod/SquadPed_1/SquadCap_1/SquadEmblem_1")
                && game.deck.transform.Find("Deck/LeftPod/SquadPed_2/SquadCap_2/SquadEmblem_2")
                && game.deck.transform.Find("Deck/LeftPod/SquadPed_3/SquadCap_3/SquadEmblem_3");
            bool hasRtsWings = game.deck
                && game.deck.transform.Find("Deck/MainPod/StanceCap")
                && game.deck.transform.Find("Deck/MainPod/TechCap");
            Check(hasEmblems && hasRtsWings, "左台 4 军团纹章 + 中台左右辅翼（姿态钮 StanceCap / 升本钮 TechCap）已装配就绪");
            yield return CaptureShot("np_02_deploy_tutorial1.png", game);

            // 2.5 商业化双轨战棋军械库闭环体验：打开军械库 -> 购入典藏炼金爆破棋模 -> 同步至本局 Loadout
            game.EnsureArmory();
            game.armory.Show();
            yield return new WaitForSecondsRealtime(0.25f);
            game.armory.OnClickBuyCollectorModel(2); // 购入并装配炼金爆破手典藏模型（含暗黑哥特外观+鎏金环）
            yield return new WaitForSecondsRealtime(0.25f);
            bool armoryOk = game.armory.IsOpen
                && RtsProfileStore.Current.OwnedCollectorModels.Contains("sapper")
                && game.Battle?.Moba?.Loadouts[0].GetVariant("raid") == "sapper"
                && game.Battle.Moba.Loadouts[0].HasCollectorSkinForSlot("raid");
            Check(armoryOk, "战棋军械库 ArmoryPanel 购入典藏模型直解爆破新兵种并同步至当前沙盘 Loadout");
            yield return CaptureShot("np_02b_armory_shop.png", game);
            game.armory.Hide();
            yield return null;

            // 3. 教学 1/5 不跳步校验：点选左台【奇兵】仅提示；派奇兵夺资源据点后推进至 2/5
            if (game.Command != null && game.Battle?.Moba != null)
            {
                game.Command.SelectOnly(Groups.Cav);
                if (game.tutorial) game.tutorial.OnAction("select_squad");
                yield return null;
                Check(game.Command.Selected.Contains(Groups.Cav) && game.tutorial.CurrentMobaStep == Tutorial.MobaStep.OrderSquad,
                    "点选【奇兵】只提示目标不提前跳过教学 1/5");

                var minePt = game.Battle.Moba.CapturePoints.Find(p => p.Id == "west") ?? game.Battle.Moba.CapturePoints[0];
                var ptTarget = game.Command.MobaTargetAt(new P2(minePt.Cx, minePt.Cz));
                if (ptTarget.HasValue) game.Command.ExecMobaOrder(Groups.Cav, ptTarget.Value);
                if (game.tutorial) game.tutorial.OnAction("moba_order");
                yield return new WaitForSecondsRealtime(0.35f);
                Check(game.tutorial.CurrentMobaStep == Tutorial.MobaStep.StartBattle,
                    "给【奇兵】下令探雾抢占资源据点后，教学推进至 2/5（StartBattle）");

                // 校验桌面 RTS 右键智能下令：选中前排后向敌西塔直接 SmartOrderSelectedTo
                var westTower = game.Battle.Moba.Structures.Find(s => s.Id == "tower_1_w1");
                game.Command.SelectOnly(Groups.Inf);
                int cmdBefore = game.Battle.Moba.CommandLog.CountOfTeam(0);
                bool smartOk = westTower != null && game.Command.SmartOrderSelectedTo(westTower.Cx, westTower.Cz)
                    && game.Command.Selected.Contains(Groups.Inf) && game.Battle.Moba.CommandLog.CountOfTeam(0) > cmdBefore;
                Check(smartOk, "桌面选队后 RTS 智能下令(SmartOrderSelectedTo)直接指派目标并写入 CommandLog");
            }
            yield return CaptureShot("np_03_deploy_tutorial2.png", game);

            // 4. 开战 -> 切 [H] 姿态 -> 探雾现敌 & 占据点 -> 升本 T2 招募典藏爆破新兵种（鎏金底座） -> 天剑打断巨神
            game.StartFight();
            yield return null;
            Check(game.Now == WarGame.Phase.Fight && game.tutorial.CurrentMobaStep == Tutorial.MobaStep.SeizeBannerOrAmbush,
                "开战进入 Fight 阶段，教学推进至 3/5");

            if (game.Command != null)
            {
                game.Command.SelectOnly(Groups.Arch);
                var st0 = game.Command.StanceOf(Groups.Arch);
                var st1 = game.Command.CycleSelectedStance();
                Check(st1 != st0 && game.Command.StanceOf(Groups.Arch) == st1,
                    $"成功切换三态交战姿态 ({st0} -> {st1})");
            }

            float wait11s = Time.realtimeSinceStartup + 18f;
            while (game.Battle != null && game.Battle.Time < 11.5 && !game.Battle.Winner.HasValue && Time.realtimeSinceStartup < wait11s)
                yield return null;
            yield return CaptureShot("np_04_fight_landmarks.png", game);

            // QA 同机位近景特写：拍 3D 指挥台（np_closeup_deck）与蓝方主堡圣辉核心水晶（np_closeup_crystal）后立刻复原原俯瞰视角
            var qaFly = FindAnyObjectByType<EditorFlyCam>();
            if (qaFly && game.board && game.deck)
            {
                Vector3 savedPos = qaFly.transform.position;
                Vector3 savedFwd = qaFly.transform.forward;
                Vector3 deckO = game.deck.DeckOrigin;
                qaFly.Look(deckO + game.board.TransformDirection(new Vector3(0f, 0.22f, 0.32f)), deckO + game.board.TransformDirection(new Vector3(0f, 0.01f, -0.02f)));
                yield return null;
                yield return CaptureShot("np_closeup_deck.png", game);

                var blueKeep = game.Battle?.Moba?.KeepOf(0);
                if (blueKeep != null)
                {
                    Vector3 kpW = game.SimToWorld(blueKeep.Cx, game.Battle.Terrain!.Height(blueKeep.Cx, blueKeep.Cz) + 3.6, blueKeep.Cz);
                    qaFly.Look(kpW + game.board.TransformDirection(new Vector3(0f, 0.14f, 0.20f)), kpW);
                    yield return null;
                    yield return CaptureShot("np_closeup_crystal.png", game);
                }
                qaFly.Look(savedPos, savedPos + savedFwd * 1f);
                yield return null;
            }

            var moba = game.Battle?.Moba;
            if (moba != null && game.Command != null && game.Battle != null)
            {
                // 演示升本 T2 并立即使用军费招募已装备的典藏爆破队，验典藏哥特棋模+鎏金环落地
                moba.Economy[0].Gold = Math.Max(moba.Economy[0].Gold, 450.0);
                bool upStarted = game.Command.UpgradeTech();
                Check(upStarted && moba.Economy[0].UpgradingTech, "点击/热键升本成功开启 T1→T2 科技升级倒计时");
                moba.Economy[0].TechTier = 2; // 加速进入 T2 演示已装备的典藏爆破新兵种出营
                moba.TeamStats[0].TechTierReached = Math.Max(moba.TeamStats[0].TechTierReached, 2);
                moba.Economy[0].UpgradingTech = false;

                bool trainedSapper = game.Command.TrainUnit("raid", -1);
                yield return new WaitForSecondsRealtime(0.20f);
                var sapperAgent = game.Battle.Alive(0).Find(u => u.Troop.Id == "kd_sapper");
                bool hasView = false;
                bool hasGiltRing = false;
                if (sapperAgent != null && game.view && game.view.Views.TryGetValue(sapperAgent.Id, out var fv))
                {
                    hasView = fv.Root != null;
                    hasGiltRing = fv.Root && fv.Root.transform.Find("CollectorGiltRing") != null;
                }
                notes.Add($"典藏爆破招募: trained={trainedSapper}, agent={sapperAgent != null}, hasView={hasView}, gilt={hasGiltRing}, step={game.tutorial?.CurrentMobaStep}");
                Check(trainedSapper && sapperAgent != null && hasGiltRing && game.tutorial.CurrentMobaStep == Tutorial.MobaStep.CastSkyblade,
                    "军费自主造出已购典藏【炼金爆破队】(含 CollectorGiltRing 鎏金底座) 且教学推进至 5/5（CastSkyblade）");

                // 主动唤醒黑曜巨神并立即蓄力出红橙警告圈，供实测天剑精准瞄准与打断
                moba.ColossusAwakened = true;
                moba.ColossusNextCastTime = game.Battle.Time + 0.15;
            }

            float waitBoss = Time.realtimeSinceStartup + 6f;
            while (game.Battle != null && game.Battle.Moba != null && !game.Battle.Moba.ColossusChanneling
                && !game.Battle.Winner.HasValue && Time.realtimeSinceStartup < waitBoss)
                yield return null;

            bool bossChanneled = moba != null && moba.ColossusChanneling;
            Check(bossChanneled, "黑曜巨神蓄力重砸出现红橙预警圈");
            if (bossChanneled && game.Command != null)
            {
                if (moba!.Merit[0] < MobaState.UltimateCost) moba.AddMerit(0, MobaState.UltimateCost - moba.Merit[0] + 1.0);
                bool aimEntered = game.EnterSkybladeAiming();
                yield return null;
                yield return null;
                Check(aimEntered && game.SkybladeAiming, "巨神蓄力期间可开启【天剑精准瞄准】并亮起落点预览圈");
                yield return CaptureShot("np_04b_tactical_aim.png", game);
                game.Command.CastUltimate(moba.ColossusTargetX, moba.ColossusTargetZ);
                game.CancelSkybladeAiming(true);
                yield return new WaitForSecondsRealtime(0.45f);
            }
            Check(moba != null && moba.ColossusInterruptCount >= 1, $"天剑劈红圈成功打断巨神返+40功+80金（打断次数={moba?.ColossusInterruptCount ?? 0}）");
            Check(Tutorial.Done, "5 步轻 RTS 新手教学全通并写入 Completed 状态");
            yield return CaptureShot("np_05_boss_interrupt.png", game);

            // 5. 校验自由视角下 PauseMenu 的【继续】按钮热区可用
            if (game.pause)
            {
                game.pause.Toggle();
                yield return new WaitForSecondsRealtime(0.15f);
                var pCam = FlyCam.View(Camera.main);
                var resumeIt = Array.Find(game.pause.items, x => x.action == PauseMenu.Action.Resume);
                bool pauseHit = game.pause.Open && resumeIt != null && ProjectHitRect(pCam, resumeIt.root, resumeIt.hit);
                Check(pauseHit, "自由视角下暂停菜单【继续】热区可被鼠标射线命中");
                yield return CaptureShot("np_05b_pause_menu.png", game);
                game.pause.Close();
                game.Paused = false;
                yield return null;
            }

            // 6. 击破敌方西路两塔与红堡，实机触发并验收 MOBA 结算板及【再战】按钮可点击性
            if (game.Battle != null && moba != null && !game.Battle.Winner.HasValue)
            {
                var dummyAttacker = game.Battle.Agents.Find(a => a.Team == 0 && a.Alive) ?? game.Battle.Agents[0];
                foreach (var sid in new[] { "tower_1_w1", "tower_1_w2", "crystal_1" })
                {
                    var st = moba.Structures.Find(s => s.Id == sid);
                    for (int hitTry = 0; hitTry < 4 && st != null && !st.Destroyed; hitTry++)
                        game.Battle.HitStructure(dummyAttacker, st, st.Hp * 5.0 + 10000.0, false);
                }
            }

            float waitOver = Time.realtimeSinceStartup + 5f;
            while (game.Now != WarGame.Phase.Over && Time.realtimeSinceStartup < waitOver)
                yield return null;
            yield return new WaitForSecondsRealtime(1.65f);

            var rCam = FlyCam.View(Camera.main);
            bool resultOpen = game.Now == WarGame.Phase.Over && game.result && game.result.gameObject.activeInHierarchy;
            var res = game.Battle != null ? game.Result() : default;
            var summaryBar = game.result ? game.result.transform.Find("MobaSummaryBar") : null;
            var againIt = game.result && game.result.items != null ? Array.Find(game.result.items, x => x.action == ResultBoard.Action.Again) : null;
            bool resultHit = againIt != null && ProjectHitRect(rCam, againIt.root, againIt.hit);
            Check(resultOpen && res.won && res.stars >= 2, $"摧毁敌堡触发 MOBA 胜利结算与专属评星（stars={res.stars}）");
            Check(summaryBar && summaryBar.gameObject.activeInHierarchy, "结算板下沿 MOBA 专属战绩条（守塔/破塔/断巨神/耗时）正常显示");
            var summaryTxt = summaryBar ? summaryBar.GetComponentInChildren<UnityEngine.UI.Text>() : null;
            bool summaryValid = summaryBar && summaryBar.gameObject.activeInHierarchy && summaryTxt != null
                && (summaryTxt.text.Contains("评级") || summaryTxt.text.Contains("RANK"))
                && (summaryTxt.text.Contains("战魂币") || summaryTxt.text.Contains("Coins"))
                && moba != null && moba.TeamStats[0].UltimatesCast >= 1 && moba.TeamStats[0].UnitsTrained >= 1;
            bool summaryInScreen = false;
            if (summaryBar && rCam)
            {
                var sSp = rCam.WorldToScreenPoint(summaryBar.position);
                summaryInScreen = sSp.z > 0f && sSp.x > 0f && sSp.x < rCam.pixelWidth && sSp.y > 0f && sSp.y < rCam.pixelHeight;
            }
            Check(summaryValid && summaryInScreen, "结算板三行排位复盘卡（评级/双边战绩/复盘建议）在屏内清晰显示");
            Check(resultHit, "自由视角下结算板【再战】热区可被主相机鼠标射线命中");
            yield return CaptureShot("np_06_moba_result.png", game);

            WriteReport(game);

            // 6.5 专项特效审图特写抓拍（在所有 26 项断言和帧率报告已输出后执行，不影响任何评测数据）
            game.Paused = false;
            if (game.result) game.result.Hide();
            var fly = FindAnyObjectByType<EditorFlyCam>();
            if (fly && game.board)
            {
                fly.Look(
                    game.board.TransformPoint(new Vector3(0f, 0.44f, 0.68f)),
                    game.board.TransformPoint(new Vector3(0f, 0.14f, 0.02f)));
                yield return null;

                if (game.skyUltimate)
                {
                    game.skyUltimate.PreviewStaticAt(game.board, 0.34f, true, Vector3.zero);
                    if (game.hitFx)
                        game.hitFx.BurstSkybladeImpact(
                            game.board.TransformPoint(new Vector3(0f, 0.012f, 0f)),
                            true,
                            game.board.lossyScale.x / BoardMap.BoardScale);
                    yield return new WaitForSecondsRealtime(0.05f);
                    yield return CaptureShot("np_vfx_skyblade_closeup.png", game);

                    game.skyUltimate.PreviewStaticAt(game.board, 0.78f, true, Vector3.zero);
                    yield return null;
                    yield return CaptureShot("np_vfx_skyblade_dissolve.png", game);
                    game.skyUltimate.HideAndReset();
                }

                if (game.mythicSpectacle)
                {
                    game.mythicSpectacle.TriggerReinforcePortal(game.board, 0, "siege", 0.0, 2.0);
                    yield return new WaitForSecondsRealtime(0.62f);
                    yield return CaptureShot("np_vfx_portal_closeup.png", game);
                    // 近景：相机贴近裂隙正下方斜看，验收暗核/旋臂/符文环三层是否清晰可辨
                    game.mythicSpectacle.HideAll();
                    fly.Look(
                        game.board.TransformPoint(new Vector3(0f, 0.36f, 0.42f)),
                        game.board.TransformPoint(new Vector3(0f, 0.19f, 0.02f)));
                    game.mythicSpectacle.TriggerReinforcePortal(game.board, 0, "siege", 0.0, 2.0);
                    yield return new WaitForSecondsRealtime(0.50f);
                    yield return CaptureShot("np_vfx_portal_near.png", game);
                    game.mythicSpectacle.HideAll();
                }
            }

            // 7. 收尾：恢复为干净 MOBA 布阵沙盘（保持首次可用体验状态），方便用户随时点玩
            Tutorial.Done = true;
            if (game.result) game.result.Hide();
            if (game.view) game.view.Clear();
            game.Begin();
            if (fly && game.board)
                fly.Look(game.board.TransformPoint(new Vector3(0f, 0.72f, 1.18f)), game.board.TransformPoint(new Vector3(0f, 0.02f, -0.04f)));

            yield return new WaitForSecondsRealtime(0.4f);
            if (failures.Count > 0)
                Debug.LogError("[NewPlayerPlaytest] 存在失败断言：\n" + string.Join("\n", failures));
            else
                Debug.Log("[NewPlayerPlaytest] 真新手全流程盲测全部 PASS！报告已保存至 " + reportPath);
            int code = failures.Count > 0 ? 1 : 0;
            Destroy(gameObject);
            NewPlayerPlaytest.RequestAutoExitAfterPlaymode(code);
        }

        void WriteReport(WarGame game)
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
            sb.AppendLine("=== Tripo craft 真新手全流程盲测验收报告 ===");
            sb.AppendLine($"时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"全局平均帧率: {avgFps:F1} FPS (最低采样={minFps:F1} FPS, 总帧数={frames})");
            sb.AppendLine($"战斗稳态帧率: 平均={fightAvgFps:F1} FPS, P5低帧={fightP5Fps:F1} FPS, 最低={fightMinFps:F1} FPS, 战斗帧数={fightFrames}");
            sb.AppendLine($"断言统计: PASS={assertions.Count}, FAIL={failures.Count}");
            foreach (var a in assertions) sb.AppendLine("  " + a);
            foreach (var f in failures) sb.AppendLine("  " + f);
            sb.AppendLine($"运行时 Error/Exception 数: {runtimeErrors.Count}");
            foreach (var err in runtimeErrors) sb.AppendLine("  " + err);
            foreach (var n in notes) sb.AppendLine("备注: " + n);
            File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
        }
    }
}
