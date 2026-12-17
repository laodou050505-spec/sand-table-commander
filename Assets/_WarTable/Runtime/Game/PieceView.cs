using UnityEngine;

namespace WarTable.Game
{
    /// <summary>
    /// 一个棋子模型的“壳”（12-17 第 2 步：展示台、备战托盘、拿在手里的棋子共用）。
    /// Bind(id) → 向 PieceAssets 要货架档（异步）→ 到了实例化、按目标高度缩放；Hero(true) 临时换细看档；Clear() 全部还回去。
    /// 加载用 token：换了棋子 / 清掉之后，旧请求晚到的回调作废。
    /// </summary>
    public sealed class PieceView
    {
        public string id, asset;
        public readonly Transform holder;
        public GameObject go, hero;
        /// <summary>缩放后整尊（含岩座）的高 / 最大占地边长（holder 局部，米）。</summary>
        public float height, foot;
        /// <summary>整尊（含往外伸的手臂、盾、旗）绕底座中心竖轴的外接圆半径（holder 局部，米）。两尊的底座中心距离 ≥ 半径之和 → 怎么转都不会穿模。</summary>
        public float radius;
        public bool Loading { get; private set; }
        public bool Ready => go;
        public System.Action<PieceView> onReady;
        uint layer = SculptLayer;
        int token, heroToken; bool heroWanted; GameObject heroPf;

        /// <summary>陈列架雕塑的光照层（和封面主角同一层）；展示台另用一层，两边的灯互不串。</summary>
        public const uint SculptLayer = 2u, DeskLayer = 8u;

        public PieceView(Transform parent, string name)
        {
            holder = new GameObject(name).transform;
            holder.SetParent(parent, false);
        }

        /// <summary>换成 newId（同一个不动）。targetH = 整尊高；maxFoot &gt; 0 时占地超了再缩（托盘格子）。</summary>
        public void Bind(string newId, float targetH, float maxFoot = 0f)
        {
            if (id == newId) return;
            Clear();
            if (newId == null) return;
            var d = PieceCatalog.Get(newId);
            if (!d.Valid) return;
            id = newId; asset = d.asset; Loading = true;
            int tk = ++token;
            PieceAssets.Source.Request(asset, PieceLod.Shelf, pf =>
            {
                if (tk != token || !holder) return;
                Loading = false;
                if (!pf || !Sculpt(pf, id)) return;
                go = Object.Instantiate(pf, holder, false);
                go.name = id;
                Prep(go, layer);
                Fit(targetH, maxFoot);
                if (heroWanted && heroPf && !hero) Attach();
                onReady?.Invoke(this);
            });
        }

        public void Clear()
        {
            token++;
            Hero(false);
            if (id != null) PieceAssets.Source.Release(asset, PieceLod.Shelf);
            if (go) Object.Destroy(go);
            go = null; id = null; asset = null; Loading = false; height = foot = radius = 0f;
        }

        /// <summary>细看档：on = 要（到了顶替货架档），off = 还回去、换回货架档。</summary>
        public void Hero(bool on)
        {
            if (on == heroWanted || (on && id == null)) return;
            heroWanted = on;
            if (on)
            {
                int tk = ++heroToken;
                PieceAssets.Source.Request(asset, PieceLod.Hero, pf =>
                {
                    if (tk != heroToken || !heroWanted || !holder) return;
                    if (!pf || !Sculpt(pf, id)) return;
                    heroPf = pf;
                    if (go) Attach();
                });
            }
            else
            {
                heroToken++;
                PieceAssets.Source.Release(asset, PieceLod.Hero);
                if (hero) Object.Destroy(hero);
                hero = null; heroPf = null;
                if (go) go.SetActive(true);
            }
        }

        public bool HeroShown => hero && hero.activeSelf;

        void Attach()
        {
            hero = Object.Instantiate(heroPf, holder, false);
            hero.name = id + "_hero";
            Prep(hero, layer);
            hero.transform.localScale = go.transform.localScale;
            go.SetActive(false);
        }

        /// <summary>换光照层（拿着的棋子靠近陈列架用架子的灯、靠近展示台用展示台的灯）。</summary>
        public void SetLayer(uint l)
        {
            if (layer == l) return;
            layer = l;
            if (go) SetLayer(go, l);
            if (hero) SetLayer(hero, l);
        }

        static void SetLayer(GameObject g, uint l) { foreach (var r in g.GetComponentsInChildren<Renderer>(true)) if (r.enabled) r.renderingLayerMask = l; }

        /// <summary>按整尊高缩放（量的是相对 holder 的网格包围盒，不受 holder 当前缩放影响——holder 缩成 0 时也量得准）。</summary>
        void Fit(float targetH, float maxFoot)
        {
            var b = LocalBounds(go.transform, holder, out float r);
            float k = targetH / Mathf.Max(1e-4f, b.size.y);
            float f = Mathf.Max(b.size.x, b.size.z) * k;
            if (maxFoot > 0f && f > maxFoot) k *= maxFoot / f;
            go.transform.localScale *= k;
            height = b.size.y * k; foot = Mathf.Max(b.size.x, b.size.z) * k; radius = r * k;
        }

        static Bounds LocalBounds(Transform root, Transform space, out float radius)
        {
            bool any = false; var bb = new Bounds(); radius = 0f;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(false))
            {
                var r = mf.GetComponent<Renderer>();
                if (!mf.sharedMesh || !r || !r.enabled) continue;
                var m = Rel(mf.transform, space);
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var c = m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    radius = Mathf.Max(radius, new Vector2(c.x, c.z).magnitude);   // 每块网格自己的包围盒角点（比整尊一个大盒子紧）
                    if (!any) { bb = new Bounds(c, Vector3.zero); any = true; } else bb.Encapsulate(c);
                }
            }
            return bb;
        }

        static Matrix4x4 Rel(Transform t, Transform space)
        {
            var m = Matrix4x4.identity;
            while (t && t != space) { m = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * m; t = t.parent; }
            return m;
        }

        /// <summary>12-17 用户：只用第二版的展示雕塑（一整件、固定姿势、不会动）；带骨骼 / 动画的一律不上架。</summary>
        public static bool Sculpt(GameObject pf, string id)
        {
            if (!pf.GetComponentInChildren<Animator>(true) && !pf.GetComponentInChildren<SkinnedMeshRenderer>(true)) return true;
            Debug.LogError("[Pieces] " + id + " 不是展示雕塑（带骨骼 / 动画），不上架");
            return false;
        }

        public static void Prep(GameObject go, uint layer)
        {
            go.transform.localPosition = Vector3.zero; go.transform.localRotation = Quaternion.identity;
            foreach (var lod in go.GetComponentsInChildren<LODGroup>(true)) lod.ForceLOD(0);
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name == "ContactShadow") { r.enabled = false; continue; }
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.renderingLayerMask = layer;
            }
        }
    }
}
