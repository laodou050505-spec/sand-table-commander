using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 立体攻城城防工程：世界尺度等比 UV 石砌城墙、四坡微翘暖陶砖尖顶箭塔、雉堞垛口、可砸碎双扇铁钉大城门、
    /// 2 条城内石阶斜坡与 4 架木质铁钩云梯。程序化网格全部持久化至 Generated/Siege/，确保场景保存重开不丢失。
    /// </summary>
    public static class SiegeWallBuilder
    {
        public const string Root = "SiegeFortress";
        const string SiegeMeshDir = "Assets/_WarTable/Art/Generated/Siege";

        [MenuItem("WarTable/工具/重建攻城城防")]
        public static GameObject BuildMenu()
        {
            var board = GameObject.Find(BoardBuilder.Root);
            if (!board) { Debug.LogError("[SiegeWallBuilder] 未找到 WarTable_Board"); return null; }
            var fort = Build(board.transform);
            var view = Object.FindAnyObjectByType<BattleView>();
            if (view) view.gateView = fort.GetComponentInChildren<SiegeGateView>(true);
            var look = board.GetComponentInChildren<EraLook>(true);
            if (look && look.siegeWalls != null)
            {
                var walls = new List<Renderer>();
                foreach (var r in look.siegeWalls) if (r) walls.Add(r);
                foreach (var r in fort.GetComponentsInChildren<MeshRenderer>(true))
                    if (r.sharedMaterial && r.sharedMaterial.shader.name == "WarTable/MiniLit") walls.Add(r);
                look.siegeWalls = walls.ToArray();
            }
            if (view) CampaignSceneryBuilder.Bind(view.gameObject);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(board.scene);
            return fort;
        }

        public static void RebuildCampaignFort()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity");
            if (!BuildMenu() || !UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene))
                throw new System.Exception("Could not save campaign fort");
        }

        [MenuItem("WarTable/美术/刷新攻城建筑材质")]
        public static void RefreshFinishes()
        {
            Material Load(string name) => AssetDatabase.LoadAssetAtPath<Material>($"Assets/_WarTable/Art/Materials/M_Siege{name}.mat");
            ApplyFinishes(Load("Stone"), Load("Roof"), Load("Wood"));
        }

        static void ApplyFinishes(Material wall, Material roof, Material wood)
        {
            var detail = BoardBuilder.Tex("Grim/grim_stone_detail");
            wall.EnableKeyword("_SIEGE_STONE");
            wall.SetTexture("_DetailMap", detail);
            roof.EnableKeyword("_SIEGE_ROOF");
            roof.SetTexture("_BaseMap", detail);
            roof.SetTextureScale("_BaseMap", Vector2.one);
            roof.SetColor("_BaseColor", new Color(.54f,.37f,.275f));
            roof.SetFloat("_Gloss", .105f);
            wood.EnableKeyword("_SIEGE_WOOD");
            wood.SetColor("_BaseColor", new Color(.94f,.805f,.67f));
            foreach (var mat in new[] { wall, roof, wood })
            {
                EditorUtility.SetDirty(mat);
                AssetDatabase.SaveAssetIfDirty(mat);
            }
        }

        public static GameObject Build(Transform board)
        {
            var old = board.Find(Root);
            if (old) Object.DestroyImmediate(old.gameObject);

            var root = new GameObject(Root);
            root.transform.SetParent(board, false);

            root.SetActive(BoardMap.SiegeEnabled);

            System.IO.Directory.CreateDirectory(SiegeMeshDir);
            var meshCache = new Dictionary<string, Mesh>();

            const float Y = BoardMap.Yard;
            float wz = BoardMap.WallZ;
            float hl = BoardMap.WallHalfLength;
            float wt = BoardMap.WallThick;
            float baseY = BoardMap.WallBaseY;
            float topY = BoardMap.WallTopY;
            float gw = BoardMap.GateHalfWidth;
            float deepFootY = 0.25f;

            // 世界等比贴图材质（严格匹配 WarTable/MiniLit：_BaseMap + _ShadowColor；UV 已按码数生成，Scale=1）
            var stoneWallMat = BoardBuilder.Mat("M_SiegeStone", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("Grim/grim_castle_wall");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.97f, 0.95f, 0.92f));
                m.SetColor("_ShadowColor", new Color(0.32f, 0.36f, 0.50f));
                m.SetFloat("_RimStrength", 0.26f);
                m.SetFloat("_Gloss", 0.12f);
            });
            var deckMat = BoardBuilder.Mat("M_SiegeDeck", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("Grim/grim_dressed_stone");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.92f, 0.88f, 0.80f));
                m.SetColor("_ShadowColor", new Color(0.35f, 0.37f, 0.48f));
                m.SetFloat("_Gloss", 0.14f);
            });
            var trimMat = BoardBuilder.Mat("M_SiegeTrim", "WarTable/MiniLit", m =>
            {
                m.SetTexture("_BaseMap", BoardBuilder.Tex("Grim/grim_dressed_stone"));
                m.SetColor("_BaseColor", new Color(0.76f, 0.74f, 0.70f));
                m.SetColor("_ShadowColor", new Color(0.26f, 0.28f, 0.40f));
                m.SetFloat("_Gloss", 0.12f);
            });
            var roofMat = BoardBuilder.Mat("M_SiegeRoof", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("Grim/grim_dressed_stone");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", new Vector2(1.4f, 1.4f)); }
                m.SetColor("_BaseColor", new Color(0.52f, 0.43f, 0.39f));
                m.SetColor("_ShadowColor", new Color(0.24f, 0.09f, 0.16f));
                m.SetFloat("_RimStrength", 0.24f);
                m.SetFloat("_Gloss", 0.20f);
            });
            var woodMat = BoardBuilder.Mat("M_SiegeWood", "WarTable/MiniLit", m =>
            {
                m.SetTexture("_BaseMap", BoardBuilder.Tex("walnut_wood"));
                m.SetColor("_BaseColor", new Color(0.69f, 0.53f, 0.38f));
                m.SetColor("_ShadowColor", new Color(0.20f, 0.12f, 0.10f));
                m.SetFloat("_Gloss", 0.18f);
            });
            var ironMat = BoardBuilder.Mat("M_SiegeIron", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.22f, 0.24f, 0.30f));
                m.SetColor("_ShadowColor", new Color(0.11f, 0.13f, 0.20f));
                m.SetFloat("_Gloss", 0.42f);
            });
            var darkVoidMat = BoardBuilder.Mat("M_SiegeArrowSlit", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.08f, 0.07f, 0.09f));
                m.SetColor("_ShadowColor", new Color(0.04f, 0.04f, 0.06f));
                m.SetFloat("_Gloss", 0.05f);
            });
            var brassMat = BoardBuilder.Mat("M_SiegeBrass", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.86f, 0.66f, 0.22f));
                m.SetFloat("_Gloss", 0.55f);
            });
            var clanClothMat = BoardBuilder.Mat("M_SiegeBanner", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.56f, 0.12f, 0.12f));
                m.SetColor("_ShadowColor", new Color(0.22f, 0.07f, 0.12f));
                m.SetFloat("_Gloss", 0.10f);
            });

            foreach (var m in new[] { stoneWallMat, deckMat, trimMat })
            {
                var id = m == stoneWallMat ? "grim_castle_wall_n" : "grim_dressed_stone_n";
                m.SetTexture("_BumpMap", BoardBuilder.Tex("Grim/" + id));
                m.SetFloat("_BumpScale", 0.92f);
                m.EnableKeyword("_NORMALMAP");
                EditorUtility.SetDirty(m);
            }

            ApplyFinishes(stoneWallMat, roofMat, woodMat);

            Mesh WorldBox(string key, Vector3 sizeYards, float yardsPerTile = 3.8f)
            {
                if (meshCache.TryGetValue(key, out var cached)) return cached;
                var m = CreateWorldUVBox(sizeYards, yardsPerTile, Y);
                m.RecalculateTangents();
                SaveAssetMesh(m, key);
                meshCache[key] = m;
                return m;
            }

            Mesh RoofMesh(string key, float w, float d, float h)
            {
                if (meshCache.TryGetValue(key, out var cached)) return cached;
                var m = CreatePagodaRoofMesh(w, d, h, Y);
                SaveAssetMesh(m, key);
                meshCache[key] = m;
                return m;
            }

            Mesh BannerMesh(string key, float w, float h, float t)
            {
                if (meshCache.TryGetValue(key, out var cached)) return cached;
                var m = CreateSwallowtailBannerMesh(w, h, t, Y);
                SaveAssetMesh(m, key);
                meshCache[key] = m;
                return m;
            }

            // 1) 左右两段主石墙主体 + 厚实底座台脚 + 顶部等比石板走道
            float segLen = hl - gw;
            float segCenter = gw + segLen * 0.5f;
            float wallSpanH = topY - deepFootY;
            var mainWallMesh = WorldBox("Siege_WallSeg", new Vector3(segLen, wallSpanH, wt));
            var mainPlinthMesh = WorldBox("Siege_WallPlinth", new Vector3(segLen + 0.3f, 2.2f, wt + 0.7f));
            var mainWalkMesh = WorldBox("Siege_WallWalkway", new Vector3(segLen, 0.24f, wt + 0.18f), 4.6f);
            foreach (float side in new[] { -1f, 1f })
            {
                float cx = side * segCenter;
                MeshPart(root.transform, $"WallSeg_{(side < 0 ? "L" : "R")}", mainWallMesh, stoneWallMat,
                    new Vector3(cx, deepFootY + wallSpanH * 0.5f, wz) * Y);
                MeshPart(root.transform, "WallPlinth", mainPlinthMesh, trimMat,
                    new Vector3(cx, deepFootY + 1.0f, wz) * Y);
                MeshPart(root.transform, "WallWalkway", mainWalkMesh, deckMat,
                    new Vector3(cx, topY - 0.12f, wz) * Y);
            }

            // 2) 中央城门上廊桥横梁、石板通路、两侧石柱与 5 块微弧深色拱心石装饰
            float archBottom = baseY + 4.3f;
            float archH = topY - archBottom;
            MeshPart(root.transform, "GateArchLintel", WorldBox("Siege_GateLintel", new Vector3(gw * 2f + 0.4f, archH, wt)),
                stoneWallMat, new Vector3(0f, archBottom + archH * 0.5f, wz) * Y);
            MeshPart(root.transform, "GateArchWalkway", WorldBox("Siege_GateWalkway", new Vector3(gw * 2f + 0.4f, 0.24f, wt + 0.18f), 4.6f),
                deckMat, new Vector3(0f, topY - 0.12f, wz) * Y);

            var gatePillarMesh = WorldBox("Siege_GatePillar", new Vector3(0.85f, wallSpanH + 0.15f, wt + 0.55f));
            foreach (float s in new[] { -1f, 1f })
                MeshPart(root.transform, $"GatePillar_{(s < 0 ? "L" : "R")}", gatePillarMesh, trimMat,
                    new Vector3(s * (gw + 0.35f), deepFootY + wallSpanH * 0.5f, wz) * Y);

            float gateFrontZ = wz + wt * 0.5f + 0.16f;
            var keystoneMesh = WorldBox("Siege_Keystone", new Vector3(0.95f, 0.72f, 0.38f));
            for (int k = -2; k <= 2; k++)
            {
                float kx = k * 1.45f;
                float arcY = archBottom + 0.12f + (1f - (k * k) / 6f) * 0.42f;
                MeshPart(root.transform, $"GateKeystone_{k + 2}", keystoneMesh, k == 0 ? ironMat : trimMat,
                    new Vector3(kx, arcY, gateFrontZ) * Y, Quaternion.Euler(0f, 0f, -k * 6f));
            }
            // 城门额头双角部落饰板（突出重木门雄关辨识度）
            Part(root.transform, "GateEmblemDisc", PrimitiveType.Cylinder, brassMat,
                new Vector3(0f, archBottom + 0.95f, gateFrontZ + 0.12f) * Y,
                new Vector3(0.95f, 0.10f, 0.95f) * Y, Quaternion.Euler(90f, 0f, 0f));

            // 3) 城头南缘一排欧美卡通雉堞垛口（等比石砖材质，自动让出云梯顶部 4 个登城缺口）
            bool NearLadderOrTower(float x)
            {
                if (Mathf.Abs(Mathf.Abs(x) - 6.2f) < 1.95f) return true;
                if (Mathf.Abs(Mathf.Abs(x) - 25.5f) < 2.2f) return true;
                foreach (var lx in BoardMap.LadderXs)
                    if (Mathf.Abs(x - lx) < 1.05f) return true;
                return false;
            }
            var merlonRoot = new GameObject("Battlements").transform;
            merlonRoot.SetParent(root.transform, false);
            float southEdgeZ = wz + wt * 0.5f - 0.32f;
            float northEdgeZ = wz - wt * 0.5f + 0.24f;
            var parapetSideMesh = WorldBox("Siege_ParapetSide", new Vector3(17.5f, 0.44f, 0.62f));
            var parapetMidMesh = WorldBox("Siege_ParapetMid", new Vector3(gw * 2f - 0.5f, 0.48f, 0.62f));
            MeshPart(merlonRoot, "ParapetBaseL", parapetSideMesh, trimMat, new Vector3(-14.8f, topY + 0.22f, southEdgeZ) * Y);
            MeshPart(merlonRoot, "ParapetBaseR", parapetSideMesh, trimMat, new Vector3(14.8f, topY + 0.22f, southEdgeZ) * Y);
            MeshPart(merlonRoot, "ParapetCenter", parapetMidMesh, trimMat, new Vector3(0f, topY + 0.24f, southEdgeZ) * Y);

            var merlonMesh = WorldBox("Siege_Merlon", new Vector3(1.12f, 0.96f, 0.66f));
            var merlonCapMesh = WorldBox("Siege_MerlonCap", new Vector3(1.26f, 0.18f, 0.78f));
            for (float mx = -hl + 1.0f; mx <= hl - 1.0f; mx += 1.95f)
            {
                if (NearLadderOrTower(mx)) continue;
                MeshPart(merlonRoot, "Merlon", merlonMesh, stoneWallMat, new Vector3(mx, topY + 0.78f, southEdgeZ) * Y);
                MeshPart(merlonRoot, "MerlonCap", merlonCapMesh, trimMat, new Vector3(mx, topY + 1.32f, southEdgeZ) * Y);
            }
            var innerRimAMesh = WorldBox("Siege_InnerRimA", new Vector3(5.6f, 0.44f, 0.46f));
            var innerRimBMesh = WorldBox("Siege_InnerRimB", new Vector3(6.8f, 0.44f, 0.46f));
            foreach (float side in new[] { -1f, 1f })
            {
                MeshPart(merlonRoot, "InnerRimA", innerRimAMesh, trimMat, new Vector3(side * 9.0f, topY + 0.22f, northEdgeZ) * Y);
                MeshPart(merlonRoot, "InnerRimB", innerRimBMesh, trimMat, new Vector3(side * 19.6f, topY + 0.22f, northEdgeZ) * Y);
            }

            // 4) 四座中世纪四坡翘檐尖顶箭塔（世界等比石砖 UV + 真四坡微翘屋顶 + 挑梁 + 箭窗 + 燕尾战旗）
            var gBodyMesh = WorldBox("Siege_GTowerBody", new Vector3(3.8f, 10.6f - deepFootY, 5.6f));
            var gPlinthMesh = WorldBox("Siege_GTowerPlinth", new Vector3(4.45f, 2.4f, 6.25f));
            var gBelfryMesh = WorldBox("Siege_GTowerBelfry", new Vector3(4.7f, 1.05f, 6.5f));
            var gRoofMesh = RoofMesh("Siege_GTowerRoof", 5.8f, 7.6f, 3.3f);

            var wBodyMesh = WorldBox("Siege_WTowerBody", new Vector3(4.3f, 10.6f - deepFootY, 6.0f));
            var wPlinthMesh = WorldBox("Siege_WTowerPlinth", new Vector3(4.95f, 2.4f, 6.65f));
            var wBelfryMesh = WorldBox("Siege_WTowerBelfry", new Vector3(5.2f, 1.05f, 6.9f));
            var wRoofMesh = RoofMesh("Siege_WTowerRoof", 6.4f, 8.1f, 3.7f);

            var bannerMesh = BannerMesh("Siege_Banner", 1.25f, 2.85f, 0.12f);

            BuildTower(root.transform, "Tower_GateL", -6.2f, wz, deepFootY, 3.8f, 5.6f, 14.3f,
                gBodyMesh, gPlinthMesh, gBelfryMesh, gRoofMesh, bannerMesh,
                stoneWallMat, trimMat, woodMat, roofMat, clanClothMat, brassMat, darkVoidMat, Y);
            BuildTower(root.transform, "Tower_GateR", 6.2f, wz, deepFootY, 3.8f, 5.6f, 14.3f,
                gBodyMesh, gPlinthMesh, gBelfryMesh, gRoofMesh, bannerMesh,
                stoneWallMat, trimMat, woodMat, roofMat, clanClothMat, brassMat, darkVoidMat, Y);
            BuildTower(root.transform, "Tower_WingL", -25.5f, wz, deepFootY, 4.3f, 6.0f, 14.7f,
                wBodyMesh, wPlinthMesh, wBelfryMesh, wRoofMesh, bannerMesh,
                stoneWallMat, trimMat, woodMat, roofMat, clanClothMat, brassMat, darkVoidMat, Y);
            BuildTower(root.transform, "Tower_WingR", 25.5f, wz, deepFootY, 4.3f, 6.0f, 14.7f,
                wBodyMesh, wPlinthMesh, wBelfryMesh, wRoofMesh, bannerMesh,
                stoneWallMat, trimMat, woodMat, roofMat, clanClothMat, brassMat, darkVoidMat, Y);

            // 5) 中央可砸毁双扇铁钉重木大城门（挂载 SiegeGateView + 碎木废墟 + 3D 血条）
            BuildMainGate(root.transform, wz + wt * 0.5f - 0.35f, baseY, archBottom, gw, woodMat, ironMat, brassMat, Y);

            // 6) 两条城内登城石阶斜坡（x = ±14.0, z ∈ [-21.5, -13.0]）
            foreach (float rx in BoardMap.RampXs)
                BuildRamp(root.transform, rx, wz - wt * 0.5f, baseY, topY, BoardMap.RampLen, BoardMap.RampHalfWidth, stoneWallMat, deckMat, trimMat, Y);

            // 7) 四架城外攻城木质铁钩云梯（x = ±18.5, ±9.5）
            float wallSouthFaceZ = wz + wt * 0.5f;
            foreach (float lx in BoardMap.LadderXs)
                BuildLadder(root.transform, lx, wallSouthFaceZ, baseY, topY, woodMat, ironMat, Y);

            // 8) 城门两侧青铜石雕烽火盆底座
            foreach (float side in new[] { -1f, 1f })
            {
                float bx = side * 5.0f, bz = wallSouthFaceZ + 0.9f;
                var braz = new GameObject($"GateBrazier_{(side < 0 ? "L" : "R")}").transform;
                braz.SetParent(root.transform, false);
                braz.localPosition = new Vector3(bx, baseY, bz) * Y;
                Part(braz, "Pedestal", PrimitiveType.Cylinder, trimMat,
                    new Vector3(0f, 0.55f, 0f) * Y, new Vector3(0.9f, 0.55f, 0.9f) * Y);
                Part(braz, "Bowl", PrimitiveType.Cylinder, ironMat,
                    new Vector3(0f, 1.15f, 0f) * Y, new Vector3(1.15f, 0.28f, 1.15f) * Y);
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[SiegeWallBuilder] 50 码攻城要塞（等比石砖+翘檐尖顶4箭塔+可破城门+2石阶+4云梯，网格已持久化）已重建");
            return root;
        }

        static void BuildTower(Transform parent, string name, float x, float z, float footY,
            float w, float d, float peakH,
            Mesh bodyMesh, Mesh plinthMesh, Mesh belfryMesh, Mesh roofMesh, Mesh bannerMesh,
            Material stone, Material trim, Material wood, Material roof, Material cloth, Material brass, Material darkVoid, float Y)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            float bodyTop = 10.6f;
            float bodyH = bodyTop - footY;

            // 塔身与基座（等比石砖 UV，零拉伸）
            MeshPart(t, "Body", bodyMesh, stone, new Vector3(x, footY + bodyH * 0.5f, z) * Y);
            MeshPart(t, "Plinth", plinthMesh, trim, new Vector3(x, footY + 1.2f, z) * Y);
            MeshPart(t, "TimberBelfry", belfryMesh, wood, new Vector3(x, bodyTop + 0.52f, z) * Y);

            // 挑檐木支撑斜托（前后左右各两根）
            foreach (float sx in new[] { -0.95f, 0.95f })
            {
                Part(t, "CorbelS", PrimitiveType.Cube, wood,
                    new Vector3(x + sx, bodyTop - 0.15f, z + d * 0.5f + 0.18f) * Y,
                    new Vector3(0.28f, 0.72f, 0.45f) * Y, Quaternion.Euler(-28f, 0f, 0f));
                Part(t, "CorbelN", PrimitiveType.Cube, wood,
                    new Vector3(x + sx, bodyTop - 0.15f, z - d * 0.5f - 0.18f) * Y,
                    new Vector3(0.28f, 0.72f, 0.45f) * Y, Quaternion.Euler(28f, 0f, 0f));
            }

            // 真正中世纪四坡翘檐尖顶 Mesh
            MeshPart(t, "PagodaRoof", roofMesh, roof, new Vector3(x, bodyTop + 1.04f, z) * Y);

            // 塔楼正面石砌凹箭窗（高层与中层）
            Part(t, "ArrowSlitHigh", PrimitiveType.Cube, darkVoid,
                new Vector3(x, bodyTop - 1.45f, z + d * 0.5f + 0.03f) * Y, new Vector3(0.32f, 1.35f, 0.12f) * Y);
            Part(t, "ArrowSlitSill", PrimitiveType.Cube, trim,
                new Vector3(x, bodyTop - 2.15f, z + d * 0.5f + 0.08f) * Y, new Vector3(0.56f, 0.18f, 0.20f) * Y);

            // 塔顶金色风向杆与小燕尾旗
            Part(t, "FinialBase", PrimitiveType.Sphere, brass,
                new Vector3(x, peakH + 0.10f, z) * Y, Vector3.one * (0.38f * Y));
            Part(t, "FinialPole", PrimitiveType.Cylinder, brass,
                new Vector3(x, peakH + 0.95f, z) * Y, new Vector3(0.11f, 0.95f, 0.11f) * Y);
            Part(t, "Pennant", PrimitiveType.Cube, cloth,
                new Vector3(x + 0.55f, peakH + 1.55f, z) * Y, new Vector3(1.1f, 0.42f, 0.08f) * Y);

            // 正面悬挂沉稳燕尾战旗 + 顶部金色横挂杆
            float banZ = z + d * 0.5f + 0.11f;
            float banTopY = 7.75f;
            Part(t, "BannerRod", PrimitiveType.Cylinder, brass,
                new Vector3(x, banTopY, banZ) * Y, new Vector3(0.14f, 0.82f, 0.14f) * Y, Quaternion.Euler(0f, 0f, 90f));
            Part(t, "BannerTrimTop", PrimitiveType.Cube, brass,
                new Vector3(x, banTopY - 0.12f, banZ) * Y, new Vector3(1.30f, 0.12f, 0.14f) * Y);
            MeshPart(t, "FrontTapestry", bannerMesh, cloth, new Vector3(x, banTopY - 1.52f, banZ) * Y);
        }

        // ── 网格资产生成与持久化 ────────────────────────────────────────────

        static void SaveAssetMesh(Mesh m, string name)
        {
            string path = $"{SiegeMeshDir}/{name}.asset";
            if (System.IO.File.Exists(path)) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
        }

        /// <summary>生成严格按世界码数比例计算 UV 且外法线经几何自检的 24 顶点盒体网格。</summary>
        static Mesh CreateWorldUVBox(Vector3 sizeYards, float yardsPerTile, float Y)
        {
            float hx = sizeYards.x * 0.5f * Y;
            float hy = sizeYards.y * 0.5f * Y;
            float hz = sizeYards.z * 0.5f * Y;
            float ux = Mathf.Max(0.25f, sizeYards.x / yardsPerTile);
            float uy = Mathf.Max(0.25f, sizeYards.y / yardsPerTile);
            float uz = Mathf.Max(0.25f, sizeYards.z / yardsPerTile);

            var verts = new List<Vector3>(24);
            var norms = new List<Vector3>(24);
            var uvs = new List<Vector2>(24);
            var tris = new List<int>(36);

            // +Z 前面 (BL, TL, TR, BR viewed from +Z)
            AddQuad(verts, norms, uvs, tris,
                new Vector3(+hx, -hy, +hz), new Vector3(+hx, +hy, +hz), new Vector3(-hx, +hy, +hz), new Vector3(-hx, -hy, +hz),
                Vector3.forward, ux, uy);
            // -Z 背面
            AddQuad(verts, norms, uvs, tris,
                new Vector3(-hx, -hy, -hz), new Vector3(-hx, +hy, -hz), new Vector3(+hx, +hy, -hz), new Vector3(+hx, -hy, -hz),
                Vector3.back, ux, uy);
            // +X 右面
            AddQuad(verts, norms, uvs, tris,
                new Vector3(+hx, -hy, -hz), new Vector3(+hx, +hy, -hz), new Vector3(+hx, +hy, +hz), new Vector3(+hx, -hy, +hz),
                Vector3.right, uz, uy);
            // -X 左面
            AddQuad(verts, norms, uvs, tris,
                new Vector3(-hx, -hy, +hz), new Vector3(-hx, +hy, +hz), new Vector3(-hx, +hy, -hz), new Vector3(-hx, -hy, -hz),
                Vector3.left, uz, uy);
            // +Y 顶面
            AddQuad(verts, norms, uvs, tris,
                new Vector3(-hx, +hy, -hz), new Vector3(-hx, +hy, +hz), new Vector3(+hx, +hy, +hz), new Vector3(+hx, +hy, -hz),
                Vector3.up, ux, uz);
            // -Y 底面
            AddQuad(verts, norms, uvs, tris,
                new Vector3(-hx, -hy, +hz), new Vector3(-hx, -hy, -hz), new Vector3(+hx, -hy, -hz), new Vector3(+hx, -hy, +hz),
                Vector3.down, ux, uz);

            var mesh = new Mesh { name = "WorldUVBox" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>生成真正中世纪两段折坡微翘四坡尖顶网格（底部宽挑檐 + 挺拔上尖脊 + 底盖密封）。</summary>
        static Mesh CreatePagodaRoofMesh(float baseW, float baseD, float height, float Y)
        {
            float bw = baseW * 0.5f * Y, bd = baseD * 0.5f * Y;
            float mw = bw * 0.58f, md = bd * 0.58f;
            float tw = bw * 0.14f, td = bd * 0.14f;
            float y0 = 0f, yMid = height * 0.36f * Y, yTop = height * Y;

            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            Vector3[] r0 = { new(-bw, y0, +bd), new(+bw, y0, +bd), new(+bw, y0, -bd), new(-bw, y0, -bd) };
            Vector3[] r1 = { new(-mw, yMid, +md), new(+mw, yMid, +md), new(+mw, yMid, -md), new(-mw, yMid, -md) };
            Vector3[] r2 = { new(-tw, yTop, +td), new(+tw, yTop, +td), new(+tw, yTop, -td), new(-tw, yTop, -td) };
            Vector3[] outDir = { Vector3.forward, Vector3.right, Vector3.back, Vector3.left };

            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                Vector3 nLow = (outDir[i] * 0.72f + Vector3.up * 0.70f).normalized;
                AddQuad(verts, norms, uvs, tris, r0[j], r1[j], r1[i], r0[i], nLow, 2.2f, 0.9f);
                Vector3 nHigh = (outDir[i] * 0.85f + Vector3.up * 0.52f).normalized;
                AddQuad(verts, norms, uvs, tris, r1[j], r2[j], r2[i], r1[i], nHigh, 1.5f, 1.4f);
            }
            // 顶部小方封盖与底面挑檐封底
            AddQuad(verts, norms, uvs, tris, r2[3], r2[0], r2[1], r2[2], Vector3.up, 0.5f, 0.5f);
            AddQuad(verts, norms, uvs, tris, r0[0], r0[3], r0[2], r0[1], Vector3.down, 2.0f, 2.0f);

            var mesh = new Mesh { name = "PagodaRoof" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>生成下缘带 V 形三角燕尾的塔身战旗悬挂网格。</summary>
        static Mesh CreateSwallowtailBannerMesh(float w, float h, float t, float Y)
        {
            float hw = w * 0.5f * Y, hh = h * 0.5f * Y, ht = t * 0.5f * Y;
            float notchY = -hh + w * 0.42f * Y;
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            // 正反两面主体上矩形 + 左右两条尖尾三角（简捷双三角形拼接六边形燕尾板）
            foreach (float zSign in new[] { 1f, -1f })
            {
                Vector3 n = new Vector3(0f, 0f, zSign);
                float z = zSign * ht;
                // 上矩形 [notchY .. +hh]
                AddQuad(verts, norms, uvs, tris,
                    new Vector3(+hw, notchY, z), new Vector3(+hw, +hh, z), new Vector3(-hw, +hh, z), new Vector3(-hw, notchY, z),
                    n, 1f, 0.7f);
                // 左燕尾尖 (-hw,-hh) -> (-hw,notchY) -> (0,notchY)
                AddTri(verts, norms, uvs, tris, new Vector3(-hw, -hh, z), new Vector3(-hw, notchY, z), new Vector3(0f, notchY, z), n);
                // 右燕尾尖 (0,notchY) -> (+hw,notchY) -> (+hw,-hh)
                AddTri(verts, norms, uvs, tris, new Vector3(0f, notchY, z), new Vector3(+hw, notchY, z), new Vector3(+hw, -hh, z), n);
            }
            // 左右外侧薄边封厚
            AddQuad(verts, norms, uvs, tris,
                new Vector3(-hw, -hh, +ht), new Vector3(-hw, +hh, +ht), new Vector3(-hw, +hh, -ht), new Vector3(-hw, -hh, -ht),
                Vector3.left, 0.1f, 1f);
            AddQuad(verts, norms, uvs, tris,
                new Vector3(+hw, -hh, -ht), new Vector3(+hw, +hh, -ht), new Vector3(+hw, +hh, +ht), new Vector3(+hw, -hh, +ht),
                Vector3.right, 0.1f, 1f);

            var mesh = new Mesh { name = "SwallowtailBanner" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static void AddQuad(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris,
            Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Vector3 n, float uScale, float vScale)
        {
            // 利用左手系几何叉积验证绕序：Cross(v1-v0, v2-v0) 必须与法线 n 同向，否则自动反转确保正面朝外
            Vector3 geo = Vector3.Cross(v1 - v0, v2 - v0);
            int idx = verts.Count;
            verts.Add(v0); verts.Add(v1); verts.Add(v2); verts.Add(v3);
            for (int k = 0; k < 4; k++) norms.Add(n);
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(0f, vScale));
            uvs.Add(new Vector2(uScale, vScale));
            uvs.Add(new Vector2(uScale, 0f));
            if (Vector3.Dot(geo, n) >= 0f)
            {
                tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
                tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
            }
            else
            {
                tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
                tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2);
            }
        }

        static void AddTri(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris,
            Vector3 v0, Vector3 v1, Vector3 v2, Vector3 n)
        {
            Vector3 geo = Vector3.Cross(v1 - v0, v2 - v0);
            int idx = verts.Count;
            verts.Add(v0); verts.Add(v1); verts.Add(v2);
            for (int k = 0; k < 3; k++) norms.Add(n);
            uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0f, 0.3f)); uvs.Add(new Vector2(0.5f, 0.3f));
            if (Vector3.Dot(geo, n) >= 0f)
            { tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2); }
            else
            { tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1); }
        }

        static GameObject MeshPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Quaternion? localRot = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            if (localRot.HasValue) go.transform.localRotation = localRot.Value;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.On;
            r.receiveShadows = true;
            return go;
        }

        // ── 大城门、石阶斜坡、攻城云梯 ───────────────────────────────────────

        static void BuildMainGate(Transform parent, float gateZ, float baseY, float archTopY, float gw,
            Material wood, Material iron, Material brass, float Y)
        {
            var gateRoot = new GameObject("MainGate").transform;
            gateRoot.SetParent(parent, false);
            var gv = gateRoot.gameObject.AddComponent<SiegeGateView>();

            float doorH = archTopY - baseY + 0.1f;
            float doorW = gw;
            float doorThick = 0.45f;

            var intact = new GameObject("IntactGroup");
            intact.transform.SetParent(gateRoot, false);
            gv.intactGroup = intact;

            Transform BuildLeaf(string leafName, float hingeX, float leafSign)
            {
                var hinge = new GameObject(leafName).transform;
                hinge.SetParent(intact.transform, false);
                hinge.localPosition = new Vector3(hingeX, baseY, gateZ) * Y;
                float midX = -leafSign * doorW * 0.5f;
                Part(hinge, "WoodPanel", PrimitiveType.Cube, wood,
                    new Vector3(midX, doorH * 0.5f, 0f) * Y, new Vector3(doorW - 0.1f, doorH, doorThick) * Y);
                foreach (float ry in new[] { 0.85f, 2.15f, 3.45f })
                {
                    Part(hinge, "IronBand", PrimitiveType.Cube, iron,
                        new Vector3(midX, ry, 0f) * Y, new Vector3(doorW - 0.14f, 0.24f, doorThick + 0.08f) * Y);
                    for (int k = 1; k <= 3; k++)
                    {
                        float bx = -leafSign * (doorW * k * 0.25f);
                        Part(hinge, "Rivet", PrimitiveType.Sphere, brass,
                            new Vector3(bx, ry, doorThick * 0.5f + 0.05f) * Y, Vector3.one * (0.20f * Y));
                    }
                }
                Part(hinge, "Ring", PrimitiveType.Cylinder, brass,
                    new Vector3(-leafSign * (doorW - 0.85f), 1.9f, doorThick * 0.5f + 0.08f) * Y,
                    new Vector3(0.45f, 0.08f, 0.45f) * Y, Quaternion.Euler(90f, 0f, 0f));
                return hinge;
            }

            gv.leftDoor = BuildLeaf("GateDoor_L", -gw, -1f);
            gv.rightDoor = BuildLeaf("GateDoor_R", gw, 1f);
            gv.leftRestPos = gv.leftDoor.localPosition;
            gv.leftRestRot = gv.leftDoor.localRotation;
            gv.rightRestPos = gv.rightDoor.localPosition;
            gv.rightRestRot = gv.rightDoor.localRotation;

            var rubble = new GameObject("RubbleGroup");
            rubble.transform.SetParent(gateRoot, false);
            var rnd = new System.Random(1024);
            for (int i = 0; i < 14; i++)
            {
                float rx = Mathf.Lerp(-gw * 0.9f, gw * 0.9f, (float)rnd.NextDouble());
                float rz = gateZ - 0.4f + ((float)rnd.NextDouble() - 0.5f) * 3.8f;
                float ryaw = ((float)rnd.NextDouble() - 0.5f) * 160f;
                bool isIron = i % 4 == 0;
                Part(rubble.transform, $"Debris_{i}", PrimitiveType.Cube, isIron ? iron : wood,
                    new Vector3(rx, baseY + 0.16f + (i % 3) * 0.06f, rz) * Y,
                    new Vector3(1.1f + (float)rnd.NextDouble() * 1.4f, 0.22f, 0.36f + (float)rnd.NextDouble() * 0.25f) * Y,
                    Quaternion.Euler(((float)rnd.NextDouble() - 0.5f) * 18f, ryaw, ((float)rnd.NextDouble() - 0.5f) * 14f));
            }
            rubble.SetActive(false);
            gv.rubbleGroup = rubble;

            var barRoot = new GameObject("GateHpBar").transform;
            barRoot.SetParent(gateRoot, false);
            barRoot.localPosition = new Vector3(0f, archTopY + 0.9f, gateZ + 0.55f) * Y;
            var bgMat = BoardBuilder.Mat("M_GateHpBg", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(0.10f, 0.08f, 0.08f)));
            var fillMat = BoardBuilder.Mat("M_GateHpFill", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(0.28f, 0.85f, 0.34f)));
            Part(barRoot, "Bg", PrimitiveType.Cube, bgMat, Vector3.zero, new Vector3(5.6f, 0.46f, 0.16f) * Y);
            var fill = Part(barRoot, "Fill", PrimitiveType.Cube, fillMat, new Vector3(0f, 0f, 0.04f) * Y, new Vector3(5.36f, 0.32f, 0.16f) * Y);
            gv.hpBarRoot = barRoot;
            gv.hpBarFill = fill.transform;
            gv.hpFillRenderer = fill.GetComponent<Renderer>();
            barRoot.gameObject.SetActive(false);

            var sparkMat = BoardBuilder.Mat("M_GateSparks", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(1.0f, 0.72f, 0.22f)));
            gv.hitSparks = GateParticles(gateRoot, "HitSparks", sparkMat, 16, 0.0032f, 0.045f, Y);
            gv.shatterBurst = GateParticles(gateRoot, "ShatterBurst", wood, 36, 0.0048f, 0.075f, Y);
        }

        static ParticleSystem GateParticles(Transform parent, string name, Material mat, int burstCount, float minSize, float speedScale, float Y)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.6f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.65f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speedScale * 0.5f, speedScale * 1.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(minSize * 0.7f, minSize * 1.4f);
            main.gravityModifier = 0.4f;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var em = ps.emission;
            em.rateOverTime = 0;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, burstCount) });
            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.6f * Y;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return ps;
        }

        static void BuildRamp(Transform parent, float rx, float wallNorthZ, float baseY, float topY,
            float rampLen, float rampHalfW, Material stone, Material deck, Material trim, float Y)
        {
            var rampRoot = new GameObject($"Ramp_{(rx < 0 ? "L" : "R")}").transform;
            rampRoot.SetParent(parent, false);
            int steps = 14;
            float w = rampHalfW * 2f;
            float dz = rampLen / steps;
            float rise = topY - baseY;
            for (int i = 0; i < steps; i++)
            {
                float t = (i + 1f) / steps;
                float stepTop = baseY + rise * t;
                float stepH = stepTop - 0.5f;
                float cz = (wallNorthZ - rampLen) + (i + 0.5f) * dz;
                Part(rampRoot, $"Step_{i}", PrimitiveType.Cube, i % 2 == 0 ? stone : deck,
                    new Vector3(rx, 0.5f + stepH * 0.5f, cz) * Y,
                    new Vector3(w, stepH, dz + 0.12f) * Y);
            }
            float midZ = wallNorthZ - rampLen * 0.5f;
            float midY = (baseY + topY) * 0.5f + 0.35f;
            float diagLen = Mathf.Sqrt(rampLen * rampLen + rise * rise);
            float pitch = Mathf.Atan2(rise, rampLen) * Mathf.Rad2Deg;
            foreach (float side in new[] { -1f, 1f })
                Part(rampRoot, "SideRail", PrimitiveType.Cube, trim,
                    new Vector3(rx + side * (rampHalfW + 0.22f), midY, midZ) * Y,
                    new Vector3(0.45f, 0.68f, diagLen) * Y, Quaternion.Euler(-pitch, 0f, 0f));
        }

        static void BuildLadder(Transform parent, float lx, float wallSouthZ, float baseY, float topY,
            Material wood, Material iron, float Y)
        {
            var ladRoot = new GameObject($"Ladder_{lx:0.0}").transform;
            ladRoot.SetParent(parent, false);
            Vector3 foot = new Vector3(lx, baseY, wallSouthZ + 1.35f) * Y;
            Vector3 top = new Vector3(lx, topY + 0.08f, wallSouthZ + 0.06f) * Y;
            Vector3 span = top - foot;
            float len = span.magnitude;

            var pivot = new GameObject("Frame").transform;
            pivot.SetParent(ladRoot, false);
            pivot.localPosition = foot;
            pivot.localRotation = Quaternion.FromToRotation(Vector3.up, span.normalized);

            float width = 1.05f * Y;
            float railThick = 0.14f * Y;
            foreach (float side in new[] { -1f, 1f })
                Part(pivot, "Rail", PrimitiveType.Cube, wood,
                    new Vector3(side * width * 0.5f, len * 0.5f, 0f),
                    new Vector3(railThick, len + 0.15f * Y, railThick));
            int rungs = 12;
            for (int r = 1; r <= rungs; r++)
            {
                float ry = len * (r / (rungs + 0.8f));
                Part(pivot, "Rung", PrimitiveType.Cylinder, wood,
                    new Vector3(0f, ry, 0f),
                    new Vector3(0.09f * Y, width * 0.54f, 0.09f * Y),
                    Quaternion.Euler(0f, 0f, 90f));
            }
            foreach (float side in new[] { -1f, 1f })
            {
                Part(pivot, "IronHookA", PrimitiveType.Cube, iron,
                    new Vector3(side * width * 0.5f, len + 0.06f * Y, -0.22f * Y),
                    new Vector3(0.14f * Y, 0.16f * Y, 0.52f * Y));
                Part(pivot, "IronHookB", PrimitiveType.Cube, iron,
                    new Vector3(side * width * 0.5f, len - 0.12f * Y, -0.44f * Y),
                    new Vector3(0.14f * Y, 0.34f * Y, 0.14f * Y));
            }
        }

        static GameObject Part(Transform parent, string name, PrimitiveType shape, Material mat,
            Vector3 localPos, Vector3 localScale, Quaternion? localRot = null)
        {
            var go = GameObject.CreatePrimitive(shape);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            if (localRot.HasValue) go.transform.localRotation = localRot.Value;
            var r = go.GetComponent<MeshRenderer>();
            if (r) { r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.On; r.receiveShadows = true; }
            return go;
        }
    }
}
