using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 帝国重型蒸汽坦克（战争机器）实战控制器：
    /// 1. 仅在中古战锤写实画风（Settings.Era == 0）激活展示；切至其它时代自动隐身，零穿帮；
    /// 2. 布阵期（Phase.Deploy）列阵于我军前锋右翼高地压阵待命，烟囱周期喷吐柔和白汽；
    /// 3. 开战后（Phase.Fight）沿严密避墙西路航道隆隆推进，贴合地形高度与坡度法线行驶；
    /// 4. 主炮自动索敌射程内敌方箭塔、核心主堡或密集敌阵，带开火后坐力顿挫、炮口闪光硝烟、高抛炮弹、落地爆破冲击波与真实模拟层扣血；
    /// 5. 承受附近敌塔与近战敌军围攻耐久战损，归零后转为熄火焦黑残骸留在战场。
    /// </summary>
    public class SteamTankController : MonoBehaviour
    {
        [Tooltip("帝国重型蒸汽坦克 3D 预制体（Assets/_WarTable/Prefabs/P2/Imperial_SteamTank.prefab）")]
        public GameObject tankPrefab;

        [Header("战斗与推进数值（沙盘码 / 秒）")]
        public float maxHp = 1800f;
        public float moveSpeedYards = 4.6f;
        public float attackRangeYards = 23.5f;
        public float fireCooldownSec = 4.2f;
        public float shellBlastRadiusYards = 7.2f;
        public float shellUnitDamage = 34f;
        public float shellStructDamage = 110f;

        /// <summary>当前是否尚存战斗力（HP > 0）。</summary>
        public bool Alive => alive;
        /// <summary>本局已开火次数。</summary>
        public int ShotsFired => shotsFired;
        /// <summary>当前坦克根节点 Transform（沙盘本地坐标系）。</summary>
        public Transform TankRoot => tankRoot;
        /// <summary>当前剩余耐久度。</summary>
        public float Hp => hp;

        // 布阵起始压阵点（位于蓝主堡前空地，车头正指 -Z 敌阵）与开阔西翼推进航点（Unity 码坐标）
        static readonly Vector2 DeployPos = new(-5.5f, 34.0f);
        static readonly Vector2[] WestPushWaypoints =
        {
            new(-5.5f,  34.0f),
            new(-20.0f, 31.0f),
            new(-34.0f, 29.0f),
            new(-37.5f, 15.0f),
            new(-38.5f,  0.0f),
            new(-38.5f,-10.5f),  // 射程内猛轰红方西翼箭楼 (-38.0, -24.0)
            new(-33.5f,-29.0f),  // 破塔后沿开阔斜坡长驱直入
            new(-24.0f,-41.0f),
            new(-13.5f,-45.5f),  // 兵临红方核心主堡 (0.0, -49.0) 城下架炮
        };

        class SmokePuff
        {
            public Transform Tr;
            public Renderer Rend;
            public Vector3 Vel;
            public float Age, Life, BaseScale;
            public bool Active;
        }

        class ActiveShell
        {
            public Transform Tr;
            public Vector3 FromLocal, ToLocal;
            public float TargetUx, TargetUz;
            public float Age, Duration, ArcHeight;
            public bool Active;
        }

        WarGame game;
        Transform boardRoot;
        Transform tankRoot, tankVisual;
        Transform hpBarRoot, hpBarFill;
        Renderer hpFillRend, contactShadowRend;
        readonly List<Renderer> bodyRenderers = new();
        readonly List<SmokePuff> smokePool = new();
        readonly List<ActiveShell> shellPool = new();

        MaterialPropertyBlock bodyMpb, hpMpb, smokeMpb;
        Material sharedUiMat, smokeMat, shellCoreMat, shellGlowMat, contactShadowMat;
        Texture2D radialSoftTex;

        Vector3 muzzleLocal = new(0f, 0.036f, 0.040f);
        Vector3 chimneyLocal = new(0f, 0.058f, -0.020f);
        bool visualBoundsMeasured;

        float hp;
        bool alive;
        float posUx, posUz;
        float headingRad;
        int waypointIdx;
        float reloadTimer;
        float firePauseTimer;
        float recoilPhase;
        float steamTimer;
        float damageCheckTimer;
        float moveClock;
        float hpBarRatioShown = -1f;
        int shotsFired;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");

        /// <summary>开局时初始化并重置坦克至压阵位。</summary>
        public void Setup(WarGame owner, Transform board)
        {
            game = owner;
            boardRoot = board;
            EnsureVisualsBuilt();
            ResetForBattle();
        }

        /// <summary>清理或隐藏全部战争机器视觉与弹道（返回封面、切场或切其他时代时调用）。</summary>
        public void HideAndReset()
        {
            ClearPools();
            if (tankRoot) tankRoot.gameObject.SetActive(false);
        }

        /// <summary>重置坦克状态到战前布阵位。</summary>
        public void ResetForBattle()
        {
            ClearPools();
            hp = maxHp;
            alive = true;
            posUx = DeployPos.x;
            posUz = DeployPos.y;
            headingRad = Mathf.PI; // 模型本地 +Z 为正前方，转向 -Z 敌阵即绕 Y 转 180°
            waypointIdx = 0;
            reloadTimer = 0.7f;
            firePauseTimer = 0f;
            recoilPhase = 0f;
            steamTimer = 0.1f;
            damageCheckTimer = 0.8f;
            moveClock = 0f;
            shotsFired = 0;
            hpBarRatioShown = -1f;

            ApplyBodyTint(Color.white, Color.black);
            SyncTransformAndGrounding(idleVib: false);
            SyncHpBar();
            SyncVisibility();
            if (Settings.Era == 0)
                Debug.Log($"[WT-STEAMTANK] 帝国重型蒸汽坦克已就位压阵 ({posUx:F1}, {posUz:F1}), hp={hp:F0}");
        }

        /// <summary>编辑器静态抓图预览专用：将坦克临时摆入布阵位置（不触发推进和开火）。</summary>
        public void ForcePreviewPose(Transform board, GameObject overridePrefab = null)
        {
            if (overridePrefab) tankPrefab = overridePrefab;
            boardRoot = board;
            EnsureVisualsBuilt();
            hp = maxHp;
            alive = true;
            posUx = DeployPos.x;
            posUz = DeployPos.y;
            headingRad = Mathf.PI;
            ApplyBodyTint(Color.white, Color.black);
            SyncTransformAndGrounding(idleVib: false);
            if (tankRoot) tankRoot.gameObject.SetActive(true);
            if (hpBarRoot) hpBarRoot.gameObject.SetActive(false);
        }

        /// <summary>每帧由 WarGame 主循环驱动（应在 RunSteps 之后、DrainPendingEvents 之前调用）。</summary>
        public void Tick(float dt)
        {
            if (!boardRoot) return;
            EnsureVisualsBuilt();
            if (!tankRoot) return;

            bool shouldShow = SyncVisibility();
            if (!shouldShow)
            {
                ClearPools();
                return;
            }

            if (dt <= 0f) return;

            var phase = game ? game.Now : WarGame.Phase.Deploy;
            bool inFight = phase == WarGame.Phase.Fight && game != null && game.Battle != null && !game.Battle.Winner.HasValue;

            // 1. 烟囱蒸汽白烟始终缓慢冒出（残骸时不冒白汽）
            if (alive)
            {
                steamTimer -= dt;
                if (steamTimer <= 0f)
                {
                    steamTimer = inFight ? 0.24f : 0.42f;
                    SpawnSteamPuff();
                }
            }
            UpdateSteamPuffs(dt);
            UpdateActiveShells(dt);

            if (!alive)
            {
                SyncHpBar();
                return;
            }

            // 2. 布阵期 / 结算期：原地压阵微震并停稳
            if (!inFight)
            {
                moveClock += dt * 3.0f;
                recoilPhase = Mathf.MoveTowards(recoilPhase, 0f, dt * 2.5f);
                SyncTransformAndGrounding(idleVib: true);
                SyncHpBar();
                return;
            }

            // 3. 战斗期：索敌、冷却射击、沿西路航点推进并贴地运动
            recoilPhase = Mathf.MoveTowards(recoilPhase, 0f, dt * 2.2f);
            reloadTimer = Mathf.Max(0f, reloadTimer - dt);
            firePauseTimer = Mathf.Max(0f, firePauseTimer - dt);

            bool hasTarget = TryAcquireTarget(out float aimUx, out float aimUz, out bool targetIsStruct);

            // 若射程内已有敌方箭塔/主堡且进入稳定攻城射程，优先原地架炮轰击；仅当目标消灭或仍在路途才推进
            bool holdToFire = firePauseTimer > 0f;
            if (!holdToFire && hasTarget && targetIsStruct)
            {
                float d2 = (aimUx - posUx) * (aimUx - posUx) + (aimUz - posUz) * (aimUz - posUz);
                if (d2 <= (attackRangeYards - 3.5f) * (attackRangeYards - 3.5f))
                    holdToFire = true;
            }

            bool moved = false;
            float targetHeading = headingRad;

            if (!holdToFire)
            {
                int maxAllowedWp = ComputeMaxAllowedWaypoint();
                if (waypointIdx < maxAllowedWp)
                {
                    Vector2 wp = WestPushWaypoints[Mathf.Min(waypointIdx + 1, maxAllowedWp)];
                    float dx = wp.x - posUx;
                    float dz = wp.y - posUz;
                    float dist = Mathf.Sqrt(dx * dx + dz * dz);
                    if (dist < 1.1f)
                    {
                        waypointIdx++;
                    }
                    else
                    {
                        float step = Mathf.Min(dist, moveSpeedYards * dt);
                        posUx += dx / dist * step;
                        posUz += dz / dist * step;
                        targetHeading = Mathf.Atan2(dx, dz);
                        moved = true;
                    }
                }
            }

            if (hasTarget && (holdToFire || !moved))
            {
                float adx = aimUx - posUx;
                float adz = aimUz - posUz;
                if (adx * adx + adz * adz > 0.25f)
                    targetHeading = Mathf.Atan2(adx, adz);
            }

            // 平滑转向（弧度制插值）
            float curDeg = headingRad * Mathf.Rad2Deg;
            float tgtDeg = targetHeading * Mathf.Rad2Deg;
            headingRad = Mathf.MoveTowardsAngle(curDeg, tgtDeg, (moved ? 88f : 115f) * dt) * Mathf.Deg2Rad;

            moveClock += dt * (moved ? 7.5f : 2.8f);

            // 主炮装填完毕且目标在射程内 → 开火
            if (hasTarget && reloadTimer <= 0f)
            {
                float dToTarget = Mathf.Sqrt((aimUx - posUx) * (aimUx - posUx) + (aimUz - posUz) * (aimUz - posUz));
                if (dToTarget <= attackRangeYards)
                {
                    FireMainCannon(aimUx, aimUz);
                    reloadTimer = fireCooldownSec;
                    firePauseTimer = 0.72f;
                }
            }

            // 战损判定（敌塔火力压制与敌军近战围攻）
            damageCheckTimer -= dt;
            if (damageCheckTimer <= 0f)
            {
                damageCheckTimer = 1.25f;
                EvaluateIncomingDamage(1.25f);
            }

            SyncTransformAndGrounding(idleVib: true);
            SyncHpBar();
        }

        // ════════════════════════════════════════════════════════════════════════
        //  构建预制体、锚点、血条与对象池（零新建 Shader）
        // ════════════════════════════════════════════════════════════════════════

        void EnsureVisualsBuilt()
        {
            if (tankRoot && tankRoot.parent == boardRoot) return;
            if (!boardRoot || !tankPrefab) return;

            EnsureSharedAssets();

            if (!tankRoot)
            {
                var rootGo = new GameObject("WarMachine_ImperialSteamTank");
                tankRoot = rootGo.transform;
                tankRoot.SetParent(boardRoot, false);

                var visHolder = new GameObject("Visual").transform;
                visHolder.SetParent(tankRoot, false);
                tankVisual = visHolder;

                var inst = Instantiate(tankPrefab, tankVisual, false);
                inst.name = "MeshRoot";
                foreach (var c in inst.GetComponentsInChildren<Collider>(true)) SafeDestroy(c);

                bodyRenderers.Clear();
                foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                {
                    if (!r) continue;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    bodyRenderers.Add(r);
                }

                // 测量视觉模型初始局部包围盒以推算主炮炮口与蒸汽烟囱精确局部坐标
                MeasureAnchors(inst.transform);

                // 贴地软阴影椭圆片（与 FigureView 一致，零动态阴影消耗）
                var shadowGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                shadowGo.name = "ContactShadow";
                SafeDestroy(shadowGo.GetComponent<Collider>());
                shadowGo.transform.SetParent(tankRoot, false);
                shadowGo.transform.localPosition = new Vector3(0f, 0.0012f, 0f);
                shadowGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                shadowGo.transform.localScale = new Vector3(0.068f, 0.092f, 1f);
                contactShadowRend = shadowGo.GetComponent<Renderer>();
                contactShadowRend.sharedMaterial = contactShadowMat;
                contactShadowRend.shadowCastingMode = ShadowCastingMode.Off;
                contactShadowRend.receiveShadows = false;

                BuildHpBar();
            }
            else if (tankRoot.parent != boardRoot)
            {
                tankRoot.SetParent(boardRoot, false);
            }
        }

        void EnsureSharedAssets()
        {
            bodyMpb ??= new MaterialPropertyBlock();
            hpMpb ??= new MaterialPropertyBlock();
            smokeMpb ??= new MaterialPropertyBlock();

            if (sharedUiMat) return;

            var shCov = Shader.Find("WarTable/CoverUnlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            radialSoftTex = BuildRadialSoftTex();

            sharedUiMat = new Material(shCov) { name = "M_SteamTank_Hud", renderQueue = 3090, enableInstancing = true };

            smokeMat = new Material(shCov) { name = "M_SteamTank_Steam", renderQueue = 3115, enableInstancing = true };
            smokeMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            smokeMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            smokeMat.SetFloat("_SrcBlendA", (float)BlendMode.SrcAlpha);
            smokeMat.SetFloat("_DstBlendA", (float)BlendMode.OneMinusSrcAlpha);
            smokeMat.SetTexture(BaseMapId, radialSoftTex);
            smokeMat.SetColor(BaseColorId, new Color(0.86f, 0.88f, 0.90f, 0.55f));

            shellCoreMat = new Material(shCov) { name = "M_SteamTank_ShellCore", renderQueue = 3140, enableInstancing = true };
            shellCoreMat.SetColor(BaseColorId, new Color(1.0f, 0.85f, 0.38f, 1f));

            shellGlowMat = new Material(shCov) { name = "M_SteamTank_ShellGlow", renderQueue = 3142, enableInstancing = true };
            shellGlowMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            shellGlowMat.SetFloat("_DstBlend", (float)BlendMode.One);
            shellGlowMat.SetColor(BaseColorId, new Color(1.0f, 0.45f, 0.10f, 0.72f));

            contactShadowMat = new Material(shCov) { name = "M_SteamTank_ContactShadow", renderQueue = 2948, enableInstancing = true };
            contactShadowMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            contactShadowMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            contactShadowMat.SetTexture(BaseMapId, radialSoftTex);
            contactShadowMat.SetColor(BaseColorId, new Color(0.05f, 0.06f, 0.08f, 0.62f));
        }

        static Texture2D BuildRadialSoftTex()
        {
            var t = new Texture2D(48, 48, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "SteamTankSoftTex" };
            for (int y = 0; y < 48; y++)
            {
                float ny = (y - 23.5f) / 23.5f;
                for (int x = 0; x < 48; x++)
                {
                    float nx = (x - 23.5f) / 23.5f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Clamp01(1f - r);
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, a * a * 0.78f));
                }
            }
            t.Apply();
            return t;
        }

        static void SafeDestroy(Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        void MeasureAnchors(Transform instRoot)
        {
            if (visualBoundsMeasured) return;
            visualBoundsMeasured = true;

            bool hasB = false;
            Vector3 lo = Vector3.positiveInfinity;
            Vector3 hi = Vector3.negativeInfinity;
            Matrix4x4 toTankLocal = tankRoot.worldToLocalMatrix;

            foreach (var mf in instRoot.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf || !mf.sharedMesh) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = toTankLocal * mf.transform.localToWorldMatrix;
                for (int c = 0; c < 8; c++)
                {
                    Vector3 corner = new Vector3(
                        (c & 1) == 0 ? mb.min.x : mb.max.x,
                        (c & 2) == 0 ? mb.min.y : mb.max.y,
                        (c & 4) == 0 ? mb.min.z : mb.max.z);
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    lo = Vector3.Min(lo, p);
                    hi = Vector3.Max(hi, p);
                    hasB = true;
                }
            }

            if (hasB)
            {
                muzzleLocal = new Vector3((lo.x + hi.x) * 0.5f, lo.y + (hi.y - lo.y) * 0.64f, hi.z + 0.002f);
                chimneyLocal = new Vector3((lo.x + hi.x) * 0.5f, hi.y + 0.002f, lo.z + (hi.z - lo.z) * 0.24f);
            }
        }

        void BuildHpBar()
        {
            var barGo = new GameObject("SteamTankHpBar");
            hpBarRoot = barGo.transform;
            hpBarRoot.SetParent(tankRoot, false);
            hpBarRoot.localPosition = new Vector3(0f, chimneyLocal.y + 0.015f, 0f);

            var bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "Bg";
            SafeDestroy(bg.GetComponent<Collider>());
            bg.transform.SetParent(hpBarRoot, false);
            bg.transform.localScale = new Vector3(0.056f, 0.0068f, 1f);
            var bgR = bg.GetComponent<Renderer>();
            bgR.sharedMaterial = sharedUiMat;
            bgR.shadowCastingMode = ShadowCastingMode.Off;
            hpMpb.Clear();
            hpMpb.SetColor(BaseColorId, new Color(0.08f, 0.09f, 0.12f, 0.92f));
            bgR.SetPropertyBlock(hpMpb);

            var fill = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fill.name = "Fill";
            SafeDestroy(fill.GetComponent<Collider>());
            fill.transform.SetParent(hpBarRoot, false);
            fill.transform.localPosition = new Vector3(0f, 0f, -0.0004f);
            fill.transform.localScale = new Vector3(0.052f, 0.0042f, 1f);
            hpBarFill = fill.transform;
            hpFillRend = fill.GetComponent<Renderer>();
            hpFillRend.sharedMaterial = sharedUiMat;
            hpFillRend.shadowCastingMode = ShadowCastingMode.Off;
        }

        // ════════════════════════════════════════════════════════════════════════
        //  索敌、路径推算、炮击与伤害结算
        // ════════════════════════════════════════════════════════════════════════

        int ComputeMaxAllowedWaypoint()
        {
            if (game == null || game.Battle?.Moba == null) return WestPushWaypoints.Length - 1;
            bool w1Alive = false, w2Alive = false;
            foreach (var s in game.Battle.Moba.Structures)
            {
                if (s.Id == "tower_1_w1") w1Alive = !s.Destroyed;
                else if (s.Id == "tower_1_w2") w2Alive = !s.Destroyed;
            }
            if (w1Alive) return 5; // 停在红方西翼箭楼 (-38.0, -24.0) 射程外缘轰击
            if (w2Alive) return 6; // 若存在高地塔则抵近轰击高地塔
            return WestPushWaypoints.Length - 1; // 兵临红方核心主堡城下
        }

        bool TryAcquireTarget(out float aimUx, out float aimUz, out bool isStruct)
        {
            aimUx = 0f; aimUz = 0f; isStruct = false;
            var battle = game?.Battle;
            if (battle == null) return false;

            float rangeSq = attackRangeYards * attackRangeYards;

            // 优先级 1：射程内最近的未毁敌方建筑（外箭楼 / 高地箭楼 / 主堡）
            if (battle.Moba != null)
            {
                float bestStructD2 = rangeSq;
                foreach (var st in battle.Moba.Structures)
                {
                    if (st.Destroyed || st.Team == 0) continue;
                    float sx = -(float)st.Cx;
                    float sz = (float)st.Cz;
                    float d2 = (sx - posUx) * (sx - posUx) + (sz - posUz) * (sz - posUz);
                    if (d2 <= bestStructD2)
                    {
                        bestStructD2 = d2;
                        aimUx = sx;
                        aimUz = sz;
                        isStruct = true;
                    }
                }
                if (isStruct) return true;
            }

            // 优先级 2：射程内敌军单位最密集/优先目标（选择附近友邻最多且在射程内的敌兵）
            int bestScore = -1;
            float bestUnitD2 = float.MaxValue;
            foreach (var a in battle.Agents)
            {
                if (!a.Alive || a.Gone || a.Team == 0) continue;
                float ax = -(float)a.X;
                float az = (float)a.Z;
                float d2 = (ax - posUx) * (ax - posUx) + (az - posUz) * (az - posUz);
                if (d2 > rangeSq) continue;
                int cluster = 1;
                foreach (var o in battle.Agents)
                {
                    if (!o.Alive || o.Gone || o.Team == 0 || o.Id == a.Id) continue;
                    float ox = -(float)o.X;
                    float oz = (float)o.Z;
                    if ((ox - ax) * (ox - ax) + (oz - az) * (oz - az) <= 36f) cluster++;
                }
                if (cluster > bestScore || (cluster == bestScore && d2 < bestUnitD2))
                {
                    bestScore = cluster;
                    bestUnitD2 = d2;
                    aimUx = ax;
                    aimUz = az;
                }
            }
            return bestScore > 0;
        }

        void FireMainCannon(float targetUx, float targetUz)
        {
            shotsFired++;
            recoilPhase = 1f;

            Vector3 muzzleBoard = tankRoot.localPosition + tankRoot.localRotation * muzzleLocal;
            Vector3 muzzleWorld = boardRoot.TransformPoint(muzzleBoard);
            float bScale = boardRoot.lossyScale.x / BoardMap.BoardScale;

            // 炮口亮橙闪光 + 浓白硝烟 + 战鼓重炮音效
            if (game && game.hitFx)
            {
                game.hitFx.BurstBoltHit(muzzleWorld, blueTeam: false, bScale * 1.35f);
                game.hitFx.DustBurst(muzzleWorld, new Color(0.84f, 0.84f, 0.80f, 0.78f), 7, 0.008f, 0.08f, 0.025f, 0.024f, 0.60f, bScale);
                game.hitFx.EmberBurst(muzzleWorld, new Color(1.0f, 0.60f, 0.16f), 8, 0.015f, 0.08f, 0.0045f, 0.40f, bScale);
            }
            if (game && game.sound) game.sound.Cue("boom");

            Vector3 targetBoard = new Vector3(targetUx, SampleGroundY(targetUx, targetUz), targetUz) * BoardMap.Yard;
            SpawnShell(muzzleBoard, targetBoard, targetUx, targetUz);
        }

        void OnShellImpact(ActiveShell sh)
        {
            if (!boardRoot) return;
            float bScale = boardRoot.lossyScale.x / BoardMap.BoardScale;
            Vector3 impactWorld = boardRoot.TransformPoint(sh.ToLocal);

            if (game && game.hitFx)
            {
                game.hitFx.BurstLavaImpact(impactWorld, bScale * 0.85f);
                game.hitFx.DustBurst(impactWorld, new Color(0.28f, 0.24f, 0.20f, 0.84f), 10, 0.018f, 0.13f, 0.045f, 0.040f, 0.78f, bScale);
            }
            if (game && game.skyUltimate && !(game.tray && (game.tray.Immersive || game.tray.Sliding)))
                game.skyUltimate.PulseBoardShake(boardRoot, 0.20f, 0.0016f);

            if (game && game.Battle != null && !game.Battle.Winner.HasValue)
            {
                var (hits, kills, hitStruct) = game.Battle.ApplyWarMachineShell(
                    0, -sh.TargetUx, sh.TargetUz, shellBlastRadiusYards, shellUnitDamage, shellStructDamage);
                Debug.Log($"[WT-STEAMTANK] 炮击落点({sh.TargetUx:F1},{sh.TargetUz:F1}) 命中敌兵={hits} 击杀={kills} 破塔={hitStruct} 第{shotsFired}发");
            }
        }

        void EvaluateIncomingDamage(float dt)
        {
            var battle = game?.Battle;
            if (battle == null || !alive) return;

            float dmg = 0f;
            if (battle.Moba != null)
            {
                foreach (var st in battle.Moba.Structures)
                {
                    if (st.Destroyed || st.Team == 0) continue;
                    float sx = -(float)st.Cx, sz = (float)st.Cz;
                    float d2 = (sx - posUx) * (sx - posUx) + (sz - posUz) * (sz - posUz);
                    if (d2 <= 16.5f * 16.5f) dmg += 28f * dt;
                }
            }

            int closeFoes = 0;
            foreach (var a in battle.Agents)
            {
                if (!a.Alive || a.Gone || a.Team == 0) continue;
                float ax = -(float)a.X, az = (float)a.Z;
                if ((ax - posUx) * (ax - posUx) + (az - posUz) * (az - posUz) <= 5.2f * 5.2f)
                    closeFoes++;
            }
            dmg += Mathf.Min(closeFoes, 6) * 7f * dt;

            if (dmg > 0f)
            {
                hp = Mathf.Max(0f, hp - dmg);
                if (hp <= 0f)
                {
                    alive = false;
                    ApplyBodyTint(new Color(0.28f, 0.26f, 0.25f, 1f), Color.black);
                    if (game && game.hitFx && boardRoot)
                    {
                        float bScale = boardRoot.lossyScale.x / BoardMap.BoardScale;
                        game.hitFx.BurstLavaImpact(tankRoot.position, bScale * 0.95f);
                    }
                    Debug.Log("[WT-STEAMTANK] 帝国重型蒸汽坦克战损熄火，转为焦黑残骸");
                }
            }
        }

        // ════════════════════════════════════════════════════════════════════════
        //  姿态贴地、蒸汽粒子池与抛物线炮弹池
        // ════════════════════════════════════════════════════════════════════════

        float SampleGroundY(float ux, float uz)
        {
            if (boardRoot && game && game.view && game.view.terrainCollider)
            {
                Vector3 rayStart = boardRoot.TransformPoint(new Vector3(ux * BoardMap.Yard, 0.25f, uz * BoardMap.Yard));
                if (game.view.terrainCollider.Raycast(new Ray(rayStart, -boardRoot.up), out var hit, 0.6f * Mathf.Max(0.1f, boardRoot.lossyScale.y)))
                {
                    Vector3 lp = boardRoot.InverseTransformPoint(hit.point);
                    return lp.y / BoardMap.Yard;
                }
            }
            return BoardMap.Height(ux, uz);
        }

        void SyncTransformAndGrounding(bool idleVib)
        {
            if (!tankRoot || !tankVisual) return;

            float gy = SampleGroundY(posUx, posUz);
            tankRoot.localPosition = new Vector3(posUx * BoardMap.Yard, gy * BoardMap.Yard, posUz * BoardMap.Yard);

            // 四邻差分计算平稳坡度法线，让坦克随地形坡度自然俯仰翻滚
            const float probe = 1.6f;
            float hx0 = BoardMap.Height(posUx - probe, posUz);
            float hx1 = BoardMap.Height(posUx + probe, posUz);
            float hz0 = BoardMap.Height(posUx, posUz - probe);
            float hz1 = BoardMap.Height(posUx, posUz + probe);
            Vector3 normalLocal = new Vector3(hx0 - hx1, 2f * probe, hz0 - hz1).normalized;

            Quaternion yawRot = Quaternion.Euler(0f, headingRad * Mathf.Rad2Deg, 0f);
            tankRoot.localRotation = Quaternion.FromToRotation(Vector3.up, normalLocal) * yawRot;

            // 机械低频震动 + 炮击强后坐力顿挫
            float vibY = idleVib && alive ? Mathf.Sin(moveClock * 2.4f) * 0.00045f : 0f;
            float recoilKick = recoilPhase * recoilPhase;
            float backShift = -recoilKick * 0.0075f;
            float pitchKick = -recoilKick * 5.2f;
            float rollShake = idleVib && alive ? Mathf.Sin(moveClock * 1.15f) * 0.9f : 0f;

            tankVisual.localPosition = new Vector3(0f, vibY, backShift);
            tankVisual.localRotation = Quaternion.Euler(pitchKick, 0f, rollShake);
        }

        Camera ActiveEyeCamera()
            => (game && game.mr && game.mr.Active && game.mr.cam) ? game.mr.cam : Camera.main;

        void SpawnSteamPuff()
        {
            if (!boardRoot || !tankRoot || !smokeMat) return;
            SmokePuff slot = null;
            for (int i = 0; i < smokePool.Count; i++)
            {
                if (!smokePool[i].Active) { slot = smokePool[i]; break; }
            }
            if (slot == null)
            {
                if (smokePool.Count >= 10) return;
                var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
                go.name = "SteamPuff";
                SafeDestroy(go.GetComponent<Collider>());
                go.transform.SetParent(boardRoot, false);
                var r = go.GetComponent<Renderer>();
                r.sharedMaterial = smokeMat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                slot = new SmokePuff { Tr = go.transform, Rend = r };
                smokePool.Add(slot);
            }

            Vector3 spawnPos = tankRoot.localPosition + tankRoot.localRotation * (tankVisual.localPosition + chimneyLocal);
            slot.Tr.localPosition = spawnPos;
            slot.BaseScale = Random.Range(0.011f, 0.016f);
            slot.Tr.localScale = Vector3.one * slot.BaseScale;
            slot.Vel = new Vector3(Random.Range(-0.005f, 0.005f), Random.Range(0.020f, 0.028f), Random.Range(-0.005f, 0.005f));
            slot.Age = 0f;
            slot.Life = Random.Range(0.80f, 1.15f);
            slot.Active = true;
            slot.Tr.gameObject.SetActive(true);
        }

        void UpdateSteamPuffs(float dt)
        {
            Camera cam = ActiveEyeCamera();
            for (int i = 0; i < smokePool.Count; i++)
            {
                var p = smokePool[i];
                if (!p.Active) continue;
                p.Age += dt;
                float u = p.Age / p.Life;
                if (u >= 1f)
                {
                    p.Active = false;
                    p.Tr.gameObject.SetActive(false);
                    continue;
                }
                p.Tr.localPosition += p.Vel * dt;
                if (cam)
                    p.Tr.rotation = Quaternion.LookRotation(p.Tr.position - cam.transform.position, Vector3.up);
                float sc = p.BaseScale * (1f + u * 2.1f);
                p.Tr.localScale = Vector3.one * sc;
                float a = Mathf.Sin(u * Mathf.PI) * 0.58f;
                smokeMpb.Clear();
                smokeMpb.SetColor(BaseColorId, new Color(0.88f, 0.90f, 0.92f, a));
                p.Rend.SetPropertyBlock(smokeMpb);
            }
        }

        void SpawnShell(Vector3 fromLocal, Vector3 toLocal, float targetUx, float targetUz)
        {
            if (!boardRoot || !shellCoreMat) return;
            ActiveShell slot = null;
            for (int i = 0; i < shellPool.Count; i++)
            {
                if (!shellPool[i].Active) { slot = shellPool[i]; break; }
            }
            if (slot == null)
            {
                var root = new GameObject("SteamTankShell");
                root.transform.SetParent(boardRoot, false);
                var core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                SafeDestroy(core.GetComponent<Collider>());
                core.transform.SetParent(root.transform, false);
                core.transform.localScale = Vector3.one * 0.0085f;
                var cr = core.GetComponent<Renderer>();
                cr.sharedMaterial = shellCoreMat;
                cr.shadowCastingMode = ShadowCastingMode.Off;

                var aura = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                SafeDestroy(aura.GetComponent<Collider>());
                aura.transform.SetParent(root.transform, false);
                aura.transform.localScale = Vector3.one * 0.0155f;
                var ar = aura.GetComponent<Renderer>();
                ar.sharedMaterial = shellGlowMat;
                ar.shadowCastingMode = ShadowCastingMode.Off;

                slot = new ActiveShell { Tr = root.transform };
                shellPool.Add(slot);
            }

            float dist = Vector3.Distance(fromLocal, toLocal);
            slot.FromLocal = fromLocal;
            slot.ToLocal = toLocal;
            slot.TargetUx = targetUx;
            slot.TargetUz = targetUz;
            slot.Age = 0f;
            slot.Duration = Mathf.Clamp(dist / 0.34f, 0.48f, 0.86f);
            slot.ArcHeight = Mathf.Clamp(dist * 0.24f, 0.025f, 0.068f);
            slot.Active = true;
            slot.Tr.localPosition = fromLocal;
            slot.Tr.gameObject.SetActive(true);
        }

        void UpdateActiveShells(float dt)
        {
            for (int i = 0; i < shellPool.Count; i++)
            {
                var sh = shellPool[i];
                if (!sh.Active) continue;
                sh.Age += dt;
                float u = Mathf.Clamp01(sh.Age / sh.Duration);
                Vector3 pos = Vector3.Lerp(sh.FromLocal, sh.ToLocal, u);
                pos.y += Mathf.Sin(u * Mathf.PI) * sh.ArcHeight;
                sh.Tr.localPosition = pos;
                if (u >= 1f)
                {
                    sh.Active = false;
                    sh.Tr.gameObject.SetActive(false);
                    OnShellImpact(sh);
                }
            }
        }

        void ClearPools()
        {
            for (int i = 0; i < smokePool.Count; i++)
                if (smokePool[i].Tr) { smokePool[i].Active = false; smokePool[i].Tr.gameObject.SetActive(false); }
            for (int i = 0; i < shellPool.Count; i++)
                if (shellPool[i].Tr) { shellPool[i].Active = false; shellPool[i].Tr.gameObject.SetActive(false); }
        }

        bool SyncVisibility()
        {
            bool eraOk = Settings.Era == 0;
            bool phaseOk = game == null || game.Now == WarGame.Phase.Deploy || game.Now == WarGame.Phase.Fight || game.Now == WarGame.Phase.Over;
            bool vis = eraOk && phaseOk;
            if (tankRoot && tankRoot.gameObject.activeSelf != vis)
                tankRoot.gameObject.SetActive(vis);
            return vis;
        }

        void ApplyBodyTint(Color baseCol, Color emisCol)
        {
            if (bodyRenderers.Count == 0) return;
            bodyMpb ??= new MaterialPropertyBlock();
            for (int i = 0; i < bodyRenderers.Count; i++)
            {
                var r = bodyRenderers[i];
                if (!r) continue;
                if (baseCol == Color.white && emisCol == Color.black) { r.SetPropertyBlock(null); continue; }
                bodyMpb.Clear();
                bodyMpb.SetColor(BaseColorId, baseCol);
                bodyMpb.SetColor(EmissionColorId, emisCol);
                r.SetPropertyBlock(bodyMpb);
            }
        }

        void SyncHpBar()
        {
            if (!hpBarRoot || !hpFillRend) return;
            bool showBar = alive && game != null && (game.Now == WarGame.Phase.Fight || hp < maxHp - 1f);
            if (hpBarRoot.gameObject.activeSelf != showBar)
                hpBarRoot.gameObject.SetActive(showBar);
            if (!showBar) return;

            Camera cam = ActiveEyeCamera();
            if (cam)
                hpBarRoot.rotation = Quaternion.LookRotation(hpBarRoot.position - cam.transform.position, Vector3.up);

            float ratio = Mathf.Clamp01(hp / Mathf.Max(1f, maxHp));
            if (Mathf.Abs(ratio - hpBarRatioShown) > 0.005f)
            {
                hpBarRatioShown = ratio;
                const float maxW = 0.052f;
                float w = maxW * ratio;
                hpBarFill.localScale = new Vector3(w, 0.0042f, 1f);
                hpBarFill.localPosition = new Vector3(-(maxW - w) * 0.5f, 0f, -0.0004f);
                Color col = ratio > 0.45f ? new Color(0.24f, 0.58f, 0.98f, 1f) : new Color(0.95f, 0.36f, 0.18f, 1f);
                hpMpb.Clear();
                hpMpb.SetColor(BaseColorId, col);
                hpFillRend.SetPropertyBlock(hpMpb);
            }
        }
    }
}
