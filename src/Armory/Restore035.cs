using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace ArmoryRuntime
{
    // The bundle was made for game 0.34.6. Four fields it fills were renamed or added in 0.35, so they load empty. They are set here, before anything clones or changes these prefabs.
    internal static class Restore035
    {
        static readonly Dictionary<string, float> FlareRejection = new Dictionary<string, float>
        {
            ["MI28_Swift"] = 1.75f, ["KA52_IglaV"] = 1.75f, ["MR35_IRMS4"] = 9f, ["STU53_IRMS4"] = 9f, ["J35_Kite"] = 9f, ["SU35_R74"] = 9f, ["MIG31BM_R74"] = 9f
        };

        internal static void Apply(Encyclopedia book, System.Action<string> log)
        {
            var prefabs = new HashSet<GameObject>();
            foreach (var unit in Encyclopedia.Lookup.Values) if (unit && unit.unitPrefab) prefabs.Add(unit.unitPrefab);
            foreach (var mount in Encyclopedia.WeaponLookup.Values)
            {
                if (!mount) continue;
                if (mount.prefab) prefabs.Add(mount.prefab);
                if (mount.info && mount.info.weaponPrefab) prefabs.Add(mount.info.weaponPrefab);
            }

            int seekers = 0, guns = 0, trucks = 0;
            var ground = AccessTools.FieldRefAccess<Gun, GameObject>("impactEffectGround");
            var concrete = AccessTools.FieldRefAccess<Gun, GameObject>("impactEffectConcrete");
            var match = new Dictionary<GameObject, GameObject>();
            var empty = new List<Gun>();
            foreach (var prefab in prefabs)
            {
                foreach (var gun in prefab.GetComponentsInChildren<Gun>(true))
                {
                    if (!ground(gun)) continue;
                    if (concrete(gun)) match[ground(gun)] = concrete(gun); else empty.Add(gun);
                }
                foreach (var seeker in prefab.GetComponentsInChildren<IRSeeker>(true))
                    if (FlareRejection.TryGetValue(prefab.name, out float value) && (float)ArmoryCatalog.IrFlareRej.GetValue(seeker) <= 0f)
                    { ArmoryCatalog.IrFlareRej.SetValue(seeker, value); seekers++; }
                foreach (var rearmer in prefab.GetComponentsInChildren<Rearmer>(true))
                    if (!rearmer.attachedUnit) { rearmer.attachedUnit = rearmer.GetComponentInParent<Unit>(true); trucks++; }
            }
            foreach (var gun in empty.Distinct())
                if (match.TryGetValue(ground(gun), out var effect)) { concrete(gun) = effect; guns++; }

            // Restore responsive terminal authority on legacy Tu-160 cruise missiles and ARAD-150 Bodkin
            // (bundle 0.34.6 values had 6 deg/s maxTurnRate & 0.8 ARM loft, causing ridge/terminal overshoots).
            int tunedCore = 0;
            foreach (var cmKey in new[] { "TU160_ALCM", "TU160_ALCM_DCY", "TU160_LRCM", "TU160_LRCM_N250", "TU160_LACM", "TU160_TSCM" })
            {
                if (!Encyclopedia.Lookup.TryGetValue(cmKey, out var u) || !u || !u.unitPrefab) continue;
                var m = u.unitPrefab.GetComponent<Missile>();
                if (!m) continue;
                if ((float)ArmoryCatalog.MissileGLimit.GetValue(m) > 0f && (float)ArmoryCatalog.MissileGLimit.GetValue(m) < 10f)
                    ArmoryCatalog.MissileGLimit.SetValue(m, 10f);
                if ((float)ArmoryCatalog.MissileMaxTurn.GetValue(m) > 0f && (float)ArmoryCatalog.MissileMaxTurn.GetValue(m) < 18f)
                    ArmoryCatalog.MissileMaxTurn.SetValue(m, 18f);
                tunedCore++;
            }
            if (Encyclopedia.Lookup.TryGetValue("TU160_ARMB", out var bodkinUnit) && bodkinUnit && bodkinUnit.unitPrefab)
            {
                var m = bodkinUnit.unitPrefab.GetComponent<Missile>();
                var arm = bodkinUnit.unitPrefab.GetComponent<ARMSeeker>();
                if (m)
                {
                    ArmoryCatalog.MissileFinArea.SetValue(m, 1.15f);
                    ArmoryCatalog.MissileTorque.SetValue(m, 1.65f);
                }
                if (arm)
                {
                    ArmoryCatalog.ArmLoft.SetValue(arm, 0.25f);
                    ArmoryCatalog.ArmInertialDrift.SetValue(arm, 0.08f);
                }
                tunedCore++;
            }
            foreach (var rvKey in new[] { "TU160_MIRV_SUB", "TU160_MIRV_SUB_N1" })
            {
                if (!Encyclopedia.Lookup.TryGetValue(rvKey, out var rvUnit) || !rvUnit || !rvUnit.unitPrefab) continue;
                var m = rvUnit.unitPrefab.GetComponent<Missile>();
                var opt = rvUnit.unitPrefab.GetComponent<OpticalSeeker>();
                if (m) ArmoryCatalog.MissileFinArea.SetValue(m, 0.24f);
                if (opt)
                {
                    ArmoryCatalog.OptLoft.SetValue(opt, 0.08f);
                    ArmoryCatalog.SetField(opt, "guidanceDelay", 0.6f);
                }
                tunedCore++;
            }

            log("Game 0.35 values restored: " + seekers + " infrared seekers, " + guns + " guns, " + trucks + " rearming units, " + tunedCore + " core Tu-160 missiles tuned.");
            if (seekers != FlareRejection.Count) log("WARNING: " + (FlareRejection.Count - seekers) + " infrared seekers were not found.");
        }
    }
}
