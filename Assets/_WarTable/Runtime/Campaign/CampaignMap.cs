using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using WarTable.XR;

namespace WarTable.Campaign
{
    /// <summary>
    /// 作战地图（11-19 用户：分支航线图要做得精致，像军事地图）：一张平铺在沙盘木框里的纸质作战图（Tools/make_campaign_map.py），
    /// 上面用油性笔叠：敌军菱形军标（精英双框、Boss 带编制符号）、补给 / 军械方框、各节点之间的虚线航线；
    /// 走过的路是蓝色实线、打过的敌标被划掉；下一步能去的节点画红圈、连过去的航线变红虚线。
    /// 近边是印好的“兵力编成表”：在营 / 伤员 / 出征三行手写数字，出征行每格两侧一对加减钮（手指直接按）。
    /// 选下一站：手指着（头 → 指尖的连线）或眼睛看着某个红圈，捏一下；手够得着也可以直接用指尖点。
    /// 坐标：根节点挂在沙盘下、绕 Y 转 180°，本地 +X = 玩家右手、+Z = 远处、+Y = 上；单位 = 米（按沙盘默认大小）。
    /// </summary>
    [DefaultExecutionOrder(-30)]
    public class CampaignMap : MonoBehaviour
    {
        // ── 地图版面（像素，和 make_campaign_map.py 一致）
        const float PW = 1.36f, PH = 1.36f / 1.2f, IW = 3072f, IH = 2560f;
        const float FX0 = 110, FY0 = 300, FX1 = 2962, FY1 = 1990;
        static readonly float[] OobCols = { 448.3f, 665f, 881.7f, 1098.3f, 1315f, 1531.7f, 1748.3f, 1965f, 2181.7f };
        const float OobCW = 216.7f, RowFit = 2254, RowWound = 2334, RowDeploy = 2437;   // 各行的中线（数字在格子里上下居中）
        const float SideL = 2352, SideR = 2930;   // 右下小纸的版心左右线（数值右对齐到 SideR）
        const float SideX0 = 2320, SideX1 = 2962;
        static readonly float[] SideRows = { 2030, 2160, 2290, 2500 };
        public static readonly string[] Troops = CampaignRules.PlayerTroops;

        // 11-20 v2 西式奇幻配色（和结算板 / 封面一套）：朱红（敌）、藏青（我）、棕褐墨（图上的线）、金、象牙白
        public static readonly Color Red = new(0.61f, 0.23f, 0.15f), Blue = new(0.13f, 0.22f, 0.42f), Pencil = new(0.31f, 0.2f, 0.13f, 0.85f),
                                     Ink = new(0.09f, 0.11f, 0.17f), Gray = new(0.31f, 0.2f, 0.13f, 0.5f),
                                     Gold = new(0.89f, 0.74f, 0.45f), Dim = new(0.45f, 0.45f, 0.5f, 0.55f), Ivory = new(0.93f, 0.9f, 0.82f), GoldDim = new(0.59f, 0.47f, 0.28f, 0.8f), Wound = new(0.93f, 0.52f, 0.42f);
        const float Lift = 0.0015f;

        public static Vector3 P(float px, float py, float y = Lift) => new((px / IW - 0.5f) * PW, y, (0.5f - py / IH) * PH);
        /// <summary>
        /// 节点在图上的位置。MapGen 的 y 是推进方向（0 → 1），x 是横向分布；第一版按“由近往远”摆，9 层挤在 75 cm 纵深里、层距 8 cm，
        /// 航线全被军标盖住 → 改成从玩家左手往右手推进（层距约 14 cm，所有节点离玩家差不多远，手指着也一样好选）。x 小 = 靠远处。
        /// </summary>
        public static Vector3 NodePos(MapNode n) => P(FX0 + (0.13f + 0.82f * Mathf.Clamp01((n.y - 0.07f) / 0.86f)) * (FX1 - FX0), FY0 + (0.1f + 0.8f * n.x) * (FY1 - FY0));
        static Vector3 StartPos => P(FX0 + 0.03f * (FX1 - FX0), FY0 + 0.5f * (FY1 - FY0));
        static float SymH(MapNode n) => n.kind == NodeKind.Boss ? 0.08f : 0.064f;
        const float PX = PW / IW;   // 一个像素多少米

        public RunState run;
        public List<TroopCount> muster = new();
        public MRInput mr;
        public Camera editorCam;
        public Game.GameAudio sound;
        /// <summary>选了某个节点（动画走完后才发）。</summary>
        public event System.Action<MapNode> OnPick;
        public event System.Action OnAcademy;
        Image academy;
        readonly Dictionary<string, Text> troopLabels = new();
        static Material print, ledgerPrint;
        static readonly Vector3 AcademyPos = P(2030, 2040);
        public Game.WarGame owner;
        bool live;
        public bool Live
        {
            get => live;
            set
            {
                if (live == value) return;
                live = value;
                ClearPointer();
                if (academy) academy.color = live ? Blue : Ink;
                if (paper && run != null) RefreshOob();
                SyncOverlayVisibility();
            }
        }

        /// <summary>同步悬浮编成表与悬浮军旗的显隐：摆沙盘预览、暂停菜单打开及弹三选一卡片（战争学院/战利品/补给等）期间自动收起，防止穿插遮挡。</summary>
        void SyncOverlayVisibility()
        {
            bool paused = owner && owner.Paused;
            bool showLedger = live && !paused;
            if (ledger && ledger.gameObject.activeSelf != showLedger)
                ledger.gameObject.SetActive(showLedger);
            bool showChoices = (live || moveT >= 0f) && !paused;
            foreach (var v in nodes)
                if (v.choice && v.choice.gameObject.activeSelf != showChoices)
                    v.choice.gameObject.SetActive(showChoices);
            // 近边左右指挥案头：进入战役地图/补给站/选卡全阶段常驻，填补近边木框空档并在补给期提供实时军情（摆桌预览与暂停时隐藏）
            bool showWings = paper && paper.gameObject.activeInHierarchy && (!owner || owner.Now == Game.WarGame.Phase.Camp) && !paused;
            if (nearWingRoot && nearWingRoot.gameObject.activeSelf != showWings)
                nearWingRoot.gameObject.SetActive(showWings);
        }

        Transform nearWingRoot;
        Text nearRosterTitle, nearRosterBody, nearIntelTitle, nearIntelBody;
        string nearWingKey;

