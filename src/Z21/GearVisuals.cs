using System.Collections.Generic;
using UnityEngine;

namespace Z21
{
    // Draws the trailing arm geometry over the native vertical wheel travel. The arm turns about
    // its pivot until the axle reaches the native wheel height, the shock strut telescopes between
    // the hull and the arm, and the tail fork casters below its knuckle. All pieces are rigid.
    // Everything hangs on the breakaway hinge, so a lost leg cannot stretch back to the aircraft.
    [DefaultExecutionOrder(-1000)]
    public sealed class GearVisuals : MonoBehaviour
    {
        public Transform wheel, lugs, arm, fork, barrel, piston, bearing;
        // Hinge space: metres from the arm pivot along the aircraft axes, at the drawn stance.
        public Vector3 axleRest, footRest, strutTop, knuckle, spinAxis;
        public bool casters;

        // The same points in art coordinates, used only while the meshes are sorted.
        Vector3 pivotArt, axleArt, footArt, topArt, knuckleArt;

        internal static GearVisuals Bind(Airframe frame, Transform aircraft, string owner)
        {
            var hinge = frame.Owner(owner, "Fixed");
            var g = hinge.gameObject.AddComponent<GearVisuals>();
            bool tail = g.casters = owner == "GearN";
            float side = owner == "GearL" ? -1f : 1f;
            g.pivotArt = tail ? Layout.TailStrutFront : Layout.Side(Layout.MainPivot, side);
            g.axleArt = tail ? Layout.TailWheel : Layout.Side(Layout.MainWheel, side);
            g.footArt = tail ? Layout.TailKnuckle : Layout.Side(Layout.MainStrutFoot, side);
            g.topArt = tail ? Layout.TailStrutTop : Layout.Side(Layout.MainStrutTop, side);
            g.knuckleArt = tail ? Layout.TailKnuckle : g.axleArt;

            g.bearing = hinge.parent;
            g.wheel = frame.Owner(owner, "Wheel");
            g.axleRest = g.axleArt - g.pivotArt;
            g.footRest = g.footArt - g.pivotArt;
            g.strutTop = g.topArt - g.pivotArt;
            g.knuckle = g.knuckleArt - g.pivotArt;
            g.HubPose(out _, out g.spinAxis);

            Transform Node(string name, Vector3 at, Quaternion turn)
            {
                var t = new GameObject(owner + name).transform;
                t.SetParent(hinge, false);
                t.localPosition = at;
                t.localRotation = turn;
                return t;
            }
            var along = Quaternion.LookRotation(g.footRest - g.strutTop, Vector3.right);
            g.lugs = Node("_Lugs", Vector3.zero, Quaternion.identity);
            g.arm = Node("_Arm", Vector3.zero, Quaternion.identity);
            g.barrel = Node("_Barrel", g.strutTop, along);
            g.piston = Node("_Piston", g.footRest, along);
            if (tail) g.fork = Node("_Fork", g.knuckle, Quaternion.identity);
            return g;
        }

        // Native hub centre and spin axis in hinge space. The wheel's own offset is ours and is
        // left out. Reading the axis rather than wheel.forward excludes rolling.
        void HubPose(out Vector3 centre, out Vector3 axis)
        {
            centre = Vector3.zero;
            axis = wheel.localRotation * Vector3.right;
            for (var p = wheel.parent; p && p != transform; p = p.parent)
            {
                centre = p.localPosition + p.localRotation * Vector3.Scale(p.localScale, centre);
                axis = p.localRotation * Vector3.Scale(p.localScale, axis);
            }
        }

        internal void Pose()
        {
            if (!wheel || !bearing || transform.parent != bearing) return;
            HubPose(out var hub, out var axis);
            float steer = casters ? Vector3.SignedAngle(spinAxis, axis, Vector3.up) : 0f;
            var swing = Quaternion.AngleAxis(steer, Vector3.up);
            var leg = knuckle + swing * (axleRest - knuckle);

            // Turn the leg about the pivot until the axle is at the native height.
            float reach = Mathf.Sqrt(leg.y * leg.y + leg.z * leg.z);
            float rest = Mathf.Atan2(leg.z, leg.y);
            float open = Mathf.Acos(Mathf.Clamp(hub.y / reach, -1f, 1f));
            float a = Mathf.DeltaAngle(0f, (open - rest) * Mathf.Rad2Deg);
            float b = Mathf.DeltaAngle(0f, (-open - rest) * Mathf.Rad2Deg);
            var turn = Quaternion.AngleAxis(Mathf.Abs(a) < Mathf.Abs(b) ? a : b, Vector3.right);

            arm.localRotation = turn;
            if (fork)
            {
                fork.localPosition = turn * knuckle;
                fork.localRotation = turn * swing;
            }
            wheel.position = transform.TransformPoint(turn * leg);
            var foot = turn * footRest;
            var along = Quaternion.LookRotation(foot - strutTop, Vector3.right);
            barrel.localRotation = along;
            piston.localPosition = foot;
            piston.localRotation = along;
        }

