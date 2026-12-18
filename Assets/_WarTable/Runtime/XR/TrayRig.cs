using UnityEngine;

namespace WarTable.XR
{
    /// <summary>
    /// 沙盘在真实空间里的摆放。
    /// 11-16 用户（别人试玩不会玩；有人坐着有人站着；沙盘要能上下调；要有放得很大的模式）：
    /// - 不要求“手掌平按桌面”：开局沙盘直接出现在玩家正前方、眼睛下方 <see cref="TrayRules.EyeDrop"/>（坐着约是桌面高度，站着约在腰上）。
    /// - 调整阶段（EasyMove）：单手捏住任意一个把手就能拖，连高度一起走（像端着一个托盘），自动正对玩家；双手各捏一个可转 / 缩放 / 升降。
    /// - 开战后：双手各捏住一个把手才动（免得打仗时碰到边框把沙盘拖走），同样可以升降。
    ///
    /// 11-17 用户：放大改成**真人比例**——兵和人一样大（整个场景等比放大），不要天空盒，就在真实房间里。
    /// - 模拟层的单位就是码，所以真人比例 = 1 码对应 0.9144 米（<see cref="LifeScale"/>）；整个战场约 110 × 91 米。
    /// - 人走不了那么远 → 位置用指挥台上的小战场图来调：点图上哪里，整个战场就平滑地滑过去，让那个位置到你脚下（<see cref="StandAt"/>）。
    ///   真实房间一直看得见（透视开着），战场相对房间滑动不像全虚拟环境那样容易晕。
    /// - 战场有起伏：脚下的地面始终贴着真实地板（<see cref="FloorY"/>），人在房间里走动时高度跟着缓缓变。
    /// - 放大模式下不能用手抓着拖 / 缩放（比例是定死的 1:1）。
    /// 编辑器里（没有头显、没开假手）什么都不做，沙盘留在原地。
    /// </summary>
    public class TrayRig : MonoBehaviour
    {
        public MRInput input;
        public Transform board;
        /// <summary>主光：跟着沙盘的朝向转（光一直从玩家身后左上方来）。</summary>
        public Transform sun;
        Quaternion sunLocal;
        /// <summary>1× 时托盘外沿半宽（米，含边框）：沙盘本地 (内沿 + 框宽) × BoardScale。</summary>
        public float halfX = 0.87f, halfZ = 0.75f;
        /// <summary>沙盘根节点在托盘底面上方多高（米，1× 时）：地台基面到桌面 4.5 cm × BoardScale。</summary>
        public float lift = 0.052f;

        public bool Placed { get; private set; }
        public bool Grabbing { get; private set; }
        /// <summary>允许摆出沙盘（WarGame 只在“摆沙盘”阶段打开）。</summary>
        public bool Armed;
        public TrayPose Pose { get; private set; }
        /// <summary>旧的“按手掌”进度（不用手掌了，恒为 0 / null；界面层的接口先留着）。</summary>
        public float PressProgress => 0f;
        public Vector3? PressCenter => null;

        /// <summary>把手离手的捏点多近算“捏住了”（米）。</summary>
        public const float HandleReach = 0.115f;
        /// <summary>调整阶段把手的捏取范围放大，单手就能拖。</summary>
        public bool EasyMove;
        public const float EasyReach = 0.155f;
        float Reach => EasyMove ? EasyReach : HandleReach;
        int oneHand = -1; Vector3 oneStart; TrayPose oneFrom; readonly bool[] pinchWas = new bool[2];
        bool hotL, hotR;
        bool oneHandByRay; float oneRayDist; Vector3 oneRayStart;
        TrayPose smoothPose; bool smoothInit;
        float dualPinchStart = -1f;
        bool leftOpen, rightOpen;
        /// <summary>调整阶段通过远距射线悬停在把手上时记录命中世界位置与手编号，供 FingerCue 高亮连线。</summary>
        public Vector3? ActiveHandleRayPoint { get; private set; }
        public int ActiveHandleRayHand { get; private set; } = -1;

