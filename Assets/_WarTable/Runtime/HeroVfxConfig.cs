using System;
using UnityEngine;

namespace WarTable
{
    /// <summary>骨骼插槽特效发射模式（对应规范 02 的 5 大标准模式）。</summary>
    public enum VfxSpawnMode
    {
        /// <summary>挂在骨骼绑点上随骨骼移动（蓄力光球、武器附魔、护盾）。</summary>
        AttachToSocket,
        /// <summary>在 Socket_Weapon_Base 与 Socket_Weapon_Tip 之间拉出风格化刀光拖尾。</summary>
        MeleeTrail,
        /// <summary>在绑点当前世界坐标独立爆发（枪口焰、砸地冲击波、召唤光柱）。</summary>
        WorldBurst,
        /// <summary>从发射绑点沿直线/抛物线飞向目标 Socket_Chest，命中自动触发受击爆发。</summary>
        Projectile,
        /// <summary>起点锁死发射绑点、终点实时追踪目标 Socket_Chest 的持续光束。</summary>
        Beam
    }

    /// <summary>单条动作驱动的特效触发配置。</summary>
    [Serializable]
    public class VfxCue
    {
        [Tooltip("触发的动作剪辑名（留空或填 * 表示任意攻击动作；支持前缀匹配，如 Attack / Skill）")]
        public string clipName = "*";
        [Tooltip("动作归一化触发时刻（0~1）")]
        [Range(0f, 1f)] public float at = 0.25f;
        [Tooltip("仅 MeleeTrail / Beam / AttachToSocket 使用：结束时刻（0~1）")]
        [Range(0f, 1f)] public float endAt = 0.72f;
        [Tooltip("发射所用的标准骨骼插槽")]
        public SocketId socket = SocketId.WeaponMuzzle;
        [Tooltip("发射模式")]
        public VfxSpawnMode mode = VfxSpawnMode.WorldBurst;
        [Tooltip("主色调（风格化明快色，如蓝方青金、红方炽橙）")]
        public Color color = new(0.32f, 0.88f, 1f, 1f);
        [Tooltip("辅助边缘色")]
        public Color secondaryColor = new(1f, 0.84f, 0.35f, 1f);
        [Tooltip("特效整体尺寸倍率")]
        public float scale = 1f;
        [Tooltip("爆发/随骨持续时长（秒）")]
        public float duration = 0.45f;
        [Tooltip("弹道飞行速度（世界米/秒，按沙盘 1× 尺度换算）")]
        public float projectileSpeed = 1.8f;
        [Tooltip("弹道抛物线拱高比例（0 = 直线光束，0.15 = 风格化抛物火球）")]
        public float arcHeight = 0.12f;
        [Tooltip("可选：自定义美术特效预制体（留空则由 SocketVfxSystem 使用内置风格化程序特效）")]
        public GameObject customPrefab;
        [Tooltip("可选：弹道/光束命中目标 Socket_Chest 时的自定义受击特效预制体")]
        public GameObject hitPrefab;
        [Tooltip("可选：触发时同步播放的音效")]
        public AudioClip sfx;
    }

    /// <summary>
    /// 英雄 / 兵种的动作驱动特效配置表（ScriptableObject）。
    /// 策划与特效师可在 Inspector 中零代码配置“哪个动作在几帧从哪个骨骼 Socket 发射什么特效”。
    /// </summary>
    [CreateAssetMenu(fileName = "HeroVfxConfig", menuName = "WarTable/Hero VFX Config")]
    public class HeroVfxConfig : ScriptableObject
    {
        [Tooltip("召唤登场光柱与阵营特征色")]
        public Color themeColor = new(0.28f, 0.82f, 1f, 1f);
        [Tooltip("动作触发特效条目列表")]
        public VfxCue[] cues = Array.Empty<VfxCue>();
    }
}
