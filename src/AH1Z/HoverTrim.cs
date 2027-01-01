using System;
using HarmonyLib;
using UnityEngine;

namespace AH1Z
{
    /// <summary>
    /// The mast of the AH-1Z leans two degrees forward, so the aircraft hovers with its nose up. The native hover assist wants a
    /// level fuselage. Bias its command by the estimated loaded equilibrium pitch to reduce forward drift.
    /// This takes the command for the hover attitude off its result. Evaluate drift against the Chicane
    /// (Source/QA/flight_estimate.py hover).
    /// </summary>
    static class HoverTrim
    {
        internal const float HoverPitch = 2.25f;

        internal static void Patch(Harmony harmony)
        {
            var assist = AccessTools.Inner(typeof(ControlsFilter), "AutoHover") ?? throw new MissingMemberException("ControlsFilter", "AutoHover");
            harmony.Patch(AccessTools.DeclaredMethod(assist, "Hover"), postfix: new HarmonyMethod(typeof(HoverTrim), nameof(AfterHover)));
        }

        static void AfterHover(ControlInputs inputs, Aircraft aircraft, bool ___Enabled, bool ___Active, float ___sensitivity, PIDFactors ___attitudePIDFactors)
        {
            if (!___Enabled || !___Active || !aircraft || !Plugin.Definition || aircraft.definition != Plugin.Definition) return;
            inputs.pitch = Mathf.Clamp(inputs.pitch - ___attitudePIDFactors.P * ___sensitivity * HoverPitch, -1f, 1f);
        }
    }
}
