using UnityEngine;

namespace WarTable
{
    /// <summary>
    /// 沙盘这张图：地形高度、地表混合权重、河道、各处布景的位置。
    /// 单位是“码”（模拟层的单位），1 码 = 沙盘上 1 cm（<see cref="Yard"/>）。
    /// 我军（蓝）在玩家近侧 +Z，敌军（红）在远侧 −Z；从玩家看过去，+X 在左手边。
    /// 战场中央保持开阔（玩法沿用 Three.js 版的丘陵野战），布景放在四周。
    /// 玩法阶段模拟层直接读这里的高度。
    /// </summary>
    public static class BoardMap
    {
        /// <summary>1 码在沙盘上的长度（米）。</summary>
        public const float Yard = 0.01f;
        /// <summary>战场半宽（码）：1.4× 扩容版主战场 112 × 112 码（覆盖双路 8 塔与开阔野区）。</summary>
        public const float Half = 56f;
        /// <summary>
        /// 沙盘内沿半宽（码）：整张浮岛地形 164 × 140 码（两侧留出河道、村庄与山峰奇观，南北留出营地缓冲带）。
        /// </summary>
        public const float HalfX = 82f, HalfZ = 70f;
        /// <summary>
        /// 整张沙盘（含棋子、布景）的放大倍数 = 沙盘根节点的缩放。164 × 140 码 → 1.64 × 1.40 m 实景沙盘。
        /// </summary>
        public const float BoardScale = 1.00f;

        // ---------------------------------------------------------------- 布局（码）

        /// <summary>两翼对称高地 + 后排台地 + 四角奇观山峰（主战场仍绕中心 180° 对称保证攻防公平）。x, z, 半径, 高。</summary>
        public static Vector4[] Hills =
        {
            // 对称 MOBA 野区高台 + 南北主堡高地台地（保持 180° 对称公平）
            new Vector4(-18.0f, 24.5f, 12.5f, 3.4f), new Vector4(18.0f, -24.5f, 12.5f, 3.4f),
            new Vector4(0f, 49.0f, 17.5f, 2.4f), new Vector4(0f, -49.0f, 17.5f, 2.4f),
            // 浮岛环抱奇观高地（落在 |x|>64 或 |z|>58 布景带内，打造叠瀑山峰、崖壁城堡与外营地高台）
            new Vector4(74f, 50f, 14.5f, 7.2f),
            new Vector4(-73f, 45f, 15.0f, 6.6f),
            new Vector4(-75f, -26f, 13.5f, 4.2f),
            new Vector4(-30f, -63f, 15.0f, 3.8f), new Vector4(30f, -63f, 15.0f, 3.8f),
            new Vector4(5.0f, -62.5f, 14.0f, 2.8f),
            new Vector4(-32f, 63f, 14.5f, 3.0f), new Vector4(32f, 63f, 14.5f, 3.0f),
            new Vector4(-2.0f, 62.5f, 14.0f, 2.4f),
        };

        /// <summary>右后城堡悬崖岩台（玩家右手边远角，边缘柔和过渡不突兀翘角）。</summary>
        public static readonly Vector4 Knoll = new Vector4(-67.5f, -48.0f, 13.5f, 11.8f);
        /// <summary>左后叠瀑高峰山体（玩家左手边远角，内敛峭壁引水入河）。</summary>
        public static readonly Vector4 WaterfallPeak = new Vector4(68.5f, -49.5f, 14.5f, 15.5f);
        /// <summary>村庄所在的缓台地（玩家右手边布景带）。</summary>
        public static readonly Vector4 Village = new Vector4(-69.5f, 7.0f, 14.5f, 1.2f);

        /// <summary>立体峡谷河道中心线的 x（随 z 弯曲），沿玩家左侧从叠瀑山峰奔流至前崖悬空泻入云海。</summary>
        public static float RiverX(float z) => 64.5f + 4.4f * Mathf.Sin(z * 0.06f + 0.6f) + 1.5f * Mathf.Sin(z * 0.14f + 2.0f);
        public const float RiverHalfWidth = 3.6f;
        public const float RiverBed = -2.8f;
        public const float WaterLevel = -0.85f;
        /// <summary>石桥所在的 z。</summary>
        public const float BridgeZ = 8f;

