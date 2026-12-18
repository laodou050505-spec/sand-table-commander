using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 状态栏和木框圆章共用暂停菜单：继续 / 指挥方式（自动作战 ⇄ 亲自指挥）/ 返回主菜单 / 退出游戏。退出游戏需要二次确认，菜单里只有这一个退出。
    /// 暂停键 / 菜单正在被看着或被捏住时，这一捏不传给战场（不会误选部队、误划线）。编辑器里 Esc = 暂停 / 继续。
    /// </summary>
    [DefaultExecutionOrder(-50)] // MRInput 之后、地图和战场之前消费点击
    public class PauseMenu : MonoBehaviour
    {
        /// <summary>12-15：加「指挥方式」和「退出游戏」；12-18 末尾追加「重新定位」「战速」，不改变既有枚举值。</summary>
        public enum Action { Resume, Camp, Mode, Quit, Replace, Speed }
        public RectTransform HudButton { get; set; }
        public bool HudHot { get; private set; }
        public RectTransform LanButton { get; set; }
        public bool LanHot { get; private set; }
        public event System.Action OnLanTap;
        public bool ConfirmingQuit { get; private set; }

        [System.Serializable]
        public class Item
        {
            public Action action;
            public Transform root;
            public Rect hit;
            public Renderer highlight;
            public GameObject zh, en;
            [Tooltip("第二套字（指挥方式：手动时显示「自动作战」）")] public GameObject zhAlt, enAlt;
            public Renderer[] texts;
            [System.NonSerialized] public Text label;
            [HideInInspector] public float hover;
            [HideInInspector] public Vector3 rest;
        }

        public Item[] items;
        public Transform button, panel;
        public Renderer buttonRenderer;
        public MRInput mr;
        public Transform editorEye;
        public GameAudio sound;
        [Tooltip("暂停键大小（贴在沙盘木框上）")] public float btnSize = 0.045f;
        public Transform board;

        /// <summary>这一项是否显示第二套字（WarGame 设置：手动指挥时「指挥方式」写「自动作战」）。</summary>
        public System.Func<Action, bool> UseAlt;
        /// <summary>按当前玩法阶段过滤是否显示某项票根（如战役地图/联机隐藏战速与指挥方式）。</summary>
        public System.Func<Action, bool> ShowItem;
        /// <summary>继续、切换指挥方式、返回主菜单或确认退出。</summary>
        public event System.Action<Action> OnPick;
        /// <summary>打开 / 关上暂停菜单（WarGame 据此暂停战场）。</summary>
        public event System.Action<bool> OnToggle;
        /// <summary>拦截 Esc 键（返回 true 表示已被其他交互状态消费，不打开暂停菜单）。</summary>
        public System.Func<bool> OnEscapeOverride;

        /// <summary>摆放、地图、布阵及交战期间可用。</summary>
        public bool Available;
        public bool Open { get; private set; }
        /// <summary>这一帧的捏合归暂停键 / 菜单（WarGame 不把它交给战场）。</summary>
        public bool Captures => Available && (Open || btnHover || LanHot || owned);

        // 11-07 用户：暂停可以“点一下”也可以“看着捏一下” → 菜单拉近到伸手就能点到（0.45 m）、略低于视线，两种方式都舒服
        readonly LazyFollow follow = new() { distance = 0.45f, below = 0.12f, angle = 25f, yTol = 0.04f };   // 视线正前方（教学提示条在它下方 0.2 m，暂停时提示条隐藏）
        bool btnHover, owned, wasPinch, btnPlaced, btnTouchWas;
        int lastTouch = -1;
        float btnAwayT = 9f, toggleT = -9f;
        int lastHover = -1, pressed = -1; float press = -1f, btnHot;
        MaterialPropertyBlock mpb;
        static readonly int RevealId = Shader.PropertyToID("_Reveal"), ColorId = Shader.PropertyToID("_BaseColor");
        static readonly Color TextIdle = new(0.9f, 0.86f, 0.78f), TextHot = new(0.07f, 0.06f, 0.055f);

        void Awake()
        {
            mpb = new MaterialPropertyBlock();
            BuildExitOptions();
            foreach (var it in items) if (it.root) it.rest = it.root.localPosition;
            if (panel) panel.gameObject.SetActive(false);
            if (button) button.gameObject.SetActive(false);
        }

        GameObject stripOrig, zhTitlePlate;
        Text zhTitleText;
        Material pauseUiMat;
        readonly System.Collections.Generic.List<Material> ownedMats = new();

        void OnDestroy()
        {
            foreach (var m in ownedMats) if (m) Destroy(m);
            ownedMats.Clear();
            if (pauseUiMat) { Destroy(pauseUiMat); pauseUiMat = null; }
        }

        /// <summary>获取暂停菜单专属最顶层 UI 材质（Queue=3260 + ZTest Always），确保暂停文字永远覆盖全场景所有 3D 物件与卡片。</summary>
        Material PauseUiMat()
        {
            if (pauseUiMat) return pauseUiMat;
            pauseUiMat = new Material(BattleHUD.CreateUIMaterial(true)) { name = "M_PauseUI_Top", renderQueue = 3260 };
            if (pauseUiMat.HasProperty("_ZTest"))
                pauseUiMat.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
            return pauseUiMat;
        }

        /// <summary>将暂停面板全部纸张、月轮与票根渲染队列整体抬升至 3200+ 并开启 ZTest Always，彻底杜绝背后战役卡片或半透明特效穿透到暂停菜单前方。</summary>
        void ElevatePanelRenderOrder()
        {
            if (!panel) return;
            var map = new System.Collections.Generic.Dictionary<Material, Material>();
            foreach (var r in panel.GetComponentsInChildren<Renderer>(true))
            {
                if (!r || !r.sharedMaterial) continue;
                var src = r.sharedMaterial;
                if (!map.TryGetValue(src, out var dst))
                {
                    dst = new Material(src) { name = src.name + "_PauseTop" };
                    int q = src.renderQueue;
                    dst.renderQueue = q < 3200 ? (q >= 3000 ? 3200 + (q - 3000) : 3200) : q;
                    if (dst.HasProperty("_ZTest"))
                        dst.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
                    map[src] = dst;
                    ownedMats.Add(dst);
                }
                r.sharedMaterial = dst;
            }
        }

        // 复用场景生成器的票根，已有场景和打包时重建的场景均生效。
        void BuildExitOptions()
        {
            if (items == null || System.Array.Exists(items, i => i.label)) return;
            var campTpl = System.Array.Find(items, i => i.action == Action.Camp);
            void EnsureClone(Action act, string goName)
            {
                if (System.Array.Exists(items, i => i.action == act) || campTpl == null || !campTpl.root || !campTpl.highlight) return;
                var copy = Instantiate(campTpl.root, panel, false);
                copy.name = goName;
                var it = new Item
                {
                    root = copy,
                    action = act,
                    hit = campTpl.hit,
                    highlight = copy.GetChild(campTpl.highlight.transform.GetSiblingIndex()).GetComponent<Renderer>()
                };
                foreach (var word in new[] { campTpl.zh, campTpl.en, campTpl.zhAlt, campTpl.enAlt })
                    if (word) copy.GetChild(word.transform.GetSiblingIndex()).gameObject.SetActive(false);
                System.Array.Resize(ref items, items.Length + 1);
                items[^1] = it;
            }
            EnsureClone(Action.Quit, "Item_Quit");
            EnsureClone(Action.Speed, "Item_Speed");
            EnsureClone(Action.Replace, "Item_Replace");

            // 重排 6 张票根：垂直等距且上下留出呼吸缝隙，杜绝 VR 射线因压边误触退出
            Action[] order = { Action.Resume, Action.Mode, Action.Speed, Action.Replace, Action.Camp, Action.Quit };
            float[] tilts = { 0.8f, -0.7f, 0.6f, -0.6f, 0.8f, -0.8f };
            const float yTop = -0.008f, yStep = 0.050f;
            for (int idx = 0; idx < order.Length; idx++)
            {
                var it = System.Array.Find(items, x => x.action == order[idx]);
                if (it == null || !it.root) continue;
                it.root.localPosition = new Vector3(0.002f * ((idx % 2 == 0) ? 1 : -1), yTop - idx * yStep, 0.0012f + idx * 0.0002f);
                it.root.localRotation = Quaternion.Euler(0f, 0f, tilts[idx]);
                it.root.localScale = new Vector3(0.90f, 0.78f, 0.25f);
            }

            // 适度向下延展背景暗蓝卡片与底部羊皮纸，完整承托 6 枚零重叠按钮
            if (panel)
            {
                var pCard = panel.Find("P_Card");
                if (pCard)
                {
                    pCard.localPosition = new Vector3(0.006f, -0.118f, -0.0019f);
                    pCard.localScale = new Vector3(0.344f, 0.435f, 1f);
                }
                var pPaper = panel.Find("P_Paper");
                if (pPaper)
                {
                    pPaper.localPosition = new Vector3(-0.042f, -0.148f, -0.0024f);
                    pPaper.localScale = new Vector3(0.327f, 0.450f, 1f);
                }
                var pMoon = panel.Find("P_Moon");
                if (pMoon) pMoon.localPosition = new Vector3(0.088f, 0.105f, -0.0012f);

                // 本地化标题纸带：中文模式下替换硬编码英文花体 Intermission 为「暂 停」
                var pStrip = panel.Find("P_Strip");
                if (pStrip)
                {
                    stripOrig = pStrip.gameObject;
                    var go = new GameObject("ZhTitlePlate", typeof(RectTransform), typeof(Canvas));
                    go.transform.SetParent(panel, false);
                    var rt = (RectTransform)go.transform;
                    rt.localPosition = new Vector3(-0.020f, 0.052f, 0.0006f);
                    rt.localRotation = Quaternion.Euler(0f, 180f, -1.8f);
                    rt.localScale = Vector3.one * 0.00046f;
                    rt.sizeDelta = new Vector2(420f, 118f);
                    var cv = go.GetComponent<Canvas>();
                    cv.renderMode = RenderMode.WorldSpace;
                    cv.sortingOrder = 122;

                    var uiMat = PauseUiMat();
                    var uiFont = BattleHUD.LoadUIFont();

                    var bd = new GameObject("Border");
                    var brt = bd.AddComponent<RectTransform>(); brt.SetParent(rt, false); brt.sizeDelta = new Vector2(420f, 118f);
                    var bImg = bd.AddComponent<Image>(); bImg.color = new Color(0.76f, 0.62f, 0.34f, 0.96f); bImg.material = uiMat; bImg.raycastTarget = false;

                    var bg = new GameObject("Bg");
                    var bgrt = bg.AddComponent<RectTransform>(); bgrt.SetParent(rt, false); bgrt.sizeDelta = new Vector2(408f, 106f);
                    var bgImg = bg.AddComponent<Image>(); bgImg.color = new Color(0.93f, 0.90f, 0.82f, 1f); bgImg.material = uiMat; bgImg.raycastTarget = false;

                    var tg = new GameObject("TitleTxt");
                    var trt = tg.AddComponent<RectTransform>(); trt.SetParent(rt, false); trt.sizeDelta = new Vector2(390f, 96f);
                    var t = tg.AddComponent<Text>();
                    t.font = uiFont; t.fontSize = 62; t.fontStyle = FontStyle.Bold;
                    t.alignment = TextAnchor.MiddleCenter; t.color = new Color(0.09f, 0.11f, 0.18f, 1f);
                    t.material = uiMat; t.raycastTarget = false;
                    zhTitleText = t;
                    zhTitlePlate = go;
                }
            }

            foreach (var it in items)
            {
                foreach (var word in new[] { it.zh, it.en, it.zhAlt, it.enAlt }) if (word) word.SetActive(false);
                var go = new GameObject("Label", typeof(RectTransform), typeof(Canvas), typeof(Text));
                var rect = (RectTransform)go.transform;
                rect.SetParent(it.root, false);
                rect.localPosition = new Vector3(0, it.hit.center.y, .004f);
                rect.localRotation = Quaternion.Euler(0, 180, 0);
                rect.localScale = Vector3.one * .00035f;
                rect.sizeDelta = new Vector2(360, 78);
                var canvas = go.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                canvas.sortingOrder = 120;
                var text = it.label = go.GetComponent<Text>();
                text.font = BattleHUD.LoadUIFont();
                text.material = PauseUiMat();
                text.alignment = TextAnchor.MiddleCenter;
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 24;
                text.resizeTextMaxSize = 48;
                text.fontSize = 48;
                text.raycastTarget = false;
            }
            ElevatePanelRenderOrder();
        }

        void SetConfirmation(bool confirm)
        {
            ConfirmingQuit = confirm;
            bool zh = Loc.Current == Loc.Lang.Zh;
            if (stripOrig) stripOrig.SetActive(!zh);
            if (zhTitlePlate) zhTitlePlate.SetActive(zh);
            if (zhTitleText) zhTitleText.text = confirm ? "确 认 退 出" : "暂   停";

            Action[] order = { Action.Resume, Action.Mode, Action.Speed, Action.Replace, Action.Camp, Action.Quit };
            var visible = new System.Collections.Generic.List<Item>(6);
            foreach (var act in order)
            {
                var it = System.Array.Find(items, x => x.action == act);
                if (it == null || !it.root) continue;
                it.hover = 0;
                bool on = confirm
                    ? (it.action == Action.Resume || it.action == Action.Camp)
                    : (ShowItem == null || ShowItem(it.action));
                it.root.gameObject.SetActive(on);
                if (it.label)
                {
                    it.label.text = LabelText(it.action);
                    it.label.color = TextIdle;
                }
                if (on) visible.Add(it);
            }
            // 按当前实际可见票根数量在暗蓝底卡内垂直等距居中排布（6 项覆盖 -0.008..-0.258，少项时柔和居中无空洞）
            int cnt = visible.Count;
            float step = cnt <= 4 ? 0.056f : 0.050f;
            float centerY = -0.133f;
            float yTop = centerY + (cnt - 1) * step * 0.5f;
            for (int i = 0; i < cnt; i++)
            {
                var it = visible[i];
                var pos = new Vector3(0.002f * ((i % 2 == 0) ? 1 : -1), yTop - i * step, 0.0012f + i * 0.0002f);
                it.rest = pos;
                it.root.localPosition = pos;
            }
        }

        string LabelText(Action action)
        {
            bool zh = Loc.Current == Loc.Lang.Zh, confirm = ConfirmingQuit;
            string[] spZh = { "慢速", "标准", "快速" };
            string[] spEn = { "SLOW", "NORMAL", "FAST" };
            return action switch
            {
                Action.Resume => confirm ? (zh ? "取消" : "CANCEL") : (zh ? "继续游戏" : "RESUME"),
                Action.Camp => confirm ? (zh ? "确认退出游戏" : "QUIT NOW") : (zh ? "返回主菜单" : "MAIN MENU"),
                // 自动作战时明确写「切为亲自指挥」，手动时写「切为自动作战」，消除“是否已开启”的歧义
                Action.Mode => UseAlt != null && UseAlt(Action.Mode) ? (zh ? "切为自动作战" : "AUTO BATTLE") : (zh ? "切为亲自指挥" : "MANUAL COMMAND"),
                Action.Speed => zh ? $"战速 · {spZh[Settings.SpeedLevel]}" : $"SPEED · {spEn[Settings.SpeedLevel]}",
                Action.Replace => zh ? "重新定位沙盘" : "REPOSITION TABLE",
                _ => zh ? "退出游戏" : "QUIT GAME"
            };
        }

        void Select(Action action)
        {
            if (ConfirmingQuit && action == Action.Resume) { SetConfirmation(false); return; }
            if (!ConfirmingQuit && action == Action.Quit) { SetConfirmation(true); return; }
            if (!ConfirmingQuit && action == Action.Speed)
            {
                // 局内即时切换战速，不关暂停菜单，让玩家直接看到切换结果
                Settings.SpeedLevel++;
                SetConfirmation(false);
                if (sound) sound.Cue("select");
                return;
            }
            if (ConfirmingQuit) action = Action.Quit;
            Close();
            OnPick?.Invoke(action);
        }

        Transform Eye => mr && mr.Active ? mr.cam.transform : (FlyCam.On && FlyCam.Cam ? FlyCam.Cam.transform : editorEye);

        public void Close()
        {
            press = -1f; pressed = lastTouch = -1;
            ConfirmingQuit = false;
            if (Open) { Open = false; OnToggle?.Invoke(false); }
            if (panel) panel.gameObject.SetActive(false);
        }

        float ComputeBelow(Transform eye)
        {
            if (!(mr && mr.Active) && FlyCam.On)
                return ViewClear.DesktopCenterBelow(eye, follow.distance, 0.05f);
            return ViewClear.Below(eye, follow.distance, 0.16f, 0.25f, 0.06f, 0.04f);   // 12-18 六项版式整体居中不顶视野上沿
        }

        public void Toggle()
        {
            if (ConfirmingQuit) { SetConfirmation(false); return; }
            if (Open) { Close(); if (sound) sound.Cue("press"); return; }
            Open = true;
            follow.Reset(); lastHover = -1;
            SetConfirmation(false);
            if (panel) panel.gameObject.SetActive(true);
            if (panel && Eye is { } eye)
            {
                follow.below = ComputeBelow(eye);
                follow.Tick(panel, eye, false, 0f);
            }
            if (sound) sound.Cue("page");
            OnToggle?.Invoke(true);
        }

        void Update()
        {
            LanHot = false;
            if (mpb == null) Awake();
            float dt = Time.unscaledDeltaTime;
            HudHot = false;
            if (!Available)
            {
                Close();
                if (button && button.gameObject.activeSelf) button.gameObject.SetActive(false);
                btnHover = owned = false; btnPlaced = false; wasPinch = false;
                return;
            }
            var eye = Eye; if (!eye) return;
            bool xrOn = mr && mr.Active;
            // 顶栏已显示「暂停 / 退出」铭牌按钮时，隐藏沙盘左外侧旧版孤悬圆章，避免视觉穿帮和功能重复
            bool showLegacyStamp = xrOn && !(HudButton && HudButton.gameObject.activeInHierarchy);
            if (button && button.gameObject.activeSelf != showLegacyStamp) button.gameObject.SetActive(showLegacyStamp);

            // 仅在顶栏暂停按钮不可用时回退显示旧版左前角圆章
            if (showLegacyStamp && button && board)
            {
                float s = board.lossyScale.x;
                float hx = (BoardMap.HalfX * BoardMap.Yard + 0.05f), hz = (BoardMap.HalfZ * BoardMap.Yard + 0.05f);
                var lp = board.TransformPoint(BoardMap.NearLocal(new Vector3(hx + 0.03f, 0.05f, hz + 0.03f)));   // 左前角（玩家左手边、近边）
                button.position = lp;
                var face = lp - eye.position; face.y = 0;
                if (face.sqrMagnitude > 1e-4f) button.rotation = Quaternion.LookRotation(face.normalized, Vector3.up);
            }

            Ray? gaze = null; bool pinch = false;
            if (mr && mr.Active) { gaze = mr.Gaze; pinch = mr.Left.pinch || mr.Right.pinch; }
            else if (Mouse.current != null && FlyCam.View(Camera.main) is { } mCam)
            {
                gaze = mCam.ScreenPointToRay(Mouse.current.position.ReadValue());
                pinch = Mouse.current.leftButton.isPressed;
            }

            // 11-16 用户：不要限定成眼睛必须盯着 → 手指着也行（头到指尖的连线），逐条试，第一条碰到的算数
            rays.Clear(); if (mr && mr.Active) mr.Pointers(rays); else if (gaze.HasValue) rays.Add(gaze.Value);
            btnHover = false;
            if (showLegacyStamp && button) foreach (var ray in rays) if (HitSphere(ray, button.position, btnSize * 0.75f)) { btnHover = true; break; }
            bool hudTouch = false;
            if (!Open && HudButton && HudButton.gameObject.activeInHierarchy)
            {
                hudTouch = Poke.Touch(HudButton, HudButton.rect, mr);
                HudHot = hudTouch;
                foreach (var ray in rays)
                    if (Hit(HudButton, HudButton.rect, ray, out _)) { HudHot = true; break; }
                btnHover |= HudHot;
            }
            if (!Open && !btnHover && LanButton && LanButton.gameObject.activeInHierarchy)
                foreach (var ray in rays)
                    if (Hit(LanButton, LanButton.rect, ray, out _)) { LanHot = true; break; }
            int hover = -1;
            if (Open)
            {
                // 桌面俯视相机沿视轴居中，XR 端保持 ViewClear 上方避让沙盘
                follow.below = ComputeBelow(eye);
                follow.Tick(panel, eye, press >= 0f || lastHover >= 0, dt);
                if (gaze.HasValue && press < 0f)
                {
                    foreach (var ray in rays)
                    {
                        float best = float.MaxValue;
                        for (int i = 0; i < items.Length; i++) if (Hit(items[i], ray, out float d) && d < best) { best = d; hover = i; }
                        if (hover >= 0) break;
                    }
                }
            }
            if (Open && press < 0f)
                for (int i = 0; i < items.Length; i++) if (Poke.Near(items[i].root, items[i].hit, mr)) { hover = i; break; }
            bool btnNear = button && mr && mr.Active && (TipHover(mr.Left) || TipHover(mr.Right));   // 指尖靠近暂停键：只放大提亮，不算看着（免得另一只手捏部队时误开暂停）
            if (hover >= 0 && hover != lastHover)
            {
                if (sound) sound.Cue("hover");
                if (Open && mr && mr.ControllerMode) mr.Haptic(mr.LastPointerHand >= 0 ? mr.LastPointerHand : 1, 0.14f, 0.02f);
            }
            lastHover = hover;

            bool tap = mr && mr.Active ? mr.PinchDown : pinch && !wasPinch;   // 11-06：头显上用每只手各自的按下沿
            if (tap && (btnHover || Open)) owned = true;      // 这一捏归暂停键 / 菜单，松手前都不交给战场
            if (!pinch && !btnTouchWas && lastTouch < 0) owned = false;
            wasPinch = pinch;
            // 食指直接点（11-06 用户：手够得着的键直接用手点）：暂停键在木框左前角，伸手就到
            bool btnTouch = hudTouch || button && mr && mr.Active && (TipNear(mr.Left) || TipNear(mr.Right));
            int touch = -1;
            if (Open && press < 0f)
                for (int i = 0; i < items.Length; i++) if (Poke.Touch(items[i].root, items[i].hit, mr)) { touch = i; break; }
            // 点按防抖：指尖先离开暂停键 0.4 秒以上、再碰上才算一次点（手搁在木框角上不会反复开关），切换后 0.8 秒内不再认
            if (!btnTouch) btnAwayT += dt;
            bool tapOk = btnAwayT > 0.4f && Time.unscaledTime - toggleT > 0.8f;
            if (btnTouch && !btnTouchWas && tapOk) { owned = true; Toggle(); toggleT = Time.unscaledTime; }
            if (btnTouch) btnAwayT = 0f;
            else if (touch >= 0 && touch != lastTouch) { owned = true; pressed = touch; press = 0f; if (sound) sound.Cue("press"); }
            else if (tap && btnHover) Toggle();
            else if (tap && LanHot) { owned = true; OnLanTap?.Invoke(); }
            else if (tap && hover >= 0) { pressed = hover; press = 0f; if (sound) sound.Cue("press"); }
            if (btnTouch || touch >= 0) owned = true;
            btnTouchWas = btnTouch; lastTouch = touch;
            bool menuKey = (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                        || (xrOn && mr && mr.MenuButtonDown);
            if (menuKey && press < 0)
            {
                if (OnEscapeOverride == null || !OnEscapeOverride()) Toggle();
            }

            // 按下：往里压 0.1 s 生效，再弹回
            float down = 0f;
            if (press >= 0f)
            {
                press += dt;
                down = press < 0.1f ? press / 0.1f : Mathf.Max(0f, 1f - (press - 0.1f) / 0.15f);
                if (press >= 0.1f && press - dt < 0.1f) Select(items[pressed].action);
                if (press > 0.25f) { press = -1f; pressed = -1; }
            }

            // 暂停键：被看着时放大一点、提亮
            btnHot = Mathf.MoveTowards(btnHot, btnHover || btnNear || Open ? 1f : 0f, dt / 0.15f);
            if (button) button.localScale = Vector3.one * btnSize * (1f + 0.18f * btnHot);
            if (buttonRenderer) { buttonRenderer.GetPropertyBlock(mpb); mpb.SetColor(ColorId, Color.Lerp(new Color(0.85f, 0.85f, 0.85f, 0.85f), Color.white, btnHot)); buttonRenderer.SetPropertyBlock(mpb); }

            if (!Open) return;
            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i]; if (!it.root) continue;
                it.hover = Mathf.MoveTowards(it.hover, i == hover ? 1f : 0f, dt / 0.16f);
                it.root.localPosition = it.rest + Vector3.forward * (0.003f * it.hover - 0.002f * (i == pressed ? down : 0f));   // 11-17：界面压成一个平面后，悬停只微微抬 3 mm
                if (it.highlight) { it.highlight.GetPropertyBlock(mpb); mpb.SetFloat(RevealId, 1f - (1f - it.hover) * (1f - it.hover) * (1f - it.hover)); it.highlight.SetPropertyBlock(mpb); }
                var col = Color.Lerp(TextIdle, TextHot, Mathf.Clamp01(it.hover * 1.6f - 0.3f));
                if (it.label) it.label.color = col;
                else if (it.texts != null) foreach (var r in it.texts) if (r) { r.GetPropertyBlock(mpb); mpb.SetColor(ColorId, col); r.SetPropertyBlock(mpb); }
            }
            bool zh = Loc.Current == Loc.Lang.Zh;
            foreach (var it in items)
            {
                if (it.label) { var t = LabelText(it.action); if (it.label.text != t) it.label.text = t; continue; }
                bool alt = (it.zhAlt || it.enAlt) && UseAlt != null && UseAlt(it.action);
                Show(it.zh, zh && !alt); Show(it.en, !zh && !alt); Show(it.zhAlt, zh && alt); Show(it.enAlt, !zh && alt);
            }
        }

        static void Show(GameObject go, bool on) { if (go && go.activeSelf != on) go.SetActive(on); }

        static bool HitSphere(Ray r, Vector3 c, float rad)
        {
            var oc = c - r.origin; float t = Vector3.Dot(oc, r.direction);
            return t > 0f && (oc - r.direction * t).sqrMagnitude < rad * rad;
        }

        readonly System.Collections.Generic.List<Ray> rays = new();
        bool TipHover(in HandState h) => h.tracked && !h.pinch && Vector3.Distance(h.indexTip, button.position) < btnSize * 0.7f + Poke.Hover;
        bool TipNear(in HandState h) => h.tracked && !h.pinch && Vector3.Distance(h.indexTip, button.position) < btnSize * 0.7f + 0.01f;

        static bool Hit(Item it, Ray r, out float d) => Hit(it.root, it.hit, r, out d);
        static bool Hit(Transform t, Rect hit, Ray r, out float d)
        {
            d = 0f;
            if (!t || !t.gameObject.activeInHierarchy) return false;
            Vector3 o = t.InverseTransformPoint(r.origin), v = t.InverseTransformVector(r.direction);
            if (Mathf.Abs(v.z) < 1e-5f) return false;
            float k = -o.z / v.z;
            if (k <= 0f) return false;
            var p = o + v * k;
            d = Vector3.Distance(r.origin, t.TransformPoint(p));
            return hit.Contains(new Vector2(p.x, p.y));
        }
    }
}
