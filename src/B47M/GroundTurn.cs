using HarmonyLib;
using UnityEngine;

namespace B47M
{
    // Local to the B-47M's native gear. No force injection or change to the
    // wheel failure criteria. Full steering at walking speed, less at speed.
    [DefaultExecutionOrder(-50)]
    public sealed class GroundTurn : MonoBehaviour
    {
        public LandingGear gear;
        public Aircraft plane;
        public BoxCollider debris;
        public bool steering;
        internal const float Wheelbase = 11f, FullLock = 33f, CornerAccel = 4.8f;
        internal const float OutriggerRate = 245000f, OutriggerDamping = 42000f;
        internal const float SnubberStart = .27f, SnubberRate = 920000f, ExtraDamping = 135000f;
        internal const float ExposedTop = .70f, ExtendedBottom = 2.62f;
        static readonly AccessTools.FieldRef<LandingGear, float> compression =
            AccessTools.FieldRefAccess<LandingGear, float>("compressionDistance");
        static readonly AccessTools.FieldRef<LandingGear, float> spring =
            AccessTools.FieldRefAccess<LandingGear, float>("springRate");
        static readonly AccessTools.FieldRef<LandingGear, float> damper =
            AccessTools.FieldRefAccess<LandingGear, float>("dampingRate");
        static readonly AccessTools.FieldRef<LandingGear, float> maxSteer =
            AccessTools.FieldRefAccess<LandingGear, float>("steeringLock");

        void Awake()
        {
            if (debris && gear) gear.onGearBreak += FitBrokenStrut;
        }

        void OnDestroy()
        {
            if (gear) gear.onGearBreak -= FitBrokenStrut;
        }

        // Native BreakWheel enables the debris box immediately after this event.
        // A full-length box starts inside both adjacent engine hulls and below
        // the pavement. Use only the exposed shaft and tyre at the actual stroke.
        void FitBrokenStrut(LandingGear leg)
        {
            if (!debris) return;
            float bottom = ExtendedBottom - Mathf.Clamp(compression(leg), 0f, .68f);
            debris.center = new Vector3(0, -.5f * (ExposedTop + bottom), 0);
            debris.size = new Vector3(.385f, bottom - ExposedTop, .72f);
        }

        void FixedUpdate()
        {
            if (!gear || !gear.enabled || !plane || !plane.LocalSim || !plane.rb) return;
            if (steering)
            {
                // The two centreline bogies steer like a bicycle. Limit turn
                // curvature before tyre saturation transfers a large rolling
                // moment onto a single outrigger. Keep fine rudder authority.
                float v2 = plane.rb.velocity.sqrMagnitude;
                float limit = Mathf.Atan2(Wheelbase * CornerAccel, v2) * Mathf.Rad2Deg;
                float input = Mathf.Max(.12f, Mathf.Abs(plane.GetInputs().yaw));
                maxSteer(gear) = Mathf.Min(FullLock, Mathf.Max(1.5f, limit) / input);
                return;
            }
            // Second-stage spring engages only after the static stroke range.
            // Effective rate produces F = k1*x + k2*max(0,x-x0) through the
            // existing LandingGear force path. The previous sampled compression
            // also blends in extra damping before the native end stop.
            float x = compression(gear);
            spring(gear) = x > SnubberStart ? OutriggerRate + SnubberRate * (x - SnubberStart) / x : OutriggerRate;
            damper(gear) = OutriggerDamping + ExtraDamping * Mathf.InverseLerp(SnubberStart, .42f, x);
        }
    }
}
