using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using WarTable.Game;

namespace WarTable.EditorTools
{
    // 只改可玩区外的布景带。共用原地形的三角网格和坐标系，让山脚材质与底图连续。
    public static class LandscapeBuilder
    {
        const string Path = "Assets/_WarTable/Prefabs/Landscape.prefab";
        const float Y = BoardMap.Yard;
        // x / z / 半径 / 岭高，沿河谷、背坡、田埂留出几处开口。
        static readonly Vector4[] Groves = {
            new(-71,-56,10,2), new(-51,-60,13,3.5f), new(-37,-63,9,4),
            new(-18,-62,10,5), new(24,-62,13,6), new(43,-59,11,3.6f), new(56,-55,10,2),
            new(-63,-46,7,0), new(-74,-46,7,0), new(72,-50,8,0), new(75,-39,9,2), new(76,-23,10,4), new(75,-10,9,3), new(75,21,9,4),
            new(76,32,9,3), new(77,49,8,4), new(58,42,7,2),
            new(-76,-28,9,5), new(-60,-21,9,4), new(-76,-10,9,3),
            new(-61,16,9,4), new(-77,23,7,3), new(-72,42,10,4),
            new(-49,58,10,3), new(-29,62,9,2), new(36,61,11,3), new(52,57,9,2)
        };

        public static void Attach(Transform terrain)
        {
            if (terrain.Find("Landscape")) return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Path);
            if (prefab) PrefabUtility.InstantiatePrefab(prefab, terrain);
        }

