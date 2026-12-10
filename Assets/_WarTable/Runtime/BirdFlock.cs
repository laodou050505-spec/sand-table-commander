using System.Collections.Generic;
using UnityEngine;

namespace WarTable
{
    /// <summary>
    /// 一小群鸟在沙盘上空绕圈（场景要有动感）：每只鸟是程序网格（身体 + 两片翅膀），沿各自略有偏差的椭圆航线滑翔，
    /// 隔一阵扑几下翅膀。所有鸟共用一个圆心和转向，互相不会撞上（同一圈上相位错开、半径和高度错开）。
    /// 尺寸按棋子比例：一只乌鸦约 0.8 cm。
    /// </summary>
    public class BirdFlock : MonoBehaviour
    {
        public int count = 5;
        public float radius = 0.12f;      // 本地米
        public float height = 0.2f;
        public float speed = 0.035f;      // 米/秒
        public Color color = new Color(0.16f, 0.15f, 0.15f);
        public int seed = 1;
        /// <summary>12-09 领导反馈“鸟太小”：整体放大倍数（原 8 mm 身长 → 约 15 mm，翼展约 2.6 cm）；模型也加了头喙、扇尾和两段式带羽尖的翅膀。</summary>
        public float size = 1.9f;

        struct Bird { public Transform t, wl, wr, wlo, wro; public float phase, r, h, flap, flapT; }
        Bird[] birds;
        static Mesh body, wing, wingOuter;
        float dir;

        void Start()
        {
            var rnd = new System.Random(seed);
            float R() => (float)rnd.NextDouble();
            dir = R() < 0.5f ? 1f : -1f;
            var mat = new Material(Shader.Find("WarTable/MiniLit"));
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Cull", 0);
            body ??= MakeBody();
            wing ??= MakeWing();
            wingOuter ??= MakeWingOuter();
            birds = new Bird[count];
            for (int i = 0; i < count; i++)
            {
                var b = new Bird();
                b.t = new GameObject("Bird").transform;
                b.t.SetParent(transform, false);
                b.t.localScale = Vector3.one * size * (0.9f + 0.2f * R());
                Add(b.t, body, mat);
                b.wl = new GameObject("WingL").transform; b.wl.SetParent(b.t, false); Add(b.wl, wing, mat);
                b.wr = new GameObject("WingR").transform; b.wr.SetParent(b.t, false); Add(b.wr, wing, mat); b.wr.localScale = new Vector3(-1, 1, 1);
                // 外段翅膀（带三根羽尖）挂在内段的“腕”上，扑翼时多弯一点
                b.wlo = new GameObject("WingLOuter").transform; b.wlo.SetParent(b.wl, false); b.wlo.localPosition = new Vector3(-WristX, 0, WristZ); Add(b.wlo, wingOuter, mat);
                b.wro = new GameObject("WingROuter").transform; b.wro.SetParent(b.wr, false); b.wro.localPosition = new Vector3(-WristX, 0, WristZ); Add(b.wro, wingOuter, mat);
                b.phase = i * Mathf.PI * 2f / count * 0.35f + R() * 0.15f;     // 前后错开排成松散一串
                b.r = radius * (0.85f + 0.3f * R());
                b.h = height * (0.92f + 0.16f * R());
                b.flapT = R() * 3f;
                birds[i] = b;
            }
        }

