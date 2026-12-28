// HC77SpeedLawLogic: the EAS speed law shared by the HC-77 AI states (R7; DECISIONS S2-84 strike, S2-85 transport). System only.
//
// Why: 0.5.1 run 16 / 18 (Validation/reviews/final-pass-0.5.1.md RF-P1 / RF-P3): both AI states flew the transport law
// cruiseThrottle 0.35 + 0.015 (target - a.speed) clamped to [0.20, 1]. On the design aero (dc-1.10, S2-79) throttle 0.20 holds
// ~147 m/s EAS level (run 16 t 162-168 s), the target is an EAS but a.speed is TAS, and the native airbrakes open only at
// throttle == 0f exactly (Airbrake.cs:66), which the 0.20 floor never wrote.
// Law (keys OUT/rounds/R7/RUNTIME-KEYS.md, design dc-1.11 functional.runtime.config <block>.speed_law; every speed is EAS =
// HC77AircraftController.SampleIas):
//   band   opens when eas > open = min(target + airbrake_open_above_target_mps, airbrake_open_max_eas_mps), closes when
//          eas < open - airbrake_hysteresis_mps; while active the law writes throttle 0f EXACTLY (native airbrakes open) and holds I;
//          on closing I restarts from 0.
//   else   throttle = clamp(trim(m) + Kp (target - eas) + I, throttle_min, throttle_max); I += Ki (target - eas) dt, clamped to
//          +/- integral_limit, not integrated while the output is saturated in the error's direction (anti-windup).
//   trim(m) = trim_throttle_table [[mass_kg, throttle], ...] (ascending mass), linear, clamped at the ends; unknown mass (<= 0 /
//          NaN) = the heaviest row (the higher, stall-safe throttle) [I].
// Absent keys keep the built-in (RUNTIME-KEYS provisional) value and are listed in Missing (the feature warns once).
using System;
using System.Collections.Generic;

namespace HC77Runtime.Logic
{
    public sealed class HC77SpeedLawSettings
    {
        // built-in values = the design lane dc-1.11 dev values (RUNTIME-KEYS R7 "Values", ~09:35; final in dc-1.11)
        public float GainPerMps = 0.03f, IntegralGainPerMpsS = 0.002f, IntegralLimit = 0.20f;
        public float[] TrimMassKg = { 230000f, 260000f, 300000f, 340000f, 380000f };
        public float[] TrimThrottle = { 0.0498f, 0.0709f, 0.0969f, 0.1220f, 0.1476f };
        /// <summary>0.01 (> 0): only the band writes 0f, so the clamp never opens the native airbrakes (dc-1.11 dev).</summary>
        public float ThrottleMin = 0.01f, ThrottleMax = 1f;
        public float AirbrakeOpenAboveTargetMps = 4f, AirbrakeOpenMaxEasMps = float.PositiveInfinity, AirbrakeHysteresisMps = 4f;
        public readonly List<string> Missing = new List<string>();

        /// <summary>Strike defaults (dc-1.11 dev): open cap 92 = guard ias_max 95 - 3; trim at the S2-59 target EAS, 700 m.</summary>
        public static HC77SpeedLawSettings StrikeDefaults() => new HC77SpeedLawSettings { AirbrakeOpenMaxEasMps = 92f };

        /// <summary>Transport defaults (dc-1.11 dev): trim at 112.05 EAS, 500 m; open cap 116 = release_eas_max 120 - 4.</summary>
        public static HC77SpeedLawSettings TransportDefaults() => new HC77SpeedLawSettings
        {
            TrimThrottle = new[] { 0.0784f, 0.0889f, 0.1051f, 0.1248f, 0.1475f }, AirbrakeOpenMaxEasMps = 116f,
        };

