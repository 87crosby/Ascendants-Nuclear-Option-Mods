// PB264AiFlightLogic: pure flight-control math for AI-piloted PB-264 aircraft (0.6.2 -> 0.6.4).
// No UnityEngine or game-assembly types: compiled into PB264.Runtime AND into tools/runtime-logic-test so the offline
// unit suite verifies every branch of the shipped law.
//
// Root causes addressed:
//   0.6.2 (reproduced in TestGame on 0.6.1):
//     1. Native AutopilotPlane.AutoAim inverted Clamp(num5 * 0.05 + 1, 1.2, 0.5) (AutopilotPlane.cs:98) causes a 2.4x step
//        jump in bankAllowed at vs = -4 m/s and produces bankAllowed >= 180 deg above 733 m AGL, disabling preventInvertedFlight
//        and rolling the heavy bomber inverted (-179 deg) into steep dives.
//     2. Native AutopilotPlane.AutoAim scales altitudeHold down by Lerp(0.1, 1, (V - 0.9 Vland) / Vland) (:46) and samples
//        terrain at a single look-ahead point ~2,160 m ahead (TerrainWarningSystem.cs:49), missing intermediate ridges.
//     3. Native AutopilotPlane attenuates pitch pull-up to 10% while banked/rolling out (:116) and zeroes roll error below
//        1 m AGL during takeoff (:101), leaving the 4-prop takeoff roll unstabilized.
//     4. Native yaw steering saturates rudder +/-1.0 in flight (Dutch-roll +/-42 deg/s, +/-19 deg sideslip).
//     5. Native AIPilotTaxiState only holds yaw = 0 for 10 m from spawn (:447); inside hangar_med the PB-264 wings reach the
//        doorway at 22.8 m and the tail clears at 41.3 m.
//   0.6.4 (reproduced in live game at Southwatch International and in TestGame on 0.6.3):
//     6. Premature Turning_to_Final -> Stabilized_Approach handoff (AIPilotLandingState.cs:152 checks only < 10 deg to
//        touchdownPoint, ignoring 786 m cross-track offset and 135 m/s overspeed) plus no unstabilized-approach recycle/go-around
//        drove crosswind/offset approaches off-runway into buildings or grass ("stopped while still landing, not on a runway").
//     7. Low-drag turboprop energy never bled during Joining_Pattern / Turning_to_Final (diving at -22 m/s, arriving at
//        68-92 m/s touchdown with flaps half-deployed and zero flare -> -5 m/s slams, bounces, and 870 m rollouts).
//     8. Approach 120 m terrain floor / 95 m pull-up fired during Turning_to_Final and Final MaxBankDeg = 0 below 15 m AGL
//        prevented late centerline correction, while ControlsFilter.Filter (yawTightness = 2.0 rad/s rate gain) amplified ground
//        yaw commands into -0.88 rudder / nosewheel ground loops (17 deg yaw skid off narrow runways), constant +0.30 rollout
//        pitch wound up FBW pitchAdjuster to +0.94, and a hardcoded > 20 m/s brake override chattered against native exit speed.
//     9. Native StabilizedApproach switches to Touched_Down only at radarAlt < 0.1 m (AIPilotLandingState.cs:251); a cleanly
//        flared main-wheel touchdown sits at radarAlt 0.12-0.45 m, requiring WeightOnWheel touchdown detection.
using System;

namespace PB264Runtime
{
    public enum PB264AiPhase
    {
        Taxi = 0,
        Takeoff = 1,
        Combat = 2,
        Approach = 3,   // Joining_Pattern
        Final = 4,      // Stabilized_Approach / Vertical_Touchdown
        Touchdown = 5,  // Touched_Down
        Abort = 6,      // Aborting_Landing
        FinalTurn = 7,  // Turning_to_Final
    }

    public static class PB264AiFlightLogic
    {
        public const float Deg2Rad = (float)(Math.PI / 180.0);
        public const float Rad2Deg = (float)(180.0 / Math.PI);

        // Matches private enum AIPilotLandingState.LandingMode (AIPilotLandingState.cs:8-16).
        public const int ModeUnknown = -1;
        public const int ModeJoiningPattern = 0;
        public const int ModeTurningToFinal = 1;
        public const int ModeStabilizedApproach = 2;
        public const int ModeVerticalTouchdown = 3;
        public const int ModeTouchedDown = 4;
        public const int ModeAbortingLanding = 5;

