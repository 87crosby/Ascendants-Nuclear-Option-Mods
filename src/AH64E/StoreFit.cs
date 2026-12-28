using System;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AH64E
{
    /// <summary>
    /// The Grebe pair of the Armory was drawn for jet wings: its missiles stand .13 m off the launcher and their wings reach
    /// .69 m from the pylon. The pylons of the AH-64E are .735 m apart, so the wings would stand in the store on the outer pylon.
    /// Here each missile hangs on its launcher and is turned a quarter, wings upright: .45 m.
    /// Only the picture on this aircraft changes. The shared mount, the launch point and the flying missile stay as they are.
    /// </summary>
    static class StoreFit
    {
        const string View = "Art_GREBE";    // ARMORY_EAST_GREBE
        static bool told;

        internal static void Patch(Harmony harmony) =>
            harmony.Patch(AccessTools.Method(typeof(Hardpoint), nameof(Hardpoint.SpawnMount)),
                postfix: new HarmonyMethod(typeof(StoreFit), nameof(AfterSpawn)));

        static void AfterSpawn(Aircraft aircraft, GameObject __result)
        {
            if (!__result || !Plugin.Definition || !aircraft || aircraft.definition != Plugin.Definition) return;
            try
            {
                foreach (var missile in __result.GetComponentsInChildren<MountedMissile>(true))
                {
                    var view = missile.GetComponentsInChildren<MeshFilter>(true).FirstOrDefault(f => f.name.EndsWith(View, StringComparison.Ordinal));
                    if (!view || !missile.info || !missile.info.weaponPrefab) continue;
                    // The mesh of the flying missile has no fillets towards the launcher. They would point up after the turn.
                    var bare = missile.info.weaponPrefab.GetComponentsInChildren<MeshFilter>(true)
                        .FirstOrDefault(f => f.name.EndsWith(View, StringComparison.Ordinal) && f.sharedMesh);
                    if (!bare) continue;
                    var t = view.transform;
                    view.sharedMesh = bare.sharedMesh;
                    var turn = Quaternion.Euler(0, 0, 90);
                    t.localRotation = turn;
                    // Local -x points to the launcher on both sides. The strake ends 2 mm from it, and the tail fin passes behind it.
                    t.localPosition = new Vector3(-.021f, 0, -.04f) - turn * Vector3.Scale(bare.sharedMesh.bounds.center, new Vector3(t.localScale.x, t.localScale.y, 0));
                }
            }
            catch (Exception ex)
            {
                if (!told) Debug.LogWarning("AH64E stores: " + "Grebe keeps its own fit. " + ex.Message);
                told = true;
            }
        }
    }
}
