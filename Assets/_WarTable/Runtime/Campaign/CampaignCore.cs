using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WarTable.Sim;

namespace WarTable.Campaign
{
    // ═══════════════════════════════════════════════════════════════════════
    // 玩法版（肉鸽战役）的纯逻辑层：存档结构、分支航线图、敌军编制、伤亡、星级、奖励、纹章 / 晋升效果。
    // 设计见 Docs/玩法版设计_v1.md。不碰画面，编辑器里能直接跑（Editor/CampaignTest）。
    // ═══════════════════════════════════════════════════════════════════════

    public enum NodeKind { Battle, Elite, Supply, Armory, Boss, Ruins, Outpost, Siege }   // Ruins（11-20）：遗迹，一个两难取舍；只能加在最后（存档里存的是序号）

    [Serializable] public class TroopCount { public string id; public int n; public TroopCount(string id, int n) { this.id = id; this.n = n; } }

    [Serializable]
    public class MapNode
    {
        public int id, layer;
        public NodeKind kind;
        /// <summary>在航线图上的位置（0–1：x 从玩家左到右，y 从近（0）到远（1））。</summary>
        public float x, y;
        public List<int> next = new();
        public bool done;
        /// <summary>这一仗的随机种子（重打同一仗用同一个，敌军不变）。</summary>
        public int seed;
    }

    /// <summary>一轮战役的全部状态。存成 JSON（CampaignStore）。</summary>
    [Serializable]
    public class RunState
    {
        public int version = 2, seed, chapter;
        public List<MapNode> nodes = new();
        /// <summary>现在停在哪个节点（−1 = 还没出发）。</summary>
        public int at = -1;
        /// <summary>健康的兵 / 伤兵（伤兵下一场不能上）/ 各兵种晋升阶数。</summary>
        public List<TroopCount> roster = new(), wounded = new(), tiers = new();
        /// <summary>招募池里已经解锁的兵种。</summary>
        public List<string> unlocked = new();
        public List<string> relics = new();
        public int crystals, cap = 20, outposts, honor, difficulty;
        public List<CaptainRecord> captains = new();
        public List<string> skills = new();
        public List<FormationRecord> formation = new();
        public bool formationSiege;
        public string pending = "";
        public int battleNode, battleAttempt;
        // 手动调过的编成需要原样续上，不能像战后默认编成一样自动填满。
        public List<TroopCount> selected;
        public bool hasSelection;
        public List<Reward> choices = new();
        public List<int> failed = new();
        public int battles, wins, retries;
        /// <summary>上一次出战带了谁（下次默认照这个填）。</summary>
        public List<TroopCount> lastMuster = new();
        public bool over, won;

        public int Get(List<TroopCount> l, string id) => l.FirstOrDefault(t => t.id == id)?.n ?? 0;
        public void Add(List<TroopCount> l, string id, int d)
        {
            var t = l.FirstOrDefault(x => x.id == id);
            if (t == null) { if (d <= 0) return; l.Add(new TroopCount(id, d)); return; }
            t.n = Math.Max(0, t.n + d);
            if (t.n == 0) l.Remove(t);
        }
        public int Total(List<TroopCount> l) => l.Sum(t => t.n);
        public MapNode Node(int id) => nodes.FirstOrDefault(n => n.id == id);
        /// <summary>现在可以去的节点：还没出发时是第 0 层，否则是当前节点连着的下一层。</summary>
        public IEnumerable<MapNode> Reachable() => at < 0 ? nodes.Where(n => n.layer == 0) : Node(at).next.Select(Node);
        public bool Has(string relic) => relics.Contains(relic);
        public RunState Clone() => JsonUtility.FromJson<RunState>(JsonUtility.ToJson(this));
    }

    /// <summary>纹章（全军被动）。名字、简述走 Loc（键 relic.<id>.name / relic.<id>.desc），图标 relic_<id>。</summary>
    public static class Relics
    {
        public static readonly string[] All = { "bulwark", "ironhorse", "quiver", "resolve", "veterans", "shieldwall", "medics" };
        public static readonly Dictionary<string, (string zh, string en)> Names = new()
        {
            ["bulwark"] = ("坚甲", "Bulwark"), ["ironhorse"] = ("铁骑", "Iron Steeds"), ["quiver"] = ("满囊", "Full Quiver"),
            ["resolve"] = ("军心", "Resolve"), ["veterans"] = ("老兵", "Veterans"), ["shieldwall"] = ("盾墙", "Shield Wall"), ["medics"] = ("医官", "Field Medics"),
        };
    }

