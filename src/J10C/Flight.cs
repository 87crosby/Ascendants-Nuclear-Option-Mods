// J-10C. All positions are metres in the aircraft's original art coordinates.
// The stock Fighter1 is only a component template. Never edit a scene aircraft here.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace J10C
{
    internal static partial class Flight
    {
        internal const float DryKg = 9000f;
        internal const float FuelKg = 3200f;
        const float G = 9f;
        const float Corner = 175f;
        const string Centre = "J10C_MassFrame";
        static readonly Vector3 HubInertia = new Vector3(9700f, 10500f, 2150f);
        static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 9.55f - station);
        static FieldInfo Field(object o, string k) => AccessTools.Field(o.GetType(), k)
            ?? throw new MissingFieldException(o.GetType().Name, k);
        static void Put(object o, string k, object value) => Field(o, k).SetValue(o, value);
        static T Read<T>(object o, string k) => (T)Field(o, k).GetValue(o);

        static Transform Frame(string name, Transform parent)
        {
            var t = new GameObject(name).transform;
            t.gameObject.layer = parent.gameObject.layer;
            t.SetParent(parent, false);
            return t;
        }

        // Move the physics pivot without translating child equipment.
        static void PlacePart(Transform t, Vector3 position)
        {
            var translation = position - t.position;
            t.position = position;
            for (int i = 0; i < t.childCount; ++i) t.GetChild(i).position -= translation;
        }

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "J10C")
                throw new InvalidOperationException("Flight setup requires the private inactive J10C prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["J10C"];
            float dry = 0, fuel = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Read<GameObject[]>(parts["wingtip_L"], "disintegrationEffects");
            var medium = Read<GameObject[]>(parts["fuselage"], "disintegrationEffects");

            void Region(string key, float x, float station, float h, float kg, float tankKg,
                        float area, float drag, float liftStation)
            {
                void Build(string name, int sign)
                {
                    var p = (AeroPart)parts[name];
                    if (p.parentUnit != a || !assigned.Add(p))
                        throw new InvalidOperationException("Unexpected attachment " + name);
                    var com = root.TransformPoint(Point(sign * x, station, h));
                    if (p != main) PlacePart(p.transform, com);
                    Frame(Centre, p.transform).position = com;
                    p.mass = kg;
                    dry += kg;
                    Put(p, "centerOfMass", null);
                    Put(p, "baseMass", 0f);
                    var cell = p.GetComponent<FuelTank>();
                    if ((cell != null) != (tankKg > 0))
                        throw new InvalidOperationException("Unexpected fuel cell " + name);
                    if (cell)
                    {
                        Put(cell, "part", p);
                        Put(cell, "fuelCapacity", tankKg);
                        cell.fuelMass = 0;
                        fuel += tankKg;
                    }
                    p.SetWingArea(area);
                    p.dragArea = drag;
                    // The job applies force at the rigidbody mass centre and adds
                    // a torque from this offset in the rotating lift frame.
                    var lift = Frame("J10C_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    bool vertical = key == "rudder" || key == "vstab1" || key == "vstab2";
                    bool wing = key.StartsWith("wing", StringComparison.Ordinal) || key == "flap_" || key == "aileron_";
                    float bank = vertical ? 90f : wing ? -1.10f * sign : 0f;
                    float incidence = wing ? .85f : key == "canard_" ? 1.1f : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(lift.position - com));
                    // 0.35 adds the offset to this marker for an aircraft that flies as one body (AI away from the camera),
                    // so the marker belongs to the mass centre, as on the stock aircraft. Full physics uses only the offset.
                    lift.position = com;
                    Put(p, "disintegrateObjects", Array.Empty<GameObject>());
                    Put(p, "disintegrationEffects", p.mass < 300 ? small : medium);
                    SetStructure(p, key, sign < 0 ? "L" : "R", area, tankKg, parts);
                }
                if (x > 0) { Build(key + "L", -1); Build(key + "R", 1); }
                else Build(key, 0);
            }

            // Region         x     station  h      dry    tank   area    drag    lift station
            Region("nose",      0,   1.37f, -.14f,  235,   0,   .31f, .045f,  1.44f);
            Region("cockpit",   0,   3.98f,  .08f,  840,   0,   .82f, .110f,  4.21f);
            Region("fuselage",  0,   7.59f,  .02f, 1020, 870,  2.67f, .128f,  7.94f);
            Region("J10C",      0,  11.83f,  .01f, 1340, 420,  3.15f, .217f, 11.77f);
            Region("tail",      0,  15.18f, -.02f,  661,   0,   .72f, .154f, 14.96f);
            Region("vstab1",    0,  13.90f,  .87f,  155,   0,  1.78f, .036f, 13.62f);
            Region("vstab2",    0,  14.98f, 2.01f,  145,   0,  2.76f, .027f, 14.63f);
            Region("rudder",    0,  15.92f, 2.01f,   80,   0,  1.55f, .011f, 15.88f);
            Region("cheek_",  .70f,  6.21f,  .19f,   95,   0,   .53f, .021f,  6.17f);
            Region("canard_",1.42f,  6.45f,  .21f,  123,   0,  2.05f, .014f,  6.43f);
            Region("intake_", .36f,  5.86f, -.61f,  182,   0,   .43f, .130f,  5.78f);
            Region("weaponbay_",.67f,9.47f, -.59f,  364,   0,   .82f, .066f,  9.45f);
            Region("wing1a_",1.23f,  9.53f, -.43f,  442, 375,  3.72f, .036f,  9.60f);
            Region("wing1b_",1.31f, 11.56f, -.44f,  309, 370,  2.20f, .021f, 11.62f);
            Region("wing2_", 2.60f, 11.07f, -.46f,  406, 210,  4.54f, .032f, 11.02f);
            Region("wingtip_",3.93f,12.07f, -.48f,  145,   0,  1.65f, .016f, 11.93f);
            Region("flap_",  1.75f, 13.05f,-.515f,   88,   0,  1.40f, .009f, 12.98f);
            Region("aileron_",3.58f,13.04f,-.515f,  108,   0,  1.69f, .012f, 12.96f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg)
                throw new InvalidOperationException($"J10C mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            // The stock left fore box incorrectly reaches across to the opposite aft box.
            FuelTank Cell(string key) => parts[key].GetComponent<FuelTank>();
            foreach (string side in new [] { "L", "R" })
            {
                Put(Cell("wing1a_" + side), "connectedTanks", new[] { Cell("wing1b_" + side), Cell("fuselage") });
                Put(Cell("wing1b_" + side), "connectedTanks", new[] { Cell("J10C") });
                Put(Cell("wing2_" + side), "connectedTanks", new[] { Cell("wing1a_" + side), Cell("wing1b_" + side) });
            }
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 1.96f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = 19277f, stallSpeed = 249f,
                maneuverability = G, maxSpeed = 1980f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            Propulsion(root, parts);
            Surfaces(root, parts);
            foreach (var gear in a.GetComponentsInChildren<LandingGear>(true)) Gear(root, gear, parts);
        }

        static void SetStructure(AeroPart p, string key, string side, float area, float fuel,
                                 Dictionary<string,UnitPart> parts)
        {
            bool hub = key == "J10C";
            bool hinged = key == "canard_" || key == "flap_" || key == "aileron_" || key == "rudder";
            Put(p, "criticalPart", hub);
            Put(p, "structuralThreshold", key == "fuselage" ? -65f : key == "cockpit" ? -90f : 0f);
            Put(p, "integrityThreshold", hinged ? -48f : -100f);
            // Keep Fighter1's native section armor and impact materials. One
            // active load path per section avoids loops and left/right differences.
            if (hub) return;
            var carrier = parts[key switch
            {
                "nose" => "cockpit",
                "cockpit" or "intake_" or "cheek_" => "fuselage",
                "canard_" => "cheek_" + side,
                "vstab2" => "vstab1",
                "rudder" => "vstab2",
                "wing2_" => "wing1a_" + side,
                "flap_" => "wing1b_" + side,
                "wingtip_" => "wing2_" + side,
                "aileron_" => "wingtip_" + side,
                _ => "J10C"
            }];
            var main = parts["J10C"];
            p.transform.SetParent(hinged || key == "cockpit" ? carrier.transform : main.transform, true);
            // A star joint carries this part alone. The anatomical carrier's
            // native tensor releases outboard pieces when that carrier fails.
            // CreateJoints multiplies the serialized force and torque by ten.
            float allowance = key switch
            {
                "wing1a_" or "wing1b_" or "wing2_" or "weaponbay_" => 900f,
                "wingtip_" => 340f,
                _ => 0f
            };
            float force = Mathf.Max(18000f, 72f * (p.mass + fuel + allowance) + 8400f * area);
            if (key == "tail") force = Mathf.Max(force, 70000f); // native nozzle thrust
            if (key == "cockpit") force = Mathf.Max(force, 110000f);
            var primary = p.Joints[0];
            primary.connectedPart = main;
            primary.tensor = carrier;
            primary.anchor = null;
            primary.solverIterations = 32;
            primary.breakForce = force;
            primary.breakTorque = 1.5f * force;
            p.Joints = new[] { primary };
        }

        // SetComplexPhysics unparents AeroParts and resets the root COM.
        // SetSimplePhysics merges them again onto the single remote body.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "J10C" || a.partLookup == null) return;
            var moment = Vector3.zero;
            float kg = 0;
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached()) continue;
                var t = p.transform.Find(Centre);
                if (!t) continue;
                bool separate = !a.simplePhysics && p.rb && p.rb.gameObject == p.gameObject;
                Put(p, "centerOfMass", separate ? t : null);
                if (separate)
                {
                    p.rb.centerOfMass = t.localPosition;
                    p.rb.solverIterations = 32;
                }
                else if (a.simplePhysics)
                {
                    moment += a.transform.InverseTransformPoint(t.position) * p.mass;
                    kg += p.mass;
                }
            }
            if (!a.rb) return;
            if (a.simplePhysics)
            {
                if (kg > 0)
                {
                    a.rb.centerOfMass = moment / kg;
                    a.rb.mass = kg;
                }
            }
            else
            {
                a.rb.inertiaTensorRotation = Quaternion.identity;
                a.rb.inertiaTensor = HubInertia;
            }
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.aircraftGLimit = G;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1150f;
            param.takeoffSpeed = 96f;
            param.approachSpeed = 92f;
            param.landingSpeed = 87f;
            param.shortLandingSpeed = 84f;
            param.turningRadius = 1450f;
            param.groundTurningRadius = 12f;
            param.cruiseThrottle = .83f;
            param.DefaultFuelLevel = .75f;
            param.maxSpeed = 550f;
            var fbw = a.GetComponentInChildren<ControlsFilter>(true).GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .84f);
            Put(fbw, "maxRollAngularVel", 6.3f);
            Put(fbw, "takeoffSpeed", 78f);
            Put(fbw, "rollTightness", .46f);
            Put(fbw, "rollTrimRate", .025f);
            Put(fbw, "yawTightness", 2.7f);
            Put(fbw, "alphaLimiter", 24f);
            Put(fbw, "alphaLimiterStrength", .10f);
            Put(fbw, "pFactorFast", 7.8f);
            Put(fbw, "dFactorFast", 1.25f);
            var pilot = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(Read<object>(pilot, "forwardFlightController"), "referenceAirspeed", Corner);
        }

        static void Propulsion(Transform root, Dictionary<string, UnitPart> parts)
        {
            var jet = root.GetComponent<Turbojet>();
            var nozzle = parts["tail"].GetComponentInChildren<JetNozzle>(true);
            jet.maxThrust = 85000f;
            Put(jet, "maxSpeed", 550f);
            Put(jet, "spoolRate", 1340f);
            Put(jet, "fuelConsumptionMin", .20f);
            Put(jet, "fuelConsumptionMax", 1.36f);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", 50f);
            Put(jet, "criticalParts", new[] { parts["J10C"], parts["tail"], parts["intake_L"], parts["intake_R"] });
            Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .81f),
                  new Keyframe(11000, .59f), new Keyframe(15000, .34f), new Keyframe(20000, .06f)));
            // The donor flame mesh begins 0.814 m aft of its transform. Set the
            // effect origin inside the liner, while thrust and haze use the exit.
            var exit = root.TransformPoint(Point(0, 16.26f, 0));
            nozzle.transform.SetPositionAndRotation(exit + root.forward * .87f, root.rotation);
            nozzle.transform.localScale = new Vector3(.84f, .84f, 1f);
            Read<Transform>(nozzle, "thrustTransform").SetPositionAndRotation(exit, root.rotation);
            var haze = Read<object>(nozzle, "heatHaze");
            Read<ParticleSystem>(haze, "system").transform.SetPositionAndRotation(exit, root.rotation * Quaternion.Euler(0, 180f, 0));
            var burners = Read<Array>(nozzle, "afterburners");
            foreach (var burner in burners)
            {
                Put(burner, "thrust", 48000f / burners.Length);
                Put(burner, "fuelConsumption", 3.85f / burners.Length);
            }
        }
    }
}
