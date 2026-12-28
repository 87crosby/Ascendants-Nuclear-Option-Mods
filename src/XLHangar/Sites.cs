using System;
using System.Collections.Generic;
using System.Diagnostics;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using RoadPathfinding;
using UnityEngine;

namespace XLHangar
{
    /// <summary>
    /// Gives every large airbase an XL hangar when a mission starts, if there is room.
    /// Every 20 m along the taxiways both sides are tried: the hangar would stand with its door towards the taxiway, the apron touching the edge of
    /// the paving. A place is taken when the ground under it is level with the paving, nothing stands there or in front of the apron, and it keeps
    /// away from runways, landing pads, other taxiways and the doors of other hangars. For every such place the taxi route to the runway is then driven
    /// on paper with a wide-turning aircraft (Drive.cs): the shortest route that works, with room for the wings, wins.
    /// The search runs a few milliseconds per picture. Positions are kept as global ones, the game moves its origin.
    /// </summary>
    internal sealed class Sites
    {
        // the hangar in its own axes, seen from its middle: 78.4 m to each side, 61 m back, apron up to 124 m ahead
        const float Side = 79f, Back = -61.5f, Front = 124f, Overlap = 3f;
        const float MinPaving = 14f, MaxBump = .2f, MaxDrop = 4f, RunwayGap = 70f, PadGap = 45f, Budget = 4f;

        sealed class Strip { internal GlobalPosition A, B; internal float Half; }
        struct Try { internal GlobalPosition At; internal Vector3 Out; internal Road Road; }
        struct Fit { internal GlobalPosition Place; internal Quaternion Turn; internal float Narrow; internal int OnRoads; }
        sealed class Job
        {
            internal Airbase Base; internal readonly List<Strip> Runways = new List<Strip>(); internal readonly List<Try> Tries = new List<Try>(); internal readonly List<Fit> Fits = new List<Fit>(); internal int Next, Judged;
            internal bool Found; internal Fit Best; internal float Score = float.MaxValue; internal string Route; internal readonly int[] Refused = new int[Reasons.Length];
        }
        static readonly string[] Reasons = { "too narrow", "near a runway", "over a taxiway", "in front of another hangar or on a pad", "ground not level", "occupied", "exit blocked", "no route to a long runway" };

        readonly Queue<Job> jobs = new Queue<Job>(); readonly Collider[] hits = new Collider[64];
        Mission mission; float begin; bool prepared; int placed; readonly Stopwatch clock = new Stopwatch(); double spent;

        internal void Tick()
        {
            if (!MissionManager.IsRunning || (GameManager.gameState != GameState.SinglePlayer && GameManager.gameState != GameState.Multiplayer)) { mission = null; jobs.Clear(); return; }
            if (!ReferenceEquals(mission, MissionManager.CurrentMission)) { mission = MissionManager.CurrentMission; begin = Time.timeSinceLevelLoad + 1f; prepared = false; jobs.Clear(); }
            if (Time.timeSinceLevelLoad < begin) return;
            try
            {
                if (!prepared) { prepared = true; Prepare(); }
                if (jobs.Count == 0) return;
                clock.Restart(); var job = jobs.Peek();
                while (job.Next < job.Tries.Count && clock.Elapsed.TotalMilliseconds < Budget) Consider(job, job.Tries[job.Next++]);
                while (job.Next == job.Tries.Count && job.Judged < job.Fits.Count && clock.Elapsed.TotalMilliseconds < Budget) Judge(job, job.Fits[job.Judged++]);
                spent += clock.Elapsed.TotalMilliseconds;
                if (job.Next < job.Tries.Count || job.Judged < job.Fits.Count) return;
                jobs.Dequeue(); Finish(job);
                if (jobs.Count == 0) Plugin.Log.LogInfo($"{placed} XL hangars placed, search took {spent:F0} ms");
            }
            catch (Exception e) { jobs.Clear(); Plugin.Log.LogError("automatic placement stopped: " + e); }
        }

