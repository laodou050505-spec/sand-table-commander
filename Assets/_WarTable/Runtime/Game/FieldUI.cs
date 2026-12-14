using System.Collections.Generic;
using UnityEngine;
using WarTable.Command;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 战场提示（11-03 用户：场景里不要大段文字，要玩中学）：全是贴着地形的光环和线，不写字。
    /// - 己方每支部队脚下一圈骨白淡光环；视线落上去变亮（= 可以捏它）；选中变金色、加粗、轻轻呼吸。
    /// - 选中己方部队后，敌军脚下浮出暗红淡光环（= 可以冲它）；看着某支敌军时它亮起。
    /// - 划线时沙盘上一道金线（长度 = 队宽）和一个朝向箭头。
    /// - 下令的一瞬那支部队的光环弹一圈：冲锋 / 冲敌朱红外扩、坚守骨白内收、撤退青灰外扩、移动 / 列阵金色小弹。
    /// - 布阵时我方帅旗脚下一圈金光呼吸（= 看着帅旗捏一下开战），看着时更亮。
    /// 顶点逐个贴到地形上（BattleView.Ground）再抬 0.35 码，丘陵上不穿地、不悬空；
    /// 材质 WarTable/CoverUnlit（半透明、深度测试，棋子挡得住光环）。
    /// </summary>
    public class FieldUI : MonoBehaviour
    {
        public Material mat;
        public BattleView view;
        public Transform board;

        class Part
        {
            public GameObject go; public Mesh mesh; public MeshRenderer r; public bool used;
            public int geomKind; public float g0, g1, g2, g3, g4;
        }
        readonly Dictionary<string, Part> parts = new();
        readonly Dictionary<string, (float t, string kind)> pulses = new();
        readonly List<Vector3> vs = new(); readonly List<Vector2> us = new(); readonly List<int> ts = new();
        Texture2D soft;
        MaterialPropertyBlock mpb;
        static readonly int ColorId = Shader.PropertyToID("_BaseColor"), MapId = Shader.PropertyToID("_BaseMap");
        static readonly Color Bone = new(0.93f, 0.89f, 0.8f), Gold = new(1f, 0.8f, 0.36f), Blood = new(0.85f, 0.16f, 0.1f), Slate = new(0.55f, 0.68f, 0.85f),
            Cyan = new(0.28f, 0.86f, 0.96f), Emerald = new(0.32f, 0.86f, 0.42f);
        const int Seg = 28, LineSeg = 10;
        const float Lift = 0.35f;   // 码

        void Init()
        {
            if (soft) return;
            mpb = new MaterialPropertyBlock();
            // 双轨柔光能量芯缘（128×4：锐利亮金细芯线 + 两侧丝滑柔光辉晕）
            soft = new Texture2D(128, 4, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "FieldSoft" };
            for (int x = 0; x < 128; x++)
            {
                float u = (x + 0.5f) / 128f;
                float glow = Mathf.Pow(Mathf.Sin(Mathf.PI * u), 1.45f) * 0.55f;
                float core = Mathf.Exp(-Mathf.Pow((u - 0.5f) * 6.8f, 2f)) * 0.72f;
                float edgeRim = (Mathf.Exp(-Mathf.Pow((u - 0.16f) * 14f, 2f)) + Mathf.Exp(-Mathf.Pow((u - 0.84f) * 14f, 2f))) * 0.25f;
                float a = Mathf.Clamp01(glow + core + edgeRim);
                float tint = Mathf.Clamp01(0.86f + core * 0.2f);
                for (int y = 0; y < 4; y++) soft.SetPixel(x, y, new Color(tint, tint, 1f, a));
            }
            soft.Apply();
        }

        /// <summary>下令时调用（BattleCommand.Ordered）：这些部队的光环弹一圈。</summary>
        public void OnOrder(string cmd, IReadOnlyList<string> groups)
        {
            foreach (var g in groups) pulses[g] = (Time.time, cmd);
        }

        /// <summary>引导要强调的目标（Tutorial.Tick 给）：某支部队 / 帅旗光环大幅呼吸，可选一条示范虚线。</summary>
        public struct Focus
        {
            public int team; public string group; public string alsoOwn; public bool standard;
            public bool hintLine; public double x0, z0, x1, z1;
            /// <summary>教学的落点金圈（11-09：“拿到金圈里松手”），沙盘坐标（码）。</summary>
            public bool ring; public double rx, rz;
        }
        public Focus focus;
        /// <summary>捏住帅旗的进度 0–1（WarGame 给）：满了开战或触发天剑。</summary>
        public float standardHold;

        /// <summary>方案 A 战略台拖放瞄准预览（天剑冲击圈、左台直派军团光圈箭头或援军空降区）。</summary>
        public struct DeckAimPreview
        {
            public bool active;
            public bool isUlt;
            public bool isSquad;
            public double x, z;
            public bool hasAnchor;
            public double ax, az;
            public bool isHostileTarget;
            public bool isGoldTarget;
            public double targetRadius;
        }
        public DeckAimPreview deckAim;
        /// <summary>当前光标落于沙盘的模拟坐标（用于箭塔射程警戒阈值判定）与分路空降预览(-1西/+1东/0无)。</summary>
        public P2? cursorPoint;
        public int previewLane;
        /// <summary>亲临 2.0 开关：收缩普通贴地圈线宽与透明度，去掉 10m 大荧光黄圈糊地感。</summary>
        public bool immersive;
        /// <summary>房间级 4m MR 巨台开关：适度收细普通圈与箭头，像精致桌面战棋桌游般克制。</summary>
        public bool roomTable;

        float denyT = -9f;
        /// <summary>这一下不行（没选部队就点敌军、布阵时冲敌）：被看着的那支部队光环闪一下暗红。</summary>
        public void OnDeny() => denyT = Time.time;

        // ------------------------------------------------------------ 摆沙盘：按掌进度环（世界坐标，不挂在沙盘下，沙盘这时还藏着）

        GameObject palmGo; Mesh palmMesh; MeshRenderer palmR;
        /// <summary>摆沙盘阶段：手掌按在桌上时，手掌周围一圈金环随进度画满（1 秒）；没按时什么都不画。</summary>
        public void Palm(Vector3? center, float progress)
        {
            Init();
            if (!palmGo)
            {
                palmGo = new GameObject("UI_Palm");
                palmMesh = new Mesh { name = "UI_Palm" }; palmMesh.MarkDynamic();
                palmGo.AddComponent<MeshFilter>().sharedMesh = palmMesh;
                palmR = palmGo.AddComponent<MeshRenderer>(); palmR.sharedMaterial = mat; palmR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            bool on = center.HasValue && progress > 0.02f;
            palmGo.SetActive(on);
            if (!on) return;
            vs.Clear(); us.Clear(); ts.Clear();
            const float r = 0.085f, w = 0.012f;
            int seg = Mathf.Max(2, Mathf.CeilToInt(Seg * progress));
            for (int i = 0; i <= seg; i++)
            {
                float ang = Mathf.PI * 0.5f - progress * Mathf.PI * 2f * i / seg, cs = Mathf.Cos(ang), sn = Mathf.Sin(ang);
                for (int j = 0; j < 2; j++)
                {
                    float rr = r + (j == 0 ? -w : w) * 0.5f;
                    vs.Add(center.Value + new Vector3(cs * rr, 0.004f, sn * rr)); us.Add(new Vector2(j, 0.5f));
                }
            }
            Strip(seg);
            palmMesh.Clear(); palmMesh.SetVertices(vs); palmMesh.SetUVs(0, us); palmMesh.SetTriangles(ts, 0); palmMesh.RecalculateBounds();
            mpb.SetTexture(MapId, soft); mpb.SetColor(ColorId, new Color(Gold.r, Gold.g, Gold.b, 0.5f + 0.45f * progress));
            palmR.SetPropertyBlock(mpb);
        }

        /// <summary>每帧（模拟步进之后）。cmd = null 时全部藏起来（封面、结算）。</summary>
        public void Tick(BattleCommand cmd, bool deploying, Transform standard, Battle expedition = null)
        {
            if (cmd == null || !board || !view) { HideAll(); return; }
            Init();
            foreach (var p in parts.Values) p.used = false;
            bool anySel = cmd.Selected.Count > 0;
            float t = Time.time;
            foreach (var f in cmd.Flags())
            {
                var (rx, rz, rr) = cmd.Ring(f.group, f.team);
                float ux = -(float)rx, uz = (float)rz, r = (float)rr;
                string key = f.team + f.group;
                // 引导强调：这支部队的光环大幅呼吸（比悬停更显眼），外面再套一圈慢慢外扩的涟漪
                bool focused = focus.group == f.group && focus.team == f.team || f.team == BattleCommand.Me && focus.alsoOwn == f.group;
                if (focused)
                {
                    float k = (t * 0.7f) % 1f;
                    Ring("f" + key, ux, uz, r * (1f + 0.6f * k), 0.5f, f.team == BattleCommand.Me ? Gold : Blood, 0.8f * (1f - k));
                }
                if (f.team == BattleCommand.Me)
                {
                    var it = cmd.Intent(f.group);
                    if (it.HasValue)
                    {
                        Color ic = it.Value.kind switch
                        {
                            "attack" or "struct" => Blood,
                            "rune" => Cyan,
                            "bush" => Emerald,
                            _ => Gold,
                        };
                        Arrow("a" + key, ux, uz, -(float)it.Value.x, (float)it.Value.z, r, ic, it.Value.kind == "aim" ? (f.selected ? 0.8f : 0.5f) : f.selected ? 0.95f : 0.72f, t);
                    }
                    float a = f.selected ? 0.8f + 0.12f * Mathf.Sin(t * 4f) : f.hover ? 0.6f : focused ? 0.45f + 0.3f * Mathf.Sin(t * 4f) : 0.22f;
                    Ring(key, ux, uz, r, f.selected ? 0.9f : 0.6f, f.selected ? Gold : Bone, a, keepAlpha: f.selected || focused);
                    if (pulses.TryGetValue(f.group, out var pl))
                    {
                        float k = (t - pl.t) / 0.6f;
                        if (k >= 1f) pulses.Remove(f.group);
                        else
                        {
                            var (pc, s0, s1) = pl.kind switch
                            {
                                "charge" or "attack" => (Blood, 1f, 2f),
                                "hold" => (Bone, 1.7f, 1f),
                                "retreat" => (Slate, 1f, 1.8f),
                                _ => (Gold, 1f, 1.35f),
                            };
                            float e = 1f - (1f - k) * (1f - k);
                            Ring("p" + key, ux, uz, r * Mathf.Lerp(s0, s1, e), 0.3f + 1.2f * (1f - k), pc, 0.9f * (1f - k));
                        }
                    }
                }
                else if (f.hover || anySel || focused)
                {
                    float flash = f.hover ? Mathf.Clamp01(1f - (t - denyT) / 0.35f) : 0f;   // 拒绝：闷一下暗红闪光
                    Ring(key, ux, uz, r * (1f + 0.15f * flash), f.hover ? 0.9f + 0.6f * flash : 0.5f, Blood, f.hover ? Mathf.Max(anySel ? 0.9f : 0.45f, flash) : 0.2f);
                }
            }
            if (!deploying && expedition?.Boss is { Alive: true } boss && expedition.Exposed)
            {
                float x = -(float)boss.X, z = (float)boss.Z;
                float remaining = Mathf.Clamp01((float)(expedition.BossPulse - expedition.Time) / Battle.WindupSeconds);
                Color edge = expedition.ExpeditionChapter == 0 ? new Color(1, 0.28f, 0.07f) : new Color(1, 0.54f, 0.12f);
                Ring("windupArea", x, z, Battle.PulseRadius, 0.60f, edge, 0.85f, important: true);
                Ring("windupTimer", x, z, Battle.PulseRadius - 0.65f, 0.29f, Bone, 0.95f, remaining, important: true);
            }
            // 轻 RTS 战略资源据点地面归属高亮圈 + 巨神预警圈 + 敌塔射程圈
            if (cmd.Moba != null)
            {
                var moba = cmd.Moba;
                for (int i = 0; i < moba.CapturePoints.Count; i++)
                {
                    var cp = moba.CapturePoints[i];
                    Color cpc = cp.Owner == 0 ? Cyan : cp.Owner == 1 ? Blood : Gold;
                    float cpAlpha = (cp.Owner >= 0 || System.Math.Abs(cp.Progress) > 0.05)
                        ? 0.48f + 0.18f * Mathf.Sin(t * 2.8f + i)
                        : 0.28f;
                    Ring("mobaCp_" + cp.Id, -(float)cp.Cx, (float)cp.Cz, (float)cp.Radius + 0.25f, 0.58f, cpc, cpAlpha);
                }

                // 巨神重砸蓄力红橙预警圈（外边界告警圈 + 倒计时收紧内圈，引导玩家天剑打断）
                if (moba.ColossusChanneling)
                {
                    float rem = Mathf.Max(0f, (float)(moba.ColossusImpactTime - cmd.BattleTime));
                    float total = Mathf.Max(0.1f, (float)(moba.ColossusImpactTime - moba.ColossusLastCastAt));
                    float u = 1f - Mathf.Clamp01(rem / total);
                    float cx = -(float)moba.ColossusTargetX;
                    float cz = (float)moba.ColossusTargetZ;
                    float r = (float)moba.ColossusRadius;
                    float pulse = 0.65f + 0.35f * Mathf.Sin(t * 11f);
                    Ring("colossusWarnOuter", cx, cz, r, 0.82f, new Color(1.0f, 0.18f, 0.10f), 0.85f * pulse, important: true);
                    Ring("colossusWarnInner", cx, cz, Mathf.Max(1.2f, r * (1f - u * 0.88f)), 0.72f, new Color(1.0f, 0.58f, 0.12f), 0.92f, important: true);
                }

                // 敌方箭塔射程警戒圈（仅在己方接近或悬停拖兵意图靠近时浮现，避免满屏画圈花哨）
                bool activeCursor = cursorPoint.HasValue;
                bool playerIntent = anySel || cmd.HoverTarget != null || deckAim.active || cmd.Pinch.DragPreview.HasValue;
                foreach (var st in moba.Structures)
                {
                    if (st.Destroyed || st.Team != BattleCommand.Foe || st.IsCrystal) continue;
                    double r = st.Range;
                    bool allyIn = cmd.HasOwnAgentWithin(st.Cx, st.Cz, r + 2.5);
                    bool cursorNear = activeCursor && playerIntent
                        && ((cursorPoint!.Value.x - st.Cx) * (cursorPoint.Value.x - st.Cx) + (cursorPoint.Value.z - st.Cz) * (cursorPoint.Value.z - st.Cz)) <= (r + 6.5) * (r + 6.5);
                    bool allyNear = anySel && cmd.HasOwnAgentWithin(st.Cx, st.Cz, r + 6.5);
                    if (!allyIn && !cursorNear && !allyNear) continue;

                    Color tc = allyIn ? new Color(1.0f, 0.24f, 0.16f) : new Color(0.95f, 0.44f, 0.22f);
                    float ta = allyIn ? (0.42f + 0.16f * Mathf.Sin(t * 6f)) : 0.28f;
                    Ring("towerRange_" + st.Id, -(float)st.Cx, (float)st.Cz, (float)r, 0.42f, tc, ta);
                }

                // 右台悬停或切换分路时，在沙盘对应半场精确亮起空降落点双环
                if (!deckAim.active && previewLane != 0)
                {
                    int lane = previewLane < 0 ? -1 : 1;
                    MobaStructure? anchor = null;
                    foreach (var st in moba.Structures)
                    {
                        if (st.Destroyed || st.Team != BattleCommand.Me || st.IsCrystal || st.Lane != lane) continue;
                        if (anchor == null || st.Tier < anchor.Tier) anchor = st;
                    }
                    double sx, sz;
                    if (anchor != null) { sx = anchor.Cx; sz = anchor.Cz + 5.0; }
                    else { var kp = moba.KeepOf(BattleCommand.Me); sx = (kp?.Cx ?? 0.0) + (lane < 0 ? 7.5 : -7.5); sz = (kp?.Cz ?? 49.0) - 8.0; }
                    Ring("previewDropOuter", -(float)sx, (float)sz, 5.2f + 0.45f * Mathf.Sin(t * 5f), 0.75f, Cyan, 0.80f);
                    Ring("previewDropInner", -(float)sx, (float)sz, 2.8f, 0.55f, Emerald, 0.86f);
                }
            }
            if (deckAim.active)
            {
                float dux = -(float)deckAim.x, duz = (float)deckAim.z;
                if (deckAim.isUlt)
                {
                    Ring("deckUltOuter", dux, duz, 12.5f, 1.35f, Gold, 0.85f + 0.12f * Mathf.Sin(t * 7f), important: true);
                    Ring("deckUltInner", dux, duz, 5.8f + 0.6f * Mathf.Sin(t * 6f), 1.0f, Blood, 0.88f, important: true);
                }
                else if (deckAim.isSquad)
                {
                    Color sc = deckAim.isHostileTarget ? Blood : deckAim.isGoldTarget ? Gold : Cyan;
                    float rad = deckAim.targetRadius > 0.5 ? (float)deckAim.targetRadius : 4.2f;
                    Ring("deckSquadRing", dux, duz, rad, 1.0f, sc, 0.92f);
                    if (deckAim.hasAnchor)
                    {
                        float aux = -(float)deckAim.ax, auz = (float)deckAim.az;
                        Arrow("deckSquadArrow", aux, auz, dux, duz, 3.6f, sc, 0.92f, t);
                    }
                }
                else
                {
                    Ring("deckDropCursor", dux, duz, 4.8f, 0.9f, Cyan, 0.85f);
                    if (deckAim.hasAnchor)
                    {
                        float aux = -(float)deckAim.ax, auz = (float)deckAim.az;
                        Ring("deckDropAnchor", aux, auz, 6.2f + 0.5f * Mathf.Sin(t * 5f), 1.05f, Emerald, 0.92f);
                        Arrow("deckDropArrow", aux, auz, dux, duz, 6.2f, Emerald, 0.88f, t);
                    }
                }
            }
            var line = cmd.PreviewLine;
            // 11-07：捏住一支部队拖动——支持直接指派敌军或 MOBA 箭楼/战旗/补给/草丛
            var drag = cmd.Pinch.DragPreview;
            if (drag.HasValue)
            {
                var gp = drag.Value.unit.group; var dg = gp == Grp.Arch ? WarTable.Sim.Groups.Arch : gp == Grp.Cav ? WarTable.Sim.Groups.Cav : gp == Grp.Ha ? WarTable.Sim.Groups.Ha : WarTable.Sim.Groups.Inf;
                var (rx0, rz0, rr0) = cmd.Ring(dg);
                var end = drag.Value.end; var foe = cmd.DragFoe; var mt = cmd.DragMobaTarget;
                if (foe != null)
                {
                    var (fx, fz, fr) = cmd.Ring(foe, BattleCommand.Foe);
                    Arrow("drag", -(float)rx0, (float)rz0, -(float)fx, (float)fz, (float)rr0, Blood, 0.95f, t);
                    Ring("dragFoe", -(float)fx, (float)fz, (float)fr * (1.05f + 0.06f * Mathf.Sin(t * 8f)), 1.1f, Blood, 0.95f);
                }
                else if (mt.HasValue)
                {
                    var mv = mt.Value;
                    Color mc = mv.kind switch
                    {
                        MobaOrderKind.AttackStruct => Blood,
                        MobaOrderKind.CaptureAltar => Gold,
                        MobaOrderKind.TakeRune => Cyan,
                        _ => Emerald,
                    };
                    Arrow("drag", -(float)rx0, (float)rz0, -(float)mv.x, (float)mv.z, (float)rr0, mc, 0.95f, t);
                    Ring("dragMoba", -(float)mv.x, (float)mv.z, (float)mv.radius * (1.05f + 0.08f * Mathf.Sin(t * 7f)), 1.05f, mc, 0.95f);
                }
                else
                {
                    Arrow("drag", -(float)rx0, (float)rz0, -(float)end.x, (float)end.z, (float)rr0, Gold, 0.95f, t);
                    Ring("dragEnd", -(float)end.x, (float)end.z, 3.2f, 0.8f, Gold, 0.9f);
                }
            }
            if (line.HasValue) Line(line.Value);
            else if (focus.hintLine) Dashes(focus.x0, focus.z0, focus.x1, focus.z1, t);
            if (focus.ring)
            {
                float k = (t * 0.8f) % 1f;
                Ring("tutRing", -(float)focus.rx, (float)focus.rz, 6f, 1.1f, Gold, 0.95f);
                Ring("tutRing2", -(float)focus.rx, (float)focus.rz, 6f * (1f + 0.5f * k), 0.6f, Gold, 0.7f * (1f - k));
            }
            bool stdUltReady = !deploying && cmd.Moba != null && cmd.Moba.Merit[0] >= MobaState.UltimateCost;
            if ((deploying || stdUltReady) && standard)
            {
                bool look = cmd.HoverTarget is { kind: TargetKind.Standard };
                var lp = board.InverseTransformPoint(standard.position) / BoardMap.Yard;
                float br = 0.5f + 0.5f * Mathf.Sin(t * 2.6f);
                Ring("std", lp.x, lp.z, look ? 4.2f : 3.6f + 0.5f * br, 0.8f, Gold, look ? 0.9f : 0.3f + 0.3f * br);
                // 11-09 防误触：帅旗要捏住停 0.7 秒才开战（或满功放天剑）——捏住时帅旗脚下一道金弧随进度画满
                if (standardHold > 0f)
                {
                    Ring("stdHoldBg", lp.x, lp.z, 6f, 1.4f, Bone, 0.35f);
                    Ring("stdHold", lp.x, lp.z, 6f, 1.6f, Gold, 1f, standardHold);
                }
                if (focus.standard)
                {
                    float k = (t * 0.7f) % 1f;
                    Ring("fstd", lp.x, lp.z, 4f * (1f + 0.7f * k), 0.6f, Gold, 0.85f * (1f - k));
                }
            }
            foreach (var p in parts.Values) if (p.go.activeSelf != p.used) p.go.SetActive(p.used);
        }

        public void HideAll() { foreach (var p in parts.Values) if (p.go.activeSelf) p.go.SetActive(false); }

        public void Clear()
        {
            foreach (var p in parts.Values) { if (p.go) Destroy(p.go); if (p.mesh) Destroy(p.mesh); }
            parts.Clear(); pulses.Clear();
            deckAim = default;
            cursorPoint = null;
            previewLane = 0;
        }

        // ------------------------------------------------------------ 网格

        Vector3 OnGround(float ux, float uz)
        {
            var (pos, up) = view.Ground(ux, uz);
            return pos + up * (Lift * BoardMap.Yard);
        }

        bool SameGeom(string key, int kind, float a, float b, float c, float d, float e, Color col, float alpha)
        {
            if (!parts.TryGetValue(key, out var p)) return false;
            if (p.geomKind != kind) return false;
            if (Mathf.Abs(p.g0 - a) > 0.03f || Mathf.Abs(p.g1 - b) > 0.03f || Mathf.Abs(p.g2 - c) > 0.03f
                || Mathf.Abs(p.g3 - d) > 0.03f || Mathf.Abs(p.g4 - e) > 0.03f)
                return false;
            mpb.SetTexture(MapId, soft);
            mpb.SetColor(ColorId, new Color(col.r, col.g, col.b, alpha));
            p.r.SetPropertyBlock(mpb);
            p.used = true;
            return true;
        }

        void Ring(string key, float ux, float uz, float r, float w, Color c, float a, float frac = 1f, bool important = false, bool keepAlpha = false)
        {
            if (immersive)
            {
                w *= important ? 0.80f : 0.55f;
                if (!important && key != "std" && key != "dragFoe" && key != "dragMoba" && key != "dragEnd" && !key.StartsWith("tut") && !key.StartsWith("deckSquad"))
                    a *= keepAlpha ? 0.78f : 0.35f;
            }
            else if (roomTable)
            {
                w *= important ? 0.88f : 0.72f;
                if (!important && !keepAlpha && key != "std" && key != "dragFoe" && key != "dragMoba" && key != "dragEnd" && !key.StartsWith("tut") && !key.StartsWith("deckSquad"))
                    a *= 0.55f;
            }
            if (SameGeom(key, 1, ux, uz, r, w, frac, c, a)) return;
            vs.Clear(); us.Clear();
            for (int i = 0; i <= Seg; i++)
            {
                float ang = Mathf.PI * 0.5f - i * Mathf.PI * 2f * Mathf.Clamp01(frac) / Seg, cs = Mathf.Cos(ang), sn = Mathf.Sin(ang);
                for (int j = 0; j < 2; j++)
                {
                    float rr = Mathf.Max(0.1f, r + (j == 0 ? -w : w) * 0.5f);
                    vs.Add(OnGround(ux + cs * rr, uz + sn * rr)); us.Add(new Vector2(j, 0.5f));
                }
            }
            Strip(Seg);
            Commit(key, c, a, 1, ux, uz, r, w, frac);
        }

        /// <summary>划线预览：沿线一条贴地金带（宽 0.8 码）+ 线中点前方一个朝向箭头。</summary>
        /// <summary>示范虚线（模拟坐标两端）：一节一节的金色短划，从起点往终点依次亮起，像笔在走——示意“这样拖一条线”。</summary>
        void Dashes(double x0, double z0, double x1, double z1, float t)
        {
            const int N = 7;
            var a = new Vector2(-(float)x0, (float)z0); var b = new Vector2(-(float)x1, (float)z1);
            var dir = (b - a); float len = dir.magnitude; if (len < 1e-3f) return; dir /= len;
            var side = new Vector2(-dir.y, dir.x);
            float run = (t * 0.8f) % 1.4f;   // 0–1 画出来，再停 0.4
            for (int i = 0; i < N; i++)
            {
                float u0 = (float)i / N, u1 = u0 + 0.6f / N;
                float vis = Mathf.Clamp01((run - u0) * 6f);
                if (vis <= 0f) continue;
                vs.Clear(); us.Clear();
                for (int j = 0; j <= 2; j++)
                {
                    var m = a + dir * (len * Mathf.Lerp(u0, u1, j / 2f));
                    for (int k = 0; k < 2; k++) { var p = m + side * (k == 0 ? -0.8f : 0.8f); vs.Add(OnGround(p.x, p.y)); us.Add(new Vector2(k, 0.5f)); }
                }
                Strip(2);
                Commit("dash" + i, Gold, 0.95f * vis);
            }
        }

        void Line(LineOrder o)
        {
            float yaw = (float)o.yaw, len = Mathf.Max(1f, (float)o.length);
            var c = new Vector2(-(float)o.x, (float)o.z);
            // 模拟坐标里右 = (cos, −sin)、前 = (−sin, −cos)；Unity 本地 x = −模拟 x
            var right = new Vector2(-Mathf.Cos(yaw), -Mathf.Sin(yaw));
            var fwd = new Vector2(Mathf.Sin(yaw), -Mathf.Cos(yaw));
            vs.Clear(); us.Clear();
            for (int i = 0; i <= LineSeg; i++)
            {
                var m = c + right * (len * ((float)i / LineSeg - 0.5f));
                for (int j = 0; j < 2; j++)
                {
                    var p = m + fwd * (j == 0 ? -0.4f : 0.4f);
                    vs.Add(OnGround(p.x, p.y)); us.Add(new Vector2(j, 0.5f));
                }
            }
            Strip(LineSeg);
            Commit("line", Gold, 0.95f);
            // 箭头：实心三角
            vs.Clear(); us.Clear(); ts.Clear();
            Vector2 tip = c + fwd * 3.2f, b0 = c + fwd * 1.2f + right * 1.3f, b1 = c + fwd * 1.2f - right * 1.3f;
            foreach (var p in new[] { tip, b0, b1 }) { vs.Add(OnGround(p.x, p.y)); us.Add(new Vector2(0.5f, 0.5f)); }
            ts.AddRange(new[] { 0, 1, 2 });
            Commit("arrow", Gold, 0.95f);
        }

        /// <summary>贴地箭头（Unity 本地码）：从部队光环边起，到目标前 2 码止；箭杆宽 1.1 码，杆上一节节亮光往前流动（看得出方向）。</summary>
        void Arrow(string key, float x0, float z0, float x1, float z1, float startGap, Color c, float a, float t)
        {
            var p0 = new Vector2(x0, z0); var p1 = new Vector2(x1, z1); var d = p1 - p0; float len = d.magnitude;
            if (len < startGap + 6f) return;
            float alpha = a * (immersive ? 0.78f : roomTable ? 0.88f : 1f);
            float pulseA = alpha * (0.85f + 0.15f * Mathf.Sin(t * 5f));
            float geomTag = startGap + (immersive ? 1000f : roomTable ? 500f : 0f);
            if (SameGeom(key, 2, x0, z0, x1, z1, geomTag, c, pulseA)) return;
            float wk = immersive ? 0.55f : roomTable ? 0.72f : 1f;
            d /= len; var side = new Vector2(-d.y, d.x);
            var s0 = p0 + d * startGap; var tip = p1 - d * 2f; var neck = tip - d * 3.2f;
            float shaft = (neck - s0).magnitude; int n = Mathf.Max(2, Mathf.CeilToInt(shaft / 2.5f));
            vs.Clear(); us.Clear();
            for (int i = 0; i <= n; i++)
            {
                var m = Vector2.Lerp(s0, neck, (float)i / n);
                for (int j = 0; j < 2; j++) { var q = m + side * ((j == 0 ? -0.9f : 0.9f) * wk); vs.Add(OnGround(q.x, q.y)); us.Add(new Vector2(j, 0.5f)); }
            }
            Strip(n);
            int bi = vs.Count;
            foreach (var q in new[] { tip, neck + side * (2.8f * wk), neck - side * (2.8f * wk) }) { vs.Add(OnGround(q.x, q.y)); us.Add(new Vector2(0.5f, 0.5f)); }
            ts.AddRange(new[] { bi, bi + 1, bi + 2 });
            Commit(key, c, pulseA, 2, x0, z0, x1, z1, geomTag);
        }

        void Strip(int seg)
        {
            ts.Clear();
            for (int i = 0; i < seg; i++)
            {
                int a = i * 2;
                ts.AddRange(new[] { a, a + 1, a + 2, a + 1, a + 3, a + 2 });
            }
        }

        void Commit(string key, Color c, float a, int kind = 0, float g0 = 0f, float g1 = 0f, float g2 = 0f, float g3 = 0f, float g4 = 0f)
        {
            if (!parts.TryGetValue(key, out var p))
            {
                var go = new GameObject("UI_" + key);
                go.transform.SetParent(board, false);
                var mesh = new Mesh { name = "UI_" + key };
                mesh.MarkDynamic();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
                p = parts[key] = new Part { go = go, mesh = mesh, r = r };
            }
            bool topoChanged = p.mesh.vertexCount != vs.Count || p.geomKind != kind || (int)p.mesh.GetIndexCount(0) != ts.Count;
            if (topoChanged) p.mesh.Clear();
            p.mesh.SetVertices(vs); p.mesh.SetUVs(0, us);
            if (topoChanged) p.mesh.SetTriangles(ts, 0);
            p.mesh.RecalculateBounds();
            p.geomKind = kind; p.g0 = g0; p.g1 = g1; p.g2 = g2; p.g3 = g3; p.g4 = g4;
            mpb.SetTexture(MapId, soft);
            mpb.SetColor(ColorId, new Color(c.r, c.g, c.b, a));
            p.r.SetPropertyBlock(mpb);
            p.used = true;
        }
    }
}
