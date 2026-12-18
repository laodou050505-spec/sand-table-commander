using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WarTable.Game;
using WarTable.Sim;

namespace WarTable.Campaign
{
    /// <summary>
    /// 玩法版（肉鸽战役）的总控：主菜单“出征” → 作战地图（CampaignMap）→ 选下一站 →
    ///   赢了：胜利即存入战果和奖励 → 继续进军 → 三选一 → 回地图。失败可重试或回地图，不扣兵。
    ///   补给站：治疗、招募、晋升、扩编。军械库免费三选一，优先纹章。
    /// 战役固定中古风格（Settings.EraOverride，不改演示里选的风格）。每次落定都存档（CampaignStore），下次从当前节点继续。
    /// </summary>
    public class CampaignDirector : MonoBehaviour
    {
        public enum State { Off, Map, Battle, Reward, Supply, End, Academy }
        public State Now { get; private set; } = State.Off;
        public string CardGuide { get; private set; }
        public RunState Run { get; private set; }
        public CampaignMap Map { get; private set; }
        public CampaignCards Cards { get; private set; }

        WarGame game;
        Transform mapRoot, cardsRoot;
        MapNode node;
        List<TroopCount> muster = new(), fought = new();
        List<BlockPlan> deployment;
        int attempt;
        CampaignRules.Outcome outcome; bool hasOutcome;
        readonly List<(GameObject g, bool was)> hidden = new();

        /// <summary>WarGame.Begin 要不要用战役的军队。</summary>
        public bool Pending => Now == State.Battle && node != null;

        // ───────────────────────────────────────────── 进出
        // Place the same map the player will use, with selection disabled while the table moves.
        public void PrepareTable(WarGame g)
        {
            game = g;
            Settings.EraOverride = 0;
            Run = CampaignStore.Load();
            if (Run == null || Run.nodes == null || Run.nodes.Count == 0) { Run = CampaignRules.NewRun(Random.Range(1, 1 << 20)); CampaignStore.Save(Run); Debug.Log("[Campaign] 新战役 种子 " + Run.seed); }
            else Debug.Log($"[Campaign] 继续战役：第 {Run.battles} 场后，停在节点 {Run.at}");
            muster = Run.hasSelection && Run.selected != null ? Copy(Run.selected) : CampaignRules.DefaultMuster(Run);
            EnsureViews();
            LayOutMap(false);
        }

        public void Enter(WarGame g)
        {
            if (!Map || !Map.gameObject.activeSelf || Now != State.Off) PrepareTable(g);
            Now = Run.over ? State.End : State.Map;
            Map.Live = !Run.over;
            if (Run.over) { ShowEnd(); return; }
            node = Run.Node(Run.at);
            if (Run.pending == "battle" && Run.Reachable().Any(x => x.id == Run.battleNode))
            {
                muster = Copy(Run.lastMuster);
                Arrive(Run.Node(Run.battleNode)); return;
            }
            if (Run.pending == "supply") { Map.Live = false; Now = State.Supply; ShowSupply(); }
            if (Run.pending == "ruins" && node != null) { Map.Live = false; Now = State.Reward; ShowDilemma(CampaignRules.DilemmaOf(Run, node)); }
            if (Run.pending == "reward" && Run.choices.Count > 0) { Map.Live = false; Now = State.Reward; ShowRewards(Run.choices); }
        }

        static List<TroopCount> Copy(List<TroopCount> from) =>
            from.Where(t => t.n > 0).Select(t => new TroopCount(t.id, t.n)).ToList();

        // 战斗以布阵为续玩点。奖励/补给在选择时已存盘，不在离开时重算或重抽。
        void Checkpoint()
        {
            if (Now is State.Map or State.Academy)
            {
                Run.hasSelection = true;
                Run.selected = Copy(muster);
            }
            else if (Now == State.Battle && Run.pending == "battle" && deployment != null)
                Expedition.Remember(Run, deployment, IsSiege);
            else return;
            CampaignStore.Save(Run);
        }

        void OnApplicationPause(bool paused) { if (paused) Checkpoint(); }

        public void Exit()
        {
            Checkpoint();
            deployment = null;
            hasOutcome = false;
            Settings.EraOverride = -1;
            StopAllCoroutines();
            if (Cards) Cards.StopAllCoroutines();
            if (Cards) Cards.Clear();
            HideMap();
            Now = State.Off; node = null;
        }

        void EnsureViews()
        {
            if (!mapRoot)
            {
                mapRoot = new GameObject("CampaignMap").transform;
                mapRoot.SetParent(game.board, false);
                Map = mapRoot.gameObject.AddComponent<CampaignMap>();
                Map.OnPick += Arrive;
                Map.OnAcademy += ShowAcademy;
                cardsRoot = new GameObject("CampaignCards").transform; cardsRoot.SetParent(game.board, false);   // 不挂在地图下：地图重画时会清掉自己的子物体
                var cr = cardsRoot;
                Cards = cr.gameObject.AddComponent<CampaignCards>();
                Cards.OnPick += OnCard;
            }
            // 沙盘根节点按 1.15 放大（BoardMap.BoardScale）：地图根缩回 1，本地单位 = 默认大小下的米；转 180° 让 +Z 朝远处
            mapRoot.localScale = Vector3.one / BoardMap.BoardScale;
            mapRoot.localRotation = Quaternion.Euler(0f, 180f, 0f);
            mapRoot.localPosition = new Vector3(0f, 0.004f / BoardMap.BoardScale, 0f);
            cardsRoot.localScale = mapRoot.localScale; cardsRoot.localRotation = mapRoot.localRotation; cardsRoot.localPosition = mapRoot.localPosition;
            Map.owner = Cards.owner = game;
            Map.mr = game.mr; Map.editorCam = game.previewCamera; Map.sound = game.sound;
            Cards.mr = game.mr; Cards.editorCam = game.previewCamera; Cards.sound = game.sound;
        }

