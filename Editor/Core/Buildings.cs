using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CityGen
{
    /// <summary>Footprint of one building model, front = +Z.</summary>
    public struct Footprint { public float width, depth, height; }

    public struct Placement
    {
        public int model;
        public Vector2 pos;
        public float yaw, top, bottom; // yaw in degrees
        public Vector2[] rect;
    }

    public static class Buildings
    {
        /// <summary>Keeps building footprints (oriented rectangles) from overlapping.</summary>
        public class Occupancy
        {
            readonly Hash2D<Vector2[]> data;
            public Occupancy(float cell) { data = new Hash2D<Vector2[]>(cell); }

            public bool TryAdd(Vector2[] rect)
            {
                float x0 = rect.Min(p => p.x), x1 = rect.Max(p => p.x), y0 = rect.Min(p => p.y), y1 = rect.Max(p => p.y);
                foreach (var other in data.Query(x0, y0, x1, y1))
                    if (Overlap(rect, other)) return false;
                data.Add(rect, x0, y0, x1, y1);
                return true;
            }

            static bool Overlap(Vector2[] a, Vector2[] b)
            {
                foreach (var r in new[] { a, b })
                    for (int i = 0; i < 2; i++)
                    {
                        var e = r[i + 1] - r[i];
                        var axis = new Vector2(-e.y, e.x);
                        if (a.Max(p => Vector2.Dot(p, axis)) <= b.Min(p => Vector2.Dot(p, axis)) ||
                            b.Max(p => Vector2.Dot(p, axis)) <= a.Min(p => Vector2.Dot(p, axis))) return false;
                    }
                return true;
            }
        }

        public static void Place(HeightGrid terrain, City city, List<Footprint> models, SegmentIndex roads,
                                 Occupancy occupancy, CityGeneratorSettings s, System.Random rng, List<Placement> result)
        {
            var byHeight = Enumerable.Range(0, models.Count).OrderBy(i => models[i].height).ToList();
            foreach (var (ia, ib) in city.edges)
            {
                Vector2 a = city.nodes[ia], b = city.nodes[ib];
                var d = (b - a).normalized;
                foreach (int side in new[] { 1, -1 })
                {
                    var n = new Vector2(-d.y, d.x) * side;
                    float t = s.streetWidth * 0.5f;
                    while (t < (b - a).magnitude)
                    {
                        // taller buildings are more likely near the centre
                        float near = 1 - Mathf.Min(1, (a - city.center).magnitude / city.radius);
                        int model;
                        if (rng.NextDouble() < s.tallCentre)
                        {
                            float rank = near * (byHeight.Count - 1) + (float)rng.NextDouble() * 2 - 1;
                            model = byHeight[Mathf.Clamp(Mathf.RoundToInt(rank), 0, byHeight.Count - 1)];
                        }
                        else model = rng.Next(models.Count);
                        float wx = models[model].width * s.buildingScale, wy = models[model].depth * s.buildingScale;
                        var mid = a + d * (t + wx * 0.5f) + n * (s.streetWidth * 0.5f + s.setback + wy * 0.5f);
                        Vector2 hx = d * (wx * 0.5f), hy = n * (wy * 0.5f);
                        var rect = new[] { mid - hx - hy, mid + hx - hy, mid + hx + hy, mid - hx + hy };
                        float top = float.MinValue, bottom = float.MaxValue;
                        bool ok = city.Inside(mid);
                        for (int i = 0; i < 5 && ok; i++)
                            for (int j = 0; j < 5 && ok; j++)
                            {
                                var p = Vector2.Lerp(Vector2.Lerp(rect[0], rect[1], i / 4f), Vector2.Lerp(rect[3], rect[2], i / 4f), j / 4f);
                                var z = terrain.Height(p.x, p.y);
                                ok = z.HasValue && !roads.Hit(p, s.setback * 0.5f);
                                if (ok) { top = Mathf.Max(top, z.Value); bottom = Mathf.Min(bottom, z.Value); }
                            }
                        ok = ok && top - bottom <= s.maxFoundation && occupancy.TryAdd(rect);
                        if (!ok) { t += Mathf.Max(1, wx * 0.25f); continue; }
                        // front (+Z) looks back at the road
                        float yaw = Mathf.Atan2(-n.x, -n.y) * Mathf.Rad2Deg + s.frontRotation;
                        result.Add(new Placement { model = model, pos = mid, yaw = yaw, top = top, bottom = bottom, rect = rect });
                        t += wx + s.buildingGap;
                    }
                }
            }
        }
    }
}
