// One native fire-source update must not damage the same MiG-31 part once
// per convex collision cell. Native projectile, blast and impact paths remain
// untouched; distinct fires and distinct parts retain independent damage.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;

namespace MIG31.Runtime
{
    // BEGIN TESTED FIRE SCOPE
    internal static class FireDamageScope
    {
        internal sealed class Invocation
        {
            internal Invocation parent;
            internal HashSet<int> recipients;
            internal bool closed;
        }
        [ThreadStatic] static Invocation current;

        internal static Invocation Begin()
        {
            var scope = new Invocation { parent = current };
            current = scope;
            return scope;
        }

        internal static void End(Invocation scope)
        {
            if (scope == null || scope.closed) return;
            // Harmony finalizers unwind synchronously, including exceptional
            // and nested fire-source calls. Never leave a time-based immunity.
            current = scope.parent;
            scope.closed = true;
        }

        internal static bool ShouldApply(bool ownedPart, int partID,
            float pierce, float blast, float fire, float impact)
        {
            if (current == null || !ownedPart || fire <= 0f ||
                pierce != 0f || blast != 0f || impact != 0f) return true;
            if (current.recipients == null) current.recipients = new HashSet<int>();
            return current.recipients.Add(partID);
        }
    }
    // END TESTED FIRE SCOPE

    internal static class DamageRouting
    {
        static class Native
        {
            internal static readonly Type Part = AccessTools.TypeByName("AeroPart");
            internal static readonly FieldInfo ParentUnit = AccessTools.Field(Part, "parentUnit");
            internal static readonly FieldInfo Definition = AccessTools.Field(AccessTools.TypeByName("Unit"), "definition");
            internal static readonly FieldInfo Key = AccessTools.Field(AccessTools.TypeByName("UnitDefinition"), "jsonKey");
        }

        static bool OwnedPart(Component part)
        {
            if (!part || !part.gameObject.scene.IsValid() || Native.Part == null ||
                !Native.Part.IsInstanceOfType(part) || Native.ParentUnit == null ||
                Native.Definition == null || Native.Key == null) return false;
            var aircraft = Native.ParentUnit.GetValue(part) as Component;
            if (!aircraft || aircraft.GetType().Name != "Aircraft") return false;
            var definition = Native.Definition.GetValue(aircraft);
            return definition != null && Native.Key.GetValue(definition) as string == "MIG31BM";
        }

        [HarmonyPatch]
        static class NativeFireUpdate
        {
            static MethodBase TargetMethod() =>
                AccessTools.Method(AccessTools.TypeByName("DamageParticles"), "SlowUpdate") ??
                throw new MissingMethodException("DamageParticles.SlowUpdate");
            static void Prefix(out FireDamageScope.Invocation __state) => __state = FireDamageScope.Begin();
            static Exception Finalizer(Exception __exception, FireDamageScope.Invocation __state)
            {
                FireDamageScope.End(__state);
                return __exception;
            }
        }

        [HarmonyPatch]
        static class NativeFuelFireUpdate
        {
            static MethodBase TargetMethod()
            {
                var kickoff = AccessTools.Method(AccessTools.TypeByName("FuelTank"), "FuelTankFire") ??
                    throw new MissingMethodException("FuelTank.FuelTankFire");
                var stateMachine = kickoff.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType;
                if (stateMachine == null || !typeof(IAsyncStateMachine).IsAssignableFrom(stateMachine))
                    throw new MissingMethodException("FuelTank.FuelTankFire async state machine");
                return AccessTools.Method(stateMachine, "MoveNext", Type.EmptyTypes) ??
                    throw new MissingMethodException("FuelTank.FuelTankFire.MoveNext");
            }
            // The native loop applies one tank's fire, then awaits 1000ms.
            // Scope each synchronous MoveNext resume, never the async kickoff
            // lifetime: no state survives suspension and different tanks remain
            // independent even when their continuations run in the same frame.
            static void Prefix(out FireDamageScope.Invocation __state) => __state = FireDamageScope.Begin();
            static Exception Finalizer(Exception __exception, FireDamageScope.Invocation __state)
            {
                FireDamageScope.End(__state);
                return __exception;
            }
        }

        [HarmonyPatch]
        static class NativePartDamage
        {
            static MethodBase TargetMethod() =>
                AccessTools.Method(AccessTools.TypeByName("UnitPart"), "TakeDamage") ??
                throw new MissingMethodException("UnitPart.TakeDamage");
            static bool Prefix(Component __instance, float pierceDamage, float blastDamage,
                float fireDamage, float impactDamage)
            {
                // Test signal shape before native reflection. Only the pure-fire
                // call made inside this particular fire-source update is eligible.
                if (fireDamage <= 0f || pierceDamage != 0f || blastDamage != 0f || impactDamage != 0f) return true;
                return FireDamageScope.ShouldApply(OwnedPart(__instance),
                    __instance ? __instance.GetInstanceID() : 0,
                    pierceDamage, blastDamage, fireDamage, impactDamage);
            }
        }
    }

    // The owned tandem hood renderers eject as separate native Canopy objects,
    // while their closed-pose damage hulls are direct cockpit AeroPart colliders.
    // Remove only those stale hulls after native ejection actually detaches a hood.
    // Closed canopies retain the native direct collider -> IDamageable route.
    internal static class CanopyEjectionCollision
    {
        static readonly string[] Front = { "MIG31_cockpit_Cell7", "MIG31_cockpit_Cell8", "MIG31_cockpit_Cell9" };
        static readonly string[] Rear = { "MIG31_cockpit_Cell13", "MIG31_cockpit_Cell14" };

