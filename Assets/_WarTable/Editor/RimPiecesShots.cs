using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 沙盘边缘备战棋子走查（12-17 反馈 5.1“摆在沙盘边缘”）。Play 模式里按时间表操作，截图到 Logs/RimPieces/，state.txt 是每步的对账。
    /// 托盘一组放 5 尊 → 开局（搁板抽出来、棋子依次冒出来）→ 拿一尊从左边挪到右边并转向 → 拿一尊扔到沙盘正上方（放不下，飞回）
    /// → 拿一尊硬塞到另一尊身上（自动让开）→ 回封面（依次收走）→ 再开局（位置、朝向原样）→ 切真人比例（收起）→ 切回来。
    /// 用法：先进 Play，再 cs.py 'WarTable.EditorTools.RimPiecesShots.Run();'，等 done.txt。会重置本机的演示存档。
    /// </summary>
    public static class RimPiecesShots
    {
        static double t0; static int stepIdx;
        const string Dir = "Logs/RimPieces/";
        static readonly string[] Five = { "vd_rider", "ag_heavy", "user_sample", "vd_banner", "ag_spear" };

        static readonly (float at, string what)[] Plan =
        {
            (0f, "setup"), (0.2f, "begin"),
            (0.75f, "shot:00-sliding"), (1.3f, "shot:00b-popping"),
            (4f, "state:appear"), (4.1f, "shot:01-overview"), (4.4f, "shot:01b-left-close"), (4.7f, "shot:01c-right-close"),
            (5.2f, "carry:0"), (5.3f, "to-right:0.22:30"), (6.0f, "shot:02-carrying"), (6.3f, "release"),
            (7.4f, "state:moved-right"), (7.5f, "shot:03-right-after"),
            (8.0f, "carry:1"), (8.1f, "to-away"), (8.8f, "release"), (10.2f, "state:flyback"),
            (10.6f, "carry:2"), (10.7f, "to-crowd"), (11.3f, "shot:04-crowd-ring"), (11.5f, "release"), (12.6f, "state:crowded"), (12.7f, "shot:04b-crowded-after"),
            (13.2f, "cover"), (13.6f, "shot:05-leaving"), (15.5f, "state:left"),
            (16f, "begin"), (20f, "state:back"), (20.1f, "shot:06-back"),
            (20.5f, "immersive:1"), (23f, "state:immersive"), (23.2f, "immersive:0"), (26.5f, "state:table-again"),
            (27f, "cover"), (29f, "done"),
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

        static void Log(string s) => File.AppendAllText(Dir + "state.txt", s + "\n");

        static void Tick()
        {
            if (!Application.isPlaying) { EditorApplication.update -= Tick; return; }
            float t = (float)(EditorApplication.timeSinceStartup - t0);
            var game = Object.FindAnyObjectByType<WarGame>();
            var rim = RimPieces.I;
            while (stepIdx < Plan.Length && t >= Plan[stepIdx].at)
            {
                var w = Plan[stepIdx++].what;
                var a = w.Split(':');
                try
                {
                    switch (a[0])
                    {
                        case "setup":
                            PieceStore.ResetDemo(); PieceStore.DebugOwnAll();
                            for (int i = 0; i < Five.Length; i++) PieceStore.Move(Five[i], PieceStore.Zone.Tray, new float[] { i }, "1");
                            PieceStore.TrayGroup = 1;
                            if (game.Now != WarGame.Phase.Cover) game.ShowCover();
                            rim.DebugReload();
                            break;
                        case "begin": game.Begin(); Log($"{t:0.0}s 开局 phase={game.Now}"); break;
                        case "cover": game.ShowCover(); Log($"{t:0.0}s 回封面"); break;
                        case "immersive": game.tray.SetImmersive(a[1] == "1"); Log($"{t:0.0}s 真人比例={a[1]}"); break;
                        case "carry":
                        {
                            var it = rim.DebugItems();
                            int i = int.Parse(a[1]);
                            bool ok = i < it.Count && rim.DebugCarry(it[i].id);
                            Log($"{t:0.0}s 拿起 {(i < it.Count ? it[i].id : "?")} → {(ok ? "成功" : "失败")}");
                            break;
                        }
                        case "to-right":
                            rim.DebugCarryTo(new Vector3(RimPieces.DebugShelfX(-1), RimPieces.DebugShelfTop + 0.01f, F(a[1])), F(a[2]));
                            break;
                        case "to-away":
                            rim.DebugCarryTo(new Vector3(0f, 0.15f, 0f), 0f);
                            break;
                        case "to-crowd":
                        {
                            // 塞到左边另一尊的正上方（同一个 z）
                            var other = rim.DebugItems().FirstOrDefault(x => x.side > 0 && x.id != rim.DebugItems()[2].id);
                            rim.DebugCarryTo(new Vector3(RimPieces.DebugShelfX(1), RimPieces.DebugShelfTop + 0.01f, other.z), 90f);
                            Log($"{t:0.0}s 往 {other.id}（z={other.z:0.000}）身上塞");
                            break;
                        }
                        case "release": rim.DebugRelease(); break;
                        case "shot": Shot(game, a[1]); break;
                        case "state": State(game, rim, a[1]); break;
                        case "done": File.WriteAllText(Dir + "done.txt", "ok"); EditorApplication.update -= Tick; break;
                    }
                }
                catch (System.Exception e) { File.AppendAllText(Dir + "errors.txt", w + " " + e + "\n"); }
            }
        }

        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

        static void State(WarGame game, RimPieces rim, string tag)
        {
            var saved = PieceStore.OwnedList.Where(r => r.rim != null && r.rim.Length >= 3).Select(r => $"{r.id}({(r.rim[0] > 0 ? "左" : "右")} {r.rim[1]:0.000} {r.rim[2]:0})");
            Log($"== {tag}: phase={game.Now} 真人比例={game.tray.Immersive}\n   {rim.DebugState()}\n   两两净空最小={rim.DebugMinGap():0.000} m（沙盘本地）  存档: {string.Join(" ", saved)}");
        }

        static void Shot(WarGame game, string name)
        {
            var b = game.board;
            Vector3 pos = b.TransformPoint(new Vector3(0f, 0.75f, 1.55f)), look = b.TransformPoint(new Vector3(0f, -0.03f, 0.45f)); float fov = 55f;
            // 近景都从玩家站的那一侧（+z、略偏另一边）斜着看过去，和头显里看到的角度一样，不从沙盘里面往外拍
            bool left = name.Contains("left") || name.Contains("crowd") || name.Contains("sliding") || name.Contains("popping") || name.Contains("leaving");
            bool right = name.Contains("right") || name.Contains("carrying");
            if (left || right)
            {
                float sx = left ? 1f : -1f;
                pos = b.TransformPoint(new Vector3(sx * 0.42f, 0.42f, 1.08f)); look = b.TransformPoint(new Vector3(sx * 0.9f, 0.01f, 0.3f)); fov = 44f;
            }
            WTCapture.Shot(Dir + name + ".png", pos, look, fov, 1600, 1100, new Color(0.15f, 0.16f, 0.19f));
        }
    }
}
