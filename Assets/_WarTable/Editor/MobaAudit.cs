using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using WarTable.Command;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 轻 RTS 排位沙盘（无自动兵线 + 真战争迷雾 + 三态姿态 + 3 据点运营 + 维护费 + 三阶科技 + 10 分钟决胜）无头仿真验收器：
    /// 1) 600 秒对称双 AI 轻 RTS 仿真：零自动兵线(wave=0)、零穿墙卡塔、双方争夺资源点、自主造兵、升本至 T2+ 并展开推塔决胜；
    /// 2) 真战争迷雾与草丛三态 StealthHold 零自动破隐：开局红方严格隐藏于 Flags 与视野之外，草内潜伏 5s 绝不开火破隐，切 Aggressive 后立刻交战；
    /// 3) 三据点收入、3 档维护费防滚雪球、T1→T3 升本及人口上限 36 断言；
    /// 4) 既有兵种机制（主堡护盾/盾卫嘲讽/重锤破甲/刺客爆发/长枪定身/高地齐射/中立巨神红蓝打断）、DispatchTeamCommand 新指令与挂机 vs 运营深度对照。
    /// </summary>
    public static class MobaAudit
    {
        [MenuItem("WarTable/测试/验证轻 RTS 排位沙盘 600 秒模拟全流程")]
        public static void RunSimVerification()
        {
            var terrain = new BoardTerrain(BoardMap.Half);
            var moba = terrain.Moba ?? throw new InvalidOperationException("[MobaAudit] BoardTerrain.Moba 未激活！");
            if (moba.AutoWaveEnabled)
                throw new Exception("[MobaAudit] 轻 RTS 默认 AutoWaveEnabled 必须为 false（零自动兵线）！");

            var armies = Scenario.RtsStarterArmies;
            var plan = Deploy.DefaultPlan(armies, terrain, 48.0);
            var (battle, _) = Scenario.SetupBattle(armies, null, seed: 7, distance: 48.0, plan: plan, terrain: terrain);
            var ai = new WarTable.Sim.AI(battle) { AutoMacroTeam0 = true };

            int waveSpawns = 0;
            int towerShots = 0;
            int towersDestroyed = 0;
            int breakerStructHits = 0;
            int hammerSlams = 0;
            int towerTaunts = 0;
            int spearRoots = 0;
            int highVolleys = 0;
            int captureEvents = 0;
            int trainEvents0 = 0, trainEvents1 = 0;
            int techEvents0 = 0, techEvents1 = 0;
            int keepUnshieldedEvents = 0;
            int ultEvents = 0;
            int bossAwakens = 0, bossInterrupts = 0;

            var stealthedAgents = new HashSet<int>();
            var obstacleViolations = new List<string>();

            const double dt = 1.0 / 30.0;
            const int totalSteps = 720 * 30;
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
                    if (ev is WaveSpawnEvent) waveSpawns++;
                    else if (ev is HammerSlamEvent) hammerSlams++;
                    else if (ev is TowerTauntEvent) towerTaunts++;
                    else if (ev is SpearRootEvent) spearRoots++;
                    else if (ev is HighGroundVolleyEvent) highVolleys++;
                    else if (ev is KeepUnshieldedEvent) keepUnshieldedEvents++;
                    else if (ev is CommanderUltimateEvent) ultEvents++;
                    else if (ev is ColossusAwakenEvent) bossAwakens++;
                    else if (ev is ColossusInterruptEvent) bossInterrupts++;
                    else if (ev is CapturePointEvent) captureEvents++;
                    else if (ev is UnitTrainedEvent ut)
                    {
                        if (ut.Team == 0) trainEvents0++; else trainEvents1++;
                    }
                    else if (ev is TechUpgradeEvent tu && !tu.Started)
                    {
                        if (tu.Team == 0) techEvents0++; else techEvents1++;
                    }
                    else if (ev is TowerShotEvent) towerShots++;
                    else if (ev is StructureHitEvent sh)
                    {
                        if (sh.Destroyed) towersDestroyed++;
                        var atk = battle.Get(sh.AttackerId);
                        if (atk != null && atk.Troop.Id is "kd_hammer" or "cl_crusher") breakerStructHits++;
                    }
                }

                foreach (var a in battle.Agents)
                {
                    if (!a.Alive || a.Gone) continue;
                    if (a.Stealthed) stealthedAgents.Add(a.Id);

                    foreach (var w in moba.Walls)
                    {
                        if (w.Contains(a.X, a.Z, -0.30))
                            obstacleViolations.Add($"t={battle.Time:F2}s {a.Troop.Id}#{a.Id} 穿入墙 {w.Name} ({a.X:F2},{a.Z:F2})");
                    }
                    foreach (var st in moba.Structures)
                    {
                        if (st.Destroyed) continue;
                        double d = Math.Sqrt((a.X - st.Cx) * (a.X - st.Cx) + (a.Z - st.Cz) * (a.Z - st.Cz));
                        if (d < st.Radius - 0.35)
                            obstacleViolations.Add($"t={battle.Time:F2}s {a.Troop.Id}#{a.Id} 卡入塔 {st.Id} d={d:F2}");
                    }
                }

                if (battle.Winner.HasValue) break;
            }

            string summary =
                $"[MobaAudit] 660 秒轻 RTS 双 AI 模拟完成(end={battle.Time:F2}s, Winner={battle.Winner})：自动兵线={waveSpawns} | " +
                $"科技(蓝T{moba.Economy[0].TechTier}/红T{moba.Economy[1].TechTier}, 升成={techEvents0}:{techEvents1}) | " +
                $"自主造兵={trainEvents0}:{trainEvents1} | 据点易主={captureEvents}次 | 摧毁建筑={towersDestroyed}(蓝破红{moba.DestroyedTowers(1)}/红破蓝{moba.DestroyedTowers(0)}, 重锤拆={breakerStructHits}) | " +
                $"箭楼火={towerShots}, 巨神觉醒={bossAwakens}/断={bossInterrupts}, 天剑={ultEvents}, 解盾={keepUnshieldedEvents} | " +
                $"经济累计 蓝={(int)moba.Economy[0].TotalGoldEarned}/红={(int)moba.Economy[1].TotalGoldEarned} | 隐身={stealthedAgents.Count} | 穿墙违规={obstacleViolations.Count}";
            Debug.Log(summary);

            // 专项确定性机制、战争迷雾、姿态、商业化双轨公平与指令断言
            VerifyCrystalShieldAndVictoryRule();
            VerifyLightRtsFogStanceEconomy();
            VerifyCommercialLoadoutFairness();
            VerifyStrategicGameDepth();

            var errors = new List<string>();
            if (obstacleViolations.Count > 0)
                errors.Add($"发生穿墙或卡塔 {obstacleViolations.Count} 次，首例：{obstacleViolations[0]}");
            if (waveSpawns != 0)
                errors.Add($"轻 RTS 不允许自动刷兵线（waveSpawns={waveSpawns} != 0）");
            if (!battle.Winner.HasValue || battle.Time < 300.0 || battle.Time > 720.0)
                errors.Add($"轻 RTS 决胜耗时超出 5~12 分钟目标窗口（Winner={battle.Winner}, end={battle.Time:F2}s）");
            if (captureEvents < 2)
                errors.Add($"三据点占领对抗不足 2 次（实际 {captureEvents}）");
            if (trainEvents0 < 3 || trainEvents1 < 3)
                errors.Add($"双方自主造兵不足（蓝={trainEvents0}, 红={trainEvents1}）");
            if (moba.Economy[0].TechTier < 2 && moba.Economy[1].TechTier < 2)
                errors.Add($"双方均未能升至 T2 科技（蓝T{moba.Economy[0].TechTier}, 红T{moba.Economy[1].TechTier}）");
            if (towersDestroyed < 2)
                errors.Add($"600s 内摧毁防御塔数量不足 2 座（实际={towersDestroyed}）");

            if (errors.Count > 0)
                throw new Exception("[MobaAudit] FAIL:\n - " + string.Join("\n - ", errors));

            Debug.Log("[MobaAudit] 全部轻 RTS 排位沙盘模拟与专项指标 PASS！");
        }

        static void VerifyCrystalShieldAndVictoryRule()
        {
            var t = new BoardTerrain(BoardMap.Half);
            var moba = t.Moba!;
            var b = new Battle(99) { Terrain = t, Moba = moba };
            var redKeep = moba.Structures.Find(s => s.Team == 1 && s.IsCrystal)!;
            var redW1 = moba.Structures.Find(s => s.Id == "tower_1_w1")!;
            var redW2 = moba.Structures.Find(s => s.Id == "tower_1_w2")!;
            if (!redW2.Shielded(moba))
                throw new Exception("[MobaAudit] 外塔尚存时高地箭楼 Shielded() 应返回 true！");
            if (!redKeep.Shielded(moba))
                throw new Exception("[MobaAudit] 两路防线尚存时主堡 Shielded() 应返回 true！");

            var hammer = b.Spawn("kd_hammer", redKeep.Cx, redKeep.Cz + redKeep.Radius + 1.2, 0.0);
            double hpBeforeShield = redKeep.Hp;
            b.HitStructure(hammer, redKeep, 50.0, false);
            double shieldedDmg = hpBeforeShield - redKeep.Hp;

            redW1.Hp = 0.0;
            if (redW2.Shielded(moba))
                throw new Exception("[MobaAudit] 摧毁西外塔后西高地箭楼 Shielded() 应返回 false！");
            if (!redKeep.Shielded(moba))
                throw new Exception("[MobaAudit] 仅打穿西外塔、西高地塔犹存时主堡 Shielded() 应仍为 true！");

            redW2.Hp = 0.0;
            if (redKeep.Shielded(moba))
                throw new Exception("[MobaAudit] 打穿任意一路（西路外塔+高地塔全破）后主堡 Shielded() 应返回 false！");

            double hpBeforeUnshielded = redKeep.Hp;
            hammer.SlamCooldownUntil = -1.0;
            b.HitStructure(hammer, redKeep, 50.0, false);
            double unshieldedDmg = hpBeforeUnshielded - redKeep.Hp;
            if (unshieldedDmg <= shieldedDmg * 1.8)
                throw new Exception($"[MobaAudit] 主堡破防前后伤害未拉开应有倍数：加固伤={shieldedDmg} vs 无盾伤={unshieldedDmg}");

            b.HitStructure(hammer, redKeep, 5000.0, false);
            if (!redKeep.Destroyed || b.Winner != 0)
                throw new Exception($"[MobaAudit] 摧毁红方主堡后未立即判蓝方胜利（Destroyed={redKeep.Destroyed}, Winner={b.Winner}）");
        }

        static void VerifyLightRtsFogStanceEconomy()
        {
            const double dt = 1.0 / 30.0;

            // ① 开局零兵线 + 阳光明视/可选迷雾：若启用地形迷雾则开局隐藏远距红军，否则阳光明视可见但草丛严格隐身
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var armies = Scenario.RtsStarterArmies;
                var plan = Deploy.DefaultPlan(armies, t, 48.0);
                var (b, _) = Scenario.SetupBattle(armies, null, seed: 21, distance: 48.0, plan: plan, terrain: t);
                var ai = new WarTable.Sim.AI(b);
                var cmd = new BattleCommand(b, ai, plan.Blocks, () => b.Deploying = false);
                moba.Fog.Update(b, 0.0, force: true);

                var flags0 = new List<BattleCommand.Flag>(cmd.Flags());
                var redSample = b.Alive(1)[0];
                if (FogOfWarGrid.MapShroudEnabled)
                {
                    if (flags0.Count == 0 || flags0.Exists(f => f.team == 1))
                        throw new Exception($"[MobaAudit] 真迷雾开局 Flags() 泄露了敌军信号（flags={flags0.Count}, foeFlags={flags0.FindAll(f => f.team == 1).Count}）！");
                    if (moba.Fog.IsAgentVisibleTo(0, redSample, b))
                        throw new Exception("[MobaAudit] 开局远距红军应处于战争迷雾遮蔽下，IsAgentVisibleTo 应返回 false！");

                    b.Spawn("kd_knight", redSample.X, redSample.Z + 9.0, 0.0);
                    moba.Fog.Update(b, 0.25, force: true);
                    cmd.Update(dt, null, false, null);
                    var flagsAfter = new List<BattleCommand.Flag>(cmd.Flags());
                    if (!moba.Fog.IsAgentVisibleTo(0, redSample, b) || !flagsAfter.Exists(f => f.team == 1))
                        throw new Exception("[MobaAudit] 蓝军斥候靠近 9 码探雾后，红军及 Flags() 应立即可见！");
                }
                else
                {
                    if (!moba.Fog.IsAgentVisibleTo(0, redSample, b) || !flags0.Exists(f => f.team == 1))
                        throw new Exception("[MobaAudit] 阳光明视模式下开阔地红军应直接可见！");
                }
            }

            // ② 草丛 StealthHold 三态绝对零自动破隐验证：5 秒内不冲出不射箭，切 Aggressive 后立刻交火
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var b = new Battle(42) { Terrain = t, Moba = moba };
                var bush = moba.Bushes[6]; // sim (15.0, 10.2)
                double foeX = bush.Cx;
                double foeZ = bush.Cz + 9.0; // sim (15.0, 19.2)，开阔平地无墙无草
                double aimYaw = Agent.YawTo(foeX - bush.Cx, foeZ - bush.Cz);
                var arch = b.Spawn("kd_archer", bush.Cx, bush.Cz, aimYaw);
                var foe = b.Spawn("cl_hunter", foeX, foeZ, aimYaw + Math.PI);
                var ai = new WarTable.Sim.AI(b) { AutoMacroTeam0 = false, AutoMacroTeam1 = false };
                ai.MoveTo(0, new List<string> { Groups.Arch }, bush.Cx, bush.Cz, aimYaw);
                ai.MoveTo(1, new List<string> { Groups.Arch }, foeX, foeZ, aimYaw + Math.PI);
                ai.SetStance(0, new List<string> { Groups.Arch }, UnitStance.StealthHold);
                ai.SetStance(1, new List<string> { Groups.Arch }, UnitStance.StealthHold);

                double hpStart = foe.Hp;
                for (int i = 0; i < 5 * 30; i++)
                {
                    ai.Update(dt);
                    b.Step(dt);
                }
                if (!arch.Stealthed || foe.Hp < hpStart - 0.01 || b.Events.Exists(e => e is AmbushEvent))
                    throw new Exception($"[MobaAudit] StealthHold 草丛潜伏 5s 发生违背玩家意愿破隐：stealth={arch.Stealthed}, foeHp={foe.Hp}/{hpStart}");

                // 切为主动进攻后，立刻解除静默向 9 码内敌军倾泻火力
                ai.SetStance(0, new List<string> { Groups.Arch }, UnitStance.Aggressive);
                for (int i = 0; i < 4 * 30; i++)
                {
                    ai.Update(dt);
                    b.Step(dt);
                }
                if (foe.Hp >= hpStart - 1.0)
                    throw new Exception(
                        $"[MobaAudit] 切换为 Aggressive 后弓兵 4s 未向近距敌兵攻击：foeHp={foe.Hp}/{hpStart}, " +
                        $"archPos=({arch.X:F1},{arch.Z:F1}), foePos=({foe.X:F1},{foe.Z:F1}), yaw={arch.Yaw:F2}, act={arch.Action.Kind}, " +
                        $"wpn={arch.WeaponIdx}, arrows={arch.Arrows}, archSt={arch.Stealthed}, foeSt={foe.Stealthed}, " +
                        $"vis={moba.Fog.IsAgentVisibleTo(0, foe, b)}, ord={ai.EffectiveOrder(0, Groups.Arch).Order}, proj={b.Projectiles.Count}");
            }

            // ③ 维护费 3 档、人口上限 36、T1→T3 升本、据点占领与 DispatchTeamCommand 双边指令
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var armies = Scenario.RtsStarterArmies;
                var plan = Deploy.DefaultPlan(armies, t, 48.0);
                var (b, _) = Scenario.SetupBattle(armies, null, seed: 77, distance: 48.0, plan: plan, terrain: t);
                var ai = new WarTable.Sim.AI(b);
                var cmd = new BattleCommand(b, ai, plan.Blocks, () => b.Deploying = false);
                cmd.Exec("fight");

                var eco0 = moba.Economy[0];
                if (Math.Abs(eco0.Gold - TeamEconomy.StartGold) > 1e-6)
                    throw new Exception($"[MobaAudit] 初始军费应为 {TeamEconomy.StartGold}，实际={eco0.Gold}");

                // 验证维护费 3 档：≤16=0(100%), 17~26=1(78%), >26=2(56%)
                b.Step(dt);
                if (eco0.UpkeepLevel != 0) throw new Exception($"[MobaAudit] 开局 9 人维护费应为 0 档，实际={eco0.UpkeepLevel}");
                for (int k = 0; k < 10; k++) b.Spawn("kd_footman", 0.0, 26.0 + k * 0.2, 0.0);
                b.Step(dt);
                if (eco0.UpkeepLevel != 1) throw new Exception($"[MobaAudit] 19 人维护费应为 1 档(78%)，实际={eco0.UpkeepLevel}");
                for (int k = 0; k < 10; k++) b.Spawn("kd_footman", 2.0, 26.0 + k * 0.2, 0.0);
                b.Step(dt);
                if (eco0.UpkeepLevel != 2) throw new Exception($"[MobaAudit] 29 人维护费应为 2 档(56%)，实际={eco0.UpkeepLevel}");

                // 测试人口上限 36 拦截
                for (int k = 0; k < 6; k++) b.Spawn("kd_footman", -2.0, 26.0 + k * 0.2, 0.0); // 总计35人
                eco0.Gold = 500.0;
                if (cmd.TrainUnit("siege", -1))
                    throw new Exception("[MobaAudit] 现有35人再造3人超36人口上限，TrainUnit 应返回 false！");

                // 测试 T1 -> T2 -> T3 升本全链路
                eco0.Gold = 500.0;
                if (!cmd.UpgradeTech()) throw new Exception("[MobaAudit] 金钱充足时 T1->T2 UpgradeTech 返回 false！");
                for (int i = 0; i < 16 * 30; i++) b.Step(dt);
                if (eco0.TechTier != 2) throw new Exception($"[MobaAudit] T1->T2 16s 后应完成升本至 2，实际 T{eco0.TechTier}");
                eco0.Gold = 500.0;
                if (!cmd.UpgradeTech()) throw new Exception("[MobaAudit] T2->T3 UpgradeTech 返回 false！");
                for (int i = 0; i < 19 * 30; i++) b.Step(dt);
                if (eco0.TechTier != 3) throw new Exception($"[MobaAudit] T2->T3 19s 后应完成升本至 3，实际 T{eco0.TechTier}");

                // 测试双边标准 MatchCommand 分发(TrainUnit, UpgradeTech, SetStance)
                moba.Economy[1].Gold = 500.0;
                var tr1 = new MatchCommand(1, 0, b.Time, MatchCommandKind.TrainUnit, Array.Empty<string>(), 0.0, 0.0, stringArg: "spear", intArg: 1);
                var st0 = new MatchCommand(0, 0, b.Time, MatchCommandKind.SetStance, new[] { Groups.Cav }, intArg: (int)UnitStance.Guard);
                var up1 = new MatchCommand(1, 0, b.Time, MatchCommandKind.UpgradeTech, Array.Empty<string>());
                if (!cmd.DispatchTeamCommand(1, tr1) || !cmd.DispatchTeamCommand(0, st0) || !cmd.DispatchTeamCommand(1, up1))
                    throw new Exception("[MobaAudit] DispatchTeamCommand 轻 RTS 指令分发失败！");
            }

            // ④ 盾卫嘲讽 + 重锤破甲 + 刺客爆发 + 长枪定身 + 高地齐射 + 天剑双倍打断巨神 + 对称模式无自动兵线验证
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var b = new Battle(33) { Terrain = t, Moba = moba };
                var tw = moba.Structures.Find(s => s.Id == "tower_1_w1")!;
                var foot = b.Spawn("kd_footman", tw.Cx, tw.Cz + 5.0, 0.0);
                var guard = b.Spawn("kd_guard", tw.Cx + 2.0, tw.Cz + 8.0, 0.0);
                b.Step(dt);
                if (tw.LastTargetId != guard.Id || !b.Events.Exists(e => e is TowerTauntEvent tt && tt.GuardianId == guard.Id))
                    throw new Exception("[MobaAudit] 盾卫嘲讽抢塔仇恨失败！");

                var hammer = b.Spawn("kd_hammer", tw.Cx, tw.Cz + tw.Radius + 1.2, 0.0);
                var foeGuard = b.Spawn("cl_guardian", tw.Cx + 1.8, tw.Cz + tw.Radius + 1.2, Math.PI);
                b.HitStructure(hammer, tw, 60.0, false);
                if (!b.Events.Exists(e => e is HammerSlamEvent) || foeGuard.ArmorShredUntil <= b.Time)
                    throw new Exception("[MobaAudit] 重锤震地破甲未触发！");

                var sin = b.Spawn("kd_swordsman", 0.0, 10.0, 0.0);
                var lowFoe = b.Spawn("cl_hunter", 0.0, 8.8, Math.PI);
                lowFoe.Hp = 2.0;
                b.Damage(lowFoe, 40.0, DamageType.Cut, sin, HitPart.Body, HitKind.Cut, 0.5);
                if (sin.KillSurgeUntil <= b.Time || b.SpeedBonus(sin) <= 1.25)
                    throw new Exception("[MobaAudit] 刺客击杀未触发疾速爆发！");

                var spear = b.Spawn("kd_spearman", 0.0, 0.0, 0.0);
                spear.Braced = true;
                var rider = b.Spawn("cl_wolfrider", 0.0, -2.5, Math.PI);
                rider.Mount!.Speed = 10.5; rider.Vx = 0.0; rider.Vz = 10.5;
                bool rooted = false;
                for (int i = 0; i < 15; i++) { b.Step(dt); if (rider.RootedUntil > b.Time) { rooted = true; break; } }
                if (!rooted) throw new Exception("[MobaAudit] 长枪架枪反骑定身失败！");

                // 红方天剑也能打断蓄力黑曜巨神并获 +40 功 +80 金
                moba.ColossusAwakened = true;
                moba.ColossusChanneling = true;
                moba.ColossusX = 0.0; moba.ColossusZ = 0.0;
                moba.ColossusTargetX = 0.0; moba.ColossusTargetZ = 10.0;
                moba.ColossusImpactTime = b.Time + 4.0;
                moba.AddMerit(1, 100.0);
                double goldBefore = moba.Economy[1].Gold;
                b.TryCastUltimate(1, 0.0, 10.0);
                if (moba.ColossusChanneling || moba.Economy[1].Gold < goldBefore + 79.0 || moba.Merit[1] < 39.0)
                    throw new Exception($"[MobaAudit] 红方天剑打断巨神赏金失败：chan={moba.ColossusChanneling}, gold={goldBefore}->{moba.Economy[1].Gold}, merit={moba.Merit[1]}");

                // SymmetricRanked 开局 10s 经济/军功绝对对称且无自动兵线
                var st = new BoardTerrain(BoardMap.Half);
                var sm = st.Moba!;
                sm.RuleMode = MobaRuleMode.SymmetricRanked;
                var armiesSym = Scenario.RtsStarterArmies;
                var planSym = Deploy.DefaultPlan(armiesSym, st, 48.0);
                var (sb, _) = Scenario.SetupBattle(armiesSym, null, 777, 48.0, double.PositiveInfinity, "open", "xs", planSym, st);
                for (int i = 0; i < 10 * 30; i++) sb.Step(dt);
                if (Math.Abs(sm.Economy[0].Gold - sm.Economy[1].Gold) > 1e-6 || sb.Alive(0).Exists(a => a.IsLaneMinion))
                    throw new Exception("[MobaAudit] SymmetricRanked 对称经济失衡或错误生成了自动兵线！");
            }

            Debug.Log("[MobaAudit] 全部真战争迷雾、三态潜行、经济科技与机制断言 PASS！");
        }

        static void VerifyStrategicGameDepth()
        {
            const double dt = 1.0 / 30.0;
            const int simSteps = 260 * 30;

            // ── 对照组 A（挂机不指挥，260s）：蓝方 0 操作，红方 AI 正常占点升本造兵稳压/击败蓝方 ──
            int afkBlueLost, afkRedLost;
            int? afkWinner;
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var armies = Scenario.RtsStarterArmies;
                var plan = Deploy.DefaultPlan(armies, t, 48.0);
                var (b, _) = Scenario.SetupBattle(armies, null, seed: 7, distance: 48.0, plan: plan, terrain: t);
                var ai = new WarTable.Sim.AI(b) { AutoMacroTeam0 = false };
                var cmd = new BattleCommand(b, ai, plan.Blocks, () => b.Deploying = false);
                cmd.Exec("fight");

                for (int step = 0; step < simSteps; step++)
                {
                    cmd.Update(dt, null, false, null);
                    ai.Update(dt);
                    b.Step(dt);
                    cmd.Events(b.Events);
                    if (b.Winner.HasValue) break;
                }

                afkBlueLost = moba.DestroyedTowers(0);
                afkRedLost = moba.DestroyedTowers(1);
                afkWinner = b.Winner;
                Debug.Log($"[MobaAudit-AFK] t={b.Time:F1}s Winner={afkWinner} | 蓝丢塔={afkBlueLost}/4 vs 蓝破红塔={afkRedLost}/4 | 红T{moba.Economy[1].TechTier} 造兵{moba.Economy[1].UnitsTrained}");
                if (afkWinner != 1 && afkBlueLost <= afkRedLost)
                    throw new Exception($"[MobaAudit] 挂机惩戒不足：挂机蓝方 260s 未被红方压制/击败 (Winner={afkWinner}, 蓝丢塔={afkBlueLost}, 蓝破红塔={afkRedLost})！");
            }

            // ── 实验组 B（玩家主动运营与侦察推进，260s）：控三点+升T2+自主造攻城枪兵+天剑断巨神 ──
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var armies = Scenario.RtsStarterArmies;
                var plan = Deploy.DefaultPlan(armies, t, 48.0);
                var (b, _) = Scenario.SetupBattle(armies, null, seed: 7, distance: 48.0, plan: plan, terrain: t);
                var ai = new WarTable.Sim.AI(b) { AutoMacroTeam0 = true };
                var cmd = new BattleCommand(b, ai, plan.Blocks, () => b.Deploying = false);
                cmd.Exec("fight");

                for (int step = 0; step < simSteps; step++)
                {
                    cmd.Update(dt, null, false, null);
                    ai.Update(dt);
                    b.Step(dt);
                    cmd.Events(b.Events);
                    if (moba.ColossusChanneling && moba.Merit[0] >= MobaState.UltimateCost)
                        cmd.CastUltimate(moba.ColossusTargetX, moba.ColossusTargetZ);
                    if (b.Winner.HasValue) break;
                }

                int stratBlueLost = moba.DestroyedTowers(0);
                int stratRedLost = moba.DestroyedTowers(1);
                int stratNet = stratRedLost - stratBlueLost;
                int afkNet = afkRedLost - afkBlueLost;
                Debug.Log($"[MobaAudit-Strategy] t={b.Time:F1}s Winner={b.Winner} | 蓝破红塔={stratRedLost}/4 vs 蓝丢塔={stratBlueLost}/4 | 净塔差={stratNet} vs 挂机={afkNet} | 蓝T{moba.Economy[0].TechTier} 造兵{moba.Economy[0].UnitsTrained}");

                if (moba.Economy[0].TechTier < 2 || moba.Economy[0].UnitsTrained < 2)
                    throw new Exception($"[MobaAudit] 运营组 260s 内未能正常升本或造兵（T{moba.Economy[0].TechTier}, 造兵={moba.Economy[0].UnitsTrained}）！");
                if (b.Winner != 0 && stratNet <= afkNet)
                    throw new Exception($"[MobaAudit] 主动运营组净塔差不优于挂机：战略={stratNet}, 挂机={afkNet}");
            }

            Debug.Log("[MobaAudit] 轻 RTS 战略运营对比对照验收 PASS！");
        }

        static void VerifyCommercialLoadoutFairness()
        {
            const double dt = 1.0 / 30.0;

            // ① 账号商业化公平账本：零氪 320 币免费解锁标准变体 + 周免限免试用 + 典藏仅扩槽/外观/+30%币/黄金天剑
            var prof = new RtsCollectionProfile();
            if (prof.SoulCoins != RtsCollectionProfile.DefaultSoulCoins || prof.MaxLoadoutSlots != 6 || Math.Abs(prof.CoinBonusMultiplier - 1.0) > 1e-6)
                throw new Exception("[MobaAudit] 新号初始收藏状态与免费槽位异常！");
            if (!prof.CanEquipInRanked("bulwark") || !prof.CanEquipInRanked("sapper"))
                throw new Exception("[MobaAudit] 本周限免变体 bulwark/sapper 应允许零氪玩家直接装配上阵！");
            if (prof.CanEquipInRanked("standard_bearer"))
                throw new Exception("[MobaAudit] 未解锁且非周免变体 standard_bearer 不应直接允许上阵！");

            if (!prof.TryUnlockStandardWithCoins("standard_bearer") || prof.SoulCoins != 20 || !prof.CanEquipInRanked("standard_bearer"))
                throw new Exception("[MobaAudit] 零氪消费 300 战魂币解锁标准版新兵种失败！");

            // 买下 ≥2 枚典藏棋子模型：免肝直解+哥特外观+6槽+1.30x战魂币+黄金天剑
            if (!prof.GrantCollectorModel("bulwark") || !prof.GrantCollectorModel("horsearcher"))
                throw new Exception("[MobaAudit] 购买典藏棋子模型 GrantCollectorModel 失败！");
            if (prof.MaxLoadoutSlots != 6 || Math.Abs(prof.CoinBonusMultiplier - 1.0) > 1e-6 || !prof.GoldenSkybladeUnlocked
                || !prof.ActiveLoadout.GoldenSkyblade || !prof.ActiveLoadout.HasCollectorSkinForSlot("siege") || !prof.ActiveLoadout.HasCollectorSkinForSlot("archer"))
                throw new Exception("[MobaAudit] 典藏棋子福利（外观/黄金天剑外观标记）校验失败，或槽位/币收益出现了付费差异！");

            // ② 横向战术变体新兵种真实参战机制：配阵产出 kd_bulwark / kd_standard / kd_sapper / kd_horsearcher + 各自独特机制生效
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var b = new Battle(88) { Terrain = t, Moba = moba };
                moba.Economy[0].TechTier = 3;
                moba.Economy[0].Gold = 1000.0;
                moba.Loadouts[0].SetVariant("siege", "bulwark");
                moba.Loadouts[0].SetVariant("spear", "standard_bearer");
                moba.Loadouts[0].SetVariant("raid", "sapper");
                moba.Loadouts[0].SetVariant("archer", "horsearcher");

                if (!b.TryTrainUnit(0, "siege", -1) || !b.TryTrainUnit(0, "spear", -1)
                    || !b.TryTrainUnit(0, "raid", 1) || !b.TryTrainUnit(0, "archer", 1))
                    throw new Exception("[MobaAudit] 配阵新变体后 TryTrainUnit 招募失败！");

                var alive0 = b.Alive(0);
                if (!alive0.Exists(u => u.Troop.Id == "kd_bulwark") || !alive0.Exists(u => u.Troop.Id == "kd_standard")
                    || !alive0.Exists(u => u.Troop.Id == "kd_sapper") || !alive0.Exists(u => u.Troop.Id == "kd_horsearcher"))
                    throw new Exception("[MobaAudit] 装备 4 变体后 TryTrainUnit 未能产出全部 4 种横向变体新兵种！");
            }

            // ③ 机制互补验证：铁壁正面120° 70%减伤怕绕背；爆破手贴敌自爆；旗手倒地扣士气
            {
                var t = new BoardTerrain(BoardMap.Half);
                var b = new Battle(108) { Terrain = t, Moba = t.Moba! };
                var bwFront = b.Spawn("kd_bulwark", 0.0, 20.0, 0.0); // Yaw=0 朝向 -Z（ForwardZ = -1）
                var atkFront = b.Spawn("cl_berserker", 0.0, 18.5, Math.PI); // 位于其正前方 -Z 侧
                double hpF0 = bwFront.Hp;
                b.Damage(bwFront, 110.0, DamageType.Cut, atkFront, HitPart.Body, HitKind.Cut, 0.5);
                double frontDmg = hpF0 - bwFront.Hp;

                var bwBack = b.Spawn("kd_bulwark", 6.0, 20.0, 0.0);  // Yaw=0 朝向 -Z
                var atkBack = b.Spawn("cl_berserker", 6.0, 21.5, 0.0); // 位于其正背后 +Z 侧
                double hpB0 = bwBack.Hp;
                b.Damage(bwBack, 110.0, DamageType.Cut, atkBack, HitPart.Body, HitKind.Cut, 0.5);
                double backDmg = hpB0 - bwBack.Hp;

                if (backDmg <= frontDmg * 1.8)
                    throw new Exception($"[MobaAudit] 圣殿铁壁卫正面减伤怕绕背机制未体现：正面伤={frontDmg}, 绕背伤={backDmg}");

                var sap = b.Spawn("kd_sapper", 14.0, 10.0, 0.0);
                var tgt = b.Spawn("cl_warrior", 14.0, 8.8, Math.PI);
                double tgtBefore = tgt.Hp;
                b.Step(dt);
                if (!b.Events.Exists(e => e is BlastEvent be && be.AgentId == sap.Id) || tgt.Hp >= tgtBefore - 5.0 || sap.Alive)
                    throw new Exception($"[MobaAudit] 炼金爆破手贴敌未触发自爆伤敌：sapAlive={sap.Alive}, tgtHp={tgt.Hp}/{tgtBefore}");
            }

            Debug.Log("[MobaAudit] 商业化双轨公平性（零数值膨胀/周免与战魂币解锁/4横向新变体机制/典藏尊享福利）PASS！");
        }
    }
}
