using System.Collections.Generic;
using UnityEngine;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 战场的显示：每个模拟士兵一枚棋子（Prefabs/Figures/&lt;兵种&gt;），飞行 / 插地的箭和投矛（对象池）。
    /// 落地用地形网格的射线（Terrain 上的 MeshCollider），不是高度函数。
    /// </summary>
    public class BattleView : MonoBehaviour
    {
        [System.Serializable] public class TroopPrefab { public string troop; public GameObject prefab; }
        public TroopPrefab[] prefabs;
        /// <summary>哥特时代的兵种（Settings.Era == 1）；某个兵种缺预制体时退回原版。</summary>
        public TroopPrefab[] prefabsGothic;
        /// <summary>未来时代（Settings.Era = 3）的棋子；缺的兵种退回原版。</summary>
        public TroopPrefab[] prefabsFuture;
        /// <summary>现代时代（Settings.Era = 2，11-13）的棋子；缺的兵种退回原版。</summary>
        public TroopPrefab[] prefabsModern;
        /// <summary>深空风格（下标 4）的兵种预制体。</summary>
        public TroopPrefab[] prefabsSpace;
        /// <summary>深空的弹道：我军青蓝等离子、敌军琥珀焊枪火（复用光束预制体）。</summary>
        public Material boltMatSpaceOurs, boltMatSpaceTheirs;
        public GameObject arrowPrefab, javelinPrefab;
        /// <summary>未来时代（11-12）：箭 / 标枪都画成一道光束（细长发光柱），我军天青、敌军紫；命中后消失，不插在地上。</summary>
        public GameObject boltPrefab; public Material boltMatOurs, boltMatFoe;
        /// <summary>现代时代：枪弹画成一道暖黄的曳光（同一个光束预制体、两边同色）；标枪（钢筋投矛）照旧用标枪模型。</summary>
        public Material boltMatTracer;
        readonly List<GameObject> boltPool = new(); readonly List<Renderer> boltR = new(); readonly List<int> boltTeam = new();
        public MeshCollider terrainCollider;
        /// <summary>攻城大城门视图控制组件（为空时 Build 自动在沙盘下查找）。</summary>
        public SiegeGateView gateView;
        /// <summary>MOBA 策略沙盘视图（为空时 Build 自动在沙盘下查找）。</summary>
        public MobaArenaView mobaView;

        Battle battle;
        Transform armies, missiles;
        FogOfWarView fogView;
        readonly Dictionary<int, FigureView> views = new();
        readonly Dictionary<string, GameObject> byTroop = new();
        readonly List<GameObject> arrowPool = new(), javelinPool = new();
        Transform board;
        /// <summary>12-09：己方兵进草丛时那丛灌木网点半透明（MOBA 棋盘才有）。</summary>
        public BushVeil Bushes { get; private set; }
        /// <summary>桌面与 4m MR 巨台模式棋子外观放大倍数（模拟层碰撞不变，仅放大渲染尺度以增强棋子辨识度与压迫感）。</summary>
        public const float TableFigureMul = 2.45f;
        // 征战普通兵和队长沿用 12 月 15 日的桌面尺寸，首领保留完整的模式倍率。
        const float CampaignFigureMul = 1.90f;
        /// <summary>1:1 全沉浸战场模式棋子外观倍数：适度放大至 1.35x 增强战场压迫感，同时保留真人比例体量感。</summary>
        public const float ImmersiveFigureMul = 1.35f;
        float sizeMul = TableFigureMul;
        float FigureScale(Agent agent) =>
            battle.IsExpedition && agent != battle.Boss ? Mathf.Min(sizeMul, CampaignFigureMul) : sizeMul;
        // 旗牌挂点需要给最高的棋子留出空间。
        public float CurrentFigureMul => sizeMul;
        const int GridW = 165, GridH = 141;
        float[] groundY;
        Vector3[] groundN;
        bool groundBaked;
        Mesh arenaDisplay;
        Transform arenaDetails;
        readonly SoleGrounding.Buffer bootBuffer = new();
        Material collectorRingMat, bannerPoleMat, bannerClothBlueMat, bannerClothRedMat;

        public IReadOnlyDictionary<int, FigureView> Views => views;

        /// <summary>某个风格下某个兵种的棋子预制体（该风格没有就退回原版）。指挥台的风格小人用。</summary>
        public GameObject PrefabFor(int era, string troop)
        {
            var set = era == 1 ? prefabsGothic : era == 2 ? prefabsModern : era == 3 ? prefabsFuture : era == 4 ? prefabsSpace : null;
            if (set != null) foreach (var p in set) if (p.troop == troop && p.prefab) return p.prefab;
            foreach (var p in prefabs) if (p.troop == troop) return p.prefab;
            return null;
        }

        /// <summary>
        /// 戳兵互动里“朝你放一发”：一支只有样子的箭 / 光束 / 投矛从这个兵飞向玩家的手指（0.25–0.6 秒），到了就消失。不进模拟，不伤人。
        /// </summary>
        public void FireAt(FigureView v, Vector3 target)
        {
            if (!missiles || v == null || !v.Root || !isActiveAndEnabled) return;
            StartCoroutine(Fly(v, target));
        }

        System.Collections.IEnumerator Fly(FigureView v, Vector3 target)
        {
            var a = v.Agent; var w = AgentOps.WeaponOf(a);
            int era = Settings.Era;
            bool thrown = w.Cls == WeaponClass.Thrown;
            bool bolt = !thrown && boltPrefab && (era == 3 || era == 4 && boltMatSpaceOurs || era == 2 && boltMatTracer);
            var pf = thrown ? javelinPrefab : bolt ? boltPrefab : arrowPrefab;
            if (!pf) yield break;
            var go = Instantiate(pf, missiles, false);
            if (bolt)
            {
                var m = era == 2 ? boltMatTracer : era == 4 ? (a.Team == 0 ? boltMatSpaceOurs : boltMatSpaceTheirs) : (a.Team == 0 ? boltMatOurs : boltMatFoe);
                foreach (var r in go.GetComponentsInChildren<Renderer>()) if (m) r.sharedMaterial = m;
            }
            float k = board.lossyScale.x;
            var muzzle = v.Rig ? v.Rig.GetSocket(SocketId.WeaponMuzzle) : null;
            var from = muzzle ? muzzle.position : (v.Root.transform.position + board.up * (1.5f * BoardMap.Yard * k));
            if (SocketVfxSystem.Instance && v.Rig) SocketVfxSystem.Instance.PlayMuzzleFlash(v.Rig, a.Team, k / BoardMap.BoardScale);
            float dist = Vector3.Distance(from, target), dur = Mathf.Clamp(dist / (0.9f * k), 0.25f, 0.6f);
            float arc = bolt ? 0f : dist * 0.12f;
            var prev = from;
            for (float t = 0f; t < dur && go; t += Time.deltaTime)
            {
                float u = t / dur;
                var p = Vector3.Lerp(from, target, u) + Vector3.up * (Mathf.Sin(u * Mathf.PI) * arc);
                var d = p - prev;
                go.transform.position = p;
                if (d.sqrMagnitude > 1e-10f) go.transform.rotation = Quaternion.LookRotation(-d.normalized, Vector3.up);   // 箭 / 光束的约定：沿 −Z 朝前
                prev = p;
                yield return null;
            }
            if (go) Destroy(go);
        }

        /// <summary>两军整体缩放（换风格时旧的缩下去、新的长出来）。</summary>
        public void ArmiesScale(float k) { if (armies) armies.localScale = Vector3.one * k; }

        public void Build(Battle b, Transform boardRoot)
        {
            Clear();
            battle = b;
            board = boardRoot;
            if (TryGetComponent<Campaign.CampaignScenery>(out var scenery))
            {
                var surface = b.IsExpedition ? (b.Siege ? scenery.siege : scenery.field) : scenery.arena;
                // The wheel tracks use a render-only UV stream. Keep raycasts and
                // the boot height cache on the original arena mesh.
                bool firstArena = !b.IsExpedition && !arenaDisplay && surface && surface.isReadable &&
                                  Settings.Era == 0 && BoardLook.Grim;
                if (firstArena) arenaDisplay = Campaign.ArenaRoads.RenderMesh(surface);
                if (surface && (terrainCollider.sharedMesh != surface || firstArena))
                {
                    terrainCollider.GetComponent<MeshFilter>().sharedMesh = !b.IsExpedition && arenaDisplay ? arenaDisplay : surface;
                    if (terrainCollider.sharedMesh != surface) terrainCollider.sharedMesh = surface;
                    // A mode switch can change the mesh after EraLook has run.
                    if (terrainCollider.TryGetComponent<TableSurface>(out var cache))
                        cache.Refresh(terrainCollider.GetComponent<Renderer>());
                    groundBaked = false;
                }
            }
            if (!gateView && boardRoot) gateView = boardRoot.GetComponentInChildren<SiegeGateView>(true);
            var fort = boardRoot.Find("SiegeFortress");
            if (fort) fort.gameObject.SetActive(b.Siege);
            if (gateView && b.Siege) gateView.ResetGate();
            if (!mobaView && boardRoot) mobaView = boardRoot.GetComponentInChildren<MobaArenaView>(true);
            if (mobaView)
            {
                mobaView.gameObject.SetActive(b.Moba != null);
                if (b.Moba != null) mobaView.ResetArena();
            }
            Bushes = b.Moba != null ? BushVeil.Build(boardRoot) : null;
            byTroop.Clear();
            foreach (var p in prefabs) byTroop[p.troop] = p.prefab;
            var eraSet = Settings.Era == 1 ? prefabsGothic : Settings.Era == 2 ? prefabsModern : Settings.Era == 3 ? prefabsFuture : Settings.Era == 4 ? prefabsSpace : null;
            if (eraSet != null) foreach (var p in eraSet) if (p.prefab) byTroop[p.troop] = p.prefab;
            armies = new GameObject("Armies").transform;
            armies.SetParent(boardRoot, false);
            missiles = new GameObject("Missiles").transform;
            missiles.SetParent(boardRoot, false);
            BakeGroundTable();
            bootBuffer.SetSurface(terrainCollider, board);
            if (!b.IsExpedition && Settings.Era == 0 && BoardLook.Grim) ShowArenaDetails();
            if (b.Moba != null && boardRoot)
            {
                var fogGo = new GameObject("FogOfWarOverlay");
                fogGo.transform.SetParent(boardRoot, false);
                fogView = fogGo.AddComponent<FogOfWarView>();
                fogView.Build(b, this, boardRoot);
            }
            foreach (var a in b.Agents) Spawn(a);
            if (b.Moba != null && !b.Winner.HasValue)
            {
                b.Moba.Fog.Update(b, 0.0, force: true);
                foreach (var v in views.Values)
                {
                    bool vis = v.Agent.Alive
                        ? b.Moba.Fog.IsAgentVisibleTo(0, v.Agent, b)
                        : (v.Agent.Team == 0 || b.Moba.Fog.IsPointVisible(0, v.Agent.X, v.Agent.Z));
                    v.SetFogVisible(vis);
                }
                if (fogView) fogView.Sync(0f);
            }
        }

        void ShowArenaDetails()
        {
            if (arenaDetails) { arenaDetails.gameObject.SetActive(true); return; }
            if (!terrainCollider || !terrainCollider.TryGetComponent<EraLook>(out var look)) return;
            var grain = look.modRoad ? look.modRoad : look.grimRockTex;
            if (!grain) return;
            arenaDetails = new GameObject("Arena roads").transform;
            arenaDetails.SetParent(board,false);
            // Shared across both seats, deployments and restarts. The baked arena
            // scatter already excludes the road, so no tiles need to be replaced.
            new Campaign.RoadVerge(this).Build(arenaDetails,grain,null);
        }

        void OnDestroy()
        {
            bootBuffer.Clear();
            if (arenaDisplay) Destroy(arenaDisplay);
            if (arenaDetails) Destroy(arenaDetails.gameObject);
        }

        public void Clear()
        {
            if (arenaDetails) arenaDetails.gameObject.SetActive(false);
            if (TryGetComponent<Campaign.CampaignScenery>(out var scenery)) scenery.Clear();
            foreach (var v in views.Values) v.Destroy();
            views.Clear();
            bootBuffer.Clear();
            arrowPool.Clear(); javelinPool.Clear(); boltPool.Clear(); boltR.Clear(); boltTeam.Clear();
            if (fogView) { Destroy(fogView.gameObject); fogView = null; }
            if (armies) Destroy(armies.gameObject);
            if (missiles) Destroy(missiles.gameObject);
            if (SocketVfxSystem.Instance) SocketVfxSystem.Instance.ClearAll();
            FigureView.Victor = null;
        }

        static readonly Dictionary<(Material, Color), Material> clothTinted = new();
        static readonly int ClothTintId = Shader.PropertyToID("_ClothTint");
        /// <summary>专属皮肤：布料分区染色。写在材质副本上（按 原材质 + 颜色 缓存），不走 MPB，免得被 FigureView 的状态染色清掉。</summary>
        static void ApplyClothTint(GameObject root, Color tint)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var ms = r.sharedMaterials; bool changed = false;
                for (int i = 0; i < ms.Length; i++)
                {
                    var m = ms[i];
                    if (!m || !m.HasProperty(ClothTintId)) continue;
                    if (!clothTinted.TryGetValue((m, tint), out var t) || !t)
                    {
                        t = new Material(m) { name = m.name + "_cloth" };
                        t.SetColor(ClothTintId, tint);
                        clothTinted[(m, tint)] = t;
                    }
                    ms[i] = t; changed = true;
                }
                if (changed) r.sharedMaterials = ms;
            }
        }

        void Spawn(Agent a)
        {
            if (views.ContainsKey(a.Id)) return;
            bool collector = false;
            if (a.Team == 0 && battle?.Moba != null)
            {
                string grp = Groups.MobaSquadForTroop(a.Troop.Id, a.Troop.Role);
                string slotKind = grp == Groups.Inf ? "siege" : grp == Groups.Ha ? "spear" : grp == Groups.Cav ? "raid" : "archer";
                collector = battle.Moba.Loadouts != null && battle.Moba.Loadouts.Length > 0 && battle.Moba.Loadouts[0].HasCollectorSkinForSlot(slotKind);
            }
            GameObject pf = null;
            if (a.Rebel)
                pf = PrefabFor(0, a.Troop.Id == "cl_hunter" ? "kd_archer" : a.Troop.Id == "cl_guardian" ? "kd_guard" : "kd_footman");
            else if (a.Team == 1 && battle.ExpeditionChapter > 0)
                pf = PrefabFor(battle.ExpeditionChapter == 1 ? 1 : 4, a.Troop.Model);
            if (collector)
                pf = PrefabFor(1, a.Troop.Id) ?? PrefabFor(1, a.Troop.Model);
            // 12-15 肉鸽战役里己方部队穿军需处买的皮肤（现成 = 换模型；专属 = 换模型 + 布料染色）
            Color? skinTint = null;
            if (a.Team == 0 && !a.Rebel && battle.IsExpedition)
            {
                var (skinPf, tint) = Campaign.SkinStore.Look(a.Troop.Id);
                if (skinPf) pf = skinPf;
                skinTint = tint;
            }
            if (!pf && (!byTroop.TryGetValue(a.Troop.Id, out pf) || !pf) && (!byTroop.TryGetValue(a.Troop.Model, out pf) || !pf))
                return;

            var v = new FigureView(a, pf, armies, Ground, bootBuffer);
            views[a.Id] = v;
            if (skinTint.HasValue && v.Root) ApplyClothTint(v.Root, skinTint.Value);
            v.Root.transform.localScale *= (float)battle.FigureSize(a);
            v.RebaseScale();
            v.SetSizeMul(FigureScale(a));

            // Expedition leaders already have a crown. A second solid base obscures nearby feet.
            if ((collector || (a.SquadLeader && !battle.IsExpedition)) && v.Root)
            {
                // 12-18：典藏/队长鎏金细环——按棋子缩放反补偿真实米制直径，并用镂空暗金环代替原本发刺眼的实心亮黄大煎饼
                float invS = 1f / Mathf.Max(0.25f, v.Root.transform.localScale.x);
                float outerR = (a.Mount != null ? 0.017f : 0.012f) * invS;
                float innerR = outerR * 0.78f;
                float ringH = 0.0014f * invS;
                var ringGo = new GameObject("CollectorGiltRing");
                ringGo.transform.SetParent(v.Root.transform, false);
                ringGo.transform.localPosition = new Vector3(0f, 0.0005f * invS, 0f);
                var mf = ringGo.AddComponent<MeshFilter>();
                mf.sharedMesh = PieceLibrary.Lathe(new[]
                {
                    new Vector2(innerR, 0f), new Vector2(outerR, 0f),
                    new Vector2(outerR, ringH), new Vector2(innerR, ringH), new Vector2(innerR, 0f)
                }, 36);
                if (!collectorRingMat)
                {
                    var sh = Shader.Find("WarTable/StylizedMini") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                    collectorRingMat = new Material(sh) { name = "M_CollectorGiltRing", enableInstancing = true };
                    // 低饱和写实古铜鎏金，告别刺眼廉价纯黄
                    if (collectorRingMat.HasProperty("_BaseColor")) collectorRingMat.SetColor("_BaseColor", new Color(0.66f, 0.50f, 0.22f, 1f));
                    if (collectorRingMat.HasProperty("_EmissionColor")) collectorRingMat.SetColor("_EmissionColor", new Color(0.06f, 0.04f, 0.01f, 1f));
                }
                var mr = ringGo.AddComponent<MeshRenderer>();
                if (a.SquadLeader && TryGetComponent<Campaign.CampaignScenery>(out var scenery) && scenery.brass)
                    mr.sharedMaterial = scenery.brass;
                else
                    mr.sharedMaterial = collectorRingMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }

            if (a.Troop.Special == "sapper")
            {
                // 爆破兵：整个人偏橙红（身上绑着炸药的感觉），一眼和狂战士分开
                var mpb = new MaterialPropertyBlock();
                foreach (var r in v.Root.GetComponentsInChildren<Renderer>(true))
                {
                    if (r.name == "CollectorGiltRing") continue;
                    r.GetPropertyBlock(mpb);
                    var baseCol = r.sharedMaterial && r.sharedMaterial.HasProperty("_BaseColor") ? r.sharedMaterial.GetColor("_BaseColor") : Color.white;
                    mpb.SetColor("_BaseColor", baseCol * new Color(1.35f, 0.72f, 0.42f, 1f)); r.SetPropertyBlock(mpb);
                }
            }
            else if (a.Troop.Special == "standard" && v.Root)
            {
                // 战旗官：背后立起一面按沙盘米制比例缩放的黄金战旗饰杆，一眼可识别士气光环中心
                var flagPole = GameObject.CreatePrimitive(PrimitiveType.Cube);
                flagPole.name = "StandardBannerProp";
                Destroy(flagPole.GetComponent<Collider>());
                flagPole.transform.SetParent(v.Root.transform, false);
                flagPole.transform.localPosition = new Vector3(-0.003f, 0.020f, -0.004f);
                flagPole.transform.localScale = new Vector3(0.0014f, 0.038f, 0.0014f);
                var cloth = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cloth.name = "StandardBannerCloth";
                Destroy(cloth.GetComponent<Collider>());
                cloth.transform.SetParent(v.Root.transform, false);
                cloth.transform.localPosition = new Vector3(-0.003f, 0.033f, -0.010f);
                cloth.transform.localScale = new Vector3(0.0010f, 0.012f, 0.011f);
                var shB = Shader.Find("WarTable/StylizedMini") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (!bannerPoleMat)
                {
                    bannerPoleMat = new Material(shB) { name = "M_StandardBannerPole", enableInstancing = true };
                    if (bannerPoleMat.HasProperty("_BaseColor")) bannerPoleMat.SetColor("_BaseColor", new Color(0.95f, 0.78f, 0.28f));
                }
                Material clothMat;
                if (a.Team == 0)
                {
                    if (!bannerClothBlueMat)
                    {
                        bannerClothBlueMat = new Material(shB) { name = "M_StandardClothBlue", enableInstancing = true };
                        if (bannerClothBlueMat.HasProperty("_BaseColor")) bannerClothBlueMat.SetColor("_BaseColor", new Color(0.24f, 0.66f, 0.98f));
                        if (bannerClothBlueMat.HasProperty("_EmissionColor")) bannerClothBlueMat.SetColor("_EmissionColor", new Color(0.18f, 0.55f, 0.95f) * 0.4f);
                    }
                    clothMat = bannerClothBlueMat;
                }
                else
                {
                    if (!bannerClothRedMat)
                    {
                        bannerClothRedMat = new Material(shB) { name = "M_StandardClothRed", enableInstancing = true };
                        if (bannerClothRedMat.HasProperty("_BaseColor")) bannerClothRedMat.SetColor("_BaseColor", new Color(0.92f, 0.24f, 0.18f));
                        if (bannerClothRedMat.HasProperty("_EmissionColor")) bannerClothRedMat.SetColor("_EmissionColor", new Color(0.85f, 0.22f, 0.12f) * 0.4f);
                    }
                    clothMat = bannerClothRedMat;
                }
                flagPole.GetComponent<Renderer>().sharedMaterial = bannerPoleMat;
                cloth.GetComponent<Renderer>().sharedMaterial = clothMat;
                flagPole.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                cloth.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        internal float SurfaceY(float x, float z) =>
            bootBuffer.Height(new Vector3(x, 0, z) * BoardMap.Yard, Ground);

        void BakeGroundTable()
        {
            if (groundBaked || !board) return;
            groundY = new float[GridW * GridH];
            groundN = new Vector3[GridW * GridH];
            float rayLen = 5f * Mathf.Max(1f, board.lossyScale.y);
            var down = -board.up;
            for (int gz = 0; gz < GridH; gz++)
            {
                float uz = gz - 70f;
                for (int gx = 0; gx < GridW; gx++)
                {
                    float ux = gx - 82f;
                    int idx = gz * GridW + gx;
                    if (terrainCollider)
                    {
                        var wp = board.TransformPoint(new Vector3(ux, 30f, uz) * BoardMap.Yard);
                        if (terrainCollider.Raycast(new Ray(wp, down), out var hit, rayLen))
                        {
                            groundY[idx] = board.InverseTransformPoint(hit.point).y;
                            groundN[idx] = board.InverseTransformDirection(hit.normal).normalized;
                            continue;
                        }
                    }
                    groundY[idx] = BoardMap.Height(ux, uz) * BoardMap.Yard;
                    float hL = BoardMap.Height(ux - 0.5f, uz);
                    float hR = BoardMap.Height(ux + 0.5f, uz);
                    float hD = BoardMap.Height(ux, uz - 0.5f);
                    float hU = BoardMap.Height(ux, uz + 0.5f);
                    groundN[idx] = new Vector3(hL - hR, 1f, hD - hU).normalized;
                }
            }
            groundBaked = true;
        }

        /// <summary>地形网格上 Unity 本地坐标 (x, z) 码处的落点（本地米）和法线（本地）。优先查预烘焙高度表零 Raycast。</summary>
        public (Vector3 pos, Vector3 up) Ground(float ux, float uz)
        {
            if (groundBaked)
            {
                float fx = Mathf.Clamp(ux + 82f, 0f, GridW - 1.001f);
                float fz = Mathf.Clamp(uz + 70f, 0f, GridH - 1.001f);
                int x0 = (int)fx, z0 = (int)fz;
                float tx = fx - x0, tz = fz - z0;
                int row0 = z0 * GridW + x0, row1 = row0 + GridW;
                float y = (groundY[row0] * (1f - tx) + groundY[row0 + 1] * tx) * (1f - tz)
                        + (groundY[row1] * (1f - tx) + groundY[row1 + 1] * tx) * tz;
                Vector3 n = (groundN[row0] * (1f - tx) + groundN[row0 + 1] * tx) * (1f - tz)
                          + (groundN[row1] * (1f - tx) + groundN[row1 + 1] * tx) * tz;
                return (new Vector3(ux * BoardMap.Yard, y, uz * BoardMap.Yard), n.sqrMagnitude > 1e-6f ? n.normalized : Vector3.up);
            }
            var wp = board.TransformPoint(new Vector3(ux, 30f, uz) * BoardMap.Yard);
            if (terrainCollider && terrainCollider.Raycast(new Ray(wp, -board.up), out var hit, 5f))
                return (board.InverseTransformPoint(hit.point), board.InverseTransformDirection(hit.normal).normalized);
            return (new Vector3(ux, BoardMap.Height(ux, uz), uz) * BoardMap.Yard, Vector3.up);
        }

        /// <summary>每帧（模拟步进之后）：处理刷兵事件、更新所有棋子和飞行物。</summary>
        public void Sync(float dt, List<BattleEvent> events)
        {
            if (battle == null) return;
            float boardK = board ? board.lossyScale.x / BoardMap.BoardScale : 1f;
            if (events != null)
                foreach (var e in events)
                {
                    if (e is SpawnEvent s) { var a = battle.Get(s.AgentId); if (a != null) Spawn(a); }
                    else if (e is ShootEvent sh && views.TryGetValue(sh.AgentId, out var sfv) && SocketVfxSystem.Instance)
                        SocketVfxSystem.Instance.PlayMuzzleFlash(sfv.Rig, sfv.Agent.Team, boardK);
                    else if (e is GateHitEvent ghe)
                    {
                        if (gateView) gateView.OnGateHit(ghe.Hp, ghe.MaxHp, ghe.Broken, new Vector3(-(float)ghe.X, (float)ghe.Y, (float)ghe.Z) * BoardMap.Yard);
                        if (views.TryGetValue(ghe.Attacker, out var gafv)) gafv.TriggerAttackFreeze(ghe.Broken ? 0.075f : 0.036f);
                    }
                    else if (e is AmbushEvent abe && views.TryGetValue(abe.TargetId, out var abTgt))
                    {
                        abTgt.TriggerHitImpact(true, false);
                    }
                    else if (e is HitEvent he && views.TryGetValue(he.Target, out var tfv))
                    {
                        bool heavy = he.Damage > 15;
                        tfv.TriggerHitImpact(heavy, he.Killed);
                        if ((heavy || he.Killed) && views.TryGetValue(he.Attacker, out var afv))
                            afv.TriggerAttackFreeze(he.Killed ? 0.055f : 0.032f);
                        // HitFx owns the contact flash. Don't also put a glowing disc
                        // and a separate white mesh over every soldier's chest.
                    }
                }
            if (views.Count < battle.Agents.Count)
                foreach (var a in battle.Agents)
                    if (!views.ContainsKey(a.Id)) Spawn(a);
            if (battle.Winner.HasValue) FigureView.Victor = battle.Winner;
            if (mobaView && battle.Moba != null) mobaView.SyncFromSim(battle.Moba, events, dt);
            Bushes?.Tick(battle, dt);
            if (fogView) fogView.Sync(dt);
            bool hasFog = battle.Moba != null && !battle.Winner.HasValue;
            // 桌面与 4m MR 巨台使用 TableFigureMul(2.45x)，1:1 全沉浸战场使用 ImmersiveFigureMul(1.35x)
            float wantMul = board && board.lossyScale.x > 3f ? ImmersiveFigureMul : TableFigureMul;
            bool resize = !Mathf.Approximately(wantMul, sizeMul);
            sizeMul = wantMul;
            bootBuffer.Shadows.Begin(armies);
            foreach (var v in views.Values)
            {
                if (resize) v.SetSizeMul(FigureScale(v.Agent));
                if (hasFog)
                {
                    bool vis = v.Agent.Alive
                        ? battle.Moba!.Fog.IsAgentVisibleTo(0, v.Agent, battle)
                        : (v.Agent.Team == 0 || battle.Moba!.Fog.IsPointVisible(0, v.Agent.X, v.Agent.Z));
                    v.SetFogVisible(vis);
                }
                else
                {
                    v.SetFogVisible(true);
                }
                v.Update(dt);
            }
            bootBuffer.Shadows.End();
            SyncMissiles();
        }

        void SyncMissiles()
        {
            int na = 0, nj = 0, nb = 0; bool tracer = Settings.Era == 2 && boltMatTracer; bool space = Settings.Era == 4 && boltMatSpaceOurs; bool bolts = (Settings.Era == 3 || tracer || space) && boltPrefab;
            bool hasFog = battle?.Moba != null && !battle.Winner.HasValue;
            foreach (var p in battle.Projectiles)
            {
                if (p.Taken) continue;
                if (hasFog && p.Team != 0 && !battle!.Moba!.Fog.IsPointVisible(0, p.X, p.Z)) continue;
                if (bolts && !(tracer && p.Kind == "javelin"))
                {
                    if (p.Stuck) continue;   // 光束命中就没了
                    // 没射中的会一直飞出沙盘、飞到一米多高（模拟里不删）；木箭太小看不出来，发光的光束很显眼 → 出了沙盘范围就不画
                    if (p.Y > 30 || System.Math.Abs(p.X) > BoardMap.HalfX + 2 || System.Math.Abs(p.Z) > BoardMap.HalfZ + 2) continue;
                    if (nb >= boltPool.Count) { var bg = Instantiate(boltPrefab, missiles, false); boltPool.Add(bg); boltR.Add(bg.GetComponentInChildren<Renderer>()); boltTeam.Add(-1); }
                    var bm = boltPool[nb];
                    if (!bm.activeSelf) bm.SetActive(true);
                    int bk = tracer ? 2 : p.Team;
                    if (boltTeam[nb] != bk) { boltTeam[nb] = bk; boltR[nb].sharedMaterial = tracer ? boltMatTracer : space ? (p.Team == WarTable.Command.BattleCommand.Me ? boltMatSpaceOurs : boltMatSpaceTheirs) : p.Team == WarTable.Command.BattleCommand.Me ? boltMatOurs : boltMatFoe; }
                    bm.transform.localPosition = new Vector3(-(float)p.X, (float)p.Y, (float)p.Z) * BoardMap.Yard;
                    var bv = new Vector3(-(float)p.Vx, (float)p.Vy, (float)p.Vz);
                    if (bv.sqrMagnitude > 1e-6f) bm.transform.localRotation = Quaternion.LookRotation(-bv.normalized, Vector3.up);
                    nb++; continue;
                }
                bool jav = p.Kind == "javelin";
                var pool = jav ? javelinPool : arrowPool;
                int i = jav ? nj++ : na++;
                if (i >= pool.Count)
                {
                    var go = Instantiate(jav ? javelinPrefab : arrowPrefab, missiles, false);
                    pool.Add(go);
                }
                var m = pool[i];
                if (!m.activeSelf) m.SetActive(true);
                m.transform.localPosition = new Vector3(-(float)p.X, (float)p.Y, (float)p.Z) * BoardMap.Yard;
                var v = new Vector3(-(float)p.Vx, (float)p.Vy, (float)p.Vz);
                // 武器模型沿 −Z（原型约定）：尖端朝飞行方向；插地的保持最后的方向（速度停在插入那一刻）
                if (v.sqrMagnitude > 1e-6f) m.transform.localRotation = Quaternion.LookRotation(-v.normalized, Vector3.up);
            }
            for (int i = na; i < arrowPool.Count; i++) if (arrowPool[i].activeSelf) arrowPool[i].SetActive(false);
            for (int i = nj; i < javelinPool.Count; i++) if (javelinPool[i].activeSelf) javelinPool[i].SetActive(false);
            for (int i = nb; i < boltPool.Count; i++) if (boltPool[i].activeSelf) boltPool[i].SetActive(false);
        }
    }
}
