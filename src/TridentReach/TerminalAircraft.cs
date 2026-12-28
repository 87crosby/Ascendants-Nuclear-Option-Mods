using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace TridentReach.Runtime
{
    // Resolve optional aircraft before the game checks saved-unit prefab IDs.
    // Keep the original scripted names, timers and references in the mission.
    [HarmonyPatch(typeof(MissionManager), nameof(MissionManager.SetMission), new Type[]{typeof(Mission),typeof(bool)})]
    internal static class TerminalOptionalAircraft
    {
        static readonly HashSet<string> flights = new HashSet<string>(StringComparer.Ordinal)
        {
            "BDF Opening Patrol","PALA Opening Patrol","BDF Fleet Patrol","PALA Fleet Patrol",
            "BDF Reserve Flight 1","PALA Reserve Flight 1","BDF Reserve Flight 2","PALA Reserve Flight 2"
        };
        static readonly HashSet<string> optional = new HashSet<string>(StringComparer.Ordinal)
        {
            "SU57","J20","SU35","J35","FB48","FB62","MIG31BM","SU34"
        };

        static void Prefix(Mission mission)
        {
            if (!TridentAircraftRules.IsTerminal(mission) || Encyclopedia.i == null) return;
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var def in Encyclopedia.i.aircraft)
                if (def && def.IsAllowed(mission.missionSettings.allowEventContent)) keys.Add(def.jsonKey);
            ApplyFallbacks(mission, keys);
        }

        internal static void ApplyFallbacks(Mission mission, HashSet<string> keys)
        {
            foreach (var a in mission.aircraft)
            {
                if (!flights.Contains(a.UniqueName) || !optional.Contains(a.type) || keys.Contains(a.type)) continue;
                a.type = a.UniqueName.Contains("Fleet") ? "Multirole1" :
                         a.UniqueName.StartsWith("BDF ", StringComparison.Ordinal) ? "Fighter1" : "SmallFighter1";
                a.savedLoadout = null;
            }
            foreach (var b in mission.buildings)
            {
                string key = b.factoryOptions?.productionType;
                if (key != null && optional.Contains(key) && !keys.Contains(key))
                    b.factoryOptions.productionType = b.UniqueName.StartsWith("BDF ",StringComparison.Ordinal)
                        ? "Fighter1" : "SmallFighter1";
            }
        }
    }

    [HarmonyPatch(typeof(FactionHQ), "OnMissionLoad")]
    internal static class TerminalInventory
    {
        // Use the normal shared inventory. Never refill a depleted entry during play.
        static void Postfix(FactionHQ __instance, Mission mission)
        {
            if (!TridentAircraftRules.IsTerminal(mission)) return;
            foreach (var def in Encyclopedia.i.aircraft)
            {
                if (!def || !def.IsAllowed(mission.missionSettings.allowEventContent) ||
                    __instance.AircraftSupply.ContainsKey(def) ||
                    __instance.restrictedAircraft.Contains(def.jsonKey)) continue;
                __instance.ModifyUnitSupply(def, 8);
            }
        }
    }
}
