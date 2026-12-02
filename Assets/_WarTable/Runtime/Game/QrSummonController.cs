using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace WarTable.Game
{
    /// <summary>
    /// 实体 3D 打印礼盒二维码扫码解锁与 MR 桌面召唤控制器：
    ///   - 解析标准化短链防伪码：https://c.tripo.ai/r/{SKU}-{UUID}-{HMAC4}
    ///   - 维护本地/云端已解锁实体角色藏品记录（含唯一铸造编号 mintNumber）
    ///   - 扫码命中后在桌面触发魔法阵 + 冲天召唤光柱（SocketVfxSystem.PlaySummonPillar），弹出角色实体并播放登场动作
    ///   - 对外暴露 OnQrCodeDecoded 标准入口，PICO CameraPack+ZXing 或手机 H5 云推送只需调用此接口即可驱动完整仪式。
    /// </summary>
    public class QrSummonController : MonoBehaviour
    {
        [Serializable]
        public class HeroSkuEntry
        {
            public string skuId;
            public string displayName;
            public string troopId;
            public GameObject prefab;
            public Color summonColor = new(0.28f, 0.86f, 1f, 1f);
        }

        [Serializable]
        public class UnlockedHeroRecord
        {
            public string skuId;
            public string tokenUid;
            public string mintNumber;
            public string unlockedAt;
        }

        [Serializable]
        class CollectionSave { public List<UnlockedHeroRecord> items = new(); }

        public struct ParsedQr
        {
            public bool valid;
            public string skuId;
            public string tokenUid;
            public string signature;
        }

        [Tooltip("SKU → 英雄模型与召唤主题色映射表（美术导入新 Tripo 礼盒角色后直接填表）")]
        public List<HeroSkuEntry> catalog = new();

        public WarGame game;

        /// <summary>当成功解锁/唤醒一名实体角色时触发（record, isFirstUnlock）。</summary>
        public event Action<UnlockedHeroRecord, bool> OnHeroSummoned;

        readonly List<UnlockedHeroRecord> unlocked = new();
        readonly List<GameObject> activeShowpieces = new();
        string SavePath => Path.Combine(Application.persistentDataPath, "tripo_collection.json");

        public IReadOnlyList<UnlockedHeroRecord> Unlocked => unlocked;

        void Awake() => LoadCollection();

        /// <summary>解析标准防伪二维码短链：https://c.tripo.ai/r/S01H03-9F4K2A8C-7D1E</summary>
        public static ParsedQr ParseQrPayload(string raw)
        {
            var res = new ParsedQr();
            if (string.IsNullOrWhiteSpace(raw)) return res;
            string s = raw.Trim();
            int slash = s.LastIndexOf('/');
            string code = slash >= 0 ? s.Substring(slash + 1) : s;
            var parts = code.Split('-');
            if (parts.Length < 3 || parts[0].Length < 3 || parts[1].Length < 4 || parts[2].Length < 3) return res;
            res.valid = true;
            res.skuId = parts[0].ToUpperInvariant();
            res.tokenUid = parts[1].ToUpperInvariant();
            res.signature = parts[2].ToUpperInvariant();
            return res;
        }

        /// <summary>
        /// 扫码识别统一入口（由 PICO CameraPack+ZXing 解码线程或手机 H5 轮询结果调用）。
        /// </summary>
        public bool OnQrCodeDecoded(string rawPayload, Vector3? worldAnchor = null)
        {
            var qr = ParseQrPayload(rawPayload);
            if (!qr.valid)
            {
                Debug.LogWarning($"[QrSummon] 无效二维码载荷：{rawPayload}");
                return false;
            }
            bool first = !unlocked.Exists(x => x.tokenUid == qr.tokenUid);
            var rec = unlocked.Find(x => x.tokenUid == qr.tokenUid);
            if (rec == null)
            {
                rec = new UnlockedHeroRecord
                {
                    skuId = qr.skuId,
                    tokenUid = qr.tokenUid,
                    mintNumber = $"#{(unlocked.Count + 1):00000}",
                    unlockedAt = DateTime.UtcNow.ToString("o")
                };
                unlocked.Add(rec);
                SaveCollection();
            }

            var pos = worldAnchor ?? (game && game.board ? game.board.position + Vector3.up * 0.02f : Vector3.zero);
            StartCoroutine(SummonSequence(rec, pos, first));
            return true;
        }

        /// <summary>编辑器 / 演示一键模拟扫码（不依赖实体打印件即可测试桌面召唤仪式）。</summary>
        public void SimulateScan(string skuId = "S01H01", Vector3? at = null)
        {
            string fakeCode = $"https://c.tripo.ai/r/{skuId}-{UnityEngine.Random.Range(10000000, 99999999)}-A7F2";
            OnQrCodeDecoded(fakeCode, at);
        }

        IEnumerator SummonSequence(UnlockedHeroRecord rec, Vector3 worldPos, bool isFirstUnlock)
        {
            var entry = catalog.Find(c => string.Equals(c.skuId, rec.skuId, StringComparison.OrdinalIgnoreCase));
            Color col = entry != null ? entry.summonColor : new Color(0.28f, 0.86f, 1f, 1f);
            float scale = game && game.board ? game.board.lossyScale.x / BoardMap.BoardScale : 1f;

            // 1. 桌面展开魔法阵 + 降下召唤光柱
            if (SocketVfxSystem.Instance) SocketVfxSystem.Instance.PlaySummonPillar(worldPos, col, scale * 1.25f, 1.4f);
            if (game && game.sound) game.sound.Cue("horn");
            yield return new WaitForSeconds(0.28f);

            // 2. 实例化英雄实体并带弹性缩放破光登场
            GameObject pf = entry != null ? entry.prefab : null;
            if (!pf && game && game.view) pf = game.view.PrefabFor(Settings.Era, entry != null && !string.IsNullOrEmpty(entry.troopId) ? entry.troopId : "kd_guard");
            if (pf)
            {
                var go = Instantiate(pf, worldPos, Quaternion.identity);
                go.name = $"Summoned_{rec.skuId}_{rec.mintNumber}";
                var rig = go.GetComponent<FigureRig>();
                if (rig)
                {
                    rig.EnsureSockets();
                    if (rig.rider) { rig.rider.Init(); rig.rider.Upper.Play("Victory", fade: 0.1f); rig.rider.Lower.Play("Victory", fade: 0.1f); }
                }
                Vector3 targetScale = Vector3.one * (BoardMap.BoardScale * scale * 1.45f);
                go.transform.localScale = Vector3.one * 0.001f;
                activeShowpieces.Add(go);

                float dur = 0.45f;
                for (float t = 0f; t < dur; t += Time.deltaTime)
                {
                    float u = t / dur;
                    float pop = 1f + 0.18f * Mathf.Sin(u * Mathf.PI) - (1f - u) * (1f - u);
                    go.transform.localScale = targetScale * Mathf.Max(0.01f, pop);
                    if (rig && rig.rider) rig.rider.Tick(Time.deltaTime);
                    yield return null;
                }
                go.transform.localScale = targetScale;
            }

            Debug.Log($"[QrSummon] 召唤完成：{rec.skuId} {rec.mintNumber}（首次解锁={isFirstUnlock}）");
            OnHeroSummoned?.Invoke(rec, isFirstUnlock);
        }

        public void ClearShowpieces()
        {
            foreach (var g in activeShowpieces) if (g) Destroy(g);
            activeShowpieces.Clear();
        }

        void LoadCollection()
        {
            unlocked.Clear();
            if (!File.Exists(SavePath)) return;
            try
            {
                var save = JsonUtility.FromJson<CollectionSave>(File.ReadAllText(SavePath));
                if (save?.items != null) unlocked.AddRange(save.items);
            }
            catch (Exception e) { Debug.LogWarning("[QrSummon] 读取藏品表失败：" + e.Message); }
        }

        void SaveCollection()
        {
            try
            {
                var save = new CollectionSave { items = new List<UnlockedHeroRecord>(unlocked) };
                File.WriteAllText(SavePath, JsonUtility.ToJson(save, true));
            }
            catch (Exception e) { Debug.LogWarning("[QrSummon] 保存藏品表失败：" + e.Message); }
        }
    }
}
