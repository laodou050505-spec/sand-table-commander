using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.Game
{
    /// <summary>
    /// 沙盘静态几何分域合批与阴影裁剪优化器：
    /// 1) 保留动态逻辑与显隐层级（MOBA 单塔完好/废墟组、EraOnly 时代切换、ImmersiveStage.tableOnly、旋转/漂浮物、兵团与特效）；
    /// 2) 对沙盘静态琐碎小件关闭阴影投射，大幅削减 ShadowMap Pass 顶点与 DrawCall；
    /// 3) 在各独立显隐域内按材质+阴影状态安全合并静态网格，将千余散件压缩至数十合批网格，兼顾桌面与 PICO 一体机双目性能。
    /// </summary>
    public static class BoardBatchOptimizer
    {
        const int MaxBucketVertices = 45000;

        static readonly string[] ExcludedRootNames =
        {
            "Armies", "Armies_Preview", "Missiles", "FieldUI", "BoardSigns",
            "BattleHUD", "ConsoleDeck", "OrderRack", "SkyUltimate", "Standards",
            "KingdomStandard", "ClanStandard"
        };

        // 12-09 领导反馈“光影效果要保留、整体还不够”：原表里有 "Prop"（所有布景的上级节点都叫 Props）和 Bush / Tent / Rock / Fence 等，
        // 加上“最长边 < 8.5 码不投影”，沙盘上除了树塔房子几乎全没影子、像贴在地上。现在只关真正扁平 / 细碎 / 特效类的投影。
        static readonly string[] NoShadowKeywords =
        {
            "Cloud", "Floating", "Debris", "Grass", "Flower", "Foam",
            "Water", "Smoke", "Flame", "Badge", "Scatter", "Crop", "Wheat",
            "Plinth", "Sign", "Ember", "Ash", "Decal", "Puddle"
        };

        static readonly string[] KeepShadowKeywords =
        {
            "Tree_Oak", "Tree_Pine", "Tower", "Keep", "Gate",
            "Chapel", "Cottage", "Windmill", "Stronghold", "Castle", "Citadel",
            "Bush", "Tent", "Rock", "Statue", "House", "Hut", "Wagon", "Haystack", "Woodpile",
            "Barrel", "Crate", "Fence", "Palisade", "Stake", "Spike", "Wall", "Merlon", "Cliff", "Arch", "Well"
        };

        static readonly string[] SmallPropLodKeywords =
        {
            "Bush", "Rock", "Crate", "Sandbag", "Lamp", "Spire", "Crystal",
            "Barrier", "Spike", "Woodpile", "Barrel", "Haystack", "Fence", "Sign"
        };

        struct CombineBucketKey : System.IEquatable<CombineBucketKey>
        {
            public Transform domain;
            public Material mat;
            public bool castShadows;
            public bool receiveShadows;

            public bool Equals(CombineBucketKey other)
                => domain == other.domain && mat == other.mat && castShadows == other.castShadows && receiveShadows == other.receiveShadows;

            public override int GetHashCode()
            {
                unchecked
                {
                    int h = domain ? domain.GetHashCode() : 0;
                    h = (h * 397) ^ (mat ? mat.GetHashCode() : 0);
                    h = (h * 397) ^ (castShadows ? 1 : 0);
                    h = (h * 397) ^ (receiveShadows ? 2 : 0);
                    return h;
                }
            }
        }

        struct BucketEntry
        {
            public MeshRenderer sourceRenderer;
            public List<CombineInstance> instances;
            public int vertexCount;
        }

        sealed class BatchMarker : MonoBehaviour { }

        /// <summary>对沙盘执行一次性幂等安全合批与小物件阴影裁剪。</summary>
        public static void Optimize(Transform board, MobaArenaView mobaView, ImmersiveStage stage = null)
        {
            if (!board || board.GetComponent<BatchMarker>()) return;
            board.gameObject.AddComponent<BatchMarker>();

            // 1. 构建绝对不合批节点黑名单（完整保留所有脚本引用与动态物体）
            var blockedTransforms = new HashSet<Transform>();
            var blockedSubtrees = new HashSet<Transform>();
            var domainRoots = new HashSet<Transform> { board };

            foreach (var n in ExcludedRootNames)
            {
                var child = board.Find(n);
                if (child) blockedSubtrees.Add(child);
            }

            if (mobaView)
            {
                if (mobaView.structures != null)
                {
                    foreach (var sv in mobaView.structures)
                    {
                        if (sv == null) continue;
                        if (sv.intactGroup) domainRoots.Add(sv.intactGroup.transform);
                        if (sv.rubbleGroup) domainRoots.Add(sv.rubbleGroup.transform);
                        if (sv.shieldDome) blockedSubtrees.Add(sv.shieldDome.transform);
                        if (sv.hpBarRoot) blockedSubtrees.Add(sv.hpBarRoot);
                        if (sv.turretPivot) blockedSubtrees.Add(sv.turretPivot);
                        if (sv.hitBurst) blockedSubtrees.Add(sv.hitBurst.transform);
                        if (sv.destroyBurst) blockedSubtrees.Add(sv.destroyBurst.transform);
                    }
                }
                if (mobaView.altarBanner) blockedSubtrees.Add(mobaView.altarBanner);
                if (mobaView.altarRingRenderer) blockedTransforms.Add(mobaView.altarRingRenderer.transform);
                if (mobaView.runes != null)
                {
                    foreach (var rv in mobaView.runes)
                        if (rv != null && rv.propGroup) blockedSubtrees.Add(rv.propGroup);
                }
            }

            foreach (var era in board.GetComponentsInChildren<EraOnly>(true))
                domainRoots.Add(era.transform);

            if (stage && stage.tableOnly != null)
            {
                foreach (var go in stage.tableOnly)
                    if (go) domainRoots.Add(go.transform);
            }

            // 隔离 BoardLook 显隐切换件（如写实模式下隐藏的悬崖飞瀑 MainCliffWaterfall），防止合批进激活父域复活穿模
            var boardLook = board.GetComponent<BoardLook>();
            if (boardLook)
            {
                if (boardLook.cartoonOnly != null)
                    foreach (var go in boardLook.cartoonOnly)
                        if (go) blockedSubtrees.Add(go.transform);
                if (boardLook.grimOnly != null)
                    foreach (var go in boardLook.grimOnly)
                        if (go) blockedSubtrees.Add(go.transform);
            }

            // 带动态/自定义/物理组件的子树或节点跳过合批；静态 LODGroup 仅跳过网格合并，照常参与阴影裁剪与 LOD 优化
            var lodNoCombineSubtrees = new HashSet<Transform>();
            var mobaCoreSubtrees = new HashSet<Transform>();
            if (mobaView && mobaView.structures != null)
            {
                foreach (var sv in mobaView.structures)
                {
                    if (sv == null) continue;
                    if (sv.intactGroup) mobaCoreSubtrees.Add(sv.intactGroup.transform);
                    if (sv.rubbleGroup) mobaCoreSubtrees.Add(sv.rubbleGroup.transform);
                }
            }
            var fortress = board.Find("SiegeFortress");
            if (fortress) blockedSubtrees.Add(fortress);
            var mobaArenaRoot = board.Find("MobaArena");
            if (mobaArenaRoot)
            {
                // Keep the altar and walls under the arena when batching. They go away on expedition maps.
                mobaCoreSubtrees.Add(mobaArenaRoot);
                domainRoots.Add(mobaArenaRoot);
            }

            MarkSubtreeBlocked<SkinnedMeshRenderer>(board, blockedSubtrees);
            MarkSubtreeBlocked<Animator>(board, blockedSubtrees);
            MarkSubtreeBlocked<ParticleSystem>(board, blockedSubtrees);
            MarkSubtreeBlocked<LODGroup>(board, lodNoCombineSubtrees);
            MarkSubtreeBlocked<Canvas>(board, blockedSubtrees);
            MarkSubtreeBlocked<Spin>(board, blockedSubtrees);
            MarkSubtreeBlocked<FloatingBob>(board, blockedSubtrees);
            MarkSubtreeBlocked<BirdFlock>(board, blockedSubtrees);
            MarkSubtreeBlocked<DroneFlock>(board, blockedSubtrees);
            MarkSubtreeBlocked<EraLook>(board, blockedSubtrees);
            MarkSubtreeBlocked<HoverMount>(board, blockedSubtrees);
            MarkSubtreeBlocked<AudioSource>(board, blockedSubtrees);
            MarkTransformsBlocked<MeshCollider>(board, blockedTransforms);

            // 2. 扫描全沙盘静态散件：关闭地形自身阴影投射、开启材质 GPU Instancing、裁剪琐碎小件阴影 & 分组进安全合批域
            var allFilters = board.GetComponentsInChildren<MeshFilter>(true);
            var buckets = new Dictionary<CombineBucketKey, List<BucketEntry>>();
            var skippedRenderers = new HashSet<MeshRenderer>();
            var instancedMats = new HashSet<Material>();
            int shadowsDisabled = 0;

            // 先关闭高面数地形自身投射阴影（保留接收阴影，直接消除每帧 ShadowMap Pass 的 11.35 万三角面）
            var terrainTr = board.Find("Terrain");
            if (terrainTr)
            {
                var tmr = terrainTr.GetComponent<MeshRenderer>();
                if (tmr && tmr.shadowCastingMode != ShadowCastingMode.Off)
                {
                    tmr.shadowCastingMode = ShadowCastingMode.Off;
                    tmr.receiveShadows = true;
                    shadowsDisabled++;
                }
            }

            foreach (var mr in board.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!mr) continue;
                var smats = mr.sharedMaterials;
                for (int mi = 0; mi < smats.Length; mi++)
                {
                    var m = smats[mi];
                    if (m && !m.enableInstancing)
                    {
                        m.enableInstancing = true;
                        instancedMats.Add(m);
                    }
                }
            }

            foreach (var mf in allFilters)
            {
                if (!mf || !mf.sharedMesh) continue;
                var mr = mf.GetComponent<MeshRenderer>();
                if (!mr || !mr.enabled) continue;
                var tr = mf.transform;
                if (tr.name.StartsWith("_Batch_")) continue;

                // 地形网格可能因挂有 MeshCollider 或名字匹配再次被扫到，确保仅关闭阴影投射且保留接收阴影
                if (tr.name == "Terrain" || (mf.sharedMesh && mf.sharedMesh.name.IndexOf("Terrain", System.StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    if (mr.shadowCastingMode != ShadowCastingMode.Off)
                    {
                        mr.shadowCastingMode = ShadowCastingMode.Off;
                        shadowsDisabled++;
                    }
                    mr.receiveShadows = true;
                    continue;
                }

                // 若落在完全排除子树（如 Armies、巨弩炮塔、补给营、战旗等）则不合批、不改阴影
                if (IsInSubtree(tr, blockedSubtrees, board)) continue;

                // 小配件阴影裁剪（对含 LODGroup 的静态 P2 道具同样生效，大幅削减 ShadowMap Pass）
                if (mr.shadowCastingMode != ShadowCastingMode.Off && ShouldDisableShadow(mf, mr, board))
                {
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    shadowsDisabled++;
                }

                // 带 LODGroup 的静态布景保持 LOD 多层级，不做 CPU 静态合并，交由 Instancing + LOD 分流提速
                if (IsInSubtree(tr, lodNoCombineSubtrees, board)) continue;

                if (blockedTransforms.Contains(tr) || mr.HasPropertyBlock()) continue;
                var mesh = mf.sharedMesh;
                if (!mesh.isReadable) continue;

                var mats = mr.sharedMaterials;
                int subCnt = Mathf.Min(mesh.subMeshCount, mats.Length);
                if (subCnt <= 0) continue;

                bool allSubValid = true;
                for (int si = 0; si < subCnt; si++)
                {
                    if (!mats[si]) { allSubValid = false; break; }
                }
                if (!allSubValid) continue;

                Transform domain = FindNearestDomain(tr, domainRoots, board);
                if (HasInactiveBeforeDomain(tr, domain)) continue;
                bool cast = mr.shadowCastingMode != ShadowCastingMode.Off;
                bool recv = mr.receiveShadows;
                Matrix4x4 mtx = domain.worldToLocalMatrix * tr.localToWorldMatrix;

                for (int si = 0; si < subCnt; si++)
                {
                    var key = new CombineBucketKey { domain = domain, mat = mats[si], castShadows = cast, receiveShadows = recv };
                    if (!buckets.TryGetValue(key, out var list))
                    {
                        list = new List<BucketEntry>();
                        buckets[key] = list;
                    }
                    list.Add(new BucketEntry
                    {
                        sourceRenderer = mr,
                        vertexCount = mesh.vertexCount,
                        instances = new List<CombineInstance>(1)
                        {
                            new CombineInstance { mesh = mesh, subMeshIndex = si, transform = mtx }
                        }
                    });
                }
            }

            // 3. 仅对同桶内 >= 2 个图元执行合并；单个独立网格保持原样，不增加额外对象
            int mergedSources = 0;
            int combinedMeshes = 0;
            var disabledRenderers = new HashSet<MeshRenderer>();

            // 先检查哪些散件可以安全关闭原 Renderer（所有 submesh 均属于 >=2 项合批桶）
            var bucketValidCounts = new Dictionary<MeshRenderer, int>();
            foreach (var kv in buckets)
            {
                if (kv.Value.Count < 2) continue;
                foreach (var entry in kv.Value)
                {
                    bucketValidCounts.TryGetValue(entry.sourceRenderer, out int c);
                    bucketValidCounts[entry.sourceRenderer] = c + 1;
                }
            }
            foreach (var kv in buckets)
            {
                if (kv.Value.Count < 2) continue;
                foreach (var entry in kv.Value)
                {
                    var sr = entry.sourceRenderer;
                    int needSubs = sr.GetComponent<MeshFilter>().sharedMesh.subMeshCount;
                    if (!bucketValidCounts.TryGetValue(sr, out int gotSubs) || gotSubs < needSubs)
                        skippedRenderers.Add(sr);
                }
            }

            foreach (var kv in buckets)
            {
                var entries = kv.Value;
                if (entries.Count < 2) continue;

                var batchList = new List<CombineInstance>(entries.Count);
                int curVerts = 0;
                int partIdx = 0;

                void FlushBatch()
                {
                    if (batchList.Count == 0) return;
                    var comb = new Mesh { name = $"Batch_{kv.Key.domain.name}_{kv.Key.mat.name}_{partIdx++}" };
                    if (curVerts > 65000) comb.indexFormat = IndexFormat.UInt32;
                    comb.CombineMeshes(batchList.ToArray(), true, true);
                    if (kv.Key.mat.name == "M_Tufts") SimplifyBlades(comb);
                    comb.RecalculateBounds();
                    comb.UploadMeshData(true);

                    var go = new GameObject($"_Batch_{kv.Key.mat.name}_{combinedMeshes}");
                    go.transform.SetParent(kv.Key.domain, false);
                    go.layer = kv.Key.domain.gameObject.layer;
                    go.AddComponent<MeshFilter>().sharedMesh = comb;
                    var nmr = go.AddComponent<MeshRenderer>();
                    nmr.sharedMaterial = kv.Key.mat;
                    nmr.shadowCastingMode = kv.Key.castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    nmr.receiveShadows = kv.Key.receiveShadows;
                    nmr.lightProbeUsage = LightProbeUsage.Off;
                    nmr.reflectionProbeUsage = ReflectionProbeUsage.Off;

                    combinedMeshes++;
                    batchList.Clear();
                    curVerts = 0;
                }

                foreach (var entry in entries)
                {
                    if (skippedRenderers.Contains(entry.sourceRenderer)) continue;
                    if (curVerts > 0 && curVerts + entry.vertexCount > MaxBucketVertices)
                        FlushBatch();

                    batchList.AddRange(entry.instances);
                    curVerts += entry.vertexCount;
                    if (disabledRenderers.Add(entry.sourceRenderer))
                        mergedSources++;
                    entry.sourceRenderer.enabled = false;
                }
                FlushBatch();
            }

            // 4. 温和限流常驻装饰粒子（火把/烟雾/水雾/落叶），保护塔防爆发等战斗特效
            var fxProtectRoots = new HashSet<Transform>();
            foreach (var en in new[] { "Armies", "Armies_Preview", "Missiles", "SkyUltimate", "HitFx" })
            {
                var c = board.Find(en);
                if (c) fxProtectRoots.Add(c);
            }
            if (mobaView && mobaView.structures != null)
            {
                foreach (var sv in mobaView.structures)
                {
                    if (sv == null) continue;
                    if (sv.hitBurst) fxProtectRoots.Add(sv.hitBurst.transform);
                    if (sv.destroyBurst) fxProtectRoots.Add(sv.destroyBurst.transform);
                }
            }

            int throttledParticles = 0;
            foreach (var ps in board.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (!ps) continue;
                string pn = ps.name;
                bool isAmbientFx = pn.IndexOf("Flame", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || pn.IndexOf("Smoke", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || pn.IndexOf("Mist", System.StringComparison.OrdinalIgnoreCase) >= 0
                    || pn.IndexOf("Leaves", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isAmbientFx || IsInSubtree(ps.transform, fxProtectRoots, board)) continue;
                var main = ps.main;
                if (!main.playOnAwake) continue;
                main.maxParticles = Mathf.Max(8, Mathf.RoundToInt(main.maxParticles * 0.55f));
                var emission = ps.emission;
                emission.rateOverTimeMultiplier *= 0.55f;
                throttledParticles++;
            }

            // 5. P2 静态布景 LODGroup 智能降面分流 & 关闭远景云朵阴影
            int lodTuned = 0;
            foreach (var lg in board.GetComponentsInChildren<LODGroup>(true))
            {
                if (!lg) continue;
                var lt = lg.transform;
                if (IsInSubtree(lt, blockedSubtrees, board) || IsInSubtree(lt, mobaCoreSubtrees, board)) continue;
                int cnt = lg.lodCount;
                if (cnt < 2) continue;

                var lods = lg.GetLODs();
                bool isSmallProp = HasAnyKeyword(lt.name, SmallPropLodKeywords);
                if (isSmallProp && cnt >= 3)
                {
                    for (int li = 0; li < cnt - 1; li++)
                    {
                        float h = Mathf.Min(0.48f, lods[li].screenRelativeTransitionHeight * 2.1f);
                        if (li > 0 && h >= lods[li - 1].screenRelativeTransitionHeight)
                            h = Mathf.Max(0.001f, lods[li - 1].screenRelativeTransitionHeight - 0.01f);
                        lods[li].screenRelativeTransitionHeight = h;
                    }
                    if (lods[cnt - 1].screenRelativeTransitionHeight >= lods[cnt - 2].screenRelativeTransitionHeight)
                        lods[cnt - 1].screenRelativeTransitionHeight = Mathf.Max(0.0002f, lods[cnt - 2].screenRelativeTransitionHeight * 0.25f);
                    lg.SetLODs(lods);
                    lodTuned++;
                }
                else
                {
                    float h0 = Mathf.Min(0.38f, lods[0].screenRelativeTransitionHeight * 1.45f);
                    if (h0 <= lods[1].screenRelativeTransitionHeight)
                        h0 = Mathf.Min(0.45f, lods[1].screenRelativeTransitionHeight + 0.05f);
                    lods[0].screenRelativeTransitionHeight = h0;
                    lg.SetLODs(lods);
                    lodTuned++;
                }
            }

            // 关闭 PreviewOnly/Clouds 云朵的投影与接收阴影，减少天空背景无效阴影开销
            var scene = board.gameObject.scene;
            if (scene.IsValid())
            {
                foreach (var rootGo in scene.GetRootGameObjects())
                {
                    if (!rootGo || rootGo.name != "PreviewOnly") continue;
                    var clouds = rootGo.transform.Find("Clouds");
                    if (!clouds) break;
                    foreach (var cmr in clouds.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        if (!cmr) continue;
                        if (cmr.shadowCastingMode != ShadowCastingMode.Off)
                        {
                            cmr.shadowCastingMode = ShadowCastingMode.Off;
                            shadowsDisabled++;
                        }
                        cmr.receiveShadows = false;
                    }
                    break;
                }
            }

            Debug.Log($"[BoardBatchOptimizer] 静态合批完成: 合并散件={mergedSources} -> 合并网格={combinedMeshes}, 关阴影={shadowsDisabled}, 调优P2_LOD={lodTuned}, 节流粒子={throttledParticles}, 启用Instancing材质={instancedMats.Count}");
        }

        // ScatterBuilder emits a five-vertex strip per blade. At table size the midrib
        // is subpixel. Keep each blade's position, base width, direction and tip colour.
        static void SimplifyBlades(Mesh mesh)
        {
            var indices = mesh.triangles;
            int write = 0;
            for (int i = 0; i < indices.Length; i += 3)
            {
                int v = indices[i];
                if (i + 8 < indices.Length && indices[i+1] == v+1 && indices[i+2] == v+2 &&
                    indices[i+3] == v && indices[i+4] == v+2 && indices[i+5] == v+3 &&
                    indices[i+6] == v+3 && indices[i+7] == v+2 && indices[i+8] == v+4)
                {
                    indices[write++] = v;
                    indices[write++] = v+1;
                    indices[write++] = v+4;
                    i += 6;
                }
                else
                {
                    indices[write++] = v;
                    indices[write++] = indices[i+1];
                    indices[write++] = indices[i+2];
                }
            }
            mesh.SetTriangles(indices, 0, write, 0, false);
        }

        static void MarkSubtreeBlocked<T>(Transform root, HashSet<Transform> set) where T : Component
        {
            foreach (var c in root.GetComponentsInChildren<T>(true))
                if (c) set.Add(c.transform);
        }

        static void MarkTransformsBlocked<T>(Transform root, HashSet<Transform> set) where T : Component
        {
            foreach (var c in root.GetComponentsInChildren<T>(true))
                if (c) set.Add(c.transform);
        }

        static bool IsInSubtree(Transform tr, HashSet<Transform> subtrees, Transform stopAt)
        {
            var cur = tr;
            while (cur)
            {
                if (subtrees.Contains(cur)) return true;
                if (cur == stopAt) break;
                cur = cur.parent;
            }
            return false;
        }

        static Transform FindNearestDomain(Transform tr, HashSet<Transform> domains, Transform fallback)
        {
            var cur = tr;
            while (cur)
            {
                if (domains.Contains(cur)) return cur;
                if (cur == fallback) break;
                cur = cur.parent;
            }
            return fallback;
        }

        /// <summary>检查物体到所属显隐域之间是否存在未激活节点，防止把写实模式下已关闭的布景或飞瀑强行合并进激活父域网格。</summary>
        static bool HasInactiveBeforeDomain(Transform tr, Transform domain)
        {
            var cur = tr;
            while (cur && cur != domain)
            {
                if (!cur.gameObject.activeSelf) return true;
                cur = cur.parent;
            }
            return false;
        }

        static bool HasAnyKeyword(string text, string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var kw in keywords)
                if (text.IndexOf(kw, System.StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            return false;
        }

        static bool ShouldDisableShadow(MeshFilter mf, MeshRenderer mr, Transform board)
        {
            Vector3 sz = mf.sharedMesh.bounds.size;
            Vector3 ls = mf.transform.lossyScale;
            float maxDim = Mathf.Max(Mathf.Abs(sz.x * ls.x), Mathf.Max(Mathf.Abs(sz.y * ls.y), Mathf.Abs(sz.z * ls.z)));

            bool hitKeep = false;
            bool hitNoShadow = false;
            var cur = mf.transform;
            int depth = 0;
            while (cur && cur != board && depth < 5)
            {
                if (HasAnyKeyword(cur.name, KeepShadowKeywords)) { hitKeep = true; break; }
                if (HasAnyKeyword(cur.name, NoShadowKeywords)) hitNoShadow = true;
                cur = cur.parent;
                depth++;
            }

            // 沙盘本地 1 码 = 1 cm（开局时沙盘是原始尺寸）：保留类短于 0.5 码、其余短于 1.2 码才关（碎石子、小装饰）
            if (hitKeep) return maxDim < 0.005f;
            if (hitNoShadow) return true;
            return maxDim < 0.012f;
        }
    }
}
