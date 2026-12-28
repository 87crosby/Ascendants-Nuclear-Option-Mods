// HC74PalletStrikeLogic: pure pass machine of HC74PalletStrikeState (DV-11 / DECISIONS S2-37; lane runtime-B2, R4). System only.
//
// Design [V design.json dc-1.7 functional.ai.pallet_strike_state]:
//   window  = runtime config rapid_dragon.guard (S2-5 / S2-27; read through HC74GuardSettings, the A1 settings object, so the strings
//             live in one place): IAS [70, 95] m/s, >= 350 m AGL, AoA <= 10, |beta| <= 5, <= 10000 m MSL, fpa >= -2 deg, predicted
//             last release >= 150 m AGL.
//   profile = climb / descend to max(guard.height_agl_min + 200, minimumRadarAlt) AGL (= max(550, 40) = 550 m [M]), fly the
//             mass-scheduled IAS (DECISIONS S2-59, R4c; was the window centre 82.5 m/s, below landingSpeed 83): clamp(ias_vs_factor x
//             Vs_full(m), guard.ias_min + ias_window_inset_mps, guard.ias_max - ias_window_inset_mps) with full high lift and
//             Vs_full(m) = vs_full_mtow_mps x sqrt(m / vs_ref_mass_kg) [V functional.performance.AI_speeds: 71.5664 m/s at 380,000 kg]
//             = clamp(1.25 Vs_full, 75, 90): MTOW 89.46 m/s; wings level, AoA inside the guard; launch inside 0.8 x
//             targetRequirements.maxRange with heading error <= 30 deg; ONE module per pass; egress.
//   targets = CombatAI target search on the pallet stations (cargo stations are skipped, CombatAI.cs:278).
// Presses happen only when HC74ReleaseGuard.WouldAllow is true (the input GuardAllows); the state never presses into a refusal.
// The profile numbers have no dc-1.7 config key: dc-1.8 keys (DS-11, config schema 1.1) ai.pallet_strike_profile.{height_margin_m,
// launch_range_fraction, heading_error_max_deg, ias_vs_factor, ias_window_inset_mps, vs_full_mtow_mps, vs_ref_mass_kg}; absent -> the
// design / S2-59 value + Missing (the feature warns once).
// R7 (DECISIONS S2-84, RF-P1; keys RUNTIME-KEYS R7, dc-1.11 ai.pallet_strike_profile.*): the state flies its own EAS speed law
// (speed_law, HC74SpeedLaw: throttle 0f exactly with the native airbrakes above min(target + 4, 92), trim(m) + P + I inside); it
// enters Setup only with fpa >= setup_entry_fpa_min_deg and presses only while fpa >= it (the S2-60 commit re-check keeps a margin);
// Setup holds the MSL altitude captured at entry (setup_hold_msl); a yaw-rate damper acts after AutoAim in Setup and in Transit inside
// the launch cone (setup_yaw_damper_gain_s x r x (yaw_damper_ref_eas_mps / eas)^2). New keys are reported in MissingR7 (the dc-1.8
// Missing list is unchanged).
// Runtime-chosen [I] until R8: SetupTimeoutS 40 (inside the launch zone but refused that long -> egress and re-run), EgressS 25, the
// overshoot rule (heading error > 90 deg or range < MinRangeFraction x maxRange -> egress); R8 reads them as dc-1.12 keys.
// R8 (DECISIONS S2-87 / S2-88, RF2-P1..P5; keys RUNTIME-KEYS R8, dc-1.12):
//   (a) Transit -> Setup on geometry only (zone && not overshot); setup_entry_fpa_min_deg is the PRESS floor only.
//   (b) altitude hold: HC74AiFlightLogic (ai.altitude_hold.max_correction 10, native airspeed definition).
//   (c) level approach: range <= zone outer + level_approach_lead_m -> MSL hold at max(current MSL, target ground + profile AGL),
//       followTerrain false (ignoreCollisions false: the native terrain warning stays active); released past + hysteresis or in Egress.
//   (d) Transit range below the minimum -> Egress ("overshoot (transit)"); Egress breaks away egress_break_deg off the target bearing
//       once no module is in the hold, and ends only after egress_s, !Busy and range >= egress_min_distance_m.
//   (e) run-in point P = target - attackDir x (zone outer + run_in_final_m) until within run_in_capture_radius_m of P (or heading error
//       <= run_in_capture_heading_deg with range >= zone outer + run_in_final_m), then the target; the S2-84 damper acts only with
//       |bank| <= yaw_damper_bank_max_deg and heading error <= yaw_damper_heading_max_deg.
//   S2-88: free-fall classes (release_solution.module_classes) replace the zone by the release solution (HC74ReleaseSolutionLogic):
//       Setup while the solution is valid, range <= throw + setup_lead_m and heading error <= heading_error_max_deg; press when the
//       predicted impact centroid is within the along / cross tolerances; along > tolerance (release point passed) = overshoot.
// R8b (R8 acceptance F2 / F3; no new key): the state latches the strike target for the pass (KeepLatchedTarget: a nearest-flip inside
//   run_in_capture_radius_m never re-seeds the run-in), a pass that starts aligned outside the zone captures at once (BeginRunIn with
//   the geometry), and free-fall passes aim the ground track at the wind-lead point (HC74ReleaseSolutionLogic.CrossLead), so the
//   heading error of a free-fall input is measured to that point.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HC74Runtime.Logic
{
    public enum HC74StrikePhase { Transit, Setup, Egress, Done }

    public static class HC74PalletStrikeLogic
    {
        public sealed class Settings
        {
            public bool Enabled = true;
            public HC74GuardSettings Guard = new HC74GuardSettings();
            public float HeightMarginM = 200f, LaunchRangeFraction = 0.8f, HeadingErrorMaxDeg = 30f;
            /// <summary>S2-59 IAS rule: factor on Vs_full, window inset (m/s), Vs_full at the reference mass (m/s), reference mass (kg).</summary>
            public float IasVsFactor = 1.25f, IasWindowInsetMps = 5f, VsFullMtowMps = 71.5664f, VsRefMassKg = 380000f;
            public float SetupTimeoutS = 40f, EgressS = 25f, MinRangeFraction = 0.15f, OvershootHeadingDeg = 90f;
            public readonly List<string> Missing = new List<string>();
            /// <summary>S2-84 (R7): strike EAS speed law (ai.pallet_strike_profile.speed_law).</summary>
            public HC74SpeedLawSettings SpeedLaw = HC74SpeedLawSettings.StrikeDefaults();
            /// <summary>S2-84: Setup holds the MSL altitude captured at entry (AutoAim followTerrain false).</summary>
            public bool SetupHoldMsl = true;
            /// <summary>S2-84: Transit -> Setup and the press only with the flight-path angle >= this (deg).</summary>
            public float SetupEntryFpaMinDeg = -1f;
            /// <summary>S2-84: yaw damper gain (rudder fraction per rad/s at the reference EAS) and its reference EAS (m/s); dc-1.11 dev 5.0 / 85.</summary>
            public float SetupYawDamperGainS = 5.0f, YawDamperRefEasMps = 85f;
            /// <summary>R7 keys absent from the config (built-in value used; the state warns once).</summary>
            public readonly List<string> MissingR7 = new List<string>();
            /// <summary>S2-87 (R8): Setup bank limit (deg; was the code constant SetupBankDeg 10).</summary>
            public float SetupBankDeg = 10f;
            /// <summary>S2-87c level approach: lead beyond the zone outer edge and release hysteresis (m).</summary>
            public float LevelApproachLeadM = 2000f, LevelApproachHysteresisM = 500f;
            /// <summary>S2-87d egress: break angle off the target bearing (deg) and minimum distance before the turn back (m).</summary>
            public float EgressBreakDeg = 120f, EgressMinDistanceM = 8000f;   // dc-1.12 dev (RUNTIME-KEYS R8 Values)
            /// <summary>S2-87e run-in: straight final (m), capture radius (m), capture heading error (deg).</summary>
            public float RunInFinalM = 3000f, RunInCaptureRadiusM = 500f, RunInCaptureHeadingDeg = 10f;
            /// <summary>S2-87e: the S2-84 damper acts only with |bank| and heading error inside these (deg).</summary>
            public float YawDamperBankMaxDeg = 5f, YawDamperHeadingMaxDeg = 10f;
            /// <summary>S2-88 free-fall release solution.</summary>
            public HC74ReleaseSolutionSettings Solution = new HC74ReleaseSolutionSettings();
            /// <summary>R8 keys absent from the config (built-in value used; the state warns once).</summary>
            public readonly List<string> MissingR8 = new List<string>();

            public static Settings From(HC74RuntimeConfig c) => From(c, HC74GuardSettings.From(c));

            public static Settings From(HC74RuntimeConfig c, HC74GuardSettings guard)
            {
                var s = new Settings { Guard = guard ?? new HC74GuardSettings() };
                var raw = c?.Raw;
                if (raw == null) { s.Missing.Add("ai"); return s; }
                if (HC74Json.At(raw, "ai.pallet_strike") is bool b) s.Enabled = b; else s.Missing.Add("ai.pallet_strike");
                // literal paths so the export_config read-coverage scan lists them (absent in dc-1.7: proposed dc-1.8 keys)
                if (HC74Json.At(raw, "ai.pallet_strike_profile.height_margin_m") is double hm) s.HeightMarginM = (float)hm;
                else s.Missing.Add("ai.pallet_strike_profile.height_margin_m");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.launch_range_fraction") is double rf) s.LaunchRangeFraction = (float)rf;
                else s.Missing.Add("ai.pallet_strike_profile.launch_range_fraction");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.heading_error_max_deg") is double he) s.HeadingErrorMaxDeg = (float)he;
                else s.Missing.Add("ai.pallet_strike_profile.heading_error_max_deg");
                // S2-59 mass-scheduled strike IAS (dc-1.8 keys)
                if (HC74Json.At(raw, "ai.pallet_strike_profile.ias_vs_factor") is double vf) s.IasVsFactor = (float)vf;
                else s.Missing.Add("ai.pallet_strike_profile.ias_vs_factor");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.ias_window_inset_mps") is double wi) s.IasWindowInsetMps = (float)wi;
                else s.Missing.Add("ai.pallet_strike_profile.ias_window_inset_mps");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.vs_full_mtow_mps") is double vs) s.VsFullMtowMps = (float)vs;
                else s.Missing.Add("ai.pallet_strike_profile.vs_full_mtow_mps");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.vs_ref_mass_kg") is double rm) s.VsRefMassKg = (float)rm;
                else s.Missing.Add("ai.pallet_strike_profile.vs_ref_mass_kg");
                // S2-84 (R7, dc-1.11 keys)
                s.SpeedLaw = HC74SpeedLawSettings.FromStrike(raw);
                s.MissingR7.AddRange(s.SpeedLaw.Missing);
                if (HC74Json.At(raw, "ai.pallet_strike_profile.setup_hold_msl") is bool hold) s.SetupHoldMsl = hold;
                else s.MissingR7.Add("ai.pallet_strike_profile.setup_hold_msl");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.setup_entry_fpa_min_deg") is double fm) s.SetupEntryFpaMinDeg = (float)fm;
                else s.MissingR7.Add("ai.pallet_strike_profile.setup_entry_fpa_min_deg");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.setup_yaw_damper_gain_s") is double yg) s.SetupYawDamperGainS = (float)yg;
                else s.MissingR7.Add("ai.pallet_strike_profile.setup_yaw_damper_gain_s");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.yaw_damper_ref_eas_mps") is double yr && yr > 0) s.YawDamperRefEasMps = (float)yr;
                else s.MissingR7.Add("ai.pallet_strike_profile.yaw_damper_ref_eas_mps");
                // S2-87 / S2-88 (R8, dc-1.12 keys; literal paths for the read-coverage scan)
                if (HC74Json.At(raw, "ai.pallet_strike_profile.min_range_fraction") is double mr) s.MinRangeFraction = (float)mr;
                else s.MissingR8.Add("ai.pallet_strike_profile.min_range_fraction");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.overshoot_heading_deg") is double oh) s.OvershootHeadingDeg = (float)oh;
                else s.MissingR8.Add("ai.pallet_strike_profile.overshoot_heading_deg");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.setup_timeout_s") is double sto) s.SetupTimeoutS = (float)sto;
                else s.MissingR8.Add("ai.pallet_strike_profile.setup_timeout_s");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.setup_bank_deg") is double sb) s.SetupBankDeg = (float)sb;
                else s.MissingR8.Add("ai.pallet_strike_profile.setup_bank_deg");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.egress_s") is double es) s.EgressS = (float)es;
                else s.MissingR8.Add("ai.pallet_strike_profile.egress_s");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.egress_break_deg") is double eb) s.EgressBreakDeg = (float)eb;
                else s.MissingR8.Add("ai.pallet_strike_profile.egress_break_deg");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.egress_min_distance_m") is double ed) s.EgressMinDistanceM = (float)ed;
                else s.MissingR8.Add("ai.pallet_strike_profile.egress_min_distance_m");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.level_approach_lead_m") is double ll) s.LevelApproachLeadM = (float)ll;
                else s.MissingR8.Add("ai.pallet_strike_profile.level_approach_lead_m");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.level_approach_hysteresis_m") is double lh) s.LevelApproachHysteresisM = (float)lh;
                else s.MissingR8.Add("ai.pallet_strike_profile.level_approach_hysteresis_m");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.run_in_final_m") is double rfm) s.RunInFinalM = (float)rfm;
                else s.MissingR8.Add("ai.pallet_strike_profile.run_in_final_m");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.run_in_capture_radius_m") is double rcr) s.RunInCaptureRadiusM = (float)rcr;
                else s.MissingR8.Add("ai.pallet_strike_profile.run_in_capture_radius_m");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.run_in_capture_heading_deg") is double rch) s.RunInCaptureHeadingDeg = (float)rch;
                else s.MissingR8.Add("ai.pallet_strike_profile.run_in_capture_heading_deg");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.yaw_damper_bank_max_deg") is double ybm) s.YawDamperBankMaxDeg = (float)ybm;
                else s.MissingR8.Add("ai.pallet_strike_profile.yaw_damper_bank_max_deg");
                if (HC74Json.At(raw, "ai.pallet_strike_profile.yaw_damper_heading_max_deg") is double yhm) s.YawDamperHeadingMaxDeg = (float)yhm;
                else s.MissingR8.Add("ai.pallet_strike_profile.yaw_damper_heading_max_deg");
                s.Solution = HC74ReleaseSolutionSettings.From(raw);
                s.MissingR8.AddRange(s.Solution.Missing);
                return s;
            }
        }

        /// <summary>Profile height AGL: max(guard.height_agl_min + margin, minimumRadarAlt).</summary>
        public static float TargetAgl(Settings s, float minimumRadarAlt) => Math.Max(s.Guard.HeightAglMin + s.HeightMarginM, minimumRadarAlt);

        /// <summary>Centre of the guard IAS window ((70 + 95) / 2 = 82.5 m/s); the profile IAS only when the inset window is empty.</summary>
        public static float WindowCentreIas(Settings s) => 0.5f * (s.Guard.IasMin + s.Guard.IasMax);

        /// <summary>Full-high-lift stall speed at a mass: vs_full_mtow_mps x sqrt(m / vs_ref_mass_kg) (S2-59). A mass that is not
        /// positive (unknown) counts as the reference mass (MTOW: the higher, stall-safe speed) [I R4c].</summary>
        public static float VsFull(Settings s, float massKg)
        {
            float refM = s.VsRefMassKg > 0f ? s.VsRefMassKg : 1f;
            float m = massKg > 0f && !float.IsInfinity(massKg) ? massKg : refM;
            return s.VsFullMtowMps * (float)Math.Sqrt(m / refM);
        }

        /// <summary>Profile IAS (S2-59): clamp(ias_vs_factor x Vs_full(m), guard.ias_min + inset, guard.ias_max - inset); the window
        /// centre when the inset window is empty (inset too large for the guard window).</summary>
        public static float TargetIas(Settings s, float massKg)
        {
            float lo = s.Guard.IasMin + s.IasWindowInsetMps, hi = s.Guard.IasMax - s.IasWindowInsetMps;
            if (!(hi >= lo)) return WindowCentreIas(s);
            float v = s.IasVsFactor * VsFull(s, massKg);
            return v < lo ? lo : v > hi ? hi : v;
        }

        /// <summary>Launch geometry: range inside fraction x maxRange and heading error inside the limit.</summary>
        public static bool InLaunchZone(Settings s, float range, float maxRange, float headingErrDeg) =>
            maxRange > 0f && range <= s.LaunchRangeFraction * maxRange && Math.Abs(headingErrDeg) <= s.HeadingErrorMaxDeg;

        /// <summary>S2-84 yaw damper (after AutoAim): clamp(yaw - k r (ref / max(eas, 1))^2, -1, 1); r in rad/s (+ = nose right).</summary>
        public static float YawDamp(Settings s, float yaw, float yawRateRadS, float eas)
        {
            if (float.IsNaN(yawRateRadS) || float.IsNaN(yaw)) return float.IsNaN(yaw) ? 0f : yaw;
            float q = s.YawDamperRefEasMps / Math.Max(eas > 0f ? eas : s.YawDamperRefEasMps, 1f);
            float v = yaw - s.SetupYawDamperGainS * yawRateRadS * q * q;
            return v < -1f ? -1f : v > 1f ? 1f : v;
        }

        /// <summary>S2-87e (R8): the S2-84 damper acts in Setup / Transit only wings level (|bank| &lt;= yaw_damper_bank_max_deg) with the
        /// heading error &lt;= yaw_damper_heading_max_deg, so it never fights a coordinated turn (0.5.2 F5).</summary>
        public static bool DamperActive(Settings s, HC74StrikePhase p, float headingErrDeg, float bankDeg) =>
            (p == HC74StrikePhase.Setup || p == HC74StrikePhase.Transit) && !float.IsNaN(bankDeg) && Math.Abs(bankDeg) <= s.YawDamperBankMaxDeg
            && Math.Abs(headingErrDeg) <= s.YawDamperHeadingMaxDeg;

        /// <summary>S2-87a (R8): flight-path floor at the PRESS only (setup_entry_fpa_min_deg; the guard itself allows -2).</summary>
        public static bool FlightPathOk(Settings s, float fpaDeg) => !(fpaDeg < s.SetupEntryFpaMinDeg);

        public static bool Overshot(Settings s, float range, float maxRange, float headingErrDeg) =>
            Math.Abs(headingErrDeg) > s.OvershootHeadingDeg || (maxRange > 0f && range < s.MinRangeFraction * maxRange);

        // ---- R8 (S2-87 / S2-88) -------------------------------------------------------------------------------------------

        /// <summary>Launch geometry of the class: free-fall = the release solution valid, range &lt;= throw + setup_lead_m and heading
        /// error inside heading_error_max_deg; other classes = InLaunchZone.</summary>
        public static bool InZone(Settings s, in Inputs i)
        {
            if (!i.FreeFall) return InLaunchZone(s, i.Range, i.MaxRange, i.HeadingErrDeg);
            return i.SolutionValid && i.Range <= i.ThrowM + s.Solution.SetupLeadM && Math.Abs(i.HeadingErrDeg) <= s.HeadingErrorMaxDeg;
        }

        /// <summary>Outer edge of the class zone (m): launch_range_fraction x maxRange, or throw + setup_lead_m for free-fall.</summary>
        public static float ZoneOuter(Settings s, in Inputs i) =>
            i.FreeFall ? Math.Max(0f, i.SolutionValid ? i.ThrowM : 0f) + s.Solution.SetupLeadM : s.LaunchRangeFraction * Math.Max(0f, i.MaxRange);

        /// <summary>Minimum range of the class (m): free-fall with a valid solution = throw - along tolerance (the release point),
        /// else min_range_fraction x maxRange.</summary>
        public static float MinRange(Settings s, in Inputs i) =>
            i.FreeFall && i.SolutionValid ? Math.Max(0f, i.ThrowM - s.Solution.AlongTrackToleranceM) : s.MinRangeFraction * Math.Max(0f, i.MaxRange);

        /// <summary>Setup overshoot: heading error beyond overshoot_heading_deg, range below the minimum, or (free-fall) the release
        /// point passed (along-track miss beyond the tolerance).</summary>
        public static bool OvershotR8(Settings s, in Inputs i)
        {
            if (Math.Abs(i.HeadingErrDeg) > s.OvershootHeadingDeg) return true;
            if (i.FreeFall && i.SolutionValid) return i.AlongMissM > s.Solution.AlongTrackToleranceM || i.Range < MinRange(s, i);
            return i.MaxRange > 0f && i.Range < MinRange(s, i);
        }

        /// <summary>S2-87d: Transit egress when the range is below the class minimum (never cross the target in Transit); the heading
        /// rule does not apply in Transit (re-attack turns).</summary>
        public static bool TransitOvershoot(Settings s, in Inputs i)
        {
            if (i.FreeFall && i.SolutionValid && Math.Abs(i.HeadingErrDeg) <= s.HeadingErrorMaxDeg && i.AlongMissM > s.Solution.AlongTrackToleranceM) return true;
            float min = MinRange(s, i);
            return (i.MaxRange > 0f || i.FreeFall) && i.Range < min;
        }

        /// <summary>S2-88 press window (RUNTIME-KEYS R8 design clarification 1): 0 &lt;= along-track miss &lt;= along_track_tolerance_m (the
        /// window opens when the predicted centroid reaches the target; the tolerance is the grace for a refused guard sample) and
        /// |cross-track miss| &lt;= cross_track_tolerance_m.</summary>
        public static bool SolutionOnTarget(Settings s, in Inputs i) =>
            i.SolutionValid && i.AlongMissM >= 0f && i.AlongMissM <= s.Solution.AlongTrackToleranceM && Math.Abs(i.CrossMissM) <= s.Solution.CrossTrackToleranceM;

        /// <summary>S2-87c level approach (hysteresis): on at range &lt;= outer + lead (captures max(current MSL, floor MSL)), off beyond
        /// outer + lead + hysteresis and in Egress / Done. Returns the active flag; the captured MSL is st.LevelMsl.</summary>
        public static bool LevelApproach(Settings s, ref State st, float range, float zoneOuter, float currentMsl, float floorMsl)
        {
            if (st.Phase == HC74StrikePhase.Egress || st.Phase == HC74StrikePhase.Done) { st.Level = false; return false; }
            float on = zoneOuter + s.LevelApproachLeadM, off = on + Math.Max(0f, s.LevelApproachHysteresisM);
            if (!st.Level && range <= on) { st.Level = true; st.LevelMsl = Math.Max(currentMsl, floorMsl); }
            else if (st.Level && range > off) st.Level = false;
            return st.Level;
        }

        /// <summary>S2-87e: start a pass (attack direction = flat aircraft -> target, frozen for the pass).</summary>
        public static void BeginRunIn(ref State st, Vector3 toTargetFlat)
        {
            Vector3 d = new Vector3(toTargetFlat.x, 0f, toTargetFlat.z);
            d = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
            st.AttackDirX = d.x; st.AttackDirZ = d.z; st.RunInSet = true; st.RunInCaptured = false;
        }

        /// <summary>Run-in point relative to the target (flat): -attackDir x (zone outer + run_in_final_m).</summary>
        public static Vector3 RunInOffset(Settings s, in State st, float zoneOuter) =>
            new Vector3(-st.AttackDirX, 0f, -st.AttackDirZ) * (zoneOuter + s.RunInFinalM);

        /// <summary>R8b (acceptance F2b): start a pass and capture at once when the aircraft is already on the attack line: heading
        /// error &lt;= run_in_capture_heading_deg with the range above the zone outer edge. It then flies straight in instead of turning
        /// back to a run-in point behind it (the C2 maxRange 9 km loop). Re-attacks start heading away after the egress (&gt;= 120 deg
        /// off the bearing), so they keep the run-in point and its straight final.</summary>
        public static void BeginRunIn(Settings s, ref State st, Vector3 toTargetFlat, float range, float headingErrDeg, float zoneOuter)
        {
            BeginRunIn(ref st, toTargetFlat);
            if (Math.Abs(headingErrDeg) <= s.RunInCaptureHeadingDeg && range > zoneOuter) st.RunInCaptured = true;
        }

        /// <summary>R8b (acceptance F2a): target latch for the whole pass. Keep the latched target while it is usable (alive, and its
        /// position still accurate in the HQ track: the native ChooseHQTarget eligibility) and the new HQ choice lies within
        /// run_in_capture_radius_m (flat) of it, so a nearest-flip between units of one group never re-seeds the run-in or the level
        /// approach. Otherwise (latched target destroyed or lost, no choice, or a choice farther than that hysteresis) the state takes
        /// the new choice and starts a new run-in. The hysteresis reuses the dc-1.12 key: a target shift inside the capture radius
        /// keeps the run-in point inside its own capture tolerance.</summary>
        public static bool KeepLatchedTarget(Settings s, bool latchedUsable, bool hasNewChoice, float latchedToNewFlatM) =>
            latchedUsable && hasNewChoice && latchedToNewFlatM <= s.RunInCaptureRadiusM;

        /// <summary>S2-87e capture (sticky for the pass): within run_in_capture_radius_m of P, or heading error &lt;=
        /// run_in_capture_heading_deg while range &gt;= zone outer + run_in_final_m (the straight final is still ahead).</summary>
        public static bool UpdateRunIn(Settings s, ref State st, float distToRunIn, float range, float headingErrDeg, float zoneOuter)
        {
            if (st.RunInCaptured) return true;
            if (distToRunIn <= s.RunInCaptureRadiusM || (Math.Abs(headingErrDeg) <= s.RunInCaptureHeadingDeg && range >= zoneOuter + s.RunInFinalM))
                st.RunInCaptured = true;
            return st.RunInCaptured;
        }

        /// <summary>S2-87d egress direction (flat unit): while a module is in the hold, the current track (the commit re-check needs
        /// the release attitude); then the target bearing rotated by egress_break_deg to the side the track already lies on, or the
        /// track itself when it is already at least that far off the bearing (e.g. after passing the target).</summary>
        public static Vector3 EgressDirection(Settings s, Vector3 track, Vector3 toTarget, bool moduleInHold)
        {
            Vector3 t = new Vector3(track.x, 0f, track.z); t = t.sqrMagnitude > 1e-6f ? t.normalized : Vector3.forward;
            Vector3 b = new Vector3(toTarget.x, 0f, toTarget.z);
            if (moduleInHold || b.sqrMagnitude < 1e-6f) return t;
            b.Normalize();
            float off = Vector3.Angle(t, b);
            if (off >= s.EgressBreakDeg) return t;
            float side = Vector3.Cross(b, t).y;                    // > 0: the track lies clockwise (right) of the bearing
            float ang = (side >= 0f ? 1f : -1f) * s.EgressBreakDeg * (float)Math.PI / 180f;
            float c = (float)Math.Cos(ang), sn = (float)Math.Sin(ang);
            return new Vector3(b.x * c + b.z * sn, 0f, -b.x * sn + b.z * c).normalized;   // rotate about +y (clockwise seen from above)
        }

        public struct Inputs
        {
            public bool HasTarget;
            /// <summary>Pallet rounds / modules left on the selected station (0 = sortie over).</summary>
            public int Ammo;
            public float Range, MaxRange, HeadingErrDeg;
            /// <summary>HC74ReleaseGuard.WouldAllow for the selected station now.</summary>
            public bool GuardAllows;
            /// <summary>A module of this aircraft is still on the rail / in flight (HC74RapidDragon.Busy when available).</summary>
            public bool Busy;
            /// <summary>Flight-path angle (deg, the guard's fpa = asin(vy / |v|)); S2-87a press floor.</summary>
            public float FpaDeg;
            /// <summary>S2-88: the selected pallet is a free-fall class (release solution instead of the zone).</summary>
            public bool FreeFall;
            /// <summary>S2-88 solution: valid, along-track miss (+ = beyond the target), cross-track miss, forward throw (m).</summary>
            public bool SolutionValid;
            public float AlongMissM, CrossMissM, ThrowM;
        }

        public struct State
        {
            public HC74StrikePhase Phase;
            public float PhaseStart;
            public int Passes, Presses;
            public bool PressedThisPass;
            /// <summary>S2-87e run-in: attack direction (flat unit x / z) frozen for the pass, set flag, captured flag.</summary>
            public float AttackDirX, AttackDirZ;
            public bool RunInSet, RunInCaptured;
            /// <summary>S2-87c level approach active and its captured MSL (m).</summary>
            public bool Level;
            public float LevelMsl;
        }

        /// <summary>One decision step. Returns true when the state should press the station NOW (one module per pass).</summary>
        public static bool Step(Settings s, ref State st, in Inputs i, float now, out string why)
        {
            why = null;
            if (!s.Enabled) { Set(ref st, HC74StrikePhase.Done, now); why = "ai.pallet_strike false"; return false; }
            if (i.Ammo <= 0 && !i.Busy) { Set(ref st, HC74StrikePhase.Done, now); why = "pallets expended"; return false; }
            switch (st.Phase)
            {
                case HC74StrikePhase.Transit:
                    if (!i.HasTarget) { Set(ref st, HC74StrikePhase.Done, now); why = "no target"; return false; }
                    if (i.Ammo <= 0) return false;                          // last module still flying
                    if (TransitOvershoot(s, i)) { BeginEgress(ref st, now); why = "overshoot (transit)"; return false; }   // S2-87d
                    if (InZone(s, i) && !OvershotR8(s, i)) { Set(ref st, HC74StrikePhase.Setup, now); why = "zone"; goto case HC74StrikePhase.Setup; }   // S2-87a
                    return false;
                case HC74StrikePhase.Setup:
                    if (!i.HasTarget) { Set(ref st, HC74StrikePhase.Done, now); why = "no target"; return false; }
                    if (OvershotR8(s, i)) { BeginEgress(ref st, now); why = "overshoot"; return false; }
                    if (now - st.PhaseStart > s.SetupTimeoutS) { BeginEgress(ref st, now); why = "window not reached"; return false; }
                    if (!InZone(s, i)) { Set(ref st, HC74StrikePhase.Transit, now); why = "zone left"; return false; }
                    if (st.PressedThisPass) return false;
                    if (i.Busy) { why = why ?? "wait: busy"; return false; }
                    if (!i.GuardAllows) { why = why ?? "wait: guard"; return false; }
                    if (!FlightPathOk(s, i.FpaDeg)) { why = why ?? "wait: fpa below the press floor"; return false; }
                    if (i.FreeFall && !SolutionOnTarget(s, i)) { why = why ?? "wait: solution"; return false; }   // S2-88
                    st.PressedThisPass = true;
                    st.Presses++;
                    BeginEgress(ref st, now);
                    why = "press";
                    return true;
                case HC74StrikePhase.Egress:
                    if (now - st.PhaseStart < s.EgressS || i.Busy) return false;
                    if (i.HasTarget && i.Range < s.EgressMinDistanceM) return false;   // S2-87d minimum egress distance
                    st.Passes++;
                    st.PressedThisPass = false;
                    Set(ref st, i.HasTarget && i.Ammo > 0 ? HC74StrikePhase.Transit : HC74StrikePhase.Done, now);
                    return false;
                default:
                    return false;
            }
        }

        static void BeginEgress(ref State st, float now)
        {
            Set(ref st, HC74StrikePhase.Egress, now);
            st.RunInSet = false; st.RunInCaptured = false; st.Level = false;   // S2-87e: the next pass starts a new run-in
        }

        static void Set(ref State st, HC74StrikePhase p, float now)
        {
            if (st.Phase == p) return;
            st.Phase = p;
            st.PhaseStart = now;
        }
    }
}
