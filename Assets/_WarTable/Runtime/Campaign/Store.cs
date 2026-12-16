using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace WarTable.Campaign
{
    /// <summary>
    /// 12-15 付费项（补兵 / 现成皮肤 / 定制皮肤）。当前不接充值：钱包金额无限，买东西只记日志。
    /// 以后接真支付：只改 Wallet.Pay；接真定制后台：实现 ISkinBackend 换掉 SkinStore.Backend。
    /// </summary>
    public static class Wallet
    {
        /// <summary>不接充值入口，金额视为无限。</summary>
        public const bool Unlimited = true;
        /// <summary>价格一律按美元标，单位：美分（99 = $0.99）。</summary>
        public const string Currency = "USD";
        public const int ReplenishPrice = 99, SkinPrice = 499, CustomSkinPrice = 999;
        /// <summary>卡面上的标价：$0.99 / $4.99。</summary>
        public static string Label(int cents) => "$" + (cents / 100) + "." + (cents % 100).ToString("00");
        /// <summary>付款 = 下一张订单（见 OrderDesk）。现在不接充值、不真扣钱，订单直接记成已付。</summary>
        public static bool Pay(string kind, string item, int cents)
        {
            var o = OrderDesk.Place(kind, item, cents);
            Debug.Log($"[Store] 下单 {o.id} {kind}:{item} {Label(cents)}（未接充值，金额无限）");
            return o != null;
        }
    }

    /// <summary>
    /// 12-15 统一下单入口：游戏内付费项（补兵 / 皮肤 / 定制皮肤）和实体棋子订单（丁玖杨的棋子生成界面）都走这里，
    /// 订单结构一致，以后接真支付 / 真后台只换 OrderDesk.Backend。
    /// 实体棋子：棋子生成界面调用 OrderDesk.Place("figure", 棋子 id, 价格美分, 备注) 即可；查单用 OrderDesk.All。
    /// </summary>
    [System.Serializable]
    public class StoreOrder
    {
        public string id, kind, item, note, currency = Wallet.Currency, status = "paid";
        public int cents;
        public long createdAt;
    }

    public interface IOrderBackend
    {
        /// <summary>提交一张订单；返回 false = 下单失败（真支付被拒等）。假后台总是成功。</summary>
        bool Submit(StoreOrder order);
    }

    public class FakeOrderBackend : IOrderBackend
    {
        public bool Submit(StoreOrder order) { order.status = order.kind == "figure" ? "queued" : "paid"; return true; }
    }

    public static class OrderDesk
    {
        const string Key = "wartable.orders";
        public static IOrderBackend Backend = new FakeOrderBackend();
        [System.Serializable] class Book { public List<StoreOrder> orders = new(); }
        static Book book;
        static Book B => book ??= JsonUtility.FromJson<Book>(PlayerPrefs.GetString(Key, "{}")) ?? new Book();
        public static IReadOnlyList<StoreOrder> All => B.orders;

        public static StoreOrder Place(string kind, string item, int cents, string note = "")
        {
            var o = new StoreOrder
            {
                id = "WT" + System.DateTime.UtcNow.ToString("yyMMddHHmmss") + UnityEngine.Random.Range(100, 999),
                kind = kind, item = item, cents = cents, note = note,
                createdAt = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds()
            };
            if (!Backend.Submit(o)) return null;
            B.orders.Add(o);
            PlayerPrefs.SetString(Key, JsonUtility.ToJson(B)); PlayerPrefs.Save();
            return o;
        }

        public static void ResetAll() { book = null; PlayerPrefs.DeleteKey(Key); PlayerPrefs.Save(); }
    }

    /// <summary>现成皮肤：每个玩家兵种 1 套写实（Grim）皮肤，模型放 Resources/Skins/&lt;兵种&gt;。还没放进来的显示「制作中」。</summary>
    public static class SkinCatalog
    {
        public static readonly string[] Troops = { "kd_guard", "kd_footman", "kd_spearman", "kd_halberdier", "kd_swordsman", "kd_hammer", "kd_archer", "kd_crossbow", "kd_knight" };
        static readonly Dictionary<string, (string zh, string en)> names = new()
        {
            ["kd_guard"] = ("铁壁卫", "Ironwall"), ["kd_footman"] = ("黑曜禁卫", "Obsidian Guard"), ["kd_spearman"] = ("灰鬃枪阵", "Greymane Pikes"),
            ["kd_halberdier"] = ("霜刃戟卫", "Frostblade"), ["kd_swordsman"] = ("赤誓剑士", "Crimson Oath"), ["kd_hammer"] = ("碎岩锤卫", "Rockbreaker"),
            ["kd_archer"] = ("鸦羽弓手", "Ravenfeather"), ["kd_crossbow"] = ("铸铁弩手", "Castiron"), ["kd_knight"] = ("黎明骑士", "Dawn Knight"),
        };
        public static string Name(string troop, bool zh) => names.TryGetValue(troop, out var n) ? (zh ? n.zh : n.en) : troop;
        static readonly Dictionary<string, GameObject> cache = new();
        public static GameObject Prefab(string troop)
        {
            if (cache.TryGetValue(troop, out var p)) return p;
            return cache[troop] = Resources.Load<GameObject>("Skins/" + troop);
        }
        public static bool Ready(string troop) => Prefab(troop);
    }

    [Serializable]
    public class CustomSkinOrder
    {
        public string troop, image;
        public float r = 1, g = 1, b = 1;
        /// <summary>预计到货（Unix 秒）。</summary>
        public long readyAt;
        public bool delivered;
        public Color Tint => new(r, g, b, 0.85f);
    }

    /// <summary>定制皮肤后台。目前用 FakeSkinBackend：立刻接单、按图片主色配一套现成皮肤，约 90 秒后「做好」。</summary>
    public interface ISkinBackend
    {
        /// <summary>提交：图片字节 + 兵种，返回填好预计到货时间的订单。</summary>
        CustomSkinOrder Submit(string troop, byte[] image, string imageName);
        /// <summary>订单做好了没有。</summary>
        bool Done(CustomSkinOrder order);
    }

    public class FakeSkinBackend : ISkinBackend
    {
        public float waitSeconds = 90f;
        public CustomSkinOrder Submit(string troop, byte[] image, string imageName)
        {
            var c = DominantColor(image);
            return new CustomSkinOrder { troop = troop, image = imageName, r = c.r, g = c.g, b = c.b, readyAt = Now() + (long)waitSeconds };
        }
        public bool Done(CustomSkinOrder order) => Now() >= order.readyAt;
        public static long Now() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        /// <summary>图片主色：缩到 32×32，去掉很暗 / 很亮 / 发灰的像素，按色相分 12 桶取最多的那桶的平均色。</summary>
        public static Color DominantColor(byte[] image)
        {
            var fallback = new Color(0.55f, 0.16f, 0.14f);
            if (image == null || image.Length == 0) return fallback;
            var tex = new Texture2D(2, 2);
            try
            {
                if (!tex.LoadImage(image)) return fallback;
                var px = tex.GetPixels32();
                int step = Mathf.Max(1, px.Length / 1024);
                var sum = new Vector3[12]; var cnt = new int[12];
                for (int i = 0; i < px.Length; i += step)
                {
                    Color c = px[i];
                    if (c.a < 0.5f) continue;
                    Color.RGBToHSV(c, out float h, out float s, out float v);
                    if (s < 0.22f || v < 0.18f || v > 0.97f) continue;
                    int k = Mathf.Min(11, (int)(h * 12));
                    sum[k] += new Vector3(c.r, c.g, c.b); cnt[k]++;
                }
                int best = Array.IndexOf(cnt, cnt.Max());
                if (cnt[best] == 0) return fallback;
                var m = sum[best] / cnt[best];
                return new Color(m.x, m.y, m.z);
            }
            finally { UnityEngine.Object.Destroy(tex); }
        }
    }

    /// <summary>皮肤存档（跨轮保留，PlayerPrefs "wartable.skins"）：买过哪些、每个兵种穿哪套、定制订单。</summary>
    public static class SkinStore
    {
        [Serializable] class Equip { public string troop, kind; }   // kind: "" = 原版 / "ready" = 现成 / "custom" = 专属
        [Serializable] class Save { public List<string> owned = new(); public List<Equip> equipped = new(); public List<CustomSkinOrder> orders = new(); }

        const string Key = "wartable.skins";
        public static ISkinBackend Backend = new FakeSkinBackend();
        static Save data;
        static Save D
        {
            get
            {
                if (data != null) return data;
                try { data = JsonUtility.FromJson<Save>(PlayerPrefs.GetString(Key, "")); } catch { data = null; }
                data ??= new Save(); data.owned ??= new(); data.equipped ??= new(); data.orders ??= new();
                return data;
            }
        }
        static void Persist() { PlayerPrefs.SetString(Key, JsonUtility.ToJson(D)); PlayerPrefs.Save(); }

        public static bool Owned(string troop) => D.owned.Contains(troop);
        public static string Equipped(string troop) => D.equipped.FirstOrDefault(e => e.troop == troop)?.kind ?? "";
        public static CustomSkinOrder Order(string troop) => D.orders.LastOrDefault(o => o.troop == troop);
        public static bool Pending(string troop) { var o = Order(troop); return o != null && !o.delivered; }
        public static bool HasCustom(string troop) { var o = Order(troop); return o != null && o.delivered; }

        public static bool Buy(string troop)
        {
            if (Owned(troop) || !SkinCatalog.Ready(troop)) return false;
            if (!Wallet.Pay("skin", troop, Wallet.SkinPrice)) return false;
            D.owned.Add(troop); SetEquip(troop, "ready"); return true;
        }

        public static void SetEquip(string troop, string kind)
        {
            D.equipped.RemoveAll(e => e.troop == troop);
            if (!string.IsNullOrEmpty(kind)) D.equipped.Add(new Equip { troop = troop, kind = kind });
            Persist();
        }

        /// <summary>原版 → 现成 → 专属 → 原版 依次切换（没有的跳过）。</summary>
        public static string Cycle(string troop)
        {
            var kinds = new List<string> { "" };
            if (Owned(troop)) kinds.Add("ready");
            if (HasCustom(troop)) kinds.Add("custom");
            int i = kinds.IndexOf(Equipped(troop));
            string next = kinds[(i + 1) % kinds.Count];
            SetEquip(troop, next); return next;
        }

        public static CustomSkinOrder SubmitCustom(string troop, byte[] image, string imageName)
        {
            if (!Wallet.Pay("custom_skin", troop, Wallet.CustomSkinPrice)) return null;
            var o = Backend.Submit(troop, image, imageName);
            D.orders.RemoveAll(x => x.troop == troop);
            D.orders.Add(o); Persist();
            Debug.Log($"[Store] 定制皮肤下单 {troop} 图 {imageName} 主色 {o.Tint} 预计 {o.readyAt - FakeSkinBackend.Now()} 秒后到");
            return o;
        }

        /// <summary>检查订单，做好的就到货并穿上。返回这次刚到货的兵种。</summary>
        public static List<string> Deliver()
        {
            var got = new List<string>();
            foreach (var o in D.orders)
                if (!o.delivered && Backend.Done(o)) { o.delivered = true; got.Add(o.troop); }
            if (got.Count == 0) return got;
            foreach (var t in got) { D.equipped.RemoveAll(e => e.troop == t); D.equipped.Add(new Equip { troop = t, kind = "custom" }); }
            Persist();
            return got;
        }

        public static int SecondsLeft(string troop)
        {
            var o = Order(troop); return o == null || o.delivered ? 0 : (int)Math.Max(0, o.readyAt - FakeSkinBackend.Now());
        }

        /// <summary>战斗里这个兵种用什么：替换模型（没有 = null）和布料染色（没有 = null）。</summary>
        public static (GameObject prefab, Color? tint) Look(string troop)
        {
            switch (Equipped(troop))
            {
                case "ready": return (SkinCatalog.Prefab(troop), null);
                case "custom": var o = Order(troop); return (SkinCatalog.Prefab(troop), o?.Tint);
                default: return (null, null);
            }
        }

        /// <summary>测试用：清空皮肤存档。</summary>
        public static void ResetAll() { data = new Save(); Persist(); }

        /// <summary>
        /// 取一张要上传的图片：编辑器里弹文件选择框；设备上取 persistentDataPath/skin_uploads 里最新的一张
        /// （扫码上传页还没开放，先用这个目录放图）；都没有返回 null。
        /// </summary>
        public static (byte[] bytes, string name) PickImage()
        {
#if UNITY_EDITOR
            var path = UnityEditor.EditorUtility.OpenFilePanel("选择定制皮肤参考图", "", "png,jpg,jpeg");
            if (!string.IsNullOrEmpty(path) && File.Exists(path)) return (File.ReadAllBytes(path), Path.GetFileName(path));
            return (null, null);
#else
            var dir = Path.Combine(Application.persistentDataPath, "skin_uploads");
            if (!Directory.Exists(dir)) return (null, null);
            var f = new DirectoryInfo(dir).GetFiles().Where(x => x.Extension is ".png" or ".jpg" or ".jpeg").OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault();
            return f == null ? (null, null) : (File.ReadAllBytes(f.FullName), f.Name);
#endif
        }
    }

    /// <summary>补兵：按上次出战的比例把健康兵补到统率上限（只补人数，不改阶数）。</summary>
    public static class Replenish
    {
        public static int Missing(RunState run) => Mathf.Max(0, run.cap - run.Total(run.roster));

        public static int Apply(RunState run)
        {
            int need = Missing(run);
            if (need <= 0) return 0;
            var basis = run.lastMuster.Where(t => t.n > 0 && run.unlocked.Contains(t.id)).ToList();
            if (basis.Count == 0) basis = CampaignRules.StartRoster.Select(s => new TroopCount(s.id, s.n)).ToList();
            int total = basis.Sum(t => t.n), given = 0;
            foreach (var t in basis)
            {
                int k = Mathf.FloorToInt(need * t.n / (float)total);
                run.Add(run.roster, t.id, k); given += k;
            }
            for (int i = 0; given < need; i = (i + 1) % basis.Count) { run.Add(run.roster, basis[i].id, 1); given++; }
            Debug.Log($"[Store] 补兵 +{given}（统率 {run.cap}）");
            return given;
        }
    }
}
