using HarmonyLib;
using UnityEngine;

namespace MH60X
{
    /// <summary>
    /// The wheels never move, but the native gear state still runs. The HUD markers, the aiming designator, the landing
    /// camera, the weapon safety, the control filter and the computer pilot all read it. The gear key therefore works as
    /// the weapon safety switch of this aircraft.
    ///
    /// The prefix keeps every leg down, sprung and silent in each state. This component ends the Extending and Retracting
    /// states after a fixed time, as the fold animation does on other aircraft. It sits on the aircraft, so the state also
    /// completes with every wheel torn off. Each client completes its own copy, as in the native code.
    /// </summary>
    public sealed class FixedGear : MonoBehaviour
    {
        const float SwitchTime = 2.2f;
        public Aircraft aircraft;
        float left = -1f;
        bool follow;
        LandingGear.GearState target;

        internal static void Patch(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(LandingGear), "LandingGear_OnSetGear", new[] { typeof(Aircraft.OnSetGear) }),
                prefix: new HarmonyMethod(typeof(FixedGear), nameof(StayDown)));

        // The parts that carry the legs hold their drag in every state, so nothing is written to dragArea here.
        static bool StayDown(LandingGear __instance)
        {
            var owner = Fields.Get<Aircraft>(__instance, "aircraft");
            if (!owner || !Plugin.Definition || owner.definition != Plugin.Definition) return true;
            Fields.Set(__instance, "foldAmount", 0f);
            __instance.enabled = true;
            return false;
        }

        void Awake() => aircraft.onSetGear += Switch;
        void OnDestroy() { if (aircraft) aircraft.onSetGear -= Switch; }

        void Switch(Aircraft.OnSetGear e)
        {
            left = -1f;
            if (e.gearState == LandingGear.GearState.Extending) target = LandingGear.GearState.LockedExtended;
            else if (e.gearState == LandingGear.GearState.Retracting) target = LandingGear.GearState.LockedRetracted;
            else
            {
                // The game ignores a request made while the state is still changing. The last request counts here, or a computer
                // pilot that starts in the air would fight with its weapons locked.
                follow = e.gearState != LandingGear.GearState.Uninitialized;
                return;
            }
            left = SwitchTime;
        }

        void Update()
        {
            if (follow)
            {
                follow = false;
                if (aircraft.gearDeployed != (aircraft.gearState == LandingGear.GearState.LockedExtended)) aircraft.SetGear(aircraft.gearDeployed);
            }
            if (left < 0f) return;
            left -= Time.deltaTime;
            if (left < 0f) aircraft.SetGear(target);
        }
    }
}