    public enum RewardKind { Reinforce, Recruit, Promote, Relic, Crystals, Skill, Captain }

    [Serializable]
    public class Reward
    {
        public RewardKind kind;
        public string troop, relic;
        public int n;
    }

    public static class CampaignRules
    {
        // ── 兵种 ───────────────────────────────────────────────────────────
        /// <summary>开局就有的兵种和人数（统率 20）。</summary>
        public static readonly (string id, int n)[] StartRoster = { ("kd_footman", 8), ("kd_spearman", 6), ("kd_archer", 6) };
        /// <summary>能靠奖励解锁的兵种。</summary>
        public static readonly string[] RecruitPool = { "kd_halberdier", "kd_swordsman", "kd_crossbow" };
        public static readonly string[] PlayerTroops = { "kd_guard", "kd_footman", "kd_spearman", "kd_halberdier", "kd_swordsman", "kd_hammer", "kd_archer", "kd_crossbow", "kd_knight" };
        public const int MaxTier = 2, MaxCap = 25;
        public static bool IsBattle(NodeKind kind) => kind is not (NodeKind.Supply or NodeKind.Armory or NodeKind.Ruins);
        // 精英词缀：1 重甲 / 2 悍卒（加血）/ 3 援军（2/3 兵力在后线分批赶到）/ 4 夜袭（暗夜作战，敌军士气更高）
        public static int EliteTrait(MapNode n) => n.kind == NodeKind.Elite ? 1 + n.seed % 4 : 0;
        public static int MaxDifficulty(int honor) => Mathf.Clamp(honor / 30, 0, 3);
        static IEnumerable<string> Recruits(RunState run) => RecruitPool.Take(1 + run.honor / 10);
        static IEnumerable<string> AvailableRelics(RunState run) =>
            Relics.All.Take(5 + run.honor / 8).Where(x => !run.Has(x));

        public static Role RoleOf(string id) => WeaponsData.Troops.TryGetValue(id, out var t) ? t.Role : Role.Infantry;

        // ── 新战役 ─────────────────────────────────────────────────────────
        public static RunState NewRun(int seed, int honor = 0, int difficulty = 0)
        {
            var r = new RunState { seed = seed, chapter = 0, honor = honor, difficulty = Mathf.Clamp(difficulty, 0, MaxDifficulty(honor)), cap = 20 };
            foreach (var (id, n) in StartRoster) r.Add(r.roster, id, n);
            r.unlocked = StartRoster.Select(s => s.id).ToList();
            r.lastMuster = r.roster.Select(t => new TroopCount(t.id, t.n)).ToList();
            r.nodes = MapGen.Generate(seed, 0);
            return r;
        }

