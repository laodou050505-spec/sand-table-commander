using System;
using System.Collections.Generic;
using UnityEngine;

namespace WarTable.Game
{
    // The same boot can be bound to several bones. Sample the skinned vertices
    // after the animation graph, including toe flex and lower-body crossfades.
    internal sealed class SoleGrounding
    {
        // The battle updates figures serially. Reuse one CPU skinning buffer
        // and find the boot indices just once per imported reference mesh.
        internal sealed class Buffer
        {
            public readonly SoleShadows Shadows = new();
            readonly Dictionary<Mesh, int[]> boots = new();
            readonly List<Vector3> vertices = new();
            Mesh scratch;

            // BoardBuilder and the campaign variants share a regular grid.
            // The diagonal runs from (1,0) to (0,1). Sample those exact planes,
            // since the coarser movement cache can cut across a ridge.
            Vector3[] surface;
            int width, depth;
            float invX, invZ;

            public void SetSurface(MeshCollider collider, Transform board)
            {
                surface = null;
                if (!collider || !collider.sharedMesh || !collider.sharedMesh.isReadable) return;
                var grid = collider.sharedMesh.vertices;
                if (grid.Length < 4) return;
                width = 1;
                while (width < grid.Length && grid[width].z == grid[0].z) width++;
                depth = grid.Length / width;
                if (width < 2 || depth < 2 || grid.Length != width * depth) return;
                var toBoard = board.worldToLocalMatrix * collider.transform.localToWorldMatrix;
                for (int i = 0; i < grid.Length; i++) grid[i] = toBoard.MultiplyPoint3x4(grid[i]);
                var span = grid[grid.Length-1] - grid[0];
                if (span.x <= 0 || span.z <= 0) return;
                invX = (width-1) / span.x;
                invZ = (depth-1) / span.z;
                for (int i = 0; i < grid.Length; i++)
                {
                    var d = grid[i] - grid[0];
                    if (Mathf.Abs(d.x * invX - i % width) > .001f ||
                        Mathf.Abs(d.z * invZ - i / width) > .001f) return;
                }
                surface = grid;
            }

            public float Height(Vector3 p, Func<float, float, (Vector3 pos, Vector3 up)> ground)
            {
                if (surface == null) return ground(p.x / BoardMap.Yard, p.z / BoardMap.Yard).pos.y;
                float x = Mathf.Clamp((p.x - surface[0].x) * invX, 0, width-1);
                float z = Mathf.Clamp((p.z - surface[0].z) * invZ, 0, depth-1);
                int col = Mathf.Min((int)x, width-2), row = Mathf.Min((int)z, depth-2);
                int cell = row * width + col;
                x -= col;
                z -= row;
                float b = surface[cell+1].y, c = surface[cell+width].y;
                return x+z <= 1
                    ? surface[cell].y * (1-x-z) + b*x + c*z
                    : surface[cell+width+1].y * (x+z-1) + b*(1-z) + c*(1-x);
            }

            public List<Vector3> Bake(SkinnedMeshRenderer skin)
            {
                if (!scratch)
                {
                    scratch = new Mesh { name = "Foot contact", hideFlags = HideFlags.DontSave };
                    scratch.MarkDynamic();
                }
                skin.BakeMesh(scratch);
                scratch.GetVertices(vertices);
                return vertices;
            }

            public int[] BootIndices(SkinnedMeshRenderer skin, Transform rider)
            {
                if (boots.TryGetValue(skin.sharedMesh, out var indices)) return indices;
                var rig = skin.bones;
                Transform Bone(string suffix) => Array.Find(rig, b => b && b.name.EndsWith(suffix, StringComparison.Ordinal));
                var left = Bone("LeftFoot");
                var right = Bone("RightFoot");
                if (!left || !right) return null;

                var a = rider.InverseTransformPoint(left.position);
                var b = rider.InverseTransformPoint(right.position);
                var toRider = rider.worldToLocalMatrix * SkinMatrix(skin);
                var points = Bake(skin);
                var selected = new List<int>();
                for (int i = 0; i < points.Count; i++)
                {
                    Vector3 p = toRider.MultiplyPoint3x4(points[i]);
                    Vector3 d = (p-a).sqrMagnitude < (p-b).sqrMagnitude ? p-a : p-b;
                    if (d.y < .10f && d.sqrMagnitude < .25f) selected.Add(i);
                }
                indices = selected.ToArray();
                boots.Add(skin.sharedMesh, indices);
                return indices;
            }

