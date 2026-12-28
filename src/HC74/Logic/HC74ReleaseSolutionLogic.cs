// HC74ReleaseSolutionLogic (R8, DECISIONS S2-88): the AI's free-fall pallet release solution, pure (System + UnityEngine.Vector3).
//
// The AI predicts the impact centroid of the next pallet with the runtime's own module / round model and presses when it lies on the
// target within a tolerance; guided / stand-off classes keep the launch_range_fraction x maxRange zone (HC74PalletStrikeLogic).
// Model (HC74RapidDragonLogic / HC74RapidDragon.cs Fly, the same terms the harness rd_replay checks against the game):
//   press -> doors-ready wait (HC74RapidDragon.DoorsWait: 0 with the rear pair open at the air pose, else extraction_ready_s_per_fps)
//   -> rail: the module rides the aircraft from its row station to the lip at rail_exit_speed_mps (RailDistance / speed)
//   -> handover at the lip (root-local z = S_AC - lip_station_s, y = rail height) with the aircraft ground velocity minus the rail
//      speed along the nose
//   -> point mass, a = -0.5 rho |v - w| (v - w) (CdA_pallet + CdA_canopy f) / m(released) + g; inflation starts once the riser
//      attachment (CG - L/2 along the velocity) is min_inflation_distance_m behind the lip (the aircraft flies on straight at constant
//      velocity [I]) and grows over inflation_time_s
//   -> round k at release_delay_after_lip_s + k release_spacing_s with the pallet velocity + round_eject_speed_mps along the pallet
//      down axis (roll level, long axis along the relative wind)
//   -> drag-free fall to the target height (the same assumption as native UseBombs, Kinematics.FallTime, AIPilotCombatModes.cs:621).
// Coordinates: origin = aircraft root at the press, world axes (y up); the target ground is at y = -HeightAboveTarget.
// Keys (RUNTIME-KEYS R8, dc-1.12): ai.pallet_strike_profile.release_solution.{module_classes, along_track_tolerance_m,
//   cross_track_tolerance_m, setup_lead_m, predict_step_s, predict_max_s}.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HC74Runtime.Logic
{
    public sealed class HC74ReleaseSolutionSettings
    {
        /// <summary>rapid_dragon.module_classes[*].class names flown with the solution (free-fall classes).</summary>
        public readonly List<string> ModuleClasses = new List<string> { "PAB-250", "Demolition Bomb" };
        public float AlongTrackToleranceM = 100f, CrossTrackToleranceM = 60f,   /* dc-1.12 dev */ SetupLeadM = 1500f, PredictStepS = 0.05f, PredictMaxS = 60f;
        public readonly List<string> Missing = new List<string>();

        public bool IsFreeFall(string moduleClass)
        {
            if (moduleClass == null) return false;
            foreach (var c in ModuleClasses) if (string.Equals(c, moduleClass, StringComparison.Ordinal)) return true;
            return false;
        }

        public static HC74ReleaseSolutionSettings From(Dictionary<string, object> raw)
        {
            var s = new HC74ReleaseSolutionSettings();
            if (raw == null) { s.Missing.Add("ai.pallet_strike_profile.release_solution"); return s; }
            if (HC74Json.At(raw, "ai.pallet_strike_profile.release_solution.module_classes") is List<object> cl)
            {
                s.ModuleClasses.Clear();
                foreach (var o in cl) if (o is string str) s.ModuleClasses.Add(str);
            }
            else s.Missing.Add("ai.pallet_strike_profile.release_solution.module_classes");
            if (HC74Json.At(raw, "ai.pallet_strike_profile.release_solution.along_track_tolerance_m") is double at && at > 0) s.AlongTrackToleranceM = (float)at;
            else s.Missing.Add("ai.pallet_strike_profile.release_solution.along_track_tolerance_m");
            if (HC74Json.At(raw, "ai.pallet_strike_profile.release_solution.cross_track_tolerance_m") is double ct && ct > 0) s.CrossTrackToleranceM = (float)ct;
            else s.Missing.Add("ai.pallet_strike_profile.release_solution.cross_track_tolerance_m");
            if (HC74Json.At(raw, "ai.pallet_strike_profile.release_solution.setup_lead_m") is double sl && sl >= 0) s.SetupLeadM = (float)sl;
            else s.Missing.Add("ai.pallet_strike_profile.release_solution.setup_lead_m");
            if (HC74Json.At(raw, "ai.pallet_strike_profile.release_solution.predict_step_s") is double ps && ps > 0) s.PredictStepS = (float)ps;
            else s.Missing.Add("ai.pallet_strike_profile.release_solution.predict_step_s");
            if (HC74Json.At(raw, "ai.pallet_strike_profile.release_solution.predict_max_s") is double pm && pm > 0) s.PredictMaxS = (float)pm;
            else s.Missing.Add("ai.pallet_strike_profile.release_solution.predict_max_s");
            return s;
        }
    }

    /// <summary>Inputs of one prediction (world axes, origin = aircraft root at the press).</summary>
    public struct HC74ReleasePredictInputs
    {
        /// <summary>Aircraft ground velocity (rb.velocity, m/s).</summary>
        public Vector3 Velocity;
        /// <summary>Aircraft nose and up unit vectors (root transform).</summary>
        public Vector3 Nose, Up;
        /// <summary>Level wind (m/s) and air density (kg/m3).</summary>
        public Vector3 Wind;
        public float Rho;
        /// <summary>Aircraft root height above the target ground (m).</summary>
        public float HeightAboveTarget;
        /// <summary>Pallet CG station of the next pallet (m), doors-ready wait (s), rail height (root-local y, m).</summary>
        public float RowStation, DoorsWait, RailY;
    }

    public struct HC74ReleasePrediction
    {
        public bool Valid;
        /// <summary>Why not valid (null when valid).</summary>
        public string Why;
        /// <summary>Impact centroid (y = -HeightAboveTarget) relative to the aircraft root at the press.</summary>
        public Vector3 Centroid;
        /// <summary>Press -> lip handover, press -> first / last round (s).</summary>
        public float LipT, FirstRoundT, LastRoundT, LastImpactT;
        /// <summary>Lowest round release height above the target ground (m).</summary>
        public float LastReleaseHeight;
        public int Rounds;
    }

    /// <summary>One round spawn of a prediction (tests / telemetry).</summary>
    public struct HC74RoundSpawn
    {
        public float T;
        public Vector3 Position, Velocity, Impact;
        /// <summary>Distance aircraft root -> round at the spawn (the harness missile-spawn 'dist').</summary>
        public float DistFromAircraft;
    }

    public static class HC74ReleaseSolutionLogic
    {
        /// <summary>Predict the impact centroid of the next pallet of class <paramref name="c"/>. <paramref name="spawns"/> (optional)
        /// receives every round spawn.</summary>
        public static HC74ReleasePrediction Predict(HC74RapidDragonSettings rd, HC74RdModuleClass c, HC74ReleaseSolutionSettings s,
            in HC74ReleasePredictInputs i, List<HC74RoundSpawn> spawns = null)
        {
            var r = new HC74ReleasePrediction { Valid = false };
            spawns?.Clear();
            if (rd == null || c == null || s == null) { r.Why = "no model"; return r; }
            if (c.Rounds <= 0) { r.Why = "class has no rounds"; return r; }
            Vector3 nose = i.Nose.sqrMagnitude > 1e-6f ? i.Nose.normalized : Vector3.forward;
            Vector3 up = i.Up.sqrMagnitude > 1e-6f ? i.Up.normalized : Vector3.up;
            float rho = i.Rho > 0f ? i.Rho : 1.225f;
            float g = rd.G > 0f ? rd.G : 9.81f;
            float rail = Math.Max(0.1f, rd.RailExitSpeed);
            float tLip = Math.Max(0f, i.DoorsWait) + HC74RapidDragonLogic.RailDistance(rd, i.RowStation) / rail;
            Vector3 lipOffset = nose * (rd.SAc - rd.LipStation) + up * i.RailY;
            Vector3 p = i.Velocity * tLip + lipOffset;
            Vector3 v = i.Velocity - nose * rail;
            float dt = Math.Max(0.005f, s.PredictStepS);
            float H = i.HeightAboveTarget;
            float tInf = -1f, ft = 0f;
            int released = 0;
            Vector3 sum = Vector3.zero;
            float lastImpact = 0f, lowest = float.MaxValue;
            r.LipT = tLip;
            float horizon = Math.Max(1f, s.PredictMaxS);
            while (released < c.Rounds)
            {
                if (tLip + ft > horizon) { r.Why = "horizon"; return r; }
                // releases due at this flight time (round k at delay + k spacing), before the next integration step
                while (released < c.Rounds && ft >= HC74RapidDragonLogic.ReleaseTime(rd, released) - 1e-4f)
                {
                    if (p.y + H <= 0f) { r.Why = "pallet below the target height before the last release"; return r; }
                    Vector3 air = v - i.Wind;
                    Vector3 down = -Vector3.up;
                    if (air.sqrMagnitude > 1e-4f) { Vector3 a = air.normalized; down = (down - Vector3.Dot(down, a) * a); down = down.sqrMagnitude > 1e-6f ? down.normalized : -Vector3.up; }
                    Vector3 rv = v + down * rd.RoundEjectSpeed;
                    float h = p.y + H;
                    float tf = (rv.y + (float)Math.Sqrt(Math.Max(0f, rv.y * rv.y + 2f * g * h))) / g;
                    Vector3 impact = new Vector3(p.x + rv.x * tf, -H, p.z + rv.z * tf);
                    float tAbs = tLip + ft;
                    sum += impact;
                    lowest = Math.Min(lowest, h);
                    lastImpact = Math.Max(lastImpact, tAbs + tf);
                    if (released == 0) r.FirstRoundT = tAbs;
                    r.LastRoundT = tAbs;
                    spawns?.Add(new HC74RoundSpawn { T = tAbs, Position = p, Velocity = rv, Impact = impact, DistFromAircraft = (p - i.Velocity * tAbs).magnitude });
                    released++;
                }
                if (released >= c.Rounds) break;
                // inflation trigger: riser attachment (CG - L/2 along the velocity) min_inflation_distance_m behind the lip
                if (tInf < 0f)
                {
                    Vector3 vn = v.sqrMagnitude > 1e-6f ? v.normalized : nose;
                    Vector3 attach = p - 0.5f * c.L * vn;
                    Vector3 lipNow = i.Velocity * (tLip + ft) + lipOffset;
                    if ((attach - lipNow).magnitude >= rd.MinInflationDistance) tInf = ft;
                }
                float f = tInf < 0f ? 0f : HC74RapidDragonLogic.InflationFraction(rd, tInf, ft);
                v = HC74RapidDragonLogic.Integrate(rd, c, v, i.Wind, rho, f, released, dt);
                p += v * dt;
                ft += dt;
            }
            r.Rounds = released;
            r.Centroid = sum / Math.Max(1, released);
            r.LastImpactT = lastImpact;
            r.LastReleaseHeight = lowest;
            r.Valid = true;
            return r;
        }

        /// <summary>Miss of a predicted centroid against the target, in the track frame (flat): along (+ = beyond the target, i.e. the
        /// release point is passed), cross (+ = right of the target). toTarget and centroid relative to the aircraft root.</summary>
        public static void Miss(Vector3 centroid, Vector3 toTarget, Vector3 track, out float along, out float cross)
        {
            Vector3 d = centroid - toTarget; d.y = 0f;
            Vector3 tr = new Vector3(track.x, 0f, track.z);
            tr = tr.sqrMagnitude > 1e-6f ? tr.normalized : Vector3.forward;
            Vector3 right = new Vector3(tr.z, 0f, -tr.x);
            along = Vector3.Dot(d, tr);
            cross = Vector3.Dot(d, right);
        }

        /// <summary>R8b (acceptance F3) wind lead of a free-fall pass: the flat offset from the target to the point the ground track
        /// must aim at so the predicted impact centroid lands on the target with the real wind = minus the centroid's cross-track
        /// displacement from the track line (canopy / round drift; about 0 in calm air, about 9.5 m per m/s of crosswind at the C1
        /// profile). It is a feed-forward on the model, not on the miss: with the track on the lead point the cross miss is 0 (a lead
        /// of the current cross miss would only halve it). Along-track drift stays with the press timing (the along window).</summary>
        public static Vector3 CrossLead(Vector3 centroid, Vector3 track)
        {
            Vector3 tr = new Vector3(track.x, 0f, track.z);
            tr = tr.sqrMagnitude > 1e-6f ? tr.normalized : Vector3.forward;
            Vector3 right = new Vector3(tr.z, 0f, -tr.x);
            return -Vector3.Dot(new Vector3(centroid.x, 0f, centroid.z), right) * right;
        }

        /// <summary>Forward throw: the along-track distance aircraft -> impact centroid.</summary>
        public static float Throw(Vector3 centroid, Vector3 track)
        {
            Vector3 tr = new Vector3(track.x, 0f, track.z);
            tr = tr.sqrMagnitude > 1e-6f ? tr.normalized : Vector3.forward;
            return Vector3.Dot(new Vector3(centroid.x, 0f, centroid.z), tr);
        }
    }
}
