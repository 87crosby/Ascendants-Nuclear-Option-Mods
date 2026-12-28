// IL76AiLandingLogic (D74 -> D75, 0.1.4): pure, zero-Unity AI landing flight-control math for the Il-76MS.
// Compiled into BOTH IL76.Runtime.dll and tools/logic-test (no Unity / game types, no allocations, no boxing).
//
// Root causes addressed (verified against decompiled Assembly-CSharp.dll, live Southwatch International logs, and TestGame repros):
//   1) AutopilotPlane.AutoAim (AutopilotPlane.cs:34-41): rear-facing 20 mm tail turret (dot ~ -1.0 with aircraft forward) inverts the
//      autopilot aim vector by 180 deg whenever selected and !aimVelocity.
//   2) AutopilotPlane.AutoAim inverted Clamp(num5 * 0.05 + 1, 1.2, 0.5) (AutopilotPlane.cs:98) + missing multi-sample terrain avoidance
//      allowed heavy (160-185 t) Joining_Pattern turns to bank 50+ deg at 55-100 m AGL at idle throttle -> hillside CFIT crash.
//   3) Premature Turning_to_Final -> Stabilized_Approach handoff (AIPilotLandingState.cs:152 checks only < 10 deg to touchdownPoint,
//      ignoring 500-1500 m cross-track offset and overspeed) + killing bank below 28 m AGL drove heavy approaches 75+ m off-runway
//      into unpaved terrain / obstacles ("stopped while still landing, not on a runway").
//   4) Native StabilizedApproach switches to Touched_Down only at radarAlt < 0.1 m (AIPilotLandingState.cs:251); flared Il-76 main-bogie
//      touchdown sits at radarAlt 0.10-0.65 m, delaying braking and causing runway overruns.
//   5) ControlsFilter yawTightness amplifies ground yaw steering on high-speed rollout (85-100 m/s), slamming nosewheel to +-45 deg and
//      inducing 150 deg ground loops off the runway.
//
// Sign conventions (verified against ControlsFilter.cs:241-298 and IL76QA.Close.cs:488-492):
//   * pitchDeg > 0 = nose UP; qNoseUpDegS = -localAngularVelocity.x * rad2deg > 0 = pitching nose UP.
//   * ControlInputs.pitch < 0 = NOSE UP (pull); ControlInputs.pitch > 0 = NOSE DOWN (push).
//   * bankDeg > 0 = right wing down; pDegS = -localAngularVelocity.z * rad2deg > 0 = rolling right.
//   * ControlInputs.roll > 0 = roll RIGHT; ControlInputs.roll < 0 = roll LEFT.
//   * ControlInputs.yaw > 0 = nose RIGHT; yawRateDegS = localAngularVelocity.y * rad2deg > 0 = yawing RIGHT.
using System;

namespace IL76Runtime
{
    public static class IL76AiLandingLogic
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

