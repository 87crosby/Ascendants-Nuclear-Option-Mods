using System;
using HarmonyLib;
using RoadPathfinding;

namespace TridentReach.Runtime
{
    [HarmonyPatch(typeof(RoadPathfinder), nameof(RoadPathfinder.TryPathfind))]
    internal static class MountainArrivalTaxi
    {
        // The native pilot hands over to the taxi graph within 20 m of its runway exit.
        // A point just behind a curved exit can lie outside that road's bounding box,
        // leaving the search to start on a different loop across the grass.
        [HarmonyBefore("com.javoski.custommaps")]
        static void Prefix(RoadNetwork network, ref GlobalPosition startPos, GlobalPosition targetPos)
        {
            // The gallery target can have the rock roof's projected Y in the native search.
            if (network == null)
                return;
            string airbaseName;
            if (Math.Abs(targetPos.x + 103000f) <= .1f && Math.Abs(targetPos.z + 26250f) <= .1f)
                airbaseName = "F1 O1 Airfield";
            else if (Math.Abs(targetPos.x - 36000f) <= .1f && Math.Abs(targetPos.z - 101750f) <= .1f)
                airbaseName = "F3 O3 Airfield";
            else
                return;

            var mission = MissionManager.CurrentMission;
            if (mission?.MapKey.Path?.StartsWith("cm.tridentreach.", StringComparison.Ordinal) != true ||
                !FactionRegistry.airbaseLookup.TryGetValue(airbaseName, out var airbase) ||
                !airbase || !ReferenceEquals(network, airbase.GetTaxiNetwork()))
                return;

            foreach (var runway in airbase.runways)
            {
                if (runway?.exitPoints == null) continue;
                foreach (var exit in runway.exitPoints)
                {
                    if (!exit) continue;
                    var exitPosition = exit.GlobalPosition();
                    if (!FastMath.InRange(startPos, exitPosition, 20f) ||
                        !network.TryGetNearestNode(exitPosition, out var node) ||
                        !FastMath.InRange(node.position, exitPosition, .25f))
                        continue;

                    // Unity rebuilds each road's Bounds in single precision. A rotated
                    // exit's own endpoint can lie a few millimetres outside those bounds.
                    // Use an interior point only when the real junction misses its road.
                    if (network.TryGetRoadOn(node.position, out var nearest) &&
                        node.connectionsLookup.ContainsKey(nearest))
                    {
                        startPos = node.position;
                        return;
                    }
                    foreach (var connection in node.connectionsLookup)
                    {
                        var road = connection.Key;
                        if (road.points.Count < 2) continue;
                        var adjacent = road.points[road.startNode == node ? 1 : road.points.Count - 2];
                        var interior = node.position + (adjacent - node.position) * .5f;
                        if (road.InBounds(interior) && network.TryGetRoadOn(interior, out nearest) &&
                            nearest == road && FastMath.SquareDistance(interior, node.position) <
                            FastMath.SquareDistance(interior, connection.Value.position))
                        {
                            startPos = interior;
                            return;
                        }
                    }
                    return;
                }
            }
        }
    }
}
