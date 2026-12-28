using System;
using UnityEngine;

namespace YF23
{
    // The two flaps over one exhaust: the upper one in the line of the skin (YF23_Nozzle_*) and the second one below it (YF23_Nozzle_In_*).
    // 0 = drawn (smallest throat), 1 = full reheat. They only open the throat, they never turn the thrust.
    public sealed class Nozzles : MonoBehaviour
    {
        public Transform upper, lower;
        public string side;
        public float position;
        float written = -1f;

        internal static Nozzles Install(UnitPart part, string side)
        {
            var n = part.gameObject.AddComponent<Nozzles>();
            n.side = side;
            n.upper = Flap("YF23_Nozzle_" + side, part);
            n.lower = Flap("YF23_Nozzle_In_" + side, part);
            return n;
        }
        static Transform Flap(string name, UnitPart part)
        {
            var row = RigFrames.Row(name);
            if (row.owner != part.name) throw new InvalidOperationException("Flap " + name + " belongs to " + row.owner);
            return Rigging.Node(name);
        }

        internal void Set(float k)
        {
            position = k = Mathf.Clamp01(k);
            if (k == written || Mathf.Abs(k - written) < .002f && k != 0f && k != 1f) return;
            written = k;
            if (upper) RigFrames.Set(upper, RigFrames.Row("YF23_Nozzle_" + side), Vector3.zero, k);
            if (lower) RigFrames.Set(lower, RigFrames.Row("YF23_Nozzle_In_" + side), Vector3.zero, k);
        }
    }
}
