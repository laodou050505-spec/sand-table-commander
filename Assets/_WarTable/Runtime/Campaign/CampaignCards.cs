using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using WarTable.XR;

namespace WarTable.Campaign
{
    /// <summary>
    /// 立在地图近边上方的一排卡片（奖励三选一、补给站、军械库、战役结束）。每张卡是一张象牙白“征调单”：
    /// 藏青抬头写类别，中间一枚徽章 / 兵种标，下面写名字和一行说明或手写数字。
    /// 选：手指直接点卡面，或者手指着 / 眼睛看着它捏一下。点中的卡被红笔圈出来，其余的往下收走；补给站的卡可以反复点（钱够就行）。
    /// 卡片挂在地图根节点下（跟着沙盘走），本地 XY 立面朝向玩家。
    /// </summary>
    public class CampaignCards : MonoBehaviour
    {
        public class Def
        {
            public string title, caption, detail;
            public string header, icon, name, desc, number, cost, costIcon = "badge_crystals";   // 卡底 = 要付出的（默认星晶；遗迹里也可以是某个兵种 / 伤员）
            public Color iconTint = Color.white, numberColor = CampaignMap.Blue;   // 纹章 / 兵种盾都自带颜色，一般不着色
            public bool enabled = true, repeat;
            public object tag;
        }

        public MRInput mr;
        public Camera editorCam;
        public Game.GameAudio sound;
        public event System.Action<Def> OnPick;
        public bool Showing => cards.Count > 0;
        public int Count => cards.Count;
        /// <summary>当前指向射线命中的卡片世界位置（供 FingerCue 画指向激光点）。</summary>
        public Vector3? PointerHitWorld { get; private set; }

        float size = 1f, cardGap = 0.14f;
        Vector3 fanCenter;
        Quaternion fanRot = Quaternion.Euler(20f, 0f, 0f);
        bool hiddenByPause;
        static Material cardTextMat;
        class Card { public Def d; public Transform t; public MeshRenderer ring; public Rect hit; public float hover, inT, pickT = -1f, outT = -1f; public Vector3 rest; }
        readonly List<Card> cards = new();
        readonly List<Ray> rays = new();
        int lastHover = -1, touchWas = -1; float t0;
        const float CH = 0.17f, CW = CH * 520f / 720f;

        Transform Eye => mr && mr.Active && mr.cam ? mr.cam.transform
            : (Game.FlyCam.On && Game.FlyCam.Cam ? Game.FlyCam.Cam.transform : (editorCam ? editorCam.transform : null));

