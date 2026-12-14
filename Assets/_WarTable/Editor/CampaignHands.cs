using System;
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
        static int frame = -1;
        static double deadline;
        static bool bad;

        static CampaignHands() { EditorApplication.update += Tick; }
        public static void Start()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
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
                    deadline = EditorApplication.timeSinceStartup + 270;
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
            int peak = 0;
            bool shot=false, close=false;
            while (g.Now==WarGame.Phase.Fight)
            {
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
                    CampaignArtAudit.Scene("fight");
                }
                if (!close && count>0 && g.Battle.Time>6)
                {
                    close=true;
                    var troop=g.view.Views.Values.Where(x=>x.Agent.Alive).OrderBy(x=>Vector3.Distance(g.board.position,x.Root.transform.position)).First();
                    var point=troop.Root.transform.position + Vector3.up*.02f;
                    WTCapture.Shot("Logs/Hands/06-contact.png",point + new Vector3(.064f,.068f,.135f),point,48);
                }
                yield return null;
            }
            Debug.Log($"[Hands] moved {moved.Count}/{orig.Count}, bones {changed.Count}/{bones.Count}, peak particles {peak}, clips {string.Join(",",motions)}");
            Check(motions.Any(m=>m!=null && (m=="Walk" || m=="Run" || m=="Tripo_run" || m=="Tripo_walk" || m=="Mixamo_ShieldRun")), "locomotion clips played");
            Check(g.view.Views.Values.Any(v=>v.Agent.Team==0 && moved.Contains(v.Agent.Id)), "friendly movement");
            Check(!g.Command.AnyPlayerCommand, "no manual order throughout battle");
            Check(peak>0 && moved.Count>0 && changed.Count>0 && motions.Count>3,"FX and character animation");
        }

        static IEnumerator Play()
        {
            yield return null;
            g = UnityEngine.Object.FindAnyObjectByType<WarGame>();
            if (CampaignStore.TestPath == null || !MRInput.Sim) throw new Exception("simulation not initialized");
            head = MRInput.SimEye = new GameObject("SimulatedHead").transform;
            head.SetPositionAndRotation(new Vector3(0,1.45f,0), Quaternion.LookRotation(Vector3.back));
            yield return Wait(3);
            var c = g.campaign;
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
            yield return Tap(buttons.First(t=>t.name=="Minus_"+id).position);
            Check(c.Map.muster.Sum(t=>t.n)==before-1, "remove 1 troop");
            yield return Tap(buttons.First(t=>t.name=="Plus_"+id).position);
            Check(c.Map.muster.Sum(t=>t.n)==before, "restore troop");
            var n = c.Run.Reachable().First();
            yield return Pinch(c.Map.transform.TransformPoint(CampaignMap.NodePos(n)));
            yield return Until(() => g.Now == WarGame.Phase.Deploy && c.Current == n, "choose first battle");
            head.LookAt(g.board.position);
            yield return Wait(.65f);
            Shot("04-deploy",g.board.position);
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
            if (won)
            {
                // A saved, intentionally undermanned deployment exercises the loss and retry path.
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
                c.TickClock(c.Remaining + .01f);
                yield return Until(()=>g.Now==WarGame.Phase.Fight,"deployment timeout auto-start");
                Check(g.Command.Observing, "retry scenario runs automatically");
                yield return Until(()=>g.Now==WarGame.Phase.Over,"defeat",190);
                yield return Wait(3);
                Shot("09-defeat",g.result.transform.position);
                var retry=g.result.items.First(x=>x.action==ResultBoard.Action.Again);
                Check(g.Battle.Winner==1 && retry.root.gameObject.activeInHierarchy,"retry available");
                yield return Pinch(retry.root.TransformPoint(retry.hit.center));
                yield return Until(()=>g.Now==WarGame.Phase.Deploy,"free retry");
                var saved=CampaignStore.Load();
                Check(saved.retries==1 && saved.battles==0 && saved.Total(saved.roster)==20 && saved.crystals==run.crystals && g.Battle.CountAlive(0)==1 && c.Remaining>55,"retry roster and clock");
            }
        }
    }
}
