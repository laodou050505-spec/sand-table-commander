using System.Collections.Generic;
using System.IO;
using UnityEngine;
using WarTable.Campaign;

namespace WarTable.Game
{
    /// <summary>棋子的职业（12-08《玩法改版方案 v2》3.3：伤害只看职业，皮肤 / 外观不改数值）。陈列架一列一个职业。</summary>
    public enum PieceRole { Shield, Spear, Ranged, Cavalry, Heavy, Support }

    /// <summary>棋子怎么来的：新玩家自带 / 上传图片定制（Forged）/ 实体手办盒里的卡兑换（Order）。</summary>
    public enum PieceSource { None, Starter, Forged, Order }

    /// <summary>
    /// 棋子库目录（12-15 用户：封面原“风格”换成“棋子库”，枝干玩法 = 玩家定制棋子）。
    /// 12-16 晚用户定：棋子库只放玩家已拥有的棋子；新玩家每职业 1 个（虚空军团 vd_* 6 个）；
    /// 银誓骑团 ag_* = 实体手办，盒里的卡（二维码 + 兑换码）扫码兑换，每个带一个 SKU；
    /// user_sample = 玩家上传图片后台做出来的专属棋子（演示：一张草图 → 翠铠骑士）。
    /// troop = 上场时借哪个现有兵种的属性 / 装备 / 动作。
    /// </summary>
    public static class PieceCatalog
    {
        public struct Def
        {
            public string id, troop, sku; public PieceRole role; public PieceSource origin;
            public Def(string id, PieceRole role, PieceSource origin, string troop, string sku = null)
            { this.id = id; this.role = role; this.origin = origin; this.troop = troop; this.sku = sku; }
        }

        public static readonly Def[] All =
        {
            new("vd_shield", PieceRole.Shield, PieceSource.Starter, "kd_guard"),
            new("vd_spear", PieceRole.Spear, PieceSource.Starter, "kd_halberdier"),
            new("vd_archer", PieceRole.Ranged, PieceSource.Starter, "kd_crossbow"),
            new("vd_rider", PieceRole.Cavalry, PieceSource.Starter, "kd_knight"),
            new("vd_heavy", PieceRole.Heavy, PieceSource.Starter, "kd_hammer"),
            new("vd_banner", PieceRole.Support, PieceSource.Starter, "cl_skirmisher"),
            new("ag_shield", PieceRole.Shield, PieceSource.Order, "kd_footman", "S02A01"),
            new("ag_spear", PieceRole.Spear, PieceSource.Order, "kd_spearman", "S02A02"),
            new("ag_archer", PieceRole.Ranged, PieceSource.Order, "kd_archer", "S02A03"),
            new("ag_rider", PieceRole.Cavalry, PieceSource.Order, "kd_knight", "S02A04"),
            new("ag_heavy", PieceRole.Heavy, PieceSource.Order, "kd_swordsman", "S02A05"),
            new("ag_banner", PieceRole.Support, PieceSource.Order, "cl_warrior", "S02A06"),
            new("user_sample", PieceRole.Shield, PieceSource.Forged, "kd_footman"),
        };

        public static readonly PieceRole[] Roles = { PieceRole.Shield, PieceRole.Spear, PieceRole.Ranged, PieceRole.Cavalry, PieceRole.Heavy, PieceRole.Support };
        public static string RoleKey(PieceRole r) => r.ToString().ToLowerInvariant();
        public static Def Get(string id) { foreach (var d in All) if (d.id == id) return d; return default; }
        public static Def BySku(string sku) { foreach (var d in All) if (d.sku != null && string.Equals(d.sku, sku, System.StringComparison.OrdinalIgnoreCase)) return d; return default; }

        /// <summary>一个职业最多几个棋子 = 陈列架要几级台阶。</summary>
        public static int MaxPerRole
        {
            get
            {
                var n = new int[Roles.Length]; int m = 0;
                foreach (var d in All) { int c = System.Array.IndexOf(Roles, d.role); if (c >= 0) m = Mathf.Max(m, ++n[c]); }
                return m;
            }
        }
    }

    /// <summary>上传图片定制的制作单（存档里）。</summary>
    [System.Serializable]
    public class PieceJob
    {
        public string no, image, piece;
        /// <summary>下单时刻（Unix 秒）。</summary>
        public long at;
        public bool received;
    }

    /// <summary>
    /// 上传图片 → 后台出棋子（导图工作流归另一位同事）。现在用 FakePieceForge：任何图片都回演示结果，按时间推进工序。
    /// 接真后台：实现这个接口，换掉 PieceStore.Forge。
    /// </summary>
    public interface IPieceForge
    {
        /// <summary>提交一张图片，返回制作单（piece = 做出来的是哪个棋子；真后台可以先空着，做好再填）。</summary>
        PieceJob Submit(string imageName, byte[] image);
        /// <summary>0 = 排队中，1 = 建模中，2 = 涂装中，3 = 已完成。</summary>
        int Stage(PieceJob job);
    }

