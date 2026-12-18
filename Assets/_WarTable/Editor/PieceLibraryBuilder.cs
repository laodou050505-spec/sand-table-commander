using UnityEditor;
using UnityEngine;
using WarTable.Game;
using WarTable.XR;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 棋子库（12-15）：把 PieceLibrary 摆进场景、接上材质和引用，顺手设好纸片贴图的导入（文字要清楚：不压糊、透明边干净）。
    /// 用法：cs.py 'result.Log(WarTable.EditorTools.PieceLibraryBuilder.Add());'；WTBuild.BuildApk 每次重建封面后也会调用。
    /// </summary>
    public static class PieceLibraryBuilder
    {
        const string UiDir = "Assets/_WarTable/Resources/Pieces/ui";

        [MenuItem("WarTable/棋子库/摆进场景")]
        static void Menu() => Debug.Log(Add());

        public static string Add()
        {
            int tex = SetupTextures();
            var game = Object.FindFirstObjectByType<WarGame>(FindObjectsInactive.Include);
            var menu = Object.FindFirstObjectByType<MenuCover>(FindObjectsInactive.Include);
            if (!game || !menu) return "没找到 WarGame / MenuCover，先跑 GameSetup";
            var lib = Object.FindFirstObjectByType<PieceLibrary>(FindObjectsInactive.Include);
            if (!lib) lib = new GameObject("PieceLibrary").AddComponent<PieceLibrary>();
            lib.menu = menu;
            lib.mr = menu.mr ? menu.mr : Object.FindFirstObjectByType<MRInput>(FindObjectsInactive.Include);
            lib.editorEye = menu.editorEye;
            lib.view = game.view;
            EnsureSculpts(out string pfNote);   // 12-17：雕塑放 Resources、运行时按需加载，场景不再引用预制体
            lib.walnut = Walnut();
            lib.iron = AssetDatabase.LoadAssetAtPath<Material>("Assets/_WarTable/Art/Materials/M_GrimIron.mat");
            lib.brass = AssetDatabase.LoadAssetAtPath<Material>("Assets/_WarTable/Art/Materials/M_Brass.mat");
            lib.haloTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_WarTable/Art/Textures/Cover6/fx_halo@1600x1600.png");
            lib.sunTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_WarTable/Art/Textures/Cover6/fx_sun@1104x1104.png");
            lib.ruleTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_WarTable/Art/Textures/Cover6/fx_rule@700x60.png");
            lib.distance = 0.64f; lib.below = 0.37f;
            game.library = lib;
            lib.gameObject.SetActive(false);
            EditorUtility.SetDirty(lib); EditorUtility.SetDirty(game);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(lib.gameObject.scene);
            return $"棋子库已摆进场景（{pfNote}，纸片贴图 {tex} 张，木 {(lib.walnut ? "有" : "缺")} / 铁 {(lib.iron ? "有" : "缺")} / 铜 {(lib.brass ? "有" : "缺")} / 日轮 {(lib.haloTex ? "有" : "缺")}，view {(lib.view ? "有" : "缺")}）";
        }

        /// <summary>
        /// 棋子库只用第二版的展示雕塑（一整件、固定姿势、没有骨骼和动画；12-17 用户：第一版绑骨机甲棋子不要了）。
        /// 每个棋子两档预制体都放在 Resources/Pieces/sculpts：&lt;id&gt;（高精度，转台细看）+ &lt;id&gt;_lo（低精度，货架）；
        /// 贴图 / 模型 / SculptBuilder 比预制体新、或预制体还没有时才重做。场景不引用它们（运行时 PieceAssets 按需加载）。
        /// </summary>
        public static void EnsureSculpts(out string note)
        {
            int ok = 0, rebuilt = 0, noLo = 0; var missing = new System.Collections.Generic.List<string>();
            var seen = new System.Collections.Generic.HashSet<string>();
            foreach (var d in PieceCatalog.All)
            {
                if (!seen.Add(d.asset)) continue;
                if (!SculptBuilder.Ready(d.asset)) { missing.Add(d.asset); continue; }
                string a = d.asset, n = SculptBuilder.AssetName(a);
                var t0 = Newest($"{WTArt.P2Dst}/{n}/mask.png", $"{WTArt.P2Src}/{n}/final/lod0.fbx", $"{WTArt.P2Dst}/{n}/lo/mask.png", $"{WTArt.P2Src}/{n}/final/lod_lo.fbx", "Assets/_WarTable/Editor/SculptBuilder.cs");
                bool stale = !System.IO.File.Exists(SculptBuilder.PrefabPath(a)) || System.IO.File.GetLastWriteTimeUtc(SculptBuilder.PrefabPath(a)) < t0
                    || SculptBuilder.ReadyLo(a) && (!System.IO.File.Exists(SculptBuilder.PrefabPath(a, true)) || System.IO.File.GetLastWriteTimeUtc(SculptBuilder.PrefabPath(a, true)) < t0);
                if (stale) { if (SculptBuilder.Build(a)) rebuilt++; else { missing.Add(a); continue; } }
                if (!SculptBuilder.ReadyLo(a)) noLo++;
                ok++;
            }
            if (missing.Count > 0) Debug.LogWarning("[PieceLibraryBuilder] 这些模型还没有展示雕塑，对应棋子不上架：" + string.Join(", ", missing));
            note = $"展示雕塑 {ok} 个（本次重做 {rebuilt}，缺低精度版 {noLo}，缺雕塑 {missing.Count}）";
        }

        static System.DateTime Newest(params string[] files)
        {
            var t = System.DateTime.MinValue;
            foreach (var f in files) if (System.IO.File.Exists(f)) { var w = System.IO.File.GetLastWriteTimeUtc(f); if (w > t) t = w; }
            return t;
        }

        /// <summary>陈列架用的胡桃木：真木纹（walnut_wood，横纹），MiniLit 和沙盘其他木件同一套光照。</summary>
        static Material Walnut()
        {
            const string path = "Assets/_WarTable/Art/Materials/M_PieceWalnut.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!m) { m = new Material(Shader.Find("WarTable/MiniLit")) { name = "M_PieceWalnut" }; AssetDatabase.CreateAsset(m, path); }
            m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_WarTable/Art/Textures/walnut_wood.png"));
            m.SetColor("_BaseColor", new Color(0.86f, 0.8f, 0.74f));
            m.SetFloat("_UseVertexColor", 0f);
            m.SetFloat("_Desat", 0.05f);
            EditorUtility.SetDirty(m);
            return m;
        }

        static int SetupTextures()
        {
            int n = 0;
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { UiDir }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (AssetImporter.GetAtPath(path) is not TextureImporter ti) continue;
                n++;
                var a = ti.GetPlatformTextureSettings("Android");
                if (ti.alphaIsTransparency && ti.wrapMode == TextureWrapMode.Clamp && a.overridden && a.format == TextureImporterFormat.ASTC_4x4) continue;
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = true; ti.alphaSource = TextureImporterAlphaSource.FromInput; ti.alphaIsTransparency = true;
                ti.wrapMode = TextureWrapMode.Clamp; ti.mipmapEnabled = true; ti.anisoLevel = 4;
                ti.npotScale = TextureImporterNPOTScale.None;
                ti.textureCompression = TextureImporterCompression.CompressedHQ;
                a.overridden = true; a.maxTextureSize = 1024; a.format = TextureImporterFormat.ASTC_4x4;
                ti.SetPlatformTextureSettings(a);
                ti.SaveAndReimport();
            }
            return n;
        }
    }
}
