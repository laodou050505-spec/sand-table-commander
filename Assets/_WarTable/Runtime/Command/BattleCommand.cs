using System;
using System.Collections.Generic;
using System.Linq;
using WarTable.Sim;

namespace WarTable.Command
{
    /// <summary>沙盘拖拽/点指命中的 MOBA 战略点详情。</summary>
    public struct MobaPickTarget
    {
        public MobaOrderKind kind;
        public string id;
        public string label;
        public double x, z, radius;
    }

    /// <summary>
    /// MR 版的指挥（照原型 src/mr/battleCommand.ts 移植，去掉画面部分）：玩家执掌王国军（team 0），敌军交给模拟层的 AI 指挥官。
    /// 选部队、划线 / 点地移动、完整军令都在这里；触发方式（手势 / 菜单 / 键鼠）只调 <see cref="Exec"/> 和 <see cref="Update"/>。
    /// 战旗、光环、划线预览由界面层按 <see cref="Flags"/> 等状态去画（头显界面之后单独设计）。坐标：模拟层的码（原型坐标）。
    /// </summary>
    public class BattleCommand
    {
        /// <summary>本机玩家指挥哪一队：单机恒为 0（蓝）；局域网对战里客户端是 1（红），见 Net.LanSession。</summary>
        public static int Me => LocalTeam;
        public static int Foe => 1 - LocalTeam;
        public static int LocalTeam = 0;
        public static readonly string[] AllGroups = { Groups.Inf, Groups.Arch, Groups.Cav, Groups.Ha };

        readonly Battle battle;
        readonly CommandAI ai;
        readonly List<BlockPlan> plan;
        readonly Action startFight;

        public readonly PinchCommand Pinch = new();
        /// <summary>选中的部队（按选中顺序，和原型 Set 的插入顺序一致）。</summary>
        public readonly List<string> Selected = new();
        readonly List<string> following = new();
        double followClock;
        /// <summary>正在开向某支敌军的己方部队 → 目标敌军部队。</summary>
        readonly Dictionary<string, string> attacking = new();
        /// <summary>11-08 用户：布阵时把弓兵拖到某支敌军身上，开战后应该直接去打它，不要站着（不然来不及反应）。
        /// 布阵时拖到敌军上 = 预定目标（部队留在原地），开战那一刻自动下“进攻”。我军 → 敌军。</summary>
        readonly Dictionary<string, string> queued = new();
        /// <summary>这支敌军是否已被我军预定为开战后的进攻目标（布阵时旗牌一直显示“被瞄准”）。</summary>
        public bool QueuedTarget(string foeGroup) => Deploying && queued.ContainsValue(foeGroup);
        /// <summary>布阵时预定的 MOBA 战略点目标（箭楼/战旗/补给/草丛）。</summary>
        readonly Dictionary<string, MobaPickTarget> queuedMoba = new();
        double lastAmbushSayT = -10.0;
        public MobaState? Moba => battle.Moba;
        public double BattleTime => battle.Time;
        double attackClock;
        /// <summary>离目标敌军多近（码）开始冲锋。</summary>
        const double AttackRange = 12, RangedAttackRange = 40;
        double engageClock;
        /// <summary>玩家用手势下令坚守的部队（自动接敌距离收紧到 6 码）。</summary>
        readonly HashSet<string> holdGround = new();
        /// <summary>正在战术后撤的队（什么时候下的令）：状态牌显示“撤退”直到站定。</summary>
        readonly Dictionary<string, double> falling = new();
        public const double FallBack = 30;
        readonly Dictionary<string, List<Agent>>[] groupsNow = { NewGroups(), NewGroups() };

        public string Hover { get; private set; }
        /// <summary>最近的提示（军令回执、主将阵亡等），给状态牌和空间战术条看。</summary>
        public string Message { get; private set; } = "";
        /// <summary>提示消息版本号与是否为重要警报（主将阵亡/拒绝等）。</summary>
        public int MessageSeq { get; private set; }
        public bool MessageAlert { get; private set; }
        /// <summary>开局时每支编队的初始人数（键 = team + group），供旗牌兵力条使用。</summary>
        readonly Dictionary<string, int> startCounts = new();
        /// <summary>本局布阵期或交战期玩家是否已经下过至少一次指令。</summary>
        public bool AnyPlayerCommand { get; private set; }
        /// <summary>桌面键鼠预览允许左键直接单击蓝旗选中/取消，头显端开启配合 SingleClickSelect。</summary>
        public bool AllowClickSelect;
        /// <summary>头显单选清爽切换模式：点击未选中我军时清旧选新，点击唯一已选我军时取消选中。</summary>
        public bool SingleClickSelect;
        /// <summary>布阵期预定了进攻目标或战略点目标的部队数。</summary>
        public int QueuedCount => queued.Count + queuedMoba.Count;
        /// <summary>交战中是否全部我军都还处于原地待命（玩家未下令）。</summary>
        public bool AllOwnIdle
        {
            get
            {
                if (Deploying) return false;
                bool any = false;
                foreach (var g in AllGroups)
                {
                    if (groupsNow[Me][g].Count == 0) continue;
                    any = true;
                    if (StateOf(g) != "idle") return false;
                }
                return any;
            }
        }
        /// <summary>查询某支编队开局时的初始人数。</summary>
        public int StartCountOf(int team, string g) => startCounts.TryGetValue(team + g, out var n) ? n : 1;
        /// <summary>下了一道军令（命令名、哪些部队）：战场上那几支部队的光环弹一下（FieldUI），代替文字回报。</summary>
        public event Action<string, IReadOnlyList<string>> Ordered;
        /// <summary>交互反馈（不写字，界面层出声 / 闪光环）：select 选中、deselect 取消、deny 这一下不行（没选部队就点敌军、布阵时冲敌）、fight 开战。</summary>
        public event Action<string> Feedback;
        double messageT;

        public bool Deploying => battle.Deploying;
        /// <summary>12-15：自动作战 / 亲自指挥可在暂停菜单里随时切换（布阵、交战都行），见 <see cref="SetAutomatic"/>。</summary>
        public bool Automatic { get; private set; }
        public bool Observing => Automatic && !Deploying;
        public int? Winner => battle.Winner;

        public BattleCommand(Battle battle, AI ai, List<BlockPlan> plan, Action startFight, bool automatic = false)
        {
            Automatic = automatic;
            this.battle = battle; this.ai = new CommandAI(ai); this.plan = plan; this.startFight = startFight;
            RefreshGroups();
            foreach (var team in new[] { Me, Foe })
                foreach (var g in AllGroups)
                    startCounts[team + g] = Math.Max(1, groupsNow[team][g].Count);
        }

        static Dictionary<string, List<Agent>> NewGroups() => AllGroups.ToDictionary(g => g, _ => new List<Agent>());

        // ------------------------------------------------------------ 状态（给界面层画）

        public struct Flag { public int team; public string group; public int count; public double x, z; public string order; public bool selected, hover; }

        /// <summary>视线悬停的目标（己方部队、敌方部队或我方帅旗）。</summary>
        public PinchTarget? HoverTarget { get; private set; }

        /// <summary>每支部队一面战旗：重心位置、人数、当前军令（己方）、选中 / 悬停。</summary>
        public IEnumerable<Flag> Flags()
        {
            foreach (var team in new[] { Me, Foe })
                foreach (var g in AllGroups)
                {
                    var list = groupsNow[team][g];
                    if (list.Count == 0) continue;
                    var c = Centroid(team, g);
                    yield return new Flag { team = team, group = g, count = list.Count, x = c.x, z = c.z, order = OrderLabel(team, g), selected = team == Me && Selected.Contains(g), hover = IsHover(team, g) };
                }
        }

        bool IsHover(int team, string g) => HoverTarget is { } h && h.kind == (team == Me ? TargetKind.Own : TargetKind.Foe) && FromGrp(h.group) == g;

        /// <summary>部队脚下光环：中心和半径（75% 的人所在范围，掉队的一两个不撑大光环）。也用来判断视线是否落在这支部队上。</summary>
        public (double x, double z, double r) Ring(string g, int team = -1)
        {
            if (team < 0) team = Me;
            var list = groupsNow[team][g];
            var c = Centroid(team, g);
            var ds = list.Select(a => Math.Sqrt((a.X - c.x) * (a.X - c.x) + (a.Z - c.z) * (a.Z - c.z))).OrderBy(d => d).ToList();
            double r = ds.Count == 0 ? 3 : Math.Min(14, Math.Max(3, ds[(int)Math.Floor((ds.Count - 1) * 0.75)]));
            return (c.x, c.z, r + 1.5);
        }

        /// <summary>划线预览：线 + 朝向（够长才有）。</summary>
        public LineOrder? PreviewLine
        {
            get
            {
                var p = Pinch.Preview;
                if (p == null) return null;
                return CommandLogic.Line(p.Value.start.x, p.Value.start.z, p.Value.end.x, p.Value.end.z, Centroid(Foe, null));
            }
        }

        /// <summary>我方主将（头顶一颗星；他阵亡全军士气大跌）。</summary>
        public Agent Commander()
        {
            var id = battle.Commander[Me];
            var a = id.HasValue ? battle.Get(id.Value) : null;
            return a != null && a.Alive && !a.Gone ? a : null;
        }

        // ------------------------------------------------------------ 每帧

        P2 Centroid(int team, string g)
        {
            IEnumerable<Agent> list = g != null ? groupsNow[team][g] : AllGroups.SelectMany(k => groupsNow[team][k]);
            double x = 0, z = 0; int n = 0;
            foreach (var a in list) { x += a.X; z += a.Z; n++; }
            if (n == 0)
            {
                if (battle.Moba != null)
                {
                    var kp = battle.Moba.KeepOf(team);
                    if (kp != null) return new P2(kp.Cx, kp.Cz);
                    return new P2(0.0, team == Foe ? -49.0 : 49.0);
                }
                return new P2(0.0, 0.0);
            }
            return new P2(x / n, z / n);
        }

