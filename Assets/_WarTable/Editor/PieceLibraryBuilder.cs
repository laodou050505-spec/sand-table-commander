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
            lib.piecePrefabs = BuildPiecePrefabs(out string pfNote);
            lib.walnut = Walnut();
            lib.iron = AssetDatabase.LoadAssetAtPath<Material>("Assets/_WarTable/Art/Materials/M_GrimIron.mat");
            lib.distance = 0.64f; lib.below = 0.37f;
            game.library = lib;
            lib.gameObject.SetActive(false);
            EditorUtility.SetDirty(lib); EditorUtility.SetDirty(game);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(lib.gameObject.scene);
            return $"棋子库已摆进场景（{pfNote}，纸片贴图 {tex} 张，木 {(lib.walnut ? "有" : "缺")} / 铁 {(lib.iron ? "有" : "缺")}，view {(lib.view ? "有" : "缺")}）";
        }

        /// <summary>12-15：40K 机甲棋子的预制体。模型（Demo/troops/&lt;id&gt;.fbx）比预制体新、或预制体还没有时才重建。</summary>
        static GameObject[] BuildPiecePrefabs(out string note)
        {
            var list = new System.Collections.Generic.List<GameObject>(); int built = 0, missing = 0;
            int sculpts = 0;
            foreach (var d in PieceCatalog.All)
            {
                // 12-16：展示雕塑做好了就用雕塑（一整件、固定姿势、封面主角那套质感）；没做好的先用旧的绑骨机甲顶着
                if (SculptBuilder.Ready(d.id))
                {
                    var sp = AssetDatabase.LoadAssetAtPath<GameObject>(SculptBuilder.PrefabPath(d.id));
                    string tex = $"{WTArt.P2Dst}/{SculptBuilder.AssetName(d.id)}/mask.png", mdl = $"{WTArt.P2Src}/{SculptBuilder.AssetName(d.id)}/final/lod0.fbx";
                    if (!sp || System.IO.File.GetLastWriteTimeUtc(tex) > System.IO.File.GetLastWriteTimeUtc(SculptBuilder.PrefabPath(d.id))
                        || System.IO.File.GetLastWriteTimeUtc(mdl) > System.IO.File.GetLastWriteTimeUtc(SculptBuilder.PrefabPath(d.id))
                        || System.IO.File.GetLastWriteTimeUtc("Assets/_WarTable/Editor/SculptBuilder.cs") > System.IO.File.GetLastWriteTimeUtc(SculptBuilder.PrefabPath(d.id)))
                        sp = SculptBuilder.Build(d.id);
                    if (sp) { list.Add(sp); sculpts++; continue; }
                }
                string fbx = $"{DemoFigures.Dir}/troops/{d.id}.fbx", pfPath = $"{DemoFigures.PieceDir}/{d.id}.prefab";
                if (!System.IO.File.Exists(fbx)) { missing++; continue; }
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>(pfPath);
                if (!pf || System.IO.File.GetLastWriteTimeUtc(fbx) > System.IO.File.GetLastWriteTimeUtc(pfPath) || System.IO.File.GetLastWriteTimeUtc("Assets/_WarTable/Editor/DemoFigures.cs") > System.IO.File.GetLastWriteTimeUtc(pfPath))
                { pf = DemoFigures.BuildPiece(d.id, d.troop); if (pf) built++; }
                if (pf) list.Add(pf);
            }
            note = $"棋子 {list.Count} 个（展示雕塑 {sculpts}，绑骨机甲本次重建 {built}，未组装 {missing}）";
            return list.ToArray();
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
