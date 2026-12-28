using System.Runtime.CompilerServices;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace MH47
{
    // Same solution as on the Z-21 of this mod family. The legs never move, so this aircraft has no folding, no fold drag, no fold sound and no
    // gear voice. The native gear state itself stays in use as the arming switch it is for every
    // aircraft: weapon safety, laser designator, target markers, landing camera and the computer
    // pilot all read it. Extended means safe, retracted means armed. The wheels carry load in both.
    internal static class FixedGear
    {
        internal static void Patch(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(LandingGear),"LandingGear_OnSetGear"),
                prefix:new HarmonyMethod(typeof(FixedGear),nameof(Hold)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft),"GearStateChanged"),
                prefix:new HarmonyMethod(typeof(FixedGear),nameof(Switch)));
            harmony.Patch(AccessTools.Method(typeof(GearIndicator),nameof(GearIndicator.Initialize)),
                postfix:new HarmonyMethod(typeof(FixedGear),nameof(Quiet)));
            harmony.Patch(AccessTools.Method(typeof(PhysicalGearIndicator),nameof(PhysicalGearIndicator.Initialize)),
                postfix:new HarmonyMethod(typeof(FixedGear),nameof(QuietSolid)));
            harmony.Patch(AccessTools.Method(typeof(Aircraft),nameof(Aircraft.SetGear),new[]{typeof(bool)}),
                prefix:new HarmonyMethod(typeof(FixedGear),nameof(Once)));
        }

        static bool Ours(Aircraft aircraft) => Plugin.Definition && aircraft && aircraft.definition == Plugin.Definition;

        // Native handling would rotate the leg, change the drag and switch the wheel off.
        static bool Hold(LandingGear __instance, Aircraft ___aircraft)
        {
            if (!Ours(___aircraft)) return true;
            __instance.enabled = true;
            return false;
        }

        // Skip the travel states: nothing has to move before the other end is reached.
        static bool Switch(Aircraft __instance, bool __0)
        {
            if (!Ours(__instance)) return true;
            __instance.SetGear(__0 ? LandingGear.GearState.LockedExtended : LandingGear.GearState.LockedRetracted);
            return false;
        }

        // The radial menu asks for "up if down", then for "down if up". This gear has no travel, so the
        // second question would undo the first one in the same call.
        sealed class Asked { internal int frame = -1; }
        static readonly ConditionalWeakTable<Aircraft,Asked> Last = new ConditionalWeakTable<Aircraft,Asked>();
        static bool Once(Aircraft __instance)
        {
            if (!Ours(__instance)) return true;
            var asked = Last.GetOrCreateValue(__instance);
            if (asked.frame == Time.frameCount) return false;
            asked.frame = Time.frameCount;
            return true;
        }

        static void QuietSolid(Aircraft aircraft, ref float ___speedLimitMps, ref bool ___lowerGearWarning, Behaviour ___lowerGearDisplay) =>
            Quiet(aircraft, ref ___speedLimitMps, ref ___lowerGearWarning, ___lowerGearDisplay);

        // No overspeed or gear-up warning. The icon is left to show the safe state.
        static void Quiet(Aircraft aircraft, ref float ___speedLimit, ref bool ___lowerGearWarning, Behaviour ___lowerGearText)
        {
            if (!Ours(aircraft)) return;
            ___speedLimit = float.MaxValue;
            ___lowerGearWarning = false;
            if (___lowerGearText) ___lowerGearText.enabled = false;
        }
    }

    // A crew does not think about a gear lever on fixed legs. Arm once after each take-off and make
    // safe once after each landing. The gear key still works at any time in between.
    public sealed class ArmingSwitch : MonoBehaviour
    {
        // Standing for three seconds counts as landed, also on the deck of a moving ship.
        const float ArmHeight = 3f, SafeHeight = .35f, ArmDelay = 1f, SafeDelay = 3f;
        public Aircraft aircraft;
        bool flying;
        float held;

        // An aircraft that appears in the air with its weapons on safe has yet to arm them.
        void Start() => flying = aircraft && aircraft.gearState == LandingGear.GearState.LockedRetracted;

        void Update()
        {
            if (!aircraft || aircraft.disabled || !GameManager.IsLocalAircraft(aircraft)) return;
            bool change = flying ? aircraft.radarAlt < SafeHeight : aircraft.radarAlt > ArmHeight;
            held = change ? held + Time.deltaTime : 0f;
            if (held < (flying ? SafeDelay : ArmDelay)) return;
            held = 0f;
            flying = !flying;
            aircraft.SetGear(!flying);
        }
    }
}