        void RefreshGroups()
        {
            bool isMoba = battle.Moba != null;
            foreach (var team in new[] { Me, Foe }) foreach (var g in AllGroups) groupsNow[team][g].Clear();
            foreach (var a in battle.Agents)
            {
                if (!a.Alive || a.Gone || a.Routed) continue;
                if (isMoba && a.IsLaneMinion) continue;
                // 真战争迷雾过滤：仅当场终局揭示、或处于己方实时视野且非草丛隐身时，敌军才进入可见旗牌/索敌分组
                if (isMoba && a.Team == Foe && !battle.Winner.HasValue && !battle.Moba!.Fog.IsAgentVisibleTo(Me, a, battle))
                    continue;
                groupsNow[a.Team][Groups.GroupOf(a, isMoba)].Add(a);
            }
            foreach (var g in AllGroups) if (groupsNow[Me][g].Count == 0) { Selected.Remove(g); following.Remove(g); attacking.Remove(g); }
        }

        /// <summary>
        /// 每帧调。hover：视线落在哪个目标上（界面层算：战旗或部队脚下的光环范围、我方帅旗）；
        /// pinching / point：捏合与它在沙盘上的落点（模拟层坐标）。
        /// 捏己方部队 = 只选这一支（再捏它 = 取消）；选中后捏敌军 = 冲锋；捏我方帅旗 = 布阵时开战、交战时全选；
        /// 在沙盘上点一下 = 移过去，拖一条线 = 沿线列阵（阵型、朝向、间距都自动）。
        /// </summary>
        public void Update(double dt, PinchTarget? hover, bool pinching, P2? point)
        {
            RefreshGroups();
            if (Observing)
            {
                // Retain live counts and event messages without running the order interpreter.
                if ((messageT -= dt) <= 0) Message = "";
                return;
            }
            if (Winner != null && Pinch.Start != null) Pinch.Cancel();
            HoverTarget = Winner == null && hover is { } h && (h.kind == TargetKind.Standard || groupsNow[h.kind == TargetKind.Own ? Me : Foe][FromGrp(h.group)].Count > 0) ? hover : null;
            Hover = HoverTarget is { kind: TargetKind.Own } ho ? FromGrp(ho.group) : null;
            Pinch.AllowRadial = !Deploying;
            var e = Winner == null ? Pinch.Update(pinching, HoverTarget, point, Selected.Count > 0, dt) : null;
            if (e != null)
            {
                var ev = e.Value;
                if (ev.type == PinchKind.Target) PickTarget(ev.target);
                else if (ev.type == PinchKind.Clear) Selected.Clear();
                else if (ev.type == PinchKind.Move) MoveSelected(new P2(ev.x, ev.z));
                else if (ev.type == PinchKind.DragTo) DragUnit(ev.target, new P2(ev.x, ev.z));
                else if (ev.type == PinchKind.Order) SquadOrder(ev.target, (int)ev.x);
                else LineSelected(ev.x0, ev.z0, ev.x1, ev.z1);
            }
            clock += dt;
            UpdateFollow(dt);
            UpdateAttacks(dt);
            UpdateEngage(dt);
            if ((messageT -= dt) <= 0) Message = "";
        }

        /// <summary>战斗事件：主将阵亡、破塔、主堡解盾、夺旗、天剑爆发等实时高光战报。</summary>
        public void Events(List<BattleEvent> events)
        {
            foreach (var e in events)
            {
                // During auto-play keep objective updates, omit prompts for manual actions.
                if (Observing && battle.Moba != null && e is not (StructureHitEvent or KeepUnshieldedEvent or CommanderEvent))
                    continue;
                switch (e)
                {
                    case AutoRallyEvent:
                        Say(Loc.Current == Loc.Lang.Zh ? "重整 · 全军士气恢复" : "Rally · Morale restored");
                        break;
                    case AutoRushEvent:
                        Say(Loc.Current == Loc.Lang.Zh ? "强攻 · 8 秒内伤害提高 30%" : "Assault · +30% damage for 8s");
                        break;
                    case CommanderEvent c:
                        Say(Loc.T(c.Team == Me ? "say.ourGeneralDown" : "say.theirGeneralDown"), true);
                        break;
                    case KeepUnshieldedEvent ku:
                    {
                        var kp = battle.Moba?.KeepOf(ku.Team);
                        string kn = kp != null ? kp.Name : Loc.T(ku.Team == Me ? "team.0" : "team.1");
                        Say(Loc.F("say.keepExposed", kn), true);
                        break;
                    }
                    case StructureHitEvent sh when sh.Destroyed:
                    {
                        var st = battle.Moba?.Structures.Find(s => s.Id == sh.StructureId);
                        string sn = st != null ? st.Name : sh.StructureId;
                        Say(Loc.F("say.towerDown", sn), sh.Team == Me || sh.IsCrystal);
                        break;
                    }
                    case AltarCaptureEvent ac:
                        Say(Loc.F("say.altarTaken", Loc.T(ac.Team == Me ? "team.0" : "team.1")), ac.Team == Me);
                        break;
                    case RunePickupEvent rp:
                        Say(Loc.F("say.runeTaken", Loc.T(rp.Team == Me ? "team.0" : "team.1"), Loc.T("moba.rune." + rp.RuneId)));
                        break;
                    case AmbushEvent when clock - lastAmbushSayT > 5.0:
                        lastAmbushSayT = clock;
                        Say(Loc.T("say.ambush"));
                        break;
                    case WaveSpawnEvent ws when ws.HasSiege:
                        Say(Loc.F("say.waveSiege", ws.WaveNumber));
                        break;
                    case CommanderUltimateEvent cu when cu.Team == Me:
                        Say(Loc.T("say.ultCast"), true);
                        break;
                    case EnemyIntentEvent ei:
                        Say(ei.Label, true);
                        break;
                    case ReinforceSummonEvent rs:
                    {
                        bool zh = Loc.Current == Loc.Lang.Zh;
                        string laneZh = rs.Lane < 0 ? "西路" : "东路";
                        string kindZh = rs.Kind == "siege" ? "攻城重装" : rs.Kind == "spear" ? "反骑枪阵" : "奇兵突袭";
                        if (rs.Team == Me)
                            Say(zh ? $"空降精锐至{laneZh}：【{kindZh}】×{rs.Count} 已投入战斗！" : $"Reinforcements dropped {(rs.Lane < 0 ? "West" : "East")}: {rs.Kind} x{rs.Count}");
                        else
                            Say(zh ? $"敌军在{laneZh}召出【{kindZh}】援军！" : $"Enemy summoned {rs.Kind} in {(rs.Lane < 0 ? "West" : "East")}!", true);
                        break;
                    }
                    case ColossusAwakenEvent:
                    {
                        bool zh = Loc.Current == Loc.Lang.Zh;
                        Say(zh ? "⚠ 灭世警报：红方远古【黑曜熔岩巨神】破地参战！" : "⚠ TITAN AWAKENS: Obsidian Colossus rises on enemy front!", true);
                        break;
                    }
                    case ColossusTelegraphEvent:
                    {
                        bool zh = Loc.Current == Loc.Lang.Zh;
                        Say(zh ? "⚠ 【黑曜巨神】抬锤蓄力重砸！用【天剑】劈向红圈或巨神可打断并奖+20功！" : "⚠ COLOSSUS SMASH incoming! Strike red zone with [Skyblade] to interrupt (+20 Merit)!", true);
                        break;
                    }
                    case ColossusInterruptEvent ci:
                    {
                        bool zh = Loc.Current == Loc.Lang.Zh;
                        Say(zh ? $"★ 天剑显威！成功打断巨神重砸并返奖 +{ci.BonusMerit} 功与 +80 金！" : $"★ TITAN INTERRUPTED by Skyblade! +{ci.BonusMerit} Merit & +80g!", true);
                        break;
                    }
                    case TechUpgradeEvent tu when tu.Team == Me:
                    {
                        bool zh = Loc.Current == Loc.Lang.Zh;
                        if (tu.Started)
                            Say(zh ? $"★ 正在研发【T{tu.NewTier} 科技】！解锁更强兵种" : $"★ Researching [Tech T{tu.NewTier}]!", true);
                        else
                            Say(zh ? $"★ 【T{tu.NewTier} 科技】研发完成！高阶兵种已全面解锁" : $"★ [Tech T{tu.NewTier}] Complete! Elite units unlocked!", true);
                        break;
                    }
                    case CapturePointEvent cp:
                    {
                        bool zh = Loc.Current == Loc.Lang.Zh;
                        if (cp.Team == Me)
                            Say(zh ? $"★ 占领【{cp.PointName}】！军费收入显著提升" : $"★ Captured [{cp.PointName}]! +Income Boost", true);
                        else
                            Say(zh ? $"⚠ 敌军夺占【{cp.PointName}】！我方失去该处视野与矿税" : $"⚠ Enemy captured [{cp.PointName}]!", true);
                        break;
                    }
                    case UnitTrainedEvent ut when ut.Team == Me:
                    {
                        bool zh = Loc.Current == Loc.Lang.Zh;
                        var ld = battle.Moba?.Loadouts != null && Me < battle.Moba.Loadouts.Length ? battle.Moba.Loadouts[Me] : null;
                        var rec = TeamEconomy.GetTrainRecipe(Me, ut.Kind, ut.TechTier, ld);
                        string laneZh = ut.Lane < 0 ? "西路" : "东路";
                        Say(zh ? $"出兵【{rec.NameZh}】×{ut.Count} 至{laneZh}防线（消耗 {ut.Cost:0} 金）" : $"Trained [{rec.NameEn}] x{ut.Count} ({ut.Cost:0}g)");
                        break;
                    }
                    case DragonStrikeEvent ds:
                    {
                        bool zh = Loc.Current == Loc.Lang.Zh;
                        if (ds.Team == Me)
                            Say(zh ? $"★ 我方夺取战旗！" : "★ War Banner Captured!", true);
                        else
                            Say(zh ? $"⚠ 敌军夺占战旗！" : "⚠ Enemy seized War Banner!", true);
                        break;
                    }
                }
            }
        }

        public void Say(string s, bool alert = false) { Message = s; MessageAlert = alert; MessageSeq++; messageT = alert ? 4.5 : 3; }

