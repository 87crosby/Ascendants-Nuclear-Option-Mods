// TU95MassCenters (contract ruling D9): every Tu-95 part's centre of mass is its own TU95_MassCenter_<key> child frame (MiG-31
// MassProperties pattern, MIG31MassProperties.cs R083). Native mass, fuel, stores, joints, simple-physics aggregation and inertia
// stay native.
//
// Native facts (decompiled Assembly-CSharp, game_api.py, read only):
//   * UnitPart.centerOfMass (protected Transform, UnitPart.cs:74-75). UnitPart.ModifyMass (:270-278) writes rb.centerOfMass =
//     centerOfMass.localPosition when it is set and the unit is LocalSim, so fuel burn / store changes keep the bound frame.
//   * AeroPart.CreateRB (AeroPart.cs:319-353) gives a part its own Rigidbody (complex physics) and reparents it to the scene root;
//     Aircraft.SetComplexPhysics runs it for every part; SetSimplePhysics merges the parts under the root body.
// Rule (owned Tu-95 only, local simulation or the never-networked spawn-menu preview; switch [Features] MassCenters, default on):
//   * a part binds the child frame chosen by TU95MassCenterLogic.Select (named prefix + part key, else the single prefixed child),
//     found on the part itself (never from a list, so any part count works); key = TU95Names.KeyOf(part name) (root -> "root").
//   * binding: UnitPart.centerOfMass = frame; rb.centerOfMass = rb-local frame position, only when the part has its own body.
//   * after SetSimplePhysics the bindings are cleared (ModifyMass would otherwise write one part's local centre into the merged body);
//     the next CreateRB / SetComplexPhysics binds them again from the immutable frames.
//   * one log line per aircraft: "mass centres bound on N of M parts" (+ the parts without a frame).
// Not reproduced: D9's simple-physics merged-CoM override (the native aggregate is kept; remote copies only).
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    public static class TU95MassCenters
    {
        public static ConfigEntry<bool> Switch;
        static readonly AccessTools.FieldRef<UnitPart, Transform> CenterOfMass = TU95Reflect.Field<UnitPart, Transform>("centerOfMass");
        static readonly HashSet<int> reported = new HashSet<int>();
        static bool initialized;

        /// <summary>Parts bound on the last aircraft pass (telemetry / QA).</summary>
        public static int LastBound { get; private set; }
        public static int LastParts { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = TU95Plugin.BindSwitch("Features", "MassCenters", true,
                "Tu-95 only (D9): each part's centre of mass is its TU95_MassCenter_<part> frame. Off = native centres (collider centroids).");
        }

        static bool Owned(Aircraft a)
        {
            if (a == null || !TU95Plugin.On(Switch)) return false;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, TU95Names.DefinitionKey, StringComparison.Ordinal)) return false;
            if (!a.gameObject.scene.IsValid()) return false;
            return !a.networked || a.LocalSim;   // preview (never networked) is simulated here too (MiG R081)
        }

        static Transform Frame(UnitPart part, out int candidates)
        {
            candidates = 0;
            var t = part.transform;
            int n = t.childCount;
            if (n == 0) return null;
            var names = new string[n];
            for (int i = 0; i < n; i++) { var c = t.GetChild(i); names[i] = c != null ? c.name : null; }
            int k = TU95MassCenterLogic.Select(TU95Names.KeyOf(part.name), TU95Names.MassCenterPrefix, names, out candidates);
            return k >= 0 ? t.GetChild(k) : null;
        }

        internal static bool ApplyPart(UnitPart part)
        {
            if (part == null || CenterOfMass == null) return false;
            if (!(part.parentUnit is Aircraft a) || !Owned(a)) return false;
            var body = part.rb;
            if (body == null || body.gameObject != part.gameObject) return false;   // merged into the root body: keep native
            var frame = Frame(part, out int candidates);
            if (frame == null)
            {
                if (candidates > 1) TU95Log.WarnOnce("masscenter:ambiguous:" + part.name, $"ambiguous mass-centre frames on {part.name} ({candidates}); native centre kept.");
                return false;
            }
            Vector3 v = body.transform.InverseTransformPoint(frame.position);
            if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z))
            {
                TU95Log.WarnOnce("masscenter:nonfinite:" + part.name, $"non-finite mass-centre frame on {part.name}; native centre kept.");
                return false;
            }
            CenterOfMass(part) = frame;
            body.centerOfMass = v;
            return true;
        }

        internal static void ApplyAircraft(Aircraft a)
        {
            if (!Owned(a) || a.partLookup == null) return;
            if (a.simplePhysics) { BindFrames(a); return; }
            int bound = 0, parts = 0;
            List<string> without = null;
            foreach (var p in a.partLookup)
            {
                if (p == null || p.parentUnit != a) continue;
                if (p.rb == null || p.rb.gameObject != p.gameObject) return;   // transition not complete: never write into a shared body
            }
            foreach (var p in a.partLookup)
            {
                if (p == null || p.parentUnit != a) continue;
                parts++;
                if (ApplyPart(p)) bound++;
                else (without ??= new List<string>()).Add(p.name);
            }
            LastBound = bound; LastParts = parts;
            if (reported.Add(a.GetInstanceID()))
                TU95Log.Info($"mass centres bound on {bound} of {parts} parts" + (without == null ? "." : "; without a frame: " + string.Join(", ", without) + "."));
        }

        /// <summary>Game 0.35: SetSimplePhysics and InitializeUnit merge the parts through PartMerger, which reads UnitPart.CenterOfMass, so the frames are bound before
        /// the merge and stay bound (0.34.6 cleared them after it). Only the part fields; no body is written.</summary>
        internal static void BindFrames(Aircraft a)
        {
            if (CenterOfMass == null || !Owned(a) || a.partLookup == null) return;
            foreach (var p in a.partLookup)
            {
                if (p == null || p.parentUnit != a) continue;
                var frame = Frame(p, out _);
                if (frame != null) CenterOfMass(p) = frame;
            }
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class TU95Patch_MassCentersComplex
    {
        static bool Prepare() { TU95MassCenters.EnsureInitialized(); return true; }
        static void Postfix(Aircraft __instance)
        {
            try { TU95MassCenters.ApplyAircraft(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("masscenter:complex", "mass-centre binding failed; native centres kept: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.CreateRB))]
    static class TU95Patch_MassCentersCreateRB
    {
        static void Postfix(AeroPart __instance)
        {
            try { TU95MassCenters.ApplyPart(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("masscenter:createrb", "mass-centre binding (CreateRB) failed: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class TU95Patch_MassCentersInit
    {
        static void Postfix(Unit __instance)
        {
            try { if (__instance is Aircraft a) TU95MassCenters.ApplyAircraft(a); }
            catch (Exception e) { TU95Log.WarnOnce("masscenter:init", "mass-centre binding (InitializeUnit) failed: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class TU95Patch_MassCentersSimple
    {
        static void Prefix(Aircraft __instance)
        {
            try { TU95MassCenters.BindFrames(__instance); }
            catch (Exception e) { TU95Log.WarnOnce("masscenter:simple", "mass-centre binding (SetSimplePhysics) failed: " + e.Message); }
        }
    }
}
