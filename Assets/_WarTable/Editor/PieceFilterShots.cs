using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 棋子库第 3 步走查（12-17）：实物化的筛选 / 排序 / 收藏 / 编组。Play 模式里按时间表操作，截图到 Logs/PieceLib_filter/，state.txt 是每步的对账。
    /// 拥有全部 13 个 → 细看收藏两尊（蜡封）→ 阵营卡翻两次 → 品质卡翻到筛空（“清除筛选”纸条）→ 捏纸条复位 → 按品质排序 → 只看收藏
    /// → 托盘一组放一尊、换二组再放一尊、换回一组 → 关掉再开（筛选 / 排序 / 编组都原样）。
    /// 用法：先进 Play，再 cs.py 'WarTable.EditorTools.PieceFilterShots.Run();'，等 done.txt。
    /// </summary>
    public static class PieceFilterShots
    {
        static double t0; static int stepIdx;
        const string Dir = "Logs/PieceLib_filter/";

        static readonly (float at, string what)[] Plan =
        {
            (0f, "open"), (3.6f, "shot:01-all"), (3.7f, "shot:01b-drawer-close"), (3.8f, "state:open"),
            (4.0f, "tap:vd_rider"), (5.6f, "press:act_fav"), (6.1f, "shot:02-fav-stamped"), (6.2f, "shot:02b-plaque-close"), (6.4f, "press:act_putback"),
            (7.6f, "tap:ag_heavy"), (9.2f, "press:act_fav"), (9.6f, "press:act_putback"), (10.8f, "shot:03-seals-on-shelf"), (10.9f, "shot:03b-seal-close"),
            (11.2f, "press:fc_"), (12.4f, "shot:04-faction-void"), (12.5f, "shot:04b-drawer-close"), (12.6f, "state:void"),
            (12.8f, "press:fc_"), (14.0f, "shot:05-faction-argent"), (14.1f, "state:argent"),
            (14.3f, "press:fq_"), (15.5f, "state:argent+common"), (15.6f, "shot:06-empty"), (15.7f, "shot:06b-empty-close"),
            (15.9f, "press:empty_clear"), (17.2f, "shot:07-cleared"), (17.3f, "state:cleared"),
            (17.5f, "press:so_grade"), (18.8f, "shot:08-sort-grade"), (18.9f, "state:sort-grade"),
            (19.1f, "press:ff_"), (20.3f, "shot:09-favs-only"), (20.4f, "shot:09b-drawer-close"), (20.5f, "state:favs-only"),
            (20.7f, "press:ff_"), (21.9f, "carry:0"), (22.2f, "to:slot:2"), (22.8f, "release"), (23.6f, "shot:10-tray-g1"),
            (23.8f, "press:tg_2"), (24.3f, "shot:11-switching"), (25.4f, "shot:11b-tray-g2-empty"), (25.6f, "carry:1"), (25.9f, "to:slot:5"), (26.5f, "release"),
            (27.3f, "shot:12-tray-g2"), (27.4f, "state:group2"),
            (27.6f, "press:tg_1"), (29.2f, "shot:13-back-g1"), (29.3f, "shot:13b-tray-close"), (29.4f, "state:group1"),
            (29.6f, "press:so_side"), (31.0f, "press:fc_"), (32.2f, "press:act_back"), (34.6f, "reopen"), (38.4f, "shot:14-reopened"), (38.5f, "state:reopened"),
            (38.7f, "press:act_back"), (40.8f, "done"),
        };

        static List<string> ids = new();

        public static string Run()
        {
            if (!Application.isPlaying) return "先进 Play";
            Directory.CreateDirectory(Dir);
            foreach (var f in Directory.GetFiles(Dir)) File.Delete(f);
            t0 = EditorApplication.timeSinceStartup; stepIdx = 0;
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
            return "走查开始";
        }

        static void Log(string s) => File.AppendAllText(Dir + "state.txt", s + "\n");
        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }
        static Transform Eye(MenuCover menu) => menu.editorEye ? menu.editorEye : Camera.main.transform;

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
                        case "open": PieceStore.ResetDemo(); PieceStore.DebugOwnAll(); menu.FireAction(MenuCover.Action.PieceLib); break;
                        case "reopen": menu.FireAction(MenuCover.Action.PieceLib); break;
                        case "tap": lib.DebugTap(a[1]); break;
                        case "press": lib.DebugPress(a[1]); Log($"{t:0.0}s 捏 {a[1]}"); break;
                        case "carry":
                        {
                            ids = lib.DebugShelfIds();
                            int i = int.Parse(a[1]);
                            bool ok = i < ids.Count && lib.DebugCarry(ids[i]);
                            Log($"{t:0.0}s 拿起 {(i < ids.Count ? ids[i] : "?")} → {(ok ? "成功" : "失败")}");
                            break;
                        }
                        case "to": lib.DebugCarryTo(desk.SlotWorld(int.Parse(a[2])), desk.Root.eulerAngles.y + PieceDesk.FaceYaw); break;
                        case "release": lib.DebugRelease(); break;
                        case "shot": Shot(lib, menu, a[1]); break;
                        case "state": State(lib, a[1]); break;
                        case "done": File.WriteAllText(Dir + "done.txt", "ok"); EditorApplication.update -= Tick; break;
                    }
                }
                catch (System.Exception e) { File.AppendAllText(Dir + "errors.txt", w + " " + e + "\n"); }
            }
        }

        static void State(PieceLibrary lib, string tag)
        {
            var desk = lib.Desk;
            string tray = desk ? string.Join(",", Enumerable.Range(0, PieceDesk.TraySlots).Select(i => desk.TrayId(i) ?? "-")) : "?";
            var favs = PieceStore.OwnedList.Where(r => r.fav).Select(r => r.id);
            var trays = PieceStore.OwnedList.Where(r => r.zone == PieceStore.Zone.Tray).Select(r => $"{r.id}@g{PieceStore.GroupOf(r)}[{(r.pose != null && r.pose.Length > 0 ? r.pose[0] : -1)}]");
            Log($"== {tag}: 筛选 阵营={(PieceStore.FilterFaction == "" ? "全部" : PieceStore.FilterFaction)} 品质={(PieceStore.FilterQuality == "" ? "全部" : PieceStore.FilterQuality)} 只看收藏={PieceStore.FilterFav} 排序={PieceStore.SortMode} 编组={PieceStore.TrayGroup}\n" +
                $"   架子当前页({lib.Page + 1}/{lib.PageCount}): {string.Join(",", lib.DebugShelfIds())}\n   收藏: {string.Join(",", favs)}  托盘实物[{tray}]  托盘存档: {string.Join(" ", trays)}\n   卡片: {lib.DebugDrawerKeys()}");
        }

        static void Shot(PieceLibrary lib, MenuCover menu, string name)
        {
            var eye = Eye(menu);
            var face = lib.transform.Find("Face");
            var desk = lib.Desk;
            Vector3 shelfC = face ? face.TransformPoint(new Vector3(0f, 0.08f, 0.08f)) : menu.transform.position;
            Vector3 pos = eye.position, look = shelfC; float fov = 62f;
            if (name.Contains("drawer")) look = face.TransformPoint(new Vector3(0f, -0.01f, -0.06f));
            else if (name.Contains("plaque") || name.Contains("fav-stamped")) look = face.TransformPoint(new Vector3(-0.08f, 0.06f, -0.2f));
            else if (name.Contains("seal-close")) look = face.TransformPoint(new Vector3(0.1f, 0.06f, 0.06f));
            else if (name.Contains("empty-close")) look = face.TransformPoint(new Vector3(0f, 0.07f, 0.1f));
            else if (name.Contains("tray") || name.Contains("switching")) look = desk.Root.position + desk.Root.forward * -0.15f;
            if (name.EndsWith("close")) { pos = Vector3.Lerp(eye.position, look, 0.5f) + Vector3.up * 0.03f; fov = 46f; }
            WTCapture.Shot(Dir + name + ".png", pos, look, fov, 1600, 1100, new Color(0.15f, 0.16f, 0.19f));
        }
    }
}