        /// <summary>计算整排卡片中心面向玩家双眼的局部朝向（正面法线为 -Z：正 Yaw/Pitch 精确对正眼睛，Roll 恒为 0 保持顶底边水平）。</summary>
        Quaternion ComputeFacing(Vector3 center)
        {
            var eye = Eye;
            if (!eye) return Quaternion.Euler(20f, 0f, 0f);
            Vector3 toEye = transform.InverseTransformPoint(eye.position) - center;
            float horiz = Mathf.Sqrt(toEye.x * toEye.x + toEye.z * toEye.z);
            if (horiz < 0.05f) return Quaternion.Euler(20f, 0f, 0f);
            // 卡片面片正面法线是 Vector3.back (-Z)：Euler(0, yaw, 0) * Euler(+pitch, 0, 0) * (0, 0, -1)
            // = (-sin(yaw)*cos(pitch), +sin(pitch), -cos(yaw)*cos(pitch))，精确指向 toEye
            float yaw = Mathf.Atan2(-toEye.x, -toEye.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Clamp(Mathf.Atan2(toEye.y, horiz) * Mathf.Rad2Deg, 8f, 34f);
            return Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(pitch, 0f, 0f);
        }

        /// <summary>按以玩家为圆心的平缓内凹弧排布全部卡片，保持左右与中间底边齐平且正面汇聚朝向玩家眼睛。</summary>
        void LayoutFan(Quaternion rot)
        {
            int n = cards.Count;
            if (n == 0) return;
            float radius = Mathf.Max(1.45f, n * cardGap * 0.95f);
            for (int i = 0; i < n; i++)
            {
                float theta = (i - (n - 1) / 2f) * (cardGap / radius);
                Vector3 offset = new Vector3(radius * Mathf.Sin(theta), 0f, -radius * (1f - Mathf.Cos(theta)));
                var c = cards[i];
                c.rest = fanCenter + rot * offset;
                if (c.t) c.t.localRotation = rot * Quaternion.Euler(0f, theta * Mathf.Rad2Deg, 0f);
            }
        }

        public void Show(IList<Def> defs)
        {
            Clear();
            int n = defs.Count;
            float readable = mr && mr.Active ? Mathf.Clamp(1f / transform.lossyScale.x, 1f, 1.44f) : 1f;
            // 12-18：多卡放大至 0.90、2~3 张事件/奖励/终局卡放大至 1.15，面向玩家双眼平缓内凹排布
            size = (n >= 4 ? 0.90f : 1.15f) * readable;
            cardGap = (CW + (n >= 4 ? 0.011f : 0.024f)) * size;
            fanCenter = new Vector3(0f, n >= 4 ? 0.215f : 0.235f, n >= 4 ? -0.27f : -0.29f);
            fanRot = ComputeFacing(fanCenter);
            for (int i = 0; i < n; i++)
            {
                var c = new Card { d = defs[i], t = new GameObject("Card" + i).transform };
                c.t.SetParent(transform, false);
                Compose(c);
                c.hit = new Rect(-CW / 2, -CH / 2, CW, CH);
                c.inT = -i * 0.08f;
                cards.Add(c);
            }
            LayoutFan(fanRot);
            for (int i = 0; i < cards.Count; i++) cards[i].t.localPosition = cards[i].rest;
            hiddenByPause = false;
            t0 = Time.time; lastHover = -1;
            if (sound) sound.Cue("page");
        }

        public void Clear()
        {
            foreach (var c in cards) if (c.t) Destroy(c.t.gameObject);
            cards.Clear();
            hiddenByPause = false;
            PointerHitWorld = null;
        }

        // ── 卡片版心（米，卡片中心为原点；由 make_campaign_atlas.py card() 的几条线换算：卡高 720 px = CH）
        //    抬头纸带中线 0.0665；金线内框上沿 0.046、下沿 −0.077；齿孔线 −0.0576（下面是价格存根，中线 −0.0673）。
        //    内容区在内框上沿和齿孔线之间，左右各留 1 cm：图标 → 名字 → 一行说明或数字，三行等距；只有图标时放在内容区正中。
        const float HeadY = 0.0665f, FrameTop = 0.046f, Perf = -0.0576f, StubY = -0.0673f, TextW = 0.086f;
        // 内容区高 0.1036：图标 0.042 + 名字 0.0135 + 数字（看上去约 0.016）= 0.0715，剩下的分成四段等距（各 0.008）
        const float IconY = 0.017f, NameY = -0.0188f, LineY = -0.0415f, IconH = 0.042f;

        public Game.WarGame owner;

        static void Label(Transform t, string value, float y, float height, Color color)
        {
            if (string.IsNullOrEmpty(value)) return;
            var go = new GameObject("Inscription", typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.Text));
            var rect = (RectTransform)go.transform;
            rect.SetParent(t, false);
            rect.localPosition = new Vector3(0, y, -0.0012f);
            rect.localScale = Vector3.one * 0.00025f;
            rect.sizeDelta = new Vector2(TextW, height) / 0.00025f;
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.sortingOrder = 42;
            var label = go.GetComponent<UnityEngine.UI.Text>();
            label.font = Game.BattleHUD.LoadUIFont();
            // 卡片文字挂在 QCard 之后一层并遵守深度测试，绝不穿透到暂停菜单等模态浮窗前方
            if (!cardTextMat)
            {
                var sh = Shader.Find("WarTable/HudUI") ?? Shader.Find("UI/Default");
                cardTextMat = new Material(sh) { name = "M_CampaignCard_Text", renderQueue = CampaignArt.QCard + 3 };
                if (cardTextMat.HasProperty("_ZTest"))
                    cardTextMat.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            }
            label.material = cardTextMat;
            label.text = value; label.color = color; label.alignment = TextAnchor.MiddleCenter;
            label.raycastTarget = false; label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.resizeTextForBestFit = true; label.resizeTextMinSize = 23; label.resizeTextMaxSize = 48;
            label.fontStyle = FontStyle.Bold;
            label.fontSize = 48;
        }

