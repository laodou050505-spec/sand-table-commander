using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using WarTable.XR;
using WarTable;

namespace WarTable.Game
{
    /// <summary>
    /// 结算（11-03 用户：结算显示人数；所有字都要有 UI 载体）。打完一局立在玩家眼前、略高于沙盘，风格同封面：
    /// - 书法大字“胜 / 败”（骨白 + 朱红错位重影，压在一泼朱砂上），从眼前砸下；
    /// - 星级：三颗朱印圆章，挣到的依次盖下，没挣到的是暗印；
    /// - 人数：王国旗 + “存活 / 出战”，氏族旗 + “击溃 / 敌军总数”，数字压在墨笔刷上、从 0 数上去（不写“存活”“击溃”字样，旗色说明是谁）；
    /// - 菜单“再战 / 回营”，和封面一样每项一道墨笔刷底，看着亮起白笔刷，捏一下生效（编辑器里鼠标点，Enter = 再战，Esc = 回营）。
    /// 热区同封面：只认字的矩形（项本地 xy 平面），视线和平面求交。
    /// </summary>
    public class ResultBoard : MonoBehaviour
    {
        public enum Action { Again, Camp }

        [System.Serializable]
        public class Item
        {
            public Action action;
            public Transform root;
            public Rect hit;
            public Renderer highlight;
            public GameObject zh, en;
            /// <summary>另一套字（11-20 战役打赢后“回营”换成“继续进军”）；没有就一直用 zh / en。</summary>
            public GameObject zhAlt, enAlt;
            public Renderer[] texts;
            [HideInInspector] public float hover; [HideInInspector] public Vector3 rest, restScale;
        }

        /// <summary>一个数字位：0–9 和“/”各一个子物体（搭建时摆好），运行时只开一个。</summary>
        [System.Serializable]
        public class Slot { public GameObject[] glyphs; }

        [System.Serializable]
        public class Number
        {
            public Slot[] slots;
            /// <summary>每个字形的宽（项本地米，0–9、/）。</summary>
            public float[] widths;
            public Transform root;
        }

        public Item[] items;
        /// <summary>大字四个变体（胜 / VICTORY / 败 / DEFEAT），骨白放在 bigChar 下、朱红重影放在 bigGhost 下，顺序相同。</summary>
        public GameObject[] bigs, ghosts;
        public Transform bigChar, bigGhost;
        public Renderer splash;
        /// <summary>斜贴的纸条：胜 / 败各一条（花体拉丁文），只开一条。</summary>
        public GameObject stripWin, stripLose;
        /// <summary>入场时从左往右“铺”出来的几层纸（羊皮纸、藏青纸、纸条…）和各自开始的时刻（秒）。</summary>
        public Renderer[] wipes; public float[] wipeAt;
        [Tooltip("人数的数字之间的空隙（米）")] public float digitGap = 0.004f;
        public Renderer[] stars;
        public Number ours, theirs;
        public MRInput mr;
        public Transform editorEye;
        public GameAudio sound;
        int lastHover = -1;
        int lastTouch = -1; bool[] stamped = new bool[3];
        public float distance = 0.5f, below = 0.04f;   // 11-07：拉近到伸手能点到（再战 / 回营可以直接用手指点）
        [Tooltip("沙盘根节点（WarGame 打完一局时填）：结算板的下沿抬到沙盘轮廓之上，不和沙盘叠在一起")]
        public Transform board;
        float liftCheckT = -9f;

        public event System.Action<Action> OnPick;
        readonly LazyFollow follow = new() { yTol = 0.04f };

        float t0, press = -1f; int pressed = -1; bool wasPinch, continueOnly;
        int survivors, total, routed, foeTotal, starsWon;
        Vector3 charRest, ghostRest;
        MaterialPropertyBlock mpb;
        static readonly int RevealId = Shader.PropertyToID("_Reveal"), ColorId = Shader.PropertyToID("_BaseColor");
        static readonly Color TextIdle = new(0.9f, 0.86f, 0.78f), TextHot = new(0.07f, 0.06f, 0.055f),
                              StarOn = new(1f, 0.96f, 0.93f, 0.95f), StarOff = new(0.32f, 0.28f, 0.27f, 0.55f);
        const float CharAt = 0.1f, CharDur = 0.35f, StarAt = 0.55f, StarGap = 0.22f, NumAt = 0.5f, NumDur = 0.9f, MenuAt = 1.3f, MenuGap = 0.12f;

