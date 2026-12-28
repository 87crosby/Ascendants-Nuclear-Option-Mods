using System;
using HarmonyLib;

namespace OA190Runtime
{
    // Native MoveGear broadcasts a lock to *every* leg when the first leg finishes.
    // A fixed tailwheel (0 degrees, no doors) finishes on the first retract frame,
    // shutting the inner doors while the mains are still folding through them.
    [HarmonyPatch(typeof(LandingGear), "LandingGear_OnSetGear")]
    static class OA190Patch_FixedTailwheel
    {
        static readonly AccessTools.FieldRef<LandingGear, Aircraft> AircraftField = OA190Reflect.Field<LandingGear, Aircraft>("aircraft");
        static readonly AccessTools.FieldRef<LandingGear, float> FoldField = OA190Reflect.Field<LandingGear, float>("foldDegrees");

        [HarmonyPriority(Priority.Low)]
        static bool Prefix(LandingGear __instance, Aircraft.OnSetGear e, bool __runOriginal)
        {
            if (!__runOriginal) return false;
            if (e.gearState != LandingGear.GearState.Extending && e.gearState != LandingGear.GearState.Retracting)
                return true;
            try
            {
                if (__instance == null || AircraftField == null || FoldField == null || FoldField(__instance) != 0f) return true;
                var aircraft = AircraftField(__instance);
                if (!OA190Plugin.IsOwned(aircraft) || __instance.name != OA190Names.TailGear + "_LandingGear" ||
                    aircraft.partLookup == null) return true;

                // Complex physics separates the wing roots from the aircraft. BreakWheel
                // removes a broken hinge from its root. A stowed main is disabled but
                // still receives gear events, so check attachment rather than enabled.
                foreach (var part in aircraft.partLookup)
                {
                    if (part == null || part.parentUnit != aircraft || part.IsDetached()) continue;
                    if (part.name != "OA190_wing_root_L" && part.name != "OA190_wing_root_R") continue;
                    var main = part.GetComponentInChildren<LandingGear>(true);
                    if (main == null || !OA190Names.IsMainGear(main.name) || FoldField(main) == 0f) continue;

                    // Preserve the native transition's contact state. Both locked events
                    // still run in full on the tail, including steering and drag setup.
                    __instance.enabled = true;
                    return false;
                }
                // With both mains gone the tail must still finish the aircraft's command.
            }
            catch (Exception ex)
            {
                OA190Log.WarnOnce("gear:fixed-tail", "Native tailwheel sequence retained: " + ex.Message);
            }
            return true;
        }
    }
}
