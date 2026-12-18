using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using WarTable.Campaign;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 棋子库第 2 步（12-17 用户反馈 4.2 / 5.1）：自定义展示区 + 备战区。
    /// 一套“桌面陈列”：后面一块胡桃木绒面展示台（自由摆放：位置 + 朝向都存档），前面一只行军托盘（2 × 4 格，暂不接对战）。
    /// 用户定：展示区放在**真实房间的桌面**上 → 读 PICO 房间扫描（RoomDesk）里的桌子，挑一块在陈列架侧边、伸手够得着的地方；
    /// 没扫到桌子（或编辑器里）就在陈列架右前方放一张虚拟小边桌（桌面 + 牙板 + 四条车削腿，按真实结构做）。
    /// 本地坐标：y = 0 是桌面，-z 朝玩家。棋子在这里用自己的一层灯（DeskLayer），不和陈列架的灯串。
    /// </summary>
    public class PieceDesk : MonoBehaviour
    {
        public PieceLibrary lib;
        public Material walnut, iron;

        // ---------------------------------------------------------------- 尺寸（米）
        public const float BoardW = 0.42f, BoardD = 0.28f, BoardH = 0.042f, BoardZ = 0.08f;
        public const float TrayW = 0.42f, TrayD = 0.2f, TrayZ = -0.18f, TrayFloor = 0.011f;
        /// <summary>雕塑的正面朝自己的 +z（陈列架上就是这么摆的）→ 在展示区里“正对玩家”= 绕竖轴转 180°。</summary>
        public const float FaceYaw = 180f;
        static Quaternion Front => Quaternion.Euler(0f, FaceYaw, 0f);
        public const int TrayCols = 4, TrayRows = 2, TraySlots = TrayCols * TrayRows;
        const float TrayStepX = 0.095f, TrayStepZ = 0.088f;
        /// <summary>展示台 / 手里的棋子整尊高（和陈列架一样 12 cm）；托盘格子里缩一点、占地不超格。</summary>
        public const float PieceH = 0.12f, TrayPieceH = 0.105f, TrayFoot = 0.084f;
        const float PlinthTop = 0.007f;
        static float FeltTop => BoardH + 0.003f;

        public bool Shown { get; private set; }
        public bool Virtual { get; private set; }
        public Transform Root => root;
        /// <summary>出现 / 收起的进度（0 = 不在，1 = 完全出来）。</summary>
        public float ShowK { get; private set; }

        Transform root, table, set, board, tray, deskRoot, trayRoot, ring;
        MeshRenderer ringR;
        readonly List<PieceView> desk = new();
        readonly PieceView[] slots = new PieceView[TraySlots];
        readonly List<RoomDesk.Top> tops = new();
        Material felt;
        bool built;
        float tableDrop;
        Coroutine showCo;

        // ================================================================ 放在哪

        /// <summary>
        /// 找位置：真实桌面上、陈列架侧边（离陈列架方向 50°～110°，优先右边）、离头水平 0.4～0.85 m、比眼睛低 0.25～1.1 m、整套放得下的一点；
        /// 找不到就在右前方 58°、0.62 m 放虚拟边桌。fwd = 从头指向陈列架的水平方向；floorY = 地板高（不知道就 null）。
        /// </summary>
        public void Place(Vector3 head, Vector3 fwd, Transform xrOrigin, float? floorY)
        {
            fwd.y = 0f; fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
            if (RoomDesk.I) RoomDesk.I.Tops(xrOrigin, tops); else tops.Clear();
            const float FootR = 0.27f;   // 整套（展示台 + 托盘）外接圆半径
            float best = float.MaxValue; Vector3 bestP = default;
            foreach (var t in tops)
            {
                float eyeDrop = head.y - t.center.y;
                if (eyeDrop < 0.25f || eyeDrop > 1.1f) continue;
                float ia = t.halfA - FootR, ib = t.halfB - FootR;
                if (ia < -0.02f || ib < -0.02f) continue;   // 桌子太小，放不下整套
                ia = Mathf.Max(0f, ia); ib = Mathf.Max(0f, ib);
                for (float a = -ia; a <= ia + 1e-4f; a += Mathf.Max(0.05f, ia / 6f))
                    for (float b = -ib; b <= ib + 1e-4f; b += Mathf.Max(0.05f, ib / 6f))
                    {
                        var p = t.center + t.axisA * a + t.axisB * b;
                        var d = p - head; d.y = 0f;
                        float dist = d.magnitude, ang = Vector3.SignedAngle(fwd, d, Vector3.up);
                        if (dist < 0.4f || dist > 0.85f || Mathf.Abs(ang) < 50f || Mathf.Abs(ang) > 110f) continue;
                        float score = Mathf.Abs(Mathf.Abs(ang) - 62f) * 0.02f + Mathf.Abs(dist - 0.6f) + (ang < 0f ? 0.15f : 0f);
                        if (score < best) { best = score; bestP = p; }
                    }
            }
            Virtual = best == float.MaxValue;
            Vector3 pos;
            if (!Virtual) pos = bestP;
            else
            {
                // 虚拟边桌放在右偏 60°、距 0.68 m、高 head.y-0.46 m：正视主展柜时画面纯净不压角，向右略转头即可完整操作展示台与备战托盘
                pos = head + Quaternion.Euler(0f, 60f, 0f) * fwd * 0.68f;
                float top = floorY.HasValue ? Mathf.Clamp(floorY.Value + 0.72f, head.y - 0.80f, head.y - 0.40f) : head.y - 0.46f;
                pos.y = top;
                tableDrop = floorY.HasValue ? Mathf.Max(0.3f, top - floorY.Value) : 0.72f;
            }
            var away = pos - head; away.y = 0f;
            if (!built) Build();
            root.SetPositionAndRotation(pos, Quaternion.LookRotation(away.sqrMagnitude > 1e-6f ? away.normalized : fwd, Vector3.up));
            table.gameObject.SetActive(Virtual);
            if (Virtual) BuildLegs(tableDrop);
        }

        // ================================================================ 出现 / 收起（有过程：桌子长出来 → 展示台、托盘落下 → 棋子一个个冒出来）

        public void Show()
        {
            if (Shown) return;
            Shown = true;
            if (showCo != null) StopCoroutine(showCo);
            gameObject.SetActive(true);
            showCo = StartCoroutine(ShowSeq());
        }

        public void Hide(bool instant = false)
        {
            if (!Shown && ShowK <= 0f) return;
            Shown = false;
            if (showCo != null) StopCoroutine(showCo);
            if (instant || !isActiveAndEnabled) { ShowK = 0f; Apply(0f); ClearAll(); gameObject.SetActive(false); return; }
            showCo = StartCoroutine(HideSeq());
        }

        IEnumerator ShowSeq()
        {
            LoadLayout();
            float t0 = Time.time;
            while (ShowK < 1f)
            {
                ShowK = Mathf.Clamp01((Time.time - t0) / 0.7f);
                Apply(ShowK);
                yield return null;
            }
            showCo = null;
        }

        IEnumerator HideSeq()
        {
            float t0 = Time.time, k0 = ShowK;
            while (ShowK > 0f)
            {
                ShowK = Mathf.Clamp01(k0 - (Time.time - t0) / 0.45f);
                Apply(ShowK);
                yield return null;
            }
            ClearAll();
            gameObject.SetActive(false);
            showCo = null;
        }

        /// <summary>k：0 → 0.45 桌子（虚拟桌）从桌面高度往上长出来；0.3 → 0.7 展示台、托盘从上方 4 cm 落下；0.55 以后棋子依次冒。</summary>
        void Apply(float k)
        {
            if (!built) return;
            float tk = Smooth(k / 0.45f);
            table.localScale = new Vector3(1f, Mathf.Max(0.001f, tk), 1f);
            float sk = Smooth((k - 0.3f) / 0.4f);
            set.localPosition = new Vector3(0f, 0.04f * (1f - sk), 0f);
            set.localScale = Vector3.one * Mathf.Max(0.001f, sk);
            int i = 0;
            foreach (var v in AllViews())
            {
                float pk = (k - 0.55f - i * 0.03f) / 0.25f;
                v.holder.gameObject.SetActive(pk > 0f);
                if (!popping.Contains(v)) v.holder.localScale = Vector3.one * BaseScale(v) * Back(pk);
                i++;
            }
        }

        readonly HashSet<PieceView> popping = new();

        IEnumerable<PieceView> AllViews()
        {
            foreach (var v in desk) yield return v;
            foreach (var v in slots) if (v != null) yield return v;
        }

        /// <summary>托盘里的棋子缩一点（占地不超格）；展示台上 1 倍。</summary>
        float BaseScale(PieceView v)
        {
            if (System.Array.IndexOf(slots, v) < 0) return 1f;
            return TrayScale(v);
        }

        public static float TrayScale(PieceView v) => v == null || v.height <= 0f ? TrayPieceH / PieceH : Mathf.Min(TrayPieceH / v.height, v.foot > 0f ? TrayFoot / v.foot : 1f);

        // ================================================================ 布局存档 → 实物

        void LoadLayout()
        {
            ClearAll();
            var used = new bool[TraySlots];
            foreach (var rec in PieceStore.OwnedList)
            {
                if (rec.zone == PieceStore.Zone.Desk && rec.pose != null && rec.pose.Length >= 3)
                {
                    var v = NewView(deskRoot, rec.id);
                    var lp = ClampToBoard(new Vector2(rec.pose[0], rec.pose[1]), 0.03f);
                    v.holder.localPosition = new Vector3(lp.x, FeltTop, lp.y);
                    v.holder.localRotation = Quaternion.Euler(0f, rec.pose[2], 0f);
                    desk.Add(v);
                }
                else if (rec.zone == PieceStore.Zone.Tray)
                {
                    if (PieceStore.GroupOf(rec) != PieceStore.TrayGroup.ToString()) continue;   // 别的编组：收在托盘里，不摆出来
                    int s = rec.pose != null && rec.pose.Length >= 1 ? Mathf.RoundToInt(rec.pose[0]) : -1;
                    if (s < 0 || s >= TraySlots || used[s]) s = System.Array.IndexOf(used, false);
                    if (s < 0) { PieceStore.Move(rec.id, PieceStore.Zone.Vault, null); continue; }   // 托盘满了：多出来的回仓库
                    used[s] = true;
                    var v = NewView(trayRoot, rec.id);
                    v.holder.localPosition = SlotLocal(s); v.holder.localRotation = Front;
                    slots[s] = v;
                }
            }
        }

        PieceView NewView(Transform parent, string id)
        {
            var v = new PieceView(parent, "P_" + id);
            v.SetLayer(PieceView.DeskLayer);
            v.holder.localScale = Vector3.zero;
            v.holder.gameObject.SetActive(false);
            v.onReady = OnViewReady;
            v.Bind(id, PieceH);
            return v;
        }

        /// <summary>模型比出场动画晚到（第一次打开、资源还没进缓存）：到了直接按该有的大小冒出来。</summary>
        void OnViewReady(PieceView v)
        {
            if (ShowK < 1f || !v.holder || holdPop) return;
            v.holder.gameObject.SetActive(true);
            if (!popping.Contains(v)) StartCoroutine(PopIn(v, popDelay.TryGetValue(v, out float dl) ? dl : 0f));
            popDelay.Remove(v);
        }

        IEnumerator PopIn(PieceView v, float delay = 0f)
        {
            popping.Add(v);
            if (delay > 0f) { if (v.holder) v.holder.localScale = Vector3.zero; yield return new WaitForSeconds(delay); }
            float s = BaseScale(v);
            for (float u = 0f; u < 0.3f && v.holder; u += Time.deltaTime) { v.holder.localScale = Vector3.one * s * Back(u / 0.3f); yield return null; }
            if (v.holder) v.holder.localScale = Vector3.one * s;
            popping.Remove(v);
        }

        /// <summary>走查用：展示台上两两之间的净空（底座中心距离 − 两个外接圆半径之和，毫米）；负数 = 会穿模。</summary>
        public string DebugGaps()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < desk.Count; i++)
                for (int j = i + 1; j < desk.Count; j++)
                {
                    var a = desk[i]; var b = desk[j];
                    float d = Vector2.Distance(new Vector2(a.holder.localPosition.x, a.holder.localPosition.z), new Vector2(b.holder.localPosition.x, b.holder.localPosition.z));
                    sb.Append($"{a.id}↔{b.id} {(d - a.radius - b.radius) * 1000f:0}mm  ");
                }
            foreach (var v in desk) sb.Append($"| {v.id} r={v.radius * 1000f:0}mm ");
            return sb.ToString();
        }

        // ================================================================ 编组（12-17 第 3 步）：托盘前沿三张小签，捏哪张换哪组

        public Transform TrayT => tray;
        public bool Switching { get; private set; }

        /// <summary>换编组：这一组的棋子一个接一个沉进托盘 → 换成 g 组 → 一个接一个升起来（模型到了才升）。</summary>
        public IEnumerator SwitchGroup(int g)
        {
            if (Switching || g == PieceStore.TrayGroup || !built) yield break;
            Switching = true;
            var old = new List<PieceView>();
            foreach (var v in slots) if (v != null) old.Add(v);
            float t0 = Time.time;
            for (bool any = old.Count > 0; any;)
            {
                any = false;
                for (int i = 0; i < old.Count; i++)
                {
                    var v = old[i]; if (!v.holder) continue;
                    float u = Smooth((Time.time - t0 - i * 0.04f) / 0.22f);
                    if (u < 1f) any = true;
                    int s = System.Array.IndexOf(slots, v);
                    v.holder.localScale = Vector3.one * TrayScale(v) * (1f - u);
                    if (s >= 0) v.holder.localPosition = SlotLocal(s) - Vector3.up * (0.02f * u);
                }
                yield return null;
            }
            foreach (var v in old) { v.Clear(); if (v.holder) Destroy(v.holder.gameObject); }
            for (int i = 0; i < TraySlots; i++) slots[i] = null;
            PieceStore.TrayGroup = g;
            int n = 0;
            holdPop = true;   // 缓存里的模型会在 Bind 里当场到货：先别冒，等整组排好再按顺序冒
            var fresh = new List<PieceView>();
            foreach (var rec in PieceStore.OwnedList)
            {
                if (rec.zone != PieceStore.Zone.Tray || PieceStore.GroupOf(rec) != g.ToString()) continue;
                int s = rec.pose != null && rec.pose.Length >= 1 ? Mathf.RoundToInt(rec.pose[0]) : -1;
                if (s < 0 || s >= TraySlots || slots[s] != null) s = System.Array.IndexOf(slots, null);
                if (s < 0) break;
                var v = NewView(trayRoot, rec.id);
                v.holder.localPosition = SlotLocal(s); v.holder.localRotation = Front;
                slots[s] = v;
                popDelay[v] = 0.05f + n++ * 0.05f;
                fresh.Add(v);
            }
            holdPop = false;
            foreach (var v in fresh) if (v.Ready) OnViewReady(v);   // 还没到的，到了自己冒（OnViewReady）
            yield return new WaitForSeconds(0.35f);
            Switching = false;
        }

        readonly Dictionary<PieceView, float> popDelay = new();
        bool holdPop;

        public PieceView Find(string id)
        {
            foreach (var v in AllViews()) if (v.id == id) return v;
            return null;
        }

        void ClearAll()
        {
            foreach (var v in AllViews()) { v.Clear(); if (v.holder) Destroy(v.holder.gameObject); }
            desk.Clear();
            for (int i = 0; i < TraySlots; i++) slots[i] = null;
            popping.Clear();
            HideRing();
        }

        /// <summary>现在在展示台 / 托盘上的棋子 id（压测、走查用）。</summary>
        public int DeskCount => desk.Count;
        public int TrayCount { get { int n = 0; foreach (var v in slots) if (v != null) n++; return n; } }
        public string TrayId(int i) => i >= 0 && i < TraySlots ? slots[i]?.id : null;

        // ================================================================ 拿 / 放

        public enum Kind { None, Desk, Tray, Vault }

        public struct Drop
        {
            public Kind kind;
            /// <summary>落点（世界）和落下后的朝向（世界，只有绕竖轴）。</summary>
            public Vector3 pos; public Quaternion rot;
            public Vector2 local; public float yaw; public int slot;
            /// <summary>落下后的整体缩放（托盘里缩一点）。</summary>
            public float scale;
        }

        /// <summary>射线（视线 / 手指）碰到展示台或托盘上的哪个棋子。</summary>
        public PieceView Hit(Ray ray, out float dist)
        {
            dist = float.MaxValue; PieceView hit = null;
            if (!Shown || ShowK < 0.95f) return null;
            foreach (var v in AllViews())
            {
                if (!v.Ready) continue;
                float s = v.holder.lossyScale.x;
                var c = v.holder.position + root.up * (v.height * s * 0.5f);
                var size = new Vector3(Mathf.Max(0.05f, v.foot * s * 0.8f), v.height * s, Mathf.Max(0.05f, v.foot * s * 0.8f));
                if (RayBox(root, c, size, ray, out float d) && d < dist) { dist = d; hit = v; }
            }
            return hit;
        }

        /// <summary>把展示台 / 托盘上的这个棋子拿走（交给手里）：从列表摘掉、挂到 carryParent 下（世界位姿不变）。存档等放下时再改。</summary>
        public PieceView Take(PieceView v, Transform carryParent, out Kind from, out Vector3 pos, out Quaternion rot, out float scale)
        {
            from = Kind.None; pos = v.holder.position; rot = v.holder.rotation; scale = v.holder.lossyScale.x;
            if (desk.Remove(v)) from = Kind.Desk;
            else { int i = System.Array.IndexOf(slots, v); if (i >= 0) { slots[i] = null; from = Kind.Tray; } }
            popping.Remove(v);
            v.holder.SetParent(carryParent, true);
            return v;
        }

        /// <summary>
        /// 手里的棋子（底座中心在 basePos，世界）松手的话会落到哪：托盘空格（离格子中心 7 cm 内、高 20 cm 内）优先，
        /// 其次展示台（投影在绒面里、高 25 cm 内；和已有的棋子挤了就往外推开，推不开算放不下）。
        /// </summary>
        public Drop Query(Vector3 basePos, Quaternion rot, PieceView carried)
        {
            var d = new Drop { kind = Kind.None, scale = 1f };
            if (!Shown || ShowK < 0.95f) return d;
            var lp = trayRoot.InverseTransformPoint(basePos);   // 托盘自己的坐标（格位 SlotLocal 就是在这里量的）
            // 托盘
            int bestS = -1; float bestD = 0.07f;
            for (int i = 0; i < TraySlots; i++)
            {
                if (slots[i] != null) continue;
                var sp = SlotLocal(i);
                float h = lp.y - sp.y, dd = new Vector2(lp.x - sp.x, lp.z - sp.z).magnitude;
                if (h < -0.03f || h > 0.2f || dd > bestD) continue;
                bestD = dd; bestS = i;
            }
            if (bestS >= 0)
            {
                d.kind = Kind.Tray; d.slot = bestS;
                d.pos = trayRoot.TransformPoint(SlotLocal(bestS));
                d.rot = trayRoot.rotation * Front;   // 托盘里一律正对玩家
                d.scale = TrayScale(carried);
                return d;
            }
            // 展示台
            var bl = deskRoot.InverseTransformPoint(basePos);
            float r = Radius(carried);
            if (bl.y < FeltTop - 0.03f || bl.y > FeltTop + 0.25f) return d;
            if (Mathf.Abs(bl.x) > BoardW * 0.5f + 0.02f || Mathf.Abs(bl.z) > BoardD * 0.5f + 0.02f) return d;
            var p = ClampToBoard(new Vector2(bl.x, bl.z), r);
            for (int it = 0; it < 8; it++)
            {
                bool moved = false;
                foreach (var o in desk)
                {
                    var op = new Vector2(o.holder.localPosition.x, o.holder.localPosition.z);
                    float need = r + Radius(o), dist = Vector2.Distance(p, op);
                    if (dist >= need - 1e-4f) continue;
                    var dir = dist > 1e-4f ? (p - op) / dist : Vector2.right;
                    p = ClampToBoard(op + dir * need, r); moved = true;
                }
                if (!moved) break;
            }
            foreach (var o in desk)
                if (Vector2.Distance(p, new Vector2(o.holder.localPosition.x, o.holder.localPosition.z)) < r + Radius(o) - 0.004f) return d;   // 挤满了
            float yaw = Mathf.DeltaAngle(0f, (Quaternion.Inverse(deskRoot.rotation) * rot).eulerAngles.y);
            d.kind = Kind.Desk; d.local = p; d.yaw = yaw;
            d.pos = deskRoot.TransformPoint(new Vector3(p.x, FeltTop, p.y));
            d.rot = deskRoot.rotation * Quaternion.Euler(0f, yaw, 0f);
            return d;
        }

        /// <summary>防穿模用的外接圆半径（PieceView.radius：按每块网格的包围盒角点量，手臂 / 盾 / 旗都算进去）+ 3 mm 余量。</summary>
        static float Radius(PieceView v) => v == null || v.radius <= 0f ? 0.05f : v.radius + 0.003f;

        static Vector2 ClampToBoard(Vector2 p, float r)
        {
            float hx = BoardW * 0.5f - 0.012f - r, hz = BoardD * 0.5f - 0.012f - r;
            return new Vector2(Mathf.Clamp(p.x, -Mathf.Max(0f, hx), Mathf.Max(0f, hx)), Mathf.Clamp(p.y, -Mathf.Max(0f, hz), Mathf.Max(0f, hz)));
        }

        /// <summary>落定：挂到展示台 / 托盘上，记存档。调用前手里的动画已经把它移到 d.pos。</summary>
        public void Accept(PieceView v, Drop d)
        {
            v.SetLayer(PieceView.DeskLayer);
            if (d.kind == Kind.Tray)
            {
                v.holder.SetParent(trayRoot, false);
                v.holder.localPosition = SlotLocal(d.slot); v.holder.localRotation = Front;
                v.holder.localScale = Vector3.one * TrayScale(v);
                slots[d.slot] = v;
                PieceStore.Move(v.id, PieceStore.Zone.Tray, new float[] { d.slot }, PieceStore.TrayGroup.ToString());
            }
            else
            {
                v.holder.SetParent(deskRoot, false);
                v.holder.localPosition = new Vector3(d.local.x, FeltTop, d.local.y);
                v.holder.localRotation = Quaternion.Euler(0f, d.yaw, 0f);
                v.holder.localScale = Vector3.one;
                desk.Add(v);
                PieceStore.Move(v.id, PieceStore.Zone.Desk, new[] { d.local.x, d.local.y, d.yaw });
            }
        }

        /// <summary>放不下、飞回来的：原样挂回去（存档没改过）。</summary>
        public void Restore(PieceView v, Kind from)
        {
            v.SetLayer(PieceView.DeskLayer);   // 拿着时靠近陈列架会换成架子的灯光层，回来必须换回（不然哪盏灯都照不到，整尊发黑）
            if (from == Kind.Tray)
            {
                var rec = PieceStore.Record(v.id);
                int s = rec?.pose != null && rec.pose.Length >= 1 ? Mathf.RoundToInt(rec.pose[0]) : -1;
                if (s < 0 || s >= TraySlots || slots[s] != null) s = System.Array.IndexOf(slots, null);
                if (s >= 0)
                {
                    v.holder.SetParent(trayRoot, false);
                    v.holder.localPosition = SlotLocal(s); v.holder.localRotation = Front;
                    v.holder.localScale = Vector3.one * TrayScale(v);
                    slots[s] = v;
                    return;
                }
            }
            v.holder.SetParent(deskRoot, true);
            v.holder.localScale = Vector3.one;
            desk.Add(v);
        }

        // ================================================================ 落点圈（拿着的时候，能放的地方亮一圈淡金）

        public void ShowRing(Vector3 pos, Quaternion rot, float radius, float alpha = 0.85f)
        {
            if (!ring) return;
            ring.gameObject.SetActive(true);
            ring.SetPositionAndRotation(pos + rot * Vector3.up * 0.0015f, rot * Quaternion.Euler(90f, 0f, 0f));
            float pulse = 1f + 0.06f * Mathf.Sin(Time.time * 6f);
            ring.localScale = Vector3.one * radius * 2.3f * pulse;
            CampaignArt.Tint(ringR, new Color(0.95f, 0.78f, 0.42f, alpha));
        }

        public void HideRing() { if (ring) ring.gameObject.SetActive(false); }

        // ================================================================ 搭

        void Build()
        {
            built = true;
            if (!walnut) walnut = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            if (!iron) iron = walnut;
            root = new GameObject("DeskSet").transform; root.SetParent(transform, false);
            table = new GameObject("SideTable").transform; table.SetParent(root, false);
            set = new GameObject("Set").transform; set.SetParent(root, false);
            felt = new Material(walnut) { name = "M_PieceFelt" };
            felt.SetTexture("_BaseMap", FeltTexture());
            felt.SetTextureScale("_BaseMap", new Vector2(12f, 12f));   // 细密皇家深靛蓝天鹅绒，与主展柜同宗同源
            felt.SetColor("_BaseColor", new Color(0.085f, 0.135f, 0.255f, 1f));
            if (felt.HasProperty("_Gloss")) felt.SetFloat("_Gloss", 0.06f);
            if (felt.HasProperty("_Sheen")) felt.SetFloat("_Sheen", 0.42f);
            if (felt.HasProperty("_SheenColor")) felt.SetColor("_SheenColor", new Color(0.42f, 0.60f, 0.94f, 1f));
            if (felt.HasProperty("_Smoothness")) felt.SetFloat("_Smoothness", 0.05f);
            if (felt.HasProperty("_Metallic")) felt.SetFloat("_Metallic", 0f);

            // —— 虚拟小边桌（只在没扫到真桌子时出现）：桌面 + 四块牙板，腿按桌面到地板的高度现做（BuildLegs）
            const float TW = 0.54f, TD = 0.58f, TZ = -0.03f;
            Box(table, walnut, new Vector3(0f, -0.014f, TZ), new Vector3(TW, 0.028f, TD), 0.005f, "Top");
            Box(table, walnut, new Vector3(0f, -0.028f - 0.035f, TZ - TD * 0.5f + 0.045f), new Vector3(TW - 0.07f, 0.07f, 0.018f), 0.003f, "ApronF");
            Box(table, walnut, new Vector3(0f, -0.028f - 0.035f, TZ + TD * 0.5f - 0.045f), new Vector3(TW - 0.07f, 0.07f, 0.018f), 0.003f, "ApronB");
            for (int s = -1; s <= 1; s += 2)
                Box(table, walnut, new Vector3(s * (TW * 0.5f - 0.045f), -0.028f - 0.035f, TZ), new Vector3(0.018f, 0.07f, TD - 0.07f), 0.003f, "ApronS");
            Box(table, iron, new Vector3(0f, -0.0275f, TZ - TD * 0.5f + 0.0005f), new Vector3(TW + 0.002f, 0.004f, 0.004f), 0.001f, "EdgeIron");

            // —— 展示台：胡桃木底座 + 嵌进去的绒面 + 四个铁包角，正面贴一张纸签
            board = new GameObject("Board").transform; board.SetParent(set, false);
            board.localPosition = new Vector3(0f, 0f, BoardZ);
            Box(board, walnut, new Vector3(0f, BoardH * 0.5f, 0f), new Vector3(BoardW, BoardH, BoardD), 0.004f, "Base");
            Box(board, felt, new Vector3(0f, BoardH + 0.0005f, 0f), new Vector3(BoardW - 0.024f, 0.006f, BoardD - 0.024f), 0.0015f, "Felt");
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box(board, iron, new Vector3(sx * (BoardW * 0.5f - 0.012f), BoardH * 0.5f + 0.001f, sz * (BoardD * 0.5f - 0.012f)), new Vector3(0.028f, BoardH + 0.004f, 0.028f), 0.002f, "Corner");
            deskRoot = new GameObject("DeskPieces").transform; deskRoot.SetParent(board, false);
            if (lib) lib.DeskChip(board, "desk_hdr", 0.02f, new Vector3(0f, BoardH * 0.5f, -BoardD * 0.5f - 0.0012f), 1f);

            // —— 行军托盘：底板 + 深蓝天鹅绒底衬 + 四边围栏 + 8 个车削小座 + 两头古铜提手，正面围栏贴纸签
            tray = new GameObject("Tray").transform; tray.SetParent(set, false);
            tray.localPosition = new Vector3(0f, 0f, TrayZ);
            Box(tray, walnut, new Vector3(0f, TrayFloor * 0.5f, 0f), new Vector3(TrayW, TrayFloor, TrayD), 0.003f, "Floor");
            const float RimH = 0.024f, RimT = 0.012f;
            Box(tray, felt, new Vector3(0f, TrayFloor + 0.0005f, 0f), new Vector3(TrayW - 2f * RimT, 0.002f, TrayD - 2f * RimT), 0.0006f, "TrayFelt");
            for (int sz = -1; sz <= 1; sz += 2)
                Box(tray, walnut, new Vector3(0f, RimH * 0.5f, sz * (TrayD * 0.5f - RimT * 0.5f)), new Vector3(TrayW, RimH, RimT), 0.0025f, "RimFB");
            for (int sx = -1; sx <= 1; sx += 2)
            {
                Box(tray, walnut, new Vector3(sx * (TrayW * 0.5f - RimT * 0.5f), RimH * 0.5f, 0f), new Vector3(RimT, RimH, TrayD - 2f * RimT), 0.0025f, "RimS");
                // 提手：两根立柱 + 一根横杆
                for (int sz = -1; sz <= 1; sz += 2)
                    Box(tray, iron, new Vector3(sx * (TrayW * 0.5f + 0.012f), RimH * 0.75f, sz * 0.04f), new Vector3(0.024f, 0.006f, 0.006f), 0.0015f, "HandleArm");
                Box(tray, iron, new Vector3(sx * (TrayW * 0.5f + 0.022f), RimH * 0.75f, 0f), new Vector3(0.007f, 0.007f, 0.086f), 0.002f, "HandleBar");
            }
            var plinth = PieceLibrary.Lathe(new[] { new Vector2(0f, 0f), new Vector2(0.034f, 0f), new Vector2(0.035f, 0.0015f), new Vector2(0.0335f, 0.0045f), new Vector2(0.032f, PlinthTop), new Vector2(0f, PlinthTop) }, 32);
            var plinthRim = PieceLibrary.Lathe(new[] { new Vector2(0.0348f, 0.0008f), new Vector2(0.0358f, 0.0015f), new Vector2(0.0358f, 0.0026f), new Vector2(0.0348f, 0.0033f) }, 32);
            var seatFelt = PieceLibrary.Lathe(new[] { new Vector2(0f, PlinthTop - 0.0002f), new Vector2(0.0305f, PlinthTop - 0.0002f), new Vector2(0.030f, PlinthTop + 0.0006f), new Vector2(0f, PlinthTop + 0.0006f) }, 32);
            trayRoot = new GameObject("TrayPieces").transform; trayRoot.SetParent(tray, false);
            for (int i = 0; i < TraySlots; i++)
            {
                var at = SlotLocal(i) - Vector3.up * PlinthTop;
                MeshObj(tray, plinth, walnut, "Seat").localPosition = at;
                MeshObj(tray, plinthRim, iron, "SeatRim").localPosition = at;
                MeshObj(tray, seatFelt, felt, "SeatFelt").localPosition = at;
            }
            if (lib) lib.DeskChip(tray, "tray_hdr", 0.02f, new Vector3(0f, RimH * 0.5f, -TrayD * 0.5f - 0.0012f), -1f);

            // —— 灯：照封面主角那套（暖主光左前上方 + 冷轮廓光右后方），只照展示台这一层
            Light("DeskKey", new Vector3(-0.28f, 0.42f, -0.42f), new Color(1f, 0.88f, 0.7f), 1.3f, 80f);   // 比陈列架主光略弱：展示台上的雕塑离灯近一点，1.45 时甲片边缘的点状高光偏多
            Light("DeskRim", new Vector3(0.42f, 0.36f, 0.36f), new Color(0.55f, 0.82f, 1f), 1.0f, 90f);

            // —— 落点圈
            ring = new GameObject("DropRing").transform; ring.SetParent(transform, false);
            ring.gameObject.AddComponent<MeshFilter>().sharedMesh = Quad();
            ringR = ring.gameObject.AddComponent<MeshRenderer>();
            ringR.sharedMaterial = CampaignArt.Mat(RingTexture(), CampaignArt.QTop);
            ringR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ring.gameObject.SetActive(false);
            Apply(0f);
        }

        Vector3 SlotLocal(int i)
        {
            int c = i % TrayCols, r = i / TrayCols;
            return new Vector3((c - (TrayCols - 1) * 0.5f) * TrayStepX, TrayFloor + PlinthTop, (0.5f - r) * TrayStepZ);
        }

        /// <summary>世界坐标：托盘第 i 格的落点 / 展示台绒面上的一点（走查用）。</summary>
        public Vector3 SlotWorld(int i) => built ? trayRoot.TransformPoint(SlotLocal(i)) : Vector3.zero;
        public Vector3 BoardWorld(float x, float z) => built ? deskRoot.TransformPoint(new Vector3(x, FeltTop, z)) : Vector3.zero;

        GameObject legs;
        void BuildLegs(float drop)
        {
            if (legs) Destroy(legs);
            legs = new GameObject("Legs"); legs.transform.SetParent(table, false);
            float len = Mathf.Max(0.2f, drop - 0.028f);
            // 车削腿：上段方料（和牙板榫接处）用一节粗圆柱代替，往下收细，脚上一道铁箍
            var prof = new[]
            {
                new Vector2(0f, -len), new Vector2(0.012f, -len), new Vector2(0.0135f, -len + 0.012f), new Vector2(0.011f, -len + 0.02f),
                new Vector2(0.013f, -len * 0.55f), new Vector2(0.016f, -0.16f), new Vector2(0.019f, -0.13f), new Vector2(0.019f, -0.11f), new Vector2(0.0175f, -0.105f),
                new Vector2(0.0175f, 0f), new Vector2(0f, 0f),
            };
            var mesh = PieceLibrary.Lathe(prof, 20);
            var cap = PieceLibrary.Lathe(new[] { new Vector2(0.0128f, -len + 0.004f), new Vector2(0.0142f, -len + 0.006f), new Vector2(0.0142f, -len + 0.011f), new Vector2(0.0128f, -len + 0.013f) }, 20);
            const float TW = 0.54f, TD = 0.58f, TZ = -0.03f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    var at = new Vector3(sx * (TW * 0.5f - 0.045f), -0.028f, TZ + sz * (TD * 0.5f - 0.045f));
                    MeshObj(legs.transform, mesh, walnut, "Leg").localPosition = at;
                    MeshObj(legs.transform, cap, iron, "LegCap").localPosition = at;
                }
        }

        void Light(string n, Vector3 at, Color c, float intensity, float angle)
        {
            var l = new GameObject(n).AddComponent<Light>();
            l.transform.SetParent(root, false);
            l.transform.localPosition = at;
            l.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, 0.05f, -0.03f) - at);
            l.type = LightType.Spot; l.color = c; l.intensity = intensity; l.range = 1.6f;
            l.spotAngle = angle; l.innerSpotAngle = angle * 0.45f; l.shadows = LightShadows.None;
            l.renderingLayerMask = (int)PieceView.DeskLayer;
            UnityEngine.Rendering.Universal.LightExtensions.GetUniversalAdditionalLightData(l).renderingLayers = PieceView.DeskLayer;
        }

        // ================================================================ 小工具

        static Transform MeshObj(Transform parent, Mesh mesh, Material mat, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.renderingLayerMask |= PieceView.DeskLayer;
            return go.transform;
        }

        static void Box(Transform parent, Material mat, Vector3 center, Vector3 size, float chamfer, string name)
            => MeshObj(parent, PieceLibrary.ChamferBox(size, chamfer), mat, name).localPosition = center;

        static Mesh quad;
        static Mesh Quad()
        {
            if (quad) return quad;
            quad = new Mesh { name = "pd_quad" };
            quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            quad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            quad.RecalculateNormals(); quad.RecalculateBounds();
            return quad;
        }

        /// <summary>绒面：细密的纤维噪点（128²，运行时生成很快）。</summary>
        static Texture2D FeltTexture()
        {
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = "pd_felt", anisoLevel = 2 };
            var px = new Color32[N * N]; var rng = new System.Random(1217);
            for (int i = 0; i < px.Length; i++)
            {
                int x = i % N, y = i / N;
                float n = 0.86f + 0.1f * (float)rng.NextDouble() + 0.04f * Mathf.Sin(x * 0.9f + y * 0.35f) * Mathf.Sin(y * 0.7f);
                byte b = (byte)Mathf.Clamp(n * 255f, 0f, 255f);
                px[i] = new Color32(b, b, b, 255);
            }
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }

        /// <summary>落点圈：细金环 + 里圈很淡的晕（128²）。</summary>
        static Texture2D RingTexture()
        {
            const int N = 128;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "pd_ring" };
            var px = new Color32[N * N];
            for (int i = 0; i < px.Length; i++)
            {
                float x = (i % N + 0.5f) / N * 2f - 1f, y = (i / N + 0.5f) / N * 2f - 1f, r = Mathf.Sqrt(x * x + y * y);
                float ringA = Mathf.Clamp01(1f - Mathf.Abs(r - 0.86f) / 0.06f), glow = Mathf.Clamp01(1f - r / 0.86f) * 0.16f;
                float a = r > 1f ? 0f : Mathf.Max(ringA, glow);
                px[i] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }

        static bool RayBox(Transform space, Vector3 worldCenter, Vector3 size, Ray r, out float d)
        {
            d = 0f;
            Vector3 o = space.InverseTransformPoint(r.origin) - space.InverseTransformPoint(worldCenter), v = space.InverseTransformVector(r.direction);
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
            d = Vector3.Distance(r.origin, space.TransformPoint(space.InverseTransformPoint(worldCenter) + o + v * tmin));
            return true;
        }

        static float Smooth(float u) { u = Mathf.Clamp01(u); return u * u * (3f - 2f * u); }
        static float Back(float u)
        {
            u = Mathf.Clamp01(u);
            const float c1 = 1.70158f, c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(u - 1f, 3f) + c1 * Mathf.Pow(u - 1f, 2f);
        }
    }
}
