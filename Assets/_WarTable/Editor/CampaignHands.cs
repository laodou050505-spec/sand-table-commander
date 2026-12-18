using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using WarTable.Campaign;
using WarTable.Game;
using WarTable.XR;

namespace WarTable.EditorTools
{
    // Batch-mode playthrough with synthetic head and hand poses. No player save writes.
    [InitializeOnLoad]
    public static class CampaignHands
    {
        const string Flag = "WarTable.CampaignHands";
        static readonly Stack<IEnumerator> steps = new();
        static WarGame g;
        static Transform head;
        static Dictionary<MeshFilter, Mesh> scatter;
        static int frame = -1;
        static double deadline;
        static bool bad;

        static CampaignHands() { EditorApplication.update += Tick; }
        public static void Start()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
            CheckCrowd();
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity");
            SessionState.SetBool(Flag, true);
            EditorApplication.EnterPlaymode();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            if (!Application.isBatchMode || !SessionState.GetBool(Flag, false)) return;
            CampaignStore.TestPath = System.IO.Path.GetFullPath("Logs/HandsCampaign.json");
            CampaignStore.Save(CampaignRules.NewRun(42));
            MRInput.Sim = true;
        }

        static void Tick()
        {
            if (!SessionState.GetBool(Flag, false) || !EditorApplication.isPlaying || !Application.isPlaying || frame == Time.frameCount) return;
            frame = Time.frameCount;
            try
            {
                if (steps.Count == 0)
                {
                    deadline = EditorApplication.timeSinceStartup + (MiniatureStudy.Enabled || MiniatureStudy.Roadside || InspectFeet ? 900 : 270);
                    steps.Push(Play());
                }
                if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException();
                while (steps.Count > 0)
                {
                    var step = steps.Peek();
                    if (!step.MoveNext()) { steps.Pop(); continue; }
                    if (step.Current is IEnumerator next) steps.Push(next);
                    else return;
                }
                End(!bad);
            }
            catch (Exception e) { Debug.LogException(e); End(false); }
        }
        static void End(bool ok)
        {
            Debug.Log("[Hands] " + (ok ? "PASS" : "FAIL"));
            SessionState.SetBool(Flag, false);
            EditorApplication.Exit(ok ? 0 : 1);
        }
        static void Check(bool ok, string what)
        {
            Debug.Log("[Hands] " + (ok ? "OK " : "FAIL ") + what);
            bad |= !ok;
        }
        static IEnumerator Wait(float sec)
        {
            float end = Time.time + sec;
            while (Time.time < end) yield return null;
        }
        static IEnumerator Until(Func<bool> test, string what, float limit = 7)
        {
            float end = Time.realtimeSinceStartup + limit;
            while (!test())
            {
                if (Time.realtimeSinceStartup > end) throw new Exception($"[Hands] {what} timed out, phase {g.Now}, {g.campaign.Now}, paused {g.Paused}");
                yield return null;
            }
            Check(true, what);
        }
        static IEnumerator Pinch(Vector3 p)
        {
            head.LookAt(p);
            var side = head.position + new Vector3(0.29f, -0.43f, 0);
            MRInput.SimHand(1, side, false);
            yield return Wait(.25f);
            MRInput.SimHand(1, side, true);
            yield return Wait(.14f);
            MRInput.SimHand(1, side, false);
            yield return Wait(.12f);
            MRInput.SimHide(1);
        }
        static IEnumerator Tap(Vector3 p)
        {
            var start = p + Vector3.up * .065f;
            MRInput.SimHand(1, start, false);
            yield return Wait(.25f);
            MRInput.SimGlide(1, start, p + Vector3.up * .001f, .2f, false, false);
            while (MRInput.SimBusy) yield return null;
            yield return Wait(.12f);
            MRInput.SimHand(1, start, false);
            yield return Wait(.15f);
            MRInput.SimHide(1);
            yield return Wait(.3f);
        }
        static void Shot(string name, Vector3 at, float fov=70)
        {
            WTCapture.Shot("Logs/Hands/"+name+".png", head.position, at, fov, 1440, 1000, new Color(.15f,.16f,.19f));
        }
        static void CheckSurface(string stage)
        {
            var grass = g.board.Find("Expedition scenery/Roadside grass");
            if (stage == "field")
            {
                Check(grass && grass.gameObject.activeInHierarchy &&
                      grass.GetComponent<MeshFilter>().sharedMesh.vertexCount > 0 &&
                      !grass.GetComponentInChildren<Collider>(), "field has decorative wild grass without colliders");
                var scenery = grass.parent.Cast<Transform>().Where(t => t.gameObject.activeInHierarchy).ToArray();
                Check(scenery.Count(t => t.name.StartsWith("Tree_")) >= 4 &&
                      scenery.Count(t => t.name.StartsWith("Bush_A")) >= 8, "field has groups of trees and shrubs");
                Check(scatter.Any(kv => kv.Key.sharedMesh != kv.Value && kv.Key.GetComponent<MeshRenderer>().enabled),
                    "field replaces baked tufts along road");
            }
            if (stage == "arena")
                Check((!grass || !grass.gameObject.activeInHierarchy) && scatter.All(kv => kv.Key.sharedMesh == kv.Value),
                    "arena restores original grass tiles");
            var stones = g.board.Find("Expedition scenery/Roadside stones");
            if (stage == "field")
                Check(stones && stones.gameObject.activeInHierarchy &&
                      stones.GetComponent<MeshFilter>().sharedMesh.vertexCount > 0 &&
                      !stones.GetComponentInChildren<Collider>(), "field has decorative stone mesh without colliders");
            if (stage == "arena") Check(!stones || !stones.gameObject.activeInHierarchy, "road stones cleared on arena return");
            var collider = g.view.terrainCollider;
            var full = collider.sharedMesh;
            var drawn = collider.GetComponent<MeshFilter>().sharedMesh;
            var props = new MaterialPropertyBlock();
            var renderer = collider.GetComponent<Renderer>();
            renderer.GetPropertyBlock(props);
            if (props.GetFloat("_ScanGround") > .5f)
            {
                // Scanned terrain also uses the tabletop cache, with fine detail sampled per eye.
                foreach (var key in new[] { "_GrassTex", "_GrassNorm", "_DryTex", "_DryNorm", "_DirtTex", "_DirtNorm" })
                {
                    var tex = props.GetTexture(key) as Texture2D;
                    Check(tex && tex.width == 8192 && tex.height == 8192 && tex.mipmapCount > 1 &&
                          tex.wrapModeU == TextureWrapMode.Repeat && tex.wrapModeV == TextureWrapMode.Repeat,
                          stage + " seamless 8K " + key);
                }
            }
            Check(drawn.name == full.name + " (table)" && drawn.GetIndexCount(0) < full.GetIndexCount(0),
                stage+" optimized mesh matches the current collider");
            var mat = renderer.sharedMaterial;
            Check(mat.IsKeywordEnabled("WT_SURFACE_TABLE") &&
                mat.GetTexture("_TableSurface") is RenderTexture rt && rt.IsCreated() && rt.useMipMap,
                stage+" surface is cached with mipmaps");
        }

