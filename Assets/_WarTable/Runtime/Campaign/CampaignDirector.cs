using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using WarTable.Game;
using WarTable.Sim;

namespace WarTable.Campaign
{
    /// <summary>
    /// 玩法版（肉鸽战役）的总控：主菜单“出征” → 作战地图（CampaignMap）→ 选下一站 →
    ///   战斗 / 精英 / Boss：用编成表里的人数开打（WarGame.Begin 向这里要两军和种子），打完结算板“再战”= 重打这一仗（兵力原样）、“回营”= 认下结果；
    ///   赢了：伤亡落进存档 → 三选一奖励卡 → 回地图；输了“回营”：什么都不扣，回地图（可以换条路，也可以再打）；
    ///   补给站：一排可以反复点的卡（治疗伤员 / 招募 / 扩编），点“出发”离开；军械库：直接三选一（保底一面纹章）。
    /// 战役固定中古风格（Settings.EraOverride，不改演示里选的风格）。每次落定都存档（CampaignStore），下次从当前节点继续。
    /// </summary>
    public class CampaignDirector : MonoBehaviour
    {
        public enum State { Off, Map, Battle, Reward, Supply, End }
        public State Now { get; private set; } = State.Off;
        public RunState Run { get; private set; }
        public CampaignMap Map { get; private set; }
        public CampaignCards Cards { get; private set; }

