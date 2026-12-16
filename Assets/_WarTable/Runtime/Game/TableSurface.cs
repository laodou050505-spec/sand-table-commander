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
        Material original, capture, table;
        RenderTexture surface;
        MaterialPropertyBlock props;
        bool dirty;
        static readonly int Immersive = Shader.PropertyToID("_WTImmersive");

        public void Refresh(Renderer target)
        {
            if (!original)
            {
                ground = target;
                original = target.sharedMaterial;
                if (!original || original.shader.name != "WarTable/TerrainSplat") { enabled = false; return; }
                capture = new Material(original) { name = "Terrain bake", enableInstancing = false };
                capture.EnableKeyword("WT_SURFACE_CAPTURE");
                capture.SetFloat("_SurfaceCull", 0);
                table = new Material(original) { name = "Terrain table" };
                table.EnableKeyword("WT_SURFACE_TABLE");
            }
            dirty = true;
            ground.sharedMaterial = original;
        }

        void OnEnable() => RenderPipelineManager.endCameraRendering += AfterCamera;
        void OnDisable() => RenderPipelineManager.endCameraRendering -= AfterCamera;

        void LateUpdate()
        {
            if (!ground || !table) return;
            if (!surface || !surface.IsCreated()) dirty = true;
            var desired = dirty || Shader.GetGlobalFloat(Immersive) > .5f ? original : table;
            if (ground.sharedMaterial != desired) ground.sharedMaterial = desired;
        }

        void AfterCamera(ScriptableRenderContext context, Camera camera)
        {
            if (!dirty || !ground || !table || camera.cameraType != CameraType.Game ||
                !ground.enabled || !ground.gameObject.activeInHierarchy ||
                Shader.GetGlobalFloat(Immersive) > .5f || Shader.GetGlobalFloat("_WTBoardLightOn") < .5f) return;
            var mesh = ground.GetComponent<MeshFilter>().sharedMesh;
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
                props ??= new MaterialPropertyBlock();
                ground.GetPropertyBlock(props);
                cmd.SetRenderTarget(surface);
                cmd.ClearRenderTarget(false, true, Color.clear);
                cmd.DrawMesh(mesh, ground.localToWorldMatrix, capture, 0, 0, props);
                cmd.GenerateMips(surface);
                context.ExecuteCommandBuffer(cmd);
                context.Submit();
                dirty = false;
                ground.sharedMaterial = table;
                Debug.Log($"[WT-Surface] {mesh.name} {surface.width}x{surface.height}");
            }
            finally { CommandBufferPool.Release(cmd); }
        }

        void OnDestroy()
        {
            if (ground && original) ground.sharedMaterial = original;
            if (surface) { surface.Release(); Destroy(surface); }
            if (capture) Destroy(capture);
            if (table) Destroy(table);
        }
    }
}
