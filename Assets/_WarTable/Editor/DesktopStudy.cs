using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using WarTable.Game;

namespace WarTable.EditorTools
{
    // WT_LENS_STUDY=<output folder> via CampaignSmoke. Both views use the live Game camera.
    static class DesktopStudy
    {
        public static void Capture(WarGame game, string folder)
        {
            Directory.CreateDirectory(folder);
            var fly = Object.FindAnyObjectByType<EditorFlyCam>();
            var cam = FlyCam.Cam;
            var pipeline = (UniversalRenderPipelineAsset)GraphicsSettings.currentRenderPipeline;
            var before = (pipeline.renderScale, pipeline.msaaSampleCount, pipeline.shadowDistance,
                pipeline.mainLightShadowmapResolution, pipeline.shadowCascadeCount, QualitySettings.lodBias, cam.fieldOfView);
            var b = game.board;
            const int w = 3840, h = 1872;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var read = new Texture2D(w, h, TextureFormat.RGB24, false);
            var active = RenderTexture.active;
            var oldTarget = cam.targetTexture;
            var pose = new Pose(cam.transform.position, cam.transform.rotation);
            void Shot(string name)
            {
                cam.Render();
                RenderTexture.active = rt;
                read.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), read.EncodeToPNG());
                RenderTexture.active = active;
                Debug.Log($"[Lens] {name} FOV={cam.fieldOfView}, scale={pipeline.renderScale}, AA={pipeline.msaaSampleCount}, eye={b.InverseTransformPoint(cam.transform.position)}");
            }

            try
            {
                cam.targetTexture = rt;
                fly.Look(b.TransformPoint(new Vector3(0, .72f, 1.18f)), b.TransformPoint(new Vector3(0, .02f, -.04f)));
                Shot("wide");
                if (!fly.SetMiniature(true)) throw new System.InvalidOperationException("No desktop lens");
                Shot("gate");
                var eye = cam.transform.position;
                var aim = fly.MiniatureTarget;
                var fov = cam.fieldOfView;
                fly.Look(aim + b.TransformVector(new Vector3(.187f, .223f, -.123f)), aim);
                Shot("march");
                var village = b.TransformPoint(new Vector3(-.185f, .042f, -.454f));
                fly.Look(village + b.TransformVector(new Vector3(-.065f, .245f, .275f)), village);
                Shot("village");
                var river = b.TransformPoint(new Vector3(BoardMap.RiverX(BoardMap.BridgeZ) * BoardMap.Yard,
                    .009f, BoardMap.BridgeZ * BoardMap.Yard));
                fly.Look(river + b.TransformVector(new Vector3(.271f, .264f, .192f)), river);
                Shot("bridge");
                var fort = b.TransformPoint(new Vector3(.009f, .048f, -.464f));
                fly.Look(fort + b.TransformVector(new Vector3(.032f, .368f, .455f)), fort);
                Shot("fort");
                fly.SetMiniature(false);
                if (before != (pipeline.renderScale, pipeline.msaaSampleCount, pipeline.shadowDistance,
                    pipeline.mainLightShadowmapResolution, pipeline.shadowCascadeCount, QualitySettings.lodBias, cam.fieldOfView))
                    throw new System.InvalidOperationException("Camera or quality settings leaked");
                fly.Look(eye, aim);
                cam.fieldOfView = fov;
                Shot("before");
            }
            finally
            {
                fly.SetMiniature(false);
                fly.Look(pose.position, pose.position + pose.rotation * Vector3.forward);
                cam.fieldOfView = before.fieldOfView;
                cam.targetTexture = oldTarget;
                RenderTexture.active = active;
                Object.DestroyImmediate(read);
                Object.DestroyImmediate(rt);
            }
        }
    }
}
