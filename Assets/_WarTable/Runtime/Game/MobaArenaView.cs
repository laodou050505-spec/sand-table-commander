using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// MOBA 策略沙盘运行时视图：同步防御箭楼与主堡血量/拒马加固/坍塌废墟、塔顶巨弩转向与火焰弩箭弹道、
    /// 中央古战场战旗升降变色以及河道双战备补给营显隐。
    /// </summary>
    public class MobaArenaView : MonoBehaviour
    {
        [Serializable]
        public class StructVisual
        {
            public string id;
            public Transform root;
            public GameObject intactGroup, rubbleGroup, shieldDome;
            public Transform hpBarRoot, hpBarFill, turretPivot;
            public Renderer hpFillRenderer;
            public ParticleSystem hitBurst, destroyBurst;
            [HideInInspector] public float fillBaseScaleX = 1f;
            [HideInInspector] public Transform shieldBadge;
            [HideInInspector] public float shieldBadgeBaseY;
            [HideInInspector] public Transform keepShieldHalo;
            [HideInInspector] public Transform coreCrystal;
            [HideInInspector] public float coreCrystalBaseY;
            [HideInInspector] public float lastRatio = -1f;
            [HideInInspector] public bool lastAlive = true, lastShield = true, stateInit, hpBarSlimmed;
        }

        [Serializable]
        public class RuneVisual
        {
            public string id;
            public Transform propGroup;
            public Vector3 restLocalPos;
        }

        class ActiveBolt
        {
            public GameObject go;
            public int team;
            public Vector3 from, to;
            public float age, duration;
        }

        public List<StructVisual> structures = new();
        public Renderer altarRingRenderer;
        public Transform altarBanner;
        public Renderer altarBannerRenderer;
        public float altarBannerBaseY = 0.036f;
        public float altarBannerTopY = 0.068f;
        public List<RuneVisual> runes = new();
        public Material beamOursMat, beamFoeMat;
        public Material boltWoodMat, boltSteelMat, boltFireMat;
        [HideInInspector] public HitFx hitFx;

        readonly Dictionary<string, StructVisual> byId = new();
        readonly List<ActiveBolt> bolts = new();
        readonly Stack<GameObject> boltPool0 = new(), boltPool1 = new();
        readonly Dictionary<string, bool> lastRuneActive = new();
        MaterialPropertyBlock hpMpb;
        MaterialPropertyBlock altarMpb;
        Material shieldBadgeQuadMat, shieldSealBlueMat, shieldSealRedMat, crystalBlueMat, crystalRedMat, keepStoneRingMat;
        Texture2D shieldBadgeTex, alchemySealTex, landmarkBgTex, landmarkBorderTex;
        Sprite landmarkBgSprite, landmarkBorderSprite;
        Mesh facetCrystalMainMesh, facetCrystalSubMesh, sealQuadMesh;
        Material boltTailBlueMat, boltTailRedMat;
        Texture2D boltTailTex;
        Mesh boltHeadMesh, boltTailMesh;
        Camera cachedMainCam;
        int lastAltarOwner = -99;
        float lastAltarAbsP = -1f;
        float animTime;
        float arenaCombatElapsed;

        class LandmarkTag
        {
            public GameObject root;
            public RectTransform rt, borderRt, bgRt, txtRt;
            public Image bg, border;
            public Text text;
            public string lastText = "";
            public Color lastBg = Color.clear;
            public float lastWidth = -1f;
        }
        readonly Dictionary<string, LandmarkTag> landmarks = new();
        /// <summary>暂停菜单、结算板或封面激活期间强制隐藏所有沙盘 3D 地标牌，避免透视穿透前景菜单。</summary>
        public bool HideLandmarksOverlay;

        /// <summary>供外部界面切换时立即清理所有地标牌。</summary>
        public void ClearLandmarks() => HideAllLandmarks();

        void Awake() => IndexStructures();

        void OnDestroy()
        {
            if (shieldBadgeTex) Destroy(shieldBadgeTex);
            if (alchemySealTex) Destroy(alchemySealTex);
            if (landmarkBgTex) Destroy(landmarkBgTex);
            if (landmarkBorderTex) Destroy(landmarkBorderTex);
            if (landmarkBgSprite) Destroy(landmarkBgSprite);
            if (landmarkBorderSprite) Destroy(landmarkBorderSprite);
            if (boltTailTex) Destroy(boltTailTex);
            if (facetCrystalMainMesh) Destroy(facetCrystalMainMesh);
            if (facetCrystalSubMesh) Destroy(facetCrystalSubMesh);
            if (sealQuadMesh) Destroy(sealQuadMesh);
            if (boltHeadMesh) Destroy(boltHeadMesh);
            if (boltTailMesh) Destroy(boltTailMesh);
            if (shieldBadgeQuadMat) Destroy(shieldBadgeQuadMat);
            if (shieldSealBlueMat) Destroy(shieldSealBlueMat);
            if (shieldSealRedMat) Destroy(shieldSealRedMat);
            if (crystalBlueMat) Destroy(crystalBlueMat);
            if (crystalRedMat) Destroy(crystalRedMat);
            if (keepStoneRingMat) Destroy(keepStoneRingMat);
            if (boltTailBlueMat) Destroy(boltTailBlueMat);
            if (boltTailRedMat) Destroy(boltTailRedMat);
        }

        void IndexStructures()
        {
            EnsureArenaVisualAssets();
            byId.Clear();
            foreach (var sv in structures)
            {
                if (sv == null || string.IsNullOrEmpty(sv.id)) continue;
                if (sv.hpBarFill && sv.fillBaseScaleX == 1f) sv.fillBaseScaleX = sv.hpBarFill.localScale.x;
                EnsureShieldBadge(sv);
                byId[sv.id] = sv;
            }
        }

        void EnsureArenaVisualAssets()
        {
            if (keepStoneRingMat) return;
            var shMini = Shader.Find("WarTable/StylizedMini") ?? Shader.Find("WarTable/MiniLit") ?? Shader.Find("Universal Render Pipeline/Lit");
            var shSoft = Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
            var shCov = Shader.Find("WarTable/CoverUnlit") ?? Shader.Find("Sprites/Default");

            keepStoneRingMat = new Material(shMini) { name = "M_KeepStoneTrim", enableInstancing = true };
            if (keepStoneRingMat.HasProperty("_BaseColor")) keepStoneRingMat.SetColor("_BaseColor", new Color(0.32f, 0.34f, 0.39f));
            if (keepStoneRingMat.HasProperty("_ShadowColor")) keepStoneRingMat.SetColor("_ShadowColor", new Color(0.15f, 0.17f, 0.23f));
            if (keepStoneRingMat.HasProperty("_Gloss")) keepStoneRingMat.SetFloat("_Gloss", 0.28f);
            if (keepStoneRingMat.HasProperty("_RimColor")) keepStoneRingMat.SetColor("_RimColor", new Color(0.84f, 0.72f, 0.42f));
            if (keepStoneRingMat.HasProperty("_RimStrength")) keepStoneRingMat.SetFloat("_RimStrength", 0.24f);

            Material MakeCrystalMat(string mName, Color col, Color shadow, Color emis, Color rim)
            {
                var m = new Material(shMini) { name = mName, enableInstancing = true };
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
                if (m.HasProperty("_ShadowColor")) m.SetColor("_ShadowColor", shadow);
                if (m.HasProperty("_WarmLightTint")) m.SetColor("_WarmLightTint", new Color(0.98f, 1f, 1f));
                if (m.HasProperty("_Gloss")) m.SetFloat("_Gloss", 0.92f);
                if (m.HasProperty("_GlossSize")) m.SetFloat("_GlossSize", 48f);
                if (m.HasProperty("_DryBrushStrength")) m.SetFloat("_DryBrushStrength", 0.34f);
                if (m.HasProperty("_DryBrushColor")) m.SetColor("_DryBrushColor", Color.white);
                if (m.HasProperty("_RimColor")) m.SetColor("_RimColor", rim);
                if (m.HasProperty("_RimStrength")) m.SetFloat("_RimStrength", 0.88f);
                if (m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor", emis);
                if (m.HasProperty("_Ambient")) m.SetFloat("_Ambient", 0.72f);
                return m;
            }
            if (BoardLook.Grim)
            {
                // 12-08 战锤写实：去掉“玩具水晶”——暗黑曜石晶核，只在裂隙里透一点幽蓝 / 余烬符文光
                crystalBlueMat = MakeCrystalMat("M_KeepCrystalBlue", new Color(0.10f, 0.115f, 0.15f), new Color(0.03f, 0.035f, 0.05f),
                    new Color(0.05f, 0.12f, 0.26f), new Color(0.40f, 0.46f, 0.54f));
                crystalRedMat = MakeCrystalMat("M_KeepCrystalRed", new Color(0.15f, 0.08f, 0.07f), new Color(0.05f, 0.025f, 0.02f),
                    new Color(0.30f, 0.07f, 0.02f), new Color(0.52f, 0.38f, 0.30f));
                foreach (var cm in new[] { crystalBlueMat, crystalRedMat })
                {
                    if (cm.HasProperty("_MetalBoost")) cm.SetFloat("_MetalBoost", 0f);   // 灰蓝黑曜石别被识别成“银钢”打满高光
                    if (cm.HasProperty("_Gloss")) cm.SetFloat("_Gloss", 0.45f);
                    if (cm.HasProperty("_RimStrength")) cm.SetFloat("_RimStrength", 0.3f);
                    if (cm.HasProperty("_DryBrushStrength")) cm.SetFloat("_DryBrushStrength", 0.1f);
                    if (cm.HasProperty("_Ambient")) cm.SetFloat("_Ambient", 0.5f);
                }
            }
            else
            {
                crystalBlueMat = MakeCrystalMat("M_KeepCrystalBlue", new Color(0.26f, 0.78f, 1.0f), new Color(0.08f, 0.24f, 0.56f),
                    new Color(0.16f, 0.50f, 0.92f), new Color(0.82f, 0.98f, 1f));
                crystalRedMat = MakeCrystalMat("M_KeepCrystalRed", new Color(1.0f, 0.34f, 0.20f), new Color(0.46f, 0.08f, 0.09f),
                    new Color(0.55f, 0.14f, 0.08f), new Color(1.0f, 0.78f, 0.46f));
            }

            alchemySealTex = BuildAlchemySealTexture(256);
            shieldBadgeTex = BuildShieldBadgeTexture(128);
            landmarkBgTex = BuildLandmarkTagTex(256, 64, isBorder: false);
            landmarkBorderTex = BuildLandmarkTagTex(256, 64, isBorder: true);
            landmarkBgSprite = Sprite.Create(landmarkBgTex, new Rect(0, 0, 256, 64), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(24f, 12f, 24f, 12f));
            landmarkBorderSprite = Sprite.Create(landmarkBorderTex, new Rect(0, 0, 256, 64), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(24f, 12f, 24f, 12f));

            Material MakeSealMat(string mName, Color col)
            {
                var m = new Material(shSoft) { name = mName, enableInstancing = true, renderQueue = 3090 };
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", alchemySealTex);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
                if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.One);
                return m;
            }
            shieldSealBlueMat = MakeSealMat("M_KeepShieldSealBlue", BoardLook.Grim ? new Color(0.30f, 0.44f, 0.62f, 0.5f) : new Color(0.32f, 0.78f, 1.0f, 0.78f));
            shieldSealRedMat = MakeSealMat("M_KeepShieldSealRed", BoardLook.Grim ? new Color(0.70f, 0.30f, 0.14f, 0.5f) : new Color(1.0f, 0.42f, 0.20f, 0.78f));

            shieldBadgeQuadMat = new Material(shCov) { name = "M_MobaShieldBadge", renderQueue = 3120 };
            if (shieldBadgeQuadMat.HasProperty("_BaseMap")) shieldBadgeQuadMat.SetTexture("_BaseMap", shieldBadgeTex);
            if (shieldBadgeQuadMat.HasProperty("_MainTex")) shieldBadgeQuadMat.SetTexture("_MainTex", shieldBadgeTex);
            if (shieldBadgeQuadMat.HasProperty("_BaseColor")) shieldBadgeQuadMat.SetColor("_BaseColor", Color.white);
            if (shieldBadgeQuadMat.HasProperty("_SrcBlend")) shieldBadgeQuadMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (shieldBadgeQuadMat.HasProperty("_DstBlend")) shieldBadgeQuadMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);

            float Y = BoardMap.Yard;
            facetCrystalMainMesh = BuildFacetedCrystalMesh(0.76f * Y, 1.85f * Y);
            facetCrystalSubMesh = BuildFacetedCrystalMesh(0.30f * Y, 0.78f * Y);
            sealQuadMesh = new Mesh { name = "MobaHorizontalQuad" };
            sealQuadMesh.vertices = new[] { new Vector3(-0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, -0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(-0.5f, 0f, 0.5f) };
            sealQuadMesh.uv = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) };
            sealQuadMesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            sealQuadMesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            sealQuadMesh.RecalculateNormals();
            sealQuadMesh.RecalculateBounds();
        }

        void EnsureShieldBadge(StructVisual sv)
        {
            EnsureArenaVisualAssets();
            float Y = BoardMap.Yard;

            // 1. 升级护盾盾徽为精绘单 Quad 纹章盾（替换 4 个立方体硬拼块），并将过粗建筑血条压细至更精致比例
            if (sv.hpBarRoot)
            {
                if (!sv.hpBarSlimmed)
                {
                    sv.hpBarSlimmed = true;
                    var hs = sv.hpBarRoot.localScale;
                    sv.hpBarRoot.localScale = new Vector3(hs.x, hs.y * 0.72f, hs.z);
                }
                if (!sv.shieldBadge)
                {
                    var existing = sv.hpBarRoot.Find("ShieldBadge");
                    sv.shieldBadge = existing ? existing : new GameObject("ShieldBadge").transform;
                    if (!existing) sv.shieldBadge.SetParent(sv.hpBarRoot, false);
                }
                sv.shieldBadgeBaseY = 0.92f * Y;
                sv.shieldBadge.localPosition = new Vector3(0f, sv.shieldBadgeBaseY, 0f);
                if (!sv.shieldBadge.Find("EmblemQuad"))
                {
                    for (int i = sv.shieldBadge.childCount - 1; i >= 0; i--)
                        DestroyImmediate(sv.shieldBadge.GetChild(i).gameObject);
                    var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    var col = q.GetComponent<Collider>(); if (col) DestroyImmediate(col);
                    q.name = "EmblemQuad";
                    q.transform.SetParent(sv.shieldBadge, false);
                    q.transform.localScale = new Vector3(1.55f * Y, 1.55f * Y, 1f);
                    var r = q.GetComponent<MeshRenderer>();
                    if (r) { r.sharedMaterial = shieldBadgeQuadMat; r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; }
                }
            }

            // 2. 如果是主堡（crystal_0 / crystal_1）：重修底座圆环、替换粗糙方块护盾圈为炼金圣印，并雕琢圣辉核心晶簇
            bool isKeep = sv.id != null && sv.id.StartsWith("crystal");
            if (!isKeep) return;
            bool isBlue = sv.id.EndsWith("_0");
            Material cryMat = isBlue ? crystalBlueMat : crystalRedMat;
            Material sealMat = isBlue ? shieldSealBlueMat : shieldSealRedMat;

            if (sv.intactGroup)
            {
                var ringT = sv.intactGroup.transform.Find("KeepGoldRing");
                if (ringT)
                {
                    ringT.localPosition = new Vector3(0f, 1.16f * Y, 0f);
                    ringT.localScale = new Vector3(5.6f, 0.07f, 5.6f) * Y;
                    var rr = ringT.GetComponent<MeshRenderer>();
                    if (rr) rr.sharedMaterial = keepStoneRingMat;
                }

                // 圣辉核心晶簇：主晶柱 + 4 枚倾斜护卫副晶 + 底盘微型聚能圣印
                var cryRoot = sv.intactGroup.transform.Find("KeepCoreCrystal");
                if (!cryRoot)
                {
                    cryRoot = new GameObject("KeepCoreCrystal").transform;
                    cryRoot.SetParent(sv.intactGroup.transform, false);
                    sv.coreCrystalBaseY = 5.30f * Y;
                    cryRoot.localPosition = new Vector3(0f, sv.coreCrystalBaseY, 0f);

                    var mainC = AddCrystalMesh(cryRoot, "MainSpire", facetCrystalMainMesh, cryMat, Vector3.zero, Quaternion.identity, Vector3.one);
                    for (int k = 0; k < 4; k++)
                    {
                        float ang = k * 90f + 45f;
                        Quaternion rot = Quaternion.Euler(0f, ang, 0f) * Quaternion.Euler(22f, 0f, 0f);
                        Vector3 off = Quaternion.Euler(0f, ang, 0f) * new Vector3(0f, -0.35f * Y, 0.62f * Y);
                        AddCrystalMesh(cryRoot, "Shard_" + k, facetCrystalSubMesh, cryMat, off, rot, Vector3.one);
                    }
                    var baseAura = new GameObject("CrystalBaseSeal");
                    baseAura.transform.SetParent(cryRoot, false);
                    baseAura.transform.localPosition = new Vector3(0f, -0.78f * Y, 0f);
                    baseAura.transform.localScale = new Vector3(3.4f * Y, 1f, 3.4f * Y);
                    baseAura.AddComponent<MeshFilter>().sharedMesh = sealQuadMesh;
                    var br = baseAura.AddComponent<MeshRenderer>();
                    br.sharedMaterial = sealMat; br.shadowCastingMode = ShadowCastingMode.Off; br.receiveShadows = false;
                }
                else
                {
                    sv.coreCrystalBaseY = cryRoot.localPosition.y;
                }
                sv.coreCrystal = cryRoot;
            }

            if (sv.root)
            {
                if (!sv.keepShieldHalo)
                    sv.keepShieldHalo = sv.root.Find("KeepShieldHalo");
                if (!sv.keepShieldHalo)
                {
                    var halo = new GameObject("KeepShieldHalo").transform;
                    halo.SetParent(sv.root, false);
                    halo.localPosition = new Vector3(0f, 2.3f * Y, 0f);
                    sv.keepShieldHalo = halo;
                }
                // 若仍是旧版 8 个方块积木，则全部替换为贴地炼金圣印 + 4 枚精巧八面悬浮符文棱晶
                if (!sv.keepShieldHalo.Find("RuneSealDisc"))
                {
                    for (int i = sv.keepShieldHalo.childCount - 1; i >= 0; i--)
                        DestroyImmediate(sv.keepShieldHalo.GetChild(i).gameObject);

                    var sealObj = new GameObject("RuneSealDisc");
                    sealObj.transform.SetParent(sv.keepShieldHalo, false);
                    sealObj.transform.localPosition = new Vector3(0f, -1.06f * Y, 0f);
                    sealObj.transform.localScale = new Vector3(11.4f * Y, 1f, 11.4f * Y);
                    sealObj.AddComponent<MeshFilter>().sharedMesh = sealQuadMesh;
                    var sr = sealObj.AddComponent<MeshRenderer>();
                    sr.sharedMaterial = sealMat; sr.shadowCastingMode = ShadowCastingMode.Off; sr.receiveShadows = false;

                    for (int i = 0; i < 4; i++)
                    {
                        float a = (i * 90f + 45f) * Mathf.Deg2Rad;
                        Vector3 pos = new Vector3(Mathf.Cos(a) * 5.1f * Y, 0.75f * Y, Mathf.Sin(a) * 5.1f * Y);
                        AddCrystalMesh(sv.keepShieldHalo, "RuneNode_" + i, facetCrystalSubMesh, cryMat, pos, Quaternion.Euler(0f, -i * 90f, 0f), Vector3.one * 0.85f);
                    }
                }
            }
        }

        static Transform AddCrystalMesh(Transform parent, string name, Mesh mesh, Material mat, Vector3 lp, Quaternion rot, Vector3 scale)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = lp;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        static Mesh BuildFacetedCrystalMesh(float r, float h)
        {
            // 八面上下硬棱宝石晶簇：分离三角形顶点以生成锐利平面高光切面
            const int N = 8;
            var verts = new List<Vector3>(N * 4 * 3);
            var uvs = new List<Vector2>(N * 4 * 3);
            var tris = new List<int>(N * 4 * 3);

            Vector3 top = new(0f, h, 0f);
            Vector3 bot = new(0f, -h * 0.42f, 0f);
            Vector3[] upRing = new Vector3[N];
            Vector3[] loRing = new Vector3[N];
            for (int i = 0; i < N; i++)
            {
                float a = i * (Mathf.PI * 2f / N);
                float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                upRing[i] = new Vector3(cs * r, h * 0.34f, sn * r);
                loRing[i] = new Vector3(cs * r * 0.78f, -h * 0.14f, sn * r * 0.78f);
            }

            void AddTri(Vector3 a, Vector3 b, Vector3 c, float uvY)
            {
                int k = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);
                uvs.Add(new Vector2(0.5f, uvY)); uvs.Add(new Vector2(0.2f, 0.5f)); uvs.Add(new Vector2(0.8f, 0.5f));
                tris.Add(k); tris.Add(k + 1); tris.Add(k + 2);
            }

            for (int i = 0; i < N; i++)
            {
                int j = (i + 1) & (N - 1);
                AddTri(top, upRing[j], upRing[i], 0.95f);
                AddTri(upRing[i], upRing[j], loRing[j], 0.6f);
                AddTri(upRing[i], loRing[j], loRing[i], 0.4f);
                AddTri(bot, loRing[i], loRing[j], 0.05f);
            }

            var m = new Mesh { name = "MobaFacetedCrystal" };
            m.SetVertices(verts);
            m.SetUVs(0, uvs);
            m.SetTriangles(tris, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static Texture2D BuildAlchemySealTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[size * size];

            static float DistSeg(float px0, float py0, float ax, float ay, float bx, float by)
            {
                float vx = bx - ax, vy = by - ay;
                float l2 = vx * vx + vy * vy;
                float t = l2 > 1e-6f ? Mathf.Clamp01(((px0 - ax) * vx + (py0 - ay) * vy) / l2) : 0f;
                float dx = px0 - (ax + vx * t), dy = py0 - (ay + vy * t);
                return Mathf.Sqrt(dx * dx + dy * dy);
            }

            Vector2[] octA = new Vector2[4];
            Vector2[] octB = new Vector2[4];
            for (int k = 0; k < 4; k++)
            {
                float a0 = k * Mathf.PI * 0.5f;
                float a1 = a0 + Mathf.PI * 0.25f;
                octA[k] = new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * 0.80f;
                octB[k] = new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * 0.80f;
            }

            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    if (r > 0.99f) { px[y * size + x] = Color.clear; continue; }

                    float outerRing = Mathf.Exp(-Mathf.Pow((r - 0.88f) * 32f, 2f));
                    float innerRing = Mathf.Exp(-Mathf.Pow((r - 0.80f) * 44f, 2f)) * 0.85f;
                    float coreRing = Mathf.Exp(-Mathf.Pow((r - 0.54f) * 36f, 2f)) * 0.72f;
                    float glowHalo = Mathf.Exp(-Mathf.Pow((r - 0.84f) * 7.5f, 2f)) * 0.24f;

                    float ang = Mathf.Atan2(v, u);
                    float ticks = (r > 0.80f && r < 0.88f) ? Mathf.Pow(Mathf.Clamp01(Mathf.Cos(ang * 24f)), 8f) * 0.75f : 0f;

                    float star = 0f;
                    for (int k = 0; k < 4; k++)
                    {
                        int n = (k + 1) & 3;
                        star = Mathf.Max(star, Mathf.Exp(-Mathf.Pow(DistSeg(u, v, octA[k].x, octA[k].y, octA[n].x, octA[n].y) * 52f, 2f)) * 0.65f);
                        star = Mathf.Max(star, Mathf.Exp(-Mathf.Pow(DistSeg(u, v, octB[k].x, octB[k].y, octB[n].x, octB[n].y) * 52f, 2f)) * 0.65f);
                    }

                    float a = Mathf.Clamp01(Mathf.Max(outerRing, Mathf.Max(innerRing, Mathf.Max(coreRing, Mathf.Max(ticks, star)))) + glowHalo);
                    px[y * size + x] = a > 0.005f ? new Color(1f, 1f, 1f, a) : Color.clear;
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildLandmarkTagTex(int w, int h, bool isBorder)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[w * h];
            float aspect = w / (float)h;
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w * 2f - 1f;
                    float au = Mathf.Abs(u), av = Mathf.Abs(v);
                    float sdf = Mathf.Min(Mathf.Min((1f - au) * aspect, 1f - av), ((1f - au) * aspect + (1f - av)) * 0.72f - 0.24f);
                    if (sdf < 0f) { px[y * w + x] = Color.clear; continue; }
                    if (isBorder)
                    {
                        float rim = Mathf.Clamp01(1f - Mathf.Abs(sdf - 0.045f) * 32f);
                        px[y * w + x] = rim > 0.01f ? new Color(1f, 0.98f, 0.90f, rim) : Color.clear;
                    }
                    else
                    {
                        float mask = Mathf.Clamp01(sdf * 36f);
                        float grad = Mathf.Lerp(0.84f, 1.08f, (v + 1f) * 0.5f);
                        px[y * w + x] = new Color(grad, grad, grad, mask);
                    }
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }

        static Texture2D BuildShieldBadgeTexture(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f;
                    float au = Mathf.Abs(u);
                    // 欧式纹章盾廓形：上圆肩宽 0.68，下方渐收至尖底
                    float maxW = v > 0.1f ? 0.68f * (1f - 0.14f * Mathf.Pow(Mathf.Clamp01((v - 0.1f) / 0.7f), 2f))
                               : Mathf.Lerp(0.68f, 0.04f, Mathf.Pow(Mathf.Clamp01((0.1f - v) / 0.88f), 1.35f));
                    float dSide = au - maxW;
                    float dTop = v - (0.74f - 0.10f * au * au);
                    float dBot = (-0.78f) - v;
                    float sdf = Mathf.Max(dSide, Mathf.Max(dTop, dBot));
                    float mask = Mathf.Clamp01((-sdf) * 24f);
                    if (mask <= 0.01f) { px[y * size + x] = Color.clear; continue; }

                    bool isRim = sdf > -0.14f;
                    float cross = Mathf.Max(
                        Mathf.Clamp01((0.08f - au) * 32f) * Mathf.Clamp01((0.44f - Mathf.Abs(v + 0.04f)) * 20f),
                        Mathf.Clamp01((0.075f - Mathf.Abs(v - 0.10f)) * 32f) * Mathf.Clamp01((0.36f - au) * 20f));
                    Color gold = Color.Lerp(new Color(0.84f, 0.64f, 0.22f, 1f), new Color(1f, 0.90f, 0.48f, 1f), Mathf.Clamp01(0.5f + v * 0.5f));
                    Color blue = Color.Lerp(new Color(0.10f, 0.28f, 0.58f, 1f), new Color(0.24f, 0.58f, 0.94f, 1f), Mathf.Clamp01(0.5f + v * 0.5f));
                    Color c = isRim ? gold : Color.Lerp(blue, gold, cross);
                    c.a = mask;
                    px[y * size + x] = c;
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }

        void OnDisable() => HideAllLandmarks();

        void HideAllLandmarks()
        {
            foreach (var kv in landmarks)
                if (kv.Value.root && kv.Value.root.activeSelf) kv.Value.root.SetActive(false);
        }

        /// <summary>战局重置或截图收尾时还原全部箭楼/主堡/战旗高台/补给营初始完好状态。</summary>
        public void ResetArena()
        {
            if (byId.Count != structures.Count) IndexStructures();
            foreach (var b in bolts)
            {
                if (!b.go) continue;
                b.go.SetActive(false);
                (b.team == 0 ? boltPool0 : boltPool1).Push(b.go);
            }
            bolts.Clear();
            lastAltarOwner = -99; lastAltarAbsP = -1f;
            arenaCombatElapsed = 0f;
            lastRuneActive.Clear();
            HideAllLandmarks();

            foreach (var sv in structures)
            {
                if (sv == null) continue;
                if (sv.intactGroup) sv.intactGroup.SetActive(true);
                if (sv.rubbleGroup) sv.rubbleGroup.SetActive(false);
                bool hasReinforce = sv.id != null && (sv.id.StartsWith("crystal") || sv.id.EndsWith("2"));
                if (sv.shieldDome) sv.shieldDome.SetActive(hasReinforce);
                if (sv.hpBarRoot) sv.hpBarRoot.gameObject.SetActive(false);
                if (sv.shieldBadge) sv.shieldBadge.gameObject.SetActive(hasReinforce);
                if (sv.keepShieldHalo) sv.keepShieldHalo.gameObject.SetActive(hasReinforce);
                sv.stateInit = false; sv.lastRatio = -1f;
                sv.lastAlive = true; sv.lastShield = hasReinforce;
                SetBarVisual(sv, 1f);
            }
            UpdateAltarVisual(-1, 0.0);
            foreach (var rv in runes)
                if (rv != null && rv.propGroup) { rv.propGroup.gameObject.SetActive(true); rv.propGroup.localPosition = rv.restLocalPos; }
        }

        /// <summary>同步模拟层每帧事件：巨弩转向与火焰弩箭飞行、建筑受击坍塌、战旗升降与补给显隐。</summary>
        public void SyncFromSim(MobaState moba, List<BattleEvent> events, float dt)
        {
            if (moba == null) return;
            if (byId.Count != structures.Count) IndexStructures();
            animTime += dt;
            arenaCombatElapsed += dt;

            // 1) 更新并对象池回收空中飞行的火焰巨弩箭（消除 CreatePrimitive/DestroyImmediate GC 抖动）
            for (int i = bolts.Count - 1; i >= 0; i--)
            {
                var ab = bolts[i];
                ab.age += dt;
                float u = ab.duration > 1e-4f ? ab.age / ab.duration : 1f;
                if (u >= 1f)
                {
                    if (!hitFx) hitFx = FindAnyObjectByType<HitFx>();
                    if (hitFx)
                    {
                        float kScale = transform.lossyScale.x > 1e-4f ? transform.lossyScale.x / BoardMap.BoardScale : 1f;
                        hitFx.BurstBoltHit(transform.TransformPoint(ab.to), ab.team == 0, kScale);
                    }
                    if (ab.go)
                    {
                        ab.go.SetActive(false);
                        (ab.team == 0 ? boltPool0 : boltPool1).Push(ab.go);
                    }
                    bolts.RemoveAt(i);
                }
                else if (ab.go)
                {
                    UpdateBoltTransform(ab, u);
                }
            }

            if (events != null)
            {
                foreach (var e in events)
                {
                    if (e is TowerShotEvent ts)
                        SpawnBolt(ts);
                    else if (e is StructureHitEvent sh && byId.TryGetValue(sh.StructureId, out var sv))
                    {
                        if (sv.hitBurst && !sh.Destroyed) sv.hitBurst.Play();
                        if (sh.Destroyed && sv.destroyBurst) sv.destroyBurst.Play();
                    }
                }
            }

            ApplySnapshot(moba);
        }

        /// <summary>按实时模拟快照同步外观（状态与血量带脏缓存检查，避免每帧无谓 SetActive 与材质刷新）。</summary>
        public void ApplySnapshot(MobaState moba, Transform eye = null)
        {
            if (moba == null) return;
            if (byId.Count != structures.Count) IndexStructures();
            if (!eye)
            {
                var cam = FlyCam.On && FlyCam.Cam ? FlyCam.Cam : (cachedMainCam ? cachedMainCam : (cachedMainCam = Camera.main));
                if (cam) eye = cam.transform;
            }

            foreach (var st in moba.Structures)
            {
                if (!byId.TryGetValue(st.Id, out var sv)) continue;
                bool alive = !st.Destroyed;
                bool fogVis = st.Team == 0 || !moba.Fog.Initialized || moba.Fog.IsPointVisible(0, st.Cx, st.Cz);
                bool shielded = alive && st.Shielded(moba);
                if (!sv.stateInit || sv.lastAlive != alive)
                {
                    sv.lastAlive = alive;
                    if (sv.intactGroup) sv.intactGroup.SetActive(alive);
                    if (sv.rubbleGroup) sv.rubbleGroup.SetActive(!alive);
                }
                if (sv.hpBarRoot && sv.hpBarRoot.gameObject.activeSelf != (alive && fogVis))
                    sv.hpBarRoot.gameObject.SetActive(alive && fogVis);
                if (!sv.stateInit || sv.lastShield != shielded)
                {
                    sv.lastShield = shielded;
                    if (sv.shieldDome) sv.shieldDome.SetActive(shielded);
                    if (sv.shieldBadge) sv.shieldBadge.gameObject.SetActive(shielded);
                    if (sv.keepShieldHalo) sv.keepShieldHalo.gameObject.SetActive(shielded);
                }

                if (alive && fogVis && sv.hpBarRoot && eye)
                {
                    var dir = eye.position - sv.hpBarRoot.position;
                    if (dir.sqrMagnitude > 1e-6f)
                        sv.hpBarRoot.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
                }
                if (shielded && sv.shieldBadge)
                {
                    float bob = Mathf.Sin(animTime * 3.0f) * (0.12f * BoardMap.Yard);
                    var lp = sv.shieldBadge.localPosition;
                    sv.shieldBadge.localPosition = new Vector3(lp.x, sv.shieldBadgeBaseY + bob, lp.z);
                }
                if (shielded && sv.keepShieldHalo)
                    sv.keepShieldHalo.Rotate(0f, 18f * Time.deltaTime, 0f, Space.Self);
                if (alive && sv.coreCrystal)
                {
                    float Y = BoardMap.Yard;
                    float hoverY = sv.coreCrystalBaseY + Mathf.Sin(animTime * 2.2f) * (0.22f * Y);
                    var lp = sv.coreCrystal.localPosition;
                    sv.coreCrystal.localPosition = new Vector3(lp.x, hoverY, lp.z);
                    sv.coreCrystal.localRotation = Quaternion.Euler(0f, animTime * 28f, 0f);
                }
                float ratio = st.MaxHp > 0 ? Mathf.Clamp01((float)(st.Hp / st.MaxHp)) : 0f;
                if (!sv.stateInit || Mathf.Abs(ratio - sv.lastRatio) > 0.004f)
                {
                    sv.lastRatio = ratio;
                    SetBarVisual(sv, ratio);
                }
                sv.stateInit = true;
            }

            UpdateAltarVisual(moba.Altar.Owner, moba.Altar.Progress);

            // 东西哨塔节点：轻 RTS 下常驻显示东西矿脉/伐木哨塔标识，不再因神符消失而隐藏
            for (int i = 0; i < runes.Count; i++)
            {
                var rv = runes[i];
                if (rv == null || !rv.propGroup) continue;
                if (!rv.propGroup.gameObject.activeSelf) rv.propGroup.gameObject.SetActive(true);
                float sway = Mathf.Sin(animTime * 2.0f + i * 1.4f) * 3.5f;
                rv.propGroup.localPosition = rv.restLocalPos;
                rv.propGroup.localRotation = Quaternion.Euler(0f, sway, 0f);
            }

            UpdateLandmarks(moba, eye);
        }

        LandmarkTag GetLandmark(string key)
        {
            if (landmarks.TryGetValue(key, out var tag)) return tag;
            EnsureArenaVisualAssets();
            var go = new GameObject("Landmark_" + key);
            go.transform.SetParent(transform, false);
            var cv = go.AddComponent<Canvas>();
            cv.renderMode = RenderMode.WorldSpace;
            cv.sortingOrder = 32;
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(220f, 38f);

            var mat = BattleHUD.CreateUIMaterial(false);
            var font = BattleHUD.LoadUIFont();

            var bgGo = new GameObject("Bg");
            var bgrt = bgGo.AddComponent<RectTransform>();
            bgrt.SetParent(rt, false);
            bgrt.sizeDelta = new Vector2(220f, 38f);
            var bg = bgGo.AddComponent<Image>();
            bg.sprite = landmarkBgSprite;
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.06f, 0.09f, 0.16f, 0.84f);
            bg.material = mat;
            bg.raycastTarget = false;

            var borderGo = new GameObject("Border");
            var brt = borderGo.AddComponent<RectTransform>();
            brt.SetParent(rt, false);
            brt.sizeDelta = new Vector2(220f, 38f);
            var border = borderGo.AddComponent<Image>();
            border.sprite = landmarkBorderSprite;
            border.type = Image.Type.Sliced;
            border.color = new Color(0.89f, 0.74f, 0.44f, 0.94f);
            border.material = mat;
            border.raycastTarget = false;

            var txtGo = new GameObject("Text");
            var trt = txtGo.AddComponent<RectTransform>();
            trt.SetParent(rt, false);
            trt.sizeDelta = new Vector2(206f, 32f);
            var txt = txtGo.AddComponent<Text>();
            txt.font = font;
            txt.fontSize = 19;
            txt.color = new Color(0.97f, 0.94f, 0.86f, 1f);
            txt.alignment = TextAnchor.MiddleCenter;
            txt.material = mat;
            txt.raycastTarget = false;
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 13;
            txt.resizeTextMaxSize = 20;

            go.SetActive(false);
            tag = new LandmarkTag { root = go, rt = rt, borderRt = brt, bgRt = bgrt, txtRt = trt, bg = bg, border = border, text = txt, lastWidth = 220f };
            landmarks[key] = tag;
            return tag;
        }

        void SetLandmark(string key, Vector3 worldPos, Transform eye, float scaleK, string label, Color bgCol, Color borderCol, float sizeMul = 1f, float width = 220f)
        {
            var tag = GetLandmark(key);
            if (!tag.root.activeSelf) tag.root.SetActive(true);
            if (Mathf.Abs(tag.lastWidth - width) > 0.5f)
            {
                tag.lastWidth = width;
                tag.rt.sizeDelta = new Vector2(width, 38f);
                tag.borderRt.sizeDelta = new Vector2(width, 38f);
                tag.bgRt.sizeDelta = new Vector2(width, 38f);
                tag.txtRt.sizeDelta = new Vector2(Mathf.Max(80f, width - 14f), 32f);
            }
            float parentScale = transform.lossyScale.x > 1e-4f ? transform.lossyScale.x : 1f;
            bool immersive = parentScale > 8f;
            float dist = eye ? Vector3.Distance(eye.position, worldPos) : 1.2f;
            float worldScale;
            if (immersive)
            {
                // 1:1 真人沉浸模式：父节点已放大 91.44 倍，此处按世界实际米制尺寸换算并除以 parentScale，彻底杜绝二次方撑爆遮天
                worldScale = 0.0072f * Mathf.Lerp(0.85f, 1.50f, Mathf.InverseLerp(8f, 65f, dist)) * sizeMul;
            }
            else
            {
                float baseScale = FlyCam.On ? 0.00046f : 0.00038f;
                float distK = FlyCam.On
                    ? Mathf.Lerp(0.62f, 1.08f, Mathf.InverseLerp(0.30f, 1.45f, dist))
                    : Mathf.Lerp(0.60f, 1.02f, Mathf.InverseLerp(0.28f, 0.85f, dist));
                worldScale = baseScale * scaleK * distK * sizeMul;
            }
            tag.root.transform.position = worldPos;
            if (eye)
            {
                var look = worldPos - eye.position;
                if (look.sqrMagnitude > 1e-5f) tag.root.transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
            }
            tag.rt.localScale = Vector3.one * (worldScale / parentScale);
            if (tag.lastText != label) { tag.lastText = label; tag.text.text = label; }
            if (tag.lastBg != bgCol) { tag.lastBg = bgCol; tag.bg.color = bgCol; tag.border.color = borderCol; }
        }

        void UpdateLandmarks(MobaState moba, Transform eye)
        {
            if (HideLandmarksOverlay || moba == null || !eye) { HideAllLandmarks(); return; }
            bool zh = Loc.Current == Loc.Lang.Zh;
            float scaleK = transform.lossyScale.x > 1e-4f ? transform.lossyScale.x / BoardMap.BoardScale : 1f;
            bool immersive = transform.lossyScale.x > 8f;
            var used = new HashSet<string>();

            // 1. 敌方红堡胜利目标牌（抬高到主堡旗牌上方，不与前线部队叠字）
            var redKeep = moba.KeepOf(1);
            if (redKeep != null && !redKeep.Destroyed && byId.TryGetValue(redKeep.Id, out var keepSv))
            {
                bool shielded = redKeep.Shielded(moba);
                Vector3 basePos = keepSv.hpBarRoot
                    ? keepSv.hpBarRoot.position
                    : transform.TransformPoint(new Vector3(-(float)redKeep.Cx, 8.8f, (float)redKeep.Cz) * BoardMap.Yard);
                Vector3 wp = basePos + Vector3.up * (immersive ? 3.2f : 0.056f * scaleK);
                string txt = shielded
                    ? (zh ? "敌红堡 · 盾(破2塔)" : "Red Keep · Shield")
                    : (zh ? "★ 破盾 · 攻红堡!" : "★ Break Red Keep!");
                Color bg = shielded ? new Color(0.26f, 0.08f, 0.07f, 0.84f) : new Color(0.32f, 0.20f, 0.04f, 0.88f);
                Color bd = shielded ? new Color(0.95f, 0.56f, 0.36f, 0.96f) : new Color(1.0f, 0.86f, 0.34f, 1f);
                SetLandmark("keep_1", wp, eye, scaleK, txt, bg, bd, 1.0f, 230f);
                used.Add("keep_1");
            }

            // 2. 3 处可争夺战略资源与视野哨塔地标牌（精简短字，归属靠底色直观分辨）
            for (int i = 0; i < moba.CapturePoints.Count; i++)
            {
                var cp = moba.CapturePoints[i];
                Vector3 wp;
                if (cp.Id == "center" && altarBanner)
                {
                    wp = altarBanner.position + Vector3.up * (immersive ? 1.8f : 0.032f * scaleK);
                }
                else
                {
                    string runeKey = cp.Id == "west" ? "haste" : "shield";
                    var rv = runes.Find(x => x != null && x.id == runeKey && x.propGroup);
                    wp = rv != null
                        ? rv.propGroup.parent.TransformPoint(rv.restLocalPos) + Vector3.up * (immersive ? 1.6f : 0.030f * scaleK)
                        : transform.TransformPoint(new Vector3(-(float)cp.Cx, 4.2f, (float)cp.Cz) * BoardMap.Yard);
                }

                string shortName = cp.Id == "center" ? (zh ? "圣泉" : "Sanctum")
                                 : cp.Id == "west" ? (zh ? "西矿" : "West")
                                 : (zh ? "东林" : "East");
                string txt;
                if (Math.Abs(cp.Progress) > 0.08 && cp.Owner < 0)
                    txt = zh ? $"{shortName} 争{(int)(Math.Abs(cp.Progress) * 100)}%" : $"{shortName} Cap {(int)(Math.Abs(cp.Progress) * 100)}%";
                else if (cp.Owner < 0)
                    txt = zh ? $"✦ {shortName} +{cp.IncomePerSec:F1}金" : $"✦ {shortName} +{cp.IncomePerSec:F1}G";
                else
                    txt = zh ? $"{shortName} +{cp.IncomePerSec:F1}金" : $"{shortName} +{cp.IncomePerSec:F1}G";

                Color bg = cp.Owner == 0 ? new Color(0.08f, 0.18f, 0.34f, 0.84f)
                         : cp.Owner == 1 ? new Color(0.28f, 0.08f, 0.07f, 0.84f)
                         : new Color(0.14f, 0.13f, 0.08f, 0.84f);
                Color bd = cp.Owner == 0 ? new Color(0.32f, 0.78f, 1.0f, 0.96f)
                         : cp.Owner == 1 ? new Color(1.0f, 0.42f, 0.32f, 0.96f)
                         : new Color(0.95f, 0.80f, 0.40f, 0.96f);
                string lmKey = cp.Id == "center" ? "altar" : ("cp_" + cp.Id);
                SetLandmark(lmKey, wp, eye, scaleK, txt, bg, bd,
                    cp.Id == "center" ? 0.86f : 0.72f,
                    cp.Id == "center" ? 188f : 172f);
                used.Add(lmKey);
            }

            // 3. 伏击草丛引导牌（仅布阵与开战前 6 秒贴草极简提示）
            if (arenaCombatElapsed <= 6f && moba.Bushes.Count > 0)
            {
                var bz = moba.Bushes.Find(b => b.Cx > 8.0 && b.Cz > 0.0) ?? moba.Bushes[0];
                Vector3 wp = transform.TransformPoint(new Vector3(-(float)bz.Cx, 2.5f, (float)bz.Cz) * BoardMap.Yard);
                SetLandmark("bush_hint", wp, eye, scaleK,
                    zh ? "草丛[潜]" : "Brush[STL]",
                    new Color(0.06f, 0.18f, 0.12f, 0.82f), new Color(0.36f, 0.86f, 0.56f, 0.94f), 0.62f, 132f);
                used.Add("bush_hint");
            }

            foreach (var kv in landmarks)
                if (!used.Contains(kv.Key) && kv.Value.root && kv.Value.root.activeSelf)
                    kv.Value.root.SetActive(false);
        }

        void SpawnBolt(TowerShotEvent ts)
        {
            var from = new Vector3(-(float)ts.FromX, (float)ts.FromY, (float)ts.FromZ) * BoardMap.Yard;
            var to = new Vector3(-(float)ts.ToX, (float)ts.ToY, (float)ts.ToZ) * BoardMap.Yard;
            var flat = to - from;
            float len = flat.magnitude;
            if (len < 1e-4f) return;

            // 让防御箭楼顶端的巨弩同步转向朝向目标
            if (!string.IsNullOrEmpty(ts.StructureId) && byId.TryGetValue(ts.StructureId, out var sv) && sv.turretPivot)
            {
                var xz = new Vector3(flat.x, 0f, flat.z);
                if (xz.sqrMagnitude > 1e-6f)
                    sv.turretPivot.localRotation = Quaternion.LookRotation(xz.normalized, Vector3.up);
                from = transform
                    ? transform.InverseTransformPoint(sv.turretPivot.position) + new Vector3(0f, 0.35f * BoardMap.Yard, 0f)
                    : sv.turretPivot.position + new Vector3(0f, 0.35f * BoardMap.Yard, 0f);
            }

            var pool = ts.Team == 0 ? boltPool0 : boltPool1;
            GameObject root = pool.Count > 0 ? pool.Pop() : null;
            if (!root)
            {
                EnsureBoltAssets();
                root = new GameObject($"MobaBallistaBolt_{ts.Team}");
                root.transform.SetParent(transform, false);

                // 实体中世纪尖锋火焰重弩箭（细木杆 + 四棱钢箭簇 + 十字渐变炽焰尾羽，告别粗糙方块）
                Material mWood = boltWoodMat ? boltWoodMat : (ts.Team == 0 ? beamOursMat : beamFoeMat);
                Material mSteel = boltSteelMat ? boltSteelMat : mWood;
                Material mTail = ts.Team == 0 ? boltTailBlueMat : boltTailRedMat;

                float Y = BoardMap.Yard;
                AddBoltPart(root.transform, "Shaft", PrimitiveType.Cylinder, mWood,
                    new Vector3(0f, 0f, -0.35f * Y), new Vector3(0.20f * Y, 1.25f * Y, 0.20f * Y), Quaternion.Euler(90f, 0f, 0f));

                var headGo = new GameObject("Head");
                headGo.transform.SetParent(root.transform, false);
                headGo.transform.localPosition = new Vector3(0f, 0f, 0.90f * Y);
                headGo.transform.localScale = new Vector3(0.36f * Y, 0.28f * Y, 0.85f * Y);
                headGo.AddComponent<MeshFilter>().sharedMesh = boltHeadMesh;
                var hr = headGo.AddComponent<MeshRenderer>();
                hr.shadowCastingMode = ShadowCastingMode.Off; hr.receiveShadows = false;
                if (mSteel) hr.sharedMaterial = mSteel;

                var tailGo = new GameObject("FireTail");
                tailGo.transform.SetParent(root.transform, false);
                tailGo.transform.localPosition = new Vector3(0f, 0f, -0.55f * Y);
                tailGo.transform.localScale = new Vector3(0.55f * Y, 0.55f * Y, 2.55f * Y);
                tailGo.AddComponent<MeshFilter>().sharedMesh = boltTailMesh;
                var tr = tailGo.AddComponent<MeshRenderer>();
                tr.shadowCastingMode = ShadowCastingMode.Off; tr.receiveShadows = false;
                if (mTail) tr.sharedMaterial = mTail;
            }
            if (!root.activeSelf) root.SetActive(true);

            var ab = new ActiveBolt { go = root, team = ts.Team, from = from, to = to, age = 0.095f, duration = 0.30f };
            UpdateBoltTransform(ab, ab.age / ab.duration);
            bolts.Add(ab);
        }

        void EnsureBoltAssets()
        {
            if (boltHeadMesh) return;
            boltHeadMesh = new Mesh { name = "MobaBoltHeadMesh" };
            boltHeadMesh.vertices = new[]
            {
                new Vector3(0f, 0f, 1f),      // 0: 锐利箭尖 (+Z)
                new Vector3(-0.6f, 0f, -0.4f),// 1: 左翼
                new Vector3(0f, 0.55f, -0.35f),// 2: 上脊
                new Vector3(0.6f, 0f, -0.4f), // 3: 右翼
                new Vector3(0f, -0.55f, -0.35f),// 4: 下脊
                new Vector3(0f, 0f, -0.7f),   // 5: 尾底收敛
            };
            boltHeadMesh.triangles = new[]
            {
                0,2,1, 0,3,2, 0,4,3, 0,1,4,
                5,1,2, 5,2,3, 5,3,4, 5,4,1
            };
            boltHeadMesh.RecalculateNormals();

            boltTailMesh = new Mesh { name = "MobaBoltTailMesh" };
            boltTailMesh.vertices = new[]
            {
                // 水平焰片 (XZ): v=0 尾部 -> v=1 箭身前缘
                new Vector3(-1f, 0f, -1f), new Vector3(1f, 0f, -1f), new Vector3(1f, 0f, 0.4f), new Vector3(-1f, 0f, 0.4f),
                // 垂直焰片 (YZ)
                new Vector3(0f, -1f, -1f), new Vector3(0f, 1f, -1f), new Vector3(0f, 1f, 0.4f), new Vector3(0f, -1f, 0.4f)
            };
            boltTailMesh.uv = new[]
            {
                new Vector2(0,0), new Vector2(1,0), new Vector2(1,1), new Vector2(0,1),
                new Vector2(0,0), new Vector2(1,0), new Vector2(1,1), new Vector2(0,1)
            };
            var cols = new Color[8];
            for (int i = 0; i < 8; i++) cols[i] = Color.white;
            boltTailMesh.colors = cols;
            boltTailMesh.triangles = new[] { 0,2,1, 0,3,2, 4,6,5, 4,7,6 };
            boltTailMesh.RecalculateNormals();

            boltTailTex = new Texture2D(128, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int y = 0; y < 128; y++)
            {
                float v = y / 127f; // 0=拖尾尖端淡出, 1=靠近箭身炽芯
                float lenGrad = Mathf.Pow(v, 1.45f) * Mathf.Clamp01((1f - v) * 9f);
                float wisps = 0.82f + 0.18f * Mathf.Sin(v * 24f);
                for (int x = 0; x < 128; x++)
                {
                    float nx = Mathf.Abs((x - 63.5f) / 63.5f);
                    float wGrad = Mathf.Pow(Mathf.Clamp01(1f - nx), 1.9f);
                    float hotCore = Mathf.Exp(-Mathf.Pow(nx * 4.5f, 2f)) * Mathf.Pow(v, 2.0f) * 0.55f;
                    float a = Mathf.Clamp01(lenGrad * wGrad * wisps + hotCore * Mathf.Clamp01((1f - v) * 8f));
                    float lum = Mathf.Clamp01(0.88f + hotCore * 0.24f);
                    boltTailTex.SetPixel(x, y, new Color(lum, lum, 1f, a));
                }
            }
            boltTailTex.Apply();

            var sh = Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material MakeTailMat(string mn, Color col)
            {
                var m = new Material(sh) { name = mn, enableInstancing = true, renderQueue = 3140 };
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", boltTailTex);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
                if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)BlendMode.One);
                return m;
            }
            boltTailBlueMat = MakeTailMat("M_BoltTailBlue", new Color(0.42f, 0.90f, 1f, 0.95f));
            boltTailRedMat = MakeTailMat("M_BoltTailRed", new Color(1f, 0.56f, 0.16f, 0.95f));
        }

        static void AddBoltPart(Transform p, string n, PrimitiveType shape, Material mat, Vector3 lp, Vector3 ls, Quaternion lr)
        {
            var g = GameObject.CreatePrimitive(shape);
            var col = g.GetComponent<Collider>();
            if (col) DestroyImmediate(col);
            g.name = n;
            g.transform.SetParent(p, false);
            g.transform.localPosition = lp;
            g.transform.localScale = ls;
            g.transform.localRotation = lr;
            var r = g.GetComponent<MeshRenderer>();
            if (r)
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                if (mat) r.sharedMaterial = mat;
            }
        }

        static void UpdateBoltTransform(ActiveBolt ab, float u)
        {
            float t = Mathf.Clamp01(u);
            float tNext = Mathf.Clamp01(u + 0.06f);
            float arc = 1.15f * BoardMap.Yard;
            Vector3 p0 = Vector3.Lerp(ab.from, ab.to, t) + Vector3.up * (Mathf.Sin(t * Mathf.PI) * arc);
            Vector3 p1 = Vector3.Lerp(ab.from, ab.to, tNext) + Vector3.up * (Mathf.Sin(tNext * Mathf.PI) * arc);
            ab.go.transform.localPosition = p0;
            Vector3 dir = (p1 - p0);
            if (dir.sqrMagnitude > 1e-8f) ab.go.transform.localRotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
        }

        void SetBarVisual(StructVisual sv, float ratio)
        {
            if (!sv.hpBarFill) return;
            if (sv.fillBaseScaleX <= 1e-6f) sv.fillBaseScaleX = sv.hpBarFill.localScale.x;
            float sx = Mathf.Max(0.0001f, sv.fillBaseScaleX * ratio);
            var s = sv.hpBarFill.localScale;
            sv.hpBarFill.localScale = new Vector3(sx, s.y, s.z);
            var lp = sv.hpBarFill.localPosition;
            sv.hpBarFill.localPosition = new Vector3(-(sv.fillBaseScaleX - sx) * 0.5f, lp.y, lp.z);

            if (sv.hpFillRenderer)
            {
                hpMpb ??= new MaterialPropertyBlock();
                sv.hpFillRenderer.GetPropertyBlock(hpMpb);
                Color col = ratio > 0.5f
                    ? Color.Lerp(new Color(0.95f, 0.78f, 0.16f), new Color(0.20f, 0.76f, 0.46f), (ratio - 0.5f) * 2f)
                    : Color.Lerp(new Color(0.92f, 0.22f, 0.18f), new Color(0.95f, 0.78f, 0.16f), ratio * 2f);
                hpMpb.SetColor("_BaseColor", col);
                sv.hpFillRenderer.SetPropertyBlock(hpMpb);
            }
        }

        void UpdateAltarVisual(int owner, double progress)
        {
            float absP = Mathf.Clamp01((float)Math.Abs(progress));
            if (owner == lastAltarOwner && Mathf.Abs(absP - lastAltarAbsP) < 0.005f) return;
            lastAltarOwner = owner; lastAltarAbsP = absP;

            Color neutral = new Color(0.76f, 0.64f, 0.38f);
            Color blue = new Color(0.18f, 0.48f, 0.86f);
            Color red = new Color(0.78f, 0.20f, 0.16f);
            Color col = owner == 0 ? blue
                      : owner == 1 ? red
                      : progress < 0 ? Color.Lerp(neutral, blue, absP)
                      : Color.Lerp(neutral, red, absP);

            if (altarRingRenderer)
            {
                altarMpb ??= new MaterialPropertyBlock();
                altarRingRenderer.GetPropertyBlock(altarMpb);
                altarMpb.SetColor("_BaseColor", col * 0.85f);
                altarMpb.SetColor("_EmissionColor", Color.black);
                altarRingRenderer.SetPropertyBlock(altarMpb);
            }
            if (altarBannerRenderer)
            {
                altarMpb ??= new MaterialPropertyBlock();
                altarBannerRenderer.GetPropertyBlock(altarMpb);
                altarMpb.SetColor("_BaseColor", col);
                altarMpb.SetColor("_ShadowColor", col * 0.42f);
                altarBannerRenderer.SetPropertyBlock(altarMpb);
            }
            if (altarBanner)
            {
                float hoist = owner >= 0 ? 1f : absP;
                var lp = altarBanner.localPosition;
                altarBanner.localPosition = new Vector3(lp.x, Mathf.Lerp(altarBannerBaseY, altarBannerTopY, hoist), lp.z);
            }
        }
    }
}
