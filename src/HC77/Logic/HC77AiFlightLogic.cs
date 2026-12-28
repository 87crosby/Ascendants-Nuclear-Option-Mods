// HC77AiFlightLogic (R8): pure flight helpers shared by every owned-AI HC-77 state. System only.
//
// S2-87b altitude hold [V game-api/full-BABDD626 AutopilotPlane.cs:46; Autopilot.cs:113-114]: native AutoAim scales altitudeHold by
//   Lerp(0.1, 1, (V - 0.9 Vland) / Vland) with V = dot(cockpit forward, rb.velocity - wind) (the AirspeedChecker, refreshed every 0.5 s).
//   The runtime divides the wanted radar altitude by the same factor, floored at 1 / ai.altitude_hold.max_correction (dc-1.12: 10 =
//   the reciprocal of the native 0.1 floor, so the compensation is exact down to 0.9 Vland). 0.5.2 capped it at x4, which bound below
//   TAS 88.5 and let the strike terrain-follow down to 346-442 m AGL (refly-0.5.2.md F2).
// S2-89 yaw-rate damping [DECISIONS S2-89; RUNTIME-KEYS R8 ai.yaw_damper]: after native AutoAim on an owned AI HC-77,
//   yaw = clamp(yaw - clamp(k(EAS) x r_hp, -limit, limit), -1, 1), r_hp = r - LP(r) (first-order washout, tau washout_tau_s), so a
//   steady coordinated turn (constant r) is not opposed (the 0.5.2 F5 lesson); k(EAS) linear in gain_table, clamped at the ends.
using System;
using System.Collections.Generic;

namespace HC77Runtime.Logic
{
    public sealed class HC77AltitudeHoldSettings
    {
        /// <summary>ai.altitude_hold.max_correction (dc-1.12; 0.5.2 code constant 4).</summary>
        public float MaxCorrection = 10f;
        public readonly List<string> Missing = new List<string>();

        public static HC77AltitudeHoldSettings From(HC77RuntimeConfig c)
        {
            var s = new HC77AltitudeHoldSettings();
            var raw = c?.Raw;
            if (raw != null && HC77Json.At(raw, "ai.altitude_hold.max_correction") is double mc && mc >= 1.0) s.MaxCorrection = (float)mc;
            else s.Missing.Add("ai.altitude_hold.max_correction");
            return s;
        }
    }

    public sealed class HC77YawDamperSettings
    {
        public bool Enabled = true;
        /// <summary>gain_table rows [eas_mps, rudder fraction per rad/s], EAS ascending.</summary>
        /// <summary>Built-ins = dc-1.12 dev values (RUNTIME-KEYS R8 "Values": dutch-roll zeta 0.45 with the 4 s washout).</summary>
        public float[] Eas = { 70f, 85f, 112f, 140f, 170f, 220f };
        public float[] Gain = { 4.01f, 2.85f, 2.03f, 1.60f, 1.32f, 1.03f };
        public float WashoutTauS = 4f, OutputLimit = 0.5f, MinRadarAltM = 20f;
        public readonly List<string> Missing = new List<string>();

        public static HC77YawDamperSettings From(HC77RuntimeConfig c)
        {
            var s = new HC77YawDamperSettings();
            var raw = c?.Raw;
            if (raw == null) { s.Missing.Add("ai.yaw_damper"); return s; }
            if (HC77Json.At(raw, "ai.yaw_damper.enabled") is bool en) s.Enabled = en; else s.Missing.Add("ai.yaw_damper.enabled");
            if (HC77Json.At(raw, "ai.yaw_damper.gain_table") is List<object> rows && Table(rows, out var e, out var g)) { s.Eas = e; s.Gain = g; }
            else s.Missing.Add("ai.yaw_damper.gain_table");
            if (HC77Json.At(raw, "ai.yaw_damper.washout_tau_s") is double tau && tau > 0) s.WashoutTauS = (float)tau; else s.Missing.Add("ai.yaw_damper.washout_tau_s");
            if (HC77Json.At(raw, "ai.yaw_damper.output_limit") is double lim && lim >= 0) s.OutputLimit = (float)lim; else s.Missing.Add("ai.yaw_damper.output_limit");
            if (HC77Json.At(raw, "ai.yaw_damper.min_radar_alt_m") is double ra) s.MinRadarAltM = (float)ra; else s.Missing.Add("ai.yaw_damper.min_radar_alt_m");
            return s;
        }

