using System;
using System.Collections.Generic;
using UnityEngine;

namespace SU47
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
                var basis = Frame("SU47_Axis_" + part.name, part.transform);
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
                var output = Frame("SU47_Pivot_" + (rudder ? "rudder_" : group) + side, parent);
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

            // The foreplane and stabilator act on opposite sides of the CG.
            // Leading, trailing and brake hinges follow the anhedral and sweep.
            var canard = Hinge("wingRoot_", At(1.80f,9.85f,.29f), At(3.52f,9.85f,.29f));
            var stabilator = Hinge("elevator_", At(2.08f,19.20f,.05f), At(3.65f,19.20f,.05f));
            var flap = Hinge("flap_", At(2.86f,16.18f,.165f), At(5.30f,14.57f,.095f));
            var aileron = Hinge("aileron_", At(5.30f,14.57f,.095f), At(7.76f,12.94f,.025f));
            var rudder = Hinge("tail_", At(2.14f,19.20f,.52f), At(2.51f,20.20f,3.28f), true);
            var droop = Frame("SU47_Droop_" + side, flap);
            Control("wingRoot_", canard, 18f, 2f, 0f, 88f);
            Control("elevator_", stabilator, -23f, 4f, 0f, 82f);
            Control("flap_", droop, -6f, 13f, 0f, 72f);
            Control("aileron_", aileron, 0f, 25f, 0f, 85f);
            Control("tail_", rudder, 0f, 0f, -17f, 68f, true);

            var inboard = (AeroPart)parts["wing1_" + side];
            var spoiler = Frame("SU47_Brake_" + side, Hinge("wing1_", At(3.20f,14.43f,.368f), At(4.35f,14.43f,.278f)));
            var brake = inboard.gameObject.AddComponent<Airbrake>();
            Put(brake, "transforms", new[] { spoiler });
            Put(brake, "constraints", Array.CreateInstance(Field(brake, "constraints").FieldType.GetElementType(), 0));
            Put(brake, "part", inboard);
            Put(brake, "aircraft", inboard.parentUnit);
            Put(brake, "dragAmount", .51f);
            Put(brake, "maxAngle", 48f);
            Put(brake, "openSpeed", 1.35f);

            void Leading(string prefix, Vector3 start, Vector3 end, float boost)
            {
                var pivot = Frame("SU47_Pivot_" + prefix + side, Hinge(prefix, start, end));
                Schedule((AeroPart)parts[prefix + side], boost, pivot, 16f);
            }
            // Native area augmentation represents leading-edge lift, independent
            // of the visual lip rotation. A lost leading section loses its own boost.
            Leading("wing1_F", At(2.86f,14.19f,.165f), At(5.30f,13.05f,.095f), 1.35f);
            Leading("wing2_F", At(5.30f,13.05f,.095f), At(7.76f,11.91f,.025f), .90f);
            Schedule(inboard, 2.15f, null, 0f);
            Schedule((AeroPart)parts["flap_" + side], 0f, droop, -5f);
            foreach (string key in new[] { "wingRoot_", "elevator_", "flap_", "aileron_", "tail_", "wing1_F", "wing2_F", "wing1_" })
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
            var centre = root.TransformPoint(nose ? Point(0,5.84f,-2.56f) : Point(sign*1.91f,13.89f,-2.405f));
            // Offset main wheels rotate around the strut centreline as the leg folds.
            var shaft = centre - root.right * (sign * .274f);
            var mount = root.TransformPoint(nose ? Point(0,5.84f,-.38f) : Point(sign*1.636f,13.89f,-.29f));
            float radius = nose ? .30f : .455f;
            float travel = nose ? .58f : .73f;
            float preload = nose ? .100f : .164f;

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
            Put(gear, "springRate", nose ? 360000f : 640000f);
            Put(gear, "dampingRate", nose ? 42000f : 90700f);
            Put(gear, "contactArea", nose ? .056f : .083f);
            Put(gear, "frictionCoef", nose ? .55f : .59f);
            Put(gear, "response", nose ? .76f : .85f);
            Put(gear, "rollingResistance", .028f);
            Put(gear, "steeringLock", nose ? 31f : 0f);
            Put(gear, "steeringSpeed", nose ? 45f : 0f);
            Put(gear, "extendedDrag", carrier.dragArea + (nose ? .35f : .54f));
            Put(gear, "mass", nose ? 210f : 310f);
            // Both sets of doors close after the same three-second leg travel.
            // The nose wheels tuck aft behind the seat. The mains translate up
            // into the wing roots, clearing the thin outboard edge of each bay.
            float foldAngle = nose ? 87f : 90f;
            Put(gear, "foldDegrees", foldAngle);
            Put(gear, "foldSpeed", foldAngle / 3f);
            // The front hinge traverses forward on a short track so the fork
            // fits ahead of the pressure bulkhead at station 7.72. The main
            // hinges use the opposite local Z direction on their reversed mounts.
            Put(gear, "hingeFoldMotion", nose ? new Vector3(0,-.125f,.778f) : new Vector3(0,.205f,.760f));
            Put(gear, "strutRotation", nose ? 96.3f : sign * 90f);
            if (nose)
            {
                // Keep the steering and packing rotations on separate frames. The
                // two tyres lie flat below the cockpit tub when the gear is stowed.
                var fold = Frame("SU47_FoldFork_F", gear.transform);
                unsprung.SetParent(fold, true);
                Put(gear, "strutRotationTransform", fold);
            }
            else Put(gear, "strutRotationTransform", unsprung);

            // Keep the top of each telescopic stay at its socket even when
            // the moving leg has folded into a nearly horizontal position.
            string id = nose ? "F" : sign < 0 ? "L" : "R";
            var top = Frame("SU47_Brace_socket_" + id, carrier.transform);
            top.position = root.TransformPoint(nose ? Point(0,6.855f,-.38f) : Point(sign*1.34152f,12.972f,-.29f));
            var stay = Frame("SU47_Brace_" + id, gear.transform);
            stay.position = shaft + root.up * (radius + .417f);
            stay.LookAt(top);
            var brace = stay.gameObject.AddComponent<FlightBrace>();
            brace.socket = top;
            brace.gear = gear;
            brace.length = Vector3.Distance(stay.position, top.position);
            Put(gear, "movingParts", new[] { new GearPart { transform = stay, target = top } });
            var box = Read<Collider>(gear, "gearCollider") as BoxCollider;
            if (box)
            {
                box.center = new Vector3(.14f * sign, -1.24f, 0);
                box.size = nose ? new Vector3(.61f,2.48f,.60f) : new Vector3(.59f,2.57f,.91f);
            }
            var doors = new List<LandingGear.GearDoor>();
            void AddDoor(int d)
            {
                var axis = Frame("SU47_Door_" + (nose ? "F_" : "") + (d < 0 ? "L" : "R"), carrier.transform);
                axis.position = root.TransformPoint(nose ? Point(d * .32f,6.50f,-.94f) : Point(d * 2.22f,13.3f,-.86f));
                var door = new LandingGear.GearDoor
                {
                    transform = axis, closedAngle = Vector3.zero,
                    openAngle = new Vector3(0, 0, d * (nose ? 96.5f : 93.3f))
                };
                // Art binds in the measured open pose. Add an extra ten degrees
                // of operating travel at the nose to clear the turning fork.
                door.Animate(1f);
                if (nose) door.openAngle.z = d * 106.5f;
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

    // Native damage is the one source of state. Subscribe only on the actual Berkut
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
