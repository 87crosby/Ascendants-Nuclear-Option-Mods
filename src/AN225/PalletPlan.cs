using System.Collections.Generic;

namespace AN225
{
    /// <summary>Where missile pallets stand on the hold floor. Plain numbers, so that Source/QA can run it without the game.</summary>
    internal static class PalletPlan
    {
        internal const int Rails = 12;
        internal const float Gap = .15f, Side = .06f;       // m between two pallets in line, and beside each of two abreast
        internal struct Pad
        {
            internal float width, length, mass;     // in
            internal float x, aft;                  // out: middle across, starboard positive; metres from the rear end of the floor to the rear edge
            internal bool fits;
        }

        /// <summary>
        /// Row by row from the ramp end forward, in the order of the list. Two abreast when both fit with the side gaps, a wide one alone.
        /// A last one that would stand alone in its row goes in the middle. What does not fit in length or mass is marked and takes no room.
        /// </summary>
        internal static bool Pack(IList<Pad> pads, float width, float length, float limit)
        {
            float port = 0f, starboard = 0f, mass = 0f;
            bool all = true;
            for (int i = 0; i < pads.Count; i++)
            {
                var p = pads[i];
                bool abreast = 2f * p.width + 3f * Side <= width;
                bool left = port <= starboard + .001f;
                bool alone = !abreast || i == pads.Count - 1 && System.Math.Abs(port - starboard) < .3f;
                float start = alone ? System.Math.Max(port, starboard) : left ? port : starboard;
                p.fits = p.width <= width && start + p.length <= length + .001f && mass + p.mass <= limit;
                if (p.fits)
                {
                    p.x = alone ? 0f : left ? -width * .25f : width * .25f;
                    p.aft = start;
                    mass += p.mass;
                    float next = start + p.length + Gap;
                    if (alone) port = starboard = next; else if (left) port = next; else starboard = next;
                }
                else all = false;
                pads[i] = p;
            }
            return all;
        }

        /// <summary>Metres that a load moves forward from the rear end of the floor so that its mass centre comes as near as it can to the wanted
        /// place. centre, wanted = metres ahead of the rear end; used = length that the load takes there.</summary>
        internal static float Forward(float centre, float used, float length, float wanted) =>
            System.Math.Max(0f, System.Math.Min(wanted - centre, length - used));
        internal static float Forward(IList<Pad> pads, float length, float wanted)
        {
            float mass = 0f, moment = 0f, used = 0f;
            foreach (var p in pads)
            {
                if (!p.fits) continue;
                mass += p.mass; moment += p.mass * (p.aft + p.length * .5f); used = System.Math.Max(used, p.aft + p.length);
            }
            return mass > 0f ? Forward(moment / mass, used, length, wanted) : 0f;
        }

        /// <summary>Largest number of equal pallets that the hold takes.</summary>
        internal static int Most(float w, float l, float kg, float width, float length, float limit)
        {
            for (int n = Rails; n > 0; n--)
            {
                var pads = new Pad[n];
                for (int i = 0; i < n; i++) pads[i] = new Pad { width = w, length = l, mass = kg };
                if (Pack(pads, width, length, limit)) return n;
            }
            return 0;
        }
    }
}
