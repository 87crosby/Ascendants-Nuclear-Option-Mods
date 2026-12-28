// HC77RapidDragonLogic (lane runtime-B1, R4): the Rapid Dragon module state machine, the falling-pallet model and the press-time
// arithmetic, pure (System + UnityEngine.Vector3 / Mathf only; R3-rt-interfaces (c) purity rules). The feature side
// (HC77RapidDragon.cs) gathers the inputs (doors, latch, lip distance, terrain hit) and applies the outputs (rail move, flight,
// canopy, Spawner.SpawnMissile per round).
// Sequence [V design.json functional.rapid_dragon.sequence 1-7, DESIGN.md section 4]:
//   press -> all rounds of the next pallet fired natively in the press frame (S2-2) -> WaitDoors (hatch open + ramp at the air pose)
//   -> Rail (module moves aft at rail_exit_speed_mps from its row station to the lip station) -> Flight (point mass, drag
//   0.5 rho v^2 (CdA_pallet + CdA_canopy f), canopy packed until min_inflation_distance_m behind the lip, then inflation over
//   inflation_time_s; round k released at release_delay_after_lip_s + k release_spacing_s) -> Empty (all rounds out, the pallet and
//   canopy keep falling, removed on terrain contact or after empty_timeout_s) -> Done.
//   Terrain hit before the last release: remaining rounds lost (rounds_lost_on_terrain_impact).
// Aborts before the lip (DECISIONS S2-60): doors not ready within doors_wait_max_s, the S2-33 landing latch engaged while the module
//   is in the hold, a guard refusal at the rail start (the commit point, the envelope re-checked after Fire), the owner lost, the
//   feature stopping: the module is aborted and its rounds are RESTORED (RestoreFrom / RestoreCount; the feature calls the native
//   MountedMissile.Rearm, MountedMissile.cs:235-257, and re-indexes the station, see StationOrderAfterRestore) - never an
//   uncommanded release when the latch clears. A round counts as expended only once its pallet is past the lip (Flight / Empty).
// HC77RapidDragonSettings.From(cfg) is the ONLY place holding the rapid_dragon.* config strings (R4-interfaces (c)); the release guard
// reads its rapid_dragon values through the same object.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HC77Runtime.Logic
{
    /// <summary>One rapid_dragon.module_classes row.</summary>
    public sealed class HC77RdModuleClass
    {
        public string Class, Store, Prefix;
        public float CdAPallet, MassKg, TareKg;
        public int Rounds;
        /// <summary>box_LWH_m: length (along the rail), width, height (m).</summary>
        public float L, W, H;
        /// <summary>cell_offsets_unity_m (mount frame, m), one per round.</summary>
        public Vector3[] Cells = Array.Empty<Vector3>();

        /// <summary>Mass of the falling module after <paramref name="released"/> rounds (tare + remaining rounds) (kg).</summary>
        public float MassAfter(int released)
        {
            if (Rounds <= 0) return Math.Max(1f, MassKg);
            float perRound = Math.Max(0f, MassKg - TareKg) / Rounds;
            return Math.Max(1f, TareKg + perRound * Math.Max(0, Rounds - Math.Max(0, released)));
        }
    }

    public sealed class HC77RapidDragonSettings
    {
        // ---- dc-1.7 keys [V RT/Config/HC77.runtime.json rapid_dragon] ----
        public string PressRule = "pallet_all_rounds_at_press", LipDefinition = "tip";
        public float RailExitSpeed = 8f, RiserLength = 12f, InflationTime = 1f, CdACanopy = 60f, CanopyDiameter = 8f, BagDiameter = 0.8f;
        public float MinInflationDistance = 5.5f, ReleaseDelayAfterLip = 2.5f, ReleaseSpacing = 0.35f, ClearanceMargin = 0.5f;
        public bool RoundsLostOnTerrainImpact = true;
        public float IasMin = 70f, IasMax = 95f, HeightAglMin = 350f, AoaMax = 10f, BetaMax = 5f, AltitudeMslMax = 10000f;
        public float FlightPathMin = -2f, PredictedLastReleaseAglMin = 150f;
        public readonly List<HC77RdModuleClass> Classes = new List<HC77RdModuleClass>();
        /// <summary>frame.S_AC: Unity z = S_AC - s (m).</summary>
        public float SAc = 33.0042f;

        // ---- dc-1.8 additions (R3-rt item 7; names proposed in R4-interfaces (c), D8's spelling wins) ----
        /// <summary>rapid_dragon.lip_station_s: pallet CG station at the ramp lip [V DESIGN.md:230 "lip station s 63.88"].</summary>
        public float LipStation = 63.88f;
        /// <summary>rapid_dragon.extraction_ready_s_per_fps rows {fps, seconds}, ascending fps; empty = worst constant.</summary>
        public float[][] ExtractionReadyPerFps = Array.Empty<float[]>();
        /// <summary>Worst doors-ready time [V design.json functional.runtime.rapid_dragon_interface extraction_ready_s_per_fps["30"]].</summary>
        public float ExtractionReadyWorst = 2.6167f;
        /// <summary>rapid_dragon.mount_rows: mount key -> pallet CG stations, aft first (m).</summary>
        public readonly Dictionary<string, float[]> MountRows = new Dictionary<string, float[]>(StringComparer.Ordinal);

        // ---- values that are prose only in dc-1.7 (proposed keys; literal fallback + WarnOnce on the feature side + T1 case) ----
        /// <summary>rapid_dragon.round_eject_speed_mps [V design.json functional.rapid_dragon.round_spawn.velocity "+ 2.0 m/s along
        /// the pallet down axis"].</summary>
        public float RoundEjectSpeed = 2f;
        /// <summary>rapid_dragon.empty_timeout_s [V design.json functional.rapid_dragon.sequence step 7 "after 30 s"].</summary>
        public float EmptyTimeout = 30f;
        /// <summary>rapid_dragon.attitude_tau_packed_s / _canopy_s [V design.json functional.rapid_dragon.pallet_model.attitude
        /// "tau 1.0 s packed, 0.3 s with the canopy"].</summary>
        public float AttitudeTauPacked = 1f, AttitudeTauCanopy = 0.3f;
        /// <summary>rapid_dragon.doors_wait_max_s: module abort when the doors never get ready [I R4 runtime-B1: 20 s; 30 fps worst
        /// air pose 2.65 s, functional.rapid_dragon.closed_ramp_protection.per_fps].</summary>
        public float DoorsWaitMax = 20f;
        /// <summary>Gravity (m/s2) [I engine default].</summary>
        public float G = 9.81f;

        /// <summary>Config paths that were absent (the dc-1.7 / literal fallback is in use): the feature WarnOnce's each.</summary>
        public readonly List<string> Fallbacks = new List<string>();

        public static HC77RapidDragonSettings From(HC77RuntimeConfig config)
        {
            var s = new HC77RapidDragonSettings();
            var raw = config?.Raw;
            if (raw == null) { s.Fallbacks.Add("(no config)"); return s; }
            s.PressRule = HC77Json.Str(raw, "rapid_dragon.press_rule") ?? s.PressRule;
            s.LipDefinition = HC77Json.Str(raw, "rapid_dragon.lip_definition") ?? s.LipDefinition;
            s.RailExitSpeed = HC77Json.Float(raw, "rapid_dragon.rail_exit_speed_mps", s.RailExitSpeed);
            s.RiserLength = HC77Json.Float(raw, "rapid_dragon.riser_length_m", s.RiserLength);
            s.InflationTime = HC77Json.Float(raw, "rapid_dragon.inflation_time_s", s.InflationTime);
            s.CdACanopy = HC77Json.Float(raw, "rapid_dragon.CdA_canopy_m2", s.CdACanopy);
            s.CanopyDiameter = HC77Json.Float(raw, "rapid_dragon.canopy_diameter_m", s.CanopyDiameter);
            s.BagDiameter = HC77Json.Float(raw, "rapid_dragon.packed_bag_diameter_m", s.BagDiameter);
            s.MinInflationDistance = HC77Json.Float(raw, "rapid_dragon.min_inflation_distance_m", s.MinInflationDistance);
            s.ReleaseDelayAfterLip = HC77Json.Float(raw, "rapid_dragon.release_delay_after_lip_s", s.ReleaseDelayAfterLip);
            s.ReleaseSpacing = HC77Json.Float(raw, "rapid_dragon.release_spacing_s", s.ReleaseSpacing);
            s.ClearanceMargin = HC77Json.Float(raw, "rapid_dragon.clearance_margin_m", s.ClearanceMargin);
            s.RoundsLostOnTerrainImpact = HC77Json.Bool(raw, "rapid_dragon.rounds_lost_on_terrain_impact", s.RoundsLostOnTerrainImpact);
            s.IasMin = HC77Json.Float(raw, "rapid_dragon.guard.ias_min_mps", s.IasMin);
            s.IasMax = HC77Json.Float(raw, "rapid_dragon.guard.ias_max_mps", s.IasMax);
            s.HeightAglMin = HC77Json.Float(raw, "rapid_dragon.guard.height_agl_min_m", s.HeightAglMin);
            s.AoaMax = HC77Json.Float(raw, "rapid_dragon.guard.aoa_max_deg", s.AoaMax);
            s.BetaMax = HC77Json.Float(raw, "rapid_dragon.guard.beta_max_deg", s.BetaMax);
            s.AltitudeMslMax = HC77Json.Float(raw, "rapid_dragon.guard.altitude_msl_max_m", s.AltitudeMslMax);
            s.FlightPathMin = HC77Json.Float(raw, "rapid_dragon.guard.flight_path_min_deg", s.FlightPathMin);
            s.PredictedLastReleaseAglMin = HC77Json.Float(raw, "rapid_dragon.guard.predicted_last_release_agl_min_m", s.PredictedLastReleaseAglMin);
            s.SAc = HC77Json.Float(raw, "frame.S_AC", s.SAc);
            if (HC77Json.At(raw, "rapid_dragon.module_classes") is List<object> rows)
            {
                foreach (var r in rows)
                {
                    if (!(r is Dictionary<string, object> d)) continue;
                    var c = new HC77RdModuleClass
                    {
                        Class = HC77Json.Str(d, "class"),
                        Store = HC77Json.Str(d, "store"),
                        Prefix = HC77Json.Str(d, "mount_key_prefix"),
                        CdAPallet = HC77Json.Float(d, "CdA_pallet_m2", 0f),
                        MassKg = HC77Json.Float(d, "mass_kg", 0f),
                        TareKg = HC77Json.Float(d, "tare_kg", 0f),
                        Rounds = (int)HC77Json.Float(d, "rounds", 0f),
                    };
                    if (HC77Json.At(d, "box_LWH_m") is List<object> box && box.Count == 3)
                    { c.L = Num(box[0]); c.W = Num(box[1]); c.H = Num(box[2]); }
                    if (HC77Json.At(d, "cell_offsets_unity_m") is List<object> cells)
                    {
                        var v = new List<Vector3>();
                        foreach (var cell in cells)
                            if (cell is List<object> p && p.Count == 3) v.Add(new Vector3(Num(p[0]), Num(p[1]), Num(p[2])));
                        c.Cells = v.ToArray();
                    }
                    s.Classes.Add(c);
                }
            }
            // dc-1.8 additions
            s.LipStation = HC77Json.Float(raw, "rapid_dragon.lip_station_s", s.LipStation);
            if (HC77Json.At(raw, "rapid_dragon.extraction_ready_s_per_fps") is Dictionary<string, object> tab)
            {
                var t = new List<float[]>();
                foreach (var kv in tab)
                    if (float.TryParse(kv.Key, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float fps) && kv.Value is double sec)
                        t.Add(new[] { fps, (float)sec });
                t.Sort((a, b) => a[0].CompareTo(b[0]));
                s.ExtractionReadyPerFps = t.ToArray();
            }
            if (HC77Json.At(raw, "rapid_dragon.mount_rows") is Dictionary<string, object> mr)
            {
                foreach (var kv in mr)
                    if (kv.Value is List<object> l)
                    {
                        var a = new float[l.Count];
                        for (int k = 0; k < l.Count; k++) a[k] = Num(l[k]);
                        s.MountRows[kv.Key] = a;
                    }
            }
            s.RoundEjectSpeed = HC77Json.Float(raw, "rapid_dragon.round_eject_speed_mps", s.RoundEjectSpeed);
            s.EmptyTimeout = HC77Json.Float(raw, "rapid_dragon.empty_timeout_s", s.EmptyTimeout);
            s.AttitudeTauPacked = HC77Json.Float(raw, "rapid_dragon.attitude_tau_packed_s", s.AttitudeTauPacked);
            s.AttitudeTauCanopy = HC77Json.Float(raw, "rapid_dragon.attitude_tau_canopy_s", s.AttitudeTauCanopy);
            foreach (var path in Expected) if (HC77Json.At(raw, path) == null) s.Fallbacks.Add(path);
            return s;
        }

        /// <summary>Paths whose absence means a literal fallback is in use (WarnOnce on the feature side). dc-1.7 keys, the dc-1.8
        /// additions (lip_station_s, extraction_ready_s_per_fps, mount_rows) and the four prose-only values proposed as keys.</summary>
        public static readonly string[] Expected = {
            "rapid_dragon.rail_exit_speed_mps", "rapid_dragon.riser_length_m", "rapid_dragon.inflation_time_s", "rapid_dragon.CdA_canopy_m2",
            "rapid_dragon.canopy_diameter_m", "rapid_dragon.packed_bag_diameter_m", "rapid_dragon.min_inflation_distance_m",
            "rapid_dragon.release_delay_after_lip_s", "rapid_dragon.release_spacing_s", "rapid_dragon.clearance_margin_m",
            "rapid_dragon.guard", "rapid_dragon.module_classes", "frame.S_AC",
            "rapid_dragon.lip_station_s", "rapid_dragon.extraction_ready_s_per_fps", "rapid_dragon.mount_rows",
            "rapid_dragon.round_eject_speed_mps", "rapid_dragon.empty_timeout_s", "rapid_dragon.attitude_tau_packed_s", "rapid_dragon.attitude_tau_canopy_s" };

        static float Num(object o) => o is double d ? (float)d : float.NaN;

        /// <summary>The module class of a mount key (by mount_key_prefix only, R3-rt-interfaces (b)), or null.</summary>
        public HC77RdModuleClass ClassFor(string mountKey)
        {
            if (string.IsNullOrEmpty(mountKey)) return null;
            foreach (var c in Classes) if (!string.IsNullOrEmpty(c.Prefix) && mountKey.StartsWith(c.Prefix, StringComparison.Ordinal)) return c;
            return null;
        }

        /// <summary>Doors-ready time (s) at a frame rate: the table row at or below the fps; below the first row the first row;
        /// no table or fps unknown (&lt;= 0) the worst constant.</summary>
        public float ExtractionReady(float fps)
        {
            var t = ExtractionReadyPerFps;
            if (t.Length == 0 || !(fps > 0f)) return ExtractionReadyWorst;
            float v = t[0][1];
            for (int k = 0; k < t.Length; k++) { if (t[k][0] <= fps + 1e-3f) v = t[k][1]; else break; }
            return v;
        }

        /// <summary>Configured CG station of a pallet row (aft-first ordinal) of a mount, or NaN.</summary>
        public float RowStation(string mountKey, int ordinal)
        {
            if (mountKey == null || !MountRows.TryGetValue(mountKey, out var rows) || ordinal < 0 || ordinal >= rows.Length) return float.NaN;
            return rows[ordinal];
        }
    }

    public enum HC77RdState { WaitDoors, Rail, Flight, Empty, Done }

    public enum HC77RdEnd { None, Removed, TerrainLost, DoorsTimeout, Latched, OwnerGone, GuardRefused, Stopped }

    /// <summary>Per-module state (one pallet). Created at the press, stepped by <see cref="HC77RapidDragonLogic.Step"/>.</summary>
    public sealed class HC77RdModule
    {
        public HC77RdState State = HC77RdState.WaitDoors;
        public HC77RdEnd End = HC77RdEnd.None;
        public int Rounds, Released, Lost;
        /// <summary>Rounds handed back to the station by a pre-lip abort (S2-60).</summary>
        public int Restored;
        /// <summary>Rail distance from the row station to the lip (m) and the distance moved so far.</summary>
        public float RailDistance, RailTravelled;
        public float WaitTime, FlightTime, EmptyTime;
        /// <summary>Flight time at which the inflation started (-1 = canopy still packed).</summary>
        public float InflationStart = -1f;
        public float Inflation;
        public bool InHold => State == HC77RdState.WaitDoors || State == HC77RdState.Rail;
        public bool PastLip => State == HC77RdState.Flight || State == HC77RdState.Empty;
    }

    public struct HC77RdStepInputs
    {
        public float Dt;
        /// <summary>Hatch open and the ramp at the air extraction pose (or the fps doors-ready time elapsed without a door feature).</summary>
        public bool DoorsReady;
        /// <summary>S2-33 rear landing latch (HC77DoorController.LandingLatched).</summary>
        public bool Latched;
        public bool OwnerAlive;
        /// <summary>Straight-line distance lip centre -> riser attachment (m); flight only.</summary>
        public float BehindLip;
        /// <summary>Terrain / statics hit by the falling pallet this frame; flight only.</summary>
        public bool TerrainHit;
        /// <summary>S2-60: the release guard refuses this pallet now; read only at the rail start (WaitDoors with DoorsReady).</summary>
        public bool GuardRefused;
    }

    public struct HC77RdStepOutput
    {
        public bool RailStarted, Handover, InflationStarted, Removed;
        /// <summary>Rail displacement to apply this step (m, aft).</summary>
        public float RailMove;
        /// <summary>Release rounds [ReleaseFrom, ReleaseFrom + ReleaseCount) in registration order this step.</summary>
        public int ReleaseFrom, ReleaseCount;
        /// <summary>Rounds lost this step (terrain past the lip): hide them, never spawn.</summary>
        public int LostFrom, LostCount;
        /// <summary>S2-60: rounds restored this step by a pre-lip abort (doors timeout, latch, guard refusal, owner gone, stop): put
        /// them back on their mount through the native MountedMissile.Rearm, never spawn.</summary>
        public int RestoreFrom, RestoreCount;
    }

    public static class HC77RapidDragonLogic
    {
        /// <summary>Rail distance row station -> lip station (m, &gt;= 0).</summary>
        public static float RailDistance(HC77RapidDragonSettings s, float rowStation) =>
            float.IsNaN(rowStation) ? 0f : Math.Max(0f, s.LipStation - rowStation);

        /// <summary>Station s of a root-local Unity z (Unity z = S_AC - s).</summary>
        public static float StationOfUnityZ(HC77RapidDragonSettings s, float unityZ) => s.SAc - unityZ;

        /// <summary>FP-01 (R6): the frame dispatch. Only a module past the lip (Flight / Empty) is flown by the falling-pallet model
        /// (gravity, drag, terrain linecast, lip distance). In the hold (WaitDoors / Rail) the module rides the aircraft root and moves
        /// only by the rail step; flying it there integrated from a position that is only set at the handover (0.5.0: the map
        /// origin, runs 11 / 16). Done is not flown either.</summary>
        public static bool SamplesFlight(HC77RdModule m) => m != null && m.PastLip;

        /// <summary>Release time after the lip of round k (0-based).</summary>
        public static float ReleaseTime(HC77RapidDragonSettings s, int k) => s.ReleaseDelayAfterLip + s.ReleaseSpacing * Math.Max(0, k);

        /// <summary>Rounds due after <paramref name="flightTime"/> s past the lip (0..rounds).</summary>
        public static int RoundsDue(HC77RapidDragonSettings s, int rounds, float flightTime)
        {
            if (rounds <= 0 || flightTime + 1e-5f < s.ReleaseDelayAfterLip) return 0;
            if (s.ReleaseSpacing <= 0f) return rounds;
            int n = 1 + (int)Math.Floor((flightTime - s.ReleaseDelayAfterLip + 1e-5f) / s.ReleaseSpacing);
            return Math.Min(rounds, Math.Max(0, n));
        }

        /// <summary>Press to last round (s): doors-ready wait + rail travel + release delay + spacing x (rounds - 1).</summary>
        public static float SecondsPressToLastRound(HC77RapidDragonSettings s, int rounds, float rowStation, float doorsWait) =>
            Math.Max(0f, doorsWait) + RailDistance(s, rowStation) / Math.Max(0.1f, s.RailExitSpeed) + ReleaseTime(s, Math.Max(0, rounds - 1));

        /// <summary>Press to lip (s): doors-ready wait + rail travel (the guard's SecondsToLip).</summary>
        public static float SecondsPressToLip(HC77RapidDragonSettings s, float rowStation, float doorsWait) =>
            Math.Max(0f, doorsWait) + RailDistance(s, rowStation) / Math.Max(0.1f, s.RailExitSpeed);

        /// <summary>Advance one module. Order inside a step: owner / latch / doors checks, rail, flight (terrain before releases).</summary>
        public static HC77RdStepOutput Step(HC77RapidDragonSettings s, HC77RdModule m, in HC77RdStepInputs i)
        {
            var o = new HC77RdStepOutput();
            if (m.State == HC77RdState.Done) return o;
            float dt = Math.Max(0f, i.Dt);
            if (m.InHold)
            {
                if (!i.OwnerAlive) { Abort(m, HC77RdEnd.OwnerGone, ref o); return o; }
                if (i.Latched) { Abort(m, HC77RdEnd.Latched, ref o); return o; }
            }
            switch (m.State)
            {
                case HC77RdState.WaitDoors:
                    m.WaitTime += dt;
                    if (i.DoorsReady && i.GuardRefused) { Abort(m, HC77RdEnd.GuardRefused, ref o); return o; }   // S2-60 commit-point check
                    if (i.DoorsReady) { m.State = HC77RdState.Rail; o.RailStarted = true; goto case HC77RdState.Rail; }
                    if (m.WaitTime >= s.DoorsWaitMax) Abort(m, HC77RdEnd.DoorsTimeout, ref o);
                    return o;
                case HC77RdState.Rail:
                {
                    if (!i.DoorsReady && !o.RailStarted) return o;                 // doors left the extraction state: hold on the rail
                    float step = s.RailExitSpeed * (o.RailStarted ? 0f : dt);       // the first ready frame starts the move next step
                    float left = m.RailDistance - m.RailTravelled;
                    if (step >= left)
                    {
                        o.RailMove = Math.Max(0f, left);
                        m.RailTravelled = m.RailDistance;
                        m.State = HC77RdState.Flight;
                        m.FlightTime = s.RailExitSpeed > 0f ? (step - left) / s.RailExitSpeed : 0f;
                        o.Handover = true;
                        return o;
                    }
                    o.RailMove = step;
                    m.RailTravelled += step;
                    return o;
                }
                case HC77RdState.Flight:
                {
                    m.FlightTime += dt;
                    if (m.InflationStart < 0f && i.BehindLip >= s.MinInflationDistance) { m.InflationStart = m.FlightTime; o.InflationStarted = true; }
                    m.Inflation = InflationFraction(s, m.InflationStart, m.FlightTime);
                    if (i.TerrainHit)
                    {
                        if (s.RoundsLostOnTerrainImpact && m.Released < m.Rounds) { o.LostFrom = m.Released; o.LostCount = m.Rounds - m.Released; m.Lost += o.LostCount; }
                        m.State = HC77RdState.Done; m.End = HC77RdEnd.TerrainLost; o.Removed = true;
                        return o;
                    }
                    int due = RoundsDue(s, m.Rounds, m.FlightTime);
                    if (due > m.Released) { o.ReleaseFrom = m.Released; o.ReleaseCount = due - m.Released; m.Released = due; }
                    if (m.Released >= m.Rounds) { m.State = HC77RdState.Empty; m.EmptyTime = 0f; }
                    return o;
                }
                case HC77RdState.Empty:
                    m.FlightTime += dt;
                    m.EmptyTime += dt;
                    m.Inflation = InflationFraction(s, m.InflationStart, m.FlightTime);
                    if (i.TerrainHit || m.EmptyTime >= s.EmptyTimeout) { m.State = HC77RdState.Done; m.End = HC77RdEnd.Removed; o.Removed = true; }
                    return o;
            }
            return o;
        }

        /// <summary>Pre-lip abort (S2-60): every round of the module is restored (in the hold nothing was released).</summary>
        static void Abort(HC77RdModule m, HC77RdEnd why, ref HC77RdStepOutput o)
        {
            o.RestoreFrom = m.Released; o.RestoreCount = Math.Max(0, m.Rounds - m.Released); m.Restored += o.RestoreCount;
            m.State = HC77RdState.Done; m.End = why; o.Removed = true;
        }

        /// <summary>Stop a module from outside the step (feature switched off / failed / no longer simulated here). In the hold: the
        /// rounds are restored (S2-60); past the lip: the rounds not yet released are lost (they left the aircraft).</summary>
        public static HC77RdStepOutput Stop(HC77RdModule m)
        {
            var o = new HC77RdStepOutput();
            if (m.State == HC77RdState.Done) return o;
            if (m.InHold) { Abort(m, HC77RdEnd.Stopped, ref o); return o; }
            o.LostFrom = m.Released; o.LostCount = Math.Max(0, m.Rounds - m.Released); m.Lost += o.LostCount;
            m.State = HC77RdState.Done; m.End = HC77RdEnd.Stopped; o.Removed = true;
            return o;
        }

        /// <summary>Toast of a pre-lip abort (S2-60 text), with the reason.</summary>
        public const string RestoredToast = "Pallet release aborted - round restored";

        public static string AbortReason(HC77RdEnd end, string guardReason = null)
        {
            switch (end)
            {
                case HC77RdEnd.DoorsTimeout: return "doors not ready";
                case HC77RdEnd.Latched: return "landing latch";
                case HC77RdEnd.GuardRefused: return string.IsNullOrEmpty(guardReason) ? "release guard" : guardReason;
                case HC77RdEnd.OwnerGone: return "aircraft lost";
                case HC77RdEnd.Stopped: return "Rapid Dragon stopped";
                case HC77RdEnd.TerrainLost: return "terrain";
                default: return end.ToString();
            }
        }

        /// <summary>
        /// Station re-index after a restore (S2-60). Native invariant: the fired rounds of a station are exactly Weapons[0, weaponIndex)
        /// (LaunchMount advances the index, WeaponStation.cs:486-521; WeaponStation.Rearm walks back from the end and decrements it
        /// once per re-armed round, :269-304). A restore can leave a loaded round below the index (a later pallet already pressed),
        /// so the list is stably partitioned: fired rounds first (original order), then the loaded ones (original order: the
        /// restored pallet first, then the never-fired rest). <paramref name="order"/>[k] = old index of the new k-th weapon; returns
        /// the new weaponIndex (= fired count). A plain tail restore is the identity with the index moved back by the restored count,
        /// exactly what the native station Rearm does.
        /// </summary>
        public static int StationOrderAfterRestore(IList<bool> fired, int[] order)
        {
            int n = fired.Count, k = 0;
            for (int j = 0; j < n; j++) if (fired[j]) order[k++] = j;
            int index = k;
            for (int j = 0; j < n; j++) if (!fired[j]) order[k++] = j;
            return index;
        }

        /// <summary>Inflation fraction f: 0 packed, then linear over inflation_time_s.</summary>
        public static float InflationFraction(HC77RapidDragonSettings s, float inflationStart, float t)
        {
            if (inflationStart < 0f) return 0f;
            if (s.InflationTime <= 0f) return 1f;
            return Mathf.Clamp01((t - inflationStart) / s.InflationTime);
        }

        /// <summary>Canopy lateral scale vs the full 8 m canopy: bag / diameter packed, 1 fully inflated (diameter and CdA grow
        /// linearly, design definitions.canopy).</summary>
        public static float CanopyScale(HC77RapidDragonSettings s, float f) =>
            s.CanopyDiameter > 0f ? Mathf.Lerp(s.BagDiameter / s.CanopyDiameter, 1f, Mathf.Clamp01(f)) : 1f;

        /// <summary>Drag area (m2): CdA_pallet + CdA_canopy f.</summary>
        public static float DragArea(HC77RapidDragonSettings s, HC77RdModuleClass c, float f) => c.CdAPallet + s.CdACanopy * Mathf.Clamp01(f);

        /// <summary>One explicit step of the falling pallet: a = -0.5 rho |v_air| v_air CdA / m + g; returns the new velocity.</summary>
        public static Vector3 Integrate(HC77RapidDragonSettings s, HC77RdModuleClass c, Vector3 velocity, Vector3 wind, float rho, float f, int released, float dt)
        {
            Vector3 air = velocity - wind;
            float sp = air.magnitude;
            float k = 0.5f * rho * sp * DragArea(s, c, f) / c.MassAfter(released);
            return velocity + (-k * air + new Vector3(0f, -s.G, 0f)) * dt;
        }

        /// <summary>Attitude relaxation blend toward the relative wind: 1 - exp(-dt / tau), tau packed or with the canopy.</summary>
        public static float AttitudeBlend(HC77RapidDragonSettings s, bool canopy, float dt)
        {
            float tau = canopy ? s.AttitudeTauCanopy : s.AttitudeTauPacked;
            return tau > 0f ? 1f - (float)Math.Exp(-Math.Max(0f, dt) / tau) : 1f;
        }

        /// <summary>Round spawn velocity: pallet velocity + eject speed along the pallet down axis (unit vector).</summary>
        public static Vector3 SpawnVelocity(HC77RapidDragonSettings s, Vector3 palletVelocity, Vector3 palletDown) => palletVelocity + palletDown * s.RoundEjectSpeed;

        /// <summary>Target of round k: targetList[k mod n] (design target_assignment); -1 = no target.</summary>
        public static int TargetIndex(int k, int n) => n > 0 ? ((k % n) + n) % n : -1;

        /// <summary>Pallet rank of a round transform name "round_&lt;rank&gt;_&lt;cell&gt;" (HC77ArmoryPallets builder), or -1.</summary>
        public static int RankOfRound(string name) => ParseIndex(name, "round_", 0);

        /// <summary>Cell of a round transform name "round_&lt;rank&gt;_&lt;cell&gt;", or -1.</summary>
        public static int CellOfRound(string name) => ParseIndex(name, "round_", 1);

        /// <summary>Rank of a cradle transform name "cradle_&lt;rank&gt;", or -1.</summary>
        public static int RankOfCradle(string name) => ParseIndex(name, "cradle_", 0);

        static int ParseIndex(string name, string prefix, int field)
        {
            if (string.IsNullOrEmpty(name) || !name.StartsWith(prefix, StringComparison.Ordinal)) return -1;
            var parts = name.Substring(prefix.Length).Split('_');
            if (field >= parts.Length) return -1;
            string p = parts[field];
            int cut = p.IndexOf(' ');                                  // "(Clone)" suffixes etc.
            if (cut >= 0) p = p.Substring(0, cut);
            return int.TryParse(p, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v) && v >= 0 ? v : -1;
        }

        /// <summary>Aft-first ordinal of a rank among the distinct ranks of a mount (ranks ascend from aft), or -1.</summary>
        public static int RankOrdinal(IEnumerable<int> ranksInMount, int rank)
        {
            var set = new SortedSet<int>();
            foreach (var r in ranksInMount) if (r >= 0) set.Add(r);
            int k = 0;
            foreach (var r in set) { if (r == rank) return k; k++; }
            return -1;
        }

        /// <summary>One-line HUD status of the modules ("RD idle" / "RD hold 1 rail 1/8 | air 1 3/8").</summary>
        public static string StatusLine(IList<HC77RdModule> modules)
        {
            int wait = 0, rail = 0, air = 0, outR = 0, total = 0;
            foreach (var m in modules)
            {
                switch (m.State)
                {
                    case HC77RdState.WaitDoors: wait++; break;
                    case HC77RdState.Rail: rail++; break;
                    case HC77RdState.Flight: case HC77RdState.Empty: air++; outR += m.Released; total += m.Rounds; break;
                }
            }
            if (wait + rail + air == 0) return "RD idle";
            var parts = new List<string>();
            if (wait > 0) parts.Add("doors " + wait);
            if (rail > 0) parts.Add("rail " + rail);
            if (air > 0) parts.Add($"air {air} {outR}/{total}");
            return "RD " + string.Join(" | ", parts);
        }
    }
}
