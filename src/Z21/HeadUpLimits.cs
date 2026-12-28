using HarmonyLib;
using NuclearOption.PhysicalHUD;

namespace Z21
{
    // The head-up display comes from the donor, whose rotor turns at 280. Its low rotor speed alarm
    // starts at 260, above the 245 this rotor is governed to, and would sound for the whole flight.
    internal static class HeadUpLimits
    {
        const float DonorRpm = 280f, DonorWarning = 260f, DonorFull = 285f;
        const float Warning = Airframe.MainRpm * DonorWarning / DonorRpm, Full = Airframe.MainRpm * DonorFull / DonorRpm;

        internal static void Patch(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(PhysicalRPMGauge), nameof(PhysicalRPMGauge.Initialize)),
                postfix: new HarmonyMethod(typeof(HeadUpLimits), nameof(Solid)));
            harmony.Patch(AccessTools.Method(typeof(RPMGauge), nameof(RPMGauge.Initialize)),
                postfix: new HarmonyMethod(typeof(HeadUpLimits), nameof(Flat)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Aircraft), "OnStartClient"),
                postfix: new HarmonyMethod(typeof(HeadUpLimits), nameof(OwnScreens)));
        }

        static bool Ours(Aircraft aircraft) => Plugin.Definition && aircraft && aircraft.definition == Plugin.Definition;

        static void Solid(Aircraft aircraft, ref float ___rpmWarningThreshold, ref float ___maxRpm)
        {
            if (!Ours(aircraft)) return;
            ___rpmWarningThreshold = Warning;
            ___maxRpm = Full;
        }

        static void Flat(Aircraft aircraft, ref float ___warningThreshold, ref float ___maxRPM)
        {
            if (!Ours(aircraft)) return;
            ___warningThreshold = Warning;
            ___maxRPM = Full;
        }

        // The cabin has its own screens and no native tactical screen. The game hides the weapon and
        // flare counts of the head-up display when it believes such a screen shows them.
        static void OwnScreens(Aircraft __instance)
        {
            if (Ours(__instance)) AccessTools.PropertySetter(typeof(Aircraft), nameof(Aircraft.HasTacScreen)).Invoke(__instance, new object[] { false });
        }
    }
}
