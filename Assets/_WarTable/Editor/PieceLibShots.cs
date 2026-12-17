using System.IO;
using UnityEditor;
using UnityEngine;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 棋子库自动走查（12-15）：Play 模式里按时间表点一遍所有功能，每步从玩家座位截图到 Logs/PieceLib/。
    /// 用法：先进 Play，再 cs.py 'WarTable.EditorTools.PieceLibShots.Run();'，等 Logs/PieceLib/done.txt 出现。
    /// </summary>
    public static class PieceLibShots
    {
        static double t0; static int stepIdx;
        const string Dir = "Logs/PieceLib/";

        // 12-17 新流程：只放已拥有的 6 个 → 细看 + 下单 → 上传图片 → 制作单逐道工序（演示后台 4 / 10 / 16 秒）→ 收货入库 → 兑换手办卡 → 返回封面
        static readonly (float at, string what)[] Plan =
        {
            (0f, "open"), (3.2f, "shot:01-shelf"), (3.4f, "shot:01b-close"),
            (3.6f, "hover:vd_rider"), (4.2f, "shot:02-hover"), (4.4f, "hover:"),
            (4.6f, "tap:vd_rider"), (6.2f, "shot:03-inspect"), (6.3f, "shot:03b-tt-close"),
            (6.5f, "press:act_order"), (7.0f, "shot:04-ordered"), (7.1f, "shot:04b-tt-close"),
            (7.4f, "press:act_putback"), (8.4f, "shot:05-putback"),
            (8.8f, "press:act_forge"), (9.8f, "shot:06-forge-photo"), (9.9f, "shot:06b-tt-close"),
            (10.2f, "press:photo_sketch"), (10.75f, "shot:07-uploaded-stamp"), (11.2f, "shot:07b-photo-flying"), (12.4f, "shot:08-job-queued"),
            (17.4f, "shot:09-job-modeling"), (23.4f, "shot:10-job-painting"), (29.4f, "shot:11-job-done"),
            (29.6f, "press:act_receive"), (30.6f, "shot:12-receive-beam"), (31.6f, "shot:12b-tt-close"), (35.6f, "shot:13-received-new"),
            (36.2f, "press:act_import"), (37.0f, "shot:14-import"), (37.2f, "press:act_scan"), (38.9f, "shot:15-scan-code"),
            (40.0f, "shot:16-summon"), (41.2f, "shot:16b-tt-close"), (45.2f, "shot:17-redeemed-new"),
            (45.6f, "tap:user_sample"), (47.2f, "shot:18-inspect-custom"), (47.4f, "press:act_putback"),
            (48.6f, "press:act_back"), (50.6f, "shot:19-back-to-cover"), (51f, "done"),
        };

        public static string Run()
        {
            if (!Application.isPlaying) return "先进 Play";
            Directory.CreateDirectory(Dir);
            foreach (var f in Directory.GetFiles(Dir)) File.Delete(f);
            t0 = EditorApplication.timeSinceStartup; stepIdx = 0;
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
            return "走查开始";
        }

        static void Tick()
        {
            if (!Application.isPlaying) { EditorApplication.update -= Tick; return; }
            float t = (float)(EditorApplication.timeSinceStartup - t0);
            var lib = Object.FindFirstObjectByType<PieceLibrary>(FindObjectsInactive.Include);
            var menu = Object.FindFirstObjectByType<MenuCover>(FindObjectsInactive.Include);
            while (stepIdx < Plan.Length && t >= Plan[stepIdx].at)
            {
                var w = Plan[stepIdx++].what;
                int c = w.IndexOf(':'); string k = c < 0 ? w : w.Substring(0, c), v = c < 0 ? "" : w.Substring(c + 1);
                try
                {
                    switch (k)
                    {
                        case "open": PieceStore.ResetDemo(); menu.FireAction(MenuCover.Action.PieceLib); break;
                        case "hover": lib.DebugHover(v.Length == 0 ? null : v); break;
                        case "tap": lib.DebugTap(v); break;
                        case "press": lib.DebugPress(v); break;
                        case "shot": Shot(lib, menu, v); break;
                        case "done": File.WriteAllText(Dir + "done.txt", "ok"); EditorApplication.update -= Tick; break;
                    }
                }
                catch (System.Exception e) { File.AppendAllText(Dir + "errors.txt", w + " " + e + "\n"); }
            }
        }

        static void Shot(PieceLibrary lib, MenuCover menu, string name)
        {
            var eye = menu.editorEye ? menu.editorEye : Camera.main.transform;
            Vector3 look;
            var face = lib.transform.Find("Face");
            if (lib.gameObject.activeInHierarchy && face) look = face.TransformPoint(new Vector3(0f, 0.12f, 0.08f));
            else look = menu.transform.position;
            Vector3 pos = eye.position;
            float fov = 62f;
            if ((name.Contains("-tt") || name.Contains("photo") || name.Contains("stamp")) && face) look = face.TransformPoint(new Vector3(0f, 0.11f, -0.17f));
            if (name.EndsWith("close")) { pos = Vector3.Lerp(eye.position, look, 0.45f); fov = 50f; }
            WTCapture.Shot(Dir + name + ".png", pos, look, fov, 1600, 1100, new Color(0.15f, 0.16f, 0.19f));
        }
    }
}
