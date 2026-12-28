using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace C17
{
    // Three native legs: nose on cockpit, one on each gearbay_ in the middle between the two drawn legs of three wheels that stand
    // behind each other there. The native component keeps contact, brakes, steering, sound, state and break-off. Its own transforms
    // are invisible drivers; GearLeg moves the drawn rig nodes from them (GearDoors.cs).
    internal static partial class Flight
    {
        // QA/ground_check.py reads the literals of this block. Units N/m, N s/m, m, kg.
        // Preload = compression at which the aircraft is drawn (180 t, 9 % on the nose).
        const float NoseSpring = 1600000f, NoseDamping = 170000f, NoseTravel = .80f, NoseLimit = .65f, NosePreload = .104f;
        const float MainSpring = 6400000f, MainDamping = 640000f, MainTravel = .95f, MainLimit = .52f, MainPreload = .125f;
        const float MainTrack = 3.72f;                               // half track: middle of the three wheels abreast
        const float NoseRadius = .490f, MainRadius = .610f;
        const float NoseContact = .240f, MainContact = 1.05f;        // tyre footprint, m^2 (2 and 6 tyres, made for soft fields)
        // frictionCoef is ONE cap for side force and braking together (LandingGear.cs).
        const float NoseFriction = .34f, MainFriction = .40f, RollingResistance = .017f;
        const float NoseLegKg = 1100f, MainLegKg = 4200f;
        // Outline of the drawn legs with their tyres, seen from above: width and length.
        static readonly Vector2 LegBoxNose = new Vector2(1.19f, .98f), LegBoxMain = new Vector2(2.83f, 3.68f);
        const float NoseLegDrag = 3.40f, MainLegDrag = 6.00f;        // added to the carrier's own drag area

        static void Gear(Aircraft aircraft, Dictionary<string, UnitPart> parts)
        {
            var legs = aircraft.GetComponentsInChildren<LandingGear>(true);
            if (legs.Length != 3) throw new InvalidOperationException("Tricycle gear required");
            var nodes = new Dictionary<string, Transform>();
            string seen = "";
            foreach (var gear in legs) seen += Strut(aircraft.transform, gear, parts, nodes);
            if (!seen.Contains("F") || !seen.Contains("L") || !seen.Contains("R"))
                throw new InvalidOperationException("Unexpected gear carriers " + seen);
        }

        static string Strut(Transform root, LandingGear gear, Dictionary<string, UnitPart> parts, Dictionary<string, Transform> nodes)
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
            // The rig nodes carry the donor's names, so the drivers get their own.
            hinge.name = "gear_" + side + "_hinge";
            gear.name = "gear_" + side + "_native";
            unsprung.name = "gear_" + side + "_shock";
            wheels[0].name = "gear_" + side + "_tyre";

            var leg = Frame("C17_GearLeg_" + side, carrier.transform).gameObject.AddComponent<GearLeg>();
            leg.Bind(root, parts, side, nodes);
            var fold = RigFrames.Row("gear_" + side + "_sprung");
            // One contact per side, midway between its two axles and in the middle of its wheels. The rig rows stand on the struts.
            var centre = Vector3.zero; int count = 0;
            foreach (var row in Rig.Rows)
                if (row.control == "spinw" && GearLeg.Side(row) == side) { centre += row.pivot; count++; }
            if (count != (nose ? 1 : 2)) throw new InvalidOperationException("Wheel rows on leg " + side + ": " + count);
            centre /= count;
            if (!nose) centre.x = Mathf.Sign(centre.x) * MainTrack;
            centre = root.TransformPoint(centre);

            // The native hinge turns about the same skewed axis as the drawn leg, from the same pivot.
            var axis = nodes["gear_" + side + "_sprung"].parent;
            var socket = Frame("C17_Trunnion_" + side, carrier.transform);
            socket.SetPositionAndRotation(axis.position, axis.rotation);
            hinge.SetParent(socket, false);
            hinge.localScale = Vector3.one;
            hinge.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            gear.transform.SetPositionAndRotation(axis.position, root.rotation);
            unsprung.SetPositionAndRotation(centre, root.rotation);
            bump.SetPositionAndRotation(centre + root.up * (travel - radius - preload), root.rotation);
            // The ground sensor stays on the airframe. On the leg it sweeps through the hulls of the body while the leg turns, and with the leg
            // turned the game takes any hit for a crash and breaks the leg off. check_ray.py measures what it can meet.
            cast.SetParent(socket, true);
            cast.SetPositionAndRotation(bump.position, root.rotation);
            axle.SetPositionAndRotation(centre, root.rotation);
            foreach (var wheel in wheels) wheel.SetPositionAndRotation(centre, root.rotation);

            Put(gear, "wheelRadius", radius);
            Put(gear, "suspensionTravel", travel);
            Put(gear, "maxCompression", nose ? NoseLimit : MainLimit);
            Put(gear, "springRate", nose ? NoseSpring : MainSpring);
            Put(gear, "dampingRate", nose ? NoseDamping : MainDamping);
            Put(gear, "contactArea", nose ? NoseContact : MainContact);
            Put(gear, "frictionCoef", nose ? NoseFriction : MainFriction);
            Put(gear, "response", nose ? .74f : .86f);
            Put(gear, "rollingResistance", RollingResistance);
            Put(gear, "steeringLock", nose ? 42f : 0f);
            Put(gear, "steeringSpeed", nose ? 32f : 0f);
            Put(gear, "extendedDrag", carrier.dragArea + (nose ? NoseLegDrag : MainLegDrag));
            Put(gear, "mass", nose ? NoseLegKg : MainLegKg);
            // Equal fold time on all legs: the first leg to lock snaps the other two.
            Put(gear, "foldDegrees", fold.full);
            Put(gear, "foldSpeed", Mathf.Abs(fold.full) / GearLeg.FoldSeconds);
            Put(gear, "hingeBaseAngles", Vector3.zero);
            Put(gear, "hingeFoldMotion", RigFrames.Slide(root, nodes[fold.name], fold.name));
            Put(gear, "strutRotation", 0f);
            Put(gear, "strutRotationTransform", unsprung);
            Put(gear, "movingParts", Array.Empty<GearPart>());

            // Only used by the broken-off leg: from the trunnion to the tyre contact.
            var box = (BoxCollider)Read<Collider>(gear, "gearCollider");
            var reach = root.InverseTransformVector(centre - axis.position);
            box.center = new Vector3(reach.x, .5f * (reach.y - radius), reach.z);
            box.size = new Vector3(nose ? LegBoxNose.x : LegBoxMain.x, radius - reach.y, nose ? LegBoxNose.y : LegBoxMain.y);

            // Native doors: one hidden clock. Its angle carries the native one-second door phase.
            var clock = Frame("C17_GearClock_" + side, carrier.transform);
            var door = new LandingGear.GearDoor { transform = clock, closedAngle = Vector3.zero, openAngle = new Vector3(0f, 0f, 90f) };
            door.Animate(1f);
            Put(gear, "gearDoors", new List<LandingGear.GearDoor> { door });
            leg.Drive(gear, hinge, clock, unsprung, wheels[0], Mathf.Abs(fold.full), preload);
            return side;
        }
    }
}
