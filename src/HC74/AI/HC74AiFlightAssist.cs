// HC74AiFlightAssist (0.5.11): universal flight-envelope protection, speed control, yaw/sideslip coordination,
// proactive terrain/sink-rate pull-up, and heavy-transport landing flare/rollout assist for server-side AI-flown owned HC-74s.
//
// Why (reproduced in TestGame 0.5.10 baseline diagnostics):
//   1. Native AIPilotCombatModes passes bankAllowed=180 and minimumRadarAlt=40 m (scaled to 12.8 m AGL at 95 m/s by
//      AutopilotPlane.cs:46) with cruiseThrottle=0.35 -> post-takeoff nose-dive to 34 m AGL at -25 m/s and 94-112 deg
//      knife-edge bank plunges (-575 m in 15 s, -64 m/s).
//   2. Native AIPilotLandingState passes bankAllowed=135, aimVelocity=false (inducing +20.6 deg steady sideslip lock),
//      caps throttle at cruiseThrottle=0.35, enters Stabilized_Approach at 166 m/s with +-1.0 bang-bang rudder limit cycles,
//      floats past touchdownPoint where GetNearestGlideslopePoint drops underground (-41 m), and slams nose-first at -15.6 deg
//      pitch and -17.7 m/s into the runway.
// Scope: server-side LocalSim AI-piloted owned HC-74s ONLY (never touches players, remote aircraft, previews, or other mods).
// Switch: [AI] FlightAssist (default true). Pure math in Logic/HC74AiAssistLogic.cs.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    internal static class HC74AiFlightAssist
    {
        // AIPilotLandingState.LandingMode enum values (Assembly-CSharp BABDD626, AIPilotLandingState.cs:8-16)
        const int ModeJoiningPattern = 0;
        const int ModeTurningToFinal = 1;
        const int ModeStabilizedApproach = 2;
        const int ModeTouchedDown = 4;
        const int ModeAbortingLanding = 5;

        static readonly FieldInfo LandingModeField = HC74Reflect.FieldInfo(typeof(AIPilotLandingState), "landingMode");
        static readonly MethodInfo SwitchModeMethod = AccessTools.Method(typeof(AIPilotLandingState), "SwitchMode");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> AdjustedLandingSpeedField = HC74Reflect.Field<AIPilotLandingState, float>("adjustedLandingSpeed");
        static readonly FieldInfo RunwayUsageFieldInfo = HC74Reflect.FieldInfo(typeof(AIPilotLandingState), "runwayUsage");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Airbase.Runway.RunwayUsage> RunwayUsageField =
            RunwayUsageFieldInfo != null ? AccessTools.FieldRefAccess<AIPilotLandingState, Airbase.Runway.RunwayUsage>(RunwayUsageFieldInfo) : null;
        static readonly AccessTools.FieldRef<AIPilotLandingState, Vector3> GlideslopeCorrectionField = HC74Reflect.Field<AIPilotLandingState, Vector3>("glideslopeCorrection");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> TimeOnGroundField = HC74Reflect.Field<AIPilotLandingState, float>("timeOnGround");
        static readonly object[] TouchedDownArgs = MakeLandingModeArg(ModeTouchedDown);
        static readonly object[] AbortingArgs = MakeLandingModeArg(ModeAbortingLanding);

        static object[] MakeLandingModeArg(int val)
        {
            if (LandingModeField == null || !LandingModeField.FieldType.IsEnum) return null;
            return new object[] { Enum.ToObject(LandingModeField.FieldType, val) };
        }

        sealed class AircraftState
        {
            public HC74AiYawState Yaw;
            public float LastT = -1f;
            public float NextMassT = -1f;
            public float MassKg;
            public float NextRayT = -1f;
            public float ForwardHitDistM = float.PositiveInfinity;
            public float LastUrgency;
            public float LastMaxBank = 35f;
            public float LastDestAltM = float.NaN;
            public float LastTargetAgl;
            public float LastEas;
            public bool LastFollowTerrain;
            public HC74AiPhase LastPhase;
            public bool PullUpLogged;
            public bool FlareLogged;
        }

        static readonly Dictionary<Aircraft, AircraftState> states = new Dictionary<Aircraft, AircraftState>();
        static readonly HashSet<int> massScratch = new HashSet<int>();
        static readonly List<Aircraft> pruneScratch = new List<Aircraft>();
        static float nextPrune;

        static bool TryGetAiContext(Aircraft a, out HC74AircraftController ctrl, out Pilot pilot)
        {
            ctrl = null;
            pilot = null;
            if (a == null || !a.LocalSim || !a.IsServer || a.Player != null || a.disabled) return false;
            if (!HC74Plugin.On(HC74AI.FlightAssist)) return false;
            ctrl = HC74AircraftController.Get(a);
            if (ctrl == null || ctrl.IsPreview || ctrl.Mode != HC74SimMode.Local) return false;
            var pilots = a.pilots;
            if (pilots == null || pilots.Length == 0 || pilots[0] == null) return false;
            pilot = pilots[0];
            if (pilot.playerControlled || pilot.dead || pilot.ejected) return false;
            return true;
        }

        static AircraftState StateOf(Aircraft a, float now)
        {
            if (!states.TryGetValue(a, out var st)) states[a] = st = new AircraftState();
            if (now >= nextPrune) Prune(now);
            return st;
        }

        static void Prune(float now)
        {
            nextPrune = now + 30f;
            pruneScratch.Clear();
            foreach (var kv in states) if (kv.Key == null || now - kv.Value.LastT > 45f) pruneScratch.Add(kv.Key);
            for (int i = 0; i < pruneScratch.Count; i++) states.Remove(pruneScratch[i]);
        }

        static int LandingModeOf(AIPilotLandingState ls)
        {
            if (ls == null || LandingModeField == null) return -1;
            return Convert.ToInt32(LandingModeField.GetValue(ls));
        }

        static HC74AiPhase Classify(Aircraft a, HC74AircraftController ctrl, Pilot pilot, out AIPilotLandingState landing, out int landingMode)
        {
            landing = null;
            landingMode = -1;
            var cur = pilot.currentState;
            if (cur == null) return HC74AiPhase.Other;
            if (cur is AIPilotTakeoffState) return HC74AiPhase.Takeoff;
            if (cur is AIPilotLandingState ls)
            {
                landing = ls;
                landingMode = LandingModeOf(ls);
                switch (landingMode)
                {
                    case ModeJoiningPattern: return HC74AiPhase.LandingPattern;
                    case ModeTurningToFinal: return HC74AiPhase.LandingFinalTurn;
                    case ModeStabilizedApproach: return HC74AiPhase.LandingApproach;
                    case ModeTouchedDown: return HC74AiPhase.LandingRollout;
                    case ModeAbortingLanding: return HC74AiPhase.LandingAbort;
                    default: return HC74AiPhase.Other;
                }
            }
            var agent = HC74AI.GetAgent(ctrl);
            if (agent != null && agent.OwnsState(cur)) return HC74AiPhase.CustomMission;
            if (cur is AIPilotCombatModes)
                return HC74AI.NearestInboundMissile(a) != null ? HC74AiPhase.CombatEvade : HC74AiPhase.Combat;
            return HC74AiPhase.Other;
        }

        static float SampleMass(Aircraft a, AircraftState st, float now)
        {
            if (now >= st.NextMassT || st.MassKg <= 0f)
            {
                st.NextMassT = now + 2f;
                st.MassKg = HC74AI.MassKg(a, massScratch);
            }
            return st.MassKg;
        }

        static float SampleForwardTerrain(Aircraft a, AircraftState st, float now, float eas)
        {
            if (now < st.NextRayT) return st.ForwardHitDistM;
            st.NextRayT = now + 0.20f;
            st.ForwardHitDistM = float.PositiveInfinity;
            var rb = a.rb;
            if (rb == null) return st.ForwardHitDistM;
            Vector3 vel = rb.velocity;
            float spd = vel.magnitude;
            if (spd < 20f) return st.ForwardHitDistM;
            Vector3 dir = vel / spd;
            float look = Mathf.Max(eas * 5.5f, 420f);
            // Cast from just below the belly (-6 m) instead of native TerrainWarningSystem's -maxRadius (-45 m) which starts underground!
            Vector3 origin = a.transform.position - Vector3.up * 6f;
            int mask = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ExclusionZonesMask;
            if (Physics.Linecast(origin, origin + dir * look, out RaycastHit hit, mask))
                st.ForwardHitDistM = hit.distance;
            if (dir.y < -0.02f)
            {
                float hSea = origin.y - Datum.LocalSeaY;
                if (hSea > 0f)
                {
                    float dSea = hSea / -dir.y;
                    if (dSea < st.ForwardHitDistM) st.ForwardHitDistM = dSea;
                }
            }
            return st.ForwardHitDistM;
        }

        static bool TrySampleRunway(Aircraft a, AIPilotLandingState ls, out float distToTd, out float alongPastTd, out float rwLen, out float hdgErrDeg, out float crossErrM, out float tdAltY)
        {
            distToTd = float.NaN;
            alongPastTd = float.NaN;
            rwLen = 0f;
            hdgErrDeg = 0f;
            crossErrM = 0f;
            tdAltY = float.NaN;
            if (ls == null || RunwayUsageField == null) return false;
            var usage = RunwayUsageField(ls);
            if (usage.Runway == null) return false;
            rwLen = usage.Runway.Length;
            Vector3 rwDir = usage.GetDirection();
            rwDir.y = 0f;
            float m = rwDir.magnitude;
            if (m < 1e-3f) return false;
            Vector3 rwFwd = rwDir / m;
            Vector3 rwRight = new Vector3(rwFwd.z, 0f, -rwFwd.x);
            GlobalPosition td = usage.GetTouchdownPoint();
            tdAltY = td.y;
            GlobalPosition pos = a.GlobalPosition();
            Vector3 fromTd = pos - td;
            fromTd.y = 0f;
            distToTd = fromTd.magnitude;
            alongPastTd = Vector3.Dot(fromTd, rwFwd);
            Vector3 nearest = usage.Runway.GetNearestPoint(a.transform.position, extend: false);
            crossErrM = Vector3.Dot(a.transform.position - nearest, rwRight);
            hdgErrDeg = HC74AiAssistLogic.SignedHeadingErrorDeg(a.transform.forward.x, a.transform.forward.z, rwFwd.x, rwFwd.z);
            return true;
        }

        // ---- P23: AutopilotPlane.AutoAim Prefix ---------------------------------------------------------------------------
        internal static void BeforeAutoAim(
            AutopilotPlane ap,
            ref GlobalPosition destination,
            ref bool aimVelocity,
            ref bool ignoreCollisions,
            ref bool runwayAlign,
            ref float effort,
            ref float bankAllowed,
            ref bool followTerrain,
            ref float altitudeHold,
            ref Vector3 targetVel)
        {
            var a = ap != null ? ap.aircraft : null;
            if (!TryGetAiContext(a, out var ctrl, out var pilot)) return;
            var rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) return;

            float now = Time.timeSinceLevelLoad;
            var st = StateOf(a, now);
            var phase = Classify(a, ctrl, pilot, out var ls, out _);
            st.LastPhase = phase;

            float eas = ctrl.SampleIas(out _, out _);
            float radarAlt = a.radarAlt;
            float vs = rb.velocity.y;
            float pitchDeg = HC74AiAssistLogic.PitchDeg(a.transform.forward.y);
            float massKg = SampleMass(a, st, now);

            // 1. Safe bank limit (prevents 90-135 deg knife-edge death spirals)
            float maxBank = HC74AiAssistLogic.MaxBankDeg(phase, radarAlt, eas);
            st.LastMaxBank = maxBank;
            if (bankAllowed > maxBank) bankAllowed = maxBank;

            // 2. Eliminate native aimVelocity:false rudder-lock sideslip in landing pattern & final turn
            if (HC74AiAssistLogic.ForceAimVelocity(phase, radarAlt)) aimVelocity = true;

            // 3. Safe terrain clearance + slow-speed AutopilotPlane.cs:46 compensation for native followTerrain states
            st.LastDestAltM = destination.y;
            st.LastFollowTerrain = followTerrain;
            st.LastTargetAgl = altitudeHold;
            st.LastEas = eas;
            if (followTerrain)
            {
                if (phase == HC74AiPhase.LandingPattern)
                {
                    float desiredAgl = HC74AiAssistLogic.PatternAltitudeHold(altitudeHold);
                    st.LastTargetAgl = desiredAgl;
                    altitudeHold = HC74AI.CompensatedAltitudeHold(a, desiredAgl);
                }
                else
                {
                    float minAgl = HC74AiAssistLogic.MinFollowTerrainAgl(phase);
                    if (minAgl > 0f)
                    {
                        float desiredAgl = Mathf.Max(altitudeHold, minAgl);
                        st.LastTargetAgl = desiredAgl;
                        altitudeHold = HC74AI.CompensatedAltitudeHold(a, desiredAgl);
                    }
                }
            }

            // 4. Safe throttle / speed law (prevents 0.35 cruiseThrottle starvation and 166 m/s overspeed approaches)
            float adjSpeed = ls != null && AdjustedLandingSpeedField != null ? AdjustedLandingSpeedField(ls) : 72f;
            float distTd = float.NaN;
            float alongPastTd = float.NaN;
            float tdAltY = float.NaN;
            bool hasRw = ls != null && TrySampleRunway(a, ls, out distTd, out alongPastTd, out _, out _, out _, out tdAltY);
            // Prevent native GetNearestGlideslopePoint from aiming underground if the aircraft approaches or crosses touchdownPoint
            if (phase == HC74AiPhase.LandingApproach && hasRw && alongPastTd > -250f && !float.IsNaN(tdAltY))
            {
                float floorY = tdAltY + 2.5f;
                if (destination.y < floorY) destination.y = floorY;
            }
            inputs.throttle = HC74AiAssistLogic.AssistThrottle(phase, inputs.throttle, eas, vs, radarAlt, massKg, adjSpeed, distTd);

            // 5. Proactive terrain / sink-rate CFIT pull-up guard
            float hitDist = (phase != HC74AiPhase.LandingRollout && radarAlt > 2f) ? SampleForwardTerrain(a, st, now, eas) : float.PositiveInfinity;
            float urgency = HC74AiAssistLogic.PullUpUrgency(phase, radarAlt, vs, eas, pitchDeg, hitDist);
            st.LastUrgency = urgency;
            if (urgency > 0f)
            {
                Vector3 track = HC74AI.TrackDirection(a);
                destination = a.GlobalPosition() + (track * 1000f + Vector3.up * 470f);
                followTerrain = false;
                aimVelocity = true;
                bankAllowed = Mathf.Min(bankAllowed, 10f);
                if (phase != HC74AiPhase.LandingApproach || eas <= 88f) inputs.throttle = 1f;
                inputs.brake = 0f;
                if (!st.PullUpLogged)
                {
                    st.PullUpLogged = true;
                    HC74Log.Info($"AI {ctrl.DisplayName}: terrain/sink pull-up engaged ({phase}, rAlt {radarAlt:F0} m, vs {vs:F1} m/s, EAS {eas:F0} m/s, hit {hitDist:F0} m).");
                }
            }
            else if (st.PullUpLogged && radarAlt > 140f && vs > 0f)
            {
                st.PullUpLogged = false;
            }
        }

        // ---- P24: AutopilotPlane.AutoAim Postfix (runs after native FilterInputs and HC74YawDamper) -----------------------
        internal static void AfterAutoAim(AutopilotPlane ap)
        {
            var a = ap != null ? ap.aircraft : null;
            if (!TryGetAiContext(a, out var ctrl, out var pilot)) return;
            var rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) return;

            float now = Time.timeSinceLevelLoad;
            var st = StateOf(a, now);
            float dt = st.LastT < 0f ? 0f : Mathf.Clamp(now - st.LastT, 0f, 0.5f);
            if (st.LastT >= 0f && now - st.LastT > 1f) st.Yaw.Init = false;
            st.LastT = now;

            var phase = st.LastPhase;
            var tf = a.transform;
            float radarAlt = a.radarAlt;
            float bankDeg = HC74AiAssistLogic.BankDeg(tf.right.y, tf.up.y);
            Vector3 localW = tf.InverseTransformDirection(rb.angularVelocity);
            float rollRateDegS = -localW.z * Mathf.Rad2Deg;
            float noseUpRateDegS = -localW.x * Mathf.Rad2Deg;
            float yawRateDegS = localW.y * Mathf.Rad2Deg;
            float pitchDeg = HC74AiAssistLogic.PitchDeg(tf.forward.y);

            ctrl.SampleIas(out _, out Vector3 airVel);
            Vector3 localAir = tf.InverseTransformDirection(airVel);
            float betaDeg = localAir.sqrMagnitude > 1f ? Mathf.Atan2(localAir.x, localAir.z) * Mathf.Rad2Deg : 0f;
            float aoaDeg = localAir.sqrMagnitude > 1f ? Mathf.Atan2(-localAir.y, localAir.z) * Mathf.Rad2Deg : 0f;

            // 1. Takeoff wings-level guard below 8 m AGL (native AutoAim zeroes roll error below 1 m)
            if (phase == HC74AiPhase.Takeoff)
            {
                inputs.roll = HC74AiAssistLogic.TakeoffWingsLevelRoll(inputs.roll, bankDeg, rollRateDegS, radarAlt);
            }
            else if (radarAlt > 4f && phase != HC74AiPhase.LandingRollout)
            {
                // 2. Hard bank-envelope guard (backstops the P23 bankAllowed cap)
                inputs.roll = HC74AiAssistLogic.BankGuardRoll(inputs.roll, bankDeg, rollRateDegS, st.LastMaxBank);
            }

            // 3. Airborne yaw coordination & anti-oscillation (eliminates +-1.0 rudder limit cycles; respects PalletStrike own damper)
            var agent = HC74AI.GetAgent(ctrl);
            bool strikeOwn = agent != null && pilot.currentState == agent.PalletStrike && agent.PalletStrike.OwnDamperActive;
            bool coordApply = !strikeOwn && phase != HC74AiPhase.Takeoff && phase != HC74AiPhase.LandingRollout;
            float rwHdgErr = 0f;
            bool alignRw = false;
            if (phase == HC74AiPhase.LandingApproach && radarAlt < 30f && pilot.currentState is AIPilotLandingState ls)
                alignRw = TrySampleRunway(a, ls, out _, out _, out _, out rwHdgErr, out _, out _);
            inputs.yaw = HC74AiAssistLogic.CoordinateAirborneYaw(ref st.Yaw, inputs.yaw, betaDeg, yawRateDegS, dt, radarAlt, coordApply, rwHdgErr, alignRw);

            // 4. Emergency terrain / sink-rate pull-up control override, or banked-turn zoom-climb guard
            if (st.LastUrgency > 0f)
            {
                inputs.roll = HC74AiAssistLogic.BankGuardRoll(inputs.roll, bankDeg, rollRateDegS, 0f);
                inputs.pitch = HC74AiAssistLogic.PullUpPitch(inputs.pitch, pitchDeg, noseUpRateDegS, aoaDeg, st.LastUrgency);
                if (phase != HC74AiPhase.LandingApproach || st.LastEas <= 88f) inputs.throttle = 1f;
                inputs.brake = 0f;
            }
            else
            {
                inputs.pitch = HC74AiAssistLogic.BankedTurnPitchGuard(
                    phase, inputs.pitch, pitchDeg, noseUpRateDegS, rb.velocity.y, bankDeg,
                    radarAlt, a.GlobalPosition().y, st.LastDestAltM, st.LastFollowTerrain, st.LastTargetAgl);
            }
        }

        // ---- P25: AIPilotLandingState.FixedUpdateState Postfix ------------------------------------------------------------
        internal static void AfterLandingFixedUpdate(AIPilotLandingState ls, Pilot pilot)
        {
            if (ls == null || pilot == null) return;
            var a = pilot.aircraft;
            if (!TryGetAiContext(a, out var ctrl, out _)) return;
            var rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) return;

            int mode = LandingModeOf(ls);
            if (mode != ModeJoiningPattern && mode != ModeTurningToFinal &&
                mode != ModeStabilizedApproach && mode != ModeTouchedDown && mode != ModeAbortingLanding) return;

            float now = Time.timeSinceLevelLoad;
            var st = StateOf(a, now);
            var tf = a.transform;
            float eas = ctrl.SampleIas(out _, out Vector3 airVel);
            float radarAlt = a.radarAlt;
            float vs = rb.velocity.y;
            float pitchDeg = HC74AiAssistLogic.PitchDeg(tf.forward.y);
            float bankDeg = HC74AiAssistLogic.BankDeg(tf.right.y, tf.up.y);
            Vector3 localW = tf.InverseTransformDirection(rb.angularVelocity);
            float rollRateDegS = -localW.z * Mathf.Rad2Deg;
            float noseUpRateDegS = -localW.x * Mathf.Rad2Deg;
            float yawRateDegS = localW.y * Mathf.Rad2Deg;
            Vector3 localAir = tf.InverseTransformDirection(airVel);
            float betaDeg = localAir.sqrMagnitude > 1f ? Mathf.Atan2(localAir.x, localAir.z) * Mathf.Rad2Deg : 0f;
            bool wow = ctrl.SampleWeightOnWheels();
            bool hasRw = TrySampleRunway(a, ls, out float distTd, out float alongPastTd, out float rwLen, out float hdgErrDeg, out float crossErrM, out _);

            if (mode == ModeJoiningPattern || mode == ModeTurningToFinal)
            {
                // Native JoinPattern writes controlInputs.throttle = 0.35 AFTER AutoAim (AIPilotLandingState.cs:141);
                // re-apply AssistThrottle here so pattern & final turn actually decelerate with airbrakes!
                if (st.LastUrgency <= 0f)
                {
                    float massKg = SampleMass(a, st, now);
                    float adjSpeed = AdjustedLandingSpeedField != null ? AdjustedLandingSpeedField(ls) : 72f;
                    var phase = mode == ModeJoiningPattern ? HC74AiPhase.LandingPattern : HC74AiPhase.LandingFinalTurn;
                    inputs.throttle = HC74AiAssistLogic.AssistThrottle(phase, inputs.throttle, eas, vs, radarAlt, massKg, adjSpeed, hasRw ? distTd : float.NaN);
                }
                if (mode == ModeTurningToFinal && hasRw && distTd < 6000f && eas < 130f && a.gearState == LandingGear.GearState.LockedRetracted)
                    a.SetGear(deployed: true);
                return;
            }

            if (mode == ModeStabilizedApproach)
            {
                // Clamp glideslope integral windup so it never pulls the aim point underground
                if (GlideslopeCorrectionField != null)
                {
                    ref Vector3 gc = ref GlideslopeCorrectionField(ls);
                    if (gc.y > 4f) gc.y = 4f;
                    else if (gc.y < -4f) gc.y = -4f;
                }

                // Extend gear cleanly on approach once within 6 km and below 130 m/s
                if (hasRw && distTd < 6000f && eas < 130f && a.gearState == LandingGear.GearState.LockedRetracted)
                    a.SetGear(deployed: true);

                // Clean go-around if aircraft floated past touchdownPoint (prevents GetNearestGlideslopePoint underground dive!)
                if (hasRw && HC74AiAssistLogic.ShouldAbortOvershoot(alongPastTd, rwLen, radarAlt) && SwitchModeMethod != null && AbortingArgs != null)
                {
                    HC74Log.Info($"AI {ctrl.DisplayName}: landing overshoot go-around (along +{alongPastTd:F0} m, rAlt {radarAlt:F1} m, EAS {eas:F0} m/s).");
                    SwitchModeMethod.Invoke(ls, AbortingArgs);
                    inputs.throttle = 1f;
                    inputs.brake = 0f;
                    st.FlareLogged = false;
                    return;
                }

                // Clean main-wheel touchdown transition (< 0.85 m so native TouchedDown:378 radarAlt > 1 m never aborts!)
                if (wow && radarAlt < 0.85f && vs < 1.5f && SwitchModeMethod != null && TouchedDownArgs != null)
                {
                    SwitchModeMethod.Invoke(ls, TouchedDownArgs);
                    inputs.throttle = 0f;
                    st.FlareLogged = false;
                    mode = ModeTouchedDown;
                }
                else
                {
                    // Continuous approach dive guard (24..650 m AGL)
                    inputs.pitch = HC74AiAssistLogic.ApproachDiveGuardPitch(inputs.pitch, radarAlt, vs, pitchDeg, noseUpRateDegS);

                    // Heavy-transport VS-controlled approach-to-flare transition (< 24 m AGL)
                    if (!wow && radarAlt < 24f && eas > 45f)
                    {
                        inputs.pitch = HC74AiAssistLogic.LandingFlarePitch(inputs.pitch, radarAlt, vs, pitchDeg, noseUpRateDegS);
                        if (radarAlt < 14f)
                            inputs.roll = HC74AiAssistLogic.BankGuardRoll(inputs.roll, bankDeg, rollRateDegS, 0f);
                        if (hasRw && radarAlt < 14f)
                            inputs.yaw = HC74AiAssistLogic.Clamp(0.025f * betaDeg - 0.040f * yawRateDegS + 0.015f * hdgErrDeg, -0.35f, 0.35f);
                        if (!st.FlareLogged && radarAlt < 16f)
                        {
                            st.FlareLogged = true;
                            HC74Log.Info($"AI {ctrl.DisplayName}: landing flare (rAlt {radarAlt:F1} m, EAS {eas:F1} m/s, vs {vs:F1} m/s, pitch {pitchDeg:F1} deg).");
                        }
                    }
                    else if (wow || radarAlt < 3f)
                    {
                        inputs.roll = HC74AiAssistLogic.BankGuardRoll(inputs.roll, bankDeg, rollRateDegS, 0f);
                    }
                    return;
                }
            }

            if (mode == ModeTouchedDown)
            {
                st.FlareLogged = false;
                float tog = TimeOnGroundField != null ? TimeOnGroundField(ls) : 1f;
                if (eas > 16f) inputs.throttle = 0f;
                inputs.pitch = HC74AiAssistLogic.RolloutPitch(pitchDeg, noseUpRateDegS);
                inputs.brake = HC74AiAssistLogic.RolloutBrake(inputs.brake, eas, wow, tog);
                inputs.roll = HC74AiAssistLogic.BankGuardRoll(inputs.roll, bankDeg, rollRateDegS, 0f);
                inputs.yaw = HC74AiAssistLogic.RolloutYaw(inputs.yaw, hdgErrDeg, crossErrM, yawRateDegS, eas, hasRw);
                return;
            }

            if (mode == ModeAbortingLanding)
            {
                st.FlareLogged = false;
                inputs.throttle = 1f;
                inputs.brake = 0f;
                if (radarAlt > 15f && a.gearDeployed) a.SetGear(deployed: false);
                if (vs < 3f && radarAlt < 120f)
                {
                    float aoaDeg = localAir.sqrMagnitude > 1f ? Mathf.Atan2(-localAir.y, localAir.z) * Mathf.Rad2Deg : 0f;
                    inputs.pitch = HC74AiAssistLogic.PullUpPitch(inputs.pitch, pitchDeg, noseUpRateDegS, aoaDeg, 0.5f);
                    inputs.roll = HC74AiAssistLogic.BankGuardRoll(inputs.roll, bankDeg, rollRateDegS, 15f);
                }
            }
        }
    }

    /// <summary>P23 (0.5.11): AutopilotPlane.AutoAim Prefix for AI-flown owned HC-74s: bank envelope, compensated minimum
    /// terrain clearance, aimVelocity fix in landing pattern, safe speed/throttle law, and proactive terrain/sink pull-up.</summary>
    [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim), new[] { typeof(GlobalPosition), typeof(bool), typeof(bool), typeof(bool), typeof(float), typeof(float), typeof(bool), typeof(float), typeof(Vector3) })]
    static class HC74Patch_P23_AiAutoAimPrefix
    {
        static bool Prepare() { HC74AI.EnsureInitialized(); return true; }

        static void Prefix(
            AutopilotPlane __instance,
            ref GlobalPosition toDestination,
            ref bool aimVelocity,
            ref bool ignoreCollisions,
            ref bool runwayAlign,
            ref float effort,
            ref float bankAllowed,
            ref bool followTerrain,
            ref float altitudeHold,
            ref Vector3 targetVel)
        {
            try
            {
                HC74AiFlightAssist.BeforeAutoAim(__instance, ref toDestination, ref aimVelocity, ref ignoreCollisions,
                    ref runwayAlign, ref effort, ref bankAllowed, ref followTerrain, ref altitudeHold, ref targetVel);
            }
            catch (Exception e) { HC74Log.WarnOnce("p23", "AutopilotPlane.AutoAim AI prefix failed; native inputs kept: " + e.Message); }
        }
    }

    /// <summary>P24 (0.5.11): AutopilotPlane.AutoAim Postfix (Priority.Low, after P22 HC74YawDamper) for AI-flown owned HC-74s:
    /// takeoff wings-level guard, hard bank-envelope backstop, airborne yaw/sideslip coordination, and emergency pull-up override.</summary>
    [HarmonyPatch(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim), new[] { typeof(GlobalPosition), typeof(bool), typeof(bool), typeof(bool), typeof(float), typeof(float), typeof(bool), typeof(float), typeof(Vector3) })]
    static class HC74Patch_P24_AiAutoAimPostfix
    {
        [HarmonyPriority(Priority.Low)]
        static void Postfix(AutopilotPlane __instance)
        {
            try { HC74AiFlightAssist.AfterAutoAim(__instance); }
            catch (Exception e) { HC74Log.WarnOnce("p24", "AutopilotPlane.AutoAim AI postfix failed; native inputs kept: " + e.Message); }
        }
    }

    /// <summary>P25 (0.5.11): AIPilotLandingState.FixedUpdateState Postfix for AI-flown owned HC-74s: overshoot go-around,
    /// glideslope-windup clamp, heavy-transport flare, main-bogie touchdown transition, and damped centerline rollout.</summary>
    [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState), new[] { typeof(Pilot) })]
    static class HC74Patch_P25_AiLandingAssist
    {
        static void Postfix(AIPilotLandingState __instance, Pilot pilot)
        {
            try { HC74AiFlightAssist.AfterLandingFixedUpdate(__instance, pilot); }
            catch (Exception e) { HC74Log.WarnOnce("p25", "AIPilotLandingState AI assist failed; native landing kept: " + e.Message); }
        }
    }
}
