// FB-62 — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FB62
{
    internal static partial class Flight
    {
        internal const float DryKg = 21000f;
        internal const float FuelKg = 12000f;
        const float G = 8.0f;
        const float Corner = 184f;
        const string Centre = "FB62_MassFrame";
        static readonly Vector3 HubInertia = new Vector3(32300f, 38700f, 9400f);

        internal static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 13.55f - station);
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
            if (a.gameObject.activeInHierarchy || def.jsonKey != "FB62")
                throw new InvalidOperationException("Caracal setup requires the private inactive FB62 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["FB62"];
            // The original tailplanes occupied the aft chain. Use their native control
            // bodies at the shoulders and split ONE vertical stabilizer at its fillet.
            // Awake snapshots direct transform parents for detach, repair and re-merge.
            // Change both this tree and the actual force paths before that snapshot.
            void Reattach(string name, string carrier)
            {
                var child = (AeroPart)parts[name];
                var parent = parts[carrier];
                child.transform.SetParent(parent.transform, true);
                var primary = child.Joints[0];
                primary.connectedPart = main;
                primary.tensor = parent;
                child.Joints = new[] { primary };
            }
            Reattach("elevator_L", "wing1_L");
            Reattach("elevator_R", "wing1_R");
            Reattach("tail_L", "tail");
            Reattach("tail_R", "tail_L");
            float dry = 0, fuel = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Read<GameObject[]>(parts["wingtip_L"], "disintegrationEffects");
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
                    var lift = Frame("FB62_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    bool wing = key.StartsWith("wing", StringComparison.Ordinal) || key == "gearbay_"
                             || key == "flap_" || key == "aileron_" || key == "elevator_";
                    bool fin = key == "tail_L" || key == "tail_R";
                    float bank = fin ? 90f : wing ? 1.45f * sign : 0f;
                    float incidence = wing ? 1.20f : 0f;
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

            // Singletons (x = 0) include the fin foot and blade. All other rows
            // expand to mirrored sections. Areas are game lift parameters.
            // Region               x  station       h   dry   tank   area   drag     lift
            Region("nose",            0,   2.45f,  -0.36f,   790,     0,   0.2f,  0.11f,   2.45f);
            Region("cockpit",         0,    6.1f,   0.12f,  1855,     0,      2,  0.18f,    5.9f);
            Region("fuselage_F",      0,  10.64f,   0.12f,  1520,  1750,   5.7f, 0.138f,  10.56f);
            Region("FB62",            0,  13.55f,   0.08f,  2240,  1550,   5.5f, 0.145f,  13.35f);
            Region("fuselage_R",      0,  16.38f,   0.18f,  1680,  1600,   2.3f, 0.125f,   15.9f);
            Region("tail",            0,  19.42f,   0.34f,   410,     0,   0.5f, 0.055f,      19);
            Region("tail_L",          0,  20.15f,  1.365f,   380,     0,  3.75f, 0.038f,  19.67f);
            Region("tail_R",          0,  20.82f,   2.58f,   315,     0,   7.1f,  0.04f,  20.82f);
            Region("intake_",     2.62f,   9.82f,  -0.15f,   645,     0,   2.5f, 0.178f,    9.6f);
            Region("wingRoot_",   2.65f,  10.67f,   0.24f,   860,   960,  8.26f, 0.063f,   8.48f);
            Region("gearbay_",    2.55f,  14.74f,  -0.09f,  1080,  1230,  5.55f, 0.112f,   14.4f);
            Region("engine_",     1.01f,  18.91f,   0.29f,  1480,     0,   0.7f,  0.06f,   18.7f);
            Region("nozzle_",     1.01f,  21.31f,   0.29f,   270,     0,  0.25f,  0.05f,  21.31f);
            Region("elevator_",   4.33f,  19.02f, -0.082f,   100,     0,  2.72f, 0.012f,  18.58f);
            Region("wing1_",      4.94f,  15.62f, -0.065f,   625,   930,  12.8f, 0.052f,   15.8f);
            Region("wing2_",      7.72f,   17.5f,  0.004f,   340,   430,  6.95f, 0.022f,  17.32f);
            Region("wingtip_",       10,  18.92f,  0.064f,   115,     0,   1.4f, 0.011f,  18.86f);
            Region("wing1_F",     4.94f,  12.22f, -0.065f,   115,     0,  1.75f, 0.015f,  12.23f);
            Region("wing2_F",     7.74f,  15.27f,  0.004f,    80,     0,  1.04f, 0.012f,  15.27f);
            Region("flap_",       5.74f,  19.12f, -0.048f,    85,     0,  2.48f, 0.012f,  18.85f);
            Region("aileron_",    7.82f,  19.38f,  0.006f,   110,     0,   2.9f, 0.014f,  19.06f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg)
                throw new InvalidOperationException($"Caracal mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 2.72f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = 42000f, stallSpeed = 279f,
                maneuverability = G, maxSpeed = 1872f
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
            // Re-use the native failure sounds, with individual link load floors.
            // A native fixed joint gets ten times the serialized rating. Size its lower bound
            // for fuel and suspended load while keeping the donor's stronger redundant links.
            float trimLoad = key == "gearbay_" || key == "wing1_" ? 1800f : key == "wing2_" ? 800f : 0f;
            float bound = Mathf.Max(33000f, 51f * (p.mass + fuel + trimLoad) + 9200f * area);
            if (key == "elevator_" || key == "tail_R")
                bound = Mathf.Max(125000f, bound);
            if (key == "tail_L") bound = Mathf.Max(150000f, bound);
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                j.solverIterations = 32;
                j.breakForce = Mathf.Max(j.breakForce * 1.15f, bound);
                j.breakTorque = Mathf.Max(j.breakTorque * 1.15f, bound * 1.45f);
            }
            bool core = key == "FB62" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "tail_R" || key == "elevator_" || key == "aileron_" || key == "flap_" || key.EndsWith("_F", StringComparison.Ordinal) && !core;
            bool engine = key == "engine_" || key == "intake_";
            Put(p, "criticalPart", key == "FB62");
            Put(p, "structuralThreshold", core || key == "cockpit" ? -42f : control ? 6f : engine ? -15f : -4f);
            // The root has no parent; never run the parent-dependent fragment path on it.
            Put(p, "integrityThreshold", key == "FB62" ? -1000000f : core ? -115f : control ? -25f : -62f);
            Put(p, "impactDamage", new ImpactDamage { threshold = (control ? 17f : core ? 24f : 21f) * 9.81f, multiplier = 1f / 9.81f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 300 ? small : medium);
            var original = p.GetArmorProperties();
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = original.pierceArmor, blastArmor = original.blastArmor, fireArmor = original.fireArmor,
                pierceTolerance = original.pierceTolerance * (core ? 1.15f : control ? .90f : 1f),
                blastTolerance = original.blastTolerance * (core ? 1.12f : control ? .88f : 1f),
                fireTolerance = original.fireTolerance, overpressureLimit = original.overpressureLimit
            });
        }

        // SetComplexPhysics unparents aero bodies and resets the root mass centre.
        // SetSimplePhysics merges them again. Never write the centre of one part onto
        // a common body when native fuel or station mass changes.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "FB62" || a.partLookup == null) return;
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
            param.takeoffDistance = 1250f;
            param.takeoffSpeed = 95f;
            param.approachSpeed = 103f;
            param.landingSpeed = 96f;
            param.shortLandingSpeed = 91f;
            param.turningRadius = 1750f;
            param.groundTurningRadius = 18f;
            param.cruiseThrottle = .81f;
            param.minimumRadarAlt = 50f;
            param.DefaultFuelLevel = .70f;
            param.maxSpeed = 520f;
            var fbw = a.GetComponentInChildren<ControlsFilter>(true).GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .65f);
            // The native roll loop commands half the rate limit at low dynamic
            // pressure. Preserve KR-67's unit stick gain and damp the trim relay.
            Put(fbw, "maxRollAngularVel", 8f);
            Put(fbw, "takeoffSpeed", 88f);
            Put(fbw, "rollTightness", .25f);
            Put(fbw, "rollTrimRate", .01f);
            Put(fbw, "yawTightness", 1.45f);
            Put(fbw, "alphaLimiter", 23f);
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
            jet.maxThrust = 96000f;
            Put(jet, "maxSpeed", 525f);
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
            thrust.position = root.TransformPoint(Point(1.01f * sign, 22.51f, .29f));
            thrust.rotation = root.rotation;
            SetupExhaust(root, sign, side, parts, jet, nozzle, thrust);
        }
    }
}
