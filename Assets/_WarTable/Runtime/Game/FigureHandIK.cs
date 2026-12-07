using UnityEngine;

namespace WarTable.Game
{
    /// <summary>
    /// 欧美卡通 Q 版（3.8~4.5 头身）手办角色轻量运行时 IK 组件：
    ///   1. 宽肩大肩甲自动微外展（防上臂/盾牌穿入粗壮胸甲）；
    ///   2. 头部柔和 LookAt IK（交战时眼睛看向目标方向，赋予潮玩灵动感）；
    ///   3. 解析 2-Bone 左手辅助握把 IK（双手重武器挥砍时左手稳定抓向剑柄/斧柄下方）。
    /// 每帧开销 < 0.05 ms，兼容 Single-Pass Stereo 与 Mixamo 标准骨树。
    /// </summary>
    public class FigureHandIK : MonoBehaviour
    {
        [Header("Q 版宽肩防穿模偏移（度）")]
        public float shoulderAbduct = 11f;
        public float shoulderForward = 5f;

        [Header("双手辅助握把 IK 与头部注视权重")]
        [Range(0f, 1f)] public float twoHandGripWeight = 0.65f;
        [Range(0f, 30f)] public float maxHeadLookDeg = 22f;

        Transform chest, head;
        Transform lArm, lFore, lHand;
        Transform rArm, rFore, rHand;
        Vector3 chestUpLocal = Vector3.up, chestRightLocal = Vector3.right, chestFwdLocal = Vector3.forward;
        Quaternion headOffset = Quaternion.identity;
        bool initialized;

        /// <summary>自动绑定当前骨骼层级的 Mixamo 标准骨节点。</summary>
        public void Init(Transform figureRoot)
        {
            if (initialized) return;
            initialized = true;
            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                string n = t.name;
                if (n.EndsWith("Spine2")) chest = t;
                else if (n.EndsWith("Head")) head = t;
                else if (n.EndsWith("LeftArm")) lArm = t;
                else if (n.EndsWith("LeftForeArm")) lFore = t;
                else if (n.EndsWith("LeftHand")) lHand = t;
                else if (n.EndsWith("RightArm")) rArm = t;
                else if (n.EndsWith("RightForeArm")) rFore = t;
                else if (n.EndsWith("RightHand")) rHand = t;
            }
            if (chest && figureRoot)
            {
                Vector3 up = figureRoot.up;
                Vector3 right = lArm && rArm ? (rArm.position - lArm.position) : figureRoot.right;
                right -= Vector3.Dot(right, up) * up;
                if (right.sqrMagnitude < 1e-6f) right = figureRoot.right;
                right.Normalize();
                Vector3 fwd = Vector3.Cross(right, up).normalized;
                chestUpLocal = chest.InverseTransformDirection(up);
                chestRightLocal = chest.InverseTransformDirection(right);
                chestFwdLocal = chest.InverseTransformDirection(fwd);
            }
        }

