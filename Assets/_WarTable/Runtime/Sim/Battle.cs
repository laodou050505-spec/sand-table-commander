// Battle.cs — 由 sandtable-xr/src/sim/battle.ts（1858 行）忠实移植
// 命名空间 WarTable.Sim，sealed class Battle，无基类。
// Unity 6，C# 9，不引用 UnityEngine，全局使用 System.Math。
// 所有数值 double，注释简体中文，标识符保持原文。

using System;
using System.Collections.Generic;

namespace WarTable.Sim
{
    // ──────────────────────────────────────────────────────────────────────
    // 辅助结构
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>胶囊碰撞体（替代 TS 中的 Capsule 接口）。</summary>
    internal struct Capsule
    {
        public double Ax, Ay, Az;
        public double Bx, By, Bz;
        public double R;
        /// <summary>true = 坐骑躯干；false = 骑手/步兵躯体。</summary>
        public bool IsMount;
    }

    // ──────────────────────────────────────────────────────────────────────
    // Battle 类
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 战场仿真主类：移动、近战（扫刀）、格挡、反击、踢击、坐骑、弓箭、
    /// 士气、溃逃与增援。
    /// 对应 battle.ts 的 Battle 类（围攻/梯子逻辑已删除）。
    /// </summary>
    public sealed class Battle
    {
        // ── 物理常量 ────────────────────────────────────────────────────────
        public const double GravityConst       = 14.0;
        public const double ArrowSpeedConst    = 52.0;
        public const int    MaxLying           = 300;
        public const double LookMax            = 1.75;
        public const double MeleeSpeedPower    = 2.0;
        public const double MissileSpeedPower  = 1.9;

        // Warband 护甲公式：按 DamageType(0=Cut,1=Pierce,2=Blunt) 索引
        private static readonly double[] Soak   = { 0.8, 0.65, 0.5  };
        private static readonly double[] Reduce = { 1.0, 0.5,  0.75 };

        // 命中部位倍率
        private const double HeadMult        = 1.2;
        private const double NeckMult        = 1.2;
        private const double ArmMult         = 0.8;
        private const double LegMult         = 0.9;
        private const double MissileHeadMult = 1.75;

        // 技能加成常量
        private const double PowerStrike = 0.08;
        private const double PowerDraw   = 0.14;
        private const double ProfStep    = 1.15;

        // 打击时间窗口
        private const double ChamberWindow = 0.2;
        private const double ParryWindow   = 0.12;
        private const double ClipTempo     = 1.2;
        private const double NominalOfPeak = 0.85;
        private const double HeadBelow     = 0.12;
        private const double GlanceMin     = 0.35;

        // 士气常量
        private const double MoraleRadius    = 10;
        private const double MoraleCasualty  = 7;
        private const double MoraleKill      = 2.5;
        private const double MoraleCommander = 18;
        private const double MoraleRoutNearby= 4;
        private const double MoralePanic     = 15;
        private const double MoraleRally     = 35;

        // 冲刺常量
        private const double CouchSpeedRef = 5;
        private const double CouchMinSpeed = 7.5;

        // 弓箭发射偏移
        private const double ReleaseAhead  = 0.6;
        private const double ReleaseHeight = 1.55;

        // 击倒常量
        private const double KnockdownMin      = 20;
        private const double KnockdownMaxChance= 0.3;

        // ── 马鞍位置（从 assets.json 编译期写死） ──────────────────────────
        // horse.saddle = [0.0, 1.55, 0.044]；wolf.saddle = [0.0, 1.45, 0.051]
        private static readonly (double Px, double Py, double Pz) SaddleHorse = (0.0, 1.55, 0.044);
        private static readonly (double Px, double Py, double Pz) SaddleWolf  = (0.0, 1.45, 0.051);
        // horse.length = 2.191；wolf.length = 2.544
        private static readonly double MountLengthHorse = 2.191;
        private static readonly double MountLengthWolf  = 2.544;

        // ── 公开字段（对应 TS 实例字段） ──────────────────────────────────
        public List<Agent> Agents { get; } = new();
        public List<BattleEvent> Events { get; } = new();
        public List<Projectile> Projectiles { get; } = new();
        public SpatialGrid Grid { get; } = new();

        public Terrain? Terrain;

        public double Time;
        public bool Deploying;

        /// <summary>每队士气（0-1）。</summary>
        /// <summary>全局伤害倍数（11-08 用户：攻击看着像打不中，接敌后要尽快死人）——原型的数值按 1:1 真实比例，沙盘上一场打得太久。
        /// 乘在护甲减免之前（打得穿甲）。改了要重跑 BalanceTest、核对兵法页的胜率文案。</summary>
        public double DamageScale = 2.2;   // 11-08 实测：×1 一局 55 s、×2.2 约 30 s；×3 会让“全军冲锋”必胜，打法失去意义
        public double[] Morale = { 1.0, 1.0 };
        /// <summary>已上场人数（含增援），每队。</summary>
        public double[] Initial = { 0.0, 0.0 };
        /// <summary>增援队列，每队。</summary>
        public List<string>[] Reserves = { new(), new() };
        /// <summary>场上最大兵力，每队。</summary>
        public double[] FieldCap = { double.PositiveInfinity, double.PositiveInfinity };
        /// <summary>增援出生线 (Z, Yaw)，每队。</summary>
        public (double Z, double Yaw)[] SpawnLine = { (60, 0), (-60, Math.PI) };
        /// <summary>已完成的增援波次计数，每队。</summary>
        public int[] Waves = { 0, 0 };
        /// <summary>胜利方（0 或 1）；null 表示未分胜负。</summary>
        public int? Winner;
        public int ExpeditionChapter = -1, Elite;
        public bool IsExpedition => ExpeditionChapter >= 0;
        public Agent? Boss;
        public readonly Dictionary<string, int> RallyCharges = new();
        public const float PulseRadius = 6f, WindupSeconds = 3f;
        // Passive campaign rewards are consumed once per battle, independent of frame rate.
        public bool RallyReady, RushReady;
        public double RushUntil, BossPulse = 14;
        public bool Exposed => Boss != null && ExpeditionChapter != 1 && Time >= BossPulse - WindupSeconds;
        public void ResolveTimeout()
        {
            if (IsExpedition && !Winner.HasValue)
                Winner = CountAlive(0, true) > CountAlive(1, true) ? 0 : 1;
        }

        public static double Facing(Agent defender, double x, double z)
        {
            double d = Math.Sqrt(x*x + z*z);
            return d < 1e-6 ? 1 : (AgentOps.ForwardX(defender.Yaw)*x + AgentOps.ForwardZ(defender.Yaw)*z) / d;
        }
        public static double FormationFactor(Agent a, double facing)
        {
            if (facing < -0.5) return 1.5;
            if (facing < 0.5) return 1.25;
            if (!a.Guarding || a.Routed || a.ShieldHp <= 0 || a.Troop.Special == "bulwark") return 1;
            return a.Specialty == "Guardian" ? 0.2 : 0.3;
        }
        bool Steady(Agent a)
        {
            if (a == Boss || (a.Team == 1 && ExpeditionChapter == 1)) return true;
            if (a.Team != 0) return false;
            foreach (var e in Agents)
                if (e.Alive && !e.Gone && e.Specialty == "Standard" && (e.X-a.X)*(e.X-a.X)+(e.Z-a.Z)*(e.Z-a.Z) <= 36) return true;
            var group = Groups.GroupOf(a.Troop.Role);
            if (!RallyCharges.TryGetValue(group, out int n) || n == 0) return false;
            RallyCharges[group]--;
            foreach (var e in Agents)
                if (e.Team == 0 && e.Alive && Groups.GroupOf(e.Troop.Role) == group) e.Morale = Math.Max(48, e.Morale);
            return true;
        }
        void StepBoss()
        {
            if (Boss == null || Winner.HasValue) return;
            if (!Boss.Alive) { Winner = 0; return; }
            if (ExpeditionChapter == 1 || Time < BossPulse) return;
            BossPulse = Time + 14;
            foreach (var e in Agents)
            {
                if (!e.Alive || e.Team != 0 || e.Gone) continue;
                double x = e.X - Boss.X, z = e.Z - Boss.Z;
                if (x*x + z*z <= PulseRadius * PulseRadius)
                    Damage(e, 26, DamageType.Blunt, Boss, HitPart.Body, HitKind.Bump, 0.4);
            }
        }

        /// <summary>开局士气，每队（0-100）。</summary>
        public double[] StartMorale = { 60, 60 };

        /// <summary>士气倍率，由 AI 按阵型写入（<1 降低，>1 提升脆弱/坚韧感）。</summary>
        public Dictionary<int, double> MoraleMult { get; } = new();

        /// <summary>阵型信息，每 AgentId 对应 (编组, 排布类型)。</summary>
        public Dictionary<int, (string Group, Arrangement Arrangement)> FormationOf { get; } = new();

        /// <summary>队长映射：每队 [组名 → AgentId]。</summary>
        public Dictionary<string, int>[] Captains = { new(), new() };

        /// <summary>战旗实例列表。</summary>
        public List<Banner> Banners { get; } = new();

        /// <summary>指挥官 AgentId（null = 无），每队。</summary>
        public int?[] Commander = { null, null };

        /// <summary>布阵块列表（AI 用）。</summary>
        public List<BlockPlan>? Plan;

        // ── 攻城/梯子与 MOBA 策略沙盘 ─────────────────────────────────
        public bool Siege => Terrain?.Wall != null;
        public List<double> Ladders { get; } = new();
        public MobaState? Moba { get; set; }

        public void SyncWallLadders()
        {
            if (Moba == null && Terrain is BoardTerrain bt && bt.Moba != null)
                Moba = bt.Moba;
            if (Ladders.Count == 0 && Terrain?.Wall is { Ladders: { Length: > 0 } wl })
                Ladders.AddRange(wl);
        }

        // ── 私有字段 ────────────────────────────────────────────────────────
        private int nextProjectile = 1;
        private readonly Dictionary<int, Agent> byId = new();
        private readonly Dictionary<int, double> yawRate = new();
        private readonly Func<double> rng;
        private readonly Dictionary<string, double> nominalCache = new();
        private readonly Dictionary<string, double> collidedAt = new();
        private readonly List<BattleEvent> pendingEvents = new();
        private bool insideStep;

        private void EmitExternal(BattleEvent ev)
        {
            Events.Add(ev);
            if (!insideStep)
                pendingEvents.Add(ev);
        }

        /// <summary>提取帧末外部指令（如 3D 指挥台拍击/拖放）写入的事件，避免被下一帧 Step 开头清空。</summary>
        public void DrainPendingEvents(List<BattleEvent> dest)
        {
            if (pendingEvents.Count == 0) return;
            dest.AddRange(pendingEvents);
            pendingEvents.Clear();
        }

        // BladeAt 中间缓冲
        private BladePoint bladeTmp;
        private BladePoint bladePrev;
        private BladePoint bladeTmp2;

        // ── 静态方法（供 AI.cs 调用） ─────────────────────────────────────
        public static double Gravity    => GravityConst;
        public static double ArrowSpeed => ArrowSpeedConst;

        /// <summary>低弧弹道仰角（无解时返回 π/4）。</summary>
        public static double BallisticPitch(double range, double dy, double v)
        {
            return BallisticPitchLow(range, dy, v) ?? Math.PI / 4;
        }

        /// <summary>低弧弹道仰角；无解时返回 null。</summary>
        public static double? BallisticPitchLow(double range, double dy, double v)
        {
            if (range < 1e-3) return dy >= 0 ? Math.PI / 2 : -Math.PI / 2;
            double v2 = v * v;
            double disc = v2 * v2 - GravityConst * (GravityConst * range * range + 2 * dy * v2);
            return disc > 0 ? Math.Atan((v2 - Math.Sqrt(disc)) / (GravityConst * range)) : (double?)null;
        }

        /// <summary>高弧弹道仰角；无解时返回 null。</summary>
        public static double? BallisticPitchHigh(double range, double dy, double v)
        {
            if (range < 1e-3) return null;
            double v2 = v * v;
            double disc = v2 * v2 - GravityConst * (GravityConst * range * range + 2 * dy * v2);
            return disc > 0 ? Math.Atan((v2 + Math.Sqrt(disc)) / (GravityConst * range)) : (double?)null;
        }

        /// <summary>Warband 蓄力加成（松手时间 t 的伤害倍率）。</summary>
        public static double HoldMultiplier(double t)
        {
            double hb;
            if      (t >= 1.1) hb = 1.2;
            else if (t >= 0.6) hb = (1.1 - t) * 0.6 + 1.2;
            else if (t >= 0.5) hb = 1.5;
            else               hb = t + 1.0;
            return Math.Max(1, Math.Min(2, hb)) * 0.5 + 0.5;
        }

        // ── 构造函数 ─────────────────────────────────────────────────────
        public Battle(int seed = 1)
        {
            AgentOps.ResetAgentIds();
            // xorshift PRNG，uint，无预热
            uint s = (uint)seed == 0 ? 1u : (uint)seed;
            rng = () =>
            {
                s ^= s << 13;
                s ^= s >> 17;
                s ^= s << 5;
                return s / 4294967296.0;
            };
        }

        // ── 公开接口 ─────────────────────────────────────────────────────

        public double Random() => rng();

        private double Uniform(double lo, double hi) => lo + (hi - lo) * rng();

        /// <summary>生成战斗员并放置到场上。</summary>
        public Agent Spawn(string troopId, double x, double z, double yaw)
        {
            var a = AgentOps.CreateAgent(troopId, x, z, yaw);
            var mobaSt = Moba ?? (Terrain as BoardTerrain)?.Moba;
            if (mobaSt != null && MobaState.TroopTuning.TryGetValue(troopId, out var tune))
            {
                a.MaxHp *= tune.Hp;
                a.Hp = a.MaxHp;
                a.ArmorMul = tune.Armor;
            }
            if (mobaSt != null) ApplyPlayerEdge(a, mobaSt);
            a.Y = Terrain?.Height(x, z) ?? 0;
            a.Morale = StartMorale[a.Team];
            Agents.Add(a);
            byId[a.Id] = a;
            Initial[a.Team]++;
            return a;
        }

        /// <summary>单机人机的玩家方加成（只给 0 队、只加一次；血量按当前比例放大，坐骑一起）。</summary>
        static void ApplyPlayerEdge(Agent a, MobaState m)
        {
            if (a.PlayerEdge || a.Team != 0 || m.RuleMode != MobaRuleMode.StandardSinglePlayer) return;
            a.PlayerEdge = true;
            double frac = a.MaxHp > 0 ? a.Hp / a.MaxHp : 1.0;
            a.MaxHp *= MobaState.PlayerEdgeHp;
            a.Hp = a.MaxHp * frac;
            a.ArmorMul *= MobaState.PlayerEdgeArmor;
            if (a.Mount != null)
            {
                double mf = a.Mount.MaxHp > 0 ? a.Mount.Hp / a.Mount.MaxHp : 1.0;
                a.Mount.MaxHp *= MobaState.PlayerEdgeHp;
                a.Mount.Hp = a.Mount.MaxHp * mf;
            }
        }

        /// <summary>切换轻 RTS 规则模式：开局部队在 SetupBattle 里已经生成，切到单机人机时要给场上的玩家方补上加成。</summary>
        public void SetRuleMode(MobaRuleMode mode)
        {
            if (Moba == null) return;
            Moba.RuleMode = mode;
            foreach (var a in Agents) ApplyPlayerEdge(a, Moba);
        }

        /// <summary>根据 Id 查找战斗员。</summary>
        public Agent? Get(int id) => byId.TryGetValue(id, out var a) ? a : null;

        /// <summary>
        /// 12-15 精英「援军」词缀：开局前把这名兵撤回后备（不在场上、不计入初始兵力），
        /// 之后由增援逻辑在前线减半时从 SpawnLine 分批补上（调用方负责设 FieldCap）。只在布阵前调用。
        /// </summary>
        public void HoldInReserve(Agent a)
        {
            if (!Agents.Remove(a)) return;
            byId.Remove(a.Id);
            Initial[a.Team]--;
            Reserves[a.Team].Add(a.Troop.Id);
        }

        /// <summary>返回存活且未离场的指定队伍战斗员。</summary>
        public List<Agent> Alive(int team)
        {
            var list = new List<Agent>();
            foreach (var a in Agents)
                if (a.Team == team && a.Alive && !a.Gone) list.Add(a);
            return list;
        }

        /// <summary>零分配统计指定队伍存活战斗员人数。</summary>
        public int CountAlive(int team, bool excludeRouted = false)
        {
            int cnt = 0;
            foreach (var a in Agents)
                if (a.Team == team && a.Alive && !a.Gone && (!excludeRouted || !a.Routed)) cnt++;
            return cnt;
        }

        /// <summary>战斗员脚底 Y（骑乘时为马鞍高度）。</summary>
        public double OriginY(Agent a)
        {
            if (!AgentOps.Mounted(a)) return a.Y;
            var s = GetSaddle(a.Mount!.Kind);
            return a.Y + s.Py;
        }

        /// <summary>推进一个物理帧（dt 秒）。</summary>
        public void Step(double dt)
        {
            insideStep = true;
            try
            {
                SyncWallLadders();
                Events.Clear();
                if (Deploying)
                {
                    foreach (var a in Agents)
                    {
                        if (!a.Alive || a.Gone) continue;
                        a.Input.Attack = null;
                        a.Input.Kick = a.Input.Bash = false;
                        ApplyInput(a, dt);
                        Move(a, dt);
                    }
                    Grid.Build(Agents);
                    Separate(true);
                    Settle();
                    Grid.Build(Agents);
                    Moba?.Fog.Update(this, dt, force: !(Moba?.Fog.Initialized ?? true));
                    return;
                }
                Time += dt;
                foreach (var a in Agents)
                {
                    if (a.Gone) continue;
                    a.SinceHit += dt;
                    if (a.Alive) ApplyInput(a, dt);
                    else if (a.Action is DeadAction da) da.T += dt;
                    if (a.LooseMount != null) RunLoose(a, dt);
                }
                foreach (var a in Agents)
                    if (a.Alive && !a.Gone) Move(a, dt);
                Grid.Build(Agents);
                Separate();
                Settle();
                foreach (var a in Agents)
                    if (a.Alive && !a.Gone) ResolveActions(a, dt);
                StepProjectiles(dt);
                StepMoba(dt);
                if (Boss != null) StepBoss();
                UpdateBanners();
                Specials();
                UpdateMorale(dt);
                if (IsExpedition && Time >= 180 - 1e-7) ResolveTimeout();
                Reinforce();
                Grid.Build(Agents);
            }
            finally
            {
                insideStep = false;
            }
        }

        static bool IsShieldGuardian(Agent a)
            => a.Troop.Id is "kd_guard" or "cl_guardian" or "kd_bulwark" or "cl_bulwark";

        static bool IsSiegeHammer(Agent a)
            => a.Troop.Id is "kd_hammer" or "cl_crusher";

        static bool IsBushAssassin(Agent a)
            => a.Troop.Id is "kd_swordsman" or "cl_berserker";

        static bool IsAntiCavSpear(Agent a)
            => a.Troop.Id is "kd_spearman" or "kd_halberdier" or "cl_pikeman" or "cl_halberdier";

        private double DamageStructure(MobaStructure s, double dmg, int attackerId)
        {
            if (Moba == null || s.Destroyed) return 0.0;
            double actual = Math.Max(4.0, Math.Round(dmg));
            s.Hp = Math.Max(0.0, s.Hp - actual);
            bool destroyed = s.Hp <= 0.0;
            EmitExternal(new StructureHitEvent
            {
                StructureId = s.Id, Team = s.Team, AttackerId = attackerId,
                Damage = actual, Hp = s.Hp, MaxHp = s.MaxHp,
                Destroyed = destroyed, IsCrystal = s.IsCrystal,
                X = s.Cx, Y = Terrain?.Height(s.Cx, s.Cz) ?? 0, Z = s.Cz,
            });
            if (Moba != null && (uint)(1 - s.Team) < (uint)Moba.TeamStats.Length)
            {
                if (s.IsCrystal) Moba.TeamStats[1 - s.Team].KeepDamage += actual;
                else if (destroyed) Moba.TeamStats[1 - s.Team].TowersDestroyed++;
            }
            if (destroyed)
            {
                int atkTeam = 1 - s.Team;
                Moba.AddMerit(atkTeam, 28.0);
                if ((uint)atkTeam < (uint)Moba.Economy.Length)
                {
                    Moba.Economy[atkTeam].Gold += 55.0;
                    Moba.Economy[atkTeam].TotalGoldEarned += 55.0;
                    Moba.TeamStats[atkTeam].GoldEarned = Moba.Economy[atkTeam].TotalGoldEarned;
                }
                if (s.IsCrystal && Winner == null) Winner = atkTeam;
            }
            return actual;
        }

