using System;
using System.Collections.Generic;
using UnityEngine;

namespace ArmoryRuntime
{
    // Only affect the visual child. Nothing here moves a game hardpoint,
    // a collider, a parent prefab, a release transform or a gameplay component.
    internal static partial class WestDisplay
    {
        sealed class Pose
        {
            internal readonly Vector3 Origin, Position, Scale;
            internal readonly Vector4 Fold;
            internal readonly int Tint;
            internal readonly Vector3[] Fillets;
            internal Pose(Vector3 origin, Vector3 position, Vector3 scale, Vector4 fold, int tint=0, Vector3[] fillets=null)
            {
                Origin=origin; Position=position; Scale=scale; Fold=fold; Tint=tint; Fillets=fillets;
            }
        }

        internal static void Flight(string key, Transform display)
        {
            if (!GrownSizes.TryGetValue(key, out var size) && !VisualSizes.TryGetValue(key, out size)) return;
            var parent = display.parent.lossyScale;
            if (Mathf.Min(Mathf.Abs(parent.x), Mathf.Min(Mathf.Abs(parent.y), Mathf.Abs(parent.z))) < .0001f) return;
            var center = display.GetComponent<MeshFilter>().sharedMesh.bounds.center;
            var pivot = display.localPosition + Vector3.Scale(center, display.localScale);
            display.localScale = new Vector3(size.x / Mathf.Abs(parent.x), size.y / Mathf.Abs(parent.y), size.z / Mathf.Abs(parent.z));
            display.localPosition = pivot - Vector3.Scale(center, display.localScale);
        }

        internal static void Mounted(string key, Transform root, List<Transform> views)
        {
            var sources = views.ConvertAll(v => v.GetComponent<MeshFilter>().sharedMesh);
            Place(key, root, views);
            Grow(key, root, views, sources);
        }

        // Several aircraft mods copy these rounds into close-packed racks, or measure the mount
        // against a bay, while the game loads. So the template keeps its size, and the larger
        // open-pylon display is applied when a mount is put on an aircraft.
        static void Grow(string key, Transform root, List<Transform> views, List<Mesh> sources)
        {
            if (!Grown.TryGetValue(key, out var poses)) return;
            var matches = Match(key, root, views, poses);
            if (matches == null) return;
            var display = root.gameObject.AddComponent<GrownDisplay>();
            display.views = views.ToArray();
            display.positions = matches.ConvertAll(p => p.Position).ToArray();
            display.scales = matches.ConvertAll(p => p.Scale).ToArray();
            display.meshes = new Mesh[views.Count];
            for (int i = 0; i < views.Count; i++)
            {
                var pose = matches[i];
                bool plain = pose.Fillets == null && pose.Fold.y == 1f && pose.Fold.w == 1f;
                display.meshes[i] = plain ? sources[i] : Joined(sources[i], pose);
            }
        }

        // The newest weapons get their true size and sit against the rack once a mount is put on an
        // aircraft. The poses come with the art file; bays keep the native outline.
        internal static void Seated(string key, Transform root, List<Transform> views)
        {
            if (!DetailArt.Seats.TryGetValue(key, out var seats)) return;
            var poses = Array.ConvertAll(seats, s => new Pose(s.Origin, s.Position, s.Scale, new Vector4(0f, 1f, 0f, 1f), 0, s.Posts));
            var matches = Match(key, root, views, poses);
            if (matches == null) return;
            var display = root.gameObject.AddComponent<SeatedDisplay>();
            display.key = key;
            display.views = views.ToArray();
            display.seats = matches.ConvertAll(p => Array.IndexOf(poses, p)).ToArray();
        }

        static readonly Dictionary<(string, int), Mesh> seatMeshes = new Dictionary<(string, int), Mesh>();

        internal static void Seat(string key, int index, Transform view)
        {
            if (!DetailArt.Seats.TryGetValue(key, out var seats) || index < 0 || index >= seats.Length) return;
            var seat = seats[index];
            view.localPosition = seat.Position;
            view.localScale = seat.Scale;
            if (seat.Roll != 0f) view.localRotation = Quaternion.Euler(0f, 0f, seat.Roll);
            if (seat.Posts == null) return;
            var filter = view.GetComponent<MeshFilter>();
            if (!seatMeshes.TryGetValue((key, index), out var mesh))
                seatMeshes.Add((key, index), mesh = Joined(filter.sharedMesh, new Pose(seat.Origin, seat.Position, seat.Scale, new Vector4(0f, 1f, 0f, 1f), 0, seat.Posts)));
            filter.sharedMesh = mesh;
        }

        // The space a round takes up beside its rack, in the frame of its parent.
        internal static Bounds Space(Transform view)
        {
            var box = view.GetComponent<MeshFilter>().sharedMesh.bounds;
            return new Bounds(view.localPosition + Vector3.Scale(box.center, view.localScale), Vector3.Scale(box.size, view.localScale));
        }

