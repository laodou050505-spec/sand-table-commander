using System;
using System.Collections.Generic;
using UnityEngine;

namespace WarTable.Sim
{
    /// <summary>MOBA 实体隔墙矩形阻挡体（模拟空间坐标：x = -UnityX, z = UnityZ）。</summary>
    public sealed class MobaWallBox
    {
        public string Name = "";
        public double Cx, Cz;
        public double HalfW, HalfD;
        public double Height;

        public bool Contains(double x, double z, double pad = 0.0)
            => Math.Abs(x - Cx) <= HalfW + pad && Math.Abs(z - Cz) <= HalfD + pad;
    }

    /// <summary>MOBA 防御箭楼与核心主堡（含分层城防加固、自动锁敌与被拆毁废墟）。</summary>
    public sealed class MobaStructure
    {
        public string Id = "";
        public string Name = "";
        public int Team;
        /// <summary>-1=西路，0=中核主堡，+1=东路。</summary>
        public int Lane;
        /// <summary>1=外箭楼，2=高地箭楼，3=核心主堡。</summary>
        public int Tier;
        public bool IsCrystal;
        public double Cx, Cz;
        public double Radius;
        public double Hp, MaxHp;
        public double Range;
        public double Cooldown;
        public double Damage;
        public double CooldownLeft;
        public int LastTargetId;
        public bool Destroyed => Hp <= 0.0;

        /// <summary>
        /// 分层城防加固：
        /// - 高地箭楼（Tier=2）：同路外箭楼（Tier=1）尚存时享受 40% 加固减伤；
        /// - 核心主堡（IsCrystal）：两路（西或东）中尚未有一路外塔+高地塔全破时，享受 60% 加固减伤。
        /// </summary>
        public bool Shielded(MobaState arena)
        {
            if (Destroyed) return false;
            if (!IsCrystal)
            {
                if (Tier != 2) return false;
                foreach (var s in arena.Structures)
                    if (!s.IsCrystal && s.Team == Team && s.Lane == Lane && s.Tier == 1 && !s.Destroyed)
                        return true;
                return false;
            }
            bool westOpen = true, eastOpen = true;
            foreach (var s in arena.Structures)
            {
                if (s.IsCrystal || s.Team != Team || s.Destroyed) continue;
                if (s.Lane < 0) westOpen = false;
                else if (s.Lane > 0) eastOpen = false;
            }
            return !(westOpen || eastOpen);
        }
    }

    /// <summary>MOBA 伏击草丛区域（Sim 空间圆形半径）。</summary>
    public sealed class MobaBushZone
    {
        public string Name = "";
        public double Cx, Cz, Radius;
        public bool Contains(double x, double z)
            => (x - Cx) * (x - Cx) + (z - Cz) * (z - Cz) <= Radius * Radius;
    }

    /// <summary>中央战魂圣泉祭坛（占领增益 + 定时增援）。</summary>
    public sealed class MobaAltar
    {
        public double Cx, Cz, Radius;
        /// <summary>占领进度：[-1, +1]，<= -1 蓝方占领，>= +1 红方占领，0 中立。</summary>
        public double Progress;
        /// <summary>当前拥有方：-1=中立，0=蓝，1=红。</summary>
        public int Owner = -1;
        public double SpawnTimer;
    }

    /// <summary>河道中立神符点（"haste" 疾风 / "shield" 铁壁）。</summary>
    public sealed class MobaRune
    {
        public string Id = "";
        public double Cx, Cz, Radius;
        public bool Active;
        public double RespawnTimer;
    }

    /// <summary>
    /// 19 节点图寻路器：覆盖东西两路推塔通道、中央河道与野区高低口，预计算 19×19 Floyd-Warshall 最短路，
    /// 结合射线视线检测保证近战步兵与高速骑兵零穿墙、丝滑绕墙包抄。
    /// </summary>
    public sealed class MobaNav
    {
        public readonly (double X, double Z)[] Nodes;
        private readonly int[,] _next;
        private readonly double[,] _dist;
        private readonly MobaState _arena;
        private readonly double[] _ds, _dg;
        private readonly bool[] _startOk, _goalOk;

