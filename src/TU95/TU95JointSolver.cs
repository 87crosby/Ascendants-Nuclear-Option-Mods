// TU95JointSolver (D70b; MC-36 MC36Plugin SetComplexPhysics pattern): applies uniform PhysX PGS solver iteration counts
// (position + velocity) to EVERY rigidbody of a locally simulated Tu-95 in complex physics, including the root CentreBody.
//
// Why: native AeroPart.CreateJoints (AeroPart.cs:370-373) copies partJoint.solverIterations (32) only to child parts that own
// a PartJoint, leaving the root CentreBody at Unity's default 6 and leaving solverVelocityIterations = 1 on all 57 bodies. On a
// 50 m, 57-part heavy bomber under a 2.5 g sustained turn, PGS residual opened the wing-root and aft-fuselage seams to 26.5 mm
// sustained (gate <= 10.0 mm). Applying [Physics] SolverIterations (default 96, env TU95_SOLVER) and [Physics] SolverVelocityIterations
// (default 8, env TU95_SOLVER_VEL) across all 57 bodies in the SetComplexPhysics postfix closes structural flex without rebuilding
// the prefab or touching any other aircraft.
//
// Rule: owned Tu-95 only, local complex physics (networked && LocalSim && !simplePhysics), switch [Features] JointSolver (default on).
// Runs at Priority.Low (after native CreateJoints; before TU95RootInertia's Priority.VeryLow so root inertia's startup log prints the
// applied root solverIterations / solverVelocityIterations). QA [QA] MassProbe [QA] SolverIterations (> 0) runs at +0.5 s and can
// still override when enabled.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    public static class TU95JointSolver
    {
        public static ConfigEntry<bool> Switch;
        public static ConfigEntry<int> PositionIterations;
        public static ConfigEntry<int> VelocityIterations;
        static bool initialized;
        static readonly HashSet<int> logged = new HashSet<int>();

        public static int LastPositionIterations { get; private set; }
        public static int LastVelocityIterations { get; private set; }
        public static int LastBodyCount { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = TU95Plugin.BindSwitch("Features", "JointSolver", true,
                "Tu-95 only: apply [Physics] SolverIterations and SolverVelocityIterations to all own part bodies (including the root body) in local complex physics. " +
                "Off = native CreateJoints defaults (root 6/1, children 32/1).");
            PositionIterations = TU95Plugin.BindInt("Physics", "SolverIterations", TU95Config.JointSolver.Default,
                "PhysX position solver iterations applied to every locally simulated Tu-95 body (1-255; env TU95_SOLVER overrides).");
            VelocityIterations = TU95Plugin.BindInt("Physics", "SolverVelocityIterations", TU95Config.JointSolver.DefaultVelocity,
                "PhysX velocity solver iterations applied to every locally simulated Tu-95 body (1-255; env TU95_SOLVER_VEL overrides).");
        }

        internal static int ResolvePosition(out string source)
        {
            int cfg = PositionIterations != null ? PositionIterations.Value : TU95Config.JointSolver.Default;
            string env = Environment.GetEnvironmentVariable(TU95Config.JointSolver.Env);
            int n = TU95JointSolverLogic.Resolve(cfg, PositionIterations != null, env, TU95Config.JointSolver.Env,
                TU95Config.JointSolver.Default, TU95Config.JointSolver.Min, TU95Config.JointSolver.Max,
                out source, out bool envInvalid, out bool outOfRange);
            if (envInvalid)
                TU95Log.WarnOnce("solver:env", $"{TU95Config.JointSolver.Env}='{env}' is not an integer; using {n} ({source}).");
            if (outOfRange)
                TU95Log.WarnOnce("solver:range", $"solver iterations outside {TU95Config.JointSolver.Min}..{TU95Config.JointSolver.Max}; using {n} (default).");
            return n;
        }

        internal static int ResolveVelocity(out string source)
        {
            int cfg = VelocityIterations != null ? VelocityIterations.Value : TU95Config.JointSolver.DefaultVelocity;
            string env = Environment.GetEnvironmentVariable(TU95Config.JointSolver.EnvVelocity);
            int n = TU95JointSolverLogic.Resolve(cfg, VelocityIterations != null, env, TU95Config.JointSolver.EnvVelocity,
                TU95Config.JointSolver.DefaultVelocity, TU95Config.JointSolver.Min, TU95Config.JointSolver.Max,
                out source, out bool envInvalid, out bool outOfRange);
            if (envInvalid)
                TU95Log.WarnOnce("solver:vel:env", $"{TU95Config.JointSolver.EnvVelocity}='{env}' is not an integer; using {n} ({source}).");
            if (outOfRange)
                TU95Log.WarnOnce("solver:vel:range", $"solver velocity iterations outside {TU95Config.JointSolver.Min}..{TU95Config.JointSolver.Max}; using {n} (default).");
            return n;
        }

        internal static void Apply(Aircraft a)
        {
            EnsureInitialized();
            if (!TU95Plugin.On(Switch) || !TU95Plugin.IsOwned(a)) return;
            if (!a.networked || !a.LocalSim || a.simplePhysics) return;
            int pos = ResolvePosition(out string posSrc);
            int vel = ResolveVelocity(out string velSrc);
            int bodies = 0;
            var seen = new HashSet<Rigidbody>();
            if (a.rb != null && seen.Add(a.rb))
            {
                a.rb.solverIterations = pos;
                a.rb.solverVelocityIterations = vel;
                bodies++;
            }
            var lookup = a.partLookup;
            if (lookup != null)
            {
                for (int i = 0; i < lookup.Count; i++)
                {
                    var p = lookup[i];
                    if (p == null || p.parentUnit != a || p.rb == null || !seen.Add(p.rb)) continue;
                    p.rb.solverIterations = pos;
                    p.rb.solverVelocityIterations = vel;
                    bodies++;
                }
            }
            LastPositionIterations = pos;
            LastVelocityIterations = vel;
            LastBodyCount = bodies;
            if (logged.Add(a.GetInstanceID()))
                TU95Log.Info($"joint solver {pos} / {vel} ({posSrc} / {velSrc}) on {bodies} bodies of {TU95Names.DisplayName} #{a.GetInstanceID()}.");
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class TU95Patch_JointSolverComplex
    {
        static bool Prepare() { TU95JointSolver.EnsureInitialized(); return true; }

        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { TU95JointSolver.Apply(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("solver:complex", "joint solver (SetComplexPhysics) failed; native iterations kept: " + e.Message); }
        }
    }
}
