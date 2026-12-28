// TU95Propulsion: runtime auto-feather of BOTH contra discs of a dead engine (Tu-95 R1a port of PB-264 r6 TU95Propulsion; design.json
// runtime.components "feather both discs", propulsion.route B / L13: 2 ConstantSpeedProps on ONE Transmission per engine, one prop body).
//
// Ported unchanged from PB-264 (read-only source PB-264/Source/Runtime/PB264Propulsion.cs, staged D:/TU95-work/fork/pb264-ref):
//   * the feather decision TU95FeatherLogic (pure, logic-tested), the power-loss reasons and their telemetry, the pitch-limit method:
//     featherIfPowerLost is natively dead (a dead TurbineEngine leaves the prop operable and windmilling at governed pitch), so the
//     runtime raises the instance's private bladeMinPitch / bladeMaxPitch toward TU95Config.Feather.PitchDeg; the native AutoPropPitch
//     clamp then moves PropPitch and the same FixedUpdate turns the blade transforms by the delta (forces, visuals and PropPitch stay
//     consistent, the governor is never fought). Limits ramp back when the engine runs again.
// Tu-95 changes:
//   * every engine owns TU95Names.DiscsPerEngine discs (front + rear, opposite hands); one power-loss decision per engine (one
//     TurbineEngine drives both through one Transmission), applied to every operable disc. A disc made inoperable natively (blade
//     damage, detach) is left alone, the other disc still feathers.
//   * binding by part KEY (TU95Names.EngineCoreKeys / EnginePropKeys / EngineNacelleKeys, generated from design.json propulsion.discs);
//     the TurbineEngine is looked up on the core part, then on the nacelle (bundle fallback).
//   * PB-264's ground reverse (beta force + beta visual) is NOT ported: the Tu-95 (NK-12 / AV-60) has no propeller reverse in the
//     design (design.json propulsion has no reverse block); the native reversePitchBraking stays inert.
// Authority: the decision runs on every peer from synced state (Ignition, damage) for telemetry; the pitch limits are written only on
// the simulating peer (TU95SimMode.Local), where the native prop FixedUpdate applies forces.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    /// <summary>Feather state of one disc (front or rear) of an engine.</summary>
    public sealed class TU95Disc
    {
        public ConstantSpeedProp Prop { get; internal set; }
        /// <summary>True while the runtime holds this disc's pitch limits away from native.</summary>
        public bool LimitsActive { get; internal set; }
        public bool Feathered { get; internal set; }
        public float Pitch => Prop != null ? Prop.PropPitch : 0f;
        public float RpmRatio => Prop != null ? Prop.GetRPMRatio() : 0f;
        public float Thrust => Prop != null ? Prop.GetThrust() : 0f;
        public bool Operable => Prop != null && Prop.IsOperable();
        internal float origMinPitch, origMaxPitch, curMinPitch, curMaxPitch;
        internal bool limitsCaptured;
    }

    /// <summary>One engine chain (TurbineEngine -> Transmission -> 2 ConstantSpeedProps). Read-only for other modules and QA.</summary>
    public sealed class TU95Engine
    {
        /// <summary>Engine number 1..4 (1 outer L, 2 inner L, 3 inner R, 4 outer R; TU95Names order).</summary>
        public int Number { get; internal set; }
        public int Index => Number - 1;
        public string Label => Index >= 0 && Index < TU95Names.EngineLabels.Length ? TU95Names.EngineLabels[Index] : Number.ToString();
        public TurbineEngine Turbine { get; internal set; }
        public UnitPart CorePart { get; internal set; }
        public UnitPart NacellePart { get; internal set; }
        public UnitPart PropPart { get; internal set; }
        public TU95Disc[] Discs { get; internal set; } = Array.Empty<TU95Disc>();

        public bool EngineRunning { get; internal set; }
        public bool FeatherCommanded { get; internal set; }
        public TU95PowerLoss PowerLoss { get; internal set; }
        /// <summary>True when every operable disc is at the feather pitch (and at least one disc is feathering).</summary>
        public bool Feathered { get; internal set; }
        public bool AnyFeatherActive { get { for (int i = 0; i < Discs.Length; i++) if (Discs[i].LimitsActive) return true; return false; } }
        public float FeatherStartTime { get; internal set; } = -1f;
        /// <summary>Seconds from the feather start until every operable disc is feathered, -1 until reached (per feather).</summary>
        public float FeatherSeconds { get; internal set; } = -1f;
        public int FeatherCount { get; internal set; }

        /// <summary>Mean disc RPM ratio (native GetRPMRatio), 0 without discs.</summary>
        public float PropRpmRatio { get { float s = 0f; int n = 0; for (int i = 0; i < Discs.Length; i++) if (Discs[i].Prop != null) { s += Discs[i].RpmRatio; n++; } return n > 0 ? s / n : 0f; } }
        /// <summary>|front - rear| RPM ratio (route B: one transmission, the governor should keep them matched).</summary>
        public float DiscRpmSplit => Discs.Length >= 2 && Discs[0].Prop != null && Discs[1].Prop != null ? Mathf.Abs(Discs[0].RpmRatio - Discs[1].RpmRatio) : 0f;
        /// <summary>Sum of the native disc thrusts (N).</summary>
        public float Thrust { get { float s = 0f; for (int i = 0; i < Discs.Length; i++) s += Discs[i].Thrust; return s; } }
        public float PowerRatio
        {
            get
            {
                if (Turbine == null) return 0f;
                float max = Turbine.GetMaxPower();
                return max > 0f ? Mathf.Clamp01(Turbine.GetPower() / max) : 0f;
            }
        }
        public float TurbineRpmRatio => Turbine != null ? Turbine.GetRPMRatio() : 0f;

        internal float stoppedTimer;
        internal bool turbineBound;
        internal bool featherSlowLogged;
    }

    public sealed class TU95Propulsion : TU95Feature
    {
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> BladeMinPitch = TU95Reflect.Field<ConstantSpeedProp, float>("bladeMinPitch");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> BladeMaxPitch = TU95Reflect.Field<ConstantSpeedProp, float>("bladeMaxPitch");
        static readonly AccessTools.FieldRef<TurbineEngine, bool> TurbineOperable = TU95Reflect.Field<TurbineEngine, bool>("operable");
        static readonly AccessTools.FieldRef<TurbineEngine, bool> TurbineHasFuel = TU95Reflect.Field<TurbineEngine, bool>("hasFuel");
        const float FeatherSlowLogSeconds = 10f;

        readonly TU95Engine[] engines = new TU95Engine[TU95Names.EngineCount];
        bool setupDone, featherAvailable;

        public TU95Propulsion(TU95AircraftController owner) : base(owner, "Propulsion") { }

        public IReadOnlyList<TU95Engine> Engines => engines;
        public TU95Engine GetEngine(int index) => index >= 0 && index < engines.Length ? engines[index] : null;
        /// <summary>Mean turbine power ratio over bound engines.</summary>
        public float MeanPowerRatio { get; private set; }
        /// <summary>Engines whose decision says feather (QA telemetry).</summary>
        public int FeatheringCount { get; private set; }

        public override bool Enabled => owner.Mode == TU95SimMode.Local || owner.Mode == TU95SimMode.Remote;
        bool FeatherOn => TU95Plugin.On(TU95Plugin.AutoFeather) && featherAvailable;

        void Setup()
        {
            setupDone = true;
            var parts = owner.Parts;
            for (int i = 0; i < engines.Length; i++)
            {
                var e = new TU95Engine { Number = i + 1 };
                e.CorePart = parts.Find(TU95Names.EngineCoreKeys[i]);
                e.NacellePart = parts.Find(TU95Names.EngineNacelleKeys[i]);
                e.PropPart = parts.Find(TU95Names.EnginePropKeys[i]);
                e.Turbine = parts.FindComponent<TurbineEngine>(TU95Names.EngineCoreKeys[i]) ?? parts.FindComponent<TurbineEngine>(TU95Names.EngineNacelleKeys[i]);
                var props = parts.FindComponents<ConstantSpeedProp>(TU95Names.EnginePropKeys[i]);
                var discs = new TU95Disc[props.Length];
                for (int k = 0; k < props.Length; k++) discs[k] = new TU95Disc { Prop = props[k] };
                e.Discs = discs;
                e.turbineBound = e.Turbine != null;
                if (e.Turbine == null || discs.Length == 0)
                    TU95Log.WarnOnce("prop:missing:" + i, $"engine {e.Label}: TurbineEngine on '{TU95Names.EngineCoreKeys[i]}'/'{TU95Names.EngineNacelleKeys[i]}' or ConstantSpeedProp on '{TU95Names.EnginePropKeys[i]}' not found; auto-feather off for it.");
                else if (discs.Length != TU95Names.DiscsPerEngine)
                    TU95Log.WarnOnce("prop:discs:" + i, $"engine {e.Label}: {discs.Length} ConstantSpeedProps on '{TU95Names.EnginePropKeys[i]}', design says {TU95Names.DiscsPerEngine}; feathering those found.");
                engines[i] = e;
            }
            featherAvailable = BladeMinPitch != null && BladeMaxPitch != null;
            if (!featherAvailable) TU95Log.WarnOnce("feather:unavailable", "auto-feather unavailable (ConstantSpeedProp pitch limits not accessible); props windmill natively.");
        }

        protected internal override void OnModeChanged(TU95SimMode previous, TU95SimMode current)
        {
            if (current != TU95SimMode.Local) RestoreNative();
        }

        protected override void FixedStep(float dt)
        {
            if (!setupDone) Setup();
            float powerSum = 0f; int powerCount = 0, feathering = 0;
            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null) continue;
                if (e.Discs.Length > 0) FeatherStep(e, dt);
                if (e.FeatherCommanded) feathering++;
                if (e.Turbine != null) { powerSum += e.PowerRatio; powerCount++; }
            }
            MeanPowerRatio = powerCount > 0 ? powerSum / powerCount : 0f;
            FeatheringCount = feathering;
        }

        TU95PowerLoss ReadPowerLoss(TU95Engine e)
        {
            var a = Aircraft;
            var turbine = e.Turbine;
            bool present = turbine != null;
            bool operable = present && turbine.IsOperable();
            bool engineOk = operable, fuelOk = true;
            if (present && !operable)
            {
                engineOk = TurbineOperable != null && TurbineOperable(turbine);
                fuelOk = TurbineHasFuel == null || TurbineHasFuel(turbine);
                if (engineOk && fuelOk) engineOk = false;
            }
            return TU95FeatherLogic.Classify(e.turbineBound, present, a.Ignition, engineOk, fuelOk, a.airDensity, TU95Config.Feather.MinAirDensity);
        }

        void FeatherStep(TU95Engine e, float dt)
        {
            var a = Aircraft;
            var loss = ReadPowerLoss(e);
            if (loss != e.PowerLoss)
            {
                TU95Log.Verbose($"{owner.DisplayName}: engine {e.Label} power {(loss == TU95PowerLoss.None ? "back" : "lost")}: {e.PowerLoss} -> {loss} " +
                    $"(turbine rpm {e.TurbineRpmRatio:F2}, disc rpm {e.PropRpmRatio:F2} x limit, {a.speed:F0} m/s, AutoFeather {(FeatherOn ? "on" : "off")}).");
                e.PowerLoss = loss;
            }
            e.EngineRunning = loss == TU95PowerLoss.None;
            bool local = owner.Mode == TU95SimMode.Local;
            if (!FeatherOn || loss == TU95PowerLoss.Unbound || !local)
            {
                for (int k = 0; k < e.Discs.Length; k++) if (e.Discs[k].LimitsActive) RestoreLimits(e, e.Discs[k], dt, instant: !FeatherOn || !local);
                e.FeatherCommanded = false; e.stoppedTimer = 0f; e.Feathered = false;
                return;
            }
            e.stoppedTimer = TU95FeatherLogic.StoppedSeconds(e.stoppedTimer, loss, dt);
            bool anyOperable = false;
            for (int k = 0; k < e.Discs.Length; k++) anyOperable |= e.Discs[k].Operable;
            bool want = TU95FeatherLogic.WantFeather(true, loss, e.stoppedTimer, TU95Config.Feather.Delay, anyOperable);
            e.FeatherCommanded = want;
            float target = TU95Config.Feather.PitchDeg;
            if (want)
            {
                bool startNow = !e.AnyFeatherActive;
                bool all = true; int n = 0;
                for (int k = 0; k < e.Discs.Length; k++)
                {
                    var d = e.Discs[k];
                    // a natively inoperable disc (blade damage / detach) freezes its own pitch: leave it alone
                    if (!d.Operable) { if (d.LimitsActive) RestoreLimits(e, d, dt, instant: true); continue; }
                    HoldFeather(d, dt, target);
                    d.Feathered = TU95FeatherLogic.IsFeathered(d.Prop.PropPitch, target, TU95Config.Feather.FeatheredToleranceDeg);
                    all &= d.Feathered; n++;
                }
                if (startNow && n > 0)
                {
                    e.FeatherCount++; e.FeatherStartTime = Time.time; e.FeatherSeconds = -1f; e.Feathered = false; e.featherSlowLogged = false;
                    TU95Log.Verbose($"{owner.DisplayName}: engine {e.Label} stopped ({loss}, {e.stoppedTimer:F2} s) -> feathering #{e.FeatherCount} {n} disc(s) " +
                        $"to {target:F1} deg at {TU95Config.Feather.RateDegPerSec:F0} deg/s, disc rpm {e.PropRpmRatio:F2} x limit, {a.speed:F0} m/s.");
                }
                bool feathered = n > 0 && all;
                if (feathered && !e.Feathered)
                {
                    e.FeatherSeconds = Time.time - e.FeatherStartTime;
                    TU95Log.Verbose($"{owner.DisplayName}: engine {e.Label} feathered ({n} discs) after {e.FeatherSeconds:F2} s, disc rpm {e.PropRpmRatio:F2} x limit, thrust {e.Thrust / 1000f:F1} kN.");
                }
                else if (!feathered && !e.featherSlowLogged && e.FeatherStartTime >= 0f && Time.time - e.FeatherStartTime > FeatherSlowLogSeconds)
                {
                    e.featherSlowLogged = true;
                    TU95Log.Verbose($"{owner.DisplayName}: engine {e.Label} not feathered after {FeatherSlowLogSeconds:F0} s (disc pitches " +
                        $"{(e.Discs.Length > 0 ? e.Discs[0].Pitch : 0f):F1}/{(e.Discs.Length > 1 ? e.Discs[1].Pitch : 0f):F1} deg).");
                }
                e.Feathered = feathered;
            }
            else
            {
                if (e.AnyFeatherActive && e.FeatherStartTime >= 0f)
                    TU95Log.Verbose($"{owner.DisplayName}: engine {e.Label} feather released ({(loss == TU95PowerLoss.None ? "engine running" : "props inoperable")}); pitch limits return to native.");
                e.FeatherStartTime = -1f; e.Feathered = false;
                for (int k = 0; k < e.Discs.Length; k++) { e.Discs[k].Feathered = false; if (e.Discs[k].LimitsActive) RestoreLimits(e, e.Discs[k], dt, instant: false); }
            }
        }

        static void HoldFeather(TU95Disc d, float dt, float target)
        {
            var prop = d.Prop;
            if (!d.limitsCaptured)
            {
                d.origMinPitch = BladeMinPitch(prop); d.origMaxPitch = BladeMaxPitch(prop);
                d.curMinPitch = d.origMinPitch; d.curMaxPitch = d.origMaxPitch; d.limitsCaptured = true;
            }
            d.curMaxPitch = Mathf.Max(d.curMaxPitch, target);
            // start the ramp from the current pitch so the blades move continuously at the feather rate
            if (!d.LimitsActive) d.curMinPitch = Mathf.Clamp(prop.PropPitch, d.origMinPitch, target);
            d.curMinPitch = Mathf.MoveTowards(d.curMinPitch, target, TU95Config.Feather.RateDegPerSec * dt);
            BladeMinPitch(prop) = d.curMinPitch;
            BladeMaxPitch(prop) = d.curMaxPitch;
            d.LimitsActive = true;
        }

        void RestoreLimits(TU95Engine e, TU95Disc d, float dt, bool instant)
        {
            var prop = d.Prop;
            if (prop == null || !d.limitsCaptured || !featherAvailable) { d.LimitsActive = false; return; }
            // min back at once (the governor lowers pitch at its own pitchRate); max ramped so PropPitch is never snapped
            d.curMinPitch = d.origMinPitch;
            d.curMaxPitch = instant ? d.origMaxPitch : Mathf.MoveTowards(d.curMaxPitch, d.origMaxPitch, TU95Config.Feather.RateDegPerSec * dt);
            BladeMinPitch(prop) = d.curMinPitch;
            BladeMaxPitch(prop) = d.curMaxPitch;
            if (Mathf.Approximately(d.curMaxPitch, d.origMaxPitch))
            {
                d.LimitsActive = false;
                TU95Log.Verbose($"{owner.DisplayName}: engine {e.Label} disc pitch limits native again.");
            }
        }

        protected override void RestoreNative()
        {
            for (int i = 0; i < engines.Length; i++)
            {
                var e = engines[i];
                if (e == null) continue;
                for (int k = 0; k < e.Discs.Length; k++)
                {
                    var d = e.Discs[k];
                    if (d.LimitsActive && d.Prop != null && featherAvailable) { BladeMinPitch(d.Prop) = d.origMinPitch; BladeMaxPitch(d.Prop) = d.origMaxPitch; }
                    d.LimitsActive = false; d.Feathered = false;
                }
                e.FeatherCommanded = false; e.Feathered = false; e.FeatherStartTime = -1f;
            }
        }
    }
}
