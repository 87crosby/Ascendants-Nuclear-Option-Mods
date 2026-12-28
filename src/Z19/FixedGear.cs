using System.Reflection;
using HarmonyLib;
using NuclearOption.PhysicalHUD;
using UnityEngine;

namespace Z19
{
    /// <summary>
    /// The wheels of the Z-19 never move, but the native gear state still runs: the weapon safety, the HUD marker, the target
    /// camera and the computer pilot all read it. The gear key therefore works as the weapon safety switch of this aircraft.
    ///
    /// The Harmony prefix keeps each LandingGear down, sprung and silent in every state. The aircraft itself finishes the
    /// Extending and Retracting states after the fold time of the legs, also with every wheel torn off. Airframe.ConfigureGear
    /// sets that time. This component takes a main leg off when the shoulder that carries it is lost.
    /// </summary>
    public sealed class FixedGear : MonoBehaviour
    {
        public Aircraft aircraft;
        public UnitPart shoulderL, shoulderR;
        public LandingGear gearL, gearR;

        static MethodInfo breakWheel;

        internal static void Patch(Harmony harmony)
        {
            breakWheel = AccessTools.DeclaredMethod(typeof(LandingGear), "BreakWheel", System.Type.EmptyTypes);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(LandingGear), "LandingGear_OnSetGear", new[] { typeof(Aircraft.OnSetGear) }),
                prefix: new HarmonyMethod(typeof(FixedGear), nameof(StayDown)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GearIndicator), nameof(GearIndicator.Initialize)),
                postfix: new HarmonyMethod(typeof(FixedGear), nameof(NoGearWarnings)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PhysicalGearIndicator), nameof(PhysicalGearIndicator.Initialize)),
                postfix: new HarmonyMethod(typeof(FixedGear), nameof(NoVisorGearWarnings)));
        }

        // The wheels are always down, so neither "raise" nor "lower" is ever good advice. The icon stays: it shows the safe
        // state of the weapons. The game makes a new indicator for each aircraft the player enters, so nothing is restored.
        static void NoGearWarnings(Aircraft aircraft, ref float ___speedLimit, ref bool ___lowerGearWarning, Behaviour ___lowerGearText)
        {
            if (!aircraft || !Plugin.Definition || aircraft.definition != Plugin.Definition) return;
            ___speedLimit = float.MaxValue;
            ___lowerGearWarning = false;
            if (___lowerGearText) ___lowerGearText.enabled = false;
        }

        // The same indicator in the 3D head-up display.
        static void NoVisorGearWarnings(Aircraft aircraft, ref float ___speedLimitMps, ref bool ___lowerGearWarning, Behaviour ___lowerGearDisplay) =>
            NoGearWarnings(aircraft, ref ___speedLimitMps, ref ___lowerGearWarning, ___lowerGearDisplay);

        // The prefab keeps the drag area of the gear in the parts that carry it (extended = retracted), so nothing is written
        // to dragArea here and drag that damage or stores added stays as it is.
        static bool StayDown(LandingGear __instance)
        {
            var owner = Fields.Get<Aircraft>(__instance, "aircraft");
            if (!owner || !Plugin.Definition || owner.definition != Plugin.Definition) return true;
            Fields.Set(__instance, "foldAmount", 0f);
            __instance.enabled = true;
            return false;
        }

        void Awake()
        {
            // The mains stand on the shoulder bays. The native mount is the body, which carries their spring load.
            shoulderL.OnDetach += LoseLeft;
            shoulderR.OnDetach += LoseRight;
            gearL.onGearBreak += Broken;
            gearR.onGearBreak += Broken;
        }

        void OnDestroy()
        {
            if (shoulderL) shoulderL.OnDetach -= LoseLeft;
            if (shoulderR) shoulderR.OnDetach -= LoseRight;
            if (gearL) gearL.onGearBreak -= Broken;
            if (gearR) gearR.onGearBreak -= Broken;
        }

        void LoseLeft(UnitPart part) => TearOff(ref gearL);
        void LoseRight(UnitPart part) => TearOff(ref gearR);

        // A broken leg lives until the end of the frame, and a shoulder can report its loss twice within that time (first with
        // the cabin, then on its own). A second break would take the wheel mass off again and throw inside the part's own
        // detachment, so a leg is forgotten the moment it breaks, whoever broke it.
        void Broken(LandingGear gear)
        {
            if (ReferenceEquals(gear, gearL)) gearL = null;
            if (ReferenceEquals(gear, gearR)) gearR = null;
        }

        static void TearOff(ref LandingGear gear)
        {
            var leg = gear;
            gear = null;
            if (leg) Break(leg);
        }

        static void Break(LandingGear leg)
        {
            leg.enabled = false;        // no further suspension step on a leg without a mount
            breakWheel.Invoke(leg, null);
        }

        /// <summary>
        /// Attitude and height of the root when all three wheels carry their parked load. Both follow from the design file:
        /// the main wheel centres stand one radius above the ground datum, the ground meets the tail wheel TailGround higher.
        /// </summary>
        internal static float RestPitch =>
            Mathf.Atan2(Dims.TailGround, Dims.WheelL.z - Dims.WheelN.z) * Mathf.Rad2Deg;

        internal static float RestHeight
        {
            get
            {
                float a = RestPitch * Mathf.Deg2Rad;
                return Dims.RootHeight * Mathf.Cos(a) - Dims.WheelL.z * Mathf.Sin(a);
            }
        }
    }
}
