using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

namespace XLHangar
{
    /// <summary>
    /// Which hangar spawns what. Airbase.TrySpawnAircraft asks each hangar in priority order and uses the first whose
    /// CanSpawnAircraft is true, and the aircraft menu lists the union of GetAvailableAircraft over the base's hangars.
    /// </summary>
    internal static class HangarRules
    {
        private static readonly AccessTools.FieldRef<Hangar, AircraftDefinition[]> ListedAircraft =
            AccessTools.FieldRefAccess<Hangar, AircraftDefinition[]>("availableAircraft");

        /// <summary>Everything any hangar at this airbase lists, plus the heavy hangar's own list. Uses the raw lists so a
        /// destroyed stock hangar doesn't take its aircraft types away from the heavy hangar.</summary>
        internal static AircraftDefinition[] HeavyList(Hangar heavy)
        {
            var set = new HashSet<AircraftDefinition>(ListedAircraft(heavy) ?? new AircraftDefinition[0]);
            // Aircraft mods extend the native donor after bundles load. Read its current
            // list so a lone mission-editor XL also offers compatible modded aircraft.
            if (Encyclopedia.i != null)
            {
                var donor = Encyclopedia.i.buildings.FirstOrDefault(d => d && d.jsonKey == "hangar_med");
                var h = donor && donor.unitPrefab ? donor.unitPrefab.GetComponent<Hangar>() : null;
                if (h && ListedAircraft(h) != null) set.UnionWith(ListedAircraft(h));
            }
            var airbase = heavy.parentAirbase;
            if (airbase != null)
                foreach (var h in airbase.hangars)
                    if (h != null && h != heavy && !Plugin.IsHeavy(h) && ListedAircraft(h) != null)
                        set.UnionWith(ListedAircraft(h).Where(d => d != null));
            return set.Where(d => d != null && AircraftFit.Fits(d)).ToArray();
        }

        internal static bool AirbaseHasXLHangar(Airbase airbase, AircraftDefinition definition) =>
            airbase != null && AircraftFit.Fits(definition) && airbase.hangars.Any(h => h != null && Plugin.IsHeavy(h) && !h.Disabled && HeavyList(h).Contains(definition));
    }

    [HarmonyPatch(typeof(Hangar), nameof(Hangar.GetAvailableAircraft))]
    internal static class XLHangarList
    {
        private static void Postfix(Hangar __instance, ref AircraftDefinition[] __result)
        {
            if (!Plugin.IsHeavy(__instance) || __instance.attachedUnit.disabled) return;
            __result = HangarRules.HeavyList(__instance);
        }
    }

    [HarmonyPatch(typeof(Hangar), nameof(Hangar.CanSpawnAircraft))]
    internal static class RouteOversize
    {
        private static void Postfix(Hangar __instance, AircraftDefinition definition, ref bool __result)
        {
            if (Plugin.IsHeavy(__instance))
            {
                __result = __instance.Available && HangarRules.HeavyList(__instance).Contains(definition);
                return;
            }
            // A stock hangar the aircraft doesn't fit through: refuse it whenever this airbase has a working heavy
            // hangar. Without one, the old behaviour stays so the aircraft is never unavailable.
            if (__result && Plugin.IsOversize(definition) && HangarRules.AirbaseHasXLHangar(__instance.parentAirbase, definition))
                __result = false;
        }
    }
}
