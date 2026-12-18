using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace WarTable.Campaign
{
    /// <summary>
    /// 12-17 需求 §3：下一步能去的节点上方悬浮一面“军旗 + 纹章牌”。
    /// 厚木底座立一面会飘的旗（旗面印节点类型纹章），底座下是一块有厚度的牌子（名称 / 敌军人数）。
    /// 整组只绕竖直轴转向玩家（旗杆保持竖直），牌面再按视线仰角往后仰一点，字不变形。
    /// 状态：待选 = 轻微上下浮动、旗面自然飘动；指向 = 高亮放大 + 光晕变亮；捏合 = 一下回弹；
    /// 确认 = 选中的那面升起闪一下，其余缩小沉下去。地面上的纹章 / 金圈保留，表示空间位置。
    /// 本地坐标：根节点挂在节点下（地图本地，单位米），+Y 向上。
    /// </summary>
    public sealed class MapChoice : MonoBehaviour
    {
        public const float Hover = 0.050f;   // 牌子中心离纸面的基准高度
        const float Size = 1.30f;            // 适度放大配合高对比底衬，兼顾清晰度与防误截后排视线
        float extraLift;                     // 同列多面军旗的温和阶梯偏移，避免前排旗面挡住后排木牌
        /// <summary>点选用的包围盒（地图本地，相对节点）：贴合旗与木牌本身，不外扩抢占后排地面节点射线。</summary>
        public static Bounds HitBox => HitBoxAt(0f);
        public static Bounds HitBoxAt(float lift) => new(new Vector3(0, Hover + lift + 0.045f * Size, 0), new Vector3(0.076f, 0.122f, 0.024f) * Size);

        enum State { Idle, Chosen, Faded }
        State state;
        float t, seed, hover, punch, stateT;
        Transform body, plaque, halo, shadow;
        MeshRenderer haloR, shadowR;
        System.Func<Transform> eye;

        static readonly Dictionary<string, RenderTexture> clothCache = new();
        static Mesh flagMesh;
        static Texture2D radial;
        const float FlagW = 0.05f, FlagH = 0.036f;

        public static MapChoice Build(Transform node, RunState run, MapNode n, CampaignScenery scenery, System.Func<Transform> eye, float lift = 0f)
        {
            var go = new GameObject("Choice");
            go.transform.SetParent(node, false);
            var c = go.AddComponent<MapChoice>();
            c.eye = eye; c.seed = n.id * 1.7f; c.extraLift = lift;
            c.Make(run, n, scenery);
            return c;
        }

        public void SetLift(float lift) => extraLift = lift;

        static Material FindMat(GameObject prefab, string name)
        {
            if (!prefab) return null;
            foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterial && r.sharedMaterial.name == name) return r.sharedMaterial;
            return null;
        }

        static GameObject Part(Transform parent, PrimitiveType shape, Vector3 pos, Vector3 scale, Material mat, string name = null)
        {
            var p = GameObject.CreatePrimitive(shape);
            Object.Destroy(p.GetComponent<Collider>());
            if (name != null) p.name = name;
            p.transform.SetParent(parent, false);
            p.transform.localPosition = pos; p.transform.localScale = scale;
            var r = p.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return p;
        }

        void Make(RunState run, MapNode n, CampaignScenery sc)
        {
            var wood = sc ? sc.walnut : null; var brass = sc ? sc.brass : null;
            var pole = FindMat(sc ? sc.redStandard : null, "M_StdPole") ?? wood;
            var gold = FindMat(sc ? sc.redStandard : null, "M_StdGold") ?? brass;

            // 阴影与光晕：纸面上一块柔和的暗斑（在节点正下方），旗后一圈金色光晕（跟着朝向玩家）
            shadowR = CampaignArt.Quad(transform, "ring_0", 1f, new Color(0.12f, 0.08f, 0.05f, 0.42f), CampaignArt.QInk - 1, "SoftShadow");
            shadowR.GetComponent<MeshFilter>().sharedMesh = RadialQuad();
            shadowR.sharedMaterial = CampaignArt.Mat(Radial(), CampaignArt.QInk - 1);
            shadow = shadowR.transform;
            shadow.localPosition = new Vector3(0, 0.0012f, 0); shadow.localRotation = Quaternion.Euler(90, 0, 0);
            shadow.localScale = new Vector3(0.085f, 0.05f, 1f);

            body = new GameObject("Banner").transform; body.SetParent(transform, false);
            body.localPosition = Vector3.up * (Hover + extraLift);

            haloR = CampaignArt.Quad(body, "ring_0", 1f, Halo(0f), CampaignArt.QCard - 1, "Halo");
            haloR.GetComponent<MeshFilter>().sharedMesh = RadialQuad();
            haloR.sharedMaterial = CampaignArt.Mat(Radial(), CampaignArt.QCard - 1);
            halo = haloR.transform; halo.localPosition = new Vector3(0, 0.048f, 0.012f); halo.localScale = new Vector3(0.10f, 0.115f, 1f);

            // 牌子：加宽加厚深木板 + 黄铜包边，提升头显中文字清晰度
            plaque = new GameObject("Plaque").transform; plaque.SetParent(body, false);
            Part(plaque, PrimitiveType.Cube, Vector3.zero, new Vector3(0.084f, 0.029f, 0.007f), wood, "Board");
            foreach (int s in new[] { -1, 1 })
            {
                Part(plaque, PrimitiveType.Cube, new Vector3(0, 0.0148f * s, 0), new Vector3(0.0865f, 0.0018f, 0.0085f), brass);
                Part(plaque, PrimitiveType.Cube, new Vector3(0.0428f * s, 0, 0), new Vector3(0.0018f, 0.0312f, 0.0085f), brass);
                Part(plaque, PrimitiveType.Sphere, new Vector3(0.038f * s, 0.010f, -0.0038f), Vector3.one * 0.0026f, gold);
            }
            Caption(plaque, run, n);

            // 底座 + 旗杆 + 旗
            Part(body, PrimitiveType.Cube, new Vector3(0, 0.0185f, 0), new Vector3(0.036f, 0.008f, 0.016f), wood, "Base");
            Part(body, PrimitiveType.Cube, new Vector3(0, 0.0232f, 0), new Vector3(0.039f, 0.0016f, 0.019f), brass);
            const float px = -0.015f;
            Part(body, PrimitiveType.Cylinder, new Vector3(px, 0.0625f, 0), new Vector3(0.0032f, 0.0395f, 0.0032f), pole, "Pole");
            Part(body, PrimitiveType.Sphere, new Vector3(px, 0.1035f, 0), Vector3.one * 0.0058f, gold);
            Part(body, PrimitiveType.Cylinder, new Vector3(px, 0.0985f, 0), new Vector3(0.0046f, 0.0009f, 0.0046f), gold);
            var flag = new GameObject("Flag");
            flag.transform.SetParent(body, false);
            flag.transform.localPosition = new Vector3(px + 0.0016f, 0.097f, 0);
            flag.AddComponent<MeshFilter>().sharedMesh = FlagMesh();
            var fr = flag.AddComponent<MeshRenderer>();
            var cloth = Shader.Find("WarTable/FlagWave");
            if (cloth)
            {
                var m = new Material(cloth) { name = "ChoiceFlag_" + n.kind };
                m.SetTexture("_BaseMap", Cloth(n));
                m.SetFloat("_Width", FlagW); m.SetFloat("_Amp", 0.11f); m.SetFloat("_WaveLen", 0.85f); m.SetFloat("_Speed", 2.0f + n.id % 3 * 0.15f);
                fr.sharedMaterial = m;
            }
            fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void OnDestroy()
        {
            var fr = transform.Find("Banner/Flag");
            if (fr && fr.TryGetComponent<MeshRenderer>(out var r) && r.sharedMaterial) Destroy(r.sharedMaterial);
        }

        static Color Halo(float k) => new(1f, 0.78f, 0.36f, Mathf.Lerp(0.22f, 0.55f, k));

        void Caption(Transform parent, RunState run, MapNode n)
        {
            var (title, _) = CampaignBriefing.Scout(run, n);
            string a = title, b = "";
            int cut = title.IndexOf("  ·  ", System.StringComparison.Ordinal);
            if (cut > 0) { a = title.Substring(0, cut); b = title.Substring(cut + 5); }
            var go = new GameObject("Caption", typeof(RectTransform), typeof(Canvas));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.localPosition = new Vector3(0, 0, -0.0040f);
            rt.localScale = Vector3.one * 0.0001f;   // 1 像素 = 0.1 毫米
            rt.sizeDelta = new Vector2(800, 270);
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var mat = Game.BattleHUD.CreateUIMaterial();
            // 深色木纹底衬提亮字体对比度，避免头显斜视糊成一团
            var back = new GameObject("Back", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            back.rectTransform.SetParent(rt, false);
            back.rectTransform.sizeDelta = new Vector2(784, 254);
            back.material = mat; back.color = new Color(0.09f, 0.07f, 0.05f, 0.86f); back.raycastTarget = false;
            Text Line(string s, float y, float h, int size, Color col)
            {
                var t = new GameObject("Line", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
                t.rectTransform.SetParent(rt, false);
                t.rectTransform.anchoredPosition = new Vector2(0, y); t.rectTransform.sizeDelta = new Vector2(760, h);
                t.font = Game.BattleHUD.LoadUIFont(); t.material = mat; t.raycastTarget = false;
                t.alignment = TextAnchor.MiddleCenter; t.fontSize = size; t.color = col; t.text = s;
                t.fontStyle = FontStyle.Bold;
                t.resizeTextForBestFit = true; t.resizeTextMinSize = 24; t.resizeTextMaxSize = size;
                t.horizontalOverflow = HorizontalWrapMode.Wrap;
                return t;
            }
            if (b.Length > 0)
            {
                Line(a, 48, 134, 112, new Color(1f, 0.86f, 0.50f, 1f));
                Line(b, -68, 92, 82, new Color(0.98f, 0.96f, 0.90f, 1f));
            }
            else Line(a, 0, 220, 112, new Color(1f, 0.86f, 0.50f, 1f));
        }

        // ── 旗面：象牙色布 + 金边 + 节点纹章（图集里的那块），按节点类型缓存一张
        static Texture Cloth(MapNode n)
        {
            string key = n.kind switch
            {
                NodeKind.Siege => "node_elite", NodeKind.Outpost => "node_armory",
                _ => "node_" + n.kind.ToString().ToLowerInvariant()
            };
            if (clothCache.TryGetValue(key, out var rt) && rt && rt.IsCreated()) return rt;
            const int W = 320, H = 232;
            rt = new RenderTexture(W, H, 0, RenderTextureFormat.ARGB32) { name = "cloth_" + key, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, useMipMap = true, autoGenerateMips = true };
            rt.Create();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.PushMatrix(); GL.LoadPixelMatrix(0, W, H, 0);
            GL.Clear(true, true, new Color(0.86f, 0.80f, 0.66f));
            var white = Texture2D.whiteTexture;
            var full = new Rect(0, 0, 1, 1);
            void Box(float x, float y, float w, float h, Color c) => Graphics.DrawTexture(new Rect(x, y, w, h), white, full, 0, 0, 0, 0, c * 0.5f);
            // 外圈深色压边 + 内圈金线（靠旗杆那边留得少，飘起来的那边是燕尾样式的深色）
            Color edge = new(0.36f, 0.12f, 0.08f), goldC = new(0.80f, 0.62f, 0.30f);
            Box(0, 0, W, 16, edge); Box(0, H - 16, W, 16, edge); Box(W - 16, 0, 16, H, edge); Box(0, 0, 10, H, edge);
            Box(16, 22, W - 38, 5, goldC); Box(16, H - 27, W - 38, 5, goldC); Box(W - 27, 22, 5, H - 44, goldC); Box(16, 22, 5, H - 44, goldC);
            var atlas = CampaignArt.Atlas;
            if (atlas)
            {
                float a = CampaignArt.Aspect(key), h = 196f, w = h * a;
                if (w > 250) { w = 250; h = w / a; }
                var r = CampaignArt.UV(key);
                // DrawTexture 的源矩形按左下角原点；像素矩阵里 y 向下
                Graphics.DrawTexture(new Rect(W * 0.5f - w / 2 + 6, H * 0.5f - h / 2, w, h), atlas, r, 0, 0, 0, 0);
            }
            GL.PopMatrix();
            RenderTexture.active = prev;
            clothCache[key] = rt;
            return rt;
        }

        static Mesh FlagMesh()
        {
            if (flagMesh) return flagMesh;
            const int nx = 12, ny = 6;
            var v = new List<Vector3>(); var uv = new List<Vector2>(); var tri = new List<int>();
            for (int j = 0; j <= ny; j++)
                for (int i = 0; i <= nx; i++)
                {
                    float u = i / (float)nx, w = j / (float)ny;
                    v.Add(new Vector3(u * FlagW, -(1 - w) * FlagH, 0));
                    uv.Add(new Vector2(u, w));
                }
            for (int j = 0; j < ny; j++)
                for (int i = 0; i < nx; i++)
                {
                    int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, d = c + 1;
                    tri.AddRange(new[] { a, c, b, b, c, d });
                }
            flagMesh = new Mesh { name = "ChoiceFlag" };
            flagMesh.SetVertices(v); flagMesh.SetUVs(0, uv); flagMesh.SetTriangles(tri, 0);
            flagMesh.RecalculateNormals();
            // 顶点动画会把旗面往两侧摆，包围盒放大一点免得被剔除
            flagMesh.bounds = new Bounds(new Vector3(FlagW / 2, -FlagH / 2, 0), new Vector3(FlagW * 1.2f, FlagH * 1.4f, FlagW * 0.6f));
            return flagMesh;
        }

        static Mesh radialQuad;
        static Mesh RadialQuad()
        {
            if (radialQuad) return radialQuad;
            radialQuad = new Mesh { name = "ChoiceRadial" };
            radialQuad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(0.5f, -0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(-0.5f, 0.5f, 0) };
            radialQuad.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            radialQuad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            radialQuad.RecalculateBounds();
            return radialQuad;
        }

        static Texture2D Radial()
        {
            if (radial) return radial;
            const int S = 64;
            radial = new Texture2D(S, S, TextureFormat.RGBA32, false) { name = "choice_radial", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float dx = (x + 0.5f) / S * 2 - 1, dy = (y + 0.5f) / S * 2 - 1;
                    float a = Mathf.Clamp01(1 - Mathf.Sqrt(dx * dx + dy * dy));
                    a = a * a * (3 - 2 * a);
                    px[y * S + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            radial.SetPixels32(px); radial.Apply();
            return radial;
        }

        public void SetHover(bool on) { if (on && hover < 0.05f) punch = Mathf.Max(punch, 0.25f); target = on ? 1f : 0f; }
        float target;
        public void Press() => punch = 1f;
        public void Choose(bool chosen) { state = chosen ? State.Chosen : State.Faded; stateT = 0f; if (chosen) punch = 1f; }

        void Update()
        {
            float dt = Time.deltaTime;
            t += dt; stateT += dt;
            hover = Mathf.MoveTowards(hover, target, dt / 0.15f);
            punch = Mathf.MoveTowards(punch, 0f, dt / 0.35f);
            float bob = 0.0035f * Mathf.Sin(t * 1.7f + seed);
            float s = 1f + 0.15f * hover + 0.12f * Mathf.Sin(punch * Mathf.PI) * punch;
            float rise = 0f, glow = hover;
            if (state == State.Chosen) { rise = 0.02f * Mathf.SmoothStep(0, 1, stateT / 0.4f); glow = 1f; s *= 1.08f; }
            else if (state == State.Faded)
            {
                float k = Mathf.SmoothStep(0, 1, stateT / 0.35f);
                s *= 1f - k; rise = -0.03f * k; glow = 0f;
                if (k >= 1f) { gameObject.SetActive(false); return; }
            }
            body.localPosition = Vector3.up * (Hover + extraLift + bob + rise);
            body.localScale = Vector3.one * (s * Size);
            CampaignArt.Tint(haloR, Halo(glow) * new Color(1, 1, 1, state == State.Faded ? 1f - stateT / 0.35f : 1f));
            CampaignArt.Tint(shadowR, new Color(0.12f, 0.08f, 0.05f, 0.42f * s));
            shadow.localScale = new Vector3(0.085f * Size, 0.05f * Size, 1f) * Mathf.Lerp(1f, 0.85f, (bob + rise) / 0.02f + 0.5f);

            var e = eye?.Invoke();
            if (!e) return;
            // 只绕竖直轴转向玩家（旗杆竖直）；牌子按视线仰角后仰，字正对着人
            var to = e.position - body.position;
            var flat = Vector3.ProjectOnPlane(to, transform.up);
            if (flat.sqrMagnitude > 1e-6f) body.rotation = Quaternion.LookRotation(-flat.normalized, transform.up);
            float pitch = Vector3.Angle(flat, to) * (Vector3.Dot(to, transform.up) > 0 ? 1 : -1);
            plaque.localRotation = Quaternion.Euler(Mathf.Clamp(pitch, 0f, 40f) * 0.8f, 0, 0);
            halo.localRotation = Quaternion.Euler(Mathf.Clamp(pitch, 0f, 40f) * 0.5f, 0, 0);
        }
    }
}
