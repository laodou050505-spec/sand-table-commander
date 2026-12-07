using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 欧美奇幻战棋军械库 & 棋子收藏面板（双轨商业化入口）：
    /// · 公平底线：周免试用 + 免费战魂币可解锁所有横向变体新兵种，绝无属性膨胀；
    /// · 典藏福利：购入棋子/实体兑换码直解新兵种，并点亮暗黑哥特典藏 3D 棋模与鎏金底座、6 配阵槽、+30% 战魂币与黄金天剑。
    /// 按 [Tab] 或点按钮随时打开配阵（仅封面/布阵阶段生效，保证对局中公平锁定）。
    /// </summary>
    public sealed class ArmoryPanel : MonoBehaviour
    {
        WarGame game;
        Canvas canvas;
        GameObject rootGo;
        Text noticeText;

        // 顶部 5 枚独立资源/权益胶囊文本与底座
        readonly Text[] statPillTexts = new Text[5];
        readonly Image[] statPillBgs = new Image[5];

        // 4 张精装卡片及其右侧结构化 4 行文本与纹章组件
        readonly Image[] cardBorders = new Image[4];
        readonly Image[] crestFrames = new Image[4];
        readonly Image[] crestBgs = new Image[4];
        readonly Image[] crestIcons = new Image[4];
        readonly GameObject[] crestStarBadges = new GameObject[4];
        readonly Text[] cardTitleTexts = new Text[4];
        readonly Image[] cardStatusBgs = new Image[4];
        readonly Text[] cardStatusTexts = new Text[4];
        readonly Text[] cardSlotTags = new Text[4];
        readonly Text[] cardSummaryTexts = new Text[4];
        readonly Text[] cardAdvTexts = new Text[4];
        readonly Text[] cardWeakTexts = new Text[4];

        readonly Text[] btnEquipDefaultTxt = new Text[4];
        readonly Text[] btnEquipVariantTxt = new Text[4];
        readonly Text[] btnUnlockStdTxt = new Text[4];
        readonly Text[] btnBuyCollectorTxt = new Text[4];
        readonly Button[] btnEquipDefault = new Button[4];
        readonly Button[] btnEquipVariant = new Button[4];
        readonly Button[] btnUnlockStd = new Button[4];
        readonly Button[] btnBuyCollector = new Button[4];
        readonly Image[] btnEquipDefaultImg = new Image[4];
        readonly Image[] btnEquipVariantImg = new Image[4];
        readonly Image[] btnUnlockStdImg = new Image[4];
        readonly Image[] btnBuyCollectorImg = new Image[4];

        // 程序化生成的贴图与 Sprite 缓存，组件销毁时统一释放
        readonly List<Object> generatedAssets = new();
        Sprite spMainFrame, spMainBg, spCardBg, spCardBorder, spPill, spBevelBtn;
        readonly Sprite[] spVariantCrests = new Sprite[4];

        static readonly string[] SlotOrder = { "siege", "spear", "raid", "archer" };
        static readonly string[] VariantIds = { "bulwark", "standard_bearer", "sapper", "horsearcher" };
        static readonly string[] SlotBadgeTags = { "前排 [Z] · T3", "防线 [X] · T2+", "奇兵 [B] · T2+", "远程 [M] · T2+" };

        // 重写并精炼为单行清晰不断的机制描述与优缺点，杜绝难看断行
        static readonly string[] ConciseSummaries =
        {
            "T3 2铁壁+1盾卫(90金) · 正面120°减伤70%，阵地固守之王",
            "T2+ 1旗官+2重戟(75金) · 12码士气光环抗溃逃",
            "T2+ 2爆破+1重骑(90金) · 高移速贴脸5码自爆击倒",
            "T2+ 2游侠骑射(80金) · 全图最快风筝游击与草丛伏击",
        };

        static readonly string[] ConciseAdvantages =
        {
            "▲ 优势：正面扛塔与对射无双，稳守资源据点",
            "▲ 优势：持续团战与据点拉锯中全军士气极稳",
            "▲ 优势：瞬间炸散铁壁盾阵与敌方密集兵团",
            "▲ 优势：无伤风筝步锤/爆破，全图高效抢点游走",
        };

        static readonly string[] ConciseWeaknesses =
        {
            "▼ 弱点：无重锤拆塔倍率且转身慢，怕骑兵绕背",
            "▼ 弱点：旗官一旦率先阵亡将反扣周围25点士气",
            "▼ 弱点：仅30点生命极脆，草外易被长弓直接点杀",
            "▼ 弱点：编队仅2人，破甲弱于重弩且怕反骑枪阵",
        };

        public bool IsOpen => rootGo && rootGo.activeSelf;

        public void Init(WarGame owner)
        {
            game = owner;
            BuildUI();
            Hide();
        }

        public void Show()
        {
            if (!rootGo) BuildUI();
            Refresh();
            rootGo.SetActive(true);
        }

        public void Hide()
        {
            if (rootGo) rootGo.SetActive(false);
        }

        public void Toggle()
        {
            if (IsOpen) Hide(); else Show();
        }

        void OnDestroy()
        {
            for (int i = 0; i < generatedAssets.Count; i++)
            {
                if (generatedAssets[i]) Destroy(generatedAssets[i]);
            }
            generatedAssets.Clear();
        }

        public void OnClickSlotDefault(int slotIdx)
        {
            var prof = RtsProfileStore.Current;
            prof.TryEquip(SlotOrder[slotIdx], "default");
            SyncToLiveBattle();
            SetNotice("已切回基础兵种配阵，可在下波造兵生效");
            Refresh();
        }

        public void OnClickSlotVariant(int slotIdx)
        {
            var prof = RtsProfileStore.Current;
            string vid = VariantIds[slotIdx];
            if (!prof.CanEquipInRanked(vid))
            {
                SetNotice("尚未解锁该变体：可用 300 战魂币免费解锁，或入手典藏棋子免肝解锁！");
                Refresh();
                return;
            }
            prof.TryEquip(SlotOrder[slotIdx], vid);
            SyncToLiveBattle();
            var def = RtsCollectionProfile.FindVariant(vid);
            SetNotice($"已装配【{def?.NameZh}】！局内升本至 T{def?.EffectiveMinTier} 即可招募");
            Refresh();
        }

        public void OnClickUnlockStandard(int slotIdx)
        {
            var prof = RtsProfileStore.Current;
            string vid = VariantIds[slotIdx];
            if (prof.IsVariantUnlocked(vid))
            {
                prof.TryEquip(SlotOrder[slotIdx], vid);
                SyncToLiveBattle();
                Refresh();
                return;
            }
            if (prof.TryUnlockStandardWithCoins(vid))
            {
                prof.TryEquip(SlotOrder[slotIdx], vid);
                SyncToLiveBattle();
                var def = RtsCollectionProfile.FindVariant(vid);
                SetNotice($"★ 零氪成就达成！消耗 300 战魂币永久解锁【{def?.NameZh}】并已装配");
            }
            else
            {
                SetNotice($"战魂铸币不足（需 300 枚，当前 {prof.SoulCoins} 枚）— 对战可加速获取");
            }
            Refresh();
        }

        public void OnClickBuyCollectorModel(int slotIdx)
        {
            var prof = RtsProfileStore.Current;
            string vid = VariantIds[slotIdx];
            prof.GrantCollectorModel(vid, autoEquip: true);
            SyncToLiveBattle();
            var def = RtsCollectionProfile.FindVariant(vid);
            SetNotice($"★ 获得典藏实体棋子【{def?.CollectorNameZh}】！免肝直解新兵种 + 暗黑哥特鎏金棋座生效中");
            Refresh();
        }

        public void OnClickRedeemAllDemo()
        {
            var prof = RtsProfileStore.Current;
            int n = prof.RedeemPhysicalModelCode("TRIPO-ALL");
            SyncToLiveBattle();
            SetNotice($"★ 实体盲盒全套兑换成功（新增 {n} 枚）：全 4 典藏哥特棋模 + 黄金天剑外观已全开（不影响对局战力）！");
            Refresh();
        }

        void SyncToLiveBattle()
        {
            RtsProfileStore.Save();
            if (game && game.Battle?.Moba != null)
            {
                game.Battle.Moba.Loadouts[0] = RtsProfileStore.Current.ActiveLoadout.Clone();
            }
        }

        void SetNotice(string msg)
        {
            if (noticeText) noticeText.text = msg;
        }

        public void Refresh()
        {
            var prof = RtsProfileStore.Current;
            if (statPillTexts[0])
            {
                statPillTexts[0].text = $"战魂铸币  <color=#FFD65A><b>{prof.SoulCoins}</b></color>";
                statPillTexts[1].text = $"典藏棋子  <color=#FFD65A><b>{prof.CollectorCount}/4</b></color>";
                statPillTexts[2].text = $"配阵槽位  <color=#88DCFF><b>{prof.MaxLoadoutSlots}</b></color>";

                statPillTexts[3].text = "战魂收益  <color=#6CF2B4><b>人人一致</b></color>";
                statPillBgs[3].color = new Color(0.08f, 0.13f, 0.22f, 0.92f);

                bool goldUlt = prof.GoldenSkybladeUnlocked;
                statPillTexts[4].text = goldUlt ? "黄金天剑外观  <color=#FFD65A><b>✓ 已解锁</b></color>" : "黄金天剑外观  2典藏解锁";
                statPillBgs[4].color = goldUlt ? new Color(0.24f, 0.18f, 0.08f, 0.96f) : new Color(0.08f, 0.13f, 0.22f, 0.92f);
            }

            for (int i = 0; i < 4; i++)
            {
                string slot = SlotOrder[i];
                string vid = VariantIds[i];
                var vDef = RtsCollectionProfile.FindVariant(vid)!;
                string equipped = prof.ActiveLoadout.GetVariant(slot);
                bool usingVariant = equipped == vid;
                bool unlocked = prof.IsVariantUnlocked(vid);
                bool collector = prof.OwnedCollectorModels.Contains(vid);
                bool weekly = prof.IsWeeklyFree(vid);

                cardTitleTexts[i].text = vDef.NameZh;
                cardTitleTexts[i].color = collector ? new Color(1.0f, 0.89f, 0.46f, 1f) : new Color(0.96f, 0.93f, 0.86f, 1f);
                cardSlotTags[i].text = KeyHint.Strip(SlotBadgeTags[i]);

                if (collector)
                {
                    cardStatusTexts[i].text = "★ 典藏已激活";
                    cardStatusTexts[i].color = new Color(1.0f, 0.88f, 0.36f, 1f);
                    cardStatusBgs[i].color = new Color(0.28f, 0.20f, 0.06f, 0.96f);
                }
                else if (unlocked)
                {
                    cardStatusTexts[i].text = "标准已解锁";
                    cardStatusTexts[i].color = new Color(0.55f, 0.90f, 1.0f, 1f);
                    cardStatusBgs[i].color = new Color(0.09f, 0.22f, 0.34f, 0.96f);
                }
                else if (weekly)
                {
                    cardStatusTexts[i].text = "本周限免";
                    cardStatusTexts[i].color = new Color(0.45f, 0.96f, 0.72f, 1f);
                    cardStatusBgs[i].color = new Color(0.08f, 0.25f, 0.18f, 0.96f);
                }
                else
                {
                    cardStatusTexts[i].text = "未解锁";
                    cardStatusTexts[i].color = new Color(1.0f, 0.65f, 0.56f, 1f);
                    cardStatusBgs[i].color = new Color(0.26f, 0.10f, 0.10f, 0.94f);
                }

                cardSummaryTexts[i].text = ConciseSummaries[i];
                cardAdvTexts[i].text = ConciseAdvantages[i];
                cardWeakTexts[i].text = ConciseWeaknesses[i];

                // 卡片描边、左侧纹章边框及典藏角标高亮状态
                cardBorders[i].color = collector
                    ? new Color(0.98f, 0.82f, 0.32f, 0.98f)
                    : (usingVariant ? new Color(0.36f, 0.80f, 0.98f, 0.92f) : new Color(0.50f, 0.58f, 0.72f, 0.78f));

                crestFrames[i].color = collector
                    ? new Color(1.0f, 0.85f, 0.35f, 1f)
                    : (usingVariant ? new Color(0.42f, 0.84f, 1.0f, 0.95f) : new Color(0.62f, 0.56f, 0.42f, 0.85f));
                crestBgs[i].color = collector ? new Color(0.18f, 0.13f, 0.05f, 0.98f) : new Color(0.07f, 0.11f, 0.19f, 0.98f);
                crestStarBadges[i].SetActive(collector);

                // 底部按钮视觉区分：左出战组（基础 / 装配） vs 右获取组（300币解锁 / 购典藏）
                btnEquipDefaultTxt[i].text = !usingVariant ? "● 已选:基础" : "切回基础";
                btnEquipDefaultImg[i].color = !usingVariant ? new Color(0.20f, 0.46f, 0.72f, 1f) : new Color(0.15f, 0.21f, 0.31f, 1f);

                bool canEquipVar = prof.CanEquipInRanked(vid);
                btnEquipVariantTxt[i].text = usingVariant ? $"● 已选:{vDef.ShortZh}" : (canEquipVar ? $"装配 {vDef.ShortZh}" : "需先解锁");
                btnEquipVariant[i].interactable = canEquipVar;
                btnEquipVariantImg[i].color = usingVariant
                    ? new Color(0.20f, 0.52f, 0.82f, 1f)
                    : (canEquipVar ? new Color(0.16f, 0.34f, 0.50f, 1f) : new Color(0.13f, 0.16f, 0.23f, 0.85f));

                bool canBuyStd = !unlocked && prof.SoulCoins >= vDef.SoulCoinPrice;
                btnUnlockStdTxt[i].text = unlocked ? "✓ 标准已有" : "300币解锁";
                btnUnlockStd[i].interactable = canBuyStd;
                btnUnlockStdImg[i].color = unlocked
                    ? new Color(0.14f, 0.26f, 0.20f, 0.92f)
                    : (canBuyStd ? new Color(0.16f, 0.48f, 0.31f, 1f) : new Color(0.15f, 0.22f, 0.19f, 0.78f));

                btnBuyCollectorTxt[i].text = collector ? "★ 典藏生效" : "★ 购典藏(免肝)";
                btnBuyCollectorImg[i].color = collector
                    ? new Color(0.76f, 0.56f, 0.16f, 1f)
                    : new Color(0.58f, 0.40f, 0.11f, 1f);
            }
        }

        void EnsureSprites()
        {
            if (spMainFrame) return;
            spMainFrame = RegSprite(BuildMainFrameTex(512, 320), new Vector4(48f, 48f, 48f, 48f));
            spMainBg = RegSprite(BuildMainBgTex(512, 320), Vector4.zero);
            spCardBorder = RegSprite(BuildCardBorderTex(256, 160), new Vector4(26f, 26f, 26f, 26f));
            spCardBg = RegSprite(BuildCardBgTex(256, 160), new Vector4(26f, 26f, 26f, 26f));
            spPill = RegSprite(BuildPillTex(128, 48), new Vector4(20f, 12f, 20f, 12f));
            spBevelBtn = RegSprite(BuildBevelBtnTex(128, 48), new Vector4(16f, 12f, 16f, 12f));
            for (int i = 0; i < 4; i++)
                spVariantCrests[i] = RegSprite(BuildVariantCrestTex(192, i), Vector4.zero);
        }

        Sprite RegSprite(Texture2D tex, Vector4 border)
        {
            generatedAssets.Add(tex);
            var sp = border.sqrMagnitude > 0.1f
                ? Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border)
                : Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            generatedAssets.Add(sp);
            return sp;
        }

        void BuildUI()
        {
            EnsureSprites();

            var go = new GameObject("HUD_ArmoryOverlay");
            go.transform.SetParent(transform, false);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 260;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1600f, 960f);
            go.AddComponent<GraphicRaycaster>();
            rootGo = go;

            Font font = BattleHUD.LoadUIFont();

            // 1. 全屏暗渊晕影遮罩
            MakePanel(go.transform, "Backdrop", Vector2.zero, new Vector2(2600f, 1600f), new Color(0.012f, 0.024f, 0.048f, 0.86f), true);

            // 2. 奇幻星盘主框 + 拉丝鎏金角饰框架（9-slice 清晰不变形）
            var bg = MakePanel(go.transform, "FrameBg", Vector2.zero, new Vector2(1340f, 820f), Color.white, true, spMainBg, Image.Type.Simple);
            MakePanel(bg.transform, "FrameBorder", Vector2.zero, new Vector2(1340f, 820f), new Color(0.90f, 0.74f, 0.38f, 0.98f), false, spMainFrame, Image.Type.Sliced);

            // 3. 顶栏对称金线与标题
            MakePanel(bg.transform, "TitleLineL", new Vector2(-468f, 356f), new Vector2(236f, 2f), new Color(0.86f, 0.70f, 0.34f, 0.55f), false);
            MakePanel(bg.transform, "TitleLineR", new Vector2(468f, 356f), new Vector2(236f, 2f), new Color(0.86f, 0.70f, 0.34f, 0.55f), false);
            var title = MakeText(bg.transform, "Title", new Vector2(0f, 356f), new Vector2(880f, 44f), font, 28, new Color(1.0f, 0.87f, 0.42f, 1f), TextAnchor.MiddleCenter);
            title.text = "<b>⚔ 战棋军械库 · 横向新兵种配阵 & 典藏实体棋模馆 ⚔</b>";

            // 4. 独立 5 枚资源/权益胶囊栏（横向等距排布）
            float[] pillXs = { -472f, -242f, -22f, 206f, 456f };
            float[] pillWs = { 214f, 208f, 196f, 224f, 238f };
            for (int i = 0; i < 5; i++)
            {
                var pill = MakePanel(bg.transform, "StatPill_" + i, new Vector2(pillXs[i], 304f), new Vector2(pillWs[i], 36f),
                    new Color(0.08f, 0.13f, 0.22f, 0.94f), false, spPill, Image.Type.Sliced);
                statPillBgs[i] = pill.GetComponent<Image>();
                var pt = MakeText(pill.transform, "Val", Vector2.zero, new Vector2(pillWs[i] - 18f, 30f), font, 16,
                    new Color(0.95f, 0.93f, 0.88f, 1f), TextAnchor.MiddleCenter);
                pt.supportRichText = true;
                pt.resizeTextForBestFit = true;
                pt.resizeTextMinSize = 12;
                pt.resizeTextMaxSize = 16;
                statPillTexts[i] = pt;
            }

            // 5. 公平承诺绶带
            var pledgeBg = MakePanel(bg.transform, "PledgeBanner", new Vector2(0f, 254f), new Vector2(1240f, 32f),
                new Color(0.06f, 0.10f, 0.18f, 0.88f), false, spPill, Image.Type.Sliced);
            var pledgeTxt = MakeText(pledgeBg.transform, "PledgeTxt", Vector2.zero, new Vector2(1210f, 28f), font, 14,
                new Color(0.66f, 0.80f, 0.96f, 1f), TextAnchor.MiddleCenter);
            pledgeTxt.text = "公平承诺：横向新兵种均支持周免试玩与 300 战魂币免费解锁（零属性膨胀），购典藏棋模仅免肝与解锁暗黑哥特鎏金外观。";

            // 6. 2×2 精装兵种卡片（含专属兵种徽章 + 4 行干净不折行排版 + 立体倒角按钮）
            for (int i = 0; i < 4; i++)
            {
                int col = i % 2;
                int row = i / 2;
                float cx = col == 0 ? -318f : 318f;
                float cy = row == 0 ? 106f : -140f;

                var cardBg = MakePanel(bg.transform, "CardBg_" + i, new Vector2(cx, cy), new Vector2(616f, 228f),
                    Color.white, true, spCardBg, Image.Type.Sliced);
                var cardBorder = MakePanel(cardBg.transform, "CardBorder_" + i, Vector2.zero, new Vector2(616f, 228f),
                    new Color(0.50f, 0.58f, 0.72f, 0.85f), false, spCardBorder, Image.Type.Sliced);
                cardBorders[i] = cardBorder.GetComponent<Image>();

                // 卡片左侧 92×92 奇幻纹章槽位 + 角落典藏星标
                var cFrame = MakePanel(cardBg.transform, "CrestFrame_" + i, new Vector2(-240f, 26f), new Vector2(96f, 96f),
                    new Color(0.75f, 0.64f, 0.42f, 0.92f), false, spCardBorder, Image.Type.Sliced);
                crestFrames[i] = cFrame.GetComponent<Image>();
                var cBg = MakePanel(cFrame.transform, "CrestBg_" + i, Vector2.zero, new Vector2(88f, 88f),
                    new Color(0.07f, 0.11f, 0.19f, 0.98f), false, spCardBg, Image.Type.Sliced);
                crestBgs[i] = cBg.GetComponent<Image>();
                var cIcon = MakePanel(cBg.transform, "CrestIcon_" + i, Vector2.zero, new Vector2(78f, 78f),
                    Color.white, false, spVariantCrests[i], Image.Type.Simple);
                crestIcons[i] = cIcon.GetComponent<Image>();

                var starGo = MakePanel(cFrame.transform, "StarTag", new Vector2(36f, 36f), new Vector2(26f, 26f),
                    new Color(0.32f, 0.22f, 0.04f, 0.98f), false, spPill, Image.Type.Sliced);
                var starTxt = MakeText(starGo.transform, "S", Vector2.zero, new Vector2(24f, 24f), font, 15,
                    new Color(1.0f, 0.88f, 0.36f, 1f), TextAnchor.MiddleCenter);
                starTxt.text = "★";
                starGo.SetActive(false);
                crestStarBadges[i] = starGo;

                // 右侧内容标题行：兵种名称 + 彩色状态胶囊 + 右侧槽位/等阶标签
                var titleTxt = MakeText(cardBg.transform, "Title_" + i, new Vector2(-72f, 80f), new Vector2(210f, 30f), font, 20,
                    new Color(0.98f, 0.94f, 0.84f, 1f), TextAnchor.MiddleLeft);
                titleTxt.fontStyle = FontStyle.Bold;
                cardTitleTexts[i] = titleTxt;

                var statusPill = MakePanel(cardBg.transform, "StatusPill_" + i, new Vector2(68f, 80f), new Vector2(114f, 24f),
                    new Color(0.10f, 0.24f, 0.36f, 0.96f), false, spPill, Image.Type.Sliced);
                cardStatusBgs[i] = statusPill.GetComponent<Image>();
                var statusTxt = MakeText(statusPill.transform, "StatusTxt", Vector2.zero, new Vector2(106f, 22f), font, 12,
                    Color.white, TextAnchor.MiddleCenter);
                statusTxt.fontStyle = FontStyle.Bold;
                cardStatusTexts[i] = statusTxt;

                var slotTag = MakeText(cardBg.transform, "SlotTag_" + i, new Vector2(212f, 80f), new Vector2(150f, 26f), font, 13,
                    new Color(0.86f, 0.76f, 0.48f, 1f), TextAnchor.MiddleRight);
                cardSlotTags[i] = slotTag;

                // 分隔细金线
                MakePanel(cardBg.transform, "CardSep_" + i, new Vector2(54f, 59f), new Vector2(468f, 1.5f),
                    new Color(0.84f, 0.70f, 0.38f, 0.28f), false);

                // 右侧机制简介 / 优势 / 弱点 3 行清晰单行文字（严控长度不折行）
                var sumTxt = MakeText(cardBg.transform, "Summary_" + i, new Vector2(54f, 38f), new Vector2(468f, 24f), font, 14,
                    new Color(0.95f, 0.93f, 0.87f, 1f), TextAnchor.MiddleLeft);
                sumTxt.resizeTextForBestFit = true; sumTxt.resizeTextMinSize = 11; sumTxt.resizeTextMaxSize = 14;
                cardSummaryTexts[i] = sumTxt;

                var advTxt = MakeText(cardBg.transform, "Adv_" + i, new Vector2(54f, 11f), new Vector2(468f, 22f), font, 13,
                    new Color(0.48f, 0.92f, 0.70f, 1f), TextAnchor.MiddleLeft);
                advTxt.resizeTextForBestFit = true; advTxt.resizeTextMinSize = 11; advTxt.resizeTextMaxSize = 13;
                cardAdvTexts[i] = advTxt;

                var weakTxt = MakeText(cardBg.transform, "Weak_" + i, new Vector2(54f, -15f), new Vector2(468f, 22f), font, 13,
                    new Color(0.96f, 0.66f, 0.55f, 1f), TextAnchor.MiddleLeft);
                weakTxt.resizeTextForBestFit = true; weakTxt.resizeTextMinSize = 11; weakTxt.resizeTextMaxSize = 13;
                cardWeakTexts[i] = weakTxt;

                // 卡片底部 4 枚立体倒角操作按钮（左出战组与右获取组之间留出 26px 明显视觉间距）
                int idx = i;
                (btnEquipDefault[i], btnEquipDefaultImg[i], btnEquipDefaultTxt[i]) = MakeButton(cardBg.transform, "BtnDef_" + i,
                    new Vector2(-232f, -72f), new Vector2(108f, 40f), new Color(0.16f, 0.24f, 0.36f, 1f), font, () => OnClickSlotDefault(idx));
                (btnEquipVariant[i], btnEquipVariantImg[i], btnEquipVariantTxt[i]) = MakeButton(cardBg.transform, "BtnVar_" + i,
                    new Vector2(-108f, -72f), new Vector2(124f, 40f), new Color(0.16f, 0.36f, 0.54f, 1f), font, () => OnClickSlotVariant(idx));
                (btnUnlockStd[i], btnUnlockStdImg[i], btnUnlockStdTxt[i]) = MakeButton(cardBg.transform, "BtnStd_" + i,
                    new Vector2(56f, -72f), new Vector2(128f, 40f), new Color(0.16f, 0.46f, 0.30f, 1f), font, () => OnClickUnlockStandard(idx));
                (btnBuyCollector[i], btnBuyCollectorImg[i], btnBuyCollectorTxt[i]) = MakeButton(cardBg.transform, "BtnCol_" + i,
                    new Vector2(204f, -72f), new Vector2(150f, 40f), new Color(0.58f, 0.40f, 0.11f, 1f), font, () => OnClickBuyCollectorModel(idx));
            }

            // 7. 底部提示绶带与双大操作按钮
            var noticeBanner = MakePanel(bg.transform, "NoticeBanner", new Vector2(0f, -288f), new Vector2(1240f, 36f),
                new Color(0.06f, 0.11f, 0.19f, 0.92f), false, spPill, Image.Type.Sliced);
            noticeText = MakeText(noticeBanner.transform, "Notice", Vector2.zero, new Vector2(1200f, 30f), font, 16,
                new Color(0.56f, 0.93f, 1.0f, 1f), TextAnchor.MiddleCenter);
            noticeText.text = "提示：每周轮换限免 + 免费战魂币可零氪解锁全兵种；购买/兑换典藏模型免肝并激活暗黑哥特鎏金 3D 外观！";

            MakeButton(bg.transform, "BtnRedeemAll", new Vector2(-190f, -348f), new Vector2(336f, 48f),
                new Color(0.62f, 0.42f, 0.10f, 1f), font, OnClickRedeemAllDemo, "★ 试兑实体全套典藏 (TRIPO-ALL)");
            MakeButton(bg.transform, "BtnClose", new Vector2(190f, -348f), new Vector2(256f, 48f),
                new Color(0.18f, 0.34f, 0.56f, 1f), font, Hide, "返回沙盘配阵 [Tab]");
        }

        // ------------------------------------------------------------ 程序化奇幻 UI 贴图生成器

        static Texture2D BuildMainBgTex(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            float aspect = w / (float)h;
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w * 2f - 1f;
                    // 八角微切角外轮廓遮罩，与主金框完全贴合
                    float au = Mathf.Abs(u), av = Mathf.Abs(v);
                    float edge = Mathf.Min((1f - au) * aspect, 1f - av);
                    float chamfer = ((1f - au) * aspect + (1f - av)) * 0.72f - 0.048f;
                    float sdf = Mathf.Min(edge, chamfer);
                    float mask = Mathf.Clamp01(sdf * 120f);
                    if (mask <= 0.005f) { px[y * w + x] = Color.clear; continue; }

                    // 午夜蓝星穹径向渐变
                    float rad = Mathf.Sqrt(u * u * 0.85f + v * v);
                    Color cIn = new(0.075f, 0.125f, 0.23f, 0.98f);
                    Color cOut = new(0.032f, 0.052f, 0.095f, 0.99f);
                    Color col = Color.Lerp(cIn, cOut, Mathf.Clamp01(rad * 0.92f));

                    // 极淡奇幻同心星盘环与 8 向丝线装饰
                    float rIso = Mathf.Sqrt((u * aspect) * (u * aspect) + v * v);
                    float ring1 = Mathf.Exp(-Mathf.Pow((rIso - 0.56f) * 85f, 2f));
                    float ring2 = Mathf.Exp(-Mathf.Pow((rIso - 0.82f) * 85f, 2f));
                    float ang = Mathf.Atan2(v, u * aspect);
                    float rays = rIso > 0.25f && rIso < 0.88f ? Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 4f)), 96f) : 0f;
                    float goldGlow = (ring1 * 0.5f + ring2 * 0.4f + rays * 0.45f) * 0.09f;
                    col = Color.Lerp(col, new Color(0.88f, 0.74f, 0.38f, 1f), goldGlow);
                    col.a *= mask;
                    px[y * w + x] = col;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildMainFrameTex(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            float aspect = w / (float)h;
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w * 2f - 1f;
                    float au = Mathf.Abs(u), av = Mathf.Abs(v);
                    float edge = Mathf.Min((1f - au) * aspect, 1f - av);
                    float chamfer = ((1f - au) * aspect + (1f - av)) * 0.72f - 0.048f;
                    float sdf = Mathf.Min(edge, chamfer);
                    if (sdf < 0f) { px[y * w + x] = Color.clear; continue; }

                    // 外金主线 + 内细金线
                    float outer = Mathf.Clamp01(1f - Mathf.Abs(sdf - 0.008f) * 145f);
                    float inner = Mathf.Clamp01(1f - Mathf.Abs(sdf - 0.025f) * 210f) * 0.65f;

                    // 四角雕花角饰（L 形亮金框角 + 微小菱形铆钉）
                    bool cornerZone = au > 0.90f && av > 0.84f;
                    float cornerTrim = cornerZone ? Mathf.Clamp01(1f - Mathf.Abs(sdf - 0.018f) * 82f) * 0.85f : 0f;
                    float gemD = Mathf.Abs(au - 0.942f) * aspect + Mathf.Abs(av - 0.908f);
                    float cornerGem = Mathf.Clamp01((0.024f - gemD) * 90f);

                    float alpha = Mathf.Clamp01(Mathf.Max(Mathf.Max(outer, inner), Mathf.Max(cornerTrim, cornerGem)));
                    if (alpha <= 0.005f) { px[y * w + x] = Color.clear; continue; }
                    float sheen = Mathf.Lerp(0.84f, 1.05f, 0.5f + v * 0.4f);
                    px[y * w + x] = new Color(sheen, sheen * 0.97f, sheen * 0.88f, alpha);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildCardBgTex(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            float aspect = w / (float)h;
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w * 2f - 1f;
                    float au = Mathf.Abs(u), av = Mathf.Abs(v);
                    float sdf = Mathf.Min(Mathf.Min((1f - au) * aspect, 1f - av), ((1f - au) * aspect + (1f - av)) * 0.72f - 0.068f);
                    float mask = Mathf.Clamp01(sdf * 85f);
                    if (mask <= 0.005f) { px[y * w + x] = Color.clear; continue; }

                    // 卡片斜向石板质感渐变（上略亮蓝、下略深沉）
                    float topShade = Mathf.Lerp(0.82f, 1.16f, (v + 1f) * 0.5f);
                    Color baseCol = new(0.082f * topShade, 0.128f * topShade, 0.222f * topShade, 0.96f * mask);
                    px[y * w + x] = baseCol;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildCardBorderTex(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            float aspect = w / (float)h;
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w * 2f - 1f;
                    float au = Mathf.Abs(u), av = Mathf.Abs(v);
                    float sdf = Mathf.Min(Mathf.Min((1f - au) * aspect, 1f - av), ((1f - au) * aspect + (1f - av)) * 0.72f - 0.068f);
                    if (sdf < 0f) { px[y * w + x] = Color.clear; continue; }

                    float outer = Mathf.Clamp01(1f - Mathf.Abs(sdf - 0.014f) * 78f);
                    float inner = Mathf.Clamp01(1f - Mathf.Abs(sdf - 0.042f) * 110f) * 0.42f;
                    float rivet = (au > 0.86f && av > 0.76f)
                        ? Mathf.Clamp01((0.025f - (Mathf.Abs(au - 0.92f) * aspect + Mathf.Abs(av - 0.84f))) * 80f) * 0.85f
                        : 0f;
                    float a = Mathf.Clamp01(Mathf.Max(Mathf.Max(outer, inner), rivet));
                    px[y * w + x] = a > 0.005f ? new Color(1f, 1f, 1f, a) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildPillTex(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            float aspect = w / (float)h;
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w * 2f - 1f;
                    float dx = Mathf.Max(0f, Mathf.Abs(u) * aspect - (aspect - 1f));
                    float r = Mathf.Sqrt(dx * dx + v * v);
                    float mask = Mathf.Clamp01((0.96f - r) * 28f);
                    if (mask <= 0.005f) { px[y * w + x] = Color.clear; continue; }
                    float rim = Mathf.Clamp01(1f - Mathf.Abs(r - 0.90f) * 22f);
                    float vLum = Mathf.Lerp(0.86f, 1.12f, (v + 1f) * 0.5f);
                    Color c = new Color(vLum, vLum, vLum, mask);
                    c = Color.Lerp(c, new Color(1f, 0.96f, 0.82f, mask), rim * 0.32f);
                    px[y * w + x] = c;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildBevelBtnTex(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            float aspect = w / (float)h;
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w * 2f - 1f;
                    float au = Mathf.Abs(u), av = Mathf.Abs(v);
                    float sdf = Mathf.Min(Mathf.Min((1f - au) * aspect, 1f - av), ((1f - au) * aspect + (1f - av)) * 0.74f - 0.24f);
                    float mask = Mathf.Clamp01(sdf * 34f);
                    if (mask <= 0.005f) { px[y * w + x] = Color.clear; continue; }

                    // 立体倒角明暗：顶边受光亮、底边沉影、极细内金亮缘
                    float bevel = Mathf.Lerp(0.72f, 1.22f, (v + 1f) * 0.5f);
                    float topSpec = v > 0.45f ? (v - 0.45f) * 0.25f : 0f;
                    float rim = Mathf.Clamp01(1f - Mathf.Abs(sdf - 0.08f) * 28f);
                    float lum = Mathf.Clamp(bevel + topSpec + rim * 0.28f, 0.65f, 1.35f);
                    px[y * w + x] = new Color(lum, lum, lum * 0.98f, mask);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildVariantCrestTex(int s, int kind)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[s * s];

            float DistSeg(float px0, float py0, float ax, float ay, float bx, float by)
            {
                float vx = bx - ax, vy = by - ay;
                float l2 = vx * vx + vy * vy;
                float t = l2 > 1e-6f ? Mathf.Clamp01(((px0 - ax) * vx + (py0 - ay) * vy) / l2) : 0f;
                float dx = px0 - (ax + vx * t), dy = py0 - (ay + vy * t);
                return Mathf.Sqrt(dx * dx + dy * dy);
            }
            float SdfBox(float px0, float py0, float cx, float cy, float rx, float ry)
            {
                float dx = Mathf.Abs(px0 - cx) - rx, dy = Mathf.Abs(py0 - cy) - ry;
                return Mathf.Sqrt(Mathf.Max(dx, 0f) * Mathf.Max(dx, 0f) + Mathf.Max(dy, 0f) * Mathf.Max(dy, 0f)) + Mathf.Min(Mathf.Max(dx, dy), 0f);
            }

            Color[] crestTints =
            {
                new(0.32f, 0.68f, 1.0f),  // 铁壁：圣蓝金盾
                new(0.28f, 0.86f, 0.72f), // 战旗：青金双翼
                new(1.00f, 0.48f, 0.24f), // 爆破：熔火炼金
                new(0.46f, 0.94f, 0.56f), // 骑射：疾风翡翠
            };
            Color accent = crestTints[Mathf.Clamp(kind, 0, 3)];
            Color gold = new(0.98f, 0.85f, 0.42f, 1f);

            for (int y = 0; y < s; y++)
            {
                float v = (y + 0.5f) / s * 2f - 1f;
                for (int x = 0; x < s; x++)
                {
                    float u = (x + 0.5f) / s * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    if (r > 0.96f) { px[y * s + x] = Color.clear; continue; }

                    // 深蓝底圆盘 + 双层金星轨圆环 + 刻度珠点
                    float discMask = Mathf.Clamp01((0.92f - r) * 32f);
                    float outerRing = Mathf.Clamp01((0.032f - Mathf.Abs(r - 0.84f)) * 45f);
                    float innerRing = Mathf.Clamp01((0.018f - Mathf.Abs(r - 0.72f)) * 48f) * 0.75f;
                    float ang = Mathf.Atan2(v, u);
                    float studs = (r > 0.74f && r < 0.82f) ? Mathf.Pow(Mathf.Clamp01(Mathf.Cos(ang * 8f)), 18f) * 0.85f : 0f;

                    float sym = 0f;
                    switch (kind)
                    {
                        case 0: // 圣殿铁壁卫：欧式厚盾 + 中央十字圣光
                        {
                            float au = Mathf.Abs(u);
                            float maxW = v > 0.05f ? 0.38f : Mathf.Lerp(0.38f, 0.04f, Mathf.Clamp01((0.05f - v) / 0.50f));
                            float dShield = Mathf.Max(au - maxW, Mathf.Max(v - 0.42f, -0.46f - v));
                            float shieldBody = Mathf.Clamp01((-dShield) * 28f);
                            float rim = Mathf.Clamp01((0.035f - Mathf.Abs(dShield)) * 32f);
                            float crossV = Mathf.Clamp01((0.038f - SdfBox(u, v, 0f, -0.02f, 0.03f, 0.24f)) * 32f);
                            float crossH = Mathf.Clamp01((0.038f - SdfBox(u, v, 0f, 0.06f, 0.18f, 0.03f)) * 32f);
                            sym = Mathf.Max(shieldBody * 0.45f, Mathf.Max(rim, Mathf.Max(crossV, crossH)));
                            break;
                        }
                        case 1: // 皇家战旗连：交叉双戟 + 高扬燕尾战旗
                        {
                            float s1 = Mathf.Clamp01((0.036f - DistSeg(u, v, -0.34f, -0.40f, 0.34f, 0.38f)) * 38f);
                            float s2 = Mathf.Clamp01((0.036f - DistSeg(u, v, 0.34f, -0.40f, -0.34f, 0.38f)) * 38f);
                            float pole = Mathf.Clamp01((0.040f - DistSeg(u, v, 0f, -0.44f, 0f, 0.44f)) * 38f);
                            float flag = Mathf.Clamp01((0.015f - SdfBox(u, v, 0.16f, 0.16f, 0.16f, 0.14f)) * 35f);
                            sym = Mathf.Max(Mathf.Max(s1, s2), Mathf.Max(pole, flag));
                            break;
                        }
                        case 2: // 炼金爆破工兵：圆肚炼金炸弹 + 顶部八芒星火花
                        {
                            float bomb = Mathf.Clamp01((0.29f - Mathf.Sqrt(u * u + (v + 0.10f) * (v + 0.10f))) * 32f);
                            float neck = Mathf.Clamp01((0.02f - SdfBox(u, v, 0f, 0.20f, 0.07f, 0.06f)) * 32f);
                            float fuse = Mathf.Clamp01((0.032f - DistSeg(u, v, 0f, 0.26f, 0.14f, 0.38f)) * 36f);
                            float spark = Mathf.Clamp01((0.15f - (Mathf.Abs(u - 0.18f) + Mathf.Abs(v - 0.40f))) * 28f);
                            sym = Mathf.Max(Mathf.Max(bomb * 0.85f, neck), Mathf.Max(fuse, spark));
                            break;
                        }
                        default: // 游侠轻骑射手：张弓满月 + 羽箭穿过
                        {
                            float arcDist = Mathf.Abs(Mathf.Sqrt((u + 0.14f) * (u + 0.14f) + v * v) - 0.42f);
                            float bow = u > -0.16f ? Mathf.Clamp01((0.044f - arcDist) * 34f) : 0f;
                            float str = Mathf.Clamp01((0.024f - DistSeg(u, v, -0.14f, -0.40f, -0.14f, 0.40f)) * 38f);
                            float arrow = Mathf.Clamp01((0.036f - DistSeg(u, v, -0.32f, 0f, 0.44f, 0f)) * 38f);
                            float tipU = Mathf.Clamp01((0.042f - DistSeg(u, v, 0.44f, 0f, 0.26f, 0.14f)) * 38f);
                            float tipD = Mathf.Clamp01((0.042f - DistSeg(u, v, 0.44f, 0f, 0.26f, -0.14f)) * 38f);
                            sym = Mathf.Max(Mathf.Max(bow, str), Mathf.Max(arrow, Mathf.Max(tipU, tipD)));
                            break;
                        }
                    }

                    Color bgCol = Color.Lerp(accent * 0.24f, new Color(0.05f, 0.08f, 0.15f, 1f), Mathf.Clamp01(r * 1.1f));
                    bgCol.a = discMask * 0.92f;
                    float ringWeight = Mathf.Clamp01(Mathf.Max(outerRing, Mathf.Max(innerRing, studs)));
                    Color c = Color.Lerp(bgCol, gold, ringWeight);
                    c = Color.Lerp(c, Color.Lerp(gold, Color.white, 0.28f), sym);
                    c.a = Mathf.Clamp01(Mathf.Max(bgCol.a, Mathf.Max(ringWeight, sym)));
                    px[y * s + x] = c;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        // ------------------------------------------------------------ UGUI 构造小助手

        static GameObject MakePanel(Transform parent, string name, Vector2 pos, Vector2 size, Color col, bool raycast, Sprite sprite = null, Image.Type imgType = Image.Type.Simple)
        {
            var go = new GameObject(name);
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            if (sprite)
            {
                img.sprite = sprite;
                img.type = imgType;
            }
            img.color = col;
            img.raycastTarget = raycast;
            return go;
        }

        static Text MakeText(Transform parent, string name, Vector2 pos, Vector2 size, Font font, int fontSize, Color col, TextAnchor align)
        {
            var go = new GameObject(name);
            var rt = go.AddComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var txt = go.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = fontSize;
            txt.color = col;
            txt.alignment = align;
            txt.raycastTarget = false;
            return txt;
        }

        (Button, Image, Text) MakeButton(Transform parent, string name, Vector2 pos, Vector2 size, Color bgCol, Font font, UnityEngine.Events.UnityAction onClick, string initTxt = "")
        {
            var go = MakePanel(parent, name, pos, size, bgCol, true, spBevelBtn, Image.Type.Sliced);
            var img = go.GetComponent<Image>();
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(onClick);
            var txt = MakeText(go.transform, "Label", Vector2.zero, size - new Vector2(10f, 6f), font, 14, Color.white, TextAnchor.MiddleCenter);
            txt.fontStyle = FontStyle.Bold;
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 12;
            txt.resizeTextMaxSize = 15;
            txt.text = initTxt;
            return (btn, img, txt);
        }
    }
}
