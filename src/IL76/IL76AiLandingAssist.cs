// IL76AiLandingAssist (D74 -> D75, 0.1.4): full heavy-bomber AI landing flight guard for the Il-76MS while keeping
// player aircraft and all non-Il-76 aircraft 100 % native.
//
// Strictly gated on IL76Plugin.IsOwned(a) && a.LocalSim && a.Player == null && [Features] AiLandingAssist:
//   1) AutopilotPlane.AutoAim (Prefix + Finalizer):
//        a) Rear-facing tail turret aim-inversion guard across ALL AI states.
//        b) During AIPilotLandingState, replaces native AutoAim with a dedicated heavy-bomber guidance law:
//             - Multi-sample terrain lookahead (0..1700 m) + immediate terrain pull-up priority (fixes Joining_Pattern hillside CFIT)
//             - Altitude- & speed-scaled safe bank limits (<= 42 deg pattern, <= 36 deg final turn, <= 24 -> 0 deg final)
//             - Turning_to_Final extended-centerline intercept curve (no diagonal flights across the runway)
//             - Critically damped L1 pure-pursuit localizer on ground track + 3.20 deg glideslope + smooth exponential flare (< 22 m, <= 6.8 deg < 8.25 deg tail-strike)
//             - Post-FBW approach roll assist, gentle flare decrab (< 5.5 m), and Touched_Down wings-level + speed-scaled centerline yaw steering (zero ground loops)
//   2) AIPilotLandingState.FixedUpdateState (Postfix):
//        a) Early Turning_to_Final capture when already aligned in corridor at safe speed
//        b) Strict Turning_to_Final -> Stabilized_Approach corridor gate (recycles off-corridor/overspeed entries)
//        c) Main-bogie WeightOnWheel touchdown switch (fixes radarAlt 0.11..0.65 m delaying native Touched_Down)
//        d) Unstabilized approach safety net (lateral offset / float / high / overspeed / gear-up -> Joining_Pattern or Aborting_Landing)
//        e) Early gear deployment (< 9.5 km, <= 128 m/s) + authoritative throttle & progressive rollout braking
//   3) Aircraft.SetGear(bool) (Prefix): defers overspeed gear/flap deployment (> 128 m/s) during landing.
//   4) AIPilotLandingState.JoinPattern (Postfix): defers overspeed (> 142 m/s) Joining_Pattern -> Turning_to_Final handoff.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace IL76Runtime
{
    public sealed class IL76AiLandingAssist : IL76Feature
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        static readonly AccessTools.FieldRef<Autopilot, Autopilot.ExclusionZoneChecker> ExclusionZoneField =
            IL76Reflect.Field<Autopilot, Autopilot.ExclusionZoneChecker>("exclusionZoneChecker");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Airbase.Runway.RunwayUsage> RunwayUsageField =
            IL76Reflect.Field<AIPilotLandingState, Airbase.Runway.RunwayUsage>("runwayUsage");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> AdjustedSpeedField =
            IL76Reflect.Field<AIPilotLandingState, float>("adjustedLandingSpeed");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> TouchdownTimeField =
            IL76Reflect.Field<AIPilotLandingState, float>("touchdownTime");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> TimeOnGroundField =
            IL76Reflect.Field<AIPilotLandingState, float>("timeOnGround");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> AlignedTimeField =
            IL76Reflect.Field<AIPilotLandingState, float>("alignedTime");
        static readonly AccessTools.FieldRef<AIPilotLandingState, bool> ReachedFinalField =
            IL76Reflect.Field<AIPilotLandingState, bool>("reachedFinal");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Vector3> GlideslopeCorrectionField =
            IL76Reflect.Field<AIPilotLandingState, Vector3>("glideslopeCorrection");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Transform> RunwayExitField =
            IL76Reflect.Field<AIPilotLandingState, Transform>("runwayExitPoint");
        static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> BaseStateAircraftField =
            IL76Reflect.Field<PilotBaseState, Aircraft>("aircraft");
        static readonly AccessTools.FieldRef<LandingGear, bool> GearBrakedField =
            IL76Reflect.Field<LandingGear, bool>("braked");
        static readonly AccessTools.FieldRef<LandingGear, bool> GearSteeringField =
            IL76Reflect.Field<LandingGear, bool>("steering");

        static readonly Func<AIPilotLandingState, int> LandingModeGetter = BuildLandingModeGetter();
        static readonly MethodInfo SwitchModeMethod = AccessTools.Method(typeof(AIPilotLandingState), "SwitchMode");
        static readonly object[] ModeJoiningPatternArgs = BuildModeArgs(IL76AiLandingLogic.ModeJoiningPattern);
        static readonly object[] ModeTurningToFinalArgs = BuildModeArgs(IL76AiLandingLogic.ModeTurningToFinal);
        static readonly object[] ModeTouchedDownArgs = BuildModeArgs(IL76AiLandingLogic.ModeTouchedDown);
        static readonly object[] ModeAbortingArgs = BuildModeArgs(IL76AiLandingLogic.ModeAbortingLanding);

        const float TerrainSampleInterval = 0.20f;
        const float WheelContactThreshold = 0.01f;
        static readonly float[] SampleDistances = { 0f, 250f, 600f, 1100f, 1700f };
        /// <summary>fix013 D: far samples along the predicted turn arc (current bank and speed), used ONLY by the pull-up latch trigger
        /// (never by the follow-terrain target or the Joining / Turning_to_Final floors: verifier, ai-rtb-diag terrain lens).</summary>
        static readonly float[] ArcSampleDistances = { 1100f, 1700f };
        static readonly AccessTools.FieldRef<Aircraft, ControlsFilter> ControlsFilterField = IL76Reflect.Field<Aircraft, ControlsFilter>("controlsFilter");
        static readonly AccessTools.FieldRef<ControlsFilter.FlyByWire, float> FbwCornerSpeedField = IL76Reflect.Field<ControlsFilter.FlyByWire, float>("cornerSpeed");
        static readonly AccessTools.FieldRef<ControlsFilter.FlyByWire, float> FbwGLimitField = IL76Reflect.Field<ControlsFilter.FlyByWire, float>("gLimitPositive");

        // ---- session totals (QA reflection) ------------------------------------------------------------------------------
        public static long TotalBankCaps { get; private set; }
        public static long TotalFlareSteps { get; private set; }
        public static long TotalEarlyGearCalls { get; private set; }
        public static long TotalTouchdownSwitches { get; private set; }
        public static long TotalApproachRecycles { get; private set; }
        public static long TotalPullupSteps { get; private set; }

        // ---- per-aircraft telemetry (QA reflection) ----------------------------------------------------------------------
        public long BankCaps { get; private set; }
        public long FlareSteps { get; private set; }
        public long RolloutSteps { get; private set; }
        public long ThrottleFloorSteps { get; private set; }
        public long PullupSteps { get; private set; }
        public long TouchdownSwitches { get; private set; }
        public long ApproachRecycles { get; private set; }
        public int LastMode { get; private set; } = IL76AiLandingLogic.ModeUnknown;
        public string LastModeName { get; private set; } = "Unknown";
        public bool EarlyGearDeployed { get; private set; }
        public bool LastTerrainPullup { get; private set; }
        /// <summary>fix013 D: latched pull-ups started (QA reflection) and the last trigger ("near" / "far" / "vscap").</summary>
        public long PullupLatches { get; private set; }
        public string LastPullupTrigger { get; private set; } = "";

        readonly List<LandingGear> mainGears = new List<LandingGear>(2);
        readonly List<LandingGear> noseGears = new List<LandingGear>(1);
        bool gearsScanned;
        float lastTerrainSampleTime = -999f;
        float cachedNearGroundY;
        float cachedMaxGroundY;
        bool terrainSampled;
        readonly float[] cachedArcGroundY = new float[2];
        bool pullupLatched;
        float pullupLatchStart, vsCapSeconds, lastAimTime = -1f;
        bool fbwRead;
        float fbwCornerSpeed = float.NaN, fbwGLimit = float.NaN;
        bool episodeLogged;
        bool loggedTouchdown;
        int prevLandingMode = IL76AiLandingLogic.ModeUnknown;
        float strayTime;          // main wheels down while the native state still says approach

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = IL76Plugin.BindSwitch("Features", "AiLandingAssist", true,
                "Il-76 AI only (D74/D75): adds multi-sample terrain avoidance, " +
                "altitude/speed-scaled bank caps, L1 localizer + 3.2 deg glideslope + exponential flare (<= 6.8 deg), corridor recycle/go-around, " +
                "main-wheel touchdown detection, and speed-scaled centerline rollout steering. Player aircraft and all non-Il-76 aircraft stay 100 % native.");
        }

        static Func<AIPilotLandingState, int> BuildLandingModeGetter()
        {
            try
            {
                FieldInfo fi = AccessTools.Field(typeof(AIPilotLandingState), "landingMode");
                if (fi == null || !fi.FieldType.IsEnum || Enum.GetUnderlyingType(fi.FieldType) != typeof(int))
                {
                    IL76Log.WarnOnce("ailand:modefield", "native member AIPilotLandingState.landingMode (int enum) not found; AI landing assist mode checks stay native.");
                    return null;
                }
                var dm = new DynamicMethod("IL76_GetLandingMode", typeof(int), new[] { typeof(AIPilotLandingState) }, typeof(AIPilotLandingState), true);
                var il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fi);
                il.Emit(OpCodes.Ret);
                return (Func<AIPilotLandingState, int>)dm.CreateDelegate(typeof(Func<AIPilotLandingState, int>));
            }
            catch (Exception e)
            {
                IL76Log.WarnOnce("ailand:modegetter", "building AIPilotLandingState.landingMode getter failed: " + e.Message);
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

        public IL76AiLandingAssist(IL76AircraftController owner) : base(owner, "AiLandingAssist") { EnsureInitialized(); }

        public override bool Enabled => owner.Mode == IL76SimMode.Local;

        static string F(float v) => float.IsNaN(v) ? "NaN" : v.ToString("0.##", CultureInfo.InvariantCulture);

        internal static bool IsOwnedAi(Aircraft a) =>
            a != null && IL76Plugin.IsOwned(a) && a.LocalSim && a.Player == null && !a.disabled && a.rb != null;

        internal static AIPilotLandingState ActiveLandingState(Aircraft a)
        {
            if (a == null) return null;
            var pilots = a.pilots;
            if (pilots == null || pilots.Length == 0 || pilots[0] == null) return null;
            return pilots[0].currentState as AIPilotLandingState;
        }

        internal static int ReadMode(AIPilotLandingState state)
        {
            if (state == null) return IL76AiLandingLogic.ModeUnknown;
            if (LandingModeGetter != null) return LandingModeGetter(state);
            string label = state.stateDisplayName;
            if (label == "Joining Pattern") return IL76AiLandingLogic.ModeJoiningPattern;
            if (label == "Turning to Final") return IL76AiLandingLogic.ModeTurningToFinal;
            if (label == "Stabilized Approach") return IL76AiLandingLogic.ModeStabilizedApproach;
            if (label == "Vertical Touchdown") return IL76AiLandingLogic.ModeVerticalTouchdown;
            if (label == "Touched Down") return IL76AiLandingLogic.ModeTouchedDown;
            if (label == "Aborting Landing") return IL76AiLandingLogic.ModeAbortingLanding;
            return IL76AiLandingLogic.ModeUnknown;
        }

        internal static Aircraft AircraftOf(AIPilotLandingState land) =>
            land != null && BaseStateAircraftField != null ? BaseStateAircraftField(land) : null;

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
            runwayLenM = 2000f;
            tdAltY = 0f;
            if (land == null || RunwayUsageField == null) return false;
            usage = RunwayUsageField(land);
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
            float spawnY = a.definition != null ? a.definition.spawnOffset.y : 4.28f;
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

        void RefreshTerrainSamples(Aircraft a, Vector3 forwardHoriz, Vector3 turnHoriz, float bankDeg, float speed)
        {
            float now = Time.timeSinceLevelLoad;
            if (terrainSampled && now - lastTerrainSampleTime < TerrainSampleInterval) return;
            lastTerrainSampleTime = now;

            Vector3 pos = a.transform.position;
            float seaY = Datum.LocalSeaY;
            float topY = Math.Max(pos.y + 4500f, seaY + 5500f);
            float botY = seaY - 500f;
            int mask = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ExclusionZonesMask;
            float nearMax = 0f;
            float farMax = 0f;
            bool checkTurn = Vector3.Dot(forwardHoriz, turnHoriz) < 0.996f;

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

            // fix013 D: far samples along the predicted turn circle (R = V^2 / (g tan|bank|)); straight ahead when nearly level
            float absBank = Math.Abs(IL76AiLandingLogic.Finite(bankDeg) ? bankDeg : 0f);
            float v = Math.Max(IL76AiLandingLogic.Finite(speed) ? speed : 0f, 30f);
            float radius = absBank > 3f ? v * v / (9.81f * (float)Math.Tan(Math.Min(absBank, 60f) * IL76AiLandingLogic.Deg2Rad)) : float.PositiveInfinity;
            Vector3 side = Vector3.Cross(Vector3.up, forwardHoriz).normalized * (bankDeg >= 0f ? 1f : -1f);   // toward the turn (bank > 0 = right)
            for (int i = 0; i < ArcSampleDistances.Length; i++)
            {
                float d = ArcSampleDistances[i];
                Vector3 off;
                if (float.IsInfinity(radius)) off = forwardHoriz * d;
                else
                {
                    float th = Math.Min(d / radius, 2.4f);
                    off = forwardHoriz * (radius * (float)Math.Sin(th)) + side * (radius * (1f - (float)Math.Cos(th)));
                }
                cachedArcGroundY[i] = SampleGroundAsl(pos + off, Vector3.zero, 0f, topY, botY, seaY, mask);
            }
            terrainSampled = true;
        }

        /// <summary>fix013 D: native FBW pitch-rate gain per unit stick for this aircraft (cornerSpeed / gLimitPositive read once from
        /// Aircraft.controlsFilter.GetFlyByWire(); NaN keeps the 0.1.2 feed-forward).</summary>
        float FbwRateGain(Aircraft a, float airspeed)
        {
            if (!fbwRead)
            {
                fbwRead = true;
                try
                {
                    var cf = ControlsFilterField != null ? ControlsFilterField(a) : null;
                    var fbw = cf != null ? cf.GetFlyByWire() : null;
                    if (fbw != null && FbwCornerSpeedField != null && FbwGLimitField != null)
                    {
                        fbwCornerSpeed = FbwCornerSpeedField(fbw);
                        fbwGLimit = FbwGLimitField(fbw);
                    }
                    IL76Log.Info("AI landing assist (fix013): FBW cornerSpeed " + F(fbwCornerSpeed) + ", gLimitPositive " + F(fbwGLimit) + " on " + owner.DisplayName + ".");
                }
                catch (Exception e) { IL76Log.WarnOnce("ailand:fbw", "AI landing assist: FBW parameters not read (0.1.2 turn feed-forward kept): " + e.Message); }
            }
            return IL76AiLandingLogic.FbwPitchRateGain(airspeed, a.airDensity, fbwCornerSpeed, fbwGLimit);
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

        /// <summary>Called from AutopilotPlane.AutoAim Prefix for owned AI Il-76.
        /// Returns true to run native AutoAim (with rear-facing gun guard), or false when our dedicated landing AutoAim handled the step.</summary>
        internal bool HandleAutoAim(
            AutopilotPlane ap,
            Aircraft a,
            GlobalPosition destination,
            bool aimVelocity,
            bool ignoreCollisions,
            bool runwayAlign,
            float bankAllowed,
            bool followTerrain,
            float altitudeHold,
            out WeaponStation savedStation)
        {
            savedStation = null;
            if (Failed || !IL76Plugin.On(Switch) || !IsOwnedAi(a)) return true;
            if (owner.Mode == IL76SimMode.Preview || owner.Mode == IL76SimMode.None) return true;

            try
            {
                var land = ActiveLandingState(a);
                if (land == null)
                {
                    pullupLatched = false; vsCapSeconds = 0f; lastAimTime = -1f;   // fix013 D: a latch never outlives the landing state
                    // Outside landing (takeoff/transit): native AutoAim + L70 take-off assist (R0b: rear-gun guard removed, no turret).
                    if (episodeLogged)
                    {
                        IL76Log.Info("AI landing assist (D75) finished on " + owner.DisplayName +
                            ": lastMode " + LastModeName + ", pullupSteps " + PullupSteps +
                            ", recycles " + ApproachRecycles + ", tdSwitches " + TouchdownSwitches +
                            ", flareSteps " + FlareSteps + ", rolloutSteps " + RolloutSteps + ".");
                        episodeLogged = false;
                        EarlyGearDeployed = false;
                        loggedTouchdown = false;
                        prevLandingMode = IL76AiLandingLogic.ModeUnknown;
                        LastMode = IL76AiLandingLogic.ModeUnknown;
                        LastModeName = "Unknown";
                    }
                    return true;
                }

                // Inside AIPilotLandingState: run our dedicated heavy-bomber landing AutoAim (never reads rear-facing weaponStation).
                var inputs = a.GetInputs();
                var rb = a.rb;
                var tf = a.transform;
                if (inputs == null || rb == null) return true;

                int mode = ReadMode(land);
                if (mode != LastMode)
                {
                    LastMode = mode;
                    LastModeName = IL76AiLandingLogic.ModeName(mode);
                    if (!episodeLogged)
                    {
                        episodeLogged = true;
                        IL76Log.Info("AI landing assist (D75) active on " + owner.DisplayName + " (mode " + LastModeName +
                            ", radarAlt " + F(a.radarAlt) + " m, IAS " + F(Airspeed(a)) + " m/s).");
                    }
                }

                // Exclusion-zone avoidance identical to native AutopilotPlane.AutoAim.
                if (ExclusionZoneField != null)
                {
                    var ezc = ExclusionZoneField(ap);
                    if (ezc != null && ezc.TryGetWarning(out var avoid))
                    {
                        destination = a.GlobalPosition() + avoid.normalized * 10000f;
                        inputs.throttle = 1f;
                    }
                }

                GlobalPosition posG = a.GlobalPosition();
                float currentAltY = posG.y;
                float radarAlt = a.radarAlt;

                var level = NetworkSceneSingleton<LevelInfo>.i;
                Vector3 wind = level != null ? level.GetWind(posG) : Vector3.zero;
                Vector3 airVel = rb.linearVelocity - wind;
                float airspeed = airVel.magnitude;
                float verticalSpeed = rb.linearVelocity.y;

                Vector3 localVel = tf.InverseTransformDirection(airVel);
                float aoaDeg = IL76AiLandingLogic.AoaDeg(localVel.y, localVel.z);
                float betaDeg = (float)Math.Atan2(localVel.x, Math.Max(1.0f, localVel.z)) * IL76AiLandingLogic.Rad2Deg;

                Vector3 localW = tf.InverseTransformDirection(rb.angularVelocity) * IL76AiLandingLogic.Rad2Deg;
                float rollRateDegS = -localW.z;
                float pitchRateDegS = -localW.x;
                float yawRateDegS = localW.y;

                float bankDeg = IL76AiTakeoffLogic.BankDeg(tf.right.y, tf.up.y);
                float pitchDeg = IL76AiLandingLogic.PitchDeg(tf.forward.y);
                float gammaDeg = airspeed > 10f
                    ? (float)Math.Asin(IL76AiLandingLogic.Clamp(rb.linearVelocity.y / Math.Max(rb.linearVelocity.magnitude, 1f), -1f, 1f)) * IL76AiLandingLogic.Rad2Deg
                    : pitchDeg;

                if (!IL76AiLandingLogic.Finite(currentAltY) || !IL76AiLandingLogic.Finite(radarAlt) ||
                    !IL76AiLandingLogic.Finite(airspeed) || !IL76AiLandingLogic.Finite(bankDeg) ||
                    !IL76AiLandingLogic.Finite(pitchDeg) || !IL76AiLandingLogic.Finite(gammaDeg))
                    return true;

                IL76AiLandingLogic.ApproachSpeedFactor = a.simplePhysics ? IL76AiLandingLogic.CleanWingFactor : 1f;
                bool hasRunway = TryReadRunwayGeometry(
                    land, a, out _, out GlobalPosition td, out Vector3 rwFwd, out _,
                    out float alongM, out float crossM, out _, out float runwayLenM, out float tdAltY);
                float vRef = AdjustedSpeedField != null
                    ? IL76AiLandingLogic.SafeLandingSpeed(AdjustedSpeedField(land))
                    : 86f;

                Vector3 acFwdHoriz = new Vector3(tf.forward.x, 0f, tf.forward.z);
                if (acFwdHoriz.sqrMagnitude < 1e-4f) acFwdHoriz = Vector3.forward;
                else acFwdHoriz.Normalize();

                Vector3 velHoriz = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
                if (velHoriz.sqrMagnitude > 25f) velHoriz.Normalize();
                else velHoriz = acFwdHoriz;

                float rwNoseErrDeg = hasRunway ? Vector3.SignedAngle(rwFwd, acFwdHoriz, Vector3.up) : float.NaN;
                float rwTrackErrDeg = hasRunway ? Vector3.SignedAngle(rwFwd, velHoriz, Vector3.up) : float.NaN;

                // In Turning_to_Final, once native reached final intercept while still laterally offset, curve smoothly
                // onto the extended centerline ahead instead of flying diagonally at the touchdown point.
                if (mode == IL76AiLandingLogic.ModeTurningToFinal && hasRunway && ReachedFinalField != null && ReachedFinalField(land)
                    && alongM < -1000f && Math.Abs(crossM) > 100f)
                {
                    float sAim = Math.Min(-500f, alongM + IL76AiLandingLogic.Clamp(-alongM * 0.45f, 800f, 2000f));
                    GlobalPosition clAim = td + rwFwd * sAim;
                    clAim.y = tdAltY + Math.Max(0f, -sAim) * IL76AiLandingLogic.GlideslopeSlope;
                    destination = clAim;
                }

                Vector3 destDelta = destination - posG;
                Vector3 destHoriz = new Vector3(destDelta.x, 0f, destDelta.z);
                float destHorizDist = destHoriz.magnitude;

                Vector3 refVec = (aimVelocity && radarAlt > 0.5f && rb.linearVelocity.sqrMagnitude > 100f) ? rb.linearVelocity : tf.forward;
                Vector3 refHoriz = new Vector3(refVec.x, 0f, refVec.z);
                if (refHoriz.sqrMagnitude < 1e-4f) refHoriz = acFwdHoriz;
                refHoriz.Normalize();

                Vector3 destHorizDir = destHorizDist > 0.5f ? destHoriz / destHorizDist : refHoriz;
                float hdgErrDeg = Vector3.SignedAngle(refHoriz, destHorizDir, Vector3.up);

                // Critically damped L1 localizer on ground track during Stabilized_Approach (automatic crosswind crab, zero S-turns).
                bool useFinalLocalizer = mode == IL76AiLandingLogic.ModeStabilizedApproach && hasRunway && alongM < runwayLenM * 0.8f;
                if (useFinalLocalizer)
                {
                    hdgErrDeg = IL76AiLandingLogic.ComputeFinalLocalizerHeadingErrDeg(alongM, crossM, rwTrackErrDeg);
                }

                // Multi-sample terrain ahead (cached every 0.20 s, ASL metres) for pattern / final turn / go-around.
                float terrainUrgency = 0f;
                bool checkTerrain = mode != IL76AiLandingLogic.ModeTouchedDown && mode != IL76AiLandingLogic.ModeStabilizedApproach;
                if (checkTerrain)
                {
                    var tw = ap.GetTerrainWarningSystem();
                    if (tw != null)
                    {
                        tw.CheckTerrain(a, a.maxRadius);
                        terrainUrgency = tw.Urgency;
                    }
                    Vector3 sampleDir = Vector3.RotateTowards(refHoriz, destHorizDir, 0.35f, 0f).normalized;
                    RefreshTerrainSamples(a, refHoriz, sampleDir, bankDeg, airspeed);
                }

                bool nearPullup = IL76AiLandingLogic.NeedsTerrainPullup(
                    mode, ignoreCollisions, currentAltY, radarAlt, verticalSpeed,
                    terrainSampled ? cachedNearGroundY : float.NaN, terrainUrgency, destHorizDist);

                // fix013 D: latched pull-up (far arc samples / saturated follow-terrain vsCmd / near trigger), held until clear
                float nowAim = Time.time;
                float aimDt = lastAimTime >= 0f ? IL76AiLandingLogic.Clamp(nowAim - lastAimTime, 0f, 0.1f) : 0f;
                lastAimTime = nowAim;
                bool latchAllowed = IL76AiLandingLogic.PullupLatchAllowed(mode, ignoreCollisions, radarAlt, destHorizDist);
                bool farTrigger = false, farClear = true;
                if (latchAllowed && terrainSampled)
                {
                    for (int i = 0; i < ArcSampleDistances.Length; i++)
                    {
                        float need = IL76AiLandingLogic.FarClimbNeed(currentAltY, verticalSpeed, airspeed, cachedArcGroundY[i], ArcSampleDistances[i]);
                        if (!IL76AiLandingLogic.Finite(need)) continue;
                        if (need > IL76AiLandingLogic.FarPullupGradient) farTrigger = true;
                        if (need >= IL76AiLandingLogic.FarPullupReleaseGradient) farClear = false;
                    }
                }
                bool vsCapTrigger = false;
                if (latchAllowed && followTerrain && terrainSampled)
                {
                    float vsCmdFt = IL76AiLandingLogic.FollowTerrainVsCmd(mode, currentAltY, airspeed, altitudeHold, cachedMaxGroundY, vRef);
                    if (IL76AiLandingLogic.VsCapTerrainDriven(vsCmdFt, cachedMaxGroundY, currentAltY - radarAlt, currentAltY)) vsCapSeconds += aimDt;
                    else vsCapSeconds = 0f;
                    vsCapTrigger = vsCapSeconds >= IL76AiLandingLogic.VsCapHoldSec;
                }
                else vsCapSeconds = 0f;
                bool wasLatched = pullupLatched;
                pullupLatched = IL76AiLandingLogic.NextPullupLatch(latchAllowed, wasLatched, nowAim - pullupLatchStart,
                    nearPullup, farTrigger, vsCapTrigger, farClear && !nearPullup);
                if (pullupLatched && !wasLatched)
                {
                    pullupLatchStart = nowAim;
                    PullupLatches++;
                    LastPullupTrigger = nearPullup ? "near" : farTrigger ? "far" : "vscap";
                    IL76Log.Info("AI landing assist (fix013): terrain pull-up LATCHED on " + owner.DisplayName + " (" + LastPullupTrigger + ", " + LastModeName +
                        ", radarAlt " + F(radarAlt) + " m, IAS " + F(airspeed) + " m/s, arc ground " + F(cachedArcGroundY[0]) + "/" + F(cachedArcGroundY[1]) + " m).");
                }
                else if (wasLatched && !pullupLatched)
                    IL76Log.Info("AI landing assist (fix013): terrain pull-up released on " + owner.DisplayName + " after " + F(nowAim - pullupLatchStart) +
                        " s (radarAlt " + F(radarAlt) + " m, IAS " + F(airspeed) + " m/s).");
                // the close-in Turning_to_Final pull-up (inside 2.4 km) keeps the 0.1.2 law: 12 deg bank cap, proportional pull
                bool pullup = pullupLatched || nearPullup;
                bool fullPullup = pullupLatched;

                float maxBank = IL76AiLandingLogic.MaxBankDeg(mode, radarAlt, airspeed, bankAllowed, pullup, fullPullup);
                if (maxBank < bankAllowed) { BankCaps++; TotalBankCaps++; }

                float gammaCmd = useFinalLocalizer
                    ? IL76AiLandingLogic.ComputeFinalGlideslopeGammaDeg(currentAltY, radarAlt, airspeed, alongM, tdAltY)
                    : IL76AiLandingLogic.ComputeDesiredGammaDeg(
                        mode, currentAltY, radarAlt, airspeed, verticalSpeed,
                        destination.y, destHorizDist, followTerrain, altitudeHold,
                        terrainSampled ? cachedMaxGroundY : 0f,
                        terrainSampled ? cachedNearGroundY : float.NaN,
                        pullup, vRef);

                bool noseOnGround = false;
                if (mode == IL76AiLandingLogic.ModeTouchedDown)
                    ReadWheelContact(a, out _, out noseOnGround);

                inputs.roll = IL76AiLandingLogic.ComputeRollPreFilter(hdgErrDeg, bankDeg, rollRateDegS, maxBank, useFinalLocalizer);
                inputs.pitch = IL76AiLandingLogic.ComputePitchPreFilter(
                    mode, gammaCmd, gammaDeg, pitchDeg, pitchRateDegS, bankDeg, aoaDeg, airspeed, radarAlt, pullup,
                    noseOnGround, verticalSpeed, FbwRateGain(a, airspeed), fullPullup);
                inputs.yaw = IL76AiLandingLogic.ComputeYawPreFilter(mode, hdgErrDeg, betaDeg, yawRateDegS, radarAlt, runwayAlign);

                // Run native FBW / ControlsFilter (preserves IL76PropTorqueTrim and QA input telemetry hooks).
                a.FilterInputs();

                // Post-filter low-speed approach/final-turn/go-around roll assist & gentle Final flare decrab.
                if (mode == IL76AiLandingLogic.ModeStabilizedApproach || mode == IL76AiLandingLogic.ModeTurningToFinal || mode == IL76AiLandingLogic.ModeAbortingLanding)
                {
                    float targetBank = IL76AiLandingLogic.ComputeTargetBankDeg(hdgErrDeg, maxBank, useFinalLocalizer);
                    inputs.roll = IL76AiLandingLogic.ComputeApproachRollPostFilter(inputs.roll, targetBank, bankDeg, rollRateDegS, airspeed);
                    if (mode == IL76AiLandingLogic.ModeStabilizedApproach && hasRunway)
                    {
                        inputs.yaw = IL76AiLandingLogic.ComputeFinalDecrabYawPostFilter(inputs.yaw, radarAlt, rwNoseErrDeg, yawRateDegS);
                        if (radarAlt < IL76AiLandingLogic.FlareStartAltM) { FlareSteps++; TotalFlareSteps++; }
                    }
                }
                // Post-filter wings-level roll hold & speed-scaled centerline yaw steering during Touched_Down rollout.
                else if (mode == IL76AiLandingLogic.ModeTouchedDown)
                {
                    inputs.roll = IL76AiLandingLogic.ComputeTouchdownRollPostFilter(bankDeg, rollRateDegS);
                    if (hasRunway)
                    {
                        float tog = TimeOnGroundField != null ? TimeOnGroundField(land) : 0f;
                        Transform exitTf = RunwayExitField != null ? RunwayExitField(land) : null;
                        bool exitActive = exitTf != null && tog >= 2.0f && a.speed <= 22f;
                        float exitHdgErr = hdgErrDeg;
                        if (exitActive)
                        {
                            Vector3 toExit = exitTf.GlobalPosition() - posG;
                            Vector3 toExitH = new Vector3(toExit.x, 0f, toExit.z);
                            if (toExitH.sqrMagnitude > 1f)
                                exitHdgErr = Vector3.SignedAngle(acFwdHoriz, toExitH.normalized, Vector3.up);
                        }
                        inputs.yaw = IL76AiLandingLogic.ComputeTouchdownYawPostFilter(
                            a.speed, crossM, rwNoseErrDeg, yawRateDegS, exitActive, exitHdgErr);
                    }
                    RolloutSteps++;
                }

                LastTerrainPullup = pullup;
                if (pullup) { PullupSteps++; TotalPullupSteps++; }
                return false;
            }
            catch (Exception e)
            {
                Fail(e);
                return true;
            }
        }

        /// <summary>Called from AIPilotLandingState.JoinPattern(checkMode=true) Postfix: defers premature Joining_Pattern -> Turning_to_Final while IAS &gt; 142 m/s.</summary>
        internal void AfterJoinPatternCheck(AIPilotLandingState land)
        {
            if (Failed || !IL76Plugin.On(Switch) || land == null) return;
            var a = Aircraft;
            if (!IsOwnedAi(a) || owner.Mode == IL76SimMode.Preview) return;
            try
            {
                float ias = Airspeed(a);
                if (ReadMode(land) == IL76AiLandingLogic.ModeTurningToFinal && IL76AiLandingLogic.ShouldDeferFinalTurn(ias))
                {
                    SwitchLandingMode(land, ModeJoiningPatternArgs, true);
                    IL76Log.WarnOnce("ailand:deferfinal", "AI landing assist (D75): holding Joining_Pattern on " + owner.DisplayName +
                        " until speed drops <= 142 m/s (IAS " + F(ias) + " m/s).");
                }
            }
            catch (Exception e) { Fail(e); }
        }

        /// <summary>Called from AIPilotLandingState.FixedUpdateState Postfix: corridor gate, main-wheel touchdown switch, unstabilized recycle,
        /// early gear deploy, authoritative landing throttle, and progressive rollout braking.</summary>
        internal void OnLandingFixedUpdate(AIPilotLandingState state)
        {
            if (Failed || !IL76Plugin.On(Switch) || state == null) return;
            var a = Aircraft;
            if (!IsOwnedAi(a) || owner.Mode == IL76SimMode.Preview) return;

            try
            {
                var inputs = a.GetInputs();
                if (inputs == null) return;

                int mode = ReadMode(state);
                if (mode != IL76AiLandingLogic.ModeTouchedDown) loggedTouchdown = false;

                IL76AiLandingLogic.ApproachSpeedFactor = a.simplePhysics ? IL76AiLandingLogic.CleanWingFactor : 1f;
                bool hasRunway = TryReadRunwayGeometry(
                    state, a, out var runway, out GlobalPosition td, out Vector3 rwFwd, out _,
                    out float alongM, out float crossM, out float remRunwayM, out float runwayLenM, out float tdAltY);

                var level = NetworkSceneSingleton<LevelInfo>.i;
                Vector3 wind = level != null ? level.GetWind(a.GlobalPosition()) : Vector3.zero;
                Vector3 airVel = a.rb.linearVelocity - wind;
                float airspeed = airVel.magnitude;
                Vector3 localVel = a.transform.InverseTransformDirection(airVel);
                float aoaDeg = IL76AiLandingLogic.AoaDeg(localVel.y, localVel.z);
                float vLand = AdjustedSpeedField != null ? AdjustedSpeedField(state) : 88f;
                float vRef = IL76AiLandingLogic.SafeLandingSpeed(vLand);
                float tdTime = TouchdownTimeField != null ? TouchdownTimeField(state) : 30f;

                Vector3 acFwdHoriz = new Vector3(a.transform.forward.x, 0f, a.transform.forward.z);
                if (acFwdHoriz.sqrMagnitude > 1e-4f) acFwdHoriz.Normalize();
                Vector3 velHoriz = new Vector3(a.rb.linearVelocity.x, 0f, a.rb.linearVelocity.z);
                if (velHoriz.sqrMagnitude > 25f) velHoriz.Normalize();
                else velHoriz = acFwdHoriz;
                float rwTrackErrDeg = hasRunway && velHoriz.sqrMagnitude > 0.5f
                    ? Vector3.SignedAngle(rwFwd, velHoriz, Vector3.up)
                    : 0f;

                // 1) Joining_Pattern: capture Turning_to_Final cleanly when already aligned in corridor at safe speed.
                if (mode == IL76AiLandingLogic.ModeJoiningPattern && hasRunway
                    && IL76AiLandingLogic.ShouldCaptureFinalTurnFromPattern(alongM, crossM, rwTrackErrDeg, a.radarAlt, airspeed, vRef))
                {
                    SwitchLandingMode(state, ModeTurningToFinalArgs, false);
                    if (ReachedFinalField != null && -alongM < 9000f) ReachedFinalField(state) = true;
                    mode = IL76AiLandingLogic.ModeTurningToFinal;
                    IL76Log.Info("AI landing assist (D75): captured Turning_to_Final on " + owner.DisplayName +
                        " (along " + F(alongM) + " m, cross " + F(crossM) + " m, trkErr " + F(rwTrackErrDeg) + " deg, IAS " + F(airspeed) + " m/s).");
                }

                // 2) Gate premature Turning_to_Final -> Stabilized_Approach transitions (native only checks < 10 deg to touchdownPoint).
                if (mode == IL76AiLandingLogic.ModeStabilizedApproach && hasRunway
                    && prevLandingMode == IL76AiLandingLogic.ModeTurningToFinal
                    && !IL76AiLandingLogic.IsInStabilizedCorridor(alongM, crossM, rwTrackErrDeg, airspeed, vRef))
                {
                    if (alongM < -2400f && Math.Abs(crossM) < 1400f && airspeed <= vRef + 40f)
                    {
                        SwitchLandingMode(state, ModeTurningToFinalArgs, false);
                        if (AlignedTimeField != null) AlignedTimeField(state) = 0f;
                        mode = IL76AiLandingLogic.ModeTurningToFinal;
                    }
                    else
                    {
                        bool lowAbort = a.radarAlt < 90f;
                        SwitchLandingMode(state, lowAbort ? ModeAbortingArgs : ModeJoiningPatternArgs, true);
                        ApproachRecycles++;
                        TotalApproachRecycles++;
                        IL76Log.Info("AI landing assist (D75): recycled off-corridor final entry -> " + (lowAbort ? "Aborting_Landing" : "Joining_Pattern") +
                            " on " + owner.DisplayName + " (along " + F(alongM) + " m, cross " + F(crossM) + " m, trkErr " + F(rwTrackErrDeg) + " deg, IAS " + F(airspeed) + " m/s).");
                        mode = lowAbort ? IL76AiLandingLogic.ModeAbortingLanding : IL76AiLandingLogic.ModeJoiningPattern;
                    }
                }

                // 3) Stabilized_Approach: main-wheel WeightOnWheel touchdown switch + unstabilized approach safety net.
                if (mode == IL76AiLandingLogic.ModeStabilizedApproach)
                {
                    ReadWheelContact(a, out bool mainOnGround, out _);
                    strayTime = mainOnGround ? strayTime + Time.fixedDeltaTime : 0f;
                    // Well short of the strip the switch below refuses: half a second of wheel contact ends the flight there too, so that it brakes.
                    if (hasRunway && (strayTime > 0.5f || IL76AiLandingLogic.ShouldSwitchTouchedDown(mainOnGround, a.radarAlt, alongM, airspeed, vRef)))
                    {
                        SwitchLandingMode(state, ModeTouchedDownArgs, false);
                        strayTime = 0f;
                        TouchdownSwitches++;
                        TotalTouchdownSwitches++;
                        mode = IL76AiLandingLogic.ModeTouchedDown;
                        if (!loggedTouchdown)
                        {
                            loggedTouchdown = true;
                            IL76Log.Info("AI landing assist (D75): switched to Touched_Down on main-wheel contact on " + owner.DisplayName +
                                " (radarAlt " + F(a.radarAlt) + " m, IAS " + F(airspeed) + " m/s, along " + F(alongM) + " m, cross " + F(crossM) + " m).");
                        }
                    }
                    else if (hasRunway)
                    {
                        float heightAboveTd = a.GlobalPosition().y - tdAltY;
                        int recycle = IL76AiLandingLogic.ShouldRecycleUnstabilized(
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
                            IL76Log.Info("AI landing assist (D75): recycled unstabilized approach -> " + (lowAbort ? "Aborting_Landing" : "Joining_Pattern") +
                                " on " + owner.DisplayName + " (along " + F(alongM) + " m, cross " + F(crossM) + " m, rAlt " + F(a.radarAlt) + " m, IAS " + F(airspeed) + " m/s).");
                            mode = lowAbort ? IL76AiLandingLogic.ModeAbortingLanding : IL76AiLandingLogic.ModeJoiningPattern;
                        }
                    }
                }

                prevLandingMode = mode;
                LastMode = mode;
                LastModeName = IL76AiLandingLogic.ModeName(mode);

                // 4) Touched_Down: progressive rollout braking + smooth exit-taxi speed handoff.
                if (mode == IL76AiLandingLogic.ModeTouchedDown)
                {
                    ReadWheelContact(a, out _, out bool noseOnGround);
                    float tog = TimeOnGroundField != null ? TimeOnGroundField(state) : 0f;
                    bool stray = hasRunway && IL76AiLandingLogic.OffRunway(crossM, alongM, remRunwayM, runway.Runway.GetWidth());
                    if (stray) IL76Log.WarnOnce("ailand:stray", "AI landing assist: " + owner.DisplayName + " has its wheels down off the runway (along " + F(alongM) + " m, cross " + F(crossM) + " m); braking to a stop.");
                    bool hasExit = !stray && RunwayExitField != null && RunwayExitField(state) != null;
                    IL76AiLandingLogic.ComputeTouchdownBrakeThrottle(
                        a.speed, tog, noseOnGround, hasExit, hasRunway ? remRunwayM : 500f,
                        inputs.throttle, inputs.brake, out float thr, out float brk);
                    inputs.throttle = thr;
                    inputs.brake = brk;
                    return;
                }

                if (mode == IL76AiLandingLogic.ModeAbortingLanding)
                {
                    inputs.throttle = 1.0f;
                    inputs.brake = 0f;
                    return;
                }

                if (!hasRunway) return;

                float dist = FastMath.Distance(td, a.GlobalPosition());
                if (a.gearState == LandingGear.GearState.LockedRetracted
                    && IL76AiLandingLogic.ShouldDeployGearEarly(mode, true, dist, airspeed, a.radarAlt))
                {
                    a.SetGear(deployed: true);
                    EarlyGearDeployed = true;
                    TotalEarlyGearCalls++;
                    IL76Log.Info("AI landing assist (D75): early gear deploy on " + owner.DisplayName +
                        " (" + LastModeName + ", dist " + F(dist) + " m, IAS " + F(airspeed) + " m/s, radarAlt " + F(a.radarAlt) + " m).");
                }

                // Authoritative landing throttle schedule (overrides JoinPattern / FinalTurn / StabilizedApproach native writes).
                float newThr = IL76AiLandingLogic.AdjustThrottle(
                    mode, inputs.throttle, airspeed, a.radarAlt, vLand, dist, tdTime, LastTerrainPullup, aoaDeg);
                if (Math.Abs(newThr - inputs.throttle) > 1e-4f)
                {
                    inputs.throttle = newThr;
                    ThrottleFloorSteps++;
                }
            }
            catch (Exception e) { Fail(e); }
        }

        // The native state hands authority to taxi just because a selected exit is nearby, even at landing speed: seen in flight at 58 to 78 m/s,
        // the aircraft then left the runway. Keep the exit away from it until the rollout controller is ready to turn.
        internal void BeforeLandingStep(AIPilotLandingState state)
        {
            if (Failed || !IL76Plugin.On(Switch) || RunwayExitField == null || !IsOwnedAi(Aircraft)
                || owner.Mode == IL76SimMode.Preview || ReadMode(state) != IL76AiLandingLogic.ModeTouchedDown) return;
            float speed = Aircraft.speed;
            if (speed > IL76AiLandingLogic.ExitSpeed) { RunwayExitField(state) = null; return; }
            // The game looks for an exit every two seconds only and taxis without one below 15 m/s, but then it leaves the aircraft on the landing list of the runway.
            if (speed <= 15f || RunwayExitField(state) != null || RunwayUsageField == null) return;
            var usage = RunwayUsageField(state);
            if (usage.Runway != null && usage.Runway.AircraftOnRunway(Aircraft))
                usage.Runway.TryGetExitTaxiPoint(Aircraft.transform, speed, out RunwayExitField(state));
        }

        /// <summary>Called from Aircraft.SetGear(bool) Prefix for owned AI Il-76: defers overspeed gear/flap deployment during landing.</summary>
        internal bool AllowSetGear(bool deployed)
        {
            if (Failed || !IL76Plugin.On(Switch) || !deployed) return true;
            var a = Aircraft;
            if (!IsOwnedAi(a) || owner.Mode == IL76SimMode.Preview) return true;
            var land = ActiveLandingState(a);
            if (land == null) return true;
            int mode = ReadMode(land);
            float ias = Airspeed(a);
            if (IL76AiLandingLogic.ShouldDeferGearDeploy(mode, true, ias, a.radarAlt))
            {
                IL76Log.WarnOnce("ailand:geardefer", "AI landing assist (D75): deferring overspeed gear/flap deploy on " + owner.DisplayName +
                    " (IAS " + F(ias) + " m/s > 128 m/s, radarAlt " + F(a.radarAlt) + " m).");
                return false;
            }
            return true;
        }

        static float Airspeed(Aircraft a)
        {
            var rb = a != null ? a.rb : null;
            if (rb == null) return 0f;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 wind = level != null ? level.GetWind(a.transform.GlobalPosition()) : Vector3.zero;
            return (rb.linearVelocity - wind).magnitude;
        }

        protected internal override void OnModeChanged(IL76SimMode previous, IL76SimMode current)
        {
            if (current == IL76SimMode.Local)
            {
                gearsScanned = false;
                // Coming near the camera in the middle of an approach must not lose the mode before: the corridor gate would be skipped once.
                if (previous != IL76SimMode.Remote)
                {
                    prevLandingMode = IL76AiLandingLogic.ModeUnknown;
                    loggedTouchdown = false;
                }
                terrainSampled = false;
            }
        }

        protected override void RestoreNative() { episodeLogged = false; }
        protected override void ReleaseOnTeardown() { episodeLogged = false; }
    }

    /// <summary>AutopilotPlane.AutoAim Prefix + Finalizer: guards against rear-facing tail turret aim inversion across all AI states,
    /// and replaces native AutoAim during AIPilotLandingState with the dedicated Il-76 heavy-bomber landing autopilot.</summary>
    [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim))]
    static class IL76Patch_AiLandingAutoAim
    {
        static bool Prepare()
        {
            IL76AiLandingAssist.EnsureInitialized();
            return true;
        }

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
            Vector3 targetVel,
            out WeaponStation __state)
        {
            __state = null;
            if (__instance == null) return true;
            var a = __instance.aircraft;
            if (a == null || a.Player != null) return true;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, IL76Names.DefinitionKey, StringComparison.Ordinal)) return true;
            try
            {
                var assist = IL76AircraftController.Get(a)?.AiLandingAssist;
                if (assist == null) return true;
                return assist.HandleAutoAim(
                    __instance, a, toDestination, aimVelocity, ignoreCollisions, runwayAlign,
                    bankAllowed, followTerrain, altitudeHold, out __state);
            }
            catch (Exception e)
            {
                IL76Log.WarnOnce("ailand:autoaim", "AI landing AutoAim prefix failed; native kept: " + e.Message);
                return true;
            }
        }

        static void Finalizer(AutopilotPlane __instance, WeaponStation __state)
        {
            if (__state == null || __instance == null) return;
            var a = __instance.aircraft;
            if (a != null && a.weaponManager != null) a.weaponManager.currentWeaponStation = __state;
        }
    }

    /// <summary>AIPilotLandingState.FixedUpdateState Postfix: corridor gate, main-wheel touchdown switch, unstabilized recycle, early gear,
    /// authoritative landing throttle, and progressive rollout braking.</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState))]
    static class IL76Patch_AiLandingFixedUpdate
    {
        static bool Prepare()
        {
            IL76AiLandingAssist.EnsureInitialized();
            return true;
        }

        static void Prefix(AIPilotLandingState __instance, Pilot pilot)
        {
            if (__instance == null || pilot == null || pilot.currentState != __instance) return;
            var a = pilot.aircraft;
            if (a == null || a.Player != null || !IL76Plugin.IsOwned(a)) return;
            try { IL76AircraftController.Get(a)?.AiLandingAssist?.BeforeLandingStep(__instance); }
            catch (Exception e) { IL76Log.WarnOnce("ailand:rollout", "AI rollout check failed; native kept: " + e.Message); }
        }

        static void Postfix(AIPilotLandingState __instance, Pilot pilot)
        {
            if (__instance == null || pilot == null || pilot.currentState != __instance) return;
            var a = pilot.aircraft;
            if (a == null || a.Player != null) return;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, IL76Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { IL76AircraftController.Get(a)?.AiLandingAssist?.OnLandingFixedUpdate(__instance); }
            catch (Exception e) { IL76Log.WarnOnce("ailand:fixed", "AI landing FixedUpdate postfix failed; native kept: " + e.Message); }
        }
    }

    /// <summary>AIPilotLandingState.JoinPattern Postfix: defers overspeed (&gt; 142 m/s) Joining_Pattern -> Turning_to_Final handoff.</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), "JoinPattern")]
    static class IL76Patch_AiLandingJoinPattern
    {
        static bool Prepare()
        {
            IL76AiLandingAssist.EnsureInitialized();
            return true;
        }

        static void Postfix(AIPilotLandingState __instance, bool checkMode)
        {
            if (!checkMode || __instance == null) return;
            var a = IL76AiLandingAssist.AircraftOf(__instance);
            if (a == null || a.Player != null) return;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, IL76Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { IL76AircraftController.Get(a)?.AiLandingAssist?.AfterJoinPatternCheck(__instance); }
            catch (Exception e) { IL76Log.WarnOnce("ailand:joinpat", "AI landing JoinPattern postfix failed; native kept: " + e.Message); }
        }
    }

    /// <summary>Aircraft.SetGear(bool) Prefix: defers overspeed gear/flap deployment during AI landing so flaps never tear above 128 m/s.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetGear), new[] { typeof(bool) })]
    static class IL76Patch_AiLandingSetGear
    {
        static bool Prepare()
        {
            IL76AiLandingAssist.EnsureInitialized();
            return true;
        }

        static bool Prefix(Aircraft __instance, bool deployed)
        {
            if (!deployed || __instance == null || __instance.Player != null) return true;
            var def = __instance.definition;
            if (def == null || !string.Equals(def.jsonKey, IL76Names.DefinitionKey, StringComparison.Ordinal)) return true;
            try
            {
                var assist = IL76AircraftController.Get(__instance)?.AiLandingAssist;
                return assist == null || assist.AllowSetGear(true);
            }
            catch (Exception e)
            {
                IL76Log.WarnOnce("ailand:setgear", "AI landing SetGear prefix failed; native kept: " + e.Message);
                return true;
            }
        }
    }
}