        public enum ScaleMode { Table, RoomTable, Immersive }
        /// <summary>当前空间尺度：桌面沙盘 / 房间级 4m MR 巨台 / 1:1 全沉浸战场。</summary>
        public ScaleMode Mode { get; private set; } = ScaleMode.Table;
        /// <summary>放大模式（1:1 真人比例，全沉浸战锤战场）。</summary>
        public bool Immersive => Mode == ScaleMode.Immersive;
        /// <summary>房间级 4m MR 巨台模式（真实房间地板透视 + 保留深石底座）。</summary>
        public bool RoomTable => Mode == ScaleMode.RoomTable;
        /// <summary>房间级 4m MR 巨台缩放：外沿约 3.92m × 3.38m，深石底座厚约 11.7cm，骑士高约 18~22cm。</summary>
        public const float RoomScale = 2.25f;
        const float RoomFrontGap = 0.30f;
        /// <summary>亲临 2.0 视角高度模式：true = 城头高点俯瞰指挥，false = 1.7m 贴地随军。</summary>
        public bool Overlook { get; private set; } = true;
        public const float OverlookLift = 4.8f;
        /// <summary>真人比例时的放大倍数：1 码（沙盘本地 1 cm × BoardScale）对应 0.9144 米。</summary>
        public static float LifeScale => 0.9144f / (BoardMap.Yard * BoardMap.BoardScale);
        /// <summary>这一帧别动沙盘（手里正拖着部队时由 WarGame 设）。</summary>
        public bool Blocked;
        TrayPose tablePose;
        float armT;
        // 放大模式：战场正滑向新的位置（slideFrom → slideTo，0.6 秒，先快后慢）
        Vector3 slideFrom, slideTo; float slideT = -1f; const float SlideDur = 0.6f;
        // 桌面 <-> 房间级 4m 巨台平滑展开/收回过渡（0.45 秒，不黑屏）
        TrayPose animFrom, animTo; float animT = -1f; const float RoomAnimDur = 0.45f;
        /// <summary>战场正在滑动或缩放过渡（界面层这时不接受下一次切换/点图）。</summary>
        public bool Sliding => slideT >= 0f || animT >= 0f;

        /// <summary>把手的世界位置：0 = 左，1 = 右。靠玩家一侧边框的正中并排两个，左右各离中线 20 cm（本地，随沙盘缩放）。
        /// 沙盘本地：玩家一侧是 +z，玩家面朝 −z，左手边是 +x。</summary>
        public Vector3 Handle(int side)
        {
            float hz = BoardMap.HalfZ * BoardMap.Yard + 0.05f;
            return board.TransformPoint(BoardMap.NearLocal(new Vector3(side == 0 ? 0.2f : -0.2f, 0.025f, hz)));
        }

        /// <summary>这一侧的手正靠在把手上（界面层把把手提亮）。</summary>
        public bool HandleHot(int side) => side == 0 ? hotL : hotR;

        /// <summary>一个捏点是否在某个把手上（WarGame 据此不把这一捏交给战场）。仅桌面模式有效。</summary>
        public bool OnHandle(Vector3 p) => Placed && Mode == ScaleMode.Table && (Vector3.Distance(p, Handle(0)) < Reach || Vector3.Distance(p, Handle(1)) < Reach);

        readonly TrayGrab grab = new();
        bool xr => input && input.Active;
        bool hadPose, started;

        void ReleaseHandles()
        {
            Grabbing = smoothInit = leftOpen = rightOpen = false;
            oneHand = -1;
            dualPinchStart = -1f;
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) ReleaseHandles();
        }

        /// <summary>
        /// 重新定位（设置里）：忘掉现在的位置，沙盘收起来，下一局开头重新出现在玩家正前方（玩家可能换了座位 / 站起来了）。
        /// 之前调好的大小留着。编辑器里沙盘固定在原地，不做任何事。
        /// </summary>
        public void Unplace()
        {
            if (!xr || !Placed) return;
            if (Mode != ScaleMode.Table) { Mode = ScaleMode.Table; Overlook = true; Pose = tablePose; slideT = -1f; animT = -1f; }
            ReleaseHandles();
            hadPose = true; Placed = false; EasyMove = false; armT = 0f;
            if (board) board.gameObject.SetActive(false);
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        // Allocate stereo targets once. Keep the supersampled photo profile in DesktopLens.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void ConfigureHeadsetQuality()
        {
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is not
                UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp) return;
            urp.renderScale = 1f;
            urp.msaaSampleCount = 2;
            Debug.Log($"[TableQuality] {urp.name} scale={urp.renderScale} MSAA={urp.msaaSampleCount} shadows=baked+contact");
        }
#endif

