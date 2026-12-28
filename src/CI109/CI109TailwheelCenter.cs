// CI109TailwheelCenter (L89, 0.1.8): keeps the CI-109 steerable tailwheel centered (0 deg) whenever it is unloaded / airborne.
// Cause (measured in 0.1.8 TestGame run 20261205-114848-ci109-landing-braking):
//   Native LandingGear.FixedUpdate (LandingGear.cs:718-725) steers steeringAngle toward controlInputs.yaw * steeringLock (-30 deg)
//   even while the wheel is off the ground. During coordinated approach / flare (holding ~0.38 right rudder for prop yaw torque), the
//   airborne tailwheel is pre-cocked to -11.4 deg right; at 45 deg/s slew rate it still sits ~11 deg sideways when hitting the runway at
//   51 m/s, causing a +16 deg/s right yaw impulse before it can unwind to 0 deg (~0.25 s later). Centering the unloaded tailwheel mirrors
//   a real taildragger's centering cam / tailwheel lock while leaving 100 % native steering whenever the tailwheel carries weight on wheel.
// CI-109 only, LocalSim, gated by the existing [Features] PropTorqueTrim switch (zero new config entries, zero per-step allocations).
using System;
using HarmonyLib;
using UnityEngine;

namespace CI109Runtime
{
    [HarmonyPatch(typeof(LandingGear), "FixedUpdate")]
    static class CI109Patch_TailwheelCenter
    {
        static readonly AccessTools.FieldRef<LandingGear, Aircraft> AircraftField = CI109Reflect.Field<LandingGear, Aircraft>("aircraft");
        static readonly AccessTools.FieldRef<LandingGear, bool> SteeringField = CI109Reflect.Field<LandingGear, bool>("steering");
        static readonly AccessTools.FieldRef<LandingGear, float> SteeringAngleField = CI109Reflect.Field<LandingGear, float>("steeringAngle");
        static readonly AccessTools.FieldRef<LandingGear, GameObject> UnsprungField = CI109Reflect.Field<LandingGear, GameObject>("unsprung");

        static void Postfix(LandingGear __instance)
        {
            if (__instance == null || AircraftField == null || SteeringField == null || SteeringAngleField == null || UnsprungField == null) return;
            if (!SteeringField(__instance)) return;
            var a = AircraftField(__instance);
            if (a == null || !a.LocalSim) return;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, CI109Names.DefinitionKey, StringComparison.Ordinal)) return;
            if (!CI109Plugin.On(CI109PropTorqueTrim.Switch)) return;
            if (__instance.WeightOnWheel(CI109Config.PropTorqueTrim.TailWheelWeightOnWheelFraction)) return;
            try
            {
                SteeringAngleField(__instance) = 0f;
                var u = UnsprungField(__instance);
                if (u != null) u.transform.localEulerAngles = Vector3.zero;
            }
            catch (Exception e) { CI109Log.WarnOnce("twcenter:fail", "tailwheel center postfix failed: " + e.Message); }
        }
    }
}
