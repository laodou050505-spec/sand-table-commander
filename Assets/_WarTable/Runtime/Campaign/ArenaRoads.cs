using System.Collections.Generic;
using UnityEngine;

namespace WarTable.Campaign
{
    // Follow the arena's two flanks and crossroad in board yards. Keep the outlying
    // village paths and the bridge on their original materials.
    internal static class ArenaRoads
    {
        public const float Width = BoardMap.RoadHalfWidth * 1.9f;
        readonly struct Segment
        {
            public readonly Vector2 start, along, normal;
            public readonly float length, offset, total;

            public Segment(Vector2 a, Vector2 b, float offset, float total)
            {
                start = a;
                length = (b-a).magnitude;
                along = (b-a)/length;
                normal = new Vector2(along.y, -along.x);
                this.offset = offset;
                this.total = total;
            }
        }

        static readonly List<Segment> segments = BuildSegments();

        static List<Segment> BuildSegments()
        {
            var result = new List<Segment>();
            for (int r = 0; r < 3; r++)
            {
                var line = BoardMap.Roads[r];
                float total = 0, offset = 0;
                for (int i=1; i<line.Length; i++) total += Vector2.Distance(line[i-1],line[i]);
                for (int i=1; i<line.Length; i++)
                {
                    var s = new Segment(line[i-1],line[i],offset,total);
                    result.Add(s);
                    offset += s.length;
                }
            }
            return result;
        }

        // Compute the scan coordinates once, never search the road network per pixel.
        // Fade out at crossroads and castle aprons where the nearest path changes.
        internal static Mesh RenderMesh(Mesh source)
        {
            var points = source.vertices;
            var coords = new Vector3[points.Length];
            for (int i=0; i<points.Length; i++)
            {
                var p = new Vector2(points[i].x,points[i].z) / BoardMap.Yard;
                var a = new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y));
                if (a.x>53 || a.y>53 || (a.x<29 && a.y>6 && a.y<26)) continue;
                float best = (Width+2)*(Width+2);
                foreach (var s in segments)
                {
                    var d = p-s.start;
                    float t = Mathf.Clamp(Vector2.Dot(d,s.along),0,s.length);
                    var delta = d-s.along*t;
                    if (delta.sqrMagnitude >= best) continue;
                    best = delta.sqrMagnitude;
                    float signed = Mathf.Sqrt(best) * Mathf.Sign(Vector2.Dot(delta,s.normal));
                    float junction = Mathf.Max(Mathf.Abs(a.x-37),a.y);
                    float fade = Mathf.Min(Mathf.InverseLerp(3,7,junction), Mathf.InverseLerp(4,10,(a-new Vector2(0,49)).magnitude));
                    fade *= 1-Mathf.InverseLerp(Width,Width+1,Mathf.Abs(signed));
                    coords[i] = new Vector3(.5f+signed/(2*Width), (s.offset+t)/s.total, fade);
                }
            }
            var mesh = Object.Instantiate(source);
            mesh.name = source.name;
            mesh.SetUVs(0,coords);
            return mesh;
        }

        // Sample both shoulders at a fixed density per yard, including horizontal roads.
        internal static void Scatter(System.Random rng, float spacing, System.Action<Vector2, Vector2, Vector2> place)
        {
            foreach (var s in segments)
                for (int bank=-1; bank<=1; bank+=2)
                    for (float t=spacing*(float)rng.NextDouble(); t<s.length; t+=spacing)
                    {
                        var normal = bank*s.normal;
                        place(s.start+s.along*t+normal*Width,s.along,normal);
                    }
        }

        // Reserve clear ground even when changing between skirmish and tower play.
        internal static bool Reserved(Vector2 p)
        {
            if (Mathf.Abs(p.x)>52 || Mathf.Abs(p.y)>47) return true;
            bool Near(Vector2 centre, float r) => (p-centre).sqrMagnitude < r*r;
            if (Near(BoardMap.MobaAltarPos,BoardMap.MobaAltarRadius+1.5f) ||
                Near(BoardMap.MobaHasteRunePos,BoardMap.MobaRuneRadius+1.5f) ||
                Near(BoardMap.MobaShieldRunePos,BoardMap.MobaRuneRadius+1.5f)) return true;
            foreach (var b in BoardMap.MobaBushes)
                if (Near(b,BoardMap.MobaBushRadius+.8f)) return true;
            foreach (var tower in BoardMap.MobaTowers)
                if (Near(new Vector2(tower.Cx,tower.Cz),tower.Radius+2.5f)) return true;
            foreach (var wall in BoardMap.MobaWalls)
                if (Mathf.Abs(p.x-wall.Cx)<wall.HalfW+1 && Mathf.Abs(p.y-wall.Cz)<wall.HalfD+1) return true;
            return false;
        }
    }
}
