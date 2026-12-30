using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CityGen
{
    public class MeshData
    {
        public List<Vector3> vertices = new List<Vector3>();
        public List<int> triangles = new List<int>();
        public List<Vector2> uvs = new List<Vector2>();

        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u0, float u1, float v0, float v1)
        {
            int k = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            uvs.Add(new Vector2(u0, v0)); uvs.Add(new Vector2(u0, v1)); uvs.Add(new Vector2(u1, v1)); uvs.Add(new Vector2(u1, v0));
            foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) triangles.Add(k + i);
        }

        /// <summary>
        /// Extrudes a cross section (x = to the right, y = up, listed left to right) along a path.
        /// bank = rise angle towards the right at each path point.
        /// </summary>
        public void Sweep(List<Vector3> path, List<float> bank, List<Vector2> profile)
        {
            if (path.Count < 2) return;
            var rings = new List<Vector3[]>();
            var along = new float[path.Count];
            for (int i = 0; i < path.Count; i++)
            {
                if (i > 0) along[i] = along[i - 1] + Vector3.Distance(path[i], path[i - 1]);
                var d = path[Math.Min(i + 1, path.Count - 1)] - path[Math.Max(i - 1, 0)];
                var f = new Vector2(d.x, d.z).normalized;
                var right = new Vector3(f.y, 0, -f.x);
                float tilt = bank == null ? 0 : bank[i];
                rings.Add(profile.Select(q => path[i] + right * (q.x * Mathf.Cos(tilt)) +
                                              Vector3.up * (q.y + q.x * Mathf.Sin(tilt))).ToArray());
            }
            float u = 0;
            for (int j = 0; j < profile.Count - 1; j++)
            {
                float next = u + Vector2.Distance(profile[j], profile[j + 1]);
                for (int i = 0; i < path.Count - 1; i++) // metres as UVs, so textures tile
                    Quad(rings[i][j], rings[i + 1][j], rings[i + 1][j + 1], rings[i][j + 1], u, next, along[i], along[i + 1]);
                u = next;
            }
        }

        /// <summary>Foundation block: top and four walls.</summary>
        public void Box(Vector2[] rect, float y0, float y1)
        {
            var p = (Vector2[])rect.Clone();
            if (Geo.Cross(p[1] - p[0], p[2] - p[0]) > 0) Array.Reverse(p); // clockwise from above
            Vector3 At(int i, float y) => new Vector3(p[i % 4].x, y, p[i % 4].y);
            Quad(At(0, y1), At(1, y1), At(2, y1), At(3, y1), 0, 1, 0, 1);
            for (int i = 0; i < 4; i++)
                Quad(At(i + 1, y1), At(i, y1), At(i, y0), At(i + 1, y0), 0, 1, 0, 1);
        }
    }
}
