using System;
using HarmonyLib;
using UnityEngine;

namespace J35Runtime
{
    // A hangar tracks its most recent spawn. An unrelated aircraft, vehicle
    // or wreck can still occupy the same spot. Refuse only this choice so the
    // normal airbase loop can try the next compatible bay.
    [HarmonyPatch(typeof(Hangar), nameof(Hangar.CanSpawnAircraft))]
    internal static class J35Hangar
    {
        // Bounds in J35 root metres, verified against the generated hulls
        // and the native wheel casts by Source/check_hangar.py.
        readonly struct Region
        {
            internal readonly Vector3 center, half;
            internal Region(float x0, float x1, float y0, float y1, float z0, float z1)
            {
                var lo = new Vector3(x0, y0, z0);
                var hi = new Vector3(x1, y1, z1);
                center = (lo + hi) * .5f;
                half = (hi - lo) * .5f;
            }

            internal bool Occupied(Vector3 root, Quaternion rotation, int mask)
            {
                return Physics.CheckBox(root + rotation * center, half, rotation, mask, QueryTriggerInteraction.Ignore);
            }
        }

        static readonly Region Envelope = new Region(-6.82f,6.82f,-1.38f,2.83f,-9.26f,9.26f);
        static readonly Region[] Regions =
        {
            new Region(-1.10f,1.10f,-.91f,1.41f,-2.25f,6.56f),    // nose and cabin
            new Region(-.86f,.86f,-.68f,.82f,6.51f,9.23f),         // radome
            new Region(-2.19f,2.19f,-.97f,.70f,-7.02f,4.05f),     // lifting body and nacelles
            new Region(-1.32f,1.32f,-.65f,.55f,-8.52f,-6.93f),   // exhausts
            new Region(-3.97f,3.97f,-.18f,.33f,-4.39f,.59f),     // wing roots
            new Region(-6.79f,6.79f,-.23f,.18f,-4.68f,-1.00f),   // wing tips
            new Region(-4.52f,4.52f,-.10f,.23f,-5.29f,-4.02f),   // flaperons
            new Region(-2.24f,2.24f,-.05f,.33f,-9.23f,-3.01f),   // tail booms
            new Region(-4.62f,4.62f,-.17f,.22f,-9.22f,-5.65f),   // stabilators
            new Region(-3.22f,-1.64f,.20f,2.81f,-7.48f,-3.28f),  // fins
            new Region(1.64f,3.22f,.20f,2.81f,-7.48f,-3.28f),
            // Protect the struts above normal suspension travel. The tire
            // contact patches and the pavement underneath stay clear.
            new Region(-.26f,.26f,-1.37f,-.34f,2.65f,3.19f),     // nose gear
            new Region(-2.35f,-1.18f,-1.37f,-.57f,-3.56f,-2.29f),
            new Region(1.18f,2.35f,-1.37f,-.57f,-3.56f,-2.29f)
        };

        [HarmonyPriority(Priority.Last)]
        static void Postfix(Hangar __instance, AircraftDefinition definition, ref bool __result)
        {
            if (!__result || !definition || definition.jsonKey != J35Config.DefinitionKey) return;
            try
            {
                if (!__instance || !__instance.gameObject.scene.IsValid()) return;
                var building = __instance.attachedUnit;
                if (!building || !building.definition) return;
                string key = building.definition.jsonKey;
                if (key != "hangar_med" && key != "hangar_xl") return;
                var spawn = __instance.GetSpawnTransform();
                if (!spawn) return;
                // Same pose as Hangar.SpawnAircraft. Physical layers only.
                int mask = (int)PhysicsLayers.DefaultMask | (int)PhysicsLayers.CockpitAndExternalMask |
                           (int)PhysicsLayers.StaticsMask | (int)PhysicsLayers.ShipsMask;
                var offset = definition.spawnOffset;
                var root = spawn.position + spawn.up * offset.y + spawn.forward * offset.z;
                var rotation = spawn.rotation * Quaternion.Euler(definition.restRotation);
                // The clear path is one allocation-free physics query. No
                // cached occupancy decisions to go stale as vehicles move.
                if (!Envelope.Occupied(root, rotation, mask)) return;
                foreach (var region in Regions)
                {
                    if (!region.Occupied(root, rotation, mask)) continue;
                    __result = false;
                    J35Log.InfoOnce("hangar:occupied:" + key,
                        "An occupied " + key + " bay was skipped. Other compatible bays remain available.");
                    return;
                }
            }
            catch (Exception e)
            {
                J35Log.WarnOnce("hangar:query", "Retaining native hangar eligibility after a query error: " + e);
            }
        }
    }
}