        void Start()
        {
            // 按当前沙盘尺寸强同步外沿半宽与半深（防止场景序列化旧值造成位置穿模）
            halfX = (WarTable.BoardMap.HalfX * WarTable.BoardMap.Yard + 0.05f) * WarTable.BoardMap.BoardScale;
            halfZ = (WarTable.BoardMap.HalfZ * WarTable.BoardMap.Yard + 0.05f) * WarTable.BoardMap.BoardScale;
            started = true;
            if (sun)
            {
                sunLocal = Quaternion.Inverse(board.rotation) * sun.rotation;
                if (sun.TryGetComponent<Light>(out var key))
                {
#if UNITY_ANDROID && !UNITY_EDITOR
                    sunLocal = Quaternion.LookRotation(new Vector3(1f, -1f, -.35f), Vector3.up);
                    sun.rotation = board.rotation * sunLocal;
                    key.color = new Color(1f, .96f, .885f);
#endif
                    key.shadows = LightShadows.None;
                }
            }
            if (!xr) { Placed = true; return; }   // 编辑器：沙盘在原地（封面阶段由 WarGame 藏起来）
        }

        /// <summary>真实地板的高度（世界 y）：追踪原点设成了地面就是 0；没设成（少数情况）按头的高度估。</summary>
        public float FloorY() => MRRig.FloorSet || MRInput.Sim ? (input.origin ? input.origin.position.y : 0f) : input.Head.y - 1.4f;

        /// <summary>模拟层的一点（码）在沙盘本地的位置（米，沙盘缩放之前）：x 取反，高度取地形。</summary>
        static Vector3 LocalOf(double x, double z) => new Vector3(-(float)x, BoardMap.Height(-(float)x, (float)z), (float)z) * BoardMap.Yard;

        /// <summary>放大模式下，让模拟层的 (x, z) 这一点正好在玩家脚下（支持城头抬升 liftMeters）时，沙盘该在哪。</summary>
        Vector3 PosFor(double x, double z, float yaw, float scale) => PosFor(x, z, yaw, scale, Overlook ? OverlookLift : 0f);

        Vector3 PosFor(double x, double z, float yaw, float scale, float liftMeters)
        {
            var h = input.Head;
            var local = LocalOf(x, z) * (BoardMap.BoardScale * scale);
            return new Vector3(h.x, FloorY() - liftMeters, h.z) - Quaternion.Euler(0f, yaw + FlipYaw, 0f) * local;
        }

        /// <summary>亲临 2.0：在城头 4m 俯瞰与 1.7m 贴地随军之间 0.6s 平滑垂直升降切换（不转向防晕）。</summary>
        public void SetOverlook(bool high)
        {
            if (!Immersive || Overlook == high) return;
            Overlook = high;
            var (sx, sz) = StandingOn();
            slideFrom = Pose.pos;
            slideTo = PosFor(sx, sz, Pose.yaw, Pose.scale, high ? OverlookLift : 0f);
            slideT = 0f;
            Debug.Log($"[WT-IN] overlook {high}");
        }

        /// <summary>玩家现在站在模拟层的哪一点（码）。</summary>
        public (double x, double z) StandingOn()
        {
            var lp = board.InverseTransformPoint(input.Head) / BoardMap.Yard;
            return (-lp.x, lp.z);
        }

        /// <summary>
        /// 放大模式：站到战场的另一处去（小战场图上点的地方）。整个战场 0.6 秒平滑滑过去；点在战场外面会夹回边界里。
        /// </summary>
        public void StandAt(double x, double z)
        {
            if (!Immersive) return;
            x = System.Math.Clamp(x, -BoardMap.HalfX + 2, BoardMap.HalfX - 2); z = System.Math.Clamp(z, -BoardMap.HalfZ + 2, BoardMap.HalfZ - 2);
            slideFrom = Pose.pos; slideTo = PosFor(x, z, Pose.yaw, Pose.scale); slideT = 0f;
            Debug.Log($"[WT-IN] stand-at {x:0},{z:0}");
        }

        // 12-09 亲临战场 · 第三人称跟随（UnitFollow 每帧给出“玩家该站在哪”，这里把整个战场平滑地挪过去；不转向，防晕）
        bool followGoal; double followX, followZ;
        const float FollowRate = 2.6f, FollowMaxSpeed = 7.5f;   // 每秒追 2.6 倍差距；最快 7.5 m/s（真人跑步速度）
        /// <summary>放大模式：这一帧要求玩家站到模拟层 (x, z)（码）。不调用的那一帧战场不动（玩家可以自己走）。</summary>
        public void FollowGoal(double x, double z)
        {
            if (!Immersive) return;
            followGoal = true;
            followX = System.Math.Clamp(x, -BoardMap.HalfX + 2, BoardMap.HalfX - 2); followZ = System.Math.Clamp(z, -BoardMap.HalfZ + 2, BoardMap.HalfZ - 2);
        }

