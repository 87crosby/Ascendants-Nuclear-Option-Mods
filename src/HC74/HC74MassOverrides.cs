// HC74MassOverrides: per-part CoM / inertia overrides from the data config (lane runtime-A2, R3; HC-77 tail-parity request item 5;
// functional.runtime.mass_overrides / view mass_properties.runtime_overrides; config mass.part_overrides; patch #15).
//
// HC-74 dc-1.7 ships 0 active rows (the 5 G7 gear-pod candidates in the design are documentation only, enabled false); HC-77 brings its
// own rows (config re-derive rule, R3-rt-interfaces (b)). Apply (simulating peer, complex physics only; postfix Aircraft.SetComplexPhysics
// at Priority.VeryLow after the integrator's lifecycle postfix, and after UnitPart.ModifyMass on that part, UnitPart.cs:270-277):
//   * rows with apply "complex" / "both": rb.centerOfMass = part-local of com_unity (root frame; part.transform.InverseTransformPoint(
//     root.TransformPoint(v))), rb.inertiaTensor = rb.mass x k^2 per axis (radius_of_gyration_m), inertiaTensorRotation identity;
//   * a native CoM pin (UnitPart.centerOfMass, UnitPart.cs:75) always wins: rows on pinned parts are skipped (logged once);
//   * mass is never overridden (native ModifyMass owns rb.mass).
// The same postfix caches every part's complex-physics CoM for HC74MassFix and re-asserts solverIterations 8 on the two CargoRamp hosts
// (config names.rear_ramp / names.front_ramp; the hinge sets 8 on both bodies, AeroPart.cs:377, :402-403; a later CreateJoints pass
// writes partJoint.solverIterations, AeroPart.cs:370-372).
// Switch: [Features] MassOverrides (default on). Off: rows not applied (a restart restores the collider tensors).
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    public sealed class HC74MassOverrides : HC74Feature
    {
        internal static ConfigEntry<bool> Switch;
        /// <summary>CargoRamp hinge solver iterations (AeroPart.SetHingeJoint default, AeroPart.cs:377).</summary>
        public const int RampSolverIterations = 8;

        internal static void EnsureSwitch()
        {
            if (Switch != null) return;
            Switch = HC74Plugin.BindSwitch("Features", "MassOverrides", true,
                "Apply the data config's per-part CoM / inertia override rows (mass.part_overrides) in complex physics. Off = native part CoM / inertia.");
        }

        readonly HC74MassLogic.Settings settings;
        readonly Dictionary<UnitPart, HC74MassOverrideRow> active = new Dictionary<UnitPart, HC74MassOverrideRow>();

        public HC74MassOverrides(HC74AircraftController owner) : base(owner, "MassOverrides")
        {
            EnsureSwitch();
            settings = HC74MassLogic.Settings.From(owner.Config);
        }

        public int ActiveRowCount => active.Count;
        public int ConfigRowCount => settings.Overrides.Count;
        public int AppliedCount { get; private set; }

        /// <summary>Event-driven (patches), never stepped.</summary>
        public override bool Enabled => HC74Plugin.On(Switch) && owner.Mode == HC74SimMode.Local;

        /// <summary>SetComplexPhysics postfix: cache CoMs, re-assert the ramp solver iterations, apply every complex row.</summary>
        internal void OnComplexPhysics()
        {
            if (Failed) return;
            try
            {
                owner.MassFix?.CacheComplexComs();
                ReassertRampSolver();
                active.Clear();
                if (!Enabled || settings.Overrides.Count == 0) return;
                foreach (var row in settings.Overrides)
                {
                    if (!row.AppliesComplex) continue;
                    var part = owner.Parts.Find(row.Part);
                    if (part == null) { HC74Log.WarnOnce("massov:missing:" + row.Part, $"mass override part '{row.Part}' not found; row skipped."); continue; }
                    if (HC74MassFix.Pin != null && HC74MassFix.Pin(part) != null)
                    { HC74Log.WarnOnce("massov:pin:" + row.Part, $"mass override on '{row.Part}' skipped: the part has a native CoM pin (pins win)."); continue; }
                    active[part] = row;
                    Apply(part, row);
                }
            }
            catch (Exception e) { Fail(e); }
        }

        /// <summary>ModifyMass postfix (complex physics): re-apply the part's row (mass change rescales the inertia).</summary>
        internal void Reapply(UnitPart part)
        {
            if (Failed || !Enabled || part == null) return;
            if (!active.TryGetValue(part, out var row)) return;
            try { Apply(part, row); } catch (Exception e) { Fail(e); }
        }

        void Apply(UnitPart part, HC74MassOverrideRow row)
        {
            var rb = part.rb;
            if (rb == null || rb == Aircraft.rb && Aircraft.simplePhysics) return;
            if (row.ComRoot.HasValue)
                rb.centerOfMass = part.transform.InverseTransformPoint(Aircraft.transform.TransformPoint(row.ComRoot.Value));
            if (row.RadiusOfGyration.HasValue)
            {
                rb.inertiaTensor = HC74MassLogic.Inertia(rb.mass, row.RadiusOfGyration.Value);
                rb.inertiaTensorRotation = Quaternion.identity;
            }
            AppliedCount++;
        }

        void ReassertRampSolver()
        {
            var names = owner.Config?.Names;
            foreach (var n in new[] { names?.RearRamp ?? HC74Names.Ramp, names?.FrontRamp ?? HC74Names.FrontRamp })
            {
                var part = owner.Parts.Find(n);
                if (part == null || part.rb == null || part.rb == Aircraft.rb) continue;
                if (part.rb.solverIterations < RampSolverIterations) part.rb.solverIterations = RampSolverIterations;
                foreach (var j in part.GetComponents<Joint>())
                    if (j != null && j.connectedBody != null && j.connectedBody.solverIterations < RampSolverIterations)
                        j.connectedBody.solverIterations = RampSolverIterations;
            }
        }

        protected override void RestoreNative()
        {
            // complex physics: native tensors come back with the next CreateRB; reset what this feature wrote now
            foreach (var kv in active)
            {
                var rb = kv.Key != null ? kv.Key.rb : null;
                if (rb == null) continue;
                rb.ResetCenterOfMass();
                rb.ResetInertiaTensor();
            }
            active.Clear();
        }

        protected override void ReleaseOnTeardown() => active.Clear();
    }

    /// <summary>#15 Aircraft.SetComplexPhysics() (Aircraft.cs:1348): after the integrator's lifecycle postfix (Priority.Low) has attached
    /// the controller, apply the override rows, cache the part CoMs and re-assert the ramp solver iterations.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class HC74Patch_P15_ComplexPhysicsOverrides
    {
        static bool Prepare() { HC74MassOverrides.EnsureSwitch(); return true; }

        [HarmonyPriority(Priority.VeryLow)]
        static void Postfix(Aircraft __instance)
        {
            try
            {
                if (!HC74Plugin.IsOwned(__instance)) return;
                HC74AircraftController.Get(__instance)?.MassOverrides?.OnComplexPhysics();
            }
            catch (Exception e) { HC74Log.WarnOnce("mass:complex", "complex-physics mass overrides skipped: " + e.Message); }
        }
    }
}
