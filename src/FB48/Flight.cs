// FB-48 — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FB48
{
    internal static partial class Flight
    {
        internal const float DryKg = 20100f;
        internal const float FuelKg = 11400f;
        const float G = 8.25f;
        const float Corner = 182f;
        const string Centre = "FB48_MassFrame";
        static readonly Vector3 HubInertia = new Vector3(28000f, 32500f, 8200f);

        static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 12.55f - station);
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
            if (a.gameObject.activeInHierarchy || def.jsonKey != "FB48")
                throw new InvalidOperationException("Skua setup requires the private inactive FB48 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["FB48"];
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
                    var lift = Frame("FB48_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    bool wing = key.StartsWith("wing", StringComparison.Ordinal) || key == "gearbay_";
                    float bank = key == "tail_" ? (sign == 1 ? 67.8f : 112.2f)
                               : key == "elevator_" ? -2.29f * sign
                               : wing || key == "flap_" || key == "aileron_" ? -3.92f * sign : 0f;
                    float incidence = wing || key == "flap_" || key == "aileron_" ? 1.45f : 0f;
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

            // Region         x     station  h      dry    tank   area    drag    lift station
            Region("nose",      0,   2.52f, -.16f,  840,    0,   .20f, .105f,  2.50f);
            Region("cockpit",   0,   6.23f,  .08f, 2100,    0,  3.80f, .169f,  5.90f);
            Region("fuselage_F",0,  10.49f,  .03f, 1420, 1800,  6.50f, .143f,  9.84f);
            Region("FB48",      0,  12.57f,  .04f, 2160, 1360,  6.00f, .127f, 12.30f);
            Region("fuselage_R",0,  15.24f,  .05f, 1410, 1300,  2.20f, .130f, 14.51f);
            Region("tail",      0,  18.02f,  .09f,  350,    0,   .65f, .066f, 17.65f);
            Region("intake_", 1.9f, 10.48f, -.34f,  690,    0,  3.50f, .184f,  9.86f);
            Region("wingRoot_",1.8f, 9.86f,  .44f,  660, 1010,  7.75f, .036f,  8.80f);
            Region("gearbay_",2.15f,13.48f, -.18f, 1040, 1270,  5.30f, .124f, 12.40f);
            Region("engine_", .86f, 17.18f,  .06f, 1320,    0,   .55f, .067f, 16.50f);
            Region("nozzle_", .86f, 19.62f,  .06f,  260,    0,   .25f, .050f, 19.62f);
            Region("tail_",  2.43f, 19.02f, 1.25f,  335,    0,  5.35f, .042f, 18.80f);
            Region("elevator_",3.2f,19.43f, -.14f,  245,    0,  6.70f, .033f, 19.00f);
            Region("wing1_", 4.59f, 14.02f, .042f,  550,  840,  7.10f, .029f, 13.28f);
            Region("wing2_", 6.76f, 15.21f,-.103f,  320,  350,  4.20f, .018f, 14.48f);
            Region("wingtip_",8.32f,15.97f, -.19f,  120,    0,  1.37f, .011f, 15.50f);
            Region("wing1_F",4.59f, 12.48f, .046f,   89,    0,  1.55f, .011f, 12.25f);
            Region("wing2_F",6.84f, 14.01f,-.112f,   76,    0,  1.00f, .008f, 13.85f);
            Region("flap_",  4.56f, 15.95f, .035f,  120,    0,  2.10f, .012f, 15.53f);
            Region("aileron_",7.03f,16.49f, -.11f,   85,    0,  1.80f, .011f, 16.02f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg)
                throw new InvalidOperationException($"Skua mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 2.72f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = 47500f, stallSpeed = 285f,
                maneuverability = G, maxSpeed = 1890f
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
            PlaceTipTrails(a, parts);
        }

        static void SetStructure(AeroPart p, string key, float area, float fuel, GameObject[] small, GameObject[] medium)
        {
            // Preserve the donor's network ordering, load paths and individual failure sounds.
            // A native fixed joint gets ten times the serialized rating. Size its lower bound
            // for fuel and suspended load while keeping the donor's stronger redundant links.
            float trimLoad = key == "gearbay_" || key == "wing1_" ? 1800f : key == "wing2_" ? 800f : 0f;
            float bound = Mathf.Max(30000f, 48f * (p.mass + fuel + trimLoad) + 8500f * area);
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                j.solverIterations = 32;
                j.breakForce = Mathf.Max(j.breakForce * 1.18f, bound);
                j.breakTorque = Mathf.Max(j.breakTorque * 1.18f, bound * 1.45f);
            }
            bool core = key == "FB48" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "elevator_" || key == "aileron_" || key == "flap_" || key.EndsWith("_F", StringComparison.Ordinal) && !core;
            bool engine = key == "engine_" || key == "intake_";
            Put(p, "criticalPart", key == "FB48");
            Put(p, "structuralThreshold", core || key == "cockpit" ? -42f : control ? 6f : engine ? -15f : -4f);
            // The root has no parent; never run the parent-dependent fragment path on it.
            Put(p, "integrityThreshold", key == "FB48" ? -1000000f : core ? -115f : control ? -25f : -62f);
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
            if (!a || !a.definition || a.definition.jsonKey != "FB48" || a.partLookup == null) return;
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
                if (kg > 0) a.rb.centerOfMass = moment / kg;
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
            param.takeoffSpeed = 94f;
            param.approachSpeed = 96f;
            param.landingSpeed = 93f;
            param.shortLandingSpeed = 90f;
            param.turningRadius = 1700f;
            param.groundTurningRadius = 16f;
            param.cruiseThrottle = .81f;
            param.minimumRadarAlt = 50f;
            param.DefaultFuelLevel = .70f;
            param.maxSpeed = 525f;
            var fbw = a.GetComponentInChildren<ControlsFilter>(true).GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .68f);
            // The native roll loop commands half the rate limit at low dynamic
            // pressure. Preserve KR-67's unit stick gain and damp the trim relay.
            Put(fbw, "maxRollAngularVel", 8f);
            Put(fbw, "takeoffSpeed", 87f);
            Put(fbw, "rollTightness", .25f);
            Put(fbw, "rollTrimRate", .01f);
            Put(fbw, "yawTightness", 1.45f);
            Put(fbw, "alphaLimiter", 23f);
            Put(fbw, "alphaLimiterStrength", .093f);
            Put(fbw, "pFactorFast", 6.2f);
            Put(fbw, "dFactorFast", 1.45f);
            var pilot = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(Read<object>(pilot,"forwardFlightController"), "referenceAirspeed", Corner);
        }

        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var engine = parts["engine_" + side];
            var outlet = parts["nozzle_" + side];
            var jet = engine.GetComponent<Turbojet>();
            var nozzle = outlet.GetComponent<JetNozzle>();
            jet.maxThrust = 94000f;
            Put(jet, "maxSpeed", 530f);
            Put(jet, "spoolRate", 850f);
            Put(jet, "fuelConsumptionMin", .18f);
            Put(jet, "fuelConsumptionMax", 1.50f);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", 55f);
            Put(jet, "criticalParts", new[] { engine, outlet, parts["intake_" + side] });
            Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .80f),
                 new Keyframe(11000, .59f), new Keyframe(15000, .29f), new Keyframe(20000, .02f)));
            var thrust = Read<Transform>(nozzle, "thrustTransform");
            thrust.position = root.TransformPoint(Point(.86f * sign, 21.77f, .06f));
            thrust.rotation = root.rotation;
            // Preserve the native thrust, haze and audio hierarchy. The game
            // animates its own elliptical effect even when its draw is hidden.
            var native = Frame("FB48_NativePlume_" + side, outlet.transform);
            native.SetPositionAndRotation(thrust.position, thrust.rotation);
            thrust.SetParent(native, true);
            native.localScale = new Vector3(.74f, 1.44f, 1f);
            var haze=Read<object>(nozzle,"heatHaze");
            foreach(var field in new[]{"sizeMin","sizeMax","opacityMin","opacityMax"})
                Put(haze,field,Read<float>(haze,field)*(field.StartsWith("size")?.78f:.52f));
            Put(nozzle,"heatHaze",haze);
            var burners = Read<Array>(nozzle, "afterburners");
            foreach (var burner in burners)
            {
                Put(burner, "thrust", 51000f / burners.Length);
                Put(burner, "fuelConsumption", 3.95f / burners.Length);
                var glow = Read<Renderer>(burner, "nozzleGlowRenderer");
                glow.forceRenderingOff = true;
                Read<Renderer>(burner, "flameRenderer").forceRenderingOff = true;
            }
            Transform Axis(string label, UnitPart owner, Vector3 position)
            {
                var node = Frame("FB48_" + label + "_" + side, owner.transform);
                node.SetPositionAndRotation(root.TransformPoint(position), root.rotation);
                return node;
            }
            var intake = parts["intake_" + side];
            var fx = outlet.gameObject.AddComponent<EngineVisuals>();
            fx.intake = intake; fx.engine = engine; fx.outlet = outlet;
            fx.jet = jet; fx.nozzle = nozzle;
            fx.fan = Axis("Fan", intake, Point(1.951f * sign, 10.97f, -.178f));
            fx.turbine = Axis("Turbine", outlet, Point(.86f * sign, 18.866f, .06f));
            fx.iris = Axis("Iris", outlet, Point(.86f * sign, 21.8f, .06f));
            fx.Install(side, sign);
        }
    }
}
