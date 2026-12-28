using System;
using System.Collections.Generic;
using UnityEngine;

namespace C17
{
    internal static partial class Flight
    {
        // Right side: x, station, height above ground - 4.00. verify_balance.py holds each point to the drawn skin (shape.py).
        // Trailing corner of the winglet tip, and the root vapour just above the wing at a fifth of its chord.
        static readonly Vector3 TipVortex = new Vector3(25.85f, 29.46f, 3.30f), RootVapour = new Vector3(4.60f, 16.98f, 3.12f);
        // Flares leave low on the rear end of the gear pods, ahead of the ramp and below the paratroop doors.
        static readonly Vector3 FlarePort = new Vector3(3.05f, 27.10f, -3.20f), FlareNormal = new Vector3(.45f, -.89f, 0f);
        // The donor's particles are cut for a fighter: wing chord 11 m instead of 4, trail of a 52 m wing. Its transonic cone is
        // 7 to 8 m wide and has to clear a body of 9.1 m with the pods; level flight ends below the speed that makes it.
        const float TrailScale = 1.5f, VapourScale = 1.8f, ConeStation = 20.0f, ConeScale = 1.4f;

        /// <summary>Donor effects that the fighter keeps inside what is now the skin of a transport.</summary>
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
            if (ports == null || ports.Length == 0) Rigging.Log("no flare ports");
            foreach (var port in ports ?? Array.Empty<FlareEjector.EjectionPoint>())
            {
                if (port == null || !port.transform) continue;
                int sign = port.transform.name.EndsWith("L", StringComparison.Ordinal) ? -1 : 1;
                port.part = parts["fuselage_R"];
                port.transform.SetParent(port.part.transform, true);
                port.transform.SetPositionAndRotation(root.TransformPoint(Point(sign * FlarePort.x, FlarePort.y, FlarePort.z)),
                    root.rotation * Quaternion.LookRotation(new Vector3(sign * FlareNormal.x, FlareNormal.y, FlareNormal.z), Vector3.forward));
            }
            foreach (var side in new[] { "L", "R" })
            {
                var vapour = Node("wingVapor_" + side);
                if (!vapour) { Rigging.Log("no wing vapour on side " + side); continue; }
                vapour.SetParent(parts["wingRoot_" + side].transform, true);
                vapour.position = root.TransformPoint(Point(side == "L" ? -RootVapour.x : RootVapour.x, RootVapour.y, RootVapour.z));
                foreach (var cloud in vapour.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var look = cloud.main;
                    look.startSizeMultiplier *= VapourScale;
                }
            }
            var cone = Node("vaporCone");
            if (!cone) { Rigging.Log("no transonic cone"); return; }
            cone.SetParent(parts["C17"].transform, true);
            cone.position = root.TransformPoint(Point(0f, ConeStation, 0f));
            cone.localScale *= ConeScale;
        }

        static void PlaceTipTrails(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                // The child of the tip part stays on the corner and leaves with it.
                var origin = parts["wingtip_" + side].transform.Find("wingtipvortex_" + side);
                if (!origin || !origin.TryGetComponent<ParticleSystem>(out var system))
                {
                    Rigging.Log("no tip vortex on side " + side);
                    continue;
                }
                // VaporEffect already uses this transform for both emission
                // and the ribbon renderer. Retain its native trigger, lifetime,
                // simulation space, velocities and wingtip damage ownership.
                origin.position = aircraft.transform.TransformPoint(
                    Point(side == "L" ? -TipVortex.x : TipVortex.x, TipVortex.y, TipVortex.z));
                var trails = system.trails;
                trails.widthOverTrailMultiplier *= TrailScale;
                if (trails.enabled && trails.mode == ParticleSystemTrailMode.Ribbon)
                    trails.attachRibbonsToTransform = true;
            }
        }
    }
}