        TrayPose RoomPoseForHead()
        {
            var f = input.cam.transform.forward; f.y = 0f; f = f.sqrMagnitude < 1e-4f ? Vector3.forward : f.normalized;
            float yaw = Mathf.Atan2(-f.x, -f.z) * Mathf.Rad2Deg;
            Vector3 h = input.Head;
            // 巨台近侧石边落于玩家前方 30cm 真实地面上（Apply 在 !Immersive 时自动叠 lift * scale 使底面严丝贴地）
            Vector3 pos = new Vector3(h.x, FloorY(), h.z) + f * (halfZ * RoomScale + RoomFrontGap);
            return new TrayPose { pos = pos, yaw = yaw, scale = RoomScale };
        }

        /// <summary>
        /// 切换三档空间尺度：桌面微缩（Table） / 房间级 4m MR 巨台（RoomTable） / 1:1 全沉浸（Immersive）。
        /// 仅在离开 Table 时保存 tablePose，保证三档循环退回时严格回到初始桌面位置与缩放。
        /// </summary>
        public bool SetScaleMode(ScaleMode target, bool instant = false)
        {
            if (!xr || !Placed || target == Mode) return false;
            var prev = Mode;
            if (prev == ScaleMode.Table) tablePose = Pose;
            ReleaseHandles();
            slideT = -1f; animT = -1f;

            if (target == ScaleMode.RoomTable)
            {
                var dest = RoomPoseForHead();
                Mode = ScaleMode.RoomTable;
                Overlook = true;
                if (instant || prev == ScaleMode.Immersive) { Pose = dest; Apply(); }
                else { animFrom = Pose; animTo = dest; animT = 0f; }
            }
            else if (target == ScaleMode.Immersive)
            {
                var f = input.cam.transform.forward; f.y = 0; f = f.sqrMagnitude < 1e-4f ? Vector3.forward : f.normalized;
                float yaw = Mathf.Atan2(-f.x, -f.z) * Mathf.Rad2Deg, s = LifeScale;
                Mode = ScaleMode.Immersive;
                Overlook = true;
                // 亲临 2.0：默认站在蓝方内城门楼上方高点 (0, 44.0) 俯瞰己方防线与三路主战场
                Pose = new TrayPose { pos = PosFor(0, 44.0 * BoardMap.Near, yaw, s, OverlookLift), yaw = yaw, scale = s };
                Apply();
            }
            else
            {
                Mode = ScaleMode.Table;
                Overlook = true;
                if (prev == ScaleMode.RoomTable && !instant)
                {
                    animFrom = Pose; animTo = tablePose; animT = 0f;
                }
                else
                {
                    Pose = tablePose;
                    Apply();
                }
            }
            Debug.Log($"[WT-IN] scale-mode {Mode} scale={Pose.scale:0.00} y={Pose.pos.y:0.00} head={input.Head.y:0.00} floorSet={MRRig.FloorSet}");
            return true;
        }

        /// <summary>兼容旧两态接口：true 切 1:1 全沉浸，false 回桌面微缩。</summary>
        public bool SetImmersive(bool on) => SetScaleMode(on ? ScaleMode.Immersive : ScaleMode.Table, true);