        // Native suspension steps in FixedUpdate. Also cover previews and the spawn frame.
        void OnEnable() => Pose();
        void Update() => Pose();
        void LateUpdate() => Pose();

        // Distance seen from the side. The hull pins run across the aircraft.
        static float Side(Vector3 v) => Mathf.Sqrt(v.y * v.y + v.z * v.z);

        static float Gap(Vector3 p, Vector3 a, Vector3 b)
        {
            var ab = b - a;
            return (p - a - ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude)).magnitude;
        }

        // The payload batches all metal of a leg by material. Recover whole islands and give each
        // to the member whose centre line it follows, so new detail needs no table here. Vertices
        // are welded by position for connectivity only; split normals and UVs stay in the mesh.
        internal Transform[] Parts(Vector3[] vertices, int[] triangles, out bool[] distant)
        {
            var parent = new int[vertices.Length];
            var shared = new Dictionary<Vector3, int>();
            int Root(int i)
            {
                while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; }
                return i;
            }
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!shared.TryGetValue(vertices[i], out int first)) shared.Add(vertices[i], first = i);
                parent[i] = first;
            }
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int a = Root(triangles[i]);
                parent[Root(triangles[i + 1])] = a;
                parent[Root(triangles[i + 2])] = a;
            }
            var islands = new Dictionary<int, List<Vector3>>();
            for (int i = 0; i < vertices.Length; i++)
            {
                int id = Root(i);
                if (!islands.TryGetValue(id, out var list)) islands[id] = list = new List<Vector3>();
                list.Add(vertices[i]);
            }
            var part = new Dictionary<int, Transform>();
            var far = new HashSet<int>();
            foreach (var pair in islands)
            {
                var box = new Bounds(pair.Value[0], Vector3.zero);
                float onArm = 0f, onShock = 0f, onFork = 0f, fromPivot = 0f, fromTop = 0f, along = 0f, span = 0f;
                var shock = footArt - topArt;
                foreach (var p in pair.Value)
                {
                    box.Encapsulate(p);
                    onArm += casters ? Gap(p, pivotArt, knuckleArt)
                        : Mathf.Min(Gap(p, pivotArt, footArt), Gap(p, footArt, axleArt));
                    onShock += Gap(p, topArt, footArt);
                    if (casters) onFork += Gap(p, knuckleArt, axleArt);
                    along += Vector3.Dot(p - topArt, shock) / shock.sqrMagnitude;
                    fromPivot = Mathf.Max(fromPivot, Side(p - pivotArt));
                    fromTop = Mathf.Max(fromTop, Side(p - topArt));
                    span = Mathf.Max(span, Mathf.Abs(p.x));
                }
                // Brackets sit around the two hull pins. Gaiters and hoses stand off the shock tube.
                float reach = casters ? .14f : .195f;
                Transform node;
                // The fairing around the main pivot tube stays with the hull.
                bool fairing = !casters && fromPivot < .32f && span < Mathf.Abs(pivotArt.x) - .09f;
                if (fromPivot < reach || fromTop < reach || fairing) node = lugs;
                else if (casters && onFork <= onArm && onFork <= onShock) node = fork;
                else if (onArm * .95f <= onShock) node = arm;
                else if (!casters && onShock > .060f * pair.Value.Count) node = lugs;
                else node = along / pair.Value.Count < .56f ? barrel : piston;
                part[pair.Key] = node;
                // The last level keeps every load-bearing silhouette and drops only fasteners.
                if (box.size.magnitude > (casters ? .09f : .14f)) far.Add(pair.Key);
            }
            var parts = new Transform[vertices.Length];
            distant = new bool[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                parts[i] = part[Root(i)];
                distant[i] = far.Contains(Root(i));
            }
            return parts;
        }
    }
}
