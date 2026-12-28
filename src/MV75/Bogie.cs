using System;
using System.Collections.Generic;
using UnityEngine;

namespace MV75
{
    // Three native legs: twin main wheels on sponson_L/R, twin tail wheel on tail (letter F in the rig). The native component keeps
    // contact, brakes, steering, sound, state and break-off. Its own transforms are invisible drivers; GearLeg moves the drawn rig
    // nodes from them (GearDoors.cs). Call after the regions of Flight.Configure have placed the parts and set their drag areas.
    internal static partial class Flight
    {
        // QA/ground_check.py reads the literals of this block. Units N/m, N s/m, m, kg.
        // Preload = compression at which the legs are drawn: 13.6 t standing. Unloaded, the wheels hang lower by that much.
        // Spring rates in the ratio of the standing loads (69 : 31), so the aircraft keeps level at every mass.
        const float TailSpring = 480000f, TailDamping = 38000f, TailTravel = .75f, TailLimit = .52f, TailPreload = .085f;
        const float MainSpring = 545000f, MainDamping = 56000f, MainTravel = .75f, MainLimit = .55f, MainPreload = .085f;
        const float TailRadius = .260f, MainRadius = .290f;
        const float TailContact = .060f, MainContact = .068f;        // footprint of the twin tyres, m^2: 70 N/cm^2 as on the donor
        // The centre of gravity stands 2.6 m high over a narrow triangle: the tyres must slide before a wheel lifts (.44 g at 8.2 t).
        const float TailFriction = .46f, MainFriction = .42f;
        const float TailResponse = 1.3f, MainResponse = 1f;          // degrees of slip to side force; the tail holds a little better: no ground loop
        const float TailLegKg = 80f, MainLegKg = 110f;               // leave the carrier when a leg breaks: less than its dry mass
        const float TailLegDrag = .16f, MainLegDrag = .24f;          // m^2, on top of the drag area of the carrier
        // The wheel steers BEHIND the centre of gravity: a right turn needs its front edge to the left, so the lock is negative.
        // LandingGear.FixedUpdate steers towards yaw * steeringLock and clamps with the absolute value.
        const float TailLock = -45f, TailSteerRate = 40f;            // degrees, degrees per second; GearLoads narrows the lock with speed
        const float BrakeSteer = 1f;                                 // pedal to the right brakes the right leg

        static void Gear(Aircraft aircraft, Dictionary<string, UnitPart> parts)
        {
            var legs = aircraft.GetComponentsInChildren<LandingGear>(true);
            if (legs.Length != 3) throw new InvalidOperationException("Three landing gear legs required, found " + legs.Length);
            var nodes = new Dictionary<string, Transform>();
            var made = new List<GearLeg>();
            foreach (var gear in legs) made.Add(Strut(aircraft.transform, gear, parts, nodes));
            foreach (var side in new[] { "F", "L", "R" })
                if (made.FindAll(l => l.side == side).Count != 1) throw new InvalidOperationException("Not exactly one leg " + side);
            GearLoads.Install(aircraft, made);
        }