        // ── 敌军 ───────────────────────────────────────────────────────────
        /// <summary>
        /// 敌军规模跟随兵力、章节与挑战阶。双方总人数不超过 50，重打保留编制。
        /// </summary>
        public static float Ratio0 = 0.55f, Ratio1 = 0.8f, EliteMul = 1.1f, BossRatio = 0.95f, WoundWin = 0.7f, WoundLose = 0.3f;
        public static ArmySpec EnemyArmy(RunState run, MapNode node)
        {
            var rng = new System.Random(node.seed);
            int layers = run.nodes.Max(n => n.layer);
            float t = layers > 0 ? node.layer / (float)layers : 0f;
            // 敌军规模跟着玩家的统率走（兽人单兵比王国人类强一截：血 50+ 对 42～48，等人数时敌方略占优）。
            // 第一版按固定人数涨（18 → 40）：自动试玩第 1 层就折一半、第 2 层精英重打 3 次都赢不了 → 改成统率的 60% → 90%
            float k0 = Mathf.Lerp(Ratio0, Ratio1, t);
            if (node.kind == NodeKind.Elite) k0 *= EliteMul;
            if (node.kind == NodeKind.Boss) k0 = BossRatio;
            float basis = Mathf.Min(run.cap, run.Total(run.roster));
            if (run.chapter == 0 && node.layer < 5) k0 = 0.36f + node.layer * 0.05f;
            if (node.kind == NodeKind.Siege) k0 *= 0.82f;
            if (run.chapter == 1 && node.kind != NodeKind.Boss) k0 *= 0.83f;
            k0 += run.chapter * 0.025f + run.difficulty * 0.055f;
            int budget = Mathf.Clamp(Mathf.RoundToInt(basis * k0), 1, 50 - run.cap);
            // 模板：各兵种权重。冒进（狂战、狼骑多）/ 稳守（护卫、长矛、猎手多）/ 包抄（狼骑、狼骑射多）/ 均衡
            var templates = new[]
            {
                new (string id, float w)[] { ("cl_warrior", 3), ("cl_berserker", 2), ("cl_crusher", 1), ("cl_wolfrider", 2), ("cl_hunter", 1) },
                new (string id, float w)[] { ("cl_guardian", 3), ("cl_pikeman", 3), ("cl_hunter", 2), ("cl_skirmisher", 1) },
                new (string id, float w)[] { ("cl_warrior", 2), ("cl_wolfrider", 3), ("cl_wolfarcher", 3), ("cl_skirmisher", 1) },
                new (string id, float w)[] { ("cl_warrior", 2), ("cl_guardian", 2), ("cl_pikeman", 1), ("cl_hunter", 2), ("cl_wolfrider", 1), ("cl_crusher", 1) },
            };
            var tpl = templates[rng.Next(templates.Length)].ToList();
            if (node.kind != NodeKind.Battle) { tpl.Add(("cl_crusher", 2)); tpl.Add(("cl_guardian", 2)); }
            // 11-20 新敌种（规则不同，不只是数值高）：第 2 层起按统帅性格混进来；精英战必带盾墙重甲和旗手
            if (node.layer >= 2)
            {
                if (tpl.Any(x => x.id == "cl_berserker")) tpl.Add(("cl_sapper", 1.5f));          // 冒进：爆破兵
                if (tpl.Any(x => x.id == "cl_pikeman")) tpl.Add(("cl_bulwark", 2f));             // 稳守：盾墙重甲
                if (node.layer >= 3 && rng.NextDouble() < 0.5) tpl.Add(("cl_standard", 0.6f));   // 一半的仗带一名鼓舞旗手
                if (node.kind != NodeKind.Battle) { tpl.Add(("cl_bulwark", 1.5f)); if (node.layer >= 4) { tpl.Add(("cl_standard", 0.7f)); tpl.Add(("cl_sapper", 1f)); } }
            }
            // 第一层只用最基础的几种，别一上来就是狼骑射
            if (node.layer == 0) tpl = tpl.Where(x => x.id != "cl_wolfarcher" && x.id != "cl_crusher").ToList();
            if (run.chapter == 1)
                tpl = new() { ("cl_guardian", 3), ("cl_halberdier", 2), ("cl_hunter", 2), ("cl_crusher", 1), ("cl_wolfrider", rng.Next(1,4)) };
            if (run.chapter == 2)
                tpl = new() { ("cl_bulwark", 2), ("cl_sapper", rng.Next(1,3)), ("cl_standard", 1), ("cl_hunter", 2), ("cl_crusher", 2), ("cl_wolfarcher", 1) };
            if (node.kind == NodeKind.Boss) tpl.Add(("cl_crusher", 3));
            float sum = tpl.Sum(x => x.w);
            var spec = new ArmySpec();
            int given = 0;
            foreach (var (id, w) in tpl)
            {
                int k = Mathf.FloorToInt(budget * w / sum);
                if (k <= 0) continue;
                spec[id] = (spec.TryGetValue(id, out var o) ? o : 0) + k; given += k;
            }
            while (given < budget) { var id = tpl[rng.Next(tpl.Count)].id; spec[id] = (spec.TryGetValue(id, out var o) ? o : 0) + 1; given++; }
            if (node.kind == NodeKind.Boss && !spec.ContainsKey("cl_crusher"))
            {
                string id = spec.Keys.First();
                if (--spec[id] == 0) spec.Remove(id);
                spec["cl_crusher"] = 1;
            }
            return spec;
        }

