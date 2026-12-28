using System.Collections.Generic;
using HarmonyLib;
using RoadPathfinding;
using UnityEngine;

namespace XLHangar
{
    /// <summary>Which runway, and which end of it, a wide-turning aircraft can really reach from a place on the airfield. Used twice: to choose
    /// where a hangar stands, and for each AI aircraft that starts from one.</summary>
    internal static class Routes
    {
        internal static readonly float[] Turns = { 80f, 71f, 60f, 50f };                            // turning circles that are tried, the widest first; the C-17 needs 70 m at taxi speed
        static readonly float[] Detour = { 0f, 100f, 900f, 1800f, 4000f };                          // how many metres of extra taxiing a route that asks for tighter turns is worth avoiding
        internal struct Choice { internal Airbase.Runway Runway; internal bool Reverse; internal int Tier; internal float Score; internal Drive.Result Drive; internal List<Drive.Spot> Way; internal Vector2 Run; }
        internal const double Exit = 95;                                                             // metres straight ahead out of the hangar, as TaxiExit does it

        /// <param name="need">shortest runway that will do; where all are shorter, the longest one</param><param name="reach">12 m plus half the size of the aircraft</param>
        /// <param name="traffic">true: a runway in use from the other side counts as a detour</param>
        internal static bool Best(Airbase airbase, GlobalPosition at, Vector3 look, float need, float reach, bool traffic, out Choice best)
        {
            best = new Choice { Score = float.MaxValue }; var net = airbase.GetTaxiNetwork(); if (net == null || !net.Exists() || airbase.runways == null) return false;
            float longest = 0f; foreach (var r in airbase.runways) if (Usable(r)) longest = Mathf.Max(longest, r.Length); need = Mathf.Min(need, longest);
            foreach (var r in airbase.runways)
            {
                if (!Usable(r) || r.Length < need - .5f) continue;
                for (int end = 0; end < (r.Reversable ? 2 : 1); end++)
                {
                    bool reverse = end == 1; GlobalPosition from = (reverse ? r.End : r.Start).GlobalPosition(), far = (reverse ? r.Start : r.End).GlobalPosition(); float half = r.GetWidth() * .5f;
                    var way = Points(net, at, from, far, half, out bool good); if (!good) continue;
                    var run = new Vector2(far.x - from.x, far.z - from.z).normalized; Drive.Result drive = null; int tier = 0;
                    for (; tier < Turns.Length; tier++) { drive = Drive.Run(new Drive.Spot(at.x, at.z), look.x, look.z, way, run.x, run.y, Turns[tier], reach, Exit); if (drive.Arrives && drive.Overshoot < half + 20f + Mathf.Max(0f, reach - 37f)) break; }
                    float score = (float)drive.Length + Detour[tier]; if (traffic && FromFarEnd(r) != reverse && Time.timeSinceLevelLoad - r.LastUsed < 30f) score += 800f;
                    if (score < best.Score) best = new Choice { Runway = r, Reverse = reverse, Tier = tier, Score = score, Drive = drive, Way = way, Run = run };
                }
            }
            return best.Runway != null;
        }

        static readonly AccessTools.FieldRef<Airbase.Runway, bool> FromFarEnd = AccessTools.FieldRefAccess<Airbase.Runway, bool>("CurrentlyOperatingReversed");
        static bool Usable(Airbase.Runway r) => r != null && r.Takeoff && r.Start && r.End;

        /// <summary>The points the game would send an aircraft along (as PathfindingAgent puts them together), and whether they reach the runway at its end.</summary>
        static List<Drive.Spot> Points(RoadNetwork net, GlobalPosition start, GlobalPosition target, GlobalPosition far, float half, out bool good)
        {
            good = false; var nodes = new List<Node>(); var way = new List<GlobalPosition>(); RoadPathfinder.TryPathfind(net, start, target, nodes, out var result);
            if (result == RoadPathfinder.PathfindResult.NoRoadNearTarget) way.Add(target);
            else if (result != RoadPathfinder.PathfindResult.Success || nodes.Count == 0) return null;
            else
            {
                var first = RoadPathfinder.GetStartingRoadPoint(start, nodes); var last = RoadPathfinder.GetNearestRoadPoint(target, nodes[nodes.Count - 1]);
                if (first.road == last.road) RoadPathfinder.GetRoadFragment(way, first.road, first.index, last.index, out _);
                else
                {
                    way.AddRange(RoadPathfinder.GetWaypointsToStartNode(first, nodes, false, out _));
                    while (nodes.Count > 2) { way.AddRange(RoadPathfinder.GetWaypointsBetweenNodes(nodes[0], nodes[1], out _)); nodes.RemoveAt(0); }
                    way.AddRange(RoadPathfinder.GetWaypointsFromEndNode(last, nodes));
                }
                way.Add(target);
            }
            var ahead = new Vector2(far.x - target.x, far.z - target.z); float length = ahead.magnitude; ahead /= length;
            var spots = new List<Drive.Spot>(way.Count); var local = new List<RunwayEndRules.Point>(way.Count);
            foreach (var p in way) { float x = p.x - target.x, z = p.z - target.z; spots.Add(new Drive.Spot(p.x, p.z)); local.Add(new RunwayEndRules.Point(x * ahead.x + z * ahead.y, x * ahead.y - z * ahead.x)); }
            good = RunwayEndRules.Reaches(local, length, half); return spots;
        }
    }
}
