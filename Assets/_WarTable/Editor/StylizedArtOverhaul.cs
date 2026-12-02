using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 欧美卡通奇幻手办风（1A+）全套美术升级一键应用脚本：
    ///   - 不改变任何玩法规则与战斗数值；
    ///   - 统一刷新 BoardLook 全局调色、主光 Sun 与三色天光、棋子底座/材质、温润胡桃木与鎏金沙盘框、封面灯光与 SkyUltimate 切片绑定。
    /// </summary>
    public static class StylizedArtOverhaul
    {
        [MenuItem("WarTable/海外风格工具/一键应用欧美卡通奇幻美术升级 (1A+)")]
        public static void ApplyAll()
        {
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);

            // 1. 激活或更新 BoardLook 欧美卡通全局调色参数
            var board = GameObject.Find(BoardBuilder.Root);
            if (board)
            {
                var look = board.GetComponent<BoardLook>() ?? board.AddComponent<BoardLook>();
                look.stylizedCartoon = 1f;
                look.dryBrush = 0.15f;
                look.rim = 0.42f;
                look.ambient = 0.78f;
                look.saturation = 1.15f;
                look.brightness = 1.01f;
                look.textureContrast = 1.14f;
                look.Apply();
                EditorUtility.SetDirty(look);
            }

            // 2. 更新主光 Sun 与三色环境光（暖阳高光 + 清透冷紫蓝阴面）
            var sunGo = GameObject.Find("Sun");
            var sun = sunGo ? sunGo.GetComponent<Light>() : null;
            if (sun)
            {
                sun.intensity = 1.38f;
                sun.color = new Color(1f, 0.95f, 0.84f);
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = 0.62f;
                sun.transform.rotation = Quaternion.LookRotation(new Vector3(-0.45f, -0.78f, -0.55f));
                EditorUtility.SetDirty(sun);
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.68f, 0.78f, 0.92f);
            RenderSettings.ambientEquatorColor = new Color(0.64f, 0.61f, 0.56f);
            RenderSettings.ambientGroundColor = new Color(0.38f, 0.34f, 0.30f);

            // 3. 刷新沙盘框架与鎏金包角、地形与水体、以及精致烤漆底座
            var (frameMain, frameBand) = BoardBuilder.FrameMats();
            var frameGo = board ? board.transform.Find("Frame") : null;
            if (frameGo)
            {
                var fmr = frameGo.GetComponent<MeshRenderer>();
                if (fmr) { fmr.sharedMaterials = new[] { frameMain, frameBand }; EditorUtility.SetDirty(fmr); }
            }
            BoardBuilder.Mat("M_Brass", "WarTable/MiniLit", mm =>
            {
                mm.SetColor("_BaseColor", new Color(0.96f, 0.76f, 0.34f));
                mm.SetFloat("_Gloss", 0.72f); mm.SetFloat("_GlossSize", 64f); mm.SetFloat("_RimStrength", 0.48f);
            });

            BoardBuilder.Mat("M_RiverWater", "WarTable/ResinWater", mm =>
            {
                mm.SetColor("_ShallowColor", new Color(0.28f, 0.82f, 0.90f, 0.48f));
                mm.SetColor("_DeepColor", new Color(0.07f, 0.36f, 0.60f, 0.88f));
                mm.SetColor("_SkyColor", new Color(0.84f, 0.94f, 1.0f, 1f));
                mm.SetColor("_FoamColor", new Color(0.96f, 0.98f, 0.95f, 1f));
                mm.SetFloat("_Gloss", 190f);
                mm.SetFloat("_RippleStrength", 0.28f);
            });

            // 地形材质默认层也顺手拉亮为明快奇幻草地基调
            var mTerrain = AssetDatabase.LoadAssetAtPath<Material>("Assets/_WarTable/Art/Materials/M_Terrain.mat");
            if (mTerrain)
            {
                mTerrain.SetColor("_GrassColor", new Color(0.74f, 0.90f, 0.52f));
                mTerrain.SetColor("_GrassColor2", new Color(0.94f, 0.96f, 0.58f));
                mTerrain.SetColor("_DryColor", new Color(0.98f, 0.90f, 0.64f));
                mTerrain.SetColor("_DirtColor", new Color(1.04f, 0.96f, 0.84f));
                mTerrain.SetColor("_RockColor", new Color(0.76f, 0.80f, 0.88f));
                mTerrain.SetColor("_SandColor", new Color(0.98f, 0.92f, 0.76f));
                mTerrain.SetColor("_ShadowColor", new Color(0.42f, 0.48f, 0.66f));
                EditorUtility.SetDirty(mTerrain);
            }

            // 精致烤漆底座（深海蓝 / 勃艮第暗红金属烤漆斜边 + 融草底台，彻底摆脱纯色塑料片感）
            BoardBuilder.Mat("M_BaseTop", "WarTable/MiniLit", m =>
            {
                m.SetTexture("_BaseMap", BoardBuilder.Tex("grass_turf") ?? BoardBuilder.Tex("grass_flock"));
                m.SetColor("_BaseColor", new Color(0.68f, 0.78f, 0.50f));
                m.SetFloat("_Gloss", 0.03f);
            });
            BoardBuilder.Mat("M_BaseRimBlue", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.11f, 0.25f, 0.56f));
                m.SetColor("_RimColor", new Color(0.98f, 0.85f, 0.42f));
                m.SetFloat("_Gloss", 0.48f); m.SetFloat("_GlossSize", 58f); m.SetFloat("_RimStrength", 0.44f);
            });
            BoardBuilder.Mat("M_BaseRimRed", "WarTable/MiniLit", m =>
            {
                m.SetColor("_BaseColor", new Color(0.58f, 0.14f, 0.12f));
                m.SetColor("_RimColor", new Color(1.0f, 0.66f, 0.30f));
                m.SetFloat("_Gloss", 0.48f); m.SetFloat("_GlossSize", 58f); m.SetFloat("_RimStrength", 0.44f);
            });

            // 4. 批量刷新全库 MiniLit 材质（保持原有纹理与染色，仅注入欧美手办高光、边缘光与冷紫蓝暗面规范）
            var miniLitSh = Shader.Find("WarTable/MiniLit");
            string[] matGuids = AssetDatabase.FindAssets("t:Material", new[] { "Assets/_WarTable/Art/Materials" });
            int updatedCount = 0;
            foreach (string guid in matGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!m || m.shader != miniLitSh) continue;
                BoardBuilder.Look(m);
                EditorUtility.SetDirty(m);
                updatedCount++;
            }

            // 5. 确保中古帅旗材质完整（防止 swapMed 中缺失或贴图异常导致黑旗）
            FixBannerMaterial("Assets/_WarTable/Art/Materials/M_Standard_kingdom.mat", "standard_kingdom", new Color(0.14f, 0.38f, 0.86f));
            FixBannerMaterial("Assets/_WarTable/Art/Materials/M_Standard_clan.mat", "standard_clan", new Color(0.82f, 0.18f, 0.14f));
            if (board)
            {
                var el = board.GetComponentInChildren<EraLook>(true);
                if (el != null && el.swapMed != null)
                {
                    foreach (var m in el.swapMed)
                    {
                        if (!m || !m.shader || m.shader.name != "WarTable/FlagWave") continue;
                        if (m.GetTexture("_BaseMap") == null)
                        {
                            string fb = m.name.Contains("clan") || m.name.Contains("forge") ? "standard_clan" : "standard_kingdom";
                            m.SetTexture("_BaseMap", BoardBuilder.Tex(fb));
                        }
                        m.SetColor("_BaseColor", Color.white);
                        m.SetFloat("_Ambient", 0.68f);
                        m.SetColor("_ShadowColor", new Color(0.42f, 0.46f, 0.62f));
                        EditorUtility.SetDirty(m);
                    }
                }
            }

            // 6. 封面氛围、MenuCover 罩子透亮感与 TitanBackdrop 远景压阵调整
            var cover = GameObject.Find(CoverBuilder.Root);
            if (cover)
            {
                var mc = cover.GetComponent<MenuCover>();
                if (mc) { mc.dim = 0.68f; EditorUtility.SetDirty(mc); }

                foreach (var l in cover.GetComponentsInChildren<Light>(true))
                {
                    if (l.name == "Key") { l.color = new Color(1f, 0.88f, 0.68f); l.intensity = 2.05f; EditorUtility.SetDirty(l); }
                    else if (l.name == "Rim") { l.color = new Color(0.45f, 0.84f, 1f); l.intensity = 1.15f; EditorUtility.SetDirty(l); }
                }

                var tb = cover.GetComponentInChildren<TitanBackdrop>(true);
                if (tb)
                {
                    tb.distance = 13.5f;
                    tb.height = 8.6f;
                    tb.sideOffset = 2.0f;
                    tb.yaw = 18f;
                    tb.keyIntensity = 185f;
                    tb.rimIntensity = 140f;
                    tb.fillIntensity = 62f;
                    tb.glowColor = new Color(0.45f, 1.55f, 1.95f);
                    EditorUtility.SetDirty(tb);
                }
            }

            // 7. 确保 WarGame 绑定 SkyUltimateSpectacle（供大招触发与 U 键演示）
            var wg = Object.FindObjectsByType<WarGame>(FindObjectsInactive.Include).FirstOrDefault();
            if (wg && !wg.skyUltimate)
            {
                var su = wg.GetComponentInChildren<SkyUltimateSpectacle>(true);
                if (!su)
                {
                    var go = new GameObject("SkyUltimateSpectacle");
                    go.transform.SetParent(wg.transform, false);
                    su = go.AddComponent<SkyUltimateSpectacle>();
                }
                wg.skyUltimate = su;
                EditorUtility.SetDirty(wg);
            }

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            Debug.Log($"[StylizedArtOverhaul] 欧美卡通奇幻手办美术升级完成：共刷新 {updatedCount} 枚 MiniLit 材质、边框、水体、底座与封面布光。");
        }

        [MenuItem("WarTable/海外风格工具/重建欧美卡通标杆切片 (双英雄+双武器+城堡)")]
        public static void RebuildHeroSlice()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);

            // 1. 刷新标杆武器、角色贴图材质并套用欧美卡通标准
            string[] heroIds = { "kd_guard", "cl_guardian" };
            string[] propIds = { "arming_sword", "clan_axe" };
            foreach (string pid in propIds)
                RefreshDemoMaterial("props", pid);
            foreach (string hid in heroIds)
                RefreshDemoMaterial("troops", hid);

            // 2. 重建两个主力英雄预制体（保留原有 .prefab GUID 不破引用），自动跑 SnapToPalm + Socket + 注入 FigureHandIK
            foreach (string hid in heroIds)
            {
                var pf = DemoFigures.Build(hid);
                if (!pf)
                {
                    Debug.LogWarning($"[StylizedArtOverhaul] 重建 {hid} 预制体失败");
                    continue;
                }
                string pfPath = DemoFigures.PrefabPath(hid, null);
                var editRoot = PrefabUtility.LoadPrefabContents(pfPath);
                try
                {
                    var rig = editRoot.GetComponent<FigureRig>();
                    if (rig)
                    {
                        rig.EnsureSockets();
                        if (rig.rider)
                        {
                            var ik = rig.rider.GetComponent<FigureHandIK>() ?? rig.rider.gameObject.AddComponent<FigureHandIK>();
                            ik.shoulderAbduct = hid == "cl_guardian" ? 12f : 9f;
                            ik.shoulderForward = 5f;
                            ik.twoHandGripWeight = 0.68f;
                            ik.maxHeadLookDeg = 22f;
                        }
                    }
                    PrefabUtility.SaveAsPrefabAsset(editRoot, pfPath);
                }
                finally { PrefabUtility.UnloadPrefabContents(editRoot); }
                Debug.Log($"[StylizedArtOverhaul] 已重建并装配欧美卡通英雄标杆: {hid}");
            }

            // 3. 重新从 lod0..2.fbx 构建卡通哨塔城堡 Watchtower_Ruin.prefab 的 LOD 层级与新 M_Watchtower_Ruin 材质
            // （必须重建 Mesh 引用，避免替换 FBX 后因网格对象 UUID 变更导致原 Prefab MeshFilter 丢失）
            var wtMat = BoardBuilder.Mat("M_Watchtower_Ruin", "WarTable/MiniLit", m =>
            {
                var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_WarTable/Art/Models/P2/Watchtower_Ruin/albedo.png");
                if (albedo) m.SetTexture("_BaseMap", albedo);
                m.SetColor("_BaseColor", Color.white);
                m.SetFloat("_Gloss", 0.16f);
                m.SetFloat("_RimStrength", 0.28f);
            });
            string wtPfPath = $"{WTArt.PrefabDir}/Watchtower_Ruin.prefab";
            if (AssetDatabase.LoadAssetAtPath<GameObject>(wtPfPath))
            {
                var wtEdit = PrefabUtility.LoadPrefabContents(wtPfPath);
                try
                {
                    for (int i = wtEdit.transform.childCount - 1; i >= 0; i--)
                        Object.DestroyImmediate(wtEdit.transform.GetChild(i).gameObject);

                    var lods = new System.Collections.Generic.List<LOD>();
                    var lh = (float[])WTArt.LodHeights.Clone();
                    int maxLod = WTArt.MaxLod.TryGetValue("Watchtower_Ruin", out var ml) ? ml : 2;
                    lh[maxLod] = 0.0005f;
                    Bounds b = default;
                    bool hasB = false;

                    for (int i = 0; i <= maxLod; i++)
                    {
                        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.P2Dst}/Watchtower_Ruin/lod{i}.fbx");
                        if (!fbx) continue;
                        var inst = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
                        PrefabUtility.UnpackPrefabInstance(inst, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                        inst.name = "LOD" + i;
                        inst.transform.SetParent(wtEdit.transform, false);
                        // 场景中该塔实例旋转约 200°；令正门在 Prefab 本地朝 -Z（绕 Y 转 180°），最终在场景中正门正好斜朝玩家与主战场方向 (+20°)
                        inst.transform.localRotation = Quaternion.Euler(0, 180f, 0) * inst.transform.localRotation;
                        inst.transform.localPosition = Quaternion.Euler(0, 180f, 0) * inst.transform.localPosition;
                        var rs = inst.GetComponentsInChildren<Renderer>(true);
                        foreach (var r in rs)
                        {
                            r.sharedMaterial = wtMat;
                            if (!hasB) { b = r.bounds; hasB = true; }
                            else if (i == 0) b.Encapsulate(r.bounds);
                        }
                        lods.Add(new LOD(lh[i], rs));
                    }

                    if (hasB)
                    {
                        float s0 = 0.095f / Mathf.Max(b.size.y, 1e-4f);
                        foreach (Transform c in wtEdit.transform)
                        {
                            c.localScale *= s0;
                            c.localPosition = (c.localPosition - new Vector3(b.center.x, b.min.y, b.center.z)) * s0;
                        }
                        var lg = wtEdit.GetComponent<LODGroup>() ?? wtEdit.AddComponent<LODGroup>();
                        lg.SetLODs(lods.ToArray());
                        lg.RecalculateBounds();
                        Debug.Log($"[StylizedArtOverhaul] Watchtower_Ruin 重建完成: bounds={b.size}, s0={s0:F4}, lods={lods.Count}");
                    }

                    PrefabUtility.SaveAsPrefabAsset(wtEdit, wtPfPath);
                }
                finally { PrefabUtility.UnloadPrefabContents(wtEdit); }
            }

            // 4. 更新场景中的沙盘兵阵预览
            var board = GameObject.Find(BoardBuilder.Root);
            if (board)
            {
                var look = board.GetComponent<BoardLook>();
                if (look) look.Apply();
                var oldArm = board.transform.Find(ArmyPreview.Root);
                if (oldArm) Object.DestroyImmediate(oldArm.gameObject);
                ArmyPreview.Build();
            }

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
            Debug.Log("[StylizedArtOverhaul] 5 件标杆切片（双英雄 + 双武器 + 哨塔城堡）已全部装配就绪。");
        }

        static void RefreshDemoMaterial(string kind, string name)
        {
            string texDir = $"{DemoFigures.Dir}/{kind}/{name}_tex";
            Texture2D tex = null;
            if (System.IO.Directory.Exists(texDir))
            {
                tex = System.IO.Directory.GetFiles(texDir, "*.png")
                    .OrderByDescending(System.IO.File.GetLastWriteTimeUtc)
                    .Select(p => AssetDatabase.LoadAssetAtPath<Texture2D>(p.Replace('\\', '/')))
                    .FirstOrDefault(t => t);
            }
            BoardBuilder.Mat($"M_Demo_{name}", "WarTable/MiniLit", m =>
            {
                if (tex) m.SetTexture("_BaseMap", tex);
                m.SetColor("_BaseColor", Color.white);
                m.SetFloat("_UseVertexColor", 0);
                m.SetFloat("_Gloss", 0.18f);
                m.SetFloat("_RimStrength", 0.30f);
            });
        }

        static void FixBannerMaterial(string matPath, string texName, Color fallbackCol)
        {
            var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (!m) return;
            var tex = BoardBuilder.Tex(texName);
            if (tex) m.SetTexture("_BaseMap", tex);
            m.SetColor("_BaseColor", tex ? Color.white : fallbackCol);
            m.SetFloat("_Ambient", 0.68f);
            m.SetColor("_ShadowColor", new Color(0.42f, 0.46f, 0.62f));
            EditorUtility.SetDirty(m);
        }
    }
}
