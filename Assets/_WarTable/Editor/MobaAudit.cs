using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>
    /// MOBA 策略沙盘 90 秒全自动无头仿真验收器：
    /// 强制验证 6 大核心玩法断言：
    /// 1) 零穿墙 & 零卡入未毁建筑柱体；
    /// 2) 防御外塔主动开火且重锤手配合兵线摧毁至少 1 座防御塔；
    /// 3) 草丛隐身生效且触发破隐伏击暴击；
    /// 4) 野区神符拾取且中央圣泉祭坛占领度推进或易主；
    /// 5) 前 25 秒西路、东路、中央野区三区全部爆发实质性交锋（彻底消除单路硬刚）；
    /// 6) 水晶 60% 护盾减伤有效，拆光外塔后摧毁主城水晶直接判胜！
    /// </summary>
    public static class MobaAudit
    {
        [MenuItem("WarTable/测试/验证 90 秒 MOBA 策略模拟全流程")]
        public static void RunSimVerification()
        {
            var terrain = new BoardTerrain(40.0);
            var moba = terrain.Moba ?? throw new InvalidOperationException("[MobaAudit] BoardTerrain.Moba 未激活！");

            var plan = Deploy.DefaultPlan(Scenario.DefaultArmies, terrain, 34.0);
            var (battle, _) = Scenario.SetupBattle(Scenario.DefaultArmies, null, seed: 7, distance: 34.0, plan: plan, terrain: terrain);
            var ai = new WarTable.Sim.AI(battle);
            var allGroups = new List<string>(Groups.All);
            ai.SetOrder(0, allGroups, Orders.Auto, 0, 0, 0);
            ai.SetOrder(1, allGroups, Orders.Auto, 0, 0, 0);

            int towerShots = 0;
            int towersDestroyed = 0;
            int breakerStructHits = 0;
            int ambushEvents = 0;
            int runePickups = 0;
            int altarCaptures = 0;
            double maxAltarAbsProgress = 0.0;

            int westCombat25s = 0;
            int eastCombat25s = 0;
            int jungleCombat25s = 0;

            var stealthedAgents = new HashSet<int>();
            var obstacleViolations = new List<string>();

            const double dt = 1.0 / 30.0;
            const int totalSteps = 90 * 30;
            for (int step = 0; step < totalSteps; step++)
            {
                ai.Update(dt);
                battle.Step(dt);

                maxAltarAbsProgress = Math.Max(maxAltarAbsProgress, Math.Abs(moba.Altar.Progress));

                foreach (var ev in battle.Events)
                {
                    double ex = double.NaN, ez = double.NaN;
                    if (ev is TowerShotEvent ts)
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

                    if (!double.IsNaN(ex) && battle.Time <= 25.0)
                    {
                        double ux = -ex;
                        if (ux < -18.0) westCombat25s++;
                        else if (ux > 18.0) eastCombat25s++;
                        else if (Math.Abs(ux) <= 18.0 && Math.Abs(ez) <= 16.0) jungleCombat25s++;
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

            // 指标 6：独立子测试验证水晶 60% 护盾 & 摧毁水晶直接判胜
            VerifyCrystalShieldAndVictoryRule();

            string summary =
                $"[MobaAudit] 90 秒模拟完成(end={battle.Time:F2}s, Winner={battle.Winner})：塔防开火={towerShots} | 摧毁建筑={towersDestroyed}(重锤拆塔={breakerStructHits}) | " +
                $"草丛隐身={stealthedAgents.Count}人/破隐暴击={ambushEvents}次 | 拾符={runePickups}次/祭坛占领={altarCaptures}次(峰值进度={maxAltarAbsProgress:F2}) | " +
                $"前25s三区交火(西={westCombat25s}, 野={jungleCombat25s}, 东={eastCombat25s}) | 穿墙违规={obstacleViolations.Count}次";
            Debug.Log(summary);

            var errors = new List<string>();
            if (obstacleViolations.Count > 0)
                errors.Add($"发生穿墙或卡塔 {obstacleViolations.Count} 次，首例：{obstacleViolations[0]}");
            if (towerShots < 15)
                errors.Add($"防御塔开火次数不足 15 次（实际 {towerShots}）");
            if (towersDestroyed < 1)
                errors.Add($"未摧毁任何防御塔（摧毁数={towersDestroyed}, 重锤拆塔命中={breakerStructHits}）");
            if (stealthedAgents.Count < 4)
                errors.Add($"草丛隐身人数不足 4 人（实际 {stealthedAgents.Count}）");
            if (ambushEvents < 1)
                errors.Add($"未触发草丛破隐伏击事件（实际 {ambushEvents}）");
            if (runePickups < 1)
                errors.Add($"未拾取河道神符（实际 {runePickups}）");
            if (altarCaptures < 1 && maxAltarAbsProgress < 0.4)
                errors.Add($"中央圣泉争夺不充分（占领={altarCaptures}, 峰值进度={maxAltarAbsProgress:F2}）");
            if (westCombat25s < 5 || eastCombat25s < 5 || jungleCombat25s < 5)
                errors.Add($"前 25 秒未能实现西/野/东三区均衡交火（西={westCombat25s}, 野={jungleCombat25s}, 东={eastCombat25s}）");

            if (errors.Count > 0)
                throw new Exception("[MobaAudit] FAIL:\n - " + string.Join("\n - ", errors));

            Debug.Log("[MobaAudit] MOBA 六大策略指标全部 PASS！");
        }

        static void VerifyCrystalShieldAndVictoryRule()
        {
            var t = new BoardTerrain(40.0);
            var moba = t.Moba!;
            var b = new Battle(99) { Terrain = t, Moba = moba };
            var redCrystal = moba.Structures.Find(s => s.Team == 1 && s.IsCrystal)!;
            if (!redCrystal.Shielded(moba))
                throw new Exception("[MobaAudit] 外塔尚存时主水晶 Shielded() 应返回 true！");

            var hammer = b.Spawn("kd_hammer", redCrystal.Cx, redCrystal.Cz + redCrystal.Radius + 1.2, 0.0);
            double hpBeforeShield = redCrystal.Hp;
            b.HitStructure(hammer, redCrystal, 50.0, false);
            double shieldedDmg = hpBeforeShield - redCrystal.Hp;

            // 摧毁红方两座外塔解除水晶 60% 护盾
            foreach (var st in moba.Structures)
                if (st.Team == 1 && !st.IsCrystal) st.Hp = 0.0;
            if (redCrystal.Shielded(moba))
                throw new Exception("[MobaAudit] 外塔全灭后主水晶 Shielded() 应返回 false！");

            double hpBeforeUnshielded = redCrystal.Hp;
            b.HitStructure(hammer, redCrystal, 50.0, false);
            double unshieldedDmg = hpBeforeUnshielded - redCrystal.Hp;
            if (unshieldedDmg <= shieldedDmg * 1.8)
                throw new Exception($"[MobaAudit] 水晶破盾前后伤害未拉开应有倍数：护盾伤={shieldedDmg} vs 无盾伤={unshieldedDmg}");

            // 打穿残余水晶血量应立即判蓝方获胜
            b.HitStructure(hammer, redCrystal, 5000.0, false);
            if (!redCrystal.Destroyed || b.Winner != 0)
                throw new Exception($"[MobaAudit] 摧毁红方主水晶后未立即判蓝方胜利（Destroyed={redCrystal.Destroyed}, Winner={b.Winner}）");
        }
    }
}