        // ---------------------------------------------------------------- MOBA 双路推塔 + 中央大野区单点真值
        public const bool SiegeEnabled = false;
        public const bool MobaEnabled = true;

        // 保留旧城防字段供兼容性编译引用（SiegeEnabled=false 时不启用）
        public const float WallZ = -10.5f;
        public const float WallHalfLength = 25.0f;
        public const float WallThick = 5.0f;
        public const float WallBaseY = 2.0f;
        public const float WallHeight = 5.8f;
        public const float WallTopY = WallBaseY + WallHeight;
        public const float GateHalfWidth = 4.2f;
        public const double GateMaxHp = 820.0;
        public const float RampLen = 8.5f;
        public const float RampHalfWidth = 1.8f;
        public static readonly float[] RampXs = { -14.0f, 14.0f };
        public static readonly float[] LadderXs = { -18.5f, -9.5f, 9.5f, 18.5f };

        public readonly struct MobaWallDef
        {
            public readonly string Name;
            public readonly float Cx, Cz, HalfW, HalfD, Height;
            public MobaWallDef(string name, float cx, float cz, float halfW, float halfD, float height)
            { Name = name; Cx = cx; Cz = cz; HalfW = halfW; HalfD = halfD; Height = height; }
        }

        public readonly struct MobaTowerDef
        {
            public readonly string Id, Name;
            /// <summary>Tier: 1=外路箭楼, 2=高地箭楼, 3=主城要塞。</summary>
            public readonly int Team, Lane, Tier;
            public readonly float Cx, Cz, Radius, Range, Cooldown;
            public readonly double MaxHp, Damage;
            public readonly bool IsCrystal;
            public MobaTowerDef(string id, string name, int team, int lane, int tier, bool isCrystal, float cx, float cz,
                float radius, double maxHp, float range, float cooldown, double damage)
            {
                Id = id; Name = name; Team = team; Lane = lane; Tier = tier; IsCrystal = isCrystal;
                Cx = cx; Cz = cz; Radius = radius; MaxHp = maxHp; Range = range; Cooldown = cooldown; Damage = damage;
            }
        }

        /// <summary>10 段实体石墙（1.4× 扩容版：彻底阻断中路对撞、隔离西/野/东三区并保护高地，Unity 码坐标）。</summary>
        public static readonly MobaWallDef[] MobaWalls =
        {
            new("PitWall_S",   0.0f,  12.2f, 9.5f, 1.7f, 3.6f),
            new("PitWall_N",   0.0f, -12.2f, 9.5f, 1.7f, 3.6f),
            new("LaneWall_SW",-27.5f, 19.0f, 2.1f, 8.2f, 3.8f),
            new("LaneWall_NW",-27.5f,-19.0f, 2.1f, 8.2f, 3.8f),
            new("LaneWall_SE", 27.5f, 19.0f, 2.1f, 8.2f, 3.8f),
            new("LaneWall_NE", 27.5f,-19.0f, 2.1f, 8.2f, 3.8f),
            new("BaseWall_SL",-18.5f, 39.5f, 6.5f, 1.6f, 3.6f),
            new("BaseWall_SR", 18.5f, 39.5f, 6.5f, 1.6f, 3.6f),
            new("BaseWall_NL",-18.5f,-39.5f, 6.5f, 1.6f, 3.6f),
            new("BaseWall_NR", 18.5f,-39.5f, 6.5f, 1.6f, 3.6f),
        };