        // Heavy-bomber envelope constants (45 m span, 18 deg/s roll, 2.5 g FBW, 13.5 deg stall, 13.42 deg belly tail-strike).
        public const float MaxCruiseBankDeg = 45f;
        public const float MinCombatAglM = 240f;
        public const float MinPatternAglM = 200f;
        public const float ApproachTerrainFloorM = 120f;
        public const float FinalTurnNearFloorM = 95f;
        public const float PullupRadarAltM = 95f;
        public const float PullupSinkRadarAltM = 140f;
        public const float PullupSinkRateMs = -5.5f;
        public const float PullupLookaheadSec = 6.0f;
        public const float PullupClearanceM = 85f;
        public const float FinalTurnClosePullupAltM = 65f;
        public const float FinalTurnCloseClearanceM = 55f;
        public const float TakeoffRotateSpeedMs = 56f;
        public const float TakeoffRotatePitchDeg = 8.5f;
        public const float TakeoffClimbGammaDeg = 9.5f;
        public const float AoaSoftLimitDeg = 9.0f;
        public const float AoaHardLimitDeg = 11.2f;
        public const float AoaMinDeg = -1.5f;
        public const float HangarExitClearDistanceM = 44f;
        public const float HangarExitMaxSpeedMs = 5.0f;
        public const float HangarExitTargetSpeedMs = 4.2f;
        public const float EarlyGearDistanceM = 7500f;
        public const float EarlyGearMaxSpeedMs = 115f;
        public const float GlideslopeSlope = 0.058f; // tan(3.32 deg) - clears approach terrain while staying gentle for 54 t bomber
        public const float FlareStartAltM = 20f;
        public const float FlareFullAltM = 12f;
        public const float FlarePitchSoftDeg = 6.5f;
        public const float FlarePitchHardDeg = 7.8f;  // strictly below 13.42 deg belly tail-strike
        public const float MinSafeApproachSpeedMs = 56f;
        public const float MaxSafeApproachSpeedMs = 88f;

        public static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        public static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp(t, 0f, 1f);

        public static float InverseLerp(float a, float b, float v)
        {
            if (Math.Abs(b - a) < 1e-6f) return 0f;
            return Clamp((v - a) / (b - a), 0f, 1f);
        }

        /// <summary>1 below start, linear down to 0 at end.</summary>
        public static float FadeOut(float v, float start, float end)
        {
            if (v <= start) return 1f;
            if (v >= end || end <= start) return 0f;
            return (end - v) / (end - start);
        }

        /// <summary>Weight-safe target approach speed (m/s) with stall and crosswind margin (56 light -> 61 MLW -> 73 MTOW).</summary>
        public static float SafeLandingSpeed(float adjustedLandingSpeed)
        {
            float vAdj = Finite(adjustedLandingSpeed) && adjustedLandingSpeed > 35f ? adjustedLandingSpeed : 64f;
            return Clamp(vAdj * 1.03f, MinSafeApproachSpeedMs, MaxSafeApproachSpeedMs);
        }

        /// <summary>True when the aircraft should trigger immediate terrain pull-up priority.</summary>
        public static bool NeedsTerrainPullup(
            PB264AiPhase phase,
            bool ignoreCollisions,
            float currentAltY,
            float radarAlt,
            float verticalSpeed,
            float nearTerrainAheadY,
            float terrainUrgency,
            float destHorizDist = 4000f)
        {
            if (ignoreCollisions) return false;
            if (phase == PB264AiPhase.Taxi || phase == PB264AiPhase.Takeoff ||
                phase == PB264AiPhase.Final || phase == PB264AiPhase.Touchdown)
                return false;
            if (radarAlt <= 2f) return false;

            // Turning_to_Final outside 2.2 km keeps full mountain/ridge CFIT protection (same as Approach);
            // only eases slightly inside 2.2 km if still intercepting glideslope close to the runway.
            if (phase == PB264AiPhase.FinalTurn && Finite(destHorizDist) && destHorizDist < 2200f)
            {
                if (radarAlt < FinalTurnClosePullupAltM) return true;
                if (radarAlt < 100f && verticalSpeed < PullupSinkRateMs) return true;
                if (Finite(nearTerrainAheadY) && (currentAltY + verticalSpeed * 5.5f) < (nearTerrainAheadY + FinalTurnCloseClearanceM))
                    return true;
                if (terrainUrgency > 0.65f) return true;
                return false;
            }

            if (radarAlt < PullupRadarAltM) return true;
            if (radarAlt < PullupSinkRadarAltM && verticalSpeed < PullupSinkRateMs) return true;
            if (Finite(nearTerrainAheadY) && (currentAltY + verticalSpeed * PullupLookaheadSec) < (nearTerrainAheadY + PullupClearanceM))
                return true;
            if (terrainUrgency > 0.5f) return true;
            return false;
        }

