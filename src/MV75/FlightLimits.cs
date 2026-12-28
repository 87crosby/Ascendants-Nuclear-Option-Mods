using UnityEngine;

namespace MV75
{
    /// <summary>
    /// Speed, load and conversion limits of the airframe. The one limit table: the tilt drive (Rotors.cs), the handling
    /// (Flight.cs), the pages (Displays.cs) and Source/QA/rotor_model.py read it here. Speeds are true airspeed, m/s.
    /// Pylon angle: 0 = rotors up (hover), 90 = rotors forward (cruise), -5 = aft stop.
    /// </summary>
    public sealed class FlightLimits : MonoBehaviour
    {
        internal const float MaxG = 3.5f, MinG = -1f;   // structural placard
        internal const float CommandG = 2.2f;           // the native filter adds the 1 g of level flight on top of its ramp
        internal const float MaxSpeed = 163f;           // 317 knots, never exceed
        internal const float CruiseSpeed = 144f;        // 280 knots
        internal const float GearSpeed = 92f;           // 179 knots, legs moving or down
        internal const float DroopFull = 66f, DroopGone = 94f;      // flaperon droop is automatic between these speeds
        internal const float GroundAngle = 44f;         // largest pylon angle near the ground at low speed: the bare disc stays .9 m clear with the gear down
        internal const float GroundHeight = 9f, GroundSpeed = 60f;

        // Conversion corridor. Fast side: the pylon does not come back past this angle above these speeds (enforced by Rotors).
        // Slow side: below these speeds the wing cannot carry the aircraft at this angle at 13.6 t (shown, not enforced).
        static readonly float[] FastSpeeds = { 58f, 74f, 88f, 101f, 113f };
        static readonly float[] FastAngles = { -5f, 15f, 45f, 75f, 90f };
        static readonly float[] SlowAngles = { 0f, 15f, 30f, 45f, 60f, 75f, 90f };
        static readonly float[] SlowSpeeds = { 0f, 0f, 45f, 59f, 65f, 68f, 74f };

        /// <summary>Placard Mach number, constant.</summary>
        public float MachLimit => MaxSpeed / 340f;
        /// <summary>Placard load factor.</summary>
        public float LoadLimit => MaxG;
        /// <summary>Smallest pylon angle allowed at this airspeed.</summary>
        public static float AngleFloor(float speed) => speed <= FastSpeeds[0] ? FastAngles[0] : Table(FastSpeeds, FastAngles, speed);
        /// <summary>Fast side of the corridor at this pylon angle, m/s.</summary>
        public static float Fastest(float angle) => angle >= 89.5f ? MaxSpeed : Table(FastAngles, FastSpeeds, angle);
        /// <summary>Slow side of the corridor at this pylon angle, m/s.</summary>
        public static float Slowest(float angle) => Table(SlowAngles, SlowSpeeds, angle);

        internal static void Install(Aircraft a)
        {
            if (!a.gameObject.GetComponent<FlightLimits>()) a.gameObject.AddComponent<FlightLimits>();
        }
        internal static float Table(float[] x, float[] y, float at)
        {
            if (at <= x[0]) return y[0];
            for (int i = 1; i < x.Length; i++)
                if (at <= x[i]) return Mathf.Lerp(y[i - 1], y[i], Mathf.InverseLerp(x[i - 1], x[i], at));
            return y[y.Length - 1];
        }
    }
}
