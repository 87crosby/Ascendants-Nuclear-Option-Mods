using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RoadPathfinding;
using UnityEngine;

namespace XLHangar
{
    // The game sends an AI aircraft to the runway end nearest to it, or to the end used in the last 30 s. At Airbase12 (Inverno) no taxiway
    // leads to the south end. Every stock hangar is nearest to the north end, but the XL hangar is not: its aircraft rolled 470 m back
    // along the runway, arrived facing away from it, ran off the end and never took off (the game's own C-75 too, seen 2026-12-23), and
    // for 30 s the other AI aircraft of the base followed them.
    // Rule, for AI aircraft at airbases with an XL hangar: when the taxiways reach only one end of the runway, that end is used, from the
    // start of the taxi to the take-off. When they reach both ends or neither, everything stays native.
    [HarmonyPatch(typeof(AIPilotTaxiState), "SearchForAirbase")]
    internal static class RunwayEnd
    {
        internal sealed class Plan { internal Airbase Airbase; internal Airbase.Runway Runway; internal bool Reverse; }
        internal static readonly ConditionalWeakTable<Aircraft, Plan> Plans = new ConditionalWeakTable<Aircraft, Plan>();

        static readonly AccessTools.FieldRef<PilotBaseState, Aircraft> AircraftOf = AccessTools.FieldRefAccess<PilotBaseState, Aircraft>("aircraft");
        static readonly AccessTools.FieldRef<AIPilotTaxiState, Airbase> AirbaseOf = AccessTools.FieldRefAccess<AIPilotTaxiState, Airbase>("airbase");
        static readonly AccessTools.FieldRef<AIPilotTaxiState, bool> ToRunway = AccessTools.FieldRefAccess<AIPilotTaxiState, bool>("toRunway");
        internal static readonly AccessTools.FieldRef<AIPilotTaxiState, PathfindingAgent> Agent = AccessTools.FieldRefAccess<AIPilotTaxiState, PathfindingAgent>("pathfinder");
        static readonly AccessTools.FieldRef<AIPilotTaxiState, Transform> Destination = AccessTools.FieldRefAccess<AIPilotTaxiState, Transform>("destinationPoint");
        static readonly AccessTools.FieldRef<AIPilotTaxiState, Airbase.Runway.RunwayUsage?> Usage = AccessTools.FieldRefAccess<AIPilotTaxiState, Airbase.Runway.RunwayUsage?>("takeoffRunwayUsage");
        static readonly AccessTools.FieldRef<PathfindingAgent, List<Node>> NodesOf = AccessTools.FieldRefAccess<PathfindingAgent, List<Node>>("nodes");
        internal static readonly AccessTools.FieldRef<PathfindingAgent, List<GlobalPosition>> WaypointsOf = AccessTools.FieldRefAccess<PathfindingAgent, List<GlobalPosition>>("waypoints");
        static readonly Func<PathfindingAgent, List<Node>, List<GlobalPosition>> Next =
            AccessTools.MethodDelegate<Func<PathfindingAgent, List<Node>, List<GlobalPosition>>>(AccessTools.Method(typeof(PathfindingAgent), "GetNextWaypoints"));

        // toRunway is set once, at the end of the one search that finds the airbase
        static void Postfix(AIPilotTaxiState __instance)
        {
            if (!ToRunway(__instance) || !Plugin.ReachableRunwayEnd.Value) return;
            try { Assign(__instance); }
            catch (Exception e) { Plugin.Log.LogWarning("runway end check failed, native route kept: " + e); }
        }

        static void Assign(AIPilotTaxiState state)
        {
            var aircraft = AircraftOf(state); var airbase = AirbaseOf(state); var usage = Usage(state);
            if (!aircraft || !aircraft.IsServer || aircraft.Player || !airbase || !usage.HasValue || !airbase.hangars.Any(Plugin.IsHeavy)) return;
            var net = airbase.GetTaxiNetwork(); var runway = usage.Value.Runway; bool reverse = usage.Value.Reverse;
            if (net == null || !net.Exists() || !runway.Reversable) return;
            bool native = Reaches(aircraft, net, runway, reverse);
            if (native == Reaches(aircraft, net, runway, !reverse)) return;
            if (!native)
            {
                reverse = !reverse;
                var end = reverse ? runway.End : runway.Start;
                Destination(state) = end; Usage(state) = new Airbase.Runway.RunwayUsage(runway, reverse);
                Agent(state).Pathfind(net, end.GlobalPosition(), null);
                runway.SetUsageDirection(reverse);
                Plugin.Log.LogInfo($"{aircraft.definition.jsonKey} at {airbase.name}: no taxiway to the nearest runway end, takes off from the other end");
            }
            Plans.Remove(aircraft); Plans.Add(aircraft, new Plan { Airbase = airbase, Runway = runway, Reverse = reverse });
        }

        /// <summary>The game's own route from here to a runway end, judged with all its points (a second agent, the aircraft's own is not touched).</summary>
        static bool Reaches(Aircraft aircraft, RoadNetwork net, Airbase.Runway runway, bool reverse)
        {
            var threshold = (reverse ? runway.End : runway.Start).position; var probe = new PathfindingAgent(aircraft);
            probe.Pathfind(net, threshold.ToGlobalPosition(), null);
            var world = new List<GlobalPosition>(WaypointsOf(probe)); var nodes = NodesOf(probe);
            for (int guard = 0; nodes.Count > 0 && guard < 1000; guard++) world.AddRange(Next(probe, nodes));
            var ahead = Vector3.ProjectOnPlane(runway.GetDirection(reverse), Vector3.up).normalized; var side = Vector3.Cross(Vector3.up, ahead);
            var local = new List<RunwayEndRules.Point>(world.Count);
            foreach (var p in world) { var d = p.ToLocalPosition() - threshold; local.Add(new RunwayEndRules.Point(Vector3.Dot(d, ahead), Vector3.Dot(d, side))); }
            return RunwayEndRules.Reaches(local, runway.Length, runway.GetWidth() * 0.5f);
        }
    }

    // The take-off state asks for the runway again and would follow whatever end was used last, also by a landing or a player's HUD.
    [HarmonyPatch(typeof(Airbase), nameof(Airbase.GetTakeoffRunway))]
    internal static class RunwayEndKeep
    {
        static void Postfix(Airbase __instance, Aircraft aircraft, ref Airbase.Runway.RunwayUsage? __result)
        {
            if (!aircraft || !RunwayEnd.Plans.TryGetValue(aircraft, out var plan) || plan.Airbase != __instance) return;
            var pilots = aircraft.pilots;
            if (aircraft.Player || pilots == null || pilots.Length == 0 || !pilots[0] || pilots[0].flightInfo.HasTakenOff) return;
            plan.Runway.SetUsageDirection(plan.Reverse);
            __result = new Airbase.Runway.RunwayUsage(plan.Runway, plan.Reverse);
        }
    }
}