        /// <summary>显示地图：沙盘上的地形、布景先收起来（木框留着），铺上作战图。</summary>
        void LayOutMap(bool live)
        {
            game.board.gameObject.SetActive(true);
            if (hidden.Count == 0)
                foreach (Transform c in game.board)
                {
                    if (c == mapRoot || c == cardsRoot || c.name == "Frame" || !c.gameObject.activeSelf) continue;
                    hidden.Add((c.gameObject, true)); c.gameObject.SetActive(false);
                }
            mapRoot.gameObject.SetActive(true);
            Map.Live = live;
            Map.Build(Run, muster);
        }

        void ShowMap(bool live = true)
        {
            LayOutMap(live && !Run.over);
            Now = Run.over ? State.End : State.Map;
            if (Run.over) ShowEnd();
        }

        void HideMap()
        {
            // 12-18：离图/进入战斗时无条件清掉一切悬浮卡片，杜绝结算卡或事件卡残留穿插战场
            if (Cards) { Cards.StopAllCoroutines(); Cards.Clear(); }
            foreach (var (g, was) in hidden) if (g) g.SetActive(was);
            hidden.Clear();
            if (mapRoot) mapRoot.gameObject.SetActive(false);
        }

        // ───────────────────────────────────────────── 到了某个节点
        void Arrive(MapNode n)
        {
            node = n;
            Run.hasSelection = false;
            Run.selected = null;
            switch (n.kind)
            {
                case NodeKind.Supply:
                    Run.pending = "supply";
                    n.done = true; Run.at = n.id; CampaignStore.Save(Run);
                    Map.Refresh(); Map.Live = false;
                    Now = State.Supply; ShowSupply();
                    break;
                case NodeKind.Ruins:
                    Run.pending = "ruins";
                    n.done = true; Run.at = n.id; CampaignStore.Save(Run);
                    Map.Refresh(); Map.Live = false;
                    Now = State.Reward; ShowDilemma(CampaignRules.DilemmaOf(Run, n));
                    break;
                case NodeKind.Armory:
                    Run.pending = "reward"; Run.choices = CampaignRules.Rewards(Run, n);
                    n.done = true; Run.at = n.id; CampaignStore.Save(Run);
                    Map.Refresh(); Map.Live = false;
                    Now = State.Reward; ShowRewards(Run.choices);
                    break;
                default:
                    fought = Copy(muster);
                    attempt = Run.failed.Contains(n.id) ? 1 : 0;
                    if (Run.pending == "battle" && Run.battleNode == n.id) attempt = Mathf.Max(attempt, Run.battleAttempt);
                    Run.battleAttempt = attempt;
                    hasOutcome = false;
                    Run.lastMuster = fought; Run.battleNode = n.id;
                    Run.pending = "battle"; CampaignStore.Save(Run);
                    Now = State.Battle;
                    HideMap();
                    game.BeginCampaignBattle();
                    break;
            }
        }

        // ───────────────────────────────────────────── 战斗（WarGame 调）
        public (ArmySpec me, ArmySpec foe, int seed) BattleSetup() => (Expedition.Army(Run, fought), CampaignRules.EnemyArmy(Run, node), node.seed + attempt * 977);

        public bool IsSiege => Expedition.Siege(Run, node);
        public float Remaining { get; private set; }
        public MapNode Current => node;
        public void AfterSetup(Battle b, List<BlockPlan> blocks)
        {
            deployment = blocks;
            CampaignRules.ApplyBonuses(b, Run, node);
            Remaining = 0;
        }
        public void StartClock(List<BlockPlan> blocks)
        {
            Remaining = 180;
            Expedition.Remember(Run, blocks, IsSiege);
            CampaignStore.Save(Run);
        }
        public void TickClock(float dt)
        {
            if (game.Now != WarGame.Phase.Fight) return;
            Remaining = Mathf.Max(0, Remaining - dt);
            if (Remaining > 0) return;
            game.Battle.ResolveTimeout();
        }
        /// <summary>
        /// 12-15：手动指挥时，全军令可提前打出指挥技——首次「坚守」= 重整（全军士气 ≥80、溃兵归队），首次「冲锋」= 强攻 8 秒。
        /// 与自动作战的被动触发共用 Battle.RallyReady / RushReady，同一仗各只生效一次，不会双发。
        /// </summary>
        public void CommandSkill(OrderRack.Order order)
        {
            var b = game.Battle;
            if (b == null) return;
            if (order == OrderRack.Order.Hold && b.RallyReady)
            {
                b.RallyReady = false;
                foreach (var a in b.Alive(0)) { a.Morale = System.Math.Max(80, a.Morale); a.Routed = false; }
                game.Command.Say(Zh ? "重整 · 全军恢复士气" : "Rally · Morale restored");
            }
            if (order == OrderRack.Order.Charge && b.RushReady)
            {
                b.RushReady = false; b.RushUntil = b.Time + 8;
                game.Command.Say(Zh ? "强攻 · 8 秒内伤害提高" : "Assault · +30% for 8s");
            }
        }
        static bool Zh => Loc.Current == Loc.Lang.Zh;

