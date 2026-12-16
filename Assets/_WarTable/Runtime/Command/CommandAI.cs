using System;
using System.Collections.Generic;
using System.IO;
using WarTable.Sim;

namespace WarTable.Command
{
    /// <summary>
    /// 12-15 局域网对战：指挥层（BattleCommand）对 AI 的全部“改状态”调用都经过这里。
    /// 平时直接转给 AI；局域网交战中（<see cref="Capture"/> 不为空）改为编码成指令交给锁步层，
    /// 由两台设备在同一个模拟帧上按同样顺序执行（见 Net/LanSession），保证两边战局一致。
    /// 只读成员原样转发。
    /// </summary>
    public sealed class CommandAI
    {
        public readonly AI Real;
        public CommandAI(AI real) { Real = real; }

        /// <summary>局域网交战时由 LanSession 挂上：收到一条编码好的指令（返回 true = 已接管，不再本地立即执行）。</summary>
        public static Func<byte[], bool> Capture;

        // ── 只读 / 非模拟状态：原样转发
        public Dictionary<string, GroupOrder>[] OrdersMap => Real.OrdersMap;
        public Dictionary<string, Arrangement?>[] ArrangementMap => Real.ArrangementMap;
        public Dictionary<string, double>[] SpacingMap => Real.SpacingMap;
        public Dictionary<string, bool>[] HoldFireMap => Real.HoldFireMap;
        public Dictionary<string, MobaTacticOrder>[] MobaOrderMap => Real.MobaOrderMap;
        public bool AutoMacroTeam0 { get => Real.AutoMacroTeam0; set => Real.AutoMacroTeam0 = value; }
        public UnitStance GetStance(int team, string g) => Real.GetStance(team, g);
        public GroupOrder EffectiveOrder(int team, string g) => Real.EffectiveOrder(team, g);
        public List<Agent> Members(int team, string g) => Real.Members(team, g);

        // ── 改状态的调用：编号固定，两端版本必须一致（LanSession.Version）
        enum Op : byte { ClearMoba = 1, SetMoba, SetOrder, MoveTo, Face, FaceEnemy, SetArrangement, SetSpacing, SetHoldFire, SetStance, Move10 }

        public void ClearMobaOrder(int team, List<string> groups)
        { if (!Rec(Op.ClearMoba, team, groups, null)) Real.ClearMobaOrder(team, groups); }

        public void SetMobaOrder(int team, List<string> groups, MobaOrderKind kind, string targetId, double x, double z)
        { if (!Rec(Op.SetMoba, team, groups, w => { w.Write((int)kind); w.Write(targetId ?? ""); w.Write(x); w.Write(z); })) Real.SetMobaOrder(team, groups, kind, targetId, x, z); }

        public void SetOrder(int team, List<string> groups, string order, double x, double z, double yaw)
        { if (!Rec(Op.SetOrder, team, groups, w => { w.Write(order ?? ""); w.Write(x); w.Write(z); w.Write(yaw); })) Real.SetOrder(team, groups, order, x, z, yaw); }

        public void MoveTo(int team, List<string> groups, double x, double z, double yaw)
        { if (!Rec(Op.MoveTo, team, groups, w => { w.Write(x); w.Write(z); w.Write(yaw); })) Real.MoveTo(team, groups, x, z, yaw); }

        public void Face(int team, List<string> groups, double yaw)
        { if (!Rec(Op.Face, team, groups, w => w.Write(yaw))) Real.Face(team, groups, yaw); }

        public void FaceEnemy(int team, List<string> groups)
        { if (!Rec(Op.FaceEnemy, team, groups, null)) Real.FaceEnemy(team, groups); }

        public void SetArrangement(int team, List<string> groups, Arrangement? kind)
        { if (!Rec(Op.SetArrangement, team, groups, w => w.Write(kind.HasValue ? (int)kind.Value : -1))) Real.SetArrangement(team, groups, kind); }

        public void SetSpacing(int team, List<string> groups, double factor)
        { if (!Rec(Op.SetSpacing, team, groups, w => w.Write(factor))) Real.SetSpacing(team, groups, factor); }

