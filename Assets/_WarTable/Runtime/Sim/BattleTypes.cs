// BattleTypes.cs — 战斗事件与射弹的类型定义（对应 battle.ts 的 BattleEvent / Projectile）
// 仅保留事件类型和 Projectile；HitPart/HitKind 已扩展为完整枚举。
// abstract class Battle 已删除，实现位于 Battle.cs。

using System;
using System.Collections.Generic;

namespace WarTable.Sim
{
    // ── 命中相关枚举 ────────────────────────────────────────────────

    /// <summary>被击中的身体部位。</summary>
    public enum HitPart { Head, Neck, Shoulder, Arm, Body, Leg, Mount }

    /// <summary>命中类型。</summary>
    public enum HitKind { Cut, Pierce, Blunt, Bump, Couch, Kick }

    // ── 飞行射弹 ────────────────────────────────────────────────────

    /// <summary>飞行或插地的射弹（对应 battle.ts 的 Projectile 接口）。</summary>
    public sealed class Projectile
    {
        public int Id;
        public int Owner;
        public int Team;
        public double X, Y, Z;
        public double Vx, Vy, Vz;
        public double Damage;
        public double Nominal;
        public bool Stuck;
        public int? StuckIn;
        public double Age;
        public string Kind = "";
        public string Weapon = "";
        public bool Taken;
        /// <summary>是否在草丛破隐伏击状态下射出（命中时触发 AmbushEvent）。</summary>
        public bool Ambushed;
        /// <summary>是否从高地/台地射出（命中时附带破甲与 HighGroundVolleyEvent）。</summary>
        public bool HighGround;
    }

    // ── BattleEvent 判别联合 ────────────────────────────────────────

    /// <summary>每帧战斗事件基类。</summary>
    public abstract class BattleEvent { }
    public sealed class AutoRallyEvent : BattleEvent { }
    public sealed class AutoRushEvent : BattleEvent { }

    public sealed class HitEvent       : BattleEvent { public int Attacker, Target; public double Damage; public HitPart Part; public HitKind Kind; public double X, Y, Z; public bool Killed; public double SpeedBonus; public bool Crush; }
    public sealed class BlockEvent     : BattleEvent { public int Attacker, Target; public bool Shield, Parry; public double X, Y, Z; }
    public sealed class ChamberEvent   : BattleEvent { public int Attacker, Target; public double X, Y, Z; }
    public sealed class KnockdownEvent : BattleEvent { public int Target; }
    public sealed class InterruptEvent : BattleEvent { public int Target; }
    public sealed class BraceEvent     : BattleEvent { public int Spear, Target; }
    public sealed class ShieldBrokenEvent : BattleEvent { public int Target; }
    public sealed class DismountEvent  : BattleEvent { public int AgentId; public bool Voluntary; }
    public sealed class MountEvent     : BattleEvent { public int AgentId, From; }
    public sealed class RearEvent      : BattleEvent { public int AgentId; }
    public sealed class ShootEvent     : BattleEvent { public int AgentId; }
    public sealed class DeathEvent     : BattleEvent { public int AgentId, Killer; }
    public sealed class RoutEvent      : BattleEvent { public int AgentId; }
    public sealed class CommanderEvent : BattleEvent { public int Team; }
    public sealed class GateEvent      : BattleEvent { }
    public sealed class BannerEvent    : BattleEvent { public int Team; public bool Lost; }
    public sealed class SpawnEvent     : BattleEvent { public int AgentId; }
    public sealed class SwingEvent     : BattleEvent { public int AgentId; }
    /// <summary>爆破兵自爆（11-20）：位置、半径（码）。</summary>
    public sealed class BlastEvent     : BattleEvent { public int AgentId; public double X, Z, R; }
    /// <summary>城门受击与击碎事件。</summary>
    public sealed class GateHitEvent   : BattleEvent
    {
        public int Attacker;
        public double Damage, Hp, MaxHp;
        public bool Broken;
        public double X, Y, Z;
    }
    /// <summary>MOBA 防御塔/水晶发射能量炮事件。</summary>
    public sealed class TowerShotEvent : BattleEvent
    {
        public string StructureId = "";
        public int Team, TargetId;
        public double Damage;
        public double FromX, FromY, FromZ, ToX, ToY, ToZ;
    }
    /// <summary>MOBA 防御塔/水晶受击与摧毁事件。</summary>
    public sealed class StructureHitEvent : BattleEvent
    {
        public string StructureId = "";
        public int Team, AttackerId;
        public double Damage, Hp, MaxHp;
        public bool Destroyed, IsCrystal;
        public double X, Y, Z;
    }
    /// <summary>中央战魂圣泉祭坛占领易主事件。</summary>
    public sealed class AltarCaptureEvent : BattleEvent
    {
        public int Team; // 0=蓝占, 1=红占
        public double X, Z;
    }
    /// <summary>河道神符拾取事件。</summary>
    public sealed class RunePickupEvent : BattleEvent
    {
        public string RuneId = "";
        public int Team, PickerId;
        public double X, Z;
    }
    /// <summary>草丛破隐伏击暴击事件。</summary>
    public sealed class AmbushEvent : BattleEvent
    {
        public int AttackerId, TargetId;
        public double Damage, X, Y, Z;
    }
    /// <summary>MOBA 周期性主堡出兵波次事件。</summary>
    public sealed class WaveSpawnEvent : BattleEvent
    {
        public int WaveNumber;
        public bool HasSiege;
    }
    /// <summary>重锤手震地破甲重击事件（削减范围内敌军护甲并重创防御塔）。</summary>
    public sealed class HammerSlamEvent : BattleEvent
    {
        public int AttackerId;
        public double X, Y, Z, Radius;
        public int HitCount;
        public bool HitStructure;
    }
    /// <summary>盾卫稳拉箭楼仇恨、开启抗塔护盾事件。</summary>
    public sealed class TowerTauntEvent : BattleEvent
    {
        public int GuardianId;
        public string StructureId = "";
        public double X, Y, Z;
    }
    /// <summary>长枪兵架枪反骑定身事件。</summary>
    public sealed class SpearRootEvent : BattleEvent
    {
        public int SpearmanId, RiderId;
        public double X, Y, Z;
    }
    /// <summary>弓手高地/台地破甲齐射命中事件。</summary>
    public sealed class HighGroundVolleyEvent : BattleEvent
    {
        public int ArcherId, TargetId;
        public double Damage, X, Y, Z;
    }
    /// <summary>指挥官军功天剑破界大招释放事件。</summary>
    public sealed class CommanderUltimateEvent : BattleEvent
    {
        public int Team;
        public double X, Z, Radius;
        public int HitCount;
        public bool HitStructure;
    }
    /// <summary>某方一路外塔与高地塔全破、核心主堡加固正式解除警报事件。</summary>
    public sealed class KeepUnshieldedEvent : BattleEvent
    {
        public int Team;
        public double X, Z;
    }

