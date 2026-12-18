using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 沙盘边缘的备战棋子（12-17 反馈 5.1“将棋子摆放在沙盘边缘”）。
    /// 进沙盘（布阵 / 开战 / 结算）时，底座左右两侧的雕花立面里各抽出一条胡桃木搁板，备战托盘当前编组的棋子一个接一个立上去；
    /// 离开沙盘或切到真人比例时，棋子先依次沉下去，搁板再推回去。只是陈列，不参与战斗（用户 12-17：备战区暂不接对战）。
    /// 照 PICO 眼手范式：看着（或手伸过去）+ 捏一下 = 原地转一圈给你看；捏住不放 = 拿起来，跟手走、跟手腕转；
    /// 松手吸到最近的搁板位置（两边都行，自动让开旁边的棋子），放不下就沿弧线飞回原处；位置和朝向都存档。
    /// 编辑器：鼠标左键按住拖、滚轮转。
    /// 全部挂在沙盘下面、跟着沙盘缩放（和控制台、时代托盘一样）。
    /// </summary>
    [DefaultExecutionOrder(-20)]
    public sealed class RimPieces : MonoBehaviour
    {
        public WarGame game;
        public Material walnut, iron;

        public static RimPieces I { get; private set; }

        /// <summary>手 / 鼠标正对着、按着或拿着边缘的棋子：这一捏不交给战场（WarGame 的 onOrders / on3dDeck 读它）。</summary>
        public static bool Captures => I && I.shelfK > 0.5f && (I.hover != null || I.pend != null || I.carry != null || I.settling);

        // ---- 沙盘本地尺寸（米，随沙盘缩放）。玩家在 +z 一侧，左手边是 +x
        const float EX = BoardMap.HalfX * BoardMap.Yard;
        const float PlinthOut = EX + 0.0125f;                 // 底座雕花立面（GrimDioramaOverhaul.ChamferOut）
        const float ShelfD = 0.1f, ShelfT = 0.011f, ShelfTop = -0.036f;   // 搁板从立面里抽出来：顶面比胡桃木台阶低 4 mm，厚度在立面范围内
        const float Z0 = -0.12f, Z1 = 0.711f;                 // 搁板沿边的范围（靠玩家这一半）；近端和底座前沿（0.715）齐平，纸签才不会躲在地形崖面后面
        const float ZHi = Z1 - 0.04f;                         // 棋子能放到的最近端（再往近是纸签）
        const float PieceH = 0.13f, MaxFoot = 0.085f, DiscR = 0.044f, DiscH = 0.007f;
        const float Gap = 0.006f;                             // 两尊之间至少留的空（外接圆之外）

        static float ShelfX(int s) => s * (PlinthOut + ShelfD * 0.5f);   // s = +1 左手边 / -1 右手边

        sealed class Item
        {
            public string id; public PieceView v; public Transform mount;
            public int side; public float z, yaw, pop, popAt, spin;
            public bool auto;   // 自动排的位置（按默认半径找的空）：模型都到了按真实外接圆重排一遍
            public bool placed = true;   // 重排时还没排到的不挡别人
            public float R => v != null && v.radius > 0f ? v.radius : 0.055f;
        }

        sealed class Carry
        {
            public Item it; public int hand; public float t0, lost, released, yaw;
            public Quaternion hand0, rot0; public Vector3 start;
            public int fromSide; public float fromZ, fromYaw;
        }

        readonly List<Item> items = new();
        readonly Transform[] shelves = new Transform[2], labels = new Transform[2];
        int labelLang = -1;
        Transform root, ring;
        Mesh discMesh, ringMesh;
        Material ringMat;
        float shelfK;
        bool loaded, popsArmed, settling, autoPending;
        Item hover, pend;
        int pendHand; float pendT; Vector3 pendPos; Vector2 pendMouse;
        Carry carry;
        Vector3? debugTarget; float debugYaw;
        readonly List<Ray> rays = new();

        public bool Shown => shelfK >= 1f;
        public int Count => items.Count;

        void Awake() { I = this; }
        void OnDestroy() { if (I == this) I = null; }

        // ================================================================ 搭

        void Build()
        {
            if (root || !game || !game.board) return;
            root = new GameObject("RimPieces").transform;
            root.SetParent(game.board, false);
            discMesh = PieceLibrary.Lathe(new[] { new Vector2(0f, 0f), new Vector2(DiscR, 0f), new Vector2(DiscR + 0.0012f, DiscH * 0.45f), new Vector2(DiscR - 0.0012f, DiscH), new Vector2(0f, DiscH) }, 40);
            float rr = 0.04f;
            ringMesh = PieceLibrary.Lathe(new[] { new Vector2(rr - 0.0035f, 0f), new Vector2(rr, 0f), new Vector2(rr, 0.0016f), new Vector2(rr - 0.0035f, 0.0016f), new Vector2(rr - 0.0035f, 0f) }, 48);
            ringMat = new Material(iron) { name = "M_RimRing" };
            ringMat.SetColor("_BaseColor", new Color(0.95f, 0.72f, 0.3f, 1f));
            if (ringMat.HasProperty("_EmissionColor")) { ringMat.EnableKeyword("_EMISSION"); ringMat.SetColor("_EmissionColor", new Color(0.55f, 0.36f, 0.1f)); }
            ring = MeshObj(root, ringMesh, ringMat, "DropRing");
            ring.gameObject.SetActive(false);

            for (int k = 0; k < 2; k++)
            {
                int s = k == 0 ? 1 : -1;
                var sh = new GameObject(s > 0 ? "ShelfL" : "ShelfR").transform; sh.SetParent(root, false);
                shelves[k] = sh;
                float len = Z1 - Z0, zc = (Z0 + Z1) * 0.5f;
                // 搁板本体（多出来的一截藏在立面里面），前沿一根铁条挡着，两头铁包头
                var board = MeshObj(sh, PieceLibrary.ChamferBox(new Vector3(ShelfD + 0.03f, ShelfT, len), 0.002f), walnut, "Board");
                board.localPosition = new Vector3(s * (PlinthOut + ShelfD * 0.5f - 0.015f), ShelfTop - ShelfT * 0.5f, zc);
                var lip = MeshObj(sh, PieceLibrary.ChamferBox(new Vector3(0.004f, 0.006f, len + 0.004f), 0.0012f), iron, "Lip");
                lip.localPosition = new Vector3(s * (PlinthOut + ShelfD + 0.001f), ShelfTop - 0.0015f, zc);
                for (int e = -1; e <= 1; e += 2)
                {
                    var cap = MeshObj(sh, PieceLibrary.ChamferBox(new Vector3(ShelfD + 0.004f, ShelfT + 0.003f, 0.004f), 0.001f), iron, "Cap");
                    cap.localPosition = new Vector3(s * (PlinthOut + ShelfD * 0.5f + 0.001f), ShelfTop - ShelfT * 0.5f, zc + e * (len * 0.5f + 0.001f));
                }
                // 靠玩家那头贴一张“备战托盘”纸签（同棋子库托盘上那张贴图），斜躺着朝玩家
                var label = new GameObject("Label").transform; label.SetParent(sh, false);
                label.localPosition = new Vector3(s * (PlinthOut + ShelfD * 0.5f), ShelfTop + 0.0012f, Z1 - 0.004f);
                label.localRotation = Quaternion.Euler(55f, 180f, s * 1.2f);   // 纸面朝 −z → 转过来朝玩家（+z），再往后躺 55°（纸面朝上偏玩家，正对站着的视线）
                labels[k] = label;
                sh.gameObject.SetActive(false);
            }
        }

        /// <summary>纸签贴图跟着语言换（开局时看一次；局中不会换语言）。</summary>
        void SyncLabels()
        {
            int l = (int)Loc.Current;
            if (l == labelLang) return;
            labelLang = l;
            var tex = Resources.Load<Texture2D>("Pieces/ui/rim_hdr_" + (Loc.Current == Loc.Lang.Zh ? "zh" : "en"));
            for (int k = 0; k < labels.Length; k++)
            {
                var lb = labels[k];
                if (!lb) continue;
                for (int i = lb.childCount - 1; i >= 0; i--) Destroy(lb.GetChild(i).gameObject);
                if (!tex) continue;
                // 搁板只有 10 cm 深：纸签最宽 12 cm（英文 MUSTER 往外多出一点，悬在搁板外沿外），内侧离沙盘底座 6 mm，绝不插进底座
                float aspect = (float)tex.width / tex.height;
                float h = Mathf.Min(0.034f, 0.12f / aspect), w = h * aspect;
                int s = k == 0 ? 1 : -1;
                lb.localPosition = new Vector3(s * (PlinthOut + 0.006f + w * 0.5f), lb.localPosition.y, lb.localPosition.z);
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                Destroy(q.GetComponent<Collider>());
                q.name = "tray_hdr"; q.transform.SetParent(lb, false);
                q.transform.localPosition = new Vector3(0f, h * 0.5f, 0f);
                q.transform.localScale = new Vector3(w, h, 1f);
                var r = q.GetComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
                r.sharedMaterial = WarTable.Campaign.CampaignArt.Mat(tex, WarTable.Campaign.CampaignArt.QTop);
            }
        }

        static Transform MeshObj(Transform parent, Mesh mesh, Material mat, string name)
        {
            var t = new GameObject(name).transform; t.SetParent(parent, false);
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = t.gameObject.AddComponent<MeshRenderer>(); r.sharedMaterial = mat;
            return t;
        }

        // ================================================================ 什么时候出来

        bool debugForceShow;

        bool Wanted()
        {
            if (!game || !game.board || !game.board.gameObject.activeInHierarchy) return false;
            if (game.tray && game.tray.Immersive) return false;   // 真人比例站在战场里时收起
            // 战役模式已有 DeployGrid、沙盘对战已有 SkirmishKit、MOBA 推塔为自动/轻RTS推塔；
            // 为避免两侧弹出比防御塔大两倍的 40K 纯摆件导致概念撞车与比例割裂，正常玩法局内不展开纯陈列搁板（专项测试通过 DebugReload 显式开启）。
            if (!debugForceShow && (game.CampaignMode || game.SkirmishMode || game.Battle?.Moba != null)) return false;
            var n = game.Now;
            return n == WarGame.Phase.Deploy || n == WarGame.Phase.Fight || n == WarGame.Phase.Over;
        }

        void Load()
        {
            Build();
            Unload();
            SyncLabels();
            var recs = new List<PieceStore.OwnedPiece>();
            string g = PieceStore.TrayGroup.ToString();
            foreach (var r in PieceStore.OwnedList)
                if (r.zone == PieceStore.Zone.Tray && PieceStore.GroupOf(r) == g && PieceCatalog.Get(r.id).Valid) recs.Add(r);
            // 先摆存过位置的，再给没摆过的找空：按托盘格位左右交替、从靠玩家那头往里找第一个空位，3/4 侧身朝着玩家和沙盘中间
            recs.Sort((a, b) => { int x = Saved(a) ? 0 : 1, y = Saved(b) ? 0 : 1; return x != y ? x.CompareTo(y) : Slot(a).CompareTo(Slot(b)); });   // 一次排完（List.Sort 不稳定，分两次排会打乱格位顺序）
            int auto = 0;
            foreach (var r in recs)
            {
                var it = new Item { id = r.id };
                if (r.rim != null && r.rim.Length >= 3) { it.side = r.rim[0] >= 0f ? 1 : -1; it.z = Mathf.Clamp(r.rim[1], Z0 + 0.03f, ZHi - 0.03f); it.yaw = r.rim[2]; }   // 夹紧：范围改过或旧存档不压到纸签
                else
                {
                    int side = auto % 2 == 0 ? 1 : -1; auto++;
                    if (!FreeZ(null, side, ZHi, it.R, out float z))
                    {
                        side = -side;
                        if (!FreeZ(null, side, ZHi, it.R, out z)) z = ZHi - 0.07f;   // 两边都满了（一组最多 8 个，正常不会）
                    }
                    it.side = side; it.z = z; it.yaw = -45f * side; it.auto = true;
                }
                it.mount = new GameObject("Rim_" + r.id).transform;
                it.mount.SetParent(Shelf(it.side), false);
                it.mount.localScale = Vector3.zero;
                MeshObj(it.mount, discMesh, walnut, "Disc");
                it.v = new PieceView(it.mount, "Piece");
                it.v.holder.localPosition = new Vector3(0f, DiscH, 0f);
                it.v.SetLayer(1u);   // 吃沙盘的太阳光
                it.v.Bind(r.id, PieceH, MaxFoot);
                Place(it);
                items.Add(it);
            }
            loaded = true;
            autoPending = items.Exists(x => x.auto);
        }

        /// <summary>没摆过的那几尊：等这一组模型全到了（知道真实外接圆），按托盘格位顺序一个个找空位（左右交替、从靠玩家那头往里）。</summary>
        void AutoLayout()
        {
            foreach (var it in items) if (!it.v.Ready && it.v.Loading) return;
            autoPending = false;
            foreach (var it in items) if (it.auto) it.placed = false;
            int k = 0;
            foreach (var it in items)
            {
                if (!it.auto) continue;
                int side = k % 2 == 0 ? 1 : -1; k++;
                if (!FreeZ(it, side, ZHi, it.R, out float z)) { side = -side; if (!FreeZ(it, side, ZHi, it.R, out z)) z = ZHi - 0.07f; }
                it.side = side; it.z = z; it.yaw = -45f * side; it.placed = true; it.auto = false;
                it.mount.SetParent(Shelf(side), false);
                Place(it);
            }
        }

        static bool Saved(PieceStore.OwnedPiece r) => r.rim != null && r.rim.Length >= 3;

        static int Slot(PieceStore.OwnedPiece r) => r.pose != null && r.pose.Length >= 1 ? Mathf.RoundToInt(r.pose[0]) : 99;

        void Unload()
        {
            foreach (var it in items) { it.v?.Clear(); if (it.mount) Destroy(it.mount.gameObject); }
            items.Clear();
            hover = pend = null; carry = null; settling = false; popsArmed = false;
            if (ring) ring.gameObject.SetActive(false);
            loaded = false;
        }

        Transform Shelf(int side) => shelves[side > 0 ? 0 : 1];

        void Place(Item it)
        {
            it.mount.localPosition = new Vector3(ShelfX(it.side), ShelfTop, it.z);
            it.mount.localRotation = Quaternion.Euler(0f, it.yaw, 0f);
        }

        // ================================================================ 每帧

        void Update()
        {
            if (!game) return;
            float dt = Time.deltaTime;
            bool phase = Wanted();
            if (phase && !loaded && shelfK <= 0f) Load();
            bool want = phase && items.Count > 0;   // 这一组托盘是空的：不抽搁板

            bool piecesDown = true;
            foreach (var it in items) if (it.pop > 0.001f) piecesDown = false;
            if (want) shelfK = Mathf.MoveTowards(shelfK, 1f, dt / 0.55f);
            else if (piecesDown && carry == null && !settling) shelfK = Mathf.MoveTowards(shelfK, 0f, dt / 0.45f);
            if (!phase && shelfK <= 0f && loaded) Unload();

            float e = Smooth(shelfK);
            for (int k = 0; k < 2; k++)
            {
                if (!shelves[k]) continue;
                int s = k == 0 ? 1 : -1;
                shelves[k].gameObject.SetActive(shelfK > 0.001f);
                shelves[k].localPosition = new Vector3(-s * (ShelfD + 0.012f) * (1f - e), 0f, 0f);   // 从立面里抽出来
            }

            // 搁板抽到头，棋子一个接一个冒上来；要走的时候一起沉下去
            if (want && shelfK >= 1f && !popsArmed)
            {
                popsArmed = true;
                for (int i = 0; i < items.Count; i++) items[i].popAt = Time.time + 0.1f + i * 0.12f;
                if (game.sound) game.sound.Cue("page");
            }
            if (!want) popsArmed = false;
            if (autoPending) AutoLayout();
            foreach (var it in items)
            {
                if (carry != null && carry.it == it) continue;
                bool up = want && popsArmed && Time.time >= it.popAt && it.v.Ready;
                it.pop = Mathf.MoveTowards(it.pop, up ? 1f : 0f, dt / (up ? 0.32f : 0.22f));
                it.mount.localScale = Vector3.one * (up ? BackOut(it.pop) : Smooth(it.pop));
            }

            if (!game.Paused && Shown && popsArmed) HandleInput(dt);
            else { hover = null; pend = null; }
            if (carry != null) TickCarry(dt);
        }

        // ================================================================ 输入

        void HandleInput(float dt)
        {
            if (carry != null || settling) { hover = null; return; }
            var mr = game.mr;
            bool xr = mr && mr.Active;
            rays.Clear();
            if (xr) mr.Pointers(rays);
            else
            {
                var cam = FlyCam.View(game.previewCamera ? game.previewCamera : Camera.main);
                if (cam && Mouse.current != null) rays.Add(cam.ScreenPointToRay(Mouse.current.position.ReadValue()));
            }

            // 先看手是不是直接伸到了某一尊旁边（4 cm 内），再看视线 / 指向
            Item best = null; float bestD = float.MaxValue;
            if (xr)
                for (int side = 0; side < 2; side++)
                {
                    var h = side == 0 ? mr.Left : mr.Right;
                    if (!h.tracked) continue;
                    foreach (var it in items)
                    {
                        if (it.pop < 0.9f) continue;
                        float d = Mathf.Sqrt(WorldBounds(it).SqrDistance(h.pinchPoint));
                        if (d < 0.04f && d < bestD) { best = it; bestD = d; }
                    }
                }
            if (best == null)
                foreach (var ray in rays)
                    foreach (var it in items)
                    {
                        if (it.pop < 0.9f) continue;
                        if (WorldBounds(it).IntersectRay(ray, out float d) && d < bestD) { best = it; bestD = d; }
                    }
            hover = best;

            if (pend != null) { TickPress(); return; }
            bool down = xr ? mr.PinchDown : Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
            if (down && hover != null)
            {
                pend = hover; pendT = Time.time;
                if (xr) { pendHand = mr.PinchDownR ? 1 : mr.PinchDownL ? 0 : Mathf.Max(0, mr.LastPointerHand); pendPos = Hand(pendHand).pinchPoint; }
                else { pendHand = -1; pendMouse = Mouse.current.position.ReadValue(); }
            }
        }

        Bounds WorldBounds(Item it)
        {
            float s = Mathf.Max(1e-4f, it.v.holder.lossyScale.y);
            float h = Mathf.Max(0.03f, it.v.height) * s, f = Mathf.Max(0.03f, it.v.foot * 0.8f) * s;
            return new Bounds(it.v.holder.position + it.v.holder.up * (h * 0.5f), new Vector3(f, h, f));
        }

        HandState Hand(int side) => game.mr == null ? default : side == 0 ? game.mr.Left : game.mr.Right;

        void TickPress()
        {
            bool held; float moved;
            if (pendHand >= 0) { var h = Hand(pendHand); held = h.pinch || !h.tracked && Time.time - pendT < 0.2f; moved = h.tracked ? Vector3.Distance(h.pinchPoint, pendPos) : 0f; }
            else { held = Mouse.current != null && Mouse.current.leftButton.isPressed; moved = Mouse.current != null ? (Mouse.current.position.ReadValue() - pendMouse).magnitude * 0.0025f : 0f; }
            float age = Time.time - pendT;
            if (!held)
            {
                if (age < 0.5f && pend.v.Ready) StartCoroutine(SpinOnce(pend));
                pend = null;
                return;
            }
            if (age >= 0.3f || moved >= 0.025f) { StartCarry(pend, pendHand); pend = null; }
        }

        /// <summary>点一下：原地抬一点、转一整圈给你看，再落回去。</summary>
        IEnumerator SpinOnce(Item it)
        {
            if (it.spin > 0f) yield break;
            if (game.sound) game.sound.Cue("select");
            var t = it.v.holder; var p0 = t.localPosition;
            for (float u = 0f; u < 1f && t; u += Time.deltaTime / 1.1f)
            {
                it.spin = u;
                float e = Smooth(u);
                t.localPosition = p0 + Vector3.up * (0.012f * Mathf.Sin(e * Mathf.PI));
                t.localRotation = Quaternion.Euler(0f, 360f * e, 0f);
                yield return null;
            }
            it.spin = 0f;
            if (t) { t.localPosition = p0; t.localRotation = Quaternion.identity; }
        }

        // ================================================================ 拿起 / 拿着 / 放下

        void StartCarry(Item it, int hand)
        {
            if (carry != null || !it.v.Ready) return;
            var c = new Carry { it = it, hand = hand, t0 = Time.time, fromSide = it.side, fromZ = it.z, fromYaw = it.yaw };
            it.mount.SetParent(root, true);
            it.v.Hero(true);   // 拿近了看：换细看档
            c.rot0 = it.mount.rotation;
            c.start = it.mount.position + game.board.up * (0.05f * game.board.lossyScale.y);
            c.yaw = it.yaw;
            if (hand >= 0) c.hand0 = HandRot(Hand(hand));
            carry = c;
            debugTarget = null;
            if (game.sound) game.sound.Cue("select");
            if (game.mr && game.mr.ControllerMode && hand >= 0) game.mr.Haptic(hand, 0.2f, 0.03f);
        }

        static Quaternion HandRot(HandState h)
        {
            var f = h.indexTip - h.palm;
            if (f.sqrMagnitude < 1e-6f) f = Vector3.forward;
            var up = h.palmNormal.sqrMagnitude > 1e-6f ? -h.palmNormal : Vector3.up;
            return Quaternion.LookRotation(f.normalized, up);
        }

        void TickCarry(float dt)
        {
            var c = carry;
            var t = c.it.mount;
            var board = game.board;
            float s = Mathf.Max(1e-4f, board.lossyScale.y);
            float h = (Mathf.Max(0.05f, c.it.v.height) + DiscH) * s;
            bool release = false, lost = false;
            Vector3 center; Quaternion rot;
            if (c.hand >= 0)
            {
                var hs = Hand(c.hand);
                if (!hs.tracked)
                {
                    c.lost += dt; lost = c.lost > 0.5f;
                    center = t.position + t.up * (h * 0.5f); rot = t.rotation;
                }
                else
                {
                    c.lost = 0f;
                    center = hs.pinchPoint + Vector3.down * 0.01f;
                    rot = HandRot(hs) * Quaternion.Inverse(c.hand0) * c.rot0;
                    c.released = hs.pinch ? 0f : c.released + dt;   // 连续 0.06 秒都是松的才算松手（手追踪偶尔一帧误判）
                    release = c.released > 0.06f;
                }
            }
            else if (c.hand == -2)
            {
                var bp = debugTarget.HasValue ? board.TransformPoint(debugTarget.Value) : c.start;
                rot = board.rotation * Quaternion.Euler(0f, debugYaw, 0f);
                center = bp + rot * Vector3.up * (h * 0.5f);
            }
            else
            {
                var cam = FlyCam.View(game.previewCamera ? game.previewCamera : Camera.main);
                var ms = Mouse.current;
                if (!cam || ms == null) { release = true; center = t.position; rot = t.rotation; }
                else
                {
                    // 鼠标：贴着搁板顶面那一层平面走（不然很难把东西“放下去”）
                    var ray = cam.ScreenPointToRay(ms.position.ReadValue());
                    var plane = new Plane(board.up, board.TransformPoint(new Vector3(0f, ShelfTop + 0.02f, 0f)));
                    center = plane.Raycast(ray, out float d) ? ray.GetPoint(d) + board.up * (h * 0.5f) : t.position + t.up * (h * 0.5f);
                    c.yaw += ms.scroll.ReadValue().y > 0f ? 15f : ms.scroll.ReadValue().y < 0f ? -15f : 0f;
                    rot = board.rotation * Quaternion.Euler(0f, c.yaw, 0f);
                    release = !ms.leftButton.isPressed;
                }
            }

            float k = 1f - Mathf.Exp(-dt * (Time.time - c.t0 < 0.25f ? 14f : 28f));
            var basePos = center - rot * Vector3.up * (h * 0.5f);
            t.SetPositionAndRotation(Vector3.Lerp(t.position, basePos, k), Quaternion.Slerp(t.rotation, rot, k));

            bool ok = Query(c.it, board.InverseTransformPoint(t.position), out int side, out float z);
            if (ok)
            {
                ring.gameObject.SetActive(true);
                ring.localPosition = new Vector3(ShelfX(side), ShelfTop + 0.0004f, z);
                ring.localScale = Vector3.one * Mathf.Clamp(c.it.R / 0.04f * 0.9f, 0.7f, 1.5f);
            }
            else ring.gameObject.SetActive(false);

            if (lost) { StartCoroutine(DropSeq(c, false, 0, 0f, hover: true)); return; }
            if (release && Time.time - c.t0 > 0.12f) StartCoroutine(DropSeq(c, ok, side, z, hover: false));
        }

        /// <summary>在沙盘本地点 p 松手能落到哪：离某条搁板够近 → 那条搁板上离 p.z 最近、又不碰到别的棋子的位置。</summary>
        bool Query(Item self, Vector3 p, out int side, out float z)
        {
            side = p.x >= 0f ? 1 : -1; z = 0f;
            float ax = Mathf.Abs(p.x);
            if (ax < PlinthOut - 0.06f || ax > PlinthOut + ShelfD + 0.12f) return false;
            if (p.y < ShelfTop - 0.08f || p.y > ShelfTop + 0.2f) return false;
            if (p.z < Z0 - 0.08f || p.z > Z1 + 0.08f) return false;
            return FreeZ(self, side, p.z, self.R, out z);
        }

        /// <summary>side 这条搁板上离 target 最近、又不碰到别的棋子（外接圆 + 6 mm）的位置。</summary>
        bool FreeZ(Item self, int side, float target, float r, out float z)
        {
            z = 0f;
            float lo = Z0 + Mathf.Min(r, 0.05f), hi = ZHi - Mathf.Min(r, 0.05f);
            if (lo > hi) return false;
            // 被别的棋子占掉的区间
            var blocked = new List<Vector2>();
            foreach (var o in items)
            {
                if (o == self || o.side != side || !o.placed) continue;
                float need = r + o.R + Gap;
                blocked.Add(new Vector2(o.z - need, o.z + need));
            }
            float t0 = Mathf.Clamp(target, lo, hi);
            var cands = new List<float> { t0 };
            foreach (var b in blocked) { cands.Add(b.x - 0.0005f); cands.Add(b.y + 0.0005f); }
            float bestD = float.MaxValue; bool found = false;
            foreach (var cz in cands)
            {
                if (cz < lo - 1e-4f || cz > hi + 1e-4f) continue;
                bool free = true;
                foreach (var b in blocked) if (cz > b.x && cz < b.y) { free = false; break; }
                if (!free) continue;
                float d = Mathf.Abs(cz - target);
                if (d < bestD) { bestD = d; z = cz; found = true; }
            }
            return found;
        }

        IEnumerator DropSeq(Carry c, bool ok, int side, float z, bool hover)
        {
            carry = null; settling = true;
            ring.gameObject.SetActive(false);
            var it = c.it; var t = it.mount;
            if (hover) yield return new WaitForSeconds(0.35f);   // 手跟丢：先悬停一下再飞回
            float yaw;
            if (ok)
            {
                // 只留绕竖轴的朝向（站得直）
                var fwd = Quaternion.Inverse(game.board.rotation) * (t.rotation * Vector3.forward);
                fwd.y = 0f;
                yaw = fwd.sqrMagnitude > 1e-6f ? Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg : it.yaw;
                it.side = side; it.z = z; it.yaw = yaw;
                foreach (var o in items) PieceStore.SetRim(o.id, o.side, o.z, o.yaw);   // 整条都存：没挪过的下次也站在原地，不会被重新自动排
                if (game.sound) game.sound.Cue("stamp");
            }
            else { it.side = c.fromSide; it.z = c.fromZ; it.yaw = c.fromYaw; yaw = it.yaw; }

            // 沿弧线落到位（放不下就飞回原处）
            var sh = Shelf(it.side);
            t.SetParent(sh, true);
            Vector3 p0 = t.localPosition; Quaternion r0 = t.localRotation;
            Vector3 p1 = new Vector3(ShelfX(it.side), ShelfTop, it.z); Quaternion r1 = Quaternion.Euler(0f, yaw, 0f);
            float dur = ok ? 0.28f : 0.5f, arc = ok ? 0.015f : Mathf.Clamp(Vector3.Distance(p0, p1) * 0.35f, 0.03f, 0.15f);
            for (float u = 0f; u < 1f && t; u += Time.deltaTime / dur)
            {
                float e = Smooth(u);
                t.localPosition = Vector3.Lerp(p0, p1, e) + Vector3.up * (arc * Mathf.Sin(e * Mathf.PI));
                t.localRotation = Quaternion.Slerp(r0, r1, e);
                yield return null;
            }
            if (t) Place(it);
            it.v.Hero(false);
            settling = false;
        }

        // ================================================================ 小工具

        static float Smooth(float u) { u = Mathf.Clamp01(u); return u * u * (3f - 2f * u); }
        static float BackOut(float u) { u = Mathf.Clamp01(u); float c1 = 1.70158f, c3 = c1 + 1f; return 1f + c3 * Mathf.Pow(u - 1f, 3f) + c1 * Mathf.Pow(u - 1f, 2f); }

        // ================================================================ 走查用

        public bool Settling => settling || carry != null;

        public string DebugState()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"搁板={shelfK:0.00} 个数={items.Count} 组={PieceStore.TrayGroup} |");
            foreach (var it in items) sb.Append($" {it.id}[{(it.side > 0 ? "左" : "右")} z={it.z:0.000} 朝向={it.yaw:0} {(it.v.Ready ? "" : "未到")}]");
            return sb.ToString();
        }

        /// <summary>同一条搁板上两两之间外接圆以外还剩多少空（米，最小的那对；负数 = 会碰到）。</summary>
        public float DebugMinGap()
        {
            float m = float.MaxValue;
            for (int i = 0; i < items.Count; i++)
                for (int j = i + 1; j < items.Count; j++)
                    if (items[i].side == items[j].side) m = Mathf.Min(m, Mathf.Abs(items[i].z - items[j].z) - items[i].R - items[j].R);
            return m == float.MaxValue ? -1f : m;
        }

        public Vector3 DebugWorld(string id)
        {
            foreach (var it in items) if (it.id == id) return it.v.holder.position;
            return Vector3.zero;
        }

        public bool DebugCarry(string id)
        {
            foreach (var it in items) if (it.id == id && it.v.Ready) { StartCarry(it, -2); return carry != null; }
            return false;
        }

        /// <summary>把手里的棋子挪到沙盘本地 p（底座中心）、朝向 yaw（度，沙盘本地）。</summary>
        public void DebugCarryTo(Vector3 boardLocal, float yaw) { debugTarget = boardLocal; debugYaw = yaw; }

        public void DebugRelease()
        {
            if (carry == null) return;
            var c = carry;
            bool ok = Query(c.it, game.board.InverseTransformPoint(c.it.mount.position), out int side, out float z);
            StartCoroutine(DropSeq(c, ok, side, z, hover: false));
        }

        /// <summary>走查用：托盘里的棋子改过了，马上收起、重新按存档摆（正常游戏里不会在沙盘上改托盘）。</summary>
        public void DebugReload() { debugForceShow = true; Unload(); shelfK = 0f; }

        public static float DebugShelfX(int side) => ShelfX(side);
        public static float DebugShelfTop => ShelfTop;
        public string DebugFirstId => items.Count > 0 ? items[0].id : null;
        public List<(string id, int side, float z, float yaw)> DebugItems() { var l = new List<(string, int, float, float)>(); foreach (var it in items) l.Add((it.id, it.side, it.z, it.yaw)); return l; }
    }
}
