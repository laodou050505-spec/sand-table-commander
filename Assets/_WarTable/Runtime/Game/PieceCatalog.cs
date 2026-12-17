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

    /// <summary>品质（12-17 暂定四档）。重复的同款以后换“同品级随机一个”就按这个分组。</summary>
    public enum PieceQuality { Common, Fine, Rare, Legendary }

    /// <summary>
    /// 棋子库目录（12-15 用户：封面原“风格”换成“棋子库”，枝干玩法 = 玩家定制棋子）。
    /// 12-17 用户反馈：以后会有成千上万个棋子 → 目录是数据（Resources/Pieces/catalog.json），按 id / SKU 建索引，不再写死在代码里；
    /// 模型和目录分开：asset = 模型名（Resources/Pieces/sculpts/&lt;asset&gt;，货架用 &lt;asset&gt;_lo），由 PieceAssets 按需加载。
    /// troop = 上场时借哪个现有兵种的属性 / 装备。
    /// </summary>
    public static class PieceCatalog
    {
        public struct Def
        {
            public string id, troop, sku, faction, asset, label;
            /// <summary>名字和名字首字母（中文取拼音首字母，大写 A–Z）：“首字母”索引卡（头显里不打字的搜索）按它找。</summary>
            public string nameZh, nameEn, iniZh, iniEn;
            public PieceRole role; public PieceSource origin; public PieceQuality quality;
            /// <summary>压测用的假棋子（PieceCatalog.Synthesize），不进存档。</summary>
            public bool synthetic;
            public bool Valid => !string.IsNullOrEmpty(id);
        }

        [System.Serializable] class Row { public string id, faction, role, quality, origin, troop, sku, asset, label, name_zh, name_en, ini_zh, ini_en; }
        [System.Serializable] class CatalogFile { public Row[] pieces; }

        public const string ResPath = "Pieces/catalog";
        static List<Def> all;
        static Dictionary<string, int> byId, bySku;

        static void Ensure()
        {
            if (all != null) return;
            all = new List<Def>(); byId = new Dictionary<string, int>(); bySku = new Dictionary<string, int>(System.StringComparer.OrdinalIgnoreCase);
            var ta = Resources.Load<TextAsset>(ResPath);
            if (!ta) { Debug.LogError("[Pieces] 缺目录 Resources/" + ResPath + ".json"); return; }
            CatalogFile f = null;
            try { f = JsonUtility.FromJson<CatalogFile>(ta.text); } catch (System.Exception e) { Debug.LogError("[Pieces] 目录读不出来 " + e.Message); }
            if (f?.pieces != null)
                foreach (var r in f.pieces)
                {
                    if (string.IsNullOrEmpty(r.id)) continue;
                    var d = new Def
                    {
                        id = r.id, troop = r.troop, faction = r.faction ?? "",
                        sku = string.IsNullOrEmpty(r.sku) ? null : r.sku,
                        asset = string.IsNullOrEmpty(r.asset) ? r.id : r.asset,
                        label = string.IsNullOrEmpty(r.label) ? r.id : r.label,
                        nameZh = r.name_zh ?? "", nameEn = r.name_en ?? "",
                        iniZh = Ini(r.ini_zh, r.name_en), iniEn = Ini(r.ini_en, r.name_en),
                    };
                    System.Enum.TryParse(r.role, out d.role);
                    System.Enum.TryParse(r.quality, out d.quality);
                    if (!System.Enum.TryParse(r.origin, out d.origin)) d.origin = PieceSource.Order;
                    Add(d);
                }
            Resources.UnloadAsset(ta);
        }

        /// <summary>首字母：目录给了就用（取第一个字母、大写）；没给就用英文名的第一个字母；都没有记 #。</summary>
        static string Ini(string given, string en)
        {
            string src = string.IsNullOrEmpty(given) ? en : given;
            if (!string.IsNullOrEmpty(src)) foreach (char ch in src) if (ch >= 'a' && ch <= 'z' || ch >= 'A' && ch <= 'Z') return char.ToUpperInvariant(ch).ToString();
            return "#";
        }

        /// <summary>当前语言下的名字首字母（中文 = 拼音首字母，英文 = 英文名首字母）。</summary>
        public static string Initial(Def d) => Loc.Current == Loc.Lang.Zh ? d.iniZh : d.iniEn;

        static void Add(Def d)
        {
            if (byId.ContainsKey(d.id)) { Debug.LogWarning("[Pieces] 目录里 id 重复 " + d.id); return; }
            byId[d.id] = all.Count;
            if (d.sku != null) bySku[d.sku] = all.Count;
            all.Add(d);
        }

        public static IReadOnlyList<Def> All { get { Ensure(); return all; } }
        public static int Count { get { Ensure(); return all.Count; } }

        public static readonly PieceRole[] Roles = { PieceRole.Shield, PieceRole.Spear, PieceRole.Ranged, PieceRole.Cavalry, PieceRole.Heavy, PieceRole.Support };
        public static string RoleKey(PieceRole r) => r.ToString().ToLowerInvariant();
        public static Def Get(string id) { Ensure(); return id != null && byId.TryGetValue(id, out int i) ? all[i] : default; }
        public static Def BySku(string sku) { Ensure(); return sku != null && bySku.TryGetValue(sku, out int i) ? all[i] : default; }

        // ---------------------------------------------------------------- 压测（12-17：以后几千个棋子，先用现有 13 个模型复制出假数据测翻页 / 加载 / 内存）

        /// <summary>加 n 个假棋子：轮流借真棋子的模型和名字，职业跟着模型走，阵营 / 品质随机。只在内存里，ClearSynthetic 清掉。</summary>
        public static void Synthesize(int n, int seed = 1217)
        {
            Ensure();
            var real = new List<Def>();
            foreach (var d in all) if (!d.synthetic) real.Add(d);
            if (real.Count == 0) return;
            var rng = new System.Random(seed);
            string[] facs = { "vd", "ag", "custom" };
            for (int i = 0; i < n; i++)
            {
                var src = real[i % real.Count];
                Add(new Def
                {
                    id = $"syn_{i:0000}", troop = src.troop, faction = facs[rng.Next(facs.Length)], asset = src.asset, label = src.label,
                    role = src.role, origin = PieceSource.Order, quality = (PieceQuality)rng.Next(4), synthetic = true,
                    iniZh = ((char)('A' + rng.Next(26))).ToString(), iniEn = ((char)('A' + rng.Next(26))).ToString(),
                });
            }
        }

        /// <summary>清掉假棋子（下次用到时重读目录文件）。</summary>
        public static void ClearSynthetic() { all = null; byId = null; bySku = null; }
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
    /// 棋子库存档（persistentDataPath/pieces.json）。
    /// 12-17：一个拥有的棋子一条记录（OwnedPiece）——入手时间、来源、收藏、所在区域（仓库 / 桌面展示 / 备战托盘）、摆放位置朝向、编组，
    /// 以后的自定义展示、备战托盘都往这里记；场景里的模型只是显示用的壳，账本和实物分开。
    /// 同款只留一个：再拿到一样的记进 swaps（12-17 用户：多出来的以后换同品级随机一个，现在先挂起）。
    /// 实体手办订单同时记到同事的统一下单入口 OrderDesk（kind = "figure"），状态在这里按时间演示（已下单 → 打印中 → 已发货）。
    /// </summary>
    public static class PieceStore
    {
        /// <summary>棋子放在哪个区域（12-17 用户反馈 4.2）：仓库（陈列架）/ 展示台（真实桌面上）/ 备战托盘。</summary>
        public static class Zone { public const string Vault = "vault", Desk = "desk", Tray = "tray"; }

        [System.Serializable]
        public class OwnedPiece
        {
            public string id, src, zone = Zone.Vault, group;
            /// <summary>入手时刻（Unix 秒；旧存档迁移过来的是 0，顺序照旧）。</summary>
            public long at;
            public bool fav;
            /// <summary>在所在区域里的摆放：x, y, z, 朝向（度）；空 = 区域自动排。</summary>
            public float[] pose;
            /// <summary>在沙盘边缘搁板上的位置（12-17 反馈 5.1“摆在沙盘边缘”）：边（+1 = 玩家左手 +x 一侧 / -1 = 右手）、沿边 z（沙盘本地米）、朝向（度）；空 = 按托盘格位自动排。</summary>
            public float[] rim;
        }

        /// <summary>重复拿到的同款，等着换同品级的另一个（规则待定）。</summary>
        [System.Serializable] public class Swap { public string id, quality, from; public long at; }
        [System.Serializable] public class Order { public string no, piece, desk; public long at; }

        [System.Serializable]
        class Save
        {
            public int ver = 2;
            public List<OwnedPiece> owned = new();
            /// <summary>旧版（12-17 之前）只记 id + 来源两列，读进来迁移成 owned 后清空。</summary>
            public List<string> ids = new(), src = new();
            public List<Order> orders = new();
            public List<PieceJob> jobs = new();
            public List<string> redeemed = new();
            public List<Swap> swaps = new();
            /// <summary>12-17 第 3 步：陈列架的筛选（阵营 / 品质 / 只看收藏，空 = 全部）、排序（0 入手 / 1 品质 / 2 阵营）、托盘当前编组（1–3）。旧存档没有这几项 = 默认值。</summary>
            public string fFaction = "", fQuality = "", fIni = "";
            public int fIniLang;
            public bool fFav;
            public int sort, trayGroup = 1;
        }

        /// <summary>演示：下单后多少秒进入“打印中”、多少秒“已发货”。</summary>
        public const float PrintAfter = 8f, ShipAfter = 40f;
        /// <summary>实体手办价格还没定，订单先按 0 记（OrderDesk 的 note 里写明）。</summary>
        public const int FigureCents = 0;

        public static IPieceForge Forge = new FakePieceForge();
        /// <summary>压测时不写盘（假棋子不能进玩家存档）。</summary>
        public static bool NoWrite;

        static Save data;
        static readonly Dictionary<string, int> index = new();
        static string PathFile => Path.Combine(Application.persistentDataPath, "pieces.json");

        static Save D
        {
            get
            {
                if (data != null) return data;
                try { if (File.Exists(PathFile)) data = JsonUtility.FromJson<Save>(File.ReadAllText(PathFile)); } catch { data = null; }
                data ??= new Save();
                data.owned ??= new(); data.ids ??= new(); data.src ??= new(); data.orders ??= new(); data.jobs ??= new(); data.redeemed ??= new(); data.swaps ??= new();
                // 旧存档迁移：ids / src 两列 → 一个棋子一条
                for (int i = 0; i < data.ids.Count; i++)
                    data.owned.Add(new OwnedPiece { id = data.ids[i], src = i < data.src.Count ? data.src[i] : nameof(PieceSource.Starter) });
                data.ids.Clear(); data.src.Clear();
                // 目录里已经没有的去掉；同款重复的只留第一个；自带的 6 个按目录顺序排在最前
                var seen = new HashSet<string>();
                data.owned.RemoveAll(o => o == null || !PieceCatalog.Get(o.id).Valid || !seen.Add(o.id));
                int k = 0;
                foreach (var d in PieceCatalog.All)
                    if (d.origin == PieceSource.Starter && !seen.Contains(d.id))
                        data.owned.Insert(k++, new OwnedPiece { id = d.id, src = nameof(PieceSource.Starter) });
                Reindex();
                return data;
            }
        }

        static void Reindex()
        {
            index.Clear();
            for (int i = 0; i < data.owned.Count; i++) index[data.owned[i].id] = i;
        }

        static void Write()
        {
            if (NoWrite) return;
            try { File.WriteAllText(PathFile, JsonUtility.ToJson(D)); } catch (System.Exception e) { Debug.LogWarning("[Pieces] 存档写入失败 " + e.Message); }
        }

        static long Now => System.DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        /// <summary>按入手顺序的全部拥有记录（只读用；改动走下面的方法）。</summary>
        public static IReadOnlyList<OwnedPiece> OwnedList => D.owned;
        public static int OwnedCount => D.owned.Count;
        public static bool Owned(string id) { _ = D; return id != null && index.ContainsKey(id); }
        /// <summary>入手顺序（陈列架按这个从前往后排）；没有返回 -1。</summary>
        public static int OwnedIndex(string id) { _ = D; return id != null && index.TryGetValue(id, out int i) ? i : -1; }
        public static OwnedPiece Record(string id) { int i = OwnedIndex(id); return i < 0 ? null : D.owned[i]; }
        public static PieceSource Source(string id)
        {
            var r = Record(id);
            return r == null ? PieceSource.None : System.Enum.TryParse(r.src, out PieceSource s) ? s : PieceSource.Starter;
        }

        /// <summary>棋子所在区域（没有这个棋子返回 null）。</summary>
        public static string ZoneOf(string id) => Record(id)?.zone ?? null;

        /// <summary>
        /// 把棋子搬到某个区域并记下摆放（12-17 第 2 步：自由拿放 + 布局存档）。
        /// 展示台 pose = { x, z, 朝向° }（相对展示台）；托盘 pose = { 格子号 }；仓库 pose 为空（架子按入手顺序自动排）。
        /// </summary>
        public static void Move(string id, string zone, float[] pose, string group = null)
        {
            var r = Record(id);
            if (r == null) return;
            r.zone = zone; r.pose = pose; r.group = group;
            Write();
        }

        // ---------------------------------------------------------------- 12-17 第 3 步：筛选 / 排序 / 收藏 / 编组（都存档，下次打开原样）

        public static string FilterFaction { get => D.fFaction ?? ""; set { D.fFaction = value ?? ""; Write(); } }
        /// <summary>品质筛选：PieceQuality 的小写名（common / fine / rare / legendary），空 = 全部。</summary>
        public static string FilterQuality { get => D.fQuality ?? ""; set { D.fQuality = value ?? ""; Write(); } }
        public static bool FilterFav { get => D.fFav; set { D.fFav = value; Write(); } }
        /// <summary>名字首字母筛选（A–Z），空 = 全部。和语言一起存：换了语言就当没选（中英文首字母不是一套）。</summary>
        public static string FilterInitial { get => D.fIniLang == (int)Loc.Current ? D.fIni ?? "" : ""; set { D.fIni = value ?? ""; D.fIniLang = (int)Loc.Current; Write(); } }
        public static bool FilterActive => FilterFaction.Length > 0 || FilterQuality.Length > 0 || FilterFav || FilterInitial.Length > 0;
        public static void ClearFilters() { D.fFaction = ""; D.fQuality = ""; D.fFav = false; D.fIni = ""; Write(); }
        /// <summary>每列（职业）里的顺序：0 = 入手先后，1 = 品质高的在前，2 = 按阵营。</summary>
        public static int SortMode { get => Mathf.Clamp(D.sort, 0, 2); set { D.sort = Mathf.Clamp(value, 0, 2); Write(); } }
        /// <summary>备战托盘现在摆的是第几组（1–3）；托盘上的棋子 group = "1" / "2" / "3"（旧存档没有 = "1"）。</summary>
        public static int TrayGroup { get => Mathf.Clamp(D.trayGroup, 1, 3); set { D.trayGroup = Mathf.Clamp(value, 1, 3); Write(); } }
        public static string GroupOf(OwnedPiece r) => string.IsNullOrEmpty(r?.group) ? "1" : r.group;
        /// <summary>记下棋子在沙盘边缘搁板上的位置（side, z, yaw）。</summary>
        public static void SetRim(string id, float side, float z, float yaw) { var r = Record(id); if (r == null) return; r.rim = new[] { side, z, yaw }; Write(); }

        public static bool Fav(string id) => Record(id)?.fav ?? false;
        public static void SetFav(string id, bool on) { var r = Record(id); if (r == null || r.fav == on) return; r.fav = on; Write(); }
        public static string QualityKey(PieceQuality q) => q.ToString().ToLowerInvariant();

        /// <summary>入库。已经有了 = 记一笔“待换同级”，返回 false。</summary>
        public static bool Unlock(string id, PieceSource src)
        {
            if (!PieceCatalog.Get(id).Valid) return false;
            if (Owned(id)) { AddSwap(id, src); Write(); return false; }
            D.owned.Add(new OwnedPiece { id = id, src = src.ToString(), at = Now });
            index[id] = D.owned.Count - 1;
            Write();
            return true;
        }

        static void AddSwap(string id, PieceSource from) =>
            D.swaps.Add(new Swap { id = id, quality = PieceCatalog.Get(id).quality.ToString(), from = from.ToString(), at = Now });

        /// <summary>还没换的重复棋子（12-17：换同品级随机一个的规则待定，先只记账）。</summary>
        public static IReadOnlyList<Swap> PendingSwaps => D.swaps;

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
            double t = Now - o.at;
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

        /// <summary>收货：棋子入库（已有同款就记“待换”），制作单关掉。</summary>
        public static string Receive(PieceJob j)
        {
            if (j == null || j.received || JobStage(j) < 3) return null;
            j.received = true;
            if (!string.IsNullOrEmpty(j.piece)) Unlock(j.piece, PieceSource.Forged);
            Write();
            return j.piece;
        }

        /// <summary>这张图片定制的棋子是不是已经做过了（演示后台只有一个结果）。</summary>
        public static bool ForgeExhausted => OpenJob == null && Forge is FakePieceForge f && Owned(f.result);

        // ---------------------------------------------------------------- 手办卡兑换（盒里的卡：二维码 c.tripo.ai/r/{SKU}-{UUID}-{HMAC4}）

        /// <summary>Duplicate = 卡是好的、也兑换了，但这一款已经有了 → 记“待换同级”。</summary>
        public enum RedeemResult { Ok, Invalid, Used, Unknown, Duplicate }

        /// <summary>演示签名：SKU + UUID 的哈希取 4 位十六进制。真系统由服务器用密钥算 HMAC，客户端只上报、不自己验。</summary>
        public static string Sign(string sku, string uid)
        {
            uint h = 2166136261u;
            foreach (char ch in "tc-demo|" + sku.ToUpperInvariant() + "|" + uid.ToUpperInvariant()) { h ^= ch; h *= 16777619u; }
            return (h & 0xFFFF).ToString("X4");
        }

        /// <summary>兑换一张卡：格式 / 签名不对 = Invalid，一卡一次（同一 UUID 第二次）= Used，SKU 不在目录 = Unknown，已有同款 = Duplicate。</summary>
        public static RedeemResult Redeem(string payload, out string pieceId)
        {
            pieceId = null;
            var qr = QrSummonController.ParseQrPayload(payload);
            if (!qr.valid || qr.signature != Sign(qr.skuId, qr.tokenUid)) return RedeemResult.Invalid;
            if (D.redeemed.IndexOf(qr.tokenUid) >= 0) return RedeemResult.Used;
            var d = PieceCatalog.BySku(qr.skuId);
            if (!d.Valid) return RedeemResult.Unknown;
            pieceId = d.id;
            D.redeemed.Add(qr.tokenUid);
            bool fresh = Unlock(d.id, PieceSource.Order);
            Write();
            return fresh ? RedeemResult.Ok : RedeemResult.Duplicate;
        }

        static string lastCard;
        /// <summary>
        /// 演示：模拟玩家手里那张卡。按目录顺序给下一个还没有的手办；全有了就拿最后兑换过的那张再扫一次（演示“一卡一次”）。
        /// uid 只用数字，方便印在纸条上。
        /// </summary>
        public static string DemoCard()
        {
            foreach (var d in PieceCatalog.All)
                if (d.origin == PieceSource.Order && !d.synthetic && d.sku != null && !Owned(d.id))
                    return lastCard = NewCard(d.sku);
            if (lastCard == null && D.redeemed.Count > 0)
            {
                string uid = D.redeemed[D.redeemed.Count - 1];
                foreach (var d in PieceCatalog.All)
                    if (d.origin == PieceSource.Order && d.sku != null) lastCard = $"https://c.tripo.ai/r/{d.sku}-{uid}-{Sign(d.sku, uid)}";
            }
            return lastCard ?? "https://c.tripo.ai/r/S02A01-00000000-0000";
        }

        /// <summary>演示 / 测试：给某个 SKU 印一张新卡（新 UUID）。</summary>
        public static string NewCard(string sku)
        {
            string uid = Random.Range(10000000, 99999999).ToString();
            return $"https://c.tripo.ai/r/{sku}-{uid}-{Sign(sku, uid)}";
        }

        /// <summary>卡上的兑换码（UUID 那 8 位，印在纸条上用）。</summary>
        public static string CardDigits(string payload)
        {
            var qr = QrSummonController.ParseQrPayload(payload);
            return qr.valid && qr.tokenUid.Length == 8 ? qr.tokenUid.Substring(0, 4) + "-" + qr.tokenUid.Substring(4) : "----";
        }

        /// <summary>测试 / 演示复位：回到新玩家（只有 6 个自带棋子），清掉订单、制作单、兑换记录、待换。</summary>
        public static void ResetDemo()
        {
            data = null; lastCard = null;
            try { if (File.Exists(PathFile)) File.Delete(PathFile); } catch { }
            _ = D; Write();
        }

        /// <summary>压测：目录里的全部（含假棋子）都算拥有；配合 NoWrite 使用，结束后 Reload。</summary>
        public static void DebugOwnAll()
        {
            foreach (var d in PieceCatalog.All)
                if (!Owned(d.id)) { D.owned.Add(new OwnedPiece { id = d.id, src = d.origin.ToString(), at = Now }); index[d.id] = D.owned.Count - 1; }
        }

        /// <summary>丢掉内存里的存档，下次从磁盘重读。</summary>
        public static void Reload() { data = null; index.Clear(); }
    }
}
