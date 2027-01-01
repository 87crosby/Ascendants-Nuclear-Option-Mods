using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    /// <summary>The nose gear stood on .08 m2 of tyre. Where an AI pilot cut a taxiway corner over the grass at 13 m/s it sank 0.33 m and broke off.
    /// The bogies have .30 m2 (TU160Systems.cs, soft ground note); the nose gear gets the same. On tarmac nothing changes.</summary>
    [HarmonyPatch(typeof(LandingGear), "Awake")]
    internal static class TU160NoseGear
    {
        const float Area = .30f;
        static void Prefix(Aircraft ___aircraft, bool ___steering, ref float ___contactArea)
        {
            if (___steering && ___aircraft && ___aircraft.definition && ___aircraft.definition.jsonKey == "TU160") ___contactArea = Mathf.Max(___contactArea, Area);
        }
    }
}