        // Minimum body-centre distance, excluding casualties and separate levels.
        static double ClosestPair(Sim.Battle b, bool friendly)
        {
            double d2 = double.MaxValue;
            foreach (var a in b.Agents)
            {
                if (!a.Alive || a.Gone || a.Climbing || Sim.AgentOps.Mounted(a)) continue;
                foreach (var o in b.Agents)
                {
                    if (o.Id <= a.Id || !o.Alive || o.Gone || o.Climbing || Sim.AgentOps.Mounted(o) ||
                        Math.Abs(o.Y - a.Y) > 1.5 || (o.Team == a.Team) != friendly) continue;
                    double x = a.X - o.X, z = a.Z - o.Z;
                    d2 = Math.Min(d2, x*x + z*z);
                }
            }
            return Math.Sqrt(d2);
        }

        public static void CheckCrowd()
        {
            var b = new Sim.Battle(42) { ExpeditionChapter = 0, Deploying = true };
            for (int i = 0; i < 12; ++i) b.Spawn("kd_footman", 0, 0, 0);
            for (int i = 0; i < 32; ++i) b.Step(1.0/60);
            double gap = ClosestPair(b, true);
            if (Math.Abs(gap - 2 * Sim.Formation.InfantryRadius) > .02)
                throw new Exception("Unresolved coincident spawns " + gap);
            Debug.Log($"[Crowd] 12 coincident infantry, spacing {gap:F3}");

            var block = new Sim.BlockPlan { Troop = "kd_footman", Count = 8 };
            var original = Sim.Deploy.BlockSlots(block);
            if (Math.Abs(original[1].X - original[0].X - 1.7) > .001)
                throw new Exception("Non-expedition line spacing changed");
            block.MinWidth = Sim.Formation.ExpeditionWidth(Sim.WeaponsData.Troops[block.Troop]);
            foreach (string kind in new[] { "line", "shieldwall" })
            {
                var slots = Sim.Deploy.BlockSlots(block, kind: kind);
                if (slots[1].X - slots[0].X < 3.2 || slots[6].Z - slots[0].Z < 2.7)
                    throw new Exception("Footmen too close in " + kind);
            }
        }

