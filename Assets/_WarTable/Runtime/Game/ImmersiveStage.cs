using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 亲临 2.0 舞台（100% 可在 PICO 一体机 URP 72Hz 下真实复现的低开销沉浸氛围）：
    ///  · 藏掉边框、悬浮瀑布、预览浮空岛/云朵/书桌与原始晴空球，防止 1:1 穿插或视觉割裂；
    ///  · 联动 MRRig 关闭视频透视，铺出 1 DrawCall 战锤阴云暮色天穹（WarTable/CartoonSky）+ 1 DrawCall 远景暗灰剪影低山环 + 线性距离雾 + 1 DrawCall 飘零火星战尘；
    ///  · 写全局 Shader 参数 _WTImmersive = 1/0 触发地表纯 ALU 防马赛克微颗粒细节；
    ///  · 头显远裁剪面拉到 600 m、阴影距离拉到 45 m，退出与销毁时 100% 无损还原场景雾效、透视与管线设置。
    /// </summary>
    public class ImmersiveStage : MonoBehaviour
    {
        public Transform board;
        public Camera xrCam, editorCam;
        [Tooltip("放大时藏起来的东西：边框与近景桌面装饰")] public GameObject[] tableOnly = new GameObject[0];
        [Tooltip("切换时盖在眼前的黑片的材质（无光照、永远画在最上面）")] public Material fadeMat;

        public bool On { get; private set; }
        /// <summary>正在淡出 / 淡入（这期间不接受再次切换）。</summary>
        public bool Switching { get; private set; }

        const float FarClip = 600f, ShadowDist = 45f;
        MaterialPropertyBlock mpb;
        bool saved; float farXr, farEd, shadowWas;
        Transform fadeXr, fadeEd; Renderer fadeXrR, fadeEdR;
        readonly List<GameObject> runtimeTableOnly = new();
        readonly Dictionary<GameObject, bool> savedActive = new();
        Transform skyDomeT;
        Vector3 skyDomeRestScale;
        MRRig mrRig;

        // 亲临 2.0：低开销氛围资产（3 DrawCall：暮色天球 + 剪影山环 + 飘零火星）与雾效备份
        GameObject skyGo, horizonGo, emberGo;
        Renderer skyR, horizonR;
        ParticleSystem emberPs;
        Material skyMat, horizonMat, emberMat;
        Mesh horizonMesh;
        Texture2D emberTex;
        bool fogSaved, fogWas;
        FogMode fogModeWas;
        Color fogColWas;
        float fogStartWas, fogEndWas;

        static readonly int ColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ImmersiveId = Shader.PropertyToID("_WTImmersive");
        static readonly int ZenithId = Shader.PropertyToID("_ZenithColor"), MidId = Shader.PropertyToID("_MidColor"),
                            HorizonId = Shader.PropertyToID("_HorizonColor"), LowerId = Shader.PropertyToID("_LowerColor"),
                            SunColId = Shader.PropertyToID("_SunColor"), SunDirId = Shader.PropertyToID("_SunDir"),
                            CloudOpacityId = Shader.PropertyToID("_CloudOpacity"), UseEnvSkyId = Shader.PropertyToID("_UseEnvSky");
        static UniversalRenderPipelineAsset Urp => GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot() => Shader.SetGlobalFloat(ImmersiveId, 0f);

        /// <summary>带过渡的切换：黑场淡出 → 执行 change（放大 / 缩回沙盘，返回切换之后是不是在放大模式）→ 淡入。</summary>
        public void Switch(System.Func<bool> change)
        {
            if (Switching || !isActiveAndEnabled) return;
            StartCoroutine(Run(change));
        }

        System.Collections.IEnumerator Run(System.Func<bool> change)
        {
            Switching = true;
            for (float t = 0f; t < 0.25f; t += Time.unscaledDeltaTime) { Fade(t / 0.25f); yield return null; }
            Fade(1f);
            Set(change());
            yield return null; yield return null;   // 等两帧：沙盘、指挥台与舞台氛围都摆到位了再亮
            for (float t = 0f; t < 0.4f; t += Time.unscaledDeltaTime) { Fade(1f - t / 0.4f); yield return null; }
            Fade(0f);
            Switching = false;
        }

        /// <summary>眼前的黑片：a = 0 收起，1 全黑。头显相机和编辑器相机各挂一片（离眼 6 cm，比什么都近）。</summary>
        void Fade(float a)
        {
            if (!fadeMat) return;
            One(xrCam, ref fadeXr, ref fadeXrR); One(editorCam, ref fadeEd, ref fadeEdR);
            void One(Camera cam, ref Transform t, ref Renderer r)
            {
                if (!cam) return;
                if (!t)
                {
                    var q = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(q.GetComponent<Collider>());
                    q.name = "ImmersiveFade"; t = q.transform; t.SetParent(cam.transform, false);
                    t.localPosition = new Vector3(0f, 0f, 0.06f); t.localScale = new Vector3(0.6f, 0.6f, 1f);
                    r = q.GetComponent<Renderer>(); r.sharedMaterial = fadeMat; r.shadowCastingMode = ShadowCastingMode.Off;
                }
                bool show = a > 0.001f;
                if (t.gameObject.activeSelf != show) t.gameObject.SetActive(show);
                if (!show) return;
                mpb ??= new MaterialPropertyBlock();
                r.GetPropertyBlock(mpb); mpb.SetColor(ColorId, new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, a))); r.SetPropertyBlock(mpb);
            }
        }

        static GameObject FindPreviewRoot()
        {
            var go = GameObject.Find("PreviewOnly");
            if (go) return go;
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
                if (roots[i] && roots[i].name == "PreviewOnly") return roots[i];
            return null;
        }

        void CollectRuntimeTableOnly()
        {
            runtimeTableOnly.Clear();
            void AddObj(GameObject go)
            {
                if (go && !runtimeTableOnly.Contains(go)) runtimeTableOnly.Add(go);
            }
            foreach (var g in tableOnly) AddObj(g);
            if (board)
            {
                AddObj(board.Find("Frame")?.gameObject);
                AddObj(board.Find("Waterfalls")?.gameObject);
            }
            var previewObj = FindPreviewRoot();
            if (previewObj)
            {
                var pt = previewObj.transform;
                AddObj(pt.Find("SatelliteIslands")?.gameObject);
                AddObj(pt.Find("Clouds")?.gameObject);
                AddObj(pt.Find("Desk")?.gameObject);
                if (!skyDomeT)
                {
                    skyDomeT = pt.Find("SkyDome");
                    if (skyDomeT) skyDomeRestScale = skyDomeT.localScale;
                }
                // 进入亲临后由 ImmersiveWarSky 接管战锤暮色天穹，暂隐桌面晴空球防止重绘冲突
                if (skyDomeT) AddObj(skyDomeT.gameObject);
            }
        }

        Camera ActiveCamera()
        {
            if (xrCam && xrCam.enabled && xrCam.gameObject.activeInHierarchy) return xrCam;
            if (editorCam && editorCam.enabled && editorCam.gameObject.activeInHierarchy) return editorCam;
            return Camera.main;
        }

        void EnsureAtmosphere()
        {
            mpb ??= new MaterialPropertyBlock();
            if (!mrRig) mrRig = FindAnyObjectByType<MRRig>();

            // 1. 战锤阴云暮色天球（1 DrawCall）：优先复刻场景 SkyDome 材质以确保 Shader 变体稳定，再走 WarTable/CartoonSky
            if (!skyGo)
            {
                Material srcMat = skyDomeT ? skyDomeT.GetComponent<Renderer>()?.sharedMaterial : null;
                if (srcMat)
                {
                    skyMat = new Material(srcMat) { name = "M_ImmersiveWarSky" };
                }
                else
                {
                    var shSky = Shader.Find("WarTable/CartoonSky") ?? Shader.Find("Universal Render Pipeline/Unlit");
                    skyMat = new Material(shSky) { name = "M_ImmersiveWarSky" };
                }
                skyGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(skyGo.GetComponent<Collider>());
                skyGo.name = "ImmersiveWarSky";
                skyGo.transform.SetParent(transform, false);
                skyGo.transform.localScale = Vector3.one * 840f;   // 半径 420m，位于 FarClip=600m 内
                skyR = skyGo.GetComponent<Renderer>();
                skyR.sharedMaterial = skyMat;
                skyR.shadowCastingMode = ShadowCastingMode.Off;
                skyR.receiveShadows = false;
                skyGo.SetActive(false);
            }

            // 2. 远景暗灰剪影低山环（1 DrawCall，MiniLit 支持原生 MixFog 融入暮色地平线）
            if (!horizonGo)
            {
                var shLit = Shader.Find("WarTable/MiniLit") ?? Shader.Find("Universal Render Pipeline/Unlit");
                horizonMat = new Material(shLit) { name = "M_ImmersiveHorizon" };
                if (horizonMat.HasProperty("_BaseMap")) horizonMat.SetTexture("_BaseMap", Texture2D.whiteTexture);
                if (horizonMat.HasProperty("_BaseColor")) horizonMat.SetColor("_BaseColor", new Color(0.18f, 0.19f, 0.21f, 1f));
                if (horizonMat.HasProperty("_ShadowColor")) horizonMat.SetColor("_ShadowColor", new Color(0.09f, 0.095f, 0.11f, 1f));
                if (horizonMat.HasProperty("_Ambient")) horizonMat.SetFloat("_Ambient", 0.26f);
                if (horizonMat.HasProperty("_Gloss")) horizonMat.SetFloat("_Gloss", 0f);
                if (horizonMat.HasProperty("_RimStrength")) horizonMat.SetFloat("_RimStrength", 0f);
                if (horizonMat.HasProperty("_Desat")) horizonMat.SetFloat("_Desat", 0f);
                if (horizonMat.HasProperty("_Cull")) horizonMat.SetFloat("_Cull", 0f);

                horizonMesh = BuildHorizonRingMesh(48, 138f);
                horizonGo = new GameObject("ImmersiveHorizonRing");
                horizonGo.transform.SetParent(transform, false);
                horizonGo.AddComponent<MeshFilter>().sharedMesh = horizonMesh;
                horizonR = horizonGo.AddComponent<MeshRenderer>();
                horizonR.sharedMaterial = horizonMat;
                horizonR.shadowCastingMode = ShadowCastingMode.Off;
                horizonR.receiveShadows = false;
                horizonGo.SetActive(false);
            }

            // 3. 轻量战尘/火星粒子（1 DrawCall，最多 45 个柔和点，关闭阴影与碰撞）
            if (!emberGo)
            {
                emberTex = BuildSoftDotTex(64);
                var shSoft = Shader.Find("WarTable/SoftParticle") ?? Shader.Find("Universal Render Pipeline/Unlit");
                emberMat = new Material(shSoft) { name = "M_ImmersiveEmbers" };
                if (emberMat.HasProperty("_MainTex")) emberMat.SetTexture("_MainTex", emberTex);
                if (emberMat.HasProperty("_BaseMap")) emberMat.SetTexture("_BaseMap", emberTex);
                if (emberMat.HasProperty("_BaseColor")) emberMat.SetColor("_BaseColor", Color.white);
                if (emberMat.HasProperty("_SrcBlend")) emberMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                if (emberMat.HasProperty("_DstBlend")) emberMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);

                emberGo = new GameObject("ImmersiveEmbers");
                emberGo.SetActive(false);
                emberGo.transform.SetParent(transform, false);
                emberPs = emberGo.AddComponent<ParticleSystem>();
                var psr = emberGo.GetComponent<ParticleSystemRenderer>();
                psr.sharedMaterial = emberMat;
                psr.shadowCastingMode = ShadowCastingMode.Off;
                psr.receiveShadows = false;

                var main = emberPs.main;
                main.playOnAwake = false;
                emberPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                main.duration = 5f;
                main.loop = true;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 45;
                main.startLifetime = new ParticleSystem.MinMaxCurve(3.0f, 5.0f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.22f, 0.55f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.085f);
                main.startColor = new ParticleSystem.MinMaxGradient(
                    new Color(0.95f, 0.52f, 0.22f, 0.65f),
                    new Color(0.70f, 0.62f, 0.54f, 0.42f));

                var em = emberPs.emission;
                em.enabled = true;
                em.rateOverTime = 10f;

                var sh = emberPs.shape;
                sh.enabled = true;
                sh.shapeType = ParticleSystemShapeType.Box;
                sh.scale = new Vector3(16f, 5f, 16f);

                var vel = emberPs.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;
                vel.x = new ParticleSystem.MinMaxCurve(0.15f, 0.40f);
                vel.y = new ParticleSystem.MinMaxCurve(0.20f, 0.45f);
                vel.z = new ParticleSystem.MinMaxCurve(-0.10f, 0.10f);

                var colLife = emberPs.colorOverLifetime;
                colLife.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0.8f, 0.75f), new GradientAlphaKey(0f, 1f) });
                colLife.color = grad;

                emberPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                emberGo.SetActive(false);
            }
        }

        Color ApplySkyPalette()
        {
            int era = Settings.Era;
            Color zenith, mid, horizon, lower, sun;
            if (era == 4)
            {
                zenith = new Color(0.04f, 0.05f, 0.12f);
                mid = new Color(0.09f, 0.10f, 0.22f);
                horizon = new Color(0.24f, 0.16f, 0.28f);
                lower = new Color(0.05f, 0.06f, 0.13f);
                sun = new Color(0.90f, 0.46f, 0.22f);
            }
            else if (era == 1)
            {
                zenith = new Color(0.11f, 0.14f, 0.22f);
                mid = new Color(0.24f, 0.27f, 0.36f);
                horizon = new Color(0.48f, 0.46f, 0.50f);
                lower = new Color(0.18f, 0.20f, 0.26f);
                sun = new Color(0.86f, 0.72f, 0.56f);
            }
            else
            {
                // 战锤写实暗黑暮色：低饱和阴云苍穹 + 低角度微暖战火余晖（避免头顶亮白斑）
                zenith = new Color(0.13f, 0.16f, 0.21f);
                mid = new Color(0.25f, 0.28f, 0.32f);
                horizon = new Color(0.46f, 0.42f, 0.38f);
                lower = new Color(0.15f, 0.15f, 0.17f);
                sun = new Color(0.36f, 0.28f, 0.22f);
            }

            if (skyR)
            {
                skyR.GetPropertyBlock(mpb);
                mpb.SetColor(ZenithId, zenith);
                mpb.SetColor(MidId, mid);
                mpb.SetColor(HorizonId, horizon);
                mpb.SetColor(LowerId, lower);
                mpb.SetColor(SunColId, sun);
                mpb.SetVector(SunDirId, new Vector4(0.84f, 0.15f, 0.52f, 0f));
                mpb.SetFloat(CloudOpacityId, 0.05f);
                mpb.SetFloat(UseEnvSkyId, era == 0 && BoardLook.Grim ? 1f : 0f);
                mpb.SetColor(ColorId, horizon);   // 若退回 Unlit 也可兜底呈现统一暮色底色
                skyR.SetPropertyBlock(mpb);
            }
            return horizon;
        }

        void SyncAtmosphereTransforms()
        {
            var cam = ActiveCamera();
            Vector3 camPos = cam ? cam.transform.position : Vector3.zero;
            Vector3 camFwd = cam ? cam.transform.forward : Vector3.forward;
            if (skyGo) skyGo.transform.position = camPos;
            if (horizonGo)
            {
                Vector3 c = board ? board.position : camPos;
                horizonGo.transform.position = new Vector3(c.x, c.y, c.z);
            }
            if (emberGo)
            {
                Vector3 flatFwd = new Vector3(camFwd.x, 0f, camFwd.z);
                if (flatFwd.sqrMagnitude < 1e-4f) flatFwd = Vector3.forward;
                emberGo.transform.position = camPos + flatFwd.normalized * 6.0f + Vector3.up * 0.5f;
            }
        }

        void LateUpdate()
        {
            if (On) SyncAtmosphereTransforms();
        }

        public void Set(bool on)
        {
            if (On == on) return;
            On = on;
            if (on && !saved)
            {
                saved = true;
                if (xrCam) farXr = xrCam.farClipPlane;
                if (editorCam) farEd = editorCam.farClipPlane;
                if (Urp) shadowWas = Urp.shadowDistance;
            }
            if (on && !fogSaved)
            {
                fogSaved = true;
                fogWas = RenderSettings.fog;
                fogModeWas = RenderSettings.fogMode;
                fogColWas = RenderSettings.fogColor;
                fogStartWas = RenderSettings.fogStartDistance;
                fogEndWas = RenderSettings.fogEndDistance;
            }

            Shader.SetGlobalFloat(ImmersiveId, on ? 1f : 0f);
            if (!mrRig) mrRig = FindAnyObjectByType<MRRig>();
            if (mrRig) mrRig.SetPassthrough(!on);

            if (on)
            {
                CollectRuntimeTableOnly();
                savedActive.Clear();
                foreach (var g in runtimeTableOnly)
                {
                    if (!g) continue;
                    savedActive[g] = g.activeSelf;
                    if (g.activeSelf) g.SetActive(false);
                }

                EnsureAtmosphere();
                Color horizonCol = ApplySkyPalette();
                if (skyGo) skyGo.SetActive(true);
                if (horizonGo) horizonGo.SetActive(true);
                if (emberGo)
                {
                    emberGo.SetActive(true);
                    if (emberPs && !emberPs.isPlaying) emberPs.Play();
                }
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = horizonCol;
                RenderSettings.fogStartDistance = 42f;
                RenderSettings.fogEndDistance = 138f;
                SyncAtmosphereTransforms();
            }
            else
            {
                foreach (var g in runtimeTableOnly)
                {
                    if (!g) continue;
                    bool want = savedActive.TryGetValue(g, out bool was) ? was : true;
                    if (g.activeSelf != want) g.SetActive(want);
                }
                if (skyDomeT && skyDomeRestScale.sqrMagnitude > 1f) skyDomeT.localScale = skyDomeRestScale;

                if (skyGo) skyGo.SetActive(false);
                if (horizonGo) horizonGo.SetActive(false);
                if (emberGo)
                {
                    if (emberPs) emberPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                    emberGo.SetActive(false);
                }
                RestoreFog();
            }
            if (!saved) return;
            if (xrCam) xrCam.farClipPlane = on ? FarClip : farXr;
            if (editorCam) editorCam.farClipPlane = on ? FarClip : farEd;
            if (Urp) Urp.shadowDistance = on ? ShadowDist : shadowWas;
        }

        void RestoreFog()
        {
            if (!fogSaved) return;
            RenderSettings.fog = fogWas;
            RenderSettings.fogMode = fogModeWas;
            RenderSettings.fogColor = fogColWas;
            RenderSettings.fogStartDistance = fogStartWas;
            RenderSettings.fogEndDistance = fogEndWas;
        }

        void OnDestroy()
        {
            Shader.SetGlobalFloat(ImmersiveId, 0f);
            if (mrRig) mrRig.SetPassthrough(true);
            RestoreFog();
            // 管线资源上的阴影距离是运行时改的：退出时改回去（编辑器里不然会把改动留在资源上）
            if (saved && Urp) Urp.shadowDistance = shadowWas;
            if (skyMat) Destroy(skyMat);
            if (horizonMat) Destroy(horizonMat);
            if (emberMat) Destroy(emberMat);
            if (horizonMesh) Destroy(horizonMesh);
            if (emberTex) Destroy(emberTex);
        }

        static Mesh BuildHorizonRingMesh(int segs, float radius)
        {
            var v = new Vector3[(segs + 1) * 2];
            var u = new Vector2[(segs + 1) * 2];
            var t = new int[segs * 6];
            for (int i = 0; i <= segs; i++)
            {
                float a = i * Mathf.PI * 2f / segs;
                float cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                // 多频平滑山形，让远山既有主峰又有起伏谷地
                float ridge = 14.5f + Mathf.Sin(a * 3f + 0.6f) * 5.2f + Mathf.Cos(a * 7f - 0.9f) * 3.1f + Mathf.Sin(a * 13f) * 1.4f;
                v[i * 2] = new Vector3(cs * radius, -28f, sn * radius);
                v[i * 2 + 1] = new Vector3(cs * radius, Mathf.Clamp(ridge, 7f, 26f), sn * radius);
                u[i * 2] = new Vector2((float)i / segs, 0f);
                u[i * 2 + 1] = new Vector2((float)i / segs, 1f);
            }
            for (int i = 0; i < segs; i++)
            {
                int k = i * 6, b = i * 2;
                t[k] = b; t[k + 1] = b + 2; t[k + 2] = b + 1;
                t[k + 3] = b + 1; t[k + 4] = b + 2; t[k + 5] = b + 3;
            }
            var m = new Mesh { name = "ImmersiveHorizonRing", vertices = v, uv = u, triangles = t };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        static Texture2D BuildSoftDotTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "ImmersiveEmberDot" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float ny = (y + 0.5f) / s * 2f - 1f;
                for (int x = 0; x < s; x++)
                {
                    float nx = (x + 0.5f) / s * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - r), 2.2f);
                    px[y * s + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }
    }
}
