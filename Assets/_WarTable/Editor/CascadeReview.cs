using UnityEditor.SceneManagement;
using UnityEngine;
using WarTable.Game;

namespace WarTable.EditorTools
{
    public static class CascadeReview
    {
        public static void Before() => Shoot("Before");
        public static void After() => Shoot("After");
        public static void Check() { After(); LandscapeBuilder.Inspect(); }

        static void Shoot(string folder)
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity");
            var board = GameObject.Find(BoardBuilder.Root).transform;
            var look = board.Find("Terrain").GetComponent<EraLook>();
            board.GetComponent<BoardLook>().Apply();
            var cover = GameObject.Find(CoverBuilder.Root);
            if (cover) cover.SetActive(false);
            var old = Settings.EraOverride;
            try
            {
                Settings.EraOverride=0;
                look.PreviewEra(0);
                foreach (var group in new[]{board.Find(PropBuilder.Root),board.Find("Terrain/Landscape/TerrainRidge_0")})
                foreach(Transform t in group)
                {
                    var p = board.InverseTransformPoint(t.position)/BoardMap.Yard;
                    if (t.gameObject.activeInHierarchy && p.x>52 && p.z < -35) Debug.Log($"[Bank] {t.name} {p}");
                }
                void Shot(string name, Vector3 from, Vector3 to, float fov) =>
                    WTCapture.Shot($"Logs/Cascade/{folder}/{name}.png",board.TransformPoint(from),board.TransformPoint(to),fov,1280,1280);
                Shot("gorge",new Vector3(.43f,.19f,-.01f),new Vector3(.624f,.026f,-.454f),15);
                Shot("side",new Vector3(.41f,.14f,-.34f),new Vector3(.624f,.028f,-.467f),31);
                Shot("over",new Vector3(.63f,.36f,-.365f),new Vector3(.63f,.04f,-.47f),42);
            }
            finally { Settings.EraOverride = old; look.PreviewEra(Settings.Era); }
        }
    }
}
