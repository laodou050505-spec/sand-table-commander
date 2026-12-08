using UnityEngine;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 手指上的捏合提示圈（11-09 别人试玩：捏了没反应，不知道是没捏对还是没对准）。
    /// 每只手在拇指和食指之间浮一个小圈：手张开时是淡淡的大圈，两指靠近时缩小变亮，捏住时变成实心金点；
    /// 手够着了可以拿的令牌时圈变金色（= 现在捏就能拿起来）。
    /// 圈画在捏合点往眼睛方向 3 cm 处——在手指前面，不会被手部遮挡（HandOccluder）吞掉。
    /// 手伸远了（虚拟指尖被往前推，见 WarGame.VirtualTip）：推出去的位置再画一个同样的小圈，和手指之间连一根淡线——
    /// 玩家看得到“我现在够到的是那里”。
    /// </summary>
    public class FingerCue : MonoBehaviour
    {
        public MRInput mr;
        public Material mat;
        const int Seg = 28;
        readonly LineRenderer[] rings = new LineRenderer[2], far = new LineRenderer[2], links = new LineRenderer[2];
        LineRenderer aimBeam, aimDot, aimCore;
        MaterialPropertyBlock mpb;
        static readonly int ColorId = Shader.PropertyToID("_BaseColor"), MapId = Shader.PropertyToID("_BaseMap");
        static readonly Color Bone = new(0.95f, 0.92f, 0.84f), Gold = new(1f, 0.82f, 0.32f), Ice = new(0.78f, 0.90f, 1.0f);

        void Build()
        {
            mpb = new MaterialPropertyBlock();
            LineRenderer Make(string n, bool loop, int count)
            {
                var l = new GameObject(n).AddComponent<LineRenderer>(); l.transform.SetParent(transform, false);
                l.sharedMaterial = mat; l.useWorldSpace = true; l.loop = loop; l.positionCount = count; l.numCapVertices = 0;
                l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; l.receiveShadows = false; l.enabled = false;
                return l;
            }
            for (int i = 0; i < 2; i++) { rings[i] = Make("FingerRing" + i, true, Seg); far[i] = Make("ReachRing" + i, true, Seg); links[i] = Make("ReachLink" + i, false, 2); }
            aimBeam = Make("AimBeam", false, 2);
            aimDot = Make("AimDot", true, Seg);
            aimCore = Make("AimCore", true, Seg);
        }

        /// <param name="active">布阵 / 交战 / 战役地图，没暂停、没在抓沙盘</param>
        /// <param name="reachHand">哪只手够着了令牌或正指向目标（0 左 1 右 −1 没有）</param>
        /// <param name="aimTarget">隔空指向的目标世界位置（战役地图落点 / 卡片 / 远处旗牌），非空时画一条极细的金色指引线</param>
        /// <param name="aimHand">发出指向线的那只手（0 左 1 右 −1 自动选可见右手优先）</param>
        public void Tick(bool active, int reachHand, WarGame game, Vector3? aimTarget = null, int aimHand = -1, bool aimLocked = true)
        {
            if (mpb == null) Build();
            var eye = mr && mr.Active ? mr.cam.transform : null;
            bool ctrlMode = mr && mr.ControllerMode;
            Vector3[] centers = new Vector3[2];
            bool[] visible = new bool[2];
            for (int i = 0; i < 2; i++)
            {
                var l = rings[i];
                var h = i == 0 ? mr.Left : mr.Right;
                bool on = active && eye && !ctrlMode && h.tracked;
                Vector3 to = default;
                if (on)
                {
                    to = h.pinchPoint - eye.position;
                    on = to.sqrMagnitude > 0.01f && Vector3.Angle(to, eye.forward) < 55f;   // 手不在眼前（搁在腿上）不画
                }
                if (!on) { if (l.enabled) l.enabled = false; far[i].enabled = links[i].enabled = false; continue; }
                visible[i] = true;
                float gap = mr.TipGap(i);
                float k = Mathf.InverseLerp(0.065f, 0.022f, gap);   // 0 = 张开，1 = 即将触发捏合
                bool reach = reachHand == i;
                float rad = h.pinch ? 0.0028f : Mathf.Lerp(0.0095f, 0.0045f, k);
                float width = h.pinch ? 0.0056f : Mathf.Lerp(0.0011f, 0.0018f, k);   // 捏住：线宽 = 直径 → 实心点
                var c = h.pinch || reach ? Gold : Bone;
                float a = h.pinch ? 1f : reach ? 0.95f : Mathf.Lerp(0.28f, 0.75f, k);
                var center = h.pinchPoint - to.normalized * 0.03f;
                centers[i] = center;
                Circle(l, center, eye, rad, width, new Color(c.r, c.g, c.b, a));
                // 推出去的虚拟指尖：远处同样画一个圈（离得远，半径按距离放大，看上去一样大），中间一根淡线
                float ext = 0f;
                var vp = game && game.Now != WarGame.Phase.Camp ? game.VirtualTip(h.pinchPoint, out ext) : h.pinchPoint;
                bool show = ext > 0.03f && !aimTarget.HasValue;
                if (show)
                {
                    float s = Vector3.Distance(eye.position, vp) / Mathf.Max(0.1f, to.magnitude);
                    Circle(far[i], vp, eye, rad * s, width * s, new Color(c.r, c.g, c.b, Mathf.Max(a, 0.6f)));
                    var lk = links[i]; lk.SetPosition(0, center); lk.SetPosition(1, vp); lk.widthMultiplier = 0.0008f;
                    lk.GetPropertyBlock(mpb); mpb.SetTexture(MapId, Texture2D.whiteTexture); mpb.SetColor(ColorId, new Color(c.r, c.g, c.b, 0.35f)); lk.SetPropertyBlock(mpb);
                    if (!lk.enabled) lk.enabled = true;
                }
                else { far[i].enabled = false; links[i].enabled = false; }
            }

            // 手柄模式显示精致细金指向线；裸手模式彻底关闭手部激光棍，仅绘制贴面光标点（锁中目标鎏金双环 / 自由扫描珍珠白柔光点）
            bool showBeam = false;
            if (ctrlMode && active && eye && aimTarget.HasValue)
            {
                Ray? ctrlRay = aimHand == 0 ? mr.AimLeft : (aimHand == 1 ? mr.AimRight : (mr.AimRight ?? mr.AimLeft));
                if (ctrlRay.HasValue && (aimTarget.Value - ctrlRay.Value.origin).sqrMagnitude > 0.002f)
                {
                    showBeam = true;
                    aimBeam.SetPosition(0, ctrlRay.Value.origin);
                    aimBeam.SetPosition(1, aimTarget.Value);
                    aimBeam.widthMultiplier = 0.0018f;
                    var bc = aimLocked ? Gold : Bone;
                    aimBeam.startColor = new Color(bc.r, bc.g, bc.b, 0.35f);
                    aimBeam.endColor = new Color(bc.r, bc.g, bc.b, aimLocked ? 0.92f : 0.62f);
                    aimBeam.GetPropertyBlock(mpb);
                    mpb.SetTexture(MapId, Texture2D.whiteTexture);
                    mpb.SetColor(ColorId, new Color(bc.r, bc.g, bc.b, aimLocked ? 0.85f : 0.55f));
                    aimBeam.SetPropertyBlock(mpb);
                    if (!aimBeam.enabled) aimBeam.enabled = true;
                }
            }
            if (!showBeam && aimBeam && aimBeam.enabled) aimBeam.enabled = false;

            if (active && eye && aimTarget.HasValue)
            {
                var p1 = aimTarget.Value;
                bool pinchingNow = aimHand >= 0 ? (aimHand == 0 ? mr.Left.pinch : mr.Right.pinch) : (mr.Left.pinch || mr.Right.pinch);
                float s = Vector3.Distance(eye.position, p1) / 0.6f;
                float clampedS = Mathf.Clamp(s, 0.65f, 2.2f);
                var dotPos = p1 - (p1 - eye.position).normalized * 0.01f;
                if (aimLocked)
                {
                    float dotRad = (pinchingNow ? 0.0062f : 0.0092f) * clampedS;
                    float dotWidth = (pinchingNow ? 0.0026f : 0.0021f) * clampedS;
                    Circle(aimDot, dotPos, eye, dotRad, dotWidth, new Color(Gold.r, Gold.g, Gold.b, pinchingNow ? 0.96f : 0.78f));
                    Circle(aimCore, dotPos, eye, (pinchingNow ? 0.0020f : 0.0025f) * clampedS, (pinchingNow ? 0.0038f : 0.0030f) * clampedS, new Color(Gold.r, Gold.g, Gold.b, pinchingNow ? 1f : 0.88f));
                }
                else
                {
                    // 常驻自由瞄准柔光小圆点：100% 反馈真实落点方位，彻底消灭盲瞄
                    float dotRad = 0.0058f * clampedS;
                    float dotWidth = 0.0015f * clampedS;
                    Circle(aimDot, dotPos, eye, dotRad, dotWidth, new Color(Bone.r, Bone.g, Bone.b, pinchingNow ? 0.72f : 0.50f));
                    Circle(aimCore, dotPos, eye, 0.0018f * clampedS, 0.0026f * clampedS, new Color(Bone.r, Bone.g, Bone.b, pinchingNow ? 0.85f : 0.62f));
                }
            }
            else
            {
                if (aimDot && aimDot.enabled) aimDot.enabled = false;
                if (aimCore && aimCore.enabled) aimCore.enabled = false;
            }
        }

        void Circle(LineRenderer l, Vector3 center, Transform eye, float rad, float width, Color col)
        {
            var rot = Quaternion.LookRotation((center - eye.position).normalized, Vector3.up);
            for (int j = 0; j < Seg; j++)
            {
                float ang = Mathf.PI * 2f * j / Seg;
                l.SetPosition(j, center + rot * new Vector3(Mathf.Cos(ang) * rad, Mathf.Sin(ang) * rad, 0f));
            }
            l.widthMultiplier = width;
            l.GetPropertyBlock(mpb); mpb.SetTexture(MapId, Texture2D.whiteTexture); mpb.SetColor(ColorId, col); l.SetPropertyBlock(mpb);
            if (!l.enabled) l.enabled = true;
        }
    }
}
