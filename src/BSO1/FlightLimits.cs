using HarmonyLib;
using UnityEngine;

namespace BSO1
{
    /// <summary>
    /// Speed and load limits of the airframe. The stock Turbojet has one speed knee for all heights, so this moves the knee with height:
    /// about Mach .95 at sea level, Mach 1.7 from 11 km up. It publishes the placard values that the displays show and sets the pull of the
    /// fly-by-wire filter for the present mass.
    /// </summary>
    public sealed class FlightLimits : MonoBehaviour
    {
        // True airspeed (m/s) at which thrust starts to fall. It is zero 20 % above.
        static readonly float[] Heights = { 0f, 1500f, 3000f, 6000f, 9000f, 11000f, 13500f, 16000f };
        static readonly float[] Knees   = { 285f, 300f, 318f, 375f, 428f, 460f, 484f, 496f };
        internal const float MaxMach = 1.72f, MaxEquivalent = 255f;     // m/s equivalent airspeed, 495 knots: a warning, the engines can exceed it
        public Aircraft aircraft;
        public Turbojet[] jets;
        ControlsFilter.FlyByWire filter;
        static readonly AccessTools.FieldRef<Turbojet,float> Knee = AccessTools.FieldRefAccess<Turbojet,float>("maxSpeed");

        /// <summary>Placard Mach number at the present height: the lower of the two limits, less with the radar fin.</summary>
        public float MachLimit { get; private set; } = MaxMach;
        /// <summary>Placard load factor at the present mass: 3 light, 2.5 heavy.</summary>
        public float LoadLimit { get; private set; } = 2.5f;

        internal static void Install(Aircraft a)
        {
            var limits = a.gameObject.AddComponent<FlightLimits>();
            limits.aircraft = a;
            limits.jets = a.GetComponentsInChildren<Turbojet>(true);
        }
        void Start()
        {
            // The parts have left the hierarchy of the root by now (full physics), so the filter is not found among the children.
            filter = aircraft.GetControlsFilter().GetFlyByWire();
            InvokeRepeating(nameof(Refresh), .1f, .25f);
        }
        void Refresh()
        {
            float height = transform.position.y - Datum.LocalSeaY;
            float knee = Table(Heights, Knees, height);
            float density = Mathf.Max(aircraft.airDensity, .01f);
            float sound = Mathf.Max(LevelInfo.GetSpeedOfSound(transform.GlobalPosition().y), 200f);
            bool fin = RadarFin.Attached(aircraft);
            if (fin) knee = Mathf.Min(knee, RadarFin.LimitMach * sound);
            foreach (var jet in jets) if (jet) Knee(jet) = knee;
            MachLimit = Mathf.Min(fin ? RadarFin.LimitMach : MaxMach, MaxEquivalent / Mathf.Sqrt(density / 1.225f) / sound);
            LoadLimit = 1f + Flight.PullLimit(aircraft.GetMass());
            filter?.SetGLimit(LoadLimit - 1f);
        }
        internal static float Table(float[] x, float[] y, float at)
        {
            for (int i = 1; i < x.Length; i++)
                if (at <= x[i]) return Mathf.Lerp(y[i - 1], y[i], Mathf.InverseLerp(x[i - 1], x[i], at));
            return y[y.Length - 1];
        }
    }
}
