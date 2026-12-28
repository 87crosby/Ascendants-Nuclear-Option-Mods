using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

namespace KC46
{
    /// <summary>
    /// Three aircraft parts that the donor does not have: fin, rudder and boom (L11, L12). They are clones of small donor parts,
    /// made on the inactive prefab before anything reads its part list. Mass, area, link and carrier come from the tables of
    /// Flight.cs like those of every other part. With Enabled = false the 34 donor parts stay as they are and fin, rudder and
    /// boom are plain rig nodes on `tail`; every reader of the part list has to accept both.
    /// </summary>
    internal static class ExtraParts
    {
        internal const bool Enabled = true;
        internal const int DonorCount = 34;
        internal static int Count => Enabled ? DonorCount + 3 : DonorCount;
        // The slat carries no fuel, engine or gear. The donor's tail plane keeps its ControlSurface for the rudder.
        static readonly (string name, string source, bool control)[] Table =
            { ("fin", "wing1_FL", false), ("rudder", "elevator_L", true), ("boom", "wing1_FL", false) };

        /// <summary>Name of the part that carries fin, rudder or boom geometry.</summary>
        internal static string Owner(string name) => Enabled ? name : "tail";

        internal static void Add(Aircraft a)
        {
            if (!Enabled) return;
            if (a.gameObject.activeInHierarchy) throw new InvalidOperationException("KC-46 parts must be cloned on the inactive prefab");
            var known = a.GetComponentsInChildren<UnitPart>(true).ToDictionary(p => p.name);
            if (known.Count != DonorCount) throw new InvalidOperationException("The donor has " + known.Count + " parts instead of " + DonorCount);
            foreach (var (name, source, control) in Table)
            {
                if (!known.TryGetValue(source, out var basis) || known.ContainsKey(name))
                    throw new InvalidOperationException("Cannot make part " + name + " from " + source);
                // Part axes must be level: Configure refuses anything else.
                var copy = UnityEngine.Object.Instantiate((AeroPart)basis, a.transform, true);
                copy.name = name;
                copy.transform.rotation = a.transform.rotation;
                Clean(a, copy, control);
            }
        }

        // The clone keeps armour, sounds and damage effects by value and nothing that still points at the slat or the tail plane.
        static void Clean(Aircraft a, AeroPart part, bool control)
        {
            foreach (var other in part.GetComponentsInChildren<UnitPart>(true))
                if (other != part) throw new InvalidOperationException("Part " + part.name + " was cloned with a part of its own: " + other.name);
            foreach (var device in part.GetComponentsInChildren<HighLiftDevice>(true)) UnityEngine.Object.DestroyImmediate(device);
            foreach (var surface in part.GetComponentsInChildren<ControlSurface>(true))
                if (!control || surface.gameObject != part.gameObject) UnityEngine.Object.DestroyImmediate(surface);
            if (control && !part.GetComponent<ControlSurface>()) part.gameObject.AddComponent<ControlSurface>();
            foreach (var group in part.GetComponentsInChildren<LODGroup>(true)) UnityEngine.Object.DestroyImmediate(group);
            for (int i = part.transform.childCount - 1; i >= 0; i--) UnityEngine.Object.DestroyImmediate(part.transform.GetChild(i).gameObject);
            part.parentUnit = a;
            Fields.Set(part, "centerOfMass", null);
            Fields.Set(part, "liftNormal", null);                   // Configure makes the real one
            Fields.Set(part, "connectedAnchor", null);
            var look = Fields.Get<DamageMaterial>(part, "damageMaterial");
            // The list of the clone is its own, but a missing DamageMaterial must stay readable for UnitPart.SetLivery.
            if (look == null) Fields.Set(part, "damageMaterial", look = new DamageMaterial());
            look.renderers = new List<Renderer>();
            var first = part.Joints != null && part.Joints.Length > 0 ? part.Joints[0] : null;
            if (first == null) throw new InvalidOperationException("No link to copy for " + part.name);
            part.Joints = new[] { new PartJoint { connectedPart = null, tensor = null, solverIterations = first.solverIterations, breakSound = first.breakSound } };
        }

        /// <summary>One table in the log after the build: name, id order, carrier, link and collider of every part. The smoke run
        /// compares it with the live aircraft, where the byte id is given out in Awake.</summary>
        internal static void ReadBack(Aircraft a)
        {
            var parts = a.GetComponentsInChildren<UnitPart>(true);
            var text = new StringBuilder("[KC-46] parts ").Append(parts.Length).Append('/').Append(Count).Append(Enabled ? " with" : " without").Append(" extra parts");
            int faults = parts.Length == Count ? 0 : 1;
            var names = new HashSet<string>();
            for (int i = 0; i < parts.Length; i++)
            {
                var p = parts[i];
                bool hub = p.gameObject == a.gameObject;
                var carrier = p.transform.parent ? p.transform.parent.GetComponent<UnitPart>() : null;
                var links = p is AeroPart aero ? aero.Joints : null;
                var hull = Array.Find(p.GetComponents<Collider>(), c => c.enabled && !c.isTrigger);
                string fault = !names.Add(p.name) ? "NAME TWICE " : "";
                if (p.parentUnit != a) fault += "WRONG UNIT ";
                if (!hub && !carrier) fault += "NO CARRIER ";           // UnitPart.Awake takes it from the direct parent
                if (links == null || !hub && links.Length != 1 || hub && links.Length != 0) fault += "LINKS ";
                else if (!hub && (!links[0].connectedPart || links[0].breakForce <= 0f)) fault += "LOOSE LINK ";
                if (!hull) fault += "NO COLLIDER ";
                if (fault.Length > 0) faults++;
                text.Append('\n').Append(i).Append(' ').Append(p.name).Append(" on ").Append(carrier ? carrier.name : "-");
                if (links != null && links.Length > 0)
                    text.Append(" link ").Append(links[0].connectedPart ? links[0].connectedPart.name : "-").Append(" tensor ").Append(links[0].tensor ? links[0].tensor.name : "-")
                        .Append(' ').Append((links[0].breakForce * .01f).ToString("0")).Append(" kN");
                text.Append(' ').Append(p.mass.ToString("0")).Append(" kg ").Append(hull ? hull.GetType().Name : "-");
                if (fault.Length > 0) text.Append(" <<< ").Append(fault);
            }
            if (faults > 0) Debug.LogError(text.Append('\n').Append(faults).Append(" faults").ToString());
            else Debug.Log(text.ToString());
        }

        /// <summary>The same check on a spawned aircraft: registered ids and native attach records.</summary>
        internal static string Registered(Aircraft a)
        {
            var ids = new HashSet<DamageableIndex>();
            int doubled = 0, loose = 0;
            var record = HarmonyLib.AccessTools.Field(typeof(UnitPart), "attachInfo");
            foreach (var p in a.partLookup)
            {
                if (!p) continue;
                if (!ids.Add(p.id)) doubled++;
                if (p.gameObject != a.gameObject && !Fields.Get<bool>(record.GetValue(p), "Valid")) loose++;
            }
            return a.partLookup.Count + "/" + Count + " parts registered, " + doubled + " ids twice, " + loose + " without a carrier";
        }
    }
}