        /// <summary>玩家这一仗的军队（从选兵结果来）。</summary>
        public static ArmySpec PlayerArmy(List<TroopCount> muster)
        {
            var spec = new ArmySpec();
            foreach (var t in muster) if (t.n > 0) spec[t.id] = t.n;
            return spec;
        }

        /// <summary>默认出战名单：照上一次带的，不够就按现有兵力补，超出统率就砍。</summary>
        public static List<TroopCount> DefaultMuster(RunState run)
        {
            var m = new List<TroopCount>();
            int left = run.cap;
            foreach (var t in run.lastMuster.Concat(run.roster))
            {
                if (m.Any(x => x.id == t.id)) continue;
                int k = Math.Min(Math.Min(run.Get(run.roster, t.id), run.Get(run.lastMuster, t.id) > 0 ? run.Get(run.lastMuster, t.id) : run.Get(run.roster, t.id)), left);
                if (k <= 0) continue;
                m.Add(new TroopCount(t.id, k)); left -= k;
            }
            // 统率还有剩、兵营里还有人：补满
            foreach (var t in run.roster)
            {
                if (left <= 0) break;
                var e = m.FirstOrDefault(x => x.id == t.id);
                int have = e?.n ?? 0, more = Math.Min(t.n - have, left);
                if (more <= 0) continue;
                if (e == null) m.Add(new TroopCount(t.id, more)); else e.n += more;
                left -= more;
            }
            return m;
        }

        // ── 开局时的加成（纹章、晋升） ──────────────────────────────────────
        /// <summary>在 Scenario.SetupBattle 之后、开战之前调用：给我军士兵加纹章和晋升的数值。</summary>
        public static void ApplyBonuses(Battle b, RunState run, MapNode node)
        {
            Expedition.Prepare(b, run, node);
            b.RallyReady = run.skills.Contains("rally");
            b.RushReady = run.skills.Contains("rush");
            foreach (var a in b.Agents)
            {
                if (a.Team != 0) continue;
                var role = a.Troop.Role;
                double hp = 1;
                int tier = run.Get(run.tiers, Expedition.Slot(a));
                hp += 0.15 * Math.Min(MaxTier, Math.Abs(tier));
                if (run.Has("bulwark") && (role == Role.Infantry || role == Role.Spear || role == Role.Shock)) hp += 0.25;
                if (run.Has("ironhorse") && (role == Role.Cavalry || role == Role.HorseArcher)) hp += 0.3;
                a.MaxHp *= hp; a.Hp = a.MaxHp;
                if (run.Has("shieldwall")) a.ShieldHp *= 1.5;
                if (run.Has("quiver") && a.Ammo != null) for (int i = 0; i < a.Ammo.Length; i++) a.Ammo[i] = Mathf.RoundToInt(a.Ammo[i] * 1.5f);
                if (run.Has("quiver")) a.Arrows = Mathf.RoundToInt(a.Arrows * 1.5f);
                a.Morale += 5 * Math.Abs(tier);
            }
            if (run.Has("resolve")) { b.StartMorale[0] += 20; foreach (var a in b.Agents) if (a.Team == 0) a.Morale += 20; }
        }

        // ── 战后 ───────────────────────────────────────────────────────────
        public struct Outcome
        {
            public bool won;
            public int stars, sent, alive, dead, wounded, crystals;
            public List<TroopCount> lostDead, lostWounded;
        }

