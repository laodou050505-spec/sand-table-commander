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
        public int Level => 1 + (battles + kills) / 3;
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
            b.Elite = node.kind == NodeKind.Elite ? 1 + node.seed % 2 : 0;
            foreach (var a in b.Agents)
            {
                if (a.Team == 1)
                {
                    if (b.Elite == 1) a.ArmorMul *= 1.22;
                    if (b.Elite == 2) { a.MaxHp *= 1.18; a.Hp = a.MaxHp; }
                    if (r.chapter == 0 && node.layer > 1 && node.seed % 3 == 0)
                        a.Rebel = a.Troop.Id is "cl_warrior" or "cl_guardian" or "cl_hunter";
                    continue;
                }
                int tier = r.Get(r.tiers, Slot(a));
                if (Math.Abs(tier) >= 2 && CanTrain(Slot(a))) a.Specialty = Title(Slot(a), tier, false);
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
