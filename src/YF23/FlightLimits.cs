using HarmonyLib;
using UnityEngine;

namespace YF23
{
    /// <summary>
    /// Speed limits of the airframe. The stock Turbojet has one speed knee for all heights, so this moves the knee
    /// with height. It also publishes the placard values that the displays show.
    /// </summary>
    public sealed class FlightLimits : MonoBehaviour
    {
        // The one limit table. The filter (Flight.cs), the wing (FlightMechanics.cs), the AI (AiApproach.cs), the pages
        // (Displays.cs) and the Python checks read it here. Speeds are true airspeed at sea level, m/s.
        internal const float MaxG = 9f;                 // structural placard, clean and with stores in the bays
        internal const float CommandG = 8.6f;           // full pull; the native filter adds the 1 g of level flight on top of its ramp
        internal const float CommandAlpha = 32f;        // where the filter starts to push back; about 40 degrees at the stop
        internal const float SeaMach = 1.20f, TopMach = 2.1f, TopMachHeight = 11000f;
        internal const float GearSpeed = 154f;          // 300 knots, legs moving or down
        internal const float DroopFull = 90f, DroopGone = 130f;     // the droop of flaps and ailerons is automatic between these speeds
        internal const float RotateSpeed = 76f;         // full pull

        // True airspeed (m/s) at which dry thrust starts to fall. It is zero 20 % above.
        static readonly float[] Heights = { 0f, 3000f, 6000f, 9000f, 11000f, 20000f };
        static readonly float[] Knees   = { 340f, 400f, 470f, 560f, 605f, 480f };
        public Aircraft aircraft;
        public Turbojet[] jets;
        static readonly AccessTools.FieldRef<Turbojet,float> Knee = AccessTools.FieldRefAccess<Turbojet,float>("maxSpeed");

        /// <summary>Placard Mach number at this height: 1.2 at sea level, 2.1 from 11 km up.</summary>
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
