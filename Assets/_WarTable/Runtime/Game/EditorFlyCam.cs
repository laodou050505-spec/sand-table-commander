using UnityEngine;

namespace WarTable.Game
{
    /// <summary>
    /// 编辑器自由视角的状态。打包后的游戏里相机不存在，这里永远是 false / null，View() 原样返回传进来的相机。
    /// 游戏里所有“鼠标 → 射线”的地方都走 View()：自由视角开着时用正在显示的那台相机发射线，看到哪里就能点到哪里。
    /// </summary>
    public static class FlyCam
    {
        public static bool On;
        public static Camera Cam;
        /// <summary>正按住右键飞行：这时 WASD / QE 归相机，游戏快捷键暂停。</summary>
        public static bool Looking;
        /// <summary>这一帧右键“点了一下没拖”（自由视角下右键拖动是转视角，单击才算戳兵）。</summary>
        public static bool RightClick;
        public static Camera View(Camera fallback) => On && Cam ? Cam : fallback;
    }

#if UNITY_EDITOR
    /// <summary>
    /// 编辑器专用的自由相机（11-23：用户暂时没有头显，先在 Unity 的 Game 窗口里看效果）。
    /// 整个类只在编辑器里编译，打进安装包的代码里没有它，头显视角不受任何影响。
    /// 进入运行模式自动生成并默认打开（视野 80°，接近头显看到的范围，先对准封面）；它是另开的一台相机，
    /// 叠在座位相机（SeatCamera）上面，座位相机本身不动——封面会跟着座位相机走，所以不能直接挪座位相机。
    /// 操作（和 Scene 窗口一样）：按住右键 = 转视角，同时 WASD 前后左右、Q / E 降 / 升、Shift 加速、滚轮调速度；
    /// 没按右键时滚轮 = 前后推拉；中键拖动 = 平移；Backspace 回到起始视角；Tab 在自由视角 / 座位视角之间切换。
    /// 左键照常点按钮、拖令牌；没按右键时键盘快捷键照常。
    /// </summary>
    public class EditorFlyCam : MonoBehaviour
    {
        const float Fov = 80f;
        Camera cam, seat;
        WarGame gameRef;
        WarGame.Phase lastPhase = WarGame.Phase.Cover;
        float yaw, pitch, speed = 3f;
        bool placed, touched;
        Vector2 rightDownAt; float rightDrag;
        GUIStyle style;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            FlyCam.On = false; FlyCam.Cam = null; FlyCam.Looking = FlyCam.RightClick = false;
            var go = new GameObject("[编辑器自由相机]");   // 别加 HideFlags.DontSave：那样退出运行模式不会销毁，每玩一次多一台相机
            go.AddComponent<EditorFlyCam>();
        }

        void Start()
        {
            if (!UnityEngine.XR.XRSettings.isDeviceActive) Toggle(true);   // 默认就开：座位相机视野窄，封面上下会被切掉
        }

        Camera Seat()
        {
            if (seat) return seat;
            var game = FindAnyObjectByType<WarGame>();
            seat = game && game.previewCamera ? game.previewCamera : Camera.main;
            return seat;
        }

        void Toggle(bool on)
        {
            FlyCam.On = on;
            if (!cam)
            {
                cam = gameObject.AddComponent<Camera>();
                cam.gameObject.tag = "MainCamera";
                cam.enabled = false;
                FlyCam.Cam = cam;
            }
            var s = Seat();
            if (on && s)
            {
                cam.CopyFrom(s);
                cam.targetTexture = null;
                cam.depth = s.depth + 10f;
                cam.nearClipPlane = 0.02f; cam.farClipPlane = 500f;   // 座位相机只看 20 m，机甲在 10 m 开外，绕远一点就会被切掉
                cam.fieldOfView = Fov;
                var src = s.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                var dst = UnityEngine.Rendering.Universal.CameraExtensions.GetUniversalAdditionalCameraData(cam);
                if (src) { dst.renderPostProcessing = src.renderPostProcessing; dst.antialiasing = src.antialiasing; }
                // 关闭底层座位相机组件避免桌面模式每帧双相机重复渲染全场景（立省 50% GPU 开销）
                s.enabled = false;
                if (!placed) ResetView();
            }
            else if (!on && seat && !UnityEngine.XR.XRSettings.isDeviceActive)
            {
                seat.enabled = true;
            }
            cam.enabled = on;
            if (!on) FlyCam.Looking = false;
        }