        void Prepare()
        {
            placed = 0; spent = 0; var network = NetworkManagerNuclearOption.i;
            if (!Plugin.AutoPlace.Value || !Hall.Definition || !network || !network.Server.Active) return;
            foreach (var airbase in FactionRegistry.airbaseLookup.Values)
            {
                if (!airbase || airbase.disabled || airbase.AttachedAirbase || airbase.runways == null || airbase.hangars.Exists(Plugin.IsHeavy)) continue;
                var job = new Job { Base = airbase }; bool large = false;
                foreach (var r in airbase.runways)
                {
                    if (r == null || !r.Start || !r.End) continue;
                    large |= r.Takeoff && r.Length >= Plugin.MinRunwayLength.Value;
                    job.Runways.Add(new Strip { A = r.Start.GlobalPosition(), B = r.End.GlobalPosition(), Half = r.GetWidth() * .5f });
                }
                var taxiways = airbase.GetTaxiNetwork(); if (!large || taxiways == null || !taxiways.Exists()) continue;
                foreach (var road in taxiways.roads)
                    for (int i = 0; i + 1 < road.points.Count; i++)
                    {
                        var step = road.points[i + 1] - road.points[i]; step.y = 0f; float length = step.magnitude; if (length < 1f) continue;
                        var across = Vector3.Cross(Vector3.up, step / length);
                        for (float d = Mathf.Min(10f, length * .5f); d < length; d += 20f)
                        {
                            var at = road.points[i] + (road.points[i + 1] - road.points[i]) * (d / length);
                            job.Tries.Add(new Try { At = at, Out = across, Road = road }); job.Tries.Add(new Try { At = at, Out = -across, Road = road });
                        }
                    }
                jobs.Enqueue(job);
            }
        }

        void Consider(Job job, Try t)
        {
            var p = t.At.ToLocalPosition();
            if (!Ground(p, out float level, out bool paved) || !paved) { job.Refused[0]++; return; }
            float edge = Paving(p, t.Out, level, out float edgeLevel), other = Paving(p, -t.Out, level, out _);
            if (edge + other < MinPaving) { job.Refused[0]++; return; }
            var middle = p + t.Out * (edge + Front - Overlap); var turn = Quaternion.LookRotation(-t.Out, Vector3.up); var right = turn * Vector3.right; var ahead = -t.Out;
            Vector2 In(Vector3 world) { var d = world - middle; return new Vector2(Vector3.Dot(d, right), Vector3.Dot(d, ahead)); }

            foreach (var r in job.Runways) if (Near(In(r.A.ToLocalPosition()), In(r.B.ToLocalPosition()), r.Half + RunwayGap)) { job.Refused[1]++; return; }
            foreach (var road in job.Base.GetTaxiNetwork().roads)
                for (int i = 0; i + 1 < road.points.Count; i++)
                    if (Cuts(In(road.points[i].ToLocalPosition()), In(road.points[i + 1].ToLocalPosition()), Side + 14f, Back - 14f, Front - Overlap - 1f)) { job.Refused[2]++; return; }
            foreach (var h in job.Base.hangars)
            {
                var from = h ? h.GetSpawnTransform() : null; if (!from) continue; var a = In(from.position); var b = In(from.position + Vector3.ProjectOnPlane(from.forward, Vector3.up).normalized * 110f);
                if (Cuts(a, b, Side + 25f, Back - 25f, Front)) { job.Refused[3]++; return; }
            }
            if (job.Base.verticalLandingPoints != null)
                foreach (var pad in job.Base.verticalLandingPoints)
                    if (pad != null && pad.point) { var q = In(pad.point.position); if (Mathf.Abs(q.x) < Side + PadGap && q.y > Back - PadGap && q.y < Front + 20f) { job.Refused[3]++; return; } }

            float top = float.MinValue; int roads = 0;
            for (float z = Front - 1f; z > Back - 13f; z -= 13f)
                for (float x = -Side; x < Side + 1f; x += Side / 6f)
                {
                    if (!Ground(middle + right * x + ahead * z, out float y, out bool road) || y > edgeLevel + MaxBump || y < edgeLevel - MaxDrop) { job.Refused[4]++; return; }
                    top = Mathf.Max(top, y); if (road && z < 58f) roads++;
                }
            middle.y = Mathf.Max(edgeLevel, top) + .02f;
            if (Blocked(middle + ahead * ((Front + Back) * .5f), new Vector3(Side, 24f, (Front - Back) * .5f), 1.2f, turn, false)) { job.Refused[5]++; return; }
            if (Blocked(middle + ahead * (Front + 60f), new Vector3(46f, 14f, 60f), 2f, turn, true)) { job.Refused[6]++; return; }
            job.Fits.Add(new Fit { Place = middle.ToGlobalPosition(), Turn = turn, Narrow = Mathf.Max(0f, 60f - edge - other), OnRoads = roads });
        }