        /// <summary>战争机器主炮爆炸结算：对爆炸半径内敌军造成范围钝伤与击倒/惊马，对射程内敌方防御塔/核心主堡造成破甲重创。</summary>
        public (int unitHits, int unitKills, bool hitStruct) ApplyWarMachineShell(
            int team, double tx, double tz, double radius, double unitDmg, double structDmg)
        {
            if (Winner.HasValue || team < 0 || team > 1) return (0, 0, false);
            int hits = 0, kills = 0;
            double r2 = radius * radius;
            foreach (var e in Agents.ToArray())
            {
                if (!e.Alive || e.Gone || e.Team == team) continue;
                double d2 = (e.X - tx) * (e.X - tx) + (e.Z - tz) * (e.Z - tz);
                if (d2 > r2) continue;
                hits++;
                bool wasAlive = e.Alive;
                double falloff = 0.50 + 0.50 * (1.0 - Math.Sqrt(d2) / Math.Max(0.1, radius));
                Damage(e, unitDmg * falloff, DamageType.Blunt, null, HitPart.Body, HitKind.Bump, 0.45, tx, e.Y + 0.9, tz, crush: true);
                if (wasAlive && !e.Alive) kills++;
                else if (e.Alive)
                {
                    if (AgentOps.Mounted(e)) Rear(e);
                    else KnockDown(e, 1.1);
                }
            }

            bool hitStruct = false;
            if (Moba != null)
            {
                foreach (var st in Moba.Structures)
                {
                    if (st.Destroyed || st.Team == team) continue;
                    double d = Math.Sqrt((st.Cx - tx) * (st.Cx - tx) + (st.Cz - tz) * (st.Cz - tz));
                    if (d <= radius + st.Radius)
                    {
                        double sMul = st.Shielded(Moba) ? (st.IsCrystal ? 0.40 : 0.55) : 1.0;
                        DamageStructure(st, structDmg * sMul, 0);
                        hitStruct = true;
                    }
                }
            }
            return (hits, kills, hitStruct);
        }

        /// <summary>尝试触发重锤手震地破甲冲击波（破甲 45% 并额外重创防御塔）。</summary>
        private void TryHammerSlam(Agent a, double cx, double cz, MobaStructure? hitSt)
        {
            if (Moba == null || !IsSiegeHammer(a) || Time < a.SlamCooldownUntil) return;
            a.SlamCooldownUntil = Time + 6.5;
            const double R = 4.4;
            int hitCount = 0;
            foreach (var e in Agents.ToArray())
            {
                if (!e.Alive || e.Gone || e.Team == a.Team) continue;
                double d2 = (e.X - cx) * (e.X - cx) + (e.Z - cz) * (e.Z - cz);
                if (d2 > R * R) continue;
                e.ArmorShredUntil = Math.Max(e.ArmorShredUntil, Time + 5.0);
                Damage(e, 22.0, DamageType.Blunt, a, HitPart.Body, HitKind.Blunt, 0.2, crush: false);
                if (e.Alive && !AgentOps.Mounted(e)) Stagger(e, 0.45, false);
                hitCount++;
            }
            bool hitStruct = false;
            if (hitSt != null && !hitSt.Destroyed)
            {
                double sMul = hitSt.Shielded(Moba) ? (hitSt.IsCrystal ? 0.35 : 0.50) : 1.0;
                if (Time >= MobaState.RushStep2) sMul *= 1.35;
                DamageStructure(hitSt, 95.0 * sMul, a.Id);
                hitStruct = true;
            }
            Events.Add(new HammerSlamEvent
            {
                AttackerId = a.Id,
                X = cx,
                Y = Terrain?.Height(cx, cz) ?? a.Y,
                Z = cz,
                Radius = R,
                HitCount = hitCount,
                HitStructure = hitStruct,
            });
        }

        /// <summary>指挥官军功王牌技：传入坐标则严格轰击手选预判点（无自动吸敌），未传坐标则自动锁最密集敌群/建筑。</summary>
        public bool TryCastUltimate(int team, double? targetX = null, double? targetZ = null)
        {
            if (Moba == null || Winner != null || team < 0 || team > 1) return false;
            if (Moba.Merit[team] < MobaState.UltimateCost) return false;

            double tx = 0.0, tz = 0.0;
            bool useCustom = targetX.HasValue && targetZ.HasValue && double.IsFinite(targetX.Value) && double.IsFinite(targetZ.Value);
            if (useCustom)
            {
                tx = targetX!.Value;
                tz = targetZ!.Value;
            }
            else
            {
                int bestScore = -1;
                foreach (var e in Agents)
                {
                    if (!e.Alive || e.Gone || e.Routed || e.Team == team) continue;
                    int near = 0;
                    foreach (var o in Agents)
                    {
                        if (!o.Alive || o.Gone || o.Team == team) continue;
                        if ((o.X - e.X) * (o.X - e.X) + (o.Z - e.Z) * (o.Z - e.Z) <= 10.0 * 10.0) near++;
                    }
                    if (near > bestScore) { bestScore = near; tx = e.X; tz = e.Z; }
                }
                if (bestScore <= 0)
                {
                    foreach (var st in Moba.Structures)
                    {
                        if (!st.Destroyed && st.Team != team) { tx = st.Cx; tz = st.Cz; break; }
                    }
                }
            }

            Moba.Merit[team] -= MobaState.UltimateCost;
            Moba.TeamStats[team].MeritSpent += MobaState.UltimateCost;
            Moba.TeamStats[team].UltimatesCast++;
            // 对称排位双方一致；单机模式（StandardSinglePlayer）下红方 AI 用明确的让分值
            bool aiHandicap = Moba.RuleMode == MobaRuleMode.StandardSinglePlayer && team == 1;
            double R = aiHandicap ? MobaState.SkybladeRadiusAi : MobaState.SkybladeRadius;
            double unitRaw = aiHandicap ? MobaState.SkybladeUnitDmgAi : MobaState.SkybladeUnitDmg;   // 中心值，边缘按距离衰减到 45%
            double structRaw = aiHandicap ? MobaState.SkybladeStructDmgAi : MobaState.SkybladeStructDmg;
            int hitCount = 0;
            foreach (var e in Agents.ToArray())
            {
                if (!e.Alive || e.Gone) continue;
                double d2 = (e.X - tx) * (e.X - tx) + (e.Z - tz) * (e.Z - tz);
                if (d2 > R * R) continue;
                if (e.Team == team)
                {
                    // 天威护佑：范围内友军获得疾风、护盾与战地回血
                    e.HasteUntil = Math.Max(e.HasteUntil, Time + 5.0);
                    e.ShieldBonusHp = Math.Max(e.ShieldBonusHp, 35.0);
                    e.ShieldBonusUntil = Math.Max(e.ShieldBonusUntil, Time + 6.0);
                    e.Hp = Math.Min(e.MaxHp, e.Hp + 20.0);
                    continue;
                }
                hitCount++;
                bool wasAlive = e.Alive;
                e.ArmorShredUntil = Math.Max(e.ArmorShredUntil, Time + 5.0);
                double falloff = 0.45 + 0.55 * (1.0 - Math.Sqrt(d2) / R);
                Damage(e, unitRaw * falloff, DamageType.Blunt, null, HitPart.Body, HitKind.Bump, 0.5, tx, e.Y + 1.0, tz, crush: true);
                if (wasAlive && !e.Alive) Moba.TeamStats[team].UltimateKills++;
                if (e.Alive)
                {
                    if (AgentOps.Mounted(e)) Rear(e);
                    else KnockDown(e, 1.4);
                }
            }

            bool hitStruct = false;
            foreach (var st in Moba.Structures)
            {
                if (st.Destroyed || st.Team == team) continue;
                double d = Math.Sqrt((st.Cx - tx) * (st.Cx - tx) + (st.Cz - tz) * (st.Cz - tz));
                if (d <= R + st.Radius)
                {
                    double sMul = st.Shielded(Moba) ? (st.IsCrystal ? 0.35 : 0.50) : 1.0;
                    if (Time >= MobaState.RushStep2) sMul *= 1.35;
                    DamageStructure(st, structRaw * sMul, 0);
                    hitStruct = true;
                }
            }

            // 天剑打断：双方皆可用天剑劈向预警红圈或巨神核心打断蓄力，打断者获全军护盾 + 返奖 +40 军功 + 80 军费赏金
            if (Moba.ColossusChanneling)
            {
                double dBoss2 = (Moba.ColossusX - tx) * (Moba.ColossusX - tx) + (Moba.ColossusZ - tz) * (Moba.ColossusZ - tz);
                double dTele2 = (Moba.ColossusTargetX - tx) * (Moba.ColossusTargetX - tx) + (Moba.ColossusTargetZ - tz) * (Moba.ColossusTargetZ - tz);
                double cutB = R + 14.0;
                double cutT = R + Moba.ColossusRadius + 6.0;
                if (dBoss2 <= cutB * cutB || dTele2 <= cutT * cutT)
                {
                    Moba.ColossusChanneling = false;
                    Moba.ColossusInterruptCount++;
                    if (Moba.TeamStats != null) Moba.TeamStats[team].ColossusInterrupts++;
                    Moba.ColossusInterruptUntil = Time + 12.0;
                    Moba.ColossusNextCastTime = Time + 110.0;
                    Moba.ColossusLastInterruptAt = Time;
                    const int bonus = 40;
                    Moba.AddMerit(team, bonus);
                    Moba.Economy[team].Gold += 80.0;
                    Moba.Economy[team].TotalGoldEarned += 80.0;
                    if (Moba.TeamStats != null) Moba.TeamStats[team].GoldEarned = Moba.Economy[team].TotalGoldEarned;

                    // 成功打断巨神：全图己军振奋（疾风+护盾）并对预警圈周边敌军施加反震破甲
                    foreach (var u in Agents.ToArray())
                    {
                        if (!u.Alive || u.Gone || u.Routed) continue;
                        if (u.Team == team)
                        {
                            u.HasteUntil = Math.Max(u.HasteUntil, Time + 4.0);
                            u.ShieldBonusHp = Math.Max(u.ShieldBonusHp, 18.0);
                            u.ShieldBonusUntil = Math.Max(u.ShieldBonusUntil, Time + 5.0);
                        }
                        else
                        {
                            double sd2 = (u.X - Moba.ColossusTargetX) * (u.X - Moba.ColossusTargetX)
                                       + (u.Z - Moba.ColossusTargetZ) * (u.Z - Moba.ColossusTargetZ);
                            if (sd2 <= 16.0 * 16.0)
                            {
                                u.ArmorShredUntil = Math.Max(u.ArmorShredUntil, Time + 5.0);
                                Damage(u, 22.0, DamageType.Blunt, null, HitPart.Body, HitKind.Bump, 0.35, Moba.ColossusTargetX, u.Y + 0.8, Moba.ColossusTargetZ, crush: true);
                            }
                        }
                    }

                    EmitExternal(new ColossusInterruptEvent
                    {
                        X = Moba.ColossusTargetX,
                        Z = Moba.ColossusTargetZ,
                        BonusMerit = bonus,
                    });
                }
            }

            EmitExternal(new CommanderUltimateEvent
            {
                Team = team,
                X = tx,
                Z = tz,
                Radius = R,
                HitCount = hitCount,
                HitStructure = hitStruct,
            });
            return true;
        }

        private Agent? SpawnMobaUnit(string tid, double sx, double sz, double yaw, int lane, bool isLaneMinion = false)
        {
            double x = sx, z = sz;
            if (!(Terrain?.Passable(x, z, 0, false, false) ?? true))
            {
                for (double r = 1.0; r <= 4.0; r += 1.0)
                {
                    bool found = false;
                    for (int k = 0; k < 8; k++)
                    {
                        double a = k * (Math.PI * 0.25);
                        double cx = sx + Math.Cos(a) * r, cz = sz + Math.Sin(a) * r;
                        if (Terrain?.Passable(cx, cz, 0, false, false) ?? true) { x = cx; z = cz; found = true; break; }
                    }
                    if (found) break;
                }
            }
            var sp = Spawn(tid, x, z, yaw);
            sp.MobaLane = lane;
            sp.IsLaneMinion = isLaneMinion;
            sp.MobaSquad = Groups.MobaSquadForTroop(sp.Troop.Id, sp.Troop.Role);
            sp.Morale = 88.0;
            sp.FormationBlock = isLaneMinion ? -1 : Deploy.BlockFor(Plan, sp, true);
            EmitExternal(new SpawnEvent { AgentId = sp.Id });
            return sp;
        }

        /// <summary>轻 RTS 核心造兵接口：消耗军费并按当前科技阶在指定分路出兵，全权归编组调遣。</summary>
        public bool TryTrainUnit(int team, string kind, int lane)
        {
            if (Moba == null || Winner != null || team < 0 || team > 1) return false;
            if (kind is not ("siege" or "spear" or "raid" or "archer")) return false;

            var eco = Moba.Economy[team];
            var loadout = Moba.Loadouts != null && team < Moba.Loadouts.Length ? Moba.Loadouts[team] : null;
            var recipe = TeamEconomy.GetTrainRecipe(team, kind, eco.TechTier, loadout);
            int aliveCount = CountAlive(team, excludeRouted: true);
            if (eco.Gold < recipe.Cost) return false;
            if (aliveCount + recipe.TroopIds.Length > TeamEconomy.PopCap) return false;

            lane = lane < 0 ? -1 : 1;
            eco.Gold -= recipe.Cost;
            eco.TotalGoldSpent += recipe.Cost;
            eco.UnitsTrained += recipe.TroopIds.Length;
            Moba.TeamStats[team].GoldSpent = eco.TotalGoldSpent;
            Moba.TeamStats[team].UnitsTrained = eco.UnitsTrained;
            Moba.TeamStats[team].ReinforcementsCalled++;

            // 选择己方该路最靠前未毁防御塔后方 5 码集结；全破则落在主堡前侧 8 码
            MobaStructure? anchor = null;
            foreach (var st in Moba.Structures)
            {
                if (st.Destroyed || st.Team != team || st.IsCrystal || st.Lane != lane) continue;
                if (anchor == null || st.Tier < anchor.Tier) anchor = st;
            }
            double sx, sz;
            if (anchor != null)
            {
                sx = anchor.Cx;
                sz = anchor.Cz + (team == 0 ? 5.0 : -5.0);
            }
            else
            {
                var kp = Moba.KeepOf(team);
                double baseX = kp?.Cx ?? 0.0;
                double baseZ = kp?.Cz ?? (team == 0 ? 49.0 : -49.0);
                sx = baseX + (lane < 0 ? 7.5 : -7.5);
                sz = baseZ + (team == 0 ? -8.0 : 8.0);
            }

            double yaw = team == 0 ? 0.0 : Math.PI;
            double fwd = team == 0 ? -1.0 : 1.0;
            (double ox, double oz)[] offs = { (0.0, fwd * 0.8), (-1.4, -fwd * 0.8), (1.4, -fwd * 0.8) };
            int spawned = 0;
            for (int i = 0; i < recipe.TroopIds.Length; i++)
            {
                if (aliveCount >= TeamEconomy.PopCap) break;
                var o = offs[i % offs.Length];
                SpawnMobaUnit(recipe.TroopIds[i], sx + o.ox, sz + o.oz, yaw, lane, isLaneMinion: false);
                aliveCount++;
                spawned++;
            }

            if (spawned > 0)
            {
                Moba.Fog.Update(this, 0.0, force: true);
                EmitExternal(new UnitTrainedEvent
                {
                    Team = team,
                    Lane = lane,
                    TechTier = eco.TechTier,
                    Count = spawned,
                    Kind = kind,
                    Cost = recipe.Cost,
                    X = sx,
                    Z = sz,
                });
                EmitExternal(new ReinforceSummonEvent
                {
                    Team = team,
                    Kind = kind,
                    Lane = lane,
                    X = sx,
                    Z = sz,
                    Count = spawned,
                });
            }
            return spawned > 0;
        }

        /// <summary>轻 RTS 科技升本（T1→T2→T3）：扣除军费并开启研究倒计时。</summary>
        public bool TryUpgradeTech(int team)
        {
            if (Moba == null || Winner != null || team < 0 || team > 1) return false;
            var eco = Moba.Economy[team];
            if (eco.TechTier >= 3 || eco.UpgradingTech) return false;
            double cost = eco.NextTechCost();
            double dur = eco.NextTechDuration();
            if (cost <= 0.0 || eco.Gold < cost) return false;

            eco.Gold -= cost;
            eco.TotalGoldSpent += cost;
            Moba.TeamStats[team].GoldSpent = eco.TotalGoldSpent;
            eco.UpgradingTech = true;
            eco.TechUpgradeTotal = dur;
            eco.TechUpgradeRemaining = dur;

            EmitExternal(new TechUpgradeEvent
            {
                Team = team,
                NewTier = eco.TechTier + 1,
                Started = true,
            });
            return true;
        }

        /// <summary>兼容性入口：在轻 RTS 模式下统一转调军费造兵（不走免费/军功白嫖）。</summary>
        public bool TrySummonReinforcement(int team, string kind, int lane) => TryTrainUnit(team, kind, lane);

        private bool IsLaneOpenToKeep(int attackerTeam, int lane)
        {
            if (Moba == null) return false;
            int defTeam = 1 - attackerTeam;
            foreach (var s in Moba.Structures)
                if (!s.Destroyed && s.Team == defTeam && !s.IsCrystal && s.Lane == lane) return false;
            return true;
        }

