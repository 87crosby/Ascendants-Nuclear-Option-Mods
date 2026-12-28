using UnityEngine;

namespace Z21
{
    // Marks the places of the paint sheet that lie on surfaces seen edge-on by their chart. A texel
    // covers centimetres in one direction there, so a round hole would become a long smear.
    internal sealed class StretchMap
    {
        const int N = 256;
        // Longest against shortest side of a texel on the surface, and the least area worth a cell (m2).
        const float Limit = 2.2f, Least = 3e-4f;
        readonly float[] area = new float[N * N];

        internal void Add(Vector3[] points, Vector2[] uv, int[] triangles)
        {
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
                Vector3 e1 = points[b] - points[a], e2 = points[c] - points[a];
                Vector2 d1 = uv[b] - uv[a], d2 = uv[c] - uv[a];
                float size = .5f * Vector3.Cross(e1, e2).magnitude;
                float det = d1.x * d2.y - d1.y * d2.x;
                if (size == 0f) continue;
                if (Mathf.Abs(det) > 1e-13f)
                {
                    Vector3 du = (e1 * d2.y - e2 * d1.y) / det, dv = (e2 * d1.x - e1 * d2.x) / det;
                    float uu = du.sqrMagnitude, vv = dv.sqrMagnitude, cross = Vector3.Dot(du, dv);
                    float mean = .5f * (uu + vv), half = Mathf.Sqrt(.25f * (uu - vv) * (uu - vv) + cross * cross);
                    if (mean + half < Limit * Limit * (mean - half)) continue;
                }
                float reach = Mathf.Max(Mathf.Max(Mathf.Abs(d1.x), Mathf.Abs(d2.x)), Mathf.Max(Mathf.Abs(d1.y), Mathf.Abs(d2.y)));
                int steps = Mathf.Clamp((int)(reach * N * 2f) + 1, 1, 60);
                float share = size * 2f / ((steps + 1) * (steps + 2));
                for (int p = 0; p <= steps; p++)
                    for (int q = 0; p + q <= steps; q++)
                    {
                        var at = uv[a] + d1 * (p / (float)steps) + d2 * (q / (float)steps);
                        area[Cell(at.y) * N + Cell(at.x)] += share;
                    }
            }
        }

        static int Cell(float t) => Mathf.Clamp((int)(t * N), 0, N - 1);

        internal bool At(float u, float v) => area[Cell(v) * N + Cell(u)] > Least;

        internal bool Touches(float u, float v, float reachU, float reachV)
        {
            for (int y = Cell(v - reachV); y <= Cell(v + reachV); y++)
                for (int x = Cell(u - reachU); x <= Cell(u + reachU); x++)
                    if (area[y * N + x] > Least) return true;
            return false;
        }
    }
}
