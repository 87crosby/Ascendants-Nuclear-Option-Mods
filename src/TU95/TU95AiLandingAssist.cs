// TU95AiLandingAssist (D74 -> D75, 0.1.4): full heavy-bomber AI landing flight guard for the Tu-95MS while keeping
// player aircraft and all non-Tu-95 aircraft 100 % native.
//
// Strictly gated on TU95Plugin.IsOwned(a) && a.LocalSim && a.Player == null && [Features] AiLandingAssist:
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

namespace TU95Runtime
{
    public sealed class TU95AiLandingAssist : TU95Feature
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        static readonly AccessTools.FieldRef<Autopilot, Autopilot.ExclusionZoneChecker> ExclusionZoneField =
            TU95Reflect.Field<Autopilot, Autopilot.ExclusionZoneChecker>("exclusionZoneChecker");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Airbase.Runway.RunwayUsage> RunwayUsageField =
            TU95Reflect.Field<AIPilotLandingState, Airbase.Runway.RunwayUsage>("runwayUsage");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> AdjustedSpeedField =
            TU95Reflect.Field<AIPilotLandingState, float>("adjustedLandingSpeed");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> TouchdownTimeField =
            TU95Reflect.Field<AIPilotLandingState, float>("touchdownTime");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> TimeOnGroundField =
            TU95Reflect.Field<AIPilotLandingState, float>("timeOnGround");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> AlignedTimeField =
            TU95Reflect.Field<AIPilotLandingState, float>("alignedTime");
        static readonly AccessTools.FieldRef<AIPilotLandingState, bool> ReachedFinalField =
            TU95Reflect.Field<AIPilotLandingState, bool>("reachedFinal");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Vector3> GlideslopeCorrectionField =
            TU95Reflect.Field<AIPilotLandingState, Vector3>("glideslopeCorrection");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Transform> RunwayExitField =
            TU95Reflect.Field<AIPilotLandingState, Transform>("runwayExitPoint");
        static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> BaseStateAircraftField =
            TU95Reflect.Field<PilotBaseState, Aircraft>("aircraft");
        static readonly AccessTools.FieldRef<LandingGear, bool> GearBrakedField =
            TU95Reflect.Field<LandingGear, bool>("braked");
        static readonly AccessTools.FieldRef<LandingGear, bool> GearSteeringField =
            TU95Reflect.Field<LandingGear, bool>("steering");

        static readonly Func<AIPilotLandingState, int> LandingModeGetter = BuildLandingModeGetter();
        static readonly MethodInfo SwitchModeMethod = AccessTools.Method(typeof(AIPilotLandingState), "SwitchMode");
        static readonly object[] ModeJoiningPatternArgs = BuildModeArgs(TU95AiLandingLogic.ModeJoiningPattern);
        static readonly object[] ModeTurningToFinalArgs = BuildModeArgs(TU95AiLandingLogic.ModeTurningToFinal);
        static readonly object[] ModeTouchedDownArgs = BuildModeArgs(TU95AiLandingLogic.ModeTouchedDown);
        static readonly object[] ModeAbortingArgs = BuildModeArgs(TU95AiLandingLogic.ModeAbortingLanding);

        const float TerrainSampleInterval = 0.20f;
        const float WheelContactThreshold = 0.01f;
        static readonly float[] SampleDistances = { 0f, 250f, 600f, 1100f, 1700f };

        // ---- session totals (QA reflection) ------------------------------------------------------------------------------
        public static long TotalRearGunGuards { get; private set; }
        public static long TotalBankCaps { get; private set; }
        public static long TotalFlareSteps { get; private set; }
        public static long TotalEarlyGearCalls { get; private set; }
        public static long TotalTouchdownSwitches { get; private set; }
        public static long TotalApproachRecycles { get; private set; }
        public static long TotalPullupSteps { get; private set; }

        // ---- per-aircraft telemetry (QA reflection) ----------------------------------------------------------------------
        public long RearGunGuards { get; private set; }
        public long BankCaps { get; private set; }
        public long FlareSteps { get; private set; }
        public long RolloutSteps { get; private set; }
        public long ThrottleFloorSteps { get; private set; }
        public long PullupSteps { get; private set; }
        public long TouchdownSwitches { get; private set; }
        public long ApproachRecycles { get; private set; }
        public int LastMode { get; private set; } = TU95AiLandingLogic.ModeUnknown;
        public string LastModeName { get; private set; } = "Unknown";
        public bool EarlyGearDeployed { get; private set; }
        public bool LastTerrainPullup { get; private set; }

