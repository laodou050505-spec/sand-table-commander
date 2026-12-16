using UnityEngine;

namespace WarTable
{
    /// <summary>
    /// 地表光照以沙盘本地坐标烘焙，R 为太阳可见度，G 为环境遮蔽，B 为一次漫反射。
    /// 野战和攻城使用与各自地形、城墙匹配的独立烘焙，演示地图按时代切换。
    /// </summary>
    [ExecuteAlways]
    public class BoardLightMap : MonoBehaviour
    {
        public Texture2D map;
        /// <summary>地面本地坐标（米）→ 贴图 uv：uv = (xz - rect.xy) * rect.zw。</summary>
        public Vector4 rect;
        static readonly int TexId = Shader.PropertyToID("_WTBoardLight"), RectId = Shader.PropertyToID("_WTBoardLightRect"), OnId = Shader.PropertyToID("_WTBoardLightOn");
        Texture2D selectedMap, fieldSurface, rainGround;
        int era;
        bool campaign;

        void OnEnable() => Push();
        void OnDisable()
        {
            Shader.SetGlobalFloat(OnId, 0f);
            Shader.SetGlobalFloat("_WTFieldSurfaceOn", 0f);
            Shader.SetGlobalFloat("_WTRainOn", 0f);
        }

        public void SetEra(int value, bool expedition, bool siege)
        {
            era = value;
            campaign = expedition;
            selectedMap = expedition ? Resources.Load<Texture2D>(siege ? "BoardLight_Siege" : "BoardLight_Field")
                : era == 0 ? null : Resources.Load<Texture2D>($"BoardLight_{era}");
            Push();
        }

        public void Push()
        {
            var active = !campaign && era == 0 ? map : selectedMap;
            if (!fieldSurface) fieldSurface = Resources.Load<Texture2D>("FieldSurface");
            if (era == 0 && !rainGround) rainGround = Resources.Load<Texture2D>("RainGround");
            Shader.SetGlobalTexture("_WTRainGround", rainGround ? rainGround : Texture2D.blackTexture);
            Shader.SetGlobalFloat("_WTRainOn", era == 0 && rainGround && isActiveAndEnabled ? 1f : 0f);
            Shader.SetGlobalTexture("_WTFieldSurface", fieldSurface ? fieldSurface : Texture2D.grayTexture);
            Shader.SetGlobalFloat("_WTFieldSurfaceOn", fieldSurface && isActiveAndEnabled ? 1f : 0f);
            Shader.SetGlobalTexture(TexId, active ? active : Texture2D.whiteTexture);
            Shader.SetGlobalVector(RectId, rect);
            Shader.SetGlobalFloat(OnId, active && isActiveAndEnabled ? 1f : 0f);
        }
    }
}
