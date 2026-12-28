// HC74ContactsLogic: pure parts of the own-pair contact exclusion and the bail-out clearance window (lane runtime-A2, R3).
//
// Native: PartJoint only suppresses contacts between the two jointed bodies; every other pair of the aircraft's own part colliders
// collides in complex physics (MC-36 MC36Contacts header, copied). HC74Contacts ignores every own pair once (Physics.IgnoreCollision)
// and re-asserts after repairs / loadout changes. The bail-out window: an in-flight bail-out pilot ignores the own hulls for
// crew.pilot_collision_exclusion_s (5.0 s, config) [V design.json HC74DismountSpot reads]; the R2 copy used the MC-36 3 s constant.
using System;

namespace HC74Runtime.Logic
{
    public static class HC74ContactsLogic
    {
        public sealed class Settings
        {
            public float PilotExclusion = 5f;

            public static Settings From(HC74RuntimeConfig c)
            {
                var s = new Settings();
                if (c?.Raw == null) return s;
                s.PilotExclusion = Math.Max(0f, HC74Json.Float(c.Raw, "crew.pilot_collision_exclusion_s", s.PilotExclusion));
                return s;
            }
        }

        /// <summary>Unordered collider-pair key (instance ids), equal for (a, b) and (b, a).</summary>
        public static long PairKey(int a, int b)
        {
            int lo = Math.Min(a, b), hi = Math.Max(a, b);
            return ((long)lo << 32) ^ (uint)hi;
        }

        /// <summary>Own pairs to ignore for n colliders spread over parts: every pair on different parts (pairs on the same rigid
        /// part never collide). <paramref name="partOf"/>[i] = part index of collider i.</summary>
        public static int CountCrossPartPairs(int[] partOf)
        {
            int n = 0;
            for (int i = 0; i < partOf.Length; i++)
                for (int j = i + 1; j < partOf.Length; j++)
                    if (partOf[i] != partOf[j]) n++;
            return n;
        }

        /// <summary>End time of a bail-out clearance window started at <paramref name="now"/>.</summary>
        public static float WindowEnd(Settings s, float now) => now + s.PilotExclusion;
    }
}
