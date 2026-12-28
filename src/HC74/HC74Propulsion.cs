// HC74Propulsion: binding and read-only state of the four Turbofan -> JetNozzle engines (R2 rewrite; W file of the MC-36
// 0.5.2 fork, whose turboprop reverse / auto-feather / beta visual is not ported: the HC-74 has no props).
//
// Sources: view propulsion.engines[] (engine 1..4 = nacelle_outer_L, nacelle_inner_L, nacelle_inner_R, nacelle_outer_R; Turbofan
// AND one JetNozzle on the same nacelle part), propulsion.reverse (net -0.40 T, deployment 1.0 /s, latch speed 3 m/s) and
// HC74.runtime.json "reverser" / "names.nozzles" (HC74RuntimeConfig).
//
// Native facts this relies on (decompile BABDD626, game_api.py):
//   * Turbofan (Turbofan.cs:4): public GetThrust() / GetMaxThrust() / GetRPMRatio() / GetThrustRatio() / GetSpoolPercentage();
//     Turbofan.FixedUpdate hands its whole thrust to every nozzle (Turbofan.cs:421); JetNozzle.Thrust applies
//     thrustTransform.forward x thrust at the nozzle (JetNozzle.cs:409). Neither has a reverse path:
//     ControlsFilter.ReverseThrust is read only by the AI vertical-landing branch (view propulsion.reverse.implementation).
//   * LandingGear.WeightOnWheel(float threshold) (public, LandingGear.cs:455).
//
// Scope: find the engines, publish thrust / spool / weight-on-wheels for the HUD and telemetry. The reverser force, arming and the
// reverser visuals (HC74_Reverser_1..4) are HC74ThrustReverser (R3, lane runtime-A2): it steps after this feature and writes the
// per-engine reverse fields and the aggregate (PublishReverse); while it is absent, off or failed every engine reports
// Disarmed / FeatureOff and nothing native is changed.
using System;
using System.Collections.Generic;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    /// <summary>Reverser state per engine (HUD: ARMED / DEPLOYED / DISARMED).</summary>
    public enum HC74ReverseState
    {
        Disarmed,
        /// <summary>On the ground, gear down, above the latch speed (or latched): Brake + throttle will deploy.</summary>
        Armed,
        /// <summary>Reverser position above zero (deploying, deployed or stowing).</summary>
        Deployed,
    }

    /// <summary>Why a reverser is not deploying (bit set; None while commanded).</summary>
    [Flags]
    public enum HC74ReverseInhibit
    {
        None = 0,
        FeatureOff = 1 << 0,
        GearUp = 1 << 1,
        NotOnGround = 1 << 2,
        AboveRadarAltitude = 1 << 3,
        BelowLatchSpeed = 1 << 4,
        BrakeReleased = 1 << 5,
        ThrottleLow = 1 << 6,
        /// <summary>The engine is not producing thrust (destroyed, detached or no fuel).</summary>
        EngineInoperable = 1 << 7,
        MissingParts = 1 << 9,
    }

    /// <summary>One Turbofan + JetNozzle engine. Read-only for other modules.</summary>
    public sealed class HC74Engine
    {
        /// <summary>Engine number 1..4 (view propulsion.engines[].name engine1..engine4).</summary>
        public int Number { get; internal set; }
        public int Index => Number - 1;
        public bool IsLeft => Number <= 2;
        public bool IsInner => Number == 2 || Number == 3;
        /// <summary>view propulsion.engines[].id.</summary>
        public string Id => Index >= 0 && Index < HC74Names.EngineIds.Length ? HC74Names.EngineIds[Index] : "?";

        public Turbofan Turbofan { get; internal set; }
        public JetNozzle Nozzle { get; internal set; }
        public UnitPart NacellePart { get; internal set; }
        /// <summary>Spin frame Fan_&lt;nacelle&gt; carrying the front fan + LP turbine meshes (local +Z axis).</summary>
        public Transform FanTransform { get; internal set; }

        public HC74ReverseState ReverseState { get; internal set; }
        public HC74ReverseInhibit ReverseInhibit { get; internal set; } = HC74ReverseInhibit.FeatureOff;
        /// <summary>0 stowed .. 1 deployed (HC74ThrustReverser).</summary>
        public float ReversePosition { get; internal set; }
        /// <summary>Runtime reverse force (N) applied this step (simulating peer; 0 on remote copies).</summary>
        public float ReverseForce { get; internal set; }

        /// <summary>Current native thrust (N).</summary>
        public float Thrust => Turbofan != null ? Turbofan.GetThrust() : 0f;
        /// <summary>RPM ratio 0..1 (Turbofan.GetRPMRatio).</summary>
        public float PowerRatio => Turbofan != null ? Mathf.Clamp01(Turbofan.GetRPMRatio()) : 0f;
        public bool Detached => NacellePart != null && NacellePart.IsDetached();
        public bool Bound => Turbofan != null && Nozzle != null;
    }

    public sealed class HC74Propulsion : HC74Feature
    {
        readonly HC74Engine[] engines = new HC74Engine[HC74Names.EngineCount];
        readonly Quaternion[] fanRest = new Quaternion[HC74Names.EngineCount];
        readonly float[] fanAngleDeg = new float[HC74Names.EngineCount];
        LandingGear[] mainGear = Array.Empty<LandingGear>();
        bool setupDone, fansMoved;

        public HC74Propulsion(HC74AircraftController owner) : base(owner, "Propulsion") { }

        /// <summary>Engines by index 0..3 (= engine number 1..4). Entries exist after the first step; parts may be null.</summary>
        public IReadOnlyList<HC74Engine> Engines => engines;
        public HC74Engine GetEngine(int index) => index >= 0 && index < engines.Length ? engines[index] : null;

        public HC74ReverseState AggregateReverseState { get; private set; }
        public HC74ReverseInhibit AggregateInhibit { get; private set; } = HC74ReverseInhibit.FeatureOff;
        /// <summary>Any main bogie compressed (simulating peer) or gear down and radar altitude within the config bound.</summary>
        public bool WeightOnWheels { get; private set; }
        /// <summary>Mean RPM ratio of the bound engines.</summary>
        public float MeanPowerRatio { get; private set; }
        /// <summary>Number of engines with both Turbofan and JetNozzle found.</summary>
        public int BoundCount { get; private set; }

        public override bool Enabled => owner.Mode == HC74SimMode.Local || owner.Mode == HC74SimMode.Remote;

        void Setup()
        {
            setupDone = true;
            var parts = owner.Parts;
            var names = owner.Config?.Names;
            int bound = 0, fansFound = 0;
            for (int i = 0; i < engines.Length; i++)
            {
                // config names.nozzles (per instance, the HC-77 copy may differ) wins over the compiled list
                string part = names?.Nozzles != null && i < names.Nozzles.Length && !string.IsNullOrEmpty(names.Nozzles[i])
                    ? names.Nozzles[i] : HC74Names.EngineNacelles[i];
                var e = new HC74Engine { Number = i + 1 };
                e.NacellePart = parts.Find(part);
                e.Turbofan = parts.FindComponent<Turbofan>(part);
                e.Nozzle = parts.FindComponent<JetNozzle>(part);
                var host = e.NacellePart != null ? e.NacellePart.transform : null;
                string fanName = HC74Names.FanFramePrefix + (e.NacellePart != null ? e.NacellePart.gameObject.name : part);
                var fan = host != null ? (host.Find(fanName) ?? HC74ThrustReverser.FindDeep(host, fanName)) : null;
                e.FanTransform = fan;
                if (fan != null) { fanRest[i] = fan.localRotation; fansFound++; }
                if (e.Bound) bound++;
                else HC74Log.WarnOnce("engine:missing:" + i,
                    $"engine {i + 1}: Turbofan {(e.Turbofan != null ? "found" : "missing")} / JetNozzle {(e.Nozzle != null ? "found" : "missing")} on '{part}'.");
                engines[i] = e;
            }
            if (fansFound < engines.Length)
                HC74Log.WarnOnce("engine:fans", $"{fansFound} of {engines.Length} fan spin frames found; engines run without missing fan visuals.");
            BoundCount = bound;

            var gears = new List<LandingGear>();
            var seen = new HashSet<LandingGear>();
            var lookup = Aircraft.partLookup;
            string[] mainNames = names?.MainGears;
            if (lookup != null)
                foreach (var p in lookup)
                {
                    if (p == null || p.parentUnit != Aircraft) continue;
                    foreach (var g in p.GetComponentsInChildren<LandingGear>(true))
                    {
                        if (g == null || !seen.Add(g)) continue;
                        string n = g.gameObject.name;
                        if (HC74Names.IsMainGear(n) || IsConfiguredMainGear(mainNames, n)) gears.Add(g);
                    }
                }
            if (gears.Count != HC74Names.MainGearObjects.Length)
                HC74Log.WarnOnce("gear:count", $"{gears.Count} of {HC74Names.MainGearObjects.Length} main-bogie LandingGear objects found.");
            mainGear = gears.ToArray();
            HC74Log.Verbose($"{owner.DisplayName}: {bound}/{engines.Length} engines bound, {mainGear.Length} main gears.");
        }

        /// <summary>Config names.main_gears holds the leg frames; the LandingGear object is "&lt;leg&gt;_LandingGear".</summary>
        static bool IsConfiguredMainGear(string[] legs, string goName)
        {
            if (legs == null || goName == null) return false;
            for (int i = 0; i < legs.Length; i++)
                if (legs[i] != null && (goName == legs[i] || goName == legs[i] + HC74Names.LandingGearSuffix)) return true;
            return false;
        }

        protected override void FixedStep(float dt)
        {
            if (!setupDone) Setup();
            var a = Aircraft;
            if (a == null) return;

            bool wow = false;
            if (owner.Mode == HC74SimMode.Local)
            {
                for (int i = 0; i < mainGear.Length; i++)
                    if (mainGear[i] != null && mainGear[i].WeightOnWheel(0f)) { wow = true; break; }
            }
            else
            {
                float radarMax = owner.Config?.Reverser?.RadarAltMaxM ?? 2f;
                wow = a.gearDeployed && a.radarAlt <= radarMax;
            }
            WeightOnWheels = wow;

            float sum = 0f; int n = 0;
            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null) continue;
                if (e.Turbofan != null && !e.Detached) { sum += e.PowerRatio; n++; }
            }
            MeanPowerRatio = n > 0 ? sum / n : 0f;
            // HC74ThrustReverser (stepped after this feature) owns the reverse fields while it runs
            var reverser = owner.ThrustReverser;
            if (reverser == null || reverser.Failed || !reverser.Enabled) ResetReverse();
        }

        protected internal override void OnModeChanged(HC74SimMode previous, HC74SimMode current)
        {
            if (current == HC74SimMode.Preview || current == HC74SimMode.None) RestoreNative();
        }

        protected override void FrameStep(float dt)
        {
            if (!setupDone) Setup();
            if (Aircraft == null || dt <= 0f) return;
            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null || e.FanTransform == null || e.Turbofan == null) continue;
                float step = HC74FanSpinLogic.StepDegrees(e.Turbofan.GetRPMRatio(), dt);
                if (step == 0f) continue;
                fanAngleDeg[i] = HC74FanSpinLogic.WrapDegrees(fanAngleDeg[i] + step);
                e.FanTransform.localRotation = fanRest[i] * Quaternion.AngleAxis(fanAngleDeg[i], Vector3.forward);
                fansMoved = true;
            }
        }

        protected override void RestoreNative()
        {
            if (fansMoved)
            {
                for (int i = 0; i < engines.Length; i++)
                {
                    fanAngleDeg[i] = 0f;
                    var fan = engines[i]?.FanTransform;
                    if (fan != null) fan.localRotation = fanRest[i];
                }
                fansMoved = false;
            }
            ResetReverse();
        }

        /// <summary>Every engine Disarmed / FeatureOff at position 0 (reverser absent, off, failed or restored).</summary>
        internal void ResetReverse()
        {
            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null) continue;
                e.ReverseState = HC74ReverseState.Disarmed;
                e.ReverseInhibit = HC74ReverseInhibit.FeatureOff | (e.Bound ? HC74ReverseInhibit.None : HC74ReverseInhibit.MissingParts)
                    | (e.Detached ? HC74ReverseInhibit.EngineInoperable : HC74ReverseInhibit.None);
                e.ReversePosition = 0f;
                e.ReverseForce = 0f;
            }
            AggregateReverseState = HC74ReverseState.Disarmed;
            AggregateInhibit = HC74ReverseInhibit.FeatureOff;
        }

        /// <summary>Aggregate written by HC74ThrustReverser after its per-engine step.</summary>
        internal void PublishReverse(HC74ReverseState state, HC74ReverseInhibit inhibit)
        {
            AggregateReverseState = state;
            AggregateInhibit = inhibit;
        }
    }
}
