using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace B58
{
    internal static partial class Flight
    {
        // Points on the skin of Source/Art/shape.py: x (right side), station, height. QA/flightmodel.py measures them.
        // Trailing corner of the wing tip. Vapour over the leading edge of the inner and of the middle wing, where the vortex of the delta starts.
        static readonly Vector3 TipVortex = new Vector3(8.64f, 22.4035f, .4538f), RootVapour = new Vector3(1.75f, 11.1311f, 1.1553f), OuterVapour = new Vector3(5.1f, 16.7835f, .9629f);
        const float OuterScale = .6f;
        // Flares leave downwards from the belly behind the bays, between the wing and the fin; the pod ends 1.3 m ahead of them.
        static readonly Vector3 FlarePort = new Vector3(.3431f, 22.95f, .0357f), FlareNormal = new Vector3(.2607f, -.9654f, 0f);      // the normal in aircraft axes: right, up, forward
        const float ConeStation = 17.0f, ConeScale = 1.5f;      // the donor is 19 m long

        /// <summary>Donor effects moved to the skin of the B-58.</summary>
        static void PlaceEffects(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            var root = aircraft.transform;
            Transform Node(string name)
            {
                foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
                return null;
            }
            var ejector = aircraft.GetComponentInChildren<FlareEjector>(true);
            var ports = ejector ? Read<FlareEjector.EjectionPoint[]>(ejector, "ejectionPoints") : null;
            if (ports == null || ports.Length != 2) throw new InvalidOperationException("The donor's two flare ports are missing");
            foreach (var port in ports)
            {
                int sign = port.transform.name.EndsWith("L", StringComparison.Ordinal) ? -1 : 1;
                port.part = parts["fuselage_R"];
                port.transform.SetParent(port.part.transform, true);
                port.transform.SetPositionAndRotation(root.TransformPoint(Point(sign * FlarePort.x, FlarePort.y, FlarePort.z)),
                    root.rotation * Quaternion.LookRotation(new Vector3(sign * FlareNormal.x, FlareNormal.y, FlareNormal.z), Vector3.back));
            }
            foreach (var side in new[] { "L", "R" })
            {
                var vapour = Node("wingVapor_" + side);
                if (!vapour) { Rigging.Log("no wing vapour on side " + side); continue; }
                vapour.SetParent(parts["wing1_" + side].transform, true);
                vapour.position = root.TransformPoint(Point(side == "L" ? -RootVapour.x : RootVapour.x, RootVapour.y, RootVapour.z));
            }
            PlaceOuterVapour(aircraft, parts);
            var cone = Node("vaporCone");
            if (!cone) { Rigging.Log("no transonic cone"); return; }
            cone.SetParent(parts["B58"].transform, true);
            cone.position = root.TransformPoint(Point(0f, ConeStation, 0f));
            cone.localScale *= ConeScale;
        }

        /// <summary>A smaller copy of the wing vapour further out on each leading edge, with its trigger and its native emitter.</summary>
        static void PlaceOuterVapour(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            var root = aircraft.transform;
            var effect = aircraft.GetComponentInChildren<VaporEffect>(true);
            var emitters = effect ? Read<VaporEmitter[]>(effect, "emitters") : null;
            if (emitters == null) { Rigging.Log("no vapour effect"); return; }
            var all = new List<VaporEmitter>(emitters);
            var copy = AccessTools.Method(typeof(object), "MemberwiseClone");
            foreach (var source in emitters)
            {
                if (source == null || !source.particles || !source.particles.name.StartsWith("wingVapor_", StringComparison.Ordinal)) continue;
                string side = source.particles.name.EndsWith("L", StringComparison.Ordinal) ? "L" : "R";
                var cloud = UnityEngine.Object.Instantiate(source.particles, parts["wing2_" + side].transform, true);
                cloud.name = "outerVapor_" + side;
                cloud.transform.position = root.TransformPoint(Point(side == "L" ? -OuterVapour.x : OuterVapour.x, OuterVapour.y, OuterVapour.z));
                cloud.transform.localScale *= OuterScale;
                var outer = (VaporEmitter)copy.Invoke(source, null);
                outer.particles = cloud;
                outer.emitTransforms = new[] { cloud.transform };
                all.Add(outer);
            }
            if (all.Count != emitters.Length + 2) Rigging.Log("outer wing vapour on " + (all.Count - emitters.Length) + " of 2 sides");
            Put(effect, "emitters", all.ToArray());
        }

        static void PlaceTipTrails(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                var tip = parts["wing3_" + side].transform;
                var origin = tip.Find("wingtipvortex_" + side);
                if (!origin || !origin.TryGetComponent<ParticleSystem>(out var system))
                    throw new InvalidOperationException("No tip vortex on wing3_" + side);
                // VaporEffect already uses this transform for both emission
                // and the ribbon renderer. Retain its native trigger, lifetime,
                // simulation space, velocities and wingtip damage ownership.
                origin.position = aircraft.transform.TransformPoint(
                    Point(side == "L" ? -TipVortex.x : TipVortex.x, TipVortex.y, TipVortex.z));
                var trails = system.trails;
                if (trails.enabled && trails.mode == ParticleSystemTrailMode.Ribbon)
                    trails.attachRibbonsToTransform = true;
            }
        }
    }
}