        /// <summary>Safe maximum bank angle (deg, always in [0, 45]): never inverted, smooth across altitude and speed.</summary>
        public static float MaxBankDeg(
            PB264AiPhase phase,
            float radarAlt,
            float airspeed,
            float nativeBankAllowed,
            bool terrainPullup)
        {
            if (phase == PB264AiPhase.Taxi || phase == PB264AiPhase.Touchdown) return 0f;
            if (terrainPullup) return 12f;

            float cap;
            if (phase == PB264AiPhase.Takeoff)
            {
                cap = radarAlt < 15f ? 0f : Lerp(0f, 20f, InverseLerp(15f, 45f, radarAlt));
            }
            else if (phase == PB264AiPhase.Abort)
            {
                cap = radarAlt < 15f ? 0f : Lerp(0f, 22f, InverseLerp(15f, 45f, radarAlt));
            }
            else if (phase == PB264AiPhase.Final)
            {
                // Keep lateral localizer authority down into short final (26 deg >= 35 m, 10 deg at 12 m, level <= 2.5 m).
                if (radarAlt <= 2.5f) cap = 0f;
                else if (radarAlt < 12f) cap = Lerp(0f, 10f, InverseLerp(2.5f, 12f, radarAlt));
                else cap = Lerp(10f, 26f, InverseLerp(12f, 35f, radarAlt));
            }
            else if (phase == PB264AiPhase.FinalTurn)
            {
                float altCap = Lerp(20f, 38f, InverseLerp(45f, 160f, radarAlt));
                float spdFactor = Lerp(0.70f, 1.0f, InverseLerp(65f, 105f, airspeed));
                cap = altCap * spdFactor;
            }
            else
            {
                float altCap = Lerp(18f, MaxCruiseBankDeg, InverseLerp(35f, 220f, radarAlt));
                float spdFactor = Lerp(0.60f, 1.0f, InverseLerp(70f, 115f, airspeed));
                cap = altCap * spdFactor;
            }

            if (Finite(nativeBankAllowed) && nativeBankAllowed >= 0f && nativeBankAllowed < cap)
                cap = nativeBankAllowed;
            return Clamp(cap, 0f, MaxCruiseBankDeg);
        }

        /// <summary>Critically damped pure-pursuit (L1) localizer heading error (deg) for Stabilized_Approach using ground track.
        /// Lookahead L = 1000..800 m keeps outer-loop gain ~9x below the Routh-Hurwitz roll-lag boundary (zeta ~ 0.85, zero S-turns).
        /// +crossM = aircraft right of centerline; +trackErrDeg = ground track right of runway axis; returns desired turn (+ = right).</summary>
        public static float ComputeFinalLocalizerHeadingErrDeg(float alongM, float crossM, float trackErrDeg)
        {
            if (!Finite(alongM) || !Finite(crossM) || !Finite(trackErrDeg)) return 0f;
            float distBeforeTd = Math.Max(0f, -alongM);
            float u = InverseLerp(800f, 2500f, distBeforeTd);
            float lookaheadM = Lerp(800f, 1000f, u);
            float maxIntercept = Lerp(18f, 26f, u);
            float desiredTrackDeg = Clamp(-(float)Math.Atan2(crossM, lookaheadM) * Rad2Deg, -maxIntercept, maxIntercept);
            return Clamp(desiredTrackDeg - trackErrDeg, -40f, 40f);
        }

        /// <summary>3.32 deg glideslope + approach terrain cushion + smooth exponential flare (< 20 m AGL near runway) for Stabilized_Approach.</summary>
        public static float ComputeFinalGlideslopeGammaDeg(
            float currentAltY,
            float radarAlt,
            float airspeed,
            float alongM,
            float tdAltY)
        {
            float spd = Math.Max(airspeed, 50f);
            float distBeforeTd = Math.Max(0f, -alongM);
            float gsAltY = tdAltY + distBeforeTd * GlideslopeSlope;
            float altErr = gsAltY - currentAltY;
            float baseVs = -spd * GlideslopeSlope;
            float corrVs = Clamp(altErr * 0.18f, -3.4f, 3.2f);
            float gsVs = Clamp(baseVs + corrVs, -6.2f, 2.8f);

            // Short-final approach terrain cushion: if rising hills lie > 350 m before touchdown, stay clear instead of scraping terrain.
            if (alongM < -350f && Finite(radarAlt))
            {
                float minApproachAgl = Lerp(15f, 35f, InverseLerp(-350f, -900f, alongM));
                if (radarAlt < minApproachAgl)
                {
                    float liftVs = Clamp((minApproachAgl - radarAlt) * 0.35f, 0.5f, 4.5f);
                    if (liftVs > gsVs) gsVs = liftVs;
                }
            }

            float gsGamma = Clamp((float)Math.Atan2(gsVs, spd) * Rad2Deg, -5.6f, 4.0f);

            // Smooth exponential flare over the runway corridor: eases sink rate from -3.85 m/s at 20 m to -1.35 m/s at 0 m (positive touchdown, zero float).
            if (radarAlt < FlareStartAltM && alongM > -450f)
            {
                float wFlare = FadeOut(radarAlt, FlareFullAltM, FlareStartAltM);
                float vsFlare = -1.35f - 0.125f * Clamp(radarAlt, 0f, FlareStartAltM);
                float flareGamma = Clamp((float)Math.Atan2(vsFlare, spd) * Rad2Deg, -4.8f, -0.85f);
                return Lerp(gsGamma, flareGamma, wFlare);
            }
            return gsGamma;
        }

