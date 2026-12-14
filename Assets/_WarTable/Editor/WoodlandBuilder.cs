using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static UnityEngine.Mathf;

namespace WarTable.EditorTools
{
    // Offline generator. All trees share one instanced material; no per-frame CPU generation.
    public static class WoodlandBuilder
    {
        const string Folder = "Assets/_WarTable/Art/Generated/Woodland";
        const int Tile = 512;
        const float Cut = .38f;
        static readonly Vector3 Up = Vector3.up;
        static Vector3 Radial(float a) => new Vector3(Cos(a),0,Sin(a));

        sealed class Atlas
        {
            const int W = Tile * 2;
            readonly Color32[] pixels = new Color32[W*W];
            readonly System.Random rng = new(416);
            float R(float a,float b) => Lerp(a,b,(float)rng.NextDouble());
            static Color RGB(byte r,byte g,byte b) => new Color32(r,g,b,255);
            int tile;
            void Put(int x,int y,Color c)
            {
                if (x<5 || x>=Tile-5 || y<5 || y>=Tile-5) return;
                c.a=1;
                pixels[(tile/2*Tile+y)*W + (tile%2*Tile+x)] = c;
            }

            // A tapered brush, aligned with the local twig rather than the screen.
            void Stroke(Vector2 a,Vector2 b,float radius,Color c,bool leaf=false)
            {
                Vector2 d=b-a;
                float len=d.magnitude;
                Vector2 side=new Vector2(-d.y,d.x)/Max(len,.01f);
                int steps=CeilToInt(len*1.35f);
                for(int j=0;j<=steps;j++)
                {
                    float t=j/(float)Max(1,steps);
                    float w=radius*(leaf ? Pow(Max(0,Sin(t*PI)),.71f)*(.9f+.11f*Sin(23*t)) : 1-t*.68f);
                    var center=a+d*t;
                    for(float x=-w;x<=w;x+=.75f)
                    {
                        Vector2 v=center+side*x;
                        float shade=leaf ? (Abs(x)<.6f?1.14f:x>0?1.03f:.9f) : 1;
                        Put(RoundToInt(v.x),RoundToInt(v.y),c*(shade*(.85f+.25f*t)));
                    }
                }
            }

            void Needles(Vector2 a,Vector2 b,float size,float light)
            {
                var dir=(b-a).normalized;
                var side=new Vector2(-dir.y,dir.x);
                Stroke(a,b,2,RGB(86,78,56));
                int count=CeilToInt(Vector2.Distance(a,b)*.84f);
                for(int i=0;i<count;i++)
                {
                    float t=R(0,1);
                    var p=Vector2.Lerp(a,b,t);
                    float l=size*R(.52f,1.2f)*(1-.42f*t);
                    var tip=p+ (side*R(.36f,1.05f)*(i%2==0?1:-1)+dir*R(.3f,1.18f))*l;
                    var c=Color.Lerp(RGB(46,68,56),RGB(123,140,93),R(.12f,.76f)+.27f*t);
                    Stroke(p,tip,R(.85f,2.55f),c*light);
                }
            }

            void Spruce()
            {
                var a=new Vector2(256,9);
                var tip=new Vector2(266,479);
                Stroke(a,tip,6,RGB(83,70,53));
                for(int i=0;i<27;i++)
                {
                    float t=i/30f;
                    int sign=i%2==0?1:-1;
                    Vector2 start=Vector2.Lerp(a,tip,.06f+.92f*t);
                    float length=(192-165*t)*R(.65f,1.09f);
                    Vector2 end=start+new Vector2(sign*length,length*R(.38f,.98f)+26);
                    if(i<3) end.y-=42;
                    Stroke(start,end,3,RGB(70,69,54));
                    for(int j=0;j<10;j++)
                    {
                        float f=R(.06f,1);
                        var p=Vector2.Lerp(start,end,f);
                        var off=new Vector2(sign*R(6,46),R(13,51)*(j%3==0?-.65f:1));
                        Needles(p,p+off*(1-.46f*t),R(9,21),R(.64f,1.10f)+f*.18f);
                    }
                    Needles(start,end,14,R(.86f,1.13f));
                }
                Needles(a+Vector2.up*65,tip,22,1);
            }

