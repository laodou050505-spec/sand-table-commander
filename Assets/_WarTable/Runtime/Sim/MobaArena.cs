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

        /// <summary>线段视线与通行检测：判断是否无隔墙或未摧毁塔柱阻挡。</summary>
        public bool HasLineOfSight(double x0, double z0, double x1, double z1, double pad = 0.85, MobaStructure? ignoreStruct = null)
        {
            double dx = x1 - x0, dz = z1 - z0;
            double len = Math.Sqrt(dx * dx + dz * dz);
            if (len < 1e-4) return true;
            int steps = Math.Max(4, (int)Math.Ceiling(len / 0.75));
            for (int i = 1; i < steps; i++)
            {
                double t = i / (double)steps;
                double px = x0 + dx * t, pz = z0 + dz * t;
                foreach (var w in _arena.Walls)
                    if (w.Contains(px, pz, pad)) return false;
                foreach (var s in _arena.Structures)
                {
                    if (s.Destroyed || s == ignoreStruct) continue;
                    double sd2 = (px - s.Cx) * (px - s.Cx) + (pz - s.Cz) * (pz - s.Cz);
                    double minR = s.Radius + pad * 0.75;
                    if (sd2 <= minR * minR) return false;
                }
            }
            return true;
        }

        /// <summary>给定起点与终点（可选忽略目标防御塔本身），返回下一帧应当直接朝向移动的无障路点。</summary>
        public (double X, double Z) SteerTarget(double x, double z, double tx, double tz, double pad = 0.9, MobaStructure? ignoreTarget = null)
        {
            if (HasLineOfSight(x, z, tx, tz, pad, ignoreTarget))
                return (tx, tz);

            int bestStart = -1, bestGoal = -1;
            double bestCost = 1e9;
            int n = Nodes.Length;

            // 先选出起/终各自视线直连或最近且可通的节点候选，寻找总距离最短的路径起点
            for (int s = 0; s < n; s++)
            {
                double ds = Math.Sqrt((Nodes[s].X - x) * (Nodes[s].X - x) + (Nodes[s].Z - z) * (Nodes[s].Z - z));
                if (!HasLineOfSight(x, z, Nodes[s].X, Nodes[s].Z, 0.75) && ds > 3.5) continue;
                for (int g = 0; g < n; g++)
                {
                    if (_next[s, g] < 0 && s != g) continue;
                    double dg = Math.Sqrt((Nodes[g].X - tx) * (Nodes[g].X - tx) + (Nodes[g].Z - tz) * (Nodes[g].Z - tz));
                    if (!HasLineOfSight(Nodes[g].X, Nodes[g].Z, tx, tz, 0.75, ignoreTarget) && dg > 5.0) continue;
                    double total = ds + _dist[s, g] + dg;
                    if (total < bestCost) { bestCost = total; bestStart = s; bestGoal = g; }
                }
            }

            if (bestStart >= 0)
            {
                // 如果已非常靠近 bestStart，前跳到 _next[bestStart, bestGoal] 避免原地拐弯停顿
                double ds0 = Math.Sqrt((Nodes[bestStart].X - x) * (Nodes[bestStart].X - x) + (Nodes[bestStart].Z - z) * (Nodes[bestStart].Z - z));
                if (ds0 < 2.5 && _next[bestStart, bestGoal] >= 0)
                    bestStart = _next[bestStart, bestGoal];
                return Nodes[bestStart];
            }

            // 兜底：若陷入紧贴角落，向最近可视节点脱困
            int fallback = 0;
            double fBest = 1e9;
            for (int i = 0; i < n; i++)
            {
                double d = (Nodes[i].X - x) * (Nodes[i].X - x) + (Nodes[i].Z - z) * (Nodes[i].Z - z);
                if (HasLineOfSight(x, z, Nodes[i].X, Nodes[i].Z, 0.4) && d < fBest) { fBest = d; fallback = i; }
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

        // ── 完整 MOBA 对局周期波次、兵力上限、军功大招与主堡防线状态 ──
        public double WaveInterval = 18.0;
        public double NextWaveTime = 10.0;
        public int WaveCount;
        public const int MaxAlivePerTeam = 52;
        public const double UltimateCost = 100.0;
        public double[] Merit = { 0.0, 0.0 };
        public bool[] KeepWasShielded = { true, true };

        /// <summary>统计指定阵营当前尚存的外塔/高地防御箭楼数（0~4，不含主堡）。</summary>
        public int AliveTowers(int team)
        {
            int c = 0;
            foreach (var s in Structures)
                if (!s.IsCrystal && s.Team == team && !s.Destroyed) c++;
            return c;
        }

        /// <summary>统计指定阵营已被摧毁的外塔/高地防御箭楼数（0~4，不含主堡）。</summary>
        public int DestroyedTowers(int team) => 4 - AliveTowers(team);

        /// <summary>查找指定阵营的核心主堡。</summary>
        public MobaStructure? KeepOf(int team)
        {
            foreach (var s in Structures)
                if (s.IsCrystal && s.Team == team) return s;
            return null;
        }

        /// <summary>为指定阵营累计军功（用于主动释放天剑破界大招），上限 UltimateCost。</summary>
        public void AddMerit(int team, double amount)
        {
            if (team < 0 || team > 1 || amount <= 0.0) return;
            Merit[team] = Math.Min(UltimateCost, Merit[team] + amount);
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
                RespawnTimer = 3.0,
            });
            st.Runes.Add(new MobaRune
            {
                Id = "shield",
                Cx = -BoardMap.MobaShieldRunePos.x,
                Cz = BoardMap.MobaShieldRunePos.y,
                Radius = BoardMap.MobaRuneRadius,
                Active = false,
                RespawnTimer = 3.0,
            });

            st.Nav = new MobaNav(st);
            return st;
        }
    }
}
