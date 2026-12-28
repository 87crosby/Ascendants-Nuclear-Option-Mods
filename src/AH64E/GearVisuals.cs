using System;
using System.Collections.Generic;
using UnityEngine;

namespace AH64E
{
    // Pins of one leg in body axes (right, up, forward, ground datum 0). They
    // follow from Dims by the same rules as Art/gear.py: the main arm ends .16 m
    // inboard of the hub, its strut pin sits 1.65 wheel radii up the arm. The tail
    // fork swivels .65 radii ahead of and 1.5 radii above the hub, and the tail
    // strut ends .6 radii ahead of and .5 radii above that swivel. A guard plate
    // hangs on the fork; guardLow to guardTip is its lower edge.
    internal sealed class GearLinks
    {
        internal const int Arm = 0, Upper = 1, Lower = 2, Fork = 3;
        internal readonly bool tail;
        internal readonly Vector3 pivot, hub, end, pin, top;
        readonly Vector3 guardLow, guardTip;
        readonly float reach, rest;

        internal GearLinks(string owner)
        {
            tail = owner == "GearN";
            float side = owner == "GearL" ? -1f : 1f;
            float radius = tail ? Dims.WheelRadiusN : Dims.WheelRadiusR;
            hub = tail ? Dims.WheelN : Dims.Mirror(Dims.WheelR, side);
            pivot = tail ? Dims.TailPivot : Dims.Mirror(Dims.MainPivot, side);
            top = tail ? Dims.TailStrutTop : Dims.Mirror(Dims.MainStrutTop, side);
            end = hub + (tail ? new Vector3(0f, 1.5f * radius, .65f * radius) : new Vector3(-side * .16f, 0f, 0f));
            pin = end + (tail ? new Vector3(0f, .5f * radius, .6f * radius) : (pivot - end).normalized * radius * 1.65f);
            guardLow = hub + new Vector3(0f, -.45f * radius, radius);
            guardTip = hub + new Vector3(0f, 1.1f * radius, 3f * radius);
            float rise = hub.y - pivot.y, run = hub.z - pivot.z;
            reach = Mathf.Sqrt(rise * rise + run * run);
            rest = Mathf.Asin(rise / reach);
        }

        // Rotation of the arm about its transverse pivot that brings the hub to this height.
        internal float Angle(float hubHeight) => Mathf.Asin(Mathf.Clamp((hubHeight - pivot.y) / reach, -1f, 1f)) - rest;

        internal Vector3 Turn(Vector3 point, float angle)
        {
            var v = point - pivot;
            float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            return pivot + new Vector3(v.x, v.y * c - v.z * s, v.y * s + v.z * c);
        }

