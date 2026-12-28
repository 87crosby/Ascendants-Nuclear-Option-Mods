using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace YF23
{
    // Reads the three native legs once per physics step: load, compression and sink of a landing for displays and tests, a warning after a
    // hard landing, and the steering lock over speed. A nose wheel at 45 degrees is right for turning on the spot and wrong at 20 m/s:
    // the lock follows the side acceleration the aircraft can stand. The native code clamps to the lock and moves at its own rate, so the
    // wheel never jumps.
    public sealed class GearLoads : MonoBehaviour
    {
        // QA/ground_check.py reads these. Lock (degrees) so that speed^2 * tan(lock) / wheelbase = SideLimit.
        const float FullLock = 45f, LeastLock = 1.5f, SideLimit = 3.0f, Wheelbase = 7.63f;
        const float HardSink = 3f;                                   // m/s, logged once per landing
        static readonly AccessTools.FieldRef<LandingGear, float> Spring = AccessTools.FieldRefAccess<LandingGear, float>("compressionForce");
        static readonly AccessTools.FieldRef<LandingGear, float> Damper = AccessTools.FieldRefAccess<LandingGear, float>("dampingForce");
        static readonly AccessTools.FieldRef<LandingGear, float> Depth = AccessTools.FieldRefAccess<LandingGear, float>("compressionDistance");
        static readonly AccessTools.FieldRef<LandingGear, float> Ground = AccessTools.FieldRefAccess<LandingGear, float>("groundSpeed");
        static readonly AccessTools.FieldRef<LandingGear, float> Lock = AccessTools.FieldRefAccess<LandingGear, float>("steeringLock");

        public Aircraft aircraft;
        public LandingGear[] legs;                                   // nose, left, right
        public readonly float[] load = new float[3], peak = new float[3], depth = new float[3];      // N, N since touchdown, m
        public float sink, touchdown;                                // m/s down now; at the last first contact
        public bool grounded;
        float airborne;

        internal static void Install(Aircraft a, List<GearLeg> made)
        {
            var c = a.gameObject.AddComponent<GearLoads>();
            c.aircraft = a; c.legs = new LandingGear[3];
            foreach (var leg in made) c.legs[leg.side == "F" ? 0 : leg.side == "L" ? 1 : 2] = leg.gear;
        }

        /// <summary>Largest steering angle at a ground speed, degrees.</summary>
        internal static float LockAt(float speed) =>
            Mathf.Clamp(Mathf.Atan(SideLimit * Wheelbase / Mathf.Max(speed * speed, .01f)) * Mathf.Rad2Deg, LeastLock, FullLock);

        void FixedUpdate()
        {
            if (!aircraft || !aircraft.rb) return;
            bool contact = false;
            for (int i = 0; i < 3; i++)
            {
                var leg = legs[i];
                if (!leg || !leg.enabled) { load[i] = depth[i] = 0f; continue; }        // torn off, stowed or a remote copy
                depth[i] = Depth(leg);
                load[i] = depth[i] > 0f ? Mathf.Max(Spring(leg) + Damper(leg), 0f) : 0f;
                contact |= depth[i] > 0f;
            }
            if (contact && !grounded && airborne > 1f)
            {
                touchdown = sink;
                for (int i = 0; i < 3; i++) peak[i] = 0f;
                if (touchdown > HardSink) Log.Info($"hard landing, {touchdown:0.0} m/s, nose {depth[0]:0.00} m");
            }
            for (int i = 0; i < 3; i++) if (load[i] > peak[i]) peak[i] = load[i];
            airborne = contact ? 0f : airborne + Time.fixedDeltaTime;
            grounded = contact;
            sink = -aircraft.rb.velocity.y;                          // after the test: the value of the step before the contact
            if (legs[0] && legs[0].enabled) Lock(legs[0]) = LockAt(Ground(legs[0]));
        }
    }
}