        /// <summary>
        /// 胜利时倒下的兵按存活比例分成伤兵和阵亡，老兵增加 20% 救回率。失败不落账。
        /// 星级按存活比例：≥80% 三星、≥55% 两星、赢了至少一星。星晶 = 基础 10 + 星 × 5，精英 ×1.5，Boss ×2；一次就过（这一仗没重打过）再 +25%。
        /// </summary>
        public static Outcome Resolve(RunState run, MapNode node, List<TroopCount> muster, Dictionary<string, int> aliveByTroop, bool won, bool firstTry)
        {
            var o = new Outcome { won = won, lostDead = new(), lostWounded = new() };
            float kept = aliveByTroop.Values.Sum() / (float)Math.Max(1, run.Total(muster));
            float woundRate = (won ? WoundWin + (kept - 0.5f) * 0.4f : WoundLose) + (run.Has("veterans") ? 0.2f : 0f);
            var rng = new System.Random(node.seed * 31 + run.battles);
            foreach (var t in muster)
            {
                int alive = aliveByTroop.TryGetValue(t.id, out var a) ? Math.Min(a, t.n) : 0;
                int down = t.n - alive;
                int w = 0;
                for (int i = 0; i < down; i++) if (rng.NextDouble() < woundRate) w++;
                int d = down - w;
                o.sent += t.n; o.alive += alive; o.dead += d; o.wounded += w;
                if (d > 0) o.lostDead.Add(new TroopCount(t.id, d));
                if (w > 0) o.lostWounded.Add(new TroopCount(t.id, w));
            }
            float ratio = o.sent > 0 ? o.alive / (float)o.sent : 0f;
            o.stars = !won ? 0 : ratio >= 0.8f ? 3 : ratio >= 0.55f ? 2 : 1;
            if (won)
            {
                float c = 10 + 5 * o.stars;
                if (node.kind == NodeKind.Elite) c *= 1.5f;
                if (node.kind == NodeKind.Boss) c *= 2f;
                if (firstTry) c *= 1.25f;
                o.crystals = Mathf.RoundToInt(c) + 3 * run.outposts;
            }
            return o;
        }

        /// <summary>胜利即结算，随待选奖励一起保存。失败重试不扣兵。</summary>
        public static void Commit(RunState run, MapNode node, List<TroopCount> muster, Outcome o)
        {
            if (!o.won || node.done) return;
            // 上一场的伤兵这一场歇过了：归队（纹章“医官”：本场的伤兵也立刻归队一半）
            foreach (var t in run.wounded.ToList()) { run.Add(run.roster, t.id, t.n); }
            run.wounded.Clear();
            foreach (var t in o.lostDead) run.Add(run.roster, t.id, -t.n);
            foreach (var t in o.lostWounded)
            {
                int back = run.Has("medics") ? t.n / 2 : 0;
                run.Add(run.roster, t.id, -(t.n - back));
                run.Add(run.wounded, t.id, t.n - back);
            }
            run.crystals += o.crystals;
            run.battles++; run.wins++;
            run.lastMuster = muster.Select(t => new TroopCount(t.id, t.n)).ToList();
            node.done = true; run.at = node.id;
            if (node.kind == NodeKind.Outpost) run.outposts++;
            run.honor += node.kind == NodeKind.Boss ? 5 : 1;
            if (node.kind == NodeKind.Boss)
            {
                if (run.chapter == 2) run.over = run.won = true;
                else
                {
                    run.chapter++;
                    run.nodes = MapGen.Generate(run.seed, run.chapter);
                    run.at = -1;
                    run.failed.Clear();
                }
            }
            if (run.Total(run.roster) == 0 && !run.won)
            {
                // A last-second victory may leave only wounded. Keep the reinforcement choice playable.
                if (run.Total(run.wounded) == 0) run.over = true;
            }
        }