        /// <summary>Desired flight-path elevation angle (deg) from multi-sample terrain following or 3D destination.</summary>
        public static float ComputeDesiredGammaDeg(
            PB264AiPhase phase,
            float currentAltY,
            float radarAlt,
            float airspeed,
            float verticalSpeed,
            float destAltY,
            float destHorizDist,
            bool followTerrain,
            float requestedAltHold,
            float maxTerrainAheadY,
            float nearTerrainAheadY,
            bool terrainPullup,
            float vRefMs = 64f)
        {
            if (phase == PB264AiPhase.Taxi || phase == PB264AiPhase.Touchdown) return 0f;
            if (phase == PB264AiPhase.Takeoff) return TakeoffClimbGammaDeg;

            float spd = Math.Max(airspeed, 55f);
            if (phase == PB264AiPhase.Abort && radarAlt < 140f)
                return terrainPullup ? 10.5f : 7.5f;

            float gammaCmd;
            if (followTerrain)
            {
                float floor = phase == PB264AiPhase.Combat ? MinCombatAglM : MinPatternAglM;
                float safeHold = Math.Max(Finite(requestedAltHold) ? requestedAltHold : floor, floor);
                float targetY = maxTerrainAheadY + safeHold;
                float minVs = (phase == PB264AiPhase.Approach && airspeed > vRefMs + 25f) ? -6.5f : -11f;
                float vsCmd = Clamp((targetY - currentAltY) * 0.14f, minVs, 15f);
                gammaCmd = (float)Math.Atan2(vsCmd, spd) * Rad2Deg;
            }
            else
            {
                float dist = Math.Max(destHorizDist, 25f);
                float raw = (float)Math.Atan2(destAltY - currentAltY, dist) * Rad2Deg;
                float minG;
                if (phase == PB264AiPhase.Final) minG = -5.8f;
                else if (phase == PB264AiPhase.FinalTurn) minG = airspeed > vRefMs + 15f ? -3.5f : -5.2f;
                else if (phase == PB264AiPhase.Approach) minG = airspeed > vRefMs + 25f ? -4.5f : -7.0f;
                else minG = -10.0f;
                float maxG = phase == PB264AiPhase.Final ? 8.0f : (phase == PB264AiPhase.FinalTurn || phase == PB264AiPhase.Approach) ? 10.0f : 14.0f;
                gammaCmd = Clamp(raw, minG, maxG);

                // Protect Joining_Pattern and Turning_to_Final against ridges and wind farms:
                // outside 2.2 km use full 1.7 km lookahead (maxTerrainAheadY + 120 m); inside 1.2-2.2 km use near 650 m (+95 m).
                if (phase == PB264AiPhase.Approach && (Finite(nearTerrainAheadY) || Finite(maxTerrainAheadY)))
                {
                    float groundRef = destHorizDist > 2200f && Finite(maxTerrainAheadY)
                        ? (Finite(nearTerrainAheadY) ? Math.Max(nearTerrainAheadY, maxTerrainAheadY) : maxTerrainAheadY)
                        : nearTerrainAheadY;
                    if (Finite(groundRef))
                    {
                        float floorY = groundRef + ApproachTerrainFloorM;
                        if (currentAltY < floorY)
                        {
                            float climbVs = Clamp((floorY - currentAltY) * 0.18f, 2f, 14f);
                            float floorGamma = (float)Math.Atan2(climbVs, spd) * Rad2Deg;
                            if (floorGamma > gammaCmd) gammaCmd = floorGamma;
                        }
                    }
                }
                else if (phase == PB264AiPhase.FinalTurn && destHorizDist > 1200f && (Finite(nearTerrainAheadY) || Finite(maxTerrainAheadY)))
                {
                    bool farTurn = destHorizDist > 2200f;
                    float groundRef = farTurn && Finite(maxTerrainAheadY)
                        ? (Finite(nearTerrainAheadY) ? Math.Max(nearTerrainAheadY, maxTerrainAheadY) : maxTerrainAheadY)
                        : nearTerrainAheadY;
                    if (Finite(groundRef))
                    {
                        float floorY = groundRef + (farTurn ? ApproachTerrainFloorM : FinalTurnNearFloorM);
                        if (currentAltY < floorY)
                        {
                            float climbVs = Clamp((floorY - currentAltY) * 0.18f, 2f, 14f);
                            float floorGamma = (float)Math.Atan2(climbVs, spd) * Rad2Deg;
                            if (floorGamma > gammaCmd) gammaCmd = floorGamma;
                        }
                    }
                }
            }

            if (terrainPullup)
            {
                float pullGamma = (radarAlt < 75f || verticalSpeed < -12f) ? 12.5f : 10.0f;
                if (pullGamma > gammaCmd) gammaCmd = pullGamma;
            }

            return Clamp(gammaCmd, -12f, 15f);
        }

        /// <summary>Target bank angle (deg) from heading error and phase bank cap.</summary>
        public static float ComputeTargetBankDeg(float hdgErrDeg, float maxBankDeg, bool fineFinal = false)
        {
            if (maxBankDeg <= 0.1f) return 0f;
            float hdgGain = fineFinal ? 1.20f : 1.40f;
            return Clamp(hdgErrDeg * hdgGain, -maxBankDeg, maxBankDeg);
        }

