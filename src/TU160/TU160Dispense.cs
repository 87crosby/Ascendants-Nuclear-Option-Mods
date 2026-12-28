// Tu-160 runtime companion, 0.6.0: release timing of the Harrow's native SubmunitionDispenser (Art/_work/v060/lanes/weapon/
// WEAPON-SPEC.md section 3.5). Release timing only: no guidance, seeker or trajectory value is read back or changed.
//
// Native trigger (SubmunitionDispenser.TargetApproachCheck, server, every 1 s): target known to the faction, carrier within
// dispenseDistance (3D) of it, line of sight. On a lofted ballistic arc the 3D distance is no measure of "how far along": a
// short-range shot is closer to its target at launch than three quarters of the way along its 150 km-high arc. So for the
// Harrow keys only:
//   - BallisticMissileGuidance.Initialize postfix: remember the launch-to-target ground distance D0 and set dispenseDistance 0
//     (the native check cannot fire);
//   - TargetApproachCheck prefix: before each native check set dispenseDistance to 0 while the remaining ground distance to the
//     target is above 25 % of D0, and to a distance that always passes (1e7 m) once it is at or below, so the native check
//     (with its own target / line-of-sight conditions) releases the 16 RVs at its next 1-s tick, about 75 % of the way.
// Without this dll the serialized fallback (30 km, 3D) applies.
using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace TU160Runtime
{
    static class TU160Dispense
    {
        internal const float Fraction = 0.25f, Open = 1e7f;
        internal sealed class State { public float launchGround; public bool opened; }
        internal static readonly ConditionalWeakTable<SubmunitionDispenser, State> States = new ConditionalWeakTable<SubmunitionDispenser, State>();
        internal static readonly AccessTools.FieldRef<SubmunitionDispenser, float> DispenseDistance = AccessTools.FieldRefAccess<SubmunitionDispenser, float>("dispenseDistance");
        internal static readonly AccessTools.FieldRef<SubmunitionDispenser, Missile> MissileOf = AccessTools.FieldRefAccess<SubmunitionDispenser, Missile>("missile");
        internal static int warnings;

        internal static bool Harrow(Missile m) => m != null && m.definition != null && (m.definition.jsonKey == "TU160_MIRV" || m.definition.jsonKey == "TU160_MIRV_N1");

        internal static float GroundDistance(Missile m, Unit target)
        {
            Vector3 d = target.GlobalPosition() - m.GlobalPosition(); d.y = 0f;
            return d.magnitude;
        }
    }

    [HarmonyPatch(typeof(BallisticMissileGuidance), nameof(BallisticMissileGuidance.Initialize))]
    static class TU160DispenseLaunch
    {
        static void Postfix(BallisticMissileGuidance __instance)
        {
            try
            {
                var m = __instance.GetComponent<Missile>();
                if (!TU160Dispense.Harrow(m)) return;
                var d = __instance.GetComponent<SubmunitionDispenser>(); if (d == null) return;
                var st = TU160Dispense.States.GetOrCreateValue(d);
                st.launchGround = m.targetID.TryGetUnit(out Unit t) && t != null ? TU160Dispense.GroundDistance(m, t) : 0f;
                TU160Dispense.DispenseDistance(d) = 0f;
            }
            catch (Exception e) { if (TU160Dispense.warnings++ < 3) TU160RuntimePlugin.Log.LogWarning("Tu-160 Harrow release timing skipped: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(SubmunitionDispenser), "TargetApproachCheck")]
    static class TU160DispenseCheck
    {
        static void Prefix(SubmunitionDispenser __instance)
        {
            try
            {
                if (!TU160Dispense.States.TryGetValue(__instance, out var st)) return;
                var m = TU160Dispense.MissileOf(__instance);
                if (m == null || !m.targetID.TryGetUnit(out Unit t) || t == null) return;      // native check returns early too
                float rem = TU160Dispense.GroundDistance(m, t);
                if (st.launchGround <= 0f) st.launchGround = rem;                                // target set after Initialize
                bool open = rem <= TU160Dispense.Fraction * st.launchGround;
                TU160Dispense.DispenseDistance(__instance) = open ? TU160Dispense.Open : 0f;
                if (open && !st.opened)
                {
                    st.opened = true;
                    TU160RuntimePlugin.Log.LogInfo(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Tu-160 Harrow: release window open at {0:F1} of {1:F1} km to go ({2:F3} of the way), altitude {3:F0} m",
                        rem * 0.001f, st.launchGround * 0.001f, 1f - rem / Mathf.Max(st.launchGround, 1f), m.GlobalPosition().y));
                }
            }
            catch (Exception e) { if (TU160Dispense.warnings++ < 3) TU160RuntimePlugin.Log.LogWarning("Tu-160 Harrow release check skipped: " + e.Message); }
        }
    }
}