        /// <summary>分出胜负：将胜利和待选奖励一起保存；失败保留出战前的军队。</summary>
        public CampaignRules.Outcome BattleOver(Battle b)
        {
            if (hasOutcome) return outcome;
            var alive = new Dictionary<string, int>();
            foreach (var a in b.Agents) if (a.Team == 0 && a.Alive) alive[Expedition.Slot(a)] = (alive.TryGetValue(Expedition.Slot(a), out var k) ? k : 0) + 1;
            outcome = CampaignRules.Resolve(Run, node, fought, alive, b.Winner == 0, attempt == 0);
            if (b.Winner == 0 && Run.chapter == 0 && node.layer == 4) Tutorial.CampaignDone = true;   // 打赢第 5 层 = 肉鸽教学学完
            hasOutcome = true;
            Run.pending = "";
            if (outcome.won)
            {
                Expedition.Record(Run, b);
                CampaignRules.Commit(Run, node, fought, outcome);
                if (!Run.over)
                {
                    Run.pending = "reward";
                    Run.choices = CampaignRules.Rewards(Run, node);
                }
            }
            else if (!Run.failed.Contains(node.id)) Run.failed.Add(node.id);
            CampaignStore.Save(Run);
            Debug.Log($"[Campaign] 战斗结束 胜={outcome.won} 出 {outcome.sent} 活 {outcome.alive} 阵亡 {outcome.dead} 伤 {outcome.wounded} 星 {outcome.stars} 星晶 {outcome.crystals}");
            return outcome;
        }

        /// <summary>结算板“再战”：这一仗重来，兵力原样。</summary>
        public void Retry()
        {
            if (!hasOutcome || outcome.won) return;
            Run.battleAttempt = ++attempt;
            Run.retries++; Run.pending = "battle"; hasOutcome = false;
            CampaignStore.Save(Run);
        }

        /// <summary>胜利时展示已存好的奖励。失败后回地图，不扣兵力。</summary>
        public void Continue()
        {
            deployment = null;
            if (hasOutcome && outcome.won)
            {
                muster = CampaignRules.DefaultMuster(Run);
                ShowMap(false);
                if (Run.over) return;   // Boss 打赢了：ShowMap 里出结束卡
                Now = State.Reward;
                ShowRewards(Run.choices);
            }
            else
            {
                muster = muster.Where(t => t.n > 0).ToList();
                ShowMap();
            }
            hasOutcome = false;
        }

        // ───────────────────────────────────────────── 卡片
        static string Sgn(int n) => (n >= 0 ? "+" : "-") + Mathf.Abs(n);

        void ShowRewards(List<Reward> rw)
        {
            CardGuide = node?.kind == NodeKind.Armory
                ? (Zh ? "军械库 · 免费选一张带走" : "Armory · Choose one free reward")
                : (Zh ? "战利品 · 点选一张，或指向卡片捏合领取" : "Spoils · Tap or point and pinch to claim one reward");
            var defs = new List<CampaignCards.Def>();
            foreach (var r in rw)
                defs.Add(RewardCard(r));
            Cards.Show(defs);
        }

        CampaignCards.Def RewardCard(Reward r)
        {
            var d = new CampaignCards.Def { tag = r };
            switch (r.kind)
            {
                case RewardKind.Reinforce:
                case RewardKind.Recruit:
                    d.header = r.kind == RewardKind.Recruit ? "recruit_new" : "reinforce";
                    d.icon = "troop_" + r.troop; d.caption = CampaignBriefing.Troop(Run, r.troop); d.number = Sgn(r.n); break;
                case RewardKind.Promote: d.header = "promote"; d.icon = "badge_promote"; d.caption = CampaignBriefing.Troop(Run, r.troop); d.desc = CampaignArt.D("promote"); break;
                case RewardKind.Relic: d.header = "relic"; d.icon = "badge_" + r.relic; d.name = CampaignArt.L("relic_" + r.relic); d.desc = CampaignArt.D("relic_" + r.relic); break;
                case RewardKind.Skill:
                    bool rally = r.relic == "rally";
                    d.title = Settings.ManualCombat ? (Zh ? "指挥技" : "SKILL") : (Zh ? "自动技能" : "PASSIVE"); d.icon = "badge_resolve";
                    d.caption = rally ? (Zh ? "重整" : "Rally") : (Zh ? "强攻" : "Assault");
                    d.detail = Settings.ManualCombat   // 亲自指挥时由坚守 / 冲锋令触发
                        ? (rally ? (Zh ? "首次坚守恢复士气" : "First hold restores morale") : (Zh ? "首次冲锋增伤 8 秒" : "First charge +30% for 8s"))
                        : (rally ? (Zh ? "首次士气低于 30 时全军恢复士气" : "Restore morale when an ally drops below 30") : (Zh ? "首次命中后增伤 30%，持续 8 秒" : "First hit grants +30% damage for 8s"));
                    break;
                case RewardKind.Captain:
                    var captain = Run.captains.Find(c => c.group == r.troop);
                    d.title = Zh ? "队长晋升" : "CAPTAIN"; d.icon = "badge_veterans";
                    string trait = string.IsNullOrEmpty(r.relic) ? "steadfast" : r.relic;   // 队长特性：不溃逃 / 坚壁 / 疾行 / 鼓舞
                    d.caption = CampaignBriefing.Captain(captain) + " · " + CaptainRecord.TraitName(trait, Zh);
                    d.detail = CaptainRecord.TraitDesc(trait, Zh);
                    break;
                case RewardKind.Crystals: d.header = "crystals"; d.icon = "badge_crystals"; d.number = Sgn(r.n); break;
            }
            return d;
        }

