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
            log("Game 0.35 values restored: " + seekers + " infrared seekers, " + guns + " guns, " + trucks + " rearming units.");
            if (seekers != FlareRejection.Count) log("WARNING: " + (FlareRejection.Count - seekers) + " infrared seekers were not found.");
        }
    }
}