        /// <summary>起始视角：封面正对封面；进入沙盘布阵/战斗后自动摆到黄金战术俯瞰机位。</summary>
        void ResetView()
        {
            if (!gameRef) gameRef = FindAnyObjectByType<WarGame>();
            if (gameRef && gameRef.board && (gameRef.Now == WarGame.Phase.Deploy || gameRef.Now == WarGame.Phase.Fight || gameRef.Now == WarGame.Phase.Over))
            {
                var eyePos = gameRef.board.TransformPoint(BoardMap.NearLocal(new Vector3(0f, 0.72f, 1.18f)));
                var lookAt = gameRef.board.TransformPoint(BoardMap.NearLocal(new Vector3(0f, 0.02f, -0.04f)));
                Place(eyePos, Quaternion.LookRotation((lookAt - eyePos).normalized, Vector3.up));
                touched = false;
                return;
            }
            var s = Seat(); if (!s) return;
            var pos = s.transform.position;
            var cover = FindAnyObjectByType<MenuCover>();
            Vector3 dir = cover && cover.isActiveAndEnabled ? cover.transform.position - pos : s.transform.forward;
            if (dir.sqrMagnitude < 1e-4f) dir = s.transform.forward;
            Place(pos, Quaternion.LookRotation(dir.normalized, Vector3.up));
            touched = false;
        }

        void Place(Vector3 pos, Quaternion rot)
        {
            transform.SetPositionAndRotation(pos, rot);
            var e = rot.eulerAngles; yaw = e.y; pitch = e.x > 180f ? e.x - 360f : e.x;
            placed = true;
        }

        /// <summary>脚本自检用：打开自由视角并把相机摆到 pos、看向 target。</summary>
        public Camera Look(Vector3 pos, Vector3 target)
        {
            if (!FlyCam.On) Toggle(true);
            Place(pos, Quaternion.LookRotation(target - pos, Vector3.up)); touched = true;
            return cam;
        }

        DesktopLens lens;
        public Vector3 MiniatureTarget { get; private set; }
        Pose previousPose;
        float previousSpeed, previousFov;
        bool previousTouched;

        bool CanFrame => gameRef && gameRef.board && gameRef.view &&
            (gameRef.Now == WarGame.Phase.Deploy || gameRef.Now == WarGame.Phase.Fight);

        public bool SetMiniature(bool enable)
        {
            if (enable == (lens != null)) return true;
            if (!enable)
            {
                lens.Dispose();
                lens = null;
                if (cam) cam.fieldOfView = previousFov;
                Place(previousPose.position, previousPose.rotation);
                speed = previousSpeed;
                touched = previousTouched;
                return true;
            }
            if (!gameRef) gameRef = FindAnyObjectByType<WarGame>();
            if (!FlyCam.On || !CanFrame || UnityEngine.XR.XRSettings.isDeviceActive) return false;
            previousPose = new Pose(transform.position, transform.rotation);
            previousFov = cam.fieldOfView;
            previousSpeed = speed;
            previousTouched = touched;
            speed = .36f * gameRef.board.lossyScale.x;
            cam.fieldOfView = 25f;
            lens = new DesktopLens();
            try
            {
                MiniatureTarget = lens.Open(gameRef, cam);
                Look(MiniatureTarget + gameRef.board.TransformVector(new Vector3(.105f, .320f, .375f)), MiniatureTarget);
            }
            catch
            {
                SetMiniature(false);
                throw;
            }
            return true;
        }

        void OnDisable() => SetMiniature(false);