        /// <summary>遗迹：两张卡——左边“交换”（付出什么 → 得到什么），右边“原样离开”。付不起的那张压暗。</summary>
        void ShowDilemma(CampaignRules.Dilemma d)
        {
            CardGuide = CampaignBriefing.Trade(d) + (d.ok ? "" : Zh ? " · 资源不足" : " · Unavailable");
            var take = new CampaignCards.Def { header = "dilemma_" + d.kind, desc = CampaignArt.D("dilemma_" + d.kind), enabled = d.ok, tag = d };
            switch (d.kind)
            {
                // 卡中间 = 得到什么，卡底红字 = 付出什么
                case "shrine": take.header = "shrine"; take.icon = "badge_" + d.relic; take.name = CampaignArt.L("relic_" + d.relic); take.desc = CampaignArt.D("relic_" + d.relic); take.cost = d.cost.ToString(); take.costIcon = "troop_" + d.troop; break;
                case "ore": take.header = "ore"; take.icon = "badge_crystals"; take.name = CampaignArt.L("crystals"); take.number = "+" + d.gain; take.cost = d.cost.ToString(); take.costIcon = "badge_heal"; take.desc = null; break;   // 卡上放不下三行：说明省掉（抬头 + 卡底的绷带已经说清了）
                default: take.header = "stragglers"; take.icon = "troop_" + d.troop; take.caption = CampaignBriefing.Troop(Run, d.troop); take.number = "+" + d.gain; take.cost = d.cost.ToString(); take.desc = null; break;
            }
            Cards.Show(new List<CampaignCards.Def> { take, new() { header = "pass_by", icon = "badge_depart", tag = "depart" } });
        }

        void ShowSupply()
        {
            CardGuide = Zh ? "补给站 · 花费星晶整备，完成后选「出发」" : "Supply · Spend crystals, then select Move Out";
            Cards.Show(SupplyDefs());
        }

        List<CampaignCards.Def> SupplyDefs()
        {
            var defs = new List<CampaignCards.Def>();
            int wnd = Run.Total(Run.wounded);
            defs.Add(new CampaignCards.Def { header = "heal", icon = "badge_heal", name = CampaignArt.L("all_wounded"), number = wnd > 0 ? Sgn(wnd) : "0", cost = (wnd * CampaignRules.HealCost).ToString(), enabled = wnd > 0 && Run.crystals >= wnd * CampaignRules.HealCost, tag = "heal" });
            defs.Add(new() { header = "recruit", icon = "troop_kd_knight", caption = Zh ? "选择兵种" : "Recruit", detail = Zh ? "可解锁轻骑与重锤" : "Unlock riders & hammers", tag = "roster" });
            defs.Add(new() { header = "promote", icon = "badge_promote", caption = Zh ? "分支训练" : "Training", detail = Zh ? "选择晋升方向" : "Choose a path", tag = "train" });
            defs.Add(new() { header = "cap", icon = "badge_cap", name = CampaignArt.L("cap_plus"), number = Run.cap < CampaignRules.MaxCap ? Run.cap + "+5" : Run.cap.ToString(), cost = CampaignRules.CapCost.ToString(), enabled = Run.crystals >= CampaignRules.CapCost && Run.cap < CampaignRules.MaxCap, tag = "cap" });
            defs.Add(new() { header = "shop", icon = "badge_shop", caption = Zh ? "补兵 · 皮肤" : "Troops & skins", detail = Zh ? "不消耗星晶" : "No crystals needed", tag = "shop" });
            defs.Add(new CampaignCards.Def { header = "depart", icon = "badge_depart", tag = "depart" });
            return defs;
        }

        // ───────────────────────────────────────────── 军需处（12-15 付费项；未接充值，金额无限，卡底只标价）
        CampaignCards.Def ShopBack() => new() { title = Zh ? "返回" : "BACK", icon = "badge_depart", tag = "shopback" };
        static string Price(int cents) => Wallet.Label(cents);   // 美元标价，卡底不放货币图标

        void ShopPage()
        {
            int miss = Replenish.Missing(Run);
            var defs = new List<CampaignCards.Def>
            {
                new() { header = "replenish", icon = "badge_replenish", caption = Zh ? "补满统率" : "Refill to cap", number = miss > 0 ? "+" + miss : "0",
                        cost = Price(Wallet.ReplenishPrice), costIcon = null, enabled = miss > 0, tag = "replenish" },
                new() { header = "skins", icon = "badge_skin", caption = Zh ? "写实涂装" : "Grim liveries", detail = Zh ? "每个兵种一套" : "One per troop", tag = "skins0" },
                new() { header = "custom_skin", icon = "badge_custom", caption = Zh ? "上传图片" : "Upload a picture", detail = Zh ? "按你的图做专属皮肤" : "A skin made from it", tag = "custom0" },
                Back(),
            };
            Cards.Show(defs);
        }