        private void StepMoba(double dt)
        {
            if (Moba == null) return;

            // 0) 刷新双边真战争迷雾 + 对称军功自然充能 + 主堡解盾监测
            Moba.Fog.Update(this, dt);
            Moba.AddMerit(0, dt * MobaState.PassiveMeritPerSec);
            Moba.AddMerit(1, dt * MobaState.PassiveMeritPerSec);
            for (int t = 0; t <= 1; t++)
            {
                var kp = Moba.KeepOf(t);
                if (Moba.KeepWasShielded[t] && kp != null && !kp.Destroyed && !kp.Shielded(Moba))
                {
                    Moba.KeepWasShielded[t] = false;
                    Events.Add(new KeepUnshieldedEvent { Team = t, X = kp.Cx, Z = kp.Cz });
                }
            }
            var keep0 = Moba.KeepOf(0);
            var keep1 = Moba.KeepOf(1);

            // 1) 状态清理 + 己方半场/泉水安全区续航 + 草丛隐身判定（距敌 4.5 码或同草丛才破隐）
            foreach (var a in Agents)
            {
                if (!a.Alive || a.Gone) continue;
                if (Time > a.ShieldBonusUntil) a.ShieldBonusHp = 0.0;
                if (a.ArmorShredUntil >= 0.0 && Time > a.ArmorShredUntil) a.ArmorShredUntil = -1.0;
                if (a.RootedUntil >= 0.0 && Time > a.RootedUntil) a.RootedUntil = -1.0;
                if (a.KillSurgeUntil >= 0.0 && Time > a.KillSurgeUntil) a.KillSurgeUntil = -1.0;

                var myKeep = a.Team == 0 ? keep0 : keep1;
                if (myKeep != null && !myKeep.Destroyed && Time - a.LastCombatTime > 3.0)
                {
                    double kd2 = (a.X - myKeep.Cx) * (a.X - myKeep.Cx) + (a.Z - myKeep.Cz) * (a.Z - myKeep.Cz);
                    if (kd2 <= 10.5 * 10.5 && a.Hp < a.MaxHp)
                        a.Hp = Math.Min(a.MaxHp, a.Hp + 8.0 * dt);
                }
                bool inSafeHalf = a.Team == 0 ? a.Z > 10.0 : a.Z < -10.0;
                if (!a.IsLaneMinion && !a.Routed && inSafeHalf && Time - a.LastCombatTime >= 5.0 && a.Hp < a.MaxHp)
                    a.Hp = Math.Min(a.MaxHp, a.Hp + 3.5 * dt);

                bool inAnyBush = false;
                MobaBushZone? curBush = null;
                foreach (var bz in Moba.Bushes)
                {
                    if (bz.Contains(a.X, a.Z)) { inAnyBush = true; curBush = bz; break; }
                }
                a.InBush = inAnyBush;
                if (!inAnyBush || (Time - a.LastCombatTime) <= 1.35 || a.Action.Kind is "attack" or "draw" or "release" or "kick" or "bash")
                {
                    a.Stealthed = false;
                    continue;
                }

                bool spotted = false;
                foreach (var e in Grid.Near(a.X, a.Z, 8.2))
                {
                    if (!e.Alive || e.Gone || e.Team == a.Team) continue;
                    double d2 = (e.X - a.X) * (e.X - a.X) + (e.Z - a.Z) * (e.Z - a.Z);
                    if (d2 <= 4.5 * 4.5 || (curBush != null && curBush.Contains(e.X, e.Z)))
                    { spotted = true; break; }
                }
                a.Stealthed = !spotted;
                if (a.Stealthed) a.AmbushReadyUntil = Time + 2.6;
            }

            // 1.5) 单机自动对战的两路小兵。战役和对称排位不启用。
            if (Moba.AutoWaveEnabled && Winner == null && Time >= Moba.NextWaveTime)
            {
                Moba.WaveCount++;
                Moba.NextWaveTime += Moba.WaveInterval;
                bool anyExtraGuard = false;
                for (int team = 0; team <= 1; team++)
                {
                    var kp = team == 0 ? keep0 : keep1;
                    if (kp == null || kp.Destroyed) continue;
                    int aliveCount = CountAlive(team, excludeRouted: false);
                    int myTowers = Moba.AliveTowers(team), foeTowers = Moba.AliveTowers(1 - team);
                    bool disadvantaged = myTowers < foeTowers;
                    double yaw = team == 0 ? 0.0 : Math.PI;
                    double baseZ = team == 0 ? 41.5 : -41.5;
                    foreach (int lane in new[] { -1, 1 })
                    {
                        double baseX = lane == -1 ? 5.5 : -5.5;
                        string guardId = team == 0 ? "kd_guard" : "cl_guardian";
                        string meleeId = team == 0 ? "kd_footman" : "cl_warrior";
                        string archId = team == 0 ? "kd_archer" : "cl_hunter";

                        var batch = new List<(string tid, double ox, double oz)>
                        {
                            (meleeId,  0.8, 0.0),
                            (archId,  -0.6, team == 0 ? 1.8 : -1.8),
                        };
                        if (disadvantaged || IsLaneOpenToKeep(team, lane))
                        {
                            batch.Add((guardId, 0.0, team == 0 ? -1.4 : 1.4));
                            anyExtraGuard = true;
                        }

                        foreach (var item in batch)
                        {
                            if (aliveCount >= TeamEconomy.PopCap) break;
                            SpawnMobaUnit(item.tid, baseX + item.ox, baseZ + item.oz, yaw, lane, isLaneMinion: true);
                            aliveCount++;
                        }
                    }
                }
                Events.Add(new WaveSpawnEvent { WaveNumber = Moba.WaveCount, HasSiege = anyExtraGuard });
            }

            // 2) 3 处可争夺资源据点 / 视野哨塔（取消白嫖刷兵、取消全图加攻与白送巨龙）
            for (int i = 0; i < Moba.CapturePoints.Count; i++)
            {
                var cp = Moba.CapturePoints[i];
                int c0 = 0, c1 = 0;
                double r2 = cp.Radius * cp.Radius;
                foreach (var a in Grid.Near(cp.Cx, cp.Cz, cp.Radius + 0.6))
                {
                    if (!a.Alive || a.Gone || a.Routed) continue;
                    if ((a.X - cp.Cx) * (a.X - cp.Cx) + (a.Z - cp.Cz) * (a.Z - cp.Cz) <= r2)
                    {
                        if (a.Team == 0) c0++; else c1++;
                    }
                }
                double rate = dt / Math.Max(1.0, cp.CaptureSeconds);
                if (c0 > c1)
                {
                    cp.Progress = Math.Max(-1.0, cp.Progress - rate);
                    if (cp.Progress <= -1.0 && cp.Owner != 0)
                        OnCapturePointTaken(cp, 0);
                }
                else if (c1 > c0)
                {
                    cp.Progress = Math.Min(1.0, cp.Progress + rate);
                    if (cp.Progress >= 1.0 && cp.Owner != 1)
                        OnCapturePointTaken(cp, 1);
                }

                if (cp.Id == "center")
                {
                    Moba.Altar.Owner = cp.Owner;
                    Moba.Altar.Progress = cp.Progress;
                }
            }

            // 3) 双边军费产出 + 维护费阶梯防滚雪球 + 科技升级倒计时 + 10 分钟决胜总攻加速
            bool lateBoost = Time >= MobaState.RushStart;
            if (!Moba.SuddenEscalationTriggered && Time >= MobaState.RushStep2)
                Moba.SuddenEscalationTriggered = true;

            for (int team = 0; team <= 1; team++)
            {
                var eco = Moba.Economy[team];
                int alive = CountAlive(team, excludeRouted: true);
                eco.UpkeepLevel = alive > TeamEconomy.UpkeepTier2Pop ? 2 : alive > TeamEconomy.UpkeepTier1Pop ? 1 : 0;
                double upkeepMul = eco.UpkeepMultiplier(alive, lateBoost);
                double rawInc = TeamEconomy.BaseIncomePerSec;
                for (int ci = 0; ci < Moba.CapturePoints.Count; ci++)
                {
                    if (Moba.CapturePoints[ci].Owner == team)
                        rawInc += Moba.CapturePoints[ci].IncomePerSec;
                }
                double netInc = rawInc * upkeepMul * (lateBoost ? 1.4 : 1.0) * Moba.IncomeScale;
                eco.LastNetIncomePerSec = netInc;
                if (Winner == null)
                {
                    eco.Gold += netInc * dt;
                    eco.TotalGoldEarned += netInc * dt;
                    Moba.TeamStats[team].GoldEarned = eco.TotalGoldEarned;
                }

                if (eco.UpgradingTech && Winner == null)
                {
                    eco.TechUpgradeRemaining -= dt;
                    if (eco.TechUpgradeRemaining <= 0.0)
                    {
                        eco.UpgradingTech = false;
                        eco.TechUpgradeRemaining = 0.0;
                        if (eco.TechTier < 3) eco.TechTier++;
                        Moba.TeamStats[team].TechTierReached = Math.Max(Moba.TeamStats[team].TechTierReached, eco.TechTier);
                        Events.Add(new TechUpgradeEvent
                        {
                            Team = team,
                            NewTier = eco.TechTier,
                            Started = false,
                        });
                    }
                }
            }

            // 4) 自动攻击防御外塔与核心主堡（优先锁稳盾卫抗塔嘲讽并授予抗塔护盾）
            foreach (var s in Moba.Structures)
            {
                if (s.Destroyed)
                {
                    if (s.IsCrystal && Winner == null) Winner = 1 - s.Team;
                    continue;
                }
                s.CooldownLeft = Math.Max(0.0, s.CooldownLeft - dt);
                if (s.CooldownLeft > 0.0) continue;

                Agent? target = null;
                if (s.LastTargetId != 0 && byId.TryGetValue(s.LastTargetId, out var prevT)
                    && prevT.Alive && !prevT.Gone && !prevT.Stealthed && prevT.Team != s.Team)
                {
                    double pd2 = (prevT.X - s.Cx) * (prevT.X - s.Cx) + (prevT.Z - s.Cz) * (prevT.Z - s.Cz);
                    if (pd2 <= s.Range * s.Range) target = prevT;
                }

                Agent? tankInRange = null;
                double td2Best = s.Range * s.Range;
                if (target == null || !IsShieldGuardian(target))
                {
                    foreach (var e in Grid.Near(s.Cx, s.Cz, s.Range + 0.5))
                    {
                        if (!e.Alive || e.Gone || e.Team == s.Team || e.Stealthed || !IsShieldGuardian(e)) continue;
                        double d2 = (e.X - s.Cx) * (e.X - s.Cx) + (e.Z - s.Cz) * (e.Z - s.Cz);
                        if (d2 <= td2Best) { td2Best = d2; tankInRange = e; }
                    }
                    if (tankInRange != null) target = tankInRange;
                }

                if (target == null)
                {
                    double bestScore = double.PositiveInfinity;
                    foreach (var e in Grid.Near(s.Cx, s.Cz, s.Range + 0.5))
                    {
                        if (!e.Alive || e.Gone || e.Team == s.Team || e.Stealthed) continue;
                        double d2 = (e.X - s.Cx) * (e.X - s.Cx) + (e.Z - s.Cz) * (e.Z - s.Cz);
                        if (d2 > s.Range * s.Range) continue;
                        double prio = (IsSiegeHammer(e) || e.Troop.Role == Role.Archer) ? 10000.0 : 0.0;
                        if (d2 + prio < bestScore) { bestScore = d2 + prio; target = e; }
                    }
                }
                if (target == null) { s.LastTargetId = 0; continue; }

                bool swappedOrNewTank = s.LastTargetId != target.Id && IsShieldGuardian(target);
                s.LastTargetId = target.Id;
                if (swappedOrNewTank && Time >= target.TauntCooldownUntil)
                {
                    target.TauntCooldownUntil = Time + 5.0;
                    target.ShieldBonusHp = Math.Max(target.ShieldBonusHp, 28.0);
                    target.ShieldBonusUntil = Math.Max(target.ShieldBonusUntil, Time + 4.5);
                    Events.Add(new TowerTauntEvent
                    {
                        GuardianId = target.Id,
                        StructureId = s.Id,
                        X = target.X,
                        Y = OriginY(target) + 1.1,
                        Z = target.Z,
                    });
                }

                s.CooldownLeft = s.Cooldown;
                double rawShot = s.Damage;
                if (AgentOps.HasShield(target) || target.Troop.Special == "bulwark" || IsShieldGuardian(target))
                    rawShot *= 0.50;

                double dmg = Math.Round(rawShot);
                if (target.ShieldBonusHp > 0.0 && Time <= target.ShieldBonusUntil)
                {
                    double absorb = Math.Min(target.ShieldBonusHp, dmg);
                    target.ShieldBonusHp -= absorb;
                    dmg -= absorb;
                }
                target.Hp -= dmg;
                target.SinceHit = 0;
                target.LastCombatTime = Time;
                double towerTopY = (Terrain?.Height(s.Cx, s.Cz) ?? 1.4) + (s.IsCrystal ? 6.8 : (s.Tier == 2 ? 6.5 : 5.8));
                Events.Add(new TowerShotEvent
                {
                    StructureId = s.Id, Team = s.Team, TargetId = target.Id, Damage = dmg,
                    FromX = s.Cx, FromY = towerTopY, FromZ = s.Cz,
                    ToX = target.X, ToY = OriginY(target) + 1.1, ToZ = target.Z,
                });
                bool killed = target.Hp <= 0.0;
                Events.Add(new HitEvent
                {
                    Attacker = 0, Target = target.Id, Damage = dmg, Part = HitPart.Body, Kind = HitKind.Pierce,
                    X = target.X, Y = OriginY(target) + 1.1, Z = target.Z, Killed = killed, SpeedBonus = 0, Crush = false
                });
                if (killed) Kill(target, null);
            }

            // 5) 黑曜熔岩巨神（中立限时战略天灾目标）
            StepColossus(dt);
        }

        private void OnCapturePointTaken(RtsCapturePoint cp, int team)
        {
            if (Moba == null) return;
            cp.Owner = team;
            Moba.Economy[team].Gold += 15.0;
            Moba.Economy[team].TotalGoldEarned += 15.0;
            Moba.TeamStats[team].GoldEarned = Moba.Economy[team].TotalGoldEarned;
            Moba.TeamStats[team].CapturePointsTaken++;
            Moba.AddMerit(team, MobaState.CaptureMerit);

            Events.Add(new CapturePointEvent
            {
                PointId = cp.Id,
                PointName = cp.Name,
                Team = team,
                X = cp.Cx,
                Z = cp.Cz,
            });
            if (cp.Id == "center")
            {
                Moba.Altar.Owner = team;
                Moba.TeamStats[team].AltarCaptures++;
                Events.Add(new AltarCaptureEvent { Team = team, X = cp.Cx, Z = cp.Cz });
            }
            Moba.Fog.Update(this, 0.0, force: true);
        }

        /// <summary>推进黑曜熔岩巨神（中立限时战略目标）：120s 觉醒，蓄力重砸人较多一方密集阵地，双方皆可用天剑打断并获赏。</summary>
        private void StepColossus(double dt)
        {
            if (Moba == null) return;
            if (Winner != null)
            {
                Moba.ColossusChanneling = false;
                return;
            }
            if (!Moba.ColossusAwakened && Time >= 120.0)
            {
                Moba.ColossusAwakened = true;
                Events.Add(new ColossusAwakenEvent
                {
                    X = Moba.ColossusX,
                    Z = Moba.ColossusZ,
                    Wave = Math.Max(1, Moba.WaveCount),
                });
            }
            if (!Moba.ColossusAwakened) return;

            if (Moba.ColossusChanneling)
            {
                if (Time >= Moba.ColossusImpactTime)
                {
                    double tx = Moba.ColossusTargetX, tz = Moba.ColossusTargetZ, r = Moba.ColossusRadius;
                    // 按距砸心距离升序排列，前 8 名吃满重砸与击倒，第 9 名起受余波轻伤不击倒，收敛团战砸地极端波动
                    var victims = new List<(Agent agent, double d2)>();
                    foreach (var e in Agents)
                    {
                        if (!e.Alive || e.Gone) continue;
                        double d2 = (e.X - tx) * (e.X - tx) + (e.Z - tz) * (e.Z - tz);
                        if (d2 <= r * r) victims.Add((e, d2));
                    }
                    victims.Sort((a, b) => a.d2.CompareTo(b.d2));
                    int hits = 0;
                    for (int vi = 0; vi < victims.Count; vi++)
                    {
                        var e = victims[vi].agent;
                        if (!e.Alive || e.Gone) continue;
                        hits++;
                        bool coreHit = vi < 8;
                        Damage(e, coreHit ? 36.0 : 20.0, DamageType.Blunt, null, HitPart.Body, HitKind.Bump, 0.35, tx, e.Y + 0.6, tz, crush: coreHit);
                        if (coreHit && e.Alive) KnockDown(e, 0.9);
                    }
                    Moba.ColossusChanneling = false;
                    Moba.ColossusLastStrikeAt = Time;
                    Moba.ColossusNextCastTime = Time + 110.0;
                    Events.Add(new ColossusStrikeEvent
                    {
                        X = tx,
                        Z = tz,
                        Radius = r,
                        HitCount = hits,
                    });
                }
                return;
            }

            if (Time >= Moba.ColossusNextCastTime && Time >= Moba.ColossusInterruptUntil)
            {
                int pop0 = CountAlive(0, excludeRouted: true);
                int pop1 = CountAlive(1, excludeRouted: true);
                // 人数多的一方挨砸（反滚雪球）；人数相同时按施法时间轮流，不再永远砸玩家
                int targetTeam = pop0 > pop1 ? 0 : pop1 > pop0 ? 1 : ((int)(Time / 110.0) & 1);

                double bestX = 0.0, bestZ = 0.0;
                int bestCount = 0;
                foreach (var a in Agents)
                {
                    if (!a.Alive || a.Gone || a.Routed || a.Team != targetTeam) continue;
                    int near = 0;
                    foreach (var o in Agents)
                    {
                        if (!o.Alive || o.Gone || o.Routed || o.Team != targetTeam) continue;
                        double d2 = (o.X - a.X) * (o.X - a.X) + (o.Z - a.Z) * (o.Z - a.Z);
                        if (d2 <= Moba.ColossusRadius * Moba.ColossusRadius) near++;
                    }
                    if (near > bestCount) { bestCount = near; bestX = a.X; bestZ = a.Z; }
                }
                if (bestCount < 2)
                {
                    Moba.ColossusNextCastTime = Time + 18.0;
                    return;
                }
                bestX = Math.Clamp(bestX, -42.0, 42.0);
                bestZ = Math.Clamp(bestZ, -36.0, 36.0);
                const double castDur = 7.0;
                Moba.ColossusChanneling = true;
                Moba.ColossusTargetX = bestX;
                Moba.ColossusTargetZ = bestZ;
                Moba.ColossusImpactTime = Time + castDur;
                Moba.ColossusLastCastAt = Time;
                Events.Add(new ColossusTelegraphEvent
                {
                    X = bestX,
                    Z = bestZ,
                    Radius = Moba.ColossusRadius,
                    CastDuration = castDur,
                });
            }
        }

        public void HitStructure(Agent a, MobaStructure s, double baseDmg, bool isRanged)
        {
            if (Moba == null || s.Destroyed) return;
            // T3 攻城重锤享 2.65x 拆塔克制，常规近战 0.48x、铁壁卫 1.05x、远程 0.30x
            double mul = isRanged ? 0.30 : (IsSiegeHammer(a) ? 2.65 : a.Troop.Special == "bulwark" ? 1.05 : 0.48);
            if (s.Shielded(Moba))
                mul *= s.IsCrystal ? 0.35 : 0.50;
            if (Time >= MobaState.RushStep3)
                mul *= 2.60;   // 12-07：全程提前，目标一局 6~8 分钟内分胜负（原为 540/600/720 秒）
            else if (Time >= MobaState.RushStep2)
                mul *= 2.00;
            else if (Time >= MobaState.RushStart)
                mul *= 1.50;

            a.LastCombatTime = Time;
            a.Stealthed = false;
            DamageStructure(s, baseDmg * mul, a.Id);

            if (!isRanged && IsSiegeHammer(a))
                TryHammerSlam(a, s.Cx, s.Cz, s);
        }

