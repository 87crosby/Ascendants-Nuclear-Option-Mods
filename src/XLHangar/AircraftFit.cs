using System.Collections.Generic;
using UnityEngine;

namespace XLHangar
{
    // Cached per loaded definition: include native resting rotation and spawn offset.
    internal static class AircraftFit
    {
        static readonly Dictionary<AircraftDefinition, bool> cache = new Dictionary<AircraftDefinition, bool>();
        internal static bool Fits(AircraftDefinition d)
        {
            if (!d || !d.unitPrefab) return false;
            if (cache.TryGetValue(d, out bool ok)) return ok;
            ok = Finite(d.width) && Finite(d.length) && Finite(d.height)
                && d.width <= 110f && d.length <= 100f && d.height <= 28f;
            if (ok)
            {
                var root = d.unitPrefab.transform;
                var spawn = Matrix4x4.TRS(new Vector3(0, d.spawnOffset.y, d.spawnOffset.z), Quaternion.Euler(d.restRotation), Vector3.one);
                bool found = false;
                var bounds = new Bounds();
                foreach (var mf in d.unitPrefab.GetComponentsInChildren<MeshFilter>(true))
                {
                    var renderer = mf.GetComponent<MeshRenderer>();
                    if (!mf.sharedMesh || !renderer || !renderer.enabled) continue;
                    var b = mf.sharedMesh.bounds;
                    var matrix = spawn * root.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                    for (int i=0; i<8; i++)
                    {
                        var p = matrix.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents,
                            new Vector3((i&1)==0?-1:1, (i&2)==0?-1:1, (i&4)==0?-1:1)));
                        if (!found) { bounds = new Bounds(p, Vector3.zero); found=true; }
                        else bounds.Encapsulate(p);
                    }
                }
                ok = found && bounds.min.x >= -56f && bounds.max.x <= 56f
                    && bounds.min.z >= -56f && bounds.max.z <= 56f && bounds.max.y <= 30f;
            }
            cache[d] = ok;
            return ok;
        }
        static bool Finite(float n) => !float.IsNaN(n) && !float.IsInfinity(n) && n > 0;
    }
}
