using System.Collections.Generic;
using UnityEngine;

namespace XB70M
{
    internal static partial class Flight
    {
        static void PlaceTipTrails(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                var tip = parts["wingtip_" + side].transform;
                var origin = tip.Find("wingtipvortex_" + side);
                if (!origin || !origin.TryGetComponent<ParticleSystem>(out var system)) continue;
                // VaporEffect already uses this transform for both emission
                // and the ribbon renderer. Retain its native trigger, lifetime,
                // simulation space, velocities and wingtip damage ownership.
                float x = side == "L" ? -15.95f : 15.95f;
                origin.SetParent(tip.Find("XB70M_Pivot_wingtip_" + side), true);
                origin.position = aircraft.transform.TransformPoint(Point(x, 56.34f, 0f));
                var trails = system.trails;
                if (trails.enabled && trails.mode == ParticleSystemTrailMode.Ribbon)
                    trails.attachRibbonsToTransform = true;
            }
        }
    }
}
