using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace WarTable.Game
{
    /// <summary>
    /// MR 实景拍照相册工作室控制器（Photo Studio & Album）：
    ///   - 支持将已解锁的角色模型摆放到现实桌面（最多 5 个同框），自由缩放（5cm 手办 ~ 1.8m 真人比例）与旋转；
    ///   - 支持一键切换动作 Pose（待机 / 攻击定格 / 胜利欢呼）；
    ///   - 支持核心亮点【大招特效定格（Bullet-Time Freeze）】：触发武器/骨骼 Socket 特效后在最佳高光帧瞬间冻结，
    ///     玩家可围绕定格在半空的魔法光效自由走动找角度按快门；
    ///   - 自动将抓拍图存入 Application.persistentDataPath/Album/ 并提供相册列表读取。
    /// </summary>
    public class PhotoStudioController : MonoBehaviour
    {
        public WarGame game;
        public bool Active { get; private set; }
        public bool EffectFrozen { get; private set; }

        static readonly string[] PoseClips = { "Victory", "Cheer", "Ready1H", "Attack1HRight", "ShieldBash" };

        class PropSlot
        {
            public GameObject root;
            public FigureRig rig;
            public int poseIdx;
            public float scaleMul = 1f;
        }
        readonly List<PropSlot> props = new();

        public string AlbumDir => Path.Combine(Application.persistentDataPath, "Album");
        public event Action<string> OnPhotoSaved;

        /// <summary>进入 MR 实景摆拍模式。</summary>
        public void EnterStudio()
        {
            Active = true;
            SetFreeze(false);
            Directory.CreateDirectory(AlbumDir);
            Debug.Log("[PhotoStudio] 进入 MR 实景拍照模式");
        }

        /// <summary>退出摆拍模式，清理临时摆拍角色并恢复特效时间。</summary>
        public void ExitStudio()
        {
            SetFreeze(false);
            foreach (var p in props) if (p.root) Destroy(p.root);
            props.Clear();
            Active = false;
        }

        /// <summary>在真实桌面某位置放置一名摆拍角色（默认支持 1~5 名同框）。</summary>
        public int PlaceHero(GameObject prefab, Vector3 worldPos, Quaternion rot, float scaleMul = 1.6f)
        {
            if (!prefab || props.Count >= 5) return -1;
            var go = Instantiate(prefab, worldPos, rot);
            go.name = "PhotoHero_" + props.Count;
            go.transform.localScale = Vector3.one * (BoardMap.BoardScale * scaleMul);
            var rig = go.GetComponent<FigureRig>();
            if (rig)
            {
                rig.EnsureSockets();
                if (rig.rider) { rig.rider.Init(); rig.rider.Upper.Play(PoseClips[0], fade: 0.05f); rig.rider.Lower.Play(PoseClips[0], fade: 0.05f); }
            }
            props.Add(new PropSlot { root = go, rig = rig, poseIdx = 0, scaleMul = scaleMul });
            return props.Count - 1;
        }

        /// <summary>调整摆拍角色尺度（例如 1.0 = 微缩手办，12.0 = 近真人比例合影）。</summary>
        public void SetHeroScale(int slot, float scaleMul)
        {
            if (slot < 0 || slot >= props.Count) return;
            props[slot].scaleMul = Mathf.Clamp(scaleMul, 0.5f, 20f);
            props[slot].root.transform.localScale = Vector3.one * (BoardMap.BoardScale * props[slot].scaleMul);
        }

        /// <summary>循环切换该角色的摆拍 Pose。</summary>
        public void NextPose(int slot)
        {
            if (slot < 0 || slot >= props.Count) return;
            var p = props[slot];
            p.poseIdx = (p.poseIdx + 1) % PoseClips.Length;
            if (p.rig && p.rig.rider)
            {
                string clip = PoseClips[p.poseIdx];
                p.rig.rider.Upper.Play(clip, fade: 0.12f);
                p.rig.rider.Lower.Play(clip, fade: 0.12f);
            }
        }

        /// <summary>
        /// 触发大招特效并在高光瞬间定格（Bullet-Time Freeze）：
        /// 角色挥出武器/展开光柱后，经过 freezeAfter 秒自动冻结角色与全部 Socket 特效，方便环绕拍照。
        /// </summary>
        public void TriggerSkillFreeze(int slot, float freezeAfter = 0.28f)
        {
            if (slot < 0 || slot >= props.Count) return;
            StartCoroutine(CoSkillFreeze(props[slot], freezeAfter));
        }

        IEnumerator CoSkillFreeze(PropSlot p, float freezeAfter)
        {
            SetFreeze(false);
            if (p.rig && p.rig.rider)
            {
                p.rig.rider.Upper.Play("Attack1HRight", fade: 0.05f);
                p.rig.rider.Lower.Play("Attack1HRight", fade: 0.05f);
            }
            if (SocketVfxSystem.Instance && p.rig)
            {
                SocketVfxSystem.Instance.PlaySummonPillar(p.root.transform.position, new Color(0.32f, 0.88f, 1f, 1f), p.scaleMul * 0.8f, 1.1f);
                SocketVfxSystem.Instance.UpdateMeleeTrail(p.rig.GetHashCode(), p.rig, true, 0);
                SocketVfxSystem.Instance.PlayMuzzleFlash(p.rig, 0, p.scaleMul * 0.9f);
            }
            yield return new WaitForSeconds(Mathf.Max(0.05f, freezeAfter));
            SetFreeze(true);
        }

        /// <summary>切换冻结/恢复状态。</summary>
        public void SetFreeze(bool frozen)
        {
            EffectFrozen = frozen;
            if (SocketVfxSystem.Instance) SocketVfxSystem.Instance.Frozen = frozen;
        }

        void Update()
        {
            if (!Active || EffectFrozen) return;
            float dt = Time.deltaTime;
            foreach (var p in props)
                if (p.rig && p.rig.rider) p.rig.rider.Tick(dt);
        }

        /// <summary>
        /// 抓拍当前画面并保存到相册目录（预留 optionalPassthroughBg 供 PICO CameraPack 透视底图叠加合成）。
        /// </summary>
        public string CapturePhoto(Camera cam, Texture2D optionalPassthroughBg = null, int width = 1920, int height = 1080)
        {
            if (!cam) return null;
            Directory.CreateDirectory(AlbumDir);
            var prevRt = cam.targetTexture;
            var prevClear = cam.clearFlags;
            var prevBg = cam.backgroundColor;

            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var fg = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                cam.targetTexture = rt;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = optionalPassthroughBg ? new Color(0f, 0f, 0f, 0f) : new Color(0.14f, 0.16f, 0.22f, 1f);
                cam.Render();
                RenderTexture.active = rt;
                fg.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                fg.Apply();

                // 若接入了 PICO CameraPack 透视底图，按 Alpha 叠合成虚实合一实景照
                if (optionalPassthroughBg && optionalPassthroughBg.isReadable)
                {
                    var fgPx = fg.GetPixels32();
                    var outTex = new Texture2D(width, height, TextureFormat.RGB24, false);
                    var outPx = new Color32[fgPx.Length];
                    for (int y = 0; y < height; y++)
                    {
                        float v = y / (float)Mathf.Max(1, height - 1);
                        for (int x = 0; x < width; x++)
                        {
                            int i = y * width + x;
                            var cFg = fgPx[i];
                            float a = cFg.a / 255f;
                            var cBg = optionalPassthroughBg.GetPixelBilinear(x / (float)Mathf.Max(1, width - 1), v);
                            outPx[i] = new Color(
                                Mathf.Lerp(cBg.r, cFg.r / 255f, a),
                                Mathf.Lerp(cBg.g, cFg.g / 255f, a),
                                Mathf.Lerp(cBg.b, cFg.b / 255f, a), 1f);
                        }
                    }
                    outTex.SetPixels32(outPx);
                    outTex.Apply();
                    Destroy(fg);
                    fg = outTex;
                }

                string path = Path.Combine(AlbumDir, $"TripoPhoto_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                File.WriteAllBytes(path, fg.EncodeToPNG());
                Debug.Log("[PhotoStudio] 实景照片已保存 → " + path);
                OnPhotoSaved?.Invoke(path);
                return path;
            }
            finally
            {
                RenderTexture.active = null;
                cam.targetTexture = prevRt;
                cam.clearFlags = prevClear;
                cam.backgroundColor = prevBg;
                Destroy(rt);
                Destroy(fg);
            }
        }

        /// <summary>列出本地战地相册全部照片路径（按最新倒序）。</summary>
        public string[] ListAlbumPhotos()
        {
            if (!Directory.Exists(AlbumDir)) return Array.Empty<string>();
            var files = Directory.GetFiles(AlbumDir, "*.png");
            Array.Sort(files, (a, b) => string.CompareOrdinal(b, a));
            return files;
        }
    }
}
