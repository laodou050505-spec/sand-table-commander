using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.Campaign
{
    // Built once for the expedition. The board's baked crops, reeds and grass
    // outside the winding corridor remain in their original scatter tiles.
    internal sealed class RoadGrass : MonoBehaviour
    {
        Mesh mesh;
        Material mat;
        readonly List<(MeshFilter filter, Mesh source, Mesh copy)> tiles = new();

        // Bounds are in board space, including the maximum bend and siege shoulders.
        internal static bool OverlapsRoad(Bounds b) =>
            b.min.x <= .17f && b.max.x >= -.17f && b.min.z <= .45f && b.max.z >= -.45f;

        internal void Build(RoadVerge road, Transform scatter, Material contact)
        {
            transform.localScale = Vector3.one * BoardMap.Yard;
            if (scatter) ClearOldStrip(road,scatter);
            mesh = new Meadow(road).Generate();
            mat = new Material(Resources.Load<Shader>("VergeGrass")) { name = "Verge fescue", renderQueue = 2941 };
            if (road.Lightweight) mat.SetColor("_RootShade", contact.GetColor("_BaseColor"));
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = mesh.subMeshCount == 1 ? new[] { mat } : new[] { mat, contact };
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        void ClearOldStrip(RoadVerge road, Transform scatter)
        {
            foreach (var filter in scatter.GetComponentsInChildren<MeshFilter>(true))
            {
                var source = filter.sharedMesh;
                if (!source || !source.isReadable || source.subMeshCount != 1 ||
                    !source.name.StartsWith("Scatter_")) continue;
                if (!OverlapsRoad(source.bounds)) continue;
                var vertices = source.vertices;
                var removed = new bool[vertices.Length];
                int changed = 0;
                for (int i=0; i<vertices.Length; i++)
                {
                    var p = vertices[i] / BoardMap.Yard;
                    if (Mathf.Abs(p.z) > 43 || road.Across(p.x,p.z) > road.Width+5) continue;
                    removed[i] = true;
                    changed++;
                }
                if (changed == 0) continue;
                var triangles = source.triangles;
                int count = 0;
                for (int i=0; i<triangles.Length; i+=3)
                {
                    if (removed[triangles[i]] || removed[triangles[i+1]] || removed[triangles[i+2]]) continue;
                    triangles[count++] = triangles[i];
                    triangles[count++] = triangles[i+1];
                    triangles[count++] = triangles[i+2];
                }
                var copy = Instantiate(source);
                copy.SetTriangles(triangles,0,count,0,false);
                tiles.Add((filter, source, copy));
                filter.sharedMesh = copy;
            }
        }

        void OnEnable()
        {
            foreach (var tile in tiles)
                if (tile.filter && tile.filter.sharedMesh == tile.source) tile.filter.sharedMesh = tile.copy;
        }

        void OnDisable()
        {
            foreach (var tile in tiles)
                if (tile.filter && tile.filter.sharedMesh == tile.copy) tile.filter.sharedMesh = tile.source;
        }

        void OnDestroy()
        {
            foreach (var tile in tiles) Destroy(tile.copy);
            if (mesh) Destroy(mesh);
            if (mat) Destroy(mat);
        }

        // Only the finished mesh lives beyond setup.
        sealed class Meadow
        {
            readonly RoadVerge road;
            readonly System.Random random = new(53167);
            readonly List<Vector3> points = new(), normals = new();
            readonly List<Color32> colours = new();
            readonly List<Vector2> uv = new();
            readonly List<int> indices = new(), shade = new();
            readonly List<(Vector3 circle, Color32 tint)> crowns = new();

            public Meadow(RoadVerge road) => this.road = road;
            float R(float min, float max) => Mathf.Lerp(min,max,(float)random.NextDouble());
            static float Smooth(float lo, float hi, float value) =>
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(lo,hi,value));

            public Mesh Generate()
            {
                // Intermittent ribbons of longer grass just outside the wheel
                // paths, breaking into smaller islands on the open grazing land.
                if (road.Arena)
                {
                    ArenaRoads.Scatter(random, .46f, (p, along, normal) =>
                    {
                        p += normal * R(-.2f,3.7f);
                        float cover = 1-road.Exposure(p.x,p.y);
                        if (R(0,1) > cover+.12f) return;
                        for (int j=0; j<3; j++)
                            Plant(p+along*R(-1.2f,1.2f)+normal*R(-.6f,.6f),R(.44f,.96f)*(.64f+cover*.6f),false);
                    });
                }
                else SeedCampaignVerge();

                void SeedCampaignVerge()
                {
                    for (int n=0; n<5500; n++)
                    {
                        float z = R(-42,42);
                        if (road.Gate(z)) continue;
                        float bank = R(0,1) < .5f ? -1 : 1;
                        float across = R(road.Width*.59f,road.Width+11);
                        float x = road.Bend(z)+bank*across;
                        float edge = across - road.Width + 1.35f*(Mathf.PerlinNoise(51+x*.25f,87+z*.34f)-.5f);
                        float shoulder = 1-Smooth(.45f,2.65f,Mathf.Abs(edge));
                        float outer = 1-Smooth(6,11,edge);
                        float swath = Mathf.PerlinNoise(186+x*.43f,37+z*.18f);
                        float cover = Smooth(.32f,.72f, swath*.68f + (1-road.Exposure(x,z))*.32f);
                        cover *= outer * Smooth(-2.15f,-.42f,edge);
                        if (R(0,1) > cover*(.51f+.56f*shoulder)) continue;
                        float length = R(.65f,2.4f);
                        float drift = R(-.63f,.63f);
                        float radius = R(.28f,.85f);
                        int count = road.Lightweight ? random.Next(2,5) : random.Next(4,13);
                        float vigour = (.48f+.63f*cover)*R(.73f,1.22f);
                        for (int i=0; i<count; i++)
                        {
                            float t = R(-1,1);
                            float run = t*length;
                            float px = road.Bend(z+run) + bank*across + drift*run + R(-radius,radius);
                            float falloff = 1-.53f*Mathf.Abs(t);
                            Plant(new Vector2(px,z+run),vigour*falloff,false);
                        }
                    }
                }

                // Colonise a single sheltered soil pocket beside a slab, never
                // a full halo. Foliage can lean over the rock, roots cannot.
                foreach (var slab in road.Slabs)
                {
                    if (R(0,1) < .22f) continue;
                    float angle = R(0,Mathf.PI*2);
                    var normal = new Vector2(-slab.axis.y,slab.axis.x);
                    int count = road.Lightweight ? random.Next(3,6) : random.Next(6,17);
                    for (int i=0; i<count; i++)
                    {
                        float a = angle + R(-.93f,.93f);
                        var rim = slab.axis*Mathf.Cos(a)+normal*(slab.aspect*Mathf.Sin(a));
                        Plant(slab.centre + rim*(slab.radius*1.12f+R(.05f,.45f)),R(.43f,1),false);
                    }
                }

                if (!road.Arena && road.Chapter==0) SeedMedian();
                SeedMeadow();
                var result = new Mesh { name = "Wild grass along the track", indexFormat = IndexFormat.UInt32 };
                foreach (var crown in crowns) AddContact(crown.circle,crown.tint,true);
                if (road.Lightweight)
                {
                    // Draw each root fan once, before the blades. Its shader combines
                    // contact shade and distant grass colour. Trees still use shade alone.
                    indices.InsertRange(0, shade);
                    shade.Clear();
                }
                foreach (var tree in road.RootShadows) AddContact(tree,Color.white,false);
                result.SetVertices(points);
                result.SetUVs(0,uv);
                result.subMeshCount = shade.Count == 0 ? 1 : 2;
                result.SetNormals(normals);
                result.SetColors(colours);
                result.SetTriangles(indices,0);
                if (shade.Count > 0) result.SetTriangles(shade,1);
                result.UploadMeshData(true);
                return result;
            }

            void SeedMeadow()
            {
                // Shorter meadows between each shoulder and the outskirts.
                // Neighbouring tufts share a contour and a moisture pocket.
                for (int i=0; i<(road.Arena ? 1800 : 3500); i++)
                {
                    float x = R(-50,50), z = R(-47,47);
                    float distance = road.Across(x,z)-road.Width;
                    if (distance < 4 || road.Gate(z)) continue;
                    float green = .63f*Mathf.PerlinNoise(74+x*.19f,31+z*.33f) + .37f*(1-road.Exposure(x,z));
                    float cover = Smooth(.30f,.70f,green)*Smooth(4,10,distance);
                    if (R(0,1) > cover) continue;
                    float length = R(.63f,2.32f);
                    int count = road.Lightweight ? random.Next(2,4) : random.Next(3,9);
                    float slope = R(-.67f,.67f);
                    for (int j=0; j<count; j++)
                    {
                        float t = R(-1,1);
                        Plant(new Vector2(x+t*length,z+t*slope+R(-.48f,.48f)),
                            (.39f+.53f*cover)*(1-.56f*Mathf.Abs(t)),false);
                    }
                }
                foreach (var (centre,size,trees) in road.Groves)
                {
                    int count = trees ? 85 : 41;
                    float bank = Mathf.Sign(centre.x);
                    for (int i=0; i<count; i++)
                    {
                        float t = R(-1,1);
                        var point = centre+new Vector2(bank*R(-3.8f,.76f),t*R(2,6)*size);
                        Plant(point,R(.56f,1.27f)*(1-.4f*Mathf.Abs(t)),false);
                    }
                }
            }

            // Green cover sampled along FieldGround/Track.png, from bottom to
            // top. Each knot stores board z, offset from the centre in UV, and
            // relative cover. The bare stretch south of -18 has no tall grass.
            static readonly Vector3[] medianProfile =
            {
                new(-42,.04f,0), new(-37,.07f,.19f), new(-33,.01f,.09f), new(-31,0,0),
                new(-18,.05f,0), new(-16,.06f,.64f), new(-11,.02f,.62f), new(-5,.02f,1),
                new(0,.05f,.56f), new(6,.065f,.74f), new(11,.08f,.53f), new(14,.04f,.93f),
                new(18,.01f,.40f), new(23,-.02f,.36f), new(25,-.06f,0),
                new(32,0,.20f), new(38,-.04f,.09f), new(42,-.09f,0)
            };

            void SeedMedian()
            {
                int next = 1;
                for (float z=-41; z<42; z+=R(.15f,.49f))
                {
                    while (z > medianProfile[next].x) next++;
                    var a = medianProfile[next-1];
                    var b = medianProfile[next];
                    var knot = Vector3.Lerp(a,b,Mathf.InverseLerp(a.x,b.x,z));
                    float cover = knot.z * Smooth(.23f,.58f,Mathf.PerlinNoise(141,z*.36f+71));
                    if (R(0,1)>=cover) continue;
                    float axis = knot.y + R(-.043f,.043f);
                    int count = road.Lightweight ? random.Next(3,7) : random.Next(7,18);
                    for (int i=0; i<count; i++)
                    {
                        float run = R(-1,1);
                        float v = z+run*1.46f;
                        float u = Mathf.Clamp(axis+R(-.061f,.061f),-.14f,.14f);
                        float x = road.Bend(v) + 2*road.Width*u;
                        Plant(new Vector2(x,v), R(.28f,.56f)*(.65f+.44f*cover)*(1-.45f*Mathf.Abs(run)),true);
                    }
                }
            }

            // Reuse each tuft's terrain-conforming contact fan for its low-detail
            // colour. Only the grass pass sees the colour, trees get shade only.
            void AddContact(Vector3 crown, Color32 tint, bool tuft)
            {
                int edges = road.Lightweight && tuft ? 5 : 7;
                int centre = points.Count;
                for (int j=-1; j<edges; j++)
                {
                    float a = j * (Mathf.PI*2/edges);
                    float x = crown.x + (j<0 ? 0 : Mathf.Cos(a)*crown.y);
                    float z = crown.z + (j<0 ? 0 : Mathf.Sin(a)*crown.y);
                    uv.Add(new Vector2(.5f,j<0 ? (tuft ? .48f : .8f) : 0));
                    points.Add(new Vector3(x,road.Ground(x,z)+.006f,z));
                    normals.Add(Vector3.up);
                    colours.Add(tint);
                    if (j<0) continue;
                    int next = centre+1+(j+1)%edges, current = centre+1+j;
                    shade.Add(centre); shade.Add(next); shade.Add(current);
                    if (tuft && !road.Lightweight)
                    {
                        indices.Add(centre); indices.Add(next); indices.Add(current);
                    }
                }
            }

            void Plant(Vector2 p, float strength, bool median)
            {
                float x = p.x, z = p.y;
                if (road.Arena && ArenaRoads.Reserved(p)) return;
                if (road.Gate(z) || Mathf.Abs(z)>47 || road.OnStone(p)) return;
                float d = road.Across(x,z);
                if (!median)
                {
                    if (d < road.Width*.62f) return;
                    strength *= Mathf.Lerp(.33f,1,Smooth(.63f,1.04f,d/road.Width));
                }
                float ground = road.Ground(x,z);
                float pocket = (road.Ground(x+.84f,z)+road.Ground(x-.84f,z))*.5f-ground;
                float dry = Mathf.Clamp01(.18f+.65f*Mathf.PerlinNoise(105+x*.39f,193+z*.32f)
                    + R(-.17f,.17f) - 2*pocket);
                if (road.Chapter==1) dry = Mathf.Lerp(dry,1,.78f);
                if (median) dry *= .64f;
                float height = R(.29f,.54f)*strength;
                // The ground map already contains turf. Keep the taller curved
                // silhouettes and their root shadows instead of subpixel stubble.
                if (road.Lightweight && height < .14f) return;
                var root = new Vector3(x,ground-.016f,z);
                var tint = Color.Lerp(new Color(.405f,.525f,.225f),new Color(.69f,.576f,.33f),dry);
                if (height > .12f) crowns.Add((new Vector3(x,Mathf.Max(.26f,height),z),tint));
                var wind = new Vector3(.23f,0,.32f*(Mathf.PerlinNoise(11+x*.22f,47+z*.21f)-.5f));
                bool herb = R(0,1)<.075f;
                int count = road.Lightweight ? random.Next(4,7) : herb ? 7 : random.Next(10,19);
                float phase = R(0,Mathf.PI*2);
                for (int i=0; i<count; i++)
                {
                    float a = phase + i*2.39996f + R(-.33f,.33f);
                    var outwards = new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                    float spread = Mathf.Sqrt(R(0,1));
                    var foot = root + outwards*(spread*height*.23f);
                    bool seed = !herb && i == 0 && height>.33f && R(0,1)<.22f;
                    float length = height*R(.66f,1.22f)*(herb ? .58f : seed ? 1.64f : 1);
                    float bow = herb ? .96f : seed ? .17f : .17f+spread*spread*.88f;
                    var bend = outwards*bow + wind*R(.46f,1.32f);
                    float width = R(.0045f,.011f) * (herb ? 2f : seed ? .48f : 1) * Mathf.Min(1,strength+.4f);
                    if (road.Lightweight) width *= 1.65f;
                    var colour = herb ? new Color(.40f,.51f,.215f) : tint;
                    if (seed || R(0,1)<dry*.32f) colour = new Color(.76f,.65f,.41f);
                    Blade(foot,outwards,bend,bow,length,width,colour*R(.74f,1.14f),herb,seed);
                }
            }

            void Blade(Vector3 foot, Vector3 dir, Vector3 bend, float bow, float height,
                float width, Color tip, bool herb, bool seed)
            {
                var side = new Vector3(-dir.z,0,dir.x);
                float twist = R(-.78f,.78f);
                var baseCol = Color.Lerp(tip*.43f,new Color(.19f,.16f,.075f),.54f);
                int first = points.Count;
                // In table view the short shoots are a few pixels tall. Preserve
                // every root and tip, with extra segments only for visible bends.
                int steps = height > .24f ? 5 : 3;
                if (road.Lightweight)
                {
                    steps = seed ? 3 : herb || height > .33f || (bow > .74f && height > .24f) ? 2 : 1;
                    if (steps == 1) width *= 1.65f;
                }
                for (int i=0; i<=steps; i++)
                {
                    float t = seed && i==steps-1 ? .86f : (float)i/steps;
                    var centre = foot + height*(Vector3.up*(t*(1.13f-.81f*t*bow)) + bend*(t*t));
                    var n = (Vector3.up*(.60f+t)-dir*(.64f-.35f*t)).normalized;
                    var col = Color.Lerp(baseCol,tip,Mathf.SmoothStep(0,1,t));
                    col.a = 1;
                    if (i==steps)
                    {
                        points.Add(centre); normals.Add(n); colours.Add(col);
                        uv.Add(Vector2.zero);
                        int end = first+2*steps;
                        indices.Add(end-2); indices.Add(end-1); indices.Add(end);
                        break;
                    }
                    float taper = herb ? .19f + .91f*Mathf.Sin(t*Mathf.PI) :
                        seed ? (i==steps-1 ? 2.9f : .91f) : .78f + .26f*Mathf.Sin(t*Mathf.PI) - .67f*t*t;
                    var half = (side+dir*(twist*t)).normalized*(width*taper);
                    points.Add(centre-half); points.Add(centre+half);
                    var wing = new Vector2(half.x,half.z);
                    uv.Add(-wing); uv.Add(wing);
                    normals.Add(n); normals.Add(n);
                    colours.Add(col); colours.Add(col);
                    if (i==0) continue;
                    int k = first+2*(i-1);
                    indices.Add(k); indices.Add(k+1); indices.Add(k+3);
                    indices.Add(k); indices.Add(k+3); indices.Add(k+2);
                }
            }
        }
    }
}
