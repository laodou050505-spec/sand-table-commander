using UnityEngine;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 12-08 实机帧率记录（只在真机上跑，编辑器里不建）：每 5 秒往日志写一行 [WT-PERF]——
    /// 平均 / 最低帧率、CPU / GPU 每帧耗时（毫秒，需要 PlayerSettings 打开 Frame Timing Stats）、场上活着的兵数、阶段、是否放大模式。
    /// 看法：adb logcat -s Unity | grep WT-PERF。72 帧的预算是每帧 13.9 毫秒。
    /// 开销：每帧几次加法 + 一次帧耗时采样，5 秒一次 Debug.Log。
    /// </summary>
    public class PerfProbe : MonoBehaviour
    {
        const float Window = 5f;
        readonly FrameTiming[] timing = new FrameTiming[1];
        float t, worst; int frames, timed; double cpuSum, gpuSum;
        WarGame game;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (Application.isEditor) return;
            var go = new GameObject("[WT-PERF]") { hideFlags = HideFlags.HideInHierarchy };
            DontDestroyOnLoad(go);
            go.AddComponent<PerfProbe>();
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            t += dt; frames++;
            if (dt > worst) worst = dt;
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].cpuFrameTime > 0)
            {
                cpuSum += timing[0].cpuFrameTime; gpuSum += timing[0].gpuFrameTime; timed++;
            }
            if (t < Window) return;

            if (!game) game = FindAnyObjectByType<WarGame>();
            int units = 0;
            var b = game ? game.Battle : null;
            if (b != null) foreach (var a in b.Agents) if (a.Alive) units++;
            bool imm = game && game.tray && game.tray.Immersive;
            string cpu = timed > 0 ? (cpuSum / timed).ToString("0.0") : "-", gpu = timed > 0 && gpuSum > 0 ? (gpuSum / timed).ToString("0.0") : "-";
            Debug.Log($"[WT-PERF] fps={frames / t:0.0} min={(worst > 0 ? 1f / worst : 0):0} cpu={cpu}ms gpu={gpu}ms units={units} phase={(game ? game.Now.ToString() : "-")} immersive={(imm ? 1 : 0)}");
            t = 0; worst = 0; frames = 0; timed = 0; cpuSum = gpuSum = 0;
        }
    }
}
