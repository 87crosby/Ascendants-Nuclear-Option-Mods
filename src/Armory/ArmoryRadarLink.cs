// Armory 1.8.0 radar link (r180 runtime lane). Native Turret.SearchForRadar (an async UniTask) links a searchForRadar turret
// to the nearest fire control or shared radar of its faction within 300 m, retrying every 10 s. Air-dropped SAM launchers
// land ~1.5 km apart (items released 12 s apart), so a dropped RAM45 (MC36_SAMTurret1) or R9 LR-SAM (MC36_LRSAMLauncher_Unit)
// never reaches the dropped radar container and stays blind. This patch transpiles the compiler-generated MoveNext of
// Turret.<SearchForRadar>d__54 (live Assembly-CSharp BABDD626: exactly two `ldc.r4 300`, #1 for FactionHQ.TryGetFireControl,
// #2 for FactionHQ.TryGetRadar) and replaces each constant with a call to ArmoryRadarLink.Radius(turret, index):
//   - #1 (fire control) stays 300 m for every unit, so a native SAM battery's FireControl nearby never absorbs an armory
//     launcher (RegisterTurret would also overwrite that battery's weaponStation);
//   - #2 (shared radar) becomes ArmoryRadius (8000 m) once either Armory cargo unit is deployed.
//     The native radius applies while stowed and to other units.
// Anything unexpected (method or state machine missing, constant count != 2, any exception) leaves the game native and
// logs one line. FireControl.SearchForRadar (its own 300 m) is not touched: no armory unit carries a FireControl.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx.Logging;
using HarmonyLib;

namespace ArmoryRuntime
{
    internal static class ArmoryRadarLink
    {
        internal const float NativeRadius = 300f;
        // The drop fixture places separately released cargo about 1.5 km apart.
        internal const float ArmoryRadius = 8000f;
        static ManualLogSource log;
        static FieldInfo thisField;
        static AccessTools.FieldRef<Turret, bool> isStowed;
        static int replaced;
        static bool loggedFailure;

        internal static void Install(Harmony harmony, ManualLogSource logger)
        {
            log = logger;
            try
            {
                isStowed = AccessTools.FieldRefAccess<Turret, bool>("stowed");
                var search = AccessTools.Method(typeof(Turret), "SearchForRadar");
                var attr = search == null ? null : search.GetCustomAttribute<AsyncStateMachineAttribute>();
                var machine = attr == null ? null : attr.StateMachineType;
                var moveNext = machine == null ? null : AccessTools.Method(machine, "MoveNext");
                thisField = machine == null ? null : AccessTools.Field(machine, "<>4__this");
                if (moveNext == null || thisField == null || thisField.FieldType != typeof(Turret))
                {
                    log.LogWarning("Armory radar link: Turret.SearchForRadar state machine not found; SAM radar link stays native 300 m");
                    return;
                }
                harmony.Patch(moveNext, transpiler: new HarmonyMethod(typeof(ArmoryRadarLink), nameof(Transpiler)));
                if (replaced == 2)
                {
                    log.LogInfo("Armory radar link: deployed Armory cargo uses a shared radar within " + ArmoryRadius + " m");
                    var registered = AccessTools.DeclaredMethod(typeof(Turret), "RegisterTargetDetector", new[] { typeof(TargetDetector) });
                    if (registered == null) throw new MissingMethodException(typeof(Turret).FullName, "RegisterTargetDetector");
                    harmony.Patch(registered, postfix: new HarmonyMethod(typeof(ArmoryRadarLink), nameof(AfterRegistration)));
                    log.LogInfo("Armory cargo: deployment component lifecycle patch active");
                }
                else log.LogWarning("Armory radar link: found " + replaced + " radius constants instead of 2; left native 300 m");
            }
            catch (Exception e) { log.LogWarning("Armory cargo integration incomplete: " + e.Message); }
        }

        // Rewrites only when exactly two `ldc.r4 300` exist; otherwise returns the original IL unchanged.
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var list = new List<CodeInstruction>(instructions);
            var hits = new List<int>();
            for (int i = 0; i < list.Count; i++)
                if (list[i].opcode == OpCodes.Ldc_R4 && list[i].operand is float f && f == NativeRadius) hits.Add(i);
            replaced = hits.Count;
            if (hits.Count != 2) return list;
            var radius = AccessTools.Method(typeof(ArmoryRadarLink), nameof(Radius));
            for (int h = hits.Count - 1; h >= 0; h--)
            {
                int i = hits[h];
                var first = new CodeInstruction(OpCodes.Ldarg_0);      // ref to the struct state machine
                first.labels.AddRange(list[i].labels);
                first.blocks.AddRange(list[i].blocks);
                list[i] = first;
                list.InsertRange(i + 1, new[]
                {
                    new CodeInstruction(OpCodes.Ldfld, thisField),       // Turret this
                    new CodeInstruction(OpCodes.Ldc_I4, h),              // 0 = TryGetFireControl, 1 = TryGetRadar
                    new CodeInstruction(OpCodes.Call, radius),           // -> float radius
                });
            }
            return list;
        }

        public static float Radius(Turret turret, int which)
        {
            try
            {
                if (which == 1 && turret != null && !isStowed(turret) && IsArmorySam(turret.GetAttachedUnit())) return ArmoryRadius;
            }
            catch (Exception e)
            {
                if (!loggedFailure) { loggedFailure = true; log?.LogWarning("Armory radar link: radius check failed, using 300 m: " + e.Message); }
            }
            return NativeRadius;
        }

        // Unpacking restarts an async native operation. FixedUpdate can put the component to
        // sleep during that gap. Resume its normal Unity updates when registration completes.
        static void AfterRegistration(Turret __instance, bool ___stowed, bool ___disabled, Unit ___target)
        {
            if (__instance.enabled || ___stowed || ___disabled || !___target || ___target.disabled) return;
            Unit owner = __instance.GetAttachedUnit();
            if (IsArmorySam(owner) && owner.LocalSim && !owner.disabled && __instance.gameObject.activeInHierarchy)
                __instance.enabled = true;
        }

        static bool IsArmorySam(Unit unit)
        {
            if (!unit || !unit.definition) return false;
            string key = unit.definition.jsonKey;
            return key == "MC36_SAMTurret1" || key == "MC36_LRSAMLauncher_Unit";
        }
    }
}
