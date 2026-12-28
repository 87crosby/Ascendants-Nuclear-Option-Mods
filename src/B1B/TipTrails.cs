using System;
using System.Collections.Generic;
using UnityEngine;

namespace B1B
{
    internal static partial class Flight
    {
        // Trailing corner of the wing tip at 15 degrees of sweep, right side: x, station, height.
        static readonly Vector3 TipVortex = new Vector3(20.80f, 27.70f, -.99f);

        // Flares leave through the roof behind the crew cabin, where the real aircraft carries its dispensers. Wing vapour
        // starts on the glove, the transonic cone at the widest section. x, station, height just above the skin (body.skin_h).
        static readonly Vector3 FlarePort = new Vector3(.62f, 11.00f, 2.44f), GloveVapour = new Vector3(3.10f, 20.60f, .50f);
        static readonly Vector3 FlareNormal = new Vector3(.28f, .96f, .06f);
        const float ConeStation = 24.0f, ConeScale = 1.7f;      // the donor's cone is 7 to 8 m wide, this body 10.4 m

        /// <summary>Donor effects that the fighter keeps inside what is now the skin of a bomber.</summary>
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
                port.part = parts["cockpit"];
                port.transform.SetParent(port.part.transform, true);
                port.transform.SetPositionAndRotation(root.TransformPoint(Point(sign * FlarePort.x, FlarePort.y, FlarePort.z)),
                    root.rotation * Quaternion.LookRotation(new Vector3(sign * FlareNormal.x, FlareNormal.y, FlareNormal.z), Vector3.back));
            }
            foreach (var side in new[] { "L", "R" })
            {
                var vapour = Node("wingVapor_" + side);
                if (!vapour) { Rigging.Log("no wing vapour on side " + side); continue; }
                vapour.SetParent(parts["wingRoot_" + side].transform, true);
                vapour.position = root.TransformPoint(Point(side == "L" ? -GloveVapour.x : GloveVapour.x, GloveVapour.y, GloveVapour.z));
            }
            var cone = Node("vaporCone");
            if (!cone) { Rigging.Log("no transonic cone"); return; }
            cone.SetParent(parts["B1B"].transform, true);
            cone.position = root.TransformPoint(Point(0f, ConeStation, 0f));
            cone.localScale *= ConeScale;
        }

        static void PlaceTipTrails(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                // The tip part turns with the wing, so its child stays on the corner at every sweep.
                var tip = parts["wingtip_" + side].transform;
                var origin = tip.Find("wingtipvortex_" + side);
                if (!origin || !origin.TryGetComponent<ParticleSystem>(out var system))
                    throw new InvalidOperationException("No tip vortex on wingtip_" + side);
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