        // Il-76MD-90A landing envelope (R0b re-derivation, REF s2): 50.5 m span, 90-210 t (MLW 170 t), approach 210-260 km/h IAS
        // (58-72 m/s) on a 2.7 deg glide, touchdown AoA 7-9 deg, tail-strike clearance >= 12 deg (L13). Game CL without triple-slotted
        // flaps is lower than real (runtime camber only): approach band 64-80 m/s PROVISIONAL until the physics lane's stall table.
        // R1a (RV19) re-derivation of the Tu-95 pattern / floor / AoA values for the Il-76:
        //   * bank: keep the Tu-95 pattern turn radius r = v^2 / (g tan b) (90 m/s at 42 deg = 917 m) at the Il-76 pattern speed (80 m/s):
        //     tan b = 6400 / (9.81 x 917) -> 35.4 deg -> MaxPatternBankDeg 35; every lower cap scaled 35/42 and every speed breakpoint
        //     scaled by the approach-speed ratio 72/87 = 0.83 (MaxBankDeg).
        //   * floors kept: the pull-up radius scales with v^2 (0.68 x the Tu-95's at the Il-76 approach speed), so the Tu-95 floors keep
        //     >= 1.46 x their margin; MinPatternAgl 220 m stays above the 2.7 deg glide at the final-turn range (2.2 km x 0.047 = 104 m).
        //   * AoA: hard 11.0 = the >= 12 deg tail-strike gate (D26, hinge x 31.80) - 1 deg; soft 9.0 = top of the 7-9 deg touchdown band
        //     (the fade never cuts a normal flare). PROVISIONAL until physics_r1a.json's stall table (D32) is read back.
        public const float MaxPatternBankDeg = 35f;
        // fix013 C (ai-rtb-diag wf run 10): Joining_Pattern bank cap 35 -> 45 deg above 400 m AGL (ramp from 350 m). At 142 m/s the
        // turn radius drops 2.9 -> 2.06 km, so the native capture (within turningRadius 3000 m of the offset point,
        // AIPilotLandingState.cs:126-133) becomes reachable; 45 deg = 1.41 g, inside the 2.5 g FBW limit. Below 350 m AGL unchanged.
        public const float MaxJoiningHighBankDeg = 45f;
        public const float JoiningHighBankFromAglM = 350f;
        public const float JoiningHighBankAglM = 400f;
        // fix013 D: terrain pull-up latch. Far trigger from the 1.1 / 1.7 km samples taken along the predicted turn arc: the climb
        // gradient still needed to pass PullupClearanceM over that ground (minus the gradient already flown) above FarPullupGradient;
        // or the follow-terrain vsCmd sat at its FollowVsCapMs cap for VsCapHoldSec while the ground ahead rises > VsCapTerrainRiseM.
        // Latched until clear (no trigger, every far need below FarPullupReleaseGradient) and at least PullupMinLatchSec.
        // Latch only in Joining_Pattern and Turning_to_Final outside 2.4 km (PullupLatchAllowed). While latched: throttle 0.96 (AdjustThrottle
        // terrainPullup), wings level, stick up to PullupStick with the 9 deg AoA guard (soft fade 9 -> 11 kept), less a pitch-rate lead.
        public const float FarPullupGradient = 0.05f;
        public const float FarPullupReleaseGradient = 0.0f;
        public const float FollowVsCapMs = 14f;
        public const float VsCapHoldSec = 1.0f;
        public const float VsCapTerrainRiseM = 50f;
        // fix013 repair (review 2026-12-09): the vsCap trigger also needs the clearance over the highest ground ahead to be short
        // (currentAltY - maxTerrainAheadY < PullupClearanceM + 100 m). Without it a 450 m Joining hold latched a full pull-up over an
        // ordinary 110-200 m hill with 300-354 m of clearance (vsCmd saturates whenever maxAhead + 450 - h >= 93 m).
        public const float VsCapClearanceM = PullupClearanceM + 100f;
        public const float PullupMinLatchSec = 4.0f;
        public const float PullupStick = 0.90f;
        public const float PullupFullStickGammaErrDeg = 1.5f;
        /// <summary>Full stick while gammaErr - q x lead >= 1.5 deg, ramped to 0 at 0.5 deg (anticipates the climb; fix013 pitch_loop.py:
        /// overshoot of the 9.5 deg pull gamma 14.0 -> 9.8 deg at cs130 tau 0.6, 17.4 -> 12.3 at tau 1.45; nz 1.7-1.8, AoA <= 5.9,
        /// no stick chatter at cs170 / cs130).</summary>
        public const float PullupFullStickLeadSec = 1.5f;
        // fix013 D: turn feed-forward = the pitch rate a level turn needs, q = g sin(phi) tan(phi) / V, over the native FBW's pitch-rate
        // gain per unit stick (FlyByWire.Filter, ControlsFilter.cs:226-244: gLimitPositive g / max(V, 0.75 cornerSpeed) x
        // clamp(V^2 rho / (1.225 cornerSpeed^2), 0.3, 1)); clamped <= 0.45. Self-scales with the FBW cornerSpeed (170 -> 130 in fix013).
        public const float TurnFeedForwardMax = 0.45f;
        public const float PatternBankScale = 35f / 42f;
        public const float SpeedScale = 72f / 87f;
        public const float MinPatternAglM = 220f;
        public const float ApproachTerrainFloorM = 150f;
        public const float FinalTurnNearFloorM = 105f;
        public const float PullupRadarAltM = 105f;
        public const float PullupSinkRadarAltM = 155f;
        public const float PullupSinkRateMs = -5.5f;
        public const float PullupLookaheadSec = 6.5f;
        public const float PullupClearanceM = 95f;
        public const float FinalTurnClosePullupAltM = 70f;
        public const float FinalTurnCloseClearanceM = 60f;
        public const float AoaSoftLimitDeg = 9.0f;
        public const float AoaHardLimitDeg = 11.0f;
        public const float AoaMinDeg = -1.5f;
        public const float EarlyGearDistanceM = 9500f;
        public const float EarlyGearMaxSpeedMs = 128f;
        public const float GlideslopeSlope = 0.0472f; // tan(2.70 deg), Il-76 glide path (REF s2)
        public const float FlareStartAltM = 22f;
        public const float FlareFullAltM = 11f;
        public const float FlarePitchSoftDeg = 6.0f;
        public const float FlarePitchHardDeg = 8.0f; // touchdown AoA 7-9 deg, below the >= 12 deg tail-strike clearance (L13)
        // R1a integrator (design v1.1 physics.landingSpeedRuntime, physics_r1a L13): 1.2 Vs empty .. 1.25 Vs maxWeight; the old Tu-95 band
        // 64-80 m/s held 1.05 Vs at 170 t once landingSpeed went to 115 (P4)
        public const float MinSafeApproachSpeedMs = 71f;
        public const float MaxSafeApproachSpeedMs = 115f;

        static readonly string[] ModeNames =
        {
            "Joining_Pattern",
            "Turning_to_Final",
            "Stabilized_Approach",
            "Vertical_Touchdown",
            "Touched_Down",
            "Aborting_Landing",
        };

        /// <summary>Interned mode name without boxing; "Unknown" out of range.</summary>
        public static string ModeName(int mode) => mode >= 0 && mode < ModeNames.Length ? ModeNames[mode] : "Unknown";

        public static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        public static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;

        public static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

        public static float Clamp1(float v) => v < -1f ? -1f : v > 1f ? 1f : v;

        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

        public static float InverseLerp(float a, float b, float v)
        {
            if (Math.Abs(b - a) < 1e-6f) return 0f;
            return Clamp01((v - a) / (b - a));
        }

        /// <summary>Linear fade: 1 at or below start, 0 at or above end, linear between; 0 for NaN.</summary>
        public static float Fade(float x, float start, float end)
        {
            if (!Finite(x) || !Finite(start) || !Finite(end)) return 0f;
            if (x >= end) return 0f;
            if (x <= start || !(end > start)) return 1f;
            return 1f - (x - start) / (end - start);
        }

        /// <summary>True when a gun weapon station points aft / off-boresight (dot &lt; 0.5 with aircraft forward) so AutopilotPlane.AutoAim
        /// must NOT add weapon.transform.forward * 1000 to the aircraft's flight-direction aim vector.</summary>
        public static bool IsRearFacingGunDot(float averageForwardDot) => Finite(averageForwardDot) && averageForwardDot < 0.5f;

        /// <summary>Pitch angle (deg, nose UP positive) from world forward.y.</summary>
        public static float PitchDeg(float forwardY)
        {
            if (!Finite(forwardY)) return float.NaN;
            return (float)(Math.Asin(Clamp(forwardY, -1f, 1f)) * Rad2Deg);
        }

        /// <summary>Nose-up pitch rate q (deg/s, nose UP positive) from local angular velocity x (rad/s; Unity +x is nose down).</summary>
        public static float PitchRateNoseUpDeg(float localAngularVelocityX)
        {
            if (!Finite(localAngularVelocityX)) return float.NaN;
            return -localAngularVelocityX * Rad2Deg;
        }