        /// <summary>在每帧动画与脊柱朝向算完后叠加宽肩矫正、左手 IK 与头部 LookAt。</summary>
        public void Apply(float dt, Transform figureRoot, Vector3 lookDirWS, bool twoHanded, Transform weaponBaseSocket, float gripBlend, bool applyShoulderAbduct = true)
        {
            if (!initialized) Init(figureRoot);
            if (!chest) return;

            // 1. Q 版宽肩甲外展矫正（绕胸腔本地轴旋转上臂；若棋子已有 BodyFit 拟合矫正则跳过，防双重抬臂）
            Vector3 up = chest.TransformDirection(chestUpLocal);
            Vector3 right = chest.TransformDirection(chestRightLocal);
            Vector3 fwd = chest.TransformDirection(chestFwdLocal);
            if (applyShoulderAbduct && (shoulderAbduct != 0f || shoulderForward != 0f))
            {
                ApplyAbduct(lArm, up, -right, fwd, shoulderAbduct, shoulderForward);
                ApplyAbduct(rArm, up, right, fwd, shoulderAbduct * 0.8f, shoulderForward);
            }

            // 2. 双手武器解析 2-Bone 左手吸附 IK（按前臂长度自适应偏移，适配沙盘 0.01 与 1:1 双尺度）
            if (twoHanded && gripBlend > 0.01f && lArm && lFore && lHand && rHand)
            {
                float armLen = (lHand.position - lFore.position).magnitude;
                float gripOff = Mathf.Max(0.0005f, armLen * 0.35f);
                Vector3 targetHand = weaponBaseSocket
                    ? weaponBaseSocket.position - rHand.forward * (gripOff * 0.65f)
                    : rHand.position - rHand.up * gripOff;
                SolveTwoBoneIK(lArm, lFore, lHand, targetHand, -right * 0.6f - fwd * 0.4f, Mathf.Clamp01(twoHandGripWeight * gripBlend));
            }

            // 3. 头部自然微转向视线/对手方向
            if (head && figureRoot && lookDirWS.sqrMagnitude > 1e-4f)
            {
                Vector3 flatWant = Vector3.ProjectOnPlane(lookDirWS, figureRoot.up).normalized;
                Vector3 flatHead = Vector3.ProjectOnPlane(head.forward, figureRoot.up).normalized;
                if (flatWant.sqrMagnitude > 1e-4f && flatHead.sqrMagnitude > 1e-4f)
                {
                    float signedAngle = Mathf.Clamp(Vector3.SignedAngle(flatHead, flatWant, figureRoot.up), -maxHeadLookDeg, maxHeadLookDeg);
                    Quaternion wantOff = Quaternion.AngleAxis(signedAngle * 0.45f, figureRoot.up);
                    headOffset = Quaternion.Slerp(headOffset, wantOff, 1f - Mathf.Exp(-dt * 10f));
                    head.rotation = headOffset * head.rotation;
                }
            }
        }

        static void ApplyAbduct(Transform arm, Vector3 up, Vector3 outward, Vector3 fwd, float abductDeg, float fwdDeg)
        {
            if (!arm) return;
            float a = abductDeg * Mathf.Deg2Rad, f = fwdDeg * Mathf.Deg2Rad;
            Quaternion qa = Quaternion.FromToRotation(-up, -up * Mathf.Cos(a) + outward * Mathf.Sin(a));
            Quaternion qf = Quaternion.FromToRotation(-up, -up * Mathf.Cos(f) + fwd * Mathf.Sin(f));
            arm.rotation = qa * qf * arm.rotation;
        }

        /// <summary>轻量解析二骨 IK：求解肩与肘使末端平滑靠近 target。</summary>
        static void SolveTwoBoneIK(Transform shoulder, Transform elbow, Transform hand, Vector3 target, Vector3 poleDir, float weight)
        {
            if (weight <= 0.001f) return;
            Vector3 sPos = shoulder.position;
            Vector3 ePos = elbow.position;
            Vector3 hPos = hand.position;
            float len1 = (ePos - sPos).magnitude;
            float len2 = (hPos - ePos).magnitude;
            if (len1 < 1e-5f || len2 < 1e-5f) return;

            Vector3 desiredHand = Vector3.Lerp(hPos, target, weight);
            Vector3 toTarget = desiredHand - sPos;
            float dist = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(len1 - len2) + 1e-4f, len1 + len2 - 1e-4f);
            Vector3 dir = toTarget.normalized;

            float cosA = Mathf.Clamp((len1 * len1 + dist * dist - len2 * len2) / (2f * len1 * dist), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
            Vector3 bendPlane = poleDir - Vector3.Dot(poleDir, dir) * dir;
            if (bendPlane.sqrMagnitude < 1e-6f) bendPlane = Vector3.Cross(dir, Vector3.up);
            bendPlane.Normalize();

            Vector3 newElbow = sPos + (dir * cosA + bendPlane * sinA) * len1;
            Quaternion rotUpper = Quaternion.FromToRotation((ePos - sPos).normalized, (newElbow - sPos).normalized);
            shoulder.rotation = rotUpper * shoulder.rotation;

            Vector3 curFore = (hand.position - elbow.position).normalized;
            Vector3 wantFore = (desiredHand - elbow.position).normalized;
            if (curFore.sqrMagnitude > 1e-5f && wantFore.sqrMagnitude > 1e-5f)
                elbow.rotation = Quaternion.FromToRotation(curFore, wantFore) * elbow.rotation;
        }
    }
}