        // ── 输入处理 ──────────────────────────────────────────────────────
        private void ApplyInput(Agent a, double dt)
        {
            var inp = a.Input;
            if (!double.IsFinite(inp.Face)) inp.Face = a.Yaw;
            if (!double.IsFinite(inp.AimPitch)) inp.AimPitch = 0;
            if (inp.Aim.HasValue)
            {
                var aim = inp.Aim.Value;
                if (!double.IsFinite(aim.X) || !double.IsFinite(aim.Y) || !double.IsFinite(aim.Z))
                    inp.Aim = null;
            }
            if (!double.IsFinite(inp.MoveX) || !double.IsFinite(inp.MoveZ))
                inp.MoveX = inp.MoveZ = 0;
            a.Input = inp;

            var w = AgentOps.WeaponOf(a);
            var act = a.Action;

            // 换武器
            if (inp.Swap.HasValue && inp.Swap.Value != a.WeaponIdx
                && inp.Swap.Value < a.Troop.Weapons.Length && AgentOps.CanAct(a))
            {
                if (!(AgentOps.Mounted(a) && WeaponsData.Weapons[a.Troop.Weapons[inp.Swap.Value]].NoHorseback))
                {
                    a.Action = new SwapAction { T = 0, To = inp.Swap.Value };
                    a.AltUsage = false;
                    a.Braced = false;
                    return;
                }
            }

            // Alt 用法 / 抵枪
            if (inp.Alt && AgentOps.CanAct(a))
            {
                var baseW = WeaponsData.Weapons[a.Troop.Weapons[a.WeaponIdx]];
                if (a.Braced) a.Braced = false;
                else if (!AgentOps.Mounted(a) && w.Brace && AgentOps.SpeedOf(a) < 1.5) a.Braced = true;
                else if (baseW.AltUsage != null) a.AltUsage = !a.AltUsage;
            }

            if (a.Braced && (inp.Attack.HasValue || inp.Block.HasValue || AgentOps.Mounted(a)
                || (Math.Sqrt(inp.MoveX * inp.MoveX + inp.MoveZ * inp.MoveZ) > 0.05 && !inp.Walk)))
                a.Braced = false;

            if (inp.MountToggle && AgentOps.CanAct(a)) ToggleMount(a);

            switch (act)
            {
                case IdleAction _:
                case BlockAction _:
                case CouchAction _:
                {
                    if (act is CouchAction cAct)
                    {
                        cAct.Cooldown = Math.Max(0, cAct.Cooldown - dt);
                        cAct.T += dt;
                        bool fast = a.Mount != null && a.Mount.Speed > CouchMinSpeed;
                        if (!inp.Couch || !fast || inp.Attack.HasValue || inp.Block.HasValue)
                        { a.Action = new IdleAction(); break; }
                        else break;
                    }
                    bool locked = act is BlockAction ba2 && ba2.Lock > 0;
                    if (act is BlockAction ba3) ba3.Lock = Math.Max(0, ba3.Lock - dt);

                    if (inp.Kick && !AgentOps.Mounted(a) && !locked)
                    { a.Action = new KickAction { T = 0, Done = false }; }
                    else if (inp.Bash && act is BlockAction && AgentOps.HasShield(a) && !AgentOps.Mounted(a) && !locked)
                    { a.Action = new BashAction { T = 0, Done = false }; }
                    else if (inp.Attack.HasValue && !locked && !(AgentOps.Mounted(a) && w.NoHorseback))
                    {
                        if (w.Cls == WeaponClass.Bow)
                        {
                            if (a.Arrows > 0) a.Action = new DrawAction { T = 0 };
                        }
                        else if (w.Cls == WeaponClass.Crossbow)
                        {
                            if (a.Loaded) a.Action = new DrawAction { T = 0 };
                            else if (a.Arrows > 0 && !AgentOps.Mounted(a)) a.Action = new ReloadAction { T = 0 };
                        }
                        else if (w.Cls == WeaponClass.Thrown)
                        {
                            if (a.Ammo[a.WeaponIdx] > 0) a.Action = new DrawAction { T = 0 };
                        }
                        else
                        {
                            Dir dir = inp.Attack!.Value;
                            if (dir == Dir.Down && w.Thrust == 0) dir = Dir.Up;
                            else if (dir != Dir.Down && w.Swing == 0) dir = Dir.Down;
                            var clip = Defs.GetClipSet(a.Troop.Model, w.Cls, w.OneHandedPolearm).Attack[dir];
                            a.Action = new AttackAction
                            {
                                Dir = dir, Clip = clip,
                                Info = SwingData.GetInfo(a.Troop.Model, clip),
                                T = 0, Held = 0, Age = 0,
                                Released = false, Done = false,
                                Struck = new HashSet<int>(),
                                Crush = w.Crush && dir == Dir.Up,
                            };
                        }
                    }
                    else if (inp.Block.HasValue && !Defs.IsRanged(w.Cls))
                    {
                        if (act is BlockAction ba4 && (ba4.Dir == inp.Block.Value || AgentOps.HasShield(a)))
                            ba4.T += dt;
                        else
                            a.Action = new BlockAction { Dir = inp.Block.Value, T = 0, Lock = locked && act is BlockAction baL ? baL.Lock : 0 };
                    }
                    else if (inp.Couch && w.Couch && a.Mount != null && a.Mount.Speed > CouchMinSpeed)
                    { a.Action = new CouchAction { T = 0, Cooldown = 0 }; }
                    else if (!(act is CouchAction) && !locked)
                    { a.Action = new IdleAction(); }
                    break;
                }
                case AttackAction aa:
                {
                    double rate = AgentOps.AttackSpeed(a, w) * ClipTempo * (Time <= a.HasteUntil ? 1.20 : 1.0) * (Time <= a.KillSurgeUntil ? 1.22 : 1.0);
                    aa.Age += dt;
                    if (!aa.Released)
                    {
                        if (inp.Block.HasValue && aa.T <= aa.Info!.Hold + 1e-6)
                        { a.Action = new BlockAction { Dir = inp.Block.Value, T = 0, Lock = 0 }; break; }
                        if (aa.T < aa.Info!.Hold) aa.T = Math.Min(aa.Info.Hold, aa.T + dt * rate * 1.25);
                        else if (inp.AttackHeld) aa.Held += dt;
                        if (aa.T >= aa.Info.Hold && !inp.AttackHeld)
                        {
                            aa.Released = true;
                            Events.Add(new SwingEvent { AgentId = a.Id });
                        }
                    }
                    else
                    {
                        aa.T += dt * rate;
                        if (aa.T >= aa.Info!.Duration * 0.92 || (aa.Done && aa.T > aa.Info.LiveTo + 0.12))
                            a.Action = new IdleAction();
                    }
                    break;
                }
                case DrawAction dra:
                {
                    dra.T += dt;
                    double minDraw = w.Cls == WeaponClass.Thrown ? 0.25 : w.Cls == WeaponClass.Crossbow ? 0.2 : 0.35;
                    if (!inp.AttackHeld && dra.T > minDraw)
                    {
                        Shoot(a, dra.T);
                        if (a.Action is DrawAction) a.Action = new ReleaseAction { T = 0 };
                    }
                    else if (inp.Block.HasValue)
                    { a.Action = new IdleAction(); }
                    break;
                }
                case ReloadAction rla:
                    rla.T += dt;
                    if (rla.T >= (w.Reload ?? 3))
                    { a.Loaded = true; a.Action = new IdleAction(); }
                    break;
                case ReleaseAction rea:
                    rea.T += dt;
                    if (rea.T > 0.45 * (100.0 / w.SpeedRating)) a.Action = new IdleAction();
                    break;
                case KickAction ka:
                    ka.T += dt;
                    if (ka.T > 0.75) a.Action = new IdleAction();
                    break;
                case BashAction baa:
                    baa.T += dt;
                    if (baa.T > 0.6) a.Action = new BlockAction { Dir = Dir.Up, T = 0.2, Lock = 0 };
                    break;
                case StaggerAction sta:
                    sta.T += dt;
                    if (sta.T >= sta.Dur) a.Action = new IdleAction();
                    break;
                case DownAction doa:
                    doa.T += dt;
                    if (doa.T >= doa.Dur) a.Action = new IdleAction();
                    break;
                case SwapAction swa:
                    swa.T += dt;
                    if (swa.T > 0.45) { a.WeaponIdx = swa.To; a.Action = new IdleAction(); }
                    break;
                case DeadAction _:
                    break;
            }
        }

        // ── 移动 ─────────────────────────────────────────────────────────
        private void Move(Agent a, double dt)
        {
            var inp = a.Input;
            string actKind = a.Action.Kind;
            double yaw0 = a.Yaw;

            if (AgentOps.Mounted(a))
            {
                var m = a.Mount!;
                var d = m.Def;
                double riding = a.Troop.Skills.Riding;
                double mobaMul = (Time <= a.HasteUntil ? 1.30 : 1.0) * (Time <= a.KillSurgeUntil ? 1.32 : 1.0);
                double top = Defs.MountTopSpeed(d, riding) * (1 - (a.Troop.Barding?.Weight ?? 0) * 0.0025) * mobaMul;
                m.Stun = Math.Max(0, m.Stun - dt);
                if (m.Speed < 3) m.Bumped.Clear();
                if (Time <= a.RootedUntil)
                {
                    m.Speed = 0;
                    a.Vx = a.Vz = 0;
                }
                else
                {
                    double target = m.Stun > 0 ? 0 : inp.Throttle >= 0 ? inp.Throttle * top : inp.Throttle * 3;
                    double accel = Defs.MountAccel(d, riding);
                    double acc = target > m.Speed ? accel : accel * 1.6;
                    m.Speed += Math.Sign(target - m.Speed) * Math.Min(Math.Abs(target - m.Speed), acc * dt);
                    double turnRate = Defs.MountTurn(d, riding) * (1 - 0.55 * Math.Min(1, Math.Abs(m.Speed) / top));
                    a.Yaw += Math.Max(-1, Math.Min(1, inp.Steer)) * turnRate * dt;
                    double want = Math.Max(-LookMax, Math.Min(LookMax, AgentOps.AngleDiff(inp.Face, a.Yaw)));
                    double turnUp = (a.Action is AttackAction aa2 && aa2.Released ? 2.5 : 7) * dt;
                    a.Look += Math.Max(-turnUp, Math.Min(turnUp, want - a.Look));
                    double slope = Terrain?.SlopeDir(a.X, a.Z, AgentOps.ForwardX(a.Yaw), AgentOps.ForwardZ(a.Yaw)) ?? 0;
                    double sf = (Terrain?.SpeedFactorFromSlope(slope) ?? 1) * (Terrain?.WadeFactor(a.X, a.Z) ?? 1);
                    a.Vx = AgentOps.ForwardX(a.Yaw) * m.Speed * sf;
                    a.Vz = AgentOps.ForwardZ(a.Yaw) * m.Speed * sf;
                }
            }
            else
            {
                double slope = Terrain?.SlopeDir(a.X, a.Z, inp.MoveX, inp.MoveZ) ?? 0;
                double max = (inp.Walk ? 2.2 : AgentOps.RunSpeed(a)) * SpeedBonus(a);
                if (a.Guarding && !a.Routed && a.ShieldHp > 0) max *= 0.5;
                max *= (Terrain?.SpeedFactorFromSlope(slope) ?? 1) * (Terrain?.WadeFactor(a.X, a.Z) ?? 1);
                if (Time <= a.RootedUntil) max = 0;
                if (actKind == "attack" || actKind == "draw") max *= 0.55;
                if (actKind == "block") max *= 0.6;
                if (actKind == "stagger" || actKind == "kick") max *= 0.2;
                if (a.Routed) max = AgentOps.RunSpeed(a) * 1.1;
                if (actKind == "stagger" || actKind == "kick") max *= 0.2; // TS 原版对 stagger/kick 应用两次 0.2
                if (actKind == "down") max = 0;
                if (actKind == "reload") max *= 0.15;

                double len = Math.Sqrt(inp.MoveX * inp.MoveX + inp.MoveZ * inp.MoveZ);
                double tx = 0, tz = 0;
                if (len > 0.01)
                {
                    double k = Math.Min(1, len) / len;
                    double fwd = (inp.MoveX * AgentOps.ForwardX(a.Yaw) + inp.MoveZ * AgentOps.ForwardZ(a.Yaw)) * k;
                    double dirMul = fwd < -0.3 ? 0.6 : fwd < 0.3 ? 0.8 : 1.0;
                    tx = inp.MoveX * k * max * dirMul;
                    tz = inp.MoveZ * k * max * dirMul;
                }
                double accelV = actKind == "down" ? 8 : 22;
                double dvx = tx - a.Vx, dvz = tz - a.Vz;
                double dl = Math.Sqrt(dvx * dvx + dvz * dvz);
                double step = Math.Min(dl, accelV * dt);
                if (dl > 1e-6) { a.Vx += dvx / dl * step; a.Vz += dvz / dl * step; }

                bool released = a.Action is AttackAction aa3 && aa3.Released;
                double turn = actKind == "down" ? 0 : actKind == "stagger" ? 1.5 : released ? 3 : 9;
                double diff = AgentOps.AngleDiff(inp.Face, a.Yaw);
                a.Yaw += Math.Sign(diff) * Math.Min(Math.Abs(diff), turn * dt);
                a.Look = 0;
            }

            yawRate[a.Id] = (yaw0 == a.Yaw) ? 0 : AgentOps.AngleDiff(a.Yaw, yaw0) / dt;

            double nx = a.X + a.Vx * dt, nz = a.Z + a.Vz * dt;
            bool isMounted = AgentOps.Mounted(a);
            var sw = Terrain?.Wall;

            // 云梯攀爬与城头过渡逻辑
            a.Climbing = false;
            if (sw != null && !isMounted && Ladders.Count > 0)
            {
                double outer = sw.Z - sw.Inside * (sw.Thick * 0.5);
                bool nearLadderX = false;
                double bestLx = 0;
                foreach (var lx in Ladders)
                    if (Math.Abs(a.X - lx) <= 1.2) { nearLadderX = true; bestLx = lx; break; }

                // Restrict capture to the outside foot of the ladder. Keep advancing
                // vertically until the landing threshold, including the final 0.35 yards.
                double along = (a.Z - outer) * sw.Inside;
                bool atLadderZone = nearLadderX && along >= -1.2 && along <= 1.2;
                if (atLadderZone && a.Y < sw.TopY - 0.15 && (a.Input.MoveZ * sw.Inside > 0.15 || a.Y > sw.BaseY + 0.6))
                {
                    a.Climbing = true;
                    nx = a.X + Math.Clamp(bestLx - a.X, -1.5 * dt, 1.5 * dt);
                    if (along >= -0.7)
                    {
                        a.Y = Math.Min(sw.TopY, a.Y + 2.9 * dt);
                        double targetZ = outer + sw.Inside * 0.35;
                        nz = a.Z + Math.Clamp(targetZ - a.Z, -1.2 * dt, 1.2 * dt);
                    }
                    if (a.Y >= sw.TopY - 0.25)
                    {
                        a.Y = sw.TopY;
                        double stepInZ = outer + sw.Inside * 1.15;
                        if (Terrain?.Passable(bestLx, stepInZ, a.Y, false, false) ?? true)
                        { nx = bestLx; nz = stepInZ; }
                        a.Climbing = false;
                    }
                }
            }

            if (Terrain?.Passable(nx, nz, a.Y, isMounted, a.Climbing) ?? true)
            { a.X = nx; a.Z = nz; }
            else if (Terrain?.Passable(nx, a.Z, a.Y, isMounted, a.Climbing) ?? true)
            { a.X = nx; a.Vz = 0; }
            else if (Terrain?.Passable(a.X, nz, a.Y, isMounted, a.Climbing) ?? true)
            { a.Z = nz; a.Vx = 0; }
            else
            { a.Vx = a.Vz = 0; if (a.Mount?.Alive == true) a.Mount.Speed = 0; }

            if (!a.Climbing)
                a.Y = Terrain?.HeightAt(a.X, a.Z, a.Y, isMounted) ?? 0;

            bool leaving = a.Routed || a.Retreating;
            double half = Terrain?.Half ?? 110;
            double lim = half + (leaving ? 12 : 0);
            if (Math.Abs(a.X) > lim || Math.Abs(a.Z) > lim)
            {
                if (leaving) a.Gone = true;
                a.X = Math.Max(-lim, Math.Min(lim, a.X));
                a.Z = Math.Max(-lim, Math.Min(lim, a.Z));
            }
        }

        /// <summary>无主坐骑缓慢减速漂移。</summary>
        private void RunLoose(Agent a, double dt)
        {
            var h = a.LooseMount!;
            if (h.Speed <= 0) return;
            h.Speed = Math.Max(0, h.Speed - 2.5 * dt);
            h.Yaw += (rng() - 0.5) * dt * 1.5;
            double hx = h.X + AgentOps.ForwardX(h.Yaw) * h.Speed * dt;
            double hz = h.Z + AgentOps.ForwardZ(h.Yaw) * h.Speed * dt;
            if (!(Terrain?.Passable(hx, hz, 0, true, false) ?? true)) { h.Speed = 0; return; }
            h.X = hx; h.Z = hz;
            double half = Terrain?.Half ?? 110;
            h.X = Math.Max(-half, Math.Min(half, h.X));
            h.Z = Math.Max(-half, Math.Min(half, h.Z));
        }

        // ── 分离/碰撞 ────────────────────────────────────────────────────
        // 敌我接触距离保持原值。友军另留肩宽，给队长、重甲和首领多留空间。
        const float ContactScale = 1.30f;
        const double MaxAllyRadius = 1.55;
        public double FigureSize(Agent a) => a.Troop.ViewScale *
            (a == Boss ? (ExpeditionChapter == 1 ? 1.65 : 2.35) : a.SquadLeader ? 1.12 : 1.0);

        double InfantryRadius(Agent a, bool allied)
        {
            double size = Math.Max(1.0, FigureSize(a));
            return allied ? Math.Min(MaxAllyRadius, Formation.InfantryRadius * size)
                          : Math.Min(.89, a.Radius * ContactScale * size);
        }

        private void Separate(bool deploying = false)
        {
            // An agent pushed by its rear neighbour may now overlap its front one.
            // Iterate constraints, never replaying speed loss / damage on later passes.
            int passes = IsExpedition ? 6 : 1;
            for (int pass = 0; pass < passes; pass++)
            {
                if (pass != 0) Grid.Build(Agents);
                double worst = 0;
                foreach (var a in Agents)
                {
                    if (!a.Alive || a.Gone) continue;
                    bool am = AgentOps.Mounted(a);
                    if (pass != 0 && am) continue;
                    foreach (var b in Grid.Near(a.X, a.Z, IsExpedition && !am ? 2 * MaxAllyRadius : 2.1))
                    {
                        if (b.Id <= a.Id || !b.Alive || b.Gone || Math.Abs(a.Y - b.Y) > 1.5) continue;
                        bool bm = AgentOps.Mounted(b);
                        // Keep mounted contact at its original gameplay radius. Extra
                        // infantry spacing must never cause an early charge or slowdown.
                        if (pass != 0 && bm) continue;
                        double min = (am ? 1.0 : a.Radius) + (bm ? 1.0 : b.Radius);
                        if (IsExpedition && !am && !bm)
                        {
                            bool allied = a.Team == b.Team;
                            min = InfantryRadius(a, allied) + InfantryRadius(b, allied);
                        }
                        double dx = b.X - a.X, dz = b.Z - a.Z;
                        double d2 = dx * dx + dz * dz;
                        if (d2 >= min * min) continue;
                        double d = Math.Sqrt(d2);
                        double nx, nz;
                        if (d > 1e-6) { nx = dx / d; nz = dz / d; }
                        else
                        {
                            // Same spawn slot. A stable pair direction leaves the battle RNG untouched.
                            double angle = ((a.Id * 73 + b.Id * 151) & 255) * (Math.PI / 128);
                            nx = Math.Cos(angle); nz = Math.Sin(angle);
                        }
                        if (!deploying && pass == 0 && (am || bm))
                        {
                            if (am != bm)
                            {
                                if (MountImpact(am ? a : b, am ? b : a)) continue;
                            }
                            else HorseCollision(a, b, nx, nz);
                        }
                        double wa = am && !bm ? 0.1 : !am && bm ? 0.9 : 0.5;
                        if (a.Action is DownAction && !(b.Action is DownAction)) wa = 0.95;
                        if (b.Action is DownAction && !(a.Action is DownAction)) wa = 0.05;
                        double push = min - d;
                        worst = Math.Max(worst, push);
                        bool freeA = Shove(a, -nx * push * wa, -nz * push * wa);
                        double wb = freeA || !IsExpedition ? 1 - wa : 1;
                        if (!Shove(b, nx * push * wb, nz * push * wb) && freeA && IsExpedition)
                            Shove(a, -nx * push * wb, -nz * push * wb);
                    }
                }
                if (worst < .002) break;
            }
        }

        private void Settle()
        {
            foreach (var a in Agents)
            {
                if (!a.Alive || a.Gone || a.Climbing) continue;
                a.Y = Terrain?.HeightAt(a.X, a.Z, a.Y, AgentOps.Mounted(a)) ?? 0;
            }
        }

        private bool Shove(Agent a, double dx, double dz)
        {
            double nx = a.X + dx, nz = a.Z + dz;
            if (a.Climbing) return false;
            if (!(Terrain?.Passable(nx, nz, a.Y, AgentOps.Mounted(a), false) ?? true)) return false;
            a.X = nx; a.Z = nz;
            return true;
        }

