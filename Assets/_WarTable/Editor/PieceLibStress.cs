using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 棋子库压测（12-17 第 1 步）：在内存里造 n 个假棋子（借 13 个真模型）、全部算已拥有，打开棋子库连续翻页，
    /// 记录每次翻页到 18 格全部加载好的耗时、内存里的模型数、架子下的物体数、托管内存、最长一帧；最后关架子看模型是否全部卸掉。
    /// 存档不写盘（PieceStore.NoWrite），跑完清掉假棋子、从磁盘重读存档。
    /// 用法：先进 Play，再 cs.py 'WarTable.EditorTools.PieceLibStress.Run(1000, 24);'，等 Logs/PieceLib/stress_done.txt。
    /// </summary>
    public static class PieceLibStress
    {
        const string Dir = "Logs/PieceLib/";
        static IEnumerator job;
        static float waitUntil;

        public static string Run(int n = 1000, int flips = 24)
        {
            if (!Application.isPlaying) return "先进 Play";
            Directory.CreateDirectory(Dir);
            File.Delete(Dir + "stress_done.txt");
            job = Main(n, flips);
            EditorApplication.update -= Tick; EditorApplication.update += Tick;
            return "压测开始";
        }

        static void Tick()
        {
            if (!Application.isPlaying || job == null) { EditorApplication.update -= Tick; Cleanup(); return; }
            if (Time.realtimeSinceStartup < waitUntil) return;
            bool more;
            try { more = job.MoveNext(); }
            catch (System.Exception e) { File.AppendAllText(Dir + "stress_errors.txt", e + "\n"); more = false; Cleanup(); }
            if (!more) { job = null; EditorApplication.update -= Tick; File.WriteAllText(Dir + "stress_done.txt", "ok"); }
        }

        static void Cleanup()
        {
            PieceCatalog.ClearSynthetic();
            PieceStore.NoWrite = false;
            PieceStore.Reload();
        }

        /// <summary>yield return Wait(s)：驱动（Tick）看到 waitUntil 没到就不往下走。</summary>
        static object Wait(float s) { waitUntil = Time.realtimeSinceStartup + s; return null; }

        static int Count<T>() where T : Object => Resources.FindObjectsOfTypeAll<T>().Length;

        static IEnumerator Main(int n, int flips)
        {
            var sb = new StringBuilder();
            var lib = Object.FindFirstObjectByType<PieceLibrary>(FindObjectsInactive.Include);
            var menu = Object.FindFirstObjectByType<MenuCover>(FindObjectsInactive.Include);
            if (!lib || !menu) { File.WriteAllText(Dir + "stress.txt", "没找到 PieceLibrary / MenuCover"); yield break; }

            // 关着架子时的底数
            if (lib.IsOpen) { lib.DebugPress("act_back"); for (float w = 0f; lib.IsOpen && w < 5f; w += 0.1f) yield return Wait(0.1f); }
            System.GC.Collect();
            yield return Wait(0.3f);
            long mem0 = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            int mesh0 = Count<Mesh>(), tex0 = Count<Texture2D>();
            sb.AppendLine($"关着架子：托管+原生 {mem0 / 1048576f:0.0} MB，网格 {mesh0}，贴图 {tex0}，内存里棋子模型 {PieceAssets.Source.Live}");

            // 造数据
            var sw = System.Diagnostics.Stopwatch.StartNew();
            PieceStore.NoWrite = true;
            PieceCatalog.Synthesize(n);
            PieceStore.DebugOwnAll();
            PieceStore.ClearFilters();   // 存档里可能留着上次的筛选（NoWrite 下不落盘，结尾重读存档会还原）
            PieceStore.SortMode = 0;
            sw.Stop();
            sb.AppendLine($"造 {n} 个假棋子 + 全部拥有：目录 {PieceCatalog.Count} 条，已拥有 {PieceStore.OwnedCount}，耗时 {sw.Elapsed.TotalMilliseconds:0.0} ms");

            // 打开
            float tOpen = Time.realtimeSinceStartup;
            menu.FireAction(MenuCover.Action.PieceLib);
            for (float w = 0f; (!lib.IsOpen || lib.Busy || lib.SlotStats().loading > 0) && w < 8f; w += 0.05f) yield return Wait(0.05f);
            yield return Wait(1.2f);   // 等冒出来
            var st = lib.SlotStats();
            sb.AppendLine($"打开到第 1 页加载完：{(Time.realtimeSinceStartup - tOpen):0.00} s（含封面隐去 0.75 s），共 {lib.PageCount} 页，格位 {st.shown}/{st.filled}，内存里棋子模型 {PieceAssets.Source.Live}");
            Shot(lib, menu, "s01-page1", false);
            Shot(lib, menu, "s01b-pagebtn", true);
            yield return Wait(0.5f);   // 截图那一帧很长，别算进翻页

            PieceLibrary.DebugSwapMs = PieceLibrary.DebugLoadMs = 0f;
            var frames = new List<float>();
            // 连续翻页（大部分往后，中间往回翻几次）
            var times = new List<float>(); float worstFrame = 0f; int worstAt = -1; int maxLive = 0, maxNodes = 0; long maxMem = 0;
            for (int k = 0; k < flips; k++)
            {
                int dir = k % 6 == 5 ? -1 : 1;
                float t = Time.realtimeSinceStartup; int f0 = Time.frameCount;
                lib.DebugFlip(dir);
                yield return null;
                float last = Time.realtimeSinceStartup; int lastFrame = Time.frameCount;
                for (float w = 0f; (lib.Busy || lib.SlotStats().loading > 0) && w < 6f; w += 0.016f)
                {
                    if (Time.frameCount != lastFrame) { if (Time.unscaledDeltaTime > worstFrame) worstAt = k; worstFrame = Mathf.Max(worstFrame, Time.unscaledDeltaTime); frames.Add(Time.unscaledDeltaTime * 1000f); lastFrame = Time.frameCount; }
                    yield return null;
                }
                times.Add(Time.realtimeSinceStartup - t);
                maxLive = Mathf.Max(maxLive, PieceAssets.Source.Live);
                maxNodes = Mathf.Max(maxNodes, lib.GetComponentsInChildren<Transform>(true).Length);
                maxMem = System.Math.Max(maxMem, UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong());
                if (k == flips / 2) { yield return Wait(0.8f); Shot(lib, menu, "s02-midpage", false); yield return Wait(0.5f); }
            }
            times.Sort();
            float avg = 0f; foreach (var x in times) avg += x; avg /= Mathf.Max(1, times.Count);
            sb.AppendLine($"翻页 {flips} 次（含翻页动画约 0.5 s + 等 0.3 s）：平均 {avg:0.00} s，最慢 {times[^1]:0.00} s；现在第 {lib.Page + 1}/{lib.PageCount} 页");
            frames.Sort();
            float Pct(float q) => frames.Count == 0 ? 0f : frames[Mathf.Clamp((int)(frames.Count * q), 0, frames.Count - 1)];
            sb.AppendLine($"帧时间（编辑器，{frames.Count} 帧）：中位 {Pct(0.5f):0} ms，95% {Pct(0.95f):0} ms，最长 {Pct(1f):0} ms（第 {worstAt + 1} 次翻页，中途截图在第 {flips / 2 + 1} 次之后）；其中换页那一下最长 {PieceLibrary.DebugSwapMs:0.0} ms，单个模型实例化最长 {PieceLibrary.DebugLoadMs:0.0} ms");
            sb.AppendLine($"翻页期间：内存里棋子模型最多 {maxLive} 个（13 个真模型 × 低精度档，翻页不会越堆越多），架子下物体最多 {maxNodes} 个，托管+原生最多 {maxMem / 1048576f:0.0} MB，编辑器里最长一帧 {worstFrame * 1000f:0} ms");

            yield return Wait(0.6f);
            sb.AppendLine($"停在这一页：内存里棋子模型 {PieceAssets.Source.Live} 个");

            // 12-17 千件下的筛选 + 首字母：每一步重排要多久、最长一帧、筛完剩几页、架子上是不是每尊都对得上
            foreach (var step in new[] { "阵营卡", "首字母+1", "首字母+3", "品质卡", "阵营卡再翻" })
            {
                float tf = Time.realtimeSinceStartup; float worstF = 0f; int lf = Time.frameCount;
                if (step.StartsWith("阵营")) lib.DebugPress("fc_");
                else if (step == "品质卡") lib.DebugPress("fq_");
                else lib.DebugRiffle(step.EndsWith("3") ? 3 : 1);
                yield return null;
                for (float w = 0f; (lib.Busy || lib.SlotStats().loading > 0) && w < 6f; w += 0.016f)
                {
                    if (Time.frameCount != lf) { worstF = Mathf.Max(worstF, Time.unscaledDeltaTime); lf = Time.frameCount; }
                    yield return null;
                }
                float took = Time.realtimeSinceStartup - tf;
                string fi = PieceStore.FilterInitial, ff = PieceStore.FilterFaction, fq = PieceStore.FilterQuality;
                int bad = 0, shown = 0;
                foreach (var id in lib.DebugShelfIds())
                {
                    var d = PieceCatalog.Get(id); shown++;
                    if (fi.Length > 0 && PieceCatalog.Initial(d) != fi || ff.Length > 0 && d.faction != ff || fq.Length > 0 && PieceStore.QualityKey(d.quality) != fq) bad++;
                }
                string keys = lib.DebugDrawerKeys(); int mi = keys.IndexOf("匹配=");
                sb.AppendLine($"筛选·{step}：阵营={(ff == "" ? "全部" : ff)} 品质={(fq == "" ? "全部" : fq)} 首字母={(fi == "" ? "全部" : fi)} → {(mi >= 0 ? keys.Substring(mi) : "?")}，共 {lib.PageCount} 页，" +
                    $"重排 {took:0.00} s（含收起 / 冒出动画），最长一帧 {worstF * 1000f:0} ms；本页 {shown} 尊，不符 {bad} 尊");
            }
            sb.AppendLine($"首字母能翻到：{lib.DebugIniOptions()}");

            // 拿一个上转台：应多一个细看档（3 万面 + 2048 贴图）并顶替货架档；放回后还掉
            int live0 = PieceAssets.Source.Live;
            string pick = lib.DebugFirstId();
            float tPick = Time.realtimeSinceStartup;
            lib.DebugTap(pick);
            for (float w = 0f; !lib.DebugHeroShown && w < 5f; w += 0.016f) yield return null;
            float heroAt = Time.realtimeSinceStartup - tPick;
            yield return Wait(1.2f);
            bool hero = lib.DebugHeroShown; int liveHero = PieceAssets.Source.Live;
            Shot(lib, menu, "s03-hero", false);
            lib.DebugPress("act_putback");
            for (float w = 0f; lib.Busy && w < 5f; w += 0.05f) yield return Wait(0.05f);
            yield return Wait(0.3f);
            sb.AppendLine($"拿 {pick} 上转台：细看档{(hero ? "已顶替" : "没换上！")}（点下后 {heroAt:0.00} s 换上），模型 {live0} → {liveHero}；放回后 {PieceAssets.Source.Live}");

            // 关架子：全部还回去
            lib.DebugPress("act_back");
            for (float w = 0f; lib.IsOpen && w < 5f; w += 0.1f) yield return Wait(0.1f);
            yield return Wait(0.5f);
            System.GC.Collect();
            yield return Wait(0.3f);
            long mem1 = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            sb.AppendLine($"关上架子后：内存里棋子模型 {PieceAssets.Source.Live} 个，托管+原生 {mem1 / 1048576f:0.0} MB（比打开前 {(mem1 - mem0) / 1048576f:+0.0;-0.0} MB），网格 {Count<Mesh>()}（前 {mesh0}），贴图 {Count<Texture2D>()}（前 {tex0}）");

            Cleanup();
            sb.AppendLine($"清掉假棋子、重读存档：目录 {PieceCatalog.Count} 条，已拥有 {PieceStore.OwnedCount}");
            File.WriteAllText(Dir + "stress.txt", sb.ToString());
        }

        static void Shot(PieceLibrary lib, MenuCover menu, string name, bool close)
        {
            var eye = menu.editorEye ? menu.editorEye : Camera.main.transform;
            var face = lib.transform.Find("Face");
            var look = face.TransformPoint(close ? new Vector3(0.33f, 0.09f, 0.05f) : new Vector3(0f, 0.12f, 0.08f));
            var pos = close ? Vector3.Lerp(eye.position, look, 0.5f) : eye.position;
            WTCapture.Shot(Dir + name + ".png", pos, look, close ? 50f : 62f, 1600, 1100, new Color(0.15f, 0.16f, 0.19f));
        }
    }
}
