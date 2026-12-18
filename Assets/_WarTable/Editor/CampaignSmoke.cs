using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using WarTable.Campaign;
using WarTable.Game;

namespace WarTable.EditorTools
{
    // Unity -batchmode -projectPath . -executeMethod WarTable.EditorTools.CampaignSmoke.Start
    // This test uses an isolated save and exits the editor itself.
    [InitializeOnLoad]
    public static class CampaignSmoke
    {
        const string Flag = "WarTable.CampaignSmoke";
        static IEnumerator steps;
        static double timeout;
        static CampaignSmoke() { EditorApplication.update += Tick; }

        public static void Start()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity");
            SessionState.SetBool(Flag, true);
            EditorApplication.EnterPlaymode();
        }

        static void Tick()
        {
            if (!SessionState.GetBool(Flag, false) || !EditorApplication.isPlaying || !Application.isPlaying) return;
            try
            {
                if (steps == null)
                {
                    timeout = EditorApplication.timeSinceStartup + 115;
                    steps = Exercise();
                }
                if (EditorApplication.timeSinceStartup > timeout) throw new TimeoutException("Campaign smoke timed out");
                if (steps.MoveNext()) return;
                Debug.Log("[CampaignSmoke] PASS");
                SessionState.SetBool(Flag, false);
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                SessionState.SetBool(Flag, false);
                EditorApplication.Exit(1);
            }
        }

        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            Debug.Log("[CampaignSmoke] " + name);
        }

        static void CheckFigureSizes(WarGame game, float troopScale, float bossScale)
        {
            var views = game.view.Views;
            foreach (var v in views.Values)
            {
                var a = v.Agent;
                bool boss = a == game.Battle.Boss;
                float role = boss ? (game.Battle.ExpeditionChapter == 1 ? 1.65f : 2.35f) : a.SquadLeader ? 1.12f : 1f;
                float expected = (float)a.Troop.ViewScale * role * (boss ? bossScale : troopScale);
                if ((v.Root.transform.localScale - Vector3.one * expected).sqrMagnitude > 1e-8f)
                    throw new Exception($"Unexpected scale for {v.Root.name}: {v.Root.transform.localScale}, expected {expected}");
            }
            Check(views.Count > 0 && (game.Battle.Boss == null || views.ContainsKey(game.Battle.Boss.Id)),
                $"figure sizes for {views.Count} units at {troopScale:F2}x");
        }

        static IEnumerator Exercise() => AutoCampaign(ExerciseBody());

        /// <summary>12-15 起第 1 章前 5 层是肉鸽教学（固定手动、不自动开战）。本测试验的是自动流程：
        /// 测试期间把教学记为已学完、指挥方式设为自动，结束（含失败）后恢复本机原值。</summary>
        internal static IEnumerator AutoCampaign(IEnumerator body)
        {
            bool done = Tutorial.CampaignDone, manual = Settings.ManualCombat;
            Tutorial.CampaignDone = true; Settings.ManualCombat = false;
            try { while (body.MoveNext()) yield return body.Current; }
            finally { Tutorial.CampaignDone = done; Settings.ManualCombat = manual; }
        }

        static IEnumerator ExerciseBody()
        {
            CampaignStore.TestPath = Path.GetFullPath("Logs/SmokeCampaign.json");
            CampaignStore.Clear();
            CampaignStore.Save(CampaignRules.NewRun(42));
            yield return null;
            var game = UnityEngine.Object.FindAnyObjectByType<WarGame>();
            while (!game || game.Now != WarGame.Phase.Cover || !game.campaign) yield return null;
            WarTable.XR.MRInput.Sim = false;
            game.menu.FireAction(MenuCover.Action.Begin);
            var c = game.campaign;
            while (game.Now == WarGame.Phase.Place) yield return null;
            Check(game.Now == WarGame.Phase.Camp && c.Map.Live && CampaignArt.Ready, "campaign map");
            yield return null;
            var lensStudy = Environment.GetEnvironmentVariable("WT_LENS_STUDY");
            if (!string.IsNullOrEmpty(lensStudy))
            {
                c.TestNode(9, NodeKind.Siege);
                yield return null;
                game.StartFight();
                while (game.Now == WarGame.Phase.Fight && game.Battle.Time < 1.05) yield return null;
                DesktopStudy.Capture(game, lensStudy);
                yield break;
            }
            var grassStudy = Environment.GetEnvironmentVariable("WT_GRASS_STUDY");
            if (!string.IsNullOrEmpty(grassStudy))
            {
                c.TestNode(9, NodeKind.Siege);
                yield return null;
                Check(game.Battle.Siege, "grass study in siege");
                GrassMotionStudy.Capture(game, grassStudy);
                yield break;
            }
            WTCapture.Seat("Logs/ExpeditionMap.png", 55);
            c.Map.PickReachable(0);
            while (game.Now == WarGame.Phase.Camp) yield return null;
            Check(game.Now == WarGame.Phase.Deploy && game.Battle.Moba == null && !game.view.mobaView.gameObject.activeInHierarchy, "deploy without RTS");
            yield return null;
            CheckFigureSizes(game, 1.90f, 2.45f);
            WTCapture.Seat("Logs/ExpeditionField.png", 55);
            float deadline = Time.realtimeSinceStartup + WarGame.AutoStartDelay + 5;
            while (game.Now == WarGame.Phase.Deploy && Time.realtimeSinceStartup < deadline) yield return null;
            Check(game.Now == WarGame.Phase.Fight && c.Remaining > 178, "auto fight");
            int seed = c.Current.seed;
            game.ShowCover();
            yield return null;
            game.menu.FireAction(MenuCover.Action.Begin);
            while (game.Now == WarGame.Phase.Place) yield return null;
            Check(game.Now == WarGame.Phase.Deploy && c.Current.seed == seed && c.Run.battles == 0 && c.Run.formation.Count > 0, "resume deployment");
            game.StartFight();
            c.TickClock(181);
            while (game.Now == WarGame.Phase.Fight) yield return null;
            Check(game.Now == WarGame.Phase.Over && game.Battle.Winner == 0 && CampaignStore.Load().choices.Count == 3, "timeout and pending reward");
            game.result.PickForTest(ResultBoard.Action.Camp);
            Check(c.Cards.Count == 3, "victory cards");
            game.ShowCover();
            yield return null;
            game.menu.FireAction(MenuCover.Action.Begin);
            while (game.Now == WarGame.Phase.Place) yield return null;
            Check(c.Cards.Count == 3 && c.Run.wins == 1, "restore pending cards");
            c.Cards.PickIndex(0);
            while (c.Now != CampaignDirector.State.Map) yield return null;
            Check(CampaignStore.Load().choices.Count == 0 && c.Run.wins == 1, "claim once");
            c.TestSupply();
            c.Cards.PickIndex(2);
            double until = EditorApplication.timeSinceStartup + 2;
            while (EditorApplication.timeSinceStartup < until) yield return null;
            Check(c.Cards.Count == 4, "training");
            WTCapture.Seat("Logs/ExpeditionTraining.png", 55);
            // 12-15 军需处：补兵补到统率上限；皮肤页翻得开（金额无限，不接充值）
            // 先扣 3 个兵再进军需处（卡面在打开时算缺额，满编时「补满统率」压暗）
            var most = c.Run.roster.OrderByDescending(t => t.n).First();
            c.Run.Add(c.Run.roster, most.id, -Mathf.Min(3, most.n));
            c.TestSupply();
            c.Cards.PickIndex(4);
            until = EditorApplication.timeSinceStartup + 2;
            while (EditorApplication.timeSinceStartup < until) yield return null;
            Check(c.Cards.Count == 4 && Replenish.Missing(c.Run) > 0, "quartermaster");
            WTCapture.Seat("Logs/ExpeditionShop.png", 55);
            c.Cards.PickIndex(0);
            until = EditorApplication.timeSinceStartup + 2;
            while (EditorApplication.timeSinceStartup < until) yield return null;
            Check(c.Run.Total(c.Run.roster) == c.Run.cap && c.Cards.Count == 4, "replenish");
            c.Cards.PickIndex(1);
            until = EditorApplication.timeSinceStartup + 2;
            while (EditorApplication.timeSinceStartup < until) yield return null;
            Check(c.Cards.Count == 6, "skins page");
            WTCapture.Seat("Logs/ExpeditionSkins.png", 55);
            // 皮肤和定制页退回军需处，军需处再退回补给站，最后确认能出发。
            c.Cards.PickIndex(c.Cards.Count - 1);
            while (c.Cards.Count != 4) yield return null;
            c.Cards.PickIndex(2);
            while (c.Cards.Count != 6) yield return null;
            c.Cards.PickIndex(c.Cards.Count - 1);
            while (c.Cards.Count != 4) yield return null;
            c.Cards.PickIndex(3);
            until = EditorApplication.timeSinceStartup + 4;
            while (c.Cards.Count != 6 && EditorApplication.timeSinceStartup < until) yield return null;
            Check(c.Cards.Count == 6, "quartermaster back to supply");
            c.Cards.PickIndex(5);
            while (c.Now != CampaignDirector.State.Map) yield return null;
            Check(c.Map.Live, "depart after shopping");
            game.ShowCover();
            yield return null;
            var stop = CampaignRules.NewRun(17, 40);
            stop.crystals = 40;
            CampaignStore.Save(stop);
            game.menu.FireAction(MenuCover.Action.Begin);
            while (game.Now == WarGame.Phase.Place) yield return null;
            c.TestNode(5, NodeKind.Supply);
            c.Cards.PickIndex(1);
            // 补给站加了「补兵 · 皮肤」后也是 6 张，和招募页同数：按时间等翻页完成，不按张数
            until = EditorApplication.timeSinceStartup + 2;
            while (EditorApplication.timeSinceStartup < until) yield return null;
            c.Cards.PickIndex(0);
            c.Cards.PickIndex(0);
            var afterBuy = CampaignStore.Load();
            Check(c.Cards.Count == 6 && afterBuy.pending == "supply" && afterBuy.Get(afterBuy.roster, "kd_footman") == 10 &&
                afterBuy.crystals == 32, $"repeat recruit in place (cards {c.Cards.Count}, pending {afterBuy.pending}, footman {afterBuy.Get(afterBuy.roster, "kd_footman")}, crystals {afterBuy.crystals})");
            game.ShowCover();
            yield return null;
            game.menu.FireAction(MenuCover.Action.Begin);
            while (game.Now == WarGame.Phase.Place) yield return null;
            Check(c.Now == CampaignDirector.State.Supply && c.Cards.Count == 6 && c.Run.crystals == 32, "restore shopping");   // 补给站 6 张：…… / 补兵 · 皮肤 / 出发
            c.Cards.PickIndex(5);
            while (c.Now != CampaignDirector.State.Map) yield return null;
            c.TestNode(10, NodeKind.Armory);
            var relicIds = c.Run.choices.Select(r => r.relic).ToArray();
            Check(c.Cards.Count == 3 && relicIds.Distinct().Count() == 3, "armory offers");
            game.ShowCover();
            yield return null;
            game.menu.FireAction(MenuCover.Action.Begin);
            while (game.Now == WarGame.Phase.Place) yield return null;
            Check(c.Cards.Count == 3 && !c.Map.Live && c.Run.choices.Select(r => r.relic).SequenceEqual(relicIds), "armory choices survive exit");
            float showCards = Time.time + 1;
            while (Time.time < showCards) yield return null;
            WTCapture.Seat("Logs/ExpeditionArmory.png", 55);
            c.Cards.PickIndex(1);
            c.Cards.PickIndex(2);
            while (c.Now != CampaignDirector.State.Map) yield return null;
            var claimed = CampaignStore.Load();
            Check(claimed.relics.SequenceEqual(new[] { relicIds[1] }) && claimed.choices.Count == 0 && claimed.crystals == 32, "armory claim once");
            game.ShowCover();
            yield return null;
            CampaignStore.Save(CampaignRules.NewRun(42));
            game.menu.FireAction(MenuCover.Action.Begin);
            while (game.Now == WarGame.Phase.Place) yield return null;
            c.TestNode(6, NodeKind.Outpost);
            yield return null;
            WTCapture.Seat("Logs/ExpeditionOutpost.png", 55);
            game.ShowCover();
            yield return null;
            CampaignStore.Save(CampaignRules.NewRun(42));
            game.menu.FireAction(MenuCover.Action.Begin);
            while (game.Now == WarGame.Phase.Place) yield return null;
            c.TestNode(9, NodeKind.Siege);
            yield return null;
            Check(Shader.GetGlobalFloat("_WTBoardLightOn") > .5f &&
                Shader.GetGlobalTexture("_WTBoardLight") == Resources.Load<Texture2D>("BoardLight_Siege"), "siege bake");
            WTCapture.Seat("Logs/ExpeditionSiege.png", 55);
            Check(game.Battle.Siege && game.view.gateView.gameObject.activeInHierarchy, "siege view");
            CheckFigureSizes(game, 1.90f, 2.45f);
            game.ShowCover();
            yield return null;
            for (int chapter = 0; chapter < 3; chapter++)
            {
                var run = CampaignRules.NewRun(42);
                run.chapter = chapter;
                run.nodes = MapGen.Generate(run.seed, chapter);
                CampaignStore.Save(run);
                game.menu.FireAction(MenuCover.Action.Begin);
                while (game.Now == WarGame.Phase.Place) yield return null;
                c.TestNode(11, NodeKind.Boss);
                game.StartFight();
                yield return null;
                var target = game.Battle.Boss;
                Check(target != null && game.Battle.Siege == (chapter == 1), "boss " + (chapter + 1));
                CheckFigureSizes(game, 1.90f, 2.45f);
                game.Battle.BossPulse = game.Battle.Time + 2.6;
                double windup = EditorApplication.timeSinceStartup + 1.25;
                while (EditorApplication.timeSinceStartup < windup) yield return null;
                WTCapture.Seat($"Logs/ExpeditionChapter{chapter + 1}.png", 55);
                var pos = game.view.Views[target.Id].Root.transform.position;
                WTCapture.Shot($"Logs/ExpeditionBoss{chapter + 1}.png", pos + new Vector3(0.11f, 0.23f, 0.48f), pos + Vector3.up * 0.04f, 43);
                game.ShowCover();
                yield return null;
            }
            game.menu.FireAction(MenuCover.Action.Moba);
            while (game.Now == WarGame.Phase.Place) yield return null;
            Check(!game.CampaignMode && game.Battle.Moba != null && game.view.mobaView.gameObject.activeInHierarchy && !game.view.gateView.gameObject.activeInHierarchy, "demo isolation");
            CheckFigureSizes(game, 2.45f, 2.45f);
            if (Settings.Era == 0 && BoardLook.Grim)
            {
                var roads = game.board.Find("Arena roads");
                Check(roads && roads.gameObject.activeInHierarchy && !roads.GetComponentInChildren<Collider>() &&
                      roads.GetComponentsInChildren<MeshFilter>().Count(f => f.sharedMesh.vertexCount > 0) == 2,
                      "arena grass and stones without collision");
                var terrain = game.view.terrainCollider;
                var display = terrain.GetComponent<MeshFilter>().sharedMesh;
                Check(terrain.sharedMesh == game.view.GetComponent<CampaignScenery>().arena &&
                      display != terrain.sharedMesh && display.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0),
                      "arena road UVs use render mesh only");
                game.ShowCover();
                yield return null;
                Check(!roads.gameObject.activeInHierarchy, "arena details hidden on exit");
                game.menu.FireAction(MenuCover.Action.Skirmish);
                while (game.Now == WarGame.Phase.Place) yield return null;
                Check(game.SkirmishMode && roads.gameObject.activeInHierarchy &&
                      game.board.Find("Arena roads") == roads && game.Battle.Moba == null,
                      "skirmish reuses arena roads without towers");
            }
            CampaignStore.Clear();
        }
    }
}
