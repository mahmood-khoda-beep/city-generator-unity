using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CityGen
{
    public static class Highways
    {
        sealed class Heap
        {
            readonly List<(float key, int node)> a = new List<(float, int)>();
            public int Count => a.Count;
            public void Push(float key, int node)
            {
                a.Add((key, node));
                for (int i = a.Count - 1; i > 0 && a[i].key < a[(i - 1) / 2].key; i = (i - 1) / 2)
                    (a[i], a[(i - 1) / 2]) = (a[(i - 1) / 2], a[i]);
            }
            public int Pop()
            {
                int top = a[0].node;
                a[0] = a[a.Count - 1];
                a.RemoveAt(a.Count - 1);
                for (int i = 0; ;)
                {
                    int l = 2 * i + 1, r = l + 1, m = i;
                    if (l < a.Count && a[l].key < a[m].key) m = l;
                    if (r < a.Count && a[r].key < a[m].key) m = r;
                    if (m == i) return top;
                    (a[i], a[m]) = (a[m], a[i]);
                    i = m;
                }
            }
        }

        /// <summary>Cheapest route over the terrain: avoids steep ground and city blocks.</summary>
        public static List<Vector2> AStar(HeightGrid terrain, List<City> cities, Vector2 start, Vector2 goal, CityGeneratorSettings s)
        {
            Vector2 lo = terrain.Min, hi = terrain.Max;
            float cell = Mathf.Max(s.highwayWidth * 1.5f, Mathf.Max(hi.x - lo.x, hi.y - lo.y) / 160);
            int nx = Mathf.Max(1, (int)((hi.x - lo.x) / cell)), ny = Mathf.Max(1, (int)((hi.y - lo.y) / cell));
            float cx = (hi.x - lo.x) / nx, cy = (hi.y - lo.y) / ny;
            Vector2 Pos(int n) => new Vector2(lo.x + (n % nx + 0.5f) * cx, lo.y + (n / nx + 0.5f) * cy);
            int Node(Vector2 p) => Mathf.Clamp((int)((p.y - lo.y) / cy), 0, ny - 1) * nx + Mathf.Clamp((int)((p.x - lo.x) / cx), 0, nx - 1);
            var cache = new Dictionary<int, (float z, bool town)>();
            (float z, bool town) Info(int n)
            {
                if (!cache.TryGetValue(n, out var value))
                {
                    var p = Pos(n);
                    cache[n] = value = (terrain.HeightOrNear(p.x, p.y), cities.Any(c => c.Inside(p, s.highwayWidth)));
                }
                return value;
            }
            int from = Node(start), to = Node(goal);
            var queue = new Heap();
            queue.Push(0, from);
            var cost = new Dictionary<int, float> { [from] = 0 };
            var came = new Dictionary<int, int>();
            while (queue.Count > 0)
            {
                int n = queue.Pop();
                if (n == to) break;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int x = n % nx + dx, y = n / nx + dy;
                        if ((dx == 0 && dy == 0) || x < 0 || x >= nx || y < 0 || y >= ny) continue;
                        int m = y * nx + x;
                        float d = new Vector2(dx * cx, dy * cy).magnitude;
                        var next = Info(m);
                        float slope = Mathf.Abs(next.z - Info(n).z) / d;
                        float step = d * (1 + s.slopeAvoidance * slope * slope * 40);
                        if (next.town) step *= 6;
                        float total = cost[n] + step;
                        if (cost.TryGetValue(m, out var old) && total >= old) continue;
                        cost[m] = total;
                        came[m] = n;
                        queue.Push(total + (Pos(m) - Pos(to)).magnitude, m);
                    }
            }
            var path = new List<int> { to };
            while (came.ContainsKey(path[path.Count - 1])) path.Add(came[path[path.Count - 1]]);
            path.Reverse();
            var pts = new List<Vector2> { start };
            for (int i = 1; i < path.Count - 1; i++) pts.Add(Pos(path[i]));
            pts.Add(goal);
            for (int pass = 0; pass < 12; pass++) // smooth the grid staircase
            {
                var next = new List<Vector2>(pts);
                for (int i = 1; i < pts.Count - 1; i++) next[i] = (pts[i - 1] + pts[i] * 2 + pts[i + 1]) / 4;
                pts = next;
            }
            return pts;
        }

        /// <summary>City pairs to join, nearest first, respecting each city's connection count.</summary>
        public static List<(int, int)> Links(List<City> cities)
        {
            var pairs = new List<(float d, int i, int j)>();
            for (int i = 0; i < cities.Count; i++)
                for (int j = i + 1; j < cities.Count; j++)
                    pairs.Add(((cities[i].center - cities[j].center).magnitude, i, j));
            pairs.Sort();
            var parent = Enumerable.Range(0, cities.Count).ToArray();
            var free = cities.Select(c => c.connections).ToArray();
            var spare = (int[])free.Clone();
            int groups = cities.Count;
            int Find(int i) { while (parent[i] != i) i = parent[i]; return i; }
            var links = new List<(int, int)>();
            void Link(int i, int j) { links.Add((i, j)); free[i]--; free[j]--; }
            foreach (var (_, i, j) in pairs)
            {
                int a = Find(i), b = Find(j);
                if (a == b || free[i] <= 0 || free[j] <= 0) continue;
                // do not close a group off while other cities still need to reach it
                if (groups > 2 && spare[a] + spare[b] - 2 == 0) continue;
                Link(i, j);
                parent[a] = b;
                spare[b] += spare[a] - 2;
                groups--;
            }
            foreach (var (_, i, j) in pairs)
                if (!links.Contains((i, j)) && free[i] > 0 && free[j] > 0) Link(i, j);
            return links;
        }

        /// <summary>The parts of a new highway that need building; elsewhere it reuses earlier ones.</summary>
        public static List<List<Vector2>> FollowExisting(List<Vector2> path, List<List<Vector2>> built, float reach)
        {
            var fine = Geo.Resample(path, reach * 0.25f);
            var pieces = new List<List<Vector2>>();
            var run = new List<Vector2> { fine[0] };
            (int line, Vector2 point)? on = null;
            for (int k = 1; k < fine.Count - 1; k++)
            {
                var p = fine[k];
                var ahead = (fine[k + 1] - fine[k - 1]).normalized;
                (float d, int line, Vector2 q)? best = null;
                for (int li = 0; li < built.Count; li++)
                {
                    bool following = on.HasValue && on.Value.line == li;
                    for (int n = 1; n < built[li].Count; n++)
                    {
                        Vector2 a = built[li][n - 1], b = built[li][n];
                        var q = Geo.Closest(p, a, b);
                        float d = (p - q).magnitude;
                        if (d > (following ? reach * 1.3f : reach)) continue;
                        // joining needs a similar direction, so crossings stay crossings
                        if (!following && Mathf.Abs(Vector2.Dot(ahead, (b - a).normalized)) < 0.8f) continue;
                        if (!best.HasValue || d < best.Value.d) best = (d, li, q);
                    }
                }
                if (!best.HasValue)
                {
                    if (on.HasValue) { run = new List<Vector2> { on.Value.point }; on = null; }
                    run.Add(p);
                    continue;
                }
                var (_, line, point) = best.Value;
                if (!on.HasValue)
                {
                    while (run.Count > 1 && (run[run.Count - 1] - point).magnitude < reach * 1.2f) run.RemoveAt(run.Count - 1);
                    pieces.Add(new List<Vector2>(run) { point });
                }
                else if (on.Value.line != line) pieces.Add(new List<Vector2> { on.Value.point, point });
                on = (line, point);
            }
            if (on.HasValue) run = new List<Vector2> { on.Value.point };
            pieces.Add(new List<Vector2>(run) { fine[fine.Count - 1] });
            return pieces.Where(r => r.Count > 1 && Geo.Length(r) > 1).ToList();
        }
    }
}
