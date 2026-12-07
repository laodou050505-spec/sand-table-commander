using System;
using System.Collections.Generic;

namespace WarTable.Sim
{
    /// <summary>MOBA 对局规则模式（单人挑战 vs 未来联机/排位严格对称模式）。</summary>
    public enum MobaRuleMode
    {
        StandardSinglePlayer = 0,
        SymmetricRanked = 1,
    }

    /// <summary>单侧阵营实时战绩统计账本（供结算评级、战后复盘卡与排位积分系统读取）。</summary>
    public sealed class TeamMatchStats
    {
        public int Kills;
        public int Losses;
        public int TowersDestroyed;
        public int AltarCaptures;
        public int RunesTaken;
        public int ReinforcementsCalled;
        public int UltimatesCast;
        public int UltimateKills;
        public int ColossusInterrupts;
        public int AmbushCrits;
        public double KeepDamage;
        public double MeritEarned;
        public double MeritSpent;
        public int UnitsTrained;
        public int TechTierReached = 1;
        public int CapturePointsTaken;
        public double GoldEarned;
        public double GoldSpent;

        /// <summary>重置单局双边战绩指标。</summary>
        public void Reset()
        {
            Kills = 0;
            Losses = 0;
            TowersDestroyed = 0;
            AltarCaptures = 0;
            RunesTaken = 0;
            ReinforcementsCalled = 0;
            UltimatesCast = 0;
            UltimateKills = 0;
            ColossusInterrupts = 0;
            AmbushCrits = 0;
            KeepDamage = 0.0;
            MeritEarned = 0.0;
            MeritSpent = 0.0;
            UnitsTrained = 0;
            TechTierReached = 1;
            CapturePointsTaken = 0;
            GoldEarned = 0.0;
            GoldSpent = 0.0;
        }
    }

    /// <summary>标准战术指令类型（联机帧/状态同步与回放的统一指令契约）。</summary>
    public enum MatchCommandKind
    {
        Move = 0,
        Line = 1,
        AttackGroup = 2,
        MobaOrder = 3,
        SquadOrder = 4,
        SummonReinforce = 5,
        CastUltimate = 6,
        GlobalOrder = 7,
        TrainUnit = 8,
        UpgradeTech = 9,
        SetStance = 10,
    }

    /// <summary>可序列化的标准化阵营战术指令载荷。</summary>
    public readonly struct MatchCommand
    {
        public readonly int Team;
        public readonly int Seq;
        public readonly double SimTime;
        public readonly MatchCommandKind Kind;
        public readonly string[] Groups;
        public readonly double X, Z, X1, Z1;
        public readonly string StringArg;
        public readonly int IntArg;

        public MatchCommand(
            int team,
            int seq,
            double simTime,
            MatchCommandKind kind,
            string[]? groups = null,
            double x = 0.0,
            double z = 0.0,
            double x1 = 0.0,
            double z1 = 0.0,
            string? stringArg = null,
            int intArg = 0)
        {
            Team = team;
            Seq = seq;
            SimTime = simTime;
            Kind = kind;
            Groups = groups ?? Array.Empty<string>();
            X = x;
            Z = z;
            X1 = x1;
            Z1 = z1;
            StringArg = stringArg ?? "";
            IntArg = intArg;
        }
    }

    /// <summary>对局战术指令审计流水（单机调试复盘 + 未来联机同步序列基础）。</summary>
    public sealed class MatchCommandLog
    {
        public readonly List<MatchCommand> Entries = new();
        public int NextSeq { get; private set; }

        /// <summary>追加一条已落地的阵营战术指令并返回分配的全局递增序号。</summary>
        public MatchCommand Record(
            int team,
            double simTime,
            MatchCommandKind kind,
            string[]? groups = null,
            double x = 0.0,
            double z = 0.0,
            double x1 = 0.0,
            double z1 = 0.0,
            string? stringArg = null,
            int intArg = 0)
        {
            var cmd = new MatchCommand(team, ++NextSeq, simTime, kind, groups, x, z, x1, z1, stringArg, intArg);
            Entries.Add(cmd);
            return cmd;
        }

        /// <summary>统计指定阵营在本局已记录的有效操作指令总数。</summary>
        public int CountOfTeam(int team)
        {
            int c = 0;
            for (int i = 0; i < Entries.Count; i++)
                if (Entries[i].Team == team) c++;
            return c;
        }

        /// <summary>清空指令日志与自增序号。</summary>
        public void Clear()
        {
            Entries.Clear();
            NextSeq = 0;
        }
    }
}
