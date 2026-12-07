// FogOfWar.cs — 轻 RTS 双边真·战争迷雾仿真网格（无 UnityEngine 依赖，纯模拟层计算）
// 状态定义：0 = 未探明浓雾，1 = 已探明暗雾（记忆地形/建筑），2 = 实时可视视野
// 视野规则：
//   - 己方存活单位、未毁建筑与占领据点均实时提供圆形视野（站立高地额外 +4 码）；
//   - 低地单位视线受实体石墙（MobaWallBox）阻挡（距离超过 6.5 码且观察高度 < 2.2 时隔墙不亮）；
//   - 草丛隐身（Stealthed）具有最高隐蔽优先级：未贴近 4.5 码破隐前，外圈常规视野无法透视草内敌军。

using System;

namespace WarTable.Sim
{
    /// <summary>双边真战争迷雾网格（48×42 覆盖 164×140 码沙盘）。</summary>
    public sealed class FogOfWarGrid
    {
        /// <summary>全图地形视野阴影总开关（false = 100% 阳光明视，仅保留草丛隐身遮蔽）。</summary>
        public static bool MapShroudEnabled = false;

        public const int Cols = 48;
        public const int Rows = 42;
        public const double MinX = -82.0;
        public const double MaxX = 82.0;
        public const double MinZ = -70.0;
        public const double MaxZ = 70.0;

        private const double RefreshInterval = 0.12;
        private const double CellWidth = (MaxX - MinX) / Cols;
        private const double CellDepth = (MaxZ - MinZ) / Rows;

        private readonly byte[,] _cells = new byte[2, Cols * Rows];
        private double _accumDt;

        public bool Initialized { get; private set; }

        /// <summary>重置双方战争迷雾为全未探索状态。</summary>
        public void Reset()
        {
            Array.Clear(_cells, 0, _cells.Length);
            _accumDt = 0.0;
            Initialized = false;
        }

        /// <summary>每帧按 RefreshInterval 节流重算红蓝双方实时视野（0/1/2）。</summary>
        public void Update(Battle battle, double dt, bool force = false)
        {
            if (battle?.Moba == null) return;
            _accumDt += dt;
            if (!force && Initialized && _accumDt < RefreshInterval) return;

            _accumDt = 0.0;
            Initialized = true;
            var moba = battle.Moba;

            // 先将双方上一轮的实时视野（2）降格为已探明暗雾（1），保留地图记忆
            for (int t = 0; t <= 1; t++)
            {
                for (int i = 0; i < Cols * Rows; i++)
                {
                    if (_cells[t, i] == 2) _cells[t, i] = 1;
                }
            }

            // 1. 己方存活战斗员提供视野（骑兵与刺客斥候视距最远，弓手次之，高地额外 +4 码）
            foreach (var a in battle.Agents)
            {
                if (!a.Alive || a.Gone || a.Team < 0 || a.Team > 1) continue;
                double radius = GetUnitVisionRadius(a);
                if (a.Y >= 1.85) radius += 4.0;
                RevealCircle(moba, a.Team, a.X, a.Y, a.Z, radius);
            }

            // 2. 己方未毁建筑提供基地与防线视野（高塔/主堡默认视同高台观察点）
            foreach (var st in moba.Structures)
            {
                if (st.Destroyed || st.Team < 0 || st.Team > 1) continue;
                double radius = st.IsCrystal ? 24.0 : 20.0;
                double baseH = (battle.Terrain?.HillHeight(st.Cx, st.Cz) ?? 1.4) + (st.IsCrystal ? 3.5 : 2.8);
                RevealCircle(moba, st.Team, st.Cx, baseH, st.Cz, radius);
            }

            // 3. 己方占领的资源/视野哨塔提供控制区视野
            foreach (var cp in moba.CapturePoints)
            {
                if (cp.Owner < 0 || cp.Owner > 1) continue;
                double baseH = (battle.Terrain?.HillHeight(cp.Cx, cp.Cz) ?? 1.4) + 2.4;
                RevealCircle(moba, cp.Owner, cp.Cx, baseH, cp.Cz, cp.VisionRadius);
            }
        }

        private static double GetUnitVisionRadius(Agent a)
        {
            if (a.Troop.Role is Role.Cavalry or Role.HorseArcher || a.Troop.Id is "kd_swordsman" or "cl_berserker")
                return 23.0;
            if (a.Troop.Role == Role.Archer)
                return 19.0;
            return 16.0;
        }

