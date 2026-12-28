using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;
using Layout = SU34Runtime.SU34FanLogic.Layout;

namespace SU34Runtime
{
    // The original renderers combine stationary nacelle geometry with rotating blades.
    // Split the shared mesh once, then animate only lightweight child transforms.
    internal sealed class SU34EngineFans : SU34Feature
    {
        sealed class Geometry
        {
            internal Mesh Body, Blades;

            internal void Dispose()
            {
                if (Body) Object.Destroy(Body);
                if (Blades) Object.Destroy(Blades);
            }
        }

        static readonly Dictionary<Mesh, Geometry> cache = new Dictionary<Mesh, Geometry>();

        internal static void ClearCache()
        {
            foreach (var entry in cache.Values) entry.Dispose();
            cache.Clear();
        }

        static T[] Select<T>(T[] vertices, Layout spec)
        {
            var result = new T[spec.Count];
            Array.Copy(vertices, spec.Start, result, 0, spec.Count);
            return result;
        }

        static Geometry Shared(Mesh source, Layout spec)
        {
            if (source == null || source.vertexCount != spec.Vertices || source.subMeshCount != 1 ||
                !source.isReadable || source.name != (spec.Intake ? spec.Name + "_015" : spec.Name))
                return null;
            if (cache.TryGetValue(source, out var cached) && cached.Body && cached.Blades) return cached;
            var pivot = new Vector3(spec.X, spec.Y, spec.Z);
            var positions = Select(source.vertices, spec);
            uint hash = 2166136261u;
            for (int i = 0; i < positions.Length; i++)
            {
                Vector3 p = positions[i];
                hash = SU34FanLogic.Mix(SU34FanLogic.Mix(SU34FanLogic.Mix(hash, p.x), p.y), p.z);
                positions[i] = p - pivot;
            }
            if (hash != spec.Signature || !spec.Split(source.triangles, out var stationary, out var rotor))
                return null;

            var pair = new Geometry();
            try
            {
                pair.Body = Object.Instantiate(source);
                pair.Body.name = source.name + "_Housing";
                pair.Body.SetTriangles(stationary, 0, false);
                pair.Blades = new Mesh();
                pair.Blades.name = source.name + "_Rotor";
                pair.Blades.vertices = positions;
                pair.Blades.normals = Select(source.normals, spec);
                pair.Blades.tangents = Select(source.tangents, spec);
                pair.Blades.uv = Select(source.uv, spec);
                if (spec.Intake) pair.Blades.colors = Select(source.colors, spec);
                pair.Blades.SetTriangles(rotor, 0, true);
                pair.Blades.UploadMeshData(true);
                pair.Body.UploadMeshData(true);
                cache[source] = pair;
                return pair;
            }
            catch
            {
                pair.Dispose();
                throw;
            }
        }

        sealed class Rotor
        {
            internal UnitPart Part;
            internal MeshFilter Filter;
            internal Mesh Original, Housing;
            internal Transform Pivot;
            internal MeshRenderer Source, Visual;
            internal LODGroup Group;

            internal void Draw(Aircraft aircraft, Quaternion rotation, bool running)
            {
                if (!Visual || !Source || !Filter) return;
                bool visible = Source.enabled && !Source.forceRenderingOff && Filter.sharedMesh == Housing;
                if (Visual.enabled != visible) Visual.enabled = visible;
                if (!visible) return;
                // UnitPart applies livery and damage through the original renderer's material.
                var material = Source.sharedMaterial;
                if (Visual.sharedMaterial != material) Visual.sharedMaterial = material;
                if (running && Part && Part.parentUnit == aircraft && !Part.IsDetached())
                    Pivot.localRotation = rotation;
            }

            internal void Restore()
            {
                if (Filter && Filter.sharedMesh == Housing) Filter.sharedMesh = Original;
                if (Visual) Visual.enabled = false;
                if (Pivot) Object.Destroy(Pivot.gameObject);
            }
        }

        sealed class Side
        {
            internal UnitPart Part;
            internal Turbojet Jet;
            internal readonly List<Rotor> Rotors = new List<Rotor>(6);
            float phase;

            internal void Draw(Aircraft aircraft, float dt, float sign)
            {
                bool attached = Jet && Jet.isActiveAndEnabled && Part && Part.parentUnit == aircraft && !Part.IsDetached();
                // GetRPMRatio already includes native spool, idle and the coast after ignition loss.
                float rpm = attached ? Jet.GetRPMRatio() : 0f;
                float next = SU34FanLogic.Advance(phase, rpm, attached, dt);
                bool running = next != phase;
                phase = next;
                var rotation = Quaternion.AngleAxis(sign * phase, Vector3.forward);
                for (int i = 0; i < Rotors.Count; i++) Rotors[i].Draw(aircraft, rotation, running);
            }

            internal void Restore()
            {
                foreach (Rotor r in Rotors) r.Restore();
                Rotors.Clear();
                Jet = null;
                Part = null;
                phase = 0f;
            }
        }

        readonly Side left = new Side(), right = new Side();
        readonly Dictionary<LODGroup, LOD[]> originals = new Dictionary<LODGroup, LOD[]>();
        bool bound;
        int retries;

