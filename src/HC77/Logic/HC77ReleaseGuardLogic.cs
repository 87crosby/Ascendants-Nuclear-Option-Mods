// HC77ReleaseGuardLogic: owner-side release refusals and the predicted-CG warning (lane runtime-A1, R3). Pure (System only).
// Rules [V design.json dc-1.7 functional.runtime.release_guards]: front exit refused unless on_ground, ground speed <= 1.0 m/s and
// the front doors report open (sequencer complete); rear cargo refused on the ground above 15 m/s; pallet presses refused outside
// rapid_dragon.guard: IAS (EAS) [70, 95] m/s, >= 350 m AGL (S2-5 / S2-32), AoA <= 10 deg, |beta| <= 5 deg, <= 10000 m MSL,
// flight-path >= -2 deg and predicted last-release height >= 150 m AGL (S2-27; D1 falling-pallet model). S2-25 (2): predicted-CG
// WARNING (never a refusal) when CL_trim_full(CG after the release) < 1.69 x 2 m g / (rho S approachSpeed^2)
// (config release_cg_warning: 12-row table, approach 93 m/s, S_ref 633.6, rho 1.225).
// Stations are classified by the hardpoint transform name (names.front_exit_hardpoints / rear_exit_hardpoints) and pallets ONLY by
// the module-class mount_key_prefix (R3-rt-interfaces (b) code rules).
using System;
using System.Collections.Generic;

namespace HC77Runtime.Logic
{
    public enum HC77StationKind { Other, FrontExit, RearCargo, Pallet }

    public sealed class HC77PalletClass
    {
        public string Class, Prefix;
        public float MassKg, CdAPallet;
        public int Rounds;
    }

    public sealed class HC77GuardSettings
    {
        public float FrontExitGroundSpeedMax = 1f, RearCargoGroundSpeedMax = 15f, OnGroundRadarAltMax = 2f;
        public float IasMin = 70f, IasMax = 95f, HeightAglMin = 350f, AoaMax = 10f, BetaMax = 5f, AltitudeMslMax = 10000f;
        public float FlightPathMin = -2f, PredictedLastReleaseAglMin = 150f;
        public float ReleaseDelayAfterLip = 2.5f, ReleaseSpacing = 0.35f, CdACanopy = 60f, MinInflationDistance = 5.5f, InflationTime = 1f;
        public float RailExitSpeed = 8f;
        public string[] FrontExitHardpoints = Array.Empty<string>(), RearExitHardpoints = Array.Empty<string>();
        public List<HC77PalletClass> Pallets = new List<HC77PalletClass>();
        /// <summary>The rapid_dragon settings object these values came from (same instance the Rapid Dragon feature reads).</summary>
        public HC77RapidDragonSettings Rd = new HC77RapidDragonSettings();
        // S2-25 CG warning
        public bool CgWarningEnabled = true;
        public float ApproachSpeed = 93f, SRef = 633.6f, Rho = 1.225f, MacLeUnityZ = 2.5186f, Mac = 10.0742f;
        public float[][] ClTrimByCg = Array.Empty<float[]>();
        /// <summary>Gravity (m/s2) [I: the engine default gravity 9.81].</summary>
        public float G = 9.81f;