        List<string> SkinTroops() => SkinCatalog.Troops.OrderBy(t => Run.unlocked.Contains(t) ? 0 : 1).ToList();

        /// <summary>现成皮肤：每页 4 个兵种。没买 = 标价；买了 = 点一下在原版 / 现成 / 专属之间切换；模型还没做好 = 压暗「制作中」。</summary>
        void SkinsPage(int page)
        {
            var all = SkinTroops(); var defs = new List<CampaignCards.Def>();
            foreach (var id in all.Skip(page * 4).Take(4))
            {
                var d = new CampaignCards.Def { header = "skins", icon = "troop_" + id, caption = SkinCatalog.Name(id, Zh), tag = "skin:" + id + ":" + page };
                if (!SkinCatalog.Ready(id)) { d.detail = Zh ? "制作中" : "In the works"; d.enabled = false; }
                else if (!SkinStore.Owned(id)) { d.detail = Zh ? "购买后立即换上" : "Wear it at once"; d.cost = Price(Wallet.SkinPrice); d.costIcon = null; }
                else d.detail = WearText(id);
                defs.Add(d);
            }
            if (all.Count > 4) defs.Add(new() { title = Zh ? "翻页" : "NEXT", icon = "badge_depart", tag = "skins" + ((page + 1) * 4 < all.Count ? page + 1 : 0) });
            defs.Add(ShopBack());
            Cards.Show(defs);
        }

        string WearText(string id) => SkinStore.Equipped(id) switch
        {
            "ready" => Zh ? "已穿上 · 点击换回" : "Worn · tap to switch",
            "custom" => Zh ? "专属皮肤 · 点击切换" : "Your skin · tap to switch",
            _ => Zh ? "已拥有 · 点击穿上" : "Owned · tap to wear",
        };

        /// <summary>定制皮肤：先选兵种；订单在做 = 倒计时；做好了 = 点一下切换；没下过单 = 「上传图片」+ 标价。</summary>
        void CustomPage(int page)
        {
            SkinStore.Deliver();
            var all = SkinTroops(); var defs = new List<CampaignCards.Def>();
            foreach (var id in all.Skip(page * 4).Take(4))
            {
                var d = new CampaignCards.Def { icon = "troop_" + id, caption = CampaignArt.Has(CampaignArt.L("troop_" + id)) ? null : id, tag = "custom:" + id + ":" + page };
                if (d.caption == null) d.name = CampaignArt.L("troop_" + id);
                if (SkinStore.Pending(id))
                {
                    int s = SkinStore.SecondsLeft(id);
                    d.header = "custom_skin"; d.number = null; d.detail = Zh ? $"制作中 · 约 {Mathf.Max(1, (s + 59) / 60)} 分钟" : $"Making · ~{Mathf.Max(1, (s + 59) / 60)} min"; d.enabled = false;
                }
                else if (SkinStore.HasCustom(id)) { d.header = "skin_ready"; d.detail = WearText(id); }
                else
                {
                    d.header = "upload"; d.cost = Price(Wallet.CustomSkinPrice); d.costIcon = null;
                    d.detail = SkinCatalog.Ready(id) ? (Zh ? "选一张图上传" : "Pick a picture") : (Zh ? "底模制作中" : "Base skin in the works");
                    d.enabled = SkinCatalog.Ready(id);
                }
                defs.Add(d);
            }
            if (all.Count > 4) defs.Add(new() { title = Zh ? "翻页" : "NEXT", icon = "badge_depart", tag = "custom" + ((page + 1) * 4 < all.Count ? page + 1 : 0) });
            defs.Add(ShopBack());
            Cards.Show(defs);
        }

        void PickSkin(string arg)
        {
            var parts = arg.Split(':'); string id = parts[1]; int page = int.Parse(parts[2]);
            if (!SkinStore.Owned(id)) SkinStore.Buy(id); else SkinStore.Cycle(id);
            Debug.Log($"[Store] 皮肤 {id} → {SkinStore.Equipped(id)}");
            SkinsPage(page);
        }

        void PickCustom(string arg)
        {
            var parts = arg.Split(':'); string id = parts[1]; int page = int.Parse(parts[2]);
            if (SkinStore.HasCustom(id)) { SkinStore.Cycle(id); CustomPage(page); return; }
            var (bytes, name) = SkinStore.PickImage();
            if (bytes == null)
            {
                // 扫码上传页还没开放：没选到图就什么都不扣，留在这一页
                Debug.Log("[Store] 未选择图片（扫码上传即将开放；设备上可把图放进 persistentDataPath/skin_uploads）");
                CustomPage(page); return;
            }
            SkinStore.SubmitCustom(id, bytes, name);
            CustomPage(page);
        }

        float deliverCheck;
        void Update()
        {
            if (Now == State.Off || (deliverCheck -= Time.unscaledDeltaTime) > 0) return;
            deliverCheck = 2f;
            var got = SkinStore.Deliver();
            if (got.Count == 0) return;
            Debug.Log("[Store] 专属皮肤到货：" + string.Join(",", got));
            if (game && game.sound) game.sound.Cue("stamp");
            // 正在看定制页：就地刷新，卡面换成「专属皮肤」
            if (Now == State.Supply && Cards.Showing && customPage >= 0) CustomPage(customPage);
        }
        int customPage = -1;

