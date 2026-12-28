// Su-47 — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SU47
{
    internal static partial class Flight
    {
        internal const float DryKg = 19500f;
        internal const float FuelKg = 8600f;
        const float G = 9.0f;
        const float Corner = 189f;
        const string Centre = "SU47_MassFrame";
        static readonly Vector3 HubInertia = new Vector3(27500f, 32100f, 7600f);

        internal static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 12.70f - station);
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

        // Move each simulation pivot without implicitly translating child equipment.
        // Save local world points while the prefab holder is still inactive.
        static void PlacePart(Transform t, Vector3 position)
        {
            var translation = position - t.position;
            t.position = position;
            for (int i = 0; i < t.childCount; ++i) t.GetChild(i).position -= translation;
        }

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "SU47")
                throw new InvalidOperationException("Berkut setup requires the private inactive SU47 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["SU47"];
            // The simulation connects each section to the central rigidbody once.
            // Keep its real anatomical parent as the tensor, so losing a panel also
            // frees its dependants. Change parents before Awake records repair poses.
            void Attach(string name, string carrier)
            {
                var child = (AeroPart)parts[name];
                var parent = parts[carrier];
                child.transform.SetParent(parent.transform, true);
                var primary = child.Joints[0];
                primary.connectedPart = main;
                primary.tensor = parent;
                child.Joints = new[] { primary };
            }
            Attach("fuselage_F", "SU47");
            Attach("cockpit", "fuselage_F");
            Attach("nose", "cockpit");
            Attach("fuselage_R", "SU47");
            Attach("tail", "fuselage_R");
            foreach (var k in new[] { "L", "R" })
            {
                Attach("intake_" + k, "fuselage_F");
                Attach("wingRoot_" + k, "intake_" + k);
                Attach("gearbay_" + k, "SU47");
                Attach("wing1_" + k, "gearbay_" + k);
                Attach("wing1_F" + k, "wing1_" + k);
                Attach("flap_" + k, "wing1_" + k);
                Attach("wing2_" + k, "wing1_" + k);
                Attach("wing2_F" + k, "wing2_" + k);
                Attach("aileron_" + k, "wing2_" + k);
                Attach("wingtip_" + k, "wing2_" + k);
                Attach("engine_" + k, "fuselage_R");
                Attach("nozzle_" + k, "engine_" + k);
                Attach("tail_" + k, "engine_" + k);
                Attach("elevator_" + k, "engine_" + k);
            }
            float dry = 0, fuel = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Read<GameObject[]>(parts["nozzle_L"], "disintegrationEffects");
            var medium = Read<GameObject[]>(parts["fuselage_F"], "disintegrationEffects");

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
                    // AeroJob applies forces at the rigidbody mass centre and adds the
                    // rotated offset as torque. The marker itself is not the lever arm.
                    var lift = Frame("SU47_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    bool wing = key.StartsWith("wing", StringComparison.Ordinal) || key == "gearbay_"
                             || key == "flap_" || key == "aileron_" || key == "elevator_";
                    bool fin = key == "tail_";
                    // Anhedral follows the swept wing. Positive local X is up on
                    // both rudder hinges, even on the port fin.
                    float bank = fin ? 90f - 7.64f * sign : wing && key != "wingRoot_" && key != "elevator_" ? -1.64f * sign : 0f;
                    float incidence = key == "wingRoot_" ? 1.8f : key == "elevator_" ? 0f : wing ? 1.0f : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(lift.position - com));
                    // 0.35 adds the offset to this marker for an aircraft that flies as one body (AI away from the camera),
                    // so the marker belongs to the mass centre, as on the stock aircraft. Full physics uses only the offset.
                    lift.position = com;
                    SetStructure(p, key, area, tankKg, small, medium);
                }
                if (x > 0) { Build(key + "L", -1); Build(key + "R", 1); }
                else Build(key, 0);
            }

            // Measurements are local to the art. The wingRoot pair carries only
            // the small cells at the foreplane pivots. Entries with x > 0 mirror.
            // Effective area uses the game's Multirole1 lift curves.
            //      key               x        s        h    kg  fuel    area   drag    lift s
            Region("nose",             0,   1.95f,   -.28f,   757,     0,   .16f,  .060f,   1.71f);
            Region("cockpit",          0,   5.52f,    .06f,  2000,     0,  1.50f,  .118f,   5.80f);
            Region("fuselage_F",       0,   8.95f,    .10f,  1600,  1760,   5.0f,  .113f,   8.81f);
            Region("SU47",             0,  12.70f,    .23f,  2060,  1470,   6.5f,  .119f,  12.16f);
            Region("fuselage_R",       0,  15.64f,    .18f,  1120,   830,   2.1f,  .093f,  15.45f);
            Region("tail",             0,  18.17f,    .15f,   405,     0,   .45f,  .035f,  18.12f);
            Region("intake_",      1.33f,   8.78f,   -.29f,   720,     0,  2.65f,  .154f,   8.47f);
            Region("wingRoot_",    2.40f,   9.96f,    .29f,   199,    35,  3.05f,  .022f,   9.73f);
            Region("gearbay_",     1.64f,  12.93f,   -.08f,  1030,  1050,  6.10f,  .113f,  12.43f);
            Region("engine_",      1.05f,  17.38f,   -.16f,  1575,     0,  1.24f,  .051f,  17.52f);
            Region("nozzle_",      .935f,  20.58f,  -.163f,   279,     0,   .34f,  .035f,  20.58f);
            Region("tail_",        2.26f,  18.99f,    1.4f,   320,     0,  4.70f,  .034f,  18.79f);
            Region("elevator_",    2.86f,  19.86f,    .05f,   186,     0,  4.36f,  .031f,  19.15f);
            Region("wing1_",       4.00f,  14.58f,   .131f,   620,   805,  7.35f,  .035f,  14.18f);
            Region("wing2_",       6.42f,  13.18f,   .063f,   365,   380,  4.78f,  .022f,  13.08f);
            Region("wingtip_",     8.02f,  12.33f,   .018f,   109,     0,  1.22f,  .008f,  12.25f);
            Region("wing1_F",      3.99f,  13.38f,   .133f,   104,     0,  1.95f,  .010f,  13.32f);
            Region("wing2_F",      6.40f,  12.33f,   .063f,    71,     0,  1.22f,  .007f,  12.28f);
            Region("flap_",        4.00f,  15.96f,   .131f,   110,     0,  2.92f,  .009f,  15.88f);
            Region("aileron_",     6.41f,  14.23f,   .063f,    91,     0,  2.27f,  .011f,  14.20f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg)
                throw new InvalidOperationException($"Berkut mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 2.86f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = 34000f, stallSpeed = 258f,
                maneuverability = G, maxSpeed = 2160f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Propulsion(root, sign, side, parts);
                Surfaces(root, sign, side, parts);
            }
            foreach (var gear in a.GetComponentsInChildren<LandingGear>(true)) Gear(root, gear);
        }

        static void SetStructure(AeroPart p, string key, float area, float fuel, GameObject[] small, GameObject[] medium)
        {
            // The simulation multiplies these serialized joint ratings by ten.
            // Reserve for uneven lift, attached equipment and runway compression.
            float carried = key == "gearbay_" || key == "wing1_" ? 1600f : key == "wing2_" ? 900f : 0f;
            float bound = Mathf.Max(36000f, 62f * (p.mass + fuel + carried) + 9600f * area);
            if (key == "elevator_" || key == "tail_" || key == "wingRoot_")
                bound = Mathf.Max(128000f, bound);
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                j.solverIterations = 32;
                j.breakForce = Mathf.Max(j.breakForce, bound);
                j.breakTorque = Mathf.Max(j.breakTorque, bound * 1.45f);
            }
            bool core = key == "SU47" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "tail_" || key == "elevator_" || key == "wingRoot_" || key == "aileron_" ||
                           key == "flap_" || key == "wing1_F" || key == "wing2_F";
            Put(p, "criticalPart", key == "SU47");
            Put(p, "structuralThreshold", key == "cockpit" ? -90f : core ? -50f : key == "gearbay_" ? -20f : 0f);
            // The root's fragment callback releases the tensioned first-level
            // supports, which then release local branches through their tensors.
            Put(p, "integrityThreshold", core ? -100f : key == "cockpit" ? -115f : control ? -30f : -64f);
            Put(p, "impactDamage", new ImpactDamage { threshold = (control ? 17f : core ? 24f : 21f) * 9.81f, multiplier = 1f / 9.81f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 300 ? small : medium);
            var original = p.GetArmorProperties();
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = original.pierceArmor, blastArmor = original.blastArmor, fireArmor = original.fireArmor,
                pierceTolerance = original.pierceTolerance * (control ? .95f : 1f),
                blastTolerance = original.blastTolerance * (control ? .95f : 1f),
                fireTolerance = original.fireTolerance, overpressureLimit = original.overpressureLimit
            });
        }

        // SetComplexPhysics unparents aero bodies and resets the root mass centre.
        // SetSimplePhysics merges them again. Never write the centre of one part onto
        // a common body when native fuel or station mass changes.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "SU47" || a.partLookup == null) return;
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
                if (kg <= 0) return;
                var cg=moment/kg;
                a.rb.mass=kg;
                a.rb.centerOfMass=cg;
                // ResetInertiaTensor runs before Unity retires the child bodies.
                // Include the mass distribution outside the small central hull.
                var inertia=HubInertia;
                foreach(var part in a.partLookup)
                {
                    if(!part || part.parentUnit!=a || part.IsDetached())continue;
                    var t=part.transform.Find(Centre);
                    if(!t)continue;
                    var r=a.transform.InverseTransformPoint(t.position)-cg;
                    inertia+=part.mass*(Vector3.one*r.sqrMagnitude-Vector3.Scale(r,r));
                }
                a.rb.inertiaTensorRotation=Quaternion.identity;
                a.rb.inertiaTensor=inertia;
            }
            else
            {
                // The small centre-section hull alone is too compliant as a joint hub.
                a.rb.inertiaTensorRotation = Quaternion.identity;
                a.rb.inertiaTensor = HubInertia;
            }
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.aircraftGLimit = G;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1090f;
            param.takeoffSpeed = 90f;
            param.approachSpeed = 101f;
            param.landingSpeed = 92f;
            param.shortLandingSpeed = 87f;
            param.turningRadius = 1570f;
            param.groundTurningRadius = 18f;
            param.cruiseThrottle = .81f;
            param.minimumRadarAlt = 50f;
            param.DefaultFuelLevel = .70f;
            param.maxSpeed = 600f;
            var fbw = a.GetComponentInChildren<ControlsFilter>(true).GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .73f);
            // The native roll loop commands half the rate limit at low dynamic
            // pressure. Preserve KR-67's unit stick gain and damp the trim relay.
            Put(fbw, "maxRollAngularVel", 8f);
            Put(fbw, "takeoffSpeed", 88f);
            Put(fbw, "rollTightness", .25f);
            Put(fbw, "rollTrimRate", .01f);
            Put(fbw, "yawTightness", 1.45f);
            Put(fbw, "alphaLimiter", 25f);
            Put(fbw, "alphaLimiterStrength", .093f);
            Put(fbw, "pFactorFast", 6.55f);
            Put(fbw, "dFactorFast", 1.50f);
            var pilot = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(Read<object>(pilot,"forwardFlightController"), "referenceAirspeed", Corner);
        }

        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var engine = parts["engine_" + side];
            var outlet = parts["nozzle_" + side];
            var jet = engine.GetComponent<Turbojet>();
            var nozzle = outlet.GetComponent<JetNozzle>();
            jet.maxThrust = 95000f;
            Put(jet, "maxSpeed", 600f);
            Put(jet, "spoolRate", 850f);
            Put(jet, "fuelConsumptionMin", .18f);
            Put(jet, "fuelConsumptionMax", 1.53f);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", 55f);
            Put(jet, "criticalParts", new[] { engine, outlet, parts["intake_" + side] });
            Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .80f),
                 new Keyframe(11000, .59f), new Keyframe(15000, .29f), new Keyframe(20000, .02f)));
            var thrust = Read<Transform>(nozzle, "thrustTransform");
            thrust.position = root.TransformPoint(Point(.935f * sign, 21.20f, -.163f));
            thrust.rotation = root.rotation;
            SetupExhaust(root, sign, side, parts, jet, nozzle, thrust);
        }
    }
}
