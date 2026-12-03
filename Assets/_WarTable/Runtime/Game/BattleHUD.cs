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

        static readonly Color ColNavy = new(0.065f, 0.09f, 0.155f, 0.90f);
        static readonly Color ColNavyAlert = new(0.28f, 0.08f, 0.07f, 0.94f);
        static readonly Color ColGold = new(0.89f, 0.74f, 0.44f, 0.95f);
        static readonly Color ColIvory = new(0.96f, 0.93f, 0.86f, 1f);
        static readonly Color ColSub = new(0.92f, 0.82f, 0.60f, 1f);
        static readonly Color ColBlue = new(0.26f, 0.56f, 0.95f, 1f);
        static readonly Color ColRed = new(0.84f, 0.24f, 0.19f, 1f);
        static readonly Color ColTrack = new(0.14f, 0.17f, 0.24f, 0.88f);
        static readonly Color ColBadgeBg = new(0.14f, 0.21f, 0.35f, 0.96f);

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
        GameObject barGroup, toastGroup, mobaRowGroup;
        readonly List<Image> mobaDummyRefs = new();

        /// <summary>仅供编辑器无头截屏工具绑定临时战局快照渲染顶栏 HUD，常规游玩为 null。</summary>
        [System.NonSerialized] public (Battle battle, BattleCommand cmd, float elapsed, bool deploying)? CaptureOverride;

        // ── 战役节点悬浮铭牌
        Canvas nodeCanvas;
        RectTransform nodeRect;
        Text nodeTitle, nodeDesc;

        // ── 部队旗牌人数与迷你兵力条（按 team+group 复用）
        class UnitStrip
        {
            public GameObject root;
            public Canvas canvas;
            public Image fill;
            public Text countText;
            public int lastCount = -1;
        }
        readonly Dictionary<string, UnitStrip> unitStrips = new();

        int lastMsgSeq = -1;
        float toastUntil = -9f;
        bool toastAlert;
        string toastStr = "";
        bool built;

        Transform Eye => mr && mr.Active ? mr.cam.transform : editorEye;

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
            var mat = CreateUIMaterial(false);
            var matTop = CreateUIMaterial(true);

            // 1. 顶部战术状态条（兼容普通/战役模式与 MOBA 增强战略情报行）
            (topCanvas, topRect) = MakeCanvas("HUD_TopBar", 980f, 270f, 0.00068f, 40);
            topBorder = MakePanel(topRect, "Border", new Vector2(0, 32), new Vector2(960, 146), ColGold, mat);
            topBg = MakePanel(topRect, "Bg", new Vector2(0, 32), new Vector2(952, 138), ColNavy, mat);

            // 上行左侧：阶段 / 波次徽章
            badgeBg = MakePanel(topBg.rectTransform, "BadgeBg", new Vector2(-362, 32), new Vector2(204, 50), ColBadgeBg, mat);
            badgeText = MakeText(badgeBg.rectTransform, "BadgeText", Vector2.zero, new Vector2(196, 46), font, 26, ColGold, TextAnchor.MiddleCenter, mat);

            // 上行中右：敌我兵力对比条
            barGroup = new GameObject("ForceBar");
            var bgr = barGroup.AddComponent<RectTransform>();
            bgr.SetParent(topBg.rectTransform, false);
            bgr.anchoredPosition = new Vector2(110, 32);
            bgr.sizeDelta = new Vector2(700, 50);

            meText = MakeText(bgr, "MeText", new Vector2(-248, 0), new Vector2(180, 44), font, 26, new Color(0.62f, 0.84f, 1f, 1f), TextAnchor.MiddleRight, mat);
            foeText = MakeText(bgr, "FoeText", new Vector2(248, 0), new Vector2(180, 44), font, 26, new Color(1f, 0.62f, 0.56f, 1f), TextAnchor.MiddleLeft, mat);
            barBg = MakePanel(bgr, "BarTrack", Vector2.zero, new Vector2(300, 22), ColTrack, mat);
            meBar = MakeFillBar(barBg.rectTransform, "MeFill", true, ColBlue, mat);
            foeBar = MakeFillBar(barBg.rectTransform, "FoeFill", false, ColRed, mat);

            // MOBA 中行：天剑军功充能条 + 拆塔 / 战旗 / 补给营 / 主堡状态
            sepTopLine = MakePanel(topBg.rectTransform, "SepTop", new Vector2(0, 30), new Vector2(932, 2), new Color(ColGold.r, ColGold.g, ColGold.b, 0.25f), mat);
            mobaRowGroup = new GameObject("MobaRow");
            var mrr = mobaRowGroup.AddComponent<RectTransform>();
            mrr.SetParent(topBg.rectTransform, false);
            mrr.anchoredPosition = new Vector2(0, 4);
            mrr.sizeDelta = new Vector2(944, 44);
            mobaPanelBg = MakePanel(mrr, "MobaRowBg", Vector2.zero, new Vector2(936, 42), new Color(0.045f, 0.065f, 0.12f, 0.82f), mat);

            meritTrack = MakePanel(mrr, "MeritTrack", new Vector2(-318, 0), new Vector2(280, 30), ColTrack, mat);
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
            meritText = MakeText(meritTrack.rectTransform, "MeritText", Vector2.zero, new Vector2(272, 28), font, 20, ColIvory, TextAnchor.MiddleCenter, mat);
            meritText.resizeTextForBestFit = true; meritText.resizeTextMinSize = 14; meritText.resizeTextMaxSize = 21;

            mobaIntelText = MakeText(mrr, "MobaIntel", new Vector2(150, 0), new Vector2(624, 38), font, 22, ColIvory, TextAnchor.MiddleCenter, mat);
            mobaIntelText.supportRichText = true;
            mobaIntelText.resizeTextForBestFit = true; mobaIntelText.resizeTextMinSize = 14; mobaIntelText.resizeTextMaxSize = 23;
            mobaRowGroup.SetActive(false);
            sepTopLine.gameObject.SetActive(false);

            // 分隔细金线
            sepLine = MakePanel(topBg.rectTransform, "Sep", new Vector2(0, -1), new Vector2(910, 2), new Color(ColGold.r, ColGold.g, ColGold.b, 0.32f), mat);

            // 下行：一句话实时操作指引
            guideText = MakeText(topBg.rectTransform, "GuideText", new Vector2(0, -34), new Vector2(912, 58), font, 28, ColIvory, TextAnchor.MiddleCenter, mat);
            guideText.resizeTextForBestFit = true;
            guideText.resizeTextMinSize = 17;
            guideText.resizeTextMaxSize = 28;

            // 战报 / 指令回执弹窗（位于主条下方）
            toastGroup = new GameObject("Toast");
            var tgr = toastGroup.AddComponent<RectTransform>();
            tgr.SetParent(topRect, false);
            tgr.anchoredPosition = new Vector2(0, -76);
            tgr.sizeDelta = new Vector2(800, 56);
            toastBorder = MakePanel(tgr, "ToastBorder", Vector2.zero, new Vector2(800, 56), ColGold, mat);
            toastBg = MakePanel(tgr, "ToastBg", Vector2.zero, new Vector2(792, 48), ColNavy, mat);
            toastText = MakeText(toastBg.rectTransform, "ToastText", Vector2.zero, new Vector2(764, 42), font, 25, ColSub, TextAnchor.MiddleCenter, mat);
            toastText.resizeTextForBestFit = true;
            toastText.resizeTextMinSize = 17;
            toastText.resizeTextMaxSize = 25;
            toastGroup.SetActive(false);

            // 2. 战役节点悬浮铭牌（460 x 116，缩放到约 0.25m x 0.064m）
            (nodeCanvas, nodeRect) = MakeCanvas("HUD_CampNode", 460f, 116f, 0.00054f, 60);
            MakePanel(nodeRect, "NBorder", Vector2.zero, new Vector2(460, 116), ColGold, matTop);
            var nbg = MakePanel(nodeRect, "NBg", Vector2.zero, new Vector2(452, 108), new Color(0.06f, 0.085f, 0.15f, 0.95f), matTop);
            nodeTitle = MakeText(nbg.rectTransform, "NTitle", new Vector2(0, 22), new Vector2(428, 46), font, 30, ColGold, TextAnchor.MiddleCenter, matTop);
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
            var (c, rt) = MakeCanvas("UnitStrip_" + key, 150f, 34f, 0.00032f, 35);
            MakePanel(rt, "Bg", Vector2.zero, new Vector2(150, 34), new Color(0.06f, 0.08f, 0.14f, 0.86f), mat);
            var track = MakePanel(rt, "Track", new Vector2(20, 0), new Vector2(96, 12), ColTrack, mat);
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
            var txt = MakeText(rt, "Count", new Vector2(-50, 0), new Vector2(44, 30), font, 22, ColIvory, TextAnchor.MiddleCenter, mat);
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
            bool imm = game.tray && game.tray.Immersive;
            float scaleK = game.board.lossyScale.x / BoardMap.BoardScale;
            if (imm)
            {
                // 真人比例放大模式：悬浮在玩家眼前偏上方，始终清晰可见
                var fwd = eye.forward; fwd.y = 0; if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward; fwd.Normalize();
                var pos = eye.position + fwd * 1.15f + Vector3.up * 0.28f;
                topCanvas.transform.position = pos;
                topCanvas.transform.rotation = Quaternion.LookRotation(pos - eye.position, Vector3.up);
                topRect.localScale = Vector3.one * 0.00072f;
            }
            else
            {
                // 桌面模式：优雅立在沙盘远侧边缘上方，面向玩家，绝不挡手也不挡棋子
                float farZ = -(BoardMap.HalfZ * BoardMap.Yard + 0.05f);
                var pos = game.board.TransformPoint(new Vector3(0f, 0.27f, farZ));
                pos.y = Mathf.Max(pos.y, game.board.position.y + 0.24f * scaleK);
                topCanvas.transform.position = pos;
                var look = pos - eye.position;
                if (look.sqrMagnitude > 1e-4f) topCanvas.transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
                topRect.localScale = Vector3.one * (0.00072f * Mathf.Clamp(scaleK, 0.75f, 1.35f));
            }

            var b = CaptureOverride?.battle ?? game.Battle;
            var cmd = CaptureOverride?.cmd ?? game.Command;
            bool inDeploy = CaptureOverride.HasValue ? CaptureOverride.Value.deploying : game.Now == WarGame.Phase.Deploy;
            bool inFight = CaptureOverride.HasValue ? !CaptureOverride.Value.deploying : game.Now == WarGame.Phase.Fight;
            bool inBattle = (inDeploy || inFight) && b != null && cmd != null;
            bool isMoba = inBattle && b!.Moba != null;
            if (barGroup.activeSelf != inBattle) barGroup.SetActive(inBattle);
            if (mobaRowGroup.activeSelf != isMoba) mobaRowGroup.SetActive(isMoba);
            if (sepTopLine.gameObject.activeSelf != isMoba) sepTopLine.gameObject.SetActive(isMoba);

            // 动态切换经典双行 vs MOBA 三行布局
            if (isMoba)
            {
                topBorder.rectTransform.anchoredPosition = new Vector2(0, 34);
                topBorder.rectTransform.sizeDelta = new Vector2(980, 198);
                topBg.rectTransform.anchoredPosition = new Vector2(0, 34);
                topBg.rectTransform.sizeDelta = new Vector2(972, 190);
                badgeBg.rectTransform.anchoredPosition = new Vector2(-366, 58);
                badgeBg.rectTransform.sizeDelta = new Vector2(212, 46);
                barGroup.GetComponent<RectTransform>().anchoredPosition = new Vector2(114, 58);
                sepLine.rectTransform.anchoredPosition = new Vector2(0, -22);
                sepLine.rectTransform.sizeDelta = new Vector2(932, 2);
                guideText.rectTransform.anchoredPosition = new Vector2(0, -56);
                guideText.rectTransform.sizeDelta = new Vector2(932, 54);
                toastGroup.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, -104);
            }
            else
            {
                topBorder.rectTransform.anchoredPosition = new Vector2(0, 32);
                topBorder.rectTransform.sizeDelta = new Vector2(960, 146);
                topBg.rectTransform.anchoredPosition = new Vector2(0, 32);
                topBg.rectTransform.sizeDelta = new Vector2(952, 138);
                badgeBg.rectTransform.anchoredPosition = new Vector2(-362, 32);
                badgeBg.rectTransform.sizeDelta = new Vector2(204, 50);
                barGroup.GetComponent<RectTransform>().anchoredPosition = new Vector2(110, 32);
                sepLine.rectTransform.anchoredPosition = new Vector2(0, -1);
                sepLine.rectTransform.sizeDelta = new Vector2(910, 2);
                guideText.rectTransform.anchoredPosition = new Vector2(0, -34);
                guideText.rectTransform.sizeDelta = new Vector2(912, 58);
                toastGroup.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, -76);
            }

            string badge;
            if (isMoba)
            {
                if (inDeploy) badge = zh ? "备战 · 双路布阵" : "MOBA · DEPLOY";
                else
                {
                    int sec = Mathf.Max(0, Mathf.FloorToInt((float)b!.Time));
                    badge = zh ? $"第{System.Math.Max(1, b.Moba!.WaveCount)}波 · {sec / 60:00}:{sec % 60:00}" : $"W{System.Math.Max(1, b.Moba!.WaveCount)} · {sec / 60:00}:{sec % 60:00}";
                }
            }
            else
            {
                badge = game.Now switch
                {
                    WarGame.Phase.Place => zh ? "步骤 1 · 摆沙盘" : "STEP 1 · TABLE",
                    WarGame.Phase.Camp => zh ? "战役 · 作战图" : "CAMPAIGN MAP",
                    WarGame.Phase.Deploy => zh ? "布阵准备" : "DEPLOY PHASE",
                    WarGame.Phase.Fight => zh ? "激战指挥" : "IN BATTLE",
                    _ => ""
                };
            }
            badgeText.text = badge;

            if (inBattle)
            {
                int meAlive = 0, foeAlive = 0;
                foreach (var a in b!.Agents)
                {
                    if (!a.Alive || a.Gone || a.Routed) continue;
                    if (a.Team == 0) meAlive++; else foeAlive++;
                }
                if (isMoba)
                {
                    meText.text = zh ? $"蓝军 {meAlive}" : $"OURS {meAlive}";
                    foeText.text = zh ? $"红军 {foeAlive}" : $"FOE {foeAlive}";
                }
                else
                {
                    var (_, meInit, _, foeInit) = game.ForceStats();
                    meText.text = zh ? $"我军 {meAlive}/{meInit}" : $"OURS {meAlive}/{meInit}";
                    foeText.text = zh ? $"敌军 {foeAlive}/{foeInit}" : $"FOE {foeAlive}/{foeInit}";
                }
                float total = Mathf.Max(1, meAlive + foeAlive);
                float meRatio = Mathf.Clamp(meAlive / total, 0.04f, 0.96f);
                meBar.rectTransform.anchorMin = new Vector2(0f, 0f);
                meBar.rectTransform.anchorMax = new Vector2(meRatio, 1f);
                foeBar.rectTransform.anchorMin = new Vector2(meRatio, 0f);
                foeBar.rectTransform.anchorMax = new Vector2(1f, 1f);

                if (isMoba) UpdateMobaRow(b.Moba!, zh);
            }

            // 2. 动态一句话操作指引
            bool urgent = false;
            guideText.text = BuildGuide(zh, out urgent, cmd, b, inDeploy);
            if (urgent)
            {
                float p = 0.5f + 0.5f * Mathf.Sin(Time.time * 5.2f);
                topBg.color = Color.Lerp(ColNavy, ColNavyAlert, 0.45f + 0.45f * p);
                guideText.color = Color.Lerp(ColIvory, new Color(1f, 0.85f, 0.45f, 1f), p);
            }
            else
            {
                topBg.color = ColNavy;
                guideText.color = ColIvory;
            }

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
                toastText.text = toastAlert ? "⚠ " + toastStr : toastStr;
                toastBg.color = toastAlert ? ColNavyAlert : ColNavy;
                toastText.color = toastAlert ? new Color(1f, 0.82f, 0.42f, 1f) : ColSub;
            }
        }

        void UpdateMobaRow(MobaState moba, bool zh)
        {
            float meritFrac = Mathf.Clamp01((float)(moba.Merit[0] / MobaState.UltimateCost));
            bool ready = meritFrac >= 0.999f;
            meritFill.rectTransform.anchorMax = new Vector2(Mathf.Max(0.02f, meritFrac), 1f);
            if (ready)
            {
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6.0f);
                meritFill.color = Color.Lerp(new Color(0.95f, 0.72f, 0.16f), new Color(1f, 0.92f, 0.48f), pulse);
                meritText.color = new Color(0.05f, 0.08f, 0.14f, 1f);
                meritText.text = zh ? "★天剑就绪 [G]/捏帅旗" : "★SKYBLADE READY [G]";
            }
            else
            {
                meritFill.color = new Color(0.22f, 0.76f, 0.96f, 1f);
                meritText.color = ColIvory;
                int pct = Mathf.FloorToInt(meritFrac * 100f);
                meritText.text = zh ? $"军功天剑 {pct}%" : $"SKYBLADE {pct}%";
            }

            int bt = moba.AliveTowers(0), rt = moba.AliveTowers(1);
            var kp0 = moba.KeepOf(0);
            var kp1 = moba.KeepOf(1);
            bool k0Shield = kp0 != null && !kp0.Destroyed && kp0.Shielded(moba);
            bool k1Shield = kp1 != null && !kp1.Destroyed && kp1.Shielded(moba);

            string altarStr = moba.Altar.Owner == 0 ? (zh ? "<color=#6fd0ff>蓝旗</color>" : "<color=#6fd0ff>BLUE</color>")
                            : moba.Altar.Owner == 1 ? (zh ? "<color=#ff8a7a>红旗</color>" : "<color=#ff8a7a>RED</color>")
                            : (Mathf.Abs((float)moba.Altar.Progress) > 0.08f
                                ? (zh ? $"争夺{(int)(Mathf.Abs((float)moba.Altar.Progress) * 100)}%" : $"CAP{(int)(Mathf.Abs((float)moba.Altar.Progress) * 100)}%")
                                : (zh ? "中立" : "NEUT"));

            string RuneTag(string id, string cn, string en)
            {
                var r = moba.Runes.Find(x => x.Id == id);
                if (r == null) return "";
                if (r.Active) return zh ? $"<color=#ffd65a>{cn}:就绪</color>" : $"<color=#ffd65a>{en}:UP</color>";
                return zh ? $"{cn}:{Mathf.CeilToInt((float)r.RespawnTimer)}s" : $"{en}:{Mathf.CeilToInt((float)r.RespawnTimer)}s";
            }

            string keepWarn = "";
            if (!k1Shield && kp1 != null && !kp1.Destroyed)
                keepWarn = zh ? " · <color=#ffd65a>⚠敌堡可强攻</color>" : " · <color=#ffd65a>⚠KEEP OPEN</color>";
            else if (!k0Shield && kp0 != null && !kp0.Destroyed)
                keepWarn = zh ? " · <color=#ff8a7a>⚠我堡危</color>" : " · <color=#ff8a7a>⚠KEEP AT RISK</color>";

            mobaIntelText.text = zh
                ? $"塔 <color=#6fd0ff>{bt}</color>:<color=#ff8a7a>{rt}</color> · 战旗[{altarStr}] · {RuneTag("haste", "鼓", "DRM")} {RuneTag("shield", "盾", "SHD")}{keepWarn}"
                : $"TWR <color=#6fd0ff>{bt}</color>:<color=#ff8a7a>{rt}</color> · BNR[{altarStr}] · {RuneTag("haste", "DRM", "DRM")} {RuneTag("shield", "SHD", "SHD")}{keepWarn}";
        }

        string BuildGuide(bool zh, out bool urgent, BattleCommand? cmdOverride = null, Battle? bOverride = null, bool? deployOverride = null)
        {
            urgent = false;
            bool inCamp = !CaptureOverride.HasValue && game.Now == WarGame.Phase.Camp;
            bool inPlace = !CaptureOverride.HasValue && game.Now == WarGame.Phase.Place;
            if (inPlace)
            {
                return zh
                    ? "捏住木框【圆钮】可挪动/缩放沙盘  →  摆好后按下正前方绿色【就位】按钮"
                    : "Pinch frame KNOBS to move/scale board  →  Press green READY button in front";
            }
            if (inCamp)
            {
                bool hasCards = game.campaign && game.campaign.Cards && game.campaign.Cards.Showing;
                if (hasCards)
                    return zh
                        ? "伸手点击卡片，或手指指向卡片【捏一下】进行选择"
                        : "Tap a card directly, or point and PINCH to choose";
                return zh
                    ? "手指指向【旋转金圈】捏一下出发（可直接点） · 底部 +/- 可调出战人数"
                    : "Point at a SPINNING GOLD RING and pinch to march · Use bottom +/- to adjust troops";
            }

            var cmd = cmdOverride ?? game.Command;
            var battle = bOverride ?? game.Battle;
            bool deploying = deployOverride ?? (game.Now == WarGame.Phase.Deploy);
            if (cmd == null) return "";

            if (cmd.Pinch.Radial.HasValue)
            {
                return zh
                    ? "小队令：手往【上=冲锋 · 左=坚守 · 右=撤退】挪动后松手，只对该队生效"
                    : "Squad Order: slide UP=Charge · LEFT=Hold · RIGHT=Retreat, then release";
            }

            if (cmd.Pinch.Holding is { } hold)
            {
                string unitName = Loc.T("group." + GroupName(hold.unit.group));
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
                        MobaOrderKind.CaptureAltar => zh
                            ? $"松手 → 派【{unitName}】争夺【中央战旗高台】！"
                            : $"Release → Send [{unitName}] to seize the War Banner!",
                        MobaOrderKind.TakeRune => zh
                            ? $"松手 → 派【{unitName}】抢夺【{mt.label}】增益！"
                            : $"Release → Send [{unitName}] to claim [{mt.label}]!",
                        _ => zh
                            ? $"松手 → 派【{unitName}】潜入【伏击草丛】隐身设伏！"
                            : $"Release → Send [{unitName}] to ambush in brush!",
                    };
                }
                return zh
                    ? $"拖动【{unitName}】：松手移至此处 · 拖至【红旗/箭楼/战旗/补给/草丛】精准派单"
                    : $"Dragging [{unitName}]: release to move · Drop on enemy/tower/banner/camp/brush";
            }

            if (cmd.HoverTarget is { kind: TargetKind.Own } hov)
            {
                string unitName = Loc.T("group." + GroupName(hov.group));
                return deploying
                    ? (zh ? $"已瞄准【{unitName}】：捏住拖动布阵，或拖至箭楼/战旗/红旗预定目标" : $"Aiming [{unitName}]: pinch & drag to deploy, or drop on tower/banner/red flag")
                    : (zh ? $"已瞄准【{unitName}】：拖至【箭楼/战旗/补给/草丛】执行战术 · 长按开小队令" : $"Aiming [{unitName}]: drag onto tower/banner/camp/brush · Hold for Squad Order");
            }

            if (deploying)
            {
                if (cmd.AnyPlayerCommand || cmd.QueuedCount > 0)
                    return zh
                        ? "阵型与战术已就绪！按桌前正中红色【开战】或捏我方帅旗立即打响"
                        : "Ready for battle! Press red ENGAGE button or pinch your standard";
                return zh
                    ? "布阵：拖【蓝旗】调位，或拖至【箭楼/战旗/补给/草丛/红旗】制定开局战术"
                    : "Deploy: drag BLUE flags, or drop on tower/banner/supply/brush/red flag";
            }

            if (battle?.Moba != null)
            {
                bool ultReady = battle.Moba.Merit[0] >= MobaState.UltimateCost;
                if (ultReady)
                {
                    return zh
                        ? "✦ 天剑充能已满！按 [G] 或捏我方帅旗降下破界光柱重创敌军防线！"
                        : "✦ Skyblade READY! Press [G] or pinch standard to unleash orbital strike!";
                }
                float fightElapsed = CaptureOverride.HasValue ? CaptureOverride.Value.elapsed : game.FightElapsed;
                if (cmd.AllOwnIdle && fightElapsed > 2.0f)
                {
                    urgent = true;
                    return zh
                        ? "敌军压境！快按右手边【冲锋】或拖【蓝旗】直扑箭楼/战旗/敌军！"
                        : "Enemy approaching! Press CHARGE or drag BLUE flags onto towers/banner/foes!";
                }
                return zh
                    ? "拖【蓝旗】点指攻塔/夺旗/补给/伏击 · 军功满后 [G]/捏帅旗放天剑"
                    : "Drag BLUE flags onto towers/banner/supply/brush · [G]/pinch standard at 100% Merit";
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
            if (!show) return;

            bool zh = Loc.Current == Loc.Lang.Zh;
            var (t, d) = node.kind switch
            {
                NodeKind.Battle => zh ? ("⚔ 普通战斗", "捏合或点击出战 · 胜后三选一奖励") : ("⚔ BATTLE", "Pinch or tap to fight · Choose 1 of 3 rewards"),
                NodeKind.Elite => zh ? ("☠ 精英强敌", "敌人更强 · 胜后必得全军被动纹章") : ("☠ ELITE BATTLE", "Tougher foes · Guaranteed Relic reward"),
                NodeKind.Supply => zh ? ("✚ 补给站", "用星晶治疗伤员 / 招募新兵 / 扩充统率") : ("✚ SUPPLY DEPOT", "Spend crystals to heal, recruit, or raise cap"),
                NodeKind.Armory => zh ? ("✦ 军械库", "免费挑选强力全军被动纹章") : ("✦ ARMORY", "Choose a powerful passive Relic"),
                NodeKind.Ruins => zh ? ("? 神秘遗迹", "面临取舍事件 · 风险与机遇并存") : ("? ANCIENT RUINS", "A dilemma of risk and reward"),
                NodeKind.Boss => zh ? ("♛ 终极首领", "本章决战 · 击溃强敌赢得胜利！") : ("♛ CHAPTER BOSS", "Final showdown · Defeat to win the campaign!"),
                _ => ("", "")
            };
            nodeTitle.text = t;
            nodeDesc.text = d;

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
                    float sh = th * 0.24f;
                    // 挂在旗牌正下方略微靠前一点，避免深度穿插
                    var toEye = (eye.position - tr.position).normalized;
                    s.root.transform.SetPositionAndRotation(tr.position - tr.up * (th * 0.56f) + toEye * 0.004f, tr.rotation);
                    s.root.transform.localScale = Vector3.one * (sh / 34f);

                    int max = Mathf.Max(f.count, game.Command.StartCountOf(f.team, f.group));
                    float ratio = Mathf.Clamp01(f.count / (float)Mathf.Max(1, max));
                    s.fill.rectTransform.anchorMax = new Vector2(Mathf.Max(0.05f, ratio), 1f);
                    s.fill.color = f.team == BattleCommand.Me
                        ? (ratio < 0.35f ? new Color(0.95f, 0.65f, 0.22f, 1f) : ColBlue)
                        : ColRed;
                    if (s.lastCount != f.count)
                    {
                        s.lastCount = f.count;
                        s.countText.text = f.count.ToString();
                    }
                }
            }
            foreach (var kv in unitStrips)
                if (!seen.Contains(kv.Key) && kv.Value.root.activeSelf) kv.Value.root.SetActive(false);
        }

        static string GroupName(Grp g) => g == Grp.Arch ? Groups.Arch : g == Grp.Cav ? Groups.Cav : g == Grp.Ha ? Groups.Ha : Groups.Inf;
    }
}
