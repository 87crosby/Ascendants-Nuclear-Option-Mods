using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace F15EX
{
    internal static partial class Flight
    {
        // Points on the skin of Source/Art/shape.py: x (right side), station, height.
        // Trailing corner of the raked wing tip: TIP, wing_mid. Foot of the wing's leading edge on the shoulder: strake_nose(8).
        static readonly Vector3 TipVortex = new Vector3(6.525f, 13.90f, .52f), StrakeVapour = new Vector3(1.60f, 8.05f, 1.00f);
        // Upper outer corner of the inlet, .03 outside the edge: cowl(5.6). Flares leave downwards from the outer corner of the nacelle floor behind the main gear, body(13.5),
        // where the ALE-45 boxes are. The boom above is closed to below by the conformal tank.
        static readonly Vector3 LipVapour = new Vector3(1.48f, 5.60f, .92f), FlarePort = new Vector3(1.20f, 13.50f, -.55f);
        const float LipScale = .35f;
        static readonly Vector3 FlareNormal = new Vector3(.34f, -.94f, 0f);
        const float ConeStation = 11.0f, ConeScale = 1f;        // the donor has the same size

        /// <summary>Donor effects moved to the skin of the F-15EX.</summary>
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
                port.part = parts[sign < 0 ? "engine_L" : "engine_R"];        // the belly cowl; the donor's ports ride there as well
                port.transform.SetParent(port.part.transform, true);
                port.transform.SetPositionAndRotation(root.TransformPoint(Point(sign * FlarePort.x, FlarePort.y, FlarePort.z)),
                    root.rotation * Quaternion.LookRotation(new Vector3(sign * FlareNormal.x, FlareNormal.y, FlareNormal.z), Vector3.back));
            }
            foreach (var side in new[] { "L", "R" })
            {
                var vapour = Node("wingVapor_" + side);
                if (!vapour) { Rigging.Log("no wing vapour on side " + side); continue; }
                vapour.SetParent(parts["intake_" + side].transform, true);
                vapour.position = root.TransformPoint(Point(side == "L" ? -StrakeVapour.x : StrakeVapour.x, StrakeVapour.y, StrakeVapour.z));
            }
            PlaceLipVapour(aircraft, parts);
            var cone = Node("vaporCone");
            if (!cone) { Rigging.Log("no transonic cone"); return; }
            cone.SetParent(parts["F15EX"].transform, true);
            cone.position = root.TransformPoint(Point(0f, ConeStation, 0f));
            cone.localScale *= ConeScale;
        }

        /// <summary>A small copy of the wing vapour at each inlet lip, with its trigger and its native emitter.</summary>
        static void PlaceLipVapour(Aircraft aircraft, Dictionary<string,UnitPart> parts)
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
                var cloud = UnityEngine.Object.Instantiate(source.particles, parts["intake_" + side].transform, true);
                cloud.name = "lipVapor_" + side;
                cloud.transform.position = root.TransformPoint(Point(side == "L" ? -LipVapour.x : LipVapour.x, LipVapour.y, LipVapour.z));
                cloud.transform.localScale *= LipScale;
                var lip = (VaporEmitter)copy.Invoke(source, null);
                lip.particles = cloud;
                lip.emitTransforms = new[] { cloud.transform };
                all.Add(lip);
            }
            if (all.Count != emitters.Length + 2) Rigging.Log("inlet lip vapour on " + (all.Count - emitters.Length) + " of 2 sides");
            Put(effect, "emitters", all.ToArray());
        }

        static void PlaceTipTrails(Aircraft aircraft, Dictionary<string,UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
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
