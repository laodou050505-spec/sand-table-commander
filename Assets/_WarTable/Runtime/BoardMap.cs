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
        /// <summary>战场半宽（码）：模拟层的战场 80 码见方 = 沙盘上 0.8 m。</summary>
        public const float Half = 40f;
        /// <summary>
        /// 沙盘内沿半宽（码）：左右各多出 20 码的布景带（河、对岸树林、村庄、牧场、塔），两军身后各多出 10 码放营地，
        /// 战场里不放大件，两军布阵不会压在房子上。
        /// </summary>
        public const float HalfX = 60f, HalfZ = 50f;
        /// <summary>
        /// 整张沙盘（含棋子、布景）的放大倍数 = 沙盘根节点的缩放。模拟层和所有搭建代码都在根节点本地坐标里算（1 码 = <see cref="Yard"/>），
        /// 放大只改这一个数：内沿 120 × 100 码 → 1.38 × 1.15 m，步兵棋子约 4 cm。
        /// </summary>
        public const float BoardScale = 1.15f;

        // ---------------------------------------------------------------- 布局（码）

        /// <summary>两翼对称高地 + 后排台地 + 四角奇观山峰（主战场仍绕中心 180° 对称保证攻防公平）。x, z, 半径, 高。</summary>
        public static Vector4[] Hills =
        {
            // 对称 MOBA 野区狙击高台 + 水晶圣坛台地（主战区开放双路与河道，保持 180° 对称公平）
            new Vector4(-12.5f, 17.5f, 9.5f, 3.2f), new Vector4(12.5f, -17.5f, 9.5f, 3.2f),
            new Vector4(0f, 35.0f, 13.0f, 2.2f), new Vector4(0f, -35.0f, 13.0f, 2.2f),
            // 浮岛环抱奇观高地（落在 |x|>45 或 |z|>42 布景带内，打造叠瀑山峰、崖壁城堡与南北基地高台）
            new Vector4(54f, 36f, 11.0f, 6.2f),
            new Vector4(-53f, 32f, 11.5f, 5.8f),
            new Vector4(-55f, -19f, 10.5f, 3.6f),
            new Vector4(-22f, -46f, 12.0f, 3.4f), new Vector4(22f, -46f, 12.0f, 3.4f),
            new Vector4(3.5f, -45.5f, 11.0f, 2.6f),
            new Vector4(-24f, 46f, 11.0f, 2.8f), new Vector4(24f, 46f, 11.0f, 2.8f),
            new Vector4(-1.5f, 45.5f, 11.0f, 2.2f),
        };

        /// <summary>右后城堡悬崖岩台（玩家右手边远角，边缘柔和过渡不突兀翘角）。</summary>
        public static readonly Vector4 Knoll = new Vector4(-48.5f, -34.0f, 10.5f, 9.8f);
        /// <summary>左后叠瀑高峰山体（玩家左手边远角，内敛峭壁引水入河）。</summary>
        public static readonly Vector4 WaterfallPeak = new Vector4(49.5f, -35.5f, 11.5f, 12.8f);
        /// <summary>村庄所在的缓台地（玩家右手边布景带）。</summary>
        public static readonly Vector4 Village = new Vector4(-50f, 5f, 11.5f, 1.2f);

        /// <summary>立体峡谷河道中心线的 x（随 z 弯曲），沿玩家左侧从叠瀑山峰奔流至前崖悬空泻入云海。</summary>
        public static float RiverX(float z) => 46.5f + 3.4f * Mathf.Sin(z * 0.08f + 0.6f) + 1.2f * Mathf.Sin(z * 0.19f + 2.0f);
        public const float RiverHalfWidth = 3.1f;
        public const float RiverBed = -2.8f;
        public const float WaterLevel = -0.85f;
        /// <summary>石桥所在的 z。</summary>
        public const float BridgeZ = 6f;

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
            public readonly int Team, Lane;
            public readonly float Cx, Cz, Radius, Range, Cooldown;
            public readonly double MaxHp, Damage;
            public readonly bool IsCrystal;
            public MobaTowerDef(string id, string name, int team, int lane, bool isCrystal, float cx, float cz,
                float radius, double maxHp, float range, float cooldown, double damage)
            {
                Id = id; Name = name; Team = team; Lane = lane; IsCrystal = isCrystal;
                Cx = cx; Cz = cz; Radius = radius; MaxHp = maxHp; Range = range; Cooldown = cooldown; Damage = damage;
            }
        }

        /// <summary>10 段实体石墙（彻底阻断中路对撞、隔离西/野/东三区并保护高地，Unity 码坐标）。</summary>
        public static readonly MobaWallDef[] MobaWalls =
        {
            new("PitWall_S",   0.0f,   8.8f, 7.2f, 1.6f, 4.2f),
            new("PitWall_N",   0.0f,  -8.8f, 7.2f, 1.6f, 4.2f),
            new("LaneWall_SW",-19.5f, 13.5f, 2.0f, 6.2f, 4.4f),
            new("LaneWall_NW",-19.5f,-13.5f, 2.0f, 6.2f, 4.4f),
            new("LaneWall_SE", 19.5f, 13.5f, 2.0f, 6.2f, 4.4f),
            new("LaneWall_NE", 19.5f,-13.5f, 2.0f, 6.2f, 4.4f),
            new("BaseWall_SL",-14.5f, 28.0f, 4.8f, 1.5f, 4.0f),
            new("BaseWall_SR", 14.5f, 28.0f, 4.8f, 1.5f, 4.0f),
            new("BaseWall_NL",-14.5f,-28.0f, 4.8f, 1.5f, 4.0f),
            new("BaseWall_NR", 14.5f,-28.0f, 4.8f, 1.5f, 4.0f),
        };

        /// <summary>6 座策略建筑：蓝红主城水晶各 1 + 西东双路外塔各 2（Unity 码坐标）。</summary>
        public static readonly MobaTowerDef[] MobaTowers =
        {
            new("crystal_0", "蓝方主城水晶", 0,  0, true,   0.0f,  35.0f, 2.6f, 1200.0, 12.5f, 1.20f, 48.0),
            new("tower_0_w", "蓝方西路外塔", 0, -1, false, -30.0f,  15.0f, 2.1f,  520.0, 14.5f, 1.35f, 40.0),
            new("tower_0_e", "蓝方东路外塔", 0,  1, false,  30.0f,  15.0f, 2.1f,  520.0, 14.5f, 1.35f, 40.0),
            new("crystal_1", "红方主城水晶", 1,  0, true,   0.0f, -35.0f, 2.6f, 1200.0, 12.5f, 1.20f, 48.0),
            new("tower_1_w", "红方西路外塔", 1, -1, false, -30.0f, -15.0f, 2.1f,  520.0, 14.5f, 1.35f, 40.0),
            new("tower_1_e", "红方东路外塔", 1,  1, false,  30.0f, -15.0f, 2.1f,  520.0, 14.5f, 1.35f, 40.0),
        };

        /// <summary>8 处对称伏击草丛（半径 MobaBushRadius = 3.8 码）。</summary>
        public static readonly Vector2[] MobaBushes =
        {
            new(-35.5f,  0.0f), new( 35.5f,  0.0f),
            new(-23.5f,  5.5f), new(-23.5f, -5.5f),
            new( 23.5f,  5.5f), new( 23.5f, -5.5f),
            new(-11.0f,  7.2f), new( 11.0f, -7.2f),
        };
        public const float MobaBushRadius = 3.8f;

        /// <summary>中央战魂圣泉祭坛与东西河道双神符位置。</summary>
        public static readonly Vector2 MobaAltarPos = Vector2.zero;
        public const float MobaAltarRadius = 5.2f;
        public static readonly Vector2 MobaHasteRunePos = new(-12.5f, 0.0f);
        public static readonly Vector2 MobaShieldRunePos = new(12.5f, 0.0f);
        public const float MobaRuneRadius = 2.6f;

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

            // 1) 南北基地水晶高台 [|z|>29.5, |x|<17] 压稳至 2.0 码
            float baseKx = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(12.0f, 19.0f, Mathf.Abs(x)));
            float baseKz = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(26.0f, 31.0f, Mathf.Abs(z)))
                         * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(39.0f, 43.0f, Mathf.Abs(z)));
            Accum(baseKx * baseKz, 2.0f);

            // 2) 4 座防御外塔基地与道路环岛 (±30, ±15) -> 1.4 码
            foreach (var tw in MobaTowers)
            {
                if (tw.IsCrystal) continue;
                float td = Mathf.Sqrt((x - tw.Cx) * (x - tw.Cx) + (z - tw.Cz) * (z - tw.Cz));
                float tk = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(3.8f, 7.2f, td));
                Accum(tk, 1.4f);
            }

            // 3) 10 段实体隔墙基座 -> 1.4 码（高地 BaseWall 用 1.85 码衔接水晶台地）
            foreach (var w in MobaWalls)
            {
                float dx = Mathf.Max(0f, Mathf.Abs(x - w.Cx) - w.HalfW);
                float dz = Mathf.Max(0f, Mathf.Abs(z - w.Cz) - w.HalfD);
                float dist = Mathf.Sqrt(dx * dx + dz * dz);
                float wk = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.8f, 3.2f, dist));
                float ty = w.Name.StartsWith("BaseWall") ? 1.85f : 1.4f;
                Accum(wk, ty);
            }

            // 4) 中央圣泉祭坛 + 双神符河道中带 -> 1.35 码（保证中央野区河道战平阔整洁）
            float midKx = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(14.5f, 20.0f, Mathf.Abs(x)));
            float midKz = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(5.5f, 10.5f, Mathf.Abs(z)));
            Accum(midKx * midKz, 1.35f);

            // 5) 8 块草丛圆盘地面压平，防灌木浮空
            foreach (var b in MobaBushes)
            {
                float bd = Mathf.Sqrt((x - b.x) * (x - b.x) + (z - b.y) * (z - b.y));
                float bk = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(MobaBushRadius * 0.7f, MobaBushRadius + 2.2f, bd));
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

        /// <summary>MOBA 对称双路石板大道 + 中央河道野区通道 + 外环村桥连线（码）。</summary>
        public static readonly Vector2[][] Roads =
        {
            // 西路主大道：蓝水晶 → 西高地口 → 蓝西塔 → 西河口草 → 红西塔 → 红水晶
            new[] { new Vector2(0, 35), new Vector2(-18, 34), new Vector2(-29.5f, 26), new Vector2(-30, 15), new Vector2(-30, 0), new Vector2(-30, -15), new Vector2(-29.5f, -26), new Vector2(-18, -34), new Vector2(0, -35) },
            // 东路主大道：蓝水晶 → 东高地口 → 蓝东塔 → 东河口草 → 红东塔 → 红水晶
            new[] { new Vector2(0, 35), new Vector2(18, 34), new Vector2(29.5f, 26), new Vector2(30, 15), new Vector2(30, 0), new Vector2(30, -15), new Vector2(29.5f, -26), new Vector2(18, -34), new Vector2(0, -35) },
            // 中央横穿河道：贯穿西路 ↔ 疾风神符 ↔ 圣泉祭坛 ↔ 铁壁神符 ↔ 东路
            new[] { new Vector2(-34, 0), new Vector2(-24, 0), new Vector2(-12.5f, 0), new Vector2(0, 0), new Vector2(12.5f, 0), new Vector2(24, 0), new Vector2(34, 0) },
            // 野区四象限交叉小径（绕过 PitWall 经双高地出入基地中门）
            new[] { new Vector2(-12.5f, 0), new Vector2(-12.5f, 17.5f), new Vector2(0, 26), new Vector2(0, 35) },
            new[] { new Vector2( 12.5f, 0), new Vector2( 12.5f, 17.5f), new Vector2(0, 26) },
            new[] { new Vector2(-12.5f, 0), new Vector2(-12.5f,-17.5f), new Vector2(0,-26), new Vector2(0,-35) },
            new[] { new Vector2( 12.5f, 0), new Vector2( 12.5f,-17.5f), new Vector2(0,-26) },
            // 东西外环接通石桥、村庄与主战区
            new[] { new Vector2(60, 7), new Vector2(54, 6.4f), new Vector2(45, 6), new Vector2(35, 3) },
            new[] { new Vector2(-35, 3), new Vector2(-46, 5), new Vector2(-53, 4), new Vector2(-60, 2) },
            new[] { new Vector2(-48, 4), new Vector2(-50, -8), new Vector2(-48, -20), new Vector2(-48, -28) },
            new[] { new Vector2(-50, 7), new Vector2(-52, 18), new Vector2(-53.5f, 25.5f) },
            new[] { new Vector2(0, 35), new Vector2(-1.5f, 44) },
            new[] { new Vector2(0, -35), new Vector2(3.5f, -44) },
        };
        public const float RoadHalfWidth = 1.65f;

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
            float ek = Mathf.InverseLerp(0.0f, 5.2f, edge);
            if (d < RiverHalfWidth * 1.85f && z > -35f)
            {
                float mouthBed = z > 42f ? Mathf.Min(RiverBed, WaterLevel - 0.85f) : RiverBed * bank;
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
            // 南绿北暖金对比：向阳高坡点缀金黄干草，敌军北疆（z < -24）逐渐转入粗犷暖金秋土部落高地
            float dry = Mathf.Clamp01((Fbm(x * 0.055f + 3f, z * 0.055f) - 0.44f) * 2.1f) * 0.50f + Mathf.Clamp01((h - 1.8f) * 0.32f) * 0.38f;
            float clanZone = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-24f, -40f, z));
            dry = Mathf.Max(dry, clanZone * (0.45f + 0.32f * Fbm(x * 0.08f, z * 0.08f)));

            // 暖米大方石板大道 + 双基地高台圆阵广场 + 中央圣泉祭坛石台广场
            float rd = RoadDistance(x, z);
            float dirt = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(RoadHalfWidth * 0.85f, RoadHalfWidth * 1.75f + 0.30f * Noise(x * 0.6f, z * 0.6f), rd));
            float altarD = Mathf.Sqrt(x * x + z * z);
            dirt = Mathf.Max(dirt, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(4.8f, 7.6f + 0.7f * Noise(x * 0.45f, z * 0.45f), altarD)) * 0.98f);
            float base0D = Mathf.Sqrt(x * x + (z - 35f) * (z - 35f));
            float base1D = Mathf.Sqrt(x * x + (z + 35f) * (z + 35f));
            dirt = Mathf.Max(dirt, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(4.5f, 8.2f, Mathf.Min(base0D, base1D))) * 0.96f);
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