        static Grp ToGrp(string g) => g == Groups.Arch ? Grp.Arch : g == Groups.Cav ? Grp.Cav : g == Groups.Ha ? Grp.Ha : Grp.Inf;
        static string FromGrp(Grp g) => g == Grp.Arch ? Groups.Arch : g == Grp.Cav ? Groups.Cav : g == Grp.Ha ? Groups.Ha : Groups.Inf;

        /// <summary>返回当前模式下的编组显示名称（MOBA 下突出战术职能分工）。</summary>
        public string GroupLabel(string g)
        {
            if (battle.Moba == null) return Loc.T("group." + g);
            bool zh = Loc.Current == Loc.Lang.Zh;
            return g switch
            {
                Groups.Inf  => zh ? "攻城队" : "Siege Squad",
                Groups.Arch => zh ? "远程队" : "Ranged Squad",
                Groups.Cav  => zh ? "奇兵队" : "Raider Squad",
                Groups.Ha   => zh ? "枪阵队" : "Spear Line",
                _           => Loc.T("group." + g),
            };
        }

        string SelectedLabel() => string.Join(Loc.T("group.join"), Selected.Select(GroupLabel));

        // ------------------------------------------------------------ 军令

        List<BlockPlan> BlocksOf(string g) => plan.Where(b => b.Team == Me && Deploy.BlockGroup(b, battle.Moba != null) == g).ToList();

        /// <summary>12-17 网格布阵：我方的布阵块（备战区一枚棋子 = 一块）。</summary>
        public IEnumerable<BlockPlan> MyBlocks => plan.Where(b => b.Team == Me);
        /// <summary>双方全部已布阵块（供自由沙盘网格占用检测使用）。</summary>
        public IReadOnlyList<BlockPlan> AllBlocks => plan;
        /// <summary>我方布阵区（码）。</summary>
        public (double X0, double X1, double Z0, double Z1) MyZone => Deploy.DeployZone(battle.Terrain!, Me);
        /// <summary>指定阵营（0=我军 / 1=敌军）的布阵区（码）。</summary>
        public (double X0, double X1, double Z0, double Z1) ZoneOf(int team) => Deploy.DeployZone(battle.Terrain!, team);

        /// <summary>布阵期把我方某一块挪到 (x, z)（码，块中心）；不在布阵期、找不到块或越出布阵区返回 false。</summary>
        public bool PlaceBlock(int id, double x, double z)
        {
            if (!Deploying) return false;
            var b = plan.FirstOrDefault(p => p.Id == id && p.Team == Me);
            if (b == null) return false;
            var (x0, x1, z0, z1) = MyZone;
            if (x < x0 || x > x1 || z < z0 || z > z1) return false;
            b.X = x; b.Z = z;
            SendPlan();
            return true;
        }

        void SendPlan()
        {
            foreach (var b in plan) if (b.Team == Me) Deploy.ClampBlock(battle.Terrain!, b);
            Scenario.Replan(battle, plan, null);
        }

        class BlockAdapter : CommandLogic.IBlock
        {
            readonly BlockPlan b;
            public BlockAdapter(BlockPlan b) { this.b = b; }
            public double X { get => b.X; set => b.X = value; }
            public double Z { get => b.Z; set => b.Z = value; }
            public double Yaw { get => b.Yaw; set => b.Yaw = value; }
            public int Files { get => b.Files; set => b.Files = value; }
        }

        static void MoveBlocks(List<BlockPlan> blocks, P2 to, double yaw, double widthScale)
            => CommandLogic.MoveBlocks(blocks.Select(b => (CommandLogic.IBlock)new BlockAdapter(b)).ToList(), to, yaw, widthScale);

        /// <summary>拖动中落点下面的敌军（若落在 MOBA 战略点正中则让位给战略点）。</summary>
        public string? DragFoe
        {
            get
            {
                var d = Pinch.DragPreview;
                if (!d.HasValue) return null;
                var foe = FoeAt(d.Value.end);
                if (foe == null) return null;
                var mt = MobaTargetAt(d.Value.end);
                if (mt.HasValue && mt.Value.kind == MobaOrderKind.AttackStruct)
                {
                    double ds = Math.Sqrt((d.Value.end.x - mt.Value.x) * (d.Value.end.x - mt.Value.x)
                                        + (d.Value.end.z - mt.Value.z) * (d.Value.end.z - mt.Value.z));
                    if (ds <= mt.Value.radius + 2.2) return null;
                }
                return foe;
            }
        }

        /// <summary>拖动预览中命中的 MOBA 战略目标（箭楼/战旗/补给营/草丛）。</summary>
        public MobaPickTarget? DragMobaTarget
        {
            get
            {
                var d = Pinch.DragPreview;
                if (!d.HasValue || DragFoe != null) return null;
                return MobaTargetAt(d.Value.end);
            }
        }

        /// <summary>检测沙盘落点是否命中 MOBA 战略目标：未毁敌方建筑 > 中央战旗 > 河道补给营 > 草丛。</summary>
        public MobaPickTarget? MobaTargetAt(P2 at)
        {
            var moba = battle.Moba;
            if (moba == null) return null;

            MobaStructure? bestSt = null;
            double bestStDist = double.MaxValue;
            foreach (var st in moba.Structures)
            {
                if (st.Destroyed || st.Team == Me) continue;
                double d = Math.Sqrt((at.x - st.Cx) * (at.x - st.Cx) + (at.z - st.Cz) * (at.z - st.Cz));
                if (d <= st.Radius + 4.8 && d < bestStDist) { bestStDist = d; bestSt = st; }
            }
            if (bestSt != null)
            {
                return new MobaPickTarget
                {
                    kind = MobaOrderKind.AttackStruct,
                    id = bestSt.Id,
                    label = bestSt.Name,
                    x = bestSt.Cx,
                    z = bestSt.Cz,
                    radius = bestSt.Radius + 1.2,
                };
            }

            foreach (var cp in moba.CapturePoints)
            {
                double cpd = Math.Sqrt((at.x - cp.Cx) * (at.x - cp.Cx) + (at.z - cp.Cz) * (at.z - cp.Cz));
                if (cpd <= cp.Radius + 2.5)
                {
                    return new MobaPickTarget
                    {
                        kind = MobaOrderKind.CaptureAltar,
                        id = cp.Id,
                        label = cp.Name,
                        x = cp.Cx,
                        z = cp.Cz,
                        radius = cp.Radius,
                    };
                }
            }

            var altar = moba.Altar;
            double ad = Math.Sqrt((at.x - altar.Cx) * (at.x - altar.Cx) + (at.z - altar.Cz) * (at.z - altar.Cz));
            if (ad <= altar.Radius + 2.5)
            {
                return new MobaPickTarget
                {
                    kind = MobaOrderKind.CaptureAltar,
                    id = "center",
                    label = Loc.T("moba.altar"),
                    x = altar.Cx,
                    z = altar.Cz,
                    radius = altar.Radius,
                };
            }

            foreach (var bz in moba.Bushes)
            {
                double bd = Math.Sqrt((at.x - bz.Cx) * (at.x - bz.Cx) + (at.z - bz.Cz) * (at.z - bz.Cz));
                if (bd <= bz.Radius + 2.0)
                {
                    return new MobaPickTarget
                    {
                        kind = MobaOrderKind.AmbushBush,
                        id = bz.Name,
                        label = Loc.T("moba.bush"),
                        x = bz.Cx,
                        z = bz.Cz,
                        radius = bz.Radius,
                    };
                }
            }
            return null;
        }

        /// <summary>执行或预定单支部队的 MOBA 战略点指指令。</summary>
        public void ExecMobaOrder(string g, MobaPickTarget mt)
        {
            if (Automatic) return;
            if (groupsNow[Me][g].Count == 0) return;
            string label = GroupLabel(g);
            AnyPlayerCommand = true;
            battle.Moba?.CommandLog.Record(Me, battle.Time, MatchCommandKind.MobaOrder, new[] { g }, mt.x, mt.z, stringArg: mt.id, intArg: (int)mt.kind);
            if (Deploying)
            {
                queued.Remove(g);
                queuedMoba[g] = mt;
                string key = mt.kind switch
                {
                    MobaOrderKind.AttackStruct => "say.mobaStructQueued",
                    MobaOrderKind.CaptureAltar => "say.mobaAltarQueued",
                    MobaOrderKind.TakeRune => "say.mobaRuneQueued",
                    _ => "say.mobaBushQueued",
                };
                Say(Loc.F(key, label, mt.label));
                Ordered?.Invoke("aim", new[] { g });
                return;
            }
            following.Remove(g);
            attacking.Remove(g);
            holdGround.Remove(g);
            falling.Remove(g);
            if (mt.kind == MobaOrderKind.AmbushBush)
                ai.SetStance(Me, new List<string> { g }, UnitStance.StealthHold);
            else if (ai.GetStance(Me, g) == UnitStance.StealthHold)
                ai.SetStance(Me, new List<string> { g }, mt.kind == MobaOrderKind.AttackStruct ? UnitStance.Aggressive : UnitStance.Guard);
            ai.SetMobaOrder(Me, new List<string> { g }, mt.kind, mt.id, mt.x, mt.z);
            bool zh = Loc.Current == Loc.Lang.Zh;
            if (mt.kind == MobaOrderKind.CaptureAltar)
                Say(zh ? $"派【{label}】前去占领【{mt.label}】！" : $"Sending [{label}] to capture [{mt.label}]");
            else if (mt.kind == MobaOrderKind.AmbushBush)
                Say(zh ? $"【{label}】已切[静默潜伏]并潜入草丛（未经指令绝不破隐）" : $"[{label}] sneaking into brush [StealthHold]");
            else
            {
                string liveKey = mt.kind == MobaOrderKind.AttackStruct ? "say.mobaStruct" : "say.mobaRune";
                Say(Loc.F(liveKey, label, mt.label));
            }
            Ordered?.Invoke(mt.kind == MobaOrderKind.AttackStruct ? "attack" : "move", new[] { g });
        }