            void Oak(bool loose)
            {
                var stem=new Vector2(256,7);
                for(int i=0;i<13;i++)
                {
                    float t=(i+.2f)/13;
                    var basePos=stem+new Vector2(13*Sin(t*8),t*298);
                    Vector2 tip=new Vector2(248+(i%2==0?-1:1)*R(100,190)*(1-t*.8f),R(159,255)+192*t);
                    Stroke(stem,basePos,5,RGB(71,56,45));
                    Stroke(basePos,tip,3,RGB(85,67,49));
                    for(int j=0;j<8;j++)
                    {
                        var from=Vector2.Lerp(basePos,tip,R(.29f,1));
                        var to=from+new Vector2(R(-59,59),R(12,63));
                        Stroke(from,to,1.65f,RGB(91,72,58));
                        var tint=R(.67f,1.06f)*(i<4?.82f:1);
                        for(int k=0;k<(loose?9:15);k++)
                        {
                            float angle=R(-2.4f,2.4f);
                            var p=Vector2.Lerp(from,to,R(.15f,1));
                            Vector2 end=p+new Vector2(Sin(angle),Cos(angle))*R(13,36);
                            var c=Color.Lerp(RGB(58,75,51),RGB(159,156,98),R(0,1));
                            Stroke(p,end,R(4,10),c*tint,true);
                        }
                    }
                }
            }

            void Bark()
            {
                for(int y=0;y<Tile;y++) for(int x=0;x<Tile;x++)
                {
                    float u=x+12*PerlinNoise(x*.035f,y*.016f)+8*Sin(.032f*y+.004f*x);
                    float groove=PerlinNoise(u*.11f,y*.012f);
                    float scab=PerlinNoise(u*.35f,y*.073f);
                    float tone=.32f+groove*.93f+scab*.4f+R(-.11f,.11f);
                    Put(x,y,Color.Lerp(RGB(89,75,62),RGB(131,125,113),scab)*tone);
                }
            }

            public Texture2D Bake()
            {
                tile=0; Spruce(); tile=1; Oak(false); tile=2; Bark(); tile=3; Oak(true);
                var tex=new Texture2D(W,W,TextureFormat.RGBA32,false);
                tex.SetPixels32(pixels);
                tex.Apply();
                var path=Folder+"/BranchAtlas.png";
                File.WriteAllBytes(path,tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceSynchronousImport);
                var imp=(TextureImporter)AssetImporter.GetAtPath(path);
                imp.textureType=TextureImporterType.Default;
                imp.sRGBTexture=true; imp.alphaIsTransparency=true;
                imp.mipmapEnabled=true; imp.mipMapsPreserveCoverage=true; imp.alphaTestReferenceValue=Cut;
                imp.wrapMode=TextureWrapMode.Clamp; imp.filterMode=FilterMode.Trilinear;
                imp.anisoLevel=2;
                var android=imp.GetPlatformTextureSettings("Android");
                android.overridden=true; android.maxTextureSize=W; android.format=TextureImporterFormat.ASTC_4x4;
                imp.SetPlatformTextureSettings(android);
                imp.SaveAndReimport();
                return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            }
        }

        // Tree coordinates are fractions of the mature height. A woody skeleton carries
        // folded fans of twigs, with coherent outward normals over each crown.
        sealed class Tree
        {
            readonly List<Vector3> vertices=new(), normals=new();
            readonly List<Vector2> uv=new();
            readonly List<Color32> colors=new();
            readonly List<int> indices=new();
            readonly System.Random rng;
            readonly int lod;
            readonly float height;
            readonly bool variant;
            public Tree(int seed,int detail,float h,bool b)
            { rng=new System.Random(seed); lod=detail; height=h; variant=b; }
            float R(float a,float b) => Lerp(a,b,(float)rng.NextDouble());

            void Vertex(Vector3 p,Vector3 n,int tile,float u,float v,Color tint,float flex)
            {
                vertices.Add(p*height);
                normals.Add(n.normalized);
                float edge=tile==2?.045f:.01f;
                uv.Add(new Vector2(tile%2+Lerp(edge,1-edge,u), tile/2+Lerp(edge,1-edge,v))*.5f);
                tint.a=flex;
                colors.Add(tint);
            }
            void Face(int a,int b,int c,int d)
            { indices.Add(a);indices.Add(b);indices.Add(c); indices.Add(c);indices.Add(b);indices.Add(d); }

