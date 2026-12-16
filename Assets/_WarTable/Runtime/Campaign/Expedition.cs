using System;
using System.Collections.Generic;
using System.Linq;
using WarTable.Sim;

namespace WarTable.Campaign
{
    [Serializable]
    public class CaptainRecord
    {
        public string group, name;
        public int battles, kills, falls;
        public bool veteran;
        /// <summary>12-15 队长特性（奖励「队长晋升」时获得，一人一个）：steadfast 坚定 / bulwark 坚壁 / swift 疾行 / inspire 鼓舞；空 = 还没有。</summary>
        public string trait = "";
        public int Level => 1 + (battles + kills) / 3;

        public static readonly string[] Traits = { "steadfast", "bulwark", "swift", "inspire" };
        public static string TraitName(string t, bool zh) => t switch
        {
            "steadfast" => zh ? "坚定" : "Steadfast", "bulwark" => zh ? "坚壁" : "Bulwark",
            "swift" => zh ? "疾行" : "Swift", "inspire" => zh ? "鼓舞" : "Inspiring", _ => "",
        };
        public static string TraitDesc(string t, bool zh) => t switch
        {
            "steadfast" => zh ? "所部额外抵抗一次溃逃" : "Squad resists one more rout",
            "bulwark" => zh ? "所部护甲提高 15%" : "Squad armor +15%",
            "swift" => zh ? "开战 15 秒内所部疾行" : "Squad hastes for 15s",
            "inspire" => zh ? "所部开战士气 +20" : "Squad starts with +20 morale",
            _ => "",
        };
    }

    [Serializable]
    public class FormationRecord
    {
        public string troop, arrangement;
        public double x, z, yaw;
        public int files;
    }

    public static class Expedition
    {
        public static bool Siege(RunState run, MapNode n) =>
            n.kind == NodeKind.Siege || (run.chapter == 1 && n.kind == NodeKind.Boss);

        public static void Remember(RunState run, List<BlockPlan> blocks, bool siege)
        {
            run.formationSiege = siege;
            run.formation = blocks.Where(b => b.Team == 0).Select(b => new FormationRecord
                { troop = b.Troop, x = b.X, z = b.Z, yaw = b.Yaw, files = b.Files, arrangement = b.Arrangement }).ToList();
        }

        public static void Restore(RunState run, List<BlockPlan> blocks, BoardTerrain terrain)
        {
            if (run.formationSiege != (terrain.Wall != null)) return;
            foreach (var b in blocks.Where(p => p.Team == 0))
            {
                var f = run.formation.Find(x => x.troop == b.Troop);
                if (f == null) continue;
                b.X = f.x; b.Z = f.z; b.Yaw = f.yaw; b.Files = Math.Min(b.Count, f.files);
                b.Arrangement = string.IsNullOrEmpty(f.arrangement) ? null : f.arrangement;
                Deploy.ClampBlock(terrain, b);
            }
        }

        public static readonly Dictionary<string, string[]> Paths = new()
        {
            ["kd_footman"] = new[] { "剑盾兵", "重盾卫", "剑士", "Shield", "Guardian", "Duelist" },
            ["kd_spearman"] = new[] { "长枪兵", "戟兵", "旗手", "Pike", "Halberd", "Standard" },
            ["kd_archer"] = new[] { "弓手", "长弓手", "弩手", "Archer", "Longbow", "Crossbow" },
            ["kd_knight"] = new[] { "轻骑", "重骑", "骑射手", "Rider", "Knight", "Horse bow" },
            ["kd_hammer"] = new[] { "重锤兵", "攻城锤兵", "破阵兵", "Hammer", "Siege", "Breaker" }
        };
        public static bool CanTrain(string id) => Paths.ContainsKey(id);
        public static string Title(string id, int tier, bool zh) =>
            Paths[id][(zh ? 0 : 3) + (tier < 0 ? 2 : tier >= 2 ? 1 : 0)];