        void Compose(Card c)
        {
            var d = c.d; var t = c.t;
            string tagStr = d.tag as string ?? "";
            // 将「原样离开（pass_by）」纳入返回/退回类卡片，箭头镜像向左（←）且不误套暖金主推进底色
            bool isBackCard = tagStr == "back" || tagStr == "shopback" || tagStr == "map" || tagStr == "academy" || tagStr == "summary" || tagStr == "leave" || d.header == "pass_by";
            bool isDepartCard = !isBackCard && (tagStr == "depart" || d.header == "depart");
            // 主离开确认卡（「出发」）轻微暖金提亮底色，与消费功能卡形成层级区分
            Color cardTint = isDepartCard ? new Color(1f, 0.96f, 0.84f, 1f) : Color.white;
            CampaignArt.Quad(t, "card", CH, cardTint, CampaignArt.QCard);
            if (isDepartCard)
            {
                // 给「出发」主确认卡加一圈醒目金边底框
                var rim = CampaignArt.Quad(t, "card", CH * 1.045f, CampaignMap.Gold, CampaignArt.QCard - 1);
                rim.transform.localPosition = new Vector3(0f, 0f, 0.0005f);
            }
            if (!string.IsNullOrEmpty(d.header) && CampaignArt.Has(CampaignArt.L(d.header)))
            {
                var hdr = CampaignArt.Quad(t, CampaignArt.L(d.header), 0.013f, CampaignMap.Gold, CampaignArt.QCard + 1);
                Fit(hdr.transform, TextW); hdr.transform.localPosition = new Vector3(0, HeadY, -0.0004f);
            }
            Label(t, d.title, HeadY, 0.018f, CampaignMap.Gold);
            Label(t, d.caption, NameY, 0.018f, CampaignMap.Ink);
            Label(t, d.detail, LineY, 0.021f, CampaignMap.Ink);
            bool hasName = !string.IsNullOrEmpty(d.caption) || !string.IsNullOrEmpty(d.name) && CampaignArt.Has(d.name);
            bool hasLine = !string.IsNullOrEmpty(d.detail) || !string.IsNullOrEmpty(d.desc) && CampaignArt.Has(d.desc) || !string.IsNullOrEmpty(d.number);
            if (!string.IsNullOrEmpty(d.icon) && CampaignArt.Has(d.icon))
            {
                // 只有图标（出发 / 原样离开 / 战役结束）：图标放大一点、放在内容区正中
                float h = hasName ? IconH : IconH * 1.25f, y = hasName ? IconY : (FrameTop + Perf) / 2f;
                var ic = CampaignArt.Quad(t, d.icon, h, d.iconTint, CampaignArt.QCard + 1);
                ic.transform.localPosition = new Vector3(0, y, -0.0004f);
                // 12-18：「返回 / 取消 / 返回地图」卡的箭头水平镜像 180° 指向左侧（←），彻底告别与「翻页（→）」图标撞车
                if (isBackCard && d.icon == "badge_depart")
                {
                    var s = ic.transform.localScale;
                    ic.transform.localScale = new Vector3(-Mathf.Abs(s.x), s.y, s.z);
                }
            }
            if (hasName && string.IsNullOrEmpty(d.caption))
            {
                var nm = CampaignArt.Quad(t, d.name, 0.0135f, CampaignMap.Ink, CampaignArt.QCard + 1);
                Fit(nm.transform, TextW); nm.transform.localPosition = new Vector3(0, hasLine ? NameY : NameY - 0.008f, -0.0004f);
            }
            if (!string.IsNullOrEmpty(d.desc) && CampaignArt.Has(d.desc))
            {
                // 加大并加深卡片说明小字，解决遗迹/纹章副标题发淡偏小问题
                var ds = CampaignArt.Quad(t, d.desc, 0.0132f, new Color(0.16f, 0.10f, 0.06f), CampaignArt.QCard + 1);
                Fit(ds.transform, TextW); ds.transform.localPosition = new Vector3(0, LineY + 0.002f, -0.0004f);
            }
            else if (!string.IsNullOrEmpty(d.number))
            {
                var nu = CampaignArt.Number(t, d.number, 0.019f, d.numberColor, false, 0.5f, CampaignArt.QCard + 1);
                nu.localPosition = new Vector3(0, LineY, -0.0004f);
            }
            if (!string.IsNullOrEmpty(d.cost))
            {
                // 存根：图标 + 数字作为一组，整组居中
                const float ih = 0.013f, nh = 0.0135f, gap = 0.0025f;
                bool icon = !string.IsNullOrEmpty(d.costIcon);   // 美元标价（$4.99）不带图标
                float iw = icon ? ih + gap : 0f;
                float nw = CampaignArt.NumberWidth(d.cost, nh), total = iw + nw, x0 = -total / 2f;
                if (icon)
                {
                    var cb = CampaignArt.Quad(t, d.costIcon, ih, Color.white, CampaignArt.QCard + 1);
                    cb.transform.localPosition = new Vector3(x0 + ih / 2f, StubY, -0.0004f);
                }
                var cn = CampaignArt.Number(t, d.cost, nh, d.enabled ? CampaignMap.Red : CampaignMap.Gray, false, 0f, CampaignArt.QCard + 1);
                cn.localPosition = new Vector3(x0 + iw, StubY, -0.0004f);
            }
            // 选中 = 盖一个棕红色的邮戳（压在卡的右下角内容区里，不压价格）
            c.ring = CampaignArt.Quad(t, "card_ring", 0.06f, Color.white, CampaignArt.QCard + 2);
            c.ring.transform.localPosition = new Vector3(0.022f, -0.022f, -0.001f);
            c.ring.gameObject.SetActive(false);
            // 钱不够 / 用不了：整张卡压暗（不藏起来，玩家知道有这一项）
            if (!d.enabled) foreach (var r in t.GetComponentsInChildren<MeshRenderer>()) if (r != c.ring && r.name == "card") CampaignArt.Tint(r, new Color(0.62f, 0.6f, 0.58f));
        }

