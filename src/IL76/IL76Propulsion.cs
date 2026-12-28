// IL76Propulsion (R0b rewrite): binding and read-only state of the four PS-90A-76 turbofans (native Turbofan + JetNozzle), the
// weight-on-wheels flag and the turbofan fan spin. Ported from HC-74 0.6.0 HC74Propulsion (fan spin = HC-77 0.3.4 pattern). The
// Tu-95 prop model (contra discs, auto-feather, governed spawn preset) is removed: the Il-76 has no props.
//
// Native facts (decompile BABDD626): Turbofan public GetThrust / GetMaxThrust / GetRPMRatio / GetThrustRatio / GetSpoolPercentage
// (Turbofan.cs:247-297); Turbofan.FixedUpdate hands its thrust to every nozzle; JetNozzle applies thrustTransform.forward x thrust.
// LandingGear.WeightOnWheel(float) is public. No reverse path exists natively: IL76ThrustReverser adds the reverse force.
// Fan spin: every peer except Preview, LateUpdate, each engine from its own GetRPMRatio (spool, idle, shutdown coast-down and engine
// loss follow native propulsion), capped below the blade-pitch Nyquist limit (IL76FanSpinLogic); rest pose restored on mode exit.
// Cockpit values: N1 = Turbofan.GetRPMRatio (native), N2 / EGT are DERIVED display values (the game has neither; see IL76CockpitLogic).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace IL76Runtime
{
    public enum IL76ReverseState { Disarmed, Armed, Deployed }

    [Flags]
    public enum IL76ReverseInhibit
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

    public sealed class IL76Engine
    {
        public int Number { get; internal set; }
        public int Index => Number - 1;
        public string Label => Index >= 0 && Index < IL76Keys.EngineLabels.Length ? IL76Keys.EngineLabels[Index] : "?";
        public Turbofan Turbofan { get; internal set; }
        public JetNozzle Nozzle { get; internal set; }
        /// <summary>Part that holds the Turbofan (engine key, else nacelle key).</summary>
        public UnitPart HostPart { get; internal set; }
        public UnitPart NacellePart { get; internal set; }
        public Transform FanTransform { get; internal set; }
        /// <summary>Reverser fitted on this engine ([Reverser] Engines, default outboard pair 1 + 4).</summary>
        public bool ReverserFitted { get; internal set; }

        public IL76ReverseState ReverseState { get; internal set; }
        public IL76ReverseInhibit ReverseInhibit { get; internal set; } = IL76ReverseInhibit.FeatureOff;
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

    public sealed class IL76Propulsion : IL76Feature
    {
        readonly IL76Engine[] engines = new IL76Engine[IL76Keys.EngineCount];
        readonly Quaternion[] fanRest = new Quaternion[IL76Keys.EngineCount];
        readonly float[] fanAngleDeg = new float[IL76Keys.EngineCount];
        readonly List<Action> unsubscribe = new List<Action>();
        LandingGear[] gears = Array.Empty<LandingGear>();
        bool setupDone, fansMoved;

        public IL76Propulsion(IL76AircraftController owner) : base(owner, "Propulsion") { IL76ThrustReverser.EnsureInitialized(); }

        public IReadOnlyList<IL76Engine> Engines => engines;
        public IL76Engine GetEngine(int index) => index >= 0 && index < engines.Length ? engines[index] : null;
        public IL76ReverseState AggregateReverseState { get; private set; }
        public IL76ReverseInhibit AggregateInhibit { get; private set; } = IL76ReverseInhibit.FeatureOff;
        public bool WeightOnWheels { get; private set; }
        public int BoundCount { get; private set; }
        public int FansFound { get; private set; }

        public override bool Enabled => owner.Mode == IL76SimMode.Local || owner.Mode == IL76SimMode.Remote;

        internal void EnsureSetup() { if (!setupDone && Aircraft != null) Setup(); }

        void Setup()
        {
            setupDone = true;
            var parts = owner.Parts;
            var fitted = IL76Keys.ParseEngineSet(IL76ThrustReverser.EnginesEntry != null ? IL76ThrustReverser.EnginesEntry.Value : null);
            int bound = 0, fans = 0;
            for (int i = 0; i < engines.Length; i++)
            {
                var e = new IL76Engine { Number = i + 1, ReverserFitted = fitted[i] };
                string ek = IL76Keys.EngineKeys[i], nk = IL76Keys.NacelleKeys[i];
                e.NacellePart = parts.Find(nk);
                e.Turbofan = parts.FindComponent<Turbofan>(ek);
                e.HostPart = e.Turbofan != null ? parts.Find(ek) : null;
                if (e.Turbofan == null) { e.Turbofan = parts.FindComponent<Turbofan>(nk); e.HostPart = e.Turbofan != null ? e.NacellePart : null; }
                if (e.HostPart != null) e.Nozzle = e.HostPart.GetComponentInChildren<JetNozzle>(true);
                if (e.Nozzle == null) e.Nozzle = parts.FindComponent<JetNozzle>(ek) ?? parts.FindComponent<JetNozzle>(nk);
                string fanName = IL76Keys.FanFramePrefix + ek;
                Transform fan = FindDeep(parts.Find(ek)?.transform, fanName) ?? FindDeep(e.NacellePart?.transform, fanName);
                e.FanTransform = fan;
                if (fan != null) { fanRest[i] = fan.localRotation; fans++; }
                if (e.Bound) bound++;
                else IL76Log.WarnOnce("engine:missing:" + i, $"engine {i + 1}: Turbofan {(e.Turbofan != null ? "found" : "missing")} / JetNozzle " +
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
                IL76Log.WarnOnce("engine:fans", $"{fans} of {engines.Length} fan spin frames ({IL76Keys.FanFramePrefix}<EngineKey>) found; engines run without the missing fan visuals.");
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
            IL76Log.Verbose($"{owner.DisplayName}: {bound}/{engines.Length} turbofans bound, {fans} fan frames, {gears.Length} gear legs.");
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
            if (owner.Mode == IL76SimMode.Local)
            {
                for (int i = 0; i < gears.Length; i++)
                    if (gears[i] != null && gears[i].WeightOnWheel(0f)) { wow = true; break; }
            }
            else wow = a.gearDeployed && a.radarAlt <= IL76Config.Reverser.RadarAltMaxM;
            WeightOnWheels = wow;
            var rev = owner.ThrustReverser;
            if (rev == null || rev.Failed || !rev.Enabled) ResetReverse();
        }

        protected internal override void OnModeChanged(IL76SimMode previous, IL76SimMode current)
        {
            if (current == IL76SimMode.Preview || current == IL76SimMode.None) RestoreNative();
        }

        protected override void FrameStep(float dt)
        {
            if (!setupDone) Setup();
            if (Aircraft == null || dt <= 0f || !IL76Plugin.On(IL76Plugin.FanSpin)) return;
            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null || e.FanTransform == null || e.Turbofan == null) continue;
                float step = IL76FanSpinLogic.StepDegrees(e.Turbofan.GetRPMRatio(), dt);
                if (step == 0f) continue;
                fanAngleDeg[i] = IL76FanSpinLogic.WrapDegrees(fanAngleDeg[i] + step);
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
                e.ReverseState = IL76ReverseState.Disarmed;
                e.ReverseInhibit = IL76ReverseInhibit.FeatureOff | (e.Bound ? IL76ReverseInhibit.None : IL76ReverseInhibit.MissingParts)
                    | (e.ReverserFitted ? IL76ReverseInhibit.None : IL76ReverseInhibit.NotFitted)
                    | (e.Detached ? IL76ReverseInhibit.EngineInoperable : IL76ReverseInhibit.None);
                e.ReversePosition = 0f;
                e.ReverseForce = 0f;
            }
            AggregateReverseState = IL76ReverseState.Disarmed;
            AggregateInhibit = IL76ReverseInhibit.FeatureOff;
        }

        internal void PublishReverse(IL76ReverseState state, IL76ReverseInhibit inhibit)
        {
            AggregateReverseState = state;
            AggregateInhibit = inhibit;
        }
    }
}