        /// <summary>轻 RTS 核心造兵：花费军费按当前科技阶训练并部署至指定分路（-1=西路, +1=东路）。</summary>
        public bool TrainUnit(string kind, int lane)
        {
            if (Automatic) return false;
            var moba = battle.Moba;
            if (moba == null || Winner != null || Deploying)
            {
                Say(Loc.T("say.notYet"));
                Feedback?.Invoke("deny");
                return false;
            }
            if (kind is not ("siege" or "spear" or "raid" or "archer"))
            {
                Say(Loc.Current == Loc.Lang.Zh ? $"未知兵种指令：{kind}" : $"Unknown unit kind: {kind}");
                Feedback?.Invoke("deny");
                return false;
            }

            var eco = moba.Economy[Me];
            var ld = moba.Loadouts != null && Me < moba.Loadouts.Length ? moba.Loadouts[Me] : null;
            var recipe = TeamEconomy.GetTrainRecipe(Me, kind, eco.TechTier, ld);
            if (eco.Gold < recipe.Cost)
            {
                int cur = (int)Math.Floor(eco.Gold);
                Say(Loc.Current == Loc.Lang.Zh
                    ? $"军费不足（{cur}/{(int)recipe.Cost}金）：占领资源据点或击杀敌军可加速获取"
                    : $"Need {(int)recipe.Cost} Gold ({cur}/{(int)recipe.Cost})");
                Feedback?.Invoke("deny");
                return false;
            }

            int alive = battle.CountAlive(Me, excludeRouted: true);
            if (alive + recipe.TroopIds.Length > TeamEconomy.PopCap)
            {
                Say(Loc.Current == Loc.Lang.Zh
                    ? $"人口已近上限（{alive}/{TeamEconomy.PopCap}），请先调遣现有部队作战！"
                    : $"Population cap ({alive}/{TeamEconomy.PopCap}) reached!");
                Feedback?.Invoke("deny");
                return false;
            }

            string grp = kind == "siege" ? Groups.Inf : kind == "spear" ? Groups.Ha : kind == "archer" ? Groups.Arch : Groups.Cav;
            int prevCount = groupsNow[Me][grp].Count;
            if (!battle.TryTrainUnit(Me, kind, lane))
            {
                Feedback?.Invoke("deny");
                return false;
            }

            AnyPlayerCommand = true;
            RefreshGroups();
            int normLane = lane < 0 ? -1 : 1;

            if (prevCount == 0)
            {
                Selected.Clear();
                Selected.Add(grp);
                var gc = Centroid(Me, grp);
                ai.SetStance(Me, new List<string> { grp }, UnitStance.Guard);
                ai.MoveTo(Me, new List<string> { grp }, gc.x, gc.z, CommandLogic.YawToward(0.0 - gc.x, -49.0 - gc.z));
                Say(Loc.Current == Loc.Lang.Zh
                    ? $"✦ 【{recipe.NameZh}】出营集结！已选中可右键沙盘调遣"
                    : $"✦ [{recipe.NameEn}] Ready! Right-click to deploy", true);
            }

            moba.CommandLog.Record(Me, battle.Time, MatchCommandKind.TrainUnit, new[] { grp }, stringArg: kind, intArg: normLane);
            Feedback?.Invoke("select");
            Ordered?.Invoke("move", new[] { grp });
            return true;
        }

        /// <summary>轻 RTS 科技升本（T1→T2→T3）：消耗军费开启研究并在结束后解锁高阶精锐兵种。</summary>
        public bool UpgradeTech()
        {
            if (Automatic) return false;
            var moba = battle.Moba;
            if (moba == null || Winner != null || Deploying)
            {
                Say(Loc.T("say.notYet"));
                Feedback?.Invoke("deny");
                return false;
            }
            var eco = moba.Economy[Me];
            if (eco.TechTier >= 3)
            {
                Say(Loc.Current == Loc.Lang.Zh ? "科技已达最高阶 T3（重锤/骑士/重弩全解锁）" : "Already at Max Tech T3!");
                Feedback?.Invoke("deny");
                return false;
            }
            if (eco.UpgradingTech)
            {
                Say(Loc.Current == Loc.Lang.Zh
                    ? $"T{eco.TechTier + 1} 科技研发中（剩余 {Math.Ceiling(eco.TechUpgradeRemaining):0}s）"
                    : $"Upgrading to T{eco.TechTier + 1} ({Math.Ceiling(eco.TechUpgradeRemaining):0}s left)");
                Feedback?.Invoke("deny");
                return false;
            }
            double cost = eco.NextTechCost();
            if (eco.Gold < cost)
            {
                Say(Loc.Current == Loc.Lang.Zh
                    ? $"升本 T{eco.TechTier + 1} 需 {cost:0} 金（当前 {(int)Math.Floor(eco.Gold)} 金）"
                    : $"Need {cost:0} Gold for Tech T{eco.TechTier + 1} (have {(int)Math.Floor(eco.Gold)})");
                Feedback?.Invoke("deny");
                return false;
            }
            if (!battle.TryUpgradeTech(Me))
            {
                Feedback?.Invoke("deny");
                return false;
            }
            AnyPlayerCommand = true;
            moba.CommandLog.Record(Me, battle.Time, MatchCommandKind.UpgradeTech, intArg: eco.TechTier + 1);
            Feedback?.Invoke("select");
            Say(Loc.Current == Loc.Lang.Zh
                ? $"★ 开始研发【T{eco.TechTier + 1} 科技】（耗时 {eco.TechUpgradeTotal:0}s）！"
                : $"★ Researching Tech T{eco.TechTier + 1} ({eco.TechUpgradeTotal:0}s)!", true);
            return true;
        }

        /// <summary>查询己方指定编组当前交战姿态。</summary>
        public UnitStance StanceOf(string g) => ai.GetStance(Me, g);

        /// <summary>查询己方指定编组姿态短徽标。</summary>
        public string StanceShortZh(string g) => StanceOf(g) switch
        {
            UnitStance.Aggressive => Loc.Current == Loc.Lang.Zh ? "攻" : "ATK",
            UnitStance.StealthHold => Loc.Current == Loc.Lang.Zh ? "潜" : "STL",
            _ => Loc.Current == Loc.Lang.Zh ? "守" : "GRD",
        };

        /// <summary>循环切换选中编组的三态交战姿态：Guard(守) -> StealthHold(潜) -> Aggressive(攻)。</summary>
        public UnitStance CycleSelectedStance()
        {
            RefreshGroups();
            var targets = Selected.Where(g => groupsNow[Me][g].Count > 0).ToList();
            if (targets.Count == 0)
                targets = AllGroups.Where(g => groupsNow[Me][g].Count > 0).ToList();
            if (targets.Count == 0)
            {
                Feedback?.Invoke("deny");
                return UnitStance.Guard;
            }
            var cur = ai.GetStance(Me, targets[0]);
            var next = cur switch
            {
                UnitStance.Guard => UnitStance.StealthHold,
                UnitStance.StealthHold => UnitStance.Aggressive,
                _ => UnitStance.Guard,
            };
            SetSelectedStance(next, targets);
            return next;
        }

        /// <summary>为指定或当前选中编组设定明确的交战姿态。</summary>
        public bool SetSelectedStance(UnitStance stance, List<string>? explicitGroups = null)
        {
            if (Automatic) return false;
            if (Winner != null) return false;
            RefreshGroups();
            var targets = explicitGroups ?? Selected.Where(g => groupsNow[Me][g].Count > 0).ToList();
            if (targets.Count == 0)
                targets = AllGroups.Where(g => groupsNow[Me][g].Count > 0).ToList();
            if (targets.Count == 0) return false;

            ai.SetStance(Me, targets, stance);
            if (!Deploying && stance == UnitStance.StealthHold)
            {
                foreach (var g in targets)
                {
                    attacking.Remove(g);
                    following.Remove(g);
                    var mo = ai.MobaOrderMap[Me][g];
                    if (mo.Kind == MobaOrderKind.AttackStruct)
                    {
                        ai.ClearMobaOrder(Me, new List<string> { g });
                        var gc = Centroid(Me, g);
                        ai.MoveTo(Me, new List<string> { g }, gc.x, gc.z, CommandLogic.YawToward(0.0 - gc.x, -49.0 - gc.z));
                    }
                }
            }
            else if (!Deploying && stance == UnitStance.Aggressive)
            {
                foreach (var g in targets)
                {
                    if (ai.OrdersMap[Me][g].Order == Orders.Hold && (!ai.MobaOrderMap[Me].TryGetValue(g, out var mo) || mo.Kind == MobaOrderKind.None))
                        ai.SetOrder(Me, new List<string> { g }, Orders.Auto, 0, 0, 0);
                }
            }

            AnyPlayerCommand = true;
            battle.Moba?.CommandLog.Record(Me, battle.Time, MatchCommandKind.SetStance, targets.ToArray(), intArg: (int)stance);
            bool zh = Loc.Current == Loc.Lang.Zh;
            string lbl = string.Join(Loc.T("group.join"), targets.Select(GroupLabel));
            string desc = stance switch
            {
                UnitStance.StealthHold => zh ? $"【{lbl}】姿态切为 [静默潜伏]：不主动开火或追击破隐" : $"[{lbl}] Stance -> [Stealth Hold]",
                UnitStance.Aggressive => zh ? $"【{lbl}】姿态切为 [主动进攻]：积极索敌与推塔" : $"[{lbl}] Stance -> [Aggressive]",
                _ => zh ? $"【{lbl}】姿态切为 [原地警戒]：驻守防线反击近敌" : $"[{lbl}] Stance -> [Guard]",
            };
            Say(desc);
            Feedback?.Invoke("select");
            Ordered?.Invoke("hold", targets);
            return true;
        }

        /// <summary>兼容旧调用签名：直接转发到轻 RTS 自主造兵 TrainUnit。</summary>
        public bool SummonReinforcement(string kind, int lane) => TrainUnit(kind, lane);

