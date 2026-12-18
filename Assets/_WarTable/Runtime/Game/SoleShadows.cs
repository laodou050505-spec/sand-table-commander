using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.Game
{
    // One terrain-conforming mesh for the visible infantry. Footprints are
    // submitted after posing, so hiding a unit also removes its two shadows.
    internal sealed class SoleShadows
    {
        const int Sides = 12;
        static readonly Vector2[] circle = Circle();
        readonly List<Vector3> points = new();
        readonly List<Vector2> opacity = new();
        readonly List<int> triangles = new();
        Mesh mesh;
        Material material;
        MeshRenderer renderer;
        bool collecting;

        static Vector2[] Circle()
        {
            var unit = new Vector2[Sides];
            for (int i=0; i<Sides; ++i)
            {
                float angle = i * (2*Mathf.PI/Sides);
                unit[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
            return unit;
        }

        public void Begin(Transform armies)
        {
            if (!renderer)
            {
                var go = new GameObject("BootContactShadows");
                go.transform.SetParent(armies,false);
                mesh = new Mesh { name = "BootContactShadows", indexFormat = IndexFormat.UInt32 };
                mesh.MarkDynamic();
                material = new Material(Shader.Find("WarTable/CoverUnlit")) { name = "Boot occlusion", renderQueue = 2951 };
                material.SetFloat("_VFade",1);
                material.SetColor("_BaseColor",new Color(.049f,.039f,.031f,.87f));
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
            points.Clear();
            opacity.Clear();
            triangles.Clear();
            collecting = true;
        }

        public void Foot(Vector3 ankle, Vector3 toe, float gap, float size,
            SoleGrounding.Buffer surface, Func<float,float,(Vector3 pos,Vector3 up)> ground)
        {
            if (!collecting || size <= 0) return;
            float unit = BoardMap.Yard * size;
            float raised = Mathf.Max(0, gap / unit);
            float density = 1 / (1 + 85*raised*raised);
            if (density < .025f) return;

            var forward = toe-ankle;
            forward.y = 0;
            float span = forward.magnitude;
            if (span < .001f*unit) return;
            forward /= span;
            var side = new Vector3(forward.z,0,-forward.x);
            var mid = Vector3.Lerp(ankle,toe,.57f);
            // Spread the penumbra as a foot lifts. Keep the end still in
            // contact darker through heel strike and toe-off.
            float pitch = Mathf.Clamp((toe.y-ankle.y -
                (surface.Height(toe,ground)-surface.Height(ankle,ground))) / (.17f*unit),-1,1);
            float width = (.255f + raised*.42f)*unit;
            float length = width + span*.58f;
            int start = points.Count;
            for (int ring=0; ring<3; ring++)
            {
                float r = ring==0 ? .39f : ring==1 ? .67f : 1;
                float alpha = density * (ring==0 ? 1 : ring==1 ? .54f : 0);
                for (int i=0; i<Sides; ++i)
                {
                    var d = circle[i];
                    var p = mid + (forward*(length*d.y) + side*(width*d.x))*r;
                    p.y = surface.Height(p,ground) + .000075f;
                    points.Add(p);
                    opacity.Add(new Vector2(.5f,alpha*(1-.76f*Mathf.Max(0,pitch*d.y))));
                    int a = start+ring*Sides+i, b = start+ring*Sides+(i+1)%Sides;
                    if (ring==0)
                    {
                        if (i>0 && i<Sides-1)
                        {
                            triangles.Add(start); triangles.Add(b); triangles.Add(a);
                        }
                        continue;
                    }
                    triangles.Add(a-Sides); triangles.Add(b); triangles.Add(a);
                    triangles.Add(a-Sides); triangles.Add(b-Sides); triangles.Add(b);
                }
            }
        }

        public void End()
        {
            collecting = false;
            renderer.enabled = points.Count != 0;
            mesh.Clear();
            if (!renderer.enabled) return;
            mesh.SetVertices(points);
            mesh.SetUVs(0,opacity);
            mesh.SetTriangles(triangles,0);
        }

        public void Clear()
        {
            collecting = false;
            if (renderer) renderer.enabled = false;
            renderer = null;
            if (mesh) UnityEngine.Object.Destroy(mesh);
            if (material) UnityEngine.Object.Destroy(material);
        }
    }
}
