using System.Linq;
using UnityEditor;
using UnityEngine;
using WarTable.Campaign;

namespace WarTable.EditorTools
{
    public static class CampaignSceneryBuilder
    {
        public static void Bind(GameObject game)
        {
            var decor = game.GetComponent<CampaignScenery>() ?? game.AddComponent<CampaignScenery>();
            string[] props = {
                "Tent_Clan_A", "Tent_Clan_B", "Palisade_Clan", "Clan_Stronghold", "Watchtower_Ruin",
                "Standing_Stones", "Ruined_Arch", "G_Chapel", "G_ClockTower", "Tree_Dead", "Wall_Stone",
                "S_Derrick", "S_OreCart", "S_ScrapWall", "S_Shack", "S_Spire", "S_Ribs",
                "Wagon_Supply", "Barrels_Crates", "Tent_Kingdom_B", "Campfire", "Kingdom_Gatehouse",
                "Tree_Pine_A", "Bush_A", "Rock_A", "Rock_B", "KnightStatue_Brazier"
            };
            decor.kit = props.Select(id => AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/_WarTable/Prefabs/P2/{id}.prefab")).ToArray();
            if (decor.kit.Any(p => !p)) throw new System.Exception("Missing expedition prop");
            Material Mat(string name) => AssetDatabase.LoadAssetAtPath<Material>($"Assets/_WarTable/Art/Materials/M_{name}.mat");
            decor.brass = Mat("Brass");
            decor.walnut = BoardBuilder.Mat("M_CampaignWalnut", "WarTable/MiniLit", m =>
            {
                m.SetTexture("_BaseMap", BoardBuilder.Tex("walnut_wood"));
                m.SetTextureScale("_BaseMap", new Vector2(2, 4));
                m.SetColor("_BaseColor", new Color(0.57f, 0.46f, 0.38f));
                m.SetFloat("_Gloss", 0.16f);
            });
            var view = game.GetComponent<Game.BattleView>();
            foreach (var t in view.terrainCollider.transform.parent.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "Standard_clan") decor.redStandard = t.gameObject;
                if (t.name == "Standard_kingdom") decor.blueStandard = t.gameObject;
            }
            var terrain = view.terrainCollider.sharedMesh;
            decor.arena = terrain;
            decor.field = Landscape(terrain, false);
            decor.siege = Landscape(terrain, true);
            EditorUtility.SetDirty(decor);
        }

        // Strip the altar and tower pads in the central field, keeping the banks and camps intact.
        static Mesh Landscape(Mesh original, bool siege)
        {
            string name = siege ? "CampaignFort" : "CampaignField";
            string file = $"Assets/_WarTable/Art/Generated/{name}.asset";
            var mesh = Object.Instantiate(original);
            mesh.name = name;
            var points = mesh.vertices;
            var weights = mesh.colors;
            for (int i = 0; i < points.Length; ++i)
            {
                float x = points[i].x / BoardMap.Yard, z = points[i].z / BoardMap.Yard;
                if (Mathf.Abs(x) > 44 || Mathf.Abs(z) > 35) continue;
                float h = points[i].y / BoardMap.Yard;
                if (BoardMap.MobaFlatBlend(x, z, out _) > 0)
                {
                    h = BoardMap.SurfaceHeight(x, z, false);
                    weights[i].b = 0;
                }
                if (siege) h = Mathf.Lerp(h, BoardMap.WallBaseY, BoardMap.WallBaseBlend(x, z, true));
                points[i].y = h * BoardMap.Yard;
            }
            mesh.vertices = points; mesh.colors = weights;
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(file);
            if (!existing) { AssetDatabase.CreateAsset(mesh, file); return mesh; }
            EditorUtility.CopySerialized(mesh, existing);
            Object.DestroyImmediate(mesh);
            AssetDatabase.SaveAssetIfDirty(existing);
            return existing;
        }
    }
}
