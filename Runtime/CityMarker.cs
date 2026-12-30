using UnityEngine;

namespace CityGen
{
    /// <summary>One city. Rotate it around Y to rotate its street grid.</summary>
    public class CityMarker : MonoBehaviour
    {
        [Min(10)] public float radius = 120;
        [Min(0), Tooltip("Most highways this city can have")] public int connections = 2;

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.7f, 0.1f);
            Gizmos.DrawSphere(transform.position, 4f);
            var last = transform.position + Vector3.right * radius;
            for (int i = 1; i <= 64; i++)
            {
                float a = i / 64f * Mathf.PI * 2f;
                var next = transform.position + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * radius;
                Gizmos.DrawLine(last, next);
                last = next;
            }
            Gizmos.DrawRay(transform.position, transform.right * radius * 0.3f);
        }
    }
}