        readonly List<LandingGear> mainGears = new List<LandingGear>(2);
        readonly List<LandingGear> noseGears = new List<LandingGear>(1);
        bool gearsScanned;
        float lastTerrainSampleTime = -999f;
        float cachedNearGroundY;
        float cachedMaxGroundY;
        bool terrainSampled;
        bool departureClimb;
        bool episodeLogged;
        bool rearGunLogged;
        bool loggedTouchdown;
        int prevLandingMode = TU95AiLandingLogic.ModeUnknown;
        float strayTime;          // main wheels down while the native state still says approach

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = TU95Plugin.BindSwitch("Features", "AiLandingAssist", true,
                "Tu-95 AI only (D74/D75): guards rear-facing tail turret aim inversion across all AI states, adds multi-sample terrain avoidance, " +
                "altitude/speed-scaled bank caps, L1 localizer + 3.2 deg glideslope + exponential flare (<= 6.8 deg), corridor recycle/go-around, " +
                "main-wheel touchdown detection, and speed-scaled centerline rollout steering. Player aircraft and all non-Tu-95 aircraft stay 100 % native.");
        }

        static Func<AIPilotLandingState, int> BuildLandingModeGetter()
        {
            try
            {
                FieldInfo fi = AccessTools.Field(typeof(AIPilotLandingState), "landingMode");
                if (fi == null || !fi.FieldType.IsEnum || Enum.GetUnderlyingType(fi.FieldType) != typeof(int))
                {
                    TU95Log.WarnOnce("ailand:modefield", "native member AIPilotLandingState.landingMode (int enum) not found; AI landing assist mode checks stay native.");
                    return null;
                }
                var dm = new DynamicMethod("TU95_GetLandingMode", typeof(int), new[] { typeof(AIPilotLandingState) }, typeof(AIPilotLandingState), true);
                var il = dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, fi);
                il.Emit(OpCodes.Ret);
                return (Func<AIPilotLandingState, int>)dm.CreateDelegate(typeof(Func<AIPilotLandingState, int>));
            }
            catch (Exception e)
            {
                TU95Log.WarnOnce("ailand:modegetter", "building AIPilotLandingState.landingMode getter failed: " + e.Message);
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

        public TU95AiLandingAssist(TU95AircraftController owner) : base(owner, "AiLandingAssist") { EnsureInitialized(); }

        public override bool Enabled => owner.Mode == TU95SimMode.Local;

        static string F(float v) => float.IsNaN(v) ? "NaN" : v.ToString("0.##", CultureInfo.InvariantCulture);

        internal static bool IsOwnedAi(Aircraft a) =>
            a != null && TU95Plugin.IsOwned(a) && a.LocalSim && a.Player == null && !a.disabled && a.rb != null;

        internal static AIPilotLandingState ActiveLandingState(Aircraft a)
        {
            if (a == null) return null;
            var pilots = a.pilots;
            if (pilots == null || pilots.Length == 0 || pilots[0] == null) return null;
            return pilots[0].currentState as AIPilotLandingState;
        }

        internal static int ReadMode(AIPilotLandingState state)
        {
            if (state == null) return TU95AiLandingLogic.ModeUnknown;
            if (LandingModeGetter != null) return LandingModeGetter(state);
            string label = state.stateDisplayName;
            if (label == "Joining Pattern") return TU95AiLandingLogic.ModeJoiningPattern;
            if (label == "Turning to Final") return TU95AiLandingLogic.ModeTurningToFinal;
            if (label == "Stabilized Approach") return TU95AiLandingLogic.ModeStabilizedApproach;
            if (label == "Vertical Touchdown") return TU95AiLandingLogic.ModeVerticalTouchdown;
            if (label == "Touched Down") return TU95AiLandingLogic.ModeTouchedDown;
            if (label == "Aborting Landing") return TU95AiLandingLogic.ModeAbortingLanding;
            return TU95AiLandingLogic.ModeUnknown;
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

        void RefreshTerrainSamples(Aircraft a, Vector3 forwardHoriz, Vector3 turnHoriz)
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

        void GuardRearFacingGun(Aircraft a, bool aimVelocity, out WeaponStation savedStation)
        {
            savedStation = null;
            if (aimVelocity) return;
            var wm = a.weaponManager;
            var ws = wm != null ? wm.currentWeaponStation : null;
            if (ws == null || ws.WeaponInfo == null || !ws.WeaponInfo.gun || ws.Weapons == null || ws.Weapons.Count == 0) return;

            Vector3 acFwd = a.transform.forward;
            float dotSum = 0f;
            int count = 0;
            var list = ws.Weapons;
            for (int i = 0; i < list.Count; i++)
            {
                var w = list[i];
                if (w == null) continue;
                dotSum += Vector3.Dot(w.transform.forward, acFwd);
                count++;
            }
            if (count > 0 && TU95AiLandingLogic.IsRearFacingGunDot(dotSum / count))
            {
                savedStation = ws;
                wm.currentWeaponStation = null;
                RearGunGuards++;
                TotalRearGunGuards++;
                if (!rearGunLogged)
                {
                    rearGunLogged = true;
                    TU95Log.Info("AI landing assist (D75): guarded AutoAim against rear-facing gun station on " + owner.DisplayName +
                        " (weaponFwdDot " + F(dotSum / count) + ").");
                }
            }
        }

        /// <summary>Hold a safe climb when AI navigation takes over close to rising terrain.</summary>
        bool ProtectDeparture(Aircraft a)
        {
            // Only the airborne navigation state. Leave the runway roll,
            // taxiing, the landing state machine and player inputs alone.
            if (a.pilots == null || a.pilots.Length == 0 || a.pilots[0] == null ||
                !(a.pilots[0].currentState is AIPilotCombatModes) || a.radarAlt > 450f || a.radarAlt < 3f)
                return departureClimb = false;
            Vector3 v = a.rb.linearVelocity;
            Vector3 track = new Vector3(v.x, 0f, v.z);
            float speed = track.magnitude;
            if (speed < 65f) return departureClimb = false;
            track /= speed;
            RefreshTerrainSamples(a, track, track);
            if (!TU95AiLandingLogic.NeedsDepartureClimb(a.radarAlt, a.GlobalPosition().y, v.y,
                speed, cachedNearGroundY, cachedMaxGroundY, departureClimb)) return departureClimb = false;
            var ctl = a.GetInputs();
            if (ctl == null) return false;
            var tr = a.transform;
            Vector3 w = tr.InverseTransformDirection(a.rb.angularVelocity) * TU95AiLandingLogic.Rad2Deg;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 localAir = tr.InverseTransformDirection(v - (level != null ? level.GetWind(a.GlobalPosition()) : Vector3.zero));
            float bank = TU95AiTakeoffLogic.BankDeg(tr.right.y, tr.up.y);
            float gamma = (float)Math.Atan2(v.y, speed) * TU95AiLandingLogic.Rad2Deg;
            float climb = TU95AiLandingLogic.Lerp(4.5f, 10.5f, TU95AiLandingLogic.InverseLerp(85f, 125f, localAir.magnitude));
            ctl.pitch = TU95AiLandingLogic.ComputePitchPreFilter(TU95AiLandingLogic.ModeUnknown, climb, gamma,
                TU95AiLandingLogic.PitchDeg(tr.forward.y), -w.x, bank,
                TU95AiLandingLogic.AoaDeg(localAir.y, localAir.z), localAir.magnitude, a.radarAlt, true);
            ctl.roll = TU95AiLandingLogic.ComputeRollPreFilter(0f, bank, -w.z, 0f);
            ctl.yaw = 0f;
            ctl.throttle = 1f;
            a.FilterInputs();
            if (!departureClimb)
                TU95Log.Info("AI terrain climb on " + owner.DisplayName + " at " + F(a.radarAlt) + " m AGL.");
            departureClimb = true;
            return true;
        }

        /// <summary>Run native AutoAim unless the Tu-95 controller handled this step.</summary>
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
            if (Failed || !TU95Plugin.On(Switch) || !IsOwnedAi(a)) return true;
            if (owner.Mode == TU95SimMode.Preview || owner.Mode == TU95SimMode.None) return true;

            try
            {
                var land = ActiveLandingState(a);
                if (land == null)
                {
                    if (ProtectDeparture(a)) return false;
                    // Outside landing (takeoff/combat/transit): keep native AutoAim + L70 takeoff assist, but always guard rear-facing tail turret!
                    GuardRearFacingGun(a, aimVelocity, out savedStation);
                    if (episodeLogged)
                    {
                        TU95Log.Info("AI landing assist (D75) finished on " + owner.DisplayName +
                            ": lastMode " + LastModeName + ", rearGunGuards " + RearGunGuards + ", pullupSteps " + PullupSteps +
                            ", recycles " + ApproachRecycles + ", tdSwitches " + TouchdownSwitches +
                            ", flareSteps " + FlareSteps + ", rolloutSteps " + RolloutSteps + ".");
                        episodeLogged = false;
                        EarlyGearDeployed = false;
                        loggedTouchdown = false;
                        prevLandingMode = TU95AiLandingLogic.ModeUnknown;
                        LastMode = TU95AiLandingLogic.ModeUnknown;
                        LastModeName = "Unknown";
                    }
                    return true;
                }

                departureClimb = false;
                // Inside AIPilotLandingState: run our dedicated heavy-bomber landing AutoAim (never reads rear-facing weaponStation).
                var inputs = a.GetInputs();
                var rb = a.rb;
                var tf = a.transform;
                if (inputs == null || rb == null) return true;

                int mode = ReadMode(land);
                if (mode != LastMode)
                {
                    LastMode = mode;
                    LastModeName = TU95AiLandingLogic.ModeName(mode);
                    if (!episodeLogged)
                    {
                        episodeLogged = true;
                        TU95Log.Info("AI landing assist (D75) active on " + owner.DisplayName + " (mode " + LastModeName +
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
                float aoaDeg = TU95AiLandingLogic.AoaDeg(localVel.y, localVel.z);
                float betaDeg = (float)Math.Atan2(localVel.x, Math.Max(1.0f, localVel.z)) * TU95AiLandingLogic.Rad2Deg;

                Vector3 localW = tf.InverseTransformDirection(rb.angularVelocity) * TU95AiLandingLogic.Rad2Deg;
                float rollRateDegS = -localW.z;
                float pitchRateDegS = -localW.x;
                float yawRateDegS = localW.y;

                float bankDeg = TU95AiTakeoffLogic.BankDeg(tf.right.y, tf.up.y);
                float pitchDeg = TU95AiLandingLogic.PitchDeg(tf.forward.y);
                float gammaDeg = airspeed > 10f
                    ? (float)Math.Asin(TU95AiLandingLogic.Clamp(rb.linearVelocity.y / Math.Max(rb.linearVelocity.magnitude, 1f), -1f, 1f)) * TU95AiLandingLogic.Rad2Deg
                    : pitchDeg;

                if (!TU95AiLandingLogic.Finite(currentAltY) || !TU95AiLandingLogic.Finite(radarAlt) ||
                    !TU95AiLandingLogic.Finite(airspeed) || !TU95AiLandingLogic.Finite(bankDeg) ||
                    !TU95AiLandingLogic.Finite(pitchDeg) || !TU95AiLandingLogic.Finite(gammaDeg))
                    return true;

                TU95AiLandingLogic.ApproachSpeedFactor = a.simplePhysics ? TU95AiLandingLogic.CleanWingFactor : 1f;
                bool hasRunway = TryReadRunwayGeometry(
                    land, a, out _, out GlobalPosition td, out Vector3 rwFwd, out _,
                    out float alongM, out float crossM, out _, out float runwayLenM, out float tdAltY);
                float vRef = AdjustedSpeedField != null
                    ? TU95AiLandingLogic.SafeLandingSpeed(AdjustedSpeedField(land))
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
                if (mode == TU95AiLandingLogic.ModeTurningToFinal && hasRunway && ReachedFinalField != null && ReachedFinalField(land)
                    && alongM < -1000f && Math.Abs(crossM) > 100f)
                {
                    float sAim = Math.Min(-500f, alongM + TU95AiLandingLogic.Clamp(-alongM * 0.45f, 800f, 2000f));
                    GlobalPosition clAim = td + rwFwd * sAim;
                    clAim.y = tdAltY + Math.Max(0f, -sAim) * TU95AiLandingLogic.GlideslopeSlope;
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
                bool useFinalLocalizer = mode == TU95AiLandingLogic.ModeStabilizedApproach && hasRunway && alongM < runwayLenM * 0.8f;
                if (useFinalLocalizer)
                {
                    hdgErrDeg = TU95AiLandingLogic.ComputeFinalLocalizerHeadingErrDeg(alongM, crossM, rwTrackErrDeg);
                }

                // Multi-sample terrain ahead (cached every 0.20 s, ASL metres) for pattern / final turn / go-around.
                float terrainUrgency = 0f;
                bool checkTerrain = mode != TU95AiLandingLogic.ModeTouchedDown && mode != TU95AiLandingLogic.ModeStabilizedApproach;
                if (checkTerrain)
                {
                    var tw = ap.GetTerrainWarningSystem();
                    if (tw != null)
                    {
                        tw.CheckTerrain(a, a.maxRadius);
                        terrainUrgency = tw.Urgency;
                    }
                    Vector3 sampleDir = Vector3.RotateTowards(refHoriz, destHorizDir, 0.35f, 0f).normalized;
                    RefreshTerrainSamples(a, refHoriz, sampleDir);
                }

                bool pullup = TU95AiLandingLogic.NeedsTerrainPullup(
                    mode, ignoreCollisions, currentAltY, radarAlt, verticalSpeed,
                    terrainSampled ? cachedNearGroundY : float.NaN, terrainUrgency, destHorizDist);

                float maxBank = TU95AiLandingLogic.MaxBankDeg(mode, radarAlt, airspeed, bankAllowed, pullup);
                if (maxBank < bankAllowed) { BankCaps++; TotalBankCaps++; }

                float gammaCmd = useFinalLocalizer
                    ? TU95AiLandingLogic.ComputeFinalGlideslopeGammaDeg(currentAltY, radarAlt, airspeed, alongM, tdAltY)
                    : TU95AiLandingLogic.ComputeDesiredGammaDeg(
                        mode, currentAltY, radarAlt, airspeed, verticalSpeed,
                        destination.y, destHorizDist, followTerrain, altitudeHold,
                        terrainSampled ? cachedMaxGroundY : 0f,
                        terrainSampled ? cachedNearGroundY : float.NaN,
                        pullup, vRef);

                bool noseOnGround = false;
                if (mode == TU95AiLandingLogic.ModeTouchedDown)
                    ReadWheelContact(a, out _, out noseOnGround);

                inputs.roll = TU95AiLandingLogic.ComputeRollPreFilter(hdgErrDeg, bankDeg, rollRateDegS, maxBank, useFinalLocalizer);
                inputs.pitch = TU95AiLandingLogic.ComputePitchPreFilter(
                    mode, gammaCmd, gammaDeg, pitchDeg, pitchRateDegS, bankDeg, aoaDeg, airspeed, radarAlt, pullup,
                    noseOnGround, verticalSpeed);
                inputs.yaw = TU95AiLandingLogic.ComputeYawPreFilter(mode, hdgErrDeg, betaDeg, yawRateDegS, radarAlt, runwayAlign);

                // Run native FBW / ControlsFilter (preserves TU95PropTorqueTrim and QA input telemetry hooks).
                a.FilterInputs();

                // Post-filter low-speed approach/final-turn/go-around roll assist & gentle Final flare decrab.
                if (mode == TU95AiLandingLogic.ModeStabilizedApproach || mode == TU95AiLandingLogic.ModeTurningToFinal || mode == TU95AiLandingLogic.ModeAbortingLanding)
                {
                    float targetBank = TU95AiLandingLogic.ComputeTargetBankDeg(hdgErrDeg, maxBank, useFinalLocalizer);
                    inputs.roll = TU95AiLandingLogic.ComputeApproachRollPostFilter(inputs.roll, targetBank, bankDeg, rollRateDegS, airspeed);
                    if (mode == TU95AiLandingLogic.ModeStabilizedApproach && hasRunway)
                    {
                        inputs.yaw = TU95AiLandingLogic.ComputeFinalDecrabYawPostFilter(inputs.yaw, radarAlt, rwNoseErrDeg, yawRateDegS);
                        if (radarAlt < TU95AiLandingLogic.FlareStartAltM) { FlareSteps++; TotalFlareSteps++; }
                    }
                }
                // Post-filter wings-level roll hold & speed-scaled centerline yaw steering during Touched_Down rollout.
                else if (mode == TU95AiLandingLogic.ModeTouchedDown)
                {
                    inputs.roll = TU95AiLandingLogic.ComputeTouchdownRollPostFilter(bankDeg, rollRateDegS);
                    if (hasRunway)
                    {
                        float tog = TimeOnGroundField != null ? TimeOnGroundField(land) : 0f;
                        Transform exitTf = RunwayExitField != null ? RunwayExitField(land) : null;
                        bool exitActive = exitTf != null && tog >= 2.0f && a.speed <= TU95AiLandingLogic.ExitSpeed;
                        float exitHdgErr = hdgErrDeg;
                        if (exitActive)
                        {
                            Vector3 toExit = exitTf.GlobalPosition() - posG;
                            Vector3 toExitH = new Vector3(toExit.x, 0f, toExit.z);
                            if (toExitH.sqrMagnitude > 1f)
                                exitHdgErr = Vector3.SignedAngle(acFwdHoriz, toExitH.normalized, Vector3.up);
                        }
                        inputs.yaw = TU95AiLandingLogic.ComputeTouchdownYawPostFilter(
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
            if (Failed || !TU95Plugin.On(Switch) || land == null) return;
            var a = Aircraft;
            if (!IsOwnedAi(a) || owner.Mode == TU95SimMode.Preview) return;
            try
            {
                float ias = Airspeed(a);
                if (ReadMode(land) == TU95AiLandingLogic.ModeTurningToFinal && TU95AiLandingLogic.ShouldDeferFinalTurn(ias))
                {
                    SwitchLandingMode(land, ModeJoiningPatternArgs, true);
                    TU95Log.WarnOnce("ailand:deferfinal", "AI landing assist (D75): holding Joining_Pattern on " + owner.DisplayName +
                        " until speed drops <= 142 m/s (IAS " + F(ias) + " m/s).");
                }
            }
            catch (Exception e) { Fail(e); }
        }

        /// <summary>Called from AIPilotLandingState.FixedUpdateState Postfix: corridor gate, main-wheel touchdown switch, unstabilized recycle,
        /// early gear deploy, authoritative landing throttle, and progressive rollout braking.</summary>
        internal void OnLandingFixedUpdate(AIPilotLandingState state)
        {
            if (Failed || !TU95Plugin.On(Switch) || state == null) return;
            var a = Aircraft;
            if (!IsOwnedAi(a) || owner.Mode == TU95SimMode.Preview) return;

            try
            {
                var inputs = a.GetInputs();
                if (inputs == null) return;

                int mode = ReadMode(state);
                if (mode != TU95AiLandingLogic.ModeTouchedDown) loggedTouchdown = false;

                TU95AiLandingLogic.ApproachSpeedFactor = a.simplePhysics ? TU95AiLandingLogic.CleanWingFactor : 1f;
                bool hasRunway = TryReadRunwayGeometry(
                    state, a, out var runway, out GlobalPosition td, out Vector3 rwFwd, out _,
                    out float alongM, out float crossM, out float remRunwayM, out float runwayLenM, out float tdAltY);

                var level = NetworkSceneSingleton<LevelInfo>.i;
                Vector3 wind = level != null ? level.GetWind(a.GlobalPosition()) : Vector3.zero;
                Vector3 airVel = a.rb.linearVelocity - wind;
                float airspeed = airVel.magnitude;
                Vector3 localVel = a.transform.InverseTransformDirection(airVel);
                float aoaDeg = TU95AiLandingLogic.AoaDeg(localVel.y, localVel.z);
                float vLand = AdjustedSpeedField != null ? AdjustedSpeedField(state) : 88f;
                float vRef = TU95AiLandingLogic.SafeLandingSpeed(vLand);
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
                if (mode == TU95AiLandingLogic.ModeJoiningPattern && hasRunway
                    && TU95AiLandingLogic.ShouldCaptureFinalTurnFromPattern(alongM, crossM, rwTrackErrDeg, a.radarAlt, airspeed, vRef))
                {
                    SwitchLandingMode(state, ModeTurningToFinalArgs, false);
                    if (ReachedFinalField != null && -alongM < 9000f) ReachedFinalField(state) = true;
                    mode = TU95AiLandingLogic.ModeTurningToFinal;
                    TU95Log.Info("AI landing assist (D75): captured Turning_to_Final on " + owner.DisplayName +
                        " (along " + F(alongM) + " m, cross " + F(crossM) + " m, trkErr " + F(rwTrackErrDeg) + " deg, IAS " + F(airspeed) + " m/s).");
                }

                // 2) Gate premature Turning_to_Final -> Stabilized_Approach transitions (native only checks < 10 deg to touchdownPoint).
                if (mode == TU95AiLandingLogic.ModeStabilizedApproach && hasRunway
                    && prevLandingMode == TU95AiLandingLogic.ModeTurningToFinal
                    && !TU95AiLandingLogic.IsInStabilizedCorridor(alongM, crossM, rwTrackErrDeg, airspeed, vRef))
                {
                    if (alongM < -2400f && Math.Abs(crossM) < 1400f && airspeed <= vRef + 40f)
                    {
                        SwitchLandingMode(state, ModeTurningToFinalArgs, false);
                        if (AlignedTimeField != null) AlignedTimeField(state) = 0f;
                        mode = TU95AiLandingLogic.ModeTurningToFinal;
                    }
                    else
                    {
                        bool lowAbort = a.radarAlt < 90f;
                        SwitchLandingMode(state, lowAbort ? ModeAbortingArgs : ModeJoiningPatternArgs, true);
                        ApproachRecycles++;
                        TotalApproachRecycles++;
                        TU95Log.Info("AI landing assist (D75): recycled off-corridor final entry -> " + (lowAbort ? "Aborting_Landing" : "Joining_Pattern") +
                            " on " + owner.DisplayName + " (along " + F(alongM) + " m, cross " + F(crossM) + " m, trkErr " + F(rwTrackErrDeg) + " deg, IAS " + F(airspeed) + " m/s).");
                        mode = lowAbort ? TU95AiLandingLogic.ModeAbortingLanding : TU95AiLandingLogic.ModeJoiningPattern;
                    }
                }

                // 3) Stabilized_Approach: main-wheel WeightOnWheel touchdown switch + unstabilized approach safety net.
                if (mode == TU95AiLandingLogic.ModeStabilizedApproach)
                {
                    ReadWheelContact(a, out bool mainOnGround, out _);
                    strayTime = mainOnGround ? strayTime + Time.fixedDeltaTime : 0f;
                    // Well short of the strip the switch below refuses: half a second of wheel contact ends the flight there too, so that it brakes.
                    if (hasRunway && (strayTime > 0.5f || TU95AiLandingLogic.ShouldSwitchTouchedDown(mainOnGround, a.radarAlt, alongM, airspeed, vRef)))
                    {
                        SwitchLandingMode(state, ModeTouchedDownArgs, false);
                        strayTime = 0f;
                        TouchdownSwitches++;
                        TotalTouchdownSwitches++;
                        mode = TU95AiLandingLogic.ModeTouchedDown;
                        if (!loggedTouchdown)
                        {
                            loggedTouchdown = true;
                            TU95Log.Info("AI landing assist (D75): switched to Touched_Down on main-wheel contact on " + owner.DisplayName +
                                " (radarAlt " + F(a.radarAlt) + " m, IAS " + F(airspeed) + " m/s, along " + F(alongM) + " m, cross " + F(crossM) + " m).");
                        }
                    }
                    else if (hasRunway)
                    {
                        float heightAboveTd = a.GlobalPosition().y - tdAltY;
                        int recycle = TU95AiLandingLogic.ShouldRecycleUnstabilized(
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
                            TU95Log.Info("AI landing assist (D75): recycled unstabilized approach -> " + (lowAbort ? "Aborting_Landing" : "Joining_Pattern") +
                                " on " + owner.DisplayName + " (along " + F(alongM) + " m, cross " + F(crossM) + " m, rAlt " + F(a.radarAlt) + " m, IAS " + F(airspeed) + " m/s).");
                            mode = lowAbort ? TU95AiLandingLogic.ModeAbortingLanding : TU95AiLandingLogic.ModeJoiningPattern;
                        }
                    }
                }

                prevLandingMode = mode;
                LastMode = mode;
                LastModeName = TU95AiLandingLogic.ModeName(mode);

                // 4) Touched_Down: progressive rollout braking + smooth exit-taxi speed handoff.
                if (mode == TU95AiLandingLogic.ModeTouchedDown)
                {
                    ReadWheelContact(a, out _, out bool noseOnGround);
                    float tog = TimeOnGroundField != null ? TimeOnGroundField(state) : 0f;
                    bool stray = hasRunway && TU95AiLandingLogic.OffRunway(crossM, alongM, remRunwayM, runway.Runway.GetWidth());
                    if (stray) TU95Log.WarnOnce("ailand:stray", "AI landing assist: " + owner.DisplayName + " has its wheels down off the runway (along " + F(alongM) + " m, cross " + F(crossM) + " m); braking to a stop.");
                    bool hasExit = !stray && RunwayExitField != null && RunwayExitField(state) != null;
                    TU95AiLandingLogic.ComputeTouchdownBrakeThrottle(
                        a.speed, tog, noseOnGround, hasExit, hasRunway ? remRunwayM : 500f,
                        inputs.throttle, inputs.brake, out float thr, out float brk);
                    inputs.throttle = thr;
                    inputs.brake = brk;
                    return;
                }

                if (mode == TU95AiLandingLogic.ModeAbortingLanding)
                {
                    inputs.throttle = 1.0f;
                    inputs.brake = 0f;
                    return;
                }

                if (!hasRunway) return;

                float dist = FastMath.Distance(td, a.GlobalPosition());
                if (a.gearState == LandingGear.GearState.LockedRetracted
                    && TU95AiLandingLogic.ShouldDeployGearEarly(mode, true, dist, airspeed, a.radarAlt))
                {
                    a.SetGear(deployed: true);
                    EarlyGearDeployed = true;
                    TotalEarlyGearCalls++;
                    TU95Log.Info("AI landing assist (D75): early gear deploy on " + owner.DisplayName +
                        " (" + LastModeName + ", dist " + F(dist) + " m, IAS " + F(airspeed) + " m/s, radarAlt " + F(a.radarAlt) + " m).");
                }

                // Authoritative landing throttle schedule (overrides JoinPattern / FinalTurn / StabilizedApproach native writes).
                float newThr = TU95AiLandingLogic.AdjustThrottle(
                    mode, inputs.throttle, airspeed, a.radarAlt, vLand, dist, tdTime, LastTerrainPullup, aoaDeg);
                if (Math.Abs(newThr - inputs.throttle) > 1e-4f)
                {
                    inputs.throttle = newThr;
                    ThrottleFloorSteps++;
                }
            }
            catch (Exception e) { Fail(e); }
        }

        // The native state can hand authority to taxi just because a selected
        // exit is nearby, even if the aircraft is still moving at landing speed.
        // Let it reselect once the rollout controller is ready to turn.
        internal void BeforeLandingStep(AIPilotLandingState state)
        {
            if (Failed || !TU95Plugin.On(Switch) || RunwayExitField == null || !IsOwnedAi(Aircraft)
                || owner.Mode == TU95SimMode.Preview || Aircraft.speed <= TU95AiLandingLogic.ExitSpeed) return;
            if (ReadMode(state) == TU95AiLandingLogic.ModeTouchedDown && RunwayExitField(state) != null)
                RunwayExitField(state) = null;
        }

        /// <summary>Defer overspeed extension and keep the wheels down during the first part of a low go-around.</summary>
        internal bool AllowSetGear(bool deployed)
        {
            if (Failed || !TU95Plugin.On(Switch)) return true;
            var a = Aircraft;
            if (!IsOwnedAi(a) || owner.Mode == TU95SimMode.Preview) return true;
            var land = ActiveLandingState(a);
            if (land == null) return true;
            int mode = ReadMode(land);
            if (!deployed) return !TU95AiLandingLogic.HoldGearOnAbort(mode, a.radarAlt, a.rb.linearVelocity.y);
            float ias = Airspeed(a);
            if (TU95AiLandingLogic.ShouldDeferGearDeploy(mode, true, ias, a.radarAlt))
            {
                TU95Log.WarnOnce("ailand:geardefer", "AI landing assist (D75): deferring overspeed gear/flap deploy on " + owner.DisplayName +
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

        protected internal override void OnModeChanged(TU95SimMode previous, TU95SimMode current)
        {
            if (current == TU95SimMode.Local)
            {
                gearsScanned = false;
                // Coming near the camera in the middle of an approach must not lose the mode before: the corridor gate would be skipped once.
                if (previous != TU95SimMode.Remote)
                {
                    prevLandingMode = TU95AiLandingLogic.ModeUnknown;
                    loggedTouchdown = false;
                }
                terrainSampled = false;
            }
        }

        protected override void RestoreNative() { episodeLogged = false; }
        protected override void ReleaseOnTeardown() { episodeLogged = false; }
    }

    /// <summary>AutopilotPlane.AutoAim Prefix + Finalizer: guards against rear-facing tail turret aim inversion across all AI states,
    /// and replaces native AutoAim during AIPilotLandingState with the dedicated Tu-95 heavy-bomber landing autopilot.</summary>
    [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim))]
    static class TU95Patch_AiLandingAutoAim
    {
        static bool Prepare()
        {
            TU95AiLandingAssist.EnsureInitialized();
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
            if (def == null || !string.Equals(def.jsonKey, TU95Names.DefinitionKey, StringComparison.Ordinal)) return true;
            try
            {
                var assist = TU95AircraftController.Get(a)?.AiLandingAssist;
                if (assist == null) return true;
                return assist.HandleAutoAim(
                    __instance, a, toDestination, aimVelocity, ignoreCollisions, runwayAlign,
                    bankAllowed, followTerrain, altitudeHold, out __state);
            }
            catch (Exception e)
            {
                TU95Log.WarnOnce("ailand:autoaim", "AI landing AutoAim prefix failed; native kept: " + e.Message);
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
    static class TU95Patch_AiLandingFixedUpdate
    {
        static bool Prepare()
        {
            TU95AiLandingAssist.EnsureInitialized();
            return true;
        }

        static void Prefix(AIPilotLandingState __instance, Pilot pilot)
        {
            if (__instance == null || pilot == null || pilot.currentState != __instance) return;
            var a = pilot.aircraft;
            if (a == null || a.Player != null || !TU95Plugin.IsOwned(a)) return;
            try { TU95AircraftController.Get(a)?.AiLandingAssist?.BeforeLandingStep(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("ailand:rollout", "AI rollout check failed; native kept: " + e.Message); }
        }

        static void Postfix(AIPilotLandingState __instance, Pilot pilot)
        {
            if (__instance == null || pilot == null || pilot.currentState != __instance) return;
            var a = pilot.aircraft;
            if (a == null || a.Player != null) return;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, TU95Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { TU95AircraftController.Get(a)?.AiLandingAssist?.OnLandingFixedUpdate(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("ailand:fixed", "AI landing FixedUpdate postfix failed; native kept: " + e.Message); }
        }
    }

    /// <summary>AIPilotLandingState.JoinPattern Postfix: defers overspeed (&gt; 142 m/s) Joining_Pattern -> Turning_to_Final handoff.</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), "JoinPattern")]
    static class TU95Patch_AiLandingJoinPattern
    {
        static bool Prepare()
        {
            TU95AiLandingAssist.EnsureInitialized();
            return true;
        }

        static void Postfix(AIPilotLandingState __instance, bool checkMode)
        {
            if (!checkMode || __instance == null) return;
            var a = TU95AiLandingAssist.AircraftOf(__instance);
            if (a == null || a.Player != null) return;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, TU95Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { TU95AircraftController.Get(a)?.AiLandingAssist?.AfterJoinPatternCheck(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("ailand:joinpat", "AI landing JoinPattern postfix failed; native kept: " + e.Message); }
        }
    }

    /// <summary>Aircraft.SetGear(bool) Prefix: defers overspeed gear/flap deployment during AI landing so flaps never tear above 128 m/s.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetGear), new[] { typeof(bool) })]
    static class TU95Patch_AiLandingSetGear
    {
        static bool Prepare()
        {
            TU95AiLandingAssist.EnsureInitialized();
            return true;
        }

        static bool Prefix(Aircraft __instance, bool deployed)
        {
            if (__instance == null || __instance.Player != null) return true;
            var def = __instance.definition;
            if (def == null || !string.Equals(def.jsonKey, TU95Names.DefinitionKey, StringComparison.Ordinal)) return true;
            try
            {
                var assist = TU95AircraftController.Get(__instance)?.AiLandingAssist;
                return assist == null || assist.AllowSetGear(deployed);
            }
            catch (Exception e)
            {
                TU95Log.WarnOnce("ailand:setgear", "AI landing SetGear prefix failed; native kept: " + e.Message);
                return true;
            }
        }
    }
}