        float T => Time.time - t0;

        void Awake()
        {
            mpb = new MaterialPropertyBlock();
            if (bigChar) charRest = bigChar.localPosition;
            if (bigGhost) ghostRest = bigGhost.localPosition;
            foreach (var it in items) if (it.root) { it.rest = it.root.localPosition; it.restScale = it.root.localScale; }
        }

        Transform mobaSummaryGo;
        Text mobaSummaryText;
        string mobaSummaryStr = "";

        public void SetCampaignReport(Campaign.CampaignRules.Outcome outcome, Campaign.RunState run)
        {
            EnsureMobaSummaryUI();
            mobaSummaryGo.gameObject.SetActive(true);
            bool zh = Loc.Current == Loc.Lang.Zh;
            if (!outcome.won)
            {
                mobaSummaryText.text = zh ? "本次失败不扣兵力和星晶\n再战可重新布阵，回营可调整出征人数"
                    : "No troops or crystals lost\nRetry to redeploy or return to change your roster";
                return;
            }
            int resting = run.Total(run.wounded);
            mobaSummaryText.text = zh
                ? $"<color=#ffd687>星晶 +{outcome.crystals}    ·    累计荣誉 {run.honor}</color>\n阵亡 {outcome.dead}    ·    养伤 {resting}    ·    可出征 {run.Total(run.roster)}"
                : $"<color=#ffd687>Crystals +{outcome.crystals}    ·    Total honor {run.honor}</color>\nLost {outcome.dead}    ·    Recovering {resting}    ·    Ready {run.Total(run.roster)}";
        }

        /// <summary>设置 MOBA 模式专属战绩总结（在下沿展示守塔/破塔/断巨神/耗时）。</summary>
        public void SetMobaSummary(int keptTowers, int totalTowers, int brokenTowers, int foeTowers, int bossInterrupts, float fightSec)
        {
            bool zh = Loc.Current == Loc.Lang.Zh;
            int sec = Mathf.Max(0, Mathf.RoundToInt(fightSec));
            mobaSummaryStr = zh
                ? $"守塔 {keptTowers}/{totalTowers}  ·  破塔 {brokenTowers}/{foeTowers}  ·  断巨神 {bossInterrupts} 次  ·  耗时 {sec / 60:00}:{sec % 60:00}"
                : $"Kept {keptTowers}/{totalTowers}  ·  Broken {brokenTowers}/{foeTowers}  ·  Boss Stun {bossInterrupts}  ·  {sec / 60:00}:{sec % 60:00}";
            EnsureMobaSummaryUI();
            if (mobaSummaryGo) mobaSummaryGo.gameObject.SetActive(true);
            if (mobaSummaryText) mobaSummaryText.text = mobaSummaryStr;
        }