        static bool Table(List<object> rows, out float[] x, out float[] y)
        {
            var xs = new List<float>(); var ys = new List<float>();
            foreach (var r in rows)
                if (r is List<object> p && p.Count == 2 && p[0] is double a && p[1] is double b) { xs.Add((float)a); ys.Add((float)b); }
            x = xs.ToArray(); y = ys.ToArray();
            if (x.Length == 0 || x.Length != rows.Count) return false;
            for (int i = 1; i < x.Length; i++) if (!(x[i] > x[i - 1])) return false;
            return true;
        }
    }

    /// <summary>Per-aircraft washout state of the S2-89 damper.</summary>
    public struct HC77YawDamperState
    {
        /// <summary>Low-passed yaw rate (rad/s).</summary>
        public float RateLp;
        public bool Init;
        /// <summary>Last applied rudder delta and high-passed rate (telemetry).</summary>
        public float LastDelta, LastRateHp, LastGain;
    }

    public static class HC77AiFlightLogic
    {
        /// <summary>Native AutoAim altitude-hold factor Lerp(0.1, 1, (V - 0.9 Vland) / Vland) (AutopilotPlane.cs:46; Mathf.Lerp clamps t).</summary>
        public static float NativeHoldFactor(float airspeed, float landingSpeed)
        {
            float vl = Math.Max(landingSpeed, 1f);
            float t = (airspeed - 0.9f * vl) / vl;
            t = t < 0f ? 0f : t > 1f ? 1f : t;
            return 0.1f + 0.9f * t;
        }

        /// <summary>Radar-altitude command that the native scaling turns into <paramref name="wanted"/>: wanted / max(factor, 1 / cap).</summary>
        public static float CompensatedHold(HC77AltitudeHoldSettings s, float wanted, float airspeed, float landingSpeed)
        {
            float cap = s != null && s.MaxCorrection >= 1f ? s.MaxCorrection : 10f;
            float f = Math.Max(NativeHoldFactor(airspeed, landingSpeed), 1f / cap);
            return wanted / f;
        }

        /// <summary>The height the native AutoAim actually holds for a command: cmd x factor.</summary>
        public static float EffectiveHold(float command, float airspeed, float landingSpeed) => command * NativeHoldFactor(airspeed, landingSpeed);

        /// <summary>Gain k(EAS): linear in the table, clamped at the ends.</summary>
        public static float Gain(HC77YawDamperSettings s, float eas)
        {
            var x = s.Eas; var y = s.Gain;
            if (x == null || y == null || x.Length == 0 || y.Length != x.Length) return 0f;
            if (float.IsNaN(eas) || eas <= x[0]) return y[0];
            for (int i = 1; i < x.Length; i++)
                if (eas <= x[i]) return y[i - 1] + (y[i] - y[i - 1]) * (eas - x[i - 1]) / (x[i] - x[i - 1]);
            return y[y.Length - 1];
        }

        /// <summary>One damper step. Returns the new yaw input; updates the washout state (also when not applied, so engaging is smooth).</summary>
        public static float YawDamp(HC77YawDamperSettings s, ref HC77YawDamperState st, float yaw, float yawRateRadS, float eas, float radarAlt, float dt, bool apply)
        {
            if (float.IsNaN(yaw)) yaw = 0f;
            if (float.IsNaN(yawRateRadS) || float.IsInfinity(yawRateRadS)) { st.LastDelta = 0f; return yaw; }
            if (!st.Init) { st.RateLp = yawRateRadS; st.Init = true; }
            else if (dt > 0f)
            {
                float a = 1f - (float)Math.Exp(-dt / Math.Max(1e-3f, s.WashoutTauS));
                st.RateLp += a * (yawRateRadS - st.RateLp);
            }
            float hp = yawRateRadS - st.RateLp;
            st.LastRateHp = hp;
            st.LastGain = Gain(s, eas);
            if (!apply || !s.Enabled || radarAlt < s.MinRadarAltM) { st.LastDelta = 0f; return yaw; }
            float d = st.LastGain * hp;
            float lim = Math.Max(0f, s.OutputLimit);
            d = d < -lim ? -lim : d > lim ? lim : d;
            st.LastDelta = -d;
            float v = yaw - d;
            return v < -1f ? -1f : v > 1f ? 1f : v;
        }
    }
}
