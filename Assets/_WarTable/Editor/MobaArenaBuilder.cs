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
            System.IO.Directory.CreateDirectory(MeshDir);
            var meshCache = new Dictionary<string, Mesh>();
            const float Y = BoardMap.Yard;

            // 欧美手绘卡通策略材质库（全材质绑定无缝手绘贴图 + WarTable/MiniLit 冷紫蓝暗部规范，杜绝素色塑料感）
            var stoneMat = BoardBuilder.Mat("M_MobaStone", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("Stylized/stylized_flagstone_road");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.88f, 0.84f, 0.76f));
                m.SetColor("_ShadowColor", new Color(0.36f, 0.40f, 0.54f));
                m.SetFloat("_RimStrength", 0.24f);
                m.SetFloat("_Gloss", 0.14f);
            });
            var deckMat = BoardBuilder.Mat("M_MobaDeck", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("Stylized/stylized_flagstone_road");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.95f, 0.90f, 0.82f));
                m.SetColor("_ShadowColor", new Color(0.38f, 0.40f, 0.52f));
                m.SetFloat("_RimStrength", 0.22f);
                m.SetFloat("_Gloss", 0.18f);
            });
            var trimMat = BoardBuilder.Mat("M_MobaTrim", "WarTable/MiniLit", m =>
            {
                var tex = BoardBuilder.Tex("Stylized/stylized_cliff_rock");
                if (tex) { m.SetTexture("_BaseMap", tex); m.SetTextureScale("_BaseMap", Vector2.one); }
                m.SetColor("_BaseColor", new Color(0.84f, 0.80f, 0.75f));
                m.SetColor("_ShadowColor", new Color(0.28f, 0.32f, 0.46f));
                m.SetFloat("_RimStrength", 0.24f);
                m.SetFloat("_Gloss", 0.16f);
            });
            var blueRoofMat = BoardBuilder.Mat("M_MobaBlueRoof", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.18f, 0.46f, 0.86f));
                m.SetColor("_ShadowColor", new Color(0.10f, 0.20f, 0.42f));
                m.SetFloat("_Gloss", 0.32f);
            });
            var redRoofMat = BoardBuilder.Mat("M_MobaRedRoof", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.78f, 0.20f, 0.16f));
                m.SetColor("_ShadowColor", new Color(0.32f, 0.10f, 0.16f));
                m.SetFloat("_Gloss", 0.32f);
            });
            var blueCrystalMat = BoardBuilder.Mat("M_MobaBlueCrystal", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.32f, 0.86f, 1.0f));
                m.SetColor("_EmissionColor", new Color(0.18f, 0.64f, 0.96f));
                m.SetFloat("_Gloss", 0.72f);
            });
            var redCrystalMat = BoardBuilder.Mat("M_MobaRedCrystal", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(1.0f, 0.38f, 0.24f));
                m.SetColor("_EmissionColor", new Color(0.90f, 0.24f, 0.14f));
                m.SetFloat("_Gloss", 0.72f);
            });
            var goldMat = BoardBuilder.Mat("M_MobaGold", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.94f, 0.74f, 0.26f));
                m.SetColor("_ShadowColor", new Color(0.48f, 0.32f, 0.16f));
                m.SetFloat("_Gloss", 0.64f);
            });
            var altarRingMat = BoardBuilder.Mat("M_MobaAltarRing", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.96f, 0.80f, 0.30f));
                m.SetColor("_EmissionColor", new Color(0.66f, 0.48f, 0.16f));
                m.SetFloat("_Gloss", 0.48f);
            });
            var hasteMat = BoardBuilder.Mat("M_MobaHasteRune", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.25f, 0.94f, 0.88f));
                m.SetColor("_EmissionColor", new Color(0.14f, 0.72f, 0.70f));
                m.SetFloat("_Gloss", 0.75f);
            });
            var shieldRuneMat = BoardBuilder.Mat("M_MobaShieldRune", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(1.0f, 0.82f, 0.24f));
                m.SetColor("_EmissionColor", new Color(0.78f, 0.54f, 0.12f));
                m.SetFloat("_Gloss", 0.75f);
            });
            var shieldDomeMat = BoardBuilder.Mat("M_MobaCrystalShield", "Universal Render Pipeline/Unlit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.36f, 0.84f, 1.0f, 0.14f));
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                m.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
                m.SetInt("_ZWrite", 0);
                m.renderQueue = (int)RenderQueue.Transparent;
            });
            mav.beamOursMat = BoardBuilder.Mat("M_MobaBeamOurs", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(0.35f, 0.88f, 1.0f)));
            mav.beamFoeMat = BoardBuilder.Mat("M_MobaBeamFoe", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(1.0f, 0.36f, 0.20f)));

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
            Mesh DiamondMesh(string key, float radiusYards, float halfHeightYards)
            {
                if (meshCache.TryGetValue(key, out var cached)) return cached;
                var m = CreateDiamondCrystalMesh(radiusYards, halfHeightYards, Y);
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

            // 2) 6 座防御外塔（八角石堡魔法晶塔） & 主城水晶（精雕八角阶梯晶座）
            var towerPlinth1 = OctMesh("MobaTower_Plinth1", 2.55f, 2.30f, 0.80f, 3.2f);
            var towerPlinth2 = OctMesh("MobaTower_Plinth2", 2.10f, 1.92f, 0.55f, 3.2f);
            var towerBodyOct = OctMesh("MobaTower_OctBody", 1.72f, 1.46f, 4.30f, 3.0f);
            var towerCrownOct = OctMesh("MobaTower_OctCrown", 1.56f, 1.96f, 0.72f, 3.0f);
            var towerTrimBand = OctMesh("MobaTower_TeamBand", 1.54f, 1.54f, 0.42f, 3.0f);
            var towerMerlon = WorldBox("MobaTower_Merlon", new Vector3(0.75f, 0.56f, 0.52f), 2.4f);

            var crystalTier1 = OctMesh("MobaCrystal_Tier1", 3.25f, 2.95f, 0.85f, 3.2f);
            var crystalTier2 = OctMesh("MobaCrystal_Tier2", 2.45f, 2.20f, 0.70f, 3.2f);
            var crystalClaw = WorldBox("MobaCrystal_Claw", new Vector3(0.68f, 2.85f, 0.68f), 2.8f);
            var crystalOrbMesh = DiamondMesh("MobaCrystal_Diamond", 1.48f, 2.35f);
            var towerOrbMesh = DiamondMesh("MobaTower_Orb", 0.96f, 1.38f);
            var beaconRing = OctMesh("MobaCrystal_Ring", 1.85f, 1.85f, 0.22f, 2.8f);

            var structsRoot = new GameObject("Structures").transform;
            structsRoot.SetParent(root.transform, false);
            foreach (var st in BoardMap.MobaTowers)
            {
                float gy = BoardMap.Height(st.Cx, st.Cz);
                bool blue = st.Team == 0;
                Material teamRoof = blue ? blueRoofMat : redRoofMat;
                Material teamGlow = blue ? blueCrystalMat : redCrystalMat;

                var sg = new GameObject(st.Id).transform;
                sg.SetParent(structsRoot, false);
                sg.localPosition = new Vector3(st.Cx, gy, st.Cz) * Y;

                var sv = new MobaArenaView.StructVisual { id = st.Id, root = sg };
                var intact = new GameObject("IntactGroup");
                intact.transform.SetParent(sg, false);
                sv.intactGroup = intact;

                if (st.IsCrystal)
                {
                    // 主城护盾水晶圣殿：双阶八角雕刻石台 + 金圈 + 四龙爪石柱 + 高透棱晶 + 清透护盾罩
                    MeshPart(intact.transform, "AltarTier1", crystalTier1, trimMat, new Vector3(0f, 0.25f, 0f) * Y);
                    MeshPart(intact.transform, "AltarTier2", crystalTier2, stoneMat, new Vector3(0f, 1.00f, 0f) * Y);
                    Part(intact.transform, "AltarRing", PrimitiveType.Cylinder, goldMat,
                        new Vector3(0f, 1.38f, 0f) * Y, new Vector3(3.8f, 0.14f, 3.8f) * Y);
                    for (int k = 0; k < 4; k++)
                    {
                        float ang = (k * 90f + 45f) * Mathf.Deg2Rad;
                        float px = Mathf.Cos(ang) * 2.10f, pz = Mathf.Sin(ang) * 2.10f;
                        MeshPart(intact.transform, $"Pylon_{k}", crystalClaw, trimMat,
                            new Vector3(px, 2.55f, pz) * Y,
                            Quaternion.Euler(Mathf.Sin(ang) * 16f, k * 90f, -Mathf.Cos(ang) * 16f));
                        MeshPart(intact.transform, $"PylonTip_{k}", beaconRing, goldMat,
                            new Vector3(px * 0.86f, 3.85f, pz * 0.86f) * Y,
                            Quaternion.Euler(Mathf.Sin(ang) * 16f, k * 90f, -Mathf.Cos(ang) * 16f));
                        // 爪尖尺寸缩微一点避免过重
                        intact.transform.Find($"PylonTip_{k}").localScale = new Vector3(0.28f, 0.7f, 0.28f);
                    }
                    var orbGo = MeshPart(intact.transform, "MainCrystal", crystalOrbMesh, teamGlow, new Vector3(0f, 4.95f, 0f) * Y);
                    sv.crystalOrb = orbGo.transform;

                    // 极其通透的水晶能源光盾，不遮掩内部棱晶色彩
                    var dome = Part(intact.transform, "ShieldDome", PrimitiveType.Sphere, shieldDomeMat,
                        new Vector3(0f, 4.45f, 0f) * Y, Vector3.one * (5.6f * Y));
                    dome.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                    sv.shieldDome = dome;

                    // 基地前双烽火盆底座（青石+金盆）
                    float brazDirZ = blue ? -4.2f : 4.2f;
                    foreach (float sx in new[] { -3.8f, 3.8f })
                    {
                        var braz = new GameObject($"MobaBrazier_{(blue ? "B" : "R")}_{(sx < 0 ? "L" : "R")}").transform;
                        braz.SetParent(sg, false);
                        braz.localPosition = new Vector3(sx, 0f, brazDirZ) * Y;
                        MeshPart(braz, "Pedestal", OctMesh("Braz_Ped", 0.58f, 0.48f, 1.05f, 2.0f), trimMat, new Vector3(0f, 0.50f, 0f) * Y);
                        Part(braz, "Bowl", PrimitiveType.Cylinder, goldMat, new Vector3(0f, 1.12f, 0f) * Y, new Vector3(1.12f, 0.22f, 1.12f) * Y);
                    }
                }
                else
                {
                    // 防御外塔：两阶八角石基 + 收分八角砖塔 + 阵营护带 + 悬挑八角垛口台 + 4金爪柱 + 悬浮大魔晶
                    MeshPart(intact.transform, "TowerPlinth1", towerPlinth1, trimMat, new Vector3(0f, 0.25f, 0f) * Y);
                    MeshPart(intact.transform, "TowerPlinth2", towerPlinth2, stoneMat, new Vector3(0f, 0.90f, 0f) * Y);
                    MeshPart(intact.transform, "TowerBody", towerBodyOct, stoneMat, new Vector3(0f, 3.30f, 0f) * Y);
                    MeshPart(intact.transform, "TeamCollar", towerTrimBand, teamRoof, new Vector3(0f, 5.20f, 0f) * Y);
                    MeshPart(intact.transform, "TowerCrown", towerCrownOct, trimMat, new Vector3(0f, 5.75f, 0f) * Y);
                    for (int k = 0; k < 8; k++)
                    {
                        float ang = k * 45f * Mathf.Deg2Rad;
                        float rM = 1.72f;
                        MeshPart(intact.transform, $"TMerlon_{k}", towerMerlon, stoneMat,
                            new Vector3(Mathf.Cos(ang) * rM, 6.32f, Mathf.Sin(ang) * rM) * Y,
                            Quaternion.Euler(0f, -k * 45f + 90f, 0f));
                    }
                    // 4 根内倾金铜小支爪托住悬浮能量晶体
                    for (int k = 0; k < 4; k++)
                    {
                        float ang = (k * 90f + 45f) * Mathf.Deg2Rad;
                        Part(intact.transform, $"Strut_{k}", PrimitiveType.Cube, goldMat,
                            new Vector3(Mathf.Cos(ang) * 1.15f, 6.85f, Mathf.Sin(ang) * 1.15f) * Y,
                            new Vector3(0.24f, 1.45f, 0.24f) * Y,
                            Quaternion.Euler(-Mathf.Sin(ang) * 24f, 0f, Mathf.Cos(ang) * 24f));
                    }
                    Part(intact.transform, "CrystalSocket", PrimitiveType.Cylinder, teamRoof,
                        new Vector3(0f, 6.20f, 0f) * Y, new Vector3(2.2f, 0.16f, 2.2f) * Y);
                    var orbGo = MeshPart(intact.transform, "TowerCrystal", towerOrbMesh, teamGlow, new Vector3(0f, 7.85f, 0f) * Y);
                    sv.crystalOrb = orbGo.transform;
                }

                // 坍塌废墟碎片（初态隐藏）
                var rubble = new GameObject("RubbleGroup");
                rubble.transform.SetParent(sg, false);
                var rnd = new System.Random(st.Id.GetHashCode());
                var debMesh = WorldBox("MobaDebris_Cube", new Vector3(1.1f, 0.52f, 0.85f), 2.2f);
                for (int r = 0; r < 10; r++)
                {
                    float a = r * 0.628f + (float)rnd.NextDouble() * 0.4f;
                    float dist = (float)rnd.NextDouble() * st.Radius * 0.85f;
                    var dg = MeshPart(rubble.transform, $"Debris_{r}", debMesh, r % 3 == 0 ? trimMat : stoneMat,
                        new Vector3(Mathf.Cos(a) * dist, 0.24f + (r % 3) * 0.12f, Mathf.Sin(a) * dist) * Y,
                        Quaternion.Euler((float)rnd.NextDouble() * 25f, (float)rnd.NextDouble() * 360f, (float)rnd.NextDouble() * 25f));
                    dg.transform.localScale = new Vector3(0.85f + (float)rnd.NextDouble() * 0.55f, 0.8f, 0.8f + (float)rnd.NextDouble() * 0.4f);
                }
                rubble.SetActive(false);
                sv.rubbleGroup = rubble;

                // 建筑头顶 3D 血条（仅掉血时显现）
                float barY = st.IsCrystal ? 7.8f : 9.6f;
                var barRoot = new GameObject("StructHpBar").transform;
                barRoot.SetParent(sg, false);
                barRoot.localPosition = new Vector3(0f, barY, 0f) * Y;
                var bgMat = BoardBuilder.Mat("M_GateHpBg", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(0.10f, 0.08f, 0.08f)));
                var fillMat = BoardBuilder.Mat("M_GateHpFill", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(0.28f, 0.88f, 0.36f)));
                Part(barRoot, "Bg", PrimitiveType.Cube, bgMat, Vector3.zero, new Vector3(4.6f, 0.42f, 0.16f) * Y);
                var fill = Part(barRoot, "Fill", PrimitiveType.Cube, fillMat, new Vector3(0f, 0f, 0.05f) * Y, new Vector3(4.36f, 0.28f, 0.16f) * Y);
                sv.hpBarRoot = barRoot;
                sv.hpBarFill = fill.transform;
                sv.hpFillRenderer = fill.GetComponent<Renderer>();
                barRoot.gameObject.SetActive(false);

                // 受击与摧毁粒子
                var sparkMat = BoardBuilder.Mat("M_GateSparks", "Universal Render Pipeline/Unlit", m => m.SetColor("_BaseColor", new Color(1.0f, 0.76f, 0.22f)));
                sv.hitBurst = MobaParticles(sg, "HitBurst", sparkMat, 14, 0.0032f, 0.05f, Y, 3.2f);
                sv.destroyBurst = MobaParticles(sg, "DestroyBurst", stoneMat, 32, 0.0055f, 0.085f, Y, 2.2f);
                mav.structures.Add(sv);
            }

            // 3) 8 块欧美手绘 P2 灌木群落伏击草丛（实景 Bush_A.prefab 多株围合，告别塑料圆球与绿色大圆饼！）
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
                    // 中心 1 株茂盛主灌木 + 外环 6 株错落叶丛 + 2 枚边缘点缀苔石，自然标记 3.6 码伏击边缘
                    float[,] ringOffsets =
                    {
                        { 0.0f, 0.0f, 1.32f },
                        { 2.1f, 0.6f, 1.05f },
                        { 0.8f, 2.2f, 1.10f },
                        { -1.8f, 1.4f, 1.02f },
                        { -2.2f, -0.8f, 1.08f },
                        { -0.6f, -2.2f, 1.04f },
                        { 1.9f, -1.5f, 0.96f },
                    };
                    for (int k = 0; k < ringOffsets.GetLength(0); k++)
                    {
                        float ox = ringOffsets[k, 0] + ((float)bRnd.NextDouble() - 0.5f) * 0.45f;
                        float oz = ringOffsets[k, 1] + ((float)bRnd.NextDouble() - 0.5f) * 0.45f;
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
                        for (int rk = 0; rk < 2; rk++)
                        {
                            float ang = rk * 2.9f + (float)bRnd.NextDouble();
                            float ox = Mathf.Cos(ang) * 2.75f, oz = Mathf.Sin(ang) * 2.75f;
                            float wy = BoardMap.Height(bp.x + ox, bp.y + oz) - BoardMap.Height(bp.x, bp.y) - 0.10f;
                            var rGo = (GameObject)PrefabUtility.InstantiatePrefab(smallRockPf, bg);
                            rGo.name = $"BushRock_{rk}";
                            rGo.transform.localPosition = new Vector3(ox, wy, oz) * Y;
                            rGo.transform.localRotation = Quaternion.Euler(0f, (float)bRnd.NextDouble() * 360f, 0f);
                            rGo.transform.localScale = Vector3.one * 0.65f;
                        }
                    }
                }
                else
                {
                    for (int k = 0; k < 8; k++)
                    {
                        float ang = k * (Mathf.PI * 2f / 8f);
                        float dist = k == 0 ? 0f : 2.1f;
                        Part(bg, $"Tuft_{k}", PrimitiveType.Sphere, bushFallbackMat,
                            new Vector3(Mathf.Cos(ang) * dist, 0.7f, Mathf.Sin(ang) * dist) * Y,
                            new Vector3(2.2f, 1.6f, 2.2f) * Y);
                    }
                }
            }

            // 4) 中央战魂圣泉祭坛（(0,0)）与东西双神符祭台（(±12.5, 0)）
            {
                float ay = BoardMap.Height(BoardMap.MobaAltarPos.x, BoardMap.MobaAltarPos.y);
                var altar = new GameObject("WarAltar").transform;
                altar.SetParent(root.transform, false);
                altar.localPosition = new Vector3(BoardMap.MobaAltarPos.x, ay, BoardMap.MobaAltarPos.y) * Y;

                MeshPart(altar, "AltarStep1", OctMesh("Altar_Step1", 5.05f, 4.65f, 0.42f, 3.6f), trimMat, new Vector3(0f, 0.16f, 0f) * Y);
                MeshPart(altar, "AltarStep2", OctMesh("Altar_Step2", 3.65f, 3.35f, 0.34f, 3.2f), deckMat, new Vector3(0f, 0.42f, 0f) * Y);
                var ring = Part(altar, "AltarGlowRing", PrimitiveType.Cylinder, altarRingMat,
                    new Vector3(0f, 0.58f, 0f) * Y, new Vector3(5.4f, 0.08f, 5.4f) * Y);
                mav.altarRingRenderer = ring.GetComponent<Renderer>();

                var obeliskMesh = WorldBox("Altar_Obelisk", new Vector3(0.76f, 2.65f, 0.76f), 2.4f);
                var obeliskCap = RoofMesh("Altar_ObeliskCap", 0.92f, 0.92f, 0.65f);
                for (int i = 0; i < 4; i++)
                {
                    float ang = (i * 90f + 45f) * Mathf.Deg2Rad;
                    float ox = Mathf.Cos(ang) * 4.35f, oz = Mathf.Sin(ang) * 4.35f;
                    MeshPart(altar, $"Obelisk_{i}", obeliskMesh, trimMat, new Vector3(ox, 1.55f, oz) * Y);
                    MeshPart(altar, $"ObeliskCap_{i}", obeliskCap, goldMat, new Vector3(ox, 2.86f, oz) * Y);
                }
                var aCrys = MeshPart(altar, "AltarSpiritCrystal", crystalOrbMesh, goldMat, new Vector3(0f, 2.85f, 0f) * Y);
                mav.altarCrystal = aCrys.transform;
            }

            // 河道双神符祭台（八角雕刻石台 + 金圈符文盘 + 悬浮能量神符）
            var runeOrbMesh = DiamondMesh("MobaRune_Orb", 0.92f, 1.40f);
            var runePedBase = OctMesh("MobaRune_PedBase", 1.72f, 1.45f, 0.38f, 2.6f);
            var runePedTop = OctMesh("MobaRune_PedTop", 1.25f, 1.12f, 0.24f, 2.4f);
            void BuildRune(string id, Vector2 pos, Material mat)
            {
                float ry = BoardMap.Height(pos.x, pos.y);
                var rg = new GameObject($"Rune_{id}").transform;
                rg.SetParent(root.transform, false);
                rg.localPosition = new Vector3(pos.x, ry, pos.y) * Y;
                MeshPart(rg, "Pedestal1", runePedBase, trimMat, new Vector3(0f, 0.14f, 0f) * Y);
                MeshPart(rg, "Pedestal2", runePedTop, stoneMat, new Vector3(0f, 0.38f, 0f) * Y);
                Part(rg, "RuneHaloDisc", PrimitiveType.Cylinder, mat, new Vector3(0f, 0.52f, 0f) * Y, new Vector3(1.65f, 0.04f, 1.65f) * Y);
                var orb = MeshPart(rg, "Orb", runeOrbMesh, mat, new Vector3(0f, 2.05f, 0f) * Y);
                mav.runes.Add(new MobaArenaView.RuneVisual { id = id, orb = orb.transform, restLocalPos = orb.transform.localPosition });
            }
            BuildRune("haste", BoardMap.MobaHasteRunePos, hasteMat);
            BuildRune("shield", BoardMap.MobaShieldRunePos, shieldRuneMat);

            AssetDatabase.SaveAssets();
            Debug.Log("[MobaArenaBuilder] MOBA 双路策略沙盘（4外塔+2护盾水晶+10隔墙+8草丛+圣泉祭坛+双神符，网格已持久化）已重建");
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
