using System.Collections.Generic;
using UnityEngine;

namespace WarTable.Game
{
    // Atlas layout and engraving source: Tools/skirmish_inlay.swift.
    // One opaque mesh per tray or medallion, regardless of the number of sockets.
    public sealed class SkirmishInlay : MonoBehaviour
    {
        static Texture2D atlas;
        static Texture2D Atlas => atlas ? atlas : atlas = Resources.Load<Texture2D>("SkirmishInlay");
        static Material enamel;
        static Sprite normal, highlighted, strip;

        public static Sprite Strip => strip ? strip : strip = Sprite.Create(Atlas,
            new Rect(892, 368, 120, 120), Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect, Vector4.one * 22);

        public static Sprite Plaque(bool hot)
        {
            ref var sprite = ref (hot ? ref highlighted : ref normal);
            if (!sprite)
                sprite = Sprite.Create(Atlas, new Rect(hot ? 516 : 4, 34, 504, 188),
                    Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
            return sprite;
        }

        Mesh mesh;
        void OnDestroy() { if (mesh) Destroy(mesh); }

        // Build in the player's view: positive local X is left, positive Z is near.
        class Surface
        {
            readonly List<Vector3> points = new();
            readonly List<Vector2> uv = new();
            readonly List<int> triangles = new();

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float x, float y, float w = 0, float h = 0)
            {
                int i = points.Count;
                points.Add(a); points.Add(b); points.Add(c); points.Add(d);
                uv.Add(new(x, y)); uv.Add(new(x+w, y)); uv.Add(new(x+w, y+h)); uv.Add(new(x, y+h));
                triangles.Add(i); triangles.Add(i+1); triangles.Add(i+2);
                triangles.Add(i); triangles.Add(i+2); triangles.Add(i+3);
            }

            public void Rim(Vector3[] from, Vector3[] to, int metal)
            {
                for (int i = 0; i < from.Length; i++)
                {
                    int j = (i+1) % from.Length;
                    if (metal < 0) Quad(from[i], from[j], to[j], to[i], 530, 690, 330, -150);
                    else Quad(from[i], from[j], to[j], to[i], 576 + 128 * metal, 738);
                }
            }

            public void Cap(Vector3 a, Vector3 b, float mid, float scale)
            {
                int i = points.Count;
                points.Add(new(0,a.y,0)); points.Add(a); points.Add(b);
                float y = scale == 0 ? 738 : 256;
                uv.Add(new(mid,y)); uv.Add(new(mid-a.x*scale,y+a.z*scale)); uv.Add(new(mid-b.x*scale,y+b.z*scale));
                triangles.Add(i); triangles.Add(i+1); triangles.Add(i+2);
            }

            public void Finish(Transform parent)
            {
                if (!enamel)
                {
                    enamel = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Skirmish enamel" };
                    enamel.SetTexture("_BaseMap", Atlas);
                    enamel.SetFloat("_Smoothness", .32f);
                }
                var go = parent.gameObject;
                var mesh = new Mesh { name = go.name + " Inlay" };
                for (int i = 0; i < uv.Count; ++i) uv[i] = new Vector2(uv[i].x, 1024 - uv[i].y) / 1024f;
                mesh.SetVertices(points);
                mesh.SetUVs(0, uv);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateNormals();
                mesh.UploadMeshData(true);
                go.AddComponent<SkirmishInlay>().mesh = mesh;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = enamel;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        public static void Tray(Transform kit, float cx, float cz, int columns, int rows, float pitch, bool blue)
        {
            var tray = new GameObject(blue ? "Tray_Kingdom" : "Tray_Clan").transform;
            tray.SetParent(kit, false);
            tray.localPosition = new Vector3(cx, 0, cz);
            var surface = new Surface();
            float halfW = columns * pitch / 2, halfD = rows * pitch / 2;
            Vector3[] Edge(float y, float margin)
            {
                float x = halfW + margin, z = halfD + margin;
                return new Vector3[] { new(x,y,-z), new(-x,y,-z), new(-x,y,z), new(x,y,z) };
            }
            var foot = Edge(-.004f,.002f);
            var baseEdge = Edge(-.001f,.005f);
            var rail = Edge(.008f,.005f);
            var lip = Edge(.011f,.003f);
            var inside = Edge(.011f,0);
            surface.Quad(foot[3],foot[2],foot[1],foot[0],530,530,330,155);
            surface.Rim(foot,baseEdge,1);
            surface.Rim(baseEdge,rail,-1);
            surface.Rim(rail,lip,0);
            surface.Rim(lip,inside,1);
            for (int j = 0; j < rows; j++)
            for (int i = 0; i < columns; i++)
            {
                float x = halfW-i*pitch, z = j*pitch-halfD;
                surface.Quad(new(x,.011f,z),new(x-pitch,.011f,z),new(x-pitch,.011f,z+pitch),new(x,.011f,z+pitch),
                    blue ? 3 : 259,515,250,250);
            }
            surface.Finish(tray);
        }

        public static void Medal(Transform parent, float radius, bool link)
        {
            const int segments = 48;
            Vector3[] Ring(float y, float fraction)
            {
                var p = new Vector3[segments];
                for (int i = 0; i < segments; i++)
                {
                    float a = i * (2 * Mathf.PI / segments);
                    p[i] = new Vector3(-Mathf.Sin(a)*radius*fraction, y, -Mathf.Cos(a)*radius*fraction);
                }
                return p;
            }
            var surface = new Surface();
            float height = link ? .013f : .010f;
            // 展台底托收敛至圆盘正下方内径，避免顶边探出多余棕色木块
            float w = radius * .44f;
            Vector3[] Support(float y) => new Vector3[] {
                new(w,y,-.048f), new(-w,y,-.048f), new(-w,y,0f), new(w,y,0f) };
            var lower = Support(-.014f);
            var upper = Support(-.005f);
            surface.Rim(lower, upper, -1);
            surface.Quad(upper[0],upper[1],upper[2],upper[3],530,530,330,155);
            surface.Quad(lower[3],lower[2],lower[1],lower[0],530,530,330,155);
            var foot = Ring(-.003f,.96f);
            var rim = Ring(0,1.04f);
            var shoulder = Ring(height-.004f,1.04f);
            var top = Ring(height,1);
            surface.Rim(foot,rim,1);
            surface.Rim(rim,shoulder,2);
            surface.Rim(shoulder,top,0);
            float mid = link ? 256 : 768;
            // A clipped polygon fan follows the round edge without a transparent surface.
            for (int i = 0; i < segments; i++)
            {
                int j = (i+1) % segments;
                surface.Cap(top[i],top[j],mid,246f/radius);
                surface.Cap(foot[j],foot[i],576,0);
            }
            surface.Finish(parent);
        }
    }
}
