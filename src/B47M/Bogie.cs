using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace B47M
{
    internal static partial class Flight
    {
        // Paired tyres on each centreline axle share a native sprung contact.
        // The two smaller outrigger contacts carry roll reactions independently.
        static void InstallGear(Aircraft aircraft, Dictionary<string, UnitPart> parts)
        {
            var donor = aircraft.GetComponentsInChildren<LandingGear>(true);
            if (donor.Length != 3) throw new InvalidOperationException("B47M landing gear template mismatch");
            var forward = donor.Single(g => g.name == "gear_F_sprung");
            var shaft = UnityEngine.Object.Instantiate(Read<Transform>(forward, "gearHinge"), parts["fuselage_R"].transform, false);
            shaft.name = "gearHinge_A";
            foreach (var node in shaft.GetComponentsInChildren<Transform>(true))
                if (node.name.Contains("_F")) node.name = node.name.Replace("_F", "_A");
            var aft = shaft.GetComponentInChildren<LandingGear>(true);
            Gear(aircraft.transform, forward, (AeroPart)parts["fuselage_F"], "F", 0, 8.95f);
            Gear(aircraft.transform, aft, (AeroPart)parts["fuselage_R"], "A", 0, 19.95f);
            foreach (string side in new [] { "L", "R" })
                Gear(aircraft.transform, donor.Single(g => g.name == "gear_" + side + "_sprung"),
                    (AeroPart)parts["intake_" + side], side, side == "L" ? -6.78f : 6.78f, 13.35f);
        }

        static void Gear(Transform root, LandingGear gear, AeroPart carrier, string side, float x, float station)
        {
            bool forward = side == "F";
            bool main = forward || side == "A";
            var hinge = Read<Transform>(gear, "gearHinge");
            var unsprung = Read<GameObject>(gear, "unsprung").transform;
            var bump = Read<GameObject>(gear, "bumpStop").transform;
            var cast = Read<Transform>(gear, "castPoint");
            var axle = Read<Transform>(gear, "axle");
            var wheels = Read<Transform[]>(gear, "wheels");
            var centre = root.TransformPoint(Point(x, station, main ? -2.24f : -2.67f));
            var mount = root.TransformPoint(Point(x, station, main ? -.245f : -.56f));
            float radius = main ? .79f : .36f;
            float travel = main ? .94f : .68f;
            float preload = main ? .22f : .15f;

            Put(gear, "attachedPart", carrier);
            var baseFrame = Frame("B47M_GearMount_" + side, carrier.transform);
            baseFrame.SetPositionAndRotation(mount, root.rotation);
            hinge.SetParent(baseFrame, false);
            hinge.localScale = Vector3.one;
            hinge.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            gear.transform.SetPositionAndRotation(mount, root.rotation);
            unsprung.SetPositionAndRotation(centre, root.rotation);
            bump.SetPositionAndRotation(centre + root.up * (travel - radius - preload), root.rotation);
            cast.SetPositionAndRotation(bump.position, root.rotation);
            axle.SetPositionAndRotation(centre, root.rotation);
            foreach (var wheel in wheels) wheel.SetPositionAndRotation(centre, root.rotation);

            Put(gear, "wheelRadius", radius);
            Put(gear, "suspensionTravel", travel);
            Put(gear, "maxCompression", travel - .065f);
            Put(gear, "springRate", forward ? 1550000f : main ? 1900000f : GroundTurn.OutriggerRate);
            Put(gear, "dampingRate", forward ? 218000f : main ? 250000f : GroundTurn.OutriggerDamping);
            Put(gear, "contactArea", main ? .295f : .061f);
            Put(gear, "frictionCoef", forward ? .61f : main ? .66f : .42f);
            Put(gear, "response", main ? .66f : .43f);
            Put(gear, "rollingResistance", .021f);
            Put(gear, "braked", main);
            Put(gear, "steering", forward);
            Put(gear, "steeringLock", forward ? GroundTurn.FullLock : 0f);
            Put(gear, "steeringSpeed", forward ? 34f : 0f);
            Put(gear, "differentialBrakeFactor", 0f);
            Put(gear, "extendedDrag", carrier.dragArea + (main ? .97f : .29f));
            Put(gear, "mass", main ? 655f : 108f);
            Put(gear, "foldDegrees", forward ? 90f : -90f);
            Put(gear, "foldSpeed", 21f);
            Put(gear, "hingeFoldMotion", Vector3.zero);
            Put(gear, "strutRotation", 0f);
            Put(gear, "strutRotationTransform", unsprung);

            var top = Frame("B47M_Brace_socket_" + side, carrier.transform);
            top.position = root.TransformPoint(Point(x, forward ? 10.22f : main ? 18.68f : 12.2f, main ? -.52f : -.58f));
            var stay = Frame("B47M_Brace_" + side, gear.transform);
            stay.position = root.TransformPoint(Point(x, station, main ? -1.55f : -1.77f));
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
                box.center = new Vector3(0, main ? -1.395f : -1.585f, 0);
                box.size = main ? new Vector3(1.29f,2.79f,1.58f) : new Vector3(.385f,1.77f,.72f);
            }
            var doors = new List<LandingGear.GearDoor>();
            foreach (int d in new[] { -1, 1 })
            {
                string suffix = side + (d < 0 ? "_L" : "_R");
                float lateral = x + d * (main ? .74f : .21f);
                float y = forward ? -1.278f : main ? -1.059f : -1.06f;
                var axis = Frame("B47M_Door_" + suffix, carrier.transform);
                axis.SetPositionAndRotation(root.TransformPoint(Point(lateral, station, y)), root.rotation);
                var door = new LandingGear.GearDoor
                {
                    transform = axis, closedAngle = Vector3.zero,
                    openAngle = new Vector3(0, 0, d * 94f)
                };
                door.Animate(1f);
                doors.Add(door);
            }
            Put(gear, "gearDoors", doors);
            if (forward || !main)
            {
                var support = gear.gameObject.AddComponent<GroundTurn>();
                support.gear = gear;
                support.plane = root.GetComponent<Aircraft>();
                support.steering = forward;
                support.debris = main ? null : box;
            }
        }
    }

    // Native GearPart steers each telescopic drag stay. Sample the same hinge
    // as the native actuator so snapped, paused and replayed poses stay coupled.
    public sealed class FlightBrace : MonoBehaviour
    {
        public Transform socket, hinge;
        public LandingGear gear;
        public float length;
        float lastTravel = -1f;
        void Awake() => gear.onGearBreak += Release;
        void Release(LandingGear broken) => enabled = false;
        void LateUpdate()
        {
            if (!socket || !gear || !hinge || length <= 0f) return;
            float travel = Mathf.Abs(hinge.localRotation.x);
            if (lastTravel == travel) return;
            lastTravel = travel;
            float z = Mathf.Clamp(Vector3.Distance(transform.position, socket.position) / length, .01f, 1.05f);
            transform.localScale = new Vector3(1f, 1f, z);
        }
        void OnDestroy() { if (gear) gear.onGearBreak -= Release; }
    }
}