        static float Distance(Vector3 p, Vector3 a, Vector3 b)
        {
            var d = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, d) / d.sqrMagnitude);
            return (p - a - d * t).magnitude;
        }

        float Length(int link) => link == Arm ? (end - pivot).magnitude : link == Fork ? (hub - end).magnitude : (pin - top).magnitude;

        // The payload batches the parts of a leg by material. Recover the closed
        // islands and give each to the link whose centre line it follows. Both
        // halves of the strut share a line: only the upper half reaches the first
        // quarter below the top pin. Positions are welded for connectivity only.
        // distant = the island spans a good part of its own link, so the last LOD
        // keeps the body of every link and leaves out the fittings.
        internal byte[] Sort(Vector3[] vertices, int[] triangles, out bool[] distant)
        {
            var parent = new int[vertices.Length];
            var shared = new Dictionary<Vector3, int>();
            int Root(int i)
            {
                while (parent[i] != i) i = parent[i] = parent[parent[i]];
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
            var islands = new Dictionary<int, List<int>>();
            for (int i = 0; i < vertices.Length; i++)
            {
                int id = Root(i);
                if (!islands.TryGetValue(id, out var list)) islands.Add(id, list = new List<int>());
                list.Add(i);
            }
            var inboard = pivot - new Vector3(hub.x - pivot.x, 0f, 0f);
            var link = new byte[vertices.Length];
            distant = new bool[vertices.Length];
            foreach (var island in islands.Values)
            {
                float arm = 0f, strut = 0f, fork = 0f, start = 1f;
                var low = vertices[island[0]];
                var high = low;
                foreach (int i in island)
                {
                    var p = vertices[i];
                    low = Vector3.Min(low, p);
                    high = Vector3.Max(high, p);
                    strut += Distance(p, top, pin);
                    start = Mathf.Min(start, Vector3.Dot(p - top, pin - top) / (pin - top).sqrMagnitude);
                    if (tail)
                    {
                        arm += Mathf.Min(Distance(p, pivot, pin), Distance(p, pin, end));
                        fork += Mathf.Min(Distance(p, end, hub), Distance(p, guardLow, guardTip));
                    }
                    else arm += Mathf.Min(Mathf.Min(Distance(p, inboard, pivot), Distance(p, pivot, end)), Distance(p, end, hub));
                }
                int own = Arm;
                if (tail && fork * 1.25f < arm && fork < strut) own = Fork;
                else if (strut < arm) own = start < .25f ? Upper : Lower;
                bool far = (high - low).magnitude > .4f * Length(own);
                foreach (int i in island) { link[i] = (byte)own; distant[i] = far; }
            }
            return link;
        }
    }

    // LandingGear owns springs, steering and wheel spin; it slides the unsprung
    // hub straight up and down. Here the real linkage follows that height: rigid
    // arm, telescoping strut, castering tail fork. The visible wheel moves along
    // the arc of its arm, never the physical hub. All nodes stay on the breakaway
    // hinge, so a detached leg keeps its last pose.
    [DefaultExecutionOrder(-1000)]
    public sealed class GearVisuals : MonoBehaviour
    {
        public string owner;
        public Transform wheel, sockets, arm, strut, lower, fork, bearing;
        public Transform brace;      // always empty: this gear has no second fixed stay
        [SerializeField] float restYaw;
        GearLinks links;
        float height = float.NaN, yaw;

        GearLinks Links => links ??= new GearLinks(owner);

        static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        static Quaternion Aim(Vector3 from, Vector3 to) => Quaternion.LookRotation(to - from, Vector3.right);

        // Called on the prefab while the meshes are read: every node is placed at
        // the authored stance (static load). The wheel is left alone until Pose.
        internal static GearVisuals Bind(Airframe frame, Transform aircraft, string owner)
        {
            var hinge = frame.Owner(owner, "Fixed");
            var g = hinge.gameObject.AddComponent<GearVisuals>();
            g.owner = owner;
            g.bearing = hinge.parent;
            g.wheel = frame.Owner(owner, "Wheel");
            var k = g.Links;
            g.sockets = Child(hinge, owner + "_Links");
            g.sockets.SetPositionAndRotation(frame.World(Vector3.zero), aircraft.rotation);
            Transform Node(string name, Vector3 at, Quaternion turn)
            {
                var t = Child(g.sockets, owner + name);
                t.localPosition = at;
                t.localRotation = turn;
                return t;
            }
            g.arm = Node("_Arm", k.pivot, Quaternion.identity);
            g.strut = Node("_StrutUpper", k.top, Aim(k.top, k.pin));
            g.lower = Node("_StrutLower", k.pin, Aim(k.pin, k.top));
            if (k.tail) g.fork = Node("_Fork", k.end, Quaternion.identity);
            if (g.HubPose(out var hub)) g.restYaw = Yaw(hub);
            return g;
        }

        // Hub in body axes, chained through local transforms: world positions lose
        // millimetres far from the origin.
        bool HubPose(out Matrix4x4 body)
        {
            body = Matrix4x4.identity;
            var t = wheel.parent;
            for (; t && t != transform; t = t.parent)
                body = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * body;
            if (!t) return false;
            body = Matrix4x4.TRS(sockets.localPosition, sockets.localRotation, sockets.localScale).inverse * body;
            return true;
        }

        static float Yaw(Matrix4x4 body)
        {
            var f = body.MultiplyVector(Vector3.forward);
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        internal void Pose()
        {
            if (!wheel || !bearing || transform.parent != bearing || !HubPose(out var body)) return;
            float up = body.m13, turn = Mathf.DeltaAngle(restYaw, Yaw(body));
            if (up == height && turn == yaw) return;
            height = up;
            yaw = turn;
            var k = Links;
            float angle = k.Angle(up);
            var swing = Quaternion.AngleAxis(angle * Mathf.Rad2Deg, Vector3.right);
            arm.localRotation = swing;
            var centre = k.Turn(k.hub, angle);
            if (fork)
            {
                // The wheel trails behind the swivel, so steering swings it sideways.
                fork.localPosition = k.Turn(k.end, angle);
                fork.localRotation = Quaternion.AngleAxis(turn, Vector3.up) * swing;
                centre = fork.localPosition + fork.localRotation * (k.hub - k.end);
            }
            wheel.localPosition = body.inverse.MultiplyPoint3x4(centre);
            var pin = k.Turn(k.pin, angle);
            strut.localRotation = Aim(k.top, pin);
            lower.localPosition = pin;
            lower.localRotation = Aim(pin, k.top);
        }

        // Largest separation of any pin joint in metres, for the trials.
        public float PinGap()
        {
            var k = Links;
            var end = arm.TransformPoint(k.end - k.pivot);
            var pin = arm.TransformPoint(k.pin - k.pivot);
            float gap = Vector3.Distance(pin, lower.position);
            Vector2 miss = strut.InverseTransformPoint(pin);
            gap = Mathf.Max(gap, miss.magnitude);
            if (fork) gap = Mathf.Max(gap, Vector3.Distance(end, fork.position));
            var axle = fork ? fork.TransformPoint(k.hub - k.end) : arm.TransformPoint(k.hub - k.pivot);
            return Mathf.Max(gap, Vector3.Distance(axle, wheel.position));
        }

        void OnEnable() { height = float.NaN; if (sockets) Pose(); }

        // Suspension steps in FixedUpdate and frames follow it, so one pass before
        // the cameras is enough.
        void LateUpdate() => Pose();

        internal Transform[] Parts(Vector3[] vertices, int[] triangles, out bool[] distant)
        {
            var link = Links.Sort(vertices, triangles, out distant);
            var nodes = new[] { arm, strut, lower, fork ? fork : arm };
            return Array.ConvertAll(link, i => nodes[i]);
        }
    }
}