        /// <summary>主动释放指挥官军功技：天剑破界大招（传入坐标时精准手选轰击，未传则锁密集敌群）。</summary>
        public bool CastUltimate(double? tx = null, double? tz = null)
        {
            if (Automatic) return false;
            var moba = battle.Moba;
            if (moba == null || Winner != null || Deploying)
            {
                Say(Loc.T("say.notYet"));
                Feedback?.Invoke("deny");
                return false;
            }
            if (moba.Merit[Me] < MobaState.UltimateCost)
            {
                int pct = Math.Clamp((int)Math.Floor(moba.Merit[Me] * 100.0 / MobaState.UltimateCost), 0, 99);
                Say(Loc.F("say.ultNotReady", pct));
                Feedback?.Invoke("deny");
                return false;
            }
            if (battle.TryCastUltimate(Me, tx, tz))
            {
                AnyPlayerCommand = true;
                moba.CommandLog.Record(Me, battle.Time, MatchCommandKind.CastUltimate, x: tx ?? 0.0, z: tz ?? 0.0);
                Say(Loc.T("say.ultCast"), true);
                Feedback?.Invoke("boom");
                return true;
            }
            return false;
        }

        /// <summary>点 at 落在哪支敌军的光环里（光环半径 × 1.3，拖到敌军附近就算），没有返回 null。</summary>
        string? FoeAt(P2 at) => FoeAt(at, Deploying ? 1.0 : 1.3);   // 11-08：布阵时要真的落在敌军光环里才算（不然在前沿挪位置会被误当成“预定进攻”）

        string? FoeAt(P2 at, double ringK)
        {
            string? best = null; double bd = double.MaxValue;
            foreach (var g in AllGroups)
            {
                if (groupsNow[Foe][g].Count == 0) continue;
                var (x, z, r) = Ring(g, Foe);
                double d = Math.Sqrt((at.x - x) * (at.x - x) + (at.z - z) * (at.z - z));
                if (d < r * ringK && d < bd) { bd = d; best = g; }
            }
            return best;
        }

        /// <summary>11-07 用户：用手直接把部队拖过去——拖到某处就走过去，拖到敌军或 MOBA 战略点身上就去打/抢/潜伏。</summary>
        void DragUnit(PinchTarget t, P2 at)
        {
            var g = FromGrp(t.group);
            if (groupsNow[Me][g].Count == 0) return;
            Selected.Clear(); Selected.Add(g);
            var foe = FoeAt(at);
            var mt = MobaTargetAt(at);
            bool preferStruct = mt.HasValue && mt.Value.kind == MobaOrderKind.AttackStruct
                && Math.Sqrt((at.x - mt.Value.x) * (at.x - mt.Value.x) + (at.z - mt.Value.z) * (at.z - mt.Value.z)) <= mt.Value.radius + 2.2;
            if (mt.HasValue && (preferStruct || foe == null)) ExecMobaOrder(g, mt.Value);
            else if (foe != null && Deploying) Queue(foe);
            else if (foe != null) Exec("attack:" + foe);
            else { queuedMoba.Remove(g); MoveSelected(at); }
            Selected.Clear();
        }

        /// <summary>查询我方指定兵种军团当前的存活人数。</summary>
        public int CountGroup(string g) => groupsNow[Me].TryGetValue(g, out var list) ? list.Count : 0;

        /// <summary>检查当前是否存在任意存活我方单位落于 (x, z) 半径 radius 码内（供箭塔射程警戒圈使用）。</summary>
        public bool HasOwnAgentWithin(double x, double z, double radius)
        {
            double r2 = radius * radius;
            foreach (var a in battle.Agents)
            {
                if (!a.Alive || a.Gone || a.Routed || a.Team != Me) continue;
                double dx = a.X - x, dz = a.Z - z;
                if (dx * dx + dz * dz <= r2) return true;
            }
            return false;
        }

        /// <summary>单选指定我方主力军团（从 3D 指挥台左侧快捷编组棋座拍按触发）。</summary>
        public bool SelectOnly(string g)
        {
            if (Observing) return false;
            RefreshGroups();
            if (!groupsNow[Me].TryGetValue(g, out var list) || list.Count == 0) return false;
            Selected.Clear();
            Selected.Add(g);
            AnyPlayerCommand = true;
            Feedback?.Invoke("select");
            Say(Loc.Current == Loc.Lang.Zh
                ? $"已选中【{GroupLabel(g)}】— 在沙盘点地/滑线即可调兵"
                : $"Selected [{GroupLabel(g)}] — tap or drag on board");
            return true;
        }

        /// <summary>将指定我方主力军团直接派往沙盘目标点（从 3D 指挥台左侧棋座捏拖直派）。</summary>
        public bool OrderSquadTo(string g, double x, double z)
        {
            if (Observing) return false;
            RefreshGroups();
            if (!groupsNow[Me].TryGetValue(g, out var list) || list.Count == 0) return false;
            var at = new P2(x, z);
            Selected.Clear();
            Selected.Add(g);
            var foe = FoeAt(at);
            var mt = MobaTargetAt(at);
            bool preferStruct = mt.HasValue && mt.Value.kind == MobaOrderKind.AttackStruct
                && Math.Sqrt((at.x - mt.Value.x) * (at.x - mt.Value.x) + (at.z - mt.Value.z) * (at.z - mt.Value.z)) <= mt.Value.radius + 2.2;
            if (mt.HasValue && (preferStruct || foe == null)) ExecMobaOrder(g, mt.Value);
            else if (foe != null && Deploying) Queue(foe);
            else if (foe != null) Exec("attack:" + foe);
            else { queuedMoba.Remove(g); MoveSelected(at); }
            return true;
        }

        /// <summary>
        /// 桌面 RTS 右键智能指派：保持当前 Selected 不清空，根据落点优先指派 MOBA 战略点（红塔/红堡/战旗/补给/草丛）、
        /// 其次敌军目标，否则下达整队行军（并自动记录进 MatchCommandLog）。
        /// </summary>
        public bool SmartOrderSelectedTo(double x, double z)
        {
            if (Observing) return false;
            if (Winner != null) return false;
            RefreshGroups();
            var groups = Selected.Where(g => groupsNow[Me][g].Count > 0).ToList();
            if (groups.Count == 0) return false;

            var at = new P2(x, z);
            var foe = FoeAt(at);
            var mt = MobaTargetAt(at);
            bool preferStruct = mt.HasValue && mt.Value.kind == MobaOrderKind.AttackStruct
                && Math.Sqrt((at.x - mt.Value.x) * (at.x - mt.Value.x) + (at.z - mt.Value.z) * (at.z - mt.Value.z)) <= mt.Value.radius + 2.2;

            if (mt.HasValue && (preferStruct || foe == null))
            {
                foreach (var g in groups) ExecMobaOrder(g, mt.Value);
                return true;
            }
            if (foe != null)
            {
                if (Deploying) Queue(foe);
                else Exec("attack:" + foe);
                return true;
            }
            foreach (var g in groups) queuedMoba.Remove(g);
            MoveSelected(at);
            return true;
        }

        /// <summary>
        /// 联机 / 回放统一指令分发入口：支持蓝方(0)与红方(1)双边接收标准 MatchCommand 载荷执行并审计入流。
        /// </summary>
        public bool DispatchTeamCommand(int team, in MatchCommand cmd)
        {
            if (Winner != null || team < 0 || team > 1) return false;
            RefreshGroups();
            var groups = (cmd.Groups != null && cmd.Groups.Length > 0 ? cmd.Groups : AllGroups)
                .Where(g => groupsNow[team][g].Count > 0)
                .ToList();

            switch (cmd.Kind)
            {
                case MatchCommandKind.SummonReinforce:
                case MatchCommandKind.TrainUnit:
                {
                    if (battle.Moba == null) return false;
                    string kind = string.IsNullOrEmpty(cmd.StringArg) ? "spear" : cmd.StringArg;
                    if (!battle.TryTrainUnit(team, kind, cmd.IntArg)) return false;
                    battle.Moba.CommandLog.Record(team, battle.Time, cmd.Kind, groups.ToArray(), cmd.X, cmd.Z, stringArg: kind, intArg: cmd.IntArg);
                    return true;
                }
                case MatchCommandKind.UpgradeTech:
                {
                    if (battle.Moba == null) return false;
                    if (!battle.TryUpgradeTech(team)) return false;
                    battle.Moba.CommandLog.Record(team, battle.Time, MatchCommandKind.UpgradeTech, intArg: battle.Moba.Economy[team].TechTier + 1);
                    return true;
                }
                case MatchCommandKind.SetStance:
                {
                    if (groups.Count == 0) return false;
                    var stance = (UnitStance)Math.Clamp(cmd.IntArg, 0, 2);
                    ai.SetStance(team, groups, stance);
                    battle.Moba?.CommandLog.Record(team, battle.Time, MatchCommandKind.SetStance, groups.ToArray(), intArg: (int)stance);
                    return true;
                }
                case MatchCommandKind.CastUltimate:
                {
                    if (battle.Moba == null) return false;
                    if (!battle.TryCastUltimate(team, cmd.X, cmd.Z)) return false;
                    battle.Moba.CommandLog.Record(team, battle.Time, MatchCommandKind.CastUltimate, x: cmd.X, z: cmd.Z);
                    return true;
                }
                case MatchCommandKind.MobaOrder:
                {
                    if (battle.Moba == null || groups.Count == 0) return false;
                    ai.SetMobaOrder(team, groups, (MobaOrderKind)cmd.IntArg, cmd.StringArg, cmd.X, cmd.Z);
                    battle.Moba.CommandLog.Record(team, battle.Time, MatchCommandKind.MobaOrder, groups.ToArray(), cmd.X, cmd.Z, stringArg: cmd.StringArg, intArg: cmd.IntArg);
                    return true;
                }
                case MatchCommandKind.Move:
                {
                    if (groups.Count == 0) return false;
                    ai.ClearMobaOrder(team, groups);
                    var enemyC = Centroid(1 - team, null);
                    double yaw = CommandLogic.YawToward(enemyC.x - cmd.X, enemyC.z - cmd.Z);
                    ai.MoveTo(team, groups, cmd.X, cmd.Z, yaw);
                    battle.Moba?.CommandLog.Record(team, battle.Time, MatchCommandKind.Move, groups.ToArray(), cmd.X, cmd.Z);
                    return true;
                }
                case MatchCommandKind.AttackGroup:
                {
                    if (groups.Count == 0) return false;
                    ai.ClearMobaOrder(team, groups);
                    var foeC = Centroid(1 - team, string.IsNullOrEmpty(cmd.StringArg) ? null : cmd.StringArg);
                    ai.SetOrder(team, groups, Orders.Charge, foeC.x, foeC.z, 0);
                    battle.Moba?.CommandLog.Record(team, battle.Time, MatchCommandKind.AttackGroup, groups.ToArray(), stringArg: cmd.StringArg);
                    return true;
                }
                case MatchCommandKind.SquadOrder:
                case MatchCommandKind.GlobalOrder:
                {
                    if (groups.Count == 0) return false;
                    var ord = cmd.IntArg == 2 ? Orders.Retreat : cmd.IntArg == 1 ? Orders.Hold : Orders.Charge;
                    ai.ClearMobaOrder(team, groups);
                    var tc = Centroid(team, null);
                    ai.SetOrder(team, groups, ord, tc.x, tc.z, 0);
                    battle.Moba?.CommandLog.Record(team, battle.Time, cmd.Kind, groups.ToArray(), stringArg: cmd.StringArg, intArg: cmd.IntArg);
                    return true;
                }
                default:
                    return false;
            }
        }

