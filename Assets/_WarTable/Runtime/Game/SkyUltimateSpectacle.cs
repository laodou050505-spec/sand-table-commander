using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace WarTable.Game
{
    /// <summary>
    /// 4A「桌顶高空破界大招」纯视觉演出切片：
    ///   1. 在沙盘上空约 0.58 m（随沙盘缩放自适应、绝不穿天花板）撕开双层反旋奇幻魔法阵；
    ///   2. 降下内外双层鎏金 / 奥术天剑光柱直贯沙盘目标点，激起双环冲击波与 14 颗冲天碎晶；
    ///   3. 沙盘本体微幅 3mm 高频震动（绝不晃动玩家主相机），完美适配 MR 客厅防晕铁律与 Single-Pass Stereo。
    /// </summary>
    public class SkyUltimateSpectacle : MonoBehaviour
    {
        const float Duration = 2.6f;

        Transform boardRoot;
        Vector3 boardRestLocalPos;
        bool hasBoardRest;

        GameObject rootGo;
        Transform rig, outerCircle, innerStar, portalCore, beamOuter, beamCore, groundRing1, groundRing2;
        readonly List<Transform> shards = new();
        readonly List<Vector3> shardDirs = new();

        Material addMat;
        MaterialPropertyBlock mpb;
        readonly List<MeshRenderer> glowRenderers = new();
        readonly List<LineRenderer> ringRenderers = new();

        float elapsed = -1f;
        float shakeLeft, shakeDur, shakeAmp;
        Color primaryCol = new(0.24f, 0.85f, 1.0f, 1f);
        Color accentCol = new(1.0f, 0.84f, 0.28f, 1f);
        bool playing;

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        /// <summary>触发破塔/震地防晕微震（仅晃沙盘本体几毫米，严格共用 boardRestLocalPos，不与天剑冲突）。</summary>
        public void PulseBoardShake(Transform board, float duration = 0.35f, float amplitude = 0.0032f)
        {
            if (!board) return;
            if (!hasBoardRest || boardRoot != board)
            {
                if (boardRoot && hasBoardRest) boardRoot.localPosition = boardRestLocalPos;
                boardRoot = board;
                boardRestLocalPos = board.localPosition;
                hasBoardRest = true;
            }
            shakeDur = Mathf.Max(0.05f, duration);
            shakeLeft = Mathf.Max(shakeLeft, shakeDur);
            shakeAmp = Mathf.Max(shakeAmp, amplitude);
        }

        /// <summary>按沙盘坐标（相对 boardRoot 的本地点，默认中心）触发一次 2.6 秒高空破界大招演示。</summary>
        public void Trigger(Transform board, Vector3 localTarget = default, bool allyBlue = true)
        {
            if (!board) return;
            Prepare(board, localTarget, allyBlue);
            elapsed = 0f;
            shakeLeft = 0f;
            playing = true;
            ApplyProgress(0f);
        }

        /// <summary>供编辑器截图直接定格高潮帧（如 progress01 = 0.42f 表示天柱贯地 + 冲击波全开）。</summary>
        public void PreviewStaticAt(Transform board, float progress01, bool allyBlue = true, Vector3 localTarget = default)
        {
            if (!board) return;
            Prepare(board, localTarget, allyBlue);
            playing = false;
            elapsed = -1f;
            ApplyProgress(Mathf.Clamp01(progress01));
        }

        /// <summary>清理或隐藏演示节点并确保沙盘位置精确还原。</summary>
        public void HideAndReset()
        {
            playing = false;
            elapsed = -1f;
            shakeLeft = 0f;
            if (boardRoot && hasBoardRest)
            {
                boardRoot.localPosition = boardRestLocalPos;
                hasBoardRest = false;
            }
            if (rootGo) rootGo.SetActive(false);
        }

        void Update()
        {
            bool anyShake = shakeLeft > 0f;
            if (anyShake) shakeLeft = Mathf.Max(0f, shakeLeft - Time.deltaTime);

            if (playing && elapsed >= 0f)
            {
                elapsed += Time.deltaTime;
                float u = elapsed / Duration;
                if (u >= 1f)
                {
                    HideAndReset();
                    return;
                }
                ApplyProgress(u);

                // 命中瞬间仅轻轻晃动沙盘本体 3mm，绝对不晃玩家视角
                if (boardRoot && hasBoardRest)
                {
                    if (u >= 0.29f && u <= 0.56f)
                    {
                        float s = (1f - (u - 0.29f) / 0.27f) * 0.0032f;
                        boardRoot.localPosition = boardRestLocalPos + new Vector3(
                            Mathf.Sin(elapsed * 78f) * s * 0.45f,
                            Mathf.Cos(elapsed * 95f) * s,
                            Mathf.Cos(elapsed * 66f) * s * 0.45f);
                    }
                    else if (!anyShake)
                    {
                        boardRoot.localPosition = boardRestLocalPos;
                    }
                }
            }

            if (anyShake && boardRoot && hasBoardRest && (!playing || elapsed < 0f || elapsed / Duration < 0.29f || elapsed / Duration > 0.56f))
            {
                if (shakeLeft <= 0f)
                {
                    shakeAmp = 0f;
                    boardRoot.localPosition = boardRestLocalPos;
                }
                else
                {
                    float s = (shakeLeft / Mathf.Max(0.01f, shakeDur)) * shakeAmp;
                    float t = Time.unscaledTime;
                    boardRoot.localPosition = boardRestLocalPos + new Vector3(
                        Mathf.Sin(t * 72f) * s * 0.45f,
                        Mathf.Cos(t * 88f) * s,
                        Mathf.Cos(t * 64f) * s * 0.45f);
                }
            }
        }

        void OnDestroy()
        {
            if (boardRoot && hasBoardRest) boardRoot.localPosition = boardRestLocalPos;
            if (rootGo) DestroyImmediate(rootGo);
            if (addMat) DestroyImmediate(addMat);
        }

        void Prepare(Transform board, Vector3 localTarget, bool allyBlue)
        {
            if (boardRoot && hasBoardRest && boardRoot != board) boardRoot.localPosition = boardRestLocalPos;
            boardRoot = board;
            boardRestLocalPos = board.localPosition;
            hasBoardRest = true;

            primaryCol = allyBlue ? new Color(0.22f, 0.86f, 1.0f, 1f) : new Color(1.0f, 0.38f, 0.16f, 1f);
            accentCol = allyBlue ? new Color(1.0f, 0.84f, 0.30f, 1f) : new Color(1.0f, 0.72f, 0.22f, 1f);

            BuildIfNeeded();
            rootGo.transform.SetParent(board, false);
            // 本地坐标系（受 board.localScale 缩放：在 BoardScale = 1 时即真实米）
            float invScale = board.lossyScale.x > 1e-4f ? (BoardMap.BoardScale / board.lossyScale.x) : 1f;
            float localH = 0.012f;
            Vector3 p = localTarget == default ? new Vector3(0f, localH, 0.02f) : localTarget + Vector3.up * localH;
            rootGo.transform.localPosition = p;
            rootGo.transform.localRotation = Quaternion.identity;
            rootGo.transform.localScale = Vector3.one * invScale;
            rootGo.SetActive(true);
        }

        void BuildIfNeeded()
        {
            if (rootGo) return;

            var sh = Shader.Find("WarTable/SoftParticle");
            addMat = new Material(sh ? sh : Shader.Find("Universal Render Pipeline/Unlit")) { name = "M_SkyUltimateAdd" };
            if (addMat.HasProperty("_SrcBlend")) addMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (addMat.HasProperty("_DstBlend")) addMat.SetFloat("_DstBlend", (float)BlendMode.One);
            addMat.SetTexture("_MainTex", CreateSoftGlowTex());
            mpb = new MaterialPropertyBlock();

            rootGo = new GameObject("SkyUltimateSpectacleRoot");
            rig = rootGo.transform;

            const float SkyH = 0.41f; // 沙盘表面上方 41 cm（桌面座位视角下完整展现高空法阵而不被画面上缘裁切）

            // 高空外环魔法阵
            outerCircle = new GameObject("SkyOuterCircle").transform;
            outerCircle.SetParent(rig, false);
            outerCircle.localPosition = new Vector3(0f, SkyH, 0f);
            AddMagicRing(outerCircle, 0.21f, 0.0095f, 48, primaryCol);
            AddMagicRing(outerCircle, 0.178f, 0.0055f, 48, accentCol);
            AddStarLines(outerCircle, 0.21f, 0.115f, 8, 0.005f, accentCol);

            // 高空内星阵
            innerStar = new GameObject("SkyInnerStar").transform;
            innerStar.SetParent(rig, false);
            innerStar.localPosition = new Vector3(0f, SkyH - 0.014f, 0f);
            AddPolygonRing(innerStar, 0.135f, 6, 0.007f, accentCol, 0f);
            AddPolygonRing(innerStar, 0.135f, 6, 0.005f, primaryCol, 30f);

            // 高空聚能星核（精致光核，不遮挡魔法阵线条）
            portalCore = CreatePrim(PrimitiveType.Sphere, "PortalCore", rig, new Vector3(0f, SkyH - 0.015f, 0f), Vector3.one * 0.064f);

            // 垂直破界圣光柱（从 SkyH 贯落 y = 0）
            beamOuter = CreatePrim(PrimitiveType.Cylinder, "BeamOuter", rig, new Vector3(0f, SkyH * 0.5f, 0f), new Vector3(0.086f, SkyH * 0.5f, 0.086f));
            beamCore = CreatePrim(PrimitiveType.Cylinder, "BeamCore", rig, new Vector3(0f, SkyH * 0.5f, 0f), new Vector3(0.030f, SkyH * 0.5f, 0.030f));

            // 地面双层扩散冲击波与魔法阵印记
            groundRing1 = new GameObject("GroundShock1").transform;
            groundRing1.SetParent(rig, false);
            groundRing1.localPosition = Vector3.up * 0.004f;
            AddMagicRing(groundRing1, 0.22f, 0.015f, 48, accentCol);

            groundRing2 = new GameObject("GroundShock2").transform;
            groundRing2.SetParent(rig, false);
            groundRing2.localPosition = Vector3.up * 0.006f;
            AddMagicRing(groundRing2, 0.28f, 0.011f, 48, primaryCol);
            AddPolygonRing(groundRing2, 0.19f, 8, 0.0065f, primaryCol, 0f);

            // 14 颗冲天星芒几何碎晶
            shards.Clear();
            shardDirs.Clear();
            for (int i = 0; i < 14; i++)
            {
                float a = i * (Mathf.PI * 2f / 14f);
                var dir = new Vector3(Mathf.Cos(a) * 0.55f, 0.85f + (i % 3) * 0.25f, Mathf.Sin(a) * 0.55f).normalized;
                shardDirs.Add(dir);
                var shGo = CreatePrim(PrimitiveType.Cube, "Shard" + i, rig, Vector3.zero, new Vector3(0.014f, 0.042f, 0.014f));
                shGo.localRotation = Quaternion.LookRotation(dir) * Quaternion.Euler(45f, 0f, 45f);
                shards.Add(shGo);
            }
        }

        void ApplyProgress(float u)
        {
            if (!rootGo) return;

            // 1. 高空双魔法阵展开与旋转
            float portalFade = u < 0.18f ? Mathf.SmoothStep(0f, 1f, u / 0.18f) : u > 0.78f ? Mathf.SmoothStep(1f, 0f, (u - 0.78f) / 0.22f) : 1f;
            float portalScale = Mathf.Lerp(0.25f, 1.05f, Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, u / 0.26f)));
            outerCircle.localScale = Vector3.one * portalScale;
            innerStar.localScale = Vector3.one * (portalScale * 1.02f);
            outerCircle.localRotation = Quaternion.Euler(0f, u * 165f, 0f);
            innerStar.localRotation = Quaternion.Euler(0f, -u * 280f, 0f);

            float coreS = portalFade * (u >= 0.28f && u <= 0.55f ? 1.35f : 0.90f) * 0.064f;
            portalCore.localScale = Vector3.one * coreS;
            SetGlow(portalCore.GetComponent<MeshRenderer>(), Color.Lerp(primaryCol, accentCol, 0.35f) * (0.95f * portalFade));

            // 2. 破界圣剑光柱（u=0.25 开始降落，u=0.35~0.55 最粗亮，u=0.72 消退）
            float beamActive = u < 0.24f ? 0f : u < 0.34f ? (u - 0.24f) / 0.10f : u < 0.54f ? 1f : Mathf.Clamp01(1f - (u - 0.54f) / 0.24f);
            bool showBeam = beamActive > 0.01f;
            beamOuter.gameObject.SetActive(showBeam);
            beamCore.gameObject.SetActive(showBeam);
            if (showBeam)
            {
                float wPulse = 0.88f + 0.22f * Mathf.Sin(u * 38f);
                const float midY = 0.41f * 0.5f;
                float dropY = u < 0.32f ? Mathf.Lerp(0.41f, midY, (u - 0.24f) / 0.08f) : midY;
                float halfH = u < 0.32f ? Mathf.Lerp(0.02f, midY, (u - 0.24f) / 0.08f) : midY;
                beamOuter.localPosition = new Vector3(0f, dropY, 0f);
                beamCore.localPosition = new Vector3(0f, dropY, 0f);
                beamOuter.localScale = new Vector3(0.086f * beamActive * wPulse, halfH, 0.086f * beamActive * wPulse);
                beamCore.localScale = new Vector3(0.030f * beamActive * wPulse, halfH, 0.030f * beamActive * wPulse);
                SetGlow(beamOuter.GetComponent<MeshRenderer>(), new Color(primaryCol.r, primaryCol.g, primaryCol.b, 0.45f * beamActive));
                SetGlow(beamCore.GetComponent<MeshRenderer>(), new Color(1f, 0.96f, 0.80f, 0.88f * beamActive));
            }

            // 3. 地面冲击波双环
            float impactU = Mathf.Clamp01((u - 0.29f) / 0.52f);
            bool showImpact = impactU > 0.001f && impactU < 0.99f;
            groundRing1.gameObject.SetActive(showImpact);
            groundRing2.gameObject.SetActive(showImpact);
            if (showImpact)
            {
                float e = 1f - (1f - impactU) * (1f - impactU);
                float alpha = 1f - impactU;
                groundRing1.localScale = Vector3.one * Mathf.Lerp(0.22f, 1.35f, e);
                groundRing2.localScale = Vector3.one * Mathf.Lerp(0.18f, 1.12f, impactU);
                groundRing2.localRotation = Quaternion.Euler(0f, impactU * 90f, 0f);
                SetAllLineAlpha(groundRing1, accentCol, alpha * 0.95f);
                SetAllLineAlpha(groundRing2, primaryCol, alpha * 0.85f);
            }
            SetAllLineAlpha(outerCircle, primaryCol, portalFade * 0.95f);
            SetAllLineAlpha(innerStar, accentCol, portalFade * 0.90f);

            // 4. 冲天星芒几何碎晶
            float shU = Mathf.Clamp01((u - 0.30f) / 0.45f);
            for (int i = 0; i < shards.Count; i++)
            {
                var st = shards[i];
                bool vis = shU > 0.01f && shU < 0.98f;
                st.gameObject.SetActive(vis);
                if (!vis) continue;
                float dist = (0.28f + 0.08f * (i % 3)) * Mathf.Sqrt(shU);
                st.localPosition = shardDirs[i] * dist + Vector3.up * 0.01f;
                float sc = (1f - shU) * (0.85f + 0.25f * (i % 2));
                st.localScale = new Vector3(0.014f * sc, 0.044f * sc, 0.014f * sc);
                SetGlow(st.GetComponent<MeshRenderer>(), Color.Lerp(accentCol, primaryCol, (i % 2) * 0.7f) * (1f - shU));
            }
        }

        Transform CreatePrim(PrimitiveType type, string n, Transform parent, Vector3 pos, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = n;
            var col = go.GetComponent<Collider>();
            if (col) DestroyImmediate(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = addMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            glowRenderers.Add(mr);
            return go.transform;
        }

        void AddMagicRing(Transform parent, float radius, float width, int segs, Color col)
        {
            var lr = new GameObject("Ring").AddComponent<LineRenderer>();
            lr.transform.SetParent(parent, false);
            lr.useWorldSpace = false;
            lr.loop = true;
            lr.sharedMaterial = addMat;
            lr.widthMultiplier = width;
            lr.positionCount = segs;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            for (int i = 0; i < segs; i++)
            {
                float a = i * (Mathf.PI * 2f / segs);
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }
            lr.startColor = lr.endColor = col;
            ringRenderers.Add(lr);
        }

        void AddPolygonRing(Transform parent, float radius, int sides, float width, Color col, float degOffset)
        {
            var lr = new GameObject("Poly").AddComponent<LineRenderer>();
            lr.transform.SetParent(parent, false);
            lr.useWorldSpace = false;
            lr.loop = true;
            lr.sharedMaterial = addMat;
            lr.widthMultiplier = width;
            lr.positionCount = sides;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            float rad = degOffset * Mathf.Deg2Rad;
            for (int i = 0; i < sides; i++)
            {
                float a = rad + i * (Mathf.PI * 2f / sides);
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }
            lr.startColor = lr.endColor = col;
            ringRenderers.Add(lr);
        }

        void AddStarLines(Transform parent, float rOuter, float rInner, int count, float width, Color col)
        {
            for (int i = 0; i < count; i++)
            {
                float a = i * (Mathf.PI * 2f / count);
                var lr = new GameObject("Ray" + i).AddComponent<LineRenderer>();
                lr.transform.SetParent(parent, false);
                lr.useWorldSpace = false;
                lr.loop = false;
                lr.sharedMaterial = addMat;
                lr.widthMultiplier = width;
                lr.positionCount = 2;
                lr.shadowCastingMode = ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.SetPosition(0, new Vector3(Mathf.Cos(a) * rInner, 0f, Mathf.Sin(a) * rInner));
                lr.SetPosition(1, new Vector3(Mathf.Cos(a) * rOuter, 0f, Mathf.Sin(a) * rOuter));
                lr.startColor = lr.endColor = col;
                ringRenderers.Add(lr);
            }
        }

        void SetGlow(MeshRenderer mr, Color c)
        {
            if (!mr) return;
            mpb.Clear();
            mpb.SetColor(BaseColorId, c);
            mr.SetPropertyBlock(mpb);
        }

        void SetAllLineAlpha(Transform group, Color baseC, float alpha)
        {
            if (!group) return;
            var c = new Color(baseC.r, baseC.g, baseC.b, Mathf.Clamp01(alpha));
            foreach (var lr in group.GetComponentsInChildren<LineRenderer>(true))
                lr.startColor = lr.endColor = c;
        }

        static Texture2D CreateSoftGlowTex()
        {
            var tex = new Texture2D(32, 32, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 32; y++)
                for (int x = 0; x < 32; x++)
                {
                    float dx = (x - 15.5f) / 15.5f, dy = (y - 15.5f) / 15.5f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(a, 0.35f)));
                }
            tex.Apply();
            return tex;
        }
    }
}
