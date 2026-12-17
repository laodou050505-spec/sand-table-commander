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
    public class PieceLibrary : MonoBehaviour
    {
        public MRInput mr;
        public Transform editorEye;
        public GameAudio sound;
        public BattleView view;
        /// <summary>12-15：40K 机甲棋子的预制体（Prefabs/Figures/Pieces，PieceLibraryBuilder 填）；还没组装的棋子不上架。</summary>
        public GameObject[] piecePrefabs;
        public MenuCover menu;
        public Material walnut, iron;
        [Tooltip("离头的水平距离 / 架子底面低于眼睛多少（米）")] public float distance = 0.74f, below = 0.38f;

        public bool IsOpen { get; private set; }
        public Vector3? CurrentAimWorld { get; private set; }
        public int CurrentAimHand { get; private set; } = -1;
        public bool CurrentAimLocked { get; private set; }

        // 12-15：每列一个职业、棋子 9 cm、底座按 40K 圆底座比例放大。
        // 12-16 晚：一个职业最多 3 个（盾兵列多一个玩家定制的）→ 台阶级数、架子深度、背板高度都跟着目录走
        static readonly int Rows = Mathf.Max(2, PieceCatalog.MaxPerRole);
        const float ColW = 0.118f, StepD = 0.1f, StepH = 0.06f, BaseH = 0.044f;
        static readonly float Depth = Rows * StepD + 0.05f, BoardH = BaseH + (Rows - 1) * StepH + 0.15f;
        const float PlinthH = 0.007f, PlinthK = 1.25f, TargetH = 0.09f, InspectMul = 1.7f;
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
            public Chip chip; public System.Action act; public bool on = true, visible = true; public float show, hover; public Vector3 rest;
        }

        sealed class Piece
        {
            public PieceCatalog.Def def; public Transform holder; public GameObject go; public FigureRig rig;
            public Renderer[] rends; public bool mounted;
            public Vector3 home; public float homeYaw, height, pop, hover, tickAcc, cheerUntil;
            public string ready; public int col, step = -1; public bool flying, owned; public Chip name, newStamp;
        }

        Transform face, shelfRoot, pieceRoot, turntable, plaque, scanFrame, scanLine;
        readonly List<Chip> chips = new();
        readonly List<Btn> buttons = new();
        readonly List<Piece> pieces = new();
        readonly List<Ray> rays = new();
        readonly Dictionary<string, Texture2D> texCache = new();
        readonly LazyFollow follow = new();
        Btn bBack, bForge, bImport, bOrder, bPut, bScan, bPhoto, bReceive;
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
            StartCoroutine(OpenSeq());
        }

        IEnumerator OpenSeq()
        {
            if (!built) Build();
            AssignSlots();   // 按当前存档排格子（入手了新棋子 / 存档重置后都要重排）
            jobStage = -1; jobCheck = 0f;
            face.gameObject.SetActive(false);
            yield return new WaitForSeconds(0.75f);
            follow.Reset();
            follow.distance = distance; follow.below = below;
            follow.Tick(transform, Eye, false, 0f);
            face.gameObject.SetActive(true);
            foreach (var p in pieces) { p.pop = 0f; p.holder.localScale = Vector3.zero; }
            ShowButtons(Mode.Shelf, instant: true);
            ApplyLang();
            openT = Time.time;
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
            IsOpen = false; closing = false; openT = -1f;
            CurrentAimWorld = null; CurrentAimHand = -1; CurrentAimLocked = false;
            if (menu) menu.ReturnFromLibrary();
            gameObject.SetActive(false);
        }

        void OnEnable() => Loc.Changed += ApplyLang;
        void OnDisable() => Loc.Changed -= ApplyLang;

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
            foreach (var c in new[] { inspectName, srcStamp, orderStamp, orderSlip, forgeTip, scanTip, madeStamp, uploadStamp, jobHdr, jobPaper, jobStamp, jobTag }) SetChip(c, 0f);

            BuildPieces();
        }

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

        Vector3 TagPos => JobPos + new Vector3(jobPaper.w * 0.5f + 0.008f + jobTag.w * 0.5f, 0.001f, 0f);
        void PlaceJobStamp() => jobStamp.root.localPosition = TagPos + new Vector3(0.002f, 0.001f, -0.003f);

        static float ColX(int c) => (c - 2.5f) * ColW;
        static Vector3 SlotPos(int c, int s) => new Vector3(ColX(c), BaseH + s * StepH + PlinthH, s * StepD + StepD * 0.5f);

        void BuildPieces()
        {
            foreach (var d in PieceCatalog.All)
            {
                int c = System.Array.IndexOf(PieceCatalog.Roles, d.role);
                if (c < 0) continue;
                GameObject pf = null;
                if (piecePrefabs != null) foreach (var x in piecePrefabs) if (x && x.name == d.id) { pf = x; break; }
                if (!pf) { Debug.LogWarning("[Pieces] 缺预制体 " + d.id); continue; }
                var p = new Piece { def = d, col = c };
                p.holder = new GameObject("Holder_" + d.id).transform; p.holder.SetParent(pieceRoot, false);
                p.go = Instantiate(pf, p.holder, false);
                p.go.name = d.id;
                p.go.transform.localPosition = Vector3.zero; p.go.transform.localRotation = Quaternion.identity;
                p.rig = p.go.GetComponent<FigureRig>();
                if (p.rig) Debug.LogWarning("[Pieces] " + d.id + " 还是绑骨棋子（会动），不是展示雕塑——跑一遍 PieceLibraryBuilder.Add() 并存 Board 场景");   // 12-17：场景没存盘时退回过旧引用
                foreach (var lod in p.go.GetComponentsInChildren<LODGroup>(true)) lod.ForceLOD(0);
                foreach (var r in p.go.GetComponentsInChildren<Renderer>(true)) if (r.name == "ContactShadow") r.enabled = false;
                SetupRig(p);
                p.homeYaw = p.mounted ? 250f : 180f + (p.rig ? 8f : 14f) * Mathf.Sign(ColX(c));   // 雕塑略多转一点，朝向架子中间的玩家
                if (p.mounted && ColX(c) < 0f) p.homeYaw = 110f;
                p.holder.localRotation = Quaternion.Euler(0f, p.homeYaw, 0f);
                FitScale(p);
                p.rends = p.go.GetComponentsInChildren<Renderer>(true);
                foreach (var r in p.rends)
                {
                    if (!r.enabled) continue;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    if (!p.rig) r.renderingLayerMask = SculptLayer;   // 雕塑：只吃棋子库那两盏灯
                }
                pieces.Add(p);
                PlayIdle(p);
                if (p.rig && p.rig.rider) p.rig.rider.Tick(0.05f);
                if (p.rig && p.rig.mount) p.rig.mount.Tick(0.05f);
                p.name = MakeChip(pieceRoot, "name_" + d.id, 0.024f, Vector3.zero, Random.Range(-2f, 2f));
                p.newStamp = MakeChip(pieceRoot, "st_new", 0.02f, Vector3.zero, Random.Range(-12f, 12f));
                SetChip(p.name, 0f); SetChip(p.newStamp, 0f);
            }
            AssignSlots();
        }

        /// <summary>
        /// 排格子：每列（一个职业）里已拥有的棋子按入手顺序从最前一级往后排；没拥有的不上架（藏起来）。
        /// skip = 正在转台上的那个（只算它的格子，不挪它本人）。
        /// </summary>
        void AssignSlots(Piece skip = null)
        {
            var next = new int[6];
            var owned = new List<Piece>();
            foreach (var p in pieces) { p.owned = PieceStore.Owned(p.def.id); if (p.owned) owned.Add(p); }
            owned.Sort((a, b) => PieceStore.OwnedIndex(a.def.id).CompareTo(PieceStore.OwnedIndex(b.def.id)));
            foreach (var p in pieces) p.step = -1;
            foreach (var p in owned) if (next[p.col] < Rows) p.step = next[p.col]++;
            foreach (var p in pieces)
            {
                bool show = p.owned && p.step >= 0;
                if (show)
                {
                    p.home = SlotPos(p.col, p.step);
                    p.name.root.localPosition = p.home + new Vector3(0f, p.height + 0.022f, -0.02f);
                    p.newStamp.root.localPosition = p.home + new Vector3(0.026f, 0.012f, -0.028f);
                }
                if (p == skip) continue;
                p.holder.gameObject.SetActive(show);
                if (show && !p.flying) p.holder.localPosition = p.home;
                if (!show) { SetChip(p.name, 0f); SetChip(p.newStamp, 0f); }
            }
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

        void SetupRig(Piece p)
        {
            var rig = p.rig;
            if (!rig || !rig.rider) return;
            rig.rider.Init();
            rig.EnsureSockets();
            WeaponsData.Troops.TryGetValue(p.def.troop, out var t);
            p.ready = "Ready1H";
            if (t != null && t.Weapons.Length > 0 && WeaponsData.Weapons.TryGetValue(t.Weapons[0], out var w))
            {
                bool rifle = w.Cls == WeaponClass.Crossbow || (w.Cls == WeaponClass.Bow && rig.rifleBows);
                string r = rifle ? "ReadyRifle" : w.Cls == WeaponClass.Bow ? "ReadyBow" : Defs.GetClipSet(t.Model, w.Cls, w.OneHandedPolearm).Ready;
                if (rig.rider.Get(r)) p.ready = r;
                rig.ShowWeapon(0);
                rig.ShowShield(t.Shield != null && (w.Cls == WeaponClass.OneHanded || w.Cls == WeaponClass.Thrown || w.OneHandedPolearm));
            }
            if (rig.mount && t != null && !string.IsNullOrEmpty(t.Mount))
            {
                p.mounted = true;
                var inner = new GameObject("MountScale").transform;
                inner.SetParent(p.go.transform, false);
                inner.localScale = rig.figure.localScale;
                inner.localPosition = rig.figure.localPosition;
                var mt = rig.mount.transform;
                mt.SetParent(inner, false);
                mt.localPosition = Vector3.zero; mt.localRotation = Quaternion.identity;
                rig.rider.transform.localPosition = t.Mount == "wolf" ? new Vector3(0, 1.45f, 0.051f) : new Vector3(0, 1.55f, 0.044f);
                rig.mount.Init();
            }
        }

        /// <summary>按骑手身体（蒙皮网格）的高度把人统一缩到 TargetH，再检查整件不超出自己那格（超了就再缩，绝不穿到隔壁或后一级台阶）。</summary>
        void FitScale(Piece p)
        {
            // 12-16 展示雕塑（没有骨骼，一整件连岩座）：按整尊像的高缩到 SculptH——人物约占雕像的四分之三，和绑骨棋子的人一样大
            if (!p.rig)
            {
                var sb = FaceBounds(p.go);
                p.go.transform.localScale *= SculptH / Mathf.Max(1e-4f, sb.size.y);
                var b2 = FaceBounds(p.go);
                float f2 = Mathf.Min(1f, (ColW * 0.9f) / Mathf.Max(1e-4f, b2.size.x), (StepD * 0.96f) / Mathf.Max(1e-4f, b2.size.z));
                if (f2 < 1f) { p.go.transform.localScale *= f2; b2 = FaceBounds(p.go); }
                p.height = b2.size.y;
                return;
            }
            float h0 = 0f;
            if (p.rig && p.rig.rider)
                foreach (var s in p.rig.rider.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    h0 = Mathf.Max(h0, s.bounds.size.y);
            float k = h0 > 1e-4f ? TargetH / h0 : 1f;
            p.go.transform.localScale *= k;
            var b = FaceBounds(p.go);
            float fx = (ColW * 0.9f) / Mathf.Max(1e-4f, b.size.x), fz = (StepD * 0.96f) / Mathf.Max(1e-4f, b.size.z);
            float f = Mathf.Min(1f, fx, fz);
            if (f < 1f) { p.go.transform.localScale *= f; b = FaceBounds(p.go); }
            p.height = b.size.y;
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

        void PlayIdle(Piece p)
        {
            if (!p.rig || !p.rig.rider || !p.rig.rider.Ready) return;
            p.rig.rider.Upper.Play(p.ready, fade: 0.25f);
            p.rig.rider.Lower.Play(p.mounted ? "Mount" : p.ready, fade: 0.25f);
            if (p.mounted && p.rig.mount && p.rig.mount.Ready) p.rig.mount.Lower.Play("Stand", fade: 0.25f);
        }

        void PlayCheer(Piece p)
        {
            if (!p.rig || !p.rig.rider || !p.rig.rider.Ready) return;
            string c = p.rig.rider.Get("Victory") ? "Victory" : "Cheer";
            p.rig.rider.Upper.Play(c, fade: 0.2f);
            if (!p.mounted) p.rig.rider.Lower.Play(c, fade: 0.2f);
            p.cheerUntil = Time.time + 2.6f;
        }

        // ================================================================ 每帧

        void Update()
        {
            if (!IsOpen || !built || !face.gameObject.activeSelf) return;
            float dt = Time.deltaTime;
            frameNo++;
            bool hold = hoverBtn >= 0 || hoverPiece >= 0 || mode != Mode.Shelf || busy;
            follow.distance = distance; follow.below = below;
            follow.Tick(transform, Eye, hold, dt);

            float intro = openT >= 0f ? Time.time - openT : 0f;
            if (!closing)
            {
                foreach (var p in pieces)
                {
                    if (p == inspected || p.pop < 0f) continue;
                    float delay = 0.15f + p.col * 0.07f + p.step * 0.05f;
                    p.pop = Mathf.Clamp01((intro - delay) / 0.35f);
                    float s = p.pop < 1f ? Back(p.pop) : 1f;
                    p.holder.localScale = Vector3.one * s;
                }
                face.localPosition = new Vector3(0f, -0.06f * (1f - Smooth(Mathf.Clamp01(intro / 0.5f))), 0f);
            }

            TickFigures(dt);
            if (!closing) HandleInput(dt, intro > 1.1f);
            TickButtons(dt);
            TickTurntable(dt);
            TickCount();
            TickOrderStage();
            TickJob();
        }

        void TickFigures(float dt)
        {
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                p.tickAcc += dt;
                if (!p.holder.gameObject.activeSelf) continue;
                if (((frameNo + i) & 1) != 0 && p != inspected) continue;
                if (p.cheerUntil > 0f && Time.time > p.cheerUntil) { p.cheerUntil = 0f; PlayIdle(p); }
                if (p.rig && p.rig.rider) p.rig.rider.Tick(p.tickAcc);
                if (p.rig && p.rig.mount && p.mounted) p.rig.mount.Tick(p.tickAcc);
                p.tickAcc = 0f;
            }
            foreach (var p in pieces)
            {
                if (p == inspected) continue;
                float target = hoverPiece >= 0 && pieces[hoverPiece] == p && mode == Mode.Shelf ? 1f : 0f;
                p.hover = Mathf.MoveTowards(p.hover, target, dt * 6f);
                if (p.pop >= 0f) p.holder.localPosition = p.home + Vector3.up * (0.006f * Smooth(p.hover));
                SetChip(p.name, p.owned && p.step >= 0 ? Smooth(p.hover) : 0f);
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
            int own = 0, total = pieces.Count;   // 已拥有 / 目录里有模型的全部
            foreach (var p in pieces) if (p.owned) own++;
            string s = own + "/" + total;
            if (s == countShown && countNum) return;
            countShown = s;
            if (countNum) Destroy(countNum.gameObject);
            countNum = CampaignArt.Number(face, s, 0.026f, Ivory, false, 0.5f, CampaignArt.QTop, "count");
            countNum.localPosition = new Vector3(0.33f, BoardH - 0.03f, Depth - 0.004f);
        }

        float stageCheck;
        void TickOrderStage()
        {
            if (mode != Mode.Inspect || inspected == null || Time.time < stageCheck) return;
            stageCheck = Time.time + 0.5f;
            var o = PieceStore.OrderOf(inspected.def.id);
            if (o == null) return;
            string k = PieceStore.Stage(o) switch { 2 => "st_shipped", 1 => "st_printing", _ => "st_ordered" };
            if (orderStamp.key != k) { orderStamp.key = k; ApplyChip(orderStamp); Slam(orderStamp); }
        }

        // ================================================================ 输入

        void HandleInput(float dt, bool live)
        {
            CurrentAimWorld = null; CurrentAimHand = -1; CurrentAimLocked = false;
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

            int hb = -1, hp = -1; float best = float.MaxValue; Vector3 bestPt = default;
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
                        if (p.pop < 0.9f || !p.owned || p.step < 0 || p == inspected) continue;
                        var c = p.home + new Vector3(0f, 0.045f, 0f);
                        if (RayBox(c, new Vector3(ColW * 0.92f, 0.09f, StepD * 0.94f), ray, out float d, out var pt) && d < best) { best = d; hp = i; hb = -1; bestPt = pt; }
                    }
                if (hb >= 0 || hp >= 0) break;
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

            if (hb >= 0 || hp >= 0)
            {
                CurrentAimWorld = bestPt; CurrentAimHand = mr ? mr.LastPointerHand : -1; CurrentAimLocked = true;
            }
            else if (rays.Count > 0 && RayRect(face, new Rect(-0.42f, 0f, 0.84f, 0.32f), new Ray(rays[0].origin, rays[0].direction), out _, out var fp))
            {
                CurrentAimWorld = fp; CurrentAimHand = mr ? mr.LastPointerHand : -1; CurrentAimLocked = false;
            }

            if (hb < 0 && hp < 0 && debugHover >= 0 && mode == Mode.Shelf) hp = debugHover;
            int key = hb >= 0 ? 1000 + hb : hp;
            if (key != lastHoverKey && key >= 0 && sound) sound.Cue("hover");
            lastHoverKey = key;
            hoverBtn = hb; hoverPiece = hp;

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

            if (tap && live)
            {
                if (hb >= 0) Press(buttons[hb]);
                else if (hp >= 0) TapPiece(pieces[hp]);
            }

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
            if (busy || !p.owned) return;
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
            yield return Fly(p, true, 0.5f);
            PlayCheer(p);
            var src = PieceStore.Source(p.def.id);
            yield return ShowLabel(p, src == PieceSource.Forged ? "st_forged" : src == PieceSource.Order ? "st_order" : "st_starter");
            RefreshOrderUI(false);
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
            PlayIdle(p);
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
            orderSlip.root.localPosition = SlipPos; SetChip(orderSlip, 1f);
            orderStamp.key = PieceStore.Stage(o) switch { 2 => "st_shipped", 1 => "st_printing", _ => "st_ordered" };
            ApplyChip(orderStamp); SetChip(orderStamp, 1f);
            if (slam) Slam(orderStamp);
            string digits = o.no.Length > 6 ? o.no.Substring(2, 4) + "-" + o.no.Substring(6) : o.no;
            if (digits != orderShown || !orderNum)
            {
                ClearOrderNum();
                orderShown = digits;
                orderNum = CampaignArt.Number(plaque, digits, 0.011f, Ink, false, 0.5f, CampaignArt.QCard, "orderNo");
                orderNum.localPosition = SlipPos + new Vector3(0f, 0f, -0.002f);
            }
        }

        void ClearOrderNum() { if (orderNum) Destroy(orderNum.gameObject); orderNum = null; orderShown = null; }

        /// <summary>转台正前下方的展签：名字纸条 + 左边盖一枚来源章（初始自带 / 生成 / 订单）。</summary>
        IEnumerator ShowLabel(Piece p, string stampKey)
        {
            inspectName.key = "name_" + p.def.id; ApplyChip(inspectName);
            inspectName.root.localPosition = NamePos;
            SetChip(inspectName, 1f); Slam(inspectName, 1.15f);
            srcStamp.key = stampKey; ApplyChip(srcStamp);
            srcStamp.root.localPosition = NamePos + new Vector3(-(inspectName.w * 0.5f + srcStamp.w * 0.5f + 0.006f), 0.002f, -0.001f);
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
            var p = pieces.Find(x => x.def.id == job.piece);
            busy = true;
            string id = PieceStore.Receive(job);
            bReceive.visible = false;
            if (p == null || id == null) { if (sound) sound.Cue("deny"); AssignSlots(); busy = false; yield break; }
            yield return Arrive(p, Emerald, "st_forged");
        }

        /// <summary>新棋子到货的整段过程（上传定制 / 手办卡兑换共用）。p 已经入库（存档里有了）。</summary>
        IEnumerator Arrive(Piece p, Color beam, string stampKey)
        {
            mode = Mode.Import; ttSpin = 0f;   // 转台升起（Import / Forge 都会让转台升起，这里只借它）
            ShowButtons(Mode.Forge); bBack.on = false;
            inspected = p; p.pop = -1f; p.flying = false;
            AssignSlots(p);
            yield return new WaitForSeconds(0.35f);
            if (SocketVfxSystem.Instance) SocketVfxSystem.Instance.PlaySummonPillar(turntable.position, beam, 0.55f, 1.3f);
            if (sound) sound.Cue("boom");
            yield return new WaitForSeconds(0.25f);
            p.holder.gameObject.SetActive(true);
            p.holder.localPosition = new Vector3(0f, TTy, TTz);
            p.holder.localRotation = Quaternion.Euler(0f, 180f + ttSpin, 0f);
            p.holder.localScale = Vector3.zero;
            PlayCheer(p);
            yield return PopTo(p.holder, InspectMul, 0.45f);
            yield return ShowLabel(p, stampKey);
            yield return new WaitForSeconds(1.8f);
            SetChip(srcStamp, 0f); SetChip(inspectName, 0f); SetChip(orderSlip, 0f); ClearOrderNum();
            yield return Fly(p, false, 0.55f);
            p.pop = 1f; inspected = null;
            AssignSlots();
            PlayIdle(p);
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
            orderSlip.root.localPosition = SlipPos; SetChip(orderSlip, 1f); Slam(orderSlip, 1.2f);
            orderNum = CampaignArt.Number(plaque, orderShown, 0.011f, Ink, false, 0.5f, CampaignArt.QCard, "orderNo");
            orderNum.localPosition = SlipPos + new Vector3(0f, 0f, -0.002f);
            if (sound) sound.Cue("select");
            yield return new WaitForSeconds(0.5f);
            var res = PieceStore.Redeem(card, out string id);
            var p = id != null ? pieces.Find(x => x.def.id == id) : null;
            if (res != PieceStore.RedeemResult.Ok || p == null)
            {
                // 一卡一次：这张卡兑换过了 → 纸条上盖“已兑换”，可以返回
                orderStamp.key = "st_redeemed"; ApplyChip(orderStamp);
                orderStamp.root.localPosition = SlipPos + new Vector3(0.004f, 0.004f, -0.004f);
                SetChip(orderStamp, 1f); Slam(orderStamp);
                if (sound) sound.Cue("deny");
                if (p == null && res == PieceStore.RedeemResult.Ok) AssignSlots();
                bBack.on = true;
                busy = false;
                yield break;
            }
            if (sound) sound.Cue("stamp");
            yield return new WaitForSeconds(0.4f);
            scanFrame.gameObject.SetActive(false);
            yield return Arrive(p, Gold, "st_order");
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
            if (instant) foreach (var b in buttons) b.show = 0f;
        }

        void TickButtons(float dt)
        {
            for (int i = 0; i < buttons.Count; i++)
            {
                var b = buttons[i];
                float intro = openT >= 0f ? Time.time - openT : 0f;
                bool topBar = b == bBack || b == bForge || b == bImport;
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
            var b = new Btn { chip = MakeChip(parent, key, h, pos, tilt), act = act, rest = pos };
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

        void ApplyLang() { foreach (var c in chips) ApplyChip(c); LayoutJob(); countShown = null; }

        Texture2D Tex(string key)
        {
            string full = "Pieces/ui/" + key + (key.StartsWith("photo_") ? "" : Loc.Current == Loc.Lang.Zh ? "_zh" : "_en");   // 照片不分语言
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
        static Mesh ChamferBox(Vector3 size, float c)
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
        static Mesh Lathe(Vector2[] prof, int seg)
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
        public void DebugHover(string id) => debugHover = id == null ? -1 : pieces.FindIndex(x => x.def.id == id);
        public void DebugTap(string id) { var p = pieces.Find(x => x.def.id == id); if (p != null) TapPiece(p); }
        public void DebugPress(string key) { var b = buttons.Find(x => x.chip.key == key); if (b != null) Press(b); }

        [ContextMenu("重置棋子库演示存档")]
        void ResetDemo()
        {
            PieceStore.ResetDemo();
            AssignSlots();
            foreach (var p in pieces) { SetChip(p.newStamp, 0f); PlayIdle(p); }
        }
    }
}