        /// <summary>Angle of attack (deg, positive when nose is above velocity vector) from aircraft-local velocity (vy, vz).</summary>
        public static float AoaDeg(float localVelY, float localVelZ)
        {
            if (!Finite(localVelY) || !Finite(localVelZ)) return float.NaN;
            float vz = localVelZ > 0.1f ? localVelZ : 0.1f;
            return (float)(Math.Atan2(-localVelY, vz) * Rad2Deg);
        }

        /// <summary>Weight-safe target approach speed (m/s): the native adjusted landing speed (landingSpeed 115 x sqrt(m / maxWeight),
        /// = 1.25 Vs at every mass) clamped to 71..115 m/s (design v1.1 physics.landingSpeedRuntime; no 0.94 factor).</summary>
        // Far from the camera the game flies an AI aircraft in simplified physics. This mod adds no high lift that would be missing there, so the approach speed stays the same:
        // 15 % more, as the Tu-95 needs, ran the aircraft past the end of a 1,900 m runway in the landing test.
        // The assist sets the factor before every use of the speeds below.
        public const float CleanWingFactor = 1f;
        public static float ApproachSpeedFactor = 1f;

        /// <summary>Wheels down beside, before or behind the strip. The native state would drive across the country to a runway exit.</summary>
        public static bool OffRunway(float crossM, float alongM, float remRunwayM, float widthM) =>
            Math.Abs(crossM) > widthM * 0.5f + 8f || alongM < -350f || remRunwayM < 0f;

        public static float SafeLandingSpeed(float adjustedLandingSpeed)
        {
            float vAdj = Finite(adjustedLandingSpeed) && adjustedLandingSpeed > 45f ? adjustedLandingSpeed : 74f;
            return Clamp(vAdj, MinSafeApproachSpeedMs, MaxSafeApproachSpeedMs) * ApproachSpeedFactor;
        }

