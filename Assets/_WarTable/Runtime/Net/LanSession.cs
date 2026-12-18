using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using WarTable.Command;
using WarTable.Sim;

namespace WarTable.Net
{
    /// <summary>
    /// 12-15 局域网 1v1（沙盘对战里用）：找对手 → 连上 → 布阵（各摆各的，互相同步）→ 双方击鼓就位 → 主机发种子 → 锁步交战。
    /// 主机 = 蓝方（team 0，坐 +z 边），客人 = 红方（team 1，坐 −z 边）。
    /// WarGame 只用这里的状态和事件，网络细节都在 LanLink / LanDiscovery / Lockstep。
    /// </summary>
    public sealed class LanSession : MonoBehaviour
    {
        public enum State { Off, Searching, Connecting, Lobby, Fight, Lost }
        public static LanSession I { get; private set; }
        public State Now { get; private set; } = State.Off;
        public bool IsHost { get; private set; }
        public string PeerName { get; private set; } = "";
        public string LastError { get; private set; } = "";
        /// <summary>连着对手（布阵或交战中）。</summary>
        public static bool Linked => I && (I.Now == State.Lobby || I.Now == State.Fight);
        public static bool Fighting => I && I.Now == State.Fight;
        public int LocalTeam => IsHost ? 0 : 1;

        public bool LocalReady { get; private set; }
        public bool PeerReady { get; private set; }

        /// <summary>对手发来了他那一队的布阵（team, blocks）。</summary>
        public event Action<int, List<BlockPlan>> PeerBlocks;
        /// <summary>开战（双方同一种子 + 主机那份完整布阵，两边按同一份开局）。</summary>
        public event Action<int, List<BlockPlan>> Started;
        /// <summary>主机开战时取当前全部布阵（WarGame 提供）。</summary>
        public Func<List<BlockPlan>> AllBlocks;
        /// <summary>连上（进入布阵）/ 断开。</summary>
        public event Action Linked_, Unlinked;

        public Lockstep Ls { get; private set; }
        LanLink link;
        LanDiscovery disc;
        float stateSince;

        /// <summary>发给对手的名字：通用名 + 本次启动随机编号，不带设备名（隐私）。</summary>
        public static string MyName => myName ?? (myName = "Commander-" + new System.Random().Next(100, 1000));
        static string myName;

        void Awake() { I = this; }
        void OnDestroy() { Stop(false); if (I == this) I = null; }

        /// <summary>兵匣上的“联机”印：关 → 开始找；找 / 连 → 取消；已连 → 退出联机。</summary>
        public void Toggle()
        {
            if (Now == State.Off || Now == State.Lost) StartSearch();
            else Stop(true);
        }

        public void StartSearch()
        {
            Stop(false);
            disc = new LanDiscovery(MyName);
            LastError = "";
            Set(State.Searching);
            Debug.Log("[LAN] 开始找对手（后台搜索）");
        }

        /// <summary>调试 / 自测：不找了，直接当主机或连某个地址。</summary>
        public void ConnectDirect(bool host, string ip = "127.0.0.1")
        {
            Stop(false);
            IsHost = host;
            link = host ? LanLink.Host() : LanLink.Join(ip);
            Set(State.Connecting);
        }

        public void Stop(bool notify)
        {
            bool wasLinked = Now == State.Lobby || Now == State.Fight;
            if (link != null && link.Connected) { link.Send(new[] { LanMsg.Bye }); link.Tick(); }
            link?.Dispose(); link = null;
            disc?.Dispose(); disc = null;
            Ls = null; CommandAI.Capture = null;
            LocalReady = PeerReady = false;
            IsHost = false;
            if (Now != State.Off) Set(State.Off);
            if (wasLinked && notify) Unlinked?.Invoke();
        }

        void Set(State s) { Now = s; stateSince = Time.realtimeSinceStartup; }

