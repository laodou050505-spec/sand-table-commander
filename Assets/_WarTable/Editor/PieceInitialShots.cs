using System.IO;
using UnityEditor;
using UnityEngine;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 棋子库首字母卡走查（12-17）：不用键盘的“搜索”。Play 模式里按时间表操作，截图到 Logs/PieceLib_initial_{zh|en}/，state.txt 是每步的对账。
    /// 拥有全部 13 个 → 轻捏首字母卡（翻一张）→ 再拨两张 → 叠阵营卡（可能筛空 → 捏“清除筛选”纸条）→ 再挑一个字母 → 切另一种语言（首字母自动回“全部”）→ 切回 → 关掉。
    /// 用法：先进 Play，再 cs.py 'WarTable.EditorTools.PieceInitialShots.Run("en");'，等 done.txt。跑完语言会还原。
    /// </summary>
    public static class PieceInitialShots
    {
        static double t0; static int stepIdx; static string dir; static Loc.Lang lang, before;

        static readonly (float at, string what)[] Plan =
        {
            (0f, "open"), (3.6f, "shot:01-all"), (3.7f, "shot:01b-drawer-close"), (3.8f, "state:open"),
            (4.0f, "press:fi_"), (5.4f, "shot:02-ini-one"), (5.5f, "shot:02b-drawer-close"), (5.6f, "state:tap-once"),
            (5.8f, "riffle:2"), (7.2f, "shot:03-ini-three"), (7.3f, "state:riffle+2"),
            (7.5f, "press:fc_"), (8.9f, "shot:04-with-faction"), (9.0f, "shot:04b-drawer-close"), (9.1f, "state:faction+initial"),
            (9.3f, "clearIfEmpty"), (10.7f, "state:after-clear"),
            (10.9f, "riffle:1"), (12.3f, "state:pick-again"),
            (12.5f, "lang:flip"), (13.9f, "shot:05-lang-flipped"), (14.0f, "shot:05b-drawer-close"), (14.1f, "state:lang-flipped"),
            (14.3f, "lang:back"), (15.7f, "state:lang-back"),
            (15.9f, "press:act_back"), (18.0f, "done"),
        };

        public static string Run(string l = "zh")
        {
            if (!Application.isPlaying) return "先进 Play";
            lang = l == "en" ? Loc.Lang.En : Loc.Lang.Zh;
            before = Loc.Current;
            dir = $"Logs/PieceLib_initial_{l}/";
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
            t0 = EditorApplication.timeSinceStartup; stepIdx = 0;
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
            return "走查开始";
        }

        static void Log(string s) => File.AppendAllText(dir + "state.txt", s + "\n");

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
                    switch (a[0])
                    {
                        case "open": Loc.Current = lang; PieceStore.ResetDemo(); PieceStore.DebugOwnAll(); menu.FireAction(MenuCover.Action.PieceLib); break;
                        case "press": lib.DebugPress(a[1]); Log($"{t:0.0}s 捏 {a[1]}"); break;
                        case "riffle": lib.DebugRiffle(int.Parse(a[1])); Log($"{t:0.0}s 拨 {a[1]} 张"); break;
                        case "clearIfEmpty":
                            if (lib.DebugDrawerKeys().Contains("清除纸条=出现")) { lib.DebugPress("empty_clear"); Log($"{t:0.0}s 筛空了 → 捏“清除筛选”纸条"); }
                            else { lib.DebugPress("fc_"); Log($"{t:0.0}s 没筛空 → 再翻阵营卡"); }
                            break;
                        case "lang":
                            Loc.Current = a[1] == "flip" ? (lang == Loc.Lang.Zh ? Loc.Lang.En : Loc.Lang.Zh) : lang;
                            Log($"{t:0.0}s 切语言 → {Loc.Current}");
                            break;
                        case "shot": Shot(lib, menu, a[1]); break;
                        case "state": State(lib, a[1]); break;
                        case "done":
                            Loc.Current = before;
                            File.WriteAllText(dir + "done.txt", "ok"); EditorApplication.update -= Tick; break;
                    }
                }
                catch (System.Exception e) { File.AppendAllText(dir + "errors.txt", w + " " + e + "\n"); }
            }
        }

        static void State(PieceLibrary lib, string tag)
        {
            Log($"== {tag}: 语言={Loc.Current} 首字母={(PieceStore.FilterInitial == "" ? "全部" : PieceStore.FilterInitial)} 阵营={(PieceStore.FilterFaction == "" ? "全部" : PieceStore.FilterFaction)} 筛选中={PieceStore.FilterActive}\n" +
                $"   能翻到: {lib.DebugIniOptions()}\n   架子当前页({lib.Page + 1}/{lib.PageCount}): {string.Join(",", lib.DebugShelfIds())}\n   卡片: {lib.DebugDrawerKeys()}");
            // 架子上每一尊都得真的是这个首字母
            string fi = PieceStore.FilterInitial;
            if (fi.Length > 0)
                foreach (var id in lib.DebugShelfIds())
                {
                    var d = PieceCatalog.Get(id);
                    if (d.Valid && PieceCatalog.Initial(d) != fi) Log($"   !! {id} 首字母是 {PieceCatalog.Initial(d)}，不该出现在 {fi}");
                }
        }

        static void Shot(PieceLibrary lib, MenuCover menu, string name)
        {
            var eye = menu.editorEye ? menu.editorEye : Camera.main.transform;
            var face = lib.transform.Find("Face");
            Vector3 pos = eye.position, look = face ? face.TransformPoint(new Vector3(0f, 0.08f, 0.08f)) : menu.transform.position; float fov = 62f;
            if (name.Contains("drawer")) look = face.TransformPoint(new Vector3(0.06f, -0.01f, -0.06f));
            if (name.EndsWith("close")) { pos = Vector3.Lerp(eye.position, look, 0.5f) + Vector3.up * 0.03f; fov = 46f; }
            WTCapture.Shot(dir + name + ".png", pos, look, fov, 1600, 1100, new Color(0.15f, 0.16f, 0.19f));
        }
    }
}
