// MiG-owned equivalent of the existing Longbow close-range ECM gate.
// Preserve the original getter so the separately installed Su35 transpiler can compose.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;

namespace MIG31.Runtime.Longbow.ECCM
{
    [HarmonyPatch(typeof(ARHSeeker), "GetRadarReturn")]
    public static class CloseRangeGate
    {
        public static bool IsLongbowKey(string key) => key == "MIG31BM_R37M";

        public static float FilterIntensity(float nativeIntensity, ARHSeeker seeker)
        {
            var missile = seeker.GetComponent<Missile>();
            if (missile != null && missile.definition != null && IsLongbowKey(missile.definition.jsonKey)) return 0f;
            return nativeIntensity;
        }

        // Only filter the input to the existing close-range reacquisition veto.
        // Native radar strength, terrain/range/angle checks and warnings remain intact.
        // This must run before the shared plugin replaces the same getter: it
        // retains our following filter and still owns only its three original keys.
        [HarmonyTranspiler]
        [HarmonyBefore("local.longbow.eccm")]
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = instructions.ToList();
            var source = AccessTools.Method(typeof(IRadarReturn), nameof(IRadarReturn.GetECMIntensity));
            if (list.Count(i => i.Calls(source)) != 1)
                throw new InvalidOperationException("ARHSeeker ECM gate changed: expected exactly one GetECMIntensity call; refusing broad patch.");
            var hook = AccessTools.Method(typeof(CloseRangeGate), nameof(FilterIntensity));
            foreach (var instruction in list)
            {
                yield return instruction;
                if (!instruction.Calls(source)) continue;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, hook);
            }
        }
    }
}
