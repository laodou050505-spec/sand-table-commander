using System.Collections.Generic;
using UnityEngine;

namespace WarTable.Game
{
    /// <summary>
    /// 骨骼插槽（Socket）驱动的风格化特效发射引擎：
    ///   - 完整实现 5 种标准发射模式：AttachToSocket（随骨蓄力）、MeleeTrail（武器 Base→Tip 刀光弧带）、
    ///     WorldBurst（枪口焰/砸地波/召唤光柱）、Projectile（Muzzle→目标 Chest 精准弹道）、Beam（持续奥术光束）；
    ///   - 支持全局 Freeze（子弹时间定格），专门配合 MR 实景拍照相册在特效最华丽的一帧定格抓拍；
    ///   - 全对象池 + 程序化轻网格（支持 PICO Single-Pass Stereo，战斗中零 GC 分配）。
    /// </summary>
    public class SocketVfxSystem : MonoBehaviour
    {
        public static SocketVfxSystem Instance { get; private set; }

        [Tooltip("风格化发光特效材质（支持透明混合与顶点色，默认使用 WarTable/CoverUnlit 或 SoftParticle）")]
        public Material trailMat;
        public Material glowMat;

        /// <summary>子弹时间定格开关：开启后所有刀光、弹道、光柱、冲击波全部冻结在当前姿态，供 MR 实景拍照环绕抓拍。</summary>
        public bool Frozen { get; set; }

        static readonly Color BlueSlash = new(0.32f, 0.86f, 1f, 0.95f);
        static readonly Color BlueEdge = new(1f, 0.88f, 0.45f, 0.9f);
        static readonly Color RedSlash = new(1f, 0.36f, 0.18f, 0.95f);
        static readonly Color RedEdge = new(1f, 0.78f, 0.28f, 0.9f);
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

        // ── 1. 武器刀光拖尾（MeleeTrail）
        class MeleeTrailInst
        {
            public GameObject go;
            public Mesh mesh;
            public MeshRenderer r;
            public Transform baseSocket, tipSocket;
            public Color color;
            public bool emitting;
            public float fade;
            public readonly List<(Vector3 b, Vector3 t, float age)> samples = new(18);
        }
        readonly Dictionary<int, MeleeTrailInst> activeTrails = new();
        readonly Stack<MeleeTrailInst> trailPool = new();

        // ── 2. 爆发冲击波 / 召唤光柱（WorldBurst & SummonPillar）
        class BurstInst
        {
            public GameObject go;
            public MeshRenderer r;
            public Material instMat;
            public Transform attachTo;
            public Vector3 worldPos;
            public Quaternion worldRot;
            public Color color;
            public float age, dur, s0, s1;
            public bool isPillar;
        }
        readonly List<BurstInst> activeBursts = new();
        readonly Stack<BurstInst> ringPool = new();
        readonly Stack<BurstInst> pillarPool = new();
        readonly Stack<BurstInst> orbPool = new();

        // ── 3. 精准弹道（Projectile）
        class ProjInst
        {
            public GameObject go;
            public MeshRenderer r;
            public Vector3 p0, p1;
            public Transform targetSocket;
            public Color color, hitColor;
            public float age, dur, arc, scale;
            public GameObject customHitPrefab;
        }
        readonly List<ProjInst> activeProjs = new();
        readonly Stack<ProjInst> projPool = new();

        // ── 4. 持续光束（Beam）
        class BeamInst
        {
            public LineRenderer lr;
            public Transform fromSocket, toSocket;
            public Color color;
            public float age, dur, width;
        }
        readonly List<BeamInst> activeBeams = new();
        readonly Stack<BeamInst> beamPool = new();

        // ── 5. 自定义美术 Prefab 实例回收管理
        struct CustomInst { public GameObject go; public float dieAt; }
        readonly List<CustomInst> customInsts = new();

        Mesh ringMesh, pillarMesh, orbMesh;
        Material starMat, pillarMagicMat;
        Texture2D slashTrailTex, starGlowTex, softBandTex, pillarNoiseTex;
        readonly List<Material> ownedMaterials = new();
        MaterialPropertyBlock mpb;
        bool inited;

        static readonly int OuterColorId = Shader.PropertyToID("_OuterColor");
        static readonly int CoreColorId = Shader.PropertyToID("_CoreColor");
        static readonly int EdgeColorId = Shader.PropertyToID("_EdgeColor");
        static readonly int DissolveId = Shader.PropertyToID("_Dissolve");

        void Awake()
        {
            Instance = this;
            EnsureInit();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (slashTrailTex) DestroyImmediate(slashTrailTex);
            if (starGlowTex) DestroyImmediate(starGlowTex);
            if (softBandTex) DestroyImmediate(softBandTex);
            if (pillarNoiseTex) DestroyImmediate(pillarNoiseTex);
            if (pillarMagicMat) DestroyImmediate(pillarMagicMat);
            if (starMat) DestroyImmediate(starMat);
            foreach (var m in ownedMaterials)
                if (m) DestroyImmediate(m);
            ownedMaterials.Clear();
        }