        // ── 三选一 ─────────────────────────────────────────────────────────
        public static List<Reward> Rewards(RunState run, MapNode node)
        {
            var rng = new System.Random(node.seed * 7 + 3);
            var pool = new List<Reward>();
            // 若只剩伤兵，三项都必须能让玩家继续出征。
            foreach (var id in run.unlocked) pool.Add(new Reward { kind = RewardKind.Reinforce, troop = id, n = RoleOf(id) == Role.Cavalry ? 5 : 8 });
            if (run.Total(run.roster) == 0) return pool.OrderBy(_ => rng.Next()).Take(3).ToList();
            // 新兵种
            foreach (var id in Recruits(run).Where(x => !run.unlocked.Contains(x))) pool.Add(new Reward { kind = RewardKind.Recruit, troop = id, n = 6 });
            // 晋升
            foreach (var id in run.unlocked.Where(x => run.Get(run.tiers, x) == 0 && Expedition.CanTrain(x) && run.Get(run.roster, x) > 0)) pool.Add(new Reward { kind = RewardKind.Promote, troop = id, n = 1 });
            // 纹章
            if (run.skills.Count < 2)
                foreach (var skill in new[] { "rally", "rush" }.Take(1 + run.honor / 5))
                    if (!run.skills.Contains(skill)) pool.Add(new Reward { kind = RewardKind.Skill, relic = skill });
            for (int ci = 0; ci < run.captains.Count; ci++)
            {
                var c = run.captains[ci];
                if (!string.IsNullOrEmpty(c.trait) || c.veteran) continue;
                // 队长特性按节点种子定（不动下面抽卡用的随机序列）
                pool.Add(new Reward { kind = RewardKind.Captain, troop = c.group, relic = CaptainRecord.Traits[(int)((uint)(node.seed * 31 + ci * 7) % CaptainRecord.Traits.Length)] });
            }
            foreach (var r in AvailableRelics(run)) pool.Add(new Reward { kind = RewardKind.Relic, relic = r });
            // 军械库优先给本轮尚未取得的纹章和技能。已集齐时依次补晋升、新兵种、星晶和补员。
            if (node.kind == NodeKind.Armory)
            {
                pool.Add(new Reward { kind = RewardKind.Crystals, n = 30 });
                return pool.OrderBy(x => x.kind switch
                    {
                        RewardKind.Relic => 0, RewardKind.Skill => 1,
                        RewardKind.Promote or RewardKind.Captain or RewardKind.Recruit => 2,
                        RewardKind.Crystals => 3, _ => 4
                    }).ThenBy(_ => rng.Next()).Take(3).ToList();
            }
            if (run.crystals < CapCost) pool.Add(new Reward { kind = RewardKind.Crystals, n = 20 });
            var pick = new List<Reward>();
            // 精英 / Boss 保底一个纹章
            if (run.Total(run.roster) < run.cap)
            {
                var extra = pool.Where(p => p.kind == RewardKind.Reinforce).OrderBy(p => run.Get(run.roster, p.troop)).First();
                pick.Add(extra); pool.Remove(extra);
            }
            if (node.kind != NodeKind.Battle)
            {
                var rel = pool.Where(p => p.kind == RewardKind.Relic).OrderBy(_ => rng.Next()).FirstOrDefault();
                if (rel != null) { pick.Add(rel); pool.Remove(rel); }
            }
            // 其余从不同类型里各挑一个，尽量不重类
            foreach (var kind in pool.Select(p => p.kind).Distinct().OrderBy(_ => rng.Next()))
            {
                if (pick.Count >= 3) break;
                if (pick.Any(p => p.kind == kind)) continue;
                var c = pool.Where(p => p.kind == kind).OrderBy(_ => rng.Next()).First();
                pick.Add(c); pool.Remove(c);
            }
            while (pick.Count < 3 && pool.Count > 0) { var c = pool[rng.Next(pool.Count)]; pick.Add(c); pool.Remove(c); }
            while (pick.Count < 3) pick.Add(new Reward { kind = RewardKind.Crystals, n = 20 });
            return pick;
        }

        public static void Apply(RunState run, Reward r)
        {
            switch (r.kind)
            {
                case RewardKind.Reinforce: run.Add(run.roster, r.troop, r.n); break;
                case RewardKind.Recruit: run.Add(run.roster, r.troop, r.n); if (!run.unlocked.Contains(r.troop)) run.unlocked.Add(r.troop); break;
                case RewardKind.Promote: run.Add(run.tiers, r.troop, 1); break;
                case RewardKind.Relic: if (!run.relics.Contains(r.relic)) run.relics.Add(r.relic); break;
                case RewardKind.Skill: if (run.skills.Count < 2 && !run.skills.Contains(r.relic)) run.skills.Add(r.relic); break;
                case RewardKind.Captain:
                    var c = run.captains.Find(x => x.group == r.troop);
                    if (c != null)
                    {
                        c.trait = string.IsNullOrEmpty(r.relic) ? "steadfast" : r.relic;
                        if (c.trait == "steadfast") c.veteran = true;
                    }
                    break;
                case RewardKind.Crystals: run.crystals += r.n; break;
            }
        }

        // ── 遗迹：两难取舍（设计稿第 2 节）─────────────────────────────────
        /// <summary>一个取舍：拿什么换什么。kind = shrine（献兵换纹章）/ ore（挖矿得星晶、有人受伤）/ stragglers（花星晶收编散兵）。</summary>
        public struct Dilemma { public string kind, troop, relic; public int cost, gain; public bool ok; }