    /// <summary>红方战略变招动向预警事件。</summary>
    public sealed class EnemyIntentEvent : BattleEvent
    {
        public string PlanId = "";
        public string Label = "";
        public double X, Z;
    }

    /// <summary>分路定向空降克制援军事件（35 军功召援）。</summary>
    public sealed class ReinforceSummonEvent : BattleEvent
    {
        public int Team;
        public string Kind = "";
        public int Lane;
        public double X, Z;
        public int Count;
    }

    /// <summary>黑曜熔岩巨神破地觉醒参战事件（红方压境巨物）。</summary>
    public sealed class ColossusAwakenEvent : BattleEvent
    {
        public double X, Z;
        public int Wave;
    }

    /// <summary>黑曜熔岩巨神抬锤蓄力重砸预警事件（可被天剑打断）。</summary>
    public sealed class ColossusTelegraphEvent : BattleEvent
    {
        public double X, Z, Radius, CastDuration;
    }

    /// <summary>黑曜熔岩巨神重砸落地爆发事件。</summary>
    public sealed class ColossusStrikeEvent : BattleEvent
    {
        public double X, Z, Radius;
        public int HitCount;
    }

    /// <summary>天剑精准劈落打断巨神重砸并奖励军功事件。</summary>
    public sealed class ColossusInterruptEvent : BattleEvent
    {
        public double X, Z;
        public int BonusMerit;
    }

    /// <summary>占领中央战旗高台召唤奇幻巨龙俯冲吐息事件。</summary>
    public sealed class DragonStrikeEvent : BattleEvent
    {
        public int Team;
        public double X, Z, SweepEndZ;
        public int HitCount;
    }

    /// <summary>轻 RTS 科技阶升本开始或完成事件。</summary>
    public sealed class TechUpgradeEvent : BattleEvent
    {
        public int Team;
        public int NewTier;
        public bool Started;
    }

    /// <summary>轻 RTS 资源与视野据点易主占领事件。</summary>
    public sealed class CapturePointEvent : BattleEvent
    {
        public string PointId = "";
        public string PointName = "";
        public int Team;
        public double X, Z;
    }

    /// <summary>轻 RTS 消耗军费自主训练造兵事件。</summary>
    public sealed class UnitTrainedEvent : BattleEvent
    {
        public int Team;
        public int Lane;
        public int TechTier;
        public int Count;
        public string Kind = "";
        public double Cost;
        public double X, Z;
    }
}