        /// <summary>字太宽就整体缩小到 maxW。</summary>
        static void Fit(Transform t, float maxW)
        {
            var mf = t.GetComponent<MeshFilter>(); if (!mf) return;
            float w = mf.sharedMesh.bounds.size.x * t.localScale.x;
            if (w > maxW) t.localScale *= maxW / w;
        }

        /// <summary>某张卡的状态变了（补给站花了钱）：重画这一张。</summary>
        public void Redraw(int i, Def d)
        {
            if (i < 0 || i >= cards.Count) return;
            var c = cards[i];
            foreach (Transform ch in c.t) Destroy(ch.gameObject);
            c.d = d; Compose(c);
        }

        void Update()
        {
            PointerHitWorld = null;
            if (cards.Count == 0) return;
            bool hidden = owner && (owner.Paused || owner.Now == Game.WarGame.Phase.Place);
            if (hidden != hiddenByPause)
            {
                hiddenByPause = hidden;
                // 暂停菜单打开或局内重新定位沙盘期间暂时隐藏背后战役卡片，彻底杜绝穿插与误触，恢复后无损重现
                for (int i = 0; i < cards.Count; i++)
                    if (cards[i].t) cards[i].t.gameObject.SetActive(!hidden);
            }
            if (hidden || (owner && (owner.pause && owner.pause.Captures || owner.tray && owner.tray.Grabbing))) return;
            float dt = Time.deltaTime;
            bool busy = false;
            foreach (var c in cards) if (c.pickT >= 0f && !c.d.repeat) busy = true;
            // 实时轻柔对齐玩家双眼位置，无论用户坐偏或换视角，卡片始终稳稳正对玩家
            if (!busy)
            {
                var targetRot = ComputeFacing(fanCenter);
                fanRot = Quaternion.Slerp(fanRot, targetRot, 1f - Mathf.Exp(-6f * dt));
                LayoutFan(fanRot);
            }
            int hover = -1; bool tap = false;
            if (!busy && Time.time - t0 > 0.45f)
            {
                rays.Clear();
                if (mr && mr.Active) { mr.Pointers(rays); tap = mr.PinchDown; }
                else if (editorCam && Mouse.current != null) { rays.Add(WarTable.Game.FlyCam.View(editorCam).ScreenPointToRay(Mouse.current.position.ReadValue())); tap = Mouse.current.leftButton.wasPressedThisFrame; }
                foreach (var ray in rays)
                {
                    float best = float.MaxValue;
                    for (int i = 0; i < cards.Count; i++)
                        if (Hit(cards[i], ray, out float d) && d < best) { best = d; hover = i; PointerHitWorld = ray.GetPoint(d); }
                    if (hover >= 0) break;
                }
                int touch = -1;
                for (int i = 0; i < cards.Count && touch < 0; i++) if (Poke.Touch(cards[i].t, cards[i].hit, mr)) touch = i;
                if (touch >= 0) hover = touch;
                if (hover >= 0 && (tap || touch >= 0 && touchWas < 0)) Pick(hover);
                touchWas = touch;
            }
            if (hover != lastHover && hover >= 0 && sound) sound.Cue("hover");
            lastHover = hover;
            for (int i = cards.Count - 1; i >= 0; i--)
            {
                var c = cards[i];
                c.inT += dt;
                float kIn = Mathf.Clamp01(c.inT / 0.3f), e = 1f - (1f - kIn) * (1f - kIn);
                c.hover = Mathf.MoveTowards(c.hover, i == hover && c.d.enabled ? 1f : 0f, dt / 0.15f);
                var p = c.rest + new Vector3(0, -0.06f * (1f - e), 0) + c.t.localRotation * new Vector3(0, 0, -0.012f * c.hover);
                float s = (0.0001f + e) * (1f + 0.05f * c.hover) * size;
                if (c.pickT >= 0f)
                {
                    c.pickT += dt;
                    float k = Mathf.Clamp01(c.pickT / 0.16f);
                    c.ring.gameObject.SetActive(true);
                    c.ring.transform.localScale = Vector3.one * 0.06f * Mathf.Lerp(1.8f, 1f, k * k);
                    float fade = c.d.repeat ? Mathf.Clamp01((1.3f - c.pickT) / 0.4f) : 1f;   // 可以反复点的卡：章停一秒再淡掉
                    CampaignArt.Tint(c.ring, new Color(1f, 1f, 1f, k * fade));
                    if (c.d.repeat && c.pickT > 1.3f) { c.pickT = -1f; c.ring.gameObject.SetActive(false); }
                }
                if (c.outT >= 0f) { c.outT += dt; float k = Mathf.Clamp01(c.outT / 0.35f); p += new Vector3(0, -0.08f * k, 0); s *= 1f - k; }
                c.t.localPosition = p; c.t.localScale = Vector3.one * Mathf.Max(0.0001f, s);
            }
        }