        public static Dilemma DilemmaOf(RunState run, MapNode node)
        {
            var rng = new System.Random(node.seed * 13 + 5);
            var kinds = new List<string> { "ore", "stragglers" };
            if (AvailableRelics(run).Any()) kinds.Add("shrine");
            var d = new Dilemma { kind = kinds[rng.Next(kinds.Count)] };
            // 涉及的兵种：现在人最多的那种（献兵 / 受伤都落在它身上，玩家一眼看得出要付出什么）
            var big = run.roster.OrderByDescending(t => t.n).FirstOrDefault();
            switch (d.kind)
            {
                case "shrine":
                    d.troop = big?.id; d.cost = 4; d.relic = AvailableRelics(run).OrderBy(_ => rng.Next()).First();
                    d.ok = big != null && run.Total(run.roster) > d.cost && big.n >= d.cost; break;
                case "ore":
                    d.troop = big?.id; d.cost = 3; d.gain = 40; d.ok = big != null && run.Total(run.roster) > d.cost && big.n >= d.cost; break;
                default:
                    var pool = run.unlocked.Concat(Recruits(run)).Distinct().ToList();
                    d.troop = pool[rng.Next(pool.Count)]; d.cost = 15; d.gain = RoleOf(d.troop) == Role.Cavalry ? 4 : 6; d.ok = run.crystals >= d.cost; break;
            }
            return d;
        }

        /// <summary>接受这个取舍。</summary>
        public static void Accept(RunState run, Dilemma d)
        {
            if (!d.ok) return;
            switch (d.kind)
            {
                case "shrine": run.Add(run.roster, d.troop, -d.cost); if (!run.relics.Contains(d.relic)) run.relics.Add(d.relic); break;
                case "ore": run.Add(run.roster, d.troop, -d.cost); run.Add(run.wounded, d.troop, d.cost); run.crystals += d.gain; break;
                default:
                    run.crystals -= d.cost; run.Add(run.roster, d.troop, d.gain);
                    if (!run.unlocked.Contains(d.troop)) run.unlocked.Add(d.troop);
                    break;
            }
        }

        // ── 补给站 ─────────────────────────────────────────────────────────
        public const int HealCost = 2, RecruitCost = 4, CapCost = 30;
        /// <summary>治疗伤兵：每人 2 星晶，立刻归队。</summary>
        public static bool Heal(RunState run, string id)
        {
            if (run.Get(run.wounded, id) <= 0 || run.crystals < HealCost) return false;
            run.Add(run.wounded, id, -1); run.Add(run.roster, id, 1); run.crystals -= HealCost; return true;
        }
        /// <summary>招募：已解锁兵种每人 4 星晶（骑兵 6）。</summary>
        public static bool Recruit(RunState run, string id)
        {
            int cost = RoleOf(id) == Role.Cavalry ? RecruitCost + 2 : RecruitCost;
            if (!run.unlocked.Contains(id) || run.crystals < cost) return false;
            run.Add(run.roster, id, 1); run.crystals -= cost; return true;
        }
        /// <summary>统率 +5：30 星晶。</summary>
        public static bool RaiseCap(RunState run)
        {
            if (run.crystals < CapCost || run.cap >= MaxCap) return false;
            run.cap = Math.Min(MaxCap, run.cap + 5); run.crystals -= CapCost; return true;
        }
    }

    /// <summary>
    /// 每章 10 战、2 次休整。休整时两路都可进中央补给站，各自另有一条通向军械库或遗迹的支路。
    /// </summary>
    public static class MapGen
    {
        public const int Layers = 12;   // 每章 10 场战斗，2 次休整

