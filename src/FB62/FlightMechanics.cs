using System;
using System.Collections.Generic;
using UnityEngine;

namespace FB62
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
                var basis = Frame("FB62_Axis_" + part.name, part.transform);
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
                var output = Frame("FB62_Pivot_" + (rudder ? "rudder_" : group) + side, parent);
                Put(ctrl, "visibleMesh", output.gameObject);
                Put(ctrl, "attachedSurface", part);
                Put(ctrl, "flap", false);
                Put(ctrl, "brakeRange", 0f);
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

            // Three independent trailing panels per side on the tailless delta.
            var inner = Hinge("elevator_", At(3.62f,18.12f,-.10f), At(5.04f,18.381f,-.065f));
            var flap = Hinge("flap_", At(5.04f,18.381f,-.065f), At(6.45f,18.64f,-.03f));
            var aileron = Hinge("aileron_", At(6.45f,18.64f,-.03f), At(9.52f,19.22f,.05f));
            var droop = Frame("FB62_Droop_" + side, flap);
            Control("elevator_", inner, -30f, 4f, 0f, 74f);
            Control("flap_", droop, -25f, 14f, 0f, 66f);
            Control("aileron_", aileron, -20f, 23f, 0f, 76f);
            if (sign > 0)
            {
                // The fixed lower fillet (tail_L) and upper blade (tail_R)
                // are centreline bodies. Only the rudder mesh follows this servo.
                var rudder = Hinge("tail_", At(0,20.94f,1.57f), At(0,21.62f,4.05f), true);
                Control("tail_", rudder, 0f, 0f, -17f, 59f, true);
            }

            // At idle each inner-wing panel raises independently. Neither the
            // rudder nor the elevon lift transforms are moved by the airbrakes.
            var inboard = (AeroPart)parts["wing1_" + side];
            var spoiler = Frame("FB62_Brake_" + side, inboard.transform);
            spoiler.SetPositionAndRotation(At(4.1f,15.9f,.210f),root.rotation);
            var brake = inboard.gameObject.AddComponent<Airbrake>();
            Put(brake, "transforms", new[] { spoiler });
            Put(brake, "constraints", Array.CreateInstance(Field(brake, "constraints").FieldType.GetElementType(), 0));
            Put(brake, "part", inboard);
            Put(brake, "aircraft", inboard.parentUnit);
            Put(brake, "dragAmount", .75f);
            Put(brake, "maxAngle", 48f);
            Put(brake, "openSpeed", 1.35f);

            void Leading(string prefix, Vector3 start, Vector3 end, float boost)
            {
                var pivot = Frame("FB62_Pivot_" + prefix + side, Hinge(prefix, start, end));
                Schedule((AeroPart)parts[prefix + side], boost, pivot, 16f);
            }
            // Native area augmentation represents leading-edge lift, independent
            // of the visual lip rotation. A lost leading section loses its own boost.
            Leading("wing1_F", At(3.62f,11.13f,-.10f), At(6.45f,14.18f,-.03f), 1.4f);
            Leading("wing2_F", At(6.45f,14.18f,-.03f), At(9.52f,17.40f,.05f), .9f);
            Schedule(inboard, 2.5f, null, 0f);
            Schedule((AeroPart)parts["flap_" + side], 0f, droop, -5f);
            foreach (string key in new[] { "elevator_", "flap_", "aileron_", "tail_", "wing1_F", "wing2_F", "wing1_" })
            {
                if (key == "tail_" && sign < 0) continue;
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
            var centre = root.TransformPoint(nose ? Point(0,5.32f,-2.335f) : Point(sign*2.68f,15.14f,-2.20f));
            // Offset main wheels rotate around the strut centreline as the leg folds.
            var shaft = centre - root.right * (sign * .274f);
            var mount = root.TransformPoint(nose ? Point(0,5.32f,-.38f) : Point(sign*2.406f,15.14f,-.29f));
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
            Put(gear, "springRate", nose ? 370000f : 685000f);
            Put(gear, "dampingRate", nose ? 44700f : 99400f);
            Put(gear, "contactArea", nose ? .056f : .083f);
            Put(gear, "frictionCoef", nose ? .62f : .66f);
            Put(gear, "response", nose ? .76f : .85f);
            Put(gear, "rollingResistance", .028f);
            Put(gear, "steeringLock", nose ? 31f : 0f);
            Put(gear, "steeringSpeed", nose ? 45f : 0f);
            Put(gear, "extendedDrag", carrier.dragArea + (nose ? .35f : .54f));
            Put(gear, "mass", nose ? 210f : 310f);
            // Both sets of doors close after the same three-second leg travel.
            // The nose wheels tuck aft behind the seats. The mains translate up
            // into the wing roots, clearing the thin outboard edge of each bay.
            float foldAngle = nose ? 98f : 90f;
            Put(gear, "foldDegrees", foldAngle);
            Put(gear, "foldSpeed", foldAngle / 3f);
            Put(gear, "hingeFoldMotion", Vector3.up * (nose ? -.445f : .155f));
            Put(gear, "strutRotation", nose ? 90f : sign * 90f);
            if (nose)
            {
                // Keep the steering and packing rotations on separate frames. The
                // two tyres lie flat below the cockpit tub when the gear is stowed.
                var fold = Frame("FB62_FoldFork_F", gear.transform);
                unsprung.SetParent(fold, true);
                Put(gear, "strutRotationTransform", fold);
                var top = Frame("FB62_Brace_socket", carrier.transform);
                top.position = root.TransformPoint(Point(0,6.335f,-.38f));
                var stay = Frame("FB62_Brace_F", gear.transform);
                stay.position = root.TransformPoint(Point(0,5.32f,-1.533f));
                stay.LookAt(top);
                var brace = stay.gameObject.AddComponent<FlightBrace>();
                brace.socket = top;
                brace.gear = gear;
                brace.length = Vector3.Distance(stay.position, top.position);
                Put(gear, "movingParts", new[] { new GearPart { transform = stay, target = top } });
            }
            else
            {
                Put(gear, "strutRotationTransform", unsprung);
                Put(gear, "movingParts", Array.Empty<GearPart>());
            }
            var box = Read<Collider>(gear, "gearCollider") as BoxCollider;
            if (box)
            {
                box.center = new Vector3(.14f * sign, -1.1f, 0);
                box.size = nose ? new Vector3(.55f,2.3f,.75f) : new Vector3(.48f,2.4f,.98f);
            }
            var doors = new List<LandingGear.GearDoor>();
            void AddDoor(int d)
            {
                var axis = Frame("FB62_Door_" + (nose ? "F_" : "") + (d < 0 ? "L" : "R"), carrier.transform);
                axis.position = root.TransformPoint(nose ? Point(d * .35f,6.45f,-.99f) : Point(d * 3.03f,14.25f,-.68f));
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
        }
    }

    // LandingGear rotates the stay toward its socket. Only the telescoping length
    // needs an update. Release the upper socket if the wheel assembly breaks off.
    public sealed class FlightBrace : MonoBehaviour
    {
        public Transform socket;
        public LandingGear gear;
        public float length;
        void Awake() => gear.onGearBreak += Release;
        void Release(LandingGear broken) => enabled = false;
        void LateUpdate()
        {
            if (!socket || !gear || length <= 0f) return;
            float z = Mathf.Clamp(Vector3.Distance(transform.position, socket.position) / length, .04f, 1.05f);
            if (Mathf.Abs(transform.localScale.z - z) > .0001f) transform.localScale = new Vector3(1f,1f,z);
        }
        void OnDestroy() { if (gear) gear.onGearBreak -= Release; }
    }

    // Native damage is the one source of state. Subscribe only on the actual Caracal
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
