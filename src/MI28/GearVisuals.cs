using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mi28
{
    // LandingGear owns the hinge, steering, wheel spin and suspension. Only the
    // four visual nodes below are driven here. Keep them all on the breakaway
    // hinge so a detached leg cannot stretch back to the aircraft.
    [DefaultExecutionOrder(-1000)]
    public sealed class GearVisuals : MonoBehaviour
    {
        public Transform wheel, axle, sockets, strut, brace, bearing;
        public Vector3 knuckle;
        public float strutLength, braceLength;
        [SerializeField] Quaternion restAxle, restStrut, restBrace, restHinge;
        [SerializeField] Vector3 restHubAxis, restPivot;

        static Transform Child(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            return t;
        }

        internal static GearVisuals Bind(Airframe frame, Transform aircraft, string owner)
        {
            var hinge = frame.Owner(owner, "Fixed");
            var g = hinge.gameObject.AddComponent<GearVisuals>();
            g.bearing = hinge.parent;
            g.restHinge = hinge.localRotation;
            g.restPivot = hinge.localPosition;
            g.wheel = frame.Owner(owner, "Wheel");
            g.HubPose(out _, out g.restHubAxis);

            // Bind the packed meshes at their authored ground stance, before
            // following the actual unloaded or compressed centre of the wheel.
            bool tail = owner == "GearN";
            float side = owner == "GearL" ? -1f : 1f;
            Vector3 centre = tail ? new Vector3(0,.26f,-10.47f) : new Vector3(side*1.38f,.39f,1.11f);
            g.knuckle = tail ? new Vector3(0,.26f,.228f) : new Vector3(-side*.224f,0,0);
            var end = centre + g.knuckle;
            g.axle = Child(hinge, owner+"_Axle");
            g.axle.SetPositionAndRotation(frame.World(centre), aircraft.rotation);
            g.restAxle = g.axle.localRotation;
            g.sockets = Child(hinge, owner+"_Sockets");

            Transform Leg(string name, Vector3 start, out float length, out Quaternion rotation)
            {
                var t = Child(g.sockets, owner+name);
                // The two main pins are 25.2% along the authored arms.
                var pin = tail ? start : Vector3.Lerp(start,end,.252f);
                t.position = frame.World(pin);
                t.rotation = aircraft.rotation * Quaternion.LookRotation(end-pin,Vector3.right);
                rotation = t.localRotation;
                length = (end-pin).magnitude;
                return t;
            }
            var upper = tail ? new Vector3(0,.807f,-10.25f) : new Vector3(side*.56f,1.28f,1.77f);
            g.strut = Leg("_Strut",upper,out g.strutLength,out g.restStrut);
            if (!tail)
                g.brace = Leg("_Brace",new Vector3(side*.613f,1.258f,.669f),out g.braceLength,out g.restBrace);
            return g;
        }

        // Work in hinge space, including the mirrored donor hub on the right.
        // Reading the spin axis rather than wheel.forward excludes rolling.
        void HubPose(out Vector3 centre, out Vector3 axis)
        {
            centre = wheel.localPosition;
            axis = wheel.localRotation * Vector3.right;
            for (var p=wheel.parent; p && p!=transform; p=p.parent)
            {
                var scale = p.localScale;
                var rotation = p.localRotation;
                centre = p.localPosition + rotation * Vector3.Scale(scale,centre);
                axis = rotation * Vector3.Scale(scale,axis);
            }
        }

        static void Aim(Transform leg, Quaternion rest, float length, Vector3 end)
        {
            var span = end-leg.localPosition;
            // Aim directly at the current endpoint. FromToRotation snaps tiny
            // angles to identity near static suspension load.
            leg.localRotation = Quaternion.LookRotation(span,rest*Vector3.up);
            leg.localScale = new Vector3(1,1,span.magnitude/length);
        }

        internal void Pose()
        {
            if (!wheel || !bearing || transform.parent!=bearing) return;
            HubPose(out var centre,out var axis);
            axle.localPosition = centre;
            axle.localRotation = Quaternion.FromToRotation(restHubAxis,axis)*restAxle;
            // Keep the upper pins stationary in the bearing while the native
            // hinge translates and swings. Both links end at the same block.
            var undo = Quaternion.Inverse(transform.localRotation);
            sockets.localPosition = undo*(restPivot-transform.localPosition);
            sockets.localRotation = undo*restHinge;
            var end = Quaternion.Inverse(sockets.localRotation) *
                      (centre + axle.localRotation*knuckle - sockets.localPosition);
            Aim(strut,restStrut,strutLength,end);
            if (brace) Aim(brace,restBrace,braceLength,end);
        }

        // Native suspension steps in FixedUpdate. Also cover previews, spawn
        // and the asynchronous fold animation before any late camera pass.
        void OnEnable() => Pose();
        void Update() => Pose();
        void LateUpdate() => Pose();

        // The payload batches bolts, pivot plates, brace, damper and spindle by
        // material. Recover intact islands once on the prefab. Weld positions
        // only for connectivity, retaining split normals and UVs in the mesh.
        internal Transform[] Parts(Vector3[] vertices, int[] triangles, out bool[] distant)
        {
            var parent = new int[vertices.Length];
            var shared = new Dictionary<Vector3,int>();
            int Root(int i)
            {
                while (parent[i]!=i)
                {
                    parent[i] = parent[parent[i]];
                    i = parent[i];
                }
                return i;
            }
            for (int i=0; i<vertices.Length; i++)
            {
                if (!shared.TryGetValue(vertices[i],out int first)) shared.Add(vertices[i],first=i);
                parent[i] = first;
            }
            for (int i=0; i<triangles.Length; i+=3)
            {
                int a = Root(triangles[i]);
                parent[Root(triangles[i+1])] = a;
                parent[Root(triangles[i+2])] = a;
            }
            var bounds = new Dictionary<int,Bounds>();
            for (int i=0; i<vertices.Length; i++)
            {
                int id = Root(i);
                if (!bounds.TryGetValue(id,out var b)) b = new Bounds(vertices[i],Vector3.zero);
                b.Encapsulate(vertices[i]);
                bounds[id] = b;
            }
            // In the original last LOD, the tail has no support and the main
            // legs lose their lower sleeves. Retain the load-bearing silhouettes
            // from LOD1 there, omitting the small fasteners and trim.
            var parts = new Transform[vertices.Length];
            distant = new bool[vertices.Length];
            foreach (var pair in bounds)
            {
                int i = pair.Key;
                var c = pair.Value.center;
                var d = pair.Value.size;
                if (!brace)
                {
                    // Tail support pad, upper cylinder and piston, rigid fork.
                    parts[i] = c.y>.74f && d.y<.16f ? sockets : c.y>.60f ? strut : axle;
                    distant[i] = d.y>.16f || d.x>.25f;
                }
                else
                {
                    // Main knuckle, brake and spindle share a rigid axle.
                    if (c.y<.47f && Mathf.Abs(c.x)>1.04f) parts[i] = axle;
                    else if (c.y>1f && d.y<.32f) parts[i] = sockets;
                    else parts[i] = c.z<1.11f ? brace : strut;
                    distant[i] = parts[i]==sockets ? d.x>.17f && d.y>.19f :
                                 parts[i]==axle ? d.x>.15f :
                                 parts[i]==brace ? d.y>.80f : parts[i]==strut && d.y>.24f && d.y<.80f;
                }
            }
            for (int i=0; i<vertices.Length; i++)
            {
                parts[i] = parts[Root(i)];
                distant[i] = distant[Root(i)];
            }
            return parts;
        }
    }
}
