// 0.35: AeroPart.CreateJoints builds a sprung hinge instead of a rigid joint for every PartJoint with solverIterations >= 20 (AeroPart.cs, CreateJoints).
// The own aircraft use 24 to 96 passes on rigid joints. While the joints are built the values are held at 19, then they are put back and the body gets the
// passes it had in 0.34.6. Only parts of aircraft with one of the given keys are touched.
// Passes(n, keys): the bodies of these aircraft get at least n solver passes, the centre body included (it owns no joint, so the game leaves it at 6). Without that
// the joints of light aircraft on many bodies swing up in 0.35 until they break at the first seconds of an air start; the same start holds with more passes.
using System;
using System.Collections.Generic;
using HarmonyLib;

internal static class Joints035
{
    static readonly HashSet<string> keys = new HashSet<string>();
    static readonly Dictionary<string, int> passes = new Dictionary<string, int>();
    static bool patched;

    internal static void Passes(int least, params string[] aircraft) { foreach (var k in aircraft) passes[k] = least; }

    internal static void Install(Harmony harmony, params string[] aircraft)
    {
        foreach (var k in aircraft) keys.Add(k);
        if (patched) return;
        patched = true;
        harmony.Patch(AccessTools.Method(typeof(AeroPart), nameof(AeroPart.CreateJoints)),
            prefix: new HarmonyMethod(typeof(Joints035), nameof(Before)), finalizer: new HarmonyMethod(typeof(Joints035), nameof(After)));
    }

    static void Before(AeroPart __instance, out int[] __state)
    {
        __state = null;
        var joints = __instance.Joints;
        var unit = __instance.parentUnit;
        if (joints == null || unit == null || unit.definition == null || !keys.Contains(unit.definition.jsonKey)) return;
        for (int i = 0; i < joints.Length; i++)
        {
            if (joints[i] == null || joints[i].solverIterations < 20) continue;
            if (__state == null) __state = new int[joints.Length];
            __state[i] = joints[i].solverIterations;
            joints[i].solverIterations = 19;
        }
    }

    static Exception After(AeroPart __instance, int[] __state, Exception __exception)
    {
        var unit = __instance.parentUnit;
        if (unit != null && unit.definition != null && passes.TryGetValue(unit.definition.jsonKey ?? "", out int least)) Raise(__instance, least);
        if (__state == null) return __exception;
        var joints = __instance.Joints;
        int most = 0;
        for (int i = 0; i < __state.Length && i < joints.Length; i++)
            if (__state[i] > 0) { joints[i].solverIterations = __state[i]; most = Math.Max(most, __state[i]); }
        if (most > 0 && __instance.rb != null) __instance.rb.solverIterations = Math.Max(most, __instance.rb.solverIterations);
        return __exception;
    }

    static void Raise(AeroPart part, int least)
    {
        if (part.rb != null && part.rb.solverIterations < least) part.rb.solverIterations = least;
        var joints = part.Joints;
        if (joints == null) return;
        for (int i = 0; i < joints.Length; i++)
        {
            var to = joints[i] != null && joints[i].joint ? joints[i].joint.connectedBody : null;
            if (to != null && to.solverIterations < least) to.solverIterations = least;
        }
    }
}