        void Update()
        {
            FlyCam.RightClick = false;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            var ms = UnityEngine.InputSystem.Mouse.current;
            if (lens != null && !CanFrame) SetMiniature(false);
            if (UnityEngine.XR.XRSettings.isDeviceActive)
            {
                SetMiniature(false);
                if (FlyCam.On) Toggle(false);
                return;
            }
            if (kb == null || ms == null) return;
            if (kb.tabKey.wasPressedThisFrame) { SetMiniature(false); Toggle(!FlyCam.On); }
            if (!FlyCam.On) return;

            var s = Seat();
            if (s) { cam.clearFlags = s.clearFlags; cam.backgroundColor = s.backgroundColor; }   // 沉浸模式会改底色，跟着座位相机走
            if (!gameRef) gameRef = FindAnyObjectByType<WarGame>();
            if (gameRef)
            {
                bool fromMenu = lastPhase == WarGame.Phase.Cover || lastPhase == WarGame.Phase.Place;
                bool onBoard = gameRef.Now == WarGame.Phase.Deploy || gameRef.Now == WarGame.Phase.Fight || gameRef.Now == WarGame.Phase.Over;
                if (fromMenu && onBoard) ResetView();
                lastPhase = gameRef.Now;
            }
            if (kb.f8Key.wasPressedThisFrame) SetMiniature(lens == null);
            if (kb.backspaceKey.wasPressedThisFrame) { SetMiniature(false); ResetView(); }
            if (!touched && Time.timeSinceLevelLoad < 3f && (!gameRef || gameRef.Now == WarGame.Phase.Cover)) ResetView();   // 开场封面阶段保持对准封面，进入沙盘不再覆盖

            float dt = Time.unscaledDeltaTime;   // 游戏暂停 / 慢放时相机照样能动
            var mp = ms.position.ReadValue();
            if (ms.rightButton.wasPressedThisFrame) { rightDownAt = mp; rightDrag = 0f; }
            FlyCam.Looking = ms.rightButton.isPressed;
            if (FlyCam.Looking)
            {
                var d = ms.delta.ReadValue();
                rightDrag += d.magnitude;
                yaw += d.x * 0.15f; pitch = Mathf.Clamp(pitch - d.y * 0.15f, -89f, 89f);
                if (rightDrag > 4f) touched = true;
            }
            if (ms.rightButton.wasReleasedThisFrame && rightDrag <= 4f) FlyCam.RightClick = true;
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);

            float scroll = ms.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                if (FlyCam.Looking) speed = Mathf.Clamp(speed * (scroll > 0 ? 1.15f : 1f / 1.15f), 0.2f, 40f);
                else { transform.position += transform.forward * (Mathf.Sign(scroll) * speed * 0.08f); touched = true; }
            }

            if (FlyCam.Looking)
            {
                var move = Vector3.zero;
                if (kb.wKey.isPressed) move += transform.forward;
                if (kb.sKey.isPressed) move -= transform.forward;
                if (kb.dKey.isPressed) move += transform.right;
                if (kb.aKey.isPressed) move -= transform.right;
                if (kb.eKey.isPressed) move += Vector3.up;
                if (kb.qKey.isPressed) move -= Vector3.up;
                float v = speed * (kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed ? 4f : 1f);
                if (move != Vector3.zero) { transform.position += move.normalized * (v * dt); touched = true; }
            }

            if (ms.middleButton.isPressed)
            {
                var d = ms.delta.ReadValue() * (0.004f * speed);
                transform.position += -transform.right * d.x - transform.up * d.y;
                if (d != Vector2.zero) touched = true;
            }
        }

        Texture2D barTex;

        void OnGUI()
        {
            if (lens != null) return;
            if (!gameRef) gameRef = FindAnyObjectByType<WarGame>();
            if (gameRef && (gameRef.Now == WarGame.Phase.Cover || gameRef.Now == WarGame.Phase.Over)) return;
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = 12, richText = true, alignment = TextAnchor.MiddleLeft };
                barTex = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                barTex.SetPixel(0, 0, new Color(0.05f, 0.07f, 0.13f, 0.78f));
                barTex.Apply();
            }
            string t = FlyCam.On
                ? "<b>自由视角</b> [F8]微缩镜头 右键拖转·滚轮推拉 ｜ 左键选兵·右键下令 · [1-4/0]选队 · [Z/X/B/M]军费造兵 · [E]升本 · [H]姿态 · [G]天剑 · [Tab]军械库 · [Esc]暂停"
                : "座位视角（[Tab]军械库 · [Esc]暂停）";
            var w = Mathf.Min(Screen.width - 24f, FlyCam.On ? 1160f : 230f);
            var bgRect = new Rect(12, 10, w, 24);
            GUI.DrawTexture(bgRect, barTex);
            var r = new Rect(bgRect.x + 8, bgRect.y, bgRect.width - 14, bgRect.height);
            GUI.color = Color.white; GUI.Label(r, t, style);
        }

        void OnDestroy()
        {
            if (seat && !UnityEngine.XR.XRSettings.isDeviceActive) seat.enabled = true;
            FlyCam.On = false; FlyCam.Cam = null; FlyCam.Looking = FlyCam.RightClick = false;
        }
    }
#endif
}
