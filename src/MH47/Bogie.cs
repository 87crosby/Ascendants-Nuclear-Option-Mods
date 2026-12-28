using System;
using System.Collections.Generic;
using UnityEngine;

namespace MH47
{
    // Four native legs that never fold: twin wheels under the front of the side tanks (FL, FR, braked), single swivelling wheels under the rear (RL, RR,
    // steered). The native component keeps contact, spring, brakes, steering, sound and break-off. Its own transforms are invisible drivers; GearLeg moves
    // the drawn rig nodes from them (GearDoors.cs). FixedGear.cs keeps the native gear state away from the legs. Call after the regions of Flight.Configure
    // have placed the parts: the drag of the legs is part of the drag of their tanks.
    internal static partial class Flight
    {
        // QA/ground_check.py reads the literals of this block and proves them. Units N/m, N s/m, m, kg.
        // Preload = compression at which the legs are drawn = droop of shape.py: 20 t standing. Unloaded, the wheels hang lower by that much. The rates share
        // the weight as the legs stand (64 : 36), so the aircraft keeps level within .6 degree from 12.5 to 24.5 t.
        const float ForeSpring = 208000f, ForeDamping = 42000f, ForeTravel = .80f, ForeLimit = .68f, ForePreload = .30f;
        const float RearSpring = 254000f, RearDamping = 32000f, RearTravel = .70f, RearLimit = .52f, RearPreload = .14f;
        const float ForeRadius = .330f, RearRadius = .330f;
        const float ForeContact = .100f, RearContact = .055f;        // footprint of the tyres, m^2: 60 to 80 N/cm^2 as on the donor
        const float ForeFriction = .50f, RearFriction = .50f;        // the tyres slide (.50 g) before a wheel lifts (.60 g with empty tanks)
        const float ForeResponse = 1f, RearResponse = 1.2f;          // degrees of slip to side force; the aft wheels hold a little better: no ground loop
        const float ForeLegKg = 140f, RearLegKg = 110f;              // leave the carrier when a leg breaks: less than its dry mass
        const float RollingDrag = .025f;
        // LandingGear.FixedUpdate steers towards yaw * steeringLock and clamps with the absolute value. The steered wheels stand aft: the sign is turned.
        const float SteerLock = -55f, SteerRate = 40f;               // degrees, degrees per second; GearLoads narrows the lock with speed
        const float BrakeSteer = 1f;                                 // pedal to the right brakes the right leg

        static void Gear(Aircraft aircraft, Dictionary<string, UnitPart> parts)
        {
            var legs = aircraft.GetComponentsInChildren<LandingGear>(true);
            if (legs.Length != GearLeg.Names.Length) throw new InvalidOperationException("Four landing gear legs required, found " + legs.Length);
            var nodes = new Dictionary<string, Transform>();
            var made = new GearLeg[GearLeg.Names.Length];
            foreach (var gear in legs)
            {
                var leg = Strut(aircraft.transform, gear, parts, nodes);
                int at = Array.IndexOf(GearLeg.Names, leg.side);
                if (made[at]) throw new InvalidOperationException("Two legs " + leg.side);
                made[at] = leg;
            }
            GearLoads.Install(aircraft, made);
            aircraft.gameObject.AddComponent<ArmingSwitch>().aircraft = aircraft;
        }

