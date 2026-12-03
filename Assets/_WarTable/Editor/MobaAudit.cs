using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using WarTable.Command;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 1.4× 超大地图 MOBA 策略沙盘 180 秒全自动无头仿真验收器：
    /// 强制验证完整推塔攻城玩法与 6 大兵种机制、沙盘点指指令及指挥官天剑大招：
    /// 1) 零穿墙 & 零卡入未毁箭楼/主堡建筑柱体；
    /// 2) 完整推塔攻城节奏：主堡周期出兵线 >= 2 波、不在 45s 前全歼早退、拆毁 >= 2 座塔且重锤实打拆塔 + 震地破甲生效；
    /// 3) 盾卫嘲讽吸稳箭楼仇恨、草丛隐身与多轮破隐暴击、补给营拾取与中央战旗争夺、前 35s 三区均衡交火；
    /// 4) 确定性专项子测试：全歼不提前判胜 / 4 类沙盘点指指令 / 天剑破界大招 / 长枪反骑定身 / 高地弓手破甲齐射 / 刺客击杀爆发。
    /// </summary>
    public static class MobaAudit
    {
        [MenuItem("WarTable/测试/验证 180 秒 MOBA 策略模拟全流程")]
        public static void RunSimVerification()
        {
            var terrain = new BoardTerrain(BoardMap.Half);
            var moba = terrain.Moba ?? throw new InvalidOperationException("[MobaAudit] BoardTerrain.Moba 未激活！");

            var plan = Deploy.DefaultPlan(Scenario.DefaultArmies, terrain, 48.0);
            var (battle, _) = Scenario.SetupBattle(Scenario.DefaultArmies, null, seed: 7, distance: 48.0, plan: plan, terrain: terrain);
            var ai = new WarTable.Sim.AI(battle);
            var allGroups = new List<string>(Groups.All);
            ai.SetOrder(0, allGroups, Orders.Auto, 0, 0, 0);
            ai.SetOrder(1, allGroups, Orders.Auto, 0, 0, 0);

            int waveSpawns = 0;
            int towerShots = 0;
            int towersDestroyed = 0;
            int breakerStructHits = 0;
            int hammerSlams = 0;
            int towerTaunts = 0;
            int spearRoots = 0;
            int highVolleys = 0;
            int ambushEvents = 0;
            int runePickups = 0;
            int altarCaptures = 0;
            int keepUnshieldedEvents = 0;
            int ultEvents = 0;
            double maxAltarAbsProgress = 0.0;

            int westCombat25s = 0;
            int eastCombat25s = 0;
            int jungleCombat25s = 0;

            var stealthedAgents = new HashSet<int>();
            var obstacleViolations = new List<string>();

            const double dt = 1.0 / 30.0;
            const int totalSteps = 180 * 30;
            for (int step = 0; step < totalSteps; step++)
            {
                ai.Update(dt);
                battle.Step(dt);

                maxAltarAbsProgress = Math.Max(maxAltarAbsProgress, Math.Abs(moba.Altar.Progress));

                foreach (var ev in battle.Events)
                {
                    double ex = double.NaN, ez = double.NaN;
                    if (ev is WaveSpawnEvent) waveSpawns++;
                    else if (ev is HammerSlamEvent) hammerSlams++;
                    else if (ev is TowerTauntEvent) towerTaunts++;
                    else if (ev is SpearRootEvent) spearRoots++;
                    else if (ev is HighGroundVolleyEvent) highVolleys++;
                    else if (ev is KeepUnshieldedEvent) keepUnshieldedEvents++;
                    else if (ev is CommanderUltimateEvent) ultEvents++;
                    else if (ev is TowerShotEvent ts)
                    {
                        towerShots++;
                        ex = ts.ToX; ez = ts.ToZ;
                    }
                    else if (ev is StructureHitEvent sh)
                    {
                        if (sh.Destroyed) towersDestroyed++;
                        var atk = battle.Get(sh.AttackerId);
                        if (atk != null && atk.Troop.Id is "kd_hammer" or "cl_crusher") breakerStructHits++;
                        ex = sh.X; ez = sh.Z;
                    }
                    else if (ev is AmbushEvent ab)
                    {
                        ambushEvents++;
                        ex = ab.X; ez = ab.Z;
                    }
                    else if (ev is RunePickupEvent) runePickups++;
                    else if (ev is AltarCaptureEvent) altarCaptures++;
                    else if (ev is HitEvent he && he.Attacker > 0)
                    {
                        ex = he.X; ez = he.Z;
                    }

                    if (!double.IsNaN(ex) && battle.Time <= 35.0)
                    {
                        double ux = -ex;
                        if (ux < -25.0) westCombat25s++;
                        else if (ux > 25.0) eastCombat25s++;
                        else if (Math.Abs(ux) <= 25.0 && Math.Abs(ez) <= 22.0) jungleCombat25s++;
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
                $"[MobaAudit] 180 秒模拟完成(end={battle.Time:F2}s, Winner={battle.Winner})：兵线={waveSpawns}波 | 箭楼开火={towerShots} | " +
                $"摧毁建筑={towersDestroyed}(重锤拆塔={breakerStructHits}, 震地破甲={hammerSlams}) | 盾卫嘲讽={towerTaunts} | 长枪定身={spearRoots} | 高地齐射={highVolleys} | " +
                $"草丛隐身={stealthedAgents.Count}人/破隐暴击={ambushEvents}次 | 补给营={runePickups}次/战旗占领={altarCaptures}次(峰值={maxAltarAbsProgress:F2}) | " +
                $"天剑={ultEvents}次/解盾={keepUnshieldedEvents} | 前35s三区交火(西={westCombat25s}, 野={jungleCombat25s}, 东={eastCombat25s}) | 穿墙违规={obstacleViolations.Count}次";
            Debug.Log(summary);

            // 专项确定性机制与指令断言
            VerifyCrystalShieldAndVictoryRule();
            VerifyNewMobaMechanicsAndCommands();

            var errors = new List<string>();
            if (obstacleViolations.Count > 0)
                errors.Add($"发生穿墙或卡塔 {obstacleViolations.Count} 次，首例：{obstacleViolations[0]}");
            if (battle.Winner.HasValue && battle.Time < 45.0)
                errors.Add($"对局过早结束（t={battle.Time:F2}s < 45s），未充分展开推塔节奏");
            if (waveSpawns < 2)
                errors.Add($"主堡兵线出兵波次不足 2 波（实际 {waveSpawns}）");
            if (towerShots < 25)
                errors.Add($"箭楼开火次数不足 25 次（实际 {towerShots}）");
            if (towersDestroyed < 2)
                errors.Add($"摧毁防御塔数量不足 2 座（实际={towersDestroyed}, 重锤拆塔命中={breakerStructHits}）");
            if (breakerStructHits < 3)
                errors.Add($"重锤攻城拆塔命中次数不足 3 次（实际={breakerStructHits}）");
            if (hammerSlams < 2)
                errors.Add($"重锤震地破甲触发不足 2 次（实际={hammerSlams}）");
            if (towerTaunts < 1)
                errors.Add($"盾卫抗塔嘲讽事件未触发（实际={towerTaunts}）");
            if (stealthedAgents.Count < 4)
                errors.Add($"草丛隐身人数不足 4 人（实际 {stealthedAgents.Count}）");
            if (ambushEvents < 2)
                errors.Add($"破隐伏击暴击次数不足 2 次（实际 {ambushEvents}）");
            if (runePickups < 1)
                errors.Add($"未拾取河道战备补给营（实际 {runePickups}）");
            if (altarCaptures < 1 && maxAltarAbsProgress < 0.4)
                errors.Add($"中央战旗高台争夺不充分（占领={altarCaptures}, 峰值进度={maxAltarAbsProgress:F2}）");
            if (westCombat25s < 5 || eastCombat25s < 5 || jungleCombat25s < 5)
                errors.Add($"前 35 秒未能实现西/野/东三区均衡交火（西={westCombat25s}, 野={jungleCombat25s}, 东={eastCombat25s}）");

            if (errors.Count > 0)
                throw new Exception("[MobaAudit] FAIL:\n - " + string.Join("\n - ", errors));

            Debug.Log("[MobaAudit] MOBA 全部策略与玩法升级指标 PASS！");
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

        static void VerifyNewMobaMechanicsAndCommands()
        {
            // ① 全歼不提前判胜，只有拆毁主堡才定胜负
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var b = new Battle(11) { Terrain = t, Moba = moba };
                var k0 = b.Spawn("kd_footman", 0.0, 20.0, 0.0);
                b.Spawn("cl_warrior", 0.0, -20.0, Math.PI);
                k0.Hp = 0; k0.Alive = false; k0.Gone = true;
                b.Step(1.0 / 30.0);
                if (b.Winner.HasValue)
                    throw new Exception($"[MobaAudit] MOBA 模式下全歼单方小兵不应直接判胜，实际 Winner={b.Winner}");
            }

            // ② 沙盘 4 类点指指令 + ③ 天剑破界大招
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var plan = Deploy.DefaultPlan(Scenario.DefaultArmies, t, 48.0);
                var (b, _) = Scenario.SetupBattle(Scenario.DefaultArmies, null, seed: 21, distance: 48.0, plan: plan, terrain: t);
                var ai = new WarTable.Sim.AI(b);
                var cmd = new BattleCommand(b, ai, plan.Blocks, () => b.Deploying = false);
                cmd.Exec("fight");

                var redW1 = moba.Structures.Find(s => s.Id == "tower_1_w1")!;
                var hasteRune = moba.Runes.Find(r => r.Id == "haste")!;
                hasteRune.Active = true;
                var bush = moba.Bushes[2];

                var mtStruct = cmd.MobaTargetAt(new P2(redW1.Cx, redW1.Cz)) ?? throw new Exception("[MobaAudit] 未识别敌方箭楼落点");
                var mtAltar = cmd.MobaTargetAt(new P2(moba.Altar.Cx, moba.Altar.Cz)) ?? throw new Exception("[MobaAudit] 未识别中央战旗落点");
                var mtRune = cmd.MobaTargetAt(new P2(hasteRune.Cx, hasteRune.Cz)) ?? throw new Exception("[MobaAudit] 未识别河道补给落点");
                var mtBush = cmd.MobaTargetAt(new P2(bush.Cx, bush.Cz)) ?? throw new Exception("[MobaAudit] 未识别草丛落点");

                cmd.ExecMobaOrder(Groups.Inf, mtStruct);
                cmd.ExecMobaOrder(Groups.Arch, mtAltar);
                cmd.ExecMobaOrder(Groups.Cav, mtRune);

                if (cmd.Intent(Groups.Inf)?.kind != "struct" || cmd.Intent(Groups.Arch)?.kind != "altar"
                    || cmd.Intent(Groups.Cav)?.kind != "rune")
                    throw new Exception("[MobaAudit] BattleCommand.Intent 返回的 MOBA 战术意图类型与派单不一致！");

                cmd.ExecMobaOrder(Groups.Arch, mtBush);
                if (cmd.Intent(Groups.Arch)?.kind != "bush")
                    throw new Exception("[MobaAudit] BattleCommand.Intent 覆盖为 AmbushBush 失败！");

                // 推进 1.5s 验证骑兵离 hasteRune 明显缩短
                var cav0 = b.Agents.Find(a => a.Team == 0 && a.Troop.Role == Role.Cavalry)!;
                double d0 = Math.Sqrt((cav0.X - hasteRune.Cx) * (cav0.X - hasteRune.Cx) + (cav0.Z - hasteRune.Cz) * (cav0.Z - hasteRune.Cz));
                for (int i = 0; i < 45; i++) { ai.Update(1.0 / 30.0); b.Step(1.0 / 30.0); }
                double d1 = Math.Sqrt((cav0.X - hasteRune.Cx) * (cav0.X - hasteRune.Cx) + (cav0.Z - hasteRune.Cz) * (cav0.Z - hasteRune.Cz));
                if (d1 >= d0 - 1.5)
                    throw new Exception($"[MobaAudit] Cav 收到 TakeRune 点指后未靠近补给营：d0={d0:F2} -> d1={d1:F2}");

                // 测试天剑大招
                moba.AddMerit(0, 100.0);
                double towerHpBefore = redW1.Hp;
                if (!cmd.CastUltimate(redW1.Cx, redW1.Cz))
                    throw new Exception("[MobaAudit] 军功满 100 时 CastUltimate 返回 false！");
                bool hasUltEv = b.Events.Exists(e => e is CommanderUltimateEvent cu && cu.Team == 0 && cu.HitStructure);
                if (!hasUltEv || redW1.Hp >= towerHpBefore || moba.Merit[0] > 1.0)
                    throw new Exception($"[MobaAudit] 天剑大招断言失败：hasUltEv={hasUltEv}, towerHp={towerHpBefore}->{redW1.Hp}, meritLeft={moba.Merit[0]}");
            }

            // ④ 盾卫嘲讽吸稳箭楼仇恨 + ⑤ 重锤震地破甲 + ⑥ 刺客击杀爆发
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var b = new Battle(33) { Terrain = t, Moba = moba };
                var tw = moba.Structures.Find(s => s.Id == "tower_1_w1")!;
                var foot = b.Spawn("kd_footman", tw.Cx, tw.Cz + 5.0, 0.0);
                var guard = b.Spawn("kd_guard", tw.Cx + 2.0, tw.Cz + 8.0, 0.0);
                b.Step(1.0 / 30.0);
                if (tw.LastTargetId != guard.Id || !b.Events.Exists(e => e is TowerTauntEvent tt && tt.GuardianId == guard.Id))
                    throw new Exception($"[MobaAudit] 盾卫未成功从近距离步兵手中抢下箭楼嘲讽仇恨！LastTargetId={tw.LastTargetId}, guard={guard.Id}, foot={foot.Id}");

                var hammer = b.Spawn("kd_hammer", tw.Cx, tw.Cz + tw.Radius + 1.2, 0.0);
                var foeGuard = b.Spawn("cl_guardian", tw.Cx + 1.8, tw.Cz + tw.Radius + 1.2, Math.PI);
                b.HitStructure(hammer, tw, 60.0, false);
                if (!b.Events.Exists(e => e is HammerSlamEvent) || foeGuard.ArmorShredUntil <= b.Time)
                    throw new Exception("[MobaAudit] 重锤震地破甲未触发或未对范围内敌兵施加 ArmorShred！");

                var sin = b.Spawn("kd_swordsman", 0.0, 10.0, 0.0);
                var lowFoe = b.Spawn("cl_hunter", 0.0, 8.8, Math.PI);
                lowFoe.Hp = 2.0;
                b.Damage(lowFoe, 40.0, DamageType.Cut, sin, HitPart.Body, HitKind.Cut, 0.5);
                if (sin.KillSurgeUntil <= b.Time || b.SpeedBonus(sin) <= 1.25)
                    throw new Exception("[MobaAudit] 刺客击杀未触发 KillSurgeUntil 疾速爆发！");
            }

            // ⑦ 长枪架枪反骑定身 + ⑧ 弓手高地破甲齐射
            {
                var t = new BoardTerrain(BoardMap.Half);
                var moba = t.Moba!;
                var b = new Battle(55) { Terrain = t, Moba = moba };
                var spear = b.Spawn("kd_spearman", 0.0, 0.0, 0.0);
                spear.Braced = true;
                var rider = b.Spawn("cl_wolfrider", 0.0, -2.5, Math.PI);
                rider.Mount!.Speed = 10.5;
                rider.Vx = 0.0; rider.Vz = 10.5;

                bool rooted = false;
                for (int i = 0; i < 15; i++)
                {
                    b.Step(1.0 / 30.0);
                    if (b.Events.Exists(e => e is SpearRootEvent sr && sr.RiderId == rider.Id) || rider.RootedUntil > b.Time)
                    { rooted = true; break; }
                }
                if (!rooted || rider.Mount.Speed > 0.1)
                    throw new Exception($"[MobaAudit] 长枪架枪反骑定身断言失败：rooted={rooted}, mountSpeed={rider.Mount.Speed}");

                // 高地弓手齐射：(18, 24.5) 高台处 Y > 3.0，拉满弓向平地无盾靶兵射箭
                var arch = b.Spawn("kd_archer", 18.0, 24.5, 0.0);
                var targetFoe = b.Spawn("cl_hunter", 18.0, 14.0, Math.PI);
                double aimYaw = AgentOps.YawTo(targetFoe.X - arch.X, targetFoe.Z - arch.Z);
                arch.Input = InputFactory.Empty(aimYaw);
                arch.Input.Face = aimYaw;
                arch.Input.Aim = (targetFoe.X, targetFoe.Y + 1.15, targetFoe.Z);
                arch.Input.Attack = Dir.Up;
                arch.Input.AttackHeld = true;
                bool highVolleySeen = false;
                for (int i = 0; i < 75; i++)
                {
                    if (i > 0) arch.Input.Attack = null;
                    if (i == 32) arch.Input.AttackHeld = false;
                    b.Step(1.0 / 30.0);
                    if (b.Events.Exists(e => e is HighGroundVolleyEvent hv && hv.ArcherId == arch.Id))
                    { highVolleySeen = true; break; }
                }
                if (!highVolleySeen)
                    throw new Exception($"[MobaAudit] 高地弓手射箭未触发 HighGroundVolleyEvent！(archY={arch.Y:F2}, targetY={targetFoe.Y:F2}, targetHp={targetFoe.Hp:F1}/{targetFoe.MaxHp:F1}, projCount={b.Projectiles.Count})");
            }

            Debug.Log("[MobaAudit] 全部专项机制与玩家指令单测 PASS！");
        }
    }
}
