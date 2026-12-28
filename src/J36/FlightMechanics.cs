using System;
using System.Collections.Generic;
using UnityEngine;

namespace J36
{
    internal static partial class Flight
    {
        static float ExtraLift(string key) =>
            key == "wing1_" ? 2.4f : key == "wing1_F" ? 1.4f : key == "wing2_F" ? .9f : 0f;

        // Native animation modifies local X. Align an empty parent with the hinge line
        // and give the actuator an identity rest angle. This also lets high-lift droop
        // and pilot inputs coexist without writing to the same transform.
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            Vector3 At(float x, float station, float h) => root.TransformPoint(Point(x * sign, station, h));
            Transform Hinge(string prefix, Vector3 near, Vector3 far)
            {
                var part = parts[prefix + side];
                var basis = Frame("J36_Axis_" + part.name, part.transform);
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

            void Control(string group, Transform parent, float pitch, float roll, float speed)
            {
                var part = (AeroPart)parts[group + side];
                var ctrl = part.GetComponent<ControlSurface>() ?? part.gameObject.AddComponent<ControlSurface>();
                var output = Frame("J36_Pivot_" + group + side, parent);
                Put(ctrl, "visibleMesh", output.gameObject);
                Put(ctrl, "attachedSurface", part);
                Put(ctrl, "flap", false);
                Put(ctrl, "brakeRange", 0f);
                Put(ctrl, "pitchRange", pitch);
                Put(ctrl, "rollRange", sign * roll);
                Put(ctrl, "yawRange", 0f);
                Put(ctrl, "servoSpeed", speed);
                // Differential drag at the outboard panels steers the aircraft.
                // Idle opens the two halves on both sides as an airbrake.
                bool split = group == "aileron_";
                Put(ctrl, "maxSplit", split ? SplitAngle : 0f);
                Put(ctrl, "splitUpper", split ? Frame("J36_Upper_" + side, output) : null);
                Put(ctrl, "splitLower", split ? Frame("J36_Lower_" + side, output) : null);
                Put(ctrl, "splitDrag", split ? SplitDrag : 0f);
                Put(ctrl, "yawSplitFactor", split ? sign * YawFactor : 0f);
                if (split)
                {
                    var inner = parts["flap_" + side].GetComponent<ControlSurface>();
                    Put(ctrl, "splitSound", Read<AudioClip>(inner, "splitSound"));
                    Put(ctrl, "splitVolumeMultiplier", .85f);
                    Put(ctrl, "splitPitchMax", 1.30f);
                }
                part.LiftNormal.SetParent(output, true);
            }

            // Three independent trailing panels per side on the tailless delta.
            var elevator = Hinge("elevator_", At(4.48f,20.82f,.07f), At(6.04f,20.58f,.0625f));
            var flap = Hinge("flap_", At(6.04f,20.58f,.0625f), At(7.6f,20.34f,.055f));
            var aileron = Hinge("aileron_", At(7.6f,20.34f,.055f), At(11f,19.86f,.04f));
            var droop = Frame("J36_Droop_" + side, flap);
            Control("elevator_", elevator, -29f, 3f, 74f);
            Control("flap_", droop, -24f, 10f, 68f);
            Control("aileron_", aileron, -18f, 20f, 74f);

            void Leading(string prefix, Transform hinge)
            {
                var pivot = Frame("J36_Pivot_" + prefix + side, hinge);
                Schedule((AeroPart)parts[prefix + side], ExtraLift(prefix), pivot, 16f);
            }
            // Area augmentation represents the leading-edge lift. Damage to
            // either segment also removes that segment's low-speed contribution.
            Leading("wing1_F", Hinge("wing1_F", At(4.48f,11.60f,.07f), At(7.60f,14.89f,.055f)));
            Leading("wing2_F", Hinge("wing2_F", At(7.60f,14.89f,.055f), At(11,18.45f,.04f)));
            Schedule((AeroPart)parts["wing1_" + side], ExtraLift("wing1_"), null, 0f);
            Schedule((AeroPart)parts["flap_" + side], 0f, droop, -3f);
            foreach (string key in new[] { "elevator_", "flap_", "aileron_", "wing1_F", "wing2_F", "wing1_" })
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
            var centre = root.TransformPoint(nose ? Point(0,5.32f,-2.335f) : Point(sign*3.18f,16.1f,-2.20f));
            // Offset main wheels rotate around the strut centreline as the leg folds.
            var shaft = centre - root.right * (sign * .274f);
            var mount = root.TransformPoint(nose ? Point(0,5.32f,-.38f) : Point(sign*2.906f,16.1f,-.29f));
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
            Put(gear, "springRate", nose ? 540000f : 810000f);
            Put(gear, "dampingRate", nose ? 67500f : 131000f);
            Put(gear, "contactArea", nose ? .059f : .15f);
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
            Put(gear, "hingeFoldMotion", nose ? Vector3.up * -.445f : new Vector3(0f,.155f,.82f));
            Put(gear, "strutRotation", nose ? 90f : sign * 90f);
            if (nose)
            {
                // Keep the steering and packing rotations on separate frames. The
                // two tyres lie flat below the cockpit tub when the gear is stowed.
                var fold = Frame("J36_FoldFork_F", gear.transform);
                unsprung.SetParent(fold, true);
                Put(gear, "strutRotationTransform", fold);
                var top = Frame("J36_Brace_socket", carrier.transform);
                top.position = root.TransformPoint(Point(0,6.335f,-.38f));
                var stay = Frame("J36_Brace_F", gear.transform);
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
                // The native rolling transform keeps the contact at the middle
                // of the tandem. Each wheel receives its own local rotation.
                string side = sign < 0 ? "L" : "R";
                var rig = unsprung.gameObject.AddComponent<J36Truck>();
                rig.carrier = carrier.transform;
                rig.rolling = wheels[0];
                rig.axle = wheels[0].parent;
                rig.hinge = hinge;
                rig.side = sign;
                rig.truck = Frame("J36_Truck_" + side, unsprung);
                rig.truck.SetPositionAndRotation(centre, root.rotation);
                rig.front = Frame("J36_Wheel_" + side + "0", rig.truck);
                rig.rear = Frame("J36_Wheel_" + side + "1", rig.truck);
                rig.front.localPosition = Vector3.forward * .54f;
                rig.rear.localPosition = Vector3.back * .54f;
            }
            var box = Read<Collider>(gear, "gearCollider") as BoxCollider;
            if (box)
            {
                box.center = new Vector3(.14f * sign, -1.1f, 0);
                box.size = nose ? new Vector3(.55f,2.3f,.75f) : new Vector3(.48f,2.4f,1.86f);
            }
            var doors = new List<LandingGear.GearDoor>();
            void AddDoor(int d)
            {
                var axis = Frame("J36_Door_" + (nose ? "F_" : "") + (d < 0 ? "L" : "R"), carrier.transform);
                axis.position = root.TransformPoint(nose ? Point(d * .49f,6.45f,-.99f) : Point(d * 3.60f,14.83f,-.93f));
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

    public sealed class J36Truck : MonoBehaviour
    {
        public Transform carrier, rolling, axle, hinge, truck, front, rear;
        public int side;

        void LateUpdate()
        {
            if (!carrier || !rolling || !axle || !hinge || !truck || !front || !rear) return;
            // The stock leg folds forward and twists around the oleo. Keep the
            // tandem longitudinal as it packs flat against the outer bay wall.
            float angle = Mathf.Clamp(Mathf.DeltaAngle(0f, hinge.localEulerAngles.x), 0f, 90f);
            truck.rotation = carrier.rotation * Quaternion.AngleAxis(-side * angle, Vector3.forward);
            var spin = Quaternion.Inverse(axle.rotation) * rolling.rotation;
            front.localRotation = rear.localRotation = spin;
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

    // Native damage is the one source of state. Subscribe only on the actual J36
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