        /// <summary>ai.pallet_strike_profile.speed_law (literal paths: export_config read coverage).</summary>
        public static HC77SpeedLawSettings FromStrike(Dictionary<string, object> raw)
        {
            var s = StrikeDefaults();
            if (raw == null) { s.Missing.Add("ai.pallet_strike_profile.speed_law"); return s; }
            if (HC77Json.At(raw, "ai.pallet_strike_profile.speed_law.gain_per_mps") is double kp) s.GainPerMps = (float)kp; else s.Missing.Add("ai.pallet_strike_profile.speed_law.gain_per_mps");
            if (HC77Json.At(raw, "ai.pallet_strike_profile.speed_law.integral_gain_per_mps_s") is double ki) s.IntegralGainPerMpsS = (float)ki; else s.Missing.Add("ai.pallet_strike_profile.speed_law.integral_gain_per_mps_s");
            if (HC77Json.At(raw, "ai.pallet_strike_profile.speed_law.integral_limit") is double il) s.IntegralLimit = (float)il; else s.Missing.Add("ai.pallet_strike_profile.speed_law.integral_limit");
            if (!Table(HC77Json.At(raw, "ai.pallet_strike_profile.speed_law.trim_throttle_table"), s)) s.Missing.Add("ai.pallet_strike_profile.speed_law.trim_throttle_table");
            if (HC77Json.At(raw, "ai.pallet_strike_profile.speed_law.throttle_min") is double tn) s.ThrottleMin = (float)tn; else s.Missing.Add("ai.pallet_strike_profile.speed_law.throttle_min");
            if (HC77Json.At(raw, "ai.pallet_strike_profile.speed_law.throttle_max") is double tx) s.ThrottleMax = (float)tx; else s.Missing.Add("ai.pallet_strike_profile.speed_law.throttle_max");
            if (HC77Json.At(raw, "ai.pallet_strike_profile.speed_law.airbrake_open_above_target_mps") is double ao) s.AirbrakeOpenAboveTargetMps = (float)ao; else s.Missing.Add("ai.pallet_strike_profile.speed_law.airbrake_open_above_target_mps");
            if (HC77Json.At(raw, "ai.pallet_strike_profile.speed_law.airbrake_open_max_eas_mps") is double am) s.AirbrakeOpenMaxEasMps = (float)am; else s.Missing.Add("ai.pallet_strike_profile.speed_law.airbrake_open_max_eas_mps");
            if (HC77Json.At(raw, "ai.pallet_strike_profile.speed_law.airbrake_hysteresis_mps") is double ah) s.AirbrakeHysteresisMps = (float)ah; else s.Missing.Add("ai.pallet_strike_profile.speed_law.airbrake_hysteresis_mps");
            return s;
        }

        /// <summary>ai.transport_throttle.speed_law (literal paths: export_config read coverage).</summary>
        public static HC77SpeedLawSettings FromTransport(Dictionary<string, object> raw)
        {
            var s = TransportDefaults();
            if (raw == null) { s.Missing.Add("ai.transport_throttle.speed_law"); return s; }
            if (HC77Json.At(raw, "ai.transport_throttle.speed_law.gain_per_mps") is double kp) s.GainPerMps = (float)kp; else s.Missing.Add("ai.transport_throttle.speed_law.gain_per_mps");
            if (HC77Json.At(raw, "ai.transport_throttle.speed_law.integral_gain_per_mps_s") is double ki) s.IntegralGainPerMpsS = (float)ki; else s.Missing.Add("ai.transport_throttle.speed_law.integral_gain_per_mps_s");
            if (HC77Json.At(raw, "ai.transport_throttle.speed_law.integral_limit") is double il) s.IntegralLimit = (float)il; else s.Missing.Add("ai.transport_throttle.speed_law.integral_limit");
            if (!Table(HC77Json.At(raw, "ai.transport_throttle.speed_law.trim_throttle_table"), s)) s.Missing.Add("ai.transport_throttle.speed_law.trim_throttle_table");
            if (HC77Json.At(raw, "ai.transport_throttle.speed_law.throttle_min") is double tn) s.ThrottleMin = (float)tn; else s.Missing.Add("ai.transport_throttle.speed_law.throttle_min");
            if (HC77Json.At(raw, "ai.transport_throttle.speed_law.throttle_max") is double tx) s.ThrottleMax = (float)tx; else s.Missing.Add("ai.transport_throttle.speed_law.throttle_max");
            if (HC77Json.At(raw, "ai.transport_throttle.speed_law.airbrake_open_above_target_mps") is double ao) s.AirbrakeOpenAboveTargetMps = (float)ao; else s.Missing.Add("ai.transport_throttle.speed_law.airbrake_open_above_target_mps");
            if (HC77Json.At(raw, "ai.transport_throttle.speed_law.airbrake_open_max_eas_mps") is double am) s.AirbrakeOpenMaxEasMps = (float)am; else s.Missing.Add("ai.transport_throttle.speed_law.airbrake_open_max_eas_mps");
            if (HC77Json.At(raw, "ai.transport_throttle.speed_law.airbrake_hysteresis_mps") is double ah) s.AirbrakeHysteresisMps = (float)ah; else s.Missing.Add("ai.transport_throttle.speed_law.airbrake_hysteresis_mps");
            return s;
        }

