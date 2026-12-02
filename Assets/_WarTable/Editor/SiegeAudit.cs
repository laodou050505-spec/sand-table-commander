using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 立体攻城自动化无头校验器：45 秒完整物理与 AI 模拟，强制核验四大核心攻城玩法与兵种特质：
    /// 1) 守城弓箭高地压制射击；2) 重锤与破盾手打破中央城门；3) 步兵攀爬云梯登城肉搏；4) 骑兵零穿墙且绕两翼缺口或破门突入敌阵。
    /// </summary>
    public static class SiegeAudit
    {
        [MenuItem("WarTable/测试/验证 45 秒攻城模拟全流程")]
        public static void RunSimVerification()
        {
            var terrain = new BoardTerrain(40.0);
            if (terrain.Wall == null)
                throw new InvalidOperationException("[SiegeAudit] BoardTerrain.Wall 为空，攻城墙未启用！");

            var plan = Deploy.DefaultPlan(Scenario.DefaultArmies, terrain, 34.0);
            var (battle, _) = Scenario.SetupBattle(Scenario.DefaultArmies, null, seed: 7, distance: 34.0, plan: plan, terrain: terrain);
            var ai = new WarTable.Sim.AI(battle);
            var allGroups = new List<string>(Groups.All);
            ai.SetOrder(0, allGroups, Orders.Auto, 0, 0, 0);
            ai.SetOrder(1, allGroups, Orders.Auto, 0, 0, 0);

            var wall = terrain.Wall;
            double hl = wall.HalfLength > 0 ? wall.HalfLength : terrain.Half;
            double halfThick = wall.Thick * 0.5;

            int wallDefendersStart = 0;
            foreach (var a in battle.Agents)
                if (a.Alive && a.Team == 1 && a.Y >= wall.TopY - 0.5) wallDefendersStart++;

            int shootCount = 0;
            int gateHitCount = 0;
            double breakTime = -1.0;
            var climbersSeen = new HashSet<int>();
            var climbedTopAgents = new HashSet<int>();
            var cavBreachers = new HashSet<int>();
            var cavWallViolations = new List<string>();

            const double dt = 1.0 / 30.0;
            const int totalSteps = 45 * 30;
            for (int step = 0; step < totalSteps; step++)
            {
                ai.Update(dt);
                battle.Step(dt);

                foreach (var ev in battle.Events)
                {
                    if (ev is ShootEvent) shootCount++;
                    else if (ev is GateHitEvent ghe)
                    {
                        gateHitCount++;
                        if (ghe.Broken && breakTime < 0) breakTime = battle.Time;
                    }
                }

                foreach (var a in battle.Agents)
                {
                    if (!a.Alive || a.Gone) continue;
                    bool mounted = AgentOps.Mounted(a);
                    if (a.Climbing && a.Team == 0) climbersSeen.Add(a.Id);
                    if (!mounted && a.Team == 0 && a.Y >= wall.TopY - 0.5) climbedTopAgents.Add(a.Id);

                    if (mounted)
                    {
                        bool insideWallCore = Math.Abs(a.X) < hl - 0.5 && Math.Abs(a.Z - wall.Z) < halfThick - 0.5;
                        bool inOpenGate = !wall.GateClosed && Math.Abs(a.X) < wall.Gate;
                        if (insideWallCore && !inOpenGate)
                            cavWallViolations.Add($"t={battle.Time:F2}s {a.Troop.Id}#{a.Id} pos=({a.X:F2},{a.Y:F2},{a.Z:F2})");

                        if (a.Team == 0 && a.Z < wall.Z - 3.0) cavBreachers.Add(a.Id);
                        if (a.Team == 1 && a.Z > wall.Z + 3.0) cavBreachers.Add(a.Id);
                    }
                }
            }

            string summary =
                $"[SiegeAudit] 45 秒模拟完成：开局城头守军={wallDefendersStart}人 | 射击事件={shootCount} | " +
                $"砸门命中={gateHitCount}次(破门时刻={(breakTime >= 0 ? breakTime.ToString("F2") + "s" : "未破")}) | " +
                $"爬梯触发={climbersSeen.Count}人 / 登顶={climbedTopAgents.Count}人 | " +
                $"骑兵突入敌半场={cavBreachers.Count}骑 / 穿墙违规={cavWallViolations.Count}次";
            Debug.Log(summary);

            var errors = new List<string>();
            if (wallDefendersStart < 8)
                errors.Add($"守城城头初始守军不足 8 人（实际 {wallDefendersStart}）");
            if (shootCount < 20)
                errors.Add($"攻守射击次数不足 20（实际 {shootCount}）");
            if (gateHitCount <= 0 || wall.GateClosed || wall.GateHp > 0)
                errors.Add($"重锤攻门未能砸破城门（命中={gateHitCount}, GateClosed={wall.GateClosed}, GateHp={wall.GateHp:F1}）");
            if (climbersSeen.Count < 3 || climbedTopAgents.Count < 3)
                errors.Add($"步兵云梯登顶人数不足 3 人（爬梯={climbersSeen.Count}, 登顶={climbedTopAgents.Count}）");
            if (cavWallViolations.Count > 0)
                errors.Add($"骑兵发生穿墙违规 {cavWallViolations.Count} 次，首例：{cavWallViolations[0]}");
            if (cavBreachers.Count < 2)
                errors.Add($"骑兵绕翼/破门突入敌方半场不足 2 骑（实际 {cavBreachers.Count}）");

            if (errors.Count > 0)
                throw new Exception("[SiegeAudit] FAIL:\n - " + string.Join("\n - ", errors));

            Debug.Log("[SiegeAudit] 四大攻城核心指标全部 PASS！");
        }
    }
}
