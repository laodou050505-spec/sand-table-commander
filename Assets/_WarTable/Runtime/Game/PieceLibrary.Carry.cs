using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 棋子库第 2 步（12-17 用户反馈 5.1）：拿起 / 放下 + 三区（收藏仓库 = 陈列架、自定义展示台、备战托盘）。
    /// 照 PICO 系统眼手范式：看着 + 捏一下松开 = 点（陈列架上 → 上转台细看；展示台上 → 原地转一圈给你看）；
    /// 看着 + 捏住不放（0.3 秒 / 或捏着挪开 2.5 cm）= 拿起来：棋子飞到指尖、换细看档，跟着手走、跟着手腕转（凑近就能细看）；
    /// 松手按落点：托盘空格 &gt; 展示台绒面 &gt; 陈列架（收回仓库）&gt; 别处（沿弧线飞回原处）。拿着时能放的地方亮一圈淡金。
    /// 手跟丢 0.5 秒：棋子先悬停，再飞回原处（不会掉到地上找不到）。编辑器里用鼠标：左键按住拖、滚轮转。
    /// </summary>
    public partial class PieceLibrary
    {
        PieceDesk desk;
        Transform carryRoot;
        int deskVersion = -1;

        /// <summary>拿在手里的棋子。side：0 / 1 = 左 / 右手，-1 = 鼠标，-2 = 走查脚本。</summary>
        sealed class Carry
        {
            public PieceView v; public Piece slot; public PieceDesk.Kind from;
            public Vector3 fromPos; public Quaternion fromRot; public float fromScale;
            public int side; public float t0, lost, released, grabDist, yaw;
            public Quaternion hand0, rot0; public bool shown;
        }
        Carry carry;
        bool settling;

        // 按下了、还没决定是“点”还是“拿”
        int pendShelf = -1, pendSide; PieceView pendDesk; float pendT; Vector3 pendHand; Vector2 pendMouse;
        PieceView deskHover;
        Vector3? debugTarget; float debugYaw;

        public PieceDesk Desk => desk;

        void EnsureDesk()
        {
            if (desk) return;
            desk = new GameObject("PieceDesk").AddComponent<PieceDesk>();
            desk.lib = this;
            desk.walnut = cabinetWalnut ? cabinetWalnut : walnut;
            desk.iron = cabinetBrass ? cabinetBrass : iron;
            desk.gameObject.SetActive(false);
            carryRoot = new GameObject("PieceCarry").transform;
        }

        void OnDestroy()
        {
            if (desk) Destroy(desk.gameObject);
            if (carryRoot) Destroy(carryRoot.gameObject);
        }

        /// <summary>按现在的头、陈列架方向和房间扫描摆展示区（打开棋子库时 / 扫描结果晚到时）。</summary>
        void PlaceDesk()
        {
            EnsureDesk();
            var eye = Eye;
            if (!eye) return;
            float? floor = mr && mr.Active && mr.origin && (MRRig.FloorSet || MRInput.Sim) ? mr.origin.position.y : (float?)null;
            desk.Place(eye.position, transform.position - eye.position, mr ? mr.origin : null, floor);
            BuildTabs();   // 托盘前沿的编组小签（第一次搭好展示区后）
            deskVersion = RoomDesk.I ? RoomDesk.I.Version : -1;
        }

        /// <summary>开着的时候房间扫描到了（或更新了）桌子，而展示区还在虚拟边桌上：收起 → 挪到真桌子上 → 再出来。</summary>
        IEnumerator MoveDeskSeq()
        {
            busy = true;
            desk.Hide();
            while (desk.ShowK > 0f) yield return null;
            PlaceDesk();
            desk.Show();
            busy = false;
        }

        /// <summary>纸签工厂（展示区的“展示台 / 备战托盘”签也是撕边纸，跟着切语言）。</summary>
        internal Transform DeskChip(Transform parent, string key, float h, Vector3 pos, float tilt) => MakeChip(parent, key, h, pos, tilt).root;

        // ================================================================ 按下：点还是拿

        /// <summary>HandleInput 里：捏下去（或鼠标按下）时正对着一个棋子 → 先记下来，等松手 / 按住够久再决定。</summary>
        void BeginPress(int shelfIndex, PieceView deskView)
        {
            pendShelf = shelfIndex; pendDesk = deskView; pendT = Time.time;
            if (mr && mr.Active)
            {
                pendSide = mr.PinchDownR ? 1 : mr.PinchDownL ? 0 : Mathf.Max(0, mr.LastPointerHand);
                pendHand = Hand(pendSide).pinchPoint;
            }
            else { pendSide = -1; pendMouse = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero; }
        }

        bool Pending => pendShelf >= 0 || pendDesk != null;

        void TickPress()
        {
            if (!Pending) return;
            bool held; float moved;
            if (pendSide >= 0) { var h = Hand(pendSide); held = h.pinch || !h.tracked && Time.time - pendT < 0.2f; moved = h.tracked ? Vector3.Distance(h.pinchPoint, pendHand) : 0f; }
            else { held = Mouse.current != null && Mouse.current.leftButton.isPressed; moved = Mouse.current != null ? (Mouse.current.position.ReadValue() - pendMouse).magnitude * 0.0025f : 0f; }   // 鼠标 10 像素 ≈ 2.5 cm
            float age = Time.time - pendT;
            if (!held)
            {
                // 松开了：快的算“点”
                if (age < 0.5f)
                {
                    if (pendShelf >= 0 && pendShelf < pieces.Count && pieces[pendShelf].go) TapPiece(pieces[pendShelf]);
                    else if (pendDesk != null && pendDesk.Ready) StartCoroutine(SpinOnce(pendDesk));
                }
                ClearPress();
                return;
            }
            if (age >= 0.3f || moved >= 0.025f)
            {
                if (pendShelf >= 0) StartCarry(pieces[pendShelf], null, pendSide);
                else StartCarry(null, pendDesk, pendSide);
                ClearPress();
            }
        }

        void ClearPress() { pendShelf = -1; pendDesk = null; }

        /// <summary>点一下展示台 / 托盘上的棋子：原地抬一点、转一整圈给你看，再落回去。</summary>
        IEnumerator SpinOnce(PieceView v)
        {
            if (sound) sound.Cue("select");
            var t = v.holder; var p0 = t.localPosition; var r0 = t.localRotation;
            for (float u = 0f; u < 1f && t; u += Time.deltaTime / 1.1f)
            {
                float e = Smooth(u);
                t.localPosition = p0 + Vector3.up * (0.012f * Mathf.Sin(e * Mathf.PI));
                t.localRotation = r0 * Quaternion.Euler(0f, 360f * e, 0f);
                yield return null;
            }
            if (t) { t.localPosition = p0; t.localRotation = r0; }
        }

        // ================================================================ 拿起

        void StartCarry(Piece p, PieceView dv, int side)
        {
            if (carry != null || settling || mode != Mode.Shelf) return;
            EnsureDesk();
            var c = new Carry { side = side, t0 = Time.time, slot = p };
            if (p != null)
            {
                if (!p.Filled || !p.go) return;
                c.from = PieceDesk.Kind.Vault;
                c.v = new PieceView(carryRoot, "Carry_" + p.def.id);
                c.v.SetLayer(SculptLayer);
                c.v.Bind(p.def.id, PieceDesk.PieceH);
                c.fromPos = p.holder.position; c.fromRot = p.holder.rotation;
                c.fromScale = Mathf.Clamp(p.height / PieceDesk.PieceH, 0.3f, 1f);
                c.v.holder.SetPositionAndRotation(c.fromPos, c.fromRot);
                c.v.holder.localScale = Vector3.one * c.fromScale;
                p.hover = 0f; SetChip(p.name, 0f); SetChip(p.newStamp, 0f);
            }
            else
            {
                if (dv == null || !dv.Ready || !desk) return;
                c.v = desk.Take(dv, carryRoot, out c.from, out c.fromPos, out c.fromRot, out c.fromScale);
                c.shown = true;
            }
            c.v.Hero(true);   // 拿近了看：换细看档
            c.rot0 = c.v.holder.rotation;
            c.yaw = c.rot0.eulerAngles.y;
            if (side >= 0) c.hand0 = HandRot(Hand(side));
            var eye = Eye;
            c.grabDist = eye ? Mathf.Clamp(Vector3.Distance(eye.position, c.v.holder.position) * 0.8f, 0.3f, 0.6f) : 0.45f;
            carry = c; busy = true;
            debugTarget = null;
            if (sound) sound.Cue("select");
            if (mr && mr.ControllerMode && side >= 0) mr.Haptic(side, 0.2f, 0.03f);
        }

        static Quaternion HandRot(HandState h)
        {
            var f = h.indexTip - h.palm;
            if (f.sqrMagnitude < 1e-6f) f = Vector3.forward;
            var up = h.palmNormal.sqrMagnitude > 1e-6f ? -h.palmNormal : Vector3.up;
            return Quaternion.LookRotation(f.normalized, up);
        }

        HandState Hand(int side) => mr == null ? default : side == 0 ? mr.Left : mr.Right;

        // ================================================================ 拿着

        void TickCarry(float dt)
        {
            var c = carry;
            if (c == null) return;
            CurrentAimWorld = null; CurrentAimHand = -1; CurrentAimLocked = false;
            var t = c.v.holder;
            if (!c.shown)
            {
                // 从陈列架拿：手里的这份模型到了（同一个资源，基本当帧就到）才把架子上那份藏起来，中间不会空一下
                if (!c.v.Ready && Time.time - c.t0 < 3f) return;
                if (!c.v.Ready) { CancelCarry(); return; }
                c.shown = true;
                c.slot.flying = true; c.slot.holder.localScale = Vector3.zero;
            }

            // —— 目标位姿：棋子中心在捏住的那一点（略往下一点，像捏着它的腰）
            bool release = false, lost = false;
            Vector3 center; Quaternion rot;
            float h = Mathf.Max(0.05f, c.v.height);
            if (c.side >= 0)
            {
                var hs = Hand(c.side);
                if (!hs.tracked)
                {
                    c.lost += dt;
                    if (c.lost > 0.5f) lost = true;
                    center = t.position + t.up * (h * 0.5f * t.localScale.x); rot = t.rotation;   // 悬停在原地
                }
                else
                {
                    c.lost = 0f;
                    center = hs.pinchPoint + Vector3.down * 0.01f;
                    rot = HandRot(hs) * Quaternion.Inverse(c.hand0) * c.rot0;
                    // 松手要连续 0.06 秒都是松的（手追踪偶尔一帧误判，别让棋子掉下去）
                    c.released = hs.pinch ? 0f : c.released + dt;
                    release = c.released > 0.06f;
                }
            }
            else if (c.side == -2)
            {
                var bp = debugTarget ?? c.fromPos + Vector3.up * 0.1f;
                rot = Quaternion.Euler(0f, debugYaw, 0f);
                center = bp + rot * Vector3.up * (h * 0.5f);
            }
            else
            {
                var cam = Camera.main ? FlyCam.View(Camera.main) : null;
                var ms = Mouse.current;
                if (cam == null || ms == null) { release = true; center = t.position; rot = t.rotation; }
                else
                {
                    var ray = cam.ScreenPointToRay(ms.position.ReadValue());
                    center = ray.origin + ray.direction * c.grabDist;
                    // 指到展示区桌面附近：贴着桌面走（不然鼠标很难把东西“放下去”）
                    if (desk && desk.Shown)
                    {
                        var plane = new Plane(desk.Root.up, desk.BoardWorld(0f, 0f));
                        if (plane.Raycast(ray, out float d) && Vector3.Distance(ray.GetPoint(d), desk.Root.position) < 0.45f)
                            center = ray.GetPoint(d) + desk.Root.up * (h * 0.5f + 0.015f);
                    }
                    c.yaw += ms.scroll.ReadValue().y > 0f ? 15f : ms.scroll.ReadValue().y < 0f ? -15f : 0f;
                    rot = Quaternion.Euler(0f, c.yaw, 0f);
                    release = !ms.leftButton.isPressed;
                }
            }

            // —— 跟过去（飞到手里的头 0.2 秒快一点，之后贴手、稍微平滑防抖）；从架子拿的长到 1 倍大
            float k = 1f - Mathf.Exp(-dt * (Time.time - c.t0 < 0.25f ? 14f : 28f));
            float s = Mathf.MoveTowards(t.localScale.x, 1f, dt * 3.5f);
            t.localScale = Vector3.one * s;
            var basePos = center - rot * Vector3.up * (h * 0.5f * s);
            t.SetPositionAndRotation(Vector3.Lerp(t.position, basePos, k), Quaternion.Slerp(t.rotation, rot, k));

            // —— 灯：离展示台近就吃展示台的灯，离陈列架近吃架子的灯
            if (desk && desk.Shown)
            {
                float dd = Vector3.Distance(t.position, desk.Root.position), df = Vector3.Distance(t.position, face.position + face.up * 0.1f);
                if (dd < df - 0.05f) c.v.SetLayer(PieceView.DeskLayer);
                else if (dd > df + 0.05f) c.v.SetLayer(SculptLayer);   // 中间 10 cm 不切，免得来回闪
            }

            // —— 落点预览
            var drop = Target(c, out bool vault);
            if (drop.kind != PieceDesk.Kind.None) desk.ShowRing(drop.pos, drop.rot, PieceDeskRadius(c.v) * (drop.kind == PieceDesk.Kind.Tray ? PieceDesk.TrayScale(c.v) : 1f));
            else if (vault) desk.ShowRing(face.TransformPoint(new Vector3(0f, BaseH + 0.001f, StepD * 0.5f)), face.rotation, 0.05f, 0.6f);
            else if (desk) desk.HideRing();

            if (lost) { StartCoroutine(DropSeq(c, new PieceDesk.Drop { kind = PieceDesk.Kind.None }, false, hover: true)); return; }
            if (release && Time.time - c.t0 > 0.12f) StartCoroutine(DropSeq(c, drop, vault, hover: false));
        }

        /// <summary>落点圈的大小：按底座（占地）画，不按外接圆（外接圆把伸出去的手臂也算进去，圈会大得不像底座）。</summary>
        static float PieceDeskRadius(PieceView v) => v == null || v.foot <= 0f ? 0.035f : Mathf.Max(0.025f, v.foot * 0.5f * 0.82f);

        /// <summary>现在松手会落到哪：托盘 / 展示台（PieceDesk.Query），否则在陈列架前面就算“收回仓库”。</summary>
        PieceDesk.Drop Target(Carry c, out bool vault)
        {
            vault = false;
            var t = c.v.holder;
            var d = desk ? desk.Query(t.position, t.rotation, c.v) : default;
            if (d.kind != PieceDesk.Kind.None) return d;
            var lp = face.InverseTransformPoint(t.position + t.up * (c.v.height * 0.5f * t.localScale.x));
            vault = Mathf.Abs(lp.x) < ColW * 3f + 0.04f && lp.y > -0.06f && lp.y < BoardH + 0.1f && lp.z > TTz - 0.08f && lp.z < Depth + 0.02f;
            return d;
        }

        // ================================================================ 放下

        IEnumerator DropSeq(Carry c, PieceDesk.Drop d, bool vault, bool hover)
        {
            carry = null; settling = true;
            if (desk) desk.HideRing();
            var t = c.v.holder;
            if (hover)
            {
                // 手跟丢了：先在原地悬着轻轻晃 0.4 秒（给玩家一点时间把手伸回来看见它），然后飞回原处
                var p0 = t.position;
                for (float u = 0f; u < 0.4f; u += Time.deltaTime) { t.position = p0 + Vector3.up * (0.004f * Mathf.Sin(u * 18f)); yield return null; }
            }

            if (d.kind != PieceDesk.Kind.None)
            {
                // 放到展示台 / 托盘：轻轻落下（最后 1 cm 慢下来）→ 挂上去、记存档
                yield return FlyHolder(t, d.pos, d.rot, d.scale, 0.22f, 0.015f);
                c.v.Hero(false);
                desk.Accept(c.v, d);
                if (sound) sound.Cue("place");
                if (c.slot != null) { c.slot.flying = false; Collect(); Layout(); ShowButtons(mode); }   // 从仓库拿走的：架子重排（后面的往前补）
            }
            else if (vault && c.from != PieceDesk.Kind.Vault)
            {
                // 从展示区收回仓库：存档改回仓库 → 架子翻到它那一页 → 飞进它的格位
                PieceStore.Move(c.v.id, PieceStore.Zone.Vault, null);
                int pg = PageOfReveal(c.v.id, out int slot);   // 被筛选挡住：卡片先翻回“全部”
                if (pg >= 0 && pg != page) yield return TurnTo(pg, pg > page ? 1 : -1);
                else Layout();
                ShowButtons(mode);
                if (pg >= 0)
                {
                    var p = pieces[slot];
                    p.flying = true; p.holder.localScale = Vector3.zero;
                    for (float w = 0f; p.loading && w < 2f; w += Time.deltaTime) yield return null;
                    float sc = p.go ? Mathf.Clamp(p.height / PieceDesk.PieceH, 0.3f, 1f) : 1f;
                    yield return FlyHolder(t, p.holder.position, p.holder.rotation, sc, 0.45f, 0.05f);
                    p.flying = false; p.pop = 1f; p.popAt = Time.time - 1f;
                    p.holder.localScale = Vector3.one;
                }
                c.v.Clear(); Destroy(t.gameObject);
                if (sound) sound.Cue("place");
            }
            else
            {
                // 别处（或从架子拿了又放回架子）：沿弧线飞回原处
                if (sound) sound.Cue("page");
                yield return FlyHolder(t, c.fromPos, c.fromRot, c.fromScale, 0.4f, 0.05f);
                c.v.Hero(false);
                if (c.slot != null)
                {
                    c.v.Clear(); Destroy(t.gameObject);
                    c.slot.flying = false; c.slot.holder.localScale = Vector3.one; c.slot.pop = 1f;
                }
                else desk.Restore(c.v, c.from);
            }
            settling = false; busy = false;
        }

        /// <summary>取消（模型没加载出来）：把架子那份放回去。</summary>
        void CancelCarry()
        {
            var c = carry; carry = null; busy = false;
            if (c == null) return;
            c.v.Clear(); if (c.v.holder) Destroy(c.v.holder.gameObject);
            if (c.slot != null) { c.slot.flying = false; c.slot.holder.localScale = Vector3.one; }
        }

        /// <summary>世界坐标里把 holder 移到 pos / rot / scale（抛物线抬 arc 米，最后减速落下）。</summary>
        static IEnumerator FlyHolder(Transform t, Vector3 pos, Quaternion rot, float scale, float dur, float arc)
        {
            Vector3 a = t.position; var ra = t.rotation; float sa = t.localScale.x;
            for (float u = 0f; u < dur; u += Time.deltaTime)
            {
                float e = Smooth(u / dur);
                t.SetPositionAndRotation(Vector3.Lerp(a, pos, e) + Vector3.up * (Mathf.Sin(e * Mathf.PI) * arc), Quaternion.Slerp(ra, rot, e));
                t.localScale = Vector3.one * Mathf.Lerp(sa, scale, e);
                yield return null;
            }
            t.SetPositionAndRotation(pos, rot);
            t.localScale = Vector3.one * scale;
        }

        // ================================================================ 走查用（PieceLibShots）

        public bool Carrying => carry != null || settling;
        /// <summary>陈列架当前页上已经显示出来的棋子（按格位顺序）。</summary>
        public List<string> DebugShelfIds() { var l = new List<string>(); foreach (var p in pieces) if (p.go && !p.flying) l.Add(p.def.id); return l; }
        public string CarriedId => carry?.v.id;
        /// <summary>拿起 id（在陈列架当前页或展示区上）。返回 false = 现在拿不了。</summary>
        public bool DebugCarry(string id)
        {
            if (Busy || mode != Mode.Shelf) return false;
            var p = pieces.Find(x => x.Filled && x.def.id == id && x.go);
            if (p != null) { StartCarry(p, null, -2); return carry != null; }
            var v = desk ? desk.Find(id) : null;
            if (v != null) { StartCarry(null, v, -2); return carry != null; }
            return false;
        }
        /// <summary>把手里的棋子挪到 basePos（底座中心，世界坐标）、朝向 yaw（度，世界）。</summary>
        public void DebugCarryTo(Vector3 basePos, float yawDeg) { debugTarget = basePos; debugYaw = yawDeg; }
        public void DebugRelease() { if (carry != null) StartCoroutine(DropSeq(carry, Target(carry, out bool v), v, false)); }
        public string DebugDropKind() { if (carry == null) return "-"; var d = Target(carry, out bool v); return d.kind != PieceDesk.Kind.None ? d.kind.ToString() : v ? "Vault" : "None"; }
    }
}
