using System;
using System.Collections.Generic;
using UnityEngine;

namespace F35A
{
    // The moving petals: every rig row "F35A_Iris_<petal>", any count.
    // 0 = drawn (smallest exit), 1 = full reheat. A nozzle without rows keeps a fixed cone.
    public sealed class Nozzles : MonoBehaviour
    {
        public Transform[] petals;
        public float[] full, rest;
        public Vector3[] slides;
        public float position;
        float written = -1f;

        // opening = how much the exit radius grows at 1, swing = the turn, both from the hinge and the angle of the rows.
        internal static Nozzles Install(Transform root, UnitPart part, out float opening, out float swing)
        {
            var petals = new List<Transform>();
            var full = new List<float>();
            var rest = new List<float>();
            var slides = new List<Vector3>();
            opening = swing = 0f;
            foreach (var row in Rig.Rows)
            {
                if (!row.name.StartsWith("F35A_Iris_", StringComparison.Ordinal)) continue;
                if (row.owner != part.name) throw new InvalidOperationException("Petal " + row.name + " belongs to " + row.owner);
                var node = Rigging.Node(row.name);
                petals.Add(node);
                full.Add(row.full);
                rest.Add(row.rest);
                slides.Add(RigFrames.Slide(root, node, row.name));
                float reach = row.pivot.z - (Rig.Datum - F135.ExitStation), turn = Mathf.Abs(row.full) * Mathf.Deg2Rad;
                float hinge = new Vector2(row.pivot.x, row.pivot.y).magnitude;       // the engine axis is the line x 0, h 0
                opening = Mathf.Max(opening, reach * Mathf.Sin(turn) + (hinge - F135.ExitRadius) * (1f - Mathf.Cos(turn)));
                swing = Mathf.Max(swing, Mathf.Abs(row.full));
            }
            if (petals.Count == 0) return null;
            var nozzle = part.gameObject.AddComponent<Nozzles>();
            nozzle.petals = petals.ToArray();
            nozzle.full = full.ToArray();
            nozzle.rest = rest.ToArray();
            nozzle.slides = slides.ToArray();
            return nozzle;
        }

        internal void Set(float k)
        {
            position = k;
            if (Mathf.Abs(k - written) < .002f && k != 0f && k != 1f || k == written) return;
            written = k;
            for (int i = 0; i < petals.Length; i++)
            {
                if (!petals[i]) continue;
                petals[i].localRotation = Quaternion.Euler(rest[i] + full[i] * k, 0f, 0f);
                petals[i].localPosition = slides[i] * k;
            }
        }
    }
}
