using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 封面 v6（10-31 用户选定概念 A：ArtSource/Cover/v6/cover_I_split_helm.png；参考图只借“高级感 + 神秘感”，贴合本游戏风格）：
    /// 房间压暗，一束顶光打在中央的双面战盔上（左半王国骑士盔、右半兽人角盔，沿裂缝崩开），行军地图残片和沙尘在光里缓慢漂浮，
    /// 背后一泼朱砂；书法标题带朱红错位重影；菜单斜排错落、每项一道墨笔刷底，被看着时亮起一道骨白笔刷，捏一下生效（和游戏里一样“看 + 捏”）。
    /// 菜单：出征（开始）/ 设置 / 退出；设置页（11-02 用户：语言放进设置，再放些游戏设置）：语言（中文 / ENGLISH）、战速、暗度（各三档，捏一下换下一档，
    /// 旁边三颗墨点显示档位）、返回。编辑器里 Enter 开始、L 切语言、Esc 返回。
    /// 开场（11-02 用户：标题有冲击力，做一段开场动画，约 1.9 s，捏一下 / Enter 跳过）：罩子压暗 → 朱砂从左往右泼开 →
    /// “将军沙盘”沿斜线一字一字从眼前砸下（放大 + 前冲 → 回弹，朱红重影慢半拍）、“将”落地时战盔一震 → 英文浮现 → 朱印盖下 → 菜单逐项长出。
    /// 热区：每项只认字和档位点的那块矩形（CoverBuilder.HitRect，不含墨笔刷），视线和项平面求交，同页项互不重叠。
    /// 开始后罩子淡出、整件缩小隐去，WarGame 接着让玩家按掌摆沙盘、开局。
    /// </summary>
    public class MenuCover : MonoBehaviour
    {
        public enum Action { Begin, Settings, Quit, Language, Speed, Dim, Back, Tutorial, Era, EraPick, Replace, Demo, Moba, Skirmish, PieceLib }   // 新动作只能加在最后（预制体 / 场景里按下标存）；12-16 合并同事 Moba / Skirmish 后，棋子库排在最后

        [System.Serializable]
        public class Item
        {
            public Action action;
            /// <summary>0 = 主菜单，1 = 设置页。</summary>
            public int page;
            public Transform root;
            /// <summary>档位点（战速 / 暗度）：前 n 颗亮。</summary>
            public Renderer[] pips;
            /// <summary>热区：项本地 xy 平面上的矩形（只包字和档位点）。</summary>
            public Rect hit;
            /// <summary>悬停时刷出的亮笔刷（WarTable/CoverUnlit，_Reveal 0→1）。</summary>
            public Renderer highlight;
            public GameObject zh, en;
            /// <summary>11-19 晚：主菜单六项中英文纸片宽度不同 → 热区和发光边各一份，ShowLang 按语言换（glowZh 为空 = 两种语言共用 hit / highlight）。</summary>
            public Rect hitZh, hitEn; public Renderer glowZh, glowEn;
            /// <summary>11-19 晚续 用户：“看向哪个，哪个就变大、变成白色”：叠在纸片上的象牙白版（平时透明），按指着的程度淡入，整张同时放大 HotGrow。</summary>
            public Renderer[] hot;
            /// <summary>时代页（第 2 页，11-11 用户：主菜单只写“时代”，点进去选，包括原来那个，当前选中的标“当前”）：
            /// 这一项代表哪个时代（Settings.Era 的值），−1 = 不是时代项；current = “当前”标记（选中时显示）。</summary>
            public int era = -1;
            public GameObject currentZh, currentEn;
            /// <summary>11-12 用户：现代 / 未来兵种以后再做，先放进时代页，点了只说“敬请期待”：era ≥ Settings.Eras 的项是这种，
            /// currentZh / currentEn 换成“敬请期待 / COMING SOON”朱红小字，点了亮 SoonTime 秒，不改时代、不离开这一页。</summary>
            [HideInInspector] public float soonUntil;
            /// <summary>这一项的字（平时骨白，亮笔刷刷出时变炭黑，压在白笔刷上看得清）。</summary>
            public Renderer[] texts;
            [HideInInspector] public Vector3 rest;
            [HideInInspector] public float hover, show;
            [HideInInspector] public Vector3 restScale;
            [HideInInspector] public Quaternion restRot;
        }

        public Item[] items;
        public Transform helm;
        /// <summary>漂浮件（地图残片、裂缝崩出的碎块）：绕战盔缓慢漂、自转。</summary>
        public Transform[] drifters;
        /// <summary>压暗房间的罩子（跟着头，内表面朝里）。</summary>
        public Renderer dimmer;
        public GameObject titleEn;
        [Header("开场")]
        public Transform title;
        /// <summary>标题四个字（骨白）和对应的朱红重影，按落字顺序排（每个是字中心处的支点）。</summary>
        public Transform[] introChars, introGhosts;
        /// <summary>英文标题（SAND / TABLE / COMMANDER）和它的落字支点；英文时显示这组、藏中文标题和英文副标题。</summary>
        public Transform titleEnRoot;
        public Transform[] introCharsEn, introGhostsEn;
        public GameObject taglineBrush;
        /// <summary>出品署名纸条（官方 TRIPO 标志 + Tripo XR 出品 / Tripo XR Developers），按语言二选一。</summary>
        public GameObject creditZh, creditEn;
        /// <summary>开场时依次从左往右铺出来的几层（底纸、署名条）和各自开始的时刻（秒）。</summary>
        public Renderer[] introWipes; public float[] introWipeAt;
        [Tooltip("主角身后的金线日轮：一直很慢地转（每秒 1.5°）")] public Transform halo;
        [Tooltip("中间那尊重甲骑士：点出征时举旗")] public CoverHero hero;
        public Renderer introInk;
        public Transform introSeal;
        public MRInput mr;
        public Transform editorEye;
        public GameAudio sound;
        int lastHover = -1, stableHover = -1, hoverCand = -1; float hoverCandT;
        const float HoverSettle = 0.03f;
        /// <summary>当前手部射线指向菜单项的精确世界交点、发出射线的手索引及是否锁中可点击项。</summary>
        public Vector3? CurrentAimWorld { get; private set; }
        public int CurrentAimHand { get; private set; } = -1;
        public bool CurrentAimLocked { get; private set; }
        [Tooltip("离头的水平距离 / 低于眼睛多少（米）")] public float distance = 0.8f, below = -0.04f;   // 11-13：整体上移 8 cm（原来 0.04）
        [Tooltip("罩子把房间压暗到多少（0 不压，1 全黑）")] public float dim = 0.68f;

        public event System.Action OnBegin;
        /// <summary>12-15 用户：主菜单原“风格”换成“棋子库”。点了封面收起（不开局），由 PieceLibrary 接手；回来时调 ReturnFromLibrary。</summary>
        public event System.Action OnPieceLib;
        /// <summary>正在去棋子库（封面在收起，不是开局）。</summary>
        public bool ToLibrary { get; private set; }
        bool quickIntro, quickNow;
        /// <summary>从棋子库回来：封面重新出现，跳过砸字，直接从菜单逐项长出来那一步开始。</summary>
        public void ReturnFromLibrary() { quickIntro = true; gameObject.SetActive(true); }
        /// <summary>这一局是从哪一项进来的：Begin = 出征（战役）、Demo = 演示、Tutorial = 教学（也是演示那一局）。</summary>
        public Action StartedBy { get; private set; } = Action.Begin;
        Action? pendingBy;
        /// <summary>11-14 用户：设置里要能重新识别沙盘位置。点了“重新定位”→ 置这个标记并照常开局；WarGame 在 OnBegin 里取走它，
        /// 清掉沙盘的位置，重新走“手掌按桌面 → 调整 → 放好了”。</summary>
        public bool ReplaceRequested { get; private set; }
        public bool TakeReplace() { bool r = ReplaceRequested; ReplaceRequested = false; return r; }
        public bool Started { get; private set; }

        Vector3 helmRest; Quaternion helmRot;
        Vector3[] driftRest; Quaternion[] driftRot; float[] driftPhase;
        float t0, outT = -1f, press = -1f, dimNow, introStart;
        Vector3[] charRest, ghostRest, charRestEn, ghostRestEn; Vector3 enRest, enScale, sealScale; Quaternion[] charRot, charRotEn;
        /// <summary>
        /// 11-19 晚 用户：“标题可以有一点漂浮的效果，那几个按钮也适当漂浮；全部错开着浮，幅度很小”。
        /// 每件自己的周期（4.3–7.9 s，互不成倍数）和起点，上下浮 FloatAmp、左右 1/3、绕视线转 FloatRoll 度；开场砸字结束后 1 秒内渐渐浮起来。
        /// </summary>
        const float FloatAmp = 0.0028f, FloatRoll = 0.45f;
        static Vector3 FloatOff(float t, int k, out float roll)
        {
            float p = 4.3f + (k * 1.618f) % 3.6f, ph = k * 2.399f;   // 黄金角错开相位
            float a = Mathf.Sin(t * 2f * Mathf.PI / p + ph), b = Mathf.Sin(t * 2f * Mathf.PI / (p * 1.37f) + ph * 1.7f);
            roll = FloatRoll * Mathf.Sin(t * 2f * Mathf.PI / (p * 1.21f) + ph * 0.6f);
            return new Vector3(b * FloatAmp * 0.33f, a * FloatAmp, 0f);
        }
        float FloatW => Mathf.Clamp01((Intro - IntroEnd - 0.5f) / 1f);

        // 开场时间表（秒）
        const float InkAt = 0.35f, InkDur = 0.45f, CharAt = 0.55f, CharGap = 0.13f, CharDur = 0.32f,
                    EnAt = 1.2f, SealAt = 1.35f, MenuAt = 1.55f, MenuGap = 0.1f, IntroEnd = 1.9f;
        float Intro => Time.time - introStart;
        int pressed = -1, page, latch = -1, lastTouch = -1;
        bool wasPinch;
        readonly LazyFollow follow = new();
        /// <summary>头显 XR 还没起来（第一帧前后）：先不摆、不开场，等头的位置有效。最多等 3 秒，超时退回编辑器相机。</summary>
        bool Ready => mr == null || !Application.isMobilePlatform || mr.Active || Time.time - bootT > 3f;
        float bootT;
        MaterialPropertyBlock mpb;
        static readonly Color TextIdle = new(0.9f, 0.86f, 0.78f), TextHot = new(0.07f, 0.06f, 0.055f), PipOff = new(0.3f, 0.28f, 0.25f), PipOffHot = new(0.55f, 0.52f, 0.47f);
        static readonly int RevealId = Shader.PropertyToID("_Reveal"), ColorId = Shader.PropertyToID("_BaseColor");
        /// <summary>被指着的主菜单纸片放大多少（0.2 = 大 20%）。</summary>
        const float HotGrow = 0.2f;

        void Awake()
        {
            mpb = new MaterialPropertyBlock();
            if (helm) { helmRest = helm.localPosition; helmRot = helm.localRotation; }
            foreach (var it in items) if (it.root) { it.rest = it.root.localPosition; it.restScale = it.root.localScale; it.restRot = it.root.localRotation; }
            charRot = System.Array.ConvertAll(introChars ?? new Transform[0], x => x.localRotation);
            charRotEn = System.Array.ConvertAll(introCharsEn ?? new Transform[0], x => x.localRotation);
            int n = drifters != null ? drifters.Length : 0;
            driftRest = new Vector3[n]; driftRot = new Quaternion[n]; driftPhase = new float[n];
            for (int i = 0; i < n; i++) { driftRest[i] = drifters[i].localPosition; driftRot[i] = drifters[i].localRotation; driftPhase[i] = i * 1.37f; }
            charRest = System.Array.ConvertAll(introChars ?? new Transform[0], x => x.localPosition);
            ghostRest = System.Array.ConvertAll(introGhosts ?? new Transform[0], x => x.localPosition);
            charRestEn = System.Array.ConvertAll(introCharsEn ?? new Transform[0], x => x.localPosition);
            ghostRestEn = System.Array.ConvertAll(introGhostsEn ?? new Transform[0], x => x.localPosition);
            if (titleEn) { enRest = titleEn.transform.localPosition; enScale = titleEn.transform.localScale; }
            if (introSeal) sealScale = introSeal.localScale;
        }

        Transform modeTagGo;
        Text modeTagText;

        void EnsureModeTag()
        {
            if (modeTagGo) return;
            var go = new GameObject("CoverModeTag");
            go.transform.SetParent(transform, false);
            var cv = go.AddComponent<Canvas>();
            cv.renderMode = RenderMode.WorldSpace;
            cv.sortingOrder = 55;
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(720f, 40f);
            // 位于 TRIPO 出品署名正下方并保持面向玩家(+Z)正向文字
            float baseY = -0.262f;
            float baseZ = 0.015f;
            var refObj = creditZh ? creditZh : creditEn;
            if (refObj)
            {
                baseY = refObj.transform.localPosition.y - 0.044f;
                baseZ = Mathf.Max(0.015f, refObj.transform.localPosition.z + 0.002f);
            }
            rt.localPosition = new Vector3(0f, baseY, baseZ);
            rt.localRotation = Quaternion.Euler(0f, 180f, 0f);
            rt.localScale = Vector3.one * 0.00042f;

            var uiMat = BattleHUD.CreateUIMaterial(false);
            var uiFont = BattleHUD.LoadUIFont();

            var borderGo = new GameObject("Border");
            var brt = borderGo.AddComponent<RectTransform>();
            brt.SetParent(rt, false);
            brt.sizeDelta = new Vector2(720f, 40f);
            var bImg = borderGo.AddComponent<Image>();
            bImg.color = new Color(0.86f, 0.72f, 0.42f, 0.86f);
            bImg.material = uiMat;
            bImg.raycastTarget = false;

            var bgGo = new GameObject("Bg");
            var bgrt = bgGo.AddComponent<RectTransform>();
            bgrt.SetParent(rt, false);
            bgrt.sizeDelta = new Vector2(714f, 34f);
            var bgImg = bgGo.AddComponent<Image>();
            bgImg.color = new Color(0.06f, 0.085f, 0.15f, 0.88f);
            bgImg.material = uiMat;
            bgImg.raycastTarget = false;

            var txtGo = new GameObject("Text");
            var trt = txtGo.AddComponent<RectTransform>();
            trt.SetParent(rt, false);
            trt.sizeDelta = new Vector2(692f, 30f);
            var txt = txtGo.AddComponent<Text>();
            txt.font = uiFont;
            txt.fontSize = 20;
            txt.color = new Color(0.95f, 0.91f, 0.80f, 1f);
            txt.alignment = TextAnchor.MiddleCenter;
            txt.material = uiMat;
            txt.raycastTarget = false;
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 14;
            txt.resizeTextMaxSize = 20;

            modeTagGo = go.transform;
            modeTagText = txt;
            go.SetActive(false);
        }

        void OnEnable()
        {
            EnsureModeTag();
            Started = false; ToLibrary = false; outT = -1f; press = -1f; t0 = Time.time; dimNow = 0f; bootT = Time.time;
            quickNow = quickIntro; quickIntro = false;
            introStart = quickNow ? Time.time - MenuAt + 0.05f : Time.time;
            follow.Reset();
            transform.localScale = Vector3.one;
            dim = Settings.Dim; page = 0;
            foreach (var it in items) { it.show = 0f; if (it.root) it.root.gameObject.SetActive(false); }   // 开场末尾再长出来
            Loc.Changed += ShowLang;
            ShowLang();
        }

        void OnDisable() => Loc.Changed -= ShowLang;

        Renderer[] all; bool hidden;
        /// <summary>XR 起来之前整件不画（否则会在错误的位置闪一下）。</summary>
        void HideUntilReady(bool hide)
        {
            if (hide == hidden) return;
            all ??= GetComponentsInChildren<Renderer>(true);
            foreach (var r in all) if (r) r.forceRenderingOff = hide;
            hidden = hide;
        }

        const float SoonTime = 2f;
        float soonCheck;

        void ShowLang()
        {
            bool zh = Loc.Current == Loc.Lang.Zh;
            foreach (var it in items)
            {
                if (it.zh) it.zh.SetActive(zh); if (it.en) it.en.SetActive(!zh);
                if (it.glowZh && it.glowEn)
                {
                    it.hit = zh ? it.hitZh : it.hitEn; it.highlight = zh ? it.glowZh : it.glowEn;
                    it.glowZh.gameObject.SetActive(zh); it.glowEn.gameObject.SetActive(!zh);
                }
                bool cur = it.era >= 0 && !Settings.Ready(it.era) ? Time.time < it.soonUntil : it.era >= 0 && it.era == Settings.Era;
                if (it.currentZh) it.currentZh.SetActive(zh && cur); if (it.currentEn) it.currentEn.SetActive(!zh && cur);
            }
            if (title) title.gameObject.SetActive(zh);
            if (titleEnRoot) titleEnRoot.gameObject.SetActive(!zh);
            if (titleEn) titleEn.SetActive(zh);          // 英文副标题只在中文版出现（英文版标题本身就是英文）
            if (taglineBrush) taglineBrush.SetActive(zh);
            if (creditZh) creditZh.SetActive(zh); if (creditEn) creditEn.SetActive(!zh);
            if (modeTagText)
                modeTagText.text = zh
                    ? "奇幻轻 RTS 沙盘 · 草丛伏击 · 占点运营 · 三阶科技（支持鼠键 & XR）"
                    : "Fantasy Tabletop Light-RTS · Brush Ambush · Objectives · 3-Tier Tech (Desktop & XR)";
        }

        Transform Eye => mr && mr.Active ? mr.cam.transform : editorEye;

        /// <summary>摆到眼前并懒跟随（见 LazyFollow）。开始后（整件缩小隐去时）不再跟。</summary>
        void Place(float dt)
        {
            follow.distance = distance; follow.below = below;
            bool first = !follow.Placed;
            follow.Tick(transform, Eye, press >= 0f || lastHover >= 0, dt);
            if (first && follow.Placed) { introStart = quickNow ? Time.time - MenuAt + 0.05f : Time.time; t0 = Time.time; }   // 真正摆到眼前那一刻才开场
        }

        void Update()
        {
            if (soonCheck > 0f && Time.time > soonCheck) { soonCheck = 0f; ShowLang(); }   // “敬请期待”到时收起
            float dt = Time.deltaTime;
            if (halo) halo.Rotate(0f, 0f, dt * 1.5f, Space.Self);
            if (!Ready) { HideUntilReady(true); if (modeTagGo && modeTagGo.gameObject.activeSelf) modeTagGo.gameObject.SetActive(false); return; }
            HideUntilReady(false);
            if (modeTagGo)
            {
                bool showTag = page == 0 && outT < 0f && Intro >= SealAt;
                if (modeTagGo.gameObject.activeSelf != showTag) modeTagGo.gameObject.SetActive(showTag);
            }
            if (outT < 0f) Place(dt);
            float t = Time.time - t0;

            // 罩子：跟着头，淡入 / 淡出
            dimNow = Mathf.MoveTowards(dimNow, outT >= 0f ? 0f : dim, dt / 1.2f);
            if (dimmer)
            {
                var eye = Eye;
                if (eye) dimmer.transform.position = eye.position;
                // 罩子半径 3 m，不跟着封面缩放（开始时封面缩小，罩子要原样淡出）
                dimmer.transform.localScale = Vector3.one * (6f / Mathf.Max(0.001f, transform.localScale.x));
                dimmer.GetPropertyBlock(mpb); mpb.SetColor(ColorId, new Color(0, 0, 0, dimNow)); dimmer.SetPropertyBlock(mpb);
            }

            // 战盔：缓慢摆头、上下浮
            if (helm)
            {
                float jx = Intro - (CharAt + CharDur * 0.45f);   // “将”砸到底的那一刻
                float jolt = jx > 0f ? Mathf.Exp(-jx * 9f) * Mathf.Sin(jx * 38f) * 0.005f : 0f;
                helm.localPosition = helmRest + Vector3.up * (Mathf.Sin(t * 0.7f) * 0.006f + jolt);
                helm.localRotation = helmRot * Quaternion.Euler(Mathf.Sin(t * 0.37f) * 2f, Mathf.Sin(t * 0.23f) * 7f, 0);
            }
            // 漂浮件：各自绕原位画小椭圆、慢慢自转
            for (int i = 0; i < driftRest.Length; i++)
            {
                float p = driftPhase[i], s = 0.35f + 0.1f * (i % 3);
                drifters[i].localPosition = driftRest[i] + new Vector3(Mathf.Sin(t * s + p) * 0.012f, Mathf.Sin(t * s * 1.3f + p * 2f) * 0.01f, Mathf.Cos(t * s + p) * 0.008f);
                drifters[i].localRotation = driftRot[i] * Quaternion.Euler(Mathf.Sin(t * 0.3f + p) * 12f, t * (6f + 3f * (i % 4)) * (i % 2 == 0 ? 1 : -1), Mathf.Sin(t * 0.21f + p) * 9f);
            }

            if (outT >= 0f) { Leave(dt); return; }
            PlayIntro();
            FloatTitle();

            // 看着哪一项（头显：视线；编辑器：鼠标）
            Ray? gaze = null; bool pinch = false;
            if (mr && mr.Active) { gaze = mr.Gaze; pinch = mr.Left.pinch || mr.Right.pinch; }
            else if (Mouse.current != null && FlyCam.View(Camera.main) is { } mCam)
            {
                gaze = mCam.ScreenPointToRay(Mouse.current.position.ReadValue());
                pinch = Mouse.current.leftButton.isPressed;
            }
            int hover = -1;
            CurrentAimWorld = null; CurrentAimHand = -1; CurrentAimLocked = false;
            if (gaze.HasValue && press < 0f)
            {
                // XR 优先级：手柄优先手柄射线，裸手眼动优先注视线；未点中具体项时也在封面平面显示自由柔和光标
                if (mr && mr.Active)
                {
                    mr.Pointers(rays);
                    foreach (var ray in rays)
                    {
                        float best = float.MaxValue;
                        for (int i = 0; i < items.Length; i++)
                            if (items[i].page == page && items[i].show > 0.9f && Hit(items[i], ray, out float d, pad: true) && d < best)
                            { best = d; hover = i; }
                        if (hover >= 0)
                        {
                            CurrentAimWorld = ray.GetPoint(best);
                            CurrentAimHand = mr.LastPointerHand;
                            CurrentAimLocked = true;
                            break;
                        }
                    }
                    if (hover < 0 && rays.Count > 0)
                    {
                        var r0 = rays[0];
                        Vector3 o = transform.InverseTransformPoint(r0.origin), v = transform.InverseTransformVector(r0.direction);
                        if (Mathf.Abs(v.z) > 1e-5f)
                        {
                            float k = -o.z / v.z;
                            if (k > 0f)
                            {
                                var p = o + v * k;
                                if (Mathf.Abs(p.x) < 0.75f && Mathf.Abs(p.y) < 0.55f)
                                {
                                    CurrentAimWorld = transform.TransformPoint(p);
                                    CurrentAimHand = mr.LastPointerHand;
                                    CurrentAimLocked = false;
                                }
                            }
                        }
                    }
                }
                else
                {
                    rays.Clear(); rays.Add(gaze.Value);
                    foreach (var ray in rays)
                    {
                        float best = float.MaxValue;
                        for (int i = 0; i < items.Length; i++)
                            if (items[i].page == page && items[i].show > 0.9f && Hit(items[i], ray, out float d) && d < best) { best = d; hover = i; }
                        if (hover >= 0) break;
                    }
                }
            }
            // 指尖悬在某项前方（还没碰上）：先把它点亮，优先于视线
            if (press < 0f)
                for (int i = 0; i < items.Length; i++)
                    if (items[i].page == page && items[i].show > 0.9f && Poke.Near(items[i].root, items[i].hit, mr)) { hover = i; break; }
            // 食指直接点（手够得着的项）：哪一项被指尖碰着
            int touch = -1;
            if (press < 0f)
                for (int i = 0; i < items.Length; i++)
                    if (items[i].page == page && items[i].show > 0.9f && Poke.Touch(items[i].root, items[i].hit, mr)) { touch = i; break; }
            // 换按钮要稳住 HoverSettle 秒才算视觉高亮；点击沿保留瞬时 rawHover，杜绝快捏被吞
            int rawHover = hover;
            if (hover != stableHover) { if (hover < 0) { stableHover = -1; hoverCand = -1; } else if (hover == hoverCand) { hoverCandT += dt; if (hoverCandT >= HoverSettle) stableHover = hover; } else { hoverCand = hover; hoverCandT = 0f; } }
            else hoverCand = -1;
            hover = stableHover;
            // 11-06 用户：按完一次不要一直亮着 → 按过的那项先熄掉，视线离开它再回来才重新亮
            if (latch >= 0 && hover != latch && touch != latch) latch = -1;
            int litItem = hover == latch ? -1 : hover;   // 只影响亮不亮，捏照样生效
            bool tap = mr && mr.Active ? mr.PinchDown : pinch && !wasPinch;   // 11-06：头显上用每只手各自的按下沿
            if (tap && Intro < IntroEnd) { introStart = Time.time - IntroEnd; tap = false; }   // 开场中捏一下 = 跳过
            if (hover >= 0 && hover != lastHover)
            {
                if (sound) sound.Cue("hover");
                if (mr && mr.ControllerMode) mr.Haptic(mr.LastPointerHand >= 0 ? mr.LastPointerHand : 1, 0.14f, 0.025f);
            }
            lastHover = hover;
            int tapTarget = hover >= 0 ? hover : rawHover;
            if (touch >= 0 && touch != lastTouch && Intro >= IntroEnd) Press(touch);
            else if (tap && tapTarget >= 0) Press(tapTarget);
            lastTouch = touch;
            wasPinch = pinch;
            if (Keyboard.current != null)
            {
                if (Keyboard.current.enterKey.wasPressedThisFrame)
                {
                    if (Intro < IntroEnd) introStart = Time.time - IntroEnd;
                    else Press(System.Array.FindIndex(items, x => x.action == Action.Begin));
                }
                if (Keyboard.current.lKey.wasPressedThisFrame) Fire(Action.Language);
                if (Keyboard.current.escapeKey.wasPressedThisFrame && page != 0) Fire(Action.Back);
            }

            // 按下：往里压 0.1 s 再弹回 0.15 s，压到底时生效
            float down = 0f;
            if (press >= 0f)
            {
                press += dt;
                down = press < 0.1f ? press / 0.1f : Mathf.Max(0f, 1f - (press - 0.1f) / 0.15f);
                if (press >= 0.1f && press - dt < 0.1f) { pickEra = items[pressed].era; Fire(items[pressed].action); }
                if (press > 0.25f) { press = -1f; latch = pressed; pressed = -1; }
            }
            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i];
                // 翻页：旧页的项缩小隐去，新页的项随后长出来（先收后放，0.18 s）
                bool here = it.page == page;
                bool othersOut = true;
                foreach (var o in items) if (o.page != page && o.show > 0f) { othersOut = false; break; }
                bool due = Intro >= MenuAt + MenuGap * (it.page == 0 ? i : 0);
                it.show = Mathf.MoveTowards(it.show, here && othersOut && due ? 1f : here ? it.show : 0f, dt / 0.18f);
                if (it.root)
                {
                    it.root.gameObject.SetActive(it.show > 0f);
                    it.root.localScale = it.restScale * Mathf.SmoothStep(0.001f, 1f, it.show);
                }
                it.hover = Mathf.MoveTowards(it.hover, i == litItem || i == pressed ? 1f : 0f, dt * 5f);
                float h = Mathf.SmoothStep(0, 1, it.hover);
                if (it.root)
                {
                    var fo = FloatOff(Time.time, i, out float froll) * FloatW;   // 各自错开的轻微漂浮（见 FloatAmp）
                    it.root.localPosition = it.rest + fo + Vector3.forward * (0.01f * h - 0.006f * (i == pressed ? down : 0f));   // 纸片悬在空中：指着时朝玩家抬 1 cm
                    it.root.localRotation = it.restRot * Quaternion.Euler(0f, 0f, froll * FloatW);
                }
                if (it.hot != null && it.root)
                {
                    it.root.localScale *= 1f + HotGrow * h;   // 项的原点在纸片内端（主角那头）：往外长
                    foreach (var r in it.hot) { if (!r) continue; r.GetPropertyBlock(mpb); mpb.SetColor(ColorId, new Color(1f, 1f, 1f, h)); r.SetPropertyBlock(mpb); }
                }
                if (it.highlight)
                {
                    it.highlight.GetPropertyBlock(mpb); mpb.SetFloat(RevealId, h); it.highlight.SetPropertyBlock(mpb);
                }
                if (it.texts != null)
                    foreach (var r in it.texts)
                    {
                        if (!r) continue;
                        r.GetPropertyBlock(mpb); mpb.SetColor(ColorId, Color.Lerp(TextIdle, TextHot, Mathf.Clamp01(h * 1.6f - 0.3f))); r.SetPropertyBlock(mpb);
                    }
                if (it.pips != null)
                {
                    int lit = (it.action == Action.Speed ? Settings.SpeedLevel : Settings.DimLevel) + 1;
                    float k = Mathf.Clamp01(h * 1.6f - 0.3f);
                    for (int j = 0; j < it.pips.Length; j++)
                    {
                        if (!it.pips[j]) continue;
                        var on = Color.Lerp(TextIdle, TextHot, k); var off = Color.Lerp(PipOff, PipOffHot, k);
                        it.pips[j].GetPropertyBlock(mpb); mpb.SetColor(ColorId, j < lit ? on : off); it.pips[j].SetPropertyBlock(mpb);
                    }
                }
            }
        }

        /// <summary>按下一项（玩家捏、键盘、测试都走这里，有按下动画）。</summary>
        public void Press(int index)
        {
            if (index < 0 || index >= items.Length || press >= 0f || outT >= 0f) return;
            pressed = index; press = 0f;
            if (sound) sound.Cue("press");
        }

        /// <summary>视线和项所在平面（项本地 z = 0）求交，交点落在热区矩形里才算看着；d = 沿视线的距离。</summary>
        static bool Hit(Item it, Ray r, out float d, bool pad = false)
        {
            d = 0f;
            var t = it.root;
            if (!t) return false;
            Vector3 o = t.InverseTransformPoint(r.origin), v = t.InverseTransformVector(r.direction);
            if (Mathf.Abs(v.z) < 1e-5f) return false;
            float k = -o.z / v.z;
            if (k <= 0f) return false;
            var p = o + v * k;
            d = Vector3.Distance(r.origin, t.TransformPoint(p));
            var hr = it.hit;
            if (pad) hr = new Rect(hr.xMin - 0.012f, hr.yMin - 0.012f, hr.width + 0.024f, hr.height + 0.024f);
            return hr.Contains(new Vector2(p.x, p.y));
        }

        static float OutBack(float x) { const float c = 2.2f; x -= 1f; return 1f + (c + 1f) * x * x * x + c * x * x; }
        static float OutCubic(float x) { x = 1f - x; return 1f - x * x * x; }

        /// <summary>编辑器验收用：把开场摆到第 t 秒（菜单按时间表直接显隐，不走翻页插值）。t 取很大 = 复原。</summary>
        public void PoseIntro(float t)
        {
            if (mpb == null || charRest == null) Awake();
            introStart = Time.time - t;
            PlayIntro();
            for (int i = 0; i < items.Length; i++)
            {
                var it = items[i]; if (!it.root) continue;
                float k = it.page == 0 ? Mathf.Clamp01((t - (MenuAt + MenuGap * i)) / 0.18f) : 0f;
                it.root.gameObject.SetActive(k > 0f);
                it.root.localScale = it.restScale * Mathf.Max(0.001f, Mathf.SmoothStep(0f, 1f, k));
            }
            if (t > IntroEnd + 1f) foreach (var it in items) if (it.root) { it.root.localScale = it.restScale; it.root.gameObject.SetActive(it.page == 0); }
        }

        /// <summary>标题两个词（中英两组）在开场之后轻轻漂浮，各自错开（编号接在菜单项后面，和纸片不同步）。</summary>
        void FloatTitle()
        {
            float w = FloatW; if (w <= 0f) return;
            for (int g = 0; g < 2; g++)
            {
                var cs = g == 0 ? introChars : introCharsEn; var cr = g == 0 ? charRest : charRestEn; var rr = g == 0 ? charRot : charRotEn;
                for (int i = 0; cs != null && cr != null && i < cs.Length && i < cr.Length; i++)
                {
                    if (!cs[i]) continue;
                    var fo = FloatOff(Time.time, 20 + i * 3, out float roll);
                    cs[i].localPosition = cr[i] + fo * w * 1.2f; cs[i].localRotation = rr[i] * Quaternion.Euler(0f, 0f, roll * w * 0.6f);
                }
            }
        }

        /// <summary>开场动画（时间表见上面的常量）。结束后各件停在原位，不再改。</summary>
        void PlayIntro()
        {
            float x = Intro;
            if (x > IntroEnd + 0.5f) return;
            for (int i = 0; introWipes != null && i < introWipes.Length; i++)
            {
                var w = introWipes[i]; if (!w) continue;
                w.GetPropertyBlock(mpb); mpb.SetFloat(RevealId, OutCubic(Mathf.Clamp01((x - introWipeAt[i]) / 0.4f))); w.SetPropertyBlock(mpb);
            }
            if (introInk)
            {
                introInk.GetPropertyBlock(mpb); mpb.SetFloat(RevealId, OutCubic(Mathf.Clamp01((x - InkAt) / InkDur))); introInk.SetPropertyBlock(mpb);
            }
            // 落字：从 1.8–2.2 倍、往玩家这边前冲 6 cm 的地方砸到原位，回弹略低于 1；重影慢 0.05 s、起点更大
            bool zh = Loc.Current == Loc.Lang.Zh;
            var cs = zh ? introChars : introCharsEn; var gs = zh ? introGhosts : introGhostsEn;
            var cr = zh ? charRest : charRestEn; var gr = zh ? ghostRest : ghostRestEn;
            for (int i = 0; cs != null && i < cr.Length; i++) Slam(cs[i], cr[i], x - (CharAt + CharGap * i), i == 0 ? 2.2f : 1.8f);
            for (int i = 0; gs != null && i < gr.Length; i++) Slam(gs[i], gr[i], x - (CharAt + CharGap * i + 0.05f), i == 0 ? 2.6f : 2.2f);
            if (titleEn)
            {
                float k = Mathf.Clamp01((x - EnAt) / 0.35f);
                titleEn.transform.localScale = enScale * Mathf.Max(0.001f, OutCubic(k));
                titleEn.transform.localPosition = enRest + Vector3.down * (0.012f * (1f - OutCubic(k)));
            }
            if (introSeal)
            {
                float k = Mathf.Clamp01((x - SealAt) / 0.22f);
                introSeal.gameObject.SetActive(k > 0f);
                introSeal.localScale = sealScale * Mathf.LerpUnclamped(2.4f, 1f, OutBack(k));
            }
        }

        static void Slam(Transform t, Vector3 rest, float x, float s0)
        {
            if (!t) return;
            float k = Mathf.Clamp01(x / CharDur);
            t.gameObject.SetActive(x > 0f);
            float e = OutBack(k);
            t.localScale = Vector3.one * Mathf.LerpUnclamped(s0, 1f, e);
            t.localPosition = rest + Vector3.forward * (0.06f * (1f - Mathf.Clamp01(e)));
        }

        /// <summary>执行动作（玩家按下、键盘、测试都走这里；编辑器测试可反射调用）。</summary>
        public void FireAction(Action a) => Fire(a);
        /// <summary>编辑器测试：选第 k 个时代。</summary>
        readonly System.Collections.Generic.List<Ray> rays = new();
        public void PickEra(int k) { pickEra = k; Fire(Action.EraPick); }
        int pickEra = -1;
        void Fire(Action a)
        {
            switch (a)
            {
                case Action.Language: Loc.Current = Loc.Current == Loc.Lang.Zh ? Loc.Lang.En : Loc.Lang.Zh; break;
                case Action.Settings: page = 1; if (sound) sound.Cue("page"); break;
                case Action.Back: page = 0; if (sound) sound.Cue("page"); break;
                // 设置里的“教学”：直接带着新手引导开一局（确保重置 Done/Seen 重新走 5 步教学）
                case Action.Tutorial: Tutorial.Done = false; Tutorial.Seen = false; pendingBy = Action.Tutorial; Fire(Action.Begin); break;
                case Action.Replace: ReplaceRequested = true; Fire(Action.Begin); break;
                case Action.Speed: Settings.SpeedLevel++; break;
                case Action.Era: page = 2; ShowLang(); if (sound) sound.Cue("page"); break;
                case Action.EraPick:
                    if (pickEra >= 0 && !Settings.Ready(pickEra))
                    {
                        // 还没做的时代：亮“敬请期待”，留在这一页
                        foreach (var it in items) if (it.era == pickEra) it.soonUntil = Time.time + SoonTime;
                        soonCheck = Time.time + SoonTime + 0.05f; ShowLang(); if (sound) sound.Cue("hover"); break;
                    }
                    // 12-15：五套时代只留在“演示”里——主菜单“演示”先进这一页，选好时代直接开演示局
                    if (pickEra >= 0) { Settings.Era = pickEra; PlayerPrefs.Save(); } ShowLang(); if (sound) sound.Cue("stamp"); Fire(Action.Demo); break;
                case Action.Dim: Settings.DimLevel++; dim = Settings.Dim; break;
                case Action.Quit: if (!Application.isEditor) Application.Quit(); break;
                case Action.PieceLib:
                    if (Started || outT >= 0f) return;
                    ToLibrary = true; outT = 0f; if (sound) sound.Cue("page");
                    OnPieceLib?.Invoke();
                    break;
                // 11-19 用户：现在这版（单局对战）是“演示”；“出征”进玩法版（肉鸽战役，WarTable.Campaign）。教学走演示那一局
                // 12-15 用户：「演示」分二级页（第 3 页）——推塔（原单局人机）/ 沙盘对战 / 返回
                case Action.Demo: page = 3; if (sound) sound.Cue("page"); break;
                case Action.Moba: pendingBy = Action.Demo; Fire(Action.Begin); break;   // 推塔仍按 StartedBy == Demo 走原单局流程
                case Action.Skirmish:
                case Action.Begin:
                    if (Started) return;
                    StartedBy = pendingBy ?? a; pendingBy = null;
                    Started = true; outT = 0f;
                    if (hero) { hero.Raise(); if (sound) sound.Cue("tom"); }   // 11-18 用户：点出征后要有个效果 → 主角把军旗举过头顶，一声战鼓；封面多留 1.1 秒再收
                    OnBegin?.Invoke();
                    break;
            }
        }

        /// <summary>开始：停 0.3 秒，整件缩小淡出（0.7 秒），罩子同时淡掉。</summary>
        void Leave(float dt)
        {
            outT += dt;
            float hold = hero && !ToLibrary ? 1.4f : 0.3f;
            float s = outT < hold ? 1f : 1f - Mathf.SmoothStep(0, 1, (outT - hold) / 0.7f);
            transform.localScale = Vector3.one * Mathf.Max(0.001f, s);
            if (outT > hold + 0.9f && dimNow <= 0f) gameObject.SetActive(false);
        }
    }
}
