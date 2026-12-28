// TU95DrumResync (O4, R5 armory lane 2026-12-04): the TU95 copy of the Tu-160 runtime's DrumResyncPatch (Tu-160
// Source/Runtime/TU160Runtime.cs "P2 drum re-sync", read only), keyed on TU95-owned aircraft.
// Why: the Tu-95 bay carries the Armory TU160 L6 drums (TU160_ALCM_bay6 / _DCY / _ASCM / _LACM, U3). Native MountedMissile.Rearm
// resets its rotary drum to identity whenever one round on it is reloaded, and WeaponStation.Rearm reloads the most recently fired
// rounds first, so after a PARTIAL rearm the next round to fire is not at the bottom of the drum (it leaves sideways or up through the
// bay roof). The Tu-160 patch only acts on Tu-160-owned aircraft, so without this copy a TU95 drum stays unsynced (HANDOFF s5).
// Postfix: turn each drum so that its next loaded round sits at the bottom. Loaded rounds always form the tail of the station's firing
// order, so per drum that is the loaded round fired first. Pure angle math in TU95DrumResyncLogic (no Unity types beyond floats).
// No Armory change is needed: the drum prefabs and their rotaryTransform links are the Armory's as shipped. Both patches may be
// installed together: each acts only on its own aircraft, and the rotation is idempotent.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    public static class TU95DrumResyncLogic
    {
        /// <summary>Drum roll (degrees about the rack z axis) that brings a round at rack-local (x, y) to the bottom (-90 deg).</summary>
        public static float RackRollDegrees(float x, float y)
        {
            float phi = (float)(Math.Atan2(y, x) * 180.0 / Math.PI);
            return -(phi + 90f);
        }
    }

    [HarmonyPatch(typeof(WeaponStation), nameof(WeaponStation.Rearm))]
    static class TU95DrumResyncPatch
    {
        static void Postfix(WeaponStation __instance)
        {
            try
            {
                if (__instance == null || __instance.Weapons == null || __instance.Weapons.Count == 0 || !(__instance.Weapons[0] is MountedMissile first)) return;
                if (!(first.attachedUnit is Aircraft a) || !TU95Plugin.IsOwned(a)) return;
                var done = new HashSet<Transform>();
                foreach (var w in __instance.Weapons)
                {
                    if (!(w is MountedMissile mm) || !mm) continue;
                    var rack = Traverse.Create(mm).Field("rotaryTransform").GetValue<Transform>();
                    if (!rack || done.Contains(rack) || mm.GetAmmoLoaded() != 1) continue;
                    done.Add(rack);   // the first loaded round of this drum in firing order
                    var p = mm.transform.parent == rack ? mm.transform.localPosition : rack.InverseTransformPoint(mm.transform.position);
                    rack.localRotation = Quaternion.Euler(0f, 0f, TU95DrumResyncLogic.RackRollDegrees(p.x, p.y));
                }
            }
            catch (Exception e) { TU95Log.WarnOnce("drumresync:" + e.GetType().Name, "drum re-sync skipped: " + e.Message); }
        }
    }
}
