using System;
using System.Collections.Generic;
using UnityEngine;

namespace CityGen
{
    // All 2D points are (world x, world z).
    public static class Geo
    {
        public static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
        public static float Angle(Vector2 a, Vector2 b)
        {
            if (a.sqrMagnitude < 1e-12f || b.sqrMagnitude < 1e-12f) return 0;
            return Mathf.Abs(Mathf.Atan2(Cross(a, b), Vector2.Dot(a, b)));
        }

        public static Vector2 Closest(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float ll = ab.sqrMagnitude;
            float t = ll == 0 ? 0 : Mathf.Clamp01(Vector2.Dot(p - a, ab) / ll);
            return a + ab * t;
        }

        public static float SegDist(Vector2 p, Vector2 a, Vector2 b) => (p - Closest(p, a, b)).magnitude;

        public static bool SegmentHit(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 hit)
        {
            hit = default;
            Vector2 r = b - a, s = d - c;
            float den = Cross(r, s);
            if (Mathf.Abs(den) < 1e-8f) return false;
            float t = Cross(c - a, s) / den, u = Cross(c - a, r) / den;
            if (t < 0 || t > 1 || u < 0 || u > 1) return false;
            hit = a + r * t;
            return true;
        }

        public static float Length(List<Vector2> pts)
        {
            float total = 0;
            for (int i = 1; i < pts.Count; i++) total += (pts[i] - pts[i - 1]).magnitude;
            return total;
        }

