using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using WarTable.Game;
using Object = UnityEngine.Object;

namespace WarTable.EditorTools
{
    // Desktop art review only. Opt in with WT_MINIATURE_STUDY=1 during CampaignHands.
    // Integrate a disc aperture over a frozen Unity frame. Off-axis projections keep
    // the focus plane fixed, including the silhouettes beside the centre of the image.
    internal static class MiniatureStudy
    {
        internal static bool Enabled => Environment.GetEnvironmentVariable("WT_MINIATURE_STUDY") == "1";
        const string Menu = "WarTable/工具/实拍当前战场（4K 景深对照）";

        [MenuItem(Menu, true)]
        static bool CanCapture() => Application.isPlaying && !Application.isBatchMode;

        [MenuItem(Menu)]
        static void CaptureActive()
        {
            var game = Object.FindFirstObjectByType<WarGame>();
            if (!game || !game.board || !game.view ||
                (game.Now != WarGame.Phase.Deploy && game.Now != WarGame.Phase.Fight) ||
                !game.view.Views.Values.Any(v => v.Agent.Alive && !v.Agent.Gone))
            {
                Debug.LogWarning("请在布阵或交战时拍摄战场。");
                return;
            }
            string folder = Path.GetFullPath("Logs/FieldReview/" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            RenderStudy(game, game.board.position, game.Now == WarGame.Phase.Deploy, folder);
            EditorUtility.RevealInFinder(folder);
        }

        internal static void Capture(WarGame game, Vector3 focus, bool wide)
        {
            if (Enabled) RenderStudy(game, focus, wide, "Logs/Hands");
        }

        internal static bool Roadside => Environment.GetEnvironmentVariable("WT_ROADSIDE") == "1";

        internal static void RoadPortrait(WarGame game)
        {
            if (!Roadside) return;
            var rank = game.view.Views.Values.Where(v => v.Agent.Alive && !v.Agent.Gone &&
                v.Root.activeInHierarchy && v.Agent.Troop.Id == "kd_spearman").ToArray();
            if (rank.Length == 0) return;
            var centre = rank.Aggregate(Vector3.zero, (p,v) => p + v.Root.transform.position) / rank.Length;
            RenderStudy(game, centre + game.board.TransformVector(Vector3.up*.012f), false, "Logs/Hands", true);
            if (Environment.GetEnvironmentVariable("WT_FOREST_STUDY") == "1")
            {
                var decor = game.board.Find("Expedition scenery");
                var tree = decor?.Cast<Transform>().Where(t=>t.name.StartsWith("Tree_"))
                    .OrderBy(t=>Mathf.Abs(t.localPosition.z+.03f)).FirstOrDefault();
                if (tree)
                {
                    var site = tree.localPosition;
                    site.x -= Mathf.Sign(site.x)*.015f;
                    site.y += .014f;
                    RenderStudy(game,game.board.TransformPoint(site),false,"Logs/Hands",true,Shot.Grove);
                    var rankCentre = game.board.InverseTransformPoint(centre) + Vector3.up*.012f;
                    var edge = decor.Cast<Transform>().Where(t => t.name.StartsWith("Tree_"))
                        .OrderBy(t => (t.localPosition-rankCentre).sqrMagnitude).First().localPosition;
                    var flank = Vector3.Lerp(rankCentre,edge+Vector3.up*.018f,.45f);
                    RenderStudy(game,game.board.TransformPoint(flank),false,"Logs/Hands",true,Shot.Flank);
                }
                RenderStudy(game,game.board.TransformPoint(new Vector3(0,game.view.Ground(0,0).pos.y+.011f,0)),
                    false,"Logs/Hands",true,Shot.Field);
            }
            if (Environment.GetEnvironmentVariable("WT_VERGE_OVERVIEW") == "1")
            {
                var p = game.board.InverseTransformPoint(centre);
                var track = game.board.TransformPoint(new Vector3(0,p.y+.008f,p.z*.64f));
                RenderStudy(game, track, false, "Logs/Hands", true, Shot.Overview);
            }
        }

        enum Shot { March, Overview, Field, Grove, Flank }

        static void RenderStudy(WarGame game, Vector3 focus, bool wide, string folder, bool portrait = false, Shot shot = Shot.March)
        {
            Directory.CreateDirectory(folder);
            string prefix = Path.Combine(folder, portrait ? "Road-"+shot.ToString().ToLowerInvariant() :
                wide ? "07-field" : "07-melee");
            var signs = Object.FindObjectsByType<BoardSigns>(FindObjectsSortMode.None)
                .SelectMany(s => s.GetComponentsInChildren<Renderer>())
                .Where(r => r.enabled && !r.forceRenderingOff).ToArray();
            var strips = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)
                .Where(c => c.enabled && c.name.StartsWith("UnitStrip_")).ToArray();
            var oldAir = Shader.GetGlobalVector("_WTStudyAir");
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            var sun = Object.FindObjectsByType<Light>(FindObjectsSortMode.None)
                .Where(l => l.isActiveAndEnabled && l.type == LightType.Directional)
                .OrderByDescending(l => l.intensity).FirstOrDefault();
            var previousShadows = sun ? sun.shadows : LightShadows.None;
            float previousIntensity = sun ? sun.intensity : 1f;
            float previousStrength = sun ? sun.shadowStrength : 1f;
            var previousRotation = sun ? sun.transform.rotation : Quaternion.identity;
            var previousColor = sun ? sun.color : Color.white;
            var previousScale = pipeline ? pipeline.renderScale : 1f;
            var previousDistance = pipeline ? pipeline.shadowDistance : 0f;
            var previousResolution = pipeline ? pipeline.mainLightShadowmapResolution : 0;
            var previousCascades = pipeline ? pipeline.shadowCascadeCount : 1;
            float oldLodBias = QualitySettings.lodBias;
            var casters = game.view.Views.Values.SelectMany(v => v.Root.GetComponentsInChildren<Renderer>())
                .Where(r => (r is SkinnedMeshRenderer || r is MeshRenderer) &&
                            r.shadowCastingMode == ShadowCastingMode.Off &&
                            !r.name.Contains("ContactShadow") && r.sharedMaterial &&
                            r.sharedMaterial.FindPass("ShadowCaster") >= 0).Distinct().ToArray();
            var previous = RenderTexture.active;
            var go = new GameObject("Miniature study");
            const int w = 4096, h = 2000;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var read = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var cam = go.AddComponent<Camera>();
            try
            {
                foreach (var r in signs) r.forceRenderingOff = true;
                foreach (var c in strips) c.enabled = false;
                var board = game.board;
                var living = game.view.Views.Values.Where(v => v.Agent.Alive && !v.Agent.Gone)
                    .OrderBy(v => (v.Root.transform.position - focus).sqrMagnitude).ToArray();
                if (!portrait && living.Length > 0)
                {
                    // Aim at a standing unit or the seam of the closest two ranks.
                    var first = living[0];
                    var center = first.Root.transform.position;
                    var other = living.Where(v => v.Agent.Team != first.Agent.Team)
                        .OrderBy(v => (v.Root.transform.position - center).sqrMagnitude).FirstOrDefault();
                    if (!wide && other != null && (other.Root.transform.position-center).magnitude < .135f * board.lossyScale.x)
                        center = (center + other.Root.transform.position)*.5f;
                    focus = center + board.TransformVector(wide ? new Vector3(-.026f, .012f, -.06f) : Vector3.up*.012f);
                }
                float scale = board.lossyScale.x;
                var origin = focus + board.TransformVector(wide ?
                    new Vector3(.108f,.260f,.308f) : new Vector3(.046f,.171f,.233f));
                if (portrait)
                {
                    // High oblique view down the road. Keep the leading figure
                    // on the plane of focus and foreground stones close to the lens.
                    origin = focus + board.TransformVector(shot switch
                    {
                        Shot.Field => new Vector3(.082f,.94f,-.685f),
                        Shot.Flank => new Vector3(.025f,.288f,-.33f),
                        Shot.Grove => new Vector3(-Mathf.Sign(board.InverseTransformPoint(focus).x)*.14f,.154f,-.105f),
                        Shot.Overview => new Vector3(.285f,.431f,-.112f),
                        _ => new Vector3(.135f,.177f,-.133f)
                    });
                }
                var rot = Quaternion.LookRotation(focus-origin, board.up);
                float distance = Vector3.Distance(origin,focus);
                // Keep the output at native resolution under either quality profile.
                QualitySettings.lodBias = Mathf.Max(oldLodBias, 2.5f);
                if (pipeline)
                {
                    pipeline.renderScale = 1f;
                    pipeline.shadowDistance = distance * (portrait ? 1.72f : 2.5f);
                    pipeline.mainLightShadowmapResolution = 4096;
                    pipeline.shadowCascadeCount = 1;
                }
                if (sun)
                {
                    sun.shadows = LightShadows.Soft;
                    sun.intensity = previousIntensity * 1.18f;
                    sun.shadowStrength = .74f;
                    if (portrait)
                    {
                        sun.transform.rotation = Quaternion.LookRotation(rot * Vector3.left
                            - board.up*.94f + Vector3.ProjectOnPlane(rot*Vector3.back,board.up)*.37f, board.up);
                        sun.color = new Color(1f,.935f,.845f);
                        sun.intensity = previousIntensity * 1.12f;
                        sun.shadowStrength = .68f;
                    }
                }
                foreach (var renderer in casters) renderer.shadowCastingMode = ShadowCastingMode.On;
                Debug.Log($"[Miniature] {casters.Length} shadow casters, sun={sun}, render scale {previousScale} -> {pipeline?.renderScale}");
                cam.enabled = false;
                cam.stereoTargetEye = StereoTargetEyeMask.None;
                cam.targetTexture = rt;
                cam.transform.SetPositionAndRotation(origin,rot);
                cam.nearClipPlane = .008f;
                cam.farClipPlane = 80;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(.47f,.49f,.51f);
                cam.fieldOfView = portrait ? 25 : wide ? 35 : 30;
                cam.aspect = (float)w/h;
                Vector3 front = focus;
                if (!wide && !portrait)
                {
                    // Centre the visible ranks together, ignoring remote reinforcements.
                    var frame = new Bounds(new Vector3(.5f, .5f, distance), Vector3.zero);
                    float lowest = .5f;
                    foreach (var v in living)
                    {
                        var chest = v.Root.transform.position + board.up * (.012f * scale);
                        var p = cam.WorldToViewportPoint(chest);
                        if (p.z <= 0 || p.x < .08f || p.x > .92f || p.y < .14f || p.y > .86f) continue;
                        frame.Encapsulate(p);
                        if (p.y < lowest) { front = chest; lowest = p.y; }
                    }
                    focus = cam.ViewportToWorldPoint(new Vector3(frame.center.x, frame.center.y, distance));
                    origin = focus - rot * Vector3.forward * distance;
                    cam.transform.position = origin;
                }
                var inspect = cam.WorldToScreenPoint(front);
                var projection = cam.projectionMatrix;

                void Render(float x, float y)
                {
                    var lens = projection;
                    lens.m02 -= lens.m00 * x / distance;
                    lens.m12 -= lens.m11 * y / distance;
                    cam.transform.position = origin + rot * new Vector3(x,y,0);
                    cam.projectionMatrix = lens;
                    cam.Render();
                    RenderTexture.active = rt;
                    read.ReadPixels(new Rect(0,0,w,h),0,0,false);
                    RenderTexture.active = previous;
                }
                void Write(string label)
                {
                    File.WriteAllBytes(prefix+label+".png", read.EncodeToPNG());
                }
                void WritePatch(string label, int x, int y, int sw, int sh)
                {
                    var patch = new Texture2D(sw, sh, TextureFormat.RGB24, false);
                    try
                    {
                        patch.SetPixels(read.GetPixels(x, y, sw, sh));
                        File.WriteAllBytes(prefix+label+".png", patch.EncodeToPNG());
                    }
                    finally { Object.DestroyImmediate(patch); }
                }
                void WriteRank(string label)
                {
                    // Unscaled pixels around the nearest shoulder for lens comparisons.
                    const int sw = 600, sh = 332;
                    int x = Mathf.Clamp(Mathf.RoundToInt(inspect.x) - sw/2, 0, w-sw);
                    int y = Mathf.Clamp(Mathf.RoundToInt(inspect.y) - sh/2, 0, h-sh);
                    WritePatch(label+"-rank", x, y, sw, sh);
                }
                Shader.SetGlobalVector("_WTStudyAir", Vector4.zero);
                Render(0,0); Render(0,0);
                if (!portrait) Write("-clear");
                var axis = (focus-origin).normalized / scale;
                Shader.SetGlobalVector("_WTStudyAir",new Vector4(axis.x,axis.y,axis.z,-Vector3.Dot(axis,focus)));
                Render(0,0);
                if (!portrait) Write("-mist");
                var sharp = read.GetPixels32();

                const int samples = 48;
                var sum = new Vector3[w*h];
                var linear = new float[256];
                for(int j=0;j<256;j++) linear[j]=Mathf.GammaToLinearSpace(j/255f);
                for (int i=0;i<samples;i++)
                {
                    float angle = 2.39996323f * i;
                    float radius = distance * (portrait ? .0075f : wide ? .012f : .010f) * Mathf.Sqrt((i+.5f)/samples);
                    Render(radius*Mathf.Cos(angle),radius*Mathf.Sin(angle));
                    var pixels = read.GetRawTextureData<Color32>();
                    for(int k=0;k<sum.Length;k++)
                    {
                        var p=pixels[k];
                        sum[k].x+=linear[p.r]; sum[k].y+=linear[p.g]; sum[k].z+=linear[p.b];
                    }
                }
                var dst = read.GetRawTextureData<Color32>();
                if (!wide && !portrait)
                {
                    for (int k = 0; k < sum.Length; k++)
                    {
                        var p = sum[k] / samples;
                        dst[k] = new Color(p.x, p.y, p.z).gamma;
                    }
                    Write("-narrow");
                    WriteRank("-narrow");
                }
                // Keep a broad, tack-sharp band across both ranks. Blend to the
                // physical aperture in linear light only beyond the play area.
                for (int y = 0; y < h; y++)
                {
                    float vertical = Mathf.Abs((y + .5f) * 2f / h - 1f);
                    for (int x = 0; x < w; x++)
                    {
                        int k = y*w+x;
                        float horizontal = Mathf.Abs((x + .5f) * 2f / w - 1f);
                        float edge = Mathf.Max(vertical, horizontal * .77f);
                        if (portrait)
                        {
                            // Keep the whole formation and both verges at native sharpness.
                            float blur = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.57f, .96f, vertical));
                            var src = sharp[k];
                            var crisp = new Vector3(linear[src.r], linear[src.g], linear[src.b]);
                            var light = Vector3.Lerp(crisp, sum[k] / samples, blur);
                            light *= 1f - .075f * (horizontal*horizontal + vertical*vertical);
                            // Roll the brightest reflections off together to preserve metal colour.
                            const float knee = .26f;
                            float peak = Mathf.Max(light.x, Mathf.Max(light.y, light.z));
                            if (peak > knee)
                                light *= (knee + (peak-knee) / (1f + (peak-knee) / .64f)) / peak;
                            dst[k] = new Color(light.x+.003f, light.y+.003f, light.z+.003f).gamma;
                            continue;
                        }
                        if (edge <= .59f)
                        {
                            dst[k] = sharp[k];
                            continue;
                        }
                        float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.59f, .96f, edge));
                        var p = sum[k] / samples;
                        var s = sharp[k];
                        var pinhole = new Color(linear[s.r], linear[s.g], linear[s.b]);
                        dst[k] = Color.Lerp(pinhole, new Color(p.x, p.y, p.z), blend).gamma;
                    }
                }
                Write("-focus");
                // Native pixels from the right verge and the nearest boots.
                if (portrait && shot == Shot.March)
                {
                    WritePatch("-verge", w/2-176, 260, 1344, 768);
                    WritePatch("-boots", w/2-800, 520, 1312, 680);
                }
                if (!wide && !portrait)
                {
                    WriteRank("-focus");
                    // Optical close-up of the same simulation tick for surface inspection.
                    cam.fieldOfView = 22;
                    cam.ResetProjectionMatrix();
                    projection = cam.projectionMatrix;
                    Render(0,0);
                    Write("-detail");
                    if (Environment.GetEnvironmentVariable("WT_FOOT_AUDIT") == "1")
                    {
                        var frontRank = living.FirstOrDefault(v => v.Agent.Troop.Id == "kd_spearman" && v.Root.activeInHierarchy);
                        if (frontRank != null)
                        {
                            var target = frontRank.Root.transform.position + board.up * (.013f * scale);
                            WTCapture.Shot(Path.Combine(folder, "07-boots.png"),
                                target + board.TransformVector(new Vector3(.016f,.014f,.085f)),target,29,2560,1440);
                        }
                    }
                }
                Debug.Log($"[Miniature] {prefix} focus {distance:F3}, {samples} lens samples");
            }
            finally
            {
                foreach (var renderer in casters) if (renderer) renderer.shadowCastingMode = ShadowCastingMode.Off;
                if (sun)
                {
                    sun.shadows = previousShadows;
                    sun.intensity = previousIntensity;
                    sun.shadowStrength = previousStrength;
                    sun.transform.rotation = previousRotation;
                    sun.color = previousColor;
                }
                QualitySettings.lodBias = oldLodBias;
                if (pipeline)
                {
                    pipeline.renderScale = previousScale;
                    pipeline.shadowDistance = previousDistance;
                    pipeline.mainLightShadowmapResolution = previousResolution;
                    pipeline.shadowCascadeCount = previousCascades;
                }
                foreach (var r in signs) if (r) r.forceRenderingOff = false;
                foreach (var c in strips) if (c) c.enabled = true;
                Shader.SetGlobalVector("_WTStudyAir",oldAir);
                cam.targetTexture = null;
                RenderTexture.active = previous;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(read);
                Object.DestroyImmediate(go);
            }
        }
    }
}
