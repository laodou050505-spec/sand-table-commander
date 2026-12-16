using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace WarTable.Game
{
    /// <summary>棋子的职业（12-08《玩法改版方案 v2》3.3：伤害只看职业，皮肤 / 外观不改数值）。陈列架一列一个职业。</summary>
    public enum PieceRole { Shield, Spear, Ranged, Cavalry, Heavy, Support }

    /// <summary>棋子怎么来的：初始自带 / 在锻造台生成 / 实体手办订单导入。</summary>
    public enum PieceSource { None, Starter, Forged, Order }

    /// <summary>
    /// 棋子库目录（12-15 用户：封面原“风格”换成“棋子库”，枝干玩法 = 玩家定制棋子）。
    /// 12-15 用户：“先把棋子全部换成 40K 机甲” → 目录只放试产的 12 个动力甲棋子（Tools/stylized_pipeline/piece_roster.json）：
    /// 虚空军团 vd_* 6 个初始自带，银誓骑团 ag_* 6 个先锁着，演示“生成新棋子 / 导入实体订单”时按顺序解锁。
    /// troop = 借装备 / 待机动作 / 坐骑的现有兵种（用它的深空版武器，DemoFigures.BuildPiece）。
    /// </summary>
    public static class PieceCatalog
    {
        public struct Def
        {
            public string id, troop; public PieceRole role; public bool starter;
            public Def(string id, PieceRole role, bool starter, string troop = null) { this.id = id; this.role = role; this.starter = starter; this.troop = troop ?? id; }
        }

        public static readonly Def[] All =
        {
            new("vd_shield", PieceRole.Shield, true, "kd_guard"),
            new("vd_spear", PieceRole.Spear, true, "kd_halberdier"),
            new("vd_archer", PieceRole.Ranged, true, "kd_crossbow"),
            new("vd_rider", PieceRole.Cavalry, true, "kd_knight"),
            new("vd_heavy", PieceRole.Heavy, true, "kd_hammer"),
            new("vd_banner", PieceRole.Support, true, "cl_skirmisher"),
            new("ag_shield", PieceRole.Shield, false, "kd_footman"),
            new("ag_spear", PieceRole.Spear, false, "kd_spearman"),
            new("ag_archer", PieceRole.Ranged, false, "kd_archer"),
            new("ag_rider", PieceRole.Cavalry, false, "kd_knight"),
            new("ag_heavy", PieceRole.Heavy, false, "kd_swordsman"),
            new("ag_banner", PieceRole.Support, false, "cl_warrior"),
        };

        public static readonly PieceRole[] Roles = { PieceRole.Shield, PieceRole.Spear, PieceRole.Ranged, PieceRole.Cavalry, PieceRole.Heavy, PieceRole.Support };
        public static string RoleKey(PieceRole r) => r.ToString().ToLowerInvariant();
        public static Def Get(string id) { foreach (var d in All) if (d.id == id) return d; return default; }
    }

    /// <summary>
    /// 棋子库存档（persistentDataPath/pieces.json）：解锁了哪些、各自从哪来、下过哪些实体手办订单。
    /// 订单是演示版：下单即生成单号，状态按下单后经过的时间推进（已下单 → 打印中 → 已发货），以后接真实订单系统只换这里。
    /// </summary>
    public static class PieceStore
    {
        [System.Serializable] public class Order { public string no, piece; public long at; }
        [System.Serializable] class Save { public List<string> ids = new(); public List<string> src = new(); public List<Order> orders = new(); }

        /// <summary>演示：下单后多少秒进入“打印中”、多少秒“已发货”。</summary>
        public const float PrintAfter = 8f, ShipAfter = 40f;

        static Save data;
        static string PathFile => Path.Combine(Application.persistentDataPath, "pieces.json");

        static Save D
        {
            get
            {
                if (data != null) return data;
                try { if (File.Exists(PathFile)) data = JsonUtility.FromJson<Save>(File.ReadAllText(PathFile)); } catch { data = null; }
                data ??= new Save();
                foreach (var d in PieceCatalog.All) if (d.starter && data.ids.IndexOf(d.id) < 0) { data.ids.Add(d.id); data.src.Add(nameof(PieceSource.Starter)); }
                return data;
            }
        }

        static void Write() { try { File.WriteAllText(PathFile, JsonUtility.ToJson(D)); } catch (System.Exception e) { Debug.LogWarning("[Pieces] 存档写入失败 " + e.Message); } }

        public static bool Owned(string id) => D.ids.IndexOf(id) >= 0;
        public static PieceSource Source(string id)
        {
            int i = D.ids.IndexOf(id);
            return i < 0 || i >= D.src.Count ? PieceSource.None : System.Enum.TryParse(D.src[i], out PieceSource s) ? s : PieceSource.Starter;
        }
        public static int OwnedCount { get { int n = 0; foreach (var d in PieceCatalog.All) if (Owned(d.id)) n++; return n; } }

        public static void Unlock(string id, PieceSource src)
        {
            if (Owned(id)) return;
            D.ids.Add(id); D.src.Add(src.ToString()); Write();
        }

        /// <summary>下一个还没解锁的棋子（演示生成 / 导入订单时用），没有了返回 null。</summary>
        public static string NextLocked() { foreach (var d in PieceCatalog.All) if (!Owned(d.id)) return d.id; return null; }

        public static Order OrderOf(string id) { foreach (var o in D.orders) if (o.piece == id) return o; return null; }

        public static Order PlaceOrder(string id)
        {
            var o = OrderOf(id);
            if (o != null) return o;
            var now = System.DateTimeOffset.UtcNow;
            o = new Order { piece = id, at = now.ToUnixTimeSeconds(), no = $"TC{now.ToLocalTime():MMdd}{Random.Range(1000, 9999)}" };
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

        /// <summary>测试 / 演示复位：回到只有初始棋子、没有订单。</summary>
        public static void ResetDemo() { data = null; try { if (File.Exists(PathFile)) File.Delete(PathFile); } catch { } _ = D; Write(); }
    }
}
