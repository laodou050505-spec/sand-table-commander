using UnityEngine;
using WarTable.Sim;

namespace WarTable.Game
{
    /// <summary>
    /// 轻 RTS 收藏与商业化本地存储桥接器（PlayerPrefs）：
    /// 负责持久化免费战魂铸币、已解锁标准新兵种、已购典藏棋子模型集合及 4 槽当前战阵配置。
    /// </summary>
    public static class RtsProfileStore
    {
        const string KeyCoins = "wartable.rts.soulcoins";
        const string KeyStdUnlocked = "wartable.rts.std_unlocked";
        const string KeyCollectors = "wartable.rts.collector_models";
        const string KeyLoadoutVariants = "wartable.rts.loadout_variants";
        const string KeyLoadoutSkins = "wartable.rts.loadout_skins";

        static RtsCollectionProfile cached;

        public static RtsCollectionProfile Current => cached ??= Load();

        public static RtsCollectionProfile Load()
        {
            var p = new RtsCollectionProfile();
            if (PlayerPrefs.HasKey(KeyCoins))
                p.SoulCoins = Mathf.Max(0, PlayerPrefs.GetInt(KeyCoins, RtsCollectionProfile.DefaultSoulCoins));

            foreach (var id in SplitCsv(PlayerPrefs.GetString(KeyStdUnlocked, "")))
                p.UnlockedStandard.Add(id);

            foreach (var id in SplitCsv(PlayerPrefs.GetString(KeyCollectors, "")))
            {
                p.OwnedCollectorModels.Add(id);
                p.UnlockedStandard.Add(id);
            }

            foreach (var pair in SplitCsv(PlayerPrefs.GetString(KeyLoadoutVariants, "")))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string slot = pair.Substring(0, eq);
                string vid = pair.Substring(eq + 1);
                if (p.CanEquipInRanked(vid)) p.ActiveLoadout.SetVariant(slot, vid);
            }

            foreach (var slot in SplitCsv(PlayerPrefs.GetString(KeyLoadoutSkins, "")))
            {
                bool hasAnyCollectorForSlot = false;
                foreach (var v in RtsCollectionProfile.AllVariants)
                {
                    if (v.SlotKind == slot && !v.IsDefault && p.OwnedCollectorModels.Contains(v.VariantId))
                    { hasAnyCollectorForSlot = true; break; }
                }
                if (hasAnyCollectorForSlot) p.ActiveLoadout.SetCollectorSkin(slot, true);
            }

            p.ActiveLoadout.GoldenSkyblade = p.GoldenSkybladeUnlocked;
            cached = p;
            return p;
        }

        public static void Save()
        {
            var p = Current;
            PlayerPrefs.SetInt(KeyCoins, p.SoulCoins);
            PlayerPrefs.SetString(KeyStdUnlocked, string.Join(",", p.UnlockedStandard));
            PlayerPrefs.SetString(KeyCollectors, string.Join(",", p.OwnedCollectorModels));

            var vPairs = new string[4];
            string[] slots = { "siege", "spear", "raid", "archer" };
            var skinList = new System.Collections.Generic.List<string>();
            for (int i = 0; i < slots.Length; i++)
            {
                string s = slots[i];
                vPairs[i] = $"{s}={p.ActiveLoadout.GetVariant(s)}";
                if (p.ActiveLoadout.HasCollectorSkinForSlot(s)) skinList.Add(s);
            }
            PlayerPrefs.SetString(KeyLoadoutVariants, string.Join(",", vPairs));
            PlayerPrefs.SetString(KeyLoadoutSkins, string.Join(",", skinList));
            PlayerPrefs.Save();
        }

        /// <summary>将收藏重置为纯净新账号状态（默认 320 战魂币 + 周免 2 变体，无付费道具，供新手盲测与公平性测试用）。</summary>
        public static void ResetToFreshPlayer()
        {
            PlayerPrefs.DeleteKey(KeyCoins);
            PlayerPrefs.DeleteKey(KeyStdUnlocked);
            PlayerPrefs.DeleteKey(KeyCollectors);
            PlayerPrefs.DeleteKey(KeyLoadoutVariants);
            PlayerPrefs.DeleteKey(KeyLoadoutSkins);
            PlayerPrefs.Save();
            cached = new RtsCollectionProfile();
            Save();
        }

        static string[] SplitCsv(string s)
            => string.IsNullOrEmpty(s) ? System.Array.Empty<string>() : s.Split(',');
    }
}
