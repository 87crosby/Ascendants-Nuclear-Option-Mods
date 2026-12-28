// HC74MassLogic: pure mass / CoM arithmetic of HC74MassFix and HC74MassOverrides (lane runtime-A2, R3; HC-77 request 5).
//
// Simple physics (functional.runtime.mass_fix; view mass_properties.simple_physics_fix): SetSimplePhysics merges every part into
// the root body and sets rb.mass = definition.mass, ResetCenterOfMass (Aircraft.cs:1366-1374); a later UnitPart.ModifyMass on a
// merged part writes rb.mass = that part's mass and its pin into the root CoM (UnitPart.cs:270-277). The fix: rb.mass = sum of the
// attached part masses; rb.centerOfMass = root-local mass-weighted part CoM, c_i = the part's world CoM in the native model (pin
// when the part has one and it is active, else the cached complex-physics CoM / collider centroid, or a config override).
// Aircraft.CalcCenterOfMass uses transform positions, not CoMs (Aircraft.cs:1382-1395): not used.
//
// Overrides (config "mass.part_overrides", schema rows {part, com_unity?, radius_of_gyration_m?, apply complex|simple|both}; 0 rows
// in HC-74 dc-1.7): complex physics -> rb.centerOfMass = part-local of com_unity (root frame), rb.inertiaTensor = rb.mass x k^2
// per axis (mass changes rescale), rotation identity; a native CoM pin (UnitPart.cs:75) always wins; never overrides mass.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HC74Runtime.Logic
{
    public enum HC74MassApply { Complex, Simple, Both }

    public sealed class HC74MassOverrideRow
    {
        public string Part;
        /// <summary>CoM in the aircraft root frame (design unity = (x, z - Z_FRL, S_AC - s)); null = keep native.</summary>
        public Vector3? ComRoot;
        /// <summary>Radii of gyration (m) about the part-local axes; null = keep the collider tensor.</summary>
        public Vector3? RadiusOfGyration;
        public HC74MassApply Apply;

        public bool AppliesComplex => Apply == HC74MassApply.Complex || Apply == HC74MassApply.Both;
        public bool AppliesSimple => Apply == HC74MassApply.Simple || Apply == HC74MassApply.Both;
    }

    public static class HC74MassLogic
    {
        public sealed class Settings
        {
            public bool SimplePhysicsFix = true;
            public readonly List<HC74MassOverrideRow> Overrides = new List<HC74MassOverrideRow>();
            public readonly List<string> Problems = new List<string>();

            public HC74MassOverrideRow For(string part)
            {
                if (part == null) return null;
                for (int k = 0; k < Overrides.Count; k++) if (Overrides[k].Part == part) return Overrides[k];
                return null;
            }

            public static Settings From(HC74RuntimeConfig c)
            {
                var s = new Settings();
                var raw = c?.Raw;
                if (raw == null) return s;
                s.SimplePhysicsFix = HC74Json.Bool(raw, "mass.simple_physics_fix", s.SimplePhysicsFix);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var o in HC74A2Json.Objects(raw, "mass.part_overrides"))
                {
                    var row = ParseRow(o, out string problem);
                    if (row == null) { s.Problems.Add(problem); continue; }
                    if (!seen.Add(row.Part)) { s.Problems.Add("duplicate override row for part " + row.Part + " (first kept)"); continue; }
                    s.Overrides.Add(row);
                }
                return s;
            }
        }

        public static HC74MassOverrideRow ParseRow(Dictionary<string, object> o, out string problem)
        {
            problem = null;
            string part = o != null && o.TryGetValue("part", out var p) ? p as string : null;
            if (string.IsNullOrEmpty(part)) { problem = "override row without part"; return null; }
            string apply = o.TryGetValue("apply", out var a) ? a as string : null;
            HC74MassApply mode;
            switch (apply)
            {
                case "complex": mode = HC74MassApply.Complex; break;
                case "simple": mode = HC74MassApply.Simple; break;
                case "both": mode = HC74MassApply.Both; break;
                default: problem = $"override row {part}: apply '{apply}' unknown"; return null;
            }
            var com = HC74A2Json.Floats(o, "com_unity");
            var k = HC74A2Json.Floats(o, "radius_of_gyration_m");
            if (com != null && com.Length != 3) { problem = $"override row {part}: com_unity needs 3 numbers"; return null; }
            if (k != null && (k.Length != 3 || k[0] < 0f || k[1] < 0f || k[2] < 0f)) { problem = $"override row {part}: radius_of_gyration_m needs 3 numbers >= 0"; return null; }
            return new HC74MassOverrideRow
            {
                Part = part, Apply = mode,
                ComRoot = com != null ? new Vector3(com[0], com[1], com[2]) : (Vector3?)null,
                RadiusOfGyration = k != null ? new Vector3(k[0], k[1], k[2]) : (Vector3?)null,
            };
        }

        public struct PartMass
        {
            public float Mass;
            /// <summary>Part CoM in one common frame (world or root).</summary>
            public Vector3 Com;
            public bool Detached;
        }

        /// <summary>Sum of the attached part masses and their mass-weighted CoM (same frame as the inputs). False when the sum is 0.</summary>
        public static bool Combine(IList<PartMass> parts, out float mass, out Vector3 com)
        {
            double m = 0, x = 0, y = 0, z = 0;
            for (int k = 0; k < parts.Count; k++)
            {
                var p = parts[k];
                if (p.Detached || !(p.Mass > 0f)) continue;
                m += p.Mass; x += p.Mass * (double)p.Com.x; y += p.Mass * (double)p.Com.y; z += p.Mass * (double)p.Com.z;
            }
            mass = (float)m;
            if (m <= 0) { com = Vector3.zero; return false; }
            com = new Vector3((float)(x / m), (float)(y / m), (float)(z / m));
            return true;
        }

        /// <summary>Diagonal inertia from radii of gyration: I = m k^2 per axis (the k values are fixed, so a mass change rescales).</summary>
        public static Vector3 Inertia(float mass, Vector3 k) => new Vector3(mass * k.x * k.x, mass * k.y * k.y, mass * k.z * k.z);

        /// <summary>The CoM a simple-physics part contributes: an active override with AppliesSimple and a ComRoot wins over the
        /// native value unless the part has an active native pin (pins win).</summary>
        public static Vector3 SimpleContribution(HC74MassOverrideRow row, bool pinActive, Vector3 nativeComRoot)
        {
            if (row != null && row.AppliesSimple && row.ComRoot.HasValue && !pinActive) return row.ComRoot.Value;
            return nativeComRoot;
        }

        /// <summary>True when ModifyMass's native write would have broken the simple-physics root body (the part rb is the root rb).</summary>
        public static bool NeedsSimpleRestore(bool simplePhysics, bool partRbIsRootRb, bool fixOn) => fixOn && simplePhysics && partRbIsRootRb;
    }
}
