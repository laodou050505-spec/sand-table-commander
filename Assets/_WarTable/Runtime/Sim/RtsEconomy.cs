// RtsEconomy.cs — 轻 RTS 核心交战姿态、可争夺资源据点、维护费档位与三阶科技造兵体系（无 UnityEngine 依赖）
using System;

namespace WarTable.Sim
{
    /// <summary>
    /// 清晰的部队三态交战姿态：
    /// - Aggressive（主动进攻）：自主积极索敌交战与推进；
    /// - Guard（原地警戒）：仅攻击射程/近身警戒范围内的可见敌人，不乱冲阵地；
    /// - StealthHold（静默潜伏）：进入静默埋伏或草丛等待，未得指令绝不主动开火或冲出破隐。
    /// </summary>
    public enum UnitStance
    {
        Aggressive = 0,
        Guard = 1,
        StealthHold = 2,
    }

    /// <summary>地图中可争夺的资源与视野据点（取代旧白嫖刷兵祭坛与神符）。</summary>
    public sealed class RtsCapturePoint
    {
        public string Id = "";
        public string Name = "";
        public double Cx, Cz;
        public double Radius = 4.5;
        public double IncomePerSec = 1.6;
        public double VisionRadius = 18.0;
        public double CaptureSeconds = 5.0;
        /// <summary>当前占领方：-1=中立，0=蓝方，1=红方。</summary>
        public int Owner = -1;
        /// <summary>占领进度：[-1, +1]，-1 为蓝方满占，+1 为红方满占。</summary>
        public double Progress;
    }

    /// <summary>单侧阵营的轻 RTS 经济、维护费防滚雪球、人口与三阶科技树状态。</summary>
    public sealed class TeamEconomy
    {
        public const double StartGold = 80.0;
        public const double BaseIncomePerSec = 4.0;
        public const int PopCap = 36;
        public const int UpkeepTier1Pop = 16;
        public const int UpkeepTier2Pop = 26;
        public const double Tech2Cost = 115.0;
        public const double Tech2Duration = 15.0;
        public const double Tech3Cost = 180.0;
        public const double Tech3Duration = 18.0;

        public double Gold = StartGold;
        public double TotalGoldEarned = StartGold;
        public double TotalGoldSpent;
        public int TechTier = 1;
        public bool UpgradingTech;
        public double TechUpgradeRemaining;
        public double TechUpgradeTotal;
        public int UnitsTrained;
        public double LastNetIncomePerSec = BaseIncomePerSec;
        /// <summary>当前维护费档位：0=无维护费(100%收入)，1=低维护费(78%)，2=高维护费(56%)。</summary>
        public int UpkeepLevel;

        /// <summary>重置双边经济状态至开局初始值。</summary>
        public void Reset()
        {
            Gold = StartGold;
            TotalGoldEarned = StartGold;
            TotalGoldSpent = 0.0;
            TechTier = 1;
            UpgradingTech = false;
            TechUpgradeRemaining = 0.0;
            TechUpgradeTotal = 0.0;
            UnitsTrained = 0;
            LastNetIncomePerSec = BaseIncomePerSec;
            UpkeepLevel = 0;
        }

        /// <summary>根据在场兵力计算维护费净收入倍率（9 分钟总攻阶段维护费惩罚减半）。</summary>
        public double UpkeepMultiplier(int alivePop, bool lateGameBoost)
        {
            if (alivePop <= UpkeepTier1Pop) return 1.0;
            if (alivePop <= UpkeepTier2Pop) return lateGameBoost ? 0.89 : 0.78;
            return lateGameBoost ? 0.78 : 0.56;
        }

        /// <summary>获取下一科技阶所需军费（已满 T3 返回 0）。</summary>
        public double NextTechCost() => TechTier == 1 ? Tech2Cost : TechTier == 2 ? Tech3Cost : 0.0;

        /// <summary>获取下一科技阶升级耗时（已满 T3 返回 0）。</summary>
        public double NextTechDuration() => TechTier == 1 ? Tech2Duration : TechTier == 2 ? Tech3Duration : 0.0;

