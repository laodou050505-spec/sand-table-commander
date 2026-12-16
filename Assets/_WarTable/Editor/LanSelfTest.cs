using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using WarTable.Command;
using WarTable.Net;
using WarTable.Sim;

namespace WarTable.EditorTools
{
    /// <summary>
    /// 12-15 局域网锁步自测：同一进程里开主机 + 客人两条真连接（127.0.0.1），各跑一份同种子的沙盘对战，
    /// 两边按脚本在不同帧下指令、故意一快一慢（制造等待），跑满 60 秒模拟后比对战局指纹。
    /// 另跑一份不下指令的单机对照，确认指令确实改变了战局（不是“什么都没发生所以一致”）。
    /// 编辑器里调用：WarTable.EditorTools.LanSelfTest.Run()（不需要 Play）。
    /// </summary>
    public static class LanSelfTest
    {
        const double Step = WarTable.Game.WarGame.Step;   // 和游戏同一个步长（float 1/60 转 double）
        const long EndTick = 3600;

        static List<BlockPlan> Blocks() => new()
        {
            new BlockPlan { Team = 0, Troop = "kd_footman", Count = 6, X = -12, Z = 24, Yaw = 0 },
            new BlockPlan { Team = 0, Troop = "kd_archer", Count = 6, X = 10, Z = 32, Yaw = 0 },
            new BlockPlan { Team = 0, Troop = "kd_knight", Count = 4, X = 28, Z = 22, Yaw = 0 },
            new BlockPlan { Team = 1, Troop = "cl_warrior", Count = 6, X = 8, Z = -24, Yaw = System.Math.PI },
            new BlockPlan { Team = 1, Troop = "cl_wolfarcher", Count = 6, X = -10, Z = -32, Yaw = System.Math.PI },
            new BlockPlan { Team = 1, Troop = "cl_berserker", Count = 6, X = -28, Z = -22, Yaw = System.Math.PI },
        };

        /// <summary>照 WarGame.Begin 的沙盘对战开局：野战地形 + 玩家摆的块。</summary>
        static Battle Make(int seed)
        {
            var blocks = Blocks();
            for (int i = 0; i < blocks.Count; i++) blocks[i].Id = 900000 + i;
            var specs = new[] { new ArmySpec(), new ArmySpec() };
            foreach (var bl in blocks) { specs[bl.Team].TryGetValue(bl.Troop, out int n); specs[bl.Team][bl.Troop] = n + bl.Count; }
            var terrain = new BoardTerrain(BoardMap.Half, campaign: true, siege: false);
            var plan = new DeployPlan { Blocks = blocks };
            var (b, _) = Scenario.SetupBattle((specs[0], specs[1]), null, seed, 34.0, double.PositiveInfinity, "open", "xs", plan, terrain);
            b.Deploying = false;
            return b;
        }

        sealed class Peer
        {
            public string name;
            public Battle b; public AI ai; public CommandAI cmd; public Lockstep ls; public LanLink link;
            public int stalls; public long scripted = -1;
        }

        static readonly List<string> All = BattleCommand.AllGroups.ToList();

        /// <summary>按帧号下的脚本指令（两边各下自己那一队的；另加一条“替对方下令”，应被丢弃）。</summary>
        static void Script(Peer p)
        {
            long t = p.ls.Tick;
            if (t == p.scripted) return;   // 等对手时同一帧会进来好几次：脚本每帧只下一次
            p.scripted = t;
            int me = p.ls.Me;
            CommandAI.Capture = p.ls.Queue;
            try
            {
                if (me == 0)
                {
                    if (t == 30) p.cmd.SetOrder(0, new List<string> { Groups.Inf }, Orders.Hold, -12, 20, 0);
                    if (t == 240) p.cmd.SetArrangement(0, new List<string> { Groups.Inf }, Arrangement.Shieldwall);
                    if (t == 420) p.cmd.MoveTo(0, new List<string> { Groups.Cav }, 30, -10, System.Math.PI);
                    if (t == 900) p.cmd.SetOrder(0, All, Orders.Charge, 0, 0, 0);
                    if (t == 905) p.cmd.SetOrder(1, All, Orders.Retreat, 0, 0, 0);   // 替对方下令：两边都应丢弃
                }
                else
                {
                    if (t == 60) p.cmd.SetHoldFire(1, new List<string> { Groups.Arch }, true);
                    if (t == 300) p.cmd.MoveTo(1, new List<string> { Groups.Inf }, 0, -8, System.Math.PI);
                    if (t == 600) p.cmd.SetHoldFire(1, new List<string> { Groups.Arch }, false);
                    if (t == 700) p.cmd.SetOrder(1, All, Orders.Charge, 0, 0, 0);
                }
            }
            finally { CommandAI.Capture = null; }
        }

