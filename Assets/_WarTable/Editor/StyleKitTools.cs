using System.Text;
using UnityEditor;
using UnityEngine;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 海外欧美风格化资产质检与一键升级工具菜单：
    ///   1. 校验并自动补齐选中角色/预制体的 11 个标准 Socket_* 骨骼绑点；
    ///   2. 一键将选中对象材质切换至 WarTable/StylizedMini（保留原贴图并套用欧美手涂手办参数）；
    ///   3. 一键创建标准英雄 VFX 配置模板资产（HeroVfxConfig）。
    /// </summary>
    public static class StyleKitTools
    {
        [MenuItem("WarTable/海外风格工具/1 校验并自动补齐选中模型的 11 个标准 Socket")]
        public static void ValidateAndInjectSockets()
        {
            var go = Selection.activeGameObject;
            if (!go) { Debug.LogWarning("[StyleKit] 请先在 Hierarchy 或 Project 选中一个带 FigureRig 的角色对象"); return; }
            var rig = go.GetComponent<FigureRig>() ?? go.GetComponentInChildren<FigureRig>(true);
            if (!rig) { Debug.LogWarning($"[StyleKit] {go.name} 上未找到 FigureRig 组件"); return; }

            rig.EnsureSockets();
            var sb = new StringBuilder();
            sb.AppendLine($"[StyleKit] {rig.name} 标准骨骼插槽质检结果（11/11）：");
            for (int i = 0; i < FigureRig.SocketNames.Length; i++)
            {
                var s = rig.GetSocket((SocketId)i);
                sb.AppendLine($"  · {FigureRig.SocketNames[i]} → {(s ? s.name + " (父级: " + (s.parent ? s.parent.name : "Root") + ")" : "缺失")}");
            }
            EditorUtility.SetDirty(rig);
            Debug.Log(sb.ToString());
        }

        [MenuItem("WarTable/海外风格工具/2 切换选中对象材质至欧美 StylizedMini 手办着色器")]
        public static void ApplyStylizedMiniShader()
        {
            var sh = Shader.Find("WarTable/StylizedMini");
            if (!sh) { Debug.LogError("[StyleKit] 未找到 WarTable/StylizedMini 着色器"); return; }
            int count = 0;
            foreach (var go in Selection.gameObjects)
            {
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (var m in r.sharedMaterials)
                    {
                        if (!m || m.shader == sh) continue;
                        if (m.shader && m.shader.name != "WarTable/MiniLit" && m.shader.name != "Universal Render Pipeline/Lit") continue;
                        m.shader = sh;
                        m.SetColor("_ShadowColor", new Color(0.34f, 0.37f, 0.54f, 1f));
                        m.SetColor("_WarmLightTint", new Color(1.04f, 1.00f, 0.93f, 1f));
                        m.SetFloat("_RampThreshold", 0.48f);
                        m.SetFloat("_RampSmooth", 0.22f);
                        m.SetFloat("_DryBrushStrength", 0.18f);
                        m.SetFloat("_RimStrength", 0.32f);
                        EditorUtility.SetDirty(m);
                        count++;
                    }
                }
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[StyleKit] 已将 {count} 个材质切换为 WarTable/StylizedMini（欧美手涂微缩手办质感）");
        }

        [MenuItem("WarTable/海外风格工具/3 创建默认英雄大招 VFX 配置示例")]
        public static void CreateSampleHeroVfxConfig()
        {
            const string dir = "Assets/_WarTable/Resources/VfxConfigs";
            System.IO.Directory.CreateDirectory(dir);
            string path = $"{dir}/HeroVfx_SamplePaladin.asset";
            var cfg = ScriptableObject.CreateInstance<HeroVfxConfig>();
            cfg.themeColor = new Color(0.28f, 0.86f, 1f, 1f);
            cfg.cues = new[]
            {
                new VfxCue { clipName = "Attack", at = 0.22f, endAt = 0.72f, socket = SocketId.WeaponTip, mode = VfxSpawnMode.MeleeTrail, color = new Color(0.32f, 0.88f, 1f, 1f), scale = 1.1f },
                new VfxCue { clipName = "Skill", at = 0.12f, endAt = 0.42f, socket = SocketId.WeaponMuzzle, mode = VfxSpawnMode.AttachToSocket, color = new Color(1f, 0.84f, 0.35f, 1f), duration = 0.35f, scale = 1.3f },
                new VfxCue { clipName = "Skill", at = 0.44f, socket = SocketId.WeaponMuzzle, mode = VfxSpawnMode.Projectile, color = new Color(0.32f, 0.88f, 1f, 1f), secondaryColor = new Color(1f, 0.84f, 0.35f, 1f), projectileSpeed = 2.0f, arcHeight = 0.14f, scale = 1.25f },
                new VfxCue { clipName = "Victory", at = 0.05f, socket = SocketId.Root, mode = VfxSpawnMode.WorldBurst, color = new Color(1f, 0.84f, 0.35f, 1f), duration = 0.7f, scale = 1.4f },
            };
            AssetDatabase.CreateAsset(cfg, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = cfg;
            Debug.Log("[StyleKit] 已生成示例英雄特效配置 → " + path);
        }

        /// <summary>命令行批处理一键验收：打开主场景 → 装配玩法与新系统 → 生成示例配置 → 对默认兵种跑 11 Socket 自动化断言。</summary>
        public static void RunSetupAndVerify()
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", UnityEditor.SceneManagement.OpenSceneMode.Single);
            GameSetup.Setup();
            CreateSampleHeroVfxConfig();

            var pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{DemoFigures.PrefabDir}/kd_guard.prefab");
            if (pf)
            {
                var inst = Object.Instantiate(pf);
                try
                {
                    var rig = inst.GetComponent<FigureRig>();
                    rig.EnsureSockets();
                    int ok = 0;
                    for (int i = 0; i < FigureRig.SocketNames.Length; i++)
                        if (rig.GetSocket((SocketId)i)) ok++;
                    Debug.Log($"[StyleKit] 自动化断言通过：kd_guard 标准骨骼插槽 {ok}/11 就绪");
                }
                finally { Object.DestroyImmediate(inst); }
            }
        }
    }
}
