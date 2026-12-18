using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using WarTable.Campaign;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 12-17 需求 §6：战役布阵的备战区 + 网格。
    /// 沙盘近边两角各一条石托盘（和沙盘对战的兵匣同一位置、同一套材质），我方每个小队一枚棋子（“×8”= 这一队的人数）。
    /// 捏起一枚（编辑器里左键按住）→ 我方布阵区显示网格：空格淡金、已被别的小队占的格子发红；
    /// 拿着走，手下那一格实时高亮（能放 = 亮金、不能放 = 红），落点处一个金圈预览吸附后的位置；
    /// 松手：能放就把这一队整队挪到格子中心（<see cref="Command.BattleCommand.PlaceBlock"/>），不能放就弹回并说明原因。
    /// 开战前可以反复调整；开战后收起。网格单位：码（1 码 = 沙盘上 1 cm）。
    /// </summary>
    public sealed class DeployGrid : MonoBehaviour
    {
        public WarGame game;

        const float Cell = 12f;   // 一格 12 码，正好放下一个 6–8 人的小队
        // 近边两角往中间微收（0.36m），并按当前沙盘缩放动态保底与中央大鼓/左侧亲临钮的安全间隙
        const float TrayZ = 0.775f, TrayX0 = 0.36f, Slot = 0.06f, PieceY = 0.012f, PickR = 0.035f;
        const int PerRow = 5;
        float builtScale = 1f;
        float BoardScale => game && game.board ? Mathf.Max(0.45f, game.board.lossyScale.x) : 1f;
        float EffectiveTrayX0 => Mathf.Max(TrayX0, 0.21f / BoardScale + 0.03f);

        class Piece { public BlockPlan b; public Transform root; public Vector3 rest; public FigureRig rig; public MeshRenderer ring; public bool placed; }
        readonly List<Piece> pieces = new();
        Transform kit, gridRoot, marker;
        MeshRenderer markerR;
        readonly List<MeshRenderer> cells = new();
        int cols, rows; double gx0, gz0;
        int held = -1, heldHand = -1, hover = -1;
        Vector2Int aim = new(-1, -1); bool aimValid, aimOnBoard;
        static Texture2D frameTex;

        public bool Showing => kit && kit.gameObject.activeSelf;
        public bool Holding => Showing && held >= 0;
        /// <summary>手靠着 / 拿着备战区的棋子：这一捏不交给战场。</summary>
        public bool Captures => Showing && (held >= 0 || hover >= 0);

        public static readonly Color Free = new(1f, 0.82f, 0.45f, 0.42f), Busy = new(0.85f, 0.22f, 0.16f, 0.5f),
                                     AimOk = new(1f, 0.86f, 0.42f, 0.95f), AimBad = new(0.95f, 0.2f, 0.14f, 0.95f);

        public void Show(bool on)
        {
            if (on) Build();
            else Clear();
        }

        void Clear()
        {
            if (kit) Destroy(kit.gameObject);
            if (gridRoot) Destroy(gridRoot.gameObject);
            pieces.Clear(); cells.Clear();
            kit = gridRoot = marker = null; markerR = null;
            held = heldHand = hover = -1;
        }

        void Build()
        {
            Clear();
            var cmd = game.Command;
            if (cmd == null || !game.board) return;
            var board = game.board;
            builtScale = BoardScale;
            float tx0 = EffectiveTrayX0;
            kit = new GameObject("CampaignPrepTray").transform; kit.SetParent(board, false);
            var stone = DeckMat("M_DeckStone"); var gilt = DeckMat("M_DeckGilt");
            var blocks = cmd.MyBlocks.ToList();
            // 只要有 2 支及以上小队即左右两侧对称分排（与“两侧备战区”引导一致，避免全部偏挤在右下角切出视野）
            int right = (blocks.Count + 1) / 2;
            int left = blocks.Count - right;
            foreach (var (side, n) in new[] { (-1, right), (1, left) })
            {
                if (n <= 0) continue;
                int r = (n + PerRow - 1) / PerRow, w = Mathf.Min(n, PerRow);
                float len = (w - 1) * Slot + 0.06f, cx = side * (tx0 + (w - 1) * Slot * 0.5f), depth = 0.062f + (r - 1) * 0.06f;
                Prim(PrimitiveType.Cube, kit, new Vector3(cx, 0.004f, TrayZ + (r - 1) * 0.03f), new Vector3(len, 0.012f, depth), stone, "Tray");
                Prim(PrimitiveType.Cube, kit, new Vector3(cx, 0.0105f, TrayZ + (r - 1) * 0.03f + depth * 0.5f - 0.002f), new Vector3(len, 0.0025f, 0.004f), gilt, "Trim");
            }
            for (int i = 0; i < blocks.Count; i++)
            {
                var b = blocks[i];
                int side = i < right ? -1 : 1, slot = i < right ? i : i - right;
                var holder = new GameObject("Squad_" + b.Id + "_" + b.Troop).transform; holder.SetParent(kit, false);
                holder.localPosition = new Vector3(side * (tx0 + (slot % PerRow) * Slot), PieceY, TrayZ + (slot / PerRow) * 0.06f);
                Prim(PrimitiveType.Cylinder, holder, new Vector3(0, 0.0005f, 0), new Vector3(0.036f, 0.0015f, 0.036f), gilt, "Base");
                var ring = CampaignArt.Flat(holder, "ring_1", 0.05f, new Color(1, 1, 1, 0), new Vector3(0, 0.0016f, 0), 0, CampaignArt.QTop);
                var pf = PrefabOf(b.Troop);
                FigureRig rig = null;
                if (pf)
                {
                    var fig = Instantiate(pf, holder, false); fig.name = "Figure";
                    fig.transform.localPosition = new Vector3(0, 0.0013f, 0); fig.transform.localRotation = Quaternion.identity;
                    fig.transform.localScale = Vector3.one * BattleView.TableFigureMul;
                    foreach (var c in fig.GetComponentsInChildren<Collider>(true)) Destroy(c);
                    rig = fig.GetComponent<FigureRig>();
                    SkirmishKit.Pose(rig, b.Troop);
                }
                // 人数印在底座和托盘金边之间的石面上（原先 z=0.03 会被金边挡住）
                var num = CampaignArt.Number(holder, "×" + b.Count, 0.011f, CampaignMap.Gold, true, 0.5f, CampaignArt.QTop + 1);
                num.localPosition = new Vector3(0, -0.0016f, 0.0235f);
                num.localRotation = Quaternion.Euler(0, 180, 0) * num.localRotation;   // 让字正对托盘外侧站着的玩家
                pieces.Add(new Piece { b = b, root = holder, rest = holder.localPosition, rig = rig, ring = ring });
            }
            BuildGrid(cmd);
            Debug.Log($"[DeployGrid] 备战区 {pieces.Count} 枚，网格 {cols}×{rows}（{Cell} 码一格）");
        }

        GameObject PrefabOf(string troop)
        {
            var pf = game.view.PrefabFor(Settings.Era, troop);
            if (!pf && WeaponsData.Troops.TryGetValue(troop, out var def) && !string.IsNullOrEmpty(def.Model)) pf = game.view.PrefabFor(Settings.Era, def.Model);
            return pf;
        }

        Material DeckMat(string name)
        {
            if (game.deck)
                foreach (var r in game.deck.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials) if (m && m.name == name) return m;
            var f = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name + "_Fallback" };
            f.SetColor("_BaseColor", name.Contains("Gilt") ? new Color(0.72f, 0.55f, 0.28f) : new Color(0.2f, 0.19f, 0.18f));
            return f;
        }

        static Transform Prim(PrimitiveType t, Transform parent, Vector3 pos, Vector3 size, Material m, string name)
        {
            var go = GameObject.CreatePrimitive(t); Destroy(go.GetComponent<Collider>());
            go.name = name; go.transform.SetParent(parent, false); go.transform.localPosition = pos; go.transform.localScale = size;
            if (m) go.GetComponent<Renderer>().sharedMaterial = m;
            go.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        // ── 网格：布阵区里居中摆满整格；每格一块贴地的面片（按地形起伏取 5×5 个高度），平时藏着，拿起棋子才显示
        void BuildGrid(Command.BattleCommand cmd)
        {
            var (x0, x1, z0, z1) = cmd.MyZone;
            cols = Mathf.Max(1, (int)((x1 - x0) / Cell)); rows = Mathf.Max(1, (int)((z1 - z0) / Cell));
            gx0 = (x0 + x1) / 2 - cols * Cell / 2; gz0 = (z0 + z1) / 2 - rows * Cell / 2;
            gridRoot = new GameObject("DeployGridCells").transform; gridRoot.SetParent(game.board, false);
            var mat = CampaignArt.Mat(Frame(), CampaignArt.QTop + 2);
            for (int j = 0; j < rows; j++)
                for (int i = 0; i < cols; i++)
                {
                    var go = new GameObject($"Cell_{i}_{j}");
                    go.transform.SetParent(gridRoot, false);
                    go.AddComponent<MeshFilter>().sharedMesh = CellMesh(i, j);
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
                    cells.Add(r);
                }
            markerR = CampaignArt.Quad(gridRoot, "ring_2", 1f, AimOk, CampaignArt.QTop + 3, "DropMarker");
            marker = markerR.transform;
            gridRoot.gameObject.SetActive(false);
        }

        (double x, double z) CellCenter(int i, int j) => (gx0 + (i + 0.5) * Cell, gz0 + (j + 0.5) * Cell);

        /// <summary>模拟坐标（码）→ 沙盘本地落点：本地 x = −sx、z = sz（同 SkirmishKit.Release 的反算），高度贴地形。</summary>
        Vector3 Ground(double sx, double sz, float lift) => game.view.Ground((float)-sx, (float)sz).pos + Vector3.up * lift;

        Mesh CellMesh(int i, int j)
        {
            const int N = 4; const float inset = 0.7f;
            var v = new Vector3[(N + 1) * (N + 1)]; var uv = new Vector2[v.Length]; var tri = new List<int>();
            for (int b = 0; b <= N; b++)
                for (int a = 0; a <= N; a++)
                {
                    double sx = gx0 + i * Cell + inset + (Cell - 2 * inset) * a / N, sz = gz0 + j * Cell + inset + (Cell - 2 * inset) * b / N;
                    v[b * (N + 1) + a] = Ground(sx, sz, 0.0025f);
                    uv[b * (N + 1) + a] = new Vector2(a / (float)N, b / (float)N);
                }
            for (int b = 0; b < N; b++)
                for (int a = 0; a < N; a++)
                {
                    int p = b * (N + 1) + a, q = p + 1, r = p + N + 1, s = r + 1;
                    tri.AddRange(new[] { p, r, q, q, r, s });
                }
            var m = new Mesh { name = "cell" };
            m.vertices = v; m.uv = uv; m.SetTriangles(tri, 0); m.RecalculateNormals(); m.RecalculateBounds();
            // 本地 x 取反后三角形绕向反了：两面都画（CoverUnlit 不剔除背面也无妨），这里按法线朝上翻一次
            if (m.normals.Length > 0 && m.normals[0].y < 0) { m.SetTriangles(tri.Select((t, k) => k % 3 == 1 ? tri[k + 1] : k % 3 == 2 ? tri[k - 1] : t).ToList(), 0); m.RecalculateNormals(); }
            return m;
        }

        /// <summary>格子贴图：细金边 + 很淡的底色（运行时着色），供战役布阵与自由沙盘共用。</summary>
        internal static Texture2D Frame()
        {
            if (frameTex) return frameTex;
            const int S = 64;
            frameTex = new Texture2D(S, S, TextureFormat.RGBA32, true) { name = "deploy_cell", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    int d = Mathf.Min(Mathf.Min(x, S - 1 - x), Mathf.Min(y, S - 1 - y));
                    float a = d < 3 ? 1f : d < 5 ? 0.55f : 0.22f;
                    // 四角加一道短的角标，格子在起伏地形上也看得出边界
                    bool corner = (x < 12 || x > S - 13) && (y < 12 || y > S - 13) && d < 6;
                    if (corner) a = 1f;
                    px[y * S + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            frameTex.SetPixels32(px); frameTex.Apply(true);
            return frameTex;
        }

        bool Occupied(int i, int j, BlockPlan except)
        {
            foreach (var p in pieces)
            {
                if (p.b == except) continue;
                int ci = Mathf.FloorToInt((float)((p.b.X - gx0) / Cell)), cj = Mathf.FloorToInt((float)((p.b.Z - gz0) / Cell));
                if (ci == i && cj == j) return true;
            }
            return false;
        }

        void Update()
        {
            if (!Showing) return;
            if (held < 0 && Mathf.Abs(BoardScale - builtScale) > 0.03f) Build();
            float dt = Time.deltaTime;
            foreach (var p in pieces) SkirmishKit.Tick(p.rig, dt);
            if (game.Now != WarGame.Phase.Deploy || game.Command == null || !game.Command.Deploying) { Drop(false); return; }
            if (game.Paused) return;
            if (heldHand != -2) { if (game.mr && game.mr.Active) HandInput(); else MouseInput(); }
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                if (i != held) p.root.localScale = Vector3.one * Mathf.MoveTowards(p.root.localScale.x, i == hover ? 1.18f : 1f, dt * 3f);
                CampaignArt.Tint(p.ring, p.placed ? new Color(1f, 0.82f, 0.45f, 0.9f) : new Color(1, 1, 1, 0));
            }
            UpdateAim();
        }

        // 布阵期常亮柔和淡金战棋方格，拿起棋子时提亮并显示手下高亮格与旋转吸附圈
        void UpdateAim()
        {
            bool holding = held >= 0;
            bool showGrid = Showing && game.Now == WarGame.Phase.Deploy;
            if (gridRoot.gameObject.activeSelf != showGrid) gridRoot.gameObject.SetActive(showGrid);
            if (!showGrid) { aim = new Vector2Int(-1, -1); aimValid = aimOnBoard = false; return; }
            if (!holding)
            {
                aim = new Vector2Int(-1, -1); aimValid = aimOnBoard = false;
                var idleFree = new Color(Free.r, Free.g, Free.b, 0.24f);
                var idleBusy = new Color(Busy.r, Busy.g, Busy.b, 0.30f);
                for (int j = 0; j < rows; j++)
                    for (int i = 0; i < cols; i++)
                        CampaignArt.Tint(cells[j * cols + i], Occupied(i, j, null) ? idleBusy : idleFree);
                if (markerR) markerR.gameObject.SetActive(false);
                return;
            }
            var p = pieces[held];
            var blp = game.board.InverseTransformPoint(kit.TransformPoint(p.root.localPosition));
            double sx = -blp.x / BoardMap.Yard, sz = blp.z / BoardMap.Yard;
            aimOnBoard = Mathf.Abs(blp.x) < BoardMap.HalfX * BoardMap.Yard * 0.97f && Mathf.Abs(blp.z) < BoardMap.HalfZ * BoardMap.Yard * 0.97f;
            int ai = Mathf.FloorToInt((float)((sx - gx0) / Cell)), aj = Mathf.FloorToInt((float)((sz - gz0) / Cell));
            bool inGrid = aimOnBoard && ai >= 0 && ai < cols && aj >= 0 && aj < rows;
            aim = inGrid ? new Vector2Int(ai, aj) : new Vector2Int(-1, -1);
            aimValid = inGrid && !Occupied(ai, aj, p.b);
            float t = Time.time;
            for (int j = 0; j < rows; j++)
                for (int i = 0; i < cols; i++)
                {
                    bool busy = Occupied(i, j, p.b);
                    var c = aim.x == i && aim.y == j ? (aimValid ? AimOk : AimBad) : busy ? Busy : Free;
                    CampaignArt.Tint(cells[j * cols + i], c);
                }
            markerR.gameObject.SetActive(aimOnBoard);
            if (aimOnBoard)
            {
                // 能放：圈吸附到格子中心；不能放：圈跟着手、红色
                var (cx, cz) = inGrid ? CellCenter(ai, aj) : (sx, sz);
                marker.localPosition = Ground(cx, cz, 0.004f);
                marker.localRotation = Quaternion.AngleAxis(t * 40f, Vector3.up) * Quaternion.Euler(90, 0, 0);
                marker.localScale = Vector3.one * (Cell * BoardMap.Yard * (aimValid ? 0.85f + 0.05f * Mathf.Sin(t * 6f) : 0.7f));
                CampaignArt.Tint(markerR, aimValid ? AimOk : AimBad);
            }
        }

        void HandInput()
        {
            var mr = game.mr;
            if (held >= 0)
            {
                var h = heldHand == 1 ? mr.Right : mr.Left;
                if (h.tracked && h.pinch)
                {
                    pieces[held].root.localPosition = kit.InverseTransformPoint(h.pinchPoint) - new Vector3(0f, 0.03f, 0f);
                    return;
                }
                Release();
                return;
            }
            hover = -1;
            for (int side = 0; side < 2; side++)
            {
                var h = side == 1 ? mr.Right : mr.Left;
                if (!h.tracked) continue;
                int best = Nearest(kit.InverseTransformPoint(h.pinchPoint), PickR * 1.2f);
                if (best >= 0) hover = best;
                bool down = side == 1 ? mr.PinchDownR : mr.PinchDownL;
                if (down && best >= 0) { Pick(best, side); mr.Haptic(side, 0.3f, 0.04f); return; }
            }
        }

        void MouseInput()
        {
            var cam = FlyCam.View(game.previewCamera ? game.previewCamera : Camera.main);
            if (!cam || Mouse.current == null) return;
            var ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            var board = game.board;
            var plane = new Plane(board.up, board.TransformPoint(new Vector3(0f, 0.02f, 0f)));
            if (held >= 0)
            {
                if (Mouse.current.leftButton.isPressed)
                {
                    if (plane.Raycast(ray, out float t)) pieces[held].root.localPosition = kit.InverseTransformPoint(ray.GetPoint(t)) + new Vector3(0f, 0.015f, 0f);
                    return;
                }
                Release();
                return;
            }
            hover = -1;
            float bestD = PickR * board.lossyScale.x;
            for (int i = 0; i < pieces.Count; i++)
            {
                var c = pieces[i].root.TransformPoint(new Vector3(0f, 0.02f, 0f));
                float d = Vector3.Cross(ray.direction, c - ray.origin).magnitude;
                if (d < bestD) { bestD = d; hover = i; }
            }
            if (hover >= 0 && Mouse.current.leftButton.wasPressedThisFrame) Pick(hover, -1);
        }

        int Nearest(Vector3 local, float r)
        {
            int best = -1; float bd = r;
            for (int i = 0; i < pieces.Count; i++)
            {
                float d = Vector3.Distance(local, pieces[i].root.localPosition + new Vector3(0f, 0.02f, 0f));
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        void Pick(int i, int hand)
        {
            held = i; heldHand = hand; hover = -1;
            pieces[i].root.localScale = Vector3.one * 1.25f;
            if (game.sound) game.sound.Cue("select");
        }

        /// <summary>松手：能放的格子 = 这一队挪过去；落在沙盘上但不能放 = 弹回并说明；其他地方 = 放回托盘。</summary>
        void Release()
        {
            if (held < 0) return;
            UpdateAim();
            var p = pieces[held];
            bool zh = Loc.Current == Loc.Lang.Zh;
            if (aimValid)
            {
                var (cx, cz) = CellCenter(aim.x, aim.y);
                if (game.Command.PlaceBlock(p.b.Id, cx, cz))
                {
                    p.placed = true;
                    Debug.Log($"[DeployGrid] {p.b.Troop}×{p.b.Count} → 格 ({aim.x},{aim.y}) = ({cx:F0},{cz:F0}) 码");
                    Drop(true);
                    return;
                }
            }
            if (aimOnBoard)
            {
                game.Command?.Say(aim.x >= 0 ? (zh ? "这一格已经有部队了" : "That square is taken")
                                             : (zh ? "只能布在我方布阵区（亮出来的网格）" : "Deploy inside your highlighted grid"));
                if (game.sound) game.sound.Cue("deny");
                Drop(false);
                return;
            }
            Drop(true);
        }

        void Drop(bool sound)
        {
            if (held < 0) return;
            var p = pieces[held];
            p.root.localPosition = p.rest; p.root.localScale = Vector3.one;
            held = heldHand = -1;
            if (markerR) markerR.gameObject.SetActive(false);
            if (sound && game.sound) game.sound.Cue("stamp");
        }

        /// <summary>编辑器验收：拿起第 k 枚悬在格 (i, j) 上方（不松手），用来截图看网格和预览。</summary>
        public void TestHold(int k, int i, int j)
        {
            if (k < 0 || k >= pieces.Count) return;
            held = k; heldHand = -2;   // -2：脚本拿着，鼠标 / 手都不接管
            var (cx, cz) = CellCenter(i, j);
            pieces[k].root.localPosition = kit.InverseTransformPoint(game.board.TransformPoint(Ground(cx, cz, 0.03f)));
            pieces[k].root.localScale = Vector3.one * 1.25f;
            UpdateAim();
        }

        /// <summary>编辑器验收：把第 k 枚直接放到格 (i, j)，返回是否成功（走和松手同一条路径）。</summary>
        public bool TestPlace(int k, int i, int j)
        {
            if (k < 0 || k >= pieces.Count || i < 0 || i >= cols || j < 0 || j >= rows) return false;
            TestHold(k, i, j);
            bool ok = aimValid;
            Release();
            return ok && pieces[k].placed;
        }
        public int Count => pieces.Count;
        public (int cols, int rows) Size => (cols, rows);
        public Transform PieceRoot(int k) => k >= 0 && k < pieces.Count ? pieces[k].root : null;
        public Vector3 CellWorld(int i, int j) { var (cx, cz) = CellCenter(i, j); return game.board.TransformPoint(Ground(cx, cz, 0f)); }
        public BlockPlan BlockOf(int k) => pieces[k].b;
        public bool HeldAimValid => held >= 0 && aimValid;
    }
}