        /// <summary>
        /// 双边严格对称的三阶自主造兵配方表（支持携带横向战术变体配阵 TeamLoadout）：
        /// kind = "siege" | "spear" | "archer" | "raid"
        /// </summary>
        public static (double Cost, string NameZh, string NameEn, string[] TroopIds) GetTrainRecipe(int team, string kind, int tier, TeamLoadout? loadout = null)
        {
            bool blue = team == 0;
            int t = Math.Clamp(tier, 1, 3);
            string variant = loadout != null ? loadout.GetVariant(kind) : "default";
            switch (kind)
            {
                case "siege":
                    if (t == 1)
                        return (45.0, "步兵方阵", "Footmen",
                            blue ? new[] { "kd_footman", "kd_footman", "kd_footman" }
                                 : new[] { "cl_warrior", "cl_warrior", "cl_warrior" });
                    if (t == 2)
                        return (75.0, "御林盾卫", "Shield Guard",
                            blue ? new[] { "kd_guard", "kd_guard", "kd_footman" }
                                 : new[] { "cl_guardian", "cl_guardian", "cl_warrior" });
                    if (variant == "bulwark")
                        return (90.0, "圣殿铁壁卫", "Bulwark Phalanx",
                            blue ? new[] { "kd_bulwark", "kd_bulwark", "kd_guard" }
                                 : new[] { "cl_bulwark", "cl_bulwark", "cl_guardian" });
                    return (105.0, "重锤攻城队", "Siege Hammers",
                        blue ? new[] { "kd_guard", "kd_hammer", "kd_hammer" }
                             : new[] { "cl_guardian", "cl_crusher", "cl_crusher" });

                case "spear":
                    if (t == 1)
                        return (45.0, "长枪阵", "Spearmen",
                            blue ? new[] { "kd_spearman", "kd_spearman", "kd_spearman" }
                                 : new[] { "cl_pikeman", "cl_pikeman", "cl_pikeman" });
                    if (variant == "standard_bearer")
                        return (75.0, "皇家战旗连", "Standard Guard",
                            blue ? (t == 2 ? new[] { "kd_standard", "kd_halberdier", "kd_spearman" }
                                           : new[] { "kd_standard", "kd_halberdier", "kd_halberdier" })
                                 : (t == 2 ? new[] { "cl_standard", "cl_halberdier", "cl_pikeman" }
                                           : new[] { "cl_standard", "cl_halberdier", "cl_halberdier" }));
                    if (t == 2)
                        return (70.0, "反骑重戟", "Halberdiers",
                            blue ? new[] { "kd_halberdier", "kd_halberdier", "kd_spearman" }
                                 : new[] { "cl_halberdier", "cl_halberdier", "cl_pikeman" });
                    return (85.0, "皇家戟卫", "Royal Halberds",
                        blue ? new[] { "kd_halberdier", "kd_halberdier", "kd_halberdier" }
                             : new[] { "cl_halberdier", "cl_halberdier", "cl_halberdier" });

                case "archer":
                    if (t == 1)
                        return (50.0, "长弓手", "Archers",
                            blue ? new[] { "kd_archer", "kd_archer", "kd_archer" }
                                 : new[] { "cl_hunter", "cl_hunter", "cl_hunter" });
                    if (variant == "horsearcher")
                        return (80.0, "游侠骑射手", "Horse Archers",
                            blue ? new[] { "kd_horsearcher", "kd_horsearcher" }
                                 : new[] { "cl_wolfarcher", "cl_wolfarcher" });
                    if (t == 2)
                        return (75.0, "穿甲弩手", "Crossbows",
                            blue ? new[] { "kd_crossbow", "kd_crossbow", "kd_archer" }
                                 : new[] { "cl_wolfarcher", "cl_wolfarcher", "cl_hunter" });
                    return (90.0, "精锐重弩", "Heavy Crossbows",
                        blue ? new[] { "kd_crossbow", "kd_crossbow", "kd_crossbow" }
                             : new[] { "cl_wolfarcher", "cl_wolfarcher", "cl_wolfarcher" });

                default: // "raid"
                    if (t == 1)
                        return (60.0, "斥候奇兵", "Scout Raiders",
                            blue ? new[] { "kd_knight", "kd_swordsman" }
                                 : new[] { "cl_wolfrider", "cl_berserker" });
                    if (variant == "sapper")
                        return (90.0, "炼金爆破队", "Sapper Squad",
                            blue ? new[] { "kd_sapper", "kd_sapper", "kd_knight" }
                                 : new[] { "cl_sapper", "cl_sapper", "cl_wolfrider" });
                    if (t == 2)
                        return (80.0, "伏击刺客骑", "Ambush Raiders",
                            blue ? new[] { "kd_swordsman", "kd_swordsman", "kd_knight" }
                                 : new[] { "cl_berserker", "cl_berserker", "cl_wolfrider" });
                    return (110.0, "重装骑士团", "Heavy Knights",
                        blue ? new[] { "kd_knight", "kd_knight", "kd_knight" }
                             : new[] { "cl_wolfrider", "cl_wolfrider", "cl_wolfrider" });
            }
        }
    }
}
