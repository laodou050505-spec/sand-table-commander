using System.Collections.Generic;
using UnityEngine;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 12-09 领导反馈：兵钻进草丛就看不见了，可以做成半透明。
    /// 8 处 MOBA 伏击草丛（MobaArena/Bushes/MobaBush_i，每处 9 株 Bush_A + 3 块小石）：己方活兵在哪一丛，那丛灌木就渐变成网点半透明
    /// （MiniLit 的 _Fade，经 MaterialPropertyBlock 只作用于这一丛），透出里面的兵；兵走了再渐变回实心。
    /// 只有敌兵在里面时不变：敌方隐身是玩法（FogOfWar 本来就把隐身敌兵整个藏起来），灌木变透明等于报信。
    /// 只改 MaterialPropertyBlock 里的 _Fade 一项（同一渲染器上 EraLook 的时代染色保留）。
    /// </summary>
    public class BushVeil
    {
        /// <summary>半透明时镂空掉的像素比例。</summary>
        public const float Target = 0.5f;
        const float Speed = 2.4f;   // 每秒变化量（约 0.25 秒渐变完）
        static readonly int FadeId = Shader.PropertyToID("_Fade");

        readonly List<Renderer>[] zones;
        readonly float[] fade;
        readonly bool[] applied;
        readonly MaterialPropertyBlock mpb = new();
        /// <summary>某一丛当前的半透明程度（0 = 实心）；第三人称镜头等也可以手动要求某丛半透明。</summary>
        public float Fade(int i) => i >= 0 && i < fade.Length ? fade[i] : 0f;
        /// <summary>额外要求变透明的模拟坐标（码）：例如镜头 / 玩家自己站在草丛里时（每帧由调用方设置，用完清空）。</summary>
        public readonly List<Vector2> ExtraPoints = new();

        BushVeil(List<Renderer>[] z)
        {
            zones = z; fade = new float[z.Length]; applied = new bool[z.Length];
        }

        /// <summary>找到场景里的草丛渲染器；没有 MOBA 草丛（经典 / 战役棋盘）就返回 null。</summary>
        public static BushVeil Build(Transform board)
        {
            var root = board ? board.Find("MobaArena/Bushes") : null;
            if (!root) return null;
            int n = BoardMap.MobaBushes.Length;
            var z = new List<Renderer>[n];
            for (int i = 0; i < n; i++)
            {
                z[i] = new List<Renderer>();
                var g = root.Find($"MobaBush_{i}");
                if (!g) continue;
                foreach (var r in g.GetComponentsInChildren<Renderer>(true))
                {
                    var m = r.sharedMaterial;
                    if (m && m.HasProperty(FadeId) && m.name.IndexOf("Bush", System.StringComparison.OrdinalIgnoreCase) >= 0) z[i].Add(r);
                }
            }
            return new BushVeil(z);
        }

        public void Tick(Battle battle, float dt)
        {
            int n = zones.Length;
            float r2 = (BoardMap.MobaBushRadius + 0.4f) * (BoardMap.MobaBushRadius + 0.4f);
            for (int i = 0; i < n; i++)
            {
                // BoardMap 里是沙盘本地坐标（x 与模拟层相反）
                var c = BoardMap.MobaBushes[i];
                double cx = -c.x, cz = c.y;
                bool want = false;
                if (battle != null)
                    foreach (var a in battle.Agents)
                    {
                        if (!a.Alive || a.Team != 0) continue;
                        double dx = a.X - cx, dz = a.Z - cz;
                        if (dx * dx + dz * dz < r2) { want = true; break; }
                    }
                if (!want)
                    foreach (var p in ExtraPoints)
                    {
                        float dx = p.x - (float)cx, dz = p.y - (float)cz;
                        if (dx * dx + dz * dz < r2) { want = true; break; }
                    }
                float f = Mathf.MoveTowards(fade[i], want ? Target : 0f, Speed * dt);
                if (f == fade[i] && f <= 0f && !applied[i]) continue;
                fade[i] = f;
                // 只改 _Fade，保留别人挂在同一渲染器上的属性（EraLook 深空时代把草丛染成蓝色晶簇也是用的 MaterialPropertyBlock）；
                // 半透明期间每帧重设一次：换时代时 EraLook 会清掉 block
                bool on = f > 0.001f;
                if (!on && !applied[i]) continue;
                foreach (var r in zones[i])
                {
                    if (!r) continue;
                    r.GetPropertyBlock(mpb);
                    mpb.SetFloat(FadeId, on ? f : 0f);
                    r.SetPropertyBlock(mpb);
                }
                applied[i] = on;
            }
        }
    }
}