        public static HC77GuardSettings From(HC77RuntimeConfig config)
        {
            var s = new HC77GuardSettings();
            var raw = config?.Raw;
            if (raw == null) return s;
            s.FrontExitGroundSpeedMax = HC77Json.Float(raw, "guards.front_exit_ground_speed_max_mps", s.FrontExitGroundSpeedMax);
            s.RearCargoGroundSpeedMax = HC77Json.Float(raw, "guards.rear_cargo_ground_speed_max_mps", s.RearCargoGroundSpeedMax);
            s.OnGroundRadarAltMax = HC77Json.Float(raw, "door_keybind.on_ground_radarAlt_max_m", s.OnGroundRadarAltMax);
            // rapid_dragon.* through the one Settings object (R4-interfaces (c): HC77RapidDragonSettings.From holds the strings)
            var rd = HC77RapidDragonSettings.From(config);
            s.Rd = rd;
            s.IasMin = rd.IasMin; s.IasMax = rd.IasMax; s.HeightAglMin = rd.HeightAglMin; s.AoaMax = rd.AoaMax; s.BetaMax = rd.BetaMax;
            s.AltitudeMslMax = rd.AltitudeMslMax; s.FlightPathMin = rd.FlightPathMin; s.PredictedLastReleaseAglMin = rd.PredictedLastReleaseAglMin;
            s.ReleaseDelayAfterLip = rd.ReleaseDelayAfterLip; s.ReleaseSpacing = rd.ReleaseSpacing; s.CdACanopy = rd.CdACanopy;
            s.MinInflationDistance = rd.MinInflationDistance; s.InflationTime = rd.InflationTime; s.RailExitSpeed = rd.RailExitSpeed;
            s.FrontExitHardpoints = HC77Json.Strings(raw, "names.front_exit_hardpoints") ?? s.FrontExitHardpoints;
            s.RearExitHardpoints = HC77Json.Strings(raw, "names.rear_exit_hardpoints") ?? s.RearExitHardpoints;
            foreach (var c in rd.Classes)
                s.Pallets.Add(new HC77PalletClass { Class = c.Class, Prefix = c.Prefix, MassKg = c.MassKg, CdAPallet = c.CdAPallet, Rounds = c.Rounds });
            s.CgWarningEnabled = HC77Json.Bool(raw, "release_cg_warning.enabled", s.CgWarningEnabled);
            s.ApproachSpeed = HC77Json.Float(raw, "release_cg_warning.approachSpeed_mps", s.ApproachSpeed);
            s.SRef = HC77Json.Float(raw, "release_cg_warning.S_ref_m2", s.SRef);
            s.Rho = HC77Json.Float(raw, "release_cg_warning.rho_kg_m3", s.Rho);
            s.MacLeUnityZ = HC77Json.Float(raw, "release_cg_warning.mac_le_unity_z", s.MacLeUnityZ);
            s.Mac = HC77Json.Float(raw, "release_cg_warning.mac_m", s.Mac);
            if (HC77Json.At(raw, "release_cg_warning.CL_trim_full_by_cg_pct_mac") is List<object> tab)
            {
                var t = new List<float[]>();
                foreach (var row in tab)
                    if (row is List<object> p && p.Count == 2 && p[0] is double a && p[1] is double b) t.Add(new[] { (float)a, (float)b });
                s.ClTrimByCg = t.ToArray();
            }
            return s;
        }
    }

    /// <summary>Flight state at the press (owner side). IAS = EAS per door_keybind.definitions; AoA / beta from the root-local
    /// air velocity (D1); flight path from the ground-relative velocity.</summary>
    public struct HC77GuardInputs
    {
        public bool WeightOnWheels;
        public float RadarAlt, GroundSpeed, Ias, TrueAirspeed, AltitudeMsl, AoaDeg, BetaDeg, FlightPathDeg, AirDensity;
        public bool FrontDoorsOpen;
        /// <summary>S2-33 rear landing latch holds the ramp closed (HC77DoorController.LandingLatched): rear-cargo and pallet releases
        /// are refused, else MountedCargo.RailLaunch retries SpringOpenBayDoors every 100 ms (MountedCargo.cs:311-321) and the item
        /// leaves uncommanded when the latch clears (R3-rt review MAJOR).</summary>
        public bool RearLatched;
        /// <summary>Seconds from the press until the pallet CG reaches the lip (door wait + rail travel), from the feature.</summary>
        public float SecondsToLip;

        public bool OnGround(HC77GuardSettings s) => WeightOnWheels || RadarAlt <= s.OnGroundRadarAltMax;
    }

    public struct HC77GuardVerdict
    {
        public bool Allow;
        public string Reason;
        public static HC77GuardVerdict Ok => new HC77GuardVerdict { Allow = true };
        public static HC77GuardVerdict No(string why) => new HC77GuardVerdict { Allow = false, Reason = why };
    }

    public static class HC77ReleaseGuardLogic
    {
        const double Deg = 180.0 / Math.PI;

        /// <summary>Toast of the S2-33 refusal (rear cargo and pallets).</summary>
        public const string LatchedReason = "Rear doors latched for landing (S2-33): climb above 40 m or stop to release";

        public static HC77PalletClass PalletFor(HC77GuardSettings s, string mountKey)
        {
            if (string.IsNullOrEmpty(mountKey)) return null;
            foreach (var p in s.Pallets) if (!string.IsNullOrEmpty(p.Prefix) && mountKey.StartsWith(p.Prefix, StringComparison.Ordinal)) return p;
            return null;
        }

        public static HC77StationKind Classify(HC77GuardSettings s, string hardpointName, string mountKey)
        {
            if (PalletFor(s, mountKey) != null) return HC77StationKind.Pallet;
            if (hardpointName != null)
            {
                if (Array.IndexOf(s.FrontExitHardpoints, hardpointName) >= 0) return HC77StationKind.FrontExit;
                if (Array.IndexOf(s.RearExitHardpoints, hardpointName) >= 0) return HC77StationKind.RearCargo;
            }
            return HC77StationKind.Other;
        }

