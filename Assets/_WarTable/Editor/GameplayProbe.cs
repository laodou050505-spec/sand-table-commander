using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 玩法数值体检探针（批处理）：
    /// 1) 同级兵种对撞矩阵（关塔、3 队 vs 3 队、同一路线对冲）——看克制关系与阵营强弱；
    /// 2) 横向变体对撞（铁壁 / 战旗 / 爆破 / 骑射 vs 红方四槽）——看“零数值膨胀”是否成立；
    /// 3) 双 AI 完整对局（多种子）——看胜率、时长、推塔节奏、科技与经济流向、巨神与大招。
    /// 用法：Unity -batchmode -projectPath . -executeMethod WarTable.EditorTools.GameplayProbe.Run -quit [-probeMatches N]
    /// </summary>
    public static class GameplayProbe
    {
        const string OutPath = "/tmp/wt_gameplay_probe.txt";
        const double Dt = 1.0 / 30.0;
        static readonly string[] Kinds = { "siege", "spear", "archer", "raid" };

        static StreamWriter _w = null!;
        static void Log(string s) { _w.WriteLine(s); _w.Flush(); }

        public static void Run()
        {
            int matches = 8;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-probeMatches" && int.TryParse(args[i + 1], out var n)) matches = n;

            using (_w = new StreamWriter(OutPath, false, new UTF8Encoding(false)))
            {
                Log($"=== GameplayProbe {DateTime.Now:HH:mm:ss} ===");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                string mode = "all";
                for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-probeMode") mode = args[i + 1];
                if (mode is "all" or "counters")
                {
                    try { CounterMatrix(); } catch (Exception e) { Log("[counter] EXCEPTION " + e); }
                    Log($"[time] counters done in {sw.Elapsed.TotalSeconds:F0}s");
                }
                if (mode is "all" or "push")
                {
                    try { TowerPush(); } catch (Exception e) { Log("[push] EXCEPTION " + e); }
                }
                if (mode is "all" or "braced")
                {
                    try { BracedSpears(); } catch (Exception e) { Log("[braced] EXCEPTION " + e); }
                }
                if (mode is "all" or "matches")
                {
                    try { FullMatches(matches); } catch (Exception e) { Log("[match] EXCEPTION " + e); }
                }
                Log($"[time] total {sw.Elapsed.TotalSeconds:F0}s");
            }
        }

        // ─────────────────────────────────────────────────────────────
        // 1+2) 兵种对撞
        // ─────────────────────────────────────────────────────────────
        static void CounterMatrix()
        {
            Log("\n## Squad fights: 3 blue squads vs 3 red squads, same lane, towers disarmed, 150s cap, 3 seeds");
            Log("cols: tier blueKind(variant) vs redKind | blueCost redCost | blue survivors/initial  red survivors/initial (summed over seeds) | blueWins-redWins-draws | avg end s");
            foreach (int tier in new[] { 1, 2, 3 })
                foreach (var bk in Kinds)
                    foreach (var rk in Kinds)
                        Fight(tier, bk, "default", rk);

            Log("\n## Variant (sidegrade) fights at tier 3, plus the default it replaces for reference");
            var variants = new (string kind, string v)[] { ("siege", "bulwark"), ("spear", "standard_bearer"), ("raid", "sapper"), ("archer", "horsearcher") };
            foreach (var (kind, v) in variants)
                foreach (var rk in Kinds)
                    Fight(3, kind, v, rk);
        }

        static void Fight(int tier, string blueKind, string blueVariant, string redKind)
        {
            int bS = 0, bI = 0, rS = 0, rI = 0, bw = 0, rw = 0, dr = 0, blasts = 0, blastKills = 0;
            double endSum = 0, bCost = 0, rCost = 0;
            foreach (int seed in new[] { 11, 22, 33 })
            {
                var terrain = new BoardTerrain(BoardMap.Half);
                var armies = Scenario.RtsStarterArmies;
                var plan = Deploy.DefaultPlan(armies, terrain, 48.0);
                var (battle, _) = Scenario.SetupBattle(armies, null, seed: seed, distance: 48.0, plan: plan, terrain: terrain);
                var moba = battle.Moba!;
                foreach (var a in battle.Agents) { a.Alive = false; a.Gone = true; }
                foreach (var s in moba.Structures) { s.Damage = 0; s.Range = 0; }
                moba.ColossusNextCastTime = 1e9;
                for (int t = 0; t <= 1; t++) { moba.Economy[t].Gold = 1e5; moba.Economy[t].TechTier = tier; }
                if (blueVariant != "default") moba.Loadouts[0].SetVariant(blueKind, blueVariant);
                bCost = TeamEconomy.GetTrainRecipe(0, blueKind, tier, moba.Loadouts[0]).Cost;
                rCost = TeamEconomy.GetTrainRecipe(1, redKind, tier, moba.Loadouts[1]).Cost;
                for (int k = 0; k < 3; k++) { battle.TryTrainUnit(0, blueKind, -1); battle.TryTrainUnit(1, redKind, -1); }

                var ai = new AI(battle) { AutoMacroTeam0 = false, AutoMacroTeam1 = false };
                var groups = Groups.All.ToList();
                ai.SetStance(0, groups, UnitStance.Aggressive);
                ai.SetStance(1, groups, UnitStance.Aggressive);
                var redT = moba.Structures.First(s => s.Id == "tower_1_w1");
                var blueT = moba.Structures.First(s => s.Id == "tower_0_w1");
                ai.SetMobaOrder(0, groups, MobaOrderKind.AttackStruct, redT.Id, redT.Cx, redT.Cz);
                ai.SetMobaOrder(1, groups, MobaOrderKind.AttackStruct, blueT.Id, blueT.Cx, blueT.Cz);

                int b0 = Count(battle, 0), r0 = Count(battle, 1);
                double tEnd = 150;
                for (int step = 0; step < 150 * 30; step++)
                {
                    ai.Update(Dt);
                    battle.Step(Dt);
                    int nb = 0, nk = 0;
                    foreach (var e in battle.Events)
                    {
                        if (e is BlastEvent) nb++;
                        else if (e is DeathEvent de && battle.Get(de.AgentId) is { Team: 1 }) nk++;
                    }
                    if (nb > 0) { blasts += nb; blastKills += nk; }
                    if (Count(battle, 0) == 0 || Count(battle, 1) == 0) { tEnd = battle.Time; break; }
                }
                int b1 = Count(battle, 0), r1 = Count(battle, 1);
                bS += b1; bI += b0; rS += r1; rI += r0; endSum += tEnd;
                if (b1 > 0 && r1 == 0) bw++; else if (r1 > 0 && b1 == 0) rw++; else dr++;
            }
            string bl = blueVariant == "default" ? blueKind : $"{blueKind}({blueVariant})";
            Log($"T{tier} {bl,-24} vs {redKind,-6} | {bCost,4:F0} {rCost,4:F0} | blue {bS,2}/{bI,-2} red {rS,2}/{rI,-2} | {bw}-{rw}-{dr} | {endSum / 3:F0}s{(blasts > 0 ? $" | blasts={blasts} redDeathsOnBlastFrames={blastKills}" : "")}");
        }

        /// <summary>推塔：3 队蓝军在无守军的情况下强拆一座正常开火的红方外塔（T3），看拆塔用时与存活。</summary>
        static void TowerPush()
        {
            Log("\n## Tower push (T3, 3 blue squads vs armed red outer tower, no defenders, 180s cap, 3 seeds)");
            var cases = new (string kind, string v)[] { ("siege", "default"), ("siege", "bulwark"), ("spear", "default"), ("raid", "default"), ("raid", "sapper"), ("archer", "default") };
            foreach (var (kind, v) in cases)
            {
                double tSum = 0; int killed = 0, surv = 0, init = 0;
                foreach (int seed in new[] { 11, 22, 33 })
                {
                    var terrain = new BoardTerrain(BoardMap.Half);
                    var armies = Scenario.RtsStarterArmies;
                    var plan = Deploy.DefaultPlan(armies, terrain, 48.0);
                    var (battle, _) = Scenario.SetupBattle(armies, null, seed: seed, distance: 48.0, plan: plan, terrain: terrain);
                    var moba = battle.Moba!;
                    foreach (var a in battle.Agents) { a.Alive = false; a.Gone = true; }
                    moba.ColossusNextCastTime = 1e9;
                    moba.Economy[0].Gold = 1e5; moba.Economy[0].TechTier = 3;
                    if (v != "default") moba.Loadouts[0].SetVariant(kind, v);
                    for (int k = 0; k < 3; k++) battle.TryTrainUnit(0, kind, -1);
                    var ai = new AI(battle) { AutoMacroTeam0 = false, AutoMacroTeam1 = false };
                    var groups = Groups.All.ToList();
                    ai.SetStance(0, groups, UnitStance.Aggressive);
                    var tower = moba.Structures.First(st => st.Id == "tower_1_w1");
                    ai.SetMobaOrder(0, groups, MobaOrderKind.AttackStruct, tower.Id, tower.Cx, tower.Cz);
                    init += Count(battle, 0);
                    double t = 180;
                    for (int step = 0; step < 180 * 30; step++)
                    {
                        ai.Update(Dt); battle.Step(Dt);
                        if (tower.Destroyed) { t = battle.Time; killed++; break; }
                        if (Count(battle, 0) == 0) { t = 180; break; }
                    }
                    tSum += t; surv += Count(battle, 0);
                }
                Log($"T3 {(v == "default" ? kind : $"{kind}({v})"),-22} | towers killed {killed}/3 | avg time {tSum / 3:F0}s | survivors {surv}/{init}");
            }
        }

        /// <summary>原地架枪：防守方 Guard 姿态站在自家外塔后不动，进攻方骑兵 Aggressive 冲塔。对照组 = 同站位的攻城步兵。</summary>
        static void BracedSpears()
        {
            Log("\n## Braced defense: defender in Guard stance holding behind its own outer tower (towers disarmed), attacker raid charges that tower; 6 seeds, 120s cap");
            Log("cols: tier defender(team kind) vs attacker raid | def survivors/initial  atk survivors/initial | defWins-atkWins-draws | spearRoots");
            foreach (int tier in new[] { 1, 2, 3 })
                foreach (int defTeam in new[] { 0, 1 })
                    foreach (var defKind in new[] { "spear", "siege" })
                    {
                        int atkTeam = 1 - defTeam;
                        int dS = 0, dI = 0, aS = 0, aI = 0, dw = 0, aw = 0, dr = 0, roots = 0;
                        foreach (int seed in new[] { 11, 22, 33, 44, 55, 66 })
                        {
                            var terrain = new BoardTerrain(BoardMap.Half);
                            var armies = Scenario.RtsStarterArmies;
                            var plan = Deploy.DefaultPlan(armies, terrain, 48.0);
                            var (battle, _) = Scenario.SetupBattle(armies, null, seed: seed, distance: 48.0, plan: plan, terrain: terrain);
                            var moba = battle.Moba!;
                            foreach (var a in battle.Agents) { a.Alive = false; a.Gone = true; }
                            foreach (var s in moba.Structures) { s.Damage = 0; s.Range = 0; }
                            moba.ColossusNextCastTime = 1e9;
                            for (int t = 0; t <= 1; t++) { moba.Economy[t].Gold = 1e5; moba.Economy[t].TechTier = tier; }
                            for (int k = 0; k < 3; k++) { battle.TryTrainUnit(defTeam, defKind, -1); battle.TryTrainUnit(atkTeam, "raid", -1); }

                            var ai = new AI(battle) { AutoMacroTeam0 = false, AutoMacroTeam1 = false };
                            var groups = Groups.All.ToList();
                            ai.SetStance(defTeam, groups, UnitStance.Guard);
                            ai.SetStance(atkTeam, groups, UnitStance.Aggressive);
                            var defTower = moba.Structures.First(s => s.Id == (defTeam == 0 ? "tower_0_w1" : "tower_1_w1"));
                            ai.SetMobaOrder(atkTeam, groups, MobaOrderKind.AttackStruct, defTower.Id, defTower.Cx, defTower.Cz);

                            int d0 = Count(battle, defTeam), a0 = Count(battle, atkTeam);
                            for (int step = 0; step < 120 * 30; step++)
                            {
                                ai.Update(Dt);
                                battle.Step(Dt);
                                foreach (var e in battle.Events) if (e is SpearRootEvent) roots++;
                                if (Count(battle, 0) == 0 || Count(battle, 1) == 0) break;
                            }
                            int d1 = Count(battle, defTeam), a1 = Count(battle, atkTeam);
                            dS += d1; dI += d0; aS += a1; aI += a0;
                            if (d1 > 0 && a1 == 0) dw++; else if (a1 > 0 && d1 == 0) aw++; else dr++;
                        }
                        Log($"T{tier} {(defTeam == 0 ? "blue" : "red ")} {defKind,-6} vs {(atkTeam == 0 ? "blue" : "red ")} raid | def {dS,2}/{dI,-2} atk {aS,2}/{aI,-2} | {dw}-{aw}-{dr} | roots={roots}");
                    }
        }

        static int Count(Battle b, int team)
        {
            int c = 0;
            foreach (var a in b.Agents) if (a.Alive && !a.Gone && !a.Routed && a.Team == team) c++;
            return c;
        }

        // ─────────────────────────────────────────────────────────────
        // 3) 双 AI 完整对局
        // ─────────────────────────────────────────────────────────────
        static void FullMatches(int n)
        {
            double dmgScale = double.NaN, towerMul = 1.0, income = double.NaN;
            bool singleRule = false;
            var argv = Environment.GetCommandLineArgs();
            for (int i = 0; i < argv.Length - 1; i++)
            {
                // 解析失败时保持默认值（TryParse 失败会把 out 写成 0，曾导致伤害系数被误设为 0）
                if (argv[i] == "-probeDmgScale" && double.TryParse(argv[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ds) && ds > 0) dmgScale = ds;
                if (argv[i] == "-probeTowerMul" && double.TryParse(argv[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var tm) && tm > 0) towerMul = tm;
                if (argv[i] == "-probeIncome" && double.TryParse(argv[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ic) && ic > 0) income = ic;
                // 12-08：-probeRule single = 按单机人机规则跑（红方天剑让分 + 玩家方 PlayerEdge）；-probeEdgeHp / -probeEdgeArmor 覆盖玩家方加成（1 = 关）
                if (argv[i] == "-probeRule") singleRule = argv[i + 1] == "single";
                if (argv[i] == "-probeEdgeHp" && double.TryParse(argv[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var eh) && eh > 0) MobaState.PlayerEdgeHp = eh;
                if (argv[i] == "-probeEdgeArmor" && double.TryParse(argv[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ea) && ea > 0) MobaState.PlayerEdgeArmor = ea;
            }
            Log($"\n## Full AI-vs-AI matches (AutoMacroTeam0 = true), cap 900s, {n} seeds, rule={(singleRule ? $"single(edge hp×{MobaState.PlayerEdgeHp:F2} armor×{MobaState.PlayerEdgeArmor:F2})" : "symmetric")} DamageScale={(double.IsNaN(dmgScale) ? "default" : dmgScale.ToString("F2"))} towerDmgMul={towerMul:F2} income={(double.IsNaN(income) ? "default" : income.ToString("F2"))}");
            var allLife = new List<double>();
            var causeTot = new Dictionary<string, int>();
            var deathTot = new int[2]; var ultTot = new int[2];
            var wins = new int[3];
            var lens = new List<double>();
            for (int seed = 1; seed <= n; seed++)
            {
                var swm = System.Diagnostics.Stopwatch.StartNew();
                var terrain = new BoardTerrain(BoardMap.Half);
                var armies = Scenario.RtsStarterArmies;
                var plan = Deploy.DefaultPlan(armies, terrain, 48.0);
                var (battle, _) = Scenario.SetupBattle(armies, null, seed: seed, distance: 48.0, plan: plan, terrain: terrain);
                var moba = battle.Moba!;
                if (singleRule) battle.SetRuleMode(MobaRuleMode.StandardSinglePlayer);
                if (!double.IsNaN(dmgScale)) moba.DamageScale = dmgScale;
                if (!double.IsNaN(income)) moba.IncomeScale = income;
                foreach (var st in moba.Structures) st.Damage *= towerMul;
                var ai = new AI(battle) { AutoMacroTeam0 = true };
                var spawnAt = new Dictionary<int, double>();
                foreach (var a0 in battle.Agents) spawnAt[a0.Id] = 0.0;
                var cause = new Dictionary<string, int>();
                var towerTargets = new HashSet<int>();

                var trained = new[] { new Dictionary<string, int>(), new Dictionary<string, int>() };
                var deaths = new int[2];
                var ults = new int[2]; var ultHits = new int[2];
                var techAt = new double[2, 4];
                var firstTowerLost = new[] { -1.0, -1.0 };
                var towerLostTimes = new[] { new List<double>(), new List<double>() };
                int teles = 0, strikes = 0, strikeHits = 0; var teleTarget = new int[2];
                var capOwn = new double[2]; var capNeutral = 0.0;
                var popSum = new double[2]; var popMax = new int[2]; var bankSum = new double[2]; int samples = 0;
                var upkeepSecs = new double[2, 3];
                var meritCappedSecs = new double[2];
                var structHitBy = new double[2, 3]; // [atkTeam, 0=ranged-ish unknown,1=all,2=ult]
                int blasts = 0, roots = 0, slams = 0;
                var ev = new List<BattleEvent>();
                double nextSample = 1.0;

                for (int step = 0; step < 900 * 30 && battle.Winner == null; step++)
                {
                    // AI 决策阶段（如放天剑）产生的事件会在下一次 Step 开头被清空，先单独收集
                    int preN = battle.Events.Count;
                    ai.Update(Dt);
                    List<BattleEvent>? aiPhase = battle.Events.Count > preN ? battle.Events.GetRange(preN, battle.Events.Count - preN) : null;
                    battle.Step(Dt);
                    ev.Clear(); if (aiPhase != null) ev.AddRange(aiPhase); ev.AddRange(battle.Events); battle.DrainPendingEvents(ev);
                    // Step 外 EmitExternal 的事件同时进 Events 和 pending，按引用去重避免重复计数
                    if (aiPhase != null) { var seen = new HashSet<BattleEvent>(); ev.RemoveAll(x => !seen.Add(x)); }
                    towerTargets.Clear();
                    bool ultNow = false, colNow = false;
                    foreach (var e in ev)
                    {
                        if (e is TowerShotEvent ts0) towerTargets.Add(ts0.TargetId);
                        else if (e is CommanderUltimateEvent) ultNow = true;
                        else if (e is ColossusStrikeEvent) colNow = true;
                        else if (e is SpawnEvent se0) spawnAt[se0.AgentId] = battle.Time;
                    }
                    foreach (var e in ev)
                    {
                        if (e is DeathEvent dd)
                        {
                            string c;
                            if (dd.Killer != 0) { var k = battle.Get(dd.Killer); c = k != null && k.Troop.Special == "sapper" ? "sapper" : "units"; }
                            else if (towerTargets.Contains(dd.AgentId)) c = "tower";
                            else if (ultNow) c = "skyblade";
                            else if (colNow) c = "colossus";
                            else c = "other";
                            cause.TryGetValue(c, out int cc); cause[c] = cc + 1;
                            if (spawnAt.TryGetValue(dd.AgentId, out var t0)) allLife.Add(battle.Time - t0);
                        }
                        switch (e)
                        {
                            case UnitTrainedEvent ut:
                                trained[ut.Team].TryGetValue(ut.Kind, out int c); trained[ut.Team][ut.Kind] = c + ut.Count; break;
                            case DeathEvent de:
                                { var a = battle.Get(de.AgentId); if (a != null) deaths[a.Team]++; break; }
                            case CommanderUltimateEvent cu: ults[cu.Team]++; ultHits[cu.Team] += cu.HitCount; break;
                            case TechUpgradeEvent tu when !tu.Started: techAt[tu.Team, Math.Clamp(tu.NewTier, 0, 3)] = battle.Time; break;
                            case StructureHitEvent sh when sh.Destroyed && !sh.IsCrystal:
                                towerLostTimes[sh.Team].Add(battle.Time);
                                if (firstTowerLost[sh.Team] < 0) firstTowerLost[sh.Team] = battle.Time; break;
                            case ColossusTelegraphEvent ct:
                                teles++;
                                int p0 = 0, p1 = 0;
                                foreach (var a in battle.Agents)
                                    if (a.Alive && !a.Gone && (a.X - ct.X) * (a.X - ct.X) + (a.Z - ct.Z) * (a.Z - ct.Z) <= ct.Radius * ct.Radius) { if (a.Team == 0) p0++; else p1++; }
                                teleTarget[p0 >= p1 ? 0 : 1]++; break;
                            case ColossusStrikeEvent cs: strikes++; strikeHits += cs.HitCount; break;
                            case BlastEvent: blasts++; break;
                            case SpearRootEvent: roots++; break;
                            case HammerSlamEvent: slams++; break;
                        }
                    }
                    if (battle.Time >= nextSample)
                    {
                        nextSample += 1.0; samples++;
                        for (int t = 0; t <= 1; t++)
                        {
                            int pop = Count(battle, t);
                            popSum[t] += pop; popMax[t] = Math.Max(popMax[t], pop);
                            bankSum[t] += moba.Economy[t].Gold;
                            upkeepSecs[t, Math.Clamp(moba.Economy[t].UpkeepLevel, 0, 2)] += 1;
                            if (moba.Merit[t] >= MobaState.UltimateCost - 1e-6) meritCappedSecs[t] += 1;
                        }
                        foreach (var cp in moba.CapturePoints)
                        {
                            if (cp.Owner == 0) capOwn[0] += 1; else if (cp.Owner == 1) capOwn[1] += 1; else capNeutral += 1;
                        }
                    }
                }

                int win = battle.Winner ?? 2;
                wins[win]++;
                lens.Add(battle.Time);
                string Tr(int t) => string.Join(" ", Kinds.Select(k => $"{k}={(trained[t].TryGetValue(k, out var v) ? v : 0)}"));
                double S(int t) => Math.Max(1, samples);
                Log($"\n### seed {seed}: winner={(win == 2 ? "NONE(timeout)" : win == 0 ? "BLUE" : "RED")} at t={battle.Time:F0}s  (wall {swm.Elapsed.TotalSeconds:F0}s)");
                for (int t = 0; t <= 1; t++)
                {
                    var eco = moba.Economy[t];
                    var ts = moba.TeamStats[t];
                    Log($"  {(t == 0 ? "BLUE" : "RED ")} towersLost={moba.DestroyedTowers(t)}/4 at [{string.Join(",", towerLostTimes[t].Select(x => x.ToString("F0")))}] keepHp={moba.KeepOf(t)?.Hp:F0} " +
                        $"| T2@{techAt[t, 2]:F0} T3@{techAt[t, 3]:F0} | trained {Tr(t)} (total {eco.UnitsTrained}) deaths={deaths[t]} " +
                        $"| goldEarned={eco.TotalGoldEarned:F0} spent={eco.TotalGoldSpent:F0} avgBank={bankSum[t] / S(t):F0} " +
                        $"| pop avg={popSum[t] / S(t):F1} max={popMax[t]} upkeep%[0/1/2]={upkeepSecs[t, 0] * 100 / S(t):F0}/{upkeepSecs[t, 1] * 100 / S(t):F0}/{upkeepSecs[t, 2] * 100 / S(t):F0} " +
                        $"| ults={ults[t]} (hits {ultHits[t]}, kills {ts.UltimateKills}, ambushCrits {ts.AmbushCrits}) meritCapped={meritCappedSecs[t] * 100 / S(t):F0}% interrupts={ts.ColossusInterrupts} caps={ts.CapturePointsTaken} capShare={capOwn[t] * 100 / (3 * S(t)):F0}%");
                }
                foreach (var kv in cause) { causeTot.TryGetValue(kv.Key, out int ct); causeTot[kv.Key] = ct + kv.Value; }
                deathTot[0] += deaths[0]; deathTot[1] += deaths[1]; ultTot[0] += ults[0]; ultTot[1] += ults[1];
                Log($"  death causes: {string.Join(" ", cause.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}={kv.Value}"))}");
                Log($"  colossus telegraphs={teles} (aimed at blue={teleTarget[0]} red={teleTarget[1]}) strikes={strikes} hits={strikeHits} | sapperBlasts={blasts} spearRoots={roots} hammerSlams={slams} | neutralPointShare={capNeutral * 100 / (3 * Math.Max(1, samples)):F0}%");
            }
            Log($"\n## Full-match summary: BLUE {wins[0]} / RED {wins[1]} / timeout {wins[2]} ; length min/avg/max = {lens.Min():F0}/{lens.Average():F0}/{lens.Max():F0}s");
            allLife.Sort();
            int totalDeaths = causeTot.Values.Sum();
            Log($"## Pacing: deaths per side per match = {(deathTot[0] + deathTot[1]) / (2.0 * n):F0}, per side per minute = {(deathTot[0] + deathTot[1]) / 2.0 / (lens.Sum() / 60.0):F1}, " +
                $"unit lifetime median = {(allLife.Count > 0 ? allLife[allLife.Count / 2] : 0):F0}s mean = {(allLife.Count > 0 ? allLife.Average() : 0):F0}s, skyblades per side per match = {(ultTot[0] + ultTot[1]) / (2.0 * n):F1}");
            Log($"## Death causes overall: {string.Join(" ", causeTot.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}={kv.Value * 100.0 / Math.Max(1, totalDeaths):F0}%"))}");
        }
    }
}
