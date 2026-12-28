// PB264AiFlightGuard (0.6.2 -> 0.6.4): PB-264-only AI flight stability, terrain avoidance, precision landing,
// main-wheel touchdown transition, centerline rollout steering, and hangar straight-exit guard.
//
// Strictly gated on PB264Plugin.IsOwned(aircraft) && aircraft.LocalSim && aircraft.Player == null:
//   * Player-flown PB-264 aircraft are never touched (manual flight and ControlsFilter stay 100% native).
//   * Every other stock or modded aircraft takes the exact native path.
//   * Any exception logs once and falls back to native behaviour.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace PB264Runtime
{
    /// <summary>Per-aircraft state and diagnostics for the PB-264 AI flight guard (attached by PB264AircraftController).</summary>
    public sealed class PB264AiFlightGuard : PB264Feature
    {
        static readonly AccessTools.FieldRef<Autopilot, Autopilot.ExclusionZoneChecker> ExclusionZoneField =
            PB264Reflect.Field<Autopilot, Autopilot.ExclusionZoneChecker>("exclusionZoneChecker");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Airbase.Runway.RunwayUsage> LandingRunwayField =
            PB264Reflect.Field<AIPilotLandingState, Airbase.Runway.RunwayUsage>("runwayUsage");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> LandingSpeedField =
            PB264Reflect.Field<AIPilotLandingState, float>("adjustedLandingSpeed");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> TouchdownTimeField =
            PB264Reflect.Field<AIPilotLandingState, float>("touchdownTime");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> TimeOnGroundField =
            PB264Reflect.Field<AIPilotLandingState, float>("timeOnGround");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> AlignedTimeField =
            PB264Reflect.Field<AIPilotLandingState, float>("alignedTime");
        static readonly AccessTools.FieldRef<AIPilotLandingState, bool> ReachedFinalField =
            PB264Reflect.Field<AIPilotLandingState, bool>("reachedFinal");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Vector3> GlideslopeCorrectionField =
            PB264Reflect.Field<AIPilotLandingState, Vector3>("glideslopeCorrection");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Transform> RunwayExitField =
            PB264Reflect.Field<AIPilotLandingState, Transform>("runwayExitPoint");
        static readonly AccessTools.FieldRef<LandingGear, bool> GearBrakedField =
            PB264Reflect.Field<LandingGear, bool>("braked");
        static readonly AccessTools.FieldRef<LandingGear, bool> GearSteeringField =
            PB264Reflect.Field<LandingGear, bool>("steering");

        static readonly Func<AIPilotLandingState, int> LandingModeGetter = BuildLandingModeGetter();
        static readonly MethodInfo SwitchModeMethod = AccessTools.Method(typeof(AIPilotLandingState), "SwitchMode");
        static readonly object[] ModeJoiningPatternArgs = BuildModeArgs(PB264AiFlightLogic.ModeJoiningPattern);
        static readonly object[] ModeTurningToFinalArgs = BuildModeArgs(PB264AiFlightLogic.ModeTurningToFinal);
        static readonly object[] ModeTouchedDownArgs = BuildModeArgs(PB264AiFlightLogic.ModeTouchedDown);
        static readonly object[] ModeAbortingArgs = BuildModeArgs(PB264AiFlightLogic.ModeAbortingLanding);

        const float TerrainSampleInterval = 0.20f;
        const float WheelContactThreshold = 0.01f;
        static readonly float[] SampleDistances = { 0f, 250f, 600f, 1100f, 1700f };

        public static long TotalAutoAimSteps { get; private set; }
        public static long TotalPullupSteps { get; private set; }
        public static long TotalHangarExitSteps { get; private set; }
        public static long TotalEarlyGearCalls { get; private set; }
        public static long TotalTouchdownSwitches { get; private set; }
        public static long TotalApproachRecycles { get; private set; }

        public bool LastTerrainPullup { get; private set; }
        public PB264AiPhase LastPhase { get; private set; }
        public float LastMaxBankDeg { get; private set; }
        public float LastDesiredGammaDeg { get; private set; }
        public long AutoAimSteps { get; private set; }
        public long PullupSteps { get; private set; }
        public long HangarExitSteps { get; private set; }
        public long TouchdownSwitches { get; private set; }
        public long ApproachRecycles { get; private set; }

        readonly List<LandingGear> mainGears = new List<LandingGear>(2);
        readonly List<LandingGear> noseGears = new List<LandingGear>(1);
        bool gearsScanned;
        float lastTerrainSampleTime = -999f;
        float cachedNearGroundY;
        float cachedMaxGroundY;
        bool terrainSampled;
        bool loggedActive;
        bool loggedTouchdown;
        int prevLandingMode = PB264AiFlightLogic.ModeUnknown;

        public PB264AiFlightGuard(PB264AircraftController owner) : base(owner, "AiFlightGuard") { }

        public override bool Enabled => owner.Mode == PB264SimMode.Local && owner.IsAI;

        static Func<AIPilotLandingState, int> BuildLandingModeGetter()
        {
            try
            {
                FieldInfo fi = AccessTools.Field(typeof(AIPilotLandingState), "landingMode");
                if (fi == null || !fi.FieldType.IsEnum || Enum.GetUnderlyingType(fi.FieldType) != typeof(int))
                    return null;
                var dm = new DynamicMethod("GetLandingMode", typeof(int), new[] { typeof(AIPilotLandingState) }, typeof(AIPilotLandingState), true);
                var il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fi);
                il.Emit(OpCodes.Ret);
                return (Func<AIPilotLandingState, int>)dm.CreateDelegate(typeof(Func<AIPilotLandingState, int>));
            }
            catch (Exception e)
            {
                PB264Log.WarnOnce("aiflight:modegetter", "AIPilotLandingState.landingMode getter failed: " + e.Message);
                return null;
            }
        }

        static object[] BuildModeArgs(int modeValue)
        {
            try
            {
                FieldInfo fi = AccessTools.Field(typeof(AIPilotLandingState), "landingMode");
                if (fi == null || !fi.FieldType.IsEnum) return null;
                return new object[] { Enum.ToObject(fi.FieldType, modeValue) };
            }
            catch { return null; }
        }

        internal static bool IsOwnedAi(Aircraft aircraft)
        {
            return aircraft != null && PB264Plugin.IsOwned(aircraft) && aircraft.LocalSim &&
                   aircraft.Player == null && !aircraft.disabled && aircraft.rb != null;
        }

        internal static AIPilotLandingState ActiveLandingState(Aircraft aircraft)
        {
            var pilots = aircraft?.pilots;
            if (pilots == null || pilots.Length == 0 || pilots[0] == null) return null;
            return pilots[0].currentState as AIPilotLandingState;
        }

        internal static int ReadLandingMode(AIPilotLandingState state)
        {
            if (state == null) return PB264AiFlightLogic.ModeUnknown;
            if (LandingModeGetter != null) return LandingModeGetter(state);
            string label = state.stateDisplayName;
            if (label == "Joining Pattern") return PB264AiFlightLogic.ModeJoiningPattern;
            if (label == "Turning to Final") return PB264AiFlightLogic.ModeTurningToFinal;
            if (label == "Stabilized Approach") return PB264AiFlightLogic.ModeStabilizedApproach;
            if (label == "Vertical Touchdown") return PB264AiFlightLogic.ModeVerticalTouchdown;
            if (label == "Touched Down") return PB264AiFlightLogic.ModeTouchedDown;
            if (label == "Aborting Landing") return PB264AiFlightLogic.ModeAbortingLanding;
            return PB264AiFlightLogic.ModeUnknown;
        }

        internal static PB264AiPhase ClassifyPhase(Aircraft aircraft)
        {
            var pilots = aircraft.pilots;
            if (pilots == null || pilots.Length == 0 || pilots[0] == null) return PB264AiPhase.Combat;
            var state = pilots[0].currentState;
            if (state is AIPilotTaxiState) return PB264AiPhase.Taxi;
            if (state is AIPilotTakeoffState) return PB264AiPhase.Takeoff;
            if (state is AIPilotLandingState land)
            {
                switch (ReadLandingMode(land))
                {
                    case PB264AiFlightLogic.ModeJoiningPattern: return PB264AiPhase.Approach;
                    case PB264AiFlightLogic.ModeTurningToFinal: return PB264AiPhase.FinalTurn;
                    case PB264AiFlightLogic.ModeStabilizedApproach:
                    case PB264AiFlightLogic.ModeVerticalTouchdown: return PB264AiPhase.Final;
                    case PB264AiFlightLogic.ModeTouchedDown: return PB264AiPhase.Touchdown;
                    case PB264AiFlightLogic.ModeAbortingLanding: return PB264AiPhase.Abort;
                    default: return PB264AiPhase.Approach;
                }
            }
            return PB264AiPhase.Combat;
        }

        void EnsureGears(Aircraft a)
        {
            if (gearsScanned) return;
            gearsScanned = true;
            mainGears.Clear();
            noseGears.Clear();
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
            var gears = go.GetComponentsInChildren<LandingGear>(true);
            for (int i = 0; i < gears.Length; i++)
            {
                var g = gears[i];
                if (g == null || !seen.Add(g)) continue;
                bool braked = GearBrakedField != null && GearBrakedField(g);
                bool steering = GearSteeringField != null && GearSteeringField(g);
                if (braked) mainGears.Add(g);
                else if (steering) noseGears.Add(g);
            }
        }

        void ReadWheelContact(Aircraft a, out bool mainOnGround, out bool noseOnGround)
        {
            EnsureGears(a);
            mainOnGround = false;
            noseOnGround = false;
            for (int i = 0; i < mainGears.Count; i++)
            {
                var g = mainGears[i];
                if (g != null && g.enabled && g.WeightOnWheel(WheelContactThreshold)) { mainOnGround = true; break; }
            }
            for (int i = 0; i < noseGears.Count; i++)
            {
                var g = noseGears[i];
                if (g != null && g.enabled && g.WeightOnWheel(WheelContactThreshold)) { noseOnGround = true; break; }
            }
        }

        static bool TryReadRunwayGeometry(
            AIPilotLandingState land,
            Aircraft a,
            out Airbase.Runway.RunwayUsage usage,
            out GlobalPosition td,
            out Vector3 rwFwd,
            out Vector3 rwRight,
            out float alongM,
            out float crossM,
            out float remRunwayM,
            out float runwayLenM,
            out float tdAltY)
        {
            usage = default;
            td = default;
            rwFwd = Vector3.forward;
            rwRight = Vector3.right;
            alongM = 0f;
            crossM = 0f;
            remRunwayM = 0f;
            runwayLenM = 1500f;
            tdAltY = 0f;
            if (land == null || LandingRunwayField == null) return false;
            usage = LandingRunwayField(land);
            if (usage.Runway == null) return false;
            Vector3 rawDir = usage.GetDirection();
            rwFwd = new Vector3(rawDir.x, 0f, rawDir.z);
            if (rwFwd.sqrMagnitude < 1e-4f) return false;
            rwFwd.Normalize();
            rwRight = new Vector3(rwFwd.z, 0f, -rwFwd.x);
            td = usage.GetTouchdownPoint();
            GlobalPosition posG = a.GlobalPosition();
            Vector3 rel = posG - td;
            alongM = rel.x * rwFwd.x + rel.z * rwFwd.z;
            crossM = rel.x * rwRight.x + rel.z * rwRight.z;
            runwayLenM = Math.Max(usage.Runway.Length, 400f);
            float spawnY = a.definition != null ? a.definition.spawnOffset.y : 2.673f;
            tdAltY = td.y + spawnY;
            Transform endTf = usage.GetEnd();
            if (endTf != null)
            {
                Vector3 toEnd = endTf.GlobalPosition() - posG;
                remRunwayM = toEnd.x * rwFwd.x + toEnd.z * rwFwd.z;
            }
            else
            {
                remRunwayM = runwayLenM - alongM;
            }
            return true;
        }

        void RefreshTerrainSamples(Aircraft a, Vector3 forwardHoriz, Vector3 turnHoriz)
        {
            float now = Time.timeSinceLevelLoad;
            if (terrainSampled && now - lastTerrainSampleTime < TerrainSampleInterval) return;
            lastTerrainSampleTime = now;

            Vector3 pos = a.transform.position;
            float seaY = Datum.LocalSeaY;
            float topY = Math.Max(pos.y + 4500f, seaY + 5500f); // clears high custom-map peaks (Trident Reach 5500 m)
            float botY = seaY - 500f;
            int mask = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ExclusionZonesMask;
            float nearMax = 0f;
            float farMax = 0f;
            bool checkTurn = Vector3.Dot(forwardHoriz, turnHoriz) < 0.996f; // > ~5 deg turn divergence

            for (int i = 0; i < SampleDistances.Length; i++)
            {
                float d = SampleDistances[i];
                float gY = SampleGroundAsl(pos, forwardHoriz, d, topY, botY, seaY, mask);
                if (checkTurn && d > 0f)
                {
                    float gTurn = SampleGroundAsl(pos, turnHoriz, d, topY, botY, seaY, mask);
                    if (gTurn > gY) gY = gTurn;
                }
                if (gY > farMax) farMax = gY;
                if (d <= 650f && gY > nearMax) nearMax = gY;
            }

            cachedNearGroundY = nearMax;
            cachedMaxGroundY = farMax;
            terrainSampled = true;
        }

        static float SampleGroundAsl(Vector3 pos, Vector3 dirHoriz, float dist, float topY, float botY, float seaY, int mask)
        {
            Vector3 p = dist > 0f ? pos + dirHoriz * dist : pos;
            if (Physics.Linecast(new Vector3(p.x, topY, p.z), new Vector3(p.x, botY, p.z), out var hit, mask, QueryTriggerInteraction.Ignore))
            {
                float asl = hit.point.y - seaY;
                return asl > 0f ? asl : 0f;
            }
            return 0f;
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
            if (Failed) return false;
            var a = Aircraft;
            if (!IsOwnedAi(a)) return false;

            var inputs = a.GetInputs();
            if (inputs == null) return false;
            var rb = a.rb;
            var tf = a.transform;

            // Keep exclusion-zone avoidance identical to native AutopilotPlane.AutoAim.
            if (ExclusionZoneField != null)
            {
                var ezc = ExclusionZoneField(ap);
                if (ezc != null && ezc.TryGetWarning(out var avoid))
                {
                    destination = a.GlobalPosition() + avoid.normalized * 10000f;
                    inputs.throttle = 1f;
                }
            }

            PB264AiPhase phase = ClassifyPhase(a);
            AIPilotLandingState land = ActiveLandingState(a);
            GlobalPosition posG = a.GlobalPosition();
            float currentAltY = posG.y;
            float radarAlt = a.radarAlt;

            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 wind = level != null ? level.GetWind(posG) : Vector3.zero;
            Vector3 airVel = rb.velocity - wind;
            float airspeed = airVel.magnitude;
            float verticalSpeed = rb.velocity.y;

            Vector3 localVel = tf.InverseTransformDirection(airVel);
            float aoaDeg = (float)Math.Atan2(-localVel.y, Math.Max(1.0f, localVel.z)) * PB264AiFlightLogic.Rad2Deg;
            float betaDeg = (float)Math.Atan2(localVel.x, Math.Max(1.0f, localVel.z)) * PB264AiFlightLogic.Rad2Deg;

            Vector3 localW = tf.InverseTransformDirection(rb.angularVelocity) * PB264AiFlightLogic.Rad2Deg;
            float rollRateDegS = -localW.z;   // + = rolling right
            float pitchRateDegS = -localW.x;  // + = pitching nose up
            float yawRateDegS = localW.y;     // + = yawing nose right

            float bankDeg = (float)Math.Atan2(-tf.right.y, tf.up.y) * PB264AiFlightLogic.Rad2Deg;
            float pitchDeg = (float)Math.Asin(PB264AiFlightLogic.Clamp(tf.forward.y, -1f, 1f)) * PB264AiFlightLogic.Rad2Deg;
            float gammaDeg = airspeed > 10f
                ? (float)Math.Asin(PB264AiFlightLogic.Clamp(rb.velocity.y / Math.Max(rb.velocity.magnitude, 1f), -1f, 1f)) * PB264AiFlightLogic.Rad2Deg
                : pitchDeg;

            if (!PB264AiFlightLogic.Finite(currentAltY) || !PB264AiFlightLogic.Finite(radarAlt) ||
                !PB264AiFlightLogic.Finite(airspeed) || !PB264AiFlightLogic.Finite(bankDeg) ||
                !PB264AiFlightLogic.Finite(pitchDeg) || !PB264AiFlightLogic.Finite(gammaDeg))
                return false;

            bool hasRunway = TryReadRunwayGeometry(
                land, a, out _, out GlobalPosition td, out Vector3 rwFwd, out _,
                out float alongM, out float crossM, out _, out float runwayLenM, out float tdAltY);
            float vRef = land != null && LandingSpeedField != null
                ? PB264AiFlightLogic.SafeLandingSpeed(LandingSpeedField(land))
                : 64f;

            Vector3 acFwdHoriz = new Vector3(tf.forward.x, 0f, tf.forward.z);
            if (acFwdHoriz.sqrMagnitude < 1e-4f) acFwdHoriz = Vector3.forward;
            else acFwdHoriz.Normalize();

            Vector3 velHoriz = new Vector3(rb.velocity.x, 0f, rb.velocity.z);
            bool hasVelHoriz = velHoriz.sqrMagnitude > 25f;
            if (hasVelHoriz) velHoriz.Normalize(); else velHoriz = acFwdHoriz;

            float rwNoseErrDeg = hasRunway ? Vector3.SignedAngle(rwFwd, acFwdHoriz, Vector3.up) : float.NaN;
            float rwTrackErrDeg = hasRunway ? Vector3.SignedAngle(rwFwd, velHoriz, Vector3.up) : float.NaN;

            // In FinalTurn (Turning_to_Final), once native reaches final intercept while still laterally offset, curve smoothly
            // onto the extended centerline ahead instead of flying diagonally at the touchdown point.
            if (phase == PB264AiPhase.FinalTurn && hasRunway && ReachedFinalField != null && ReachedFinalField(land)
                && alongM < -900f && Math.Abs(crossM) > 100f)
            {
                float sAim = Math.Min(-400f, alongM + PB264AiFlightLogic.Clamp(-alongM * 0.45f, 700f, 1800f));
                GlobalPosition clAim = td + rwFwd * sAim;
                clAim.y = tdAltY + Math.Max(0f, -sAim) * PB264AiFlightLogic.GlideslopeSlope;
                destination = clAim;
            }

            // Horizontal vector to destination and current horizontal direction.
            Vector3 destDelta = destination - posG;
            Vector3 destHoriz = new Vector3(destDelta.x, 0f, destDelta.z);
            float destHorizDist = destHoriz.magnitude;

            Vector3 refVec = (aimVelocity && radarAlt > 0.5f && rb.velocity.sqrMagnitude > 100f) ? rb.velocity : tf.forward;
            Vector3 refHoriz = new Vector3(refVec.x, 0f, refVec.z);
            if (refHoriz.sqrMagnitude < 1e-4f) refHoriz = acFwdHoriz;
            refHoriz.Normalize();

            Vector3 destHorizDir = destHorizDist > 0.5f ? destHoriz / destHorizDist : refHoriz;
            float hdgErrDeg = Vector3.SignedAngle(refHoriz, destHorizDir, Vector3.up);

            // Critically damped localizer guidance during Stabilized_Approach (ground track -> automatic crosswind crab, zero S-turns).
            bool useFinalLocalizer = phase == PB264AiPhase.Final && hasRunway && alongM < runwayLenM * 0.8f;
            if (useFinalLocalizer)
            {
                hdgErrDeg = PB264AiFlightLogic.ComputeFinalLocalizerHeadingErrDeg(alongM, crossM, rwTrackErrDeg);
            }

            // Multi-sample terrain ahead (cached every 0.20 s, stored in global ASL metres).
            float terrainUrgency = 0f;
            var tw = ap.GetTerrainWarningSystem();
            if (tw != null && phase != PB264AiPhase.Taxi && phase != PB264AiPhase.Touchdown && phase != PB264AiPhase.Final)
            {
                tw.CheckTerrain(a, a.maxRadius);
                terrainUrgency = tw.Urgency;
            }
            if (phase != PB264AiPhase.Taxi && phase != PB264AiPhase.Touchdown && phase != PB264AiPhase.Final)
            {
                Vector3 sampleDir = Vector3.RotateTowards(refHoriz, destHorizDir, 0.35f, 0f).normalized;
                RefreshTerrainSamples(a, refHoriz, sampleDir);
            }

            bool pullup = PB264AiFlightLogic.NeedsTerrainPullup(
                phase, ignoreCollisions, currentAltY, radarAlt, verticalSpeed,
                terrainSampled ? cachedNearGroundY : float.NaN, terrainUrgency, destHorizDist);

            float maxBank = PB264AiFlightLogic.MaxBankDeg(phase, radarAlt, airspeed, bankAllowed, pullup);
            float gammaCmd = useFinalLocalizer
                ? PB264AiFlightLogic.ComputeFinalGlideslopeGammaDeg(currentAltY, radarAlt, airspeed, alongM, tdAltY)
                : PB264AiFlightLogic.ComputeDesiredGammaDeg(
                    phase, currentAltY, radarAlt, airspeed, verticalSpeed,
                    destination.y, destHorizDist, followTerrain, altitudeHold,
                    terrainSampled ? cachedMaxGroundY : 0f,
                    terrainSampled ? cachedNearGroundY : float.NaN,
                    pullup, vRef);

            bool noseOnGround = false;
            if (phase == PB264AiPhase.Touchdown)
                ReadWheelContact(a, out _, out noseOnGround);

            inputs.roll = PB264AiFlightLogic.ComputeRollPreFilter(hdgErrDeg, bankDeg, rollRateDegS, maxBank, useFinalLocalizer);
            inputs.pitch = PB264AiFlightLogic.ComputePitchPreFilter(
                phase, gammaCmd, gammaDeg, pitchDeg, pitchRateDegS, bankDeg, aoaDeg, airspeed, radarAlt, pullup,
                noseOnGround, verticalSpeed);
            inputs.yaw = PB264AiFlightLogic.ComputeYawPreFilter(
                phase, hdgErrDeg, betaDeg, yawRateDegS, radarAlt, runwayAlign, rwNoseErrDeg);

            if (phase == PB264AiPhase.Combat || phase == PB264AiPhase.Abort)
            {
                inputs.throttle = PB264AiFlightLogic.AdjustThrottle(
                    phase, inputs.throttle, airspeed, radarAlt, 65f, 0f, 30f, pullup, aoaDeg);
            }

            // Run native FBW / ControlsFilter (also keeps PB264QA input telemetry hook active).
            a.FilterInputs();

            // Post-filter wings-level roll hold during takeoff roll and initial climb-out (counteracts prop torque below 1 m AGL).
            if (phase == PB264AiPhase.Takeoff)
            {
                inputs.roll = PB264AiFlightLogic.ComputeTakeoffRollPostFilter(inputs.roll, bankDeg, rollRateDegS, radarAlt, airspeed);
            }
            // Post-filter low-speed approach/go-around roll assist & gentle Final flare decrab
            // (restores ~12 deg/s damped roll authority at 65-85 m/s and bypasses ControlsFilter yawTightness=2.0 decrab amplification).
            else if (phase == PB264AiPhase.Final || phase == PB264AiPhase.FinalTurn || phase == PB264AiPhase.Abort)
            {
                float targetBank = PB264AiFlightLogic.ComputeTargetBankDeg(hdgErrDeg, maxBank, useFinalLocalizer);
                inputs.roll = PB264AiFlightLogic.ComputeApproachRollPostFilter(inputs.roll, targetBank, bankDeg, rollRateDegS, airspeed);
                if (phase == PB264AiPhase.Final && hasRunway)
                {
                    inputs.yaw = PB264AiFlightLogic.ComputeFinalDecrabYawPostFilter(inputs.yaw, radarAlt, rwNoseErrDeg, yawRateDegS);
                }
            }
            // Post-filter wings-level roll hold & speed-scaled centerline yaw steering during Touched_Down rollout
            // (bypasses ControlsFilter yawTightness=2.0 amplification so high-speed steering never causes a ground loop).
            else if (phase == PB264AiPhase.Touchdown)
            {
                inputs.roll = PB264AiFlightLogic.ComputeTouchdownRollPostFilter(bankDeg, rollRateDegS);
                if (hasRunway)
                {
                    float tog = land != null && TimeOnGroundField != null ? TimeOnGroundField(land) : 0f;
                    Transform exitTf = land != null && RunwayExitField != null ? RunwayExitField(land) : null;
                    bool exitActive = exitTf != null && tog >= 2.0f && a.speed <= 22f;
                    float exitHdgErr = hdgErrDeg;
                    if (exitActive)
                    {
                        Vector3 toExit = exitTf.GlobalPosition() - posG;
                        Vector3 toExitH = new Vector3(toExit.x, 0f, toExit.z);
                        if (toExitH.sqrMagnitude > 1f)
                            exitHdgErr = Vector3.SignedAngle(acFwdHoriz, toExitH.normalized, Vector3.up);
                    }
                    inputs.yaw = PB264AiFlightLogic.ComputeTouchdownYawPostFilter(
                        a.speed, crossM, rwNoseErrDeg, yawRateDegS, exitActive, exitHdgErr);
                }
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
                PB264Log.Verbose($"{owner.DisplayName}: AI flight guard active (first phase {phase}, radarAlt {radarAlt:F1} m, speed {airspeed:F1} m/s).");
            }
            return true;
        }

        void SwitchLandingMode(AIPilotLandingState state, object[] args, bool resetFinal)
        {
            if (SwitchModeMethod == null || args == null) return;
            SwitchModeMethod.Invoke(state, args);
            if (resetFinal)
            {
                if (AlignedTimeField != null) AlignedTimeField(state) = 0f;
                if (ReachedFinalField != null) ReachedFinalField(state) = false;
                if (GlideslopeCorrectionField != null) GlideslopeCorrectionField(state) = Vector3.zero;
            }
        }

        internal void OnLandingFixedUpdate(AIPilotLandingState state)
        {
            if (Failed || state == null) return;
            var a = Aircraft;
            if (!IsOwnedAi(a)) return;

            var inputs = a.GetInputs();
            if (inputs == null) return;

            int mode = ReadLandingMode(state);
            if (mode != PB264AiFlightLogic.ModeTouchedDown) loggedTouchdown = false;

            bool hasRunway = TryReadRunwayGeometry(
                state, a, out _, out GlobalPosition td, out Vector3 rwFwd, out _,
                out float alongM, out float crossM, out float remRunwayM, out float runwayLenM, out float tdAltY);

            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 wind = level != null ? level.GetWind(a.GlobalPosition()) : Vector3.zero;
            Vector3 airVel = a.rb.velocity - wind;
            float airspeed = airVel.magnitude;
            Vector3 localVel = a.transform.InverseTransformDirection(airVel);
            float aoaDeg = (float)Math.Atan2(-localVel.y, Math.Max(1.0f, localVel.z)) * PB264AiFlightLogic.Rad2Deg;
            float vLand = LandingSpeedField != null ? LandingSpeedField(state) : 64f;
            float vRef = PB264AiFlightLogic.SafeLandingSpeed(vLand);
            float tdTime = TouchdownTimeField != null ? TouchdownTimeField(state) : 30f;

            Vector3 acFwdHoriz = new Vector3(a.transform.forward.x, 0f, a.transform.forward.z);
            if (acFwdHoriz.sqrMagnitude > 1e-4f) acFwdHoriz.Normalize();
            Vector3 velHoriz = new Vector3(a.rb.velocity.x, 0f, a.rb.velocity.z);
            if (velHoriz.sqrMagnitude > 25f) velHoriz.Normalize();
            else velHoriz = acFwdHoriz;
            float rwHdgErrDeg = hasRunway && velHoriz.sqrMagnitude > 0.5f
                ? Vector3.SignedAngle(rwFwd, velHoriz, Vector3.up)
                : 0f;

            // 1) Joining_Pattern: capture Turning_to_Final early if already aligned in the corridor at safe speed.
            if (mode == PB264AiFlightLogic.ModeJoiningPattern && hasRunway
                && PB264AiFlightLogic.ShouldCaptureFinalTurnFromPattern(alongM, crossM, rwHdgErrDeg, a.radarAlt, airspeed, vRef))
            {
                SwitchLandingMode(state, ModeTurningToFinalArgs, false);
                if (ReachedFinalField != null && -alongM < 6500f) ReachedFinalField(state) = true;
                mode = PB264AiFlightLogic.ModeTurningToFinal;
            }

            // 2) Gate premature Turning_to_Final -> Stabilized_Approach transitions (native only checks < 10 deg to touchdownPoint).
            if (mode == PB264AiFlightLogic.ModeStabilizedApproach && hasRunway
                && prevLandingMode == PB264AiFlightLogic.ModeTurningToFinal
                && !PB264AiFlightLogic.IsInStabilizedCorridor(alongM, crossM, rwHdgErrDeg, airspeed, vRef))
            {
                if (alongM < -2200f && Math.Abs(crossM) < 1200f && airspeed <= vRef + 38f)
                {
                    SwitchLandingMode(state, ModeTurningToFinalArgs, false);
                    if (AlignedTimeField != null) AlignedTimeField(state) = 0f;
                    mode = PB264AiFlightLogic.ModeTurningToFinal;
                }
                else
                {
                    bool lowAbort = a.radarAlt < 80f;
                    SwitchLandingMode(state, lowAbort ? ModeAbortingArgs : ModeJoiningPatternArgs, true);
                    ApproachRecycles++;
                    TotalApproachRecycles++;
                    PB264Log.Info($"{owner.DisplayName}: AI landing recycled off-corridor final entry -> {(lowAbort ? "Aborting_Landing" : "Joining_Pattern")} (along {alongM:F0} m, cross {crossM:F0} m, hdgErr {rwHdgErrDeg:F1} deg, IAS {airspeed:F1} m/s).");
                    mode = lowAbort ? PB264AiFlightLogic.ModeAbortingLanding : PB264AiFlightLogic.ModeJoiningPattern;
                }
            }

            // 3) Stabilized_Approach: main-wheel WeightOnWheel touchdown switch + unstabilized approach go-around / recycle.
            if (mode == PB264AiFlightLogic.ModeStabilizedApproach)
            {
                ReadWheelContact(a, out bool mainOnGround, out _);
                if (hasRunway && PB264AiFlightLogic.ShouldSwitchTouchedDown(mainOnGround, a.radarAlt, alongM, airspeed, vRef))
                {
                    SwitchLandingMode(state, ModeTouchedDownArgs, false);
                    TouchdownSwitches++;
                    TotalTouchdownSwitches++;
                    mode = PB264AiFlightLogic.ModeTouchedDown;
                    if (!loggedTouchdown)
                    {
                        loggedTouchdown = true;
                        PB264Log.Info($"{owner.DisplayName}: AI landing switched to Touched_Down on main-wheel contact (radarAlt {a.radarAlt:F2} m, IAS {airspeed:F1} m/s, cross {crossM:F1} m).");
                    }
                }
                else if (hasRunway)
                {
                    float heightAboveTd = a.GlobalPosition().y - tdAltY;
                    int recycle = PB264AiFlightLogic.ShouldRecycleUnstabilized(
                        alongM, crossM, heightAboveTd, a.radarAlt, runwayLenM, airspeed, vRef,
                        a.gearState == LandingGear.GearState.LockedExtended, mainOnGround);
                    if (recycle != 0)
                    {
                        bool lowAbort = recycle == 2;
                        SwitchLandingMode(state, lowAbort ? ModeAbortingArgs : ModeJoiningPatternArgs, true);
                        if (a.radarAlt > 25f && a.gearState != LandingGear.GearState.LockedRetracted)
                            a.SetGear(deployed: false);
                        ApproachRecycles++;
                        TotalApproachRecycles++;
                        PB264Log.Info($"{owner.DisplayName}: AI landing recycled unstabilized approach -> {(lowAbort ? "Aborting_Landing" : "Joining_Pattern")} (along {alongM:F0} m, cross {crossM:F0} m, rAlt {a.radarAlt:F1} m, IAS {airspeed:F1} m/s).");
                        mode = lowAbort ? PB264AiFlightLogic.ModeAbortingLanding : PB264AiFlightLogic.ModeJoiningPattern;
                    }
                }
            }

            prevLandingMode = mode;

            // 4) Touched_Down: progressive braking + smooth runway-exit speed handoff (no 20 m/s chatter).
            if (mode == PB264AiFlightLogic.ModeTouchedDown)
            {
                ReadWheelContact(a, out _, out bool noseOnGround);
                float tog = TimeOnGroundField != null ? TimeOnGroundField(state) : 0f;
                bool hasExit = RunwayExitField != null && RunwayExitField(state) != null;
                PB264AiFlightLogic.ComputeTouchdownBrakeThrottle(
                    a.speed, tog, noseOnGround, hasExit, hasRunway ? remRunwayM : 500f,
                    inputs.throttle, inputs.brake, out float thr, out float brk);
                inputs.throttle = thr;
                inputs.brake = brk;
                return;
            }

            if (mode == PB264AiFlightLogic.ModeAbortingLanding)
            {
                inputs.throttle = 1.0f;
                inputs.brake = 0f;
                return;
            }

            if (!hasRunway) return;

            PB264AiPhase phase = mode == PB264AiFlightLogic.ModeStabilizedApproach ? PB264AiPhase.Final
                : mode == PB264AiFlightLogic.ModeTurningToFinal ? PB264AiPhase.FinalTurn
                : PB264AiPhase.Approach;
            float dist = FastMath.Distance(td, a.GlobalPosition());

            if (PB264AiFlightLogic.ShouldExtendGearEarly(phase, a.gearState == LandingGear.GearState.LockedRetracted, dist, airspeed, a.radarAlt))
            {
                a.SetGear(deployed: true);
                TotalEarlyGearCalls++;
            }

            // Authoritative landing throttle schedule (overrides native cruiseThrottle 0.38 cap and JoinPattern/FinalTurn throttle writes).
            inputs.throttle = PB264AiFlightLogic.AdjustThrottle(
                phase, inputs.throttle, airspeed, a.radarAlt, vLand, dist, tdTime, LastTerrainPullup, aoaDeg);
        }

        internal void OnTaxiFixedUpdate(Pilot pilot)
        {
            if (Failed || pilot == null || pilot.playerControlled || pilot.flightInfo.HasTakenOff) return;
            var a = Aircraft;
            if (!IsOwnedAi(a)) return;
            var hangar = a.NetworkspawningHangar;
            if (hangar == null || hangar.Disabled) return;
            Transform spawnT = hangar.GetSpawnTransform();
            if (spawnT == null) return;

            Vector3 fwd = spawnT.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) return;
            fwd.Normalize();
            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);

            Vector3 rel = a.transform.position - spawnT.position;
            float localZ = Vector3.Dot(rel, fwd);
            float localX = Vector3.Dot(rel, right);
            if (!PB264AiFlightLogic.InHangarStraightExit(localZ, Math.Abs(localX))) return;

            var inputs = a.GetInputs();
            if (inputs == null) return;

            Vector3 acFwd = a.transform.forward;
            acFwd.y = 0f;
            if (acFwd.sqrMagnitude < 1e-4f) return;
            acFwd.Normalize();

            float hdgErr = Vector3.SignedAngle(fwd, acFwd, Vector3.up); // + = aircraft nose right of hangar centerline
            float yawRateDegS = a.transform.InverseTransformDirection(a.rb.angularVelocity).y * PB264AiFlightLogic.Rad2Deg;

            inputs.yaw = PB264AiFlightLogic.ComputeHangarExitYaw(localX, hdgErr, yawRateDegS);
            inputs.pitch = 0f;
            inputs.roll = 0f;
            PB264AiFlightLogic.ComputeHangarExitSpeed(a.speed, inputs.throttle, inputs.brake, out float thr, out float brk);
            inputs.throttle = thr;
            inputs.brake = brk;

            HangarExitSteps++;
            TotalHangarExitSteps++;
        }

        protected internal override void OnModeChanged(PB264SimMode previous, PB264SimMode current)
        {
            if (current == PB264SimMode.Local)
            {
                gearsScanned = false;
                prevLandingMode = PB264AiFlightLogic.ModeUnknown;
                loggedTouchdown = false;
            }
        }
    }

    [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim))]
    static class PB264Patch_AiAutoAim
    {
        static bool Prefix(
            AutopilotPlane __instance,
            GlobalPosition toDestination,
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
                if (!PB264AiFlightGuard.IsOwnedAi(a)) return true;
                var ctrl = PB264AircraftController.Get(a);
                if (ctrl == null || ctrl.AiFlight == null) return true;
                return !ctrl.AiFlight.RunAutoAim(
                    __instance, toDestination, aimVelocity, ignoreCollisions, runwayAlign,
                    bankAllowed, followTerrain, altitudeHold);
            }
            catch (Exception e)
            {
                PB264Log.WarnOnce("aiflight:autoaim:" + e.GetType().Name,
                    "AI flight guard AutoAim failed; falling back to native autopilot: " + e.Message);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState))]
    static class PB264Patch_AiLanding
    {
        static void Postfix(AIPilotLandingState __instance, Pilot pilot)
        {
            try
            {
                if (__instance == null || pilot == null || pilot.currentState != __instance) return;
                var a = pilot.aircraft;
                if (!PB264AiFlightGuard.IsOwnedAi(a)) return;
                PB264AircraftController.Get(a)?.AiFlight?.OnLandingFixedUpdate(__instance);
            }
            catch (Exception e)
            {
                PB264Log.WarnOnce("aiflight:landing:" + e.GetType().Name,
                    "AI flight guard landing assist failed; keeping native landing controls: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState))]
    static class PB264Patch_AiHangarTaxiExit
    {
        static void Postfix(AIPilotTaxiState __instance, Pilot pilot)
        {
            try
            {
                if (__instance == null || pilot == null || pilot.currentState != __instance) return;
                var a = pilot.aircraft;
                if (!PB264AiFlightGuard.IsOwnedAi(a)) return;
                PB264AircraftController.Get(a)?.AiFlight?.OnTaxiFixedUpdate(pilot);
            }
            catch (Exception e)
            {
                PB264Log.WarnOnce("aiflight:taxi:" + e.GetType().Name,
                    "AI flight guard hangar exit failed; keeping native taxi controls: " + e.Message);
            }
        }
    }
}
