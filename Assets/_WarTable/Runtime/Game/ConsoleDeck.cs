using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using WarTable.Command;
using WarTable.Sim;
using WarTable.XR;
using WarTable;

namespace WarTable.Game
{
    /// <summary>
    /// 纯正欧美奇幻石木镶金三联实体战略台：
    ///   · 正中：布阵前为【就位 / 开战】鎏金宝座；MOBA 开战后原地升华为【100 功王牌天剑圣晶】，支持食指秒放或捏起拖至沙盘精确落剑；
    ///   · 左侧：最左端保留【1:1 亲临战阵】开关（`Deck/LeftPod/ModeCap`），紧邻 4 座【主力军团微缩棋座】（攻城 / 远程 / 奇兵 / 枪阵），
    ///           支持拍选单个军团再点地调遣，或直接捏起棋座拖向沙盘松手派兵，布阵期与战斗期均实用；旧版 5 时代换肤小人只在非 MOBA 战役时显示；
    ///   · 右侧：MOBA 全时段（含布阵期与战斗期）统一显示【星门造兵台（花军费，攻城 / 枪阵 / 奇兵） + 西/东路切换钮】，支持拍下秒降或捏起拖至任意落点。
    /// </summary>
    public class ConsoleDeck : MonoBehaviour
    {
        public WarGame game;
        public MRInput mr;
        public Transform editorEye;
        public Camera editorCam;

        [Header("模型（GameSetup 填；奇幻石木底座会自动遮盖或重绘工业纹理）")]
        public GameObject podCenter;
        public GameObject podLeft, podRight, capPrefab, pedestalPrefab, leverPrefab, platePrefab;
        public Material metal, glow, labelMat, plateMat, mapMat, pinMat;
        [Tooltip("各部件自己的材质；空项用奇幻石木鎏金或 glow")] public Material podCenterMat, podLeftMat, podRightMat, capMat, switchMat, pedestalMat, ringMat;

        /// <summary>一块字的贴图：a 颜色、n 法线、m 金属度 + 光滑度。</summary>
        [System.Serializable] public class Lab { public Texture2D a, n, m; public static implicit operator bool(Lab l) => l != null && l.a; }
        [Header("字（贴图，中 / 英）")]
        public Lab readyZh;
        public Lab readyEn, fightZh, fightEn, immerseZh, immerseEn, tableZh, tableEn;
        public Lab[] eraZh = new Lab[Settings.Eras], eraEn = new Lab[Settings.Eras];
        [Tooltip("常规军令按钮贴图（非 MOBA 模式备用）")] public Lab[] orderCap = new Lab[3];
        public Lab[] orderZh = new Lab[3], orderEn = new Lab[3];
        [Tooltip("各风格的战场俯视图（放大模式的小战场图）")] public Texture2D[] maps = new Texture2D[Settings.Eras];
        [Tooltip("各风格台座上站的兵种")] public string[] eraTroops = { "kd_guard", "kd_guard", "kd_guard", "kd_guard", "kd_hammer" };

        public enum Main { None, Ready, Fight }
        /// <summary>大按钮现在是什么（WarGame 每帧设）。</summary>
        [System.NonSerialized] public Main main;
        /// <summary>风格小人 / 放大开关 / 战斗指挥按钮现在能不能按。</summary>
        [System.NonSerialized] public bool eraLive, modeLive, orderLive;
        /// <summary>战役模式下隐藏五个不可切换的风格小人；刚开战未下令时给军令按钮加呼吸光引导。</summary>
        [System.NonSerialized] public bool hideEras, nudgeOrders;
        /// <summary>整排显示。</summary>
        [System.NonSerialized] public bool show;
        /// <summary>MOBA 模式开关：启用左侧 4 主力军团棋座 + 正中天剑 + 右侧全时段 35 功援军星门台。</summary>
        [System.NonSerialized] public bool mobaMode;

        public event System.Action OnReady, OnFight, OnMode, OnViewHeight;
        public event System.Action<int> OnEra, OnOrder;
        /// <summary>在小战场图上点了一处（模拟层坐标，码）。</summary>
        public event System.Action<double, double> OnMapPick;
        /// <summary>MOBA 实体战略台：自主造兵(kind, lane) / 释放天剑 / 切换分路 / 拍选军团 / 捏拖直派 / 升本科技 / 切三态姿态。</summary>
        public event System.Action<string, int> OnMobaSummon;
        public event System.Action<double?, double?> OnMobaUltimate;
        public event System.Action OnMobaToggleLane;
        public event System.Action<string> OnMobaSelectSquad;
        public event System.Action<string, double, double> OnMobaOrderSquadToPoint;
        public event System.Action OnMobaUpgradeTech;
        public event System.Action OnMobaCycleStance;

        /// <summary>大按钮帽顶的位置（教学的手从这里按下去）。</summary>
        public Vector3 MainTop => mainCap ? mainCap.position : transform.position;
        /// <summary>指挥台正中原点（用于防穿模位置校验）。</summary>
        public Vector3 DeckOrigin => frame.origin;
        /// <summary>亲临 2.0：登城 4m / 贴地 1.7m 视角切换按钮位置与小战场图中心。</summary>
        public Vector3 ViewHeightTop => viewCap ? viewCap.position : frame.origin;
        public Vector3 MapCenterWorld => mapT ? mapT.position : frame.origin;
        /// <summary>MOBA 王牌天剑大钮帽顶位置。</summary>
        public Vector3 UltButtonTop => mainCap ? mainCap.position : frame.origin;
        /// <summary>轻 RTS 科技升本按钮帽顶位置。</summary>
        public Vector3 TechButtonTop => mobaTechCap ? mobaTechCap.position : frame.origin;
        /// <summary>轻 RTS 三态姿态切换按钮帽顶位置。</summary>
        public Vector3 StanceButtonTop => mobaStanceCap ? mobaStanceCap.position : frame.origin;
        /// <summary>MOBA 右侧 4 造兵按钮帽顶位置（0=步锤, 1=枪戟, 2=奇兵, 3=弓弩）。</summary>
        public Vector3 MobaCardTop(int idx)
        {
            if (idx == 3) return mobaLaneCap ? mobaLaneCap.position : frame.origin;
            if (idx >= 0 && idx < 3 && orderCapT[idx]) return orderCapT[idx].position;
            return frame.origin;
        }
        /// <summary>MOBA 左侧 4 支主力军团快捷棋座帽顶位置（0=攻城, 1=远程, 2=奇兵, 3=枪阵），供教学 3D 手导引。</summary>
        public Vector3 SquadCardTop(int idx) => (idx >= 0 && idx < 4 && squadCapT[idx]) ? squadCapT[idx].position : frame.origin;
        /// <summary>第 i 个时代小人头顶的按压点（MOBA 布阵期左台前排“转换战场”），供头显试玩的虚拟手指去点。</summary>
        public Vector3 EraTop(int i) => (i >= 0 && i < Settings.Eras && eraBtn[i] != null && eraBtn[i].t) ? eraBtn[i].t.position : frame.origin;
        /// <summary>第 i 个时代铭牌（小人前面那块“中古 / 哥特 …”）的按压点。</summary>
        public Vector3 EraTagTop(int i) => (i >= 0 && i < Settings.Eras && eraTagHit[i]) ? eraTagHit[i].position : frame.origin;
        /// <summary>第 i 个军令按钮帽顶的位置。</summary>
        public Vector3 OrderTop(int i) => orderCapT[i] ? orderCapT[i].position : transform.position;
        // 旧的令牌架兼容性空壳
        public bool Placed => false;
        public (Vector3 pos, Quaternion rot) Slot(int i, float spacing) => (transform.position, Quaternion.identity);
        /// <summary>有手悬在指挥台的按钮上或正在拖放：这一捏归指挥台，不交给战场。</summary>
        public bool Captures { get; private set; }
        /// <summary>鼠标或手部悬停在 MOBA 战略台按钮上时的一句话兵种克制与操作说明。</summary>
        string hoverTip = "";
        public string HoverTipText { get => KeyHint.Strip(hoverTip); private set => hoverTip = value; }
        /// <summary>方案 A 拖放瞄准对外实时状态。</summary>
        public bool DraggingAction => dragKind != null;
        public bool Dragging => dragKind != null;
        public string DragKind => dragKind;
        public bool DragHasDrop => dragDropSim.HasValue;
        public P2 DragDropSim => dragDropSim ?? default;
        public int DragDropLane => dragDropSim.HasValue ? (dragDropSim.Value.x >= 0 ? -1 : 1) : (game ? game.PreferredSummonLane : -1);
        /// <summary>悬停或切换右台援军路时向外暴露目标分路（-1 西 / +1 东 / 0 无），供沙盘亮出空降圈。</summary>
        public int HoverPreviewLane { get; private set; }
        /// <summary>当玩家视线或射线远距悬停在指挥台任意 3D 按钮上时暴露世界位置与手编号，供 FingerCue 高亮提示焦点。</summary>
        public Vector3? ActiveRayHitWorld { get; private set; }
        public int ActiveRayHand { get; private set; } = -1;
        /// <summary>当前帧远距视线/指针是否全局唯一锁定了指挥台某个按钮。</summary>
        public bool HasRemoteFocus => remoteWinner != RemoteSlot.None;
        /// <summary>测试用：远距焦点当前锁在哪个时代（0..4），没锁时代 = -1。</summary>
        public int RemoteEra => remoteWinner >= RemoteSlot.Era0 && remoteWinner <= RemoteSlot.Era4 ? remoteWinner - RemoteSlot.Era0 : -1;
        /// <summary>当视线/手柄射线扫过指挥台面板但未锁中按钮时，给出面板交点供常驻柔光光标显示。</summary>
        public Vector3? DeckPlaneAimWorld => lastDeckPlaneWorld;
        /// <summary>当前帧控制台是否已消费本帧 PinchDown，防止战局重复触发。</summary>
        public bool PinchConsumedThisFrame { get; private set; }
        float lanePreviewUntil;

        /// <summary>同帧即时检测桌面鼠标是否悬停在任一可见 3D 指挥台按钮上，消除 Update 先于 LateUpdate 的 1 帧竞态。</summary>
        public bool IsPointerOverDeck()
        {
            if (mr && mr.Active) return Captures;
            if (!built || !root || !root.gameObject.activeInHierarchy || UnityEngine.InputSystem.Mouse.current == null) return false;
            var cam = FlyCam.View(editorCam ? editorCam : Camera.main);
            if (!cam) return false;
            var ray = cam.ScreenPointToRay(UnityEngine.InputSystem.Mouse.current.position.ReadValue());
            static bool HitCap(Ray r, Transform cap, float rad)
                => cap && cap.gameObject.activeInHierarchy && Vector3.Cross(r.direction, cap.position - r.origin).magnitude < rad;

            if (HitCap(ray, mainCap, MainR * 1.48f)) return true;
            if (HitCap(ray, viewCap, ModeR * 1.48f)) return true;
            if (HitCap(ray, mobaStanceCap, 0.019f * 1.48f)) return true;
            if (HitCap(ray, mobaTechCap, 0.019f * 1.48f)) return true;
            if (HitCap(ray, mobaLaneCap, OrderR * 1.48f)) return true;
            for (int i = 0; i < 3; i++)
                if (HitCap(ray, orderCapT[i], OrderR * 1.48f)) return true;
            for (int i = 0; i < 4; i++)
                if (HitCap(ray, squadCapT[i], 0.022f * 1.48f)) return true;
            return false;
        }

        // 元件尺寸（米）
        const float MainR = 0.036f, EraR = 0.015f, EraStep = 0.04f, ModeR = 0.019f, OrderR = 0.021f, OrderStep = 0.052f, OrderX0 = 0.036f;
        const float PedScale = 0.72f, FigScale = 1.5f, FigTop = 0.031f;
        const float LeftX = 0.175f, RightX = 0.145f;
        const float LeftShellCenterX = -0.084f, RightShellCenterX = 0.114f;
        // 非 MOBA 手动战斗期 3 枚军令钮（冲锋/坚守/撤退）居中排布在右台底座中心，告别右侧大段空白秃板
        const float ClassicOrderStep = 0.062f, ClassicOrderX0 = RightShellCenterX - ClassicOrderStep;
        const float MobaAuxOffsetX = 0.066f;
        // MOBA 布阵期：左台前缘一条 5 时代风格转换横排（居中于 LeftShellCenterX，前移至 z=-0.044f 让出军团图标圆盘免得压模）
        const float EraMobaX0 = LeftShellCenterX - 2f * 0.038f, EraMobaStep = 0.038f, EraMobaZ = -0.044f;
        // 桌面隐藏 1:1 键时 4 座军团钮与右翼 4 枚征兵钮呈世界坐标严格镜像对称；XR 启用 ModeCap 时 5 钮等距居中于左翼石台内
        static readonly float[] SquadXsDesktop = { -0.162f, -0.110f, -0.058f, -0.006f };
        static readonly float[] SquadXsXr = { -0.132f, -0.084f, -0.036f, 0.012f };
        const float MobaModeX = -0.180f;
        float[] CurrentSquadXs => (mr && mr.Active) ? SquadXsXr : SquadXsDesktop;
        const float LipY = -0.0118f, LipZ = -0.046f, LipTilt = 53f;
        const float FollowDist = 0.50f, FollowDrop = 0.36f, FollowMove = 0.45f, FollowTurn = 70f, FloatTilt = 22f;
        const float FollowDistImm = 0.52f, FollowDropImm = 0.44f, FloatTiltImm = 26f, ImmDeckScale = 0.82f;
        const float MapW = 0.22f, MapH = MapW * BoardMap.HalfZ / BoardMap.HalfX, MapTilt = 50f, MapTiltImm = 38f;

        Transform root, mainPod, mainCap, leftPod, leftShell, rightPod, modeCap, mobaLaneCap, mobaStanceCap, mobaTechCap, mobaStanceBase, mobaTechBase, mapT, pin, dragOrb, ultCrystalSpire, viewCap;
        Renderer mainLabel, modeLabel, mapR, dragOrbR, dragOrbRingR, dragOrbFlareR, mobaLaneIconR, mobaStanceIconR, mobaTechIconR, ultCrystalR, modeIconR, viewIconR;
        Renderer[] ultCrystalRs, viewCapR;
        LineRenderer dragBeam;
        Mesh dragCrystalMesh;
        Material dragFlareMat;
        Texture2D dragFlareTex;
        readonly Transform[] eraPed = new Transform[Settings.Eras], eraFig = new Transform[Settings.Eras], orderCapT = new Transform[3];
        readonly Renderer[] eraLabel = new Renderer[Settings.Eras], orderLabel = new Renderer[3], orderIcon = new Renderer[3];
        readonly FigureRig[] eraRig = new FigureRig[Settings.Eras];
        readonly Renderer[][] eraRends = new Renderer[Settings.Eras][], pedRends = new Renderer[Settings.Eras][], orderRends = new Renderer[3][];
        Renderer[] mainCapR, modeCapR, mobaLaneR, mobaStanceR, mobaTechR;

        // MOBA 左侧 4 座主力军团纹章托盘棋座（0=攻城, 1=远程, 2=奇兵, 3=枪阵；清爽纯图标圆盘，不放立柱兵模）
        readonly Transform[] squadPed = new Transform[4], squadCapT = new Transform[4];
        readonly Renderer[] squadEmblem = new Renderer[4];
        readonly Renderer[][] squadRends = new Renderer[4][];
        readonly float[] squadPress = new float[4], squadFlash = { -9f, -9f, -9f, -9f };
        static readonly string[] SquadGroups = { Groups.Inf, Groups.Arch, Groups.Cav, Groups.Ha };
        static readonly string[] SquadTroopIds = { "kd_hammer", "kd_archer", "kd_knight", "kd_halberdier" };
        static readonly string[] SquadReviveKinds = { "siege", "archer", "raid", "spear" };
        static readonly int[] SquadEmblemIds = { 0, 4, 2, 1 }; // 0=攻城战锤, 4=远程长弓, 2=奇兵翼剑, 1=双戟枪阵
        static Texture2D[] mobaEmblems;
        static Material emblemUnlitMat;
        static readonly Color[] SquadCols =
        {
            new(0.76f, 0.44f, 0.16f), // 攻城琥珀铜金
            new(0.18f, 0.56f, 0.34f), // 远程松石翡翠
            new(0.74f, 0.23f, 0.19f), // 奇兵红玛瑙
            new(0.20f, 0.47f, 0.78f), // 枪阵皇家蓝
        };

        // 奇幻石木镶金 + 宝石珐琅共用资产（GPU Instancing）
        Material matStone, matWood, matGold, matSteel, matCrystal, matEnamel;
        Texture2D medallionTex, badgeBgTex, badgeBorderTex;
        static Sprite badgeBgSprite, badgeBorderSprite;
        Mesh ornateRimMesh, domedCapMesh, hexRimMesh, hexCapMesh, hexStoneBaseMesh;

        readonly PokeButton mainBtn = new(), modeBtn = new(), viewBtn = new();
        readonly PokeButton[] eraBtn = new PokeButton[Settings.Eras], orderBtn = new PokeButton[3];
        readonly float[] eraPop = new float[Settings.Eras], orderPress = new float[3], orderFlash = { -9f, -9f, -9f };
        readonly List<Renderer> dots = new();
        MaterialPropertyBlock mpb;
        bool built, mapTouchWas;
        float mainShownT = -1f, mainPress, modePress, viewPress, mapAwayT = 9f, mapPickT = -9f;
        Main mainWas;
        Vector3 followPos; Vector3 followFwd = Vector3.forward; bool followSet;
        int hoverWas = -99;
        float pickT = -9f; int pickEra = -1;
        // 左台前缘「转换战场」时代小人（MOBA 布阵期可用）：换时代 = 换一整套兵种与布景，所以只在布阵期亮，开战后收起
        readonly float[] eraMobaPress = new float[Settings.Eras];
        // 前排小人在军团棋座和玩家之间，手伸去点棋座时容易擦到 → 手指直接戳要连点两下（3 秒内）才换；手柄 / 射线 / 捏合一下就换
        int eraArm = -1; float eraArmT = -9f;
        const float EraArmWindow = 6f;   // 第一下点亮“再点确认”后，6 秒内再点同一个时代才换（抬手再按通常要 1~2 秒）
        // 12-10 实机：玩家直接去点小人下面的铭牌（中古 / 哥特 …），原来只有小人头顶能点 → 铭牌也是按钮（同一个时代）
        readonly PokeButton[] eraTagBtn = new PokeButton[Settings.Eras];
        readonly Transform[] eraTagHit = new Transform[Settings.Eras];
        const float EraTagR = 0.016f;   // 铭牌半宽（72 px × 0.00046 ≈ 3.3 cm）；相邻铭牌中心距 3.8 cm，按压圈不重叠
        static readonly string[] EraShortZh = { "中古", "哥特", "现代", "未来", "深空" };
        static readonly string[] EraShortEn = { "MED", "GOTH", "MOD", "FUT", "SPACE" };

        class BadgeCard
        {
            public GameObject root;
            public Image bg, border;
            public Text text;
            public string lastText = "";
            public Color lastBg = Color.clear;
        }
        // 0=天剑/开战(main), 1..3=步锤/枪阵/奇兵, 4=弓弩, 5..8=左4主力军团棋座, 9=1:1亲临开关, 10=三态姿态钮, 11=科技升本钮,
        // 12..16=左台前缘 5 个时代小人名牌（转换战场，仅布阵期）, 17=预留
        readonly BadgeCard[] mobaBadges = new BadgeCard[18];
        BadgeCard leftSectionBadge, rightSectionBadge, viewBadge;
        readonly float[] mobaAway = { 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f, 9f };
        readonly float[] mobaCooldown = { -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f, -9f };
        readonly bool[] mobaTouchWas = new bool[18];
        float mobaLanePress, mobaLaneFlash = -9f, mobaStancePress, mobaStanceFlash = -9f, mobaTechPress, mobaTechFlash = -9f;
        bool ultReadyWas;
        const int MouseDragHand = 2;
        string dragKind;
        int dragHand = -1;
        bool dragByRay;
        readonly Queue<(float t, P2 sim, Vector3 world)> dragDropHist = new();
        Vector3 dragStartPos, dragHandOrigin;
        float dragStartTime;
        Vector2 dragStartMousePos;
        bool dragMoved;
        P2? dragDropSim;
        Vector3 dragDropWorld;

        enum RemoteSlot
        {
            None, Main, Mode, ViewHeight, Stance, Tech, Ult,
            Squad0, Squad1, Squad2, Squad3,
            Summon0, Summon1, Summon2, Summon3,
            Era0, Era1, Era2, Era3, Era4,
            Order0, Order1, Order2
        }
        RemoteSlot remoteWinner, prevRemoteWinner;
        int remoteEvalFrame = -1;
        float modeGazeDwell, remoteHoldUntil;
        Vector3? lastDeckPlaneWorld;
        readonly List<Ray> remoteRays = new(4);
        static readonly string[] SummonKinds = { "siege", "spear", "raid", "archer" };
        static readonly int[] RightEmblemIds = { 0, 1, 2, 4 };
        static readonly Color[] OrderCol = { new(0.82f, 0.15f, 0.09f), new(0.14f, 0.42f, 0.86f), new(0.9f, 0.58f, 0.1f) };
        static readonly Color[] MobaCol = { new(0.76f, 0.42f, 0.16f), new(0.20f, 0.48f, 0.78f), new(0.74f, 0.24f, 0.20f), new(0.18f, 0.58f, 0.36f) };

        // 12-08 战锤写实（BoardLook.Grim）：控制台去掉红绿蓝橙糖果圆帽 → 黑曜石 / 炮铜印座，功能色只留在低饱和金属色环与微光徽记上
        static readonly Color GrimObsidian = new(0.085f, 0.085f, 0.095f), GrimGunmetal = new(0.28f, 0.29f, 0.31f), GrimBronze = new(0.50f, 0.38f, 0.20f);
        static readonly Color GrimBadgeIron = new(0.05f, 0.046f, 0.042f), GrimAgedGold = new(0.60f, 0.48f, 0.27f), GrimParchment = new(0.91f, 0.86f, 0.73f);
        /// <summary>功能色 → 低饱和金属色（帝国深蓝 / 青铜金 / 血铁红 / 铜绿），压一半饱和度、略压暗。</summary>
        static Color GrimTone(Color c)
        {
            float l = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
            var d = Color.Lerp(new Color(l, l, l), c, 0.5f) * 0.82f; d.a = c.a; return d;
        }
        static readonly int ColorId = Shader.PropertyToID("_BaseColor"), EmisId = Shader.PropertyToID("_EmissionColor"), MapId = Shader.PropertyToID("_BaseMap"),
                            MainTexId = Shader.PropertyToID("_MainTex"), LegacyColorId = Shader.PropertyToID("_Color"),
                            BumpId = Shader.PropertyToID("_BumpMap"), MaskId = Shader.PropertyToID("_MetallicGlossMap");

        Transform Eye
        {
            get
            {
                if (mr && mr.Active && mr.cam) return mr.cam.transform;
                if (FlyCam.On && FlyCam.Cam) return FlyCam.Cam.transform;
                return editorEye;
            }
        }
        bool Immersive => game.tray && game.tray.Immersive;
        bool RoomTable => game.tray && game.tray.RoomTable;
        bool FloatingDeck => Immersive || RoomTable;

        // ------------------------------------------------------------ 搭建

        Transform Node(string name, Transform parent)
        {
            var g = new GameObject(name).transform; g.SetParent(parent, false); return g;
        }

        Transform Part(string name, Transform parent, GameObject prefab, float d, float h, Material m, float scale = 1f)
        {
            var n = Node(name, parent);
            if (prefab)
            {
                var o = Instantiate(prefab, n, false); o.name = "Model";
                o.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * o.transform.localRotation;
                o.transform.localScale *= scale;
                foreach (var r in o.GetComponentsInChildren<Renderer>())
                {
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    r.sharedMaterial = r.name.StartsWith("Glow") && ringMat ? ringMat : m;
                }
            }
            else
            {
                var c = GameObject.CreatePrimitive(PrimitiveType.Cylinder); Destroy(c.GetComponent<Collider>());
                c.name = "Stub"; c.transform.SetParent(n, false);
                c.transform.localScale = new Vector3(d, h * 0.5f, d); c.transform.localPosition = new Vector3(0f, -h * 0.5f, 0f);
                var r = c.GetComponent<Renderer>(); if (m) r.sharedMaterial = m;
                r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            }
            return n;
        }

        Renderer Label(string name, Transform parent, float size, float lift)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(q.GetComponent<Collider>());
            q.name = name; q.transform.SetParent(parent, false);
            q.transform.localPosition = new Vector3(0f, lift, 0f);
            q.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            q.transform.localScale = new Vector3(size, size, 1f);
            var r = q.GetComponent<Renderer>(); if (labelMat) r.sharedMaterial = labelMat;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            return r;
        }

