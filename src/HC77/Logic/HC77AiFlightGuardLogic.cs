// HC77AiFlightGuardLogic (0.3.8): pure flight-control math for AI-piloted HC-77 heavy jet transports.
// System only (no UnityEngine or game-assembly types): compiled into HC77.Runtime AND HC77.RuntimeTests.
//
// Root causes addressed for HC-77 (72 m span, 74 m length, 170-380 t, 4x 280 kN turbofans with 6.67 s spool,
// 1.75 g / 0.12 rad/s FBW, 17.8 deg wing stall, 4-bogie landing gear):
//   1. Native AutopilotPlane.AutoAim inverted Clamp(num5 * 0.05 + 1, 1.2, 0.5) (AutopilotPlane.cs:98) produces a 2.4x bank
//      step-jump at vs = -4 m/s and bankAllowed = 194.4 deg >= 180 deg above 733 m AGL, disabling preventInvertedFlight and
//      rolling the 380 t transport inverted into unrecoverable dives. Even below 733 m, native banks to 77-97 deg (> 4 g needed),
//      far beyond HC-77's 1.75 g FBW.
//   2. Native AutopilotPlane.AutoAim shrinks altitudeHold by Lerp(0.1, 1, (V - 0.9 Vland) / Vland) (:46), samples terrain at
//      a single point 2.2-3.2 km ahead (TerrainWarningSystem.cs:49 with aircraftGLimit 2.5), misses intermediate ridges, and
//      attenuates pitch pull-up to 10 % while rolling out (:116), causing CFIT crashes.
//   3. Native AutopilotPlane drives yawFlightPID directly from heading error within 20 deg (:117), holding 7-21 deg steady
//      sideslip in landing turns (snapping lower aft walls) and saturating rudder.
//   4. Native AIPilotLandingState flies the pattern hot (150+ m/s clean, gear retracted), clamps approach throttle to
//      cruiseThrottle 0.35 (stalling when heavy with gear+flaps or unable to climb), opens airbrakes on flare (throttle = 0
//      at tdTime < 2 s), and requires radarAlt < 0.1 m to switch to Touched_Down — missed when HC-77's aft bogies touch
//      down flared at radarAlt 0.3-0.8 m, triggering bounce -> Aborting_Landing (ignoreCollisions: true, bank 135 deg) -> crash.
//   5. Native AutopilotPlane zeroes bank error below 1 m AGL (:101), leaving takeoff rotation and rollout unstabilized in roll.
using System;

namespace HC77Runtime.Logic
{
    public enum HC77AiPhase
    {
        Taxi = 0,
        Takeoff = 1,
        Combat = 2,
        Transport = 3,
        PalletStrike = 4,
        Approach = 5,
        Final = 6,
        Touchdown = 7,
        Abort = 8,
    }

    public static class HC77AiFlightGuardLogic
    {
        public const float Deg2Rad = (float)(Math.PI / 180.0);
        public const float Rad2Deg = (float)(180.0 / Math.PI);

        // HC-77 heavy-jet envelope constants (380 t MTOW, 72 m span, 1.75 g / 0.12 rad/s FBW, 17.8 deg wing stall, 6.67 s spool).
        public const float MaxCruiseBankDeg = 35f;            // 1 / cos(35) = 1.22 g: safely inside 1.75 g FBW across all speeds/weights
        public const float MinCombatAglM = 300f;
        public const float MinTransportAglM = 220f;           // keeps transport inside [200, 600] m drop band while clear of terrain
        public const float MinPalletStrikeAglM = 360f;        // keeps strike above guard's 350 m AGL floor
        public const float MinPatternAglM = 280f;
        public const float ApproachTerrainFloorM = 100f;
        public const float PullupRadarAltM = 130f;
        public const float ApproachPullupRadarAltM = 85f;
        public const float PullupSinkRadarAltM = 200f;
        public const float ApproachPullupSinkRadarAltM = 140f;
        public const float PullupSinkRateMs = -5.0f;
        public const float PullupLookaheadSec = 8.0f;         // accounts for 3-5 deg/s pitch rate + 6.67 s jet spool
        public const float PullupClearanceM = 120f;
        public const float ApproachPullupClearanceM = 80f;

        public const float MtowKg = 380000f;
        public const float RefRotateSpeedMtowMs = 75.6f;      // verified MTOW V_R in QA (tail clearance 1.47 m)
        public const float TakeoffRotatePitchDeg = 8.0f;
        public const float TakeoffClimbGammaDeg = 8.5f;

