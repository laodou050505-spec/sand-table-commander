using System.Collections.Generic;
using System.Linq;
using WarTable.Campaign;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 战役自动试玩（不出画面）：生成一轮，用游戏中的双边自动战斗一路打到 Boss，
    /// 每场打输了就重打（最多 3 次），看兵力消耗、胜率和星晶是不是落在设计曲线上（Docs/玩法版设计_v1.md 第 8 节）。
    /// 用法：cs.py 'result.Log(WarTable.EditorTools.CampaignTest.Run(1));'
    /// </summary>
    public static class CampaignTest
    {
        public static void CheckAutoWaves()
        {
            foreach (var mode in new[] { MobaRuleMode.SymmetricRanked, MobaRuleMode.StandardSinglePlayer })
            {
                var terrain = new BoardTerrain(BoardMap.Half);
                var armies = Scenario.RtsStarterArmies;
                var plan = Deploy.DefaultPlan(armies, terrain, 48);
                var (b, _) = Scenario.SetupBattle(armies, null, seed: 7, distance: 48, plan: plan, terrain: terrain);
                b.SetRuleMode(mode);
                b.Deploying = true;
                var ai = new AI(b);
                var cmd = new Command.BattleCommand(b, ai, plan.Blocks, () => b.Deploying = false, automatic: true);
                var arena = b.Moba;
                if (arena == null || arena.AutoWaveEnabled) throw new System.Exception("Waves before fight");
                cmd.Exec("fight");
                bool single = mode == MobaRuleMode.StandardSinglePlayer;
                var first = WarTable.Sim.Run.RunSteps(b, ai, null, 1, 1.0/60, null);
                if (!single)
                {
                    if (arena.AutoWaveEnabled || b.Agents.Any(a => a.IsLaneMinion)) throw new System.Exception("Ranked waves");
                    continue;
                }
                var start = b.Agents.Where(a => a.IsLaneMinion).ToDictionary(a => a.Id, a => a.Z);
                if (start.Count != 8 || first.Events.OfType<SpawnEvent>().Count(e => start.ContainsKey(e.AgentId)) != 8)
                    throw new System.Exception("Missing first wave or spawn events");
                var active = new HashSet<(int,int)>();
                var fought = new HashSet<int>();
                for (int i = 0; i < 120 && !b.Winner.HasValue; i++)
                {
                    var step = WarTable.Sim.Run.RunSteps(b, ai, null, 30, 1.0/60, null);
                    foreach (var a in b.Agents)
                        if (start.TryGetValue(a.Id, out double z) && (a.Z-z)*(a.Team==0?-1:1)>3)
                            active.Add((a.Team,a.MobaLane));
                    foreach (var e in step.Events)
                    {
                        int id = e switch { HitEvent h => h.Attacker, StructureHitEvent s => s.AttackerId, _ => -1 };
                        if (id >= 0 && b.Get(id) is { IsLaneMinion: true } a) fought.Add(a.Team);
                    }
                    if (i == 34 && arena.WaveCount != 1) throw new System.Exception("Early wave");
                    if (i == 36 && arena.WaveCount != 2) throw new System.Exception("Missing reinforcement");
                }
                UnityEngine.Debug.Log($"[Waves] waves={arena.WaveCount}, moving lanes={active.Count}, teams in combat={fought.Count}, t={b.Time:F1}");
                if (active.Count != 4 || fought.Count != 2 || arena.WaveCount < 2 || cmd.AnyPlayerCommand)
                    throw new System.Exception("Automatic minions did not advance and engage");
            }
            UnityEngine.Debug.Log("[Waves] PASS");
        }

        public static void CheckV2()
        {
            CheckRoutes();
            void Check(bool ok) { if (!ok) throw new System.Exception("Campaign invariant failed"); }
            Check(new BoardTerrain().Moba != null);
            var shield = AgentOps.CreateAgent("kd_footman", 0, 0, 0);
            shield.Guarding = true;
            Check(Battle.FormationFactor(shield, 1) == 0.3 && Battle.FormationFactor(shield, 0) == 1.25 && Battle.FormationFactor(shield, -1) == 1.5);
            var run = CampaignRules.NewRun(42);
            var trial = run.Clone();
            trial.skills.AddRange(new[] { "rally", "rush" });
            Fight(trial, trial.Reachable().First(), CampaignRules.DefaultMuster(trial), 0, verifySkills: true);
            int fights = 0;
            for (int i = 0; i < 36; i++)
            {
                var n = run.Reachable().First();
                Check(n.layer == i % 12 && run.chapter == i / 12);
                if (!CampaignRules.IsBattle(n.kind)) { n.done = true; run.at = n.id; continue; }
                var m = CampaignRules.DefaultMuster(run);
                var survivors = m.ToDictionary(x => x.id, x => x.n);
                var win = CampaignRules.Resolve(run, n, m, survivors, true, true);
                var retry = CampaignRules.Resolve(run, n, m, survivors, true, false);
                Check(win.crystals > retry.crystals);
                if (n.kind is NodeKind.Boss or NodeKind.Siege || i == 0)
                {
                    var result = Fight(run, n, m, 0);
                    Check(result.t < 180);
                    UnityEngine.Debug.Log($"[V2] C{run.chapter + 1} {n.kind} win={result.won} time={result.t}");
                }
                CampaignRules.Commit(run, n, m, win);
                run = run.Clone(); fights++;
            }
            Check(fights == 30 && run.over && run.won);
            UnityEngine.Debug.Log("[V2] Rules PASS");
            UnityEngine.Debug.Log("[V2] Trial " + Run(1));
        }

        public static void CheckRoutes()
        {
            void Assert(bool ok, string name) { if (!ok) throw new System.Exception("[Campaign] " + name); }
            for (int seed = 1; seed <= 100; seed++)
            for (int chapter = 0; chapter < 3; chapter++)
            {
                var nodes = MapGen.Generate(seed, chapter);
                foreach (var n in nodes)
                {
                    Assert(n.layer == 0 || nodes.Any(x => x.next.Contains(n.id)), "unreachable node");
                    Assert(n.next.Count > 0 || n.kind == NodeKind.Boss, "dead end");
                    Assert(n.next.All(id => nodes[id].layer == n.layer + 1), "skips a layer");
                    Assert(CampaignRules.IsBattle(n.kind) == (n.layer != 5 && n.layer != 10), "rest schedule");
                    if (n.layer == 4 || n.layer == 9)
                    {
                        var branches = n.next.Select(id => nodes[id].kind).ToList();
                        Assert(branches.Count == 2 && branches.Contains(NodeKind.Supply) &&
                            branches.Any(k => k is NodeKind.Armory or NodeKind.Ruins), "no alternative at rest");
                    }
                }
                Assert(nodes.Count(n => n.kind == NodeKind.Armory) == 2 && nodes.Count(n => n.kind == NodeKind.Ruins) == 2, "rest variety");
            }
            var run = CampaignRules.NewRun(7);
            var armory = run.nodes.First(n => n.kind == NodeKind.Armory);
            var choices = CampaignRules.Rewards(run, armory);
            Assert(choices.Count == 3 && choices.All(r => r.kind == RewardKind.Relic) &&
                choices.Select(r => r.relic).Distinct().Count() == 3, "armory should offer three relics");
            foreach (var id in Relics.All) run.relics.Add(id);
            run.skills.AddRange(new[] { "rally", "rush" });
            var full = CampaignRules.Rewards(run, armory);
            Assert(full.Count == 3 && !full.Any(r => r.kind is RewardKind.Relic or RewardKind.Skill), "owned rewards");
            var n0 = run.Reachable().First();
            var muster = CampaignRules.DefaultMuster(run);
            var defeat = CampaignRules.Resolve(run, n0, muster, new Dictionary<string,int>(), false, true);
            CampaignRules.Commit(run, n0, muster, defeat);
            Assert(run.Total(run.roster) == 20 && run.at == -1 && run.honor == 0, "defeat cost");
            var victory = CampaignRules.Resolve(run, n0, muster, muster.ToDictionary(x => x.id, x => x.n), true, true);
            CampaignRules.Commit(run, n0, muster, victory);
            CampaignRules.Commit(run, n0, muster, victory);
            Assert(run.crystals == victory.crystals && run.wins == 1 && run.honor == 1, "duplicate victory");
            run.wounded.AddRange(run.roster);
            run.roster.Clear();
            var rescue = CampaignRules.Rewards(run, n0);
            Assert(rescue.Count == 3 && rescue.All(r => r.kind == RewardKind.Reinforce), "stranded wounded");
            foreach (var choice in rescue)
            {
                var copy = run.Clone();
                CampaignRules.Apply(copy, choice);
                Assert(CampaignRules.DefaultMuster(copy).Count > 0, "unplayable reward");
            }
            var next = CampaignRules.NewRun(10, 65, 3);
            Assert(next.honor == 65 && next.difficulty == 2 && next.relics.Count == 0 && next.at == -1, "carry over");
            UnityEngine.Debug.Log("[Campaign] 300 maps, armory, depleted pool, recovery and rollover PASS");
        }

        /// <summary>打一仗（自动），返回 (赢了吗, 各兵种活着几个, 用时)。</summary>
        public static (bool won, Dictionary<string, int> alive, double t) Fight(RunState run, MapNode node, List<TroopCount> muster, int attempt, bool verifySkills = false)
        {
            var me = Expedition.Army(run, muster); var foe = CampaignRules.EnemyArmy(run, node);
            var terrain = new BoardTerrain(BoardMap.Half, true, Expedition.Siege(run, node));
            var plan = Deploy.DefaultPlan((me, foe), terrain, 34);
            var (b, _) = Scenario.SetupBattle((me, foe), null, node.seed + attempt * 977, 34, double.PositiveInfinity, "open", "xs", plan, terrain);
            CampaignRules.ApplyBonuses(b, run, node);
            if (b.Moba != null || b.Agents.Count > 50 || b.Siege != Expedition.Siege(run, node))
                throw new System.Exception("Invalid campaign battle");
            b.Deploying = true;
            var ai = new AI(b);
            var command = new Command.BattleCommand(b, ai, plan.Blocks, () => b.Deploying = false, automatic: true);
            command.Exec("fight");
            command.Exec("hold");
            if (ai.OrdersMap[0].Values.Any(o=>o.Order != Orders.Auto) || !command.Observing)
                throw new System.Exception("Manual order changed an auto battle");
            if (verifySkills) b.Alive(0)[0].Morale = 20;
            int rallies = 0, rushes = 0;
            double t = 0;
            while (!b.Winner.HasValue && t < 180)
            {
                var step = WarTable.Sim.Run.RunSteps(b, ai, null, 30, 1.0 / 60, null);
                t += 0.5;
                if (verifySkills)
                {
                    rallies += step.Events.Count(e => e is AutoRallyEvent);
                    rushes += step.Events.Count(e => e is AutoRushEvent);
                }
            }
            if (verifySkills && (rallies != 1 || rushes != 1 || b.RallyReady || b.RushReady))
                throw new System.Exception($"Expected one automatic use per skill, got rally={rallies}, rush={rushes}");
            if (!b.Winner.HasValue) throw new System.Exception("Missing time limit");
            if (b.Winner == 0) Expedition.Record(run, b);
            var alive = new Dictionary<string, int>();
            foreach (var a in b.Agents) if (a.Team == 0 && a.Alive) alive[Expedition.Slot(a)] = (alive.TryGetValue(Expedition.Slot(a), out var n) ? n : 0) + 1;
            return (b.Winner == 0, alive, t);
        }

        /// <summary>跑 n 轮，只看每轮结果一行：走到第几层、打了几场、重打几次、首战胜率。</summary>
        public static string Many(int n, int from = 1)
        {
            var sb = new System.Text.StringBuilder(); int clears = 0;
            for (int sd = from; sd < from + n; sd++)
            {
                var lines = Run(sd).Split('\n').Where(l => l.Length > 0).ToList();
                var fights = lines.Where(l => l.Contains("试 ")).ToList();
                int first = fights.Count(l => l.Contains("试 1 次")); int retries = fights.Sum(l => int.Parse(l.Split(new[] { "试 " }, System.StringSplitOptions.None)[1].Split(' ')[0]) - 1);
                bool clear = lines.Last().Contains("通关"); if (clear) clears++;
                var lost = lines.FirstOrDefault(l => l.Contains("仍败"));
                sb.AppendLine($"种子 {sd}：{(clear ? "通关" : "失败于 " + (lost != null ? lost.Trim().Split('：')[0] : "?"))}，胜 {fights.Count} 场（一次过 {first}，共重打 {retries} 次） {lines.Last().Split('，').Skip(2).FirstOrDefault()}");
            }
            sb.AppendLine($"通关 {clears}/{n}");
            return sb.ToString();
        }

        public static string Run(int seed, int maxRetry = 3)
        {
            var sb = new System.Text.StringBuilder();
            var run = CampaignRules.NewRun(seed);
            var rng = new System.Random(seed);
            sb.AppendLine($"战役种子 {seed}：{run.nodes.Count} 个节点，" + string.Join(" ", Enumerable.Range(0, MapGen.Layers).Select(L => string.Join("", run.nodes.Where(n => n.layer == L).Select(n => n.kind.ToString()[0])))));
            while (!run.over)
            {
                var opts = run.Reachable().ToList();
                if (opts.Count == 0) break;
                var node = opts[rng.Next(opts.Count)];
                if (node.kind == NodeKind.Supply)
                {
                    while (run.wounded.Count > 0 && CampaignRules.Heal(run, run.wounded[0].id)) { }
                    if (run.crystals >= CampaignRules.CapCost) CampaignRules.RaiseCap(run);
                    var cheap = run.unlocked.OrderBy(id => run.Get(run.roster, id)).FirstOrDefault();
                    while (cheap != null && run.Total(run.roster) < run.cap && CampaignRules.Recruit(run, cheap)) { }
                    node.done = true; run.at = node.id;
                    sb.AppendLine($"  第{node.layer}层 补给站：兵 {run.Total(run.roster)}，伤 {run.Total(run.wounded)}，统率 {run.cap}，星晶 {run.crystals}");
                    continue;
                }
                if (node.kind == NodeKind.Ruins)
                {
                    var dl = CampaignRules.DilemmaOf(run, node);
                    bool take = dl.ok && rng.NextDouble() < 0.7;   // 七成会接受
                    if (take) CampaignRules.Accept(run, dl);
                    node.done = true; run.at = node.id;
                    sb.AppendLine($"  第{node.layer}层 遗迹：{dl.kind} {(take ? "接受" : "离开")}（{dl.troop}{dl.relic} 付 {dl.cost} 得 {dl.gain}）");
                    continue;
                }
                if (node.kind == NodeKind.Armory)
                {
                    var r = CampaignRules.Rewards(run, node).FirstOrDefault(x => x.kind == RewardKind.Relic) ?? CampaignRules.Rewards(run, node)[0];
                    CampaignRules.Apply(run, r); node.done = true; run.at = node.id;
                    sb.AppendLine($"  第{node.layer}层 军械库：拿 {r.kind} {r.relic}{r.troop}");
                    continue;
                }
                var muster = CampaignRules.DefaultMuster(run);
                int foeN = CampaignRules.EnemyArmy(run, node).Values.Sum();
                CampaignRules.Outcome o = default; int tries = 0; double tt = 0;
                for (; tries <= maxRetry; tries++)
                {
                    var (won, alive, t) = Fight(run, node, muster, tries);
                    tt = t;
                    o = CampaignRules.Resolve(run, node, muster, alive, won, tries == 0);
                    if (won) break;
                }
                if (!o.won) { sb.AppendLine($"  第{node.layer}层 {node.kind}：敌 {foeN}，我 {o.sent}，重打 {maxRetry} 次仍败 → 战役失败"); run.over = true; break; }
                CampaignRules.Commit(run, node, muster, o);
                var rw = CampaignRules.Rewards(run, node);
                var pickR = (run.Total(run.roster) < run.cap ? rw.FirstOrDefault(x => x.kind == RewardKind.Reinforce || x.kind == RewardKind.Recruit) : null)
                    ?? rw.FirstOrDefault(x => x.kind == RewardKind.Relic) ?? rw[rng.Next(rw.Count)];
                CampaignRules.Apply(run, pickR);
                sb.AppendLine($"  第{node.layer}层 {node.kind}：敌 {foeN} 我 {o.sent} → 活 {o.alive}（{o.stars} 星，{tt:0} 秒，试 {tries + 1} 次）阵亡 {o.dead} 伤 {o.wounded}；剩兵 {run.Total(run.roster)} 伤兵 {run.Total(run.wounded)} 星晶 {run.crystals}；奖励 {pickR.kind} {pickR.troop}{pickR.relic}");
            }
            sb.AppendLine($"结果：{(run.won ? "通关" : "失败")}，打了 {run.battles} 场，纹章 {string.Join(",", run.relics)}，晋升 {string.Join(",", run.tiers.Select(t => t.id + t.n))}");
            return sb.ToString();
        }
    }
}
