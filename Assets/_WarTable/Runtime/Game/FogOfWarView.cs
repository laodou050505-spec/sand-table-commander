using UnityEngine;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 战争迷雾光影控制器：当前版本遵从全图 100% 阳光明视 + 草丛真隐身策略，
    /// 通过 _WTFogBounds.z = 0f 关闭地形与建筑表面迷雾压暗及云影混合（零地面黑块、0 额外 DrawCall）。
    /// </summary>
    public sealed class FogOfWarView : MonoBehaviour
    {
        static readonly int FogBoundsId = Shader.PropertyToID("_WTFogBounds");

        Battle battle;
        Transform board;
        bool initialized;

        /// <summary>初始化迷雾驱动组件并关闭地形压暗投影，确保阳光沙盘全图通透。</summary>
        public void Build(Battle b, BattleView bv, Transform boardRoot)
        {
            battle = b;
            board = boardRoot;
            initialized = true;
            SyncGlobalTransform(enabled: false);
        }

        void LateUpdate()
        {
            if (initialized && board)
                SyncGlobalTransform(enabled: false);
        }

        void SyncGlobalTransform(bool enabled)
        {
            // _WTFogBounds.z 始终为 0，彻底关闭 WarTableFogOfWar.hlsl 压暗与降饱和计算
            Shader.SetGlobalVector(FogBoundsId, new Vector4(1f, 1f, 0f, 0f));
        }

        /// <summary>保持兼容接口：确保迷雾逻辑刷新而地面保持 100% 阳光明视。</summary>
        public void Sync(float dt)
        {
            if (!initialized || battle?.Moba == null) return;
            SyncGlobalTransform(enabled: false);
        }

        static void DisableGlobalFog()
        {
            Shader.SetGlobalVector(FogBoundsId, new Vector4(1f, 1f, 0f, 0f));
        }

        void OnDisable() => DisableGlobalFog();

        void OnDestroy() => DisableGlobalFog();
    }
}
