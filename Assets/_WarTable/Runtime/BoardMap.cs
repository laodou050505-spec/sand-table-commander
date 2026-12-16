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
        /// 12-15 局域网对战：本机玩家坐在沙盘哪一边。+1 = 沙盘本地 +z 一边（蓝方，单机恒为此值）；−1 = 对面 −z 一边（红方客户端）。
        /// 只影响“贴着玩家”的东西（指挥台、令架、兵匣、桌边牌子、沙盘摆放朝向），地形与兵不动。
        /// </summary>
        public static int Near = 1;
        /// <summary>把“按玩家坐在 +z 一边写的”沙盘本地坐标换到本机玩家这一边（绕 y 转 180°）。</summary>
        public static UnityEngine.Vector3 NearLocal(UnityEngine.Vector3 v) => Near > 0 ? v : new UnityEngine.Vector3(-v.x, v.y, -v.z);
        /// <summary>
        /// 整张沙盘（含棋子、布景）的放大倍数 = 沙盘根节点的缩放。164 × 140 码 → 1.64 × 1.40 m 实景沙盘。
        /// </summary>
        public const float BoardScale = 1.00f;

        // ---------------------------------------------------------------- 布局（码）

        /// <summary>两翼对称柔和丘陵 + 中央古战场隆起圆丘 + 后排主堡台地 + 四角奇观山峰（180°对称，去棋盘感）。x, z, 半径, 高。</summary>
        public static Vector4[] Hills =
        {
            // 中央古战场自然缓丘 + 东西翼柔和坡脊 + 南北主堡台地（180° 对称公平）
            new Vector4(  0.0f,  0.0f, 19.5f, 1.75f),
            new Vector4(-32.0f, 16.0f, 15.0f, 1.60f), new Vector4(32.0f, -16.0f, 15.0f, 1.60f),
            new Vector4(  0.0f, 49.0f, 17.5f, 2.40f), new Vector4( 0.0f, -49.0f, 17.5f, 2.40f),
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

        /// <summary>2 处东西翼短小古战场断壁残垣（精简 80% 中央杂物，保持东西两翼与中场的开阔视野和战术迂回，Unity 码坐标）。</summary>
        public static readonly MobaWallDef[] MobaWalls =
        {
            new("FlankRuin_W", -27.0f, 0.0f, 1.8f, 4.8f, 2.3f),
            new("FlankRuin_E",  27.0f, 0.0f, 1.8f, 4.8f, 2.3f),
        };

        /// <summary>6 座核心策略建筑：蓝红双主堡 + 东西双翼 4 座战略箭楼（精简冗余高地塔，释放开阔中场，Unity 码坐标）。</summary>
        public static readonly MobaTowerDef[] MobaTowers =
        {
            new("crystal_0",  "蓝方王国主堡",   0,  0, 3, true,   0.0f,  49.0f, 3.6f, 3650.0, 17.5f, 1.25f, 64.0),
            new("tower_0_w1", "蓝方西翼箭楼",   0, -1, 1, false,-38.0f,  24.0f, 2.2f, 2400.0, 17.0f, 1.30f, 52.0),
            new("tower_0_e1", "蓝方东翼箭楼",   0,  1, 1, false, 38.0f,  24.0f, 2.2f, 2400.0, 17.0f, 1.30f, 52.0),
            new("crystal_1",  "红方氏族主堡",   1,  0, 3, true,   0.0f, -49.0f, 3.6f, 3650.0, 17.5f, 1.25f, 64.0),
            new("tower_1_w1", "红方西翼箭楼",   1, -1, 1, false,-38.0f, -24.0f, 2.2f, 2400.0, 17.0f, 1.30f, 52.0),
            new("tower_1_e1", "红方东翼箭楼",   1,  1, 1, false, 38.0f, -24.0f, 2.2f, 2400.0, 17.0f, 1.30f, 52.0),
        };

        /// <summary>4 处战略翼缘伏击灌丛（精简中场杂草，半径 MobaBushRadius = 4.2 码）。</summary>
        public static readonly Vector2[] MobaBushes =
        {
            new(-46.5f,   0.0f),
            new( 46.5f,   0.0f),
            new(-22.5f,  15.0f),
            new( 22.5f, -15.0f),
        };
        public const float MobaBushRadius = 4.2f;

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
        public static float WallBaseBlend(float x, float z, bool siege = false)
        {
            if (!SiegeEnabled && !siege) return 0f;
            float kx = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(WallHalfLength + 1.5f, WallHalfLength + 6.0f, Mathf.Abs(x)));
            float kz = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(-3.2f, 1.5f, z))
                     * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-24.0f, -20.5f, z));
            return kx * kz;
        }

        /// <summary>MOBA 策略建筑与局部地形贴脚平滑（紧缩压平范围，释放开阔中场自然丘陵起伏）。</summary>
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
            float baseKx = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(15.0f, 21.5f, Mathf.Abs(x)));
            float baseKz = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(38.0f, 42.5f, Mathf.Abs(z)))
                         * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(54.5f, 59.5f, Mathf.Abs(z)));
            Accum(baseKx * baseKz, 2.2f);

            // 2) 4 座外翼战略箭楼紧脚基地 -> 1.55 码（收紧半径以保留周围山坡起伏）
            foreach (var tw in MobaTowers)
            {
                if (tw.IsCrystal) continue;
                float td = Mathf.Sqrt((x - tw.Cx) * (x - tw.Cx) + (z - tw.Cz) * (z - tw.Cz));
                float tk = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(3.0f, 5.8f, td));
                Accum(tk, 1.55f);
            }

            // 3) 2 处东西翼断壁残垣紧脚基座 -> 1.25 码
            foreach (var w in MobaWalls)
            {
                float dx = Mathf.Max(0f, Mathf.Abs(x - w.Cx) - w.HalfW);
                float dz = Mathf.Max(0f, Mathf.Abs(z - w.Cz) - w.HalfD);
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                float wk = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.6f, 2.6f, dist));
                Accum(wk, 1.25f);
            }

            // 4) 中央古战场圆丘祭坛仅压平核心圆盘（半径 7.5 码内顺滑至 2.55 码），四周彻底还给自然山丘
            float altarDist = Mathf.Sqrt(x * x + z * z);
            float altarK = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(4.8f, 7.8f, altarDist));
            Accum(altarK, 2.55f);

            // 东西双战备补给营仅压平小圆座，不整块打平中场
            foreach (var camp in new[] { MobaHasteRunePos, MobaShieldRunePos })
            {
                float cd = Mathf.Sqrt((x - camp.x) * (x - camp.x) + (z - camp.y) * (z - camp.y));
                float ck = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(2.4f, 4.6f, cd));
                Accum(ck, 1.45f);
            }

            // 5) 4 处低矮灌丛柔和平滑地面，仅轻微贴脚防浮空
            foreach (var b in MobaBushes)
            {
                float bd = Mathf.Sqrt((x - b.x) * (x - b.x) + (z - b.y) * (z - b.y));
                float bk = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(MobaBushRadius * 0.5f, MobaBushRadius + 1.5f, bd));
                Accum(bk * 0.65f, 1.35f);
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

        /// <summary>自然蜿蜒古战道路网（去掉四条直角机械赛道支路，仅留两翼 S 形行军古道 + 横贯东西驿道 + 村桥外环）。</summary>
        public static readonly Vector2[][] Roads =
        {
            // 西翼蜿蜒古战道：蓝主堡 → 西翼箭楼 → 中央西侧口 → 红西翼箭楼 → 红主堡
            new[] { new Vector2(0, 49), new Vector2(-19, 43), new Vector2(-34, 32), new Vector2(-38, 24), new Vector2(-39, 10), new Vector2(-37, 0), new Vector2(-39, -10), new Vector2(-38, -24), new Vector2(-34, -32), new Vector2(-19, -43), new Vector2(0, -49) },
            // 东翼蜿蜒古战道：蓝主堡 → 东翼箭楼 → 中央东侧口 → 红东翼箭楼 → 红主堡
            new[] { new Vector2(0, 49), new Vector2(19, 43), new Vector2(34, 32), new Vector2(38, 24), new Vector2(39, 10), new Vector2(37, 0), new Vector2(39, -10), new Vector2(38, -24), new Vector2(34, -32), new Vector2(19, -43), new Vector2(0, -49) },
            // 横贯东西风化古驿道：东桥口 → 锻炉补给营 → 中央战旗古丘 → 战鼓营 → 西路口
            new[] { new Vector2(-47.5f, 2.5f), new Vector2(-36, 0.5f), new Vector2(-18.5f, -0.5f), new Vector2(0, 0), new Vector2(18.5f, 0.5f), new Vector2(36, 0f), new Vector2(47.5f, 2.0f) },
            // 东西外环接通石桥、村庄与外营地
            new[] { new Vector2(82, 9.5f), new Vector2(74, 8.8f), new Vector2(63, 8.0f), new Vector2(47.5f, 2.0f) },
            new[] { new Vector2(-47.5f, 2.5f), new Vector2(-64, 7.0f), new Vector2(-73, 5.5f), new Vector2(-82, 2.5f) },
            new[] { new Vector2(-67, 6), new Vector2(-69.5f, -11), new Vector2(-67, -28), new Vector2(-67, -39) },
            new[] { new Vector2(-69.5f, 10), new Vector2(-72, 25), new Vector2(-74, 35.5f) },
            new[] { new Vector2(0, 49), new Vector2(-2.0f, 61.5f) },
            new[] { new Vector2(0, -49), new Vector2(5.0f, -61.5f) },
        };
        public const float RoadHalfWidth = 1.75f;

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
        public static float Height(float x, float z) => SurfaceHeight(x, z, true);

        public static float SurfaceHeight(float x, float z, bool arena)
        {
            float h = 0f;
            foreach (var b in Hills) h += Bump(x, z, b);
            // 阶梯台地塑形（严格单调可微：在半坡形成明确陡峭石阶崖，坡顶平坦稳重适合列阵）
            h += 0.50f * Mathf.Sin(h * 1.12f);
            // 起伏噪声绕中心 180° 对称：保持两军公平
            h += (Undulation(x, z) + Undulation(-x, -z)) * 0.5f;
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
            if (arena && mb > 0f) h = Mathf.Lerp(h, mobaY, mb);
            // 布景件脚下的平台：压平到平台高度
            if (Pads != null)
                foreach (var p in Pads)
                {
                    float pd = Mathf.Sqrt((x - p.x) * (x - p.x) + (z - p.y) * (z - p.y));
                    float pk = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(p.z * 0.95f, p.z * 1.6f + 0.6f, pd));
                    if (pk > 0f) h = Mathf.Lerp(h, p.w, pk);
                }
            // 在通用布景平台之后塑形，避免相邻物件的平底互相覆盖成整块高台。
            float mask = HeadlandMask(x,z);
            return mask > 0 ? Mathf.Lerp(h, Headland(x,z), mask) : h;
        }

        static float Ease(float from, float to, float v) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, v));

        public static float HeadlandMask(float x, float z)
        {
            float ax = Mathf.Abs(x);
            if (ax <= Half || z >= -34f) return 0;
            return Ease(Half, 60, ax) * Ease(82, 78, ax) * Ease(-34, -40, z) * Ease(-70, -62, z);
        }

        // 峰顶水口、半坡岩坎与落水潭，单位为码。
        public static readonly Vector3 Spring = new(64.4f, 7.4f, -49.5f);
        public static readonly Vector3 Ledge = new(62.6f, 3.35f, -46.2f);
        public static readonly Vector3 Pool = new(RiverX(-42.2f), WaterLevel - 0.2f, -42.2f);

        static float Headland(float x, float z)
        {
            float n = Fbm(x*0.22f, z*0.22f) - 0.5f;
            float grain = Noise(x*0.62f + 4, z*0.62f) - 0.5f;
            if (x < 0)
            {
                // 塔楼只保留小块基脚。斜向延长的背脊分叉为两个缓坡，向村道逐渐放平。
                float dx = x + 68.5f, dz = z + 48.5f;
                float d = Mathf.Sqrt(dx*dx + dz*dz);
                float u = (dx + 0.47f*dz) / 13f, w = dz / 14f;
                float ridge = Ease(1.15f, 0, Mathf.Sqrt(u*u+w*w) + n*0.18f);
                float spur = Bump(x,z,new Vector4(-60,-54,10,2.45f))
                           + Bump(x,z,new Vector4(-75,-43,8,1.8f));
                float h = 0.35f + ridge * (5.2f + n*2.2f + grain*0.52f) + spur;
                return Mathf.Lerp(5.25f, h, Ease(3.6f, 6.6f, d));
            }

            // 泉眼两边的岩肩收拢到水道，河床从第二级跌水下方才开始。
            float channel = Mathf.Abs(x - (Ledge.x - (z-Ledge.z)*0.41f));
            float lip = z + (n*1.5f + grain*0.45f) * Ease(1,4,channel);
            float shelves = 4.15f * Ease(-47.0f,-49.5f,lip) + 5.55f * Ease(-43.15f,-46.1f,lip) - 2.28f;
            float slope = Ease(-65,-53,z) * Ease(76,66,x);
            float river = Mathf.Lerp(RiverBed,0.4f, Ease(1.65f,6.5f,RiverDistance(x,z)+n*1.2f));
            float bed = Mathf.Lerp(river, Mathf.Lerp(0.45f,shelves,slope), Ease(-42,-45,z));
            float shoulder = Bump(x,z,new Vector4(71,-50,11,4.2f))
                           + Bump(x,z,new Vector4(58,-52,8,2.3f))
                           + Bump(x,z,new Vector4(69,-42,7,2.85f));
            float bank = Ease(1.5f,5.5f,channel);
            return bed + bank * (shoulder * (0.92f + n*0.35f) + n*1.4f + grain*0.45f);
        }


        /// <summary>
        /// 布景件平台（x, z, 半径, 高度；码）。编辑器里搭沙盘前由 PropBuilder.ComputePads 按摆放表算出来；
        /// 都在布景带里，战场不受影响（玩法阶段要读高度时把它序列化进场景数据）。
        /// </summary>
        public static Vector4[] Pads;

        /// <summary>大范围自然地形起伏幅度（仅影响视觉地形凹凸，0.56 让战场丘谷斜阳立体分明同时不穿兵脚）。</summary>
        public static float UndulationScale = 0.56f;
        static float Undulation(float x, float z) => ((Fbm(x * 0.06f, z * 0.06f) - 0.5f) * 2.0f + (Fbm(x * 0.13f + 7f, z * 0.13f) - 0.5f) * 0.6f) * UndulationScale;

        /// <summary>地表混合权重：r 干草  g 土路  b 岩石  a 河床（都为 0 时是青草）。</summary>
        public static Color Weights(float x, float z, Vector3 normal)
        {
            float h = Height(x, z);
            float slope = 1f - normal.y;
            // 荒原生态植被分区：丘脊枯草风化带 + 北疆古土过渡，告别大片单调平涂草坪
            float dry = Mathf.Clamp01((Fbm(x * 0.055f + 3f, z * 0.055f) - 0.38f) * 2.2f) * 0.58f + Mathf.Clamp01((h - 1.45f) * 0.36f) * 0.44f;
            float clanZone = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-30f, -52f, z));
            dry = Mathf.Max(dry, clanZone * (0.45f + 0.32f * Fbm(x * 0.08f, z * 0.08f)));

            // 自然风化车辙古道：路缘加宽多尺度泥草侵蚀，融入自然草坡不显生硬条带
            float rd = RoadDistance(x, z);
            float edgeErode = Noise(x * 0.35f, z * 0.35f) * 0.65f + Noise(x * 0.95f + 5.2f, z * 0.95f - 3.1f) * 0.35f;
            float dirt = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(RoadHalfWidth * 0.68f, RoadHalfWidth * 1.85f + 0.85f * edgeErode, rd));
            float altarD = Mathf.Sqrt(x * x + z * z);
            dirt = Mathf.Max(dirt, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(5.5f, 8.8f + 0.9f * Noise(x * 0.45f, z * 0.45f), altarD)) * 0.92f);
            float base0D = Mathf.Sqrt(x * x + (z - 49f) * (z - 49f));
            float base1D = Mathf.Sqrt(x * x + (z + 49f) * (z + 49f));
            dirt = Mathf.Max(dirt, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(5.6f, 10.2f + 0.8f * edgeErode, Mathf.Min(base0D, base1D))) * 0.94f);
            // 村庄空地泥径
            float vd = Mathf.Sqrt((x - Village.x) * (x - Village.x) + (z - Village.y) * (z - Village.y));
            dirt = Mathf.Max(dirt, Mathf.SmoothStep(0.6f, 0f, vd / Village.z) * (0.42f + 0.45f * Noise(x * 0.5f, z * 0.5f)));

            // 岩石峭壁与坡肩碎岩肌理：丘坡肩露出冷灰碎岩，与草坡咬合自然
            float rock = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.09f, 0.24f, slope));
            float kd = Mathf.Sqrt((x - Knoll.x) * (x - Knoll.x) + (z - Knoll.y) * (z - Knoll.y)) / Knoll.z;
            rock = Mathf.Max(rock, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.22f, 0.82f, kd)) * (0.45f + 0.55f * Fbm(x * 0.28f, z * 0.28f)));
            float wd = Mathf.Sqrt((x - WaterfallPeak.x) * (x - WaterfallPeak.x) + (z - WaterfallPeak.y) * (z - WaterfallPeak.y)) / WaterfallPeak.z;
            rock = Mathf.Max(rock, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.18f, 0.78f, wd)) * (0.55f + 0.45f * Fbm(x * 0.25f + 4f, z * 0.25f)));
            rock = Mathf.Max(rock, clanZone * Mathf.SmoothStep(0.10f, 0.22f, slope) * 0.45f);

            // 河床与峡谷卵石浅滩
            float d = RiverDistance(x, z);
            float sand = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(RiverHalfWidth * 1.05f, RiverHalfWidth * 1.85f + Noise(x * 0.6f, z * 0.6f), d));
            float headland = HeadlandMask(x,z);
            if (headland > 0)
            {
                // 只在陡坡露出岩层，低坡回到草土，让通向哨塔的小径延伸到塔脚。
                float ledge = Ease(0.028f,0.19f,slope) * (0.64f + 0.36f*edgeErode);
                rock = Mathf.Lerp(rock, ledge, headland);
                if (x > 0) sand *= 1f - headland * Ease(-43,-46,z);
                else
                {
                    float path = Mathf.Abs(x+67.0f - Mathf.Sin((z+39)*0.46f)*1.5f);
                    dirt = Mathf.Max(dirt, headland * Ease(-47,-44,z) * Ease(2.1f,0.35f,path) * 0.72f);
                }
            }
            dry *= 1f - Mathf.Max(dirt, rock, sand);
            dirt *= 1f - sand;
            return new Color(Mathf.Clamp01(dry), Mathf.Clamp01(dirt), Mathf.Clamp01(rock * (1f - sand * 0.65f)), Mathf.Clamp01(sand));
        }
    }
}
