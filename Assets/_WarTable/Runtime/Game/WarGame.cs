using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using WarTable.Command;
using WarTable.Net;
using WarTable.Sim;
using WarTable.XR;
#if UNITY_ANDROID && !UNITY_EDITOR
using Pico = ByteDance.PICO.XR;
#endif

namespace WarTable.Game
{
    /// <summary>
    /// 一局游戏的主控：封面 → 布阵（时间不走）→ 交战（双方自动作战）→ 结算。
    /// 模拟按原型的节奏推进：每步 1/60 秒，战斗整体放慢到 0.6 倍（原速一局不到一分钟，来不及指挥），另有慢动作和暂停。
    /// 电脑上的试玩操作（鼠标当视线 + 捏合、键盘快捷键）和屏幕上的临时文字只为在编辑器里测玩法，不是头显界面（UI 阶段重做）。
    /// </summary>
    public partial class WarGame : MonoBehaviour
    {
        /// <summary>封面 → 摆沙盘（头显上按掌放到桌面；编辑器里跳过）→ 布阵 → 交战 → 结算。</summary>
        public enum Phase { Cover, Place, Deploy, Fight, Over, Camp }   // Camp（11-19）：战役的作战地图 / 奖励卡（WarTable.Campaign）

        public BattleView view;
        public Transform board;
        public GameObject cover;
        /// <summary>封面（双面战盔 + 书法标题 + 斜排菜单）。</summary>
        public MenuCover menu;
        /// <summary>封面“棋子库”入口打开的陈列架（PieceLibraryBuilder 摆进场景）。</summary>
        public PieceLibrary library;
        /// <summary>沙盘布景里的两面帅旗（封面时由封面那两面代替）。</summary>
        public GameObject[] fieldStandards;
        /// <summary>我方帅旗（看着它捏 = 布阵时开战、交战时全选）。</summary>
        Transform standard;
        /// <summary>我方帅旗（引导用）。</summary>
        public Transform Standard => standard;
        public Camera previewCamera;
        /// <summary>头显输入和托盘摆放（头显上才生效；编辑器里用鼠标键盘试玩）。</summary>
        public MRInput mr;
        public TrayRig tray;
        /// <summary>战场提示（光环、划线、帅旗呼吸，不写字）和结算板（胜 / 败、星、人数、再战 / 回营）。</summary>
        public FieldUI field;
        public ResultBoard result;
        /// <summary>BGM、界面音、战斗声。</summary>
        public GameAudio sound;
        /// <summary>玩中学的开局引导（第一次玩时）。</summary>
        public Tutorial tutorial;
        /// <summary>游戏途中的返回键（暂停 → 继续 / 回营）。</summary>
        public PauseMenu pause;
        /// <summary>沙盘上常驻标识（旗牌、说明牌、把手）。</summary>
        public BoardSigns signs;
        /// <summary>指挥台（11-16）：大按钮“放好了 / 开战”、五个风格小人、沉浸开关。</summary>
        public ConsoleDeck deck;
        /// <summary>透视开关（沉浸模式关掉透视、画天空盒）。</summary>
        public MRRig rig;
        /// <summary>沉浸模式的天空和远景。</summary>
        public ImmersiveStage stage;
        /// <summary>指挥手势被认出时胸前闪一下对应图标。</summary>
        public GestureFlash gestureFlash;
        public HitFx hitFx;
        /// <summary>玩法版（肉鸽战役）总控；主菜单“出征”进来时 CampaignMode = true，“演示 / 教学”是原来的单局对战。</summary>
        public Campaign.CampaignDirector campaign;
        /// <summary>实战空间战术条、战报回执、战役节点铭牌与部队人数条。</summary>
        public BattleHUD hud;
        /// <summary>骨骼插槽（Socket_*）驱动的风格化特效引擎。</summary>
        public SocketVfxSystem socketVfx;
        /// <summary>实体礼盒二维码扫码解锁与桌面光柱召唤控制器。</summary>
        public QrSummonController qrSummon;
        /// <summary>MR 实景拍照相册与大招特效定格工作室。</summary>
        public PhotoStudioController photoStudio;
        /// <summary>战棋军械库 & 典藏棋子模型双轨配阵面板。</summary>
        public ArmoryPanel armory;
        /// <summary>4A 桌顶高空破界大招视觉切片。</summary>
        public SkyUltimateSpectacle skyUltimate;
        /// <summary>MR 天幕陨石天降奇观演出。</summary>
        public SkyMeteorSpectacle skyMeteor;
        /// <summary>MR 破界巨物奇观扩展系统（2 米泰坦巨刃贯岛 / 1.9 米黑曜巨神破墙砸锤）。</summary>
        public MrMegalithSpectacles megalithSpectacles;
        float nextMeteorFlagPoll;
        int mrUltCycle;
        /// <summary>纯正欧美奇幻 MR 三大巨物奇观演出（黑曜熔岩巨神 / 战旗巨龙 / 35功星门流星）。</summary>
        public MrMythicSpectacle mythicSpectacle;
        /// <summary>帝国重型蒸汽坦克（战争机器实战推进与炮击控制器）。</summary>
        public SteamTankController steamTank;
        /// <summary>向测试探针与子系统广播每帧已派发的战斗事件。</summary>
        public event System.Action<BattleEvent> OnBattleEvent;
        public bool CampaignMode { get; private set; }
        /// <summary>12-18：从主菜单「更多玩法 → 联机 1v1」进入时，落桌进入沙盘对战后自动开启局域网匹配。</summary>
        bool autoStartLan;
        /// <summary>12-18：局内从暂停菜单触发「重新定位沙盘」前的原阶段，摆完桌后无缝恢复。</summary>
        Phase? repositionReturnPhase;
        /// <summary>12-15 演示 → 沙盘对战：两边兵力由玩家从桌边兵匣自己摆（SkirmishKit），不开推塔；自动 / 人机由 Settings.ManualCombat 决定。</summary>
        public bool SkirmishMode { get; private set; }
        readonly List<BlockPlan> skirmishBlocks = new();
        public SkirmishKit skirmish;
        /// <summary>12-17 需求 §6：战役布阵的备战区 + 网格（见 DeployGrid）。</summary>
        public DeployGrid deployGrid;
        public const int SkirmishMaxBlocks = 8;
        SquadRadial squad;
        double lastSquadT = -1;
        /// <summary>编辑器调试用的屏幕字（战旗标签、军令回报）；头显上不画。</summary>
        public bool debugText;
        /// <summary>本局进入交战阶段以来经过的时间（秒）。</summary>
        public float FightElapsed => fightTime;
        public const float AutoStartDelay = 6f;
        public float DeployRemaining { get; private set; }
        /// <summary>返回当前双方存活（未溃逃）与开局初始人数，供空间战术条展示。</summary>
        public (int meAlive, int meInit, int foeAlive, int foeInit) ForceStats()
        {
            if (Battle == null) return (0, 0, 0, 0);
            int me = 0, foe = 0;
            foreach (var a in Battle.Agents)
            {
                if (!a.Alive || a.Gone || a.Routed) continue;
                if (a.Team == BattleCommand.Me) me++; else foe++;
            }
            return (me, Mathf.Max(1, meStart), foe, Mathf.Max(1, foeStart));
        }

        /// <summary>战速（封面“设置”里三档，默认 0.6）。</summary>
        public static float Speed => Settings.BattleSpeed;
        public const float SlowFactor = 0.3f, Step = 1f / 60f;
        /// <summary>划线时战场放慢到多少。</summary>
        public const float DrawSlowFactor = 0.35f;
        float drawSlow = 1f;
        float TimeScale => Speed * (Slow ? SlowFactor : 1f) * drawSlow * (tutorial && tutorial.SlowBattle ? 0.4f : 1f);

        public Phase Now { get; private set; } = Phase.Cover;
        public Battle Battle { get; private set; }
        public AI Brain { get; private set; }
        public BattleCommand Command { get; private set; }
        /// <summary>放大模式的第三人称跟随（12-09）。</summary>
        public readonly UnitFollow Follow = new();
        public bool Paused, Slow;
        /// <summary>桌面分路定向空降援军的默认路线（-1=西路, +1=东路）。</summary>
        public int PreferredSummonLane = -1;
        /// <summary>桌面 [G] 天剑精准瞄准模式开关。</summary>
        public bool SkybladeAiming { get; private set; }
        P2? lastDesktopPoint;
        bool rightClickConsumed;

        /// <summary>开启桌面天剑精准瞄准模式（需处于战斗期且军功已满 100）。</summary>
        public bool EnterSkybladeAiming()
        {
            if (Now != Phase.Fight || Paused || Battle == null || Battle.Moba == null || Battle.Winner != null) return false;
            if (Battle.Moba.Merit[0] < MobaState.UltimateCost) return false;
            SkybladeAiming = true;
            Command?.Say(Loc.Current == Loc.Lang.Zh
                ? "天剑瞄准中：左键点击沙盘降下天剑 · 右键取消"
                : "Skyblade aiming: Left-click board to strike · Right-click cancel", true);
            return true;
        }

        /// <summary>退出桌面天剑精准瞄准模式。</summary>
        public void CancelSkybladeAiming(bool silent = false)
        {
            if (!SkybladeAiming) return;
            SkybladeAiming = false;
            if (!silent)
                Command?.Say(Loc.Current == Loc.Lang.Zh ? "已取消天剑瞄准" : "Skyblade aiming cancelled");
        }
        float acc, fightTime, coverLeaveUntil = -1f;
        int foeStart, meStart;
        readonly List<BattleEvent> frameEvents = new(64);
        UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset modifiedUrp;
        float savedRenderScale = 1f;
        bool loggedDesktopScale;

        /// <summary>主线程核心分系统耗时指数移动平均（ms），供性能调优遥测。</summary>
        public static float ProfSimMs, ProfAiMs, ProfPhysMs, ProfViewMs, ProfFieldMs, ProfSignsMs;
        static readonly double SwTickToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        static void AccProf(ref float avg, long t0)
        {
            float ms = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * SwTickToMs);
            avg = avg <= 0f ? ms : avg * 0.9f + ms * 0.1f;
        }

        void SyncDesktopRenderScale()
        {
            // Android can reach Start before the headset finishes XR startup.
            if (Application.platform == RuntimePlatform.Android || UnityEngine.XR.XRSettings.isDeviceActive || (mr && mr.Active)) return;
            Application.targetFrameRate = 120;
            if ((Application.isEditor || Screen.width > 2200) && UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp)
            {
                if (!modifiedUrp)
                {
                    modifiedUrp = urp;
                    savedRenderScale = urp.renderScale;
                }
                urp.renderScale = Application.isEditor
                    ? Mathf.Max(1f, urp.renderScale)
                    : Mathf.Clamp(2200f / Screen.width, 0.72f, 1f);
                if (!loggedDesktopScale)
                {
                    loggedDesktopScale = true;
                    Debug.Log($"[WarGame] 桌面渲染缩放: Screen={Screen.width}x{Screen.height}, RenderScale={urp.renderScale:F2}");
                }
            }
        }

        void RestoreRenderScale()
        {
            if (modifiedUrp)
            {
                modifiedUrp.renderScale = savedRenderScale;
                modifiedUrp = null;
            }
        }

        void OnDestroy() => RestoreRenderScale();

#if UNITY_ANDROID && !UNITY_EDITOR
        // Keep the same stereo buffers and MSAA. Only adjust the periphery in
        // a live tabletop battle, leaving the menu and immersive view alone.
        bool tableFight, raisedFoveation;

        void LateUpdate()
        {
            bool fighting = CampaignMode && Now == Phase.Fight && !Paused && tray &&
                tray.Mode == TrayRig.ScaleMode.Table && mr && mr.Active;
            if (fighting == tableFight) return;
            if (!fighting) { RestoreFoveation(); return; }
            tableFight = true;
            var settings = Pico.PXR_ProjectSetting.GetProjectConfig();
            if (!settings || settings.enableETFR || settings.foveationLevel != Pico.FoveationLevel.Med) return;
            var current = Pico.PXR_FoveationRendering.GetFoveationLevel();
            if (current != Pico.FoveationLevel.Med) return;
            raisedFoveation = Pico.PXR_FoveationRendering.SetFoveationLevel(Pico.FoveationLevel.High, false);
            Debug.Log($"[TableQuality] fight FFR High accepted={raisedFoveation}");
        }

        void RestoreFoveation()
        {
            tableFight = false;
            if (!raisedFoveation) return;
            raisedFoveation = false;
            if (!Pico.PXR_FoveationRendering.SetFoveationLevel(Pico.FoveationLevel.Med, false))
                Debug.LogWarning("[TableQuality] could not restore FFR Med");
        }

        void OnDisable() => RestoreFoveation();
        void OnApplicationPause(bool paused) { if (paused) RestoreFoveation(); }
#endif

        System.Func<double, double, double, Vector3> effectPosition;