        public static HC77GuardVerdict Check(HC77GuardSettings s, HC77StationKind kind, HC77PalletClass pallet, in HC77GuardInputs i)
        {
            switch (kind)
            {
                case HC77StationKind.FrontExit:
                    if (!i.OnGround(s)) return HC77GuardVerdict.No("Nose exit: ground only");
                    if (i.GroundSpeed > s.FrontExitGroundSpeedMax) return HC77GuardVerdict.No($"Nose exit: stop first (> {s.FrontExitGroundSpeedMax:0.0} m/s)");
                    if (!i.FrontDoorsOpen) return HC77GuardVerdict.No("Nose exit: front doors not open ([)");
                    return HC77GuardVerdict.Ok;
                case HC77StationKind.RearCargo:
                    if (i.RearLatched) return HC77GuardVerdict.No(LatchedReason);
                    if (i.OnGround(s) && i.GroundSpeed > s.RearCargoGroundSpeedMax)
                        return HC77GuardVerdict.No($"Rear cargo: too fast on the ground (> {s.RearCargoGroundSpeedMax:0} m/s)");
                    return HC77GuardVerdict.Ok;
                case HC77StationKind.Pallet:
                    return CheckPallet(s, pallet, i);
                default:
                    return HC77GuardVerdict.Ok;
            }
        }

        public static HC77GuardVerdict CheckPallet(HC77GuardSettings s, HC77PalletClass pallet, in HC77GuardInputs i)
        {
            if (i.RearLatched) return HC77GuardVerdict.No(LatchedReason);
            if (i.Ias < s.IasMin) return HC77GuardVerdict.No($"Pallet: too slow (IAS {i.Ias:0} < {s.IasMin:0} m/s)");
            if (i.Ias > s.IasMax) return HC77GuardVerdict.No($"Pallet: too fast (IAS {i.Ias:0} > {s.IasMax:0} m/s)");
            if (i.RadarAlt < s.HeightAglMin) return HC77GuardVerdict.No($"Pallet: too low ({i.RadarAlt:0} < {s.HeightAglMin:0} m AGL)");
            if (i.AoaDeg > s.AoaMax) return HC77GuardVerdict.No($"Pallet: AoA {i.AoaDeg:0.0} > {s.AoaMax:0} deg");
            if (Math.Abs(i.BetaDeg) > s.BetaMax) return HC77GuardVerdict.No($"Pallet: sideslip {i.BetaDeg:0.0} > {s.BetaMax:0} deg");
            if (i.AltitudeMsl > s.AltitudeMslMax) return HC77GuardVerdict.No($"Pallet: above {s.AltitudeMslMax:0} m MSL");
            if (i.FlightPathDeg < s.FlightPathMin) return HC77GuardVerdict.No($"Pallet: descending ({i.FlightPathDeg:0.0} < {s.FlightPathMin:0} deg)");
            if (pallet != null)
            {
                float h = PredictLastReleaseAgl(s, pallet, i);
                if (h < s.PredictedLastReleaseAglMin) return HC77GuardVerdict.No($"Pallet: last release at {h:0} m AGL < {s.PredictedLastReleaseAglMin:0} m");
            }
            return HC77GuardVerdict.Ok;
        }

        /// <summary>Seconds from the lip to the pallet's last round (release delay + spacing x (rounds - 1)).</summary>
        public static float LastReleaseAfterLip(HC77GuardSettings s, HC77PalletClass p) =>
            s.ReleaseDelayAfterLip + s.ReleaseSpacing * Math.Max(0, p.Rounds - 1);

