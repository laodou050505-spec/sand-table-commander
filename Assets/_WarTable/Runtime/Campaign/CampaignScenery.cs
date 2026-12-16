using System.Collections.Generic;
using UnityEngine;
using WarTable.Game;
using WarTable.Sim;

namespace WarTable.Campaign
{
    // The same objects serve as map pieces and full-size destinations.
    public sealed class CampaignScenery : MonoBehaviour
    {
        public GameObject[] kit;
        public Mesh arena, field, siege;
        public Material walnut, brass;
        public GameObject blueStandard, redStandard;
        readonly Dictionary<string, GameObject> models = new();
        readonly List<GameObject> hidden = new();
        Transform scenery;
        BattleView view;
        Renderer terrain;
        GameObject smoke, flame;
        GameObject enemyFlag, friendlyFlag;
        Battle battle;

        GameObject Model(string id, Transform parent, float size, float yaw, bool token = false)
        {
            if (models.Count == 0) foreach (var prefab in kit) if (prefab) models[prefab.name] = prefab;
            if (!models.TryGetValue(id, out var template)) return null;
            var obj = Instantiate(template, parent, false);
            obj.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            obj.transform.localScale = Vector3.one * size;
            if (token && obj.TryGetComponent<LODGroup>(out var lod))
            {
                obj.transform.localScale = Vector3.one * (size / Mathf.Max(lod.size, 0.01f));
                lod.ForceLOD(lod.lodCount - 1);
            }
            return obj;
        }

        static string Keep(int chapter) => chapter switch
        {
            0 => "Clan_Stronghold", 1 => "G_ClockTower", _ => "S_Derrick"
        };

