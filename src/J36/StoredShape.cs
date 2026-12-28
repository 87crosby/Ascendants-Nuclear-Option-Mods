using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace J36
{
    // Heron, Ibis and Pearl have fins wider than a main bay lane. Each one hangs there with
    // its fins folded and opens them after release. Only the copy on this aircraft changes.
    // The catalog item, its colliders, mass and flight model stay as they are.
    internal sealed class StoredShape : MonoBehaviour
    {
        // Distances in metres in station axes. Core is the body around the weapon's own axis.
        const float Core = .213f, Half = .25f, Floor = -.615f;
        static readonly HashSet<string> Folding = new HashSet<string> {"EastArt_HERON", "EastArt_IBIS", "EastArt_PEARL"};
        static readonly Dictionary<(Mesh, int, int), Mesh> made = new Dictionary<(Mesh, int, int), Mesh>();
        static readonly HashSet<Mesh> ours = new HashSet<Mesh>();
        bool changed = true;

        internal static void Watch(GameObject station) => station.AddComponent<StoredShape>();

        void OnTransformChildrenChanged() => changed = true;

        void LateUpdate()
        {
            // A new mount applies its own open pylon display while it is created, so fold it afterwards.
            if (!changed) return;
            changed = false;
            foreach (Transform store in transform)
                foreach (var filter in store.GetComponentsInChildren<MeshFilter>(true))
                {
                    var mesh = filter.sharedMesh;
                    if (mesh && Folding.Contains(filter.name) && !ours.Contains(mesh) && mesh.isReadable)
                        filter.sharedMesh = Folded(mesh, Pose(store, filter.transform));
                }
        }

        // Extent of every visible part as it hangs in the bay: low x, y, z, then high x, y, z.
        // Null means that nothing is visible or that a wide item cannot be folded.
        internal static float[] Of(GameObject model)
        {
            Vector3 lo = Vector3.one * float.MaxValue, hi = -lo;
            bool found = false;
            bool Add(string name, Mesh mesh, Matrix4x4 pose)
            {
                if (Folding.Contains(name))
                {
                    if (!mesh.isReadable) return false;
                    mesh = Folded(mesh, pose);
                }
                var box = mesh.bounds;
                for (int i = 0; i < 8; ++i)
                {
                    var p = pose.MultiplyPoint3x4(box.center + Vector3.Scale(box.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p);
                }
                return found = true;
            }
            var root = model.transform;
            foreach (var child in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!child.sharedMesh || !child.TryGetComponent<MeshRenderer>(out var shown) || !shown.enabled) continue;
                if (!Add(child.name, child.sharedMesh, Pose(root, child.transform))) return null;
            }
            // Armory keeps the catalog item small and enlarges some rounds once they are on an aircraft.
            foreach (var part in model.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (!part || part.GetType().Name != "GrownDisplay") continue;
                var data = Traverse.Create(part);
                var views = data.Field("views").GetValue<Transform[]>();
                var places = data.Field("positions").GetValue<Vector3[]>();
                var scales = data.Field("scales").GetValue<Vector3[]>();
                var meshes = data.Field("meshes").GetValue<Mesh[]>();
                if (views == null || places == null || scales == null || meshes == null) return null;
                for (int i = 0; i < views.Length; ++i)
                {
                    if (!views[i] || !meshes[i]) continue;
                    var pose = Pose(root, views[i].parent) * Matrix4x4.TRS(places[i], views[i].localRotation, scales[i]);
                    if (!Add(views[i].name, meshes[i], pose)) return null;
                }
            }
            return found ? new[] {lo.x, lo.y, lo.z, hi.x, hi.y, hi.z} : null;
        }

        // From local values, so the result does not depend on where the aircraft is.
        static Matrix4x4 Pose(Transform root, Transform t)
        {
            var m = Matrix4x4.identity;
            for (; t && t != root; t = t.parent) m = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * m;
            return m;
        }

        static Mesh Folded(Mesh source, Matrix4x4 pose)
        {
            var key = (source, Mathf.RoundToInt(pose.m13 * 1000), Mathf.RoundToInt(pose.m00 * 1000));
            if (made.TryGetValue(key, out var done) && done) return done;
            var points = source.vertices;
            var normals = source.normals;
            float axis = pose.m13, half = 0, depth = 0;
            for (int i = 0; i < points.Length; ++i)
            {
                points[i] = pose.MultiplyPoint3x4(points[i]);
                half = Mathf.Max(half, Mathf.Abs(points[i].x));
                depth = Mathf.Max(depth, axis - points[i].y);
            }
            float room = axis - Floor;
            float across = half <= Half ? 1 : (Half - Core) / (half - Core);
            float down = depth <= room ? 1 : Mathf.Max(.02f, (room - Core) / (depth - Core));
            var back = pose.inverse;
            var turn = back.transpose;
            var unturn = pose.transpose;
            for (int i = 0; i < points.Length; ++i)
            {
                var p = points[i];
                var n = normals.Length == points.Length ? turn.MultiplyVector(normals[i]) : Vector3.zero;
                if (Mathf.Abs(p.x) > Core)
                {
                    p.x = Mathf.Sign(p.x) * (Core + (Mathf.Abs(p.x) - Core) * across);
                    n.x /= across;
                }
                if (axis - p.y > Core)
                {
                    p.y = axis - Core - (axis - p.y - Core) * down;
                    n.y /= down;
                }
                points[i] = back.MultiplyPoint3x4(p);
                if (normals.Length == points.Length) normals[i] = unturn.MultiplyVector(n).normalized;
            }
            var mesh = Instantiate(source);
            mesh.name = source.name + "_folded";
            mesh.vertices = points;
            if (normals.Length == points.Length) mesh.normals = normals;
            mesh.RecalculateBounds();
            made[key] = mesh;
            ours.Add(mesh);
            return mesh;
        }
    }
}