        // The FB-62 and the J-36 hang pylon mounts behind closed doors. There a round stays inside the
        // outline that the station was checked with, or inside the smaller of the two bays, whichever
        // leaves more room. Its top stays on the rack.
        const float BaySide = .29f, BayDepth = .53f;

        internal static void Stow(Transform root, Transform view, Bounds outline)
        {
            var home = view.parent;
            var at = root.InverseTransformPoint(home.position);
            // Every rack of the newest weapons sits straight and unscaled in its mount.
            if ((root.InverseTransformVector(home.right) - Vector3.right).sqrMagnitude > 1e-4f ||
                (root.InverseTransformVector(home.up) - Vector3.up).sqrMagnitude > 1e-4f || view.localRotation != Quaternion.identity) return;
            var now = Space(view);
            float side = Mathf.Max(outline.extents.x, BaySide - Mathf.Abs(at.x));
            float floor = Mathf.Min(outline.min.y, -BayDepth - at.y);
            float slim = Mathf.Min(1f, Mathf.Min(side / now.extents.x, (now.max.y - floor) / now.size.y));
            if (!(slim > .3f && slim < .99f)) return;
            var scale = Vector3.Scale(view.localScale, new Vector3(slim, slim, 1f));
            var box = view.GetComponent<MeshFilter>().sharedMesh.bounds;
            view.localPosition = new Vector3(now.center.x - box.center.x * scale.x, now.max.y - box.max.y * scale.y, view.localPosition.z);
            view.localScale = scale;
        }

        static List<Pose> Match(string key, Transform root, List<Transform> views, Pose[] poses)
        {
            // Bind by original prefab position, never the order of child objects.
            // Keep the generic fit if another content pack has replaced this template.
            if (poses.Length != views.Count) { Mismatch(key); return null; }
            var matches = new List<Pose>(views.Count);
            foreach (var view in views)
            {
                var origin = root.InverseTransformPoint(view.parent.position);
                var pose = Array.Find(poses, p => (p.Origin - origin).sqrMagnitude < .0001f);
                if (pose == null || matches.Contains(pose)) { Mismatch(key); return null; }
                matches.Add(pose);
            }
            return matches;
        }

        static void Place(string key, Transform root, List<Transform> views)
        {
            if (!Layout.TryGetValue(key, out var poses)) return;
            var matches = Match(key, root, views, poses);
            if (matches == null) return;
            // Reuse identical geometry across repeated copies in one prefab.
            Dictionary<Vector4, Mesh> folded = null;
            for (int i = 0; i < views.Count; i++)
            {
                var view = views[i];
                var pose = matches[i];
                view.localPosition = pose.Position;
                view.localScale = pose.Scale;
                if (pose.Fillets == null && pose.Fold.y == 1f && pose.Fold.w == 1f) continue;
                var filter = view.GetComponent<MeshFilter>();
                if (pose.Fillets != null)
                {
                    filter.sharedMesh = Joined(filter.sharedMesh, pose);
                    continue;
                }
                folded ??= new Dictionary<Vector4, Mesh>();
                if (!folded.TryGetValue(pose.Fold, out var mesh))
                    folded.Add(pose.Fold, mesh = Joined(filter.sharedMesh, pose));
                filter.sharedMesh = mesh;
            }
        }

        static void Mismatch(string key) =>
            ArmoryPlugin.Log.LogWarning("Using original visual fit for changed mount " + key);

