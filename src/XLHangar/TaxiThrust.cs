using System.Runtime.CompilerServices;
using HarmonyLib;

namespace XLHangar
{
    // In a turn the game allows an AI aircraft 3 m/s and sets the throttle to a tenth of what is missing, so to about 20 %. The heaviest
    // aircraft of the XL hangar creep at 0.7 to 1.1 m/s with that, and after 30 s below 1 m/s the game takes the aircraft for stuck and
    // removes it (HC-77 and HC-74 at 374 t, seen 2026-12-23). For AI aircraft from an XL hangar the throttle rises slowly, up to the
    // game's own taxi limit of 50 %, until they roll at 1.5 to 2 m/s.
    [HarmonyPatch(typeof(AIPilotTaxiState), nameof(AIPilotTaxiState.FixedUpdateState))]
    internal static class TaxiThrust
    {
        sealed class Memory { internal bool Applies; internal float Extra; }
        static readonly ConditionalWeakTable<Aircraft, Memory> Known = new ConditionalWeakTable<Aircraft, Memory>();

        static void Postfix(AIPilotTaxiState __instance, Pilot pilot)
        {
            if (!Plugin.TurnThrust.Value || !pilot || pilot.currentState != __instance) return;
            var aircraft = pilot.aircraft; if (!aircraft || aircraft.rb == null) return;
            if (!Known.TryGetValue(aircraft, out var memory))
                Known.Add(aircraft, memory = new Memory { Applies = aircraft.IsServer && !aircraft.Player && Plugin.IsHeavy(aircraft.NetworkspawningHangar) });
            if (!memory.Applies) return;
            var inputs = aircraft.GetInputs();
            inputs.throttle = TaxiThrustRules.Throttle(inputs.throttle, inputs.brake, aircraft.speed, UnityEngine.Time.fixedDeltaTime, ref memory.Extra);
        }
    }
}