        /// <summary>Pre-FBW roll input ([-0.85, +0.85], positive = roll right).</summary>
        public static float ComputeRollPreFilter(float hdgErrDeg, float bankDeg, float rollRateDegS, float maxBankDeg, bool fineFinal = false)
        {
            if (maxBankDeg <= 0.1f)
                return Clamp(-bankDeg * 0.036f - rollRateDegS * 0.018f, -0.85f, 0.85f);

            float targetBank = ComputeTargetBankDeg(hdgErrDeg, maxBankDeg, fineFinal);
            float bankErr = targetBank - bankDeg;
            return Clamp(bankErr * 0.036f - rollRateDegS * 0.016f, -0.85f, 0.85f);
        }

        /// <summary>Post-FBW low-speed approach/go-around roll assist: ControlsFilter rollTightness=0.35 leaves only ~24% aileron
        /// (3.7 deg/s) at 68 m/s, causing 7.5 s roll lag and localizer S-turns; direct PD roll below 105 m/s restores crisp ~12 deg/s
        /// damped bank control and crosswind dihedral stiffness.</summary>
        public static float ComputeApproachRollPostFilter(
            float nativeRoll,
            float targetBankDeg,
            float bankDeg,
            float rollRateDegS,
            float airspeed)
        {
            float w = FadeOut(airspeed, 85f, 115f);
            if (w <= 0f) return nativeRoll;
            float bankErr = targetBankDeg - bankDeg;
            float assist = Clamp(bankErr * 0.055f - rollRateDegS * 0.032f, -0.85f, 0.85f);
            return Lerp(nativeRoll, assist, w);
        }

        /// <summary>Post-FBW gentle crosswind decrab in the last 5 m of Final flare (bypasses ControlsFilter yawTightness=2.0
        /// amplification so rudder never whips the bomber sideways during flare).</summary>
        public static float ComputeFinalDecrabYawPostFilter(
            float nativeYaw,
            float radarAlt,
            float runwayNoseErrDeg,
            float yawRateDegS)
        {
            if (!Finite(runwayNoseErrDeg) || radarAlt >= 5.0f) return nativeYaw;
            float w = FadeOut(radarAlt, 1.0f, 5.0f);
            float decrab = Clamp(-runwayNoseErrDeg * 0.024f - yawRateDegS * 0.020f, -0.26f, 0.26f);
            return Lerp(nativeYaw, decrab, w);
        }

        /// <summary>Post-FBW wings-level roll assist during takeoff roll and low climb-out (counteracts prop torque below 1 m AGL).</summary>
        public static float ComputeTakeoffRollPostFilter(float nativeRoll, float bankDeg, float rollRateDegS, float radarAlt, float airspeed)
        {
            float wAlt = FadeOut(radarAlt, 5f, 12f);
            float wSpd = FadeOut(airspeed, 66f, 74f);
            float w = wAlt > wSpd ? wAlt : wSpd;
            if (w <= 0f) return nativeRoll;
            float assist = Clamp(-0.14f * bankDeg - 0.035f * rollRateDegS, -1f, 1f);
            return Lerp(nativeRoll, assist, w);
        }

        /// <summary>Post-FBW wings-level roll hold during landing rollout (keeps wings steady in crosswind).</summary>
        public static float ComputeTouchdownRollPostFilter(float bankDeg, float rollRateDegS)
        {
            return Clamp(-0.14f * bankDeg - 0.04f * rollRateDegS, -0.60f, 0.60f);
        }

        /// <summary>Post-FBW runway centerline steering during Touched_Down rollout (bypasses ControlsFilter yawTightness=2.0
        /// amplification so high-speed differential/nosewheel steering never induces a ground loop).</summary>
        public static float ComputeTouchdownYawPostFilter(
            float speed,
            float crossM,
            float noseErrDeg,
            float yawRateDegS,
            bool exitActive,
            float exitHdgErrDeg)
        {
            if (exitActive)
                return Clamp(exitHdgErrDeg * 0.028f - yawRateDegS * 0.025f, -0.65f, 0.65f);

            float targetHdgErr = Clamp(-crossM * 0.45f, -10f, 10f);
            float steerErr = targetHdgErr - noseErrDeg;
            float lim = Lerp(0.45f, 0.20f, InverseLerp(18f, 65f, speed));
            return Clamp(steerErr * 0.022f - yawRateDegS * 0.025f, -lim, lim);
        }