        public static List<MapNode> Generate(int seed, int chapter)
        {
            var rng = new System.Random(seed * 101 + chapter);
            var nodes = new List<MapNode>();
            var byLayer = new List<List<MapNode>>();
            int id = 0;
            for (int L = 0; L < Layers; L++)
            {
                int count = L switch { 0 or 5 or 10 => 3, 4 or 9 => 2, 11 => 1, _ => 2 + rng.Next(3) };
                var row = new List<MapNode>();
                for (int i = 0; i < count; i++)
                {
                    float x = count == 1 ? 0.5f : 0.14f + 0.72f * i / (count - 1);
                    x += (float)(rng.NextDouble() - 0.5) * (count == 1 ? 0f : 0.08f);
                    float y = 0.07f + 0.86f * L / (Layers - 1) + (float)(rng.NextDouble() - 0.5) * 0.03f;
                    var n = new MapNode { id = id++, layer = L, x = x, y = y, seed = rng.Next(1, 1 << 20), kind = NodeKind.Battle };
                    row.Add(n); nodes.Add(n);
                }
                byLayer.Add(row);
            }
            // 连线：按横向位置把相邻两层“拉链式”连起来——每个节点至少一条出线、下一层每个节点至少一条入线，不交叉
            for (int L = 0; L < Layers - 1; L++)
            {
                var a = byLayer[L]; var b = byLayer[L + 1];
                if (L == 4 || L == 9)
                {
                    bool swap = rng.Next(2) == 0;
                    b[0].kind = swap ? NodeKind.Armory : NodeKind.Ruins;
                    b[1].kind = NodeKind.Supply;
                    b[2].kind = swap ? NodeKind.Ruins : NodeKind.Armory;
                    for (int lane = 0; lane < 2; lane++)
                    {
                        a[lane].next.Add(b[lane].id);
                        a[lane].next.Add(b[lane + 1].id);
                    }
                    continue;
                }
                int i = 0, j = 0;
                a[0].next.Add(b[0].id);
                while (i < a.Count - 1 || j < b.Count - 1)
                {
                    // 往前推进 a 或 b：谁的下一个更靠左先推谁
                    bool stepA = j >= b.Count - 1 || (i < a.Count - 1 && a[i + 1].x <= b[j + 1].x);
                    if (stepA) i++; else j++;
                    if (!a[i].next.Contains(b[j].id)) a[i].next.Add(b[j].id);
                }
            }
            // 类型
            foreach (var n in nodes)
                n.kind = n.layer switch
                {
                    5 or 10 => n.kind,
                    6 when n == byLayer[6][0] || rng.Next(2) == 0 => NodeKind.Outpost,
                    7 => NodeKind.Elite,
                    9 => NodeKind.Siege,
                    11 => NodeKind.Boss,
                    _ when (chapter > 0 || n.layer > 4) && rng.Next(5) == 0 => NodeKind.Elite,
                    _ => NodeKind.Battle
                };
            return nodes;
        }
    }

    /// <summary>存档：Application.persistentDataPath/campaign.json。每个节点前存一次。</summary>
    public static class CampaignStore
    {
#if UNITY_EDITOR
        public static string TestPath;
        static string PathOf => TestPath ?? System.IO.Path.Combine(Application.persistentDataPath, "campaign.json");
#else
        static string PathOf => System.IO.Path.Combine(Application.persistentDataPath, "campaign.json");
#endif
        public static bool Exists => System.IO.File.Exists(PathOf);
        public static void Save(RunState r)
        {
            try
            {
                string tmp = PathOf + ".tmp";
                System.IO.File.WriteAllText(tmp, JsonUtility.ToJson(r));
                if (Exists) System.IO.File.Replace(tmp, PathOf, PathOf + ".bak");
                else System.IO.File.Move(tmp, PathOf);
            }
            catch (Exception e) { Debug.LogError("[Campaign] 存档失败 " + e.Message); }
        }
        public static RunState Load()
        {
            foreach (var path in new[] { PathOf, PathOf + ".bak" })
            {
                if (!System.IO.File.Exists(path)) continue;
                try
                {
                    var r = JsonUtility.FromJson<RunState>(System.IO.File.ReadAllText(path));
                    if (r?.nodes == null || r.nodes.Count == 0 || r.at >= 0 && r.Node(r.at) == null) continue;
                    r.version = 2;
                    r.cap = Mathf.Clamp(r.cap, 20, CampaignRules.MaxCap);
                    r.captains ??= new(); r.skills ??= new(); r.formation ??= new();
                    foreach (var cap in r.captains) { cap.trait ??= ""; if (cap.veteran && cap.trait == "") cap.trait = "steadfast"; }   // 旧存档：老兵队长 = 坚定
                    r.choices ??= new(); r.failed ??= new();
                    return r;
                }
                catch (Exception e) { Debug.LogWarning("[Campaign] 读档失败 " + e.Message); }
            }
            return null;
        }
        public static void Clear()
        {
            foreach (var path in new[] { PathOf, PathOf + ".bak", PathOf + ".tmp" })
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
        }
    }
}
