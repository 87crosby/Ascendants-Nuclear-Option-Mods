using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace XLHangar
{
    /// <summary>Uses WideTurn for AI aircraft from an XL hangar on their way to the runway: they steer fully in corners, and points of the route they have swung past are dropped.</summary>
    [HarmonyPatch(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState))]
    internal static class TaxiTurn
    {
        static readonly ConditionalWeakTable<Aircraft, WideTurn> Turns = new ConditionalWeakTable<Aircraft, WideTurn>();

        static void Postfix(AIPilotTaxiState __instance, Pilot pilot)
        {
            if (!pilot || pilot.playerControlled || pilot.currentState != __instance || pilot.flightInfo.HasTakenOff) return;
            var aircraft = pilot.aircraft; if (!aircraft || !aircraft.IsServer || aircraft.disabled || !Plugin.IsHeavy(aircraft.NetworkspawningHangar)) return;
            var agent = RunwayEnd.Agent(__instance); var points = agent == null ? null : RunwayEnd.WaypointsOf(agent); if (points == null || points.Count < 2) return;
            var at = aircraft.GlobalPosition(); var look = aircraft.transform.forward; look.y = 0; look.Normalize(); var turn = Turns.GetOrCreateValue(aircraft);
            var inputs = aircraft.GetInputs(); float off = Vector3.SignedAngle(look, new Vector3(points[0].x - at.x, 0f, points[0].z - at.z), Vector3.up); inputs.yaw = WideTurn.Yaw(inputs.yaw, off, aircraft.speed);
            if (!turn.Missed(points[0].x - at.x, points[0].z - at.z, look.x, look.z, aircraft.speed, Time.fixedDeltaTime)) return;
            int before = points.Count; while (points.Count > 1 && WideTurn.Inside(points[0].x - at.x, points[0].z - at.z, look.x, look.z, turn.Radius)) points.RemoveAt(0);
            if (before > points.Count) Plugin.Log.LogDebug($"{aircraft.definition.jsonKey}: {before - points.Count} route points inside its turning circle of {turn.Radius:F0} m left out");
        }
    }
}