        void EnsureMobaSummaryUI()
        {
            if (mobaSummaryGo) return;
            var go = new GameObject("MobaSummaryBar");
            go.transform.SetParent(transform, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 65;
            var rt = go.GetComponent<RectTransform>();
            // 12-18：放大 MOBA 战后 3 行复盘卡并提大字号与行距，头显下清晰易读
            rt.sizeDelta = new Vector2(960f, 158f);
            rt.localPosition = new Vector3(0f, -0.244f, 0.012f);
            rt.localRotation = Quaternion.Euler(0f, 180f, 0f);
            rt.localScale = Vector3.one * 0.00054f;

            var uiMat = BattleHUD.CreateUIMaterial(false);
            var uiFont = BattleHUD.LoadUIFont();

            var borderGo = new GameObject("Border");
            var brt = borderGo.AddComponent<RectTransform>();
            brt.SetParent(rt, false);
            brt.sizeDelta = new Vector2(960f, 158f);
            var bImg = borderGo.AddComponent<Image>();
            bImg.color = new Color(0.89f, 0.74f, 0.44f, 0.96f);
            bImg.material = uiMat;
            bImg.raycastTarget = false;

            var bgGo = new GameObject("Bg");
            var bgrt = bgGo.AddComponent<RectTransform>();
            bgrt.SetParent(rt, false);
            bgrt.sizeDelta = new Vector2(950f, 148f);
            var bgImg = bgGo.AddComponent<Image>();
            bgImg.color = new Color(0.06f, 0.088f, 0.155f, 0.96f);
            bgImg.material = uiMat;
            bgImg.raycastTarget = false;

            var txtGo = new GameObject("Text");
            var trt = txtGo.AddComponent<RectTransform>();
            trt.SetParent(rt, false);
            trt.sizeDelta = new Vector2(916f, 134f);
            var txt = txtGo.AddComponent<Text>();
            txt.font = uiFont;
            txt.fontSize = 27;
            txt.lineSpacing = 1.24f;
            txt.supportRichText = true;
            txt.color = new Color(0.97f, 0.94f, 0.86f, 1f);
            txt.alignment = TextAnchor.MiddleCenter;
            txt.material = uiMat;
            txt.raycastTarget = false;
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 20;
            txt.resizeTextMaxSize = 28;

            mobaSummaryGo = go.transform;
            mobaSummaryText = txt;
        }

        /// <summary>基于 MobaState 双边账本生成 3 行轻 RTS 排位战后复盘卡（评级 + 经济/科技/占点/战魂币明细 + 一句话复盘建议）。</summary>
        public void SetMobaReport(WarTable.Sim.MobaState moba, bool won, float fightSec, int soulCoinsEarned = 0)
        {
            if (moba == null) return;
            int keptTowers = moba.AliveTowers(0);
            int brokenTowers = moba.DestroyedTowers(1);
            int bossInterrupts = moba.TeamStats != null && moba.TeamStats.Length > 0 ? moba.TeamStats[0].ColossusInterrupts : 0;
            var s0 = moba.TeamStats != null && moba.TeamStats.Length > 0 ? moba.TeamStats[0] : null;
            var s1 = moba.TeamStats != null && moba.TeamStats.Length > 1 ? moba.TeamStats[1] : null;
            var eco0 = moba.Economy != null && moba.Economy.Length > 0 ? moba.Economy[0] : null;
            EnsureMobaSummaryUI();
            if (mobaSummaryGo) mobaSummaryGo.gameObject.SetActive(true);
            if (!mobaSummaryText) return;

            int sec = Mathf.Max(0, Mathf.FloorToInt(fightSec));
            bool zh = Loc.Current == Loc.Lang.Zh;
            int tier0 = Mathf.Max(s0?.TechTierReached ?? 1, eco0?.TechTier ?? 1);
            int totalMyTowers = Mathf.Max(1, moba.TotalTowers(0));
            int totalFoeTowers = Mathf.Max(1, moba.TotalTowers(1));
            string rank;
            if (won)
                rank = (keptTowers >= totalMyTowers && (bossInterrupts >= 1 || fightSec <= 600f)) ? "S+"
                     : (keptTowers >= totalMyTowers || (keptTowers >= Mathf.Max(1, totalMyTowers - 1) && (bossInterrupts >= 1 || tier0 >= 3))) ? "S"
                     : keptTowers >= 1 ? "A" : "B";
            else
                rank = (brokenTowers >= 1 || bossInterrupts >= 1) ? "B" : "C";

            int k0 = s0?.Kills ?? 0, k1 = s1?.Kills ?? 0;
            int cp0 = s0?.CapturePointsTaken ?? 0, cp1 = s1?.CapturePointsTaken ?? 0;
            int trained0 = s0?.UnitsTrained ?? eco0?.UnitsTrained ?? 0;
            int earned0 = Mathf.RoundToInt((float)(s0?.GoldEarned ?? eco0?.TotalGoldEarned ?? 0.0));
            int u0 = s0?.UltimatesCast ?? 0;

            string l1 = zh
                ? $"<color=#ffd65a><b>战局评级 [{rank}]</b></color> · 守塔 {keptTowers}/{totalMyTowers} · 破塔 {brokenTowers}/{totalFoeTowers} · 科技 T{tier0} · 断巨神 {bossInterrupts}次 · {sec / 60:00}:{sec % 60:00}"
                : $"<color=#ffd65a><b>RANK [{rank}]</b></color> · Kept {keptTowers}/{totalMyTowers} · Broken {brokenTowers}/{totalFoeTowers} · Tech T{tier0} · Stun {bossInterrupts} · {sec / 60:00}:{sec % 60:00}";
            string coinTag = soulCoinsEarned > 0 ? (zh ? $" ｜ 战魂币 <color=#ffd65a>+{soulCoinsEarned}</color>" : $" | Coins +{soulCoinsEarned}") : "";
            string l2 = zh
                ? $"击杀 蓝{k0} vs 红{k1} ｜ 夺据点 {cp0}:{cp1} ｜ 自主造兵 {trained0}次 ｜ 累计军费 {earned0} ｜ 天剑 {u0}次{coinTag}"
                : $"Kills {k0}:{k1} | Captures {cp0}:{cp1} | Trained {trained0} | Gold {earned0} | Skyblade {u0}{coinTag}";

            string l3;
            bool xr = KeyHint.Hidden || (mr && mr.Active);
            if (zh)
            {
                if (won && tier0 >= 3 && bossInterrupts > 0)
                    l3 = "<color=#7be8ff>高光复盘：三阶重装成型兼顾天剑打断巨神，运营与微操俱佳！</color>";
                else if (won && cp0 >= cp1 + 2)
                    l3 = "<color=#7be8ff>高光复盘：三据点视野与经济滚起优势，兵种克制平推破堡！</color>";
                else if (won)
                    l3 = "<color=#7be8ff>高光复盘：控雾伏击与精准拆塔解除敌堡护盾，果断锁定胜局！</color>";
                else if (tier0 < 2 && fightSec >= 150f)
                    l3 = xr
                        ? "<color=#ffae70>复盘建议：中期留意拍中台右翼升本至 T2/T3，解锁重锤重骑与重弩！</color>"
                        : "<color=#ffae70>复盘建议：中期留意用 [E] 或中台右翼升本至 T2/T3 解锁重锤重骑与重弩！</color>";
                else if (cp0 == 0)
                    l3 = "<color=#ffae70>复盘建议：开局派高机动奇兵探散迷雾并抢占圣泉/矿脉/伐木场提升军费！</color>";
                else if (bossInterrupts == 0 && fightSec >= 130f)
                    l3 = xr
                        ? "<color=#ffae70>复盘建议：留意巨神觉醒红圈，满100功用中台天剑打断返+40功+80金！</color>"
                        : "<color=#ffae70>复盘建议：留意巨神觉醒核心/红圈，满100功留天剑[G]打断返+40功+80金！</color>";
                else
                    l3 = xr
                        ? "<color=#ffae70>复盘建议：入草自动[潜]伏后可拍中台左翼切主动包抄，避免低人口孤军冲塔。</color>"
                        : "<color=#ffae70>复盘建议：入草自动[潜]伏后可按[H]切主动包抄，避免盲目在低人口时孤军冲塔。</color>";
            }
            else
            {
                l3 = won
                    ? "<color=#7be8ff>Highlight: Superior economy, scouting, and decisive lane siege won the match!</color>"
                    : (xr
                        ? "<color=#ffae70>Tip: Capture resource points, upgrade Tech on center-right & train troops on right pod!</color>"
                        : "<color=#ffae70>Tip: Capture resource points, upgrade Tech [E], toggle Stances [H] & train troops!</color>");
            }

            mobaSummaryText.text = KeyHint.Strip($"{l1}\n{l2}\n{l3}");
        }

        /// <summary>打完一局：摆到玩家眼前，播入场。</summary>
        public void Show(bool won, int stars, int survivors, int total, int routed, int foeTotal, bool alt = false)
        {
            continueOnly = alt;
            if (mobaSummaryGo) mobaSummaryGo.gameObject.SetActive(false);
            this.survivors = survivors; this.total = total; this.routed = routed; this.foeTotal = foeTotal; starsWon = stars;
            gameObject.SetActive(true);
            bool zh = Loc.Current == Loc.Lang.Zh;
            int pick = (won ? 0 : 2) + (zh ? 0 : 1);
            for (int i = 0; i < bigs.Length; i++) { if (bigs[i]) bigs[i].SetActive(i == pick); if (ghosts[i]) ghosts[i].SetActive(i == pick); }
            foreach (var it in items)
            {
                if (it.root) it.root.gameObject.SetActive(!alt || it.action != Action.Again);
                bool useAlt = alt && it.zhAlt && it.enAlt;
                if (it.zh) it.zh.SetActive(zh && !useAlt); if (it.en) it.en.SetActive(!zh && !useAlt);
                if (it.zhAlt) it.zhAlt.SetActive(zh && useAlt); if (it.enAlt) it.enAlt.SetActive(!zh && useAlt);
            }
            if (stripWin) stripWin.SetActive(won); if (stripLose) stripLose.SetActive(!won);
            Place();
            t0 = Time.time; press = -1f; pressed = -1; wasPinch = true; lastHover = -1; stamped = new bool[3];   // 刚松手的那下捏不算
            if (sound) sound.Cue("page");   // 几层纸铺出来：一声翻纸
            Update();
        }

        readonly System.Collections.Generic.List<Ray> rays = new();
        public void Hide() => gameObject.SetActive(false);

        Transform Eye => mr && mr.Active ? mr.cam.transform : (FlyCam.On && FlyCam.Cam ? FlyCam.Cam.transform : editorEye);

        void Place()
        {
            follow.distance = distance; follow.below = Below(); follow.Reset(); liftCheckT = Time.time;
            follow.Tick(transform, Eye, false, 0f);
        }

        /// <summary>
        /// 11-08 用户：结算不要再和沙盘叠在一起。从眼睛看过去，沿面板方向采样沙盘（含旗牌顶的高度）最高的仰角，
        /// 面板下沿再高出 3°——视线里面板和沙盘上下分开、互不遮挡。面板最低不低于原来的 below，最高到眼睛上方 12 cm（手还够得着点）。
        /// </summary>
        float Below()
        {
            var eye = Eye;
            if (!eye) return below;
            if (!(mr && mr.Active) && FlyCam.On)
                return ViewClear.DesktopCenterBelow(eye, distance, 0.045f);
            float halfH = 0.12f, halfW = 0.15f;
            var rs = GetComponentsInChildren<Renderer>(true);
            if (rs.Length > 0)
            {
                var inv = transform.worldToLocalMatrix; Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
                foreach (var r in rs)
                {
                    var b = r.bounds;
                    for (int c = 0; c < 8; c++)
                    {
                        var p = inv.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1)));
                        lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                    }
                }
                var sc = transform.lossyScale;
                halfH = Mathf.Clamp((hi.y - lo.y) * 0.5f * sc.y, 0.05f, 0.4f); halfW = Mathf.Clamp((hi.x - lo.x) * 0.5f * sc.x, 0.05f, 0.5f);
            }
            if (board) ViewClear.Board = board;
            return ViewClear.Below(eye, distance, halfW, halfH, below);
        }

        void Update()
        {
            if (mpb == null) Awake();
            float x = T, dt = Time.deltaTime;
            if (Time.time - liftCheckT > 0.5f) { liftCheckT = Time.time; follow.below = Below(); }   // 玩家站起 / 坐下、走动：跟着重算
            follow.Tick(transform, Eye, press >= 0f || lastHover >= 0, dt);

            // 大字：从 2.2 倍、前冲 6 cm 砸下；重影慢 0.05 s
            Slam(bigChar, charRest, x - CharAt, 2.2f);
            Slam(bigGhost, ghostRest, x - CharAt - 0.05f, 2.6f);
            if (splash)
            {
                splash.GetPropertyBlock(mpb); mpb.SetFloat(RevealId, OutCubic(Mathf.Clamp01((x - 0.02f) / 0.4f))); splash.SetPropertyBlock(mpb);
            }
            // 几层纸依次从左往右铺出来（凡事要有过程：不是整块板子凭空出现）
            for (int i = 0; wipes != null && i < wipes.Length; i++)
            {
                var w = wipes[i]; if (!w) continue;
                w.GetPropertyBlock(mpb); mpb.SetFloat(RevealId, OutCubic(Mathf.Clamp01((x - (wipeAt != null && i < wipeAt.Length ? wipeAt[i] : 0f)) / 0.32f))); w.SetPropertyBlock(mpb);
            }
            // 星：依次盖下（挣到的亮、没挣到的暗）
            for (int i = 0; stars != null && i < stars.Length; i++)
            {
                var s = stars[i]; if (!s) continue;
                float k = Mathf.Clamp01((x - StarAt - StarGap * i) / 0.2f);
                s.gameObject.SetActive(k > 0f);
                if (k >= 0.5f && !stamped[i]) { stamped[i] = true; if (sound && i < starsWon) sound.Cue("stamp"); }
                s.transform.localScale = Vector3.one * Mathf.LerpUnclamped(2.2f, 1f, OutBack(k)) * StarSize;
                s.GetPropertyBlock(mpb); mpb.SetColor(ColorId, i < starsWon ? StarOn : StarOff); s.SetPropertyBlock(mpb);
            }
            // 数字：从 0 数上去
            float n = OutCubic(Mathf.Clamp01((x - NumAt) / NumDur));
            SetNumber(ours, Mathf.RoundToInt(survivors * n), total, digitGap);
            SetNumber(theirs, Mathf.RoundToInt(routed * n), foeTotal, digitGap);

            // 菜单
            Ray? gaze = null; bool pinch = false;
            if (mr && mr.Active) { gaze = mr.Gaze; pinch = mr.Left.pinch || mr.Right.pinch; }
            else if (Mouse.current != null && FlyCam.View(Camera.main) is { } mCam)
            {
                gaze = mCam.ScreenPointToRay(Mouse.current.position.ReadValue());
                pinch = Mouse.current.leftButton.isPressed;
            }
            bool ready = x >= MenuAt + MenuGap * items.Length;
            int hover = -1;
            if (gaze.HasValue && ready && press < 0f)
            {
                // 11-16 用户：不要限定成眼睛必须盯着 → 手指着也行（头到指尖的连线），逐条试，第一条碰到的算数
                rays.Clear(); if (mr && mr.Active) mr.Pointers(rays); else rays.Add(gaze.Value);
                foreach (var ray in rays)
                {
                    float best = float.MaxValue;
                    for (int i = 0; i < items.Length; i++)
                        if (items[i].root.gameObject.activeSelf && Hit(items[i], ray, out float d) && d < best) { best = d; hover = i; }
                    if (hover >= 0) break;
                }
            }
            if (ready && press < 0f)
                for (int i = 0; i < items.Length; i++) if (items[i].root.gameObject.activeSelf && WarTable.XR.Poke.Near(items[i].root, items[i].hit, mr)) { hover = i; break; }
            bool tap = mr && mr.Active ? mr.PinchDown : pinch && !wasPinch;
            wasPinch = pinch;
            if (tap && !ready) t0 = Time.time - 10f;   // 入场中捏一下 = 跳过
            else if (tap && hover >= 0) { pressed = hover; press = 0f; if (sound) sound.Cue("press"); }
            // 食指直接点（11-06 用户：手够得着的键直接用手点）
            int touch = -1;
            if (ready && press < 0f)
                for (int i = 0; i < items.Length; i++) if (items[i].root.gameObject.activeSelf && WarTable.XR.Poke.Touch(items[i].root, items[i].hit, mr)) { touch = i; break; }
            if (touch >= 0 && touch != lastTouch && press < 0f) { pressed = touch; press = 0f; if (sound) sound.Cue("press"); }
            lastTouch = touch;
            if (hover >= 0 && hover != lastHover && sound) sound.Cue("hover");
            lastHover = hover;
            if (ready && press < 0f && Keyboard.current != null)
            {
                bool enter = Keyboard.current.enterKey.wasPressedThisFrame;
                bool escape = Keyboard.current.escapeKey.wasPressedThisFrame;
                if (enter || escape)
                {
                    var action = continueOnly || escape ? Action.Camp : Action.Again;
                    pressed = System.Array.FindIndex(items, it => it.action == action && it.root && it.root.gameObject.activeSelf);
                    if (pressed >= 0) press = 0f;
                }
            }
            float down = 0f;
            if (press >= 0f)
            {
                press += dt;
                down = press < 0.1f ? press / 0.1f : Mathf.Max(0f, 1f - (press - 0.1f) / 0.15f);
                if (press >= 0.1f && press - dt < 0.1f) OnPick?.Invoke(items[pressed].action);
                if (press > 0.25f) { press = -1f; pressed = -1; }
            }
            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i]; if (!it.root) continue;
                if (continueOnly && it.action == Action.Again) continue;
                float k = Mathf.Clamp01((x - MenuAt - MenuGap * i) / 0.18f);
                it.root.gameObject.SetActive(k > 0f);
                it.root.localScale = it.restScale * Mathf.Max(0.001f, Mathf.SmoothStep(0f, 1f, k));
                it.hover = Mathf.MoveTowards(it.hover, i == hover ? 1f : 0f, dt / 0.16f);
                it.root.localPosition = it.rest + Vector3.forward * (0.003f * it.hover - 0.002f * (i == pressed ? down : 0f));   // 11-17：界面压成一个平面后，悬停只微微抬 3 mm
                if (it.highlight) { it.highlight.GetPropertyBlock(mpb); mpb.SetFloat(RevealId, OutCubic(it.hover)); it.highlight.SetPropertyBlock(mpb); }
                var col = Color.Lerp(TextIdle, TextHot, Mathf.Clamp01(it.hover * 1.6f - 0.3f));
                if (it.texts != null) foreach (var r in it.texts) if (r) { r.GetPropertyBlock(mpb); mpb.SetColor(ColorId, col); r.SetPropertyBlock(mpb); }
            }
        }

        public float StarSize = 0.04f;

        /// <summary>按“a/b”摆数字：从左往右（项本地 −x = 玩家右手边），右端对齐不变动，数到多少位就开多少位。</summary>
        static void SetNumber(Number num, int a, int b, float gap)
        {
            if (num == null || num.slots == null) return;
            string s = a + "/" + b;
            float x = 0f;
            for (int i = 0; i < num.slots.Length; i++)
            {
                var g = num.slots[i].glyphs;
                int idx = i < s.Length ? (s[i] == '/' ? 10 : s[i] - '0') : -1;
                for (int k = 0; k < g.Length; k++) if (g[k]) g[k].SetActive(k == idx);
                if (idx < 0) continue;
                float w = num.widths[idx];
                g[idx].transform.localPosition = new Vector3(x - w * 0.5f, 0f, 0f);
                x -= w + gap;
            }
        }

        static bool Hit(Item it, Ray r, out float d)
        {
            d = 0f; var t = it.root;
            if (!t || !t.gameObject.activeInHierarchy) return false;
            Vector3 o = t.InverseTransformPoint(r.origin), v = t.InverseTransformVector(r.direction);
            if (Mathf.Abs(v.z) < 1e-5f) return false;
            float k = -o.z / v.z;
            if (k <= 0f) return false;
            var p = o + v * k;
            d = Vector3.Distance(r.origin, t.TransformPoint(p));
            return it.hit.Contains(new Vector2(p.x, p.y));
        }

        static void Slam(Transform t, Vector3 rest, float x, float s0)
        {
            if (!t) return;
            float k = Mathf.Clamp01(x / CharDur), e = OutBack(k);
            t.gameObject.SetActive(x > 0f);
            t.localScale = Vector3.one * Mathf.LerpUnclamped(s0, 1f, e);
            t.localPosition = rest + Vector3.forward * (0.06f * (1f - Mathf.Clamp01(e)));
        }

        static float OutBack(float x) { const float c = 2.2f; x -= 1f; return 1f + (c + 1f) * x * x * x + c * x * x; }
        static float OutCubic(float x) { x = 1f - x; return 1f - x * x * x; }

        /// <summary>编辑器验收：直接点某一项（再战 / 回营）。</summary>
        public void PickForTest(Action a) => OnPick?.Invoke(a);

        /// <summary>编辑器验收：把入场摆到第 t 秒。</summary>
        public void Pose(float t) { t0 = Time.time - t; Update(); }
    }
}