        CampaignCards.Def Back() => new() { title = Zh ? "返回" : "BACK", icon = "badge_depart", tag = "back" };

        void RosterPage(bool train, int page, bool refresh = false)
        {
            CardGuide = train ? (Zh ? "选择要训练的兵种 · 金色兵名表示已晋升" : "Choose a unit to train · Gold names indicate promotions")
                : (Zh ? "点一次招募 1 人 · 首次解锁获得 4 人" : "Tap to recruit one · Unlocks grant four troops");
            var options = (train ? Run.unlocked.Where(Expedition.CanTrain) :
                Run.unlocked.Concat(new[] { "kd_knight", "kd_hammer" }).Distinct()).ToList();
            var defs = new List<CampaignCards.Def>();
            foreach (var id in options.Skip(page * 4).Take(4))
            {
                bool locked = !Run.unlocked.Contains(id);
                int tier = Run.Get(Run.tiers, id);
                int cost = locked ? 20 : CampaignRules.RecruitCost + (id == "kd_knight" ? 2 : 0);
                var d = new CampaignCards.Def { icon = "troop_" + id, caption = CampaignBriefing.Troop(Run, id),
                    header = train ? "promote" : locked ? "recruit_new" : "recruit" };
                if (train)
                {
                    d.tag = "path:" + id; d.enabled = Mathf.Abs(tier) < 2;
                    d.detail = tier == 0 ? (Zh ? "初阶训练" : "Basic training") : d.enabled ? (Zh ? "选择专精" : "Specialize") : (Zh ? "已完成专精" : "Fully trained");
                }
                else
                {
                    d.tag = (id, page); d.cost = cost.ToString(); d.enabled = Run.crystals >= cost;
                    d.repeat = true;
                    d.detail = locked ? (Zh ? "解锁 +4" : "Unlock +4") : (Zh ? "在营 " : "Ready ") + Run.Get(Run.roster, id) + "  +1";
                }
                defs.Add(d);
            }
            if (options.Count > 4) defs.Add(new() { title = Zh ? "翻页" : "NEXT", icon = "badge_depart",
                tag = (train ? "train" : "roster") + ((page + 1) * 4 < options.Count ? (page + 1).ToString() : "") });
            defs.Add(Back());
            if (refresh && Cards.Count == defs.Count)
            {
                for (int i = 0; i < defs.Count; i++) Cards.Redraw(i, defs[i]);
            }
            else Cards.Show(defs);
        }

        void Training(string id)
        {
            CardGuide = Zh ? "专精二选一，本轮无法更改" : "Specializations last for this campaign and cannot be changed";
            int tier = Run.Get(Run.tiers, id);
            var defs = new List<CampaignCards.Def>();
            foreach (var target in tier == 0 ? new[] { 1 } : new[] { 2, -2 })
            {
                int cost = target == 1 ? 15 : 30;
                var effect = Expedition.Title(id, target, false) switch
                {
                    "Guardian" => Zh ? "正面仅受两成伤害" : "Block 80% in front",
                    "Duelist" => Zh ? "侧击伤害提高" : "Stronger flanking",
                    "Halberd" => Zh ? "对骑兵增伤" : "Anti-cavalry",
                    "Standard" => Zh ? "附近友军不溃逃" : "Steady nearby allies",
                    "Longbow" => Zh ? "射程增加" : "Longer range",
                    "Crossbow" => Zh ? "攻击穿甲" : "Armor piercing",
                    "Knight" => Zh ? "冲撞重挫士气" : "Crushing charge",
                    "Horse bow" => Zh ? "骑射机动" : "Mounted archery",
                    "Siege" => Zh ? "破门伤害翻倍" : "Double gate damage",
                    "Breaker" => Zh ? "克制盾墙" : "Break shield walls",
                    _ => Zh ? "生命和士气提升" : "Health and morale"
                };
                defs.Add(new() { header = "promote", icon = "troop_" + id, caption = Expedition.Title(id, target, Zh),
                    detail = effect, cost = cost.ToString(), enabled = Run.crystals >= cost, tag = (id, target, cost) });
            }
            defs.Add(Back()); Cards.Show(defs);
        }

        /// <summary>编辑器验收：直接打开补给站（不走地图）。</summary>
        public void TestSupply() { Map.Live = false; Now = State.Supply; ShowSupply(); }
        /// <summary>编辑器验收：直接打第 layer 层以后的第一个 kind 节点（不走地图动画）。</summary>
        public void TestNode(int layer, NodeKind kind)
        {
            var n = Run.nodes.FirstOrDefault(x => x.layer >= layer && x.kind == kind);
            if (n != null) Arrive(n);
        }

        /// <summary>编辑器验收：直接摆出第 k 个节点的三选一 / 战役结束卡。</summary>
        public void TestRewards(int k) { Map.Live = false; Now = State.Reward; ShowRewards(CampaignRules.Rewards(Run, Run.nodes[k])); }
        public void TestEnd(bool won) { Run.won = won; ShowEnd(); }

        /// <summary>编辑器验收：直接打开某种遗迹取舍（shrine / ore / stragglers）。</summary>
        public void TestDilemma(string kind)
        {
            Map.Live = false; Now = State.Reward;
            for (int s = 1; s < 500; s++) { var n = new MapNode { seed = s }; var d = CampaignRules.DilemmaOf(Run, n); if (d.kind == kind) { ShowDilemma(d); return; } }
        }