        /// <summary>True when the aircraft should trigger immediate terrain pull-up priority during pattern, final turn, or go-around.</summary>
        public static bool NeedsTerrainPullup(
            int mode,
            bool ignoreCollisions,
            float currentAltY,
            float radarAlt,
            float verticalSpeed,
            float nearTerrainAheadY,
            float terrainUrgency,
            float destHorizDist = 4000f)
        {
            if (ignoreCollisions) return false;
            if (mode == ModeStabilizedApproach || mode == ModeVerticalTouchdown || mode == ModeTouchedDown)
                return false;
            if (!Finite(radarAlt) || radarAlt <= 2f) return false;

            // Turning_to_Final outside 2.4 km keeps full mountain/ridge CFIT protection; eases gently inside 2.4 km while intercepting glideslope.
            if (mode == ModeTurningToFinal && Finite(destHorizDist) && destHorizDist < 2400f)
            {
                if (radarAlt < FinalTurnClosePullupAltM) return true;
                if (radarAlt < 110f && verticalSpeed < PullupSinkRateMs) return true;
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

        /// <summary>Safe maximum bank angle (deg, always in [0, 42]): altitude- and speed-scaled so a 50 m span heavy bomber never drags a wingtip
        /// or stalls in low pattern turns, while retaining localizer authority down to 3 m AGL in Stabilized_Approach.</summary>
        public static float MaxBankDeg(
            int mode,
            float radarAlt,
            float airspeed,
            float nativeBankAllowed,
            bool terrainPullup,
            bool wingsLevelPullup = false)
        {
            if (mode == ModeTouchedDown) return 0f;
            if (terrainPullup) return wingsLevelPullup ? 0f : 12f;

            float alt = Finite(radarAlt) ? radarAlt : 0f;
            float spd = Finite(airspeed) ? airspeed : 85f;
            float cap;

            if (mode == ModeAbortingLanding)
            {
                cap = alt < 18f ? 0f : Lerp(0f, 22f, InverseLerp(18f, 55f, alt));
            }
            else if (mode == ModeStabilizedApproach || mode == ModeVerticalTouchdown)
            {
                // Keep lateral localizer authority down into short final (20 deg >= 35 m, 10 deg at 12 m, level <= 3.0 m).
                if (alt <= 3.0f) cap = 0f;
                else if (alt < 12f) cap = Lerp(0f, 10f, InverseLerp(3.0f, 12f, alt));
                else cap = Lerp(10f, 24f * PatternBankScale, InverseLerp(12f, 35f, alt));
            }
            else if (mode == ModeTurningToFinal)
            {
                float altCap = Lerp(18f * PatternBankScale, 36f * PatternBankScale, InverseLerp(50f, 180f, alt));
                float spdFactor = Lerp(0.72f, 1.0f, InverseLerp(85f * SpeedScale, 122f * SpeedScale, spd));
                cap = altCap * spdFactor;
            }
            else // ModeJoiningPattern or fallback
            {
                float altCap = alt > JoiningHighBankFromAglM
                    ? Lerp(MaxPatternBankDeg, MaxJoiningHighBankDeg, InverseLerp(JoiningHighBankFromAglM, JoiningHighBankAglM, alt))
                    : Lerp(16f * PatternBankScale, MaxPatternBankDeg, InverseLerp(45f, 240f, alt));
                float spdFactor = Lerp(0.68f, 1.0f, InverseLerp(85f * SpeedScale, 125f * SpeedScale, spd));
                cap = altCap * spdFactor;
            }

            if (Finite(nativeBankAllowed) && nativeBankAllowed >= 0f && nativeBankAllowed < cap)
                cap = nativeBankAllowed;
            bool joining = mode != ModeAbortingLanding && mode != ModeStabilizedApproach && mode != ModeVerticalTouchdown && mode != ModeTurningToFinal;
            return Clamp(cap, 0f, joining ? MaxJoiningHighBankDeg : MaxPatternBankDeg);
        }

        // ---- fix013 D: terrain pull-up latch + FBW-scaled turn feed-forward ---------------------------------------------------

        /// <summary>Native FBW pitch-rate gain (rad/s per unit stick), FlyByWire.Filter (ControlsFilter.cs:226-244). NaN when unusable.</summary>
        public static float FbwPitchRateGain(float speed, float airDensity, float cornerSpeed, float gLimitPositive)
        {
            if (!Finite(speed) || !Finite(cornerSpeed) || !Finite(gLimitPositive) || cornerSpeed < 1f || gLimitPositive <= 0f) return float.NaN;
            float v = Math.Max(speed, 1f);
            float rho = Finite(airDensity) && airDensity > 0.05f ? airDensity : 1.225f;
            float num2 = v * v * rho / (cornerSpeed * cornerSpeed * 1.225f);
            float k = gLimitPositive * 9.81f / Math.Max(v, cornerSpeed * 0.75f);
            if (num2 < 1f) k *= Clamp(num2, 0.3f, 1f);
            return k;
        }

        /// <summary>Stick feed-forward (nose-up units) for a level turn: q / k_fbw, clamped 0..0.45. Without a usable FBW gain the
        /// 0.1.2 law (0.38 sin tan, <= 0.34) is kept.</summary>
        public static float TurnFeedForward(float bankDeg, float speed, float fbwRateGain)
        {
            float absBankRad = Math.Abs(Finite(bankDeg) ? bankDeg : 0f) * Deg2Rad;
            float sin = (float)Math.Sin(absBankRad);
            float tan = (float)Math.Tan(Math.Min(absBankRad, 55f * Deg2Rad));
            if (!Finite(fbwRateGain) || fbwRateGain < 1e-4f) return Clamp(0.38f * sin * tan, 0f, 0.34f);
            float v = Math.Max(Finite(speed) ? speed : 0f, 30f);
            float q = 9.81f * sin * tan / v;
            return Clamp(q / fbwRateGain, 0f, TurnFeedForwardMax);
        }

        /// <summary>Follow-terrain vertical-speed command (m/s) of ComputeDesiredGammaDeg (one formula, shared with the vsCmd-cap trigger).</summary>
        public static float FollowTerrainVsCmd(int mode, float currentAltY, float airspeed, float requestedAltHold, float maxTerrainAheadY, float vRefMs)
        {
            float safeHold = Math.Max(Finite(requestedAltHold) ? requestedAltHold : MinPatternAglM, MinPatternAglM);
            float targetY = maxTerrainAheadY + safeHold;
            float minVs = (mode == ModeJoiningPattern && airspeed > vRefMs + 25f) ? -6.5f : -10.0f;
            return Clamp((targetY - currentAltY) * 0.15f, minVs, FollowVsCapMs);
        }

        /// <summary>Climb gradient still needed to pass PullupClearanceM over ground at groundY, distM ahead along the flown path, minus the
        /// gradient already flown (positive vertical speed only). NaN for unusable inputs.</summary>
        public static float FarClimbNeed(float currentAltY, float verticalSpeed, float airspeed, float groundY, float distM)
        {
            if (!Finite(currentAltY) || !Finite(groundY) || !Finite(distM) || distM < 100f) return float.NaN;
            float v = Math.Max(Finite(airspeed) ? airspeed : 0f, 30f);
            float flown = Finite(verticalSpeed) && verticalSpeed > 0f ? verticalSpeed / v : 0f;
            return (groundY + PullupClearanceM - currentAltY) / distM - flown;
        }

        /// <summary>Modes / geometry where the latched pull-up may run: Joining_Pattern and Turning_to_Final outside 2.4 km. Never on
        /// Stabilized_Approach / touchdown, never close to the runway in the final turn, never in Aborting_Landing (a go-around starts
        /// low, where the near trigger fires routinely: it keeps the 0.1.2 pull-up, 12 deg bank, proportional stick), never with
        /// ignoreCollisions.</summary>
        public static bool PullupLatchAllowed(int mode, bool ignoreCollisions, float radarAlt, float destHorizDist)
        {
            if (ignoreCollisions) return false;
            if (mode != ModeJoiningPattern && mode != ModeTurningToFinal) return false;
            if (!Finite(radarAlt) || radarAlt <= 2f) return false;
            if (mode == ModeTurningToFinal && Finite(destHorizDist) && destHorizDist < 2400f) return false;
            return true;
        }

        /// <summary>True when the follow-terrain vsCmd sits at its cap because the ground ahead rises (not just a low entry) AND the
        /// aircraft is less than VsCapClearanceM above that ground (fix013 repair: no latch with hundreds of metres of clearance).</summary>
        public static bool VsCapTerrainDriven(float vsCmd, float maxTerrainAheadY, float groundBelowY, float currentAltY)
        {
            if (!Finite(vsCmd) || !Finite(maxTerrainAheadY) || !Finite(groundBelowY) || !Finite(currentAltY)) return false;
            return vsCmd >= FollowVsCapMs - 0.01f && maxTerrainAheadY - groundBelowY > VsCapTerrainRiseM
                && currentAltY - maxTerrainAheadY < VsCapClearanceM;
        }

        /// <summary>Latched pull-up state for the next step. Any trigger latches; a latch holds for PullupMinLatchSec and until clear.</summary>
        public static bool NextPullupLatch(bool allowed, bool wasLatched, float latchedSec, bool nearTrigger, bool farTrigger, bool vsCapTrigger, bool farClear)
        {
            if (!allowed) return false;
            if (nearTrigger || farTrigger || vsCapTrigger) return true;
            if (!wasLatched) return false;
            return !(Finite(latchedSec) && latchedSec >= PullupMinLatchSec && farClear);
        }

        /// <summary>Critically damped pure-pursuit (L1) localizer heading error (deg) for Stabilized_Approach using ground track.
        /// +crossM = aircraft right of centerline; +trackErrDeg = ground track right of runway axis; returns desired turn (+ = right).</summary>
        public static float ComputeFinalLocalizerHeadingErrDeg(float alongM, float crossM, float trackErrDeg)
        {
            if (!Finite(alongM) || !Finite(crossM) || !Finite(trackErrDeg)) return 0f;
            float distBeforeTd = Math.Max(0f, -alongM);
            float u = InverseLerp(900f, 2800f, distBeforeTd);
            float lookaheadM = Lerp(850f, 1100f, u);
            float maxIntercept = Lerp(18f, 26f, u);
            float desiredTrackDeg = Clamp(-(float)Math.Atan2(crossM, lookaheadM) * Rad2Deg, -maxIntercept, maxIntercept);
            return Clamp(desiredTrackDeg - trackErrDeg, -40f, 40f);
        }

        /// <summary>3.20 deg glideslope + approach terrain cushion + smooth exponential flare (&lt; 22 m AGL near runway) for Stabilized_Approach.</summary>
        public static float ComputeFinalGlideslopeGammaDeg(
            float currentAltY,
            float radarAlt,
            float airspeed,
            float alongM,
            float tdAltY)
        {
            float spd = Math.Max(Finite(airspeed) ? airspeed : 88f, 65f);
            float distBeforeTd = Math.Max(0f, -alongM);
            float gsAltY = tdAltY + distBeforeTd * GlideslopeSlope;
            float altErr = gsAltY - currentAltY;
            float baseVs = -spd * GlideslopeSlope;
            float corrVs = Clamp(altErr * 0.18f, -3.5f, 3.2f);
            float gsVs = Clamp(baseVs + corrVs, -6.5f, 2.8f);

            // Short-final approach terrain cushion: clear rising approach hills > 350 m before touchdown.
            if (alongM < -350f && Finite(radarAlt))
            {
                float minApproachAgl = Lerp(16f, 40f, InverseLerp(-350f, -950f, alongM));
                if (radarAlt < minApproachAgl)
                {
                    float liftVs = Clamp((minApproachAgl - radarAlt) * 0.35f, 0.5f, 4.5f);
                    if (liftVs > gsVs) gsVs = liftVs;
                }
            }

            float gsGamma = Clamp((float)Math.Atan2(gsVs, spd) * Rad2Deg, -5.4f, 4.0f);

            // Smooth exponential flare over the runway corridor: eases sink rate from -4.05 m/s at 22 m to -1.30 m/s at 0 m (positive touchdown).
            if (Finite(radarAlt) && radarAlt < FlareStartAltM && alongM > -500f)
            {
                float wFlare = Fade(radarAlt, FlareFullAltM, FlareStartAltM);
                float vsFlare = -1.30f - 0.125f * Clamp(radarAlt, 0f, FlareStartAltM);
                float flareGamma = Clamp((float)Math.Atan2(vsFlare, spd) * Rad2Deg, -4.6f, -0.75f);
                return Lerp(gsGamma, flareGamma, wFlare);
            }
            return gsGamma;
        }

        /// <summary>Desired flight-path elevation angle (deg) from multi-sample terrain following or 3D destination.</summary>
        public static float ComputeDesiredGammaDeg(
            int mode,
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
            float vRefMs = 86f)
        {
            if (mode == ModeTouchedDown) return 0f;

            float spd = Math.Max(Finite(airspeed) ? airspeed : 95f, 70f);
            if (mode == ModeAbortingLanding && radarAlt < 160f)
                return terrainPullup ? 10.5f : 7.5f;

            float gammaCmd;
            if (followTerrain)
            {
                float vsCmd = FollowTerrainVsCmd(mode, currentAltY, airspeed, requestedAltHold, maxTerrainAheadY, vRefMs);
                gammaCmd = (float)Math.Atan2(vsCmd, spd) * Rad2Deg;
            }
            else
            {
                float dist = Math.Max(destHorizDist, 25f);
                float raw = (float)Math.Atan2(destAltY - currentAltY, dist) * Rad2Deg;
                float minG;
                if (mode == ModeStabilizedApproach) minG = -5.4f;
                else if (mode == ModeTurningToFinal) minG = airspeed > vRefMs + 18f ? -3.5f : -5.0f;
                else if (mode == ModeJoiningPattern) minG = airspeed > vRefMs + 25f ? -4.5f : -6.5f;
                else minG = -9.0f;
                float maxG = mode == ModeStabilizedApproach ? 7.5f : 10.0f;
                gammaCmd = Clamp(raw, minG, maxG);

                // Ridge / hill clearance floor during Joining_Pattern and Turning_to_Final.
                if (mode == ModeJoiningPattern && (Finite(nearTerrainAheadY) || Finite(maxTerrainAheadY)))
                {
                    float groundRef = destHorizDist > 2400f && Finite(maxTerrainAheadY)
                        ? (Finite(nearTerrainAheadY) ? Math.Max(nearTerrainAheadY, maxTerrainAheadY) : maxTerrainAheadY)
                        : nearTerrainAheadY;
                    if (Finite(groundRef))
                    {
                        float floorY = groundRef + ApproachTerrainFloorM;
                        if (currentAltY < floorY)
                        {
                            float climbVs = Clamp((floorY - currentAltY) * 0.18f, 2.5f, 14f);
                            float floorGamma = (float)Math.Atan2(climbVs, spd) * Rad2Deg;
                            if (floorGamma > gammaCmd) gammaCmd = floorGamma;
                        }
                    }
                }
                else if (mode == ModeTurningToFinal && destHorizDist > 1200f && (Finite(nearTerrainAheadY) || Finite(maxTerrainAheadY)))
                {
                    bool farTurn = destHorizDist > 2400f;
                    float groundRef = farTurn && Finite(maxTerrainAheadY)
                        ? (Finite(nearTerrainAheadY) ? Math.Max(nearTerrainAheadY, maxTerrainAheadY) : maxTerrainAheadY)
                        : nearTerrainAheadY;
                    if (Finite(groundRef))
                    {
                        float floorY = groundRef + (farTurn ? ApproachTerrainFloorM : FinalTurnNearFloorM);
                        if (currentAltY < floorY)
                        {
                            float climbVs = Clamp((floorY - currentAltY) * 0.18f, 2.0f, 13f);
                            float floorGamma = (float)Math.Atan2(climbVs, spd) * Rad2Deg;
                            if (floorGamma > gammaCmd) gammaCmd = floorGamma;
                        }
                    }
                }
            }

            if (terrainPullup)
            {
                float pullGamma = (radarAlt < 80f || verticalSpeed < -10f) ? 12.0f : 9.5f;
                if (pullGamma > gammaCmd) gammaCmd = pullGamma;
            }

            return Clamp(gammaCmd, -11f, 14f);
        }

        /// <summary>Target bank angle (deg) from heading error and phase bank cap.</summary>
        public static float ComputeTargetBankDeg(float hdgErrDeg, float maxBankDeg, bool fineFinal = false)
        {
            if (maxBankDeg <= 0.1f) return 0f;
            float hdgGain = fineFinal ? 1.20f : 1.35f;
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

        /// <summary>Post-FBW low-speed approach/go-around roll assist (restores crisp damped bank authority at 80-115 m/s).</summary>
        public static float ComputeApproachRollPostFilter(
            float nativeRoll,
            float targetBankDeg,
            float bankDeg,
            float rollRateDegS,
            float airspeed)
        {
            float w = Fade(airspeed, 98f, 125f);
            if (w <= 0f) return nativeRoll;
            float bankErr = targetBankDeg - bankDeg;
            float assist = Clamp(bankErr * 0.055f - rollRateDegS * 0.032f, -0.85f, 0.85f);
            return Lerp(nativeRoll, assist, w);
        }

        /// <summary>Post-FBW gentle crosswind decrab in the last 5.5 m of Final flare (bypasses ControlsFilter yaw amplification).</summary>
        public static float ComputeFinalDecrabYawPostFilter(
            float nativeYaw,
            float radarAlt,
            float runwayNoseErrDeg,
            float yawRateDegS)
        {
            if (!Finite(runwayNoseErrDeg) || radarAlt >= 5.5f) return nativeYaw;
            float w = Fade(radarAlt, 1.0f, 5.5f);
            float decrab = Clamp(-runwayNoseErrDeg * 0.024f - yawRateDegS * 0.020f, -0.25f, 0.25f);
            return Lerp(nativeYaw, decrab, w);
        }

        /// <summary>Post-FBW wings-level roll hold during landing rollout.</summary>
        public static float ComputeTouchdownRollPostFilter(float bankDeg, float rollRateDegS)
        {
            return Clamp(-0.15f * bankDeg - 0.04f * rollRateDegS, -0.65f, 0.65f);
        }

        /// <summary>Post-FBW runway centerline steering during Touched_Down rollout (bypasses ControlsFilter yaw amplification
        /// so high-speed nosewheel steering never slams to +-45 deg and never induces a ground loop).</summary>
        public static float ComputeTouchdownYawPostFilter(
            float speed,
            float crossM,
            float noseErrDeg,
            float yawRateDegS,
            bool exitActive,
            float exitHdgErrDeg)
        {
            if (exitActive)
                return Clamp(exitHdgErrDeg * 0.028f - yawRateDegS * 0.025f, -0.60f, 0.60f);

            float targetHdgErr = Clamp(-crossM * 0.40f, -9f, 9f);
            float steerErr = targetHdgErr - noseErrDeg;
            float lim = Lerp(0.42f, 0.16f, InverseLerp(20f, 80f, speed));
            return Clamp(steerErr * 0.020f - yawRateDegS * 0.026f, -lim, lim);
        }

        /// <summary>Pre-FBW pitch input (negative = nose UP in Nuclear Option, positive = nose DOWN).</summary>
        public static float ComputePitchPreFilter(
            int mode,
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
            float verticalSpeed = 0f,
            float fbwRateGain = float.NaN,
            bool fullAuthorityPullup = false)
        {
            if (mode == ModeTouchedDown)
            {
                // Smoothly derotate after flared main-bogie touchdown, then relax to 0 once nose gear settles (zero FBW windup).
                if (!noseOnGround && pitchDeg > 0.8f)
                    return Clamp(0.050f * pitchDeg + 0.025f * pitchRateDegS, -0.05f, 0.18f);
                if (verticalSpeed > 0.25f)
                    return Clamp(verticalSpeed * 0.22f, 0f, 0.18f);
                return 0f;
            }

            float absBankRad = Math.Abs(bankDeg) * Deg2Rad;
            float cosBank = (float)Math.Cos(absBankRad);
            if (cosBank < 0.25f) return 0f;
            float effCos = cosBank < 0.5f ? 0.5f : cosBank;

            float turnFf = TurnFeedForward(bankDeg, airspeed, fbwRateGain);
            // fix013 D: with a usable FBW gain the pitch damper acts on the pitch rate beyond the steady turn rate (g sin tan / V), so it
            // no longer fights the turn feed-forward (pitch_loop.py: 45 deg / 142 m/s gamma sag -4.9 deg (0.1.2) -> -0.2 deg at cs130)
            float qTurnDeg = Finite(fbwRateGain) && fbwRateGain >= 1e-4f
                ? 9.81f * (float)Math.Sin(absBankRad) * (float)Math.Tan(Math.Min(absBankRad, 55f * Deg2Rad)) / Math.Max(Finite(airspeed) ? airspeed : 0f, 30f) * Rad2Deg
                : 0f;

            bool inFlare = mode == ModeStabilizedApproach && radarAlt < FlareStartAltM;
            float gammaGain = inFlare ? 0.12f : 0.075f;
            float pitchDamp = inFlare ? 0.042f : 0.035f;

            float gammaErr = gammaCmdDeg - gammaDeg;
            float upCmd = (gammaErr * gammaGain) / effCos - (pitchRateDegS - qTurnDeg) * pitchDamp + turnFf;
            // fix013 D: latched terrain pull-up uses the authority it has: full PullupStick while more than 1.5 deg below the pull gamma
            // less the pitch-rate lead (the AoA soft fade 9 -> 11 deg and the hard push below still apply).
            if (terrainPullup && fullAuthorityPullup)
            {
                // 1 deg ramp below the threshold (a hard switch chattered at cs170 tau 0.6 in pitch_loop.py)
                float lead = gammaErr - (Finite(pitchRateDegS) ? pitchRateDegS : 0f) * PullupFullStickLeadSec;
                float w = Clamp01(lead - (PullupFullStickGammaErrDeg - 1f));
                if (PullupStick * w > upCmd) upCmd = PullupStick * w;
            }

            // Tail-strike protection during landing flare (fade FlarePitchSoftDeg 6 -> FlarePitchHardDeg 8 deg, push above; < 12 deg gate).
            if (inFlare)
            {
                if (pitchDeg > FlarePitchSoftDeg && upCmd > 0f)
                    upCmd *= Fade(pitchDeg, FlarePitchSoftDeg, FlarePitchHardDeg);
                if (pitchDeg > FlarePitchHardDeg)
                {
                    float push = -0.15f * (pitchDeg - FlarePitchHardDeg);
                    if (push < upCmd) upCmd = push;
                }
            }

            // Stall / AoA protection (wing stalls near 13.5 deg; keep AI safely below 11.0 deg).
            if (aoaDeg > AoaSoftLimitDeg && upCmd > 0f)
                upCmd *= Fade(aoaDeg, AoaSoftLimitDeg, AoaHardLimitDeg);
            if (aoaDeg > AoaHardLimitDeg + 0.3f)
            {
                float push = -0.18f * (aoaDeg - (AoaHardLimitDeg + 0.3f));
                if (push < upCmd) upCmd = push;
            }
            if (aoaDeg < AoaMinDeg && upCmd < 0f)
                upCmd *= Fade(-aoaDeg, -AoaMinDeg, -AoaMinDeg + 1.5f);

            float maxUp = terrainPullup ? PullupStick : 0.78f;
            float maxDown = terrainPullup ? 0.0f : -0.45f;
            upCmd = Clamp(upCmd, maxDown, maxUp);
            return -upCmd;
        }

        /// <summary>Pre-FBW yaw input (positive = nose RIGHT). Touchdown steering and low Final decrab are applied post-filter.</summary>
        public static float ComputeYawPreFilter(
            int mode,
            float hdgErrDeg,
            float betaDeg,
            float yawRateDegS,
            float radarAlt,
            bool runwayAlign)
        {
            if (mode == ModeTouchedDown) return 0f;
            if (mode == ModeStabilizedApproach && radarAlt < 5.5f) return 0f;

            float yaw = betaDeg * 0.014f;
            if (runwayAlign && mode != ModeStabilizedApproach && Math.Abs(hdgErrDeg) < 15f)
                yaw += hdgErrDeg * 0.010f;
            return Clamp(yaw, -0.25f, 0.25f);
        }

        /// <summary>Authoritative AI landing throttle schedule: bleeds energy in pattern/final, enforces stall and terrain pull-up thrust,
        /// and fades cleanly to idle in the flare (&lt;= 7 m AGL).</summary>
        public static float AdjustThrottle(
            int mode,
            float nativeThrottle,
            float airspeed,
            float radarAlt,
            float adjustedLandingSpeed,
            float touchdownDist,
            float touchdownTime,
            bool terrainPullup,
            float aoaDeg = 0f)
        {
            float thr = Finite(nativeThrottle) ? Clamp01(nativeThrottle) : 0.5f;
            if (!Finite(airspeed) || !Finite(radarAlt)) return thr;

            if (mode == ModeAbortingLanding) return 1.0f;
            if (mode == ModeTouchedDown) return 0f;

            float vRef = SafeLandingSpeed(adjustedLandingSpeed);
            float dist = Finite(touchdownDist) && touchdownDist >= 0f ? touchdownDist : 5000f;
            float td = Finite(touchdownTime) ? touchdownTime : 30f;
            float aoa = Finite(aoaDeg) ? aoaDeg : 0f;

            if (mode == ModeJoiningPattern)
            {
                // Bleed cruise speed into flap band (104-118 m/s) during Joining_Pattern so FinalTurn starts slow and tight.
                float vTarget = Clamp(vRef + 24f, 104f, 118f);
                float cmd = Clamp(0.30f + (vTarget - airspeed) * 0.055f, 0f, 0.85f);
                if (terrainPullup || (radarAlt > 15f && (airspeed < vRef + 8f || aoa > AoaSoftLimitDeg)))
                    cmd = Math.Max(cmd, terrainPullup ? 0.96f : 0.88f);
                return cmd;
            }

            if (mode == ModeTurningToFinal)
            {
                float vTarget = vRef + Clamp((dist - 2200f) * 0.0045f, 0f, 18f);
                float cmd = Clamp(0.28f + (vTarget - airspeed) * 0.055f, 0f, 0.88f);
                if (terrainPullup || (radarAlt > 15f && (airspeed < vRef + 4f || aoa > 8.8f)))
                    cmd = Math.Max(cmd, terrainPullup ? 0.96f : 0.88f);
                return cmd;
            }

            if (mode == ModeStabilizedApproach)
            {
                if (radarAlt <= 6.5f || (radarAlt <= 10.5f && td > 0f && td < 3.0f))
                    return 0f;
                float vTarget = vRef + Clamp((dist - 800f) * 0.0035f, 0f, 12f);
                float cmd = Clamp(0.28f + (vTarget - airspeed) * 0.060f, 0f, 0.90f);
                if (radarAlt > 12f && (airspeed < vRef - 3f || aoa > 8.5f))
                {
                    float stallFloor = Clamp(0.58f + Math.Max(vRef - airspeed, (aoa - 8.5f) * 2.5f) * 0.08f, 0.58f, 0.96f);
                    if (stallFloor > cmd) cmd = stallFloor;
                }
                if (radarAlt < 15f)
                {
                    float maxFlareThr = Lerp(0f, 0.55f, InverseLerp(6.5f, 15f, radarAlt));
                    if (cmd > maxFlareThr) cmd = maxFlareThr;
                }
                return cmd;
            }

            return thr;
        }

        public const float ExitSpeed = 22f;

        /// <summary>Progressive rollout braking and smooth runway-exit taxi handoff.</summary>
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
            if (hasExit && timeOnGround >= 2.0f && speed <= ExitSpeed && remRunwayM >= 250f)
            {
                throttle = speed > 20f ? 0f : Clamp(nativeThrottle, 0f, 0.45f);
                brake = speed > 21.5f ? 0.40f : Clamp01(nativeBrake);
                return;
            }
            throttle = 0f;
            float tog = Math.Max(0f, timeOnGround);
            brake = noseOnGround
                ? Clamp(0.55f + tog * 0.60f, 0.55f, 1.0f)
                : Clamp(0.35f + tog * 0.45f, 0.35f, 0.85f);
        }

        /// <summary>True when AI SetGear(true) during landing must be deferred because IAS exceeds safe flap structural speed (&gt; 128 m/s).</summary>
        public static bool ShouldDeferGearDeploy(int mode, bool deploying, float ias, float radarAlt)
        {
            if (!deploying) return false;
            if (mode != ModeJoiningPattern && mode != ModeTurningToFinal && mode != ModeStabilizedApproach) return false;
            if (!Finite(ias) || !Finite(radarAlt)) return false;
            return ias > EarlyGearMaxSpeedMs && radarAlt > 25f;
        }

        /// <summary>True when AI should deploy gear early so drag, 9 s gear+doors, and 3 s HighLift camber finish before short final.</summary>
        public static bool ShouldDeployGearEarly(int mode, bool gearLockedRetracted, float distToTouchdownM, float ias, float radarAlt)
        {
            if (!gearLockedRetracted) return false;
            if (!Finite(distToTouchdownM) || !Finite(ias) || !Finite(radarAlt)) return false;
            if (mode == ModeStabilizedApproach)
                return distToTouchdownM >= 0f && distToTouchdownM < EarlyGearDistanceM && ias <= EarlyGearMaxSpeedMs;
            if (mode != ModeTurningToFinal) return false;
            return distToTouchdownM >= 0f && distToTouchdownM < EarlyGearDistanceM && ias <= EarlyGearMaxSpeedMs && radarAlt > 15f;
        }

        /// <summary>True when Joining_Pattern is already lined up inside the final approach corridor at safe speed.</summary>
        public static bool ShouldCaptureFinalTurnFromPattern(
            float alongM,
            float crossM,
            float rwTrackErrDeg,
            float radarAlt,
            float airspeed,
            float vRefMs)
        {
            if (!Finite(alongM) || !Finite(crossM) || !Finite(rwTrackErrDeg) || !Finite(radarAlt) || !Finite(airspeed))
                return false;
            return alongM <= -3200f && alongM >= -11000f
                && Math.Abs(crossM) <= 400f
                && Math.Abs(rwTrackErrDeg) <= 25f
                && radarAlt >= 90f && radarAlt <= 1200f
                && airspeed <= Math.Min(128f, vRefMs + 34f);
        }

        /// <summary>True when native JoinPattern(checkMode=true) switched to Turning_to_Final while still far too fast (&gt; 142 m/s).</summary>
        public static bool ShouldDeferFinalTurn(float ias) => Finite(ias) && ias > 142f;

        /// <summary>True when the aircraft is inside the stabilized final corridor and may remain in Stabilized_Approach.</summary>
        public static bool IsInStabilizedCorridor(float alongM, float crossM, float rwTrackErrDeg, float airspeed, float vRefMs)
        {
            if (!Finite(alongM) || !Finite(crossM) || !Finite(rwTrackErrDeg) || !Finite(airspeed))
                return false;
            float maxCross = Math.Max(140f, -alongM * 0.11f);
            return alongM <= -700f
                && Math.Abs(crossM) <= maxCross
                && Math.Abs(rwTrackErrDeg) <= 24f
                && airspeed <= vRefMs + 34f;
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
            // 1) Lateral overshoot inside short final (cannot align onto a 60 m runway -> go around instead of landing off-runway on unpaved grass).
            if (alongM > -1400f && Math.Abs(crossM) > Math.Max(28f, -alongM * 0.075f))
                unstabilized = true;
            // 2) Floated past ~42 % of runway still airborne (heavy bomber needs remaining runway to brake safely).
            else if (alongM > Math.Min(Math.Max(runwayLenM * 0.42f, 450f), 750f) && radarAlt > 6f)
                unstabilized = true;
            // 3) Far above glideslope inside 1.6 km.
            else if (alongM > -1600f && heightAboveTdM > Math.Max(140f, Math.Max(0f, -alongM) * 0.13f + 55f))
                unstabilized = true;
            // 4) Severe overspeed inside 1.3 km.
            else if (alongM > -1300f && airspeed > vRefMs + 32f && radarAlt > 18f)
                unstabilized = true;
            // 5) Gear still not locked extended inside 1.0 km.
            else if (alongM > -1000f && !gearExtended && radarAlt > 15f)
                unstabilized = true;

            if (!unstabilized) return 0;
            return radarAlt < 90f ? 2 : 1;
        }

        /// <summary>True when braked main bogies have settled onto the runway during Stabilized_Approach even if root radarAlt &gt;= 0.1 m.</summary>
        public static bool ShouldSwitchTouchedDown(bool mainOnGround, float radarAlt, float alongM, float airspeed, float vRefMs)
        {
            if (!mainOnGround) return false;
            if (!Finite(radarAlt) || !Finite(alongM) || !Finite(airspeed)) return false;
            return radarAlt < 1.2f && alongM > -450f && airspeed < vRefMs + 42f;
        }
    }
}
