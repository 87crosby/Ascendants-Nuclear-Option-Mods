using System.Collections.Generic;
using UnityEngine;

namespace B36M
{
    internal static partial class Flight
    {
        static void PlaceTipTrails(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                int sign = side == "L" ? -1 : 1;
                var shoulder = parts["wing1_" + side].transform.Find("wingVapor_" + side);
                if (shoulder)
                    shoulder.position = aircraft.transform.TransformPoint(Point(sign * 16.45f, 22.58f, 1.30f));
                var tip = parts["wingtip_" + side].transform;
                var origin = tip.Find("wingtipvortex_" + side);
                if (!origin || !origin.TryGetComponent<ParticleSystem>(out var system)) continue;
                // VaporEffect already uses this transform for both emission
                // and the ribbon renderer. Retain its native trigger, lifetime,
                // simulation space, velocities and wingtip damage ownership.
                origin.position = aircraft.transform.TransformPoint(Point(sign * 34.90f, 27.94f, 1.01f));
                var trails = system.trails;
                if (trails.enabled && trails.mode == ParticleSystemTrailMode.Ribbon)
                    trails.attachRibbonsToTransform = true;
            }
        }
    }
}