        private void RevealCircle(MobaState moba, int team, double ox, double oy, double oz, double radius)
        {
            int c0 = Math.Clamp((int)Math.Floor((ox - radius - MinX) / CellWidth), 0, Cols - 1);
            int c1 = Math.Clamp((int)Math.Floor((ox + radius - MinX) / CellWidth), 0, Cols - 1);
            int r0 = Math.Clamp((int)Math.Floor((oz - radius - MinZ) / CellDepth), 0, Rows - 1);
            int r1 = Math.Clamp((int)Math.Floor((oz + radius - MinZ) / CellDepth), 0, Rows - 1);
            double r2 = radius * radius;
            bool checkWalls = oy < 2.2 && moba.Walls.Count > 0;

            for (int row = r0; row <= r1; row++)
            {
                double cz = MinZ + (row + 0.5) * CellDepth;
                double dz = cz - oz;
                double dz2 = dz * dz;
                int rowBase = row * Cols;

                for (int col = c0; col <= c1; col++)
                {
                    int idx = rowBase + col;
                    if (_cells[team, idx] == 2) continue;

                    double cx = MinX + (col + 0.5) * CellWidth;
                    double dx = cx - ox;
                    double d2 = dx * dx + dz2;
                    if (d2 > r2) continue;

                    if (checkWalls && d2 > 6.5 * 6.5 && IsBlockedByWalls(moba, ox, oz, cx, cz))
                        continue;

                    _cells[team, idx] = 2;
                }
            }
        }

        private static bool IsBlockedByWalls(MobaState moba, double x0, double z0, double x1, double z1)
        {
            double dx = x1 - x0;
            double dz = z1 - z0;
            var walls = moba.Walls;
            for (int i = 0; i < walls.Count; i++)
            {
                var w = walls[i];
                double minX = w.Cx - w.HalfW;
                double maxX = w.Cx + w.HalfW;
                double minZ = w.Cz - w.HalfD;
                double maxZ = w.Cz + w.HalfD;

                // 仅检查线段 (0.05, 0.92) 区间，避免观察者紧贴墙或目标紧贴墙体表面被误遮挡
                double tMin = 0.05, tMax = 0.92;
                if (Math.Abs(dx) < 1e-9)
                {
                    if (x0 < minX || x0 > maxX) continue;
                }
                else
                {
                    double inv = 1.0 / dx;
                    double t1 = (minX - x0) * inv;
                    double t2 = (maxX - x0) * inv;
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
                    double inv = 1.0 / dz;
                    double t1 = (minZ - z0) * inv;
                    double t2 = (maxZ - z0) * inv;
                    if (t1 > t2) (t1, t2) = (t2, t1);
                    if (t1 > tMin) tMin = t1;
                    if (t2 < tMax) tMax = t2;
                    if (tMin > tMax) continue;
                }
                return true;
            }
            return false;
        }

        /// <summary>按行列下标读取迷雾格状态（0=未知, 1=暗雾, 2=可见）。</summary>
        public byte GetCell(int team, int col, int row)
        {
            if (team < 0 || team > 1 || col < 0 || col >= Cols || row < 0 || row >= Rows) return 0;
            return _cells[team, row * Cols + col];
        }

        /// <summary>采样指定模拟坐标 (simX, simZ) 对某方的迷雾状态。</summary>
        public byte SampleState(int team, double simX, double simZ)
        {
            if (team < 0 || team > 1) return 0;
            int col = Math.Clamp((int)Math.Floor((simX - MinX) / CellWidth), 0, Cols - 1);
            int row = Math.Clamp((int)Math.Floor((simZ - MinZ) / CellDepth), 0, Rows - 1);
            return _cells[team, row * Cols + col];
        }

        /// <summary>判断模拟坐标点当前是否处于某方的实时视野之内。</summary>
        public bool IsPointVisible(int team, double simX, double simZ)
            => !MapShroudEnabled || SampleState(team, simX, simZ) == 2;

        /// <summary>
        /// 判定某战斗员是否对指定观察阵营实时可见：
        /// 己方始终可见；草丛隐身（Stealthed）单位即使全图明视也严格对敌隐藏（须贴近破隐或主动攻击）。
        /// </summary>
        public bool IsAgentVisibleTo(int viewerTeam, Agent target, Battle battle)
        {
            if (target == null || !target.Alive || target.Gone) return false;
            if (target.Team == viewerTeam) return true;
            if (target.Stealthed) return false;
            return !MapShroudEnabled || IsPointVisible(viewerTeam, target.X, target.Z);
        }

        /// <summary>判断建筑是否已被某方探索过（全图明视模式下始终可见）。</summary>
        public bool IsStructureRevealedTo(int viewerTeam, MobaStructure st)
        {
            if (st == null) return false;
            return !MapShroudEnabled || st.Team == viewerTeam || SampleState(viewerTeam, st.Cx, st.Cz) >= 1;
        }
    }
}
