using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace B58
{
    /// <summary>
    /// Speed limits of the airframe. The stock Turbojet has one speed knee for all heights, so this moves the knee
    /// with height. It also publishes the placard values that the displays show and feeds ReheatBonus.
    /// </summary>
    public sealed class FlightLimits : MonoBehaviour
    {
        // The one limit table. The filter (Flight.cs), the AI (AiApproach.cs), the pages (Displays.cs) and the Python checks read it here.
        // Speeds are true airspeed at sea level, m/s.
        internal const float MaxG = 4.5f;               // structural placard; the links hold more than 7
        internal const float CommandG = 3.6f;           // full pull; the native filter adds the 1 g of level flight on top of its ramp
        internal const float CommandAlpha = 15f;        // where the filter starts to push back; full aft stick settles near 17 degrees
        internal const float SeaMach = 1.1f, TopMach = 2.05f, TopMachHeight = 11000f;
        internal const float GearSpeed = 154f;          // 300 knots, legs moving or down
        internal const float RotateSpeed = 95f;         // at 70 t; the speed goes with the root of the mass
        internal const float RotatePitch = 13.5f;       // degrees nose up at lift-off. The outer exhausts and the belly pod touch from 15 degrees on

        // True airspeed (m/s) at which dry thrust starts to fall. It is zero 20 % above: this and not the drag ends the climb of speed near
        // Mach 1.1 at sea level and Mach 2 high up, as the inlets did on the real aircraft.
        static readonly float[] Heights = { 0f, 3000f, 6000f, 9000f, 11000f, 20000f };
        static readonly float[] Knees   = { 340f, 375f, 415f, 475f, 535f, 535f };
        public Aircraft aircraft;
        public Turbojet[] jets;
        public ReheatBonus bonus;
        static readonly AccessTools.FieldRef<Turbojet,float> Knee = AccessTools.FieldRefAccess<Turbojet,float>("maxSpeed");

        /// <summary>Placard Mach number at this height: 1.1 at sea level, 2.05 from 11 km up.</summary>
        public float MachLimit { get; private set; } = SeaMach;
        /// <summary>Placard load factor.</summary>
        public float LoadLimit => MaxG;

        internal static void Install(Aircraft a)
        {
            var limits = a.gameObject.AddComponent<FlightLimits>();
            limits.aircraft = a;
            limits.jets = a.GetComponentsInChildren<Turbojet>(true);
            if (limits.jets.Length != 4) throw new InvalidOperationException("B-58 has " + limits.jets.Length + " engines, not 4");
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
    /// More reheat thrust in fast flight high up, where the native engine loses it with the air density alone. Mach 2 comes from here.
    /// The factor always multiplies the thrust noted at the build, so it cannot grow from call to call.
    /// </summary>
    public sealed class ReheatBonus : MonoBehaviour
    {
        const float RamGain = 1.55f, RamStart = .85f, RamWidth = 1.15f;             // Mach
        static readonly float[] RamHeights = { 0f, 3000f, 9000f, 12000f, 15000f, 20000f };
        static readonly float[] RamShare   = { 0f, .1f, .7f, 1f, .5f, 0f };
        public JetNozzle[] nozzles;
        public float[] rated;                       // N, one for each reheat stage of the nozzles in their order
        object[] stages;                            // JetNozzle.Afterburner is private, so no public array can hold it
        float written = 1f;
        /// <summary>Factor in force now. Read by the engine page and the tests.</summary>
        public float Factor => written;

        /// <summary>Pure: 1 below Mach .85 at every height, at most 2.55.</summary>
        internal static float Scale(float height, float mach) =>
            1f + RamGain * FlightLimits.Table(RamHeights, RamShare, Mathf.Max(height, 0f)) * Mathf.Clamp01((mach - RamStart) / RamWidth);

        internal static ReheatBonus Install(Aircraft a)
        {
            var b = a.gameObject.AddComponent<ReheatBonus>();
            b.nozzles = a.GetComponentsInChildren<JetNozzle>(true);
            var stages = Stages(b.nozzles);
            if (stages.Length != 4) throw new InvalidOperationException("B-58 has " + stages.Length + " reheat stages, not 4");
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
            if (stages.Length != rated.Length) throw new InvalidOperationException("B-58 reheat stages changed after the build");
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