        // Combine the modeled transition with the visible mesh. This keeps it
        // in the existing material and renderer and out of the flight copy.
        static Mesh Joined(Mesh source, Pose pose)
        {
            var p = new List<Vector3>(source.vertices);
            var n = new List<Vector3>(source.normals);
            var uv = new List<Vector2>(source.uv);
            var t = new List<int>(source.triangles);
            // Textured art names a plain painted patch; the simple models use a palette vertex.
            var detail = DetailArt.Of(source);
            var tangents = new List<Vector4>(source.tangents);
            if (tangents.Count == 0) tangents = null; // the simple models have none
            var tint = detail != null ? detail.Paint : uv[pose.Tint];
            var edge = detail != null ? tint : source.name == "West_SCRAMJET" || source.name == "West_SEAWRAITH" ? uv[0] : tint;
            // Tight layouts compact the outer silhouette of the carried art only.
            // Leave the central profile intact and transform its normals consistently.
            var f = pose.Fold;
            Vector3 Tuck(Vector3 pt)
            {
                if (f.y != 1f && Mathf.Abs(pt.x) > f.x) pt.x = Mathf.Sign(pt.x) * (f.x + (Mathf.Abs(pt.x) - f.x) * f.y);
                if (f.w != 1f && Mathf.Abs(pt.y) > f.z) pt.y = Mathf.Sign(pt.y) * (f.z + (Mathf.Abs(pt.y) - f.z) * f.w);
                return pt;
            }
            if (f.y != 1f || f.w != 1f)
                for (int i = 0; i < p.Count; ++i)
                {
                    var pt = p[i];
                    var normal = n[i];
                    if (f.y != 1f && Mathf.Abs(pt.x) > f.x) normal.x /= f.y;
                    if (f.w != 1f && Mathf.Abs(pt.y) > f.z) normal.y /= f.w;
                    p[i] = Tuck(pt);
                    n[i] = normal.normalized;
                }
            var v = pose.Fillets ?? Array.Empty<Vector3>();
            var paint = tint;
            void Face(int a, int b, int c)
            {
                // Normalize small bevels before Unity's default near-zero cutoff.
                var cross = Vector3.Cross(v[b]-v[a], v[c]-v[a]);
                var normal = cross / cross.magnitude;
                int start=p.Count;
                p.Add(v[a]); p.Add(v[b]); p.Add(v[c]);
                n.Add(normal); n.Add(normal); n.Add(normal);
                uv.Add(paint); uv.Add(paint); uv.Add(paint);
                if (tangents != null)
                {
                    var along = Vector3.Cross(normal, Mathf.Abs(normal.z) < .9f ? Vector3.forward : Vector3.right).normalized;
                    for (int k = 0; k < 3; k++) tangents.Add(new Vector4(along.x, along.y, along.z, 1f));
                }
                t.Add(start); t.Add(start+1); t.Add(start+2);
            }
            for (int start=0; start<v.Length; start+=32)
            {
                paint = tint;
                for (int i=1; i<7; i++)
                {
                    Face(start,start+i,start+i+1);
                    Face(start+24,start+25+i,start+24+i);
                }
                for (int row=0; row<3; row++)
                    for (int i=0; i<8; i++)
                    {
                        paint = row==1 ? tint : edge;
                        int a=start+row*8+i, b=start+row*8+((i+1)%8);
                        Face(a,a+8,b+8); Face(a,b+8,b);
                    }
            }
            var mesh = new Mesh { name = source.name + "_Mounted", subMeshCount=1 };
            mesh.SetVertices(p); mesh.SetNormals(n); mesh.SetUVs(0,uv);
            if (tangents != null) mesh.SetTangents(tangents);
            mesh.SetTriangles(t,0);
            mesh.RecalculateBounds();
            if (detail != null)
            {
                // The stored box of the source is what racks and bays were measured with.
                var box = new Bounds();
                box.SetMinMax(Tuck(source.bounds.min), Tuck(source.bounds.max));
                foreach (var corner in v) box.Encapsulate(corner);
                mesh.bounds = box;
                mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
                var far = DetailArt.FarOf(source);
                if (far && (f.y != 1f || f.w != 1f))
                {
                    far = Joined(far, new Pose(pose.Origin, pose.Position, pose.Scale, f));
                    far.hideFlags = HideFlags.DontUnloadUnusedAsset;
                }
                DetailArt.SetFar(mesh, far);
            }
            return mesh;
        }
    }

    // Holds the open-pylon display of one mount. Awake runs only on a mount that is really
    // spawned, because the templates live under an inactive library object.
    public sealed class GrownDisplay : MonoBehaviour
    {
        public Transform[] views;
        public Vector3[] positions, scales;
        public Mesh[] meshes;

        void Awake()
        {
            if (views == null || positions == null || scales == null || meshes == null) return;
            for (int i = 0; i < views.Length; i++)
            {
                var view = views[i];
                if (!view || !meshes[i]) continue;
                view.localPosition = positions[i];
                view.localScale = scales[i];
                view.GetComponent<MeshFilter>().sharedMesh = meshes[i];
            }
        }
    }

    // True-size display of the newest weapons on one mount, applied when the mount is really spawned.
    public sealed class SeatedDisplay : MonoBehaviour
    {
        public string key;
        public Transform[] views;
        public int[] seats;
        Bounds[] outlines;
        static readonly System.Reflection.FieldInfo station = HarmonyLib.AccessTools.Field(typeof(Weapon), "hardpoint");

        void Awake()
        {
            if (views == null || seats == null || views.Length != seats.Length) return;
            outlines = new Bounds[views.Length];
            for (int i = 0; i < views.Length; i++)
            {
                if (!views[i]) continue;
                outlines[i] = WestDisplay.Space(views[i]);
                WestDisplay.Seat(key, seats[i], views[i]);
            }
        }

        // The hardpoint is known once the mount has been attached. Bay mounts and pallets have their own poses.
        void Start()
        {
            if (outlines == null || key.EndsWith("_internal", StringComparison.Ordinal) || key.Contains("_Pallet")) return;
            var weapon = GetComponentInChildren<Weapon>(true);
            var doors = weapon ? (station?.GetValue(weapon) as Hardpoint)?.bayDoors : null;
            if (doors == null || doors.Length == 0) return;
            for (int i = 0; i < views.Length; i++)
                if (views[i]) WestDisplay.Stow(transform, views[i], outlines[i]);
        }
    }
}