        static bool InspectFeet => Environment.GetEnvironmentVariable("WT_FOOT_AUDIT") == "1";

        // Bake the animated skin independently of the runtime contact solver.
        // Report height in simulation yards relative to the rendered terrain collider.
        static void CheckFeet(string stage)
        {
            if (!InspectFeet) return;
            if (stage == "march")
            {
                var shadows = g.board.Find("Armies/BootContactShadows");
                Check(shadows && shadows.gameObject.activeInHierarchy && shadows.GetComponent<MeshRenderer>().enabled,
                    "marching infantry cast boot shadows");
                var contact = shadows.GetComponent<MeshFilter>().sharedMesh;
                var uv = contact.uv;
                Check(contact.vertexCount > 0 && uv.Length == contact.vertexCount &&
                      uv.Any(p => p.y > .9f) && uv.Any(p => p.y == 0),
                    "boot shadows have solid contact and a soft perimeter");
            }
            Physics.SyncTransforms();
            var mesh = new Mesh();
            var points = new List<Vector3>();
            var board = g.board;
            var log = new System.Text.StringBuilder();
            FigureView subject = null;
            float worst = float.PositiveInfinity;
            try
            {
                foreach (var v in g.view.Views.Values)
                {
                    if (!v.Agent.Alive || v.Agent.Gone || v.Agent.Climbing || Sim.AgentOps.Mounted(v.Agent) ||
                        !v.Root.activeInHierarchy || v.Agent.Action.Kind == "down") continue;
                    var body = v.Rig.rider.GetComponentsInChildren<SkinnedMeshRenderer>()
                        .Where(r => r.enabled && r.sharedMesh).OrderByDescending(r => r.sharedMesh.vertexCount).FirstOrDefault();
                    if (!body) continue;
                    body.BakeMesh(mesh);
                    mesh.GetVertices(points);
                    var toBoard = board.worldToLocalMatrix * Matrix4x4.TRS(body.transform.position, body.transform.rotation, Vector3.one);
                    var root = board.InverseTransformPoint(v.Root.transform.position);
                    float Height(Vector3 p)
                    {
                        var ray = new Ray(board.TransformPoint(p.x,.3f,p.z),-board.up);
                        if (!g.view.terrainCollider.Raycast(ray,out var hit,5f)) throw new Exception("Ground ray missed " + p);
                        return (p.y - board.InverseTransformPoint(hit.point).y) / BoardMap.Yard;
                    }
                    float lo = float.PositiveInfinity, hi = float.NegativeInfinity;

                    for (int i=0;i<points.Count;i++)
                    {
                        var p = toBoard.MultiplyPoint3x4(points[i]);
                        lo = Mathf.Min(lo,p.y);
                        points[i] = p;
                        hi = Mathf.Max(hi,p.y);
                    }
                    // On a slope the lowest world Y may belong to the free foot.
                    // Raycast the entire sole region against the real mesh collider.
                    float gap = float.PositiveInfinity;
                    foreach (var p in points)
                        if (p.y <= lo + .55f * BoardMap.Yard) gap = Mathf.Min(gap, Height(p));
                    var bones = body.bones;
                    float Foot(string suffix)
                    {
                        var t = bones.FirstOrDefault(b => b && b.name.EndsWith(suffix));
                        return t ? Height(board.InverseTransformPoint(t.position)) : -99;
                    }
                    log.AppendLine(FormattableString.Invariant($"{stage},{v.Root.name},{v.Rig.rider.Lower.Name},{v.Agent.Action.Kind},{Height(root):F4},{gap:F4},{(hi-lo)/BoardMap.Yard:F3},{Foot("LeftFoot"):F3},{Foot("RightFoot"):F3},{Foot("LeftToeBase"):F3},{Foot("RightToeBase"):F3}"));
                    if (v.Agent.Troop.Id == "kd_spearman" && gap < worst) { worst=gap; subject=v; }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
            if (stage=="deploy") File.WriteAllText("Logs/Hands/feet.csv","stage,unit,clip,action,root,sole,height,ankleL,ankleR,toeL,toeR"+Environment.NewLine);
            File.AppendAllText("Logs/Hands/feet.csv",log.ToString());
            if (subject != null && (stage=="deploy" || stage=="march" || stage=="fight"))
            {
                var target = subject.Root.transform.position + board.up * (.010f * board.lossyScale.x);
                WTCapture.Shot("Logs/Hands/feet-"+stage+".png", target + board.TransformVector(new Vector3(.026f,.019f,.076f)),target,32,1800,980);
            }
        }

        static IEnumerator Observe()
        {
            var motions = new HashSet<string>();
            var moved = new HashSet<int>();
            var systems = g.hitFx.GetComponentsInChildren<ParticleSystem>(true);
            var bones = new Dictionary<Transform,Quaternion>();
            var changed = new HashSet<Transform>();
            foreach (var v in g.view.Views.Values)
                foreach (var sk in v.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    foreach (var t in sk.bones) if(t) bones[t]=t.localRotation;
            var orig = g.view.Views.Values.ToDictionary(v=>v.Agent.Id,v=>v.Root.transform.position);
            double allies = double.MaxValue, opponents = double.MaxValue;
            int peak = 0;
            bool shot=false, close=false, impact=false;
            var glints = systems.FirstOrDefault(x=>x.name == "HitSparkStreaks");
            var sample = new ParticleSystem.Particle[32];
            double nextFeet = 1;
            while (g.Now==WarGame.Phase.Fight)
            {
                if (InspectFeet && g.Battle.Time >= nextFeet)
                {
                    CheckFeet(nextFeet == 3 ? "march" : "t" + nextFeet);
                    nextFeet++;
                }
                allies = Math.Min(allies, ClosestPair(g.Battle, true));
                opponents = Math.Min(opponents, ClosestPair(g.Battle, false));
                foreach(var v in g.view.Views.Values)
                {
                    var a = v.Rig.rider;
                    motions.Add(a.Lower?.Name); motions.Add(a.Upper?.Name);
                    if(Vector3.Distance(orig[v.Agent.Id],v.Root.transform.position)>.008f) moved.Add(v.Agent.Id);
                }
                foreach(var pair in bones)
                    if(pair.Key && Quaternion.Angle(pair.Key.localRotation,pair.Value)>3) changed.Add(pair.Key);
                int count=systems.Where(x=>x).Sum(x=>x.particleCount);
                peak=Math.Max(peak,count);
                if (!shot && g.Battle.Time>4)
                {
                    shot=true; Shot("05-fight",g.board.position);
                    MiniatureStudy.RoadPortrait(g);
                    CampaignArtAudit.Scene("fight");
                }
                if (!impact && glints && glints.particleCount > 0 && g.Battle.Time > 5)
                {
                    int n = glints.GetParticles(sample);
                    for (int i = 0; i < n; ++i)
                    {
                        float age = sample[i].startLifetime - sample[i].remainingLifetime;
                        if (age < .04f || age > .090f) continue;
                        var p = sample[i].position;
                        WTCapture.Shot("Logs/Hands/06-impact.png",p + new Vector3(.042f,.166f,.112f),p,44);
                        impact = true;
                        break;
                    }
                }
                if (!close && count>0 && g.Battle.Time>6)
                {
                    close=true;
                    var troop=g.view.Views.Values.Where(x=>x.Agent.Alive).OrderBy(x=>Vector3.Distance(g.board.position,x.Root.transform.position)).First();
                    var point=troop.Root.transform.position + Vector3.up*.02f;
                    WTCapture.Shot("Logs/Hands/06-contact.png",point + new Vector3(.064f,.068f,.135f),point,48);
                    CheckFeet("fight");
                    MiniatureStudy.Capture(g,point - Vector3.up*.01f, false);
                }
                yield return null;
            }
            Debug.Log($"[Crowd] minimum sampled infantry spacing allies={allies:F3}, opponents={opponents:F3}");
            Check(allies > 2.20 && opponents > .88 && opponents < 1.8, "infantry spacing and contact");
            Debug.Log($"[Hands] moved {moved.Count}/{orig.Count}, bones {changed.Count}/{bones.Count}, peak particles {peak}, clips {string.Join(",",motions)}");
            Check(motions.Any(m=>m!=null && (m=="Walk" || m=="Run" || m=="Tripo_run" || m=="Tripo_walk" || m=="Mixamo_ShieldRun")), "locomotion clips played");
            Check(g.view.Views.Values.Any(v=>v.Agent.Team==0 && moved.Contains(v.Agent.Id)), "friendly movement");
            Check(!g.Command.AnyPlayerCommand, "no manual order throughout battle");
            Check(peak>0 && moved.Count>0 && changed.Count>0 && motions.Count>3,"FX and character animation");
        }

        static IEnumerator Play() => CampaignSmoke.AutoCampaign(PlayBody());   // 教学关固定手动，本测试验自动流程

        static IEnumerator PlayBody()
        {
            yield return null;
            g = UnityEngine.Object.FindAnyObjectByType<WarGame>();
            if (CampaignStore.TestPath == null || !MRInput.Sim) throw new Exception("simulation not initialized");
            head = MRInput.SimEye = new GameObject("SimulatedHead").transform;
            head.SetPositionAndRotation(new Vector3(0,1.45f,0), Quaternion.LookRotation(Vector3.back));
            yield return Wait(3);
            var c = g.campaign;
            scatter = g.board.Find("Scatter").GetComponentsInChildren<MeshFilter>(true)
                .ToDictionary(filter => filter, filter => filter.sharedMesh);
            Shot("01-menu",g.menu.transform.position);
            var begin = g.menu.items.First(x => x.action == MenuCover.Action.Begin);
            yield return Pinch(begin.root.TransformPoint(begin.hit.center));
            yield return Until(() => g.SetupPending && !g.menu.gameObject.activeInHierarchy, "title to table");
            yield return Wait(1.25f);
            Check(Mathf.Abs(g.tray.Pose.scale - TrayRules.FirstScale) < 0.001f &&
                Mathf.Abs(g.board.lossyScale.x - BoardMap.BoardScale * TrayRules.FirstScale) < 0.001f,
                "initial tabletop scale");
            Check(c.Map && !c.Map.Live && c.Map.gameObject.activeInHierarchy,"preview before ready");
            Shot("02-place",g.board.position);
            yield return Tap(g.deck.MainTop);
            yield return Until(() => g.Now == WarGame.Phase.Camp && c.Map.Live, "ready to map");
            yield return Wait(.5f);
            Shot("03-map",g.board.position);
            CampaignArtAudit.Scene("map");
            var buttons = c.Map.GetComponentsInChildren<Transform>();
            string id = c.Map.muster.First().id;
            int before = c.Map.muster.Sum(t=>t.n);
            yield return Pinch(buttons.First(t=>t.name=="Minus_"+id).position);   // 编成表立起来浮在远侧上方：用指向捏合
            Check(c.Map.muster.Sum(t=>t.n)==before-1, "remove 1 troop");
            yield return Pinch(g.pause.HudButton.position);
            Check(g.Paused && g.pause.Open && !c.Map.Moving, "HUD pause captures map input");
            Shot("03-pause",g.pause.panel.position, 55);
            Vector3 Option(PauseMenu.Action action)
            {
                var item = g.pause.items.First(x => x.action == action);
                return item.root.TransformPoint(item.hit.center);
            }
            yield return Pinch(Option(PauseMenu.Action.Quit));
            Check(g.Paused && g.pause.ConfirmingQuit, "quit requires confirmation");
            Shot("03-confirm",g.pause.panel.position,55);
            yield return Pinch(Option(PauseMenu.Action.Resume));
            Check(g.Paused && !g.pause.ConfirmingQuit, "cancel quit stays paused");
            yield return Pinch(Option(PauseMenu.Action.Camp));
            yield return Until(() => g.Now == WarGame.Phase.Cover && !g.Paused, "exit to main menu");
            Check(CampaignStore.Load().selected.Sum(t => t.n) == before-1, "save exact roster");
            yield return Wait(3);
            yield return Pinch(begin.root.TransformPoint(begin.hit.center));
            yield return Until(() => g.Now == WarGame.Phase.Camp && c.Map.Live, "resume map");
            yield return Wait(.5f);
            Check(c.Map.muster.Sum(t=>t.n)==before-1, "resume exact roster");
            buttons = c.Map.GetComponentsInChildren<Transform>();
            yield return Pinch(buttons.First(t=>t.name=="Plus_"+id).position);
            Check(c.Map.muster.Sum(t=>t.n)==before, "restore troop");
            yield return Pinch(buttons.First(t => t.name == "Academy").position);
            yield return Wait(.6f);
            Check(c.Now == CampaignDirector.State.Academy && c.Cards.Count == 3, "academy opens");
            Shot("03-academy",c.Cards.transform.Find("Card1").position);
            yield return Pinch(c.Cards.transform.Find("Card1").position);
            yield return Wait(1.3f);
            Check(c.Cards.Count == 2, "unlocked difficulties only");
            yield return Pinch(c.Cards.transform.Find("Card0").position);
            yield return Wait(1.3f);
            Check(c.Cards.Count == 2 && c.Run.seed == 42, "new campaign requires confirmation");
            yield return Pinch(c.Cards.transform.Find("Card0").position);
            yield return Until(() => c.Now == CampaignDirector.State.Map && c.Map.Live && c.Run.seed == 42, "cancel restart keeps run");
            var n = c.Run.Reachable().First();
            // Oblique view: the cloth sits above the paper and projects past the circle.
            var paper = c.Map.transform;
            var flagMesh = paper.Find("Nodes/Node" + n.id).GetComponentsInChildren<MeshRenderer>().First(r => r.name == "Flag");
            var originalRotation = paper.localRotation;
            var originalScale = paper.localScale;
            paper.localRotation *= Quaternion.Euler(0, 18, 0);
            paper.localScale *= .82f;
            head.LookAt(flagMesh.bounds.center);
            yield return Wait(.18f);
            Check(c.Map.HoverNode == n && c.Map.PointerHitWorld.HasValue &&
                paper.InverseTransformPoint(c.Map.PointerHitWorld.Value).y > .025f, "flag above rotated scaled map");
            paper.localRotation = originalRotation;
            paper.localScale = originalScale;
            // Aim off-centre with the left hand while looking elsewhere, then drift during the pinch.
            var spot = c.Map.transform.TransformPoint(CampaignMap.NodePos(n) + Vector3.right * .034f);
            head.LookAt(g.board.position);
            var finger = Vector3.Lerp(head.position, spot, .43f);
            MRInput.SimHand(0, finger, false);
            yield return Wait(.22f);
            Check(c.Map.HoverNode == n && c.Map.PointerHand == 0, "left hand wins over competing gaze");
            Check(c.Map.PointerHitWorld.HasValue && Vector3.Distance(spot, c.Map.PointerHitWorld.Value) < .002f,
                "pointer stays at ring edge without centre snapping");
            MRInput.SimHand(0, finger + Vector3.right * .045f, true);
            yield return Wait(.13f);
            MRInput.SimHide(0);
            yield return Until(() => g.Now == WarGame.Phase.Deploy && c.Current == n, "choose first battle");
            head.LookAt(g.board.position);
            yield return Wait(.65f);
            Check(g.tray.sun.GetComponent<Light>().shadows == LightShadows.None, "no live sun cascades");
            Check(Shader.GetGlobalFloat("_WTBoardLightOn") > .5f &&
                Shader.GetGlobalTexture("_WTBoardLight") == Resources.Load<Texture2D>("BoardLight_Field"), "campaign field bake");
            Shot("04-deploy",g.board.position);
            var footmen = g.Battle.Agents.Where(a => a.Team == 0 && a.Troop.Id == "kd_footman").ToArray();
            var row = footmen.Where(a => Math.Abs(a.Z - footmen.Min(p => p.Z)) < .2).OrderBy(a => a.X).ToArray();
            Check(row.Length == 6 && row.Skip(1).Select((a,i) => a.X - row[i].X).Min() > 3.2,
                "front rank keeps shoulder clearance while holding");
            CheckSurface("field");
            var fieldProps = new MaterialPropertyBlock();
            g.view.terrainCollider.GetComponent<Renderer>().GetPropertyBlock(fieldProps);
            var track = fieldProps.GetTexture("_TrackColor") as Texture2D;
            var relief = fieldProps.GetTexture("_TrackSurface") as Texture2D;
            Check(fieldProps.GetFloat("_ScanGround") > .5f && track && relief &&
                track.height >= 4096 && track.height == 8 * track.width &&
                track.width == relief.width && track.height == relief.height &&
                track.wrapMode == TextureWrapMode.Clamp && track.mipmapCount > 1 &&
                fieldProps.GetTexture("_GrassTex") && fieldProps.GetTexture("_DirtNorm"),
                "continuous field road, packed surface and filtered close detail");
            // Fixed framing, independent of where the moving troops first meet.
            var lane = g.board.TransformPoint(g.view.Ground(0, -8).pos);
            WTCapture.Shot("Logs/Hands/04-ground.png", lane + g.board.rotation *
                new Vector3(.045f, .214f, -.22f), lane, 45);
            CheckFeet("deploy");
            MiniatureStudy.Capture(g,lane + Vector3.up*.01f, true);
            CampaignArtAudit.Scene("deploy");
            yield return Tap(g.deck.MainTop);
            Check(g.Now == WarGame.Phase.Fight,"first tap accepted");
            yield return Until(() => g.Now == WarGame.Phase.Fight, "start battle");
            Check(g.Command.Observing && !g.deck.orderLive && !g.deck.nudgeOrders, "auto battle without order controls");
            Check(g.Brain.OrdersMap[0].Values.All(o=>o.Order==Sim.Orders.Auto), "all squads autonomous");
            Check(!g.Command.AnyPlayerCommand && g.Command.Selected.Count==0, "no input required");
            yield return Observe();
            yield return Until(()=>g.Now==WarGame.Phase.Over,"battle finished",195);
            yield return Wait(3.5f);
            Shot("07-result",g.result.transform.position);
            bool won = g.Battle.Winner==0;
            Debug.Log($"[Hands] win={won} time={g.Battle.Time:F1} remaining={c.Remaining:F1}");
            Check(g.result.items.First(x=>x.action==ResultBoard.Action.Again).root.gameObject.activeInHierarchy != won,"retry only on defeat");
            var camp = g.result.items.First(x=>x.action==ResultBoard.Action.Camp);
            yield return Pinch(camp.root.TransformPoint(camp.hit.center));
            yield return Until(()=>g.Now==WarGame.Phase.Camp,"return to map");
            if (won)
            {
                yield return Wait(1);
                Shot("08-rewards",c.Cards.transform.Find("Card1").position);
                Check(c.Cards.Count==3,"three choices");
                yield return Pinch(c.Cards.transform.Find("Card0").position);
                yield return Until(()=>c.Now==CampaignDirector.State.Map && c.Map.Live && !c.Cards.Showing,"reward closes");
                Check(CampaignStore.Load().wins==1 && CampaignStore.Load().choices.Count==0,"saved reward");
                yield return Wait(.5f);
                var next = c.Run.Reachable().First();
                yield return Pinch(c.Map.transform.TransformPoint(CampaignMap.NodePos(next)));
                yield return Until(()=>c.Current==next,"next node "+next.kind);
            }
            Check(CampaignArtAudit.Assets(), "art references and clip bindings");
            // Always verify the no-input path, regardless of the first match's outcome.
            {
                g.ShowCover();
                yield return null;
                var run=CampaignRules.NewRun(42);
                run.pending="battle"; run.battleNode=run.Reachable().First().id;
                run.lastMuster=new List<TroopCount>{new("kd_footman",1)};
                CampaignStore.Save(run);
                head.rotation = Quaternion.LookRotation(Vector3.back);
                yield return Wait(2.5f);
                yield return Pinch(begin.root.TransformPoint(begin.hit.center));
                yield return Until(()=>g.Now==WarGame.Phase.Deploy,"resume saved battle");
                yield return Wait(1.4f);
                g.Paused = true;
                float remaining = g.DeployRemaining;
                yield return Wait(.5f);
                Check(remaining > 0 && g.DeployRemaining == remaining, "pause freezes deployment");
                g.Paused = false;
                yield return Wait(.4f);
                var flag = g.Command.Flags().First(x=>x.team==0);
                Check(g.signs.OwnTile(flag.group, out var tile, out _), "blue flag available");
                head.LookAt(tile);
                MRInput.SimHand(1,tile,false);
                yield return Wait(.25f);
                MRInput.SimHand(1,tile,true);
                yield return Wait(.4f);
                Check(g.Command.Pinch.Drawing && g.DeployRemaining == WarGame.AutoStartDelay,"holding a flag defers auto-start");
                MRInput.SimHand(1,tile,false);
                yield return Wait(.25f);
                MRInput.SimHide(1);
                yield return Until(()=>g.Now==WarGame.Phase.Fight,"deployment timeout auto-start",12);
                Check(g.Command.Observing, "retry scenario runs automatically");
                yield return Until(()=>g.Now==WarGame.Phase.Over,"defeat",190);
                yield return Wait(3);
                Shot("09-defeat",g.result.transform.position);
                var retry=g.result.items.First(x=>x.action==ResultBoard.Action.Again);
                Check(g.Battle.Winner==1 && retry.root.gameObject.activeInHierarchy,"retry available");
                yield return Pinch(retry.root.TransformPoint(retry.hit.center));
                yield return Until(()=>g.Now==WarGame.Phase.Deploy,"free retry");
                var saved=CampaignStore.Load();
                Check(saved.retries==1 && saved.battles==0 && saved.Total(saved.roster)==20 && saved.crystals==run.crystals && g.Battle.CountAlive(0)==1 && g.DeployRemaining>WarGame.AutoStartDelay-1,"retry roster and clock");
            }
            g.ShowCover();
            yield return null;
            g.Begin();
            yield return Until(()=>g.Now==WarGame.Phase.Fight, "demo auto-start without the drum", 12);
            yield return Until(()=>g.view.Views.Values.Count(v=>v.Agent.IsLaneMinion)==8, "both lanes rendered for both teams");
            Check(g.Command.Observing && !g.Command.AnyPlayerCommand && g.Brain.AutoMacroTeam0, "demo plays without input");
            yield return Wait(1.5f);
            Check(Shader.GetGlobalFloat("_WTBoardLightOn") > .5f &&
                Shader.GetGlobalTexture("_WTBoardLight") == g.board.GetComponent<BoardLightMap>().map, "arena bake restored");
            Shot("10-auto-waves",g.board.position);
            CheckSurface("arena");
        }
    }
}