        /// <summary>12-18：在战役桌近边左右空白木框建立微倾三联指挥案头（左：实时编成速览，右：已获纹章与军情），与中间章节条呼应且不挡卡片。</summary>
        void EnsureNearWings()
        {
            if (nearWingRoot) return;
            nearWingRoot = new GameObject("NearCommanderWings").transform;
            nearWingRoot.SetParent(transform, false);
            var uiMat = Game.BattleHUD.CreateUIMaterial(false);
            var uiFont = Game.BattleHUD.LoadUIFont();

            (Text title, Text body) MakeWing(string goName, Vector3 localPos, Vector3 localEuler, Vector2 panelPx, float scale)
            {
                var go = new GameObject(goName, typeof(RectTransform), typeof(Canvas));
                go.transform.SetParent(nearWingRoot, false);
                var rt = (RectTransform)go.transform;
                rt.localPosition = localPos;
                rt.localRotation = Quaternion.Euler(localEuler);
                rt.localScale = Vector3.one * scale;
                rt.sizeDelta = panelPx;
                var cv = go.GetComponent<Canvas>();
                cv.renderMode = RenderMode.WorldSpace;
                cv.sortingOrder = 36;

                // 外金边
                var bd = new GameObject("Border");
                var brt = bd.AddComponent<RectTransform>(); brt.SetParent(rt, false); brt.sizeDelta = panelPx;
                var bImg = bd.AddComponent<Image>(); bImg.color = new Color(0.84f, 0.70f, 0.40f, 0.90f); bImg.material = uiMat; bImg.raycastTarget = false;

                // 深藏青底板
                var bg = new GameObject("Bg");
                var bgrt = bg.AddComponent<RectTransform>(); bgrt.SetParent(rt, false); bgrt.sizeDelta = panelPx - new Vector2(8f, 8f);
                var bgImg = bg.AddComponent<Image>(); bgImg.color = new Color(0.06f, 0.085f, 0.145f, 0.93f); bgImg.material = uiMat; bgImg.raycastTarget = false;

                // 顶部标题分隔金线
                var sep = new GameObject("Sep");
                var srt = sep.AddComponent<RectTransform>(); srt.SetParent(rt, false);
                srt.anchoredPosition = new Vector2(0f, panelPx.y * 0.5f - 46f);
                srt.sizeDelta = new Vector2(panelPx.x - 28f, 2f);
                var sImg = sep.AddComponent<Image>(); sImg.color = new Color(0.84f, 0.70f, 0.40f, 0.55f); sImg.material = uiMat; sImg.raycastTarget = false;

                // 标题文字
                var tGo = new GameObject("Title");
                var trt = tGo.AddComponent<RectTransform>(); trt.SetParent(rt, false);
                trt.anchoredPosition = new Vector2(0f, panelPx.y * 0.5f - 24f);
                trt.sizeDelta = new Vector2(panelPx.x - 24f, 36f);
                var tTxt = tGo.AddComponent<Text>();
                tTxt.font = uiFont; tTxt.fontSize = 24; tTxt.fontStyle = FontStyle.Bold;
                tTxt.alignment = TextAnchor.MiddleCenter; tTxt.color = new Color(0.95f, 0.84f, 0.54f, 1f);
                tTxt.material = uiMat; tTxt.raycastTarget = false;

                // 正文信息区
                var bGo = new GameObject("Body");
                var bodyRt = bGo.AddComponent<RectTransform>(); bodyRt.SetParent(rt, false);
                bodyRt.anchoredPosition = new Vector2(0f, -20f);
                bodyRt.sizeDelta = new Vector2(panelPx.x - 32f, panelPx.y - 62f);
                var bTxt = bGo.AddComponent<Text>();
                bTxt.font = uiFont; bTxt.fontSize = 20; bTxt.lineSpacing = 1.18f;
                bTxt.alignment = TextAnchor.UpperLeft; bTxt.color = new Color(0.93f, 0.90f, 0.82f, 1f);
                bTxt.supportRichText = true;
                bTxt.material = uiMat; bTxt.raycastTarget = false;
                bTxt.resizeTextForBestFit = true; bTxt.resizeTextMinSize = 14; bTxt.resizeTextMaxSize = 21;

                return (tTxt, bTxt);
            }

            // 注意：CampaignMap 自身已绕 Y 旋转 180°，+X 为玩家右手，-X 为玩家左手，-Z 为近边（玩家侧）
            // 12-18：微幅内收并抬高倾角至 50°、紧凑高度，确保自然俯视下三联案头全部内容 100% 完整落入视野不裁底边
            float wz = -PH * 0.5f + 0.008f;
            (nearRosterTitle, nearRosterBody) = MakeWing("NearLeftRoster",
                new Vector3(-0.455f, 0.082f, wz), new Vector3(50f, -6f, 0f), new Vector2(445f, 178f), 0.00050f);
            (nearIntelTitle, nearIntelBody) = MakeWing("NearRightIntel",
                new Vector3(0.525f, 0.082f, wz), new Vector3(50f, 6f, 0f), new Vector2(395f, 178f), 0.00050f);
        }

        void OnEnable() { Loc.Changed += OnLangChanged; }
        void OnDisable() { Loc.Changed -= OnLangChanged; }

        /// <summary>运行时切换语言时即时重绘整张地图（含远端编成表、节点旗标与近边左右指挥案头），杜绝中英混杂。</summary>
        void OnLangChanged()
        {
            nearWingKey = null;
            if (run != null && paper != null && isActiveAndEnabled) Build(run, muster);
        }