        void ShowEnd()
        {
            Map.Live = false;
            Now = State.End;
            CardGuide = Zh ? $"本轮获胜 {Run.wins} 场 · 重试 {Run.retries} 次 · 累计荣誉 {Run.honor}"
                           : $"{Run.wins} wins · {Run.retries} retries · {Run.honor} total honor";
            var defs = new List<CampaignCards.Def>
            {
                new() { header = Run.won ? "victory" : "defeat", icon = "badge_veterans", caption = Zh ? "返回主菜单" : "Main menu", tag = "end" },
                new() { header = "newrun", icon = "badge_depart", caption = Zh ? "选择难度" : "Select difficulty", tag = "levels" }
            };
            // 12-15 付费项：战败时「重整旗鼓」补满兵力继续这一轮（未接充值，只标价）
            if (!Run.won) defs.Insert(1, new() { header = "replenish", icon = "badge_replenish", caption = Zh ? "重整旗鼓" : "Rally the army", detail = Zh ? "补满兵力，继续这一轮" : "Refill and carry on",
                cost = Price(Wallet.ReplenishPrice), costIcon = null, tag = "revive" });
            Cards.Show(defs);
        }

        void ShowAcademy()
        {
            Map.Live = false;
            Now = State.Academy;
            int h = Run.honor;
            string next = h switch
            {
                < 5 => Zh ? "5 荣誉 · 强攻" : "5 · Assault",
                < 8 => Zh ? "8 荣誉 · 盾墙" : "8 · Shield Wall",
                < 10 => Zh ? "10 荣誉 · 双手剑士" : "10 · Greatswordsman",
                < 16 => Zh ? "16 荣誉 · 医官" : "16 · Field Medics",
                < 20 => Zh ? "20 荣誉 · 矮人弩手" : "20 · Crossbowman",
                < 90 => (Zh ? "挑战阶 " : "Challenge ") + (CampaignRules.MaxDifficulty(h) + 1) + " · " + (h / 30 + 1) * 30,
                _ => Zh ? "已全部解锁" : "All unlocked"
            };
            CardGuide = (Zh ? "战争学院 · 胜利 +1 荣誉，首领 +5 · " : "Academy · +1 honor per win, +5 for bosses · ") +
                (h >= 90 ? next : (Zh ? "下项解锁 " : "Next unlock ") + next);
            int count = Run.relics.Count + Run.skills.Count;
            Cards.Show(new CampaignCards.Def[]
            {
                new() { title = Zh ? "本轮加成" : "BONUSES", icon = "badge_resolve", caption = Zh ? $"纹章 {Run.relics.Count} · 技能 {Run.skills.Count}" : $"{Run.relics.Count} relics · {Run.skills.Count} skills",
                    detail = count == 0 ? (Zh ? "尚未获得" : "None yet") : (Zh ? "查看效果" : "Inspect"), enabled = count > 0, tag = "bonuses" },
                new() { header = "newrun", icon = "badge_veterans", caption = (Zh ? "累计荣誉 " : "Honor ") + h,
                    detail = Zh ? "选择难度 · 保留荣誉" : "Select tier · Keep honor", tag = "levels" },
                new() { title = Zh ? "返回地图" : "MAP", icon = "badge_depart", tag = "map" }
            });
        }

        void ShowBonuses(int page)
        {
            CardGuide = Zh ? "已生效的纹章与技能 · 本轮远征结束后重置" : "Active bonuses · Reset on a new campaign";
            var rewards = Run.relics.Select(id => new Reward { kind = RewardKind.Relic, relic = id })
                .Concat(Run.skills.Select(id => new Reward { kind = RewardKind.Skill, relic = id })).ToList();
            var defs = rewards.Skip(page * 3).Take(3).Select(RewardCard).ToList();
            foreach (var d in defs) d.tag = "academy";
            if (rewards.Count > 3) defs.Add(new() { title = Zh ? "翻页" : "NEXT", icon = "badge_depart",
                caption = $"{page + 1} / {(rewards.Count + 2) / 3}", tag = (System.Action)(() => ShowBonuses((page + 1) * 3 < rewards.Count ? page + 1 : 0)) });
            defs.Add(new() { title = Zh ? "返回" : "BACK", icon = "badge_depart", tag = "academy" });
            Cards.Show(defs);
        }

        void ShowLevels()
        {
            CardGuide = Zh ? "选择新战役难度 · 每 30 荣誉解锁一阶，最高三阶" : "New campaign · Unlock tiers 1–3 every 30 honor";
            var defs = new List<CampaignCards.Def>();
            for (int i = 0; i <= CampaignRules.MaxDifficulty(Run.honor); i++)
            {
                int level = i;
                defs.Add(new() { title = i == 0 ? (Zh ? "普通" : "NORMAL") : (Zh ? "挑战 " : "TIER ") + i, icon = i == 0 ? "badge_recruit" : "badge_bulwark",
                    caption = i == 0 ? (Zh ? "标准敌军" : "Standard") : (Zh ? "敌军增多" : "More enemies"),
                    tag = (System.Action)(() => ConfirmRun(level)) });
            }
            defs.Add(new() { title = Zh ? "返回" : "BACK", icon = "badge_depart", tag = Run.over ? "summary" : "academy" });
            Cards.Show(defs);
        }

