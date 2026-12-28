using System;
using System.Collections.Generic;
using UnityEngine;

namespace B36M
{
    internal static partial class Flight
    {
        // Native animation modifies local X. Align an empty parent with the hinge line
        // and give the actuator an identity rest angle. This also lets high-lift droop
        // and pilot inputs coexist without writing to the same transform.
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            Vector3 At(float x, float station, float h) => root.TransformPoint(Point(x * sign, station, h));
            Transform Hinge(string prefix, Vector3 near, Vector3 far, bool rudder = false)
            {
                var part = parts[rudder ? "tail" : prefix + side];
                var basis = Frame("B36M_Axis_" + part.name, part.transform);
                basis.position = near;
                var direction = (far - near).normalized;
                if (!rudder && sign < 0) direction = -direction;
                basis.rotation = Quaternion.FromToRotation(root.right, direction) * root.rotation;
                return basis;
            }

            void Schedule(AeroPart part, float extraArea, Transform moving, float degrees)
            {
                var device = part.GetComponent<HighLiftDevice>() ?? part.gameObject.AddComponent<HighLiftDevice>();
                Put(device, "aeroPart", part);
                Put(device, "speedDeployed", 88f);
                Put(device, "speedRetracted", 124f);
                Put(device, "deployedArea", extraArea);
                Put(device, "alphaFactor", 0f);
                var type = Field(device, "movingParts").FieldType.GetElementType();
                var commands = Array.CreateInstance(type, moving ? 1 : 0);
                if (moving)
                {
                    var row = Activator.CreateInstance(type, true);
                    Put(row, "transform", moving);
                    Put(row, "rotate", true);
                    Put(row, "anglesRetracted", Vector3.zero);
                    Put(row, "anglesDeployed", Vector3.right * degrees);
                    commands.SetValue(row, 0);
                }
                Put(device, "movingParts", commands);
            }

            void Control(string group, Transform parent, float pitch, float roll, float yaw, float speed, bool rudder = false)
            {
                var part = (AeroPart)parts[rudder ? "tail" : group + side];
                var ctrl = part.GetComponent<ControlSurface>() ?? part.gameObject.AddComponent<ControlSurface>();
                var output = Frame(rudder ? "B36M_Pivot_rudder" : "B36M_Pivot_" + group + side, parent);
                Put(ctrl, "visibleMesh", output.gameObject);
                Put(ctrl, "attachedSurface", part);
                Put(ctrl, "flap", false);
                Put(ctrl, "pitchRange", pitch);
                Put(ctrl, "rollRange", sign * roll);
                Put(ctrl, "yawRange", yaw);
                Put(ctrl, "servoSpeed", speed);
                Put(ctrl, "maxSplit", 0f);
                Put(ctrl, "splitUpper", null);
                Put(ctrl, "splitLower", null);
                Put(ctrl, "splitDrag", 0f);
                Put(ctrl, "yawSplitFactor", 0f);
                part.LiftNormal.SetParent(output, true);
            }

            var elevator = Hinge("elevator_", At(1.134f,46.365846f,1.425968f), At(10.65f,45.04f,1.52f));
            var flap = Hinge("flap_", At(10.8f,25.5084f,.57f), At(22.9f,26.7176f,.79f));
            var aileron = Hinge("aileron_", At(22.9f,26.7176f,.79f), At(31.6f,27.584f,.95f));
            var droop = Frame("B36M_Droop_" + side, flap);
            Control("elevator_", elevator, -29f, 0f, 0f, 43f);
            Control("flap_", droop, 0f, 0f, 0f, 36f);
            Control("aileron_", aileron, 0f, 24f, 0f, 47f);
            // Fixed leading edges. Independent panel loss also removes the local
            // low-speed lift benefit of the inboard wing and trailing flap.
            Schedule((AeroPart)parts["wingRoot_" + side], 18f, null, 0f);
            Schedule((AeroPart)parts["wing1_" + side], 16f, null, 0f);
            Schedule((AeroPart)parts["flap_" + side], 0f, droop, -15f);

            void Watch(UnitPart part)
            {
                var health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = part.GetComponent<ControlSurface>();
                health.device = part.GetComponent<HighLiftDevice>();
            }
            if (sign == 1)
            {
                // One fin, one rudder. Its moving part is the sole yaw effector.
                var rudder = Hinge("tail", At(0,44.72f,2.13f), At(0,45.35f,10f), true);
                Control("tail", rudder, 0f, 0f, -15f, 30f, true);
                Watch(parts["tail"]);
            }
            foreach (string key in new[] { "elevator_", "flap_", "aileron_", "wingRoot_", "wing1_" })
                Watch(parts[key + side]);
        }

        static void Gear(Transform root, LandingGear gear, Dictionary<string, UnitPart> parts)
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
            var centre = root.TransformPoint(nose ? Point(0,5.96f,-3.29f) : Point(sign*6.95f,24f,-3.04f));
            var mount = root.TransformPoint(nose ? Point(0,5.96f,-.84f) : Point(sign*6.95f,24f,.28f));
            float radius = nose ? .56f : .81f;
            float travel = nose ? .93f : 1.16f;
            float preload = nose ? .13f : .24f;

