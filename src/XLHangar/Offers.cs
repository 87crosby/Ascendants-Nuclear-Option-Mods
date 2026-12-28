using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace XLHangar
{
    /// <summary>Which aircraft an XL hangar offers, and which ones the other hangars of the base leave to it.
    /// Offered: everything the stock medium and large hangars take (other mods add their aircraft there) and everything any hangar of the
    /// same base lists, as long as it fits through the door.</summary>
    internal static class Offers
    {
        static readonly AccessTools.FieldRef<Hangar, AircraftDefinition[]> Listed = AccessTools.FieldRefAccess<Hangar, AircraftDefinition[]>("availableAircraft");
        sealed class Entry { internal float Until; internal AircraftDefinition[] Aircraft; }
        static readonly Dictionary<Hangar, Entry> known = new Dictionary<Hangar, Entry>();

        internal static AircraftDefinition[] Of(Hangar hall)
        {
            float now = Time.realtimeSinceStartup;
            if (known.TryGetValue(hall, out var entry) && now < entry.Until) return entry.Aircraft;
            if (entry == null)
            {
                foreach (var gone in new List<Hangar>(known.Keys)) if (!gone) known.Remove(gone);       // hangars of earlier missions
                known[hall] = entry = new Entry();
            }
            var found = new List<AircraftDefinition>();
            void Take(Hangar source)
            {
                var list = source ? Listed(source) : null; if (list == null) return;
                foreach (var aircraft in list) if (aircraft && !found.Contains(aircraft) && AircraftFit.Fits(aircraft)) found.Add(aircraft);
            }
            Take(hall); Take(Prefab("hangar_med")); Take(Prefab("hangar_large1"));
            var hangars = hall.parentAirbase ? hall.parentAirbase.hangars : null;
            if (hangars != null) foreach (var other in hangars) if (other != hall) Take(other);
            entry.Aircraft = found.ToArray(); entry.Until = now + 1f;
            return entry.Aircraft;
        }

        static Hangar Prefab(string key) =>
            Encyclopedia.Lookup != null && Encyclopedia.Lookup.TryGetValue(key, out var definition) && definition && definition.unitPrefab ? definition.unitPrefab.GetComponent<Hangar>() : null;

        internal static bool Oversize(AircraftDefinition d) => d.length > 40f || d.width > Plugin.OversizeSpan.Value || d.height > Plugin.OversizeHeight.Value;

        /// <summary>A standing XL hangar at the base of this hangar that takes the aircraft, busy or not.</summary>
        internal static bool HallFor(Hangar small, AircraftDefinition aircraft)
        {
            var hangars = small.parentAirbase ? small.parentAirbase.hangars : null; if (hangars == null) return false;
            foreach (var h in hangars) if (Plugin.IsHeavy(h) && !h.Disabled && System.Array.IndexOf(Of(h), aircraft) >= 0) return true;
            return false;
        }
    }

    [HarmonyPatch(typeof(Hangar), nameof(Hangar.GetAvailableAircraft))]
    internal static class OfferedAircraft
    {
        static void Postfix(Hangar __instance, ref AircraftDefinition[] __result)
        {
            if (Plugin.IsHeavy(__instance) && !__instance.Disabled) __result = Offers.Of(__instance);
        }
    }

    [HarmonyPatch(typeof(Hangar), nameof(Hangar.CanSpawnAircraft))]
    internal static class AcceptedAircraft
    {
        static void Postfix(Hangar __instance, AircraftDefinition definition, ref bool __result)
        {
            if (!definition) return;
            if (Plugin.IsHeavy(__instance)) __result = __instance.Available && System.Array.IndexOf(Offers.Of(__instance), definition) >= 0;
            else if (__result && Offers.Oversize(definition) && Offers.HallFor(__instance, definition)) __result = false;
        }
    }
}
