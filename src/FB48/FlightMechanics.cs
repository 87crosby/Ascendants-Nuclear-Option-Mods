using System;
using System.Collections.Generic;
using UnityEngine;

namespace FB48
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
                var part = parts[prefix + side];
                var basis = Frame("FB48_Axis_" + part.name, part.transform);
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
                Put(device, "speedDeployed", 100f);
                Put(device, "speedRetracted", 142f);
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
                var part = (AeroPart)parts[group + side];
                var ctrl = part.GetComponent<ControlSurface>() ?? part.gameObject.AddComponent<ControlSurface>();
                var output = Frame(rudder ? "FB48_Yaw_" + side : "FB48_Pivot_" + group + side, parent);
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
                if (!rudder) return;

                // The two rudders toe inward at idle. The yaw lift frames see commanded
                // yaw only. Airbrake supplies symmetric drag independently of lift.
                var brake = part.gameObject.AddComponent<Airbrake>();
                var visual = Frame("FB48_Pivot_rudder_" + side, output);
                Put(brake, "transforms", new[] { visual });
                Put(brake, "constraints", Array.CreateInstance(Field(brake, "constraints").FieldType.GetElementType(), 0));
                Put(brake, "part", part);
                Put(brake, "aircraft", part.parentUnit);
                Put(brake, "dragAmount", .72f);
                Put(brake, "maxAngle", sign * 17f);
                Put(brake, "openSpeed", 1.25f);
            }

            var elevator = Hinge("elevator_", At(1.75f,19.35f,-.08f), At(6,19.35f,-.25f));
            var flap = Hinge("flap_", At(3.48f,15.43f,.13f), At(5.85f,15.87f,-.033f));
            var aileron = Hinge("aileron_", At(5.85f,15.87f,-.033f), At(8.55f,16.39f,-.218f));
            float Taper(float h) => (.80f - .55f) * Mathf.Lerp(.717f, .098f, (h - .205f) / (3.59f - .205f));
            var rudder = Hinge("tail_", At(2.047f + Taper(.205f),19.5712f,.205f),
                               At(3.293f + Taper(3.256f),21.4646f,3.256f), true);
            var droop = Frame("FB48_Droop_" + side, flap);
            Control("elevator_", elevator, -28f, 6f, 0f, 72f);
            Control("flap_", droop, 0f, 18f, 0f, 68f);
            Control("aileron_", aileron, 0f, 27f, 0f, 76f);
            Control("tail_", rudder, 0f, 0f, -12f, 55f, true);

            void Leading(string prefix, Vector3 start, Vector3 end, float boost)
            {
                var pivot = Frame("FB48_Pivot_" + prefix + side, Hinge(prefix, start, end));
                Schedule((AeroPart)parts[prefix + side], boost, pivot, 16f);
            }
            // Native area augmentation represents leading-edge lift, independent
            // of the visual lip rotation. A lost leading section loses its own boost.
            Leading("wing1_F", At(3.48f,11.96f,.13f), At(5.85f,13.61f,-.033f), 1.4f);
            Leading("wing2_F", At(5.85f,13.61f,-.033f), At(7.94f,15.08f,-.177f), .9f);
            Schedule((AeroPart)parts["wing1_" + side], 3f, null, 0f);
            Schedule((AeroPart)parts["flap_" + side], 0f, droop, -12f);
            foreach (string key in new[] { "elevator_", "flap_", "aileron_", "tail_", "wing1_F", "wing2_F", "wing1_" })
            {
                var part = parts[key + side];
                var health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = part.GetComponent<ControlSurface>();
                health.device = part.GetComponent<HighLiftDevice>();
            }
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
            var centre = root.TransformPoint(nose ? Point(0,5.32f,-2.335f) : Point(sign*2.12f,13.86f,-2.20f));
            // Offset main wheels rotate around the strut centreline as the leg folds.
            var shaft = centre - root.right * (sign * .274f);
            var mount = root.TransformPoint(nose ? Point(0,5.32f,-.38f) : Point(sign*1.846f,13.86f,-.29f));
            float radius = nose ? .385f : .52f;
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
            // extends by preload when unweighted. The centreline wheel transform drives
            // both nose tyres; they share a strut, a contact patch and a steering axis.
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
            Put(gear, "hingeFoldMotion", nose ? Vector3.down * .188f : Vector3.zero);
            Put(gear, "strutRotation", nose ? 90f : sign * 90f);
            if (nose)
            {
                // Keep the steering and packing rotations on separate frames. The
                // two tyres lie flat below the cockpit tub when the gear is stowed.
                var fold = Frame("FB48_FoldFork_F", gear.transform);
                unsprung.SetParent(fold, true);
                Put(gear, "strutRotationTransform", fold);
            }
            else Put(gear, "strutRotationTransform", unsprung);

            // The stay pivots at the strut and points back into a fixed socket.
            // A brace fixed to the main leg would rotate through the upper skin.
            string side = nose ? "F" : sign < 0 ? "L" : "R";
            var top = Frame("FB48_Brace_socket_" + side, carrier.transform);
            top.position = root.TransformPoint(nose ? Point(0,6.335f,-.485f) : Point(sign*1.615f,12.96f,-.26f));
            var stay = Frame("FB48_Brace_" + side, gear.transform);
            stay.position = root.TransformPoint(nose ? Point(0,5.32f,-1.533f) : Point(sign*1.846f,13.86f,-1.263f));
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
                box.center = new Vector3(.14f * sign, -1.1f, 0);
                box.size = nose ? new Vector3(.55f,2.3f,.75f) : new Vector3(.48f,2.4f,.98f);
            }
            var doors = new List<LandingGear.GearDoor>();
            var wheelLeaves = new List<Transform>();
            void AddDoor(int d)
            {
                string suffix = (nose ? "F_" : "") + (d < 0 ? "L" : "R");
                var axis = Frame("FB48_Door_" + suffix, carrier.transform);
                axis.position = root.TransformPoint(nose ? Point(d*.500f,5.65f,-1.060f) : Point(d*2.470f,13.50f,-.830f));
                var wheelAxis = Frame("FB48_Door_Well_" + suffix, carrier.transform);
                wheelAxis.position = root.TransformPoint(nose ? Point(d*.500f,7.10f,-1.060f) : Point(d*2.545f,12.02f,-.740f));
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

    // Native damage is the one source of state. Subscribe only on the actual Skua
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
