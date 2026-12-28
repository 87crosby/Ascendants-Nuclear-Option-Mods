using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;
using UnityEngine;

namespace TridentReach.Runtime
{
    // AI helicopters and tiltwings climb straight up from where they are placed. Inside a hangar they hit the roof,
    // so on this map they start only where the sky is open. The game then asks the next hangar, pad or base.
    // Players taxi or hover out themselves and keep every choice. Ship hangars keep the game's own handling.
    [HarmonyPatch(typeof(Hangar), nameof(Hangar.TrySpawnAircraft))]
    internal static class OpenHelicopterStarts
    {
        sealed class Roof { internal bool Closed; }
        static readonly ConditionalWeakTable<Hangar, Roof> roofs = new ConditionalWeakTable<Hangar, Roof>();

        [HarmonyPriority(Priority.First)]
        static bool Prefix(Hangar __instance, Player player, AircraftDefinition definition, ref Airbase.TrySpawnResult __result)
        {
            if (player != null || !definition || !(__instance.attachedUnit is Building) || !TridentAircraftRules.OnTrident(MissionManager.CurrentMission)
                || !LiftsOff(definition) || !roofs.GetValue(__instance, Look).Closed)
                return true;
            __result = default;
            return false;
        }

        static bool LiftsOff(AircraftDefinition definition)
        {
            // Only the first listed pilot flies. A gunner can come first in the hierarchy with another type.
            var aircraft = definition.unitPrefab ? definition.unitPrefab.GetComponent<Aircraft>() : null;
            var pilot = aircraft && aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
            return pilot && (pilot.pilotType == Pilot.PilotType.Helo || pilot.pilotType == Pilot.PilotType.Tiltwing);
        }

        static Roof Look(Hangar hangar)
        {
            var roof = new Roof();
            var spot = hangar.GetSpawnTransform().position;
            foreach (var hit in Physics.RaycastAll(spot + Vector3.up * 100f, Vector3.down, 96f, ~0, QueryTriggerInteraction.Ignore))
                if (hit.collider.GetComponentInParent<Hangar>() == hangar || hit.collider.transform.IsChildOf(hangar.attachedUnit.transform))
                    roof.Closed = true;
            return roof;
        }
    }
}
