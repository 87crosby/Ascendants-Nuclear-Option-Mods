// Current native radar queues detection jobs, then emits onScan before their
// results populate detectedTargets. Defer only the owned MiG-31 UI callback;
// detection, targeting, warnings, camera modes and other aircraft are unchanged.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using NuclearOption.Jobs;
using UnityEngine;

namespace MIG31.Runtime
{
    public sealed class TacticalRadar : MonoBehaviour
    {
        static readonly HashSet<TacticalRadar> Instances = new HashSet<TacticalRadar>();
        static readonly FieldInfo ScreenAircraft = AccessTools.Field(typeof(TacScreen), "aircraft");
        static readonly FieldInfo CockpitAircraft = AccessTools.Field(typeof(Cockpit), "aircraft");
        static readonly FieldInfo CockpitScreen = AccessTools.Field(typeof(Cockpit), "tacScreen");
        static readonly FieldInfo Requests = AccessTools.Field(typeof(DetectorManager), "LoSRequests");
        static readonly MethodInfo Scan = AccessTools.Method(typeof(TacScreen), "TacScreen_OnRadarScan");
        TacScreen screen;
        Cockpit cockpit;
        Aircraft aircraft;
        TargetDetector radar;
        bool ready, pending, replaying, reported;

        internal static bool Owned(Aircraft value) => value && value.definition != null
            && value.definition.jsonKey == "MIG31BM" && value.gameObject.scene.IsValid();

        internal static void Bind(TacScreen value, Aircraft owner, Cockpit cockpit)
        {
            if (!Owned(owner) || !value || !cockpit) return;
            var helper = value.GetComponent<TacticalRadar>();
            if (!helper) helper = value.gameObject.AddComponent<TacticalRadar>();
            helper.Release();
            try
            {
                if (ScreenAircraft == null || CockpitAircraft == null || CockpitScreen == null || Requests == null || Scan == null)
                    throw new MissingMemberException("Native tactical radar fields or callback changed");
                // Aircraft.cockpit is the physical UnitPart. The Initialize
                // argument is its distinct Cockpit UI component, whose native
                // aircraft/tacScreen fields are assigned before this callback.
                if (!owner.cockpit || owner.cockpit.parentUnit != owner || !owner.radar
                    || CockpitAircraft.GetValue(cockpit) as Aircraft != owner
                    || CockpitScreen.GetValue(cockpit) as TacScreen != value
                    || value.transform.parent != cockpit.transform
                    || !cockpit.transform.IsChildOf(owner.cockpit.transform)
                    || ScreenAircraft.GetValue(value) as Aircraft != owner)
                    throw new InvalidOperationException("Owned tactical screen/radar binding is incomplete");
                helper.screen = value; helper.cockpit = cockpit; helper.aircraft = owner; helper.radar = owner.radar;
                helper.ready = true; Instances.Add(helper);
            }
            catch (Exception error) { helper.Fail(error); }
        }

        bool Current() => ready && screen && cockpit && Owned(aircraft) && radar
            && aircraft.radar == radar && aircraft.cockpit && aircraft.cockpit.parentUnit == aircraft
            && cockpit.transform.IsChildOf(aircraft.cockpit.transform) && screen.transform.parent == cockpit.transform
            && CockpitAircraft.GetValue(cockpit) as Aircraft == aircraft
            && CockpitScreen.GetValue(cockpit) as TacScreen == screen
            && ScreenAircraft.GetValue(screen) as Aircraft == aircraft;

        bool Operational() => Current() && screen.isActiveAndEnabled && !aircraft.disabled
            && radar.activated && radar.IsOperational();

        internal bool BeforeScan()
        {
            if (replaying) return true;
            try
            {
                if (!Operational()) { pending = false; return true; }
                pending = true;
                return false;
            }
            catch (Exception error) { Fail(error); return true; }
        }

