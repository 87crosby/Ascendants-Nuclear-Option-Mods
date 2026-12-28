using HarmonyLib;
using UnityEngine;

namespace AN225
{
    /// <summary>
    /// Speed limits of the airframe: 165 m/s equivalent low down, 850 km/h and Mach .80 high up. The stock Turbojet has one speed knee
    /// for all heights, so this moves the knee with height. It also publishes the placard values that the displays show.
    /// </summary>
    public sealed class FlightLimits : MonoBehaviour
    {
        // True airspeed (m/s) at which thrust starts to fall. It is zero 20 % above.
        static readonly float[] Heights = { 0f, 1500f, 3000f, 4500f, 6000f, 7620f, 9000f, 10700f, 14000f };
        static readonly float[] Knees   = { 165f, 177f, 191f, 207f, 222f, 229f, 229f, 227f, 227f };
        internal const float MaxMach = .80f, MaxEquivalent = 165f;      // m/s
        public Aircraft aircraft;
        public Turbojet[] jets;
        static readonly AccessTools.FieldRef<Turbojet,float> Knee = AccessTools.FieldRefAccess<Turbojet,float>("maxSpeed");

        /// <summary>Placard Mach number at the present height: the lower of the two limits.</summary>
        public float MachLimit { get; private set; } = MaxMach;
        /// <summary>Placard load factor.</summary>
        public float LoadLimit => Flight.LoadPlacard;

        internal static void Install(Aircraft a)
        {
            var limits = a.gameObject.AddComponent<FlightLimits>();
            limits.aircraft = a;
            limits.jets = a.GetComponentsInChildren<Turbojet>(true);
        }
        void Start() => InvokeRepeating(nameof(Refresh), .1f, .25f);
        void Refresh()
        {
            float height = transform.position.y - Datum.LocalSeaY;
            float knee = Table(Heights, Knees, height);
            foreach (var jet in jets) if (jet) Knee(jet) = knee;
            float density = Mathf.Max(aircraft.airDensity, .01f);
            float sound = Mathf.Max(LevelInfo.GetSpeedOfSound(transform.GlobalPosition().y), 200f);
            MachLimit = Mathf.Min(MaxMach, MaxEquivalent / Mathf.Sqrt(density / 1.225f) / sound);
        }
        internal static float Table(float[] x, float[] y, float at)
        {
            for (int i = 1; i < x.Length; i++)
                if (at <= x[i]) return Mathf.Lerp(y[i - 1], y[i], Mathf.InverseLerp(x[i - 1], x[i], at));
            return y[y.Length - 1];
        }
    }
}
