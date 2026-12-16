using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using WarTable.Game;
using static UnityEngine.Mathf;

namespace WarTable.EditorTools
{
    // One board-space sample instead of evaluating multiple noise octaves for both eyes.
    public static class FieldSurfaceBaker
    {
        const int N = 1024;
        const float X = BoardMap.HalfX * BoardMap.Yard, Z = BoardMap.HalfZ * BoardMap.Yard;
        const string Path = "Assets/_WarTable/Resources/FieldSurface.png";

        static float Noise(float x, float z) => Clamp01(0.5f + (PerlinNoise(x + 83.24f, z + 125.74f) - 0.5f) * 1.65f);

        [MenuItem("WarTable/地形/烘焙林下遮蔽与土壤分布")]
        public static void Bake()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity");
            var board = GameObject.Find(BoardBuilder.Root).transform;
            var look = board.Find("Terrain").GetComponent<EraLook>();
            int previous = Settings.EraOverride;
            var shade = new float[N*N];
            int count = 0;
            try
            {
                Settings.EraOverride = 0;
                look.PreviewEra(0);
                foreach (var tree in board.GetComponentsInChildren<LODGroup>())
                {
                    var lod = tree.GetLODs();
                    if (lod.Length == 0 || lod[0].renderers.Length == 0) continue;
                    var r = lod[0].renderers[0];
                    if (!r || !r.enabled || !r.sharedMaterial || r.sharedMaterial.shader.name != "WarTable/Woodland") continue;
                    var p = board.InverseTransformPoint(tree.transform.position);
                    float radius = Clamp(tree.size * tree.transform.lossyScale.y / board.lossyScale.y * 0.40f, 0.012f, 0.066f);
                    float u = (0.5f + p.x / (2*X))*N - 0.5f, v = (0.5f + p.z / (2*Z))*N - 0.5f;
                    int d = CeilToInt(radius * N / (2*Z));
                    for (int j = Max(0, FloorToInt(v)-d); j <= Min(N-1, CeilToInt(v)+d); j++)
                    for (int i = Max(0, FloorToInt(u)-d); i <= Min(N-1, CeilToInt(u)+d); i++)
                    {
                        float dx = (i-u) * 2*X / N, dz = (j-v) * 2*Z / N;
                        float q = (dx*dx + dz*dz) / (radius*radius);
                        float ao = 0.56f*Exp(-q*4f) + 0.44f*Exp(-q*48f);
                        shade[j*N+i] = Max(shade[j*N+i], ao);
                    }
                    count++;
                }
            }
            finally
            {
                Settings.EraOverride = previous;
                look.PreviewEra(Settings.Era);
            }
            if (count == 0) throw new System.InvalidOperationException("No woodland found on the medieval board");
            var pixels = new Color32[N*N];
            for (int j=0; j<N; j++)
            for (int i=0; i<N; i++)
            {
                float x = ((i+0.5f)/N*2-1)*X, z = ((j+0.5f)/N*2-1)*Z;
                float drift = Noise(7*x, 7*z)-0.5f;
                float a = 18*x + drift, b = 18*z - 0.7f*drift;
                float turf = Noise(a,b)*0.76f + Noise(-b*0.32f,a*0.32f)*0.24f;
                float soil = Noise(2.9f*a-1.8f*b,1.8f*a+2.9f*b);
                float grit = Noise(x*144,z*144)*0.67f + Noise(z*251,x*251)*0.33f;
                pixels[j*N+i] = new Color(turf, soil, shade[j*N+i], grit);
            }
            var t = new Texture2D(N,N,TextureFormat.RGBA32,false,true);
            t.SetPixels32(pixels);
            t.Apply();
            File.WriteAllBytes(Path,t.EncodeToPNG());
            Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(Path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(Path);
            imp.sRGBTexture = imp.alphaIsTransparency = false;
            imp.mipmapEnabled = true;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.filterMode = FilterMode.Trilinear;
            imp.anisoLevel = 4;
            var android = imp.GetPlatformTextureSettings("Android");
            android.overridden = true;
            android.format = TextureImporterFormat.ASTC_4x4;
            imp.SetPlatformTextureSettings(android);
            imp.SaveAndReimport();
            Debug.Log($"[FieldSurface] {count} trees, {N}x{N}");
        }

        public static void Inspect() { Bake(); LandscapeBuilder.Inspect(); }
    }
}