        // 在现有网格上局部更新两个远角，保留其它顶点和原资产引用。
        static void ReshapeCorners(Transform board, Transform ground)
        {
            ScatterBuilder.SetGrassEras(board.Find("Scatter"));
            var mesh = ground.GetComponent<MeshFilter>().sharedMesh;
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var colors = mesh.colors;
            var collider = ground.GetComponent<MeshCollider>();
            var prior = Object.Instantiate(mesh);
            var oldSurface = ground.gameObject.AddComponent<MeshCollider>();
            oldSurface.sharedMesh = prior;
            try
            {
                const float e = 0.32f;
                for (int i=0; i<vertices.Length; i++)
                {
                    float x=vertices[i].x/Y, z=vertices[i].z/Y;
                    if (BoardMap.HeadlandMask(x,z) <= 0) continue;
                    vertices[i].y = BoardMap.Height(x,z)*Y;
                    float dx = BoardMap.Height(x+e,z)-BoardMap.Height(x-e,z);
                    float dz = BoardMap.Height(x,z+e)-BoardMap.Height(x,z-e);
                    normals[i] = new Vector3(-dx,2*e,-dz).normalized;
                    colors[i] = BoardMap.Weights(x,z,normals[i]);
                }
                mesh.vertices=vertices; mesh.normals=normals; mesh.colors=colors;
                mesh.RecalculateBounds();
                EditorUtility.SetDirty(mesh);
                collider.sharedMesh=null;
                collider.sharedMesh=mesh;
                Physics.SyncTransforms();
                float GroundY(MeshCollider surface, Vector3 p)
                {
                    var ray = new Ray(ground.TransformPoint(new Vector3(p.x,0.4f,p.z)), -ground.up);
                    return surface.Raycast(ray,out var hit,2) ? ground.InverseTransformPoint(hit.point).y : p.y;
                }
                foreach (Transform prop in board.Find(PropBuilder.Root))
                {
                    var p=prop.localPosition;
                    if (BoardMap.HeadlandMask(p.x/Y,p.z/Y) <= 0) continue;
                    float bury = prop.name.Contains("Watchtower") ? 0.003f :
                        prop.name.Contains("Cliff_Cluster") ? 0.016f :
                        prop.name.Contains("Rock_A") ? 0.008f : 0.003f;
                    p.y = GroundY(collider,p) - bury;
                    prop.localPosition=p;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(prop);
                }
                foreach (string group in new[]{"Scatter","ScatterFuture"})
                foreach (var mf in board.Find(group).GetComponentsInChildren<MeshFilter>(true))
                {
                    var m = mf.sharedMesh;
                    if (m.bounds.min.z > -0.33f || (m.bounds.min.x > -0.55f && m.bounds.max.x < 0.55f)) continue;
                    var points = m.vertices;
                    bool changed = false;
                    for(int i=0;i<points.Length;i++)
                    {
                        var p = points[i];
                        if (p.z > -0.33f || Mathf.Abs(p.x) < 0.55f) continue;
                        float delta = GroundY(collider,p)-GroundY(oldSurface,p);
                        if (Mathf.Abs(delta) < 0.00001f) continue;
                        points[i].y += delta;
                        changed = true;
                    }
                    // 旧河道一直通到盘边，裁掉新泉眼上方的芦苇，避免把苇叶拉成岩壁上的尖刺。
                    if (m.name == "Scatter_3")
                    {
                        var tris = m.triangles;
                        var keep = new List<int>(tris.Length);
                        for (int j=0; j<tris.Length; j+=3)
                        {
                            var p = points[tris[j]]/Y;
                            if (p.z < BoardMap.Pool.z + 0.8f && BoardMap.RiverDistance(p.x,p.z) < 6.5f) continue;
                            keep.Add(tris[j]); keep.Add(tris[j+1]); keep.Add(tris[j+2]);
                        }
                        if (keep.Count < tris.Length) { m.SetTriangles(keep,0); changed=true; }
                    }
                    if (!changed) continue;
                    m.vertices = points; m.RecalculateBounds(); EditorUtility.SetDirty(m);
                }
            }
            finally { Object.DestroyImmediate(oldSurface); Object.DestroyImmediate(prior); }

            var river = board.Find("RiverWater").GetComponent<MeshFilter>().sharedMesh;
            var rv=river.vertices;
            var rc=river.colors;
            for(int i=0;i<rv.Length;i++)
            {
                var p=rv[i]/Y;
                if (BoardMap.HeadlandMask(p.x,p.z) > 0)
                    rc[i].a = Mathf.Clamp01((BoardMap.WaterLevel-BoardMap.Height(p.x,p.z))/(BoardMap.WaterLevel-BoardMap.RiverBed));
            }
            river.colors=rc;
            EditorUtility.SetDirty(river);
            var falls=board.Find("Waterfalls");
            foreach(bool upper in new[]{true,false})
            {
                var m=falls.Find(upper ? "PeakUpperWaterfall" : "PeakLowerWaterfall").GetComponent<MeshFilter>().sharedMesh;
                var updated=FloatingIslandBuilder.SpringFall(upper);
                EditorUtility.CopySerialized(updated,m);
                EditorUtility.SetDirty(m);
                Object.DestroyImmediate(updated);
                falls.Find(upper ? "PeakMidMist" : "PeakPoolMist").localPosition =
                    (upper ? BoardMap.Ledge : BoardMap.Pool)*Y + Vector3.up*0.004f;
            }
        }