        void RefreshNearWings()
        {
            EnsureNearWings();
            if (run == null || !nearRosterBody || !nearIntelBody) return;
            bool zh = Loc.Current == Loc.Lang.Zh;
            int totFit = run.Total(run.roster), totWnd = run.Total(run.wounded), totDep = muster.Sum(t => t.n);
            string k = Key((int)Loc.Current, totFit, totWnd, totDep, run.cap, run.crystals, run.relics.Count, run.chapter, run.at, run.difficulty, run.outposts);
            if (k == nearWingKey) return;
            nearWingKey = k;

            nearRosterTitle.text = zh ? $"我军实时编成（出战 {totDep}/{run.cap}）" : $"ARMY ROSTER ({totDep}/{run.cap})";
            var lines = new System.Text.StringBuilder();
            int shown = 0;
            foreach (var id in Troops)
            {
                if (!run.unlocked.Contains(id)) continue;
                int fit = run.Get(run.roster, id), wnd = run.Get(run.wounded, id);
                string nm = CampaignBriefing.Troop(run, id);
                string wStr = wnd > 0 ? (zh ? $" <color=#f08870>伤{wnd}</color>" : $" <color=#f08870>W{wnd}</color>") : "";
                lines.Append(shown % 2 == 1 ? "   |   " : (shown > 0 ? "\n" : ""));
                lines.Append($"<color=#f2dfa6>{nm}</color> {fit}{wStr}");
                shown++;
            }
            if (shown == 0) lines.Append(zh ? "暂无在营部队" : "No active troops");
            nearRosterBody.text = lines.ToString();

            nearIntelTitle.text = zh ? "征程纹章 · 军情" : "RELICS & INTEL";
            var rsb = new System.Text.StringBuilder();
            if (run.relics.Count > 0)
            {
                int nShow = Mathf.Min(run.relics.Count, 4);
                for (int i = 0; i < nShow; i++)
                {
                    var rid = run.relics[i];
                    if (Relics.Names.TryGetValue(rid, out var rn))
                        rsb.Append(i > 0 ? "\n" : "").Append("★ <color=#f2dfa6>").Append(zh ? rn.zh : rn.en).Append("</color>");
                }
                if (run.relics.Count > nShow)
                    rsb.Append(zh ? $"\n…另含 {run.relics.Count - nShow} 枚纹章" : $"\n…+{run.relics.Count - nShow} more relics");
            }
            else
            {
                rsb.Append(zh
                    ? $"<color=#d8cfa8>尚未装备纹章</color>\n· 军械库/精英战可获强力纹章\n· 当前难度：第 {run.difficulty + 1} 级 · 已夺据点 {run.outposts}\n· 星晶可用于治疗、招募、晋升与扩编"
                    : $"<color=#d8cfa8>No relics equipped yet</color>\n· Visit Armory or Elite nodes for relics\n· Difficulty Tier {run.difficulty + 1} · Outposts {run.outposts}\n· Spend crystals on heal, recruit & cap");
            }
            nearIntelBody.text = rsb.ToString();
        }

        MeshRenderer paper;
        Transform nodesRoot, routesRoot, oobRoot, marker;
        class NodeView { public MapNode n; public Transform root; public MeshRenderer sym, ring, mark; public float hover, pulse; public Bounds? token, ground; public MapChoice choice; }
        readonly List<NodeView> nodes = new();
        class Edge { public int a, b; public MeshRenderer r; public MeshFilter f; public Transform arrow; }
        readonly List<Edge> edges = new();
        class Cell { public string id; public Transform fit, wound, dep; public Transform minus, plus; public MeshRenderer mBtn, pBtn; public string lastKey; }
        readonly List<Cell> cells = new();
        Transform capNum, crysNum, relicRoot; string capKey, crysKey, relicKey;
        int hover = -1; float moveT = -1f; MapNode moving; Vector3 moveFrom; MeshRenderer moveLine; MeshFilter moveLineF;
        float denyT = -9f;
        CampaignScenery scenery;

        // ── 立起来的编成表（像素，裁自底图）：左右留一点藏青边，上下到纸边
        const float MapBottom = 2012, LX0 = 40, LX1 = 3032, LY0 = 2000, LY1 = 2548;
        static Vector3 LedgerCenter => P((LX0 + LX1) / 2, (LY0 + LY1) / 2, 0);
        /// <summary>编成表渲染队列排在地图元素之上（QTop=3030），但严格低于弹出三选一立牌（QCard=3040），杜绝卡片被反盖截断。</summary>
        const int LQPaper = CampaignArt.QTop + 2, LQInk = CampaignArt.QTop + 5;
        Transform ledger, sheet;
        bool onLedger, lastOnLedger;
        static readonly Dictionary<Texture, Material> ledgerMats = new();
        static Material LedgerMat(Texture tex)
        {
            if (ledgerMats.TryGetValue(tex, out var m) && m) return m;
            m = new Material(CampaignArt.Mat(tex, CampaignArt.QPaper)) { renderQueue = LQPaper, name = "Campaign_ledger" };
            return ledgerMats[tex] = m;
        }

        /// <summary>平铺的一块纸：底图上 [x0,x1]×[y0,y1] 那一块，摆在它本来的位置（本地 XZ，朝上）。</summary>
        static MeshRenderer Sheet(Transform parent, string name, float x0, float x1, float y0, float y1, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var m = new Mesh { name = name };
            m.vertices = new[] { P(x0, y1, 0), P(x1, y1, 0), P(x1, y0, 0), P(x0, y0, 0) };
            m.uv = new[] { new Vector2(x0 / IW, 1 - y1 / IH), new Vector2(x1 / IW, 1 - y1 / IH), new Vector2(x1 / IW, 1 - y0 / IH), new Vector2(x0 / IW, 1 - y0 / IH) };
            m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            return r;
        }

        /// <summary>玩家眼睛：头显里是头，编辑器里是预览相机。</summary>
        public Transform Eye => mr && mr.Active && mr.cam ? mr.cam.transform : editorCam ? Game.FlyCam.View(editorCam).transform : Camera.main ? Camera.main.transform : null;
        /// <summary>近侧空出来的那条（原来印编成表的地方）中点，世界坐标；略抬并微内收，使中栏与「暂停/退出」完整落入视野不裁底边。</summary>
        public Vector3 NearBandWorld => transform.TransformPoint(new Vector3(0f, 0.024f, -PH / 2f + 0.006f));
        public Transform Ledger => ledger;

        /// <summary>编成表浮在地图远边上方，整块转向眼睛（纸面法线指着人、字头朝上）；离得越远放得越大。</summary>
        void PlaceLedger()
        {
            if (!ledger) return;
            var e = Eye;
            bool headset = mr && mr.Active;
            var local = new Vector3(0, headset ? 0.23f : 0.31f, PH / 2 + 0.04f);
            var pos = transform.TransformPoint(local);
            float k = transform.lossyScale.x;
            float dist = e ? Vector3.Distance(e.position, pos) / Mathf.Max(k, 1e-3f) : 1.2f;
            float s = headset ? Mathf.Clamp(dist * 0.72f, 0.65f, 1.08f) : Mathf.Lerp(0.72f, 1.08f, Mathf.InverseLerp(0.85f, 1.85f, dist));
            ledger.localScale = Vector3.one * s;
            ledger.position = pos;
            if (e)
            {
                var look = pos - e.position;
                if (look.sqrMagnitude > 1e-6f) ledger.rotation = Quaternion.LookRotation(look.normalized, transform.up) * Quaternion.Euler(-90f, 0f, 0f);
            }
            else ledger.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        }

        void LateUpdate()
        {
            if (paper) PlaceLedger();
            SyncOverlayVisibility();
        }