        Renderer Plate(string name, Transform parent, Vector3 at)
        {
            if (!platePrefab || !plateMat)
            {
                var q = Label(name, parent, 0.034f, 0f); q.transform.localPosition = at; q.transform.localRotation = Quaternion.Euler(LipTilt, 0f, 0f);
                return q;
            }
            var n = Node(name, parent); n.localPosition = at; n.localRotation = Quaternion.Euler(LipTilt - 90f, 0f, 0f);
            var o = Instantiate(platePrefab, n, false); o.name = "Model";
            o.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * o.transform.localRotation;
            var r = o.GetComponentInChildren<Renderer>(); r.sharedMaterial = plateMat;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            return r;
        }

        void SetLab(Renderer r, Lab lab, Color col)
        {
            r.GetPropertyBlock(mpb);
            mpb.SetTexture(MapId, lab.a); if (lab.n) mpb.SetTexture(BumpId, lab.n); if (lab.m) mpb.SetTexture(MaskId, lab.m);
            mpb.SetColor(ColorId, col);
            r.SetPropertyBlock(mpb);
        }

        Renderer Flat(string name, Transform parent, Material m)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(q.GetComponent<Collider>());
            q.name = name; q.transform.SetParent(parent, false);
            var r = q.GetComponent<Renderer>(); if (m) r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            return r;
        }

        void EnsureFantasyMaterials()
        {
            if (matStone) return;
            var sh = Shader.Find("WarTable/StylizedMini") ?? Shader.Find("WarTable/MiniLit") ?? Shader.Find("Universal Render Pipeline/Lit");
            Material MakeM(string n, Color col, Color shadow, Color rim, float gloss)
            {
                var m = new Material(sh) { name = n, enableInstancing = true };
                if (m.HasProperty(ColorId)) m.SetColor(ColorId, col);
                if (m.HasProperty("_ShadowColor")) m.SetColor("_ShadowColor", shadow);
                if (m.HasProperty("_RimColor")) m.SetColor("_RimColor", rim);
                if (m.HasProperty("_RimStrength")) m.SetFloat("_RimStrength", 0.35f);
                if (m.HasProperty("_Gloss")) m.SetFloat("_Gloss", gloss);
                if (m.HasProperty("_Ambient")) m.SetFloat("_Ambient", 0.65f);
                return m;
            }
            if (BoardLook.Grim)
            {
                // 12-08 战锤写实：风化黑曜石座 + 做旧发黑铸铁 + 哑光暗青铜饰边 + 炮铜钢件（不要亮金、不要糖果宝石）
                matStone = MakeM("M_DeckStone", GrimObsidian, new Color(0.03f, 0.03f, 0.035f), new Color(0.40f, 0.42f, 0.46f), 0.30f);
                matWood = MakeM("M_DeckOak", new Color(0.12f, 0.11f, 0.10f), new Color(0.04f, 0.035f, 0.03f), new Color(0.40f, 0.38f, 0.36f), 0.36f);
                matGold = MakeM("M_DeckGilt", GrimBronze, new Color(0.10f, 0.07f, 0.04f), new Color(0.62f, 0.52f, 0.36f), 0.46f);
                matSteel = MakeM("M_DeckSteel", GrimGunmetal, new Color(0.06f, 0.06f, 0.07f), new Color(0.60f, 0.63f, 0.68f), 0.50f);
                matCrystal = MakeM("M_DeckCrystal", new Color(0.16f, 0.19f, 0.24f), new Color(0.04f, 0.05f, 0.07f), new Color(0.50f, 0.56f, 0.64f), 0.55f);
                foreach (var gm in new[] { matStone, matWood, matGold, matSteel, matCrystal })
                {
                    if (gm.HasProperty("_RimStrength")) gm.SetFloat("_RimStrength", 0.18f);
                    if (gm.HasProperty("_Ambient")) gm.SetFloat("_Ambient", 0.5f);
                }
                if (matStone.HasProperty("_MetalBoost")) matStone.SetFloat("_MetalBoost", 0.3f);
                if (matWood.HasProperty("_MetalBoost")) matWood.SetFloat("_MetalBoost", 0.9f);
                if (matGold.HasProperty("_MetalBoost")) matGold.SetFloat("_MetalBoost", 1.5f);
                if (matSteel.HasProperty("_MetalBoost")) matSteel.SetFloat("_MetalBoost", 1.2f);
            }
            else
            {
                matStone = MakeM("M_DeckStone", new Color(0.19f, 0.21f, 0.27f), new Color(0.09f, 0.11f, 0.16f), new Color(0.55f, 0.65f, 0.80f), 0.24f);
                matWood = MakeM("M_DeckOak", new Color(0.34f, 0.21f, 0.12f), new Color(0.16f, 0.09f, 0.05f), new Color(0.75f, 0.56f, 0.36f), 0.30f);
                matGold = MakeM("M_DeckGilt", new Color(0.68f, 0.53f, 0.24f), new Color(0.25f, 0.17f, 0.06f), new Color(0.94f, 0.82f, 0.50f), 0.56f);
                matSteel = MakeM("M_DeckSteel", new Color(0.46f, 0.52f, 0.62f), new Color(0.18f, 0.22f, 0.30f), new Color(0.76f, 0.86f, 0.98f), 0.52f);
                matCrystal = MakeM("M_DeckCrystal", new Color(0.28f, 0.54f, 0.84f), new Color(0.10f, 0.20f, 0.40f), new Color(0.80f, 0.96f, 1.0f), 0.68f);
            }

            medallionTex = BuildEnamelMedallionTex(256);
            matEnamel = MakeM("M_DeckEnamel", Color.white, BoardLook.Grim ? new Color(0.04f, 0.04f, 0.045f) : new Color(0.12f, 0.14f, 0.22f),
                BoardLook.Grim ? new Color(0.52f, 0.55f, 0.60f) : new Color(0.88f, 0.94f, 1.0f), BoardLook.Grim ? 0.6f : 0.78f);
            if (matEnamel.HasProperty(MapId)) matEnamel.SetTexture(MapId, medallionTex);
            if (matEnamel.HasProperty("_GlossSize")) matEnamel.SetFloat("_GlossSize", 44f);
            if (matEnamel.HasProperty("_DryBrushStrength")) matEnamel.SetFloat("_DryBrushStrength", 0.30f);
            if (matEnamel.HasProperty("_RimStrength")) matEnamel.SetFloat("_RimStrength", BoardLook.Grim ? 0.22f : 0.52f);
            if (BoardLook.Grim && matEnamel.HasProperty("_DryBrushStrength")) matEnamel.SetFloat("_DryBrushStrength", 0.12f);

            ornateRimMesh = BuildOrnateBevelRimMesh(32, 0.82f, 1.02f, 0.82f);
            domedCapMesh = BuildDomedMedallionMesh(32, 0.84f, 0.30f);
            hexRimMesh = BuildOrnateBevelRimMesh(6, 0.83f, 1.03f, 0.82f);
            hexCapMesh = BuildDomedMedallionMesh(6, 0.85f, 0.28f);
            hexStoneBaseMesh = BuildOrnateBevelRimMesh(6, 0.05f, 1.18f, 0.65f);

            if (!badgeBgSprite)
            {
                badgeBgTex = BuildBadgeBgTex(256, 96);
                badgeBorderTex = BuildBadgeBorderTex(256, 96);
                badgeBgSprite = Sprite.Create(badgeBgTex, new Rect(0, 0, 256, 96), new Vector2(0.5f, 0.5f), 100f);
                badgeBorderSprite = Sprite.Create(badgeBorderTex, new Rect(0, 0, 256, 96), new Vector2(0.5f, 0.5f), 100f);
            }
        }

        void OnDestroy()
        {
            if (medallionTex) Destroy(medallionTex);
            if (badgeBgTex) Destroy(badgeBgTex);
            if (badgeBorderTex) Destroy(badgeBorderTex);
            if (dragFlareTex) Destroy(dragFlareTex);
            if (dragFlareMat) Destroy(dragFlareMat);
            if (dragCrystalMesh) Destroy(dragCrystalMesh);
            if (ornateRimMesh) Destroy(ornateRimMesh);
            if (domedCapMesh) Destroy(domedCapMesh);
            if (hexRimMesh) Destroy(hexRimMesh);
            if (hexCapMesh) Destroy(hexCapMesh);
            if (hexStoneBaseMesh) Destroy(hexStoneBaseMesh);
        }

        static void SuppressOldCapRenderers(Transform cap)
        {
            if (!cap) return;
            foreach (var r in cap.GetComponentsInChildren<Renderer>(true))
                r.enabled = false;
        }

        Renderer[] BuildOrnateCapVisual(Transform cap, float radius, float height, bool hex)
        {
            SuppressOldCapRenderers(cap);
            var list = new List<Renderer>(4);

            Renderer AddCustom(string mName, Mesh mesh, Material mat, Vector3 lp, Vector3 ls, bool includeInTint)
            {
                var go = new GameObject(mName);
                go.transform.SetParent(cap, false);
                go.transform.localPosition = lp;
                go.transform.localScale = ls;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                if (includeInTint) list.Add(mr);
                return mr;
            }

            if (hex)
            {
                AddCustom("HexStoneSocket", hexStoneBaseMesh, matStone, new Vector3(0f, -height * 0.55f, 0f), new Vector3(radius * 1.06f, height * 0.62f, radius * 1.06f), true);
                AddCustom("GoldCrownRim", hexRimMesh, matGold, new Vector3(0f, -height * 0.35f, 0f), new Vector3(radius, height * 0.72f, radius), true);
                AddCustom("GemCap", hexCapMesh, matEnamel, new Vector3(0f, 0.0005f, 0f), new Vector3(radius, height * 0.90f, radius), true);
            }
            else
            {
                AddCustom("StoneSocket", ornateRimMesh, matStone, new Vector3(0f, -height * 0.60f, 0f), new Vector3(radius * 1.06f, height * 0.56f, radius * 1.06f), true);
                AddCustom("GoldCrownRim", ornateRimMesh, matGold, new Vector3(0f, -height * 0.30f, 0f), new Vector3(radius, height * 0.74f, radius), true);
                AddCustom("GemCap", domedCapMesh, matEnamel, new Vector3(0f, 0.0008f, 0f), new Vector3(radius, height * 0.92f, radius), true);
            }
            return list.ToArray();
        }

        static Mesh BuildOrnateBevelRimMesh(int segs, float innerR, float outerR, float height)
        {
            var m = new Mesh { name = "OrnateBevelRim_" + segs };
            var v = new List<Vector3>(segs * 24);
            var n = new List<Vector3>(segs * 24);
            var u = new List<Vector2>(segs * 24);
            var t = new List<int>(segs * 36);

            float bevR = Mathf.Lerp(innerR, outerR, 0.62f);
            Vector2[] profile =
            {
                new(outerR * 1.05f, 0f),
                new(outerR, height * 0.42f),
                new(bevR, height * 0.96f),
                new(innerR, height * 0.68f),
                new(innerR, 0f)
            };

            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 nrm)
            {
                int k = v.Count;
                v.Add(a); v.Add(b); v.Add(c); v.Add(d);
                n.Add(nrm); n.Add(nrm); n.Add(nrm); n.Add(nrm);
                u.Add(new Vector2(0, 0)); u.Add(new Vector2(1, 0)); u.Add(new Vector2(1, 1)); u.Add(new Vector2(0, 1));
                t.Add(k); t.Add(k + 2); t.Add(k + 1);
                t.Add(k); t.Add(k + 3); t.Add(k + 2);
            }

            for (int i = 0; i < segs; i++)
            {
                float a0 = i * (Mathf.PI * 2f / segs);
                float a1 = (i + 1) * (Mathf.PI * 2f / segs);
                float cs0 = Mathf.Cos(a0), sn0 = Mathf.Sin(a0);
                float cs1 = Mathf.Cos(a1), sn1 = Mathf.Sin(a1);
                for (int s = 0; s < profile.Length - 1; s++)
                {
                    Vector3 p00 = new(cs0 * profile[s].x, profile[s].y, sn0 * profile[s].x);
                    Vector3 p10 = new(cs1 * profile[s].x, profile[s].y, sn1 * profile[s].x);
                    Vector3 p11 = new(cs1 * profile[s + 1].x, profile[s + 1].y, sn1 * profile[s + 1].x);
                    Vector3 p01 = new(cs0 * profile[s + 1].x, profile[s + 1].y, sn0 * profile[s + 1].x);
                    Vector3 nrm = Vector3.Cross(p11 - p00, p10 - p00).normalized;
                    if (nrm.sqrMagnitude < 1e-6f) nrm = Vector3.up;
                    Quad(p00, p10, p11, p01, nrm);
                }
            }
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, u); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildDomedMedallionMesh(int segs, float radius, float domeH)
        {
            var m = new Mesh { name = "DomedMedallion_" + segs };
            int rings = 3;
            var verts = new List<Vector3>((rings * segs) + 1);
            var uvs = new List<Vector2>((rings * segs) + 1);
            var tris = new List<int>(segs * (rings * 2 - 1) * 3);

            verts.Add(new Vector3(0f, domeH, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));

            float[] ringR = { 0.42f, 0.78f, 1.0f };
            float[] ringY = { domeH * 0.88f, domeH * 0.48f, -domeH * 0.15f };

            for (int r = 0; r < rings; r++)
            {
                for (int i = 0; i < segs; i++)
                {
                    float a = i * (Mathf.PI * 2f / segs);
                    float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                    verts.Add(new Vector3(cs * radius * ringR[r], ringY[r], sn * radius * ringR[r]));
                    uvs.Add(new Vector2(0.5f + cs * 0.48f * ringR[r], 0.5f + sn * 0.48f * ringR[r]));
                }
            }

            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                tris.Add(0); tris.Add(1 + next); tris.Add(1 + i);
            }
            for (int r = 0; r < rings - 1; r++)
            {
                int row0 = 1 + r * segs;
                int row1 = 1 + (r + 1) * segs;
                for (int i = 0; i < segs; i++)
                {
                    int next = (i + 1) % segs;
                    tris.Add(row0 + i); tris.Add(row0 + next); tris.Add(row1 + next);
                    tris.Add(row0 + i); tris.Add(row1 + next); tris.Add(row1 + i);
                }
            }
            m.SetVertices(verts); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static Texture2D BuildEnamelMedallionTex(int S)
        {
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[S * S];
            for (int y = 0; y < S; y++)
            {
                float v = (y + 0.5f) / S * 2f - 1f;
                for (int x = 0; x < S; x++)
                {
                    float u = (x + 0.5f) / S * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float ang = Mathf.Atan2(v, u);
                    // 宝石内凹明暗釉光 + 12 道极细星盘放射线 + 外沿凹槽影
                    float domeLight = Mathf.Lerp(1.08f, 0.72f, Mathf.Pow(Mathf.Clamp01(r), 1.6f));
                    float groove = Mathf.Exp(-Mathf.Pow((r - 0.84f) * 28f, 2f)) * 0.28f;
                    float subRing = Mathf.Exp(-Mathf.Pow((r - 0.72f) * 42f, 2f)) * 0.14f;
                    float spokes = r > 0.35f && r < 0.84f ? Mathf.Pow(Mathf.Abs(Mathf.Cos(ang * 6f)), 24f) * 0.12f : 0f;
                    float specShift = Mathf.Clamp01(1f - Mathf.Sqrt((u + 0.25f) * (u + 0.25f) + (v - 0.28f) * (v - 0.28f)) * 1.4f) * 0.16f;
                    float val = Mathf.Clamp(domeLight - groove + subRing + spokes + specShift, 0.45f, 1.15f);
                    px[y * S + x] = new Color(val, val, val, 1f);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildBadgeBgTex(int W, int H)
        {
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[W * H];
            float chamfer = 0.20f;
            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H;
                float dy = Mathf.Abs(v - 0.5f) * 2f;
                for (int x = 0; x < W; x++)
                {
                    float u = (x + 0.5f) / W;
                    float dx = Mathf.Abs(u - 0.5f) * 2f;
                    // 八角切角牌框 SDF
                    float corner = (dx - (1f - chamfer)) * (W / (float)H) + (dy - (1f - chamfer * (W / (float)H)));
                    bool outCorner = dx > 1f - chamfer && dy > 1f - chamfer * 1.8f && (dx - (1f - chamfer) + (dy - (1f - chamfer * 1.8f)) * 0.55f) > chamfer * 0.85f;
                    float edgeDist = Mathf.Min(1f - dx, 1f - dy);
                    float cornerD = (1f - dx) * 1.0f + (1f - dy) * 0.55f - 0.26f;
                    float sdf = Mathf.Min(edgeDist, cornerD);
                    float a = Mathf.Clamp01(sdf * 34f);
                    if (a <= 0.01f || outCorner && a <= 0.02f) { px[y * W + x] = Color.clear; continue; }
                    float grad = Mathf.Lerp(0.76f, 1.08f, v);
                    px[y * W + x] = new Color(grad, grad, grad, a);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildBadgeBorderTex(int W, int H)
        {
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[W * H];
            for (int y = 0; y < H; y++)
            {
                float v = (y + 0.5f) / H;
                float dy = Mathf.Abs(v - 0.5f) * 2f;
                for (int x = 0; x < W; x++)
                {
                    float u = (x + 0.5f) / W;
                    float dx = Mathf.Abs(u - 0.5f) * 2f;
                    float edgeDist = Mathf.Min((1f - dx) * (W / (float)H), 1f - dy);
                    float cornerD = ((1f - dx) * 1.0f + (1f - dy) * 0.55f - 0.26f) * 1.5f;
                    float sdf = Mathf.Min(edgeDist, cornerD);
                    if (sdf < 0f) { px[y * W + x] = Color.clear; continue; }
                    float outerRim = Mathf.Clamp01(1f - Mathf.Abs(sdf - 0.036f) * 42f);
                    float innerLine = Mathf.Clamp01(1f - Mathf.Abs(sdf - 0.115f) * 65f) * 0.55f;
                    // 四角极小亮金铆钉
                    float stud = Mathf.Clamp01(1f - Mathf.Abs(sdf - 0.11f) * 40f) * (dx > 0.78f && dy > 0.58f ? 0.9f : 0f);
                    float a = Mathf.Clamp01(Mathf.Max(outerRim, Mathf.Max(innerLine, stud)));
                    float lum = Mathf.Lerp(0.84f, 1.0f, v);
                    px[y * W + x] = a > 0.01f ? new Color(lum, lum * 0.96f, lum * 0.85f, a) : Color.clear;
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static void SuppressIndustrialShell(Transform pod)
        {
            if (!pod) return;
            foreach (var childName in new[] { "Model", "Stub" })
            {
                var t = pod.Find(childName);
                if (!t) continue;
                foreach (var r in t.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            }
        }

        void AddPodPrim(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        Material LoadPodMaterial(string name, string texPath)
        {
            var sh = Shader.Find("WarTable/StylizedMini") ?? Shader.Find("WarTable/MiniLit") ?? Shader.Find("Universal Render Pipeline/Lit");
            var m = new Material(sh) { name = name, enableInstancing = true };
            var tex = Resources.Load<Texture2D>(texPath);
            if (tex && m.HasProperty(MapId)) m.SetTexture(MapId, tex);
            if (m.HasProperty(ColorId)) m.SetColor(ColorId, Color.white);
            if (m.HasProperty("_ShadowColor")) m.SetColor("_ShadowColor", new Color(0.24f, 0.26f, 0.36f));
            if (m.HasProperty("_RimColor")) m.SetColor("_RimColor", new Color(0.85f, 0.78f, 0.56f));
            if (m.HasProperty("_RimStrength")) m.SetFloat("_RimStrength", 0.32f);
            if (m.HasProperty("_Gloss")) m.SetFloat("_Gloss", 0.35f);
            if (m.HasProperty("_Ambient")) m.SetFloat("_Ambient", 0.68f);
            if (BoardLook.Grim)
            {
                // 写实：鎏金底座 → 做旧暗青铜 + 风化黑石（压暗压饱和，金属部分交给 GGX 暗金高光）
                if (m.HasProperty(ColorId)) m.SetColor(ColorId, new Color(0.50f, 0.46f, 0.42f));
                if (m.HasProperty("_Desat")) m.SetFloat("_Desat", 0.5f);
                if (m.HasProperty("_RimStrength")) m.SetFloat("_RimStrength", 0.16f);
                if (m.HasProperty("_RimColor")) m.SetColor("_RimColor", new Color(0.55f, 0.52f, 0.46f));
                if (m.HasProperty("_Ambient")) m.SetFloat("_Ambient", 0.5f);
                if (m.HasProperty("_MetalBoost")) m.SetFloat("_MetalBoost", 1.2f);
            }
            return m;
        }

        /// <summary>构建高精 AI 生成的奇幻苍石 + 暖木 + 古铜鎏金三联底座（顶面严格处于 y=0.002f）。</summary>
        Transform BuildFantasyPodShell(Transform pod, float centerX, float width, float depth, float height, bool isCenter)
        {
            SuppressIndustrialShell(pod);
            var shell = Node("FantasyShell", pod);
            shell.localPosition = new Vector3(centerX, 0.002f, -0.002f);

            string resKey = isCenter ? "Mythic/DeckPod_Center" : "Mythic/DeckPod_Wing";
            var pf = Resources.Load<GameObject>(resKey + "/model");
            if (pf)
            {
                var mat = LoadPodMaterial("M_" + (isCenter ? "PodCenter" : "PodWing"), resKey + "/albedo");
                var go = Instantiate(pf, shell, false);
                go.name = "HighPodMesh";
                go.transform.localPosition = Vector3.zero;
                go.transform.localScale = Vector3.one;
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
                foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
                {
                    r.sharedMaterial = mat;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                return shell;
            }

            // 兜底简易底座
            shell.localPosition = new Vector3(centerX, -height * 0.5f, -0.002f);
            AddPodPrim(shell, "WoodBase", PrimitiveType.Cube, new Vector3(0f, -height * 0.25f, 0f), new Vector3(width, height * 0.55f, depth), matWood);
            AddPodPrim(shell, "StoneDeck", PrimitiveType.Cube, new Vector3(0f, height * 0.18f, 0f), new Vector3(width - 0.008f, height * 0.52f, depth - 0.008f), matStone);
            return shell;
        }

        /// <summary>将按键金属外环覆写为奇幻鎏金材质，去掉黑黄工业感但保留 Glow 自发光渲染。</summary>
        void ApplyFantasyTrimOnButton(Transform cap)
        {
            if (!cap) return;
            foreach (var r in cap.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (!r.name.StartsWith("Glow") && r.sharedMaterial != capMat && r.sharedMaterial != switchMat && r.sharedMaterial != glow)
                    r.sharedMaterial = matGold;
            }
        }

        void Build()
        {
            built = true; mpb = new MaterialPropertyBlock();
            EnsureFantasyMaterials();
            root = Node("Deck", transform);

            // 正中：高精奇幻鎏金八角圣坛底座 + 宝石珐琅主按钮 + 战斗期悬浮微缩圣光巨剑
            mainPod = Part("MainPod", root, podCenter, MainR * 2.9f, 0.02f, matStone);
            BuildFantasyPodShell(mainPod, 0f, 0.114f, 0.104f, 0.022f, isCenter: true);
            mainCap = Part("MainCap", mainPod, capPrefab, MainR * 2f, 0.016f, capMat ? capMat : matCrystal);
            mainCapR = BuildOrnateCapVisual(mainCap, MainR, 0.014f, hex: false);
            mainLabel = Label("MainLabel", mainCap, MainR * 1.6f, 0.0046f);
            mainBtn.t = mainCap; mainBtn.radius = MainR;

            var spireGo = new GameObject("UltCrystalSpire");
            spireGo.transform.SetParent(mainCap, false);
            spireGo.transform.localPosition = new Vector3(0f, 0.022f, 0f);
            var sbPrefab = Resources.Load<GameObject>("Mythic/Skyblade/model");
            var sbAlbedo = Resources.Load<Texture2D>("Mythic/Skyblade/albedo");
            var ultMat = new Material(matGold) { name = "M_DeckMiniSkyblade", enableInstancing = true };
            if (sbAlbedo && ultMat.HasProperty(MapId)) ultMat.SetTexture(MapId, sbAlbedo);
            if (sbPrefab)
            {
                var sw = Instantiate(sbPrefab, spireGo.transform, false);
                sw.name = "MiniSkybladeMesh";
                var bnd = new Bounds(); bool hasB = false;
                foreach (var c in sw.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
                foreach (var mr in sw.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.sharedMaterial = ultMat;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                    if (!hasB) { bnd = mr.bounds; hasB = true; } else bnd.Encapsulate(mr.bounds);
                }
                float hMesh = hasB && bnd.size.y > 1e-4f ? bnd.size.y : 1f;
                float fit = 0.044f / hMesh;
                sw.transform.localScale = Vector3.one * fit;
                sw.transform.localPosition = new Vector3(0f, -0.008f, 0f);
            }
            else
            {
                spireGo.AddComponent<MeshFilter>().sharedMesh = BuildCrystalSpireMesh();
                var mr = spireGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = ultMat;
                mr.shadowCastingMode = ShadowCastingMode.Off; mr.receiveShadows = false;
            }
            ultCrystalRs = spireGo.GetComponentsInChildren<Renderer>(true);
            ultCrystalR = ultCrystalRs.Length > 0 ? ultCrystalRs[0] : null;
            ultCrystalSpire = spireGo.transform;
            spireGo.SetActive(false);

            // 中台对称两侧轻量辅翼：左置三态姿态钮（StanceCap），右置科技升本钮（TechCap）
            emblemUnlitMat ??= BattleHUD.CreateUIMaterial(false);
            mobaStanceBase = Node("StanceWingPad", mainPod);
            mobaStanceBase.localPosition = new Vector3(-MobaAuxOffsetX, 0f, 0f);
            AddPodPrim(mobaStanceBase, "StonePad", PrimitiveType.Cylinder, new Vector3(0f, -0.0045f, 0f), new Vector3(0.046f, 0.0045f, 0.046f), matStone);
            AddPodPrim(mobaStanceBase, "GiltTrim", PrimitiveType.Cylinder, new Vector3(0f, -0.0068f, 0f), new Vector3(0.050f, 0.0022f, 0.050f), matGold);
            mobaStanceCap = Part("StanceCap", mainPod, capPrefab, 0.019f * 2f, 0.012f, capMat ? capMat : matCrystal, 0.019f / MainR);
            mobaStanceCap.localPosition = new Vector3(-MobaAuxOffsetX, 0.0115f, 0f);
            mobaStanceR = BuildOrnateCapVisual(mobaStanceCap, 0.019f, 0.011f, hex: false);
            mobaStanceIconR = Label("MobaStanceIcon", mobaStanceCap, 0.019f * 1.38f, 0.0048f);
            mobaStanceIconR.sharedMaterial = emblemUnlitMat;
            mobaStanceCap.gameObject.SetActive(false);
            mobaStanceBase.gameObject.SetActive(false);

            mobaTechBase = Node("TechWingPad", mainPod);
            mobaTechBase.localPosition = new Vector3(MobaAuxOffsetX, 0f, 0f);
            AddPodPrim(mobaTechBase, "StonePad", PrimitiveType.Cylinder, new Vector3(0f, -0.0045f, 0f), new Vector3(0.046f, 0.0045f, 0.046f), matStone);
            AddPodPrim(mobaTechBase, "GiltTrim", PrimitiveType.Cylinder, new Vector3(0f, -0.0068f, 0f), new Vector3(0.050f, 0.0022f, 0.050f), matGold);
            mobaTechCap = Part("TechCap", mainPod, capPrefab, 0.019f * 2f, 0.012f, capMat ? capMat : matCrystal, 0.019f / MainR);
            mobaTechCap.localPosition = new Vector3(MobaAuxOffsetX, 0.0115f, 0f);
            mobaTechR = BuildOrnateCapVisual(mobaTechCap, 0.019f, 0.011f, hex: false);
            mobaTechIconR = Label("MobaTechIcon", mobaTechCap, 0.019f * 1.38f, 0.0048f);
            mobaTechIconR.sharedMaterial = emblemUnlitMat;
            mobaTechCap.gameObject.SetActive(false);
            mobaTechBase.gameObject.SetActive(false);

            // 左边：高精奇幻苍岩暖木鎏金兵符台 + ModeCap(保持路径 Deck/LeftPod/ModeCap) + 4 主力军团微缩棋座 + 仅非MOBA备用的5时代小人
            leftPod = Part("LeftPod", root, podLeft, 0.001f, 0.001f, matStone);
            leftShell = BuildFantasyPodShell(leftPod, LeftShellCenterX, 0.256f, 0.094f, 0.020f, isCenter: false);
            for (int i = 0; i < Settings.Eras; i++)
            {
                var ped = Part("Era_" + i, leftPod, pedestalPrefab, EraR * 2f, 0.009f, pedestalMat ? pedestalMat : matStone, PedScale);
                eraPed[i] = ped; pedRends[i] = ped.GetComponentsInChildren<Renderer>();
                ped.gameObject.SetActive(false); // 默认关闭，避免未激活的切换排闪回遮挡 leftPod
                var hit = Node("Hit", ped); hit.localPosition = new Vector3(0f, FigTop, 0f);
                eraBtn[i] = new PokeButton { t = hit, radius = EraR * 1.2f };
                eraLabel[i] = Plate("EraLabel_" + i, leftPod, new Vector3(-((Settings.Eras - 1 - i) * EraStep), LipY + 0.001f, LipZ - 0.001f));
                if (eraLabel[i]) eraLabel[i].transform.parent.localScale = new Vector3(1.18f, 1.24f, 1f);
                var pf = game && game.view ? game.view.PrefabFor(i, eraTroops[Mathf.Min(i, eraTroops.Length - 1)]) : null;
                if (!pf) continue;
                var holder = Node("Fig", ped); holder.localScale = Vector3.one * FigScale; holder.localRotation = Quaternion.Euler(0f, 180f, 0f);
                var f = Instantiate(pf, holder, false); f.name = "Figure";
                foreach (var lg in f.GetComponentsInChildren<LODGroup>()) lg.ForceLOD(1);
                eraFig[i] = holder; eraRig[i] = f.GetComponent<FigureRig>();
                eraRends[i] = f.GetComponentsInChildren<Renderer>(true);
                foreach (var r in eraRends[i]) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; }
                if (eraRig[i])
                {
                    var rig = eraRig[i];
                    if (rig.mount) rig.mount.gameObject.SetActive(false);
                    rig.rider.Init();
                    Idle(i, 0f);
                }
            }

            // 保持层级路径 Deck/LeftPod/ModeCap（HeadsetPlaytest 验证依赖）
            modeCap = Part("ModeCap", leftPod, leverPrefab, ModeR * 2f, 0.012f, switchMat ? switchMat : matCrystal, ModeR / 0.0235f);
            modeCapR = BuildOrnateCapVisual(modeCap, ModeR, 0.011f, hex: true);
            modeLabel = Label("ModeLabel", modeCap, ModeR * 1.7f, 0.0045f);
            modeIconR = Label("ModeEmblem", modeCap, ModeR * 1.32f, 0.0048f);
            modeIconR.sharedMaterial = emblemUnlitMat;
            modeBtn.t = modeCap; modeBtn.radius = ModeR;

            // MOBA 左侧 4 座主力军团纹章托盘棋座（黑曜石底 + 鎏金倒角冠环 + 宝石珐琅面 + 高清纹章 + 站立微缩兵模）
            emblemUnlitMat ??= BattleHUD.CreateUIMaterial(false);
            var initSquadXs = CurrentSquadXs;
            for (int i = 0; i < 4; i++)
            {
                var sq = Node("SquadPed_" + i, leftPod);
                sq.localPosition = new Vector3(initSquadXs[i], 0.008f, 0f);
                squadPed[i] = sq;

                var cap = Node("SquadCap_" + i, sq);
                cap.localPosition = Vector3.zero;
                squadCapT[i] = cap;

                var stoneGo = new GameObject("StoneBase");
                stoneGo.transform.SetParent(cap, false);
                stoneGo.transform.localPosition = new Vector3(0f, -0.0048f, 0f);
                stoneGo.transform.localScale = new Vector3(0.0215f, 0.0045f, 0.0215f);
                stoneGo.AddComponent<MeshFilter>().sharedMesh = ornateRimMesh;
                var stoneMr = stoneGo.AddComponent<MeshRenderer>();
                stoneMr.sharedMaterial = matStone; stoneMr.shadowCastingMode = ShadowCastingMode.Off; stoneMr.receiveShadows = false;

                var crownGo = new GameObject("GoldCrownRim");
                crownGo.transform.SetParent(cap, false);
                crownGo.transform.localPosition = new Vector3(0f, -0.0022f, 0f);
                crownGo.transform.localScale = new Vector3(0.0195f, 0.0048f, 0.0195f);
                crownGo.AddComponent<MeshFilter>().sharedMesh = ornateRimMesh;
                var crownMr = crownGo.AddComponent<MeshRenderer>();
                crownMr.sharedMaterial = matSteel; crownMr.shadowCastingMode = ShadowCastingMode.Off; crownMr.receiveShadows = false;

                var collarGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                collarGo.name = "GlowCollar";
                Destroy(collarGo.GetComponent<Collider>());
                collarGo.transform.SetParent(cap, false);
                collarGo.transform.localPosition = new Vector3(0f, -0.0038f, 0f);
                collarGo.transform.localScale = new Vector3(0.0415f, 0.0014f, 0.0415f);
                var collarMr = collarGo.GetComponent<MeshRenderer>();
                collarMr.sharedMaterial = glow ? glow : matCrystal;
                collarMr.shadowCastingMode = ShadowCastingMode.Off;
                collarMr.receiveShadows = false;

                var discGo = new GameObject("EmblemDisc");
                discGo.transform.SetParent(cap, false);
                discGo.transform.localPosition = new Vector3(0f, 0.0005f, 0f);
                discGo.transform.localScale = new Vector3(0.019f, 0.0072f, 0.019f);
                discGo.AddComponent<MeshFilter>().sharedMesh = domedCapMesh;
                var discMr = discGo.AddComponent<MeshRenderer>();
                discMr.sharedMaterial = matEnamel;
                discMr.shadowCastingMode = ShadowCastingMode.Off;
                discMr.receiveShadows = false;

                squadRends[i] = new Renderer[] { collarMr, discMr, crownMr };

                var emb = Label("SquadEmblem_" + i, cap, 0.0245f, 0.0038f);
                emb.sharedMaterial = emblemUnlitMat;
                squadEmblem[i] = emb;

                // 保持左台 4 座军团按钮为干净清晰的纯图标圆盘（与右台 4 征兵按钮严格对称，不再放置立柱兵模小人）
                sq.gameObject.SetActive(false);
            }

            // 右边：高精奇幻苍岩暖木鎏金征兵印章台（4 枚倒角金冠宝石印章 + 256×256 高清徽章）
            rightPod = Part("RightPod", root, podRight, 0.001f, 0.001f, matStone);
            BuildFantasyPodShell(rightPod, RightShellCenterX, 0.256f, 0.094f, 0.020f, isCenter: false);
            for (int i = 0; i < 3; i++)
            {
                var cap = Part("Order_" + i, rightPod, capPrefab, OrderR * 2f, 0.012f, capMat ? capMat : matCrystal, OrderR / MainR);
                orderCapT[i] = cap;
                orderRends[i] = BuildOrnateCapVisual(cap, OrderR, 0.0115f, hex: false);
                orderIcon[i] = Label("OrderIcon_" + i, cap, OrderR * 1.32f, 0.0049f);
                orderIcon[i].sharedMaterial = emblemUnlitMat;
                orderBtn[i] = new PokeButton { t = cap, radius = OrderR };
                orderLabel[i] = Plate("OrderLabel_" + i, rightPod, new Vector3(ClassicOrderX0 + i * ClassicOrderStep, LipY, LipZ));
            }
            mobaLaneCap = Part("MobaLaneCap", rightPod, capPrefab, OrderR * 2f, 0.012f, capMat ? capMat : matCrystal, OrderR / MainR);
            mobaLaneR = BuildOrnateCapVisual(mobaLaneCap, OrderR, 0.0115f, hex: false);
            mobaLaneIconR = Label("MobaLaneIcon", mobaLaneCap, OrderR * 1.32f, 0.0049f);
            mobaLaneIconR.sharedMaterial = emblemUnlitMat;
            mobaLaneCap.gameObject.SetActive(false);

            // 12 枚 3D 清晰悬浮铭牌
            var uiFont = BattleHUD.LoadUIFont();
            var uiMat = BattleHUD.CreateUIMaterial(false);
            mobaBadges[0] = MakeBadge("MobaBadge_Ult", mainPod, 98f, 44f, 22, uiFont, uiMat);
            for (int i = 0; i < 3; i++)
                mobaBadges[i + 1] = MakeBadge("MobaBadge_" + i, rightPod, 96f, 48f, 20, uiFont, uiMat);
            mobaBadges[4] = MakeBadge("MobaBadge_3", rightPod, 96f, 48f, 20, uiFont, uiMat);
            for (int i = 0; i < 4; i++)
                mobaBadges[5 + i] = MakeBadge("SquadBadge_" + i, leftPod, 92f, 44f, 18, uiFont, uiMat);
            mobaBadges[9] = MakeBadge("ModeBadge", leftPod, 86f, 40f, 19, uiFont, uiMat);
            mobaBadges[10] = MakeBadge("StanceBadge", mainPod, 92f, 44f, 18, uiFont, uiMat);
            mobaBadges[11] = MakeBadge("TechBadge", mainPod, 92f, 44f, 18, uiFont, uiMat);
            for (int i = 0; i < Settings.Eras; i++)
            {
                mobaBadges[12 + i] = MakeBadge("EraBadge_" + i, leftPod, 72f, 32f, 16, uiFont, uiMat);
                eraTagHit[i] = Node("EraTagHit_" + i, leftPod);
                eraTagHit[i].gameObject.SetActive(false); // 时代切换入口已下线，创建后默认隐藏
                eraTagBtn[i] = new PokeButton { t = eraTagHit[i], radius = EraTagR };
            }
            leftSectionBadge = MakeBadge("LeftSectionBadge", leftPod, 190f, 30f, 16, uiFont, uiMat);
            rightSectionBadge = MakeBadge("RightSectionBadge", rightPod, 190f, 30f, 16, uiFont, uiMat);

            // 方案 A 捏起拖放 3A 圣光棱晶星标（双锥棱晶 + 鎏金外环 + 十字耀斑）与 10 段抛物线流光引导束
            var orbGo = new GameObject("MobaDragOrb");
            orbGo.transform.SetParent(root, false);
            dragOrb = orbGo.transform;

            dragCrystalMesh = BuildCrystalSpireMesh();
            var crystalGo = new GameObject("DragCrystalSpire");
            crystalGo.transform.SetParent(dragOrb, false);
            crystalGo.transform.localScale = Vector3.one * 1.65f;
            crystalGo.AddComponent<MeshFilter>().sharedMesh = dragCrystalMesh;
            dragOrbR = crystalGo.AddComponent<MeshRenderer>();
            dragOrbR.sharedMaterial = glow ? glow : matCrystal;
            dragOrbR.shadowCastingMode = ShadowCastingMode.Off; dragOrbR.receiveShadows = false;

            var ringGo = new GameObject("DragOrbitHalo");
            ringGo.transform.SetParent(dragOrb, false);
            ringGo.transform.localPosition = new Vector3(0f, -0.002f, 0f);
            ringGo.transform.localScale = new Vector3(0.024f, 0.004f, 0.024f);
            ringGo.AddComponent<MeshFilter>().sharedMesh = ornateRimMesh;
            dragOrbRingR = ringGo.AddComponent<MeshRenderer>();
            dragOrbRingR.sharedMaterial = matGold ? matGold : glow;
            dragOrbRingR.shadowCastingMode = ShadowCastingMode.Off; dragOrbRingR.receiveShadows = false;

            dragFlareTex = BuildDragStarTex(128);
            var shSoft = Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
            dragFlareMat = new Material(shSoft) { name = "M_DeckDragFlare", renderQueue = 3210, enableInstancing = true };
            if (dragFlareMat.HasProperty(MainTexId)) dragFlareMat.SetTexture(MainTexId, dragFlareTex);
            if (dragFlareMat.HasProperty("_SrcBlend")) dragFlareMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (dragFlareMat.HasProperty("_DstBlend")) dragFlareMat.SetFloat("_DstBlend", (float)BlendMode.One);
            dragOrbFlareR = Flat("DragStarEmblem", dragOrb, dragFlareMat);
            dragOrbFlareR.transform.localPosition = new Vector3(0f, 0.002f, 0f);
            dragOrbFlareR.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            dragOrbFlareR.transform.localScale = Vector3.one * 0.038f;
            orbGo.SetActive(false);

            dragBeam = new GameObject("MobaDragBeam").AddComponent<LineRenderer>();
            dragBeam.transform.SetParent(root, false);
            dragBeam.sharedMaterial = BattleHUD.CreateUIMaterial(true);
            dragBeam.useWorldSpace = true; dragBeam.positionCount = 10;
            dragBeam.widthMultiplier = 1f;
            dragBeam.widthCurve = new AnimationCurve(
                new Keyframe(0f, 0.0018f),
                new Keyframe(0.5f, 0.0034f),
                new Keyframe(1f, 0.0022f));
            dragBeam.numCapVertices = 3;
            dragBeam.shadowCastingMode = ShadowCastingMode.Off; dragBeam.receiveShadows = false;
            dragBeam.enabled = false;

            // 小战场图（亲临 2.0：暗青铜立体战盘边框 + 登城 4m / 贴地 1.7m 视角切换圆钮）
            mapT = Node("Map", root);
            mapR = Flat("MapFace", mapT, mapMat); mapR.transform.localScale = new Vector3(MapW, MapH, 1f);

            var bezelGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(bezelGo.GetComponent<Collider>());
            bezelGo.name = "MapBezel"; bezelGo.transform.SetParent(mapT, false);
            bezelGo.transform.localPosition = new Vector3(0f, 0f, 0.0032f);
            bezelGo.transform.localScale = new Vector3(MapW + 0.018f, MapH + 0.018f, 0.0045f);
            var bezelMr = bezelGo.GetComponent<MeshRenderer>();
            bezelMr.sharedMaterial = matGold ? matGold : matStone;
            bezelMr.shadowCastingMode = ShadowCastingMode.Off; bezelMr.receiveShadows = false;

            var innerRimGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(innerRimGo.GetComponent<Collider>());
            innerRimGo.name = "MapInnerRim"; innerRimGo.transform.SetParent(mapT, false);
            innerRimGo.transform.localPosition = new Vector3(0f, 0f, 0.0014f);
            innerRimGo.transform.localScale = new Vector3(MapW + 0.006f, MapH + 0.006f, 0.0024f);
            var innerRimMr = innerRimGo.GetComponent<MeshRenderer>();
            innerRimMr.sharedMaterial = matStone;
            innerRimMr.shadowCastingMode = ShadowCastingMode.Off; innerRimMr.receiveShadows = false;

            pin = Flat("Pin", mapT, pinMat).transform; pin.localPosition = new Vector3(0f, 0f, -0.001f);

            // 亲临视角高度切换圆钮（挂在地图右侧外沿，局部 +Y 旋转 -90° 使按钮正面朝向玩家）
            viewCap = Part("ViewHeightCap", mapT, leverPrefab ? leverPrefab : capPrefab, ModeR * 2f, 0.012f, switchMat ? switchMat : matCrystal, ModeR / 0.0235f);
            viewCap.localPosition = new Vector3(MapW * 0.5f + 0.038f, -0.024f, -0.003f);
            viewCap.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            viewCapR = BuildOrnateCapVisual(viewCap, ModeR, 0.011f, hex: true);
            viewIconR = Label("ViewEmblem", viewCap, ModeR * 1.32f, 0.0048f);
            viewIconR.sharedMaterial = emblemUnlitMat;
            viewBtn.t = viewCap; viewBtn.radius = ModeR;
            viewBadge = MakeBadge("ViewHeightBadge", mapT, 86f, 40f, 18, uiFont, uiMat);
            viewCap.gameObject.SetActive(false);
        }

        void Idle(int i, float dt)
        {
            var rig = eraRig[i]; if (!rig || !rig.rider || !rig.rider.Ready) return;
            string id = eraTroops[Mathf.Min(i, eraTroops.Length - 1)];
            if (!WeaponsData.Troops.TryGetValue(id, out var troop)) return;
            var w = WeaponsData.Weapons[troop.Weapons[0]];
            var set = Defs.GetClipSet(troop.Model, w.Cls, w.OneHandedPolearm);
            rig.ShowWeapon(0);
            rig.ShowShield(troop.Shield != null && (w.Cls == WeaponClass.OneHanded || w.Cls == WeaponClass.Thrown || w.OneHandedPolearm));
            bool cur = i == Settings.Era;
            string clip = cur && Time.time - pickT < 2.2f && pickEra == i ? "Victory" : set.Ready;
            rig.rider.Upper.Play(clip, fade: 0.25f); rig.rider.Lower.Play(clip, fade: 0.25f);
            rig.rider.Tick(cur ? dt : 0f);
        }

        // ------------------------------------------------------------ 位置

        struct Frame { public Vector3 origin, right, away; public float tilt; }
        bool following, jumped; float farT, hopT = -9f;
        Frame frame;

        public float HopScale
        {
            get
            {
                if (!following) return 1f;
                float u = Time.time - hopT;
                return u < 0.12f ? 1f - u / 0.12f : Mathf.SmoothStep(0f, 1f, (u - 0.12f) / 0.2f);
            }
        }

        Frame Where(Transform eye)
        {
            var board = game.board;
            if (!FloatingDeck)
            {
                followSet = false; following = false;
                // 12-15 局域网红方：沙盘转了 180°，指挥台仍在玩家这一侧（BoardMap.Near）
                var away = -board.forward * BoardMap.Near; away.y = 0; away = away.sqrMagnitude < 1e-4f ? Vector3.forward : away.normalized;
                var right = -board.right * BoardMap.Near; right.y = 0; right = right.sqrMagnitude < 1e-4f ? Vector3.right : right.normalized;
                float frontZ = BoardMap.HalfZ * BoardMap.Yard + 0.052f;
                var o = board.TransformPoint(BoardMap.NearLocal(new Vector3(0f, 0.0122f, frontZ))) - away * 0.052f - Vector3.up * 0.012f;
                return new Frame { origin = o, right = right, away = away, tilt = 0f };
            }
            var h = eye.position; var f = eye.forward; f.y = 0; f = f.sqrMagnitude < 1e-4f ? followFwd : f.normalized;
            // 亲临 2.0：控制台略微下沉外推并压陡倾角，让正前方 1:1 视野彻底通透
            var want = new Vector3(h.x, h.y - FollowDropImm, h.z) + f * FollowDistImm;
            if (!followSet) { followPos = want; followFwd = f; followSet = true; }
            else
            {
                var cur = followPos - new Vector3(h.x, followPos.y, h.z); cur.y = 0;
                bool far = Mathf.Abs(cur.magnitude - FollowDistImm) > FollowMove || Vector3.Angle(cur, f) > FollowTurn || Mathf.Abs(followPos.y - want.y) > 0.25f;
                farT = far && !following ? farT + Time.deltaTime : 0f;
                if (farT > 0.7f) { following = true; hopT = Time.time; farT = 0f; jumped = false; }
                if (following)
                {
                    float u = Time.time - hopT;
                    if (u >= 0.12f && !jumped) { followPos = want; followFwd = f; jumped = true; }
                    if (u >= 0.32f) following = false;
                }
            }
            return new Frame { origin = followPos, right = Vector3.Cross(Vector3.up, followFwd).normalized, away = followFwd, tilt = FloatTiltImm };
        }

        static Quaternion DeckRot(in Frame f)
        {
            var n = Quaternion.AngleAxis(-f.tilt, f.right) * Vector3.up;
            return Quaternion.LookRotation(Vector3.ProjectOnPlane(f.away, n).normalized, n);
        }

        /// <summary>同帧单赢家远距焦点仲裁：近手在台旁直接屏蔽远距，否则以手柄/眼动射线选出全控制台唯一最近按钮（含滞回粘性与大容差磁吸）。</summary>
        public void EvaluateRemoteFocus()
        {
            if (remoteEvalFrame == Time.frameCount) return;
            remoteEvalFrame = Time.frameCount;

            if (!show || !built || !root || !root.gameObject.activeInHierarchy || !(mr && mr.Active)
                || (MRInput.Sim && !MRInput.SimRemote && !UnityEngine.XR.XRSettings.isDeviceActive)
                || dragKind != null || (game && game.tray && game.tray.Grabbing))
            {
                remoteWinner = RemoteSlot.None;
                prevRemoteWinner = RemoteSlot.None;
                remoteHoldUntil = 0f;
                lastDeckPlaneWorld = null;
                modeGazeDwell = 0f;
                return;
            }

            // 裸手模式下近手优先屏蔽：任一只手接近控制台或按钮时交由近手触碰/抓握；手柄模式下始终启用激光瞄准
            if (!mr.ControllerMode)
            {
                for (int hi = 0; hi < 2; hi++)
                {
                    var h = hi == 0 ? mr.Left : mr.Right;
                    if (!h.tracked) continue;
                    var ptr = h.pinch ? h.pinchPoint : h.indexTip;
                    if (Vector3.Distance(ptr, frame.origin) < 0.22f
                        || (leftPod && leftPod.gameObject.activeInHierarchy && Vector3.Distance(ptr, leftPod.position) < 0.22f)
                        || (rightPod && rightPod.gameObject.activeInHierarchy && Vector3.Distance(ptr, rightPod.position) < 0.22f))
                    {
                        remoteWinner = RemoteSlot.None;
                        prevRemoteWinner = RemoteSlot.None;
                        remoteHoldUntil = 0f;
                        lastDeckPlaneWorld = null;
                        modeGazeDwell = 0f;
                        return;
                    }
                    bool NearSlot(Transform cap) => cap && cap.gameObject.activeInHierarchy && Vector3.Distance(ptr, cap.position) < 0.14f;
                    if (NearSlot(mainCap) || NearSlot(modeCap) || NearSlot(viewCap) || NearSlot(mobaStanceCap) || NearSlot(mobaTechCap) || NearSlot(mobaLaneCap))
                    {
                        remoteWinner = RemoteSlot.None;
                        prevRemoteWinner = RemoteSlot.None;
                        remoteHoldUntil = 0f;
                        lastDeckPlaneWorld = null;
                        modeGazeDwell = 0f;
                        return;
                    }
                    for (int i = 0; i < 4; i++)
                    {
                        if (NearSlot(squadCapT[i]) || (i < 3 && NearSlot(orderCapT[i])))
                        {
                            remoteWinner = RemoteSlot.None;
                            prevRemoteWinner = RemoteSlot.None;
                            remoteHoldUntil = 0f;
                            lastDeckPlaneWorld = null;
                            modeGazeDwell = 0f;
                            return;
                        }
                    }
                    // 仅当时代入口启用时检查前排时代底座与铭牌的近手屏蔽
                    if (!hideEras)
                    {
                        for (int i = 0; i < Settings.Eras; i++)
                        {
                            if (NearSlot(eraPed[i]) || NearSlot(eraTagHit[i]))
                            {
                                remoteWinner = RemoteSlot.None;
                                prevRemoteWinner = RemoteSlot.None;
                                remoteHoldUntil = 0f;
                                lastDeckPlaneWorld = null;
                                modeGazeDwell = 0f;
                                return;
                            }
                        }
                    }
                }
            }

            lastDeckPlaneWorld = null;
            mr.Pointers(remoteRays);
            var moba = game ? game.Battle?.Moba : null;
            bool mobaOn = mobaMode && moba != null && game.Command?.Automatic != true;
            bool mobaFight = mobaOn && orderLive;
            bool imm = Immersive;
            bool floating = FloatingDeck;

            RemoteSlot winner = RemoteSlot.None;
            float bestNorm = 1.0f;
            bool hitModeRaw = false;

            void EvalSlot(Ray ray, RemoteSlot slot, Transform cap, float allowR)
            {
                if (!cap || !cap.gameObject.activeInHierarchy) return;
                Vector3 c = cap.position;
                float proj = Vector3.Dot(c - ray.origin, ray.direction);
                if (proj <= 0.12f || proj >= 2.2f) return;
                float perp = Vector3.Cross(ray.direction, c - ray.origin).magnitude;
                float norm = perp / allowR;
                if (slot == prevRemoteWinner) norm *= 0.78f;   // 滞回粘性保护：锁定按钮边缘轻微眼抖不闪跳
                if (norm < bestNorm) { bestNorm = norm; winner = slot; }
            }

            if (remoteRays.Count > 0)
            {
                Ray primary = remoteRays[0];
                if (modeCap && modeCap.gameObject.activeInHierarchy)
                {
                    Vector3 mc = modeCap.position;
                    float mProj = Vector3.Dot(mc - primary.origin, primary.direction);
                    if (mProj > 0.12f && mProj < 2.2f)
                    {
                        float mPerp = Vector3.Cross(primary.direction, mc - primary.origin).magnitude;
                        if (mPerp < (floating ? 0.024f * 1.65f : 0.019f * 1.20f)) hitModeRaw = true;
                    }
                }
                if (floating) modeGazeDwell = hitModeRaw ? 1f : 0f;
                else if (hitModeRaw) modeGazeDwell += Time.unscaledDeltaTime;
                else modeGazeDwell = 0f;

                foreach (var ray in remoteRays)
                {
                    bestNorm = 1.0f;
                    winner = RemoteSlot.None;
                    if (mainPod && mainPod.gameObject.activeInHierarchy)
                    {
                        if (mobaFight) EvalSlot(ray, RemoteSlot.Ult, mainCap, MainR * 1.60f);
                        else if (main != Main.None) EvalSlot(ray, RemoteSlot.Main, mainCap, MainR * 1.60f);
                    }
                    if (mobaOn)
                    {
                        EvalSlot(ray, RemoteSlot.Stance, mobaStanceCap, 0.019f * 1.75f);
                        EvalSlot(ray, RemoteSlot.Tech, mobaTechCap, 0.019f * 1.75f);
                        for (int i = 0; i < 4; i++) EvalSlot(ray, RemoteSlot.Squad0 + i, squadCapT[i], 0.022f * 1.75f);
                        for (int i = 0; i < 3; i++) EvalSlot(ray, RemoteSlot.Summon0 + i, orderCapT[i], OrderR * 1.75f);
                        EvalSlot(ray, RemoteSlot.Summon3, mobaLaneCap, OrderR * 1.75f);
                        if (!hideEras)
                        {
                            for (int i = 0; i < Settings.Eras; i++)
                            {
                                EvalSlot(ray, RemoteSlot.Era0 + i, eraPed[i], 0.022f * 1.75f);
                                // 铭牌（小人前面那块“中古 / 哥特 …”）也算同一个 Era 槽位：远距射线抬眼就看得到它
                                if (eraPed[i] && eraPed[i].gameObject.activeInHierarchy) EvalSlot(ray, RemoteSlot.Era0 + i, eraTagHit[i], EraTagR * 1.6f);
                            }
                        }
                    }
                    else
                    {
                        if (!hideEras)
                            for (int i = 0; i < Settings.Eras; i++) EvalSlot(ray, RemoteSlot.Era0 + i, eraPed[i], 0.022f * 1.75f);
                        for (int i = 0; i < 3; i++) EvalSlot(ray, RemoteSlot.Order0 + i, orderCapT[i], OrderR * 1.75f);
                    }
                    // 桌面模式下「4m MR巨台」需凝视 >= 0.20s 才参与竞争；在 4m 巨台与 1:1 亲临下切下一档零延迟秒切
                    if (floating || modeGazeDwell >= 0.20f)
                        EvalSlot(ray, RemoteSlot.Mode, modeCap, floating ? 0.024f * 1.65f : 0.019f * 1.20f);
                    if (imm && viewCap && viewCap.gameObject.activeInHierarchy)
                        EvalSlot(ray, RemoteSlot.ViewHeight, viewCap, 0.024f * 1.65f);

                    if (winner != RemoteSlot.None) break;
                }

                // 70ms 眨眼缓冲：瞬时失焦短暂保底上一目标，避免边缘高频闪灭
                if (winner != RemoteSlot.None)
                {
                    remoteHoldUntil = Time.unscaledTime + 0.07f;
                }
                else if (prevRemoteWinner != RemoteSlot.None && Time.unscaledTime < remoteHoldUntil)
                {
                    winner = prevRemoteWinner;
                }
                else
                {
                    // 未锁中具体按钮时计算台面平面交点，显示轻柔常驻贴面光标
                    var deckRot = DeckRot(frame);
                    var deckPlane = new Plane(deckRot * Vector3.up, frame.origin + Vector3.up * 0.015f);
                    if (deckPlane.Raycast(primary, out float enter) && enter > 0.10f && enter < 2.2f)
                    {
                        Vector3 hitW = primary.GetPoint(enter);
                        Vector3 lp = Quaternion.Inverse(deckRot) * (hitW - frame.origin);
                        if (Mathf.Abs(lp.x) <= 0.42f && lp.z >= -0.08f && lp.z <= 0.10f)
                            lastDeckPlaneWorld = hitW;
                    }
                }
            }
            else
            {
                modeGazeDwell = 0f;
            }

            if (winner != prevRemoteWinner && winner != RemoteSlot.None)
            {
                if (game && game.sound) game.sound.Cue("hover");
                if (mr.ControllerMode) mr.Haptic(mr.LastPointerHand >= 0 ? mr.LastPointerHand : 1, 0.14f, 0.02f);
            }
            prevRemoteWinner = winner;
            remoteWinner = winner;
        }

        // ------------------------------------------------------------ 每帧

        void LateUpdate()
        {
            if (!game || !game.board) return;
            if (!built) Build();
            var eye = Eye;
            bool on = show && eye && game.board.gameObject.activeInHierarchy;
            if (root.gameObject.activeSelf != on) root.gameObject.SetActive(on);
            Captures = false;
            HoverTipText = "";
            ActiveRayHitWorld = null;
            ActiveRayHand = -1;
            PinchConsumedThisFrame = false;
            if (!on)
            {
                mainBtn.Reset(); modeBtn.Reset(); viewBtn.Reset(); foreach (var b in eraBtn) b?.Reset(); foreach (var b in orderBtn) b?.Reset();
                ClearDrag(); HideMobaBadges();
                remoteWinner = RemoteSlot.None; prevRemoteWinner = RemoteSlot.None; remoteHoldUntil = 0f; lastDeckPlaneWorld = null; modeGazeDwell = 0f;
                mainShownT = -1f; mapTouchWas = false; ultReadyWas = false; return;
            }
            bool zh = Loc.Current == Loc.Lang.Zh;
            float dt = Time.deltaTime, t = Time.time;
            bool imm = Immersive, room = RoomTable, floating = FloatingDeck, grabbing = game.tray && game.tray.Grabbing;
            frame = Where(eye);
            root.localScale = Vector3.one * (Mathf.Max(0.001f, HopScale) * (imm ? ImmDeckScale : room ? 0.85f : 1f));
            var rot = DeckRot(frame);
            var moba = game.Battle?.Moba;
            bool mobaOn = mobaMode && moba != null && game.Command?.Automatic != true;
            bool mobaFight = mobaOn && orderLive;

            bool mainOn = main != Main.None || mobaFight;
            if (mainPod.gameObject.activeSelf != mainOn) mainPod.gameObject.SetActive(mainOn);
            mainPod.SetPositionAndRotation(frame.origin, rot);
            // 12-18：去掉错误的 !BoardMap.MobaEnabled 限制，恢复战役全期与自由沙盘开战后的 1:1 亲临/返回桌面开关
            bool showLeft = mobaOn || eraLive || (modeLive && mr && mr.Active);
            if (leftPod.gameObject.activeSelf != showLeft) leftPod.gameObject.SetActive(showLeft);
            // 仅当左台有 MOBA 军团或 5 时代小人时显示 25.6cm 宽苍岩底座；单独显示「亲临战场」开关时隐藏巨型空壳并收拢到大鼓左侧 11.5cm
            bool needLeftShell = mobaOn || (!hideEras && eraLive);
            if (leftShell && leftShell.gameObject.activeSelf != needLeftShell) leftShell.gameObject.SetActive(needLeftShell);
            float effLeftX = (!mobaOn && hideEras) ? 0.115f : ((!mobaOn && !hideEras && game && game.SkirmishMode) ? 0.145f : LeftX);
            leftPod.SetPositionAndRotation(frame.origin - rot * new Vector3(effLeftX, 0f, 0f), rot);
            bool showRight = orderLive;
            if (rightPod.gameObject.activeSelf != showRight) rightPod.gameObject.SetActive(showRight);
            rightPod.SetPositionAndRotation(frame.origin + rot * new Vector3(RightX, 0f, 0f), rot);
            EvaluateRemoteFocus();

            if (!mobaOn)
            {
                ClearDrag();
                HideMobaBadges();
                if (ultCrystalSpire && ultCrystalSpire.gameObject.activeSelf) ultCrystalSpire.gameObject.SetActive(false);
                if (mobaLaneCap && mobaLaneCap.gameObject.activeSelf) mobaLaneCap.gameObject.SetActive(false);
                if (mobaStanceCap && mobaStanceCap.gameObject.activeSelf) mobaStanceCap.gameObject.SetActive(false);
                if (mobaTechCap && mobaTechCap.gameObject.activeSelf) mobaTechCap.gameObject.SetActive(false);
                if (mobaStanceBase && mobaStanceBase.gameObject.activeSelf) mobaStanceBase.gameObject.SetActive(false);
                if (mobaTechBase && mobaTechBase.gameObject.activeSelf) mobaTechBase.gameObject.SetActive(false);
                for (int i = 0; i < 4; i++)
                    if (squadPed[i] && squadPed[i].gameObject.activeSelf) squadPed[i].gameObject.SetActive(false);
                ultReadyWas = false;
            }
            else if (dragKind != null)
            {
                HandleDrag(eye, grabbing);
            }

            Quaternion badgeRot = ComputeUnifiedBadgeRot(eye, rot);

            // ── 正中大按钮（常规/布阵期：就位/开战；MOBA 战斗期：100 功王牌天剑；两侧为轻 RTS 姿态与升本钮）
            if (ultCrystalSpire && ultCrystalSpire.gameObject.activeSelf != mobaFight)
                ultCrystalSpire.gameObject.SetActive(mobaFight);
            if (mainOn && !mobaFight)
            {
                if (main != mainWas || mainShownT < 0f) mainShownT = t;
                mainPod.SetPositionAndRotation(frame.origin, rot);
                bool live = t - mainShownT > (hideEras && main == Main.Fight ? 0.25f : 0.8f) && !grabbing;
                mainBtn.Tick(mr, live, editorCam, remoteWinner == RemoteSlot.Main, false);
                if (mainBtn.LastRayPoint.HasValue) { ActiveRayHitWorld = mainBtn.LastRayPoint; ActiveRayHand = mainBtn.Hand; }
                mainPress = Mathf.MoveTowards(mainPress, mainBtn.Down || mainBtn.Pressed ? 1f : 0f, dt * 12f);
                mainCap.localPosition = new Vector3(0f, 0.016f + (mainBtn.Hover ? 0.003f : 0f) - 0.008f * mainPress, 0f);
                mainCap.localScale = Vector3.Lerp(mainCap.localScale, Vector3.one * (mainBtn.Hover ? 1.10f : 1f), Mathf.Min(1f, dt * 16f));
                var tex = main == Main.Ready ? (zh ? readyZh : readyEn) : (zh ? fightZh : fightEn);
                float pulse = 0.5f + 0.5f * Mathf.Sin(t * 3.2f);
                var baseCol = main == Main.Ready ? new Color(0.20f, 0.65f, 0.52f) : new Color(0.82f, 0.22f, 0.14f);
                Tint(mainCapR, baseCol * (mainBtn.Hover ? 1.25f : 1f), baseCol * (mainBtn.Hover ? 0.9f : 0.28f + 0.35f * pulse));
                if (mainLabel) { mainLabel.gameObject.SetActive(!mobaOn && !BoardMap.MobaEnabled && tex); if (!mobaOn && !BoardMap.MobaEnabled && tex) SetLab(mainLabel, tex, Color.white); }
                if (mobaOn || BoardMap.MobaEnabled)
                {
                    string mainTxt = main == Main.Ready ? (zh ? "★ 确认就位" : "READY") : (zh ? "⚔ 击鼓开战" : "FIGHT!");
                    SetBadge(mobaBadges[0], mainPod, new Vector3(0f, 0.056f, 0.036f), badgeRot, mainTxt,
                        main == Main.Ready ? new Color(0.08f, 0.20f, 0.16f, 0.94f) : new Color(0.28f, 0.09f, 0.06f, 0.95f),
                        new Color(0.95f, 0.80f, 0.36f, 1f));
                }
                if (mainBtn.Pressed)
                {
                    PinchConsumedThisFrame = true;
                    if (game.sound) game.sound.Cue("stamp");
                    Debug.Log("[WT-IN] deck-main " + main);
                    if (main == Main.Ready) OnReady?.Invoke(); else OnFight?.Invoke();
                }
                if (mainBtn.Hover)
                {
                    bool desktop = !(mr && mr.Active);
                    HoverTipText = main == Main.Ready
                        ? (zh ? "【就位】确认沙盘位置并进入双路布阵" : "[READY] Lock table and enter Deploy")
                        : desktop
                            ? (zh ? "【击鼓开战】两军正式交锋！也可按 [空格] 立即开战" : "[FIGHT] Start battle! Or press [Space]")
                            : (zh ? "【击鼓开战】拍下大鼓，两军正式交锋！" : "[FIGHT] Tap drum to start battle!");
                }
                Captures |= mainBtn.Hover;
            }
            else if ((mobaOn || BoardMap.MobaEnabled) && !mainOn && mobaBadges[0] != null && mobaBadges[0].root && mobaBadges[0].root.activeSelf)
            {
                mobaBadges[0].root.SetActive(false);
            }
            mainWas = main;

            // ── 左侧托架：MOBA 模式 = 4 主力军团快捷棋座 + 最左 1:1 开关；摆沙盘期在 MOBA 下隐藏旧 5 时代以免闪回穿帮
            leftPod.SetPositionAndRotation(frame.origin - rot * new Vector3(effLeftX, 0f, 0f), rot);

            if (mobaOn)
            {
                MobaLeftTick(eye, rot, badgeRot, moba, mobaFight, dt, t, zh, grabbing, imm);
                MobaEraTick(badgeRot, dt, t, zh, grabbing);
            }
            else if (showLeft)
            {
                for (int i = 0; i < 4; i++)
                    if (squadPed[i] && squadPed[i].gameObject.activeSelf) squadPed[i].gameObject.SetActive(false);
                int hoverNow = -1;
                for (int i = 0; i < Settings.Eras; i++)
                {
                    var ped = eraPed[i]; if (!ped) continue;
                    bool ready = !hideEras && Settings.Ready(i);
                    if (ped.gameObject.activeSelf != ready) ped.gameObject.SetActive(ready);
                    if (eraLabel[i] && hideEras && eraLabel[i].gameObject.activeSelf) eraLabel[i].gameObject.SetActive(false);
                    if (!ready) continue;
                    bool cur = i == Settings.Era;
                    var b = eraBtn[i];
                    b.Tick(mr, eraLive && !cur && !grabbing && dragKind == null, editorCam, remoteWinner == RemoteSlot.Era0 + i, false);
                    if (b.LastRayPoint.HasValue) { ActiveRayHitWorld = b.LastRayPoint; ActiveRayHand = b.Hand; }
                    if (b.Hover && !cur && eraLive) hoverNow = i;
                    eraPop[i] = Mathf.MoveTowards(eraPop[i], cur ? 1f : b.Hover && eraLive ? 0.6f : 0f, dt * 7f);
                    ped.localPosition = new Vector3(-((Settings.Eras - 1 - i) * EraStep), 0.009f + 0.004f * eraPop[i], 0f);
                    ped.localRotation = Quaternion.identity;
                    if (ped.localScale != Vector3.one) ped.localScale = Vector3.one;
                    float dim = cur ? 1f : eraLive ? 0.72f : 0.4f;
                    Tint(pedRends[i], new Color(dim, dim, dim), cur ? new Color(0.5f, 0.36f, 0.12f) : b.Hover && eraLive ? new Color(0.25f, 0.2f, 0.1f) : Color.black);
                    if (eraRends[i] != null)
                        foreach (var r in eraRends[i]) { if (!r) continue; r.GetPropertyBlock(mpb); mpb.SetColor(ColorId, new Color(dim, dim, dim, 1f)); r.SetPropertyBlock(mpb); }
                    Idle(i, dt);
                    var tex = (zh ? eraZh : eraEn)[i];
                    if (eraLabel[i])
                    {
                        eraLabel[i].gameObject.SetActive(tex);
                        if (tex)
                        {
                            // 提亮底部 5 时代标签（选中明金、其余清晰暖白），彻底解决暗灰糊成细线问题
                            var lc = cur ? new Color(1.0f, 0.90f, 0.62f, 1f) : eraLive ? new Color(0.92f, 0.92f, 0.90f, 1f) : new Color(0.55f, 0.55f, 0.55f, 1f);
                            SetLab(eraLabel[i], tex, lc);
                        }
                    }
                    if (b.Pressed)
                    {
                        PinchConsumedThisFrame = true;
                        pickT = t; pickEra = i;
                        if (game.sound) game.sound.Cue("stamp");
                        Debug.Log("[WT-IN] deck-era " + i);
                        OnEra?.Invoke(i);
                    }
                    Captures |= b.Hover && eraLive;
                }
                if (hoverNow != hoverWas) { if (hoverNow >= 0 && game.sound) game.sound.Cue("hover"); hoverWas = hoverNow; }

                bool modeOn = mr && mr.Active;
                if (modeCap.gameObject.activeSelf != modeOn) modeCap.gameObject.SetActive(modeOn);
                if (modeOn)
                {
                    modeBtn.Tick(mr, modeLive && !grabbing && dragKind == null, editorCam, remoteWinner == RemoteSlot.Mode, false);
                    if (modeBtn.LastRayPoint.HasValue) { ActiveRayHitWorld = modeBtn.LastRayPoint; ActiveRayHand = modeBtn.Hand; }
                    modePress = Mathf.MoveTowards(modePress, modeBtn.Down || modeBtn.Pressed ? 1f : 0f, dt * 12f);
                    // 有 5 时代槽且右侧无军令（自由沙盘布阵 / 摆沙盘）时，将「亲临战场」开关挪至大鼓右侧对称空位，彻底告别与左兵匣重叠碰撞
                    float modeLocalX = hideEras ? 0f : (!orderLive ? (effLeftX + 0.115f) : -(Settings.Eras * EraStep + 0.006f));
                    modeCap.localPosition = new Vector3(modeLocalX, 0.012f - 0.005f * modePress, 0f);
                    var c = imm ? new Color(0.85f, 0.6f, 0.2f) : room ? new Color(0.22f, 0.72f, 0.56f) : new Color(0.25f, 0.5f, 0.85f);
                    Tint(modeCapR, c * (modeLive ? 1f : 0.45f), c * (modeBtn.Hover && modeLive ? 0.8f : 0.2f));
                    var tex = imm ? (zh ? tableZh : tableEn) : (zh ? immerseZh : immerseEn);
                    // 常规沙盘使用文字铭牌。推塔模式的徽记未设贴图时会遮成白块。
                    if (modeIconR && modeIconR.gameObject.activeSelf) modeIconR.gameObject.SetActive(false);
                    if (modeLabel)
                    {
                        modeLabel.gameObject.SetActive(tex);
                        // 提高亲临/沙盘斜牌文字明金对比度，消除强反光泛白看不清
                        if (tex) SetLab(modeLabel, tex, new Color(1f, 0.90f, 0.62f, 1f));
                    }
                    if (modeBtn.Pressed) { PinchConsumedThisFrame = true; if (game.sound) game.sound.Cue("stamp"); Debug.Log("[WT-IN] deck-mode"); OnMode?.Invoke(); }
                    Captures |= modeBtn.Hover;
                }
            }

            // ── 右侧托架：MOBA 全时段 = 星门造兵台（花军费）+ 分路钮；非 MOBA = 常规军令；MOBA 摆沙盘期隐藏以免闪回旧军令
            rightPod.SetPositionAndRotation(frame.origin + rot * new Vector3(RightX, 0f, 0f), rot);
            if (mobaOn)
            {
                MobaRightTick(eye, moba, rot, badgeRot, dt, t, zh, grabbing, mobaFight);
            }
            else if (showRight)
            {
                for (int i = 0; i < 3; i++)
                {
                    var b = orderBtn[i];
                    b.Tick(mr, orderLive && !grabbing, editorCam, remoteWinner == RemoteSlot.Order0 + i, false);
                    if (b.LastRayPoint.HasValue) { ActiveRayHitWorld = b.LastRayPoint; ActiveRayHand = b.Hand; }
                    orderPress[i] = Mathf.MoveTowards(orderPress[i], b.Down || b.Pressed ? 1f : 0f, dt * 12f);
                    orderCapT[i].localPosition = new Vector3(ClassicOrderX0 + i * ClassicOrderStep, 0.0115f - 0.005f * orderPress[i], 0f);
                    float flash = Mathf.Clamp01(1f - (t - orderFlash[i]) / 0.6f);
                    float nudge = nudgeOrders ? (0.35f + 0.45f * (0.5f + 0.5f * Mathf.Sin(t * 4.2f + i * 0.6f))) : 0f;
                    var c = OrderCol[i];
                    if (orderLive) Tint(orderRends[i], c * (b.Hover ? 1.25f : 1f + nudge * 0.25f), c * (0.24f + nudge + (b.Hover ? 0.55f : 0f) + 1.4f * flash));
                    else Tint(orderRends[i], Color.Lerp(c, new Color(0.3f, 0.3f, 0.3f), 0.7f) * 0.55f, Color.black);
                    if (orderIcon[i] && orderCap[i])
                    {
                        if (labelMat && orderIcon[i].sharedMaterial != labelMat) orderIcon[i].sharedMaterial = labelMat;
                        orderIcon[i].gameObject.SetActive(true);
                        SetLab(orderIcon[i], orderCap[i], orderLive ? Color.white : new Color(0.6f, 0.6f, 0.6f, 0.8f));
                    }
                    var tex = (zh ? orderZh : orderEn)[i];
                    if (orderLabel[i]) { orderLabel[i].gameObject.SetActive(tex); if (tex) { float lum = orderLive ? 1f : 0.5f; SetLab(orderLabel[i], tex, new Color(lum, lum, lum, 1f)); } }
                    if (b.Pressed)
                    {
                        PinchConsumedThisFrame = true;
                        orderFlash[i] = t;
                        if (game.sound) game.sound.Cue("stamp");
                        Debug.Log("[WT-IN] deck-order " + i);
                        OnOrder?.Invoke(i);
                    }
                    Captures |= b.Hover && orderLive;
                }
            }

            // 指挥台主体防穿透保护盒：手伸入三联台立体盒内即声明拦截，避免点击按钮时被后方沙盘单位截胡
            if (mr && mr.Active && root && root.gameObject.activeInHierarchy)
            {
                Quaternion invRot = Quaternion.Inverse(rot);
                for (int hi = 0; hi < 2; hi++)
                {
                    var hh = hi == 0 ? mr.Left : mr.Right;
                    if (!hh.tracked) continue;
                    var ptr = hh.pinch ? hh.pinchPoint : hh.indexTip;
                    var lp = invRot * (ptr - frame.origin);
                    if (Mathf.Abs(lp.x) <= 0.44f && lp.z >= -0.11f && lp.z <= 0.09f && lp.y >= -0.06f && lp.y <= 0.12f)
                    {
                        Captures = true;
                        break;
                    }
                }
            }

            // 亲临 2.0 / 4m 巨台：关闭左右区冗长横幅铭牌，保持下方视野干净
            if (floating)
            {
                if (leftSectionBadge != null && leftSectionBadge.root && leftSectionBadge.root.activeSelf) leftSectionBadge.root.SetActive(false);
                if (rightSectionBadge != null && rightSectionBadge.root && rightSectionBadge.root.activeSelf) rightSectionBadge.root.SetActive(false);
            }

            MapTick(imm, rot, badgeRot, dt, t, zh, grabbing);
        }

        void MapTick(bool imm, Quaternion rot, Quaternion badgeRot, float dt, float t, bool zh, bool grabbing)
        {
            if (mapT.gameObject.activeSelf != imm) mapT.gameObject.SetActive(imm);
            if (!imm)
            {
                mapTouchWas = false;
                viewBtn.Reset();
                if (viewCap && viewCap.gameObject.activeSelf) viewCap.gameObject.SetActive(false);
                if (viewBadge != null && viewBadge.root && viewBadge.root.activeSelf) viewBadge.root.SetActive(false);
                return;
            }
            var mrot = rot * Quaternion.Euler(90f - MapTiltImm, 0f, 0f);
            mapT.SetPositionAndRotation(frame.origin + rot * new Vector3(0f, MapH * 0.5f * Mathf.Sin(MapTiltImm * Mathf.Deg2Rad) + 0.024f, 0.092f), mrot);
            var tex = maps != null && Settings.Era < maps.Length ? maps[Settings.Era] : null;
            mapR.GetPropertyBlock(mpb); if (tex) mpb.SetTexture(MapId, tex); mpb.SetColor(ColorId, Color.white); mapR.SetPropertyBlock(mpb);

            if (viewCap)
            {
                if (!viewCap.gameObject.activeSelf) viewCap.gameObject.SetActive(true);
                bool overlook = !game || !game.tray || game.tray.Overlook;
                viewBtn.Tick(mr, modeLive && !grabbing && dragKind == null, editorCam, remoteWinner == RemoteSlot.ViewHeight, false);
                if (viewBtn.LastRayPoint.HasValue) { ActiveRayHitWorld = viewBtn.LastRayPoint; ActiveRayHand = viewBtn.Hand; }
                viewPress = Mathf.MoveTowards(viewPress, viewBtn.Down || viewBtn.Pressed ? 1f : 0f, dt * 12f);
                viewCap.localPosition = new Vector3(MapW * 0.5f + 0.038f, -0.024f, -0.003f - (viewBtn.Hover && modeLive ? 0.0025f : 0f) + 0.005f * viewPress);
                viewCap.localScale = Vector3.Lerp(viewCap.localScale, Vector3.one * (viewBtn.Hover && modeLive ? 1.10f : 1f), Mathf.Min(1f, dt * 16f));
                var vc = overlook ? new Color(0.82f, 0.58f, 0.22f) : new Color(0.22f, 0.56f, 0.78f);
                Tint(viewCapR, vc * (modeLive ? 1f : 0.45f), vc * (viewBtn.Hover && modeLive ? 0.75f : 0.20f));
                if (viewIconR)
                {
                    if (!viewIconR.gameObject.activeSelf) viewIconR.gameObject.SetActive(true);
                    viewIconR.GetPropertyBlock(mpb);
                    mpb.SetTexture(MainTexId, GetMobaEmblem(7));
                    mpb.SetColor(LegacyColorId, modeLive ? new Color(1f, 0.95f, 0.78f, 0.96f) : new Color(0.8f, 0.78f, 0.72f, 0.6f));
                    viewIconR.SetPropertyBlock(mpb);
                }
                if (viewBtn.Pressed)
                {
                    PinchConsumedThisFrame = true;
                    if (game.sound) game.sound.Cue("stamp");
                    Debug.Log("[WT-IN] deck-view-height");
                    OnViewHeight?.Invoke();
                }
                if (viewBtn.Hover)
                    HoverTipText = overlook
                        ? (zh ? "【城头高点 · 视角切换】点击降下至贴地随军视角" : "[Battlement] Tap to drop to 1.7m ground view")
                        : (zh ? "【贴地平视 · 视角切换】点击登上城头高点俯瞰全盘" : "[Ground 1.7m] Tap to rise to castle battlement");
                Captures |= viewBtn.Hover;
                SetBadge(viewBadge, mapT, new Vector3(MapW * 0.5f + 0.038f, 0.016f, -0.015f), badgeRot,
                    overlook ? (zh ? "城头俯瞰\n切贴地" : "BATTLEMENT\nGROUND") : (zh ? "贴地随军\n登城头" : "GROUND\nWALL"),
                    new Color(0.08f, 0.13f, 0.23f, 0.95f), Color.Lerp(vc, new Color(0.89f, 0.74f, 0.44f), 0.55f));
            }

            Vector3 OnMap(double x, double z, float lift) => new Vector3((float)(x / BoardMap.HalfX) * MapW * 0.5f, (float)(-z / BoardMap.HalfZ) * MapH * 0.5f, -lift);

            int n = 0;
            if (game.Command != null && game.Battle != null)
            {
                foreach (var f in game.Command.Flags())
                {
                    if (n >= dots.Count) { var d = Flat("Dot", mapT, pinMat); dots.Add(d); }
                    var dr = dots[n++]; dr.gameObject.SetActive(true);
                    dr.transform.localPosition = OnMap(f.x, f.z, 0.0006f);
                    dr.transform.localRotation = Quaternion.Euler(0f, 0f, 45f); dr.transform.localScale = Vector3.one * 0.0085f;
                    dr.GetPropertyBlock(mpb); mpb.SetTexture(MapId, Texture2D.whiteTexture);
                    mpb.SetColor(ColorId, f.team == BattleCommand.Me ? new Color(0.35f, 0.65f, 1f) : new Color(1f, 0.3f, 0.22f)); dr.SetPropertyBlock(mpb);
                }
                if (game.Battle.Moba is { } mobaState)
                {
                    foreach (var st in mobaState.Structures)
                    {
                        if (st.Destroyed) continue;
                        if (n >= dots.Count) { var d = Flat("Dot", mapT, pinMat); dots.Add(d); }
                        var dr = dots[n++]; dr.gameObject.SetActive(true);
                        dr.transform.localPosition = OnMap(st.Cx, st.Cz, 0.0005f);
                        dr.transform.localRotation = Quaternion.identity;
                        dr.transform.localScale = Vector3.one * (st.IsCrystal ? 0.0115f : 0.0072f);
                        dr.GetPropertyBlock(mpb); mpb.SetTexture(MapId, Texture2D.whiteTexture);
                        mpb.SetColor(ColorId, st.Team == 0 ? new Color(0.28f, 0.72f, 1f) : new Color(1f, 0.34f, 0.24f));
                        dr.SetPropertyBlock(mpb);
                    }
                    foreach (var cp in mobaState.CapturePoints)
                    {
                        if (n >= dots.Count) { var d = Flat("Dot", mapT, pinMat); dots.Add(d); }
                        var dr = dots[n++]; dr.gameObject.SetActive(true);
                        dr.transform.localPosition = OnMap(cp.Cx, cp.Cz, 0.0008f);
                        dr.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                        float capPulse = System.Math.Abs(cp.Progress) > 0.08 && cp.Owner < 0 ? 1f + 0.16f * Mathf.Sin(t * 5f) : 1f;
                        dr.transform.localScale = Vector3.one * ((cp.Id == "center_spring" ? 0.0098f : 0.0080f) * capPulse);
                        var ac = cp.Owner == 0 ? new Color(0.28f, 0.88f, 1f)
                               : cp.Owner == 1 ? new Color(1f, 0.28f, 0.22f)
                               : new Color(0.95f, 0.80f, 0.34f);
                        dr.GetPropertyBlock(mpb); mpb.SetTexture(MapId, Texture2D.whiteTexture);
                        mpb.SetColor(ColorId, ac); dr.SetPropertyBlock(mpb);
                    }
                }
            }
            for (int i = n; i < dots.Count; i++) dots[i].gameObject.SetActive(false);

            var eye = Eye; var board = game.board;
            var lp = board.InverseTransformPoint(eye.position) / BoardMap.Yard;
            var lf = board.InverseTransformDirection(eye.forward); lf.y = 0;
            pin.localPosition = OnMap(Mathf.Clamp(-lp.x, -BoardMap.HalfX, BoardMap.HalfX), Mathf.Clamp(lp.z, -BoardMap.HalfZ, BoardMap.HalfZ), 0.0012f);
            pin.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(lf.x, -lf.z) * Mathf.Rad2Deg);
            float pulse = 1f + 0.12f * Mathf.Sin(t * 4f);
            pin.localScale = new Vector3(0.012f, 0.02f, 1f) * pulse;
            var pr = pin.GetComponent<Renderer>(); pr.GetPropertyBlock(mpb); mpb.SetTexture(MapId, Texture2D.whiteTexture); mpb.SetColor(ColorId, new Color(1f, 0.82f, 0.35f)); pr.SetPropertyBlock(mpb);

            bool touch = false; Vector2 at = default;
            bool nearMapHand = false;
            if (mr && mr.Active)
            {
                for (int i = 0; i < 2; i++)
                {
                    var h = i == 0 ? mr.Left : mr.Right;
                    if (!h.tracked) continue;
                    var p = mapT.InverseTransformPoint(h.pinch ? h.pinchPoint : h.indexTip);
                    if (Mathf.Abs(p.x) < MapW * 0.5f + 0.04f && Mathf.Abs(p.y) < MapH * 0.5f + 0.04f && Mathf.Abs(p.z) < 0.12f)
                        nearMapHand = true;
                    bool inside = Mathf.Abs(p.x) < MapW * 0.5f && Mathf.Abs(p.y) < MapH * 0.5f;
                    if (inside && Mathf.Abs(p.z) < 0.05f) Captures = true;
                    bool hit = inside && (h.pinch ? (i == 0 ? mr.PinchDownL : mr.PinchDownR) && Mathf.Abs(p.z) < 0.03f : p.z > -0.012f && p.z < 0.03f);
                    if (hit) { touch = true; at = new Vector2(p.x, p.y); }
                }
                // 接入眼动 / 手柄激光 / 远距射线点击小地图（无近手占图或处于手柄模式时生效）
                if (!touch && (mr.ControllerMode || !nearMapHand) && remoteWinner == RemoteSlot.None)
                {
                    mr.Pointers(remoteRays);
                    foreach (var ray in remoteRays)
                    {
                        var o = mapT.InverseTransformPoint(ray.origin);
                        var v = mapT.InverseTransformVector(ray.direction);
                        if (Mathf.Abs(v.z) <= 1e-5f) continue;
                        float k = -o.z / v.z;
                        if (k <= 0f) continue;
                        var p = o + v * k;
                        if (Mathf.Abs(p.x) >= MapW * 0.5f || Mathf.Abs(p.y) >= MapH * 0.5f) continue;
                        Vector3 hitWorld = mapT.TransformPoint(new Vector3(p.x, p.y, -0.002f));
                        float worldDist = Vector3.Distance(ray.origin, hitWorld);
                        if (worldDist <= 0.10f || worldDist >= 2.5f) continue;
                        Captures = true;
                        if (!ActiveRayHitWorld.HasValue)
                        {
                            ActiveRayHitWorld = hitWorld;
                            ActiveRayHand = mr.ControllerMode ? (mr.LastPointerHand >= 0 ? mr.LastPointerHand : 1) : -1;
                        }
                        if (mr.PinchDown)
                        {
                            int ph = mr.PinchDownR ? 1 : (mr.PinchDownL ? 0 : (mr.LastPointerHand >= 0 ? mr.LastPointerHand : 1));
                            if (mr.ControllerMode) mr.Haptic(ph, 0.18f, 0.03f);
                            touch = true;
                            at = new Vector2(p.x, p.y);
                            mapAwayT = 9f;
                            PinchConsumedThisFrame = true;
                        }
                        break;
                    }
                }
            }
            else if (editorCam && UnityEngine.InputSystem.Mouse.current != null && UnityEngine.InputSystem.Mouse.current.leftButton.wasPressedThisFrame)
            {
                var ray = FlyCam.View(editorCam).ScreenPointToRay(UnityEngine.InputSystem.Mouse.current.position.ReadValue());
                var o = mapT.InverseTransformPoint(ray.origin); var v = mapT.InverseTransformVector(ray.direction);
                if (Mathf.Abs(v.z) > 1e-5f) { float k = -o.z / v.z; var p = o + v * k; if (k > 0 && Mathf.Abs(p.x) < MapW * 0.5f && Mathf.Abs(p.y) < MapH * 0.5f) { touch = true; at = new Vector2(p.x, p.y); mapAwayT = 9f; } }
            }
            if (touch && !mapTouchWas && mapAwayT > 0.3f && Time.time - mapPickT > 0.8f && modeLive)
            {
                mapPickT = Time.time;
                double sx = at.x / (MapW * 0.5f) * BoardMap.HalfX, sz = -at.y / (MapH * 0.5f) * BoardMap.HalfZ;
                if (game.sound) game.sound.Cue("select");
                Debug.Log($"[WT-IN] deck-map {sx:0},{sz:0}");
                OnMapPick?.Invoke(sx, sz);
            }
            if (touch) mapAwayT = 0f; else mapAwayT += Time.deltaTime;
            mapTouchWas = touch;
        }

        void Tint(Renderer[] rs, Color col, Color emis)
        {
            if (rs == null) return;
            col.a = 1f;
            if (BoardLook.Grim) { TintGrim(rs, col, emis); return; }
            foreach (var r in rs)
            {
                if (!r) continue;
                r.GetPropertyBlock(mpb);
                if (r.name.StartsWith("Glow")) { mpb.SetColor(ColorId, new Color(0.08f, 0.07f, 0.06f, 1f) + emis * 0.55f); mpb.SetColor(EmisId, emis * 1.85f); }
                else if (r.sharedMaterial == matGold) { mpb.SetColor(ColorId, new Color(0.68f, 0.53f, 0.24f)); mpb.SetColor(EmisId, emis * 0.16f); }
                else if (r.sharedMaterial == matSteel) { mpb.SetColor(ColorId, new Color(0.48f, 0.54f, 0.65f)); mpb.SetColor(EmisId, emis * 0.14f); }
                else if (r.sharedMaterial == matStone || r.sharedMaterial == matWood) { mpb.SetColor(ColorId, new Color(0.20f, 0.22f, 0.28f)); mpb.SetColor(EmisId, emis * 0.06f); }
                else if (ringMat && r.sharedMaterial != capMat && r.sharedMaterial != switchMat && r.sharedMaterial != glow && r.sharedMaterial != matCrystal && r.sharedMaterial != matEnamel) { mpb.SetColor(ColorId, col); mpb.SetColor(EmisId, emis * 0.12f); }
                else { mpb.SetColor(ColorId, col); mpb.SetColor(EmisId, emis * 0.65f); }
                r.SetPropertyBlock(mpb);
            }
        }

        /// <summary>写实涂装版的按钮着色：帽面 = 黑曜石 / 炮铜（只透一点功能色），功能色走金属色环，自发光收成暗处才看得出的符文微光。</summary>
        void TintGrim(Renderer[] rs, Color col, Color emis)
        {
            var tone = GrimTone(col);
            var faint = GrimTone(emis);
            foreach (var r in rs)
            {
                if (!r) continue;
                r.GetPropertyBlock(mpb);
                var sm = r.sharedMaterial;
                if (r.name.StartsWith("Glow")) { mpb.SetColor(ColorId, new Color(0.05f, 0.045f, 0.04f, 1f) + faint * 0.35f); mpb.SetColor(EmisId, faint * 0.9f); }
                else if (sm == matGold) { mpb.SetColor(ColorId, Color.Lerp(GrimBronze, tone, 0.45f)); mpb.SetColor(EmisId, faint * 0.08f); }
                else if (sm == matSteel) { mpb.SetColor(ColorId, GrimGunmetal); mpb.SetColor(EmisId, faint * 0.06f); }
                else if (sm == matStone || sm == matWood) { mpb.SetColor(ColorId, GrimObsidian); mpb.SetColor(EmisId, Color.black); }
                else if (ringMat && sm != capMat && sm != switchMat && sm != glow && sm != matCrystal && sm != matEnamel) { mpb.SetColor(ColorId, Color.Lerp(GrimBronze, tone, 0.5f)); mpb.SetColor(EmisId, faint * 0.08f); }
                else { mpb.SetColor(ColorId, Color.Lerp(new Color(0.13f, 0.13f, 0.14f), tone, 0.22f)); mpb.SetColor(EmisId, faint * 0.2f); }
                r.SetPropertyBlock(mpb);
            }
        }

        // ------------------------------------------------------------ 方案 A：奇幻 3D MOBA 战略台

        static BadgeCard MakeBadge(string name, Transform parent, float w, float h, int fontSize, Font font, Material uiMat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 55;
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(w, h);
            rt.localScale = Vector3.one * 0.00046f;

            var bGo = new GameObject("Border");
            var brt = bGo.AddComponent<RectTransform>(); brt.SetParent(rt, false); brt.sizeDelta = new Vector2(w, h);
            var border = bGo.AddComponent<Image>(); border.color = new Color(0.89f, 0.74f, 0.44f, 0.96f); border.material = uiMat; border.raycastTarget = false;
            if (badgeBorderSprite) border.sprite = badgeBorderSprite;

            var bgGo = new GameObject("Bg");
            var bgrt = bgGo.AddComponent<RectTransform>(); bgrt.SetParent(rt, false); bgrt.sizeDelta = new Vector2(w - 2f, h - 2f);
            var bg = bgGo.AddComponent<Image>(); bg.color = new Color(0.065f, 0.09f, 0.16f, 0.94f); bg.material = uiMat; bg.raycastTarget = false;
            if (badgeBgSprite) bg.sprite = badgeBgSprite;

            var tGo = new GameObject("Text");
            var trt = tGo.AddComponent<RectTransform>(); trt.SetParent(rt, false); trt.sizeDelta = new Vector2(w - 8f, h - 6f);
            var txt = tGo.AddComponent<Text>();
            txt.font = font; txt.fontSize = fontSize; txt.alignment = TextAnchor.MiddleCenter;
            txt.color = BoardLook.Grim ? GrimParchment : new Color(0.97f, 0.94f, 0.86f, 1f); txt.material = uiMat; txt.raycastTarget = false;
            txt.resizeTextForBestFit = true; txt.resizeTextMinSize = 11; txt.resizeTextMaxSize = fontSize;

            go.SetActive(false);
            return new BadgeCard { root = go, bg = bg, border = border, text = txt };
        }

        Quaternion ComputeUnifiedBadgeRot(Transform eye, Quaternion deckRot)
        {
            if (!eye) return deckRot;
            Vector3 right = deckRot * Vector3.right;
            Vector3 look = Vector3.ProjectOnPlane(frame.origin - eye.position, right);
            if (look.sqrMagnitude < 1e-5f) look = deckRot * Vector3.forward;
            return Quaternion.LookRotation(look.normalized, Vector3.up);
        }

        static void SetBadge(BadgeCard card, Transform parent, Vector3 localPos, Quaternion badgeRot, string txt, Color bgCol, Color borderCol)
        {
            if (card == null || !card.root) return;
            if (!card.root.activeSelf) card.root.SetActive(true);
            var tr = card.root.transform;
            tr.SetPositionAndRotation(parent.TransformPoint(localPos), badgeRot);
            if (card.lastText != txt) { card.lastText = txt; card.text.text = KeyHint.Strip(txt); }
            if (card.lastBg != bgCol)
            {
                card.lastBg = bgCol;
                if (BoardLook.Grim)
                {
                    // 写实：黑铁底 + 做旧暗金细框（状态色只透一点，选中 / 可造 / 就绪仍分得清）
                    var bg = Color.Lerp(GrimBadgeIron, bgCol, 0.28f); bg.a = bgCol.a;
                    var bd = Color.Lerp(GrimAgedGold, GrimTone(borderCol), 0.45f); bd.a = borderCol.a;
                    card.bg.color = bg; card.border.color = bd;
                }
                else { card.bg.color = bgCol; card.border.color = borderCol; }
            }
        }

        void HideMobaBadges()
        {
            for (int i = 0; i < mobaBadges.Length; i++)
                if (mobaBadges[i] != null && mobaBadges[i].root && mobaBadges[i].root.activeSelf)
                    mobaBadges[i].root.SetActive(false);
            if (leftSectionBadge != null && leftSectionBadge.root && leftSectionBadge.root.activeSelf)
                leftSectionBadge.root.SetActive(false);
            if (rightSectionBadge != null && rightSectionBadge.root && rightSectionBadge.root.activeSelf)
                rightSectionBadge.root.SetActive(false);
            if (viewBadge != null && viewBadge.root && viewBadge.root.activeSelf)
                viewBadge.root.SetActive(false);
        }

        void ClearDrag()
        {
            dragKind = null; dragHand = -1; dragByRay = false; dragMoved = false; dragDropSim = null;
            dragDropHist.Clear();
            if (dragOrb && dragOrb.gameObject.activeSelf) dragOrb.gameObject.SetActive(false);
            if (dragBeam && dragBeam.enabled) dragBeam.enabled = false;
        }

        /// <summary>MOBA 左侧托架：1:1 亲临开关 + 4 支主力军团微缩棋座（存活点选/拖拽调度；全灭且满35功可直接点击或拖拽重召复活）。</summary>
        void MobaLeftTick(Transform eye, Quaternion rot, Quaternion badgeRot, MobaState moba, bool mobaFight, float dt, float t, bool zh, bool grabbing, bool imm)
        {
            var cmd = game.Command;
            // 最左端保留 1:1 亲临战阵按钮（仅 XR 启用）
            bool modeOn = mr && mr.Active;
            if (modeCap.gameObject.activeSelf != modeOn) modeCap.gameObject.SetActive(modeOn);
            if (modeOn)
            {
                modeBtn.Tick(mr, modeLive && !grabbing && dragKind == null, editorCam, remoteWinner == RemoteSlot.Mode, false);
                if (modeBtn.LastRayPoint.HasValue) { ActiveRayHitWorld = modeBtn.LastRayPoint; ActiveRayHand = modeBtn.Hand; }
                modePress = Mathf.MoveTowards(modePress, modeBtn.Down || modeBtn.Pressed ? 1f : 0f, dt * 12f);
                modeCap.localPosition = new Vector3(MobaModeX, 0.012f + (modeBtn.Hover && modeLive ? 0.0025f : 0f) - 0.005f * modePress, 0f);
                modeCap.localScale = Vector3.Lerp(modeCap.localScale, Vector3.one * (modeBtn.Hover && modeLive ? 1.10f : 1f), Mathf.Min(1f, dt * 16f));
                var c = imm ? new Color(0.78f, 0.56f, 0.18f) : RoomTable ? new Color(0.20f, 0.68f, 0.54f) : new Color(0.20f, 0.46f, 0.76f);
                Tint(modeCapR, c * (modeLive ? 1f : 0.45f), c * (modeBtn.Hover && modeLive ? 0.75f : 0.18f));
                if (modeIconR)
                {
                    if (!modeIconR.gameObject.activeSelf) modeIconR.gameObject.SetActive(true);
                    modeIconR.GetPropertyBlock(mpb);
                    mpb.SetTexture(MainTexId, GetMobaEmblem(7));
                    mpb.SetColor(LegacyColorId, modeLive ? new Color(1f, 0.95f, 0.78f, 0.96f) : new Color(0.8f, 0.78f, 0.72f, 0.6f));
                    modeIconR.SetPropertyBlock(mpb);
                }
                if (modeLabel) modeLabel.gameObject.SetActive(false);
                if (modeBtn.Pressed) { PinchConsumedThisFrame = true; if (game.sound) game.sound.Cue("stamp"); Debug.Log("[WT-IN] deck-mode"); OnMode?.Invoke(); }
                if (modeBtn.Hover && modeLive)
                    HoverTipText = imm
                        ? (zh ? "【返回桌面】缩小回案头微缩沙盘（MR 透视）" : "[Table Scale] Shrink back to tabletop diorama")
                        : RoomTable
                        ? (zh ? "【1:1 全沉浸】进入战锤暮色苍穹 + 城头/贴地双视角" : "[1:1 Immersive] Enter full-scale Warhammer battlefield")
                        : (zh ? "【4m MR巨台】铺满真实房间地板的大型战锤实体地台" : "[4m Floor Diorama] Expand onto the real room floor");
                Captures |= modeBtn.Hover;
                string modeBadgeTxt = imm ? (zh ? "返回\n桌面" : "TABLE\nSCALE")
                                    : RoomTable ? (zh ? "1:1\n全沉浸" : "1:1\nSCALE")
                                    : (zh ? "4m巨台\nMR地板" : "4M MR\nFLOOR");
                SetBadge(mobaBadges[9], leftPod, new Vector3(MobaModeX, 0.044f, 0.024f), badgeRot,
                    modeBadgeTxt,
                    new Color(0.08f, 0.13f, 0.23f, 0.95f), new Color(0.89f, 0.74f, 0.44f, 0.96f));
            }
            else if (mobaBadges[9] != null && mobaBadges[9].root && mobaBadges[9].root.activeSelf)
            {
                mobaBadges[9].root.SetActive(false);
            }

            var eco = moba?.Economy != null ? moba.Economy[0] : null;
            int tier = eco?.TechTier ?? 1;
            int alivePop = game.Battle != null ? game.Battle.CountAlive(0, excludeRouted: true) : 0;
            var squadXs = modeOn ? SquadXsXr : SquadXsDesktop;
            string[] shortNames = zh ? new[] { "步锤", "远程", "奇兵", "枪阵" } : new[] { "Siege", "Range", "Raid", "Spear" };
            for (int i = 0; i < 4; i++)
            {
                var sq = squadPed[i];
                if (!sq) continue;
                if (!sq.gameObject.activeSelf) sq.gameObject.SetActive(true);

                string grp = SquadGroups[i];
                int aliveCnt = cmd != null ? cmd.CountGroup(grp) : 0;
                bool alive = aliveCnt > 0;
                var ld = moba?.Loadouts != null && moba.Loadouts.Length > 0 ? moba.Loadouts[0] : null;
                var rec = TeamEconomy.GetTrainRecipe(0, SquadReviveKinds[i], tier, ld);
                int trainCost = Mathf.RoundToInt((float)rec.Cost);
                bool popOk = alivePop + rec.TroopIds.Length <= TeamEconomy.PopCap;
                bool canRevive = !alive && mobaFight && eco != null && eco.Gold >= rec.Cost && popOk;
                bool liveSlot = (alive || canRevive) && !grabbing && dragKind == null;
                bool selected = alive && cmd != null && cmd.Selected.Contains(grp);
                string stanceShort = cmd != null ? cmd.StanceShortZh(grp) : (zh ? "守" : "GRD");

                bool hov, tap; int pinch; Vector3 sp;
                ProbeMobaSlot(5 + i, squadCapT[i], 0.022f, liveSlot, true, dt, RemoteSlot.Squad0 + i, out hov, out tap, out pinch, out sp, out bool byRay5);
                if (pinch >= 0)
                {
                    string dragId = alive ? ("squad:" + grp) : SquadReviveKinds[i];
                    StartDrag(dragId, pinch, sp, alive ? SquadCols[i] : new Color(0.98f, 0.80f, 0.26f), byRay5);
                }
                else if (tap)
                {
                    squadFlash[i] = t;
                    if (alive)
                    {
                        if (game.sound) game.sound.Cue("select");
                        OnMobaSelectSquad?.Invoke(grp);
                        Debug.Log($"[WT-IN] moba-deck-squad-tap {grp}");
                    }
                    else if (canRevive)
                    {
                        if (game.sound) game.sound.Cue("stamp");
                        OnMobaSummon?.Invoke(SquadReviveKinds[i], game ? game.PreferredSummonLane : -1);
                        Debug.Log($"[WT-IN] moba-deck-squad-revive {SquadReviveKinds[i]}");
                    }
                }
                Captures |= hov;
                if (hov)
                {
                    HoverTipText = alive
                        ? i switch
                        {
                            0 => zh ? $"【步兵/攻城[{stanceShort}]】盾卫抗塔+重锤2.4倍拆塔 · 点选/拖拽调度 · [H]切姿态" : $"[Infantry/{stanceShort}] Guard tanks + Hammer sieges towers · [H] Stance",
                            1 => zh ? $"【远程/弩手[{stanceShort}]】高地穿甲齐射，进草自动[潜]不破隐 · 点选/拖拽 · [H]切姿态" : $"[Ranged/{stanceShort}] High-ground armor-piercing · Holds ambush in bush",
                            2 => zh ? $"【高机动奇兵[{stanceShort}]】快占3资源点、草丛隐蔽切后排 · [H]切姿态" : $"[Raider/{stanceShort}] Capture points, brush ambush & flank · [H] Stance",
                            _ => zh ? $"【反骑枪阵[{stanceShort}]】架枪定身敌骑、卡路口占点 · 点选/拖拽 · [H]切姿态" : $"[Spearwall/{stanceShort}] Roots charging cavalry & holds chokepoints",
                        }
                        : i switch
                        {
                            0 => zh ? $"【招募{rec.NameZh}({trainCost}金)】点击或拖入己方半场招募前排攻坚分队" : $"[Train {rec.NameEn} ({trainCost}G)] Click or drag onto friendly ground",
                            1 => zh ? $"【招募{rec.NameZh}({trainCost}金)】点击或拖入己方半场补充远程高地火力" : $"[Train {rec.NameEn} ({trainCost}G)] Click or drag onto friendly ground",
                            2 => zh ? $"【招募{rec.NameZh}({trainCost}金)】点击或拖入己方半场招募高机动奇兵" : $"[Train {rec.NameEn} ({trainCost}G)] Click or drag onto friendly ground",
                            _ => zh ? $"【招募{rec.NameZh}({trainCost}金)】点击或拖入己方半场补齐反骑长枪方阵" : $"[Train {rec.NameEn} ({trainCost}G)] Click or drag onto friendly ground",
                        };
                }

                bool draggingThis = dragKind == "squad:" + grp || (!alive && dragKind == SquadReviveKinds[i]);
                squadPress[i] = Mathf.MoveTowards(squadPress[i], tap ? 1f : draggingThis ? 0.5f : 0f, dt * 12f);
                float lift = selected ? 0.0045f : (hov && (alive || canRevive) ? 0.003f : 0f);
                sq.localPosition = new Vector3(squadXs[i], 0.008f + lift - 0.004f * squadPress[i], 0f);
                squadCapT[i].localScale = Vector3.Lerp(squadCapT[i].localScale, Vector3.one * ((hov || draggingThis) && liveSlot ? 1.10f : 1f), Mathf.Min(1f, dt * 16f));

                float flash = Mathf.Clamp01(1f - (t - squadFlash[i]) / 0.55f);
                var sc = SquadCols[i];
                if (alive)
                    Tint(squadRends[i], sc * (selected || hov || draggingThis ? 1.32f : 1.02f),
                        sc * ((selected ? 0.85f : 0.34f) + (hov || draggingThis ? 0.65f : 0f) + 1.1f * flash));
                else if (canRevive)
                {
                    var rc = new Color(0.96f, 0.76f, 0.24f);
                    float pulse = 0.48f + 0.35f * Mathf.Sin(t * 4.5f + i);
                    Tint(squadRends[i], rc * (hov || draggingThis ? 1.25f : 0.98f), rc * (pulse + (hov || draggingThis ? 0.6f : 0f) + 1.2f * flash));
                }
                else
                {
                    Tint(squadRends[i], Color.Lerp(sc, new Color(0.22f, 0.23f, 0.26f), 0.72f), Color.black);
                }

                if (squadEmblem[i])
                {
                    if (emblemUnlitMat && squadEmblem[i].sharedMaterial != emblemUnlitMat)
                        squadEmblem[i].sharedMaterial = emblemUnlitMat;
                    squadEmblem[i].GetPropertyBlock(mpb);
                    mpb.SetTexture(MainTexId, GetMobaEmblem(SquadEmblemIds[i]));
                    Color ec = alive ? Color.Lerp(Color.white, sc, selected ? 0.12f : 0.25f)
                             : canRevive ? new Color(1.0f, 0.88f, 0.42f, 0.98f)
                             : new Color(0.58f, 0.56f, 0.52f, 0.62f);
                    mpb.SetColor(LegacyColorId, ec);
                    squadEmblem[i].SetPropertyBlock(mpb);
                }

                string txt = alive
                    ? $"{shortNames[i]}·{aliveCnt}[{stanceShort}]"
                    : canRevive ? (zh ? $"★造{shortNames[i]}\n{trainCost}金" : $"★{shortNames[i]}\n{trainCost}G") : (zh ? $"{shortNames[i]}阵亡\n{trainCost}金造" : $"{shortNames[i]}\n{trainCost}G");
                Color badgeBg = selected ? new Color(0.14f, 0.24f, 0.36f, 0.96f)
                    : canRevive ? new Color(0.22f, 0.16f, 0.05f, 0.95f)
                    : new Color(0.07f, 0.10f, 0.17f, 0.92f);
                Color badgeBorder = selected || canRevive ? new Color(1.0f, 0.86f, 0.36f, 1f)
                    : (alive ? Color.Lerp(sc, new Color(0.89f, 0.74f, 0.44f), 0.5f) : new Color(0.45f, 0.46f, 0.50f, 0.8f));
                SetBadge(mobaBadges[5 + i], leftPod, new Vector3(squadXs[i], 0.074f, 0.006f), badgeRot, txt, badgeBg, badgeBorder);
            }
            bool eraRow = !mobaFight && !hideEras;   // 布阵期左台前缘保留「转换战场」5 时代风格切换排
            if (eraRow)
                SetBadge(leftSectionBadge, leftPod, new Vector3(LeftShellCenterX, 0.002f, -0.086f), badgeRot,
                    zh ? "⚔ 转换战场 · 点小人或铭牌（开战前）" : "⚔ SWITCH ERA · TAP FIGURE OR TAG",
                    new Color(0.16f, 0.11f, 0.04f, 0.94f), new Color(0.92f, 0.76f, 0.36f, 0.95f));
            else
                SetBadge(leftSectionBadge, leftPod, new Vector3(LeftShellCenterX, 0.004f, -0.052f), badgeRot,
                    zh ? "◈ 现役军团 · 点选/拖拽" : "◈ SQUADS · SELECT/DRAG",
                    new Color(0.055f, 0.085f, 0.155f, 0.94f), new Color(0.56f, 0.74f, 0.96f, 0.92f));
        }

        /// <summary>MOBA 布阵期：左台前缘的「转换战场」时代小人横排（5 时代换整套兵种与布景）。开战后收起，不打断对局。</summary>
        void MobaEraTick(Quaternion badgeRot, float dt, float t, bool zh, bool grabbing)
        {
            bool show = !orderLive && !hideEras;   // orderLive = 已开战
            if (!show)
            {
                for (int i = 0; i < Settings.Eras; i++)
                {
                    if (eraPed[i] && eraPed[i].gameObject.activeSelf) eraPed[i].gameObject.SetActive(false);
                    if (eraLabel[i] && eraLabel[i].gameObject.activeSelf) eraLabel[i].gameObject.SetActive(false);
                    if (mobaBadges[12 + i] != null && mobaBadges[12 + i].root && mobaBadges[12 + i].root.activeSelf)
                        mobaBadges[12 + i].root.SetActive(false);
                    if (eraTagHit[i] && eraTagHit[i].gameObject.activeSelf) eraTagHit[i].gameObject.SetActive(false);
                    if (eraTagBtn[i] != null) eraTagBtn[i].Reset();
                    if (eraBtn[i] != null) eraBtn[i].Reset();
                }
                return;
            }

            bool live = eraLive && !grabbing && dragKind == null;
            int armNow = eraArm >= 0 && t - eraArmT < EraArmWindow ? eraArm : -1;   // 已点亮、等第二下
            if (armNow >= 0)
                SetBadge(leftSectionBadge, leftPod, new Vector3(LeftShellCenterX, 0.002f, -0.086f), badgeRot,
                    zh ? $"⚔ 再点一次「{EraShortZh[armNow]}」确认转换" : $"⚔ TAP 「{EraShortEn[armNow]}」AGAIN TO CONFIRM",
                    new Color(0.34f, 0.14f, 0.03f, 0.96f), new Color(1f, 0.70f, 0.26f, 1f));
            int hoverNow = -1;
            for (int i = 0; i < Settings.Eras; i++)
            {
                var ped = eraPed[i]; if (!ped) continue;
                bool ready = Settings.Ready(i);
                if (ped.gameObject.activeSelf != ready) ped.gameObject.SetActive(ready);
                var tagHit = eraTagHit[i];
                if (tagHit && tagHit.gameObject.activeSelf != ready) tagHit.gameObject.SetActive(ready);
                if (!ready) continue;
                if (eraLabel[i] && eraLabel[i].gameObject.activeSelf) eraLabel[i].gameObject.SetActive(false);   // 斜铭牌让位给悬浮时代条
                bool cur = i == Settings.Era;
                float x = EraMobaX0 + i * EraMobaStep;
                var b = eraBtn[i]; var tb = eraTagBtn[i];
                // 铭牌按压点 = 铭牌中心，法线朝上（手指从上往下按、从正面往里戳都算，见 PokeButton 的按压范围）
                if (tagHit) tagHit.SetLocalPositionAndRotation(new Vector3(x, 0.005f, EraMobaZ - 0.020f), Quaternion.identity);
                b.Tick(mr, live && !cur, editorCam, remoteWinner == RemoteSlot.Era0 + i, false);
                if (tb != null) tb.Tick(mr, live && !cur, editorCam, false, false);   // 远距射线已由同一个 Era 槽位交给小人那颗按钮，铭牌只管近手
                bool hov = b.Hover || (tb != null && tb.Hover), down = b.Down || (tb != null && tb.Down), pressed = b.Pressed || (tb != null && tb.Pressed);
                if (b.LastRayPoint.HasValue) { ActiveRayHitWorld = b.LastRayPoint; ActiveRayHand = b.Hand; }
                if (hov && !cur && live) hoverNow = i;
                eraMobaPress[i] = Mathf.MoveTowards(eraMobaPress[i], down || pressed ? 1f : 0f, dt * 12f);
                eraPop[i] = Mathf.MoveTowards(eraPop[i], cur ? 1f : hov && live ? 0.5f : 0f, dt * 7f);
                ped.localPosition = new Vector3(x, 0.008f + 0.004f * eraPop[i] - 0.004f * eraMobaPress[i], EraMobaZ);
                ped.localRotation = Quaternion.identity;
                float dim = cur ? 1f : live ? 0.74f : 0.46f;
                Tint(pedRends[i], new Color(dim, dim, dim),
                    cur ? new Color(0.50f, 0.36f, 0.12f) : hov && live ? new Color(0.26f, 0.21f, 0.10f) : Color.black);
                if (eraRends[i] != null)
                    foreach (var r in eraRends[i]) { if (!r) continue; r.GetPropertyBlock(mpb); mpb.SetColor(ColorId, new Color(dim, dim, dim, 1f)); r.SetPropertyBlock(mpb); }
                Idle(i, dt);
                string nm = (zh ? EraShortZh : EraShortEn)[i];
                bool armed = eraArm == i && t - eraArmT < EraArmWindow;
                SetBadge(mobaBadges[12 + i], leftPod, new Vector3(x, 0.005f, EraMobaZ - 0.020f), badgeRot,
                    cur ? "★" + nm : armed ? (zh ? "再点确认" : "AGAIN") : nm,
                    cur ? new Color(0.30f, 0.21f, 0.06f, 0.96f) : armed ? new Color(0.42f, 0.20f, 0.04f, 0.96f) : hov && live ? new Color(0.12f, 0.15f, 0.24f, 0.94f) : new Color(0.06f, 0.09f, 0.16f, 0.90f),
                    cur ? new Color(1f, 0.86f, 0.38f, 1f) : armed ? new Color(1f, 0.62f, 0.22f, 1f) : hov && live ? new Color(0.95f, 0.85f, 0.55f, 1f) : live ? new Color(0.60f, 0.65f, 0.74f, 0.90f) : new Color(0.36f, 0.40f, 0.48f, 0.80f));
                if (hov && live)
                    HoverTipText = zh
                        ? $"【转换战场 · {EraShortZh[i]}】整座沙盘、全军兵种与布景换成「{EraShortZh[i]}」风格；布阵期可换，开战后锁定"
                        : $"[Switch Era · {EraShortEn[i]}] Rebuild the table, troops and scenery in this style; before battle only";
                if (pressed)
                {
                    PinchConsumedThisFrame = true;
                    string via = tb != null && tb.Pressed ? " tag" : b.LastRayPoint.HasValue ? " ray" : " fig";   // ray = 远距注视/激光 + 捏合
                    if (down && !armed)   // 手指戳：先点亮“再点确认”
                    {
                        eraArm = i; eraArmT = t;
                        if (game.sound) game.sound.Cue("select");
                        Debug.Log("[WT-IN] deck-era-arm " + i + via);
                    }
                    else
                    {
                        eraArm = -1;
                        pickT = t; pickEra = i;
                        if (game.sound) game.sound.Cue("stamp");
                        Debug.Log("[WT-IN] deck-era " + i + via);
                        OnEra?.Invoke(i);
                    }
                }
                Captures |= hov && live;
            }
            if (hoverNow != hoverWas) { if (hoverNow >= 0 && game.sound) game.sound.Cue("hover"); hoverWas = hoverNow; }
        }

        /// <summary>MOBA 右侧与正中天剑/双辅翼：中台左翼三态姿态、右翼科技升本、正中天剑，右台全时段 4 兵种军费造兵（支持拖放分路）。</summary>
        void MobaRightTick(Transform eye, MobaState moba, Quaternion rot, Quaternion badgeRot, float dt, float t, bool zh, bool grabbing, bool mobaFight)
        {
            if (mobaLaneCap && !mobaLaneCap.gameObject.activeSelf) mobaLaneCap.gameObject.SetActive(true);
            for (int i = 0; i < 3; i++)
            {
                if (orderLabel[i] && orderLabel[i].gameObject.activeSelf) orderLabel[i].gameObject.SetActive(false);
            }

            var cmd = game.Command;
            var eco = moba.Economy != null ? moba.Economy[0] : null;
            int tier = eco?.TechTier ?? 1;
            int alivePop = game.Battle != null ? game.Battle.CountAlive(0, excludeRouted: true) : 0;

            double merit = moba.Merit[0];
            int meritInt = Mathf.FloorToInt((float)merit);
            bool ultReady = mobaFight && merit >= MobaState.UltimateCost;
            if (ultReady && !ultReadyWas && game.sound) game.sound.Cue("select");
            ultReadyWas = ultReady;

            // ① 中台辅翼：左翼三态姿态钮（StanceCap）+ 右翼科技升本钮（TechCap）
            bool showWings = mainPod && mainPod.gameObject.activeSelf;
            if (mobaStanceBase && mobaStanceBase.gameObject.activeSelf != showWings) mobaStanceBase.gameObject.SetActive(showWings);
            if (mobaStanceCap && mobaStanceCap.gameObject.activeSelf != showWings) mobaStanceCap.gameObject.SetActive(showWings);
            if (mobaTechBase && mobaTechBase.gameObject.activeSelf != showWings) mobaTechBase.gameObject.SetActive(showWings);
            if (mobaTechCap && mobaTechCap.gameObject.activeSelf != showWings) mobaTechCap.gameObject.SetActive(showWings);

            if (showWings)
            {
                // ── 左辅翼：三态交战姿态切换（Guard 守 / StealthHold 潜 / Aggressive 攻）
                UnitStance curStance = UnitStance.Guard;
                if (cmd != null)
                {
                    string pickGrp = null;
                    foreach (var sg in cmd.Selected) if (cmd.CountGroup(sg) > 0) { pickGrp = sg; break; }
                    if (pickGrp == null) foreach (var sg in SquadGroups) if (cmd.CountGroup(sg) > 0) { pickGrp = sg; break; }
                    if (pickGrp != null) curStance = cmd.StanceOf(pickGrp);
                }

                bool hovS, tapS; int pinchS; Vector3 spS;
                ProbeMobaSlot(10, mobaStanceCap, 0.019f, !grabbing && dragKind == null, false, dt, RemoteSlot.Stance, out hovS, out tapS, out pinchS, out spS, out _);
                if (tapS || pinchS >= 0)
                {
                    mobaStanceFlash = t;
                    if (game.sound) game.sound.Cue("select");
                    OnMobaCycleStance?.Invoke();
                    Debug.Log("[WT-IN] moba-deck-stance-cycle");
                }
                Captures |= hovS;
                if (hovS)
                {
                    HoverTipText = zh
                        ? "【三态姿态 [H]】守(原地警戒不冲阵) → 潜(草丛静默绝不破隐) → 攻(主动推进索敌)"
                        : "[Stance [H]] Guard (hold position) → Stealth (never auto-break in bush) → Attack";
                }
                mobaStancePress = Mathf.MoveTowards(mobaStancePress, tapS ? 1f : 0f, dt * 12f);
                mobaStanceCap.localPosition = new Vector3(-MobaAuxOffsetX, 0.0115f + (hovS ? 0.003f : 0f) - 0.005f * mobaStancePress, 0f);
                mobaStanceCap.localScale = Vector3.Lerp(mobaStanceCap.localScale, Vector3.one * (hovS ? 1.10f : 1f), Mathf.Min(1f, dt * 16f));
                var stCol = curStance switch
                {
                    UnitStance.Aggressive => new Color(0.92f, 0.42f, 0.16f),
                    UnitStance.StealthHold => new Color(0.18f, 0.80f, 0.56f),
                    _ => new Color(0.24f, 0.58f, 0.94f),
                };
                float sFlash = Mathf.Clamp01(1f - (t - mobaStanceFlash) / 0.5f);
                Tint(mobaStanceR, stCol * (hovS ? 1.25f : 1f), stCol * (0.28f + (hovS ? 0.55f : 0f) + 1.2f * sFlash));
                if (mobaStanceIconR)
                {
                    if (!mobaStanceIconR.gameObject.activeSelf) mobaStanceIconR.gameObject.SetActive(true);
                    mobaStanceIconR.GetPropertyBlock(mpb);
                    mpb.SetTexture(MainTexId, GetMobaEmblem(5));
                    mpb.SetColor(LegacyColorId, new Color(0.98f, 0.94f, 0.78f, 0.98f));
                    mobaStanceIconR.SetPropertyBlock(mpb);
                }
                bool desktopStance = !(mr && mr.Active);
                string stanceTxt = curStance switch
                {
                    UnitStance.Aggressive => zh ? (desktopStance ? "姿态[攻]\n[H]切换" : "姿态[攻]\n轻拍切换") : (desktopStance ? "ATK\n[H]" : "ATK\nTAP"),
                    UnitStance.StealthHold => zh ? (desktopStance ? "姿态[潜]\n[H]切换" : "姿态[潜]\n轻拍切换") : (desktopStance ? "STL\n[H]" : "STL\nTAP"),
                    _ => zh ? (desktopStance ? "姿态[守]\n[H]切换" : "姿态[守]\n轻拍切换") : (desktopStance ? "GRD\n[H]" : "GRD\nTAP"),
                };
                SetBadge(mobaBadges[10], mainPod, new Vector3(-MobaAuxOffsetX, 0.048f, 0.026f), badgeRot, stanceTxt,
                    new Color(0.07f, 0.11f, 0.20f, 0.94f), Color.Lerp(stCol, new Color(0.95f, 0.82f, 0.45f), 0.45f));

                // ── 右辅翼：三阶科技升本（T1 → T2 → T3，价格见 TeamEconomy.Tech2Cost / Tech3Cost）
                double nextCost = eco != null ? eco.NextTechCost() : 0.0;
                bool upgNow = eco != null && eco.UpgradingTech;
                bool canTech = mobaFight && eco != null && tier < 3 && !upgNow && eco.Gold >= nextCost;
                bool hovT, tapT; int pinchT; Vector3 spT;
                ProbeMobaSlot(11, mobaTechCap, 0.019f, canTech && !grabbing && dragKind == null, false, dt, RemoteSlot.Tech, out hovT, out tapT, out pinchT, out spT, out _);
                if (tapT || pinchT >= 0)
                {
                    mobaTechFlash = t;
                    if (game.sound) game.sound.Cue("stamp");
                    OnMobaUpgradeTech?.Invoke();
                    Debug.Log("[WT-IN] moba-deck-tech-upgrade");
                }
                Captures |= hovT;
                if (hovT)
                {
                    if (tier >= 3)
                        HoverTipText = zh ? "【科技已满 T3】全军兵种已升至皇家精锐（重锤/重弩/骑士团/皇家戟卫）" : "[Max Tech T3] All elite units unlocked";
                    else if (upgNow && eco != null)
                        HoverTipText = zh ? $"【科技升级中】正在升往 T{tier + 1}（剩余 {eco.TechUpgradeRemaining:F0}s）" : $"[Researching T{tier + 1}] {eco.TechUpgradeRemaining:F0}s remaining";
                    else
                        HoverTipText = zh
                            ? $"【升本 T{tier + 1} [E] ({(int)nextCost}金)】升级后全兵种进阶解锁高阶盾卫、重锤、穿甲弩手与重骑"
                            : $"[Upgrade T{tier + 1} [E] ({(int)nextCost}G)] Unlock higher-tier troops";
                }
                mobaTechPress = Mathf.MoveTowards(mobaTechPress, tapT ? 1f : 0f, dt * 12f);
                mobaTechCap.localPosition = new Vector3(MobaAuxOffsetX, 0.0115f + (canTech ? 0.0022f : 0f) + (hovT && canTech ? 0.003f : 0f) - 0.005f * mobaTechPress, 0f);
                mobaTechCap.localScale = Vector3.Lerp(mobaTechCap.localScale, Vector3.one * (hovT && canTech ? 1.10f : 1f), Mathf.Min(1f, dt * 16f));
                var techCol = tier >= 3 ? new Color(0.76f, 0.50f, 0.96f)
                            : upgNow ? new Color(0.95f, 0.68f, 0.22f)
                            : canTech ? new Color(0.24f, 0.86f, 0.78f)
                            : new Color(0.26f, 0.34f, 0.46f);
                float tFlash = Mathf.Clamp01(1f - (t - mobaTechFlash) / 0.5f);
                float techEmis = canTech ? 0.32f + 0.28f * Mathf.Sin(t * 4f) : upgNow ? 0.45f + 0.30f * Mathf.Sin(t * 6f) : 0.14f;
                Tint(mobaTechR, techCol * (hovT && canTech ? 1.25f : canTech || upgNow || tier >= 3 ? 1f : 0.62f), techCol * (techEmis + (hovT && canTech ? 0.55f : 0f) + 1.2f * tFlash));
                if (mobaTechIconR)
                {
                    if (!mobaTechIconR.gameObject.activeSelf) mobaTechIconR.gameObject.SetActive(true);
                    mobaTechIconR.GetPropertyBlock(mpb);
                    mpb.SetTexture(MainTexId, GetMobaEmblem(6));
                    mpb.SetColor(LegacyColorId, canTech || tier >= 3 ? new Color(1f, 0.96f, 0.80f, 0.98f) : new Color(0.84f, 0.78f, 0.64f, 0.72f));
                    mobaTechIconR.SetPropertyBlock(mpb);
                }
                string techTxt = upgNow && eco != null
                    ? (zh ? $"升T{tier + 1}\n{Mathf.CeilToInt((float)eco.TechUpgradeRemaining)}s" : $"T{tier + 1}\n{Mathf.CeilToInt((float)eco.TechUpgradeRemaining)}s")
                    : tier >= 3
                    ? (zh ? "满本T3\n精锐解锁" : "MAX T3\nELITE")
                    : !mobaFight
                    ? (zh ? $"T{tier}科技\n开战升本" : $"TECH T{tier}\nBATTLE")
                    : (zh ? $"升T{tier + 1}\n{(int)nextCost}金" : $"UP T{tier + 1}\n{(int)nextCost}G");
                SetBadge(mobaBadges[11], mainPod, new Vector3(MobaAuxOffsetX, 0.048f, 0.026f), badgeRot, techTxt,
                    canTech ? new Color(0.08f, 0.16f, 0.22f, 0.95f) : new Color(0.06f, 0.09f, 0.15f, 0.90f),
                    canTech || upgNow ? Color.Lerp(techCol, new Color(0.98f, 0.85f, 0.42f), 0.45f) : new Color(0.42f, 0.46f, 0.56f, 0.85f));
            }
            else
            {
                if (mobaBadges[10] != null && mobaBadges[10].root && mobaBadges[10].root.activeSelf) mobaBadges[10].root.SetActive(false);
                if (mobaBadges[11] != null && mobaBadges[11].root && mobaBadges[11].root.activeSelf) mobaBadges[11].root.SetActive(false);
            }

            // ② 战斗期正中大按钮切为 100 功王牌天剑圣晶台 + 悬浮八面晶体圣剑锋徽
            if (mobaFight)
            {
                mainPod.SetPositionAndRotation(frame.origin, rot);
                if (mainLabel && mainLabel.gameObject.activeSelf) mainLabel.gameObject.SetActive(false);

                bool hov0, tap0; int pinch0; Vector3 sp0;
                ProbeMobaSlot(0, mainCap, MainR, ultReady && !grabbing && dragKind == null, true, dt, RemoteSlot.Ult, out hov0, out tap0, out pinch0, out sp0, out bool byRay0);
                if (pinch0 >= 0) StartDrag("ult", pinch0, sp0, new Color(1f, 0.82f, 0.30f), byRay0);
                else if (tap0) { orderFlash[0] = t; if (game.sound) game.sound.Cue("stamp"); OnMobaUltimate?.Invoke(null, null); }
                Captures |= hov0;
                if (hov0)
                {
                    HoverTipText = ultReady
                        ? (zh ? "【王牌天剑(100功)】12.5码高伤破甲！劈巨神核心/红圈打断返+40功+80金" : "[Skyblade (100)] 12.5y AoE! Drop on Boss core/red ring to stun (+40 Merit +80G)")
                        : (zh ? $"【天剑充能 {meritInt}%】击杀/抢据点攒满100%解锁（上限150%可留剑），打断巨神返+40功" : $"[Skyblade {meritInt}%] Earn 100 Merit (max 150) to cast orbital strike & stun Colossus");
                }

                bool dragUlt = dragKind == "ult";
                mainPress = Mathf.MoveTowards(mainPress, (hov0 && ultReady) || dragUlt ? 0.45f : 0f, dt * 10f);
                float ultHoverLift = ultReady ? 0.005f * (0.5f + 0.5f * Mathf.Sin(t * 4.2f)) : 0f;
                mainCap.localPosition = new Vector3(0f, 0.016f + ultHoverLift + (hov0 && ultReady ? 0.003f : 0f) - 0.006f * mainPress, 0f);
                mainCap.localScale = Vector3.Lerp(mainCap.localScale, Vector3.one * ((hov0 && ultReady) || dragUlt ? 1.10f : 1f), Mathf.Min(1f, dt * 16f));
                var uCol = ultReady ? new Color(0.95f, 0.72f, 0.16f) : new Color(0.18f, 0.32f, 0.54f);
                float uEmis = ultReady ? (hov0 || dragUlt ? 1.5f : 0.65f + 0.45f * Mathf.Sin(t * 4.5f)) : 0.08f;
                Tint(mainCapR, uCol * (ultReady ? 1f : 0.65f), uCol * uEmis);

                if (ultCrystalSpire && ultCrystalRs != null && ultCrystalRs.Length > 0)
                {
                    ultCrystalSpire.localPosition = new Vector3(0f, (ultReady ? 0.026f : 0.021f) + 0.0022f * Mathf.Sin(t * 3.8f), 0f);
                    ultCrystalSpire.localRotation = Quaternion.Euler(0f, t * (ultReady ? 95f : 32f), 0f);
                    ultCrystalSpire.localScale = Vector3.one * (ultReady ? 1.15f : 0.88f);
                    var spCol = ultReady ? new Color(1.0f, 0.86f, 0.36f) : new Color(0.45f, 0.78f, 1.0f);
                    var emCol = spCol * (ultReady ? 1.55f + 0.55f * Mathf.Sin(t * 5f) : 0.42f);
                    if (BoardLook.Grim)
                    {
                        // 写实：琥珀 / 幽蓝符文微光，不再是霓虹
                        spCol = ultReady ? new Color(0.78f, 0.58f, 0.28f) : new Color(0.30f, 0.40f, 0.52f);
                        emCol = spCol * (ultReady ? 0.9f + 0.35f * Mathf.Sin(t * 5f) : 0.22f);
                    }
                    for (int ri = 0; ri < ultCrystalRs.Length; ri++)
                    {
                        var ur = ultCrystalRs[ri];
                        if (!ur) continue;
                        ur.GetPropertyBlock(mpb);
                        mpb.SetColor(ColorId, spCol);
                        mpb.SetColor(EmisId, emCol);
                        ur.SetPropertyBlock(mpb);
                    }
                }

                string ultStr = ultReady
                    ? (meritInt > 100
                        ? (zh ? $"★ 天剑 {meritInt}%\n可留剑斩神" : $"★ SKY {meritInt}%\nBANKED")
                        : (zh ? "★ 天剑就绪\n点按 / 拖拽" : "★ SKYBLADE\nTap / Drag"))
                    : (zh ? $"天剑 {meritInt}%" : $"ULT {meritInt}%");
                SetBadge(mobaBadges[0], mainPod, new Vector3(0f, 0.062f, 0.036f), badgeRot, ultStr,
                    ultReady ? new Color(0.24f, 0.18f, 0.05f, 0.95f) : new Color(0.06f, 0.09f, 0.16f, 0.90f),
                    ultReady ? new Color(1f, 0.86f, 0.38f, 1f) : new Color(0.45f, 0.52f, 0.65f, 0.85f));
            }

            // ③ 右侧 4 枚军费自主造兵台（步锤 / 枪阵 / 奇兵 / 弓弩，随 T1→T3 升本自动进阶）
            bool wantLanePreview = false;
            if (mobaLaneIconR)
                mobaLaneIconR.transform.localScale = new Vector3(0.018f * 1.38f, 0.018f * 1.38f, 1f);

            var ld0 = moba.Loadouts != null && moba.Loadouts.Length > 0 ? moba.Loadouts[0] : null;
            for (int i = 0; i < 4; i++)
            {
                string kind = SummonKinds[i];
                var rec = TeamEconomy.GetTrainRecipe(0, kind, tier, ld0);
                var vDef = RtsCollectionProfile.FindVariantForSlot(kind, ld0?.GetVariant(kind) ?? "default");
                bool isCollector = ld0 != null && ld0.HasCollectorSkinForSlot(kind);
                int costInt = Mathf.RoundToInt((float)rec.Cost);
                bool popOk = alivePop + rec.TroopIds.Length <= TeamEconomy.PopCap;
                bool trainReady = mobaFight && eco != null && eco.Gold >= rec.Cost && popOk;

                Transform cap = i < 3 ? orderCapT[i] : mobaLaneCap;
                Renderer[] rends = i < 3 ? orderRends[i] : mobaLaneR;
                Renderer iconR = i < 3 ? orderIcon[i] : mobaLaneIconR;
                if (!cap) continue;

                bool hov, tap; int pinch; Vector3 sp;
                ProbeMobaSlot(i + 1, cap, OrderR, trainReady && !grabbing && dragKind == null, true, dt, RemoteSlot.Summon0 + i, out hov, out tap, out pinch, out sp, out bool byRayR);
                if (pinch >= 0) StartDrag(kind, pinch, sp, MobaCol[i], byRayR);
                else if (tap)
                {
                    if (i < 3) orderFlash[i] = t; else mobaLaneFlash = t;
                    if (game.sound) game.sound.Cue("stamp");
                    OnMobaSummon?.Invoke(kind, game ? game.PreferredSummonLane : -1);
                }
                Captures |= hov;
                if (hov)
                {
                    wantLanePreview = true;
                    HoverTipText = i switch
                    {
                        0 => zh ? $"【招募{rec.NameZh}({costInt}金) [Z]】共{rec.TroopIds.Length}人前排拆塔主力 · 可拖至西/东路定向出兵" : $"[Train {rec.NameEn} ({costInt}G) [Z]] Drag to lane",
                        1 => zh ? $"【招募{rec.NameZh}({costInt}金) [X]】共{rec.TroopIds.Length}人反骑防线 · 拖至西/东路定向出兵" : $"[Train {rec.NameEn} ({costInt}G) [X]] Anti-cavalry · Drag to lane",
                        2 => zh ? $"【招募{rec.NameZh}({costInt}金) [B]】共{rec.TroopIds.Length}人高机动奇兵 · 抢点伏击偷袭" : $"[Train {rec.NameEn} ({costInt}G) [B]] High-speed scout & flank",
                        _ => zh ? $"【招募{rec.NameZh}({costInt}金) [M]】共{rec.TroopIds.Length}人远程火力 · 站高地/进草设伏输出" : $"[Train {rec.NameEn} ({costInt}G) [M]] Ranged DPS · High ground & bush",
                    };
                }

                bool draggingThis = dragKind == kind;
                float pressVal;
                if (i < 3)
                {
                    orderPress[i] = Mathf.MoveTowards(orderPress[i], tap ? 1f : draggingThis ? 0.5f : 0f, dt * 12f);
                    pressVal = orderPress[i];
                }
                else
                {
                    mobaLanePress = Mathf.MoveTowards(mobaLanePress, tap ? 1f : draggingThis ? 0.5f : 0f, dt * 12f);
                    pressVal = mobaLanePress;
                }
                cap.localPosition = new Vector3(OrderX0 + i * OrderStep, 0.0115f + (trainReady ? 0.0025f : 0f) + (hov && trainReady ? 0.003f : 0f) - 0.005f * pressVal, 0f);
                cap.localScale = Vector3.Lerp(cap.localScale, Vector3.one * ((hov && trainReady) || draggingThis ? 1.10f : 1f), Mathf.Min(1f, dt * 16f));
                float flash = Mathf.Clamp01(1f - (t - (i < 3 ? orderFlash[i] : mobaLaneFlash)) / 0.55f);
                var mc = MobaCol[i];
                if (trainReady)
                    Tint(rends, mc * (hov || draggingThis ? 1.25f : 1f), mc * (0.28f + (hov || draggingThis ? 0.7f : 0.15f * Mathf.Sin(t * 3.5f + i)) + 1.4f * flash));
                else
                    Tint(rends, Color.Lerp(mc, new Color(0.28f, 0.28f, 0.32f), 0.72f) * 0.52f, Color.black);

                if (iconR)
                {
                    if (emblemUnlitMat && iconR.sharedMaterial != emblemUnlitMat)
                        iconR.sharedMaterial = emblemUnlitMat;
                    if (!iconR.gameObject.activeSelf) iconR.gameObject.SetActive(true);
                    iconR.GetPropertyBlock(mpb);
                    mpb.SetTexture(MainTexId, GetMobaEmblem(RightEmblemIds[i]));
                    mpb.SetColor(LegacyColorId, trainReady ? new Color(1f, 0.96f, 0.82f, 0.98f) : new Color(0.84f, 0.78f, 0.64f, 0.68f));
                    iconR.SetPropertyBlock(mpb);
                }

                string rTitle;
                if (!vDef.IsDefault && tier >= vDef.EffectiveMinTier)
                    rTitle = zh ? vDef.ShortZh : vDef.ShortEn;
                else
                    rTitle = i switch
                    {
                        0 => zh ? (tier == 1 ? "步兵" : tier == 2 ? "盾卫" : "重锤") : (tier == 1 ? "Foot" : tier == 2 ? "Guard" : "Hammer"),
                        1 => zh ? (tier == 1 ? "枪阵" : "重戟") : "Spear",
                        2 => zh ? (tier == 1 ? "奇兵" : tier == 2 ? "刺客" : "重骑") : (tier == 1 ? "Raid" : tier == 2 ? "Sin" : "Knight"),
                        _ => zh ? (tier == 1 ? "长弓" : "重弩") : (tier == 1 ? "Bow" : "XBow"),
                    };
                if (isCollector) rTitle = "★" + rTitle;
                string rText = !mobaFight
                    ? (zh ? $"{rTitle}\n{costInt}金" : $"{rTitle}\n{costInt}G")
                    : !popOk
                    ? (zh ? $"{rTitle}\n人口满" : $"{rTitle}\nFULL")
                    : (zh ? $"{rTitle}\n{costInt}金" : $"{rTitle}\n{costInt}G");
                Color bdCol = isCollector
                    ? new Color(1.0f, 0.85f, 0.30f, 1.0f)
                    : (trainReady ? Color.Lerp(mc, new Color(0.95f, 0.82f, 0.45f), 0.5f) : new Color(0.35f, 0.40f, 0.48f, 0.8f));
                SetBadge(mobaBadges[i + 1], rightPod, new Vector3(OrderX0 + i * OrderStep, 0.046f, 0.028f), badgeRot, rText,
                    trainReady ? new Color(0.08f, 0.13f, 0.23f, 0.95f) : new Color(0.06f, 0.08f, 0.13f, 0.86f),
                    bdCol);
            }
            SetBadge(rightSectionBadge, rightPod, new Vector3(RightShellCenterX, 0.004f, -0.052f), badgeRot,
                zh ? "✦ 军费征召 · 点击/拖分路" : "✦ TRAIN · TAP/DRAG LANE",
                new Color(0.12f, 0.085f, 0.045f, 0.94f), new Color(0.86f, 0.70f, 0.34f, 0.95f));
            bool isWestNow = !game || game.PreferredSummonLane < 0;
            HoverPreviewLane = (wantLanePreview || t < lanePreviewUntil) ? (isWestNow ? -1 : 1) : 0;
        }

        void StartDrag(string kind, int handSide, Vector3 startPos, Color orbCol, bool byRay = false)
        {
            dragKind = kind; dragHand = handSide; dragByRay = byRay; dragStartPos = startPos; dragMoved = false; dragDropSim = null;
            dragHandOrigin = (handSide >= 0 && handSide <= 1 && mr && mr.Active)
                ? (handSide == 0 ? mr.Left.pinchPoint : mr.Right.pinchPoint)
                : startPos;
            dragStartTime = Time.time;
            dragDropHist.Clear();
            if (handSide == MouseDragHand && UnityEngine.InputSystem.Mouse.current != null)
                dragStartMousePos = UnityEngine.InputSystem.Mouse.current.position.ReadValue();
            Captures = true;
            if (game.sound) game.sound.Cue("select");
            if (dragOrb)
            {
                dragOrb.gameObject.SetActive(true);
                dragOrb.position = startPos;
                if (dragOrbR)
                {
                    dragOrbR.GetPropertyBlock(mpb);
                    mpb.SetColor(ColorId, Color.Lerp(orbCol, Color.white, 0.25f));
                    mpb.SetColor(EmisId, orbCol * 2.4f);
                    dragOrbR.SetPropertyBlock(mpb);
                }
                if (dragOrbRingR)
                {
                    dragOrbRingR.GetPropertyBlock(mpb);
                    mpb.SetColor(ColorId, new Color(0.95f, 0.80f, 0.36f, 1f));
                    mpb.SetColor(EmisId, orbCol * 0.9f);
                    dragOrbRingR.SetPropertyBlock(mpb);
                }
                if (dragOrbFlareR)
                {
                    dragOrbFlareR.GetPropertyBlock(mpb);
                    mpb.SetColor(ColorId, new Color(orbCol.r, orbCol.g, orbCol.b, 0.92f));
                    dragOrbFlareR.SetPropertyBlock(mpb);
                }
            }
            Debug.Log($"[WT-IN] moba-deck-drag-start {kind} hand={handSide} ray={byRay}");
        }

        void HandleDrag(Transform eye, bool grabbing)
        {
            Captures = true;
            if (grabbing || dragHand < 0)
            {
                ClearDrag();
                return;
            }

            if (dragHand == MouseDragHand)
            {
                var ms = UnityEngine.InputSystem.Mouse.current;
                if (ms != null && (ms.rightButton.wasPressedThisFrame || FlyCam.RightClick))
                {
                    if (game.sound) game.sound.Cue("hover");
                    ClearDrag();
                    return;
                }
                if (ms != null && ms.leftButton.isPressed)
                {
                    Vector2 mPos = ms.position.ReadValue();
                    if (!dragMoved && (mPos - dragStartMousePos).magnitude > 14f) dragMoved = true;
                    var cam = FlyCam.View(editorCam ? editorCam : Camera.main);
                    dragDropSim = dragMoved ? ResolveMouseBoardDrop(cam, mPos, out dragDropWorld) : null;

                    Vector3 orbPos = dragStartPos;
                    if (dragMoved)
                    {
                        if (dragDropSim.HasValue) orbPos = dragDropWorld + Vector3.up * 0.032f;
                        else if (cam) { var r = cam.ScreenPointToRay(mPos); orbPos = r.origin + r.direction * 0.55f; }
                    }
                    if (dragOrb)
                    {
                        dragOrb.position = orbPos + Vector3.up * (Mathf.Sin(Time.time * 6f) * 0.0035f);
                        dragOrb.localRotation = Quaternion.Euler(0f, Time.time * 160f, 0f);
                    }
                    UpdateDragBeam(dragStartPos, dragMoved && dragDropSim.HasValue);
                    return;
                }
            }
            else
            {
                if (!(mr && mr.Active))
                {
                    ClearDrag();
                    return;
                }
                var h = dragHand == 0 ? mr.Left : mr.Right;
                if (!h.tracked)
                {
                    ClearDrag();
                    return;
                }
                if (h.pinch)
                {
                    var tip = h.pinchPoint;
                    P2? curSim = ResolveBoardDrop(tip, eye, out Vector3 curWorld, dragHand);
                    if (!dragMoved)
                    {
                        if (dragByRay)
                        {
                            if (mr && mr.ControllerMode)
                            {
                                bool rayMoved = (curSim.HasValue && Vector3.Distance(curWorld, dragStartPos) > 0.060f) || Time.time - dragStartTime > 0.18f;
                                if (rayMoved) dragMoved = true;
                            }
                            else
                            {
                                // 裸手眼动模式：手部真实移开 >4.8cm 或按住 >0.30s 且手部移动 >2.6cm 才进入拖拽，防止短捏因眼跳误变拖放
                                float handDist = Vector3.Distance(tip, dragHandOrigin);
                                if (handDist > 0.048f || (Time.time - dragStartTime > 0.30f && handDist > 0.026f)) dragMoved = true;
                            }
                        }
                        else if (Vector3.Distance(tip, dragStartPos) > 0.055f)
                        {
                            dragMoved = true;
                        }
                    }
                    dragDropSim = dragMoved ? curSim : null;
                    if (dragMoved && curSim.HasValue)
                    {
                        dragDropWorld = curWorld;
                        ActiveRayHitWorld = curWorld;
                        ActiveRayHand = dragHand;
                        if (!(MRInput.Sim && !UnityEngine.XR.XRSettings.isDeviceActive))
                        {
                            dragDropHist.Enqueue((Time.time, curSim.Value, curWorld));
                            while (dragDropHist.Count > 1 && Time.time - dragDropHist.Peek().t > 0.085f)
                                dragDropHist.Dequeue();
                        }
                    }
                    if (dragOrb)
                    {
                        Vector3 orbPos = (dragByRay && dragMoved && dragDropSim.HasValue) ? dragDropWorld + Vector3.up * 0.032f : tip;
                        dragOrb.position = orbPos + Vector3.up * (Mathf.Sin(Time.time * 6f) * 0.0035f);
                        dragOrb.localRotation = Quaternion.Euler(0f, Time.time * 160f, 0f);
                    }
                    UpdateDragBeam(tip, dragMoved && dragDropSim.HasValue);
                    return;
                }
                if (!(MRInput.Sim && !UnityEngine.XR.XRSettings.isDeviceActive) && dragMoved && dragDropHist.Count > 0)
                {
                    var stable = dragDropHist.Peek();
                    dragDropSim = stable.sim;
                    dragDropWorld = stable.world;
                }
            }

            bool isSquad = dragKind.StartsWith("squad:");
            string squadGrp = isSquad ? dragKind.Substring(6) : null;

            if (!dragMoved)
            {
                if (game.sound) game.sound.Cue(isSquad ? "select" : "stamp");
                if (isSquad) OnMobaSelectSquad?.Invoke(squadGrp);
                else if (dragKind == "ult") OnMobaUltimate?.Invoke(null, null);
                else OnMobaSummon?.Invoke(dragKind, game ? game.PreferredSummonLane : -1);
                Debug.Log($"[WT-IN] moba-deck-quick-release {dragKind}");
            }
            else if (dragDropSim.HasValue)
            {
                if (game.sound) game.sound.Cue("stamp");
                if (isSquad)
                {
                    OnMobaOrderSquadToPoint?.Invoke(squadGrp, dragDropSim.Value.x, dragDropSim.Value.z);
                    Debug.Log($"[WT-IN] moba-deck-squad-drop {squadGrp} ({dragDropSim.Value.x:F1}, {dragDropSim.Value.z:F1})");
                }
                else if (dragKind == "ult")
                {
                    OnMobaUltimate?.Invoke(dragDropSim.Value.x, dragDropSim.Value.z);
                    Debug.Log($"[WT-IN] moba-deck-ult-drop ({dragDropSim.Value.x:F1}, {dragDropSim.Value.z:F1})");
                }
                else
                {
                    int lane = dragDropSim.Value.x >= 0 ? -1 : 1;
                    OnMobaSummon?.Invoke(dragKind, lane);
                    Debug.Log($"[WT-IN] moba-deck-summon-drop {dragKind} lane={lane}");
                }
            }
            else
            {
                if (game.sound) game.sound.Cue("hover");
                Debug.Log($"[WT-IN] moba-deck-drag-cancel {dragKind}");
            }
            ClearDrag();
        }

        void UpdateDragBeam(Vector3 originPos, bool showBeam)
        {
            if (!dragBeam) return;
            if (dragBeam.enabled != showBeam) dragBeam.enabled = showBeam;
            if (!showBeam) return;
            int n = dragBeam.positionCount;
            for (int k = 0; k < n; k++)
            {
                float f = k / (float)Mathf.Max(1, n - 1);
                Vector3 p = Vector3.Lerp(originPos, dragDropWorld, f);
                p += Vector3.up * (Mathf.Sin(f * Mathf.PI) * 0.065f);
                dragBeam.SetPosition(k, p);
            }
            var bc = dragKind == "ult" ? new Color(1f, 0.84f, 0.34f, 0.92f) : new Color(0.32f, 0.88f, 0.96f, 0.92f);
            dragBeam.startColor = new Color(bc.r, bc.g, bc.b, 0.45f);
            dragBeam.endColor = bc;
            dragBeam.GetPropertyBlock(mpb);
            mpb.SetTexture(MainTexId, Texture2D.whiteTexture);
            mpb.SetColor(LegacyColorId, bc);
            dragBeam.SetPropertyBlock(mpb);
        }

        static Texture2D BuildDragStarTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "DeckDragStar128" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                for (int x = 0; x < s; x++)
                {
                    float nx = (x - (s - 1) * 0.5f) / ((s - 1) * 0.5f);
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float core = Mathf.Pow(Mathf.Clamp01(1f - r), 2.5f);
                    float hRay = Mathf.Exp(-Mathf.Abs(ny) * 14f) * Mathf.Clamp01(1f - Mathf.Abs(nx));
                    float vRay = Mathf.Exp(-Mathf.Abs(nx) * 14f) * Mathf.Clamp01(1f - Mathf.Abs(ny));
                    float a = Mathf.Clamp01(core * 0.85f + (hRay + vRay) * 0.72f);
                    px[y * s + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        /// <summary>轻 RTS 拖拽落点磁力吸附：天剑拖至巨神红圈/核心，或军团拖至据点/敌建/草丛附近时柔和贴合中心。</summary>
        (double x, double z) SnapMobaDrop(string kind, double sx, double sz, out bool snapped)
        {
            snapped = false;
            var moba = game && game.Battle != null ? game.Battle.Moba : null;
            if (moba == null || string.IsNullOrEmpty(kind)) return (sx, sz);

            if (kind == "ult" && moba.ColossusChanneling)
            {
                double dt2 = (moba.ColossusTargetX - sx) * (moba.ColossusTargetX - sx) + (moba.ColossusTargetZ - sz) * (moba.ColossusTargetZ - sz);
                if (dt2 <= 14.0 * 14.0)
                {
                    snapped = true;
                    return (moba.ColossusTargetX, moba.ColossusTargetZ);
                }
                double db2 = (moba.ColossusX - sx) * (moba.ColossusX - sx) + (moba.ColossusZ - sz) * (moba.ColossusZ - sz);
                if (db2 <= 16.0 * 16.0)
                {
                    snapped = true;
                    return (moba.ColossusX, moba.ColossusZ);
                }
                return (sx, sz);
            }

            if (kind.StartsWith("squad:"))
            {
                double bestD2 = double.MaxValue;
                double bx = sx, bz = sz;
                for (int i = 0; i < moba.CapturePoints.Count; i++)
                {
                    var cp = moba.CapturePoints[i];
                    double d2 = (cp.Cx - sx) * (cp.Cx - sx) + (cp.Cz - sz) * (cp.Cz - sz);
                    if (d2 <= 7.0 * 7.0 && d2 < bestD2) { bestD2 = d2; bx = cp.Cx; bz = cp.Cz; snapped = true; }
                }
                if (snapped) return (bx, bz);

                for (int i = 0; i < moba.Structures.Count; i++)
                {
                    var st = moba.Structures[i];
                    if (st.Destroyed || st.Team == 0) continue;
                    double d2 = (st.Cx - sx) * (st.Cx - sx) + (st.Cz - sz) * (st.Cz - sz);
                    if (d2 <= 8.0 * 8.0 && d2 < bestD2) { bestD2 = d2; bx = st.Cx; bz = st.Cz; snapped = true; }
                }
                if (snapped) return (bx, bz);

                for (int i = 0; i < moba.Bushes.Count; i++)
                {
                    var bs = moba.Bushes[i];
                    double d2 = (bs.Cx - sx) * (bs.Cx - sx) + (bs.Cz - sz) * (bs.Cz - sz);
                    if (d2 <= 6.0 * 6.0 && d2 < bestD2) { bestD2 = d2; bx = bs.Cx; bz = bs.Cz; snapped = true; }
                }
                if (snapped) return (bx, bz);
            }
            return (sx, sz);
        }

        P2? ResolveMouseBoardDrop(Camera cam, Vector2 screenPos, out Vector3 worldPos)
        {
            worldPos = dragStartPos;
            if (!cam || !game || !game.board || !game.view || !game.view.terrainCollider) return null;
            var ray = cam.ScreenPointToRay(screenPos);
            if (!game.view.terrainCollider.Raycast(ray, out var rh, Immersive ? 180f : 60f)) return null;
            var lp = game.board.InverseTransformPoint(rh.point) / BoardMap.Yard;
            double sx = -lp.x, sz = lp.z;
            if (System.Math.Abs(sx) > BoardMap.HalfX + 4.0 || System.Math.Abs(sz) > BoardMap.HalfZ + 4.0) return null;
            sx = System.Math.Clamp(sx, -BoardMap.HalfX + 1.5, BoardMap.HalfX - 1.5);
            sz = System.Math.Clamp(sz, -BoardMap.HalfZ + 1.5, BoardMap.HalfZ - 1.5);
            (sx, sz) = SnapMobaDrop(dragKind, sx, sz, out bool snapped);
            worldPos = snapped && game.Battle?.Terrain != null
                ? game.SimToWorld(sx, game.Battle.Terrain.Height(sx, sz), sz)
                : rh.point;
            return new P2(sx, sz);
        }

        P2? ResolveBoardDrop(Vector3 tip, Transform eye, out Vector3 worldPos, int handSide = -1)
        {
            worldPos = tip;
            if (!game || !game.board || !game.view || !game.view.terrainCollider) return null;

            Vector3? hitWorld = null;
            bool lowTableSweep = !Immersive && tip.y <= frame.origin.y + 0.055f;
            if (dragByRay && mr && mr.Active && mr.ControllerMode && handSide >= 0 && mr.StableBestRay(handSide, out var ctrlRay, 0.045f))
            {
                if (game.view.terrainCollider.Raycast(ctrlRay, out var cHit, Immersive ? 180f : 30f))
                    hitWorld = cHit.point;
            }
            if (!hitWorld.HasValue && dragByRay && mr && mr.Active && mr.EyeTracked)
            {
                if (game.view.terrainCollider.Raycast(mr.StableGaze(0.065f), out var gHit, Immersive ? 180f : 30f))
                    hitWorld = gHit.point;
            }
            if (!hitWorld.HasValue && handSide >= 0 && mr && mr.Active && mr.BestRay(handSide, out var aimRay) && (dragByRay || !lowTableSweep))
            {
                if (game.view.terrainCollider.Raycast(aimRay, out var rHit, Immersive ? 180f : 30f))
                    hitWorld = rHit.point;
            }
            if (!hitWorld.HasValue && lowTableSweep)
            {
                var vt = game.VirtualTip(tip, out _);
                hitWorld = game.DropOnBoard(vt);
            }
            if (!hitWorld.HasValue && eye)
            {
                var d = tip - eye.position;
                if (d.sqrMagnitude > 0.01f)
                {
                    var ray = new Ray(eye.position, d.normalized);
                    if (game.view.terrainCollider.Raycast(ray, out var rh, Immersive ? 180f : 30f))
                        hitWorld = rh.point;
                }
            }
            if (!hitWorld.HasValue && !lowTableSweep && !Immersive)
            {
                var vt = game.VirtualTip(tip, out _);
                hitWorld = game.DropOnBoard(vt);
            }
            if (!hitWorld.HasValue) return null;

            var lp = game.board.InverseTransformPoint(hitWorld.Value) / BoardMap.Yard;
            double sx = -lp.x, sz = lp.z;
            if (System.Math.Abs(sx) > BoardMap.HalfX + 4.0 || System.Math.Abs(sz) > BoardMap.HalfZ + 4.0) return null;
            sx = System.Math.Clamp(sx, -BoardMap.HalfX + 1.5, BoardMap.HalfX - 1.5);
            sz = System.Math.Clamp(sz, -BoardMap.HalfZ + 1.5, BoardMap.HalfZ - 1.5);
            (sx, sz) = SnapMobaDrop(dragKind, sx, sz, out bool snapped);
            worldPos = snapped && game.Battle?.Terrain != null
                ? game.SimToWorld(sx, game.Battle.Terrain.Height(sx, sz), sz)
                : hitWorld.Value;
            return new P2(sx, sz);
        }

        void ProbeMobaSlot(int slot, Transform cap, float radius, bool live, bool draggable, float dt, RemoteSlot mySlot,
            out bool hover, out bool tapPressed, out int pinchStartHand, out Vector3 pinchStartPos, out bool startedByRay)
        {
            hover = false; tapPressed = false; pinchStartHand = -1; pinchStartPos = default; startedByRay = false;
            if (!cap || !cap.gameObject.activeInHierarchy) { mobaTouchWas[slot] = false; mobaAway[slot] = 9f; return; }

            var c = cap.position;
            var n = cap.up;
            bool touchNow = false;
            bool nearAny = false;
            if (mr && mr.Active)
            {
                if (!mr.ControllerMode)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        var h = i == 0 ? mr.Left : mr.Right;
                        if (!h.tracked) continue;
                        var ptr = h.pinch ? h.pinchPoint : h.indexTip;
                        if (Vector3.Distance(ptr, c) < 0.16f) nearAny = true;
                        bool pinchDown = i == 0 ? mr.PinchDownL : mr.PinchDownR;
                        if (live && pinchDown && pinchStartHand < 0)
                        {
                            var dp = h.pinchPoint - c;
                            float alongP = Vector3.Dot(dp, n), latP = (dp - n * alongP).magnitude;
                            if (latP < radius * 1.85f && alongP > -0.05f && alongP < 0.095f)
                            {
                                pinchStartHand = i; pinchStartPos = h.pinchPoint; hover = true; startedByRay = false;
                                PinchConsumedThisFrame = true;
                            }
                        }
                        var d = ptr - c;
                        float along = Vector3.Dot(d, n), lat = (d - n * along).magnitude;
                        if (lat < radius * 1.65f && along > -0.045f && along < 0.095f) hover = true;
                        if (!h.pinch && lat < radius * 1.45f && along > -0.045f && along < 0.016f) touchNow = true;
                    }
                }
                // 两只手均不在近手范围内（或处于手柄激光模式）时，仅听从 ConsoleDeck 同帧单赢家远距焦点仲裁
                if (!nearAny && pinchStartHand < 0 && !hover && !touchNow && remoteWinner == mySlot)
                {
                    hover = true;
                    ActiveRayHitWorld = c;
                    ActiveRayHand = mr.ControllerMode ? mr.LastPointerHand : -1;
                    if (live && mr.PinchDown)
                    {
                        int ph = mr.PinchDownR ? 1 : (mr.PinchDownL ? 0 : (mr.LastPointerHand >= 0 ? mr.LastPointerHand : 1));
                        if (mr.ControllerMode) mr.Haptic(ph, 0.24f, 0.035f);
                        if (draggable)
                        {
                            pinchStartHand = ph;
                            pinchStartPos = c;
                            startedByRay = true;
                            PinchConsumedThisFrame = true;
                        }
                        else if (Time.time - mobaCooldown[slot] > 0.35f)
                        {
                            tapPressed = true;
                            mobaCooldown[slot] = Time.time;
                            PinchConsumedThisFrame = true;
                        }
                    }
                }
            }
            else if (UnityEngine.InputSystem.Mouse.current != null)
            {
                var cam = FlyCam.View(editorCam ? editorCam : Camera.main);
                if (cam)
                {
                    var ray = cam.ScreenPointToRay(UnityEngine.InputSystem.Mouse.current.position.ReadValue());
                    float dist = Vector3.Cross(ray.direction, c - ray.origin).magnitude;
                    if (dist < radius * 1.48f)
                    {
                        hover = true;
                        if (live && UnityEngine.InputSystem.Mouse.current.leftButton.wasPressedThisFrame)
                        {
                            if (draggable)
                            {
                                pinchStartHand = MouseDragHand;
                                pinchStartPos = c + n * 0.012f;
                            }
                            else if (Time.time - mobaCooldown[slot] > 0.35f)
                            {
                                tapPressed = true;
                                mobaCooldown[slot] = Time.time;
                            }
                        }
                    }
                }
            }

            if (pinchStartHand < 0 && touchNow && !mobaTouchWas[slot] && mobaAway[slot] > 0.12f && live && Time.time - mobaCooldown[slot] > 0.35f)
            {
                tapPressed = true;
                mobaCooldown[slot] = Time.time;
            }
            if (touchNow) mobaAway[slot] = 0f; else mobaAway[slot] += dt;
            mobaTouchWas[slot] = touchNow;
        }

        static Mesh BuildCrystalSpireMesh()
        {
            var m = new Mesh { name = "DeckUltCrystalSpire" };
            Vector3 top = new(0f, 0.018f, 0f);
            Vector3 bot = new(0f, -0.011f, 0f);
            Vector3[] rim = { new(0.0085f, 0.001f, 0f), new(0f, 0.001f, 0.0085f), new(-0.0085f, 0.001f, 0f), new(0f, 0.001f, -0.0085f) };
            var verts = new List<Vector3>(24);
            var tris = new List<int>(24);
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) & 3;
                int b0 = verts.Count;
                verts.Add(top); verts.Add(rim[j]); verts.Add(rim[i]);
                tris.Add(b0); tris.Add(b0 + 1); tris.Add(b0 + 2);
                int b1 = verts.Count;
                verts.Add(bot); verts.Add(rim[i]); verts.Add(rim[j]);
                tris.Add(b1); tris.Add(b1 + 1); tris.Add(b1 + 2);
            }
            m.SetVertices(verts);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            return m;
        }

        static Texture2D GetMobaEmblem(int kind)
        {
            if (mobaEmblems == null)
            {
                mobaEmblems = new Texture2D[8];
                for (int k = 0; k < 8; k++) mobaEmblems[k] = BuildMobaEmblemTexture(k);
            }
            return mobaEmblems[Mathf.Clamp(kind, 0, 7)];
        }

        static Texture2D BuildMobaEmblemTexture(int kind)
        {
            const int S = 256;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var pixels = new Color[S * S];

            float DistSeg(float px, float py, float ax, float ay, float bx, float by)
            {
                float vx = bx - ax, vy = by - ay;
                float wx = px - ax, wy = py - ay;
                float l2 = vx * vx + vy * vy;
                float t = l2 > 1e-6f ? Mathf.Clamp01((wx * vx + wy * vy) / l2) : 0f;
                float dx = px - (ax + vx * t), dy = py - (ay + vy * t);
                return Mathf.Sqrt(dx * dx + dy * dy);
            }
            float SdfBox(float px, float py, float cx, float cy, float rx, float ry)
            {
                float dx = Mathf.Abs(px - cx) - rx, dy = Mathf.Abs(py - cy) - ry;
                float ox = Mathf.Max(dx, 0f), oy = Mathf.Max(dy, 0f);
                return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(dx, dy), 0f);
            }

            for (int y = 0; y < S; y++)
            {
                float v = (y + 0.5f) / S * 2f - 1f;
                for (int x = 0; x < S; x++)
                {
                    float u = (x + 0.5f) / S * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float ang = Mathf.Atan2(v, u);
                    // 精致奇幻双圈金星轨外框（告别单一白圈）
                    float outerRing = Mathf.Clamp01((0.030f - Mathf.Abs(r - 0.84f)) / 0.015f);
                    float innerRing = Mathf.Clamp01((0.015f - Mathf.Abs(r - 0.74f)) / 0.012f) * 0.72f;
                    float starStuds = (r > 0.76f && r < 0.82f) ? Mathf.Pow(Mathf.Clamp01(Mathf.Cos(ang * 8f)), 16f) * 0.75f : 0f;
                    float ringAlpha = Mathf.Max(outerRing, Mathf.Max(innerRing, starStuds));
                    float sym = 0f;
                    switch (kind)
                    {
                        case 0: // 攻城战锤
                        {
                            float handle = Mathf.Clamp01((0.056f - DistSeg(u, v, 0f, -0.52f, 0f, 0.42f)) / 0.016f);
                            float head = Mathf.Clamp01((0.02f - SdfBox(u, v, 0f, 0.27f, 0.36f, 0.15f)) / 0.016f);
                            float spikes = Mathf.Clamp01((0.045f - DistSeg(u, v, 0f, 0.42f, 0f, 0.54f)) / 0.016f);
                            float cap = Mathf.Clamp01((0.088f - DistSeg(u, v, 0f, -0.54f, 0f, -0.49f)) / 0.016f);
                            sym = Mathf.Max(handle, Mathf.Max(head, Mathf.Max(spikes, cap)));
                            break;
                        }
                        case 1: // 双戟枪阵
                        {
                            float s1 = Mathf.Clamp01((0.044f - DistSeg(u, v, -0.42f, -0.45f, 0.36f, 0.34f)) / 0.015f);
                            float s2 = Mathf.Clamp01((0.044f - DistSeg(u, v, 0.42f, -0.45f, -0.36f, 0.34f)) / 0.015f);
                            float t1 = Mathf.Clamp01((0.092f - (Mathf.Abs(u - 0.36f) + Mathf.Abs(v - 0.36f)) * 0.52f) / 0.018f);
                            float t2 = Mathf.Clamp01((0.092f - (Mathf.Abs(u + 0.36f) + Mathf.Abs(v - 0.36f)) * 0.52f) / 0.018f);
                            sym = Mathf.Max(Mathf.Max(s1, s2), Mathf.Max(t1, t2));
                            break;
                        }
                        case 2: // 奇兵锐剑
                        {
                            float blade = Mathf.Clamp01((0.062f - DistSeg(u, v, 0f, -0.18f, 0f, 0.52f)) / 0.015f);
                            float guard = Mathf.Clamp01((0.052f - DistSeg(u, v, -0.32f, -0.18f, 0.32f, -0.18f)) / 0.015f);
                            float pommel = Mathf.Clamp01((0.046f - DistSeg(u, v, 0f, -0.48f, 0f, -0.18f)) / 0.015f);
                            float wingL = Mathf.Clamp01((0.046f - DistSeg(u, v, -0.06f, 0.05f, -0.44f, 0.32f)) / 0.015f);
                            float wingR = Mathf.Clamp01((0.046f - DistSeg(u, v, 0.06f, 0.05f, 0.44f, 0.32f)) / 0.015f);
                            sym = Mathf.Max(Mathf.Max(blade, guard), Mathf.Max(pommel, Mathf.Max(wingL, wingR)));
                            break;
                        }
                        case 4: // 远程长弓箭矢
                        {
                            float arcDist = Mathf.Abs(Mathf.Sqrt((u + 0.16f) * (u + 0.16f) + v * v) - 0.48f);
                            float limb = u > -0.18f ? Mathf.Clamp01((0.054f - arcDist) / 0.016f) : 0f;
                            float stringLine = Mathf.Clamp01((0.028f - DistSeg(u, v, -0.18f, -0.46f, -0.18f, 0.46f)) / 0.014f);
                            float arrow = Mathf.Clamp01((0.042f - DistSeg(u, v, -0.34f, 0f, 0.48f, 0f)) / 0.014f);
                            float tipU = Mathf.Clamp01((0.048f - DistSeg(u, v, 0.50f, 0f, 0.30f, 0.15f)) / 0.014f);
                            float tipD = Mathf.Clamp01((0.048f - DistSeg(u, v, 0.50f, 0f, 0.30f, -0.15f)) / 0.014f);
                            sym = Mathf.Max(Mathf.Max(limb, stringLine), Mathf.Max(arrow, Mathf.Max(tipU, tipD)));
                            break;
                        }
                        case 5: // 三态盾星姿态徽
                        {
                            float shield = Mathf.Clamp01((0.048f - Mathf.Abs(SdfBox(u, v + 0.04f, 0f, 0f, 0.32f, 0.38f))) / 0.016f);
                            float eye = Mathf.Clamp01((0.12f - (Mathf.Abs(u) * 0.85f + Mathf.Abs(v) * 1.15f)) / 0.016f);
                            sym = Mathf.Max(shield, eye);
                            break;
                        }
                        case 6: // 科技升本双箭王冠徽
                        {
                            float up1L = Mathf.Clamp01((0.048f - DistSeg(u, v, 0f, 0.46f, -0.36f, 0.08f)) / 0.015f);
                            float up1R = Mathf.Clamp01((0.048f - DistSeg(u, v, 0f, 0.46f, 0.36f, 0.08f)) / 0.015f);
                            float up2L = Mathf.Clamp01((0.048f - DistSeg(u, v, 0f, 0.14f, -0.36f, -0.24f)) / 0.015f);
                            float up2R = Mathf.Clamp01((0.048f - DistSeg(u, v, 0f, 0.14f, 0.36f, -0.24f)) / 0.015f);
                            float baseBar = Mathf.Clamp01((0.040f - DistSeg(u, v, -0.32f, -0.42f, 0.32f, -0.42f)) / 0.015f);
                            sym = Mathf.Max(Mathf.Max(up1L, up1R), Mathf.Max(baseBar, Mathf.Max(up2L, up2R)));
                            break;
                        }
                        case 7: // 1:1 亲临视界：双菱方阵透视瞳
                        {
                            float dHex = Mathf.Clamp01((0.044f - Mathf.Abs(Mathf.Max(Mathf.Abs(u) * 0.86f + Mathf.Abs(v) * 0.50f, Mathf.Abs(v)) - 0.46f)) / 0.016f);
                            float core = Mathf.Clamp01((0.14f - (Mathf.Abs(u) + Mathf.Abs(v)) * 0.72f) / 0.016f);
                            sym = Mathf.Max(dHex, core);
                            break;
                        }
                        default: // 指向左(西)的双重粗大方向箭头
                        {
                            float shaft = Mathf.Clamp01((0.075f - DistSeg(u, v, -0.36f, 0f, 0.45f, 0f)) / 0.015f);
                            float headTop = Mathf.Clamp01((0.070f - DistSeg(u, v, -0.46f, 0f, -0.06f, 0.34f)) / 0.015f);
                            float headBot = Mathf.Clamp01((0.070f - DistSeg(u, v, -0.46f, 0f, -0.06f, -0.34f)) / 0.015f);
                            sym = Mathf.Max(shaft, Mathf.Max(headTop, headBot));
                            break;
                        }
                    }

                    float shade = 0.88f + 0.12f * v;
                    float a = Mathf.Max(ringAlpha * 0.90f, sym);
                    pixels[y * S + x] = a > 0.01f ? new Color(shade, shade * 0.97f, shade * 0.88f, a) : Color.clear;
                }
            }
            tex.SetPixels(pixels);
            tex.Apply(false, true);
            return tex;
        }
    }
}
