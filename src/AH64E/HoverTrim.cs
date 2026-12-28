using System;
using HarmonyLib;
using UnityEngine;

namespace AH64E
{
    /// <summary>
    /// The mast of the AH-64E leans five degrees forward, so the aircraft hovers with its nose up. The native hover assist wants a
    /// level fuselage and only lets go of its stick command at the nose-up angle when the aircraft drifts forward at .8 m/s.
    /// This takes the command for the hover attitude off its result. Forward drift in the model: under .1 m/s, Chicane .5 m/s
    /// (Source/QA/flight_estimate.py hover).
    /// </summary>
    static class HoverTrim
    {
        internal const float HoverPitch = 4.5f;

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