        void Start()
        {
            effectPosition = SimToWorld;
            EnsureArmory();
            ProfSimMs = ProfAiMs = ProfPhysMs = ProfViewMs = ProfFieldMs = ProfSignsMs = 0f;
            SyncDesktopRenderScale();
            // 编辑器里摆着看的那套两军预览（ArmyPreview）不进游戏
            var preview = board ? board.Find("Armies_Preview") : null;
            if (preview) preview.gameObject.SetActive(false);
            if (board) BoardBatchOptimizer.Optimize(board, view ? view.mobaView : board.GetComponentInChildren<MobaArenaView>(true), stage);
            standard = fieldStandards.Where(g => g && g.name.ToLowerInvariant().Contains("kingdom")).Select(g => g.transform).FirstOrDefault();
            if (mr && mr.cam) mr.cam.enabled = false;   // 头显相机等设备起来再开（Update），编辑器里用 SeatCamera
            Listen(false);
            if (MRInput.Sim && previewCamera) MRInput.SimEye = previewCamera.transform;   // 编辑器假手模式：头 = 座位预览相机
            if (deck)
            {
                deck.OnReady += () => { if (SetupPending && !tray.Grabbing) { setupDone = true; Debug.Log("[WT-IN] setup-ready"); } };
                deck.OnFight += StartFight;
                deck.OnEra += k => { if (!switching && k != Settings.Era && (Now == Phase.Place || Now == Phase.Deploy || Now == Phase.Over)) StartCoroutine(SwitchEra(k)); };
                deck.OnMode += CycleScaleMode;
                deck.OnViewHeight += () =>
                {
                    if (!tray || !tray.Immersive || tray.Sliding) return;
                    bool nextHigh = !tray.Overlook;
                    if (nextHigh) Follow.Stop();
                    tray.SetOverlook(nextHigh);
                };
                // 11-17：令牌换成按钮——按哪个就是对全军下哪道令；放大模式里点小战场图 = 站到那里去
                // 12-15：手动指挥模式下恢复全军令（自动作战时右台不显示，OnOrderToken 也会忽略）
                deck.OnOrder += i => OnOrderToken((OrderRack.Order)i);

                // 12-09/12-11：点在自己的兵身上 = 自动降落 1.7m 第三人称跟随这个兵（UnitFollow）；点空地 = 站过去并停止跟随
                deck.OnMapPick += (x, z) =>
                {
                    if (!tray || !tray.Immersive || tray.Sliding) return;
                    if (Follow.TryPick(Battle, x, z, out double fx, out double fz))
                    {
                        tray.SetOverlook(false);
                        tray.StandAt(fx, fz);
                    }
                    else { Follow.Stop(); tray.StandAt(x, z); }
                };
                deck.OnMobaToggleLane += () => { PreferredSummonLane = -PreferredSummonLane; };
                deck.OnMobaSummon += (kind, lane) => { if (Command != null && Now == Phase.Fight) { PreferredSummonLane = lane; Command.TrainUnit(kind, lane); } };
                deck.OnMobaUltimate += (tx, tz) => { if (Command != null && Now == Phase.Fight) Command.CastUltimate(tx, tz); };
                deck.OnMobaUpgradeTech += () => { if (Command != null && Now == Phase.Fight) Command.UpgradeTech(); };
                deck.OnMobaCycleStance += () => { Command?.CycleSelectedStance(); };
                deck.OnMobaSelectSquad += grp =>
                {
                    if (Command != null && (Now == Phase.Deploy || Now == Phase.Fight))
                    {
                        Command.SelectOnly(grp);
                        if (tutorial) tutorial.OnAction("select_squad");
                    }
                };
                deck.OnMobaOrderSquadToPoint += (grp, tx, tz) =>
                {
                    if (Command != null && (Now == Phase.Deploy || Now == Phase.Fight))
                    {
                        Command.OrderSquadTo(grp, tx, tz);
                        if (tutorial) tutorial.OnAction("moba_order");
                    }
                };
            }
            if (menu) menu.OnBegin += () =>
            {
                if (Now != Phase.Cover) return;
                // 设置里点了“重新定位”：忘掉沙盘的位置，这一局开头重新走“手掌按桌面 → 调整 → 放好了”
                if (menu.TakeReplace()) { if (tray) tray.Unplace(); setupDone = false; placedCue = false; Debug.Log("[WT-IN] replace-table"); }
                CampaignMode = menu.StartedBy == MenuCover.Action.Begin && campaign;
                SkirmishMode = menu.StartedBy == MenuCover.Action.Skirmish || menu.StartedBy == MenuCover.Action.Lan1v1;
                autoStartLan = menu.StartedBy == MenuCover.Action.Lan1v1;
                repositionReturnPhase = null;
                skirmishBlocks.Clear();
                coverLeaveUntil = !(mr && mr.Active) && menu.hero ? Time.time + 0.55f : -1f;
                Now = Phase.Place; if (!CampaignMode && tutorial) tutorial.Begin(mr && mr.Active);   // 无论哪种开局均在摆沙盘/开局阶段给出软引导
            };
            if (menu) menu.sound = sound;
            if (menu && library) { library.menu = menu; library.sound = sound; menu.OnPieceLib += library.Open; }
            if (result) result.sound = sound;
            if (pause)
            {
                pause.sound = sound;
                pause.OnToggle += open =>
                {
                    lanConfirmUntil = 0f;
                    Paused = open;
                    if (open) { CancelSkybladeAiming(true); view?.mobaView?.ClearLandmarks(); }
                };
                pause.UseAlt = a => a == PauseMenu.Action.Mode && (Command != null ? !Command.Automatic : Settings.ManualCombat);   // 手动时「指挥方式」票根写「自动作战」
                // 按当前阶段与联机状态动态隔离暂停菜单选项：战役地图/摆沙盘/联机1v1 隐藏无效的指挥方式与战速，摆沙盘期隐藏重复定位
                pause.ShowItem = a => a switch
                {
                    PauseMenu.Action.Mode => (Now == Phase.Deploy || Now == Phase.Fight) && !LanSession.Linked,
                    PauseMenu.Action.Speed => (Now == Phase.Deploy || Now == Phase.Fight) && !LanSession.Linked,
                    PauseMenu.Action.Replace => Now != Phase.Place,
                    _ => true
                };
                pause.OnEscapeOverride = () => { if (!SkybladeAiming) return false; CancelSkybladeAiming(); return true; };
                pause.OnPick += a =>
                {
                    Paused = false; CancelSkybladeAiming(true);
                    if (a == PauseMenu.Action.Camp) { repositionReturnPhase = null; ShowCover(); }
                    else if (a == PauseMenu.Action.Mode) ToggleCombatMode();
                    else if (a == PauseMenu.Action.Replace) BeginInGameReposition();
                    else if (a == PauseMenu.Action.Quit) { repositionReturnPhase = null; ShowCover(); QuitGame(); }   // 二次确认后才会走到这里
                };
            }
            if (result) result.OnPick += a =>
            {
                result.Hide();
                if (CampaignMode && campaign && campaign.Pending)
                {
                    // 战役：“再战”= 这一仗重打（兵力原样）；“回营”= 认下结果，回作战地图（赢了先发奖励）
                    if (a == ResultBoard.Action.Again && Battle.Winner != 0) { campaign.Retry(); view.Clear(); Begin(); }
                    else { LeaveBattle(); Now = Phase.Camp; campaign.Continue(); }
                    return;
                }
                if (a == ResultBoard.Action.Again) { view.Clear(); Begin(); }
                else ShowCover();
            };
            if (!campaign) campaign = gameObject.AddComponent<Campaign.CampaignDirector>();
            if (!hud)
            {
                hud = new GameObject("BattleHUD").AddComponent<BattleHUD>();
                hud.transform.SetParent(transform, false);
            }
            hud.game = this; hud.mr = mr; hud.editorEye = previewCamera ? previewCamera.transform : null;
            if (!socketVfx)
            {
                socketVfx = new GameObject("SocketVfxSystem").AddComponent<SocketVfxSystem>();
                socketVfx.transform.SetParent(transform, false);
            }
            if (!qrSummon)
            {
                qrSummon = new GameObject("QrSummonController").AddComponent<QrSummonController>();
                qrSummon.transform.SetParent(transform, false);
            }
            qrSummon.game = this;
            if (!photoStudio)
            {
                photoStudio = new GameObject("PhotoStudioController").AddComponent<PhotoStudioController>();
                photoStudio.transform.SetParent(transform, false);
            }
            photoStudio.game = this;
            if (!skirmish)
            {
                skirmish = new GameObject("SkirmishKit").AddComponent<SkirmishKit>();
                skirmish.transform.SetParent(transform, false);
            }
            skirmish.game = this;
            if (!deployGrid)
            {
                deployGrid = new GameObject("DeployGrid").AddComponent<DeployGrid>();
                deployGrid.transform.SetParent(transform, false);
            }
            deployGrid.game = this;
            if (!RimPieces.I) { var rim = new GameObject("RimPieces").AddComponent<RimPieces>(); rim.transform.SetParent(transform, false); rim.game = this; rim.walnut = library ? library.walnut : null; rim.iron = library ? library.iron : null; }   // 12-17 棋子库：备战棋子立在沙盘边缘
            SetupLan();
            if (!skyUltimate)
            {
                skyUltimate = new GameObject("SkyUltimateSpectacle").AddComponent<SkyUltimateSpectacle>();
                skyUltimate.transform.SetParent(transform, false);
            }
            skyUltimate.hitFx = hitFx;
            if (!skyMeteor) skyMeteor = GetComponentInChildren<SkyMeteorSpectacle>(true);
            if (!skyMeteor)
            {
                skyMeteor = new GameObject("SkyMeteorSpectacle").AddComponent<SkyMeteorSpectacle>();
                skyMeteor.transform.SetParent(transform, false);
            }
            skyMeteor.hitFx = hitFx;
            skyMeteor.shakeHost = skyUltimate;
            if (!megalithSpectacles) megalithSpectacles = GetComponentInChildren<MrMegalithSpectacles>(true);
            if (!megalithSpectacles)
            {
                megalithSpectacles = new GameObject("MrMegalithSpectacles").AddComponent<MrMegalithSpectacles>();
                megalithSpectacles.transform.SetParent(transform, false);
            }
            megalithSpectacles.hitFx = hitFx;
            megalithSpectacles.shakeHost = skyUltimate;
            if (view && view.mobaView) view.mobaView.hitFx = hitFx;
            if (!mythicSpectacle)
            {
                mythicSpectacle = new GameObject("MrMythicSpectacle").AddComponent<MrMythicSpectacle>();
                mythicSpectacle.transform.SetParent(transform, false);
            }
            mythicSpectacle.game = this;
            if (!steamTank) steamTank = GetComponentInChildren<SteamTankController>(true);
            if (!steamTank)
            {
                steamTank = new GameObject("SteamTankController").AddComponent<SteamTankController>();
                steamTank.transform.SetParent(transform, false);
            }
            // 11-20 小队令：三枚小令的画面（图标用指挥台军令按钮的同一套）
            if (!squad)
            {
                squad = new GameObject("SquadRadial").AddComponent<SquadRadial>(); squad.transform.SetParent(transform, false); squad.game = this;
                if (deck) for (int i = 0; i < 3; i++) squad.icons[i] = deck.orderCap[i] ? deck.orderCap[i].a : null;
            }
            ShowCover();
        }

        /// <summary>同一时间只留一个 AudioListener：头显起来后用头显相机，编辑器里用座位预览相机（3D 战斗声的方位跟着它）。</summary>
        void Listen(bool headset)
        {
            var xl = mr && mr.cam ? mr.cam.GetComponent<AudioListener>() : null;
            var pl = previewCamera ? previewCamera.GetComponent<AudioListener>() : null;
            if (xl) xl.enabled = headset;
            if (pl) pl.enabled = !headset;
        }

        public void ShowCover()
        {
            if (Now == Phase.Place && !setupDone)
            {
                placedCue = false;
                if (tray) { tray.EasyMove = false; tray.Armed = false; }
            }
            Now = Phase.Cover;
            if (campaign) campaign.Exit();
            CampaignMode = false;
            SkirmishMode = false; skirmishBlocks.Clear();
            LeaveLan();
            if (skirmish) skirmish.Show(false);
            if (deployGrid) deployGrid.Show(false);
            view.Clear();
            if (sound) sound.StopBattle();
            if (field) field.Clear();
            if (skyUltimate) skyUltimate.HideAndReset();
            if (skyMeteor) skyMeteor.HideAndReset();
            if (megalithSpectacles) megalithSpectacles.HideAndReset();
            if (mythicSpectacle) mythicSpectacle.HideAll();
            if (steamTank) steamTank.HideAndReset();
            if (result) result.Hide();
            if (tutorial) tutorial.Stop();
            if (pause) { pause.Close(); pause.Available = false; }
            Paused = false;
            CancelSkybladeAiming(true);
            Battle = null; Command = null;
            if (cover) cover.SetActive(true);
            SyncSceneLights(true);
            SetScaleMode(TrayRig.ScaleMode.Table, true);   // 回封面：回到桌面大小、打开透视（不做淡入淡出，封面自己有入场）
            foreach (var s in fieldStandards) if (s) s.SetActive(false);
            // 封面不出现游戏场景（10-31 用户）：沙盘藏起来，开局才出现
            if (board) board.gameObject.SetActive(false);
        }

        /// <summary>12-18：局内从暂停菜单触发重新定位沙盘，摆完桌后无缝恢复到原阶段。</summary>
        void BeginInGameReposition()
        {
            if (!tray) return;
            if (Now != Phase.Place) repositionReturnPhase = Now;
            SetScaleMode(TrayRig.ScaleMode.Table, true);
            if (skirmish) skirmish.Show(false);
            if (deployGrid) deployGrid.Show(false);
            if (campaign && campaign.Map) campaign.Map.Live = false;
            tray.Unplace();
            setupDone = false;
            placedCue = false;
            Now = Phase.Place;
            if (sound) sound.Cue("page");
            Debug.Log("[WT-IN] in-game-reposition from=" + repositionReturnPhase);
        }

