using UnityEditor;
using UnityEngine;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 奇幻高精 Resources/Mythic FBX 与 2K 贴图专用导入后处理器：
    ///   - 带骨骼动作的 ObsidianColossus 与 SkyDragon 启用 Generic 骨骼与无损动画导入（同构 DemoFigures 轴向烘焙）；
    ///   - 其余武器/星门/底座关闭冗余动画；全部资产禁用自动内嵌假材质，由运行时 StylizedMini 材质与 albedo.png 统一驱动。
    /// </summary>
    public class MythicModelPostprocessor : AssetPostprocessor
    {
        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith("Assets/_WarTable/Resources/Mythic/")) return;
            var mi = (ModelImporter)assetImporter;
            bool animated = assetPath.Contains("/ObsidianColossus/") || assetPath.Contains("/SkyDragon/");
            mi.importAnimation = animated;
            mi.animationType = animated ? ModelImporterAnimationType.Generic : ModelImporterAnimationType.None;
            mi.bakeAxisConversion = true;
            if (animated)
                mi.animationCompression = ModelImporterAnimationCompression.Off;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.importCameras = false;
            mi.importLights = false;
            mi.isReadable = false;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.importNormals = ModelImporterNormals.Import;
            mi.globalScale = 1f;
        }

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith("Assets/_WarTable/Resources/Mythic/")) return;
            var ti = (TextureImporter)assetImporter;
            if (ti.maxTextureSize > 2048) ti.maxTextureSize = 2048;
            ti.sRGBTexture = true;
            ti.mipmapEnabled = true;
            ti.filterMode = FilterMode.Trilinear;
            ti.anisoLevel = 8;
        }
    }
}
