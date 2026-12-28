// J20MassCenters (contract ruling D9): every J-20 part's centre of mass is its own J20_MassCenter_<key> child frame (MiG-31
// MassProperties pattern, MIG31MassProperties.cs R083). Native mass, fuel, stores, joints, simple-physics aggregation and inertia
// stay native.
//
// Native facts (decompiled Assembly-CSharp, game_api.py, read only):
//   * UnitPart.centerOfMass (protected Transform). Game 0.35: AeroPart.CreateRB places the new body's centre on it, and
//     PartMerger.CalculateMergedProperties reads it for the merged body (SetSimplePhysics, RecalcInertiaTensor at spawn).
//     UnitPart.ModifyMass changes the mass only.
//   * Game 0.35 flies every AI aircraft in simple physics until the camera is within 15 km, and again beyond 22 km, while it is
//     simulated here (Aircraft.CheckRadarAlt). Both modes therefore need the frames.
//   * AeroPart.CreateRB (AeroPart.cs:319-353) gives a part its own Rigidbody (complex physics) and reparents it to the scene root;
//     Aircraft.SetComplexPhysics runs it for every part; SetSimplePhysics merges the parts under the root body.
// Rule (owned J-20 only, local simulation or the never-networked spawn-menu preview; switch [Features] MassCenters, default on):
//   * a part binds the child frame chosen by J20MassCenterLogic.Select (named prefix + part key, else the single prefixed child),
//     found on the part itself (never from a list, so any part count works); key = J20Names.KeyOf(part name) (root -> "BodyMid").
//   * binding: UnitPart.centerOfMass = frame; rb.centerOfMass = rb-local frame position, only when the part has its own body.
//   * the frames are bound before the parts are merged or split and stay bound (up to 0.1.5 they were cleared in simple physics).
//   * one log line per aircraft: "mass centres bound on N of M parts" (+ the parts without a frame).
// The merged centre and inertia in simple physics are the game's own sums over these frames.
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace J20Runtime
{
    public static class J20MassCenters
    {
        public static ConfigEntry<bool> Switch;
        static readonly AccessTools.FieldRef<UnitPart, Transform> CenterOfMass = J20Reflect.Field<UnitPart, Transform>("centerOfMass");
        static readonly HashSet<int> reported = new HashSet<int>();
        static bool initialized;

        /// <summary>Parts bound on the last aircraft pass (telemetry / QA).</summary>
        public static int LastBound { get; private set; }
        public static int LastParts { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = J20Plugin.BindSwitch("Features", "MassCenters", true,
                "Each part's centre of mass is its J20_MassCenter_<part> frame. Disable to use native centres.");
        }

        static bool Owned(Aircraft a)
        {
            if (a == null || !J20Plugin.On(Switch)) return false;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, J20Names.DefinitionKey, StringComparison.Ordinal)) return false;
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
            int k = J20MassCenterLogic.Select(J20Names.KeyOf(part.name), J20Names.MassCenterPrefix, names, out candidates);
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
                if (candidates > 1) J20Log.WarnOnce("masscenter:ambiguous:" + part.name, $"ambiguous mass-centre frames on {part.name} ({candidates}); native centre kept.");
                return false;
            }
            Vector3 v = body.transform.InverseTransformPoint(frame.position);
            if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) || float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z))
            {
                J20Log.WarnOnce("masscenter:nonfinite:" + part.name, $"non-finite mass-centre frame on {part.name}; native centre kept.");
                return false;
            }
            CenterOfMass(part) = frame;
            body.centerOfMass = v;
            return true;
        }

        internal static void ApplyAircraft(Aircraft a)
        {
            if (!Owned(a) || a.simplePhysics || a.partLookup == null) return;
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
                J20Log.Info($"mass centres bound on {bound} of {parts} parts" + (without == null ? "." : "; without a frame: " + string.Join(", ", without) + "."));
        }

        /// <summary>Give every part its frame, whatever the physics mode. Runs before the game merges or splits the parts.</summary>
        internal static void BindFrames(Aircraft a)
        {
            if (a == null || CenterOfMass == null || a.partLookup == null || !J20Plugin.On(Switch) || !J20Plugin.IsOwned(a)) return;
            foreach (var p in a.partLookup)
            {
                if (p == null || p.parentUnit != a) continue;
                var frame = Frame(p, out _);
                if (frame != null) CenterOfMass(p) = frame;
            }
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class J20Patch_MassCentersComplex
    {
        static bool Prepare() { J20MassCenters.EnsureInitialized(); return true; }
        static void Prefix(Aircraft __instance)
        {
            try { J20MassCenters.BindFrames(__instance); }
            catch (Exception e) { J20Log.WarnOnce("masscenter:frames", "mass-centre frames (SetComplexPhysics) failed: " + e.Message); }
        }
        static void Postfix(Aircraft __instance)
        {
            try { J20MassCenters.ApplyAircraft(__instance); }
            catch (Exception e) { J20Log.WarnOnce("masscenter:complex", "mass-centre binding failed; native centres kept: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.CreateRB))]
    static class J20Patch_MassCentersCreateRB
    {
        static void Postfix(AeroPart __instance)
        {
            try { J20MassCenters.ApplyPart(__instance); }
            catch (Exception e) { J20Log.WarnOnce("masscenter:createrb", "mass-centre binding (CreateRB) failed: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class J20Patch_MassCentersInit
    {
        static void Postfix(Unit __instance)
        {
            try { if (__instance is Aircraft a) J20MassCenters.ApplyAircraft(a); }
            catch (Exception e) { J20Log.WarnOnce("masscenter:init", "mass-centre binding (InitializeUnit) failed: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetSimplePhysics))]
    static class J20Patch_MassCentersSimple
    {
        static void Prefix(Aircraft __instance)
        {
            try { J20MassCenters.BindFrames(__instance); }
            catch (Exception e) { J20Log.WarnOnce("masscenter:simple", "mass-centre frames (SetSimplePhysics) failed: " + e.Message); }
        }
    }
}
