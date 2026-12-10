using UnityEngine;
using WarTable.Sim;
using WarTable.XR;

namespace WarTable.Game
{
    /// <summary>
    /// 12-09 领导反馈“亲临战场效果再好一点，能不能挑一个棋子第三人称跟着打”：
    /// 放大模式（真人比例）里在小战场图上点自己的兵 → 跟随这个兵（脚下金色光圈标出来）；点空地 = 照旧站过去，并停止跟随。
    ///
    /// 跟法是“舒适圈”：兵离玩家超过 6.5 码才把整个战场平滑地挪过来，让玩家落到兵身后 4 码处；
    /// 圈内不动，玩家可以自己在房间里走动、绕着兵看。战场只平移不转向（转向最容易晕）。
    /// 被跟的兵阵亡 → 自动换成附近最近的己方兵；附近没有就停止跟随。
    /// 玩家自己站进草丛时，那丛草也变半透明（BushVeil.ExtraPoints）。
    /// </summary>
    public class UnitFollow
    {
        const double PickR = 6.0, NearR = 4.0, FarR = 6.5, MinR = 1.6, Lead = 0.5, RetargetR = 25.0;
        public int TargetId { get; private set; } = -1;
        public bool Active => TargetId >= 0;
        bool chasing;
        double lastX, lastZ;
        Transform ring;

        /// <summary>小战场图上点了 (x, z)（模拟层，码）：附近有自己的活兵就跟它并返回 true；同时给出先滑过去站的位置。</summary>
        public bool TryPick(Battle b, double x, double z, out double standX, out double standZ)
        {
            standX = x; standZ = z;
            var a = Nearest(b, x, z, PickR);
            if (a == null) return false;
            TargetId = a.Id; chasing = false; lastX = a.X; lastZ = a.Z;
            // 先滑到兵身后（己方底线一侧，+z），面朝敌军
            standX = a.X; standZ = a.Z + NearR;
            Debug.Log($"[WT-IN] follow {a.Troop?.Id} #{a.Id} at {a.X:0},{a.Z:0}");
            return true;
        }

        public void Stop()
        {
            if (TargetId >= 0) Debug.Log("[WT-IN] follow off");
            TargetId = -1; chasing = false;
            if (ring) ring.gameObject.SetActive(false);
        }

        static Agent Nearest(Battle b, double x, double z, double r)
        {
            if (b == null) return null;
            Agent best = null; double bd = r * r;
            foreach (var a in b.Agents)
            {
                if (!a.Alive || a.Gone || a.Team != 0) continue;
                double dx = a.X - x, dz = a.Z - z, d = dx * dx + dz * dz;
                if (d < bd) { bd = d; best = a; }
            }
            return best;
        }

        Agent Find(Battle b)
        {
            if (b == null || TargetId < 0) return null;
            foreach (var a in b.Agents) if (a.Id == TargetId) return a.Alive && !a.Gone ? a : null;
            return null;
        }

        public void Tick(Battle b, TrayRig tray, BushVeil bushes, Transform board)
        {
            bushes?.ExtraPoints.Clear();
            if (!tray || !tray.Immersive) { if (Active) Stop(); return; }
            var (sx, sz) = tray.StandingOn();
            bushes?.ExtraPoints.Add(new Vector2((float)sx, (float)sz));
            if (!Active) return;
            var a = Find(b);
            if (a == null)
            {
                var next = Nearest(b, lastX, lastZ, RetargetR);
                if (next == null) { Stop(); return; }
                TargetId = next.Id; a = next;
                Debug.Log($"[WT-IN] follow switch → {a.Troop?.Id} #{a.Id}");
            }
            lastX = a.X; lastZ = a.Z;
            ShowRing(board, a);
            if (tray.Sliding) return;
            // 稍微往兵的前进方向提前一点，跟起来不拖沓
            double ax = a.X + a.Vx * Lead, az = a.Z + a.Vz * Lead;
            double dx = ax - sx, dz = az - sz, dist = System.Math.Sqrt(dx * dx + dz * dz);
            chasing = dist > FarR || dist < MinR || (chasing && dist > NearR + 0.4);
            if (!chasing) return;
            if (dist < 1e-3) { dx = 0; dz = -1; dist = 1; }
            tray.FollowGoal(ax - dx / dist * NearR, az - dz / dist * NearR);
        }

        /// <summary>被跟的兵脚下的金色光圈（沙盘本地坐标，跟着战场一起放大；半径约 1 码）。</summary>
        void ShowRing(Transform board, Agent a)
        {
            if (!board) return;
            if (!ring) ring = MakeRing(board).transform;
            if (!ring.gameObject.activeSelf) ring.gameObject.SetActive(true);
            float x = -(float)a.X, z = (float)a.Z;
            ring.localPosition = new Vector3(x, BoardMap.Height(x, z) + 0.08f, z) * BoardMap.Yard;
            float pulse = 1f + 0.06f * Mathf.Sin(Time.time * 4f);
            ring.localScale = new Vector3(pulse, 1f, pulse);
        }

        /// <summary>金色光圈物件（挂在沙盘下，沙盘本地坐标）；截图工具也用。</summary>
        public static GameObject MakeRing(Transform board)
        {
            var go = new GameObject("FollowRing");
            go.transform.SetParent(board, false);
            var mf = go.AddComponent<MeshFilter>(); var mr = go.AddComponent<MeshRenderer>();
            mf.sharedMesh = RingMesh(0.95f * BoardMap.Yard, 1.25f * BoardMap.Yard, 40);
            var mat = new Material(BattleHUD.CreateUIMaterial(false)) { name = "M_FollowRing" };
            mat.SetColor("_Color", new Color(1f, 0.82f, 0.36f, 0.85f));
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
            return go;
        }

        static Mesh RingMesh(float r0, float r1, int n)
        {
            var v = new Vector3[n * 2]; var c = new Color[n * 2]; var t = new int[n * 6];
            for (int i = 0; i < n; i++)
            {
                float ang = i * Mathf.PI * 2f / n, cs = Mathf.Cos(ang), sn = Mathf.Sin(ang);
                v[i * 2] = new Vector3(cs * r0, 0f, sn * r0); v[i * 2 + 1] = new Vector3(cs * r1, 0f, sn * r1);
                c[i * 2] = new Color(1f, 1f, 1f, 1f); c[i * 2 + 1] = new Color(1f, 1f, 1f, 0.15f);
                int j = (i + 1) % n, k = i * 6;
                t[k] = i * 2; t[k + 1] = j * 2; t[k + 2] = i * 2 + 1;
                t[k + 3] = i * 2 + 1; t[k + 4] = j * 2; t[k + 5] = j * 2 + 1;
            }
            var m = new Mesh { name = "FollowRing", vertices = v, colors = c, triangles = t };
            m.RecalculateBounds();
            return m;
        }
    }
}
