// HC77MassLogic: pure mass / CoM arithmetic of HC77MassFix and HC77MassOverrides (lane runtime-A2, R3; HC-77 request 5).
//
// Simple physics (functional.runtime.mass_fix; view mass_properties.simple_physics_fix): SetSimplePhysics merges every part into
// the root body and sets rb.mass = definition.mass, ResetCenterOfMass (Aircraft.cs:1366-1374); a later UnitPart.ModifyMass on a
// merged part writes rb.mass = that part's mass and its pin into the root CoM (UnitPart.cs:270-277). The fix: rb.mass = sum of the
// attached part masses; rb.centerOfMass = root-local mass-weighted part CoM, c_i = the part's world CoM in the native model (pin
// when the part has one and it is active, else the cached complex-physics CoM / collider centroid, or a config override).
// Aircraft.CalcCenterOfMass uses transform positions, not CoMs (Aircraft.cs:1382-1395): not used.
//
// Overrides (config "mass.part_overrides", schema rows {part, com_unity?, radius_of_gyration_m?, apply complex|simple|both}; 0 rows
// in HC-77 dc-1.7): complex physics -> rb.centerOfMass = part-local of com_unity (root frame), rb.inertiaTensor = rb.mass x k^2
// per axis (mass changes rescale), rotation identity; a native CoM pin (UnitPart.cs:75) always wins; never overrides mass.
//
// Joint anchors (HC-77 R3 lane J, DECISIONS L6a-O option (c); config "mass.joint_anchors", rows {part, connected_part?, anchor_unity}):
// complex physics, after AeroPart.CreateJoints (Aircraft.cs:1354-1357) -> the part's FixedJoint anchor / connectedAnchor = the row's
// root-frame point (the source aircraft's role pivot), autoConfigureConnectedAnchor off. PhysX measures the joint force / torque, and
// the native breakTorque x10 scaled by HP (AeroPart.cs:367-368, :555-562), about the joint frame; the part origin (missile aim point
// Unit.GetRandomPart, blast line aim, drift sample AeroPart.CheckAttachment) stays inside the part's own hull. The native drift test
// samples the ORIGIN (0.5 m, AeroPart.cs:265-281): a joint rotation theta about an anchor d m away moves it 2 d sin(theta / 2).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace HC77Runtime.Logic
{
    public enum HC77MassApply { Complex, Simple, Both }

    public sealed class HC77MassOverrideRow
    {
        public string Part;
        /// <summary>CoM in the aircraft root frame (design unity = (x, z - Z_FRL, S_AC - s)); null = keep native.</summary>
        public Vector3? ComRoot;
        /// <summary>Radii of gyration (m) about the part-local axes; null = keep the collider tensor.</summary>
        public Vector3? RadiusOfGyration;
        public HC77MassApply Apply;

        public bool AppliesComplex => Apply == HC77MassApply.Complex || Apply == HC77MassApply.Both;
        public bool AppliesSimple => Apply == HC77MassApply.Simple || Apply == HC77MassApply.Both;
    }

    /// <summary>HC-77 R3 lane J (L6a-O option (c)): one tail FixedJoint anchor point in the aircraft root frame.</summary>
    public sealed class HC77JointAnchorRow
    {
        public string Part;
        /// <summary>go_name of the joint's connected (parent) part; null = not checked.</summary>
        public string ConnectedPart;
        /// <summary>Anchor point in the aircraft root frame (design unity = (x, z - Z_FRL, S_AC - s)).</summary>
        public Vector3 AnchorRoot;
    }

    public static class HC77MassLogic
    {
        /// <summary>AeroPart.CheckAttachment detaches a part whose origin is more than this far from its Awake position in the attach
        /// parent's frame (FastMath.OutOfRange(..., 0.5f), AeroPart.cs:272).</summary>
        public const float DriftDetachM = 0.5f;

        public sealed class Settings
        {
            public bool SimplePhysicsFix = true;
            public readonly List<HC77MassOverrideRow> Overrides = new List<HC77MassOverrideRow>();
            /// <summary>HC-77 R3 lane J: tail FixedJoint anchors (config mass.joint_anchors; absent = native null anchors).</summary>
            public readonly List<HC77JointAnchorRow> JointAnchors = new List<HC77JointAnchorRow>();
            public readonly List<string> Problems = new List<string>();

            public HC77JointAnchorRow AnchorFor(string part)
            {
                if (part == null) return null;
                for (int k = 0; k < JointAnchors.Count; k++) if (JointAnchors[k].Part == part) return JointAnchors[k];
                return null;
            }

            public HC77MassOverrideRow For(string part)
            {
                if (part == null) return null;
                for (int k = 0; k < Overrides.Count; k++) if (Overrides[k].Part == part) return Overrides[k];
                return null;
            }

            public static Settings From(HC77RuntimeConfig c)
            {
                var s = new Settings();
                var raw = c?.Raw;
                if (raw == null) return s;
                s.SimplePhysicsFix = HC77Json.Bool(raw, "mass.simple_physics_fix", s.SimplePhysicsFix);
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var o in HC77A2Json.Objects(raw, "mass.part_overrides"))
                {
                    var row = ParseRow(o, out string problem);
                    if (row == null) { s.Problems.Add(problem); continue; }
                    if (!seen.Add(row.Part)) { s.Problems.Add("duplicate override row for part " + row.Part + " (first kept)"); continue; }
                    s.Overrides.Add(row);
                }
                var seenA = new HashSet<string>(StringComparer.Ordinal);
                foreach (var o in HC77A2Json.Objects(raw, "mass.joint_anchors"))
                {
                    var row = ParseAnchorRow(o, out string problem);
                    if (row == null) { s.Problems.Add(problem); continue; }
                    if (!seenA.Add(row.Part)) { s.Problems.Add("duplicate joint anchor row for part " + row.Part + " (first kept)"); continue; }
                    s.JointAnchors.Add(row);
                }
                return s;
            }
        }

        public static HC77MassOverrideRow ParseRow(Dictionary<string, object> o, out string problem)
        {
            problem = null;
            string part = o != null && o.TryGetValue("part", out var p) ? p as string : null;
            if (string.IsNullOrEmpty(part)) { problem = "override row without part"; return null; }
            string apply = o.TryGetValue("apply", out var a) ? a as string : null;
            HC77MassApply mode;
            switch (apply)
            {
                case "complex": mode = HC77MassApply.Complex; break;
                case "simple": mode = HC77MassApply.Simple; break;
                case "both": mode = HC77MassApply.Both; break;
                default: problem = $"override row {part}: apply '{apply}' unknown"; return null;
            }
            var com = HC77A2Json.Floats(o, "com_unity");
            var k = HC77A2Json.Floats(o, "radius_of_gyration_m");
            if (com != null && com.Length != 3) { problem = $"override row {part}: com_unity needs 3 numbers"; return null; }
            if (k != null && (k.Length != 3 || k[0] < 0f || k[1] < 0f || k[2] < 0f)) { problem = $"override row {part}: radius_of_gyration_m needs 3 numbers >= 0"; return null; }
            return new HC77MassOverrideRow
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
        public static Vector3 SimpleContribution(HC77MassOverrideRow row, bool pinActive, Vector3 nativeComRoot)
        {
            if (row != null && row.AppliesSimple && row.ComRoot.HasValue && !pinActive) return row.ComRoot.Value;
            return nativeComRoot;
        }

        /// <summary>True when ModifyMass's native write would have broken the simple-physics root body (the part rb is the root rb).</summary>
        public static bool NeedsSimpleRestore(bool simplePhysics, bool partRbIsRootRb, bool fixOn) => fixOn && simplePhysics && partRbIsRootRb;

        /// <summary>HC-77 R3 lane J: one mass.joint_anchors row {part, connected_part?, anchor_unity[3]}; null + problem when malformed.</summary>
        public static HC77JointAnchorRow ParseAnchorRow(Dictionary<string, object> o, out string problem)
        {
            problem = null;
            string part = o != null && o.TryGetValue("part", out var p) ? p as string : null;
            if (string.IsNullOrEmpty(part)) { problem = "joint anchor row without part"; return null; }
            string conn = o.TryGetValue("connected_part", out var c) ? c as string : null;
            var a = HC77A2Json.Floats(o, "anchor_unity");
            if (a == null || a.Length != 3) { problem = $"joint anchor row {part}: anchor_unity needs 3 numbers"; return null; }
            return new HC77JointAnchorRow { Part = part, ConnectedPart = string.IsNullOrEmpty(conn) ? null : conn, AnchorRoot = new Vector3(a[0], a[1], a[2]) };
        }

        /// <summary>Inverse of a unit quaternion (its conjugate; managed, unlike Quaternion.Inverse).</summary>
        public static Quaternion Conjugate(Quaternion q) => new Quaternion(-q.x, -q.y, -q.z, q.w);

        /// <summary>World point of a point given in a unit-scale frame (Transform.TransformPoint at scale 1).</summary>
        public static Vector3 FrameToWorld(Vector3 framePos, Quaternion frameRot, Vector3 local) => framePos + frameRot * local;

        /// <summary>Frame point of a world point in a unit-scale frame (Transform.InverseTransformPoint at scale 1).</summary>
        public static Vector3 WorldToFrame(Vector3 framePos, Quaternion frameRot, Vector3 world) => Conjugate(frameRot) * (world - framePos);

        /// <summary>The FixedJoint anchor pair for an anchor point in the aircraft root frame: anchor in the joint body's frame,
        /// connectedAnchor in the connected body's frame (both name the same world point, so the joint starts with zero error).</summary>
        public static void JointAnchorPair(Vector3 anchorRoot, Vector3 rootPos, Quaternion rootRot, Vector3 bodyPos, Quaternion bodyRot,
                                           Vector3 connPos, Quaternion connRot, out Vector3 anchor, out Vector3 connectedAnchor)
        {
            Vector3 w = FrameToWorld(rootPos, rootRot, anchorRoot);
            anchor = WorldToFrame(bodyPos, bodyRot, w);
            connectedAnchor = WorldToFrame(connPos, connRot, w);
        }

        /// <summary>Origin displacement (m) from a joint relative rotation theta (rad) about an anchor d m from the origin (chord
        /// 2 d sin(theta / 2)); the native drift test detaches at DriftDetachM.</summary>
        public static float OriginDrift(float thetaRad, float d) => 2f * d * (float)Math.Sin(0.5 * thetaRad);

        /// <summary>The joint relative rotation (rad) that moves the origin DriftDetachM for an anchor d m away (infinite when d &lt;= 0.25 m).</summary>
        public static float DriftTripRotation(float d) => d <= 0.5f * DriftDetachM ? float.PositiveInfinity : 2f * (float)Math.Asin(DriftDetachM / (2.0 * d));

        // ---- HC-77 R4 lane K (DECISIONS R3-4): stale-config guard for the tail mass rows ------------------------------------------
        // The runtime never overwrites BepInEx/config/HC77/HC77.runtime.json (HC77RuntimeConfigSet.Load). A file exported before R3 (no
        // mass.joint_anchors) still validates, and then the tail FixedJoints would keep the native null anchor at the L6a-O origins with
        // the source aircraft's breakTorque (up to 3.85x the source joint torque, R3 verifier MINOR). The expectation is the default config the DLL embeds
        // (HC77Plugin.DefaultConfigResource, exported from the same design as the bundle). A file's mass block is used only when its
        // design_sha256_16 and schema_revision equal the embedded ones and its part_overrides / joint_anchors rows name exactly the
        // embedded parts with no malformed or duplicate row. Otherwise the WHOLE mass block (part_overrides + joint_anchors +
        // simple_physics_fix) is taken from the embedded default, never part of it, and one WARN line names the file and every reason.
        // Disabling the tail rows instead is not safe: the joints would still sit on the moved origins with the source torques.

        /// <summary>Marker of the guard's warning line (one per stale file; QA log gates match "HC77: STALE").</summary>
        public const string StaleTag = "STALE";

        public sealed class TailRowsVerdict
        {
            /// <summary>True when the file's mass block must not be used.</summary>
            public bool Stale;
            /// <summary>True when the file's mass block was replaced by the embedded one (Stale and an expectation was available).</summary>
            public bool FellBack;
            /// <summary>Why the file is stale (version skew and row differences), empty when it is not.</summary>
            public readonly List<string> Reasons = new List<string>();
            public int FileOverrides, FileAnchors, ExpectedOverrides = -1, ExpectedAnchors = -1;
            public string FileDesign, ExpectedDesign, FileRevision, ExpectedRevision;
            /// <summary>The single log line (warning when Stale, info otherwise); null when there was no config.</summary>
            public string Message;
        }

        static string Join(IEnumerable<string> xs) => string.Join(", ", xs);

        static void CompareParts(string what, IEnumerable<string> file, IEnumerable<string> want, List<string> reasons)
        {
            var f = new SortedSet<string>(file, StringComparer.Ordinal);
            var w = new SortedSet<string>(want, StringComparer.Ordinal);
            var missing = new List<string>(); var extra = new List<string>();
            foreach (var x in w) if (!f.Contains(x)) missing.Add(x);
            foreach (var x in f) if (!w.Contains(x)) extra.Add(x);
            if (f.Count == 0 && w.Count > 0) { reasons.Add($"no {what} rows (the DLL expects {w.Count})"); return; }
            if (missing.Count > 0) reasons.Add($"{what}: {missing.Count} of {w.Count} rows missing ({Join(missing)})");
            if (extra.Count > 0) reasons.Add($"{what}: {extra.Count} rows the DLL does not have ({Join(extra)})");
        }

        static List<string> PartsOf(List<HC77MassOverrideRow> rows) { var l = new List<string>(); foreach (var r in rows) l.Add(r.Part); return l; }
        static List<string> PartsOf(List<HC77JointAnchorRow> rows) { var l = new List<string>(); foreach (var r in rows) l.Add(r.Part); return l; }

        /// <summary>Compare a loaded config's mass block with the DLL's embedded default (pure: nothing is changed).</summary>
        public static TailRowsVerdict CheckTailRows(HC77RuntimeConfig file, HC77RuntimeConfig expected)
        {
            var v = new TailRowsVerdict();
            if (file == null) return v;
            var fs = Settings.From(file);
            v.FileOverrides = fs.Overrides.Count; v.FileAnchors = fs.JointAnchors.Count;
            v.FileDesign = file.DesignSha16; v.FileRevision = HC77Json.Str(file.Raw, "schema_revision");
            if (expected == null)
            {
                // no expectation to fall back to (embedded default unreadable): only the compiled rule "anchors present" can be checked
                if (fs.JointAnchors.Count == 0) { v.Stale = true; v.Reasons.Add("no mass.joint_anchors rows"); }
                foreach (var p in fs.Problems) { v.Stale = true; v.Reasons.Add("malformed mass row: " + p); }
                v.Reasons.Insert(0, "no embedded default config to compare with");
                return v;
            }
            var es = Settings.From(expected);
            v.ExpectedOverrides = es.Overrides.Count; v.ExpectedAnchors = es.JointAnchors.Count;
            v.ExpectedDesign = expected.DesignSha16; v.ExpectedRevision = HC77Json.Str(expected.Raw, "schema_revision");
            if (!string.Equals(v.FileDesign, v.ExpectedDesign, StringComparison.Ordinal))
                v.Reasons.Add($"design_sha256_16 {v.FileDesign ?? "(none)"} != the DLL's {v.ExpectedDesign ?? "(none)"} (exported from another design)");
            if (!string.Equals(v.FileRevision, v.ExpectedRevision, StringComparison.Ordinal))
                v.Reasons.Add($"schema_revision {v.FileRevision ?? "(none)"} != the DLL's {v.ExpectedRevision ?? "(none)"}");
            CompareParts("mass.joint_anchors", PartsOf(fs.JointAnchors), PartsOf(es.JointAnchors), v.Reasons);
            CompareParts("mass.part_overrides", PartsOf(fs.Overrides), PartsOf(es.Overrides), v.Reasons);
            foreach (var p in fs.Problems) v.Reasons.Add("malformed mass row: " + p);
            v.Stale = v.Reasons.Count > 0;
            return v;
        }

        /// <summary>
        /// HC77Plugin.LoadConfigs, after LoadOwn: check the loaded HC77 config (enabled or not) against the embedded default
        /// (<paramref name="defaultText"/> parsed with <paramref name="schemaText"/>). Stale -> the config's whole "mass" block is replaced
        /// by the embedded one (so HC77MassFix and HC77MassOverrides both read it), <see cref="HC77RuntimeConfig.TailRowsFallback"/> is set,
        /// and ONE warning is logged. Not stale -> one info line. No HC77 config loaded -> nothing (the aircraft stays native).
        /// </summary>
        public static TailRowsVerdict GuardTailRows(HC77RuntimeConfigSet set, string key, string defaultText, string schemaText,
            Action<string> info, Action<string> warn)
        {
            var v = new TailRowsVerdict();
            if (set == null || key == null || !set.ByKey.TryGetValue(key, out var cfg) || cfg == null) return v;
            HC77RuntimeConfig expected = null; string why = null;
            try
            {
                var es = new HC77RuntimeConfigSet { OnlyKey = key };
                why = es.LoadText(defaultText ?? "", "<embedded default>", HC77Json.Parse(schemaText), out expected);
            }
            catch (Exception e) { why = e.Message; expected = null; }
            v = CheckTailRows(cfg, expected);
            if (expected == null && why != null) v.Reasons.Add("embedded default unreadable: " + why);
            string file = cfg.SourcePath ?? key + ".runtime.json";
            if (!v.Stale)
            {
                v.Message = $"tail mass rows: {v.FileOverrides} mass.part_overrides + {v.FileAnchors} mass.joint_anchors from {file} "
                    + (expected != null ? $"(design {v.FileDesign} = the DLL's embedded default)" : $"(design {v.FileDesign}; no embedded default to compare with)");
                info?.Invoke(v.Message);
                return v;
            }
            if (expected != null && expected.Raw != null && expected.Raw.TryGetValue("mass", out var mass) && mass is Dictionary<string, object>)
            {
                cfg.Raw["mass"] = mass;
                v.FellBack = true;
                cfg.TailRowsFallback = Join(v.Reasons);
                v.Message = $"{StaleTag} data config {file}: {Join(v.Reasons)}. The tail mass rows are NOT taken from this file: the whole mass block "
                    + $"({v.ExpectedOverrides} mass.part_overrides + {v.ExpectedAnchors} mass.joint_anchors, design {v.ExpectedDesign}) comes from the "
                    + "default embedded in HC77.Runtime.dll, so the tail joints never run on the moved origins without their anchors. "
                    + "Re-run Install.ps1 to replace the file.";
            }
            else
            {
                cfg.TailRowsFallback = Join(v.Reasons);
                v.Message = $"{StaleTag} data config {file}: {Join(v.Reasons)}. No embedded default to fall back to: the tail joints may run "
                    + "without their anchors (the source torque about the moved origins). Reinstall HC-77.";
            }
            warn?.Invoke(v.Message);
            return v;
        }
    }
}