        public MobaNav(MobaState arena)
        {
            _arena = arena;
            // 23 节点全部置于 1.4× 大地图 Sim 坐标系中严格无障碍宽阔通道心
            Nodes = new (double X, double Z)[]
            {
                (  0.0,  34.0), // 0: 蓝主堡前广场
                (  0.0, -34.0), // 1: 红主堡前广场
                (  0.0,   0.0), // 2: 中央战旗高台
                (-18.5,   0.0), // 3: Sim 西偏(-18.5)补给营口
                ( 18.5,   0.0), // 4: Sim 东偏(+18.5)补给营口
                (-18.5,  24.5), // 5: 东南野区高台
                ( 18.5,  24.5), // 6: 西南野区高台
                (-18.5, -24.5), // 7: 东北野区高台
                ( 18.5, -24.5), // 8: 西北野区高台
                (-35.0,  26.0), // 9: 蓝侧-X边路内通道口
                ( 35.0,  26.0), // 10: 蓝侧+X边路内通道口
                (-35.0, -26.0), // 11: 红侧-X边路内通道口
                ( 35.0, -26.0), // 12: 红侧+X边路内通道口
                (-24.0,  46.0), // 13: 蓝高地-X入口
                ( 24.0,  46.0), // 14: 蓝高地+X入口
                (-24.0, -46.0), // 15: 红高地-X入口
                ( 24.0, -46.0), // 16: 红高地+X入口
                (-35.0,   6.5), // 17: -X河口南草角
                ( 35.0,   6.5), // 18: +X河口南草角
                (-35.0,  -6.5), // 19: -X河口北草角
                ( 35.0,  -6.5), // 20: +X河口北草角
                (-47.5,   0.0), // 21: -X外缘草丛通道
                ( 47.5,   0.0), // 22: +X外缘草丛通道
            };

            int n = Nodes.Length;
            _ds = new double[n];
            _dg = new double[n];
            _startOk = new bool[n];
            _goalOk = new bool[n];
            _next = new int[n, n];
            _dist = new double[n, n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    _next[i, j] = -1;
                    _dist[i, j] = (i == j) ? 0.0 : 1e9;
                }

            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    if (!HasLineOfSight(Nodes[i].X, Nodes[i].Z, Nodes[j].X, Nodes[j].Z, 1.15)) continue;
                    double d = Math.Sqrt((Nodes[j].X - Nodes[i].X) * (Nodes[j].X - Nodes[i].X)
                                       + (Nodes[j].Z - Nodes[i].Z) * (Nodes[j].Z - Nodes[i].Z));
                    _dist[i, j] = _dist[j, i] = d;
                    _next[i, j] = j;
                    _next[j, i] = i;
                }
            }

