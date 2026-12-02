using System;
using UnityEngine;

namespace WarTable
{
    /// <summary>
    /// 标准化角色骨骼插槽枚举（对应规范 02 的 11 个标准 Socket_* 绑点）。
    /// 约定局部坐标轴：+Z 为特效发射正前方 / 剑刃方向，+Y 为上方。
    /// </summary>
    public enum SocketId
    {
        Root = 0,
        Chest = 1,
        Head = 2,
        HandR = 3,
        HandL = 4,
        Back = 5,
        FootL = 6,
        FootR = 7,
        WeaponBase = 8,
        WeaponTip = 9,
        WeaponMuzzle = 10
    }

    /// <summary>
    /// 棋子预制体上显示层要用的引用（DemoFigures 搭预制体时填）：骑手 / 坐骑的动画、
    /// 按兵种武器槽顺序排列的武器（原件 + 低模，切武器时整组显隐）、盾、脊柱（上半身转向用），
    /// 以及 11 个标准骨骼插槽（Socket_*）与可选的英雄技能特效配置（HeroVfxConfig）。
    /// </summary>
    public class FigureRig : MonoBehaviour
    {
        public FigureAnimator rider;
        public FigureAnimator mount;
        public Transform figure;
        public Transform spine;
        /// <summary>现代时代（11-13）：弓兵手里是步枪——弓类武器改播步枪动作（预备 / 瞄准 / 射击同弩兵），步枪握在右手。</summary>
        public bool rifleBows;
        /// <summary>第 i 件武器（原型 troop.weapons[i]）的所有渲染物体（原件 + 低模）。</summary>
        public WeaponSet[] weapons;
        public GameObject[] shield;

        [Header("骨骼插槽与特效配置（海外商业版标准）")]
        [Tooltip("可选：此英雄/兵种专属的动作特效发射配置（不填则使用按武器类型自动匹配的默认风格化特效）")]
        public HeroVfxConfig vfxConfig;

        [Tooltip("缓存的 11 个标准 Socket Transform，下标同 SocketId；若模型未预置，运行时自动按骨骼与武器包围盒生成")]
        public Transform[] sockets = new Transform[11];

        [System.Serializable]
        public class WeaponSet { public string id; public GameObject[] parts; }

        public static readonly string[] SocketNames =
        {
            "Socket_Root", "Socket_Chest", "Socket_Head",
            "Socket_Hand_R", "Socket_Hand_L", "Socket_Back",
            "Socket_Foot_L", "Socket_Foot_R",
            "Socket_Weapon_Base", "Socket_Weapon_Tip", "Socket_Weapon_Muzzle"
        };

        int activeWeapon = -1;
        bool socketsReady;
        Transform[][] weaponSockets;

        public void ShowWeapon(int index)
        {
            if (weapons == null) return;
            for (int i = 0; i < weapons.Length; i++)
                if (weapons[i]?.parts != null)
                    foreach (var p in weapons[i].parts) if (p && p.activeSelf != (i == index)) p.SetActive(i == index);
            if (activeWeapon != index)
            {
                activeWeapon = index;
                if (socketsReady) SyncActiveWeaponSockets();
            }
        }

        public void ShowShield(bool on)
        {
            if (shield == null) return;
            foreach (var s in shield) if (s && s.activeSelf != on) s.SetActive(on);
        }

        /// <summary>
        /// 获取指定标准骨骼插槽 Transform（零分配 O(1) 读取）。
        /// 首次调用时若未预置，自动按命名或骨架启发式生成并缓存全部 11 个标准 Socket。
        /// </summary>
        public Transform GetSocket(SocketId id)
        {
            if (!socketsReady) EnsureSockets();
            int idx = (int)id;
            if (sockets != null && idx >= 0 && idx < sockets.Length && sockets[idx]) return sockets[idx];
            return figure ? figure : transform;
        }