        static void AfterNativeEjection(Canopy canopy)
        {
            if (!canopy || !canopy.gameObject.scene.IsValid()) return;
            var part = canopy.attachedPart;
            var aircraft = part ? part.parentUnit as Aircraft : null;
            if (!part || !aircraft || !aircraft.definition || aircraft.definition.jsonKey != "MIG31BM") return;
            if (part.name != "MIG31_Part_cockpit" || canopy.ejectionTransform != canopy.transform ||
                canopy.transform.parent != null || !canopy.GetComponent<Rigidbody>() ||
                !canopy.ejectionCollider || !canopy.ejectionCollider.enabled ||
                canopy.ejectionCollider.transform != canopy.transform) return;
            string[] expected;
            if (canopy.name == "MIG31_Canopy_F") expected = Front;
            else if (canopy.name == "MIG31_Canopy_R") expected = Rear;
            else return;

            var direct = part.GetComponents<MeshCollider>();
            // Artifact binding asserts these names against the actual source
            // motion rows and saved hulls. Require an unambiguous graph here.
            var target = new List<MeshCollider>();
            foreach (string name in expected)
            {
                MeshCollider found = null;
                foreach (var collider in direct)
                {
                    if (!collider || !collider.sharedMesh || collider.sharedMesh.name != name) continue;
                    if (found || !collider.convex || collider.isTrigger)
                    {
                        Plugin.Log?.LogError("MiG-31 departed canopy collision binding is ambiguous: " + name);
                        return;
                    }
                    found = collider;
                }
                if (!found)
                {
                    Plugin.Log?.LogError("MiG-31 departed canopy collision binding is absent: " + name);
                    return;
                }
                target.Add(found);
            }
            int changed = 0;
            foreach (var collider in target)
                if (collider.enabled) { collider.enabled = false; changed++; }
            if (changed > 0)
                Plugin.Log?.LogInfo("MiG-31 " + canopy.name + " departed: disabled " + changed + " closed-hood hulls; fixed cockpit hulls retained.");
        }

        [HarmonyPatch]
        static class NativeCanopyEjectionStep
        {
            static FieldInfo stateCanopy;
            static MethodBase TargetMethod()
            {
                var kickoff = AccessTools.Method(typeof(Canopy), "EjectionSequence") ??
                    throw new MissingMethodException("Canopy.EjectionSequence");
                var state = kickoff.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType;
                if (state == null || !state.IsValueType || !typeof(IAsyncStateMachine).IsAssignableFrom(state))
                    throw new MissingMethodException("Canopy.EjectionSequence value-type async state machine");
                stateCanopy = null;
                foreach (var field in state.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    if (field.FieldType == typeof(Canopy))
                    {
                        if (stateCanopy != null) throw new AmbiguousMatchException("Canopy state machine owner");
                        stateCanopy = field;
                    }
                if (stateCanopy == null) throw new MissingFieldException("Canopy state machine owner");
                return AccessTools.Method(state, "MoveNext", Type.EmptyTypes) ??
                    throw new MissingMethodException("Canopy.EjectionSequence.MoveNext");
            }
            // Mono receives the state machine as a managed pointer. Do not
            // pass that pointer as object __instance to a Harmony prefix.
            // Native MoveNext already copies its Canopy owner into local 1
            // before the await/try block. That typed reference survives even
            // if UniTask SetResult clears the pooled state-machine fields.
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
            {
                var code = new List<CodeInstruction>(instructions);
                var body = __originalMethod.GetMethodBody();
                if (body == null || body.LocalVariables.Count != 7 || body.LocalVariables[1].LocalType != typeof(Canopy) ||
                    code.Count < 7 || code[3].opcode != OpCodes.Ldarg_0 || code[4].opcode != OpCodes.Ldfld ||
                    !Equals(code[4].operand, stateCanopy) || code[5].opcode != OpCodes.Stloc_1)
                    throw new InvalidOperationException("Native canopy owner-local capture changed.");
                int returns = 0, ownerStores = 0;
                foreach (var instruction in code)
                {
                    if (instruction.opcode == OpCodes.Ret) returns++;
                    if (instruction.opcode == OpCodes.Stloc_1) ownerStores++;
                }
                var last = code[code.Count - 1];
                if (returns != 1 || ownerStores != 1 || last.opcode != OpCodes.Ret || last.blocks.Count != 0)
                    throw new InvalidOperationException("Native canopy return/control-flow shape changed.");
                var after = AccessTools.Method(typeof(CanopyEjectionCollision), nameof(AfterNativeEjection)) ??
                    throw new MissingMethodException(nameof(AfterNativeEjection));
                var loadOwner = new CodeInstruction(OpCodes.Ldloc_1);
                // All native leave paths target the sole return. Move its
                // labels so suspension, completion and caught-error returns
                // all reach the unchanged actual-departure predicate.
                loadOwner.labels.AddRange(last.labels);
                last.labels.Clear();
                code.Insert(code.Count - 1, loadOwner);
                code.Insert(code.Count - 1, new CodeInstruction(OpCodes.Call, after));
                return code;
            }
        }
    }

}
