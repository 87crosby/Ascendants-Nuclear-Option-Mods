// HC74AiAssistLogic: pure flight-envelope protection, speed control, yaw/sideslip coordination, terrain pull-up,
// and heavy-transport landing flare/rollout laws for AI-flown HC-74s (0.5.11). Pure (System only; no Unity/game types).
//
// Sign conventions (verified against BABDD626 Assembly-CSharp ControlsFilter.cs:241-298 & live QA telemetry):
//   bankDeg       : + right wing down, - left wing down
//   rollRateDegS  : + rolling right (-localAngVel.z * rad2deg)
//   inputs.roll   : + roll right, - roll left
//   pitchDeg      : + nose up, - nose down
//   noseUpRateDegS: + pitching nose up (-localAngVel.x * rad2deg)
//   inputs.pitch  : - NOSE UP (pull), + NOSE DOWN (push)
//   betaDeg       : + wind from starboard (nose left of velocity); +yaw aligns nose right into wind
//   yawRateDegS   : + nose yawing right (+localAngVel.y * rad2deg)
//   inputs.yaw    : + right rudder (yaws nose right)
//   hdgErrDeg     : + runway/target heading is to the right of nose (+yaw turns right onto heading)
//   crossErrM     : + aircraft is to the right of runway centerline (-yaw corrects left toward centerline)
using System;

namespace HC74Runtime.Logic
{
    public enum HC74AiPhase
    {
        Other = 0,
        Takeoff = 1,
        Combat = 2,
        CombatEvade = 3,
        LandingPattern = 4,
        LandingFinalTurn = 5,
        LandingApproach = 6,
        LandingRollout = 7,
        LandingAbort = 8,
        CustomMission = 9,
    }

    public struct HC74AiYawState
    {
        public float YawRateLpDegS;
        public bool Init;
    }

    public static class HC74AiAssistLogic
    {
        public const float RefStallSpeedFullMps = 71.5664f;
        public const float RefStallMassKg = 380000f;
        public const float MinMassKg = 180000f;
        public const float MaxMassKg = 420000f;
        public const float YawWashoutTauS = 3.0f;

