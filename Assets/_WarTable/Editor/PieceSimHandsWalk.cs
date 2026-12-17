using System.IO;
using UnityEditor;
using UnityEngine;
using WarTable.Game;
using WarTable.XR;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 棋子库 + 沙盘边缘的模拟手走查（12-17）：不走 Debug 拿放接口，全程用假眼睛（看）+ 假手（捏 / 移 / 松），走真机同一条输入路径。
    /// 架子上捏起一尊 → 手移到展示台备战托盘第 4 格松开 → 首字母卡轻捏（翻一张）→ 捏住往右拨 6.5 cm（再翻 3 张）→ 看“返回”捏一下
    /// → 开局 → 沙盘边缘捏起一尊 → 手移到对面搁板松开 → 真人比例开 / 关（搁板收起 / 回来）→ 回封面。
    /// 用法：先 cs.py 'WarTable.EditorTools.PieceSimHandsWalk.Arm();'（写入 wartable.simhands = 1），再进 Play，
    /// 然后 cs.py 'WarTable.EditorTools.PieceSimHandsWalk.Run();'，等 Logs/PieceSimHands/done.txt；跑完自动把开关写回 0（下次进 Play 生效）。
    /// </summary>
    public static class PieceSimHandsWalk
    {
        const string Dir = "Logs/PieceSimHands/";
        static double t0; static int stepIdx;
        static Transform eye;
        static string libId, rimId; static int rimSide;
        static Vector3 iniHand;

        static readonly (float at, string what)[] Plan =
        {
            (0f, "setup"), (4.0f, "look:piece"), (4.4f, "pinch:piece"), (5.2f, "state:holding"), (5.3f, "glide:desk"), (7.2f, "state:dropped"), (7.3f, "shot:01-dropped"),
            (7.8f, "look:ini"), (8.1f, "tap:ini"), (9.6f, "state:ini-tap"),
            (9.8f, "drag:ini"), (11.6f, "state:ini-drag"), (11.7f, "shot:02-ini"),
            (12.0f, "look:back"), (12.3f, "tap:back"), (15.0f, "begin"),
            (19.0f, "look:rim"), (19.4f, "pinch:rim"), (20.2f, "state:rim-holding"), (20.3f, "glide:rim"), (22.6f, "state:rim-dropped"), (22.7f, "shot:03-rim"),
            (23.0f, "immersive:1"), (25.5f, "state:immersive"), (25.6f, "immersive:0"), (28.5f, "state:table"),
            (28.7f, "cover"), (31f, "done"),
        };

        public static string Arm() { PlayerPrefs.SetInt("wartable.simhands", 1); PlayerPrefs.Save(); return "已打开假手开关，进 Play 生效"; }

        public static string Run()
        {
            if (!Application.isPlaying) return "先进 Play";
            if (!MRInput.Sim) return "假手没开：先 Arm() 再重进 Play";
            Directory.CreateDirectory(Dir);
            foreach (var f in Directory.GetFiles(Dir)) File.Delete(f);
            t0 = EditorApplication.timeSinceStartup; stepIdx = 0;
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
            return "走查开始";
        }

        static void Log(string s) => File.AppendAllText(Dir + "state.txt", s + "\n");

        static void Look(Vector3 at) { if (eye) eye.rotation = Quaternion.LookRotation(at - eye.position, Vector3.up); }

        static void Tick()
        {
            if (!Application.isPlaying) { EditorApplication.update -= Tick; return; }
            float t = (float)(EditorApplication.timeSinceStartup - t0);
            var lib = Object.FindFirstObjectByType<PieceLibrary>(FindObjectsInactive.Include);
            var menu = Object.FindFirstObjectByType<MenuCover>(FindObjectsInactive.Include);
            var game = Object.FindFirstObjectByType<WarGame>();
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
                        {
                            var seat = menu.editorEye ? menu.editorEye : Camera.main.transform;
                            eye = new GameObject("[SimEye]").transform;
                            eye.SetPositionAndRotation(seat.position, seat.rotation);
                            MRInput.SimEye = eye;
                            PieceStore.ResetDemo(); PieceStore.DebugOwnAll();
                            menu.FireAction(MenuCover.Action.PieceLib);
                            Log($"{t:0.0}s 假眼睛在 {eye.position:F2}");
                            break;
                        }
                        case "look":
                            if (a[1] == "piece") { libId = lib.DebugShelfIds()[0]; Look(lib.DebugPieceWorld(libId)); MRInput.SimHand(1, lib.DebugPieceWorld(libId), false); }
                            else if (a[1] == "ini") { Look(lib.DebugChipWorld("fi_")); iniHand = eye.position + eye.forward * 0.32f + Vector3.down * 0.14f + eye.right * 0.08f; MRInput.SimHand(1, iniHand, false); }
                            else if (a[1] == "back") { Look(lib.DebugChipWorld("act_back")); MRInput.SimHand(1, iniHand, false); }
                            else if (a[1] == "rim")
                            {
                                var it = rim.DebugItems()[0]; rimId = it.id; rimSide = it.side;
                                Vector3 p = rim.DebugWorld(rimId) + Vector3.up * 0.04f;
                                Look(p); MRInput.SimHand(1, p, false);
                            }
                            break;
                        case "pinch":
                            if (a[1] == "piece") MRInput.SimHand(1, lib.DebugPieceWorld(libId), true);
                            else MRInput.SimHand(1, rim.DebugWorld(rimId) + Vector3.up * 0.04f, true);
                            Log($"{t:0.0}s 捏住 {(a[1] == "piece" ? libId : rimId)}");
                            break;
                        case "glide":
                            if (a[1] == "desk")
                            {
                                Vector3 from = MRInput.SimR.pinchPoint, to = lib.Desk.SlotWorld(3) + Vector3.up * 0.06f;
                                Look(to); MRInput.SimGlide(1, from, to, 1.2f, true, true);
                                Log($"{t:0.0}s 手移到展示台托盘第 4 格（{Vector3.Distance(from, to):F2} m）后松开");
                            }
                            else
                            {
                                Vector3 from = MRInput.SimR.pinchPoint;
                                Vector3 local = new Vector3(RimPieces.DebugShelfX(-rimSide), RimPieces.DebugShelfTop + 0.07f, 0.2f);
                                Vector3 to = game.board.TransformPoint(local);
                                Look(to); MRInput.SimGlide(1, from, to, 1.4f, true, true);
                                Log($"{t:0.0}s 手移到对面搁板 z=0.2（{Vector3.Distance(from, to):F2} m）后松开");
                            }
                            break;
                        case "tap":
                            MRInput.SimGlide(1, iniHand, iniHand, 0.15f, true, true);
                            Log($"{t:0.0}s 轻捏 {a[1]}");
                            break;
                        case "drag":
                        {
                            Vector3 r = lib.DebugFaceRight;
                            MRInput.SimGlide(1, iniHand, iniHand, 0.2f, true, false);
                            MRInput.SimGlide(1, iniHand, iniHand + r * 0.065f, 0.7f, true, true);
                            Log($"{t:0.0}s 捏住首字母卡往右拨 6.5 cm");
                            break;
                        }
                        case "begin": game.Begin(); Log($"{t:0.0}s 开局 phase={game.Now}"); break;
                        case "immersive": game.tray.SetImmersive(a[1] == "1"); Log($"{t:0.0}s 真人比例={a[1]} → Immersive={game.tray.Immersive}"); break;
                        case "cover": game.ShowCover(); Log($"{t:0.0}s 回封面"); break;
                        case "shot":
                            WTCapture.Shot(Dir + a[1] + ".png", eye.position, eye.position + eye.forward, 62f, 1600, 1100, new Color(0.15f, 0.16f, 0.19f));
                            break;
                        case "state": State(lib, rim, a[1], t); break;
                        case "done":
                            PlayerPrefs.SetInt("wartable.simhands", 0); PlayerPrefs.Save();
                            MRInput.SimHide(0); MRInput.SimHide(1);
                            File.WriteAllText(Dir + "done.txt", "ok"); EditorApplication.update -= Tick; break;
                    }
                }
                catch (System.Exception e) { File.AppendAllText(Dir + "errors.txt", w + " " + e + "\n"); }
            }
        }

        static void State(PieceLibrary lib, RimPieces rim, string tag, float t)
        {
            string s = $"== {tag} ({t:0.0}s):";
            if (tag.StartsWith("rim") || tag == "immersive" || tag == "table")
            {
                s += $" {rim.DebugState()}";
                foreach (var it in rim.DebugItems()) if (it.id == rimId) s += $"\n   {rimId}: 边={(it.side > 0 ? "左" : "右")}（起点 {(rimSide > 0 ? "左" : "右")}）z={it.z:0.000}";
                var rec = System.Linq.Enumerable.FirstOrDefault(PieceStore.OwnedList, r => r.id == rimId);
                if (rec != null) s += $" 存档 rim={(rec.rim != null ? string.Join(",", rec.rim) : "无")}";
                s += $"  两两净空最小={rim.DebugMinGap():0.000}";
            }
            else
            {
                var rec = System.Linq.Enumerable.FirstOrDefault(PieceStore.OwnedList, r => r.id == libId);
                s += $" {libId} 在 {(rec != null ? rec.zone.ToString() : "?")}{(rec != null && rec.pose != null && rec.pose.Length > 0 ? " 格=" + rec.pose[0] : "")}" +
                     $"  首字母={(PieceStore.FilterInitial == "" ? "全部" : PieceStore.FilterInitial)}  能翻到={lib.DebugIniOptions()}";
            }
            Log(s);
        }
    }
}
