// RtsCatalog.cs — 轻 RTS 商业化双轨系统：横向战术变体兵种目录、典藏 3D 外观收藏与绝对公平性模型（无 UnityEngine 依赖）
using System;
using System.Collections.Generic;

namespace WarTable.Sim
{
    /// <summary>单个造兵槽位中的横向战术变体兵种定义（有别于基础兵种的新兵种，零数值膨胀）。</summary>
    public sealed class UnitVariantDef
    {
        public string SlotKind = "siege";        // "siege" | "spear" | "raid" | "archer"
        public string VariantId = "default";     // "default" | "bulwark" | "standard_bearer" | "sapper" | "horsearcher"
        public string NameZh = "";
        public string NameEn = "";
        public string ShortZh = "";
        public string ShortEn = "";
        public string CollectorNameZh = "";
        public string RoleSummaryZh = "";
        public string TradeoffZh = "";
        public int EffectiveMinTier = 2;
        public int SoulCoinPrice = 300;
        public string PhysicalCode = "";
        public bool IsDefault => VariantId == "default";
    }

    /// <summary>单局作战中一侧阵营携带的 4 槽战术变体配阵与典藏外观配置。</summary>
    public sealed class TeamLoadout
    {
        public readonly Dictionary<string, string> Variants = new()
        {
            { "siege",  "default" },
            { "spear",  "default" },
            { "raid",   "default" },
            { "archer", "default" },
        };

        public readonly Dictionary<string, bool> CollectorSkins = new()
        {
            { "siege",  false },
            { "spear",  false },
            { "raid",   false },
            { "archer", false },
        };

        /// <summary>收集满 2 枚以上典藏棋子解锁黄金天剑尊享视觉特效（零数值影响）。</summary>
        public bool GoldenSkyblade;

        public string GetVariant(string slotKind)
            => Variants.TryGetValue(slotKind, out var v) && !string.IsNullOrEmpty(v) ? v : "default";

        public void SetVariant(string slotKind, string variantId)
        {
            if (Variants.ContainsKey(slotKind))
                Variants[slotKind] = string.IsNullOrEmpty(variantId) ? "default" : variantId;
        }

        public bool HasCollectorSkinForSlot(string slotKind)
            => CollectorSkins.TryGetValue(slotKind, out var on) && on;

        public void SetCollectorSkin(string slotKind, bool enabled)
        {
            if (CollectorSkins.ContainsKey(slotKind))
                CollectorSkins[slotKind] = enabled;
        }

        public TeamLoadout Clone()
        {
            var copy = new TeamLoadout { GoldenSkyblade = GoldenSkyblade };
            foreach (var kv in Variants) copy.Variants[kv.Key] = kv.Value;
            foreach (var kv in CollectorSkins) copy.CollectorSkins[kv.Key] = kv.Value;
            return copy;
        }
    }

    /// <summary>
    /// 轻 RTS 收藏账本（12-07 起：付费只影响外观与解锁便利，不影响对局）：
    /// 1) 新兵种全部为机制互补的横向变体，支持周免试用 + 免费战魂币肝出，绝不售卖属性强化；
    /// 2) 购买棋子/盲盒模型只提供：免肝直解新兵种 + 暗黑哥特典藏 3D 棋模与鎏金底座 + 黄金天剑外观；
    /// 3) 配阵槽位对所有玩家一致，战魂币收益对所有玩家一致。
    /// </summary>
    public sealed class RtsCollectionProfile
    {
        public const int DefaultSoulCoins = 320;
        public const int BaseDeckSlots = 6;
        public const int CollectorDeckSlots = 6;

        public int SoulCoins = DefaultSoulCoins;
        public readonly HashSet<string> UnlockedStandard = new();
        public readonly HashSet<string> OwnedCollectorModels = new();
        public readonly HashSet<string> WeeklyFreeIds = new() { "bulwark", "sapper" };
        public readonly TeamLoadout ActiveLoadout = new();

        public int CollectorCount => OwnedCollectorModels.Count;
        public int MaxLoadoutSlots => BaseDeckSlots;
        public double CoinBonusMultiplier => 1.00;
        public bool GoldenSkybladeUnlocked => CollectorCount >= 2;

