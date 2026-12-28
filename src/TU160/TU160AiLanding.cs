// TU160 AI Landing & Rollout Controller (0.7.4).
// Gated strictly to AI-piloted aircraft whose definition key is "TU160" (!remoteSim, aircraft.Player == null);
// player-flown Tu-160s and every other aircraft remain 100% native.
//
// Root causes fixed (verified against decompiled AIPilotLandingState, AIPilotTaxiState, Airbase, AircraftParameters):
//  1. Stall-speed undershoot: native scales landingSpeed (82 m/s) by sqrt(mass / maxWeight 275 t), commanding
//     56-65 m/s at RTB weight (below Tu-160 stall speed). Replaced with mass-scaled Vref = clamp(109*sqrt(m/275t), 76, 112) m/s.
//  2. Overspeed final dive: native turningRadius=6500 m aims 19.5 km out at >200 m/s with wings swept and airbrakes
//     closed (throttle > 0). Replaced with a 9 km heavy-bomber intercept, <=35 deg bank cap, early airbrake decel
//     (throttle = 0 when overspeed), and early gear deployment (< 5 km, < 135 m/s).
//  3. Underground glideslope aimpoint & late 2 s flare: native lookahead projects below the runway near threshold.
//     Replaced on short final with a closed-loop 3 deg glideslope + exponential flare (14 m -> 0.70 m/s sink,
//     pitch clamped [-1.5, +9.2] deg for >= 3.5 deg tail-strike margin, wings level below 14 m).
//  4. Mid-runway bounce abort: native switches to Aborting_Landing and retracts gear on any >1 m skip.
//     Replaced with a touchdown-confirm flare hold (tdConfirm = 0.45 s) + safe bounce settle, and go-around gear lock
//     until radarAlt > 18 m and climb rate > +2 m/s.
//  5. Nose-gear brake slam & narrow-runway taxi U-turn: smooth nose derotation (2.2 deg/s), progressive braking
//     (0.25 before nosewheel down -> smooth ramp to 1.0 after nose contact), centerline yaw tracking down to < 11 m/s,
//     and post-landing taxi sharp-turn speed cap + narrow-runway U-turn guard.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    internal static class TU160AiLanding
    {
        // Enum values mirror native AIPilotLandingState.LandingMode exactly
        internal const int ModeJoiningPattern = 0;
        internal const int ModeTurningToFinal = 1;
        internal const int ModeStabilizedApproach = 2;
        internal const int ModeVerticalTouchdown = 3;
        internal const int ModeTouchedDown = 4;
        internal const int ModeAbortingLanding = 5;

        // Aerodynamic & control constants (calibrated directly to TU160QA proven landings: 92 m/s @ 139 t, 110 m/s @ 206 t)
        internal const float MaxWeightKg = 275000f;
        internal const float VRefAtMaxWeight = 128.0f;
        internal const float VRefMin = 82.0f;
        internal const float VRefMax = 124.0f;
        internal const float GlideAngleDeg = 3.0f;
        internal const float GlideTan = 0.05240778f;  // tan(3 deg)
        internal const float GlideSin = 0.05233596f;  // sin(3 deg)
        internal const float FlareAlt = 16.0f;        // wheel height (m) to start exponential flare (20 floated 600 to 1,300 m along the runway)
        internal const float FlareSinkMin = 1.00f;    // target touchdown vertical sink rate (m/s)
        internal const float FlareKick = 1.5f;        // initial pitch-trim kick on flare entry (deg)
        internal const float FlareGain = 2.0f;        // flare vertical-speed proportional pitch gain
        internal const float IdleAlt = 4.0f;          // wheel height (m) to cut throttle to idle/airbrakes
        internal const float PitchMinDeg = -1.5f;     // prevents nosewheel-first impact
        internal const float PitchMaxDeg = 9.5f;      // guarantees >= 3.2 deg margin vs 12.7 deg tail strike
        internal const float TdConfirmSec = 0.45f;    // keep flare law active until main gear stays down
        internal const float HoldNoseSec = 0.8f;      // hold attitude briefly after touchdown confirmation
        internal const float DerotateDegPerSec = 2.5f;
        internal const float PitchKp = 0.25f;
        internal const float PitchKi = 0.03f;
        internal const float PitchKd = 0.35f;

        // Cached reflection handles on native AIPilotLandingState / AIPilotTaxiState / LandingGear
        const BindingFlags BF = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        static readonly FieldInfo fLandingMode = typeof(AIPilotLandingState).GetField("landingMode", BF);
        static readonly FieldInfo fAirbase = typeof(AIPilotLandingState).GetField("airbase", BF);
        static readonly FieldInfo fRunwayUsage = typeof(AIPilotLandingState).GetField("runwayUsage", BF);
        static readonly FieldInfo fTimeOnGround = typeof(AIPilotLandingState).GetField("timeOnGround", BF);
        static readonly FieldInfo fTouchdownTime = typeof(AIPilotLandingState).GetField("touchdownTime", BF);
        static readonly FieldInfo fAdjustedSpeed = typeof(AIPilotLandingState).GetField("adjustedLandingSpeed", BF);
        static readonly FieldInfo fRunwayExit = typeof(AIPilotLandingState).GetField("runwayExitPoint", BF);
        static readonly FieldInfo fRequestedLanding = typeof(AIPilotLandingState).GetField("requestedLanding", BF);
        static readonly FieldInfo fReachedFinal = typeof(AIPilotLandingState).GetField("reachedFinal", BF);
        static readonly FieldInfo fAlignedTime = typeof(AIPilotLandingState).GetField("alignedTime", BF);
        static readonly FieldInfo fMissileAlerts = typeof(AIPilotLandingState).GetField("missileAlerts", BF);
        static readonly FieldInfo fControlsFilter = typeof(AIPilotLandingState).GetField("controlsFilter", BF);
        static readonly FieldInfo fAircraftParams = typeof(AIPilotLandingState).GetField("aircraftParameters", BF);
        static readonly MethodInfo mSwitchMode = typeof(AIPilotLandingState).GetMethod("SwitchMode", BF);
        static readonly FieldInfo fStateAircraft = typeof(PilotBaseState).GetField("aircraft", BF);
        static readonly FieldInfo fStatePilot = typeof(PilotBaseState).GetField("pilot", BF);
        static readonly FieldInfo fStateFuelChecker = typeof(PilotBaseState).GetField("fuelChecker", BF);
        static readonly MethodInfo mHasEnoughFuel = fStateFuelChecker?.FieldType.GetMethod("HasEnoughFuel", BF);

        static readonly FieldInfo fTaxiAirbase = typeof(AIPilotTaxiState).GetField("airbase", BF);
        static readonly FieldInfo fTaxiDisembark = typeof(AIPilotTaxiState).GetField("disembarking", BF);
        static readonly FieldInfo fTaxiExitPoint = typeof(AIPilotTaxiState).GetField("exitTaxiPoint", BF);
        static readonly FieldInfo fTaxiDestPoint = typeof(AIPilotTaxiState).GetField("destinationPoint", BF);
        static readonly FieldInfo fTaxiToRunway = typeof(AIPilotTaxiState).GetField("toRunway", BF);

        static readonly FieldInfo fGearCastPoint = typeof(LandingGear).GetField("castPoint", BF);
        static readonly FieldInfo fGearTravel = typeof(LandingGear).GetField("suspensionTravel", BF);
        static readonly FieldInfo fGearComp = typeof(LandingGear).GetField("compressionDistance", BF);

        sealed class StateData
        {
            public bool gearCached;
            public LandingGear noseGear;
            public LandingGear[] mainGears = Array.Empty<LandingGear>();

            public bool flareEntered;
            public float thetaTrim = float.NaN;
            public float pitchIntegral;
            public float thrTrim = 0.35f;

            public bool tdRecorded;
            public float mainDownAccum;
            public bool stray;                       // came down off the runway: brake to a stop, never taxi from there
            public float strayTime;                  // wheels down off the runway while the state still says approach
            public bool tdConfirmed;
            public float tdConfirmTime;
            public float tdPitch;
            public float derotateCmd;
            public float noseDownTime = -1f;
            public float rolloutTime;
            public float goAroundTime;
            public int longLandings;                 // approaches given up because the rest of the runway was too short to stop

            public void ResetApproach()
            {
                flareEntered = false;
                thetaTrim = float.NaN;
                pitchIntegral = 0f;
                thrTrim = 0.35f;
                tdRecorded = false;
                mainDownAccum = 0f;
                strayTime = 0f;
                stray = false;
                tdConfirmed = false;
                tdConfirmTime = 0f;
                tdPitch = 4f;
                derotateCmd = 4f;
                noseDownTime = -1f;
                rolloutTime = 0f;
                goAroundTime = 0f;
            }
        }

        static readonly Dictionary<int, StateData> States = new Dictionary<int, StateData>();

        internal static void DisposeAll()
        {
            States.Clear();
        }

        static StateData GetState(Aircraft a)
        {
            int id = a.GetInstanceID();
            if (!States.TryGetValue(id, out var st))
            {
                st = new StateData();
                States[id] = st;
            }
            if (!st.gearCached) CacheGears(a, st);
            return st;
        }

        static void RemoveState(Aircraft a)
        {
            if (a != null) States.Remove(a.GetInstanceID());
        }

        static void CacheGears(Aircraft a, StateData st)
        {
            st.gearCached = true;
            var all = a.GetComponentsInChildren<LandingGear>(true);
            var mains = new List<LandingGear>();
            for (int i = 0; i < all.Length; i++)
            {
                var g = all[i];
                if (g == null) continue;
                var cast = fGearCastPoint?.GetValue(g) as Transform;
                Vector3 loc = a.transform.InverseTransformPoint(cast != null ? cast.position : g.transform.position);
                if (loc.z > 3f) st.noseGear = g;
                else mains.Add(g);
            }
            st.mainGears = mains.ToArray();
        }

        // ------------------------------------------------------------------ Pure math helpers (unit-tested offline)

        internal static float ComputeVRef(float massKg)
        {
            if (float.IsNaN(massKg) || massKg <= 10000f) massKg = 140000f;
            float ratio = Mathf.Clamp(massKg / MaxWeightKg, 0.35f, 1.10f);
            return Mathf.Clamp(VRefAtMaxWeight * Mathf.Sqrt(ratio), VRefMin, VRefMax);
        }

        internal static float ComputeMinLandingRunway(float massKg)
        {
            // Native LandingState_SearchAirbase queries MinSize = takeoffDistance (2200 m), causing AI Tu-160s
            // to instantly eject when only 1900-2100 m runways (e.g. Maris 2006 m, Naval Base 1907 m) are friendly.
            // Tu-160 landing rollout is 1050-1450 m; require 1550 m at light RTB up to 1900 m at MTOW, still
            // rejecting short 800-1450 m highway/desert/crosswind strips.
            if (float.IsNaN(massKg) || massKg <= 10000f) massKg = 140000f;
            float frac = Mathf.Clamp01((massKg - 140000f) / 135000f);
            return Mathf.Clamp(1550f + frac * 350f, 1550f, 1900f);
        }

        internal static float ComputeApproachSpeedTarget(float vRef, float distBeforeTd)
        {
            // On the glide slope with idle power and airbrakes the aircraft loses about 1 m/s in 130 m (landing test of 2026-12-24). A steeper schedule left it 15 to 20 m/s too fast at the runway.
            float extra = Mathf.Clamp(Mathf.Max(distBeforeTd - 900f, 0f) * 0.006f, 0f, 45f);
            return vRef + extra;
        }

        /// <summary>Metres from the wheels on the ground to a standstill, from the three recorded roll-outs (905 m from 93 m/s).</summary>
        internal static float ComputeStopDistance(float speed) => 905f * (speed / 93f) * (speed / 93f);

        internal static float ComputeGlideslopeVs(float speed, float wheelAlt, float distBeforeTd, bool flare)
        {
            if (flare)
            {
                float hFrac = Mathf.Clamp01(wheelAlt / FlareAlt);
                return -Mathf.Max(FlareSinkMin, speed * GlideSin * hFrac);
            }
            float hGs = Mathf.Clamp(Mathf.Max(distBeforeTd, 0f) * GlideTan, 0f, 320f);
            float baseSink = -speed * GlideSin;
            float corr = Mathf.Clamp(0.14f * (hGs - wheelAlt), -2.2f, 2.2f);
            return Mathf.Clamp(baseSink + corr, -6.2f, 1.5f);
        }

        internal static float ComputePitchHold(float pitchCmdDeg, float pitchDeg, float pitchRateDeg, ref float integral, float dt)
        {
            float err = pitchCmdDeg - pitchDeg;
            integral = Mathf.Clamp(integral + err * dt, -10f, 10f);
            // Nuclear Option ControlInputs.pitch: negative = nose UP, positive = nose DOWN
            return Mathf.Clamp(-(PitchKp * err + PitchKi * integral - PitchKd * pitchRateDeg), -1f, 1f);
        }

        internal static float ComputeRollHold(float bankCmdDeg, float bankDeg, float rollRateDeg)
        {
            return Mathf.Clamp(0.045f * Mathf.DeltaAngle(bankDeg, bankCmdDeg) - 0.020f * rollRateDeg, -1f, 1f);
        }

        internal static float ComputeYawGround(float crossErrM, float headingErrDeg, float yawRateDeg)
        {
            return Mathf.Clamp(-(0.06f * crossErrM + 0.10f * headingErrDeg + 0.05f * yawRateDeg), -1f, 1f);
        }

        internal static float ComputeLocalizerInterceptDeg(float crossErrM, float crossVelMs, float maxInterceptDeg)
        {
            // Predictive lead-time PD localizer (tau = 6.5 s) matched to Tu-160 6.5 deg/s roll inertia:
            // commands rollout ~6.5 s before crossing centerline so a 200t bomber locks onto 0.0 m with zero overshoot.
            float ePred = crossErrM + crossVelMs * 6.5f;
            float kCross = Mathf.Lerp(0.18f, 0.065f, Mathf.Clamp01((Mathf.Abs(ePred) - 40f) / 300f));
            return Mathf.Clamp(-kCross * ePred, -maxInterceptDeg, maxInterceptDeg);
        }

        internal static float ComputeCourseBankCmd(float courseErrDeg, float maxBankDeg)
        {
            // courseErrDeg > 0 means current track is RIGHT of desired course -> bank LEFT (< 0).
            return Mathf.Clamp(-1.35f * courseErrDeg, -maxBankDeg, maxBankDeg);
        }

        internal static float ComputeProgressiveBrake(bool noseDown, float timeSinceNoseDown, float pitchDeg, float rolloutTime)
        {
            // Keep braking gentle on the 12 main wheels until the nosewheel is firmly on the runway
            // so braking pitch-down never spikes nose strut compression past its 0.85 m break limit.
            if (!noseDown && pitchDeg > 2.2f && rolloutTime < 3.0f)
                return 0.25f;
            float tRamp = noseDown ? Mathf.Max(0f, timeSinceNoseDown) : Mathf.Max(0f, rolloutTime - 2.2f);
            return Mathf.Clamp(0.35f + tRamp * 0.65f, 0.25f, 1.0f);
        }

        internal static bool ShouldAbortFromBounce(float wheelAlt, float remainingRunwayM, float speed)
        {
            if (wheelAlt > 4.5f) return true;
            if (wheelAlt > 1.6f && remainingRunwayM < 650f && speed > 45f) return true;
            return false;
        }

        internal static bool CanRetractGearOnGoAround(float radarAlt, float verticalSpeed, float goAroundSec)
        {
            return radarAlt > 18f && verticalSpeed > 2.0f && goAroundSec > 2.5f;
        }

        internal static bool IsUnsafeRunwayUTurn(bool onLandingRunway, float steerAngleDeg, float speed)
        {
            // A 54.1 m long / 55.7 m wingspan bomber cannot safely execute a >95 deg U-turn on a 50 m runway.
            return onLandingRunway && Mathf.Abs(steerAngleDeg) > 95f && speed < 14f;
        }

        // ------------------------------------------------------------------ Live telemetry helpers

        static bool IsOwnedAI(Aircraft a)
        {
            return TU160RuntimePlugin.Owned(a) && !a.remoteSim && a.Player == null && a.rb != null;
        }

        static float ReadPitchDeg(Aircraft a) => Mathf.DeltaAngle(0f, -a.transform.eulerAngles.x);
        static float ReadBankDeg(Aircraft a) => Mathf.DeltaAngle(0f, -a.transform.eulerAngles.z);
        static Vector3 ReadLocalOmegaDeg(Aircraft a) => a.transform.InverseTransformDirection(a.rb.angularVelocity) * Mathf.Rad2Deg;

        static float ReadGearCompression(LandingGear g)
        {
            if (g == null || fGearComp == null) return 0f;
            try { return (float)fGearComp.GetValue(g); } catch { return 0f; }
        }

        static bool AnyMainDown(StateData st)
        {
            for (int i = 0; i < st.mainGears.Length; i++)
            {
                var g = st.mainGears[i];
                if (g != null && (g.WeightOnWheel(0.02f) || ReadGearCompression(g) > 0.01f)) return true;
            }
            return false;
        }

        static bool NoseDown(StateData st)
        {
            return st.noseGear != null && (st.noseGear.WeightOnWheel(0.02f) || ReadGearCompression(st.noseGear) > 0.01f);
        }

        static float MeasureWheelHeight(Aircraft a, StateData st, float runwayY)
        {
            if (AnyMainDown(st) || NoseDown(st)) return 0f;
            float best = float.PositiveInfinity;
            int mask = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask;
            for (int i = 0; i < st.mainGears.Length; i++)
            {
                var g = st.mainGears[i];
                if (g == null) continue;
                var cast = fGearCastPoint?.GetValue(g) as Transform;
                if (cast == null) continue;
                float travel = fGearTravel != null ? (float)fGearTravel.GetValue(g) : 1.2f;
                if (Physics.Raycast(cast.position, Vector3.down, out var hit, 400f, mask, QueryTriggerInteraction.Ignore))
                    best = Mathf.Min(best, Mathf.Max(0f, hit.distance - travel));
            }
            if (!float.IsInfinity(best)) return best;
            float geom = Mathf.Max(0f, a.transform.position.y - runwayY - a.definition.spawnOffset.y);
            return Mathf.Min(Mathf.Max(0f, a.radarAlt), geom);
        }

        static float SampleTerrainFloor(Vector3 pos, Vector3 curDirHoriz, Vector3 desDirHoriz, float fallbackY)
        {
            float maxY = fallbackY;
            int mask = (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask;
            float[] dists = { 0f, 450f, 1000f, 1700f, 2400f };
            Vector3 curRight = new Vector3(curDirHoriz.z, 0f, -curDirHoriz.x);
            for (int i = 0; i < dists.Length; i++)
            {
                float d = dists[i];
                Vector3 p1 = pos + curDirHoriz * d;
                p1.y = Mathf.Max(pos.y + 1200f, fallbackY + 1500f);
                if (Physics.Raycast(p1, Vector3.down, out var h1, 5000f, mask, QueryTriggerInteraction.Ignore))
                    maxY = Mathf.Max(maxY, h1.point.y);

                if (d >= 450f)
                {
                    Vector3 p2 = pos + desDirHoriz * d;
                    p2.y = p1.y;
                    if (Physics.Raycast(p2, Vector3.down, out var h2, 5000f, mask, QueryTriggerInteraction.Ignore))
                        maxY = Mathf.Max(maxY, h2.point.y);

                    // Lateral turn-arc wingtip check (+/- 350 m) so banked turns never clip mountain ridges
                    for (int s = -1; s <= 1; s += 2)
                    {
                        Vector3 p3 = pos + curDirHoriz * d + curRight * (s * 350f);
                        p3.y = p1.y;
                        if (Physics.Raycast(p3, Vector3.down, out var h3, 5000f, mask, QueryTriggerInteraction.Ignore))
                            maxY = Mathf.Max(maxY, h3.point.y);
                    }
                }
            }
            return maxY;
        }

        const float PatternRadius = 3000f, PatternDistance = 8000f;
        /// <summary>Aim of the pattern as metres along the runway from the touchdown point (returned) and beside its axis.</summary>
        internal static float PatternAim(float along, float cross, out float aimCross)
        {
            float vx = -cross, vz = -PatternDistance - along, d = Mathf.Sqrt(vx * vx + vz * vz);
            float angle = Mathf.Acos(Mathf.Clamp(vz / Mathf.Max(d, 1f), -1f, 1f));
            float reach = (Mathf.Sin(angle - Mathf.PI / 2f) + 1f) * PatternRadius * 2f;
            float side = Mathf.Clamp(Mathf.Atan2(-vx, vz), -Mathf.PI / 2f, Mathf.PI / 2f);
            aimCross = reach * Mathf.Sin(side);
            return -PatternDistance - reach * Mathf.Cos(side);
        }

        static void ApplyGuidedFlight(
            Aircraft a, StateData st, ControlInputs inputs, float dt,
            Vector3 desDirHoriz, float altTarget, float terrainFloorY, float terrainMarginM,
            float vsBase, float minVs, float maxVs,
            float vTarget, float vRef, float fwdAirspeed, float maxBankDeg, float minPitchDeg, float maxPitchDeg)
        {
            Vector3 vHoriz = a.rb.velocity;
            vHoriz.y = 0f;
            Vector3 curDir = vHoriz.sqrMagnitude > 25f
                ? vHoriz.normalized
                : new Vector3(a.transform.forward.x, 0f, a.transform.forward.z).normalized;

            // Active terrain-clearance priority: if high terrain/ridge lies ahead along our flight path,
            // climb aggressively (~15 deg climb angle at full power) while still allowing safe valley turn-back!
            bool terrainPullup = terrainMarginM > 0f && (a.transform.position.y < terrainFloorY + terrainMarginM * 0.85f);
            float effAltTarget = terrainMarginM > 0f ? Mathf.Max(altTarget, terrainFloorY + terrainMarginM) : altTarget;
            float effMaxBank = terrainPullup ? (a.radarAlt < 180f ? Mathf.Min(maxBankDeg, 12f) : Mathf.Min(maxBankDeg, 26f)) : maxBankDeg;
            float climbCap = Mathf.Clamp(a.speed * 0.28f, 22f, 55f);
            float effMaxVs = terrainPullup ? Mathf.Max(maxVs, climbCap) : maxVs;
            float effMaxPitch = terrainPullup ? Mathf.Max(maxPitchDeg, 18.0f) : maxPitchDeg;

            float courseErrDeg = Mathf.Atan2(
                curDir.x * desDirHoriz.z - curDir.z * desDirHoriz.x,
                curDir.x * desDirHoriz.x + curDir.z * desDirHoriz.z) * Mathf.Rad2Deg;
            float bankCmd = ComputeCourseBankCmd(courseErrDeg, effMaxBank);

            float vy = a.rb.velocity.y;
            float vsCmd = terrainPullup
                ? Mathf.Clamp(0.28f * (effAltTarget - a.transform.position.y), 14f, effMaxVs)
                : Mathf.Clamp(vsBase + 0.16f * (effAltTarget - a.transform.position.y), minVs, effMaxVs);
            float vsErr = vsCmd - vy;
            float pitchDeg = ReadPitchDeg(a);
            float bankDeg = ReadBankDeg(a);
            if (float.IsNaN(st.thetaTrim)) st.thetaTrim = Mathf.Clamp(pitchDeg, minPitchDeg, effMaxPitch);
            st.thetaTrim = Mathf.Clamp(st.thetaTrim + 0.45f * vsErr * dt, minPitchDeg, effMaxPitch);
            float bankLiftComp = Mathf.Clamp(Mathf.Abs(bankDeg) * 0.06f, 0f, 2.2f);
            float pitchCmd = Mathf.Clamp(st.thetaTrim + 1.15f * vsErr + bankLiftComp, minPitchDeg, effMaxPitch);

            Vector3 omega = ReadLocalOmegaDeg(a);
            inputs.pitch = ComputePitchHold(pitchCmd, pitchDeg, -omega.x, ref st.pitchIntegral, dt);
            inputs.roll = ComputeRollHold(bankCmd, bankDeg, -omega.z);
            inputs.yaw = Mathf.Clamp(-0.04f * omega.y, -0.25f, 0.25f);

            if (terrainPullup)
            {
                inputs.throttle = 1.0f;
            }
            else
            {
                float speedErr = vTarget - fwdAirspeed;
                if (speedErr < -2.0f)
                {
                    inputs.throttle = 0f; // opens dorsal airbrakes smoothly
                }
                else
                {
                    st.thrTrim = Mathf.Clamp(st.thrTrim + 0.03f * speedErr * dt, 0.05f, 0.85f);
                    float thr = st.thrTrim + 0.06f * speedErr;
                    if (fwdAirspeed < vRef - 4f) thr = Mathf.Max(thr, 0.72f);
                    inputs.throttle = Mathf.Clamp(thr, 0.05f, 0.92f);
                }
            }
            inputs.brake = 0f;
            a.FilterInputs();
        }

        static int GetMode(AIPilotLandingState state) => fLandingMode != null ? (int)fLandingMode.GetValue(state) : -1;

        static void SetMode(AIPilotLandingState state, int mode)
        {
            if (mSwitchMode != null && fLandingMode != null)
            {
                object enumVal = Enum.ToObject(fLandingMode.FieldType, mode);
                mSwitchMode.Invoke(state, new[] { enumVal });
            }
        }

        // ------------------------------------------------------------------ Harmony patches

        [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.EnterState))]
        static class PatchEnterLanding
        {
            static void Postfix(AIPilotLandingState __instance, Pilot pilot)
            {
                if (pilot == null || !IsOwnedAI(pilot.aircraft)) return;
                try
                {
                    var st = GetState(pilot.aircraft);
                    st.ResetApproach();
                    float vRef = ComputeVRef(pilot.aircraft.GetMass());
                    fAdjustedSpeed?.SetValue(__instance, vRef);
                }
                catch { }
            }
        }

        [HarmonyPatch(typeof(AIPilotLandingState), "LandingState_SearchAirbase")]
        static class PatchSearchAirbase
        {
            static bool Prefix(AIPilotLandingState __instance)
            {
                try
                {
                    var a = fStateAircraft?.GetValue(__instance) as Aircraft;
                    if (!IsOwnedAI(a)) return true;
                    if (GetMode(__instance) != ModeJoiningPattern) return false;

                    float mass = a.GetMass();
                    float vRef = ComputeVRef(mass);
                    fAdjustedSpeed?.SetValue(__instance, vRef);

                    var q = new RunwayQuery
                    {
                        RunwayType = RunwayQueryType.Landing,
                        MinSize = ComputeMinLandingRunway(mass),
                        LandingSpeed = vRef,
                        TailHook = a.weaponManager != null && a.weaponManager.HasTailHook()
                    };
                    var ab = a.NetworkHQ != null ? a.NetworkHQ.GetNearestAirbase(a.transform.position, q) : null;
                    fAirbase?.SetValue(__instance, ab);
                    Airbase.Runway.RunwayUsage? usage = ab != null ? ab.RequestLanding(a, q) : null;
                    if (usage.HasValue)
                    {
                        fRunwayUsage?.SetValue(__instance, usage.Value);
                    }
                    else
                    {
                        a.StartEjectionSequence();
                        var pilot = fStatePilot?.GetValue(__instance) as Pilot;
                        pilot?.SwitchState(null);
                    }
                    return false;
                }
                catch
                {
                    return true;
                }
            }
        }

        [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.LeaveState))]
        static class PatchLeaveLanding
        {
            static void Prefix(AIPilotLandingState __instance)
            {
                try
                {
                    var a = fStateAircraft?.GetValue(__instance) as Aircraft;
                    if (a != null) RemoveState(a);
                }
                catch { }
            }
        }

        [HarmonyPatch(typeof(AIPilotLandingState), "LandingState_CheckMode")]
        static class PatchLandingCheckMode
        {
            static bool Prefix(AIPilotLandingState __instance)
            {
                try
                {
                    var a = fStateAircraft?.GetValue(__instance) as Aircraft;
                    if (!IsOwnedAI(a)) return true;
                    var pilot = fStatePilot?.GetValue(__instance) as Pilot;
                    if (pilot == null) return true;

                    var ab = fAirbase?.GetValue(__instance) as Airbase;
                    var usage = (Airbase.Runway.RunwayUsage)fRunwayUsage.GetValue(__instance);
                    var st = GetState(a);
                    int mode = GetMode(__instance);
                    float vRef = ComputeVRef(a.GetMass());
                    fAdjustedSpeed?.SetValue(__instance, vRef);

                    // Missile-evasion interrupt only when safely airborne (>60 m AGL) and fuel allows
                    var alerts = fMissileAlerts?.GetValue(__instance) as List<Missile>;
                    var fc = fStateFuelChecker?.GetValue(__instance);
                    bool enoughFuel = fc != null && mHasEnoughFuel != null && (bool)mHasEnoughFuel.Invoke(fc, null);
                    if (a.radarAlt > 60f && alerts != null && alerts.Count > 0 && enoughFuel)
                    {
                        bool req = fRequestedLanding != null && (bool)fRequestedLanding.GetValue(__instance);
                        if (ab != null && req && usage.Runway != null)
                        {
                            ab.RpcRegisterUsage(a, isUsing: false, usage.Runway.index);
                            fRequestedLanding?.SetValue(__instance, false);
                        }
                        pilot.SwitchState(pilot.AICombatState);
                        return false;
                    }

                    // Keep runway suitability & airborne traffic separation during Stabilized_Approach
                    if (mode == ModeStabilizedApproach && usage.Runway != null)
                    {
                        var prm = fAircraftParams?.GetValue(__instance) as AircraftParameters;
                        float wheelAlt = MeasureWheelHeight(a, st, usage.GetTouchdownPoint().ToLocalPosition().y);
                        if (prm != null && !AnyMainDown(st) && wheelAlt > 12f)
                        {
                            var q = new RunwayQuery
                            {
                                RunwayType = RunwayQueryType.Landing,
                                MinSize = ComputeMinLandingRunway(a.GetMass()),
                                LandingSpeed = vRef,
                                TailHook = a.weaponManager != null && a.weaponManager.HasTailHook()
                            };
                            if (!usage.Runway.IsSuitable(q))
                            {
                                st.goAroundTime = 0f;
                                SetMode(__instance, ModeAbortingLanding);
                                return false;
                            }
                            foreach (Aircraft other in usage.Runway.GetLandingList())
                            {
                                if (other == null || other == a || other.rb == null) continue;
                                Vector3 relPos = other.transform.position - a.transform.position;
                                if (Vector3.Dot(relPos, a.transform.forward) < 0f) continue;
                                float closeSpd = (a.rb.velocity - other.rb.velocity).magnitude;
                                if (closeSpd > (relPos.magnitude - 200f) * 0.1f)
                                {
                                    st.goAroundTime = 0f;
                                    SetMode(__instance, ModeAbortingLanding);
                                    return false;
                                }
                            }
                        }
                    }

                    // Safe go-around exit: NEVER switch out of Aborting_Landing near the ground!
                    if (mode == ModeAbortingLanding)
                    {
                        bool req = fRequestedLanding != null && (bool)fRequestedLanding.GetValue(__instance);
                        if (ab != null && req && usage.Runway != null)
                        {
                            ab.RpcRegisterUsage(a, isUsing: false, usage.Runway.index);
                            fRequestedLanding?.SetValue(__instance, false);
                        }
                        var cf = fControlsFilter?.GetValue(__instance) as ControlsFilter;
                        if (cf != null && cf.IsAutoHoverEnabled()) cf.SetAutoHover(false);

                        if (a.radarAlt > 90f && a.rb.velocity.y > 0f && st.goAroundTime > 5f &&
                            (a.speed > vRef + 18f || st.goAroundTime > 12f))
                        {
                            st.ResetApproach();
                            fReachedFinal?.SetValue(__instance, false);
                            var prm = fAircraftParams?.GetValue(__instance) as AircraftParameters;
                            if (prm != null && a.speed > prm.cornerSpeed * 0.78f && pilot.AICombatState != null)
                                pilot.SwitchState(pilot.AICombatState);
                            else
                                SetMode(__instance, ModeJoiningPattern);
                        }
                    }

                    return false;
                }
                catch
                {
                    return true;
                }
            }
        }

        [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState))]
        static class PatchLandingFixedUpdate
        {
            static bool Prefix(AIPilotLandingState __instance, Pilot pilot)
            {
                if (pilot == null || !IsOwnedAI(pilot.aircraft)) return true;
                try
                {
                    return !StepTu160Landing(__instance, pilot);
                }
                catch (Exception e)
                {
                    TU160RuntimePlugin.Log?.LogWarning("[TU160AiLanding] fallback to native: " + e.Message);
                    return true;
                }
            }
        }

        static bool StepTu160Landing(AIPilotLandingState state, Pilot pilot)
        {
            var a = pilot.aircraft;
            var inputs = a.GetInputs();
            if (inputs == null || fRunwayUsage == null) return false;

            var usage = (Airbase.Runway.RunwayUsage)fRunwayUsage.GetValue(state);
            if (usage.Runway == null || usage.Runway.Start == null || usage.Runway.End == null) return false;

            var st = GetState(a);
            int mode = GetMode(state);
            float dt = Time.fixedDeltaTime;
            float mass = a.GetMass();
            float vRef = ComputeVRef(mass);
            fAdjustedSpeed?.SetValue(state, vRef);

            // Runway local geometry (horizontal unit direction rwDir from Start -> End)
            Vector3 rwStart = usage.GetStart().position;
            Vector3 rwEnd = usage.GetEnd().position;
            Vector3 rwDir = rwEnd - rwStart;
            float rwLen = Mathf.Max(100f, new Vector2(rwDir.x, rwDir.z).magnitude);
            rwDir.y = 0f;
            rwDir.Normalize();
            Vector3 rwRight = new Vector3(rwDir.z, 0f, -rwDir.x); // + right of runway centerline
            Vector3 tdLocal = usage.GetTouchdownPoint().ToLocalPosition();
            float rwElev = tdLocal.y;

            Vector3 relTd = a.transform.position - tdLocal;
            float alongFromTd = relTd.x * rwDir.x + relTd.z * rwDir.z; // negative before touchdown, positive past
            float distBeforeTd = -alongFromTd;
            float crossErr = relTd.x * rwRight.x + relTd.z * rwRight.z; // + right of centerline
            float remainingRw = (rwEnd.x - a.transform.position.x) * rwDir.x + (rwEnd.z - a.transform.position.z) * rwDir.z;
            float spd = a.rb.velocity.magnitude;
            Vector3 airVel = a.rb.velocity - (NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.GetWind(a.GlobalPosition()) : Vector3.zero);
            float fwdAirspeed = Mathf.Max(0f, Vector3.Dot(a.transform.forward, airVel));
            float vy = a.rb.velocity.y;
            float wheelAlt = MeasureWheelHeight(a, st, rwElev);

            Vector3 fHoriz = a.transform.forward;
            float headingErr = Mathf.Atan2(fHoriz.x * rwDir.z - fHoriz.z * rwDir.x, fHoriz.x * rwDir.x + fHoriz.z * rwDir.z) * Mathf.Rad2Deg;
            Vector3 vHoriz = a.rb.velocity;
            float trackErr = new Vector2(vHoriz.x, vHoriz.z).magnitude < 5f
                ? headingErr
                : Mathf.Atan2(vHoriz.x * rwDir.z - vHoriz.z * rwDir.x, vHoriz.x * rwDir.x + vHoriz.z * rwDir.z) * Mathf.Rad2Deg;

            float crossVel = a.rb.velocity.x * rwRight.x + a.rb.velocity.z * rwRight.z; // + drifting right

            Vector3 curVelH = a.rb.velocity;
            curVelH.y = 0f;
            Vector3 curDirH = curVelH.sqrMagnitude > 25f
                ? curVelH.normalized
                : new Vector3(a.transform.forward.x, 0f, a.transform.forward.z).normalized;

            // ---- MODE 0: JOINING PATTERN (direct 38-deg-bank flight director to 6.5 km intercept with full mountain CFIT guard!)
            if (mode == ModeJoiningPattern)
            {
                // Retract gear cleanly when climbing/rejoining pattern at safe height
                if (a.radarAlt > 28f && vy > -1f && a.gearState == LandingGear.GearState.LockedExtended)
                    a.SetGear(false);

                // Same shape as the stock pattern: from behind straight to the point on the centreline, from every other side round it, so that the
                // aircraft meets the centreline at a flat angle. A straight run to the point met it at right angles, overshot by 2.5 km and circled for ever.
                Vector3 aimPt = tdLocal + PatternAim(alongFromTd, crossErr, out float aimCross) * rwDir + aimCross * rwRight;

                Vector3 toAim = aimPt - a.transform.position;
                toAim.y = 0f;
                float distToAim = toAim.magnitude;
                Vector3 desDir = distToAim > 10f ? (toAim / distToAim) : rwDir;
                float floorY = SampleTerrainFloor(a.transform.position, curDirH, desDir, rwElev);
                float altTarget = rwElev + 440f;
                float vTarget = Mathf.Clamp(vRef + 40f + distToAim * 0.004f, 138f, 185f);

                ApplyGuidedFlight(a, st, inputs, dt, desDir, altTarget, floorY, 280f, 0f, -10f, 12f, vTarget, vRef, fwdAirspeed, 38f, -7f, 10f);

                // Transition to Turning_to_Final once in front of runway approaching the intercept corridor
                // or, coming in from the side, where the turn onto the centreline has to begin
                float turnRadius = spd * spd / (9.81f * Mathf.Tan(30f * Mathf.Deg2Rad));
                float turnLead = turnRadius * (1f - Mathf.Cos(Mathf.Abs(trackErr) * Mathf.Deg2Rad)) + 300f;
                // (not farther out than 14 km: the search for a better base only runs in this mode)
                if ((distBeforeTd > 4800f && distBeforeTd < 14000f && crossErr * trackErr < 0f && Mathf.Abs(trackErr) <= 120f && Mathf.Abs(crossErr) <= turnLead) ||
                    (distBeforeTd > 3200f && distBeforeTd < 11000f && Mathf.Abs(crossErr) < 2500f && Mathf.Abs(trackErr) < 30f))
                    SetMode(state, ModeTurningToFinal);
                return true;
            }

            // ---- MODE 1: TURNING TO FINAL (direct ILS localizer intercept + glideslope + early gear down + terrain guard)
            if (mode == ModeTurningToFinal)
            {
                if (distBeforeTd < 700f && (Mathf.Abs(crossErr) > 120f || Mathf.Abs(trackErr) > 25f))
                {
                    fReachedFinal?.SetValue(state, false);
                    SetMode(state, ModeJoiningPattern);
                    return true;
                }

                float interceptDeg = ComputeLocalizerInterceptDeg(crossErr, crossVel, 48f);
                Vector3 desDir = (Quaternion.AngleAxis(interceptDeg, Vector3.up) * rwDir).normalized;
                if (Mathf.Abs(crossErr) < 700f) fReachedFinal?.SetValue(state, true);

                float gsAlt = rwElev + a.definition.spawnOffset.y + Mathf.Clamp(distBeforeTd * GlideTan, 60f, 520f);
                float floorY = SampleTerrainFloor(a.transform.position, curDirH, desDir, rwElev);
                float terrMargin = distBeforeTd > 2800f ? 220f : (distBeforeTd > 1500f ? 80f : 0f);
                float vTarget = Mathf.Clamp(ComputeApproachSpeedTarget(vRef, distBeforeTd), vRef + 8f, 158f);

                if (distBeforeTd < 5500f && spd < 142f && a.gearState == LandingGear.GearState.LockedRetracted)
                    a.SetGear(true);

                float turnBank = (distBeforeTd > 2600f && a.radarAlt > 120f) ? 35f : 26f;
                float minVsTurn = wheelAlt > 100f ? -12.0f : -7.5f;
                float minPitchTurn = wheelAlt > 100f ? -7.5f : -5.0f;
                ApplyGuidedFlight(a, st, inputs, dt, desDir, gsAlt, floorY, terrMargin, -spd * GlideSin, minVsTurn, 8.0f, vTarget, vRef, fwdAirspeed, turnBank, minPitchTurn, 9.5f);

                if (distBeforeTd > 800f && distBeforeTd < 8500f && Mathf.Abs(crossErr) < 350f && Mathf.Abs(trackErr) < 18f)
                {
                    st.flareEntered = false;
                    st.tdRecorded = false;
                    st.tdConfirmed = false;
                    st.mainDownAccum = 0f;
                    SetMode(state, ModeStabilizedApproach);
                }
                return true;
            }

            // ---- MODE 2: STABILIZED APPROACH (continuous 3.0 deg glideslope + localizer + exponential flare!)
            if (mode == ModeStabilizedApproach)
            {
                // Deploy gear early so gear drag stabilizes speed and gear is locked down well before threshold
                if (distBeforeTd < 5800f && spd < 145f && a.gearState == LandingGear.GearState.LockedRetracted)
                    a.SetGear(true);

                // Register runway usage cleanly within 3 km
                var ab = fAirbase?.GetValue(state) as Airbase;
                bool req = fRequestedLanding != null && (bool)fRequestedLanding.GetValue(state);
                if (!req && ab != null && distBeforeTd < 3000f)
                {
                    fRequestedLanding?.SetValue(state, true);
                    ab.RpcRegisterUsage(a, isUsing: true, usage.Runway.index);
                }

                float tTd = Mathf.Clamp(distBeforeTd / Mathf.Max(spd, 20f), -10f, 30f);
                fTouchdownTime?.SetValue(state, tTd);

                bool mainDown = AnyMainDown(st);
                bool onRwBounds = alongFromTd > -350f && remainingRw > 200f && Mathf.Abs(crossErr) < usage.Runway.GetWidth() * 0.7f + 18f;

                // Immediate, zero-delay touchdown transition when wheels contact tarmac!
                // Off the runway there was no way out of this mode: it held flying speed across the fields. Half a second of wheel contact now ends the flight there too.
                st.strayTime = mainDown && !onRwBounds ? st.strayTime + dt : 0f;
                if ((mainDown || wheelAlt < 0.25f) && onRwBounds || st.strayTime > 0.5f)
                {
                    st.stray = !onRwBounds;
                    st.strayTime = 0f;
                    st.tdRecorded = true;
                    st.tdPitch = Mathf.Clamp(ReadPitchDeg(a), 0f, PitchMaxDeg);
                    st.derotateCmd = st.tdPitch;
                    st.mainDownAccum = mainDown ? dt : 0f;
                    st.tdConfirmed = false;
                    st.rolloutTime = 0f;
                    st.noseDownTime = NoseDown(st) ? 0f : -1f;
                    fTimeOnGround?.SetValue(state, 0f);
                    SetMode(state, ModeTouchedDown);
                    return StepTouchedDown(state, pilot, a, st, usage, inputs, dt, vRef, rwDir, rwEnd, rwElev, crossErr, headingErr, remainingRw, spd, vy, wheelAlt);
                }

                // Safe missed-approach / go-around guard (only while still clearly airborne and unrecoverable)
                float minRemRw = Mathf.Min(900f, rwLen * 0.48f);
                bool unsafeShortFinal = !mainDown && wheelAlt > 1.5f && (
                    remainingRw < minRemRw ||
                    (alongFromTd > 450f && wheelAlt > 8f) ||
                    (distBeforeTd < 220f && Mathf.Abs(crossErr) > usage.Runway.GetWidth() * 0.65f + 16f) ||
                    (distBeforeTd < 350f && fwdAirspeed > vRef + 34f && wheelAlt > 6f));
                // Too fast to stop on what is left: a second approach can be slower. Twice at most, so that nobody circles for ever.
                if (!unsafeShortFinal && !mainDown && wheelAlt > 1f && st.longLandings < 2 && fwdAirspeed > vRef + 5f && remainingRw < ComputeStopDistance(spd))
                {
                    st.longLandings++;
                    unsafeShortFinal = true;
                }
                if (unsafeShortFinal)
                {
                    st.goAroundTime = 0f;
                    SetMode(state, ModeAbortingLanding);
                    return StepGoAround(state, pilot, a, st, inputs, dt, vRef, rwDir, vy);
                }

                // Disciplined approach speed profile with automatic airbrakes (throttle = 0) when fast
                float vTarget = ComputeApproachSpeedTarget(vRef, distBeforeTd);
                bool outerApproach = distBeforeTd > 2800f || Mathf.Abs(crossErr) > 80f || wheelAlt > 180f;

                if (outerApproach)
                {
                    // Outer stabilized approach: direct predictive ILS localizer + high-capture glideslope descent
                    float maxLocDeg = (wheelAlt > 75f && Mathf.Abs(crossErr) > 150f) ? 42f : 30f;
                    float interceptDeg = ComputeLocalizerInterceptDeg(crossErr, crossVel, maxLocDeg);
                    Vector3 desDir = (Quaternion.AngleAxis(interceptDeg, Vector3.up) * rwDir).normalized;
                    float altTarget = rwElev + a.definition.spawnOffset.y + Mathf.Clamp(Mathf.Max(distBeforeTd, 0f) * GlideTan, 10f, 450f);
                    float maxBank = (wheelAlt > 75f && Mathf.Abs(crossErr) > 150f) ? 30f : (distBeforeTd < 2500f ? 22f : 28f);
                    // Strict wingtip clearance for 55.7 m wingspan: taper bank down to 0 deg below 18 m wheel height
                    if (wheelAlt < 45f)
                        maxBank = Mathf.Min(maxBank, Mathf.Lerp(0f, 12f, Mathf.Clamp01((wheelAlt - 18f) / 27f)));
                    float minVsOut = wheelAlt > 90f ? -12.0f : -7.0f;
                    float minPitchOut = wheelAlt > 90f ? -7.5f : -4.8f;
                    float floorY = distBeforeTd > 2000f ? SampleTerrainFloor(a.transform.position, curDirH, desDir, rwElev) : rwElev;
                    float terrMargin = distBeforeTd > 2400f ? 140f : 0f;
                    ApplyGuidedFlight(a, st, inputs, dt, desDir, altTarget, floorY, terrMargin, -spd * GlideSin, minVsOut, 4.0f, vTarget, vRef, fwdAirspeed, maxBank, minPitchOut, PitchMaxDeg);
                    return true;
                }

                // Inner stabilized approach + smooth closed-loop flare (proven TU160QA heavy-bomber control law!)
                bool flare = wheelAlt <= FlareAlt || distBeforeTd < 40f;
                float pitchMin = wheelAlt > 25f ? -4.5f : PitchMinDeg;
                if (flare && !st.flareEntered)
                {
                    st.flareEntered = true;
                    if (!float.IsNaN(st.thetaTrim)) st.thetaTrim = Mathf.Clamp(st.thetaTrim + FlareKick, pitchMin, PitchMaxDeg);
                }

                float vsCmd = ComputeGlideslopeVs(spd, wheelAlt, distBeforeTd, flare);
                float vsErr = vsCmd - vy;
                float pitchDeg = ReadPitchDeg(a);
                if (float.IsNaN(st.thetaTrim)) st.thetaTrim = Mathf.Clamp(pitchDeg, pitchMin, PitchMaxDeg);
                st.thetaTrim = Mathf.Clamp(st.thetaTrim + (flare ? 0.80f : 0.40f) * vsErr * dt, pitchMin, PitchMaxDeg);
                float pitchCmd = Mathf.Clamp(st.thetaTrim + (flare ? FlareGain : 1.20f) * vsErr, pitchMin, PitchMaxDeg);

                Vector3 omega = ReadLocalOmegaDeg(a);
                inputs.pitch = ComputePitchHold(pitchCmd, pitchDeg, -omega.x, ref st.pitchIntegral, dt);

                // Smooth throttle to idle in final flare; active stall-protected PI speed hold above IdleAlt
                if (wheelAlt < IdleAlt || (flare && wheelAlt < IdleAlt * 1.35f))
                {
                    inputs.throttle = 0f;
                }
                else
                {
                    float speedErr = vTarget - fwdAirspeed;
                    if (speedErr < -2.2f)
                    {
                        inputs.throttle = 0f; // deploy dorsal airbrakes
                    }
                    else
                    {
                        st.thrTrim = Mathf.Clamp(st.thrTrim + 0.03f * speedErr * dt, 0.05f, 0.85f);
                        float thr = st.thrTrim + 0.06f * speedErr;
                        if (fwdAirspeed < vRef - 4f) thr = Mathf.Max(thr, 0.65f);
                        inputs.throttle = Mathf.Clamp(thr, 0.05f, 0.90f);
                    }
                }
                inputs.brake = 0f;

                // Keep wings strictly level inside flare (55.7 m wingspan!), damped localizer capture above flare
                float psiTarget = ComputeLocalizerInterceptDeg(crossErr, crossVel, 12f);
                float maxRoll = flare ? 0f : Mathf.Lerp(3f, 14f, Mathf.Clamp01((wheelAlt - FlareAlt) / 35f));
                float bankCmd = flare ? 0f : Mathf.Clamp(Mathf.DeltaAngle(trackErr, psiTarget), -maxRoll, maxRoll);
                inputs.roll = ComputeRollHold(bankCmd, ReadBankDeg(a), -omega.z);
                inputs.yaw = flare
                    ? Mathf.Clamp(-(0.06f * headingErr + 0.03f * crossErr + 0.04f * omega.y), -0.55f, 0.55f)
                    : Mathf.Clamp(-0.03f * headingErr, -0.25f, 0.25f);

                a.FilterInputs();
                return true;
            }

            // ---- MODE 4: TOUCHED DOWN (anti-bounce settle + smooth nose derotation + nose-safe progressive braking)
            if (mode == ModeTouchedDown)
            {
                return StepTouchedDown(state, pilot, a, st, usage, inputs, dt, vRef, rwDir, rwEnd, rwElev, crossErr, headingErr, remainingRw, spd, vy, wheelAlt);
            }

            // ---- MODE 5: ABORTING LANDING (safe go-around with gear lock until positive climb > 18 m!)
            if (mode == ModeAbortingLanding)
            {
                return StepGoAround(state, pilot, a, st, inputs, dt, vRef, rwDir, vy);
            }

            return false;
        }

        static bool StepTouchedDown(
            AIPilotLandingState state, Pilot pilot, Aircraft a, StateData st,
            Airbase.Runway.RunwayUsage usage, ControlInputs inputs, float dt, float vRef,
            Vector3 rwDir, Vector3 rwEnd, float rwElev, float crossErr, float headingErr,
            float remainingRw, float spd, float vy, float wheelAlt)
        {
            st.rolloutTime += dt;
            fTimeOnGround?.SetValue(state, st.rolloutTime);

            bool mainDown = AnyMainDown(st);
            bool noseDown = NoseDown(st);
            float pitchDeg = ReadPitchDeg(a);
            Vector3 omega = ReadLocalOmegaDeg(a);

            // Only abort if genuinely high bounce or running out of runway while still airborne!
            // An aircraft in a field that rolls over a bank stays on the brakes, unless it still has the speed to fly.
            if (!mainDown && (!st.stray || spd > 0.85f * vRef) && ShouldAbortFromBounce(wheelAlt, remainingRw, spd))
            {
                st.goAroundTime = 0f;
                fTimeOnGround?.SetValue(state, 0f);
                SetMode(state, ModeAbortingLanding);
                return StepGoAround(state, pilot, a, st, inputs, dt, vRef, rwDir, vy);
            }

            // Touchdown confirmation (closing step c technique: keep gentle flare law active during any < 4 m skip
            // until the main gears stay cleanly down for TdConfirmSec, preventing bounce oscillation!)
            if (!st.tdConfirmed)
            {
                if (mainDown)
                {
                    st.mainDownAccum += dt;
                    if (st.mainDownAccum >= TdConfirmSec || noseDown)
                    {
                        st.tdConfirmed = true;
                        st.tdConfirmTime = st.rolloutTime;
                        st.tdPitch = Mathf.Clamp(pitchDeg, 0f, PitchMaxDeg);
                        st.derotateCmd = st.tdPitch;
                    }
                }
                else
                {
                    st.mainDownAccum = 0f;
                }

                if (!st.tdConfirmed)
                {
                    // Keep gear DOWN, throttle IDLE (airbrakes full open), wings dead level, settle smoothly at -0.70 m/s
                    float vsCmd = ComputeGlideslopeVs(spd, wheelAlt, 0f, flare: true);
                    float vsErr = vsCmd - vy;
                    if (float.IsNaN(st.thetaTrim)) st.thetaTrim = Mathf.Clamp(pitchDeg, 0f, PitchMaxDeg);
                    st.thetaTrim = Mathf.Clamp(st.thetaTrim + 0.7f * vsErr * dt, 0f, PitchMaxDeg);
                    float pitchCmd = Mathf.Clamp(st.thetaTrim + 1.6f * vsErr, 0f, PitchMaxDeg);
                    inputs.pitch = ComputePitchHold(pitchCmd, pitchDeg, -omega.x, ref st.pitchIntegral, dt);
                    inputs.roll = ComputeRollHold(0f, ReadBankDeg(a), -omega.z);
                    inputs.yaw = st.stray ? ComputeYawGround(0f, 0f, omega.y) : ComputeYawGround(crossErr, headingErr, omega.y);   // in a field: straight on
                    inputs.throttle = 0f;
                    inputs.brake = mainDown ? 0.20f : 0f;
                    a.FilterInputs();
                    return true;
                }
            }

            // Track nosewheel contact for progressive brake ramp
            if (noseDown && st.noseDownTime < 0f) st.noseDownTime = st.rolloutTime;
            float sinceNose = st.noseDownTime >= 0f ? (st.rolloutTime - st.noseDownTime) : 0f;

            // Smooth nose derotation onto the nosewheel (never slam!)
            if (!noseDown && pitchDeg > 0.5f)
            {
                float holdElapsed = st.rolloutTime - st.tdConfirmTime;
                if (holdElapsed >= HoldNoseSec)
                    st.derotateCmd = Mathf.MoveTowards(st.derotateCmd, -1.5f, DerotateDegPerSec * dt);
                inputs.pitch = ComputePitchHold(st.derotateCmd, pitchDeg, -omega.x, ref st.pitchIntegral, dt);
            }
            else
            {
                inputs.pitch = 0f;
            }

            inputs.throttle = 0f; // keeps full dorsal airbrakes open
            inputs.customAxis1 = 1f;
            inputs.brake = ComputeProgressiveBrake(noseDown, sinceNose, pitchDeg, st.rolloutTime);
            inputs.roll = ComputeRollHold(0f, ReadBankDeg(a), -omega.z);
            inputs.yaw = st.stray ? ComputeYawGround(0f, 0f, omega.y) : ComputeYawGround(crossErr, headingErr, omega.y);   // in a field: straight on
            a.FilterInputs();

            // In a field: stay on the brakes. Taxiing from here is a drive across the country. The crew leaves the stopped aircraft, as in the native state.
            if (st.stray)
            {
                if (spd < 1f && st.rolloutTime > 10f) a.StartEjectionSequence();
                return true;
            }

            // Hand off to AIPilotTaxiState ONLY once safely slowed (< 11 m/s) so the 54 m bomber never swerves off the runway!
            if (spd < 11f && st.rolloutTime > 2.0f)
            {
                usage.Runway.DeregisterLanding(a);
                if (pilot.AITaxiState == null) pilot.AITaxiState = new AIPilotTaxiState();
                pilot.SwitchState(pilot.AITaxiState);
            }
            return true;
        }

        static bool StepGoAround(
            AIPilotLandingState state, Pilot pilot, Aircraft a, StateData st,
            ControlInputs inputs, float dt, float vRef, Vector3 rwDir, float vy)
        {
            st.goAroundTime += dt;
            inputs.throttle = 1f;
            inputs.brake = 0f;
            inputs.customAxis1 = 1f;
            a.SetFlightAssist(true);

            // CRITICAL: NEVER retract gear into the runway! Lock gear down until climbing safely above 18 m!
            if (CanRetractGearOnGoAround(a.radarAlt, vy, st.goAroundTime))
                a.SetGear(false);
            else if (a.gearState == LandingGear.GearState.LockedRetracted)
                a.SetGear(true);

            if (a.radarAlt < 45f)
            {
                // Low-altitude wings-level positive climb (+8 deg pitch) until safely clear of terrain/runway
                Vector3 omega = ReadLocalOmegaDeg(a);
                float climbPitch = Mathf.Clamp(6.5f + Mathf.Clamp((a.speed - vRef) * 0.1f, -1.5f, 3.0f), 5.0f, 9.5f);
                inputs.pitch = ComputePitchHold(climbPitch, ReadPitchDeg(a), -omega.x, ref st.pitchIntegral, dt);
                inputs.roll = ComputeRollHold(0f, ReadBankDeg(a), -omega.z);
                inputs.yaw = Mathf.Clamp(-0.04f * omega.y, -0.3f, 0.3f);
                a.FilterInputs();
                return true;
            }

            // Above 45 m: climb cleanly straight ahead using native AutoAim with safe <= 25 deg bank
            Vector3 climbDir = a.rb.velocity;
            climbDir.y = 0f;
            if (climbDir.sqrMagnitude < 1f) climbDir = rwDir;
            GlobalPosition climbPt = a.GlobalPosition() + climbDir.normalized * 1200f + Vector3.up * 180f;
            a.autopilot.AutoAim(climbPt, aimVelocity: true, ignoreCollisions: true, runwayAlign: false, 0.95f, 25f, followTerrain: true, 220f, Vector3.zero);
            return true;
        }

        // ---- Post-landing taxi safety guard: prevent high-speed turn skids & impossible 50 m runway U-turn nose breaks
        [HarmonyPatch(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState))]
        static class PatchTaxiPostLanding
        {
            static void Postfix(AIPilotTaxiState __instance, Pilot pilot)
            {
                if (pilot == null || !pilot.flightInfo.HasTakenOff || !IsOwnedAI(pilot.aircraft)) return;
                try
                {
                    var a = pilot.aircraft;
                    var inputs = a.GetInputs();
                    if (inputs == null) return;
                    bool toRunway = fTaxiToRunway != null && (bool)fTaxiToRunway.GetValue(__instance);
                    if (toRunway) return;

                    var ab = fTaxiAirbase?.GetValue(__instance) as Airbase;
                    var exitPt = fTaxiExitPoint?.GetValue(__instance) as Transform;
                    var destPt = fTaxiDestPoint?.GetValue(__instance) as Transform;
                    Transform target = exitPt != null ? exitPt : destPt;

                    float steerAngle = 0f;
                    if (target != null)
                    {
                        Vector3 toT = target.position - a.transform.position;
                        toT.y = 0f;
                        if (toT.sqrMagnitude > 4f)
                        {
                            Vector3 fwd = a.transform.forward;
                            fwd.y = 0f;
                            steerAngle = Vector3.Angle(fwd.normalized, toT.normalized);
                        }
                    }

                    bool onRw = ab != null && ab.AircraftIsOnRunway(a, landingRunwaysOnly: true, out _);
                    if (IsUnsafeRunwayUTurn(onRw, steerAngle, a.speed))
                    {
                        // Avoid driving the 54 m bomber's nose off a 50 m runway edge attempting a 180 deg U-turn
                        fTaxiDisembark?.SetValue(__instance, true);
                        inputs.throttle = 0f;
                        inputs.brake = 1f;
                        inputs.yaw = 0f;
                        return;
                    }

                    // Gentle post-landing taxi speed limits for a 55.7 m wingspan heavy bomber
                    float maxTaxiSpd = steerAngle > 20f ? 5.5f : 10.5f;
                    if (a.speed > maxTaxiSpd)
                    {
                        inputs.throttle = 0.01f;
                        inputs.brake = Mathf.Clamp((a.speed - maxTaxiSpd) * 0.4f, 0.3f, 1.0f);
                    }
                }
                catch { }
            }
        }
    }
}