            public void Clear()
            {
                if (scratch) UnityEngine.Object.Destroy(scratch);
                scratch = null;
                Shadows.Clear();
                boots.Clear();
                surface = null;
            }
        }

        readonly Buffer buffer;
        readonly SkinnedMeshRenderer body;
        readonly int[] indices;
        readonly Vector3[] pose;
        readonly Transform left, right, toeL, toeR;
        bool valid;

        public SoleGrounding(Transform rider, Buffer buffer)
        {
            this.buffer = buffer;
            foreach (var skin in rider.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (skin.sharedMesh && (!body || skin.sharedMesh.vertexCount > body.sharedMesh.vertexCount))
                    body = skin;
            if (!body) return;
            indices = buffer.BootIndices(body, rider);
            if (indices == null || indices.Length == 0) return;
            pose = new Vector3[indices.Length];
            var rig = body.bones;
            Transform Bone(string suffix) => Array.Find(rig,b => b && b.name.EndsWith(suffix,StringComparison.Ordinal));
            left = Bone("LeftFoot"); right = Bone("RightFoot");
            toeL = Bone("LeftToeBase"); toeR = Bone("RightToeBase");
        }

        // BakeMesh has already applied the renderer's scale.
        static Matrix4x4 SkinMatrix(SkinnedMeshRenderer skin) =>
            Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);

        public void Place(Transform rider, Transform root, bool animated,
                          Func<float, float, (Vector3 pos, Vector3 up)> ground, bool elevated, float size)
        {
            if (pose == null || !body) return;
            if (animated || !valid)
            {
                var points = buffer.Bake(body);
                var local = rider.worldToLocalMatrix * SkinMatrix(body);
                for (int i = 0; i < indices.Length; i++)
                    pose[i] = local.MultiplyPoint3x4(points[indices[i]]);
                valid = true;
            }

            var table = root.parent;
            var toTable = table.worldToLocalMatrix * rider.localToWorldMatrix;
            float floor = root.localPosition.y;
            bool cast = !elevated && left && right && toeL && toeR &&
                        body.enabled && !body.forceRenderingOff && body.gameObject.activeInHierarchy;
            var l = cast ? table.InverseTransformPoint(left.position) : Vector3.zero;
            var r = cast ? table.InverseTransformPoint(right.position) : Vector3.zero;
            float liftL = float.NegativeInfinity, liftR = float.NegativeInfinity;
            foreach (var point in pose)
            {
                Vector3 p = toTable.MultiplyPoint3x4(point);
                float y = elevated ? floor : buffer.Height(p, ground);
                if (!cast || (p-l).sqrMagnitude < (p-r).sqrMagnitude) liftL = Mathf.Max(liftL,y-p.y);
                else liftR = Mathf.Max(liftR,y-p.y);
            }
            float lift = Mathf.Max(liftL,liftR);
            if (cast)
            {
                // Use the gap left after applying the same lift to both boots.
                buffer.Shadows.Foot(l,table.InverseTransformPoint(toeL.position),lift-liftL,size,buffer,ground);
                buffer.Shadows.Foot(r,table.InverseTransformPoint(toeR.position),lift-liftR,size,buffer,ground);
            }
            // Translate the visual child only. The pivot and gameplay
            // collision stay put, and the other foot remains free to swing.
            rider.position += table.TransformVector(Vector3.up * lift);
        }
    }
}
