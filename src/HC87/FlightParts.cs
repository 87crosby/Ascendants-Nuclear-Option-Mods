using System;
using System.Collections.Generic;
using UnityEngine;
namespace HC87
{
    // Extra breakable regions in the center section and on the two booms.
    // Each shell has its own parent, collider, mass, effective lift and status region.
    static class FlightParts
    {
        internal static void Add(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            if (aircraft.gameObject.activeInHierarchy || parts.Count != 34) 
                throw new InvalidOperationException("HC87 needs the inactive 34-region Multirole1 system graph.");
            foreach(string side in new[] { "L", "R" })
            foreach(string region in new[] { "fin_", "cheek_", "shoulder_" })
            {
                var part = UnityEngine.Object.Instantiate((AeroPart)parts["wing1_F" + side], aircraft.transform, true);
                part.name = region + side;
                part.transform.rotation = aircraft.transform.rotation;
                Clean(aircraft, part);
                parts.Add(part.name, part);
            }
        }

        // The clone keeps armour, sounds and damage effects by value and nothing that still points at the slat or the tail plane.
        static void Clean(Aircraft a, AeroPart part)
        {
            foreach (var other in part.GetComponentsInChildren<UnitPart>(true))
                if (other != part) throw new InvalidOperationException("Part " + part.name + " was cloned with a part of its own: " + other.name);
            foreach (var device in part.GetComponentsInChildren<HighLiftDevice>(true)) UnityEngine.Object.DestroyImmediate(device);
            foreach (var surface in part.GetComponentsInChildren<ControlSurface>(true))
                UnityEngine.Object.DestroyImmediate(surface);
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

    }
}
