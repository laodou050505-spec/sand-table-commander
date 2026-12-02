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
            // 主战区对称阶梯双高地 + 中路后排俯瞰台地（模拟层会自动取这几座，同步物理行军与视野高低差）
            new Vector4(-17.5f, 4.5f, 21.5f, 7.2f), new Vector4(17.5f, -4.5f, 21.5f, 7.2f),
            new Vector4(-2.0f, 19.5f, 18.0f, 3.8f), new Vector4(2.0f, -19.5f, 18.0f, 3.8f),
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

        // ---------------------------------------------------------------- 完整攻城战城防单点真值（物理与 3D 城防共享）
        public const bool SiegeEnabled = true;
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

        /// <summary>生成与地面与 3D 城防 100% 同步的模拟层 Wall 实例。</summary>
        public static WarTable.Sim.Wall CreateSimWall() => new()
        {
            Z = WallZ,
            Thick = WallThick,
            BaseY = WallBaseY,
            Height = WallHeight,
            Gate = GateHalfWidth,
            GateClosed = true,
            GateHp = GateMaxHp,
            GateMaxHp = GateMaxHp,
            Inside = -1.0,
            HalfLength = WallHalfLength,
            Ramps = System.Array.ConvertAll(RampXs, v => (double)v),
            Ladders = System.Array.ConvertAll(LadderXs, v => (double)(-v)),
            RampLen = RampLen,
        };

        /// <summary>城墙、城门、云梯踏坪与坡道基带的平滑压平权重（0=原地形，1=平稳过渡到 WallBaseY）。</summary>
        public static float WallBaseBlend(float x, float z)
        {
            if (!SiegeEnabled) return 0f;
            float kx = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(WallHalfLength + 1.5f, WallHalfLength + 6.0f, Mathf.Abs(x)));
            float kz = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(-3.2f, 1.5f, z))
                     * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-24.0f, -20.5f, z));
            return kx * kz;
        }

        /// <summary>攻城建筑走道/地面高度查询（供编辑器摆兵与预览定位用，单位：码）。</summary>
        public static float SiegeSurfaceY(float ux, float uz, bool preferWall)
        {
            if (SiegeEnabled && preferWall && Mathf.Abs(ux) <= WallHalfLength && Mathf.Abs(uz - WallZ) <= WallThick * 0.55f)
                return WallTopY;
            return Height(ux, uz);
        }

        /// <summary>石板大道折线（码）：纵横贯通南北两军宏大城门、中央圆形石板竞技场、石桥与村庄。</summary>
        public static readonly Vector2[][] Roads =
        {
            // 横穿战场的大道：东树林 → 双拱石桥 → 中央石板广场 → 村庄
            new[] { new Vector2(60, 7), new Vector2(54, 6.4f), new Vector2(45, 6), new Vector2(36, 5), new Vector2(20, 2.5f), new Vector2(0, 0), new Vector2(-20, 2.0f), new Vector2(-38, 4.8f), new Vector2(-46, 5) },
            // 村庄里的小路 → 村外
            new[] { new Vector2(-46, 5), new Vector2(-53, 4), new Vector2(-60, 2) },
            // 村庄 → 崖顶瞭望塔
            new[] { new Vector2(-48, 4), new Vector2(-50, -8), new Vector2(-48, -20), new Vector2(-48, -28) },
            // 村庄 → 风车高台
            new[] { new Vector2(-50, 7), new Vector2(-52, 18), new Vector2(-53.5f, 25.5f) },
            // 我军王国主门楼 → 中央竞技场广场
            new[] { new Vector2(-1.5f, 44), new Vector2(-1.8f, 34), new Vector2(-2.0f, 24), new Vector2(-1.2f, 12), new Vector2(0, 0) },
            // 敌军部落要塞 → 中央竞技场广场
            new[] { new Vector2(3.5f, -44), new Vector2(3.2f, -34), new Vector2(2.8f, -24), new Vector2(1.5f, -12), new Vector2(0, 0) },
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
            // 城墙与坡道底座平滑台基（使整条 50 码城墙与城内石阶稳定坐落于 WallBaseY = 2.0 码，避免半截埋入或悬空）
            float wb = WallBaseBlend(x, z);
            if (wb > 0f) h = Mathf.Lerp(h, WallBaseY, wb);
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

            // 暖米大方石板大道 + 城门前集结区圆形古石板竞技场广场（略南移至 z = +4.5 铺满门前广场）
            float rd = RoadDistance(x, z);
            float dirt = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(RoadHalfWidth * 0.85f, RoadHalfWidth * 1.75f + 0.30f * Noise(x * 0.6f, z * 0.6f), rd));
            float pdPlaza = Mathf.Sqrt(x * x + (z - 4.5f) * (z - 4.5f));
            dirt = Mathf.Max(dirt, Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(6.5f, 10.5f + 1.0f * Noise(x * 0.45f, z * 0.45f), pdPlaza)) * 0.98f);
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