        /// <summary>静态公开目录：4 大槽位各自对应的免费基础兵种与横向战术变体。</summary>
        public static readonly UnitVariantDef[] AllVariants =
        {
            new()
            {
                SlotKind = "siege",
                VariantId = "default",
                NameZh = "重锤攻城连",
                NameEn = "Siege Hammers",
                ShortZh = "重锤",
                ShortEn = "Hammer",
                CollectorNameZh = "黑曜重锤连",
                RoleSummaryZh = "基础：T3 1盾2重锤，2.45x 破塔 + 震地破甲。",
                TradeoffZh = "标准均衡攻坚配置，拆塔极快但正面怕持续高爆发集火。",
                EffectiveMinTier = 3,
                SoulCoinPrice = 0,
            },
            new()
            {
                SlotKind = "siege",
                VariantId = "bulwark",
                NameZh = "圣殿铁壁卫",
                NameEn = "Bulwark Phalanx",
                ShortZh = "铁壁",
                ShortEn = "Bulwark",
                CollectorNameZh = "暗黑圣殿铁壁模型",
                RoleSummaryZh = "新兵种：T3 2铁壁+1盾卫（90金），正面 120° 免疫 70% 伤害、嘲讽箭塔，固守阵地之王。",
                TradeoffZh = "优：更便宜，正面对射与扛塔无双，能顶着塔火慢慢拆；缺：拆塔慢于重锤、转身慢，怕重锤破甲与骑兵/刺客绕背。",
                EffectiveMinTier = 3,
                SoulCoinPrice = 300,
                PhysicalCode = "TRIPO-BULWARK",
            },
            new()
            {
                SlotKind = "spear",
                VariantId = "default",
                NameZh = "皇家反骑戟阵",
                NameEn = "Royal Halberds",
                ShortZh = "重戟",
                ShortEn = "Halberd",
                CollectorNameZh = "幽冥重戟模型",
                RoleSummaryZh = "基础：T2~T3 长戟方阵，架枪定身敌骑并克制前排突进。",
                TradeoffZh = "点对点反骑极强，但纯物理防线无友军士气增益。",
                EffectiveMinTier = 2,
                SoulCoinPrice = 0,
            },
            new()
            {
                SlotKind = "spear",
                VariantId = "standard_bearer",
                NameZh = "皇家战旗连",
                NameEn = "Standard Guard",
                ShortZh = "战旗",
                ShortEn = "Banner",
                CollectorNameZh = "黄金双翼旗官模型",
                RoleSummaryZh = "新兵种：T2+ 1旗官+2重戟（75金），12码光环稳固全军士气抗溃逃。",
                TradeoffZh = "优：持续团战与守据点士气极稳；缺：旗官一旦先死反扣周围 25 士气。",
                EffectiveMinTier = 2,
                SoulCoinPrice = 300,
                PhysicalCode = "TRIPO-BANNER",
            },
            new()
            {
                SlotKind = "raid",
                VariantId = "default",
                NameZh = "精锐突袭骑士",
                NameEn = "Raider Knights",
                ShortZh = "骑兵",
                ShortEn = "Knight",
                CollectorNameZh = "血契暗黑重骑模型",
                RoleSummaryZh = "基础：T2~T3 刺客+重装骑士，高机动游走抢点与连续切后排。",
                TradeoffZh = "均衡全能，但面对成型铁壁正面与反骑戟阵冲击代价较高。",
                EffectiveMinTier = 2,
                SoulCoinPrice = 0,
            },
            new()
            {
                SlotKind = "raid",
                VariantId = "sapper",
                NameZh = "炼金爆破工兵",
                NameEn = "Alchemist Sappers",
                ShortZh = "爆破",
                ShortEn = "Sapper",
                CollectorNameZh = "秘银爆破手模型",
                RoleSummaryZh = "新兵种：T2+ 2爆破手+1重骑（90金），高移速贴敌自爆 5 码高伤击倒（不伤友军）。",
                TradeoffZh = "优：瞬间炸散铁壁盾阵与密集簇；缺：仅有 30 血极脆，草外易被长弓点杀。",
                EffectiveMinTier = 2,
                SoulCoinPrice = 300,
                PhysicalCode = "TRIPO-SAPPER",
            },
            new()
            {
                SlotKind = "archer",
                VariantId = "default",
                NameZh = "精锐重弩方阵",
                NameEn = "Heavy Crossbows",
                ShortZh = "重弩",
                ShortEn = "XBow",
                CollectorNameZh = "黑铁重弩手模型",
                RoleSummaryZh = "基础：T2~T3 持盾重弩，高破甲齐射兼顾高台防御能力。",
                TradeoffZh = "站桩破甲输出顶尖，但装填慢且被重骑近身后难以脱身。",
                EffectiveMinTier = 2,
                SoulCoinPrice = 0,
            },
            new()
            {
                SlotKind = "archer",
                VariantId = "horsearcher",
                NameZh = "游侠轻骑射手",
                NameEn = "Ranger Horse Archers",
                ShortZh = "骑射",
                ShortEn = "H-Archer",
                CollectorNameZh = "逐风圣骑射手模型",
                RoleSummaryZh = "新兵种：T2+ 2游侠骑射（80金），全图最快风筝游击与边跑边射奇袭。",
                TradeoffZh = "优：风筝爆破手与步锤、全图高速抢占资源据点与草丛游击；缺：人数仅 2 人，破甲逊于重弩且怕枪阵。",
                EffectiveMinTier = 2,
                SoulCoinPrice = 300,
                PhysicalCode = "TRIPO-RANGER",
            },
        };

