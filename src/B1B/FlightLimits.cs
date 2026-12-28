using HarmonyLib;
using UnityEngine;

namespace B1B
{
    /// <summary>
    /// Speed limits of the airframe. The real aircraft is held at 608 knots low down by dynamic pressure and at
    /// Mach 1.25 high up by its fixed inlets. The stock Turbojet has one speed knee for all heights, so this
    /// moves the knee with height. It also publishes the placard values that the displays show.
    /// </summary>
    public sealed class FlightLimits : MonoBehaviour
    {
        // True airspeed (m/s) at which dry thrust starts to fall. It is zero 20 % above.
        static readonly float[] Heights = { 0f, 3000f, 6000f, 9000f, 12000f, 15000f, 18000f };
        static readonly float[] Knees   = { 281f, 290f, 302f, 313f, 326f, 326f, 326f };
        public Aircraft aircraft;
        public Turbojet[] jets;
        static readonly AccessTools.FieldRef<Turbojet,float> Knee = AccessTools.FieldRefAccess<Turbojet,float>("maxSpeed");

        /// <summary>Placard Mach number at a height and sweep: Mach .92 at sea level, 1.25 above 9 km when swept.</summary>
        public float MachLimit { get; private set; } = .92f;
        /// <summary>Placard load factor. Full stick gives 2.5 to 3.07 g at every weight (verify_balance.py), and the links
        /// between the parts are checked at 3.1 g and 216 t, so that is the limit at every weight.</summary>
        public float LoadLimit => 3.1f;
        const float OpeningMach = .95f;
        SweepGuard sweep;

        internal static void Install(Aircraft a)
        {
            var limits = a.gameObject.AddComponent<FlightLimits>();
            limits.aircraft = a;
            limits.jets = a.GetComponentsInChildren<Turbojet>(true);
        }
        void Start()
        {
            sweep = GetComponent<SweepGuard>();
            InvokeRepeating(nameof(Refresh), .1f, .25f);
        }
        void Refresh()
        {
            float height = transform.position.y - Datum.LocalSeaY;
            float knee = Table(Heights, Knees, height);
            foreach (var jet in jets) if (jet) Knee(jet) = knee;
            float forward = Mathf.Lerp(.92f, .80f, Mathf.InverseLerp(45f, 15f, sweep.Angle));
            float swept = Mathf.Lerp(.92f, 1.25f, Mathf.InverseLerp(0f, 9000f, height));
            MachLimit = Mathf.Lerp(forward, Mathf.Max(forward, swept), Mathf.InverseLerp(45f, 60f, sweep.Angle));
            // While the airspeed interlock holds the wing forward the way out is more speed: that range is not over the limit.
            if (sweep.Held) MachLimit = Mathf.Max(MachLimit, OpeningMach);
        }
        static float Table(float[] x, float[] y, float at)
        {
            for (int i = 1; i < x.Length; i++)
                if (at <= x[i]) return Mathf.Lerp(y[i - 1], y[i], Mathf.InverseLerp(x[i - 1], x[i], at));
            return y[y.Length - 1];
        }
    }
}
