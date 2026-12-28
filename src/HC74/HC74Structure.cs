using System;
using System.Collections.Generic;
using HarmonyLib;
using HC74Runtime.Logic;
using UnityEngine;

namespace HC74Runtime
{
    // Only touch the spawned instance. Native CreateJoints builds each connection
    // once, without any prefab changes or per-frame pose adjustments.
    internal static class HC74Structure
    {
        static readonly HarmonyLib.AccessTools.FieldRef<UnitPart, float> Structural =
            HC74Reflect.Field<UnitPart, float>("structuralThreshold");
        static readonly HarmonyLib.AccessTools.FieldRef<UnitPart, float> Integrity =
            HC74Reflect.Field<UnitPart, float>("integrityThreshold");
        static readonly HashSet<string> Keys = new HashSet<string>(HC74Names.AllParts, StringComparer.Ordinal);

        internal static bool Prepare(Aircraft a)
        {
            if (!a.networked || !a.LocalSim || a.definition.jsonKey != HC74Names.DefinitionKey) return false;
            if (Structural == null || Integrity == null) return false;
            var parts = new Dictionary<string, AeroPart>(StringComparer.Ordinal);
            foreach (var item in a.partLookup)
            {
                if (!(item is AeroPart p) || !p || p.parentUnit != a || p.IsDetached()) continue;
                string key = p.gameObject == a.gameObject ? "root" : p.name;
                if (!Keys.Contains(key)) continue;
                if (parts.ContainsKey(key) || p.GetArmorProperties() == null) return false;
                parts.Add(key, p);
            }
            if (parts.Count != HC74Names.PartCount)
            {
                // After a partial loss the surviving parts can get fresh bodies. Leave
                // their damage and topology alone, but keep solver precision on re-entry.
                if (parts.TryGetValue("root", out var previous) &&
                    Integrity(previous) == HC74StructureLogic.For("root").Integrity) return true;
                HC74Log.WarnOnce("structure:count", $"Structure left unchanged: expected 111 attached parts, got {parts.Count}.");
                return false;
            }
            var root = parts["root"];
            // Protect existing physical constraints and refuse unexpected graphs before writing.
            foreach (var entry in parts)
            {
                var links = entry.Value.Joints;
                int count = entry.Key == "root" || entry.Key == "ramp" || entry.Key == "front_ramp" ? 0 : 1;
                if (links == null || links.Length != count || (count == 1 &&
                    (links[0].joint || !links[0].tensor || links[0].tensor.parentUnit != a ||
                     (links[0].connectedPart != links[0].tensor && links[0].connectedPart != root))))
                {
                    HC74Log.WarnOnce("structure:graph", "Structure left unchanged: unexpected joint at " + entry.Key);
                    return false;
                }
            }
            int braces = 0;
            foreach (var entry in parts)
            {
                var p = entry.Value;
                var profile = HC74StructureLogic.For(entry.Key);
                var armor = p.GetArmorProperties();
                armor.pierceArmor = profile.PierceArmor;
                armor.pierceTolerance = profile.PierceTolerance;
                armor.blastArmor = profile.BlastArmor;
                armor.blastTolerance = profile.BlastTolerance;
                Structural(p) = profile.Structural;
                Integrity(p) = profile.Integrity;
                if (p.Joints.Length == 0) continue;
                var link = p.Joints[0];
                // Very small fairings could break at full health under a momentary load.
                link.breakForce = Math.Max(link.breakForce, 45000f);
                link.breakTorque = Math.Max(link.breakTorque, 45000f);
                if (HC74StructureLogic.Brace(entry.Key))
                {
                    // Awake subscribed to tensor.onJointBroken. Do not change that subscription.
                    link.connectedPart = root;
                    braces++;
                }
            }
            HC74Log.Info($"Structure 0.6.1: {parts.Count} damage profiles, {braces} shortened links, original tensors retained.");
            return true;
        }

        internal static void Finish(Aircraft a)
        {
            // Native CreateJoints misses the jointless root. Run after it creates the bodies.
            foreach (var item in a.partLookup)
            {
                if (!item || item.parentUnit != a || !item.rb || item.IsDetached()) continue;
                if (item.gameObject != a.gameObject && !Keys.Contains(item.name)) continue;
                item.rb.solverIterations = Math.Max(item.rb.solverIterations, 64);
                item.rb.solverVelocityIterations = Math.Max(item.rb.solverVelocityIterations, 4);
            }
        }
    }

    // In the same tick, native ApplyDamage can rescale a dependent's already released
    // joint back above zero. Preserve the pending release only on that exact live joint.
    // Repairs create new joints, and no state persists beyond this damage call.
    [HarmonyPatch(typeof(AeroPart), nameof(AeroPart.ApplyDamage))]
    static class HC74Patch_PreserveRelease
    {
        static void Prefix(AeroPart __instance, out Joint __state)
        {
            __state = null;
            if (!(__instance.parentUnit is Aircraft a) || !a.LocalSim || !a.networked ||
                !a.definition || a.definition.jsonKey != HC74Names.DefinitionKey || !HC74Plugin.IsOwned(a)) return;
            var links = __instance.Joints;
            if (links == null || links.Length != 1 || !links[0].tensor || links[0].tensor.parentUnit != a) return;
            var joint = links[0].joint;
            if (joint && joint.breakForce == 0f && joint.breakTorque == 0f) __state = joint;
        }

        static void Postfix(Joint __state)
        {
            if (!__state) return;
            __state.breakForce = 0f;
            __state.breakTorque = 0f;
        }
    }
}