    public class FakePieceForge : IPieceForge
    {
        /// <summary>演示用的工序时间（秒，从下单起算）：排队 → 建模 → 涂装 → 完成。</summary>
        public float modelAt = 4f, paintAt = 10f, doneAt = 16f;
        public string result = "user_sample";

        public PieceJob Submit(string imageName, byte[] image)
        {
            var now = System.DateTimeOffset.UtcNow;
            return new PieceJob { image = imageName, piece = result, at = now.ToUnixTimeSeconds(), no = $"{now.ToLocalTime():MMdd}{Random.Range(1000, 9999)}" };
        }

        public int Stage(PieceJob job)
        {
            double t = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() - job.at;
            return t >= doneAt ? 3 : t >= paintAt ? 2 : t >= modelAt ? 1 : 0;
        }
    }

    /// <summary>
    /// 棋子库存档（persistentDataPath/pieces.json）：拥有哪些（按入手顺序）、各自从哪来、实体手办订单、制作单、兑换过的卡。
    /// 实体手办订单同时记到同事的统一下单入口 OrderDesk（kind = "figure"），状态在这里按时间演示（已下单 → 打印中 → 已发货）。
    /// </summary>
    public static class PieceStore
    {
        [System.Serializable] public class Order { public string no, piece, desk; public long at; }
        [System.Serializable] class Save
        {
            public List<string> ids = new(); public List<string> src = new(); public List<Order> orders = new();
            public List<PieceJob> jobs = new(); public List<string> redeemed = new();
        }

        /// <summary>演示：下单后多少秒进入“打印中”、多少秒“已发货”。</summary>
        public const float PrintAfter = 8f, ShipAfter = 40f;
        /// <summary>实体手办价格还没定，订单先按 0 记（OrderDesk 的 note 里写明）。</summary>
        public const int FigureCents = 0;

        public static IPieceForge Forge = new FakePieceForge();

        static Save data;
        static string PathFile => Path.Combine(Application.persistentDataPath, "pieces.json");

        static Save D
        {
            get
            {
                if (data != null) return data;
                try { if (File.Exists(PathFile)) data = JsonUtility.FromJson<Save>(File.ReadAllText(PathFile)); } catch { data = null; }
                data ??= new Save();
                data.ids ??= new(); data.src ??= new(); data.orders ??= new(); data.jobs ??= new(); data.redeemed ??= new();
                // 目录里已经没有的（旧版的王国 / 氏族兵种）去掉；自带的 6 个按目录顺序排在最前
                for (int i = data.ids.Count - 1; i >= 0; i--)
                    if (string.IsNullOrEmpty(PieceCatalog.Get(data.ids[i]).id)) { data.ids.RemoveAt(i); if (i < data.src.Count) data.src.RemoveAt(i); }
                while (data.src.Count < data.ids.Count) data.src.Add(nameof(PieceSource.Starter));
                int k = 0;
                foreach (var d in PieceCatalog.All)
                    if (d.origin == PieceSource.Starter && data.ids.IndexOf(d.id) < 0) { data.ids.Insert(k, d.id); data.src.Insert(k, nameof(PieceSource.Starter)); k++; }
                return data;
            }
        }

        static void Write() { try { File.WriteAllText(PathFile, JsonUtility.ToJson(D)); } catch (System.Exception e) { Debug.LogWarning("[Pieces] 存档写入失败 " + e.Message); } }

        public static bool Owned(string id) => D.ids.IndexOf(id) >= 0;
        /// <summary>入手顺序（陈列架按这个从前往后排）；没有返回 -1。</summary>
        public static int OwnedIndex(string id) => D.ids.IndexOf(id);
        public static PieceSource Source(string id)
        {
            int i = D.ids.IndexOf(id);
            return i < 0 || i >= D.src.Count ? PieceSource.None : System.Enum.TryParse(D.src[i], out PieceSource s) ? s : PieceSource.Starter;
        }

        public static void Unlock(string id, PieceSource src)
        {
            if (Owned(id)) return;
            D.ids.Add(id); D.src.Add(src.ToString()); Write();
        }

        // ---------------------------------------------------------------- 实体手办订单

        public static Order OrderOf(string id) { foreach (var o in D.orders) if (o.piece == id) return o; return null; }

        public static Order PlaceOrder(string id)
        {
            var o = OrderOf(id);
            if (o != null) return o;
            var now = System.DateTimeOffset.UtcNow;
            var desk = OrderDesk.Place("figure", id, FigureCents, "棋子库实体手办（演示，价格未定）");
            o = new Order { piece = id, at = now.ToUnixTimeSeconds(), no = $"TC{now.ToLocalTime():MMdd}{Random.Range(1000, 9999)}", desk = desk != null ? desk.id : "" };
            D.orders.Add(o); Write();
            return o;
        }