        public SU34EngineFans(SU34AircraftController controller) : base(controller, "EngineFanSpin") { }
        public override bool Enabled => !Failed && SU34Plugin.On(SU34Plugin.EngineFanSpin)
            && (owner.Mode == SU34SimMode.Local || owner.Mode == SU34SimMode.Remote);

        internal void ApplySwitch()
        {
            if (!Enabled) RestoreNative();
        }

        protected internal override void OnModeChanged(SU34SimMode previous, SU34SimMode current)
        {
            // Keep the same angle on a local/remote authority transfer.
            if (!Enabled) RestoreNative();
        }

        protected override void FrameStep(float dt)
        {
            if (!bound)
            {
                if (Aircraft.partLookup == null || Aircraft.partLookup.Count == 0)
                {
                    if (++retries >= 30) throw new InvalidOperationException("No model parts available for fan binding");
                    return;
                }
                Bind();
            }
            if (!(dt > 0)) return;
            left.Draw(Aircraft, dt, 1f);
            right.Draw(Aircraft, dt, -1f);
        }

        void Bind()
        {
            var fields = new List<MeshFilter>();
            var found = new Dictionary<string, MeshFilter>(StringComparer.Ordinal);
            foreach (var p in Aircraft.partLookup)
            {
                if (!p || p.parentUnit != Aircraft || p.IsDetached()) continue;
                p.GetComponentsInChildren<MeshFilter>(true, fields);
                foreach (var f in fields)
                {
                    string name = f.name;
                    if (name.StartsWith("Engine011_", StringComparison.Ordinal) ||
                        name.StartsWith("Ext012_IntakeDetail_", StringComparison.Ordinal)) found[name] = f;
                }
            }
            foreach (var spec in SU34FanLogic.Layouts)
            {
                if (!found.TryGetValue(spec.Name, out var f)) continue;
                var source = f.GetComponent<MeshRenderer>();
                var group = f.GetComponentInParent<LODGroup>(true);
                var part = f.GetComponentInParent<UnitPart>(true);
                if (!source || !group || !part || part.parentUnit != Aircraft) continue;
                Side side = spec.Right ? right : left;
                if (!spec.Intake)
                {
                    var engine = part.GetComponent<Turbojet>();
                    if (!engine || (side.Jet && side.Jet != engine)) continue;
                    side.Jet = engine;
                    side.Part = part;
                }
                var pair = Shared(f.sharedMesh, spec);
                if (pair == null)
                {
                    SU34Log.WarnOnce("fan-layout:" + spec.Name, "Unknown fan geometry, retaining static " + spec.Name);
                    continue;
                }
                var rotor = new Rotor { Part = part, Filter = f, Original = f.sharedMesh, Housing = pair.Body,
                                        Source = source, Group = group };
                side.Rotors.Add(rotor);
                var child = new GameObject("Blades") { layer = f.gameObject.layer };
                rotor.Pivot = child.transform;
                child.transform.SetParent(f.transform, false);
                child.transform.localPosition = new Vector3(spec.X, spec.Y, spec.Z);
                child.AddComponent<MeshFilter>().sharedMesh = pair.Blades;
                var visual = child.AddComponent<MeshRenderer>();
                rotor.Visual = visual;
                visual.sharedMaterial = source.sharedMaterial;
                visual.enabled = source.enabled;
                visual.shadowCastingMode = source.shadowCastingMode;
                visual.receiveShadows = source.receiveShadows;
                visual.renderingLayerMask = source.renderingLayerMask;
                visual.lightProbeUsage = source.lightProbeUsage;
                visual.reflectionProbeUsage = source.reflectionProbeUsage;
                if (!originals.ContainsKey(group)) originals.Add(group, group.GetLODs());
            }
            // Enroll each child in exactly the levels that reference its original renderer.
            // In particular, one intake detail mesh is reused by both LOD0 and LOD1.
            var enrolled = new HashSet<Rotor>();
            foreach (var entry in originals)
            {
                var levels = (LOD[])entry.Value.Clone();
                for (int i = 0; i < levels.Length; i++)
                {
                    var rr = new List<Renderer>(levels[i].renderers);
                    foreach (var side in new[] { left, right })
                    foreach (var r in side.Rotors)
                        if (r.Group == entry.Key && rr.Contains(r.Source))
                        {
                            rr.Add(r.Visual);
                            enrolled.Add(r);
                        }
                    levels[i].renderers = rr.ToArray();
                }
                entry.Key.SetLODs(levels);
            }
            if (enrolled.Count != left.Rotors.Count + right.Rotors.Count || enrolled.Count == 0)
                throw new InvalidOperationException("Could not match blade renderers to original detail levels");
            foreach (var rotor in enrolled) rotor.Filter.sharedMesh = rotor.Housing;
            bound = true;
            SU34Log.InfoOnce("fan-bind:" + enrolled.Count, $"Fan animation bound {enrolled.Count}/12 blade sets across both engines.");
        }

        protected override void RestoreNative()
        {
            foreach (var entry in originals)
                if (entry.Key) entry.Key.SetLODs(entry.Value);
            originals.Clear();
            left.Restore();
            right.Restore();
            bound = false;
            retries = 0;
        }
    }
}