        /// <summary>
        /// Predicted height above the ground of the pallet at its last release (flat terrain at the current radarAlt) [I model of D1]:
        /// to the lip the pallet rides the aircraft (vz = V sin(fpa)); past the lip a point mass with gravity and drag
        /// 0.5 rho |v| v (CdA_pallet + CdA_canopy f) / m in the air mass, starting with the aircraft velocity minus the rail exit
        /// speed; the canopy stays packed (f = 0) until the pallet is min_inflation_distance behind the lip, then f rises linearly
        /// over inflation_time. Euler integration at 0.01 s.
        /// </summary>
        public static float PredictLastReleaseAgl(HC77GuardSettings s, HC77PalletClass p, in HC77GuardInputs i)
        {
            double v = i.TrueAirspeed > 0 ? i.TrueAirspeed : i.Ias;
            double fpa = i.FlightPathDeg / Deg;
            double vzAc = v * Math.Sin(fpa), vxAc = v * Math.Cos(fpa);
            double h = i.RadarAlt + vzAc * Math.Max(0f, i.SecondsToLip);
            double rho = i.AirDensity > 0 ? i.AirDensity : s.Rho;
            double m = Math.Max(1.0, p.MassKg);
            double vx = vxAc - s.RailExitSpeed, vz = vzAc, behind = 0, tInfl = -1;
            double tEnd = LastReleaseAfterLip(s, p), dt = 0.01;
            for (double t = 0; t < tEnd - 1e-9; t += dt)
            {
                double f = 0;
                if (tInfl < 0 && behind >= s.MinInflationDistance) tInfl = t;
                if (tInfl >= 0) f = s.InflationTime > 0 ? Math.Min(1.0, (t - tInfl) / s.InflationTime) : 1.0;
                double sp = Math.Sqrt(vx * vx + vz * vz);
                double k = 0.5 * rho * sp * (p.CdAPallet + s.CdACanopy * f) / m;
                vx += -k * vx * dt;
                vz += (-k * vz - s.G) * dt;
                h += vz * dt;
                behind += (vxAc - vx) * dt;
            }
            return (float)h;
        }

        // ---- S2-25 (2) predicted-CG warning ----------------------------------------------------------------------------------

        /// <summary>% MAC of a root-local CG z (Unity z = S_AC - s): (mac_le_unity_z - z) / mac x 100.</summary>
        public static float CgPctMac(HC77GuardSettings s, float cgUnityZ) => (s.MacLeUnityZ - cgUnityZ) / s.Mac * 100f;

        /// <summary>CL_trim (full high lift) at a CG (% MAC): linear in the table, clamped at its ends.</summary>
        public static float ClTrim(HC77GuardSettings s, float cgPct)
        {
            var t = s.ClTrimByCg;
            if (t.Length == 0) return float.NaN;
            if (cgPct <= t[0][0]) return t[0][1];
            for (int k = 1; k < t.Length; k++)
                if (cgPct <= t[k][0]) return t[k - 1][1] + (t[k][1] - t[k - 1][1]) * (cgPct - t[k - 1][0]) / (t[k][0] - t[k - 1][0]);
            return t[t.Length - 1][1];
        }

        /// <summary>CL needed so that 1.3 Vs_trim = approachSpeed at mass m: 1.69 x 2 m g / (rho S V^2).</summary>
        public static float ClRequired(HC77GuardSettings s, float massKg) =>
            (float)(1.69 * 2.0 * massKg * s.G / (s.Rho * s.SRef * s.ApproachSpeed * s.ApproachSpeed));

        /// <summary>True = warn (toast only, never a refusal).</summary>
        public static bool CgWarning(HC77GuardSettings s, float massAfterKg, float cgUnityZAfter, out string message)
        {
            message = null;
            if (!s.CgWarningEnabled || s.ClTrimByCg.Length == 0 || massAfterKg <= 0) return false;
            float pct = CgPctMac(s, cgUnityZAfter);
            float have = ClTrim(s, pct), need = ClRequired(s, massAfterKg);
            if (!(have < need)) return false;
            message = $"CG warning: after this release CG {pct:0.0} % MAC needs CL {need:0.00} > {have:0.00} (1.3 Vs above {s.ApproachSpeed:0} m/s)";
            return true;
        }

        /// <summary>Mass and mass-weighted z over DISTINCT bodies: parts sharing one Rigidbody (simple physics, AeroPart.cs:532-536)
        /// count once (R3-rt review minor: the old sum counted the shared body ~77x). ids = body identity, masses / zs per part.</summary>
        public static bool MassAndCgDistinct(IList<int> ids, IList<float> masses, IList<float> zs, out float mass, out float cgZ)
        {
            mass = 0f; cgZ = 0f;
            var seen = new HashSet<int>();
            double m = 0, mz = 0;
            for (int k = 0; k < ids.Count; k++)
            {
                if (!seen.Add(ids[k]) || !(masses[k] > 0f)) continue;
                m += masses[k]; mz += masses[k] * zs[k];
            }
            if (m <= 0) return false;
            mass = (float)m; cgZ = (float)(mz / m);
            return true;
        }

        /// <summary>CG after removing an item: (M c - m_i c_i) / (M - m_i) on root-local z.</summary>
        public static float CgAfterRelease(float massKg, float cgZ, float itemKg, float itemZ) =>
            massKg - itemKg > 1f ? (massKg * cgZ - itemKg * itemZ) / (massKg - itemKg) : cgZ;
    }
}
