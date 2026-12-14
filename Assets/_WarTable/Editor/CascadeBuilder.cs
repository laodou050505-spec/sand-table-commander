using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static UnityEngine.Mathf;
using static WarTable.BoardMap;

namespace WarTable.EditorTools
{
    // All positions are in board yards. Water U is cross-stream, V is travel time.
    public static class CascadeBuilder
    {
        const string Art = "Assets/_WarTable/Art/";
        const string Shelf = "TerrainRidge_Riverbank";

        public static Mesh Stream(bool upper)
        {
            var p = new List<Vector3>();
            var uv = new List<Vector2>();
            var data = new List<Vector2>();
            var indices = new List<int>();
            var start = upper ? Spring : Ledge;
            var end = upper ? Ledge : Pool;
            var right = new Vector3(.9285f,0,.3714f);
            // Different drops and lateral drift for each current. Longitudinal
            // sections intersect beneath the foam so neither lip hangs in air.
            void Run(float a, float b, float width, float spread, float lead, float seed, bool feeder=false)
            {
                int nx = width>1.1f ? 14 : 6, ny = feeder ? 10 : 17;
                int first = p.Count;
                for (int j=0;j<=ny;j++)
                {
                    float t = (float)j/ny;
                    float distance = t*(1.19f-.19f*t);
                    var q = Vector3.Lerp(start,end,distance);
                    q.y = Lerp(start.y+.44f,end.y+(upper?.14f:-.35f),t*t);
                    q.z += Sin(PI*t)*lead;
                    if(feeder)
                    {
                        float reach = upper ? 5.1f : 1.44f;
                        q = start - new Vector3(-.39f,0,1)*((1-t)*reach);
                        q.x += Sin(t*PI)*(upper?.64f:-.24f);
                        q.y += .43f + (1-t)*(upper?.16f:.31f);
                        q.z += .21f * t;
                    }
                    float center = Lerp(a,b,t) + Sin(t*PI)*.12f*Cos(seed);
                    float w = width * Lerp(1,spread,t) * (1 + .078f*Sin(10*t+seed));
                    for (int i=0;i<=nx;i++)
                    {
                        float u=(float)i/nx, side=center+w*(u-.5f);
                        float fold = Sin(13*side+seed)*.056f + Sin(5*side+seed+3*t)*.088f;
                        Vector3 v = q+right*side;
                        v.z += fold*(.35f+t) + .13f*Sin(side*4.5f)*Sin(PI*t);
                        v.y += fold*(1-t) + .06f*Sin(7*t+seed+side*5);
                        p.Add(v*Yard);
                        uv.Add(new Vector2(u,t));
                        data.Add(new Vector2(seed,feeder ? -width : width));
                        if(i==nx || j==ny) continue;
                        int k=first+j*(nx+1)+i;
                        indices.Add(k);indices.Add(k+nx+1);indices.Add(k+1);
                        indices.Add(k+1);indices.Add(k+nx+1);indices.Add(k+nx+2);
                    }
                }
            }
            if (upper)
            {
                Run(0,0,2.7f,1.14f,0,1,true);
                Run(-.38f,-.62f,1.75f,1.14f,.52f,2);
                Run(.78f,1.03f,.81f,1.34f,.22f,3);
                Run(-1.32f,-1.67f,.24f,1.48f,.16f,4);
                Run(.15f,.56f,.26f,1.38f,.70f,5);
            }
            else
            {
                Run(0,0,3.38f,1.10f,0,6,true);
                Run(-1.49f,-1.91f,.63f,1.46f,.30f,7);
                Run(.21f,.03f,1.61f,1.19f,.72f,8);
                Run(1.62f,1.93f,.49f,1.28f,.34f,9);
                Run(-.77f,-.94f,.29f,1.84f,.51f,10);
                Run(1.02f,1.39f,.36f,1.60f,.98f,11);
            }
            // Local impact spray. Each quad carries one flight phase and velocity.
            var rng=new System.Random(upper?22:33);
            float Rand() => (float)rng.NextDouble();
            for(int i=0;i<94;i++)
            {
                float yaw=Rand()*PI*2;
                var at=end+right*((Rand()-.5f)*(upper?2.5f:3.75f));
                at.y+=(upper?.55f:.23f);
                at.z+=Rand()*.59f;
                float speed=Rand()*.83f+.27f, size=.024f+Rand()*.054f;
                var side=new Vector3(Cos(yaw),0,Sin(yaw))*size;
                float seed=-1-Rand()*50;
                int k=p.Count;
                for(int j=0;j<4;j++)
                {
                    float u=j%2, v=j/2;
                    p.Add((at+side*(u-.5f)+Vector3.up*((v-.5f)*size*1.75f))*Yard);
                    uv.Add(new Vector2(u,v));
                    data.Add(new Vector2(seed,speed));
                }
                indices.AddRange(new[]{k,k+1,k+2,k+2,k+1,k+3});
            }
            var m=new Mesh{name=upper?"Waterfall_PeakUpper":"Waterfall_PeakLower"};
            m.SetVertices(p);m.SetUVs(0,uv);m.SetUVs(1,data);m.SetTriangles(indices,0);
            m.RecalculateNormals();m.RecalculateBounds();
            return m;
        }

