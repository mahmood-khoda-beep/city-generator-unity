using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CityGen
{
    public class Mouth
    {
        public Vector2 p, d, l, r;
        public float w;
        public List<Vector2> stub;
    }

    public class Shape
    {
        public List<List<Vector2>> polys = new List<List<Vector2>>();
        public List<Mouth> mouths;
        public float z;
    }

    public class JunctionSolution
    {
        public List<Chain> roads = new List<Chain>();
        public List<Shape> shapes = new List<Shape>();
    }

    public static class Junctions
    {
        sealed class Arm { public int chain, end; public float w, angle, trim; }

        /// <summary>Trims roads at junctions, merging junctions too close to fit a road between them.</summary>
        public static JunctionSolution Solve(List<Chain> chains, HashSet<int> junctions, float radius)
        {
            var parent = junctions.ToDictionary(n => n, n => n);
            int Find(int n) { while (parent[n] != n) n = parent[n] = parent[parent[n]]; return n; }
            bool IsInner(Chain c, float total) => parent.ContainsKey(c.a) && parent.ContainsKey(c.b) &&
                Find(c.a) == Find(c.b) && total < 6 * c.width + 2 * radius;
            Dictionary<(int, int), float> trims;
            while (true)
            {
                var arms = new Dictionary<int, List<Arm>>();
                for (int ci = 0; ci < chains.Count; ci++)
                {
                    var c = chains[ci];
                    float total = Geo.Length(c.pts);
                    if (IsInner(c, total)) continue;
                    for (int end = 0; end < 2; end++)
                    {
                        int n = end == 0 ? c.a : c.b;
                        if (!parent.ContainsKey(n)) continue;
                        var pts = end == 0 ? c.pts : Enumerable.Reverse(c.pts).ToList();
                        var d = Geo.PointAt(pts, Mathf.Min(total, c.width + radius), out _) - pts[0];
                        int root = Find(n);
                        if (!arms.ContainsKey(root)) arms[root] = new List<Arm>();
                        arms[root].Add(new Arm { chain = ci, end = end, w = c.width, angle = Mathf.Atan2(d.y, d.x) });
                    }
                }
                trims = new Dictionary<(int, int), float>();
                foreach (var group in arms.Values)
                {
                    if (group.Count < 2) continue;
                    group.Sort((x, y) => x.angle.CompareTo(y.angle));
                    for (int i = 0; i < group.Count; i++)
                    {
                        Arm m = group[i], o = group[(i + 1) % group.Count];
                        float theta = Mathf.Repeat(o.angle - m.angle, 2 * Mathf.PI);
                        m.trim = Mathf.Max(m.trim, m.w * 0.5f);
                        if (theta >= 170 * Mathf.Deg2Rad) continue;
                        theta = Mathf.Max(theta, 25 * Mathf.Deg2Rad);
                        float corner = radius / Mathf.Tan(theta / 2);
                        foreach (var (x, y) in new[] { (m, o), (o, m) })
                        {
                            float need = (y.w + x.w * Mathf.Cos(theta)) / (2 * Mathf.Sin(theta)) + corner;
                            x.trim = Mathf.Max(x.trim, Mathf.Min(need, 3 * Mathf.Max(x.w, y.w)));
                        }
                    }
                    foreach (var m in group) trims[(m.chain, m.end)] = m.trim;
                }
                bool merged = false;
                for (int ci = 0; ci < chains.Count; ci++)
                {
                    var c = chains[ci];
                    if (!parent.ContainsKey(c.a) || !parent.ContainsKey(c.b) || Find(c.a) == Find(c.b)) continue;
                    trims.TryGetValue((ci, 0), out float t0);
                    trims.TryGetValue((ci, 1), out float t1);
                    if (Geo.Length(c.pts) < t0 + t1 + 1) { parent[Find(c.a)] = Find(c.b); merged = true; }
                }
                if (!merged) break;
            }

            var result = new JunctionSolution();
            var inner = new List<(int root, Chain c)>();
            var index = new List<int>();
            for (int ci = 0; ci < chains.Count; ci++)
            {
                var c = chains[ci];
                float total = Geo.Length(c.pts);
                if (IsInner(c, total)) { inner.Add((Find(c.a), c)); continue; }
                trims.TryGetValue((ci, 0), out float t0);
                trims.TryGetValue((ci, 1), out float t1);
                if (total - t0 - t1 < 1) continue;
                c.trimmed = Geo.Cut(c.pts, t0, t1);
                if (c.trimmed.Count < 2) continue;
                result.roads.Add(c);
                index.Add(ci);
            }

            var mouths = new Dictionary<int, List<Mouth>>();
            for (int r = 0; r < result.roads.Count; r++)
            {
                var c = result.roads[r];
                for (int end = 0; end < 2; end++)
                {
                    int n = end == 0 ? c.a : c.b;
                    if (!parent.ContainsKey(n)) continue;
                    var pts = end == 0 ? c.trimmed : Enumerable.Reverse(c.trimmed).ToList();
                    var full = end == 0 ? c.pts : Enumerable.Reverse(c.pts).ToList();
                    var d = (pts[1] - pts[0]).normalized;
                    var side = new Vector2(-d.y, d.x) * (c.width * 0.5f);
                    trims.TryGetValue((index[r], end), out float trim);
                    var stub = trim > 0.1f ? Geo.Cut(full, 0, Geo.Length(full) - trim) : new List<Vector2>();
                    int root = Find(n);
                    if (!mouths.ContainsKey(root)) mouths[root] = new List<Mouth>();
                    mouths[root].Add(new Mouth { p = pts[0], d = d, l = pts[0] + side, r = pts[0] - side, stub = stub, w = c.width });
                }
            }

            foreach (var pair in mouths)
            {
                var group = pair.Value;
                if (group.Count < 2) continue;
                var mid = group.Aggregate(Vector2.zero, (sum, m) => sum + m.p) / group.Count;
                group.Sort((x, y) => Mathf.Atan2(x.p.y - mid.y, x.p.x - mid.x).CompareTo(Mathf.Atan2(y.p.y - mid.y, y.p.x - mid.x)));
                var outline = new List<Vector2>();
                for (int i = 0; i < group.Count; i++)
                {
                    Mouth m = group[i], o = group[(i + 1) % group.Count];
                    var curve = Corner(m.l, m.d, o.r, o.d);
                    outline.Add(m.r);
                    outline.AddRange(curve.Take(curve.Count - 1));
                }
                var shape = new Shape { mouths = group };
                shape.polys.Add(outline);
                foreach (var m in group) // guarantees that every road end is connected
                    if (m.stub.Count > 1) shape.polys.AddRange(Geo.StripQuads(m.stub, m.w, 5));
                foreach (var (root, c) in inner)
                    if (root == pair.Key) shape.polys.AddRange(Geo.StripQuads(c.pts, c.width, 5));
                result.shapes.Add(shape);
            }
            return result;
        }

        /// <summary>Rounded kerb from mouth point a to mouth point b.</summary>
        static List<Vector2> Corner(Vector2 a, Vector2 da, Vector2 b, Vector2 db, int steps = 10)
        {
            var control = (a + b) * 0.5f;
            float cross = Geo.Cross(da, db);
            if (Mathf.Abs(cross) > 0.1f)
            {
                float t = Geo.Cross(b - a, db) / cross, u = Geo.Cross(b - a, da) / cross;
                if (t < 0 && u < 0) control = a + da * t;
            }
            var pts = new List<Vector2>();
            for (int i = 0; i <= steps; i++)
            {
                float f = i / (float)steps;
                pts.Add(Vector2.Lerp(Vector2.Lerp(a, control, f), Vector2.Lerp(control, b, f), f));
            }
            return pts;
        }
    }
}
