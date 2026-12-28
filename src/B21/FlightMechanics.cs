using System;
using System.Collections.Generic;
using UnityEngine;

namespace B21
{
    internal static partial class Flight
    {
        // The small chine flap increases the effective lifting area of its
        // adjacent panel when deployed. Its motion is under a separate parent.
        static float ExtraLift(string key) => key == "wing1_" ? 3.5f : 0f;

        // Native animation modifies local X. Align an empty parent with the hinge line
        // and give the actuator an identity rest angle. This also lets high-lift droop
        // and pilot inputs coexist without writing to the same transform.
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            Vector3 At(float x, float station, float h) => root.TransformPoint(Point(x * sign, station, h));
            Transform Hinge(string prefix, Vector3 near, Vector3 far)
            {
                var part = parts[prefix + side];
                var basis = Frame("B21_Axis_" + part.name, part.transform);
                basis.position = near;
                var direction = (far - near).normalized;
                if (sign < 0) direction = -direction;
                basis.rotation = Quaternion.FromToRotation(root.right, direction) * root.rotation;
                return basis;
            }

            void Schedule(AeroPart part, float extraArea, Transform moving, float degrees)
            {
                var device = part.GetComponent<HighLiftDevice>() ?? part.gameObject.AddComponent<HighLiftDevice>();
                Put(device, "aeroPart", part);
                Put(device, "speedDeployed", 96f);
                Put(device, "speedRetracted", 131f);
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

            void Control(string group, Transform parent, float pitch, float roll, float speed)
            {
                var part = (AeroPart)parts[group + side];
                var ctrl = part.GetComponent<ControlSurface>() ?? part.gameObject.AddComponent<ControlSurface>();
                var output = Frame("B21_Pivot_" + group + side, parent);
                Put(ctrl, "visibleMesh", output.gameObject);
                Put(ctrl, "attachedSurface", part);
                Put(ctrl, "flap", false);
                Put(ctrl, "pitchRange", pitch);
                Put(ctrl, "rollRange", sign * roll);
                Put(ctrl, "yawRange", 0f);
                Put(ctrl, "servoSpeed", speed);
                // The stock job drives both split plates and applies drag at
                // their owning body for yaw. Idle opens both pairs symmetrically.
                bool split = group == "aileron_";
                Put(ctrl, "maxSplit", split ? SplitAngle : 0f);
                Put(ctrl, "splitUpper", split ? Frame("B21_Upper_" + side, output) : null);
                Put(ctrl, "splitLower", split ? Frame("B21_Lower_" + side, output) : null);
                Put(ctrl, "splitDrag", split ? SplitDrag : 0f);
                Put(ctrl, "yawSplitFactor", split ? sign * YawFactor : 0f);
                part.LiftNormal.SetParent(output, true);
            }

            var elevator = Hinge("elevator_", At(3,18.75f,0), At(8.5f,14.9f,0));
            var flap = Hinge("flap_", At(8.5f,14.9f,0), At(10.4f,13.57f,0));
            var aileron = Hinge("aileron_", At(10.4f,13.57f,0), At(17.9f,19.83f,0));
            var droop = Frame("B21_Droop_" + side, flap);
            Control("elevator_", elevator, -23f, 0f, 52f);
            Control("flap_", droop, -26f, 15f, 55f);
            Control("aileron_", aileron, -18f, 23f, 57f);
            Schedule((AeroPart)parts["wing1_" + side], ExtraLift("wing1_"), null, 0f);
            Schedule((AeroPart)parts["flap_" + side], 0f, droop, -3f);

            void Watch(UnitPart part)
            {
                var health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = part.GetComponent<ControlSurface>();
                health.device = part.GetComponent<HighLiftDevice>();
            }
            foreach (string key in new[] { "elevator_", "flap_", "aileron_", "wing1_" })
                Watch(parts[key + side]);
        }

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
            var centre = root.TransformPoint(nose ? Point(0,5.96f,-2.70f) : Point(sign*6.45f,11.35f,-2.51f));
            var mount = root.TransformPoint(nose ? Point(0,5.96f,-.40f) : Point(sign*6.45f,11.35f,-.12f));
            float radius = nose ? .40f : .59f;
            float travel = nose ? .76f : .88f;
            float preload = nose ? .103f : .206f;

            // All hinges fold aft through equal positive angles. Remove the donor
            // main gear mirror before binding the two handed mechanical assemblies.
            if (!nose)
            {
                hinge.parent.localScale = Vector3.one;
                hinge.parent.SetPositionAndRotation(mount, root.rotation);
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
            Put(gear, "springRate", nose ? 1500000f : 2640000f);
            Put(gear, "dampingRate", nose ? 152000f : 423000f);
            Put(gear, "contactArea", nose ? .15f : .38f);
            Put(gear, "frictionCoef", nose ? .61f : .66f);
            Put(gear, "response", nose ? .74f : .86f);
            Put(gear, "rollingResistance", .023f);
            Put(gear, "steeringLock", nose ? 30f : 0f);
            Put(gear, "steeringSpeed", nose ? 37f : 0f);
            Put(gear, "extendedDrag", carrier.dragArea + (nose ? .49f : .92f));
            Put(gear, "mass", nose ? 390f : 990f);
            Put(gear, "foldDegrees", 90f);
            Put(gear, "foldSpeed", 23f);
            Put(gear, "hingeFoldMotion", nose ? Vector3.forward * .50f : Vector3.down * .10f);
            Put(gear, "strutRotation", 0f);
            Put(gear, "strutRotationTransform", unsprung);

            string side = nose ? "F" : sign < 0 ? "L" : "R";
            var top = Frame("B21_Brace_socket_" + side, carrier.transform);
            top.position = root.TransformPoint(nose ? Point(0,7.01f,-.48f) : Point(sign*6.45f,12.575f,-.20f));
            var stay = Frame("B21_Brace_" + side, gear.transform);
            stay.position = root.TransformPoint(nose ? Point(0,5.96f,-1.62f) : Point(sign*6.45f,11.35f,-1.40f));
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
                box.center = new Vector3(0, nose ? -1.35f : -1.50f, 0);
                box.size = nose ? new Vector3(.72f,2.70f,.80f) : new Vector3(1.14f,3f,2.31f);
            }
            var doors = new List<LandingGear.GearDoor>();
            var wheelLeaves = new List<Transform>();
            foreach (int d in new[] { -1, 1 })
            {
                string suffix = side + (d < 0 ? "_L" : "_R");
                float x = sign * 6.45f + d * (nose ? .47f : .68f);
                float y = nose ? -1.13666f : -.90f;
                var axis = Frame("B21_Door_" + suffix, carrier.transform);
                axis.SetPositionAndRotation(root.TransformPoint(Point(x,nose ? 5.96f : 11.325f,y)), root.rotation);
                var wheelAxis = Frame("B21_Door_Well_" + suffix, carrier.transform);
                wheelAxis.SetPositionAndRotation(root.TransformPoint(Point(x,nose ? 7.4f : 13.725f,y)), root.rotation);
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

    // Native damage is the one source of state. Subscribe only on the B-21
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


