using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace BSO1
{
    /// <summary>
    /// A glide bomb let go without a target flies as fast as the aircraft and can float back up into the belly. From the moment the game makes a
    /// round solid, it passes through the aircraft that let it go. Everything else stays solid to it.
    /// </summary>
    internal static class RoundClearance
    {
        static readonly List<Collider> own = new List<Collider>(), round = new List<Collider>();
        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Missile), nameof(Missile.SetTangible)), postfix: new HarmonyMethod(typeof(RoundClearance), nameof(Pass)));
        static void Pass(Missile __instance, bool tangible)
        {
            if (!tangible || !Plugin.Definition || !(__instance.owner is Aircraft a) || !a || a.definition != Plugin.Definition) return;
            __instance.GetComponentsInChildren(true, round);
            foreach (var part in a.partLookup)
            {
                if (!part) continue;
                part.GetComponentsInChildren(true, own);
                foreach (var mine in own)
                    if (mine && !mine.isTrigger)
                        foreach (var its in round) if (its && its != mine) Physics.IgnoreCollision(mine, its);
            }
            own.Clear(); round.Clear();
        }
    }
}
