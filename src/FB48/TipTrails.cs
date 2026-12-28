using System.Collections.Generic;
using UnityEngine;

namespace FB48
{
    internal static partial class Flight
    {
        static void PlaceTipTrails(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            // aero.wing builds the 2.026 m rail around station 15.965.
            // The centre of its aft cap agrees across all three LODs.
            const float cap = 15.965f + 2.026f / 2;
            foreach (var side in new[] { "L", "R" })
            {
                var tip = parts["wingtip_" + side].transform;
                var origin = tip.Find("wingtipvortex_" + side);
                if (!origin || !origin.TryGetComponent<ParticleSystem>(out var system)) continue;
                // VaporEffect already uses this transform for both emission
                // and the ribbon renderer. Retain its native trigger, lifetime,
                // simulation space, velocities and wingtip damage ownership.
                float x = side == "L" ? -8.664f : 8.664f;
                origin.position = aircraft.transform.TransformPoint(Point(x, cap, -.215f));
                var trails = system.trails;
                if (trails.enabled && trails.mode == ParticleSystemTrailMode.Ribbon)
                    trails.attachRibbonsToTransform = true;
            }
        }
    }
}