        /// <summary>
        /// 确保全部 11 个标准 Socket_* 绑点就绪：
        /// 1) 优先绑定美术/Blender 规范导出的 Socket_* 空节点；
        /// 2) 缺失时自动定位对应骨骼（Spine/Head/Hand/Foot）与武器几何两端生成标准子挂点，保证老模型与新模型接口完全统一。
        /// </summary>
        public void EnsureSockets()
        {
            if (socketsReady && sockets != null && sockets.Length == 11 && sockets[0]) return;
            if (sockets == null || sockets.Length != 11) sockets = new Transform[11];

            Transform searchRoot = rider ? rider.transform : (figure ? figure : transform);
            var all = GetComponentsInChildren<Transform>(true);

            // 1. 先按精确规范名匹配美术预置的 Socket_*
            for (int i = 0; i < 8; i++)
            {
                if (sockets[i]) continue;
                sockets[i] = FindExact(all, SocketNames[i]);
            }

            // 2. 缺失的身体绑点按常见人形骨骼名启发式挂接
            Transform rootRef = figure ? figure : transform;
            if (!sockets[(int)SocketId.Root])
                sockets[(int)SocketId.Root] = MakeSocket(rootRef, SocketNames[0], new Vector3(0f, 0.005f, 0f));

            Transform chestBone = spine ? spine : FindBone(all, "spine2", "spine_02", "chest", "spine1", "spine");
            if (!sockets[(int)SocketId.Chest])
                sockets[(int)SocketId.Chest] = MakeSocket(chestBone ? chestBone : searchRoot, SocketNames[1], chestBone ? new Vector3(0f, 0.12f, 0.05f) : new Vector3(0f, 1.05f, 0.05f));

            Transform headBone = FindBone(all, "head", "neck");
            if (!sockets[(int)SocketId.Head])
                sockets[(int)SocketId.Head] = MakeSocket(headBone ? headBone : searchRoot, SocketNames[2], headBone ? new Vector3(0f, 0.28f, 0f) : new Vector3(0f, 1.75f, 0f));

            Transform handR = FindBone(all, "weaponbone_r", "hand_r", "righthand", "r_hand", "hand.r", "mixamorig:righthand");
            if (!sockets[(int)SocketId.HandR])
                sockets[(int)SocketId.HandR] = MakeSocket(handR ? handR : (chestBone ? chestBone : searchRoot), SocketNames[3], Vector3.zero);

            Transform handL = FindBone(all, "weaponbone_l", "hand_l", "lefthand", "l_hand", "hand.l", "mixamorig:lefthand");
            if (!sockets[(int)SocketId.HandL])
                sockets[(int)SocketId.HandL] = MakeSocket(handL ? handL : (chestBone ? chestBone : searchRoot), SocketNames[4], Vector3.zero);

            if (!sockets[(int)SocketId.Back])
                sockets[(int)SocketId.Back] = MakeSocket(chestBone ? chestBone : searchRoot, SocketNames[5], new Vector3(0f, 0.12f, -0.18f));

            Transform footL = FindBone(all, "foot_l", "leftfoot", "l_foot", "foot.l", "mixamorig:leftfoot");
            if (!sockets[(int)SocketId.FootL])
                sockets[(int)SocketId.FootL] = MakeSocket(footL ? footL : rootRef, SocketNames[6], footL ? Vector3.zero : new Vector3(-0.12f, 0.01f, 0f));

            Transform footR = FindBone(all, "foot_r", "rightfoot", "r_foot", "foot.r", "mixamorig:rightfoot");
            if (!sockets[(int)SocketId.FootR])
                sockets[(int)SocketId.FootR] = MakeSocket(footR ? footR : rootRef, SocketNames[7], footR ? Vector3.zero : new Vector3(0.12f, 0.01f, 0f));

            // 3. 为每把武器准备专属的 Base / Tip / Muzzle 三绑点
            BuildWeaponSockets();
            socketsReady = true;
            SyncActiveWeaponSockets();
        }

