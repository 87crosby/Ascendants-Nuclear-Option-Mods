using System.Collections.Generic;
using UnityEngine;

namespace PALA36Runtime
{
    // The 0.4.0 metal mesh combines a stationary raked piston and a swivelling axle.
    // Keep the original renderers and LOD groups. Only compensate the rigid piston and
    // torque link, leaving the tyres, axle and all native transforms under normal steering.
    internal sealed class PALA36NoseGear : PALA36Feature
    {
        Transform axle, oleo;
        readonly List<Support> supports = new List<Support>(3);
        Quaternion previous = Quaternion.identity;
        bool bound;

        internal PALA36NoseGear(PALA36AircraftController controller) : base(controller, "NoseGear") { }
        public override bool Enabled => !bound || (axle != null && oleo != null);

        protected override void FrameStep(float dt)
        {
            if (!bound)
            {
                bound = true;
                var forebody = owner.Parts.Find(PALA36Names.Forebody);
                const string leg = PALA36Names.NoseGear;
                if (forebody != null) axle = forebody.transform.Find(leg + "/" + leg + "_Unsprung");
                if (axle != null) oleo = axle.Find(leg + "_Oleo");
                if (oleo == null) return;
            }
            Quaternion yaw = axle.localRotation;
            if (yaw.Equals(previous)) return;
            previous = yaw;
            Quaternion rake = oleo.localRotation;
            Vector3 pivot = Quaternion.Inverse(rake) * -oleo.localPosition;
            if (supports.Count == 0)
            {
                // Allocate private meshes only for aircraft that actually steer.
                foreach (string suffix in new[] { "", "_LOD1", "_LOD2" })
                {
                    var visual = oleo.Find("NoseGear_Oleo" + suffix);
                    if (visual == null) continue;
                    var filter = visual.GetComponent<MeshFilter>();
                    if (filter != null && filter.sharedMesh != null && filter.sharedMesh.isReadable)
                        supports.Add(new Support(filter, pivot));
                }
                if (supports.Count == 0) { oleo = null; return; }
            }
            Quaternion correction = Quaternion.Inverse(rake) * Quaternion.Inverse(yaw) * rake;
            foreach (var support in supports) support.Pose(correction, pivot);
        }

        sealed class Support
        {
            readonly MeshFilter filter;
            readonly Mesh source, mesh;
            readonly Vector3[] rest, positions, normals, restNormals;
            readonly Vector4[] restTangents, tangents;
            readonly List<int> fixedVertices = new List<int>();

            internal Support(MeshFilter filter, Vector3 pivot)
            {
                this.filter = filter;
                source = filter.sharedMesh;
                rest = source.vertices;
                restNormals = source.normals;
                restTangents = source.tangents;
                positions = (Vector3[])rest.Clone();
                normals = (Vector3[])restNormals.Clone();
                tangents = (Vector4[])restTangents.Clone();
                // mod_gear._nose: the last axle ring ends at 92 mm and the first
                // slider ring starts at 112 mm. Select complete faces including the
                // low ends of the barrel. All three LODs have disjoint vertex sets.
                float cut = pivot.y + .10f;
                var triangles = source.triangles;
                var piston = new bool[rest.Length];
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                    if (rest[a].y > cut || rest[b].y > cut || rest[c].y > cut)
                        piston[a] = piston[b] = piston[c] = true;
                }
                for (int i = 0; i < piston.Length; i++) if (piston[i]) fixedVertices.Add(i);
                mesh = Object.Instantiate(source);
                mesh.MarkDynamic();
                filter.sharedMesh = mesh;
            }

            internal void Pose(Quaternion q, Vector3 pivot)
            {
                if (mesh == null) return;
                foreach (int i in fixedVertices)
                {
                    positions[i] = pivot + q * (rest[i] - pivot);
                    if (restNormals.Length != 0) normals[i] = q * restNormals[i];
                    if (restTangents.Length == 0) continue;
                    Vector3 tangent = q * (Vector3)restTangents[i];
                    tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, restTangents[i].w);
                }
                mesh.vertices = positions;
                if (normals.Length != 0) mesh.normals = normals;
                if (tangents.Length != 0) mesh.tangents = tangents;
            }

            internal void Release(bool restore)
            {
                if (restore && filter != null && filter.sharedMesh == mesh) filter.sharedMesh = source;
                if (mesh != null) Object.Destroy(mesh);
            }
        }

        protected override void RestoreNative() { foreach (var s in supports) s.Release(true); supports.Clear(); }
        protected override void ReleaseOnTeardown() { foreach (var s in supports) s.Release(false); supports.Clear(); }
    }
}