        void SyncSceneLights(bool coverVisible)
        {
            foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!l || l.type == LightType.Directional) continue;
                bool underCover = cover && l.transform.IsChildOf(cover.transform);
                bool underTitan = l.name.StartsWith("Titan", System.StringComparison.Ordinal);
                bool underLibrary = library && l.transform.IsChildOf(library.transform);
                bool isDeskLight = l.name.StartsWith("Desk", System.StringComparison.Ordinal) || (l.transform.parent && l.transform.parent.name == "DeskSet");
                if (underCover || underTitan)
                    l.enabled = coverVisible;
                else if ((underLibrary || isDeskLight) && !coverVisible && !(library && library.IsOpen))
                    l.enabled = false;
            }
        }

        public void EnsureArmory()
        {
            if (armory) return;
            armory = gameObject.AddComponent<ArmoryPanel>();
            armory.Init(this);
        }

        /// <summary>开局：沙盘真实地形 + 原型默认布阵方案，进入布阵阶段。</summary>
        Animator campaignTitan;
        bool windup, bossSkin;
        double pulseTime;

        void SyncCampaignBoss()
        {
            var boss = Battle.Boss;
            if (Battle.ExpeditionChapter == 1 || !view.Views.TryGetValue(boss.Id, out var v) || !v.Root) return;
            if (!boss.Alive || boss.Gone)
            {
                if (bossSkin && Battle.ExpeditionChapter == 0 && mythicSpectacle) mythicSpectacle.HideAll();
                if (campaignTitan) campaignTitan.gameObject.SetActive(false);
                bossSkin = false;
                return;
            }
            var model = v.Root.transform;
            if (Battle.ExpeditionChapter == 0)
            {
                if (!mythicSpectacle || !mythicSpectacle.FollowCampaignBoss(board, model, boss)) return;
                if (Battle.Exposed && !windup) mythicSpectacle.TriggerColossusTelegraph(board, boss.X, boss.Z);
                if (windup && !Battle.Exposed)
                {
                    if (Battle.Time < pulseTime) mythicSpectacle.TriggerColossusInterrupt(board);
                    else mythicSpectacle.TriggerColossusStrike(board);
                }
            }
            else
            {
                if (!campaignTitan)
                {
                    var backdrop = cover ? cover.GetComponentInChildren<TitanBackdrop>(true) : null;
                    if (!backdrop || !backdrop.animator) return;
                    campaignTitan = Instantiate(backdrop.animator, model.parent, false);
                    foreach (var light in campaignTitan.GetComponentsInChildren<Light>(true)) light.enabled = false;
                    foreach (var r in campaignTitan.GetComponentsInChildren<Renderer>(true)) r.renderingLayerMask = 1;
                    campaignTitan.transform.localScale = Vector3.one * 0.154f;
                    campaignTitan.gameObject.SetActive(true);
                }
                campaignTitan.transform.localPosition = model.localPosition + Vector3.up * 0.077f;
                campaignTitan.transform.localRotation = model.localRotation * Quaternion.Euler(0, 90, 0);
                if (Battle.Exposed && !windup) campaignTitan.SetTrigger("Power");
                if (windup && !Battle.Exposed && hitFx)
                {
                    if (Battle.Time >= pulseTime) hitFx.BurstLavaImpact(model.position, board.lossyScale.x * 0.68f);
                    else hitFx.BurstBoltHit(model.position + board.up * (0.09f * board.lossyScale.x), true, board.lossyScale.x);
                }
            }
            if (!bossSkin)
                foreach (var renderer in v.Root.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = true;
            bossSkin = true; windup = Battle.Exposed; pulseTime = Battle.BossPulse;
        }

        public void Begin()
        {
            lanConfirmUntil = 0f;
            campaignTitan = null; windup = bossSkin = false;
            SyncDesktopRenderScale();
            ViewClear.Board = board;
            int seed = lanSeed ?? Random.Range(1, 1 << 20);   // 局域网开战：主机发来的种子（两边一致）
            bool camp = CampaignMode && campaign && campaign.Pending;
            var terrain = SkirmishMode ? new BoardTerrain(BoardMap.Half, campaign: true, siege: false)   // 沙盘对战：野战地形，不开推塔
                : new BoardTerrain(BoardMap.Half, camp, camp && campaign.IsSiege);
            var armies = terrain.Moba != null ? Scenario.RtsStarterArmies : Scenario.DefaultArmies;
            if (SkirmishMode) armies = SkirmishArmies();
            if (camp) { var (me, foe, sd) = campaign.BattleSetup(); armies = (me, foe); seed = sd; }
            Debug.Log($"[WarGame] 开局 种子 {seed}{(camp ? "（战役）" : "")}");
            double deployDist = terrain.Moba != null ? 48.0 : 34.0;
            var plan = Deploy.DefaultPlan((armies.Team0, armies.Team1), terrain, deployDist, expedition: camp);
            if (SkirmishMode)
            {
                if (skirmishBlocks.Count == 0) skirmishBlocks.AddRange(plan.Blocks);   // 第一局：两边各一小队步兵 + 弓手，之后玩家自己从兵匣加
                plan = new DeployPlan { Blocks = skirmishBlocks };                      // 同一个列表：布阵时拖动旗牌改的位置会留到下次重建
            }
            if (camp) Campaign.Expedition.Restore(campaign.Run, plan.Blocks, terrain);
            var (b, _) = Scenario.SetupBattle(armies, null, seed, deployDist, double.PositiveInfinity, "open", "xs", plan, terrain);
            if (camp) campaign.AfterSetup(b, plan.Blocks);
            if (skirmish) skirmish.Show(SkirmishMode);
            if (tutorial) tutorial.Stop();   // 摆放教学结束，布阵与观战提示由 HUD 显示。
            // 12-15 肉鸽教学：第 1 章前 5 层固定手动指挥，每仗教一项（见 Tutorial.BeginLesson）
            bool lessonBattle = camp && !Tutorial.CampaignDone && campaign.Run != null && campaign.Run.chapter == 0
                && campaign.Current != null && campaign.Current.layer < 5;
            // 12-18：从主菜单主动点击「教学」进入时，强制开启手动指挥并拉起 5 步实战引导，不再受默认自动作战开关屏蔽
            bool tutorialBattle = menu && menu.StartedBy == MenuCover.Action.Tutorial;
            bool manual = Settings.ManualCombat || lessonBattle || tutorialBattle || LanSession.Linked;   // 局域网对战两边都是真人指挥
            if (lessonBattle && tutorial) tutorial.BeginLesson(mr && mr.Active, campaign.Current.layer);
            if (manual && b.Moba != null && tutorial && (!Tutorial.Done || tutorialBattle) && !tutorial.Active) tutorial.Begin(mr && mr.Active);   // 手动指挥或教学局开启 5 步实战引导
            b.Deploying = true;
            if (b.Moba != null)
            {
                b.Moba.Loadouts[0] = RtsProfileStore.Current.ActiveLoadout.Clone();
                b.SetRuleMode(MobaRuleMode.StandardSinglePlayer);   // 单机人机：红方天剑用让分值（见 MobaState.Skyblade*Ai），玩家方吃 PlayerEdge 血甲加成（含开局部队）
            }
            Battle = b;
            Brain = new AI(b);
            Command = new BattleCommand(b, Brain, plan.Blocks, () =>
            {
                if (camp) campaign.StartClock(plan.Blocks);
                Battle.Deploying = false;
                Now = Phase.Fight;
                if (skirmish) skirmish.Show(false);   // 开战后收起左右兵匣
                if (deployGrid) deployGrid.Show(false);
                fightTime = 0;
                if (field) field.Clear();
                if (sound) sound.Cue("boom");
            }, automatic: !manual);
            if (signs) signs.SyncLegend();
            if (field) { field.Clear(); Command.Ordered += field.OnOrder; }
            if (sound) { sound.StopBattle(); Command.Ordered += (c, _) => sound.Order(c); }
            Command.Ordered += (_, _) => { if (mr && mr.Active && mr.ControllerMode) mr.Haptic(pinchHand >= 0 ? pinchHand : 1, 0.25f, 0.04f); };
            if (tutorial) { Command.Feedback += tutorial.OnAction; Command.Ordered += (c, _) => tutorial.OnAction(c); }
            Command.Feedback += k =>
            {
                if (k == "deny" && field) field.OnDeny();
                if (mr && mr.Active && mr.ControllerMode && (k == "select" || k == "deselect" || k == "fight"))
                    mr.Haptic(pinchHand >= 0 ? pinchHand : 1, 0.20f, 0.03f);
                if (!sound) return;
                if (k != "fight") sound.Cue(k == "deselect" ? "select" : k);   // 开战的鼓在开战回调里，不管从哪条路径开战都会响
            };
            if (result) result.Hide();
            if (skyUltimate) skyUltimate.HideAndReset();
            if (skyMeteor) skyMeteor.HideAndReset();
            if (megalithSpectacles) megalithSpectacles.HideAndReset();
            if (mythicSpectacle) { mythicSpectacle.EnsureBuilt(board); mythicSpectacle.HideAll(); }
            if (LanSession.Linked) { if (steamTank) steamTank.HideAndReset(); }   // 蒸汽坦克会改战局，联机两边无法对齐：不开
            else if (!camp && steamTank && board) steamTank.Setup(this, board);
            view.Build(b, board);
            if (deployGrid) deployGrid.Show(camp && !LanSession.Linked);   // 战役布阵：备战区 + 网格
            if (camp && TryGetComponent<Campaign.CampaignScenery>(out var scenery))
                scenery.SetStage(this, campaign.Run, campaign.Current);
            meStart = b.Agents.Count(a => a.Team == BattleCommand.Me);
            foeStart = b.Agents.Count(a => a.Team == BattleCommand.Foe);
            if (cover) cover.SetActive(false);
            SyncSceneLights(false);
            board.gameObject.SetActive(true);
            foreach (var s in fieldStandards) if (s) s.SetActive(true);
            CancelSkybladeAiming(true);
            Now = Phase.Deploy;
            DeployRemaining = AutoStartDelay;
            acc = 0; drawSlow = 1f;
            if (autoStartLan && SkirmishMode)
            {
                autoStartLan = false;
                ToggleLan();
            }
        }

        void Update()
        {
            float dt = Time.deltaTime;
            KeyHint.Hidden = mr && mr.Active;   // 头显里没有键盘：界面上的按键提示一律隐藏
            if (mr && mr.cam && !mr.cam.enabled && UnityEngine.XR.XRSettings.isDeviceActive)
            {
                RestoreRenderScale();
                mr.cam.enabled = true;
                if (previewCamera) previewCamera.gameObject.SetActive(false);
                Listen(true);
            }
            // 兵符合拢后：沙盘已经摆好（编辑器里 / 重开一局）就直接开局，否则等玩家按掌摆好
            if (Now == Phase.Place && !Paused)
            {
                if (tray) tray.Armed = !tray.Placed;   // 11-16：沙盘自己出现在玩家正前方（TrayRig），不用手掌按桌面
                // 11-10 用户：开局要强制先把沙盘挪好再继续 → 沙盘摆出来以后进入“调整”：单手捏把手就能拖（自动正对玩家），
                // 双手可转 / 缩放；摆好了手指点一下木框正中的“放好了”，两军才落到沙盘上。头显外（编辑器）直接开局
                bool headsetSetup = tray && mr && mr.Active && !setupDone;
                if (tray && tray.Placed && !placedCue)
                {
                    placedCue = true;
                    if (headsetSetup && CampaignMode && campaign) campaign.PrepareTable(this);
                    if (sound && mr && mr.Active) sound.Cue("place");
                }
                if (!tray || tray.Placed)
                {
                    if (field) field.Palm(null, 0f);
                    if (headsetSetup)
                    {
                        tray.EasyMove = true;   // “放好了”在指挥台正中的大按钮上（deck.OnReady）
                    }
                    if (!headsetSetup || setupDone)
                    {
                        if (coverLeaveUntil < 0f || Time.time >= coverLeaveUntil)
                        {
                            coverLeaveUntil = -1f;
                            if (tray) { tray.Armed = false; tray.EasyMove = false; }
                            if (repositionReturnPhase is { } retPhase)
                            {
                                repositionReturnPhase = null;
                                Now = retPhase;
                                // 仅当战役地图未处于战利品/补给/遗迹发卡态时恢复 Map.Live，防止军旗与远端编成表叠穿卡片
                                if (retPhase == Phase.Camp && campaign && campaign.Map)
                                    campaign.Map.Live = !(campaign.Cards && campaign.Cards.Showing);
                                if (retPhase == Phase.Deploy)
                                {
                                    if (skirmish) skirmish.Show(SkirmishMode);
                                    if (deployGrid) deployGrid.Show(CampaignMode && !LanSession.Linked);
                                }
                            }
                            else if (CampaignMode && campaign) { Now = Phase.Camp; if (tutorial) tutorial.Stop(); campaign.Enter(this); if (cover) cover.SetActive(false); }
                            else Begin();
                        }
                    }
                }
            }
            if (sound) sound.Music(Now switch { Phase.Deploy or Phase.Camp => GameAudio.Track.Deploy, Phase.Fight => GameAudio.Track.Battle, Phase.Over => GameAudio.Track.End, _ => GameAudio.Track.Title });
            if (tutorial && field && Now != Phase.Camp) field.focus = tutorial.Tick(this);   // 交战放战斗曲，其余阶段放安静曲（换曲时交叉淡入淡出）
            if (pause) pause.Available = Now == Phase.Deploy || Now == Phase.Fight || Now == Phase.Camp || SetupPending;
            if (!CampaignMode && Pressed(Key.Tab) && !Paused && !(mr && mr.Active) && (Now == Phase.Cover || Now == Phase.Deploy))
            {
                EnsureArmory();
                armory.Toggle();
            }
            if (armory && armory.IsOpen && Now != Phase.Cover && Now != Phase.Deploy)
                armory.Hide();
            bool armoryOpen = armory && armory.IsOpen;

            if (deck)
            {
                // 指挥台：调整沙盘时大按钮是“放好了”，布阵时是“开战”，MOBA 战斗期切为天剑圣晶；结算期（Phase.Over）统一隐藏底部指挥台不与结算板抢焦点
                bool isMoba = Battle?.Moba != null;
                bool inGame = Now == Phase.Deploy || Now == Phase.Fight;
                deck.show = !Paused && !armoryOpen && (inGame || SetupPending);
                bool manualCmd = Command != null && !Command.Automatic;
                deck.mobaMode = isMoba && (Now == Phase.Deploy || (Now == Phase.Fight && manualCmd));
                // 联机 1v1 搜索对手期间隐藏「击鼓开战」大鼓，避免误导玩家拍鼓后被弹窗拒绝
                deck.main = SetupPending ? ConsoleDeck.Main.Ready : Now == Phase.Deploy && !switching && !LookingForPeer && (CampaignMode || !tutorial || tutorial.AllowFight) ? ConsoleDeck.Main.Fight : ConsoleDeck.Main.None;
                // 联机搜索对手及联机大厅期间锁定时代切换，防止握手期间场景重建导致双端不同步
                deck.eraLive = !switching && !CampaignMode && !LookingForPeer && !LanSession.Linked && (SetupPending || Now == Phase.Deploy || Now == Phase.Over);   // 战役固定中古；保留 5 时代风格切换
                deck.hideEras = CampaignMode || Now == Phase.Fight;
                deck.modeLive = inGame && !(stage && stage.Switching);
                deck.orderLive = Now == Phase.Fight && manualCmd;   // 12-15：手动指挥时右台全军令可用
                deck.nudgeOrders = deck.orderLive && Command.AllOwnIdle && fightTime > 2.0f;
            }
            if (tray) tray.Blocked = Paused || armoryOpen || (orders && orders.Captures) || Command != null && Command.Pinch.Holding.HasValue || deck && deck.Captures;
            // 11-06 自查：暂停菜单打开时旗牌、去向箭头、说明牌还在后面亮着，画面乱 → 暂停时一并收起（把手照常显示）
            if (signs)
            {
                long tSigns = System.Diagnostics.Stopwatch.GetTimestamp();
                bool legend = Command != null && !Command.Automatic && (Now == Phase.Deploy || Now == Phase.Fight) && !Paused && !armoryOpen;
                signs.Tick(armoryOpen || Now == Phase.Over || Now == Phase.Cover || Now == Phase.Place || Now == Phase.Camp || Paused ? null : Command, this, tray, legend);
                AccProf(ref ProfSignsMs, tSigns);
            }
            // 暂停键 / 暂停菜单 / 军械库打开时，不交给战场（不会误选部队、误划线）
            bool blocked = armoryOpen || (pause && (pause.Captures || pause.Open));
            if (blocked) { if (Command != null) Command.Pinch.Cancel(); if (fingerCue) fingerCue.Tick(false, -1, this); }
            else if (Now == Phase.Fight && Command.Observing)
            {
                Command.Update(dt, null, false, null);
                if (fingerCue) fingerCue.Tick(false, -1, this);
                if (Pressed(Key.P) && !pause) Paused = !Paused;
                if (Pressed(Key.T)) Slow = !Slow;
            }
            else if (mr && mr.Active) HeadsetInput(); else PreviewInput();
            // 调试/演示三大破界巨物奇观：F9/F10/F11 或 persistentDataPath/trigger_{meteor,blade,colossus}.flag（XR 与桌面通用）
            if ((Now == Phase.Deploy || Now == Phase.Fight) && board)
            {
                bool poll = Time.unscaledTime >= nextMeteorFlagPoll;
                if (poll) nextMeteorFlagPoll = Time.unscaledTime + 0.20f;
                bool ConsumeDebugTrigger(Key k, string flagName)
                {
                    if (Keyboard.current != null && Keyboard.current[k].wasPressedThisFrame) return true;
                    if (!poll) return false;
                    string fp = System.IO.Path.Combine(Application.persistentDataPath, flagName);
                    if (!System.IO.File.Exists(fp)) return false;
                    try { System.IO.File.Delete(fp); } catch { }
                    return true;
                }

                if (ConsumeDebugTrigger(Key.F9, "trigger_meteor.flag") && skyMeteor)
                {
                    if (megalithSpectacles) megalithSpectacles.HideAndReset();
                    Debug.Log("[WT-METEOR] Triggered via debug hotkey/flag");
                    skyMeteor.Trigger(board, Vector3.zero, true, mr && mr.Active);
                }
                else if (ConsumeDebugTrigger(Key.F10, "trigger_blade.flag") && megalithSpectacles)
                {
                    if (skyMeteor) skyMeteor.HideAndReset();
                    Debug.Log("[WT-MEGA-BLADE] Triggered via debug hotkey/flag");
                    megalithSpectacles.TriggerTitanBlade(board, Vector3.zero, mr && mr.Active);
                }
                else if (ConsumeDebugTrigger(Key.F11, "trigger_colossus.flag") && megalithSpectacles)
                {
                    if (skyMeteor) skyMeteor.HideAndReset();
                    Debug.Log("[WT-MEGA-COLOSSUS] Triggered via debug hotkey/flag");
                    megalithSpectacles.TriggerColossusTitan(board, Vector3.zero, mr && mr.Active);
                }
            }
            PokeTroops();
            // 12-15：手动指挥时恢复右侧令架（11-10 起代替指挥手势），自动作战时收起
            bool manualOrders = Command != null && !Command.Automatic;
            if (orders && !ordersHooked) { orders.OnOrder += OnOrderToken; ordersHooked = true; }
            if (orders) orders.Tick(manualOrders && (Now == Phase.Deploy || Now == Phase.Fight) && !Paused, manualOrders && Now == Phase.Fight && !blocked && !(tray && tray.Grabbing));
            if (Battle == null) return;
            TickLanLobby();
            if (!Paused && Now == Phase.Deploy && Command.Automatic && !SkirmishMode)
            {
                // Give the player another full window after moving a squad or the board.
                if (LookingForPeer || (SkirmishMode && skirmish && skirmish.Captures) ||
                    Command.Pinch.Drawing || (tray && (tray.Grabbing || tray.Sliding)) || switching || (deployGrid && deployGrid.Captures))
                    DeployRemaining = AutoStartDelay;
                else if (!blocked && !(stage && stage.Switching))
                {
                    DeployRemaining = Mathf.Max(0, DeployRemaining - Mathf.Min(Time.unscaledDeltaTime, .25f));
                    if (DeployRemaining <= 0) StartFight();
                }
            }
            else if (CampaignMode && !Paused && campaign.Pending) campaign.TickClock(Time.unscaledDeltaTime);
            frameEvents.Clear();
            var events = frameEvents;
            bool lanLoop = TickLanFight(dt, events);
            if (!lanLoop && !Paused)
            {
                // 划线或方案 A 战略台拖放天剑/援军瞄准时战场自动放慢（松手恢复）
                bool slowing = Command.Pinch.DragPreview.HasValue || Command.PreviewLine.HasValue || Command.Pinch.Radial.HasValue || (deck && deck.DraggingAction);
                drawSlow = Mathf.MoveTowards(drawSlow, slowing ? DrawSlowFactor : 1f, dt * 3f);
                acc += dt * TimeScale;
                int steps = Mathf.Min(4, Mathf.FloorToInt(acc / Step));   // 卡顿时最多追 4 步，避免追帧雪崩
                acc -= steps * Step;
                if (acc > Step * 4) acc = 0;
                if (steps > 0)
                {
                    long tSim = System.Diagnostics.Stopwatch.GetTimestamp();
                    var res = Run.RunSteps(Battle, Brain, null, steps, Step, null);
                    events.AddRange(res.Events);
                    AccProf(ref ProfSimMs, tSim);
                    float aiMs = (float)res.AiMs, physMs = (float)res.SimMs;
                    ProfAiMs = ProfAiMs <= 0f ? aiMs : ProfAiMs * 0.9f + aiMs * 0.1f;
                    ProfPhysMs = ProfPhysMs <= 0f ? physMs : ProfPhysMs * 0.9f + physMs * 0.1f;
                }
                if (Now == Phase.Fight) fightTime += steps * Step;
            }
            if (!CampaignMode && !LanSession.Linked && steamTank && board && !Paused && (Now == Phase.Deploy || Now == Phase.Fight || Now == Phase.Over))
                steamTank.Tick(dt * TimeScale);
            Battle.DrainPendingEvents(events);
            // 小队令生效：眼前闪“某队 · 冲锋”（和令牌对全军下令同一块牌子）
            if (Command.LastSquadOrder is { } so && so.t != lastSquadT)
            {
                lastSquadT = so.t;
                var gg = so.order == 1 ? Gesture.Hold : so.order == 2 ? Gesture.Retreat : Gesture.Charge;
                LastGesture = (gg, Time.time);
                if (gestureFlash) gestureFlash.Show(gg, true, so.group);
                Debug.Log($"[WT-IN] squad-order {so.group} {BattleCommand.SquadOrders[so.order]}");
            }
            Command.Events(events);
            long tView = System.Diagnostics.Stopwatch.GetTimestamp();
            if (view && view.mobaView) view.mobaView.HideLandmarksOverlay = Paused || Now == Phase.Over || Now == Phase.Cover;
            view.Sync(lanLoop ? dt * LanSpeed : Paused ? 0 : dt * TimeScale, events);
            if (Battle.Boss != null && !Paused) SyncCampaignBoss();
            Follow.Tick(Battle, tray, view.Bushes, board);
            AccProf(ref ProfViewMs, tView);
            if (sound) sound.Battle(events, Battle, effectPosition);
            if (hitFx) hitFx.Play(events, Battle, effectPosition, board.lossyScale.x / BoardMap.BoardScale, view);
            // 11-20 爆破兵自爆 + 4A 高空破界大招 + 纯正欧美奇幻 MR 三大奇观事件驱动
            foreach (var ev in events)
            {
                OnBattleEvent?.Invoke(ev);
                if (tutorial) tutorial.NotifyBattleEvent(ev, Battle);
                if (ev is BlastEvent be)
                {
                    if (hitFx) hitFx.Dust(SimToWorld(be.X, Battle.Terrain!.Height(be.X, be.Z) + 1, be.Z), board.lossyScale.x / BoardMap.BoardScale * 0.6f);
                    if (sound) sound.Cue("boom");
                }
                else if (ev is CommanderEvent && skyUltimate && board)
                {
                    skyUltimate.PulseBoardShake(board, 0.35f, 0.0028f);
                }
                else if (ev is CommanderUltimateEvent cu && (skyUltimate || skyMeteor || megalithSpectacles) && board)
                {
                    float y = (float)(Battle.Terrain?.Height(cu.X, cu.Z) ?? 1.4);
                    var localP = new Vector3(-(float)cu.X, y, (float)cu.Z) * BoardMap.Yard;
                    bool isGoldUlt = cu.Team == 0 && Battle.Moba != null && Battle.Moba.Loadouts != null && Battle.Moba.Loadouts.Length > 0 && Battle.Moba.Loadouts[0].GoldenSkyblade;
                    if (mr && mr.Active)
                    {
                        int pick = (mrUltCycle++) % 3;
                        if (pick == 1 && megalithSpectacles)
                            megalithSpectacles.TriggerTitanBlade(board, localP, true);
                        else if (pick == 2 && megalithSpectacles)
                            megalithSpectacles.TriggerColossusTitan(board, localP, true);
                        else if (skyMeteor)
                            skyMeteor.Trigger(board, localP, cu.Team == 0, true);
                        else if (megalithSpectacles)
                            megalithSpectacles.TriggerTitanBlade(board, localP, true);
                        else if (skyUltimate)
                            skyUltimate.Trigger(board, localP, cu.Team == 0, isGoldUlt);
                    }
                    else if (skyUltimate)
                    {
                        skyUltimate.Trigger(board, localP, cu.Team == 0, isGoldUlt);
                    }
                }
                else if (ev is ReinforceSummonEvent rs && mythicSpectacle && board)
                {
                    mythicSpectacle.TriggerReinforcePortal(board, rs.Team, rs.Kind, rs.X, rs.Z);
                    if (skyUltimate) skyUltimate.PulseBoardShake(board, 0.24f, 0.0020f);
                }
                else if (ev is DragonStrikeEvent ds && mythicSpectacle && board)
                {
                    mythicSpectacle.TriggerDragonStrike(board, ds.Team, ds.X, ds.Z, ds.SweepEndZ);
                    if (skyUltimate) skyUltimate.PulseBoardShake(board, 0.36f, 0.0028f);
                    if (sound) sound.Cue("horn");
                }
                else if (ev is ColossusAwakenEvent ca && mythicSpectacle && board)
                {
                    mythicSpectacle.TriggerColossusAwaken(board, ca.X, ca.Z);
                    if (skyUltimate) skyUltimate.PulseBoardShake(board, 0.45f, 0.0035f);
                    if (sound) sound.Cue("boom");
                }
                else if (ev is ColossusTelegraphEvent ct && mythicSpectacle && board)
                {
                    mythicSpectacle.TriggerColossusTelegraph(board, ct.X, ct.Z);
                }
                else if (ev is ColossusStrikeEvent && mythicSpectacle && board)
                {
                    mythicSpectacle.TriggerColossusStrike(board);
                    if (skyUltimate) skyUltimate.PulseBoardShake(board, 0.45f, 0.0040f);
                    if (sound) sound.Cue("boom");
                }
                else if (ev is ColossusInterruptEvent && mythicSpectacle && board)
                {
                    mythicSpectacle.TriggerColossusInterrupt(board);
                    if (skyUltimate) skyUltimate.PulseBoardShake(board, 0.30f, 0.0024f);
                    if (sound) sound.Cue("select");
                }
                else if (ev is StructureHitEvent sh && sh.Destroyed && skyUltimate && board)
                {
                    skyUltimate.PulseBoardShake(board, sh.IsCrystal ? 0.55f : 0.36f, sh.IsCrystal ? 0.0042f : 0.0030f);
                }
                else if (ev is HammerSlamEvent hs && hs.HitStructure && skyUltimate && board)
                {
                    skyUltimate.PulseBoardShake(board, 0.22f, 0.0018f);
                }
            }
            if (SkybladeAiming && (Now != Phase.Fight || Paused || Battle?.Moba == null || Battle.Winner != null || Battle.Moba.Merit[0] < MobaState.UltimateCost))
                SkybladeAiming = false;

            if (field)
            {
                field.cursorPoint = (mr && mr.Active) ? null : lastDesktopPoint;
                field.previewLane = (Now == Phase.Deploy || Now == Phase.Fight) && deck ? deck.HoverPreviewLane : 0;

                if (Now == Phase.Fight && SkybladeAiming && Battle?.Moba != null)
                {
                    var moba = Battle.Moba;
                    P2 aimP = lastDesktopPoint ?? (moba.ColossusChanneling
                        ? new P2(moba.ColossusTargetX, moba.ColossusTargetZ)
                        : new P2(0.0, -12.0));
                    bool coversBoss = moba.ColossusChanneling
                        && ((aimP.x - moba.ColossusTargetX) * (aimP.x - moba.ColossusTargetX) + (aimP.z - moba.ColossusTargetZ) * (aimP.z - moba.ColossusTargetZ))
                        <= (12.5 + moba.ColossusRadius + 4.0) * (12.5 + moba.ColossusRadius + 4.0);
                    field.deckAim = new FieldUI.DeckAimPreview
                    {
                        active = true, isUlt = true, isSquad = false,
                        x = aimP.x, z = aimP.z, hasAnchor = false,
                        isHostileTarget = false, isGoldTarget = coversBoss, targetRadius = 12.5,
                    };
                }
                else if ((Now == Phase.Deploy || Now == Phase.Fight) && deck && deck.DraggingAction && deck.DragHasDrop && Battle?.Moba != null)
                {
                    var moba = Battle.Moba;
                    var drop = deck.DragDropSim;
                    string dk = deck.DragKind ?? "";
                    bool isUlt = dk == "ult";
                    bool isSquad = dk.StartsWith("squad:");
                    bool hasAnc = false; double ax = 0, az = 0;
                    bool isHostileTarget = false, isGoldTarget = false;
                    double targetRadius = 4.2;

                    if (isSquad && Command != null)
                    {
                        string sqGrp = dk.Substring(6);
                        foreach (var fl in Command.Flags())
                        {
                            if (fl.team == BattleCommand.Me && fl.group == sqGrp)
                            { hasAnc = true; ax = fl.x; az = fl.z; break; }
                        }
                        var mt = Command.MobaTargetAt(drop);
                        if (mt.HasValue)
                        {
                            targetRadius = mt.Value.radius;
                            isHostileTarget = mt.Value.kind == MobaOrderKind.AttackStruct;
                            isGoldTarget = mt.Value.kind == MobaOrderKind.CaptureAltar || mt.Value.kind == MobaOrderKind.TakeRune;
                        }
                    }
                    else if (!isUlt)
                    {
                        int lane = drop.x >= 0 ? -1 : 1;
                        MobaStructure? anc = null, cry = null;
                        foreach (var st in moba.Structures)
                        {
                            if (st.Destroyed || st.Team != 0) continue;
                            if (st.IsCrystal) { cry = st; continue; }
                            if (st.Lane == lane && (anc == null || st.Tier < anc.Tier)) anc = st;
                        }
                        if (anc != null) { hasAnc = true; ax = anc.Cx; az = anc.Cz + 5.0; }
                        else if (cry != null) { hasAnc = true; ax = cry.Cx + (lane < 0 ? 5.0 : -5.0); az = cry.Cz - 6.0; }
                    }
                    field.deckAim = new FieldUI.DeckAimPreview
                    {
                        active = true, isUlt = isUlt, isSquad = isSquad,
                        x = drop.x, z = drop.z, hasAnchor = hasAnc, ax = ax, az = az,
                        isHostileTarget = isHostileTarget, isGoldTarget = isGoldTarget, targetRadius = targetRadius,
                    };
                }
                else
                {
                    field.deckAim = default;
                }
                long tField = System.Diagnostics.Stopwatch.GetTimestamp();
                field.immersive = tray && tray.Immersive;
                field.roomTable = tray && tray.RoomTable;
                field.Tick(Now == Phase.Over || Command.Observing ? null : Command, Now == Phase.Deploy, standard, Battle);
                AccProf(ref ProfFieldMs, tField);
            }
            if (Battle.Winner.HasValue && Now == Phase.Fight)   // 11-10：没有练习局了，第一局就分胜负
            {
                Now = Phase.Over;
                if (skirmish) skirmish.Show(false);   // 结算态收起左右兵匣，让结算羊皮纸清爽独占视觉焦点
                if (Lan && LanSession.Fighting) Lan.EndFight();   // 局域网：停锁步，连接留着可以再来一局
                if (view && view.mobaView)
                {
                    view.mobaView.HideLandmarksOverlay = true;
                    view.mobaView.ClearLandmarks();
                }
                var res = Result();
                if (!CampaignMode && tutorial && (res.won || Tutorial.Seen)) tutorial.Finish();   // 只有赢下首战或四项操作全部学会才永久结束引导，首战失利仍保留软提示
                if (result)
                {
                    var r = res;
                    Campaign.CampaignRules.Outcome? report = null;
                    if (tutorial) tutorial.Stop();
                    result.board = board;
                    if (CampaignMode && campaign && campaign.Pending)
                    {
                        // 战役：星级、人数按战役规则（出战人数、活下来的人）
                        var o = campaign.BattleOver(Battle);
                        report = o;
                        r.stars = o.stars; r.survivors = o.alive; r.total = o.sent;
                    }
                    if (Battle.Moba != null)
                    {
                        var moba = Battle.Moba;
                        int keptTowers = moba.AliveTowers(0);
                        int brokenTowers = moba.DestroyedTowers(1);
                        int coinsEarned = RtsProfileStore.Current.GrantMatchReward(r.won, brokenTowers, moba.TeamStats[0].ColossusInterrupts);
                        RtsProfileStore.Save();
                        result.Show(r.won, r.stars, keptTowers, Mathf.Max(1, moba.TotalTowers(0)), brokenTowers, Mathf.Max(1, moba.TotalTowers(1)), false);
                        result.SetMobaReport(moba, r.won, fightTime, coinsEarned);
                    }
                    else
                    {
                        result.Show(r.won, r.stars, r.survivors, r.total, r.routed, foeStart, CampaignMode && r.won);   // 战役打赢：“收兵归营”换成“继续进军”
                        if (report.HasValue) result.SetCampaignReport(report.Value, campaign.Run);
                    }
                    if (sound) sound.Cue(r.won ? "boom" : "tom");
                }
            }
        }

        // ------------------------------------------------------------ 头显：眼睛选，手指捏

        /// <summary>看战旗的容差（弧度）：有眼动 0.05（约 3°），只有头部朝向时放宽到 0.14（原型设计第八节）。</summary>
        const float GazeTolEye = 0.12f, GazeTolHead = 0.18f;   // 11-08 用户：眼睛大致看着这支部队就行 → 约 7°（打分取最准的，挨着的两支不会串）
        /// <summary>划线拖动的增益上限：坐着也能把线拖到沙盘远端，不用伸长胳膊。</summary>
        const float MaxDragGain = 4f;
        bool xrPinch;
        Vector3? dragStart; Vector3 handStart; float dragGain;

        // ── 实物令牌（放宽抓取半径，优化坐姿下对 1.4× 扩容沙盘远端旗牌的延伸手感）
        const float ReachGrab = 0.085f, ReachComfort = 0.40f, ReachGain = 3.4f;
        bool setupDone, placedCue;
        /// <summary>沙盘摆出来了、还在“调整位置”（还没点“放好了”）。</summary>
        public bool SetupPending => Now == Phase.Place && tray && tray.Placed && !setupDone && mr && mr.Active;
        bool directGrab;
        PinchTarget? reachPrev;
        float reachSince;
        // 防误触（大幅降低悬停门槛，避免“伸手碰到旗牌立刻捏反而被吞掉”）
        const float StdHold = 0.7f, ReachDwell = 0.03f;
        readonly List<Ray> ptrRays = new();
        float stdStart = -1f; bool stdConsumed, stdRawWas; int dragHand = -1;
        LineRenderer tether;
        FingerCue fingerCue;
        float handsSeenT;
        /// <summary>两只手都看不到多久了（秒），提示“把手抬到眼前”。</summary>
        public float HandsLostFor { get; private set; }
        /// <summary>这一帧哪只手够着了可以拿的令牌（0 左 1 右 −1 没有）：手指提示圈变亮。</summary>
        public int ReachHand { get; private set; } = -1;

        /// <summary>
        /// 虚拟指尖：手离头水平超过 ReachComfort 后，多出来的部分 × ReachGain 往前推（11-09 实测：坐着时弓手令牌离眼 0.55 m、骑兵 0.70 m，
        /// 伸直胳膊也只够得着最近的一支）。手在近处时虚拟指尖就是真指尖。extended = 推出去了多远（米）。
        /// </summary>
        public Vector3 VirtualTip(Vector3 p, out float extended)
        {
            extended = 0f;
            if (!mr || (tray && (tray.Immersive || tray.RoomTable))) return p;   // 4m 巨台与沉浸模式不延伸：手边只有指挥台，远处的部队用“指”的
            var flat = p - mr.Head; flat.y = 0; float rr = flat.magnitude;
            if (rr <= ReachComfort || rr < 1e-3f) return p;
            extended = (rr - ReachComfort) * (ReachGain - 1f);
            return p + flat / rr * extended;
        }

        /// <summary>虚拟指尖到目标点的距离，按真手的尺度算（推出去时沿深度方向的差除以增益，免得远处的令牌要捏得极准）。</summary>
        float ReachDist(Vector3 vp, Vector3 target, float extended)
        {
            var d = target - vp;
            if (extended > 0f && mr)
            {
                var dir = vp - mr.Head; dir.y = 0; dir.Normalize();
                float radial = Vector3.Dot(d, dir); d += dir * (radial / ReachGain - radial);
            }
            return d.magnitude;
        }

        /// <summary>手（捏合点）伸到了哪支我军的令牌上 / 部队正上方 / 帅旗旁（布阵时）；dist 越小越准。</summary>
        PinchTarget? ReachTarget(in HandState h, out float dist)
        {
            dist = 9f;
            if (!h.tracked || Command == null || Battle == null) return null;
            var p = VirtualTip(h.pinchPoint, out float ext); PinchTarget? best = null;
            float k = board.lossyScale.x / BoardMap.BoardScale;
            foreach (var f in Command.Flags())
            {
                if (f.team != BattleCommand.Me) continue;
                float d = 9f;
                if (signs && signs.OwnTile(f.group, out var tp, out var th)) d = Mathf.Max(0f, ReachDist(p, tp, ext) - th * 0.3f);
                // 手在这支部队脚下光环的正上方、离地 15 cm 以内：也算拿它
                var c = SimToWorld(f.x, Battle.Terrain!.Height(f.x, f.z), f.z);
                var (_, _, rr) = Command.Ring(f.group, f.team);
                var flat = p - c; float up = flat.y; flat.y = 0;
                float rW = (float)rr * BoardMap.Yard * board.lossyScale.x;
                if (up > -0.01f && up < 0.15f * k && flat.magnitude < rW) d = Mathf.Min(d, flat.magnitude / Mathf.Max(1e-3f, rW) * ReachGrab * 0.9f);
                if (d < ReachGrab * k && d < dist) { dist = d; best = new PinchTarget(TargetKind.Own, ToGrp(f.group)); }
            }
            bool canStandard = standard && (Now == Phase.Deploy || (Now == Phase.Fight && Battle?.Moba != null && Battle.Moba.Merit[0] >= MobaState.UltimateCost));
            if (canStandard)
                foreach (var rd in standard.GetComponentsInChildren<Renderer>())
                {
                    var b = rd.bounds; b.Expand(0.06f);
                    if (b.Contains(p) && 0.02f < dist) { dist = 0.02f; best = new PinchTarget(TargetKind.Standard); }
                }
            return best;
        }

        /// <summary>拿着令牌时的落点：手的正下方；手伸出 ReachComfort（离头水平距离）以外，多出来的部分 × ReachGain 往前推。</summary>
        Vector3? DirectDrop(Vector3 hp)
        {
            var q = VirtualTip(hp, out _);
            var down = new Ray(new Vector3(q.x, hp.y + 0.8f, q.z), Vector3.down);
            return view.terrainCollider && view.terrainCollider.Raycast(down, out var hit, 3f) ? hit.point : null;
        }

        /// <summary>拿着令牌时，手指到令牌之间一根细金线（落点被延伸到远处时，玩家知道“令牌还在我手上”）。</summary>
        void Tether(bool on, Vector3 a, Vector3 b)
        {
            if (!tether && on && gestureFlash)
            {
                tether = new GameObject("TokenTether").AddComponent<LineRenderer>(); tether.transform.SetParent(transform, false);
                tether.sharedMaterial = gestureFlash.quad.sharedMaterial; tether.useWorldSpace = true; tether.positionCount = 2;
                tether.widthMultiplier = 0.0018f; tether.numCapVertices = 2; tether.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var mp = new MaterialPropertyBlock(); mp.SetTexture("_BaseMap", Texture2D.whiteTexture); mp.SetColor("_BaseColor", new Color(1f, 0.82f, 0.45f, 0.8f)); tether.SetPropertyBlock(mp);
            }
            if (!tether) return;
            on &= (a - b).sqrMagnitude > 0.04f * 0.04f;
            if (tether.enabled != on) tether.enabled = on;
            if (on) { tether.SetPosition(0, a); tether.SetPosition(1, b); }
        }
        int pinchHand = -1;

        /// <summary>
        /// 头显输入：视线（眼动射线，没有就用头部朝向）选战旗，单手捏合下令。
        /// 划线 = 捏合那一刻视线在沙盘上的落点为起点，之后线跟着手走（看哪捏哪、手动拖；增益 = 落点距离 / 手的距离，手在落点上时就是直接拖）。
        /// 双手都捏在托盘上是抓托盘（TrayRig），这一笔作废。
        /// </summary>
        void HeadsetInput()
        {
            var gaze = mr.Gaze;
            mr.Pointers(ptrRays);
            Ray activeRay = ptrRays.Count > 0 ? ptrRays[0] : gaze;
            var l = mr.Left; var r = mr.Right;
            int activeAimHand = mr.ControllerMode ? (mr.LastPointerHand >= 0 ? mr.LastPointerHand : (r.tracked ? 1 : 0)) : -1;
            ViewClear.Board = board;
            if (l.tracked || r.tracked || handsSeenT == 0f) handsSeenT = Time.time;
            HandsLostFor = Time.time - handsSeenT;
            bool grabbing = tray && tray.Grabbing;
            // 捏的那只手：11-06 真机诊断——系统从不报捏合（sys=False），全靠指尖距离；玩家闲着的那只手指头常自然蜷着（拇指食指 0.5–2 cm），
            // 被判成一直在捏。原来“先捏上的那只说了算、松开前不换”，于是另一只手怎么捏都没反应 → 改成“刚捏下去的那只说了算”。
            // 换手时这一帧强制当作松开：原来那只手一直“捏着”，不松一下战场收不到新的一次捏
            bool switched = false;
            if (mr.PinchDownR && pinchHand != 1) { switched = pinchHand >= 0; pinchHand = 1; }
            else if (mr.PinchDownL && pinchHand != 0) { switched = pinchHand >= 0; pinchHand = 0; }
            if (pinchHand == 0 && !l.pinch || pinchHand == 1 && !r.pinch) pinchHand = -1;
            var hand = pinchHand == 1 ? r : l;
            // 捏的起点在木框附近 = 想抓托盘（等另一只手），这一捏不交给战场，免得顺手选中 / 划线（11-04 用户：操作时不要误触）
            bool raw = pinchHand >= 0;
            // 11-06：拖沙盘只认把手。把手挪到正前方后正好是手自然捏的位置 → 只有“捏在把手上、而且眼睛没看着任何部队 / 帅旗”才算想抓沙盘，
            // 看着部队捏照常交给战场（真抓沙盘时第二只手一捏上，Grabbing 会把这一笔作废）
            // 说明面板（操作 / 兵法 / 收起）：既可以直接伸手戳，也可以坐着用手指隔空指向后捏一下切换/收起
            bool onLegend = false;
            if (signs && !Paused && (Now == Phase.Deploy || Now == Phase.Fight))
            {
                foreach (var pr in ptrRays)
                    if (signs.LegendInput(pr, mr.PinchDown)) { onLegend = true; break; }
            }
            // 11-07 真机日志：把手挪到眼前木框正中后，正是手自然搁着、捏合的地方——单手一捏就被当成“想抓沙盘”吞掉。
            // 现在只有两只手都靠在各自的把手上才算要拖沙盘（TrayRig 也只认双手），单手捏到把手附近照常交给战场
            if (deck && (Now == Phase.Place || Now == Phase.Deploy || Now == Phase.Fight)) deck.EvaluateRemoteFocus();
            bool onHandles = tray && tray.Placed && tray.HandleHot(0) && tray.HandleHot(1);
            bool onOrders = (skirmish && skirmish.Captures) || (deployGrid && deployGrid.Captures) || (orders && orders.Captures) || (deck && (deck.Captures || deck.HasRemoteFocus || deck.Dragging || deck.PinchConsumedThisFrame)) || RimPieces.Captures;   // 手靠着 / 拿着令牌、悬在或注视控制台按钮上：这一捏不交给战场
            if (raw && (!rawPinchWas || switched)) { rimPinch = onLegend || onHandles || onOrders; rimWhy = onLegend ? "legend" : onHandles ? "handles" : onOrders ? "orders" : "-"; }
            if (!raw) rimPinch = false;
            rawPinchWas = raw;
            bool pinching = raw && !switched && !rimPinch && !grabbing && (!tray || tray.Placed);
            // 缩短防抖粘滞延迟，保证手势操作跟手爽脆
            if (!pinching)
            {
                if (pinchGate && Command != null) lockUntil = Time.time + (Command.Pinch.Drawing ? 0.10f : 0.06f);
                pinchGate = false; pinchSince = -1f;
            }
            else if (!pinchGate)
            {
                if (pinchSince < 0f) pinchSince = Time.time;
                if (pinchSince >= lockUntil && Time.time - pinchSince >= 0.015f) pinchGate = true;
            }
            pinching = pinchGate;

            // 确保 FingerCue 已建好（覆盖封面 / 摆盘 / 战役地图 / 战局全流程）
            if (!fingerCue && gestureFlash)
            {
                fingerCue = new GameObject("FingerCue").AddComponent<FingerCue>(); fingerCue.transform.SetParent(transform, false);
                fingerCue.mr = mr; fingerCue.mat = gestureFlash.quad.sharedMaterial;
            }
            if (Now == Phase.Camp)
            {
                ReachHand = -1; Tether(false, default, default);
                Vector3? campAim = null; bool campHot = false;
                int ch = mr.ControllerMode ? activeAimHand : (r.tracked ? 1 : l.tracked ? 0 : -1);
                if (campaign)
                {
                    if (campaign.Cards && campaign.Cards.Showing && campaign.Cards.PointerHitWorld.HasValue)
                    { campAim = campaign.Cards.PointerHitWorld; campHot = true; }
                    else if (campaign.Map && campaign.Map.PointerHitWorld.HasValue)
                    { campAim = campaign.Map.PointerHitWorld; campHot = campaign.Map.PointerHot; ch = campaign.Map.PointerHand; }
                }
                if (fingerCue) fingerCue.Tick(!Paused && !grabbing, campHot ? ch : -1, this, campAim, ch, campHot);
                return;
            }
            // 封面、摆沙盘或未进局前同样保留常驻柔和光标与手柄指向线，清晰显示落点与捏合状态
            if (Now == Phase.Cover || Now == Phase.Place || Command == null)
            {
                ReachHand = -1; Tether(false, default, default);
                Vector3? aimPt = null;
                int aimH = activeAimHand;
                bool aimLocked = false;
                if (Now == Phase.Cover && library && library.IsOpen)
                {
                    aimPt = library.CurrentAimWorld;
                    aimH = library.CurrentAimHand >= 0 ? library.CurrentAimHand : activeAimHand;
                    aimLocked = library.CurrentAimLocked;
                }
                else if (Now == Phase.Cover && menu)
                {
                    aimPt = menu.CurrentAimWorld;
                    aimH = menu.CurrentAimHand >= 0 ? menu.CurrentAimHand : activeAimHand;
                    aimLocked = menu.CurrentAimLocked;
                }
                else if (Now == Phase.Place)
                {
                    if (deck && deck.ActiveRayHitWorld.HasValue) { aimPt = deck.ActiveRayHitWorld; aimH = mr.ControllerMode ? activeAimHand : deck.ActiveRayHand; aimLocked = true; }
                    else if (tray && tray.ActiveHandleRayPoint.HasValue) { aimPt = tray.ActiveHandleRayPoint; aimH = tray.ActiveHandleRayHand; aimLocked = true; }
                    else if (deck && deck.DeckPlaneAimWorld.HasValue) { aimPt = deck.DeckPlaneAimWorld; aimLocked = false; }
                    else if (view.terrainCollider && view.terrainCollider.Raycast(activeRay, out var ph, 30f)) { aimPt = ph.point; aimLocked = false; }
                }
                bool showCue = !Paused && !grabbing;
                if (fingerCue) fingerCue.Tick(showCue, aimLocked ? aimH : -1, this, aimPt, aimH, aimLocked);
                return;
            }
            if (grabbing) Command.Pinch.Cancel();
            Command.AllowClickSelect = true;
            Command.SingleClickSelect = true;
            bool isRealXR = !(MRInput.Sim && !UnityEngine.XR.XRSettings.isDeviceActive);
            Command.Pinch.DragStartYards = isRealXR ? 8.5 : PinchCommand.ClickYards;
            Command.Pinch.ClickHoldMax = isRealXR ? 0.22 : 0.0;

            // 先看裸手是否伸到了哪块令牌上（近手直抓最高优先级；手柄模式直接走激光指向）
            PinchTarget? reach = null; int rh = -1; float rdist = 9f;
            if (!mr.ControllerMode && !Paused && !grabbing && (Now == Phase.Deploy || Now == Phase.Fight))
                for (int i = 0; i < 2; i++)
                {
                    if (pinchHand >= 0 && pinchHand != i) continue;
                    var t0 = ReachTarget(i == 0 ? l : r, out float d0);
                    if (t0.HasValue && d0 < rdist) { rdist = d0; reach = t0; rh = i; }
                }
            // 远距注视 / 手柄激光拾取（我军 / 敌军 / 帅旗）
            bool pointed = false; Vector3? pointAimPos = null;
            if (!reach.HasValue && !Paused && !grabbing && (Now == Phase.Deploy || Now == Phase.Fight) && !onOrders && !onLegend)
            {
                float aimTol = mr.ControllerMode ? 0.085f : (mr.EyeTracked ? GazeTolEye : GazeTolHead);
                var aimT = AimTarget(activeRay, aimTol);
                if (aimT.HasValue)
                {
                    reach = aimT;
                    rh = mr.ControllerMode ? activeAimHand : (pinchHand >= 0 ? pinchHand : (r.tracked ? 1 : l.tracked ? 0 : -1));
                    rdist = 0.03f;
                    pointed = true;
                    if (aimT.Value.kind == TargetKind.Standard && standard)
                        pointAimPos = standard.position;
                    else if (signs && signs.TryGetTile(aimT.Value.kind == TargetKind.Own ? BattleCommand.Me : BattleCommand.Foe, FromGrpName(aimT.Value.group), out var tt, out _))
                        pointAimPos = tt.position;
                }
            }
            ReachHand = rh;
            // 手刚碰到 / 瞄准到一块新令牌：轻响一声并带轻微手柄震动（= 可以点选/抓了）
            if (reach.HasValue && !raw && (!reachPrev.HasValue || reachPrev.Value.kind != reach.Value.kind || reachPrev.Value.group != reach.Value.group))
            {
                if (sound) sound.Cue("hover");
                if (mr.ControllerMode) mr.Haptic(activeAimHand, 0.12f, 0.02f);
            }
            if (!raw && !SameTarget(reach, reachPrev)) reachSince = Time.time;
            reachPrev = raw ? reachPrev : reach;
            if (orders && orders.HoverHand >= 0) rh = orders.HoverHand;   // 靠着令牌时手指圈也变金
            Vector3? groundAim = null;
            if (!(deck && deck.ActiveRayHitWorld.HasValue) && !pointAimPos.HasValue
                && !onOrders && !onLegend && !Paused && !grabbing)
            {
                if (deck && deck.DeckPlaneAimWorld.HasValue)
                    groundAim = deck.DeckPlaneAimWorld;
                else if (view.terrainCollider && view.terrainCollider.Raycast(activeRay, out var gh, (tray && (tray.Immersive || tray.RoomTable)) ? 180f : 30f))
                    groundAim = gh.point;
            }
            bool cueLocked = (deck && deck.ActiveRayHitWorld.HasValue) || (pointed && !pinching && pointAimPos.HasValue) || (reach.HasValue && !pointed);
            Vector3? cueAim = deck && deck.ActiveRayHitWorld.HasValue ? deck.ActiveRayHitWorld
                            : (pointed && !pinching ? pointAimPos : (!pinching ? groundAim : null));
            int cueHand = mr.ControllerMode ? activeAimHand
                        : (deck && deck.ActiveRayHitWorld.HasValue ? deck.ActiveRayHand : (pointed || groundAim.HasValue ? rh : -1));
            int cueReachHand = deck && deck.ActiveRayHitWorld.HasValue ? deck.ActiveRayHand : rh;
            if (fingerCue) fingerCue.Tick((Now == Phase.Deploy || Now == Phase.Fight) && !Paused && !grabbing, cueReachHand, this, cueAim, cueHand, cueLocked);

            // 视线落在什么上：短暂移开（眨眼、眼跳）0.3 秒内仍算看着刚才那个，捏的时候不会扑空
            // 11-08 用户：别靠眼睛盯——眼睛大致看着那片，手捏住旗牌就能拖。像隔空捏东西：从眼睛连向捏合手指的这条线碰到哪块旗牌，就是哪支部队。
            // 只在手大致处在视线方向上（和视线夹角 < 25°）时才用这条线：手搁在桌上、不在视野里时仍按眼睛看的方向
            var aimHand = pinchHand == 1 ? r : pinchHand == 0 ? l : (r.tracked ? r : l);
            Ray? handRay = null;
            if (aimHand.tracked)
            {
                var hd = (aimHand.pinchPoint - mr.Head).normalized;
                if (Vector3.Angle(hd, gaze.direction) < 25f) handRay = new Ray(mr.Head, hd);
            }
            // 11-09 用户：只留“拖”，去掉以前的“看着捏一下 = 选中 / 进攻、选中后拖线”——眼睛一扫、手指一蜷就误触。
            // 战场上的目标只认手：伸手够着的我军令牌（拖走）或帅旗（按住开战）；眼睛、手的系统射线都不再选目标
            var now = reach;
            if (now.HasValue) { hoverT = now; hoverSeen = Time.time; }
            else if (Time.time - hoverSeen > HoverGrace) hoverT = null;
            if (raw && (!diagPinchWas || switched))
                Debug.Log($"[WT-IN] game-pinch phase={Now} hand={pinchHand} rim={rimPinch}/{rimWhy} grab={grabbing} target={(hoverT.HasValue ? hoverT.Value.kind + "/" + hoverT.Value.group : "none")} eye={mr.EyeTracked} sel={Command.Selected.Count}");
            // 11-07：捏到了但眼睛没看着任何部队 / 帅旗、也没选中部队（这一捏什么都不会发生）→ 轻响一声，玩家知道“手势收到了，要看着目标”
            if (raw && (!diagPinchWas || switched) && !rimPinch && !grabbing && !hoverT.HasValue && Command.Selected.Count == 0 && sound) sound.Cue("hover");
            diagPinchWas = raw;

            // 防误触 ①：帅旗就在手边，手搁着一捏就开战/放大招了 → 布阵开战或满 100 功天剑都需要捏住帅旗读条才触发，中途松手作废
            bool ultStdReady = Now == Phase.Fight && Battle?.Moba != null && Battle.Moba.Merit[0] >= MobaState.UltimateCost;
            bool stdTarget = (Now == Phase.Deploy || ultStdReady) && hoverT is { kind: TargetKind.Standard } && (ultStdReady || !tutorial || tutorial.AllowFight);
            if (raw && (!stdRawWas || switched))
            {
                stdStart = stdTarget && !rimPinch && !grabbing ? Time.time : -1f;
                // 教学还没到开战这一步：捏帅旗整笔不响应（不开战、也不交给战场）
                stdConsumed = Now == Phase.Deploy && hoverT is { kind: TargetKind.Standard } && tutorial && !tutorial.AllowFight;
            }
            if (!raw) { stdStart = -1f; stdConsumed = false; }
            stdRawWas = raw;
            if (stdStart >= 0f && !stdTarget && Time.time - hoverSeen > HoverGrace) stdStart = -1f;   // 手 / 眼离开帅旗：作废
            if (stdStart >= 0f)
            {
                float holdNeed = ultStdReady ? 0.45f : StdHold;
                float k = (Time.time - stdStart) / holdNeed;
                if (k >= 1f)
                {
                    stdStart = -1f; stdConsumed = true;
                    if (ultStdReady && Command != null) { Command.CastUltimate(); Debug.Log("[WT-IN] standard-hold ult"); }
                    else { StartFight(); Debug.Log("[WT-IN] standard-hold fight"); }
                }
                if (field) field.standardHold = Mathf.Clamp01(k);
            }
            else if (field) field.standardHold = 0f;
            if (stdStart >= 0f || stdConsumed) pinching = false;   // 这一捏不交给战场

            // 防误触 ②：拖着令牌时手丢了追踪（转头、手出视野）——作废这一笔，不把部队扔到半路
            if (pinching) dragHand = pinchHand;
            else if (xrPinch && dragHand >= 0 && !(dragHand == 0 ? l : r).tracked) { Command.Pinch.Cancel(); Debug.Log("[WT-IN] drag-cancel lost"); }
            if (!pinching && !xrPinch) dragHand = -1;

            P2? point = null;
            if (pinching && !xrPinch)
            {
                // 手碰到令牌即可直接拿（不再因停顿不足 0.25s 吞掉捏合）；远距起手记录注视/手柄落点为拖拽起点
                directGrab = reach.HasValue && rh == pinchHand && !pointed && Time.time - reachSince >= ReachDwell;
                if (reach.HasValue && !pointed && !directGrab && Time.time - reachSince < ReachDwell) directGrab = true;
                Ray startRay = mr.ControllerMode
                    ? (mr.StableBestRay(pinchHand, out var sCtrl, 0.045f) ? sCtrl : activeRay)
                    : mr.StableGaze(0.05f);
                dragStart = view.terrainCollider && view.terrainCollider.Raycast(startRay, out var hit, (tray && (tray.Immersive || tray.RoomTable)) ? 180f : 60f) ? hit.point : null;
                if (!dragStart.HasValue && !mr.EyeTracked && mr.BestRay(pinchHand, out var bStart))
                    dragStart = view.terrainCollider && view.terrainCollider.Raycast(bStart, out var hitB, (tray && (tray.Immersive || tray.RoomTable)) ? 180f : 60f) ? hitB.point : null;
                handStart = hand.pinchPoint;
                if (directGrab) dragStart = DirectDrop(hand.pinchPoint) ?? dragStart;
                // 若射线略过边缘没打中地形，用目标部队自身脚下作为拖动起点，保证不会因起点为空拖不动
                if (!dragStart.HasValue && hoverT is { kind: TargetKind.Own } ht)
                {
                    var (rx, rz, _) = Command.Ring(FromGrpName(ht.group), BattleCommand.Me);
                    dragStart = SimToWorld(rx, Battle.Terrain!.Height(rx, rz), rz);
                }
                dragGain = dragStart.HasValue ? Mathf.Clamp(Vector3.Distance(dragStart.Value, mr.Head) / Mathf.Max(0.05f, Vector3.Distance(handStart, mr.Head)), 1f, MaxDragGain) : 1f;
            }
            if (pinching && dragStart.HasValue)
            {
                // 手的位置：平滑 60 ms 去手抖，并滞后 75 ms——松手那一下手指张开会让捏点和射线抖动，取松手前稳定位置
                handHist.Enqueue((Time.time, hand.pinchPoint));
                while (handHist.Count > 1 && Time.time - handHist.Peek().t > ReleaseLag) handHist.Dequeue();
                var lagged = handHist.Peek().p;
                handSmooth = xrPinch ? Vector3.Lerp(handSmooth, lagged, 1f - Mathf.Exp(-Time.deltaTime / 0.06f)) : lagged;
                // 拖部队时旗牌浮在落点上方约 10 码：把射线整体往下平移这么高再求交点，旗牌正好压在手指下
                float lift = Command.Pinch.Holding.HasValue ? board.lossyScale.y * BoardMap.Yard * 10f : 0f;
                Vector3? w;
                if (directGrab)
                {
                    w = DirectDrop(handSmooth);   // 伸手拿的：落在手的正下方（远处按延伸）；落到沙盘外就停在上一个落点
                }
                else if (mr.ControllerMode)
                {
                    var baseRay = mr.StableBestRay(pinchHand, out var sbRay, 0.045f) ? sbRay : activeRay;
                    var hr = new Ray(baseRay.origin - Vector3.up * lift, baseRay.direction);
                    w = view.terrainCollider && view.terrainCollider.Raycast(hr, out var hh, (tray && (tray.Immersive || tray.RoomTable)) ? 180f : 60f)
                        ? hh.point
                        : dragStart.Value + (handSmooth - handStart) * dragGain;
                }
                else
                {
                    // 裸手远距拖拽改由「手腕相对位移」驱动，眼睛自由观战，彻底消灭眼跳导致短捏变拖与部队乱飞
                    Vector3 dHand = handSmooth - handStart;
                    if (dHand.magnitude < 0.032f)
                    {
                        w = dragStart.Value;
                    }
                    else
                    {
                        Vector3 horizDelta = new Vector3(dHand.x, 0f, dHand.z);
                        float hMag = horizDelta.magnitude;
                        if (hMag > 1e-4f)
                        {
                            float effH = Mathf.Max(0f, hMag - 0.022f);
                            horizDelta = horizDelta / hMag * effH;
                        }
                        float deltaGain = (tray && tray.Immersive) ? Mathf.Clamp(dragGain * 1.4f, 4f, 18f)
                                        : (tray && tray.RoomTable) ? Mathf.Clamp(dragGain * 1.35f, 3.0f, 7.5f)
                                        : Mathf.Clamp(dragGain * 1.6f, 2.4f, 4.2f);
                        Vector3 wantW = dragStart.Value + horizDelta * deltaGain;
                        var lpClamp = board.InverseTransformPoint(wantW) / BoardMap.Yard;
                        double cx = System.Math.Clamp(-lpClamp.x, -BoardMap.HalfX + 1.5, BoardMap.HalfX - 1.5);
                        double cz = System.Math.Clamp(lpClamp.z, -BoardMap.HalfZ + 1.5, BoardMap.HalfZ - 1.5);
                        double cy = Battle.Terrain!.Height(cx, cz);
                        w = SimToWorld(cx, cy, cz);
                    }
                }
                if (w.HasValue) { var lp = board.InverseTransformPoint(w.Value) / BoardMap.Yard; point = new P2(-lp.x, lp.z); }
            }
            if (!pinching) { dragStart = null; handHist.Clear(); directGrab = false; }
            xrPinch = pinching;
            Command.Update(Time.deltaTime, hoverT, pinching, point);
            // 拿着令牌（近手抓或隔空指着拖）：手指到令牌之间一根细金线，清晰确认正在拖拽哪支部队
            var held = Command.Pinch.Holding;
            if (pinching && held.HasValue)
            {
                var e = held.Value.end;
                Tether(true, hand.pinchPoint, SimToWorld(e.x, Battle.Terrain!.Height(e.x, e.z) + 9, e.z));
            }
            else Tether(false, default, default);

        }

        /// <summary>战役：作战地图上选了一场仗 → 开打（地图已经收起）。沙盘扬一下尘，像图纸翻成了战场。</summary>
        public void BeginCampaignBattle()
        {
            Begin();
            if (hitFx && board) hitFx.Dust(board.position + Vector3.up * 0.02f, board.lossyScale.x / BoardMap.BoardScale);
            if (sound) sound.Cue("boom");
        }

        /// <summary>离开这一仗（回作战地图）：清掉棋子、战场提示、两面帅旗。</summary>
        void LeaveBattle()
        {
            if (mythicSpectacle) mythicSpectacle.HideAll();
            view.Clear();
            if (sound) sound.StopBattle();
            if (field) field.Clear();
            if (tutorial) tutorial.Stop();
            Battle = null; Command = null;
            foreach (var s in fieldStandards) if (s) s.SetActive(false);
        }

        /// <summary>开战（指挥台的大按钮、捏住帅旗、编辑器空格键都走这里）。</summary>
        public void StartFight()
        {
            if (Now != Phase.Deploy || Command == null || switching) return;
            if (LookingForPeer)
            {
                Command.Say(Loc.Current == Loc.Lang.Zh ? "请先取消联机搜索再单机开战" : "Cancel LAN search to start a solo battle");
                return;
            }
            if (SkirmishMode && LanSession.Linked)
            {
                // 局域网：击鼓 = 就位 / 取消就位；两边都就位后由主机发令开战（OnLanStarted）
                if (Lan.Now == LanSession.State.Lobby)
                {
                    Lan.SetReady(!Lan.LocalReady);
                    if (sound) sound.Cue(Lan.LocalReady ? "stamp" : "select");
                    Debug.Log($"[WT-IN] lan-ready {Lan.LocalReady}");
                }
                return;
            }
            if (!CampaignMode && tutorial && !tutorial.AllowFight) return;
            if (armory) armory.Hide();
            Command.Exec("fight");
            if (sound) sound.Cue("horn");   // 11-17：开战一声号角
            Debug.Log("[WT-IN] start-fight");
        }

        // ── 戳兵互动（11-16 用户：像桌宠一样——开战前 / 打完后用手指戳某个兵种，那队兵要给反馈，不同兵种反应不同）
        readonly Dictionary<string, float> pokeT = new();
        const float PokeRadius = 2.4f, PokeAgain = 3.2f;   // 码；同一队多久能再戳一次

        /// <summary>
        /// 这个兵被戳了做什么。11-16 晚 用户：戳自己人给友好的反馈，戳对面给凶的反馈。
        /// 我军（友好）：骑兵扬蹄、骑手举起武器致意；队长 / 长杆兵 / 剑士 / 弓兵敬礼；步卒 / 重锤 / 弩手举臂欢呼。不朝玩家射击、不抡武器。
        /// 敌军（凶）：远程兵朝你的手指放一发；持盾的拍盾示威；其余抡一下武器；骑兵扬蹄同时挥砍。
        /// </summary>
        static FigureView.Reaction ReactionOf(Agent a)
        {
            string id = a.Troop.Id;
            var w = AgentOps.WeaponOf(a);
            bool ranged = w.Cls == WeaponClass.Bow || w.Cls == WeaponClass.Crossbow || w.Cls == WeaponClass.Thrown;
            if (a.Team == BattleCommand.Me)
            {
                if (AgentOps.Mounted(a)) return FigureView.Reaction.Rear;
                if (id.Contains("footman") || id.Contains("hammer") || id.Contains("crossbow")) return FigureView.Reaction.Cheer;
                return FigureView.Reaction.Salute;
            }
            if (ranged) return FigureView.Reaction.Fire;
            if (AgentOps.Mounted(a)) return FigureView.Reaction.Rear;
            if (AgentOps.HasShield(a) && id.Contains("warrior")) return FigureView.Reaction.Bash;
            return FigureView.Reaction.Flourish;
        }

        void PokeTroops()
        {
            if (Battle == null || Command == null || Paused || switching) return;
            if (Now != Phase.Deploy && Now != Phase.Over) return;   // 只在开战前和打完后（打仗时戳容易和下令混）
            if (tray && tray.Grabbing) return;
            if (mr && mr.Active)
            {
                if (orders && orders.Captures || deck && deck.Captures || deployGrid && deployGrid.Captures || Command.Pinch.Holding.HasValue) return;
                for (int i = 0; i < 2; i++)
                {
                    var h = i == 0 ? mr.Left : mr.Right;
                    if (h.tracked && !h.pinch && PokeAt(h.indexTip, mr.Head)) break;
                }
            }
            else if (!rightClickConsumed && Mouse.current != null && (FlyCam.On ? FlyCam.RightClick : Mouse.current.rightButton.wasPressedThisFrame) && previewCamera)
            {
                // 编辑器：右键点地面 = 手指戳在那里（自由视角下右键拖动是转视角，只有“点一下没拖”才算戳）
                var ray = FlyCam.View(previewCamera).ScreenPointToRay(MousePos);
                if (view.terrainCollider && view.terrainCollider.Raycast(ray, out var hit, 60f)) PokeAt(hit.point + Vector3.up * 0.005f, previewCamera.transform.position);
            }
        }

        /// <summary>手指尖在 tip：离它最近的那个兵所在的整队（同一方、同一编组）一起反应，从被戳的那个往外一圈圈传开。</summary>
        public bool PokeAt(Vector3 tip, Vector3 look)
        {
            var lp = board.InverseTransformPoint(tip) / BoardMap.Yard;
            double x = -lp.x, z = lp.z;
            if (System.Math.Abs(x) > BoardMap.HalfX + 3 || System.Math.Abs(z) > BoardMap.HalfZ + 3) return false;
            double ground = Battle.Terrain!.Height(x, z);
            if (lp.y < ground - 1.0 || lp.y > ground + 5.0) return false;   // 手指要伸到兵的高度（地面以上 5 码 ≈ 兵头顶上方一点）
            // 真人比例时兵和人一样大：手要真的伸到兵身上（0.6 米内），不然抬手就戳到一片
            double rad = System.Math.Min(PokeRadius, 0.6 / (BoardMap.Yard * board.lossyScale.x));
            Agent best = null; double bd = rad * rad;
            foreach (var a in Battle.Agents)
            {
                if (!a.Alive || a.Gone || a.Routed) continue;
                double d = (a.X - x) * (a.X - x) + (a.Z - z) * (a.Z - z);
                if (d < bd) { bd = d; best = a; }
            }
            if (best == null) return false;
            bool isMoba = Battle.Moba != null;
            string grp = Groups.GroupOf(best, isMoba), key = best.Team + grp;
            if (pokeT.TryGetValue(key, out float last) && Time.time - last < PokeAgain) return false;
            pokeT[key] = Time.time;
            int n = 0;
            foreach (var a in Battle.Agents)
            {
                if (a.Team != best.Team || !a.Alive || a.Gone || a.Routed || Groups.GroupOf(a, isMoba) != grp) continue;
                if (!view.Views.TryGetValue(a.Id, out var fv)) continue;
                float dist = Mathf.Sqrt((float)((a.X - best.X) * (a.X - best.X) + (a.Z - best.Z) * (a.Z - best.Z)));
                if (fv.React(ReactionOf(a), look, tip, Mathf.Min(0.7f, dist / 22f), view.FireAt)) n++;
            }
            if (n > 0 && sound) sound.Cue("select");
            Debug.Log($"[WT-IN] poke team={best.Team} group={grp} troop={best.Troop.Id} n={n}");
            return n > 0;
        }

        bool switching;
        /// <summary>
        /// 换兵种风格（指挥台上的风格小人）：两军先缩下去（0.18 秒），换成新风格的兵和布景，再长出来（0.3 秒，略微回弹）。
        /// 布阵 / 结算时换 = 用新风格重开一局；调整沙盘时换 = 只换布景。交战中不能换。
        /// </summary>
        System.Collections.IEnumerator SwitchEra(int k)
        {
            switching = true;
            for (float t = 0f; t < 0.18f; t += Time.deltaTime) { view.ArmiesScale(1f - t / 0.18f); yield return null; }
            Settings.Era = k; PlayerPrefs.Save();
            if (Now == Phase.Deploy || Now == Phase.Over)
            {
                if (result) result.Hide();
                view.Clear(); Begin();
                if (hitFx && board) hitFx.Dust(board.position + Vector3.up * 0.02f, board.lossyScale.x / BoardMap.BoardScale);
            }
            view.ArmiesScale(0f);
            for (float t = 0f; t < 0.3f; t += Time.deltaTime)
            {
                float u = t / 0.3f; view.ArmiesScale(1f + 0.12f * Mathf.Sin(u * Mathf.PI) - (1f - u) * (1f - u));
                yield return null;
            }
            view.ArmiesScale(1f);
            if (steamTank) steamTank.Tick(0f);
            switching = false;
            Debug.Log("[WT-IN] era " + k);
        }

        /// <summary>三档空间尺度循环：桌面微缩 → 房间级 4m MR 巨台 → 1:1 全沉浸 → 返回桌面。</summary>
        public void CycleScaleMode()
        {
            if (!tray) return;
            var next = tray.Mode switch
            {
                TrayRig.ScaleMode.Table => TrayRig.ScaleMode.RoomTable,
                TrayRig.ScaleMode.RoomTable => TrayRig.ScaleMode.Immersive,
                _ => TrayRig.ScaleMode.Table,
            };
            SetScaleMode(next);
        }

        /// <summary>兼容两态快捷入口：在当前与 1:1 全沉浸之间切换。</summary>
        public void ToggleImmersive() => SetScaleMode(tray && tray.Immersive ? TrayRig.ScaleMode.Table : TrayRig.ScaleMode.Immersive);

        public void SetScaleMode(TrayRig.ScaleMode target, bool instant = false)
        {
            if (!tray || tray.Mode == target) return;
            if (stage && stage.Switching) return;
            bool needFade = (tray.Immersive || target == TrayRig.ScaleMode.Immersive) && !instant && stage && stage.isActiveAndEnabled;
            bool Do()
            {
                if (tray.SetScaleMode(target, instant)) { if (sound) sound.Cue(target == TrayRig.ScaleMode.Table ? "place" : "boom"); }
                if (!tray.Immersive) { Follow.Stop(); view?.Bushes?.ExtraPoints.Clear(); }
                return tray.Immersive;
            }
            if (needFade)
            {
                stage!.Switch(Do);
            }
            else
            {
                bool immNow = Do();
                if (stage && stage.On != immNow) stage.Set(immNow);
            }
        }

        void SetImmersive(bool on, bool instant = false) => SetScaleMode(on ? TrayRig.ScaleMode.Immersive : TrayRig.ScaleMode.Table, instant);

        /// <summary>令牌落地：对全军下这道令（临时全选，用完还原），眼前弹“全军 · 冲锋”。12-15：只在手动指挥时生效。</summary>
        void OnOrderToken(OrderRack.Order o)
        {
            if (Command == null || Now != Phase.Fight || Command.Automatic) return;
            var before = Command.Selected.ToList();
            Command.SelectAll();
            Command.Exec(o == OrderRack.Order.Hold ? "hold" : o == OrderRack.Order.Retreat ? "retreat" : "charge");
            Command.Selected.Clear(); Command.Selected.AddRange(before);
            if (CampaignMode && campaign) campaign.CommandSkill(o);
            var g = o == OrderRack.Order.Hold ? Gesture.Hold : o == OrderRack.Order.Retreat ? Gesture.Retreat : Gesture.Charge;
            LastGesture = (g, Time.time);
            if (gestureFlash) gestureFlash.Show(g, true, "all");
            Debug.Log($"[WT-IN] order {o}");
        }

        /// <summary>12-15：暂停菜单「亲自指挥 / 自动作战」。设置记进 PlayerPrefs，当前这一仗立即切换（布阵、交战都行）。</summary>
        public void ToggleCombatMode()
        {
            if (LanSession.Linked)
            {
                Command?.Say(Loc.Current == Loc.Lang.Zh ? "联机对战只能亲自指挥" : "LAN battles are always commanded by hand");
                if (sound) sound.Cue("deny");
                return;
            }
            bool manual = Command != null ? Command.Automatic : !Settings.ManualCombat;   // 以当前这一仗的实际状态为准（教学关会强制手动）
            Settings.ManualCombat = manual;
            if (!manual && tutorial && tutorial.InLesson) tutorial.Stop();   // 教学关里切回自动：收起本节教学
            if (Command != null)
            {
                Command.SetAutomatic(!manual);
                if (!manual && Now == Phase.Deploy) DeployRemaining = AutoStartDelay;   // 切回自动：重新给满布阵倒计时
            }
            if (sound) sound.Cue("stamp");
            Debug.Log($"[WT-IN] combat-mode {(manual ? "manual" : "auto")}");
        }

        /// <summary>沙盘对战的兵力：还没摆过 = 两边各一队步兵 + 一队弓手；摆过 = 按 skirmishBlocks 汇总（只用来建预备队表，位置以 skirmishBlocks 为准）。</summary>
        ArmySpec[] SkirmishSpecs()
        {
            var specs = new[] { new ArmySpec(), new ArmySpec() };
            foreach (var bl in skirmishBlocks) { specs[bl.Team].TryGetValue(bl.Troop, out int n); specs[bl.Team][bl.Troop] = n + bl.Count; }
            return specs;
        }
        (ArmySpec Team0, ArmySpec Team1) SkirmishArmies()
        {
            if (skirmishBlocks.Count == 0)
                return (new ArmySpec(("kd_footman", 6), ("kd_archer", 6)), new ArmySpec(("cl_warrior", 6), ("cl_wolfarcher", 6)));
            var s = SkirmishSpecs(); return (s[0], s[1]);
        }

        /// <summary>
        /// 兵匣里的棋子落到沙盘上（SkirmishKit 调）：在落点加一队该兵种（骑兵 4 人、其余 6 人），队伍按落在哪个半场定；
        /// 然后整局重建（布阵阶段重建很快，已拖过的旗牌位置保留）。每边最多 SkirmishMaxBlocks 队。
        /// </summary>
        public bool AddSkirmishBlock(string troop, int team, double x, double z)
        {
            if (!SkirmishMode || Now != Phase.Deploy || !WeaponsData.Troops.TryGetValue(troop, out var def)) return false;
            if (skirmishBlocks.Count(b => b.Team == team) >= SkirmishMaxBlocks)
            {
                Command?.Say(Loc.Current == Loc.Lang.Zh ? $"每边最多 {SkirmishMaxBlocks} 队" : $"Up to {SkirmishMaxBlocks} squads per side");
                if (sound) sound.Cue("deny");
                return false;
            }
            // 不许压到对方出生区：各自半场里离中线至少 10 码
            double zz = team == 0 ? System.Math.Max(10.0, z) : System.Math.Min(-10.0, z);
            double xx = System.Math.Clamp(x, -BoardMap.HalfX + 8, BoardMap.HalfX - 8);
            zz = System.Math.Clamp(zz, -BoardMap.HalfZ + 8, BoardMap.HalfZ - 8);
            skirmishBlocks.Add(new BlockPlan
            {
                Id = Deploy.NewBlockId(), Team = team, Troop = troop, Count = def.Mount != null ? 4 : 6,
                X = xx, Z = zz, Yaw = team == 0 ? 0.0 : System.Math.PI,
            });
            Debug.Log($"[Skirmish] 加一队 {troop} 队伍 {team} @({xx:F0},{zz:F0})，共 {skirmishBlocks.Count} 队");
            Begin();
            if (sound) sound.Cue("stamp");
            return true;
        }

        /// <summary>12-15：暂停菜单「退出游戏」。战役每个节点都已存档，直接退出；编辑器里结束 Play。</summary>
        public void QuitGame()
        {
            Debug.Log("[WT-IN] quit");
            PlayerPrefs.Save();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>某点正下方落在沙盘地形上的位置（没落在沙盘上返回 null）。令牌扔出去时用。</summary>
        public Vector3? DropOnBoard(Vector3 p)
        {
            var down = new Ray(new Vector3(p.x, p.y + 0.8f, p.z), Vector3.down);
            return view.terrainCollider && view.terrainCollider.Raycast(down, out var hit, 3f) ? hit.point : null;
        }

        /// <summary>线段 a→b 是否穿过沙盘地形（令牌飞行时逐帧检测落地），hit = 交点。</summary>
        public bool SweepBoard(Vector3 a, Vector3 b, out Vector3 hit)
        {
            hit = b; var d = b - a; float len = d.magnitude;
            if (len < 1e-6f || !view.terrainCollider) return false;
            if (view.terrainCollider.Raycast(new Ray(a, d / len), out var h, len)) { hit = h.point; return true; }
            return false;
        }

        [Tooltip("右侧令架（11-10：代替指挥手势）")] public OrderRack orders;
        bool ordersHooked;
        bool rawPinchWas, rimPinch, diagPinchWas;
        bool pinchGate; float pinchSince = -1f, lockUntil;
        string rimWhy = "-";
        /// <summary>最近一次生效的指挥手势和时间（界面层在战旗上闪对应图标）。</summary>
        public (Gesture g, float t) LastGesture { get; private set; } = (Gesture.None, -10f);

        const float HoverGrace = 0.3f, ReleaseLag = 0.08f;
        readonly Queue<(float t, Vector3 p)> handHist = new();
        Vector3 handSmooth;
        PinchTarget? hoverT;
        float hoverSeen;

        /// <summary>
        /// 视线（或鼠标射线）指着的目标：我方帅旗 → 战旗（容差 tol 弧度）→ 部队本身（视线落在沙盘上、在这支部队脚下光环范围里）。
        /// 敌我都算：看着己方部队捏 = 选中，选中后看着敌军捏 = 冲向它。
        /// </summary>
        PinchTarget? AimTarget(Ray ray, float tol)
        {
            if (standard && LookingAt(standard, ray)) return new PinchTarget(TargetKind.Standard);
            // 11-07 真机日志：交战时 68 次捏合 67 次落在自己的步兵上——原来按“我军在前”逐个查，视线擦到我军旗牌就直接返回，
            // 而我军步兵正好挡在玩家和敌军之间，敌军永远轮不到。现在所有候选一起比分（越小越准），取最小的：
            //   旗牌命中：0–0.5（按离旗牌中心多远）；视线方向：角度 / tol；脚下光环：0.9 × 离圈心多远。
            // 已选中部队时敌军分数 × 0.55（选中之后多半是要打谁），免得又捏回自己那支把选中取消掉。
            bool sel = Command.Selected.Count > 0;
            PinchTarget? best = null; float score = 1f;
            Vector3? ground = view.terrainCollider && view.terrainCollider.Raycast(ray, out var hit, 60f) ? hit.point : null;
            bool preferStructClick = false;
            if (sel && Battle?.Moba != null && ground.HasValue)
            {
                var gp = board.InverseTransformPoint(ground.Value) / BoardMap.Yard;
                var mtClick = Command.MobaTargetAt(new P2(-gp.x, gp.z));
                if (mtClick.HasValue && mtClick.Value.kind == WarTable.Sim.MobaOrderKind.AttackStruct)
                {
                    double sd2 = (-gp.x - mtClick.Value.x) * (-gp.x - mtClick.Value.x) + (gp.z - mtClick.Value.z) * (gp.z - mtClick.Value.z);
                    if (sd2 <= (mtClick.Value.radius + 1.6) * (mtClick.Value.radius + 1.6)) preferStructClick = true;
                }
            }
            bool deploying = Command.Deploying;
            foreach (var f in Command.Flags())
            {
                var kind = f.team == BattleCommand.Me ? TargetKind.Own : TargetKind.Foe;
                if (preferStructClick && kind == TargetKind.Foe) continue;
                bool alreadySelected = sel && kind == TargetKind.Own && Command.Selected.Contains(f.group);
                float bias = deploying && kind == TargetKind.Foe ? 1.25f
                           : sel && kind == TargetKind.Foe ? 0.78f : 1f;
                float sc = 1f;
                if (signs && signs.TileScore(f.team, f.group, ray, out float ts)) sc = Mathf.Min(sc, ts * 0.5f);
                if (deploying && kind == TargetKind.Foe)
                {
                    // 布阵期仅正视敌军旗牌中心 (ts < 0.72f) 时才选中敌军，彻底消除遥指敌军抢走我军布阵与点选
                    if (sc > 0.36f) continue;
                }
                else if (!alreadySelected)
                {
                    var to = SimToWorld(f.x, Battle.Terrain!.Height(f.x, f.z) + 5, f.z) - ray.origin;
                    sc = Mathf.Min(sc, Vector3.Angle(ray.direction, to) * Mathf.Deg2Rad / tol);
                    if (ground.HasValue)
                    {
                        var (rx, rz, rr) = Command.Ring(f.group, f.team);
                        var lp = board.InverseTransformPoint(ground.Value) / BoardMap.Yard;
                        float d = (float)(System.Math.Sqrt((-lp.x - rx) * (-lp.x - rx) + (lp.z - rz) * (lp.z - rz)) / rr);
                        if (d < 1f) sc = Mathf.Min(sc, d * 0.9f);
                    }
                }
                else if (sc > 0.325f)
                {
                    // 已选中的我军在 1:1 / 近距下跳过脚下大圈与粗角度匹配，只认直接正视旗牌中心 (ts < 0.65f)
                    continue;
                }
                sc *= bias;
                if (sc < score) { score = sc; best = new PinchTarget(kind, ToGrp(f.group)); }
            }
            return best;
        }

        /// <summary>沉浸模式里“指着”的是哪支我军：射线打中它的旗牌，或者落在它脚下那一圈里；好几支都沾边时取最准的。</summary>
        PinchTarget? PointOwn(Ray ray)
        {
            PinchTarget? best = null; float score = 1f;
            Vector3? ground = view.terrainCollider && view.terrainCollider.Raycast(ray, out var hit, 60f) ? hit.point : null;
            foreach (var f in Command.Flags())
            {
                if (f.team != BattleCommand.Me) continue;
                float sc = 1f;
                if (signs && signs.TileScore(f.team, f.group, ray, out float ts)) sc = Mathf.Min(sc, ts * 0.5f);
                if (ground.HasValue)
                {
                    var (rx, rz, rr) = Command.Ring(f.group, f.team);
                    var lp = board.InverseTransformPoint(ground.Value) / BoardMap.Yard;
                    float d = (float)(System.Math.Sqrt((-lp.x - rx) * (-lp.x - rx) + (lp.z - rz) * (lp.z - rz)) / rr);
                    if (d < 1f) sc = Mathf.Min(sc, 0.5f + d * 0.4f);
                }
                if (sc < score) { score = sc; best = new PinchTarget(TargetKind.Own, ToGrp(f.group)); }
            }
            return best;
        }

        static bool SameTarget(PinchTarget? a, PinchTarget? b) => a.HasValue == b.HasValue && (!a.HasValue || a.Value.kind == b.Value.kind && a.Value.group == b.Value.group);

        static Grp ToGrp(string g) => g == Groups.Arch ? Grp.Arch : g == Groups.Cav ? Grp.Cav : g == Groups.Ha ? Grp.Ha : Grp.Inf;
        static string FromGrpName(Grp g) => g == Grp.Arch ? Groups.Arch : g == Grp.Cav ? Groups.Cav : g == Grp.Ha ? Groups.Ha : Groups.Inf;

        static bool LookingAt(Transform t, Ray gaze)
        {
            if (!t) return false;
            foreach (var rd in t.GetComponentsInChildren<Renderer>())
                if (rd.bounds.IntersectRay(gaze)) return true;
            return false;
        }

        // ------------------------------------------------------------ 电脑试玩（编辑器里测玩法用，头显输入之后接）

        static bool Pressed(Key k) => Keyboard.current != null && Keyboard.current[k].wasPressedThisFrame && !FlyCam.Looking;   // 编辑器自由视角按住右键飞行时 WASD 归相机
        static Vector3 MousePos => Mouse.current != null ? (Vector3)Mouse.current.position.ReadValue() : Vector3.zero;

        /// <summary>模拟层坐标（码，原型坐标）↔ 沙盘世界坐标。</summary>
        public Vector3 SimToWorld(double x, double y, double z) => board.TransformPoint(new Vector3(-(float)x, (float)y, (float)z) * BoardMap.Yard);

        void PreviewInput()
        {
            rightClickConsumed = false;
            lastDesktopPoint = null;
            var cam = FlyCam.View(previewCamera ? previewCamera : Camera.main);
            if (Now == Phase.Cover || Now == Phase.Place) return;   // 封面：Enter 开始、L 切语言（MenuCover）
            if (Command == null || !cam) return;
            Command.AllowClickSelect = true;
            // 视线 = 鼠标射线（鼠标很准，容差收窄到约 1.7°）
            var mray = cam.ScreenPointToRay(MousePos);
            var aim = AimTarget(mray, 0.03f);
            P2? point = null;
            var ray = cam.ScreenPointToRay(MousePos);
            if (view.terrainCollider && view.terrainCollider.Raycast(ray, out var hit, 60f))   // 自由视角可能离沙盘较远
            {
                var l = board.InverseTransformPoint(hit.point) / BoardMap.Yard;
                point = new P2(-l.x, l.z);
            }
            lastDesktopPoint = point;
            bool on3dDeck = deck && (deck.Captures || deck.DraggingAction || deck.IsPointerOverDeck()) || skirmish && skirmish.Captures || deployGrid && deployGrid.Captures || RimPieces.Captures;
            bool leftPressed = !on3dDeck && Mouse.current != null && Mouse.current.leftButton.isPressed;
            bool rightTap = Mouse.current != null && (FlyCam.On ? FlyCam.RightClick : Mouse.current.rightButton.wasPressedThisFrame);

            // 1) 桌面 [G] 天剑精准瞄准模式：左键点击落剑，右键或 Esc 取消
            if (SkybladeAiming)
            {
                if (rightTap)
                {
                    CancelSkybladeAiming();
                    rightClickConsumed = true;
                }
                else if (!on3dDeck && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame && point.HasValue)
                {
                    Command.CastUltimate(point.Value.x, point.Value.z);
                    SkybladeAiming = false;
                    leftPressed = false;
                }
                else if (!pause && Pressed(Key.Escape))
                {
                    CancelSkybladeAiming();
                }
                if (SkybladeAiming) leftPressed = false;
            }
            // 2) 桌面 RTS 右键智能指挥：已有选中分队时，短按右键直接行军 / 拆塔 / 夺旗 / 进草（不清空选中）
            else if (rightTap && !on3dDeck && !(deck && deck.DraggingAction)
                     && (Now == Phase.Deploy || Now == Phase.Fight)
                     && Command.Selected.Count > 0 && point.HasValue)
            {
                if (Command.SmartOrderSelectedTo(point.Value.x, point.Value.z))
                    rightClickConsumed = true;
            }

            Command.Update(Time.deltaTime, (on3dDeck || SkybladeAiming) ? null : aim, leftPressed, point);

            // 快捷键（和原型电脑预览一致）
            if (Pressed(Key.Digit1)) Command.Exec("sel:inf");
            if (Pressed(Key.Digit2)) Command.Exec("sel:arch");
            if (Pressed(Key.Digit3)) Command.Exec("sel:cav");
            if (Pressed(Key.Digit4)) Command.Exec("sel:ha");
            if (Pressed(Key.Digit0)) Command.Exec("all");
            if (Pressed(Key.Space)) { StartFight(); return; }
            if (Pressed(Key.N) && deck && !switching && (Now == Phase.Deploy || Now == Phase.Over))   // 编辑器：N 换下一种风格
            { int k = Settings.Era; do k = (k + 1) % Settings.Eras; while (!Settings.Ready(k)); StartCoroutine(SwitchEra(k)); }
            if (Command.Automatic) return;
            if (Pressed(Key.C)) Command.Exec("charge");
            if (Pressed(Key.V)) Command.Exec("hold");
            if (Pressed(Key.F)) Command.Exec("follow");
            if (Pressed(Key.W)) Command.Exec("forward");
            if (Pressed(Key.S)) Command.Exec("back");
            if (Pressed(Key.R)) Command.Exec("retreat");
            if (Pressed(Key.E)) { if (Command != null && Battle?.Moba != null && Now == Phase.Fight) Command.UpgradeTech(); else Command.Exec("face"); }
            if (Pressed(Key.A)) Command.Exec("auto");
            if (Pressed(Key.LeftBracket)) Command.Exec("tighter");
            if (Pressed(Key.RightBracket)) Command.Exec("looser");
            if (Pressed(Key.H)) { if (Command != null && Battle?.Moba != null) Command.CycleSelectedStance(); else Command.Exec("holdFire"); }
            if (Pressed(Key.Q)) Command.Exec("arrAuto");
            string[] arr = { "line", "shieldwall", "loose", "circle", "square", "skein", "column" };
            for (int i = 0; i < arr.Length; i++) if (Pressed(Key.F1 + i)) Command.Exec("arr:" + arr[i]);
            if (Pressed(Key.P) && !pause) Paused = !Paused;
            if (Pressed(Key.T)) Slow = !Slow;
            if (Command != null && Battle?.Moba != null && Now == Phase.Fight)
            {
                int targetLane = point.HasValue ? (point.Value.x >= 0 ? -1 : 1) : PreferredSummonLane;
                if (Pressed(Key.Z)) { PreferredSummonLane = targetLane; Command.TrainUnit("siege", targetLane); }
                if (Pressed(Key.X)) { PreferredSummonLane = targetLane; Command.TrainUnit("spear", targetLane); }
                if (Pressed(Key.B)) { PreferredSummonLane = targetLane; Command.TrainUnit("raid", targetLane); }
                if (Pressed(Key.M)) { PreferredSummonLane = targetLane; Command.TrainUnit("archer", targetLane); }
            }
            if ((Pressed(Key.G) || Pressed(Key.U)) && Command != null && Battle?.Moba != null && Now == Phase.Fight)
            {
                if (SkybladeAiming)
                {
                    Command.CastUltimate(point?.x, point?.z);
                    SkybladeAiming = false;
                }
                else if (Battle.Moba.Merit[0] >= MobaState.UltimateCost)
                {
                    EnterSkybladeAiming();
                }
                else
                {
                    Command.CastUltimate();
                }
            }
            else if (Pressed(Key.U) && skyUltimate && board)
                skyUltimate.Trigger(board, Vector3.zero, true);
            if (Pressed(Key.L)) Loc.Current = Loc.Current == Loc.Lang.Zh ? Loc.Lang.En : Loc.Lang.Zh;
            if (Pressed(Key.K) && tutorial && tutorial.Active) { tutorial.SkipTutorial(); Command?.Say(Loc.Current == Loc.Lang.Zh ? "已跳过新手教学" : "Tutorial skipped"); }
            if (Now == Phase.Over && !result && Pressed(Key.Enter)) { view.Clear(); Begin(); }
        }

        /// <summary>结算：MOBA 按守塔/破塔/断巨神/用时综合评星；经典/战役按存活比例评星。</summary>
        public (bool won, int stars, int survivors, int total, int routed, float time) Result()
        {
            bool won = Battle.Winner == BattleCommand.Me;
            int survivors = Battle.Agents.Count(a => a.Team == BattleCommand.Me && a.Alive && !a.Routed);
            int routed = Battle.Agents.Count(a => a.Team == BattleCommand.Foe && (!a.Alive || a.Routed));
            if (Battle?.Moba != null)
            {
                int stars = 0;
                if (won)
                {
                    int kept = Battle.Moba.AliveTowers(0);
                    int stun = Battle.Moba.TeamStats[0].ColossusInterrupts;   // 只算玩家自己打断的（红方打断不给玩家记星）
                    if (kept >= 3 || (kept >= 2 && (stun >= 1 || fightTime <= 600f))) stars = 3;
                    else if (kept >= 1 || stun >= 1) stars = 2;
                    else stars = 1;
                }
                return (won, stars, survivors, meStart, routed, fightTime);
            }
            return (won, CommandLogic.Rating(won, survivors, meStart), survivors, meStart, routed, fightTime);
        }

        // 临时屏幕文字（编辑器试玩用）：战旗标签、提示；桌面端已统一采用 3D 指挥台操作
        void OnGUI()
        {
            var cam = FlyCam.View(previewCamera ? previewCamera : Camera.main);
            var st = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter, richText = true };
            if (Now == Phase.Cover || Now == Phase.Place) return;   // 封面上的菜单是场景里的实物（MenuCover），不画屏幕字
            if (!debugText || (mr && mr.Active)) return;           // 头显界面全是场景实物（FieldUI / ResultBoard），这些屏幕字只给编辑器调试
            if (Command == null || !cam) return;
            foreach (var f in Command.Flags())
            {
                var sp = cam.WorldToScreenPoint(SimToWorld(f.x, Battle.Terrain!.Height(f.x, f.z) + 5, f.z));
                if (sp.z <= 0) continue;
                string col = f.team == 0 ? (f.selected ? "#ffd65a" : f.hover ? "#f6e7b8" : "#7fb2ff") : (f.hover ? "#ffc2b5" : "#ff7a6a");
                GUI.Label(new Rect(sp.x - 80, Screen.height - sp.y - 14, 160, 28), $"<color={col}><b>{Loc.T("glyph." + f.group)} {f.count}</b> {f.order}</color>", st);
            }
            var preview = Command.PreviewLine;
            if (preview.HasValue)
            {
                var p = preview.Value;
                var sp = cam.WorldToScreenPoint(SimToWorld(p.x, Battle.Terrain!.Height(p.x, p.z), p.z));
                GUI.Label(new Rect(sp.x - 60, Screen.height - sp.y - 10, 120, 20), $"<color=#ffd65a>━━ {p.length:0} ━━</color>", st);
            }
            var top = new GUIStyle(st) { fontSize = 18 };
            string phase = Now == Phase.Deploy ? Loc.T("ui.deploy") + "  [Space] " + Loc.T("ui.fight") : "";
            int me = Battle.CountAlive(BattleCommand.Me, excludeRouted: true);
            int foe = 0;
            if (Battle.Moba != null)
            {
                foreach (var f in Command.Flags()) if (f.team == BattleCommand.Foe) foe += f.count;
            }
            else
            {
                foe = Battle.CountAlive(BattleCommand.Foe, excludeRouted: true);
            }
            string mobaInfo = "";
            if (Battle.Moba != null)
            {
                int bt = Battle.Moba.AliveTowers(0), rt = Battle.Moba.AliveTowers(1);
                var eco0 = Battle.Moba.Economy[0];
                int cp0 = 0;
                foreach (var cp in Battle.Moba.CapturePoints) if (cp.Owner == 0) cp0++;
                int ultPct = Mathf.Clamp(Mathf.FloorToInt((float)(Battle.Moba.Merit[0] * 100.0 / MobaState.UltimateCost)), 0, 100);
                string ultStr = ultPct >= 100 ? "天剑就绪" : $"天剑{ultPct}%";
                mobaInfo = $"   |   T{eco0.TechTier} 军费{(int)eco0.Gold}   据点{cp0}/3   塔 {bt}:{rt}   {ultStr}";
            }
            GUI.Label(new Rect(0, 10, Screen.width, 26), $"<color=#7fb2ff>{Loc.T("team.0")} {me}</color>   vs   <color=#ff7a6a>{foe} {Loc.T("team.1")}</color>{mobaInfo}   {phase}{(Paused ? "  ‖" : "")}{(Slow ? "  ×0.3" : "")}", top);
            if (!string.IsNullOrEmpty(Command.Message)) GUI.Label(new Rect(0, 40, Screen.width, 26), Command.Message, top);
            if (Now == Phase.Over)
            {
                var r = Result();
                GUI.Label(new Rect(0, Screen.height / 2 - 40, Screen.width, 30), $"<size=30><b>{Loc.T(r.won ? "result.victory" : "result.defeat")}</b></size>  {new string('★', r.stars)}", top);
                GUI.Label(new Rect(0, Screen.height / 2, Screen.width, 26), $"{Loc.F("result.survivors", r.survivors, r.total)}   {Loc.F("result.routed", r.routed)}   {Loc.F("result.time", $"{(int)r.time / 60}:{(int)r.time % 60:00}")}   [Enter] {Loc.T("ui.restart")}", top);
            }
        }
    }
}
