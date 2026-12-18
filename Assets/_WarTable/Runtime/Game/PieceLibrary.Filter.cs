using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace WarTable.Game
{
    /// <summary>
    /// 棋子库第 3 步（12-17 用户反馈 4.1）：分类 / 筛选 / 排序 / 收藏 / 编组，全部做成实物，头显里不打字。
    /// - 陈列架底座下面拉出一只卡片目录抽屉：里面立着三张索引卡（阵营 / 品质 / 收藏），看着捏一下翻到下一张，只翻到自己有的；
    ///   抽屉前面板贴三片排序拨片（按入手 / 按品质 / 按阵营），捏哪片选哪片。职业本来就是 6 列，不另做分类。
    /// - 细看时展牌左边一块小木台：“收藏”纸签，捏一下盖红蜡封（架子上那尊的底座前也贴一枚小蜡封），再捏揭掉。
    /// - 备战托盘前沿三张编组小签（一 / 二 / 三）：捏哪张换哪组。
    /// - 筛到一个都没有：中间台阶贴一张“暂无 · 清除筛选”，捏它全部复位（不拒绝玩家）；新到的 / 放回仓库的棋子被筛选挡住时卡片自动翻回“全部”。
    /// </summary>
    public partial class PieceLibrary
    {
        Transform drawer, cardsRoot, favOnlySeal, favSeal;
        Btn bFac, bQual, bFavOnly, bEmpty, bFav, bIni;
        readonly Btn[] bSort = new Btn[3], bTabs = new Btn[3];
        readonly List<Btn> drawerBtns = new();
        static readonly string[] SortKeys = { "so_date", "so_grade", "so_side" };
        float drawerK;
        int matched;
        Material waxMat;
        readonly Material[] paperMats = new Material[3];
        Mesh sealMesh;

        const float DrawerW = 0.64f, FrontZ = -0.093f;

        // ================================================================ 搭

        void BuildDrawer()
        {
            drawer = new GameObject("Drawer").transform; drawer.SetParent(face, false);
            // 空白卡用不受光的纸面（同纸签一个着色器）：MiniLit 的附加灯不认渲染层、每个物体只分到 1～2 盏，
            // 哪叠卡分到哪盏聚光灯说不准（12-17 第四叠就发灰蓝），头显上只有 1 盏更乱。前中后三张一张比一张暗一点，叠着也分得清。
            for (int k = 0; k < 3; k++)
            {
                var m = new Material(Shader.Find("WarTable/CoverUnlit")) { name = "M_IndexCard" + k, renderQueue = WarTable.Campaign.CampaignArt.QTop - 1 };   // 排在纸签前面画
                m.SetTexture("_BaseMap", Texture2D.whiteTexture);
                float f = k == 0 ? 1f : k == 1 ? 0.94f : 0.88f;
                m.SetColor("_BaseColor", new Color(0.83f * f, 0.80f * f, 0.72f * f, 1f));   // 旧卡片的米黄，比纸签暗一档
                paperMats[k] = m;
            }
            // 抽屉：深焙胡桃木底板/前面板/侧板 + 古铜鎏金前沿压条/双拉环/卡片穿杆（与皇家展柜一体成形）
            var dWood = cabinetWalnut ? cabinetWalnut : walnut;
            var dMetal = cabinetBrass ? cabinetBrass : iron;
            const float DD = 0.15f;
            Box(drawer, dWood, new Vector3(0f, -0.042f, FrontZ + 0.012f + DD * 0.5f), new Vector3(DrawerW - 0.02f, 0.005f, DD), 0.0015f, "Floor");
            Box(drawer, dWood, new Vector3(0f, -0.023f, FrontZ + 0.006f), new Vector3(DrawerW, 0.042f, 0.012f), 0.003f, "Front");
            for (int s = -1; s <= 1; s += 2)
            {
                Box(drawer, dWood, new Vector3(s * (DrawerW * 0.5f - 0.006f), -0.024f, FrontZ + 0.012f + DD * 0.5f), new Vector3(0.012f, 0.036f, DD), 0.002f, "Side");
                float px = s * (DrawerW * 0.5f - 0.05f);
                for (int k = -1; k <= 1; k += 2)
                    Box(drawer, dMetal, new Vector3(px + k * 0.014f, -0.023f, FrontZ - 0.005f), new Vector3(0.0045f, 0.0045f, 0.012f), 0.001f, "PullPost");
                Box(drawer, dMetal, new Vector3(px, -0.023f, FrontZ - 0.011f), new Vector3(0.038f, 0.0055f, 0.0055f), 0.0015f, "PullBar");
            }
            Box(drawer, dMetal, new Vector3(0f, -0.0035f, FrontZ + 0.006f), new Vector3(DrawerW + 0.004f, 0.0035f, 0.014f), 0.001f, "FrontRail");
            Box(drawer, dMetal, new Vector3(0f, -0.0425f, FrontZ + 0.006f), new Vector3(DrawerW + 0.004f, 0.0030f, 0.013f), 0.001f, "FrontRailLow");
            Box(drawer, dMetal, new Vector3(0f, -0.034f, FrontZ + 0.07f), new Vector3(DrawerW - 0.04f, 0.004f, 0.004f), 0.0012f, "Rod");

            // 四叠索引卡微调至 y=-0.027f、仰角 18°：与上方古铜底边彻底留出清晰呼吸缝，不碰底栏古铜压条
            cardsRoot = new GameObject("Cards").transform; cardsRoot.SetParent(drawer, false);
            cardsRoot.localPosition = new Vector3(0f, -0.027f, FrontZ + 0.044f);
            cardsRoot.localRotation = Quaternion.Euler(18f, 0f, 0f);
            float[] xs = CardXs;
            var rng = new System.Random(1217);
            for (int i = 0; i < 4; i++)
                for (int k = 1; k <= 3; k++)
                {
                    float w = 0.1f + (float)rng.NextDouble() * 0.014f, h = 0.042f + (float)rng.NextDouble() * 0.008f;
                    var t = MeshObj(cardsRoot, ChamferBox(new Vector3(w, h, 0.0008f), 0.0003f), paperMats[k - 1], "Blank");
                    t.localPosition = new Vector3(xs[i] + ((float)rng.NextDouble() - 0.5f) * 0.008f, h * 0.5f, k * 0.0055f);
                    t.localRotation = Quaternion.Euler(0f, 0f, ((float)rng.NextDouble() - 0.5f) * 3f);
                }
            bFac = MakeBtn(cardsRoot, "fc_all", 0.05f, new Vector3(xs[0], 0.025f, 0f), -1.2f, () => CycleFilter(0));
            bQual = MakeBtn(cardsRoot, "fq_all", 0.05f, new Vector3(xs[1], 0.025f, 0f), 0.9f, () => CycleFilter(1));
            bFavOnly = MakeBtn(cardsRoot, "ff_all", 0.05f, new Vector3(xs[2], 0.025f, 0f), -0.7f, ToggleFavOnly);
            // 12-17 补做“搜索”：头显里不打字（PICO 没有公开的系统键盘接口），改成卡片目录式的首字母分隔卡
            bIni = MakeBtn(cardsRoot, "fi_all", 0.05f, new Vector3(xs[3], 0.025f, 0f), 1.1f, IniPress);
            favOnlySeal = MakeSeal(bFavOnly.chip.root, 0.022f, false);
            favOnlySeal.localScale = Vector3.zero;
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                bSort[i] = MakeBtn(drawer, SortKeys[i], 0.026f, new Vector3(0f, -0.023f, FrontZ - 0.0012f), (i - 1) * 1.4f, () => SetSort(k));
            }
            drawerBtns.AddRange(new[] { bFac, bQual, bFavOnly, bIni, bSort[0], bSort[1], bSort[2] });

            // 筛空了：中间一级台阶的立面上贴一张纸条，捏它清除筛选
            bEmpty = MakeBtn(face, "empty_clear", 0.034f, new Vector3(0f, BaseH + StepH * 0.5f, StepD - 0.0015f), 1.2f, () => { if (!busy && mode == Mode.Shelf) { ClearFiltersVisual(); StartCoroutine(RefilterSeq()); } });

            // 细看时展牌左边的小木台：“收藏”纸签 + 盖上去的红蜡封（同步深胡桃木 + 古铜鎏金上下双轨与夹具）
            var block = favBlock = new GameObject("FavBlock").transform; block.SetParent(plaque, false);
            block.localPosition = new Vector3(-0.19f, 0f, 0f);
            Box(block, dWood, new Vector3(0f, 0f, 0.004f), new Vector3(0.07f, 0.056f, 0.009f), 0.0024f, "Board");
            Box(block, dMetal, new Vector3(0f, 0.029f, 0.004f), new Vector3(0.074f, 0.0052f, 0.012f), 0.0015f, "Rail");
            Box(block, dMetal, new Vector3(0f, -0.029f, 0.004f), new Vector3(0.074f, 0.0042f, 0.011f), 0.0012f, "RailLow");
            Box(block, dMetal, new Vector3(0.033f, 0f, 0.004f), new Vector3(0.006f, 0.042f, 0.0065f), 0.0014f, "Clamp");   // 和展牌夹在一起
            bFav = MakeBtn(block, "act_fav", 0.022f, new Vector3(-0.004f, -0.01f, -0.003f), 1.5f, ToggleFav);
            favSeal = MakeSeal(block, 0.026f, false);
            favSeal.localPosition = new Vector3(0.014f, 0.01f, -0.005f);
            favSeal.localScale = Vector3.zero;
            LayoutFavBlock();
            SyncDrawerKeys();
        }

        Transform favBlock;

        /// <summary>
        /// 12-17：收藏小木台按纸签宽度定（英文 STARRED 0.09 m，比原来 7 cm 的木台宽，会伸出去压到展牌上的章）。
        /// 右边始终夹在展牌左沿外 5 mm；蜡封贴在纸签右上角。中文还是原来的 7 cm。
        /// </summary>
        void LayoutFavBlock()
        {
            if (!favBlock || bFav == null) return;
            float cw = 0f;
            foreach (var k in new[] { "act_fav", "act_faved" })
            {
                var t = Tex(k);
                if (t) cw = Mathf.Max(cw, 0.022f * t.width / t.height);
            }
            float bw = Mathf.Max(0.07f, cw + 0.016f);
            favBlock.localPosition = new Vector3(-0.155f - bw * 0.5f, 0f, 0f);
            var board = favBlock.Find("Board"); var rail = favBlock.Find("Rail"); var low = favBlock.Find("RailLow"); var clamp = favBlock.Find("Clamp");
            if (board) board.localScale = new Vector3(bw / 0.07f, 1f, 1f);
            if (rail) rail.localScale = new Vector3((bw + 0.004f) / 0.074f, 1f, 1f);
            if (low) low.localScale = new Vector3((bw + 0.004f) / 0.074f, 1f, 1f);
            if (clamp) clamp.localPosition = new Vector3(bw * 0.5f - 0.002f, 0f, 0.004f);
            favSeal.localPosition = new Vector3(-0.004f + cw * 0.5f - 0.006f, 0.01f, -0.005f);
        }

        /// <summary>一枚红蜡封：蜡饼（车削件，有厚度）+ 压了四芒星印的蜡面纸片。flat = 平放（贴在台阶上），否则立着朝玩家。</summary>
        Transform MakeSeal(Transform parent, float d, bool flat)
        {
            if (!waxMat)
            {
                waxMat = new Material(walnut) { name = "M_Wax" };
                waxMat.SetTexture("_BaseMap", Texture2D.whiteTexture);
                waxMat.SetColor("_BaseColor", new Color(0.36f, 0.06f, 0.05f, 1f));
                if (waxMat.HasProperty("_Smoothness")) waxMat.SetFloat("_Smoothness", 0.45f);
                if (waxMat.HasProperty("_BumpMap")) waxMat.SetTexture("_BumpMap", null);
                sealMesh = Lathe(new[] { new Vector2(0f, 0f), new Vector2(0.4f, 0f), new Vector2(0.415f, 0.05f), new Vector2(0.38f, 0.1f), new Vector2(0f, 0.1f) }, 28);
            }
            var t = new GameObject("Seal").transform; t.SetParent(parent, false);
            var body = new GameObject("Body").transform; body.SetParent(t, false);
            var disc = MeshObj(body, sealMesh, waxMat, "Wax");
            disc.localScale = Vector3.one * d;
            var top = MakeChip(body, "x_wax", d, new Vector3(0f, d * 0.1f + 0.0003f, 0f), 0f);
            top.root.localRotation = Quaternion.Euler(90f, 0f, 0f);
            body.localRotation = flat ? Quaternion.identity : Quaternion.Euler(-90f, 0f, 0f);   // 立着：蜡面朝 -z（玩家）
            return t;
        }

        /// <summary>托盘前沿的三张编组小签（展示区第一次搭好后建）。</summary>
        void BuildTabs()
        {
            if (bTabs[0] != null || !desk || !desk.TrayT) return;
            for (int i = 0; i < 3; i++)
            {
                int g = i + 1;
                bTabs[i] = MakeBtn(desk.TrayT, "tg_" + g, 0.026f, new Vector3(0.09f + i * 0.032f, 0.016f, -PieceDesk.TrayD * 0.5f - 0.0025f), (i - 1) * 2f, () => SwitchGroup(g));
            }
            SyncTabs();
            ShowButtons(mode);
        }

        // ================================================================ 排版（换语言 / 换卡时）

        void LayoutDrawer()
        {
            if (!drawer) return;
            float ch = Loc.Current == Loc.Lang.Zh ? 0.05f : 0.046f;   // 英文卡的字相对卡片更大，卡片略矮，字高都在 1.1° 以上
            float[] xs = CardXs;
            var cards = new[] { bFac, bQual, bFavOnly, bIni };
            for (int i = 0; i < 4; i++)
            {
                var c = cards[i].chip;
                c.h = ch; ApplyChip(c);
                cards[i].rest = new Vector3(xs[i], ch * 0.5f, 0f);
            }
            favOnlySeal.localPosition = new Vector3(bFavOnly.chip.w * 0.5f + 0.001f, ch * 0.5f + 0.001f, -0.0025f);   // 压在纸签右上角，不盖字
            float tot = -0.012f;
            foreach (var b in bSort) { ApplyChip(b.chip); tot += b.chip.w + 0.012f; }
            float x = -tot * 0.5f;
            foreach (var b in bSort) { b.rest = new Vector3(x + b.chip.w * 0.5f, -0.023f, FrontZ - 0.0012f) + (b.chip.key.EndsWith("_on") ? new Vector3(0f, 0f, -0.003f) : Vector3.zero); x += b.chip.w + 0.012f; }
            if (bTabs[0] != null)
            {
                float tx = 0.072f;
                foreach (var b in bTabs) { ApplyChip(b.chip); b.rest = new Vector3(tx + b.chip.w * 0.5f, 0.016f + (b.chip.key.EndsWith("_on") ? 0.004f : 0f), -PieceDesk.TrayD * 0.5f - 0.0025f); tx += b.chip.w + 0.006f; }
            }
        }

        /// <summary>抽屉里四叠卡的位置：阵营 / 品质 / 收藏 / 首字母。</summary>
        static readonly float[] CardXs = { -0.232f, -0.077f, 0.077f, 0.232f };

        static string FactionCard(string f) => f switch { "" => "all", "vd" => "void", "ag" => "argent", _ => "custom" };

        void SyncDrawerKeys()
        {
            if (!drawer) return;
            bFac.chip.key = "fc_" + FactionCard(PieceStore.FilterFaction);
            bQual.chip.key = "fq_" + (PieceStore.FilterQuality.Length > 0 ? PieceStore.FilterQuality : "all");
            bFavOnly.chip.key = PieceStore.FilterFav ? "ff_only" : "ff_all";
            bIni.chip.key = "fi_" + (PieceStore.FilterInitial.Length > 0 ? PieceStore.FilterInitial : "all");
            favOnlySeal.localScale = Vector3.one * (PieceStore.FilterFav ? 1f : 0f);
            for (int i = 0; i < 3; i++) bSort[i].chip.key = SortKeys[i] + (PieceStore.SortMode == i ? "_on" : "");
            LayoutDrawer();
        }

        void SyncTabs()
        {
            if (bTabs[0] == null) return;
            for (int i = 0; i < 3; i++) bTabs[i].chip.key = "tg_" + (i + 1) + (PieceStore.TrayGroup == i + 1 ? "_on" : "");
            LayoutDrawer();
        }

        /// <summary>ShowButtons 的筛选部分：非陈列架模式（细看/上传/兑换）时连同抽屉按钮一并隐藏，避免与前景转台铭牌栏撞车。</summary>
        void ShowFilterButtons(Mode m)
        {
            if (!drawer) return;
            foreach (var b in drawerBtns) { b.visible = m == Mode.Shelf; b.on = m == Mode.Shelf; }
            bEmpty.visible = m == Mode.Shelf && matched == 0 && PieceStore.FilterActive;
            bFav.visible = m == Mode.Inspect;
            if (favBlock) favBlock.gameObject.SetActive(m == Mode.Inspect);
            if (m != Mode.Inspect && favSeal) favSeal.localScale = Vector3.zero;
            foreach (var b in bTabs) if (b != null) { b.visible = desk && desk.Shown; b.on = m == Mode.Shelf; }
        }

        bool IsDrawerBtn(Btn b) => drawerBtns.Contains(b);

        // ================================================================ 每帧

        void TickFilter(float dt)
        {
            if (!drawer) return;
            // 抽屉：仅在陈列架浏览模式（Mode.Shelf）滑出；进入细看/上传/兑换或关闭时先平稳收回底座，避免与前景铭牌栏叠压
            float intro = openT >= 0f ? Time.time - openT : 0f;
            bool wantDrawer = !closing && mode == Mode.Shelf && intro >= 0.35f;
            drawerK = Mathf.MoveTowards(drawerK, wantDrawer ? 1f : 0f, dt * 2.8f);
            drawer.gameObject.SetActive(drawerK > 0.001f);
            float slide = Smooth(drawerK / 0.6f), stand = Smooth((drawerK - 0.6f) / 0.4f);
            drawer.localPosition = new Vector3(0f, 0f, 0.1f * (1f - slide));
            cardsRoot.localRotation = Quaternion.Euler(Mathf.Lerp(86f, 20f, stand), 0f, 0f);

            // 收藏过的棋子：底座前的台阶上贴一枚小蜡封（仅陈列架浏览模式显示）
            foreach (var p in pieces)
            {
                if (!p.seal) continue;
                bool show = mode == Mode.Shelf && p.Filled && p.go && p.pop > 0.9f && !p.flying && !paging && p != inspected && PieceStore.Fav(p.def.id);
                float s = Mathf.MoveTowards(p.seal.localScale.x, show ? 1f : 0f, dt * 6f);
                p.seal.localScale = Vector3.one * s;
            }
            TickIni();
        }

        // ================================================================ 操作

        /// <summary>翻阵营（which = 0）/ 品质（1）卡：只翻到自己拥有的值（全部 → 有的那几个 → 全部）。</summary>
        void CycleFilter(int which)
        {
            if (busy || mode != Mode.Shelf) return;
            var opts = new List<string> { "" };
            var ranks = new List<int> { -1 };
            foreach (var rec in PieceStore.OwnedList)
            {
                var d = PieceCatalog.Get(rec.id);
                if (!d.Valid) continue;
                string k = which == 0 ? d.faction : PieceStore.QualityKey(d.quality);
                if (opts.Contains(k)) continue;
                int r = which == 0 ? FactionRank(d.faction) : (int)d.quality;
                int at = ranks.FindIndex(x => x > r);
                if (at < 0) at = ranks.Count;
                opts.Insert(at, k); ranks.Insert(at, r);
            }
            string cur = which == 0 ? PieceStore.FilterFaction : PieceStore.FilterQuality;
            string next = opts[(Mathf.Max(0, opts.IndexOf(cur)) + 1) % opts.Count];
            if (which == 0) PieceStore.FilterFaction = next; else PieceStore.FilterQuality = next;
            var b = which == 0 ? bFac : bQual;
            StartCoroutine(FlipCard(b, which == 0 ? "fc_" + FactionCard(next) : "fq_" + (next.Length > 0 ? next : "all")));
            StartCoroutine(RefilterSeq());
        }

        // ---------------------------------------------------------------- 首字母卡（12-17 补做“搜索”）
        // 捏一下 = 翻到下一个有棋子的字母；捏住左右拖 = 像用拇指拨一叠卡那样连着翻（每 1.8 cm 一张，往右拨往后翻），松手停在那张再重排。
        // 只翻到“在仓库里、而且符合其它筛选”的棋子有的字母，不会翻到空的。中文按拼音首字母，英文按英文名首字母。

        int iniSide = -9, iniSteps; float iniT; Vector3 iniHand; Vector2 iniMouse; string iniStart;

        void IniPress()
        {
            if (busy || mode != Mode.Shelf || iniSide != -9) return;
            iniT = Time.time; iniSteps = 0; iniStart = PieceStore.FilterInitial;
            if (mr && mr.Active) { iniSide = mr.PinchDownR ? 1 : mr.PinchDownL ? 0 : Mathf.Max(0, mr.LastPointerHand); iniHand = Hand(iniSide).pinchPoint; }
            else if (Mouse.current != null && Mouse.current.leftButton.isPressed) { iniSide = -1; iniMouse = Mouse.current.position.ReadValue(); }
            else iniSide = -2;   // 走查脚本：当成捏一下
        }

        void TickIni()
        {
            if (iniSide == -9) return;
            bool held; float dx;
            if (iniSide >= 0) { var h = Hand(iniSide); held = h.pinch || !h.tracked && Time.time - iniT < 0.2f; dx = h.tracked ? face.InverseTransformVector(h.pinchPoint - iniHand).x : 0f; }
            else if (iniSide == -1) { held = Mouse.current != null && Mouse.current.leftButton.isPressed; dx = Mouse.current != null ? (Mouse.current.position.ReadValue() - iniMouse).x * 0.0025f : 0f; }   // 鼠标 10 像素 ≈ 2.5 cm
            else { held = false; dx = 0f; }
            if (held)
            {
                int want = (int)(dx / 0.018f);
                if (want != iniSteps && Time.time - iniT > 0.12f) { Riffle(want - iniSteps); iniSteps = want; }
                return;
            }
            iniSide = -9;
            if (iniSteps == 0 && Time.time - iniT < 0.6f) Riffle(1);   // 只是捏了一下：翻到下一张
            if (PieceStore.FilterInitial != iniStart) StartCoroutine(RefilterSeq());
        }

        /// <summary>现在能翻到的字母：“全部” + 仓库里符合其它筛选的棋子的首字母（A–Z 排好）。</summary>
        List<string> IniOptions()
        {
            var opts = new List<string>();
            string ff = PieceStore.FilterFaction, fq = PieceStore.FilterQuality; bool fav = PieceStore.FilterFav;
            foreach (var rec in PieceStore.OwnedList)
            {
                if (rec.zone == PieceStore.Zone.Desk || rec.zone == PieceStore.Zone.Tray) continue;
                var d = PieceCatalog.Get(rec.id);
                if (!d.Valid) continue;
                if (ff.Length > 0 && d.faction != ff || fq.Length > 0 && PieceStore.QualityKey(d.quality) != fq || fav && !rec.fav) continue;
                string k = PieceCatalog.Initial(d);
                if (!string.IsNullOrEmpty(k) && !opts.Contains(k)) opts.Add(k);
            }
            opts.Sort(System.StringComparer.Ordinal);
            opts.Insert(0, "");
            return opts;
        }

        void Riffle(int d)
        {
            var opts = IniOptions();
            int i = Mathf.Max(0, opts.IndexOf(PieceStore.FilterInitial));
            i = ((i + d) % opts.Count + opts.Count) % opts.Count;
            PieceStore.FilterInitial = opts[i];
            StartCoroutine(FlipCard(bIni, "fi_" + (opts[i].Length > 0 ? opts[i] : "all")));
        }

        /// <summary>换语言：中英文的首字母不是一套，首字母筛选复位。</summary>
        int iniLangSeen = -1;
        void ResetIniOnLang()
        {
            int l = (int)Loc.Current;
            bool changed = iniLangSeen >= 0 && iniLangSeen != l;
            iniLangSeen = l;
            if (!changed || !drawer) return;
            SyncDrawerKeys();   // 存档里的首字母是另一种语言的 → 读出来就是“全部”
            if (mode == Mode.Shelf && !busy) StartCoroutine(RefilterSeq());
        }

        /// <summary>走查用：拨 n 张首字母卡（正 = 往后），然后重排。</summary>
        public void DebugRiffle(int n)
        {
            if (busy || mode != Mode.Shelf) return;
            string before = PieceStore.FilterInitial;
            Riffle(n);
            if (PieceStore.FilterInitial != before) StartCoroutine(RefilterSeq());
        }

        public string DebugIniOptions() => string.Join(",", IniOptions().ConvertAll(x => x.Length > 0 ? x : "全部"));

        void ToggleFavOnly()
        {
            if (busy || mode != Mode.Shelf) return;
            bool on = !PieceStore.FilterFav;
            PieceStore.FilterFav = on;
            StartCoroutine(FlipCard(bFavOnly, on ? "ff_only" : "ff_all"));
            StartCoroutine(SealSet(favOnlySeal, on, 0.3f));
            StartCoroutine(RefilterSeq());
        }

        void SetSort(int i)
        {
            if (busy || mode != Mode.Shelf || PieceStore.SortMode == i) return;
            PieceStore.SortMode = i;
            SyncDrawerKeys();
            StartCoroutine(Pulse(bSort[i].chip.root, 1f));
            StartCoroutine(RefilterSeq());
        }

        /// <summary>筛选 / 排序变了：架子整页缩回 → 按新条件重排（回到第 1 页）→ 冒出来。</summary>
        IEnumerator RefilterSeq()
        {
            busy = true;
            Collect();
            yield return TurnTo(0, 1);
            ShowButtons(mode);
            yield return new WaitForSeconds(0.25f);
            busy = false;
        }

        /// <summary>筛选全部复位，卡片一张张翻回“全部”（不重排，调用方自己排）。</summary>
        void ClearFiltersVisual()
        {
            bool f = PieceStore.FilterFaction.Length > 0, q = PieceStore.FilterQuality.Length > 0, v = PieceStore.FilterFav, n = PieceStore.FilterInitial.Length > 0;
            PieceStore.ClearFilters();
            if (!drawer) return;
            if (f) StartCoroutine(FlipCard(bFac, "fc_all"));
            if (q) StartCoroutine(FlipCard(bQual, "fq_all", 0.08f));
            if (v) { StartCoroutine(FlipCard(bFavOnly, "ff_all", 0.16f)); StartCoroutine(SealSet(favOnlySeal, false, 0.16f)); }
            if (n) StartCoroutine(FlipCard(bIni, "fi_all", 0.24f));
        }

        /// <summary>id 在第几页 / 哪一格；被筛选挡住了就先把筛选复位（卡片翻回“全部”）再找——新到的、放回仓库的棋子一定看得见。</summary>
        int PageOfReveal(string id, out int slot)
        {
            int pg = PageOf(id, out slot);
            if (pg >= 0 || !PieceStore.FilterActive) return pg;
            ClearFiltersVisual();
            return PageOf(id, out slot);
        }

        /// <summary>收藏 / 取消收藏（细看时）：蜡封砸下去 / 揭起来，纸签换成“已收藏 / 收藏”。</summary>
        void ToggleFav()
        {
            if (inspected == null || !inspected.Filled || mode != Mode.Inspect) return;
            bool on = !PieceStore.Fav(inspected.def.id);
            PieceStore.SetFav(inspected.def.id, on);
            bFav.chip.key = on ? "act_faved" : "act_fav"; ApplyChip(bFav.chip);
            StartCoroutine(SealSet(favSeal, on, 0f));
            if (!on && sound) sound.Cue("page");
        }

        void RefreshFav()
        {
            if (inspected == null || !bFav.chip.root) return;
            bool on = PieceStore.Fav(inspected.def.id);
            bFav.chip.key = on ? "act_faved" : "act_fav"; ApplyChip(bFav.chip);
            favSeal.localScale = Vector3.one * (on ? 1f : 0f);
        }

        /// <summary>盖蜡封：从 1.6 倍砸下来 + 盖章声；揭掉：往上抬一点、缩没。</summary>
        IEnumerator SealSet(Transform t, bool on, float delay)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            if (!t) yield break;
            var p0 = t.localPosition;
            if (on)
            {
                if (sound) sound.Cue("stamp");
                for (float u = 0f; u < 0.16f; u += Time.deltaTime) { t.localScale = Vector3.one * Mathf.Lerp(1.6f, 1f, Smooth(u / 0.16f)); yield return null; }
                t.localScale = Vector3.one;
            }
            else
            {
                float s0 = t.localScale.x;
                for (float u = 0f; u < 0.2f; u += Time.deltaTime)
                {
                    float e = Smooth(u / 0.2f);
                    t.localScale = Vector3.one * s0 * (1f - e);
                    t.localPosition = p0 + new Vector3(0f, 0.008f * e, -0.006f * e);
                    yield return null;
                }
                t.localScale = Vector3.zero; t.localPosition = p0;
            }
        }

        /// <summary>翻卡：这张往后倒下去（立着的边转到平），换成下一张，再从前面立起来。</summary>
        IEnumerator FlipCard(Btn b, string key, float delay = 0f)
        {
            if (delay > 0f) yield return new WaitForSeconds(delay);
            var r = b.chip.root;
            var r0 = Quaternion.Euler(0f, 0f, b.tilt);
            if (sound) sound.Cue("page");
            for (float u = 0f; u < 0.11f; u += Time.deltaTime) { r.localRotation = r0 * Quaternion.Euler(84f * Smooth(u / 0.11f), 0f, 0f); yield return null; }
            b.chip.key = key; LayoutDrawer();
            for (float u = 0f; u < 0.16f; u += Time.deltaTime) { r.localRotation = r0 * Quaternion.Euler(-70f * (1f - Smooth(u / 0.16f)), 0f, 0f); yield return null; }
            r.localRotation = r0;
        }

        void SwitchGroup(int g)
        {
            if (busy || mode != Mode.Shelf || !desk || desk.Switching || PieceStore.TrayGroup == g) return;
            StartCoroutine(GroupSeq(g));
        }

        IEnumerator GroupSeq(int g)
        {
            busy = true;
            if (sound) sound.Cue("page");
            for (int i = 0; i < 3; i++) bTabs[i].chip.key = "tg_" + (i + 1) + (g == i + 1 ? "_on" : "");
            LayoutDrawer();
            yield return desk.SwitchGroup(g);
            SyncTabs();
            busy = false;
        }

        /// <summary>走查用：抽屉里三张卡 / 三片拨片 / 托盘三张签现在的键（看实物有没有跟存档对上）。</summary>
        public string DebugDrawerKeys()
        {
            if (!drawer) return "-";
            string tabs = bTabs[0] == null ? "-" : string.Join(",", System.Array.ConvertAll(bTabs, b => b.chip.key));
            return $"{bFac.chip.key} {bQual.chip.key} {bFavOnly.chip.key} {bIni.chip.key} 蜡封={(favOnlySeal.localScale.x > 0.5f ? "有" : "无")} | {bSort[0].chip.key},{bSort[1].chip.key},{bSort[2].chip.key} | {tabs} | 清除纸条={(bEmpty.visible ? "出现" : "无")} 匹配={matched}";
        }

        // ================================================================ 筛选 + 排序（Collect 用）

        static readonly List<string> factionOrder = new();
        static int factionCatalogCount = -1;

        /// <summary>阵营的先后：按目录里第一次出现的顺序（虚空 → 银誓 → 定制）。</summary>
        static int FactionRank(string f)
        {
            if (factionCatalogCount != PieceCatalog.Count)
            {
                factionOrder.Clear();
                foreach (var d in PieceCatalog.All) if (!factionOrder.Contains(d.faction)) factionOrder.Add(d.faction);
                factionCatalogCount = PieceCatalog.Count;
            }
            int i = factionOrder.IndexOf(f);
            return i < 0 ? factionOrder.Count : i;
        }

        struct Cand { public string id; public PieceCatalog.Def d; public int i; }
        readonly List<Cand> cands = new();

        /// <summary>按当前筛选挑出仓库里的棋子、按当前排序排好，分到 6 列。</summary>
        void CollectFiltered()
        {
            foreach (var l in byRole) l.Clear();
            cands.Clear();
            string ff = PieceStore.FilterFaction, fq = PieceStore.FilterQuality, fi = PieceStore.FilterInitial; bool fav = PieceStore.FilterFav;
            var list = PieceStore.OwnedList;
            for (int i = 0; i < list.Count; i++)
            {
                var rec = list[i];
                if (rec.zone == PieceStore.Zone.Desk || rec.zone == PieceStore.Zone.Tray) continue;   // 摆到展示台 / 备战托盘上的不在仓库里
                var d = PieceCatalog.Get(rec.id);
                if (!d.Valid) continue;
                if (ff.Length > 0 && d.faction != ff) continue;
                if (fq.Length > 0 && PieceStore.QualityKey(d.quality) != fq) continue;
                if (fav && !rec.fav) continue;
                if (fi.Length > 0 && PieceCatalog.Initial(d) != fi) continue;
                cands.Add(new Cand { id = rec.id, d = d, i = i });
            }
            switch (PieceStore.SortMode)
            {
                case 1: cands.Sort((a, b) => a.d.quality != b.d.quality ? b.d.quality.CompareTo(a.d.quality) : a.i.CompareTo(b.i)); break;
                case 2: cands.Sort((a, b) => { int x = FactionRank(a.d.faction), y = FactionRank(b.d.faction); return x != y ? x.CompareTo(y) : a.i.CompareTo(b.i); }); break;
            }
            int most = 0;
            foreach (var c in cands)
            {
                int col = System.Array.IndexOf(PieceCatalog.Roles, c.d.role);
                if (col < 0) continue;
                byRole[col].Add(c.id);
                most = Mathf.Max(most, byRole[col].Count);
            }
            matched = cands.Count;
            pageCount = Mathf.Max(1, (most + Rows - 1) / Rows);
            page = Mathf.Clamp(page, 0, pageCount - 1);
        }
    }
}
