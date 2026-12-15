using ByteDance.PICO.XR;
using UnityEngine;
using UnityEngine.XR;

namespace WarTable.XR
{
    /// <summary>
    /// 头显输入：PICO 手部追踪 + 眼动（照《天底》PicoInput，真机验证过的读法）。眼动拿不到时退回头部朝向。
    /// 只在头显上工作（Active）；编辑器里 WarGame 用鼠标试玩。新机型的接口差异都收在这一个文件里。
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class MRInput : MonoBehaviour
    {
        public Camera cam;
        /// <summary>XR 原点（追踪空间 → 世界）。</summary>
        public Transform origin;
        [Tooltip("眼动平滑（秒）：眼跳很快，稍微平滑一点不抖，又不至于拖")] public float gazeSmoothing = 0.035f;
        // 11-06 用户：老是识别不到捏 → 指尖距离阈值放宽（2.5 → 3.2 cm 开、4.5 → 5.5 cm 松），
        // 系统判定只要报“食指捏合”就算（不再要求射线有效），丢帧 0.15 秒内保持上一帧的手（追踪偶尔跳一帧不会断掉捏合）
        // 11-06 真机诊断（logcat [WT-IN]）：系统捏合标记从来不报（sys=False），全靠指尖距离；真捏时右手读数 2.1–3.2 cm，正卡在旧阈值 3.2 cm 上
        // → 开 4.0 cm、松 5.5 cm（松开的手读数 5.1–6.6 cm）
        const float PinchOn = 0.026f, PinchOff = 0.042f, LostGrace = 0.18f, StaleAfter = 12.0f;
        readonly float[] pinchT0 = new float[2], anchorT = new float[2];
        readonly Vector3[] anchorP = new Vector3[2];
        readonly bool[] stale = new bool[2];

        struct HandSample { public float t; public Vector3 pinch; public Ray ray; public bool hasRay; }
        struct GazeSample { public float t; public Ray ray; }
        const int HistSize = 16;
        readonly HandSample[,] hist = new HandSample[2, HistSize];
        readonly int[] histHead = new int[2], histCount = new int[2];
        readonly GazeSample[] gazeHist = new GazeSample[HistSize];
        int gazeHead, gazeCount;
        readonly Vector3[] filtPinch = new Vector3[2], filtTip = new Vector3[2], filtAimOrig = new Vector3[2], filtAimDir = new Vector3[2];
        readonly bool[] filtInit = new bool[2], aimFiltInit = new bool[2];
        readonly Vector3[] ctrlAimOrig = new Vector3[2], ctrlAimDir = new Vector3[2];
        readonly bool[] ctrlAimInit = new bool[2], ctrlTrig = new bool[2];
        bool prevMenuBtn, gazeFiltInit;
        EyeTrackingState eyeState;
        Ray? lastAimL, lastAimR;
        public int LastPointerHand { get; private set; } = -1;
        /// <summary>当前是否由 PICO 双手柄接管指向与扳机输入（拿起手柄即自动切换）。</summary>
        public bool ControllerMode { get; private set; }
        /// <summary>PICO 手柄菜单键按下沿（开关暂停菜单）。</summary>
        public bool MenuButtonDown { get; private set; }
        /// <summary>真机诊断：眼动方向与头部正前方夹角（度）及原始眼点与相机距离（米）。</summary>
        public float LastEyeAngleDeg { get; private set; }
        public float LastEyePosDelta { get; private set; }
        /// <summary>
        /// 11-19 晚 用户：“点了风格按钮之后，回到标题时风格按钮一直亮着”（老问题）。编辑器里用代码按不会复现 → 是真手输入：
        /// 手放下离开视野后，PICO 常把最后一帧的关节位置原样继续报成“位置有效”，那只“冻住的手”就一直停在刚按过的按钮前面，
        /// 菜单当成指尖悬在那里（Poke.Near）、头到指尖的指向线也一直指着它。真手哪怕刻意静止每帧也有零点几毫米的抖动，
        /// 所以腕 + 拇指尖 + 食指尖连续 FrozenAfter 秒变化不到 0.01 mm，就当这只手已经丢了。
        /// </summary>
        const float FrozenAfter = 1.5f;
        readonly Vector3[] freezeSig = new Vector3[2]; readonly float[] frozenFor = new float[2];
        public bool FrozenL => frozenFor[0] > FrozenAfter; public bool FrozenR => frozenFor[1] > FrozenAfter;
        readonly float[] lostT = { -9f, -9f };
        HandState lastL, lastR;

        public bool Active => (XRSettings.isDeviceActive || Sim) && cam;

        // ── 编辑器里的假手（11-16）：新交互（点按钮、拿信标、戳兵、双手抓战场）在电脑上没法试 → 开关 PlayerPrefs "wartable.simhands" = 1 时，
        //    编辑器里也算“头显模式”：头 = SimEye（座位预览相机），两只手的位置 / 捏合由测试脚本填（SimHand / SimGlide）。真机上这段不起作用。
        public static bool Sim;
        /// <summary>12-10 测试开关：假手模式下也让控制台走远距注视仲裁（眼睛看按钮 + 身侧捏合）。只有测试脚本会打开，真机上 Sim 为 false，这个开关不起作用。</summary>
        public static bool SimRemote;
        public static HandState SimL, SimR;
        public static Transform SimEye;
        struct SimMove { public int side; public Vector3 a, b; public float t0, dur; public bool pinch, release; }
        static readonly System.Collections.Generic.List<SimMove> simMoves = new();
        static HandState SimState(Vector3 p, bool pinch) => new HandState
        {
            tracked = true, pinch = pinch, pinchPoint = p, indexTip = p, palm = p + new Vector3(0f, -0.02f, 0.08f), palmNormal = Vector3.down,
            curl = 1.8f, extended = 4, lowY = p.y - 0.02f,
        };
        /// <summary>把一只假手放到某处（side 0 左 1 右）。</summary>
        public static void SimHand(int side, Vector3 tip, bool pinch) { if (side == 0) SimL = SimState(tip, pinch); else SimR = SimState(tip, pinch); }
        /// <summary>假手收走（追踪丢失）。</summary>
        public static void SimHide(int side) { if (side == 0) SimL = default; else SimR = default; }
        /// <summary>假手在 dur 秒里从 a 匀速移到 b（pinch = 全程捏着；release = 到了以后松开）。</summary>
        public static void SimGlide(int side, Vector3 a, Vector3 b, float dur, bool pinch, bool release = true)
            => simMoves.Add(new SimMove { side = side, a = a, b = b, t0 = -1f, dur = Mathf.Max(0.01f, dur), pinch = pinch, release = release });
        public static bool SimBusy => simMoves.Count > 0;

        void Awake() { Sim = Application.isEditor && PlayerPrefs.GetInt("wartable.simhands", 0) == 1; SimRemote = false; if (Sim) { SimL = SimR = default; simMoves.Clear(); } }

        void SimUpdate()
        {
            if (SimEye) cam.transform.SetPositionAndRotation(SimEye.position, SimEye.rotation);
            for (int i = 0; i < simMoves.Count; i++)
            {
                var m = simMoves[i];
                if (i > 0 && simMoves[i - 1].side == m.side) continue;   // 同一只手的下一段等上一段走完
                bool waiting = false; for (int j = 0; j < i; j++) if (simMoves[j].side == m.side) waiting = true;
                if (waiting) continue;
                if (m.t0 < 0f) { m.t0 = Time.time; simMoves[i] = m; }
                float k = Mathf.Clamp01((Time.time - m.t0) / m.dur);
                SimHand(m.side, Vector3.Lerp(m.a, m.b, k), m.pinch && !(k >= 1f && m.release));
                if (k >= 1f) { simMoves.RemoveAt(i); i--; }
            }
            Left = SimL; Right = SimR;
            PinchDownL = Left.pinch && !prevL; PinchDownR = Right.pinch && !prevR;
            prevL = Left.pinch; prevR = Right.pinch;
            tipDist[0] = Left.pinch ? 0.01f : 0.08f; tipDist[1] = Right.pinch ? 0.01f : 0.08f;
            AimLeft = AimRight = null; lastAimL = lastAimR = null; EyeTracked = false;
            ControllerMode = false; MenuButtonDown = false; LastEyeAngleDeg = 0f; LastEyePosDelta = 0f;
            Gaze = new Ray(cam.transform.position, cam.transform.forward);
            PushGazeSample(Time.time, Gaze);
            RecordHandHistory(0, Left, AimLeft);
            RecordHandHistory(1, Right, AimRight);
        }

        void PushGazeSample(float now, Ray ray)
        {
            gazeHist[gazeHead] = new GazeSample { t = now, ray = ray };
            gazeHead = (gazeHead + 1) % HistSize;
            if (gazeCount < HistSize) gazeCount++;
        }

        /// <summary>返回约 lookbackSec 秒前的稳定眼动/头瞄射线，消除眨眼或松手瞬间的微跳；Sim 模式直通当前 Gaze。</summary>
        public Ray StableGaze(float lookbackSec = 0.065f)
        {
            if ((Sim && !XRSettings.isDeviceActive) || gazeCount == 0) return Gaze;
            float now = Time.time;
            float targetT = now - lookbackSec;
            float bestDiff = float.MaxValue;
            Ray bestR = Gaze;
            float maxAge = lookbackSec + 0.06f;
            for (int i = 0; i < gazeCount; i++)
            {
                int idx = (gazeHead - 1 - i + HistSize) % HistSize;
                var s = gazeHist[idx];
                if (now - s.t > maxAge) break;
                float diff = Mathf.Abs(s.t - targetT);
                if (diff < bestDiff) { bestDiff = diff; bestR = s.ray; }
            }
            return bestR;
        }

        void PushSample(int side, float now, Vector3 pinchPt, Ray ray, bool hasRay)
        {
            int idx = histHead[side];
            hist[side, idx] = new HandSample { t = now, pinch = pinchPt, ray = ray, hasRay = hasRay };
            histHead[side] = (idx + 1) % HistSize;
            if (histCount[side] < HistSize) histCount[side]++;
        }

        void RecordHandHistory(int side, in HandState h, Ray? aimR)
        {
            if (!h.tracked) return;
            Ray hr = default;
            bool hasRay = false;
            if (aimR.HasValue && Vector3.Angle(aimR.Value.direction, cam.transform.forward) < 75f)
            {
                hr = aimR.Value; hasRay = true;
            }
            else
            {
                var p = h.pinch ? h.pinchPoint : h.indexTip;
                var d = p - Head;
                if (d.sqrMagnitude >= 0.14f * 0.14f)
                {
                    d.Normalize();
                    if (Vector3.Angle(d, cam.transform.forward) <= 62f)
                    {
                        hr = new Ray(Head, d);
                        hasRay = true;
                    }
                }
            }
            PushSample(side, Time.time, h.pinchPoint, hr, hasRay);
        }

        /// <summary>获取该手当前最优空间指向射线：真机优先 PICO 原生防抖 AimRay，兜底头到指尖射线。</summary>
        public bool BestRay(int side, out Ray ray)
        {
            ray = default;
            if (!Active || side < 0 || side > 1) return false;
            var h = side == 0 ? Left : Right;
            if (!h.tracked) return false;
            if (!(Sim && !XRSettings.isDeviceActive))
            {
                var aimR = side == 0 ? AimLeft : AimRight;
                float maxAng = ControllerMode ? 105f : 75f;
                if (aimR.HasValue && Vector3.Angle(aimR.Value.direction, cam.transform.forward) < maxAng)
                {
                    ray = aimR.Value;
                    return true;
                }
            }
            var p = h.pinch ? h.pinchPoint : h.indexTip;
            var d = p - Head;
            if (d.sqrMagnitude < 0.14f * 0.14f) return false;
            d.Normalize();
            if (Vector3.Angle(d, cam.transform.forward) > 62f) return false;
            ray = new Ray(Head, d);
            return true;
        }

        /// <summary>返回约 lookbackSec 秒前的稳定捏合位置，抑制真机松手弹指瞬间的漂移；Sim 模式零延迟直通当前值。</summary>
        public Vector3 StablePinchPoint(int side, float lookbackSec = 0.075f)
        {
            if (side < 0 || side > 1) return default;
            var h = side == 0 ? Left : Right;
            if (!h.tracked || (Sim && !XRSettings.isDeviceActive) || histCount[side] == 0) return h.pinchPoint;
            float targetT = Time.time - lookbackSec;
            float bestDiff = float.MaxValue;
            Vector3 bestP = h.pinchPoint;
            float maxAge = lookbackSec + 0.06f;
            float now = Time.time;
            for (int i = 0; i < histCount[side]; i++)
            {
                int idx = (histHead[side] - 1 - i + HistSize) % HistSize;
                var s = hist[side, idx];
                if (now - s.t > maxAge) break;
                float diff = Mathf.Abs(s.t - targetT);
                if (diff < bestDiff) { bestDiff = diff; bestP = s.pinch; }
            }
            return bestP;
        }

        /// <summary>返回约 lookbackSec 秒前的稳定最佳指向射线，消除松手瞬间射线甩动偏移；Sim 模式或无历史时回退 BestRay。</summary>
        public bool StableBestRay(int side, out Ray ray, float lookbackSec = 0.075f)
        {
            if (side < 0 || side > 1) { ray = default; return false; }
            if ((Sim && !XRSettings.isDeviceActive) || histCount[side] == 0) return BestRay(side, out ray);
            float targetT = Time.time - lookbackSec;
            float bestDiff = float.MaxValue;
            Ray bestR = default;
            bool found = false;
            float maxAge = lookbackSec + 0.06f;
            float now = Time.time;
            for (int i = 0; i < histCount[side]; i++)
            {
                int idx = (histHead[side] - 1 - i + HistSize) % HistSize;
                var s = hist[side, idx];
                if (now - s.t > maxAge) break;
                if (!s.hasRay) continue;
                float diff = Mathf.Abs(s.t - targetT);
                if (diff < bestDiff) { bestDiff = diff; bestR = s.ray; found = true; }
            }
            if (found) { ray = bestR; return true; }
            return BestRay(side, out ray);
        }
        public bool EyeTracked { get; private set; }
        public Ray Gaze { get; private set; }
        public Vector3 Head => cam.transform.position;
        /// <summary>拇指尖到食指尖的距离（米），0 = 左手 1 = 右手；手指上的捏合提示圈用（11-09）。</summary>
        public float TipGap(int side) => tipDist[side];
        public HandState Left, Right;
        /// <summary>系统给的手部射线（从手指向前），没有就是 null。视线没对上目标时拿它兜底瞄准。</summary>
        public Ray? AimLeft, AimRight;
        /// <summary>这一帧刚捏下去（从松到捏）。11-06 真机：闲着的那只手指头自然蜷着会一直判成捏，
        /// 界面不能用 Left.pinch || Right.pinch 的上升沿（被那只手一直顶着永远不会再有上升沿），要用每只手各自的按下沿。</summary>
        public bool PinchDownL { get; private set; }
        public bool PinchDownR { get; private set; }
        public bool PinchDown => PinchDownL || PinchDownR;

        /// <summary>
        /// 11-16 用户：交互不要限定成“眼睛必须盯着”，眼动的识别范围有时不好 → 菜单这类够不着的东西改成“手指着就行”：
        /// 从头到指尖（捏着时是捏合点）连一条线，线碰到哪一项就是哪一项（像隔空用手指盖住它），再捏一下。
        /// 这里按优先级给出这一帧所有可用的指向：刚捏下去的那只手 → 另一只抬在眼前的手 → 最后才是视线（眼动 / 头的朝向）。
        /// 菜单逐条试，第一条碰到东西的算数——手指着哪里比眼睛看着哪里优先，眼睛不准也不影响。
        /// </summary>
        public void Pointers(System.Collections.Generic.List<Ray> into)
        {
            into.Clear();
            LastPointerHand = -1;
            if (!Active) return;
            if (ControllerMode)
            {
                int first = PinchDownR ? 1 : PinchDownL ? 0 : (AimRight.HasValue ? 1 : 0);
                for (int k = 0; k < 2; k++)
                {
                    int side = k == 0 ? first : 1 - first;
                    var aimR = side == 0 ? AimLeft : AimRight;
                    if (aimR.HasValue)
                    {
                        if (LastPointerHand < 0) LastPointerHand = side;
                        into.Add(aimR.Value);
                    }
                }
                if (into.Count == 0) into.Add(Gaze);
                return;
            }
            if (EyeTracked)
            {
                // 真机高精度眼动在线时，仅用眼睛注视线，彻底杜绝垂手射线抢焦点
                into.Add(Gaze);
                return;
            }
            into.Add(Gaze);
            int hFirst = PinchDownR ? 1 : PinchDownL ? 0 : Right.tracked ? 1 : 0;
            for (int k = 0; k < 2; k++)
            {
                int side = k == 0 ? hFirst : 1 - hFirst;
                if (BestRay(side, out var hr) && Vector3.Angle(hr.direction, cam.transform.forward) < 32f)
                {
                    if (LastPointerHand < 0) LastPointerHand = side;
                    into.Add(hr);
                }
            }
        }

        /// <summary>PICO 手柄轻触震动反馈（裸手模式自动空操作）。</summary>
        public void Haptic(int side, float amp = 0.22f, float dur = 0.035f)
        {
            if (!ControllerMode || !XRSettings.isDeviceActive) return;
            XRNode node = side == 0 ? XRNode.LeftHand : XRNode.RightHand;
            var dev = InputDevices.GetDeviceAtXRNode(node);
            if (dev.isValid && dev.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked)
                dev.SendHapticImpulse(0, Mathf.Clamp01(amp), Mathf.Max(0.01f, dur));
        }
        bool prevL, prevR;
        /// <summary>诊断：当前激活的输入设备（手 / 手柄）、本帧系统是否报捏合、指尖距离。</summary>
        public string Diag { get; private set; } = "";
        readonly float[] tipDist = { 9f, 9f }; readonly bool[] sysPinch = new bool[2];

        HandAimState aim;
        HandJointLocations locs = new() { jointLocations = new HandJointLocation[(int)HandJoint.JointMax] };
        EyeTrackingData eye = new() { eyeDatas = new PerEyeData[(int)PerEyeUsage.EyeCount] };
        bool eyeStarted, eyeTried;
        readonly bool[] pinch = new bool[2];
        Vector3 gazeDir;
        bool diagWasL, diagWasR; float diagT;

        void OnDisable()
        {
            if (eyeStarted) { var stop = new EyeTrackingStopInfo(); PXR_MotionTracking.StopEyeTracking(ref stop); eyeStarted = false; eyeTried = false; }
        }

        Vector3 World(Vector3 p) => origin ? origin.TransformPoint(p) : p;
        Quaternion WorldRot(Quaternion q) => origin ? origin.rotation * q : q;

        bool ReadHand(HandType type, int side, out HandState h)
        {
            h = default;
            if (!PXR_HandTracking.GetJointLocations(type, ref locs) || locs.isActive == 0 || locs.jointLocations == null) return false;
            const ulong need = (ulong)HandLocationStatus.PositionValid;
            // 11-06：只要求腕、拇指尖、食指尖有效（捏合时其余手指常被挡住、个别关节掉成无效，以前一掉整只手就丢、捏不上）
            bool Ok(HandJoint j) => ((ulong)locs.jointLocations[(int)j].locationStatus & need) != 0;
            bool all = Ok(HandJoint.JointWrist) && Ok(HandJoint.JointThumbTip) && Ok(HandJoint.JointIndexTip);
            Vector3 P(HandJoint j) => World(locs.jointLocations[(int)j].pose.Position.ToVector3());
            var wrist = P(HandJoint.JointWrist); var thumb = P(HandJoint.JointThumbTip);
            var tips = new[] { P(HandJoint.JointIndexTip), P(HandJoint.JointMiddleTip), P(HandJoint.JointRingTip), P(HandJoint.JointLittleTip) };
            var prox = new[] { P(HandJoint.JointIndexProximal), P(HandJoint.JointMiddleProximal), P(HandJoint.JointRingProximal), P(HandJoint.JointLittleProximal) };
            if (!all) return false;
            var sig = wrist + thumb * 2f + tips[0] * 3f;
            if ((sig - freezeSig[side]).sqrMagnitude < 1e-10f) frozenFor[side] += Time.unscaledDeltaTime; else { frozenFor[side] = 0f; freezeSig[side] = sig; }
            if (frozenFor[side] > FrozenAfter) return false;   // 冻住的旧数据：按丢失处理
            float low = float.MaxValue;
            for (int i = 0; i < (int)HandJoint.JointMax; i++)
            {
                var l = locs.jointLocations[i];
                low = Mathf.Min(low, World(l.pose.Position.ToVector3()).y - l.radius);
            }
            int ext = 0; float curlSum = 0f;
            for (int i = 0; i < 4; i++) curlSum += Vector3.Distance(tips[i], wrist) / Mathf.Max(1e-3f, Vector3.Distance(prox[i], wrist));
            for (int i = 0; i < 4; i++) if (Vector3.Distance(tips[i], wrist) / Mathf.Max(1e-3f, Vector3.Distance(prox[i], wrist)) > 1.45f) ext++;
            // 掌心法线：OpenXR 规定掌心关节的 −Y 指向掌心外侧（手掌朝下时 y≈−1）
            var pj = locs.jointLocations[(int)HandJoint.JointPalm].pose;
            var q = new Quaternion(pj.Orientation.x, pj.Orientation.y, -pj.Orientation.z, -pj.Orientation.w);
            float d = Vector3.Distance(thumb, tips[0]);
            bool aimOk = PXR_HandTracking.GetAimState(type, ref aim);
            bool sys = aimOk && ((ulong)aim.aimStatus & (ulong)(HandAimStatus.AimIndexPinching | HandAimStatus.AimRayTouched)) != 0;
            Ray? aimRay = null;
            if (aimOk && ((ulong)aim.aimStatus & (ulong)HandAimStatus.AimRayValid) != 0)
            {
                var ap = aim.aimRayPose;
                var ao = World(ap.Position.ToVector3());
                var aq = WorldRot(ap.Orientation.ToQuat());
                aimRay = new Ray(ao, (aq * Vector3.forward).normalized);
            }
            tipDist[side] = d; sysPinch[side] = sys;
            // 收紧自然捏合门槛并豁免真实贴合：sys==true 或 d<=2.2cm 时绝不因其余手指收拢而误杀
            float avgCurl = curlSum / 4f;
            float maxOther = 0f;
            for (int i = 1; i < 4; i++)
                maxOther = Mathf.Max(maxOther, Vector3.Distance(tips[i], wrist) / Mathf.Max(1e-3f, Vector3.Distance(prox[i], wrist)));
            bool tightFist = !sys && d > 0.022f && maxOther < 1.12f && avgCurl < 1.16f;
            bool start = (sys && d < 0.062f) || (d < PinchOn && !tightFist);
            bool was = pinch[side];
            bool keep = (sys && d < 0.065f) || (was && d < PinchOff);
            pinch[side] = was ? keep : start;
            // 持续捏着移动（如端盘/蓄力）：12s 内或近期有移动均保持捏合；静止超过 4s 再误判为闲置卷手
            var rawPp = (thumb + tips[0]) * 0.5f;
            if (pinch[side] && !was) { pinchT0[side] = Time.time; anchorP[side] = rawPp; anchorT[side] = Time.time; }
            if (pinch[side])
            {
                if ((rawPp - anchorP[side]).sqrMagnitude > 0.025f * 0.025f) { anchorP[side] = rawPp; anchorT[side] = Time.time; }
                if (Time.time - pinchT0[side] > StaleAfter && Time.time - anchorT[side] > 4.0f) { pinch[side] = false; stale[side] = true; }
            }
            // 仅在真正紧握成拳头且静止超过 0.75s 时才松开捏合
            if (pinch[side] && was && tightFist && Time.time - anchorT[side] > 0.75f) { pinch[side] = false; stale[side] = true; }
            if (stale[side]) { if (d > PinchOff) stale[side] = false; else pinch[side] = false; }

            // 速度自适应 1-Euro 滤波平滑指尖、捏点与 AimRay（慢速瞄准稳如磐石，快速挥手零滞后）
            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
            Vector3 smoothPp = rawPp, smoothTip = tips[0];
            float alpha = 1f;
            if (!filtInit[side])
            {
                filtInit[side] = true;
                filtPinch[side] = rawPp;
                filtTip[side] = tips[0];
            }
            else
            {
                float vel = Vector3.Distance(rawPp, filtPinch[side]) / dt;
                float tau = Mathf.Lerp(0.055f, 0.012f, Mathf.InverseLerp(0.02f, 0.35f, vel));
                alpha = 1f - Mathf.Exp(-dt / tau);
                filtPinch[side] = Vector3.Lerp(filtPinch[side], rawPp, alpha);
                filtTip[side] = Vector3.Lerp(filtTip[side], tips[0], alpha);
                smoothPp = filtPinch[side];
                smoothTip = filtTip[side];
            }

            if (aimRay.HasValue)
            {
                var r0 = aimRay.Value;
                if (!aimFiltInit[side])
                {
                    aimFiltInit[side] = true;
                    filtAimOrig[side] = r0.origin;
                    filtAimDir[side] = r0.direction;
                }
                else
                {
                    filtAimOrig[side] = Vector3.Lerp(filtAimOrig[side], r0.origin, alpha);
                    filtAimDir[side] = Vector3.Slerp(filtAimDir[side], r0.direction, alpha).normalized;
                }
                aimRay = new Ray(filtAimOrig[side], filtAimDir[side]);
            }
            else
            {
                aimFiltInit[side] = false;
            }
            if (side == 0) { AimLeft = aimRay; if (aimRay.HasValue) lastAimL = aimRay; }
            else { AimRight = aimRay; if (aimRay.HasValue) lastAimR = aimRay; }

            h = new HandState
            {
                tracked = true, pinch = pinch[side], pinchPoint = smoothPp, indexTip = smoothTip,
                palm = (wrist + prox[0] + prox[1] + prox[3]) * 0.25f, palmNormal = WorldRot(q) * Vector3.down,
                extended = ext, lowY = low, curl = avgCurl,
            };
            return true;
        }

        bool ReadController(XRNode node, int side, out HandState h)
        {
            h = default;
            var dev = InputDevices.GetDeviceAtXRNode(node);
            if (!dev.isValid) return false;
            if (!dev.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked) return false;
            if (!dev.TryGetFeatureValue(CommonUsages.devicePosition, out var devPos)) return false;
            dev.TryGetFeatureValue(CommonUsages.deviceRotation, out var devRot);
            dev.TryGetFeatureValue(CommonUsages.trigger, out float trigVal);
            dev.TryGetFeatureValue(CommonUsages.primaryButton, out bool priBtn);

            Vector3 pos = World(devPos);
            Quaternion rot = WorldRot(devRot);
            // 人体工学俯仰角：手柄指向前略向下 22°，握持指向沙盘与控制台时手腕处于零疲劳自然姿态
            Vector3 rawDir = (rot * Quaternion.Euler(22f, 0f, 0f) * Vector3.forward).normalized;
            Vector3 rawOrig = pos + rawDir * 0.035f;

            float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
            Vector3 smOrig = rawOrig, smDir = rawDir;
            if (!ctrlAimInit[side])
            {
                ctrlAimInit[side] = true;
                ctrlAimOrig[side] = rawOrig;
                ctrlAimDir[side] = rawDir;
            }
            else
            {
                float angVel = Vector3.Angle(ctrlAimDir[side], rawDir) / dt;
                float tau = Mathf.Lerp(0.048f, 0.010f, Mathf.InverseLerp(8f, 90f, angVel));
                float a = 1f - Mathf.Exp(-dt / tau);
                ctrlAimOrig[side] = Vector3.Lerp(ctrlAimOrig[side], rawOrig, a);
                ctrlAimDir[side] = Vector3.Slerp(ctrlAimDir[side], rawDir, a).normalized;
                smOrig = ctrlAimOrig[side];
                smDir = ctrlAimDir[side];
            }

            var aimRay = new Ray(smOrig, smDir);
            if (side == 0) { AimLeft = aimRay; lastAimL = aimRay; }
            else { AimRight = aimRay; lastAimR = aimRay; }

            bool trig = ctrlTrig[side] ? (trigVal > 0.35f || priBtn) : (trigVal > 0.55f || priBtn);
            ctrlTrig[side] = trig;
            tipDist[side] = trig ? 0.005f : 0.08f;
            sysPinch[side] = trig;
            frozenFor[side] = 0f;

            h = new HandState
            {
                tracked = true,
                pinch = trig,
                pinchPoint = smOrig,
                indexTip = smOrig,
                palm = pos,
                palmNormal = rot * Vector3.down,
                extended = 4,
                lowY = pos.y - 0.04f,
                curl = 1.8f,
            };
            return true;
        }

        bool ReadEye(out Ray ray)
        {
            ray = default;
            if (!eyeTried)
            {
                eyeTried = true;
                var start = new EyeTrackingStartInfo { needCalibration = 1, mode = EyeTrackingMode.PXR_ETM_BOTH };
                eyeStarted = PXR_MotionTracking.StartEyeTracking(ref start) == 0;
            }
            if (!eyeStarted) { LastEyeAngleDeg = 0f; LastEyePosDelta = 0f; return false; }

            bool isTracking = false;
            if (PXR_MotionTracking.GetEyeTrackingState(ref isTracking, ref eyeState) != 0 || !isTracking)
            {
                LastEyeAngleDeg = 0f; LastEyePosDelta = 0f;
                return false;
            }

            if (eye.eyeDatas == null || eye.eyeDatas.Length != (int)PerEyeUsage.EyeCount)
                eye.eyeDatas = new PerEyeData[(int)PerEyeUsage.EyeCount];
            for (int i = 0; i < eye.eyeDatas.Length; i++)
                eye.eyeDatas[i].SetVersion(PXR_MotionTracking.PXR_EYE_TRACKING_API_VERSION);

            var info = new EyeTrackingDataGetInfo { displayTime = 0, flags = EyeTrackingDataGetFlags.PXR_EYE_POSITION | EyeTrackingDataGetFlags.PXR_EYE_ORIENTATION };
            if (PXR_MotionTracking.GetEyeTrackingData(ref info, ref eye) != 0 || eye.eyeDatas == null)
            {
                LastEyeAngleDeg = 0f; LastEyePosDelta = 0f;
                return false;
            }
            var cmb = eye.eyeDatas[(int)PerEyeUsage.Combined];
            if (cmb.isPoseValid == 0 || (cmb.isOpennessValid != 0 && cmb.openness < 0.2f))
            {
                LastEyeAngleDeg = 0f; LastEyePosDelta = 0f;
                return false;
            }

            var o = new Vector3(cmb.pose.position.x, cmb.pose.position.y, -cmb.pose.position.z);
            var q = new Quaternion(cmb.pose.orientation.x, cmb.pose.orientation.y, -cmb.pose.orientation.z, -cmb.pose.orientation.w);
            Vector3 rawWorldPos = World(o);
            LastEyePosDelta = Vector3.Distance(rawWorldPos, cam.transform.position);

            // 坐标系自适应校验：标准 PICO XR 在 TrackingSpace（WorldRot），若固件返回 HeadSpace 则自动补偿头旋转
            Vector3 dirWorld = (WorldRot(q) * Vector3.forward).normalized;
            float angWorld = Vector3.Angle(dirWorld, cam.transform.forward);
            Vector3 dirHead = (cam.transform.rotation * q * Vector3.forward).normalized;
            float angHead = Vector3.Angle(dirHead, cam.transform.forward);
            Vector3 finalDir = (angWorld > 48f && angHead < 32f) ? dirHead : dirWorld;
            float finalAng = Vector3.Angle(finalDir, cam.transform.forward);
            LastEyeAngleDeg = finalAng;
            if (finalAng > 52f) return false;

            // 与 PXR_EyeGazeCursorDriver 一致使用主相机位置作射线起点，杜绝近距 0.5m 控制台视差偏移
            ray = new Ray(cam.transform.position, finalDir);
            return true;
        }

        void Update()
        {
            if (!Active) { Left = Right = default; PinchDownL = PinchDownR = MenuButtonDown = false; ControllerMode = false; return; }
            if (Sim && !XRSettings.isDeviceActive) { SimUpdate(); return; }
            var t = cam.transform;
            var dev = PXR_HandTracking.GetActiveInputDevice();
            float now = Time.time;

            bool handsDev = dev == ActiveInputDevice.HandTrackingActive;
            bool gotCtrlL = false, gotCtrlR = false;
            HandState cl = default, cr = default;
            if (!handsDev)
            {
                gotCtrlL = ReadController(XRNode.LeftHand, 0, out cl);
                gotCtrlR = ReadController(XRNode.RightHand, 1, out cr);
            }
            ControllerMode = dev == ActiveInputDevice.ControllerActive || (!handsDev && (gotCtrlL || gotCtrlR));

            if (ControllerMode)
            {
                filtInit[0] = filtInit[1] = aimFiltInit[0] = aimFiltInit[1] = false;
                pinch[0] = pinch[1] = false; stale[0] = stale[1] = false;
                if (gotCtrlL) { Left = lastL = cl; lostT[0] = now; }
                else if (now - lostT[0] < LostGrace) { Left = lastL; AimLeft = lastAimL; }
                else { Left = default; AimLeft = null; ctrlTrig[0] = false; ctrlAimInit[0] = false; }

                if (gotCtrlR) { Right = lastR = cr; lostT[1] = now; }
                else if (now - lostT[1] < LostGrace) { Right = lastR; AimRight = lastAimR; }
                else { Right = default; AimRight = null; ctrlTrig[1] = false; ctrlAimInit[1] = false; }

                bool menuNow = false;
                var lDev = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                var rDev = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
                if (lDev.isValid && lDev.TryGetFeatureValue(CommonUsages.menuButton, out bool ml) && ml) menuNow = true;
                if (rDev.isValid && rDev.TryGetFeatureValue(CommonUsages.menuButton, out bool mrBtn) && mrBtn) menuNow = true;
                MenuButtonDown = menuNow && !prevMenuBtn;
                prevMenuBtn = menuNow;
            }
            else
            {
                ctrlTrig[0] = ctrlTrig[1] = false;
                ctrlAimInit[0] = ctrlAimInit[1] = false;
                prevMenuBtn = false; MenuButtonDown = false;

                if (handsDev && ReadHand(HandType.HandLeft, 0, out var nl)) { Left = lastL = nl; lostT[0] = now; }
                else if (now - lostT[0] < LostGrace) { Left = lastL; AimLeft = lastAimL; }              // 丢一两帧：保持上一帧与 AimRay（不断捏）
                else { Left = default; pinch[0] = false; AimLeft = null; filtInit[0] = aimFiltInit[0] = false; }

                if (handsDev && ReadHand(HandType.HandRight, 1, out var nr)) { Right = lastR = nr; lostT[1] = now; }
                else if (now - lostT[1] < LostGrace) { Right = lastR; AimRight = lastAimR; }
                else { Right = default; pinch[1] = false; AimRight = null; filtInit[1] = aimFiltInit[1] = false; }
            }

            PinchDownL = Left.pinch && !prevL; PinchDownR = Right.pinch && !prevR;
            prevL = Left.pinch; prevR = Right.pinch;
            if (!Left.tracked) AimLeft = null;
            if (!Right.tracked) AimRight = null;
            RecordHandHistory(0, Left, AimLeft);
            RecordHandHistory(1, Right, AimRight);

            EyeTracked = ReadEye(out var e);
            var target = EyeTracked ? e : new Ray(t.position, t.forward);
            float dtEye = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
            if (!gazeFiltInit || gazeDir == Vector3.zero)
            {
                gazeFiltInit = true;
                gazeDir = target.direction;
            }
            else
            {
                float angDeg = Vector3.Angle(gazeDir, target.direction);
                float angVel = angDeg / dtEye;
                if (!EyeTracked || angDeg >= 0.55f)
                {
                    float tau = Mathf.Lerp(0.085f, 0.015f, Mathf.InverseLerp(12f, 75f, angVel));
                    float k = 1f - Mathf.Exp(-dtEye / tau);
                    gazeDir = Vector3.Slerp(gazeDir, target.direction, k).normalized;
                }
            }
            Gaze = new Ray(target.origin, gazeDir.normalized);
            PushGazeSample(now, Gaze);

            Diag = $"dev={dev} ctrl={ControllerMode} extL={Left.extended} extR={Right.extended} L={(Left.tracked ? (Left.pinch ? "PINCH" : "open") : "lost")} d={tipDist[0] * 100:0.0}cm sys={sysPinch[0]} R={(Right.tracked ? (Right.pinch ? "PINCH" : "open") : "lost")} d={tipDist[1] * 100:0.0}cm sys={sysPinch[1]} eye={EyeTracked} eyeAng={LastEyeAngleDeg:0.0}deg eyePosD={LastEyePosDelta * 100:0.0}cm frozenL={FrozenL} frozenR={FrozenR} aimL={(AimLeft.HasValue ? 1 : 0)} aimR={(AimRight.HasValue ? 1 : 0)}";
            if (Left.pinch != diagWasL || Right.pinch != diagWasR) { Debug.Log("[WT-IN] pinch-change " + Diag); diagWasL = Left.pinch; diagWasR = Right.pinch; }
            if (now - diagT > 3f) { diagT = now; Debug.Log("[WT-IN] status " + Diag); }
        }
    }
}
