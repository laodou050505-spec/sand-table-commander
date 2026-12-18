using UnityEngine;
using WarTable.Command;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 5 步轻 RTS 实战新手教程 + 沙盘定位兼容引导：
    ///   · 软引导不锁死玩家自由操作，始终 AllowFight = true；
    ///   · 轻 RTS 5 步实战节奏：
    ///       1/5 探雾调遣（拍左台军团棋座或拖蓝旗前往资源据点/探散迷雾）
    ///       2/5 开战（拍正中开战宝座或按空格）
    ///       3/5 占领资源点/草丛设伏（占圣泉/矿脉/伐木提高军费，或进草/按[H]切[潜]静默伏击）
    ///       4/5 自主造兵/科技升本（点/拖右台耗军费招募新军，或按[E]升本解锁 T2/T3）
    ///       5/5 100功天剑斩巨神（拍/捏拖正中天剑劈核心/红圈打断黑曜巨神返+40功+80金）
    ///   · 支持按 [K] 键随时跳过并写入 Completed。
    /// </summary>
    public class Tutorial : MonoBehaviour
    {
        public enum Hint { Palm, Adjust, Move, Banner, Attack, Charge, Hold, Retreat, Hands }
        public static readonly string[] Keys = { "palm", "adjust", "move", "banner", "attack", "charge", "hold", "retreat", "hands" };

        public enum MobaStep { None = 0, OrderSquad = 1, StartBattle = 2, SeizeBannerOrAmbush = 3, SummonReinforce = 4, CastSkyblade = 5, Completed = 6 }
        public MobaStep CurrentMobaStep { get; private set; }

        public Transform icon;
        public Renderer iconRenderer;
        public Texture2D pinchTex, palmTex, trayTex, fistTex, pressTex, beckonTex;
        public float iconSize = 0.075f;
        /// <summary>传统提示条（Quad，仅非 MOBA / 摆沙盘时展示）。</summary>
        public Renderer tip;
        public Texture2D[] tipZh, tipEn, learnZh, learnEn;
        public float tipWidth = 0.42f;
        readonly LazyFollow tipFollow = new() { distance = 0.6f, below = 0.2f, angle = 30f, yTol = 0.03f };

        const float ShowFor = 16f, Cooldown = 5f, IdleAfter = 7f, LearnShow = 1.8f, Gap = 1.0f;
        const int MaxShows = 4;

        bool headset, running;
        Hint? cur; float curT = -99f, hiddenT = -99f, lastActT;
        readonly int[] shows = new int[Keys.Length];
        Hint? learning; float learnT = -99f;
        float deployT = -1f, fightT = -1f;
        Vector3? demoFrom, demoTo;
        MaterialPropertyBlock mpb;
        static readonly int ColorId = Shader.PropertyToID("_BaseColor"), MapId = Shader.PropertyToID("_BaseMap");

        static string Pref(Hint h) => "wartable.learn." + Keys[(int)h];
        public static bool Learned(Hint h) => PlayerPrefs.GetInt(Pref(h), 0) == 1;
        static readonly Hint[] Teachable = { Hint.Move, Hint.Banner, Hint.Attack, Hint.Charge };

        const string DoneKey = "wartable.tutorial.done";
        public static bool Done
        {
            get => PlayerPrefs.GetInt(DoneKey, 0) == 1;
            set { if (value) PlayerPrefs.SetInt(DoneKey, 1); else PlayerPrefs.DeleteKey(DoneKey); PlayerPrefs.Save(); }
        }

        public static bool Seen
        {
            get { if (Done) return true; foreach (var h in Teachable) if (!Learned(h)) return false; return true; }
            set { if (value) return; foreach (var h in Teachable) PlayerPrefs.DeleteKey(Pref(h)); PlayerPrefs.DeleteKey(DoneKey); PlayerPrefs.Save(); }
        }

        public void Finish()
        {
            if (!Done) Done = true;
            if (CurrentMobaStep != MobaStep.None) CurrentMobaStep = MobaStep.Completed;
        }

        // ── 12-15 肉鸽教学：第 1 章前 5 个节点每仗固定教一项（0 移动 / 1 进攻 / 2 冲锋令 / 3 坚守 / 4 小队令），
        //    做到这一项之前循环演示幻影手；做到了就收起。整套学完（打赢第 5 层）或按 [K] 跳过后不再出现。
        const string CampaignKey = "wartable.tutorial.campaign";
        public static bool CampaignDone
        {
            get => PlayerPrefs.GetInt(CampaignKey, 0) == 1;
            set { if (value) PlayerPrefs.SetInt(CampaignKey, 1); else PlayerPrefs.DeleteKey(CampaignKey); PlayerPrefs.Save(); }
        }
        int lesson = -1; bool lessonDone;
        public bool InLesson => running && lesson >= 0;
        static Hint LessonHint(int layer) => layer switch { 0 => Hint.Move, 1 => Hint.Attack, 2 => Hint.Charge, 3 => Hint.Hold, _ => Hint.Move };
        public int Lesson => lesson;
        static bool LessonAction(int layer, string kind) => layer switch
        {
            0 => kind is "move" or "line" or "select_squad",
            1 => kind is "aim" or "attack",
            2 => kind is "charge" or "hold" or "retreat",
            3 => kind is "hold" or "stance",
            _ => kind is "select" or "select_squad" or "squad",
        };

        public void BeginLesson(bool headset, int layer)
        {
            Begin(headset);
            lesson = Mathf.Clamp(layer, 0, 4); lessonDone = false;
        }

        public void SkipTutorial()
        {
            CampaignDone = true; lesson = -1;
            Done = true;
            CurrentMobaStep = MobaStep.Completed;
            Stop();
        }

        public bool Active => running;
        public bool AllowFight => true;
        public bool IsMobaTutorialActive => running && !Done && CurrentMobaStep != MobaStep.None && CurrentMobaStep != MobaStep.Completed;
        public bool SlowBattle => CurrentMobaStep == MobaStep.None && running && cur.HasValue && fightT >= 0f && cur.Value >= Hint.Attack && cur.Value <= Hint.Retreat;

        public string CurrentBannerText(bool zh, MobaState? moba = null, BattleCommand? cmd = null)
        {
            if (!IsMobaTutorialActive) return "";
            int meritInt = moba != null ? Mathf.FloorToInt((float)moba.Merit[0]) : 0;
            int goldInt = moba != null ? Mathf.FloorToInt((float)moba.Economy[0].Gold) : 0;
            bool xr = headset || KeyHint.Hidden;
            switch (CurrentMobaStep)
            {
                case MobaStep.OrderSquad:
                    if (cmd != null && cmd.Selected.Count > 0)
                    {
                        string selName = cmd.GroupLabel(cmd.Selected[0]);
                        return zh
                            ? (xr ? $"新手教学 1/5：已选中【{selName}】！指向【西矿脉 / 中央圣泉】捏合派兵抢点"
                                  : $"新手教学 1/5：已选中【{selName}】！拖/右键至【西矿脉 / 中央圣泉】抢占资源点 · [K]跳过")
                            : (xr ? $"Tutorial 1/5: [{selName}] selected! Point & pinch [Mine / Spring] to capture"
                                  : $"Tutorial 1/5: [{selName}] selected! Direct to [Mine / Spring] to capture · [K] Skip");
                    }
                    return zh
                        ? (xr ? "新手教学 1/5：先拍/捏拖左台【奇兵】或沙盘【蓝旗】抢占资源点"
                              : "新手教学 1/5：先点/拖左台【奇兵】或沙盘【蓝旗】抢占资源点 · [K]跳过")
                        : (xr ? "Tutorial 1/5: Tap/drag [Raider] or [Blue] flag to capture points"
                              : "Tutorial 1/5: Tap/drag [Raider] or [Blue] flag to capture points · [K] Skip");
                case MobaStep.StartBattle:
                    return zh
                        ? (xr ? "新手教学 2/5：派兵指令已设定！拍下中台红色【击鼓开战】"
                              : "新手教学 2/5：派兵指令已设定！拍中台红色【击鼓开战】（或按[空格]） · [K]跳过")
                        : (xr ? "Tutorial 2/5: Orders set! Tap center [FIGHT] drum to engage"
                              : "Tutorial 2/5: Orders set! Press center [FIGHT] (or [Space]) to engage · [K] Skip");
                case MobaStep.SeizeBannerOrAmbush:
                    return zh
                        ? (xr ? "新手教学 3/5：占领【圣泉/矿脉/伐木】增加军费，或拍中台左翼切【潜】进草伏击"
                              : "新手教学 3/5：占领【圣泉/矿脉/伐木】增加军费，或进草按[H]切换[潜]静默伏击 · [K]跳过")
                        : (xr ? "Tutorial 3/5: Capture resource points for Gold, or tap center-left Stance for stealth ambush"
                              : "Tutorial 3/5: Capture resource point for Gold, or [H] StealthHold in brush · [K] Skip");
                case MobaStep.SummonReinforce:
                    return goldInt < 45
                        ? (zh
                            ? (xr ? $"新手教学 4/5：控点攒军费（{goldInt}/45金），满额拍/拖右台造兵或拍中台右翼升本"
                                  : $"新手教学 4/5：控点攒军费（{goldInt}/45金），满额拍/拖右台自主造兵或[E]升本 · [K]跳过")
                            : (xr ? $"Tutorial 4/5: Earn Gold ({goldInt}/45G) to train troops on right pod or upgrade Tech"
                                  : $"Tutorial 4/5: Earn Gold ({goldInt}/45G) to train troops or upgrade Tech [E] · [K] Skip"))
                        : (zh
                            ? (xr ? "新手教学 4/5：军费充裕！拍/拖右台【步兵/枪阵/奇兵/长弓】造兵，或拍中台右翼升本"
                                  : "新手教学 4/5：军费充裕！点/拖右台【步兵/枪阵/奇兵/长弓】造兵，或[E]升本 · [K]跳过")
                            : (xr ? "Tutorial 4/5: Gold ready! Train units on right pod or tap center-right to upgrade Tech"
                                  : "Tutorial 4/5: Gold ready! Train units on right pod [Z/X/B/M] or Tech [E] · [K] Skip"));
                case MobaStep.CastSkyblade:
                    return moba != null && meritInt < (int)MobaState.UltimateCost
                        ? (zh
                            ? (xr ? $"新手教学 5/5：继续作战攒天剑（{meritInt}/100），满100拍/拖中台【天剑】斩巨神"
                                  : $"新手教学 5/5：继续作战攒天剑（{meritInt}/100），满100拍/拖中台【天剑】斩巨神 · [K]跳过")
                            : (xr ? $"Tutorial 5/5: Charge Skyblade ({meritInt}/100) to stun Boss red circle"
                                  : $"Tutorial 5/5: Charge Skyblade ({meritInt}/100) to stun Boss red circle · [K] Skip"))
                        : (zh
                            ? (xr ? "新手教学 5/5：天剑就绪！拍/拖【天剑圣晶】劈巨神核心/红圈打断(+40功+80金)"
                                  : "新手教学 5/5：天剑就绪！拍/拖【天剑圣晶】劈巨神核心/红圈打断(+40功+80金) · [K]跳过")
                            : (xr ? "Tutorial 5/5: Skyblade ready! Strike Boss core/red ring to stun (+40 Merit +80G)"
                                  : "Tutorial 5/5: Skyblade ready! Strike Boss core/red ring to stun (+40 Merit +80G) · [K] Skip"));
                default:
                    return "";
            }
        }

        public void Begin(bool headset)
        {
            this.headset = headset; running = true; lesson = -1;
            cur = null; learning = null; hiddenT = -99f; lastActT = Time.time; deployT = fightT = -1f;
            CurrentMobaStep = MobaStep.None;
            System.Array.Clear(shows, 0, shows.Length);
            tipFollow.Reset();
        }

        public void Stop() { running = false; cur = null; Hide(); }

        public void OnAction(string kind)
        {
            lastActT = Time.time;
            if (lesson >= 0 && !lessonDone && LessonAction(lesson, kind))
            {
                lessonDone = true; learning = LessonHint(lesson); learnT = Time.time; cur = null; hiddenT = Time.time;
                return;
            }
            if (CurrentMobaStep == MobaStep.OrderSquad && kind is "move" or "line" or "aim" or "attack" or "moba_order")
                CurrentMobaStep = MobaStep.StartBattle;
            else if ((CurrentMobaStep == MobaStep.OrderSquad || CurrentMobaStep == MobaStep.StartBattle) && kind == "fight")
                CurrentMobaStep = MobaStep.SeizeBannerOrAmbush;
            else if (CurrentMobaStep == MobaStep.SeizeBannerOrAmbush && kind == "stance")
                CurrentMobaStep = MobaStep.SummonReinforce;

            switch (kind)
            {
                case "move" or "line" or "select_squad" or "moba_order": Learn(Hint.Move); break;
                case "aim" or "attack": Learn(Hint.Move); Learn(Hint.Attack); break;
                case "fight": Learn(Hint.Banner); break;
                case "charge" or "hold" or "retreat" or "stance": Learn(Hint.Charge); break;
            }
        }

        /// <summary>接收战斗事件以推进轻 RTS 3/4/5 实战步骤。</summary>
        public void NotifyBattleEvent(BattleEvent ev, Battle? b = null)
        {
            if (!IsMobaTutorialActive) return;
            switch (ev)
            {
                case CapturePointEvent cp when cp.Team == 0 && CurrentMobaStep <= MobaStep.SeizeBannerOrAmbush:
                case AltarCaptureEvent ac when ac.Team == 0 && CurrentMobaStep <= MobaStep.SeizeBannerOrAmbush:
                    CurrentMobaStep = MobaStep.SummonReinforce;
                    break;
                case AmbushEvent ae when CurrentMobaStep <= MobaStep.SeizeBannerOrAmbush:
                {
                    var attacker = b?.Get(ae.AttackerId);
                    if (attacker == null || attacker.Team == 0)
                        CurrentMobaStep = MobaStep.SummonReinforce;
                    break;
                }
                case UnitTrainedEvent ut when ut.Team == 0 && CurrentMobaStep <= MobaStep.SummonReinforce:
                case TechUpgradeEvent tu when tu.Team == 0 && CurrentMobaStep <= MobaStep.SummonReinforce:
                case ReinforceSummonEvent rs when rs.Team == 0 && CurrentMobaStep <= MobaStep.SummonReinforce:
                    CurrentMobaStep = MobaStep.CastSkyblade;
                    break;
                case CommanderUltimateEvent cu when cu.Team == 0 && CurrentMobaStep == MobaStep.CastSkyblade:
                case ColossusInterruptEvent when CurrentMobaStep == MobaStep.CastSkyblade:
                    CurrentMobaStep = MobaStep.Completed;
                    Finish();
                    break;
            }
        }

        void Learn(Hint h)
        {
            if (Learned(h)) return;
            PlayerPrefs.SetInt(Pref(h), 1); PlayerPrefs.Save();
            if (!running || Done) return;
            learning = h; learnT = Time.time;
            if (cur == h) { cur = null; hiddenT = Time.time; }
        }

        public FieldUI.Focus Tick(WarGame g)
        {
            if (mpb == null) mpb = new MaterialPropertyBlock();
            var focus = new FieldUI.Focus();
            demoFrom = demoTo = null;
            Vector3? at = null; Texture2D tex = pinchTex; bool flat = false;
            var eye = Eye(g);
            if (!running) { Hide(); return focus; }
            if (g.Now == WarGame.Phase.Deploy && deployT < 0f) deployT = Time.time;
            if (g.Now == WarGame.Phase.Fight && fightT < 0f)
            {
                fightT = Time.time;
                Learn(Hint.Banner);
                cur = null;
                hiddenT = Time.time - Cooldown + 3f;
                if (g.Battle?.Moba != null && CurrentMobaStep != MobaStep.Completed && !Done)
                    CurrentMobaStep = MobaStep.SeizeBannerOrAmbush;
            }
            if (g.Now != WarGame.Phase.Deploy && g.Now != WarGame.Phase.Fight && g.Now != WarGame.Phase.Place) { Hide(); return focus; }
            if (learning.HasValue && Time.time - learnT > LearnShow) learning = null;

            // MOBA 实战教学分支（仅显示 3D 幻影手与地面高亮，顶栏交由 BattleHUD 清晰显示）
            if (g.Battle?.Moba != null && !Done && g.Now != WarGame.Phase.Place)
            {
                TickMoba(g, ref focus);
                Place(null, pinchTex, false, eye);
                if (tip && tip.gameObject.activeSelf) tip.gameObject.SetActive(false);
                return focus;
            }

            Hint? show;
            // 摆沙盘时左右圆扣已放大呼吸提示，不再在右侧把手叠加第二枚重复的 pinch 图标造成重影
            if (g.Now == WarGame.Phase.Place)
                show = null;
            else show = Pick(g);
            if (show != cur) { cur = show; curT = Time.time; if (show.HasValue && show.Value >= Hint.Move) shows[(int)show.Value]++; }

            var cmd = g.Command;
            switch (cur)
            {
                case Hint.Palm:
                    tex = palmTex; flat = true;
                    if (eye) at = Ahead(eye, 0.45f, eye.position.y > 1f ? Mathf.Clamp(eye.position.y - 0.75f, 0.3f, 1.1f) : 0.38f);
                    break;
                case Hint.Adjust:
                    if (g.tray) { var h1 = g.tray.Handle(1); demoFrom = h1 + Vector3.up * 0.03f; demoTo = demoFrom.Value + g.board.right * -0.1f; }
                    break;
                case Hint.Move:
                {
                    var me = NearestOwn(g);
                    if (me == null) break;
                    focus.team = BattleCommand.Me; focus.group = me.Value.group;
                    double tx = me.Value.x, tz = me.Value.z - 12;
                    demoFrom = TokenAt(g, me.Value); demoTo = g.SimToWorld(tx, g.Battle.Terrain!.Height(tx, tz) + 7, tz);
                    focus.hintLine = true; focus.x0 = me.Value.x; focus.z0 = me.Value.z; focus.x1 = tx; focus.z1 = tz;
                    break;
                }
                case Hint.Banner:
                    if (g.deck) { demoFrom = g.deck.MainTop + Vector3.up * 0.09f; demoTo = g.deck.MainTop + Vector3.up * 0.005f; }
                    else if (g.Standard) { at = g.Standard.position + Vector3.up * 0.06f; focus.standard = true; }
                    break;
                case Hint.Attack:
                {
                    var me = NearestOwn(g); var e = me == null ? null : NearestFoe(cmd, me.Value);
                    if (me == null || e == null) break;
                    focus.team = BattleCommand.Foe; focus.group = e.Value.group; focus.alsoOwn = me.Value.group;
                    demoFrom = TokenAt(g, me.Value); demoTo = TokenAt(g, e.Value);
                    break;
                }
                case Hint.Charge: case Hint.Hold: case Hint.Retreat:
                {
                    var o = cur == Hint.Charge ? OrderRack.Order.Charge : cur == Hint.Hold ? OrderRack.Order.Hold : OrderRack.Order.Retreat;
                    if (g.deck) { demoFrom = g.deck.OrderTop((int)o) + Vector3.up * 0.08f; demoTo = g.deck.OrderTop((int)o) + Vector3.up * 0.004f; break; }
                    if (!g.orders || !g.board) break;
                    demoFrom = g.orders.SlotTop(o);
                    demoTo = g.board.TransformPoint(new Vector3(0f, 0.05f, BoardMap.HalfZ * BoardMap.Yard * 0.25f));
                    break;
                }
            }
            Place(at, tex, flat, eye);
            if (g.Now == WarGame.Phase.Place && BoardMap.MobaEnabled)
            {
                if (tip && tip.gameObject.activeSelf) tip.gameObject.SetActive(false);
            }
            else
            {
                Tip(g, eye);
            }
            return focus;
        }

        void TickMoba(WarGame g, ref FieldUI.Focus focus)
        {
            var moba = g.Battle?.Moba;
            if (moba == null || g.Battle == null) return;

            if (g.Now == WarGame.Phase.Deploy)
            {
                if (CurrentMobaStep == MobaStep.None)
                    CurrentMobaStep = (g.Command != null && g.Command.AnyPlayerCommand) ? MobaStep.StartBattle : MobaStep.OrderSquad;
            }
            else if (g.Now == WarGame.Phase.Fight)
            {
                if (CurrentMobaStep < MobaStep.SeizeBannerOrAmbush) CurrentMobaStep = MobaStep.SeizeBannerOrAmbush;
                if (CurrentMobaStep == MobaStep.SeizeBannerOrAmbush && ((g.FightElapsed > 16f && moba.Economy[0].Gold >= 45.0) || g.FightElapsed > 24f))
                    CurrentMobaStep = MobaStep.SummonReinforce;
            }

            if (CurrentMobaStep == MobaStep.Completed) return;
            curT = Mathf.Max(0f, curT); // 驱动幻影手周期

            RtsCapturePoint guidePt = null;
            foreach (var cp in moba.CapturePoints)
                if (cp.Owner != 0) { guidePt = cp; break; }
            guidePt ??= moba.CapturePoints.Count > 1 ? moba.CapturePoints[1] : null;
            double ptX = guidePt?.Cx ?? moba.Altar.Cx;
            double ptZ = guidePt?.Cz ?? moba.Altar.Cz;

            switch (CurrentMobaStep)
            {
                case MobaStep.OrderSquad:
                {
                    focus.team = BattleCommand.Me; focus.group = Groups.Cav;
                    P2? cavPos = null;
                    if (g.Command != null)
                        foreach (var fl in g.Command.Flags())
                            if (fl.team == BattleCommand.Me && fl.group == Groups.Cav) { cavPos = new P2(fl.x, fl.z); break; }

                    if (g.deck && g.deck.show)
                    {
                        demoFrom = g.deck.SquadCardTop(2) + Vector3.up * 0.02f;
                        demoTo = g.SimToWorld(ptX, g.Battle.Terrain!.Height(ptX, ptZ) + 5.0, ptZ);
                        if (cavPos.HasValue)
                        {
                            focus.hintLine = true;
                            focus.x0 = cavPos.Value.x; focus.z0 = cavPos.Value.z;
                            focus.x1 = ptX; focus.z1 = ptZ;
                            focus.ring = true; focus.rx = ptX; focus.rz = ptZ;
                        }
                    }
                    else
                    {
                        var me = NearestOwn(g);
                        if (me != null)
                        {
                            focus.group = me.Value.group;
                            demoFrom = TokenAt(g, me.Value);
                            demoTo = g.SimToWorld(ptX, g.Battle.Terrain!.Height(ptX, ptZ) + 6.0, ptZ);
                            focus.hintLine = true; focus.x0 = me.Value.x; focus.z0 = me.Value.z; focus.x1 = ptX; focus.z1 = ptZ;
                            focus.ring = true; focus.rx = ptX; focus.rz = ptZ;
                        }
                    }
                    break;
                }
                case MobaStep.StartBattle:
                {
                    focus.standard = true;
                    if (g.deck && g.deck.show)
                    {
                        demoFrom = g.deck.MainTop + Vector3.up * 0.09f;
                        demoTo = g.deck.MainTop + Vector3.up * 0.005f;
                    }
                    break;
                }
                case MobaStep.SeizeBannerOrAmbush:
                {
                    var me = NearestOwn(g);
                    if (me != null)
                    {
                        focus.team = BattleCommand.Me; focus.group = me.Value.group;
                        focus.hintLine = true; focus.x0 = me.Value.x; focus.z0 = me.Value.z; focus.x1 = ptX; focus.z1 = ptZ;
                        focus.ring = true; focus.rx = ptX; focus.rz = ptZ;
                        demoFrom = TokenAt(g, me.Value);
                        demoTo = g.SimToWorld(ptX, g.Battle.Terrain!.Height(ptX, ptZ) + 6.0, ptZ);
                    }
                    break;
                }
                case MobaStep.SummonReinforce:
                {
                    if (moba.Economy[0].Gold >= 45.0)
                    {
                        focus.ring = true; focus.rx = 26.0; focus.rz = 18.0;
                        if (g.deck && g.deck.show)
                        {
                            demoFrom = g.deck.MobaCardTop(0) + Vector3.up * 0.025f;
                            demoTo = g.SimToWorld(26.0, g.Battle.Terrain!.Height(26.0, 18.0) + 5.0, 18.0);
                        }
                    }
                    break;
                }
                case MobaStep.CastSkyblade:
                {
                    if (moba.Merit[0] >= MobaState.UltimateCost)
                    {
                        double tx = moba.ColossusChanneling ? moba.ColossusTargetX : 0.0;
                        double tz = moba.ColossusChanneling ? moba.ColossusTargetZ : -14.0;
                        focus.ring = true; focus.rx = tx; focus.rz = tz;
                        if (g.deck && g.deck.show)
                        {
                            demoFrom = g.deck.UltButtonTop + Vector3.up * 0.025f;
                            demoTo = g.SimToWorld(tx, g.Battle.Terrain!.Height(tx, tz) + 6.0, tz);
                        }
                    }
                    break;
                }
            }
        }

        Hint? Pick(WarGame g)
        {
            if (lesson >= 0) return PickLesson(g);
            if (Done) return null;
            bool fight = g.Now == WarGame.Phase.Fight;
            if (cur.HasValue && cur.Value >= Hint.Move && !Learned(cur.Value) && (cur.Value >= Hint.Attack) == fight)
            {
                if (Time.time - curT < ShowFor) return cur;
                hiddenT = Time.time; return null;
            }
            Hint[] order = fight ? new[] { Hint.Attack, Hint.Charge } : new[] { Hint.Move, Hint.Banner };
            Hint? next = null;
            foreach (var h in order) if (!Learned(h) && shows[(int)h] < MaxShows) { next = h; break; }
            if (!fight && next == Hint.Move && cur != Hint.Move && deployT >= 0f && Time.time - deployT > 8f
                && !Learned(Hint.Banner) && shows[(int)Hint.Banner] < shows[(int)Hint.Move] && shows[(int)Hint.Banner] < MaxShows) next = Hint.Banner;
            if (next == null) return null;
            if (learning.HasValue || Time.time - learnT < LearnShow + Gap) return null;
            bool idle = Time.time - lastActT > IdleAfter;
            bool first = shows[(int)next.Value] == 0;
            if (first ? Time.time - hiddenT > Gap : (Time.time - hiddenT > Cooldown || idle && Time.time - hiddenT > Gap * 2f)) return next;
            return null;
        }

        Hint? PickLesson(WarGame g)
        {
            if (lessonDone) return null;
            var h = LessonHint(lesson);
            bool fight = g.Now == WarGame.Phase.Fight;
            if ((h >= Hint.Attack) != fight) return null;   // 移动 / 小队令在布阵时教，进攻和全军令在开战后教
            if (cur == h) { if (Time.time - curT < ShowFor) return cur; hiddenT = Time.time; return null; }
            if (learning.HasValue && Time.time - learnT < LearnShow + Gap) return null;
            return Time.time - hiddenT > (shows[(int)h] == 0 ? Gap : Cooldown) ? h : null;
        }

        static Transform Eye(WarGame g)
            => g.mr && g.mr.Active ? g.mr.cam.transform : (FlyCam.On && FlyCam.Cam ? FlyCam.Cam.transform : (g.previewCamera ? g.previewCamera.transform : null));
        static Vector3 Flat(Vector3 v) { v.y = 0; return v.sqrMagnitude < 1e-6f ? Vector3.zero : v.normalized; }
        static Vector3 Ahead(Transform eye, float dist, float down)
        {
            var f = Flat(eye.forward); if (f == Vector3.zero) f = Vector3.forward;
            return eye.position + f * dist + Vector3.down * down;
        }

        static BattleCommand.Flag? NearestOwn(WarGame g)
        {
            if (g.Command == null) return null;
            BattleCommand.Flag? best = null; double bz = double.MinValue;
            foreach (var f in g.Command.Flags()) if (f.team == BattleCommand.Me && f.z > bz) { bz = f.z; best = f; }
            return best;
        }

        static BattleCommand.Flag? NearestFoe(BattleCommand cmd, BattleCommand.Flag me)
        {
            BattleCommand.Flag? best = null; double bd = double.MaxValue;
            foreach (var f in cmd.Flags())
            {
                if (f.team != BattleCommand.Foe) continue;
                double d = (f.x - me.x) * (f.x - me.x) + (f.z - me.z) * (f.z - me.z);
                if (d < bd) { bd = d; best = f; }
            }
            return best;
        }

        static Vector3 TokenAt(WarGame g, BattleCommand.Flag f)
        {
            if (f.team == BattleCommand.Me && g.signs && g.signs.OwnTile(f.group, out var p, out _)) return p;
            return g.SimToWorld(f.x, g.Battle.Terrain!.Height(f.x, f.z) + 9, f.z);
        }

        void Place(Vector3? at, Texture2D tex, bool flat, Transform eye)
        {
            if (!icon) return;
            if (demoFrom.HasValue && demoTo.HasValue && pinchTex) { Demo(demoFrom.Value, demoTo.Value, eye); return; }
            if (!at.HasValue || !tex) { if (icon.gameObject.activeSelf) icon.gameObject.SetActive(false); return; }
            icon.gameObject.SetActive(true);
            float t = Time.time - curT, appear = Mathf.Clamp01(t / 0.35f);
            var toEye = eye ? Flat(eye.position - at.Value) : Vector3.zero;
            icon.position = at.Value + (flat ? Vector3.zero : toEye * 0.03f) + Vector3.up * (0.006f * Mathf.Sin(t * 2.4f));
            if (flat) icon.rotation = Quaternion.Euler(90f, eye ? eye.eulerAngles.y : 0f, 0f);
            else if (eye) icon.rotation = Quaternion.LookRotation(icon.position - eye.position, Vector3.up);
            float beat = flat ? 0f : Mathf.Max(0f, Mathf.Sin(t * Mathf.PI * 2f / 1.6f)) * 0.12f;
            icon.localScale = Vector3.one * iconSize * (flat ? 1.4f - 0.4f * appear : 0.75f) * (1f - beat);
            if (iconRenderer) { iconRenderer.GetPropertyBlock(mpb); mpb.SetTexture(MapId, tex); mpb.SetColor(ColorId, new Color(1f, 1f, 1f, 0.95f * appear)); iconRenderer.SetPropertyBlock(mpb); }
        }

        void Demo(Vector3 from, Vector3 to, Transform eye)
        {
            icon.gameObject.SetActive(true);
            float u = Time.time % 2.6f, sc = 1f, a = 0.85f;
            Vector3 pos;
            if (u < 0.35f) { pos = from; a *= u / 0.35f; sc = 1.15f - 0.15f * (u / 0.35f); }
            else if (u < 0.6f) { pos = from; sc = 1f - 0.18f * Mathf.Sin((u - 0.35f) / 0.25f * Mathf.PI * 0.5f); }
            else if (u < 1.8f) { float k = Mathf.SmoothStep(0f, 1f, (u - 0.6f) / 1.2f); pos = Vector3.Lerp(from, to, k) + Vector3.up * Mathf.Sin(k * Mathf.PI) * 0.06f; sc = 0.82f; }
            else if (u < 2.1f) { pos = to; sc = Mathf.Lerp(0.82f, 1f, (u - 1.8f) / 0.3f); }
            else { pos = to; a *= 1f - (u - 2.1f) / 0.5f; }
            var toEye = eye ? (eye.position - pos).normalized : Vector3.zero;
            icon.position = pos + toEye * 0.025f + Vector3.up * 0.025f;
            if (eye) icon.rotation = Quaternion.LookRotation(icon.position - eye.position, Vector3.up);
            icon.localScale = Vector3.one * iconSize * 0.75f * sc;
            if (iconRenderer) { iconRenderer.GetPropertyBlock(mpb); mpb.SetTexture(MapId, pinchTex); mpb.SetColor(ColorId, new Color(1f, 1f, 1f, a)); iconRenderer.SetPropertyBlock(mpb); }
        }

        void Hide()
        {
            if (icon && icon.gameObject.activeSelf) icon.gameObject.SetActive(false);
            if (tip && tip.gameObject.activeSelf) tip.gameObject.SetActive(false);
        }

        void Tip(WarGame g, Transform eye)
        {
            if (!tip) return;
            var holder = tip.transform.parent;
            bool zh = Loc.Current == Loc.Lang.Zh;
            var set = zh ? tipZh : tipEn; var learnSet = zh ? learnZh : learnEn;
            Texture2D tex = null; bool learned = false;
            bool lost = headset && g.HandsLostFor > 2.5f && (g.Now == WarGame.Phase.Deploy || g.Now == WarGame.Phase.Fight);
            if (lost) tex = Get(set, Hint.Hands);
            else if (learning.HasValue && Get(learnSet, learning.Value)) { tex = Get(learnSet, learning.Value); learned = true; }
            else if (cur.HasValue) tex = Get(set, cur.Value);
            bool paused = g.pause && g.pause.Open;
            // 战役布阵阶段已改用 DeployGrid 网格托盘并在顶栏显示实时落点指引，收起旧版“拖蓝旗”悬浮大条以免压住战场和文案冲突
            bool hideForGrid = g.Now == WarGame.Phase.Deploy && g.deployGrid && g.deployGrid.Showing && !lost;
            if (!tex || paused || hideForGrid || !holder || !eye) { if (tip.gameObject.activeSelf) tip.gameObject.SetActive(false); return; }
            if (!tip.gameObject.activeSelf) tip.gameObject.SetActive(true);
            float tipH = tipWidth / UiAspect.Of(tex, 5f);
            tipFollow.below = ViewClear.Below(eye, tipFollow.distance, tipWidth * 0.5f, tipH * 0.5f, 0.2f, 0.1f);
            tipFollow.Tick(holder, eye, false, Time.deltaTime);
            float k = learned ? Mathf.Clamp01((Time.time - learnT) / 0.25f) : Mathf.Clamp01((Time.time - curT) / 0.3f);
            float pop = learned ? Mathf.Sin(Mathf.Clamp01((Time.time - learnT) / 0.35f) * Mathf.PI) * 0.06f : 0f;
            tip.transform.localScale = new Vector3(tipWidth, tipH, 1f) * (1f + pop);
            var c = learned ? new Color(1f, 0.92f, 0.7f, k) : new Color(1f, 1f, 1f, k);
            tip.GetPropertyBlock(mpb); mpb.SetTexture(MapId, tex); mpb.SetColor(ColorId, c); tip.SetPropertyBlock(mpb);
            if (learned && Time.time - learnT < Time.deltaTime * 1.5f && g.sound) g.sound.Cue("stamp");
        }

        static Texture2D Get(Texture2D[] set, Hint h) => set != null && (int)h < set.Length ? set[(int)h] : null;
    }
}
