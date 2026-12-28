using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace F15EX
{
    /// <summary>
    /// Speed limits of the airframe. The stock Turbojet has one speed knee for all heights, so this moves the knee
    /// with height (R29). It also publishes the placard values that the displays show and feeds ReheatBonus.
    /// </summary>
    public sealed class FlightLimits : MonoBehaviour
    {
        // The one limit table. The filter (Flight.cs), the flaps (FlightMechanics.cs), the AI (AiApproach.cs), the pages
        // (Displays.cs) and the Python checks read it here. Speeds are true airspeed at sea level, m/s.
        internal const float MaxG = 9f;                 // structural placard
        internal const float CommandG = 8.6f;           // full pull; the native filter adds the 1 g of level flight on top of its ramp
        internal const float CommandAlpha = 30f;        // where the filter starts to push back
        internal const float SeaMach = 1.15f, TopMach = 2.5f, TopMachHeight = 12000f;
        internal const float GearSpeed = 154f;          // 300 knots, legs moving or down
        internal const float DroopFull = 95f, DroopGone = 135f;     // flaps and aileron droop are automatic between these speeds
        internal const float RotateSpeed = 80f;

        // True airspeed (m/s) at which dry thrust starts to fall. It is zero 20 % above. Never raise it for more top speed: that gives
        // supercruise. The top speed comes from ReheatBonus.
        static readonly float[] Heights = { 0f, 3000f, 6000f, 9000f, 11000f, 20000f };
        static readonly float[] Knees   = { 338f, 358f, 378f, 392f, 398f, 398f };
        public Aircraft aircraft;
        public Turbojet[] jets;
        public ReheatBonus bonus;
        static readonly AccessTools.FieldRef<Turbojet,float> Knee = AccessTools.FieldRefAccess<Turbojet,float>("maxSpeed");

        /// <summary>Placard Mach number at this height: 1.15 at sea level, 2.5 from 12 km up.</summary>
        public float MachLimit { get; private set; } = SeaMach;
        /// <summary>Placard load factor.</summary>
        public float LoadLimit => MaxG;

        internal static void Install(Aircraft a)
        {
            var limits = a.gameObject.AddComponent<FlightLimits>();
            limits.aircraft = a;
            limits.jets = a.GetComponentsInChildren<Turbojet>(true);
            if (limits.jets.Length != 2) throw new InvalidOperationException("F-15EX has " + limits.jets.Length + " engines, not 2");
            limits.bonus = ReheatBonus.Install(a);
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
            bonus.Apply(height, aircraft.speed / Mathf.Max(LevelInfo.GetSpeedOfSound(height), 1f));
        }
        internal static float Table(float[] x, float[] y, float at)
        {
            for (int i = 1; i < x.Length; i++)
                if (at <= x[i]) return Mathf.Lerp(y[i - 1], y[i], Mathf.InverseLerp(x[i - 1], x[i], at));
            return y[y.Length - 1];
        }
    }

    /// <summary>
    /// More reheat thrust in fast flight high up, where the native engine loses it with the air density alone (R29). Mach 2.4 comes from here.
    /// The factor always multiplies the thrust noted at the build, so it cannot grow from call to call.
    /// </summary>
    public sealed class ReheatBonus : MonoBehaviour
    {
        const float RamGain = 1.75f, RamStart = 1f, RamWidth = 1.2f;                // Mach
        static readonly float[] RamHeights = { 0f, 3000f, 9000f, 12000f, 15000f, 20000f };
        static readonly float[] RamShare   = { 0f, .7f, 1f, 1f, .45f, 0f };
        public JetNozzle[] nozzles;
        public float[] rated;                       // N, one for each reheat stage of the nozzles in their order
        object[] stages;                            // JetNozzle.Afterburner is private, so no public array can hold it
        float written = 1f;
        /// <summary>Factor in force now. Read by the engine page and the tests.</summary>
        public float Factor => written;

        /// <summary>Pure: 1 below Mach 1 at every height, at most 2.75.</summary>
        internal static float Scale(float height, float mach) =>
            1f + RamGain * FlightLimits.Table(RamHeights, RamShare, Mathf.Max(height, 0f)) * Mathf.Clamp01((mach - RamStart) / RamWidth);

        internal static ReheatBonus Install(Aircraft a)
        {
            var b = a.gameObject.AddComponent<ReheatBonus>();
            b.nozzles = a.GetComponentsInChildren<JetNozzle>(true);
            var stages = Stages(b.nozzles);
            if (stages.Length != 2) throw new InvalidOperationException("F-15EX has " + stages.Length + " reheat stages, not 2");
            b.rated = Array.ConvertAll(stages, s => Fields.Get<float>(s, "thrust"));
            return b;
        }
        static object[] Stages(JetNozzle[] nozzles)
        {
            var all = new List<object>();
            foreach (var n in nozzles) foreach (var s in Fields.Get<Array>(n, "afterburners")) all.Add(s);
            return all.ToArray();
        }
        // References are taken while the aircraft is one hierarchy; in flight the game unparents the engines.
        void Awake()
        {
            stages = Stages(nozzles);
            if (stages.Length != rated.Length) throw new InvalidOperationException("F-15EX reheat stages changed after the build");
        }
        internal void Apply(float height, float mach)
        {
            float factor = Scale(height, mach);
            if (Mathf.Abs(factor - written) < .002f && factor != 1f || factor == written) return;
            written = factor;
            for (int i = 0; i < stages.Length; i++) Fields.Set(stages[i], "thrust", rated[i] * factor);
        }
    }
}
