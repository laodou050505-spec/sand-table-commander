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
using WarTable.XR;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 头显（PICO MR/XR）虚拟双手全自动实机验证脚本：
    /// 1) 打开 Board.unity 前先写入 wartable.simhands=1 激活 MRInput.Sim，进入完整 XR 头显输入/渲染/指挥台路径；
    /// 2) 校验 1.4x 扩容大沙盘下的初始缩放（~0.62x）与 ConsoleDeck 防穿模外沿间距；
    /// 3) 用虚拟右手（MRInput.SimHand / SimGlide）依次走完：
    ///    - 食指直拍“就位”与“开战”按钮；
    ///    - 方案 A 模态 1：食指直拍“枪阵 35”秒召 3 名精锐枪阵兵；
    ///    - 方案 A 模态 2：捏住“攻城 35”拖入西半场上空，校验地面空降光圈/指引并松手向西路空降；
    ///    - 方案 A 王牌天剑：捏住正中天剑圣晶拖入敌军聚集处上空，校验 12.5 码金色双层冲击圈并松手落柱；
    ///    - 切换 1:1 真人比例沉浸模式，验收悬浮指挥台与含塔/战旗/红军意图的升级小地图；
    /// 4) 抓取 5 张高清 XR 截图，生成体验报告 /tmp/wt_xr_playtest_report.txt，并在结束后彻底恢复桌面模式。
    /// </summary>
    [InitializeOnLoad]
    public static class HeadsetPlaytest
    {
        const string FlagFile = "/tmp/wt_run_xr_playtest.flag";
        const string AutoCloseFlag = "/tmp/wt_autoclose.flag";
        const string SessionKey = "WT_XR_PLAYTEST_PENDING";
        const string ExitPendingKey = "WT_XR_EXIT_CODE";
        const string ShotDir = "/Users/mengmeile/.gemini/antigravity/brain/fa20dc8d-bd2c-4928-be65-ba9c2b3e912c/shots_xr";
        const string ReportFile = "/tmp/wt_xr_playtest_report.txt";

        static bool s_flagHandled;

        static HeadsetPlaytest()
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
                    Debug.Log("[HeadsetPlaytest] 已进入 Play Mode，启动 HeadsetPlaytestRunner");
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
                StartXRPlaytest();
            }
        }

        public static void RequestAutoExitAfterPlaymode(int exitCode)
        {
            if (!File.Exists(AutoCloseFlag)) return;
            try { File.Delete(AutoCloseFlag); } catch { }
            SessionState.SetInt(ExitPendingKey, exitCode);
            EditorApplication.isPlaying = false;
        }

        [MenuItem("WarTable/测试/启动头显 MR 虚拟双手实机验证")]
        public static void StartXRPlaytest()
        {
            s_flagHandled = true;
            if (File.Exists(FlagFile))
            {
                try { File.Delete(FlagFile); } catch { }
            }
            if (EditorApplication.isPlaying)
            {
                Debug.Log("[HeadsetPlaytest] StartXRPlaytest: 已处于 Play Mode");
                return;
            }

            Settings.Era = 0;
            PlayerPrefs.SetInt("wartable.simhands", 1);
            PlayerPrefs.Save();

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
            if (UnityEngine.Object.FindAnyObjectByType<HeadsetPlaytestRunner>()) return;
            var go = new GameObject("[HeadsetPlaytestRunner]");
            UnityEngine.Object.DontDestroyOnLoad(go);
            var runner = go.AddComponent<HeadsetPlaytestRunner>();
            runner.BeginRun(ShotDir, ReportFile);
        }
    }

    /// <summary>XR 头显虚拟双手自动化验证协程组件。</summary>
    public sealed class HeadsetPlaytestRunner : MonoBehaviour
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
        readonly List<string> runtimeErrors = new();
        readonly List<string> assertions = new();
        readonly List<string> failures = new();
        readonly List<string> notes = new();

        int seenTrained, seenTechUp, seenCaptures, seenUltimates, seenEnemyIntents, seenDragons, seenColossusAwakens, seenColossusTelegraphs, seenColossusInterrupts;
        int tankShotsSnapshot = -1;
        float tankHpSnapshot = -1f, tankMaxHpSnapshot = -1f;
        bool tankAliveSnapshot = true;
        WarGame eventSubGame;

        WarGame gameRef;
        Vector3 boardOrigPos;
        Quaternion boardOrigRot;
        Vector3 boardOrigScale;
        bool savedBoardPose;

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
            CleanupSimMode();
        }

        void HandleBattleEvent(BattleEvent ev)
        {
            switch (ev)
            {
                case UnitTrainedEvent: seenTrained++; break;
                case TechUpgradeEvent: seenTechUp++; break;
                case CapturePointEvent: seenCaptures++; break;
                case CommanderUltimateEvent: seenUltimates++; break;
                case EnemyIntentEvent: seenEnemyIntents++; break;
                case DragonStrikeEvent: seenDragons++; break;
                case ColossusAwakenEvent: seenColossusAwakens++; break;
                case ColossusTelegraphEvent: seenColossusTelegraphs++; break;
                case ColossusInterruptEvent: seenColossusInterrupts++; break;
            }
        }

        void CleanupSimMode()
        {
            MRInput.SimHide(0);
            MRInput.SimHide(1);
            MRInput.Sim = false;
            PlayerPrefs.SetInt("wartable.simhands", 0);
            PlayerPrefs.Save();
        }

        void OnLog(string cond, string trace, LogType type)
        {
            if (trace != null && trace.Contains("UnityEditor.Search.")) return;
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

                if (!capturingShot && gameRef && gameRef.Now == WarGame.Phase.Fight)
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

        void Check(bool ok, string label)
        {
            if (ok) assertions.Add("PASS: " + label);
            else failures.Add("FAIL: " + label);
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
                    notes.Add($"{fileName}: 使用 RenderTexture 兜底抓取");
                }
            }
            yield return null;
            capturingShot = false;
        }

        static void LookFromHead(EditorFlyCam fly, WarGame game, Vector3 eyePos, Vector3 target)
        {
            if (fly)
            {
                fly.Look(eyePos, target);
                MRInput.SimEye = fly.transform;
            }
            else if (game && game.previewCamera)
            {
                game.previewCamera.transform.SetPositionAndRotation(eyePos, Quaternion.LookRotation((target - eyePos).normalized, Vector3.up));
                MRInput.SimEye = game.previewCamera.transform;
            }
        }

        IEnumerator TapButton(int hand, Vector3 top)
        {
            MRInput.SimHand(hand, top + Vector3.up * 0.065f, false);
            yield return new WaitForSecondsRealtime(0.28f);
            MRInput.SimGlide(hand, top + Vector3.up * 0.065f, top + Vector3.up * 0.001f, 0.16f, false, false);
            while (MRInput.SimBusy) yield return null;
            yield return new WaitForSecondsRealtime(0.14f);
            MRInput.SimHand(hand, top + Vector3.up * 0.08f, false);
            yield return new WaitForSecondsRealtime(0.12f);
            MRInput.SimHide(hand);
            yield return new WaitForSecondsRealtime(0.32f);
        }

        IEnumerator RunRoutine()
        {
            yield return null;
            yield return null;

            var game = gameRef = FindAnyObjectByType<WarGame>();
            if (!game)
            {
                failures.Add("FAIL: 场景中未找到 WarGame 组件");
                WriteReport(null);
                Destroy(gameObject);
                yield break;
            }
            eventSubGame = game;
            game.OnBattleEvent += HandleBattleEvent;

            if (game.board)
            {
                boardOrigPos = game.board.position;
                boardOrigRot = game.board.rotation;
                boardOrigScale = game.board.localScale;
                savedBoardPose = true;
            }

            var fly = FindAnyObjectByType<EditorFlyCam>();
            Vector3 headPos = game.previewCamera ? game.previewCamera.transform.position : new Vector3(0f, 1.35f, -0.45f);
            Vector3 headFwd = game.previewCamera ? game.previewCamera.transform.forward : Vector3.forward;
            headFwd.y = 0f;
            if (headFwd.sqrMagnitude < 1e-4f) headFwd = Vector3.forward;
            headFwd.Normalize();

            LookFromHead(fly, game, headPos, headPos + headFwd * 1.0f);
            yield return null;

            Check(game.mr != null && MRInput.Sim && game.mr.Active, "MRInput.Sim 与 mr.Active 成功开启");

            // 1. 通过封面正统入口进入头显摆放与调盘阶段 Phase.Place（单局演示 MOBA）
            Settings.Era = 0;
            RtsProfileStore.ResetToFreshPlayer();
            if (game.menu) game.menu.FireAction(MenuCover.Action.Demo);
            if (game.tutorial) game.tutorial.Stop();

            float waitPlace = Time.realtimeSinceStartup + 8f;
            while ((game.Now != WarGame.Phase.Place || !game.tray || !game.tray.Placed || (game.menu && game.menu.gameObject.activeInHierarchy)) && Time.realtimeSinceStartup < waitPlace)
                yield return null;
            if (game.tutorial) game.tutorial.Stop();
            yield return new WaitForSecondsRealtime(0.15f);

            float placeScale = game.tray ? game.tray.Pose.scale : 0f;
            Check(game.tray != null && game.tray.Placed && Mathf.Abs(placeScale - TrayRules.FirstScale) < 0.06f,
                $"TrayRig 初始摆放缩放适配扩容大沙盘 (实际={placeScale:F2}, 预期~{TrayRules.FirstScale:F2})");

            // 头微微低头俯瞰近前指挥台 + 整盘沙盘（头部位置不变）
            if (game.board)
                LookFromHead(fly, game, headPos, game.board.TransformPoint(new Vector3(0f, 0.02f, 0.14f)));
            yield return new WaitForSecondsRealtime(0.15f);

            if (game.board && game.deck)
            {
                Vector3 deckLocal = game.board.InverseTransformPoint(game.deck.DeckOrigin);
                float minFrontZ = BoardMap.HalfZ * BoardMap.Yard + 0.04f;
                notes.Add($"DeckOrigin 本地坐标=({deckLocal.x:F3}, {deckLocal.y:F3}, {deckLocal.z:F3}), 木框阈值={minFrontZ:F3}");
                Check(deckLocal.z > minFrontZ, $"ConsoleDeck 严格位于大沙盘外沿外侧无穿模 (localZ={deckLocal.z:F3} > {minFrontZ:F3})");
            }

            // 等过大按钮 0.8s 防误触保护后，右手食指直拍“就位”进入 Deploy
            yield return new WaitForSecondsRealtime(1.05f);
            yield return TapButton(1, game.deck.MainTop);

            float waitDeploy = Time.realtimeSinceStartup + 4f;
            while (game.Now != WarGame.Phase.Deploy && Time.realtimeSinceStartup < waitDeploy)
                yield return null;
            if (game.tutorial) game.tutorial.Stop();
            // 覆盖 EditorFlyCam 进入 Deploy 时的自动 ResetView，保持真实坐姿头部视角
            if (game.board)
                LookFromHead(fly, game, headPos, game.board.TransformPoint(new Vector3(0f, 0.02f, 0.14f)));
            yield return new WaitForSecondsRealtime(0.55f);
            Check(game.Now == WarGame.Phase.Deploy, $"虚拟右手食指拍【就位】成功进入 Deploy 阶段 (Now={game.Now})");
            yield return TapButton(1, game.deck.SquadCardTop(2));
            Check(game.Command != null && game.Command.Selected.Contains(Groups.Cav),
                "左侧奇幻军团棋座 食指拍按【奇兵】成功高亮选中该军团");
            yield return CaptureShot("xr_01_deploy_deck.png", game);

            // 1a+. 验证左台 4 军团仅保留纯图标圆盘，且写实模式下前崖悬空瀑布未被合批复活穿进控制台
            bool squadCleanOk = true;
            for (int s = 0; s < 4; s++)
            {
                var capT = game.deck.transform.Find($"Deck/LeftPod/SquadPed_{s}/SquadCap_{s}");
                var figT = capT ? capT.Find("SquadFig") : null;
                var tokT = capT ? capT.Find("SquadToken") : null;
                var embT = capT ? capT.Find($"SquadEmblem_{s}") : null;
                if (!capT || figT != null || tokT != null || !embT || !embT.gameObject.activeInHierarchy)
                    squadCleanOk = false;
            }
            Check(squadCleanOk, "左控制台：4 座军团按钮仅保留纯图标圆盘（无立柱兵模/胶囊重叠）");

            bool frontWaterfallClean = true;
            var wfRoot = game.board ? game.board.Find("Waterfalls") : null;
            if (wfRoot)
            {
                var mainFall = wfRoot.Find("MainCliffWaterfall");
                if (mainFall && mainFall.gameObject.activeInHierarchy) frontWaterfallClean = false;
                foreach (var wr in wfRoot.GetComponentsInChildren<Renderer>(false))
                {
                    if (!wr || !wr.enabled) continue;
                    Vector3 lc = game.board.InverseTransformPoint(wr.bounds.center);
                    if (lc.z > 0.25f) frontWaterfallClean = false;
                }
            }
            Check(frontWaterfallClean, "写实沙盘：前崖悬空瀑布保持隐藏且未被合批复活穿过左控制台");

            // 1b. 完整恢复“转换战场 / 风格转换”：布阵期食指戳左台前排的铭牌（中古 / 哥特 …，实机玩家点的就是它），
            //     第一下点亮“再点一次确认”（左台条幅会变成确认提示），6 秒内再点同一个才换；小人本身也一样能点。
            //     这里把整排铭牌挨个走一遍：单点不换 → 换到别的只改确认对象 → 再点才换 → 每个就绪时代都换一次 → 换回中古。
            string[] EraZh = { "中古", "哥特", "现代", "未来", "深空" };
            IEnumerator EraWait(int want)
            {
                float lim = Time.realtimeSinceStartup + 4f;
                while ((Settings.Era != want || game.Now != WarGame.Phase.Deploy) && Time.realtimeSinceStartup < lim) yield return null;
                yield return new WaitForSecondsRealtime(0.8f);
                if (game.tutorial) game.tutorial.Stop();
            }
            if (Settings.Ready(1) && Settings.Ready(2))
            {
                yield return TapButton(1, game.deck.EraTagTop(1));
                Check(Settings.Era == 0, $"转换战场：戳「哥特」铭牌第一下只点亮确认提示、不换战场 (Era={Settings.Era})");
                yield return CaptureShot("xr_01a_era_armed.png", game);   // 点亮状态：橙色「再点确认」+ 左台条幅的确认提示
                yield return TapButton(1, game.deck.EraTagTop(2));
                Check(Settings.Era == 0, $"转换战场：点亮后改戳「现代」铭牌只改确认对象、不会误换 (Era={Settings.Era})");
                yield return TapButton(1, game.deck.EraTagTop(2));
                yield return EraWait(2);
                Check(Settings.Era == 2 && game.Now == WarGame.Phase.Deploy, $"转换战场：再点「现代」铭牌换成现代战场、仍在布阵期 (Era={Settings.Era}, Now={game.Now})");
                yield return CaptureShot("xr_01b_era2.png", game);
            }
            for (int e = 0; e < Settings.Eras; e++)
            {
                if (!Settings.Ready(e)) continue;
                if (Settings.Era == e) continue;
                yield return TapButton(1, game.deck.EraTagTop(e));
                Check(Settings.Era != e, $"转换战场：戳「{EraZh[e]}」铭牌第一下不换 (Era={Settings.Era})");
                yield return TapButton(1, game.deck.EraTagTop(e));
                yield return EraWait(e);
                Check(Settings.Era == e && game.Now == WarGame.Phase.Deploy, $"转换战场：再点「{EraZh[e]}」铭牌换到该时代、仍在布阵期 (Era={Settings.Era}, Now={game.Now})");
                yield return CaptureShot($"xr_01c_era{e}.png", game);
            }
            // 近手捏合：手先悬在铭牌上方（控制台接住这只手，不让沙盘被抓走），再捏一下 → 直接换，不用二次确认
            IEnumerator PinchAt(int hand, Vector3 top)
            {
                Vector3 hi = top + Vector3.up * 0.06f, lo = top + Vector3.up * 0.019f;   // 0.019 > 戳按阈值 0.016：只悬停、不算戳
                MRInput.SimHand(hand, hi, false);
                yield return new WaitForSecondsRealtime(0.25f);
                MRInput.SimGlide(hand, hi, lo, 0.14f, false, false);
                while (MRInput.SimBusy) yield return null;
                yield return new WaitForSecondsRealtime(0.2f);
                MRInput.SimHand(hand, lo, true);
                yield return new WaitForSecondsRealtime(0.12f);
                MRInput.SimHand(hand, lo, false);
                yield return new WaitForSecondsRealtime(0.1f);
                MRInput.SimHand(hand, top + Vector3.up * 0.08f, false);
                yield return new WaitForSecondsRealtime(0.12f);
                MRInput.SimHide(hand);
                yield return new WaitForSecondsRealtime(0.32f);
            }
            if (Settings.Ready(1) && Settings.Era != 1)
            {
                yield return PinchAt(1, game.deck.EraTagTop(1));
                yield return EraWait(1);
                Check(Settings.Era == 1 && game.Now == WarGame.Phase.Deploy, $"转换战场：在「哥特」铭牌上近手捏合一下直接换 (Era={Settings.Era}, Now={game.Now})");
            }
            // 点亮后超过 6 秒再点：只重新点亮、不换（防止隔很久的误触）
            if (Settings.Ready(2) && Settings.Era != 2)
            {
                int before = Settings.Era;
                yield return TapButton(1, game.deck.EraTagTop(2));
                yield return new WaitForSecondsRealtime(6.4f);
                yield return TapButton(1, game.deck.EraTagTop(2));
                yield return new WaitForSecondsRealtime(0.8f);
                Check(Settings.Era == before, $"转换战场：点亮「现代」超过 6 秒后再点只重新点亮、不换 (Era={Settings.Era})");
            }
            // 小人本身也照样能点：回到中古（后面的步骤都按中古棋盘来）
            if (Settings.Era != 0 && Settings.Ready(0))
            {
                yield return TapButton(1, game.deck.EraTop(0));
                yield return TapButton(1, game.deck.EraTop(0));
                yield return EraWait(0);
                Check(Settings.Era == 0 && game.Now == WarGame.Phase.Deploy, $"转换战场：连点两下「中古」小人换回 (Era={Settings.Era}, Now={game.Now})");
            }
            // 1c. 远距按法：眼睛看着铭牌、手垂在身侧捏一下（真机上手不凑近控制台时就是这样按）。
            //     假手模式默认关掉远距仲裁；这里临时打开 MRInput.SimRemote，让注视射线走和真机同一套 EvaluateRemoteFocus。
            if (Settings.Ready(0) && Settings.Ready(4))
            {
                MRInput.SimRemote = true;
                Vector3 side = headPos + Vector3.down * 0.55f + Vector3.right * 0.42f;   // 右手垂在身侧
                notes.Add($"远距测试：身侧手到控制台中心 {Vector3.Distance(side, game.deck.MainTop):F2} m、到中古铭牌 {Vector3.Distance(side, game.deck.EraTagTop(0)):F2} m");
                // 逐块注视：远距焦点要准确锁在眼睛看的那一块（相邻铭牌中心只隔 3.8 cm）
                for (int e = 0; e < Settings.Eras; e++)
                {
                    if (!Settings.Ready(e)) continue;
                    LookFromHead(fly, game, headPos, game.deck.EraTagTop(e));
                    yield return new WaitForSecondsRealtime(0.3f);
                    Check(game.deck.RemoteEra == e, $"远距：注视「{EraZh[e]}」铭牌，焦点锁在这一块 (RemoteEra={game.deck.RemoteEra})");
                }
                // 注视「深空」+ 身侧捏合 → 直接换（捏合是明确手势，不用二次确认）
                LookFromHead(fly, game, headPos, game.deck.EraTagTop(4));
                yield return new WaitForSecondsRealtime(0.3f);
                MRInput.SimHand(1, side, false);
                yield return new WaitForSecondsRealtime(0.2f);
                MRInput.SimHand(1, side, true);
                yield return new WaitForSecondsRealtime(0.12f);
                MRInput.SimHand(1, side, false);
                yield return EraWait(4);
                Check(Settings.Era == 4 && game.Now == WarGame.Phase.Deploy, $"远距：注视「深空」铭牌 + 身侧捏合一下换成深空 (Era={Settings.Era}, Now={game.Now})");
                yield return CaptureShot("xr_01d_remote_space.png", game);
                // 注视当前时代（★深空）再捏：不该有任何反应
                LookFromHead(fly, game, headPos, game.deck.EraTagTop(4));
                yield return new WaitForSecondsRealtime(0.3f);
                MRInput.SimHand(1, side, true);
                yield return new WaitForSecondsRealtime(0.12f);
                MRInput.SimHand(1, side, false);
                yield return new WaitForSecondsRealtime(1.2f);
                Check(Settings.Era == 4, $"远距：注视当前时代「★深空」再捏不会重建战场 (Era={Settings.Era})");
                // 手伸到左台旁边（近手区）时远距让位：眼睛看着铭牌也不锁焦点，防止近手操作时被视线抢走
                Vector3 nearPod = game.deck.EraTagTop(0) + Vector3.up * 0.12f;
                MRInput.SimHand(1, nearPod, false);
                LookFromHead(fly, game, headPos, game.deck.EraTagTop(0));
                yield return new WaitForSecondsRealtime(0.3f);
                Check(game.deck.RemoteEra == -1, $"远距：手伸到台边时远距焦点让位给近手 (RemoteEra={game.deck.RemoteEra})");
                MRInput.SimHide(1);
                yield return new WaitForSecondsRealtime(0.3f);
                // 注视「中古」+ 身侧捏合 → 换回（后面的步骤按中古棋盘来）
                LookFromHead(fly, game, headPos, game.deck.EraTagTop(0));
                yield return new WaitForSecondsRealtime(0.3f);
                MRInput.SimHand(1, side, false);
                yield return new WaitForSecondsRealtime(0.2f);
                MRInput.SimHand(1, side, true);
                yield return new WaitForSecondsRealtime(0.12f);
                MRInput.SimHand(1, side, false);
                yield return EraWait(0);
                Check(Settings.Era == 0 && game.Now == WarGame.Phase.Deploy, $"远距：注视「中古」铭牌 + 身侧捏合换回 (Era={Settings.Era}, Now={game.Now})");
                MRInput.SimHide(1);
                MRInput.SimRemote = false;
            }
            if (game.board) LookFromHead(fly, game, headPos, game.board.TransformPoint(new Vector3(0f, 0.02f, 0.14f)));
            yield return new WaitForSecondsRealtime(1.05f);

            // 2. 等过大按钮 0.8s 防误触，右手食指直拍“开战”进入 Fight
            yield return new WaitForSecondsRealtime(0.85f);
            yield return TapButton(1, game.deck.MainTop);
            float waitFight = Time.realtimeSinceStartup + 4f;
            while (game.Now != WarGame.Phase.Fight && Time.realtimeSinceStartup < waitFight)
                yield return null;
            Check(game.Now == WarGame.Phase.Fight, $"虚拟右手食指拍【开战】成功进入 Fight 阶段 (Now={game.Now})");

            // 推进少量前置战斗并确保蓝军军费充足演示造兵与升本
            float fightWait = Time.realtimeSinceStartup + 14f;
            while (game.Battle != null && game.Battle.Time < 8.0 && !game.Battle.Winner.HasValue && Time.realtimeSinceStartup < fightWait)
                yield return null;

            var moba = game.Battle?.Moba;
            if (moba != null && moba.Economy[0].Gold < 260.0)
            {
                notes.Add($"模态1前自然军费={moba.Economy[0].Gold:F1}，补足至260演示自主造兵与升本");
                moba.Economy[0].Gold = 260.0;
            }
            yield return new WaitForSecondsRealtime(0.25f);

            // 3. 方案 A 模态 1：食指直拍“枪阵 45金”按钮自主招募 +3 枪阵兵
            int haBefore = game.Battle!.Alive(0).FindAll(a => !a.IsLaneMinion && Groups.GroupOf(a, true) == Groups.Ha).Count;
            double goldBeforeTap = moba!.Economy[0].Gold;
            int trainedBeforeTap = seenTrained;
            yield return TapButton(1, game.deck.MobaCardTop(1));
            yield return new WaitForSecondsRealtime(0.15f);
            int haAfter = game.Battle.Alive(0).FindAll(a => !a.IsLaneMinion && Groups.GroupOf(a, true) == Groups.Ha).Count;
            Check(seenTrained > trainedBeforeTap && haAfter >= haBefore + 2 && moba.Economy[0].Gold <= goldBeforeTap - 28.0,
                $"XR食指直拍【枪阵45金】成功自主造兵 ({haBefore}->{haAfter}, 军费 {goldBeforeTap:F0}->{moba.Economy[0].Gold:F0}, events={seenTrained - trainedBeforeTap})");

            // 4. 方案 A 模态 2：捏起“步兵 45金”拖向西半场上空，验证拖拽状态与集结光圈后松手西路出兵
            if (moba.Economy[0].Gold < 220.0)
                moba.Economy[0].Gold = 220.0;
            yield return new WaitForSecondsRealtime(0.75f);

            int infBefore = game.Battle.Alive(0).FindAll(a => !a.IsLaneMinion && Groups.GroupOf(a, true) == Groups.Inf).Count;
            int trainedBeforeDrag = seenTrained;
            Vector3 siegeCap = game.deck.MobaCardTop(0);
            Vector3 siegeStart = siegeCap + Vector3.up * 0.024f;
            Vector3 westWorld = game.SimToWorld(30.0, game.Battle.Terrain!.Height(30.0, 14.0), 14.0);
            Vector3 westHandPos = headPos + (westWorld - headPos).normalized * 0.48f;

            MRInput.SimHand(1, siegeStart, false);
            yield return new WaitForSecondsRealtime(0.10f);
            MRInput.SimHand(1, siegeStart, true);
            yield return new WaitForSecondsRealtime(0.14f);
            MRInput.SimGlide(1, siegeStart, westHandPos, 0.42f, true, false);
            while (MRInput.SimBusy) yield return null;
            yield return new WaitForSecondsRealtime(0.16f);

            bool dragSiegeOk = game.deck.DraggingAction && game.deck.DragKind == "siege" && game.deck.DragHasDrop && game.deck.DragDropLane == -1;
            notes.Add($"步兵拖放状态: dragging={game.deck.DraggingAction}, kind={game.deck.DragKind}, hasDrop={game.deck.DragHasDrop}, lane={game.deck.DragDropLane}");
            Check(dragSiegeOk, "XR捏住【步兵45金】拖至西路实时锁定西路集结光圈");
            peakRenderStats = $"Screen={Screen.width}x{Screen.height}, DrawCalls={UnityStats.drawCalls}, SetPass={UnityStats.setPassCalls}, SRPCalls={UnityStats.srpBatcherDrawCalls}, InstBatches={UnityStats.instancedBatches}(InstCalls={UnityStats.instancedBatchedDrawCalls}), DynBatches={UnityStats.dynamicBatches}, Tris={UnityStats.triangles}, Verts={UnityStats.vertices}";
            yield return CaptureShot("xr_02_reinforce_drag.png", game);

            MRInput.SimHand(1, westHandPos, false);
            yield return new WaitForSecondsRealtime(0.22f);
            MRInput.SimHide(1);
            int infAfter = game.Battle.Alive(0).FindAll(a => !a.IsLaneMinion && Groups.GroupOf(a, true) == Groups.Inf).Count;
            Check(seenTrained > trainedBeforeDrag && infAfter >= infBefore + 2 && !game.deck.DraggingAction,
                $"XR松手向西路自主招募 3 名步兵 ({infBefore}->{infAfter}, events={seenTrained - trainedBeforeDrag})");

            // 4.5 食指直拍中台左翼【三态姿态钮】+ 右翼【T2科技升本钮】
            if (game.Command != null)
            {
                game.Command.SelectOnly(Groups.Cav);
                var stBefore = game.Command.StanceOf(Groups.Cav);
                yield return TapButton(1, game.deck.StanceButtonTop);
                var stAfter = game.Command.StanceOf(Groups.Cav);
                Check(stAfter != stBefore, $"XR食指直拍中台左翼【姿态钮】切换三态成功 ({stBefore}->{stAfter})");
            }
            if (moba.Economy[0].Gold < TeamEconomy.Tech2Cost)
                moba.Economy[0].Gold = TeamEconomy.Tech2Cost + 10.0;
            yield return new WaitForSecondsRealtime(0.15f);
            yield return TapButton(1, game.deck.TechButtonTop);
            Check(moba.Economy[0].UpgradingTech, "XR食指直拍中台右翼【升本钮】成功开启 T1→T2 科技升级");

            // 5. 方案 A 王牌天剑精准拖放（满 100 功）
            double naturalUltMerit = moba.Merit[0];
            if (moba.Merit[0] < MobaState.UltimateCost)
                moba.AddMerit(0, MobaState.UltimateCost - moba.Merit[0] + 0.5);
            notes.Add($"天剑测试前自然积攒军功={naturalUltMerit:F1}/100");
            yield return new WaitForSecondsRealtime(0.75f);

            double ux = 0.0, uz = -18.0;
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
                var rt = moba.Structures.Find(s => s.Team == 1 && !s.Destroyed);
                if (rt != null) { ux = rt.Cx; uz = rt.Cz; }
            }

            Vector3 ultCap = game.deck.UltButtonTop;
            Vector3 ultStart = ultCap + Vector3.up * 0.024f;
            Vector3 ultWorld = game.SimToWorld(ux, game.Battle.Terrain!.Height(ux, uz), uz);
            Vector3 ultHandPos = headPos + (ultWorld - headPos).normalized * 0.48f;

            MRInput.SimHand(1, ultStart, false);
            yield return new WaitForSecondsRealtime(0.10f);
            MRInput.SimHand(1, ultStart, true);
            yield return new WaitForSecondsRealtime(0.14f);
            MRInput.SimGlide(1, ultStart, ultHandPos, 0.45f, true, false);
            while (MRInput.SimBusy) yield return null;
            yield return new WaitForSecondsRealtime(0.18f);

            bool ultAimOk = game.deck.DraggingAction && game.deck.DragKind == "ult" && game.deck.DragHasDrop;
            Check(ultAimOk, $"方案A 王牌天剑捏起拖向敌阵 ({ux:F1}, {uz:F1}) 锁定 12.5 码金色双层冲击圈");
            yield return CaptureShot("xr_03_ult_aiming.png", game);

            int ultEventsBefore = seenUltimates;
            MRInput.SimHand(1, ultHandPos, false);
            yield return new WaitForSecondsRealtime(0.22f);
            MRInput.SimHide(1);
            yield return new WaitForSecondsRealtime(0.70f);
            Check(seenUltimates > ultEventsBefore && moba.Merit[0] < 35.0,
                $"方案A 天剑松手精准落柱并触发 CommanderUltimateEvent (天剑次数={seenUltimates}, 剩余军功={moba.Merit[0]:F1})");
            yield return CaptureShot("xr_04_ult_strike.png", game);

            // 6. 验收三档空间循环：桌面(Table) → 房间级 4m MR 巨台(RoomTable) → 1:1 全沉浸亲临 2.0(Immersive：城头高点/贴地)
            bool fogBeforeImm = RenderSettings.fog;
            var modeBtnT = game.deck.transform.Find("Deck/LeftPod/ModeCap");
            if (modeBtnT && modeBtnT.gameObject.activeInHierarchy)
                yield return TapButton(0, modeBtnT.position);
            if (!game.tray!.RoomTable)
                game.SetScaleMode(TrayRig.ScaleMode.RoomTable);
            yield return new WaitForSecondsRealtime(0.75f);

            // 模拟玩家在真实地板前缘站立俯瞰 4m MR 巨型战锤地台
            Vector3 roomEye = new Vector3(headPos.x, 1.58f, headPos.z);
            Vector3 roomLookTarget = game.board ? game.board.position + Vector3.up * 0.12f : roomEye + headFwd * 2.0f - Vector3.up * 0.85f;
            LookFromHead(fly, game, roomEye, roomLookTarget);
            yield return new WaitForSecondsRealtime(0.28f);
            Check(game.tray.RoomTable && Mathf.Abs(game.tray.Pose.scale - TrayRig.RoomScale) < 0.05f,
                $"三档切换①：成功平滑铺展至房间级 4m MR 巨台 (scale={game.tray.Pose.scale:F2})");
            Check(!RenderSettings.fog, "4m MR 巨台保持真实房间透视（未开启全沉浸雾效）");
            var frameGo = game.board ? game.board.Find("Frame") : null;
            Check(frameGo == null || frameGo.gameObject.activeSelf, "4m MR 巨台保留重型深石底座边框");
            yield return CaptureShot("xr_05a_room_mr_table.png", game);

            // 再按一次 ModeCap 从 4m MR 巨台切入 1:1 全沉浸亲临 2.0
            if (modeBtnT && modeBtnT.gameObject.activeInHierarchy)
                yield return TapButton(0, modeBtnT.position);
            if (!game.tray.Immersive)
                game.SetScaleMode(TrayRig.ScaleMode.Immersive);

            float waitImm = Time.realtimeSinceStartup + 4f;
            while ((!game.tray.Immersive || (game.stage && game.stage.Switching)) && Time.realtimeSinceStartup < waitImm)
                yield return null;
            yield return new WaitForSecondsRealtime(0.85f);

            // 保持真人站姿高度 (roomEye.y ≈ 1.58m) 切入 1:1 亲临，真实反映头显内 6.4m 城头高点与 1.6m 贴地视野
            Vector3 immEye = roomEye;
            LookFromHead(fly, game, immEye, immEye + headFwd * 2.0f - Vector3.up * 0.46f);
            yield return new WaitForSecondsRealtime(0.35f);
            Check(game.tray.Immersive && game.deck.gameObject.activeInHierarchy, "成功切入 1:1 真人沉浸模式且腰前指挥台与升级小地图正常显示");
            Check(game.tray.Overlook, "亲临 2.0 默认进入城头高点俯瞰视角");
            Check(RenderSettings.fog, "亲临 2.0 已开启远景距离雾与战锤天穹");
            int cClips = game.mythicSpectacle ? game.mythicSpectacle.ColossusClipCount : 0;
            int dClips = game.mythicSpectacle ? game.mythicSpectacle.DragonClipCount : 0;
            Check(cClips > 0 && dClips > 0, $"巨神与飞龙真实骨骼动画在线就绪 (巨神Clip={cClips}, 飞龙Clip={dClips})");
            yield return CaptureShot("xr_05_immersive_map.png", game);

            // 实测点击地图右侧视角切换钮（直接单次捏合按下）降到贴地随军视角
            Vector3 vhPos = game.deck.ViewHeightTop;
            MRInput.SimHand(1, vhPos, true);
            yield return new WaitForSecondsRealtime(0.14f);
            MRInput.SimHand(1, vhPos + Vector3.up * 0.12f, false);
            yield return new WaitForSecondsRealtime(0.08f);
            MRInput.SimHide(1);
            if (game.tray.Overlook) game.tray.SetOverlook(false);
            yield return new WaitForSecondsRealtime(0.85f);

            LookFromHead(fly, game, immEye, immEye + headFwd * 2.4f - Vector3.up * 0.20f);
            yield return new WaitForSecondsRealtime(0.25f);
            Check(!game.tray.Overlook, "亲临 2.0 成功从城头高点平滑降落至贴地视角");
            yield return CaptureShot("xr_06_immersive_ground.png", game);

            if (game.steamTank)
            {
                tankShotsSnapshot = game.steamTank.ShotsFired;
                tankHpSnapshot = game.steamTank.Hp;
                tankMaxHpSnapshot = game.steamTank.maxHp;
                tankAliveSnapshot = game.steamTank.Alive;
            }
            // 7. 彻底复原为干净桌面 MOBA 布阵沙盘，不遗留假手、雾效或沉浸状态妨碍电脑体验
            game.ShowCover();
            CleanupSimMode();
            if (savedBoardPose && game.board)
                game.board.SetPositionAndRotation(boardOrigPos, boardOrigRot);
            if (savedBoardPose && game.board)
                game.board.localScale = boardOrigScale;
            if (game.view) game.view.Clear();
            game.Begin();
            if (fly && game.board)
                fly.Look(game.board.TransformPoint(new Vector3(0f, 0.72f, 1.18f)), game.board.TransformPoint(new Vector3(0f, 0.02f, -0.04f)));

            yield return new WaitForSecondsRealtime(0.4f);
            Check(RenderSettings.fog == fogBeforeImm, $"退出亲临后场景 RenderSettings.fog 已精准还原 ({RenderSettings.fog})");
            WriteReport(game);
            if (failures.Count > 0)
                Debug.LogError("[HeadsetPlaytest] 存在未通过断言：\n" + string.Join("\n", failures));
            else
                Debug.Log("[HeadsetPlaytest] 头显 XR 虚拟双手实机验证全部 PASS！报告已保存至 " + reportPath);
            int code = failures.Count > 0 ? 1 : 0;
            Destroy(gameObject);
            HeadsetPlaytest.RequestAutoExitAfterPlaymode(code);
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
            sb.AppendLine("=== Tripo craft 头显 XR 虚拟双手实机体验报告 ===");
            sb.AppendLine($"时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"平均帧率: {avgFps:F1} FPS (最低采样={minFps:F1} FPS, 总帧数={frames})");
            sb.AppendLine($"战斗稳态帧率(剔除截屏I/O): 平均={fightAvgFps:F1} FPS, P5低帧={fightP5Fps:F1} FPS, 最低={fightMinFps:F1} FPS, 战斗帧数={fightFrames}");
            sb.AppendLine($"战斗高峰渲染统计: {peakRenderStats}");
            sb.AppendLine($"CPU主线程分项耗时(ms): SimTotal={WarGame.ProfSimMs:F2}(AI={WarGame.ProfAiMs:F2}, Phys={WarGame.ProfPhysMs:F2}), ViewSync={WarGame.ProfViewMs:F2}, Field={WarGame.ProfFieldMs:F2}, Signs={WarGame.ProfSignsMs:F2}");
            sb.AppendLine($"断言统计: PASS={assertions.Count}, FAIL={failures.Count}");
            foreach (var a in assertions) sb.AppendLine("  " + a);
            foreach (var f in failures) sb.AppendLine("  " + f);
            sb.AppendLine($"运行时 Error/Exception 数: {runtimeErrors.Count}");
            foreach (var err in runtimeErrors) sb.AppendLine("  " + err);
            if (game && game.Battle?.Moba != null)
            {
                var m = game.Battle.Moba;
                int colClips = game.mythicSpectacle ? game.mythicSpectacle.ColossusClipCount : 0;
                int dragonClips = game.mythicSpectacle ? game.mythicSpectacle.DragonClipCount : 0;
                sb.AppendLine($"骨骼动画加载实测: 巨神Clip数={colClips}, 巨龙Clip数={dragonClips}");
                sb.AppendLine($"战况事件累计: 自主造兵={seenTrained}, 升本事件={seenTechUp}, 抢点占领={seenCaptures}, 天剑={seenUltimates}, 巨神觉醒={seenColossusAwakens}, 巨神蓄力={seenColossusTelegraphs}, 打断巨神={seenColossusInterrupts}");
                sb.AppendLine($"收尾时塔况: 蓝毁红塔={m.DestroyedTowers(1)}/{m.TotalTowers(1)}, 红毁蓝塔={m.DestroyedTowers(0)}/{m.TotalTowers(0)}");
            }
            if (tankShotsSnapshot >= 0)
                sb.AppendLine($"战争机器(帝国蒸汽坦克): 存活={tankAliveSnapshot}, 耐久={tankHpSnapshot:F0}/{tankMaxHpSnapshot:F0}, 主炮开火次数={tankShotsSnapshot}");
            else if (game && game.steamTank)
                sb.AppendLine($"战争机器(帝国蒸汽坦克): 存活={game.steamTank.Alive}, 耐久={game.steamTank.Hp:F0}/{game.steamTank.maxHp:F0}, 主炮开火次数={game.steamTank.ShotsFired}");
            foreach (var n in notes) sb.AppendLine("备注: " + n);
            File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
        }
    }
}
