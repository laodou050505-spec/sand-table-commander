using System.Linq;
using WarTable.Sim;

namespace WarTable.Campaign
{
    // 地图和卡片都按本轮兵种与训练路线命名。侦察复用实际编制和遗迹规则，不消耗战斗随机数。
    public static class CampaignBriefing
    {
        static bool Zh => Loc.Current == Loc.Lang.Zh;

        public static string Chapter(int chapter) => chapter switch
        {
            0 => Zh ? "赤牙氏族" : "Redfang",
            1 => Zh ? "铁誓亡灵" : "Iron Oath",
            _ => Zh ? "余烬矿帮" : "Embers"
        };

        public static string Troop(RunState run, string id)
        {
            int tier = run.Get(run.tiers, id);
            return tier != 0 && Expedition.CanTrain(id) ? Expedition.Title(id, tier, Zh) : Loc.T("troop." + id);
        }

        public static string Captain(CaptainRecord c) => Zh ? c.name : c.group switch
        {
            Groups.Inf => "Reyn", Groups.Arch => "Erin", Groups.Cav => "Kael", _ => "Rowan"
        };

        public static string Trade(CampaignRules.Dilemma d)
        {
            string troop = Loc.T("troop." + d.troop);
            return d.kind switch
            {
                "ore" => Zh ? $"{d.cost} 名{troop}受伤，获得 {d.gain} 星晶" : $"{d.cost} {troop} wounded for {d.gain} crystals",
                "shrine" => Zh ? $"献出 {d.cost} 名{troop}，换取「{Relics.Names[d.relic].zh}」" : $"Trade {d.cost} {troop} for {Relics.Names[d.relic].en}",
                _ => Zh ? $"花 {d.cost} 星晶，招募 {d.gain} 名{troop}" : $"{d.cost} crystals for {d.gain} {troop}"
            };
        }

        public static (string title, string detail) Scout(RunState run, MapNode n)
        {
            bool zh = Zh;
            if (n.kind == NodeKind.Supply)
                return zh ? ("补给站", "治疗、招募、晋升或扩编") : ("SUPPLY", "Heal, recruit, train or raise the cap");
            if (n.kind == NodeKind.Armory)
                return zh ? ("军械库", "免费三选一 · 优先提供未拥有的纹章") : ("ARMORY", "Free pick · Unowned relics first");
            if (n.kind == NodeKind.Ruins)
            {
                var d = CampaignRules.DilemmaOf(run, n);
                string title = d.ok ? (zh ? "遗迹 · 可放弃" : "RUINS · Optional") : (zh ? "遗迹 · 资源不足" : "RUINS · Cannot trade");
                return (title, Trade(d));
            }

            var army = CampaignRules.EnemyArmy(run, n);
            int count = army.Values.Sum();
            string main = Loc.T("troop." + army.OrderByDescending(x => x.Value).First().Key);
            string kind = n.kind switch
            {
                NodeKind.Outpost => zh ? "据点" : "OUTPOST",
                NodeKind.Siege => zh ? "攻城" : "SIEGE",
                NodeKind.Boss => zh ? "章节首领" : "BOSS",
                NodeKind.Elite => CampaignRules.EliteTrait(n) switch
                {
                    1 => zh ? "精英 · 强甲" : "ARMORED ELITE",
                    2 => zh ? "精英 · 强壮" : "HARDY ELITE",
                    3 => zh ? "精英 · 援军" : "REINFORCED ELITE",
                    _ => zh ? "精英 · 夜袭" : "NIGHT RAID"
                },
                // 第 1 章前 5 层是教学节点，标题写这一仗教什么
                NodeKind.Battle when run.chapter == 0 && n.layer < 5 => n.layer switch
                {
                    0 => zh ? "行军 · 移动" : "MARCH",
                    1 => zh ? "遭遇 · 进攻" : "ATTACK",
                    2 => zh ? "会战 · 全军令" : "ARMY ORDERS",
                    3 => zh ? "侧翼 · 盾墙与包抄" : "FLANKING",
                    _ => zh ? "分兵 · 小队令" : "SQUAD ORDERS"
                },
                _ => zh ? "遭遇战" : "BATTLE"
            };
            string detail = n.kind switch
            {
                NodeKind.Outpost => zh ? "夺取后每场胜利额外获得 3 星晶" : "+3 crystals per future win",
                NodeKind.Siege => zh ? "破门或登城，击溃守军" : "Breach the gates or climb the walls",
                NodeKind.Boss => zh ? "击败首领即可获胜 · 双倍星晶" : "Defeat the boss · Double crystals",
                NodeKind.Elite => CampaignRules.EliteTrait(n) switch
                {
                    3 => zh ? $"敌军分批增援 · 主力为{main} · 星晶 ×1.5" : $"Foes arrive in waves · {main} · 1.5x crystals",
                    4 => zh ? $"夜间作战，敌军士气更高 · 星晶 ×1.5" : $"Night battle, bold foes · 1.5x crystals",
                    _ => zh ? $"主力为{main} · 星晶 ×1.5" : $"{main} · 1.5x crystals"
                },
                _ => zh ? $"主力为{main} · 胜后三选一" : $"{main} · Choose 1 of 3 rewards"
            };
            return (zh ? $"{kind}  ·  敌军 {count} 人" : $"{kind}  ·  {count} foes", detail);
        }
    }
}