        /// <summary>10 座策略建筑：蓝红双核心主堡 + 双路 4 外箭楼 + 4 高地箭楼（轻 RTS 8~10 分钟排位节奏血量，Unity 码坐标）。</summary>
        public static readonly MobaTowerDef[] MobaTowers =
        {
            new("crystal_0",  "蓝方王国主堡",     0,  0, 3, true,   0.0f,  49.0f, 3.6f, 3650.0, 17.5f, 1.25f, 64.0),
            new("tower_0_w2", "蓝方西路高地箭楼", 0, -1, 2, false,-35.0f,  35.5f, 2.3f, 2150.0, 16.5f, 1.30f, 54.0),
            new("tower_0_e2", "蓝方东路高地箭楼", 0,  1, 2, false, 35.0f,  35.5f, 2.3f, 2150.0, 16.5f, 1.30f, 54.0),
            new("tower_0_w1", "蓝方西路外箭楼",   0, -1, 1, false,-42.0f,  17.5f, 2.2f, 1500.0, 16.0f, 1.35f, 48.0),
            new("tower_0_e1", "蓝方东路外箭楼",   0,  1, 1, false, 42.0f,  17.5f, 2.2f, 1500.0, 16.0f, 1.35f, 48.0),
            new("crystal_1",  "红方氏族主堡",     1,  0, 3, true,   0.0f, -49.0f, 3.6f, 3650.0, 17.5f, 1.25f, 64.0),
            new("tower_1_w2", "红方西路高地箭楼", 1, -1, 2, false,-35.0f, -35.5f, 2.3f, 2150.0, 16.5f, 1.30f, 54.0),
            new("tower_1_e2", "红方东路高地箭楼", 1,  1, 2, false, 35.0f, -35.5f, 2.3f, 2150.0, 16.5f, 1.30f, 54.0),
            new("tower_1_w1", "红方西路外箭楼",   1, -1, 1, false,-42.0f, -17.5f, 2.2f, 1500.0, 16.0f, 1.35f, 48.0),
            new("tower_1_e1", "红方东路外箭楼",   1,  1, 1, false, 42.0f, -17.5f, 2.2f, 1500.0, 16.0f, 1.35f, 48.0),
        };

        /// <summary>8 处对称伏击草丛（1.4× 扩容版，半径 MobaBushRadius = 4.5 码）。</summary>
        public static readonly Vector2[] MobaBushes =
        {
            new(-48.5f,  0.0f), new( 48.5f,  0.0f),
            new(-32.5f,  7.8f), new(-32.5f, -7.8f),
            new( 32.5f,  7.8f), new( 32.5f, -7.8f),
            new(-15.0f, 10.2f), new( 15.0f, -10.2f),
        };
        public const float MobaBushRadius = 4.5f;

        /// <summary>中央古战场战旗高台与东西河道双战备补给营位置。</summary>
        public static readonly Vector2 MobaAltarPos = Vector2.zero;
        public const float MobaAltarRadius = 6.2f;
        public static readonly Vector2 MobaHasteRunePos = new(-18.5f, 0.0f);
        public static readonly Vector2 MobaShieldRunePos = new(18.5f, 0.0f);
        public const float MobaRuneRadius = 3.2f;

        /// <summary>生成与地面与 3D 城防 100% 同步的模拟层 Wall 实例（MOBA 模式下停用）。</summary>
        public static WarTable.Sim.Wall CreateSimWall() => new()
        {
            Z = WallZ, Thick = WallThick, BaseY = WallBaseY, Height = WallHeight, Gate = GateHalfWidth,
            GateClosed = true, GateHp = GateMaxHp, GateMaxHp = GateMaxHp, Inside = -1.0, HalfLength = WallHalfLength,
            Ramps = System.Array.ConvertAll(RampXs, v => (double)v),
            Ladders = System.Array.ConvertAll(LadderXs, v => (double)(-v)),
            RampLen = RampLen,
        };

