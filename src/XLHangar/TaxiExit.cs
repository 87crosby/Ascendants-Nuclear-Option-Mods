using HarmonyLib;
using UnityEngine;

namespace XLHangar
{
    // Native taxi AI begins following the nearest road after just 10 m. That is
    // still inside an XL hangar. Keep its native autopilot aimed along our exit
    // until the complete aircraft has passed the doorway, then resume its route.
    [HarmonyPatch(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState))]
    internal static class TaxiExit
    {
        static readonly AccessTools.FieldRef<PilotBaseState, ControlInputs> Inputs =
            AccessTools.FieldRefAccess<PilotBaseState, ControlInputs>("controlInputs");
        static void Postfix(AIPilotTaxiState __instance, Pilot pilot)
        {
            if (!pilot || pilot.playerControlled || pilot.currentState != __instance || pilot.flightInfo.HasTakenOff) return;
            var aircraft = pilot.aircraft;
            if (!aircraft || !aircraft.IsServer || aircraft.disabled) return;
            var hangar = aircraft.NetworkspawningHangar;
            if (!Plugin.IsHeavy(hangar) || hangar.Disabled) return;
            var local = hangar.transform.InverseTransformPoint(aircraft.transform.position);
            float clear = 60f + aircraft.definition.length * 0.5f + 3f;
            if (local.z < -60f || local.z >= clear + 60f || Mathf.Abs(local.x) > 65f) return;
            // Leave room to brake and turn onto the taxiway after the exit.
            if (aircraft.speed > 6f) Inputs(__instance).brake = 1f;
            if (local.z >= clear) { SkipPassed(__instance, hangar, local.z); return; }
            var target = hangar.transform.TransformPoint(new Vector3(0, 0, clear + 100f));
            target.y = aircraft.transform.position.y;
            aircraft.autopilot.AutoAim(target.ToGlobalPosition(), false, true, false, 1f, 0f, false, 0f, Vector3.zero);
        }

        // The route begins at the road point nearest to the parking place. Where the road runs beside the hangar in the exit direction
        // (the international airports of Trident Reach) the first points then lie behind the aircraft, and it turned back past the open
        // door: a heavy HC-74 lost a wing tip on it at Southwatch, 2026-12-23.
        static void SkipPassed(AIPilotTaxiState state, Hangar hangar, float here)
        {
            var agent = RunwayEnd.Agent(state); var points = agent == null ? null : RunwayEnd.WaypointsOf(agent); if (points == null) return;
            float Ahead(int i) => hangar.transform.InverseTransformPoint(points[i].ToLocalPosition()).z;
            while (points.Count > 1 && TaxiThrustRules.Passed(Ahead(0), Ahead(1), here)) points.RemoveAt(0);
        }
    }
}
