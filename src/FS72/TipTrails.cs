using System.Collections.Generic;
using UnityEngine;

namespace FS72
{
    internal static partial class Flight
    {
        static void PlaceTipTrails(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            const float cap = 17.02f;
            foreach (var side in new[] { "L", "R" })
            {
                var tip = parts["wingtip_" + side].transform;
                var origin = tip.Find("wingtipvortex_" + side);
                if (!origin || !origin.TryGetComponent<ParticleSystem>(out var system)) continue;
                // VaporEffect already uses this transform for both emission
                // and the ribbon renderer. Retain its native trigger, lifetime,
                // simulation space, velocities and wingtip damage ownership.
                float x = side == "L" ? -8.795f : 8.795f;
                origin.position = aircraft.transform.TransformPoint(Point(x, cap, .04f));
                var trails = system.trails;
                if (trails.enabled && trails.mode == ParticleSystemTrailMode.Ribbon)
                    trails.attachRibbonsToTransform = true;
            }
        }
    }
}
