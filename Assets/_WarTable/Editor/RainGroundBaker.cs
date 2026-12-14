using System.IO;
using UnityEditor;
using UnityEngine;
using static UnityEngine.Mathf;

namespace WarTable.EditorTools
{
    // One linear mask in board UV. Bake the road distance and fine breakup here, not per eye.
    public static class RainGroundBaker
    {
        const int N = 1536;
        const string FileName = "Assets/_WarTable/Resources/RainGround.png";
        static float Noise(float x, float z) => Clamp01(.5f + (PerlinNoise(x + 173.5f, z + 91.7f) - .5f) * 1.55f);
        static float Ramp(float a, float b, float v) => SmoothStep(0, 1, InverseLerp(a,b,v));

        [MenuItem("WarTable/地形/烘焙中古雨后车辙与洼地")]
        public static void Bake()
        {
            var pixels = new Color32[N * N];
            int wet = 0, track = 0;
            for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                float x = ((i + .5f) * 2 / N - 1) * BoardMap.HalfX;
                float z = ((j + .5f) * 2 / N - 1) * BoardMap.HalfZ;
                float broad = Noise(x * .048f, z * .048f);
                float wash = Noise(x * .14f + broad, z * .19f);
                float clay = Noise(x * .39f + z * .18f, z * .62f - x * .24f);
                float broken = Noise(x * 1.48f, z * 1.48f);
                float silt = Noise(x * 3.2f, z * 3.2f);
                float bend = (wash - .5f) * .62f + (clay - .5f) * .18f;
                float dist = BoardMap.RoadDistance(x + bend, z - bend * .83f);
                float width = .94f + .16f * (broad - .5f) + .08f * (broken - .5f);
                float tread = Abs(dist - width);
                float wheel = 1 - Ramp(.06f, .39f + .14f * clay, tread);
                float groove = 1 - Ramp(.018f, .12f + .30f * wash, tread);
                float pond = .46f * wash + .30f * clay + .15f * broken + .09f * silt;
                float pools = Ramp(.71f, .815f, pond + .08f * (broad - .5f));
                float water = Max(pools, groove * Ramp(.39f, .665f, pond));
                // Fade tracks out at dead ends rather than drawing a bright semicircle.
                if (Abs(z) > 56 || x < -60) water *= 1 - Ramp(.5f,1,Max(Abs(z)/62f,-x/74f));
                float wetness = Clamp01((pond - .5f) * 1.32f + .5f + .14f * (broad - .5f));
                float sun = Ramp(.21f, .78f, .73f * Noise(.017f*x+.012f*z, .021f*z-.013f*x) + .27f * broad);
                if (wheel > .5f) track++;
                if (water > .5f) wet++;
                pixels[j*N+i] = new Color(wheel, water, wetness, sun);
            }
            var tex = new Texture2D(N,N,TextureFormat.RGBA32,false,true);
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(FileName, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(FileName, ImportAssetOptions.ForceSynchronousImport);
            var imp = (TextureImporter)AssetImporter.GetAtPath(FileName);
            imp.sRGBTexture = imp.alphaIsTransparency = false;
            imp.mipmapEnabled = true;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.filterMode = FilterMode.Trilinear;
            imp.anisoLevel = 2;
            var android = imp.GetPlatformTextureSettings("Android");
            android.overridden = true;
            android.maxTextureSize = 2048;
            android.format = TextureImporterFormat.ASTC_4x4;
            imp.SetPlatformTextureSettings(android);
            imp.SaveAndReimport();
            Debug.Log($"[RainGround] {N}x{N}, tracks {track}, pooled {wet}");
        }

        public static void Inspect()
        {
            Bake();
            CascadeBuilder.BakeBank();
            CascadeReview.Check();
        }
    }
}
