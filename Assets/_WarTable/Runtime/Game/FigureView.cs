using UnityEngine;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 一枚棋子的显示（照原型 src/view/agentView.ts 的 update 逐段移植）：读模拟层的 Agent，摆位置朝向、
    /// 选上下半身动作（攻击 / 格挡等严格停在模拟给的片段时间）、换武器、管坐骑（骑着 / 跑散 / 倒地）。
    /// 坐标：模拟层沿用原型（码），Unity 沙盘本地 = (−x, y, z) × 1 码；朝向 Unity = 180° − yaw。
    /// </summary>
    public class FigureView
    {
        public readonly Agent Agent;
        public readonly GameObject Root;
        public FigureRig Rig => rig;
        readonly FigureRig rig;
        readonly Transform figure, rider, mountRoot, mountT;
        readonly Vector3 riderRest;
        readonly FigureHandIK handIK;
        readonly string deathClip;
        readonly System.Func<float, float, (Vector3 pos, Vector3 up)> ground;

        float hip, hipTarget, leanYaw, leanPitch, deathShown, deadMountShown, corpseT, mountCorpseT;
        bool frozen, deadMountPlaced, mountWasLive;
        HoverMount hover;
        Quaternion spineLean = Quaternion.identity;

        // 骨骼插槽特效驱动状态：受击闪白 + 局部 HitStop 顿帧 + Q 弹挤压拉伸 + HeroVfxConfig 归一化帧追踪
        float hitFlash;
        float hitStopTimer;
        float squashTimer, squashAmp;
        readonly Vector3 restFigureScale;
        string prevVfxClip;
        float prevVfxT;
        static readonly int FlashId = Shader.PropertyToID("_Flash");

        /// <summary>赢的一方（打完后站着的人欢呼）。</summary>
        public static int? Victor;

        // 11-08 用户：撤退 / 溃逃时看不到溃逃的信号——溃兵整个人（连底座的队伍色圈）褪成灰白，一眼看出“这人崩了、不算兵力了”；
        // 重整（士气回升）就恢复原色。敌我一样。用 MaterialPropertyBlock，不改共享材质
        bool routShown, stealthShown, mobaShieldShown, shredShown, rootShown, surgeShown;
        Renderer[] tintRs;
        static MaterialPropertyBlock routMpb;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), EmissionId = Shader.PropertyToID("_EmissionColor"), WorldTintId = Shader.PropertyToID("_WorldTint"), AlphaId = Shader.PropertyToID("_Alpha");
        static readonly Color RoutBase = new(0.62f, 0.62f, 0.6f, 1f), RoutGlow = new(0.24f, 0.24f, 0.22f, 1f);
        static readonly Color StealthTint = new(0.45f, 0.78f, 0.85f, 1f), StealthGlow = new(0.08f, 0.22f, 0.28f, 1f), ShieldGlow = new(0.32f, 0.22f, 0.04f, 1f);
        static readonly Color ShredTint = new(0.75f, 0.48f, 0.82f, 1f), RootTint = new(0.46f, 0.66f, 0.96f, 1f), SurgeGlow = new(0.34f, 0.22f, 0.02f, 1f);

        /// <summary>触发受击瞬间闪白（配合 Socket_Chest 受击爆发增强打击感）。</summary>
        public void TriggerHitFlash(float intensity = 0.85f) => hitFlash = Mathf.Max(hitFlash, intensity);

        /// <summary>触发完整欧美卡通五感打击反馈：暖金闪白 + 局部 HitStop 顿帧 + Squash&amp;Stretch 弹性压扁。</summary>
        public void TriggerHitImpact(bool heavy, bool killed)
        {
            hitFlash = Mathf.Max(hitFlash, killed ? 1f : heavy ? 0.92f : 0.75f);
            float freeze = killed ? 0.065f : heavy ? 0.045f : 0.022f;
            hitStopTimer = Mathf.Max(hitStopTimer, freeze);
            squashTimer = 0.22f;
            squashAmp = Mathf.Max(squashAmp, killed ? 0.30f : heavy ? 0.22f : 0.14f);
        }

        /// <summary>命中高光瞬间让攻方棋子也局部顿帧 2~4 帧，制造“砍到实处”的阻力停顿感。</summary>
        public void TriggerAttackFreeze(float sec) => hitStopTimer = Mathf.Max(hitStopTimer, sec);

        void ShowRout(bool on)
        {
            routShown = on;
            ApplyTintAndFlash();
        }

        void ApplyTintAndFlash()
        {
            if (tintRs == null)
            {
                var list = new System.Collections.Generic.List<Renderer>(Root.GetComponentsInChildren<Renderer>(true));
                if (mountRoot) list.AddRange(mountRoot.GetComponentsInChildren<Renderer>(true));
                tintRs = list.ToArray();
            }
            routMpb ??= new MaterialPropertyBlock();
            foreach (var r in tintRs)
            {
                if (!r) continue;
                if (!routShown && !stealthShown && !mobaShieldShown && !shredShown && !rootShown && !surgeShown && hitFlash <= 0.001f)
                { r.SetPropertyBlock(null); continue; }
                routMpb.Clear();
                if (routShown) { routMpb.SetColor(BaseColorId, RoutBase); routMpb.SetColor(EmissionId, RoutGlow); }
                else
                {
                    if (stealthShown) { routMpb.SetColor(WorldTintId, StealthTint); routMpb.SetColor(EmissionId, StealthGlow); routMpb.SetFloat(AlphaId, 0.45f); }
                    else if (rootShown) { routMpb.SetColor(WorldTintId, RootTint); }
                    else if (shredShown) { routMpb.SetColor(WorldTintId, ShredTint); }
                    if (mobaShieldShown) { routMpb.SetColor(EmissionId, ShieldGlow); }
                    else if (surgeShown) { routMpb.SetColor(EmissionId, SurgeGlow); }
                }
                if (hitFlash > 0.001f) routMpb.SetFloat(FlashId, hitFlash);
                r.SetPropertyBlock(routMpb);
            }
        }

        // ── 戳兵互动（11-16 用户：开战前 / 打完后用手指戳某个兵种，那队兵要给反馈；不同兵种反应不同）
        //    敬礼（程序驱动右臂，手抬到眉梢）/ 欢呼 / 拍盾 / 朝你放一发（脾气爆）/ 抡一下武器 / 骑兵扬蹄（没腿的悬浮载具是翘头）。
        //    反应期间整个人转过来面朝玩家；只在站着待命时做，一旦有动作（走动、挨打、阵亡）立刻让位。
        public enum Reaction { None, Salute, Cheer, Bash, Fire, Flourish, Rear }
        Reaction react; float reactStart, reactDur; Vector3 reactLook, reactAim; bool reactFired;
        System.Action<FigureView, Vector3> reactFire;
        Transform rArm, rFore, rHand, headBone; bool bonesTried;
        public bool Reacting => react != Reaction.None;

        /// <summary>开始一个反应。look = 转过去看的点（玩家的头）；aim = 射击瞄的点（玩家的手指）；delay = 晚多少秒开始（一队人从被戳的那个往外一圈圈传开）。</summary>
        public bool React(Reaction r, Vector3 look, Vector3 aim, float delay, System.Action<FigureView, Vector3> fire = null)
        {
            var a = Agent;
            if (r == Reaction.None || frozen || !a.Alive || a.Routed || a.Gone || a.Action.Kind != "idle") return false;
            react = r; reactStart = Time.time + delay; reactLook = look; reactAim = aim; reactFired = false; reactFire = fire;
            reactDur = r switch { Reaction.Salute => 1.9f, Reaction.Cheer => 2.1f, Reaction.Bash => 1.3f, Reaction.Fire => 1.6f, Reaction.Flourish => 1.3f, Reaction.Rear => 1.8f, _ => 1.5f };
            return true;
        }

        /// <summary>反应的进度：t = 已经过了多少秒（还在等延迟时为负），w = 0–1 的权重（0.22 秒进、0.3 秒出）。</summary>
        bool ReactNow(out float t, out float w)
        {
            t = 0f; w = 0f;
            if (react == Reaction.None) return false;
            var a = Agent;
            if (frozen || !a.Alive || a.Routed || a.Gone || a.Action.Kind != "idle" || AgentOps.SpeedOf(a) > 0.5) { react = Reaction.None; return false; }
            t = Time.time - reactStart;
            if (t >= reactDur) { react = Reaction.None; return false; }
            if (t < 0f) return false;
            w = Mathf.SmoothStep(0f, 1f, Mathf.Min(t / 0.22f, (reactDur - t) / 0.3f));
            return true;
        }

        /// <summary>面朝玩家时模拟层的朝向角（弧度）。</summary>
        double LookYaw(double from, float w)
        {
            var parent = Root.transform.parent;
            var lp = parent.InverseTransformPoint(reactLook) - Root.transform.localPosition; lp.y = 0;
            if (lp.sqrMagnitude < 1e-8f) return from;
            float want = 180f - Mathf.Atan2(lp.x, lp.z) * Mathf.Rad2Deg;
            float cur = (float)from * Mathf.Rad2Deg;
            return (cur + Mathf.DeltaAngle(cur, want) * w) * Mathf.Deg2Rad;
        }

        const float MaxHip = 1.3f, Backward = 1.9f;
        static readonly Vector3 SaddleHorse = new(0, 1.55f, 0.044f), SaddleWolf = new(0, 1.45f, 0.051f);

        public FigureView(Agent a, GameObject prefab, Transform parent, System.Func<float, float, (Vector3, Vector3)> ground)
        {
            Agent = a;
            this.ground = ground;
            Root = Object.Instantiate(prefab, parent, false);
            Root.name = $"{a.Troop.Id}_{a.Id}";
            rig = Root.GetComponent<FigureRig>();
            figure = rig.figure;
            restFigureScale = figure.localScale;
            rider = rig.rider.transform;
            handIK = rig.rider.GetComponent<FigureHandIK>();
            if (handIK) handIK.Init(figure);
            riderRest = rider.localPosition;
            deathClip = a.Id % 2 == 0 ? "Death" : "DeathBack";
            // 棋子在显示层自己管 LOD 之外的事；预制体上的 LODGroup 保留（原模 / 低模）
            rig.rider.Init();
            rig.EnsureSockets();
            if (rig.mount)
            {
                // 坐骑拆成独立对象：骑手阵亡 / 落马后坐骑自己跑散或倒在原地（原型 updateMount）
                mountT = rig.mount.transform;
                mountRoot = new GameObject(Root.name + "_mount").transform;
                mountRoot.SetParent(parent, false);
                var inner = new GameObject("Scale").transform;
                inner.SetParent(mountRoot, false);
                inner.localScale = figure.localScale;
                inner.localPosition = figure.localPosition;
                mountT.SetParent(inner, false);
                mountT.localPosition = Vector3.zero;
                mountT.localRotation = Quaternion.identity;
                rig.mount.Init();
                hover = mountT.GetComponentInChildren<HoverMount>(true);   // 未来时代的悬浮载具（没有骨骼动作，自己起伏）
            }
            Update(0);
        }

        static Vector3 ToLocal(double x, double y, double z) => new Vector3(-(float)x, (float)y, (float)z) * BoardMap.Yard;
        static Quaternion Yaw(double yaw) => Quaternion.Euler(0, 180f - (float)yaw * Mathf.Rad2Deg, 0);

        /// <summary>摆在地形网格或立体城防走道/云梯上；高空状态（simY 显著高于地面）直接踩实 simY，爬梯时微幅前倾贴梯。</summary>
        void Place(Transform t, Transform upright, double x, double z, double yaw)
            => Place(t, upright, x, 0.0, z, yaw, false, false);

        void Place(Transform t, Transform upright, double x, double y, double z, double yaw, bool climbing, bool onSiegeHeight)
        {
            var (pos, up) = ground(-(float)x, (float)z);
            float simY = (float)y * BoardMap.Yard;
            if (onSiegeHeight && (climbing || simY > pos.y + 0.003f))
            {
                pos = new Vector3(-(float)x, (float)y, (float)z) * BoardMap.Yard;
                up = Vector3.up;
            }
            t.localPosition = pos;
            t.localRotation = Quaternion.FromToRotation(Vector3.up, up) * Yaw(yaw);
            if (upright)
            {
                upright.rotation = Quaternion.FromToRotation(upright.up, t.parent.up) * upright.rotation;
                if (climbing) upright.Rotate(Vector3.right, 16f, Space.Self);
            }
        }

        public void Update(float dt)
        {
            var a = Agent;
            bool rout = a.Routed && a.Alive && !a.Gone;
            bool stealth = a.Stealthed && a.Alive && !a.Gone;
            bool shield = a.ShieldBonusHp > 0.5 && a.Alive && !a.Gone;
            bool shred = a.Alive && !a.Gone && a.ArmorShredUntil > 0.0;
            bool rooted = a.Alive && !a.Gone && a.RootedUntil > 0.0;
            bool surge = a.Alive && !a.Gone && a.KillSurgeUntil > 0.0;
            if (rout != routShown || stealth != stealthShown || shield != mobaShieldShown || shred != shredShown || rooted != rootShown || surge != surgeShown)
            {
                routShown = rout; stealthShown = stealth; mobaShieldShown = shield;
                shredShown = shred; rootShown = rooted; surgeShown = surge;
                ApplyTintAndFlash();
            }
            if (a.Gone)
            {
                if (Root.activeSelf) Root.SetActive(false);
                if (mountRoot && mountRoot.gameObject.activeSelf) mountRoot.gameObject.SetActive(false);
                return;
            }
            if (frozen)
            {
                // 阵亡的棋子：倒下后停一会儿，慢慢沉进地里撤下桌（真实桌游也把阵亡的棋子拿走；
                // 躺平的身子比底座长得多，留着会压到旁边活人的脚下、叠在别的尸体上 = 穿模）
                corpseT += dt;
                if (Sink(Root.transform, corpseT, dt)) Root.SetActive(false);
                UpdateMount(a, false, dt, a.Yaw);
                return;
            }
            bool onHorse = AgentOps.Mounted(a);
            bool reacting = ReactNow(out float rt, out float rw);
            double showYaw = reacting ? LookYaw(a.Yaw, rw) : a.Yaw;
            UpdateMount(a, onHorse, dt, showYaw);

            // ── 位置（骑手坐在鞍点；攻城状态下兼顾城头走道、石阶坡道与云梯高程）
            Place(Root.transform, figure, a.X, a.Y, a.Z, showYaw - hip, a.Climbing, BoardMap.SiegeEnabled && !onHorse);
            if (onHorse)
            {
                var s = a.Mount!.Kind == "wolf" ? SaddleWolf : SaddleHorse;
                rider.localPosition = hover ? s + new Vector3(0f, hover.Lift - hover.seatDrop, 0f) : s;   // 悬浮载具上下起伏，骑手跟着浮
            }
            else rider.localPosition = Vector3.zero;

            // ── 武器显示（换武器过半时已是新武器；盾只配单手 / 投掷 / 单手长杆）
            int shown = a.Action.Kind == "swap" && a.Action.T > 0.22 ? a.Action.To : a.WeaponIdx;
            var held = WeaponsData.Weapons[a.Troop.Weapons[shown]];
            rig.ShowWeapon(shown);
            rig.ShowShield(a.Troop.Shield != null && a.ShieldHp > 0 && (held.Cls == WeaponClass.OneHanded || held.Cls == WeaponClass.Thrown || held.OneHandedPolearm));

            // ── 动作（原型 agentView.update 的 switch）
            var w = AgentOps.WeaponOf(a);
            var set = Defs.GetClipSet(a.Troop.Model, w.Cls, w.OneHandedPolearm);
            bool rifle = w.Cls == WeaponClass.Crossbow || (w.Cls == WeaponClass.Bow && rig.rifleBows);   // 现代时代的“弓”是步枪
            string ready = rifle ? "ReadyRifle" : w.Cls == WeaponClass.Bow ? "ReadyBow" : set.Ready;
            var act = a.Action;
            var up = rig.rider.Upper; var low = rig.rider.Lower;
            string full = null; Dir? twist = null;
            switch (act.Kind)
            {
                case "dead": full = deathClip; break;
                case "attack":
                    string atkClip = act.Clip;
                    if (w.Cls == WeaponClass.OneHanded && (act.Dir == Dir.Right || act.Dir == Dir.Left) && rig.rider.Get("Tripo_slash") != null)
                        atkClip = "Tripo_slash";
                    up.Play(atkClip, time: (float)act.T, fade: 0.08f);
                    if (!act.Released) twist = act.Dir;
                    break;
                case "block":
                    if (AgentOps.HasShield(a)) up.Play("ShieldBlock", time: 0.25f, fade: 0.08f);
                    else { up.Play(set.Block, time: 0.22f, fade: 0.08f); twist = act.Dir; }
                    break;
                case "stagger":
                    if (act.Heavy && !onHorse) full = "CombatCritical";
                    else up.Play("CombatWound", time: Mathf.Min(0.45f, (float)act.T), fade: 0.05f);
                    break;
                case "kick": full = "Kick"; break;
                case "bash": up.Play("ShieldBash", time: Mathf.Min(0.9f, (float)act.T * 1.5f), fade: 0.06f); break;
                case "down": full = "Knockdown"; break;
                case "draw":
                    if (w.Cls == WeaponClass.Thrown) up.Play(act.T < 0.3 ? "LoadThrown" : "HoldThrown", fade: 0.1f);
                    else if (rifle) up.Play("HoldRifle", fade: 0.1f);
                    else if (act.T < 0.5) up.Play("LoadBow", time: (float)act.T * 2f, fade: 0.1f);
                    else up.Play("HoldBow", fade: 0.15f);
                    break;
                case "reload": up.Play("LoadRifle", time: Mathf.Min(0.95f, (float)(act.T / (w.Reload ?? 3))), fade: 0.1f); break;
                case "release":
                    if (w.Cls == WeaponClass.Thrown) up.Play("AttackThrown", time: Mathf.Min((float)act.T * 1.4f, 0.6f), fade: 0.05f);
                    else if (rifle) up.Play("AttackRifle", time: Mathf.Min((float)act.T * 1.6f, 0.9f), fade: 0.05f);
                    else up.Play("AttackBow", time: Mathf.Min((float)act.T * 1.6f, 0.6f), fade: 0.05f);
                    break;
                case "swap": up.Play("Sheath", time: (float)(act.T / 0.45) * 0.9f, fade: 0.1f); break;
                case "couch": up.Play("Couch", fade: 0.2f); break;
                default:
                    if (a.Braced) { up.Play(set.Attack[Dir.Down], time: 0.2f, fade: 0.15f); break; }
                    up.Play(a.Routed ? (onHorse ? "Mount" : "Run") : ready);
                    break;
            }
            if (full == null && a.Alive && !onHorse && Victor == a.Team && act.Kind == "idle" && AgentOps.SpeedOf(a) < 0.5)
                full = rig.rider.Get("Tripo_victory_celebration") != null ? "Tripo_victory_celebration" : "Victory";

            hipTarget = 0;
            if (full != null)
            {
                if (full == "Kick" && act.Kind == "kick") { up.Play(full, time: 0.15f + (float)act.T * 1.1f); low.Play(full, time: 0.15f + (float)act.T * 1.1f); }
                else if (full == "Knockdown" && act.Kind == "down") { float t = Mathf.Min(1.95f, (float)(act.T / act.Dur) * 2f); up.Play(full, time: t, fade: 0.08f); low.Play(full, time: t, fade: 0.08f); }
                else if (act.Kind == "dead") { up.Play(full, time: (float)act.T, fade: 0.12f); low.Play(full, time: (float)act.T, fade: 0.12f); }
                else if (full == "Victory") { up.Play(full, fade: 0.3f); low.Play(full, fade: 0.3f); }
                else { up.Play(full, once: full == "Kick", fade: 0.12f); low.Play(full, once: full == "Kick", fade: 0.12f); }
            }
            else if (onHorse) low.Play("Mount");
            else Locomotion(a, ready, up, low);

            // ── 戳兵反应：盖在待命动作上
            if (reacting)
            {
                switch (react)
                {
                    case Reaction.Cheer:
                        up.Play("Cheer", fade: 0.2f); if (!onHorse) low.Play("Cheer", fade: 0.2f);
                        break;
                    case Reaction.Rear:
                        // 我军：骑手举起武器致意；敌军：扬蹄的同时朝你挥一下
                        if (a.Team == 0) up.Play("Cheer", fade: 0.2f);
                        else up.Play(set.Attack[Dir.Right], time: Mathf.Clamp(rt - 0.3f, 0f, 0.95f), fade: 0.1f);
                        break;
                    case Reaction.Bash:
                        // 拍两下盾
                        up.Play("ShieldBash", time: Mathf.Min(0.9f, Mathf.Repeat(rt, 0.6f) * 1.5f), fade: 0.06f);
                        break;
                    case Reaction.Flourish:
                        up.Play(set.Attack[Dir.Right], time: Mathf.Clamp(rt - 0.15f, 0f, 0.95f), fade: 0.1f);
                        break;
                    case Reaction.Fire:
                    {
                        // 0.6 秒举起瞄准 → 放 → 收
                        bool thrown = w.Cls == WeaponClass.Thrown;
                        if (rt < 0.6f) up.Play(thrown ? "HoldThrown" : rifle ? "HoldRifle" : "HoldBow", fade: 0.15f);
                        else up.Play(thrown ? "AttackThrown" : rifle ? "AttackRifle" : "AttackBow", time: Mathf.Min((rt - 0.6f) * 1.5f, thrown || !rifle ? 0.6f : 0.9f), fade: 0.05f);
                        if (rt >= 0.66f && !reactFired) { reactFired = true; reactFire?.Invoke(this, reactAim); }
                        break;
                    }
                }
            }

            // 髋部转向移动方向（整个人转过去，上半身下面再转回来）
            hip += (hipTarget - hip) * (1 - Mathf.Exp(-dt * 12));
            if (Mathf.Abs(hip) < 1e-3f && hipTarget == 0) hip = 0;

            // 局部 HitStop 顿帧：仅冻住该棋子骨骼动画 2~4 帧，绝不影响全局 VR 帧率与视角流畅度
            if (hitStopTimer > 0f) hitStopTimer = Mathf.Max(0f, hitStopTimer - dt);
            else rig.rider.Tick(dt);

            // 欧美卡通手办弹性变形（受击 Squash 压扁回弹 + 挥砍出手拉伸）
            if (figure)
            {
                Vector3 sc = restFigureScale;
                if (squashTimer > 0f)
                {
                    squashTimer = Mathf.Max(0f, squashTimer - dt);
                    float u = 1f - squashTimer / 0.22f;
                    float wave = Mathf.Sin(u * Mathf.PI * 1.35f) * Mathf.Exp(-u * 3.2f) * squashAmp;
                    sc = Vector3.Scale(restFigureScale, new Vector3(1f + wave * 0.9f, 1f - wave * 1.15f, 1f + wave * 0.9f));
                    if (squashTimer <= 0f) squashAmp = 0f;
                }
                else if (a.Alive && act.Kind == "attack" && act.Released && act.T < 0.26)
                {
                    float atkW = Mathf.Sin((float)act.T / 0.26f * Mathf.PI) * 0.08f;
                    sc = Vector3.Scale(restFigureScale, new Vector3(1f - atkW * 0.5f, 1f + atkW, 1f - atkW * 0.5f));
                }
                figure.localScale = sc;
            }
            if (act.Kind == "dead") deathShown += dt;
            if (act.Kind == "dead" && act.T > 3 && deathShown > 0.4f) frozen = true;

            // 起手 / 格挡时躯干朝挥砍方向侧倾；上半身按髋部转回来（骑在马上时按骑手的视线转）
            if (rig.spine)
            {
                float yaw = twist == Dir.Left ? -0.45f : twist == Dir.Right ? 0.45f : 0;
                float pitch = twist == Dir.Up ? 0.25f : twist == Dir.Down ? -0.12f : 0;
                float k = 1 - Mathf.Exp(-dt * 14);
                leanYaw += (yaw - leanYaw) * k;
                leanPitch += (pitch - leanPitch) * k;
                float twistUp = onHorse ? (float)a.Look : hip;
                // 绕竖直方向转（世界的竖直轴，换到 Unity 镜像坐标：角度取反），再加侧倾俯仰
                var vertical = Quaternion.AngleAxis(-(twistUp + leanYaw) * Mathf.Rad2Deg, Root.transform.parent.up);
                var pitchQ = Quaternion.AngleAxis(-leanPitch * Mathf.Rad2Deg, figure.right);
                rig.spine.rotation = vertical * pitchQ * rig.spine.rotation;
            }
            if (reacting && react == Reaction.Salute) Salute(rw);
            if (reacting && react == Reaction.Rear && mountRoot && onHorse) RearUp(rt);

            // ── 欧美卡通 Q 版轻量运行时 IK（宽肩外展防穿胸 + 双手辅助吸附 + 头部微注视）
            if (handIK && a.Alive && act.Kind != "dead")
            {
                bool twoHand = held.Cls == WeaponClass.TwoHanded || held.Cls == WeaponClass.Polearm;
                bool activeGrip = twoHand && (act.Kind == "attack" || act.Kind == "block" || a.Braced);
                Vector3 lookWs = Root.transform.parent ? Root.transform.parent.TransformDirection(new Vector3(-(float)System.Math.Sin(showYaw), 0f, (float)System.Math.Cos(showYaw))) : figure.forward;
                handIK.Apply(dt, figure, lookWs, twoHand, rig.GetSocket(SocketId.WeaponBase), activeGrip ? 1f : 0.35f);
            }

            // ── 受击闪白衰减
            if (hitFlash > 0f)
            {
                hitFlash = Mathf.Max(0f, hitFlash - dt * 5.8f);
                ApplyTintAndFlash();
            }

            // ── 骨骼插槽特效驱动（必须在骨骼动画与脊柱旋转算完后采样，保证 Socket 世界坐标零延迟）
            var vfx = SocketVfxSystem.Instance;
            if (vfx && !vfx.Frozen)
            {
                bool slashing = a.Alive && !a.Routed && act.Kind == "attack" && act.Released && act.T < 0.92;
                vfx.UpdateMeleeTrail(a.Id, rig, slashing, a.Team);
                TickVfxConfig(vfx, act);
            }
        }

        void TickVfxConfig(SocketVfxSystem vfx, AgentAction act)
        {
            if (!rig || !rig.vfxConfig || rig.vfxConfig.cues == null || rig.vfxConfig.cues.Length == 0) return;
            string clip = !string.IsNullOrEmpty(act.Clip) ? act.Clip : act.Kind;
            float normT = Mathf.Clamp01((float)act.T);
            if (clip != prevVfxClip) { prevVfxClip = clip; prevVfxT = -0.01f; }
            float scale = Root.transform.lossyScale.x / Mathf.Max(1e-4f, BoardMap.BoardScale);
            foreach (var cue in rig.vfxConfig.cues)
            {
                if (cue == null) continue;
                bool match = string.IsNullOrEmpty(cue.clipName) || cue.clipName == "*" ||
                             (!string.IsNullOrEmpty(clip) && clip.StartsWith(cue.clipName, System.StringComparison.OrdinalIgnoreCase));
                if (!match) continue;
                if (prevVfxT < cue.at && normT >= cue.at) vfx.PlayCue(rig, cue, null, scale);
            }
            prevVfxT = normT;
        }

        /// <summary>
        /// 敬礼（动作库里没有这个动作 → 程序驱动）：动画算完之后，把右上臂转到身体右前方抬平，前臂折回来让手到眉梢。
        /// 全在世界空间里用“从现在的方向转到想要的方向”来做，不依赖骨骼自己的轴向，五种风格的骨架都能用。
        /// </summary>
        void Salute(float w)
        {
            if (!bonesTried)
            {
                bonesTried = true;
                foreach (var t in rig.rider.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name.EndsWith("RightArm")) rArm = t; else if (t.name.EndsWith("RightForeArm")) rFore = t;
                    else if (t.name.EndsWith("RightHand")) rHand = t; else if (t.name.EndsWith(":Head") || t.name == "Head") headBone = t;
                }
            }
            if (!rArm || !rFore || !rHand || !headBone) return;
            Vector3 f = figure.forward, r = figure.right, u = figure.up;
            var upper = rFore.position - rArm.position; float len = upper.magnitude;
            if (len < 1e-6f) return;
            var upperWant = (r * 0.82f + f * 0.42f + u * 0.02f).normalized;
            rArm.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(upper, upperWant), w) * rArm.rotation;
            var elbow = rFore.position;
            var brow = headBone.position + f * (len * 0.5f) + r * (len * 0.42f) + u * (len * 0.35f);
            var fore = rHand.position - elbow;
            if (fore.sqrMagnitude < 1e-12f) return;
            rFore.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(fore, brow - elbow), w) * rFore.rotation;
        }

        /// <summary>扬蹄：坐骑连人绕后蹄抬起前身（0.35 秒起、停一下、0.5 秒落），最高 34°；悬浮载具 / 摩托同样处理 = 翘头。</summary>
        void RearUp(float t)
        {
            float k = t < 0.35f ? Mathf.SmoothStep(0f, 1f, t / 0.35f) : t < 1.1f ? 1f - 0.08f * Mathf.Sin((t - 0.35f) * 9f) : Mathf.SmoothStep(1f, 0f, (t - 1.1f) / 0.5f);
            if (k <= 0f) return;
            float ang = -(hover ? 22f : 34f) * k;
            var axis = mountRoot.right;
            var pivot = mountRoot.TransformPoint(new Vector3(0f, 0f, -0.9f * BoardMap.Yard));   // 后蹄大约在中心后面 0.9 码
            mountRoot.RotateAround(pivot, axis, ang);
            Root.transform.RotateAround(pivot, axis, ang);
        }

        /// <summary>阵亡后：停 2 秒，再用 1.5 秒沉进地里（约 3 cm）；沉完返回 true。time 是阵亡后累计的（战斗）时间。</summary>
        static bool Sink(Transform t, float time, float dt)
        {
            const float Wait = 2f, Dur = 1.5f, Depth = 0.03f;
            if (time < Wait) return false;
            float k = Mathf.Clamp01((time - Wait) / Dur), prev = Mathf.Clamp01((time - dt - Wait) / Dur);
            t.localPosition -= Vector3.up * Depth * (k - prev);
            return k >= 1f;
        }

        /// <summary>腿：原型 gaitOf——慢于 0.35 码/秒站着；倒退超过 1.9 弧度走 Walkbackwards；否则走 / 跑，髋部最多转 1.3 弧度。</summary>
        void Locomotion(Agent a, string ready, FigureAnimator.Layer up, FigureAnimator.Layer low)
        {
            double sp = AgentOps.SpeedOf(a);
            if (sp < 0.35) { low.Play(a.Alive ? ready : "Death"); return; }
            double fwd = a.Vx * AgentOps.ForwardX(a.Yaw) + a.Vz * AgentOps.ForwardZ(a.Yaw);
            double side = a.Vx * System.Math.Cos(a.Yaw) - a.Vz * System.Math.Sin(a.Yaw);
            double heading = System.Math.Atan2(side, fwd);
            string clip; float rate, h;
            if (System.Math.Abs(heading) > Backward) { h = (float)(heading - System.Math.Sign(heading) * System.Math.PI); clip = "Walkbackwards"; rate = (float)sp / 2.6f; }
            else if (sp > 3.4) { h = Mathf.Clamp((float)heading, -MaxHip, MaxHip); clip = rig.rider.Get("Tripo_run") != null ? "Tripo_run" : "Run"; rate = (float)sp / 7f; }
            else { h = Mathf.Clamp((float)heading, -MaxHip, MaxHip); clip = rig.rider.Get("Tripo_walk") != null ? "Tripo_walk" : "Walk"; rate = (float)sp / 2.5f; }
            low.Play(clip, speed: rate);
            if (a.Routed) up.Play(rig.rider.Get("Tripo_run") != null ? "Tripo_run" : "Run", speed: rate);
            else hipTarget = h;
        }

        /// <summary>坐骑：骑着 → 跟着走；跑散 → 自己跑慢慢停；死了 → 倒在原地（原型 updateMount）。</summary>
        void UpdateMount(Agent a, bool onHorse, float dt, double yaw)
        {
            if (!mountRoot) return;
            var ml = rig.mount.Lower;
            bool still = false;
            if (onHorse)
            {
                deadMountPlaced = false;
                mountRoot.gameObject.SetActive(true);
                Place(mountRoot, null, a.X, a.Z, yaw);
                double sp = a.Mount!.Speed;
                if (a.Mount.Stun > 0) ml.Play("CombatCritical");
                else if (sp < -0.3) ml.Play("Walkbackwards", speed: (float)System.Math.Abs(sp) / 2.5f);
                else if (sp < 0.4) ml.Play("Stand");
                else if (sp < 6) ml.Play("Walk", speed: (float)sp / 3.2f);
                else ml.Play("Run", speed: (float)(sp / (Defs.MountTopSpeed(a.Mount.Def, a.Troop.Skills.Riding) * 0.95)));
            }
            else if (a.LooseMount != null)
            {
                var h = a.LooseMount;
                deadMountPlaced = false;
                mountRoot.gameObject.SetActive(true);
                Place(mountRoot, null, h.X, h.Z, h.Yaw);
                if (h.Speed < 0.4) ml.Play("Stand");
                else if (h.Speed < 6) ml.Play("Walk", speed: (float)h.Speed / 3.2f);
                else ml.Play("Run", speed: (float)h.Speed / 14f);
            }
            else if (a.DeadMount != null)
            {
                if (!deadMountPlaced)
                {
                    deadMountPlaced = true;
                    deadMountShown = 0;
                    mountRoot.gameObject.SetActive(true);
                    Place(mountRoot, null, a.DeadMount.X, a.DeadMount.Z, a.DeadMount.Yaw);
                    if (mountWasLive) ml.Play("Death", once: true, fade: 0.1f);
                    else ml.Play("Death", time: 99f, fade: 0f);
                }
                deadMountShown += dt;
                still = deadMountShown > 2.5f;
                if (still) { mountCorpseT += dt; if (Sink(mountRoot, mountCorpseT, dt)) mountRoot.gameObject.SetActive(false); }
            }
            else
            {
                // 被别人骑走了（他的显示负责画）
                mountRoot.gameObject.SetActive(false);
                still = true;
            }
            if (hover)
            {
                bool dead = !onHorse && a.LooseMount == null && a.DeadMount != null;
                if (dead && !hover.crashed && !mountWasLive) hover.Snap(); else hover.crashed = dead;
                double hs = onHorse ? a.Mount!.Speed : a.LooseMount != null ? a.LooseMount.Speed : 0;
                hover.drive = Mathf.Clamp01((float)hs / 12f);
            }
            mountWasLive = onHorse || a.LooseMount != null;
            if (!still) rig.mount.Tick(dt);
        }

        public void Destroy()
        {
            if (Root) Object.Destroy(Root);
            if (mountRoot) Object.Destroy(mountRoot.gameObject);
        }
    }
}