        /// <summary>小队令（11-20）：只给这一队下冲锋 / 坚守 / 撤退（临时只选它，用完清掉）。</summary>
        public static readonly string[] SquadOrders = { "charge", "hold", "retreat" };
        /// <summary>最近一次小队令（界面层闪图标）：哪支、哪道令、什么时候。</summary>
        public (string group, int order, double t)? LastSquadOrder { get; private set; }
        double clock;
        void SquadOrder(PinchTarget t, int i)
        {
            var g = FromGrp(t.group);
            if (groupsNow[Me][g].Count == 0 || i < 0 || i >= SquadOrders.Length) return;
            Selected.Clear(); Selected.Add(g);
            Exec(SquadOrders[i]);
            Selected.Clear();
            LastSquadOrder = (g, i, clock);
        }

        /// <summary>布阵时给选中的部队预定开战后的进攻目标；选中的都已经瞄着它了就取消（再拖 / 再捏一次同一支 = 取消）。</summary>
        void Queue(string foe)
        {
            if (Automatic) return;
            var sel = Selected.ToList();
            if (sel.Count == 0) return;
            if (sel.All(x => queued.TryGetValue(x, out var f) && f == foe))
            {
                foreach (var x in sel) queued.Remove(x);
                Feedback?.Invoke("deselect");
                return;
            }
            foreach (var x in sel) queued[x] = foe;
            AnyPlayerCommand = true;
            Say(Loc.F("say.attack", SelectedLabel(), GroupLabel(foe)));
            Ordered?.Invoke("aim", sel);   // 界面层：落令声、旗牌脉冲、金箭头、“目标·××”小牌
        }

        void MoveSelected(P2 at)
        {
            var groups = Selected.ToList();
            if (groups.Count == 0) return;
            if (battle.Moba != null)
            {
                var mt = MobaTargetAt(at);
                if (mt.HasValue)
                {
                    foreach (var g in groups) ExecMobaOrder(g, mt.Value);
                    return;
                }
            }
            var enemy = Centroid(Foe, null);
            double yaw = CommandLogic.YawToward(enemy.x - at.x, enemy.z - at.z);
            if (Deploying)
            {
                if (battle.Moba != null)
                {
                    foreach (var g in groups)
                        if (ai.GetStance(Me, g) == UnitStance.StealthHold)
                            ai.SetStance(Me, new List<string> { g }, UnitStance.Guard);
                }
                double span = groups.Count > 1 ? 14 : 0;
                for (int i = 0; i < groups.Count; i++)
                {
                    double off = (i - (groups.Count - 1) / 2.0) * span;
                    MoveBlocks(BlocksOf(groups[i]), new P2(at.x + Math.Cos(yaw) * off, at.z - Math.Sin(yaw) * off), yaw, 1);
                }
                SendPlan();
            }
            else
            {
                if (battle.Moba != null)
                {
                    foreach (var g in groups)
                        if (ai.GetStance(Me, g) == UnitStance.StealthHold)
                            ai.SetStance(Me, new List<string> { g }, UnitStance.Guard);
                }
                foreach (var g in groups) { following.Remove(g); attacking.Remove(g); holdGround.Remove(g); }
                ai.MoveTo(Me, groups, at.x, at.z, yaw);
            }
            AnyPlayerCommand = true;
            battle.Moba?.CommandLog.Record(Me, battle.Time, MatchCommandKind.Move, groups.ToArray(), at.x, at.z);
            Say(Loc.F("say.move", SelectedLabel()));
            Ordered?.Invoke("move", Selected.ToList());
        }

        void LineSelected(double x0, double z0, double x1, double z1)
        {
            var groups = Selected.ToList();
            var whole = CommandLogic.Line(x0, z0, x1, z1, Centroid(Foe, null));
            var parts = CommandLogic.SplitLine(whole, groups.Count);
            for (int i = 0; i < groups.Count; i++)
            {
                var g = groups[i]; var o = parts[i];
                double width = GroupWidth(g, o.yaw);
                if (Deploying) MoveBlocks(BlocksOf(g), new P2(o.x, o.z), o.yaw, Math.Max(0.4, Math.Min(3, o.length / Math.Max(3, width))));
                else
                {
                    following.Remove(g); attacking.Remove(g);
                    double cur = ai.SpacingMap[Me][g];
                    ai.MoveTo(Me, new List<string> { g }, o.x, o.z, o.yaw);
                    ai.SetSpacing(Me, new List<string> { g }, CommandLogic.SpacingFactor(o.length, width, cur));
                }
            }
            if (Deploying) SendPlan();
            battle.Moba?.CommandLog.Record(Me, battle.Time, MatchCommandKind.Line, groups.ToArray(), x0, z0, x1, z1);
            Say(Loc.F("say.line", SelectedLabel()));
            Ordered?.Invoke("line", groups);
        }

        /// <summary>这支部队现在沿 yaw 的右方向摊开多宽。</summary>
        double GroupWidth(string g, double yaw)
        {
            double rx = Math.Cos(yaw), rz = -Math.Sin(yaw), lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            foreach (var a in groupsNow[Me][g]) { double d = a.X * rx + a.Z * rz; lo = Math.Min(lo, d); hi = Math.Max(hi, d); }
            return hi > lo ? hi - lo : 3;
        }

        /// <summary>
        /// 触发一条命令（手势、菜单、键盘都走这里）：fight / all / charge / hold / follow / forward / back / retreat / face / auto /
        /// tighter / looser / holdFire / arrAuto / arr:&lt;阵型&gt; / sel:&lt;部队&gt;。
        /// </summary>
        public void Exec(string cmd)
        {
            if (Winner != null || Observing) return;
            if (cmd == "fight") { Fight(); return; }
            if (!Deploying && cmd != "all" && !cmd.StartsWith("sel:")) AnyPlayerCommand = true;
            if (cmd.StartsWith("sel:"))
            {
                var g = cmd.Substring(4);
                if (groupsNow[Me][g].Count == 0) return;
                if (Selected.Contains(g)) Selected.Remove(g); else Selected.Add(g);
                return;
            }
            if (cmd == "all")
            {
                var every = AllGroups.Where(g => groupsNow[Me][g].Count > 0).ToList();
                if (every.All(Selected.Contains)) Selected.Clear();
                else foreach (var g in every) if (!Selected.Contains(g)) Selected.Add(g);
                return;
            }
            if (Selected.Count == 0) { Say(Loc.T("say.pickFirst")); Feedback?.Invoke("deny"); return; }
            var groups = Selected.ToList();
            string label = SelectedLabel();
            if (cmd.StartsWith("arr"))
            {
                Arrangement? kind = cmd == "arrAuto" ? null : Enum.Parse<Arrangement>(cmd.Substring(4), true);
                if (Deploying)
                {
                    foreach (var g in groups) foreach (var b in BlocksOf(g)) b.Arrangement = kind.HasValue ? kind.Value.ToString().ToLowerInvariant() : null;
                    SendPlan();
                }
                ai.SetArrangement(Me, groups, kind);
                Say(Loc.F("say.arrangement", label, kind.HasValue ? Loc.T("arr." + kind.Value.ToString().ToLowerInvariant()) : Loc.T("arr.auto")));
                return;
            }
            if (Deploying && !(cmd == "face" || cmd == "tighter" || cmd == "looser" || cmd == "holdFire")) { Say(Loc.T("say.notYet")); Feedback?.Invoke("deny"); return; }
            var c = Centroid(Me, null);
            if (cmd != "holdFire" && cmd != "tighter" && cmd != "looser")
            {
                foreach (var g in groups) { following.Remove(g); attacking.Remove(g); queuedMoba.Remove(g); }
                ai.ClearMobaOrder(Me, groups);
            }
            if (cmd.StartsWith("attack:"))
            {
                var foe = cmd.Substring(7);
                ai.SetStance(Me, groups, UnitStance.Aggressive);
                foreach (var g in groups) { attacking[g] = foe; holdGround.Remove(g); }
                attackClock = 0;
                UpdateAttacks(0);
                battle.Moba?.CommandLog.Record(Me, battle.Time, MatchCommandKind.AttackGroup, groups.ToArray(), stringArg: foe);
                Say(Loc.F("say.attack", label, GroupLabel(foe)));
                Ordered?.Invoke("attack", groups);
                return;
            }
            switch (cmd)
            {
                case "charge":
                    ai.SetStance(Me, groups, UnitStance.Aggressive);
                    foreach (var g in groups) { holdGround.Remove(g); falling.Remove(g); }
                    ai.SetOrder(Me, groups, Orders.Charge, c.x, c.z, 0);
                    Say(Loc.F("say.charge", label));
                    break;
                case "hold":
                    // 就地坚守：各部队站在自己现在的位置，面朝敌军
                    foreach (var g in groups)
                    {
                        var at = Centroid(Me, g); var enemy = Centroid(Foe, null);
                        ai.MoveTo(Me, new List<string> { g }, at.x, at.z, CommandLogic.YawToward(enemy.x - at.x, enemy.z - at.z));
                    }
                    if (battle.Moba != null) ai.SetStance(Me, groups, UnitStance.Guard);
                    foreach (var g in groups) { holdGround.Add(g); attacking.Remove(g); following.Remove(g); }
                    Say(Loc.F("say.hold", label));
                    break;
                case "follow":
                    if (Commander() == null) { Say(Loc.T("say.generalDead")); break; }
                    foreach (var g in groups) if (!following.Contains(g)) following.Add(g);
                    followClock = 0;
                    Say(Loc.F("say.follow", label));
                    break;
                case "forward": ai.Move10(Me, groups, 10); Say(Loc.F("say.forward", label)); break;
                case "back": ai.Move10(Me, groups, -10); Say(Loc.F("say.back", label)); break;
                case "retreat":
                    // 11-20 用户：撤退不该是溃逃（原来走 Orders.Retreat → 模拟层的 Flee：一路跑出沙盘边就消失）。
                    // 改成战术后撤：每队保持队形往自己一侧退 FallBack 码（不越过己方后沿），到了面朝敌军站住、坚守原地
                    {
                        var enemy = Centroid(Foe, null);
                        double half = battle.Terrain?.Half ?? 40, back = half - 6;
                        foreach (var g in groups)
                        {
                            if (groupsNow[Me][g].Count == 0) continue;
                            var gc = Centroid(Me, g);
                            double tz = Me == 0 ? Math.Min(back, gc.z + FallBack) : Math.Max(-back, gc.z - FallBack);
                            double yaw = CommandLogic.YawToward(enemy.x - gc.x, enemy.z - tz);
                            ai.MoveTo(Me, new List<string> { g }, gc.x, tz, yaw);
                            holdGround.Add(g); falling[g] = clock;
                        }
                        Say(Loc.F("say.retreat", label));
                    }
                    break;
                case "face": ai.FaceEnemy(Me, groups); Say(Loc.F("say.face", label)); break;
                case "auto": ai.SetOrder(Me, groups, Orders.Auto, c.x, c.z, 0); Say(Loc.F("say.auto", label)); break;
                case "tighter": ai.SetSpacing(Me, groups, 0.8); Say(Loc.F("say.tighter", label)); break;
                case "looser": ai.SetSpacing(Me, groups, 1.25); Say(Loc.F("say.looser", label)); break;
                case "holdFire":
                    if (battle.Moba != null)
                    {
                        CycleSelectedStance();
                        return;
                    }
                    {
                        bool hold = !ai.HoldFireMap[Me][groups[0]];
                        ai.SetHoldFire(Me, groups, hold);
                        Say(Loc.F(hold ? "say.holdFire" : "say.fireAtWill", label));
                        break;
                    }
            }
            battle.Moba?.CommandLog.Record(Me, battle.Time, MatchCommandKind.GlobalOrder, groups.ToArray(), stringArg: cmd);
            Ordered?.Invoke(cmd, groups);
        }

