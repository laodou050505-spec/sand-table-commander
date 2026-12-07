using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 轻 RTS 双 AI 无头批量对局（不作弊：不改金币、军功、科技，只用 AI 自己的决策）：
    /// 输出每局时长、胜方、拆塔、天剑次数、巨神觉醒/蓄力/断/砸、首次砸地时双方人数与军功，
    /// 用来给“一局多久、天剑够不够用、红蓝是否对称、巨神偏袒谁”提供真实数据。
    /// 命令行：Unity -batchmode -nographics -projectPath ... -executeMethod WarTable.EditorTools.MobaBatchSim.RunBatch
    /// 环境变量 WT_BATCH_N 指定局数（默认 12），结果写入 /tmp/wt_moba_batch.txt。
    /// </summary>
    public static class MobaBatchSim
    {
        const string ReportFile = "/tmp/wt_moba_batch.txt";

        sealed class Row
        {
            public int Seed;
            public double EndTime;
            public int? Winner;
            public int TowersLostBlue, TowersLostRed;
            public int Ult0, Ult1;
            public int BossAwake, BossTelegraph, BossStrike, BossInterrupt;
            public int Train0, Train1;
            public int Tier0, Tier1;
            public double FirstTowerAt = -1.0;
            public double FirstT2At0 = -1.0, FirstT2At1 = -1.0, FirstT3At0 = -1.0, FirstT3At1 = -1.0;
            public double FirstUlt0At = -1.0, FirstUlt1At = -1.0;
            public int PeakPop0, PeakPop1;
            public readonly List<string> Casts = new();
            public int Capture;
            public double Gold0, Gold1;
        }

        [MenuItem("WarTable/测试/双 AI 批量对局（无作弊平衡数据）")]
        public static void RunBatch()
        {
            int n = 12;
            var env = Environment.GetEnvironmentVariable("WT_BATCH_N");
            if (!string.IsNullOrEmpty(env) && int.TryParse(env, out var parsed) && parsed > 0) n = parsed;

            var rows = new List<Row>();
            for (int i = 0; i < n; i++)
            {
                try { rows.Add(RunOne(100 + i * 13)); }
                catch (Exception e) { Debug.LogError("[MobaBatchSim] 第 " + i + " 局异常：" + e); }
            }

            var sb = new StringBuilder();
            sb.AppendLine($"=== 轻 RTS 双 AI 批量对局（{rows.Count} 局，无作弊）{DateTime.Now:yyyy-MM-dd HH:mm:ss} ===");
            int w0 = 0, w1 = 0, nw = 0;
            double sumT = 0, minT = 1e9, maxT = 0;
            int ult0 = 0, ult1 = 0, interr = 0, strikes = 0, telegraphs = 0;
            foreach (var r in rows)
            {
                if (r.Winner == 0) w0++; else if (r.Winner == 1) w1++; else nw++;
                sumT += r.EndTime; minT = Math.Min(minT, r.EndTime); maxT = Math.Max(maxT, r.EndTime);
                ult0 += r.Ult0; ult1 += r.Ult1; interr += r.BossInterrupt; strikes += r.BossStrike; telegraphs += r.BossTelegraph;
                sb.AppendLine($"seed={r.Seed} 用时={r.EndTime:F0}s 胜={(r.Winner.HasValue ? (r.Winner == 0 ? "蓝" : "红") : "无")} 蓝丢塔={r.TowersLostBlue} 红丢塔={r.TowersLostRed} 首塔@{r.FirstTowerAt:F0}s " +
                              $"T2@{r.FirstT2At0:F0}/{r.FirstT2At1:F0} T3@{r.FirstT3At0:F0}/{r.FirstT3At1:F0} 造兵={r.Train0}:{r.Train1} 峰值人口={r.PeakPop0}:{r.PeakPop1} " +
                              $"天剑={r.Ult0}:{r.Ult1} 首剑@{r.FirstUlt0At:F0}/{r.FirstUlt1At:F0} 巨神(觉醒{r.BossAwake}/蓄力{r.BossTelegraph}/砸{r.BossStrike}/断{r.BossInterrupt}) 占点={r.Capture} 金={r.Gold0:F0}:{r.Gold1:F0}");
                foreach (var c in r.Casts) sb.AppendLine("    " + c);
            }
            if (rows.Count > 0)
            {
                sb.AppendLine("--- 汇总 ---");
                sb.AppendLine($"蓝胜={w0} 红胜={w1} 未分胜负={nw}；平均用时={sumT / rows.Count:F0}s，最短={minT:F0}s，最长={maxT:F0}s");
                sb.AppendLine($"天剑总数 蓝={ult0} 红={ult1}（每局均 {(ult0 + ult1) / (double)rows.Count:F1}）；巨神蓄力={telegraphs} 砸地={strikes} 被打断={interr}");
            }
            File.WriteAllText(ReportFile, sb.ToString(), Encoding.UTF8);
            Debug.Log("[MobaBatchSim] 报告已写入 " + ReportFile + "\n" + sb);
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        static Row RunOne(int seed)
        {
            var terrain = new BoardTerrain(BoardMap.Half);
            var moba = terrain.Moba ?? throw new InvalidOperationException("Moba 未激活");
            var armies = Scenario.RtsStarterArmies;
            var plan = Deploy.DefaultPlan(armies, terrain, 48.0);
            var (battle, _) = Scenario.SetupBattle(armies, null, seed: seed, distance: 48.0, plan: plan, terrain: terrain);
            var ai = new WarTable.Sim.AI(battle) { AutoMacroTeam0 = true };

            var row = new Row { Seed = seed };
            const double dt = 1.0 / 30.0;
            const int totalSteps = 900 * 30;
            var frameEvents = new List<BattleEvent>();

            for (int step = 0; step < totalSteps; step++)
            {
                ai.Update(dt);
                battle.Step(dt);

                frameEvents.Clear();
                frameEvents.AddRange(battle.Events);
                battle.DrainPendingEvents(frameEvents);

                foreach (var ev in frameEvents)
                {
                    switch (ev)
                    {
                        case CommanderUltimateEvent cu:
                            if (cu.Team == 0) { row.Ult0++; if (row.FirstUlt0At < 0) row.FirstUlt0At = battle.Time; }
                            else { row.Ult1++; if (row.FirstUlt1At < 0) row.FirstUlt1At = battle.Time; }
                            break;
                        case ColossusAwakenEvent: row.BossAwake++; break;
                        case ColossusTelegraphEvent tg:
                        {
                            row.BossTelegraph++;
                            int p0 = battle.CountAlive(0, excludeRouted: true), p1 = battle.CountAlive(1, excludeRouted: true);
                            row.Casts.Add($"巨神蓄力预警@{battle.Time:F0}s 人口 蓝{p0}/红{p1} 军功 蓝{moba.Merit[0]:F0}/红{moba.Merit[1]:F0} 圈心=({tg.X:F0},{tg.Z:F0})");
                            break;
                        }
                        case ColossusStrikeEvent st: row.BossStrike++; row.Casts.Add($"    砸中 {st.HitCount} 人 @{battle.Time:F0}s"); break;
                        case ColossusInterruptEvent: row.BossInterrupt++; break;
                        case CapturePointEvent: row.Capture++; break;
                        case UnitTrainedEvent ut: if (ut.Team == 0) row.Train0++; else row.Train1++; break;
                        case TechUpgradeEvent tu when !tu.Started:
                            if (tu.Team == 0) { if (tu.NewTier == 2 && row.FirstT2At0 < 0) row.FirstT2At0 = battle.Time; if (tu.NewTier == 3 && row.FirstT3At0 < 0) row.FirstT3At0 = battle.Time; }
                            else { if (tu.NewTier == 2 && row.FirstT2At1 < 0) row.FirstT2At1 = battle.Time; if (tu.NewTier == 3 && row.FirstT3At1 < 0) row.FirstT3At1 = battle.Time; }
                            break;
                        case StructureHitEvent sh when sh.Destroyed:
                            if (row.FirstTowerAt < 0) row.FirstTowerAt = battle.Time;
                            break;
                    }
                }

                if (step % 30 == 0)
                {
                    row.PeakPop0 = Math.Max(row.PeakPop0, battle.CountAlive(0, excludeRouted: true));
                    row.PeakPop1 = Math.Max(row.PeakPop1, battle.CountAlive(1, excludeRouted: true));
                }
                if (battle.Winner.HasValue) break;
            }

            row.EndTime = battle.Time;
            row.Winner = battle.Winner;
            row.TowersLostBlue = moba.DestroyedTowers(0);
            row.TowersLostRed = moba.DestroyedTowers(1);
            row.Tier0 = moba.Economy[0].TechTier;
            row.Tier1 = moba.Economy[1].TechTier;
            row.Gold0 = moba.Economy[0].TotalGoldEarned;
            row.Gold1 = moba.Economy[1].TotalGoldEarned;
            return row;
        }
    }
}
