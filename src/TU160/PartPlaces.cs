using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    /// <summary>Far from the view the game merges an AI aircraft into one body and splits it again when the view comes back. A part that has moved in between
    /// would be fixed in the wrong place by its new joint, inside its neighbour. Before the split every part goes back to its place.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    internal static class TU160PartPlaces
    {
        static void Prefix(Aircraft __instance)
        {
            if (!__instance || !__instance.simplePhysics || !__instance.definition || __instance.definition.jsonKey != "TU160" || __instance.partLookup == null) return;
            try
            {
                int moved = 0; float most = 0f; string worst = "";
                foreach (var part in __instance.partLookup)
                {
                    if (!part || part.gameObject == __instance.gameObject || part.IsDetached()) continue;
                    var place = Traverse.Create(part).Field("attachInfo"); var parent = place.Field("ParentTransform").GetValue<Transform>();
                    if (!parent || part.transform.parent != parent) continue;
                    var at = place.Field("LocalPosition").GetValue<Vector3>(); float off = (part.transform.localPosition - at).magnitude;
                    if (!(off > .005f)) continue;
                    moved++; if (off > most) { most = off; worst = part.name; }
                    part.transform.SetLocalPositionAndRotation(at, place.Field("LocalRotation").GetValue<Quaternion>());
                }
                if (moved > 0) TU160RuntimePlugin.Log?.LogInfo("Tu-160: " + moved + " parts put back in their place before the split into parts, at most " + most.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " m (" + worst + ")");
            }
            catch (System.Exception e) { TU160RuntimePlugin.Log?.LogWarning("Tu-160 part places skipped: " + e.Message); }
        }
    }
}
