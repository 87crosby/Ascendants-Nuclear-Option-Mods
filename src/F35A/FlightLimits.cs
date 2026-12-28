using HarmonyLib;
using UnityEngine;

namespace F35A
{
    /// <summary>
    /// Speed limits of the airframe. The stock Turbojet has one speed knee for all heights, so this moves the knee
    /// with height (rulings F39). It also publishes the placard values that the displays show.
    /// </summary>
    public sealed class FlightLimits : MonoBehaviour
    {
        // The one limit table. The filter (Flight.cs), the wing (FlightMechanics.cs), the AI (AiApproach.cs), the pages
        // (Displays.cs) and the Python checks read it here. Speeds are true airspeed at sea level, m/s.
        internal const float MaxG = 9f;                 // structural placard, clean and with stores in the bays
        internal const float CommandG = 8.6f;           // full pull; the native filter adds the 1 g of level flight on top of its ramp
        internal const float CommandAlpha = 30f;        // where the filter starts to push back; 32 to 35 degrees at the stop
        internal const float SeaMach = 1.06f, TopMach = 1.6f, TopMachHeight = 9000f;       // 700 knots, and 1.6 from 9 km up
        internal const float GearSpeed = 154f;          // 300 knots, legs moving or down
        internal const float DroopFull = 95f, DroopGone = 135f;     // flaperon droop is automatic between these speeds
        internal const float RotateSpeed = 80f;         // full pull at 22 t; 92 m/s at 31.7 t

        // True airspeed (m/s) at which dry thrust starts to fall. It is zero 20 % above.
        static readonly float[] Heights = { 0f, 3000f, 6000f, 9000f, 11000f, 20000f };
        static readonly float[] Knees   = { 318f, 348f, 385f, 425f, 446f, 446f };
        public Aircraft aircraft;
        public Turbojet[] jets;
        static readonly AccessTools.FieldRef<Turbojet,float> Knee = AccessTools.FieldRefAccess<Turbojet,float>("maxSpeed");

        /// <summary>Placard Mach number at this height: 1.06 (700 knots) at sea level, 1.6 from 9 km up.</summary>
        public float MachLimit { get; private set; } = SeaMach;
        /// <summary>Placard load factor.</summary>
        public float LoadLimit => MaxG;

        internal static void Install(Aircraft a)
        {
            var limits = a.gameObject.AddComponent<FlightLimits>();
            limits.aircraft = a;
            limits.jets = a.GetComponentsInChildren<Turbojet>(true);
        }
        void Start()
        {
            InvokeRepeating(nameof(Refresh), .1f, .25f);
        }
        void Refresh()
        {
            float height = transform.position.y - Datum.LocalSeaY;
            float knee = Table(Heights, Knees, height);
            foreach (var jet in jets) if (jet) Knee(jet) = knee;
            MachLimit = Mathf.Lerp(SeaMach, TopMach, Mathf.InverseLerp(0f, TopMachHeight, height));
        }
        static float Table(float[] x, float[] y, float at)
        {
            for (int i = 1; i < x.Length; i++)
                if (at <= x[i]) return Mathf.Lerp(y[i - 1], y[i], Mathf.InverseLerp(x[i - 1], x[i], at));
            return y[y.Length - 1];
        }
    }
}