            void Limb(Vector3 a,Vector3 b,float width,float tip,int sides,float shade=1f)
            {
                Vector3 dir=(b-a).normalized;
                Vector3 ax=Vector3.Cross(dir,Abs(dir.x)>.8f ? Vector3.forward : Vector3.right).normalized;
                Vector3 ay=Vector3.Cross(dir,ax);
                int start=vertices.Count;
                float repeat=Clamp((a-b).magnitude/(width*9),.24f,1);
                for(int j=0;j<=sides;j++)
                {
                    float angle=2*PI*j/sides;
                    Vector3 n=ax*Cos(angle)+ay*Sin(angle);
                    float u=j/(float)sides;
                    Vertex(a+width*n,n,2,u,0,Color.white*shade*.87f,0);
                    Vertex(b+tip*n,n,2,u,repeat,Color.white*shade,0);
                    int i=start+2*j;
                    if(j>0) Face(i-2,i,i-1,i+1);
                }
            }

            void Fan(Vector3 root,Vector3 end,Vector3 side,float sag,Vector3 facing,Color tint,int tile)
            {
                int rows=lod==0?3:2, cols=lod<2?2:1;
                int start=vertices.Count;
                for(int y=0;y<=rows;y++)
                {
                    float t=y/(float)rows;
                    var center=Vector3.Lerp(root,end,t)-Up*(sag*Sin(PI*t));
                    for(int x=0;x<=cols;x++)
                    {
                        float f=x*2f/cols-1;
                        Vector3 p=center+side*f;
                        if(cols>1) p.y-=Abs(f)*side.magnitude*.23f;
                        Vector3 normal=facing+side.normalized*(f*.55f)+Up*(t-.5f)*.55f;
                        Vertex(p,normal,tile,(f+1)/2,t,tint*Lerp(.56f,1.15f,t),.27f+.73f*t);
                        int i=vertices.Count-1;
                        if(x>0 && y>0) Face(i-cols-2,i-cols-1,i-1,i);
                    }
                }
                if (lod<2) Limb(root,Vector3.Lerp(root,end,.57f)-Up*(sag*.94f),.004f,.0014f,3,.65f);
            }

            void Roots(float width)
            {
                for(int i=0;i<7;i++)
                {
                    var outDir=Radial(i*2.39996f);
                    Limb(Up*.074f,outDir*.074f-Up*.021f,width*.62f,width*.31f,lod==0?6:3,.68f);
                }
            }

