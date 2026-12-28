using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TridentReach.Runtime
{
    // Some optional cockpit/animation plugins enumerate every MonoBehaviour in
    // the scene to find aircraft, even when none of their own planes are up.
    // Index the same scene objects once and track subsequent awakenings. The
    // plugins still run on their own schedule with fresh, sorted snapshots.
    internal sealed class SceneAircraft : MonoBehaviour
    {
        private static SceneAircraft current;
        private static bool installed;
        private readonly List<Aircraft> known = new List<Aircraft>(64);
        private readonly List<Aircraft> active = new List<Aircraft>(64);
        private bool seeded;

        internal static void Bind(MapSettings map)
        {
            if (current && current.gameObject == map.gameObject) return;
            try
            {
                if (!installed) Install();
                if (!installed) return;
                current = map.gameObject.AddComponent<SceneAircraft>();
                // Include initially inactive pooled objects. Testing activeInHierarchy on
                // every read also handles components being disabled or re-enabled.
                foreach (var aircraft in Object.FindObjectsOfType<Aircraft>(true)) current.Track(aircraft);
                current.seeded = true;
            }
            catch (Exception e)
            {
                current = null;
                Debug.LogWarning("[Trident Reach] Using ordinary aircraft queries: "+e.Message);
            }
        }

        private void OnDestroy()
        {
            if (current == this) current = null;
        }

        private static void Woke(Aircraft __instance)
        {
            if (current) current.Track(__instance);
        }

        private void Track(Aircraft plane)
        {
            if (!plane) return;
            int id = plane.GetInstanceID();
            for (int i=known.Count-1; i>=0; --i)
            {
                var other = known[i];
                if (!other) { known.RemoveAt(i); continue; }
                int k = other.GetInstanceID();
                if (k == id) return;
                if (k < id) { known.Insert(i+1,plane); return; }
            }
            known.Insert(0,plane);
        }

        // No change to the game's unit lists, AI, inventory or aircraft lifecycle.
        // Object.FindObjectsOfType includes disabled components on active objects,
        // excludes DontSave objects and orders the result by signed instance ID.
        internal static Aircraft[] Snapshot()
        {
            if (!current || !current.seeded || !current.isActiveAndEnabled)
                return Object.FindObjectsOfType<Aircraft>();
            var planes = current.known;
            var result = current.active;
            result.Clear();
            for (int i=0; i<planes.Count; ++i)
            {
                var a = planes[i];
                if (!a) { planes.RemoveAt(i--); continue; }
                var go = a.gameObject;
                if (!go.activeInHierarchy) continue;
                // Defer unusual hidden preview instances to Unity's own
                // eligibility rules. Normal flyable instances have no flags.
                if (((a.hideFlags | go.hideFlags) & HideFlags.DontSave) != 0)
                    return Object.FindObjectsOfType<Aircraft>();
                result.Add(a);
            }
            return result.ToArray();
        }

        private static Object[] Typed(Type type) =>
            type == typeof(Aircraft) && current && current.seeded && current.isActiveAndEnabled
                ? Snapshot() : Object.FindObjectsOfType(type);

        private static IEnumerable<CodeInstruction> Lookup(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var op in instructions)
            {
                var m = op.operand as MethodInfo;
                if (op.opcode == OpCodes.Call && m != null && m.DeclaringType == typeof(Object)
                    && m.Name == nameof(Object.FindObjectsOfType))
                {
                    var args = m.GetParameters();
                    if (m.IsGenericMethod && m.ReturnType == typeof(Aircraft[]) && args.Length == 0)
                        op.operand = AccessTools.Method(typeof(SceneAircraft), nameof(Snapshot));
                    else if (!m.IsGenericMethod && args.Length == 1 && args[0].ParameterType == typeof(Type))
                        op.operand = AccessTools.Method(typeof(SceneAircraft), nameof(Typed));
                }
                yield return op;
            }
        }

        private static void Install()
        {
            // Patch only the three recurring lookups, never Unity's global query.
            // Resolve late, after optional content has been loaded. A missing or
            // incompatible plugin must never prevent a mission from opening.
            var targets = new List<MethodInfo>();
            foreach (string key in new[]{"MiG29Instruments.Scanner:Update",
                     "MiG29SMTInstruments.Scanner:Update","PB22Trident.PB22Runtime:Scan"})
            {
                var parts = key.Split(':');
                var type = AccessTools.TypeByName(parts[0]);
                if (type == null) continue;
                var method = AccessTools.DeclaredMethod(type, parts[1], Type.EmptyTypes);
                if (method != null && method.ReturnType == typeof(void)) targets.Add(method);
            }
            if (targets.Count == 0) return;
            var patcher = new Harmony("local.tridentreach.sceneindex");
            try
            {
                patcher.Patch(AccessTools.DeclaredMethod(typeof(Aircraft),"Awake"),
                    prefix:new HarmonyMethod(typeof(SceneAircraft),nameof(Woke)));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Trident Reach] Retaining native aircraft enumeration: "+e.Message);
                return;
            }
            int count = 0;
            foreach (var target in targets)
            {
                try
                {
                    patcher.Patch(target,transpiler:new HarmonyMethod(typeof(SceneAircraft),nameof(Lookup)));
                    ++count;
                }
                catch (Exception e) { Debug.LogWarning("[Trident Reach] Optional index unavailable for "+target+": "+e.Message); }
            }
            installed = true;
            Debug.Log("[Trident Reach] Scene aircraft index for "+count+" optional plugin lookups.");
        }
    }
}
