using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace XB70M
{
    // One native contact per main gear. The two visual axles stay fore and aft
    // during the fold, follow the sprung length and share the native wheel speed.
    public sealed class Bogie : MonoBehaviour
    {
        public Transform carrier, truck, forward, rear, original, axle;
        internal static void Install(Aircraft aircraft,string side)
        {
            var parts=aircraft.GetComponentsInChildren<Transform>(true);
            var shaft=parts.First(t=>t.name=="gear_"+side+"_unsprung");
            var original=parts.First(t=>t.name=="wheel_"+side);
            var rig=shaft.gameObject.AddComponent<Bogie>();
            rig.carrier=parts.First(t=>t.name=="XB70M_Trunnion_"+side);
            rig.original=original;
            rig.axle=original.parent;
            var root=aircraft.transform;
            Transform Mount(string name,Transform parent,float offset)
            {
                var t=new GameObject("XB70M_"+name).transform;
                t.SetParent(parent,false);
                t.SetPositionAndRotation(original.position+root.forward*offset,root.rotation);
                return t;
            }
            rig.truck=Mount("Truck_"+side,shaft,0);
            rig.forward=Mount("Wheel_"+side+"0",rig.truck,.6f);
            rig.rear=Mount("Wheel_"+side+"1",rig.truck,-.6f);
        }
        void LateUpdate()
        {
            if(!carrier || !original || !axle || !truck)return;
            truck.rotation=carrier.rotation;
            var spin=Quaternion.Inverse(axle.rotation)*original.rotation;
            forward.localRotation=rear.localRotation=spin;
        }
    }
    internal static partial class Flight
    {
        static void Gear(Aircraft aircraft, Dictionary<string, UnitPart> parts)
        {
            var system = aircraft.GetComponentsInChildren<LandingGear>(true);
            if (system.Length != 3) throw new InvalidOperationException("Tricycle gear required");
            foreach (var gear in system) Strut(aircraft.transform, gear, parts);
            Bogie.Install(aircraft, "L");
            Bogie.Install(aircraft, "R");
        }

        static void Strut(Transform root, LandingGear gear, Dictionary<string, UnitPart> parts)
        {
            var carrier = Read<AeroPart>(gear,"attachedPart");
            bool nose = carrier.name == "cockpit";
            if (nose)
            {
                carrier = (AeroPart)parts["XB70M"];
                Put(gear, "attachedPart", carrier);
            }
            int sign = nose ? 0 : carrier.name == "gearbay_L" ? -1 : 1;
            var hinge = Read<Transform>(gear, "gearHinge");
            var unsprung = Read<GameObject>(gear, "unsprung").transform;
            var bump = Read<GameObject>(gear, "bumpStop").transform;
            var cast = Read<Transform>(gear, "castPoint");
            var axle = Read<Transform>(gear, "axle");
            var wheels = Read<Transform[]>(gear, "wheels");
            var centre = root.TransformPoint(nose ? Point(0,26.35f,-4.56f) : Point(sign*3.45f,40.75f,-4.44f));
            var mount = root.TransformPoint(nose ? Point(0,26.35f,-1.70f) : Point(sign*3.45f,40.75f,-1.57f));
            float radius = nose ? .44f : .56f;
            float travel = nose ? .99f : 1.13f;
            float preload = nose ? .190f : .230f;

            // Rebase all three legs on unmirrored trunnions. The donor names
            // are normalized to the upper and lower motion groups in the art.
            string side = nose ? "F" : sign < 0 ? "L" : "R";
            var socket = Frame("XB70M_Trunnion_" + side, carrier.transform);
            socket.SetPositionAndRotation(mount, root.rotation);
            hinge.SetParent(socket, false);
            hinge.localScale = Vector3.one;
            hinge.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            gear.name = "gear_" + side + "_sprung";
            unsprung.name = "gear_" + side + "_unsprung";
            wheels[0].name = "wheel_" + side;
            gear.transform.SetPositionAndRotation(mount, root.rotation);
            unsprung.SetPositionAndRotation(centre, root.rotation);
            bump.SetPositionAndRotation(centre + root.up * (travel - radius - preload), root.rotation);
            cast.SetPositionAndRotation(bump.position, root.rotation);
            axle.SetPositionAndRotation(centre, root.rotation);
            foreach (var wheel in wheels) wheel.SetPositionAndRotation(centre, root.rotation);

            // Each four-wheel bogie uses a single native sprung contact at the
            // midpoint of its axles. Sliding the trunnions aft during retraction
            // keeps each unweighted fork within its wheel compartment.
            Put(gear, "wheelRadius", radius);
            Put(gear, "suspensionTravel", travel);
            Put(gear, "maxCompression", travel - .065f);
            Put(gear, "springRate", nose ? 1520000f : 3110000f);
            // Damping uses the local carrier contact velocity, which can lead
            // the assembled airframe on a touchdown. Avoid amplifying that
            // pulse when a lightly fuelled main gear cell supports the wing.
            Put(gear, "dampingRate", nose ? 162000f : 345000f);
            // The nose leg carries a quarter of the weight: with .145 m2 it sank 0.6 m into soft ground beside a runway and the intakes hit.
            Put(gear, "contactArea", nose ? .360f : .390f);
            Put(gear, "frictionCoef", nose ? .58f : .63f);
            Put(gear, "response", nose ? .74f : .86f);
            Put(gear, "rollingResistance", .019f);
            Put(gear, "steeringLock", nose ? 30f : 0f);
            Put(gear, "steeringSpeed", nose ? 37f : 0f);
            Put(gear, "extendedDrag", carrier.dragArea + (nose ? .49f : .92f));
            Put(gear, "mass", nose ? 635f : 1540f);
            Put(gear, "foldDegrees", -90f);
            Put(gear, "foldSpeed", 23f);
            Put(gear, "hingeFoldMotion", Vector3.back * (nose ? .20f : .16f));
            Put(gear, "strutRotation", 0f);
            Put(gear, "strutRotationTransform", unsprung);

            var top = Frame("XB70M_Brace_socket_" + side, carrier.transform);
            top.position = root.TransformPoint(nose ? Point(0,27.46f,-1.43f) : Point(sign*3.45f,41.99f,-1.42f));
            var stay = Frame("XB70M_Brace_" + side, gear.transform);
            stay.position = root.TransformPoint(nose ? Point(0,26.35f,-3.05f) : Point(sign*3.45f,40.75f,-3.01f));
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
                box.center = new Vector3(0, nose ? -1.65f : -1.715f, 0);
                box.size = nose ? new Vector3(.72f,3.30f,.88f) : new Vector3(1.14f,3.43f,2.32f);
            }
            var doors = new List<LandingGear.GearDoor>();
            var wheelLeaves = new List<Transform>();
            foreach (int d in new[] { -1, 1 })
            {
                string suffix = side + (d < 0 ? "_L" : "_R");
                float x = sign * 3.45f + d * (nose ? .495f : .683f);
                float y = -2.55f;
                var axis = Frame("XB70M_Door_" + suffix, carrier.transform);
                axis.SetPositionAndRotation(root.TransformPoint(Point(x,nose ? 26.35f : 40.75f,y)), root.rotation);
                var wheelAxis = Frame("XB70M_Door_Well_" + suffix, carrier.transform);
                wheelAxis.SetPositionAndRotation(root.TransformPoint(Point(x,nose ? 23.49f : 37.88f,y)), root.rotation);
                wheelLeaves.Add(wheelAxis);
                var door = new LandingGear.GearDoor
                {
                    transform = axis, closedAngle = Vector3.zero,
                    openAngle = new Vector3(0, 0, d * 94f)
                };
                door.Animate(1f);
                doors.Add(door);
            }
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
            float z = Mathf.Clamp(Vector3.Distance(transform.position, socket.position) / length, .04f, 1.50f);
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