        public const float AoaSoftLimitDeg = 8.5f;            // cleanly inside FBW alphaLimiter 10 deg and 17.8 deg wing stall
        public const float AoaHardLimitDeg = 10.5f;
        public const float AoaMinDeg = -2.0f;

        public const float EarlyGearDistanceM = 5500f;
        public const float EarlyGearMaxSpeedMs = 122f;
        public const float TouchdownRadarAltMaxM = 0.90f;     // flared aft bogies touch at root radarAlt 0.3-0.8 m; strictly < 1.0 m so TouchedDown(:378) never aborts
        public const float TouchdownRolloutBrakeSpeedMs = 20f;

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

        /// <summary>Mass-scaled rotation speed V_R (m/s), clamped to [64, 76]. Unknown mass uses MTOW (safe).</summary>
        public static float TakeoffRotateSpeedMs(float massKg)
        {
            float m = Finite(massKg) && massKg > 100000f ? massKg : MtowKg;
            return Clamp(RefRotateSpeedMtowMs * (float)Math.Sqrt(m / MtowKg), 64f, 76f);
        }

        /// <summary>Safe minimum cruise/combat airspeed (m/s) before climb/energy throttle boost engages.</summary>
        public static float SafeMinFlightSpeedMs(float massKg)
        {
            float m = Finite(massKg) && massKg > 100000f ? massKg : MtowKg;
            // Vs_clean(MTOW) ~ 92 m/s -> 1.18x gives ~108 m/s at MTOW, ~92 m/s light
            return Clamp(108f * (float)Math.Sqrt(m / MtowKg), 92f, 112f);
        }

        /// <summary>Safe landing reference speed (m/s), clamped to [68, 86] so empty aircraft stay above clean stall while stopping easily on 1750 m runways.</summary>
        public static float SafeLandingSpeedMs(float nativeAdjustedLandingSpeed)
        {
            if (!Finite(nativeAdjustedLandingSpeed) || nativeAdjustedLandingSpeed <= 10f) return 78f;
            return Clamp(nativeAdjustedLandingSpeed, 68f, 86f);
        }

        /// <summary>True when the aircraft should trigger immediate terrain pull-up priority (CFIT protection).</summary>
        public static bool NeedsTerrainPullup(
            HC77AiPhase phase,
            bool ignoreCollisions,
            float currentAltY,
            float radarAlt,
            float verticalSpeed,
            float nearTerrainAheadY,
            float terrainUrgency)
        {
            if (ignoreCollisions) return false;
            if (phase == HC77AiPhase.Taxi || phase == HC77AiPhase.Takeoff ||
                phase == HC77AiPhase.Final || phase == HC77AiPhase.Touchdown)
                return false;
            if (radarAlt <= 2f) return false;
            bool approach = phase == HC77AiPhase.Approach;
            float altFloor = approach ? ApproachPullupRadarAltM : PullupRadarAltM;
            float sinkFloor = approach ? ApproachPullupSinkRadarAltM : PullupSinkRadarAltM;
            float clearance = approach ? ApproachPullupClearanceM : PullupClearanceM;
            if (radarAlt < altFloor) return true;
            if (radarAlt < sinkFloor && verticalSpeed < PullupSinkRateMs) return true;
            if (Finite(nearTerrainAheadY) && (currentAltY + verticalSpeed * PullupLookaheadSec) < (nearTerrainAheadY + clearance))
                return true;
            if (terrainUrgency > 0.4f) return true;
            return false;
        }

        /// <summary>Safe maximum bank angle (deg, always in [0, 35]): never inverted, no step-jumps, smooth across altitude and speed.</summary>
        public static float MaxBankDeg(
            HC77AiPhase phase,
            float radarAlt,
            float airspeed,
            float nativeBankAllowed,
            bool terrainPullup)
        {
            if (phase == HC77AiPhase.Taxi || phase == HC77AiPhase.Touchdown) return 0f;
            if (terrainPullup) return 10f;

            float cap;
            if (phase == HC77AiPhase.Takeoff)
            {
                cap = radarAlt < 18f ? 0f : Lerp(0f, 18f, InverseLerp(18f, 60f, radarAlt));
            }
            else if (phase == HC77AiPhase.Final)
            {
                cap = radarAlt < 18f ? 0f : Lerp(0f, 20f, InverseLerp(18f, 60f, radarAlt));
            }
            else
            {
                float altCap = Lerp(16f, MaxCruiseBankDeg, InverseLerp(40f, 260f, radarAlt));
                float spdFactor = Lerp(0.68f, 1.0f, InverseLerp(80f, 120f, airspeed));
                cap = altCap * spdFactor;
            }

            if (Finite(nativeBankAllowed) && nativeBankAllowed >= 0f && nativeBankAllowed < cap)
                cap = nativeBankAllowed;
            return Clamp(cap, 0f, MaxCruiseBankDeg);
        }

