// FS-72 — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace FS72
{
    internal static partial class Flight
    {
        internal const float DryKg = 18652f;
        internal const float FuelKg = 10160f;
        const float G = 9.15f;
        const float Corner = 174f;
        const string Centre = "FS72_MassFrame";
        static readonly Vector3 HubInertia = new Vector3(28000f, 32500f, 8200f);

        static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 12.30f - station);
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
            if (a.gameObject.activeInHierarchy || def.jsonKey != "FS72")
                throw new InvalidOperationException("Gyrfalcon setup requires the private inactive FS72 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["FS72"];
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
                    var lift = Frame("FS72_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    bool wing = key.StartsWith("wing", StringComparison.Ordinal) || key == "gearbay_";
                    float bank = key == "tail_" ? 90f
                               : key == "elevator_" ? 0f
                               : wing || key == "flap_" || key == "aileron_" ? 0f : 0f;
                    float incidence = wing || key == "flap_" || key == "aileron_" ? 1.02f : 0f;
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
            Region("nose", 0, 2.43f, -0.13f, 770, 0, 0.32f, 0.072f, 2.46f);
            Region("cockpit", 0, 6.25f, -0.04f, 2050, 0, 5.4f, 0.14f, 5.9f);
            Region("fuselage_F", 0, 10.1f, -0.025f, 1450, 2100, 8.5f, 0.129f, 9.35f);
            Region("FS72", 0, 12.3f, 0.0f, 1920, 1220, 6.28f, 0.102f, 12.15f);
            Region("fuselage_R", 0, 15.16f, 0.03f, 1090, 740, 2.7f, 0.101f, 14.74f);
            Region("tail", 0, 17.73f, 0.0f, 280, 0, 0.46f, 0.036f, 17.34f);
            Region("intake_", 1.73f, 9.66f, -0.1f, 620, 0, 4.26f, 0.138f, 8.89f);
            Region("wingRoot_", 2.34f, 10.48f, 0.08f, 590, 850, 5.67f, 0.045f, 9.9f);
            Region("gearbay_", 1.99f, 13.22f, -0.1f, 970, 1060, 4.96f, 0.101f, 12.46f);
            Region("engine_", 1.23f, 17.09f, 0.07f, 1240, 0, 1.02f, 0.071f, 16.41f);
            Region("nozzle_", 1.2f, 19.51f, 0.1f, 296, 0, 0.41f, 0.043f, 19.2f);
            Region("tail_", 7.25f, 16.32f, 0.04f, 132, 0, 5.45f, 0.024f, 17.92f);
            Region("elevator_", 3.34f, 18.83f, 0.04f, 186, 0, 5.95f, 0.026f, 18.61f);
            Region("wing1_", 3.37f, 14.11f, 0.04f, 655, 795, 8.73f, 0.032f, 12.89f);
            Region("wing2_", 5.58f, 15.29f, 0.04f, 390, 345, 6.63f, 0.021f, 14.23f);
            Region("wingtip_", 8.69f, 16.25f, 0.04f, 98, 0, 1.12f, 0.009f, 15.81f);
            Region("wing1_F", 3.46f, 10.61f, 0.04f, 88, 0, 1.25f, 0.011f, 10.41f);
            Region("wing2_F", 6.2f, 13.43f, 0.04f, 95, 0, 1.94f, 0.009f, 13.37f);
            Region("flap_", 5.14f, 17.76f, 0.04f, 108, 0, 1.8f, 0.014f, 17.63f);
            Region("aileron_", 7.38f, 16.99f, 0.04f, 78, 0, 1.46f, 0.013f, 16.95f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg)
                throw new InvalidOperationException($"Gyrfalcon mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 2.60f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = 38900f, stallSpeed = 248f,
                maneuverability = G, maxSpeed = 2142f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                WingConnections.Configure(parts, side);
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
            bool core = key == "FS72" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "elevator_" || key == "aileron_" || key == "flap_" || key.EndsWith("_F", StringComparison.Ordinal) && !core;
            bool engine = key == "engine_" || key == "intake_";
            Put(p, "criticalPart", key == "FS72");
            Put(p, "structuralThreshold", core || key == "cockpit" ? -42f : control ? 6f : engine ? -15f : -4f);
            // The root has no parent; never run the parent-dependent fragment path on it.
            Put(p, "integrityThreshold", key == "FS72" ? -1000000f : core ? -115f : control ? -25f : -62f);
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
            if (!a || !a.definition || a.definition.jsonKey != "FS72" || a.partLookup == null) return;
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
            param.takeoffDistance = 1100f;
            param.takeoffSpeed = 88f;
            param.approachSpeed = 90f;
            param.landingSpeed = 87f;
            param.shortLandingSpeed = 84f;
            param.turningRadius = 1480f;
            param.groundTurningRadius = 16f;
            param.cruiseThrottle = .81f;
            param.minimumRadarAlt = 50f;
            param.DefaultFuelLevel = .70f;
            param.maxSpeed = 595f;
            var fbw = a.GetComponentInChildren<ControlsFilter>(true).GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .75f);
            // The native roll loop commands half the rate limit at low dynamic
            // pressure. Preserve KR-67's unit stick gain and damp the trim relay.
            Put(fbw, "maxRollAngularVel", 8f);
            Put(fbw, "takeoffSpeed", 82f);
            Put(fbw, "rollTightness", .25f);
            Put(fbw, "rollTrimRate", .01f);
            Put(fbw, "yawTightness", 1.45f);
            Put(fbw, "alphaLimiter", 26f);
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
            jet.maxThrust = 100000f;
            Put(jet, "maxSpeed", 605f);
            Put(jet, "spoolRate", 936f);
            Put(jet, "fuelConsumptionMin", .18f);
            Put(jet, "fuelConsumptionMax", 1.50f);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", 55f);
            Put(jet, "criticalParts", new[] { engine, outlet, parts["intake_" + side] });
            Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .80f),
                 new Keyframe(11000, .59f), new Keyframe(15000, .29f), new Keyframe(20000, .02f)));
            var thrust = Read<Transform>(nozzle, "thrustTransform");
            thrust.position = root.TransformPoint(Point(1.20f * sign, 20.77f, .10f));
            thrust.rotation = root.rotation;
            // Preserve the native thrust, haze and audio hierarchy. The game
            // animates its own elliptical effect even when its draw is hidden.
            var native = Frame("FS72_NativePlume_" + side, outlet.transform);
            native.SetPositionAndRotation(thrust.position, thrust.rotation);
            thrust.SetParent(native, true);
            native.localScale = new Vector3(1f, .47f, 1f);
            var haze=Read<object>(nozzle,"heatHaze");
            foreach(var field in new[]{"sizeMin","sizeMax","opacityMin","opacityMax"})
                Put(haze,field,Read<float>(haze,field)*(field.StartsWith("size")?.78f:.52f));
            Put(nozzle,"heatHaze",haze);
            var burners = Read<Array>(nozzle, "afterburners");
            foreach (var burner in burners)
            {
                Put(burner, "thrust", 57000f / burners.Length);
                Put(burner, "fuelConsumption", 3.95f / burners.Length);
                var glow = Read<Renderer>(burner, "nozzleGlowRenderer");
                glow.forceRenderingOff = true;
                Read<Renderer>(burner, "flameRenderer").forceRenderingOff = true;
            }
            Transform Axis(string label, UnitPart owner, Vector3 position)
            {
                var node = Frame("FS72_" + label + "_" + side, owner.transform);
                node.SetPositionAndRotation(root.TransformPoint(position), root.rotation);
                return node;
            }
            var intake = parts["intake_" + side];
            var fx = outlet.gameObject.AddComponent<EngineVisuals>();
            fx.intake = intake; fx.engine = engine; fx.outlet = outlet;
            fx.jet = jet; fx.nozzle = nozzle;
            fx.fan = Axis("Fan", intake, Point(1.82f * sign, 10.50f, .01f));
            fx.turbine = Axis("Turbine", outlet, Point(1.20f * sign, 18.96f, .10f));
            fx.iris = Axis("Iris", outlet, Point(1.20f * sign, 20.80f, .10f));
            fx.Install(side, sign);
        }
    }
}
