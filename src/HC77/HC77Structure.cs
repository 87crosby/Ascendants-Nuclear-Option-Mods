using System;
using System.Collections.Generic;
using HarmonyLib;
using HC77Runtime.Logic;
using UnityEngine;

namespace HC77Runtime
{
    // Only touch the spawned instance. Native CreateJoints builds each connection
    // once, without any prefab changes or per-frame pose adjustments.
    internal static class HC77Structure
    {
        static readonly AccessTools.FieldRef<UnitPart, float> Structural =
            HC77Reflect.Field<UnitPart, float>("structuralThreshold");
        static readonly AccessTools.FieldRef<UnitPart, float> Integrity =
            HC77Reflect.Field<UnitPart, float>("integrityThreshold");
        static readonly AccessTools.FieldRef<CargoRamp, AeroPart> HingeSupport =
            HC77Reflect.Field<CargoRamp, AeroPart>("attachedPart");
        static readonly Dictionary<string, string> Keys = BuildKeys();

        static Dictionary<string, string> BuildKeys()
        {
            var keys = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string k in HC77Names.AllParts) keys.Add(k, k);
            foreach (string k in HC77Names.SplitParts) keys.Add(HC77Names.OwnedPrefix + k, k);
            return keys;
        }

        internal static bool Prepare(Aircraft a)
        {
            if (!a.networked || !a.LocalSim || a.definition.jsonKey != HC77Names.DefinitionKey) return false;
            if (Structural == null || Integrity == null) return false;
            var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
            foreach (var item in a.partLookup)
            {
                if (!(item is AeroPart p) || !p || p.parentUnit != a || p.IsDetached()) continue;
                if (!Keys.TryGetValue(p.gameObject == a.gameObject ? "root" : p.name, out string key)) continue;
                if (parts.ContainsKey(key) || p.GetArmorProperties() == null) return false;
                parts.Add(key, p);
            }
            if (parts.Count != HC77Names.StructuralPartCount)
            {
                // After a partial loss the surviving parts can get fresh bodies. Leave
                // their damage and topology alone, but keep solver precision on re-entry.
                if (parts.TryGetValue("root", out var previous) &&
                    Integrity(previous) == HC77StructureLogic.For("root").Integrity) return true;
                HC77Log.WarnOnce("structure:count", $"Structure left unchanged: expected {HC77Names.StructuralPartCount} attached parts, got {parts.Count}.");
                return false;
            }
            var root = parts["root"];
            // Protect existing physical constraints and refuse unexpected graphs before writing.
            foreach (var entry in parts)
            {
                var links = entry.Value.Joints;
                int count = entry.Key == "root" || entry.Key == "ramp" || entry.Key == "front_ramp" ? 0 : 1;
                if (links == null || links.Length != count || (count == 1 &&
                    (links[0] == null || links[0].joint || !links[0].tensor || links[0].tensor.parentUnit != a ||
                     (links[0].connectedPart != links[0].tensor && links[0].connectedPart != root))))
                {
                    HC77Log.WarnOnce("structure:graph", "Structure left unchanged: unexpected joint at " + entry.Key);
                    return false;
                }
            }
            int braces = 0;
            foreach (var entry in parts)
            {
                var p = entry.Value;
                var profile = HC77StructureLogic.For(entry.Key);
                var armor = p.GetArmorProperties();
                armor.pierceArmor = profile.PierceArmor;
                armor.pierceTolerance = profile.PierceTolerance;
                armor.blastArmor = profile.BlastArmor;
                armor.blastTolerance = profile.BlastTolerance;
                Structural(p) = profile.Structural;
                Integrity(p) = profile.Integrity;
                if (p.Joints.Length == 0) continue;
                var link = p.Joints[0];
                if (HC77StructureLogic.Brace(entry.Key))
                {
                    // Awake subscribed to tensor.onJointBroken. Do not change that subscription.
                    link.connectedPart = root;
                    braces++;
                }
            }
            HC77Log.Info($"Structure {HC77Config.PluginVersion}: {parts.Count} damage profiles, {braces} shortened links, original tensors retained.");
            return true;
        }

        internal static void Finish(Aircraft a)
        {
            // Include the common body and both ramps after native creation (a hinge leaves eight on its two bodies).
            // HC77MassOverrides still honors a higher configured precision.
            foreach (var item in a.partLookup)
            {
                if (!item || item.parentUnit != a || !item.rb || item.IsDetached()) continue;
                if (item.gameObject != a.gameObject &&
                    !Keys.ContainsKey(item.name)) continue;
                SetPrecision(item.rb);
            }
        }

        static void SetPrecision(Rigidbody body)
        {
            body.solverIterations = Math.Max(body.solverIterations, HC77Config.Physics.LeastSolverIterations);
            body.solverVelocityIterations = Math.Max(body.solverVelocityIterations, 4);
        }

        // SetHingeJoint assigns eight position iterations to both bodies. This can
        // run after Finish, undoing the precision on the ramp and its support.
        internal static void OnHinge(Aircraft aircraft, CargoRamp ramp)
        {
            if (!aircraft.networked || !aircraft.LocalSim || aircraft.definition.jsonKey != HC77Names.DefinitionKey ||
                HingeSupport == null) return;
            var keel = HingeSupport(ramp);
            if (!keel || keel.parentUnit != aircraft || !keel.rb || keel.IsDetached()) return;
            Raise(keel.rb);
            var own = ramp.GetComponentInParent<UnitPart>();
            if (own && own.parentUnit == aircraft && own.rb && !own.IsDetached()) Raise(own.rb);
        }

        static void Raise(Rigidbody body)
        {
            SetPrecision(body);
            if (HC77Plugin.PhysicsSolver != null)
                body.solverIterations = Math.Max(body.solverIterations,
                    HC77DamageVisualLogic.ClampSolverIterations(HC77Plugin.PhysicsSolver.Value));
        }
    }
}
