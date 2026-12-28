// J-36 — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace J36
{
    internal static partial class Flight
    {
        internal const float DryKg = 27000f, FuelKg = 16000f;
        const float PlanArea = 172.62908f, MaxKg = 48000f;
        const float G = 7f, Corner = 186f;
        const float WingIncidence = 1.50f, Reflex = -.65f;
        const float SplitAngle = 26f, SplitDrag = .076f, YawFactor = .65f;
        internal const float DryThrust = 88000f, Reheat = 48000f, ThrustKnee = 540f;
        const float MaxThrust = DryThrust + Reheat;
        const string Centre = "J36_MassFrame";
        static readonly Vector3 HubInertia = new Vector3(42900f, 54400f, 15500f);

        internal static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 14.35f - station);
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
            if (a.gameObject.activeInHierarchy || def.jsonKey != "J36")
                throw new InvalidOperationException("J36 setup requires the private inactive J36 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["J36"];
            float dry = 0, fuel = 0, totalArea = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Read<GameObject[]>(parts["intake_L"], "disintegrationEffects");
            var medium = Read<GameObject[]>(parts["fuselage_F"], "disintegrationEffects");

            void Region(string key, string support, float x, float station, float h, float kg, float tankKg,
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
                    totalArea += area;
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
                    var lift = Frame("J36_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    // All sections carry lift. The trailing panels are reflexed relative
                    // to the center wing and use their own low-speed lift curve.
                    bool control = key == "flap_" || key == "aileron_" || key == "elevator_";
                    float incidence = control ? Reflex : WingIncidence;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(-incidence, Vector3.right);
                    Put(p, "airfoil", control ? 1 : 0);
                    Put(p, "airflowChanneling", 0f);
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(lift.position - com));
                    // 0.35 adds the offset to this marker for an aircraft that flies as one body (AI away from the camera),
                    // so the marker belongs to the mass centre, as on the stock aircraft. Full physics uses only the offset.
                    lift.position = com;
                    if (support != null)
                    {
                        var parent = parts[support.EndsWith("_", StringComparison.Ordinal)
                            ? support + (sign < 0 ? "L" : "R") : support];
                        // Match native parent-detach propagation to the J-36 assembly.
                        // The physical constraint goes straight to the hub. Loss of
                        // the local carrier breaks this link via the native tensor.
                        p.transform.SetParent(parent.transform, true);
                        if (p.Joints.Length == 0) throw new InvalidOperationException("No link on " + name);
                        var link = p.Joints[0];
                        link.connectedPart = main;
                        link.tensor = parent;
                        p.Joints = new[] { link };
                    }
                    if (key == "tail" || key == "tail_L" || key == "tail_R")
                    {
                        var like = parts[key == "tail" ? "engine_L" : key == "tail_L" ? "intake_L" : "nozzle_L"];
                        Put(p, "armorProperties", like.GetArmorProperties());
                    }
                    SetStructure(p, key, area, tankKg, small, medium);
                }
                if (x > 0) { Build(key + "L", -1); Build(key + "R", 1); }
                else Build(key, 0);
            }

            // Owner and immediate carrier, right, aft, up, dry kg, fuel kg,
            // effective lift and parasite drag areas, longitudinal lift station.
            // Paired rows specify one side each. Outer fixed panels and slats
            // use 72% of their projected trapezoids for the swept wing profile.
            // The three centre modules keep the engine, duct and nozzle independent.
            Region("nose",        "cockpit",         0,  2.25f, -0.29f,  820,    0,       0.6f, 0.082f,    2.18f);
            Region("cockpit",     "fuselage_F",      0,  6.15f,  0.13f, 2250,    0,       5.3f, 0.135f,    6.05f);
            Region("fuselage_F",  "J36",             0, 10.45f,  0.14f, 1740, 1650,      7.82f, 0.097f,   10.43f);
            Region("J36",         null,              0, 14.35f,  0.41f, 2960, 2450,      8.45f, 0.092f,   13.22f);
            Region("fuselage_R",  "J36",             0, 16.42f,  0.16f, 1930, 2100,      6.85f, 0.097f,   16.27f);
            Region("tail",        "fuselage_R",      0, 19.54f,  0.35f, 1810,    0,      3.96f, 0.042f,   19.48f);
            Region("tail_L",      "J36",             0, 12.85f,  1.45f,  670,    0,      2.84f,  0.13f,   12.38f);
            Region("tail_R",      "tail",            0, 22.37f,  0.34f,  340,    0,      1.42f, 0.023f,   22.31f);
            Region("intake_",     "wingRoot_",   2.72f,  9.65f,  -0.3f,  585,    0,      3.85f, 0.136f,    9.51f);
            Region("wingRoot_",   "J36",         3.17f, 10.15f,  0.19f, 1030, 1250,       9.4f, 0.065f,     9.2f);
            Region("gearbay_",    "wingRoot_",   3.18f,  15.1f, -0.16f, 1330, 1270,       8.3f, 0.081f,    14.5f);
            Region("engine_",     "fuselage_R",  1.77f, 19.54f,  0.22f, 1690,    0,      4.71f, 0.042f,   19.32f);
            Region("nozzle_",     "engine_",     1.77f, 22.45f,  0.22f,  330,    0,       1.5f, 0.023f,   22.15f);
            Region("elevator_",   "wing1_",      5.25f, 21.71f, 0.066f,  150,    0,    3.2721f, 0.014f,   21.47f);
            Region("wing1_",      "wingRoot_",   5.89f, 16.42f, 0.063f,  900, 1780,  16.47734f, 0.061f,   14.71f);
            Region("wing2_",      "wing1_",       9.1f, 18.18f, 0.048f,  480,  600,   8.39664f, 0.032f,   17.62f);
            Region("wingtip_",    "wing2_",      11.53f,  19.8f, 0.038f,  140,    0,   1.61226f, 0.011f,   19.65f);
            Region("wing1_F",     "wing1_",      5.98f, 12.78f,  0.06f,  150,    0,   1.77466f, 0.015f,   12.75f);
            Region("wing2_F",     "wing2_",      9.13f, 16.27f, 0.048f,  130,    0,   1.23624f, 0.012f,   16.26f);
            Region("flap_",       "wing1_",      6.82f, 21.36f, 0.059f,  140,    0,    2.7963f, 0.013f,   21.16f);
            Region("aileron_",    "wing2_",       9.1f, 20.76f, 0.049f,  185,    0,     4.369f, 0.022f,   20.54f);
            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg || Mathf.Abs(totalArea - PlanArea) > .001f)
                throw new InvalidOperationException($"J-36 mass or area mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{totalArea})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 2.72f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 258f,
                maneuverability = G, maxSpeed = 1944f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            CentreEngine(parts);
            Propulsion(root, 0, "C", parts);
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
            // Each primary goes to the rigid hub. Its anatomical carrier is the
            // failure tensor. Resolve load floors for the section's own forces.
            bool engine = key == "engine_" || key == "nozzle_" || key == "tail" || key == "tail_R";
            bool core = key == "J36" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "aileron_" || key == "flap_" || key == "elevator_"
                        || key == "wing1_F" || key == "wing2_F";
            float inertial = (p.mass + fuel + (key == "fuselage_F" ? 5000f : 0f)) * G * 9.81f;
            float lift = (area + ExtraLift(key)) / PlanArea * MaxKg * G * 9.81f;
            float reaction = key == "gearbay_" ? 540000f : key == "cockpit" ? 250000f : 0f;
            float drag = key == "aileron_" ? 1.225f * 480f * 480f * SplitAngle * SplitDrag : 0f;
            float load = Mathf.Max(inertial, lift) + reaction + (engine ? MaxThrust : 0f) + drag;
            // Native joint creation applies a factor of ten to both ratings.
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                j.solverIterations = 32;
                j.breakForce = Mathf.Max(20000f, load * .75f);
                j.breakTorque = j.breakForce * (reaction > 0f ? 3.2f : engine ? 2.4f : 1.65f);
            }
            Put(p, "criticalPart", key == "J36");
            Put(p, "structuralThreshold", key == "cockpit" ? -95f : core ? -45f : 0f);
            Put(p, "integrityThreshold", key == "cockpit" ? -165f : core ? -100f : control ? -22f : -60f);
            Put(p, "impactDamage", new ImpactDamage { threshold = (control ? 17f : core ? 25f : 21f) * 9.81f, multiplier = 1f / 9.81f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 300 ? small : medium);
            // Match the game's corresponding section. Use primary engine data
            // on the centre modules, never the inherited fin profile.
            var original = p.GetArmorProperties();
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = original.pierceArmor, blastArmor = original.blastArmor, fireArmor = original.fireArmor,
                pierceTolerance = original.pierceTolerance, blastTolerance = original.blastTolerance,
                fireTolerance = original.fireTolerance, overpressureLimit = original.overpressureLimit
            });
        }

        // SetComplexPhysics unparents aero bodies and resets the root mass centre.
        // SetSimplePhysics merges them again. Never write the centre of one part onto
        // a common body when native fuel or station mass changes.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "J36" || a.partLookup == null) return;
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

        // Native AeroJob samples a chart every 2.8125 degrees. Author the two
        // profiles at those nodes in radians using its velocity-angle convention.
        // The elevon profile has no camber bias and a softer stall than
        // the swept main wing. Reverse flow joins the common separated-flow law.
        static Airfoil Polar(bool wing)
        {
            var lift = new Keyframe[129];
            var drag = new Keyframe[129];
            float slope = wing ? 4.85f : 4.6f;
            float peak = wing ? 1.39f : 1.38f;
            for (int i = 0; i < lift.Length; i++)
            {
                float a = (i - 64) * .04908734f;
                float rise = slope * a / peak;
                float attached = peak * rise / Mathf.Pow(1f + Mathf.Pow(Mathf.Abs(rise), 6), 1f / 6f);
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(
                    wing ? .30f : .365f, wing ? .52f : .59f, Mathf.Abs(a)));
                float cd = (wing ? .0058f : .007f) + .066f * attached * attached;
                lift[i] = new Keyframe(a, Mathf.Lerp(attached, .82f * Mathf.Sin(2f * a), blend));
                drag[i] = new Keyframe(a, Mathf.Lerp(cd, .018f + 1.28f * Mathf.Pow(Mathf.Sin(a), 2), blend));
            }
            return new Airfoil { name = wing ? "J36_Wing" : "J36_Control",
                                 liftCoef = new AnimationCurve(lift), dragCoef = new AnimationCurve(drag) };
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(true), Polar(false) };
            param.aircraftGLimit = G;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1540f;
            param.takeoffSpeed = 108f;
            param.approachSpeed = 97f;
            param.landingSpeed = 88f;
            param.shortLandingSpeed = 83f;
            param.turningRadius = 1750f;
            param.groundTurningRadius = 20f;
            param.cruiseThrottle = .81f;
            param.minimumRadarAlt = 50f;
            param.DefaultFuelLevel = .70f;
            param.maxSpeed = 540f;
            var fbw = a.GetComponentInChildren<ControlsFilter>(true).GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .54f);
            // The native roll loop commands half the rate limit at low dynamic
            // pressure. Preserve KR-67's unit stick gain and damp the trim relay.
            Put(fbw, "maxRollAngularVel", 5.8f);
            Put(fbw, "takeoffSpeed", 93f);
            Put(fbw, "rollTightness", .25f);
            Put(fbw, "rollTrimRate", .01f);
            Put(fbw, "yawTightness", 2.35f);
            Put(fbw, "yawWeathervaning", .025f);
            Put(fbw, "alphaLimiter", 21f);
            Put(fbw, "alphaLimiterStrength", .093f);
            Put(fbw, "pFactorFast", 6.55f);
            Put(fbw, "dFactorFast", 1.50f);
            var pilot = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(Read<object>(pilot,"forwardFlightController"), "referenceAirspeed", Corner);
        }

        // Build the third, independently fuelled native propulsion path before
        // Awake. Only clone the local plume anchor with its child haze system.
        // No duplicate AeroPart, joint, renderer set, or extra network identity.
        static void CentreEngine(Dictionary<string, UnitPart> parts)
        {
            var engine = parts["tail"];
            var outlet = parts["tail_R"];
            var source = parts["engine_L"].GetComponent<Turbojet>();
            var old = parts["nozzle_L"].GetComponent<JetNozzle>();
            var jet = engine.gameObject.AddComponent<Turbojet>();
            var nozzle = outlet.gameObject.AddComponent<JetNozzle>();
            void Copy(object from, object to, params string[] keys)
            {
                foreach (var key in keys) Put(to, key, Read<object>(from, key));
            }
            Copy(source, jet, "damageFactor", "throttleRemap", "minDensity",
                 "minRPM", "maxRPM", "startupRate");
            Put(jet, "nozzles", new[] { nozzle });
            EngineSound035.Turbine(jet, source, EngineSound035.Level(source));
            Put(jet, "failureMessage", "CENTER ENGINE FIRE");

            Copy(old, nozzle, "failureEffect", "thrustProportion", "IRMin", "IRMax");
            Put(nozzle, "part", engine);
            Put(nozzle, "turbojet", jet);
            Put(nozzle, "vectorTransforms", Array.Empty<Transform>());
            var anchor = UnityEngine.Object.Instantiate(Read<Transform>(old, "thrustTransform"), outlet.transform, false);
            anchor.name = "thrustTransform_C";
            Put(nozzle, "thrustTransform", anchor);
            var haze = Read<object>(old, "heatHaze");
            var particles = anchor.GetComponentInChildren<ParticleSystem>(true);
            particles.name = "heat_haze_C";
            Put(haze, "system", particles);
            Put(nozzle, "heatHaze", haze);

            var originals = Read<Array>(old, "afterburners");
            if (originals.Length != 1) throw new InvalidOperationException("J-36 expected a single native reheat stage");
            var type = originals.GetType().GetElementType();
            var stages = Array.CreateInstance(type, 1);
            var stage = Activator.CreateInstance(type, true);
            var donor = originals.GetValue(0);
            Copy(donor, stage, "smoothing", "throttleStart", "throttleEnd", "temperature", "IRIntensity");
            Put(stage, "thrustDirection", anchor);
            EngineSound035.Reheat(stage, donor, outlet.gameObject);
            Put(stage, "flameRenderer", anchor.GetComponent<Renderer>());
            // This material reference is replaced by the centre liner in SetupExhaust.
            Put(stage, "nozzleGlowRenderer", Read<Renderer>(donor, "nozzleGlowRenderer"));
            stages.SetValue(stage, 0);
            Put(nozzle, "afterburners", stages);
        }

        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var engine = parts[sign == 0 ? "tail" : "engine_" + side];
            var outlet = parts[sign == 0 ? "tail_R" : "nozzle_" + side];
            var jet = engine.GetComponent<Turbojet>();
            var nozzle = outlet.GetComponent<JetNozzle>();
            jet.maxThrust = DryThrust;
            Put(jet, "maxSpeed", ThrustKnee);
            Put(jet, "spoolRate", 755f);
            Put(jet, "fuelConsumptionMin", .18f);
            Put(jet, "fuelConsumptionMax", 1.32f);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", 55f);
            Put(jet, "criticalParts", new[] { engine, outlet, parts[sign == 0 ? "tail_L" : "intake_" + side] });
            Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .80f),
                 new Keyframe(11000, .59f), new Keyframe(15000, .29f), new Keyframe(20000, .02f)));
            var thrust = Read<Transform>(nozzle, "thrustTransform");
            thrust.position = root.TransformPoint(sign == 0 ? Point(0, 23.42f, .34f) : Point(1.77f * sign, 23.62f, .22f));
            thrust.rotation = root.rotation;
            SetupExhaust(root, sign, side, parts, jet, nozzle, thrust);
        }
    }
}
