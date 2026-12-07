using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 立体微缩生态浮岛奇观建造器（云顶之弈 / 桌面微缩模型风）：
    /// 1. 雕刻环绕整张地形边界的 6 层收窄倒锥手绘卡通悬崖剖面、青翠厚唇草檐、底部石笋与发光魔法晶簇；
    /// 2. 搭设左后叠瀑高峰山泉瀑、南崖出口百米悬空大瀑布及右后城堡峭壁跌水；
    /// 3. 营造晴空渐变天穹、28 朵漂浮卡通云海及 5 座环绕卫星小浮岛（置于 PreviewOnly 下，不污染 MR 透视）。
    /// </summary>
    public static class FloatingIslandBuilder
    {
        const string MeshDir = "Assets/_WarTable/Art/Generated";
        const string PuffPath = "Assets/_WarTable/Art/Generated/SoftPuff.png";

        /// <summary>取代旧方正木框：建造主岛立体倒锥悬崖基座与底部魔法悬浮晶簇（沿用节点名 Frame 兼容放大模式与战役地图）。</summary>
        public static void BuildIslandBase(Transform board)
        {
            var old = board.Find("Frame");
            if (old) Object.DestroyImmediate(old.gameObject);

            var frame = new GameObject("Frame").transform;
            frame.SetParent(board, false);

            var (rockMesh, crystalMesh) = BuildIslandMeshes();

            var rockMat = BoardBuilder.Mat("M_IslandRock", "WarTable/MiniLit", m =>
            {
                m.SetTexture("_BaseMap", Texture2D.whiteTexture);
                m.SetFloat("_UseVertexColor", 1f);
                m.SetColor("_BaseColor", Color.white);
                m.SetColor("_ShadowColor", new Color(0.28f, 0.36f, 0.60f));
                m.SetColor("_RimColor", new Color(0.86f, 0.94f, 1.0f));
                m.SetFloat("_Gloss", 0.08f);
                m.SetFloat("_GlossSize", 24f);
                m.SetFloat("_RimStrength", 0.24f);
                m.SetFloat("_Ambient", 0.44f);
                m.SetFloat("_ShadeSoft", 0.55f);
            });

            var crystalMat = BoardBuilder.Mat("M_IslandCrystal", "WarTable/MiniLit", m =>
            {
                m.SetTexture("_BaseMap", Texture2D.whiteTexture);
                m.SetFloat("_UseVertexColor", 1f);
                m.SetColor("_BaseColor", new Color(0.36f, 0.90f, 1.0f));
                m.SetColor("_ShadowColor", new Color(0.14f, 0.34f, 0.68f));
                m.SetColor("_RimColor", new Color(0.85f, 0.98f, 1.0f));
                m.SetColor("_EmissionColor", new Color(0.08f, 0.42f, 0.68f));
                m.SetFloat("_Gloss", 0.85f);
                m.SetFloat("_GlossSize", 72f);
                m.SetFloat("_RimStrength", 0.60f);
                m.SetFloat("_Ambient", 0.55f);
            });

            var rockGo = new GameObject("IslandCliffBody");
            rockGo.transform.SetParent(frame, false);
            rockGo.AddComponent<MeshFilter>().sharedMesh = SaveMesh(rockMesh, "IslandCliff");
            var rockR = rockGo.AddComponent<MeshRenderer>();
            rockR.sharedMaterial = rockMat;
            rockR.shadowCastingMode = ShadowCastingMode.On;
            rockR.receiveShadows = true;

            var cryGo = new GameObject("IslandCrystals");
            cryGo.transform.SetParent(frame, false);
            cryGo.AddComponent<MeshFilter>().sharedMesh = SaveMesh(crystalMesh, "IslandCrystals");
            var cryR = cryGo.AddComponent<MeshRenderer>();
            cryR.sharedMaterial = crystalMat;
            cryR.shadowCastingMode = ShadowCastingMode.Off;
            cryR.receiveShadows = false;
        }

        static (Mesh rock, Mesh crystal) BuildIslandMeshes()
        {
            const int perSide = 40;
            const int N = perSide * 4;
            float HZ = BoardMap.HalfZ * BoardMap.Yard;
            float Y = BoardMap.Yard;

            // 生成从上往下看逆时针（CCW）的一圈边界采样点（yard 坐标系下算准确地形边沿）
            var seamPts = new Vector3[N];
            var lipTop = new Vector3[N];
            var lipDrop = new Vector3[N];
            var r3 = new Vector3[N];
            var r4 = new Vector3[N];
            var r5 = new Vector3[N];
            var isOutlet = new bool[N];

            for (int i = 0; i < N; i++)
            {
                int side = i / perSide;
                float f = (i % perSide) / (float)perSide; // [0, 1)
                float gx, gz;
                // 严格 CCW 走四条边：(+Z 边从 +X 到 -X) -> (-X 边从 +Z 到 -Z) -> (-Z 边从 -X 到 +X) -> (+X 边从 -Z 到 +Z)
                if (side == 0) { gx = Mathf.Lerp(BoardMap.HalfX, -BoardMap.HalfX, f); gz = BoardMap.HalfZ; }
                else if (side == 1) { gx = -BoardMap.HalfX; gz = Mathf.Lerp(BoardMap.HalfZ, -BoardMap.HalfZ, f); }
                else if (side == 2) { gx = Mathf.Lerp(-BoardMap.HalfX, BoardMap.HalfX, f); gz = -BoardMap.HalfZ; }
                else { gx = BoardMap.HalfX; gz = Mathf.Lerp(-BoardMap.HalfZ, BoardMap.HalfZ, f); }

                float len = Mathf.Max(1e-4f, Mathf.Sqrt(gx * gx + gz * gz));
                float nx = gx / len, nz = gz / len; // 径向外方向
                float theta = Mathf.Atan2(gz, gx);
                float baseY = BoardMap.Height(gx, gz) * Y;
                bool outlet = gz > BoardMap.HalfZ - 6f && BoardMap.RiverDistance(gx, gz) < BoardMap.RiverHalfWidth * 1.48f;
                isOutlet[i] = outlet;

                // 内沿紧咬地形边缘内缩 0.8 码，彻底杜绝缝隙漏光
                float inX = gx - nx * 0.8f;
                float inZ = gz - nz * 0.8f;
                float inY = BoardMap.Height(inX, inZ) * Y - 0.002f;
                seamPts[i] = new Vector3(inX * Y, inY, inZ * Y);

                // 紧凑温和的卡通苔草檐口与岩石凹凸（与地表无缝衔接，不显荧光塑料宽边）
                float nA = BoardMap.Fbm(Mathf.Cos(theta) * 3.4f + 4f, Mathf.Sin(theta) * 3.4f + 1.5f);
                float nB = BoardMap.Fbm(Mathf.Cos(theta * 2f) * 4.8f + 11f, Mathf.Sin(theta * 2f) * 4.8f + 7f);
                float lipOut = outlet ? 0.30f : (1.15f + nA * 1.35f);
                float lx = (gx + nx * lipOut) * Y;
                float lz = (gz + nz * lipOut) * Y;
                float topY = outlet ? (BoardMap.WaterLevel * Y - 0.005f) : (baseY + 0.0008f);
                lipTop[i] = new Vector3(lx, topY, lz);

                float dropAmt = outlet ? 0.012f : (0.012f + nB * 0.014f);
                float lipIn = outlet ? 0.25f : (0.55f + nA * 0.40f);
                lipDrop[i] = new Vector3((gx + nx * (lipOut - lipIn)) * Y, topY - dropAmt, (gz + nz * (lipOut - lipIn)) * Y);

                // 第 3~5 层渐次收窄、错落外棱角形成低模块面岩崖
                float jag3 = (nB - 0.45f) * 0.055f + (nA - 0.5f) * 0.035f;
                float jag4 = (nA - 0.48f) * 0.075f - (nB - 0.5f) * 0.035f;
                float jag5 = (nB - 0.50f) * 0.045f;

                float r3x = lx * 0.86f + nx * jag3;
                float r3z = lz * 0.86f + nz * jag3;
                float y3 = Mathf.Min(topY - dropAmt - 0.028f, -0.056f - nA * 0.018f);
                r3[i] = new Vector3(r3x, y3, r3z);

                float r4x = lx * 0.58f + nx * jag4;
                float r4z = lz * 0.58f + nz * jag4;
                float y4 = -0.118f - nB * 0.024f;
                r4[i] = new Vector3(r4x, y4, r4z);

                float r5x = lx * 0.24f + nx * jag5;
                float r5z = lz * 0.24f + nz * jag5;
                float y5 = -0.172f - nA * 0.020f;
                r5[i] = new Vector3(r5x, y5, r5z);
            }

            var v = new List<Vector3>(16000);
            var nrm = new List<Vector3>(16000);
            var col = new List<Color>(16000);
            var tri = new List<int>(16000);
            var rnd = new System.Random(20261202);

            void FlatTri(Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc, int flipMode = 1)
            {
                Vector3 faceN = Vector3.Cross(b - a, c - a);
                if (flipMode != 0)
                {
                    Vector3 mid = (a + b + c) / 3f;
                    // flipMode == 1：从浮岛质心内部指往表面的外法线；flipMode == 2：草檐顶面朝上外方
                    Vector3 outRef = flipMode == 2
                        ? new Vector3(mid.x * 0.35f, 1.0f, mid.z * 0.35f)
                        : (mid - new Vector3(0f, 0.04f, 0f));
                    if (Vector3.Dot(faceN, outRef) < 0f)
                    {
                        (b, c) = (c, b);
                        (cb, cc) = (cc, cb);
                        faceN = -faceN;
                    }
                }
                Vector3 un = faceN.sqrMagnitude > 1e-12f ? faceN.normalized : Vector3.up;
                int s = v.Count;
                v.Add(a); v.Add(b); v.Add(c);
                nrm.Add(un); nrm.Add(un); nrm.Add(un);
                col.Add(ca); col.Add(cb); col.Add(cc);
                tri.Add(s); tri.Add(s + 1); tri.Add(s + 2);
            }

            void FlatQuad(Vector3 tl, Vector3 tr, Vector3 bl, Vector3 br, Color cTop, Color cBot, int flipMode = 1)
            {
                float jit = 0.94f + (float)rnd.NextDouble() * 0.12f;
                Color ct = cTop * jit; ct.a = 1f;
                Color cb = cBot * jit; cb.a = 1f;
                FlatTri(tl, bl, br, ct, cb, cb, flipMode);
                FlatTri(tl, br, tr, ct, cb, ct, flipMode);
            }

            Color colGrassMain = new Color(0.38f, 0.48f, 0.21f);
            Color colGrassNorth = new Color(0.56f, 0.42f, 0.19f);
            Color colGrassDrop = new Color(0.29f, 0.37f, 0.16f);
            Color colSoil = new Color(0.46f, 0.34f, 0.24f);
            Color colRockWarm = new Color(0.60f, 0.56f, 0.52f);
            Color colRockCool = new Color(0.46f, 0.49f, 0.58f);
            Color colRockDeep = new Color(0.30f, 0.34f, 0.48f);
            Color colOutletWet = new Color(0.38f, 0.44f, 0.46f);

            for (int i = 0; i < N; i++)
            {
                int j = (i + 1) % N;
                float northMix = Mathf.Clamp01((-lipTop[i].z / HZ - 0.35f) * 1.4f);
                float rockExposure = Mathf.Clamp01((lipTop[i].y - 0.020f) * 28f);
                Color gBase = Color.Lerp(colGrassMain, colGrassNorth, northMix);
                Color gTop = isOutlet[i] ? colOutletWet : Color.Lerp(gBase, colRockWarm, rockExposure);
                Color gDrop = isOutlet[i] ? colRockCool : Color.Lerp(Color.Lerp(colGrassDrop, new Color(0.44f, 0.31f, 0.15f), northMix), colSoil, rockExposure * 0.7f);

                // 草坪厚挑檐顶面（法线严格朝上+外）+ 垂坠锯齿边
                FlatQuad(seamPts[i], seamPts[j], lipTop[i], lipTop[j], gTop * 1.02f, gTop * 0.96f, 2);
                FlatQuad(lipTop[i], lipTop[j], lipDrop[i], lipDrop[j], gTop, gDrop, 1);
                // 崖壁分层（土 -> 暖石 -> 冷蓝灰石 -> 深靛底锥）
                FlatQuad(lipDrop[i], lipDrop[j], r3[i], r3[j], isOutlet[i] ? colRockCool : colSoil, colRockWarm, 1);
                FlatQuad(r3[i], r3[j], r4[i], r4[j], colRockWarm, colRockCool, 1);
                FlatQuad(r4[i], r4[j], r5[i], r5[j], colRockCool, colRockDeep, 1);
            }

            // 浮岛底锥封底（紧凑指向核心悬垂尖锥 -0.205m，MR 平视时整体精致轻盈不砸地板）
            Vector3 apex = new Vector3(0f, -0.205f, 0f);
            for (int i = 0; i < N; i++)
            {
                int j = (i + 1) % N;
                float jit = 0.93f + (float)rnd.NextDouble() * 0.14f;
                FlatTri(r5[i], apex, r5[j], colRockDeep * jit, (colRockDeep * 0.85f) * jit, colRockDeep * jit, 1);
            }

            // 8 根紧凑悬垂岩笋（上收 +0.13m，长度缩至半，避免平视下大灰刺穿帮）
            var spikes = new[]
            {
                new Vector4( 0.00f, -0.19f,  0.00f, 0.145f),
                new Vector4( 0.33f, -0.14f,  0.19f, 0.115f),
                new Vector4(-0.35f, -0.14f,  0.22f, 0.120f),
                new Vector4( 0.35f, -0.13f, -0.24f, 0.125f),
                new Vector4(-0.33f, -0.13f, -0.27f, 0.120f),
                new Vector4( 0.49f, -0.08f,  0.00f, 0.095f),
                new Vector4(-0.48f, -0.07f, -0.03f, 0.095f),
                new Vector4( 0.03f, -0.12f,  0.34f, 0.110f),
            };
            foreach (var sp in spikes)
                AddSpire(v, nrm, col, tri, new Vector3(sp.x, sp.y, sp.z), sp.w * 0.45f, sp.w, colRockCool, colRockDeep * 0.82f, rnd);

            // 悬崖边缘点缀 26 束卡通下垂绿藤叶簇
            Color vineTop = new Color(0.32f, 0.64f, 0.22f);
            Color vineTip = new Color(0.56f, 0.78f, 0.24f);
            for (int k = 0; k < 26; k++)
            {
                int idx = (k * 6 + 3) % N;
                if (isOutlet[idx]) continue;
                Vector3 p = lipDrop[idx];
                Vector3 outN = new Vector3(p.x, 0f, p.z).normalized;
                Vector3 tan = Vector3.Cross(Vector3.up, outN).normalized;
                float vw = 0.014f + (float)rnd.NextDouble() * 0.012f;
                float vh = 0.024f + (float)rnd.NextDouble() * 0.032f;
                Vector3 a = p + tan * vw + outN * 0.003f;
                Vector3 b = p - tan * vw + outN * 0.003f;
                Vector3 c = p - Vector3.up * vh + outN * 0.001f;
                FlatTri(a, b, c, vineTop, vineTop, vineTip, 0);
                FlatTri(b, a, c, vineTop, vineTop, vineTip, 0);
            }

            var rockMesh = new Mesh { name = "IslandCliff", indexFormat = IndexFormat.UInt32 };
            rockMesh.SetVertices(v); rockMesh.SetNormals(nrm); rockMesh.SetColors(col); rockMesh.SetTriangles(tri, 0);
            rockMesh.RecalculateBounds();

            // 14 根精巧魔法悬浮晶簇，紧凑斜插在悬崖底锥周围（MR 平视清晰柔和）
            var cv = new List<Vector3>(); var cn = new List<Vector3>(); var cc = new List<Color>(); var ct = new List<int>();
            Color cryBright = new Color(0.68f, 0.96f, 1.0f);
            Color cryBase = new Color(0.18f, 0.62f, 0.92f);
            for (int k = 0; k < 14; k++)
            {
                float ang = k * Mathf.PI * 2f / 14f + 0.22f;
                float rx = Mathf.Cos(ang) * (0.37f + (k % 3) * 0.10f);
                float rz = Mathf.Sin(ang) * (0.30f + (k % 2) * 0.09f);
                float cy = -0.115f - (k % 3) * 0.026f;
                float cLen = 0.036f + (k % 3) * 0.014f;
                Vector3 dir = new Vector3(Mathf.Cos(ang) * 0.42f, -1f, Mathf.Sin(ang) * 0.42f).normalized;
                AddCrystalPrism(cv, cn, cc, ct, new Vector3(rx, cy, rz), dir, cLen, cLen * 0.24f, cryBase, cryBright);
            }
            var crystalMesh = new Mesh { name = "IslandCrystals", indexFormat = IndexFormat.UInt32 };
            crystalMesh.SetVertices(cv); crystalMesh.SetNormals(cn); crystalMesh.SetColors(cc); crystalMesh.SetTriangles(ct, 0);
            crystalMesh.RecalculateBounds();

            return (rockMesh, crystalMesh);
        }

        static void AddSpire(List<Vector3> v, List<Vector3> nrm, List<Color> col, List<int> tri,
            Vector3 topCenter, float radius, float length, Color topCol, Color tipCol, System.Random rnd)
        {
            const int sides = 6;
            var ring = new Vector3[sides];
            float phase = (float)rnd.NextDouble() * Mathf.PI * 2f;
            for (int i = 0; i < sides; i++)
            {
                float a = phase + i * Mathf.PI * 2f / sides;
                float r = radius * (0.78f + (float)rnd.NextDouble() * 0.44f);
                ring[i] = topCenter + new Vector3(Mathf.Cos(a) * r, (float)rnd.NextDouble() * 0.015f, Mathf.Sin(a) * r);
            }
            Vector3 tip = topCenter + new Vector3(((float)rnd.NextDouble() - 0.5f) * radius * 0.35f, -length, ((float)rnd.NextDouble() - 0.5f) * radius * 0.35f);
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                Vector3 n = Vector3.Cross(tip - ring[i], ring[j] - ring[i]);
                Vector3 mid = (ring[i] + ring[j] + tip) / 3f - topCenter;
                Vector3 p0 = ring[i], p1 = tip, p2 = ring[j];
                if (Vector3.Dot(n, new Vector3(mid.x, 0f, mid.z)) < 0f) { p1 = ring[j]; p2 = tip; n = -n; }
                Vector3 un = n.sqrMagnitude > 1e-12f ? n.normalized : Vector3.down;
                float jit = 0.90f + (float)rnd.NextDouble() * 0.18f;
                int s = v.Count;
                v.Add(p0); v.Add(p1); v.Add(p2);
                nrm.Add(un); nrm.Add(un); nrm.Add(un);
                col.Add(topCol * jit); col.Add((p1 == tip ? tipCol : topCol) * jit); col.Add((p2 == tip ? tipCol : topCol) * jit);
                tri.Add(s); tri.Add(s + 1); tri.Add(s + 2);
            }
        }

        static void AddCrystalPrism(List<Vector3> v, List<Vector3> nrm, List<Color> col, List<int> tri,
            Vector3 root, Vector3 dir, float length, float radius, Color cBase, Color cTip)
        {
            const int sides = 5;
            Quaternion q = Quaternion.FromToRotation(Vector3.up, dir.normalized);
            var bRing = new Vector3[sides];
            var mRing = new Vector3[sides];
            Vector3 tip = root + dir.normalized * length;
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                Vector3 rad = q * new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
                bRing[i] = root - dir.normalized * 0.01f + rad;
                mRing[i] = root + dir.normalized * (length * 0.68f) + rad * 0.85f;
            }
            void Emit(Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                Vector3 mid = (a + b + c) / 3f - (root + dir.normalized * (length * 0.45f));
                if (Vector3.Dot(n, mid) < 0f) { (b, c) = (c, b); (cb, cc) = (cc, cb); n = -n; }
                Vector3 un = n.sqrMagnitude > 1e-12f ? n.normalized : Vector3.up;
                int s = v.Count;
                v.Add(a); v.Add(b); v.Add(c);
                nrm.Add(un); nrm.Add(un); nrm.Add(un);
                col.Add(ca); col.Add(cb); col.Add(cc);
                tri.Add(s); tri.Add(s + 1); tri.Add(s + 2);
            }
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                Color midC = Color.Lerp(cBase, cTip, 0.72f);
                Emit(bRing[i], mRing[i], mRing[j], cBase, midC, midC);
                Emit(bRing[i], mRing[j], bRing[j], cBase, midC, cBase);
                Emit(mRing[i], tip, mRing[j], midC, cTip, midC);
            }
        }

        /// <summary>搭设左后高山叠瀑、南侧悬崖出口百米飞瀑及右后古堡崖泉。</summary>
        public static void BuildWaterfalls(Transform board)
        {
            var old = board.Find("Waterfalls");
            if (old) Object.DestroyImmediate(old.gameObject);
            var root = new GameObject("Waterfalls").transform;
            root.SetParent(board, false);

            var wfMat = BoardBuilder.Mat("M_Waterfall", "WarTable/Waterfall", m =>
            {
                m.SetColor("_ShallowColor", new Color(0.32f, 0.90f, 0.86f, 0.90f));
                m.SetColor("_DeepColor", new Color(0.06f, 0.44f, 0.66f, 0.96f));
                m.SetColor("_FoamColor", new Color(0.96f, 0.99f, 1.0f, 1f));
                m.SetFloat("_Speed", 1.75f);
                m.SetVector("_StreakScale", new Vector4(12f, 3.0f, 0f, 0f));
                m.SetFloat("_Emissive", 0.08f);
            });

            var puff = LoadPuff();
            var mistMat = BoardBuilder.Mat("M_WaterfallMist", "WarTable/SoftParticle", m =>
            {
                m.SetTexture("_MainTex", puff);
                m.SetColor("_BaseColor", new Color(0.92f, 0.98f, 1.0f, 0.72f));
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            });

            float Y = BoardMap.Yard;
            // 1. 南崖河口悬空瀑布（收短至 0.15m 化入水雾，MR 平视不穿过沙盘垂到地板）
            float zOut = BoardMap.HalfZ - 0.4f;
            float xOut = BoardMap.RiverX(zOut);
            Vector3 pOut = new Vector3(xOut * Y, BoardMap.WaterLevel * Y, zOut * Y);
            Mesh mainFall = BuildCascadeMesh("Waterfall_Main", pOut, Vector3.forward, 0.080f, 0.096f, 0.048f, 0.15f);
            AddCascadeObj(root, "MainCliffWaterfall", mainFall, wfMat);
            AddSplashParticles(root, "MainCrestMist", pOut + new Vector3(0f, 0.004f, 0.016f), mistMat, 0.034f, 0.024f, 24);
            AddSplashParticles(root, "MainBottomMist", pOut + new Vector3(0f, -0.135f, 0.045f), mistMat, 0.058f, 0.042f, 34);

            // 2. 左后叠瀑高峰山泉瀑布（贴合 1.4× 新内敛山峰南崖，两级跌落入河源深潭）
            float rxSrc = BoardMap.RiverX(-42.5f);
            Vector3 pTop = new Vector3((BoardMap.WaterfallPeak.x - 1.5f) * Y, 0.132f, -48.5f * Y);
            Vector3 pMid = new Vector3((rxSrc + 1.6f) * Y, 0.062f, -45.5f * Y);
            Vector3 pPool = new Vector3(rxSrc * Y, BoardMap.WaterLevel * Y - 0.002f, -42.5f * Y);
            Mesh upFall = BuildSegmentFallMesh("Waterfall_PeakUpper", pTop, pMid, 0.032f, 0.044f);
            Mesh loFall = BuildSegmentFallMesh("Waterfall_PeakLower", pMid, pPool, 0.040f, 0.054f);
            AddCascadeObj(root, "PeakUpperWaterfall", upFall, wfMat);
            AddCascadeObj(root, "PeakLowerWaterfall", loFall, wfMat);
            AddSplashParticles(root, "PeakMidMist", pMid + Vector3.up * 0.004f, mistMat, 0.024f, 0.020f, 18);
            AddSplashParticles(root, "PeakPoolMist", pPool + Vector3.up * 0.004f, mistMat, 0.036f, 0.026f, 24);

            // 3. 右后古堡峭壁飞泉（外沿跌下悬崖，平衡左右视觉并收短至 0.14m）
            Vector3 pRightCliff = new Vector3(-BoardMap.HalfX * Y - 0.015f, BoardMap.Height(-BoardMap.HalfX + 0.5f, BoardMap.Knoll.y) * Y - 0.004f, BoardMap.Knoll.y * Y);
            Mesh rightFall = BuildCascadeMesh("Waterfall_RightSpring", pRightCliff, Vector3.left, 0.026f, 0.036f, 0.028f, 0.14f);
            AddCascadeObj(root, "RightSpringWaterfall", rightFall, wfMat);
            AddSplashParticles(root, "RightSpringMist", pRightCliff + new Vector3(-0.026f, -0.125f, 0f), mistMat, 0.028f, 0.024f, 20);
        }

        /// <summary>批处理入口：重建主场景紧凑型浮岛底壳与瀑布并保存场景。</summary>
        public static void RebuildIslandAndWaterfalls()
        {
            const string scenePath = "Assets/_WarTable/Scenes/Board.unity";
            EditorSceneManager.OpenScene(scenePath);
            var boardGo = GameObject.Find("Board");
            if (boardGo)
            {
                BuildIslandBase(boardGo.transform);
                BuildWaterfalls(boardGo.transform);
            }
            GameSetup.Setup();
            EditorSceneManager.SaveOpenScenes();
            AssetDatabase.SaveAssets();
            Debug.Log("[FloatingIslandBuilder] 已重建紧凑型浮岛与收短瀑布并保存 Board.unity");
        }

        static GameObject AddCascadeObj(Transform parent, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = SaveMesh(mesh, mesh.name);
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
            return go;
        }

        /// <summary>生成从高台平滑向外抛射并弧形坠入云海的悬崖瀑布曲面。</summary>
        static Mesh BuildCascadeMesh(string name, Vector3 lipCenter, Vector3 outDir, float topW, float botW, float reachOut, float dropY)
        {
            const int cols = 16, rows = 20;
            Vector3 fwd = new Vector3(outDir.x, 0f, outDir.z).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int r = 0; r <= rows; r++)
            {
                float v = r / (float)rows;
                // 前几步接近水平跃出崖口，然后呈平滑抛物线自由落体
                float horiz = reachOut * Mathf.Sin(v * Mathf.PI * 0.5f);
                float fall = dropY * (v * v * 0.85f + v * 0.15f);
                float halfW = Mathf.Lerp(topW, botW, v) * 0.5f;
                for (int c = 0; c <= cols; c++)
                {
                    float u = c / (float)cols;
                    float arch = Mathf.Sin(u * Mathf.PI) * 0.005f;
                    Vector3 p = lipCenter + fwd * (horiz + arch) - Vector3.up * fall + right * ((u - 0.5f) * 2f * halfW);
                    verts.Add(p);
                    uvs.Add(new Vector2(u, v));
                }
            }
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int a = r * (cols + 1) + c, b = a + 1, c0 = a + cols + 1, d = c0 + 1;
                    tris.Add(a); tris.Add(c0); tris.Add(b);
                    tris.Add(b); tris.Add(c0); tris.Add(d);
                }

            var m = new Mesh { name = name };
            m.SetVertices(verts); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        /// <summary>生成沿山坡倾斜跌落入潭的阶梯水帘。</summary>
        static Mesh BuildSegmentFallMesh(string name, Vector3 from, Vector3 to, float topW, float botW)
        {
            const int cols = 10, rows = 14;
            Vector3 delta = to - from;
            Vector3 fwd = new Vector3(delta.x, 0f, delta.z).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            for (int r = 0; r <= rows; r++)
            {
                float v = r / (float)rows;
                Vector3 center = Vector3.Lerp(from, to, v);
                // 略向外拱出呈重力水帘弧度
                center += Vector3.up * (Mathf.Sin(v * Mathf.PI) * 0.010f) + fwd * (Mathf.Sin(v * Mathf.PI) * 0.008f);
                float halfW = Mathf.Lerp(topW, botW, v) * 0.5f;
                for (int c = 0; c <= cols; c++)
                {
                    float u = c / (float)cols;
                    verts.Add(center + right * ((u - 0.5f) * 2f * halfW));
                    uvs.Add(new Vector2(u, v));
                }
            }
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int a = r * (cols + 1) + c, b = a + 1, c0 = a + cols + 1, d = c0 + 1;
                    tris.Add(a); tris.Add(c0); tris.Add(b);
                    tris.Add(b); tris.Add(c0); tris.Add(d);
                }

            var m = new Mesh { name = name };
            m.SetVertices(verts); m.SetUVs(0, uvs); m.SetTriangles(tris, 0);
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static void AddSplashParticles(Transform root, string name, Vector3 pos, Material mat, float spreadRadius, float size, int maxCount)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = pos;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.playOnAwake = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.004f, 0.016f);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.65f, size * 1.35f);
            main.startColor = new Color(0.95f, 0.99f, 1.0f, 0.68f);
            main.maxParticles = maxCount;
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = spreadRadius;
            var em = ps.emission;
            em.rateOverTime = maxCount * 0.7f;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.86f, 0.96f, 1.0f), 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.75f, 0.25f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Simulate(1.2f, true, true);
        }

        /// <summary>在 PreviewOnly 下创建晴空天穹、28 朵卡通漂浮云海与 5 座卫星生态小浮岛（绝不污染 MR 透视）。</summary>
        public static void BuildSkyAndClouds(Transform previewRoot)
        {
            var skyMat = BoardBuilder.Mat("M_CartoonSky", "WarTable/CartoonSky", m =>
            {
                m.SetColor("_ZenithColor", new Color(0.22f, 0.56f, 0.92f));
                m.SetColor("_MidColor", new Color(0.48f, 0.78f, 0.98f));
                m.SetColor("_HorizonColor", new Color(0.96f, 0.93f, 0.82f));
                m.SetColor("_LowerColor", new Color(0.62f, 0.78f, 0.94f));
                m.SetColor("_SunColor", new Color(1.0f, 0.95f, 0.78f));
                m.SetVector("_SunDir", new Vector4(0.76f, 0.50f, 0.42f, 0f));
            });

            var dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.DestroyImmediate(dome.GetComponent<Collider>());
            dome.name = "SkyDome";
            dome.transform.SetParent(previewRoot, false);
            dome.transform.localPosition = Vector3.zero;
            dome.transform.localScale = Vector3.one * 70f;
            var domeR = dome.GetComponent<MeshRenderer>();
            domeR.sharedMaterial = skyMat;
            domeR.shadowCastingMode = ShadowCastingMode.Off;
            domeR.receiveShadows = false;

            // 蓬松多层立体卡通云海材质 + 共享组合网格
            var cloudMat = BoardBuilder.Mat("M_CartoonCloud", "WarTable/MiniLit", m =>
            {
                m.SetTexture("_BaseMap", Texture2D.whiteTexture);
                m.SetFloat("_UseVertexColor", 1f);
                m.SetColor("_BaseColor", Color.white);
                m.SetColor("_ShadowColor", new Color(0.62f, 0.76f, 0.96f));
                m.SetColor("_RimColor", Color.white);
                m.SetFloat("_Gloss", 0.04f);
                m.SetFloat("_RimStrength", 0.35f);
                m.SetFloat("_Ambient", 0.78f);
                m.SetFloat("_ShadeSoft", 0.85f);
            });
            var cloudMesh = SaveMesh(BuildFluffyCloudMesh(), "CartoonCloud");
            var cloudsRoot = new GameObject("Clouds").transform;
            cloudsRoot.SetParent(previewRoot, false);

            var rnd = new System.Random(20261209);
            int cloudCount = 0;
            for (int k = 0; k < 44 && cloudCount < 28; k++)
            {
                float a = k * Mathf.PI * 2f / 28f + ((float)rnd.NextDouble() - 0.5f) * 0.25f;
                bool lowerBand = k < 18;
                float rad = lowerBand ? (1.15f + (float)rnd.NextDouble() * 1.85f) : (2.05f + (float)rnd.NextDouble() * 2.15f);
                float cx = Mathf.Cos(a) * rad;
                float cz = Mathf.Sin(a) * rad;
                float cy = lowerBand ? (-0.36f - (float)rnd.NextDouble() * 0.24f) : (-0.08f + (float)rnd.NextDouble() * 0.52f);
                // 避开玩家正前方（+Z 近侧上方）与主力截屏相机的视锥走廊
                if (cz > 0.56f && Mathf.Abs(cx) < 1.15f && cy > -0.28f) continue;

                var cgo = new GameObject($"Cloud_{cloudCount:00}");
                cgo.transform.SetParent(cloudsRoot, false);
                cgo.transform.localPosition = new Vector3(cx, cy, cz);
                cgo.transform.localRotation = Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f);
                float sc = lowerBand ? (0.34f + (float)rnd.NextDouble() * 0.26f) : (0.25f + (float)rnd.NextDouble() * 0.28f);
                cgo.transform.localScale = new Vector3(sc * (1.1f + (float)rnd.NextDouble() * 0.3f), sc * 0.85f, sc);
                cgo.AddComponent<MeshFilter>().sharedMesh = cloudMesh;
                var cr = cgo.AddComponent<MeshRenderer>();
                cr.sharedMaterial = cloudMat;
                cr.shadowCastingMode = ShadowCastingMode.Off;
                cr.receiveShadows = false;
                var bob = cgo.AddComponent<FloatingBob>();
                bob.amplitude = 0.008f + (float)rnd.NextDouble() * 0.010f;
                bob.frequency = 0.45f + (float)rnd.NextDouble() * 0.40f;
                bob.phase = (float)rnd.NextDouble() * 6.28f;
                cloudCount++;
            }

            // 特意在主悬空大瀑布落脚点下方安置 2 朵蓬松大云团，打造“百米飞瀑泻入云海仙境”
            float wfEndX = (BoardMap.RiverX(BoardMap.HalfZ - 0.4f) * BoardMap.Yard + 0.01f) * BoardMap.BoardScale;
            float wfEndZ = (BoardMap.HalfZ * BoardMap.Yard + 0.06f) * BoardMap.BoardScale;
            foreach (var wc in new[]
            {
                (dx:  0.00f, dy: -0.52f, dz: 0.02f, sc: 0.44f),
                (dx: -0.16f, dy: -0.56f, dz: 0.08f, sc: 0.36f),
            })
            {
                var cgo = new GameObject("Cloud_WaterfallBase");
                cgo.transform.SetParent(cloudsRoot, false);
                cgo.transform.localPosition = new Vector3(wfEndX + wc.dx, wc.dy, wfEndZ + wc.dz);
                cgo.transform.localRotation = Quaternion.Euler(0f, 35f, 0f);
                cgo.transform.localScale = new Vector3(wc.sc * 1.35f, wc.sc * 0.72f, wc.sc);
                cgo.AddComponent<MeshFilter>().sharedMesh = cloudMesh;
                var cr = cgo.AddComponent<MeshRenderer>();
                cr.sharedMaterial = cloudMat;
                cr.shadowCastingMode = ShadowCastingMode.Off;
                cr.receiveShadows = false;
                var bob = cgo.AddComponent<FloatingBob>();
                bob.amplitude = 0.006f; bob.frequency = 0.55f; bob.phase = 1.2f;
            }

            // 5 座精致多层岩阶卫星生态小浮岛环绕 1.4× 主岛空域（外推避免与主岛边缘穿插）
            var satRoot = new GameObject("SatelliteIslands").transform;
            satRoot.SetParent(previewRoot, false);
            var satRockMesh = SaveMesh(BuildMiniIslandMesh(), "SatelliteIslandMesh");
            var satMat = BoardBuilder.Mat("M_IslandRock", "WarTable/MiniLit");

            var satSpecs = new[]
            {
                (pos: new Vector3( 1.92f,  0.04f, -0.18f), sc: 0.15f, yaw:  25f, prop: "Tree_Oak_A", pYaw: 20f, pSc: 1.25f),
                (pos: new Vector3( 1.82f,  0.34f, -1.72f), sc: 0.20f, yaw: 110f, prop: "Tree_Pine_A", pYaw: 40f, pSc: 1.45f),
                (pos: new Vector3(-0.46f,  0.42f, -2.32f), sc: 0.22f, yaw: 195f, prop: "Ruined_Arch", pYaw: 15f, pSc: 1.35f),
                (pos: new Vector3(-1.82f,  0.32f, -1.62f), sc: 0.19f, yaw: 260f, prop: "Tree_Oak_A", pYaw: -30f, pSc: 1.30f),
                (pos: new Vector3(-1.84f,  0.04f,  0.14f), sc: 0.15f, yaw: -45f, prop: "Tree_Pine_A", pYaw: 75f, pSc: 1.25f),
            };
            for (int idx = 0; idx < satSpecs.Length; idx++)
            {
                var sp = satSpecs[idx];
                var sgo = new GameObject($"SatIsland_{idx}");
                sgo.transform.SetParent(satRoot, false);
                sgo.transform.localPosition = sp.pos;
                sgo.transform.localRotation = Quaternion.Euler(0f, sp.yaw, 0f);

                var rockObj = new GameObject("BaseRock");
                rockObj.transform.SetParent(sgo.transform, false);
                rockObj.transform.localScale = Vector3.one * sp.sc;
                rockObj.AddComponent<MeshFilter>().sharedMesh = satRockMesh;
                var sr = rockObj.AddComponent<MeshRenderer>();
                sr.sharedMaterial = satMat;
                sr.shadowCastingMode = ShadowCastingMode.On;
                sr.receiveShadows = true;

                // 小浮岛顶部装饰（树、断拱门或巨石）
                string propPath = $"{WTArt.PrefabDir}/{sp.prop}.prefab";
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>(propPath)
                      ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/Rock_A.prefab");
                if (pf)
                {
                    var pInst = (GameObject)PrefabUtility.InstantiatePrefab(pf, sgo.transform);
                    pInst.transform.localPosition = new Vector3(0f, sp.sc * 0.18f, 0f);
                    pInst.transform.localRotation = Quaternion.Euler(0f, sp.pYaw, 0f);
                    pInst.transform.localScale = Vector3.one * sp.pSc;
                }

                var bob = sgo.AddComponent<FloatingBob>();
                bob.amplitude = 0.012f;
                bob.frequency = 0.62f + idx * 0.08f;
                bob.phase = idx * 1.3f;
                bob.rotSpeed = 1.2f * (idx % 2 == 0 ? 1f : -1f);
            }
        }

        static Mesh BuildFluffyCloudMesh()
        {
            // 用 5 颗交叠压扁的卡通球体拼出厚涂云团，底部带淡蔚蓝影子渐变
            var spheres = new[]
            {
                (pos: new Vector3( 0.00f,  0.04f,  0.00f), rad: new Vector3(0.42f, 0.24f, 0.34f)),
                (pos: new Vector3(-0.34f, -0.02f,  0.05f), rad: new Vector3(0.30f, 0.18f, 0.26f)),
                (pos: new Vector3( 0.35f, -0.01f, -0.04f), rad: new Vector3(0.32f, 0.19f, 0.27f)),
                (pos: new Vector3(-0.14f,  0.14f, -0.10f), rad: new Vector3(0.28f, 0.20f, 0.25f)),
                (pos: new Vector3( 0.16f,  0.10f,  0.12f), rad: new Vector3(0.26f, 0.18f, 0.24f)),
            };
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var cols = new List<Color>();
            var tris = new List<int>();
            const int rings = 10, segs = 14;
            Color cTop = new Color(1.0f, 0.99f, 0.97f);
            Color cBot = new Color(0.76f, 0.87f, 0.99f);

            foreach (var sp in spheres)
            {
                int baseV = verts.Count;
                for (int r = 0; r <= rings; r++)
                {
                    float phi = Mathf.PI * r / rings;
                    for (int s = 0; s <= segs; s++)
                    {
                        float th = Mathf.PI * 2f * s / segs;
                        Vector3 unit = new Vector3(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th));
                        // 底部略微压平形成卡通云团平底感
                        float yFlatten = unit.y < 0f ? unit.y * 0.48f : unit.y;
                        Vector3 local = new Vector3(unit.x * sp.rad.x, yFlatten * sp.rad.y, unit.z * sp.rad.z) + sp.pos;
                        verts.Add(local);
                        norms.Add(unit.normalized);
                        cols.Add(Color.Lerp(cBot, cTop, Mathf.Clamp01(unit.y * 0.6f + 0.55f)));
                    }
                }
                for (int r = 0; r < rings; r++)
                    for (int s = 0; s < segs; s++)
                    {
                        int a = baseV + r * (segs + 1) + s, b = a + 1, c0 = a + segs + 1, d = c0 + 1;
                        tris.Add(a); tris.Add(b); tris.Add(c0);
                        tris.Add(b); tris.Add(d); tris.Add(c0);
                    }
            }
            var m = new Mesh { name = "CartoonCloud" };
            m.SetVertices(verts); m.SetNormals(norms); m.SetColors(cols); m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildMiniIslandMesh()
        {
            const int N = 16;
            var v = new List<Vector3>(); var nrm = new List<Vector3>(); var col = new List<Color>(); var tri = new List<int>();
            var rnd = new System.Random(77);
            var topR = new Vector3[N]; var lipR = new Vector3[N]; var midR = new Vector3[N]; var lowR = new Vector3[N];

            for (int i = 0; i < N; i++)
            {
                float a = i * Mathf.PI * 2f / N;
                float n = Mathf.Sin(a * 3f + 0.7f) * 0.14f + Mathf.Cos(a * 5f - 1.2f) * 0.08f;
                float rr = 0.82f + n + (float)rnd.NextDouble() * 0.16f;
                topR[i] = new Vector3(Mathf.Cos(a) * rr, 0.22f, Mathf.Sin(a) * rr);
                lipR[i] = new Vector3(Mathf.Cos(a) * (rr * 1.07f), 0.12f - (float)rnd.NextDouble() * 0.07f, Mathf.Sin(a) * (rr * 1.07f));
                midR[i] = new Vector3(Mathf.Cos(a) * (rr * 0.86f + n * 0.18f), -0.32f - (float)rnd.NextDouble() * 0.14f, Mathf.Sin(a) * (rr * 0.86f + n * 0.18f));
                lowR[i] = new Vector3(Mathf.Cos(a) * (rr * 0.36f), -0.82f - (float)rnd.NextDouble() * 0.16f, Mathf.Sin(a) * (rr * 0.36f));
            }
            Vector3 topCtr = new Vector3(0f, 0.26f, 0f);
            Vector3 tip = new Vector3(0.06f, -1.25f, -0.04f);

            void Emit(Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc, bool outwardCheck = true)
            {
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (outwardCheck)
                {
                    Vector3 mid = (a + b + c) / 3f;
                    if (Vector3.Dot(n, mid - new Vector3(0f, 0.05f, 0f)) < 0f) { (b, c) = (c, b); (cb, cc) = (cc, cb); n = -n; }
                }
                else if (n.y < 0f) { (b, c) = (c, b); (cb, cc) = (cc, cb); n = -n; }
                Vector3 un = n.sqrMagnitude > 1e-12f ? n.normalized : Vector3.up;
                int s = v.Count;
                v.Add(a); v.Add(b); v.Add(c); nrm.Add(un); nrm.Add(un); nrm.Add(un);
                col.Add(ca); col.Add(cb); col.Add(cc); tri.Add(s); tri.Add(s + 1); tri.Add(s + 2);
            }

            Color cg = new Color(0.40f, 0.50f, 0.22f);
            Color cgD = new Color(0.30f, 0.38f, 0.16f);
            Color cs = new Color(0.54f, 0.44f, 0.36f);
            Color cm = new Color(0.50f, 0.51f, 0.56f);
            Color cd = new Color(0.32f, 0.36f, 0.50f);
            for (int i = 0; i < N; i++)
            {
                int j = (i + 1) % N;
                float jit = 0.92f + (float)rnd.NextDouble() * 0.16f;
                Emit(topCtr, topR[j], topR[i], cg * 1.06f, cg, cg, false);
                Emit(topR[i], topR[j], lipR[j], cg * jit, cg * jit, cgD * jit);
                Emit(topR[i], lipR[j], lipR[i], cg * jit, cgD * jit, cgD * jit);
                Emit(lipR[i], lipR[j], midR[j], cs * jit, cs * jit, cm * jit);
                Emit(lipR[i], midR[j], midR[i], cs * jit, cm * jit, cm * jit);
                Emit(midR[i], midR[j], lowR[j], cm * jit, cm * jit, cd * jit);
                Emit(midR[i], lowR[j], lowR[i], cm * jit, cd * jit, cd * jit);
                Emit(lowR[i], lowR[j], tip, cd * jit, cd * jit, (cd * 0.80f) * jit);
            }

            // 偏心底部垂挂多棱小石笋，彻底打破单一正圆锥感
            AddSpire(v, nrm, col, tri, new Vector3( 0.28f, -0.35f,  0.14f), 0.28f, 0.88f, cm, cd, rnd);
            AddSpire(v, nrm, col, tri, new Vector3(-0.32f, -0.30f, -0.22f), 0.26f, 0.80f, cm, cd, rnd);
            AddSpire(v, nrm, col, tri, new Vector3(-0.08f, -0.38f,  0.30f), 0.24f, 0.72f, cm, cd, rnd);

            var m = new Mesh { name = "SatelliteIslandMesh" };
            m.SetVertices(v); m.SetNormals(nrm); m.SetColors(col); m.SetTriangles(tri, 0);
            m.RecalculateBounds();
            return m;
        }

        static Mesh SaveMesh(Mesh m, string name)
        {
            System.IO.Directory.CreateDirectory(MeshDir);
            string path = $"{MeshDir}/{name}.asset";
            if (AssetDatabase.LoadAssetAtPath<Mesh>(path)) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        static Texture2D LoadPuff()
        {
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(PuffPath);
            if (tex) return tex;
            var t = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float d = new Vector2(x - 31.5f, y - 31.5f).magnitude / 31.5f;
                    float a = Mathf.Clamp01(1f - d); a = a * a * (3f - 2f * a);
                    t.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            System.IO.Directory.CreateDirectory(MeshDir);
            System.IO.File.WriteAllBytes(PuffPath, t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(PuffPath);
            var imp = (TextureImporter)AssetImporter.GetAtPath(PuffPath);
            imp.alphaIsTransparency = true; imp.mipmapEnabled = true; imp.wrapMode = TextureWrapMode.Clamp;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(PuffPath);
        }
    }
}
