// HC77MassOverrides: per-part CoM / inertia overrides from the data config (lane runtime-A2, R3; HC-77 tail-parity request item 5;
// functional.runtime.mass_overrides / view mass_properties.runtime_overrides; config mass.part_overrides; patch #15).
//
// HC-77 dc-1.7 ships 0 active rows (the 5 G7 gear-pod candidates in the design are documentation only, enabled false); HC-77 brings its
// own rows (config re-derive rule, R3-rt-interfaces (b)). Apply (simulating peer, complex physics only; postfix Aircraft.SetComplexPhysics
// at Priority.VeryLow after the integrator's lifecycle postfix, and after UnitPart.ModifyMass on that part, UnitPart.cs:270-277):
//   * rows with apply "complex" / "both": rb.centerOfMass = part-local of com_unity (root frame; part.transform.InverseTransformPoint(
//     root.TransformPoint(v))), rb.inertiaTensor = rb.mass x k^2 per axis (radius_of_gyration_m), inertiaTensorRotation identity;
//   * a native CoM pin (UnitPart.centerOfMass, UnitPart.cs:75) always wins: rows on pinned parts are skipped (logged once);
//   * mass is never overridden (native ModifyMass owns rb.mass).
// The same postfix caches every part's complex-physics CoM for HC77MassFix and gives every body, the two CargoRamp hosts included, at least
// HC77Config.Physics.LeastSolverIterations (0.5.1; the ramps had the hinge's own 8 until 0.5.0: on game 0.35 they broke first).
// HC-77 R3 lane J (DECISIONS L6a-O option (c)): the same postfix then sets each mass.joint_anchors row's FixedJoint anchor /
// connectedAnchor (autoConfigureConnectedAnchor off) at the row's root-frame point, the source aircraft's role pivot, so the joint torque
// and its native rating are measured there while the tail part origins stay inside their own hulls (HC77MassLogic header). It runs after
// AeroPart.CreateJoints (Aircraft.cs:1354-1357) on every complex-physics entry, before the next physics step. AnchoredCount = joints set.
// Switch: [Features] MassOverrides (default on). Off: rows not applied (a restart restores the collider tensors); anchors back at the
// part origins (the native null anchor).
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77MassOverrides : HC77Feature
    {
        internal static ConfigEntry<bool> Switch;
        internal static void EnsureSwitch()
        {
            if (Switch != null) return;
            Switch = HC77Plugin.BindSwitch("Features", "MassOverrides", true,
                "Apply the data config's per-part CoM / inertia override rows (mass.part_overrides) in complex physics. Off = native part CoM / inertia.");
        }

        readonly HC77MassLogic.Settings settings;
        readonly Dictionary<UnitPart, HC77MassOverrideRow> active = new Dictionary<UnitPart, HC77MassOverrideRow>();
        readonly List<FixedJoint> anchored = new List<FixedJoint>();

        public HC77MassOverrides(HC77AircraftController owner) : base(owner, "MassOverrides")
        {
            EnsureSwitch();
            settings = HC77MassLogic.Settings.From(owner.Config);
        }

        public int ActiveRowCount => active.Count;
        public int ConfigRowCount => settings.Overrides.Count;
        public int AppliedCount { get; private set; }
        /// <summary>HC-77 R3 lane J: config joint anchor rows / FixedJoints anchored in the last complex-physics entry.</summary>
        public int AnchorRowCount => settings.JointAnchors.Count;
        public int AnchoredCount { get; private set; }
        /// <summary>HC-77 R4 lane K (R3-4): why the config's mass block came from the DLL's embedded default (stale file), else null.</summary>
        public string TailRowsFallback => owner.Config?.TailRowsFallback;

        /// <summary>Event-driven (patches), never stepped.</summary>
        public override bool Enabled => HC77Plugin.On(Switch) && owner.Mode == HC77SimMode.Local;

        /// <summary>SetComplexPhysics postfix: cache CoMs, raise the solver iterations of every body, apply every complex row.</summary>
        internal void OnComplexPhysics()
        {
            if (Failed) return;
            try
            {
                owner.MassFix?.CacheComplexComs();
                ApplyStructuralSolver();
                active.Clear();
                if (!Enabled) { anchored.Clear(); AnchoredCount = 0; return; }
                foreach (var row in settings.Overrides)
                {
                    if (!row.AppliesComplex) continue;
                    var part = owner.Parts.Find(row.Part);
                    if (part == null) { HC77Log.WarnOnce("massov:missing:" + row.Part, $"mass override part '{row.Part}' not found; row skipped."); continue; }
                    if (HC77MassFix.Pin != null && HC77MassFix.Pin(part) != null)
                    { HC77Log.WarnOnce("massov:pin:" + row.Part, $"mass override on '{row.Part}' skipped: the part has a native CoM pin (pins win)."); continue; }
                    active[part] = row;
                    Apply(part, row);
                }
                ApplyJointAnchors();
            }
            catch (Exception e) { Fail(e); }
        }

        /// <summary>HC-77 R3 lane J (L6a-O option (c)): put each listed tail FixedJoint's anchor / connectedAnchor on the row's root-frame
        /// point. Called from the SetComplexPhysics postfix, after CreateJoints and before the next physics step: both anchors name the
        /// same world point of the current pose, so the joint starts with zero error.</summary>
        void ApplyJointAnchors()
        {
            anchored.Clear();
            AnchoredCount = 0;
            if (settings.JointAnchors.Count == 0) return;
            var root = Aircraft.transform;
            foreach (var row in settings.JointAnchors)
            {
                var part = owner.Parts.FindAero(row.Part);
                if (part == null) { HC77Log.WarnOnce("anchor:missing:" + row.Part, $"joint anchor part '{row.Part}' not found; row skipped."); continue; }
                if (part.rb == null || part.rb == Aircraft.rb) continue;   // merged into the root body: no own joint
                var joints = part.Joints;
                if (joints == null) continue;
                Vector3 w = root.TransformPoint(row.AnchorRoot);
                foreach (var pj in joints)
                {
                    var fj = pj?.joint as FixedJoint;
                    if (fj == null || fj.connectedBody == null) continue;
                    // Braced tail links attach to the body but keep their original load-bearing section as tensor.
                    bool braced = pj.connectedPart != null && pj.connectedPart.gameObject == Aircraft.gameObject && pj.tensor != null && pj.tensor.name == row.ConnectedPart
                        && HC77StructureLogic.Brace(row.Part);
                    if (!braced && row.ConnectedPart != null && pj.connectedPart != null && pj.connectedPart.name != row.ConnectedPart)
                        HC77Log.WarnOnce("anchor:conn:" + row.Part, $"joint anchor row '{row.Part}': connected part '{pj.connectedPart.name}' != '{row.ConnectedPart}' (anchor still set).");
                    fj.autoConfigureConnectedAnchor = false;
                    fj.anchor = part.transform.InverseTransformPoint(w);
                    fj.connectedAnchor = fj.connectedBody.transform.InverseTransformPoint(w);
                    anchored.Add(fj);
                    AnchoredCount++;
                }
            }
            if (AnchoredCount != settings.JointAnchors.Count)
                HC77Log.WarnOnce("anchor:count", $"joint anchors set on {AnchoredCount} FixedJoints for {settings.JointAnchors.Count} rows.");
        }

        void RestoreJointAnchors()
        {
            foreach (var fj in anchored)
            {
                if (fj == null || fj.connectedBody == null) continue;
                Vector3 w = fj.transform.position;   // the part origin = the native null anchor (AeroPart.cs:360-365)
                fj.anchor = Vector3.zero;
                fj.connectedAnchor = fj.connectedBody.transform.InverseTransformPoint(w);
                fj.autoConfigureConnectedAnchor = true;
            }
            anchored.Clear();
            AnchoredCount = 0;
        }

        /// <summary>ModifyMass postfix (complex physics): re-apply the part's row (mass change rescales the inertia).</summary>
        internal void Reapply(UnitPart part)
        {
            if (Failed || !Enabled || part == null) return;
            if (!active.TryGetValue(part, out var row)) return;
            try { Apply(part, row); } catch (Exception e) { Fail(e); }
        }

        void Apply(UnitPart part, HC77MassOverrideRow row)
        {
            var rb = part.rb;
            if (rb == null || rb == Aircraft.rb && Aircraft.simplePhysics) return;
            if (row.ComRoot.HasValue)
                rb.centerOfMass = part.transform.InverseTransformPoint(Aircraft.transform.TransformPoint(row.ComRoot.Value));
            if (row.RadiusOfGyration.HasValue)
            {
                rb.inertiaTensor = HC77MassLogic.Inertia(rb.mass, row.RadiusOfGyration.Value);
                rb.inertiaTensorRotation = Quaternion.identity;
            }
            AppliedCount++;
        }

        void ApplyStructuralSolver()
        {
            int solver = Math.Max(HC77Config.Physics.LeastSolverIterations, HC77DamageVisualLogic.ClampSolverIterations(
                HC77Plugin.PhysicsSolver != null ? HC77Plugin.PhysicsSolver.Value : HC77Config.Physics.DefaultSolverIterations));
            var lookup = Aircraft != null ? Aircraft.partLookup : null;
            if (lookup == null) return;
            for (int i = 0; i < lookup.Count; i++)
            {
                var p = lookup[i];
                if (p != null && p.rb != null && p.rb.solverIterations < solver)
                    p.rb.solverIterations = solver;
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
            RestoreJointAnchors();
        }

        protected override void ReleaseOnTeardown() { active.Clear(); anchored.Clear(); }
    }

    /// <summary>#15 Aircraft.SetComplexPhysics() (Aircraft.cs:1348): after the integrator's lifecycle postfix (Priority.Low) has attached
    /// the controller, apply the override rows, cache the part CoMs and re-assert the ramp solver iterations.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class HC77Patch_P15_ComplexPhysicsOverrides
    {
        static bool Prepare() { HC77MassOverrides.EnsureSwitch(); return true; }

        [HarmonyPriority(Priority.VeryLow)]
        static void Postfix(Aircraft __instance)
        {
            try
            {
                if (!HC77Plugin.IsOwned(__instance)) return;
                HC77AircraftController.Get(__instance)?.MassOverrides?.OnComplexPhysics();
            }
            catch (Exception e) { HC77Log.WarnOnce("mass:complex", "complex-physics mass overrides skipped: " + e.Message); }
        }
    }
}
