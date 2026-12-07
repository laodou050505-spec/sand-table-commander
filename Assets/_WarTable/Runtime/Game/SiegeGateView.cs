using UnityEngine;

namespace WarTable.Game
{
    /// <summary>
    /// 攻城大城门视图控制组件：驱动受击震颤、木屑铁花、3D 门顶血条与破门轰塌碎木废墟。
    /// </summary>
    public class SiegeGateView : MonoBehaviour
    {
        public Transform leftDoor, rightDoor;
        public GameObject intactGroup, rubbleGroup;
        public Transform hpBarRoot, hpBarFill;
        public Renderer hpFillRenderer;
        public ParticleSystem hitSparks, shatterBurst;

        public Vector3 leftRestPos, rightRestPos;
        public Quaternion leftRestRot = Quaternion.identity, rightRestRot = Quaternion.identity;

        bool broken;
        float shakeTimer;
        float fallTimer = -1f;
        float fillBaseScaleX = 1f;
        MaterialPropertyBlock hpMpb;

        void Awake()
        {
            if (hpBarFill) fillBaseScaleX = hpBarFill.localScale.x;
        }

        /// <summary>重开战局或拍照收尾时恢复大城门完好闭合状态。</summary>
        public void ResetGate()
        {
            broken = false;
            shakeTimer = 0f;
            fallTimer = -1f;
            if (intactGroup) intactGroup.SetActive(true);
            if (rubbleGroup) rubbleGroup.SetActive(false);
            if (leftDoor) { leftDoor.localPosition = leftRestPos; leftDoor.localRotation = leftRestRot; leftDoor.gameObject.SetActive(true); }
            if (rightDoor) { rightDoor.localPosition = rightRestPos; rightDoor.localRotation = rightRestRot; rightDoor.gameObject.SetActive(true); }
            if (hpBarRoot) hpBarRoot.gameObject.SetActive(false);
            UpdateHpVisual(1f);
        }

        /// <summary>响应模拟层 GateHitEvent：刷新门顶血条、触发震颤与火花，并在击破时崩塌。</summary>
        public void OnGateHit(double hp, double maxHp, bool brokenNow, Vector3 localHitPos)
        {
            float ratio = maxHp > 0 ? Mathf.Clamp01((float)(hp / maxHp)) : 0f;
            UpdateHpVisual(ratio);
            if (hpBarRoot) hpBarRoot.gameObject.SetActive(!brokenNow && ratio < 0.999f);

            shakeTimer = 0.22f;
            if (hitSparks)
            {
                hitSparks.transform.localPosition = localHitPos;
                hitSparks.Play();
            }

            if (brokenNow && !broken)
            {
                broken = true;
                fallTimer = 0f;
                if (hpBarRoot) hpBarRoot.gameObject.SetActive(false);
                if (rubbleGroup) rubbleGroup.SetActive(true);
                if (shatterBurst)
                {
                    shatterBurst.transform.localPosition = localHitPos;
                    shatterBurst.Play();
                }
            }
        }

        /// <summary>无头静态截图工具直设状态：跳过动画过程直接定格完好/半血/轰塌碎木瞬间。</summary>
        public void SetInstantState(double hp, double maxHp, bool brokenNow)
        {
            ResetGate();
            float ratio = maxHp > 0 ? Mathf.Clamp01((float)(hp / maxHp)) : 0f;
            UpdateHpVisual(ratio);
            if (brokenNow)
            {
                broken = true;
                fallTimer = 1f;
                if (intactGroup) intactGroup.SetActive(false);
                if (rubbleGroup) rubbleGroup.SetActive(true);
                if (leftDoor)
                {
                    leftDoor.localRotation = leftRestRot * Quaternion.Euler(82f, -40f, 12f);
                    leftDoor.localPosition = leftRestPos + new Vector3(-0.008f, -0.005f, -0.018f);
                }
                if (rightDoor)
                {
                    rightDoor.localRotation = rightRestRot * Quaternion.Euler(82f, 40f, -12f);
                    rightDoor.localPosition = rightRestPos + new Vector3(0.008f, -0.005f, -0.018f);
                }
                if (hpBarRoot) hpBarRoot.gameObject.SetActive(false);
            }
            else if (ratio < 0.999f)
            {
                if (hpBarRoot) hpBarRoot.gameObject.SetActive(true);
            }
        }

        void UpdateHpVisual(float ratio)
        {
            if (!hpBarFill) return;
            if (fillBaseScaleX <= 1e-6f) fillBaseScaleX = hpBarFill.localScale.x;
            float sx = Mathf.Max(0.0001f, fillBaseScaleX * ratio);
            var s = hpBarFill.localScale;
            hpBarFill.localScale = new Vector3(sx, s.y, s.z);
            var lp = hpBarFill.localPosition;
            hpBarFill.localPosition = new Vector3(-(fillBaseScaleX - sx) * 0.5f, lp.y, lp.z);

            if (hpFillRenderer)
            {
                hpMpb ??= new MaterialPropertyBlock();
                hpFillRenderer.GetPropertyBlock(hpMpb);
                Color col = ratio > 0.5f
                    ? Color.Lerp(new Color(0.95f, 0.78f, 0.16f), new Color(0.28f, 0.85f, 0.34f), (ratio - 0.5f) * 2f)
                    : Color.Lerp(new Color(0.92f, 0.22f, 0.18f), new Color(0.95f, 0.78f, 0.16f), ratio * 2f);
                hpMpb.SetColor("_BaseColor", col);
                hpFillRenderer.SetPropertyBlock(hpMpb);
            }
        }

        void Update()
        {
            if (!broken)
            {
                if (shakeTimer > 0f)
                {
                    shakeTimer = Mathf.Max(0f, shakeTimer - Time.deltaTime);
                    float amp = (shakeTimer / 0.22f) * 3.2f;
                    float j = Mathf.Sin(Time.time * 55f) * amp;
                    if (leftDoor) leftDoor.localRotation = leftRestRot * Quaternion.Euler(j * 0.5f, -Mathf.Abs(j), 0f);
                    if (rightDoor) rightDoor.localRotation = rightRestRot * Quaternion.Euler(j * 0.5f, Mathf.Abs(j), 0f);
                    if (shakeTimer <= 0f)
                    {
                        if (leftDoor) leftDoor.localRotation = leftRestRot;
                        if (rightDoor) rightDoor.localRotation = rightRestRot;
                    }
                }
                return;
            }

            if (fallTimer >= 0f && fallTimer < 1f)
            {
                fallTimer = Mathf.Min(1f, fallTimer + Time.deltaTime / 0.55f);
                float k = Mathf.SmoothStep(0f, 1f, fallTimer);
                if (leftDoor)
                {
                    leftDoor.localRotation = leftRestRot * Quaternion.Euler(84f * k, -42f * k, 14f * k);
                    leftDoor.localPosition = leftRestPos + new Vector3(-0.008f * k, -0.004f * k, -0.018f * k);
                }
                if (rightDoor)
                {
                    rightDoor.localRotation = rightRestRot * Quaternion.Euler(84f * k, 42f * k, -14f * k);
                    rightDoor.localPosition = rightRestPos + new Vector3(0.008f * k, -0.004f * k, -0.018f * k);
                }
                if (fallTimer >= 1f && intactGroup) intactGroup.SetActive(false);
            }
        }
    }
}
