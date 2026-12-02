using UnityEngine;

namespace WarTable
{
    /// <summary>
    /// 沙盘整体画风控制：欧美风格化卡通奇幻手办调色。
    /// 向 MiniLit / TerrainSplat / ResinWater 写入全局调色与风格化开关，编辑器下实时生效。
    /// </summary>
    [ExecuteAlways]
    public class BoardLook : MonoBehaviour
    {
        [Header("欧美卡通手办风格化控制")]
        [Range(0, 1)] public float stylizedCartoon = 1f;
        [Range(0, 0.6f)] public float dryBrush = 0.15f;

        [Header("全局光影与色阶")]
        [Range(0, 1)] public float rim = 0.42f;
        [Range(0, 1.5f)] public float ambient = 0.78f;
        [Range(0.5f, 1.5f)] public float saturation = 1.15f;
        [Range(0.5f, 1.5f)] public float brightness = 1.01f;
        [Range(0.8f, 1.5f)] public float textureContrast = 1.14f;

        void OnEnable() => Apply();
        void OnValidate() => Apply();

        public void Apply()
        {
            Shader.SetGlobalVector("_ToyGrade", new Vector4(rim, ambient, saturation, brightness));
            Shader.SetGlobalFloat("_ToyContrast", textureContrast);
            Shader.SetGlobalFloat("_StylizedCartoon", stylizedCartoon);
            Shader.SetGlobalFloat("_DryBrushGlobal", dryBrush);
        }
    }
}