        void ConfirmRun(int level)
        {
            CardGuide = Zh ? "新战役将覆盖当前进度，保留累计荣誉和解锁内容" : "Replace this campaign? Honor and unlocks carry over.";
            Cards.Show(new CampaignCards.Def[]
            {
                new() { title = Zh ? "取消" : "CANCEL", icon = "badge_depart", tag = Run.over ? "summary" : "map" },
                new() { title = Zh ? "确认重开" : "RESTART", icon = "badge_recruit",
                    caption = level == 0 ? (Zh ? "普通" : "Normal") : (Zh ? "挑战 " : "Tier ") + level,
                    detail = (Zh ? "保留荣誉 " : "Keep honor ") + Run.honor, tag = level }
            });
        }

        void OnCard(CampaignCards.Def d)
        {
            if (d.tag is System.Action navigate) { navigate(); return; }
            if (d.tag is int level)
            {
                Run = CampaignRules.NewRun(Random.Range(1, 1 << 20), Run.honor, level);
                node = null;
                CampaignStore.Save(Run);
                muster = CampaignRules.DefaultMuster(Run);
                ShowMap();
                return;
            }
            if (d.tag is CampaignRules.Dilemma dl)
            {
                Run.pending = ""; CampaignRules.Accept(Run, dl); CampaignStore.Save(Run);
                Debug.Log($"[Campaign] 遗迹 {dl.kind} {dl.troop} {dl.relic} 付 {dl.cost} 得 {dl.gain}");
                muster = CampaignRules.DefaultMuster(Run); ShowMap();
                return;
            }
            if (d.tag is Reward r)
            {
                Run.pending = ""; Run.choices.Clear(); CampaignRules.Apply(Run, r); CampaignStore.Save(Run);
                Debug.Log($"[Campaign] 奖励 {r.kind} {r.troop}{r.relic} {r.n}");
                muster = CampaignRules.DefaultMuster(Run);
                ShowMap();
                return;
            }
            if (d.tag is System.ValueTuple<string, int, int> choice)
            {
                var (id, target, cost) = choice;
                if (Run.crystals >= cost && Run.Get(Run.tiers, id) == (target == 1 ? 0 : 1))
                {
                    Run.crystals -= cost;
                    Run.tiers.RemoveAll(t => t.id == id);
                    Run.tiers.Add(new TroopCount(id, target));
                }
            }
            customPage = -1;
            if (d.tag is string st)
            {
                if (st == "shop" || st == "shopback") { ShopPage(); return; }
                if (st.StartsWith("skins")) { SkinsPage(int.Parse(st.Substring(5))); return; }
                if (st.StartsWith("skin:")) { PickSkin(st); return; }
                if (st.StartsWith("custom:")) { customPage = int.Parse(st.Split(':')[2]); PickCustom(st); return; }
                if (st.StartsWith("custom")) { customPage = int.Parse(st.Substring(6)); CustomPage(customPage); return; }
                if (st == "replenish")
                {
                    if (Wallet.Pay("replenish", "campaign", Wallet.ReplenishPrice)) Replenish.Apply(Run);
                    CampaignStore.Save(Run); muster = CampaignRules.DefaultMuster(Run); Map.muster = muster; Map.Refresh();
                    ShopPage(); return;
                }
                if (st == "revive")
                {
                    if (Wallet.Pay("revive", "campaign", Wallet.ReplenishPrice)) { Replenish.Apply(Run); Run.over = false; }
                    Run.pending = ""; CampaignStore.Save(Run); muster = CampaignRules.DefaultMuster(Run); ShowMap(); return;
                }
            }
            switch (d.tag as string)
            {
                case "back": ShowSupply(); return;
                case "roster": RosterPage(false, 0); return;
                case "roster1": RosterPage(false, 1); return;
                case "roster2": RosterPage(false, 2); return;
                case "train": RosterPage(true, 0); return;
                case "train1": RosterPage(true, 1); return;
                case "heal": while (Run.wounded.Count > 0 && CampaignRules.Heal(Run, Run.wounded[0].id)) { } break;
                case "cap": CampaignRules.RaiseCap(Run); break;
                case "depart":
                    Run.pending = ""; CampaignStore.Save(Run); muster = CampaignRules.DefaultMuster(Run); ShowMap(); return;
                case "academy": ShowAcademy(); return;
                case "bonuses": ShowBonuses(0); return;
                case "levels": ShowLevels(); return;
                case "summary": ShowEnd(); return;
                case "map": Now = State.Map; Map.Live = true; return;
                case "end": game.ShowCover(); return;
                default:
                    if (d.tag is string path && path.StartsWith("path:")) { Training(path.Substring(5)); return; }
                    if (d.tag is System.ValueTuple<string, int> buy)
                    {
                        var (troop, _) = buy;
                        if (Run.unlocked.Contains(troop)) CampaignRules.Recruit(Run, troop);
                        else if (Run.crystals >= 20)
                        {
                            Run.crystals -= 20; Run.unlocked.Add(troop); Run.Add(Run.roster, troop, 4);
                            Run.tiers.Add(new TroopCount(troop, 1));
                        }
                    }
                    break;
            }
            // 补给站：花完钱刷新卡面和地图上的数字，留在这一页
            CampaignStore.Save(Run);
            muster = CampaignRules.DefaultMuster(Run); Map.muster = muster; Map.Refresh();
            if (d.tag is System.ValueTuple<string, int> purchase) RosterPage(false, purchase.Item2, true);
            else ShowSupply();
        }
    }
}
