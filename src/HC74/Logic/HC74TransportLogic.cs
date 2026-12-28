// HC74TransportLogic: pure values and decisions of the HC-74 airdrop state (lane runtime-B2, R4). System only.
//
// Config [V RT/Config/HC74.runtime.json ai]: drop_speed_mps 112.05, drop_radarAlt_m [200, 400, 600] (= design.json
// functional.ai.transport_state.drop_heights_radarAlt_m min / preferred / max). Speed rule [V transport_state.drop_speed_rule]:
// max(0.75 cornerSpeed, 1.35 landingSpeed) from the live AircraftParameters; 138 / 83 m/s -> max(103.5, 112.05) = 112.05 [M].
// The config value is the fallback when the live parameters are unusable (the MC-36 constant 119.2 is no longer used).
// Release reach (MC-36 basis, AI/HC74TransportState.cs): P = P_exit + V_h (latency + r t_d), t_d = deploy + alt / descent.
using System;
using System.Collections.Generic;

namespace HC74Runtime.Logic
{
    public static class HC74TransportLogic
    {
        public sealed class Settings
        {
            public float DropSpeed = 112.05f;
            public float DropAltMin = 200f, DropAltPreferred = 400f, DropAltMax = 600f;
            public float CornerFraction = 0.75f, LandingMultiplier = 1.35f;
            public readonly List<string> Missing = new List<string>();

            public static Settings From(HC74RuntimeConfig c)
            {
                var s = new Settings();
                var raw = c?.Raw;
                if (raw == null) { s.Missing.Add("ai"); return s; }
                if (HC74Json.At(raw, "ai.drop_speed_mps") is double v && v > 0) s.DropSpeed = (float)v; else s.Missing.Add("ai.drop_speed_mps");
                if (HC74Json.At(raw, "ai.drop_radarAlt_m") is List<object> l && l.Count == 3 && l[0] is double a && l[1] is double b && l[2] is double d
                    && a > 0 && a <= b && b <= d)
                {
                    s.DropAltMin = (float)a; s.DropAltPreferred = (float)b; s.DropAltMax = (float)d;
                }
                else s.Missing.Add("ai.drop_radarAlt_m");
                return s;
            }
        }

        /// <summary>S2-85 (R7): the transport throttle on EAS (config ai.transport_throttle, dc-1.11; RUNTIME-KEYS R7). The speed law
        /// (HC74SpeedLaw) replaces all three 0.5.1 throttle writes: Aim / FlyHoldHeading (SpeedThrottle floor 0.20 on TAS), the
        /// post-release nullifier (fixed floor 0.75) and FlyWaiting (raw cruiseThrottle 0.35); run 18 flew EAS 123 / 135.7 at the
        /// releases and IAS 139 -> 169 m/s in Waiting [M final-pass-0.5.1.md RF-P3]. Separate from Settings so the 0.5.x Missing
        /// list is unchanged.</summary>
        public sealed class ThrottleSettings
        {
            public HC74SpeedLawSettings Law = HC74SpeedLawSettings.TransportDefaults();
            /// <summary>Floor of the post-release nullifier throttle (was HC74Config.AI.NullifierMinThrottle 0.75).</summary>
            public float NullifierThrottleFloor = 0f;
            /// <summary>Waiting / orbit EAS target (dc-1.11 dev 112.05); NaN = the drop speed target.</summary>
            public float WaitingEasMps = float.NaN;
            /// <summary>No cargo release above this EAS (ShouldRelease gate, S2-85).</summary>
            public float ReleaseEasMax = 120f;
            public readonly List<string> Missing = new List<string>();

            public static ThrottleSettings From(HC74RuntimeConfig c)
            {
                var s = new ThrottleSettings();
                var raw = c?.Raw;
                s.Law = HC74SpeedLawSettings.FromTransport(raw);
                s.Missing.AddRange(s.Law.Missing);
                if (raw == null) { s.Missing.Add("ai.transport_throttle"); return s; }
                if (HC74Json.At(raw, "ai.transport_throttle.nullifier_throttle_floor") is double nf) s.NullifierThrottleFloor = (float)nf; else s.Missing.Add("ai.transport_throttle.nullifier_throttle_floor");
                if (HC74Json.At(raw, "ai.transport_throttle.waiting_eas_mps") is double we && we > 0) s.WaitingEasMps = (float)we; else s.Missing.Add("ai.transport_throttle.waiting_eas_mps");
                if (HC74Json.At(raw, "ai.transport_throttle.release_eas_max_mps") is double re && re > 0) s.ReleaseEasMax = (float)re; else s.Missing.Add("ai.transport_throttle.release_eas_max_mps");
                return s;
            }
        }

        /// <summary>Waiting target: waiting_eas_mps, else the drop speed target.</summary>
        public static float WaitingTarget(ThrottleSettings s, float dropTarget) => s.WaitingEasMps > 0f ? s.WaitingEasMps : dropTarget;

        /// <summary>S2-85 release gate: no cargo release above release_eas_max_mps (EAS); NaN EAS refuses.</summary>
        public static bool ReleaseSpeedOk(ThrottleSettings s, float eas) => eas <= s.ReleaseEasMax;

        /// <summary>Post-release nullifier throttle: the law's throttle, floored at nullifier_throttle_floor (0f stays exactly 0f).</summary>
        public static float NullifierThrottle(ThrottleSettings s, float lawThrottle) => Math.Max(lawThrottle, s.NullifierThrottleFloor);

        /// <summary>Drop speed target: max(0.75 corner, 1.35 landing) from the live parameters, else the config drop speed.</summary>
        public static float SpeedTarget(Settings s, float cornerSpeed, float landingSpeed)
        {
            if (!(cornerSpeed > 0f) || !(landingSpeed > 0f)) return s.DropSpeed;
            return Math.Max(cornerSpeed * s.CornerFraction, landingSpeed * s.LandingMultiplier);
        }

        public static bool InDropBand(Settings s, float radarAlt) => radarAlt >= s.DropAltMin && radarAlt <= s.DropAltMax;

        /// <summary>Front-exit rule [V design.json functional.ai.transport_state.front_exit, runtime.release_guards.front_exit]:
        /// a front-exit item is a dead rail airborne (latency +inf); on the ground it is usable (the guard checks speed and doors).</summary>
        public static bool FrontExitUsable(bool frontExit, bool onGround) => !frontExit || onGround;

        /// <summary>Horizontal travel of a released item until it lands: v_h (latency + retention x (deploy + alt / descent)).</summary>
        public static float Drift(float horizontalSpeed, float latency, float retention, float deployDelay, float alt, float descentSpeed)
        {
            float tDesc = deployDelay + alt / Math.Max(descentSpeed, 0.1f);
            if (float.IsInfinity(latency) || float.IsNaN(latency)) return float.PositiveInfinity;
            return horizontalSpeed * (latency + retention * tDesc);
        }
    }
}