        void BuildWeaponSockets()
        {
            if (weapons == null || weapons.Length == 0) return;
            weaponSockets = new Transform[weapons.Length][];
            for (int wi = 0; wi < weapons.Length; wi++)
            {
                var set = weapons[wi];
                GameObject host = null;
                if (set?.parts != null)
                    foreach (var p in set.parts) if (p) { host = p; break; }
                if (!host) continue;

                var sub = host.GetComponentsInChildren<Transform>(true);
                var arr = new Transform[3];
                arr[0] = FindExact(sub, SocketNames[(int)SocketId.WeaponBase]);
                arr[1] = FindExact(sub, SocketNames[(int)SocketId.WeaponTip]);
                arr[2] = FindExact(sub, SocketNames[(int)SocketId.WeaponMuzzle]);

                if (!arr[0] || !arr[1] || !arr[2])
                {
                    // 用网格本地包围盒最长主轴自动估算剑格（Base）、剑尖（Tip）与发射口（Muzzle）
                    ComputeWeaponEndpoints(host.transform, out var localBase, out var localTip);
                    if (!arr[0]) arr[0] = MakeSocket(host.transform, SocketNames[(int)SocketId.WeaponBase], localBase);
                    if (!arr[1]) arr[1] = MakeSocket(host.transform, SocketNames[(int)SocketId.WeaponTip], localTip);
                    if (!arr[2])
                    {
                        var dir = (localTip - localBase).sqrMagnitude > 1e-6f ? (localTip - localBase).normalized : Vector3.forward;
                        var m = MakeSocket(host.transform, SocketNames[(int)SocketId.WeaponMuzzle], localTip);
                        m.localRotation = Quaternion.LookRotation(dir, Vector3.up);
                        arr[2] = m;
                    }
                }
                weaponSockets[wi] = arr;
            }
        }

        void SyncActiveWeaponSockets()
        {
            int idx = activeWeapon >= 0 ? activeWeapon : 0;
            if (weaponSockets != null && idx < weaponSockets.Length && weaponSockets[idx] != null)
            {
                sockets[(int)SocketId.WeaponBase] = weaponSockets[idx][0];
                sockets[(int)SocketId.WeaponTip] = weaponSockets[idx][1];
                sockets[(int)SocketId.WeaponMuzzle] = weaponSockets[idx][2];
            }
            else
            {
                var fallback = sockets[(int)SocketId.HandR] ? sockets[(int)SocketId.HandR] : transform;
                sockets[(int)SocketId.WeaponBase] = fallback;
                sockets[(int)SocketId.WeaponTip] = fallback;
                sockets[(int)SocketId.WeaponMuzzle] = fallback;
            }
        }

        static void ComputeWeaponEndpoints(Transform host, out Vector3 localBase, out Vector3 localTip)
        {
            localBase = Vector3.zero;
            localTip = new Vector3(0f, 0.6f, 0f);
            var mf = host.GetComponentInChildren<MeshFilter>(true);
            var smr = host.GetComponentInChildren<SkinnedMeshRenderer>(true);
            Bounds b;
            Transform src;
            if (mf && mf.sharedMesh) { b = mf.sharedMesh.bounds; src = mf.transform; }
            else if (smr && smr.sharedMesh) { b = smr.sharedMesh.bounds; src = smr.transform; }
            else return;

            var sz = b.size;
            var c = b.center;
            Vector3 pMin, pMax;
            if (sz.y >= sz.x && sz.y >= sz.z)
            {
                pMin = new Vector3(c.x, b.min.y + sz.y * 0.22f, c.z);
                pMax = new Vector3(c.x, b.max.y, c.z);
            }
            else if (sz.z >= sz.x && sz.z >= sz.y)
            {
                pMin = new Vector3(c.x, c.y, b.min.z + sz.z * 0.22f);
                pMax = new Vector3(c.x, c.y, b.max.z);
            }
            else
            {
                pMin = new Vector3(b.min.x + sz.x * 0.22f, c.y, c.z);
                pMax = new Vector3(b.max.x, c.y, c.z);
            }
            // 取离握柄原点更远的那端作为 Tip/Muzzle
            if (pMin.sqrMagnitude > pMax.sqrMagnitude) (pMin, pMax) = (pMax, pMin);
            if (src == host) { localBase = pMin; localTip = pMax; }
            else
            {
                localBase = host.InverseTransformPoint(src.TransformPoint(pMin));
                localTip = host.InverseTransformPoint(src.TransformPoint(pMax));
            }
        }

        static Transform FindExact(Transform[] all, string name)
        {
            foreach (var t in all)
                if (t && string.Equals(t.name, name, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        static Transform FindBone(Transform[] all, params string[] keys)
        {
            foreach (var k in keys)
            {
                foreach (var t in all)
                {
                    if (!t) continue;
                    var n = t.name.ToLowerInvariant();
                    if (n == k || n.EndsWith("_" + k) || n.EndsWith(":" + k) || n.Contains(k)) return t;
                }
            }
            return null;
        }

        static Transform MakeSocket(Transform parent, string name, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            return go.transform;
        }
    }
}