        /// <summary>Desired flight-path elevation angle (deg) from 5-point terrain sampling or 3D destination.</summary>
        public static float ComputeDesiredGammaDeg(
            HC77AiPhase phase,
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
            bool terrainPullup)
        {
            if (phase == HC77AiPhase.Taxi || phase == HC77AiPhase.Touchdown) return 0f;
            if (phase == HC77AiPhase.Takeoff) return TakeoffClimbGammaDeg;

            float spd = Math.Max(airspeed, 65f);
            float gammaCmd;
            if (followTerrain)
            {
                float floor = phase == HC77AiPhase.Transport ? MinTransportAglM
                            : phase == HC77AiPhase.PalletStrike ? MinPalletStrikeAglM
                            : phase == HC77AiPhase.Combat ? MinCombatAglM
                            : MinPatternAglM;
                float safeHold = Math.Max(Finite(requestedAltHold) ? requestedAltHold : floor, floor);
                float targetY = maxTerrainAheadY + safeHold;
                float vsCmd = Clamp((targetY - currentAltY) * 0.12f, -9f, 13f);
                gammaCmd = (float)Math.Atan2(vsCmd, spd) * Rad2Deg;
            }
            else
            {
                float dist = Math.Max(destHorizDist, 30f);
                float raw = (float)Math.Atan2(destAltY - currentAltY, dist) * Rad2Deg;
                float minG = phase == HC77AiPhase.Final ? -5.5f : phase == HC77AiPhase.Approach ? -7.0f : -9.0f;
                float maxG = phase == HC77AiPhase.Final ? 9.0f : phase == HC77AiPhase.Approach ? 11.0f : 12.0f;
                gammaCmd = Clamp(raw, minG, maxG);

                // Smooth landing flare below 15 m AGL on Final so heavy bogies touch down gently (-1.5..-2.5 m/s) without bounce.
                if (phase == HC77AiPhase.Final && radarAlt < 15f)
                {
                    float flareFloor = Lerp(-1.2f, -4.0f, InverseLerp(2f, 15f, radarAlt));
                    if (gammaCmd < flareFloor) gammaCmd = flareFloor;
                }

                // Protect Turning_to_Final (Approach) against ridges between aircraft and glideslope intercept.
                if (phase == HC77AiPhase.Approach && Finite(nearTerrainAheadY))
                {
                    float floorY = nearTerrainAheadY + ApproachTerrainFloorM;
                    if (currentAltY < floorY)
                    {
                        float climbVs = Clamp((floorY - currentAltY) * 0.16f, 2f, 13f);
                        float floorGamma = (float)Math.Atan2(climbVs, spd) * Rad2Deg;
                        if (floorGamma > gammaCmd) gammaCmd = floorGamma;
                    }
                }
            }

            if (terrainPullup)
            {
                float pullGamma = (radarAlt < 95f || verticalSpeed < -10f) ? 10.0f : 8.0f;
                if (pullGamma > gammaCmd) gammaCmd = pullGamma;
            }

            return Clamp(gammaCmd, -10f, 13f);
        }

        /// <summary>Pre-FBW roll input ([-0.75, +0.75], positive = roll right).</summary>
        public static float ComputeRollPreFilter(float hdgErrDeg, float bankDeg, float rollRateDegS, float maxBankDeg)
        {
            if (maxBankDeg <= 0.1f)
                return Clamp(-bankDeg * 0.028f - rollRateDegS * 0.014f, -0.75f, 0.75f);

            float targetBank = Clamp(hdgErrDeg * 1.3f, -maxBankDeg, maxBankDeg);
            float bankErr = targetBank - bankDeg;
            return Clamp(bankErr * 0.022f - rollRateDegS * 0.012f, -0.75f, 0.75f);
        }

