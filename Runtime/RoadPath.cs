using System.Collections.Generic;
using UnityEngine;

namespace CityGen
{
    /// <summary>A hand drawn road.</summary>
    public class RoadPath : MonoBehaviour
    {
        [Tooltip("0 = street width. At least Highway Width = highway")]
        [Min(0)] public float width = 0;
        public bool smooth = true;
        public bool loop = false;
        public List<Vector3> points = new List<Vector3> { new Vector3(-40, 0, 0), new Vector3(0, 0, 20), new Vector3(40, 0, 0) };

        public List<Vector3> WorldPolyline()
        {
            var result = new List<Vector3>();
            int n = points.Count;
            if (n < 2) return result;
            int segments = loop ? n : n - 1;
            for (int i = 0; i < segments; i++)
            {
                Vector3 p1 = points[i], p2 = points[(i + 1) % n];
                Vector3 p0 = loop ? points[(i - 1 + n) % n] : points[Mathf.Max(i - 1, 0)];
                Vector3 p3 = loop ? points[(i + 2) % n] : points[Mathf.Min(i + 2, n - 1)];
                int steps = smooth ? 24 : 1;
                for (int k = i == 0 ? 0 : 1; k <= steps; k++)
                {
                    float t = k / (float)steps, t2 = t * t, t3 = t2 * t;
                    Vector3 p = smooth
                        ? 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (3f * p1 - p0 - 3f * p2 + p3) * t3)
                        : Vector3.Lerp(p1, p2, t);
                    result.Add(transform.TransformPoint(p));
                }
            }
            return result;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = Color.cyan;
            var line = WorldPolyline();
            for (int i = 1; i < line.Count; i++) Gizmos.DrawLine(line[i - 1], line[i]);
        }
    }
}
