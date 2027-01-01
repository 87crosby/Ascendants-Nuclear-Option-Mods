using System;
using System.Collections.Generic;
using UnityEngine;

namespace B58
{
    // The moving petals of one engine: every rig row "B58_Iris_<pod><petal>_<side>" (pod I inner, O outer), any count. 0 = drawn (smallest exit), 1 = parked, idle and full reheat.
    public sealed class Nozzles : MonoBehaviour
    {
        public Transform[] petals;
        public float[] full, rest;
        public Vector3[] slides;
        public float position;
        float written = -1f;

        internal static Nozzles Install(Transform root, UnitPart part, string pod, string side)
        {
            string prefix = "B58_Iris_" + pod, suffix = "_" + side;
            var petals = new List<Transform>();
            var full = new List<float>();
            var rest = new List<float>();
            var slides = new List<Vector3>();
            foreach (var row in Rig.Rows)
            {
                if (!row.name.StartsWith(prefix, StringComparison.Ordinal) || !row.name.EndsWith(suffix, StringComparison.Ordinal)) continue;
                if (row.owner != part.name) throw new InvalidOperationException("Petal " + row.name + " belongs to " + row.owner);
                var node = Rigging.Node(row.name);
                petals.Add(node);
                full.Add(row.full);
                rest.Add(row.rest);
                slides.Add(RigFrames.Slide(root, node, row.name));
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
