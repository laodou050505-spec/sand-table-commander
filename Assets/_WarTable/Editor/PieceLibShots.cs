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

        static readonly (float at, string what)[] Plan =
        {
            (0f, "open"), (3.2f, "shot:01-shelf"), (3.4f, "shot:01b-close"),
            (3.6f, "hover:vd_rider"), (4.2f, "shot:02-hover"),
            (4.4f, "hover:"), (4.5f, "tap:ag_shield"), (4.85f, "shot:03-locked"),
            (6.2f, "tap:vd_rider"), (7.6f, "shot:04-inspect"), (7.7f, "shot:04b-tt-close"),
            (7.9f, "press:act_order"), (8.4f, "shot:05-ordered"), (8.5f, "shot:05c-tt-close"),
            (8.8f, "press:act_putback"), (9.8f, "shot:05b-putback"),
            (10.2f, "press:act_forge"), (12.2f, "shot:06-forge-a"), (14.6f, "shot:06-forge-b"), (14.7f, "shot:06c-tt-close"), (18.2f, "shot:06-forge-done"),
            (18.8f, "press:act_import"), (19.6f, "shot:07-import"), (19.9f, "press:act_scan"), (20.8f, "shot:07-scan"), (20.9f, "shot:07c-tt-close"),
            (22.4f, "shot:07-summon"), (26.2f, "shot:07-done"),
            (26.6f, "press:act_back"), (28.6f, "shot:08-back-to-cover"), (29f, "done"),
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
            if (name.Contains("-tt") && face) look = face.TransformPoint(new Vector3(0f, 0.11f, -0.17f));
            if (name.EndsWith("close")) { pos = Vector3.Lerp(eye.position, look, 0.45f); fov = 50f; }
            WTCapture.Shot(Dir + name + ".png", pos, look, fov, 1600, 1100, new Color(0.15f, 0.16f, 0.19f));
        }
    }
}