        /// <summary>射线打到立起来的编成表上：返回编成表纸面上的点（和地图同一套 P 坐标）。</summary>
        bool LedgerHit(Ray ray, out Vector3 p)
        {
            p = default;
            if (!sheet || !sheet.gameObject.activeInHierarchy) return false;
            var o = sheet.InverseTransformPoint(ray.origin); var d = sheet.InverseTransformVector(ray.direction);
            if (d.y >= -1e-5f || o.y <= Lift) return false;
            p = o + d * ((Lift - o.y) / d.y);
            return OnLedger(p);
        }
        static bool OnLedger(Vector3 p)
        {
            var a = P(LX0, LY1, 0); var b = P(LX1, LY0, 0);
            return p.x >= a.x && p.x <= b.x && p.z >= a.z && p.z <= b.z;
        }

        public void Build(RunState r, List<TroopCount> m)
        {
            run = r; muster = m;
            foreach (var edge in edges)
                if (edge.f && edge.f.sharedMesh) Destroy(edge.f.sharedMesh);
            if (moveLineF && moveLineF.sharedMesh) Destroy(moveLineF.sharedMesh);
            foreach (Transform c in transform) Destroy(c.gameObject);
            nearWingRoot = null; nearRosterTitle = nearRosterBody = nearIntelTitle = nearIntelBody = null; nearWingKey = null;
            nodes.Clear(); edges.Clear(); cells.Clear(); capKey = crysKey = relicKey = null; ClearPointer(); moveT = -1f;
            if (!CampaignArt.Ready) return;
            // 纸
            var tex = CampaignArt.Tex(Loc.Current == Loc.Lang.Zh ? "map_zh" : "map_en");
            // 12-17 需求 §2：桌上只铺地图本身（印好的兵力编成表裁掉），编成表连同统率 / 星晶 / 纹章 / 战争学院
            // 立起来浮在沙盘远侧上方、正对玩家；近侧空出来给章节 / 进度 / 提示 / 暂停那块面板（BattleHUD）
            paper = Sheet(transform, "Paper", 0, IW, 0, MapBottom, CampaignArt.Mat(tex, CampaignArt.QPaper));

            routesRoot = new GameObject("Routes").transform; routesRoot.SetParent(transform, false);
            nodesRoot = new GameObject("Nodes").transform; nodesRoot.SetParent(transform, false);
            ledger = new GameObject("Ledger").transform; ledger.SetParent(transform, false);
            sheet = new GameObject("Sheet").transform; sheet.SetParent(ledger, false);
            sheet.localPosition = -LedgerCenter;
            Sheet(sheet, "LedgerPaper", LX0, LX1, LY0, LY1, LedgerMat(tex));
            oobRoot = new GameObject("OrderOfBattle").transform; oobRoot.SetParent(sheet, false);
            PlaceLedger();

            var scenery = owner ? owner.GetComponent<CampaignScenery>() : null;
            this.scenery = scenery;
            if (scenery) scenery.MapTable(transform);
            var destinations = run.Reachable().Select(n => n.id).ToHashSet();
            foreach (var n in run.nodes)
            {
                var v = new NodeView { n = n, root = new GameObject("Node" + n.id).transform };
                v.root.SetParent(nodesRoot, false); v.root.localPosition = NodePos(n);
                string key = n.kind switch
                {
                    NodeKind.Siege => "node_elite", NodeKind.Outpost => "node_armory",
                    _ => "node_" + n.kind.ToString().ToLowerInvariant()
                };
                float h = SymH(n);
                v.sym = CampaignArt.Flat(v.root, key, h, Color.white, Vector3.zero);   // 纹章自带颜色
                v.ring = CampaignArt.Flat(v.root, "ring_" + (n.id % 3), h * 1.35f, Gold, new Vector3(0, 0.0005f, 0), n.id * 47 % 360, CampaignArt.QTop);
                // 普通遭遇战原来立一面小帅旗当棋子；现在能去的节点上方有悬浮军旗，地上只留纹章和金圈
                var piece = scenery && !n.done ? scenery.PlaceToken(v.root, run, n, false) : null;
                if (piece) v.ground = TokenBounds(piece);
                nodes.Add(v);
                foreach (var to in n.next)
                {
                    var e = new Edge { a = n.id, b = to };
                    var go = new GameObject($"Route{n.id}-{to}"); go.transform.SetParent(routesRoot, false);
                    e.f = go.AddComponent<MeshFilter>(); e.r = go.AddComponent<MeshRenderer>(); e.r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    e.arrow = CampaignArt.Flat(routesRoot, "arrow", 0.013f, Red, Vector3.zero, 0, CampaignArt.QRoute + 1).transform;
                    edges.Add(e);
                }
            }
            // 出发点 → 第一层（还没出发时就是第一步能走的几条）
            foreach (var n in run.nodes.Where(n => n.layer == 0))
            {
                var e = new Edge { a = -1, b = n.id };
                var go = new GameObject($"Route-start-{n.id}"); go.transform.SetParent(routesRoot, false);
                e.f = go.AddComponent<MeshFilter>(); e.r = go.AddComponent<MeshRenderer>(); e.r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                e.arrow = CampaignArt.Flat(routesRoot, "arrow", 0.013f, Red, Vector3.zero, 0, CampaignArt.QRoute + 1).transform;
                edges.Add(e);
            }
            // 行军中那一段（蓝实线，逐帧长出来）
            var ml = new GameObject("MoveLine"); ml.transform.SetParent(routesRoot, false);
            moveLineF = ml.AddComponent<MeshFilter>(); moveLine = ml.AddComponent<MeshRenderer>();
            moveLine.sharedMaterial = CampaignArt.Mat(CampaignArt.Tex("route_solid"), CampaignArt.QRoute + 2, true); CampaignArt.Tint(moveLine, Blue, 50f);
            // 我军位置：一个蓝色友军框 + 指挥旗（手画），立在当前节点旁
            marker = new GameObject("Army").transform; marker.SetParent(transform, false);
            var mk = CampaignArt.Flat(marker, "node_army", 0.06f, Color.white, new Vector3(0, 0.001f, 0), 0, CampaignArt.QTop);
            mk.transform.localPosition = new Vector3(0.0f, 0.002f, -0.006f);
            BuildOob();
            Refresh();
        }

        void BuildOob()
        {
            BuildLabels();
            for (int i = 0; i < Troops.Length; i++)
            {
                var c = new Cell { id = Troops[i] };
                float x = OobCols[i];
                var bm = new GameObject("Minus_" + c.id).transform; bm.SetParent(oobRoot, false); bm.localPosition = P(x - OobCW * 0.27f, RowDeploy, 0.003f); c.minus = bm;
                var bp = new GameObject("Plus_" + c.id).transform; bp.SetParent(oobRoot, false); bp.localPosition = P(x + OobCW * 0.27f, RowDeploy, 0.003f); c.plus = bp;
                c.mBtn = CampaignArt.Flat(bm, "minus", 0.02f, Color.white, Vector3.zero, 0, LQInk);
                c.pBtn = CampaignArt.Flat(bp, "plus", 0.02f, Color.white, Vector3.zero, 0, LQInk);
                cells.Add(c);
            }
        }

