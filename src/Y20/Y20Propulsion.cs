// Y20Propulsion (R0b rewrite): binding and read-only state of the four D-30KP-2 turbofans (native Turbofan + JetNozzle), the
// weight-on-wheels flag and the turbofan fan spin. Ported from HC-74 0.6.0 HC74Propulsion (fan spin = HC-77 0.3.4 pattern). The
// Tu-95 prop model (contra discs, auto-feather, governed spawn preset) is removed: the Y-20 has no props.
//
// Native facts (decompile BABDD626): Turbofan public GetThrust / GetMaxThrust / GetRPMRatio / GetThrustRatio / GetSpoolPercentage
// (Turbofan.cs:247-297); Turbofan.FixedUpdate hands its thrust to every nozzle; JetNozzle applies thrustTransform.forward x thrust.
// LandingGear.WeightOnWheel(float) is public. No reverse path exists natively: Y20ThrustReverser adds the reverse force.
// Fan spin: every peer except Preview, LateUpdate, each engine from its own GetRPMRatio (spool, idle, shutdown coast-down and engine
// loss follow native propulsion), capped below the blade-pitch Nyquist limit (Y20FanSpinLogic); rest pose restored on mode exit.
// Cockpit values: N1 = Turbofan.GetRPMRatio (native), N2 / EGT are DERIVED display values (the game has neither; see Y20CockpitLogic).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Y20Runtime
{
    public enum Y20ReverseState { Disarmed, Armed, Deployed }

    [Flags]
    public enum Y20ReverseInhibit
    {
        None = 0,
        FeatureOff = 1 << 0,
        GearUp = 1 << 1,
        NotOnGround = 1 << 2,
        AboveRadarAltitude = 1 << 3,
        BelowLatchSpeed = 1 << 4,
        BrakeReleased = 1 << 5,
        ThrottleLow = 1 << 6,
        EngineInoperable = 1 << 7,
        NotFitted = 1 << 8,
        MissingParts = 1 << 9,
    }

    public sealed class Y20Engine
    {
        public int Number { get; internal set; }
        public int Index => Number - 1;
        public string Label => Index >= 0 && Index < Y20Keys.EngineLabels.Length ? Y20Keys.EngineLabels[Index] : "?";
        public Turbofan Turbofan { get; internal set; }
        public JetNozzle Nozzle { get; internal set; }
        /// <summary>Part that holds the Turbofan (engine key, else nacelle key).</summary>
        public UnitPart HostPart { get; internal set; }
        public UnitPart NacellePart { get; internal set; }
        public Transform FanTransform { get; internal set; }
        /// <summary>Reverser fitted on this engine ([Reverser] Engines, default outboard pair 1 + 4).</summary>
        public bool ReverserFitted { get; internal set; }

        public Y20ReverseState ReverseState { get; internal set; }
        public Y20ReverseInhibit ReverseInhibit { get; internal set; } = Y20ReverseInhibit.FeatureOff;
        public float ReversePosition { get; internal set; }
        public float ReverseForce { get; internal set; }
        /// <summary>Set by the Turbofan.OnEngineDisable event (engine killed).</summary>
        public bool Failed { get; internal set; }

        public float Thrust => Turbofan != null ? Turbofan.GetThrust() : 0f;
        public float N1 => Turbofan != null ? Mathf.Max(0f, Turbofan.GetRPMRatio()) : 0f;
        public float Spool => Turbofan != null ? Mathf.Clamp01(Turbofan.GetSpoolPercentage()) : 0f;
        public bool Detached => HostPart != null && HostPart.IsDetached();
        public bool Bound => Turbofan != null && Nozzle != null;
    }

    public sealed class Y20Propulsion : Y20Feature
    {
        readonly Y20Engine[] engines = new Y20Engine[Y20Keys.EngineCount];
        readonly Quaternion[] fanRest = new Quaternion[Y20Keys.EngineCount];
        readonly float[] fanAngleDeg = new float[Y20Keys.EngineCount];
        readonly List<Action> unsubscribe = new List<Action>();
        LandingGear[] gears = Array.Empty<LandingGear>();
        bool setupDone, fansMoved;

        public Y20Propulsion(Y20AircraftController owner) : base(owner, "Propulsion") { Y20ThrustReverser.EnsureInitialized(); }

        public IReadOnlyList<Y20Engine> Engines => engines;
        public Y20Engine GetEngine(int index) => index >= 0 && index < engines.Length ? engines[index] : null;
        public Y20ReverseState AggregateReverseState { get; private set; }
        public Y20ReverseInhibit AggregateInhibit { get; private set; } = Y20ReverseInhibit.FeatureOff;
        public bool WeightOnWheels { get; private set; }
        public int BoundCount { get; private set; }
        public int FansFound { get; private set; }

        public override bool Enabled => owner.Mode == Y20SimMode.Local || owner.Mode == Y20SimMode.Remote;

        internal void EnsureSetup() { if (!setupDone && Aircraft != null) Setup(); }

        void Setup()
        {
            setupDone = true;
            var parts = owner.Parts;
            var fitted = Y20Keys.ParseEngineSet(Y20ThrustReverser.EnginesEntry != null ? Y20ThrustReverser.EnginesEntry.Value : null);
            int bound = 0, fans = 0;
            for (int i = 0; i < engines.Length; i++)
            {
                var e = new Y20Engine { Number = i + 1, ReverserFitted = fitted[i] };
                string ek = Y20Keys.EngineKeys[i], nk = Y20Keys.NacelleKeys[i];
                e.NacellePart = parts.Find(nk);
                e.Turbofan = parts.FindComponent<Turbofan>(ek);
                e.HostPart = e.Turbofan != null ? parts.Find(ek) : null;
                if (e.Turbofan == null) { e.Turbofan = parts.FindComponent<Turbofan>(nk); e.HostPart = e.Turbofan != null ? e.NacellePart : null; }
                if (e.HostPart != null) e.Nozzle = e.HostPart.GetComponentInChildren<JetNozzle>(true);
                if (e.Nozzle == null) e.Nozzle = parts.FindComponent<JetNozzle>(ek) ?? parts.FindComponent<JetNozzle>(nk);
                string fanName = Y20Keys.FanFramePrefix + ek;
                Transform fan = FindDeep(parts.Find(ek)?.transform, fanName) ?? FindDeep(e.NacellePart?.transform, fanName);
                e.FanTransform = fan;
                if (fan != null) { fanRest[i] = fan.localRotation; fans++; }
                if (e.Bound) bound++;
                else Y20Log.WarnOnce("engine:missing:" + i, $"engine {i + 1}: Turbofan {(e.Turbofan != null ? "found" : "missing")} / JetNozzle " +
                    $"{(e.Nozzle != null ? "found" : "missing")} on '{ek}' / '{nk}'; that engine's runtime features stay native.");
                if (e.Turbofan != null)
                {
                    var tf = e.Turbofan; var eng = e;
                    Action h = () => eng.Failed = true;
                    tf.OnEngineDisable += h;
                    unsubscribe.Add(() => { if (tf != null) tf.OnEngineDisable -= h; });
                }
                engines[i] = e;
            }
            if (fans < engines.Length)
                Y20Log.WarnOnce("engine:fans", $"{fans} of {engines.Length} fan spin frames ({Y20Keys.FanFramePrefix}<EngineKey>) found; engines run without the missing fan visuals.");
            BoundCount = bound; FansFound = fans;

            var list = new List<LandingGear>();
            var seen = new HashSet<LandingGear>();
            if (Aircraft.partLookup != null)
                foreach (var p in Aircraft.partLookup)
                {
                    if (p == null || p.parentUnit != Aircraft) continue;
                    foreach (var g in p.GetComponentsInChildren<LandingGear>(true)) if (g != null && seen.Add(g)) list.Add(g);
                }
            gears = list.ToArray();
            Y20Log.Verbose($"{owner.DisplayName}: {bound}/{engines.Length} turbofans bound, {fans} fan frames, {gears.Length} gear legs.");
        }

        internal static Transform FindDeep(Transform root, string name)
        {
            if (root == null || name == null) return null;
            if (root.name == name) return root;
            for (int k = 0; k < root.childCount; k++)
            {
                var r = FindDeep(root.GetChild(k), name);
                if (r != null) return r;
            }
            return null;
        }

        protected override void FixedStep(float dt)
        {
            if (!setupDone) Setup();
            var a = Aircraft;
            if (a == null) return;
            bool wow = false;
            if (owner.Mode == Y20SimMode.Local)
            {
                for (int i = 0; i < gears.Length; i++)
                    if (gears[i] != null && gears[i].WeightOnWheel(0f)) { wow = true; break; }
            }
            else wow = a.gearDeployed && a.radarAlt <= Y20Config.Reverser.RadarAltMaxM;
            WeightOnWheels = wow;
            var rev = owner.ThrustReverser;
            if (rev == null || rev.Failed || !rev.Enabled) ResetReverse();
        }

        protected internal override void OnModeChanged(Y20SimMode previous, Y20SimMode current)
        {
            if (current == Y20SimMode.Preview || current == Y20SimMode.None) RestoreNative();
        }

        protected override void FrameStep(float dt)
        {
            if (!setupDone) Setup();
            if (Aircraft == null || dt <= 0f || !Y20Plugin.On(Y20Plugin.FanSpin)) return;
            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null || e.FanTransform == null || e.Turbofan == null) continue;
                float step = Y20FanSpinLogic.StepDegrees(e.Turbofan.GetRPMRatio(), dt);
                if (step == 0f) continue;
                fanAngleDeg[i] = Y20FanSpinLogic.WrapDegrees(fanAngleDeg[i] + step);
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

        protected override void ReleaseOnTeardown()
        {
            for (int i = 0; i < unsubscribe.Count; i++) { try { unsubscribe[i](); } catch { /* engine already destroyed */ } }
            unsubscribe.Clear();
        }

        internal void ResetReverse()
        {
            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null) continue;
                e.ReverseState = Y20ReverseState.Disarmed;
                e.ReverseInhibit = Y20ReverseInhibit.FeatureOff | (e.Bound ? Y20ReverseInhibit.None : Y20ReverseInhibit.MissingParts)
                    | (e.ReverserFitted ? Y20ReverseInhibit.None : Y20ReverseInhibit.NotFitted)
                    | (e.Detached ? Y20ReverseInhibit.EngineInoperable : Y20ReverseInhibit.None);
                e.ReversePosition = 0f;
                e.ReverseForce = 0f;
            }
            AggregateReverseState = Y20ReverseState.Disarmed;
            AggregateInhibit = Y20ReverseInhibit.FeatureOff;
        }

        internal void PublishReverse(Y20ReverseState state, Y20ReverseInhibit inhibit)
        {
            AggregateReverseState = state;
            AggregateInhibit = inhibit;
        }
    }
}