        static void Add(Transform t, Mesh m, Material mat)
        {
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = m;
            var r = t.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void Update()
        {
            float w = speed / radius * dir;
            float now = Time.time;
            for (int i = 0; i < birds.Length; i++)
            {
                ref var b = ref birds[i];
                float a = now * w + b.phase;
                // 椭圆略压扁、半径缓慢起伏，看着不像机械转圈
                float rr = b.r * (1f + 0.12f * Mathf.Sin(now * 0.13f + i));
                var p = new Vector3(Mathf.Cos(a) * rr, b.h + 0.01f * Mathf.Sin(now * 0.4f + i * 1.7f), Mathf.Sin(a) * rr * 0.75f);
                var vel = new Vector3(-Mathf.Sin(a), 0, Mathf.Cos(a) * 0.75f) * dir;
                b.t.localPosition = p;
                b.t.localRotation = Quaternion.LookRotation(vel, Vector3.up) * Quaternion.Euler(0, 0, -12f * dir);
                // 扑翼：每 3~5 秒扑 3 下，其余时间平展滑翔
                b.flapT -= Time.deltaTime;
                if (b.flapT < 0) { b.flap = 3f; b.flapT = 3f + (i * 0.37f % 2f); }
                float ang = 6f;
                if (b.flap > 0) { b.flap -= Time.deltaTime * 4f; ang = 6f + 34f * Mathf.Sin(b.flap * Mathf.PI * 2f); }
                b.wl.localRotation = Quaternion.Euler(0, 0, ang);
                b.wr.localRotation = Quaternion.Euler(0, 0, -ang);
                // 外段：滑翔时翼尖微微上翘，扑下时比内段多弯 60%
                float outer = b.flap > 0 ? (ang - 6f) * 0.6f : 4f;
                b.wlo.localRotation = Quaternion.Euler(0, 0, outer);
                b.wro.localRotation = Quaternion.Euler(0, 0, outer);
            }
        }

        const float WristX = 0.0034f, WristZ = -0.0004f;

        static Mesh MakeBody()
        {
            // 乌鸦剪影（单位：米，沿 +Z 朝前）：纺锤身体 + 圆头 + 尖喙 + 扇形尾
            const float L = 0.008f, W = 0.0013f, H = 0.0012f;
            var v = new List<Vector3>();
            var t = new List<int>();
            void Tri(Vector3 a, Vector3 b, Vector3 c) { int i = v.Count; v.Add(a); v.Add(b); v.Add(c); t.Add(i); t.Add(i + 1); t.Add(i + 2); }
            void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }
            // 身体：前（胸）→ 中（最粗）→ 后（尾根），上下左右四个面
            Vector3 chest = new(0, 0, L * 0.28f), mid = new(0, 0, 0), tailRoot = new(0, 0, -L * 0.32f);
            Vector3 mL = new(-W, 0, 0), mR = new(W, 0, 0), mU = new(0, H, 0), mD = new(0, -H * 0.8f, 0);
            Vector3 cL = chest + new Vector3(-W * 0.7f, 0.0001f, 0), cR = chest + new Vector3(W * 0.7f, 0.0001f, 0), cU = chest + new Vector3(0, H * 0.8f, 0), cD = chest + new Vector3(0, -H * 0.6f, 0);
            Quad(cL, cU, mU, mL); Quad(cU, cR, mR, mU); Quad(cR, cD, mD, mR); Quad(cD, cL, mL, mD);
            Vector3 tL = tailRoot + new Vector3(-W * 0.35f, 0, 0), tR = tailRoot + new Vector3(W * 0.35f, 0, 0), tU = tailRoot + new Vector3(0, H * 0.3f, 0), tD = tailRoot + new Vector3(0, -H * 0.2f, 0);
            Quad(mL, mU, tU, tL); Quad(mU, mR, tR, tU); Quad(mR, mD, tD, tR); Quad(mD, mL, tL, tD);
            // 头：胸前一个小四棱锥，往前收成喙
            Vector3 head = new(0, H * 0.35f, L * 0.42f), beak = new(0, H * 0.25f, L * 0.62f);
            Vector3 hL = head + new Vector3(-W * 0.6f, 0, 0), hR = head + new Vector3(W * 0.6f, 0, 0), hU = head + new Vector3(0, H * 0.55f, 0), hD = head + new Vector3(0, -H * 0.5f, 0);
            Tri(cL, hU, hL); Tri(cR, hR, hU); Tri(cL, hL, hD); Tri(cR, hD, hR); Tri(cU, hU, cL); Tri(cU, cR, hU); Tri(cD, cL, hD); Tri(cD, hD, cR);
            Tri(hL, hU, beak); Tri(hU, hR, beak); Tri(hR, hD, beak); Tri(hD, hL, beak);
            // 扇形尾：五个点的薄扇
            Vector3 tail0 = tailRoot, f1 = new(-W * 1.6f, 0, -L * 0.62f), f2 = new(-W * 0.8f, 0, -L * 0.7f), f3 = new(0, 0, -L * 0.66f), f4 = new(W * 0.8f, 0, -L * 0.7f), f5 = new(W * 1.6f, 0, -L * 0.62f);
            Tri(tail0, f1, f2); Tri(tail0, f2, f3); Tri(tail0, f3, f4); Tri(tail0, f4, f5);
            var m = new Mesh { name = "BirdBody", vertices = v.ToArray(), triangles = t.ToArray() };
            m.RecalculateNormals();
            return m;
        }

        static Mesh MakeWing()
        {
            // 左翼内段（右翼镜像）：肩到腕，前缘略圆、后缘平
            var v = new[] { new Vector3(0, 0, 0.0018f), new Vector3(0, 0, -0.0016f), new Vector3(-WristX, 0, WristZ - 0.0013f), new Vector3(-WristX, 0, WristZ + 0.0011f), new Vector3(-WristX * 0.5f, 0.0002f, 0.0019f) };
            var m = new Mesh { name = "BirdWing", vertices = v, triangles = new[] { 0, 4, 1, 4, 2, 1, 4, 3, 2 } };
            m.RecalculateNormals();
            return m;
        }

        static Mesh MakeWingOuter()
        {
            // 左翼外段：腕到翼尖，后缘三根分开的初级飞羽（乌鸦翼尖的“手指”）
            var v = new[]
            {
                new Vector3(0, 0, 0.0011f), new Vector3(0, 0, -0.0013f),                      // 腕
                new Vector3(-0.0042f, 0, 0.0002f),                                             // 前缘尖
                new Vector3(-0.0040f, 0, -0.0006f), new Vector3(-0.0030f, 0, -0.0009f),        // 羽尖 1 + 凹口
                new Vector3(-0.0033f, 0, -0.0016f), new Vector3(-0.0022f, 0, -0.0014f),        // 羽尖 2 + 凹口
                new Vector3(-0.0022f, 0, -0.0021f),                                            // 羽尖 3
            };
            var t = new[] { 0, 2, 1, 2, 3, 1, 3, 4, 1, 4, 5, 1, 5, 6, 1, 6, 7, 1 };
            var m = new Mesh { name = "BirdWingOuter", vertices = v, triangles = t };
            m.RecalculateNormals();
            return m;
        }
    }
}
