using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 「沙盘对战」桌边兵匣（更多玩法 → 沙盘对战，布阵阶段显示）：
    ///   · 沙盘近边左右木框上各摆一盘小棋子（左 = 王国兵种 + 棋子库登记的玩家棋子，右 = 氏族兵种）；
    ///   · 捏起一枚（编辑器里左键按住）拖到沙盘上松手：落在我方半场 = 加一队我军，落在对面半场 = 加一队敌军（WarGame.AddSkirmishBlock）。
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
        Transform kit, seal;
        Renderer sealGem; MaterialPropertyBlock sealMpb;
        UnityEngine.UI.Text sealLabel;
        int built = -1;   // 按哪个风格（Settings.Era）搭的
        int builtNear = 1;   // 按玩家坐哪一边搭的（局域网红方坐对面，整套兵匣跟着转 180°）
        bool sealHot;
        int held = -1, heldHand = -1, hover = -1;

        /// <summary>这只手 / 鼠标正在用兵匣（WarGame 据此不把这一捏交给战场）。</summary>
        public bool Captures => isActiveAndEnabled && kit && kit.gameObject.activeSelf && (held >= 0 || hover >= 0 || sealHot);
        public bool Showing => kit && kit.gameObject.activeSelf;

        /// <summary>悬停 / 拿着棋子时 HUD 顶部的提示（同控制台按钮的 HoverTipText）。</summary>
        public string HoverTip
        {
            get
            {
                if (!Showing) return null;
                bool zh = Loc.Current == Loc.Lang.Zh;
                if (held >= 0 && held < pieces.Count)
                    return Net.LanSession.Linked
                        ? (zh ? "松手：落在我方半场加一队（联机时只摆自己这边，最多 8 队）" : "Release on your half to add a squad (LAN: your side only, max 8)")
                        : (zh ? "松手：落在我方半场 = 加我军，落在对面半场 = 加敌军（每方最多 8 队）" : "Release: your half = ally squad, far half = enemy squad (max 8 each)");
                if (hover >= 0 && hover < pieces.Count)
                {
                    var p = pieces[hover];
                    string name = zh ? (p.zh ?? Loc.T("troop." + p.troop)) : (p.en ?? Loc.T("troop." + p.troop));
                    return zh ? $"【{name}】捏起拖到沙盘布阵（近半场我军 / 远半场敌军）" : $"[{name}] Pinch & drag onto the board (near = ally / far = enemy)";
                }
                if (sealHot && game.Lan)
                    return game.Lan.Now switch
                    {
                        Net.LanSession.State.Searching or Net.LanSession.State.Connecting => zh ? "【联机】正在找对手…再捏一下取消" : "[LINK] Searching… tap again to cancel",
                        Net.LanSession.State.Lobby or Net.LanSession.State.Fight => zh ? "【联机】再捏一下：退出联机，回到单机" : "[LINK] Tap to leave LAN play",
                        _ => zh ? "【联机】捏一下：在同一 Wi-Fi 里找另一台头显 1v1（对方也捏一下自己的联机印）" : "[LINK] Tap to find another headset on this Wi-Fi for 1v1",
                    };
                return null;
            }
        }

        // 12-18 收拢左右兵匣、撤除桌前联机印与低模真人展台，让两侧 3×3 / 4×3 兵匣与中间时代槽、大鼓在底栏均衡排布。
        const float TrayZ = 0.775f, Slot = 0.049f, PieceY = 0.012f, PickR = 0.030f;
        static int PerRow(int side) => side > 0 ? 3 : 4;
        static float TrayX(int side) => side > 0 ? .472f : -.265f;
        // 桌前双剑联机印已撤除（仅保留常量供旧引用兼容，不再实例化与捕获）
        static readonly Vector3 SealAt = new(-0.365f, 0.004f, 0.80f);
        const float SealR = 0.036f;
        const float SealHitR = 0.050f;

        public void Show(bool on)
        {
            if (on && (built != Settings.Era || Dirty || !kit || builtNear != BoardMap.Near)) Build();
            if (kit) kit.gameObject.SetActive(on);
            if (!on) { Drop(false); hover = -1; sealHot = false; }
        }

        void Build()
        {
            if (kit) Destroy(kit.gameObject);
            pieces.Clear(); held = hover = -1; Dirty = false; built = Settings.Era;
            var board = game.board;
            kit = new GameObject("SkirmishKit").transform; kit.SetParent(board, false);
            builtNear = BoardMap.Near;
            kit.localRotation = BoardMap.Near < 0 ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;   // 局域网红方坐对面：兵匣整套转到他那边
            int kingdomN = Kingdom.Length + Extra.Count, clanN = Clan.Length;
            foreach (var (side, n) in new[] { (1, kingdomN), (-1, clanN) })
            {
                int columns = Mathf.Min(n, PerRow(side)), rows = (n + columns - 1) / columns;
                float cx = TrayX(side) + side * (columns-1) * Slot * .5f;
                SkirmishInlay.Tray(kit, cx, TrayZ + (rows-1) * Slot * .5f, columns, rows, Slot, side > 0);
            }
            void Add(string troop, GameObject pf, int side, int slot, string zh = null, string en = null)
            {
                if (!pf) return;
                var holder = new GameObject("Piece_" + troop).transform; holder.SetParent(kit, false);
                holder.localPosition = new Vector3(TrayX(side) + side * (slot % PerRow(side)) * Slot, PieceY, TrayZ + (slot / PerRow(side)) * Slot);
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
            seal = null; sealGem = null; sealLabel = null;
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

        void Update()
        {
            if (!Showing) return;
            float dt = Time.deltaTime;
            foreach (var p in pieces) Tick(p.rig, dt);
            if (game.Paused) return;
            if (held < 0 && game.pause && game.pause.Captures)
            {
                hover = -1; sealHot = false;
            }
            else if (game.mr && game.mr.Active) HandInput(); else MouseInput();
            // 指着 / 拿着的那枚略放大；联机印也给出同样的反馈
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i]; if (i == held) continue;
                float want = i == hover ? 1.18f : 1f;
                p.root.localScale = Vector3.one * Mathf.MoveTowards(p.root.localScale.x, want, dt * 3f);
            }
            if (sealGem && seal && sealLabel)
            {
                var label = game.LanLabel(Loc.Current == Loc.Lang.Zh);
                if (sealLabel.text != label) sealLabel.text = label;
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
                seal.localScale = Vector3.one * Mathf.MoveTowards(seal.localScale.x, sealHot ? 1.07f : 1f, dt * 3f);
            }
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
            hover = -1; sealHot = false;
            for (int side = 0; side < 2; side++)
            {
                var h = side == 1 ? mr.Right : mr.Left;
                if (!h.tracked) continue;
                var lp = kit.InverseTransformPoint(h.pinchPoint);
                int best = Nearest(lp, PickR * 1.2f);
                bool onSeal = seal && Mathf.Abs(lp.x - SealAt.x) < SealHitR && Mathf.Abs(lp.z - SealAt.z) < SealHitR
                              && lp.y > -0.025f && lp.y < 0.095f;
                if (best >= 0) hover = best;
                if (onSeal) sealHot = true;
                bool down = side == 1 ? mr.PinchDownR : mr.PinchDownL;
                if (!down) continue;
                if (best >= 0) { Pick(best, side); mr.Haptic(side, 0.3f, 0.04f); return; }
                if (onSeal) { game.ToggleLan(); mr.Haptic(side, 0.3f, 0.04f); return; }
            }
        }

        // ── 编辑器 / 桌面：鼠标射线点中棋子（左键按住）拖动，松开结算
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
            hover = -1; sealHot = false;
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
                if (seal && Flat(kp - SealAt) < SealHitR) sealHot = true;
            }
            if (hover < 0 && !sealHot && sealLabel)
                sealHot = RectTransformUtility.RectangleContainsScreenPoint(sealLabel.rectTransform, Mouse.current.position.ReadValue(), cam);
            if (!Mouse.current.leftButton.wasPressedThisFrame) return;
            if (hover >= 0) Pick(hover, -1);
            else if (sealHot) game.ToggleLan();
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

        /// <summary>松手：沙盘上 = 加一队；其他地方 = 放回兵匣。</summary>
        void Release()
        {
            if (held < 0) return;
            var p = pieces[held];
            var lp = p.root.localPosition;
            var blp = game.board.InverseTransformPoint(kit.TransformPoint(lp));   // 兵匣本地 → 沙盘本地
            bool onBoard = Mathf.Abs(blp.x) < BoardMap.HalfX * BoardMap.Yard * 0.97f && Mathf.Abs(blp.z) < BoardMap.HalfZ * BoardMap.Yard * 0.97f;
            if (onBoard)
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
    }
}
