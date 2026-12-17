using System.Collections.Generic;
using UnityEngine;
#if ENABLE_PICO_XR_SDK
using ByteDance.PICO.XR;
#endif

namespace WarTable.XR
{
    /// <summary>
    /// 真实房间里的桌面（12-17 棋子库第 2 步：自定义展示区放在真实桌面上）。
    /// 读 PICO 系统“空间扫描”里标成桌子的家具（读法照《灯阵》RoomScan / 《翠宝出框》TBRoom，真机验证过：
    /// 刚启动时一部分锚点还没定位好 → 读不全就隔一会儿重读，直到连着两次一样）。
    /// 要在 PXR_ProjectSetting 里开 sceneCapture（不开会静默失败，永远读不到）+ 运行时申请 SPATIAL_DATA 权限。
    /// 结果存在追踪空间（XR 原点的局部坐标）里，用的时候按当前 XR 原点换成世界坐标，所以系统回中 / 原点挪动后也对得上。
    /// 编辑器里读不到扫描；Simulate() 塞一张假桌子把整条链路跑一遍。
    /// </summary>
    public class RoomDesk : MonoBehaviour
    {
        /// <summary>一张桌子的顶面：中心（y = 顶面高）、两根水平轴和半长（都是世界坐标）。</summary>
        public struct Top { public Vector3 center, axisA, axisB; public float halfA, halfB; }

        struct Raw { public Vector3 pos, offset, extent; public Quaternion rot; }

        public static RoomDesk I { get; private set; }
        public static RoomDesk Ensure()
        {
            if (I) return I;
            var g = new GameObject("RoomDesk"); I = g.AddComponent<RoomDesk>(); return I;
        }

        readonly List<Raw> raws = new();
        public string Status { get; private set; } = "未开始";
        /// <summary>每读到一份不同的扫描 +1（展示台据此决定要不要重新找位置）。</summary>
        public int Version { get; private set; }
        public int Count => raws.Count;
        Transform origin;

        bool providerOn, loading, again; int lastCount = -1, retries; float retryAt = -1f;

        void Awake() { if (!I) I = this; }

        void Start()
        {
#if UNITY_ANDROID && !UNITY_EDITOR && ENABLE_PICO_XR_SDK
            const string perm = "com.picovr.permission.SPATIAL_DATA";
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(perm)) UnityEngine.Android.Permission.RequestUserPermission(perm);
            Load();
#else
            Status = "编辑器里不读扫描";
#endif
        }

        void OnApplicationFocus(bool focus)
        {
#if UNITY_ANDROID && !UNITY_EDITOR && ENABLE_PICO_XR_SDK
            if (focus) Load();   // 从系统设置（重新扫描房间 / 授权）切回来：重读
#endif
        }

        void Update()
        {
            if (retryAt > 0f && Time.realtimeSinceStartup >= retryAt && !loading) { retryAt = -1f; Reload(); }
        }