        /// <summary>我军这支部队现在的去向（界面画箭头，11-05 用户：攻击是怎么攻击的看不懂）：
        /// attack = 冲向某支敌军（目标那支敌军的中心）；move = 走向目的地；null = 原地 / 自由交战。</summary>
        public (string kind, double x, double z)? Intent(string g)
        {
            if (groupsNow[Me][g].Count == 0) return null;
            if (Deploying)
            {
                if (queuedMoba.TryGetValue(g, out var qm)) return ("aim", qm.x, qm.z);
                return queued.TryGetValue(g, out var qf) && groupsNow[Foe][qf].Count > 0 ? ("aim", Centroid(Foe, qf).x, Centroid(Foe, qf).z) : null;
            }
            var me = Centroid(Me, g);
            if (ai.MobaOrderMap[Me].TryGetValue(g, out var mo) && mo.Kind != MobaOrderKind.None)
            {
                string mk = mo.Kind switch
                {
                    MobaOrderKind.AttackStruct => "struct",
                    MobaOrderKind.CaptureAltar => "altar",
                    MobaOrderKind.TakeRune => "rune",
                    _ => "bush",
                };
                return (mk, mo.X, mo.Z);
            }
            if (attacking.TryGetValue(g, out var foe) && groupsNow[Foe][foe].Count > 0) { var c = Centroid(Foe, foe); return ("attack", c.x, c.z); }
            var o = ai.OrdersMap[Me][g];
            if (o.Order == Orders.Charge)
            {
                // 冲锋：指向最近的一支敌军
                double best = double.MaxValue; P2? tgt = null;
                foreach (var eg in AllGroups)
                {
                    if (groupsNow[Foe][eg].Count == 0) continue;
                    var c = Centroid(Foe, eg); double d = (c.x - me.x) * (c.x - me.x) + (c.z - me.z) * (c.z - me.z);
                    if (d < best) { best = d; tgt = c; }
                }
                return tgt.HasValue ? ("attack", tgt.Value.x, tgt.Value.z) : null;
            }
            if (o.Order == Orders.Hold || o.Order == Orders.Advance)
            {
                double dx = o.X - me.x, dz = o.Z - me.z;
                if (dx * dx + dz * dz > 25) return ("move", o.X, o.Z);
            }
            return null;
        }

        /// <summary>全军选中（不切换：已经全选就保持）。</summary>
        public void SelectAll()
        {
            if (Observing) return;
            foreach (var g in AllGroups) if (groupsNow[Me][g].Count > 0 && !Selected.Contains(g)) Selected.Add(g);
        }

        void PickTarget(PinchTarget t)
        {
            var g = FromGrp(t.group);
            switch (t.kind)
            {
                case TargetKind.Own:
                    if (!AllowClickSelect || groupsNow[Me][g].Count == 0) break;
                    if (SingleClickSelect)
                    {
                        if (Selected.Count == 1 && Selected.Contains(g))
                        {
                            Selected.Remove(g);
                            Feedback?.Invoke("deselect");
                        }
                        else
                        {
                            Selected.Clear();
                            Selected.Add(g);
                            Feedback?.Invoke("select");
                            Say(Loc.Current == Loc.Lang.Zh
                                ? $"已选中【{GroupLabel(g)}】：看敌军/箭楼/地面轻捏下令，或捏住直接拖"
                                : $"Selected [{GroupLabel(g)}]: pinch enemy/tower/ground to order, or pinch-drag");
                        }
                        break;
                    }
                    if (Selected.Contains(g))
                    {
                        Selected.Remove(g);
                        Feedback?.Invoke("deselect");
                    }
                    else
                    {
                        Selected.Add(g);
                        Feedback?.Invoke("select");
                        Say(Loc.Current == Loc.Lang.Zh
                            ? $"已选中【{GroupLabel(g)}】：左键点箭楼/战旗/补给/草丛或地面下令"
                            : $"Selected [{GroupLabel(g)}]: click tower/banner/supply/brush or ground");
                    }
                    break;
                case TargetKind.Foe:
                    if (Deploying)
                    {
                        // 11-09 防误触：布阵时眼睛扫过敌军、手指一蜷就让全军都瞄准了它 → 没选中部队时看着敌军捏不做任何事
                        // （预定进攻用“把令牌拖到敌军令牌上”，一支一支来）；选中了部队才给选中的那几支预定
                        if (Selected.Count == 0) break;
                        Queue(g);
                        break;
                    }
                    // 11-07 用户：教程“看着一支敌军捏一下”过不去 → 没选中部队时不再拒绝，直接全军冲这支敌军
                    bool auto = Selected.Count == 0;
                    if (auto) SelectAll();
                    Exec("attack:" + g);
                    if (auto) Selected.Clear();
                    break;
                case TargetKind.Standard:
                    if (Deploying) { Fight(); Feedback?.Invoke("fight"); }
                    else if (battle.Moba != null) CastUltimate();
                    break;
            }
        }

        /// <summary>
        /// 12-15：切换自动作战 / 亲自指挥。布阵中切换只改开战方式；交战中切到自动 = 全军交给 AI（同开战时的自动流程），
        /// 切到手动 = 停掉我方 AI 宏观指挥，部队保持当前交战状态，等玩家下令。
        /// </summary>
        public void SetAutomatic(bool on)
        {
            if (Automatic == on) return;
            Automatic = on;
            bool zh = Loc.Current == Loc.Lang.Zh;
            if (Deploying || Winner != null)
            {
                if (on) { Pinch.Cancel(); HoverTarget = null; Hover = null; Selected.Clear(); queued.Clear(); queuedMoba.Clear(); }
                Say(on ? (zh ? "开战后自动作战" : "Auto battle after the drum") : (zh ? "开战后亲自指挥" : "You command after the drum"));
                return;
            }
            if (on) EnterAuto();
            else
            {
                ai.AutoMacroTeam0 = false;
                Say(zh ? "亲自指挥 · 部队等待你的命令" : "Manual command · Troops await your orders");
            }
        }

        /// <summary>全军交给 AI：清掉玩家的选择与预定，全员自动交战（推塔局同时托管造兵与小兵波次）。</summary>
        void EnterAuto()
        {
            Pinch.Cancel();
            HoverTarget = null;
            Hover = null;
            Selected.Clear();
            queued.Clear();
            queuedMoba.Clear();
            following.Clear();
            attacking.Clear();
            holdGround.Clear();
            falling.Clear();
            var groups = AllGroups.ToList();
            ai.SetOrder(Me, groups, Orders.Auto, 0, 0, 0);
            ai.SetStance(Me, groups, UnitStance.Aggressive);
            ai.AutoMacroTeam0 = battle.Moba != null;
            if (battle.Moba is { RuleMode: MobaRuleMode.StandardSinglePlayer } arena && !arena.AutoWaveEnabled)
            {
                // The first pair in each lane joins on the first simulation step.
                arena.AutoWaveEnabled = true;
                arena.NextWaveTime = battle.Time;
            }
            Say(Loc.Current == Loc.Lang.Zh ? "自动战斗中" : "Auto battle");
        }

