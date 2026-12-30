using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CityGen
{
    public struct Segment { public Vector2 a, b; public float za, zb, width; }

    /// <summary>Highway heights and terrain cut and fill.</summary>
    public static class Grading
    {
        public static List<Segment> HighwayProfile(HeightGrid terrain, Graph graph, List<Shape> shapes,
                                                   CityGeneratorSettings s, out float steepest, float spacing = 4f)
        {
            var nodes = graph.nodes;
            var edges = new Dictionary<(int, int), (float, int)>();
            var pieces = new List<(int p, int q, float width)>();
            foreach (var pair in graph.edges)
            {
                var (u, v) = pair.Key;
                if (pair.Value.kind != 1) { edges[pair.Key] = pair.Value; continue; }
                Vector2 a = nodes[u], b = nodes[v];
                int n = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / spacing));
                var ids = new List<int> { u };
                for (int k = 1; k < n; k++) { ids.Add(nodes.Count); nodes.Add(Vector2.Lerp(a, b, k / (float)n)); }
                ids.Add(v);
                for (int k = 1; k < ids.Count; k++)
                {
                    int p = ids[k - 1], q = ids[k];
                    edges[(Math.Min(p, q), Math.Max(p, q))] = pair.Value;
                    pieces.Add((p, q, pair.Value.width));
                }
            }
            // where a highway reaches a street it must meet the existing ground
            var isFixed = new HashSet<int>(graph.edges.Where(e => e.Value.kind == 0).SelectMany(e => new[] { e.Key.Item1, e.Key.Item2 }));
            graph.edges = edges;

            float Dist(int p, int q) => Mathf.Max(0.1f, (nodes[p] - nodes[q]).magnitude);
            var near = new Dictionary<int, List<(int m, float d)>>();
            foreach (var (p, q, _) in pieces)
            {
                if (!near.ContainsKey(p)) near[p] = new List<(int, float)>();
                if (!near.ContainsKey(q)) near[q] = new List<(int, float)>();
                near[p].Add((q, Dist(p, q)));
                near[q].Add((p, Dist(p, q)));
            }
            var z = near.Keys.ToDictionary(n => n, n => terrain.HeightOrNear(nodes[n].x, nodes[n].y));

            // highway points on one junction base all share that base's height
            var groups = new List<(Shape shape, List<int> members)>();
            foreach (var shape in shapes)
            {
                var members = near.Keys.Where(n => Geo.PolysDistance(nodes[n], shape.polys) < 2).ToList();
                if (members.Count == 0) continue;
                if (members.Any(isFixed.Contains))
                {
                    foreach (int n in members) { z[n] = shape.z; isFixed.Add(n); }
                }
                groups.Add((shape, members));
            }
            void Level()
            {
                foreach (var (_, members) in groups)
                {
                    float mean = members.Average(n => z[n]);
                    foreach (int n in members) z[n] = mean;
                }
            }

            int passes = (int)Mathf.Pow(s.hillSmoothing / spacing, 2) + 1;
            for (int pass = 0; pass < passes; pass++)
            {
                var next = new Dictionary<int, float>(z.Count);
                foreach (var pair in near)
                {
                    int n = pair.Key;
                    if (isFixed.Contains(n) || pair.Value.Count < 2) { next[n] = z[n]; continue; }
                    float total = 0, sum = 0;
                    foreach (var (m, d) in pair.Value) { total += 1 / d; sum += z[m] / d; }
                    next[n] = (z[n] + sum / total) * 0.5f;
                }
                z = next;
                Level();
            }

            float grade = s.maxGrade / 100f;
            var together = new Dictionary<int, int>();
            for (int i = 0; i < groups.Count; i++) foreach (int n in groups[i].members) together[n] = i;
            for (int pass = 0; pass < 400; pass++)
            {
                Level();
                float worst = 0;
                foreach (var (p, q, _) in pieces)
                {
                    float excess = Mathf.Abs(z[q] - z[p]) - grade * Dist(p, q);
                    bool same = together.TryGetValue(p, out int gp) && together.TryGetValue(q, out int gq) && gp == gq;
                    bool fp = isFixed.Contains(p), fq = isFixed.Contains(q);
                    if (excess <= 0.001f || (fp && fq) || same) continue;
                    float step = Mathf.Sign(z[q] - z[p]) * excess;
                    float share = fp ? 0 : fq ? 1 : 0.5f;
                    z[p] += step * share;
                    z[q] -= step * (1 - share);
                    worst = Mathf.Max(worst, excess);
                }
                if (worst < 0.01f) break;
            }
            Level();
            foreach (var (shape, members) in groups) shape.z = z[members[0]];
            steepest = pieces.Count == 0 ? 0 : pieces.Max(e => Mathf.Abs(z[e.p] - z[e.q]) / Dist(e.p, e.q));
            return pieces.Select(e => new Segment { a = nodes[e.p], b = nodes[e.q], za = z[e.p], zb = z[e.q], width = e.width }).ToList();
        }

        /// <summary>Cut and fill: junctions become level pads, highways get a bed with sloped shoulders.</summary>
        public static HeightGrid Flatten(HeightGrid source, List<Segment> segments, List<Shape> shapes, float blend, float width)
        {
            float widest = segments.Count == 0 ? width : Mathf.Max(width, segments.Max(g => g.width));
            // flat margin must cover at least one grid cell, or the road edge would tilt
            float margin = Mathf.Max(widest * 0.3f, Mathf.Max(source.dx, source.dz) * 1.5f);
            float padBlend = Mathf.Min(blend, 10);
            float reach = widest * 0.5f + margin + blend;
            float cell = Mathf.Max(reach, 20);
            var roads = new Hash2D<Segment>(cell);
            var pads = new Hash2D<(Rect box, Shape shape)>(cell);
            foreach (var g in segments)
                roads.Add(g, Mathf.Min(g.a.x, g.b.x) - reach, Mathf.Min(g.a.y, g.b.y) - reach,
                          Mathf.Max(g.a.x, g.b.x) + reach, Mathf.Max(g.a.y, g.b.y) + reach);
            foreach (var shape in shapes)
            {
                var all = shape.polys.SelectMany(p => p).ToList();
                var box = Rect.MinMaxRect(all.Min(p => p.x), all.Min(p => p.y), all.Max(p => p.x), all.Max(p => p.y));
                float pad = margin + padBlend;
                pads.Add((box, shape), box.xMin - pad, box.yMin - pad, box.xMax + pad, box.yMax + pad);
            }
            float Smooth(float x) { x = Mathf.Clamp01(x); return x * x * (3 - 2 * x); }

            var result = source.Clone();
            float limit = margin + padBlend;
            for (int j = 0; j < source.nz; j++)
                for (int i = 0; i < source.nx; i++)
                {
                    var p = source.Point(i, j);
                    float best = 0, totalW = 0, totalZ = 0, baseD = margin;
                    Shape level = null;
                    foreach (var (box, shape) in pads.At(p))
                    {
                        if (p.x < box.xMin - limit || p.x > box.xMax + limit || p.y < box.yMin - limit || p.y > box.yMax + limit) continue;
                        float d = Geo.PolysDistance(p, shape.polys);
                        if (d <= baseD) { level = shape; baseD = d; }
                        float weight = Smooth(1 - (d - margin) / padBlend);
                        if (weight > 0)
                        {
                            float k = weight * weight / ((d * d + 1) * (d * d + 1));
                            totalW += k; totalZ += k * shape.z; best = Mathf.Max(best, weight);
                        }
                    }
                    if (level != null) { result.h[j, i] = level.z; continue; }
                    foreach (var g in roads.At(p))
                    {
                        var ab = g.b - g.a;
                        float ll = ab.sqrMagnitude;
                        float t = ll == 0 ? 0 : Mathf.Clamp01(Vector2.Dot(p - g.a, ab) / ll);
                        float d = (p - g.a - ab * t).magnitude;
                        float weight = Smooth(1 - (d - g.width * 0.5f - margin) / Mathf.Max(blend, 0.01f));
                        if (weight > 0)
                        {
                            float k = weight * weight / ((d * d + 1) * (d * d + 1)); // nearest road dominates
                            totalW += k; totalZ += k * (g.za + (g.zb - g.za) * t); best = Mathf.Max(best, weight);
                        }
                    }
                    if (best > 0 && totalW > 0) result.h[j, i] += (totalZ / totalW - result.h[j, i]) * best;
                }
            return result;
        }
    }
}