        static GearLeg Strut(Transform root, LandingGear gear, Dictionary<string, UnitPart> parts, Dictionary<string, Transform> nodes)
        {
            var carrier = Read<AeroPart>(gear, "attachedPart");
            string side = GearLeg.Letter(carrier.name) ?? throw new InvalidOperationException("Unexpected gear carrier " + carrier.name);
            bool rear = side[0] == 'R';
            float radius = rear ? RearRadius : ForeRadius, travel = rear ? RearTravel : ForeTravel, preload = rear ? RearPreload : ForePreload;

            var hinge = Read<Transform>(gear, "gearHinge");
            var unsprung = Read<GameObject>(gear, "unsprung").transform;
            var bump = Read<GameObject>(gear, "bumpStop").transform;
            var cast = Read<Transform>(gear, "castPoint");
            var axle = Read<Transform>(gear, "axle");
            var wheels = Read<Transform[]>(gear, "wheels");
            if (!cast || !gear.transform.IsChildOf(hinge) || !unsprung.IsChildOf(gear.transform) || !bump.IsChildOf(gear.transform) || wheels.Length != 1 || !wheels[0].IsChildOf(unsprung))
                throw new InvalidOperationException("Leg " + side + " of the donor is not built as measured");

            var leg = Frame("MH47_GearLeg_" + side, carrier.transform).gameObject.AddComponent<GearLeg>();
            leg.Bind(root, parts, side, nodes);
            var centre = root.TransformPoint(RigFrames.Row("wheel_" + side).pivot);      // one contact per leg, between the twin tyres of a forward leg

            // The native hinge stands still at angle zero. It is what the game drops when the leg breaks.
            hinge.SetParent(carrier.transform, false);
            hinge.localScale = gear.transform.localScale = Vector3.one;
            var pivot = centre + root.up * (travel - radius - preload);
            hinge.SetPositionAndRotation(pivot, root.rotation);
            hinge.localEulerAngles = Vector3.zero;                                       // exactly: the game reads the x angle and breaks the leg above 10
            gear.transform.SetPositionAndRotation(pivot, root.rotation);
            unsprung.SetPositionAndRotation(centre, root.rotation);
            bump.SetPositionAndRotation(pivot, root.rotation);
            cast.SetPositionAndRotation(pivot, root.rotation);
            axle.SetPositionAndRotation(centre, root.rotation);
            wheels[0].SetPositionAndRotation(centre, root.rotation);
            foreach (var t in new[] { unsprung, bump, cast, axle, wheels[0] }) t.localScale = Vector3.one;

            Put(gear, "wheelRadius", radius);
            Put(gear, "suspensionTravel", travel);
            Put(gear, "maxCompression", rear ? RearLimit : ForeLimit);
            Put(gear, "springRate", rear ? RearSpring : ForeSpring);
            Put(gear, "dampingRate", rear ? RearDamping : ForeDamping);
            Put(gear, "contactArea", rear ? RearContact : ForeContact);
            Put(gear, "frictionCoef", rear ? RearFriction : ForeFriction);
            Put(gear, "response", rear ? RearResponse : ForeResponse);
            Put(gear, "rollingResistance", RollingDrag);
            Put(gear, "steering", rear);
            Put(gear, "braked", !rear);
            Put(gear, "steeringLock", rear ? SteerLock : 0f);
            Put(gear, "steeringSpeed", rear ? SteerRate : 0f);
            // No castering: an aft wheel that follows the drift gives no side force, and with the braked wheels ahead of the centre of gravity the aircraft
            // would swap ends. It holds the commanded angle, as the real ones do with the swivel locks set.
            Put(gear, "aligningStrength", 0f);
            Put(gear, "differentialBrakeFactor", rear ? 0f : side == "FR" ? BrakeSteer : -BrakeSteer);
            Put(gear, "extendedDrag", carrier.dragArea);
            Put(gear, "mass", rear ? RearLegKg : ForeLegKg);
            // Nothing folds. The fold time still counts for the length of the native gear state change: one second.
            Put(gear, "foldDegrees", 0f);
            Put(gear, "foldSpeed", 1f);
            Put(gear, "hingeFoldMotion", Vector3.zero);
            Put(gear, "hingeBaseAngles", Vector3.zero);
            Put(gear, "strutRotation", 0f);
            Put(gear, "movingParts", Array.Empty<GearPart>());
            Put(gear, "gearDoors", new List<LandingGear.GearDoor>());

            // Only used by the broken-off leg: from the top of the stroke to the tyre contact, over the tyres.
            var box = (BoxCollider)Read<Collider>(gear, "gearCollider");
            box.transform.localScale = Vector3.one;
            box.enabled = false;
            var reach = box.transform.InverseTransformPoint(centre);
            var top = box.transform.InverseTransformPoint(pivot);
            box.center = (reach + top) * .5f + new Vector3(0f, -.5f * radius, 0f);
            box.size = new Vector3(rear ? .30f : .62f, Mathf.Abs(top.y - reach.y) + radius, 2f * radius);

            leg.Drive(gear, hinge, unsprung, wheels[0], preload);
            return leg;
        }
    }
}