        // 旧底图把第一星区和深空兵名印死在纸上。让章名、晋升后的编制随本轮变化。
        void BuildLabels()
        {
            if (!print) print = new Material(Game.BattleHUD.CreateUIMaterial()) { renderQueue = CampaignArt.QPaper + 3 };
            if (!ledgerPrint) ledgerPrint = new Material(Game.BattleHUD.CreateUIMaterial()) { renderQueue = LQPaper + 1 };
            RectTransform MakeCanvas(string name, Transform parent)
            {
                var go = new GameObject(name, typeof(RectTransform), typeof(Canvas));
                var rt = (RectTransform)go.transform;
                rt.SetParent(parent, false);
                rt.localPosition = Vector3.up * .001f;
                rt.localRotation = Quaternion.Euler(90, 0, 0);
                rt.localScale = Vector3.one * PX;
                rt.sizeDelta = new Vector2(IW, IH);
                go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                return rt;
            }
            var mapRoot = MakeCanvas("CampaignLabels", transform);
            var root = MakeCanvas("LedgerLabels", oobRoot);
            Image Paper(string key, float x, float y, float w, float h, Color color, RectTransform on = null)
            {
                bool map = on == mapRoot;
                on ??= root;
                var bg = new GameObject(key, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                var rt = bg.rectTransform;
                rt.SetParent(on, false);
                rt.anchoredPosition = new Vector2(x - IW / 2, IH / 2 - y);
                rt.sizeDelta = new Vector2(w, h);
                bg.material = map ? print : ledgerPrint; bg.color = color; bg.raycastTarget = false;
                return bg;
            }
            Text Label(Image bg, string value, int size, Color color)
            {
                var label = new GameObject("Type", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                label.rectTransform.SetParent(bg.transform, false);
                label.rectTransform.sizeDelta = bg.rectTransform.sizeDelta - new Vector2(8, 2);
                label.font = Game.BattleHUD.LoadUIFont(); label.material = bg.material; label.raycastTarget = false;
                label.resizeTextForBestFit = true; label.resizeTextMinSize = 13; label.resizeTextMaxSize = size;
                label.fontSize = size; label.alignment = TextAnchor.MiddleCenter;
                label.horizontalOverflow = HorizontalWrapMode.Wrap;
                label.text = value; label.color = color;
                return label;
            }
            bool zh = Loc.Current == Loc.Lang.Zh;
            string chapter = CampaignBriefing.Chapter(run.chapter);
            Label(Paper("Chapter", 628, 132, 1080, 148, Ink, mapRoot),
                zh ? $"第 {run.chapter + 1} 章   ·   {chapter}" : $"CHAPTER {run.chapter + 1}   ·   {chapter}", 77, Gold);
            // 微微上抬战争学院徽标（y=2024）留出干净边缝不压表框；同时加高表头格高至 58px 消除英文列名挤线
            academy = Paper("Academy", 2030, 2024, 484, 66, Live ? Blue : Ink);
            Label(academy, zh ? "战争学院   〉" : "ACADEMY   >", 41, Ivory);
            troopLabels.Clear();
            for (int i = 0; i < Troops.Length; i++)
                troopLabels[Troops[i]] = Label(Paper(Troops[i], OobCols[i], 2188, 214, 58, Ink), "", 32, Ivory);
        }

        /// <summary>英文编成表表头采用简洁短兵种名（去掉 Kingdom / Border 等冗长前缀），防止宽窄列内挤成糊白线。</summary>
        static string ShortTroopHeader(string full)
        {
            if (Loc.Current == Loc.Lang.Zh || string.IsNullOrEmpty(full)) return full;
            string s = full.Trim();
            foreach (var p in new[] { "Kingdom ", "Border ", "Royal ", "Imperial ", "Heavy " })
                if (s.StartsWith(p, System.StringComparison.OrdinalIgnoreCase) && s.Length > p.Length + 2)
                { s = s.Substring(p.Length); break; }
            if (s.Equals("Crossbowman", System.StringComparison.OrdinalIgnoreCase)) return "Crossbow";
            if (s.Equals("Halberdier", System.StringComparison.OrdinalIgnoreCase)) return "Halberd";
            if (s.Equals("Swordsman", System.StringComparison.OrdinalIgnoreCase)) return "Swords";
            return s;
        }

        static string Key(params int[] a) => string.Join(",", a);

        /// <summary>按存档重画：节点状态、航线颜色、编成表数字、统率 / 星晶 / 纹章。</summary>
        public void Refresh()
        {
            if (run == null || paper == null) return;
            var reach = new HashSet<int>(run.Reachable().Select(n => n.id));
            var path = Path();
            // 同层多面悬浮军旗按前后位置（本地 +Z 朝远处）分配温和阶梯高度（每级 +2.2cm），错开牌面且不挡上方编成表或拦截后排射线
            var openOrder = nodes.Where(v => reach.Contains(v.n.id) && moveT < 0f)
                                 .OrderBy(v => v.root.localPosition.z).ToList();
            var liftById = new Dictionary<int, float>();
            for (int oi = 0; oi < openOrder.Count; oi++)
                liftById[openOrder[oi].n.id] = oi * 0.022f;

            foreach (var v in nodes)
            {
                bool done = v.n.done;
                if (v.mark) Destroy(v.mark.gameObject);
                v.mark = null;
                if (done) v.mark = CampaignArt.Flat(v.root, v.n.kind is NodeKind.Supply or NodeKind.Armory or NodeKind.Ruins ? "check" : "cross", SymH(v.n) * 0.85f, Pencil, new Vector3(0, 0.001f, 0), v.n.id * 31 % 40 - 20, CampaignArt.QTop);
                bool open = reach.Contains(v.n.id) && moveT < 0f;
                v.ring.gameObject.SetActive(open);
                float lift = liftById.TryGetValue(v.n.id, out var lv) ? lv : 0f;
                // 悬浮军旗：能去的节点才有；点选范围 = 地上棋子 + 军旗
                if (open && !v.choice) v.choice = MapChoice.Build(v.root, run, v.n, scenery, () => Eye, lift);
                else if (open && v.choice) v.choice.SetLift(lift);
                else if (!open && v.choice && moveT < 0f) { Destroy(v.choice.gameObject); v.choice = null; }
                v.token = null;
                if (v.choice)
                {
                    var box = MapChoice.HitBoxAt(lift); box.center += v.root.localPosition;
                    if (v.ground.HasValue) box.Encapsulate(v.ground.Value);
                    v.token = box;
                }
                else if (open) v.token = v.ground;
                // 去不了的节点（走过的岔路另一头、更远的层）淡一点；能去的、走过的照常
                bool past = !done && !reach.Contains(v.n.id) && run.at >= 0 && v.n.layer <= run.Node(run.at).layer;
                CampaignArt.Tint(v.sym, past ? new Color(1f, 1f, 1f, 0.38f) : Color.white);
            }
            var dash = CampaignArt.Tex("route_dash"); var solid = CampaignArt.Tex("route_solid");
            foreach (var e in edges)
            {
                var a = e.a >= 0 ? run.Node(e.a) : null; var b = run.Node(e.b);
                bool walked = (a == null || path.Contains(e.a)) && path.Contains(e.b) && b.done;
                bool next = reach.Contains(e.b) && (run.at == e.a);
                var pa = a != null ? NodePos(a) : StartPos; var pb = NodePos(b);
                var d = (pb - pa).normalized;
                float ra = a != null ? SymH(a) * 0.55f : 0.035f, rb = SymH(b) * 0.6f;
                var s = pa + d * ra; var t = pb - d * rb;
                e.f.sharedMesh = CampaignArt.Strip(e.f.sharedMesh, new[] { s, t }, walked ? 0.0035f : next ? 0.0052f : 0.0042f, walked ? 0.05f : next ? 0.028f : 0.024f);   // 墨点虚线：一张贴图 4 个点
                e.r.sharedMaterial = CampaignArt.Mat(walked ? solid : dash, CampaignArt.QRoute, true);
                CampaignArt.Tint(e.r, walked ? Blue : next ? Red : Pencil, 50f);   // 平铺的条带 uv.x 会超过 1，显出值给大（不然被 _Reveal 裁掉）；不能太大：着色器是半精度，过万时 smoothstep 两端相等变 NaN
                e.arrow.gameObject.SetActive(next && moveT < 0f);
                if (next)
                {
                    e.arrow.localPosition = t - d * 0.004f + Vector3.up * 0.0004f;
                    e.arrow.localRotation = Quaternion.AngleAxis(-Mathf.Atan2(d.z, d.x) * Mathf.Rad2Deg, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);
                }
            }
            if (moveT < 0f) marker.localPosition = (run.at >= 0 ? NodePos(run.Node(run.at)) : StartPos) + new Vector3(0f, 0f, -0.045f);
            moveLine.gameObject.SetActive(false);
            RefreshOob();
            SyncOverlayVisibility();
        }

        /// <summary>走过的节点（按顺序）：从起点一路连到现在的位置。存档里没记路径，按“已完成且相连”往回推。</summary>
        HashSet<int> Path()
        {
            var s = new HashSet<int>();
            if (run.at < 0) return s;
            int cur = run.at; s.Add(cur);
            for (int guard = 0; guard < 20; guard++)
            {
                var prev = run.nodes.FirstOrDefault(n => n.done && n.next.Contains(cur));
                if (prev == null) break;
                s.Add(prev.id); cur = prev.id;
            }
            return s;
        }

        void RefreshOob()
        {
            int tot = muster.Sum(t => t.n);
            foreach (var c in cells)
            {
                bool open = run.unlocked.Contains(c.id);
                int fit = run.Get(run.roster, c.id), wnd = run.Get(run.wounded, c.id), dep = muster.FirstOrDefault(t => t.id == c.id)?.n ?? 0;
                int tier = run.Get(run.tiers, c.id);
                string key = Key(open ? 1 : 0, fit, wnd, dep, tier, (int)Loc.Current);
                c.minus.gameObject.SetActive(open && Live); c.plus.gameObject.SetActive(open && Live);
                CampaignArt.Tint(c.mBtn, dep > 0 ? Color.white : Dim); CampaignArt.Tint(c.pBtn, dep < fit && tot < run.cap ? Color.white : Dim);
                if (key == c.lastKey) continue;
                c.lastKey = key;
                var label = troopLabels[c.id];
                label.text = ShortTroopHeader(CampaignBriefing.Troop(run, c.id));
                label.color = tier != 0 ? Gold : open ? Ivory : GoldDim;
                foreach (var t in new[] { c.fit, c.wound, c.dep }) if (t) Destroy(t.gameObject);
                int i = System.Array.IndexOf(Troops, c.id); float x = OobCols[i];
                if (!open)
                {
                    // 还没编入：三格都画一道短横
                    c.fit = CampaignArt.Number(oobRoot, "-", 0.022f, GoldDim, true, 0.5f, LQInk); c.fit.localPosition = P(x, RowFit, 0.002f);
                    c.wound = CampaignArt.Number(oobRoot, "-", 0.022f, GoldDim, true, 0.5f, LQInk); c.wound.localPosition = P(x, RowWound, 0.002f);
                    c.dep = CampaignArt.Number(oobRoot, "-", 0.024f, GoldDim, true, 0.5f, LQInk); c.dep.localPosition = P(x, RowDeploy, 0.002f);
                    continue;
                }
                c.fit = CampaignArt.Number(oobRoot, fit.ToString(), 0.022f, Ivory, true, 0.5f, LQInk); c.fit.localPosition = P(x, RowFit, 0.002f);
                c.wound = CampaignArt.Number(oobRoot, wnd > 0 ? wnd.ToString() : "-", 0.022f, wnd > 0 ? Wound : GoldDim, true, 0.5f, LQInk); c.wound.localPosition = P(x, RowWound, 0.002f);
                c.dep = CampaignArt.Number(oobRoot, dep.ToString(), 0.028f, dep > 0 ? Gold : GoldDim, true, 0.5f, LQInk); c.dep.localPosition = P(x, RowDeploy, 0.002f);
            }
            // 右侧羊皮纸上的数值采用深墨蓝/深红加粗放大，并给左侧标签/纹章槽加深对比，防止在头显白底上发虚
            string ck = Key(tot, run.cap);
            if (ck != capKey) { capKey = ck; if (capNum) Destroy(capNum.gameObject); capNum = CampaignArt.Number(oobRoot, tot + "/" + run.cap, 0.032f, tot > 0 ? Ink : Red, true, 1f, LQInk); capNum.localPosition = P(SideR, (SideRows[0] + SideRows[1]) / 2, 0.002f); }
            string kk = Key(run.crystals);
            if (kk != crysKey) { crysKey = kk; if (crysNum) Destroy(crysNum.gameObject); crysNum = CampaignArt.Number(oobRoot, run.crystals.ToString(), 0.032f, Ink, true, 1f, LQInk); crysNum.localPosition = P(SideR, (SideRows[1] + SideRows[2]) / 2, 0.002f); }
            string rk = string.Join(",", run.relics);
            if (rk != relicKey)
            {
                relicKey = rk; if (relicRoot) Destroy(relicRoot.gameObject);
                relicRoot = new GameObject("Relics").transform; relicRoot.SetParent(oobRoot, false);
                for (int i = 0; i < run.relics.Count && i < 7; i++)
                    CampaignArt.Flat(relicRoot, "badge_" + run.relics[i], 0.026f, Color.white, P((SideL + SideR) / 2 + (i - 3) * 84, SideRows[2] + 128, 0.002f), 0, LQInk);   // 和底图上七个圈对齐
            }
            RefreshNearWings();
        }

        public bool Moving => moveT >= 0f;
        /// <summary>当前手指向/悬停的可达节点（供 HUD 显示中文/英文功能铭牌）。</summary>
        public MapNode HoverNode => Live && moveT < 0f && hover >= 0 && run != null ? run.Node(hover) : null;
        /// <summary>当前悬停节点的世界坐标。</summary>
        public Vector3 HoverNodeWorldPos => HoverNode != null ? transform.TransformPoint(NodePos(HoverNode)) : transform.position;
        /// <summary>当前指向射线落在地图平面上的世界坐标（供 FingerCue 画指向光点）。</summary>
        public Vector3? PointerHitWorld { get; private set; }

        public int PointerHand { get; private set; } = -1;
        public bool PointerHot => HoverNode != null || buttonHover;

        // Cache the raised pieces in map space so rotating or scaling the table never changes their hit areas.
        Bounds? TokenBounds(GameObject piece)
        {
            Bounds? bounds = null;
            foreach (var r in piece.GetComponentsInChildren<MeshRenderer>())
            {
                var m = transform.worldToLocalMatrix * r.localToWorldMatrix;
                var b = r.localBounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x,
                        (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    var p = m.MultiplyPoint3x4(corner);
                    var box = bounds ?? new Bounds(p, Vector3.zero);
                    box.Encapsulate(p);
                    bounds = box;
                }
            }
            return bounds;
        }

        static bool OnPaper(Vector3 p) => Mathf.Abs(p.x) <= PW * .5f && p.z <= PH * .5f && p.z >= P(0, MapBottom, 0).z;

        // A single ray drives the visible dot, tooltip, formation buttons and confirmation.
        bool Project(Ray ray, int hand, out Vector3 point, out int token)
        {
            point = default;
            token = -1;
            onLedger = false;
            // 先看立起来的编成表；地图和编成表都打到时取近的那个
            bool ledgerHit = LedgerHit(ray, out var lp);
            float ledgerDist = ledgerHit ? Vector3.Distance(ray.origin, sheet.TransformPoint(lp)) : float.PositiveInfinity;
            if (MapRay(ray, hand, out point, out token) && Vector3.Distance(ray.origin, transform.TransformPoint(point)) < ledgerDist) return true;
            token = -1;
            if (!ledgerHit) return false;
            point = lp; onLedger = true; PointerHand = hand;
            return true;
        }

        bool MapRay(Ray ray, int hand, out Vector3 point, out int token)
        {
            point = default;
            token = -1;
            var local = new Ray(transform.InverseTransformPoint(ray.origin), transform.InverseTransformVector(ray.direction));
            if (local.direction.y >= -0.001f || local.origin.y < Lift) return false;
            float distance = (Lift - local.origin.y) / local.direction.y;
            foreach (var v in nodes)
            {
                if (!v.ring.gameObject.activeSelf || !v.token.HasValue) continue;
                if (v.token.Value.IntersectRay(local, out float hit) && hit > 0 && hit < distance)
                {
                    distance = hit;
                    token = v.n.id;
                }
            }
            point = local.GetPoint(distance);
            if (!OnPaper(point)) return false;
            PointerHand = hand;
            return true;
        }

        bool ReadPointer(out Vector3 point, out int token, out bool tap, out bool contact)
        {
            var previous = PointerHitWorld;
            int lastHand = PointerHand;
            lastOnLedger = onLedger;
            PointerHitWorld = null;
            PointerHand = -1;
            onLedger = false;
            point = default;
            token = -1;
            contact = tap = false;
            if (!mr || !mr.Active)
            {
                if (!editorCam || Mouse.current == null) return false;
                tap = Mouse.current.leftButton.wasPressedThisFrame;
                return Project(Game.FlyCam.View(editorCam).ScreenPointToRay(Mouse.current.position.ReadValue()), -1, out point, out token);
            }

            tap = mr.PinchDown;
            int first = mr.PinchDownL ? 0 : mr.PinchDownR ? 1 : lastHand >= 0 ? lastHand : 1;
            int count = tap ? 1 : 2;
            if (!mr.ControllerMode)
            {
                for (int k = 0; k < count; k++)
                {
                    int side = k == 0 ? first : 1 - first;
                    var h = side == 0 ? mr.Left : mr.Right;
                    if (!h.tracked) continue;
                    // 手伸到立起来的编成表上直接按
                    var q = sheet ? sheet.InverseTransformPoint(h.pinch ? h.pinchPoint : h.indexTip) : Vector3.down;
                    float qs = ledger ? Mathf.Max(ledger.lossyScale.x, 1e-3f) : 1f;
                    if (sheet && OnLedger(q) && q.y * qs > -.016f && q.y * qs < .05f)
                    {
                        PointerHand = side; onLedger = true;
                        contact = !h.pinch && q.y * qs <= .016f;
                        point = new Vector3(q.x, Lift, q.z);
                        return true;
                    }
                    var p = transform.InverseTransformPoint(h.pinch ? h.pinchPoint : h.indexTip);
                    if (!OnPaper(p) || p.y < -.016f || p.y > .065f) continue;
                    PointerHand = side;
                    contact = !h.pinch && p.y <= .016f;
                    point = new Vector3(p.x, Lift, p.z);
                    return true;
                }
            }

            // Pinching moves the fingertip. Confirm the visible target from the preceding frame.
            if (tap && previous.HasValue && (lastHand == first || lastHand < 0 && !mr.ControllerMode))
            {
                PointerHand = lastHand;
                onLedger = lastOnLedger;
                point = (onLedger ? sheet : transform).InverseTransformPoint(previous.Value);
                token = onLedger ? -1 : hover;
                return true;
            }
            for (int k = 0; k < count; k++)
            {
                int side = k == 0 ? first : 1 - first;
                if (!mr.BestRay(side, out var ray)) continue;
                if (!mr.ControllerMode && Vector3.Angle(ray.direction, mr.cam.transform.forward) > 42f) continue;
                if (Project(ray, side, out point, out token)) return true;
            }
            return !mr.ControllerMode && Project(mr.Gaze, -1, out point, out token);
        }

        bool wasTouching, buttonHover;
        void ClearPointer()
        {
            PointerHitWorld = null;
            hover = PointerHand = -1;
            buttonHover = wasTouching = false;
        }

        void Update()
        {
            if (run == null || paper == null || owner && (owner.Paused || owner.tray && owner.tray.Grabbing)) { ClearPointer(); return; }
            float dt = Time.deltaTime;
            // ── 走向选中的节点：蓝实线从当前位置长出去，我军标跟着滑过去
            if (moveT >= 0f)
            {
                moveT += dt / 1.3f;
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(moveT));
                var to = NodePos(moving);
                var d = (to - moveFrom).normalized;
                var s = moveFrom + d * 0.03f; var e = Vector3.Lerp(s, to - d * 0.032f, k);
                moveLine.gameObject.SetActive(true);
                moveLineF.sharedMesh = CampaignArt.Strip(moveLineF.sharedMesh, new[] { s + Vector3.up * 0.0003f, e + Vector3.up * 0.0003f }, 0.008f, 0.05f);
                marker.localPosition = Vector3.Lerp(moveFrom, to, k) + new Vector3(0f, 0.004f * Mathf.Sin(k * Mathf.PI), -0.045f);
                if (moveT >= 1.25f) { var n = moving; moveT = -1f; moving = null; SyncOverlayVisibility(); OnPick?.Invoke(n); }
                return;
            }
            if (!Live || owner && owner.pause && owner.pause.Captures) { ClearPointer(); return; }
            bool hit = ReadPointer(out var point, out int h, out bool tap, out bool contact);
            if (hit) PointerHitWorld = (onLedger ? sheet : transform).TransformPoint(point);
            bool press = hit && (tap || contact && !wasTouching);
            wasTouching = contact;
            if (hit && h < 0 && !onLedger)
            {
                float best = float.PositiveInfinity;
                foreach (var v in nodes)
                {
                    if (!v.ring.gameObject.activeSelf) continue;
                    var delta = point - v.root.localPosition;
                    float distance = new Vector2(delta.x, delta.z).magnitude;
                    float radius = SymH(v.n) * 1.35f * .5f;
                    if (distance <= radius && distance < best) { best = distance; h = v.n.id; }
                }
            }
            var offset = point - AcademyPos;
            buttonHover = hit && onLedger && Mathf.Abs(offset.x) < 242 * PX && Mathf.Abs(offset.z) < 48 * PX;
            academy.color = buttonHover ? Red : Blue;
            if (buttonHover && press)
            {
                ClearPointer();
                OnAcademy?.Invoke();
                return;
            }
            foreach (var c in cells)
            {
                if (!c.minus.gameObject.activeSelf) continue;
                bool over = hit && onLedger && !buttonHover;
                bool minus = over && (point - c.minus.localPosition).sqrMagnitude < .022f * .022f;
                bool plus = over && (point - c.plus.localPosition).sqrMagnitude < .022f * .022f;
                c.mBtn.transform.localScale = Vector3.one * (minus ? .0225f : .018f);
                c.pBtn.transform.localScale = Vector3.one * (plus ? .0225f : .018f);
                if (!minus && !plus) continue;
                buttonHover = true;
                if (press) Bump(c.id, minus ? -1 : 1);
            }
            if (h != hover && h >= 0 && sound) sound.Cue("hover");
            hover = h;
            foreach (var v in nodes)
            {
                v.hover = Mathf.MoveTowards(v.hover, v.n.id == hover ? 1f : 0f, dt / 0.15f);
                if (!v.ring.gameObject.activeSelf) continue;
                v.pulse += dt;
                float s = SymH(v.n) * 1.35f * (1f + 0.03f * Mathf.Sin(v.pulse * 3f) + 0.18f * v.hover);
                v.ring.transform.localScale = Vector3.one * s;
                v.ring.transform.localRotation = Quaternion.AngleAxis(v.pulse * 12f + v.n.id * 47, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);   // 刻度圈慢慢转
                CampaignArt.Tint(v.ring, Color.Lerp(new Color(.78f, .48f, .09f), Blue, v.hover));
                v.sym.transform.localScale = Vector3.one * SymH(v.n) * (1f + 0.12f * v.hover);
                if (v.choice) v.choice.SetHover(v.n.id == hover);
            }
            if (press && h >= 0)
            {
                var pressed = nodes.FirstOrDefault(v => v.n.id == h);
                if (pressed != null && pressed.choice) pressed.choice.Press();
                if (muster.Sum(t => t.n) == 0 && CampaignRules.IsBattle(run.Node(h).kind))
                {
                    if (sound && Time.time - denyT > 0.4f) sound.Cue("deny");
                    denyT = Time.time;
                }
                else Go(run.Node(h));
            }
        }

        void Bump(string id, int d)
        {
            var e = muster.FirstOrDefault(t => t.id == id);
            int cur = e?.n ?? 0, fit = run.Get(run.roster, id), tot = muster.Sum(t => t.n);
            int nv = cur + d;
            if (nv < 0 || nv > fit || (d > 0 && tot >= run.cap)) { if (sound) sound.Cue("deny"); return; }
            if (e == null) muster.Add(new TroopCount(id, nv)); else e.n = nv;
            muster.RemoveAll(t => t.n <= 0);
            RefreshOob();
            if (sound) sound.Cue("select");
        }

        /// <summary>出发去某个节点：画线 + 走过去，到了发 OnPick。</summary>
        public void Go(MapNode n)
        {
            if (moveT >= 0f || n == null) return;
            ClearPointer();
            moving = n; moveT = 0f;
            moveFrom = run.at >= 0 ? NodePos(run.Node(run.at)) : StartPos;
            foreach (var v in nodes)
            {
                v.ring.gameObject.SetActive(false);
                if (v.choice) v.choice.Choose(v.n == n);   // 选中的升起，其余缩下去
            }
            foreach (var e in edges) e.arrow.gameObject.SetActive(false);
            if (sound) sound.Cue("press");
            Debug.Log($"[Campaign] 出发 → 节点 {n.id}（{n.kind}，第 {n.layer} 层）");
        }

        /// <summary>编辑器验收：直接选第 k 个能去的节点。</summary>
        public void PickReachable(int k) { var r = run.Reachable().ToList(); if (r.Count > 0) Go(r[Mathf.Clamp(k, 0, r.Count - 1)]); }
    }
}