        public static List<Vector2> Resample(List<Vector2> pts, float step)
        {
            var result = new List<Vector2> { pts[0] };
            for (int k = 1; k < pts.Count; k++)
            {
                Vector2 a = pts[k - 1], b = pts[k];
                int n = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / step));
                for (int i = 1; i <= n; i++) result.Add(Vector2.Lerp(a, b, i / (float)n));
            }
            return result;
        }

        /// <summary>Point and segment index at a distance along a polyline.</summary>
        public static Vector2 PointAt(List<Vector2> pts, float dist, out int index)
        {
            for (int i = 0; i < pts.Count - 1; i++)
            {
                float seg = (pts[i + 1] - pts[i]).magnitude;
                if (seg > 0 && (dist <= seg || i == pts.Count - 2))
                {
                    index = i;
                    return Vector2.Lerp(pts[i], pts[i + 1], Mathf.Min(1, dist / seg));
                }
                dist -= seg;
            }
            index = Mathf.Max(0, pts.Count - 2);
            return pts[pts.Count - 1];
        }

        /// <summary>The part of a polyline left after trimming both ends.</summary>
        public static List<Vector2> Cut(List<Vector2> pts, float start, float end)
        {
            float total = Length(pts);
            var a = PointAt(pts, start, out int i);
            var b = PointAt(pts, total - end, out int j);
            var raw = new List<Vector2> { a };
            for (int k = i + 1; k <= j; k++) raw.Add(pts[k]);
            raw.Add(b);
            var result = new List<Vector2> { raw[0] };
            for (int k = 1; k < raw.Count; k++)
                if ((raw[k] - result[result.Count - 1]).magnitude > 0.05f) result.Add(raw[k]);
            return result;
        }

        /// <summary>Evenly spaced points about step apart, keeping ends and sharp corners.</summary>
        public static List<Vector2> Respace(List<Vector2> pts, float step)
        {
            var result = new List<Vector2> { pts[0] };
            int start = 0;
            for (int k = 1; k < pts.Count; k++)
            {
                if (k < pts.Count - 1 && Angle(pts[k] - pts[k - 1], pts[k + 1] - pts[k]) <= 35 * Mathf.Deg2Rad) continue;
                var run = pts.GetRange(start, k - start + 1);
                float total = Length(run);
                int n = Mathf.Max(1, Mathf.CeilToInt(total / step - 0.01f));
                for (int i = 1; i < n; i++) result.Add(PointAt(run, total * i / n, out _));
                result.Add(pts[k]);
                start = k;
            }
            return result;
        }

        public static bool InPolygon(Vector2 p, List<Vector2> poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                Vector2 a = poly[j], b = poly[i];
                if ((a.y > p.y) != (b.y > p.y) && p.x < a.x + (p.y - a.y) / (b.y - a.y) * (b.x - a.x))
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>0 inside any polygon, else the distance to the nearest edge.</summary>
        public static float PolysDistance(Vector2 p, List<List<Vector2>> polys)
        {
            float best = float.PositiveInfinity;
            foreach (var poly in polys)
            {
                if (InPolygon(p, poly)) return 0;
                for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                    best = Mathf.Min(best, SegDist(p, poly[j], poly[i]));
            }
            return best;
        }

        public static List<List<Vector2>> StripQuads(List<Vector2> pts, float width, float step)
        {
            var fine = Resample(pts, step);
            var left = new List<Vector2>();
            var right = new List<Vector2>();
            for (int i = 0; i < fine.Count; i++)
            {
                var d = (fine[Mathf.Min(i + 1, fine.Count - 1)] - fine[Mathf.Max(i - 1, 0)]).normalized;
                var n = new Vector2(-d.y, d.x) * (width * 0.5f);
                left.Add(fine[i] + n);
                right.Add(fine[i] - n);
            }
            var quads = new List<List<Vector2>>();
            for (int i = 0; i < fine.Count - 1; i++)
                quads.Add(new List<Vector2> { right[i], right[i + 1], left[i + 1], left[i] });
            return quads;
        }
    }

    /// <summary>Spatial hash over axis aligned boxes.</summary>
    public class Hash2D<T>
    {
        readonly float cell;
        readonly Dictionary<long, List<T>> data = new Dictionary<long, List<T>>();
        static readonly List<T> Empty = new List<T>();
        public Hash2D(float cell) { this.cell = cell; }
        static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

        public void Add(T item, float x0, float y0, float x1, float y1)
        {
            for (int i = Mathf.FloorToInt(x0 / cell); i <= Mathf.FloorToInt(x1 / cell); i++)
                for (int j = Mathf.FloorToInt(y0 / cell); j <= Mathf.FloorToInt(y1 / cell); j++)
                {
                    if (!data.TryGetValue(Key(i, j), out var list)) data[Key(i, j)] = list = new List<T>();
                    list.Add(item);
                }
        }

        public List<T> At(Vector2 p) =>
            data.TryGetValue(Key(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell)), out var l) ? l : Empty;

        public IEnumerable<T> Query(float x0, float y0, float x1, float y1)
        {
            for (int i = Mathf.FloorToInt(x0 / cell); i <= Mathf.FloorToInt(x1 / cell); i++)
                for (int j = Mathf.FloorToInt(y0 / cell); j <= Mathf.FloorToInt(y1 / cell); j++)
                    if (data.TryGetValue(Key(i, j), out var list))
                        foreach (var item in list) yield return item;
        }
    }

    /// <summary>Road centre lines, for fast distance tests.</summary>
    public class SegmentIndex
    {
        struct Seg { public Vector2 a, b; public float half; }
        readonly float cell;
        readonly Hash2D<Seg> hash;
        public SegmentIndex(float cell) { this.cell = cell; hash = new Hash2D<Seg>(cell); }

        public void Add(Vector2 a, Vector2 b, float half) =>
            hash.Add(new Seg { a = a, b = b, half = half }, Mathf.Min(a.x, b.x) - half, Mathf.Min(a.y, b.y) - half,
                     Mathf.Max(a.x, b.x) + half, Mathf.Max(a.y, b.y) + half);

        public bool Hit(Vector2 p, float extra = 0)
        {
            float r = cell + extra;
            foreach (var s in hash.Query(p.x - r, p.y - r, p.x + r, p.y + r))
                if (Geo.SegDist(p, s.a, s.b) <= s.half + extra) return true;
            return false;
        }
    }

    /// <summary>World space regular height grid: what roads and buildings stand on.</summary>
    public class HeightGrid
    {
        public float x0, z0, dx, dz;
        public int nx, nz;            // vertex counts
        public float[,] h;            // [z, x]
        public bool[,] valid;         // false = hole / outside the mesh

        public HeightGrid(float x0, float z0, float dx, float dz, int nx, int nz)
        {
            this.x0 = x0; this.z0 = z0; this.dx = dx; this.dz = dz; this.nx = nx; this.nz = nz;
            h = new float[nz, nx];
            valid = new bool[nz, nx];
        }

        public HeightGrid Clone() => new HeightGrid(x0, z0, dx, dz, nx, nz)
        { h = (float[,])h.Clone(), valid = (bool[,])valid.Clone() };

        public Vector2 Min => new Vector2(x0, z0);
        public Vector2 Max => new Vector2(x0 + dx * (nx - 1), z0 + dz * (nz - 1));
        public Vector2 Point(int i, int j) => new Vector2(x0 + i * dx, z0 + j * dz);

        public float? Height(float x, float z)
        {
            float u = (x - x0) / dx, v = (z - z0) / dz;
            if (u < -1e-3f || v < -1e-3f || u > nx - 1 + 1e-3f || v > nz - 1 + 1e-3f) return null;
            int i = Mathf.Clamp((int)u, 0, nx - 2), j = Mathf.Clamp((int)v, 0, nz - 2);
            if (!(valid[j, i] && valid[j, i + 1] && valid[j + 1, i] && valid[j + 1, i + 1])) return null;
            u = Mathf.Clamp01(u - i); v = Mathf.Clamp01(v - j);
            // two triangles, diagonal from (0,0) to (1,1)
            return u >= v
                ? h[j, i] + (h[j, i + 1] - h[j, i]) * u + (h[j + 1, i + 1] - h[j, i + 1]) * v
                : h[j, i] + (h[j + 1, i + 1] - h[j + 1, i]) * u + (h[j + 1, i] - h[j, i]) * v;
        }

        public float HeightOrNear(float x, float z)
        {
            var y = Height(x, z);
            if (y.HasValue) return y.Value;
            int i = Mathf.Clamp(Mathf.RoundToInt((x - x0) / dx), 0, nx - 1);
            int j = Mathf.Clamp(Mathf.RoundToInt((z - z0) / dz), 0, nz - 1);
            // nearest valid vertex, searching outwards ring by ring
            for (int r = 0; r < Mathf.Max(nx, nz); r++)
                for (int a = -r; a <= r; a++)
                    for (int b = -r; b <= r; b++)
                    {
                        if (Math.Max(Math.Abs(a), Math.Abs(b)) != r) continue;
                        int p = i + a, q = j + b;
                        if (p >= 0 && q >= 0 && p < nx && q < nz && valid[q, p]) return h[q, p];
                    }
            return 0;
        }
    }
}