        void EnsureInit()
        {
            if (inited) return;
            inited = true;
            mpb = new MaterialPropertyBlock();
            slashTrailTex = CreateSlashTrailTex();
            starGlowTex = CreateStarGlowTex();
            softBandTex = CreateSoftBandTex();
            var sh = Shader.Find("WarTable/SoftParticle") ?? Shader.Find("WarTable/CoverUnlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (!trailMat)
            {
                trailMat = new Material(sh) { name = "M_SocketTrail", renderQueue = 3120, enableInstancing = true };
                trailMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                trailMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                trailMat.SetFloat("_Cull", 0f);
                if (trailMat.HasProperty(BaseMapId)) trailMat.SetTexture(BaseMapId, slashTrailTex);
                if (trailMat.HasProperty("_MainTex")) trailMat.SetTexture("_MainTex", slashTrailTex);
                if (trailMat.HasProperty(BaseColorId)) trailMat.SetColor(BaseColorId, Color.white);
            }
            if (!glowMat)
            {
                glowMat = new Material(sh) { name = "M_SocketGlow", renderQueue = 3125, enableInstancing = true };
                glowMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                glowMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                glowMat.SetFloat("_Cull", 0f);
                if (glowMat.HasProperty(BaseMapId)) glowMat.SetTexture(BaseMapId, softBandTex);
                if (glowMat.HasProperty("_MainTex")) glowMat.SetTexture("_MainTex", softBandTex);
                if (glowMat.HasProperty(BaseColorId)) glowMat.SetColor(BaseColorId, Color.white);
            }
            starMat = new Material(sh) { name = "M_SocketStar", renderQueue = 3128, enableInstancing = true };
            starMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            starMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            starMat.SetFloat("_Cull", 0f);
            if (starMat.HasProperty(BaseMapId)) starMat.SetTexture(BaseMapId, starGlowTex);
            if (starMat.HasProperty("_MainTex")) starMat.SetTexture("_MainTex", starGlowTex);
            if (starMat.HasProperty(BaseColorId)) starMat.SetColor(BaseColorId, Color.white);

            pillarNoiseTex = CreatePillarNoiseTex(128);
            var shMagic = Shader.Find("WarTable/MagicVfx") ?? sh;
            pillarMagicMat = new Material(shMagic) { name = "M_SocketPillarMagic", renderQueue = 3130, enableInstancing = true };
            if (pillarMagicMat.HasProperty("_MainTex")) pillarMagicMat.SetTexture("_MainTex", softBandTex);
            if (pillarMagicMat.HasProperty(BaseMapId)) pillarMagicMat.SetTexture(BaseMapId, softBandTex);
            if (pillarMagicMat.HasProperty("_NoiseTex")) pillarMagicMat.SetTexture("_NoiseTex", pillarNoiseTex);
            if (pillarMagicMat.HasProperty("_ScrollSpeed")) pillarMagicMat.SetVector("_ScrollSpeed", new Vector4(0.18f, -1.6f, -0.28f, -2.1f));
            if (pillarMagicMat.HasProperty("_Distort")) pillarMagicMat.SetFloat("_Distort", 0.14f);
            if (pillarMagicMat.HasProperty("_FresnelPower")) pillarMagicMat.SetFloat("_FresnelPower", 2.4f);
            if (pillarMagicMat.HasProperty("_VFade")) pillarMagicMat.SetVector("_VFade", new Vector4(0.14f, 0.58f, 0f, 0f));
            if (pillarMagicMat.HasProperty("_CorePower")) pillarMagicMat.SetFloat("_CorePower", 2.0f);
            if (pillarMagicMat.HasProperty("_Intensity")) pillarMagicMat.SetFloat("_Intensity", 1.25f);
            if (pillarMagicMat.HasProperty("_Dissolve")) pillarMagicMat.SetFloat("_Dissolve", 0f);
            if (pillarMagicMat.HasProperty("_DissolveSoft")) pillarMagicMat.SetFloat("_DissolveSoft", 0.18f);
            if (pillarMagicMat.HasProperty("_EdgeGlow")) pillarMagicMat.SetFloat("_EdgeGlow", 1.6f);
            if (pillarMagicMat.HasProperty("_SrcBlend")) pillarMagicMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (pillarMagicMat.HasProperty("_DstBlend")) pillarMagicMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (pillarMagicMat.HasProperty("_Cull")) pillarMagicMat.SetFloat("_Cull", 0f);

            ringMesh = BuildRingMesh(28, 0.56f, 1.0f);
            pillarMesh = BuildPillarMesh(24, 6);
            orbMesh = BuildCrossStarMesh();
        }

        static Texture2D CreatePillarNoiseTex(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "SocketPillarNoise" };
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                float v = y / (float)s * Mathf.PI * 2f;
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)s * Mathf.PI * 2f;
                    float n = 0.5f + 0.25f * Mathf.Sin(u * 2f + Mathf.Cos(v * 2f)) + 0.15f * Mathf.Cos(v * 3f - Mathf.Sin(u * 3f)) + 0.10f * Mathf.Sin(u * 5f + v * 4f);
                    float c = Mathf.Clamp01(n);
                    px[y * s + x] = new Color(c, c, c, c);
                }
            }
            tex.SetPixels(px); tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateSoftBandTex()
        {
            var tex = new Texture2D(128, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "SoftBandTex" };
            for (int y = 0; y < 128; y++)
            {
                float v = y / 127f;
                float edgeBand = Mathf.Pow(Mathf.Sin(v * Mathf.PI), 1.35f) * 0.65f + Mathf.Exp(-Mathf.Pow((v - 0.72f) * 5.6f, 2f)) * 0.65f;
                for (int x = 0; x < 128; x++)
                {
                    float u = x / 127f;
                    float fineWave = 0.78f + 0.22f * Mathf.Sin(u * Mathf.PI * 10f + v * 6.283f);
                    float a = Mathf.Clamp01(edgeBand * fineWave);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D CreateSlashTrailTex()
        {
            var tex = new Texture2D(256, 128, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "SlashTrailTex" };
            for (int y = 0; y < 128; y++)
            {
                float v = y / 127f; // 0=柄基部, 1=刀尖
                // 刃缘白热高光 + 柔和内衬过渡
                float bladeCore = Mathf.Exp(-Mathf.Pow((v - 0.88f) * 9.2f, 2f));
                float subEdge = Mathf.Exp(-Mathf.Pow((v - 0.68f) * 14f, 2f)) * 0.42f;
                float bodyGrad = Mathf.Pow(Mathf.Clamp01(v), 1.35f) * Mathf.Clamp01((1f - v) * 15f);
                float vy = Mathf.Clamp01(bladeCore * 0.96f + subEdge + bodyGrad * 0.48f);
                for (int x = 0; x < 256; x++)
                {
                    float u = x / 255f; // 0=尾迹末端, 1=刀锋前缘
                    float windStreaks = 0.75f + 0.25f * Mathf.Sin(v * 26f - u * 12f) * Mathf.Sin(v * 14f + u * 8f);
                    float ux = Mathf.Pow(u, 1.7f) * Mathf.Clamp01((1f - u) * 18f);
                    float a = Mathf.Clamp01(ux * vy * windStreaks);
                    float whiteHot = Mathf.Clamp01(0.84f + bladeCore * 0.22f);
                    tex.SetPixel(x, y, new Color(whiteHot, whiteHot, 1f, a));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D CreateStarGlowTex()
        {
            var tex = new Texture2D(256, 256, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "StarGlowTex" };
            for (int y = 0; y < 256; y++)
            {
                float ny = (y - 127.5f) / 127.5f;
                for (int x = 0; x < 256; x++)
                {
                    float nx = (x - 127.5f) / 127.5f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float core = Mathf.Pow(Mathf.Clamp01(1f - r), 2.3f);
                    float d1 = (nx + ny) * 0.7071f;
                    float d2 = (nx - ny) * 0.7071f;
                    float spikeH = Mathf.Exp(-Mathf.Abs(ny) * 13.5f) * Mathf.Clamp01(1f - Mathf.Abs(nx));
                    float spikeV = Mathf.Exp(-Mathf.Abs(nx) * 13.5f) * Mathf.Clamp01(1f - Mathf.Abs(ny));
                    float spikeD = (Mathf.Exp(-Mathf.Abs(d1) * 17f) + Mathf.Exp(-Mathf.Abs(d2) * 17f)) * Mathf.Clamp01(1f - r * 1.15f) * 0.65f;
                    float a = Mathf.Clamp01(core * 0.90f + (spikeH + spikeV) * 0.72f + spikeD);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return tex;
        }

        // ------------------------------------------------------------ 公共发射接口

        /// <summary>按配置条从角色指定骨骼 Socket 发射特效。</summary>
        public void PlayCue(FigureRig rig, VfxCue cue, FigureRig target = null, float boardScale = 1f)
        {
            if (!rig || cue == null) return;
            EnsureInit();
            var src = rig.GetSocket(cue.socket);
            if (!src) return;

            if (cue.customPrefab && cue.mode != VfxSpawnMode.Projectile)
            {
                var inst = Instantiate(cue.customPrefab, src.position, src.rotation);
                if (cue.mode == VfxSpawnMode.AttachToSocket) inst.transform.SetParent(src, true);
                inst.transform.localScale *= Mathf.Max(0.05f, cue.scale * boardScale);
                customInsts.Add(new CustomInst { go = inst, dieAt = Time.time + Mathf.Max(0.15f, cue.duration) });
                return;
            }

            switch (cue.mode)
            {
                case VfxSpawnMode.AttachToSocket:
                    SpawnOrb(src, cue.color, cue.duration, 0.008f * cue.scale * boardScale, 0.024f * cue.scale * boardScale);
                    break;
                case VfxSpawnMode.WorldBurst:
                    SpawnRing(src.position, src.rotation, cue.color, cue.duration, 0.008f * cue.scale * boardScale, 0.045f * cue.scale * boardScale);
                    break;
                case VfxSpawnMode.Projectile:
                {
                    var tgt = target ? target.GetSocket(SocketId.Chest) : null;
                    Vector3 endPos = tgt ? tgt.position : src.position + src.forward * (0.28f * boardScale);
                    SpawnProjectile(src.position, tgt, endPos, cue.color, cue.secondaryColor, cue.projectileSpeed * boardScale, cue.arcHeight, cue.scale * boardScale, cue.hitPrefab);
                    break;
                }
                case VfxSpawnMode.Beam:
                {
                    var tgt = target ? target.GetSocket(SocketId.Chest) : null;
                    if (tgt) SpawnBeam(src, tgt, cue.color, cue.duration, 0.0055f * cue.scale * boardScale);
                    break;
                }
                case VfxSpawnMode.MeleeTrail:
                    BeginMeleeTrail(rig.GetHashCode(), rig, cue.color);
                    break;
            }
        }

        /// <summary>开启 / 维持某角色的武器刀光拖尾（实时采样 Socket_Weapon_Base → Socket_Weapon_Tip）。</summary>
        public void UpdateMeleeTrail(int ownerKey, FigureRig rig, bool emitting, int team, Color? overrideColor = null)
        {
            EnsureInit();
            if (!emitting)
            {
                if (activeTrails.TryGetValue(ownerKey, out var t)) t.emitting = false;
                return;
            }
            if (!rig) return;
            var col = overrideColor ?? (team == 0 ? new Color(.68f, .79f, .88f, .36f)
                                                  : new Color(1f, .78f, .52f, .38f));
            BeginMeleeTrail(ownerKey, rig, col);
        }

        void BeginMeleeTrail(int ownerKey, FigureRig rig, Color color)
        {
            if (!activeTrails.TryGetValue(ownerKey, out var tr))
            {
                tr = trailPool.Count > 0 ? trailPool.Pop() : CreateTrail();
                tr.samples.Clear();
                tr.fade = 1f;
                tr.go.SetActive(true);
                activeTrails[ownerKey] = tr;
            }
            tr.baseSocket = rig.GetSocket(SocketId.WeaponBase);
            tr.tipSocket = rig.GetSocket(SocketId.WeaponTip);
            tr.color = color;
            tr.emitting = true;
            tr.fade = 1f;
        }

        /// <summary>在武器发射口（Socket_Weapon_Muzzle）触发风格化开火/施法闪光。</summary>
        public void PlayMuzzleFlash(FigureRig rig, int team, float scale = 1f)
        {
            if (!rig) return;
            EnsureInit();
            var m = rig.GetSocket(SocketId.WeaponMuzzle);
            // An arrow leaving the bow has no luminous muzzle disc.
            if (Settings.Era == 0) return;
            var col = Settings.Era switch
            {
                2 => new Color(1f,.73f,.41f,.9f),
                3 => team == 0 ? new Color(.43f,.87f,1f,.82f) : new Color(1f,.52f,.29f,.82f),
                4 => new Color(.81f,.69f,1f,.82f),
                _ => team == 0 ? BlueEdge : RedEdge
            };
            SpawnOrb(m, col, .075f, .004f * scale, .010f * scale);
        }

        /// <summary>在目标胸口（Socket_Chest）触发风格化受击爆发（面向相机展开十字星芒冲击环）。</summary>
        public void PlayChestHit(FigureRig targetRig, int attackerTeam, float scale = 1f)
        {
            if (!targetRig) return;
            EnsureInit();
            var c = targetRig.GetSocket(SocketId.Chest);
            var col = attackerTeam == 0 ? BlueEdge : RedEdge;
            var eyeCam = FlyCam.On && FlyCam.Cam ? FlyCam.Cam : Camera.main;
            Quaternion ringRot = eyeCam
                ? Quaternion.FromToRotation(Vector3.up, (eyeCam.transform.position - c.position).normalized)
                : Quaternion.identity;
            SpawnRing(c.position, ringRot, col, 0.24f, 0.005f * scale, 0.030f * scale);
            SpawnOrb(c, Color.white, 0.14f, 0.006f * scale, 0.017f * scale);
        }

        /// <summary>
        /// 实体扫码 / 卡槽落地召唤仪式：在世界坐标（或 Socket_Root）展开旋转魔法阵 + 冲天风格化光柱。
        /// </summary>
        public void PlaySummonPillar(Vector3 worldPos, Color color, float scale = 1f, float duration = 1.25f)
        {
            EnsureInit();
            SpawnRing(worldPos + Vector3.up * 0.004f, Quaternion.identity, color, duration, 0.015f * scale, 0.095f * scale);
            SpawnRing(worldPos + Vector3.up * 0.008f, Quaternion.identity, Color.white, duration * 0.65f, 0.01f * scale, 0.065f * scale);
            var b = pillarPool.Count > 0 ? pillarPool.Pop() : CreateBurst("Pillar", pillarMesh, true);
            b.attachTo = null;
            b.worldPos = worldPos;
            b.worldRot = Quaternion.identity;
            b.color = color;
            b.age = 0f;
            b.dur = duration;
            b.s0 = 0.038f * scale;
            b.s1 = 0.058f * scale;
            b.go.SetActive(true);
            activeBursts.Add(b);
        }

        /// <summary>清空全部活跃特效（切场景/重开对局时调用）。</summary>
        public void ClearAll()
        {
            foreach (var tr in activeTrails.Values) { tr.go.SetActive(false); trailPool.Push(tr); }
            activeTrails.Clear();
            foreach (var b in activeBursts) { b.go.SetActive(false); ReturnBurst(b); }
            activeBursts.Clear();
            foreach (var p in activeProjs) { p.go.SetActive(false); projPool.Push(p); }
            activeProjs.Clear();
            foreach (var bm in activeBeams) { bm.lr.gameObject.SetActive(false); beamPool.Push(bm); }
            activeBeams.Clear();
            foreach (var c in customInsts) if (c.go) Destroy(c.go);
            customInsts.Clear();
        }

        // ------------------------------------------------------------ 每帧更新

        readonly List<int> deadTrailKeys = new();
        readonly List<Vector3> tVerts = new(64);
        readonly List<Vector2> tUvs = new(64);
        readonly List<Color32> tCols = new(64);
        readonly List<int> tTris = new(128);

        void LateUpdate()
        {
            if (Frozen) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            UpdateTrails(dt);
            UpdateBursts(dt);
            UpdateProjectiles(dt);
            UpdateBeams(dt);

            for (int i = customInsts.Count - 1; i >= 0; i--)
            {
                if (Time.time >= customInsts[i].dieAt)
                {
                    if (customInsts[i].go) Destroy(customInsts[i].go);
                    customInsts.RemoveAt(i);
                }
            }
        }

        void UpdateTrails(float dt)
        {
            deadTrailKeys.Clear();
            const float sampleLife = .085f;
            foreach (var kv in activeTrails)
            {
                var tr = kv.Value;
                if (!tr.baseSocket || !tr.tipSocket || !tr.baseSocket.gameObject.activeInHierarchy)
                    tr.emitting = false;
                if (tr.emitting)
                {
                    var b = tr.baseSocket.position;
                    var t = tr.tipSocket.position;
                    // 若兵器端点过近，略微沿前向撑开避免零面积退化
                    if ((t - b).sqrMagnitude < 1e-6f) t = b + tr.tipSocket.forward * 0.025f;
                    // Avoid streaks connecting separate swings or a repositioned board.
                    if (tr.samples.Count > 0 && (Vector3.Lerp(b, t, .5f) - tr.samples[^1].b).sqrMagnitude > (t - b).sqrMagnitude * 4f)
                        tr.samples.Clear();
                    tr.samples.Add((Vector3.Lerp(b, t, .5f), t, 0f));
                    if (tr.samples.Count > 16) tr.samples.RemoveAt(0);
                }
                for (int i = tr.samples.Count - 1; i >= 0; i--)
                {
                    var s = tr.samples[i];
                    s.age += dt;
                    if (s.age >= sampleLife) tr.samples.RemoveAt(i);
                    else tr.samples[i] = s;
                }
                if (!tr.emitting) tr.fade -= dt / sampleLife;
                if (tr.samples.Count < 2)
                {
                    tr.mesh.Clear();
                    if (!tr.emitting && tr.fade <= 0f) deadTrailKeys.Add(kv.Key);
                    continue;
                }

                tVerts.Clear(); tUvs.Clear(); tCols.Clear(); tTris.Clear();
                int n = tr.samples.Count;
                Color baseCol = tr.color;
                float fadeMul = Mathf.Clamp01(tr.fade);
                for (int i = 0; i < n; i++)
                {
                    float u = i / (float)(n - 1);
                    float life = Mathf.Clamp01(1f - tr.samples[i].age / sampleLife) * fadeMul;
                    tVerts.Add(tr.samples[i].b);
                    tVerts.Add(tr.samples[i].t);
                    tUvs.Add(new Vector2(u, 0f));
                    tUvs.Add(new Vector2(u, 1f));
                    byte rBase = (byte)Mathf.RoundToInt(baseCol.r * 255f);
                    byte gBase = (byte)Mathf.RoundToInt(baseCol.g * 255f);
                    byte bBase = (byte)Mathf.RoundToInt(baseCol.b * 255f);
                    byte rTip = (byte)Mathf.RoundToInt(Mathf.Lerp(baseCol.r, 1f, 0.42f) * 255f);
                    byte gTip = (byte)Mathf.RoundToInt(Mathf.Lerp(baseCol.g, 1f, 0.42f) * 255f);
                    byte bTip = (byte)Mathf.RoundToInt(Mathf.Lerp(baseCol.b, 1f, 0.42f) * 255f);
                    tCols.Add(new Color32(rBase, gBase, bBase, (byte)Mathf.RoundToInt(baseCol.a * life * 0.40f * 255f)));
                    tCols.Add(new Color32(rTip, gTip, bTip, (byte)Mathf.RoundToInt(baseCol.a * life * 255f)));
                    if (i < n - 1)
                    {
                        int k = i * 2;
                        tTris.Add(k); tTris.Add(k + 1); tTris.Add(k + 2);
                        tTris.Add(k + 1); tTris.Add(k + 3); tTris.Add(k + 2);
                    }
                }
                tr.mesh.Clear();
                tr.mesh.SetVertices(tVerts);
                tr.mesh.SetUVs(0, tUvs);
                tr.mesh.SetColors(tCols);
                tr.mesh.SetTriangles(tTris, 0);
                // SetTriangles already updates bounds. Fade and colour are in the
                // vertices, so a second per-renderer material override is redundant.
            }
            foreach (var k in deadTrailKeys)
            {
                var tr = activeTrails[k];
                tr.go.SetActive(false);
                trailPool.Push(tr);
                activeTrails.Remove(k);
            }
        }

        void UpdateBursts(float dt)
        {
            for (int i = activeBursts.Count - 1; i >= 0; i--)
            {
                var b = activeBursts[i];
                b.age += dt;
                float u = Mathf.Clamp01(b.age / Mathf.Max(0.01f, b.dur));
                if (u >= 1f)
                {
                    b.go.SetActive(false);
                    ReturnBurst(b);
                    activeBursts.RemoveAt(i);
                    continue;
                }
                float ease = 1f - (1f - u) * (1f - u);
                if (b.attachTo) b.go.transform.SetPositionAndRotation(b.attachTo.position, b.attachTo.rotation);
                else b.go.transform.SetPositionAndRotation(b.worldPos, b.worldRot);

                if (b.isPillar)
                {
                    float r = Mathf.Lerp(b.s0, b.s1, ease);
                    float h = (0.135f + 0.035f * ease) * (b.s1 / 0.058f);
                    b.go.transform.localScale = new Vector3(r, h, r);
                    b.go.transform.Rotate(0f, dt * 110f, 0f, Space.Self);

                    float alpha = (1f - u) * (u < 0.16f ? u / 0.16f : 1f);
                    if (b.instMat)
                    {
                        b.instMat.SetColor(OuterColorId, b.color);
                        b.instMat.SetColor(CoreColorId, Color.Lerp(b.color, Color.white, 0.72f));
                        b.instMat.SetColor(EdgeColorId, Color.Lerp(b.color, new Color(1f, 0.88f, 0.45f, 1f), 0.5f));
                        b.instMat.SetFloat(DissolveId, Mathf.Pow(u, 1.25f));
                        b.instMat.SetColor(BaseColorId, new Color(1f, 1f, 1f, alpha));
                    }
                    continue;
                }
                else
                {
                    float s = Mathf.Lerp(b.s0, b.s1, ease);
                    b.go.transform.localScale = Vector3.one * s;
                }
                var col = b.color;
                col.a *= (1f - u) * (u < 0.15f ? u / 0.15f : 1f);
                b.r.GetPropertyBlock(mpb);
                mpb.SetColor(BaseColorId, col);
                b.r.SetPropertyBlock(mpb);
            }
        }

        void UpdateProjectiles(float dt)
        {
            for (int i = activeProjs.Count - 1; i >= 0; i--)
            {
                var p = activeProjs[i];
                if (p.targetSocket && p.targetSocket.gameObject.activeInHierarchy) p.p1 = p.targetSocket.position;
                p.age += dt;
                float u = Mathf.Clamp01(p.age / Mathf.Max(0.05f, p.dur));
                float dist = Vector3.Distance(p.p0, p.p1);
                var pos = Vector3.Lerp(p.p0, p.p1, u) + Vector3.up * (Mathf.Sin(u * Mathf.PI) * dist * p.arc);
                p.go.transform.position = pos;
                p.go.transform.localScale = Vector3.one * (0.011f * p.scale * (1f + 0.2f * Mathf.Sin(p.age * 28f)));
                if (u >= 1f)
                {
                    if (p.customHitPrefab)
                    {
                        var h = Instantiate(p.customHitPrefab, p.p1, Quaternion.identity);
                        customInsts.Add(new CustomInst { go = h, dieAt = Time.time + 1.2f });
                    }
                    else
                    {
                        SpawnRing(p.p1, Quaternion.identity, p.hitColor, 0.3f, 0.008f * p.scale, 0.042f * p.scale);
                        SpawnOrb(null, p.hitColor, 0.18f, 0.01f * p.scale, 0.025f * p.scale, p.p1);
                    }
                    p.go.SetActive(false);
                    projPool.Push(p);
                    activeProjs.RemoveAt(i);
                }
            }
        }

        void UpdateBeams(float dt)
        {
            for (int i = activeBeams.Count - 1; i >= 0; i--)
            {
                var bm = activeBeams[i];
                bm.age += dt;
                float u = Mathf.Clamp01(bm.age / Mathf.Max(0.02f, bm.dur));
                if (u >= 1f || !bm.fromSocket || !bm.toSocket)
                {
                    bm.lr.gameObject.SetActive(false);
                    beamPool.Push(bm);
                    activeBeams.RemoveAt(i);
                    continue;
                }
                bm.lr.SetPosition(0, bm.fromSocket.position);
                bm.lr.SetPosition(1, bm.toSocket.position);
                float pulse = 1f + 0.25f * Mathf.Sin(bm.age * 45f);
                bm.lr.widthMultiplier = bm.width * pulse * (1f - 0.5f * u);
                var col = bm.color; col.a *= (1f - u * 0.7f);
                bm.lr.GetPropertyBlock(mpb);
                mpb.SetColor(BaseColorId, col);
                bm.lr.SetPropertyBlock(mpb);
            }
        }

        // ------------------------------------------------------------ 对象池构造辅助

        MeleeTrailInst CreateTrail()
        {
            var go = new GameObject("Vfx_MeleeTrail");
            go.transform.SetParent(transform, false);
            var mesh = new Mesh { name = "MeleeTrailMesh" }; mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = trailMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return new MeleeTrailInst { go = go, mesh = mesh, r = r };
        }

        BurstInst CreateBurst(string tag, Mesh mesh, bool pillar, Material overrideMat = null)
        {
            var go = new GameObject("Vfx_" + tag);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            Material instMat = null;
            if (pillar && pillarMagicMat)
            {
                instMat = new Material(pillarMagicMat) { name = "M_SocketPillarInst" };
                ownedMaterials.Add(instMat);
                r.sharedMaterial = instMat;
            }
            else
            {
                r.sharedMaterial = overrideMat ? overrideMat : glowMat;
            }
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return new BurstInst { go = go, r = r, instMat = instMat, isPillar = pillar };
        }

        void ReturnBurst(BurstInst b)
        {
            if (b.isPillar) pillarPool.Push(b);
            else if (b.go.name.Contains("Orb")) orbPool.Push(b);
            else ringPool.Push(b);
        }

        void SpawnRing(Vector3 pos, Quaternion rot, Color col, float dur, float s0, float s1)
        {
            var b = ringPool.Count > 0 ? ringPool.Pop() : CreateBurst("Ring", ringMesh, false);
            b.attachTo = null; b.worldPos = pos; b.worldRot = rot; b.color = col;
            b.age = 0f; b.dur = dur; b.s0 = s0; b.s1 = s1;
            b.go.SetActive(true); activeBursts.Add(b);
        }

        void SpawnOrb(Transform attach, Color col, float dur, float s0, float s1, Vector3? fallbackPos = null)
        {
            var b = orbPool.Count > 0 ? orbPool.Pop() : CreateBurst("Orb", orbMesh, false, starMat);
            b.attachTo = attach; b.worldPos = attach ? attach.position : (fallbackPos ?? Vector3.zero);
            b.worldRot = Quaternion.identity; b.color = col;
            b.age = 0f; b.dur = dur; b.s0 = s0; b.s1 = s1;
            b.go.SetActive(true); activeBursts.Add(b);
        }

        void SpawnProjectile(Vector3 p0, Transform targetSocket, Vector3 p1, Color col, Color hitCol, float speed, float arc, float scale, GameObject customHit)
        {
            ProjInst p;
            if (projPool.Count > 0) p = projPool.Pop();
            else
            {
                var go = new GameObject("Vfx_Proj"); go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = orbMesh;
                var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = starMat ? starMat : glowMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                p = new ProjInst { go = go, r = r };
            }
            p.p0 = p0; p.p1 = p1; p.targetSocket = targetSocket; p.color = col; p.hitColor = hitCol;
            p.age = 0f; p.dur = Mathf.Clamp(Vector3.Distance(p0, p1) / Mathf.Max(0.2f, speed), 0.14f, 1.2f);
            p.arc = arc; p.scale = scale; p.customHitPrefab = customHit;
            p.r.GetPropertyBlock(mpb); mpb.SetColor(BaseColorId, col); p.r.SetPropertyBlock(mpb);
            p.go.transform.position = p0; p.go.SetActive(true);
            activeProjs.Add(p);
        }

        void SpawnBeam(Transform from, Transform to, Color col, float dur, float width)
        {
            BeamInst bm;
            if (beamPool.Count > 0) bm = beamPool.Pop();
            else
            {
                var go = new GameObject("Vfx_Beam"); go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.sharedMaterial = glowMat; lr.useWorldSpace = true; lr.positionCount = 2; lr.numCapVertices = 2;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                bm = new BeamInst { lr = lr };
            }
            bm.fromSocket = from; bm.toSocket = to; bm.color = col; bm.age = 0f; bm.dur = dur; bm.width = width;
            bm.lr.gameObject.SetActive(true);
            activeBeams.Add(bm);
        }

        // ------------------------------------------------------------ 轻量程序化网格

        static Mesh BuildRingMesh(int seg, float inner, float outer)
        {
            var m = new Mesh { name = "VfxRing" };
            var v = new Vector3[(seg + 1) * 2]; var u = new Vector2[(seg + 1) * 2]; var c = new Color[(seg + 1) * 2]; var t = new int[seg * 6];
            for (int i = 0; i <= seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg, cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                v[i * 2] = new Vector3(cs * inner, 0f, sn * inner);
                v[i * 2 + 1] = new Vector3(cs * outer, 0f, sn * outer);
                u[i * 2] = new Vector2((float)i / seg, 0f); u[i * 2 + 1] = new Vector2((float)i / seg, 1f);
                c[i * 2] = Color.white; c[i * 2 + 1] = Color.white;
                if (i < seg)
                {
                    int k = i * 2, ti = i * 6;
                    t[ti] = k; t[ti + 1] = k + 2; t[ti + 2] = k + 1;
                    t[ti + 3] = k + 1; t[ti + 4] = k + 2; t[ti + 5] = k + 3;
                }
            }
            m.vertices = v; m.uv = u; m.colors = c; m.triangles = t; m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        /// <summary>底部微敞、中腰收束、顶部自然收尖的多段平滑星尘流光柱网格。</summary>
        static Mesh BuildPillarMesh(int seg, int rings)
        {
            var m = new Mesh { name = "VfxPillar" };
            int cols = seg + 1;
            int rows = rings + 1;
            var v = new Vector3[cols * rows];
            var u = new Vector2[cols * rows];
            var c = new Color[cols * rows];
            var t = new int[seg * rings * 6];
            for (int r = 0; r <= rings; r++)
            {
                float fy = r / (float)rings;
                // 底部 r=1.0 -> 中腰 0.62 -> 顶部收尖 0.35
                float rad = Mathf.Lerp(1.0f, 0.35f, Mathf.Pow(fy, 0.72f)) * (1f - 0.14f * Mathf.Sin(fy * Mathf.PI));
                for (int i = 0; i <= seg; i++)
                {
                    float a = i * Mathf.PI * 2f / seg;
                    int idx = r * cols + i;
                    v[idx] = new Vector3(Mathf.Cos(a) * rad, fy, Mathf.Sin(a) * rad);
                    u[idx] = new Vector2(i / (float)seg, fy);
                    c[idx] = Color.white;
                }
            }
            int ti = 0;
            for (int r = 0; r < rings; r++)
                for (int i = 0; i < seg; i++)
                {
                    int k = r * cols + i;
                    t[ti++] = k; t[ti++] = k + 1; t[ti++] = k + cols;
                    t[ti++] = k + 1; t[ti++] = k + cols + 1; t[ti++] = k + cols;
                }
            m.vertices = v; m.uv = u; m.colors = c; m.triangles = t;
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }

        static Mesh BuildCrossStarMesh()
        {
            var m = new Mesh { name = "VfxCrossStar" };
            m.vertices = new[]
            {
                // XY 面
                new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f),
                // ZY 面
                new Vector3(0f, -1f, -1f), new Vector3(0f, -1f, 1f), new Vector3(0f, 1f, 1f), new Vector3(0f, 1f, -1f),
                // XZ 面
                new Vector3(-1f, 0f, -1f), new Vector3(1f, 0f, -1f), new Vector3(1f, 0f, 1f), new Vector3(-1f, 0f, 1f)
            };
            m.uv = new[]
            {
                new Vector2(0,0), new Vector2(1,0), new Vector2(1,1), new Vector2(0,1),
                new Vector2(0,0), new Vector2(1,0), new Vector2(1,1), new Vector2(0,1),
                new Vector2(0,0), new Vector2(1,0), new Vector2(1,1), new Vector2(0,1)
            };
            var cols = new Color[12];
            for (int i = 0; i < 12; i++) cols[i] = Color.white;
            m.colors = cols;
            m.triangles = new[]
            {
                0,1,2, 0,2,3,
                4,5,6, 4,6,7,
                8,9,10, 8,10,11
            };
            m.RecalculateNormals(); m.RecalculateBounds();
            return m;
        }
    }
}
