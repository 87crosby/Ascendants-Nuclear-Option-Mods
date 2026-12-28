// HC77AiFlightGuard (0.3.8): HC-77-only AI flight stability, 5-point terrain avoidance, non-inverting bank law,
// coordinated yaw, and heavy-jet landing assist.
//
// Strictly gated on HC77Plugin.IsOwned(aircraft) && aircraft.LocalSim && aircraft.Player == null && HC77Plugin.On(Switch):
//   * Player-flown HC-77 aircraft are never touched (manual flight and ControlsFilter stay 100 % native).
//   * Every other stock or modded aircraft takes the exact native path.
//   * Any exception logs once and falls back to native autopilot / landing behaviour.
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    /// <summary>Per-aircraft state and diagnostics for the HC-77 AI flight guard (attached by HC77AircraftController.B2).</summary>
    public sealed class HC77AiFlightGuard : HC77Feature
    {
        public static ConfigEntry<bool> Switch;
        static bool switchBound;

        static readonly FieldInfo ExclusionZoneField = HC77Reflect.FieldInfo(typeof(Autopilot), "exclusionZoneChecker");
        static readonly FieldInfo LandingRunwayField = HC77Reflect.FieldInfo(typeof(AIPilotLandingState), "runwayUsage");
        static readonly FieldInfo LandingModeField = HC77Reflect.FieldInfo(typeof(AIPilotLandingState), "landingMode");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> LandingSpeedField = HC77Reflect.Field<AIPilotLandingState, float>("adjustedLandingSpeed");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> TouchdownTimeField = HC77Reflect.Field<AIPilotLandingState, float>("touchdownTime");
        static readonly MethodInfo SwitchModeMethod = AccessTools.Method(typeof(AIPilotLandingState), "SwitchMode");
        static readonly object[] TouchedDownArgs = BuildTouchedDownArgs();

        const int ModeTouchedDown = 4; // AIPilotLandingState.LandingMode.Touched_Down (AIPilotLandingState.cs:14)
        const float TerrainSampleInterval = 0.20f;
        static readonly float[] SampleDistances = { 0f, 350f, 800f, 1500f, 2400f };

        static object[] BuildTouchedDownArgs()
        {
            if (LandingModeField == null || !LandingModeField.FieldType.IsEnum) return null;
            return new object[] { Enum.ToObject(LandingModeField.FieldType, ModeTouchedDown) };
        }

        internal static void EnsureSwitch()
        {
            if (switchBound) return;
            switchBound = true;
            Switch = HC77Plugin.BindSwitch("AI", "AiFlightGuard", true,
                "HC-77 AI only (0.3.8): non-inverting heavy-jet autopilot (<= 35 deg bank), 5-point CFIT terrain pull-up, coordinated yaw, early gear, landing speed law, and flared bogie touchdown transition. Player aircraft are never touched. Off = native autopilot.");
        }

        public static long TotalAutoAimSteps { get; private set; }
        public static long TotalPullupSteps { get; private set; }
        public static long TotalEarlyGearCalls { get; private set; }
        public static long TotalTouchdownSwitches { get; private set; }

        public bool LastTerrainPullup { get; private set; }
        public HC77AiPhase LastPhase { get; private set; }
        public float LastMaxBankDeg { get; private set; }
        public float LastDesiredGammaDeg { get; private set; }
        public long AutoAimSteps { get; private set; }
        public long PullupSteps { get; private set; }

        float lastTerrainSampleTime = -999f;
        float cachedNearGroundY;
        float cachedMaxGroundY;
        bool terrainSampled;
        bool loggedActive;
        float nextMassTime = -999f;
        float cachedMassKg;
        readonly HashSet<int> massBodies = new HashSet<int>();

        public HC77AiFlightGuard(HC77AircraftController owner) : base(owner, "AiFlightGuard")
        {
            EnsureSwitch();
        }

        public override bool Enabled => owner.Mode == HC77SimMode.Local && owner.IsAI && HC77Plugin.On(Switch);

        internal static bool IsOwnedAi(Aircraft aircraft)
        {
            return aircraft != null && HC77Plugin.IsOwned(aircraft) && aircraft.LocalSim &&
                   aircraft.Player == null && !aircraft.disabled && aircraft.rb != null && HC77Plugin.On(Switch);
        }

        /// <summary>True when the AI flight guard owns AutoAim for <paramref name="aircraft"/> (used to skip native x10 altitude-hold
        /// pre-inflation and duplicate yaw damping).</summary>
        internal static bool IsActiveFor(Aircraft aircraft)
        {
            if (!IsOwnedAi(aircraft)) return false;
            var ctrl = HC77AircraftController.Get(aircraft);
            return ctrl != null && ctrl.AiFlight != null && !ctrl.AiFlight.Failed && ctrl.AiFlight.Enabled;
        }

        internal static HC77AiPhase ClassifyPhase(Aircraft aircraft)
        {
            var pilots = aircraft.pilots;
            if (pilots == null || pilots.Length == 0 || pilots[0] == null) return HC77AiPhase.Combat;
            var state = pilots[0].currentState;
            if (state is AIPilotTaxiState) return HC77AiPhase.Taxi;
            if (state is AIPilotTakeoffState) return HC77AiPhase.Takeoff;
            if (state is HC77TransportState) return HC77AiPhase.Transport;
            if (state is HC77PalletStrikeState) return HC77AiPhase.PalletStrike;
            if (state is AIPilotLandingState)
            {
                string label = state.stateDisplayName;
                if (label == "Stabilized Approach" || label == "Vertical Touchdown") return HC77AiPhase.Final;
                if (label == "Touched Down") return HC77AiPhase.Touchdown;
                if (label == "Aborting Landing") return HC77AiPhase.Abort;
                return HC77AiPhase.Approach;
            }
            return HC77AiPhase.Combat;
        }

        float SampleMassKg(Aircraft a)
        {
            float now = Time.timeSinceLevelLoad;
            if (now >= nextMassTime)
            {
                nextMassTime = now + 1f;
                cachedMassKg = HC77AI.MassKg(a, massBodies);
            }
            return cachedMassKg;
        }

        void RefreshTerrainSamples(Aircraft a, Vector3 sampleDirHoriz)
        {
            float now = Time.timeSinceLevelLoad;
            if (terrainSampled && now - lastTerrainSampleTime < TerrainSampleInterval) return;
            lastTerrainSampleTime = now;

            Vector3 pos = a.transform.position;
            float seaY = Datum.LocalSeaY;
            int mask = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ExclusionZonesMask;
            float nearMax = 0f;
            float farMax = 0f;

            for (int i = 0; i < SampleDistances.Length; i++)
            {
                float d = SampleDistances[i];
                Vector3 p = d > 0f ? pos + sampleDirHoriz * d : pos;
                float gY = 0f;
                if (Physics.Linecast(p + Vector3.up * 4500f, p - Vector3.up * 4500f, out var hit, mask, QueryTriggerInteraction.Ignore))
                {
                    float asl = hit.point.y - seaY;
                    if (asl > gY) gY = asl;
                }
                if (gY > farMax) farMax = gY;
                if (d <= 900f && gY > nearMax) nearMax = gY;
            }

            cachedNearGroundY = nearMax;
            cachedMaxGroundY = farMax;
            terrainSampled = true;
        }

        internal bool RunAutoAim(
            AutopilotPlane ap,
            GlobalPosition destination,
            bool aimVelocity,
            bool ignoreCollisions,
            bool runwayAlign,
            float bankAllowed,
            bool followTerrain,
            float altitudeHold)
        {
            if (Failed || !Enabled) return false;
            var a = Aircraft;
            if (!IsOwnedAi(a)) return false;

            var inputs = a.GetInputs();
            if (inputs == null) return false;
            var rb = a.rb;
            var tf = a.transform;

            // Keep exclusion-zone avoidance identical to native AutopilotPlane.AutoAim.
            if (ExclusionZoneField != null && ExclusionZoneField.GetValue(ap) is Autopilot.ExclusionZoneChecker ezc && ezc.TryGetWarning(out var avoid))
            {
                destination = a.GlobalPosition() + avoid.normalized * 10000f;
                inputs.throttle = 1f;
            }

            HC77AiPhase phase = ClassifyPhase(a);
            GlobalPosition posG = a.GlobalPosition();
            float currentAltY = posG.y;
            float radarAlt = a.radarAlt;

            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 wind = level != null ? level.GetWind(posG) : Vector3.zero;
            Vector3 airVel = rb.velocity - wind;
            float airspeed = airVel.magnitude;
            float verticalSpeed = rb.velocity.y;

            Vector3 localVel = tf.InverseTransformDirection(airVel);
            float aoaDeg = (float)Math.Atan2(-localVel.y, Math.Max(1.0f, localVel.z)) * HC77AiFlightGuardLogic.Rad2Deg;
            float betaDeg = (float)Math.Atan2(localVel.x, Math.Max(1.0f, localVel.z)) * HC77AiFlightGuardLogic.Rad2Deg;

            Vector3 localW = tf.InverseTransformDirection(rb.angularVelocity) * HC77AiFlightGuardLogic.Rad2Deg;
            float rollRateDegS = -localW.z;   // + = rolling right
            float pitchRateDegS = -localW.x;  // + = pitching nose up
            float yawRateDegS = localW.y;     // + = yawing nose right

            float bankDeg = (float)Math.Atan2(-tf.right.y, tf.up.y) * HC77AiFlightGuardLogic.Rad2Deg;
            float pitchDeg = (float)Math.Asin(HC77AiFlightGuardLogic.Clamp(tf.forward.y, -1f, 1f)) * HC77AiFlightGuardLogic.Rad2Deg;
            float gammaDeg = airspeed > 10f
                ? (float)Math.Asin(HC77AiFlightGuardLogic.Clamp(rb.velocity.y / Math.Max(rb.velocity.magnitude, 1f), -1f, 1f)) * HC77AiFlightGuardLogic.Rad2Deg
                : pitchDeg;

            if (!HC77AiFlightGuardLogic.Finite(currentAltY) || !HC77AiFlightGuardLogic.Finite(radarAlt) ||
                !HC77AiFlightGuardLogic.Finite(airspeed) || !HC77AiFlightGuardLogic.Finite(bankDeg) ||
                !HC77AiFlightGuardLogic.Finite(pitchDeg) || !HC77AiFlightGuardLogic.Finite(gammaDeg))
                return false;

            float massKg = SampleMassKg(a);

            Vector3 destDelta = destination - posG;
            Vector3 destHoriz = new Vector3(destDelta.x, 0f, destDelta.z);
            float destHorizDist = destHoriz.magnitude;

            Vector3 refVec = (aimVelocity && radarAlt > 0.5f && rb.velocity.sqrMagnitude > 100f) ? rb.velocity : tf.forward;
            Vector3 refHoriz = new Vector3(refVec.x, 0f, refVec.z);
            if (refHoriz.sqrMagnitude < 1e-4f) refHoriz = new Vector3(tf.forward.x, 0f, tf.forward.z);
            refHoriz.Normalize();

            Vector3 destHorizDir = destHorizDist > 0.5f ? destHoriz / destHorizDist : refHoriz;
            float hdgErrDeg = Vector3.SignedAngle(refHoriz, destHorizDir, Vector3.up);

            float terrainUrgency = 0f;
            var tw = ap.GetTerrainWarningSystem();
            if (tw != null && phase != HC77AiPhase.Taxi && phase != HC77AiPhase.Touchdown)
            {
                tw.CheckTerrain(a, altitudeHold);          // 0.35: as AutopilotPlane.AutoAim calls it
                terrainUrgency = tw.Urgency;
            }
            if (phase != HC77AiPhase.Taxi && phase != HC77AiPhase.Touchdown)
            {
                Vector3 sampleDir = Vector3.RotateTowards(refHoriz, destHorizDir, 0.35f, 0f).normalized;
                RefreshTerrainSamples(a, sampleDir);
            }

            bool pullup = HC77AiFlightGuardLogic.NeedsTerrainPullup(
                phase, ignoreCollisions, currentAltY, radarAlt, verticalSpeed,
                terrainSampled ? cachedNearGroundY : float.NaN, terrainUrgency);

            float maxBank = HC77AiFlightGuardLogic.MaxBankDeg(phase, radarAlt, airspeed, bankAllowed, pullup);
            float gammaCmd = HC77AiFlightGuardLogic.ComputeDesiredGammaDeg(
                phase, currentAltY, radarAlt, airspeed, verticalSpeed,
                destination.y, destHorizDist, followTerrain, altitudeHold,
                terrainSampled ? cachedMaxGroundY : 0f,
                terrainSampled ? cachedNearGroundY : float.NaN,
                pullup);

            inputs.roll = HC77AiFlightGuardLogic.ComputeRollPreFilter(hdgErrDeg, bankDeg, rollRateDegS, maxBank);
            inputs.pitch = HC77AiFlightGuardLogic.ComputePitchPreFilter(
                phase, gammaCmd, gammaDeg, pitchDeg, pitchRateDegS, bankDeg, aoaDeg, airspeed, radarAlt, massKg, pullup);
            inputs.yaw = HC77AiFlightGuardLogic.ComputeYawPreFilter(
                phase, hdgErrDeg, betaDeg, yawRateDegS, radarAlt, runwayAlign);

            if (phase == HC77AiPhase.Combat || phase == HC77AiPhase.Abort ||
                phase == HC77AiPhase.Transport || phase == HC77AiPhase.PalletStrike)
            {
                inputs.throttle = HC77AiFlightGuardLogic.AdjustThrottle(
                    phase, inputs.throttle, airspeed, radarAlt, massKg, 80f, 0f, 30f, pullup);
            }

            // Run native FBW / ControlsFilter so control-surface filtering and telemetry hooks run normally.
            a.FilterInputs();

            // Post-filter wings-level roll hold during takeoff roll / low climb-out and landing rollout.
            if (phase == HC77AiPhase.Takeoff || phase == HC77AiPhase.Touchdown)
            {
                inputs.roll = HC77AiFlightGuardLogic.ComputeWingsLevelPostFilter(
                    inputs.roll, bankDeg, rollRateDegS, radarAlt, airspeed, phase == HC77AiPhase.Touchdown);
            }

            LastPhase = phase;
            LastTerrainPullup = pullup;
            LastMaxBankDeg = maxBank;
            LastDesiredGammaDeg = gammaCmd;
            AutoAimSteps++;
            TotalAutoAimSteps++;
            if (pullup) { PullupSteps++; TotalPullupSteps++; }
            if (!loggedActive)
            {
                loggedActive = true;
                HC77Log.Info($"{owner.DisplayName}: AI flight guard active (phase {phase}, radarAlt {radarAlt:F1} m, speed {airspeed:F1} m/s).");
            }
            return true;
        }

        internal void OnLandingFixedUpdate(AIPilotLandingState state)
        {
            if (Failed || !Enabled) return;
            var a = Aircraft;
            if (!IsOwnedAi(a)) return;

            var phase = ClassifyPhase(a);
            if (phase != HC77AiPhase.Approach && phase != HC77AiPhase.Final && phase != HC77AiPhase.Touchdown) return;

            var inputs = a.GetInputs();
            if (inputs == null) return;

            var level = NetworkSceneSingleton<LevelInfo>.i;
            float airspeed = (a.rb.velocity - (level != null ? level.GetWind(a.GlobalPosition()) : Vector3.zero)).magnitude;
            float vLand = LandingSpeedField != null ? LandingSpeedField(state) : 80f;

            // Flared main-bogie touchdown transition: native checks radarAlt < 0.1 m, missing HC-77's 0.3-0.8 m flared touchdown.
            if (phase == HC77AiPhase.Final &&
                HC77AiFlightGuardLogic.ShouldSwitchToTouchdown(phase, owner.SampleWeightOnWheels(), a.radarAlt, a.rb.velocity.y, airspeed, vLand) &&
                SwitchModeMethod != null && TouchedDownArgs != null)
            {
                SwitchModeMethod.Invoke(state, TouchedDownArgs);
                TotalTouchdownSwitches++;
                phase = HC77AiPhase.Touchdown;
            }

            if (phase == HC77AiPhase.Touchdown)
            {
                if (a.speed > HC77AiFlightGuardLogic.TouchdownRolloutBrakeSpeedMs)
                {
                    inputs.throttle = 0f;   // opens native Airbrake + arms ground spoilers
                    inputs.brake = 1f;
                }
                return;
            }

            if (LandingRunwayField == null) return;
            object usageObj = LandingRunwayField.GetValue(state);
            if (!(usageObj is Airbase.Runway.RunwayUsage usage) || usage.Runway == null) return;

            GlobalPosition td = usage.GetTouchdownPoint();
            float dist = FastMath.Distance(td, a.GlobalPosition());
            float tdTime = TouchdownTimeField != null ? TouchdownTimeField(state) : 30f;

            if (HC77AiFlightGuardLogic.ShouldExtendGearEarly(phase, a.gearState == LandingGear.GearState.LockedRetracted, dist, airspeed))
            {
                a.SetGear(deployed: true);
                TotalEarlyGearCalls++;
            }

            inputs.throttle = HC77AiFlightGuardLogic.AdjustThrottle(
                phase, inputs.throttle, airspeed, a.radarAlt, SampleMassKg(a), vLand, dist, tdTime, LastTerrainPullup);
        }
    }

    /// <summary>P23 (0.3.8) AutopilotPlane.AutoAim prefix: heavy-jet AI flight guard for locally simulated AI HC-77s.</summary>
    [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim), new[] { typeof(GlobalPosition), typeof(bool), typeof(bool), typeof(bool), typeof(float), typeof(float), typeof(bool), typeof(float), typeof(Vector3) })]
    static class HC77Patch_P23_AiAutoAim
    {
        static bool Prepare()
        {
            HC77AiFlightGuard.EnsureSwitch();
            return true;
        }

        static bool Prefix(
            AutopilotPlane __instance,
            GlobalPosition toDestination,          // 0.35: renamed; a wrong name makes AutoAim unpatchable for every mod
            bool aimVelocity,
            bool ignoreCollisions,
            bool runwayAlign,
            float effort,
            float bankAllowed,
            bool followTerrain,
            float altitudeHold,
            Vector3 targetVel)
        {
            try
            {
                if (__instance == null) return true;
                var a = __instance.aircraft;
                if (!HC77AiFlightGuard.IsOwnedAi(a)) return true;
                var ctrl = HC77AircraftController.Get(a);
                if (ctrl == null || ctrl.AiFlight == null) return true;
                return !ctrl.AiFlight.RunAutoAim(
                    __instance, toDestination, aimVelocity, ignoreCollisions, runwayAlign,
                    bankAllowed, followTerrain, altitudeHold);
            }
            catch (Exception e)
            {
                HC77Log.WarnOnce("p23:autoaim:" + e.GetType().Name,
                    "AI flight guard AutoAim failed; falling back to native autopilot: " + e.Message);
                return true;
            }
        }
    }

    /// <summary>P24 (0.3.8) AIPilotLandingState.FixedUpdateState postfix: early gear, approach speed law, and flared bogie touchdown.</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState), new[] { typeof(Pilot) })]
    static class HC77Patch_P24_AiLandingFixedUpdate
    {
        static bool Prepare()
        {
            HC77AiFlightGuard.EnsureSwitch();
            return true;
        }

        static void Postfix(AIPilotLandingState __instance, Pilot pilot)
        {
            try
            {
                if (__instance == null || pilot == null || pilot.currentState != __instance) return;
                var a = pilot.aircraft;
                if (!HC77AiFlightGuard.IsOwnedAi(a)) return;
                HC77AircraftController.Get(a)?.AiFlight?.OnLandingFixedUpdate(__instance);
            }
            catch (Exception e)
            {
                HC77Log.WarnOnce("p24:landing:" + e.GetType().Name,
                    "AI flight guard landing assist failed; keeping native landing controls: " + e.Message);
            }
        }
    }
}