        void Reload()
        {
#if UNITY_ANDROID && !UNITY_EDITOR && ENABLE_PICO_XR_SDK
            Load();
#endif
        }

#if ENABLE_PICO_XR_SDK
        async void Load()
        {
            if (loading) { again = true; return; }
            loading = true;
            try
            {
                if (!providerOn)
                {
                    var r0 = await PXR_MixedReality.StartSenseDataProvider(PxrSenseDataProviderType.SceneCapture);
                    if (r0 != PxrResult.SUCCESS) { Status = "场景识别启动失败 " + r0; return; }
                    providerOn = true;
                }
                var list = new List<Raw>(); int miss = 0;
                var r = await PXR_MixedReality.QuerySceneAnchorAsync(new[] { PxrSemanticLabel.Table });
                if (r.result == PxrResult.SUCCESS && r.anchorHandleList != null)
                    foreach (var h in r.anchorHandleList)
                    {
                        if (PXR_MixedReality.GetSceneBox3DData(h, out var pos, out _, out var ext) != PxrResult.SUCCESS) { miss++; continue; }
                        if (PXR_MixedReality.LocateAnchor(h, out var ap, out var ar) != PxrResult.SUCCESS) { miss++; continue; }
                        list.Add(new Raw { pos = ap, rot = ar, offset = pos, extent = ext });
                    }
                bool changed = list.Count != raws.Count;
                for (int i = 0; !changed && i < list.Count; i++)
                    changed = Vector3.Distance(list[i].pos, raws[i].pos) > 0.03f || Vector3.Distance(list[i].extent, raws[i].extent) > 0.03f;
                raws.Clear(); raws.AddRange(list);
                if (changed) Version++;
                bool stable = miss == 0 && list.Count == lastCount; lastCount = list.Count;
                if (stable) { retryAt = -1f; retries = 0; }
                else if (retries < 20) { retries++; retryAt = Time.realtimeSinceStartup + (retries <= 8 ? 0.8f : 3f); }
                Status = $"扫描到 {list.Count} 张桌子" + (miss > 0 ? $"（{miss} 张还没定位到）" : "");
            }
            catch (System.Exception e) { Status = "场景识别异常 " + e.Message; }
            finally
            {
                loading = false;
                Debug.Log("[Pieces] 房间桌面：" + Status);
                if (again) { again = false; Load(); }
            }
        }
#endif

        /// <summary>编辑器自测：在追踪空间里塞一张假桌子（中心 / 顶面高 / 长 × 深 / 绕竖轴转角）。</summary>
        public void Simulate(Vector3 center, float top, float w, float d, float yaw)
        {
            raws.Clear();
            raws.Add(new Raw { pos = new Vector3(center.x, top * 0.5f, center.z), rot = Quaternion.Euler(0f, yaw, 0f), offset = Vector3.zero, extent = new Vector3(w, top, d) });
            Version++; Status = "模拟桌子 1 张";
        }

        public void ClearSimulated() { raws.Clear(); Version++; Status = "已清空"; }

        /// <summary>现在的全部桌面（世界坐标）。origin = XR 原点（追踪空间）；没有就当追踪空间 = 世界。</summary>
        public void Tops(Transform xrOrigin, List<Top> into)
        {
            into.Clear();
            origin = xrOrigin;
            foreach (var r in raws)
            {
                var c = r.pos + r.rot * r.offset;
                var ax = new[] { r.rot * Vector3.right, r.rot * Vector3.up, r.rot * Vector3.forward };
                var half = new[] { r.extent.x * 0.5f, r.extent.y * 0.5f, r.extent.z * 0.5f };
                int up = 0; float bestUp = -1f;
                for (int i = 0; i < 3; i++) { float dd = Mathf.Abs(Vector3.Dot(ax[i], Vector3.up)); if (dd > bestUp) { bestUp = dd; up = i; } }
                int a = (up + 1) % 3, b = (up + 2) % 3;
                float topY = float.MinValue;
                for (int k = 0; k < 8; k++)
                    topY = Mathf.Max(topY, (c + ax[0] * half[0] * ((k & 1) == 0 ? -1 : 1) + ax[1] * half[1] * ((k & 2) == 0 ? -1 : 1) + ax[2] * half[2] * ((k & 4) == 0 ? -1 : 1)).y);
                var t = new Top { center = new Vector3(c.x, topY, c.z), axisA = Flat(ax[a]), axisB = Flat(ax[b]), halfA = half[a], halfB = half[b] };
                if (origin)
                {
                    t.center = origin.TransformPoint(t.center);
                    t.axisA = Flat(origin.TransformDirection(t.axisA)); t.axisB = Flat(origin.TransformDirection(t.axisB));
                    float s = origin.lossyScale.x; t.halfA *= s; t.halfB *= s;
                }
                if (Mathf.Min(t.halfA, t.halfB) > 0.1f) into.Add(t);
            }
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.right; }
    }
}
