// HC77MassFix: simple-physics mass / CoM restore, owned aircraft only (lane runtime-A2, R3; functional.runtime.mass_fix; view
// mass_properties.simple_physics_fix; DECISIONS "Runtime fix for the simple-physics mass/CoM quirk, HC77-scoped"; patches #13, #14).
//
// Native quirk: SetSimplePhysics merges every part into the root body (AeroPart.MergeWithParent, AeroPart.cs:515) and sets
// rb.mass = definition.mass, ResetCenterOfMass, ResetInertiaTensor (Aircraft.cs:1366-1374); a later UnitPart.ModifyMass on a merged
// part writes rb.mass = THAT part's mass (UnitPart.cs:273) and, LocalSim only, its pin into the root CoM (:274-276).
// Fix (postfix SetSimplePhysics at Priority.VeryLow, after the integrator's lifecycle postfix; postfix ModifyMass when the part rb is
// the root rb): rb.mass = sum of the attached part masses (fuel / cargo included, UnitPart.mass), rb.centerOfMass = root-local
// mass-weighted CoM with c_i = the part's pin (UnitPart.centerOfMass, UnitPart.cs:75) when it has one, else the part CoM cached at
// the last complex-physics step (HC77MassOverrides caches it), else its collider-bounds centroid [I], or a "simple" / "both" config
// override row (HC77MassLogic). Arithmetic: HC77MassLogic.Combine. Complex-physics ModifyMass: HC77MassOverrides re-applies its row.
// Switch: [Features] MassFix (default on) and config mass.simple_physics_fix.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    public sealed class HC77MassFix : HC77Feature
    {
        internal static ConfigEntry<bool> Switch;
        internal static readonly AccessTools.FieldRef<UnitPart, Transform> Pin = HC77Reflect.Field<UnitPart, Transform>("centerOfMass");

        internal static void EnsureSwitch()
        {
            if (Switch != null) return;
            Switch = HC77Plugin.BindSwitch("Features", "MassFix", true,
                "Simple physics (remote copies, authority loss): keep the merged body's mass = sum of the parts and its CoM at the parts' mass centre (native: definition mass, then one part's mass after any fuel change). Off = native.");
        }

        readonly HC77MassLogic.Settings settings;
        readonly List<HC77MassLogic.PartMass> scratch = new List<HC77MassLogic.PartMass>(96);
        /// <summary>Part -> CoM in the aircraft root frame cached in complex physics (rb.worldCenterOfMass).</summary>
        readonly Dictionary<UnitPart, Vector3> complexCom = new Dictionary<UnitPart, Vector3>();

        public HC77MassFix(HC77AircraftController owner) : base(owner, "MassFix")
        {
            EnsureSwitch();
            settings = HC77MassLogic.Settings.From(owner.Config);
            foreach (var p in settings.Problems) HC77Log.WarnOnce("mass:row:" + p, "mass override ignored: " + p);
        }

        public HC77MassLogic.Settings Settings => settings;
        public float LastMass { get; private set; }
        public Vector3 LastComRoot { get; private set; }
        public int RestoreCount { get; private set; }

        bool On => HC77Plugin.On(Switch) && settings.SimplePhysicsFix;

        /// <summary>Event-driven (patches), never stepped.</summary>
        public override bool Enabled => On && owner.Mode != HC77SimMode.Preview;

        /// <summary>Complex physics: remember every part's CoM in the root frame (used if the aircraft later merges).</summary>
        internal void CacheComplexComs()
        {
            var a = Aircraft;
            if (a == null || a.partLookup == null) return;
            var root = a.transform;
            foreach (var p in a.partLookup)
            {
                if (p == null || p.parentUnit != a || p.rb == null || p.rb == a.rb) continue;
                complexCom[p] = root.InverseTransformPoint(p.rb.worldCenterOfMass);
            }
        }

        /// <summary>Write the restored mass and CoM into the merged root body. False when not applicable.</summary>
        internal bool Restore(string why)
        {
            if (Failed || !On) return false;
            var a = Aircraft;
            if (a == null || !a.simplePhysics || a.rb == null || a.partLookup == null) return false;
            try
            {
                var root = a.transform;
                scratch.Clear();
                foreach (var p in a.partLookup)
                {
                    if (p == null || p.parentUnit != a) continue;
                    Transform pin = Pin != null ? Pin(p) : null;
                    Vector3 native;
                    if (pin != null) native = root.InverseTransformPoint(pin.position);
                    else if (!complexCom.TryGetValue(p, out native)) { native = root.InverseTransformPoint(BoundsCentre(p)); complexCom[p] = native; }
                    var row = RowFor(p);
                    scratch.Add(new HC77MassLogic.PartMass
                    {
                        Mass = p.mass, Detached = p.IsDetached(),
                        Com = HC77MassLogic.SimpleContribution(row, pin != null, native),
                    });
                }
                if (!HC77MassLogic.Combine(scratch, out float m, out Vector3 com)) return false;
                a.rb.mass = m;
                a.rb.centerOfMass = com;   // rb local = root transform local
                LastMass = m; LastComRoot = com; RestoreCount++;
                return true;
            }
            catch (Exception e) { Fail(e); return false; }
        }

        static Vector3 BoundsCentre(UnitPart p)
        {
            var cols = p.GetComponents<Collider>();
            double w = 0; Vector3 sum = Vector3.zero;
            for (int k = 0; k < cols.Length; k++)
            {
                var c = cols[k];
                if (c == null || c.isTrigger) continue;
                var b = c.bounds;
                float v = Mathf.Max(1e-6f, b.size.x * b.size.y * b.size.z);
                sum += b.center * v; w += v;
            }
            return w > 0 ? sum / (float)w : p.transform.position;
        }

        // R4 runtime-B2 (R3-rt review minor, per-tick allocation in P14: FuelTank calls ModifyMass every fuel step, FuelTank.cs:136,
        // :225, :327): the override row per part is cached (UnityEngine.Object.name allocates a string on every read) and the P14
        // reason is a constant.
        readonly Dictionary<UnitPart, HC77MassOverrideRow> rowByPart = new Dictionary<UnitPart, HC77MassOverrideRow>();
        internal const string ModifyMassReason = "ModifyMass";

        HC77MassOverrideRow RowFor(UnitPart p)
        {
            if (!rowByPart.TryGetValue(p, out var row)) rowByPart[p] = row = settings.For(p.gameObject.name);
            return row;
        }

        protected override void RestoreNative()
        {
            // native state = definition mass + reset CoM (Aircraft.cs:1372-1373); only when this feature changed it
            var a = Aircraft;
            if (RestoreCount == 0 || a == null || !a.simplePhysics || a.rb == null || a.definition == null) return;
            a.rb.mass = a.definition.mass;
            a.rb.ResetCenterOfMass();
        }
    }

    /// <summary>#13 Aircraft.SetSimplePhysics() (Aircraft.cs:1366): restore the merged body's mass and CoM.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class HC77Patch_P13_SimplePhysicsMass
    {
        static bool Prepare() { HC77MassFix.EnsureSwitch(); return true; }

        [HarmonyPriority(Priority.VeryLow)]
        static void Postfix(Aircraft __instance)
        {
            try
            {
                if (!HC77Plugin.IsOwned(__instance)) return;
                HC77AircraftController.Get(__instance)?.MassFix?.Restore("SetSimplePhysics");
            }
            catch (Exception e) { HC77Log.WarnOnce("mass:simple", "simple-physics mass restore skipped: " + e.Message); }
        }
    }

    /// <summary>P33 Aircraft.RecalcInertiaTensor() (new in 0.35, called at the end of the spawn in simple physics): it writes the native mass
    /// centre into the root body; the restored one follows at once instead of at the next fuel step.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.RecalcInertiaTensor))]
    static class HC77Patch_P33_RecalcInertia
    {
        static bool Prepare() { HC77MassFix.EnsureSwitch(); return true; }

        [HarmonyPriority(Priority.VeryLow)]
        static void Postfix(Aircraft __instance)
        {
            try
            {
                if (!HC77Plugin.IsOwned(__instance)) return;
                HC77AircraftController.Get(__instance)?.MassFix?.Restore("RecalcInertiaTensor");
            }
            catch (Exception e) { HC77Log.WarnOnce("mass:recalc", "spawn mass restore skipped: " + e.Message); }
        }
    }

    /// <summary>#14 UnitPart.ModifyMass(float) (UnitPart.cs:270): simple physics -> undo the one-part write into the root body; complex
    /// physics -> HC77MassOverrides re-applies that part's row.</summary>
    [HarmonyPatch(typeof(UnitPart), nameof(UnitPart.ModifyMass))]
    static class HC77Patch_P14_ModifyMass
    {
        static bool Prepare() { HC77MassFix.EnsureSwitch(); return true; }

        static void Postfix(UnitPart __instance)
        {
            try
            {
                if (__instance == null || !(__instance.parentUnit is Aircraft a) || !HC77Plugin.IsOwned(a)) return;
                var c = HC77AircraftController.Get(a);
                if (c == null) return;
                if (HC77MassLogic.NeedsSimpleRestore(a.simplePhysics, __instance.rb != null && __instance.rb == a.rb, true))
                    c.MassFix?.Restore(HC77MassFix.ModifyMassReason);
                else if (!a.simplePhysics)
                    c.MassOverrides?.Reapply(__instance);
            }
            catch (Exception e) { HC77Log.WarnOnce("mass:modify", "ModifyMass mass fix skipped: " + e.Message); }
        }
    }
}