        /// <summary>Pre-FBW pitch input (negative = nose UP in Nuclear Option, positive = nose DOWN).</summary>
        public static float ComputePitchPreFilter(
            PB264AiPhase phase,
            float gammaCmdDeg,
            float gammaDeg,
            float pitchDeg,
            float pitchRateDegS,
            float bankDeg,
            float aoaDeg,
            float airspeed,
            float radarAlt,
            bool terrainPullup,
            bool noseOnGround = false,
            float verticalSpeed = 0f)
        {
            if (phase == PB264AiPhase.Taxi) return 0f;
            if (phase == PB264AiPhase.Touchdown)
            {
                // Smoothly derotate after a flared main-wheel touchdown, then relax to 0 once nose gear settles (zero FBW windup).
                if (!noseOnGround && pitchDeg > 0.8f)
                    return Clamp(0.045f * pitchDeg + 0.025f * pitchRateDegS, -0.05f, 0.16f);
                if (verticalSpeed > 0.25f)
                    return Clamp(verticalSpeed * 0.20f, 0f, 0.16f);
                return 0f;
            }

            if (phase == PB264AiPhase.Takeoff && radarAlt < 1.0f)
            {
                if (airspeed < TakeoffRotateSpeedMs) return 0f;
                float upRot = Clamp((TakeoffRotatePitchDeg - pitchDeg) * 0.10f - pitchRateDegS * 0.04f, -0.25f, 0.65f);
                return -upRot;
            }

            float absBankRad = Math.Abs(bankDeg) * Deg2Rad;
            float cosBank = (float)Math.Cos(absBankRad);
            // If upset past 80 deg, roll recovery is handled by roll law; do not pull nose down into terrain.
            if (cosBank < 0.25f)
            {
                return 0f;
            }
            float effCos = cosBank < 0.5f ? 0.5f : cosBank;

            // Level-turn pitch-rate feedforward: sin(phi)*tan(phi) scaled to PB-264's 2.5g FBW pitch authority.
            float tanBank = (float)Math.Tan(Math.Min(absBankRad, 60f * Deg2Rad));
            float turnFf = Clamp(0.40f * (float)Math.Sin(absBankRad) * tanBank, 0f, 0.35f);

            bool inFlare = phase == PB264AiPhase.Final && radarAlt < FlareStartAltM;
            float gammaGain = inFlare ? 0.11f : 0.075f;
            float pitchDamp = inFlare ? 0.040f : 0.035f;

            float gammaErr = gammaCmdDeg - gammaDeg;
            float upCmd = (gammaErr * gammaGain) / effCos - pitchRateDegS * pitchDamp + turnFf;

            // Tail-strike protection during landing flare (cap pitch <= 7.8 deg << 13.42 deg belly limit).
            if (inFlare)
            {
                if (pitchDeg > FlarePitchSoftDeg && upCmd > 0f)
                    upCmd *= FadeOut(pitchDeg, FlarePitchSoftDeg, FlarePitchHardDeg);
                if (pitchDeg > FlarePitchHardDeg)
                {
                    float push = -0.14f * (pitchDeg - FlarePitchHardDeg);
                    if (push < upCmd) upCmd = push;
                }
            }

            // Stall / AoA protection (wing stalls at 13.5 deg; keep AI safely below 11.2 deg).
            if (aoaDeg > AoaSoftLimitDeg && upCmd > 0f)
            {
                float scale = FadeOut(aoaDeg, AoaSoftLimitDeg, AoaHardLimitDeg);
                upCmd *= scale;
            }
            if (aoaDeg > AoaHardLimitDeg + 0.3f)
            {
                float push = -0.18f * (aoaDeg - (AoaHardLimitDeg + 0.3f));
                if (push < upCmd) upCmd = push;
            }
            // Prevent negative-g dives unless intentionally levelling from steep climb at safe altitude.
            if (aoaDeg < AoaMinDeg && upCmd < 0f)
            {
                float negScale = FadeOut(-aoaDeg, -AoaMinDeg, -AoaMinDeg + 1.5f);
                upCmd *= negScale;
            }

            float maxUp = terrainPullup ? 0.90f : 0.78f;
            float maxDown = terrainPullup ? 0.0f : -0.45f;
            upCmd = Clamp(upCmd, maxDown, maxUp);
            return -upCmd;
        }

        /// <summary>Pre-FBW yaw input (positive = nose RIGHT). Touchdown steering and low Final decrab are applied post-filter.</summary>
        public static float ComputeYawPreFilter(
            PB264AiPhase phase,
            float hdgErrDeg,
            float betaDeg,
            float yawRateDegS,
            float radarAlt,
            bool runwayAlign,
            float runwayNoseErrDeg = float.NaN)
        {
            if (phase == PB264AiPhase.Touchdown)
                return 0f;

            // Ground taxi / takeoff roll steering only — never run during airborne Final flare.
            if (phase == PB264AiPhase.Taxi || (phase == PB264AiPhase.Takeoff && radarAlt <= 0.5f))
            {
                float lim = phase == PB264AiPhase.Taxi ? 1.0f : 0.35f;
                return Clamp(hdgErrDeg * 0.045f - yawRateDegS * 0.025f, -lim, lim);
            }

            // In Final flare (< 5 m AGL), pre-filter yaw returns 0 so ControlsFilter yawTightness=2.0 cannot amplify decrab;
            // gentle decrab is applied post-filter by ComputeFinalDecrabYawPostFilter.
            if (phase == PB264AiPhase.Final && radarAlt < 5.0f)
                return 0f;

            // Airborne: gentle turn coordination into relative wind (+betaDeg => nose left of velocity => yaw right).
            float yaw = betaDeg * 0.014f;
            if (runwayAlign && phase != PB264AiPhase.Final && Math.Abs(hdgErrDeg) < 15f)
                yaw += hdgErrDeg * 0.010f;
            return Clamp(yaw, -0.25f, 0.25f);
        }