        public void SetHoldFire(int team, List<string> groups, bool hold)
        { if (!Rec(Op.SetHoldFire, team, groups, w => w.Write(hold))) Real.SetHoldFire(team, groups, hold); }

        public void SetStance(int team, List<string> groups, UnitStance stance)
        { if (!Rec(Op.SetStance, team, groups, w => w.Write((int)stance))) Real.SetStance(team, groups, stance); }

        public void Move10(int team, List<string> groups, double paces)
        { if (!Rec(Op.Move10, team, groups, w => w.Write(paces))) Real.Move10(team, groups, paces); }

        bool Rec(Op op, int team, List<string> groups, Action<BinaryWriter> args)
        {
            var cap = Capture;
            if (cap == null) return false;
            using var ms = new MemoryStream(64);
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)op); w.Write((byte)team);
                w.Write((byte)(groups?.Count ?? 0));
                if (groups != null) foreach (var g in groups) w.Write(g);
                args?.Invoke(w);
            }
            return cap(ms.ToArray());
        }

        /// <summary>执行一串编码好的指令（锁步层在约定的模拟帧上调用；两端同序）。onlyTeam ≥ 0 时丢弃别队的指令（防作弊 / 防错位）。</summary>
        public static int Apply(AI ai, byte[] data, int onlyTeam = -1)
        {
            if (data == null || data.Length == 0) return 0;
            int n = 0;
            using var r = new BinaryReader(new MemoryStream(data));
            while (r.BaseStream.Position < r.BaseStream.Length)
            {
                int len = r.ReadUInt16();
                long end = r.BaseStream.Position + len;
                try { if (ApplyOne(ai, r, onlyTeam)) n++; }
                catch (Exception e) { UnityEngine.Debug.LogWarning("[LAN] 指令解析失败 " + e.Message); }
                r.BaseStream.Position = end;
            }
            return n;
        }

        static bool ApplyOne(AI ai, BinaryReader r, int onlyTeam)
        {
            var op = (Op)r.ReadByte(); int team = r.ReadByte();
            int gn = r.ReadByte(); var groups = new List<string>(gn);
            for (int i = 0; i < gn; i++) groups.Add(r.ReadString());
            if (team > 1 || (onlyTeam >= 0 && team != onlyTeam)) return false;
            switch (op)
            {
                case Op.ClearMoba: ai.ClearMobaOrder(team, groups); break;
                case Op.SetMoba: { int k = r.ReadInt32(); string id = r.ReadString(); double x = r.ReadDouble(), z = r.ReadDouble(); ai.SetMobaOrder(team, groups, (MobaOrderKind)k, id, x, z); break; }
                case Op.SetOrder: { string o = r.ReadString(); double x = r.ReadDouble(), z = r.ReadDouble(), y = r.ReadDouble(); ai.SetOrder(team, groups, o, x, z, y); break; }
                case Op.MoveTo: { double x = r.ReadDouble(), z = r.ReadDouble(), y = r.ReadDouble(); ai.MoveTo(team, groups, x, z, y); break; }
                case Op.Face: ai.Face(team, groups, r.ReadDouble()); break;
                case Op.FaceEnemy: ai.FaceEnemy(team, groups); break;
                case Op.SetArrangement: { int k = r.ReadInt32(); ai.SetArrangement(team, groups, k < 0 ? (Arrangement?)null : (Arrangement)k); break; }
                case Op.SetSpacing: ai.SetSpacing(team, groups, r.ReadDouble()); break;
                case Op.SetHoldFire: ai.SetHoldFire(team, groups, r.ReadBoolean()); break;
                case Op.SetStance: ai.SetStance(team, groups, (UnitStance)r.ReadInt32()); break;
                case Op.Move10: ai.Move10(team, groups, r.ReadDouble()); break;
                default: return false;
            }
            return true;
        }

        /// <summary>把一条指令装进一串（2 字节长度前缀），供锁步层打包。</summary>
        public static void Append(MemoryStream batch, byte[] cmd)
        {
            batch.WriteByte((byte)(cmd.Length & 0xff)); batch.WriteByte((byte)(cmd.Length >> 8));
            batch.Write(cmd, 0, cmd.Length);
        }
    }
}