        static GameObject Fitting(Transform parent, PrimitiveType shape, Vector3 pos, Vector3 scale, Material mat)
        {
            var part = GameObject.CreatePrimitive(shape);
            Destroy(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = pos;
            part.transform.localScale = scale;
            var renderer = part.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return part;
        }

        public void MapTable(Transform parent)
        {
            if (!walnut || !brass) return;
            var desk = new GameObject("Campaign desk").transform;
            desk.SetParent(parent, false);
            Fitting(desk, PrimitiveType.Cube, new Vector3(0,-0.033f,0), new Vector3(1.64f,0.06f,1.40f), walnut);
            foreach (int s in new[] { -1, 1 })
            {
                Fitting(desk, PrimitiveType.Cube, new Vector3(0.715f*s,-0.002f,0), new Vector3(0.003f,0.003f,1.22f), brass);
                Fitting(desk, PrimitiveType.Cube, new Vector3(0,-0.002f,0.61f*s), new Vector3(1.43f,0.003f,0.003f), brass);
                foreach (int j in new[] { -1, 1 })
                {
                    Fitting(desk, PrimitiveType.Cylinder, new Vector3(0.713f*s,-0.001f,0.608f*j), new Vector3(0.032f,0.002f,0.032f), brass);
                    Fitting(desk, PrimitiveType.Cylinder, new Vector3(0.655f*s,0.002f,0.546f*j), new Vector3(0.015f,0.0025f,0.015f), brass);
                }
            }
        }

        public GameObject PlaceToken(Transform parent, RunState run, MapNode node, bool reachable)
        {
            string id = node.kind switch
            {
                NodeKind.Boss => Keep(run.chapter),
                NodeKind.Siege => "Kingdom_Gatehouse",
                NodeKind.Supply => "Wagon_Supply",
                NodeKind.Armory => "Barrels_Crates",
                NodeKind.Ruins => "Ruined_Arch",
                NodeKind.Outpost => "Watchtower_Ruin",
                _ => null
            };
            if (id == null)
            {
                if (reachable && redStandard)
                {
                    var flag = Instantiate(redStandard, parent, false);
                    flag.transform.localScale = Vector3.one * 0.37f;
                    flag.transform.localPosition = Vector3.up * .001f;
                    flag.transform.localRotation = Quaternion.Euler(0, 180, 0) * redStandard.transform.localRotation;
                    flag.SetActive(true);
                    return flag;
                }
                return null;
            }
            float dia = node.kind == NodeKind.Boss ? 0.050f : 0.036f;
            if (brass) Fitting(parent, PrimitiveType.Cylinder, Vector3.up * .001f, new Vector3(dia, 0.0015f, dia), brass);
            var piece = Model(id, parent, node.kind == NodeKind.Boss ? 0.056f : 0.038f, 155, true);
            if (piece) piece.transform.localPosition = Vector3.up * .002f;
            return piece;
        }

        void Prop(string name, float x, float z, float size, float yaw)
        {
            var item = Model(name, scenery, size, yaw);
            if (!item) return;
            var (p, normal) = view.Ground(x, z);
            // Partially bury the footing on cross slopes. Keep towers upright.
            bool small = name is "Rock_A" or "Rock_B" or "Bush_A" or "S_Ribs" or "Wall_Stone";
            float sink = small ? 0.002f : Mathf.Clamp(0.001f + (1 - normal.y) * 0.04f, 0.001f, 0.005f);
            item.transform.localPosition = p - Vector3.up * (size * sink);
            if (small) item.transform.localRotation = Quaternion.FromToRotation(Vector3.up, normal) * item.transform.localRotation;
        }

        void PlantGroves(RoadVerge road)
        {
            var rng = new System.Random(2063);
            var foliage = new MaterialPropertyBlock();
            float R(float lo, float hi) => Mathf.Lerp(lo,hi,(float)rng.NextDouble());
            void Plant(string id, Vector2 p, float scale, bool tree)
            {
                if (road.Gate(p.y)) return;
                var item = Model(id,scenery,scale,R(0,360));
                if (!item) return;
                float height = road.Ground(p.x,p.y);
                float sink = (tree ? .13f : .24f)*scale;
                item.transform.localPosition = new Vector3(p.x,height-sink,p.y)*BoardMap.Yard;
                var shape = tree ? new Vector3(R(.9f,1.16f),R(.84f,1.09f),R(.85f,1.15f))
                                 : new Vector3(R(1.14f,1.63f),R(.71f,1.01f),R(.68f,.94f));
                item.transform.localScale = shape * scale;
                if (!tree)
                {
                    // Tiny shrubs can otherwise submit a whole mesh down to a
                    // single pixel. Keep both close foliage levels intact.
                    if (road.Headset && item.TryGetComponent<LODGroup>(out var group) && group.lodCount >= 2)
                    {
                        var levels = group.GetLODs();
                        int last = levels.Length - 1;
                        if (levels[last].screenRelativeTransitionHeight < .006f &&
                            levels[last - 1].screenRelativeTransitionHeight > .006f)
                        {
                            levels[last].screenRelativeTransitionHeight = .006f;
                            group.SetLODs(levels);
                        }
                    }
                    // The shrub scan has deep baked shade. Let more sky light
                    // reach it and carry the grass colour into the outer leaves.
                    float dry = road.Chapter==1 ? 1 : Mathf.InverseLerp(.27f,.73f,road.Exposure(p.x,p.y));
                    var tint = Color.Lerp(new Color(.87f,1.025f,.75f),new Color(1.085f,.96f,.71f),dry);
                    foliage.SetColor("_BaseColor",tint);
                    foliage.SetFloat("_Ambient",1.24f);
                    foliage.SetFloat("_Gloss",0);
                    // Small, warm reflected-light floor for the nearly black
                    // cavities in this atlas. Values are linear, before grading.
                    foliage.SetVector("_EmissionColor",new Vector4(.006f,.007f,.0028f,0));
                    foreach (var part in item.GetComponentsInChildren<MeshRenderer>(true))
                        part.SetPropertyBlock(foliage);
                }
                road.RootShadows.Add(new Vector3(p.x,scale*(tree ? 2.5f : 1.89f),p.y));
            }

            foreach (var (centre,size,trees) in road.Groves)
            {
                float side = Mathf.Sign(centre.x);
                if (trees)
                {
                    int count = rng.Next(3,6);
                    for (int i=0; i<count; i++)
                    {
                        // Stagger successors on either side, then step away
                        // from the road so their crowns remain distinct.
                        float tier = i>2 ? 3.3f : 0;
                        var offset = i==0 ? Vector2.zero : new Vector2(
                            side*(tier+R(.95f,3.45f)),(i%2==0 ? -1 : 1)*R(1.75f,4.1f));
                        float scale = size*(i==0 ? R(.64f,.85f) : R(.31f,.60f));
                        Plant(road.Chapter==1 ? "Tree_Dead" : "Tree_Pine_A",centre+offset,scale,true);
                    }
                }
                int shrubs = trees ? rng.Next(5,10) : rng.Next(3,7);
                for (int i=0; i<shrubs; i++)
                {
                    float along = R(-1,1);
                    var offset = new Vector2(side*R(-1.38f,.45f),along*(trees ? 4.4f : 2.9f));
                    float scale = size*R(.39f,.87f)*(1-.5f*Mathf.Abs(along));
                    Plant("Bush_A",centre+offset,scale,false);
                    // Low suckers follow the parent rather than filling the gaps uniformly.
                    if (scale > .41f)
                        Plant("Bush_A",centre+offset+new Vector2(-side*1.37f,along*1.85f)*scale,scale*.56f,false);
                }
            }
        }

        void Fire(Vector3 at, float scale)
        {
            if (!smoke || !flame) return;
            foreach (var src in new[] { smoke, flame })
            {
                var effect = Instantiate(src, scenery, false);
                effect.transform.localPosition = at;
                effect.transform.localScale *= scale;
                effect.SetActive(true);
            }
        }

        void Hearth(float x, float z)
        {
            Prop("Campfire", x, z, 1.25f, 0);
            Fire(view.Ground(x, z).pos + Vector3.up * 0.005f, 1.15f);
        }

        public void SetStage(WarGame game, RunState run, MapNode node)
        {
            Clear();
            view = game.view;
            battle = game.Battle;
            scenery = new GameObject("Expedition scenery").transform;
            scenery.SetParent(game.board, false);
            int chapter = run.chapter;
            bool boss = node.kind == NodeKind.Boss, outpost = node.kind == NodeKind.Outpost;
            int side = node.seed % 2 == 0 ? 1 : -1;
            terrain = view.terrainCollider.GetComponent<Renderer>();
            var look = terrain.GetComponent<EraLook>();
            if (look) look.SetExpedition(new Vector4(chapter + 1, battle.Siege ? 1 : 0, side, boss ? 1 : 0));

            if (look && (look.modRoad || look.grimRockTex))
            {
                var stones = new GameObject("Roadside stones");
                stones.transform.SetParent(scenery, false);
                // Use the fine gravel texture for hand-size fragments. The cliff
                // texture has metre-wide joints that dwarf the little stones.
                var grain = look.modRoad ? look.modRoad : look.grimRockTex;
                var verge = new RoadVerge(view, side, battle.Siege, boss, chapter);
                PlantGroves(verge);
                var contact = stones.AddComponent<RoadStones>().Build(verge, grain);
                var grass = new GameObject("Roadside grass");
                grass.transform.SetParent(scenery, false);
                grass.AddComponent<RoadGrass>().Build(verge, game.board.Find("Scatter"), contact);
            }

            // Ambient braziers are siblings of their towers in older board scenes.
            var ambient = game.board.Find("Ambient");
            if (ambient)
                foreach (Transform t in ambient)
                {
                    if (t.name != "Smoke" && t.name != "Flame") continue;
                    if (Mathf.Abs(t.localPosition.x) > 0.09f || !t.gameObject.activeSelf) continue;
                    if (t.name == "Smoke") smoke = t.gameObject; else flame = t.gameObject;
                    hidden.Add(t.gameObject); t.gameObject.SetActive(false);
                }

            // Friendly baggage train. Every captured outpost adds another stack of supplies.
            Prop("Wagon_Supply", -23, 50, 1.06f, 41);
            Prop("Barrels_Crates", -20, 48, 1.12f, 16);
            for (int i = 0; i < Mathf.Min(3, run.outposts); i++)
                Prop("Barrels_Crates", -26 - 2.4f * i, 51 + i % 2 * 2, 1.17f, 73 * i);
            Prop("Tent_Kingdom_B", 24, 53, 1.05f, 207);
            Hearth(18, 49);

            // Leave deployment and the paths around both flanks open.
            Prop(Keep(chapter), 1.5f, -51, boss ? 1.35f : 1.04f, 6);
            if (chapter == 0)
            {
                Prop("Tent_Clan_B", -22, -47, 1.08f, 28);
                Prop("Tent_Clan_A", 25, -49, 1.18f, -26);
                Prop("Palisade_Clan", -27, -43, 0.88f, 24);
                Prop("Palisade_Clan", 29, -44, 0.78f, -22);
                Hearth(-15, -44);
            }
            else if (chapter == 1)
            {
                Prop("G_Chapel", -22, -47, 1.25f, 31);
                Prop("Ruined_Arch", 23, -43, 1.32f, -22);
                Prop("Wall_Stone", 28, -43, 1.12f, -33);
                for (int i = 0; i < 5; i++)
                    Prop("Tree_Dead", (i % 2 == 0 ? -1 : 1) * (15 + 4 * i), -43 - 3 * (i % 3), 0.84f + i * 0.09f, i * 81);
            }
            else
            {
                Prop("S_Shack", 18, -47, 1.34f, -12);
                Prop("S_Spire", -26, -47, 1.66f, 43);
                Prop("S_Ribs", -19, -43, 1.06f, 11);
                Prop("S_ScrapWall", 26, -43, 1.05f, -23);
                Prop("S_OreCart", 11, -42, 1.15f, 15);
                Hearth(-12, -46);
            }

            if (battle.Siege)
            {
                var fort = game.board.Find("SiegeFortress");
                if (fort)
                    foreach (Transform t in fort)
                        if (t.name.StartsWith("GateBrazier")) Fire(t.localPosition + Vector3.up * 0.014f, 1.15f);
                foreach (int sign in new[] { -1, 1 })
                {
                    Prop("Rock_A", sign * 26, -11, 0.78f, sign * 40);
                    Prop("Bush_A", sign * 24, -8, 0.86f, 24);
                }
            }
            else if (outpost)
            {
                float x = 35 * side;
                Prop("Watchtower_Ruin", x, -29, 1.26f, -16 * side);
                Prop("Palisade_Clan", x + 2 * side, -24, 0.95f, 23);
                Prop("Barrels_Crates", x - 5 * side, -26, 1.38f, 30);
                Hearth(x - 7 * side, -29);
                var pos = view.Ground(x - 5 * side, -30).pos;
                foreach (var flag in new[] { redStandard, blueStandard })
                {
                    if (!flag) continue;
                    var copy = Instantiate(flag, scenery, false);
                    copy.transform.localPosition = pos;
                    copy.transform.localScale *= 0.75f;
                    bool captured = flag == blueStandard;
                    if (captured) friendlyFlag = copy; else enemyFlag = copy;
                    copy.SetActive(!captured);
                }
            }
            else
            {
                string landmark = boss ? "Standing_Stones" : node.kind == NodeKind.Elite ? "KnightStatue_Brazier" :
                    chapter == 0 ? "Tree_Pine_A" : chapter == 1 ? "Ruined_Arch" : "S_Spire";
                Prop(landmark, side * 37, -30, boss ? 1.58f : 0.91f, 44);
                Prop("Rock_B", side * 34, -27, 1.14f, 43);
                Prop("Bush_A", side * 38, -26, 0.93f, 70);
                if (boss) { Hearth(17, -36); Hearth(-17, -36); }
            }
            if (battle.Elite == 4) Night();
        }

        // ── 12-15 精英「夜袭」：压暗全局调色与主光、偏冷；营地多点两堆篝火。Clear 时原样恢复。
        BoardLook nightLook; Vector4 dayGrade; Light nightSun; float daySunI; Color daySunC; bool night;
        void Night()
        {
            night = true;
            nightLook = FindAnyObjectByType<BoardLook>();
            if (nightLook)
            {
                dayGrade = new Vector4(nightLook.brightness, nightLook.saturation, nightLook.exposure, nightLook.ambient);
                nightLook.brightness *= 0.64f; nightLook.saturation *= 0.75f; nightLook.exposure *= 0.73f; nightLook.ambient *= 0.6f;
                nightLook.Apply();
            }
            nightSun = RenderSettings.sun;
            if (nightSun)
            {
                daySunI = nightSun.intensity; daySunC = nightSun.color;
                nightSun.intensity *= 0.36f;
                nightSun.color = Color.Lerp(daySunC, new Color(0.5f, 0.62f, 0.98f), 0.75f);
            }
            Hearth(-9, 46); Hearth(9, -46);
        }

        void Day()
        {
            if (!night) return;
            night = false;
            if (nightLook)
            {
                nightLook.brightness = dayGrade.x; nightLook.saturation = dayGrade.y; nightLook.exposure = dayGrade.z; nightLook.ambient = dayGrade.w;
                nightLook.Apply();
            }
            if (nightSun) { nightSun.intensity = daySunI; nightSun.color = daySunC; }
            nightLook = null; nightSun = null;
        }

        void Update()
        {
            if (friendlyFlag && !friendlyFlag.activeSelf && battle?.Winner == 0)
            {
                if (enemyFlag) enemyFlag.SetActive(false);
                friendlyFlag.SetActive(true);
            }
        }

        public void Clear()
        {
            Day();
            if (terrain && terrain.TryGetComponent<EraLook>(out var look)) look.SetExpedition(Vector4.zero);
            if (scenery) { scenery.gameObject.SetActive(false); Destroy(scenery.gameObject); }
            foreach (var obj in hidden) if (obj) obj.SetActive(true);
            hidden.Clear();
            scenery = null; terrain = null; battle = null; friendlyFlag = enemyFlag = null;
        }
    }
}
