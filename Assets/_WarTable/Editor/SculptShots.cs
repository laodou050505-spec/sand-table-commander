using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 展示雕塑自查截图（12-16）。用户：“要达到封面雕像那样的质感”——所以对照物就是封面主角本身：
    /// 把雕塑临时放到封面主角旁边、放大到同样高、挂到主角的光照层（只吃封面那三盏灯），从正面拍一张并排图；
    /// 再把主角藏起来，雕塑转四个方向各拍一张近景、拍一张头胸特写。拍完全部还原，不存场景。
    /// 输出 Logs/sculpts/&lt;id&gt;_*.png。
    /// </summary>
    public static class SculptShots
    {
        const string OutDir = "Logs/sculpts";

        static GameObject Place(string pieceId, Transform cover, Vector3 local, float height, float yaw)
        {
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(SculptBuilder.PrefabPath(pieceId));
            if (!pf) return null;
            var g = (GameObject)Object.Instantiate(pf, cover);
            g.name = "__sculpt_" + pieceId;
            g.transform.localPosition = local; g.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            g.transform.localScale = Vector3.one * (height / SculptBuilder.Height);
            foreach (var r in g.GetComponentsInChildren<Renderer>(true)) { r.renderingLayerMask = CoverHeroBuilder.HeroLayer; r.shadowCastingMode = ShadowCastingMode.Off; }
            return g;
        }

        public static string Run(string pieceId)
        {
            Directory.CreateDirectory(OutDir);
            var hero = Object.FindFirstObjectByType<WarTable.Game.CoverHero>(FindObjectsInactive.Include);
            if (!hero) return "没找到封面主角（先搭封面）";
            var cover = hero.transform.parent;
            var feet = hero.transform.localPosition;
            float H = CoverHeroBuilder.Height;
            Vector3 W(Vector3 local) => cover.TransformPoint(local);
            var log = "";
            // 只留封面主角和封面的灯：沙盘、招牌、标题字都临时关掉（拍完还原）
            var off = new System.Collections.Generic.List<GameObject>();
            foreach (var r in cover.gameObject.scene.GetRootGameObjects()) if (r != cover.gameObject && r.activeSelf && !r.GetComponentInChildren<Light>()) { r.SetActive(false); off.Add(r); }
            foreach (Transform c in cover) if (c != hero.transform && c.gameObject.activeSelf && !c.GetComponent<Light>()) { c.gameObject.SetActive(false); off.Add(c.gameObject); }
            try
            {

            // 1) 并排：主角原位，雕塑在它右边（玩家视角），同样高
            var g = Place(pieceId, cover, feet + new Vector3(0.34f, 0f, 0f), H, 0f);
            if (!g) return "没有预制体 " + SculptBuilder.PrefabPath(pieceId);
            log += WTCapture.Shot($"{OutDir}/{pieceId}_vs_hero.png", W(feet + new Vector3(0.17f, H * 0.52f, 0.95f)), W(feet + new Vector3(0.17f, H * 0.48f, 0f)), 38f, 1800, 1100) + "\n";
            Object.DestroyImmediate(g);

            // 2) 主角藏起来，雕塑放到主角的位置，四个方向
            bool was = hero.gameObject.activeSelf; hero.gameObject.SetActive(false);
            try
            {
                foreach (var yaw in new[] { 0f, 90f, 180f, 270f })
                {
                    g = Place(pieceId, cover, feet, H, yaw);
                    log += WTCapture.Shot($"{OutDir}/{pieceId}_turn{(int)yaw}.png", W(feet + new Vector3(0f, H * 0.55f, 0.78f)), W(feet + new Vector3(0f, H * 0.47f, 0f)), 40f, 1100, 1300) + "\n";
                    Object.DestroyImmediate(g);
                }
                // 3) 头胸特写（看贴图清不清楚、质感对不对）
                g = Place(pieceId, cover, feet, H, 0f);
                var b = new Bounds(); bool has = false;
                foreach (var r in g.GetComponentsInChildren<Renderer>()) { if (has) b.Encapsulate(r.bounds); else { b = r.bounds; has = true; } }
                var head = new Vector3(b.center.x, b.min.y + b.size.y * 0.78f, b.center.z);
                log += WTCapture.Shot($"{OutDir}/{pieceId}_close.png", head + cover.forward * 0.30f + Vector3.up * 0.03f, head, 36f, 1400, 1400) + "\n";
                Object.DestroyImmediate(g);
            }
            finally { hero.gameObject.SetActive(was); }
            }
            finally { foreach (var o in off) o.SetActive(true); }
            return log;
        }
    }
}