        // Only change the battle spec. Casualties and rewards always refer to the original roster slot.
        public static ArmySpec Army(RunState r, List<TroopCount> muster)
        {
            var spec = CampaignRules.PlayerArmy(muster);
            if (r.Get(r.tiers, "kd_knight") == -2 && spec.TryGetValue("kd_knight", out int count))
            {
                spec.Remove("kd_knight"); spec["kd_horsearcher"] = count;
            }
            return spec;
        }
        public static string Slot(Agent a) => a.Troop.Id == "kd_horsearcher" ? "kd_knight" : a.Troop.Id;

        public static void Prepare(Battle b, RunState r, MapNode node)
        {
            if (b.Moba != null) throw new InvalidOperationException("Campaign requires an independent battlefield");
            b.ExpeditionChapter = r.chapter;
            // 精英词缀：1 加甲 / 2 加血 / 3 援军（2/3 兵力在后线分批赶到）/ 4 夜袭（暗夜作战，敌军士气更高）
            b.Elite = node.kind == NodeKind.Elite ? 1 + node.seed % 4 : 0;
            foreach (var a in b.Agents)
            {
                if (a.Team == 1)
                {
                    if (b.Elite == 1) a.ArmorMul *= 1.22;
                    if (b.Elite == 2) { a.MaxHp *= 1.18; a.Hp = a.MaxHp; }
                    if (b.Elite == 4) a.Morale = Math.Min(100, a.Morale + 15);
                    if (r.chapter == 0 && node.layer > 1 && node.seed % 3 == 0)
                        a.Rebel = a.Troop.Id is "cl_warrior" or "cl_guardian" or "cl_hunter";
                    continue;
                }
                int tier = r.Get(r.tiers, Slot(a));
                if (Math.Abs(tier) >= 2 && CanTrain(Slot(a))) a.Specialty = Title(Slot(a), tier, false);
            }
            if (b.Elite == 4) b.StartMorale[1] += 15;
            if (b.Elite == 3)
            {
                // 援军：离我方最远的 2/3 敌兵开局不在场上；前线打掉一半就从后线补一批，直到补完（不补完不算胜）
                var foes = b.Agents.Where(a => a.Team == 1 && a.Troop.Id != "cl_standard").OrderBy(a => a.Z).ToList();
                int keep = Math.Max(2, foes.Count - foes.Count * 2 / 3);
                foreach (var a in foes.Take(foes.Count - keep)) b.HoldInReserve(a);
                b.FieldCap[1] = b.Agents.Count(a => a.Team == 1);
            }
            foreach (var squad in b.Agents.Where(a => a.Team == 0).GroupBy(a => Groups.GroupOf(a.Troop.Role)))
            {
                var c = r.captains.Find(x => x.group == squad.Key);
                if (c == null)
                {
                    c = new CaptainRecord { group = squad.Key, name = squad.Key switch
                        { Groups.Inf => "雷恩", Groups.Arch => "艾琳", Groups.Cav => "凯尔", _ => "洛安" } };
                    r.captains.Add(c);
                }
                var leader = squad.OrderByDescending(a => a.Troop.Officer).First();
                leader.SquadLeader = true;
                b.Captains[0][squad.Key] = leader.Id;
                leader.MaxHp *= 1.12 + Math.Min(0.18, c.Level * 0.025);
                leader.Hp = leader.MaxHp;
                b.RallyCharges[squad.Key] = c.veteran ? 2 : 1;
                foreach (var a in squad)
                    switch (c.trait)
                    {
                        case "bulwark": a.ArmorMul *= 1.15; break;
                        case "swift": a.HasteUntil = Math.Max(a.HasteUntil, 15.0); break;
                        case "inspire": a.Morale = Math.Min(100, a.Morale + 20); break;
                    }
            }
            if (node.kind == NodeKind.Boss)
            {
                var boss = b.Agents.First(a => a.Team == 1 && a.Troop.Id == "cl_crusher");
                b.Boss = boss;
                boss.MaxHp *= r.chapter == 1 ? 3 : 5;
                boss.Hp = boss.MaxHp;
            }
        }

        public static void Record(RunState r, Battle b)
        {
            foreach (var a in b.Agents.Where(a => a.SquadLeader))
            {
                var c = r.captains.Find(x => x.group == Groups.GroupOf(a.Troop.Role));
                c.battles++; c.kills += a.Kills;
                if (!a.Alive) c.falls++;
            }
        }
    }
}
