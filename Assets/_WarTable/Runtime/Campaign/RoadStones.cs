using System.Collections.Generic;
using UnityEngine;

namespace WarTable.Campaign
{
    // Loose shale and chips on the verges of the campaign track. Vertices are
    // built in yards so very small triangles keep reliable normals on the table.
    internal sealed class RoadStones : MonoBehaviour
    {
        Mesh mesh;
        Material rock, shade;

        internal Material Build(RoadVerge road, Texture stone)
        {
            transform.localScale = Vector3.one * BoardMap.Yard;
            var points = new List<Vector3>();
            var uv = new List<Vector2>();
            var colors = new List<Color32>();
            var faces = new List<int>();
            var contacts = new List<int>();
            var rng = new System.Random(71937);
            // Keep the large stones on their own seed so changes to the
            // amount of grit never move a landmark on the board.
            var debris = new System.Random(9121);
            float D(float lo, float hi) => Mathf.Lerp(lo, hi, (float)debris.NextDouble());
            bool Open(float x, float z, float radius) =>
                (!road.Arena || !ArenaRoads.Reserved(new Vector2(x,z))) &&
                road.Across(x,z) >= road.Width * .53f + radius && !road.Gate(z);

            // Split shared edges only on the larger pieces. Each fracture has
            // one midpoint on both faces, including along the thin bedding line.
            var splits = new Dictionary<(int,int),int>();
            var weather = new System.Random(4337);
            float Jitter() => (float)weather.NextDouble()*2-1;
            int Split(int a, int b)
            {
                var key = a < b ? (a,b) : (b,a);
                if (splits.TryGetValue(key,out int index)) return index;
                splits[key] = index = points.Count;
                float t = .5f + Jitter()*.13f;
                float amount = Mathf.Min(.035f,Vector3.Distance(points[a],points[b])*.11f);
                points.Add(Vector3.Lerp(points[a],points[b],t) +
                    new Vector3(Jitter(),Jitter()*.64f,Jitter())*amount);
                uv.Add(Vector2.Lerp(uv[a],uv[b],t));
                colors.Add(Color32.Lerp(colors[a],colors[b],t));
                return index;
            }
            void WeatherSlab(int first, int firstFace, float radius)
            {
                int passes = !road.Lightweight && radius > .36f ? 2 : 1;
                for (int pass = 0; pass < passes; pass++)
                {
                    splits.Clear();
                    int end = faces.Count;
                    for (int k = firstFace; k < end; k+=3)
                    {
                        int a = faces[k], b = faces[k+1], c = faces[k+2];
                        int ab = Split(a,b), bc = Split(b,c), ca = Split(c,a);
                        faces[k] = ab; faces[k+1] = bc; faces[k+2] = ca;
                        faces.Add(a); faces.Add(ab); faces.Add(ca);
                        faces.Add(b); faces.Add(bc); faces.Add(ab);
                        faces.Add(c); faces.Add(ca); faces.Add(bc);
                    }
                }
                // Stains follow patches across the surface, independent of UV
                // direction. Muted olive collects in small interruptions in the grain.
                for (int k = first; k < points.Count; k++)
                {
                    var p = points[k];
                    float dust = Mathf.PerlinNoise(203+p.x*5,321+p.z*5);
                    float fleck = Mathf.PerlinNoise(812+p.z*18,906+p.x*18);
                    float moss = Mathf.SmoothStep(0,.78f,Mathf.InverseLerp(.55f,.78f,dust*.72f+fleck*.28f));
                    Color dry = (Color)colors[k] * (.76f + .38f*fleck);
                    colors[k] = Color.Lerp(dry,new Color(.46f,.53f,.31f),moss);
                }
            }

            void Fragment(float x, float z, float radius, float yaw, float relief, bool grit, bool boulder = false)
            {
                // Keep the same layout RNG and large outcrops. Fine grit below
                // a pixel on the table is supplied by the scanned soil instead.
                if (road.Lightweight && radius < (grit ? .064f : .09f)) return;
                var random = grit ? debris : rng;
                float Sample(float lo, float hi) => Mathf.Lerp(lo, hi, (float)random.NextDouble());
                int edges = grit ? random.Next(5,8) : random.Next(7,11);
                if (road.Lightweight && !boulder) edges = Mathf.Min(edges, 6);
                bool slab = radius > (road.Lightweight ? .42f : .19f);
                // On millimetre chips the bevel is subpixel. Join the buried
                // footing to the crown directly, without moving the outline.
                bool chip = road.Lightweight && radius < .17f;
                int rings = slab ? 6 : chip ? 2 : 3;
                int start = points.Count, firstFace = faces.Count;
                var origin = new Vector3(x, road.Ground(x,z), z);
                var rotation = Quaternion.Euler(0, yaw, 0);
                float aspect = boulder ? Sample(.70f,.99f) : Sample(.44f,.87f);
                if (radius > .065f) road.MarkStone(new RoadVerge.Stone(x,z,radius,aspect,rotation));
                // Keep walking surfaces low. Only the rocks on the outer banks
                // expose a full shin (the standing infantry are about 2.7 yards).
                float height = boulder ? relief : Mathf.Min(.165f, radius * relief * .72f);
                float slope = Sample(-.44f,.44f);
                float offset = Sample(-.15f,.15f);
                var patch = new Vector2(Sample(.2f,.8f), Sample(.2f,.8f));
                // Cool flint through warm buff, with earth staining at the foot.
                Color tint = Color.Lerp(new Color(.60f,.67f,.74f), new Color(.87f,.82f,.76f), Sample(0,1));
                Color soil = new Color(.51f,.48f,.35f);
                float split = D(.24f,.52f);
                float wear = D(.04f,.17f);
                float scale = D(.36f,.64f);
                float chipAngle = D(0, Mathf.PI * 2);
                void Vertex(float u, float y, float v, Color color)
                {
                    points.Add(origin + rotation * new Vector3(u,y,v));
                    uv.Add(patch + new Vector2(u,v)*scale);
                    colors.Add(color);
                }

                for (int j = 0; j < edges; j++)
                {
                    float a = (j + Sample(-.19f,.19f)) * Mathf.PI * 2 / edges;
                    float c = Mathf.Cos(a), s = Mathf.Sin(a);
                    float d = radius * Sample(.82f,1.09f);
                    // Break off one corner on a common fracture plane.
                    float cut = Mathf.Max(0, Mathf.Cos(a - chipAngle));
                    d = Mathf.Min(d, radius * .66f / Mathf.Max(.5f,cut));
                    float u = c*d, v = s*d*aspect;
                    float cap = Sample(.34f,.69f);
                    float foot = Sample(.04f,.23f);
                    float bevel = Sample(.70f,.97f);
                    var edge = origin + rotation * new Vector3(u,0,v);
                    float rise = road.Ground(edge.x,edge.z) - origin.y;
                    float y = height * (.91f + slope*c - wear*cut);
                    float sink = height * (.08f + cut*cut*(boulder ? .42f : .82f));
                    float crown = rise*cap + height*(.90f + slope*c*cap - wear*cut) - sink*cap;
                    var flank = Color.Lerp(soil, tint, D(.20f,.67f));
                    Vertex(u*1.06f, rise-radius*.21f, v*1.06f, soil);
                    if (slab)
                    {
                        // Expose a split only along part of the high side.
                        float cleft = Mathf.Max(0, -Mathf.Cos(a - chipAngle + .74f));
                        float lip = D(.72f,.90f);
                        float recess = Mathf.Lerp(.90f,lip-.05f,cleft);
                        float seam = split + foot*.38f;
                        Vertex(u, rise+y*foot-sink, v, flank);
                        Vertex(u*.95f, (rise-sink)*.95f+y*seam, v*.95f, tint*.86f);
                        Vertex(u*recess, (rise-sink)*recess+y*(seam+.08f), v*recess, Color.Lerp(tint,flank,cleft));
                        Vertex(u*lip, (rise-sink)*lip+y*bevel, v*lip, tint*D(.94f,1.13f));
                    }
                    else if (!chip)
                        Vertex(u, rise+y*bevel*.65f-sink*.44f, v, flank);
                    Vertex(u*cap+radius*offset, crown, v*cap, tint*D(.97f,1.10f));

                    // Keep the crown planar. Unroll each side from its top
                    // edge by arc length, even where a cleft doubles back.
                    var outward = new Vector2(u,v).normalized * scale;
                    for (int k = points.Count-2; k >= start+j*rings; k--)
                        uv[k] = uv[k+1] + outward*Vector3.Distance(points[k+1],points[k]);
                }
                int top = points.Count;
                Vertex(radius*offset, height*1.03f, 0, tint);
                for (int j = 0; j < edges; j++)
                {
                    int a = start + rings*j, b = start + rings*((j+1)%edges);
                    for (int k = 1; k < rings; k++,a++,b++)
                    {
                        faces.Add(a); faces.Add(a+1); faces.Add(b);
                        faces.Add(b); faces.Add(a+1); faces.Add(b+1);
                    }
                    faces.Add(a); faces.Add(top); faces.Add(b);
                }
                if (slab && (!road.Lightweight || boulder)) WeatherSlab(start,firstFace,radius);

                // A short, warm occlusion falloff follows the actual outline.
                if (radius < (road.Lightweight ? .15f : .045f)) return;
                int centre = points.Count;
                points.Add(origin + Vector3.up*.007f);
                uv.Add(new Vector2(.5f,1)); colors.Add(Color.white);
                for (int j = 0; j < edges; j++)
                {
                    var v = Vector3.LerpUnclamped(origin, points[start+rings*j], 1.34f);
                    v.y = road.Ground(v.x,v.z)+.007f;
                    points.Add(v); uv.Add(new Vector2(.5f,0)); colors.Add(Color.white);
                    contacts.Add(centre); contacts.Add(centre+1+(j+1)%edges); contacts.Add(centre+1+j);
                }
            }

            void Chip(float x, float z, float radius, float yaw, float relief)
            {
                if (!Open(x,z,radius)) return;
                Fragment(x,z,radius,yaw,relief,false);
                if (radius <= .16f || road.Lightweight) return;

                // One or two short trails of spalls on the broken side, with
                // the thinnest flakes furthest out in the verge.
                int trails = radius > .36f ? 2 : 1;
                float direction = D(0,360);
                for (int t = 0; t < trails; t++)
                {
                    var drift = Quaternion.Euler(0,direction,0);
                    int count = debris.Next(8,17);
                    for (int i = 0; i < count; i++)
                    {
                        float run = D(0,1);
                        var delta = drift * new Vector3(D(-.52f,.52f),0,.71f + run*1.76f) * radius;
                        float size = Mathf.Min(.14f,radius*D(.07f,.33f)) * (1-run*.69f);
                        if (size < .017f || !Open(x+delta.x,z+delta.z,size)) continue;
                        Fragment(x+delta.x,z+delta.z,size,yaw+D(-56,56),D(.38f,.79f),true);
                    }
                    direction += D(60,155);
                }
            }

            // Broken outcrops rather than one stone every few yards. Follow the
            // local bend and spread small loose pieces towards the worn track.
            var layout = new System.Random(743);
            float L(float lo, float hi) => Mathf.Lerp(lo,hi,(float)layout.NextDouble());
            if (road.Arena)
            {
                ArenaRoads.Scatter(layout, 2.4f, (p, along, normal) =>
                {
                    p += normal * L(-.5f, 2.4f);
                    if (L(0,1) > road.Exposure(p.x,p.y)) return;
                    float yaw = Mathf.Atan2(along.x,along.y)*Mathf.Rad2Deg + 90;
                    float radius = L(.18f,.45f);
                    for (int j=0; j<6; j++)
                    {
                        var q = p + along*L(-1.6f,1.6f) + normal*L(-.65f,.65f);
                        Chip(q.x,q.y,j==0 ? radius : radius*L(.22f,.58f),yaw+L(-38,38),L(.34f,.71f));
                    }
                });
            }
            else PlaceCampaignStones();

            void PlaceCampaignStones()
            {
                foreach (int bank in new[] { -1, 1 })
                {
                    for (float z = -41+L(0,2); z < 42; z += L(1.3f,3.4f))
                    {
                        float verge = road.Width + L(-1.3f,2.75f);
                        float x = road.Bend(z) + bank*verge;
                        float rockiness = Mathf.InverseLerp(.31f,.69f,road.Exposure(x,z));
                        if (road.Gate(z) || L(0,1) > .13f+.82f*rockiness) continue;
                        float radius = L(.23f,.54f) * (.77f + .56f*rockiness);
                        float tangent = Mathf.Atan(road.Bend(z+.5f)-road.Bend(z-.5f))*Mathf.Rad2Deg;
                        float yaw = tangent + 90 + L(-48,48);
                        Chip(x,z,radius,yaw,L(.33f,.67f));
                        int count = layout.Next(4,18);
                        float length = L(.9f,3.4f);
                        float drift = L(-.5f,.5f);
                        for (int i=0; i<count; i++)
                        {
                            float run = L(-.55f,1)*length;
                            float across = verge + run*drift + L(-.93f,.93f);
                            float size = radius*L(.13f,.78f)/(1+Mathf.Abs(run)*.87f);
                            Chip(road.Bend(z+run)+bank*across,z+run,size,yaw+L(-36,36),L(.27f,.69f));
                        }
                    }
                    for (int i=0; i<49; i++)
                    {
                        float z = L(-41,43), x = road.Bend(z)+bank*L(road.Width+3,19);
                        if (road.Exposure(x,z) < .47f) continue;
                        float r = L(.2f,.8f), yaw = L(0,180);
                        Chip(x,z,r,yaw,L(.4f,.79f));
                        int count = layout.Next(2,9);
                        for (int j=0; j<count; j++)
                            Chip(x+L(-1.25f,1.25f),z+L(-.94f,.94f),r*L(.12f,.59f),yaw+L(-35,35),L(.3f,.57f));
                    }
                }
            }

            // Low fragments in the sward between the track and the outer
            // stands. The thin end of each deposit runs down the local slope.
            for (int i=0; i<(road.Arena ? 240 : 490); i++)
            {
                float x = L(-49,49), z = L(-46,46);
                if (road.Across(x,z)<road.Width+7 || road.Gate(z)) continue;
                float exposure = road.Exposure(x,z);
                if (exposure < L(.25f,.65f)) continue;
                float angle = Mathf.Atan2(road.Ground(x-1,z)-road.Ground(x+1,z),
                    road.Ground(x,z-1)-road.Ground(x,z+1)) + L(-.53f,.53f);
                var axis = new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
                int count = layout.Next(4,11);
                float r = L(.12f,.49f)*(.55f+exposure);
                for (int j=0;j<count;j++)
                {
                    float t = j==0 ? 0 : L(.18f,1);
                    var drift = axis*(t*L(1,3)) + new Vector2(-axis.y,axis.x)*L(-.55f,.55f);
                    Chip(x+drift.x,z+drift.y,r*(1-.84f*t)*L(.55f,1),angle*Mathf.Rad2Deg+L(-28,28),L(.33f,.72f));
                }
            }
            // Scattered grit on the compacted track, never large enough
            // to break up the clear wheel paths.
            for (int i=0; i<180 && !road.Arena; i++)
            {
                float z = L(-43,43);
                if (road.Gate(z)) continue;
                float x = road.Bend(z)+L(-.86f,.86f)*road.Width;
                int count = layout.Next(2,7);
                for (int j=0; j<count; j++)
                    Fragment(x+L(-.26f,.26f),z+L(-.50f,.50f),L(.022f,.078f),L(0,180),L(.22f,.52f),true);
            }

            foreach (var (centre,size,trees) in road.Groves)
            {
                float bank = Mathf.Sign(centre.x);
                var anchor = centre + new Vector2(-bank*L(1.84f,2.8f),L(-1.9f,1.9f));
                int count = trees ? layout.Next(3,6) : layout.Next(2,4);
                float yaw = L(-42,42);
                for (int i=0;i<count;i++)
                {
                    var p = anchor + new Vector2(L(-.47f,.52f),i*(i%2==0 ? -.7f : .82f));
                    if (road.Gate(p.y)) continue;
                    float r = (i==0 ? L(.83f,1.13f) : L(.36f,.73f))*size;
                    float h = i==0 ? L(.47f,.62f) : r*L(.38f,.68f);
                    Fragment(p.x,p.y,r,yaw+L(-26,26),h,false,true);
                    for (int j=0; j<7; j++)
                        Chip(p.x-bank*L(.6f,2.2f)*r,p.y+L(-1,1)*r,L(.075f,.34f)*r,yaw+L(-45,45),L(.4f,.68f));
                }
            }

            mesh = new Mesh { name = "Verge shale" };
            if (points.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.subMeshCount = 2;
            mesh.SetVertices(points); mesh.SetUVs(0,uv); mesh.SetColors(colors);
            mesh.SetTriangles(faces,0); mesh.SetTriangles(contacts,1);
            mesh.RecalculateNormals();
            mesh.UploadMeshData(true);
            rock = new Material(Shader.Find("WarTable/MiniLit")) { name = "Road shale" };
            rock.SetTexture("_BaseMap",stone);
            rock.SetFloat("_UseVertexColor",1);
            rock.SetFloat("_MicroRelief",.32f);
            rock.SetFloat("_Gloss",.01f);
            rock.SetFloat("_RimStrength",.009f);
            shade = new Material(Shader.Find("WarTable/CoverUnlit")) { name = "Gravel contact", renderQueue = 2940 };
            shade.SetFloat("_VFade",1);
            shade.SetColor("_BaseColor",new Color(.13f,.095f,.055f,.42f));
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[] { rock, shade };
            if (road.Arena) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return shade;
        }

        void OnDestroy()
        {
            if (mesh) Destroy(mesh);
            if (rock) Destroy(rock);
            if (shade) Destroy(shade);
        }
    }
}
