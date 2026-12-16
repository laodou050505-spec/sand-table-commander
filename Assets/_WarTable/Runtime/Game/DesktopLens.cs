#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace WarTable.Game
{
    // One editor preview session. Never add a renderer feature to the shared device asset.
    sealed class DesktopLens : IDisposable
    {
        readonly Stack<Action> restore = new();

        sealed class FocusPass : ScriptableRenderPass
        {
            readonly Material material;
            public FocusPass(Material material)
            {
                this.material = material;
                requiresIntermediateTexture = true;
                renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
            {
                var resources = frameData.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;
                var src = resources.activeColorTexture;
                var desc = src.GetDescriptor(graph);
                desc.name = "Tabletop focus";
                desc.clearBuffer = false;
                desc.msaaSamples = MSAASamples.None;
                desc.bindTextureMS = false;
                var dest = graph.CreateTexture(desc);
                graph.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(src, dest, material, 0), "Tabletop lens");
                resources.cameraColor = dest;
            }
        }

        public Vector3 Open(WarGame game, Camera camera)
        {
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            var shader = UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/_WarTable/Editor/DesktopLens.shader");
            if (!pipeline || !shader || !shader.isSupported) throw new InvalidOperationException("Desktop lens requires URP and DesktopLens.shader");
            var material = CoreUtils.CreateEngineMaterial(shader);
            var pass = new FocusPass(material);
            var data = camera.GetUniversalAdditionalCameraData();
            void Enqueue(ScriptableRenderContext context, Camera active)
            {
                if (active == camera) data.scriptableRenderer.EnqueuePass(pass);
            }
            RenderPipelineManager.beginCameraRendering += Enqueue;
            restore.Push(() => {
                RenderPipelineManager.beginCameraRendering -= Enqueue;
                CoreUtils.Destroy(material);
            });

            var board = game.board;
            var scale = board.lossyScale.x;
            var lod = QualitySettings.lodBias;
            var msaa = pipeline.msaaSampleCount;
            var resolution = pipeline.mainLightShadowmapResolution;
            var distance = pipeline.shadowDistance;
            var cascades = pipeline.shadowCascadeCount;
            var renderScale = pipeline.renderScale;
            bool shadows = data.renderShadows, allowAA = camera.allowMSAA;
            restore.Push(() => {
                QualitySettings.lodBias = lod;
                if (data) data.renderShadows = shadows;
                if (camera) camera.allowMSAA = allowAA;
                if (!pipeline) return;
                pipeline.msaaSampleCount = msaa;
                pipeline.mainLightShadowmapResolution = resolution;
                pipeline.shadowDistance = distance;
                pipeline.shadowCascadeCount = cascades;
                // WarGame may already have restored the device scale on XR handover.
                if (Mathf.Approximately(pipeline.renderScale, Mathf.Max(renderScale, 1.5f)))
                    pipeline.renderScale = renderScale;
            });
            QualitySettings.lodBias = Mathf.Max(3f, lod);
            data.renderShadows = camera.allowMSAA = true;
            pipeline.renderScale = Mathf.Max(renderScale, 1.5f);
            pipeline.msaaSampleCount = 4;
            pipeline.mainLightShadowmapResolution = 4096;
            pipeline.shadowDistance = 1.35f * scale;
            pipeline.shadowCascadeCount = 1;

            var sun = Object.FindObjectsByType<Light>()
                .Where(l => l.isActiveAndEnabled && l.type == LightType.Directional)
                .OrderByDescending(l => l.intensity).FirstOrDefault();
            if (sun)
            {
                var mode = sun.shadows;
                var strength = sun.shadowStrength;
                var rotation = sun.transform.rotation;
                var colour = sun.color;
                restore.Push(() => {
                    if (!sun) return;
                    sun.shadows = mode;
                    sun.shadowStrength = strength;
                    sun.transform.rotation = rotation;
                    sun.color = colour;
                });
                sun.shadows = LightShadows.Soft;
                sun.shadowStrength = .73f;
                sun.transform.rotation = Quaternion.LookRotation(board.TransformDirection(new Vector3(1f, -1f, -.35f)), board.up);
                sun.color = new Color(1f, .96f, .885f);
            }

            var signs = game.signs ? game.signs.GetComponentsInChildren<Renderer>(true)
                .Where(r => !r.forceRenderingOff).ToArray() : Array.Empty<Renderer>();
            var strips = Object.FindObjectsByType<Canvas>()
                .Where(c => c.enabled && c.name.StartsWith("UnitStrip_")).ToArray();
            var units = game.view.Views.Values;
            var casters = units.SelectMany(v => v.Root.GetComponentsInChildren<Renderer>(true))
                .Where(r => (r is SkinnedMeshRenderer || r is MeshRenderer) && r.shadowCastingMode == ShadowCastingMode.Off &&
                    !r.name.Contains("ContactShadow") && r.sharedMaterial && r.sharedMaterial.FindPass("ShadowCaster") >= 0).ToArray();
            restore.Push(() => {
                foreach (var r in signs) if (r) r.forceRenderingOff = false;
                foreach (var strip in strips) if (strip) strip.enabled = true;
                foreach (var r in casters) if (r) r.shadowCastingMode = ShadowCastingMode.Off;
            });
            foreach (var r in signs) r.forceRenderingOff = true;
            foreach (var strip in strips) strip.enabled = false;
            foreach (var r in casters) r.shadowCastingMode = ShadowCastingMode.On;

            var force = units.Where(v => v.Agent.Team == WarTable.Command.BattleCommand.Me && v.Agent.Alive && !v.Agent.Gone && v.Root.activeInHierarchy).ToArray();
            // The rear line can be far behind. Keep the framing centred on an actual unit.
            var centre = board.position;
            if (force.Length > 0)
            {
                var mean = force.Aggregate(Vector3.zero, (sum, v) => sum + v.Root.transform.position) / force.Length;
                centre = force.OrderBy(v => (v.Root.transform.position - mean).sqrMagnitude).First().Root.transform.position;
            }
            return centre + board.up * (.012f * scale);
        }

        public void Dispose()
        {
            while (restore.Count > 0) restore.Pop()();
        }
    }
}
#endif
