using System;
using HarmonyLib;
using UnityEngine;

namespace AH64E
{
    /// <summary>
    /// The launcher adapter on a wing tip is only fitted when a store hangs there, on the parked aircraft in the menu too.
    /// Hardpoint shows a pylon renderer of its own, but only one: this switches the node with all distance levels.
    /// </summary>
    static class TipRails
    {
        internal const string StationName = "AH64E_Tip_", RailName = "AH64E_TipRail";

        internal static void Patch(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Hardpoint), nameof(Hardpoint.SpawnMount)), postfix: new HarmonyMethod(typeof(TipRails), nameof(Fitted)));
            harmony.Patch(AccessTools.Method(typeof(Hardpoint), nameof(Hardpoint.RemoveMount)), postfix: new HarmonyMethod(typeof(TipRails), nameof(Removed)));
        }

        static void Fitted(Hardpoint __instance, GameObject __result) => Show(__instance, __result);
        static void Removed(Hardpoint __instance) => Show(__instance, false);

        static void Show(Hardpoint point, bool on)
        {
            if (point == null || !point.transform || !point.transform.name.StartsWith(StationName, StringComparison.Ordinal)) return;
            var rail = point.transform.Find(RailName);
            if (rail) rail.gameObject.SetActive(on);
        }
    }
}
