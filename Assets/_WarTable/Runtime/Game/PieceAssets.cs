using System.Collections.Generic;
using UnityEngine;

namespace WarTable.Game
{
    /// <summary>
    /// 一个棋子模型的两档：Shelf = 货架 / 托盘上的小件（5000 面 + 512 贴图）；Hero = 拿在手里、转台上细看（3 万面 + 2048 贴图）。
    /// 12-17 用户反馈“以后几千个棋子、要控制同屏数量、按需加载”：同一时间只该有一个 Hero。
    /// </summary>
    public enum PieceLod { Shelf, Hero }

    /// <summary>
    /// 棋子模型从哪来。现在是 Resources（打进安装包）；以后官方棋子换 Addressables / 资源包从服务器下，
    /// 玩家上传定制的从服务器下 glb 运行时载入——换一个实现就行，棋子库不用改。
    /// </summary>
    public interface IPieceAssetSource
    {
        /// <summary>要一个模型（异步）。done 可能当场回调（已在内存），也可能几帧后；拿不到回 null。每次 Request 都要配一次 Release。</summary>
        void Request(string asset, PieceLod lod, System.Action<GameObject> done);
        void Release(string asset, PieceLod lod);
        /// <summary>现在有人在用的模型数（含正在加载的）。</summary>
        int Live { get; }
        /// <summary>有模型不用了：找个空闲时机真正卸掉。</summary>
        bool Dirty { get; }
        /// <summary>卸掉没人用的模型。all = false 时只卸“还回来超过缓冲时间”的（翻页时整页还回去又马上要回来，不该真卸）；all = true 全卸（架子关上时）。</summary>
        void Trim(bool all = false);
    }

    /// <summary>Resources 版：Resources/Pieces/sculpts/&lt;asset&gt;（Hero）和 &lt;asset&gt;_lo（Shelf）。引用计数，没人用了就标脏，Trim 时统一 UnloadUnusedAssets。</summary>
    public sealed class ResourcesPieceSource : IPieceAssetSource
    {
        public const string Dir = "Pieces/sculpts/";

        sealed class Entry
        {
            public string path; public GameObject prefab; public bool done; public int refs; public float idleAt;
            public readonly List<System.Action<GameObject>> waiting = new();
        }

        /// <summary>还回来的模型先留这么久（秒）：这期间又被要走就直接复用，不重新加载、也不触发全量卸载扫描。</summary>
        public const float Grace = 1f;
        readonly Dictionary<string, Entry> map = new();
        int live;
        public int Live => live;
        public bool Dirty { get; private set; }

        static string Key(string asset, PieceLod lod) => lod == PieceLod.Shelf ? asset + "_lo" : asset;

        public void Request(string asset, PieceLod lod, System.Action<GameObject> done)
        {
            string key = Key(asset, lod);
            if (!map.TryGetValue(key, out var e))
            {
                e = new Entry { path = Dir + key };
                map[key] = e;
                e.waiting.Add(done); e.refs++; live++;
                Load(e, asset, lod);
                return;
            }
            if (e.refs++ == 0) live++;
            if (e.done) done?.Invoke(e.prefab); else e.waiting.Add(done);
        }

        void Load(Entry e, string asset, PieceLod lod)
        {
            var req = Resources.LoadAsync<GameObject>(e.path);
            req.completed += _ =>
            {
                var go = req.asset as GameObject;
                // 低精度版还没做的棋子：先拿高精度顶着（反过来也一样），别让格子空着
                if (!go) go = Resources.Load<GameObject>(Dir + (lod == PieceLod.Shelf ? asset : asset + "_lo"));
                if (!go) Debug.LogWarning("[Pieces] 缺模型 Resources/" + e.path);
                e.prefab = go; e.done = true;
                var w = e.waiting.ToArray(); e.waiting.Clear();
                foreach (var cb in w) cb?.Invoke(go);
            };
        }

        public void Release(string asset, PieceLod lod)
        {
            string key = Key(asset, lod);
            if (!map.TryGetValue(key, out var e)) return;
            if (e.refs <= 0 || --e.refs > 0) return;
            live--;
            e.idleAt = Time.realtimeSinceStartup;
            Dirty = true;
        }

        public void Trim(bool all = false)
        {
            if (!Dirty) return;
            float now = Time.realtimeSinceStartup;
            bool removed = false, left = false;
            var drop = new List<string>();
            foreach (var kv in map)
            {
                var e = kv.Value;
                if (e.refs > 0) continue;
                if (!e.done) { left = true; continue; }   // 还在加载就没人要了：等加载完再卸
                if (all || now - e.idleAt >= Grace) drop.Add(kv.Key); else left = true;
            }
            foreach (var k in drop) { map[k].prefab = null; map.Remove(k); removed = true; }
            Dirty = left;
            if (removed) Resources.UnloadUnusedAssets();
        }
    }

    /// <summary>棋子模型的总入口（换后台就换 Source）。</summary>
    public static class PieceAssets
    {
        public static IPieceAssetSource Source = new ResourcesPieceSource();
        static float lastTrim;

        /// <summary>空闲时调：距上次卸载超过 interval 秒且有不用的模型，才真正卸（UnloadUnusedAssets 要扫一遍，别每帧调）。</summary>
        public static void TrimIfIdle(float interval = 1.5f)
        {
            if (!Source.Dirty || Time.realtimeSinceStartup - lastTrim < interval) return;
            lastTrim = Time.realtimeSinceStartup;
            Source.Trim();
        }
    }
}