        void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (Now == State.Searching && disc != null)
            {
                if (disc.Error.Length != 0)
                {
                    LastError = disc.Error;
                    Debug.LogWarning("[LAN] 搜索失败：" + LastError);
                    disc.Dispose(); disc = null;
                    Set(State.Lost);
                    return;
                }
                if (disc.Found.HasValue)
                {
                    var f = disc.Found.Value;
                    IsHost = disc.IAmHost(); PeerName = f.name;
                    // 主机先开门；客人晚 0.4 s 再敲门（对方也几乎同时听到我们，避免主机还没 Listen）
                    if (IsHost) { link = LanLink.Host(); Set(State.Connecting); disc.Dispose(); disc = null; }
                    else if (now - stateSince > 0.4f) { link = LanLink.Join(f.ip); Set(State.Connecting); disc.Dispose(); disc = null; }
                    if (link != null) Debug.Log($"[LAN] 找到对手，开始连接（主机={IsHost}）");
                }
            }
            if (link == null) return;
            link.Tick();
            if (link.Failed)
            {
                LastError = link.Error;
                bool was = Now == State.Lobby || Now == State.Fight;
                link.Dispose(); link = null; CommandAI.Capture = null;
                Set(was ? State.Lost : State.Off);
                if (was) Unlinked?.Invoke();
                else if (!IsHost) StartSearch();   // 没连上：接着找
                return;
            }
            if (Now == State.Connecting && link.Connected)
            {
                Send(w => { w.Write(LanMsg.Hello); w.Write(LanMsg.Version); w.Write(MyName); });
                LocalReady = PeerReady = false;
                Set(State.Lobby);
                Debug.Log($"[LAN] 已连上：我是{(IsHost ? "主机（蓝）" : "客人（红）")}");
                Linked_?.Invoke();
            }
            if (Now == State.Connecting && IsHost && now - stateSince > 20f) { LastError = "对手没有连进来"; StartSearch(); return; }
            while (link != null && link.Inbox.Count > 0) Handle(link.Inbox.Dequeue());
        }

        void Handle(byte[] m)
        {
            if (Ls != null && Ls.OnMessage(m)) return;
            using var r = new BinaryReader(new MemoryStream(m));
            byte type = r.ReadByte();
            switch (type)
            {
                case LanMsg.Hello:
                {
                    int v = r.ReadInt32(); PeerName = r.ReadString();
                    if (v != LanMsg.Version) { LastError = "两台的游戏版本不一样"; Stop(true); }
                    break;
                }
                case LanMsg.Blocks:
                {
                    int team = r.ReadByte(); int n = r.ReadByte();
                    var list = new List<BlockPlan>(n);
                    for (int i = 0; i < n; i++) list.Add(ReadBlock(r, team));
                    if (team == 1 - LocalTeam) PeerBlocks?.Invoke(team, list);
                    break;
                }
                case LanMsg.Ready:
                    PeerReady = r.ReadBoolean();
                    TryStart();
                    break;
                case LanMsg.Start:
                {
                    if (IsHost) break;
                    int seed = r.ReadInt32(); int n = r.ReadByte();
                    var list = new List<BlockPlan>(n);
                    for (int i = 0; i < n; i++) list.Add(ReadBlock(r, r.ReadByte()));
                    Begin(seed, list);
                    break;
                }
                case LanMsg.Bye:
                    LastError = "对手退出了联机";
                    link?.Dispose(); link = null; CommandAI.Capture = null;
                    bool was = Now == State.Lobby || Now == State.Fight;
                    Set(State.Lost);
                    if (was) Unlinked?.Invoke();
                    break;
            }
        }

        public static BlockPlan ReadBlock(BinaryReader r, int team) =>
            new BlockPlan
            {
                Team = team, Troop = r.ReadString(), Count = r.ReadInt32(), X = r.ReadDouble(), Z = r.ReadDouble(), Yaw = r.ReadDouble(),
                Files = r.ReadInt32(), Arrangement = Nul(r.ReadString()),
            };

