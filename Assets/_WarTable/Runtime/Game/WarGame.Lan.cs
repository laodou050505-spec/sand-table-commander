using System.Collections.Generic;
using UnityEngine;
using WarTable.Command;
using WarTable.Net;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 12-15 局域网 1v1（沙盘对战）接进主控：
    /// 连上 → 主机蓝方 / 客人红方（红方沙盘转 180°，自己的阵地在身前）→ 各摆各的、布阵实时同步 →
    /// 双方击鼓就位 → 主机发种子 + 完整布阵 → 两边按同一份开局，锁步交战（只传指令）。
    /// 断线：布阵中退回单机；交战中对手那边交给 AI 接着打。
    /// </summary>
    public partial class WarGame
    {
        public LanSession Lan { get; private set; }
        public bool LookingForPeer => SkirmishMode && Lan && Lan.Now is LanSession.State.Searching or LanSession.State.Connecting;
        float lanConfirmUntil;
        public bool ConfirmingLan => Now == Phase.Fight && Time.unscaledTime < lanConfirmUntil;

        // 桌边印章和战况栏共用入口。单机交战中必须再次确认才能重开布阵。
        public void ToggleLan()
        {
            if (!SkirmishMode || !Lan || Paused || switching || (armory && armory.IsOpen) || Now is not (Phase.Deploy or Phase.Fight)) return;
            if (Now == Phase.Fight)
            {
                if (LanSession.Linked) return;
                if (!ConfirmingLan)
                {
                    lanConfirmUntil = Time.unscaledTime + 5f;
                    if (sound) sound.Cue("select");
                    return;
                }
                LeaveBattle();
                SetLocalSide(0);
                Begin();
            }
            Lan.Toggle();
            DeployRemaining = AutoStartDelay;
            if (sound) sound.Cue("select");
        }

        public string LanLabel(bool zh)
        {
            if (ConfirmingLan) return zh ? "确认结束本局" : "End match?";
            return Lan.Now switch
            {
                LanSession.State.Searching => zh ? "取消搜索" : "Cancel search",
                LanSession.State.Connecting => zh ? "取消连接" : "Cancel link",
                LanSession.State.Lobby => zh ? "退出联机" : "Leave LAN",
                LanSession.State.Fight => zh ? "联机对战中" : "LAN match",
                LanSession.State.Lost => zh ? "重新联机" : "Reconnect",
                _ => zh ? "联机 1v1" : "LAN 1v1",
            };
        }

        /// <summary>联机交战固定战速（两台各自的“战速”设置不参与，避免一快一慢互相等）。</summary>
        public const float LanSpeed = 0.6f;
        int? lanSeed;
        float lanAcc, lanSyncAt;
        int lanSentHash;
        /// <summary>还在摆沙盘时收到的对手布阵：开局（进入布阵）后再换上。</summary>
        (int team, List<BlockPlan> list)? lanPendingPeer;

        void SetupLan()
        {
            if (Lan) return;
            Lan = new GameObject("LanSession").AddComponent<LanSession>();
            if (pause) pause.OnLanTap += ToggleLan;
            Lan.transform.SetParent(transform, false);
            Lan.AllBlocks = () => skirmishBlocks;
            Lan.Linked_ += OnLanLinked;
            Lan.PeerBlocks += OnLanPeerBlocks;
            Lan.Started += OnLanStarted;
            Lan.Unlinked += OnLanUnlinked;
        }

        /// <summary>本机坐哪一边：0 = 蓝方（默认），1 = 红方。改指挥层的“我方”、近侧方向，沙盘转过来。</summary>
        public void SetLocalSide(int team)
        {
            BattleCommand.LocalTeam = team;
            BoardMap.Near = team == 0 ? 1 : -1;
            if (tray) tray.SyncFlip();
        }

        void OnLanLinked()
        {
            if (!SkirmishMode || Now == Phase.Cover || Now == Phase.Camp) { Lan.Stop(false); return; }
            SetLocalSide(Lan.LocalTeam);
            if (result) result.Hide();
            if (Now != Phase.Place) { view.Clear(); Begin(); }   // 还在摆沙盘：等它自己开局（那时已是联机、手动指挥）
            lanSentHash = 0; lanSyncAt = 0f;   // 下一帧把我这边的布阵发过去
            if (sound) sound.Cue("stamp");
        }

        void OnLanPeerBlocks(int team, List<BlockPlan> list)
        {
            if (!SkirmishMode) return;
            if (Now == Phase.Place) { lanPendingPeer = (team, list); return; }   // 还在摆沙盘：记下来，进入布阵后再换上
            if (Now != Phase.Deploy) return;
            skirmishBlocks.RemoveAll(b => b.Team == team);
            foreach (var b in list) { b.Id = Deploy.NewBlockId(); skirmishBlocks.Add(b); }
            Debug.Log($"[LAN] 对手布阵 {list.Count} 队");
            Begin();
        }

        void OnLanStarted(int seed, List<BlockPlan> blocks)
        {
            // 两边用主机那一份完整布阵 + 同一种子重建，块编号按顺序重排，保证开局逐字节一致
            skirmishBlocks.Clear();
            for (int i = 0; i < blocks.Count; i++) { blocks[i].Id = 900000 + i; skirmishBlocks.Add(blocks[i]); }
            lanSeed = seed;
            try { view.Clear(); Begin(); }
            finally { lanSeed = null; }
            lanAcc = 0f;
            if (armory) armory.Hide();
            Command.Exec("fight");
            if (sound) sound.Cue("horn");
            Debug.Log($"[WT-IN] lan-fight seed {seed} blocks {blocks.Count}");
        }

        void OnLanUnlinked()
        {
            if (Now == Phase.Fight && Battle != null && Brain != null)
            {
                // 交战中断线：对手那边交给 AI 指挥官接着打（本机继续单机模拟）
                Brain.SetOrder(BattleCommand.Foe, new List<string>(BattleCommand.AllGroups), Orders.Auto, 0, 0, 0);
                Command?.Say(Loc.Current == Loc.Lang.Zh ? "对手断线 · 由 AI 接管对方继续作战" : "Opponent left · AI takes over");
                return;
            }
            // 布阵中断线：回到单机（蓝方视角），已摆的两边兵力原样保留
            SetLocalSide(0);
            if (SkirmishMode && Now == Phase.Deploy) { view.Clear(); Begin(); }
        }

        /// <summary>回封面 / 离开沙盘对战：断开联机，视角回蓝方。</summary>
        void LeaveLan()
        {
            if (Lan) Lan.Stop(false);
            if (BattleCommand.LocalTeam != 0 || BoardMap.Near != 1) SetLocalSide(0);
        }

        /// <summary>布阵期每 0.25 s 看一下我这边的布阵变了没有（加队、拖旗牌、换阵型），变了就发给对手。</summary>
        void TickLanLobby()
        {
            if (!Lan || Lan.Now != LanSession.State.Lobby || Now != Phase.Deploy || !SkirmishMode) { if (!LanSession.Linked) lanPendingPeer = null; return; }
            if (lanPendingPeer is { } pend) { lanPendingPeer = null; OnLanPeerBlocks(pend.team, pend.list); }
            if (Time.unscaledTime < lanSyncAt) return;
            lanSyncAt = Time.unscaledTime + 0.25f;
            int h = 17;
            foreach (var b in skirmishBlocks)
            {
                if (b.Team != BattleCommand.Me) continue;
                unchecked
                {
                    h = h * 31 + (b.Troop ?? "").GetHashCode();
                    h = h * 31 + b.Count;
                    h = h * 31 + Mathf.RoundToInt((float)b.X * 10f);
                    h = h * 31 + Mathf.RoundToInt((float)b.Z * 10f);
                    h = h * 31 + Mathf.RoundToInt((float)b.Yaw * 100f);
                    h = h * 31 + b.Files;
                    h = h * 31 + (b.Arrangement ?? "").GetHashCode();
                }
            }
            if (h == lanSentHash) return;
            lanSentHash = h;
            Lan.SendBlocks(skirmishBlocks);
        }

        /// <summary>
        /// 联机交战的模拟推进（代替单机那段）：实时累计 → 每帧先确认两边这一回合的指令都到了，
        /// 回合开头执行指令，再跑一步；对方没到就停下等。暂停菜单不停模拟（对手还在打）。
        /// 返回 false = 不是联机交战，走单机流程。
        /// </summary>
        bool TickLanFight(float dt, List<BattleEvent> events)
        {
            var ls = Lan ? Lan.Ls : null;
            if (ls == null || !LanSession.Fighting || Battle == null || (Now != Phase.Fight && Now != Phase.Over)) return false;
            ls.Flush();
            lanAcc += Mathf.Min(dt, 0.25f) * LanSpeed;
            int want = Mathf.Min(8, Mathf.FloorToInt(lanAcc / Step)), ran = 0;
            long tSim = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < want; i++)
            {
                if (!ls.Ready) { ls.Stalls++; break; }
                ls.BeginTick(Brain);
                var res = Run.RunSteps(Battle, Brain, null, 1, Step, null);
                events.AddRange(res.Events);
                ls.EndTick(Battle);
                ran++;
            }
            AccProf(ref ProfSimMs, tSim);
            lanAcc -= ran * Step;
            if (lanAcc > Step * 8) lanAcc = Step * 8;   // 等对手时不攒一大堆，追上后不会快进
            if (Now == Phase.Fight) fightTime += ran * Step;
            ls.Flush();
            return true;
        }
    }
}