        /// <summary>Post-FBW wings-level roll assist during takeoff roll, low climb-out, and landing rollout (below 1 m native AutoAim zeroes bank error).</summary>
        public static float ComputeWingsLevelPostFilter(float nativeRoll, float bankDeg, float rollRateDegS, float radarAlt, float airspeed, bool rollout)
        {
            float w = rollout
                ? (radarAlt < 2.5f ? 1f : FadeOut(radarAlt, 2.5f, 6f))
                : Math.Max(FadeOut(radarAlt, 6f, 14f), FadeOut(airspeed, 72f, 82f));
            if (w <= 0f) return nativeRoll;
            float assist = Clamp(-0.14f * bankDeg - 0.04f * rollRateDegS, -1f, 1f);
            return Lerp(nativeRoll, assist, w);
        }

        /// <summary>Pre-FBW pitch input (negative = nose UP in Nuclear Option, positive = nose DOWN).</summary>
        public static float ComputePitchPreFilter(
            HC77AiPhase phase,
            float gammaCmdDeg,
            float gammaDeg,
            float pitchDeg,
            float pitchRateDegS,
            float bankDeg,
            float aoaDeg,
            float airspeed,
            float radarAlt,
            float massKg,
            bool terrainPullup)
        {
            if (phase == HC77AiPhase.Taxi) return 0f;
            if (phase == HC77AiPhase.Touchdown) return 0.25f; // keep nose and 4 main bogies planted on runway (prevents bounce -> abort)

            if (phase == HC77AiPhase.Takeoff && radarAlt < 1.5f)
            {
                float vr = TakeoffRotateSpeedMs(massKg);
                if (airspeed < vr) return 0f;
                float upRot = Clamp((TakeoffRotatePitchDeg - pitchDeg) * 0.12f - pitchRateDegS * 0.05f, -0.20f, 0.75f);
                return -upRot;
            }

            float absBankRad = Math.Abs(bankDeg) * Deg2Rad;
            float cosBank = (float)Math.Cos(absBankRad);
            // If upset past 75 deg, let roll law level wings first instead of pulling nose into the ground.
            if (cosBank < 0.25f) return 0f;
            float effCos = cosBank < 0.55f ? 0.55f : cosBank;

            // Level-turn pitch-rate feedforward calibrated to HC-77's 1.75 g FBW.
            float tanBank = (float)Math.Tan(Math.Min(absBankRad, 45f * Deg2Rad));
            float turnFf = Clamp(0.55f * (float)Math.Sin(absBankRad) * tanBank, 0f, 0.40f);

            float gammaErr = gammaCmdDeg - gammaDeg;
            float upCmd = (gammaErr * 0.11f) / effCos - pitchRateDegS * 0.040f + turnFf;

            // Stall / AoA protection (keeps AI cleanly below FBW alphaLimiter 10 deg and 17.8 deg wing stall).
            if (aoaDeg > AoaSoftLimitDeg && upCmd > 0f)
                upCmd *= FadeOut(aoaDeg, AoaSoftLimitDeg, AoaHardLimitDeg);
            if (aoaDeg < AoaMinDeg && upCmd < 0f)
                upCmd *= FadeOut(-aoaDeg, -AoaMinDeg, -AoaMinDeg + 1.5f);

            float maxUp = terrainPullup ? 1.0f : 0.88f;
            float maxDown = terrainPullup ? 0.0f : -0.45f;
            upCmd = Clamp(upCmd, maxDown, maxUp);

            // Hard-AoA stall recovery overrides even terrain-pullup floor so the wing cannot stall into a spin.
            if (aoaDeg > AoaHardLimitDeg + 0.3f)
            {
                float push = Clamp(-0.20f * (aoaDeg - (AoaHardLimitDeg + 0.3f)), -0.45f, 0f);
                if (push < upCmd) upCmd = push;
            }
            return -upCmd;
        }

        /// <summary>Pre-FBW yaw input (positive = nose RIGHT). Ground tracks centerline; flight coordinates sideslip cleanly without rudder saturation.</summary>
        public static float ComputeYawPreFilter(
            HC77AiPhase phase,
            float hdgErrDeg,
            float betaDeg,
            float yawRateDegS,
            float radarAlt,
            bool runwayAlign)
        {
            if (phase == HC77AiPhase.Taxi || phase == HC77AiPhase.Touchdown ||
                (phase == HC77AiPhase.Takeoff && radarAlt < 2.0f) || radarAlt <= 1.0f)
            {
                float lim = phase == HC77AiPhase.Taxi ? 1.0f : 0.55f;
                return Clamp(hdgErrDeg * 0.045f - yawRateDegS * 0.025f, -lim, lim);
            }

            // Airborne: gentle turn coordination into relative wind (+betaDeg => nose left of velocity => yaw right) + yaw-rate damping.
            float yaw = betaDeg * 0.015f - yawRateDegS * 0.010f;
            if (runwayAlign && Math.Abs(hdgErrDeg) < 15f)
                yaw += hdgErrDeg * 0.010f;
            return Clamp(yaw, -0.25f, 0.25f);
        }

