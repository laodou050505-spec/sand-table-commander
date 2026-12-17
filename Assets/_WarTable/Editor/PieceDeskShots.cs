using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 棋子库第 2 步走查（12-17）：拿起 / 放下 + 三区 + 布局存档。Play 模式里按时间表操作，每步从玩家座位截图到 Logs/PieceLib_desk/。
    /// 架子 → 展示台（悬着时看落点圈）→ 托盘两格 → 展示台再放两个（最后一个故意叠在第一个上，应该被推开）
    /// → 展示台上的拿起来扔到空处（应该飞回原处）→ 托盘上的拿回架子（回仓库、架子翻到它那页）→ 关掉再开（布局要原样回来）。
    /// 用法：先进 Play，再 cs.py 'WarTable.EditorTools.PieceDeskShots.Run();'，等 done.txt 出现；state.txt 里是每个检查点的存档 / 实物对账。
    /// </summary>
    public static class PieceDeskShots
    {
        static double t0; static int stepIdx;
        const string Dir = "Logs/PieceLib_desk/";
        static List<string> ids = new();

        static readonly (float at, string what)[] Plan =
        {
            (0f, "open"), (3.4f, "ids"), (3.5f, "shot:01-overview"), (3.6f, "shot:01b-desk-close"),
            (3.8f, "carry:0"), (4.1f, "to:board:-0.11:0.04:0.1:20"), (4.9f, "shot:02-carry-over-board"), (5.0f, "shot:02b-carry-close"),
            (5.2f, "to:board:-0.11:0.04:0:20"), (5.6f, "kind"), (5.7f, "release"), (6.4f, "shot:03-on-board"),
            (6.6f, "carry:1"), (6.9f, "to:slot:0:0.07"), (7.6f, "shot:04-carry-over-tray"), (7.7f, "to:slot:0:0"), (8.0f, "kind"), (8.1f, "release"),
            (8.8f, "carry:2"), (9.1f, "to:slot:5:0"), (9.7f, "release"),
            (10.4f, "carry:3"), (10.7f, "to:board:0.1:-0.03:0:-35"), (11.3f, "release"),
            (12.0f, "carry:4"), (12.3f, "to:board:-0.1:0.03:0:0"), (12.9f, "kind"), (13.0f, "release"),
            (13.8f, "shot:05-layout"), (13.9f, "shot:05b-desk-close"), (14.0f, "state:after-place"),
            (14.2f, "carry:0"), (14.5f, "to:away"), (15.1f, "kind"), (15.2f, "release"), (15.35f, "shot:06-flyback"), (16.2f, "shot:06b-back-on-board"),
            (16.4f, "carry:1"), (16.7f, "to:shelf"), (17.3f, "kind"), (17.4f, "shot:07-carry-to-shelf"), (17.5f, "release"), (19.8f, "shot:07b-back-in-vault"), (19.9f, "state:after-vault"),
            (20.1f, "press:act_back"), (22.4f, "reopen"), (26.0f, "shot:08-reopened"), (26.1f, "shot:08b-desk-close"), (26.2f, "state:reopened"),
            (26.4f, "press:act_back"), (28.5f, "done"),
        };

        public static string Run()
        {
            if (!Application.isPlaying) return "先进 Play";
            Directory.CreateDirectory(Dir);
            foreach (var f in Directory.GetFiles(Dir)) File.Delete(f);
            t0 = EditorApplication.timeSinceStartup; stepIdx = 0; ids.Clear();
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
            return "走查开始";
        }

        static void Log(string s) => File.AppendAllText(Dir + "state.txt", s + "\n");

        static void Tick()
        {
            if (!Application.isPlaying) { EditorApplication.update -= Tick; return; }
            float t = (float)(EditorApplication.timeSinceStartup - t0);
            var lib = Object.FindFirstObjectByType<PieceLibrary>(FindObjectsInactive.Include);
            var menu = Object.FindFirstObjectByType<MenuCover>(FindObjectsInactive.Include);
            while (stepIdx < Plan.Length && t >= Plan[stepIdx].at)
            {
                var w = Plan[stepIdx++].what;
                var a = w.Split(':');
                try
                {
                    var desk = lib.Desk;
                    switch (a[0])
                    {
                        case "open": PieceStore.ResetDemo(); menu.FireAction(MenuCover.Action.PieceLib); break;
                        case "reopen": menu.FireAction(MenuCover.Action.PieceLib); break;
                        case "ids":
                            ids = lib.DebugShelfIds();
                            Log("架子当前页: " + string.Join(",", ids) + $"  展示区: {(desk.Virtual ? "虚拟边桌" : "真桌面")} root={desk.Root.position} yaw={desk.Root.eulerAngles.y:0}");
                            break;
                        case "carry":
                        {
                            int i = int.Parse(a[1]);
                            bool ok = i < ids.Count && lib.DebugCarry(ids[i]);
                            Log($"{t:0.0}s 拿起 {(i < ids.Count ? ids[i] : "?")} → {(ok ? "成功" : "失败")}");
                            break;
                        }
                        case "to":
                        {
                            float yaw = desk.Root.eulerAngles.y + PieceDesk.FaceYaw;   // 正对玩家
                            if (a[1] == "board") lib.DebugCarryTo(desk.BoardWorld(F(a[2]), F(a[3])) + desk.Root.up * F(a[4]), yaw + F(a[5]));
                            else if (a[1] == "slot") lib.DebugCarryTo(desk.SlotWorld(int.Parse(a[2])) + desk.Root.up * F(a[3]), yaw);
                            else if (a[1] == "shelf") lib.DebugCarryTo(lib.transform.Find("Face").TransformPoint(new Vector3(0f, 0.07f, 0.04f)), yaw);
                            else
                            {
                                var eye = Eye(menu);
                                var r = Vector3.Cross(Vector3.up, Flat(eye.forward)).normalized;
                                lib.DebugCarryTo(eye.position + Flat(eye.forward) * 0.35f - r * 0.4f - Vector3.up * 0.3f, yaw);
                            }
                            break;
                        }
                        case "kind": Log($"{t:0.0}s 松手会落到: {lib.DebugDropKind()}"); break;
                        case "release": lib.DebugRelease(); break;
                        case "press": lib.DebugPress(a[1]); break;
                        case "shot": Shot(lib, menu, a[1]); break;
                        case "state": State(lib, a[1]); break;
                        case "done": File.WriteAllText(Dir + "done.txt", "ok"); EditorApplication.update -= Tick; break;
                    }
                }
                catch (System.Exception e) { File.AppendAllText(Dir + "errors.txt", w + " " + e + "\n"); }
            }
        }

        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }
        static Transform Eye(MenuCover menu) => menu.editorEye ? menu.editorEye : Camera.main.transform;

        /// <summary>存档里的区 / 位姿 和 实物（展示台、托盘）对一遍账。</summary>
        static void State(PieceLibrary lib, string tag)
        {
            var desk = lib.Desk;
            var zones = PieceStore.OwnedList.Select(r => $"{r.id}={(string.IsNullOrEmpty(r.zone) ? "vault" : r.zone)}{(r.pose != null ? "[" + string.Join(",", r.pose.Select(x => x.ToString("0.###"))) + "]" : "")}");
            string tray = string.Join(",", Enumerable.Range(0, PieceDesk.TraySlots).Select(i => desk.TrayId(i) ?? "-"));
            Log("   净空: " + desk.DebugGaps());
            Log($"== {tag}: 展示台 {desk.DeskCount} 个、托盘 [{tray}]、架子当前页 {string.Join(",", lib.DebugShelfIds())}\n   存档: {string.Join("  ", zones)}");
        }

        static void Shot(PieceLibrary lib, MenuCover menu, string name)
        {
            var eye = Eye(menu);
            var desk = lib.Desk;
            var face = lib.transform.Find("Face");
            Vector3 deskC = desk && desk.Root ? desk.Root.position + desk.Root.up * 0.05f : eye.position + eye.forward;
            Vector3 shelfC = face ? face.TransformPoint(new Vector3(0f, 0.1f, 0.12f)) : menu.transform.position;
            Vector3 pos = eye.position, look; float fov = 62f;
            if (name.Contains("overview") || name.Contains("layout") || name.Contains("reopened") || name.Contains("vault") || name.Contains("shelf") || name.Contains("flyback"))
            {
                look = Vector3.Lerp(shelfC, deskC, 0.5f);
                pos = eye.position - Flat(eye.forward) * 0.25f + Vector3.up * 0.12f;
                fov = 80f;
            }
            else look = deskC;
            if (name.Contains("carry-close") && lib.Carrying) look = GameObject.Find("PieceCarry").transform.GetChild(0).position + Vector3.up * 0.05f;
            if (name.EndsWith("close")) { pos = Vector3.Lerp(eye.position, look, 0.5f) + Vector3.up * 0.04f; fov = 50f; }
            WTCapture.Shot(Dir + name + ".png", pos, look, fov, 1600, 1100, new Color(0.15f, 0.16f, 0.19f));
        }
    }
}
