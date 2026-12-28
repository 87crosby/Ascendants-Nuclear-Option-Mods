// TU95PropSpawnPreset (PB-264 4-engine version, ported in Tu-95 R1a): governed propeller state on the first physics frame of an air spawn.
// Tu-95 change: route B (L13) puts TU95Names.DiscsPerEngine ConstantSpeedProps (front + rear disc) on each prop part and ONE Transmission,
// so every disc is queued and the transmission throttle position counts the nominal power of all discs on it. (PB-264: D-PROP, QA r2 4.1;
// design.json runtime.components.TU95PropSpawnPreset, constants TU95Config.SpawnPreset).
//
// Native facts (rt-work/il: Aircraft.cs, ConstantSpeedProp.cs, Transmission.cs, TurbineEngine.cs; Assembly-CSharp 0.34.6):
//   * Aircraft.OnStartClient on the simulating peer: SetLocalSim -> SetComplexPhysics (TU95AircraftController attaches, this
//     feature subscribes) -> SpawnedInPosition (radarAlt measured, onSpawnedInPosition raised) -> air spawn when radarAlt >
//     definition.spawnOffset.y + 1 (throttle 0.6, gear up) -> InitializeUnit -> onInitialize: ConstantSpeedProp_OnInitialize
//     sets RPM = 1.1 x rpmLimit (same air test). TurbineEngine_OnInitialize (onSpawnedInPosition, same test) hot-starts the
//     turbine (throttle 1, currentRPM = maxRPM, startedAmount 1).
//   * PropPitch starts at 0 (fine pitch) and AutoPropPitch slews it at pitchRate 10 deg/s, so an air-spawned prop windmills for
//     ~1.8 s with strongly negative thrust. Transmission.throttlePosition starts at 0 and SmoothDamps (governorSmoothing) toward
//     the requested power, and every FixedUpdate the transmission throttles the turbine to it, so the shaft power also starts
//     near 0. rpmRatio (private) is only computed in PropAnimate (Update), so it is still 0 on a FixedUpdate that runs before the
//     prop's first Update.
//   * ConstantSpeedProp.FixedUpdate: propPitch = PropPitch; AutoPropPitch(); ...; blade.SetPitch((PropPitch - propPitch) x
//     (-turnDirection) x (-pitchDirection)). A PREFIX on the private AutoPropPitch therefore writes PropPitch after the cached
//     copy and the same FixedUpdate turns the blade transforms by exactly the preset change; the native PID step that follows
//     adds at most pitchRate x dt. Writing PropPitch anywhere else would desynchronise blade transforms and PropPitch.
//
// Trigger (design .trigger): the native air test at Aircraft.onSpawnedInPosition; once per ConstantSpeedProp, on its first
// AutoPropPitch after that event (TU95Config.SpawnPreset.ApplyFrames calls); skipped for an inoperable prop, a prop the runtime
// feathers, a prop on a detached part and a non-simulating (remote / preview) aircraft. Writes (design .writes):
//   RPM = RpmRatio x rpmLimit, angularVelocity = RPM x 2 pi / 60 (and rpmRatio = RPM / rpmLimit, the value PropAnimate derives
//         from RPM, so this FixedUpdate's governor and power request see the governed rpm instead of a stale 0),
//   PropPitch = clamp(deg(atan2(V_ax, 0.75 x L x omega)) + max(throttle x targetAOA, -1), bladeMinPitch, bladeMaxPitch) with
//         V_ax = Dot(prop.forward, unitPart.rb.velocity - wind) (the native hubAirVelocity: zero when no LevelInfo exists),
//         L = the mean current blade length (PropBlade.GetCurrentLength, 2.576 m intact in v2.0), throttle = the aircraft's control input,
//   Transmission.throttlePosition = clamp01(throttle x nominalPower / maxPower), throttleSmoothingVel = 0.
// Fallback without the runtime (or with [Features] PropSpawnPreset off): the native transient, documented in the design.
// Per-step cost: one Dictionary.Count read per ConstantSpeedProp.FixedUpdate while nothing is pending.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    public sealed class TU95PropSpawnPreset : TU95Feature
    {
        // ---- native members (TU95Reflect: null + one log line when missing; a missing member skips that write or the preset) -----
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> RpmLimit = TU95Reflect.Field<ConstantSpeedProp, float>("rpmLimit");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> AngularVelocity = TU95Reflect.Field<ConstantSpeedProp, float>("angularVelocity");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> RpmRatioField = TU95Reflect.Field<ConstantSpeedProp, float>("rpmRatio");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> TargetAoa = TU95Reflect.Field<ConstantSpeedProp, float>("targetAOA");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> BladeMinPitch = TU95Reflect.Field<ConstantSpeedProp, float>("bladeMinPitch");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> BladeMaxPitch = TU95Reflect.Field<ConstantSpeedProp, float>("bladeMaxPitch");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> NominalPower = TU95Reflect.Field<ConstantSpeedProp, float>("nominalPower");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, float> BladeLength = TU95Reflect.Field<ConstantSpeedProp, float>("bladeLength");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, UnitPart> PropUnitPart = TU95Reflect.Field<ConstantSpeedProp, UnitPart>("unitPart");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, Transmission> PropTransmission = TU95Reflect.Field<ConstantSpeedProp, Transmission>("transmission");
        static readonly AccessTools.FieldRef<ConstantSpeedProp, List<ConstantSpeedProp.PropBlade>> Blades =
            TU95Reflect.Field<ConstantSpeedProp, List<ConstantSpeedProp.PropBlade>>("blades");
        static readonly AccessTools.FieldRef<Transmission, float> ThrottlePosition = TU95Reflect.Field<Transmission, float>("throttlePosition");
        static readonly AccessTools.FieldRef<Transmission, float> ThrottleSmoothingVel = TU95Reflect.Field<Transmission, float>("throttleSmoothingVel");
        /// <summary>Aircraft.spawnedInPosition (private): set by SpawnedInPosition; read only when the controller attaches late.</summary>
        static readonly AccessTools.FieldRef<Aircraft, bool> SpawnedInPositionFlag = TU95Reflect.Field<Aircraft, bool>("spawnedInPosition");

        const float RpmToRadPerSec = 2f * Mathf.PI / 60f;

        /// <summary>One prop waiting for its preset.</summary>
        sealed class Pending
        {
            public TU95PropSpawnPreset feature;
            public int index;                 // engine index 0..3 (TU95Names.EnginePropKeys)
            public int discs = 1;             // ConstantSpeedProps on this engine's Transmission (route B: 2)
            public UnitPart part;
            public int framesLeft;
        }

        /// <summary>Props of every aircraft that still wait for their preset (the prefix's fast path reads only Count).</summary>
        static readonly Dictionary<ConstantSpeedProp, Pending> pending = new Dictionary<ConstantSpeedProp, Pending>();
        internal static int PendingCount => pending.Count;

        bool subscribed, evaluated, evaluateLate;
        int expected, applied, resolved;
        readonly float[] appliedPitch = new float[4];
        readonly float[] appliedVax = new float[4];
        float appliedThrottle, spawnRadarAlt;

        public TU95PropSpawnPreset(TU95AircraftController owner) : base(owner, "PropSpawnPreset")
        {
            var a = owner.Aircraft;
            if (a == null) return;
            a.onSpawnedInPosition += HandleSpawnedInPosition;
            subscribed = true;
            // attached after SpawnedInPosition already ran (not the native OnStartClient order): evaluate on the first FixedUpdate
            if (SpawnedInPositionFlag != null && SpawnedInPositionFlag(a)) evaluateLate = true;
        }

        /// <summary>The preset acts only on the simulating peer of a networked aircraft (forces and governor state live there).</summary>
        public override bool Enabled => TU95Plugin.On(TU95Plugin.PropSpawnPreset) && (owner.Mode == TU95SimMode.Local || (owner.Aircraft != null && owner.Aircraft.networked && owner.Aircraft.LocalSim));   // 0.35: an AI aircraft is placed in simple physics

        /// <summary>True once the air-spawn test passed and props were queued for this aircraft.</summary>
        public bool AirSpawn { get; private set; }
        /// <summary>Discs that received the preset on this aircraft (0..EngineCount x DiscsPerEngine).</summary>
        public int AppliedCount => applied;

        void HandleSpawnedInPosition()
        {
            try { Evaluate("onSpawnedInPosition"); }
            catch (Exception e) { Fail(e); }
        }

        protected override void FixedStep(float dt)
        {
            if (!evaluateLate) return;
            evaluateLate = false;
            Evaluate("late attach");
        }

        void Evaluate(string source)
        {
            if (evaluated || Failed) return;
            evaluated = true;
            evaluateLate = false;
            var a = Aircraft;
            if (a == null || !Enabled || !a.LocalSim || a.definition == null) return;
            // native hot-start test (Aircraft.OnStartClient, ConstantSpeedProp_OnInitialize, TurbineEngine_OnInitialize)
            if (!(a.radarAlt > a.definition.spawnOffset.y + 1f)) return;
            if (RpmLimit == null || AngularVelocity == null || TargetAoa == null || BladeMinPitch == null || BladeMaxPitch == null)
            {
                TU95Log.WarnOnce("spawnpreset:members", "air-spawn prop preset unavailable (ConstantSpeedProp members not accessible); props start natively.");
                return;
            }
            AirSpawn = true;
            spawnRadarAlt = a.radarAlt;
            var parts = owner.Parts;
            for (int i = 0; i < TU95Names.EngineCount; i++)
            {
                var discs = parts.FindComponents<ConstantSpeedProp>(TU95Names.EnginePropKeys[i]);
                for (int k = 0; k < discs.Length; k++)
                {
                    var prop = discs[k];
                    if (prop == null) continue;
                    var part = PropUnitPart != null ? PropUnitPart(prop) : null;
                    if (part == null) part = parts.Find(TU95Names.EnginePropKeys[i]);
                    if (!prop.IsOperable() || (part != null && part.IsDetached())) continue;
                    pending[prop] = new Pending { feature = this, index = i, discs = discs.Length, part = part, framesLeft = Mathf.Max(1, TU95Config.SpawnPreset.ApplyFrames) };
                    expected++;
                }
            }
            TU95Log.Verbose($"{owner.DisplayName}: air spawn ({source}, radarAlt {spawnRadarAlt:F0} m): {expected} prop discs queued for the governed preset.");
        }

        /// <summary>Called by the AutoPropPitch prefix for a prop that is pending. Returns normally when the prop is not pending.</summary>
        internal static void TryApply(ConstantSpeedProp prop)
        {
            if (prop == null || !pending.TryGetValue(prop, out var p)) return;
            var f = p.feature;
            bool done;
            try { done = !f.Apply(prop, p) || --p.framesLeft <= 0; }
            catch (Exception e)
            {
                pending.Remove(prop);
                f.Fail(e);
                return;
            }
            if (!done) return;
            pending.Remove(prop);
            f.OnResolved();
        }

        /// <summary>A queued prop got all its preset frames or was skipped; one summary line once every queued prop is resolved.</summary>
        void OnResolved()
        {
            if (++resolved == expected) LogSummary();
        }

        /// <summary>Write the governed state into one prop. False when the prop must be skipped (removed from the queue).</summary>
        bool Apply(ConstantSpeedProp prop, Pending p)
        {
            var a = Aircraft;
            if (Failed || a == null || !Enabled || !a.LocalSim) return false;
            if (!prop.IsOperable() || (p.part != null && p.part.IsDetached())) return false;
            var engine = owner.Propulsion?.GetEngine(p.index);
            if (engine != null && engine.AnyFeatherActive) return false;   // the runtime is feathering it (engine stopped)

            float rpmLimit = RpmLimit(prop);
            if (!(rpmLimit > 0f)) return false;
            float rpm = TU95Config.SpawnPreset.RpmRatio * rpmLimit;
            float omega = rpm * RpmToRadPerSec;

            // V_ax: the native hubAirVelocity (unitPart.rb.velocity - wind; zero without LevelInfo) along the prop axis
            Vector3 air = Vector3.zero;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            var rb = p.part != null && p.part.rb != null ? p.part.rb : a.rb;
            if (level != null && rb != null) air = rb.linearVelocity - level.GetWind(prop.transform.GlobalPosition());
            float vAx = Vector3.Dot(prop.transform.forward, air);

            float length = MeanBladeLength(prop);
            float phiDeg = Mathf.Atan2(vAx, TU95Config.SpawnPreset.BladeSectionRadiusFraction * length * omega) * Mathf.Rad2Deg;
            float throttle = a.GetInputs().throttle;
            float aoa = Mathf.Max(throttle * TargetAoa(prop), TU95Config.SpawnPreset.AoaMinDeg);
            float pitch = Mathf.Clamp(phiDeg + aoa, BladeMinPitch(prop), BladeMaxPitch(prop));

            prop.RPM = rpm;
            AngularVelocity(prop) = omega;
            if (RpmRatioField != null) RpmRatioField(prop) = TU95Config.SpawnPreset.RpmRatio;
            prop.PropPitch = pitch;

            var transmission = PropTransmission != null ? PropTransmission(prop) : null;
            if (transmission != null && ThrottlePosition != null)
            {
                float max = transmission.GetMaxPower();
                float nominal = NominalPower != null ? NominalPower(prop) : max;
                // route B: the discs share one Transmission, each requesting its own nominal power (equal halves)
                ThrottlePosition(transmission) = max > 0f ? Mathf.Clamp01(throttle * nominal * Mathf.Max(1, p.discs) / max) : Mathf.Clamp01(throttle);
                if (ThrottleSmoothingVel != null) ThrottleSmoothingVel(transmission) = 0f;
            }

            if (p.index >= 0 && p.index < appliedPitch.Length) { appliedPitch[p.index] = pitch; appliedVax[p.index] = vAx; }
            appliedThrottle = throttle;
            if (p.framesLeft == Mathf.Max(1, TU95Config.SpawnPreset.ApplyFrames)) applied++;   // first preset frame of this prop
            return true;
        }

        void LogSummary()
        {
            TU95Log.Info($"air-spawn prop preset on {owner.DisplayName}: {applied}/{expected} discs, radarAlt {spawnRadarAlt:F0} m, " +
                $"throttle {appliedThrottle:F2}, rpm {TU95Config.SpawnPreset.RpmRatio:F2} x rpmLimit, " +
                $"V_ax {appliedVax[0]:F1}/{appliedVax[1]:F1}/{appliedVax[2]:F1}/{appliedVax[3]:F1} m/s, " +
                $"pitch {appliedPitch[0]:F1}/{appliedPitch[1]:F1}/{appliedPitch[2]:F1}/{appliedPitch[3]:F1} deg (engines 1-4).");
        }

        /// <summary>Mean current blade length (PropBlade.GetCurrentLength, shortened by blade damage); the serialized bladeLength
        /// if the blade list is unreadable; the design bladeLength (TU95Config.SpawnPreset.PropDiscRadius, 2.0 m) as the last fallback.</summary>
        static float MeanBladeLength(ConstantSpeedProp prop)
        {
            var blades = Blades != null ? Blades(prop) : null;
            if (blades != null && blades.Count > 0)
            {
                float sum = 0f; int n = 0;
                for (int i = 0; i < blades.Count; i++)
                {
                    var b = blades[i];
                    if (b == null) continue;
                    float l = b.GetCurrentLength();
                    if (l > 0f) { sum += l; n++; }
                }
                if (n > 0) return sum / n;
            }
            float serialized = BladeLength != null ? BladeLength(prop) : 0f;
            return serialized > 0f ? serialized : TU95Config.SpawnPreset.PropDiscRadius;
        }

        void ClearPending()
        {
            if (pending.Count == 0) return;
            var remove = new List<ConstantSpeedProp>();
            foreach (var kv in pending) if (kv.Value.feature == this || kv.Key == null) remove.Add(kv.Key);
            for (int i = 0; i < remove.Count; i++) pending.Remove(remove[i]);
        }

        void Unsubscribe()
        {
            if (!subscribed) return;
            subscribed = false;
            var a = owner.Aircraft;
            if (!ReferenceEquals(a, null)) a.onSpawnedInPosition -= HandleSpawnedInPosition;   // managed event: safe on a destroyed shell
        }

        /// <summary>One-shot writes: nothing to hand back; drop this aircraft's queue (switch off, failure, plugin unload).</summary>
        protected override void RestoreNative()
        {
            ClearPending();
            Unsubscribe();
        }

        /// <summary>Aircraft destroyed: release the static queue entries and the event subscription.</summary>
        protected override void ReleaseOnTeardown()
        {
            ClearPending();
            Unsubscribe();
        }
    }

    /// <summary>ConstantSpeedProp.AutoPropPitch (private void, called from FixedUpdate after propPitch = PropPitch): the air-spawn
    /// preset is written here so the native blade.SetPitch of the same FixedUpdate follows it (TU95PropSpawnPreset).</summary>
    [HarmonyPatch(typeof(ConstantSpeedProp), "AutoPropPitch")]
    static class TU95Patch_PropAutoPitch
    {
        // Always applied: the PropSpawnPreset switch is read when an aircraft is queued and again when the preset is written.
        static bool Prepare() => true;

        static void Prefix(ConstantSpeedProp __instance)
        {
            if (TU95PropSpawnPreset.PendingCount == 0) return;   // every other prop, every other frame: one Count read
            try { TU95PropSpawnPreset.TryApply(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("spawnpreset:prefix", "air-spawn prop preset prefix failed; the prop stays native: " + e); }
        }
    }
}
