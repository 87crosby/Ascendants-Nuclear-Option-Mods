using HarmonyLib;
using UnityEngine;

namespace MH47
{
    // Reads the four native legs once per physics step: load, compression and sink of a landing for displays and tests, a warning after a
    // hard landing, and the steering lock over speed. An aft wheel at 55 degrees is right for turning on the spot and wrong at 20 m/s:
    // the lock follows the side acceleration the aircraft can stand. The native code clamps to the lock and moves at its own rate, so the
    // wheels never jump.
    public sealed class GearLoads : MonoBehaviour
    {
        // QA/ground_check.py reads these. Lock (degrees) so that speed^2 * tan(lock) / wheelbase = SideLimit.
        const float FullLock = 55f, LeastLock = 1.5f, SideLimit = 2.2f, Wheelbase = 7.84f;
        const float HardSink = 3f;                                   // m/s, logged once per landing
        static readonly AccessTools.FieldRef<LandingGear, float> Spring = AccessTools.FieldRefAccess<LandingGear, float>("compressionForce");
        static readonly AccessTools.FieldRef<LandingGear, float> Damper = AccessTools.FieldRefAccess<LandingGear, float>("dampingForce");
        static readonly AccessTools.FieldRef<LandingGear, float> Depth = AccessTools.FieldRefAccess<LandingGear, float>("compressionDistance");
        static readonly AccessTools.FieldRef<LandingGear, float> Ground = AccessTools.FieldRefAccess<LandingGear, float>("groundSpeed");
        static readonly AccessTools.FieldRef<LandingGear, float> Lock = AccessTools.FieldRefAccess<LandingGear, float>("steeringLock");

        public Aircraft aircraft;
        public LandingGear[] legs;                                   // order of GearLeg.Names: forward left, forward right, aft left, aft right
        public readonly float[] load = new float[4], peak = new float[4], depth = new float[4];      // N, N since touchdown, m
        public float sink, touchdown;                                // m/s down now; at the last first contact
        public bool grounded;
        float airborne;

        internal static void Install(Aircraft a, GearLeg[] made)
        {
            var c = a.gameObject.AddComponent<GearLoads>();
            c.aircraft = a; c.legs = new LandingGear[made.Length];
            for (int i = 0; i < made.Length; i++) c.legs[i] = made[i].gear;
        }

        /// <summary>Largest steering angle at a ground speed, degrees.</summary>
        internal static float LockAt(float speed) =>
            Mathf.Clamp(Mathf.Atan(SideLimit * Wheelbase / Mathf.Max(speed * speed, .01f)) * Mathf.Rad2Deg, LeastLock, FullLock);

        void FixedUpdate()
        {
            if (!aircraft || !aircraft.rb) return;
            bool contact = false;
            float speed = 0f;                                         // of the fastest wheel: in a turn the inner ones are slow, and their lock would open further and further
            for (int i = 0; i < legs.Length; i++) if (legs[i] && legs[i].enabled) speed = Mathf.Max(speed, Mathf.Abs(Ground(legs[i])));
            float angle = LockAt(speed);
            for (int i = 0; i < legs.Length; i++)
            {
                var leg = legs[i];
                if (!leg || !leg.enabled) { load[i] = depth[i] = 0f; continue; }        // torn off or a remote copy
                depth[i] = Depth(leg);
                load[i] = depth[i] > 0f ? Mathf.Max(Spring(leg) + Damper(leg), 0f) : 0f;
                contact |= depth[i] > 0f;
                if (i > 1) Lock(leg) = -angle;
            }
            if (contact && !grounded && airborne > 1f)
            {
                touchdown = sink;
                for (int i = 0; i < peak.Length; i++) peak[i] = 0f;
                if (touchdown > HardSink) Log.Info($"hard landing, {touchdown:0.0} m/s");
            }
            for (int i = 0; i < peak.Length; i++) if (load[i] > peak[i]) peak[i] = load[i];
            airborne = contact ? 0f : airborne + Time.fixedDeltaTime;
            grounded = contact;
            sink = -aircraft.rb.linearVelocity.y;                    // after the test: the value of the step before the contact
        }
    }
}
