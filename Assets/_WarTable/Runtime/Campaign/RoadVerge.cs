using System.Collections.Generic;
using UnityEngine;
using WarTable.Game;

namespace WarTable.Campaign
{
    // Shared by the stone and grass builders during stage setup, in board yards.
    internal sealed class RoadVerge
    {
        readonly int side;
        readonly bool siege;
        readonly BattleView view;
        public readonly bool Arena;
        public readonly float Width;
        public readonly int Chapter;
        // Select geometry once at scene construction, never from head motion.
        public readonly bool Lightweight = Application.platform == RuntimePlatform.Android;
        // One set of sites for the trees, the rocky foot of each stand and
        // its understory. Height steps down towards the open field.
        public readonly List<(Vector2 centre, float size, bool trees)> Groves = new();
        public readonly List<Vector3> RootShadows = new();

        public RoadVerge(BattleView view)
        {
            this.view = view;
            Arena = true;
            Lightweight = true; // Two lanes and a crossroad share one mobile geometry budget.
            Width = ArenaRoads.Width;
        }

        public RoadVerge(BattleView view, int side, bool siege, bool boss, int chapter)
        {
            this.view = view;
            this.side = side;
            this.siege = siege;
            Chapter = chapter;
            Width = chapter==0 ? 5.3f + (siege ? .65f : 0) + (boss ? .5f : 0)
                               : 2.6f + (siege ? 1.5f : 0) + (boss ? 1f : 0);
            void Stand(float x, float z, float size, bool trees = false)
            {
                x *= side;
                if (siege && Mathf.Abs(z+10.5f) < 10) return;
                Groves.Add((new Vector2(x,z),size,trees));
            }
            // Leave breaks along the flanks for sight lines, the watchtower
            // near (35,-29), baggage train, and the gate apron.
            Stand(-41,-34,.88f,true); Stand(-33,-25,.79f);
            Stand(-39,-14,1.06f,true); Stand(-25,-6,.78f);
            Stand(-34,5,.97f,true); Stand(-19,13,.70f);
            Stand(-43,25,1.08f,true); Stand(-33,30,.92f); Stand(-38,41,.84f,true);
            Stand(44,-37,.90f,true); Stand(27,-23,.83f);
            Stand(39,-19,1.13f,true); Stand(31,-3,.86f,true); Stand(21,1,.71f);
            Stand(45,10,.99f,true); Stand(29,17,.89f);
            Stand(36,27,1.09f,true); Stand(41,38,.92f,true);
            Stand(18,38,.69f); Stand(-22,34,.69f);
        }

        public void Build(Transform parent, Texture grain, Transform scatter)
        {
            var stones = new GameObject("Roadside stones");
            stones.transform.SetParent(parent,false);
            var contact = stones.AddComponent<RoadStones>().Build(this,grain);
            var grass = new GameObject("Roadside grass");
            grass.transform.SetParent(parent,false);
            grass.AddComponent<RoadGrass>().Build(this,scatter,contact);
        }

        public float Ground(float x, float z) => view.SurfaceY(x,z) / BoardMap.Yard;
        public bool Gate(float z) => siege && Mathf.Abs(z+10.5f) < 5.5f;

        // Same centre line and apron as TerrainSplat.approachBend.
        public float Bend(float z) => side * Mathf.Sin(z*.086f)*3.7f *
            (siege ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(3,25,Mathf.Abs(z+10.5f))) : 1);
        public float Across(float x, float z) => Arena ? BoardMap.RoadDistance(x,z) : Mathf.Abs(x - Bend(z));

        // Broad sweeps of exposed shale, interrupted by softer pockets of soil.
        public float Exposure(float x, float z) =>
            .67f * Mathf.PerlinNoise(112+x*.23f+z*.078f, 178+z*.123f) +
            .33f * Mathf.PerlinNoise(331+x*.73f, 209+z*.37f);

        public readonly struct Stone
        {
            public readonly Vector2 centre, axis;
            public readonly float radius, aspect;
            public Stone(float x, float z, float radius, float aspect, Quaternion rotation)
            {
                centre = new Vector2(x,z);
                var d = rotation * Vector3.right;
                axis = new Vector2(d.x,d.z);
                this.radius = radius;
                this.aspect = aspect;
            }
            public bool Covers(Vector2 root)
            {
                var d = root - centre;
                float along = Vector2.Dot(axis,d);
                float across = (axis.x*d.y - axis.y*d.x)/aspect;
                float margin = radius*1.08f+.012f;
                return along*along + across*across < margin*margin;
            }
        }

        readonly Dictionary<Vector2Int,List<Stone>> cells = new();
        public readonly List<Stone> Slabs = new();
        static Vector2Int Cell(Vector2 p) => Vector2Int.FloorToInt(p * .5f);

        public void MarkStone(Stone s)
        {
            if (s.radius >= .23f) Slabs.Add(s);
            var pad = Vector2.one * (s.radius*1.08f+.012f);
            var lo = Cell(s.centre-pad);
            var hi = Cell(s.centre+pad);
            for (int i=lo.x; i<=hi.x; i++)
                for (int j=lo.y; j<=hi.y; j++)
                {
                    var key = new Vector2Int(i,j);
                    if (!cells.TryGetValue(key,out var batch)) cells[key] = batch = new List<Stone>();
                    batch.Add(s);
                }
        }

        public bool OnStone(Vector2 root)
        {
            if (cells.TryGetValue(Cell(root),out var batch))
                foreach (var stone in batch) if (stone.Covers(root)) return true;
            return false;
        }
    }
}