        [MenuItem("WarTable/地形/重建五时代山脊与树林")]
        public static void Build()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity");
            var board = GameObject.Find(BoardBuilder.Root).transform;
            var ground = board.Find("Terrain");
            var savedPads = BoardMap.Pads;
            try
            {
                BoardMap.Pads = null;
                ReshapeCorners(board,ground);
                AssetDatabase.SaveAssets();
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            finally { BoardMap.Pads = savedPads; }
            var baseMesh = ground.GetComponent<MeshFilter>().sharedMesh;
            var look = ground.GetComponent<EraLook>();
            var root = new GameObject("Landscape");
            root.transform.SetParent(ground, false);
            var old = ground.Find("Landscape");
            if (old && old != root.transform) Object.DestroyImmediate(old.gameObject);
            try
            {
                for (int era = 0; era < Settings.Eras; era++)
                {
                    look.PreviewEra(era);
                    var reserved = new List<Vector3>();
                    foreach (Transform prop in board.Find(PropBuilder.Root))
                    {
                        if (!prop.gameObject.activeInHierarchy) continue;
                        var p = board.InverseTransformPoint(prop.position) / Y;
                        var r = prop.GetComponentInChildren<MeshRenderer>();
                        float radius = r ? Mathf.Max(r.bounds.extents.x, r.bounds.extents.z) / (Y * board.lossyScale.x) : 2f;
                        reserved.Add(new Vector3(p.x, p.z, Mathf.Clamp(radius, 1f, 6f)));
                    }
                    var group = new GameObject("TerrainRidge_" + era);
                    group.transform.SetParent(root.transform, false);
                    group.AddComponent<EraOnly>().era = era;
                    var mesh = Ridge(baseMesh, era, reserved);
                    group.AddComponent<MeshFilter>().sharedMesh = mesh;
                    group.AddComponent<MeshRenderer>().sharedMaterial = look.terrain.sharedMaterial;
                    var ridge = group.AddComponent<MeshCollider>();
                    ridge.sharedMesh = mesh;
                    Physics.SyncTransforms();
                    Plant(era, reserved, ground.GetComponent<MeshCollider>(), ridge);
                    // 布景带不参与射线交互，烘焙时再建临时碰撞体。
                    Object.DestroyImmediate(ridge);
                    group.SetActive(era == 0);
                }
                foreach (Transform t in root.transform) t.gameObject.SetActive(t.GetComponent<EraOnly>().era == 0);
                CascadeBuilder.Attach(root.transform);
                if (!PrefabUtility.SaveAsPrefabAsset(root, Path)) throw new System.Exception("Landscape prefab");
            }
            finally { Object.DestroyImmediate(root); }
            AssetDatabase.SaveAssets();
            // 重新打开，避免把预览时代的显隐状态存进原场景。
            scene = EditorSceneManager.OpenScene(scene.path);
            ground = GameObject.Find(BoardBuilder.Root).transform.Find("Terrain");
            Attach(ground);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        [MenuItem("WarTable/地形/巡检五时代地形")]
        public static void Inspect()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity");
            var board = GameObject.Find(BoardBuilder.Root).transform;
            var ground = board.Find("Terrain");
            var look = ground.GetComponent<EraLook>();
            var landscape = ground.Find("Landscape");
            board.GetComponent<BoardLook>().Apply();
            var cover = GameObject.Find(CoverBuilder.Root);
            if (cover) cover.SetActive(false);
            var original = Settings.EraOverride;
            try
            {
                for (int era = 0; era < Settings.Eras; era++)
                {
                    Settings.EraOverride = era;
                    look.PreviewEra(era);
                    if (board.Find("Scatter").gameObject.activeSelf != (era < 3))
                        throw new System.Exception($"时代 {era} 植被切换错误");
                    int active = 0;
                    foreach (Transform group in landscape)
                    {
                        if (!group.gameObject.activeInHierarchy) continue;
                        if (group.name == "TerrainRidge_Riverbank")
                        {
                            var bank = group.GetComponent<MeshFilter>().sharedMesh;
                            if (bank.bounds.min.x < BoardMap.Half * Y || bank.bounds.max.x > BoardMap.HalfX * Y)
                                throw new System.Exception("Riverbank outside scenery strip");
                            continue;
                        }
                        active++;
                        if (!group.GetComponent<EraOnly>().ActiveIn(era)) throw new System.Exception(group.name);
                        var mesh = group.GetComponent<MeshFilter>().sharedMesh;
                        foreach (var v in mesh.vertices)
                            if (Mathf.Max(Mathf.Abs(v.x), Mathf.Abs(v.z)) < BoardMap.Half * Y)
                                throw new System.Exception($"山脚进入战场 {v}");
                        foreach (Transform prop in group)
                        {
                            Vector3 q = prop.localPosition / Y;
                            if (Mathf.Max(Mathf.Abs(q.x), Mathf.Abs(q.z)) < BoardMap.Half ||
                                BoardMap.RoadDistance(q.x, q.z) <= BoardMap.RoadHalfWidth ||
                                BoardMap.RiverDistance(q.x, q.z) <= BoardMap.RiverHalfWidth ||
                                (era >= 3 && prop.name.StartsWith("Tree_")))
                                throw new System.Exception($"{group.name}/{prop.name} 落点错误 {q}");
                        }
                        Debug.Log($"[LandscapeCheck] {group.name} props={group.childCount} triangles={mesh.triangles.Length/3}");
                    }
                    if (active != 1) throw new System.Exception($"时代 {era} 同时显示了 {active} 个地形");
                    WTCapture.Shot($"Logs/LandscapeCheck/overview_{era}.png",
                        board.TransformPoint(0f, 1.52f, 0.89f), board.TransformPoint(0f,0f,0.09f), 45f, 1800, 1280);
                    WTCapture.Shot($"Logs/LandscapeCheck/tower_{era}.png",
                        board.TransformPoint(-0.32f, 0.24f, -0.02f), board.TransformPoint(-0.68f,0.05f,-0.48f), 42f);
                    WTCapture.Shot($"Logs/LandscapeCheck/river_{era}.png",
                        board.TransformPoint(0.43f, 0.19f, -0.01f), board.TransformPoint(0.643f,0.04f,-0.48f), 46f);
                }
            }
            finally
            {
                Settings.EraOverride = original;
                look.PreviewEra(Settings.Era);
            }
        }

