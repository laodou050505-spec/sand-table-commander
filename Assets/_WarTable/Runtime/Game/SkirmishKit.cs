using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 12-15「沙盘对战」的桌边兵匣与手办展台（演示 → 沙盘对战，布阵阶段显示）：
    ///   · 沙盘左右两侧木框上各站一排小棋子（左 = 王国兵种，右 = 氏族兵种，再加棋子库登记的玩家棋子）；
    ///   · 捏起一枚（编辑器里左键按住）拖到沙盘上松手：落在我方半场 = 加一队我军，落在对面半场 = 加一队敌军（WarGame.AddSkirmishBlock）；
    ///   · 放到近边的圆形展台上 = 这枚棋子放大成 1:1 真人大小，站在玩家身边；再捏一下展台（或放另一枚上去）收回 / 换人。
    /// 棋子随沙盘一起移动缩放（挂在 board 下）；动作用棋子自己的待命姿势循环。
    /// </summary>
    public class SkirmishKit : MonoBehaviour
    {
        public WarGame game;

        /// <summary>
        /// 棋子库接口（丁玖杨的棋子生成界面用）：登记一枚玩家自己的棋子。
        /// prefab = 棋子外观（FigureRig 结构，同 Prefabs/Figures）；simTroop = 上场时按哪个兵种的属性打（外观在兵匣和展台上用自己的，战场上暂用该兵种的模型）。
        /// </summary>
        public static void RegisterPiece(string id, string zh, string en, GameObject prefab, string simTroop)
        {
            Extra.RemoveAll(p => p.id == id);
            Extra.Add(new ExtraPiece { id = id, zh = zh, en = en, prefab = prefab, simTroop = simTroop });
            Dirty = true;
        }
        public class ExtraPiece { public string id, zh, en, simTroop; public GameObject prefab; }
        public static readonly List<ExtraPiece> Extra = new();
        static bool Dirty;

        static readonly string[] Kingdom = { "kd_footman", "kd_guard", "kd_spearman", "kd_halberdier", "kd_swordsman", "kd_hammer", "kd_archer", "kd_crossbow", "kd_knight" };
        static readonly string[] Clan = { "cl_warrior", "cl_guardian", "cl_pikeman", "cl_halberdier", "cl_berserker", "cl_crusher", "cl_skirmisher", "cl_wolfarcher", "cl_hunter", "cl_wolfrider" };

        class Piece
        {
            public string troop, zh, en; public GameObject prefab; public Transform root; public Vector3 rest; public FigureRig rig;
        }
        readonly List<Piece> pieces = new();
        Transform kit, stand, standRing, seal;
        Renderer sealGem; MaterialPropertyBlock sealMpb;
        int built = -1;   // 按哪个风格（Settings.Era）搭的
        int builtNear = 1;   // 按玩家坐哪一边搭的（局域网红方坐对面，整套兵匣跟着转 180°）
        bool sealHot;
        int held = -1, heldHand = -1, hover = -1;
        bool standHot;

        // 真人大小的那一位
        GameObject life; FigureRig lifeRig; float lifeT; Vector3 lifeScale0, lifeScale1; bool lifeLeaving;

        /// <summary>这只手 / 鼠标正在用兵匣（WarGame 据此不把这一捏交给战场）。</summary>
        public bool Captures => isActiveAndEnabled && kit && kit.gameObject.activeSelf && (held >= 0 || hover >= 0 || standHot || sealHot);
        public bool Showing => kit && kit.gameObject.activeSelf;
        public bool HasLifeSize => life;

        /// <summary>悬停 / 拿着棋子时 HUD 顶部的提示（同控制台按钮的 HoverTipText）。</summary>
        public string HoverTip
        {
            get
            {
                if (!Showing) return null;
                bool zh = Loc.Current == Loc.Lang.Zh;
                if (held >= 0 && held < pieces.Count)
                    return OverStand(pieces[held].root.localPosition)
                        ? (zh ? "松手：在你身边变成真人大小" : "Release: life-size beside you")
                        : Net.LanSession.Linked
                            ? (zh ? "松手：落在我方半场加一队（联机时只摆自己这边，最多 8 队）" : "Release on your half to add a squad (LAN: your side only, max 8)")
                            : (zh ? "松手：落在我方半场 = 加我军，落在对面半场 = 加敌军（每方最多 8 队）" : "Release: your half = ally squad, far half = enemy squad (max 8 each)");
                if (hover >= 0 && hover < pieces.Count)
                {
                    var p = pieces[hover];
                    string name = zh ? (p.zh ?? Loc.T("troop." + p.troop)) : (p.en ?? Loc.T("troop." + p.troop));
                    return zh ? $"【{name}】捏起拖到沙盘布阵，或拖到展台看真人大小" : $"[{name}] Pinch & drag onto the board, or onto the stand for life size";
                }
                if (sealHot && game.Lan)
                    return game.Lan.Now switch
                    {
                        Net.LanSession.State.Searching or Net.LanSession.State.Connecting => zh ? "【联机】正在找对手…再捏一下取消" : "[LINK] Searching… tap again to cancel",
                        Net.LanSession.State.Lobby or Net.LanSession.State.Fight => zh ? "【联机】再捏一下：退出联机，回到单机" : "[LINK] Tap to leave LAN play",
                        _ => zh ? "【联机】捏一下：在同一 Wi-Fi 里找另一台头显 1v1（对方也捏一下自己的联机印）" : "[LINK] Tap to find another headset on this Wi-Fi for 1v1",
                    };
                if (standHot && life) return zh ? "【展台】再捏一下：把真人大小的棋子收回" : "[STAND] Pinch to shrink the figure back";
                return null;
            }
        }

        // 棋子摆放（沙盘本地坐标，米；+z = 玩家这边（近边在 z = 0.70），局部 x 正 = 玩家左手边，见 WarGame.SimToWorld 的 x 取反）
        // 近边外侧、指挥台（x −0.06 … 0.39）两边各一只石托盘：左 = 王国（蓝边底座），右 = 氏族（红边底座），每排 5 个；
        // 展台在击鼓按钮右边的空位
        const float TrayZ = 0.775f, TrayX0 = 0.45f, Slot = 0.06f, PieceY = 0.012f, PickR = 0.035f;
        const int PerRow = 5;
        static readonly Vector3 StandAt = new(-0.25f, 0.004f, 0.80f);
        // 局域网“联机”印：展台和右侧兵匣之间的小石印，中间的宝石按联机状态变色
        static readonly Vector3 SealAt = new(-0.365f, 0.004f, 0.80f);
        const float SealR = 0.028f;
        const float StandR = 0.055f;

        public void Show(bool on)
        {
            if (on && (built != Settings.Era || Dirty || !kit || builtNear != BoardMap.Near)) Build();
            if (kit) kit.gameObject.SetActive(on);
            if (!on) { Drop(false); hover = -1; standHot = sealHot = false; }
        }

        public void ClearLifeSize(bool instant = false)
        {
            if (!life) return;
            if (instant) { Destroy(life); life = null; return; }
            lifeLeaving = true; lifeT = 0f;
        }

        void Build()
        {
            if (kit) Destroy(kit.gameObject);
            pieces.Clear(); held = hover = -1; Dirty = false; built = Settings.Era;
            var board = game.board;
            kit = new GameObject("SkirmishKit").transform; kit.SetParent(board, false);
            builtNear = BoardMap.Near;
            kit.localRotation = BoardMap.Near < 0 ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;   // 局域网红方坐对面：兵匣整套转到他那边
            // 材质直接借控制台的（同一套石台 + 鎏金），不另做
            var stone = DeckMat("M_DeckStone"); var gilt = DeckMat("M_DeckGilt");
            Transform Prim(PrimitiveType t, Transform parent, Vector3 pos, Vector3 size, Material m, string name)
            {
                var go = GameObject.CreatePrimitive(t); Destroy(go.GetComponent<Collider>());
                go.name = name; go.transform.SetParent(parent, false); go.transform.localPosition = pos; go.transform.localScale = size;
                if (m) go.GetComponent<Renderer>().sharedMaterial = m;
                return go.transform;
            }
            int kingdomN = Kingdom.Length + Extra.Count, clanN = Clan.Length;
            foreach (var (side, n) in new[] { (1, kingdomN), (-1, clanN) })
            {
                float len = (Mathf.Min(n, PerRow) - 1) * Slot + 0.06f, cx = side * (TrayX0 + (Mathf.Min(n, PerRow) - 1) * Slot * 0.5f);
                int rows = (n + PerRow - 1) / PerRow;
                float depth = 0.062f + (rows - 1) * 0.06f;
                Prim(PrimitiveType.Cube, kit, new Vector3(cx, 0.004f, TrayZ + (rows - 1) * 0.03f), new Vector3(len, 0.012f, depth), stone, side > 0 ? "Tray_Kingdom" : "Tray_Clan");
                Prim(PrimitiveType.Cube, kit, new Vector3(cx, 0.0105f, TrayZ + (rows - 1) * 0.03f + depth * 0.5f - 0.002f), new Vector3(len, 0.0025f, 0.004f), gilt, "Trim");   // 托盘外沿的一道鎏金
            }
            void Add(string troop, GameObject pf, int side, int slot, string zh = null, string en = null)
            {
                if (!pf) return;
                var holder = new GameObject("Piece_" + troop).transform; holder.SetParent(kit, false);
                holder.localPosition = new Vector3(side * (TrayX0 + (slot % PerRow) * Slot), PieceY, TrayZ + (slot / PerRow) * 0.06f);
                holder.localRotation = Quaternion.identity;   // 预制体正面 = +z = 玩家这边
                var fig = Instantiate(pf, holder, false); fig.name = "Figure";
                fig.transform.localPosition = Vector3.zero; fig.transform.localRotation = Quaternion.identity;
                fig.transform.localScale = Vector3.one * BattleView.TableFigureMul;
                foreach (var c in fig.GetComponentsInChildren<Collider>(true)) Destroy(c);
                var rig = fig.GetComponent<FigureRig>();
                Pose(rig, troop);
                pieces.Add(new Piece { troop = troop, zh = zh, en = en, prefab = pf, root = holder, rest = holder.localPosition, rig = rig });
            }
            for (int i = 0; i < Kingdom.Length; i++) Add(Kingdom[i], PrefabOf(Kingdom[i]), 1, i);
            for (int i = 0; i < Extra.Count; i++) Add(Extra[i].simTroop, Extra[i].prefab, 1, Kingdom.Length + i, Extra[i].zh, Extra[i].en);
            for (int i = 0; i < Clan.Length; i++) Add(Clan[i], PrefabOf(Clan[i]), -1, i);
            // 展台：近边正中的圆形石台 + 鎏金圈（同控制台按钮座的做法）
            stand = new GameObject("LifeStand").transform; stand.SetParent(kit, false); stand.localPosition = StandAt;
            Prim(PrimitiveType.Cylinder, stand, new Vector3(0f, 0.004f, 0f), new Vector3(StandR * 2f, 0.006f, StandR * 2f), stone, "Top");
            standRing = Prim(PrimitiveType.Cylinder, stand, new Vector3(0f, 0.0035f, 0f), new Vector3(StandR * 2.15f, 0.0035f, StandR * 2.15f), gilt, "Ring");
            seal = new GameObject("LanSeal").transform; seal.SetParent(kit, false); seal.localPosition = SealAt;
            Prim(PrimitiveType.Cylinder, seal, new Vector3(0f, 0.005f, 0f), new Vector3(SealR * 2f, 0.008f, SealR * 2f), stone, "Top");
            Prim(PrimitiveType.Cylinder, seal, new Vector3(0f, 0.004f, 0f), new Vector3(SealR * 2.2f, 0.004f, SealR * 2.2f), gilt, "Ring");
            sealGem = Prim(PrimitiveType.Sphere, seal, new Vector3(0f, 0.012f, 0f), new Vector3(0.016f, 0.008f, 0.016f), gilt, "Gem").GetComponent<Renderer>();
            sealMpb ??= new MaterialPropertyBlock();
        }

        // 没有专属模型的兵种（如赤牙重戟兵）同战场一样借它的 Model
        GameObject PrefabOf(string troop)
        {
            var pf = game.view.PrefabFor(Settings.Era, troop);
            if (!pf && WeaponsData.Troops.TryGetValue(troop, out var def) && !string.IsNullOrEmpty(def.Model)) pf = game.view.PrefabFor(Settings.Era, def.Model);
            return pf;
        }

        Material DeckMat(string name)
        {
            if (game.deck)
                foreach (var r in game.deck.GetComponentsInChildren<Renderer>(true))
                    foreach (var m in r.sharedMaterials) if (m && m.name == name) return m;
            var sh = Shader.Find("Universal Render Pipeline/Lit");
            var f = new Material(sh) { name = name + "_Fallback" };
            f.SetColor("_BaseColor", name.Contains("Gilt") ? new Color(0.72f, 0.55f, 0.28f) : new Color(0.2f, 0.19f, 0.18f));
            return f;
        }

        /// <summary>棋子摆成该兵种的待命姿势（武器、盾、坐骑上的骑手位置）。</summary>
        internal static void Pose(FigureRig rig, string troop)
        {
            if (!rig || !rig.rider) return;
            WeaponsData.Troops.TryGetValue(troop, out var def);
            rig.rider.Init(); rig.EnsureSockets();
            string ready = "Idle";
            if (def != null && def.Weapons.Length > 0 && WeaponsData.Weapons.TryGetValue(def.Weapons[0], out var w))
            {
                ready = w.Cls == WeaponClass.Bow ? "ReadyBow" : w.Cls == WeaponClass.Crossbow ? "ReadyRifle" : Defs.GetClipSet(def.Model, w.Cls, w.OneHandedPolearm).Ready;
                if (!rig.rider.Get(ready)) ready = Defs.GetClipSet(def.Model, w.Cls, w.OneHandedPolearm).Ready;
            }
            rig.ShowWeapon(0); rig.ShowShield(def?.Shield != null);
            // 骑兵同战场（FigureView）：下半身坐鞍 "Mount"，上半身持械待命；坐骑 "Stand"
            rig.rider.Upper.Play(ready, fade: 0f);
            if (rig.mount || rig.rider.Upper != rig.rider.Lower) rig.rider.Lower.Play(rig.mount ? "Mount" : ready, fade: 0f);   // 同一层时后播的生效，坐姿要后播
            if (rig.mount)
            {
                rig.mount.Init();
                rig.mount.Lower.Play(rig.mount.Get("Stand") ? "Stand" : "Idle", fade: 0f);
                rig.rider.transform.localPosition = def?.Mount == "wolf" ? new Vector3(0, 1.45f, 0.051f) : new Vector3(0, 1.55f, 0.044f);
            }
            Tick(rig, 0.01f);
        }

        internal static void Tick(FigureRig rig, float dt)
        {
            if (!rig) return;
            if (rig.rider) rig.rider.Tick(dt);
            if (rig.mount) rig.mount.Tick(dt);
        }

        Transform Eye => game.mr && game.mr.Active ? game.mr.cam.transform : (FlyCam.On && FlyCam.Cam ? FlyCam.Cam.transform : (game.previewCamera ? game.previewCamera.transform : null));

        void Update()
        {
            if (life) TickLife(Time.deltaTime);
            if (!Showing) return;
            float dt = Time.deltaTime;
            foreach (var p in pieces) Tick(p.rig, dt);
            if (game.Paused) return;
            if (game.mr && game.mr.Active) HandInput(); else MouseInput();
            // 指着 / 拿着的那枚略放大；展台被指着时金边亮一点
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i]; if (i == held) continue;
                float want = i == hover ? 1.18f : 1f;
                p.root.localScale = Vector3.one * Mathf.MoveTowards(p.root.localScale.x, want, dt * 3f);
            }
            if (standRing) standRing.localScale = new Vector3(StandR * 2.15f, standHot || (held >= 0 && OverStand(pieces[held].root.localPosition)) ? 0.006f : 0.0035f, StandR * 2.15f);
            if (sealGem)
            {
                // 宝石颜色：未联机 = 暗金；找对手 = 青色呼吸；已连上 = 稳定的翠绿；断开 = 暗红
                var st = game.Lan ? game.Lan.Now : Net.LanSession.State.Off;
                float pulse = 0.55f + 0.45f * Mathf.Sin(Time.time * 4f);
                var c = st switch
                {
                    Net.LanSession.State.Searching or Net.LanSession.State.Connecting => new Color(0.30f, 0.85f, 1f) * (0.6f + 0.6f * pulse),
                    Net.LanSession.State.Lobby or Net.LanSession.State.Fight => new Color(0.35f, 1f, 0.55f),
                    Net.LanSession.State.Lost => new Color(0.9f, 0.25f, 0.2f),
                    _ => new Color(0.75f, 0.58f, 0.30f),
                };
                if (sealHot) c *= 1.35f;
                sealGem.GetPropertyBlock(sealMpb);
                sealMpb.SetColor("_BaseColor", c); sealMpb.SetColor("_EmissionColor", st == Net.LanSession.State.Off ? Color.black : c * 0.8f);
                sealGem.SetPropertyBlock(sealMpb);
                seal.localScale = Vector3.one * Mathf.MoveTowards(seal.localScale.x, sealHot ? 1.15f : 1f, dt * 3f);
            }
        }

        void ToggleLan()
        {
            if (!game.Lan) return;
            game.Lan.Toggle();
            if (game.sound) game.sound.Cue("select");
        }

        // ── 头显：捏合点靠近棋子（3.5 cm × 沙盘缩放）时捏下 = 拿起，手动棋子跟手，松开结算
        void HandInput()
        {
            var mr = game.mr;
            if (held >= 0)
            {
                var h = heldHand == 1 ? mr.Right : mr.Left;
                if (h.tracked && h.pinch)
                {
                    var lp = kit.InverseTransformPoint(h.pinchPoint);
                    pieces[held].root.localPosition = lp - new Vector3(0f, 0.03f, 0f);   // 捏在棋子头顶
                    return;
                }
                Release();
                return;
            }
            hover = -1; standHot = sealHot = false;
            for (int side = 0; side < 2; side++)
            {
                var h = side == 1 ? mr.Right : mr.Left;
                if (!h.tracked) continue;
                var lp = kit.InverseTransformPoint(h.pinchPoint);
                int best = Nearest(lp, PickR * 1.2f);
                bool onStand = life && Flat(lp - StandAt) < StandR && lp.y < 0.08f;
                bool onSeal = Flat(lp - SealAt) < SealR * 1.4f && lp.y < 0.07f;
                if (best >= 0) hover = best;
                if (onStand) standHot = true;
                if (onSeal) sealHot = true;
                bool down = side == 1 ? mr.PinchDownR : mr.PinchDownL;
                if (!down) continue;
                if (best >= 0) { Pick(best, side); mr.Haptic(side, 0.3f, 0.04f); return; }
                if (onStand) { ClearLifeSize(); mr.Haptic(side, 0.3f, 0.04f); return; }
                if (onSeal) { ToggleLan(); mr.Haptic(side, 0.3f, 0.04f); return; }
            }
        }

        // ── 编辑器 / 桌面：鼠标射线点中棋子（左键按住）拖动，松开结算；点展台 = 收回真人
        void MouseInput()
        {
            var cam = FlyCam.View(game.previewCamera ? game.previewCamera : Camera.main);
            if (!cam || Mouse.current == null) return;
            var ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            var board = game.board;
            var plane = new Plane(board.up, board.TransformPoint(new Vector3(0f, 0.02f, 0f)));
            if (held >= 0)
            {
                if (Mouse.current.leftButton.isPressed)
                {
                    if (plane.Raycast(ray, out float t)) pieces[held].root.localPosition = kit.InverseTransformPoint(ray.GetPoint(t)) + new Vector3(0f, 0.015f, 0f);
                    return;
                }
                Release();
                return;
            }
            hover = -1; standHot = sealHot = false;
            // 射线到每枚棋子中心（底座上方 2 cm）的距离
            float bestD = PickR * board.lossyScale.x;
            for (int i = 0; i < pieces.Count; i++)
            {
                var c = pieces[i].root.TransformPoint(new Vector3(0f, 0.02f, 0f));
                float d = Vector3.Cross(ray.direction, c - ray.origin).magnitude;
                if (d < bestD) { bestD = d; hover = i; }
            }
            if (hover < 0 && plane.Raycast(ray, out float ts))
            {
                var kp = kit.InverseTransformPoint(ray.GetPoint(ts));
                if (life && Flat(kp - StandAt) < StandR) standHot = true;
                else if (Flat(kp - SealAt) < SealR * 1.4f) sealHot = true;
            }
            if (!Mouse.current.leftButton.wasPressedThisFrame) return;
            if (hover >= 0) Pick(hover, -1);
            else if (standHot) ClearLifeSize();
            else if (sealHot) ToggleLan();
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        int Nearest(Vector3 local, float r)
        {
            int best = -1; float bd = r;
            for (int i = 0; i < pieces.Count; i++)
            {
                float d = Vector3.Distance(local, pieces[i].root.localPosition + new Vector3(0f, 0.02f, 0f));
                if (d < bd) { bd = d; best = i; }
            }
            return best;
        }

        void Pick(int i, int hand)
        {
            held = i; heldHand = hand; hover = -1;
            pieces[i].root.localScale = Vector3.one * 1.25f;
            if (game.sound) game.sound.Cue("select");
        }

        bool OverStand(Vector3 local) => Flat(local - StandAt) < StandR * 1.3f;

        /// <summary>松手：沙盘上 = 加一队；展台上 = 放大成真人；其他地方 = 放回兵匣。</summary>
        void Release()
        {
            if (held < 0) return;
            var p = pieces[held];
            var lp = p.root.localPosition;
            var blp = game.board.InverseTransformPoint(kit.TransformPoint(lp));   // 兵匣本地 → 沙盘本地
            bool onBoard = Mathf.Abs(blp.x) < BoardMap.HalfX * BoardMap.Yard * 0.97f && Mathf.Abs(blp.z) < BoardMap.HalfZ * BoardMap.Yard * 0.97f;
            if (OverStand(lp)) LifeSize(p);
            else if (onBoard)
            {
                double sx = -blp.x / BoardMap.Yard, sz = blp.z / BoardMap.Yard;
                if (Net.LanSession.Linked)
                {
                    // 局域网：只给自己这一队加兵，而且只能落在自己半场；击鼓就位后不能再改
                    bool zh = Loc.Current == Loc.Lang.Zh;
                    if (game.Lan.LocalReady) game.Command?.Say(zh ? "已就位：再击一次鼓取消就位才能改布阵" : "Ready: drum again to unready before changing");
                    else if (sz * BoardMap.Near <= 0) game.Command?.Say(zh ? "联机时只能往自己半场加兵" : "In LAN you can only add to your own half");
                    else game.AddSkirmishBlock(p.troop, Command.BattleCommand.Me, sx, sz);
                }
                else
                {
                    int team = sz > 0 ? 0 : 1;   // 玩家这边（+z）= 我军（王国出生线在 +z，见 Scenario.SpawnLine）
                    game.AddSkirmishBlock(p.troop, team, sx, sz);
                }
            }
            Drop(true);
        }

        void Drop(bool sound)
        {
            if (held < 0) return;
            var p = pieces[held];
            p.root.localPosition = p.rest; p.root.localScale = Vector3.one;
            held = -1; heldHand = -1;
            if (sound && game.sound) game.sound.Cue("stamp");
        }

        // ── 真人大小：站在玩家右前方 0.9 m、面朝玩家；从棋子大小弹性放大到 1:1（1 码 = 0.9144 m）
        void LifeSize(Piece p)
        {
            ClearLifeSize(true);
            var eye = Eye; if (!eye) return;
            var fwd = eye.forward; fwd.y = 0f; if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward; fwd.Normalize();
            var right = Vector3.Cross(Vector3.up, fwd);
            float floor = game.mr && game.mr.Active && game.tray ? game.tray.FloorY() : game.board.position.y - 0.78f;   // 编辑器：桌面下 78 cm 当地板
            var at = eye.position + fwd * 1.1f + right * 0.85f; at.y = floor;
            var look = eye.position - at; look.y = 0f;
            life = Instantiate(p.prefab, at, Quaternion.LookRotation(look.sqrMagnitude > 1e-4f ? look.normalized : -fwd, Vector3.up));
            life.name = "LifeSize_" + p.troop;
            foreach (var c in life.GetComponentsInChildren<Collider>(true)) Destroy(c);
            lifeRig = life.GetComponent<FigureRig>();
            Pose(lifeRig, p.troop);
            lifeScale0 = Vector3.one * (game.board.lossyScale.x * BattleView.TableFigureMul);
            lifeScale1 = Vector3.one * (0.9144f / BoardMap.Yard);
            life.transform.localScale = lifeScale0;
            lifeT = 0f; lifeLeaving = false;
            if (SocketVfxSystem.Instance) SocketVfxSystem.Instance.PlaySummonPillar(at, new Color(1f, 0.82f, 0.48f, 1f), 1.2f, 1.3f);
            if (game.sound) game.sound.Cue("tom");
            Debug.Log($"[Skirmish] 真人大小 {p.troop}");
        }

        void TickLife(float dt)
        {
            lifeT += dt;
            Tick(lifeRig, dt);
            if (lifeLeaving)
            {
                float k = Mathf.Clamp01(lifeT / 0.45f);
                life.transform.localScale = Vector3.Lerp(lifeScale1, lifeScale0, k * k);
                if (k >= 1f) { Destroy(life); life = null; }
                return;
            }
            float u = Mathf.Clamp01(lifeT / 1.1f);
            float e = 1f + 2.2f * Mathf.Pow(u - 1f, 3) + 1.2f * Mathf.Pow(u - 1f, 2);   // easeOutBack
            life.transform.localScale = Vector3.LerpUnclamped(lifeScale0, lifeScale1, e);
        }

        void OnDisable() { ClearLifeSize(true); }
    }
}