        WarGame game;
        Transform mapRoot, cardsRoot;
        MapNode node;
        List<TroopCount> muster = new(), fought = new();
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
            muster = CampaignRules.DefaultMuster(Run);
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
                muster = Run.lastMuster.Select(t => new TroopCount(t.id, t.n)).ToList();
                Arrive(Run.Node(Run.battleNode)); return;
            }
            if (Run.pending == "supply") { Map.Live = false; Now = State.Supply; ShowSupply(); }
            if (Run.pending == "ruins" && node != null) { Map.Live = false; Now = State.Reward; ShowDilemma(CampaignRules.DilemmaOf(Run, node)); }
            if (Run.pending == "reward" && Run.choices.Count > 0) { Map.Live = false; Now = State.Reward; ShowRewards(Run.choices); }
        }

        public void Exit()
        {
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

        void ShowMap()
        {
            LayOutMap(!Run.over);
            Now = Run.over ? State.End : State.Map;
            if (Run.over) ShowEnd();
        }

        void HideMap()
        {
            foreach (var (g, was) in hidden) if (g) g.SetActive(was);
            hidden.Clear();
            if (mapRoot) mapRoot.gameObject.SetActive(false);
        }

        // ───────────────────────────────────────────── 到了某个节点
        void Arrive(MapNode n)
        {
            node = n;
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
                    fought = muster.Where(t => t.n > 0).Select(t => new TroopCount(t.id, t.n)).ToList();
                    attempt = Run.failed.Contains(n.id) ? 1 : 0; hasOutcome = false;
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
        public void AfterSetup(Battle b)
        {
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
        public void Retry() { attempt++; Run.retries++; Run.pending = "battle"; hasOutcome = false; CampaignStore.Save(Run); }

        /// <summary>结算板“回营”：赢了把结果落进存档并发奖励；输了什么都不扣、回地图。</summary>
        public void Continue()
        {
            if (hasOutcome && outcome.won)
            {
                muster = CampaignRules.DefaultMuster(Run);
                ShowMap(); Map.Live = false;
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
            var defs = new List<CampaignCards.Def>();
            foreach (var r in rw)
            {
                var d = new CampaignCards.Def { tag = r };
                switch (r.kind)
                {
                    case RewardKind.Reinforce: d.header = "reinforce"; d.icon = "troop_" + r.troop; d.name = CampaignArt.L("troop_" + r.troop); d.number = Sgn(r.n); break;
                    case RewardKind.Recruit: d.header = "recruit_new"; d.icon = "troop_" + r.troop; d.name = CampaignArt.L("troop_" + r.troop); d.number = Sgn(r.n); break;
                    case RewardKind.Promote: d.header = "promote"; d.icon = "badge_promote"; d.name = CampaignArt.L("troop_" + r.troop); d.desc = CampaignArt.D("promote"); break;
                    case RewardKind.Relic: d.header = "relic"; d.icon = "badge_" + r.relic; d.name = CampaignArt.L("relic_" + r.relic); d.desc = CampaignArt.D("relic_" + r.relic); break;
                    case RewardKind.Skill:
                        bool rally = r.relic == "rally";
                        d.title = Zh ? "指挥技" : "SKILL"; d.icon = "badge_resolve";
                        d.caption = rally ? (Zh ? "重整" : "Rally") : (Zh ? "强攻" : "Assault");
                        d.detail = Settings.ManualCombat
                            ? (rally ? (Zh ? "首次坚守恢复士气" : "First hold restores morale") : (Zh ? "首次冲锋增伤 8 秒" : "First charge +30% for 8s"))
                            : (rally ? (Zh ? "首次士气低于 30 时全军恢复士气" : "Restore morale when an ally drops below 30") : (Zh ? "首次命中后增伤 30%，持续 8 秒" : "First hit grants +30% damage for 8s"));
                        break;
                    case RewardKind.Captain:
                        var captain = Run.captains.Find(c => c.group == r.troop);
                        d.title = Zh ? "队长晋升" : "CAPTAIN"; d.icon = "badge_veterans";
                        string trait = string.IsNullOrEmpty(r.relic) ? "steadfast" : r.relic;
                        d.caption = captain.name + " · " + CaptainRecord.TraitName(trait, Zh);
                        d.detail = CaptainRecord.TraitDesc(trait, Zh);
                        break;
                    case RewardKind.Crystals: d.header = "crystals"; d.icon = "badge_crystals"; d.number = Sgn(r.n); break;
                }
                defs.Add(d);
            }
            Cards.Show(defs);
        }

        /// <summary>遗迹：两张卡——左边“交换”（付出什么 → 得到什么），右边“原样离开”。付不起的那张压暗。</summary>
        void ShowDilemma(CampaignRules.Dilemma d)
        {
            var take = new CampaignCards.Def { header = "dilemma_" + d.kind, desc = CampaignArt.D("dilemma_" + d.kind), enabled = d.ok, tag = d };
            switch (d.kind)
            {
                // 卡中间 = 得到什么，卡底红字 = 付出什么
                case "shrine": take.header = "shrine"; take.icon = "badge_" + d.relic; take.name = CampaignArt.L("relic_" + d.relic); take.desc = CampaignArt.D("relic_" + d.relic); take.cost = d.cost.ToString(); take.costIcon = "troop_" + d.troop; break;
                case "ore": take.header = "ore"; take.icon = "badge_crystals"; take.name = CampaignArt.L("crystals"); take.number = "+" + d.gain; take.cost = d.cost.ToString(); take.costIcon = "badge_heal"; take.desc = null; break;   // 卡上放不下三行：说明省掉（抬头 + 卡底的绷带已经说清了）
                default: take.header = "stragglers"; take.icon = "troop_" + d.troop; take.name = CampaignArt.L("troop_" + d.troop); take.number = "+" + d.gain; take.cost = d.cost.ToString(); take.desc = null; break;
            }
            Cards.Show(new List<CampaignCards.Def> { take, new() { header = "pass_by", icon = "badge_depart", tag = "depart" } });
        }

        void ShowSupply() => Cards.Show(SupplyDefs());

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
                ShopBack(),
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

        void RosterPage(bool train, int page)
        {
            var options = (train ? Run.unlocked.Where(Expedition.CanTrain) :
                Run.unlocked.Concat(new[] { "kd_knight", "kd_hammer" }).Distinct()).ToList();
            var defs = new List<CampaignCards.Def>();
            foreach (var id in options.Skip(page * 4).Take(4))
            {
                bool locked = !Run.unlocked.Contains(id);
                int tier = Run.Get(Run.tiers, id);
                int cost = locked ? 20 : CampaignRules.RecruitCost + (id == "kd_knight" ? 2 : 0);
                var d = new CampaignCards.Def { icon = "troop_" + id, name = CampaignArt.L("troop_" + id),
                    header = train ? "promote" : locked ? "recruit_new" : "recruit" };
                if (train)
                {
                    d.tag = "path:" + id; d.enabled = Mathf.Abs(tier) < 2;
                    d.detail = tier == 0 ? (Zh ? "初阶" : "Tier 1") : Expedition.Title(id, tier, Zh);
                    d.caption = WeaponsData.Troops[id].Name;
                    if (!Zh) d.caption = id.Substring(3);
                }
                else
                {
                    d.tag = "buy:" + id; d.cost = cost.ToString(); d.enabled = Run.crystals >= cost;
                    d.number = locked ? "+4" : Run.Get(Run.roster, id).ToString();
                }
                defs.Add(d);
            }
            if (options.Count > 4) defs.Add(new() { title = Zh ? "翻页" : "NEXT", icon = "badge_depart",
                tag = (train ? "train" : "roster") + ((page + 1) * 4 < options.Count ? (page + 1).ToString() : "") });
            defs.Add(Back());
            Cards.Show(defs);
        }

        void Training(string id)
        {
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
            var defs = new List<CampaignCards.Def>
            {
                new() { header = Run.won ? "victory" : "defeat", icon = "badge_veterans", caption = Zh ? "战争学院" : "Academy", detail = (Zh ? "累计荣誉 " : "Honor ") + Run.honor, tag = "end" },
                new() { header = "newrun", icon = "badge_depart", tag = "new" },
            };
            if (!Run.won) defs.Insert(1, new() { header = "replenish", icon = "badge_replenish", caption = Zh ? "重整旗鼓" : "Rally the army", detail = Zh ? "补满兵力，继续这一轮" : "Refill and carry on",
                cost = Price(Wallet.ReplenishPrice), costIcon = null, tag = "revive" });
            if (Run.honor >= 30) defs.Add(new() { title = Zh ? "挑战" : "HARD", icon = "badge_bulwark", caption = (Zh ? "难度 " : "Tier ") + Mathf.Min(3, Run.honor / 30), tag = "hard" });
            Cards.Show(defs);
        }

        void OnCard(CampaignCards.Def d)
        {
            StopAllCoroutines();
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
                case "hard":
                case "new":
                    Run = CampaignRules.NewRun(Random.Range(1, 1 << 20), Run.honor, (string)d.tag == "hard" ? Mathf.Min(3, Run.honor / 30) : 0); CampaignStore.Save(Run); muster = CampaignRules.DefaultMuster(Run); ShowMap(); return;
                case "end": game.ShowCover(); return;
                default:
                    if (d.tag is string path && path.StartsWith("path:")) { Training(path.Substring(5)); return; }
                    if (d.tag is string buy && buy.StartsWith("buy:"))
                    {
                        string troop = buy.Substring(4);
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
            if (d.repeat) StartCoroutine(RedrawSupply());
            else ShowSupply();
        }

        System.Collections.IEnumerator RedrawSupply()
        {
            yield return new WaitForSeconds(1.35f);   // 等章盖完、淡掉再改数字
            if (Now == State.Supply && Cards.Count == SupplyDefs().Count) ShowSupplyInPlace();
        }

        /// <summary>补给站花了钱：卡还是那几张，只把数字 / 能不能点重画（不整排重新入场）。</summary>
        void ShowSupplyInPlace()
        {
            var defs = SupplyDefs();
            if (Cards.Count != defs.Count) { Cards.Show(defs); return; }
            for (int i = 0; i < defs.Count; i++) Cards.Redraw(i, defs[i]);
        }
    }
}