        // Elliptical, fractured bedding planes. Broken edges, talus and wet boulders
        // are combined into a single static draw for both sides of the ravine.
        static Mesh Bedrock()
        {
            var rng = new System.Random(659);
            float R(float lo,float hi) => Lerp(lo,hi,(float)rng.NextDouble());
            var points = new List<Vector3>();
            var colors = new List<Color>();
            var tris = new List<int>();
            void Slab(float x,float y,float z,float w,float h,float d,float angle=0)
            {
                int sides = z > -30f && w < .55f ? 5 : w>1.6f ? 12 : 8;
                int offset=points.Count;
                float phase=R(0,6.28f), tilt=R(-.22f,.03f), dip=R(.10f,.30f);
                float patina=R(.56f,.98f);
                var rot = Quaternion.Euler(0,angle,0);
                var center = new Vector3(x,y,z);
                float[] radial = new float[sides];
                for(int k=0;k<sides;k++) radial[k]=R(.75f,1.16f);
                for(int ring=0;ring<5;ring++)
                {
                    float radius = ring switch {0=>.79f,3=>.78f,4=>.33f,_=>1};
                    float elevation = ring switch {0=>-1f,1=>-.46f,2=>.35f,3=>.78f,_=>1f};
                    for(int k=0;k<sides;k++)
                    {
                        float a=phase+(2*PI*k/sides);
                        float r = radius*radial[k]*R(.88f,1.11f);
                        float sx=Cos(a)*w*r,sz=Sin(a)*d*r;
                        float sy=(elevation + R(-.19f,.19f))*h + sx*tilt - sz*dip;
                        var q=center+rot*new Vector3(sx-.23f*sy,sy,sz+.14f*sy);
                        // Taper the outside bank before the playable boundary.
                        if(q.x<58f) q.x=58f-1.88f*(1f-Exp((q.x-58f)/1.88f));
                        points.Add(q*Yard);
                        float channel=Abs(q.x-(Ledge.x-(q.z-Ledge.z)*.41f));
                        float wet=Max(1-InverseLerp(1.18f,3.84f,channel),1-InverseLerp(-.88f,.18f,q.y));
                        float shade=SmoothStep(.29f,1,InverseLerp(-1,.75f,elevation));
                        colors.Add(new Color(patina,shade,wet,R(.35f,1)));
                        if(ring==0) continue;
                        int i=offset+(ring-1)*sides+k, j=offset+(ring-1)*sides+(k+1)%sides;
                        tris.Add(i);tris.Add(i+sides);tris.Add(j);
                        tris.Add(j);tris.Add(i+sides);tris.Add(j+sides);
                    }
                }
                for(int k=1;k<sides-1;k++)
                {
                    int top=offset+4*sides;
                    tris.Add(top);tris.Add(top+k+1);tris.Add(top+k);
                    tris.Add(offset);tris.Add(offset+k);tris.Add(offset+k+1);
                }
            }
            // Source, recessed channel, divided lip, and two outcrops with different strike.
            Slab(66,7.2f,-54.2f,3,1.6f,1.9f,15);
            Slab(68.1f,7.7f,-51.6f,2.4f,1.8f,3,-24);
            Slab(62,7.4f,-52.4f,2.6f,1.35f,2,-20);
            Slab(64.95f,7.23f,-49.3f,.42f,.56f,.68f,10);
            Slab(61.45f,3.03f,-45.24f,.9f,1.08f,1.18f,-18);
            Slab(59.93f,1.02f,-44.01f,1.89f,1.43f,1.15f,-7);
            Slab(64.62f,.62f,-43.78f,1.47f,1.30f,.87f,28);
            Slab(65.5f,.18f,-41.74f,2.1f,1.54f,1.56f,37);
            Slab(66.5f,.04f,-39.96f,2.42f,1.27f,1.70f,24);
            Slab(58f,.3f,-42.27f,2.33f,1.96f,1.98f,28);
            Slab(68.5f,1.96f,-42.83f,2.54f,1.35f,1.72f,11);
            Slab(70.68f,5.66f,-49.23f,3.29f,2.91f,3.23f,19);
            Slab(63.83f,3.01f,-45.67f,.78f,.91f,.76f,9);
            Slab(59.3f,5.18f,-49.52f,3.89f,3.86f,3.08f,-25);
            Slab(58.6f,2.34f,-46.74f,3.65f,2.26f,2.85f,-21);
            Slab(66.48f,3.46f,-46.37f,2.69f,2.25f,2.08f,21);
            Slab(65.9f,1.28f,-44.38f,2.91f,1.54f,2.12f,18);
            for(int side=-1;side<=1;side+=2)
            {
                // Successively narrower plates near the two drops.
                for(int i=0;i<28;i++)
                {
                    float z=R(-51.6f,-42.5f), w=R(.65f,2.27f);
                    float x=Ledge.x-(z-Ledge.z)*.41f + side*(w+R(1.4f,3.94f));
                    float y=Height(x,z);
                    Slab(x,y-R(.09f,.66f),z,w,R(.44f,1.38f),R(1,2.28f),R(-30,30));
                }
                for(int i=0;i<58;i++)
                {
                    float z=R(-43.8f,-31f), w=R(.14f,.89f);
                    float x=RiverX(z)+side*R(2.49f,5.38f);
                    float y=Height(x,z);
                    Slab(x,y-w*.13f,z,w,w*R(.47f,1.1f),w*R(.62f,1.62f),R(-50,50));
                }
            }
            Slab(63.6f,-.83f,-41.28f,.8f,.58f,.77f);
            Slab(59.18f,-.96f,-40.7f,1.21f,.81f,.86f);
            Slab(62.8f,-1.08f,-39.78f,.46f,.49f,.67f);
            // Clusters follow the waterline. Leave clear gaps at the bridge and the jetty.
            for (int side = -1; side <= 1; side += 2)
            for (float bend = -30; bend < 68; bend += R(2.15f,6.3f))
            {
                int count = rng.Next(4,10);
                for (int k=0; k<count; k++)
                {
                    float z = bend + R(-1.9f,1.9f);
                    if (Abs(z-8)<3 || (side<0 && Abs(z-36)<3) || z>68) continue;
                    float x = RiverX(z) + side * R(3.15f,5.45f);
                    float w = k==0 ? R(.52f,1.02f) : R(.14f,.5f);
                    if (x - w*1.6f < Half || x + w*1.6f > HalfX) continue;
                    float y = Height(x,z);
                    if (y < WaterLevel - .68f) continue;
                    Slab(x,y-.12f*w,z,w,R(.45f,.90f)*w,w*R(.72f,1.46f),R(-65,65));
                }
            }
            var mesh=new Mesh{name=Shelf};
            mesh.SetVertices(points);mesh.SetColors(colors);mesh.SetTriangles(tris,0);
            mesh.RecalculateNormals();mesh.RecalculateBounds();
            return mesh;
        }

