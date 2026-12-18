using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.Game
{
    // Shade the static terrain once in board space. The two eyes can then share the
    // expensive material blend without sharing their projection or depth buffer.
    [DisallowMultipleComponent]
    public sealed class TableSurface : MonoBehaviour
    {
        Renderer ground;
        MeshFilter filter;
        Mesh source, proxy;
        Material original, capture, table;
        RenderTexture surface;
        MaterialPropertyBlock props;
        bool dirty, scanned;
        static readonly int Immersive = Shader.PropertyToID("_WTImmersive");

        public void Refresh(Renderer target)
        {
            // The table pass restores fine scan detail per eye. Only the material
            // blend and lighting are shared. Immersive views use the source below.
            enabled = true;
            if (!original)
            {
                ground = target;
                filter = target.GetComponent<MeshFilter>();
                original = target.sharedMaterial;
                if (!original || original.shader.name != "WarTable/TerrainSplat") { enabled = false; return; }
                capture = new Material(original) { name = "Terrain bake", enableInstancing = false };
                capture.EnableKeyword("WT_SURFACE_CAPTURE");
                capture.SetFloat("_SurfaceCull", 0);
                table = new Material(original) { name = "Terrain table" };
                table.EnableKeyword("WT_SURFACE_TABLE");
            }
            props ??= new MaterialPropertyBlock();
            ground.GetPropertyBlock(props);
            bool scan = props.GetFloat("_ScanGround") > .5f;
            var mesh = proxy && filter.sharedMesh == proxy ? source : filter.sharedMesh;
            if (mesh && (mesh != source || scanned != scan))
            {
                if (proxy) Destroy(proxy);
                source = mesh;
                scanned = scan;
                // Contact fans sit 0.06 mm over the scanned road. Keep that
                // surface tighter than the coarse proxy used in other eras.
                proxy = TableMesh(source, scanned ? .00005f : .00030f);
            }
            filter.sharedMesh = source;
            dirty = true;
            ground.sharedMaterial = original;
        }

        // BoardBuilder emits a regular grid. Coarsen only the displayed, shaded
        // surface. Keep the source mesh for picking, baking and immersive views.
        static Mesh TableMesh(Mesh source, float tolerance)
        {
            if (!source.isReadable || source.subMeshCount != 1) return null;
            var p = source.vertices;
            if (p.Length < 9 || p.Length > 65535) return null;
            int row = 1;
            while (row < p.Length && p[row].z == p[0].z) row++;
            int rows = p.Length / row;
            if (row < 3 || rows < 3 || row * rows != p.Length || row % 2 == 0 || rows % 2 == 0) return null;
            // Vertex reordering at build time must never result in a scrambled surface.
            for (int i = 0; i < p.Length; i++)
                if (p[i].x != p[i % row].x || p[i].z != p[i / row * row].z) return null;

            bool Curved(int i, int step) =>
                Mathf.Abs(p[i].y - .5f * (p[i-step].y + p[i+step].y)) > tolerance;
            var indices = new System.Collections.Generic.List<int>(p.Length * 4);
            void Tri(int a, int b, int c) { indices.Add(a); indices.Add(b); indices.Add(c); }
            void Edge(int center, int a, int b, bool split)
            {
                if (!split) { Tri(center, a, b); return; }
                int mid = (a + b) / 2;
                Tri(center, a, mid);
                Tri(center, mid, b);
            }
            // Both neighbours use exactly the same midpoint test at a shared edge.
            for (int z = 0; z < rows - 1; z += 2)
                for (int x = 0; x < row - 1; x += 2)
                {
                    int a = z * row + x, b = a + 2, c = a + 2 * row, d = c + 2, m = a + row + 1;
                    bool left = Curved(m-1, row), right = Curved(m+1, row);
                    bool top = Curved(m+row, 1), bottom = Curved(m-row, 1);
                    if (!left && !right && !top && !bottom && !Curved(m, row-1))
                    {
                        Tri(a, c, b); Tri(b, c, d);
                        continue;
                    }
                    Edge(m, a, c, left); Edge(m, c, d, top);
                    Edge(m, d, b, right); Edge(m, b, a, bottom);
                }
            var result = new Mesh { name = source.name + " (table)", vertices = p };
            if (source.HasVertexAttribute(VertexAttribute.TexCoord0))
            {
                var track = new System.Collections.Generic.List<Vector3>(p.Length);
                source.GetUVs(0,track);
                result.SetUVs(0,track);
            }
            result.SetTriangles(indices, 0, false);
            result.bounds = source.bounds;
            result.UploadMeshData(true);
            Debug.Log($"[WT-Surface] {source.name} {source.GetIndexCount(0)/3} -> {indices.Count/3} triangles");
            return result;
        }

        void OnEnable() => RenderPipelineManager.endCameraRendering += AfterCamera;
        void OnDisable()
        {
            RenderPipelineManager.endCameraRendering -= AfterCamera;
            if (ground && ground.sharedMaterial == table) ground.sharedMaterial = original;
            if (filter && proxy && filter.sharedMesh == proxy) filter.sharedMesh = source;
        }

        void LateUpdate()
        {
            if (!ground || !table) return;
            if (!surface || !surface.IsCreated()) dirty = true;
            var desired = dirty || RenderSettings.fog || Shader.GetGlobalFloat(Immersive) > .5f ? original : table;
            if (proxy && (filter.sharedMesh == source || filter.sharedMesh == proxy))
            {
                var draw = desired == table ? proxy : source;
                if (filter.sharedMesh != draw) filter.sharedMesh = draw;
            }
            if (ground.sharedMaterial != desired) ground.sharedMaterial = desired;
        }

        void AfterCamera(ScriptableRenderContext context, Camera camera)
        {
            if (!dirty || !ground || !table || RenderSettings.fog || camera.cameraType != CameraType.Game ||
                !ground.enabled || !ground.gameObject.activeInHierarchy ||
                Shader.GetGlobalFloat(Immersive) > .5f || Shader.GetGlobalFloat("_WTBoardLightOn") < .5f) return;
            var mesh = source;
            if (!mesh) return;
            if (!surface)
            {
                surface = new RenderTexture(3072, 2624, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
                {
                    name = "Table surface", useMipMap = true, autoGenerateMips = false,
                    wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4
                };
                table.SetTexture("_TableSurface", surface);
            }
            if (!surface.IsCreated() && !surface.Create()) { enabled = false; return; }
            // The camera has populated URP's light and sky constants. Capture outside
            // the stereo pass. No CPU readback or per-frame render pass is required.
            var cmd = CommandBufferPool.Get("Bake table surface");
            try
            {
                ground.GetPropertyBlock(props);
                cmd.SetRenderTarget(surface);
                cmd.ClearRenderTarget(false, true, Color.clear);
                cmd.DrawMesh(mesh, ground.localToWorldMatrix, capture, 0, 0, props);
                cmd.GenerateMips(surface);
                context.ExecuteCommandBuffer(cmd);
                context.Submit();
                dirty = false;
                ground.sharedMaterial = table;
                if (proxy) filter.sharedMesh = proxy;
                Debug.Log($"[WT-Surface] {mesh.name} {surface.width}x{surface.height}");
            }
            finally { CommandBufferPool.Release(cmd); }
        }

        void OnDestroy()
        {
            if (ground && original) ground.sharedMaterial = original;
            if (proxy) Destroy(proxy);
            if (surface) { surface.Release(); Destroy(surface); }
            if (capture) Destroy(capture);
            if (table) Destroy(table);
        }
    }
}
