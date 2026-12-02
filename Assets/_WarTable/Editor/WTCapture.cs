using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using WarTable.Campaign;
using WarTable.Game;

namespace WarTable.EditorTools
{
    /// <summary>编辑器截图：临时相机渲染到 PNG。默认机位 = 坐在桌前的玩家（眼睛离桌面约 42 cm、离沙盘中心约 62 cm）。</summary>
    public static class WTCapture
    {
        public static readonly Vector3 SeatEye = new Vector3(0f, 0.46f, 0.84f);

        public static string Shot(string path, Vector3 pos, Vector3 lookAt, float fov = 50f, int w = 1600, int h = 1000, Color? bg = null)
        {
            var go = new GameObject("__wtcap");
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.transform.position = pos;
                cam.transform.rotation = Quaternion.LookRotation(lookAt - pos);
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 20f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = bg ?? new Color(0.78f, 0.76f, 0.72f);
                var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, tex.EncodeToPNG());
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
                return path;
            }
            finally { Object.DestroyImmediate(go); }
        }

        public static string Seat(string path, float fov = 55f) => Shot(path, SeatEye, new Vector3(0f, -0.02f, -0.06f), fov);

        /// <summary>一键实拍当前项目五组核心视觉风格参考图（封面 / 中古沙盘 / 深空沙盘 / 兵种近景 / 战役地图）。</summary>
        [MenuItem("WarTable/工具/实拍当前风格总览图")]
        public static void CaptureStyleAudit()
        {
            string outDir = System.Environment.GetEnvironmentVariable("WT_SHOT_DIR");
            if (string.IsNullOrEmpty(outDir)) outDir = Path.GetFullPath("Logs/StyleAudit");
            Directory.CreateDirectory(outDir);

            EditorSceneManager.OpenScene("Assets/_WarTable/Scenes/Board.unity", OpenSceneMode.Single);
            var cover = GameObject.Find(CoverBuilder.Root);
            var board = GameObject.Find(BoardBuilder.Root);
            var preview = GameObject.Find(BoardBuilder.Preview);

            // 1. 封面主界面（重甲英雄 + 背后机甲 + 立体标题 + 拼贴菜单）
            if (cover)
            {
                if (board) board.SetActive(false);
                cover.SetActive(true);
                var mc = cover.GetComponent<MenuCover>();
                if (mc) mc.PoseIntro(10f);
                var cPos = cover.transform.position;
                var cFwd = cover.transform.forward;
                // 封面本地 +Z 朝玩家
                Shot(Path.Combine(outDir, "01_cover.png"),
                    cPos + cFwd * 0.88f + Vector3.up * 0.04f,
                    cPos + Vector3.up * 0.02f,
                    54f, 1600, 1000, new Color(0.08f, 0.09f, 0.12f));
                cover.SetActive(false);
            }

            if (board)
            {
                board.SetActive(true);
                if (preview) preview.SetActive(true);
                var eraLook = board.GetComponentInChildren<EraLook>(true);
                var applyEra = typeof(EraLook).GetMethod("Apply", BindingFlags.Instance | BindingFlags.NonPublic);

                // 2. 中古（剑盾）沙盘全景
                Settings.EraOverride = -1;
                Settings.Era = 0;
                if (eraLook && applyEra != null) applyEra.Invoke(eraLook, new object[] { 0 });
                var armPrev = board.transform.Find(ArmyPreview.Root);
                if (!armPrev) { ArmyPreview.Build(); armPrev = board.transform.Find(ArmyPreview.Root); }
                if (armPrev) armPrev.gameObject.SetActive(true);
                Seat(Path.Combine(outDir, "02_board_medieval.png"), 54f);

                // 3. 深空（战役主打）沙盘全景 + 4. 深空兵种近景特写
                Settings.Era = 4;
                if (eraLook && applyEra != null) applyEra.Invoke(eraLook, new object[] { 4 });
                var spacePreview = BuildEraPreview(board.transform, "space");
                if (armPrev) armPrev.gameObject.SetActive(false);
                Seat(Path.Combine(outDir, "03_board_space.png"), 54f);

                // 兵种近景：贴近我军前排与骑兵/机甲
                var closePos = board.transform.TransformPoint(new Vector3(0.18f, 0.14f, 0.42f));
                var closeLook = board.transform.TransformPoint(new Vector3(-0.02f, 0.04f, 0.16f));
                Shot(Path.Combine(outDir, "04_troops_closeup.png"), closePos, closeLook, 40f, 1600, 1000, new Color(0.12f, 0.13f, 0.16f));
                if (spacePreview) Object.DestroyImmediate(spacePreview);

                // 5. 战役作战地图（西式奇幻纸质军事地图 + 航线 + 编成表）
                var hidden = new System.Collections.Generic.List<GameObject>();
                foreach (Transform c in board.transform)
                {
                    if (c.name == "Frame" || !c.gameObject.activeSelf) continue;
                    hidden.Add(c.gameObject); c.gameObject.SetActive(false);
                }
                var mapGo = new GameObject("__TempCampMap");
                mapGo.transform.SetParent(board.transform, false);
                mapGo.transform.localScale = Vector3.one / BoardMap.BoardScale;
                mapGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                mapGo.transform.localPosition = new Vector3(0f, 0.004f / BoardMap.BoardScale, 0f);
                var cmap = mapGo.AddComponent<CampaignMap>();
                var run = CampaignRules.NewRun(42);
                cmap.Build(run, CampaignRules.DefaultMuster(run));
                Seat(Path.Combine(outDir, "05_campaign_map.png"), 54f);
                Object.DestroyImmediate(mapGo);
                foreach (var g in hidden) if (g) g.SetActive(true);
            }

            Debug.Log("[WTCapture] 风格总览截图完成 → " + outDir);
        }

        static GameObject BuildEraPreview(Transform board, string eraFolder)
        {
            var root = new GameObject("__EraPreview_" + eraFolder);
            root.transform.SetParent(board, false);
            var rnd = new System.Random(7);
            foreach (var b in Troops.Opening)
            {
                var d = Troops.Get(b.troop);
                var path = DemoFigures.PrefabPath(b.troop, eraFolder);
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>(path)
                         ?? AssetDatabase.LoadAssetAtPath<GameObject>($"{DemoFigures.PrefabDir}/{b.troop}.prefab");
                if (!pf) continue;
                foreach (var s in Troops.LineSlots(b))
                {
                    float x = s.x + ((float)rnd.NextDouble() - 0.5f) * 0.25f, z = s.y + ((float)rnd.NextDouble() - 0.5f) * 0.25f;
                    var (pos, up) = ArmyPreview.Ground(x, z);
                    float yaw = (d.team == 0 ? 180f : 0f) + ((float)rnd.NextDouble() - 0.5f) * 10f;
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(pf, root.transform);
                    DemoFigures.Pose(go, b.troop, (float)rnd.NextDouble() * 0.6f);
                    go.transform.localPosition = pos;
                    go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, yaw, 0);
                    var fig = go.transform.Find("Figure");
                    if (fig) fig.rotation = Quaternion.FromToRotation(fig.up, go.transform.parent.up) * fig.rotation;
                }
            }
            ArmyPreview.ReleaseGround();
            return root;
        }
    }
}