            public void Conifer()
            {
                float phase=R(0,6);
                Vector3 lean=Radial(phase)*R(.022f,.053f);
                Vector3 Stem(float t) => Up*t+lean*(t*t)+Radial(t*11+phase)*(.008f*t);
                Roots(.022f);
                for(int i=0;i<9;i++)
                {
                    float t=i/9f;
                    Limb(Stem(t-.045f),Stem(t+.112f),.022f*(1-t)+.002f,.022f*(1-t-.105f)+.001f,Max(4,9-lod*2));
                }
                int count=variant?11:13;
                for(int j=0;j<count;j++)
                {
                    float q=j/(float)count;
                    float y=Lerp(variant?.31f:.18f,.975f,q);
                    float radius=(variant?.192f:.224f)*Pow(1-q,variant?.58f:.80f);
                    float a=phase+j*2.39996f;
                    int len=j>count-3?5:7;
                    for(int i=0;i<len;i++)
                    {
                        float angle=a+(i+R(-.29f,.29f))*2*PI/len;
                        var d=Radial(angle);
                        var side=Radial(angle+PI*.5f);
                        var start=Stem(y+R(-.025f,.025f));
                        float l=radius*R(.58f,1.23f)*(j==0?.72f:1);
                        float rise=l*R(-.56f,.05f)+q*.079f;
                        if(variant) rise+=l*.15f;
                        var end=start+d*l+Up*rise;
                        float slope=R(-.62f,.62f);
                        float light=R(.64f,1.05f)*(.72f+.30f*q);
                        var tint=(variant?new Color(.84f,.92f,.99f):new Color(.98f,.96f,.90f))*light;
                        float halfWidth=l*.44f+.010f;
                        if (j<count-2 && Sin(17.3f * i + 7.2f * j + phase) > (variant?.77f:.93f))
                        {
                            Limb(start,start+d*(l*.58f)-Up*.026f,.005f,.0007f,3,.64f);
                            continue;
                        }
                        Fan(start,end,(side+Up*slope)*halfWidth,l*.22f,
                            (d*.60f+Up*.83f).normalized,tint,0);
                        // Pendant sprays provide depth at grazing angles, also in the last LOD.
                        Fan(start, end+Up*(l*.13f),(Up+side*.31f)*halfWidth*.65f,l*.16f,
                            (d+Up*.48f).normalized,tint*.86f,0);
                        if(lod==0)
                            for(int dir=-1;dir<=1;dir+=2)
                            {
                                Vector3 basePos=Vector3.Lerp(start,end,.4f)-Up*l*.2f;
                                var outward=(side*dir+d)*.5f;
                                Fan(basePos,basePos+(outward-Up*.45f)*l*.64f,side*halfWidth*.42f,l*.12f,
                                    outward+Up*.27f,tint*.89f,0);
                            }
                    }
                }
                for(int i=0;i<5;i++) Fan(Stem(.91f),Stem(1.019f)+Radial(i*2.4f)*.013f,
                    Radial(i*2.4f+1.57f)*.019f,0,Up,Color.white,0);
            }

            public void Broadleaf(bool bare)
            {
                Roots(.047f);
                var lean=Radial(R(0,6))*(variant?.13f:.063f);
                Vector3 Trunk(float t)=>Up*t+lean*t+Radial(t*13)*(.036f*t);
                int sides=Max(5,11-2*lod);
                var levels=new[]{-.07f,.046f,.19f,.30f,.43f,.56f,.70f,.82f};
                var width=new[]{.085f,.052f,.039f,.036f,.027f,.022f,.014f,.004f};
                for(int i=1;i<levels.Length;i++)
                    Limb(Trunk(levels[i-1]-.009f),Trunk(levels[i]),width[i-1],width[i],sides);
                for(int i=0;i<11;i++)
                {
                    float q=i/10f, a=i*2.39996f+R(-.25f,.25f);
                    var d=Radial(a); var side=Radial(a+PI*.5f);
                    var root=Trunk(.235f+.50f*q);
                    float span=R(.22f,.32f)*(variant?1.04f:.92f)*(1-.78f*q*q);
                    var elbow=root+d*span*.59f+Up*R(.046f,.13f);
                    var crown=root+d*span+Up*R(.16f,.245f)*(1-q*.53f)+side*R(-.06f,.06f);
                    float thick=Lerp(.025f,.009f,q);
                    Limb(root,elbow,thick,thick*.71f,sides);
                    Limb(elbow,crown,thick*.74f,thick*.36f,Max(4,sides-2));
                    for(int j=0;j<4;j++)
                    {
                        float angle=a+(j-1.5f)*1.39f+R(-.3f,.3f);
                        Vector3 outDir=Radial(angle), across=Radial(angle+PI*.5f);
                        var basePos=Vector3.Lerp(elbow,crown,.09f+j*.295f);
                        float reach=R(.062f,.134f);
                        var mid=basePos+outDir*reach*.7f+Up*R(.012f,.079f);
                        var tip=mid+Radial(angle+R(-.72f,.72f))*.043f+Up*R(.035f,.106f);
                        Limb(basePos,mid,thick*.42f,thick*.22f,Max(3,5-lod),.84f);
                        Limb(mid,tip,thick*.26f,.002f,3,.9f);
                        if(bare)
                        {
                            for(int s=0;s<3;s++)
                            {
                                var v=Vector3.Lerp(mid,tip,s*.43f);
                                var fork=v+Up*R(.04f,.095f)+Radial(angle+s*1.85f)*R(.03f,.095f);
                                Limb(v,fork,.0028f,.0005f,3);
                                if(lod<2) Limb(Vector3.Lerp(v,fork,.65f),fork+across*.035f,.0012f,.00025f,3);
                            }
                            continue;
                        }
                        var tone=variant ? new Color(.97f,.91f,.84f) : new Color(.89f,.97f,.96f);
                        float light=R(.67f,1.03f)*(.76f+q*.28f);
                        for(int s=0;s<6;s++)
                        {
                            float ang=angle+2.4f*s;
                            var fan=Radial(ang);
                            float pitch=R(-.53f,.73f)+s*.13f;
                            var dir=(fan+Up*pitch).normalized;
                            float size=R(.115f,.182f);
                            float roll=R(-1.1f,1.1f);
                            var lateral=Radial(ang+PI*.5f)*Cos(roll)+(Up-fan*pitch).normalized*Sin(roll);
                            int tex=R(0,1)>.61f ? 3 : 1;
                            if (s >= (lod==0?6:lod==1?5:lod==2?4:3)) continue;
                            Fan(tip-dir*.036f,tip+dir*size,lateral*(size*.71f),-.029f,
                                (fan*.6f+d*.46f+Up*.78f).normalized,tone*light,tex);
                        }
                    }
                }
            }