        internal static void AfterDetectorBatch(DetectorManager manager)
        {
            if (Instances.Count == 0) return;
            // FinishJob removes only its completed prefix. A newer scan can have
            // appended requests during an older batch; never replay until this
            // exact radar has no request left in that actual native queue.
            List<DetectionRequest> remaining = null;
            Exception queueError = null;
            try
            {
                remaining = Requests?.GetValue(manager) as List<DetectionRequest>;
                if (remaining == null) throw new InvalidOperationException("Native detector queue unavailable");
            }
            catch (Exception error) { queueError = error; }
            foreach (var helper in Instances.ToArray())
            {
                if (!helper) { Instances.Remove(helper); continue; }
                if (queueError != null) { helper.Fail(queueError); continue; }
                helper.Flush(remaining);
            }
        }

        void Flush(List<DetectionRequest> remaining)
        {
            if (!pending) return;
            try
            {
                if (!Operational()) { pending = false; return; }
                foreach (var request in remaining) if (request.Detector == radar) return;
                pending = false;
                replaying = true;
                try
                {
                    // Re-enter the original native callback once, after all
                    // queued results. It owns headingAtScan, prefab, parenting,
                    // scale, complete contact loop and the four-second expiry.
                    Scan.Invoke(screen, null);
                }
                finally { replaying = false; }
            }
            catch (Exception error) { Fail(error); }
        }

        internal static Vector3 ProjectContact(Transform frame, Vector3 relativeWorld)
        {
            // Native caller already subtracted aircraft.position. A vector
            // conversion preserves rotation/scale without subtracting it twice.
            // Non-MiG-31 aircraft retain the exact original point operation.
            var owner = frame ? frame.GetComponent<Aircraft>() : null;
            return Owned(owner) ? frame.InverseTransformVector(relativeWorld)
                : frame.InverseTransformPoint(relativeWorld);
        }

        void Fail(Exception error)
        {
            Release();
            if (reported) return;
            reported = true;
            Plugin.Log?.LogError("MiG-31 tactical radar refresh reverted to native timing: " + error);
        }

        internal void Release()
        {
            ready = false; pending = false; replaying = false;
            Instances.Remove(this);
        }

        void OnDisable() { pending = false; }
        void OnDestroy() { Release(); }

        internal static void DisposeAll()
        {
            foreach (var helper in Instances.ToArray())
                if (helper) { helper.Release(); UnityEngine.Object.Destroy(helper); }
            Instances.Clear();
        }
    }

    [HarmonyPatch(typeof(TacScreen), "Initialize")]
    internal static class TacticalRadarInitialize
    {
        static void Postfix(TacScreen __instance, Aircraft aircraft, Cockpit cockpit)
            => TacticalRadar.Bind(__instance, aircraft, cockpit);
    }

    [HarmonyPatch(typeof(TacScreen), "TacScreen_OnRadarScan")]
    internal static class TacticalRadarScan
    {
        static bool Prefix(TacScreen __instance)
        {
            var helper = __instance.GetComponent<TacticalRadar>();
            return !helper || helper.BeforeScan();
        }

        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var original = AccessTools.Method(typeof(Transform), nameof(Transform.InverseTransformPoint), new[] { typeof(Vector3) });
            var replacement = AccessTools.Method(typeof(TacticalRadar), nameof(TacticalRadar.ProjectContact));
            var matches = code.Where(instruction => instruction.Calls(original)).ToArray();
            if (original == null || replacement == null || matches.Length != 1)
                throw new InvalidOperationException("Expected exactly one native radar contact point projection");
            // Same instruction retains labels and exception blocks; only the
            // call target changes, with the same transform/vector stack inputs.
            matches[0].opcode = System.Reflection.Emit.OpCodes.Call;
            matches[0].operand = replacement;
            return code;
        }
    }

    [HarmonyPatch(typeof(DetectorManager), nameof(DetectorManager.FinishJob))]
    internal static class TacticalRadarBatchFinished
    {
        static void Postfix(DetectorManager __instance) => TacticalRadar.AfterDetectorBatch(__instance);
    }

    [HarmonyPatch(typeof(TacScreen), "OnDestroy")]
    internal static class TacticalRadarScreenDestroyed
    {
        static void Prefix(TacScreen __instance)
        {
            var helper = __instance.GetComponent<TacticalRadar>();
            if (helper) helper.Release();
        }
    }

    [HarmonyPatch(typeof(Plugin), "OnDestroy")]
    internal static class TacticalRadarPluginDestroyed
    {
        static void Prefix() => TacticalRadar.DisposeAll();
    }
}