        /// <summary>[[mass_kg, throttle], ...] with strictly ascending mass and throttle in [0, 1]; false (defaults kept) otherwise.</summary>
        static bool Table(object node, HC77SpeedLawSettings s)
        {
            if (!(node is List<object> rows) || rows.Count == 0) return false;
            var m = new float[rows.Count];
            var t = new float[rows.Count];
            for (int k = 0; k < rows.Count; k++)
            {
                if (!(rows[k] is List<object> r) || r.Count != 2 || !(r[0] is double a) || !(r[1] is double b)) return false;
                if (!(b >= 0 && b <= 1) || (k > 0 && !(a > m[k - 1]))) return false;
                m[k] = (float)a; t[k] = (float)b;
            }
            s.TrimMassKg = m; s.TrimThrottle = t;
            return true;
        }
    }

    public struct HC77SpeedLawState
    {
        /// <summary>Integral term (throttle units).</summary>
        public float Integral;
        /// <summary>Airbrake band active (throttle 0f exactly).</summary>
        public bool Band;
    }

    public static class HC77SpeedLaw
    {
        /// <summary>Level-flight trim throttle at a mass: linear in the table, clamped at the ends; unknown mass = heaviest row.</summary>
        public static float Trim(HC77SpeedLawSettings s, float massKg)
        {
            var m = s.TrimMassKg; var t = s.TrimThrottle;
            if (m == null || t == null || m.Length == 0 || t.Length != m.Length) return 0f;
            if (!(massKg > 0f) || float.IsInfinity(massKg)) return t[t.Length - 1];
            if (massKg <= m[0]) return t[0];
            for (int k = 1; k < m.Length; k++)
                if (massKg <= m[k]) return t[k - 1] + (t[k] - t[k - 1]) * (massKg - m[k - 1]) / (m[k] - m[k - 1]);
            return t[t.Length - 1];
        }

        /// <summary>Open edge of the airbrake band: min(target + open_above, open_max).</summary>
        public static float OpenEas(HC77SpeedLawSettings s, float target) => Math.Min(target + s.AirbrakeOpenAboveTargetMps, s.AirbrakeOpenMaxEasMps);

        /// <summary>Close edge: open - hysteresis.</summary>
        public static float CloseEas(HC77SpeedLawSettings s, float target) => OpenEas(s, target) - s.AirbrakeHysteresisMps;

        /// <summary>One law step (dt in s). Returns the throttle; 0f exactly while the airbrake band is active.</summary>
        public static float Step(HC77SpeedLawSettings s, ref HC77SpeedLawState st, float eas, float target, float massKg, float dt)
        {
            if (float.IsNaN(eas) || float.IsInfinity(eas)) eas = target;
            float open = OpenEas(s, target), close = open - s.AirbrakeHysteresisMps;
            if (!st.Band && eas > open) st.Band = true;
            else if (st.Band && eas < close) { st.Band = false; st.Integral = 0f; }
            if (st.Band) return 0f;
            float e = target - eas;
            float trim = Trim(s, massKg);
            float unsat = trim + s.GainPerMps * e + st.Integral;
            bool satHigh = unsat >= s.ThrottleMax && e > 0f, satLow = unsat <= s.ThrottleMin && e < 0f;
            if (dt > 0f && !satHigh && !satLow)
            {
                float lim = Math.Max(0f, s.IntegralLimit);
                st.Integral = Math.Max(-lim, Math.Min(lim, st.Integral + s.IntegralGainPerMpsS * e * dt));
            }
            float thr = trim + s.GainPerMps * e + st.Integral;
            return thr < s.ThrottleMin ? s.ThrottleMin : thr > s.ThrottleMax ? s.ThrottleMax : thr;
        }
    }
}