        public static UnitVariantDef? FindVariant(string variantId)
        {
            for (int i = 0; i < AllVariants.Length; i++)
                if (AllVariants[i].VariantId == variantId) return AllVariants[i];
            return null;
        }

        public static UnitVariantDef FindVariantForSlot(string slotKind, string variantId)
        {
            UnitVariantDef? def = null;
            for (int i = 0; i < AllVariants.Length; i++)
            {
                var v = AllVariants[i];
                if (v.SlotKind != slotKind) continue;
                if (v.VariantId == variantId) return v;
                if (v.IsDefault) def = v;
            }
            return def ?? AllVariants[0];
        }

        public bool IsVariantUnlocked(string variantId)
            => variantId == "default"
            || UnlockedStandard.Contains(variantId)
            || OwnedCollectorModels.Contains(variantId);

        public bool IsWeeklyFree(string variantId) => WeeklyFreeIds.Contains(variantId);

        public bool CanEquipInRanked(string variantId)
            => IsVariantUnlocked(variantId) || IsWeeklyFree(variantId);

        public bool TryUnlockStandardWithCoins(string variantId)
        {
            var def = FindVariant(variantId);
            if (def == null || def.IsDefault) return false;
            if (IsVariantUnlocked(variantId)) return true;
            if (SoulCoins < def.SoulCoinPrice) return false;

            SoulCoins -= def.SoulCoinPrice;
            UnlockedStandard.Add(variantId);
            return true;
        }

        /// <summary>购买棋子模型或实体兑换：免肝直接解锁该横向新兵种 + 开启典藏哥特 3D 模型外观 + 自动升级尊享福利。</summary>
        public bool GrantCollectorModel(string variantId, bool autoEquip = true)
        {
            var def = FindVariant(variantId);
            if (def == null || def.IsDefault) return false;

            OwnedCollectorModels.Add(variantId);
            UnlockedStandard.Add(variantId);
            ActiveLoadout.SetCollectorSkin(def.SlotKind, true);
            if (autoEquip)
                ActiveLoadout.SetVariant(def.SlotKind, variantId);
            ActiveLoadout.GoldenSkyblade = GoldenSkybladeUnlocked;
            return true;
        }

        /// <summary>兑换实体盲盒/棋子编码（如 TRIPO-BULWARK、TRIPO-ALL），打通线下潮玩联动体验。</summary>
        public int RedeemPhysicalModelCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return 0;
            string norm = code.Trim().ToUpperInvariant();
            int granted = 0;
            if (norm == "TRIPO-ALL")
            {
                for (int i = 0; i < AllVariants.Length; i++)
                    if (!AllVariants[i].IsDefault && GrantCollectorModel(AllVariants[i].VariantId, autoEquip: true))
                        granted++;
                return granted;
            }
            for (int i = 0; i < AllVariants.Length; i++)
            {
                var v = AllVariants[i];
                if (!v.IsDefault && v.PhysicalCode == norm && GrantCollectorModel(v.VariantId, autoEquip: true))
                    granted++;
            }
            return granted;
        }

        public bool TryEquip(string slotKind, string variantId)
        {
            if (!CanEquipInRanked(variantId)) return false;
            var v = FindVariantForSlot(slotKind, variantId);
            if (v.VariantId != variantId) return false;
            ActiveLoadout.SetVariant(slotKind, variantId);
            ActiveLoadout.GoldenSkyblade = GoldenSkybladeUnlocked;
            return true;
        }

        /// <summary>战后发放战魂币（全玩家均可攒币免费解锁新兵种；持 ≥2 枚典藏享 +30% 收益加成，绝不影响对局战力）。</summary>
        public int GrantMatchReward(bool won, int brokenTowers, int bossInterrupts)
        {
            int raw = (won ? 120 : 75) + Math.Max(0, brokenTowers) * 15 + Math.Max(0, bossInterrupts) * 25;
            int total = (int)Math.Round(raw * CoinBonusMultiplier);
            SoulCoins += total;
            return total;
        }
    }
}