        /// <summary>旧城墙台基混合（MobaEnabled 时返回 0）。</summary>
        public static float WallBaseBlend(float x, float z)
        {
            if (!SiegeEnabled) return 0f;
            float kx = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(WallHalfLength + 1.5f, WallHalfLength + 6.0f, Mathf.Abs(x)));
            float kz = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(-3.2f, 1.5f, z))
                     * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-24.0f, -20.5f, z));
            return kx * kz;
        }

        /// <summary>MOBA 策略建筑、隔墙基脚、草丛带与双路底座的平滑基准压平权重。</summary>
        public static float MobaFlatBlend(float x, float z, out float targetY)
        {
            targetY = 1.35f;
            if (!MobaEnabled) return 0f;
            float bestW = 0f;
            float bestY = 1.35f;

            void Accum(float w, float ty)
            {
                if (w > bestW) { bestW = w; bestY = ty; }
            }

            // 1) 南北主堡高台 [|z|∈[41,58], |x|<22] 压稳至 2.2 码
            float baseKx = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(16.0f, 23.0f, Mathf.Abs(x)));
            float baseKz = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(37.5f, 42.5f, Mathf.Abs(z)))
                         * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(54.5f, 59.5f, Mathf.Abs(z)));
            Accum(baseKx * baseKz, 2.2f);

            // 2) 8 座防御箭楼高台与外塔基地 -> 1.45 码（高地塔 Tier=2 使用 1.90 码）
            foreach (var tw in MobaTowers)
            {
                if (tw.IsCrystal) continue;
                float td = Mathf.Sqrt((x - tw.Cx) * (x - tw.Cx) + (z - tw.Cz) * (z - tw.Cz));
                float tk = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(4.2f, 7.8f, td));
                Accum(tk, tw.Tier == 2 ? 1.90f : 1.45f);
            }

            // 3) 10 段实体隔墙基座 -> 1.4 码（高地 BaseWall 用 1.95 码衔接主堡高地）
            foreach (var w in MobaWalls)
            {
                float dx = Mathf.Max(0f, Mathf.Abs(x - w.Cx) - w.HalfW);
                float dz = Mathf.Max(0f, Mathf.Abs(z - w.Cz) - w.HalfD);
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                float wk = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.9f, 3.6f, dist));
                float ty = w.Name.StartsWith("BaseWall") ? 1.95f : 1.4f;
                Accum(wk, ty);
            }

            // 4) 中央战旗高台 + 东西双战备补给营带 -> 1.35 码（保证中央野区河道战平阔整洁）
            float midKx = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(21.0f, 27.0f, Mathf.Abs(x)));
            float midKz = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(7.5f, 13.0f, Mathf.Abs(z)));
            Accum(midKx * midKz, 1.35f);

            // 5) 8 块草丛地面压平，防灌木浮空
            foreach (var b in MobaBushes)
            {
                float bd = Mathf.Sqrt((x - b.x) * (x - b.x) + (z - b.y) * (z - b.y));
                float bk = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(MobaBushRadius * 0.7f, MobaBushRadius + 2.5f, bd));
                Accum(bk * 0.92f, 1.35f);
            }

            targetY = bestY;
            return bestW;
        }

        /// <summary>表面高度查询（兼容编辑器摆兵）。</summary>
        public static float SiegeSurfaceY(float ux, float uz, bool preferWall)
        {
            if (SiegeEnabled && preferWall && Mathf.Abs(ux) <= WallHalfLength && Mathf.Abs(uz - WallZ) <= WallThick * 0.55f)
                return WallTopY;
            return Height(ux, uz);
        }

        /// <summary>MOBA 对称双路石板大道 + 中央河道通道 + 外环村桥连线（1.4× 扩容版，码）。</summary>
        public static readonly Vector2[][] Roads =
        {
            // 西路主大道：蓝主堡 → 西高地箭楼 → 蓝西外箭楼 → 西河口 → 红西外箭楼 → 红高地箭楼 → 红主堡
            new[] { new Vector2(0, 49), new Vector2(-24, 46), new Vector2(-35, 35.5f), new Vector2(-42, 17.5f), new Vector2(-42, 0), new Vector2(-42, -17.5f), new Vector2(-35, -35.5f), new Vector2(-24, -46), new Vector2(0, -49) },
            // 东路主大道：蓝主堡 → 东高地箭楼 → 蓝东外箭楼 → 东河口 → 红东外箭楼 → 红高地箭楼 → 红主堡
            new[] { new Vector2(0, 49), new Vector2(24, 46), new Vector2(35, 35.5f), new Vector2(42, 17.5f), new Vector2(42, 0), new Vector2(42, -17.5f), new Vector2(35, -35.5f), new Vector2(24, -46), new Vector2(0, -49) },
            // 中央横穿河道：贯穿西路 ↔ 战鼓补给营 ↔ 战旗高台 ↔ 锻炉盾架营 ↔ 东路
            new[] { new Vector2(-47.5f, 0), new Vector2(-34, 0), new Vector2(-18.5f, 0), new Vector2(0, 0), new Vector2(18.5f, 0), new Vector2(34, 0), new Vector2(47.5f, 0) },
            // 野区四象限交叉小径（绕过 PitWall 经双高地出入主堡前广场）
            new[] { new Vector2(-18.5f, 0), new Vector2(-18.5f, 24.5f), new Vector2(0, 35), new Vector2(0, 49) },
            new[] { new Vector2( 18.5f, 0), new Vector2( 18.5f, 24.5f), new Vector2(0, 35) },
            new[] { new Vector2(-18.5f, 0), new Vector2(-18.5f,-24.5f), new Vector2(0,-35), new Vector2(0,-49) },
            new[] { new Vector2( 18.5f, 0), new Vector2( 18.5f,-24.5f), new Vector2(0,-35) },
            // 东西外环接通石桥、村庄与主战区
            new[] { new Vector2(82, 9.5f), new Vector2(74, 8.8f), new Vector2(63, 8.0f), new Vector2(48.5f, 4.0f) },
            new[] { new Vector2(-48.5f, 4.0f), new Vector2(-64, 7.0f), new Vector2(-73, 5.5f), new Vector2(-82, 2.5f) },
            new[] { new Vector2(-67, 6), new Vector2(-69.5f, -11), new Vector2(-67, -28), new Vector2(-67, -39) },
            new[] { new Vector2(-69.5f, 10), new Vector2(-72, 25), new Vector2(-74, 35.5f) },
            new[] { new Vector2(0, 49), new Vector2(-2.0f, 61.5f) },
            new[] { new Vector2(0, -49), new Vector2(5.0f, -61.5f) },
        };
        public const float RoadHalfWidth = 2.15f;

        // ---------------------------------------------------------------- 高度

        static float Bump(float x, float z, Vector4 h)
        {
            float d = Mathf.Sqrt((x - h.x) * (x - h.x) + (z - h.y) * (z - h.y)) / h.z;
            if (d >= 1f) return 0f;
            return h.w * 0.5f * (1f + Mathf.Cos(Mathf.PI * d));
        }

        static float Hash(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xffffff) / 16777215f;
        }

        public static float Noise(float x, float y)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            float a = Mathf.Lerp(Hash(ix, iy), Hash(ix + 1, iy), fx), b = Mathf.Lerp(Hash(ix, iy + 1), Hash(ix + 1, iy + 1), fx);
            return Mathf.Lerp(a, b, fy);
        }

        public static float Fbm(float x, float y) => Noise(x, y) * 0.55f + Noise(x * 2.1f + 13f, y * 2.1f + 7f) * 0.3f + Noise(x * 4.3f + 3f, y * 4.3f + 29f) * 0.15f;

        /// <summary>到折线的最近距离。</summary>
        public static float DistToPolyline(Vector2 p, Vector2[] line)
        {
            float best = float.MaxValue;
            for (int i = 0; i + 1 < line.Length; i++)
            {
                Vector2 a = line[i], b = line[i + 1], ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
                best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
            }
            return best;
        }

        public static float RoadDistance(float x, float z)
        {
            var p = new Vector2(x, z);
            float d = float.MaxValue;
            foreach (var r in Roads) d = Mathf.Min(d, DistToPolyline(p, r));
            return d;
        }

        /// <summary>离河中心线的水平距离（码）。</summary>
        public static float RiverDistance(float x, float z) => Mathf.Abs(x - RiverX(z));

        /// <summary>地面高度（码，地台基面 = 0）：立体阶梯台地 + 环抱悬崖峰 + 峡谷河道。</summary>
        public static float Height(float x, float z)
        {
            float h = 0f;
            foreach (var b in Hills) h += Bump(x, z, b);
            // 阶梯台地塑形（严格单调可微：在半坡形成明确陡峭石阶崖，坡顶平坦稳重适合列阵）
            h += 0.50f * Mathf.Sin(h * 1.12f);
            // 起伏噪声绕中心 180° 对称：保持两军公平
            h += (Undulation(x, z) + Undulation(-x, -z)) * 0.5f;
            // 右后古堡岩丘：突兀峭壁台阶山头
            float k = Bump(x, z, Knoll);
            if (k > 0f) h += k * (0.95f + 0.35f * Fbm(x * 0.25f, z * 0.25f)) + Mathf.SmoothStep(0f, 1.8f, k / 5f);
            // 左后叠瀑高峰：雄伟险峻峰峦（靠河谷一侧留出进水瀑布斜崖）
            float wf = Bump(x, z, WaterfallPeak);
            if (wf > 0f) h += wf * (1.0f + 0.32f * Fbm(x * 0.22f + 9f, z * 0.22f));
            // 村庄台地：顶部压平
            float vd = Mathf.Sqrt((x - Village.x) * (x - Village.x) + (z - Village.y) * (z - Village.y));
            float vk = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(Village.z * 0.6f, Village.z, vd));
            h = Mathf.Lerp(h, Village.w, vk);
            // 石板大道略微稳实切入地表，边缘保留清晰台阶感
            float rd = RoadDistance(x, z);
            h -= 0.14f * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(RoadHalfWidth * 0.55f, RoadHalfWidth * 1.45f, rd));
            // 立体峡谷河道：陡峭河堤切深至河床
            float d = RiverDistance(x, z);
            float bank = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(RiverHalfWidth * 0.55f, RiverHalfWidth * 1.95f, d));
            h = Mathf.Lerp(h, RiverBed, bank);
            // 浮岛自然悬崖外缘（山峰角外缘平滑回落至自然悬崖顶，消除最外角直板高墙；河谷保持深槽出口）
            float edge = Mathf.Min(HalfX - Mathf.Abs(x), HalfZ - Mathf.Abs(z));
            float ek = Mathf.InverseLerp(0.0f, 5.6f, edge);
            if (d < RiverHalfWidth * 1.85f && z > -(HalfZ - 15f))
            {
                float mouthBed = z > (HalfZ - 8f) ? Mathf.Min(RiverBed, WaterLevel - 0.85f) : RiverBed * bank;
                h = Mathf.Lerp(mouthBed, h, Mathf.SmoothStep(0f, 1f, ek));
            }
            else
            {
                float cliffTop = Mathf.Clamp(h * 0.45f + 0.65f + 0.50f * Fbm(x * 0.14f + 2f, z * 0.14f), 0.45f, 3.2f);
                h = Mathf.Lerp(cliffTop, h, Mathf.SmoothStep(0f, 1f, ek));
            }
            // 城墙与坡道底座平滑台基（SiegeEnabled=true 时生效）
            float wb = WallBaseBlend(x, z);
            if (wb > 0f) h = Mathf.Lerp(h, WallBaseY, wb);
            // MOBA 建筑/隔墙/草丛/中央野区带平滑台基（确保防御塔、水晶、隔墙、草丛圆盘 100% 坐实地面）
            float mb = MobaFlatBlend(x, z, out float mobaY);
            if (mb > 0f) h = Mathf.Lerp(h, mobaY, mb);
            // 布景件脚下的平台：压平到平台高度
            if (Pads != null)
                foreach (var p in Pads)
                {
                    float pd = Mathf.Sqrt((x - p.x) * (x - p.x) + (z - p.y) * (z - p.y));
                    float pk = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(p.z * 0.95f, p.z * 1.6f + 0.6f, pd));
                    if (pk > 0f) h = Mathf.Lerp(h, p.w, pk);
                }
            return h;
        }

        /// <summary>
        /// 布景件平台（x, z, 半径, 高度；码）。编辑器里搭沙盘前由 PropBuilder.ComputePads 按摆放表算出来；
        /// 都在布景带里，战场不受影响（玩法阶段要读高度时把它序列化进场景数据）。
        /// </summary>
        public static Vector4[] Pads;

        /// <summary>大范围细碎起伏的幅度（只影响画面，不进模拟；0.3 让棋子显示和模拟高度只差几毫米）。</summary>
        public static float UndulationScale = 0.3f;
        static float Undulation(float x, float z) => ((Fbm(x * 0.06f, z * 0.06f) - 0.5f) * 2.0f + (Fbm(x * 0.13f + 7f, z * 0.13f) - 0.5f) * 0.6f) * UndulationScale;

        /// <summary>地表混合权重：r 干草  g 土路  b 岩石  a 河床（都为 0 时是青草）。</summary>
        public static Color Weights(float x, float z, Vector3 normal)
        {
            float h = Height(x, z);
            float slope = 1f - normal.y;
            // 南绿北暖金对比：向阳高坡点缀金黄干草，敌军北疆（z < -30）逐渐转入粗犷暖金秋土部落高地
            float dry = Mathf.Clamp01((Fbm(x * 0.045f + 3f, z * 0.045f) - 0.44f) * 2.1f) * 0.50f + Mathf.Clamp01((h - 1.8f) * 0.32f) * 0.38f;
            float clanZone = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-30f, -52f, z));
            dry = Mathf.Max(dry, clanZone * (0.45f + 0.32f * Fbm(x * 0.08f, z * 0.08f)));

            // 暖米大方石板大道 + 双主堡高台石砖广场 + 中央战旗高台广场
            float rd = RoadDistance(x, z);
            float dirt = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(RoadHalfWidth * 0.85f, RoadHalfWidth * 1.75f + 0.35f * Noise(x * 0.6f, z * 0.6f), rd));
            float altarD = Mathf.Sqrt(x * x + z * z);
            dirt = Mathf.Max(dirt, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(5.8f, 9.0f + 0.7f * Noise(x * 0.45f, z * 0.45f), altarD)) * 0.98f);
            float base0D = Mathf.Sqrt(x * x + (z - 49f) * (z - 49f));
            float base1D = Mathf.Sqrt(x * x + (z + 49f) * (z + 49f));
            dirt = Mathf.Max(dirt, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(5.8f, 10.5f, Mathf.Min(base0D, base1D))) * 0.96f);
            // 村庄空地石板与土径
            float vd = Mathf.Sqrt((x - Village.x) * (x - Village.x) + (z - Village.y) * (z - Village.y));
            dirt = Mathf.Max(dirt, Mathf.SmoothStep(0.6f, 0f, vd / Village.z) * (0.45f + 0.45f * Noise(x * 0.5f, z * 0.5f)));

            // 岩石峭壁：陡坡敏感阈值，使台地半山崖壁、峡谷河岸堤坡、叠瀑峰及古堡崖显露大块卡通岩石
            float rock = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.11f, 0.28f, slope));
            float kd = Mathf.Sqrt((x - Knoll.x) * (x - Knoll.x) + (z - Knoll.y) * (z - Knoll.y)) / Knoll.z;
            rock = Mathf.Max(rock, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.22f, 0.82f, kd)) * (0.45f + 0.55f * Fbm(x * 0.28f, z * 0.28f)));
            float wd = Mathf.Sqrt((x - WaterfallPeak.x) * (x - WaterfallPeak.x) + (z - WaterfallPeak.y) * (z - WaterfallPeak.y)) / WaterfallPeak.z;
            rock = Mathf.Max(rock, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.18f, 0.78f, wd)) * (0.55f + 0.45f * Fbm(x * 0.25f + 4f, z * 0.25f)));
            rock = Mathf.Max(rock, clanZone * Mathf.SmoothStep(0.12f, 0.24f, slope) * 0.45f);

            // 河床与峡谷卵石浅滩
            float d = RiverDistance(x, z);
            float sand = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(RiverHalfWidth * 1.05f, RiverHalfWidth * 1.85f + Noise(x * 0.6f, z * 0.6f), d));
            dry *= 1f - Mathf.Max(dirt, rock, sand);
            dirt *= 1f - sand;
            return new Color(Mathf.Clamp01(dry), Mathf.Clamp01(dirt), Mathf.Clamp01(rock * (1f - sand * 0.65f)), Mathf.Clamp01(sand));
        }
    }
}