        /// <summary>AI throttle law: energy protection in combat/pull-up (accounting for 6.67 s spool), and smooth approach deceleration
        /// breaking the native cruiseThrottle 0.35 ceiling when heavy with gear+flaps.</summary>
        public static float AdjustThrottle(
            HC77AiPhase phase,
            float nativeThrottle,
            float airspeed,
            float radarAlt,
            float massKg,
            float adjustedLandingSpeed,
            float touchdownDist,
            float touchdownTime,
            bool terrainPullup)
        {
            float thr = Finite(nativeThrottle) ? Clamp(nativeThrottle, 0f, 1f) : 0.5f;

            // Transport & PalletStrike run their own calibrated HC77SpeedLaw; only override for active CFIT pull-up or stall emergency.
            if (phase == HC77AiPhase.Transport || phase == HC77AiPhase.PalletStrike)
            {
                if (radarAlt > 10f && (terrainPullup || airspeed < 72f))
                    return Math.Max(thr, 0.95f);
                return thr;
            }

            if (phase == HC77AiPhase.Combat || phase == HC77AiPhase.Abort)
            {
                float vMin = SafeMinFlightSpeedMs(massKg);
                if (radarAlt > 10f && (terrainPullup || airspeed < vMin))
                    return Math.Max(thr, 0.95f);
                return thr;
            }

            if (phase == HC77AiPhase.Approach || phase == HC77AiPhase.Final)
            {
                if (terrainPullup) return 0.95f;
                float vLand = SafeLandingSpeedMs(adjustedLandingSpeed);
                // Flare idle without slamming airbrakes right before touchdown; full 0f airbrakes engage on Touchdown.
                if (phase == HC77AiPhase.Final && touchdownTime > 0f && touchdownTime < 2.5f && radarAlt < 12f)
                    return 0.01f;
                float extra = phase == HC77AiPhase.Final
                    ? Clamp((touchdownDist - 500f) * 0.010f, 0f, 20f)
                    : Clamp((touchdownDist - 1000f) * 0.008f, 0f, 60f);
                float vTarget = vLand + extra;
                if (phase == HC77AiPhase.Approach && touchdownDist > EarlyGearDistanceM)
                {
                    float vMinClean = SafeMinFlightSpeedMs(massKg) * 0.92f;
                    if (vTarget < vMinClean) vTarget = vMinClean;
                }
                // Above target + 6 m/s: write 0f exactly so native Airbrake opens to bleed heavy-jet inertia cleanly.
                if (airspeed > vTarget + 6f) return 0f;
                // Otherwise keep >= 0.02 so airbrakes stay stowed, and allow up to 0.85 (breaking native 0.35 cap) when slow/heavy.
                return Clamp(0.18f + (vTarget - airspeed) * 0.045f, 0.02f, 0.85f);
            }

            return thr;
        }

        /// <summary>True when AI landing state should extend landing gear early so gear+flap drag decelerates the 380 t jet before final.</summary>
        public static bool ShouldExtendGearEarly(HC77AiPhase phase, bool gearRetracted, float touchdownDist, float airspeed)
        {
            if (!gearRetracted) return false;
            if (phase != HC77AiPhase.Approach && phase != HC77AiPhase.Final) return false;
            return touchdownDist > 0f && touchdownDist < EarlyGearDistanceM && airspeed < EarlyGearMaxSpeedMs;
        }

        /// <summary>True when flared main bogies have touched down on the runway (native checks radarAlt &lt; 0.1 m, missing HC-77's 0.3-0.8 m flared touchdown;
        /// strictly &lt; 0.90 m so TouchedDown(:378) radarAlt &gt; 1.0 m never triggers an immediate abort).</summary>
        public static bool ShouldSwitchToTouchdown(HC77AiPhase phase, bool weightOnWheels, float radarAlt, float verticalSpeed, float airspeed, float adjustedLandingSpeed)
        {
            if (phase != HC77AiPhase.Final || !weightOnWheels) return false;
            if (!Finite(radarAlt) || !Finite(verticalSpeed) || !Finite(airspeed)) return false;
            if (verticalSpeed > 0.8f) return false;
            float vLand = SafeLandingSpeedMs(adjustedLandingSpeed);
            return radarAlt < TouchdownRadarAltMaxM && airspeed < vLand + 25f;
        }
    }
}
