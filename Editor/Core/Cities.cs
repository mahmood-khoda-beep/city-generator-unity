using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CityGen
{
    public struct Site { public Vector2 pos; public float radius; public float angle; public int connections; }

    /// <summary>One city (possibly several merged markers) and its street grid.</summary>
    public class City
    {
        public readonly List<Site> discs = new List<Site>();
        readonly List<(Vector2 a, Vector2 b, float r)> capsules = new List<(Vector2, Vector2, float)>();
        public Vector2 center, u, v;
        public float radius;
        public int connections;
        public List<Vector2> nodes = new List<Vector2>();
        public List<(int, int)> edges = new List<(int, int)>();

        public static List<City> Merge(List<Site> sites, CityGeneratorSettings s)
        {
            var parent = Enumerable.Range(0, sites.Count).ToArray();
            int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
            var links = new List<(int, int)>();
            for (int i = 0; i < sites.Count; i++)
                for (int j = i + 1; j < sites.Count; j++)
                    if ((sites[i].pos - sites[j].pos).magnitude <= sites[i].radius + sites[j].radius + s.mergeDistance)
                    {
                        links.Add((i, j));
                        parent[Find(i)] = Find(j);
                    }
            var result = new List<City>();
            foreach (var group in Enumerable.Range(0, sites.Count).GroupBy(Find))
            {
                var city = new City();
                Site big = sites[group.First()];
                foreach (int i in group)
                {
                    city.discs.Add(sites[i]);
                    if (sites[i].radius > big.radius) big = sites[i];
                    city.connections = Mathf.Max(city.connections, sites[i].connections);
                }
                foreach (var (i, j) in links)
                    if (group.Contains(i))
                        city.capsules.Add((sites[i].pos, sites[j].pos,
                                           Mathf.Max(Mathf.Min(sites[i].radius, sites[j].radius) * 0.7f, s.blockSize)));
                city.center = big.pos;
                city.radius = big.radius;
                city.u = new Vector2(Mathf.Cos(big.angle), Mathf.Sin(big.angle));
                city.v = new Vector2(-city.u.y, city.u.x);
                result.Add(city);
            }
            return result;
        }

        public bool Inside(Vector2 p, float margin = 0) =>
            discs.Any(d => (p - d.pos).magnitude <= d.radius + margin) ||
            capsules.Any(c => Geo.SegDist(p, c.a, c.b) <= c.r + margin);

        public void BuildGrid(HeightGrid terrain, CityGeneratorSettings s)
        {
            float step = s.blockSize, w = s.streetWidth * 0.5f;
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
            foreach (var d in discs)
                foreach (float ox in new[] { -d.radius, d.radius })
                    foreach (float oy in new[] { -d.radius, d.radius })
                    {
                        var p = d.pos + new Vector2(ox, oy) - center;
                        u0 = Mathf.Min(u0, Vector2.Dot(p, u)); u1 = Mathf.Max(u1, Vector2.Dot(p, u));
                        v0 = Mathf.Min(v0, Vector2.Dot(p, v)); v1 = Mathf.Max(v1, Vector2.Dot(p, v));
                    }
            var grid = new Dictionary<(int, int), Vector2>();
            for (int i = Mathf.FloorToInt(u0 / step); i <= Mathf.CeilToInt(u1 / step); i++)
                for (int j = Mathf.FloorToInt(v0 / step); j <= Mathf.CeilToInt(v1 / step); j++)
                {
                    var p = center + u * (i * step) + v * (j * step);
                    if (!Inside(p)) continue;
                    if (new[] { -w, w }.All(a => new[] { -w, w }.All(b => terrain.Height(p.x + a, p.y + b).HasValue)))
                        grid[(i, j)] = p;
                }
            var adj = new Dictionary<(int, int), List<(int, int)>>();
            float limit = Mathf.Tan(s.maxStreetSlope * Mathf.Deg2Rad);
            foreach (var pair in grid)
            {
                var key = pair.Key;
                foreach (var other in new[] { (key.Item1 + 1, key.Item2), (key.Item1, key.Item2 + 1) })
                {
                    if (!grid.TryGetValue(other, out var q)) continue;
                    bool ok = true;
                    float? last = null;
                    for (int t = 0; t < 7 && ok; t++)
                    {
                        var m = Vector2.Lerp(pair.Value, q, t / 6f);
                        var z = terrain.Height(m.x, m.y);
                        ok = z.HasValue && (!last.HasValue || Mathf.Abs(z.Value - last.Value) <= limit * step / 6);
                        last = z;
                    }
                    if (!ok) continue;
                    if (!adj.ContainsKey(key)) adj[key] = new List<(int, int)>();
                    if (!adj.ContainsKey(other)) adj[other] = new List<(int, int)>();
                    adj[key].Add(other);
                    adj[other].Add(key);
                }
            }
            // keep only the largest connected street network
            var seen = new HashSet<(int, int)>();
            var best = new List<(int, int)>();
            foreach (var start in adj.Keys)
            {
                if (!seen.Add(start)) continue;
                var comp = new List<(int, int)>();
                var stack = new Stack<(int, int)>();
                stack.Push(start);
                while (stack.Count > 0)
                {
                    var n = stack.Pop();
                    comp.Add(n);
                    foreach (var m in adj[n]) if (seen.Add(m)) stack.Push(m);
                }
                if (comp.Count > best.Count) best = comp;
            }
            var index = new Dictionary<(int, int), int>();
            foreach (var k in best) { index[k] = nodes.Count; nodes.Add(grid[k]); }
            foreach (var a in best)
                foreach (var b in adj[a])
                    if (index[a] < index[b]) edges.Add((index[a], index[b]));
        }
    }
}