        /// <summary>0 = 已下单，1 = 打印中，2 = 已发货。</summary>
        public static int Stage(Order o)
        {
            if (o == null) return -1;
            double t = System.DateTimeOffset.UtcNow.ToUnixTimeSeconds() - o.at;
            return t >= ShipAfter ? 2 : t >= PrintAfter ? 1 : 0;
        }

        // ---------------------------------------------------------------- 上传图片定制

        /// <summary>还没收货的那张制作单（同一时间只做一张）。</summary>
        public static PieceJob OpenJob { get { foreach (var j in D.jobs) if (!j.received) return j; return null; } }

        public static PieceJob SubmitJob(string imageName, byte[] image)
        {
            var j = OpenJob;
            if (j != null) return j;
            j = Forge.Submit(imageName, image);
            if (j == null) return null;
            D.jobs.Add(j); Write();
            return j;
        }

        public static int JobStage(PieceJob j) => j == null ? -1 : Forge.Stage(j);

        /// <summary>收货：棋子入库，制作单关掉。</summary>
        public static string Receive(PieceJob j)
        {
            if (j == null || j.received || JobStage(j) < 3) return null;
            j.received = true;
            if (!string.IsNullOrEmpty(j.piece)) { if (!Owned(j.piece)) { D.ids.Add(j.piece); D.src.Add(nameof(PieceSource.Forged)); } }
            Write();
            return j.piece;
        }

        /// <summary>这张图片定制的棋子是不是已经做过了（演示后台只有一个结果）。</summary>
        public static bool ForgeExhausted => OpenJob == null && Forge is FakePieceForge f && Owned(f.result);

        // ---------------------------------------------------------------- 手办卡兑换（盒里的卡：二维码 c.tripo.ai/r/{SKU}-{UUID}-{HMAC4}）

        public enum RedeemResult { Ok, Invalid, Used, Unknown }

        /// <summary>演示签名：SKU + UUID 的哈希取 4 位十六进制。真系统由服务器用密钥算 HMAC，客户端只上报、不自己验。</summary>
        public static string Sign(string sku, string uid)
        {
            uint h = 2166136261u;
            foreach (char ch in "tc-demo|" + sku.ToUpperInvariant() + "|" + uid.ToUpperInvariant()) { h ^= ch; h *= 16777619u; }
            return (h & 0xFFFF).ToString("X4");
        }

        /// <summary>兑换一张卡：格式 / 签名不对 = Invalid，一卡一次（同一 UUID 第二次）= Used，SKU 不在目录 = Unknown。</summary>
        public static RedeemResult Redeem(string payload, out string pieceId)
        {
            pieceId = null;
            var qr = QrSummonController.ParseQrPayload(payload);
            if (!qr.valid || qr.signature != Sign(qr.skuId, qr.tokenUid)) return RedeemResult.Invalid;
            if (D.redeemed.IndexOf(qr.tokenUid) >= 0) return RedeemResult.Used;
            var d = PieceCatalog.BySku(qr.skuId);
            if (string.IsNullOrEmpty(d.id)) return RedeemResult.Unknown;
            pieceId = d.id;
            D.redeemed.Add(qr.tokenUid);
            if (!Owned(d.id)) { D.ids.Add(d.id); D.src.Add(nameof(PieceSource.Order)); }
            Write();
            return RedeemResult.Ok;
        }

        static string lastCard;
        /// <summary>
        /// 演示：模拟玩家手里那张卡。按目录顺序给下一个还没有的手办；全有了就拿最后兑换过的那张再扫一次（演示“一卡一次”）。
        /// uid 只用数字，方便印在纸条上。
        /// </summary>
        public static string DemoCard()
        {
            foreach (var d in PieceCatalog.All)
                if (d.origin == PieceSource.Order && !Owned(d.id))
                {
                    string uid = Random.Range(10000000, 99999999).ToString();
                    return lastCard = $"https://c.tripo.ai/r/{d.sku}-{uid}-{Sign(d.sku, uid)}";
                }
            if (lastCard == null && D.redeemed.Count > 0)
            {
                string uid = D.redeemed[D.redeemed.Count - 1];
                foreach (var d in PieceCatalog.All) if (d.origin == PieceSource.Order) lastCard = $"https://c.tripo.ai/r/{d.sku}-{uid}-{Sign(d.sku, uid)}";
            }
            return lastCard ?? "https://c.tripo.ai/r/S02A01-00000000-0000";
        }

        /// <summary>卡上的兑换码（UUID 那 8 位，印在纸条上用）。</summary>
        public static string CardDigits(string payload)
        {
            var qr = QrSummonController.ParseQrPayload(payload);
            return qr.valid && qr.tokenUid.Length == 8 ? qr.tokenUid.Substring(0, 4) + "-" + qr.tokenUid.Substring(4) : "----";
        }

        /// <summary>测试 / 演示复位：回到新玩家（只有 6 个自带棋子），清掉订单、制作单、兑换记录。</summary>
        public static void ResetDemo() { data = null; lastCard = null; try { if (File.Exists(PathFile)) File.Delete(PathFile); } catch { } _ = D; Write(); }
    }
}