        public static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v > hi ? hi : v);
        public static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);
        public static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);

        /// <summary>Mass-scaled full-flap stall speed Vs(m) in m/s.</summary>
        public static float StallSpeedFull(float massKg)
        {
            float m = float.IsNaN(massKg) || massKg <= 0f ? 280000f : Clamp(massKg, MinMassKg, MaxMassKg);
            return RefStallSpeedFullMps * (float)Math.Sqrt(m / RefStallMassKg);
        }

        /// <summary>Bank angle in degrees (+ = right wing down) from transform.right.y and transform.up.y.</summary>
        public static float BankDeg(float rightY, float upY)
        {
            if (float.IsNaN(rightY) || float.IsNaN(upY)) return 0f;
            return (float)(Math.Atan2(-rightY, upY) * (180.0 / Math.PI));
        }

        /// <summary>Pitch attitude in degrees (+ = nose up) from transform.forward.y.</summary>
        public static float PitchDeg(float forwardY)
        {
            if (float.IsNaN(forwardY)) return 0f;
            return (float)(Math.Asin(Clamp(forwardY, -1f, 1f)) * (180.0 / Math.PI));
        }

        /// <summary>Signed heading error in degrees (+ = target direction is to the right of forward in XZ plane).</summary>
        public static float SignedHeadingErrorDeg(float fwdX, float fwdZ, float targetX, float targetZ)
        {
            float crossY = fwdZ * targetX - fwdX * targetZ;
            float dot = fwdX * targetX + fwdZ * targetZ;
            if (Math.Abs(crossY) < 1e-9f && Math.Abs(dot) < 1e-9f) return 0f;
            return (float)(Math.Atan2(crossY, dot) * (180.0 / Math.PI));
        }

        /// <summary>Maximum safe bank angle (deg) for an AI-flown HC-74 (FBW gLimitPositive = 1.75 -> max 2.75 G).
        /// Prevents native 90-135 deg knife-edge death spirals.</summary>
        public static float MaxBankDeg(HC74AiPhase phase, float radarAlt, float eas)
        {
            float baseMax;
            switch (phase)
            {
                case HC74AiPhase.Takeoff: baseMax = 18f; break;
                case HC74AiPhase.LandingPattern: baseMax = 30f; break;
                case HC74AiPhase.LandingFinalTurn: baseMax = 28f; break;
                case HC74AiPhase.LandingApproach:
                    if (radarAlt <= 12f) return 0f;
                    if (radarAlt <= 60f) return Lerp(0f, 16f, (radarAlt - 12f) / 48f);
                    return Lerp(16f, 25f, (radarAlt - 60f) / 80f);
                case HC74AiPhase.LandingRollout: return 0f;
                case HC74AiPhase.LandingAbort: baseMax = 22f; break;
                case HC74AiPhase.CombatEvade: baseMax = 42f; break;
                case HC74AiPhase.CustomMission: baseMax = 40f; break;
                default: baseMax = 35f; break;
            }
            if (phase != HC74AiPhase.Takeoff && radarAlt < 220f)
            {
                float altCap = Lerp(14f, 35f, (radarAlt - 60f) / 160f);
                if (altCap < baseMax) baseMax = altCap;
            }
            if (eas < 105f)
            {
                float spdCap = Lerp(18f, 35f, (eas - 80f) / 25f);
                if (spdCap < baseMax) baseMax = spdCap;
            }
            return baseMax;
        }

        /// <summary>Minimum desired effective terrain clearance (m AGL) when followTerrain is true in native AI states.
        /// Returns 0 for CustomMission (transport / strike compute their own compensated altitude) or phases without followTerrain.</summary>
        public static float MinFollowTerrainAgl(HC74AiPhase phase)
        {
            switch (phase)
            {
                case HC74AiPhase.Combat: return 260f;
                case HC74AiPhase.CombatEvade: return 160f;
                case HC74AiPhase.LandingPattern: return 280f;
                case HC74AiPhase.LandingAbort: return 260f;
                default: return 0f;
            }
        }

        /// <summary>Target AGL for LandingPattern (clamps native turningRadius*3*0.05 = 510 m down to 360 m so pattern
        /// does not climb far above the glideslope before Turning to Final).</summary>
        public static float PatternAltitudeHold(float nativeHold)
        {
            if (float.IsNaN(nativeHold) || nativeHold <= 0f) return 320f;
            return Clamp(nativeHold, 280f, 360f);
        }

        /// <summary>True when AutoAim should steer velocity instead of nose to eliminate native aimVelocity:false rudder-lock sideslip.</summary>
        public static bool ForceAimVelocity(HC74AiPhase phase, float radarAlt) =>
            (phase == HC74AiPhase.LandingPattern || phase == HC74AiPhase.LandingFinalTurn) && radarAlt > 20f;

        /// <summary>Compute safe AI throttle for native states (prevents 0.35 cruiseThrottle starvation AND 166 m/s overspeed approaches).
        /// Leaves CustomMission (transport/strike) untouched except for an emergency stall floor.</summary>
        public static float AssistThrottle(
            HC74AiPhase phase, float nativeThrottle, float eas, float vs, float radarAlt,
            float massKg, float adjLandingSpeed, float distToTouchdown)
        {
            if (float.IsNaN(eas) || float.IsInfinity(eas)) return nativeThrottle;
            float vsFull = StallSpeedFull(massKg);
            float adj = (adjLandingSpeed >= 55f && adjLandingSpeed <= 100f && !float.IsNaN(adjLandingSpeed)) ? adjLandingSpeed : 72f;
            float vApp = Clamp(Math.Max(adj + 6f, 1.24f * vsFull), 74f, 94f);

            switch (phase)
            {
                case HC74AiPhase.Takeoff:
                    return nativeThrottle;

                case HC74AiPhase.LandingRollout:
                    return nativeThrottle;

                case HC74AiPhase.LandingAbort:
                    return 1f;

                case HC74AiPhase.Combat:
                {
                    float vCruise = Math.Max(142f, 1.85f * vsFull);
                    // Only take over when native starves throttle (NoTarget 0.35 / IR chop 0) or speed is dangerously low.
                    if (nativeThrottle <= 0.45f || eas < 1.55f * vsFull)
                    {
                        float thr = 0.35f + 0.025f * (vCruise - eas) - 0.015f * Clamp(vs, -15f, 15f);
                        float floor = (eas < 165f || radarAlt < 200f) ? 0.15f : 0f;
                        if (eas < 1.45f * vsFull) thr = Math.Max(thr, Lerp(0.60f, 1.0f, (1.45f * vsFull - eas) / 18f));
                        return Clamp(thr, floor, 1f);
                    }
                    return nativeThrottle;
                }

                case HC74AiPhase.CombatEvade:
                    if (nativeThrottle <= 0.05f && (eas < 130f || radarAlt < 220f)) return 0.15f;
                    if (eas < 1.35f * vsFull) return Math.Max(nativeThrottle, 0.85f);
                    return nativeThrottle;

                case HC74AiPhase.LandingPattern:
                {
                    float vPat = Clamp(Math.Max(110f, 1.55f * vsFull), 108f, 122f);
                    if (eas > vPat + 4f && radarAlt > 80f) return 0f;
                    float thr = 0.22f + 0.030f * (vPat - eas) - 0.015f * Clamp(vs, -10f, 10f);
                    return Clamp(thr, 0.05f, 0.90f);
                }

                case HC74AiPhase.LandingFinalTurn:
                {
                    float vTurn = Clamp(Math.Max(88f, 1.32f * vsFull), 86f, 102f);
                    if (eas > vTurn + 3f && radarAlt > 60f) return 0f;
                    float thr = 0.20f + 0.035f * (vTurn - eas) - 0.015f * Clamp(vs, -10f, 10f);
                    return Clamp(thr, 0.05f, 0.90f);
                }

                case HC74AiPhase.LandingApproach:
                {
                    float dist = float.IsNaN(distToTouchdown) ? 3000f : Math.Max(0f, distToTouchdown);
                    float vTarget = vApp + Clamp((dist - 800f) * 0.005f, 0f, 14f);
                    if (radarAlt < 12f)
                    {
                        if (eas > vApp - 4f) return 0f;
                        return Clamp(0.05f + 0.035f * (vApp - 2f - eas), 0.05f, 0.55f);
                    }
                    if (eas > vTarget + 2.5f) return 0f;
                    float thr = 0.16f + 0.042f * (vTarget - eas) - 0.022f * Clamp(vs + 3.5f, -6f, 6f);
                    return Clamp(thr, 0.05f, 0.92f);
                }

                case HC74AiPhase.CustomMission:
                    if (eas < 1.18f * vsFull && radarAlt > 30f)
                        return Math.Max(nativeThrottle, Clamp(0.55f + 0.04f * (1.18f * vsFull - eas), 0.55f, 1f));
                    return nativeThrottle;

                default:
                    return nativeThrottle;
            }
        }

        /// <summary>Proactive terrain / sink-rate CFIT pull-up urgency in [0, 1] (0 = normal flight).</summary>
        public static float PullUpUrgency(HC74AiPhase phase, float radarAlt, float vs, float eas, float pitchDeg, float forwardHitDistM)
        {
            if (phase == HC74AiPhase.LandingRollout) return 0f;
            if (phase == HC74AiPhase.Takeoff && radarAlt < 20f) return 0f;
            if (float.IsNaN(radarAlt) || float.IsNaN(vs) || float.IsNaN(eas)) return 0f;

            float urgency = 0f;
            if (phase == HC74AiPhase.LandingApproach)
            {
                // Below 15 m AGL, LandingFlarePitch owns sink arrest without firing full throttle.
                // Between 15..60 m, only fire emergency CFIT pull-up on severe underground-glideslope crash dives.
                if (radarAlt < 60f && radarAlt >= 15f && (vs < -12.0f || pitchDeg < -12.0f))
                {
                    float uVs = Clamp01((-vs - 12.0f) / 5.0f);
                    float uPit = Clamp01((-pitchDeg - 12.0f) / 5.0f);
                    urgency = Math.Max(uVs, uPit);
                }
                return urgency;
            }

            if (radarAlt > 2f)
            {
                // 1. Forward terrain raycast lookahead (5.0 s of flight, minimum 380 m)
                float lookDist = Math.Max(eas * 5.0f, 380f);
                if (!float.IsNaN(forwardHitDistM) && forwardHitDistM > 0f && forwardHitDistM < lookDist)
                    urgency = Math.Max(urgency, Clamp01(1.15f - forwardHitDistM / lookDist));

                // 2. Time-to-ground from current sink rate
                if (vs < -2.0f && radarAlt < 280f)
                {
                    float ttg = radarAlt / -vs;
                    if (ttg < 6.5f)
                        urgency = Math.Max(urgency, Clamp01((6.5f - ttg) / 3.5f));
                }

                // 3. Low altitude & descending outside landing approach
                if (radarAlt < 85f && vs < -3.0f)
                    urgency = Math.Max(urgency, Clamp01((85f - radarAlt) / 50f) * Clamp01((-vs - 2.0f) / 5.0f));
            }
            return Clamp01(urgency);
        }

        /// <summary>Wings-level / bank-envelope roll guard (post-FBW). Returns updated inputs.roll.</summary>
        public static float BankGuardRoll(float nativeRoll, float bankDeg, float rollRateDegS, float maxBankDeg)
        {
            if (float.IsNaN(bankDeg) || float.IsNaN(rollRateDegS)) return nativeRoll;
            if (maxBankDeg <= 0.5f)
            {
                return Clamp(-0.12f * bankDeg - 0.035f * rollRateDegS, -0.85f, 0.85f);
            }
            float excess = Math.Abs(bankDeg) - maxBankDeg;
            // Also start damping slightly 4 deg before the limit if rolling outward toward it
            float outwardRate = bankDeg >= 0f ? rollRateDegS : -rollRateDegS;
            if (excess <= 0f && !(excess > -4f && outwardRate > 4f)) return nativeRoll;
            float sign = bankDeg >= 0f ? 1f : -1f;
            float err = Math.Max(0f, excess);
            float corr = Clamp(-sign * (0.10f * err + 0.035f * Math.Max(0f, outwardRate)), -0.95f, 0.95f);
            if (bankDeg > 0f) return Math.Min(nativeRoll, corr);
            return Math.Max(nativeRoll, corr);
        }

        /// <summary>Takeoff ground/liftoff wings-level assist below 8 m AGL (fades out over 4..8 m).</summary>
        public static float TakeoffWingsLevelRoll(float nativeRoll, float bankDeg, float rollRateDegS, float radarAlt)
        {
            if (radarAlt >= 8f || float.IsNaN(bankDeg) || float.IsNaN(rollRateDegS)) return nativeRoll;
            float w = radarAlt <= 4f ? 1f : Clamp01((8f - radarAlt) / 4f);
            float cmd = Clamp(-0.12f * bankDeg - 0.035f * rollRateDegS, -0.80f, 0.80f);
            return nativeRoll + w * (cmd - nativeRoll);
        }

        /// <summary>Emergency pull-up pitch override (negative pitch = nose up). Respects AoA limit to avoid stall.</summary>
        public static float PullUpPitch(float nativePitch, float pitchDeg, float noseUpRateDegS, float aoaDeg, float urgency)
        {
            if (urgency <= 0f || float.IsNaN(pitchDeg) || float.IsNaN(noseUpRateDegS)) return nativePitch;
            float targetPitch = Lerp(5f, 11.5f, urgency);
            float cmd = Clamp(-0.10f * (targetPitch - pitchDeg) + 0.045f * noseUpRateDegS, -0.90f, 0.25f);
            if (aoaDeg > 9.5f) cmd = Math.Max(cmd, 0f);   // stall protection
            float blended = Lerp(nativePitch, cmd, Clamp01(0.45f + 0.55f * urgency));
            return Math.Min(nativePitch, blended);       // only pull MORE nose-up than native (never push down)
        }

        /// <summary>Cancels native AutopilotPlane.cs:115 banked-turn pitch coupling: when bank is capped to 28-35 deg,
        /// horizontal turn error projects onto aircraft.up and fools AutoAim into pulling +18..+32 deg zoom-climbs
        /// (+700 m above glideslope). Positive inputs.pitch = nose DOWN; never interferes with descents or low-alt climbs.</summary>
        public static float BankedTurnPitchGuard(
            HC74AiPhase phase, float nativePitch, float pitchDeg, float noseUpRateDegS,
            float vs, float bankDeg, float radarAlt, float altM, float destAltM, bool followTerrain, float targetAgl)
        {
            if (phase == HC74AiPhase.Takeoff || phase == HC74AiPhase.LandingRollout || phase == HC74AiPhase.LandingAbort)
                return nativePitch;
            if (float.IsNaN(pitchDeg) || float.IsNaN(vs) || float.IsNaN(radarAlt) || float.IsNaN(noseUpRateDegS))
                return nativePitch;

            float maxPitchDeg;
            float maxVsMps;
            if (phase == HC74AiPhase.LandingFinalTurn)
            {
                if (radarAlt < 160f) return nativePitch;
                float altAboveM = float.IsNaN(destAltM) ? (radarAlt - 420f) : Math.Min(altM - destAltM, radarAlt - 220f);
                float t = Clamp01((altAboveM + 150f) / 190f);   // 0 when 150 m below target, 1 when >= 40 m above
                maxPitchDeg = Lerp(9.5f, 2.0f, t);
                maxVsMps = Lerp(13.0f, 2.0f, t);
            }
            else if (phase == HC74AiPhase.LandingPattern)
            {
                if (radarAlt < 200f) return nativePitch;
                float wantAgl = targetAgl > 100f ? targetAgl : 340f;
                float altAboveM = radarAlt - wantAgl;
                float t = Clamp01((altAboveM + 120f) / 170f);   // 0 when 120 m below pattern AGL, 1 when >= 50 m above
                maxPitchDeg = Lerp(9.5f, 2.5f, t);
                maxVsMps = Lerp(13.0f, 2.5f, t);
            }
            else if (phase == HC74AiPhase.LandingApproach)
            {
                if (radarAlt < 24f) return nativePitch;         // VS flare owns pitch below 24 m
                maxPitchDeg = 0.0f;
                maxVsMps = -1.5f;
            }
            else
            {
                // Combat / CombatEvade / CustomMission / Other: only damp bogus zoom-climb when banked and safely clear of terrain
                if (Math.Abs(bankDeg) < 10f || radarAlt < 260f) return nativePitch;
                float altAboveM = followTerrain
                    ? (radarAlt - Math.Max(targetAgl, 300f))
                    : (float.IsNaN(destAltM) ? (radarAlt - 350f) : Math.Min(altM - destAltM, radarAlt - 260f));
                float t = Clamp01((altAboveM + 200f) / 260f);
                maxPitchDeg = Lerp(13.5f, 5.5f, t);
                maxVsMps = Lerp(20.0f, 7.0f, t);
            }

            float pExcess = pitchDeg - maxPitchDeg;
            float vExcess = vs - maxVsMps;
            if (pExcess <= -2.5f && vExcess <= -2.5f) return nativePitch;
            float w = Clamp01(Math.Max((pExcess + 2.5f) / 2.5f, (vExcess + 2.5f) / 2.5f));
            float pGain = phase == HC74AiPhase.LandingApproach ? 0.13f : 0.085f;
            float vGain = phase == HC74AiPhase.LandingApproach ? 0.065f : 0.045f;
            float holdCmd = Clamp(pGain * pExcess + vGain * vExcess + 0.045f * noseUpRateDegS, -0.10f, 0.65f);
            float floorIn = Math.Max(nativePitch, holdCmd);
            return Lerp(nativePitch, floorIn, w);
        }

        /// <summary>Airborne yaw coordination + anti-oscillation (eliminates native +-1.0 rudder limit cycles on final and in cruise).
        /// Positive beta -> positive yaw (right rudder aligns nose into wind); positive yawRateHp -> negative yaw (damps swing).</summary>
        public static float CoordinateAirborneYaw(
            ref HC74AiYawState st, float nativeYaw, float betaDeg, float yawRateDegS, float dt,
            float radarAlt, bool apply, float runwayHdgErrDeg = 0f, bool alignRunway = false)
        {
            if (float.IsNaN(yawRateDegS) || float.IsInfinity(yawRateDegS)) return nativeYaw;
            if (!st.Init) { st.YawRateLpDegS = yawRateDegS; st.Init = true; }
            else if (dt > 0f && !float.IsNaN(dt))
            {
                float a = 1f - (float)Math.Exp(-dt / YawWashoutTauS);
                st.YawRateLpDegS += a * (yawRateDegS - st.YawRateLpDegS);
            }
            if (!apply || radarAlt <= 4f || float.IsNaN(betaDeg)) return nativeYaw;

            float hp = yawRateDegS - st.YawRateLpDegS;
            float baseYaw = Clamp(nativeYaw, -0.22f, 0.22f);
            float damp = 0.032f * betaDeg - 0.042f * hp;
            if (alignRunway && !float.IsNaN(runwayHdgErrDeg))
                damp += Clamp(0.015f * runwayHdgErrDeg, -0.25f, 0.25f);
            damp = Clamp(damp, -0.55f, 0.55f);
            return Clamp(baseYaw + damp, -0.65f, 0.65f);
        }

        /// <summary>True when a Stabilized_Approach has floated too far past touchdownPoint and must execute a clean go-around
        /// instead of running out of runway.</summary>
        public static bool ShouldAbortOvershoot(float alongPastTouchdownM, float runwayLengthM, float radarAlt)
        {
            if (float.IsNaN(alongPastTouchdownM) || float.IsNaN(radarAlt)) return false;
            float maxAlong = runwayLengthM > 500f ? runwayLengthM * 0.42f : 400f;
            return (alongPastTouchdownM > 280f && radarAlt > 16f) || (alongPastTouchdownM > maxAlong && radarAlt > 2.5f);
        }

        /// <summary>Heavy-transport vertical-speed-controlled approach-to-flare transition below 24 m AGL. Smoothly guides
        /// sink from -4.6 m/s at 24 m to a soft -1.2 m/s touchdown without letting native AutoAim slam full nose-down right
        /// above the threshold or float in ground effect. Negative pitch input = nose UP.</summary>
        public static float LandingFlarePitch(float nativePitch, float radarAlt, float vs, float pitchDeg, float noseUpRateDegS)
        {
            if (radarAlt >= 24f || float.IsNaN(radarAlt) || float.IsNaN(vs) || float.IsNaN(pitchDeg)) return nativePitch;
            float h = Clamp01((radarAlt - 0.5f) / 23.5f);
            float vsTarget = Lerp(-1.2f, -4.6f, h);
            float vsErr = vsTarget - vs;   // positive when sinking too fast (pull up = -pitch), negative when floating (push down = +pitch)
            // +0.20 feedforward matches full-flap 1G elevator trim at 85-95 m/s so proportional control has zero float offset
            float cmd = Clamp(0.20f - 0.22f * vsErr + 0.055f * noseUpRateDegS, -0.65f, 0.55f);
            if (pitchDeg >= 5.0f) cmd = Math.Max(cmd, 0.10f);    // tailstrike guard
            if (pitchDeg <= -2.0f) cmd = Math.Min(cmd, -0.10f);  // nose-gear-first guard
            float blend = Clamp01((24f - radarAlt) / 8f);
            return Lerp(nativePitch, cmd, blend);
        }

        /// <summary>Continuous (zero bang-bang) approach dive guard (24..650 m AGL): limits steep dives above 120 m,
        /// damps native +0.98 short-final nose-down spikes below 60 m, and smoothly tapers allowable sink to -5.5 m/s at 24 m.</summary>
        public static float ApproachDiveGuardPitch(float nativePitch, float radarAlt, float vs, float pitchDeg, float noseUpRateDegS)
        {
            if (radarAlt < 24f || radarAlt > 650f || float.IsNaN(vs) || float.IsNaN(pitchDeg)) return nativePitch;
            float guardedNative = (radarAlt < 60f && vs < -3.5f && nativePitch > 0.30f) ? 0.30f : nativePitch;
            float maxSink, maxDive;
            if (radarAlt <= 120f)
            {
                float frac = Clamp01((radarAlt - 24f) / 96f);
                maxSink = Lerp(-5.5f, -9.5f, frac);
                maxDive = Lerp(-5.0f, -9.0f, frac);
            }
            else
            {
                float frac = Clamp01((radarAlt - 120f) / 330f);
                maxSink = Lerp(-9.5f, -15.5f, frac);
                maxDive = Lerp(-9.0f, -11.5f, frac);
            }
            float sExcess = maxSink - vs;
            float pExcess = maxDive - pitchDeg;
            if (sExcess <= 0f && pExcess <= 0f) return guardedNative;
            float blend = Clamp01(Math.Max(sExcess / 3.5f, pExcess / 3.5f));
            float pitchCmd = Clamp(-0.08f * (maxDive + 0.8f - pitchDeg) - 0.09f * (maxSink + 0.8f - vs) + 0.045f * noseUpRateDegS, -0.55f, 0.20f);
            return Lerp(guardedNative, Math.Min(guardedNative, pitchCmd), blend);
        }

        /// <summary>Post-touchdown rollout pitch: firmly lowers nose to -0.6 deg to keep mains planted and prevent bounce.</summary>
        public static float RolloutPitch(float pitchDeg, float noseUpRateDegS)
        {
            if (float.IsNaN(pitchDeg) || float.IsNaN(noseUpRateDegS)) return 0f;
            return Clamp(0.14f * (pitchDeg + 0.6f) + 0.055f * noseUpRateDegS, -0.25f, 0.65f);
        }

        /// <summary>Progressive post-touchdown brake (0 while airborne on any brief hop, ramps 0.45 -> 1.0 over 1 s on wheels).</summary>
        public static float RolloutBrake(float nativeBrake, float ias, bool weightOnWheels, float timeOnGround)
        {
            if (ias <= 16f) return nativeBrake;
            if (!weightOnWheels) return 0f;
            return Clamp(0.45f + 0.55f * Math.Max(0f, timeOnGround), 0.45f, 1.0f);
        }

        /// <summary>Damped runway centerline rollout steering (no +-1.0 rudder swerving).</summary>
        public static float RolloutYaw(float nativeYaw, float hdgErrDeg, float crossErrM, float yawRateDegS, float ias, bool hasRunway)
        {
            if (ias <= 12f || !hasRunway || float.IsNaN(hdgErrDeg) || float.IsNaN(crossErrM)) return nativeYaw;
            return Clamp(0.035f * hdgErrDeg - 0.012f * crossErrM - 0.045f * yawRateDegS, -0.55f, 0.55f);
        }
    }
}
