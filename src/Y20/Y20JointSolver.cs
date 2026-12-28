// Y20JointSolver (D70b; MC-36 MC36Plugin SetComplexPhysics pattern): applies uniform PhysX PGS solver iteration counts
// (position + velocity) to EVERY rigidbody of a locally simulated Y-20 in complex physics, including the root CentreBody.
//
// Native AeroPart.CreateJoints copies the 96 serialized iterations only to bodies owning a PartJoint.
// Apply the same position count to the root and raise the velocity count for all local bodies.
// Native flex, oscillation and computation cost still require measurement.
//
// Rule: owned Y-20 only, local complex physics (networked && LocalSim && !simplePhysics), switch [Features] JointSolver (default on).
// Runs at Priority.Low (after native CreateJoints; before Y20RootInertia's Priority.VeryLow so root inertia's startup log prints the
// applied root solverIterations / solverVelocityIterations). QA [QA] MassProbe [QA] SolverIterations (> 0) runs at +0.5 s and can
// still override when enabled.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace Y20Runtime
{
    public static class Y20JointSolver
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
            Switch = Y20Plugin.BindSwitch("Features", "JointSolver", true,
                "Y-20 only: apply [Physics] SolverIterations and SolverVelocityIterations to all own part bodies (including the root body) in local complex physics. " +
                "Off = native CreateJoints defaults (root 6/1, joint owners 96/1).");
            PositionIterations = Y20Plugin.BindInt("Physics", "SolverIterations", Y20Config.JointSolver.Default,
                "PhysX position solver iterations applied to every locally simulated Y-20 body (1-255; env Y20_SOLVER overrides).");
            VelocityIterations = Y20Plugin.BindInt("Physics", "SolverVelocityIterations", Y20Config.JointSolver.DefaultVelocity,
                "PhysX velocity solver iterations applied to every locally simulated Y-20 body (1-255; env Y20_SOLVER_VEL overrides).");
        }

        internal static int ResolvePosition(out string source)
        {
            int cfg = PositionIterations != null ? PositionIterations.Value : Y20Config.JointSolver.Default;
            string env = Environment.GetEnvironmentVariable(Y20Config.JointSolver.Env);
            int n = Y20JointSolverLogic.Resolve(cfg, PositionIterations != null, env, Y20Config.JointSolver.Env,
                Y20Config.JointSolver.Default, Y20Config.JointSolver.Min, Y20Config.JointSolver.Max,
                out source, out bool envInvalid, out bool outOfRange);
            if (envInvalid)
                Y20Log.WarnOnce("solver:env", $"{Y20Config.JointSolver.Env}='{env}' is not an integer; using {n} ({source}).");
            if (outOfRange)
                Y20Log.WarnOnce("solver:range", $"solver iterations outside {Y20Config.JointSolver.Min}..{Y20Config.JointSolver.Max}; using {n} (default).");
            return n;
        }

        internal static int ResolveVelocity(out string source)
        {
            int cfg = VelocityIterations != null ? VelocityIterations.Value : Y20Config.JointSolver.DefaultVelocity;
            string env = Environment.GetEnvironmentVariable(Y20Config.JointSolver.EnvVelocity);
            int n = Y20JointSolverLogic.Resolve(cfg, VelocityIterations != null, env, Y20Config.JointSolver.EnvVelocity,
                Y20Config.JointSolver.DefaultVelocity, Y20Config.JointSolver.Min, Y20Config.JointSolver.Max,
                out source, out bool envInvalid, out bool outOfRange);
            if (envInvalid)
                Y20Log.WarnOnce("solver:vel:env", $"{Y20Config.JointSolver.EnvVelocity}='{env}' is not an integer; using {n} ({source}).");
            if (outOfRange)
                Y20Log.WarnOnce("solver:vel:range", $"solver velocity iterations outside {Y20Config.JointSolver.Min}..{Y20Config.JointSolver.Max}; using {n} (default).");
            return n;
        }

        internal static void Apply(Aircraft a)
        {
            EnsureInitialized();
            if (!Y20Plugin.On(Switch) || !Y20Plugin.IsOwned(a)) return;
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
                Y20Log.Info($"joint solver {pos} / {vel} ({posSrc} / {velSrc}) on {bodies} bodies of {Y20Names.DisplayName} #{a.GetInstanceID()}.");
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class Y20Patch_JointSolverComplex
    {
        static bool Prepare() { Y20JointSolver.EnsureInitialized(); return true; }

        [HarmonyPriority(Priority.Low)]
        static void Postfix(Aircraft __instance)
        {
            try { Y20JointSolver.Apply(__instance); }
            catch (Exception e) { Y20Log.WarnOnce("solver:complex", "joint solver (SetComplexPhysics) failed; native iterations kept: " + e.Message); }
        }
    }
}