        private void HorseCollision(Agent a, Agent b, double nx, double nz)
        {
            double closing = (a.Vx - b.Vx) * nx + (a.Vz - b.Vz) * nz;
            if (closing < 6) return;
            string key = a.Id < b.Id ? $"{a.Id}:{b.Id}" : $"{b.Id}:{a.Id}";
            if (collidedAt.TryGetValue(key, out double prev) && prev > Time - 1) return;
            collidedAt[key] = Time;
            double sb = closing / 10.0 - 1;
            foreach (var (x, y) in new[] { (a, b), (b, a) })
            {
                double raw = y.Mount!.Def.Charge * Uniform(0.9, 1) * Math.Pow(MeleeSpeedPower, Math.Min(1.5, sb)) * 0.5;
                DamageMount(x, raw, DamageType.Blunt, x.Team == y.Team ? null : y);
                if (x.Mount?.Alive == true) x.Mount.Speed *= 0.4;
            }
        }

        private void ToggleMount(Agent a)
        {
            if (AgentOps.Mounted(a))
            {
                if (Math.Abs(a.Mount!.Speed) > 2) return;
                var m = a.Mount;
                m.Alive = false;
                a.LooseMount = new LooseMountInfo { Kind = m.Kind, X = a.X, Z = a.Z, Yaw = a.Yaw, Speed = 0, Hp = m.Hp, Def = m.Def };
                var (tx2, tz2) = AgentOps.ToWorld(a.X, a.Z, a.Yaw, 1.3, 0);
                a.X = tx2; a.Z = tz2;
                a.Action = new StaggerAction { T = 0, Dur = 0.9, Heavy = false };
                Events.Add(new DismountEvent { AgentId = a.Id, Voluntary = true });
                if (WeaponsData.Weapons[a.Troop.Weapons[a.WeaponIdx]].Couch)
                {
                    int idx2 = Array.FindIndex(a.Troop.Weapons, id => !WeaponsData.Weapons[id].Couch);
                    if (idx2 >= 0) a.WeaponIdx = idx2;
                }
                return;
            }
            Agent? best = null; double bd = 2.5;
            foreach (var o in Agents)
            {
                var h = o.LooseMount;
                if (h == null || h.Speed > 1.5) continue;
                double dd = Math.Sqrt((h.X - a.X) * (h.X - a.X) + (h.Z - a.Z) * (h.Z - a.Z));
                if (dd < bd) { bd = dd; best = o; }
            }
            if (best == null) return;
            var lh = best.LooseMount!;
            a.Mount = new MountState { Def = lh.Def, Kind = lh.Kind, Hp = lh.Hp, MaxHp = lh.Def.Hp, Speed = 0, Alive = true, Stun = 0, Bumped = new() };
            best.LooseMount = best == a ? null : a.LooseMount;
            if (best != a) a.LooseMount = null;
            a.X = lh.X; a.Z = lh.Z; a.Yaw = lh.Yaw;
            a.DeadMount = null;
            a.Action = new StaggerAction { T = 0, Dur = 1.0, Heavy = false };
            Events.Add(new MountEvent { AgentId = a.Id, From = best.Id });
        }

        private bool MountImpact(Agent rider, Agent foot)
        {
            var m = rider.Mount!;
            double charge = m.Def.Charge;
            double dx = foot.X - rider.X, dz = foot.Z - rider.Z;
            double ahead = dx * AgentOps.ForwardX(rider.Yaw) + dz * AgentOps.ForwardZ(rider.Yaw);
            double knockSpeed = 120.0 / charge;
            if (ahead < 0 || m.Speed < knockSpeed * 0.6) { m.Speed *= 0.9; return false; }
            if (foot.Team == rider.Team) { m.Speed *= 0.6; return false; }
            if (m.Bumped.Contains(foot.Id)) return true;
            var fw = AgentOps.WeaponOf(foot);
            bool facing2 = Math.Abs(AgentOps.AngleDiff(AgentOps.YawTo(-dx, -dz), foot.Yaw)) < 0.7;
            bool braced2 = fw.Brace && facing2 && (foot.Braced
                || (foot.Action is AttackAction aa4 && !aa4.Released && aa4.Dir == Dir.Down));
            if (braced2)
            {
                double sb = Math.Min(2, m.Speed / CouchSpeedRef - 1);
                double raw = MeleeRaw(foot, fw, true, 1.5, sb) * BonusDamage(foot, fw, true, false, true) * 1.45;
                DamageMount(rider, raw, DamageType.Pierce, foot);
                Events.Add(new BraceEvent { Spear = foot.Id, Target = rider.Id });
                if (AgentOps.Mounted(rider))
                {
                    Rear(rider);
                    rider.RootedUntil = Math.Max(rider.RootedUntil, Time + 1.8);
                    rider.Mount!.Speed = 0;
                    rider.Mount.Stun = Math.Max(rider.Mount.Stun, 1.8);
                    Events.Add(new SpearRootEvent { SpearmanId = foot.Id, RiderId = rider.Id, X = rider.X, Y = rider.Y + 1.1, Z = rider.Z });
                }
                foot.Action = new IdleAction();
                foot.Braced = false;
                return false;
            }
            bool archerKnock = foot.Troop.Role == Role.Archer && m.Speed >= knockSpeed * 0.78;
            if (!archerKnock && m.Speed < knockSpeed) { m.Speed *= 0.7; return false; }
            m.Bumped.Add(foot.Id);
            double sb2 = Math.Max(0.15, m.Speed / knockSpeed - 1);
            double raw2 = charge * Uniform(0.9, 1) * Math.Pow(MeleeSpeedPower, Math.Min(2, sb2)) * (archerKnock ? 0.85 : 0.6);
            Damage(foot, raw2, DamageType.Blunt, rider, HitPart.Body, HitKind.Bump, sb2);
            if (foot.Alive)
            {
                if (IsExpedition && foot.Team != rider.Team)
                    foot.Morale -= rider.Specialty == "Knight" ? 25 : 15;
                KnockDown(foot, archerKnock ? 1.85 : 1.6);
                double pushSpd = archerKnock ? 6.5 : 5.0;
                foot.Vx = AgentOps.ForwardX(rider.Yaw) * pushSpd;
                foot.Vz = AgentOps.ForwardZ(rider.Yaw) * pushSpd;
            }
            m.Speed *= 1 - Math.Min(0.6, 8.0 / charge);
            return true;
        }

        // ── 行动解决 ─────────────────────────────────────────────────────
        private void ResolveActions(Agent a, double dt)
        {
            if (a.Action is AttackAction aa5 && aa5.Released && !aa5.Done)
            {
                Sweep(a, aa5, dt);
            }
            else if (a.Action is KickAction ka2 && !ka2.Done && ka2.T >= 0.35)
            {
                ka2.Done = true;
                var t = NearestInFront(a, 1.6, 0.8);
                if (t != null)
                {
                    Damage(t, 5 * Uniform(0.9, 1), DamageType.Blunt, a, HitPart.Body, HitKind.Kick, 0);
                    if (t.Alive && !AgentOps.Mounted(t))
                    {
                        Stagger(t, 0.9, true);
                        t.Vx += AgentOps.ForwardX(a.Yaw) * 3;
                        t.Vz += AgentOps.ForwardZ(a.Yaw) * 3;
                    }
                }
            }
            else if (a.Action is BashAction baa2 && !baa2.Done && baa2.T >= 0.2)
            {
                baa2.Done = true;
                var t = NearestInFront(a, 1.5, 0.7);
                if (t != null && !AgentOps.Mounted(t))
                {
                    bool shielded = t.Action is BlockAction && AgentOps.HasShield(t)
                        && Facing(t, a, t.Troop.Shield!.Coverage);
                    if (shielded)
                        Events.Add(new BlockEvent { Attacker = a.Id, Target = t.Id, Shield = true, Parry = false, X = t.X, Y = 1.2, Z = t.Z });
                    else
                    {
                        Damage(t, 2, DamageType.Blunt, a, HitPart.Body, HitKind.Kick, 0);
                        if (t.Alive) Stagger(t, 0.8, true);
                        t.Vx += AgentOps.ForwardX(a.Yaw) * 2;
                        t.Vz += AgentOps.ForwardZ(a.Yaw) * 2;
                    }
                }
            }
            else if (a.Action is CouchAction ca2 && ca2.Cooldown <= 0)
            {
                CouchHit(a, ca2);
            }
        }

        private Agent? NearestInFront(Agent a, double range, double arc)
        {
            Agent? best = null; double bd = range;
            foreach (var b in Grid.Near(a.X, a.Z, range + 1))
            {
                if (b == a || !b.Alive || b.Gone || b.Team == a.Team) continue;
                double dx = b.X - a.X, dz = b.Z - a.Z;
                if (Math.Abs(b.Y - a.Y) > 1.2) continue;
                double d = Math.Sqrt(dx * dx + dz * dz) - b.Radius;
                if (d > bd) continue;
                if (Math.Abs(AgentOps.AngleDiff(AgentOps.YawTo(dx, dz), a.Yaw)) > arc) continue;
                best = b; bd = d;
            }
            return best;
        }

        // ── 躯体位置 ─────────────────────────────────────────────────────
        private (double X, double Y, double Z) BodyOrigin(Agent a)
        {
            if (!AgentOps.Mounted(a)) return (a.X, a.Y, a.Z);
            var s = GetSaddle(a.Mount!.Kind);
            var (wx, wz) = AgentOps.ToWorld(a.X, a.Z, a.Yaw, s.Px, s.Pz);
            return (wx, a.Y + s.Py, wz);
        }

        private static (double Px, double Py, double Pz) GetSaddle(string kind)
            => kind == "wolf" ? SaddleWolf : SaddleHorse;

        private static double GetMountLength(string kind)
            => kind == "wolf" ? MountLengthWolf : MountLengthHorse;

        private List<Capsule> Capsules(Agent a)
        {
            var out_ = new List<Capsule>();
            var (ox, oy, oz) = BodyOrigin(a);
            if (AgentOps.Mounted(a))
            {
                out_.Add(new Capsule { Ax = ox, Ay = oy + 0.2, Az = oz, Bx = ox, By = oy + 1.55, Bz = oz, R = 0.42, IsMount = false });
                double len = GetMountLength(a.Mount!.Kind);
                double front = -len * 0.5, back = len * 0.36;
                double y = a.Y + GetSaddle(a.Mount.Kind).Py * 0.85;
                var (fx, fz) = AgentOps.ToWorld(a.X, a.Z, a.Yaw, 0, front);
                var (bx, bz) = AgentOps.ToWorld(a.X, a.Z, a.Yaw, 0, back);
                out_.Add(new Capsule { Ax = fx, Ay = y, Az = fz, Bx = bx, By = y, Bz = bz, R = 0.5, IsMount = true });
            }
            else if (a.Action is DownAction)
            {
                var (hx, hz) = AgentOps.ToWorld(a.X, a.Z, a.Yaw, 0, 1.4);
                out_.Add(new Capsule { Ax = ox, Ay = oy + 0.3, Az = oz, Bx = hx, By = oy + 0.3, Bz = hz, R = 0.35, IsMount = false });
            }
            else
            {
                out_.Add(new Capsule { Ax = ox, Ay = oy + 0.35, Az = oz, Bx = ox, By = oy + BodyTop(a) - a.Radius, Bz = oz, R = a.Radius, IsMount = false });
            }
            return out_;
        }

        private double HeadBone(Agent a)
        {
            var w = AgentOps.WeaponOf(a);
            var set = Defs.GetClipSet(a.Troop.Model, w.Cls, w.OneHandedPolearm);
            if (AgentOps.Mounted(a)) return 1.6;
            return a.Action switch
            {
                AttackAction aa6 => SwingData.HeadHeight(a.Troop.Model, aa6.Clip, aa6.T),
                BlockAction  _   => SwingData.HeadHeight(a.Troop.Model, AgentOps.HasShield(a) ? "ShieldBlock" : set.Block, 0.22),
                StaggerAction _  => SwingData.HeadHeight(a.Troop.Model, "CombatWound", Math.Min(0.45, ((StaggerAction)a.Action).T)),
                KickAction _     => SwingData.HeadHeight(a.Troop.Model, "Kick", ((KickAction)a.Action).T),
                _ => SwingData.HeadHeight(a.Troop.Model, AgentOps.SpeedOf(a) > 3.4 ? "Run" : w.Cls == WeaponClass.Bow ? "ReadyBow" : set.Ready, 0.25)
            };
        }

        private double BodyTop(Agent a) => Defs.RaceHeight[a.Troop.Race] + 0.05;

        private HitPart HitPartOf(Agent b, double y, double x, double z)
        {
            if (b.Action is DownAction) return HitPart.Body;
            double h = y - OriginY(b);
            double head = HeadBone(b);
            if (h >= head - HeadBelow)           return HitPart.Head;
            if (h >= head - HeadBelow - 0.12)    return HitPart.Neck;
            if (h >= head - HeadBelow - 0.30)    return HitPart.Shoulder;
            if (!AgentOps.Mounted(b) && h < 0.85) return HitPart.Leg;
            double side = Math.Abs((x - b.X) * Math.Cos(b.Yaw) - (z - b.Z) * Math.Sin(b.Yaw));
            if (side > b.Radius * 0.75) return HitPart.Arm;
            return HitPart.Body;
        }

        // ── 扫刀 ─────────────────────────────────────────────────────────
        private void Sweep(Agent a, AttackAction act, double dt)
        {
            var info = act.Info!;
            double rate = AgentOps.AttackSpeed(a, AgentOps.WeaponOf(a)) * ClipTempo;
            double t1 = act.T;
            double t0 = Math.Max(info.LiveFrom, t1 - dt * rate);
            if (t1 < info.LiveFrom || t0 > info.LiveTo) return;
            var w = AgentOps.WeaponOf(a);
            double reach = w.Length + 0.15;
            bool m = AgentOps.Mounted(a);
            var (ox, oy, oz) = BodyOrigin(a);
            double cos = Math.Cos(AgentOps.AimYaw(a)), sin = Math.Sin(AgentOps.AimYaw(a));
            a.LastCombatTime = Time;
            a.Stealthed = false;

            // MOBA 拆塔/拆水晶近战结算（置于 near.Count == 0 之前，防止独自拆塔时挥空）
            if (Moba != null && !act.Done && !act.Struck.Contains(-2) && Math.Min(t1, info.LiveTo) >= info.LiveFrom)
            {
                foreach (var st in Moba.Structures)
                {
                    if (st.Destroyed || st.Team == a.Team) continue;
                    double sd = Math.Sqrt((st.Cx - a.X) * (st.Cx - a.X) + (st.Cz - a.Z) * (st.Cz - a.Z));
                    if (sd <= st.Radius + reach + 1.45)
                    {
                        act.Struck.Add(-2);
                        HitStructure(a, st, MeleeRaw(a, w, act.Dir == Dir.Down, HoldMultiplier(act.Age), 0.0), false);
                        break;
                    }
                }
            }

            // 攻城破门结算（放在 near.Count == 0 检查前，避免门后守军在 4.5 码外时锤兵挥空）
            var sw = Terrain?.Wall;
            if (sw != null && sw.GateClosed && !m && a.Team == 0 && !act.Done
                && Math.Abs(a.X) <= sw.Gate + 0.8 && a.Y < sw.BaseY + 1.5)
            {
                double outerZ = sw.Z - sw.Inside * (sw.Thick * 0.5);
                if (Math.Abs(a.Z - outerZ) <= reach + 1.55)
                {
                    double tGate = Math.Min(t1, info.LiveTo);
                    if (!act.Struck.Contains(-1) && tGate >= info.LiveFrom)
                    {
                        act.Struck.Add(-1);
                        bool isBreaker = w.SwingType == DamageType.Blunt
                            || (w.ShieldBonus ?? 1.0) > 1.0
                            || a.Troop.Id is "kd_hammer" or "cl_crusher";
                        double gateDmg = w.Swing * (a.Specialty == "Siege" ? 5.6 : isBreaker ? 2.8 : 0.75);
                        sw.GateHp = Math.Max(0.0, sw.GateHp - gateDmg);
                        bool broken = sw.GateHp <= 0.0;
                        if (broken) sw.GateClosed = false;
                        Events.Add(new GateHitEvent
                        {
                            Attacker = a.Id,
                            Damage = gateDmg,
                            Hp = sw.GateHp,
                            MaxHp = sw.GateMaxHp,
                            Broken = broken,
                            X = Math.Clamp(a.X, -sw.Gate + 0.4, sw.Gate - 0.4),
                            Y = sw.BaseY + 1.8,
                            Z = outerZ
                        });
                        if (broken) Events.Add(new GateEvent());
                    }
                }
            }

            var near = new List<(Agent b, List<Capsule> caps)>();
            foreach (var b in Agents)
            {
                if (b == a || !b.Alive || b.Gone || act.Struck.Contains(b.Id)) continue;
                double dd = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
                if (dd >= reach + 4.5) continue;
                near.Add((b, Capsules(b)));
            }
            if (near.Count == 0) return;

            double tEnd = Math.Min(t1, info.LiveTo);
            int steps = Math.Max(1, (int)Math.Ceiling((tEnd - t0) / (1.0 / 160)));
            for (int s = 0; s <= steps; s++)
            {
                double t = t0 + (tEnd - t0) * s / steps;
                // 取 reach 整段（grip→tip）
                SwingData.BladeAt(a.Troop.Model, act.Clip, t, reach, m, out bladeTmp);
                SwingData.BladeAt(a.Troop.Model, act.Clip, t, 0,     m, out bladeTmp2); // grip

                double gx = bladeTmp2.X, gy = bladeTmp2.Y, gz = bladeTmp2.Z;
                double px = bladeTmp.X,  py = bladeTmp.Y,  pz = bladeTmp.Z;

                // 沿刀刃 4 个采样点，从刀尖向刀柄
                for (int k = 4; k >= 1; k--)
                {
                    double f = k / 4.0;
                    double lx = gx + (px - gx) * f;
                    double ly = gy + (py - gy) * f;
                    double lz = gz + (pz - gz) * f;
                    double wx2 = ox + lx * cos + lz * sin;
                    double wy2 = oy + ly;
                    double wz2 = oz - lx * sin + lz * cos;

                    foreach (var (b, caps) in near)
                    {
                        if (act.Struck.Contains(b.Id)) continue;
                        foreach (var c in caps)
                        {
                            if (DistToSegment(wx2, wy2, wz2, c) > c.R) continue;
                            act.Struck.Add(b.Id);
                            if (b.Team == a.Team)
                            {
                                act.Done = true;
                                Stagger(a, 0.35);
                                return;
                            }
                            double sb = MeleeSpeedBonus(a, act, t, f, reach, wx2, wz2, b);
                            MeleeHit(a, act, b, c.IsMount, sb, wx2, wy2, wz2);
                            act.Done = true;
                            return;
                        }
                    }
                }
            }
        }

        private double MeleeSpeedBonus(Agent a, AttackAction act, double t, double along, double reach, double wx, double wz, Agent b)
        {
            double rate = AgentOps.AttackSpeed(a, AgentOps.WeaponOf(a)) * ClipTempo;
            bool m = AgentOps.Mounted(a);
            double eps = 1.0 / 120;
            SwingData.BladeAt(a.Troop.Model, act.Clip, t,                  reach, m, out bladeTmp);
            SwingData.BladeAt(a.Troop.Model, act.Clip, Math.Max(0, t-eps), reach, m, out bladePrev);
            SwingData.BladeAt(a.Troop.Model, act.Clip, t,                  0,     m, out bladeTmp2); // grip at t
            double gripX = bladeTmp2.X, gripY = bladeTmp2.Y, gripZ = bladeTmp2.Z;
            double tipX  = bladeTmp.X,  tipY  = bladeTmp.Y,  tipZ  = bladeTmp.Z;
            double prevGripX, prevGripY, prevGripZ;
            {
                SwingData.BladeAt(a.Troop.Model, act.Clip, Math.Max(0, t-eps), 0, m, out var pg);
                prevGripX = pg.X; prevGripY = pg.Y; prevGripZ = pg.Z;
            }

            // 模型空间中 along 分量处的位置（t 和 t-eps）
            double ptX  = prevGripX + (bladePrev.X - prevGripX) * along;
            double ptY  = prevGripY + (bladePrev.Y - prevGripY) * along;
            double ptZ  = prevGripZ + (bladePrev.Z - prevGripZ) * along;
            double curX = gripX + (tipX - gripX) * along;
            double curY = gripY + (tipY - gripY) * along;
            double curZ = gripZ + (tipZ - gripZ) * along;

            // 模型空间速度，再乘攻速
            double mvx = ((curX - ptX) / eps) * rate;
            double mvy = ((curY - ptY) / eps) * rate;
            double mvz = ((curZ - ptZ) / eps) * rate;
            double cos = Math.Cos(AgentOps.AimYaw(a)), sin = Math.Sin(AgentOps.AimYaw(a));
            double omega = yawRate.TryGetValue(a.Id, out double yr) ? yr : 0;
            var (ox, _, oz) = BodyOrigin(a);
            double vx = mvx * cos + mvz * sin + a.Vx + omega * (wz - oz);
            double vy = mvy;
            double vz = -mvx * sin + mvz * cos + a.Vz - omega * (wx - ox);
            vx -= b.Vx; vz -= b.Vz;
            double v = Math.Sqrt(vx * vx + vy * vy + vz * vz);
            double nominal = NominalTipSpeed(a, act, reach) * rate;
            return Math.Max(-1, Math.Min(2, v / Math.Max(1, nominal) - 1));
        }

