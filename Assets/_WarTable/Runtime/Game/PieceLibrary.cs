using System.Collections;
using System.Collections.Generic;
using WarTable;
using UnityEngine;
using UnityEngine.InputSystem;
using WarTable.Campaign;
using WarTable.Sim;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 棋子库（12-15：封面原“风格”换成“棋子库”）。浮在玩家面前的一座胡桃木阶梯陈列架：6 列职业 × 3 级台阶。
    /// 12-16 晚用户定：只放玩家已拥有的棋子（没有暗剪影），按入手顺序从前往后占格；展示的是整件雕塑（人物连岩座，封面主角那套质感）。
    /// 看着 + 捏 = 拿起来细看（转台慢转、可拖着转）→ 下实体手办订单（同事的 OrderDesk，演示：已下单 → 打印中 → 已发货）。
    /// 架子顶上两张纸签：
    ///   “上传图片”：捏起一张照片 → 投递、盖“已上传” → 架子上挂一张制作单（排队中 → 建模中 → 涂装中 → 已完成，PieceStore.Forge 后台）
    ///              → 点“收货” → 光柱、棋子落到转台、展签 → 回到自己那格、盖“新入库”；
    ///   “兑换手办卡”：手办盒里的卡（二维码 c.tripo.ai/r/{SKU}-{UUID}-{HMAC4} + 兑换码）对准扫描框 → 校验、一卡一次 → 召唤光柱 → 入库。
    /// 所有字都是贴在实物上的撕边纸 / 印章。
    /// </summary>
    public partial class PieceLibrary : MonoBehaviour
    {
        public MRInput mr;
        public Transform editorEye;
        public GameAudio sound;
        public BattleView view;
        public MenuCover menu;
        public Material walnut, iron;
        [Tooltip("离头的水平距离 / 架子底面低于眼睛多少（米）")] public float distance = 0.74f, below = 0.38f;

        public bool IsOpen { get; private set; }
        public Vector3? CurrentAimWorld { get; private set; }
        public int CurrentAimHand { get; private set; } = -1;
        public bool CurrentAimLocked { get; private set; }

        // 12-15：每列一个职业、棋子 9 cm、底座按 40K 圆底座比例放大。
        // 12-17：以后几千个棋子 → 架子固定 6 列 × 3 级 = 一页 18 格，多了翻页；格子是固定的 18 个“格位”，翻页只换格位里的模型
        const int Rows = 3;
        const float ColW = 0.118f, StepD = 0.1f, StepH = 0.06f, BaseH = 0.044f;
        static readonly float Depth = Rows * StepD + 0.05f, BoardH = BaseH + (Rows - 1) * StepH + 0.15f;
        const float PlinthH = 0.007f, PlinthK = 1.25f, InspectMul = 1.7f;
        const float SculptH = 0.12f;   // 12-16 展示雕塑整尊（含岩座）的高
        const float TTy = 0.09f, TTz = -0.15f;
        static readonly Vector3 PlaquePos = new Vector3(0f, TTy - 0.034f, TTz - 0.068f), NamePos = new Vector3(-0.03f, 0.004f, -0.003f), SlipPos = new Vector3(0.095f, -0.014f, -0.003f);
        static readonly Color Ink = new Color(0.13f, 0.14f, 0.22f, 1f);
        static readonly Color Gold = new Color(0.93f, 0.74f, 0.38f, 1f);
        static readonly Color Ivory = new Color(0.93f, 0.88f, 0.78f, 1f);

        enum Mode { Shelf, Inspect, Forge, Import }
        Mode mode = Mode.Shelf;

        sealed class Chip
        {
            public Transform root, quad; public MeshRenderer r; public string key; public float h, w, alpha = 1f; public bool hot; public int queue;
            public Rect Hit(float pad) => new Rect(-w * 0.5f - pad, -h * 0.5f - pad, w + 2f * pad, h + 2f * pad);
        }

        sealed class Btn
        {
            public Chip chip; public System.Action act; public bool on = true, visible = true; public float show, hover, tilt; public Vector3 rest;
        }

        /// <summary>
        /// 一个格位（架子上固定 18 个）：def 是现在放在这格的棋子（空格 def 无效）。
        /// go = 货架档模型（5000 面），hero = 拿到转台上时换上的细看档（3 万面），放回就卸。
        /// token：每次换棋子 +1，异步加载回来时对不上就作废（翻页翻得快时旧的回调不会塞错格子）。
        /// </summary>
        sealed class Piece
        {
            public PieceCatalog.Def def; public string asset; public Transform holder; public GameObject go, hero, heroPf;
            public Vector3 home; public float homeYaw, height, pop, hover, popAt;
            public int col, step, token, heroToken; public bool flying, loading, heroWanted; public Chip name, newStamp;
            public Transform seal;   // 收藏过的：底座前台阶上的小蜡封
            public bool Filled => def.Valid;
        }

        Transform face, shelfRoot, pieceRoot, turntable, plaque, scanFrame, scanLine;
        readonly List<Chip> chips = new();
        readonly List<Btn> buttons = new();
        readonly List<Piece> pieces = new();
        readonly List<Ray> rays = new();
        readonly Dictionary<string, Texture2D> texCache = new();
        readonly LazyFollow follow = new();
        Btn bBack, bForge, bImport, bOrder, bPut, bScan, bPhoto, bReceive, bPrev, bNext;
        readonly List<string>[] byRole = { new(), new(), new(), new(), new(), new() };
        int page, pageCount = 1;
        bool paging;
        Transform pageNum;
        string pageShown;
        Chip hdr, forgeTip, scanTip, srcStamp, orderStamp, orderSlip, inspectName, madeStamp, uploadStamp, jobHdr, jobPaper, jobStamp, jobTag;
        Transform countNum, orderNum, jobNum;
        string countShown, orderShown, jobShown, card;
        int jobStage = -1;
        float jobCheck;
        Piece inspected;
        bool built, closing, busy, dragging;
        float openT = -1f, ttShow, ttSpin, spinHold, lastDragX, frameShow;
        int hoverPiece = -1, hoverBtn = -1, lastHoverKey = -1, frameNo;
        Mesh unitQuad, plinthMesh, rimMesh, ttMesh, ttRimMesh;

        Transform Eye => mr && mr.Active ? mr.cam.transform : editorEye;

        // ================================================================ 打开 / 关闭

        /// <summary>封面上点了“棋子库”：封面隐去后架子从下方升起、棋子一列一列冒出来。</summary>
        public void Open()
        {
            if (IsOpen) return;
            if (!sound && menu) sound = menu.sound;
            if (!editorEye && menu) editorEye = menu.editorEye;
            if (!mr && menu) mr = menu.mr;
            gameObject.SetActive(true);
            IsOpen = true; closing = false; busy = false; mode = Mode.Shelf; inspected = null; dragging = false;
            carry = null; settling = false; ClearPress();
            RoomDesk.Ensure();   // 读房间扫描里的桌子（展示区放真桌面上）；这时开始读，0.75 秒后摆展示区时多半已经有结果
            StartCoroutine(OpenSeq());
        }

        IEnumerator OpenSeq()
        {
            if (!built) Build();
            Collect(); Layout();   // 按当前存档排这一页（入手了新棋子 / 存档重置后都要重排）；封面隐去这 0.75 秒正好用来加载模型
            jobStage = -1; jobCheck = 0f;
            face.gameObject.SetActive(false);
            yield return new WaitForSeconds(0.75f);
            follow.Reset();
            follow.distance = distance; follow.below = below;
            follow.Tick(transform, Eye, false, 0f);
            face.gameObject.SetActive(true);
            PlaceDesk(); desk.Show();   // 展示区（桌面上的展示台 + 备战托盘）和架子一起出来
            openT = Time.time;
            foreach (var p in pieces) { p.pop = 0f; p.holder.localScale = Vector3.zero; p.popAt = openT + 0.15f + p.col * 0.07f + p.step * 0.05f; }
            ShowButtons(Mode.Shelf, instant: true);
            ApplyLang();
            if (sound) sound.Cue("page");
        }

        void Close()
        {
            if (closing) return;
            closing = true;
            if (sound) sound.Cue("page");
            StartCoroutine(CloseSeq());
        }

        IEnumerator CloseSeq()
        {
            float t = 0f, dur = 0.55f;
            var from = shelfRoot.localPosition;
            if (desk) desk.Hide();
            while (t < dur)
            {
                t += Time.deltaTime;
                float u = Mathf.Clamp01(t / dur), e = u * u;
                face.localScale = Vector3.one * Mathf.Lerp(1f, 0.92f, e);
                face.localPosition = new Vector3(0f, -0.08f * e, 0f);
                foreach (var p in pieces) p.holder.localScale = Vector3.one * Mathf.Clamp01(1f - u * 1.6f + (p.col * 0.03f));
                foreach (var b in buttons) b.show = 1f - u;
                TickButtons(0f);
                yield return null;
            }
            face.localScale = Vector3.one; face.localPosition = Vector3.zero;
            face.gameObject.SetActive(false);
            // 关上就把所有格位的模型都还回去（不在玩家面前的棋子一个都不留在内存里）
            foreach (var p in pieces) Unbind(p);
            PieceAssets.Source.Trim(true);
            IsOpen = false; closing = false; openT = -1f;
            CurrentAimWorld = null; CurrentAimHand = -1; CurrentAimLocked = false;
            if (menu) menu.ReturnFromLibrary();
            gameObject.SetActive(false);
        }

        void OnEnable() { Loc.Changed += ApplyLang; WidenLights(true); }
        void OnDisable() { Loc.Changed -= ApplyLang; WidenLights(false); }

        /// <summary>
        /// 12-17：棋子库开着时，把“每个物体最多吃几盏附加灯”从 2 临时提到 4，关上还原。
        /// 陈列架两盏 + 展示台两盏聚光灯离得很近（主光离柜子只有约 0.4 m），上限 2 时每个木件 / 铁件吃哪两盏说不准，
        /// 同一个机位每次进来颜色都不一样（抽屉前板一次暖棕一次发暗、横杆一次棕一次灰蓝）。开着库时封面 / 巨像的灯都关着，
        /// 附近就这 4 盏，提到 4 = 每件都吃全，次次一样。雕塑本来就按光照层只认自己那两盏，不受影响。
        /// </summary>
        static int savedLightLimit = -1;

        static void WidenLights(bool on)
        {
            var a = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            if (!a) return;
            if (on)
            {
                if (savedLightLimit >= 0) return;
                savedLightLimit = a.maxAdditionalLightsCount;
                a.maxAdditionalLightsCount = Mathf.Max(savedLightLimit, 4);
            }
            else if (savedLightLimit >= 0)
            {
                a.maxAdditionalLightsCount = savedLightLimit;
                savedLightLimit = -1;
            }
        }

        // ================================================================ 搭架子

        void Build()
        {
            built = true;
            unitQuad = MakeQuad();
            if (!walnut) walnut = FallbackMat(new Color(0.32f, 0.2f, 0.12f));
            if (!iron) iron = FallbackMat(new Color(0.22f, 0.22f, 0.24f));
            face = new GameObject("Face").transform; face.SetParent(transform, false);
            face.localRotation = Quaternion.Euler(0f, 180f, 0f);
            shelfRoot = new GameObject("Shelf").transform; shelfRoot.SetParent(face, false);
            pieceRoot = new GameObject("Pieces").transform; pieceRoot.SetParent(face, false);
            // 12-16 展示雕塑的灯（照封面主角：一盏暖主光从玩家这侧左上方打过来 + 一盏冷轮廓光从右后方勾边）。
            // 只照第 2 个光照层（雕塑放在这一层，场景的 Sun 不照这层）→ 雕塑的明暗只由这两盏灯 + 自带的摄影棚反射决定，和封面主角一个味道
            // 12-17：主光 2.0 → 1.45。聚光灯按距离平方衰减，转台离主光只有约 0.65 m，白垩壁卫的象牙白在 2.0 下胸甲、盾心大片顶满
            SculptLight("SculptKey", new Vector3(-0.30f, 0.42f, -0.62f), new Color(1f, 0.88f, 0.70f), 1.45f, 78f);
            SculptLight("SculptRim", new Vector3(0.46f, 0.36f, 0.30f), new Color(0.55f, 0.82f, 1f), 1.0f, 90f);

            float W = ColW * 6f + 0.02f;
            // 台阶：最底一层是整块底座，往上每级退后 StepD、加高 StepH；一级一块板，叠在一起（拼缝看得见，像真的层板）
            Box(shelfRoot, walnut, new Vector3(0f, BaseH * 0.5f, Depth * 0.5f), new Vector3(W, BaseH, Depth), 0.004f, "Step0");
            for (int i = 1; i < Rows; i++)
            {
                float z0 = i * StepD, y0 = BaseH + (i - 1) * StepH;
                Box(shelfRoot, walnut, new Vector3(0f, y0 + StepH * 0.5f, (z0 + Depth) * 0.5f), new Vector3(W, StepH, Depth - z0), 0.004f, "Step" + i);
            }
            // 每级前沿一条铁包边，底座下沿一条
            for (int i = 0; i < Rows; i++)
            {
                float top = BaseH + i * StepH;
                Box(shelfRoot, iron, new Vector3(0f, top - 0.0035f, i * StepD - 0.0012f), new Vector3(W + 0.003f, 0.007f, 0.006f), 0.0018f, "Trim" + i);
            }
            Box(shelfRoot, iron, new Vector3(0f, 0.0035f, -0.0012f), new Vector3(W + 0.003f, 0.007f, 0.006f), 0.0018f, "TrimBase");
            // 两侧阶梯状侧板（每级一块，比台阶略高一点，形成护栏）
            for (int s = -1; s <= 1; s += 2)
                for (int i = 0; i < Rows; i++)
                {
                    float z0 = i * StepD, y0 = i == 0 ? 0f : BaseH + (i - 1) * StepH, y1 = BaseH + i * StepH + 0.012f;
                    Box(shelfRoot, walnut, new Vector3(s * (W * 0.5f + 0.008f), (y0 + y1) * 0.5f, (z0 + Depth) * 0.5f), new Vector3(0.016f, y1 - y0, Depth - z0), 0.003f, "Cheek" + i);
                }
            // 背板 + 顶上铁条
            Box(shelfRoot, walnut, new Vector3(0f, BoardH * 0.5f, Depth + 0.008f), new Vector3(W + 0.032f, BoardH, 0.016f), 0.004f, "Back");
            Box(shelfRoot, iron, new Vector3(0f, BoardH + 0.003f, Depth + 0.006f), new Vector3(W + 0.044f, 0.008f, 0.024f), 0.0025f, "BackRail");
            for (int s = -1; s <= 1; s += 2)
                Box(shelfRoot, iron, new Vector3(s * (W * 0.5f + 0.02f), BoardH * 0.5f, Depth - 0.002f), new Vector3(0.008f, BoardH - 0.01f, 0.006f), 0.002f, "BackPost");

            // 底座（车削件）：胡桃木圆座 + 铁箍
            plinthMesh = Lathe(new[] { new Vector2(0f, 0f), new Vector2(0.027f, 0f), new Vector2(0.028f, 0.0015f), new Vector2(0.0265f, 0.0045f), new Vector2(0.025f, PlinthH), new Vector2(0f, PlinthH) }, 32);
            rimMesh = Lathe(new[] { new Vector2(0.0278f, 0.0008f), new Vector2(0.0288f, 0.0015f), new Vector2(0.0288f, 0.0026f), new Vector2(0.0278f, 0.0033f) }, 32);
            for (int c = 0; c < 6; c++)
                for (int s = 0; s < Rows; s++)
                {
                    var at = SlotPos(c, s);
                    var pl = MeshObj(shelfRoot, plinthMesh, walnut, "Plinth"); pl.localPosition = at - Vector3.up * PlinthH; pl.localScale = new Vector3(PlinthK, 1f, PlinthK);
                    var rim = MeshObj(shelfRoot, rimMesh, iron, "PlinthRim"); rim.localPosition = at - Vector3.up * PlinthH; rim.localScale = new Vector3(PlinthK, 1f, PlinthK);
                }

            // 转台（细看 / 生成 / 导入时从下面升起）
            ttMesh = Lathe(new[] { new Vector2(0f, -0.03f), new Vector2(0.012f, -0.03f), new Vector2(0.016f, -0.026f), new Vector2(0.011f, -0.02f), new Vector2(0.009f, -0.008f), new Vector2(0.03f, -0.006f), new Vector2(0.056f, -0.004f), new Vector2(0.058f, -0.001f), new Vector2(0.055f, 0f), new Vector2(0f, 0f) }, 40);
            ttRimMesh = Lathe(new[] { new Vector2(0.0565f, -0.0042f), new Vector2(0.0595f, -0.0032f), new Vector2(0.0595f, -0.0012f), new Vector2(0.0565f, -0.0004f) }, 40);
            turntable = new GameObject("Turntable").transform; turntable.SetParent(face, false);
            turntable.localPosition = new Vector3(0f, TTy, TTz);
            MeshObj(turntable, ttMesh, walnut, "Disc");
            MeshObj(turntable, ttRimMesh, iron, "Rim");
            turntable.localScale = Vector3.zero;

            // 展牌：转台正前方一块往后仰的胡桃木小牌（顶上铁条，背后铁托架连到转台底座），名签 / 来源章 / 下单都贴在上面
            plaque = new GameObject("Plaque").transform; plaque.SetParent(face, false);
            plaque.localPosition = PlaquePos; plaque.localRotation = Quaternion.Euler(18f, 0f, 0f);
            Box(plaque, walnut, new Vector3(0f, 0f, 0.004f), new Vector3(0.3f, 0.055f, 0.008f), 0.0022f, "Board");
            Box(plaque, iron, new Vector3(0f, 0.0285f, 0.004f), new Vector3(0.304f, 0.0045f, 0.011f), 0.0014f, "Rail");
            Box(plaque, iron, new Vector3(0f, -0.0285f, 0.004f), new Vector3(0.304f, 0.0035f, 0.01f), 0.0011f, "RailLow");
            Box(plaque, iron, new Vector3(0f, -0.008f, 0.038f), new Vector3(0.01f, 0.005f, 0.062f), 0.0014f, "Bracket");
            plaque.localScale = Vector3.zero;

            // 扫码框：四个铁角 + 一道扫描线
            scanFrame = new GameObject("ScanFrame").transform; scanFrame.SetParent(face, false);
            scanFrame.localPosition = FloatPos;   // 抬到中间两列空着的上层台阶前，不挡第一排
            float fs = 0.042f, arm = 0.026f, th = 0.004f;
            var goldMat = CampaignArt.Mat(Texture2D.whiteTexture, CampaignArt.QTop);
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                {
                    FlatQuad(scanFrame, goldMat, Gold, new Vector3(sx * (fs - arm * 0.5f), sy * fs, -0.002f), new Vector2(arm, th));
                    FlatQuad(scanFrame, goldMat, Gold, new Vector3(sx * fs, sy * (fs - arm * 0.5f), -0.002f), new Vector2(th, arm));
                }
            // 框里是一张礼盒上的二维码卡（演示用的假码：三个定位角 + 随机码点）
            FlatQuad(scanFrame, CampaignArt.Mat(QrTexture(), CampaignArt.QInk), Color.white, new Vector3(0f, 0f, 0.001f), new Vector2(fs * 1.6f, fs * 1.6f));
            scanLine = new GameObject("ScanLine").transform; scanLine.SetParent(scanFrame, false);
            scanLine.gameObject.AddComponent<MeshFilter>().sharedMesh = unitQuad;
            var slr = scanLine.gameObject.AddComponent<MeshRenderer>();
            slr.sharedMaterial = CampaignArt.Mat(Texture2D.whiteTexture, CampaignArt.QTop);
            slr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            CampaignArt.Tint(slr, new Color(Gold.r, Gold.g, Gold.b, 0.85f));
            scanLine.localScale = new Vector3(fs * 1.8f, 0.0025f, 1f);
            scanFrame.gameObject.SetActive(false);

            // 职业签：贴在底座正面，每列一张
            for (int c = 0; c < 6; c++)
                MakeChip(shelfRoot, "role_" + PieceCatalog.RoleKey(PieceCatalog.Roles[c]), 0.026f, new Vector3(ColX(c), BaseH * 0.5f, -0.0045f), Random.Range(-2.5f, 2.5f));

            // 背板顶上一排：返回 · 生成新棋子 · 棋子库（标题）· 导入订单 · 已收集数
            float topY = BoardH + 0.022f, zb = Depth - 0.02f;
            bBack = MakeBtn(face, "act_back", 0.032f, new Vector3(-0.33f, topY, zb), -2f, OnBack);
            bForge = MakeBtn(face, "act_forge", 0.034f, new Vector3(-0.19f, topY + 0.004f, zb), 1.5f, OnForge);
            hdr = MakeChip(face, "hdr", 0.064f, new Vector3(0.01f, topY + 0.014f, zb - 0.002f), -1f);
            bImport = MakeBtn(face, "act_import", 0.034f, new Vector3(0.2f, topY + 0.002f, zb), -1.5f, BeginImport);

            // 细看时转台两侧：放回 / 下单实体手办；下单后换成订单章 + 单号
            bPut = MakeBtn(plaque, "act_putback", 0.022f, new Vector3(0.033f, 0.004f, -0.003f), 2f, PutBack);   // 12-15：放在展牌上（名字和下单之间），别压在台阶 / 分类标签上
            bOrder = MakeBtn(plaque, "act_order", 0.024f, new Vector3(0.095f, 0.004f, -0.003f), -2f, PlaceOrder);
            bScan = MakeBtn(face, "act_scan", 0.032f, FloatPos + new Vector3(0.09f, 0f, 0f), -2f, () => StartCoroutine(ScanSeq()));
            inspectName = MakeChip(plaque, "name_kd_footman", 0.02f, NamePos, 1f);
            srcStamp = MakeChip(plaque, "st_starter", 0.022f, NamePos, -7f);
            orderStamp = MakeChip(plaque, "st_ordered", 0.024f, new Vector3(0.095f, 0.01f, -0.004f), 6f);
            orderSlip = MakeChip(plaque, "slip", 0.02f, SlipPos, -1.5f);
            forgeTip = MakeChip(plaque, "forge_tip", 0.02f, new Vector3(0f, 0f, -0.003f), 0.8f);
            scanTip = MakeChip(plaque, "scan_tip", 0.021f, new Vector3(0f, 0f, -0.003f), -0.8f);
            madeStamp = MakeChip(face, "st_made", 0.022f, new Vector3(-0.19f, topY - 0.028f, zb - 0.004f), -6f);   // 上传图片：演示结果已经入库时盖在按钮下面

            // 上传图片：转台上方浮着一张照片（玩家的草图），捏它 = 上传；照片上盖“已上传”章后飞进制作单
            bPhoto = MakeBtn(face, "photo_sketch", 0.082f, FloatPos + new Vector3(0f, 0.02f, -0.012f), -4f, () => StartCoroutine(SendPhotoSeq()));
            uploadStamp = MakeChip(bPhoto.chip.root, "st_uploaded", 0.026f, new Vector3(0.012f, -0.022f, -0.003f), -9f);
            // 制作单：挂在“上传图片”下面一行：抬头纸条 + 单号纸条（盖工序章）+ 做好后出现的“收货”
            // 制作单一行排开：表头 | 单号纸条 | 工序章（不压单号）| 收货。字高按 0.6 m 外 ≥ 1.1° 放大
            jobPaper = MakeChip(face, "slip", 0.027f, JobPos, -1.5f);
            jobHdr = MakeChip(face, "job_hdr", 0.024f, JobPos, 2f);
            jobTag = MakeChip(face, "slip", 0.032f, JobPos, 1f);   // 工序章垫的纸签：红印泥直接盖在深色胡桃木上看不清
            jobStamp = MakeChip(face, "st_queued", 0.028f, JobPos, 6f);
            bReceive = MakeBtn(face, "act_receive", 0.03f, JobPos, -2f, () => StartCoroutine(ReceiveSeq()));
            LayoutJob();
            LayoutPlaque();
            foreach (var c in new[] { inspectName, srcStamp, orderStamp, orderSlip, forgeTip, scanTip, madeStamp, uploadStamp, jobHdr, jobPaper, jobStamp, jobTag }) SetChip(c, 0f);

            // 12-17 翻页：两侧侧板外各伸出一块胡桃木小牌（铁包边），纸签贴在牌上（左 = 上一页，右 = 下一页），右牌下半写页码；
            // 一页放得下时木牌收进侧板里（缩成 0）
            for (int side = -1; side <= 1; side += 2)
            {
                var wing = new GameObject(side < 0 ? "PageWingL" : "PageWingR").transform; wing.SetParent(shelfRoot, false);
                wing.localPosition = new Vector3(side * (W * 0.5f + 0.016f), 0f, 0f);
                Box(wing, walnut, new Vector3(side * WingW * 0.5f, WingH * 0.5f, 0.008f), new Vector3(WingW, WingH, 0.012f), 0.003f, "Board");
                Box(wing, iron, new Vector3(side * WingW * 0.5f, WingH + 0.003f, 0.008f), new Vector3(WingW + 0.004f, 0.006f, 0.016f), 0.0018f, "Rail");
                Box(wing, iron, new Vector3(side * 0.004f, WingH * 0.5f, 0.012f), new Vector3(0.008f, WingH - 0.012f, 0.02f), 0.002f, "Hinge");
                wing.localScale = Vector3.zero;
                if (side < 0) wingL = wing; else wingR = wing;
            }
            bPrev = MakeBtn(face, "pg_prev", 0.028f, PagePos(-1), 2f, () => Flip(-1));
            bNext = MakeBtn(face, "pg_next", 0.028f, PagePos(1), -2f, () => Flip(1));

            BuildSlots();
            BuildDrawer();   // 第 3 步：卡片抽屉（筛选 / 排序）+ 展牌左边的收藏小木台
        }

        const float WingW = 0.088f, WingH = 0.1f;
        Transform wingL, wingR;
        /// <summary>翻页纸签贴在侧板外小木牌的上半（牌面在 z = 0.002）。</summary>
        static Vector3 PagePos(int side) => new Vector3(side * (ColW * 3f + 0.01f + 0.016f + WingW * 0.5f), WingH - 0.03f, -0.003f);

        /// <summary>制作单挂的位置（“上传图片”纸签下面，背板前）。</summary>
        static readonly Vector3 FloatPos = new Vector3(0f, TTy + 0.17f, TTz - 0.03f);   // 照片 / 手办卡悬浮的位置
        static Vector3 JobPos => new Vector3(-0.08f, BoardH - 0.022f, Depth - 0.03f);

        /// <summary>工序章左边缘贴着单号纸条右边（章宽随文字变，每次换章重排）。</summary>
        void LayoutJob()
        {
            if (jobPaper == null || bReceive == null) return;
            jobHdr.root.localPosition = JobPos + new Vector3(-(jobPaper.w * 0.5f + 0.008f + jobHdr.w * 0.5f), 0f, 0f);
            jobTag.root.localPosition = TagPos + new Vector3(0f, 0f, -0.0015f);
            PlaceJobStamp();
            bReceive.rest = TagPos + new Vector3(jobTag.w * 0.5f + 0.012f + bReceive.chip.w * 0.5f, -0.001f, 0f);
            bReceive.chip.root.localPosition = bReceive.rest;
        }

        Vector3 slipPos = SlipPos;
        bool plaqueTwoRow;
        const float PlaqueH = 0.055f;

        /// <summary>下单后的进度章（已下单 / 打印中 / 已发货）：一行版式盖在单号纸条上方（12-15 的位置）；两行版式挨在纸条右边，不压名字。</summary>
        Vector3 OrderStampPos() => plaqueTwoRow
            ? new Vector3(slipPos.x + orderSlip.w * 0.5f + 0.004f + orderStamp.w * 0.5f, slipPos.y + 0.002f, -0.004f)
            : new Vector3(0.095f, 0.01f, -0.004f);

        /// <summary>
        /// 12-17 展牌排版：中文一行排得下（章 · 名字 · 放回 · 下单，12-15 定的位置不动）；
        /// 英文大写字同字高宽 2～3 倍，一行 0.3 m 放不下（会压住“放回”、章跑出牌外）→ 牌子往下加高成两行：
        /// 上行章 + 名字，下行放回 + 下单（下单后单号纸条就贴在下单的位置）。顶边不动，免得挡住转台上的雕塑。
        /// </summary>
        void LayoutPlaque()
        {
            if (!plaque || bPut == null || bOrder == null || inspectName == null || srcStamp == null) return;
            const float Span = 0.284f;   // 牌面 0.3，两边各留 8 mm
            float nw = inspectName.w, sw = srcStamp.w, pw = bPut.chip.w, ow = Mathf.Max(bOrder.chip.w, orderSlip.w);
            // 一行的老位置：名字中心 NamePos，章贴在名字左边；放回 0.033、下单 0.095
            float nameL = NamePos.x - nw * 0.5f, stampL = nameL - 0.006f - sw, putL = 0.033f - pw * 0.5f, orderR = 0.095f + ow * 0.5f;
            bool oneRow = stampL >= -Span * 0.5f && NamePos.x + nw * 0.5f <= putL - 0.004f && 0.033f + pw * 0.5f <= 0.095f - bOrder.chip.w * 0.5f + 0.004f && orderR <= Span * 0.5f + 0.004f;
            float h;
            Vector3 put, order;
            if (oneRow)
            {
                h = PlaqueH;
                inspectName.root.localPosition = NamePos;
                srcStamp.root.localPosition = NamePos + new Vector3(-(nw * 0.5f + sw * 0.5f + 0.006f), 0.002f, -0.001f);
                put = new Vector3(0.033f, 0.004f, -0.003f); order = new Vector3(0.095f, 0.004f, -0.003f);
                slipPos = SlipPos;
            }
            else
            {
                h = 0.088f;
                const float y1 = 0.006f, y2 = -0.027f;
                float g1 = sw + 0.006f + nw, x1 = -g1 * 0.5f;
                srcStamp.root.localPosition = new Vector3(x1 + sw * 0.5f, y1 + 0.002f, -0.004f);
                inspectName.root.localPosition = new Vector3(x1 + sw + 0.006f + nw * 0.5f, y1, -0.003f);
                float g2 = pw + 0.014f + ow, x2 = -g2 * 0.5f;
                put = new Vector3(x2 + pw * 0.5f, y2, -0.003f);
                order = new Vector3(x2 + pw + 0.014f + ow * 0.5f, y2, -0.003f);
                slipPos = new Vector3(order.x - ow * 0.5f + orderSlip.w * 0.5f, y2, -0.003f);   // 单号纸条靠左，右边留给进度章
            }
            plaqueTwoRow = !oneRow;
            bPut.rest = put; bPut.chip.root.localPosition = put;
            bOrder.rest = order; bOrder.chip.root.localPosition = order;
            if (orderSlip.alpha > 0.01f) orderSlip.root.localPosition = slipPos;
            if (orderStamp.alpha > 0.01f && orderStamp.key != "st_redeemed" && orderStamp.key != "st_dup") orderStamp.root.localPosition = OrderStampPos();
            if (orderNum) orderNum.localPosition = slipPos + new Vector3(0f, 0f, -0.002f);
            // 牌子：顶边不动，往下长
            float drop = (h - PlaqueH) * 0.5f;
            var board = plaque.Find("Board"); var rail = plaque.Find("Rail"); var low = plaque.Find("RailLow");
            if (board) { board.localScale = new Vector3(1f, h / PlaqueH, 1f); board.localPosition = new Vector3(0f, -drop, 0.004f); }   // Build 里的中心是 (0, 0, 0.004)
            if (rail) rail.localPosition = new Vector3(0f, PlaqueH * 0.5f + 0.001f, 0.004f);
            if (low) low.localPosition = new Vector3(0f, -PlaqueH * 0.5f - 0.001f - 2f * drop, 0.004f);
        }

        Vector3 TagPos => JobPos + new Vector3(jobPaper.w * 0.5f + 0.008f + jobTag.w * 0.5f, 0.001f, 0f);
        void PlaceJobStamp() => jobStamp.root.localPosition = TagPos + new Vector3(0.002f, 0.001f, -0.003f);

        static float ColX(int c) => (c - 2.5f) * ColW;
        static Vector3 SlotPos(int c, int s) => new Vector3(ColX(c), BaseH + s * StepH + PlinthH, s * StepD + StepD * 0.5f);

        /// <summary>18 个固定格位（第 c 列第 s 级 = pieces[c * Rows + s]），一开始都是空的。</summary>
        void BuildSlots()
        {
            for (int c = 0; c < 6; c++)
                for (int s = 0; s < Rows; s++)
                {
                    var p = new Piece { col = c, step = s, home = SlotPos(c, s) };
                    p.holder = new GameObject($"Slot_{c}_{s}").transform; p.holder.SetParent(pieceRoot, false);
                    p.homeYaw = 180f + 14f * Mathf.Sign(ColX(c));   // 略转向架子中间的玩家
                    p.holder.localPosition = p.home;
                    p.holder.localRotation = Quaternion.Euler(0f, p.homeYaw, 0f);
                    p.holder.localScale = Vector3.zero;
                    p.holder.gameObject.SetActive(false);
                    p.name = MakeChip(pieceRoot, "name_", 0.024f, Vector3.zero, Random.Range(-2f, 2f));
                    p.newStamp = MakeChip(pieceRoot, "st_new", 0.02f, p.home + new Vector3(0.026f, 0.012f, -0.028f), Random.Range(-12f, 12f));
                    SetChip(p.name, 0f); SetChip(p.newStamp, 0f);
                    p.seal = MakeSeal(pieceRoot, 0.02f, true);
                    p.seal.localPosition = new Vector3(p.home.x + 0.039f, BaseH + s * StepH + 0.0004f, s * StepD + 0.009f);
                    p.seal.localScale = Vector3.zero;
                    pieces.Add(p);
                }
        }

        // ================================================================ 账本 → 格位（翻页 / 按需加载）

        /// <summary>从存档按职业分好已拥有的棋子（入手顺序），算一共几页。</summary>
        void Collect() => CollectFiltered();   // 12-17 第 3 步：按筛选 / 排序（PieceLibrary.Filter.cs）

        /// <summary>把当前页的棋子放进 18 个格位：每列（一个职业）放这一页的第 0~2 个；格位里棋子没变的不动，变了的换模型。</summary>
        void Layout()
        {
            float now = Time.time;
            foreach (var p in pieces)
            {
                var list = byRole[p.col];
                int i = page * Rows + p.step;
                string id = i < list.Count ? list[i] : null;
                if (Bind(p, id)) p.popAt = now + 0.05f + p.col * 0.05f + p.step * 0.04f;
            }
            if (mode == Mode.Shelf) bPrev.visible = bNext.visible = pageCount > 1;
        }

        /// <summary>格位换棋子：还掉旧模型、要新模型（异步）。返回 true = 换了。</summary>
        bool Bind(Piece p, string id)
        {
            string cur = p.Filled ? p.def.id : null;
            if (cur == id) return false;
            Unbind(p);
            if (id == null) return true;
            p.def = PieceCatalog.Get(id); p.asset = p.def.asset;
            p.holder.gameObject.SetActive(true);
            p.holder.localPosition = p.home; p.holder.localRotation = Quaternion.Euler(0f, p.homeYaw, 0f);
            p.holder.localScale = Vector3.zero; p.pop = 0f; p.hover = 0f;
            p.name.key = "name_" + p.def.label; ApplyChip(p.name); SetChip(p.name, 0f);
            int tk = ++p.token;
            p.loading = true;
            PieceAssets.Source.Request(p.asset, PieceLod.Shelf, pf => OnShelfLoaded(p, tk, pf));
            return true;
        }

        void OnShelfLoaded(Piece p, int tk, GameObject pf)
        {
            if (!this || p.token != tk) return;   // 加载期间这格已经换了别的棋子 / 架子关了：作废（引用计数已在 Unbind 里还过）
            p.loading = false;
            if (!pf || !Sculpt(pf, p.def.id)) return;
            long sw = System.Diagnostics.Stopwatch.GetTimestamp();
            p.go = Instantiate(pf, p.holder, false);
            p.go.name = p.def.id;
            Prep(p.go);
            FitScale(p);
            p.name.root.localPosition = p.home + new Vector3(0f, p.height + 0.022f, -0.02f);
            p.popAt = Mathf.Max(p.popAt, Time.time);   // 模型晚到的话，到了再冒出来
            DebugLoadMs = Mathf.Max(DebugLoadMs, Ms(sw));
            if (p.heroWanted && p.heroPf && !p.hero) AttachHero(p);   // 细看档比货架档先到：这会儿补上
        }

        void Unbind(Piece p)
        {
            p.token++;
            DropHero(p);
            if (p.Filled) PieceAssets.Source.Release(p.asset, PieceLod.Shelf);
            if (p.go) Destroy(p.go);
            p.go = null; p.def = default; p.asset = null; p.loading = false; p.height = 0f;
            SetChip(p.name, 0f); SetChip(p.newStamp, 0f);
            if (p.holder) { p.holder.localScale = Vector3.zero; p.holder.gameObject.SetActive(false); }
        }

        /// <summary>12-17 用户：只用第二版的展示雕塑（一整件、固定姿势、不会动）；带骨骼 / 动画的一律不上架。</summary>
        static bool Sculpt(GameObject pf, string id)
        {
            if (!pf.GetComponentInChildren<Animator>(true) && !pf.GetComponentInChildren<SkinnedMeshRenderer>(true)) return true;
            Debug.LogError("[Pieces] " + id + " 不是展示雕塑（带骨骼 / 动画），不上架");
            return false;
        }

        void Prep(GameObject go)
        {
            go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity;
            foreach (var lod in go.GetComponentsInChildren<LODGroup>(true)) lod.ForceLOD(0);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name == "ContactShadow") { r.enabled = false; continue; }
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.renderingLayerMask = SculptLayer;   // 雕塑：只吃棋子库那两盏灯
            }
        }

        /// <summary>拿上转台：异步要细看档，到了就原位顶替货架档（两档同一套比例和朝向，看不出换过）。</summary>
        void WantHero(Piece p)
        {
            if (p == null || !p.Filled || p.heroWanted) return;
            p.heroWanted = true;
            int tk = ++p.heroToken;
            PieceAssets.Source.Request(p.asset, PieceLod.Hero, pf =>
            {
                if (!this || p.heroToken != tk || !p.heroWanted) return;
                if (!pf || !Sculpt(pf, p.def.id)) return;
                p.heroPf = pf;
                if (p.go) AttachHero(p);   // 货架档还没到的话，等它到了（OnShelfLoaded）再顶替：比例要照货架档量出来的
            });
        }

        void AttachHero(Piece p)
        {
            p.hero = Instantiate(p.heroPf, p.holder, false);
            p.hero.name = p.def.id + "_hero";
            Prep(p.hero);
            p.hero.transform.localScale = p.go.transform.localScale;
            p.go.SetActive(false);
        }

        /// <summary>放回架子：卸掉细看档、换回货架档。</summary>
        void DropHero(Piece p)
        {
            if (p == null || !p.heroWanted) return;
            p.heroWanted = false; p.heroToken++;
            PieceAssets.Source.Release(p.asset, PieceLod.Hero);
            if (p.hero) Destroy(p.hero);
            p.hero = null; p.heroPf = null;
            if (p.go) p.go.SetActive(true);
        }

        /// <summary>id 在第几页、哪个格位（重新从存档分一遍）；不在架子上返回 -1。</summary>
        int PageOf(string id, out int slot)
        {
            slot = -1;
            Collect();
            var d = PieceCatalog.Get(id);
            if (!d.Valid) return -1;
            int c = System.Array.IndexOf(PieceCatalog.Roles, d.role);
            int i = c < 0 ? -1 : byRole[c].IndexOf(id);
            if (i < 0) return -1;
            slot = c * Rows + i % Rows;
            return i / Rows;
        }

        void Flip(int dir)
        {
            if (busy || mode != Mode.Shelf || pageCount <= 1) return;
            StartCoroutine(PageSeq(dir));
        }

        IEnumerator PageSeq(int dir)
        {
            busy = true;
            yield return TurnTo((page + dir + pageCount) % pageCount, dir);
            yield return new WaitForSeconds(0.3f);
            busy = false;
        }

        /// <summary>翻页：这一页的棋子按翻的方向依次缩回底座 → 换成目标页 → 同方向依次冒出来。</summary>
        IEnumerator TurnTo(int target, int dir)
        {
            paging = true;
            if (sound) sound.Cue("page");
            float t0 = Time.time;
            const float Shrink = 0.18f;
            float Delay(Piece p) => (dir > 0 ? p.col : 5 - p.col) * 0.035f + p.step * 0.02f;
            float end = 0f;
            foreach (var p in pieces) { p.pop = p.holder.localScale.x; end = Mathf.Max(end, Delay(p) + Shrink); SetChip(p.name, 0f); SetChip(p.newStamp, 0f); }
            while (Time.time - t0 < end)
            {
                foreach (var p in pieces)
                {
                    float u = Mathf.Clamp01((Time.time - t0 - Delay(p)) / Shrink);
                    p.holder.localScale = Vector3.one * (p.pop * (1f - u * u));
                }
                yield return null;
            }
            page = Mathf.Clamp(target, 0, pageCount - 1);
            long sw = System.Diagnostics.Stopwatch.GetTimestamp();
            foreach (var p in pieces) Unbind(p);   // 整页换掉（同一格位碰巧是同一个棋子的情况很少，不值得特判）
            Layout();
            DebugSwapMs = Mathf.Max(DebugSwapMs, Ms(sw));
            float now = Time.time;
            foreach (var p in pieces) p.popAt = now + 0.05f + Delay(p);
            paging = false;
        }

        /// <summary>雕塑所在的光照层（和封面主角同一层：CoverHeroBuilder.HeroLayer = 2）。</summary>
        const uint SculptLayer = 2u;

        void SculptLight(string n, Vector3 at, Color c, float intensity, float angle)
        {
            var l = new GameObject(n).AddComponent<Light>();
            l.transform.SetParent(face, false);
            l.transform.localPosition = at;
            l.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, 0.08f, 0.06f) - at);
            l.type = LightType.Spot; l.color = c; l.intensity = intensity; l.range = 1.6f;
            l.spotAngle = angle; l.innerSpotAngle = angle * 0.45f; l.shadows = LightShadows.None;
            l.renderingLayerMask = (int)SculptLayer;
            UnityEngine.Rendering.Universal.LightExtensions.GetUniversalAdditionalLightData(l).renderingLayers = SculptLayer;
        }

        /// <summary>展示雕塑（一整件连岩座）：按整尊像的高缩到 SculptH，再检查整件不超出自己那格（超了就再缩，绝不穿到隔壁或后一级台阶）。</summary>
        void FitScale(Piece p)
        {
            // 格位这时可能正缩成 0（还没冒出来）：量之前临时放回 1 倍、架子上的朝向，量完还原
            var s0 = p.holder.localScale; var r0 = p.holder.localRotation;
            p.holder.localScale = Vector3.one; p.holder.localRotation = Quaternion.Euler(0f, p.homeYaw, 0f);
            var sb = FaceBounds(p.go);
            p.go.transform.localScale *= SculptH / Mathf.Max(1e-4f, sb.size.y);
            var b2 = FaceBounds(p.go);
            float f2 = Mathf.Min(1f, (ColW * 0.9f) / Mathf.Max(1e-4f, b2.size.x), (StepD * 0.96f) / Mathf.Max(1e-4f, b2.size.z));
            if (f2 < 1f) { p.go.transform.localScale *= f2; b2 = FaceBounds(p.go); }
            p.height = b2.size.y;
            p.holder.localScale = s0; p.holder.localRotation = r0;
        }

        Bounds FaceBounds(GameObject go)
        {
            bool any = false; var bb = new Bounds();
            foreach (var r in go.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled) continue;
                var wb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var c = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var l = face.InverseTransformPoint(c);
                    if (!any) { bb = new Bounds(l, Vector3.zero); any = true; } else bb.Encapsulate(l);
                }
            }
            return bb;
        }

        // ================================================================ 每帧

        void Update()
        {
            if (!IsOpen || !built || !face.gameObject.activeSelf) return;
            float dt = Time.deltaTime;
            frameNo++;
            // 12-17 第 2 步：展示区摆在真桌面上（世界固定）→ 开着的时候架子也不再跟头走，两样东西的相对位置不变
            bool hold = hoverBtn >= 0 || hoverPiece >= 0 || mode != Mode.Shelf || busy || (desk && desk.Shown);
            if (desk && desk.Shown && desk.Virtual && !busy && mode == Mode.Shelf && carry == null && !Pending && desk.ShowK >= 1f
                && RoomDesk.I && RoomDesk.I.Version != deskVersion && RoomDesk.I.Count > 0)
                StartCoroutine(MoveDeskSeq());
            follow.distance = distance; follow.below = below;
            follow.Tick(transform, Eye, hold, dt);

            float intro = openT >= 0f ? Time.time - openT : 0f;
            if (!closing)
            {
                // 每个格位各自计时冒出来（打开时一列一列、翻页时按翻的方向、模型晚到的到了再冒）
                if (!paging)
                    foreach (var p in pieces)
                    {
                        if (p == inspected || p.flying || !p.go) continue;
                        p.pop = Mathf.Clamp01((Time.time - p.popAt) / 0.35f);
                        p.holder.localScale = Vector3.one * (p.pop < 1f ? Back(p.pop) : 1f);
                    }
                face.localPosition = new Vector3(0f, -0.06f * (1f - Smooth(Mathf.Clamp01(intro / 0.5f))), 0f);
            }

            TickFigures(dt);
            if (!closing) HandleInput(dt, intro > 1.1f);
            TickButtons(dt);
            TickTurntable(dt);
            TickCount();
            TickPage();
            TickFilter(dt);
            TickOrderStage();
            TickJob();
            if (!busy && mode == Mode.Shelf) PieceAssets.TrimIfIdle();   // 闲着的时候才真正卸掉不用的模型（卸一次要扫一遍内存，会顿一下）
        }

        void TickFigures(float dt)
        {
            foreach (var p in pieces)
            {
                if (p == inspected || paging) continue;
                float target = hoverPiece >= 0 && pieces[hoverPiece] == p && mode == Mode.Shelf ? 1f : 0f;
                p.hover = Mathf.MoveTowards(p.hover, target, dt * 6f);
                if (!p.flying && p.go) p.holder.localPosition = p.home + Vector3.up * (0.006f * Smooth(p.hover));
                SetChip(p.name, p.go && p.pop > 0.9f ? Smooth(p.hover) : 0f);
            }
        }

        void TickTurntable(float dt)
        {
            float want = mode == Mode.Shelf ? 0f : 1f;
            ttShow = Mathf.MoveTowards(ttShow, want, dt * 3.2f);
            float s = Smooth(ttShow);
            turntable.localScale = Vector3.one * s;
            turntable.localPosition = new Vector3(0f, TTy - 0.05f * (1f - s), TTz);
            plaque.localScale = Vector3.one * s;
            plaque.localPosition = PlaquePos - new Vector3(0f, 0.05f * (1f - s), 0f);
            if (!dragging && spinHold <= 0f) ttSpin += dt * (mode == Mode.Inspect ? 8f : 14f);   // 12-16：细看时慢慢转，看得清雕塑每一面
            spinHold -= dt;
            turntable.localRotation = Quaternion.Euler(0f, ttSpin, 0f);
            if (inspected != null && !inspected.flying) inspected.holder.localRotation = Quaternion.Euler(0f, 180f + ttSpin, 0f);
        }

        void TickCount()
        {
            string s = PieceStore.OwnedCount + "/" + PieceCatalog.Count;   // 已拥有 / 目录里的全部（不再按场景里摆了几个算）
            if (PieceStore.FilterActive) s = matched + "/" + PieceStore.OwnedCount;   // 筛选时：筛出几个 / 已拥有
            if (s == countShown && countNum) return;
            countShown = s;
            if (countNum) Destroy(countNum.gameObject);
            // 12-17：几千个棋子时是“1013/1013”这么长 → 右对齐贴着背板右边（不越过铁立柱），长了缩字
            countNum = CampaignArt.Number(face, s, s.Length > 5 ? 0.02f : 0.026f, Ivory, false, 1f, CampaignArt.QTop, "count");
            countNum.localPosition = new Vector3(ColW * 3f - 0.012f, BoardH - 0.03f, Depth - 0.004f);
        }

        /// <summary>页码（“2/5”）钉在“下一页”纸签下面，跟着纸签一起出现 / 收起。</summary>
        void TickPage()
        {
            string s = pageCount > 1 ? (page + 1) + "/" + pageCount : "";
            if (s != pageShown || (s.Length > 0 && !pageNum))
            {
                pageShown = s;
                if (pageNum) Destroy(pageNum.gameObject);
                pageNum = s.Length > 0 ? CampaignArt.Number(face, s, 0.016f, Ivory, false, 0.5f, CampaignArt.QTop, "page") : null;
            }
            float k = Smooth(Mathf.Clamp01(Mathf.Max(bNext.show, bPrev.show) * 1.3f));   // 木牌比纸签先伸出来、后收回去
            if (wingL) { wingL.localScale = new Vector3(k, 1f, 1f) * (k > 0.001f ? 1f : 0f); wingR.localScale = wingL.localScale; }
            if (!pageNum) return;
            pageNum.localPosition = new Vector3(bNext.rest.x, 0.026f, -0.003f);
            pageNum.localScale = Vector3.one * Mathf.Clamp01(bNext.show);
        }

        float stageCheck;
        void TickOrderStage()
        {
            if (mode != Mode.Inspect || inspected == null || Time.time < stageCheck) return;
            stageCheck = Time.time + 0.5f;
            var o = PieceStore.OrderOf(inspected.def.id);
            if (o == null) return;
            string k = PieceStore.Stage(o) switch { 2 => "st_shipped", 1 => "st_printing", _ => "st_ordered" };
            if (orderStamp.key != k) { orderStamp.key = k; ApplyChip(orderStamp); orderStamp.root.localPosition = OrderStampPos(); Slam(orderStamp); }
        }

        // ================================================================ 输入

        void HandleInput(float dt, bool live)
        {
            CurrentAimWorld = null; CurrentAimHand = -1; CurrentAimLocked = false;
            if (carry != null || settling)
            {
                // 手里拿着棋子 / 正在落下：别的都不接（按钮、翻页、细看），只跟手
                hoverBtn = -1; hoverPiece = -1; deskHover = null;
                if (carry != null) TickCarry(dt);
                return;
            }
            bool pinch = false, tap = false; float mouseDx = 0f;
            rays.Clear();
            if (mr && mr.Active)
            {
                mr.Pointers(rays);
                pinch = mr.Left.pinch || mr.Right.pinch;
                tap = mr.PinchDown;
            }
            else if (Mouse.current != null && FlyCam.View(Camera.main) is { } cam)
            {
                rays.Add(cam.ScreenPointToRay(Mouse.current.position.ReadValue()));
                pinch = Mouse.current.leftButton.isPressed;
                tap = Mouse.current.leftButton.wasPressedThisFrame;
                mouseDx = Mouse.current.delta.ReadValue().x;
            }
            if (!live) { tap = false; }

            int hb = -1, hp = -1; PieceView hd = null; float best = float.MaxValue; Vector3 bestPt = default;
            foreach (var ray in rays)
            {
                for (int i = 0; i < buttons.Count; i++)
                {
                    var b = buttons[i];
                    if (!b.visible || !b.on || b.show < 0.9f) continue;
                    if (RayRect(b.chip.root, b.chip.Hit(0.01f), ray, out float d, out var pt) && d < best) { best = d; hb = i; hp = -1; bestPt = pt; }
                }
                if (mode == Mode.Shelf && !busy)
                    for (int i = 0; i < pieces.Count; i++)
                    {
                        var p = pieces[i];
                        if (!p.go || p.pop < 0.9f || p == inspected || paging) continue;
                        var c = p.home + new Vector3(0f, 0.045f, 0f);
                        if (RayBox(c, new Vector3(ColW * 0.92f, 0.09f, StepD * 0.94f), ray, out float d, out var pt) && d < best) { best = d; hp = i; hb = -1; bestPt = pt; }
                    }
                if (mode == Mode.Shelf && !busy && desk && desk.Shown)
                {
                    var dv = desk.Hit(ray, out float dd);   // 展示台 / 备战托盘上的棋子
                    if (dv != null && dd < best) { best = dd; hd = dv; hp = -1; hb = -1; bestPt = ray.GetPoint(dd); }
                }
                if (hb >= 0 || hp >= 0 || hd != null) break;
            }
            if (live)
                for (int i = 0; i < buttons.Count; i++)
                {
                    var b = buttons[i];
                    if (!b.visible || !b.on || b.show < 0.9f) continue;
                    if (Poke.Near(b.chip.root, b.chip.Hit(0.006f), mr)) { hb = i; hp = -1; }
                    if (Poke.Touch(b.chip.root, b.chip.Hit(0.006f), mr) && b.hover < 2f) { b.hover = 2f; Press(b); }
                    else if (b.hover >= 2f && !Poke.Touch(b.chip.root, b.chip.Hit(0.012f), mr)) b.hover = 1f;
                }

            if (hb >= 0 || hp >= 0 || hd != null)
            {
                CurrentAimWorld = bestPt; CurrentAimHand = mr ? mr.LastPointerHand : -1; CurrentAimLocked = true;
            }
            else if (rays.Count > 0 && RayRect(face, new Rect(-0.42f, 0f, 0.84f, 0.32f), new Ray(rays[0].origin, rays[0].direction), out _, out var fp))
            {
                CurrentAimWorld = fp; CurrentAimHand = mr ? mr.LastPointerHand : -1; CurrentAimLocked = false;
            }

            if (hb < 0 && hp < 0 && debugHover >= 0 && mode == Mode.Shelf) hp = debugHover;
            int key = hb >= 0 ? 1000 + hb : hd != null ? 2000 + (hd.id?.GetHashCode() & 0xffff ?? 0) : hp;
            if (key != lastHoverKey && key >= 0 && sound) sound.Cue("hover");
            lastHoverKey = key;
            hoverBtn = hb; hoverPiece = hp;
            // 看着展示台 / 托盘上的棋子：脚下一圈很淡的金（和拿着时的落点圈同一套，但更淡）
            deskHover = hd;
            if (desk && desk.Shown)
            {
                if (hd != null) desk.ShowRing(hd.holder.position, desk.Root.rotation, PieceDeskRadius(hd) * hd.holder.localScale.x, 0.4f);
                else desk.HideRing();
            }

            // 细看时：捏住（不在按钮上）左右拖 = 转棋子
            if (mode == Mode.Inspect && inspected != null)
            {
                if (tap && hb < 0) { dragging = true; lastDragX = HandX(); }
                if (dragging)
                {
                    if (!pinch) { dragging = false; spinHold = 1.6f; }
                    else
                    {
                        float x = HandX();
                        ttSpin += mr && mr.Active ? -(x - lastDragX) * 700f : -mouseDx * 0.45f;
                        lastDragX = x;
                    }
                }
            }

            if (tap && live && !Pending)
            {
                if (hb >= 0) Press(buttons[hb]);
                // 12-17 第 2 步：捏下去先不急着上转台——松得快 = 点（细看），捏住不放 / 捏着挪开 = 拿起来
                else if ((hp >= 0 || hd != null) && mode == Mode.Shelf && !busy) BeginPress(hp, hp >= 0 ? null : hd);
            }
            if (live) TickPress(); else ClearPress();

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame && live && bBack.on) OnBack();
        }

        float HandX()
        {
            if (!(mr && mr.Active)) return 0f;
            var h = mr.Right.pinch ? mr.Right : mr.Left;
            return Vector3.Dot(h.pinchPoint, face.right);
        }

        void Press(Btn b)
        {
            if (!b.on || b.show < 0.9f || busy && b != bScan) return;
            if (sound) sound.Cue("press");
            if (mr && mr.ControllerMode) mr.Haptic(mr.LastPointerHand >= 0 ? mr.LastPointerHand : 1, 0.18f, 0.03f);
            b.chip.root.localPosition = b.rest + new Vector3(0f, 0f, 0.006f);
            b.act?.Invoke();
        }

        void TapPiece(Piece p)
        {
            if (busy || !p.go) return;
            SetChip(p.newStamp, 0f);   // 看过了，“新入库”章撕掉
            if (sound) sound.Cue("select");
            StartCoroutine(InspectSeq(p));
        }

        void OnBack()
        {
            if (busy) return;
            switch (mode)
            {
                case Mode.Shelf: Close(); break;
                case Mode.Inspect: PutBack(); break;
                case Mode.Import: mode = Mode.Shelf; ShowButtons(Mode.Shelf); HideImportUI(); break;
                case Mode.Forge: mode = Mode.Shelf; ShowButtons(Mode.Shelf); SetChip(forgeTip, 0f); break;
            }
        }

        // ================================================================ 细看 / 下单

        IEnumerator InspectSeq(Piece p)
        {
            busy = true; mode = Mode.Inspect; inspected = p; ttSpin = 0f; spinHold = 0f;
            ShowButtons(Mode.Inspect);
            p.hover = 0f; SetChip(p.name, 0f);
            WantHero(p);   // 飞上转台的这半秒里加载细看档，到了就顶替
            yield return Fly(p, true, 0.5f);
            var src = PieceStore.Source(p.def.id);
            yield return ShowLabel(p, src == PieceSource.Forged ? "st_forged" : src == PieceSource.Order ? "st_order" : "st_starter");
            RefreshOrderUI(false);
            RefreshFav();
            busy = false;
        }

        void PutBack()
        {
            if (busy || inspected == null) return;
            StartCoroutine(PutBackSeq());
        }

        IEnumerator PutBackSeq()
        {
            busy = true;
            var p = inspected;
            SetChip(inspectName, 0f); SetChip(srcStamp, 0f); SetChip(orderStamp, 0f); SetChip(orderSlip, 0f);
            ClearOrderNum();
            ShowButtons(Mode.Shelf);
            yield return Fly(p, false, 0.45f);
            DropHero(p);   // 回到架子上换回货架档，细看档等闲下来再卸
            p.popAt = Time.time - 1f;
            inspected = null; mode = Mode.Shelf; busy = false;
            if (sound) sound.Cue("place");
        }

        void PlaceOrder()
        {
            if (inspected == null) return;
            PieceStore.PlaceOrder(inspected.def.id);
            if (sound) sound.Cue("stamp");
            RefreshOrderUI(true);
        }

        void RefreshOrderUI(bool slam)
        {
            var o = inspected != null ? PieceStore.OrderOf(inspected.def.id) : null;
            bOrder.visible = o == null;
            if (o == null) { SetChip(orderStamp, 0f); SetChip(orderSlip, 0f); ClearOrderNum(); return; }
            orderSlip.root.localPosition = slipPos; SetChip(orderSlip, 1f);
            orderStamp.key = PieceStore.Stage(o) switch { 2 => "st_shipped", 1 => "st_printing", _ => "st_ordered" };
            ApplyChip(orderStamp); orderStamp.root.localPosition = OrderStampPos(); SetChip(orderStamp, 1f);
            if (slam) Slam(orderStamp);
            string digits = o.no.Length > 6 ? o.no.Substring(2, 4) + "-" + o.no.Substring(6) : o.no;
            if (digits != orderShown || !orderNum)
            {
                ClearOrderNum();
                orderShown = digits;
                orderNum = CampaignArt.Number(plaque, digits, 0.011f, Ink, false, 0.5f, CampaignArt.QCard, "orderNo");
                orderNum.localPosition = slipPos + new Vector3(0f, 0f, -0.002f);
            }
        }

        void ClearOrderNum() { if (orderNum) Destroy(orderNum.gameObject); orderNum = null; orderShown = null; }

        /// <summary>转台正前下方的展签：名字纸条 + 左边盖一枚来源章（初始自带 / 生成 / 订单）。</summary>
        IEnumerator ShowLabel(Piece p, string stampKey)
        {
            inspectName.key = "name_" + p.def.label; ApplyChip(inspectName);
            srcStamp.key = stampKey; ApplyChip(srcStamp);
            LayoutPlaque();   // 名字宽窄每尊不一样：先排好再盖
            SetChip(inspectName, 1f); Slam(inspectName, 1.15f);
            yield return new WaitForSeconds(0.15f);
            SetChip(srcStamp, 1f); Slam(srcStamp);
            if (sound) sound.Cue("stamp");
        }

        /// <summary>棋子在架子格子和转台之间飞（抬起 → 弧线 → 落下），toTable = 去转台。</summary>
        IEnumerator Fly(Piece p, bool toTable, float dur)
        {
            p.flying = true;
            Vector3 a = p.holder.localPosition, b = toTable ? new Vector3(0f, TTy, TTz) : p.home;
            float sa = p.holder.localScale.x, sb = toTable ? InspectMul : 1f;
            var ra = p.holder.localRotation;
            var rb = toTable ? Quaternion.Euler(0f, 180f + ttSpin, 0f) : Quaternion.Euler(0f, p.homeYaw, 0f);
            for (float t = 0f; t < dur; t += Time.deltaTime)
            {
                float u = Smooth(t / dur);
                p.holder.localPosition = Vector3.Lerp(a, b, u) + Vector3.up * (Mathf.Sin(u * Mathf.PI) * 0.06f);
                p.holder.localScale = Vector3.one * Mathf.Lerp(sa, sb, u);
                p.holder.localRotation = Quaternion.Slerp(ra, rb, u);
                yield return null;
            }
            p.holder.localPosition = b; p.holder.localScale = Vector3.one * sb; p.holder.localRotation = rb;
            p.flying = false;
        }

        // ================================================================ 上传图片定制

        static readonly Color Emerald = new Color(0.36f, 0.95f, 0.62f, 1f);

        void OnForge()
        {
            if (busy || mode != Mode.Shelf) return;
            if (PieceStore.OpenJob != null)
            {
                // 已经有一张在做：同一时间只做一张，晃一下制作单提醒在那儿
                if (sound) sound.Cue("deny");
                StartCoroutine(Wiggle(jobPaper));
                return;
            }
            if (PieceStore.ForgeExhausted)
            {
                // 演示后台只有一个结果（草图 → 翠铠骑士），做过了就在按钮下面盖一个“已入库”
                if (sound) sound.Cue("deny");
                StartCoroutine(FlashStamp(madeStamp));
                return;
            }
            mode = Mode.Forge; ttSpin = 0f;
            ShowButtons(Mode.Forge);
            SetChip(uploadStamp, 0f);
            SetChip(forgeTip, 1f); Slam(forgeTip, 1.1f);
            if (sound) sound.Cue("page");
        }

        /// <summary>捏住照片：盖“已上传” → 照片沿弧线飞向制作单并缩小 → 制作单挂出来（排队中）。</summary>
        IEnumerator SendPhotoSeq()
        {
            if (busy || mode != Mode.Forge) yield break;
            busy = true;
            bBack.on = false;   // 照片保持实色（busy 已防重复捏）
            SetChip(forgeTip, 0f);
            SetChip(uploadStamp, 1f); Slam(uploadStamp);
            if (sound) sound.Cue("stamp");
            yield return new WaitForSeconds(0.45f);
            // 提交给后台（演示后台不看图片内容；接真后台时这里传照片的字节）
            var job = PieceStore.SubmitJob("sketch.png", null);
            var from = bPhoto.rest; var to = JobPos + new Vector3(0f, 0f, -0.01f);
            if (sound) sound.Cue("page");
            for (float t = 0f; t < 0.7f; t += Time.deltaTime)
            {
                float u = Smooth(t / 0.7f);
                bPhoto.rest = Vector3.Lerp(from, to, u) + Vector3.up * (Mathf.Sin(u * Mathf.PI) * 0.05f);
                if (u > 0.6f) bPhoto.visible = false;   // 后半程缩进制作单里
                yield return null;
            }
            yield return new WaitForSeconds(0.2f);
            bPhoto.rest = from; bPhoto.chip.root.localPosition = from;
            SetChip(uploadStamp, 0f);
            jobStage = -1; jobCheck = 0f;
            if (job == null && sound) sound.Cue("deny");
            mode = Mode.Shelf; ShowButtons(Mode.Shelf);
            bBack.on = true;
            busy = false;
        }

        /// <summary>制作单：每半秒问一次后台，工序变了就换章、砸一下；做好了出现“收货”。</summary>
        void TickJob()
        {
            var job = PieceStore.OpenJob;
            bool show = job != null && !closing;
            if (!show)
            {
                if (jobStage != -1 || jobPaper.alpha > 0f) { SetChip(jobHdr, 0f); SetChip(jobPaper, 0f); SetChip(jobTag, 0f); SetChip(jobStamp, 0f); ClearJobNum(); jobStage = -1; }
                bReceive.visible = false;
                return;
            }
            if (Time.time < jobCheck) return;
            jobCheck = Time.time + 0.5f;
            bool fresh = jobPaper.alpha <= 0f;
            if (fresh)
            {
                SetChip(jobHdr, 1f); SetChip(jobPaper, 1f); SetChip(jobTag, 1f); Slam(jobPaper, 1.2f);
                if (job.no != jobShown || !jobNum)
                {
                    ClearJobNum();
                    jobShown = job.no;
                    string d = job.no.Length == 8 ? job.no.Substring(0, 4) + "-" + job.no.Substring(4) : job.no;
                    jobNum = CampaignArt.Number(face, d, 0.014f, Ink, false, 0.5f, CampaignArt.QCard, "jobNo");
                    jobNum.localPosition = JobPos + new Vector3(-0.006f, 0f, -0.002f);
                }
            }
            int st = PieceStore.JobStage(job);
            if (st != jobStage)
            {
                jobStamp.key = st switch { 3 => "st_done", 2 => "st_painting", 1 => "st_modeling", _ => "st_queued" };
                ApplyChip(jobStamp); PlaceJobStamp(); SetChip(jobStamp, 1f);
                if (jobStage >= 0 || fresh) { Slam(jobStamp); if (sound) sound.Cue("stamp"); }
                if (st == 3 && jobStage >= 0) StartCoroutine(Nudge(bReceive));
                jobStage = st;
            }
            bReceive.visible = st >= 3;
            bReceive.on = mode == Mode.Shelf && !busy;
        }

        void ClearJobNum() { if (jobNum) Destroy(jobNum.gameObject); jobNum = null; jobShown = null; }

        /// <summary>收货：制作单撤掉 → 转台升起、绿色光柱 → 棋子从光里落到转台 → 展签（名字 + “定制”章）→ 回到自己那格、盖“新入库”。</summary>
        IEnumerator ReceiveSeq()
        {
            if (busy || mode != Mode.Shelf) yield break;
            var job = PieceStore.OpenJob;
            if (job == null || PieceStore.JobStage(job) < 3) yield break;
            busy = true;
            string id = PieceStore.Receive(job);
            bReceive.visible = false;
            if (id == null) { if (sound) sound.Cue("deny"); busy = false; yield break; }
            yield return Arrive(id, Emerald, "st_forged");
        }

        /// <summary>新棋子到货的整段过程（上传定制 / 手办卡兑换共用）。id 已经入库（存档里有了）：先翻到它那一页，它那格先空着。</summary>
        IEnumerator Arrive(string id, Color beam, string stampKey)
        {
            int pg = PageOfReveal(id, out int slot);   // 被筛选挡住：卡片先翻回“全部”
            if (pg < 0) { if (sound) sound.Cue("deny"); Layout(); busy = false; bBack.on = true; yield break; }
            mode = Mode.Import; ttSpin = 0f;   // 转台升起（Import / Forge 都会让转台升起，这里只借它）
            ShowButtons(Mode.Forge); bBack.on = false;
            var p = pieces[slot];
            inspected = p;   // 先占住它的格位（翻页 / 排格时它那格空着），模型照常加载、缩成 0 看不见
            if (pg != page) yield return TurnTo(pg, pg > page ? 1 : -1);   // 新棋子在别的页：先翻过去（玩家看着架子换页）
            else Layout();
            p.flying = false;
            p.holder.localScale = Vector3.zero;
            WantHero(p);
            yield return new WaitForSeconds(0.35f);
            if (SocketVfxSystem.Instance) SocketVfxSystem.Instance.PlaySummonPillar(turntable.position, beam, 0.55f, 1.3f);
            if (sound) sound.Cue("boom");
            yield return new WaitForSeconds(0.25f);
            for (float w = 0f; p.loading && w < 4f; w += Time.deltaTime) yield return null;   // 光柱里等模型到（一般早就到了）
            if (!p.go)
            {
                if (sound) sound.Cue("deny");
                inspected = null; mode = Mode.Shelf; ShowButtons(Mode.Shelf); bBack.on = true; busy = false;
                yield break;
            }
            p.holder.localPosition = new Vector3(0f, TTy, TTz);
            p.holder.localRotation = Quaternion.Euler(0f, 180f + ttSpin, 0f);
            p.holder.localScale = Vector3.zero;
            yield return PopTo(p.holder, InspectMul, 0.45f);
            yield return ShowLabel(p, stampKey);
            yield return new WaitForSeconds(1.8f);
            SetChip(srcStamp, 0f); SetChip(inspectName, 0f); SetChip(orderSlip, 0f); ClearOrderNum();
            yield return Fly(p, false, 0.55f);
            DropHero(p);
            p.pop = 1f; p.popAt = Time.time - 1f; inspected = null;
            SetChip(p.newStamp, 1f); Slam(p.newStamp);
            if (sound) sound.Cue("place");
            mode = Mode.Shelf; ShowButtons(Mode.Shelf);
            bBack.on = true;
            busy = false;
        }

        // ================================================================ 兑换手办卡

        void BeginImport()
        {
            if (busy || mode != Mode.Shelf) return;
            mode = Mode.Import; ttSpin = 0f;
            ShowButtons(Mode.Import);
            card = PieceStore.DemoCard();   // 演示：玩家手里那张卡（真机接 PICO 相机解码后把短链传进来即可）
            scanFrame.gameObject.SetActive(true);
            scanFrame.localScale = Vector3.one;
            scanLine.localPosition = Vector3.zero;
            SetChip(orderStamp, 0f);
            SetChip(scanTip, 1f); Slam(scanTip, 1.1f);
            if (sound) sound.Cue("page");
        }

        void HideImportUI()
        {
            SetChip(scanTip, 0f); SetChip(orderSlip, 0f); SetChip(orderStamp, 0f);
            scanFrame.gameObject.SetActive(false);
            ClearOrderNum();
        }

        IEnumerator ScanSeq()
        {
            if (busy || mode != Mode.Import) yield break;
            busy = true;
            bScan.visible = false; bBack.on = false;
            SetChip(orderStamp, 0f);
            // 扫描线上下扫两趟
            for (float t = 0f; t < 1.4f; t += Time.deltaTime)
            {
                scanLine.localPosition = new Vector3(0f, Mathf.Sin(t / 1.4f * Mathf.PI * 4f) * 0.034f, -0.001f);
                yield return null;
            }
            scanLine.localPosition = Vector3.zero;
            // 读出兑换码，印在纸条上
            SetChip(scanTip, 0f);
            ClearOrderNum();
            orderShown = PieceStore.CardDigits(card);
            orderSlip.root.localPosition = slipPos; SetChip(orderSlip, 1f); Slam(orderSlip, 1.2f);
            orderNum = CampaignArt.Number(plaque, orderShown, 0.011f, Ink, false, 0.5f, CampaignArt.QCard, "orderNo");
            orderNum.localPosition = slipPos + new Vector3(0f, 0f, -0.002f);
            if (sound) sound.Cue("select");
            yield return new WaitForSeconds(0.5f);
            var res = PieceStore.Redeem(card, out string id);
            if (res != PieceStore.RedeemResult.Ok || id == null)
            {
                // 一卡一次：这张卡兑换过了 → 纸条上盖“已兑换”；
                // 12-17 已经有这个棋子了 → 盖“重复待换”（卡算用掉，记一笔待换：以后换一个同品级的随机棋子，规则待定）
                orderStamp.key = res == PieceStore.RedeemResult.Duplicate ? "st_dup" : "st_redeemed"; ApplyChip(orderStamp);
                orderStamp.root.localPosition = slipPos + new Vector3(0.004f, 0.004f, -0.004f);
                SetChip(orderStamp, 1f); Slam(orderStamp);
                if (sound) sound.Cue(res == PieceStore.RedeemResult.Duplicate ? "stamp" : "deny");
                bBack.on = true;
                busy = false;
                yield break;
            }
            if (sound) sound.Cue("stamp");
            yield return new WaitForSeconds(0.4f);
            scanFrame.gameObject.SetActive(false);
            yield return Arrive(id, Gold, "st_order");
        }

        IEnumerator Wiggle(Chip c)
        {
            if (c == null) yield break;
            var r0 = c.root.localRotation;
            for (float u = 0f; u < 0.45f; u += Time.deltaTime)
            {
                c.root.localRotation = r0 * Quaternion.Euler(0f, 0f, Mathf.Sin(u * 32f) * 6f * (1f - u / 0.45f));
                yield return null;
            }
            c.root.localRotation = r0;
        }

        IEnumerator FlashStamp(Chip c)
        {
            SetChip(c, 1f); Slam(c);
            yield return new WaitForSeconds(1.3f);
            for (float u = 0f; u < 0.3f; u += Time.deltaTime) { SetChip(c, 1f - u / 0.3f); yield return null; }
            SetChip(c, 0f);
        }

        // ================================================================ 按钮 / 纸片

        void ShowButtons(Mode m, bool instant = false)
        {
            bBack.visible = true; bBack.on = true;
            bForge.visible = true; bForge.on = m == Mode.Shelf;
            bImport.visible = true; bImport.on = m == Mode.Shelf;
            bPut.visible = m == Mode.Inspect;
            bOrder.visible = m == Mode.Inspect;
            bScan.visible = m == Mode.Import;
            bPhoto.visible = m == Mode.Forge && !busy;
            bPrev.visible = bNext.visible = m == Mode.Shelf && pageCount > 1;
            ShowFilterButtons(m);
            if (instant) foreach (var b in buttons) b.show = 0f;
        }

        void TickButtons(float dt)
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                float intro = openT >= 0f ? Time.time - openT : 0f;
                bool topBar = b == bBack || b == bForge || b == bImport || IsDrawerBtn(b);
                float want = b.visible && (!topBar || intro > 0.5f) ? 1f : 0f;
                if (!closing) b.show = Mathf.MoveTowards(b.show, want, dt * 4f);
                bool hot = i == hoverBtn && b.on;
                if (b.hover < 2f) b.hover = Mathf.MoveTowards(b.hover, hot ? 1f : 0f, dt * 8f);
                if (b.chip.hot != hot) { b.chip.hot = hot; ApplyChip(b.chip); }
                float s = Back(Mathf.Clamp01(b.show)) * (1f + 0.06f * Mathf.Min(1f, b.hover));
                b.chip.root.localScale = Vector3.one * Mathf.Max(0f, s);
                b.chip.root.localPosition = Vector3.Lerp(b.chip.root.localPosition, b.rest - new Vector3(0f, 0f, 0.006f * Mathf.Min(1f, b.hover)), dt * 14f);
                b.chip.r.enabled = b.show > 0.01f && b.chip.r.sharedMaterial;
                float a = b.on ? 1f : 0.45f;
                if (!Mathf.Approximately(b.chip.alpha, a)) { b.chip.alpha = a; CampaignArt.Tint(b.chip.r, new Color(1f, 1f, 1f, a)); }
            }
            float hs = openT >= 0f ? Mathf.Clamp01((Time.time - openT - 0.35f) / 0.4f) : 0f;
            if (hdr != null && !closing) hdr.root.localScale = Vector3.one * Back(hs);
        }

        Btn MakeBtn(Transform parent, string key, float h, Vector3 pos, float tilt, System.Action act)
        {
            var b = new Btn { chip = MakeChip(parent, key, h, pos, tilt), act = act, rest = pos, tilt = tilt };
            buttons.Add(b);
            return b;
        }

        Chip MakeChip(Transform parent, string key, float h, Vector3 pos, float tilt)
        {
            var root = new GameObject("chip_" + key).transform; root.SetParent(parent, false);
            root.localPosition = pos; root.localRotation = Quaternion.Euler(0f, 0f, tilt);
            var q = new GameObject("q").transform; q.SetParent(root, false);
            q.gameObject.AddComponent<MeshFilter>().sharedMesh = unitQuad;
            var r = q.gameObject.AddComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            var c = new Chip { root = root, quad = q, r = r, key = key, h = h, queue = CampaignArt.QTop };
            chips.Add(c);
            ApplyChip(c);
            return c;
        }

        void ApplyChip(Chip c)
        {
            var tex = c.hot ? Tex(c.key + "_hot") : null;
            if (!tex) tex = Tex(c.key);
            if (!tex) { c.r.enabled = false; return; }
            c.w = c.h * tex.width / tex.height;
            c.quad.localScale = new Vector3(c.w, c.h, 1f);
            c.r.sharedMaterial = CampaignArt.Mat(tex, c.queue);
            c.r.enabled = c.alpha > 0.01f;
            CampaignArt.Tint(c.r, new Color(1f, 1f, 1f, c.alpha));
        }

        /// <summary>纸片显隐（alpha 0 = 收起不画）。</summary>
        void SetChip(Chip c, float a)
        {
            if (c == null) return;
            if (Mathf.Approximately(c.alpha, a) && c.r.enabled == a > 0.01f) return;
            c.alpha = a;
            c.r.enabled = a > 0.01f && c.r.sharedMaterial;
            CampaignArt.Tint(c.r, new Color(1f, 1f, 1f, a));
        }

        void ApplyLang() { ResetIniOnLang(); foreach (var c in chips) ApplyChip(c); LayoutJob(); LayoutPlaque(); LayoutFavBlock(); LayoutDrawer(); countShown = null; }

        Texture2D Tex(string key)
        {
            string full = "Pieces/ui/" + key + (key.StartsWith("photo_") || key.StartsWith("x_") ? "" : Loc.Current == Loc.Lang.Zh ? "_zh" : "_en");   // 照片不分语言
            if (texCache.TryGetValue(full, out var t)) return t;
            t = Resources.Load<Texture2D>(full);
            texCache[full] = t;
            return t;
        }

        /// <summary>盖章：从 1.5 倍砸下来。</summary>
        void Slam(Chip c, float from = 1.5f) { if (c != null && isActiveAndEnabled) StartCoroutine(SlamCo(c, from)); }

        IEnumerator SlamCo(Chip c, float from)
        {
            for (float t = 0f; t < 0.16f; t += Time.deltaTime)
            {
                c.root.localScale = Vector3.one * Mathf.Lerp(from, 1f, Smooth(t / 0.16f));
                yield return null;
            }
            c.root.localScale = Vector3.one;
        }

        IEnumerator Nudge(Btn b)
        {
            var r0 = b.chip.root.localRotation;
            for (float u = 0f; u < 0.5f; u += Time.deltaTime)
            {
                b.chip.root.localRotation = r0 * Quaternion.Euler(0f, 0f, Mathf.Sin(u * 30f) * 5f * (1f - u / 0.5f));
                yield return null;
            }
            b.chip.root.localRotation = r0;
        }

        IEnumerator ScaleTo(Transform t, float s, float dur)
        {
            float a = t.localScale.x;
            for (float u = 0f; u < dur; u += Time.deltaTime) { t.localScale = Vector3.one * Mathf.Lerp(a, s, Smooth(u / dur)); yield return null; }
            t.localScale = Vector3.one * s;
        }

        IEnumerator PopTo(Transform t, float s, float dur)
        {
            for (float u = 0f; u < dur; u += Time.deltaTime) { t.localScale = Vector3.one * s * Back(u / dur); yield return null; }
            t.localScale = Vector3.one * s;
        }

        IEnumerator Pulse(Transform t, float s)
        {
            for (float u = 0f; u < 0.3f; u += Time.deltaTime) { t.localScale = Vector3.one * s * (1f + 0.07f * Mathf.Sin(u / 0.3f * Mathf.PI)); yield return null; }
            t.localScale = Vector3.one * s;
        }

        static float Smooth(float u) { u = Mathf.Clamp01(u); return u * u * (3f - 2f * u); }
        static float Back(float u)
        {
            u = Mathf.Clamp01(u);
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(u - 1f, 3f) + c1 * Mathf.Pow(u - 1f, 2f);
        }

        // ================================================================ 射线

        static bool RayRect(Transform t, Rect hit, Ray r, out float d, out Vector3 world)
        {
            d = 0f; world = default;
            if (!t) return false;
            Vector3 o = t.InverseTransformPoint(r.origin), v = t.InverseTransformVector(r.direction);
            if (Mathf.Abs(v.z) < 1e-6f) return false;
            float k = -o.z / v.z;
            if (k <= 0f) return false;
            var p = o + v * k;
            if (!hit.Contains(new Vector2(p.x, p.y))) return false;
            world = t.TransformPoint(p);
            d = Vector3.Distance(r.origin, world);
            return true;
        }

        bool RayBox(Vector3 center, Vector3 size, Ray r, out float d, out Vector3 world)
        {
            d = 0f; world = default;
            Vector3 o = face.InverseTransformPoint(r.origin) - center, v = face.InverseTransformVector(r.direction);
            Vector3 h = size * 0.5f;
            float tmin = 0f, tmax = float.MaxValue;
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(v[i]) < 1e-7f) { if (Mathf.Abs(o[i]) > h[i]) return false; continue; }
                float t1 = (-h[i] - o[i]) / v[i], t2 = (h[i] - o[i]) / v[i];
                if (t1 > t2) (t1, t2) = (t2, t1);
                tmin = Mathf.Max(tmin, t1); tmax = Mathf.Min(tmax, t2);
                if (tmin > tmax) return false;
            }
            world = face.TransformPoint(center + o + v * tmin);
            d = Vector3.Distance(r.origin, world);
            return true;
        }

        // ================================================================ 程序网格

        static Material FallbackMat(Color c)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.SetColor("_BaseColor", c);
            return m;
        }

        Transform MeshObj(Transform parent, Mesh mesh, Material mat, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        void Box(Transform parent, Material mat, Vector3 center, Vector3 size, float chamfer, string name)
        {
            var t = MeshObj(parent, ChamferBox(size, chamfer), mat, name);
            t.localPosition = center;
        }

        void FlatQuad(Transform parent, Material mat, Color c, Vector3 pos, Vector2 size)
        {
            var t = new GameObject("q").transform; t.SetParent(parent, false);
            t.localPosition = pos; t.localScale = new Vector3(size.x, size.y, 1f);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = unitQuad;
            var r = t.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            CampaignArt.Tint(r, c);
        }

        /// <summary>假二维码：25×25 码点，三个定位角，象牙纸底，边上留白。</summary>
        static Texture2D QrTexture()
        {
            const int N = 25, Px = 8, M = 3;
            int size = (N + M * 2) * Px;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "pl_qr" };
            var paper = new Color32(236, 226, 204, 255); var ink = new Color32(28, 30, 42, 255);
            var px = new Color32[size * size];
            for (int i = 0; i < px.Length; i++) px[i] = paper;
            var rng = new System.Random(1215);
            bool Finder(int x, int y, int ox, int oy)
            {
                int dx = x - ox, dy = y - oy;
                if (dx < 0 || dy < 0 || dx > 6 || dy > 6) return false;
                return dx == 0 || dy == 0 || dx == 6 || dy == 6 || (dx >= 2 && dx <= 4 && dy >= 2 && dy <= 4);
            }
            bool InFinder(int x, int y, int ox, int oy) => x >= ox - 1 && y >= oy - 1 && x <= ox + 7 && y <= oy + 7;
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    bool on;
                    if (InFinder(x, y, 0, 0) || InFinder(x, y, N - 7, 0) || InFinder(x, y, 0, N - 7))
                        on = Finder(x, y, 0, 0) || Finder(x, y, N - 7, 0) || Finder(x, y, 0, N - 7);
                    else on = rng.NextDouble() < 0.48;
                    if (!on) continue;
                    for (int j = 0; j < Px; j++)
                        for (int i = 0; i < Px; i++)
                            px[((y + M) * Px + j) * size + (x + M) * Px + i] = ink;
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            return tex;
        }

        static Mesh MakeQuad()
        {
            var m = new Mesh { name = "pl_quad" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            m.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            return m;
        }

        /// <summary>倒角长方体：6 个主面 + 12 条倒角斜面 + 8 个角三角，平直法线，按法线主轴盒形投影 UV（木纹贴图按真实尺寸平铺）。</summary>
        internal static Mesh ChamferBox(Vector3 size, float c)
        {
            var h = size * 0.5f;
            c = Mathf.Min(c, h.x * 0.45f, h.y * 0.45f, h.z * 0.45f);
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            Vector3 P(int sx, int sy, int sz, int ax)
            {
                var s = new Vector3(sx, sy, sz);
                var p = new Vector3();
                for (int d = 0; d < 3; d++) p[d] = d == ax ? s[d] * h[d] : s[d] * (h[d] - c);
                return p;
            }
            void Poly(params Vector3[] pts)
            {
                var cen = Vector3.zero; foreach (var p in pts) cen += p; cen /= pts.Length;
                var nn = Vector3.Cross(pts[1] - pts[0], pts[2] - pts[0]);
                if (Vector3.Dot(nn, cen) < 0f) System.Array.Reverse(pts);
                nn = Vector3.Cross(pts[1] - pts[0], pts[2] - pts[0]).normalized;
                var an = new Vector3(Mathf.Abs(nn.x), Mathf.Abs(nn.y), Mathf.Abs(nn.z));
                int b = v.Count;
                foreach (var p in pts)
                {
                    v.Add(p); n.Add(nn);
                    Vector2 q = an.x >= an.y && an.x >= an.z ? new Vector2(p.z, p.y) : an.y >= an.z ? new Vector2(p.x, p.z) : new Vector2(p.x, p.y);
                    uv.Add(q * 2f);
                }
                for (int i = 1; i < pts.Length - 1; i++) { tri.Add(b); tri.Add(b + i); tri.Add(b + i + 1); }
            }
            int[] sg = { -1, 1 };
            for (int ax = 0; ax < 3; ax++)
            {
                int a1 = (ax + 1) % 3, a2 = (ax + 2) % 3;
                foreach (int s in sg)
                {
                    var q = new Vector3[4]; int k = 0;
                    foreach (var (u1, u2) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                    {
                        var sv = new int[3]; sv[ax] = s; sv[a1] = u1; sv[a2] = u2;
                        q[k++] = P(sv[0], sv[1], sv[2], ax);
                    }
                    Poly(q);
                }
            }
            for (int ax = 0; ax < 3; ax++)
            {
                int a1 = (ax + 1) % 3, a2 = (ax + 2) % 3;
                foreach (int s1 in sg)
                    foreach (int s2 in sg)
                    {
                        var c1 = new int[3]; c1[a1] = s1; c1[a2] = s2; c1[ax] = -1;
                        var c2 = new int[3]; c2[a1] = s1; c2[a2] = s2; c2[ax] = 1;
                        Poly(P(c1[0], c1[1], c1[2], a1), P(c2[0], c2[1], c2[2], a1), P(c2[0], c2[1], c2[2], a2), P(c1[0], c1[1], c1[2], a2));
                    }
            }
            foreach (int sx in sg) foreach (int sy in sg) foreach (int sz in sg)
                        Poly(P(sx, sy, sz, 0), P(sx, sy, sz, 1), P(sx, sy, sz, 2));
            var m = new Mesh { name = "pl_box" };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
            m.RecalculateTangents(); m.RecalculateBounds();
            return m;
        }

        /// <summary>车削件：profile 是 (半径, 高) 一串点，每段一圈带，段与段之间是硬边（像车床车出来的台阶和线脚）。</summary>
        internal static Mesh Lathe(Vector2[] prof, int seg)
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            for (int i = 0; i < prof.Length - 1; i++)
            {
                Vector2 a = prof[i], b = prof[i + 1];
                var d = (b - a).normalized;
                var n2 = new Vector2(d.y, -d.x);
                int b0 = v.Count;
                for (int s = 0; s <= seg; s++)
                {
                    float ang = s / (float)seg * Mathf.PI * 2f;
                    float cs = Mathf.Cos(ang), sn = Mathf.Sin(ang);
                    v.Add(new Vector3(a.x * cs, a.y, a.x * sn)); n.Add(new Vector3(n2.x * cs, n2.y, n2.x * sn).normalized); uv.Add(new Vector2(s / (float)seg * 3f, a.y * 20f + a.x * 20f));
                    v.Add(new Vector3(b.x * cs, b.y, b.x * sn)); n.Add(new Vector3(n2.x * cs, n2.y, n2.x * sn).normalized); uv.Add(new Vector2(s / (float)seg * 3f, b.y * 20f + b.x * 20f));
                }
                for (int s = 0; s < seg; s++)
                {
                    int q = b0 + s * 2;
                    tri.Add(q); tri.Add(q + 1); tri.Add(q + 2);
                    tri.Add(q + 1); tri.Add(q + 3); tri.Add(q + 2);
                }
            }
            var m = new Mesh { name = "pl_lathe" };
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0);
            m.RecalculateTangents(); m.RecalculateBounds();
            return m;
        }

        // ---------------------------------------------------------------- 编辑器自动走查用（PieceLibShots）
        int debugHover = -1;
        public void DebugHover(string id) => debugHover = id == null ? -1 : pieces.FindIndex(x => x.Filled && x.def.id == id);
        public void DebugTap(string id) { var p = pieces.Find(x => x.Filled && x.def.id == id); if (p != null) TapPiece(p); }
        public void DebugPress(string key) { var b = buttons.Find(x => x.chip.key == key) ?? buttons.Find(x => x.chip.key.StartsWith(key)); if (b != null) Press(b); }

        // 压测用（PieceLibStress）
        public bool Busy => busy || paging;
        public int Page => page;
        public int PageCount => pageCount;
        /// <summary>格位里已经有模型的 / 有棋子的 / 还在加载的。</summary>
        public (int shown, int filled, int loading) SlotStats()
        {
            int a = 0, b = 0, c = 0;
            foreach (var p in pieces) { if (p.go) a++; if (p.Filled) b++; if (p.loading) c++; }
            return (a, b, c);
        }
        public void DebugFlip(int dir) => Flip(dir);
        /// <summary>压测计时：换页那一下（还掉 18 格 + 重排）最长几毫秒 / 单个模型到货后实例化 + 量尺寸最长几毫秒。</summary>
        public static float DebugSwapMs, DebugLoadMs;
        static float Ms(long since) => (System.Diagnostics.Stopwatch.GetTimestamp() - since) * 1000f / System.Diagnostics.Stopwatch.Frequency;
        /// <summary>当前页第一个已显示的棋子（压测拿它上转台）。</summary>
        public string DebugFirstId() { foreach (var p in pieces) if (p.go) return p.def.id; return null; }
        /// <summary>模拟手走查：架子上某尊棋子腰部的世界坐标（假手捏这里）。</summary>
        public Vector3 DebugPieceWorld(string id) { var p = pieces.Find(x => x.Filled && x.def.id == id); return p != null && p.holder ? p.holder.position + p.holder.up * 0.04f : Vector3.zero; }
        /// <summary>模拟手走查：某张纸签（按键名前缀找）的世界坐标（假眼睛看这里）。</summary>
        public Vector3 DebugChipWorld(string key) { var b = buttons.Find(x => x.chip.key.StartsWith(key)); return b != null ? b.chip.root.position : Vector3.zero; }
        public Vector3 DebugFaceRight => face ? face.right : Vector3.right;
        /// <summary>转台上的棋子现在显示的是不是细看档。</summary>
        public bool DebugHeroShown => inspected != null && inspected.hero && inspected.hero.activeSelf && inspected.go && !inspected.go.activeSelf;
        /// <summary>存档 / 目录被外面改了：重新分页、重排当前页。</summary>
        public void DebugRefresh() { if (!built) return; Collect(); Layout(); ShowButtons(mode); }

        [ContextMenu("重置棋子库演示存档")]
        void ResetDemo()
        {
            PieceStore.ResetDemo();
            page = 0;
            DebugRefresh();
            foreach (var p in pieces) SetChip(p.newStamp, 0f);
        }
    }
}