        /// <summary>Adjust AI throttle for climb/pull-up energy protection, early pattern speed bleed, and smooth flare idle.</summary>
        public static float AdjustThrottle(
            PB264AiPhase phase,
            float nativeThrottle,
            float airspeed,
            float radarAlt,
            float adjustedLandingSpeed,
            float touchdownDist,
            float touchdownTime,
            bool terrainPullup,
            float aoaDeg = 0f)
        {
            float thr = Finite(nativeThrottle) ? Clamp(nativeThrottle, 0f, 1f) : 0.5f;

            if (phase == PB264AiPhase.Abort)
                return 1.0f;

            if (phase == PB264AiPhase.Combat)
            {
                if (radarAlt > 10f && (terrainPullup || airspeed < 84f))
                    return Math.Max(thr, 0.90f);
                return thr;
            }

            float vRef = SafeLandingSpeed(adjustedLandingSpeed);
            float dist = Finite(touchdownDist) && touchdownDist >= 0f ? touchdownDist : 4000f;

            if (phase == PB264AiPhase.Approach)
            {
                // Bleed cruise speed down into the flap band (82-96 m/s) during Joining_Pattern so FinalTurn starts slow.
                float vTarget = Clamp(vRef + 22f, 82f, 96f);
                float cmd = Clamp(0.26f + (vTarget - airspeed) * 0.055f, 0f, 0.78f);
                if (terrainPullup || (radarAlt > 15f && (airspeed < vRef + 6f || aoaDeg > 9.0f)))
                    cmd = Math.Max(cmd, terrainPullup ? 0.95f : 0.85f);
                return cmd;
            }

            if (phase == PB264AiPhase.FinalTurn)
            {
                float vTarget = vRef + Clamp((dist - 1800f) * 0.005f, 0f, 16f);
                float cmd = Clamp(0.25f + (vTarget - airspeed) * 0.055f, 0f, 0.82f);
                if (terrainPullup || (radarAlt > 15f && (airspeed < vRef + 2f || aoaDeg > 9.0f)))
                    cmd = Math.Max(cmd, terrainPullup ? 0.95f : 0.85f);
                return cmd;
            }

            if (phase == PB264AiPhase.Final)
            {
                if (radarAlt <= 6.0f || (radarAlt <= 10.0f && touchdownTime > 0f && touchdownTime < 3.0f))
                    return 0f;
                float vTarget = vRef + Clamp((dist - 700f) * 0.004f, 0f, 10f);
                float cmd = Clamp(0.25f + (vTarget - airspeed) * 0.060f, 0f, 0.85f);
                if (radarAlt > 12f && (airspeed < vRef - 3f || aoaDeg > 8.5f))
                {
                    float stallFloor = Clamp(0.55f + Math.Max(vRef - airspeed, (aoaDeg - 8.5f) * 2.5f) * 0.08f, 0.55f, 0.95f);
                    if (stallFloor > cmd) cmd = stallFloor;
                }
                if (radarAlt < 14f)
                {
                    float maxFlareThr = Lerp(0f, 0.55f, InverseLerp(6f, 14f, radarAlt));
                    if (cmd > maxFlareThr) cmd = maxFlareThr;
                }
                return cmd;
            }

            return thr;
        }

        /// <summary>Progressive rollout braking and exit-taxi throttle handoff (eliminates 20 m/s bang-bang chatter).</summary>
        public static void ComputeTouchdownBrakeThrottle(
            float speed,
            float timeOnGround,
            bool noseOnGround,
            bool hasExit,
            float remRunwayM,
            float nativeThrottle,
            float nativeBrake,
            out float throttle,
            out float brake)
        {
            if (hasExit && timeOnGround >= 2.0f && speed <= 24f && remRunwayM >= 200f)
            {
                throttle = speed > 22f ? 0f : Clamp(nativeThrottle, 0f, 0.5f);
                brake = speed > 23.5f ? 0.35f : Clamp(nativeBrake, 0f, 1f);
                return;
            }
            throttle = 0f;
            float tog = Math.Max(0f, timeOnGround);
            brake = noseOnGround
                ? Clamp(0.40f + tog * 0.60f, 0.40f, 1.0f)
                : Clamp(0.25f + tog * 0.45f, 0.25f, 0.75f);
        }

        /// <summary>True when AI landing state should extend gear inside the terminal approach zone (< 7.5 km, < 115 m/s).</summary>
        public static bool ShouldExtendGearEarly(PB264AiPhase phase, bool gearRetracted, float touchdownDist, float airspeed, float radarAlt = 100f)
        {
            if (!gearRetracted) return false;
            bool near = touchdownDist > 0f && touchdownDist < EarlyGearDistanceM;
            if (phase == PB264AiPhase.Final) return near && airspeed < 125f;
            if (phase == PB264AiPhase.Approach || phase == PB264AiPhase.FinalTurn) return near && airspeed < EarlyGearMaxSpeedMs && radarAlt > 15f;
            return false;
        }

