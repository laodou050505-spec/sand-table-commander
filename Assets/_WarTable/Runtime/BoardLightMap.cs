using UnityEngine;

namespace WarTable
{
    /// <summary>
    /// 12-09 领导反馈“光影要保留、整体还不够”，用户：灯光可以烘焙上。
    /// 沙盘地面的烘焙光影图（Editor/BoardLightBaker 离线算）：R = 太阳照得到的程度（所有城墙 / 塔 / 主堡 / 树 / 石头 / 山丘投在地面上的影子），
    /// G = 环境遮蔽（物件脚下、沟谷里的接地暗部）。地面着色器 TerrainSplat 读它：太阳项取 min(实时阴影, 烘焙阴影)，环境光乘 AO。
    /// 好处：实时阴影只有 45 米（放大模式）/ 一两米（桌面）范围，烘焙的影子到哪都有；运行时只多一次贴图采样（只在地面上）。
    /// 主光跟着沙盘转（TrayRig），所以沙盘怎么挪怎么转，烘焙的影子方向都对。只在中古时代（era 0）开，其它时代布景不同。
    /// </summary>
    [ExecuteAlways]
    public class BoardLightMap : MonoBehaviour
    {
        public Texture2D map;
        /// <summary>地面本地坐标（米）→ 贴图 uv：uv = (xz - rect.xy) * rect.zw。</summary>
        public Vector4 rect;
        static readonly int TexId = Shader.PropertyToID("_WTBoardLight"), RectId = Shader.PropertyToID("_WTBoardLightRect"), OnId = Shader.PropertyToID("_WTBoardLightOn");
        bool on = true;

        void OnEnable() => Push();
        void OnDisable() => Shader.SetGlobalFloat(OnId, 0f);

        /// <summary>EraLook 换时代时调：中古才开。</summary>
        public void SetOn(bool v) { on = v; Push(); }

        public void Push()
        {
            Shader.SetGlobalTexture(TexId, map ? map : Texture2D.whiteTexture);
            Shader.SetGlobalVector(RectId, rect);
            Shader.SetGlobalFloat(OnId, on && map && isActiveAndEnabled ? 1f : 0f);
        }
    }
}
