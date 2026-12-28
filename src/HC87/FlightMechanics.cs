using System;
using System.Collections.Generic;
using UnityEngine;

namespace HC87
{
    internal static partial class Flight
    {
        // The inboard flap increases the effective lifting area of its
        // adjacent panel when deployed. Its motion is under a separate parent.
        static float ExtraLift(string key) => key == "wing1_" ? 86f : 0f;

        static void Schedule(AeroPart part, float extraArea, Transform moving, float degrees)
        {
            var device = part.GetComponent<HighLiftDevice>() ?? part.gameObject.AddComponent<HighLiftDevice>();
            Put(device, "aeroPart", part);
            Put(device, "speedDeployed", 93f);
            Put(device, "speedRetracted", 130f);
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

        // Native animation modifies local X. Align an empty parent with the hinge line
        // and give the actuator an identity rest angle. This also lets high-lift droop
        // and pilot inputs coexist without writing to the same transform.
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            Vector3 At(float x, float station, float h) => root.TransformPoint(Point(x * sign, station, h));
            Transform Hinge(string prefix, Vector3 near, Vector3 far)
            {
                var part = parts[prefix + side];
                var basis = Frame("HC87_Axis_" + part.name, part.transform);
                basis.position = near;
                var direction = (far - near).normalized;
                if (sign < 0) direction = -direction;
                basis.rotation = Quaternion.FromToRotation(root.right, direction) * root.rotation;
                return basis;
            }

            void Control(string group, Transform parent, float pitch, float roll, float speed)
            {
                var part = (AeroPart)parts[group + side];
                var ctrl = part.GetComponent<ControlSurface>() ?? part.gameObject.AddComponent<ControlSurface>();
                var output = Frame("HC87_Pivot_" + group + side, parent);
                Put(ctrl, "visibleMesh", output.gameObject);
                Put(ctrl, "attachedSurface", part);
                Put(ctrl, "flap", false);
                Put(ctrl, "pitchRange", pitch);
                Put(ctrl, "rollRange", sign * roll);
                Put(ctrl, "yawRange", 0f);
                Put(ctrl, "brakeRange", 0f);
                Put(ctrl, "servoSpeed", speed);
                // The stock job drives both split plates and applies drag at
                // their owning body for yaw. Idle opens both pairs symmetrically.
                bool split = group == "aileron_";
                Put(ctrl, "maxSplit", split ? SplitAngle : 0f);
                Put(ctrl, "splitUpper", split ? Frame("HC87_Upper_" + side, output) : null);
                Put(ctrl, "splitLower", split ? Frame("HC87_Lower_" + side, output) : null);
                Put(ctrl, "splitDrag", split ? SplitDrag : 0f);
                Put(ctrl, "yawSplitFactor", split ? sign * YawFactor : 0f);
                part.LiftNormal.SetParent(output, true);
            }

            var elevator = Hinge("elevator_", At(16,56,1.25f), At(22,56,1.25f));
            var flap = Hinge("flap_", At(19,45,0), At(28,45,0));
            var aileron = Hinge("aileron_", At(28,45,0), At(42,50,1.1f));
            var droop = Frame("HC87_Droop_" + side, flap);
            Control("elevator_", elevator, -27f, 0f, 43f);
            Control("flap_", droop, -16f, 9f, 47f);
            Control("aileron_", aileron, -11f, 15f, 49f);
            Schedule((AeroPart)parts["flap_" + side], 0f, droop, -8f);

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
            var centre = root.TransformPoint(nose ? Point(0,9,-4.45f) : Point(sign*14.6f,38,-4.38f));
            var mount = root.TransformPoint(nose ? Point(0,9,-1.85f) : Point(sign*14.6f,38,-1.75f));
            float radius = nose ? .65f : .72f;
            float travel = nose ? 1.06f : 1.26f;
            float preload = nose ? .137f : .226f;

            // All hinges fold aft through equal positive angles. Remove the donor
            // main gear mirror before binding the two handed mechanical assemblies.
            if (!nose)
            {
                hinge.parent.localScale = Vector3.one;
                hinge.parent.SetPositionAndRotation(mount, root.rotation);
            }
            hinge.localRotation = Quaternion.identity;
            Put(gear, "hingeBaseAngles", Vector3.zero);
            hinge.position = mount;
            gear.transform.SetPositionAndRotation(mount, root.rotation);
            unsprung.SetPositionAndRotation(centre, root.rotation);
            bump.SetPositionAndRotation(centre + root.up * (travel - radius - preload), root.rotation);
            cast.SetPositionAndRotation(bump.position, root.rotation);
            axle.SetPositionAndRotation(centre, root.rotation);
            foreach (var wheel in wheels) wheel.SetPositionAndRotation(centre, root.rotation);

            // Each twelve-wheel bogie uses a single native sprung contact at the
            // midpoint of its axles. Sliding the nose trunnion during retraction
            // keeps the unweighted fork within the forward wheel compartment.
            Put(gear, "wheelRadius", radius);
            Put(gear, "suspensionTravel", travel);
            Put(gear, "maxCompression", travel - .065f);
            Put(gear, "springRate", nose ? 5650000f : 10600000f);
            Put(gear, "dampingRate", nose ? 568000f : 1500000f);
            Put(gear, "contactArea", nose ? .62f : 1.75f);
            Put(gear, "frictionCoef", nose ? .61f : .66f);
            Put(gear, "response", nose ? .74f : .86f);
            Put(gear, "rollingResistance", .023f);
            Put(gear, "steeringLock", nose ? 38f : 0f);
            Put(gear, "steeringSpeed", nose ? 37f : 0f);
            Put(gear, "extendedDrag", carrier.dragArea + (nose ? 1.85f : 4.2f));
            Put(gear, "mass", nose ? 1880f : 4350f);
            Put(gear, "foldDegrees", 90f);
            Put(gear, "foldSpeed", 23f);
            Put(gear, "hingeFoldMotion", Vector3.forward * (nose ? .50f : .75f));
            Put(gear, "strutRotation", 0f);
            Put(gear, "strutRotationTransform", unsprung);

            string side = nose ? "F" : sign < 0 ? "L" : "R";
            var top = Frame("HC87_Brace_socket_" + side, carrier.transform);
            top.position = root.TransformPoint(nose ? Point(0,10.34f,-1.47f) : Point(sign*14.6f,39.39f,-1.85f));
            var stay = Frame("HC87_Brace_" + side, gear.transform);
            stay.position = root.TransformPoint(nose ? Point(0,9,-2.62f) : Point(sign*14.6f,38,-2.62f));
            stay.LookAt(top);
            var brace = stay.gameObject.AddComponent<FlightBrace>();
            brace.socket = top;
            brace.gear = gear;
            brace.aircraft = root.GetComponent<Aircraft>();
            brace.hinge = hinge;
            brace.length = Vector3.Distance(stay.position, top.position);
            Put(gear, "movingParts", new[] { new GearPart { transform = stay, target = top } });
            var box = Read<Collider>(gear, "gearCollider") as BoxCollider;
            if (box)
            {
                box.center = new Vector3(0, nose ? -1.65f : -1.68f, 0);
                box.size = nose ? new Vector3(1.80f,3.30f,1.22f) : new Vector3(2.92f,3.36f,4.22f);
            }
            var doors = new List<LandingGear.GearDoor>();
            var wheelLeaves = new List<Transform>();
            foreach (int d in new[] { -1, 1 })
            {
                string suffix = side + (d < 0 ? "_L" : "_R");
                float x = sign * 14.6f + d * (nose ? 1.06f : 1.63f);
                float y = -3.50f;
                var axis = Frame("HC87_Door_" + suffix, carrier.transform);
                axis.SetPositionAndRotation(root.TransformPoint(Point(x,nose ? 9f : 38f,y)), root.rotation);
                var wheelAxis = Frame("HC87_Door_Well_" + suffix, carrier.transform);
                wheelAxis.SetPositionAndRotation(root.TransformPoint(Point(x,nose ? 9f : 38f,y)), root.rotation);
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
        public Aircraft aircraft;
        public float length;
        float lastTravel = -1f;
        Quaternion lastDoor;
        bool cover;
        void Awake() => gear.onGearBreak += Release;
        void Release(LandingGear broken) => enabled = false;
        void LateUpdate()
        {
            if (!socket || !gear || !hinge || length <= 0f || !legDoors[0]) return;
            float travel = Mathf.Abs(hinge.localRotation.x);
            var door = legDoors[0].localRotation;
            bool coversOpen = aircraft && aircraft.gearState != LandingGear.GearState.LockedExtended;
            if (lastTravel == travel && lastDoor.Equals(door) && cover == coversOpen) return;
            cover = coversOpen;
            lastTravel = travel;
            lastDoor = door;
            float z = Mathf.Clamp(Vector3.Distance(transform.position, socket.position) / length, .04f, 1.05f);
            if (Mathf.Abs(transform.localScale.z - z) > .0001f) transform.localScale = new Vector3(1f,1f,z);
            // Leg and wheel doors move together, then close the wheel-only
            // compartment on down lock. This also handles instant gear states.
            float gate = coversOpen ? 1f : 0f;
            for (int i=0;i<wheelDoors.Length;i++)
                if (wheelDoors[i] && legDoors[i])
                    wheelDoors[i].localRotation = Quaternion.Slerp(Quaternion.identity, legDoors[i].localRotation, gate);
        }
        void OnDestroy() { if (gear) gear.onGearBreak -= Release; }
    }

    // Native damage is the one source of state. Subscribe only on the HC-87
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


