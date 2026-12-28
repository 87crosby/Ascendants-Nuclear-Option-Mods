using System.Collections.Generic;
using System.Linq;
using HarmonyLib;

namespace XLHangar
{
    /// <summary>AI aircraft join a runway's take-off list at the airbase they taxi on, but the game signs them off at the airbase that is nearest when they
    /// roll. Where another airfield is nearer (Crosswind and F3 on Trident Reach) the list keeps an aircraft that has left, and everybody behind it
    /// waits at the runway for the rest of the mission. At airbases with an XL hangar an aircraft that is already in the air no longer counts.</summary>
    [HarmonyPatch]
    internal static class TakeoffQueue
    {
        const float InTheAir = 15f;                                        // metres above the ground; the game itself signs an aircraft off at 1 m
        static readonly AccessTools.FieldRef<Airbase.Runway, Queue<Aircraft>> Waiting = AccessTools.FieldRefAccess<Airbase.Runway, Queue<Aircraft>>("takeoffQueue");

        static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(Airbase.Runway), nameof(Airbase.Runway.IsAvailableForTakeoff));
            yield return AccessTools.Method(typeof(Airbase.Runway), nameof(Airbase.Runway.OtherAircraftUsingRunway));      // also asked about crossing runways
        }

        static void Prefix(Airbase.Runway __instance)
        {
            var waiting = Waiting(__instance);
            while (waiting != null && waiting.Count > 0)
            {
                var first = waiting.Peek(); bool gone = !first || first.disabled;
                if (!gone && first.radarAlt < InTheAir) return;
                if (!__instance.airbase || !__instance.airbase.hangars.Any(Plugin.IsHeavy)) return;
                waiting.Dequeue();
                if (!gone) Plugin.Log.LogInfo($"{first.definition.jsonKey} left {__instance.airbase.name} but was still first in line for take-off: taken off the list, {waiting.Count} waiting");
            }
        }
    }
}