        void Fight()
        {
            if (!Deploying) return;
            startFight();
            if (Automatic)
            {
                EnterAuto();
                return;
            }
            var enemy = Centroid(Foe, null);
            foreach (var g in AllGroups)
            {
                if (groupsNow[Me][g].Count == 0) continue;
                var at = Centroid(Me, g);
                // 取消 MOBA 挂机保姆托管：未下令的核心分队原地警戒驻守，玩家必须通过战略点指赢下博弈
                ai.MoveTo(Me, new List<string> { g }, at.x, at.z, CommandLogic.YawToward(enemy.x - at.x, enemy.z - at.z));
            }
            // 布阵时预定了目标的部队：开战即进攻/争夺战略点
            foreach (var (g, foe) in queued)
                if (groupsNow[Me][g].Count > 0 && groupsNow[Foe][foe].Count > 0) { attacking[g] = foe; holdGround.Remove(g); }
            queued.Clear();
            foreach (var (g, mt) in queuedMoba)
            {
                if (groupsNow[Me][g].Count == 0) continue;
                if (mt.kind == MobaOrderKind.AmbushBush)
                    ai.SetStance(Me, new List<string> { g }, UnitStance.StealthHold);
                else if (ai.GetStance(Me, g) == UnitStance.StealthHold)
                    ai.SetStance(Me, new List<string> { g }, mt.kind == MobaOrderKind.AttackStruct ? UnitStance.Aggressive : UnitStance.Guard);
                ai.SetMobaOrder(Me, new List<string> { g }, mt.kind, mt.id, mt.x, mt.z);
            }
            queuedMoba.Clear();
            if (attacking.Count > 0) { attackClock = 0; UpdateAttacks(0); }
            Say(Loc.T("say.fight"));
        }

        void UpdateAttacks(double dt)
        {
            if (attacking.Count == 0 || (attackClock -= dt) > 0) return;
            attackClock = 0.5;
            foreach (var (g, foe) in attacking.ToList())
            {
                if (groupsNow[Me][g].Count == 0) { attacking.Remove(g); continue; }
                // 目标消失（被歼灭 / 溃散 / 遁入战争迷雾与草丛）：野战就近冲锋，RTS 下停止盲追改原地警戒
                if (groupsNow[Foe][foe].Count == 0)
                {
                    attacking.Remove(g);
                    if (battle.Moba == null)
                    {
                        ai.SetOrder(Me, new List<string> { g }, Orders.Charge, 0, 0, 0);
                    }
                    else
                    {
                        var atC = Centroid(Me, g);
                        ai.MoveTo(Me, new List<string> { g }, atC.x, atC.z, CommandLogic.YawToward(0.0 - atC.x, -49.0 - atC.z));
                    }
                    continue;
                }
                var me = Centroid(Me, g); var them = Centroid(Foe, foe);
                double dx = them.x - me.x, dz = them.z - me.z, d = Math.Sqrt(dx * dx + dz * dz);
                // 11-07：队形厚时两队中心可能一直隔着 12 码以上（前排早贴上了）→ 也看双方最近的士兵，10 码内就冲
                double near = double.MaxValue;
                foreach (var a in groupsNow[Me][g]) foreach (var e in groupsNow[Foe][foe]) near = Math.Min(near, (e.X - a.X) * (e.X - a.X) + (e.Z - a.Z) * (e.Z - a.Z));
                // 11-08：弓兵 / 骑射不用贴到 12 码——进到 RangedAttackRange 就放开射（模拟层里远程的“冲锋”是边退边射，不会冲进肉搏）
                bool ranged = g == Groups.Arch || (battle.Moba == null && g == Groups.Ha);
                if (d <= (ranged ? RangedAttackRange : AttackRange) || near < 100) { attacking.Remove(g); ai.SetOrder(Me, new List<string> { g }, Orders.Charge, them.x, them.z, 0); continue; }
                double k = Math.Max(0, d - 4) / d;
                ai.MoveTo(Me, new List<string> { g }, me.x + dx * k, me.z + dz * k, CommandLogic.YawToward(dx, dz));
            }
        }

        /// <summary>
        /// 自动接敌（11-07 用户：两军挤在一起就是不打）：模拟层里“站位”的士兵只打很近的敌人（盾墙 3.2 码、一般 7 码），
        /// 两边都站位时前排隔着 5–9 码对峙，40 秒只死几个人。现在我军步兵 / 骑兵在站位状态下，
        /// 离任何（没溃逃的）敌人足够近就自动转成冲锋：拖过去 / 进攻途中 10 码，玩家下令坚守的 6 码（守阵地，但贴上来就打）。
        /// 弓兵、骑射站着放箭，不自动冲。
        /// </summary>
        void UpdateEngage(double dt)
        {
            if (battle.Moba != null || Deploying || (engageClock -= dt) > 0) return;
            engageClock = 0.5;
            foreach (var g in new[] { Groups.Inf, Groups.Cav })
            {
                var mine = groupsNow[Me][g];
                if (mine.Count == 0 || following.Contains(g) || attacking.ContainsKey(g)) continue;
                if (ai.EffectiveOrder(Me, g).Order != Orders.Hold) continue;
                if (battle.IsExpedition && holdGround.Contains(g)) continue;
                double reach = holdGround.Contains(g) ? 6 : 14, r2 = reach * reach;
                bool close = false;
                foreach (var e in battle.Agents)
                {
                    if (e.Team != Foe || !e.Alive || e.Gone || e.Routed) continue;
                    foreach (var a in mine) { double dx = e.X - a.X, dz = e.Z - a.Z; if (dx * dx + dz * dz < r2) { close = true; break; } }
                    if (close) break;
                }
                if (!close) continue;
                holdGround.Remove(g);
                ai.SetOrder(Me, new List<string> { g }, Orders.Charge, 0, 0, 0);
            }
        }

        /// <summary>
        /// 我军一支部队现在在做什么（11-08 用户：都站着，不知道他们在干嘛）——旗牌上方的小牌显示：
        /// idle 待命 / move 行进 / attack 进攻（正开往指定敌军）/ charge 冲锋 / fight 交战（身边 4 码有敌人）/ hold 坚守 / retreat 撤退。
        /// </summary>
        public string StateOf(string g)
        {
            var mine = groupsNow[Me][g];
            if (mine.Count == 0) return "";
            bool contact = false;
            foreach (var e in battle.Agents)
            {
                if (e.Team != Foe || !e.Alive || e.Gone || e.Routed) continue;
                foreach (var a in mine) { double dx = e.X - a.X, dz = e.Z - a.Z; if (dx * dx + dz * dz < 16) { contact = true; break; } }
                if (contact) break;
            }
            if (Deploying)
            {
                if (queuedMoba.TryGetValue(g, out var qm)) return qm.kind == MobaOrderKind.AttackStruct ? "attack" : "move";
                return queued.TryGetValue(g, out var tg) ? "aim_" + tg : "idle";   // 布阵：“目标·步兵”这类深色牌，不用红色（还没打）
            }
            if (ai.MobaOrderMap[Me].TryGetValue(g, out var mo) && mo.Kind != MobaOrderKind.None)
                return mo.Kind == MobaOrderKind.AttackStruct ? "attack" : "move";
            var o = ai.EffectiveOrder(Me, g);
            if (o.Order == Orders.Retreat) return "retreat";
            if (falling.TryGetValue(g, out var ft))
            {
                var fc = Centroid(Me, g);
                if (clock - ft < 12 && ((fc.x - o.X) * (fc.x - o.X) + (fc.z - o.Z) * (fc.z - o.Z) > 36)) return "retreat";
                falling.Remove(g);
            }
            if (contact) return "fight";
            if (attacking.ContainsKey(g)) return "attack";
            if (o.Order == Orders.Charge || o.Order == Orders.Auto) return (g == Groups.Arch || (battle.Moba == null && g == Groups.Ha)) ? "attack" : "charge";   // 远程的“冲锋”是放开射，牌子写“进攻”
            if (following.Contains(g)) return "move";
            if (o.Order == Orders.Hold)
            {
                var c = Centroid(Me, g);
                if ((c.x - o.X) * (c.x - o.X) + (c.z - o.Z) * (c.z - o.Z) > 64) return "move";   // 8 码（弓兵站位点会往后错 6 码）
                return holdGround.Contains(g) ? "hold" : "idle";
            }
            return "idle";
        }

        void UpdateFollow(double dt)
        {
            if (following.Count == 0 || (followClock -= dt) > 0) return;
            followClock = 1;
            var c = Commander();
            if (c == null) { following.Clear(); return; }
            var enemy = Centroid(Foe, null);
            ai.MoveTo(Me, following.ToList(), c.X, c.Z, CommandLogic.YawToward(enemy.x - c.X, enemy.z - c.Z));
        }

        string OrderLabel(int team, string g)
        {
            if (team == Foe) return "";
            if (following.Contains(g)) return Loc.T("order.follow");
            if (ai.MobaOrderMap[Me].TryGetValue(g, out var mo) && mo.Kind != MobaOrderKind.None)
            {
                bool zh = Loc.Current == Loc.Lang.Zh;
                return mo.Kind switch
                {
                    MobaOrderKind.AttackStruct => zh ? "攻塔" : "Siege",
                    MobaOrderKind.CaptureAltar => zh ? "夺旗" : "Banner",
                    MobaOrderKind.TakeRune => zh ? "补给" : "Supply",
                    _ => zh ? "埋伏" : "Ambush",
                };
            }
            if (attacking.ContainsKey(g)) return Loc.T("order.charge");
            var kind = ai.ArrangementMap[Me][g];
            if (Deploying) return kind.HasValue ? Loc.T("arr." + kind.Value.ToString().ToLowerInvariant()) : Loc.T("ui.deploy");
            var o = ai.EffectiveOrder(Me, g).Order;
            return Loc.T("order." + o);
        }
    }
}