        /// <summary>True when Joining_Pattern is already lined up in the final approach corridor at safe speed.</summary>
        public static bool ShouldCaptureFinalTurnFromPattern(
            float alongM,
            float crossM,
            float rwHdgErrDeg,
            float radarAlt,
            float airspeed,
            float vRefMs)
        {
            if (!Finite(alongM) || !Finite(crossM) || !Finite(rwHdgErrDeg) || !Finite(radarAlt) || !Finite(airspeed))
                return false;
            return alongM <= -2600f && alongM >= -9500f
                && Math.Abs(crossM) <= 350f
                && Math.Abs(rwHdgErrDeg) <= 25f
                && radarAlt >= 80f && radarAlt <= 950f
                && airspeed <= vRefMs + 32f;
        }

        /// <summary>True when the aircraft is inside the stabilized final corridor and may remain in Stabilized_Approach.</summary>
        public static bool IsInStabilizedCorridor(float alongM, float crossM, float rwHdgErrDeg, float airspeed, float vRefMs)
        {
            if (!Finite(alongM) || !Finite(crossM) || !Finite(rwHdgErrDeg) || !Finite(airspeed))
                return false;
            float maxCross = Math.Max(160f, -alongM * 0.12f);
            return alongM <= -600f
                && Math.Abs(crossM) <= maxCross
                && Math.Abs(rwHdgErrDeg) <= 26f
                && airspeed <= vRefMs + 32f;
        }

        /// <summary>Unstabilized approach safety net: returns 0 (stay), 1 (recycle to Joining_Pattern), or 2 (low go-around Aborting_Landing).</summary>
        public static int ShouldRecycleUnstabilized(
            float alongM,
            float crossM,
            float heightAboveTdM,
            float radarAlt,
            float runwayLenM,
            float airspeed,
            float vRefMs,
            bool gearExtended,
            bool mainOnGround)
        {
            if (mainOnGround || radarAlt <= 4f) return 0;
            if (!Finite(alongM) || !Finite(crossM) || !Finite(heightAboveTdM) || !Finite(radarAlt) || !Finite(airspeed))
                return 0;

            bool unstabilized = false;
            // 1) Lateral overshoot inside short final (cannot align onto a 60 m runway -> go around instead of hitting off-runway).
            if (alongM > -1300f && Math.Abs(crossM) > Math.Max(32f, -alongM * 0.075f))
                unstabilized = true;
            // 2) Floated past half the runway still airborne.
            else if (alongM > Math.Min(Math.Max(runwayLenM * 0.45f, 450f), 700f) && radarAlt > 6f)
                unstabilized = true;
            // 3) Way above glideslope inside 1.4 km.
            else if (alongM > -1400f && heightAboveTdM > Math.Max(130f, Math.Max(0f, -alongM) * 0.13f + 50f))
                unstabilized = true;
            // 4) Severe overspeed inside 1.1 km.
            else if (alongM > -1100f && airspeed > vRefMs + 32f && radarAlt > 18f)
                unstabilized = true;
            // 5) Gear still not locked extended inside 900 m.
            else if (alongM > -900f && !gearExtended && radarAlt > 15f)
                unstabilized = true;

            if (!unstabilized) return 0;
            return radarAlt < 80f ? 2 : 1;
        }

        /// <summary>True when braked main wheels have settled onto the runway during Stabilized_Approach even if root radarAlt >= 0.1 m.</summary>
        public static bool ShouldSwitchTouchedDown(bool mainOnGround, float radarAlt, float alongM, float airspeed, float vRefMs)
        {
            if (!mainOnGround) return false;
            if (!Finite(radarAlt) || !Finite(alongM) || !Finite(airspeed)) return false;
            return radarAlt < 0.9f && alongM > -400f && airspeed < vRefMs + 40f;
        }

        /// <summary>True while an AI PB-264 is still clearing its spawning hangar doorway and must hold straight centerline.</summary>
        public static bool InHangarStraightExit(float localZ, float localAbsX)
        {
            return localZ >= -5f && localZ < HangarExitClearDistanceM && localAbsX < 15f;
        }

        /// <summary>Centerline steering yaw during hangar straight-exit (+localX = right of centerline, +hdgErrDeg = nose right of centerline).</summary>
        public static float ComputeHangarExitYaw(float localX, float hdgErrDeg, float yawRateDegS)
        {
            return Clamp(-(0.12f * localX + 0.06f * hdgErrDeg + 0.04f * yawRateDegS), -0.60f, 0.60f);
        }

        /// <summary>Speed-capped throttle/brake during hangar exit; respects existing native braking (doors / obstacle / hold).</summary>
        public static void ComputeHangarExitSpeed(float speed, float nativeThrottle, float nativeBrake, out float throttle, out float brake)
        {
            if (nativeBrake >= 0.5f)
            {
                throttle = Math.Min(nativeThrottle, 0.05f);
                brake = nativeBrake;
                return;
            }
            if (speed > HangarExitMaxSpeedMs)
            {
                throttle = 0.01f;
                brake = 0.65f;
            }
            else if (speed < HangarExitTargetSpeedMs)
            {
                throttle = Clamp(Math.Min(nativeThrottle, 0.22f), 0.14f, 0.22f);
                brake = 0f;
            }
            else
            {
                throttle = 0.04f;
                brake = 0f;
            }
        }
    }
}
