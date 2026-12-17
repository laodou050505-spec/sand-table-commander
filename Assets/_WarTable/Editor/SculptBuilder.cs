using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 棋子库的展示雕塑（12-16）。用户：棋子库里的棋子“像封面机甲那样固定姿势展示、不扭曲”，“要达到封面雕像那样的质感”。
    /// 每个棋子一整件雕像（人物连岩座），做法和封面主角（CoverHeroBuilder）一样：
    ///   定妆图 ArtSource/Pieces/refs_v2/&lt;id&gt;_sculpt.png → ArtSource/Refs/Sculpt_&lt;id&gt;/image.png
    ///   → Tools/p2_pipeline.py -- run Sculpt_&lt;id&gt;（四视图 → 白模 → 审计 →【人工看素模图】→ approve → extreme 贴图 → 清理）
    ///   → Tools/p2_finalize.py（体素修复成封闭网格）→ Tools/sculpt_hd.py dump / sculpt_atlas.py / sculpt_hd.py build（重展贴图坐标、从 Tripo 8K 原图重烘成一张 2048）
    ///   → Tools/sculpt_pbr.py（底色 / 金属度·遮蔽·光滑度 / 法线 / 自发光）→ 这里做材质和预制体。
    /// 预制体：脚底（岩座底面中心）在原点、正面朝 +z、高 <see cref="Height"/> 米；只有一档 LOD（展示时离得近）。
    /// 绑骨用的 A 字版是另一套（Tools/stylized_pipeline/piece_batch.py），不在这里。
    /// </summary>
    public static class SculptBuilder
    {
        public const string Dir = "Assets/_WarTable/Prefabs/Figures/Sculpts";
        /// <summary>预制体里整尊像的高（米，含岩座）。棋子库会再按自己的展示尺寸缩放。</summary>
        public const float Height = 0.15f;
        const float OcclusionStrength = 0.85f, EmissionGain = 1.6f;
        static readonly Color Tint = new(0.97f, 0.96f, 0.95f);
        /// <summary>封面主角用的“摄影棚”反射环境（没有顶光、暖暗背景）。只加载、不重烘（重烘会改动已提交的 exr）。</summary>
        const string StudioPath = "Assets/_WarTable/Art/Textures/CoverHeroStudio.exr";
        /// <summary>P2 模型的正面朝向：Tripo 四视图的“正面”在导入后朝 +x，转 90° 才朝 +z（12-16 铁幕卫士四向图确认）。个别棋子不一样时在这里单独写。</summary>
        static float FrontYaw(string pieceId) => 90f;

        public static string AssetName(string pieceId) => "Sculpt_" + pieceId;
        public static string PrefabPath(string pieceId) => $"{Dir}/{pieceId}.prefab";
        public static bool Ready(string pieceId) =>
            File.Exists($"{WTArt.P2Src}/{AssetName(pieceId)}/final/lod0.fbx") && File.Exists($"{WTArt.P2Dst}/{AssetName(pieceId)}/mask.png");

        static void Key(Material m, string keyword, Object on) { if (on) m.EnableKeyword(keyword); else m.DisableKeyword(keyword); }

        static Texture2D Tex(string path, bool srgb, bool normal = false, int max = 2048)
        {
            if (!File.Exists(path)) return null;
            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter ti && (ti.sRGBTexture != srgb || (ti.textureType == TextureImporterType.NormalMap) != normal || ti.anisoLevel != 8 || ti.maxTextureSize != max))
            {
                ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default; ti.sRGBTexture = srgb;
                ti.anisoLevel = 8; ti.maxTextureSize = max; ti.mipmapFilter = TextureImporterMipFilter.KaiserFilter; ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        public static Material Mat(string pieceId)
        {
            var dir = $"{WTArt.P2Dst}/{AssetName(pieceId)}/";
            var tex = Tex(dir + "albedo_pbr.png", true); var mask = Tex(dir + "mask.png", false, max: 1024); var bump = Tex(dir + "normal.png", false, true); var emi = Tex(dir + "emission.png", true, max: 512);
            // 12-16 用户：棋子小，贴图不糊就行、别堆到 8K → 底色 / 法线 2048（展示 15 cm 时约 0.19 mm 一像素，凑近看也比屏幕像素细），金属度遮罩 1024，自发光 512
            return BoardBuilder.Mat("M_Sculpt_" + pieceId, "Universal Render Pipeline/Lit", m =>
            {
                m.SetTexture("_BaseMap", tex); m.SetColor("_BaseColor", Tint);
                // 金属度（R）/ 遮蔽（G）/ 光滑度（A）逐像素取 mask：铜边亮、漆面缎光、布料哑光、岩石粗糙，缝里不反光
                m.SetFloat("_Metallic", 1f); m.SetFloat("_Smoothness", 1f);
                m.SetTexture("_MetallicGlossMap", mask); m.SetFloat("_SmoothnessTextureChannel", 0f); Key(m, "_METALLICSPECGLOSSMAP", mask);
                m.SetTexture("_OcclusionMap", mask); m.SetFloat("_OcclusionStrength", OcclusionStrength); Key(m, "_OCCLUSIONMAP", mask);
                m.SetTexture("_BumpMap", bump); m.SetFloat("_BumpScale", 1f); Key(m, "_NORMALMAP", bump);
                m.SetTexture("_EmissionMap", emi); m.SetColor("_EmissionColor", emi ? Color.white * EmissionGain : Color.black); Key(m, "_EMISSION", emi);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            });
        }

        /// <summary>做（或更新）一个棋子的展示雕塑预制体；模型或贴图还没好时返回 null。</summary>
        public static GameObject Build(string pieceId)
        {
            if (!Ready(pieceId)) { Debug.LogWarning($"[Sculpt] {pieceId} 还没做好（{WTArt.P2Src}/{AssetName(pieceId)}/final 或贴图缺）"); return null; }
            var name = AssetName(pieceId);
            var dst = $"{WTArt.P2Dst}/{name}/lod0.fbx";
            var src = $"{WTArt.P2Src}/{name}/final/lod0.fbx";
            if (!File.Exists(dst) || File.GetLastWriteTimeUtc(src) > File.GetLastWriteTimeUtc(dst)) { File.Copy(src, dst, true); AssetDatabase.ImportAsset(dst); }
            if (AssetImporter.GetAtPath(dst) is ModelImporter mi && (mi.materialImportMode != ModelImporterMaterialImportMode.None || mi.importAnimation || mi.isReadable))
            {
                mi.materialImportMode = ModelImporterMaterialImportMode.None; mi.importAnimation = false; mi.animationType = ModelImporterAnimationType.None;
                mi.isReadable = false; mi.importNormals = ModelImporterNormals.Import; mi.SaveAndReimport();
            }
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(dst);
            var mat = Mat(pieceId);

            var root = new GameObject(pieceId);
            var g = (GameObject)Object.Instantiate(fbx);
            g.name = "Statue";
            var rs = g.GetComponentsInChildren<MeshRenderer>(true);
            Bounds b = default; bool has = false;
            foreach (var r in rs)
            {
                r.sharedMaterial = mat; r.shadowCastingMode = ShadowCastingMode.On; r.receiveShadows = true;
                r.lightProbeUsage = LightProbeUsage.Off; r.reflectionProbeUsage = ReflectionProbeUsage.BlendProbesAndSkybox;
                if (has) b.Encapsulate(r.bounds); else { b = r.bounds; has = true; }
            }
            float k = Height / Mathf.Max(b.size.y, 1e-4f);
            g.transform.localScale *= k;
            g.transform.position = -new Vector3(b.center.x, b.min.y, b.center.z) * k;
            g.transform.SetParent(root.transform, true);
            var pivot = new GameObject("Front").transform; pivot.SetParent(root.transform, false);   // 朝向放在子物体上：根节点保持单位旋转，正面朝 +z
            g.transform.SetParent(pivot, true); pivot.localRotation = Quaternion.Euler(0f, FrontYaw(pieceId), 0f);
            // 自带一份摄影棚反射（和封面主角同一张）：不然金属甲映出的是天空盒的蓝色
            var studio = AssetDatabase.LoadAssetAtPath<Cubemap>(StudioPath);
            if (studio)
            {
                var pr = root.AddComponent<ReflectionProbe>();
                pr.mode = ReflectionProbeMode.Custom; pr.customBakedTexture = studio; pr.importance = 20;
                pr.center = new Vector3(0f, Height * 0.5f, 0f); pr.size = new Vector3(0.5f, 0.6f, 0.5f);   // 盒子给大一点：棋子库里会再缩放，探针盒不跟着缩 pr.blendDistance = 0f;
            }
            Directory.CreateDirectory(Dir);
            var pf = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(pieceId));
            Object.DestroyImmediate(root);
            Debug.Log($"[Sculpt] {pieceId} → {PrefabPath(pieceId)}（原高 {b.size.y:0.000}，缩放 {k:0.000}）");
            return pf;
        }

        [MenuItem("WarTable/棋子库/做展示雕塑（全部已就绪的）")]
        public static void BuildAll()
        {
            int n = 0;
            foreach (var d in Directory.GetDirectories(WTArt.P2Src, "Sculpt_*"))
                if (Build(Path.GetFileName(d).Substring("Sculpt_".Length))) n++;
            AssetDatabase.SaveAssets();
            Debug.Log($"[Sculpt] 做了 {n} 个展示雕塑");
        }
    }
}