        static float Gap(float x, float z, List<Vector3> occupied)
        {
            float free = Mathf.Min(BoardMap.HalfX - Mathf.Abs(x), BoardMap.HalfZ - Mathf.Abs(z));
            free = Mathf.Min(free, Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) - BoardMap.Half);
            if (free <= 0 || ScatterBuilder.InField(x,z)) return 0;
            free = Mathf.Min(free, BoardMap.RiverDistance(x,z) - BoardMap.RiverHalfWidth - 1f);
            free = Mathf.Min(free, BoardMap.RoadDistance(x,z) - BoardMap.RoadHalfWidth - 0.7f);
            foreach (var p in occupied)
            {
                float dx = x-p.x, dz = z-p.y;
                if (Mathf.Abs(dx) < free+p.z && Mathf.Abs(dz) < free+p.z)
                    free = Mathf.Min(free, Mathf.Sqrt(dx*dx + dz*dz) - p.z);
                if (free <= 0) return 0;
            }
            return free;
        }

        static Mesh Ridge(Mesh source, int era, List<Vector3> occupied)
        {
            var v = source.vertices;
            var c = source.colors;
            var raised = new bool[v.Length];
            for (int i=0; i<v.Length; i++)
            {
                float x = v[i].x/Y, z = v[i].z/Y;
                // 给下沉收边预留一格对角线宽度，整片网格均留在战场外。
                float fade = Mathf.SmoothStep(0, 1, (Gap(x,z,occupied) - 0.95f) / 3.4f);
                float lift = 0;
                if (fade > 0)
                {
                    float noise = BoardMap.Fbm(x*0.23f+era, z*0.23f);
                    foreach (var a in Groves)
                    {
                        float u = (x-a.x)/a.z, w = (z-a.y)/a.z;
                        if (era == 4) u += w * 0.62f;
                        float d = Mathf.Sqrt(u*u+w*w) + (noise-0.5f) * (era == 3 ? 0.10f : 0.37f);
                        float hill = Mathf.SmoothStep(1,0,d);
                        switch (era)
                        {
                            case 1: hill *= 0.78f + 1.25f * noise; break;
                            case 2: hill *= 0.55f; break;
                            case 3: hill = 0.58f * Mathf.SmoothStep(1,0,Mathf.Abs(d-0.58f)/0.33f); break;
                            case 4: hill = Mathf.Pow(hill,1.45f) * (0.7f + 1.8f*noise); break;
                        }
                        lift = Mathf.Max(lift, a.w * hill);
                    }
                }
                lift = lift * fade - 0.12f;
                v[i].y += lift * Y;
                raised[i] = lift > 0;
                float rock = Mathf.SmoothStep(0,1, lift / (era == 0 || era == 2 ? 6f : 3.4f));
                c[i] = Color.Lerp(c[i], new Color(0.12f,0,0.86f,0), rock);
            }
            // 仅保留凸出原表面的三角面，外圈同网格下沉 1.2 mm 收边。
            var tri = source.triangles;
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var faces = new List<int>();
            var index = new Dictionary<int,int>();
            for (int i=0; i<tri.Length; i+=3)
            {
                if (!raised[tri[i]] && !raised[tri[i+1]] && !raised[tri[i+2]]) continue;
                for (int j=i; j<i+3; j++)
                {
                    int k = tri[j];
                    if (!index.TryGetValue(k,out int n))
                    {
                        index.Add(k, n=verts.Count);
                        verts.Add(v[k]); cols.Add(c[k]);
                    }
                    faces.Add(n);
                }
            }
            string path = $"Assets/_WarTable/Art/Generated/TerrainRidge_{era}.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool create = !mesh;
            if (create) mesh = new Mesh { name = "TerrainRidge_" + era };
            mesh.Clear(); mesh.SetVertices(verts); mesh.SetColors(cols); mesh.SetTriangles(faces,0);
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            if (create) AssetDatabase.CreateAsset(mesh,path);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        static void Plant(int era, List<Vector3> occupied, MeshCollider ground, MeshCollider ridge)
        {
            var rnd = new System.Random(739 + era);
            float R() => (float)rnd.NextDouble();
            int trees = 0, count = 0;
            var tr = ground.transform;
            foreach (var a in Groves)
            {
                int max = era switch { 0 => 4, 1 => 3, 2 => 2, _ => 2 };
                if (a.y > 50) max = 1;
                for (int slot=0; slot<max+2; slot++)
                {
                    bool tall = slot<max;
                    string id;
                    if (era >= 3)
                        id = !tall ? "F_Rock_B" : slot == 0 && R() < 0.55f ?
                            (era == 4 ? "S_Spire" : a.y < 0 ? "F_Crystal_A_V" : "F_Crystal_A") : "F_Rock_A";
                    else if (!tall) id = R() < (era == 1 ? 0.2f : 0.64f) ? "Bush_A" : "Rock_B";
                    else if (era == 1 && R()<0.72f) id = "Tree_Dead";
                    else if (R() < (a.y < -28 ? 0.85f : 0.42f)) id = R()<0.5f ? "Tree_Pine_A" : "Tree_Pine_B";
                    else id = R()<0.5f ? "Tree_Oak_A" : "Tree_Oak_B";
                    bool tree = id.StartsWith("Tree_");
                    float scale = (slot==0 ? 1.15f : 0.65f) + R()*0.38f;
                    if (a.y > 36 && tall) scale *= 0.68f;
                    if (era >= 3) scale *= 1.34f;
                    float radius = scale * (tree ? (id.Contains("Oak") ? 2.2f : 1.45f) : tall ? 1.65f : 0.85f);
                    for (int attempt=0; attempt<38; attempt++)
                    {
                        float angle = R()*Mathf.PI*2, d = Mathf.Sqrt(R()) * a.z * (attempt<8 ? 0.52f : 0.95f);
                        float x = a.x + Mathf.Cos(angle)*d, z = a.y + Mathf.Sin(angle)*d;
                        if (Gap(x,z,occupied) < radius) continue;
                        var ray = new Ray(tr.TransformPoint(new Vector3(x,40,z)*Y), -tr.up);
                        if (!ground.Raycast(ray,out var hit,2)) continue;
                        if (ridge.Raycast(ray,out var upper,2) && upper.distance < hit.distance) hit = upper;
                        if (Vector3.Dot(tr.up,hit.normal) < (tree ? 0.79f : 0.68f)) continue;
                        var pf = AssetDatabase.LoadAssetAtPath<GameObject>($"{WTArt.PrefabDir}/{id}.prefab");
                        var go = (GameObject)PrefabUtility.InstantiatePrefab(pf,ridge.transform);
                        go.name = $"{id}_{count++}";
                        go.transform.localPosition = tr.InverseTransformPoint(hit.point) - Vector3.up * ((tree ? 0.003f : 0.004f)*scale);
                        go.transform.localRotation = Quaternion.Euler(0,R()*360,0);
                        go.transform.localScale = new Vector3(scale,scale*(0.94f+R()*0.15f),scale);
                        occupied.Add(new Vector3(x,z,radius));
                        if (tree) trees++;
                        break;
                    }
                }
            }
            Debug.Log($"[Landscape] era={era} trees={trees} props={count} ridge={ridge.sharedMesh.vertexCount}");
        }
    }
}
