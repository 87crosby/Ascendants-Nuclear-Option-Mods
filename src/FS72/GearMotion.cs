// FS-72 three-wheel gear. Adapted native hinge and compression bindings from the project Skua rig.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FS72
{
    internal static partial class Flight
    {
        static void Gear(Transform root, LandingGear gear)
        {
            var carrier = Read<AeroPart>(gear,"attachedPart");
            bool nose = carrier.name == "cockpit";
            int sign = nose ? 0 : carrier.name == "gearbay_L" ? -1 : 1;
            var hinge = Read<Transform>(gear, "gearHinge");
            var unsprung = Read<GameObject>(gear, "unsprung").transform;
            var bump = Read<GameObject>(gear, "bumpStop").transform;
            var cast = Read<Transform>(gear, "castPoint");
            var axle = Read<Transform>(gear, "axle");
            var wheels = Read<Transform[]>(gear, "wheels");
            var centre = root.TransformPoint(nose ? Point(0,5.45f,-2.23f) : Point(sign*2.22f,13.74f,-2.12f));
            // Offset main wheels rotate around the strut centreline as the leg folds.
            var shaft = centre - root.right * (sign * .246f);
            var mount = root.TransformPoint(nose ? Point(0,5.45f,-.254f) : Point(sign*1.974f,13.74f,-.05f));
            float radius = nose ? .37f : .48f;
            float travel = nose ? .58f : .73f;
            float preload = nose ? .097f : .187f;

            // Both gearHinge local X angles stay positive. Negative retraction
            // angles wrap into 350+ degrees and can trip the native gear-break test.
            // The reversed main carriers make both main legs swing forward instead.
            if (!nose)
            {
                // These are separate handed meshes. Remove the donor's mirror
                // before establishing the two physical hinges and their normals.
                hinge.parent.localScale = Vector3.one;
                hinge.parent.position = mount;
                hinge.parent.rotation = root.rotation * Quaternion.AngleAxis(180f, Vector3.up);
            }
            hinge.localRotation = Quaternion.identity;
            hinge.position = mount;
            gear.transform.SetPositionAndRotation(mount, root.rotation);
            unsprung.SetPositionAndRotation(shaft, root.rotation);
            bump.SetPositionAndRotation(shaft + root.up * (travel - radius - preload), root.rotation);
            cast.SetPositionAndRotation(centre + root.up * (travel - radius - preload), root.rotation);
            axle.SetPositionAndRotation(centre, root.rotation);
            foreach (var wheel in wheels) wheel.SetPositionAndRotation(centre, root.rotation);

            // The rolling mesh is bound at static load. Native suspension subsequently
            // extends by preload when unweighted. Each leg carries a single wheel.
            Put(gear, "wheelRadius", radius);
            Put(gear, "suspensionTravel", travel);
            Put(gear, "maxCompression", travel - .06f);
            Put(gear, "springRate", nose ? 350000f : 645000f);
            Put(gear, "dampingRate", nose ? 42000f : 94000f);
            Put(gear, "contactArea", nose ? .056f : .083f);
            Put(gear, "frictionCoef", nose ? .62f : .66f);
            Put(gear, "response", nose ? .76f : .85f);
            Put(gear, "rollingResistance", .028f);
            Put(gear, "steeringLock", nose ? 31f : 0f);
            Put(gear, "steeringSpeed", nose ? 45f : 0f);
            Put(gear, "extendedDrag", carrier.dragArea + (nose ? .35f : .54f));
            Put(gear, "mass", nose ? 210f : 310f);
            Put(gear, "foldDegrees", nose ? 87f : 90f);
            Put(gear, "foldSpeed", nose ? 29f : 30f);
            Put(gear, "hingeFoldMotion", nose ? Vector3.down * .113f : Vector3.zero);
            Put(gear, "strutRotation", nose ? 90f : sign * 90f);
            if (nose)
            {
                // Keep the steering and packing rotations on separate frames. The
                // single wheel lies flat below the cockpit tub when the gear is stowed.
                var fold = Frame("FS72_FoldFork_F", gear.transform);
                unsprung.SetParent(fold, true);
                Put(gear, "strutRotationTransform", fold);
            }
            else Put(gear, "strutRotationTransform", unsprung);

            // The stay pivots at the strut and points back into a fixed socket.
            // A brace fixed to the main leg would rotate through the upper skin.
            string side = nose ? "F" : sign < 0 ? "L" : "R";
            var top = Frame("FS72_Brace_socket_" + side, carrier.transform);
            top.position = root.TransformPoint(nose ? Point(0,6.36f,-.295f) : Point(sign*1.712f,12.98f,-.065f));
            var stay = Frame("FS72_Brace_" + side, gear.transform);
            stay.position = root.TransformPoint(nose ? Point(0,5.45f,-1.32f) : Point(sign*1.974f,13.74f,-1.18f));
            stay.LookAt(top);
            var brace = stay.gameObject.AddComponent<FlightBrace>();
            brace.socket = top;
            brace.gear = gear;
            brace.hinge = hinge;
            brace.length = Vector3.Distance(stay.position, top.position);
            Put(gear, "movingParts", new[] { new GearPart { transform = stay, target = top } });
            var box = Read<Collider>(gear, "gearCollider") as BoxCollider;
            if (box)
            {
                box.center = new Vector3(.13f * sign, -1.13f, 0);
                box.size = nose ? new Vector3(.51f,2.26f,.75f) : new Vector3(.56f,2.65f,.98f);
            }
            var doors = new List<LandingGear.GearDoor>();
            var wheelLeaves = new List<Transform>();
            void AddDoor(int d)
            {
                string suffix = (nose ? "F_" : "") + (d < 0 ? "L" : "R");
                var axis = Frame("FS72_Door_" + suffix, carrier.transform);
                axis.position = root.TransformPoint(nose ? Point(d*.475f,5.78f,-.728f) : Point(d*2.61f,13.48f,-.599f));
                var wheelAxis = Frame("FS72_Door_Well_" + suffix, carrier.transform);
                wheelAxis.position = root.TransformPoint(nose ? Point(d*.475f,7.18f,-.843f) : Point(d*2.61f,11.84f,-.634f));
                wheelLeaves.Add(wheelAxis);
                var door = new LandingGear.GearDoor
                {
                    transform = axis, closedAngle = Vector3.zero,
                    openAngle = new Vector3(0, 0, d * (nose ? 96.5f : 93.3f))
                };
                door.Animate(1f);
                doors.Add(door);
            }
            if (nose) { AddDoor(-1); AddDoor(1); } else AddDoor(sign);
            Put(gear, "gearDoors", doors);
            brace.legDoors = doors.ConvertAll(t => t.transform).ToArray();
            brace.wheelDoors = wheelLeaves.ToArray();
        }
    }

    // The native gear owns the leg door timing, hinge, extension and stay angle.
    // Wheel covers only move during transit. Read the local hinge rotation so
    // snap-to-lock, pauses and replayed state never run a separate timer.
    public sealed class FlightBrace : MonoBehaviour
    {
        public Transform socket, hinge;
        public Transform[] legDoors, wheelDoors;
        public LandingGear gear;
        public float length;
        float lastTravel = -1f;
        Quaternion lastDoor;
        void Awake() => gear.onGearBreak += Release;
        void Release(LandingGear broken) => enabled = false;
        void LateUpdate()
        {
            if (!socket || !gear || !hinge || length <= 0f || !legDoors[0]) return;
            float travel = Mathf.Abs(hinge.localRotation.x);
            var door = legDoors[0].localRotation;
            if (lastTravel == travel && lastDoor.Equals(door)) return;
            lastTravel = travel;
            lastDoor = door;
            float z = Mathf.Clamp(Vector3.Distance(transform.position, socket.position) / length, .04f, 1.05f);
            if (Mathf.Abs(transform.localScale.z - z) > .0001f) transform.localScale = new Vector3(1f,1f,z);
            // sin(half-angle) for 1.1 to 16.4 degrees of leg travel. The covers
            // clear the tyre before it reaches their station and close again
            // behind it as the gear reaches the down lock.
            float gate = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.010f,.143f,travel));
            for (int i=0;i<wheelDoors.Length;i++)
                if (wheelDoors[i] && legDoors[i])
                    wheelDoors[i].localRotation = Quaternion.Slerp(Quaternion.identity, legDoors[i].localRotation, gate);
        }
        void OnDestroy() { if (gear) gear.onGearBreak -= Release; }
    }
}
