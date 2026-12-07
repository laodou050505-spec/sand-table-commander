using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 立体 MOBA 策略浮岛工程构建器：搭建 4 座防御外塔、2 座主城护盾水晶、10 段世界等比石砌隔墙、
    /// 8 块多层立体伏击草丛、中央战魂圣泉祭坛及东西双神符祭台。所有程序化网格均持久化存盘。
    /// </summary>
    public static class MobaArenaBuilder
    {
        public const string Root = "MobaArena";
        const string MeshDir = "Assets/_WarTable/Art/Generated/Moba";

        [MenuItem("WarTable/工具/重建 MOBA 策略沙盘建筑")]
        public static GameObject BuildMenu()
        {
            var board = GameObject.Find(BoardBuilder.Root);
            if (!board) { Debug.LogError("[MobaArenaBuilder] 未找到 WarTable_Board"); return null; }
            return Build(board.transform);
        }

        public static GameObject Build(Transform board)
        {
            var old = board.Find(Root);
            if (old) Object.DestroyImmediate(old.gameObject);
            var oldSiege = board.Find(SiegeWallBuilder.Root);
            if (oldSiege) Object.DestroyImmediate(oldSiege.gameObject);

            var root = new GameObject(Root);
            root.transform.SetParent(board, false);
            if (!BoardMap.MobaEnabled) return root;

            var mav = root.AddComponent<MobaArenaView>();
            if (System.IO.Directory.Exists(MeshDir))
            {
                foreach (var oldAsset in System.IO.Directory.GetFiles(MeshDir, "*.asset"))
                    AssetDatabase.DeleteAsset(oldAsset.Replace("\\", "/"));
            }
            System.IO.Directory.CreateDirectory(MeshDir);
            var meshCache = new Dictionary<string, Mesh>();
            const float Y = BoardMap.Yard;

            // 纯中世纪奇幻手绘材质库（城墙改用古堡暖灰无叶石砖贴图，与地面石板形成明晰层次）
            var stoneMat = BoardBuilder.Mat("M_MobaStone", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("Stylized/stylized_castle_wall") ?? BoardBuilder.Tex("Stylized/stylized_flagstone_road");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.90f, 0.89f, 0.85f));
                m.SetColor("_ShadowColor", new Color(0.34f, 0.40f, 0.56f));
                m.SetFloat("_RimStrength", 0.24f);
                m.SetFloat("_Gloss", 0.14f);
            });
            var deckMat = BoardBuilder.Mat("M_MobaDeck", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("Stylized/stylized_castle_wall") ?? BoardBuilder.Tex("Stylized/stylized_flagstone_road");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.93f, 0.90f, 0.84f));
                m.SetColor("_ShadowColor", new Color(0.34f, 0.40f, 0.54f));
                m.SetFloat("_RimStrength", 0.22f);
                m.SetFloat("_Gloss", 0.16f);
            });
            var trimMat = BoardBuilder.Mat("M_MobaTrim", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("Stylized/stylized_cliff_rock");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.76f, 0.78f, 0.82f));
                m.SetColor("_ShadowColor", new Color(0.28f, 0.32f, 0.46f));
                m.SetFloat("_RimStrength", 0.24f);
                m.SetFloat("_Gloss", 0.16f);
            });
            var woodMat = BoardBuilder.Mat("M_MobaWood", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("walnut_wood");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.95f, 0.78f, 0.56f));
                m.SetColor("_ShadowColor", new Color(0.42f, 0.30f, 0.24f));
                m.SetFloat("_Gloss", 0.20f);
            });
            var ironMat = BoardBuilder.Mat("M_MobaIron", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("iron_plate");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.56f, 0.60f, 0.68f));
                m.SetColor("_ShadowColor", new Color(0.20f, 0.24f, 0.34f));
                m.SetFloat("_Gloss", 0.48f);
            });
            var blueRoofMat = BoardBuilder.Mat("M_MobaBlueRoof", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.18f, 0.46f, 0.86f));
                m.SetColor("_ShadowColor", new Color(0.10f, 0.20f, 0.42f));
                m.SetFloat("_Gloss", 0.28f);
                m.SetFloat("_Cull", 0f);
            });
            var redRoofMat = BoardBuilder.Mat("M_MobaRedRoof", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.78f, 0.20f, 0.16f));
                m.SetColor("_ShadowColor", new Color(0.32f, 0.10f, 0.16f));
                m.SetFloat("_Gloss", 0.28f);
                m.SetFloat("_Cull", 0f);
            });
            var goldMat = BoardBuilder.Mat("M_MobaGold", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.94f, 0.74f, 0.26f));
                m.SetColor("_ShadowColor", new Color(0.48f, 0.32f, 0.16f));
                m.SetFloat("_Gloss", 0.64f);
            });
            var altarRingMat = BoardBuilder.Mat("M_MobaAltarRing", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.78f, 0.66f, 0.40f));
                m.SetColor("_ShadowColor", new Color(0.32f, 0.28f, 0.22f));
                m.SetColor("_EmissionColor", Color.black);
                m.SetFloat("_Gloss", 0.22f);
            });
            var altarBannerMat = BoardBuilder.Mat("M_MobaAltarBanner", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("painted_canvas");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.94f, 0.78f, 0.44f));
                m.SetColor("_ShadowColor", new Color(0.42f, 0.32f, 0.22f));
                m.SetFloat("_Gloss", 0.16f);
                m.SetFloat("_Cull", 0f);
            });
            var drumSkinMat = BoardBuilder.Mat("M_MobaDrumSkin", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.90f, 0.82f, 0.64f));
                m.SetColor("_ShadowColor", new Color(0.45f, 0.38f, 0.30f));
                m.SetFloat("_Gloss", 0.12f);
            });
            var fireBoltMat = BoardBuilder.Mat("M_MobaFireBolt", "Universal Render Pipeline/Unlit", m =>
            {
                m.SetColor("_BaseColor", new Color(1.0f, 0.56f, 0.14f));
            });

            mav.beamOursMat = blueRoofMat;
            mav.beamFoeMat = redRoofMat;
            mav.boltWoodMat = woodMat;
            mav.boltSteelMat = ironMat;
            mav.boltFireMat = fireBoltMat;

            Mesh WorldBox(string key, Vector3 sizeYards, float yardsPerTile = 3.4f)
            {
                if (meshCache.TryGetValue(key, out var cached)) return cached;
                var m = CreateWorldUVBox(sizeYards, yardsPerTile, Y);
                SaveAssetMesh(m, key);
                meshCache[key] = m;
                return m;
            }
            Mesh OctMesh(string key, float rBot, float rTop, float h, float yardsPerTile = 3.2f)
            {
                if (meshCache.TryGetValue(key, out var cached)) return cached;
                var m = CreateOctagonPrismMesh(rBot, rTop, h, yardsPerTile, Y);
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

            // 1) 10 段通透遗迹矮墙（清晰手绘石砖 + 青石台基 + 雉堞垛口，控制视觉高度绝不遮挡俯瞰视野）
            var wallsRoot = new GameObject("Walls").transform;
            wallsRoot.SetParent(root.transform, false);
            var merlonMesh = WorldBox("WallMerlon", new Vector3(0.92f, 0.44f, 0.56f), 2.4f);
            foreach (var w in BoardMap.MobaWalls)
            {
                float gy = BoardMap.Height(w.Cx, w.Cz);
                float visH = Mathf.Min(w.Height, 2.45f);
                float baseUnder = 0.55f;
                float totalH = visH + baseUnder;
                string key = $"Wall_{w.Name}";
                var wMesh = WorldBox(key, new Vector3(w.HalfW * 2f - 0.14f, totalH, w.HalfD * 2f - 0.14f), 3.4f);
                var capMesh = WorldBox($"{key}_Cap", new Vector3(w.HalfW * 2f + 0.28f, 0.26f, w.HalfD * 2f + 0.28f), 3.4f);
                var plinthMesh = WorldBox($"{key}_Plinth", new Vector3(w.HalfW * 2f + 0.52f, 0.90f, w.HalfD * 2f + 0.52f), 3.4f);

                var wg = new GameObject(w.Name).transform;
                wg.SetParent(wallsRoot, false);
                MeshPart(wg, "Body", wMesh, stoneMat, new Vector3(w.Cx, gy - baseUnder + totalH * 0.5f, w.Cz) * Y);
                MeshPart(wg, "Plinth", plinthMesh, trimMat, new Vector3(w.Cx, gy + 0.10f, w.Cz) * Y);
                MeshPart(wg, "Coping", capMesh, trimMat, new Vector3(w.Cx, gy + visH + 0.10f, w.Cz) * Y);

                // 精干端头小方柱 + 小四坡石帽，既收住墙尾又绝不抢主墙风头
                bool alongX = w.HalfW >= w.HalfD;
                float pThick = Mathf.Min(1.25f, Mathf.Min(w.HalfW, w.HalfD) + 0.22f);
                var pillarMesh = WorldBox($"WallPillar_{pThick:0.0}", new Vector3(pThick * 1.9f, visH + 0.65f, pThick * 1.9f), 3.0f);
                var pillarCap = RoofMesh($"WallPCap_{pThick:0.0}", pThick * 2.15f, pThick * 2.15f, 0.55f);
                foreach (float s in new[] { -1f, 1f })
                {
                    float px = alongX ? w.Cx + s * (w.HalfW - pThick * 0.25f) : w.Cx;
                    float pz = alongX ? w.Cz : w.Cz + s * (w.HalfD - pThick * 0.25f);
                    MeshPart(wg, "EndPillar", pillarMesh, trimMat, new Vector3(px, gy + (visH + 0.18f) * 0.5f, pz) * Y);
                    MeshPart(wg, "EndCap", pillarCap, deckMat, new Vector3(px, gy + visH + 0.42f, pz) * Y);
                }

                // 沿墙体长边排布卡通雉堞垛口，打破平直方盒轮廓
                float span = alongX ? w.HalfW * 2f - 2.4f : w.HalfD * 2f - 2.4f;
                int mCount = Mathf.Max(2, Mathf.FloorToInt(span / 1.95f));
                float offSide = (alongX ? w.HalfD : w.HalfW) - 0.18f;
                Quaternion mRot = alongX ? Quaternion.identity : Quaternion.Euler(0f, 90f, 0f);
                for (int mi = 0; mi < mCount; mi++)
                {
                    float t = mCount == 1 ? 0f : -span * 0.42f + span * 0.84f * (mi / (float)(mCount - 1));
                    foreach (float side in new[] { -1f, 1f })
                    {
                        float mx = alongX ? w.Cx + t : w.Cx + side * offSide;
                        float mz = alongX ? w.Cz + side * offSide : w.Cz + t;
                        MeshPart(wg, "Merlon", merlonMesh, stoneMat, new Vector3(mx, gy + visH + 0.44f, mz) * Y, mRot);
                    }
                }
            }

            // 2) 8 座防御箭楼/弩炮哨塔（外塔 Tier 1 + 高地塔 Tier 2）& 2 座实体王国/氏族主堡
            var towerPlinth1 = OctMesh("MobaTower_Plinth1", 2.65f, 2.40f, 0.85f, 3.2f);
            var towerPlinth2 = OctMesh("MobaTower_Plinth2", 2.20f, 2.00f, 0.58f, 3.2f);
            var towerBodyT1 = OctMesh("MobaTower_BodyT1", 1.80f, 1.54f, 4.35f, 3.0f);
            var towerBodyT2 = OctMesh("MobaTower_BodyT2", 1.92f, 1.62f, 5.10f, 3.0f);
            var towerCrownOct = OctMesh("MobaTower_OctCrown", 1.64f, 2.15f, 0.74f, 3.0f);
            var towerTrimBand = OctMesh("MobaTower_TeamBand", 1.62f, 1.62f, 0.44f, 3.0f);
            var towerGoldBand = OctMesh("MobaTower_GoldBand", 1.72f, 1.72f, 0.26f, 2.8f);
            var towerDeckWood = OctMesh("MobaTower_DeckWood", 1.95f, 1.95f, 0.16f, 2.6f);
            var towerMerlon = WorldBox("MobaTower_Merlon", new Vector3(0.80f, 0.58f, 0.54f), 2.4f);

            var keepTier1 = OctMesh("MobaKeep_Tier1", 4.35f, 4.05f, 0.85f, 3.4f);
            var keepTier2 = OctMesh("MobaKeep_Tier2", 3.65f, 3.45f, 0.65f, 3.4f);
            var ballistaDeck = WorldBox("MobaBallista_Deck", new Vector3(1.15f, 0.24f, 1.35f), 2.0f);
            var ballistaTrack = WorldBox("MobaBallista_Track", new Vector3(0.32f, 0.26f, 2.10f), 2.0f);
            var ballistaProd = WorldBox("MobaBallista_Prod", new Vector3(1.10f, 0.18f, 0.22f), 2.0f);
            var bannerCloth = WorldBox("MobaPennant_Cloth", new Vector3(0.08f, 0.95f, 1.45f), 2.0f);

            var kingKeepPf = AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/Kingdom_Gatehouse.prefab");
            var clanKeepPf = AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/Clan_Stronghold.prefab");

            var structsRoot = new GameObject("Structures").transform;
            structsRoot.SetParent(root.transform, false);
            foreach (var st in BoardMap.MobaTowers)
            {
                float gy = BoardMap.Height(st.Cx, st.Cz);
                bool blue = st.Team == 0;
                bool isT2 = st.Tier == 2;
                Material teamRoof = blue ? blueRoofMat : redRoofMat;

                var sg = new GameObject(st.Id).transform;
                sg.SetParent(structsRoot, false);
                sg.localPosition = new Vector3(st.Cx, gy, st.Cz) * Y;

                var sv = new MobaArenaView.StructVisual { id = st.Id, root = sg };
                var intact = new GameObject("IntactGroup");
                intact.transform.SetParent(sg, false);
                sv.intactGroup = intact;

                if (st.IsCrystal)
                {
                    // 核心主堡：双阶雕刻八角石座 + P2 王国门楼 / 氏族要塞实体模型 + 实体铁木尖刺拒马防线
                    MeshPart(intact.transform, "KeepTier1", keepTier1, trimMat, new Vector3(0f, 0.22f, 0f) * Y);
                    MeshPart(intact.transform, "KeepTier2", keepTier2, stoneMat, new Vector3(0f, 0.85f, 0f) * Y);
                    Part(intact.transform, "KeepGoldRing", PrimitiveType.Cylinder, trimMat,
                        new Vector3(0f, 1.16f, 0f) * Y, new Vector3(5.6f, 0.07f, 5.6f) * Y);

                    var keepPf = blue ? kingKeepPf : clanKeepPf;
                    if (keepPf)
                    {
                        var kGo = (GameObject)PrefabUtility.InstantiatePrefab(keepPf, intact.transform);
                        kGo.name = blue ? "KingdomMainKeep" : "ClanMainStronghold";
                        kGo.transform.localRotation = Quaternion.Euler(0f, blue ? 180f : 0f, 0f);
                        kGo.transform.localPosition = Vector3.zero;
                        kGo.transform.localScale = Vector3.one;
                        // 测量模型本地足印，精准适配 st.Radius 防止近战棋子穿进城墙
                        var bnd = new Bounds(); bool hasB = false;
                        foreach (var r in kGo.GetComponentsInChildren<Renderer>(true))
                        {
                            if (!hasB) { bnd = r.bounds; hasB = true; }
                            else bnd.Encapsulate(r.bounds);
                        }
                        if (hasB)
                        {
                            float halfXZ = Mathf.Max(bnd.extents.x, bnd.extents.z) / Y;
                            float fitScale = Mathf.Clamp((st.Radius * 1.05f) / Mathf.Max(0.5f, halfXZ), 0.72f, 1.24f);
                            kGo.transform.localScale = Vector3.one * fitScale;
                            float minLocalY = (bnd.min.y - intact.transform.position.y) * fitScale;
                            kGo.transform.localPosition = new Vector3(0f, 1.15f * Y - minLocalY, 0f);
                        }
                        else
                        {
                            kGo.transform.localScale = Vector3.one * (blue ? 0.92f : 0.95f);
                            kGo.transform.localPosition = new Vector3(0f, 1.15f * Y, 0f);
                        }
                    }
                    else
                    {
                        MeshPart(intact.transform, "FallbackKeep", WorldBox("MobaFallbackKeep", new Vector3(5.6f, 6.2f, 5.6f)), stoneMat, new Vector3(0f, 4.1f, 0f) * Y);
                    }

                    // 城防加固铁木尖刺拒马圈 + 4 面高挑守城旗帜（由 MobaArenaView.shieldDome 控制显隐）
                    var barricades = new GameObject("KeepBarricades");
                    barricades.transform.SetParent(intact.transform, false);
                    for (int k = 0; k < 8; k++)
                    {
                        float ang = k * 45f * Mathf.Deg2Rad;
                        float bx = Mathf.Cos(ang) * 4.30f, bz = Mathf.Sin(ang) * 4.30f;
                        var seg = new GameObject($"Cheval_{k}").transform;
                        seg.SetParent(barricades.transform, false);
                        seg.localPosition = new Vector3(bx, 0.25f, bz) * Y;
                        seg.localRotation = Quaternion.Euler(0f, -k * 45f + 90f, 0f);
                        Part(seg, "Rail", PrimitiveType.Cube, woodMat, new Vector3(0f, 0.35f, 0f) * Y, new Vector3(2.25f, 0.22f, 0.22f) * Y);
                        foreach (float sx in new[] { -0.7f, 0f, 0.7f })
                        {
                            Part(seg, "Stake", PrimitiveType.Cube, woodMat, new Vector3(sx, 0.58f, 0.14f) * Y,
                                new Vector3(0.18f, 1.45f, 0.18f) * Y, Quaternion.Euler(28f, 0f, 0f));
                            Part(seg, "Spike", PrimitiveType.Cube, ironMat, new Vector3(sx, 1.16f, 0.44f) * Y,
                                new Vector3(0.14f, 0.42f, 0.14f) * Y, Quaternion.Euler(28f, 45f, 0f));
                        }
                        if (k % 2 == 1)
                        {
                            Part(seg, "GuardPole", PrimitiveType.Cylinder, goldMat, new Vector3(0f, 1.65f, 0f) * Y, new Vector3(0.12f, 1.55f, 0.12f) * Y);
                            MeshPart(seg, "GuardBanner", bannerCloth, teamRoof, new Vector3(0f, 2.55f, 0.72f) * Y);
                        }
                    }
                    sv.shieldDome = barricades;

                    // 主堡前双燃烧烽火盆底座（青石柱 + 古铜火盆，AmbientBuilder 自动点燃火焰烟雾）
                    float brazDirZ = blue ? -5.4f : 5.4f;
                    foreach (float sx in new[] { -4.4f, 4.4f })
                    {
                        var braz = new GameObject($"MobaBrazier_{(blue ? "B" : "R")}_{(sx < 0 ? "L" : "R")}").transform;
                        braz.SetParent(sg, false);
                        braz.localPosition = new Vector3(sx, 0f, brazDirZ) * Y;
                        MeshPart(braz, "Pedestal", OctMesh("Braz_Ped", 0.62f, 0.50f, 1.05f, 2.0f), trimMat, new Vector3(0f, 0.50f, 0f) * Y);
                        Part(braz, "Bowl", PrimitiveType.Cylinder, goldMat, new Vector3(0f, 1.14f, 0f) * Y, new Vector3(1.18f, 0.24f, 1.18f) * Y);
                    }
                }
                else
                {
                    // 中世纪防御箭楼：双阶石基 + 八角石砌塔身 + 木支架悬挑箭廊 + 垛口 + 实体木铁巨弩炮台
                    float bodyH = isT2 ? 5.10f : 4.35f;
                    float deckY = 1.18f + bodyH;
                    MeshPart(intact.transform, "TowerPlinth1", towerPlinth1, trimMat, new Vector3(0f, 0.25f, 0f) * Y);
                    MeshPart(intact.transform, "TowerPlinth2", towerPlinth2, stoneMat, new Vector3(0f, 0.90f, 0f) * Y);
                    MeshPart(intact.transform, "TowerBody", isT2 ? towerBodyT2 : towerBodyT1, stoneMat, new Vector3(0f, 1.18f + bodyH * 0.5f, 0f) * Y);
                    MeshPart(intact.transform, "TeamCollar", towerTrimBand, teamRoof, new Vector3(0f, deckY - 0.55f, 0f) * Y);
                    if (isT2)
                        MeshPart(intact.transform, "HighgroundGoldBand", towerGoldBand, goldMat, new Vector3(0f, 2.85f, 0f) * Y);

                    // 4 对斜向橡木悬挑托架，支撑加宽箭头箭廊
                    for (int k = 0; k < 4; k++)
                    {
                        float ang = (k * 90f + 45f) * Mathf.Deg2Rad;
                        Part(intact.transform, $"WoodBracket_{k}", PrimitiveType.Cube, woodMat,
                            new Vector3(Mathf.Cos(ang) * 1.56f, deckY - 0.15f, Mathf.Sin(ang) * 1.56f) * Y,
                            new Vector3(0.28f, 1.15f, 0.34f) * Y,
                            Quaternion.Euler(-Mathf.Sin(ang) * 38f, 0f, Mathf.Cos(ang) * 38f));
                    }
                    MeshPart(intact.transform, "TowerCrown", towerCrownOct, trimMat, new Vector3(0f, deckY + 0.18f, 0f) * Y);
                    MeshPart(intact.transform, "TowerDeckWood", towerDeckWood, woodMat, new Vector3(0f, deckY + 0.52f, 0f) * Y);
                    for (int k = 0; k < 8; k++)
                    {
                        float ang = k * 45f * Mathf.Deg2Rad;
                        float rM = 1.92f;
                        MeshPart(intact.transform, $"TMerlon_{k}", towerMerlon, stoneMat,
                            new Vector3(Mathf.Cos(ang) * rM, deckY + 0.78f, Mathf.Sin(ang) * rM) * Y,
                            Quaternion.Euler(0f, -k * 45f + 90f, 0f));
                    }
                    // 箭廊角竖起阵营战旗（高地塔插双面锦旗以显威严）
                    int flagCount = isT2 ? 2 : 1;
                    for (int fk = 0; fk < flagCount; fk++)
                    {
                        float fang = (fk == 0 ? 135f : -45f) * Mathf.Deg2Rad;
                        var fp = new GameObject($"TowerFlag_{fk}").transform;
                        fp.SetParent(intact.transform, false);
                        fp.localPosition = new Vector3(Mathf.Cos(fang) * 1.80f, deckY + 0.65f, Mathf.Sin(fang) * 1.80f) * Y;
                        Part(fp, "Pole", PrimitiveType.Cylinder, woodMat, new Vector3(0f, 1.25f, 0f) * Y, new Vector3(0.11f, 1.25f, 0.11f) * Y);
                        Part(fp, "Finial", PrimitiveType.Sphere, goldMat, new Vector3(0f, 2.52f, 0f) * Y, Vector3.one * (0.24f * Y));
                        MeshPart(fp, "Flag", bannerCloth, teamRoof, new Vector3(0f, 1.85f, 0.72f) * Y);
                    }

                    // 塔顶可旋转巨型攻城弩炮台（sv.turretPivot 在发射时自动朝向目标）
                    var pivot = new GameObject("BallistaTurret").transform;
                    pivot.SetParent(intact.transform, false);
                    pivot.localPosition = new Vector3(0f, deckY + 0.72f, 0f) * Y;
                    pivot.localRotation = Quaternion.Euler(0f, blue ? 180f : 0f, 0f);
                    MeshPart(pivot, "TurretBase", ballistaDeck, woodMat, new Vector3(0f, 0.10f, 0f) * Y);
                    MeshPart(pivot, "MainTrough", ballistaTrack, ironMat, new Vector3(0f, 0.34f, 0.18f) * Y);
                    MeshPart(pivot, "ProdLeft", ballistaProd, woodMat, new Vector3(-0.62f, 0.36f, 0.96f) * Y, Quaternion.Euler(0f, -24f, 0f));
                    MeshPart(pivot, "ProdRight", ballistaProd, woodMat, new Vector3(+0.62f, 0.36f, 0.96f) * Y, Quaternion.Euler(0f, +24f, 0f));
                    Part(pivot, "BowString", PrimitiveType.Cylinder, ironMat,
                        new Vector3(0f, 0.36f, 0.34f) * Y, new Vector3(0.05f, 1.05f, 0.05f) * Y, Quaternion.Euler(0f, 0f, 90f));
                    Part(pivot, "LoadedBolt", PrimitiveType.Cylinder, goldMat,
                        new Vector3(0f, 0.48f, 0.55f) * Y, new Vector3(0.12f, 0.95f, 0.12f) * Y, Quaternion.Euler(90f, 0f, 0f));
                    sv.turretPivot = pivot;

                    // 高地塔加配角木铁强化护栏（随 Tier 1 外塔倒塌撤除）
                    if (isT2)
                    {
                        var t2Guard = new GameObject("HighgroundBrace");
                        t2Guard.transform.SetParent(intact.transform, false);
                        for (int k = 0; k < 4; k++)
                        {
                            float ang = k * 90f * Mathf.Deg2Rad;
                            Part(t2Guard.transform, $"IronBrace_{k}", PrimitiveType.Cube, ironMat,
                                new Vector3(Mathf.Cos(ang) * 2.55f, 0.85f, Mathf.Sin(ang) * 2.55f) * Y,
                                new Vector3(1.85f, 0.38f, 0.24f) * Y, Quaternion.Euler(0f, -k * 90f + 90f, 0f));
                        }
                        sv.shieldDome = t2Guard;
                    }
                }

                // 坍塌废墟碎片（石块 + 焦断木梁，初态隐藏）
                var rubble = new GameObject("RubbleGroup");
                rubble.transform.SetParent(sg, false);
                var rnd = new System.Random(st.Id.GetHashCode());
                var debMesh = WorldBox("MobaDebris_Cube", new Vector3(1.25f, 0.54f, 0.92f), 2.2f);
                var debWoodMesh = WorldBox("MobaDebris_Wood", new Vector3(2.10f, 0.30f, 0.30f), 2.0f);
                for (int r = 0; r < 12; r++)
                {
                    float a = r * 0.52f + (float)rnd.NextDouble() * 0.4f;
                    float dist = (float)rnd.NextDouble() * st.Radius * 0.85f;
                    bool isBeam = r % 4 == 0;
                    var dg = MeshPart(rubble.transform, $"Debris_{r}", isBeam ? debWoodMesh : debMesh,
                        isBeam ? woodMat : (r % 3 == 0 ? trimMat : stoneMat),
                        new Vector3(Mathf.Cos(a) * dist, 0.24f + (r % 3) * 0.14f, Mathf.Sin(a) * dist) * Y,
                        Quaternion.Euler((float)rnd.NextDouble() * 25f, (float)rnd.NextDouble() * 360f, (float)rnd.NextDouble() * 25f));
                    dg.transform.localScale = isBeam ? Vector3.one : new Vector3(0.85f + (float)rnd.NextDouble() * 0.55f, 0.85f, 0.8f + (float)rnd.NextDouble() * 0.4f);
                }
                rubble.SetActive(false);
                sv.rubbleGroup = rubble;

                // 建筑头顶 3D 血条（仅掉血时显现）
                float barY = st.IsCrystal ? 11.2f : (isT2 ? 10.6f : 9.6f);
                var barRoot = new GameObject("StructHpBar").transform;
                barRoot.SetParent(sg, false);
                barRoot.localPosition = new Vector3(0f, barY, 0f) * Y;
                var bgMat = BoardBuilder.Mat("M_GateHpBg", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(0.10f, 0.08f, 0.08f)));
                var fillMat = BoardBuilder.Mat("M_GateHpFill", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(0.28f, 0.88f, 0.36f)));
                Part(barRoot, "Bg", PrimitiveType.Cube, bgMat, Vector3.zero, new Vector3(5.2f, 0.48f, 0.18f) * Y);
                var fill = Part(barRoot, "Fill", PrimitiveType.Cube, fillMat, new Vector3(0f, 0f, 0.05f) * Y, new Vector3(4.92f, 0.32f, 0.18f) * Y);
                sv.hpBarRoot = barRoot;
                sv.hpBarFill = fill.transform;
                sv.hpFillRenderer = fill.GetComponent<Renderer>();
                barRoot.gameObject.SetActive(false);

                // 受击与摧毁粒子
                var sparkMat = BoardBuilder.Mat("M_GateSparks", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(1.0f, 0.76f, 0.22f)));
                sv.hitBurst = MobaParticles(sg, "HitBurst", sparkMat, 14, 0.0036f, 0.055f, Y, 3.6f);
                sv.destroyBurst = MobaParticles(sg, "DestroyBurst", stoneMat, 36, 0.0060f, 0.092f, Y, 2.5f);
                mav.structures.Add(sv);
            }

            // 3) 8 块欧美手绘 P2 灌木群落伏击草丛（适应 4.5 码大半径：中心大簇 + 外环 8 株叶丛 + 3 枚边缘苔石）
            var bushPf = AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/Bush_A.prefab");
            var smallRockPf = AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/Rock_B.prefab");
            var bushFallbackMat = BoardBuilder.Mat("M_MobaBushA", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.32f, 0.62f, 0.22f));
                m.SetColor("_ShadowColor", new Color(0.14f, 0.30f, 0.18f));
                m.SetFloat("_RimStrength", 0.24f);
            });
            var bushesRoot = new GameObject("Bushes").transform;
            bushesRoot.SetParent(root.transform, false);
            var bRnd = new System.Random(8848);
            for (int i = 0; i < BoardMap.MobaBushes.Length; i++)
            {
                var bp = BoardMap.MobaBushes[i];
                var bg = new GameObject($"MobaBush_{i}").transform;
                bg.SetParent(bushesRoot, false);
                bg.localPosition = new Vector3(bp.x, BoardMap.Height(bp.x, bp.y), bp.y) * Y;

                if (bushPf)
                {
                    float[,] ringOffsets =
                    {
                        {  0.0f,  0.0f, 1.48f },
                        {  2.6f,  0.7f, 1.18f },
                        {  1.2f,  2.7f, 1.20f },
                        { -1.6f,  2.3f, 1.14f },
                        { -2.8f,  0.2f, 1.22f },
                        { -2.1f, -2.1f, 1.16f },
                        {  0.2f, -2.9f, 1.18f },
                        {  2.3f, -2.0f, 1.12f },
                        {  1.2f, -0.5f, 1.24f },
                    };
                    for (int k = 0; k < ringOffsets.GetLength(0); k++)
                    {
                        float ox = ringOffsets[k, 0] + ((float)bRnd.NextDouble() - 0.5f) * 0.55f;
                        float oz = ringOffsets[k, 1] + ((float)bRnd.NextDouble() - 0.5f) * 0.55f;
                        float sc = ringOffsets[k, 2] * (0.94f + (float)bRnd.NextDouble() * 0.14f);
                        float wx = bp.x + ox, wz = bp.y + oz;
                        float wy = BoardMap.Height(wx, wz) - BoardMap.Height(bp.x, bp.y) - 0.08f;
                        var inst = (GameObject)PrefabUtility.InstantiatePrefab(bushPf, bg);
                        inst.name = $"BushClump_{k}";
                        inst.transform.localPosition = new Vector3(ox, wy, oz) * Y;
                        inst.transform.localRotation = Quaternion.Euler(0f, (float)bRnd.NextDouble() * 360f, 0f);
                        inst.transform.localScale = Vector3.one * sc;
                    }
                    if (smallRockPf)
                    {
                        for (int rk = 0; rk < 3; rk++)
                        {
                            float ang = rk * 2.1f + (float)bRnd.NextDouble() * 0.6f;
                            float ox = Mathf.Cos(ang) * 3.35f, oz = Mathf.Sin(ang) * 3.35f;
                            float wy = BoardMap.Height(bp.x + ox, bp.y + oz) - BoardMap.Height(bp.x, bp.y) - 0.10f;
                            var rGo = (GameObject)PrefabUtility.InstantiatePrefab(smallRockPf, bg);
                            rGo.name = $"BushRock_{rk}";
                            rGo.transform.localPosition = new Vector3(ox, wy, oz) * Y;
                            rGo.transform.localRotation = Quaternion.Euler(0f, (float)bRnd.NextDouble() * 360f, 0f);
                            rGo.transform.localScale = Vector3.one * 0.72f;
                        }
                    }
                }
                else
                {
                    for (int k = 0; k < 8; k++)
                    {
                        float ang = k * (Mathf.PI * 2f / 8f);
                        float dist = k == 0 ? 0f : 2.5f;
                        Part(bg, $"Tuft_{k}", PrimitiveType.Sphere, bushFallbackMat,
                            new Vector3(Mathf.Cos(ang) * dist, 0.8f, Mathf.Sin(ang) * dist) * Y,
                            new Vector3(2.6f, 1.8f, 2.6f) * Y);
                    }
                }
            }

            // 4) 中央古战场战旗高台（(0,0)：双阶古石坛 + 4 座点火青石火炬柱 + 双战鼓 + 中心升降军旗）
            {
                float ay = BoardMap.Height(BoardMap.MobaAltarPos.x, BoardMap.MobaAltarPos.y);
                var altar = new GameObject("WarAltar").transform;
                altar.SetParent(root.transform, false);
                altar.localPosition = new Vector3(BoardMap.MobaAltarPos.x, ay, BoardMap.MobaAltarPos.y) * Y;

                MeshPart(altar, "AltarStep1", OctMesh("Altar_Step1", 6.35f, 5.95f, 0.44f, 3.6f), trimMat, new Vector3(0f, 0.16f, 0f) * Y);
                MeshPart(altar, "AltarStep2", OctMesh("Altar_Step2", 4.55f, 4.25f, 0.38f, 3.2f), deckMat, new Vector3(0f, 0.46f, 0f) * Y);
                var ring = Part(altar, "AltarStoneSeal", PrimitiveType.Cylinder, altarRingMat,
                    new Vector3(0f, 0.66f, 0f) * Y, new Vector3(2.85f, 0.06f, 2.85f) * Y);
                mav.altarRingRenderer = ring.GetComponent<Renderer>();

                // 四角石柱火盆（MobaBrazier_Altar_* 由 AmbientBuilder 在 1.40*Y 处自动点燃跳动火苗与黑烟）
                var brazPillar = WorldBox("Altar_BrazPillar", new Vector3(0.84f, 1.18f, 0.84f), 2.4f);
                for (int i = 0; i < 4; i++)
                {
                    float ang = (i * 90f + 45f) * Mathf.Deg2Rad;
                    float ox = Mathf.Cos(ang) * 5.05f, oz = Mathf.Sin(ang) * 5.05f;
                    var bpObj = new GameObject($"MobaBrazier_Altar_{i}").transform;
                    bpObj.SetParent(altar, false);
                    bpObj.localPosition = new Vector3(ox, 0f, oz) * Y;
                    MeshPart(bpObj, "Column", brazPillar, trimMat, new Vector3(0f, 0.62f, 0f) * Y);
                    Part(bpObj, "FireBowl", PrimitiveType.Cylinder, goldMat, new Vector3(0f, 1.24f, 0f) * Y, new Vector3(1.20f, 0.22f, 1.20f) * Y);
                }

                // 两具木铜军鼓置放高台东西侧
                foreach (float sx in new[] { -3.05f, 3.05f })
                {
                    var drum = new GameObject("AltarWarDrum").transform;
                    drum.SetParent(altar, false);
                    drum.localPosition = new Vector3(sx, 0.66f, 0f) * Y;
                    Part(drum, "Stand", PrimitiveType.Cube, woodMat, new Vector3(0f, 0.36f, 0f) * Y, new Vector3(1.1f, 0.72f, 0.75f) * Y);
                    Part(drum, "Body", PrimitiveType.Cylinder, woodMat, new Vector3(0f, 0.92f, 0f) * Y, new Vector3(1.30f, 0.42f, 1.30f) * Y);
                    Part(drum, "Hoop", PrimitiveType.Cylinder, goldMat, new Vector3(0f, 1.05f, 0f) * Y, new Vector3(1.36f, 0.08f, 1.36f) * Y);
                    Part(drum, "Skin", PrimitiveType.Cylinder, drumSkinMat, new Vector3(0f, 1.34f, 0f) * Y, new Vector3(1.24f, 0.04f, 1.24f) * Y);
                }

                // 高耸中柱古铜旗杆 + 动态升降变色中央军旗
                Part(altar, "CenterPlinth", PrimitiveType.Cylinder, stoneMat, new Vector3(0f, 0.85f, 0f) * Y, new Vector3(1.75f, 0.35f, 1.75f) * Y);
                Part(altar, "CenterPole", PrimitiveType.Cylinder, woodMat, new Vector3(0f, 4.85f, 0f) * Y, new Vector3(0.24f, 4.10f, 0.24f) * Y);
                Part(altar, "PoleTopSpear", PrimitiveType.Sphere, goldMat, new Vector3(0f, 9.05f, 0f) * Y, new Vector3(0.45f, 0.65f, 0.45f) * Y);

                var bannerNode = new GameObject("AltarBannerPivot").transform;
                bannerNode.SetParent(altar, false);
                float baseY = 3.4f * Y, topY = 6.9f * Y;
                bannerNode.localPosition = new Vector3(0f, baseY, 0f);
                Part(bannerNode, "Crossbar", PrimitiveType.Cylinder, goldMat,
                    new Vector3(0f, 1.30f, 0f) * Y, new Vector3(0.14f, 1.65f, 0.14f) * Y, Quaternion.Euler(0f, 0f, 90f));
                var flagMesh = WorldBox("Altar_FlagCloth", new Vector3(2.85f, 2.45f, 0.10f), 2.4f);
                var flagPart = MeshPart(bannerNode, "BannerCloth", flagMesh, altarBannerMat, new Vector3(0f, 0f, 0.22f) * Y);
                mav.altarBanner = bannerNode;
                mav.altarBannerRenderer = flagPart.GetComponent<Renderer>();
                mav.altarBannerBaseY = baseY;
                mav.altarBannerTopY = topY;
            }

            // 5) 河道双战备补给营（西=战鼓号角疾风营，东=锻炉铁砧重盾架营，全实体道具零水晶）
            var runePedBase = OctMesh("MobaCamp_PedBase", 2.15f, 1.85f, 0.40f, 2.8f);
            var runePedTop = OctMesh("MobaCamp_PedTop", 1.55f, 1.38f, 0.26f, 2.6f);
            void BuildSupplyCamp(string id, Vector2 pos, bool isDrumHorn)
            {
                float ry = BoardMap.Height(pos.x, pos.y);
                var rg = new GameObject($"Supply_{id}").transform;
                rg.SetParent(root.transform, false);
                rg.localPosition = new Vector3(pos.x, ry, pos.y) * Y;
                MeshPart(rg, "Pedestal1", runePedBase, trimMat, new Vector3(0f, 0.14f, 0f) * Y);
                MeshPart(rg, "Pedestal2", runePedTop, stoneMat, new Vector3(0f, 0.40f, 0f) * Y);

                var propGrp = new GameObject("SupplyProps").transform;
                propGrp.SetParent(rg, false);
                propGrp.localPosition = new Vector3(0f, 0.52f, 0f) * Y;
                if (isDrumHorn)
                {
                    // 西侧（haste）：木架牛皮大军鼓 + 金铜号角 + 飞扬疾风小战旗
                    Part(propGrp, "DrumStandL", PrimitiveType.Cube, woodMat, new Vector3(-0.65f, 0.45f, 0f) * Y, new Vector3(0.20f, 1.05f, 0.90f) * Y, Quaternion.Euler(0f, 0f, -15f));
                    Part(propGrp, "DrumStandR", PrimitiveType.Cube, woodMat, new Vector3(+0.65f, 0.45f, 0f) * Y, new Vector3(0.20f, 1.05f, 0.90f) * Y, Quaternion.Euler(0f, 0f, +15f));
                    Part(propGrp, "WarDrum", PrimitiveType.Cylinder, woodMat, new Vector3(0f, 0.72f, 0f) * Y, new Vector3(1.18f, 0.45f, 1.18f) * Y, Quaternion.Euler(22f, 0f, 0f));
                    Part(propGrp, "DrumTop", PrimitiveType.Cylinder, drumSkinMat, new Vector3(0f, 0.96f, 0.10f) * Y, new Vector3(1.12f, 0.05f, 1.12f) * Y, Quaternion.Euler(22f, 0f, 0f));
                    Part(propGrp, "HornBell", PrimitiveType.Cylinder, goldMat, new Vector3(0.75f, 1.35f, 0.45f) * Y, new Vector3(0.45f, 0.50f, 0.45f) * Y, Quaternion.Euler(55f, 35f, 0f));
                    Part(propGrp, "CampPole", PrimitiveType.Cylinder, woodMat, new Vector3(-0.92f, 1.45f, -0.35f) * Y, new Vector3(0.11f, 1.45f, 0.11f) * Y);
                    MeshPart(propGrp, "CampFlag", bannerCloth, goldMat, new Vector3(-0.92f, 2.15f, 0.35f) * Y);
                }
                else
                {
                    // 东侧（shield）：铸铁锻砧台 + 橡木重盾架与两面金边巨盾 + 铁壁盾徽旗
                    Part(propGrp, "AnvilBase", PrimitiveType.Cube, ironMat, new Vector3(-0.45f, 0.35f, 0.35f) * Y, new Vector3(0.95f, 0.70f, 0.65f) * Y);
                    Part(propGrp, "AnvilHorn", PrimitiveType.Cube, ironMat, new Vector3(-0.45f, 0.78f, 0.42f) * Y, new Vector3(1.35f, 0.28f, 0.48f) * Y);
                    Part(propGrp, "RackPostL", PrimitiveType.Cube, woodMat, new Vector3(+0.55f, 0.75f, -0.45f) * Y, new Vector3(0.18f, 1.50f, 0.18f) * Y);
                    Part(propGrp, "RackPostR", PrimitiveType.Cube, woodMat, new Vector3(+0.55f, 0.75f, +0.45f) * Y, new Vector3(0.18f, 1.50f, 0.18f) * Y);
                    Part(propGrp, "ShieldA", PrimitiveType.Cube, goldMat, new Vector3(+0.38f, 0.92f, -0.18f) * Y, new Vector3(0.16f, 1.32f, 0.85f) * Y, Quaternion.Euler(0f, 15f, -12f));
                    Part(propGrp, "ShieldB", PrimitiveType.Cube, ironMat, new Vector3(+0.62f, 0.86f, +0.26f) * Y, new Vector3(0.16f, 1.24f, 0.80f) * Y, Quaternion.Euler(0f, -18f, +10f));
                    Part(propGrp, "CampPole", PrimitiveType.Cylinder, woodMat, new Vector3(+0.75f, 1.50f, -0.45f) * Y, new Vector3(0.11f, 1.50f, 0.11f) * Y);
                    MeshPart(propGrp, "CampFlag", bannerCloth, altarBannerMat, new Vector3(+0.75f, 2.25f, 0.25f) * Y);
                }
                mav.runes.Add(new MobaArenaView.RuneVisual { id = id, propGroup = propGrp, restLocalPos = propGrp.localPosition });
            }
            BuildSupplyCamp("haste", BoardMap.MobaHasteRunePos, true);
            BuildSupplyCamp("shield", BoardMap.MobaShieldRunePos, false);

            AssetDatabase.SaveAssets();
            Debug.Log("[MobaArenaBuilder] 1.4× 纯中世纪战争 MOBA 沙盘（8箭楼巨弩塔+2实体主堡+10石砖矮墙+8灌木丛+中央战旗高台+双补给营，100% 去水晶化）已重建");
            return root;
        }

        // ── 网格资产持久化与构造助手 ──────────────────────────────────────

        static void SaveAssetMesh(Mesh m, string name)
        {
            string path = $"{MeshDir}/{name}.asset";
            if (System.IO.File.Exists(path)) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(m, path);
        }

        static Mesh CreateWorldUVBox(Vector3 sizeYards, float yardsPerTile, float Y)
        {
            float hx = sizeYards.x * 0.5f * Y, hy = sizeYards.y * 0.5f * Y, hz = sizeYards.z * 0.5f * Y;
            float ux = Mathf.Max(0.25f, sizeYards.x / yardsPerTile);
            float uy = Mathf.Max(0.25f, sizeYards.y / yardsPerTile);
            float uz = Mathf.Max(0.25f, sizeYards.z / yardsPerTile);

            var verts = new List<Vector3>(24);
            var norms = new List<Vector3>(24);
            var uvs = new List<Vector2>(24);
            var tris = new List<int>(36);

            AddQuad(verts, norms, uvs, tris, new(+hx, -hy, +hz), new(+hx, +hy, +hz), new(-hx, +hy, +hz), new(-hx, -hy, +hz), Vector3.forward, ux, uy);
            AddQuad(verts, norms, uvs, tris, new(-hx, -hy, -hz), new(-hx, +hy, -hz), new(+hx, +hy, -hz), new(+hx, -hy, -hz), Vector3.back, ux, uy);
            AddQuad(verts, norms, uvs, tris, new(+hx, -hy, -hz), new(+hx, +hy, -hz), new(+hx, +hy, +hz), new(+hx, -hy, +hz), Vector3.right, uz, uy);
            AddQuad(verts, norms, uvs, tris, new(-hx, -hy, +hz), new(-hx, +hy, +hz), new(-hx, +hy, -hz), new(-hx, -hy, -hz), Vector3.left, uz, uy);
            AddQuad(verts, norms, uvs, tris, new(-hx, +hy, -hz), new(-hx, +hy, +hz), new(+hx, +hy, +hz), new(+hx, +hy, -hz), Vector3.up, ux, uz);
            AddQuad(verts, norms, uvs, tris, new(-hx, -hy, +hz), new(-hx, -hy, -hz), new(+hx, -hy, -hz), new(+hx, -hy, +hz), Vector3.down, ux, uz);

            var mesh = new Mesh { name = "WorldUVBox" };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh CreateOctagonPrismMesh(float rBotYards, float rTopYards, float heightYards, float yardsPerTile, float Y)
        {
            float rb = rBotYards * Y, rt = rTopYards * Y, hy = heightYards * 0.5f * Y;
            float perim = Mathf.PI * (rBotYards + rTopYards);
            float uTile = Mathf.Max(0.25f, perim / 8f / yardsPerTile);
            float vTile = Mathf.Max(0.25f, heightYards / yardsPerTile);
            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            Vector3[] bot = new Vector3[8], top = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                float a = (i + 0.5f) * (Mathf.PI * 2f / 8f);
                bot[i] = new Vector3(Mathf.Cos(a) * rb, -hy, Mathf.Sin(a) * rb);
                top[i] = new Vector3(Mathf.Cos(a) * rt, +hy, Mathf.Sin(a) * rt);
            }
            for (int i = 0; i < 8; i++)
            {
                int j = (i + 1) % 8;
                Vector3 outN = ((bot[i] + bot[j]) * 0.5f);
                outN.y = 0f;
                outN.Normalize();
                AddQuad(verts, norms, uvs, tris, bot[j], top[j], top[i], bot[i], outN, uTile, vTile);
            }
            // 顶面与底面扇形封口
            int tCenter = verts.Count;
            verts.Add(new Vector3(0f, hy, 0f)); norms.Add(Vector3.up); uvs.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i < 8; i++)
            {
                verts.Add(top[i]); norms.Add(Vector3.up);
                uvs.Add(new Vector2(0.5f + top[i].x / (rt * 2.2f), 0.5f + top[i].z / (rt * 2.2f)));
            }
            for (int i = 0; i < 8; i++)
            {
                int j = (i + 1) % 8;
                tris.Add(tCenter); tris.Add(tCenter + 1 + j); tris.Add(tCenter + 1 + i);
            }
            int bCenter = verts.Count;
            verts.Add(new Vector3(0f, -hy, 0f)); norms.Add(Vector3.down); uvs.Add(new Vector2(0.5f, 0.5f));
            for (int i = 0; i < 8; i++)
            {
                verts.Add(bot[i]); norms.Add(Vector3.down);
                uvs.Add(new Vector2(0.5f + bot[i].x / (rb * 2.2f), 0.5f + bot[i].z / (rb * 2.2f)));
            }
            for (int i = 0; i < 8; i++)
            {
                int j = (i + 1) % 8;
                tris.Add(bCenter); tris.Add(bCenter + 1 + i); tris.Add(bCenter + 1 + j);
            }
            var mesh = new Mesh { name = "OctagonPrism" };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh CreatePagodaRoofMesh(float baseW, float baseD, float height, float Y)
        {
            float bw = baseW * 0.5f * Y, bd = baseD * 0.5f * Y;
            float mw = bw * 0.58f, md = bd * 0.58f;
            float tw = bw * 0.14f, td = bd * 0.14f;
            float y0 = 0f, yMid = height * 0.36f * Y, yTop = height * Y;

            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            Vector3[] r0 = { new(-bw, y0, +bd), new(+bw, y0, +bd), new(+bw, y0, -bd), new(-bw, y0, -bd) };
            Vector3[] r1 = { new(-mw, yMid, +md), new(+mw, yMid, +md), new(+mw, yMid, -md), new(-mw, yMid, -md) };
            Vector3[] r2 = { new(-tw, yTop, +td), new(+tw, yTop, +td), new(+tw, yTop, -td), new(-tw, yTop, -td) };
            Vector3[] outDir = { Vector3.forward, Vector3.right, Vector3.back, Vector3.left };
            for (int i = 0; i < 4; i++)
            {
                int j = (i + 1) % 4;
                AddQuad(verts, norms, uvs, tris, r0[j], r1[j], r1[i], r0[i], (outDir[i] * 0.72f + Vector3.up * 0.70f).normalized, 2.0f, 0.8f);
                AddQuad(verts, norms, uvs, tris, r1[j], r2[j], r2[i], r1[i], (outDir[i] * 0.85f + Vector3.up * 0.52f).normalized, 1.4f, 1.2f);
            }
            AddQuad(verts, norms, uvs, tris, r2[3], r2[0], r2[1], r2[2], Vector3.up, 0.5f, 0.5f);
            AddQuad(verts, norms, uvs, tris, r0[0], r0[3], r0[2], r0[1], Vector3.down, 2.0f, 2.0f);

            var mesh = new Mesh { name = "PagodaRoof" };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh CreateDiamondCrystalMesh(float radYards, float halfHYards, float Y)
        {
            float r = radYards * Y, hh = halfHYards * Y;
            var top = new Vector3(0f, hh, 0f);
            var bot = new Vector3(0f, -hh, 0f);
            Vector3[] ring = new Vector3[6];
            for (int i = 0; i < 6; i++)
            {
                float a = i * (Mathf.PI * 2f / 6f);
                ring[i] = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
            }
            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            for (int i = 0; i < 6; i++)
            {
                int j = (i + 1) % 6;
                Vector3 outN = ((ring[i] + ring[j]).normalized + Vector3.up * 0.55f).normalized;
                AddTri(verts, norms, uvs, tris, ring[j], top, ring[i], outN);
                Vector3 outB = ((ring[i] + ring[j]).normalized + Vector3.down * 0.55f).normalized;
                AddTri(verts, norms, uvs, tris, ring[i], bot, ring[j], outB);
            }
            var mesh = new Mesh { name = "DiamondCrystal" };
            mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs); mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return mesh;
        }

        static void AddQuad(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris,
            Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Vector3 n, float uScale, float vScale)
        {
            Vector3 geo = Vector3.Cross(v1 - v0, v2 - v0);
            int idx = verts.Count;
            verts.Add(v0); verts.Add(v1); verts.Add(v2); verts.Add(v3);
            for (int k = 0; k < 4; k++) norms.Add(n);
            uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0f, vScale)); uvs.Add(new Vector2(uScale, vScale)); uvs.Add(new Vector2(uScale, 0f));
            if (Vector3.Dot(geo, n) >= 0f) { tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2); tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3); }
            else { tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1); tris.Add(idx); tris.Add(idx + 3); tris.Add(idx + 2); }
        }

        static void AddTri(List<Vector3> verts, List<Vector3> norms, List<Vector2> uvs, List<int> tris,
            Vector3 v0, Vector3 v1, Vector3 v2, Vector3 n)
        {
            Vector3 geo = Vector3.Cross(v1 - v0, v2 - v0);
            int idx = verts.Count;
            verts.Add(v0); verts.Add(v1); verts.Add(v2);
            for (int k = 0; k < 3; k++) norms.Add(n);
            uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(0.5f, 1f)); uvs.Add(new Vector2(1f, 0f));
            if (Vector3.Dot(geo, n) >= 0f) { tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2); }
            else { tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1); }
        }

        static GameObject MeshPart(Transform parent, string name, Mesh mesh, Material mat, Vector3 localPos, Quaternion? localRot = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            if (localRot.HasValue) go.transform.localRotation = localRot.Value;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.On; r.receiveShadows = true;
            return go;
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

        static ParticleSystem MobaParticles(Transform parent, string name, Material mat, int burstCount, float minSize, float speedScale, float Y, float heightYards)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, heightYards, 0f) * Y;
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.playOnAwake = false; main.loop = false; main.duration = 0.6f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.28f, 0.65f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speedScale * 0.5f, speedScale * 1.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(minSize * 0.7f, minSize * 1.4f);
            main.gravityModifier = 0.45f; main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var em = ps.emission; em.rateOverTime = 0; em.SetBursts(new[] { new ParticleSystem.Burst(0f, burstCount) });
            var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.8f * Y;
            var r = go.GetComponent<ParticleSystemRenderer>(); r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.Off;
            return ps;
        }
    }
}