        void Update()
        {
            if (!started || !xr) { ReleaseHandles(); return; }
            var l = input.Left; var r = input.Right;

            // 摆出沙盘：等头的位置稳定一下（刚戴上 / 刚从封面过来）就直接出现在正前方，不用玩家做任何手势
            if (Armed && !Placed)
            {
                armT += Time.deltaTime;
                if (armT > 0.4f)
                {
                    float y = input.Head.y - TrayRules.EyeDrop;
                    Pose = TrayRules.PlaceFacing(y, input.Head, input.cam.transform.forward, halfZ, hadPose ? Pose.scale : TrayRules.FirstScale);
                    Armed = false; Placed = true; hadPose = true; armT = 0f;
                    Apply();
                    board.gameObject.SetActive(true);
                    Debug.Log($"[WT-IN] tray-auto y={y:0.00} head={input.Head.y:0.00} scale={Pose.scale:0.00}");
                }
            }
            else armT = 0f;
            if (!Placed) return;

            if (animT >= 0f)
            {
                animT += Time.deltaTime;
                float u = Mathf.Clamp01(animT / RoomAnimDur);
                u = 1f - (1f - u) * (1f - u) * (1f - u);
                Pose = new TrayPose
                {
                    pos = Vector3.Lerp(animFrom.pos, animTo.pos, u),
                    yaw = Mathf.LerpAngle(animFrom.yaw, animTo.yaw, u),
                    scale = Mathf.Lerp(animFrom.scale, animTo.scale, u),
                };
                Apply();
                if (animT >= RoomAnimDur) animT = -1f;
            }

            if (Immersive)
            {
                hotL = hotR = false; Grabbing = false; smoothInit = false;
                ActiveHandleRayPoint = null; ActiveHandleRayHand = -1;
                var p = Pose;
                if (slideT >= 0f)
                {
                    slideT += Time.deltaTime;
                    float u = Mathf.Clamp01(slideT / SlideDur); u = 1f - (1f - u) * (1f - u) * (1f - u);   // 先快后慢
                    p.pos = Vector3.Lerp(slideFrom, slideTo, u);
                    if (slideT >= SlideDur) slideT = -1f;
                }
                else if (followGoal)
                {
                    followGoal = false;
                    var want = PosFor(followX, followZ, p.yaw, p.scale);
                    var step = (want - p.pos) * (1f - Mathf.Exp(-Time.deltaTime * FollowRate));
                    float max = FollowMaxSpeed * Time.deltaTime;
                    var flat = new Vector3(step.x, 0f, step.z);
                    if (flat.magnitude > max) { flat = flat.normalized * max; step.x = flat.x; step.z = flat.z; }
                    p.pos += step;
                }
                else
                {
                    // 脚下的地面贴着真实地板：人在房间里走动，战场的高度跟着地形缓缓变（每秒追 3 倍差距，不会一跳一跳）
                    var (sx, sz) = StandingOn();
                    float want = PosFor(sx, sz, p.yaw, p.scale).y;
                    p.pos.y = Mathf.Lerp(p.pos.y, want, 1f - Mathf.Exp(-Time.deltaTime * 3f));
                }
                Pose = p; Apply();
                pinchWas[0] = l.tracked && l.pinch; pinchWas[1] = r.tracked && r.pinch;
                return;
            }

            if (RoomTable)
            {
                // 房间级 4m MR 巨台稳固铺在地板上，禁用桌面把手误抓防抖
                hotL = hotR = false; Grabbing = false; smoothInit = false;
                ActiveHandleRayPoint = null; ActiveHandleRayHand = -1;
                pinchWas[0] = l.tracked && l.pinch; pinchWas[1] = r.tracked && r.pinch;
                return;
            }

            ActiveHandleRayPoint = null; ActiveHandleRayHand = -1;
            bool both = l.tracked && r.tracked && l.pinch && r.pinch;
            // 桌面：左手捏左把手、右手捏右把手才开始拖 / 转 / 缩放 / 升降；只捏住一个、或在别处捏都不动沙盘
            bool nearL = l.tracked && Vector3.Distance(l.pinchPoint, Handle(0)) < Reach;
            bool nearR = r.tracked && Vector3.Distance(r.pinchPoint, Handle(1)) < Reach;
            hotL = nearL;
            hotR = nearR;
            if (EasyMove)
            {
                // 调整阶段：仅认近手靠近任一把手（不再用远距手部射线隔空钩把手，防止手放胸前误抓沙盘）
                nearL = l.tracked && (Vector3.Distance(l.pinchPoint, Handle(0)) < Reach || Vector3.Distance(l.pinchPoint, Handle(1)) < Reach);
                nearR = r.tracked && (Vector3.Distance(r.pinchPoint, Handle(0)) < Reach || Vector3.Distance(r.pinchPoint, Handle(1)) < Reach);
                hotL = nearL;
                hotR = nearR;
            }
            bool twoNow = Grabbing && oneHand < 0;
            // A pinch already held when tracking resumes or a hand enters a
            // handle must not move a placed table. Keep setup gestures immediate.
            bool eligible = both && nearL && nearR && !Blocked && !twoNow;
            if (!eligible) dualPinchStart = -1f;
            else if (leftOpen || rightOpen) dualPinchStart = Time.unscaledTime;
            leftOpen = l.tracked && !l.pinch && !Blocked;
            rightOpen = r.tracked && !r.pinch && !Blocked;
            if (eligible && (EasyMove || MRInput.Sim ||
                dualPinchStart >= 0f && Time.unscaledTime - dualPinchStart >= .08f))
            {
                Grabbing = true; oneHand = -1; oneHandByRay = false;
                smoothPose = Pose; smoothInit = true;
                grab.Begin(l.pinchPoint, r.pinchPoint, Pose);
            }
            else if (Grabbing && (Blocked || (twoNow ? !both : !EasyMove))) Grabbing = false;
            else if (EasyMove && !Blocked && !Grabbing)
            {
                // 单手：刚捏下去且捏点落在近手把手上
                for (int i = 0; i < 2 && oneHand < 0; i++)
                {
                    var h = i == 0 ? l : r; bool hot = i == 0 ? hotL : hotR;
                    if (h.tracked && h.pinch && !pinchWas[i] && hot)
                    {
                        oneHand = i; oneFrom = Pose; Grabbing = true;
                        smoothPose = Pose; smoothInit = true;
                        oneHandByRay = false;
                        oneStart = h.pinchPoint;
                    }
                }
            }
            if (Grabbing && oneHand >= 0)
            {
                var h = oneHand == 0 ? l : r;
                if (!h.tracked || !h.pinch) { Grabbing = false; oneHand = -1; oneHandByRay = false; }
                else
                {
                    Vector3 delta = h.pinchPoint - oneStart;
                    // 高度也跟着手走（端着托盘挪）；最高到眼睛下方 15 cm，最低到眼睛下方 1.5 m（差不多是地板）
                    var pos = oneFrom.pos + delta;
                    pos.y = Mathf.Clamp(pos.y, input.Head.y - 1.5f, input.Head.y - 0.15f);
                    var toB = pos - input.Head; toB.y = 0;
                    float yaw = toB.sqrMagnitude > 1e-4f ? Mathf.Atan2(-toB.x, -toB.z) * Mathf.Rad2Deg : oneFrom.yaw;   // 始终正对玩家
                    ApplySmoothed(new TrayPose { pos = pos, yaw = yaw, scale = oneFrom.scale });
                }
            }
            else if (Grabbing)
            {
                var p = grab.Update(l.pinchPoint, r.pinchPoint);
                p.pos.y = Mathf.Clamp(p.pos.y, input.Head.y - 1.5f, input.Head.y - 0.15f);
                ApplySmoothed(p);
            }
            if (!Grabbing) { oneHand = -1; oneHandByRay = false; smoothInit = false; }
            pinchWas[0] = l.tracked && l.pinch; pinchWas[1] = r.tracked && r.pinch;
        }

