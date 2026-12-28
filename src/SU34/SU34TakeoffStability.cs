// SU34TakeoffStability (Su-34 0.1.5): Player-flown takeoff & ground-roll anti-flip stability guard.
//
// Strictly gated to SU34Plugin.IsOwned(a) && a.LocalSim && !a.simplePhysics && a.Player != null
// AND active ONLY while gear is deployed AND (on wheels OR radarAlt < 14 m) AND IAS < 130 m/s.
// Once gear retracts or the aircraft climbs above 14 m AGL / 130 m/s, 100% native FBW combat flight runs untouched.
//
// Addresses all 3 verified player takeoff flip modes:
//   1. Pitch backflip / tailstrike on full-stick pull: prevents FlyByWire pitchAdjuster runway windup below safe rotation speed
//      and enforces an instant post-FBW pitch/AoA envelope overriding FlyByWire's slow 2.0/s unwind slew rate.
//   2. High-speed nose-wheel steering rollover flip: smoothly attenuates yaw authority above 22 m/s on wheels.
//   3. Liftoff wingtip / roll-over flip: damps excessive roll rate and resists banking past +-8 deg on the runway / below 6 m AGL.
//
// Zero part-name literals (S2 / D1 clean): gears are classified via LandingGear.braked / LandingGear.steering.
using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SU34Runtime
{
    public sealed class SU34TakeoffStability : SU34Feature
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        static readonly AccessTools.FieldRef<LandingGear, bool> GearBrakedField = SU34Reflect.Field<LandingGear, bool>("braked");
        static readonly AccessTools.FieldRef<LandingGear, bool> GearSteeringField = SU34Reflect.Field<LandingGear, bool>("steering");
        static readonly AccessTools.FieldRef<ControlsFilter, ControlsFilter.FlyByWire> FbwField =
            SU34Reflect.Field<ControlsFilter, ControlsFilter.FlyByWire>("flyByWire");
        static readonly AccessTools.FieldRef<ControlsFilter.FlyByWire, float> PitchAdjField =
            SU34Reflect.Field<ControlsFilter.FlyByWire, float>("pitchAdjuster");

        // ---- per-aircraft diagnostics ----
        public long PrePitchGuardSteps { get; private set; }
        public long PostPitchGuardSteps { get; private set; }
        public long YawAttenSteps { get; private set; }
        public long RollGuardSteps { get; private set; }

        readonly List<LandingGear> gears = new List<LandingGear>(3);
        bool gearsScanned;
        bool activeLogged;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = SU34Plugin.BindSwitch("Features", "TakeoffStability", true,
                "Su-34 player takeoff anti-flip stability guard (0.1.5): prevents full-stick takeoff backflips/tailstrikes, " +
                "high-speed nose-wheel rollover flips, and immediate-liftoff roll flips while gear is deployed below 14 m AGL. " +
                "Completely inactive once airborne above 14 m AGL or gear retracted.");
        }

        public SU34TakeoffStability(SU34AircraftController owner) : base(owner, "TakeoffStability")
        {
            EnsureInitialized();
        }

        public override bool Enabled => false;

        bool ActiveForPlayer(Aircraft a) =>
            !Failed && a != null && a.LocalSim && !a.simplePhysics && a.Player != null
            && owner.Mode == SU34SimMode.Local && SU34Plugin.On(Switch);

        void EnsureGears(Aircraft a)
        {
            if (gearsScanned) return;
            gearsScanned = true;
            gears.Clear();
            var seen = new HashSet<LandingGear>();
            CollectGears(a.gameObject, seen);
            if (a.partLookup != null)
            {
                for (int i = 0; i < a.partLookup.Count; i++)
                {
                    var p = a.partLookup[i];
                    if (p != null && p.parentUnit == a) CollectGears(p.gameObject, seen);
                }
            }
        }

        void CollectGears(GameObject go, HashSet<LandingGear> seen)
        {
            if (go == null) return;
            var arr = go.GetComponentsInChildren<LandingGear>(true);
            for (int i = 0; i < arr.Length; i++)
            {
                var g = arr[i];
                if (g == null || !seen.Add(g)) continue;
                bool braked = GearBrakedField != null && GearBrakedField(g);
                bool steering = GearSteeringField != null && GearSteeringField(g);
                if (braked || steering) gears.Add(g);
            }
        }

        bool AnyWheelOnGround(Aircraft a)
        {
            EnsureGears(a);
            float thr = SU34Config.TakeoffStability.WheelContactThreshold;
            for (int i = 0; i < gears.Count; i++)
            {
                var g = gears[i];
                if (g != null && g.enabled && g.WeightOnWheel(thr)) return true;
            }
            return false;
        }

        static void ReadAero(Aircraft a, Rigidbody rb, out float ias, out float aoaDeg)
        {
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 wind = level != null ? level.GetWind(a.transform.GlobalPosition()) : Vector3.zero;
            Vector3 airVel = rb.velocity - wind;
            ias = airVel.magnitude;
            if (ias > 5f)
            {
                Vector3 localVel = a.transform.InverseTransformDirection(airVel);
                aoaDeg = Mathf.Atan2(-localVel.y, Mathf.Max(localVel.z, 1f)) * Mathf.Rad2Deg;
            }
            else
            {
                aoaDeg = 0f;
            }
        }

        internal void OnPreFilterInputs()
        {
            var a = Aircraft;
            if (!ActiveForPlayer(a)) return;
            try { PreStep(a); }
            catch (Exception e) { Fail(e); }
        }

        void PreStep(Aircraft a)
        {
            var rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) return;

            bool gearDeployed = a.gearState != LandingGear.GearState.LockedRetracted;
            bool onGround = gearDeployed && AnyWheelOnGround(a);
            float radarAlt = a.radarAlt;
            ReadAero(a, rb, out float ias, out float aoaDeg);

            if (!SU34TakeoffStabilityLogic.Active(gearDeployed, onGround, radarAlt, ias,
                    SU34Config.TakeoffStability.MaxRadarAltM, SU34Config.TakeoffStability.MaxAirspeedMs))
                return;

            // 1) High-speed ground-roll yaw steering attenuation
            float yBefore = inputs.yaw;
            float yAfter = SU34TakeoffStabilityLogic.GroundYaw(yBefore, onGround, ias,
                SU34Config.TakeoffStability.YawFadeStartMs, SU34Config.TakeoffStability.YawFadeEndMs, SU34Config.TakeoffStability.YawMinScale);
            if (yAfter != yBefore)
            {
                inputs.yaw = yAfter;
                YawAttenSteps++;
            }

            // 2) Pre-FBW takeoff pitch windup & tailstrike/AoA envelope
            var tf = a.transform;
            float pitchDeg = SU34AiFlightLogic.PitchDeg(tf.forward.y);
            float qDeg = SU34AiFlightLogic.PitchRateDeg(tf.InverseTransformDirection(rb.angularVelocity).x);
            float vRot = SU34TakeoffStabilityLogic.SafeRotSpeed(a.GetMass(),
                SU34Config.TakeoffStability.RefMassKg, SU34Config.TakeoffStability.RefRotSpeedMs,
                SU34Config.TakeoffStability.MinRotSpeedMs, SU34Config.TakeoffStability.MaxRotSpeedMs);

            float pBefore = inputs.pitch;
            float pAfter = SU34TakeoffStabilityLogic.PrePitch(pBefore, onGround, radarAlt, ias, inputs.throttle, vRot,
                pitchDeg, qDeg, aoaDeg, SU34Config.TakeoffStability.GroundAltM, SU34Config.TakeoffStability.MaxRadarAltM,
                SU34Config.TakeoffStability.GroundPrePitchCapDeg, SU34Config.TakeoffStability.LiftoffPreAoACapDeg,
                SU34Config.TakeoffStability.ClimbAoACapGainDeg, SU34Config.TakeoffStability.PreRotRampBandMs,
                SU34Config.TakeoffStability.PreRotMaxPull, SU34Config.TakeoffStability.TakeoffThrottleThreshold);
            if (pAfter != pBefore)
            {
                inputs.pitch = pAfter;
                PrePitchGuardSteps++;
                if (!activeLogged)
                {
                    activeLogged = true;
                    SU34Log.Info("Takeoff stability guard active on " + owner.DisplayName +
                        " (vRot " + vRot.ToString("0.#", CultureInfo.InvariantCulture) + " m/s).");
                }
            }
        }

        internal void OnPostFilterInputs()
        {
            var a = Aircraft;
            if (!ActiveForPlayer(a)) return;
            try { PostStep(a); }
            catch (Exception e) { Fail(e); }
        }

        void PostStep(Aircraft a)
        {
            var rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) return;

            bool gearDeployed = a.gearState != LandingGear.GearState.LockedRetracted;
            bool onGround = gearDeployed && AnyWheelOnGround(a);
            float radarAlt = a.radarAlt;
            ReadAero(a, rb, out float ias, out float aoaDeg);

            if (!SU34TakeoffStabilityLogic.Active(gearDeployed, onGround, radarAlt, ias,
                    SU34Config.TakeoffStability.MaxRadarAltM, SU34Config.TakeoffStability.MaxAirspeedMs))
                return;

            var tf = a.transform;
            Vector3 locAng = tf.InverseTransformDirection(rb.angularVelocity);
            float pitchDeg = SU34AiFlightLogic.PitchDeg(tf.forward.y);
            float qDeg = SU34AiFlightLogic.PitchRateDeg(locAng.x);

            // 1) Instant post-FBW stabilator anti-backflip clamp + smooth FBW pitchAdjuster sync
            float pBefore = inputs.pitch;
            float pAfter = SU34TakeoffStabilityLogic.PostPitch(pBefore, onGround, radarAlt, pitchDeg, qDeg, aoaDeg,
                SU34Config.TakeoffStability.GroundAltM, SU34Config.TakeoffStability.MaxRadarAltM,
                SU34Config.TakeoffStability.GroundPostPitchCapDeg, SU34Config.TakeoffStability.LiftoffPostAoACapDeg,
                SU34Config.TakeoffStability.ClimbAoACapGainDeg);
            if (pAfter != pBefore)
            {
                inputs.pitch = pAfter;
                PostPitchGuardSteps++;
                if (pAfter > pBefore && FbwField != null && PitchAdjField != null)
                {
                    var cf = a.GetControlsFilter();
                    var fbw = cf != null ? FbwField(cf) : null;
                    if (fbw != null)
                        PitchAdjField(fbw) = SU34TakeoffStabilityLogic.SyncAdjuster(PitchAdjField(fbw), pAfter, Time.fixedDeltaTime);
                }
            }

            // 2) Runway & immediate-liftoff roll-flip damping
            if (onGround || radarAlt < SU34Config.TakeoffStability.RollAltEndM)
            {
                float bankDeg = SU34AiFlightLogic.BankDeg(tf.right.y, tf.up.y);
                float rollRateDeg = SU34AiFlightLogic.RollRateDeg(locAng.z);
                float rBefore = inputs.roll;
                float rAfter = SU34TakeoffStabilityLogic.PostRoll(rBefore, onGround, radarAlt, bankDeg, rollRateDeg,
                    SU34Config.TakeoffStability.RollAltStartM, SU34Config.TakeoffStability.RollAltEndM,
                    SU34Config.TakeoffStability.RollBankSoftDeg, SU34Config.TakeoffStability.RollBankGain,
                    SU34Config.TakeoffStability.RollRateDamp);
                if (rAfter != rBefore)
                {
                    inputs.roll = rAfter;
                    RollGuardSteps++;
                }
            }
        }

        protected internal override void OnModeChanged(SU34SimMode previous, SU34SimMode current)
        {
            if (current == SU34SimMode.Local) gearsScanned = false;
        }

        protected override void RestoreNative() { }
    }
}
