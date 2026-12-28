using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace YF23
{
    // Three native legs of the donor Multirole1: nose on cockpit, one wheel each on gearbay_. The native component keeps contact, brakes,
    // steering, sound, state and break-off. Its own transforms are invisible drivers; GearLeg moves the drawn rig
    // nodes from them (GearDoors.cs).
    internal static partial class Flight
    {
        // The Python checks read the literals of this block. Units N/m, N s/m, m, kg. Values: Design/lanes/gear.md, checked by QA/ground_check.py.
        // Preload = compression at which the legs are drawn: 24 t standing. Unloaded, the wheels hang lower by that much
        // (undercarriage_rig.py N_DROOP, M_DROOP).
        const float NoseSpring = 240000f, NoseDamping = 36000f, NoseTravel = .70f, NoseLimit = .60f, NosePreload = .127f;
        const float MainSpring = 750000f, MainDamping = 90000f, MainTravel = .70f, MainLimit = .60f, MainPreload = .140f;
        const float NoseRadius = .285f, MainRadius = .381f;
        const float NoseContact = .028f, MainContact = .042f;        // tyre footprint, m^2
        const float NoseFriction = .85f, MainFriction = .80f;
        const float NoseLegKg = 200f, MainLegKg = 200f;
        const float NoseLegDrag = 1.50f, MainLegDrag = 2.00f;        // LandingGear.extendedDrag

        static void Gear(Aircraft aircraft, Dictionary<string, UnitPart> parts)
        {
            var legs = aircraft.GetComponentsInChildren<LandingGear>(true);
            if (legs.Length != 3) throw new InvalidOperationException("Tricycle gear required");
            var nodes = new Dictionary<string, Transform>();
            string seen = "";
            var made = new List<GearLeg>();
            foreach (var gear in legs) seen += Strut(aircraft.transform, gear, parts, nodes, made);
            if (!seen.Contains("F") || !seen.Contains("L") || !seen.Contains("R"))
                throw new InvalidOperationException("Unexpected gear carriers " + seen);
            GearLoads.Install(aircraft, made);
        }

        static string Strut(Transform root, LandingGear gear, Dictionary<string, UnitPart> parts, Dictionary<string, Transform> nodes, List<GearLeg> made)
        {
            var carrier = Read<AeroPart>(gear, "attachedPart");
            string side = carrier.name == "cockpit" ? "F" : carrier.name == "gearbay_L" ? "L" : carrier.name == "gearbay_R" ? "R"
                : throw new InvalidOperationException("Unexpected gear carrier " + carrier.name);
            bool nose = side == "F";
            float radius = nose ? NoseRadius : MainRadius;
            float travel = nose ? NoseTravel : MainTravel;
            float preload = nose ? NosePreload : MainPreload;

            var hinge = Read<Transform>(gear, "gearHinge");
            var unsprung = Read<GameObject>(gear, "unsprung").transform;
            var bump = Read<GameObject>(gear, "bumpStop").transform;
            var cast = Read<Transform>(gear, "castPoint");
            var axle = Read<Transform>(gear, "axle");
            var wheels = Read<Transform[]>(gear, "wheels");
            // Without a cast point the game would make its own at run time.
            if (!cast) Put(gear, "castPoint", cast = Frame("gear_" + side + "_cast", gear.transform));
            // The rig nodes carry the donor's names, so the drivers get their own.
            hinge.name = "gear_" + side + "_hinge";
            gear.name = "gear_" + side + "_native";
            unsprung.name = "gear_" + side + "_shock";
            wheels[0].name = "gear_" + side + "_tyre";

            var leg = Frame("YF23_GearLeg_" + side, carrier.transform).gameObject.AddComponent<GearLeg>();
            leg.Bind(root, parts, side, nodes);
            made.Add(leg);
            var fold = RigFrames.Row("gear_" + side + "_sprung");
            // One contact per leg, at its wheel.
            var centre = Vector3.zero; int count = 0;
            foreach (var row in Rig.Rows)
                if (row.control == "spinw" && GearLeg.Side(row) == side) { centre += row.pivot; count++; }
            if (count != 1) throw new InvalidOperationException("Wheel rows on leg " + side + ": " + count);
            centre = root.TransformPoint(centre);

            // The native hinge turns about the same axis line as the drawn leg, but always in the positive sense: the game tears
            // a loaded leg off as soon as the hinge shows more than 10 degrees, and a negative turn reads as 350.
            var axis = nodes["gear_" + side + "_sprung"].parent;
            var socket = Frame("YF23_Trunnion_" + side, carrier.transform);
            socket.SetPositionAndRotation(axis.position, axis.rotation * Quaternion.AngleAxis(fold.full < 0f ? 180f : 0f, Vector3.up));
            hinge.SetParent(socket, false);
            hinge.localScale = Vector3.one;
            hinge.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            gear.transform.SetPositionAndRotation(axis.position, root.rotation);
            unsprung.SetPositionAndRotation(centre, root.rotation);
            unsprung.localScale = bump.localScale = Vector3.one;
            bump.SetPositionAndRotation(centre + root.up * (travel - radius - preload), root.rotation);
            cast.SetPositionAndRotation(bump.position, root.rotation);
            axle.SetPositionAndRotation(centre, root.rotation);
            foreach (var wheel in wheels) { wheel.localScale = Vector3.one; wheel.SetPositionAndRotation(centre, root.rotation); }

            Put(gear, "wheelRadius", radius);
            Put(gear, "suspensionTravel", travel);
            Put(gear, "maxCompression", nose ? NoseLimit : MainLimit);
            Put(gear, "springRate", nose ? NoseSpring : MainSpring);
            Put(gear, "dampingRate", nose ? NoseDamping : MainDamping);
            Put(gear, "contactArea", nose ? NoseContact : MainContact);
            Put(gear, "frictionCoef", nose ? NoseFriction : MainFriction);
            // Tyre response, steering lock and speed are the numbers of all stock fighters. GearLoads.cs narrows the lock with speed.
            Put(gear, "response", 1f);
            Put(gear, "rollingResistance", nose ? .01f : .05f);
            Put(gear, "steering", nose);
            Put(gear, "braked", !nose);
            Put(gear, "steeringLock", nose ? 45f : 0f);
            Put(gear, "steeringSpeed", nose ? 60f : 0f);
            Put(gear, "aligningStrength", nose ? 5f : 0f);
            Put(gear, "extendedDrag", (nose ? NoseLegDrag : MainLegDrag));
            Put(gear, "mass", nose ? NoseLegKg : MainLegKg);
            // Equal fold time on all legs: the first leg to lock snaps the other two.
            Put(gear, "foldDegrees", Mathf.Abs(fold.full));
            Put(gear, "foldSpeed", Mathf.Abs(fold.full) / GearLeg.FoldSeconds);
            Put(gear, "hingeFoldMotion", Vector3.zero);
            // The game writes zero into this transform while the leg moves. On the wheel it would fight the steering angle.
            Put(gear, "strutRotation", 0f);
            Put(gear, "strutRotationTransform", Frame("gear_" + side + "_idle", gear.transform));
            Put(gear, "movingParts", Array.Empty<GearPart>());

            // Only used by the broken-off leg: from the trunnion to the tyre contact.
            var box = (BoxCollider)Read<Collider>(gear, "gearCollider");
            var reach = root.InverseTransformVector(centre - axis.position);
            box.center = reach * .5f + new Vector3(0f, -.5f * radius, 0f);
            box.size = new Vector3(nose ? .25f : .35f, radius - reach.y, 2f * radius);

            // Native doors: one hidden clock. Its angle carries the native one-second door phase.
            var clock = Frame("YF23_GearClock_" + side, carrier.transform);
            var door = new LandingGear.GearDoor { transform = clock, closedAngle = Vector3.zero, openAngle = new Vector3(0f, 0f, 90f) };
            door.Animate(1f);
            Put(gear, "gearDoors", new List<LandingGear.GearDoor> { door });
            leg.Drive(gear, hinge, clock, unsprung, wheels[0], Mathf.Abs(fold.full), preload);
            return side;
        }
    }
}
