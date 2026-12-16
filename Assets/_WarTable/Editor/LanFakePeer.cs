using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using WarTable.Net;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 12-15 局域网联调用的“假对手”（只在编辑器里）：自己当主机开门，Play 里的游戏用 LanSession.ConnectDirect(false) 连进来当红方。
    /// 照 LanSession 的协议：打招呼 → 发蓝方布阵 → 等对方击鼓就位 → 回就位 + 发开战（种子 + 完整布阵）→
    /// 照 WarGame.Begin 的沙盘对战开局建一份自己的战局，用锁步跟游戏对跑，并互相核对指纹。
    /// 蓝方不下指令（AI 指挥官默认行为），可用 <see cref="Order"/> 远程下一条全军令。
    /// </summary>
    public static class LanFakePeer
    {
        static LanLink link;
        static Lockstep ls;
        static Battle b;
        static AI ai;
        static List<BlockPlan> mine, theirs = new();
        static bool hello, started, asClient;
        static double last;
        static float acc;
        static readonly StringBuilder log = new();
        public static int Seed = 31337;

        public static string StartHost(ushort port = LanLink.GamePort)
        {
            Stop();
            log.Clear();
            asClient = false;
            mine = new List<BlockPlan>
            {
                new BlockPlan { Team = 0, Troop = "kd_footman", Count = 6, X = -10, Z = 26, Yaw = 0 },
                new BlockPlan { Team = 0, Troop = "kd_archer", Count = 6, X = 12, Z = 32, Yaw = 0 },
                new BlockPlan { Team = 0, Troop = "kd_knight", Count = 4, X = 30, Z = 22, Yaw = 0 },
            };
            link = LanLink.Host(port);
            last = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
            return "fake host listening on " + port;
        }

        /// <summary>反过来：游戏当主机（LanSession.ConnectDirect(true)），假对手当红方客人连进去。游戏击鼓后假对手回就位，等主机发开战。</summary>
        public static string StartClient(string ip = "127.0.0.1", ushort port = LanLink.GamePort)
        {
            Stop();
            log.Clear();
            asClient = true;
            mine = new List<BlockPlan>
            {
                new BlockPlan { Team = 1, Troop = "cl_warrior", Count = 6, X = 6, Z = -26, Yaw = Math.PI },
                new BlockPlan { Team = 1, Troop = "cl_wolfarcher", Count = 6, X = -12, Z = -32, Yaw = Math.PI },
                new BlockPlan { Team = 1, Troop = "cl_crusher", Count = 4, X = -30, Z = -22, Yaw = Math.PI },
            };
            link = LanLink.Join(ip, port);
            last = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
            return "fake client joining " + ip + ":" + port;
        }

        public static void Stop()
        {
            EditorApplication.update -= Tick;
            if (link != null && link.Connected) { link.Send(new[] { LanMsg.Bye }); link.Tick(); }
            link?.Dispose(); link = null; ls = null; b = null; ai = null;
            hello = started = false; theirs = new List<BlockPlan>();
        }

        static void Send(Action<BinaryWriter> body)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms)) body(w);
            link.Send(ms.ToArray());
        }

        static void Note(string s) { log.AppendLine(s); UnityEngine.Debug.Log("[LAN-FAKE] " + s); }

        static void Tick()
        {
            if (link == null) return;
            double now = EditorApplication.timeSinceStartup;
            float dt = (float)Math.Min(0.25, now - last); last = now;
            link.Tick();
            if (link.Failed) { Note("link failed: " + link.Error); Stop(); return; }
            if (link.Connected && !hello)
            {
                hello = true;
                int team = asClient ? 1 : 0;
                Send(w => { w.Write(LanMsg.Hello); w.Write(LanMsg.Version); w.Write(asClient ? "FakeClient" : "FakeHost"); });
                Send(w => { w.Write(LanMsg.Blocks); w.Write((byte)team); w.Write((byte)mine.Count); foreach (var x in mine) LanSession.WriteBlock(w, x); });
                Note($"connected, sent hello + {mine.Count} blocks of team {team}");
            }
            while (link != null && link.Inbox.Count > 0)
            {
                var m = link.Inbox.Dequeue();
                if (ls != null && ls.OnMessage(m)) continue;
                using var r = new BinaryReader(new MemoryStream(m));
                byte type = r.ReadByte();
                if (type == LanMsg.Hello) { int v = r.ReadInt32(); Note($"peer hello v{v} {r.ReadString()}"); }
                else if (type == LanMsg.Blocks)
                {
                    int team = r.ReadByte(), n = r.ReadByte();
                    theirs = new List<BlockPlan>();
                    for (int i = 0; i < n; i++) theirs.Add(LanSession.ReadBlock(r, team));
                    Note($"peer blocks team {team} x{n}");
                }
                else if (type == LanMsg.Ready)
                {
                    bool on = r.ReadBoolean();
                    Note("peer ready " + on);
                    if (on && !started)
                    {
                        if (!asClient) Begin();
                        else { Send(w => { w.Write(LanMsg.Ready); w.Write(true); }); Note("sent ready, waiting for START"); }
                    }
                }
                else if (type == LanMsg.Start && asClient && !started)
                {
                    int seed = r.ReadInt32(), n = r.ReadByte();
                    var all = new List<BlockPlan>(n);
                    for (int i = 0; i < n; i++) all.Add(LanSession.ReadBlock(r, r.ReadByte()));
                    Build(seed, all, 1);
                }
                else if (type == LanMsg.Bye) { Note("peer bye"); Stop(); return; }
            }
            if (!started || ls == null) return;
            ls.Flush();
            acc += dt * 0.6f;
            int n2 = Math.Min(8, (int)(acc / WarTable.Game.WarGame.Step)), ran = 0;
            for (int i = 0; i < n2; i++)
            {
                if (!ls.Ready) { ls.Stalls++; break; }
                ls.BeginTick(ai);
                Run.RunSteps(b, ai, null, 1, WarTable.Game.WarGame.Step, null);   // 和游戏同一个步长（float 1/60 转 double）
                ls.EndTick(b);
                ran++;
            }
            acc -= ran * WarTable.Game.WarGame.Step; if (acc > 8 * WarTable.Game.WarGame.Step) acc = 8 * WarTable.Game.WarGame.Step;
            ls.Flush();
        }

        static void Begin()
        {
            var all = new List<BlockPlan>();
            all.AddRange(mine); all.AddRange(theirs);
            Send(w => { w.Write(LanMsg.Ready); w.Write(true); });
            Send(w =>
            {
                w.Write(LanMsg.Start); w.Write(Seed); w.Write((byte)all.Count);
                foreach (var x in all) { w.Write((byte)x.Team); LanSession.WriteBlock(w, x); }
            });
            Build(Seed, all, 0);
        }

        static void Build(int seed, List<BlockPlan> all, int me)
        {
            // 照 WarGame.OnLanStarted → Begin（沙盘对战分支）：块编号重排、野战地形、按块汇总兵力
            var blocks = new List<BlockPlan>();
            for (int i = 0; i < all.Count; i++)
            {
                var x = all[i];
                blocks.Add(new BlockPlan { Id = 900000 + i, Team = x.Team, Troop = x.Troop, Count = x.Count, X = x.X, Z = x.Z, Yaw = x.Yaw, Files = x.Files, Arrangement = x.Arrangement });
            }
            var specs = new[] { new ArmySpec(), new ArmySpec() };
            foreach (var bl in blocks) { specs[bl.Team].TryGetValue(bl.Troop, out int c); specs[bl.Team][bl.Troop] = c + bl.Count; }
            var terrain = new BoardTerrain(BoardMap.Half, campaign: true, siege: false);
            Deploy.DefaultPlan((specs[0], specs[1]), terrain, 34.0);
            var plan = new DeployPlan { Blocks = blocks };
            (b, _) = Scenario.SetupBattle((specs[0], specs[1]), null, seed, 34.0, double.PositiveInfinity, "open", "xs", plan, terrain);
            b.Deploying = false;
            ai = new AI(b);
            ls = new Lockstep(me) { SendRaw = msg => link?.Send(msg) };
            started = true; acc = 0f;
            Note($"START seed {seed} blocks {all.Count} agents {b.Agents.Count} fp0 {Lockstep.Fingerprint(b):X16} (fake is team {me})");
        }

        // ── 查不同步：两边每帧记下每个兵的状态，找第一帧不一样的地方
        static readonly Dictionary<long, string>[] snaps = { new(), new() };
        static readonly List<string>[] cmdLog = { new(), new() };

        public static void TraceOn()
        {
            snaps[0].Clear(); snaps[1].Clear();
            Lockstep.Trace = (me, tick, bt) =>
            {
                if (tick > 1200) return;
                var sb = new StringBuilder();
                sb.Append($"t={bt.Time:R} ");
                foreach (var a in bt.Agents)
                    sb.Append($"{a.Id}:{a.X:R},{a.Z:R},{a.Yaw:R},{a.Hp:R},{(a.Alive ? 1 : 0)}{(a.Routed ? "r" : "")}|");
                snaps[me][tick] = sb.ToString();
            };
        }

        public static string FirstDiff()
        {
            for (long t = 1; t <= 1200; t++)
            {
                if (!snaps[0].TryGetValue(t, out var a) || !snaps[1].TryGetValue(t, out var c)) return $"no diff through tick {t - 1} (missing snapshot at {t}: host {snaps[0].ContainsKey(t)} client {snaps[1].ContainsKey(t)})";
                if (a == c) continue;
                var pa = a.Split('|'); var pc = c.Split('|');
                var sb = new StringBuilder($"first diff at tick {t}\n");
                for (int i = 0; i < Math.Min(pa.Length, pc.Length); i++)
                    if (pa[i] != pc[i]) sb.Append($"  host {pa[i]}\n  game {pc[i]}\n");
                return sb.ToString();
            }
            return "identical through 1200";
        }

        public static string Status()
        {
            if (ls == null) return $"link {(link == null ? "none" : link.Connected ? "connected" : "waiting")} started {started}\n{log}";
            return $"tick {ls.Tick} desync {ls.Desyncs} (first {ls.FirstDesyncTick}) stalls {ls.Stalls} cmds {ls.CommandsRun} alive {b.CountAlive(0, true)}:{b.CountAlive(1, true)} winner {b.Winner?.ToString() ?? "-"}\n{log}";
        }
    }
}