            // Floyd-Warshall 全对最短路预计算
            for (int k = 0; k < n; k++)
                for (int i = 0; i < n; i++)
                {
                    if (_dist[i, k] >= 1e8) continue;
                    for (int j = 0; j < n; j++)
                    {
                        double alt = _dist[i, k] + _dist[k, j];
                        if (alt < _dist[i, j])
                        {
                            _dist[i, j] = alt;
                            _next[i, j] = _next[i, k];
                        }
                    }
                }
        }

        /// <summary>线段视线与通行检测：采用解析 Slab（AABB）与线段最近点（圆）精确求交，O(墙+塔) 零步进。</summary>
        public bool HasLineOfSight(double x0, double z0, double x1, double z1, double pad = 0.85, MobaStructure? ignoreStruct = null)
        {
            double dx = x1 - x0, dz = z1 - z0;
            double len2 = dx * dx + dz * dz;
            if (len2 < 1e-8) return true;

            // 与原离散采样首尾点严格对齐，避免贴墙/贴塔身位在起止点被膨胀壳自锁
            double steps = Math.Max(4.0, Math.Ceiling(Math.Sqrt(len2) / 0.75));
            double tStart = 1.0 / steps;
            double tEnd = 1.0 - tStart;

            // 1. 线段-AABB 精确 Slab 求交
            var walls = _arena.Walls;
            for (int wi = 0; wi < walls.Count; wi++)
            {
                var w = walls[wi];
                double hx = w.HalfW + pad, hz = w.HalfD + pad;
                double minX = w.Cx - hx, maxX = w.Cx + hx;
                double minZ = w.Cz - hz, maxZ = w.Cz + hz;

                double tMin = tStart, tMax = tEnd;
                if (Math.Abs(dx) < 1e-9)
                {
                    if (x0 < minX || x0 > maxX) continue;
                }
                else
                {
                    double invDx = 1.0 / dx;
                    double t1 = (minX - x0) * invDx;
                    double t2 = (maxX - x0) * invDx;
                    if (t1 > t2) (t1, t2) = (t2, t1);
                    if (t1 > tMin) tMin = t1;
                    if (t2 < tMax) tMax = t2;
                    if (tMin > tMax) continue;
                }

                if (Math.Abs(dz) < 1e-9)
                {
                    if (z0 < minZ || z0 > maxZ) continue;
                }
                else
                {
                    double invDz = 1.0 / dz;
                    double t1 = (minZ - z0) * invDz;
                    double t2 = (maxZ - z0) * invDz;
                    if (t1 > t2) (t1, t2) = (t2, t1);
                    if (t1 > tMin) tMin = t1;
                    if (t2 < tMax) tMax = t2;
                    if (tMin > tMax) continue;
                }
                return false;
            }

            // 2. 线段-圆精确最近点检测（防御箭楼/主堡）
            double invLen2 = 1.0 / len2;
            var structs = _arena.Structures;
            for (int si = 0; si < structs.Count; si++)
            {
                var s = structs[si];
                if (s.Destroyed || s == ignoreStruct) continue;
                double proj = ((s.Cx - x0) * dx + (s.Cz - z0) * dz) * invLen2;
                if (proj < tStart) proj = tStart;
                else if (proj > tEnd) proj = tEnd;
                double px = x0 + dx * proj - s.Cx;
                double pz = z0 + dz * proj - s.Cz;
                double minR = s.Radius + pad * 0.75;
                if (px * px + pz * pz <= minR * minR) return false;
            }
            return true;
        }

        /// <summary>给定起点与终点（可选忽略目标防御塔本身），O(N) 预判起终可见性后纯查表返回下一帧移动路点。</summary>
        public (double X, double Z) SteerTarget(double x, double z, double tx, double tz, double pad = 0.9, MobaStructure? ignoreTarget = null)
        {
            if (HasLineOfSight(x, z, tx, tz, pad, ignoreTarget))
                return (tx, tz);

            int n = Nodes.Length;
            for (int s = 0; s < n; s++)
            {
                double nx = Nodes[s].X - x, nz = Nodes[s].Z - z;
                double d = Math.Sqrt(nx * nx + nz * nz);
                _ds[s] = d;
                _startOk[s] = d <= 3.5 || HasLineOfSight(x, z, Nodes[s].X, Nodes[s].Z, 0.75);
            }
            for (int g = 0; g < n; g++)
            {
                double gx = Nodes[g].X - tx, gz = Nodes[g].Z - tz;
                double d = Math.Sqrt(gx * gx + gz * gz);
                _dg[g] = d;
                _goalOk[g] = d <= 5.0 || HasLineOfSight(Nodes[g].X, Nodes[g].Z, tx, tz, 0.75, ignoreTarget);
            }

            int bestStart = -1, bestGoal = -1;
            double bestCost = 1e9;
            for (int s = 0; s < n; s++)
            {
                if (!_startOk[s]) continue;
                double ds = _ds[s];
                for (int g = 0; g < n; g++)
                {
                    if (!_goalOk[g]) continue;
                    if (_next[s, g] < 0 && s != g) continue;
                    double total = ds + _dist[s, g] + _dg[g];
                    if (total < bestCost) { bestCost = total; bestStart = s; bestGoal = g; }
                }
            }

            if (bestStart >= 0)
            {
                // 如果已非常靠近 bestStart，前跳到 _next[bestStart, bestGoal] 避免原地拐弯停顿
                if (_ds[bestStart] < 2.5 && _next[bestStart, bestGoal] >= 0)
                    bestStart = _next[bestStart, bestGoal];
                return Nodes[bestStart];
            }

            // 兜底：若陷入紧贴角落，向最近可视节点脱困
            int fallback = 0;
            double fBest = 1e9;
            for (int i = 0; i < n; i++)
            {
                double d2 = _ds[i] * _ds[i];
                if (HasLineOfSight(x, z, Nodes[i].X, Nodes[i].Z, 0.4) && d2 < fBest) { fBest = d2; fallback = i; }
            }
            return Nodes[fallback];
        }
    }

    /// <summary>MOBA 策略战场完整运行时状态容器（由 BoardMap 单点真值构建）。</summary>
    public sealed class MobaState
    {
        public List<MobaWallBox> Walls { get; } = new();
        public List<MobaStructure> Structures { get; } = new();
        public List<MobaBushZone> Bushes { get; } = new();
        public MobaAltar Altar { get; } = new();
        public List<MobaRune> Runes { get; } = new();
        public MobaNav Nav { get; private set; } = null!;

        // ── 轻 RTS 核心状态：禁自动兵线、双边真战争迷雾、3 处可占资源据点与三阶科技经济 ──
        public bool AutoWaveEnabled = false;
        public FogOfWarGrid Fog { get; } = new();
        public TeamEconomy[] Economy = { new TeamEconomy(), new TeamEconomy() };
        public List<RtsCapturePoint> CapturePoints { get; } = new();
        public readonly TeamLoadout[] Loadouts = { new(), new() };
        public bool SuddenEscalationTriggered;
        /// <summary>MOBA 局伤害系数（覆盖 Battle.DamageScale，只影响轻 RTS，不动战役 / 经典模式）。</summary>
        public double DamageScale = 2.2;
        /// <summary>MOBA 局整体收入倍率（基础收入 + 据点收入一起缩放）：决定产兵速度，也就决定了阵亡节奏。</summary>
        public double IncomeScale = 0.75;   // 12-04 扫描：阵亡速度与收入同比，0.75 让玩家需要管理的造兵量少 1/4

        // ── 兼容字段与军功、战略目标状态 ─────────────────────────────────────────
        public double WaveInterval = 18.0;
        public double NextWaveTime = 9.0;
        public int WaveCount;
        public const int MaxAlivePerTeam = TeamEconomy.PopCap;
        public const double UltimateCost = 100.0;
        /// <summary>军功储能上限（满 100 即可放剑，继续积攒至 150 可为巨神蓄力战术留剑不溢出）。</summary>
        public const double MaxMerit = 150.0;
        /// <summary>决胜总攻三档起点（秒）：收入加成/拆塔倍率逐档提高，逼近 6~7 分钟内分胜负。</summary>
        public const double RushStart = 210.0, RushStep2 = 280.0, RushStep3 = 340.0;
        // 军功收入（12 局双 AI 实测：旧值 0.48/秒 + 夺点 10 + 击杀 6 + 伏击 7 让天剑每方每局放 5~11 次，天剑击杀占对方阵亡 40%~89%）
        public const double PassiveMeritPerSec = 0.30;
        public const double CaptureMerit = 5.0;
        public const double KillMerit = 2.0;
        public const double AmbushMerit = 4.0;
        // 天剑：对称排位双方用同一组值；单机模式下红方 AI 用 *Ai 让分值（人机难度，而非隐藏不对称）
        public const double SkybladeRadius = 12.5, SkybladeUnitDmg = 52.0, SkybladeStructDmg = 200.0;
        public const double SkybladeRadiusAi = 10.5, SkybladeUnitDmgAi = 42.0, SkybladeStructDmgAi = 150.0;

        /// <summary>
        /// 轻 RTS 兵种校准（血量倍率, 护甲倍率），只在 MOBA 局生成单位时生效，不动战役 / 经典模式共用的兵种定义。
        /// 兽人碰撞半径 0.5（人类 0.42）、身高 2.05，受击面更大，镜像对撞系统性吃亏；骑士骑枪冲锋后只有刺击，缠斗输给长柄刀狼骑。
        /// </summary>
        public static readonly Dictionary<string, (double Hp, double Armor)> TroopTuning = new()
        {
            ["cl_warrior"] = (1.20, 1.0),
            ["cl_guardian"] = (1.20, 1.25),
            ["cl_crusher"] = (1.20, 1.25),
            ["cl_pikeman"] = (1.20, 1.0),
            ["cl_halberdier"] = (1.20, 1.0),
            ["cl_standard"] = (1.20, 1.0),
            ["cl_bulwark"] = (1.20, 1.0),
            ["cl_hunter"] = (1.10, 1.0),
            ["cl_wolfarcher"] = (1.35, 1.20),
            ["kd_knight"] = (1.30, 1.25),
        };
        /// <summary>
        /// 单机人机（StandardSinglePlayer）玩家方（0 队 / 王国）全体加成：12-08 用户 PICO 实机反馈红方数值太高 → 不削红方，抬玩家方。
        /// 与 TroopTuning 相乘；坐骑血量同步放大。对称排位（SymmetricRanked）不生效。
        /// </summary>
        public static double PlayerEdgeHp = 1.15, PlayerEdgeArmor = 1.08;   // 16 局单机规则双 AI：无加成 蓝7:红9 → 本档 13:3（1.25/1.15 档 14:2，过于一边倒）
        public enum EnemyPlanKind { None, PushWest, PushEast, ContestAltar, SplitPressure }
        public EnemyPlanKind ActiveEnemyPlan = EnemyPlanKind.None;
        public double EnemyPlanX, EnemyPlanZ;
        public double NextEnemyPlanTime = 4.0;
        public double EnemyReinforceCooldown = 18.0;
        public int EnemyPlanCycle;
        public double[] Merit = { 0.0, 0.0 };
        public bool[] KeepWasShielded = { true, true };
        public int ColossusInterruptCount;

        // ── 未来联机 / 排位扩展字段：对称规则开关、双边战绩账本与操作流水 ──────
        public MobaRuleMode RuleMode = MobaRuleMode.SymmetricRanked;
        public TeamMatchStats[] TeamStats = { new TeamMatchStats(), new TeamMatchStats() };
        public MatchCommandLog CommandLog { get; } = new();

        // ── 黑曜熔岩巨神（中立限时战略目标）状态与预警坐标 ───────────────────────
        public bool ColossusAwakened;
        public bool ColossusChanneling;
        public double ColossusX = -66.0;
        public double ColossusZ = -72.0;
        public double ColossusTargetX = 0.0;
        public double ColossusTargetZ = 16.0;
        public double ColossusRadius = 11.5;
        public double ColossusNextCastTime = 140.0;
        public double ColossusImpactTime = 0.0;
        public double ColossusInterruptUntil = 0.0;
        public double ColossusLastCastAt = -100.0;
        public double ColossusLastStrikeAt = -100.0;
        public double ColossusLastInterruptAt = -100.0;

        /// <summary>统计指定阵营当前掌控的地图资源/视野据点数量（0~3）。</summary>
        public int OwnedCapturePoints(int team)
        {
            int c = 0;
            for (int i = 0; i < CapturePoints.Count; i++)
                if (CapturePoints[i].Owner == team) c++;
            return c;
        }

        /// <summary>统计指定阵营开局配置的外塔/高地防御箭楼总数（不含主堡）。</summary>
        public int TotalTowers(int team)
        {
            int c = 0;
            foreach (var s in Structures)
                if (!s.IsCrystal && s.Team == team) c++;
            return c;
        }

        /// <summary>统计指定阵营当前尚存的外塔/高地防御箭楼数（不含主堡）。</summary>
        public int AliveTowers(int team)
        {
            int c = 0;
            foreach (var s in Structures)
                if (!s.IsCrystal && s.Team == team && !s.Destroyed) c++;
            return c;
        }

        /// <summary>统计指定阵营已被摧毁的外塔/高地防御箭楼数（不含主堡）。</summary>
        public int DestroyedTowers(int team) => Math.Max(0, TotalTowers(team) - AliveTowers(team));

        /// <summary>查找指定阵营的核心主堡。</summary>
        public MobaStructure? KeepOf(int team)
        {
            foreach (var s in Structures)
                if (s.IsCrystal && s.Team == team) return s;
            return null;
        }

        /// <summary>为指定阵营累计军功（满 UltimateCost 可放剑，上限 MaxMerit 支持留剑），并计入战绩账本。</summary>
        public void AddMerit(int team, double amount)
        {
            if (team < 0 || team > 1 || amount <= 0.0) return;
            double prev = Merit[team];
            double next = Math.Min(MaxMerit, prev + amount);
            Merit[team] = next;
            if (TeamStats != null && team < TeamStats.Length)
                TeamStats[team].MeritEarned += Math.Max(0.0, next - prev);
        }

        public static MobaState CreateFromBoardMap()
        {
            var st = new MobaState();
            foreach (var w in BoardMap.MobaWalls)
            {
                st.Walls.Add(new MobaWallBox
                {
                    Name = w.Name,
                    Cx = -w.Cx,
                    Cz = w.Cz,
                    HalfW = w.HalfW,
                    HalfD = w.HalfD,
                    Height = w.Height,
                });
            }
            foreach (var t in BoardMap.MobaTowers)
            {
                st.Structures.Add(new MobaStructure
                {
                    Id = t.Id,
                    Name = t.Name,
                    Team = t.Team,
                    Lane = t.IsCrystal ? 0 : t.Lane, // -1=西路, 0=核心, +1=东路
                    Tier = t.Tier,
                    IsCrystal = t.IsCrystal,
                    Cx = -t.Cx,
                    Cz = t.Cz,
                    Radius = t.Radius,
                    Hp = t.MaxHp,
                    MaxHp = t.MaxHp,
                    Range = t.Range,
                    Cooldown = t.Cooldown,
                    Damage = t.Damage,
                    CooldownLeft = 0.0,
                });
            }
            for (int i = 0; i < BoardMap.MobaBushes.Length; i++)
            {
                var b = BoardMap.MobaBushes[i];
                st.Bushes.Add(new MobaBushZone
                {
                    Name = $"Bush_{i}",
                    Cx = -b.x,
                    Cz = b.y,
                    Radius = BoardMap.MobaBushRadius,
                });
            }
            st.Altar.Cx = -BoardMap.MobaAltarPos.x;
            st.Altar.Cz = BoardMap.MobaAltarPos.y;
            st.Altar.Radius = BoardMap.MobaAltarRadius;
            st.Altar.Owner = -1;
            st.Altar.Progress = 0.0;
            st.Altar.SpawnTimer = 6.0;

            st.Runes.Add(new MobaRune
            {
                Id = "haste",
                Cx = -BoardMap.MobaHasteRunePos.x,
                Cz = BoardMap.MobaHasteRunePos.y,
                Radius = BoardMap.MobaRuneRadius,
                Active = false,
                RespawnTimer = 99999.0,
            });
            st.Runes.Add(new MobaRune
            {
                Id = "shield",
                Cx = -BoardMap.MobaShieldRunePos.x,
                Cz = BoardMap.MobaShieldRunePos.y,
                Radius = BoardMap.MobaRuneRadius,
                Active = false,
                RespawnTimer = 99999.0,
            });

            // 3 处可争夺战略资源与视野据点：中路圣泉高台 + 东西双哨塔资源点
            st.CapturePoints.Add(new RtsCapturePoint
            {
                Id = "center",
                Name = "圣泉核心点",
                Cx = -BoardMap.MobaAltarPos.x,
                Cz = BoardMap.MobaAltarPos.y,
                Radius = BoardMap.MobaAltarRadius,
                IncomePerSec = 2.4,
                VisionRadius = 20.0,
                CaptureSeconds = 5.0,
                Owner = -1,
                Progress = 0.0,
            });
            st.CapturePoints.Add(new RtsCapturePoint
            {
                Id = "west",
                Name = "西矿脉哨塔",
                Cx = -BoardMap.MobaHasteRunePos.x,
                Cz = BoardMap.MobaHasteRunePos.y,
                Radius = 4.5,
                IncomePerSec = 1.6,
                VisionRadius = 18.0,
                CaptureSeconds = 4.5,
                Owner = -1,
                Progress = 0.0,
            });
            st.CapturePoints.Add(new RtsCapturePoint
            {
                Id = "east",
                Name = "东伐木哨塔",
                Cx = -BoardMap.MobaShieldRunePos.x,
                Cz = BoardMap.MobaShieldRunePos.y,
                Radius = 4.5,
                IncomePerSec = 1.6,
                VisionRadius = 18.0,
                CaptureSeconds = 4.5,
                Owner = -1,
                Progress = 0.0,
            });

            st.Nav = new MobaNav(st);
            return st;
        }
    }
}