        void Finish(Job job)
        {
            string name = job.Base.SavedAirbase != null ? job.Base.SavedAirbase.UniqueName : job.Base.name;
            if (!job.Base || job.Base.hangars.Exists(Plugin.IsHeavy)) return;
            var why = new List<string>(); for (int i = 0; i < Reasons.Length; i++) if (job.Refused[i] > 0) why.Add(Reasons[i] + " " + job.Refused[i]);
            if (!job.Found)
            {
                Plugin.Log.LogInfo($"{name}: no room for an XL hangar ({job.Tries.Count} places tried: {string.Join(", ", why)})"); return;
            }
            NetworkSceneSingleton<Spawner>.i.SpawnBuilding(Hall.Definition.unitPrefab, job.Best.Place, job.Best.Turn, job.Base.CurrentHQ, job.Base, name + "_XLHangar", false, null);
            placed++; Plugin.Log.LogInfo($"{name}: XL hangar at {job.Best.Place.x:F0} / {job.Best.Place.y:F1} / {job.Best.Place.z:F0}, facing {job.Best.Turn.eulerAngles.y:F0} degrees, {job.Route} ({job.Fits.Count} of {job.Tries.Count} places fit; {string.Join(", ", why)})");
        }

        static readonly Vector2 Wide = new Vector2(46f, 36f);          // half spans of the largest aircraft

        /// <summary>What it would be like to taxi from this place to a runway.</summary>
        void Judge(Job job, Fit fit)
        {
            if (!Routes.Best(job.Base, fit.Place, fit.Turn * Vector3.forward, Plugin.MinRunwayLength.Value, 37f, false, out var way)) { job.Refused[7]++; return; }
            int tier = way.Tier; var drive = way.Drive;
            // the same way once more for aircraft that turn tightly: neither may come near anything, the hangar itself included
            int tight = 0, blocked = 0, wall = 0; var close = Drive.Run(new Drive.Spot(fit.Place.x, fit.Place.z), (fit.Turn * Vector3.forward).x, (fit.Turn * Vector3.forward).z, way.Way, way.Run.x, way.Run.y, 30, 37, Routes.Exit);
            Vector3 right = fit.Turn * Vector3.right, ahead = fit.Turn * Vector3.forward;
            foreach (var track in new[] { drive.Track, close.Track })
                for (int i = 10; i + 1 < track.Count; i++)                                                               // from the doors on, one point every 10 m
                {
                    var out_ = new Vector3((float)track[i].X - fit.Place.x, 0f, (float)track[i].Z - fit.Place.z); float x = Mathf.Abs(Vector3.Dot(out_, right)), z = Vector3.Dot(out_, ahead);
                    if (z < 97f && Clearing.Gap(x, z, Side, Back, 61f) < Wide.x) { if (Clearing.Gap(x, z, Side, Back, 61f) < Wide.y) wall++; else tight++; }
                    if (i < 13) continue;
                    var p = new GlobalPosition((float)track[i].X, fit.Place.y, (float)track[i].Z).ToLocalPosition(); var along = new Vector3((float)(track[i + 1].X - track[i].X), 0f, (float)(track[i + 1].Z - track[i].Z)); if (along.sqrMagnitude < .01f) continue;
                    if (Ground(p, out float y, out _) && y < p.y + 12f) p.y = y; var turn = Quaternion.LookRotation(along);
                    if (!Blocked(p, new Vector3(Wide.x, 6f, 5f), 3f, turn, true)) continue; tight++; if (Blocked(p, new Vector3(Wide.y, 6f, 5f), 3f, turn, true)) blocked++;
                }
            float score = way.Score + (tight > 0 ? 500f : 0f) + (blocked > 0 ? 2500f : 0f) + (wall > 0 ? 4000f : 0f) + 4f * fit.Narrow + 60f * Mathf.Min(fit.OnRoads, 20); if (score >= job.Score) return;
            job.Score = score; job.Best = fit; job.Found = true;
            job.Route = $"{drive.Length:F0} m to the runway, {(tier < Routes.Turns.Length ? $"works with turns of {Routes.Turns[tier]:F0} m radius" : "only for aircraft that turn tightly")}, {(wall > 0 ? "back past its own walls" : blocked > 0 ? "narrow for the widest aircraft" : tight > 0 ? $"room for {2f * Wide.y:F0} m of span" : $"room for {2f * Wide.x:F0} m of span")}";
        }

