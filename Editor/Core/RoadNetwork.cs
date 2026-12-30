using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CityGen
{
    public struct Line
    {
        public List<Vector2> pts; public float width; public int kind; // 0 street, 1 highway, 2 drawn narrow road
        public Line(List<Vector2> pts, float width, int kind) { this.pts = pts; this.width = width; this.kind = kind; }
    }

    public class Graph
    {
        public List<Vector2> nodes = new List<Vector2>();
        public Dictionary<(int, int), (float width, int kind)> edges = new Dictionary<(int, int), (float, int)>();
    }

    public class Chain
    {
        public int a, b;
        public float width;
        public int kind;
        public List<Vector2> pts, trimmed;
    }

    public static class RoadNetwork
    {
        /// <summary>Turns road lines into a connected planar graph.</summary>
        public static Graph Split(List<Line> lines, float cell = 30f, float tol = 0.3f)
        {
            var segs = new List<(int line, Vector2 a, Vector2 b)>();
            for (int li = 0; li < lines.Count; li++)
                for (int i = 1; i < lines[li].pts.Count; i++)
                    segs.Add((li, lines[li].pts[i - 1], lines[li].pts[i]));
            var grid = new Hash2D<int>(cell);
            var splits = new List<Vector2>[segs.Count];
            for (int k = 0; k < segs.Count; k++)
            {
                var (_, a, b) = segs[k];
                float x0 = Mathf.Min(a.x, b.x) - tol, y0 = Mathf.Min(a.y, b.y) - tol;
                float x1 = Mathf.Max(a.x, b.x) + tol, y1 = Mathf.Max(a.y, b.y) + tol;
                splits[k] = new List<Vector2>();
                foreach (int l in grid.Query(x0, y0, x1, y1).Distinct().ToList())
                {
                    var (_, c, d) = segs[l];
                    if (Geo.SegmentHit(a, b, c, d, out var hit)) { splits[k].Add(hit); splits[l].Add(hit); }
                    // end of one road touching the side of another (T junction)
                    if (Geo.SegDist(a, c, d) <= tol) splits[l].Add(a);
                    if (Geo.SegDist(b, c, d) <= tol) splits[l].Add(b);
                    if (Geo.SegDist(c, a, b) <= tol) splits[k].Add(c);
                    if (Geo.SegDist(d, a, b) <= tol) splits[k].Add(d);
                }
                grid.Add(k, x0, y0, x1, y1);
            }

            var graph = new Graph();
            var lookup = new Dictionary<(int, int), List<int>>();
            int Node(Vector2 p)
            {
                int kx = Mathf.FloorToInt(p.x / tol), ky = Mathf.FloorToInt(p.y / tol);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        if (lookup.TryGetValue((kx + dx, ky + dy), out var near))
                            foreach (int n in near)
                                if ((graph.nodes[n] - p).magnitude <= tol) return n;
                if (!lookup.ContainsKey((kx, ky))) lookup[(kx, ky)] = new List<int>();
                lookup[(kx, ky)].Add(graph.nodes.Count);
                graph.nodes.Add(p);
                return graph.nodes.Count - 1;
            }

            for (int k = 0; k < segs.Count; k++)
            {
                var (li, a, b) = segs[k];
                var all = new List<Vector2>(splits[k]) { a, b };
                var ids = all.OrderBy(p => Vector2.Dot(p - a, b - a)).Select(Node).ToList();
                for (int i = 1; i < ids.Count; i++)
                {
                    int u = ids[i - 1], v = ids[i];
                    if (u == v) continue;
                    var key = (Math.Min(u, v), Math.Max(u, v));
                    if (!graph.edges.TryGetValue(key, out var old) || lines[li].width > old.width)
                        graph.edges[key] = (lines[li].width, lines[li].kind);
                }
            }
            return graph;
        }

        /// <summary>Joins graph edges into roads that run from junction to junction.</summary>
        public static List<Chain> Chains(Graph g, out HashSet<int> junctions)
        {
            var adj = new Dictionary<int, List<int>>();
            void Join(int u, int v) { if (!adj.TryGetValue(u, out var l)) adj[u] = l = new List<int>(); l.Add(v); }
            foreach (var (u, v) in g.edges.Keys) { Join(u, v); Join(v, u); }
            (float, int) Info(int u, int v) => g.edges[(Math.Min(u, v), Math.Max(u, v))];
            var stops = new HashSet<int>();
            foreach (var pair in adj)
            {
                int n = pair.Key;
                if (pair.Value.Count != 2) { stops.Add(n); continue; }
                int a = pair.Value[0], b = pair.Value[1];
                float turn = Geo.Angle(g.nodes[n] - g.nodes[a], g.nodes[b] - g.nodes[n]);
                if (turn > 35 * Mathf.Deg2Rad || !Info(n, a).Equals(Info(n, b))) stops.Add(n);
            }
            var used = new HashSet<(int, int)>();
            var chains = new List<Chain>();
            foreach (int start in stops.Concat(adj.Keys))
                foreach (int next in adj[start])
                {
                    if (!used.Add((Math.Min(start, next), Math.Max(start, next)))) continue;
                    var path = new List<int> { start, next };
                    while (!stops.Contains(path[path.Count - 1]) && path[path.Count - 1] != start)
                    {
                        int u = path[path.Count - 2], v = path[path.Count - 1];
                        int w = adj[v][0] != u ? adj[v][0] : adj[v][1];
                        used.Add((Math.Min(v, w), Math.Max(v, w)));
                        path.Add(w);
                    }
                    var (width, kind) = Info(start, next);
                    chains.Add(new Chain
                    {
                        a = path[0], b = path[path.Count - 1], width = width, kind = kind,
                        pts = path.Select(n => g.nodes[n]).ToList()
                    });
                }
            junctions = new HashSet<int>(stops.Where(n => adj[n].Count > 1));
            return chains;
        }
    }
}