            // Gear moves to the reinforced root truss. Reverse the trunnion
            // parent, not the wheel axle, so both main legs swing forward.
            // Local fold angles remain positive for the native break test.
            if (!nose)
            {
                carrier = (AeroPart)parts[sign < 0 ? "wingRoot_L" : "wingRoot_R"];
                Put(gear, "attachedPart", carrier);
                hinge.parent.SetParent(carrier.transform, true);
                hinge.parent.localScale = Vector3.one;
                hinge.parent.SetPositionAndRotation(mount, root.rotation * Quaternion.Euler(0,180,0));
            }
            hinge.localRotation = Quaternion.identity;
            hinge.position = mount;
            gear.transform.SetPositionAndRotation(mount, root.rotation);
            unsprung.SetPositionAndRotation(centre, root.rotation);
            bump.SetPositionAndRotation(centre + root.up * (travel - radius - preload), root.rotation);
            cast.SetPositionAndRotation(bump.position, root.rotation);
            axle.SetPositionAndRotation(centre, root.rotation);
            foreach (var wheel in wheels) wheel.SetPositionAndRotation(centre, root.rotation);

            // Each four-wheel bogie uses a single native sprung contact at the
            // midpoint of its axles. Sliding the nose trunnion during retraction
            // keeps the unweighted fork within the forward wheel compartment.
            Put(gear, "wheelRadius", radius);
            Put(gear, "suspensionTravel", travel);
            Put(gear, "maxCompression", travel - .065f);
            Put(gear, "springRate", nose ? 1520000f : 3650000f);
            Put(gear, "dampingRate", nose ? 210000f : 580000f);
            Put(gear, "contactArea", nose ? .159f : .432f);
            Put(gear, "frictionCoef", nose ? .61f : .66f);
            Put(gear, "response", nose ? .74f : .86f);
            Put(gear, "rollingResistance", .021f);
            Put(gear, "steeringLock", nose ? 30f : 0f);
            Put(gear, "steeringSpeed", nose ? 37f : 0f);
            Put(gear, "extendedDrag", carrier.dragArea + (nose ? .85f : 1.72f));
            Put(gear, "mass", nose ? 520f : 1460f);
            Put(gear, "foldDegrees", 90f);
            Put(gear, "foldSpeed", 21f);
            Put(gear, "hingeFoldMotion", nose ? Vector3.forward * .25f : new Vector3(0, .07f, 1.46f));
            Put(gear, "strutRotation", 0f);
            Put(gear, "strutRotationTransform", unsprung);

            string side = nose ? "F" : sign < 0 ? "L" : "R";
            var top = Frame("B36M_Brace_socket_" + side, carrier.transform);
            top.position = root.TransformPoint(nose ? Point(0,7.01f,-.93f) : Point(sign*6.95f,22.85f,.25f));
            var stay = Frame("B36M_Brace_" + side, gear.transform);
            stay.position = root.TransformPoint(nose ? Point(0,5.96f,-2.25f) : Point(sign*6.95f,24f,-1.62f));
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
                box.center = new Vector3(0, nose ? -1.51f : -2.065f, 0);
                box.size = nose ? new Vector3(1.03f,3.01f,1.10f) : new Vector3(1.43f,4.12f,3.24f);
            }
            var doors = new List<LandingGear.GearDoor>();
            var wheelLeaves = new List<Transform>();
            foreach (int d in new[] { -1, 1 })
            {
                string suffix = side + (d < 0 ? "_L" : "_R");
                float x = sign * 6.95f + d * (nose ? .65f : .82f);
                float y = nose ? -1.753397f : -.62f;
                var axis = Frame("B36M_Door_" + suffix, carrier.transform);
                axis.SetPositionAndRotation(root.TransformPoint(Point(x,nose ? 5.96f : 24f,y)), root.rotation);
                var wheelAxis = Frame("B36M_Door_Well_" + suffix, carrier.transform);
                wheelAxis.SetPositionAndRotation(root.TransformPoint(Point(x,nose ? 8.29f : 21.9f,y)), root.rotation);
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

    // Native damage is the one source of state. Subscribe only on the B-36M
    // actuator. Intact surfaces need no per-frame polling, including on AI aircraft.
    public sealed class FlightControlHealth : MonoBehaviour
    {
        public UnitPart owner;
        public ControlSurface servo;
        public HighLiftDevice device;
        void Awake()
        {
            enabled = false;
            owner.onApplyDamage += Damaged;
        }
        void Damaged(UnitPart.OnApplyDamage hit)
        {
            if (hit.hitPoints > 25f || enabled) return;
            if (servo) servo.SetLocked(true);
            if (device) device.enabled = false;
            enabled = true;
        }
        void FixedUpdate()
        {
            if (!owner || owner.IsDetached()) { enabled = false; return; }
            if (owner.hitPoints < 100f) return;
            if (servo) servo.SetLocked(false);
            if (device) device.enabled = true;
            enabled = false;
        }
        void OnDestroy()
        {
            if (owner) owner.onApplyDamage -= Damaged;
        }
    }
}


