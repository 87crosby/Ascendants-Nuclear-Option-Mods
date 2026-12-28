// PB264Propulsion: ground-only propeller reverse (beta) and runtime auto-feather for the four TurbineEngine ->
// Transmission -> ConstantSpeedProp chains (design.json propulsion.engines[], runtime.components.PB264PropReverse).
//
// Native facts this relies on (rt-work/il, installed Assembly-CSharp 0.34.6):
//   * ConstantSpeedProp.GetThrust() (public) = currentThrust = Dot(blade force sum, prop.forward), computed every
//     FixedUpdate on every peer; the prop applies its own force only when aircraft.LocalSim. IsOperable() (public) is false
//     after a detach (Prop_OnAttachmentBreak) or disabling blade damage. PropPitch is a public float.
//   * reversePitchBraking is natively inert: AutoPropPitch lerps toward it with t = 2 min(throttle - 0.3, 0) max(v, 0) <= 0
//     and Mathf.Lerp clamps t to [0, 1]. Reverse therefore comes from this runtime as a force (DESIGN.md section 8).
//   * featherIfPowerLost is natively dead: featherMode = !operable && featherIfPowerLost is only true while the prop itself is
//     inoperable, and AutoPropPitch returns early when inoperable. A dead TurbineEngine (KillEngine) or a fuel-starved one
//     leaves the prop operable and windmilling at governed pitch. The runtime feathers by raising the instance's private
//     bladeMinPitch / bladeMaxPitch limits toward PB264Config.Feather.PitchDeg: the native AutoPropPitch clamp then moves
//     PropPitch and the same FixedUpdate rotates the blade transforms by the delta, so blade forces, visuals and PropPitch stay
//     consistent and the governor is never fought. Limits are restored (ramped) when the engine runs again.
//     r6: the decision is PB264FeatherLogic (pure, unit-tested in tools/runtime-logic-test); PB264Engine.PowerLoss / Feathered /
//     FeatherSeconds / FeatherCount are the pass-2 telemetry, and [Debug] VerboseLogging logs each power-loss transition, the
//     feather start, "feathered" and the release. A TurbineEngine bound at setup and destroyed since now counts as a power loss
//     (before r6 a Unity-null turbine handed the prop back to native windmilling). The pass-1 engine-out run never stopped an
//     engine (its harness addressed the outer-left ConstantSpeedProp, which has no KillEngine), so it was no evidence against this.
//   * TurbineEngine runs when aircraft.Ignition && operable && hasFuel && airDensity > 0.2 (TurbineEngine.Update);
//     IsOperable() (public) = operable && hasFuel. KillEngine is permanent (no native relight: operable never returns to
//     true); fuel exhaustion recovers on refuel; Ignition is the player's/AI's engine switch (synced).
//   * LandingGear.WeightOnWheel(threshold) (public) = compressionDistance > suspensionTravel x threshold; LandingGear
//     FixedUpdate only runs on the simulating peer (remoteSim && NetId != 0 disables it), so remote peers use
//     gearDeployed && radarAlt <= 2 m as the weight-on-wheels proxy for state/visuals.
//
// Authority: arming state and position run on every peer from the synced ControlInputs (brake, throttle) so the HUD and
// the beta visual agree; the reverse force is applied only on the simulating peer (PB264SimMode.Local).
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PB264Runtime
{
    /// <summary>Reverser state per engine (HUD: ARMED / DEPLOYED / DISARMED).</summary>
    public enum PB264ReverseState
    {
        Disarmed,
        /// <summary>On the ground with the prop operable and above the latch speed (or latched): Brake + throttle will deploy.</summary>
        Armed,
        /// <summary>Beta position above zero (deploying, deployed or retracting).</summary>
        Deployed,
    }

    /// <summary>Why a reverser is not deploying (bit set; None while commanded).</summary>
    [Flags]
    public enum PB264ReverseInhibit
    {
        None = 0,
        FeatureOff = 1 << 0,
        GearUp = 1 << 1,
        NotOnGround = 1 << 2,
        AboveRadarAltitude = 1 << 3,
        BelowLatchSpeed = 1 << 4,
        BrakeReleased = 1 << 5,
        ThrottleLow = 1 << 6,
        PropInoperable = 1 << 7,
        /// <summary>The prop's own thrust is negative (a future native reverse): the runtime force self-disables.</summary>
        NativeReverse = 1 << 8,
        MissingParts = 1 << 9,
    }

    /// <summary>One engine/prop chain. Read-only for other modules.</summary>
    public sealed class PB264Engine
    {
        /// <summary>design.json propulsion.engines[].number (1 outer L, 2 inner L, 3 inner R, 4 outer R).</summary>
        public int Number { get; internal set; }
        public int Index => Number - 1;
        public bool IsLeft => Number <= 2;
        public bool IsInner => Number == 2 || Number == 3;

        public TurbineEngine Turbine { get; internal set; }
        public ConstantSpeedProp Prop { get; internal set; }
        public UnitPart NacellePart { get; internal set; }
        /// <summary>Engine core part (PB264Names.EngineCores; carries the TurbineEngine in the 16:14 design), null in older bundles.</summary>
        public UnitPart CorePart { get; internal set; }
        public UnitPart PropPart { get; internal set; }

        // reverse
        public PB264ReverseState ReverseState { get; internal set; }
        public PB264ReverseInhibit ReverseInhibit { get; internal set; }
        /// <summary>0 stowed .. 1 full beta.</summary>
        public float ReversePosition { get; internal set; }
        public bool ReverseLatched { get; internal set; }
        /// <summary>Magnitude of the runtime reverse force applied this step (N, simulating peer only).</summary>
        public float ReverseForce { get; internal set; }

        // feather
        public bool EngineRunning { get; internal set; }
        public bool FeatherCommanded { get; internal set; }
        /// <summary>True while the runtime holds this prop's pitch limits away from native.</summary>
        public bool FeatherLimitsActive { get; internal set; }
        /// <summary>Why the engine gives no power this step (PB264FeatherLogic.Classify); None while it runs (r6 telemetry).</summary>
        public PB264PowerLoss PowerLoss { get; internal set; }
        /// <summary>True while feathering and PropPitch is within PB264Config.Feather.FeatheredToleranceDeg of the feather pitch.</summary>
        public bool Feathered { get; internal set; }
        /// <summary>Time.time when the current feather began, -1 while not feathering.</summary>
        public float FeatherStartTime { get; internal set; } = -1f;
        /// <summary>Seconds from the feather start until Feathered, -1 until reached (per feather).</summary>
        public float FeatherSeconds { get; internal set; } = -1f;
        /// <summary>Feathers started on this engine since spawn.</summary>
        public int FeatherCount { get; internal set; }
        /// <summary>Prop RPM ratio (ConstantSpeedProp.GetRPMRatio), 0 if the prop is missing.</summary>
        public float PropRpmRatio => Prop != null ? Prop.GetRPMRatio() : 0f;

        /// <summary>Native prop thrust along the prop axis (N), 0 if the prop is missing.</summary>
        public float Thrust => Prop != null ? Prop.GetThrust() : 0f;
        /// <summary>Shaft power ratio of the turbine (currentPower / maxPower), 0..1.</summary>
        public float PowerRatio
        {
            get
            {
                if (Turbine == null) return 0f;
                float max = Turbine.GetMaxPower();
                return max > 0f ? Mathf.Clamp01(Turbine.GetPower() / max) : 0f;
            }
        }
        public bool PropOperable => Prop != null && Prop.IsOperable() && (PropPart == null || !PropPart.IsDetached());

        // runtime-private
        internal Transform[] betaPivots = Array.Empty<Transform>();
        internal Quaternion[] betaBase = Array.Empty<Quaternion>();
        internal float betaApplied;
        internal float bladeSign = -1f;     // (-turnDirection) x (-pitchDirection) as native PropBlade.SetPitch uses it
        internal float stoppedTimer;
        internal float origMinPitch, origMaxPitch, curMinPitch, curMaxPitch;
        internal bool limitsCaptured;
        /// <summary>A TurbineEngine was found at setup (r6: a later Unity-null turbine is a power loss, not "no turbine").</summary>
        internal bool turbineBound;
        internal bool featherSlowLogged;
    }

    public sealed class PB264Propulsion : PB264Feature
    {
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> BladeMinPitch = PB264Reflect.Field<ConstantSpeedProp, float>("bladeMinPitch");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> BladeMaxPitch = PB264Reflect.Field<ConstantSpeedProp, float>("bladeMaxPitch");
        static readonly System.Reflection.FieldInfo TurnDirectionField = AccessTools.Field(typeof(ConstantSpeedProp), "turnDirection");
        static readonly System.Reflection.FieldInfo PitchDirectionField = AccessTools.Field(typeof(ConstantSpeedProp), "pitchDirection");
        // r6 diagnostics only (the power-loss reason): TurbineEngine.IsOperable() = operable && hasFuel; the decision uses IsOperable()
        static readonly AccessTools.FieldRef<TurbineEngine, bool> TurbineOperable = PB264Reflect.Field<TurbineEngine, bool>("operable");
        static readonly AccessTools.FieldRef<TurbineEngine, bool> TurbineHasFuel = PB264Reflect.Field<TurbineEngine, bool>("hasFuel");
        /// <summary>A feather that has not reached the feather pitch after this long logs one verbose line (r6 diagnostics).</summary>
        const float FeatherSlowLogSeconds = 10f;

        readonly PB264Engine[] engines = new PB264Engine[4];
        LandingGear[] mainGear = Array.Empty<LandingGear>();
        bool setupDone;
        bool featherAvailable;

        public PB264Propulsion(PB264AircraftController owner) : base(owner, "Propulsion") { }

        /// <summary>Engines by index 0..3 (= engine number 1..4); entries can be null if the bundle lacks the parts.</summary>
        public IReadOnlyList<PB264Engine> Engines => engines;
        public PB264Engine GetEngine(int index) => index >= 0 && index < engines.Length ? engines[index] : null;

        /// <summary>Aggregate for the HUD: Deployed if any engine is, else Armed if any is, else Disarmed.</summary>
        public PB264ReverseState AggregateReverseState { get; private set; }
        /// <summary>Union of the inhibit flags of all engines that are not deployed.</summary>
        public PB264ReverseInhibit AggregateInhibit { get; private set; }
        /// <summary>Weight on any main gear this step (proxy on remote peers).</summary>
        public bool WeightOnWheels { get; private set; }
        /// <summary>Mean turbine power ratio over operating engines' chains (HUD powered-lift intensity).</summary>
        public float MeanPowerRatio { get; private set; }

        public override bool Enabled => owner.Mode == PB264SimMode.Local || owner.Mode == PB264SimMode.Remote;

        bool ReverseOn => PB264Plugin.On(PB264Plugin.PropReverse);
        bool FeatherOn => PB264Plugin.On(PB264Plugin.AutoFeather) && featherAvailable;

        void Setup()
        {
            setupDone = true;
            var parts = owner.Parts;
            for (int i = 0; i < 4; i++)
            {
                var e = new PB264Engine { Number = i + 1 };
                e.NacellePart = parts.Find(PB264Names.EngineNacelles[i]);
                e.PropPart = parts.Find(PB264Names.EngineProps[i]);
                e.CorePart = parts.Find(PB264Names.EngineCores[i]);
                // design 16:14 build: TurbineEngine on the core part; earlier bundles: on the nacelle
                e.Turbine = parts.FindComponent<TurbineEngine>(PB264Names.EngineCores[i]) ?? parts.FindComponent<TurbineEngine>(PB264Names.EngineNacelles[i]);
                e.Prop = parts.FindComponent<ConstantSpeedProp>(PB264Names.EngineProps[i]);
                e.turbineBound = e.Turbine != null;
                if (e.Turbine == null || e.Prop == null)
                    PB264Log.WarnOnce("prop:missing:" + i, $"engine {i + 1}: TurbineEngine on '{PB264Names.EngineCores[i]}'/'{PB264Names.EngineNacelles[i]}' or ConstantSpeedProp on '{PB264Names.EngineProps[i]}' not found; reverse/feather off for it.");
                if (e.Prop != null)
                {
                    e.bladeSign = ReadBladeSign(e.Prop);
                    // design.json PB264PropReverse.visual = "none": the bundle has no BetaPivot, so the dormant visual is not searched
                    if (PB264Config.Reverse.BetaVisual) CollectBetaPivots(e);
                }
                engines[i] = e;
            }

            var gears = new List<LandingGear>();
            var seen = new HashSet<LandingGear>();
            var lookup = Aircraft.partLookup;
            if (lookup != null)
                foreach (var p in lookup)
                {
                    if (p == null || p.parentUnit != Aircraft) continue;
                    foreach (var g in p.GetComponentsInChildren<LandingGear>(true))
                        if (g != null && seen.Add(g) && PB264Names.IsMainGear(g.gameObject.name)) gears.Add(g);
                }
            if (gears.Count == 0)
            {
                // name mismatch: fall back to every gear leg except the nose leg, so the reverse still works
                foreach (var g in seen) if (g != null && g.gameObject.name != PB264Names.NoseGearObject) gears.Add(g);
                PB264Log.WarnOnce("gear:names", $"no LandingGear on '{PB264Names.MainGearObjects[0]}' .. '{PB264Names.MainGearObjects[PB264Names.MainGearObjects.Length - 1]}' found; " +
                    $"using {gears.Count} legs other than '{PB264Names.NoseGearObject}' for weight on wheels.");
            }
            else if (gears.Count != PB264Names.MainGearObjects.Length)
                PB264Log.WarnOnce("gear:count", $"{gears.Count} of {PB264Names.MainGearObjects.Length} main LandingGear objects found; weight on wheels uses those.");
            mainGear = gears.ToArray();

            featherAvailable = BladeMinPitch != null && BladeMaxPitch != null;
            if (!featherAvailable) PB264Log.WarnOnce("feather:unavailable", "auto-feather unavailable (ConstantSpeedProp pitch limits not accessible); props windmill natively.");
        }

        static float ReadBladeSign(ConstantSpeedProp prop)
        {
            // native PropBlade.SetPitch(delta x (-turnDirection) x (-pitchDirection)); design: clockwise (1), puller (-1)
            float turn = 1f, pitch = -1f;
            try
            {
                if (TurnDirectionField != null) turn = Convert.ToInt32(TurnDirectionField.GetValue(prop));
                if (PitchDirectionField != null) pitch = Convert.ToInt32(PitchDirectionField.GetValue(prop));
            }
            catch (Exception e) { PB264Log.WarnOnce("prop:dir", "prop turn/pitch direction not readable, using design values: " + e.Message); }
            return (-turn) * (-pitch);
        }

        void CollectBetaPivots(PB264Engine e)
        {
            var root = e.PropPart != null ? e.PropPart.transform : e.Prop.transform;
            var list = new List<Transform>(8);
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t != null && t.name == PB264Names.BetaPivot) list.Add(t);
            e.betaPivots = list.ToArray();
            e.betaBase = new Quaternion[e.betaPivots.Length];
            for (int k = 0; k < e.betaPivots.Length; k++) e.betaBase[k] = e.betaPivots[k].localRotation;
            if (e.betaPivots.Length == 0)
                PB264Log.WarnOnce("beta:missing", $"no '{PB264Names.BetaPivot}' transforms under the prop parts; reverse works without the beta blade visual.");
        }

        protected internal override void OnModeChanged(PB264SimMode previous, PB264SimMode current)
        {
            if (current == PB264SimMode.Preview) RestoreNative();
        }

        // ------------------------------------------------------------------------------------------------------------
        protected override void FixedStep(float dt)
        {
            if (!setupDone) Setup();
            var a = Aircraft;
            var inputs = a.GetInputs();
            bool local = owner.Mode == PB264SimMode.Local;

            // ---- shared ground conditions (design.json runtime.components.PB264PropReverse.arming) --------------------
            bool gearDown = !PB264Config.Reverse.RequireGearDown || a.gearDeployed;
            bool lowAlt = a.radarAlt <= PB264Config.Reverse.RadarAltMax;
            bool wow;
            if (local)
            {
                wow = false;
                for (int i = 0; i < mainGear.Length; i++)
                {
                    var g = mainGear[i];
                    if (g != null && g.WeightOnWheel(PB264Config.Reverse.WeightOnWheelThreshold)) { wow = true; break; }
                }
            }
            else wow = a.gearDeployed && lowAlt;
            WeightOnWheels = wow;
            bool brake = inputs.brake >= PB264Config.Reverse.BrakeMin;
            bool throttle = inputs.throttle > PB264Config.Reverse.ThrottleMin;
            float speed = a.speed;
            bool reverseOn = ReverseOn;

            PB264ReverseInhibit groundInhibit = PB264ReverseInhibit.None;
            if (!reverseOn) groundInhibit |= PB264ReverseInhibit.FeatureOff;
            if (!gearDown) groundInhibit |= PB264ReverseInhibit.GearUp;
            if (!wow) groundInhibit |= PB264ReverseInhibit.NotOnGround;
            if (!lowAlt) groundInhibit |= PB264ReverseInhibit.AboveRadarAltitude;

            var aggregate = PB264ReverseState.Disarmed;
            var aggInhibit = PB264ReverseInhibit.None;
            float powerSum = 0f; int powerCount = 0;
            Vector3 aircraftForward = a.transform.forward;

            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null) continue;
                if (e.Prop == null)
                {
                    e.ReverseInhibit = PB264ReverseInhibit.MissingParts; e.ReverseState = PB264ReverseState.Disarmed;
                    aggInhibit |= e.ReverseInhibit;
                    continue;
                }

                // ---- reverse latch and position --------------------------------------------------------------------
                bool operable = e.PropOperable;
                var inhibit = groundInhibit;
                if (!operable) inhibit |= PB264ReverseInhibit.PropInoperable;
                bool groundReady = inhibit == PB264ReverseInhibit.None;
                if (!brake) inhibit |= PB264ReverseInhibit.BrakeReleased;
                if (!throttle) inhibit |= PB264ReverseInhibit.ThrottleLow;
                bool commanded = groundReady && brake && throttle;
                // latch on only at or above the arming speed; once latched stay armed below it until any condition fails
                if (!commanded) e.ReverseLatched = false;
                else if (speed >= PB264Config.Reverse.LatchSpeedMin) e.ReverseLatched = true;
                if (commanded && !e.ReverseLatched) inhibit |= PB264ReverseInhibit.BelowLatchSpeed;

                float target = e.ReverseLatched ? 1f : 0f;
                float rate = target > e.ReversePosition ? PB264Config.Reverse.DeploymentRate : PB264Config.Reverse.RetractionRate;
                e.ReversePosition = Mathf.MoveTowards(e.ReversePosition, target, rate * dt);

                // ---- force (simulating peer only) ------------------------------------------------------------------
                e.ReverseForce = 0f;
                if (local && reverseOn && e.ReversePosition > 0f && operable)
                {
                    float t = e.Prop.GetThrust();
                    Vector3 axis = e.Prop.transform.forward;
                    Vector3 thrustVector = axis * t;
                    if (t < 0f || Vector3.Dot(thrustVector, aircraftForward) <= 0f)
                    {
                        // guards against a future native reverse (design .self_disable) and a reversed prop axis
                        if (t < 0f)
                        {
                            inhibit |= PB264ReverseInhibit.NativeReverse;
                            PB264Log.WarnOnce("reverse:native", "a prop reports negative thrust (native reverse?): the runtime reverse force self-disables while it does. Re-tune PB264PropReverse.");
                        }
                    }
                    else
                    {
                        Vector3 force = -thrustVector * (PB264Config.Reverse.ForceFactor * e.ReversePosition);
                        var rb = e.PropPart != null && e.PropPart.rb != null ? e.PropPart.rb : a.rb;
                        if (rb != null)
                        {
                            rb.AddForceAtPosition(force, e.Prop.transform.position);
                            e.ReverseForce = force.magnitude;
                        }
                    }
                }

                // ---- HUD state (reads the runtime state directly: fixes MC-260 B6) ----------------------------------
                if (e.ReversePosition > PB264Config.Reverse.StowedEpsilon) e.ReverseState = PB264ReverseState.Deployed;
                else if (groundReady && (e.ReverseLatched || speed >= PB264Config.Reverse.LatchSpeedMin)) e.ReverseState = PB264ReverseState.Armed;
                else
                {
                    e.ReverseState = PB264ReverseState.Disarmed;
                    if (groundReady && speed < PB264Config.Reverse.LatchSpeedMin) inhibit |= PB264ReverseInhibit.BelowLatchSpeed;
                }
                e.ReverseInhibit = inhibit;
                if (e.ReverseState > aggregate) aggregate = e.ReverseState;
                if (e.ReverseState != PB264ReverseState.Deployed) aggInhibit |= inhibit;

                // ---- auto-feather ------------------------------------------------------------------------------------
                FeatherStep(e, dt);

                if (e.Turbine != null) { powerSum += e.PowerRatio; powerCount++; }
            }

            AggregateReverseState = aggregate;
            AggregateInhibit = aggInhibit;
            MeanPowerRatio = powerCount > 0 ? powerSum / powerCount : 0f;
        }

        /// <summary>Power-loss reason in the native TurbineEngine.Update running condition's terms (PB264FeatherLogic.Classify).
        /// The private operable / hasFuel reads only split the reason; the decision is IsOperable() as before r6.</summary>
        PB264PowerLoss ReadPowerLoss(PB264Engine e)
        {
            var a = Aircraft;
            var turbine = e.Turbine;
            bool present = turbine != null;                   // Unity null: a destroyed TurbineEngine counts as gone
            bool operable = present && turbine.IsOperable();  // operable && hasFuel
            bool engineOk = operable, fuelOk = true;
            if (present && !operable)
            {
                engineOk = TurbineOperable != null && TurbineOperable(turbine);
                fuelOk = TurbineHasFuel == null || TurbineHasFuel(turbine);
                if (engineOk && fuelOk) engineOk = false;     // IsOperable() is the authority: never call it running
            }
            return PB264FeatherLogic.Classify(e.turbineBound, present, a.Ignition, engineOk, fuelOk, a.airDensity, PB264Config.Feather.MinAirDensity);
        }

        void FeatherStep(PB264Engine e, float dt)
        {
            var a = Aircraft;
            var loss = ReadPowerLoss(e);
            if (loss != e.PowerLoss)
            {
                PB264Log.Verbose($"{owner.DisplayName}: engine {e.Number} power {(loss == PB264PowerLoss.None ? "back" : "lost")}: {e.PowerLoss} -> {loss} " +
                    $"(turbine rpm {(e.Turbine != null ? e.Turbine.GetRPMRatio() : 0f):F2}, prop rpm {e.PropRpmRatio:F2} x limit, pitch {(e.Prop != null ? e.Prop.PropPitch : 0f):F1} deg, " +
                    $"{a.speed:F0} m/s, AutoFeather {(FeatherOn ? "on" : "off")}).");
                e.PowerLoss = loss;
            }
            e.EngineRunning = loss == PB264PowerLoss.None;
            if (!FeatherOn || loss == PB264PowerLoss.Unbound)
            {
                // switch off (or reflection missing): native at once; no turbine bound at setup: nothing to judge, ramp back if held
                if (e.FeatherLimitsActive) RestoreLimits(e, dt, instant: !FeatherOn);
                e.FeatherCommanded = false;
                e.stoppedTimer = 0f;
                e.Feathered = false;
                return;
            }
            e.stoppedTimer = PB264FeatherLogic.StoppedSeconds(e.stoppedTimer, loss, dt);
            // a natively inoperable prop (detached / disabling blade damage) freezes its own pitch: leave it alone
            bool want = PB264FeatherLogic.WantFeather(true, loss, e.stoppedTimer, PB264Config.Feather.Delay, e.Prop.IsOperable());
            e.FeatherCommanded = want;
            var prop = e.Prop;
            if (want)
            {
                if (!e.limitsCaptured)
                {
                    e.origMinPitch = BladeMinPitch(prop);
                    e.origMaxPitch = BladeMaxPitch(prop);
                    e.curMinPitch = e.origMinPitch;
                    e.curMaxPitch = e.origMaxPitch;
                    e.limitsCaptured = true;
                }
                float target = PB264Config.Feather.PitchDeg;
                float step = PB264Config.Feather.RateDegPerSec * dt;
                e.curMaxPitch = Mathf.Max(e.curMaxPitch, target);
                // start the ramp from the current pitch so the blades move continuously at the feather rate
                if (!e.FeatherLimitsActive) e.curMinPitch = Mathf.Clamp(prop.PropPitch, e.origMinPitch, target);
                e.curMinPitch = Mathf.MoveTowards(e.curMinPitch, target, step);
                BladeMinPitch(prop) = e.curMinPitch;
                BladeMaxPitch(prop) = e.curMaxPitch;
                if (!e.FeatherLimitsActive)
                {
                    e.FeatherLimitsActive = true;
                    e.FeatherCount++;
                    e.FeatherStartTime = Time.time;
                    e.FeatherSeconds = -1f;
                    e.Feathered = false;
                    e.featherSlowLogged = false;
                    PB264Log.Verbose($"{owner.DisplayName}: engine {e.Number} stopped ({loss}, {e.stoppedTimer:F2} s) -> feathering #{e.FeatherCount} from " +
                        $"{prop.PropPitch:F1} deg (limits {e.origMinPitch:F1}..{e.origMaxPitch:F1} -> {target:F1} at {PB264Config.Feather.RateDegPerSec:F0} deg/s), " +
                        $"prop rpm {e.PropRpmRatio:F2} x limit, {a.speed:F0} m/s.");
                }
                bool feathered = PB264FeatherLogic.IsFeathered(prop.PropPitch, target, PB264Config.Feather.FeatheredToleranceDeg);
                if (feathered && !e.Feathered)
                {
                    e.FeatherSeconds = Time.time - e.FeatherStartTime;
                    PB264Log.Verbose($"{owner.DisplayName}: engine {e.Number} feathered: pitch {prop.PropPitch:F1} deg after {e.FeatherSeconds:F2} s, " +
                        $"prop rpm {e.PropRpmRatio:F2} x limit, thrust {prop.GetThrust() / 1000f:F1} kN.");
                }
                else if (!feathered && !e.featherSlowLogged && Time.time - e.FeatherStartTime > FeatherSlowLogSeconds)
                {
                    e.featherSlowLogged = true;
                    PB264Log.Verbose($"{owner.DisplayName}: engine {e.Number} not feathered after {FeatherSlowLogSeconds:F0} s: pitch {prop.PropPitch:F1} deg, " +
                        $"limits {BladeMinPitch(prop):F1}..{BladeMaxPitch(prop):F1}, prop operable {prop.IsOperable()}, prop rpm {e.PropRpmRatio:F2} x limit.");
                }
                e.Feathered = feathered;
            }
            else
            {
                if (e.FeatherLimitsActive && e.FeatherStartTime >= 0f)
                    PB264Log.Verbose($"{owner.DisplayName}: engine {e.Number} feather released ({(loss == PB264PowerLoss.None ? "engine running" : prop.IsOperable() ? loss.ToString() : "prop inoperable")}) " +
                        $"at pitch {prop.PropPitch:F1} deg; pitch limits return to native.");
                e.FeatherStartTime = -1f;
                e.Feathered = false;
                if (e.FeatherLimitsActive) RestoreLimits(e, dt, instant: false);
            }
        }

        void RestoreLimits(PB264Engine e, float dt, bool instant)
        {
            var prop = e.Prop;
            if (prop == null || !e.limitsCaptured) { e.FeatherLimitsActive = false; return; }
            // min back at once (the governor lowers pitch at its own pitchRate); max ramped so PropPitch is never snapped
            e.curMinPitch = e.origMinPitch;
            e.curMaxPitch = instant ? e.origMaxPitch : Mathf.MoveTowards(e.curMaxPitch, e.origMaxPitch, PB264Config.Feather.RateDegPerSec * dt);
            BladeMinPitch(prop) = e.curMinPitch;
            BladeMaxPitch(prop) = e.curMaxPitch;
            if (Mathf.Approximately(e.curMaxPitch, e.origMaxPitch))
            {
                e.FeatherLimitsActive = false;
                PB264Log.Verbose($"{owner.DisplayName}: engine {e.Number} pitch limits native again.");
            }
        }

        // ------------------------------------------------------------------------------------------------------------
        // beta visual (every peer; dormant while PB264Config.Reverse.BetaVisual is off, design .visual "none"): BetaPivot rotates
        // the blade meshes -(PropPitch + 15) x position about the blade's pitch axis (the parent blade transform's local Z, the
        // axis native PropBlade.SetPitch rotates about). With no pivots collected the loop below skips every engine.
        // ------------------------------------------------------------------------------------------------------------
        protected override void FrameStep(float dt)
        {
            if (!setupDone) return;
            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null || e.Prop == null || e.betaPivots.Length == 0) continue;
                float pos = e.ReversePosition;
                if (pos <= 0f && e.betaApplied == 0f) continue;
                float beta = pos > 0f ? -(e.Prop.PropPitch + PB264Config.Reverse.BetaVisualOffsetDeg) * pos * e.bladeSign : 0f;
                if (Mathf.Abs(beta - e.betaApplied) < PB264Config.Reverse.BetaVisualUpdateThresholdDeg) continue;
                var rot = Quaternion.AngleAxis(beta, Vector3.forward);
                for (int k = 0; k < e.betaPivots.Length; k++)
                {
                    var t = e.betaPivots[k];
                    if (t != null) t.localRotation = rot * e.betaBase[k];
                }
                e.betaApplied = beta;
            }
        }

        protected override void RestoreNative()
        {
            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null) continue;
                e.ReversePosition = 0f; e.ReverseLatched = false; e.ReverseForce = 0f;
                e.ReverseState = PB264ReverseState.Disarmed;
                if (e.FeatherLimitsActive && e.Prop != null && featherAvailable)
                {
                    BladeMinPitch(e.Prop) = e.origMinPitch;
                    BladeMaxPitch(e.Prop) = e.origMaxPitch;
                    // PropPitch may sit above the restored max: the native clamp brings it back next step
                }
                e.FeatherLimitsActive = false; e.FeatherCommanded = false; e.Feathered = false; e.FeatherStartTime = -1f;
                for (int k = 0; k < e.betaPivots.Length; k++) if (e.betaPivots[k] != null) e.betaPivots[k].localRotation = e.betaBase[k];
                e.betaApplied = 0f;
            }
            AggregateReverseState = PB264ReverseState.Disarmed;
        }
    }
}
