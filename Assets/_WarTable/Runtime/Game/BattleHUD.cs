using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WarTable.Campaign;
using WarTable.Command;
using WarTable.Sim;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 实战空间战术 HUD：解决“头显里看不到当前阶段、不知道下一步干什么、分不清谁在赢、指令回执听不到”的核心上手痛点。
    /// 包含四个极轻量且贴合《Tripo craft》藏青/哑金/象牙白美术风格的空间模块：
    ///   1. 顶部战术状态条：当前阶段徽章 + 双方实时兵力对比条 + 动态一句话操作指南；
    ///   2. 战报 / 指令回执弹窗：把 BattleCommand.Say（主将阵亡、军令回执、拒绝原因）实时呈现到头显中；
    ///   3. 战役节点悬浮铭牌：在作战地图上指向发光节点时，直接说明该节点类型与作用；
    ///   4. 部队旗牌人数与兵力条：紧贴每面旗牌下方显示存活人数与当前编队兵力比例。
    /// </summary>
    public class BattleHUD : MonoBehaviour
    {
        public WarGame game;
        public MRInput mr;
        public Transform editorEye;
        [Tooltip("场景静态引用的 MR UGUI 材质，防止 IL2CPP/Build 裁剪 WarTable/HudUI 着色器")]
        public Material uiMat, uiTopMat;
        public Font uiFont;

        static Font sharedFont;
        static Material sharedMat;
        static Material sharedTopMat;

        // 12-08 战锤写实（BoardLook.Grim）：去手游感——深海军蓝底 + 亮金框 → 暗石磨砂底 + 做旧青铜框 + 羊皮纸字；蓝红阵营色压一档饱和
        static bool G => BoardLook.Grim;
        static Color ColNavy => G ? new Color(0.07f, 0.064f, 0.058f, 0.92f) : new Color(0.065f, 0.09f, 0.155f, 0.90f);
        static Color ColNavyAlert => G ? new Color(0.24f, 0.07f, 0.05f, 0.94f) : new Color(0.28f, 0.08f, 0.07f, 0.94f);
        static Color ColGold => G ? new Color(0.62f, 0.50f, 0.30f, 0.95f) : new Color(0.89f, 0.74f, 0.44f, 0.95f);
        static Color ColIvory => G ? new Color(0.91f, 0.86f, 0.73f, 1f) : new Color(0.96f, 0.93f, 0.86f, 1f);
        static Color ColSub => G ? new Color(0.84f, 0.74f, 0.54f, 1f) : new Color(0.92f, 0.82f, 0.60f, 1f);
        static Color ColBlue => G ? new Color(0.30f, 0.48f, 0.76f, 1f) : new Color(0.26f, 0.56f, 0.95f, 1f);
        static readonly Color TxtBlue = new Color(0.62f, 0.84f, 1f, 1f), TxtRed = new Color(1f, 0.62f, 0.56f, 1f);
        static Color ColRed => G ? new Color(0.70f, 0.20f, 0.15f, 1f) : new Color(0.84f, 0.24f, 0.19f, 1f);
        static Color ColTrack => G ? new Color(0.12f, 0.11f, 0.10f, 0.88f) : new Color(0.14f, 0.17f, 0.24f, 0.88f);
        static Color ColBadgeBg => G ? new Color(0.17f, 0.15f, 0.12f, 0.96f) : new Color(0.14f, 0.21f, 0.35f, 0.96f);
        static Color PanelDark(Color navy) => G ? new Color(0.065f, 0.06f, 0.055f, navy.a) : navy;

        /// <summary>加载项目内置开源中文字体（思源宋体 Bold），若缺失则退回系统动态中文字体。</summary>
        public static Font LoadUIFont()
        {
            if (sharedFont) return sharedFont;
            sharedFont = Resources.Load<Font>("Fonts/WarTableUI");
            if (!sharedFont)
            {
                sharedFont = Font.CreateDynamicFontFromOSFont(
                    new[] { "Noto Sans CJK SC", "Source Han Sans CN", "PingFang SC", "DroidSansFallback", "Roboto", "Arial" }, 32);
            }
            if (!sharedFont) sharedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return sharedFont;
        }

        /// <summary>创建 MR 透视与双目立体兼容的 UGUI 材质。</summary>
        public static Material CreateUIMaterial(bool alwaysOnTop = false)
        {
            ref var slot = ref (alwaysOnTop ? ref sharedTopMat : ref sharedMat);
            if (slot) return slot;
            var sh = Shader.Find("WarTable/HudUI") ?? Shader.Find("UI/Default");
            slot = new Material(sh) { name = alwaysOnTop ? "M_HudUI_Top" : "M_HudUI" };
            if (alwaysOnTop && slot.HasProperty("_ZTest"))
            {
                slot.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Always);
                slot.renderQueue = 3190;
            }
            return slot;
        }

        // ── 顶部战术条
        Canvas topCanvas;
        RectTransform topRect;
        Image topBg, topBorder, badgeBg, meBar, foeBar, barBg, toastBg, toastBorder;
        Image sepLine, sepTopLine, mobaPanelBg, meritTrack, meritFill;
        Text badgeText, meText, foeText, guideText, toastText, meritText, mobaIntelText;
        Image pauseFrame;
        Text pauseText;
        Image lanFrame;
        Text lanText;
        GameObject barGroup, toastGroup, mobaRowGroup;
        readonly List<Image> mobaDummyRefs = new();

        /// <summary>仅供编辑器无头截屏工具绑定临时战局快照渲染顶栏 HUD，常规游玩为 null。</summary>
        [System.NonSerialized] public (Battle battle, BattleCommand cmd, float elapsed, bool deploying)? CaptureOverride;

        // ── 战役节点悬浮铭牌
        Canvas nodeCanvas;
        RectTransform nodeRect;
        Text nodeTitle, nodeDesc;
        Text campStats;
        MapNode preview;

        // ── 部队旗牌人数与迷你兵力条（按 team+group 复用）
        class UnitStrip
        {
            public GameObject root;
            public Canvas canvas;
            public Image fill;
            public Text countText;
            public int lastCount = -1;
            public bool lastMoba;
            public Loc.Lang lastLang;
            public string lastStance = "";
        }
        readonly Dictionary<string, UnitStrip> unitStrips = new();

        RectTransform barGroupRt, toastGroupRt;
        int lastMsgSeq = -1;
        float toastUntil = -9f;
        bool toastAlert;
        string toastStr = "";
        bool built;

        int lastLayoutMode = -1;
        bool lastSkirmish;
        static readonly Color Enamel = new(.09f, .17f, .20f, .98f);
        float lastMeRatio = -1f, lastMeritFrac = -1f, nextIntelTick;
        Color lastTopBgCol = new(-1f, -1f, -1f, -1f), lastGuideCol = new(-1f, -1f, -1f, -1f);
        Color lastMeritFillCol = new(-1f, -1f, -1f, -1f), lastMeritTxtCol = new(-1f, -1f, -1f, -1f);
        Color lastToastBgCol = new(-1f, -1f, -1f, -1f), lastToastTxtCol = new(-1f, -1f, -1f, -1f);

        static void SetText(Text t, string v) { v = KeyHint.Strip(v); if (t && t.text != v) t.text = v; }

        Transform Eye => mr && mr.Active ? mr.cam.transform : (FlyCam.On && FlyCam.Cam ? FlyCam.Cam.transform : editorEye);

        void Awake()
        {
            if (uiFont && !sharedFont) sharedFont = uiFont;
            if (uiMat && !sharedMat) sharedMat = uiMat;
            if (uiTopMat && !sharedTopMat) sharedTopMat = uiTopMat;
        }

        void Build()
        {
            if (built) return;
            built = true;
            if (uiFont && !sharedFont) sharedFont = uiFont;
            if (uiMat && !sharedMat) sharedMat = uiMat;
            if (uiTopMat && !sharedTopMat) sharedTopMat = uiTopMat;
            var font = LoadUIFont();
            var mat = CreateUIMaterial(true);
            var matTop = mat;

            // 1. 顶部战术状态条（兼容普通/战役模式与 MOBA 增强战略情报行；始终置顶以防 3D 巨神/特效遮字）
            (topCanvas, topRect) = MakeCanvas("HUD_TopBar", 980f, 270f, 0.00068f, 40);
            topBorder = MakePanel(topRect, "Border", new Vector2(0, 32), new Vector2(960, 146), ColGold, mat);
            topBg = MakePanel(topRect, "Bg", new Vector2(0, 32), new Vector2(952, 138), ColNavy, mat);
            pauseFrame = MakePanel(topRect, "PauseExit", new Vector2(610, 32), new Vector2(212, 90), Color.white, mat);
            pauseFrame.sprite = SkirmishInlay.Plaque(false);
            pauseText = MakeText(pauseFrame.rectTransform, "Label", Vector2.zero, new Vector2(162, 48), font, 28, ColIvory, TextAnchor.MiddleCenter, mat);
            pauseText.horizontalOverflow = HorizontalWrapMode.Overflow;
            if (game.pause) game.pause.HudButton = pauseFrame.rectTransform;
            lanFrame = MakePanel(topRect, "LanMatch", new Vector2(-624, 32), new Vector2(240, 90), Color.white, mat);
            lanFrame.sprite = SkirmishInlay.Plaque(false);
            lanText = MakeText(lanFrame.rectTransform, "Label", Vector2.zero, new Vector2(181, 48), font, 34, ColIvory, TextAnchor.MiddleCenter, mat);
            lanText.resizeTextForBestFit = true;
            lanText.resizeTextMinSize = 20;
            lanText.resizeTextMaxSize = 34;
            lanFrame.gameObject.SetActive(false);

            // 上行左侧：阶段 / 波次徽章
            badgeBg = MakePanel(topBg.rectTransform, "BadgeBg", new Vector2(-362, 32), new Vector2(204, 50), ColBadgeBg, mat);
            badgeText = MakeText(badgeBg.rectTransform, "BadgeText", Vector2.zero, new Vector2(196, 46), font, 26, ColGold, TextAnchor.MiddleCenter, mat);
            badgeText.resizeTextForBestFit = true;
            badgeText.resizeTextMinSize = 15;
            badgeText.resizeTextMaxSize = 25;
            campStats = MakeText(topBg.rectTransform, "CampaignStats", new Vector2(110, 32), new Vector2(685, 50),
                font, 25, ColIvory, TextAnchor.MiddleCenter, mat);
            campStats.resizeTextForBestFit = true;
            campStats.resizeTextMinSize = 16;
            campStats.resizeTextMaxSize = 25;

            // 上行中右：敌我兵力对比条
            barGroup = new GameObject("ForceBar");
            barGroupRt = barGroup.AddComponent<RectTransform>();
            barGroupRt.SetParent(topBg.rectTransform, false);
            barGroupRt.anchoredPosition = new Vector2(110, 32);
            barGroupRt.sizeDelta = new Vector2(700, 50);

            meText = MakeText(barGroupRt, "MeText", new Vector2(-248, 0), new Vector2(180, 44), font, 26, TxtBlue, TextAnchor.MiddleRight, mat);
            foeText = MakeText(barGroupRt, "FoeText", new Vector2(248, 0), new Vector2(180, 44), font, 26, TxtRed, TextAnchor.MiddleLeft, mat);
            barBg = MakePanel(barGroupRt, "BarTrack", Vector2.zero, new Vector2(300, 22), ColTrack, mat);
            meBar = MakeFillBar(barBg.rectTransform, "MeFill", true, ColBlue, mat);
            foeBar = MakeFillBar(barBg.rectTransform, "FoeFill", false, ColRed, mat);

            // MOBA 中行：天剑军功充能条 + 拆塔 / 战旗 / 补给营 / 主堡状态
            sepTopLine = MakePanel(topBg.rectTransform, "SepTop", new Vector2(0, 30), new Vector2(932, 2), new Color(ColGold.r, ColGold.g, ColGold.b, 0.25f), mat);
            mobaRowGroup = new GameObject("MobaRow");
            var mrr = mobaRowGroup.AddComponent<RectTransform>();
            mrr.SetParent(topBg.rectTransform, false);
            mrr.anchoredPosition = new Vector2(0, 4);
            mrr.sizeDelta = new Vector2(944, 44);
            mobaPanelBg = MakePanel(mrr, "MobaRowBg", Vector2.zero, new Vector2(936, 42), PanelDark(new Color(0.045f, 0.065f, 0.12f, 0.82f)), mat);

            meritTrack = MakePanel(mrr, "MeritTrack", new Vector2(-332, 0), new Vector2(256, 30), ColTrack, mat);
            var mfGo = new GameObject("MeritFill");
            var mfr = mfGo.AddComponent<RectTransform>();
            mfr.SetParent(meritTrack.rectTransform, false);
            mfr.anchorMin = new Vector2(0f, 0f);
            mfr.anchorMax = new Vector2(0.02f, 1f);
            mfr.offsetMin = new Vector2(2f, 2f);
            mfr.offsetMax = new Vector2(-2f, -2f);
            meritFill = mfGo.AddComponent<Image>();
            meritFill.color = new Color(0.24f, 0.80f, 0.96f, 1f);
            meritFill.material = mat;
            meritFill.raycastTarget = false;
            meritText = MakeText(meritTrack.rectTransform, "MeritText", Vector2.zero, new Vector2(248, 28), font, 20, ColIvory, TextAnchor.MiddleCenter, mat);
            meritText.resizeTextForBestFit = true; meritText.resizeTextMinSize = 13; meritText.resizeTextMaxSize = 20;
            meritText.transform.SetAsLastSibling();

            mobaIntelText = MakeText(mrr, "MobaIntel", new Vector2(138, 0), new Vector2(656, 28), font, 21, ColIvory, TextAnchor.MiddleCenter, mat);
            mobaIntelText.supportRichText = true;
            mobaIntelText.verticalOverflow = VerticalWrapMode.Truncate;
            mobaIntelText.resizeTextForBestFit = true; mobaIntelText.resizeTextMinSize = 13; mobaIntelText.resizeTextMaxSize = 21;
            mobaRowGroup.SetActive(false);
            sepTopLine.gameObject.SetActive(false);

            // 分隔细金线
            sepLine = MakePanel(topBg.rectTransform, "Sep", new Vector2(0, -1), new Vector2(910, 2), new Color(ColGold.r, ColGold.g, ColGold.b, 0.32f), mat);

            // 下行：一句话实时操作指引（禁纵向溢出，防止中文换行顶入中行）
            guideText = MakeText(topBg.rectTransform, "GuideText", new Vector2(0, -34), new Vector2(912, 58), font, 24, ColIvory, TextAnchor.MiddleCenter, mat);
            guideText.verticalOverflow = VerticalWrapMode.Truncate;
            guideText.resizeTextForBestFit = true;
            guideText.resizeTextMinSize = 15;
            guideText.resizeTextMaxSize = 24;

            // 战报 / 指令回执弹窗（位于主条下方）
            toastGroup = new GameObject("Toast");
            toastGroupRt = toastGroup.AddComponent<RectTransform>();
            toastGroupRt.SetParent(topRect, false);
            toastGroupRt.anchoredPosition = new Vector2(0, -76);
            toastGroupRt.sizeDelta = new Vector2(800, 56);
            toastBorder = MakePanel(toastGroupRt, "ToastBorder", Vector2.zero, new Vector2(800, 56), ColGold, mat);
            toastBg = MakePanel(toastGroupRt, "ToastBg", Vector2.zero, new Vector2(792, 48), ColNavy, mat);
            toastText = MakeText(toastBg.rectTransform, "ToastText", Vector2.zero, new Vector2(764, 42), font, 25, ColSub, TextAnchor.MiddleCenter, mat);
            toastText.resizeTextForBestFit = true;
            toastText.resizeTextMinSize = 17;
            toastText.resizeTextMaxSize = 25;
            toastGroup.SetActive(false);

            // 2. 战役节点悬浮铭牌（460 x 116，缩放到约 0.25m x 0.064m）
            (nodeCanvas, nodeRect) = MakeCanvas("HUD_CampNode", 460f, 116f, 0.00054f, 60);
            MakePanel(nodeRect, "NBorder", Vector2.zero, new Vector2(460, 116), ColGold, matTop);
            var nbg = MakePanel(nodeRect, "NBg", Vector2.zero, new Vector2(452, 108), PanelDark(new Color(0.06f, 0.085f, 0.15f, 0.95f)), matTop);
            nodeTitle = MakeText(nbg.rectTransform, "NTitle", new Vector2(0, 22), new Vector2(428, 46), font, 30, ColGold, TextAnchor.MiddleCenter, matTop);
            nodeTitle.resizeTextForBestFit = true;
            nodeTitle.resizeTextMinSize = 18;
            nodeTitle.resizeTextMaxSize = 30;
            nodeDesc = MakeText(nbg.rectTransform, "NDesc", new Vector2(0, -24), new Vector2(428, 42), font, 22, ColIvory, TextAnchor.MiddleCenter, matTop);
            nodeDesc.resizeTextForBestFit = true;
            nodeDesc.resizeTextMinSize = 16;
            nodeDesc.resizeTextMaxSize = 22;
            nodeCanvas.gameObject.SetActive(false);
        }

        (Canvas, RectTransform) MakeCanvas(string name, float w, float h, float scale, int sortOrder)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var c = go.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            c.sortingOrder = sortOrder;
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(w, h);
            rt.localScale = Vector3.one * scale;
            return (c, rt);
        }

        internal static Text MakeLanSign(Transform parent)
        {
            var canvas = new GameObject("LanSign", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 55;
            var rt = (RectTransform)canvas.transform;
            rt.SetParent(parent, false);
            rt.localPosition = new Vector3(0f, .054f, -.017f);
            rt.localRotation = Quaternion.Euler(43f, 180f, 0f);
            rt.localScale = Vector3.one * .0004f;
            rt.sizeDelta = new Vector2(242, 84);
            var mat = CreateUIMaterial();
            MakePanel(rt, "Rim", Vector2.zero, rt.sizeDelta, Color.white, mat).sprite = SkirmishInlay.Plaque(false);
            var text = MakeText(rt, "Label", Vector2.zero, new Vector2(182, 54), LoadUIFont(), 40, ColIvory, TextAnchor.MiddleCenter, mat);
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 22;
            text.resizeTextMaxSize = 40;
            return text;
        }

        static Image MakePanel(Transform parent, string name, Vector2 pos, Vector2 size, Color color, Material mat)
        {
            var go = new GameObject(name);
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            img.color = color;
            img.material = mat;
            img.raycastTarget = false;
            return img;
        }

        static Image MakeFillBar(Transform parent, string name, bool fromLeft, Color color, Material mat)
        {
            var go = new GameObject(name);
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(fromLeft ? 0f : 0.5f, 0f);
            rt.anchorMax = new Vector2(fromLeft ? 0.5f : 1f, 1f);
            rt.offsetMin = new Vector2(2f, 2f);
            rt.offsetMax = new Vector2(-2f, -2f);
            var img = go.AddComponent<Image>();
            img.color = color;
            img.material = mat;
            img.raycastTarget = false;
            return img;
        }

        static Text MakeText(Transform parent, string name, Vector2 pos, Vector2 size, Font font, int fontSize, Color color, TextAnchor align, Material mat)
        {
            var go = new GameObject(name);
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var txt = go.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.color = color;
            txt.alignment = align;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.material = mat;
            txt.raycastTarget = false;
            return txt;
        }

        UnitStrip GetUnitStrip(string key)
        {
            if (unitStrips.TryGetValue(key, out var s)) return s;
            var font = LoadUIFont();
            var mat = CreateUIMaterial(false);
            var (c, rt) = MakeCanvas("UnitStrip_" + key, 178f, 36f, 0.00032f, 35);
            MakePanel(rt, "Bg", Vector2.zero, new Vector2(178, 36), PanelDark(new Color(0.06f, 0.08f, 0.14f, 0.88f)), mat);
            var track = MakePanel(rt, "Track", new Vector2(36, 0), new Vector2(88, 12), ColTrack, mat);
            var fillGo = new GameObject("Fill");
            var frt = fillGo.AddComponent<RectTransform>();
            frt.SetParent(track.rectTransform, false);
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = new Vector2(1, 1);
            frt.offsetMax = new Vector2(-1, -1);
            var fill = fillGo.AddComponent<Image>();
            fill.color = ColBlue;
            fill.material = mat;
            fill.raycastTarget = false;
            var txt = MakeText(rt, "Count", new Vector2(-46, 0), new Vector2(80, 32), font, 19, ColIvory, TextAnchor.MiddleCenter, mat);
            txt.resizeTextForBestFit = true; txt.resizeTextMinSize = 13; txt.resizeTextMaxSize = 20;
            s = new UnitStrip { root = c.gameObject, canvas = c, fill = fill, countText = txt };
            unitStrips[key] = s;
            return s;
        }

        /// <summary>供 WTCapture 无头抓帧前主动将 HUD 刷新对齐到指定相机与沙盘。</summary>
        public void CaptureRefreshNow(Transform eye)
        {
            if (!eye || !game || !game.board) return;
            Build();
            if (!topCanvas.gameObject.activeSelf) topCanvas.gameObject.SetActive(true);
            UpdateTopBar(eye);
        }

        void LateUpdate()
        {
            if (!game || !game.board) return;
            Build();
            var eye = Eye;
            bool paused = game.pause && game.pause.Open;
            bool showTop = eye && !paused && ((CaptureOverride.HasValue) || (game.Now != WarGame.Phase.Cover && game.Now != WarGame.Phase.Over))
                           && game.board.gameObject.activeInHierarchy;

            if (topCanvas.gameObject.activeSelf != showTop) topCanvas.gameObject.SetActive(showTop);
            if (showTop) UpdateTopBar(eye);

            UpdateCampNodeTip(eye, !paused && game.Now == WarGame.Phase.Camp);
            UpdateUnitStrips(eye, !paused && (game.Now == WarGame.Phase.Deploy || game.Now == WarGame.Phase.Fight));
        }

        void UpdateTopBar(Transform eye)
        {
            bool zh = Loc.Current == Loc.Lang.Zh;
            bool canPause = game.pause && game.pause.Available && !CaptureOverride.HasValue;
            // 12-18：非联机状态开战后隐藏「联机 1v1」按钮，防止战斗中途误导；联机入口已同步收编到主菜单「更多玩法」
            bool showLan = canPause && game.SkirmishMode && game.Lan && !(game.armory && game.armory.IsOpen)
                           && (game.Now == WarGame.Phase.Deploy || (game.Now == WarGame.Phase.Fight && Net.LanSession.Linked));
            if (lanFrame.gameObject.activeSelf != showLan) lanFrame.gameObject.SetActive(showLan);
            if (game.pause) game.pause.LanButton = showLan && !Net.LanSession.Fighting ? lanFrame.rectTransform : null;
            if (showLan)
            {
                SetText(lanText, game.LanLabel(zh));
                bool hot = game.pause.LanHot;
                lanFrame.sprite = SkirmishInlay.Plaque(hot || game.ConfirmingLan);
                lanFrame.color = game.ConfirmingLan ? new Color(1f, .72f, .56f) : Color.white;
                lanText.color = hot || game.ConfirmingLan ? ColNavy : ColIvory;
            }
            if (pauseFrame.gameObject.activeSelf != canPause) pauseFrame.gameObject.SetActive(canPause);
            if (canPause)
            {
                pauseText.fontSize = zh ? 28 : 23;
                SetText(pauseText, zh ? "暂停 / 退出" : "Pause / Exit");
                pauseFrame.sprite = SkirmishInlay.Plaque(game.pause.HudHot);
                pauseText.color = game.pause.HudHot ? ColNavy : ColIvory;
            }
            bool imm = game.tray && game.tray.Immersive;
            bool room = game.tray && game.tray.RoomTable;
            bool skyHud = imm || room;
            float scaleK = game.board.lossyScale.x / BoardMap.BoardScale;
            var cmap = game.campaign ? game.campaign.Map : null;
            bool nearBand = !skyHud && !CaptureOverride.HasValue && game.Now == WarGame.Phase.Camp && cmap && cmap.isActiveAndEnabled && cmap.Ledger;
            if (nearBand)
            {
                // 12-17 需求 §2：战役地图阶段，兵力编成表浮到远侧上方；章节 / 进度 / 提示 / 暂停这块挪到近侧
                // （原来印编成表的那条空出来），略高于桌面、正对玩家
                var pos = cmap.NearBandWorld + game.board.up * (0.05f * scaleK);
                topCanvas.transform.position = pos;
                var look = pos - eye.position;
                if (look.sqrMagnitude > 1e-4f) topCanvas.transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
                bool desktopMonitor = !(mr && mr.Active);
                topRect.localScale = Vector3.one * (desktopMonitor
                    ? Mathf.Lerp(0.00052f, 0.00078f, Mathf.InverseLerp(0.85f, 1.85f, look.magnitude))
                    : Mathf.Clamp(look.magnitude * 0.0007f, 0.0004f, 0.00065f));
            }
            else if (skyHud)
            {
                // 亲临 2.0 / 4m MR 巨台：战况栏退至远高空天际轻盈悬浮（不再遮挡前方战场或地台视界）
                var fwd = eye.forward; fwd.y = 0; if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward; fwd.Normalize();
                var pos = eye.position + fwd * 1.85f + Vector3.up * 0.58f;
                topCanvas.transform.position = pos;
                topCanvas.transform.rotation = Quaternion.LookRotation(pos - eye.position, Vector3.up);
                topRect.localScale = Vector3.one * 0.00048f;
            }
            else
            {
                // 桌面模式：稳立在沙盘远侧边缘上方并随视距动态放大，MOBA 额外上抬避免下方警告条压盖敌红堡主旗
                bool desktopMonitor = !(mr && mr.Active);
                bool mobaExtra = game.Battle?.Moba != null;
                float farZ = -(BoardMap.HalfZ * BoardMap.Yard + 0.05f);
                float liftY = (desktopMonitor ? 0.43f : 0.30f) + (mobaExtra ? 0.055f : 0f);
                var pos = game.board.TransformPoint(BoardMap.NearLocal(new Vector3(0f, liftY, farZ)));
                pos.y = Mathf.Max(pos.y, game.board.position.y + ((desktopMonitor ? 0.43f : 0.27f) + (mobaExtra ? 0.055f : 0f)) * scaleK);
                topCanvas.transform.position = pos;
                var look = pos - eye.position;
                if (look.sqrMagnitude > 1e-4f) topCanvas.transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
                float baseScale = 0.00072f;
                if (desktopMonitor)
                {
                    float dist = Vector3.Distance(eye.position, pos);
                    baseScale = Mathf.Lerp(0.00078f, 0.00138f, Mathf.InverseLerp(0.85f, 1.85f, dist));
                }
                float scale = baseScale * Mathf.Clamp(scaleK, 0.75f, 1.35f);
                if (!desktopMonitor)
                    scale = Mathf.Clamp(look.magnitude * 0.00070f, 0.00058f, 0.00142f);
                topRect.localScale = Vector3.one * scale;
            }

            var b = CaptureOverride?.battle ?? game.Battle;
            var cmd = CaptureOverride?.cmd ?? game.Command;
            bool inDeploy = CaptureOverride.HasValue ? CaptureOverride.Value.deploying : game.Now == WarGame.Phase.Deploy;
            bool inFight = CaptureOverride.HasValue ? !CaptureOverride.Value.deploying : game.Now == WarGame.Phase.Fight;
            bool inBattle = (inDeploy || inFight) && b != null && cmd != null;
            bool onMap = !CaptureOverride.HasValue && game.Now == WarGame.Phase.Camp && game.campaign && game.campaign.Run != null;
            if (campStats.gameObject.activeSelf != onMap) campStats.gameObject.SetActive(onMap);
            if (onMap)
            {
                var run = game.campaign.Run;
                int step = run.at < 0 ? 0 : run.Node(run.at).layer + 1;
                campStats.rectTransform.anchoredPosition = new Vector2(110, skyHud ? 0 : 32);
                SetText(campStats, zh
                    ? $"进度 {step}/{MapGen.Layers}    在营 {run.Total(run.roster)}    伤员 {run.Total(run.wounded)}    星晶 {run.crystals}"
                    : $"{step}/{MapGen.Layers}    Ready {run.Total(run.roster)}    Wounded {run.Total(run.wounded)}    Crystals {run.crystals}");
            }
            bool isMoba = inBattle && b!.Moba != null;
            bool controls = isMoba && !cmd!.Automatic;
            if (barGroup.activeSelf != inBattle) barGroup.SetActive(inBattle);
            if (mobaRowGroup.activeSelf != controls) mobaRowGroup.SetActive(controls);
            if (sepTopLine.gameObject.activeSelf != controls) sepTopLine.gameObject.SetActive(controls);

            // 动态切换四态布局（0=经典桌面 / 1=MOBA桌面 / 2=天际极简MOBA横条 / 3=天际极简经典横条）
            int wantMode = skyHud ? (controls ? 2 : 3) : (controls ? 1 : 0);
            if (wantMode != lastLayoutMode || lastSkirmish != game.SkirmishMode)
            {
                lastSkirmish = game.SkirmishMode;
                foreach (var panel in new[] { topBg, topBorder, toastBg, toastBorder })
                {
                    panel.sprite = lastSkirmish ? SkirmishInlay.Strip : null;
                    panel.type = lastSkirmish ? Image.Type.Sliced : Image.Type.Simple;
                }
                badgeBg.color = lastSkirmish ? new Color(.03f,.09f,.12f,.65f) : ColBadgeBg;
                badgeText.color = lastSkirmish ? new Color(.95f,.80f,.54f) : ColGold;
                lastLayoutMode = wantMode;
                bool showGuide = !skyHud;
                if (guideText.gameObject.activeSelf != showGuide) guideText.gameObject.SetActive(showGuide);
                if (sepLine.gameObject.activeSelf != showGuide) sepLine.gameObject.SetActive(showGuide);
                var borderCol = lastSkirmish ? new Color(.76f,.58f,.33f) : ColGold; borderCol.a = skyHud ? 0.56f : 0.95f;
                topBorder.color = borderCol;
                var mobaPanelCol = PanelDark(new Color(0.045f, 0.065f, 0.12f, skyHud ? 0.45f : 0.82f));
                mobaPanelBg.color = mobaPanelCol;

                if (wantMode == 2)
                {
                    // 亲临 MOBA 精简两行天际横条（隐藏底部多行教学黑框）
                    topBorder.rectTransform.anchoredPosition = new Vector2(0, 44);
                    topBorder.rectTransform.sizeDelta = new Vector2(980, 124);
                    topBg.rectTransform.anchoredPosition = new Vector2(0, 44);
                    topBg.rectTransform.sizeDelta = new Vector2(972, 116);
                    badgeBg.rectTransform.anchoredPosition = new Vector2(-342, 26);
                    badgeBg.rectTransform.sizeDelta = new Vector2(260, 46);
                    barGroupRt.anchoredPosition = new Vector2(138, 26);
                    sepTopLine.rectTransform.anchoredPosition = new Vector2(0, -4);
                    sepTopLine.rectTransform.sizeDelta = new Vector2(932, 2);
                    mobaRowGroup.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, -30);
                    toastGroupRt.anchoredPosition = new Vector2(0, -56);
                }
                else if (wantMode == 3)
                {
                    // 亲临经典精简单行天际横条
                    topBorder.rectTransform.anchoredPosition = new Vector2(0, 32);
                    topBorder.rectTransform.sizeDelta = new Vector2(960, 78);
                    topBg.rectTransform.anchoredPosition = new Vector2(0, 32);
                    topBg.rectTransform.sizeDelta = new Vector2(952, 70);
                    badgeBg.rectTransform.anchoredPosition = new Vector2(-362, 0);
                    badgeBg.rectTransform.sizeDelta = new Vector2(204, 50);
                    barGroupRt.anchoredPosition = new Vector2(110, 0);
                    toastGroupRt.anchoredPosition = new Vector2(0, -34);
                }
                else if (wantMode == 1)
                {
                    topBorder.rectTransform.anchoredPosition = new Vector2(0, 34);
                    topBorder.rectTransform.sizeDelta = new Vector2(980, 222);
                    topBg.rectTransform.anchoredPosition = new Vector2(0, 34);
                    topBg.rectTransform.sizeDelta = new Vector2(972, 214);
                    badgeBg.rectTransform.anchoredPosition = new Vector2(-342, 72);
                    badgeBg.rectTransform.sizeDelta = new Vector2(260, 46);
                    barGroupRt.anchoredPosition = new Vector2(138, 72);
                    sepTopLine.rectTransform.anchoredPosition = new Vector2(0, 42);
                    sepTopLine.rectTransform.sizeDelta = new Vector2(932, 2);
                    mobaRowGroup.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, 16);
                    sepLine.rectTransform.anchoredPosition = new Vector2(0, -12);
                    sepLine.rectTransform.sizeDelta = new Vector2(932, 2);
                    guideText.rectTransform.anchoredPosition = new Vector2(0, -58);
                    guideText.rectTransform.sizeDelta = new Vector2(932, 76);
                    toastGroupRt.anchoredPosition = new Vector2(0, -116);
                }
                else
                {
                    topBorder.rectTransform.anchoredPosition = new Vector2(0, 32);
                    topBorder.rectTransform.sizeDelta = new Vector2(960, 146);
                    topBg.rectTransform.anchoredPosition = new Vector2(0, 32);
                    topBg.rectTransform.sizeDelta = new Vector2(952, 138);
                    badgeBg.rectTransform.anchoredPosition = new Vector2(-362, 32);
                    badgeBg.rectTransform.sizeDelta = new Vector2(204, 50);
                    barGroupRt.anchoredPosition = new Vector2(110, 32);
                    sepLine.rectTransform.anchoredPosition = new Vector2(0, -1);
                    sepLine.rectTransform.sizeDelta = new Vector2(910, 2);
                    guideText.rectTransform.anchoredPosition = new Vector2(0, -34);
                    guideText.rectTransform.sizeDelta = new Vector2(912, 58);
                    toastGroupRt.anchoredPosition = new Vector2(0, -76);
                }
            }

            string badge;
            if (controls)
            {
                if (inDeploy) badge = zh ? "备战 · 轻RTS侦察" : "RTS · DEPLOY";
                else
                {
                    int sec = Mathf.Max(0, Mathf.FloorToInt((float)b!.Time));
                    var eco0 = b.Moba!.Economy[0];
                    string rushPrefix = sec >= (int)WarTable.Sim.MobaState.RushStart ? (zh ? "决胜·" : "FINAL·") : "";
                    if (eco0.UpgradingTech)
                    {
                        int uSec = Mathf.Max(1, Mathf.CeilToInt((float)eco0.TechUpgradeRemaining));
                        badge = zh ? $"{rushPrefix}升T{eco0.TechTier + 1} {uSec}s·{sec / 60:00}:{sec % 60:00}" : $"{rushPrefix}T{eco0.TechTier + 1}({uSec}s) {sec / 60:00}:{sec % 60:00}";
                    }
                    else
                    {
                        badge = $"{rushPrefix}T{eco0.TechTier} · {sec / 60:00}:{sec % 60:00}";
                    }
                }
            }
            else
            {
                badge = game.Now switch
                {
                    WarGame.Phase.Place => zh ? "步骤 1 · 摆沙盘" : "STEP 1 · TABLE",
                    WarGame.Phase.Camp => zh ? "战役 · 作战图" : "CAMPAIGN MAP",
                    WarGame.Phase.Deploy => zh ? "布阵准备" : "DEPLOY PHASE",
                    WarGame.Phase.Fight => cmd?.Automatic != false ? (zh ? "自动战斗" : "AUTO BATTLE") : (zh ? "激战指挥" : "IN BATTLE"),
                    _ => ""
                };
            }
            if (imm)
            {
                bool followOn = game.Follow != null && game.Follow.Active;
                string viewTag = followOn
                    ? (zh ? "随军中·点地图空地解除" : "FOLLOW·TAP FREE")
                    : (game.tray && game.tray.Overlook ? (zh ? "城头俯瞰" : "BATTLEMENT") : (zh ? "贴地随军" : "GROUND"));
                badge = string.IsNullOrEmpty(badge) ? viewTag : $"{viewTag} · {badge}";
            }
            else if (room)
            {
                string roomTag = zh ? "4m MR巨台" : "4M MR FLOOR";
                badge = string.IsNullOrEmpty(badge) ? roomTag : $"{roomTag} · {badge}";
            }
            if (game.CampaignMode && game.campaign && game.campaign.Run != null && !CaptureOverride.HasValue)
            {
                var r = game.campaign.Run;
                int sec = Mathf.CeilToInt(game.campaign.Remaining);
                if (inBattle)
                {
                    var stage = inDeploy ? (zh ? "布阵" : "Deploy") : cmd?.Automatic != false ? (zh ? "自动战斗" : "Auto") : (zh ? "战斗" : "Fight");
                    badge = $"{r.chapter + 1} · {stage} {sec / 60:00}:{sec % 60:00}";
                }
                else if (game.Now == WarGame.Phase.Camp)
                    badge = zh ? $"第 {r.chapter + 1} 章 · {CampaignBriefing.Chapter(r.chapter)}" : $"Ch {r.chapter + 1} · {CampaignBriefing.Chapter(r.chapter)}";
            }
            if (game.LookingForPeer && !CaptureOverride.HasValue)
                badge = zh ? "联机匹配中" : "Matchmaking";
            else if (inDeploy && !CaptureOverride.HasValue && cmd?.Automatic == true && !game.SkirmishMode)
            {
                int sec = Mathf.CeilToInt(game.DeployRemaining);
                badge = zh ? $"{sec} 秒后开战" : $"Auto in {sec}s";
            }
            else if (inDeploy && !CaptureOverride.HasValue && game.SkirmishMode)
            {
                badge = zh ? "自由布阵" : "FREE DEPLOY";
            }
            SetText(badgeText, badge);

            if (inBattle)
            {
                int meAlive = b!.CountAlive(BattleCommand.Me, excludeRouted: true);
                int foeAlive = 0;
                if (isMoba)
                {
                    // 小兵不归旗牌编组，但应计入可见敌军总数；蓝红双方格式保持对称统一
                    foreach (var a in b.Agents)
                        if (a.Team == BattleCommand.Foe && !a.Routed && b.Moba!.Fog.IsAgentVisibleTo(0, a, b)) foeAlive++;
                    SetText(meText, zh ? $"蓝军 {meAlive}/{TeamEconomy.PopCap}" : $"OURS {meAlive}/{TeamEconomy.PopCap}");
                    SetText(foeText, zh ? $"红军 {foeAlive}/{TeamEconomy.PopCap}" : $"FOE {foeAlive}/{TeamEconomy.PopCap}");
                }
                else
                {
                    foeAlive = b.CountAlive(BattleCommand.Foe, excludeRouted: true);
                    var (_, meInit, _, foeInit) = game.ForceStats();
                    SetText(meText, zh ? $"我军 {meAlive}/{meInit}" : $"OURS {meAlive}/{meInit}");
                    SetText(foeText, zh ? $"敌军 {foeAlive}/{foeInit}" : $"FOE {foeAlive}/{foeInit}");
                }
                float total = Mathf.Max(1, meAlive + foeAlive);
                float meRatio = (isMoba && foeAlive == 0) ? 0.5f : Mathf.Clamp(meAlive / total, 0.08f, 0.92f);
                // 条色跟阵营走：联机执红时左边我军条是红色
                meBar.color = BattleCommand.Me == 0 ? ColBlue : ColRed;
                foeBar.color = BattleCommand.Me == 0 ? ColRed : ColBlue;
                meText.color = BattleCommand.Me == 0 ? TxtBlue : TxtRed;
                foeText.color = BattleCommand.Me == 0 ? TxtRed : TxtBlue;
                if (Mathf.Abs(meRatio - lastMeRatio) > 0.004f)
                {
                    lastMeRatio = meRatio;
                    meBar.rectTransform.anchorMin = new Vector2(0f, 0f);
                    meBar.rectTransform.anchorMax = new Vector2(meRatio, 1f);
                    foeBar.rectTransform.anchorMin = new Vector2(meRatio, 0f);
                    foeBar.rectTransform.anchorMax = new Vector2(1f, 1f);
                }

                if (controls) UpdateMobaRow(b.Moba!, zh);
            }

            // 2. 动态一句话操作指引（亲临/4m巨台已隐藏底座大栏，同步降低顶栏底色不透明度防黑框糊脸）
            bool urgent = false;
            if (!skyHud) SetText(guideText, BuildGuide(zh, out urgent, cmd, b, inDeploy));
            Color panelColor = lastSkirmish ? Enamel : ColNavy;
            Color wantTopBg = panelColor, wantGuideCol = ColIvory;
            if (urgent)
            {
                float p = 0.5f + 0.5f * Mathf.Sin(Mathf.Floor(Time.unscaledTime * 10f) * 0.52f);
                wantTopBg = Color.Lerp(panelColor, ColNavyAlert, 0.45f + 0.45f * p);
                wantGuideCol = Color.Lerp(ColIvory, new Color(1f, 0.85f, 0.45f, 1f), p);
            }
            if (skyHud) wantTopBg.a = 0.48f;
            if (wantTopBg != lastTopBgCol) { lastTopBgCol = wantTopBg; topBg.color = wantTopBg; }
            if (wantGuideCol != lastGuideCol) { lastGuideCol = wantGuideCol; guideText.color = wantGuideCol; }

            // 3. 战报 / 指令回执弹窗
            if (cmd != null && cmd.MessageSeq != lastMsgSeq && !string.IsNullOrEmpty(cmd.Message))
            {
                lastMsgSeq = cmd.MessageSeq;
                toastStr = cmd.Message;
                toastAlert = cmd.MessageAlert;
                toastUntil = Time.time + (toastAlert ? 4.2f : 2.6f);
            }
            bool showToast = inBattle && Time.time < toastUntil && !string.IsNullOrEmpty(toastStr);
            if (toastGroup.activeSelf != showToast) toastGroup.SetActive(showToast);
            if (showToast)
            {
                SetText(toastText, toastAlert ? "⚠ " + toastStr : toastStr);
                var wantToastBg = toastAlert ? ColNavyAlert : panelColor;
                var wantToastTxt = toastAlert ? new Color(1f, 0.82f, 0.42f, 1f) : ColSub;
                if (wantToastBg != lastToastBgCol) { lastToastBgCol = wantToastBg; toastBg.color = wantToastBg; }
                if (wantToastTxt != lastToastTxtCol) { lastToastTxtCol = wantToastTxt; toastText.color = wantToastTxt; }
            }
        }

        void UpdateMobaRow(MobaState moba, bool zh)
        {
            float meritFrac = Mathf.Clamp01((float)(moba.Merit[0] / MobaState.UltimateCost));
            bool ready = meritFrac >= 0.999f;
            if (Mathf.Abs(meritFrac - lastMeritFrac) > 0.004f)
            {
                lastMeritFrac = meritFrac;
                meritFill.rectTransform.anchorMax = new Vector2(Mathf.Max(0.02f, meritFrac), 1f);
            }
            Color wantFillCol, wantTxtCol;
            if (ready)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Mathf.Floor(Time.unscaledTime * 10f) * 0.6f);
                wantFillCol = Color.Lerp(new Color(0.95f, 0.72f, 0.16f), new Color(1f, 0.92f, 0.48f), pulse);
                wantTxtCol = new Color(0.05f, 0.08f, 0.14f, 1f);
                int overPct = Mathf.FloorToInt((float)moba.Merit[0]);
                string rTxt = overPct > 100
                    ? (zh ? $"天剑 {overPct}% ★可留剑" : $"SKYBLADE {overPct}% ★BANKED")
                    : (zh ? "★天剑就绪 [G]精准瞄准!" : "★SKYBLADE READY [G]");
                SetText(meritText, rTxt);
            }
            else
            {
                wantFillCol = new Color(0.22f, 0.76f, 0.96f, 1f);
                wantTxtCol = ColIvory;
                int pct = Mathf.FloorToInt(meritFrac * 100f);
                SetText(meritText, zh ? $"天剑 {pct}% [G] (满100劈红圈)" : $"SKYBLADE {pct}% [G]");
            }
            if (wantFillCol != lastMeritFillCol) { lastMeritFillCol = wantFillCol; meritFill.color = wantFillCol; }
            if (wantTxtCol != lastMeritTxtCol) { lastMeritTxtCol = wantTxtCol; meritText.color = wantTxtCol; }

            if (!CaptureOverride.HasValue && Time.unscaledTime < nextIntelTick) return;
            nextIntelTick = Time.unscaledTime + 0.10f;

            int bt = moba.AliveTowers(0), rt = moba.AliveTowers(1);
            var kp0 = moba.KeepOf(0);
            var kp1 = moba.KeepOf(1);
            bool k0Shield = kp0 != null && !kp0.Destroyed && kp0.Shielded(moba);
            bool k1Shield = kp1 != null && !kp1.Destroyed && kp1.Shielded(moba);

            var eco = moba.Economy[0];
            int cp0 = 0;
            foreach (var cp in moba.CapturePoints) if (cp.Owner == 0) cp0++;
            string upkeepTag = eco.UpkeepLevel == 1 ? (zh ? "·税78%" : "·78%") : eco.UpkeepLevel == 2 ? (zh ? "·税56%" : "·56%") : "";

            double nowTime = (CaptureOverride?.battle ?? game.Battle)?.Time ?? moba.ColossusLastCastAt;
            string rightTag;
            if (moba.ColossusChanneling)
            {
                float rem = Mathf.Max(0f, (float)(moba.ColossusImpactTime - nowTime));
                rightTag = zh ? $"<color=#ff5a3c>⚠巨神 {rem:F1}s [G]打断</color>" : $"<color=#ff5a3c>⚠TITAN {rem:F1}s [G]</color>";
            }
            else if (!k1Shield && kp1 != null && !kp1.Destroyed)
            {
                rightTag = zh ? "<color=#ffd65a>⚠敌堡可强攻</color>" : "<color=#ffd65a>⚠KEEP OPEN</color>";
            }
            else if (!k0Shield && kp0 != null && !kp0.Destroyed)
            {
                rightTag = zh ? "<color=#ff8a7a>⚠我堡危</color>" : "<color=#ff8a7a>⚠KEEP AT RISK</color>";
            }
            else if (eco.UpgradingTech)
            {
                int secU = Mathf.Max(1, Mathf.CeilToInt((float)eco.TechUpgradeRemaining));
                rightTag = zh ? $"<color=#7be8ff>升T{eco.TechTier + 1} {secU}s</color>" : $"<color=#7be8ff>T{eco.TechTier + 1} {secU}s</color>";
            }
            else if (nowTime >= WarTable.Sim.MobaState.RushStart)
            {
                rightTag = zh ? "<color=#ffb86c>★决胜加速</color>" : "<color=#ffb86c>★FINAL RUSH</color>";
            }
            else if (!moba.ColossusAwakened && nowTime >= 100.0 && nowTime < 120.0)
            {
                int secAwaken = Mathf.Max(1, Mathf.CeilToInt((float)(120.0 - nowTime)));
                rightTag = zh ? $"<color=#ffb86c>巨神 {secAwaken}s 觉醒</color>" : $"<color=#ffb86c>Titan {secAwaken}s</color>";
            }
            else if (moba.ColossusAwakened && moba.ColossusNextCastTime > nowTime && moba.ColossusNextCastTime - nowTime <= 10.0)
            {
                int secCast = Mathf.Max(1, Mathf.CeilToInt((float)(moba.ColossusNextCastTime - nowTime)));
                rightTag = zh ? $"<color=#ff9886>巨神 {secCast}s 重砸</color>" : $"<color=#ff9886>Smash {secCast}s</color>";
            }
            else if (eco.TechTier < 3 && eco.Gold >= eco.NextTechCost())
            {
                rightTag = zh ? $"<color=#6cf2b4>[E]可升T{eco.TechTier + 1}</color>" : $"<color=#6cf2b4>[E] T{eco.TechTier + 1} READY</color>";
            }
            else
            {
                // 头显无键盘快捷键时，直接显示清晰科技状态，避免 KeyHint.Strip 去除 [E]/[H] 后粘连成「升本姿态」
                if (KeyHint.Hidden)
                    rightTag = eco.TechTier < 3
                        ? (zh ? $"<color=#b8d2f4>T{eco.TechTier} · 升本{(int)eco.NextTechCost()}金</color>" : $"<color=#b8d2f4>T{eco.TechTier} · Next {(int)eco.NextTechCost()}G</color>")
                        : (zh ? "<color=#ffd65a>★T3满科技</color>" : "<color=#ffd65a>★MAX T3</color>");
                else
                    rightTag = zh ? "<color=#b8d2f4>[E]升本 · [H]姿态</color>" : "<color=#b8d2f4>[E]Tech · [H]Stance</color>";
            }

            SetText(mobaIntelText, zh
                ? $"<b><color=#ffd65a>军费{(int)eco.Gold}(+{eco.LastNetIncomePerSec:F1}/s{upkeepTag})</color></b> | 据点<color=#6fd0ff>{cp0}/3</color> | 塔<color=#6fd0ff>{bt}</color>:<color=#ff8a7a>{rt}</color> | {rightTag}"
                : $"<b><color=#ffd65a>GOLD {(int)eco.Gold}(+{eco.LastNetIncomePerSec:F1}/s{upkeepTag})</color></b> | PTS<color=#6fd0ff>{cp0}/3</color> | TWR<color=#6fd0ff>{bt}</color>:<color=#ff8a7a>{rt}</color> | {rightTag}");
        }

        string CampaignTip(bool zh, Battle b, bool deploy)
        {
            var r = game.campaign.Run;
            var n = game.campaign.Current;
            if (game.Command != null && !game.Command.Automatic) return CampaignTipManual(zh, b, deploy, r, n);
            if (b.Boss != null)
            {
                var name = b.ExpeditionChapter switch
                {
                    0 => zh ? "黑曜熔岩巨神" : "Obsidian Colossus",
                    1 => zh ? "铁誓城主" : "The Castellan",
                    _ => zh ? "余烬机甲" : "Ember Titan"
                };
                var hint = deploy ? (zh ? "小兵将自动迎战首领，可拖动蓝旗调整阵型" : "Troops fight automatically · Adjust blue flags if needed")
                    : b.Exposed ? (zh ? "弱点暴露，受到双倍伤害" : "Exposed · Double damage")
                    : (zh ? "击败首领即可获胜" : "Defeat the boss to win");
                return $"{name}  {Mathf.CeilToInt((float)b.Boss.Hp)} / {Mathf.CeilToInt((float)b.Boss.MaxHp)}  ·  {hint}";
            }
            if (deploy)
            {
                if (game.deployGrid && game.deployGrid.Holding)
                    return game.deployGrid.HeldAimValid ? (zh ? "松手：这一队落到亮金的格子" : "Release: squad snaps to the gold square")
                                                        : (zh ? "红色 = 不能放：有部队或不在我方布阵区" : "Red = blocked: taken or outside your zone");
                if (r.formation.Count > 0 && r.formationSiege == b.Siege)
                    return zh ? "已沿用上次阵型。可从两侧备战区捏起棋子放进网格，击鼓立即开战" : "Formation restored · Pick a piece from the trays onto the grid · Drum to start";
                return zh ? "从两侧备战区捏起棋子放进网格布阵，击鼓立即开战" : "Pick a piece from the side trays onto the grid · Tap drum to start now";
            }
            if (n.kind == NodeKind.Outpost)
                return zh ? "夺取哨塔后，每场胜利额外获得 3 星晶" : "Watchtower · +3 crystals per win";
            if (b.Siege) return zh ? "攻城中 · 部队自动登城或破门" : "Siege · Troops advance automatically";
            if (b.Elite > 0) return EliteTip(b.Elite, zh, false);
            return zh ? "击溃敌军即可获胜。超时按剩余兵力决胜" : "Defeat the enemy · Most surviving troops win at timeout";
        }

        /// <summary>12-15 精英词缀提示：1 加甲 / 2 加血 / 3 援军 / 4 夜袭。manual = 亲自指挥时附带打法建议。</summary>
        static string EliteTip(int elite, bool zh, bool manual) => elite switch
        {
            1 => manual ? (zh ? "精英 · 全员加甲，尝试绕后" : "Elite · Armored · Try flanking") : (zh ? "精英守军 · 护甲提高" : "Elite · Armored"),
            2 => manual ? (zh ? "精英 · 敌军生命提高" : "Elite · Extra health") : (zh ? "精英守军 · 生命提高" : "Elite · Extra health"),
            3 => manual ? (zh ? "精英 · 敌军援军分批赶到，保留预备队" : "Elite · Reinforcements arrive in waves · Keep a reserve") : (zh ? "精英 · 敌军援军分批赶到" : "Elite · Enemy reinforcements arrive in waves"),
            _ => manual ? (zh ? "夜袭 · 敌军士气更高，先打旗手" : "Night raid · Enemy morale is high · Hit the standard first") : (zh ? "夜袭 · 敌军士气更高" : "Night raid · Enemy morale is high"),
        };

        /// <summary>12-15：亲自指挥时的战役提示（12-14 改自动作战前的原文案）。</summary>
        string CampaignTipManual(bool zh, Battle b, bool deploy, RunState r, MapNode n)
        {
            if (deploy && game.deployGrid && game.deployGrid.Holding)
                return game.deployGrid.HeldAimValid ? (zh ? "松手：这一队落到亮金的格子" : "Release: squad snaps to the gold square")
                                                    : (zh ? "红色 = 不能放：有部队或不在我方布阵区" : "Red = blocked: taken or outside your zone");
            if (b.Boss != null)
            {
                var name = b.ExpeditionChapter switch
                {
                    0 => zh ? "黑曜熔岩巨神" : "Obsidian Colossus",
                    1 => zh ? "铁誓城主" : "The Castellan",
                    _ => zh ? "余烬机甲" : "Ember Titan"
                };
                var hint = b.Siege ? (zh ? "越过城防，击败城主" : "Breach the fort and defeat the lord")
                    : b.Exposed ? (zh ? "弱点暴露，集火打断蓄力！" : "Weak spot exposed! Focus fire!")
                    : (zh ? "蓄力时集中攻击" : "Focus fire during windup");
                return $"{name}  {Mathf.CeilToInt((float)b.Boss.Hp)} / {Mathf.CeilToInt((float)b.Boss.MaxHp)}  ·  {hint}";
            }
            if (r.chapter == 0 && n.layer < 5 && !Tutorial.CampaignDone)
            {
                if (deploy && n.layer == 0 && game.deployGrid && game.deployGrid.Showing)
                    return zh ? "从两侧备战区捏起棋子放进网格布阵，击鼓开战" : "Pick a piece from the side trays onto the grid, then tap the drum";
                return n.layer switch
                {
                    0 => zh ? "捏住蓝色旗牌，拖到空地移动部队" : "Pinch a blue flag and drag it to move the squad",
                    1 => zh ? "把蓝色旗牌拖到敌人身上，集中进攻" : "Drag a blue flag onto an enemy to focus your attack",
                    2 => zh ? "用右手边的全军令下达冲锋、坚守或撤退" : "Use the right tokens to charge, hold or retreat",
                    3 => zh ? "坚守结盾墙，绕到敌人背后可造成 1.5 倍伤害" : "Hold to form a shield wall · Rear attacks deal 1.5x damage",
                    _ => zh ? "捏住旗牌不动 0.4 秒，向小队单独下令" : "Hold a flag for 0.4s to order one squad"
                };
            }
            if (n.kind == NodeKind.Outpost)
                return zh ? "夺取哨塔 · 击溃守军后换上蓝旗，之后每场胜利多得 3 星晶" : "Take the watchtower · Defeat the garrison to earn +3 crystals per win";
            if (b.Siege) return zh ? "攻城 · 向城门推进，或派步兵沿云梯登城" : "Siege · Breach the gate or send infantry up the ladders";
            if (b.Elite > 0) return EliteTip(b.Elite, zh, true);
            if (deploy && r.formation.Count > 0 && r.formationSiege == b.Siege)
                return zh ? "已沿用上次阵型，拖动旗牌可调整，按「开战」出击" : "Formation restored · Drag flags to adjust or press Fight";
            if (b.ExpeditionChapter == 1) return zh ? "亡灵不会溃逃，集中兵力逐个击破" : "Undead never rout · Focus on one squad at a time";
            return zh ? "击溃敌军，超时按剩余兵力决胜，平局由守方获胜" : "Most remaining troops win at timeout · Defenders win ties";
        }

        string BuildGuide(bool zh, out bool urgent, BattleCommand? cmdOverride = null, Battle? bOverride = null, bool? deployOverride = null)
        {
            urgent = false;
            bool inCamp = !CaptureOverride.HasValue && game.Now == WarGame.Phase.Camp;
            bool inPlace = !CaptureOverride.HasValue && game.Now == WarGame.Phase.Place;
            if (inPlace)
            {
                return zh
                    ? "捏住圆钮移动沙盘，双手可缩放。摆好后按正前方的【确认就位】"
                    : "Pinch a knob to move, use both hands to resize, then press READY in front";
            }
            if (inCamp)
            {
                bool hasCards = game.campaign && game.campaign.Cards && game.campaign.Cards.Showing;
                if (hasCards) return game.campaign.CardGuide;
                if (game.campaign && game.campaign.Run != null)
                {
                    var r = game.campaign.Run;
                    if (game.campaign.Map && game.campaign.Map.muster.Count == 0)
                        return zh ? "请先点编成表的 + 号，至少派出 1 人" : "Tap + in the roster to deploy at least one unit";
                    if (r.wins == 0) return zh ? "用上方编成表的 + / − 调整出征人数，指向悬浮军旗捏合出发" : "Adjust troops with + / − on the roster above, then pinch a banner";
                    string stats = zh ? $"学院荣誉 {r.honor}  ·  据点 +{3 * r.outposts} 星晶" : $"Honor {r.honor} · Income +{3 * r.outposts}";
                    if (r.captains.Count > 0 && Time.time % 8f > 4)
                    {
                        var c = r.captains[(int)(Time.time / 8) % r.captains.Count];
                        stats = zh ? $"{Groups.Names[c.group]}队长 {c.name} Lv.{c.Level} · {c.battles} 战 {c.kills} 击杀" : $"{CampaignBriefing.Captain(c)} Lv.{c.Level} · {c.battles} battles · {c.kills} kills";
                    }
                    return stats + (zh ? "  ·  指向金圈捏合出发" : " · Pinch a gold ring to march");
                }
                return zh
                    ? "手指指向【旋转金圈】捏一下出发（可直接点） · 底部 +/- 可调出战人数"
                    : "Point at a SPINNING GOLD RING and pinch to march · Use bottom +/- to adjust troops";
            }

            var cmd = cmdOverride ?? game.Command;
            var battle = bOverride ?? game.Battle;
            bool deploying = deployOverride ?? (game.Now == WarGame.Phase.Deploy);
            if (cmd == null) return "";
            if (battle != null && battle.IsExpedition && game.campaign && game.campaign.Pending)
                return CampaignTip(zh, battle, deploying);
            if (game.SkirmishMode && !CaptureOverride.HasValue)
            {
                if (game.ConfirmingLan)
                {
                    urgent = true;
                    return zh ? "再点一次结束本局，返回布阵并搜索对手。等待 5 秒取消。" : "Tap again to end this match and search for a LAN opponent. Wait 5s to cancel.";
                }
                if (game.skirmish && game.skirmish.HoverTip is string tip) return tip;
                // 12-15 局域网：找对手 / 布阵 / 断线时顶条写联机状态（交战中正常时 Status 为空，走下面的通用提示）
                var lanTip = game.Lan && game.Lan.Now != WarTable.Net.LanSession.State.Off ? game.Lan.Status(zh) : null;
                if (!string.IsNullOrEmpty(lanTip)) return lanTip;
                if (deploying)
                    return zh ? "拖两侧棋子入场布阵 · 左框切换时代风格 · 击鼓开战"
                              : "Drag side pieces onto board · Switch era on left · Tap drum to fight";
                if (cmd.Automatic)
                    return zh ? "自动对战中 · 暂停菜单可切换为人机对战（你指挥蓝方）" : "Auto battle · Switch to manual in the pause menu to command blue";
            }
            if (cmd.Automatic)
                return deploying ? (zh ? "两路自动出兵，无需指挥。击鼓可立即开战" : "Both lanes advance automatically · Tap drum to start now")
                    : (zh ? "小兵自动增援两路，摧毁敌方主堡即可获胜" : "Automatic reinforcements · Destroy the enemy keep to win");

            if (!CaptureOverride.HasValue && game.deck && game.deck.DraggingAction)
            {
                if (game.deck.DragKind == "ult")
                {
                    if (game.deck.DragHasDrop)
                        return zh
                            ? "松手 → 在金色冲击圈处降下【王牌天剑】(半径12.5码)！"
                            : "Release → Unleash [SKYBLADE] at the gold ring (12.5y)!";
                    return zh
                        ? "将【天剑圣晶】拖入沙盘目标点松手降下 · 移出沙盘松手取消"
                        : "Drag Skyblade orb onto the board and release · Drop outside to cancel";
                }
                if (game.deck.DragKind != null && game.deck.DragKind.StartsWith("squad:"))
                {
                    if (game.deck.DragHasDrop)
                        return zh
                            ? "松手 → 立即将选中主力军团调往红蓝圆点位置！"
                            : "Release → Deploy selected squad directly to target!";
                    return zh
                        ? "将【军团棋座】拖入沙盘松手直派调兵 · 移出沙盘取消"
                        : "Drag [Squad] onto the board to command · Drop outside to cancel";
                }
                if (game.deck.DragHasDrop)
                {
                    string laneLabel = game.deck.DragDropLane < 0 ? (zh ? "西路" : "WEST") : (zh ? "东路" : "EAST");
                    return zh
                        ? $"松手 → 向【{laneLabel}】消耗军费招募并集结新兵！"
                        : $"Release → Train & deploy new squad on [{laneLabel}] lane!";
                }
                return zh
                    ? "拖入西/东半场松手定向出兵 · 原地松手从默认战线集结"
                    : "Drag onto West/East side to aim deployment · Release in place for default lane";
            }

            if (cmd.Pinch.Radial.HasValue)
            {
                return zh
                    ? "小队令：手往【上=冲锋 · 左=坚守 · 右=撤退】挪动后松手，只对该队生效"
                    : "Squad Order: slide UP=Charge · LEFT=Hold · RIGHT=Retreat, then release";
            }

            if (cmd.Pinch.Holding is { } hold)
            {
                string unitName = cmd.GroupLabel(GroupName(hold.unit.group));
                var foe = cmd.DragFoe;
                if (!string.IsNullOrEmpty(foe))
                {
                    string foeName = Loc.T("group." + foe);
                    return deploying
                        ? (zh ? $"松手 → 预定开战后【{unitName}】直攻敌军【{foeName}】！" : $"Release → [{unitName}] will attack enemy [{foeName}] on start!")
                        : (zh ? $"松手 → 命令【{unitName}】进攻敌军【{foeName}】！" : $"Release → Order [{unitName}] to attack enemy [{foeName}]!");
                }
                if (cmd.DragMobaTarget is { } mt)
                {
                    return mt.kind switch
                    {
                        MobaOrderKind.AttackStruct => zh
                            ? $"松手 → 命令【{unitName}】集火强拆【{mt.label}】！"
                            : $"Release → Order [{unitName}] to siege [{mt.label}]!",
                        MobaOrderKind.CaptureAltar or MobaOrderKind.TakeRune => zh
                            ? $"松手 → 派【{unitName}】占领【{mt.label}】并扩大视野！"
                            : $"Release → Send [{unitName}] to capture [{mt.label}]!",
                        _ => zh
                            ? $"松手 → 派【{unitName}】潜入草丛并自动切为[潜]，绝不主动破隐！"
                            : $"Release → Send [{unitName}] into brush in StealthHold!",
                    };
                }
                return zh
                    ? $"拖动【{unitName}】：松手抢点伏击 · 拖至【红旗/箭楼/资源点/草丛】精准派单"
                    : $"Dragging [{unitName}]: release to scout · Drop on enemy/tower/point/brush";
            }

            if (battle?.Moba != null && battle.Moba.ColossusChanneling)
            {
                urgent = true;
                return zh
                    ? "⚠ 【黑曜巨神】蓄力重砸红圈！用【天剑】劈巨神核心/红圈打断(+40功+80金)！"
                    : "⚠ COLOSSUS SMASH incoming! Cast [Skyblade] on Boss core/red circle (+40 Merit +80G)!";
            }

            if (!CaptureOverride.HasValue && game.SkybladeAiming)
            {
                urgent = true;
                return zh
                    ? "★ 天剑瞄准中：左键点沙盘降下天剑（覆盖巨神红圈可打断）· 右键取消"
                    : "★ SKYBLADE AIMING: Left-click board to strike (cover Boss red ring to stun) · Right-click cancel";
            }

            if (!CaptureOverride.HasValue && game.deck && !string.IsNullOrEmpty(game.deck.HoverTipText))
                return game.deck.HoverTipText;
            if (!CaptureOverride.HasValue && game.skirmish && !string.IsNullOrEmpty(game.skirmish.HoverTip))
                return game.skirmish.HoverTip;
            if (!CaptureOverride.HasValue && game.Lan && game.Lan.Now != WarTable.Net.LanSession.State.Off)
            {
                var ls = game.Lan.Status(zh);   // 12-15 局域网：找对手 / 布阵 / 断线 状态
                if (!string.IsNullOrEmpty(ls)) return ls;
            }

            if (!CaptureOverride.HasValue && game.tutorial && game.tutorial.IsMobaTutorialActive)
            {
                string tutStr = game.tutorial.CurrentBannerText(zh, battle?.Moba, cmd);
                if (!string.IsNullOrEmpty(tutStr))
                {
                    double mNow = battle?.Moba?.Merit[0] ?? 0.0;
                    double gNow = battle?.Moba?.Economy[0].Gold ?? 0.0;
                    if ((game.tutorial.CurrentMobaStep == Tutorial.MobaStep.SummonReinforce && gNow >= 45.0)
                        || (game.tutorial.CurrentMobaStep == Tutorial.MobaStep.CastSkyblade && mNow >= MobaState.UltimateCost))
                        urgent = true;
                    return tutStr;
                }
            }

            if (cmd.HoverTarget is { kind: TargetKind.Own } hov)
            {
                string unitName = cmd.GroupLabel(GroupName(hov.group));
                bool hasMoba = battle?.Moba != null;
                if (!hasMoba)
                {
                    return deploying
                        ? (zh ? $"已瞄准【{unitName}】：拖动调整站位，击鼓后立即开战" : $"Aiming [{unitName}]: drag to position, tap drum to start")
                        : (zh ? $"已瞄准【{unitName}】：拖动划线行军，或拖向敌旗集火进攻" : $"Aiming [{unitName}]: drag to march or drop on enemy to attack");
                }
                string stZh = cmd.StanceShortZh(GroupName(hov.group));
                bool isDesk = !(game.mr && game.mr.Active);
                return deploying
                    ? (zh ? (isDesk ? $"已瞄准【{unitName}[{stZh}]】：拖动进军或抢占中立资源点 · [H]切姿态" : $"已瞄准【{unitName}[{stZh}]】：捏拖进军或抢占资源点 · 中台左翼切姿态")
                          : (isDesk ? $"Aiming [{unitName}]: drag to deploy or target objectives · [H] Stance" : $"Aiming [{unitName}]: drag to deploy or capture · Center-left = Stance"))
                    : (zh ? (isDesk ? $"已瞄准【{unitName}[{stZh}]】：拖至【资源点/箭楼/草丛】 · [H]切 守/潜/攻" : $"已瞄准【{unitName}[{stZh}]】：捏拖至【资源点/箭楼/草丛】 · 中台左翼切姿态")
                          : (isDesk ? $"Aiming [{unitName}]: drag to objective/tower/brush · [H] Stance" : $"Aiming [{unitName}]: drag to point/tower/brush · Center-left = Stance"));
            }

            bool desktop = !(game.mr && game.mr.Active);
            if (desktop && battle?.Moba != null && cmd.Selected.Count == 1)
            {
                string sg = cmd.Selected[0];
                string stZh = cmd.StanceShortZh(sg);
                string tip = sg switch
                {
                    Groups.Inf => zh ? $"【已选步锤[{stZh}]】护盾扛塔+2.4倍拆塔 · 右键抢点或拆塔 · [H]切姿态 [1-4]换队" : $"[Siege/{stZh}] 2.4x tower dmg · Right-click move · [H] Stance [1-4] Switch",
                    Groups.Arch => zh ? $"【已选远程[{stZh}]】高地穿甲齐射，入草自动[潜]伏 · 右键落点 · [H]切姿态" : $"[Ranged/{stZh}] High-ground pierce · Auto Stealth in brush · [H] Stance",
                    Groups.Cav => zh ? $"【已选奇兵[{stZh}]】快占3资源点+草丛伏击 · 右键走位 · [H]切姿态" : $"[Raider/{stZh}] Capture points & brush ambush · Right-click move · [H] Stance",
                    _ => zh ? $"【已选枪阵[{stZh}]】架枪定身敌骑 · 右键卡路守点 · [H]切姿态" : $"[Spearwall/{stZh}] Roots cavalry · Hold chokepoints · [H] Stance",
                };
                return tip;
            }
            if (deploying)
            {
                if (cmd.AnyPlayerCommand || cmd.QueuedCount > 0)
                    return zh
                        ? (desktop ? "先遣令已就绪！按 [空格] 击鼓开战 · [Tab]战棋军械库换新兵种" : "先遣令已就绪！拍中台【击鼓开战】抢占资源点")
                        : (desktop ? "Ready! Press [Space] to engage · [Tab] Armory" : "Ready! Press red ENGAGE button to fight");
                return zh
                    ? (desktop ? "轻RTS开局：点/拖【蓝旗】抢资源点（[H]草丛潜伏）· [Tab]军械库 · [空格]开战" : "轻RTS开局：拖【蓝旗】抢资源点/潜伏草丛 · 拍中台开战")
                    : (desktop ? "Light-RTS: direct BLUE flags to objectives · [Tab] Armory · [Space] Fight" : "Light-RTS: drag BLUE flags to points/brush, then tap FIGHT");
            }

            if (battle?.Moba != null)
            {
                bool ultReady = battle.Moba.Merit[0] >= MobaState.UltimateCost;
                if (ultReady)
                {
                    return zh
                        ? (desktop ? "✦ 天剑充能已满！按 [G] 或中台圣晶降下光柱（劈巨神红圈返赏）" : "✦ 天剑就绪！拍或捏起中台【金色天剑】劈向敌阵或巨神红圈！")
                        : (desktop ? "✦ Skyblade READY! Press [G] to cast orbital strike!" : "✦ Skyblade READY! Tap or drag center [SKYBLADE] orb!");
                }
                float fightElapsed = CaptureOverride.HasValue ? CaptureOverride.Value.elapsed : game.FightElapsed;
                if (cmd.AllOwnIdle && fightElapsed > 2.0f)
                {
                    urgent = true;
                    return zh
                        ? (desktop ? "部分主力待命中！派兵抢占圣泉/矿脉/伐木场，攒金升本[E]与造兵[Z/X/B/M]！"
                                   : "部分主力待命中！捏拖蓝旗抢占圣泉/矿脉，拍中台右翼升本与右台造兵！")
                        : (desktop ? "Squads holding! Capture resource points, upgrade Tech [E] & train troops!"
                                   : "Squads holding! Drag blue flags to resource points, train troops on right pod!");
                }
                var ecoNow = battle.Moba.Economy[0];
                if (ecoNow.TechTier < 3 && !ecoNow.UpgradingTech && ecoNow.Gold >= ecoNow.NextTechCost())
                {
                    return zh
                        ? (desktop ? $"★ 军费足够升至 T{ecoNow.TechTier + 1}！按 [E] 或中台右翼解锁高阶精锐兵种" : $"★ 可升本 T{ecoNow.TechTier + 1}！拍中台右翼解锁高阶精锐")
                        : (desktop ? $"★ Ready for Tech T{ecoNow.TechTier + 1}! Press [E] or right wing to upgrade" : $"★ Upgrade Tech T{ecoNow.TechTier + 1} at center right wing!");
                }
                return zh
                    ? (desktop ? "控资源点扩军费 · 右台[Z/X/B/M]自主造兵 · [H]切 守/潜/攻 · [E]升本" : "拍左台选中兵团 · 右台军费造兵 · 中台双翼切[守/潜/攻]与升本")
                    : (desktop ? "Capture points for Gold · Train [Z/X/B/M] · [H] Stance · [E] Tech" : "Tap left squads · Right pod trains troops · Center wings = Stance & Tech");
            }

            if (cmd.AllOwnIdle && game.FightElapsed > 2.0f)
            {
                urgent = true;
                return zh
                    ? "敌军来袭！快按右手边红色【冲锋】指挥全军，或捏住【蓝旗】拖向红旗！"
                    : "Enemy approaching! Press red CHARGE on your right, or drag BLUE flags onto RED!";
            }
            return zh
                ? "拖【蓝旗】指派单队进攻/走位  ·  右手三个按钮下达【全军令】  ·  长按蓝旗发【小队令】"
                : "Drag BLUE flags to move/attack  ·  Right buttons = Army Orders  ·  Hold flag = Squad Order";
        }

        void UpdateCampNodeTip(Transform eye, bool active)
        {
            var map = game.campaign ? game.campaign.Map : null;
            var node = active && map && !map.Moving && !(game.campaign.Cards && game.campaign.Cards.Showing) ? map.HoverNode : null;
            bool show = node != null && eye;
            if (nodeCanvas.gameObject.activeSelf != show) nodeCanvas.gameObject.SetActive(show);
            if (!show) { preview = null; return; }
            if (preview != node)
            {
                preview = node;
                (nodeTitle.text, nodeDesc.text) = CampaignBriefing.Scout(map.run, node);
            }

            float scaleK = game.board.lossyScale.x / BoardMap.BoardScale;
            var wp = map.HoverNodeWorldPos + Vector3.up * (0.068f * scaleK);
            nodeCanvas.transform.position = wp;
            nodeCanvas.transform.rotation = Quaternion.LookRotation((wp - eye.position).normalized, Vector3.up);
            nodeRect.localScale = Vector3.one * (0.00052f * Mathf.Clamp(scaleK, 0.75f, 1.3f));
        }

        void UpdateUnitStrips(Transform eye, bool active)
        {
            var seen = new HashSet<string>();
            if (active && eye && game.Command != null && game.signs != null)
            {
                foreach (var f in game.Command.Flags())
                {
                    if (!game.signs.TryGetTile(f.team, f.group, out var tr, out float th)) continue;
                    string key = f.team + f.group;
                    seen.Add(key);
                    var s = GetUnitStrip(key);
                    if (!s.root.activeSelf) s.root.SetActive(true);
                    var toEyeVec = eye.position - tr.position;
                    float dist = toEyeVec.magnitude;
                    var toEye = dist > 1e-4f ? toEyeVec / dist : -tr.forward;
                    float sh = th * 0.24f;
                    if (!(game.tray && (game.tray.Immersive || game.tray.RoomTable)) && !f.selected && dist < 0.36f)
                        sh *= Mathf.Lerp(0.75f, 1.0f, Mathf.InverseLerp(0.18f, 0.36f, dist));
                    // 挂在旗牌正下方略微靠前一点，避免深度穿插
                    s.root.transform.SetPositionAndRotation(tr.position - tr.up * (th * 0.56f) + toEye * 0.004f, tr.rotation);
                    s.root.transform.localScale = Vector3.one * (sh / 34f);

                    int max = Mathf.Max(f.count, game.Command.StartCountOf(f.team, f.group));
                    float ratio = Mathf.Clamp01(f.count / (float)Mathf.Max(1, max));
                    s.fill.rectTransform.anchorMax = new Vector2(Mathf.Max(0.05f, ratio), 1f);
                    // 颜色跟阵营走（0 蓝 / 1 红），联机执红时我军也是红色
                    Color teamCol = f.team == 0 ? ColBlue : ColRed;
                    s.fill.color = f.team == BattleCommand.Me && ratio < 0.35f
                        ? new Color(0.95f, 0.65f, 0.22f, 1f) : teamCol;
                    bool isMoba = game.Battle?.Moba != null;
                    string stanceTag = isMoba && f.team == BattleCommand.Me ? game.Command.StanceShortZh(f.group) : "";
                    if (s.lastCount != f.count || s.lastMoba != isMoba || s.lastLang != Loc.Current || s.lastStance != stanceTag)
                    {
                        s.lastCount = f.count;
                        s.lastMoba = isMoba;
                        s.lastLang = Loc.Current;
                        s.lastStance = stanceTag;
                        if (isMoba)
                        {
                            bool zhStrip = Loc.Current == Loc.Lang.Zh;
                            string shortRole = f.group switch
                            {
                                Groups.Inf  => zhStrip ? "步锤" : "SG",
                                Groups.Arch => zhStrip ? "远程" : "RG",
                                Groups.Cav  => zhStrip ? "奇兵" : "RD",
                                _           => zhStrip ? "枪阵" : "SP",
                            };
                            s.countText.text = f.team == BattleCommand.Me
                                ? $"{shortRole} {f.count}[{stanceTag}]"
                                : $"{shortRole} {f.count}";
                        }
                        else
                        {
                            s.countText.text = f.count.ToString();
                        }
                    }
                }
            }
            foreach (var kv in unitStrips)
                if (!seen.Contains(kv.Key) && kv.Value.root.activeSelf) kv.Value.root.SetActive(false);
        }

        static string GroupName(Grp g) => g == Grp.Arch ? Groups.Arch : g == Grp.Cav ? Groups.Cav : g == Grp.Ha ? Groups.Ha : Groups.Inf;
    }
}
