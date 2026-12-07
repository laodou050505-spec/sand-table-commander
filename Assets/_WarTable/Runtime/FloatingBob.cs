using UnityEngine;

namespace WarTable
{
    /// <summary>
    /// 轻量悬浮呼吸动画：用于外围卫星漂浮岩岛与环岛卡通云海的微幅上下浮动，营造鲜活微缩浮岛氛围。
    /// </summary>
    public class FloatingBob : MonoBehaviour
    {
        public float amplitude = 0.008f;
        public float frequency = 0.75f;
        public float phase = 0f;
        public float rotSpeed = 0f;

        Vector3 basePos;
        bool initialized;

        void OnEnable()
        {
            if (!initialized)
            {
                basePos = transform.localPosition;
                initialized = true;
            }
        }

        void Update()
        {
            if (!initialized)
            {
                basePos = transform.localPosition;
                initialized = true;
            }
            float t = Time.time * frequency + phase;
            transform.localPosition = basePos + Vector3.up * (Mathf.Sin(t) * amplitude);
            if (Mathf.Abs(rotSpeed) > 1e-4f)
                transform.Rotate(Vector3.up, rotSpeed * Time.deltaTime, Space.Self);
        }
    }
}
