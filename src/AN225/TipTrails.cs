using System;
using System.Collections.Generic;
using UnityEngine;

namespace AN225
{
    internal static partial class Flight
    {
        // Right side: x, station, height above ground - 5.00. verify_balance.py holds each point to the drawn skin (shape.py).
        // Trailing corner of the wing tip, and the root vapour just above the wing beside the body at a fifth of its chord.
        static readonly Vector3 TipVortex = new Vector3(44.00f, 51.28f, 1.432f), RootVapour = new Vector3(5.20f, 27.72f, 5.30f);
        // Flares (a liberty: the real aircraft has none) leave low on the aft body, ahead of the ramp hinge and behind the gear fairing.
        static readonly Vector3 FlarePort = new Vector3(3.267f, 52.60f, -2.705f), FlareNormal = new Vector3(.75f, -.66f, 0f);
        // The donor's particles are cut for a fighter: wing chord 18 m instead of 4, trail of an 88 m wing. Its transonic cone is
        // 7 to 8 m wide, this body 8.8; level flight ends well below the speed that makes it.
        const float TrailScale = 2.4f, VapourScale = 3.0f, ConeStation = 34.0f, ConeScale = 1.8f;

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
            cone.SetParent(parts["AN225"].transform, true);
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