            public Mesh Save(string id)
            {
                string path=Folder+"/"+id+".asset";
                var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
                bool create=!mesh;
                if(create) mesh=new Mesh { name=id };
                mesh.Clear();
                mesh.SetVertices(vertices); mesh.SetNormals(normals);
                mesh.SetUVs(0,uv); mesh.SetColors(colors); mesh.SetTriangles(indices,0);
                mesh.RecalculateBounds();
                if(create) AssetDatabase.CreateAsset(mesh,path);
                else EditorUtility.SetDirty(mesh);
                return mesh;
            }
        }

        [MenuItem("WarTable/重建林木")]
        public static void Build()
        {
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh();
            var atlas=new Atlas().Bake();
            var shader=Shader.Find("WarTable/Woodland");
            if (!shader || !shader.isSupported || ShaderUtil.ShaderHasError(shader))
                throw new System.Exception("Woodland shader failed");
            string path=Folder+"/Woodland.mat";
            var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!mat)
            {
                mat=new Material(shader);
                AssetDatabase.CreateAsset(mat,path);
            }
            mat.shader=shader;
            mat.SetTexture("_WoodlandMap",atlas);
            mat.SetFloat("_Cutoff",Cut);
            mat.enableInstancing=true;
            EditorUtility.SetDirty(mat);
            int seed=81;
            foreach (var id in new[]{"Tree_Pine_A","Tree_Pine_B","Tree_Oak_A","Tree_Oak_B","Tree_Dead"})
            {
                string prefab=WTArt.PrefabDir+"/"+id+".prefab";
                var root=PrefabUtility.LoadPrefabContents(prefab);
                try
                {
                    var group=root.GetComponent<LODGroup>();
                    var levels=group.GetLODs();
                    for (int i=0;i<levels.Length;i++)
                    {
                        var tree=new Tree(seed,i,PropBuilder.Heights[id],id.EndsWith("_B"));
                        if(id.Contains("Pine")) tree.Conifer();
                        else tree.Broadleaf(id=="Tree_Dead");
                        var mesh=tree.Save(id+"_LOD"+i);
                        var r=levels[i].renderers[0];
                        r.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                        r.transform.localScale=Vector3.one;
                        r.GetComponent<MeshFilter>().sharedMesh=mesh;
                        r.sharedMaterial=mat;
                        levels[i].screenRelativeTransitionHeight = i==levels.Length-1 ? .0005f :
                            i==0 ? .24f : i==1 ? .09f : .042f;
                        Debug.Log($"[Woodland] {id} LOD{i} triangles={mesh.triangles.Length/3}");
                    }
                    group.SetLODs(levels);
                    group.RecalculateBounds();
                    PrefabUtility.SaveAsPrefabAsset(root,prefab,out bool saved);
                    if (!saved) throw new System.Exception("Cannot save "+prefab);
                    seed+=93;
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }
            AssetDatabase.SaveAssets();
        }

        public static void Preview()
        {
            Build();
            LandscapeBuilder.Inspect();
        }
    }
}
