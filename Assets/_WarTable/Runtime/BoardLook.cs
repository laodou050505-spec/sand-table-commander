using UnityEngine;

namespace WarTable
{
    /// <summary>
    /// 沙盘整体画风控制。
    /// 12-08：主画风从「童话卡通手办」切到「战锤实体涂装战棋」（写实微缩模型涂装：墨洗暗部 + 金属棱边磨损 + 分离粗糙度 + 侧斜主光硬阴影）。
    /// grimMini = 1 走写实微缩涂装，= 0 退回原卡通手办（Shader 里按 _GrimMini 插值，随时可以拉回对比）。
    /// 向 MiniLit / StylizedMini / TerrainSplat / ResinWater 写入全局调色与风格开关，编辑器下实时生效。
    /// </summary>
    [ExecuteAlways]
    public class BoardLook : MonoBehaviour
    {
        [Header("战锤微缩写实涂装（Grim Diorama）")]
        [Tooltip("1 = 写实微缩涂装（墨洗暗部 / 金属棱边磨损 / 分离粗糙度），0 = 原童话卡通手办")]
        [Range(0, 1)] public float grimMini = 1f;
        [Tooltip("墨洗暗部色（Nuln Oil Wash）：暗部与凹槽沉下去的颜色，偏暖的炭灰褐，不是糖果紫")]
        public Color washColor = new Color(0.17f, 0.155f, 0.14f, 1f);
        [Tooltip("金属棱边冷白干扫磨损（屏幕空间曲率，零贴图采样）")]
        [Range(0, 1)] public float edgeWear = 0.42f;
        [Tooltip("墨洗凹槽压暗：贴图里越暗的笔触沉得越深")]
        [Range(0, 1)] public float washDepth = 0.55f;
        [Tooltip("只在写实画风下显示（实体木石底座、余烬…）")]
        public GameObject[] grimOnly;
        [Tooltip("只在卡通画风下显示（白云、卫星浮岛、悬崖晶簇、岛外飞瀑…）")]
        public GameObject[] cartoonOnly;

        [Header("卡通手办残留量（写实画风下保留少量手涂笔触）")]
        [Range(0, 1)] public float stylizedCartoon = 0.2f;
        [Range(0, 0.6f)] public float dryBrush = 0.12f;

        [Header("全局光影与色阶")]
        [Range(0, 1)] public float rim = 0.22f;
        [Range(0, 1.5f)] public float ambient = 0.36f;
        [Range(0.5f, 1.5f)] public float saturation = 0.86f;
        [Range(0.5f, 1.5f)] public float brightness = 1.0f;
        [Range(0.8f, 1.5f)] public float textureContrast = 1.1f;

        /// <summary>当前是否写实微缩画风（运行时代码按它挑配色：控制台、主堡晶核…）。沙盘还没启用过时按默认写实处理。</summary>
        public static bool Grim => GrimLevel > 0.5f;
        public static float GrimLevel { get; private set; } = 1f;

        static readonly int GrimId = Shader.PropertyToID("_GrimMini"), WashId = Shader.PropertyToID("_GrimWash"),
                            EdgeId = Shader.PropertyToID("_GrimEdgeWear"), WashDepthId = Shader.PropertyToID("_GrimWashDepth");

        /// <summary>场景一加载就把写实画风的全局量先写上：封面阶段沙盘还没激活时，兵符 / 控制台也已是写实涂装。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            Shader.SetGlobalFloat(GrimId, GrimLevel);
            Shader.SetGlobalColor(WashId, new Color(0.17f, 0.155f, 0.14f, 1f));
            Shader.SetGlobalFloat(EdgeId, 0.42f);
            Shader.SetGlobalFloat(WashDepthId, 0.55f);
        }

        void OnEnable() => Apply();
        void OnValidate() => ApplyGlobals();   // OnValidate 里不能 SetActive（Unity 会报 SendMessage 警告），显隐留给 OnEnable / Apply

        public void Apply()
        {
            ApplyGlobals();
            bool grim = grimMini > 0.5f;
            if (grimOnly != null) foreach (var g in grimOnly) if (g && g.activeSelf != grim) g.SetActive(grim);
            if (cartoonOnly != null) foreach (var g in cartoonOnly) if (g && g.activeSelf == grim) g.SetActive(!grim);
        }

        void ApplyGlobals()
        {
            GrimLevel = grimMini;
            Shader.SetGlobalVector("_ToyGrade", new Vector4(rim, ambient, saturation, brightness));
            Shader.SetGlobalFloat("_ToyContrast", textureContrast);
            Shader.SetGlobalFloat("_StylizedCartoon", stylizedCartoon);
            Shader.SetGlobalFloat("_DryBrushGlobal", dryBrush);
            Shader.SetGlobalFloat(GrimId, grimMini);
            Shader.SetGlobalColor(WashId, washColor);
            Shader.SetGlobalFloat(EdgeId, edgeWear);
            Shader.SetGlobalFloat(WashDepthId, washDepth);
        }
    }
}