        void ApplySmoothed(TrayPose target)
        {
            if (MRInput.Sim && !UnityEngine.XR.XRSettings.isDeviceActive)
            {
                Pose = target;
                Apply();
                return;
            }
            if (!smoothInit)
            {
                smoothPose = target;
                smoothInit = true;
            }
            else
            {
                float k = 1f - Mathf.Exp(-Mathf.Max(Time.deltaTime, 1e-4f) * 18f);
                smoothPose.pos = Vector3.Lerp(smoothPose.pos, target.pos, k);
                smoothPose.yaw = Mathf.LerpAngle(smoothPose.yaw, target.yaw, k);
                smoothPose.scale = Mathf.Lerp(smoothPose.scale, target.scale, k);
            }
            Pose = smoothPose;
            Apply();
        }

        /// <summary>12-15 局域网红方：沙盘整体转 180°，让红方阵地（模拟 −z）落在玩家这一侧。Pose 仍按“玩家一侧 = 本地 +z”记。</summary>
        static float FlipYaw => BoardMap.Near < 0 ? 180f : 0f;
        bool flipped;

        /// <summary>BoardMap.Near 变了就把沙盘转过来（头显里重新摆一次；编辑器里绕沙盘中心转）。</summary>
        public void SyncFlip()
        {
            bool want = BoardMap.Near < 0;
            if (!board || want == flipped) return;
            flipped = want;
            if (xr && hadPose) Apply();
            else board.RotateAround(board.position, Vector3.up, 180f);
            Debug.Log($"[WT-IN] board-flip {(want ? "red" : "blue")}");
        }

        void Apply()
        {
            var p = Pose;
            flipped = BoardMap.Near < 0;
            // 放大模式没有托盘底座：沙盘地面直接贴着地板
            board.SetPositionAndRotation(p.pos + Vector3.up * (Immersive ? 0f : lift * p.scale), p.Rot * Quaternion.Euler(0f, FlipYaw, 0f));
            board.localScale = Vector3.one * (BoardMap.BoardScale * p.scale);
            if (sun) sun.rotation = p.Rot * sunLocal;
        }
    }
}