        static void Store(Mesh mesh)
        {
            string path=Art+"Generated/"+mesh.name+".asset";
            var asset=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(!asset) AssetDatabase.CreateAsset(mesh,path);
            else
            {
                EditorUtility.CopySerialized(mesh,asset);
                EditorUtility.SetDirty(asset);
                Object.DestroyImmediate(mesh);
            }
        }

        internal static void Attach(Transform root)
        {
            var t = root.Find(Shelf);
            if(!t)
            {
                t=new GameObject(Shelf).transform;
                t.SetParent(root,false);
                t.gameObject.AddComponent<MeshFilter>();
                t.gameObject.AddComponent<MeshRenderer>();
            }
            t.GetComponent<MeshFilter>().sharedMesh=AssetDatabase.LoadAssetAtPath<Mesh>(Art+"Generated/"+Shelf+".asset");
            t.GetComponent<MeshRenderer>().sharedMaterial=AssetDatabase.LoadAssetAtPath<Material>(Art+"Materials/M_Gorge.mat");
        }

        public static void BakeBank()
        {
            var old=Pads;
            try { Pads=null; Store(Bedrock()); }
            finally { Pads=old; }
            AssetDatabase.SaveAssetIfDirty(AssetDatabase.LoadAssetAtPath<Mesh>(Art+"Generated/"+Shelf+".asset"));
        }

        [MenuItem("WarTable/地形/重建山泉与层岩")]
        public static void Bake()
        {
            Store(Stream(true)); Store(Stream(false));
            var scatter=AssetDatabase.LoadAssetAtPath<Mesh>(Art+"Generated/Scatter_3.asset");
            ScatterBuilder.TrimReeds(scatter);
            BakeBank();
            var material=BoardBuilder.Mat("M_Gorge","WarTable/Gorge");
            material.SetTexture("_Stone",AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"Textures/rock_face.png"));
            material.SetTexture("_Grain",AssetDatabase.LoadAssetAtPath<Texture2D>(Art+"Textures/Grim/rock_face_n.png"));
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssets();
            const string path="Assets/_WarTable/Prefabs/Landscape.prefab";
            var prefab=PrefabUtility.LoadPrefabContents(path);
            try
            {
                foreach(Transform group in prefab.transform)
                    for(int k=group.childCount-1;k>=0;k--)
                        if(group.GetChild(k).name.StartsWith("SpringRock_")) Object.DestroyImmediate(group.GetChild(k).gameObject);
                Attach(prefab.transform);
                if(!PrefabUtility.SaveAsPrefabAsset(prefab,path)) throw new System.Exception("Could not save gorge");
            }
            finally { PrefabUtility.UnloadPrefabContents(prefab); }
        }

    }
}