        static GearLeg Strut(Transform root, LandingGear gear, Dictionary<string, UnitPart> parts, Dictionary<string, Transform> nodes)
        {
            var carrier = Read<AeroPart>(gear, "attachedPart");
            string side = GearLeg.Letter(carrier.name) ?? throw new InvalidOperationException("Unexpected gear carrier " + carrier.name);
            bool tail = side == "F";
            float radius = tail ? TailRadius : MainRadius, travel = tail ? TailTravel : MainTravel, preload = tail ? TailPreload : MainPreload;

            var hinge = Read<Transform>(gear, "gearHinge");
            var unsprung = Read<GameObject>(gear, "unsprung").transform;
            var bump = Read<GameObject>(gear, "bumpStop").transform;
            var cast = Read<Transform>(gear, "castPoint");
            var axle = Read<Transform>(gear, "axle");
            var wheels = Read<Transform[]>(gear, "wheels");
            if (!cast) Put(gear, "castPoint", cast = Frame("gear_" + side + "_cast", gear.transform));
            // The rig nodes carry the donor's names, so the drivers get their own.
            hinge.name = "gear_" + side + "_hinge";
            gear.name = "gear_" + side + "_native";
            unsprung.name = "gear_" + side + "_shock";
            wheels[0].name = "gear_" + side + "_tyre";

            var leg = Frame("MV75_GearLeg_" + side, carrier.transform).gameObject.AddComponent<GearLeg>();
            leg.Bind(root, parts, side, nodes);
            var centre = root.TransformPoint(RigFrames.Row("wheel_" + side).pivot);      // one contact per leg, between the twin tyres
            var pivot = nodes["gear_" + side + "_sprung"].parent.position;

            // The native hinge is a clock: its angle runs evenly from 0 to FoldDegrees. The drawn legs lean 9 and turn 105 degrees and the
            // main legs shorten, so none of that can come from this angle; GearLeg computes it. The game tears a loaded leg off at more than
            // 10 degrees (and a negative turn reads as 350), so the clock stays below that in the positive sense, as on the donor (6 degrees).
            var socket = Frame("MV75_Trunnion_" + side, carrier.transform);
            socket.SetPositionAndRotation(pivot, root.rotation);
            hinge.SetParent(socket, false);
            hinge.localScale = Vector3.one;
            hinge.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            if (!gear.transform.IsChildOf(hinge)) throw new InvalidOperationException("Leg " + side + " does not hang on its hinge");
            gear.transform.SetPositionAndRotation(pivot, root.rotation);
            unsprung.SetPositionAndRotation(centre, root.rotation);
            unsprung.localScale = bump.localScale = Vector3.one;
            bump.SetPositionAndRotation(centre + root.up * (travel - radius - preload), root.rotation);
            cast.SetPositionAndRotation(bump.position, root.rotation);
            axle.SetPositionAndRotation(centre, root.rotation);
            foreach (var wheel in wheels) { wheel.localScale = Vector3.one; wheel.SetPositionAndRotation(centre, root.rotation); }

            Put(gear, "wheelRadius", radius);
            Put(gear, "suspensionTravel", travel);
            Put(gear, "maxCompression", tail ? TailLimit : MainLimit);
            Put(gear, "springRate", tail ? TailSpring : MainSpring);
            Put(gear, "dampingRate", tail ? TailDamping : MainDamping);
            Put(gear, "contactArea", tail ? TailContact : MainContact);
            Put(gear, "frictionCoef", tail ? TailFriction : MainFriction);
            Put(gear, "response", tail ? TailResponse : MainResponse);
            Put(gear, "rollingResistance", .02f);
            Put(gear, "steering", tail);
            Put(gear, "braked", !tail);
            Put(gear, "steeringLock", tail ? TailLock : 0f);
            Put(gear, "steeringSpeed", tail ? TailSteerRate : 0f);
            // No castering: a tail wheel that follows the drift gives no side force, and with the main wheels ahead of the centre of
            // gravity the aircraft would swap ends. It holds the commanded angle, like a locked tail wheel.
            Put(gear, "aligningStrength", 0f);
            Put(gear, "differentialBrakeFactor", tail ? 0f : side == "R" ? BrakeSteer : -BrakeSteer);
            Put(gear, "extendedDrag", carrier.dragArea + (tail ? TailLegDrag : MainLegDrag));
            Put(gear, "mass", tail ? TailLegKg : MainLegKg);
            // Equal fold time on all legs: the first leg to lock snaps the other two.
            Put(gear, "foldDegrees", GearLeg.FoldDegrees);
            Put(gear, "foldSpeed", GearLeg.FoldDegrees / GearLeg.FoldSeconds);
            Put(gear, "hingeFoldMotion", Vector3.zero);
            // The game writes zero into this transform while the leg moves. On the wheel it would fight the steering angle.
            Put(gear, "strutRotation", 0f);
            Put(gear, "strutRotationTransform", Frame("gear_" + side + "_idle", gear.transform));
            Put(gear, "movingParts", Array.Empty<GearPart>());

            // Only used by the broken-off leg: from the trunnion to the tyre contact, over both tyres.
            var box = (BoxCollider)Read<Collider>(gear, "gearCollider");
            box.transform.localScale = Vector3.one;
            var reach = box.transform.InverseTransformPoint(centre);
            var top = box.transform.InverseTransformPoint(pivot);
            box.center = (reach + top) * .5f + new Vector3(0f, -.5f * radius, 0f);
            box.size = new Vector3(tail ? .55f : .65f, Mathf.Abs(top.y - reach.y) + radius, 2f * radius);

            // Native doors: one hidden clock. Its angle carries the native one-second door phase.
            var clock = Frame("MV75_GearClock_" + side, carrier.transform);
            var door = new LandingGear.GearDoor { transform = clock, closedAngle = Vector3.zero, openAngle = new Vector3(0f, 0f, 90f) };
            door.Animate(1f);
            Put(gear, "gearDoors", new List<LandingGear.GearDoor> { door });
            leg.Drive(gear, hinge, clock, unsprung, wheels[0], preload);
            return leg;
        }
    }
}
