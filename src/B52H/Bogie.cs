using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace B52H
{
    internal static partial class Flight
    {
        // The four twin-wheel units have four independent native contacts. Each
        // outboard wheel has its own sprung contact on the associated wing.
        static void Gear(Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var root = a.transform;
            var originals = a.GetComponentsInChildren<LandingGear>(true)
                .ToDictionary(g => Read<AeroPart>(g, "attachedPart").name);
            var front = originals["cockpit"];
            LandingGear Copy(LandingGear gear)
            {
                var existing = Read<Transform>(gear, "gearHinge");
                var duplicate = UnityEngine.Object.Instantiate(existing, existing.parent, false);
                // Instantiating the hinge remaps axle, wheels, dust effect,
                // cast point and sounds inside it. The new carrier and doors
                // are assigned below before the aircraft's first activation.
                return duplicate.GetComponentInChildren<LandingGear>(true);
            }
            var right = Copy(front);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                var main = originals["gearbay_" + side];
                var outrigger = Copy(main);
                Install(sign < 0 ? front : right, "F", (AeroPart)parts["fuselage_F"]);
                Install(main, "A", (AeroPart)parts["fuselage_R"]);
                Install(outrigger, "O", (AeroPart)parts["wing2_" + side]);

                void Install(LandingGear gear, string row, AeroPart carrier)
                {
                    bool tip = row == "O", steer = row == "F";
                    string id = row + side;
                    float x = sign * (tip ? 23.40f : .84f);
                    float station = steer ? 14.55f : tip ? 30.10f : 27.15f;
                    float radius = tip ? .29f : .64f;
                    float height = tip ? -.095f : -1.08f;
                    float travel = tip ? .70f : .94f;
                    float preload = tip ? .070f : .20f;
                    var mount = root.TransformPoint(Point(x, station, height));
                    var centre = root.TransformPoint(Point(x, station, radius - 3.68f));
                    var hinge = Read<Transform>(gear, "gearHinge");
                    var shaft = Read<GameObject>(gear, "unsprung").transform;
                    var bump = Read<GameObject>(gear, "bumpStop").transform;
                    var cast = Read<Transform>(gear, "castPoint");
                    var axle = Read<Transform>(gear, "axle");
                    var wheel = Read<Transform[]>(gear, "wheels").Single();

                    var socket = Frame("B52H_Trunnion_" + id, carrier.transform);
                    socket.SetPositionAndRotation(mount, root.rotation);
                    hinge.SetParent(socket, false);
                    hinge.name = "gearHinge_" + id;
                    hinge.localScale = Vector3.one;
                    hinge.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                    // Names here follow the exported families. The native
                    // unsprung reference always points at the lower slider.
                    gear.name = "gear_" + id + "_unsprung";
                    shaft.name = "gear_" + id + "_sprung";
                    wheel.name = "wheel_" + id;
                    axle.name = "axle_" + id;
                    gear.transform.SetPositionAndRotation(mount, root.rotation);
                    shaft.SetPositionAndRotation(centre, root.rotation);
                    bump.SetPositionAndRotation(centre + root.up * (travel - radius - preload), root.rotation);
                    cast.SetPositionAndRotation(bump.position, root.rotation);
                    axle.SetPositionAndRotation(centre, root.rotation);
                    wheel.SetPositionAndRotation(centre, root.rotation);

                    Put(gear, "attachedPart", carrier);
                    Put(gear, "aircraft", a);
                    Put(gear, "wheelRadius", radius);
                    Put(gear, "suspensionTravel", travel);
                    Put(gear, "maxCompression", travel - .06f);
                    Put(gear, "springRate", tip ? 235000f : 1780000f);
                    Put(gear, "dampingRate", tip ? 26000f : 210000f);
                    Put(gear, "contactArea", tip ? .06f : .245f);
                    Put(gear, "frictionCoef", tip ? .38f : .64f);
                    Put(gear, "response", tip ? .55f : .82f);
                    Put(gear, "rollingResistance", tip ? .024f : .020f);
                    Put(gear, "steering", steer);
                    Put(gear, "braked", !tip);
                    Put(gear, "differentialBrakeFactor", tip ? 0f : (float)sign);
                    Put(gear, "steeringLock", steer ? 28f : 0f);
                    Put(gear, "steeringSpeed", steer ? 33f : 0f);
                    // Extended drag overwrites the part's value. Each of the two
                    // legs on a body station assigns its full pair's increment.
                    Put(gear, "extendedDrag", carrier.dragArea + (tip ? .28f : 1.48f));
                    Put(gear, "mass", tip ? 135f : 815f);
                    Put(gear, "foldDegrees", row == "A" ? 90f : -90f);
                    Put(gear, "foldSpeed", 22.5f);
                    Put(gear, "hingeFoldMotion", tip ? Vector3.down * .184f : Vector3.zero);
                    Put(gear, "strutRotation", 0f);
                    Put(gear, "strutRotationTransform", shaft);
                    Put(gear, "movingParts", Array.Empty<GearPart>());
                    Put(gear, "foldVolume", .15f);
                    Put(gear, "latchVolume", .15f);
                    if (Read<Collider>(gear, "gearCollider") is BoxCollider box)
                    {
                        float length = height + 3.68f;
                        box.center = new Vector3(0f, -.5f * length, 0f);
                        box.size = new Vector3(tip ? .31f : .795f, length, radius * 2f);
                    }
                    // A native gear with zero door entries skips the close phase
                    // and snaps all the other legs early. The two outrigger doors
                    // follow their own sockets, including the final closed pose.
                    var panel = Frame("B52H_Door_" + id + "_" + side, carrier.transform);
                    panel.SetPositionAndRotation(tip ? mount :
                        root.TransformPoint(Point(sign * 1.26f, station, -1.86f)), root.rotation);
                    Put(gear, "gearDoors", new List<LandingGear.GearDoor>
                    {
                        new LandingGear.GearDoor { transform = panel, closedAngle = Vector3.zero,
                            openAngle = new Vector3(0f, 0f, sign * (tip ? 32f : 115f)) }
                    });
                }
            }
            if (a.GetComponentsInChildren<LandingGear>(true).Length != 6)
                throw new InvalidOperationException("B-52H requires six independent landing gear assemblies");
        }
    }
}