        private double GlanceFactor(Agent a, AttackAction act, Agent b)
        {
            if (act.Dir == Dir.Down) return 1;
            double reach = AgentOps.WeaponOf(a).Length + 0.15;
            double t = act.T;
            bool m = AgentOps.Mounted(a);
            SwingData.BladeAt(a.Troop.Model, act.Clip, t,                    reach, m, out bladeTmp);
            SwingData.BladeAt(a.Troop.Model, act.Clip, Math.Max(0, t-1.0/120), reach, m, out bladePrev);
            double vx = bladeTmp.X - bladePrev.X, vy = bladeTmp.Y - bladePrev.Y, vz = bladeTmp.Z - bladePrev.Z;
            SwingData.BladeAt(a.Troop.Model, act.Clip, t, 0, m, out bladeTmp2); // grip
            double bx = bladeTmp.X - bladeTmp2.X, by2 = bladeTmp.Y - bladeTmp2.Y, bz = bladeTmp.Z - bladeTmp2.Z;
            double vl = Math.Sqrt(vx * vx + vy * vy + vz * vz);
            double bl = Math.Sqrt(bx * bx + by2 * by2 + bz * bz);
            if (vl < 1e-6 || bl < 1e-6) return 1;
            double along2 = Math.Abs((vx * bx + vy * by2 + vz * bz) / (vl * bl));
            double k = along2 > 0.7 ? GlanceMin + (1 - GlanceMin) * (1 - (along2 - 0.7) / 0.3) : 1.0;
            double dist = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z)) - b.Radius;
            double reachK = dist > reach + 0.6 ? 0.6 : 1.0;
            return Math.Max(GlanceMin, Math.Min(k, reachK));
        }

        private double NominalTipSpeed(Agent a, AttackAction act, double reach)
        {
            bool m = AgentOps.Mounted(a);
            string key = $"{a.Troop.Model}|{act.Clip}|{reach:F2}|{m}";
            if (nominalCache.TryGetValue(key, out double v)) return v;
            var info = act.Info!;
            int n = 32;
            double step = (info.LiveTo - info.LiveFrom) / n;
            double peak = 0;
            SwingData.BladeAt(a.Troop.Model, act.Clip, info.LiveFrom, reach, m, out var o1);
            for (int i = 1; i <= n; i++)
            {
                SwingData.BladeAt(a.Troop.Model, act.Clip, info.LiveFrom + step * i, reach, m, out var o2);
                double dd = Math.Sqrt((o2.X - o1.X) * (o2.X - o1.X) + (o2.Y - o1.Y) * (o2.Y - o1.Y) + (o2.Z - o1.Z) * (o2.Z - o1.Z)) / Math.Max(1e-4, step);
                if (dd > peak) peak = dd;
                o1 = o2;
            }
            v = peak * NominalOfPeak;
            nominalCache[key] = v;
            return v;
        }

        // ── 近战伤害 ──────────────────────────────────────────────────────
        private double MeleeRaw(Agent a, Weapon w, bool thrust, double holdMult, double sb)
        {
            var s = a.Troop.Skills;
            double raw = (thrust ? w.Thrust : w.Swing) * Uniform(0.9, 1) * holdMult;
            raw *= 1 + PowerStrike * s.PowerStrike;
            raw *= Math.Pow(ProfStep, (AgentOps.Proficiency(a, w) + ProfBonus(a, w) - 100) / 100.0);
            if (AgentOps.Mounted(a) && (w.Cls == WeaponClass.TwoHanded || w.Cls == WeaponClass.Polearm) && !w.Couch)
                raw *= 0.85;
            return raw * Math.Pow(MeleeSpeedPower, sb);
        }

        private void MeleeHit(Agent a, AttackAction act, Agent b, bool isMount, double sbIn, double x, double y, double z)
        {
            double sb = sbIn;
            var w = AgentOps.WeaponOf(a);
            bool thrust = act.Dir == Dir.Down;
            DamageType type = thrust ? w.ThrustType : w.SwingType;
            sb = BonusSpeed(a, w, sb);
            double raw = MeleeRaw(a, w, thrust, HoldMultiplier(act.Age), sb) * BonusDamage(a, w, thrust, false, AgentOps.Mounted(b));
            double glance = GlanceFactor(a, act, b);
            if (glance < 1) raw *= glance;

            if (!isMount)
            {
                // 反击窗口
                if (b.Action is AttackAction ba5 && !ba5.Released && ba5.Age < ChamberWindow
                    && ba5.Dir == Defs.BlockFor(act.Dir) && !act.Crush && Facing(b, a, 1.1))
                {
                    Events.Add(new ChamberEvent { Attacker = a.Id, Target = b.Id, X = x, Y = y, Z = z });
                    Stagger(a, 0.55);
                    ba5.T = ba5.Info!.Hold;
                    ba5.Released = true;
                    Events.Add(new SwingEvent { AgentId = b.Id });
                    return;
                }
                bool blocked2 = Blocks(b, a, act.Dir);
                if (blocked2 && !act.Crush) { Blocked(a, b, w, raw, x, y, z); return; }
                if (blocked2 && act.Crush)
                {
                    if (AgentOps.HasShield(b)) HurtShield(b, w, raw);
                    Damage(b, raw, type, a, HitPartOf(b, y, x, z), (HitKind)(int)type, sb, x, y, z, w, true);
                    return;
                }
            }
            // 轻 RTS 里反骑只属于步行长枪/长杆：持长柄刀的狼骑兵不再对骑士触发反骑加成与定身（原先骑兵互砍也会被“架枪定身”）
            bool antiCavHit = AgentOps.Mounted(b)
                && (w.Cls == WeaponClass.Polearm || IsAntiCavSpear(a))
                && Math.Abs(b.Mount!.Speed) > 3.5
                && !(Moba != null && AgentOps.Mounted(a));
            // 轻 RTS：步行长枪/长杆对骑乘目标冲锋瞬间 ×2.3、近身缠斗常驻 ×1.8（旧 ×1.45 只在冲锋瞬间生效，T2/T3 重骑实测完胜架枪长枪）
            bool footPikeVsMount = Moba != null && !AgentOps.Mounted(a) && AgentOps.Mounted(b)
                && (w.Cls == WeaponClass.Polearm || IsAntiCavSpear(a));
            if (antiCavHit) raw *= footPikeVsMount ? 2.3 : 1.45;
            else if (footPikeVsMount) raw *= 1.8;

            if (isMount)
            {
                DamageMount(b, raw, type, a);
                if (b.Mount?.Alive == true && (antiCavHit || (thrust && Math.Abs(b.Mount.Speed) > 4)))
                {
                    Rear(b);
                    if (antiCavHit)
                    {
                        b.RootedUntil = Math.Max(b.RootedUntil, Time + 1.8);
                        b.Mount.Speed = 0;
                        b.Mount.Stun = Math.Max(b.Mount.Stun, 1.8);
                        Events.Add(new SpearRootEvent { SpearmanId = a.Id, RiderId = b.Id, X = b.X, Y = b.Y + 1.1, Z = b.Z });
                    }
                }
            }
            else
            {
                Damage(b, raw, type, a, HitPartOf(b, y, x, z), (HitKind)(int)type, sb, x, y, z, w);
                if (antiCavHit && b.Alive && b.Mount?.Alive == true)
                {
                    b.RootedUntil = Math.Max(b.RootedUntil, Time + 1.8);
                    b.Mount.Speed = 0;
                    b.Mount.Stun = Math.Max(b.Mount.Stun, 1.8);
                    Events.Add(new SpearRootEvent { SpearmanId = a.Id, RiderId = b.Id, X = b.X, Y = b.Y + 1.1, Z = b.Z });
                }
                if (Moba != null && IsSiegeHammer(a))
                    TryHammerSlam(a, b.X, b.Z, null);
            }
        }

        // ── 冲刺攻击 ──────────────────────────────────────────────────────
        private void CouchHit(Agent a, CouchAction act)
        {
            var (ox, oy, oz) = BodyOrigin(a);
            var w = AgentOps.WeaponOf(a);
            double reach = w.Length + 0.6;
            var (tx2, tz2) = AgentOps.ToWorld(ox, oz, a.Yaw, 0.35, -reach);
            double[] tips = { oy - 0.45, oy + 0.35 };
            double ty2 = tips[0];
            foreach (var b in Agents)
            {
                if (b == a || !b.Alive || b.Gone || b.Team == a.Team) continue;
                if (Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z)) > reach + 3) continue;
                foreach (var c in Capsules(b))
                {
                    double? hitAt = null;
                    foreach (var yy in tips) { if (DistToSegment(tx2, yy, tz2, c) <= c.R + 0.15) { hitAt = yy; break; } }
                    if (!hitAt.HasValue) continue;
                    ty2 = hitAt.Value;
                    double dx2 = b.X - a.X, dz2 = b.Z - a.Z;
                    double dl2 = Math.Sqrt(dx2 * dx2 + dz2 * dz2); if (dl2 < 1e-6) dl2 = 1;
                    double rel = Math.Max(0, ((a.Vx - b.Vx) * dx2 + (a.Vz - b.Vz) * dz2) / dl2);
                    double sb3 = BonusSpeed(a, w, Math.Min(3, rel / CouchSpeedRef - 1));
                    double raw3 = MeleeRaw(a, w, true, 1, 0) * Math.Pow(MeleeSpeedPower, sb3) * BonusDamage(a, w, true, false, AgentOps.Mounted(b));
                    if (c.IsMount) DamageMount(b, raw3, DamageType.Pierce, a);
                    else if (AgentOps.HasShield(b) && b.Action is BlockAction && Facing(b, a, b.Troop.Shield!.Coverage))
                    {
                        Events.Add(new BlockEvent { Attacker = a.Id, Target = b.Id, Shield = true, Parry = false, X = tx2, Y = ty2, Z = tz2 });
                        HurtShield(b, w, raw3);
                        Stagger(b, 0.9, true);
                    }
                    else
                    {
                        Damage(b, raw3, DamageType.Pierce, a, HitPartOf(b, ty2, tx2, tz2), HitKind.Couch, sb3, tx2, ty2, tz2);
                        if (b.Alive && !AgentOps.Mounted(b)) KnockDown(b, 1.5);
                    }
                    act.Cooldown = 1.2;
                    return;
                }
            }
        }

        // ── 伤害应用 ──────────────────────────────────────────────────────
        public void Damage(
            Agent b, double raw, DamageType type, Agent? by, HitPart part, HitKind kind, double sb,
            double x = double.NaN, double y = double.NaN, double z = double.NaN,
            Weapon? weapon = null, bool crush = false, bool forceAmbush = false, bool highGround = false)
        {
            if (!b.Alive) return;
            if (double.IsNaN(x)) x = b.X;
            if (double.IsNaN(y)) y = OriginY(b) + 1.3;
            if (double.IsNaN(z)) z = b.Z;

            b.LastCombatTime = Time;
            bool ambushed = forceAmbush && by != null && b.Team != by.Team;
            if (by != null)
            {
                by.LastCombatTime = Time;
                if (!forceAmbush && b.Team != by.Team && (by.Stealthed || Time <= by.AmbushReadyUntil))
                {
                    by.Stealthed = false;
                    by.AmbushReadyUntil = -1.0;
                    bool deadlyCounter = IsBushAssassin(by) && (b.Troop.Role == Role.Archer || IsSiegeHammer(b));
                    raw *= deadlyCounter ? 1.95 : 1.6;
                    ambushed = true;
                }
                if (Moba != null)
                {
                    if (kind == HitKind.Pierce && weapon == null && by.Y - b.Y >= 1.1) raw *= 1.20;
                    if (AgentOps.Mounted(by) && b.Troop.Role == Role.Archer) raw *= 1.25;
                }
            }

            double dmgTakenK = BonusTaken(b, kind == HitKind.Pierce && weapon == null);
            // 盾墙重甲：攻击来自正面 120° 以内只受三成伤害（绕侧 / 背后才打得动）
            if (b.Troop.Special == "bulwark" && by != null && !b.Routed)
            {
                double fx = AgentOps.ForwardX(b.Yaw), fz = AgentOps.ForwardZ(b.Yaw), dx = by.X - b.X, dz = by.Z - b.Z, dl = Math.Sqrt(dx * dx + dz * dz);
                if (dl > 1e-6 && (fx * dx + fz * dz) / dl > 0.5) dmgTakenK *= 0.3;
            }
            var A = b.Troop.Armor;
            double armor = part == HitPart.Head      ? A.Head
                         : part == HitPart.Neck      ? A.Head * 0.5
                         : part == HitPart.Shoulder  ? Math.Max(A.Body, A.Shoulder ?? 0)
                         : part == HitPart.Arm       ? (A.Arm ?? A.Body * 0.5)
                         : part == HitPart.Leg       ? A.Leg
                         : A.Body;
            armor *= b.ArmorMul;
            if (by?.Specialty == "Crossbow") armor *= 0.55;
            if (Time <= b.ArmorShredUntil) armor *= 0.55;
            if (highGround) armor *= 0.65;

            double locMult = part == HitPart.Head ? HeadMult : part == HitPart.Neck ? NeckMult
                           : part == HitPart.Arm  ? ArmMult  : part == HitPart.Leg  ? LegMult : 1.0;
            int ti = (int)type;
            double dmg = raw * (Moba?.DamageScale ?? DamageScale) * dmgTakenK * locMult;
            dmg = Math.Max(0, dmg - armor * Soak[ti] * Uniform(0.5, 1));
            dmg *= Math.Max(0, 1 - (armor / 100.0) * Reduce[ti] * Uniform(0.5, 1));
            if (IsExpedition && by != null && by.Team != b.Team && dmg > 0)
            {
                double facing = Facing(b, by.X - b.X, by.Z - b.Z);
                dmg *= FormationFactor(b, facing);
                if (facing < 0.5)
                {
                    b.Morale -= facing < -0.5 ? 6 : 3;
                    if (by.Specialty == "Duelist") dmg *= 1.25;
                }
                if (by.Specialty == "Halberd" && AgentOps.Mounted(b)) dmg *= 1.6;
                if (by.Specialty == "Breaker" && b.Guarding) dmg *= 2;
                if (by.Team == 0 && RushReady)
                {
                    RushReady = false;
                    RushUntil = Time + 8;
                    Events.Add(new AutoRushEvent());
                }
                if (by.Team == 0 && RushUntil > Time) dmg *= 1.3;
                if (by == Boss) dmg *= 1.35;
                if (b == Boss && Exposed)
                {
                    dmg *= 2;
                    if (dmg >= 18) BossPulse = Time + 14;
                }
            }
            dmg = Math.Round(dmg);
            if (b.ShieldBonusHp > 0.0 && Time <= b.ShieldBonusUntil)
            {
                double absorb = Math.Min(b.ShieldBonusHp, dmg);
                b.ShieldBonusHp -= absorb;
                dmg -= absorb;
            }
            b.Hp -= dmg;
            b.SinceHit = 0;
            bool killed = b.Hp <= 0;
            if (ambushed && by != null)
            {
                by.KillSurgeUntil = Math.Max(by.KillSurgeUntil, Time + 3.5);
                if (Moba != null)
                {
                    Moba.AddMerit(by.Team, MobaState.AmbushMerit);
                    Moba.TeamStats[by.Team].AmbushCrits++;
                }
                Events.Add(new AmbushEvent { AttackerId = by.Id, TargetId = b.Id, Damage = dmg, X = x, Y = y, Z = z });
            }
            if (highGround && by != null && b.Team != by.Team)
            {
                Events.Add(new HighGroundVolleyEvent { ArcherId = by.Id, TargetId = b.Id, Damage = dmg, X = x, Y = y, Z = z });
            }
            Events.Add(new HitEvent { Attacker = by?.Id ?? 0, Target = b.Id, Damage = dmg, Part = part, Kind = kind, X = x, Y = y, Z = z, Killed = killed, SpeedBonus = sb, Crush = crush });
            if (killed) { Kill(b, by); return; }

            if (weapon?.Knockdown == true && type == DamageType.Blunt && raw > KnockdownMin && !AgentOps.Mounted(b))
            {
                double chance = KnockdownMaxChance * (Math.Min(weapon.Weight, 6) / 6.0) * (Math.Min(raw, 40) / 40.0);
                if (crush || rng() < chance) { KnockDown(b, 1.8); return; }
            }
            string k2 = b.Action.Kind;
            if (dmg <= 0) return;
            if (k2 == "attack" || k2 == "draw" || k2 == "block" || k2 == "idle" || k2 == "couch" || k2 == "release" || k2 == "reload")
            {
                if (k2 == "attack" || k2 == "draw") Events.Add(new InterruptEvent { Target = b.Id });
                Stagger(b, type == DamageType.Blunt ? 0.6 : 0.42, crush || (type == DamageType.Blunt && dmg > 25));
            }
        }

        private void DamageMount(Agent rider, double raw, DamageType type, Agent? by)
        {
            var m = rider.Mount;
            if (m == null || !m.Alive) return;
            double armor2 = m.Def.Armor + (rider.Troop.Barding?.Armor ?? 0);
            int ti = (int)type;
            double dmg2 = Math.Max(0, raw - armor2 * Soak[ti] * Uniform(0.5, 1));
            dmg2 = Math.Round(dmg2 * Math.Max(0, 1 - (armor2 / 100.0) * Reduce[ti] * Uniform(0.5, 1)));
            m.Hp -= dmg2;
            var (xm, zm) = AgentOps.ToWorld(rider.X, rider.Z, rider.Yaw, 0, -0.6);
            Events.Add(new HitEvent { Attacker = by?.Id ?? 0, Target = rider.Id, Damage = dmg2, Part = HitPart.Mount, Kind = (HitKind)(int)type, X = xm, Y = rider.Y + 1.3, Z = zm, Killed = m.Hp <= 0, SpeedBonus = 0 });
            if (m.Hp <= 0)
            {
                m.Alive = false;
                rider.DeadMount = new DeadMountInfo { Kind = m.Kind, X = rider.X, Z = rider.Z, Yaw = rider.Yaw };
                Events.Add(new DismountEvent { AgentId = rider.Id });
                rider.Vx = AgentOps.ForwardX(rider.Yaw) * Math.Max(0, m.Speed) * 0.4;
                rider.Vz = AgentOps.ForwardZ(rider.Yaw) * Math.Max(0, m.Speed) * 0.4;
                int idx3 = Array.FindIndex(rider.Troop.Weapons, id => !WeaponsData.Weapons[id].Couch);
                if (WeaponsData.Weapons[rider.Troop.Weapons[rider.WeaponIdx]].Couch && idx3 >= 0) rider.WeaponIdx = idx3;
                Damage(rider, 6 + Math.Max(0, m.Speed), DamageType.Blunt, by, HitPart.Body, HitKind.Bump, 0);
                if (rider.Alive) KnockDown(rider, 1.6);
            }
        }

        private void Kill(Agent b, Agent? by)
        {
            b.Alive = false; b.Hp = 0;
            if (b.SquadLeader)
            {
                string g = Groups.GroupOf(b.Troop.Role);
                RallyCharges.Remove(g);
                foreach (var ally in Agents)
                    if (ally.Team == b.Team && ally.Alive && Groups.GroupOf(ally.Troop.Role) == g) ally.Morale -= 25;
            }
            b.Action = new DeadAction { T = 0 };
            if (b.Mount?.Alive == true)
            {
                b.Mount.Alive = false;
                b.LooseMount = new LooseMountInfo { Kind = b.Mount.Kind, X = b.X, Z = b.Z, Yaw = b.Yaw, Speed = Math.Max(4, b.Mount.Speed), Hp = b.Mount.Hp, Def = b.Mount.Def };
            }
            if (Moba != null && (uint)b.Team < (uint)Moba.TeamStats.Length)
            {
                Moba.TeamStats[b.Team].Losses++;
                if ((by == null || by.Team != b.Team) && (uint)(1 - b.Team) < (uint)Moba.TeamStats.Length)
                    Moba.TeamStats[1 - b.Team].Kills++;
            }
            if (by != null)
            {
                by.Kills++;
                if (Moba != null && by.Team != b.Team)
                {
                    Moba.AddMerit(by.Team, MobaState.KillMerit);
                    Moba.Economy[by.Team].Gold += 6.0;
                    Moba.Economy[by.Team].TotalGoldEarned += 6.0;
                    Moba.TeamStats[by.Team].GoldEarned = Moba.Economy[by.Team].TotalGoldEarned;
                    if (IsBushAssassin(by))
                    {
                        by.KillSurgeUntil = Math.Max(by.KillSurgeUntil, Time + 4.2);
                        by.LastCombatTime = Math.Min(by.LastCombatTime, Time - 0.85);
                    }
                }
            }
            Events.Add(new DeathEvent { AgentId = b.Id, Killer = by?.Id ?? 0 });
        }

        // ── 格挡与硬直 ────────────────────────────────────────────────────
        private void Blocked(Agent a, Agent b, Weapon w, double raw, double x, double y, double z)
        {
            bool shield2 = AgentOps.HasShield(b);
            double parryT = b.Action is BlockAction bbb ? bbb.T : 0;
            bool parry = !shield2 && parryT < ParryWindow;
            Events.Add(new BlockEvent { Attacker = a.Id, Target = b.Id, Shield = shield2, Parry = parry, X = x, Y = y, Z = z });
            if (shield2) HurtShield(b, w, raw);
            bool heavy = w.Cls == WeaponClass.TwoHanded || w.Weight >= 4;
            Stagger(a, 0.32 + w.Weight * 0.03 + (parry ? 0.25 : 0));
            if (b.Action is BlockAction bblk && !parry)
                bblk.Lock = heavy ? 0.45 : 0.2;
            double push = heavy ? 2.5 : 1.2;
            b.Vx += AgentOps.ForwardX(a.Yaw) * push;
            b.Vz += AgentOps.ForwardZ(a.Yaw) * push;
        }

        private void HurtShield(Agent b, Weapon w, double raw)
        {
            var sh = b.Troop.Shield!;
            double dmg3 = Math.Max(0, raw * (w.ShieldBonus ?? 1) - sh.Resistance) * (1 - 0.08 * b.Troop.Skills.Shield);
            b.ShieldHp -= dmg3;
            if (b.ShieldHp <= 0) { b.ShieldHp = 0; Events.Add(new ShieldBrokenEvent { Target = b.Id }); }
        }

        private bool Blocks(Agent b, Agent a, Dir dir)
        {
            if (!(b.Action is BlockAction bblk2)) return false;
            double bearing2 = Math.Abs(AgentOps.AngleDiff(AgentOps.YawTo(a.X - b.X, a.Z - b.Z), AgentOps.AimYaw(b)));
            if (AgentOps.HasShield(b))
            {
                var sh = b.Troop.Shield!;
                double lvl = b.Troop.Skills.Shield;
                double raise = 0.12 * (80.0 / sh.Speed) * (1 - 0.05 * lvl);
                return bearing2 < sh.Coverage + 0.04 * lvl && bblk2.T > raise;
            }
            if (bearing2 > 1.1) return false;
            double raise2 = 0.06 * (100.0 / AgentOps.WeaponOf(b).SpeedRating);
            return bblk2.Dir == Defs.BlockFor(dir) && bblk2.T > raise2;
        }

        private void Stagger(Agent a, double dur, bool heavy = false)
        {
            if (!a.Alive || a.Action is DownAction) return;
            a.Action = new StaggerAction { T = 0, Dur = dur, Heavy = heavy };
        }

        private void KnockDown(Agent a, double dur)
        {
            if (!a.Alive || AgentOps.Mounted(a)) return;
            a.Action = new DownAction { T = 0, Dur = dur };
            Events.Add(new KnockdownEvent { Target = a.Id });
        }

        private void Rear(Agent rider)
        {
            var m = rider.Mount!;
            m.Speed = 0; m.Stun = 1.4;
            if (!(rider.Action is DeadAction)) rider.Action = new StaggerAction { T = 0, Dur = 1.2, Heavy = false };
            Events.Add(new RearEvent { AgentId = rider.Id });
        }

        private bool Facing(Agent b, Agent a, double arc)
            => Math.Abs(AgentOps.AngleDiff(AgentOps.YawTo(a.X - b.X, a.Z - b.Z), AgentOps.AimYaw(b))) < arc;

        // ── 弓箭 ─────────────────────────────────────────────────────────
        public double Spread(Agent a, double drawT)
        {
            var w = AgentOps.WeaponOf(a);
            if (w.Cls == WeaponClass.Thrown)
                return 0.012 + (100 - (w.Accuracy ?? 90)) * 0.002 + Math.Min(1, AgentOps.SpeedOf(a) / 5) * 0.02;
            if (w.Cls == WeaponClass.Crossbow)
            {
                double prof = AgentOps.Proficiency(a, w);
                return 0.004 + (100 - (w.Accuracy ?? 95)) * 0.002 + 0.02 * Math.Max(0, Math.Min(1, (240 - prof) / 200.0))
                       + (drawT < 0.4 ? (0.4 - drawT) * 0.06 : 0) + Math.Min(1, AgentOps.SpeedOf(a) / 5) * 0.03;
            }
            double prof2 = AgentOps.Proficiency(a, w);
            double s = 0.006 + (100 - (w.Accuracy ?? 95)) * 0.002 + 0.03 * Math.Max(0, Math.Min(1, (260 - prof2) / 220.0));
            double settle = 0.9 * (100.0 / w.SpeedRating);
            if (drawT < settle) s += ((settle - drawT) / settle) * 0.07;
            if (drawT > settle + 2.5) s += Math.Min(0.06, (drawT - settle - 2.5) * 0.02);
            if (AgentOps.Mounted(a))
            {
                double top2 = Defs.MountTopSpeed(a.Mount!.Def, a.Troop.Skills.Riding);
                s += Math.Min(1, Math.Abs(a.Mount.Speed) / top2) * 0.045 * (1 - a.Troop.Skills.HorseArchery / 10.0);
            }
            else s += Math.Min(1, AgentOps.SpeedOf(a) / 5) * 0.035;
            return s;
        }

        private void Shoot(Agent a, double drawT)
        {
            var w = AgentOps.WeaponOf(a);
            bool thrown = w.Cls == WeaponClass.Thrown;
            if (thrown) { if (a.Ammo[a.WeaponIdx] <= 0) return; a.Ammo[a.WeaponIdx]--; }
            else if (w.Cls == WeaponClass.Crossbow) { if (!a.Loaded || a.Arrows <= 0) return; a.Loaded = false; a.Arrows--; }
            else { if (a.Arrows <= 0) return; a.Arrows--; }

            var s = a.Troop.Skills;
            double sp = Spread(a, drawT);
            var (ox2, oy2, oz2) = BodyOrigin(a);
            double v = w.MissileSpeed ?? ArrowSpeedConst;
            double sy = oy2 + ReleaseHeight;
            var aim = a.Input.Aim;
            double yaw2 = a.Input.Face, pitch = a.Input.AimPitch;
            if (aim.HasValue) yaw2 = AgentOps.YawTo(aim.Value.X - ox2, aim.Value.Z - oz2);
            double sx = ox2 + AgentOps.ForwardX(yaw2) * ReleaseAhead;
            double sz = oz2 + AgentOps.ForwardZ(yaw2) * ReleaseAhead;
            if (aim.HasValue)
            {
                double dx3 = aim.Value.X - sx, dz3 = aim.Value.Z - sz;
                double range2 = Math.Sqrt(dx3 * dx3 + dz3 * dz3);
                if (range2 > 0.5)
                {
                    yaw2 = AgentOps.YawTo(dx3, dz3);
                    if (a.Input.Lob)
                        pitch = BallisticPitchHigh(range2, aim.Value.Y - sy, v) ?? BallisticPitchLow(range2, aim.Value.Y - sy, v) ?? Math.Atan2(aim.Value.Y - sy, range2);
                    else
                        pitch = BallisticPitchLow(range2, aim.Value.Y - sy, v) ?? Math.Atan2(aim.Value.Y - sy, range2);
                }
            }
            yaw2   += (rng() - 0.5) * 2 * sp;
            pitch  += (rng() - 0.5) * 2 * sp;
            double cp2 = Math.Cos(pitch);
            double raw4 = thrown
                ? w.Thrust * (1 + PowerStrike * s.PowerStrike * 0.5)
                : w.Cls == WeaponClass.Crossbow ? w.Thrust + Defs.ArrowDamage
                : (w.Thrust + Defs.ArrowDamage) * (1 + PowerDraw * Math.Min(s.PowerDraw, (w.DrawReq ?? 0) + 4));
            raw4 *= Math.Pow(ProfStep, (AgentOps.Proficiency(a, w) - 100) / 100.0);
            if (AgentOps.Mounted(a) && Math.Abs(a.Mount!.Speed) > 1)
                raw4 *= 1 - 0.2 * (1 - s.HorseArchery / 10.0);
            raw4 *= BonusDamage(a, w, false, true, false);
            a.LastCombatTime = Time;
            bool ambushShot = a.Stealthed || Time <= a.AmbushReadyUntil;
            if (ambushShot) { a.Stealthed = false; a.AmbushReadyUntil = -1.0; raw4 *= 1.6; }
            bool highGroundShot = Moba != null && a.Troop.Role == Role.Archer && (a.Y >= 1.85 || (aim.HasValue && a.Y - aim.Value.Y >= 0.75));
            if (highGroundShot) raw4 *= 1.25;

            Projectiles.Add(new Projectile
            {
                Id = nextProjectile++, Owner = a.Id, Team = a.Team,
                X = sx, Y = sy, Z = sz,
                Vx = AgentOps.ForwardX(yaw2) * cp2 * v + a.Vx,
                Vy = Math.Sin(pitch) * v,
                Vz = AgentOps.ForwardZ(yaw2) * cp2 * v + a.Vz,
                Damage = raw4, Nominal = v, Stuck = false, StuckIn = null, Age = 0,
                Kind = thrown ? "javelin" : "arrow", Weapon = w.Id,
                Ambushed = ambushShot,
                HighGround = highGroundShot,
            });
            if (thrown && a.Ammo[a.WeaponIdx] == 0)
            {
                int idx4 = -1;
                for (int i = 0; i < a.Troop.Weapons.Length; i++)
                    if (i != a.WeaponIdx && WeaponsData.Weapons[a.Troop.Weapons[i]].Cls != WeaponClass.Thrown) { idx4 = i; break; }
                if (idx4 >= 0) a.Action = new SwapAction { T = 0, To = idx4 };
            }
            Events.Add(new ShootEvent { AgentId = a.Id });
        }

        private void PickUp()
        {
            foreach (var p in Projectiles)
            {
                if (!p.Stuck || p.StuckIn.HasValue || p.Taken || p.Age < 1) continue;
                foreach (var a in Grid.Near(p.X, p.Z, 0.8))
                {
                    if (!a.Alive || a.Gone || AgentOps.Mounted(a)) continue;
                    if (Math.Abs(a.X - p.X) > 0.8 || Math.Abs(a.Z - p.Z) > 0.8) continue;
                    int slot = Array.IndexOf(a.Troop.Weapons, p.Weapon);
                    if (p.Kind == "javelin" && slot >= 0 && a.Ammo[slot] < (WeaponsData.Weapons[p.Weapon].Stack ?? 0))
                    { a.Ammo[slot]++; p.Taken = true; break; }
                    bool hasBow = false;
                    foreach (var id in a.Troop.Weapons)
                        if (WeaponsData.Weapons[id].Cls == WeaponClass.Bow || WeaponsData.Weapons[id].Cls == WeaponClass.Crossbow) { hasBow = true; break; }
                    if (p.Kind == "arrow" && a.Troop.Arrows.HasValue && a.Arrows < a.Troop.Arrows.Value && hasBow)
                    { a.Arrows++; p.Taken = true; break; }
                }
            }
        }

        private void StepProjectiles(double dt)
        {
            foreach (var p in Projectiles)
            {
                p.Age += dt;
                if (p.Stuck) continue;
                double x0 = p.X, y0 = p.Y, z0 = p.Z;
                p.X += p.Vx * dt;
                p.Y += p.Vy * dt - 0.5 * GravityConst * dt * dt;
                p.Z += p.Vz * dt;
                p.Vy -= GravityConst * dt;
                double g1 = Terrain?.Height(p.X, p.Z) ?? 0;

                // MOBA 实体石墙截停平射箭矢（高抛飞越墙顶者不受阻挡）
                if (Moba != null)
                {
                    bool hitMobaWall = false;
                    foreach (var mw in Moba.Walls)
                    {
                        if (!mw.Contains(p.X, p.Z, 0.05)) continue;
                        double wTop = (Terrain?.HillHeight(mw.Cx, mw.Cz) ?? 1.4) + mw.Height;
                        if (p.Y <= wTop) { hitMobaWall = true; break; }
                    }
                    if (hitMobaWall) { p.Stuck = true; continue; }
                }

                // 攻城战：城墙实体砖体与关闭大城门阻截箭矢
                var swProj = Terrain?.Wall;
                if (swProj != null && Math.Abs(p.X) <= (swProj.HalfLength > 0 ? swProj.HalfLength : 40.0))
                {
                    bool inWallZ = Math.Abs(p.Z - swProj.Z) <= swProj.Thick * 0.5;
                    bool isOpenGate = Math.Abs(p.X) < swProj.Gate && !swProj.GateClosed && p.Y < swProj.TopY - 0.4;
                    if (inWallZ && !isOpenGate)
                    {
                        if (y0 >= swProj.TopY && p.Y <= swProj.TopY)
                        {
                            double kkTop = (y0 - swProj.TopY) / Math.Max(1e-6, y0 - p.Y);
                            p.X = x0 + (p.X - x0) * kkTop;
                            p.Z = z0 + (p.Z - z0) * kkTop;
                            p.Y = swProj.TopY + 0.05;
                            p.Stuck = true;
                            continue;
                        }
                        if (p.Y < swProj.TopY - 0.15)
                        {
                            p.Stuck = true;
                            continue;
                        }
                    }
                }

                if (p.Y <= g1)
                {
                    double g0 = Terrain?.Height(x0, z0) ?? 0;
                    double kk = (y0 - g0) / Math.Max(1e-6, (y0 - g0) - (p.Y - g1));
                    p.X = x0 + (p.X - x0) * kk;
                    p.Z = z0 + (p.Z - z0) * kk;
                    p.Y = (Terrain?.Height(p.X, p.Z) ?? 0) + 0.05;
                    p.Stuck = true;
                    continue;
                }
                var hit = ArrowHit(p, x0, y0, z0);
                if (hit != null) { p.Stuck = true; p.StuckIn = hit.Id; }
            }
            PickUp();
            CapMissiles();
        }

        private void CapMissiles()
        {
            int lying = 0;
            foreach (var q in Projectiles) if (q.Stuck && !q.StuckIn.HasValue) lying++;
            bool hasTaken = false;
            foreach (var q in Projectiles) if (q.Taken || q.StuckIn.HasValue) { hasTaken = true; break; }
            if (lying <= MaxLying && !hasTaken) return;
            int drop = Math.Max(0, lying - MaxLying);
            var keep = new List<Projectile>();
            foreach (var q in Projectiles)
            {
                if (q.Taken || q.StuckIn.HasValue) continue;
                if (q.Stuck && drop > 0) { drop--; continue; }
                keep.Add(q);
            }
            Projectiles.Clear();
            Projectiles.AddRange(keep);
        }

        private Agent? ArrowHit(Projectile p, double x0, double y0, double z0)
        {
            int steps = 4;
            if (Moba != null)
            {
                var shooter = byId.TryGetValue(p.Owner, out var src) ? src : null;
                for (int s = 1; s <= steps; s++)
                {
                    double ff = s / (double)steps;
                    double px = x0 + (p.X - x0) * ff, py = y0 + (p.Y - y0) * ff, pz = z0 + (p.Z - z0) * ff;
                    foreach (var st in Moba.Structures)
                    {
                        if (st.Destroyed || st.Team == p.Team) continue;
                        double topY = (Terrain?.HillHeight(st.Cx, st.Cz) ?? 1.4) + (st.IsCrystal ? 6.8 : (st.Tier == 2 ? 6.6 : 5.8));
                        if (py > topY) continue;
                        double d2 = (px - st.Cx) * (px - st.Cx) + (pz - st.Cz) * (pz - st.Cz);
                        if (d2 <= st.Radius * st.Radius)
                        {
                            p.X = px; p.Y = py; p.Z = pz; p.Stuck = true;
                            if (shooter != null) HitStructure(shooter, st, p.Damage, true);
                            return null;
                        }
                    }
                }
            }
            double half2 = Math.Sqrt((p.X - x0) * (p.X - x0) + (p.Z - z0) * (p.Z - z0)) / 2;
            var near2 = new List<(Agent b, List<Capsule> caps)>();
            foreach (var b in Grid.Near((p.X + x0) / 2, (p.Z + z0) / 2, half2 + 3))
            {
                if (!b.Alive || b.Gone || b.Id == p.Owner) continue;
                if (IsExpedition && byId.TryGetValue(p.Owner, out var owner) && owner.Team == b.Team) continue;
                near2.Add((b, Capsules(b)));
            }
            if (near2.Count == 0) return null;
            for (int s = 1; s <= steps; s++)
            {
                double ff = s / (double)steps;
                double px = x0 + (p.X - x0) * ff, py = y0 + (p.Y - y0) * ff, pz = z0 + (p.Z - z0) * ff;
                foreach (var (b, caps2) in near2)
                {
                    foreach (var c in caps2)
                    {
                        if (DistToSegment(px, py, pz, c) > c.R) continue;
                        if (IsExpedition && !b.Routed && (b.Guarding && b.ShieldHp > 0 || b.Troop.Special == "bulwark")
                            && Facing(b, -p.Vx, -p.Vz) >= 0.5 && rng() < 0.5)
                        {
                            p.X = px; p.Y = py; p.Z = pz; p.Stuck = true;
                            return null;
                        }
                        var swArrow = Terrain?.Wall;
                        if (swArrow != null && b.Y >= swArrow.TopY - 1.5
                            && (y0 < swArrow.TopY || (p.Vz * swArrow.Inside) > 0)
                            && rng() < 0.45)
                        {
                            p.X = px; p.Y = py; p.Z = pz;
                            p.Stuck = true;
                            return null;
                        }
                        double bearing3 = AgentOps.AngleDiff(AgentOps.YawTo(-p.Vx, -p.Vz), b.Yaw);
                        if (!c.IsMount && AgentOps.ShieldOnBack(b) && Math.Abs(bearing3) > Math.PI - 0.9)
                        {
                            Events.Add(new BlockEvent { Attacker = p.Owner, Target = b.Id, Shield = true, Parry = false, X = px, Y = py, Z = pz });
                            b.ShieldHp = Math.Max(0, b.ShieldHp - Math.Max(0, p.Damage - b.Troop.Shield!.Resistance));
                            return b;
                        }
                        if (!c.IsMount && AgentOps.HasShield(b))
                        {
                            var sh2 = b.Troop.Shield!;
                            double lvl2 = b.Troop.Skills.Shield;
                            bool raised2 = b.Action is BlockAction && Math.Abs(bearing3) < sh2.Coverage + 0.04 * lvl2 + BonusCoverage(b);
                            bool onArm = bearing3 > 0.2 && bearing3 < 1.1;
                            if (raised2 || onArm)
                            {
                                Events.Add(new BlockEvent { Attacker = p.Owner, Target = b.Id, Shield = true, Parry = false, X = px, Y = py, Z = pz });
                                double shWear = Math.Max(0, p.Damage * (p.Kind == "javelin" ? 1.5 : 1) - sh2.Resistance) * (1 - 0.08 * lvl2) * (IsShieldGuardian(b) ? 0.65 : 1.0);
                                b.ShieldHp = Math.Max(0, b.ShieldHp - shWear);
                                if (b.ShieldHp == 0) Events.Add(new ShieldBrokenEvent { Target = b.Id });
                                return b;
                            }
                        }
                        var by2v = byId.TryGetValue(p.Owner, out var bySrc) ? bySrc : null;
                        double rv = Math.Sqrt((p.Vx - b.Vx) * (p.Vx - b.Vx) + p.Vy * p.Vy + (p.Vz - b.Vz) * (p.Vz - b.Vz));
                        double sb5 = Math.Max(-1, Math.Min(1, rv / p.Nominal - 1));
                        double raw5 = p.Damage * Uniform(0.9, 1) * Math.Pow(MissileSpeedPower, sb5);
                        if (c.IsMount) { DamageMount(b, raw5, DamageType.Pierce, by2v); return b; }
                        var part2 = HitPartOf(b, py, px, pz);
                        if (part2 == HitPart.Head) raw5 *= MissileHeadMult;
                        Damage(b, raw5, DamageType.Pierce, by2v, part2, HitKind.Pierce, sb5, px, py, pz, forceAmbush: p.Ambushed, highGround: p.HighGround);
                        return b;
                    }
                }
            }
            return null;
        }

        // ── 士气 ─────────────────────────────────────────────────────────
        private void UpdateMorale(double dt)
        {
            // 注意：TS 用 for...of 遍历 events，push 进去的新事件也会被迭代到
            // (CommanderEvent 不匹配任何处理分支，所以迭不迭代结果一样)。
            // C# foreach 禁止中途修改集合，改用 for(int i=0;...) 与 TS 行为一致。
            for (int _mei = 0; _mei < Events.Count; _mei++)
            {
                var e = Events[_mei];
                switch (e)
                {
                    case DeathEvent de:
                    {
                        byId.TryGetValue(de.AgentId, out var v);
                        byId.TryGetValue(de.Killer, out var k);
                        if (v == null) break;
                        MoraleNear(v, MoraleRadius, a => a.Team == v.Team ? -MoraleCasualty : 0);
                        if (k != null) MoraleNear(k, MoraleRadius, a => a.Team == k.Team ? MoraleKill : 0);
                        if (Commander[v.Team] == v.Id)
                        {
                            double pen = Moba != null ? 8.0 : MoraleCommander;
                            foreach (var a in Agents) if (a.Alive && a.Team == v.Team) a.Morale -= pen;
                            Events.Add(new CommanderEvent { Team = v.Team });
                        }
                        break;
                    }
                    case RoutEvent re:
                    {
                        byId.TryGetValue(re.AgentId, out var v);
                        if (v != null) MoraleNear(v, MoraleRadius, a => a.Team == v.Team && !a.Routed ? -MoraleRoutNearby : 0);
                        break;
                    }
                    case HitEvent he when he.Part != HitPart.Mount:
                    {
                        if (byId.TryGetValue(he.Target, out var v) && v.Alive)
                            v.Morale -= Math.Min(6, he.Damage * 0.12);
                        break;
                    }
                }
            }

            for (int team = 0; team <= 1; team++)
            {
                var n = Alive(team);
                if (n.Count > 0) { double sum = 0; foreach (var ag in n) sum += ag.Morale; Morale[team] = sum / n.Count / 100.0; } else Morale[team] = 0;
            }
            // 计算每队士气恢复目标
            double[] rest = { 0, 0 };
            for (int team = 0; team <= 1; team++)
            {
                int other = 1 - team;
                double left = CountAlive(team, excludeRouted: true) + Reserves[team].Count;
                double foes = CountAlive(other, excludeRouted: true) + Reserves[other].Count;
                double odds = Math.Max(-1, Math.Min(1, (left - foes) / Math.Max(1, left + foes) * 2));
                if (Moba != null)
                {
                    int towerDiff = Moba.DestroyedTowers(other) - Moba.DestroyedTowers(team);
                    rest[team] = 66.0 + odds * 12.0 + towerDiff * 4.5;
                }
                else
                {
                    double fielded = Initial[team] + Reserves[team].Count;
                    double lost = 1 - left / Math.Max(1, fielded);
                    rest[team] = StartMorale[team] * (1 - lost * 0.9) + odds * 10;
                }
            }
            foreach (var a in Agents)
            {
                if (!a.Alive || a.Gone) continue;
                a.Morale += (rest[a.Team] - a.Morale) * Math.Min(1, dt * (a.Routed && a.SinceHit > 4 ? 0.06 : 0.03));
                a.Morale = Math.Max(0, Math.Min(100, a.Morale));
                if (a.IsPlayer) continue;
                double panic = Moba != null ? 10.0 : MoralePanic;
                bool steadfast = false;
                if (Moba != null)
                {
                    if (Commander[a.Team].HasValue && byId.TryGetValue(Commander[a.Team]!.Value, out var cmdAgent) && cmdAgent.Alive && !cmdAgent.Gone)
                    {
                        if ((a.X - cmdAgent.X) * (a.X - cmdAgent.X) + (a.Z - cmdAgent.Z) * (a.Z - cmdAgent.Z) <= 14.0 * 14.0)
                            steadfast = true;
                    }
                    if (!steadfast)
                    {
                        foreach (var st in Moba.Structures)
                        {
                            if (!st.Destroyed && st.Team == a.Team && (a.X - st.Cx) * (a.X - st.Cx) + (a.Z - st.Cz) * (a.Z - st.Cz) <= 14.0 * 14.0)
                            { steadfast = true; break; }
                        }
                    }
                }
                if (RallyReady && a.Team == 0 && (a.Routed || a.Morale < 30))
                {
                    RallyReady = false;
                    foreach (var ally in Agents)
                    {
                        if (ally.Team != 0 || !ally.Alive || ally.Gone) continue;
                        ally.Morale = Math.Max(80, ally.Morale);
                        ally.Routed = false;
                    }
                    Events.Add(new AutoRallyEvent());
                }
                if (!a.Routed && a.Morale < panic && !Inspired(a) && !steadfast && !(IsExpedition && Steady(a)))
                {
                    a.Routed = true;
                    a.Action = new IdleAction();
                    Events.Add(new RoutEvent { AgentId = a.Id });
                    MoraleNear(a, MoraleRadius, o => o.Team == a.Team && !o.Routed ? -MoraleRoutNearby : 0);
                }
                else if (a.Routed && a.Morale > MoraleRally && a.SinceHit > 6)
                    a.Routed = false;
            }
            if (Winner == null && Moba == null)
            {
                for (int team = 0; team <= 1; team++)
                {
                    double left = CountAlive(team, excludeRouted: true) + Reserves[team].Count;
                    if (left == 0 && Initial[team] > 0) Winner = 1 - team;
                }
            }
        }

        private void MoraleNear(Agent c, double r, Func<Agent, double> delta)
        {
            var near2 = new List<Agent>();
            foreach (var a in Agents)
            {
                if (a == c || !a.Alive || a.Gone) continue;
                if (Math.Sqrt((a.X - c.X) * (a.X - c.X) + (a.Z - c.Z) * (a.Z - c.Z)) < r) near2.Add(a);
            }
            near2.Sort((p, q) =>
                Math.Sqrt((p.X - c.X) * (p.X - c.X) + (p.Z - c.Z) * (p.Z - c.Z))
                    .CompareTo(Math.Sqrt((q.X - c.X) * (q.X - c.X) + (q.Z - c.Z) * (q.Z - c.Z))));
            int limit = Math.Min(10, near2.Count);
            for (int i = 0; i < limit; i++)
            {
                var a = near2[i];
                double d = delta(a);
                a.Morale += d < 0 ? d * (MoraleMult.TryGetValue(a.Id, out double mm) ? mm : 1) * (1 - BannerFor(a, BannerKind.Morale)) * (Inspired(a) ? 0.5 : 1) : d;
                a.Morale = Math.Max(0, Math.Min(100, a.Morale));
            }
        }

        // ── 增援 ─────────────────────────────────────────────────────────
        private void Reinforce()
        {
            for (int team = 0; team <= 1; team++)
            {
                var queue = Reserves[team];
                if (queue.Count == 0 || double.IsPositiveInfinity(FieldCap[team])) continue;
                int onField = CountAlive(team, excludeRouted: true);
                if (onField > FieldCap[team] * 0.5) continue;
                int present = CountAlive(team);
                int n = (int)Math.Min(queue.Count, FieldCap[team] - present);
                if (n <= 0) continue;
                var line = SpawnLine[team];
                for (int i = 0; i < n; i++)
                {
                    string id2 = queue[0]; queue.RemoveAt(0);
                    double col = i % 12 - 5.5, row = Math.Floor(i / 12.0);
                    var a = Spawn(id2, col * 1.8, line.Z + (team == 0 ? 1 : -1) * row * 2, line.Yaw);
                    a.FormationBlock = Deploy.BlockFor(Plan, a);
                    // 围攻增援：已删除 dismountNow 调用
                    Events.Add(new SpawnEvent { AgentId = a.Id });
                }
                Waves[team]++;
            }
        }

        // ── 旗帜 ─────────────────────────────────────────────────────────
        private void UpdateBanners()
        {
            foreach (var b in Banners)
            {
                var bearer = b.Bearer.HasValue && byId.TryGetValue(b.Bearer.Value, out var ag) ? ag : null;
                if (bearer != null && bearer.Alive && !bearer.Gone && !bearer.Routed)
                { b.X = bearer.X; b.Z = bearer.Z; b.Dropped = false; continue; }
                if (!b.Dropped)
                { b.Dropped = true; b.Bearer = null; Events.Add(new BannerEvent { Team = b.Team, Lost = true }); }
                foreach (var a in Agents)
                {
                    if (!a.Alive || a.Gone || a.Routed || a.Team != b.Team || a.IsPlayer) continue;
                    if (Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z)) < 1.2)
                    { b.Bearer = a.Id; b.Dropped = false; Events.Add(new BannerEvent { Team = b.Team, Lost = false }); break; }
                }
            }
        }

        // ── 队长与战旗任命 ───────────────────────────────────────────────
        public void AppointCaptains(string[] bannerKinds, string[] groups)
        {
            foreach (var a in Agents)
            {
                var g = a.Troop.CaptainOf;
                if (g != null && a.Alive && !a.Gone && !Captains[a.Team].ContainsKey(g))
                    Captains[a.Team][g] = a.Id;
            }
            for (int team = 0; team <= 1; team++)
            {
                if (team >= bannerKinds.Length || team >= groups.Length) continue;
                string group2 = groups[team];
                BannerKind kind2 = ParseBannerKind(bannerKinds[team]);
                Agent? bearer = null;
                foreach (var a in Agents)
                {
                    if (!a.Alive || a.Gone || a.IsPlayer || a.Team != team) continue;
                    if (GroupOfRole(a) != group2) continue;
                    if (Captains[team].TryGetValue(group2, out int captId) && captId == a.Id) continue;
                    bearer = a; break;
                }
                if (bearer == null) continue;
                Banners.Add(new Banner { Kind = kind2, Team = team, Group = group2, Bearer = bearer.Id, X = bearer.X, Z = bearer.Z, Dropped = false });
            }
        }

        private static BannerKind ParseBannerKind(string s) => s switch
        {
            "speed"     => BannerKind.Speed,
            "ranged"    => BannerKind.Ranged,
            "vsMounted" => BannerKind.VsMounted,
            "morale"    => BannerKind.Morale,
            _           => BannerKind.Damage
        };

        private static string GroupOfRole(Agent a)
            => a.Troop.Role == Role.Archer ? "arch" : a.Troop.Role == Role.Cavalry ? "cav" : a.Troop.Role == Role.HorseArcher ? "ha" : "inf";

        // ── 特殊兵种（11-20 玩法版新敌种）──────────────────────────────────
        public const double SapperFuse = 2.0, SapperRadius = 5.0, SapperDamage = 70, StandardRadius = 12, StandardFall = 25;
        /// <summary>轻 RTS 爆破伤害（MOBA 里不再误伤友军，70 时每次爆炸平均带走 2.2 人，对近战集团过强）。</summary>
        public const double MobaSapperDamage = 55;

        /// <summary>身边有活着的鼓舞旗手（同一方、12 码内、旗手没溃逃）。</summary>
        bool Inspired(Agent a)
        {
            foreach (var s in Agents)
            {
                if (s.Troop.Special != "standard" || s.Team != a.Team || !s.Alive || s.Gone || s.Routed || s == a) continue;
                if ((s.X - a.X) * (s.X - a.X) + (s.Z - a.Z) * (s.Z - a.Z) < StandardRadius * StandardRadius) return true;
            }
            return false;
        }

        /// <summary>每步：爆破兵碰到敌人就自爆；鼓舞旗手倒下时周围友军一下子掉士气。</summary>
        void Specials()
        {
            List<Agent>? blow = null;
            foreach (var a in Agents)
            {
                if (a.Troop.Special != "sapper" || !a.Alive || a.Gone || a.Routed) continue;
                foreach (var e in Agents)
                {
                    if (e.Team == a.Team || !e.Alive || e.Gone || e.Routed) continue;
                    if ((e.X - a.X) * (e.X - a.X) + (e.Z - a.Z) * (e.Z - a.Z) < SapperFuse * SapperFuse) { (blow ??= new()).Add(a); break; }
                }
            }
            if (blow != null)
                foreach (var a in blow)
                {
                    if (!a.Alive) continue;
                    Events.Add(new BlastEvent { AgentId = a.Id, X = a.X, Z = a.Z, R = SapperRadius });
                    Kill(a, null);
                    foreach (var v in Agents.ToArray())
                    {
                        if (!v.Alive || v.Gone || v == a) continue;
                        if (Moba != null && v.Team == a.Team) continue;
                        double d = Math.Sqrt((v.X - a.X) * (v.X - a.X) + (v.Z - a.Z) * (v.Z - a.Z));
                        if (d >= SapperRadius) continue;
                        double k = 1 - d / SapperRadius;
                        Damage(v, (Moba != null ? MobaSapperDamage : SapperDamage) * (0.4 + 0.6 * k), DamageType.Blunt, a, HitPart.Body, HitKind.Bump, 0, crush: k > 0.5);
                        if (v.Alive && k > 0.4 && !AgentOps.Mounted(v)) KnockDown(v, 1.4);
                    }
                }
            foreach (var e in Events)
                if (e is DeathEvent de && byId.TryGetValue(de.AgentId, out var dead) && dead.Troop.Special == "standard")
                    MoraleNear(dead, StandardRadius, o => o.Team == dead.Team ? -StandardFall : 0);
        }

        // ── 专长与战旗加成 ────────────────────────────────────────────────
        private CaptainPerks? PerksFor(Agent a)
        {
            FormationOf.TryGetValue(a.Id, out var f);
            string g = f.Group ?? GroupOfRole(a);
            if (!Captains[a.Team].TryGetValue(g, out int captId)) return null;
            if (!byId.TryGetValue(captId, out var c) || !c.Alive) return null;
            return c.Troop.CaptainPerks;
        }

        private double BannerFor(Agent a, BannerKind kind)
        {
            FormationOf.TryGetValue(a.Id, out var f);
            string group3 = f.Group ?? GroupOfRole(a);
            foreach (var b in Banners)
            {
                if (b.Team != a.Team || b.Kind != kind || b.Dropped) continue;
                if (b.Group != group3) continue;
                if (Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z)) < BannerData.BannerRadius)
                    return BannerData.BannerValue;
            }
            return 0;
        }

        private Arrangement ArrangementOf(Agent a)
        {
            if (FormationOf.TryGetValue(a.Id, out var f)) return f.Arrangement;
            return Arrangement.Line;
        }

        private double BonusDamage(Agent a, Weapon w, bool thrust, bool ranged, bool targetMounted)
        {
            var p = PerksFor(a);
            double k = 1;
            bool inf = !AgentOps.Mounted(a) && !ranged;
            if (p?.SharpenTheTip == true && inf && thrust && w.Cls == WeaponClass.Polearm) k *= 1.05;
            if (p?.Braced == true && inf && targetMounted) k *= 1.1;
            if (ranged && w.Cls == WeaponClass.Bow)
            {
                if (p?.BowControl == true) k *= 1.05;
                if (p?.StrongBows == true) k *= 1.05;
            }
            k *= 1 + BannerFor(a, ranged ? BannerKind.Ranged : BannerKind.Damage);
            if (targetMounted) k *= 1 + BannerFor(a, BannerKind.VsMounted);
            return k;
        }

        private double BonusTaken(Agent b, bool ranged)
        {
            var p = PerksFor(b);
            if (!ranged && p?.Basher == true && ArrangementOf(b) == Arrangement.Shieldwall) return 0.96;
            return 1;
        }

        private double BonusCoverage(Agent b)
        {
            var p = PerksFor(b);
            return p?.ShieldWall == true && ArrangementOf(b) == Arrangement.Shieldwall ? 0.25 : 0;
        }

        private double BonusSpeed(Agent a, Weapon w, double sb)
        {
            var p = PerksFor(a);
            return p?.Lancer == true && AgentOps.Mounted(a) && w.Cls == WeaponClass.Polearm && sb > 0
                ? Math.Log(1 + 1.3 * (Math.Pow(2, sb) - 1), 2) : sb;
        }

        public double ProfBonus(Agent a, Weapon w)
        {
            var p = PerksFor(a);
            return p?.StrongGrip == true && w.Cls == WeaponClass.TwoHanded && !AgentOps.Mounted(a) ? 30 : 0;
        }

        public double SpeedBonus(Agent a)
        {
            double sp = 1 + BannerFor(a, BannerKind.Speed);
            if (Time <= a.HasteUntil) sp *= 1.30;
            if (Time <= a.KillSurgeUntil) sp *= 1.32;
            return sp;
        }

        // ── 围攻（已删除） ───────────────────────────────────────────────
        // Siege => false；Ladders 始终为空；下列方法保留签名但无逻辑
        public void DismountNow(Agent a)
        {
            if (a.Mount == null) return;
            a.Mount.Alive = false;
            a.Mount = null;
            int idx5 = Array.FindIndex(a.Troop.Weapons, id => !WeaponsData.Weapons[id].Couch && WeaponsData.Weapons[id].Cls != WeaponClass.Bow);
            if (idx5 >= 0) a.WeaponIdx = idx5;
        }

        // ── 工具方法 ─────────────────────────────────────────────────────
        /// <summary>点到线段的距离（胶囊碰撞检测）。</summary>
        private static double DistToSegment(double x, double y, double z, Capsule c)
        {
            double abx = c.Bx - c.Ax, aby = c.By - c.Ay, abz = c.Bz - c.Az;
            double apx = x  - c.Ax, apy = y  - c.Ay, apz = z  - c.Az;
            double len2 = abx * abx + aby * aby + abz * abz;
            double t = len2 > 0 ? Math.Max(0, Math.Min(1, (apx * abx + apy * aby + apz * abz) / len2)) : 0;
            double dx4 = apx - abx * t, dy4 = apy - aby * t, dz4 = apz - abz * t;
            return Math.Sqrt(dx4 * dx4 + dy4 * dy4 + dz4 * dz4);
        }
    }
}
