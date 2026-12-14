using UnityEngine;

namespace WarTable
{
    /// <summary>
    /// 12-09 领导反馈“光影要保留、整体还不够”，用户：灯光可以烘焙上。
    /// 沙盘地面的烘焙光影图（Editor/BoardLightBaker 离线算）：R = 太阳照得到的程度（所有城墙 / 塔 / 主堡 / 树 / 石头 / 山丘投在地面上的影子），
    /// G = 环境遮蔽（物件脚下、沟谷里的接地暗部），B = 附近受光表面反弹的间接光。地面着色器 TerrainSplat 读它：太阳项取 min(实时阴影, 烘焙阴影)，环境光乘 AO。
    /// 好处：实时阴影只有 45 米（放大模式）/ 一两米（桌面）范围，烘焙的影子到哪都有；运行时只多一次贴图采样（只在地面上）。
    /// 主光跟着沙盘转（TrayRig），所以沙盘怎么挪怎么转，烘焙的影子方向都对。中古使用场景贴图，其它时代按需载入。
    /// </summary>
    [ExecuteAlways]
    public class BoardLightMap : MonoBehaviour
    {
        public Texture2D map;
        /// <summary>地面本地坐标（米）→ 贴图 uv：uv = (xz - rect.xy) * rect.zw。</summary>
        public Vector4 rect;
        static readonly int TexId = Shader.PropertyToID("_WTBoardLight"), RectId = Shader.PropertyToID("_WTBoardLightRect"), OnId = Shader.PropertyToID("_WTBoardLightOn");
        Texture2D eraMap, fieldSurface, rainGround;
        int era;

        void OnEnable() => Push();
        void OnDisable()
        {
            Shader.SetGlobalFloat(OnId, 0f);
            Shader.SetGlobalFloat("_WTFieldSurfaceOn", 0f);
            Shader.SetGlobalFloat("_WTRainOn", 0f);
        }

        public void SetEra(int value)
        {
            era = value;
            eraMap = era == 0 ? null : Resources.Load<Texture2D>($"BoardLight_{era}");
            Push();
        }

        public void Push()
        {
            var active = era == 0 ? map : eraMap;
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
