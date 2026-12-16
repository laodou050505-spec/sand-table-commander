using System;
using System.Collections.Generic;
using System.IO;
using WarTable.Command;
using WarTable.Sim;

namespace WarTable.Net
{
    /// <summary>
    /// 锁步：两台设备各跑一份同样的模拟（定步长 1/60 s、同一随机种子），只交换玩家指令。
    /// 每 <see cref="TurnTicks"/> 帧为一“回合”；本机这回合下的指令排到 <see cref="DelayTurns"/> 回合之后，
    /// 发给对方并自己留一份；到了那一回合，两边先执行蓝方（0）的、再执行红方（1）的，然后才往下跑。
    /// 对方那一回合的指令还没到就停下来等（局域网一般 &lt; 20 ms，玩家感觉不到）。
    /// 每 <see cref="HashEvery"/> 帧互相核对一次战局指纹，对不上记为“不同步”。
    /// 纯 C#，不碰 Unity 对象，可以在同一进程里开两个自测。
    /// </summary>
    public sealed class Lockstep
    {
        public const int TurnTicks = 3, DelayTurns = 3, HashEvery = 120;
        const int MaxTurnBytes = 900;
        static readonly byte[] Empty = new byte[0];

        public readonly int Me;
        /// <summary>下一个要跑的模拟帧号（从 0 开始）。</summary>
        public long Tick { get; private set; }
        public int Turn => (int)(Tick / TurnTicks);
        readonly Dictionary<int, byte[]>[] turns = { new(), new() };
        readonly Queue<byte[]> outbox = new();
        int sentThrough;
        readonly Dictionary<long, ulong>[] hashes = { new(), new() };
        public int Desyncs { get; private set; }
        public long FirstDesyncTick { get; private set; } = -1;
        public int CommandsRun { get; private set; }
        /// <summary>因为对方回合未到而停下的累计帧数（诊断用）。</summary>
        public int Stalls;

        /// <summary>调试：每跑完一帧回调（本机队伍, 帧号, 战局）。只给编辑器联调查不同步用，平时为空。</summary>
        public static Action<int, long, Battle> Trace;

        /// <summary>发一条网络消息（LanLink.Send 或自测里直接转给另一端）。</summary>
        public Action<byte[]> SendRaw;

        public Lockstep(int me)
        {
            Me = me;
            for (int t = 0; t < DelayTurns; t++) { turns[0][t] = Empty; turns[1][t] = Empty; }
            sentThrough = DelayTurns - 1;
        }

        /// <summary>CommandAI.Capture 挂这里：本机玩家的指令进发件箱。</summary>
        public bool Queue(byte[] cmd) { outbox.Enqueue(cmd); return true; }

        /// <summary>每帧调用：把该发的回合都发出去（发到“当前回合 + 延迟”为止，发件箱里的指令放进最后一个）。</summary>
        public void Flush()
        {
            int target = Turn + DelayTurns;
            while (sentThrough < target)
            {
                int t = ++sentThrough;
                var payload = t == target ? Pack() : Empty;
                turns[Me][t] = payload;
                SendRaw?.Invoke(TurnMsg(t, payload));
            }
        }

        byte[] Pack()
        {
            if (outbox.Count == 0) return Empty;
            using var ms = new MemoryStream();
            while (outbox.Count > 0 && ms.Length + outbox.Peek().Length + 2 <= MaxTurnBytes)
                CommandAI.Append(ms, outbox.Dequeue());
            if (ms.Length == 0 && outbox.Count > 0) outbox.Dequeue();   // 单条就超长：丢掉（正常不会发生）
            return ms.ToArray();
        }

        /// <summary>这一帧能跑吗（回合开头需要两边这一回合的指令都到了）。</summary>
        public bool Ready
        {
            get
            {
                if (Tick % TurnTicks != 0) return true;
                int t = Turn;
                return turns[0].ContainsKey(t) && turns[1].ContainsKey(t);
            }
        }

        /// <summary>跑一帧前调用：回合开头执行两边的指令（蓝先红后）。须先确认 <see cref="Ready"/>。</summary>
        public void BeginTick(AI ai)
        {
            if (Tick % TurnTicks != 0) return;
            int t = Turn;
            for (int team = 0; team <= 1; team++)
            {
                if (turns[team].TryGetValue(t, out var data)) { CommandsRun += CommandAI.Apply(ai, data, team); turns[team].Remove(t); }
            }
        }

        /// <summary>跑完一帧后调用：帧号 +1，到点算指纹发给对方。</summary>
        public void EndTick(Battle b)
        {
            Tick++;
            Trace?.Invoke(Me, Tick, b);
            if (Tick % HashEvery != 0) return;
            ulong h = Fingerprint(b);
            hashes[Me][Tick] = h;
            SendRaw?.Invoke(HashMsg(Tick, h));
            Compare(Tick);
        }

        /// <summary>收到对方的消息（Turn / Hash）。其他类型返回 false，交给 LanSession。</summary>
        public bool OnMessage(byte[] m)
        {
            if (m.Length == 0) return false;
            using var r = new BinaryReader(new MemoryStream(m));
            byte type = r.ReadByte();
            int peer = 1 - Me;
            if (type == LanMsg.Turn)
            {
                int t = r.ReadInt32(); int len = r.ReadInt32();
                turns[peer][t] = len > 0 ? r.ReadBytes(len) : Empty;
                return true;
            }
            if (type == LanMsg.Hash)
            {
                long tick = r.ReadInt64(); ulong h = r.ReadUInt64();
                hashes[peer][tick] = h;
                Compare(tick);
                return true;
            }
            return false;
        }

        void Compare(long tick)
        {
            if (!hashes[0].TryGetValue(tick, out var a) || !hashes[1].TryGetValue(tick, out var b)) return;
            hashes[0].Remove(tick); hashes[1].Remove(tick);
            if (a == b) return;
            Desyncs++;
            if (FirstDesyncTick < 0) FirstDesyncTick = tick;
            UnityEngine.Debug.LogWarning($"[LAN] 战局不同步：第 {tick} 帧指纹 {a:X16} ≠ {b:X16}");
        }

        static byte[] TurnMsg(int t, byte[] payload)
        {
            using var ms = new MemoryStream(payload.Length + 9);
            using (var w = new BinaryWriter(ms)) { w.Write(LanMsg.Turn); w.Write(t); w.Write(payload.Length); w.Write(payload); }
            return ms.ToArray();
        }

        static byte[] HashMsg(long tick, ulong h)
        {
            using var ms = new MemoryStream(17);
            using (var w = new BinaryWriter(ms)) { w.Write(LanMsg.Hash); w.Write(tick); w.Write(h); }
            return ms.ToArray();
        }

        /// <summary>战局指纹：每个兵的编号、位置、朝向、血量、存活（量化后 FNV-1a）+ 模拟时间。</summary>
        public static ulong Fingerprint(Battle b)
        {
            ulong h = 14695981039346656037UL;
            void Mix(long v) { unchecked { for (int i = 0; i < 8; i++) { h ^= (byte)(v >> (i * 8)); h *= 1099511628211UL; } } }
            Mix((long)Math.Round(b.Time * 1000));
            foreach (var a in b.Agents)
            {
                Mix(a.Id);
                Mix((long)Math.Round(a.X * 1e4)); Mix((long)Math.Round(a.Z * 1e4));
                Mix((long)Math.Round(a.Yaw * 1e4)); Mix((long)Math.Round(a.Hp * 1e3));
                Mix(a.Alive ? 1 : 0); Mix(a.Routed ? 1 : 0);
            }
            return h;
        }
    }
}