        static void Advance(Peer p, int n)
        {
            p.ls.Flush();
            for (int i = 0; i < n && p.ls.Tick < EndTick; i++)
            {
                Script(p);
                p.ls.Flush();
                if (!p.ls.Ready) { p.stalls++; break; }
                p.ls.BeginTick(p.ai);
                WarTable.Sim.Run.RunSteps(p.b, p.ai, null, 1, Step, null);
                p.ls.EndTick(p.b);
            }
            p.ls.Flush();
        }

        static void Pump(Peer p)
        {
            p.link.Tick();
            while (p.link.Inbox.Count > 0) p.ls.OnMessage(p.link.Inbox.Dequeue());
        }

        public static string Run(int seed = 4242, ushort port = 47790)
        {
            var log = new StringBuilder();
            var A = new Peer { name = "主机", b = Make(seed) };
            A.ai = new AI(A.b); A.cmd = new CommandAI(A.ai);
            var B = new Peer { name = "客人", b = Make(seed) };
            B.ai = new AI(B.b); B.cmd = new CommandAI(B.ai);
            ulong f0a = Lockstep.Fingerprint(A.b), f0b = Lockstep.Fingerprint(B.b);
            log.AppendLine($"开局指纹 {(f0a == f0b ? "一致" : "不一致！")} 人数 {A.b.Agents.Count}");

            A.link = LanLink.Host(port);
            B.link = LanLink.Join("127.0.0.1", port);
            var sw = Stopwatch.StartNew();
            while ((!A.link.Connected || !B.link.Connected) && sw.ElapsedMilliseconds < 8000 && !A.link.Failed && !B.link.Failed)
            { A.link.Tick(); B.link.Tick(); Thread.Sleep(2); }
            if (!A.link.Connected || !B.link.Connected)
            {
                string e = $"连接失败：主机 {A.link.Error} / 客人 {B.link.Error}";
                A.link.Dispose(); B.link.Dispose();
                return e;
            }
            log.AppendLine($"连接用时 {sw.ElapsedMilliseconds} ms");

            A.ls = new Lockstep(0) { SendRaw = A.link.Send };
            B.ls = new Lockstep(1) { SendRaw = B.link.Send };
            sw.Restart();
            int iter = 0;
            try
            {
                while ((A.ls.Tick < EndTick || B.ls.Tick < EndTick) && sw.ElapsedMilliseconds < 120000)
                {
                    iter++;
                    Pump(A); Pump(B);
                    Advance(A, 5);                          // 主机跑得快
                    Advance(B, iter % 4 == 0 ? 0 : 3);      // 客人慢、隔几轮卡一下
                    if (iter % 8 == 0) Thread.Sleep(1);
                }
                // 收尾：把最后一次指纹交换收完
                for (int k = 0; k < 50; k++) { Pump(A); Pump(B); Thread.Sleep(1); }
            }
            finally { A.link.Dispose(); B.link.Dispose(); CommandAI.Capture = null; }

            // 单机对照：同种子、不下指令
            var C = Make(seed); var aiC = new AI(C);
            WarTable.Sim.Run.RunSteps(C, aiC, null, (int)EndTick, Step, null);

            ulong fa = Lockstep.Fingerprint(A.b), fb = Lockstep.Fingerprint(B.b), fc = Lockstep.Fingerprint(C);
            log.AppendLine($"跑完 主机帧 {A.ls.Tick} 客人帧 {B.ls.Tick}，用时 {sw.ElapsedMilliseconds} ms，循环 {iter}");
            log.AppendLine($"执行指令 主机 {A.ls.CommandsRun} / 客人 {B.ls.CommandsRun}（脚本 8 条有效 + 1 条越权应丢弃）");
            log.AppendLine($"等待 主机 {A.stalls} / 客人 {B.stalls}；不同步 主机 {A.ls.Desyncs} / 客人 {B.ls.Desyncs}");
            log.AppendLine($"最终指纹 {(fa == fb ? "一致 ✓" : "不一致 ✗")} {fa:X16} / {fb:X16}");
            log.AppendLine($"单机对照（不下指令）{(fc != fa ? "不同 ✓（指令确实生效）" : "相同 ✗（指令没起作用？）")}");
            log.AppendLine($"存活 蓝 {A.b.CountAlive(0, true)}:{B.b.CountAlive(0, true)} 红 {A.b.CountAlive(1, true)}:{B.b.CountAlive(1, true)} 胜者 {A.b.Winner?.ToString() ?? "-"}:{B.b.Winner?.ToString() ?? "-"}");
            bool pass = f0a == f0b && fa == fb && fc != fa && A.ls.Desyncs == 0 && B.ls.Desyncs == 0 && A.ls.CommandsRun == 8 && B.ls.CommandsRun == 8;
            log.Insert(0, pass ? "【通过】\n" : "【未通过】\n");
            UnityEngine.Debug.Log("[LAN-TEST] " + log);
            return log.ToString();
        }
    }
}