        void Pick(int i)
        {
            if (cards.Exists(card => card.pickT >= 0 && !card.d.repeat)) return;
            var c = cards[i];
            if (!c.d.enabled) { if (sound) sound.Cue("deny"); return; }
            if (sound) sound.Cue(c.d.repeat ? "select" : "stamp");
            c.pickT = 0f;
            if (!c.d.repeat)
                for (int k = 0; k < cards.Count; k++) if (k != i) cards[k].outT = 0f;
            Debug.Log("[Campaign] 选卡 " + i + " " + c.d.header + " " + c.d.name);
            if (c.d.repeat) OnPick?.Invoke(c.d);
            else StartCoroutine(After(0.9f, c.d));
        }

        System.Collections.IEnumerator After(float s, Def d)
        {
            yield return new WaitForSeconds(s);
            while (owner && owner.Paused) yield return null;
            Clear();
            OnPick?.Invoke(d);
        }

        /// <summary>编辑器验收：直接点第 i 张。</summary>
        public void PickIndex(int i) { if (i >= 0 && i < cards.Count) Pick(i); }

        static bool Hit(Card c, Ray r, out float d)
        {
            d = 0f; var t = c.t;
            if (!t || !t.gameObject.activeInHierarchy) return false;
            Vector3 o = t.InverseTransformPoint(r.origin), v = t.InverseTransformVector(r.direction);
            if (Mathf.Abs(v.z) < 1e-5f) return false;
            float k = -o.z / v.z; if (k <= 0f) return false;
            var p = o + v * k; d = Vector3.Distance(r.origin, t.TransformPoint(p));
            return c.hit.Contains(new Vector2(p.x, p.y));
        }
    }
}
