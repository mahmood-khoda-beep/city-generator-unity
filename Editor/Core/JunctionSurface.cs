using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CityGen
{
    /// <summary>Triangulates the union of the junction polygons and traces its kerbs.</summary>
    public class JunctionSurface
    {
        public List<Vector2> points = new List<Vector2>();
        public List<int[]> triangles = new List<int[]>(); // all clockwise seen from above
        public List<List<Vector2>> kerbs = new List<List<Vector2>>();

        /// <summary>Shapes whose boxes overlap are triangulated together.</summary>
        public static List<List<Shape>> Cluster(List<Shape> shapes)
        {
            var boxes = shapes.Select(s =>
            {
                var all = s.polys.SelectMany(p => p).ToList();
                return (x0: all.Min(p => p.x), y0: all.Min(p => p.y), x1: all.Max(p => p.x), y1: all.Max(p => p.y));
            }).ToList();
            var parent = Enumerable.Range(0, shapes.Count).ToArray();
            int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
            for (int i = 0; i < shapes.Count; i++)
                for (int j = i + 1; j < shapes.Count; j++)
                    if (boxes[i].x0 <= boxes[j].x1 && boxes[j].x0 <= boxes[i].x1 &&
                        boxes[i].y0 <= boxes[j].y1 && boxes[j].y0 <= boxes[i].y1)
                        parent[Find(i)] = Find(j);
            return Enumerable.Range(0, shapes.Count).GroupBy(Find).Select(g => g.Select(i => shapes[i]).ToList()).ToList();
        }

        public static JunctionSurface Build(List<Shape> cluster)
        {
            var polys = cluster.SelectMany(s => s.polys).ToList();
            // make the outlines planar: split them wherever they cross or touch
            var lines = polys.Select(p => new Line(new List<Vector2>(p) { p[0] }, 1, 0)).ToList();
            var graph = RoadNetwork.Split(lines, 5f, 0.02f);
            var result = new JunctionSurface();
            var tris = Delaunay.Conforming(graph.nodes, graph.edges.Keys.ToList(), out var co);

            var covered = tris.Select(t => Geo.PolysDistance((co[t[0]] + co[t[1]] + co[t[2]]) / 3, polys) <= 0.01f).ToArray();
            FillHoles(co, tris, covered, 80f);

            var used = new Dictionary<int, int>();
            var count = new Dictionary<(int, int), int>();
            for (int i = 0; i < tris.Count; i++)
            {
                if (!covered[i]) continue;
                var t = tris[i];
                var face = new int[3];
                for (int k = 0; k < 3; k++)
                {
                    if (!used.TryGetValue(t[k], out face[k]))
                    {
                        used[t[k]] = face[k] = result.points.Count;
                        result.points.Add(co[t[k]]);
                    }
                }
                if (Geo.Cross(co[t[1]] - co[t[0]], co[t[2]] - co[t[0]]) > 0) (face[1], face[2]) = (face[2], face[1]);
                result.triangles.Add(face);
                for (int k = 0; k < 3; k++)
                {
                    var key = Key(face[k], face[(k + 1) % 3]);
                    count.TryGetValue(key, out int n);
                    count[key] = n + 1;
                }
            }
            result.TraceKerbs(count, cluster);
            return result;
        }

        static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

        /// <summary>The outer edge of the surface, leaving road ends open.</summary>
        void TraceKerbs(Dictionary<(int, int), int> count, List<Shape> cluster)
        {
            var adj = new Dictionary<int, HashSet<int>>();
            foreach (var pair in count)
            {
                if (pair.Value != 1) continue;
                var (a, b) = pair.Key;
                var mid = (points[a] + points[b]) / 2;
                if (cluster.Any(s => s.mouths.Any(m => Geo.SegDist(mid, m.l, m.r) <= 0.3f))) continue;
                if (!adj.ContainsKey(a)) adj[a] = new HashSet<int>();
                if (!adj.ContainsKey(b)) adj[b] = new HashSet<int>();
                adj[a].Add(b);
                adj[b].Add(a);
            }
            while (adj.Count > 0)
            {
                int start = adj.Keys.FirstOrDefault(v => adj[v].Count == 1);
                if (!adj.ContainsKey(start) || adj[start].Count != 1) start = adj.Keys.First();
                var path = new List<int> { start };
                while (adj.TryGetValue(path[path.Count - 1], out var near) && near.Count > 0)
                {
                    int a = path[path.Count - 1], b = near.First();
                    near.Remove(b);
                    adj[b].Remove(a);
                    if (near.Count == 0) adj.Remove(a);
                    if (adj[b].Count == 0) adj.Remove(b);
                    path.Add(b);
                }
                if (path.Count > 1) kerbs.Add(path.Select(i => points[i]).ToList());
            }
        }

        static void FillHoles(List<Vector2> co, List<int[]> tris, bool[] covered, float largest)
        {
            var sides = new Dictionary<(int, int), List<int>>();
            for (int i = 0; i < tris.Count; i++)
                for (int k = 0; k < 3; k++)
                {
                    var key = Key(tris[i][k], tris[i][(k + 1) % 3]);
                    if (!sides.TryGetValue(key, out var l)) sides[key] = l = new List<int>();
                    l.Add(i);
                }
            var seen = new HashSet<int>();
            for (int start = 0; start < tris.Count; start++)
            {
                if (covered[start] || !seen.Add(start)) continue;
                var region = new List<int>();
                var stack = new Stack<int>();
                stack.Push(start);
                float area = 0;
                bool enclosed = true;
                while (stack.Count > 0)
                {
                    int i = stack.Pop();
                    region.Add(i);
                    area += Mathf.Abs(Geo.Cross(co[tris[i][1]] - co[tris[i][0]], co[tris[i][2]] - co[tris[i][0]])) * 0.5f;
                    for (int k = 0; k < 3; k++)
                    {
                        var list = sides[Key(tris[i][k], tris[i][(k + 1) % 3])];
                        if (list.Count < 2) enclosed = false;
                        foreach (int j in list) if (!covered[j] && seen.Add(j)) stack.Push(j);
                    }
                }
                if (enclosed && area <= largest) foreach (int i in region) covered[i] = true;
            }
        }
    }

    /// <summary>Bowyer-Watson Delaunay; missing outline edges are recovered by splitting them.</summary>
    public static class Delaunay
    {
        sealed class Tri { public int a, b, c; public double cx, cy, r2; public bool dead; }

        public static List<int[]> Conforming(List<Vector2> input, List<(int, int)> constraints, out List<Vector2> points)
        {
            double ox = input.Average(p => (double)p.x), oy = input.Average(p => (double)p.y);
            var pts = new List<(double x, double y)>();
            var random = new System.Random(1);
            points = new List<Vector2>(input);
            void AddPoint(Vector2 p) => // a tiny jitter avoids exactly cocircular grids
                pts.Add((p.x - ox + (random.NextDouble() - 0.5) * 2e-4, p.y - oy + (random.NextDouble() - 0.5) * 2e-4));
            foreach (var p in input) AddPoint(p);

            double span = 1;
            foreach (var p in pts) span = Math.Max(span, Math.Max(Math.Abs(p.x), Math.Abs(p.y)));
            var super = new[] { (-20 * span, -10 * span), (20 * span, -10 * span), (0.0, 20 * span) };
            (double x, double y) P(int i) => i < 0 ? super[-i - 1] : pts[i];

            Tri Make(int a, int b, int c)
            {
                var (ax, ay) = P(a);
                var (bx, by) = P(b);
                var (cx, cy) = P(c);
                double bX = bx - ax, bY = by - ay, cX = cx - ax, cY = cy - ay;
                double d = 2 * (bX * cY - bY * cX);
                if (Math.Abs(d) < 1e-12) d = d < 0 ? -1e-12 : 1e-12;
                double ux = (cY * (bX * bX + bY * bY) - bY * (cX * cX + cY * cY)) / d;
                double uy = (bX * (cX * cX + cY * cY) - cX * (bX * bX + bY * bY)) / d;
                return new Tri { a = a, b = b, c = c, cx = ax + ux, cy = ay + uy, r2 = ux * ux + uy * uy };
            }

            var tris = new List<Tri> { Make(-1, -2, -3) };
            void Insert(int i)
            {
                var (x, y) = pts[i];
                var boundary = new Dictionary<(int, int), (int u, int v)>();
                foreach (var t in tris)
                {
                    double dx = x - t.cx, dy = y - t.cy;
                    if (dx * dx + dy * dy > t.r2) continue;
                    t.dead = true;
                    foreach (var (u, v) in new[] { (t.a, t.b), (t.b, t.c), (t.c, t.a) })
                    {
                        var key = u < v ? (u, v) : (v, u);
                        if (!boundary.Remove(key)) boundary[key] = (u, v);
                    }
                }
                tris.RemoveAll(t => t.dead);
                foreach (var (u, v) in boundary.Values) tris.Add(Make(u, v, i));
            }
            for (int i = 0; i < pts.Count; i++) Insert(i);

            var pending = new List<(int, int)>(constraints);
            for (int round = 0; round < 10 && pending.Count > 0; round++)
            {
                var have = new HashSet<(int, int)>();
                foreach (var t in tris)
                    foreach (var (u, v) in new[] { (t.a, t.b), (t.b, t.c), (t.c, t.a) })
                        have.Add(u < v ? (u, v) : (v, u));
                var next = new List<(int, int)>();
                foreach (var (a, b) in pending)
                {
                    if (have.Contains(a < b ? (a, b) : (b, a))) continue;
                    if ((points[a] - points[b]).magnitude < 0.05f) continue;
                    int m = points.Count;
                    points.Add((points[a] + points[b]) / 2);
                    AddPoint(points[m]);
                    Insert(m);
                    next.Add((a, m));
                    next.Add((m, b));
                }
                pending = next;
            }
            return tris.Where(t => t.a >= 0 && t.b >= 0 && t.c >= 0).Select(t => new[] { t.a, t.b, t.c }).ToList();
        }
    }
}