        /// <summary>Width of the paving from here, 2 m steps, 80 m at most.</summary>
        static float Paving(Vector3 p, Vector3 way, float level, out float last)
        {
            last = level; float d = 0f;
            while (d < 80f && Ground(p + way * (d + 2f), out float y, out bool paved) && paved && Mathf.Abs(y - last) < .15f) { d += 2f; last = y; }
            return d;
        }

        /// <summary>First solid thing from above. Paved: anything that is not bare terrain.</summary>
        static bool Ground(Vector3 p, out float y, out bool paved)
        {
            y = 0f; paved = false;
            if (!Physics.Raycast(new Vector3(p.x, p.y + 70f, p.z), Vector3.down, out var hit, 160f, PhysicsLayers.StaticsMask, QueryTriggerInteraction.Ignore)) return false;
            y = hit.point.y; paved = hit.collider.sharedMaterial != GameAssets.i.terrainMaterial && hit.normal.y > .98f; return y > Datum.LocalSeaY + .5f;
        }

        static readonly int Solid = ~((1 << PhysicsLayers.IgnoreRaycast) | (1 << PhysicsLayers.Effects) | (1 << PhysicsLayers.ExclusionZones) | (1 << PhysicsLayers.IgnoreCollisions) |
            (1 << PhysicsLayers.UI) | (1 << PhysicsLayers.MusicArea) | (1 << PhysicsLayers.EditorSelectOnly) | (1 << PhysicsLayers.GrassBlockerProxy) | (1 << PhysicsLayers.Water));
        bool Blocked(Vector3 foot, Vector3 half, float above, Quaternion turn, bool onlyFixed)
        {
            int n = Physics.OverlapBoxNonAlloc(foot + Vector3.up * (above + half.y), half, hits, turn, Solid, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!onlyFixed || !hits[i].GetComponentInParent<Unit>() || hits[i].GetComponentInParent<Building>()) return true;
            return false;
        }

        // ---- flat geometry in the axes of the hangar: x to the right, y ahead ----

        /// <summary>True when the line a-b enters the rectangle -side..side, back..front.</summary>
        internal static bool Cuts(Vector2 a, Vector2 b, float side, float back, float front)
        {
            float t0 = 0f, t1 = 1f; var d = b - a;
            bool Clip(float speed, float room) { if (Mathf.Abs(speed) < 1e-5f) return room >= 0f; float t = room / speed; if (speed < 0f) { if (t > t0) t0 = t; } else if (t < t1) t1 = t; return t0 <= t1; }
            return Clip(-d.x, a.x + side) && Clip(d.x, side - a.x) && Clip(-d.y, a.y - back) && Clip(d.y, front - a.y);
        }

        /// <summary>True when the runway, or the 1,200 m beyond its ends, comes closer than the gap to the hangar or its apron.</summary>
        internal static bool Near(Vector2 a, Vector2 b, float gap)
        {
            var d = (b - a).normalized * 1200f; return Cuts(a - d, b + d, Side + gap, Back - gap, Front + gap);
        }
    }
}
