using UnityEngine;

namespace WarTable
{
    /// <summary>
    /// 沙盘整体画风控制。
    /// 12-08：主画风从「童话卡通手办」切到「战锤写实物理微缩战棋」（真实法线凹凸 + IBL 天光反射 + ACES 电影色调映射 + 侧斜主光软阴影）。
    /// grimMini = 1 走写实物理涂装，= 0 退回原卡通手办（Shader 里按 _GrimMini 插值，随时可以拉回对比）。
    /// 向 MiniLit / StylizedMini / TerrainSplat / ResinWater / CartoonSky 写入全局调色与环境立方图，编辑器下实时生效。
    /// </summary>
    [ExecuteAlways]
    public class BoardLook : MonoBehaviour
    {
        [Header("战锤微缩写实涂装（Grim Diorama）")]
        [Tooltip("1 = 写实物理微缩（真实法线 / IBL 反射 / ACES 电影调色），0 = 原童话卡通手办")]
        [Range(0, 1)] public float grimMini = 1f;
        [Tooltip("墨洗暗部色（Nuln Oil Wash）：暗部与凹槽沉下去的颜色，自然冷青板岩灰")]
        public Color washColor = new Color(0.14f, 0.165f, 0.21f, 1f);
        [Tooltip("金属棱边磨损（屏幕空间曲率，克制点缀）")]
        [Range(0, 1)] public float edgeWear = 0.06f;
        [Tooltip("墨洗凹槽压暗：贴图里暗部接缝沉下去的深度")]
        [Range(0, 1)] public float washDepth = 0.34f;
        [Tooltip("只在写实画风下显示（实体木石底座、余烬…）")]
        public GameObject[] grimOnly;
        [Tooltip("只在卡通画风下显示（白云、卫星浮岛、悬崖晶簇、岛外飞瀑…）")]
        public GameObject[] cartoonOnly;

        [Header("卡通手办残留量（写实画风下已全部归零）")]
        [Range(0, 1)] public float stylizedCartoon = 0f;
        [Range(0, 0.6f)] public float dryBrush = 0f;

        [Header("全局光影与色阶")]
        [Range(0, 1)] public float rim = 0.06f;
        [Range(0, 1.5f)] public float ambient = 0.42f;
        [Range(0.5f, 1.5f)] public float saturation = 0.88f;
        [Range(0.5f, 1.5f)] public float brightness = 1.0f;
        [Range(0.8f, 1.5f)] public float textureContrast = 1.05f;

        [Header("写实环境反射与 ACES 电影调色")]
        [Tooltip("写实破云战地全景立方图（驱动金属/水体 IBL 反射与沉浸天穹）")]
        public Cubemap envCubemap;
        [Range(0f, 2f)] public float envIntensity = 1.05f;
        [Range(0f, 1f)] public float acesOn = 1.0f;
        [Range(0.6f, 1.8f)] public float exposure = 1.02f;

        /// <summary>当前是否写实微缩画风（运行时代码按它挑配色：控制台、主堡晶核…）。沙盘还没启用过时按默认写实处理。</summary>
        public static bool Grim => GrimLevel > 0.5f;
        public static float GrimLevel { get; private set; } = 1f;

        static readonly int GrimId = Shader.PropertyToID("_GrimMini"), WashId = Shader.PropertyToID("_GrimWash"),
                            EdgeId = Shader.PropertyToID("_GrimEdgeWear"), WashDepthId = Shader.PropertyToID("_GrimWashDepth"),
                            EnvCubeId = Shader.PropertyToID("_WTEnvCube"), EnvIntId = Shader.PropertyToID("_WTEnvIntensity"),
                            AcesId = Shader.PropertyToID("_WTAcesOn"), ExpId = Shader.PropertyToID("_WTExposure");

        /// <summary>场景一加载就把写实画风的全局量先写上：封面阶段沙盘还没激活时，兵符 / 控制台也已是写实物理涂装。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            Shader.SetGlobalFloat(GrimId, GrimLevel);
            Shader.SetGlobalColor(WashId, new Color(0.14f, 0.165f, 0.21f, 1f));
            Shader.SetGlobalFloat(EdgeId, 0.06f);
            Shader.SetGlobalFloat(WashDepthId, 0.34f);
            Shader.SetGlobalFloat(EnvIntId, 0f);
            Shader.SetGlobalFloat(AcesId, 1f);
            Shader.SetGlobalFloat(ExpId, 1.02f);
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
            if (envCubemap)
            {
                Shader.SetGlobalTexture(EnvCubeId, envCubemap);
                Shader.SetGlobalFloat(EnvIntId, envIntensity);
            }
            else
            {
                Shader.SetGlobalFloat(EnvIntId, 0f);
            }
            Shader.SetGlobalFloat(AcesId, acesOn);
            Shader.SetGlobalFloat(ExpId, exposure);
        }
    }
}
