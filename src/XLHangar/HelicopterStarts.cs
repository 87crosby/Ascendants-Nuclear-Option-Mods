using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.SavedMission;

namespace XLHangar
{
    // An AI helicopter or tiltwing climbs straight up from where it is placed (AIHeloTakeoffState), inside an XL hangar into the roof.
    // So for the AI the XL hangar turns them down, and the game goes on to the next airbase or tries again when a pad is free.
    // Players taxi or hover out and keep every choice.
    [HarmonyPatch(typeof(Hangar), nameof(Hangar.TrySpawnAircraft))]
    internal static class HelicopterStarts
    {
        static readonly HashSet<string> told = new HashSet<string>();

        static bool Prefix(Hangar __instance, Player player, AircraftDefinition definition, ref Airbase.TrySpawnResult __result)
        {
            if (player != null || !Plugin.OpenHelicopterStarts.Value || !Plugin.IsHeavy(__instance) || !LiftsOff(definition)) return true;
            string where = __instance.parentAirbase ? __instance.parentAirbase.name : "?";
            if (told.Add(definition.jsonKey + where)) Plugin.Log.LogInfo($"AI {definition.jsonKey} at {where}: not placed in the XL hangar, helicopters need open sky");
            __result = default;
            return false;
        }

        // The first pilot flies the aircraft, the game picks its take-off by this type (Pilot.Start)
        static bool LiftsOff(AircraftDefinition definition)
        {
            var aircraft = definition && definition.unitPrefab ? definition.unitPrefab.GetComponent<Aircraft>() : null;
            var pilot = aircraft && aircraft.pilots != null && aircraft.pilots.Length > 0 ? aircraft.pilots[0] : null;
            return pilot && (pilot.pilotType == Pilot.PilotType.Helo || pilot.pilotType == Pilot.PilotType.Tiltwing);
        }
    }
}