        static string Nul(string s) => string.IsNullOrEmpty(s) ? null : s;

        public static void WriteBlock(BinaryWriter w, BlockPlan b)
        { w.Write(b.Troop ?? ""); w.Write(b.Count); w.Write(b.X); w.Write(b.Z); w.Write(b.Yaw); w.Write(b.Files); w.Write(b.Arrangement ?? ""); }

        void Send(Action<BinaryWriter> body)
        {
            if (link == null) return;
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms)) body(w);
            link.Send(ms.ToArray());
        }

        /// <summary>把我这一队的布阵发给对手（布阵期有变化就发）。</summary>
        public void SendBlocks(List<BlockPlan> all)
        {
            int me = LocalTeam;
            var mine = all.FindAll(b => b.Team == me);
            Send(w =>
            {
                w.Write(LanMsg.Blocks); w.Write((byte)me); w.Write((byte)mine.Count);
                foreach (var b in mine) WriteBlock(w, b);
            });
        }

        /// <summary>击鼓 = 就位 / 取消就位。两边都就位后主机发种子开战。</summary>
        public void SetReady(bool on)
        {
            if (Now != State.Lobby) return;
            LocalReady = on;
            Send(w => { w.Write(LanMsg.Ready); w.Write(on); });
            TryStart();
        }

        void TryStart()
        {
            if (!IsHost || Now != State.Lobby || !LocalReady || !PeerReady) return;
            int seed = UnityEngine.Random.Range(1, 1 << 20);
            var all = AllBlocks != null ? new List<BlockPlan>(AllBlocks()) : new List<BlockPlan>();
            Send(w =>
            {
                w.Write(LanMsg.Start); w.Write(seed); w.Write((byte)all.Count);
                foreach (var b in all) { w.Write((byte)b.Team); WriteBlock(w, b); }
            });
            Begin(seed, all);
        }

        void Begin(int seed, List<BlockPlan> blocks)
        {
            Ls = new Lockstep(LocalTeam) { SendRaw = msg => link?.Send(msg) };
            CommandAI.Capture = Ls.Queue;   // 开战回调里的指令也要走锁步
            Set(State.Fight);
            Debug.Log($"[LAN] 开战 种子 {seed}");
            Started?.Invoke(seed, blocks);
        }

        /// <summary>交战结束 / 回到布阵：停锁步，留着连接可以再来一局。</summary>
        public void EndFight()
        {
            Ls = null; CommandAI.Capture = null;
            LocalReady = PeerReady = false;
            if (Now == State.Fight) Set(State.Lobby);
        }

        /// <summary>HUD 顶部的联机状态。</summary>
        public string Status(bool zh)
        {
            switch (Now)
            {
                case State.Searching: return zh ? "正在搜索对手，请另一台头显连接同一 Wi-Fi 并点「联机 1v1」" : "Searching… On the other headset, join the same Wi-Fi and select LAN 1v1.";
                case State.Connecting: return zh ? $"联机：正在连接 {PeerName}…" : $"LAN: connecting to {PeerName}…";
                case State.Lobby:
                    return zh ? $"联机 · 你是{(IsHost ? "蓝方" : "红方")} · 对手 {PeerName}{(PeerReady ? "（已就位）" : "")} · 摆好后击鼓就位{(LocalReady ? " · 等对手…" : "")}"
                              : $"LAN · You are {(IsHost ? "BLUE" : "RED")} · vs {PeerName}{(PeerReady ? " (ready)" : "")} · Drum when ready{(LocalReady ? " · waiting…" : "")}";
                case State.Fight:
                    return Ls != null && Ls.Desyncs > 0 ? (zh ? "联机对战 · ⚠ 两边战局出现偏差" : "LAN battle · ⚠ desync detected") : null;
                case State.Lost: return zh ? $"联机已断开：{LastError}（捏「联机」印重新找）" : $"LAN lost: {LastError} (tap LINK to search again)";
            }
            return null;
        }
    }
}
