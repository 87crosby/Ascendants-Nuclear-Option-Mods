// B-21 — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace B21
{
    internal static partial class Flight
    {
        internal const float DryKg = 66900f;
        internal const float FuelKg = 48200f;
        const float G = 3f;
        const float PlanArea = 408.09764865f, MaxKg = 131100f;
        const float SplitAngle = 24f, SplitDrag = 0.142f, YawFactor = .8f;
        const float Corner = 140f;
        const string Centre = "B21_MassFrame";
        static readonly Vector3 HubInertia = new Vector3(145000f, 230000f, 170000f);

        static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 12f - station);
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
            if (a.gameObject.activeInHierarchy || def.jsonKey != "B21")
                throw new InvalidOperationException("B-21 setup requires the private inactive B21 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["B21"];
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
                    var lift = Frame("B21_Lift", p.transform);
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
                        // Match native parent-detach propagation to the B-21 assembly.
                        // The physical constraint goes straight to the hub. Loss of
                        // the local carrier breaks this link via the native tensor.
                        p.transform.SetParent(parent.transform, true);
                        if (p.Joints.Length == 0) throw new InvalidOperationException("No link on " + name);
                        var link = p.Joints[0];
                        link.connectedPart = main;
                        link.tensor = parent;
                        p.Joints = new[] { link };
                    }
                    SetStructure(p, key, area, tankKg, small, medium);
                }
                if (x > 0) { Build(key + "L", -1); Build(key + "R", 1); }
                else Build(key, 0);
            }

            // Owner, local carrier, x, station, height, dry kg, fuel kg, m2, drag, lift station.
            // All positions in the aircraft frame. Paired owner rows are per side.
            // Areas use the plan-view hinge and leading spar cuts. Each engine group
            // owns 13 m² and each well owns 6.4464 m² of its side of the center wing.
            Region("nose", "cockpit", 0f, 0.9f, 0.02f, 900f, 0f, 2.0632f, 0.085f, 0.75f);
            Region("cockpit", "fuselage_F", 0f, 4.85f, 0f, 6400f, 0f, 41.5868f, 0.2f, 4.02f);
            Region("fuselage_F", "B21", 0f, 9.53f, 0.05f, 4700f, 10400f, 11.4f, 0.095f, 9.25f);
            Region("B21", null, 0f, 11.13f, 0.08f, 7500f, 6500f, 24f, 0.16f, 11.1f);
            Region("fuselage_R", "B21", 0f, 15.04f, 0.02f, 2950f, 1100f, 15f, 0.12f, 15f);
            Region("tail", "fuselage_R", 0f, 18.75f, 0f, 1150f, 0f, 23.7f, 0.075f, 18.03f);
            Region("intake_", "engine_", 4.2f, 7.33f, .60f, 1210f, 0f, 5f, 0.11f, 7.4f);
            Region("wingRoot_", "B21", 5.35f, 9.75f, 0.02f, 6410f, 8850f, 44.08082888f, 0.133f, 7.27f);
            Region("gearbay_", "wingRoot_", 6.45f, 11.4f, -0.13f, 2800f, 1400f, 6.4464f, 0.1f, 11.41f);
            Region("engine_", "B21", 4.2f, 11.32f, .47f, 4080f, 0f, 6f, 0.088f, 11.1f);
            Region("nozzle_", "engine_", 4.2f, 15.9f, .235f, 875f, 0f, 2f, 0.055f, 15.86f);
            Region("tail_", "wingRoot_", 5.75f, 16.635f, 0f, 365f, 0f, 2.09f, 0.019f, 16.59f);
            Region("elevator_", "tail_", 5.75f, 17.35f, 0f, 420f, 0f, 6.325f, 0.035f, 17.32f);
            Region("wing1_", "wingRoot_", 9.38f, 10.38f, 0f, 1290f, 1800f, 9.73776718f, 0.055f, 10.18f);
            Region("wing2_", "wing1_", 14.11f, 13.83f, 0f, 2490f, 3050f, 29.75775f, 0.074f, 12.97f);
            Region("wingtip_", "wing2_", 19.33f, 17.88f, 0f, 490f, 0f, 13.344075f, 0.025f, 17.33f);
            Region("wing1_F", "wing1_", 9.43f, 8.55f, 0f, 200f, 0f, 2.27100327f, 0.022f, 8.26f);
            Region("wing2_F", "wing2_", 14.08f, 12.23f, 0f, 370f, 0f, 7.311f, 0.039f, 12.04f);
            Region("flap_", "wing1_", 9.45f, 14.76f, 0f, 180f, 0f, 2.185f, 0.022f, 14.59f);
            Region("aileron_", "wing2_", 14.15f, 17.23f, 0f, 470f, 0f, 8.625f, 0.035f, 17.2f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg || Mathf.Abs(totalArea - PlanArea) > .001f)
                throw new InvalidOperationException($"B-21 mass or area mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{totalArea})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 3.10f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 217f,
                maneuverability = G, maxSpeed = 936f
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
            // Every primary goes directly to the center box. Size each joint
            // for its own mass or lift share plus local gear and engine loads.
            // Full split at 270 m/s adds ~304 kN of drag to each outer elevon.
            bool engine = key == "engine_" || key == "nozzle_";
            bool core = key == "B21" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "aileron_" || key == "flap_" || key == "elevator_"
                        || key == "wing1_F" || key == "wing2_F";
            float inertial = (p.mass + fuel) * G * 9.81f;
            float lift = (area + ExtraLift(key)) / PlanArea * MaxKg * G * 9.81f;
            float reaction = key == "gearbay_" ? 1850000f : key == "cockpit" ? 840000f : 0f;
            float drag = key == "aileron_" ? 1.225f * 270f * 270f * SplitAngle * SplitDrag : 0f;
            float load = Mathf.Max(inertial, lift) + reaction + (engine ? MaxThrust : 0f) + drag;
            // Native joint creation applies a factor of ten to both ratings.
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                j.solverIterations = 32;
                j.breakForce = Mathf.Max(20000f, load * .75f);
                j.breakTorque = j.breakForce * (reaction > 0f ? 3.2f : engine ? 2.4f : 1.65f);
            }
            Put(p, "criticalPart", key == "B21");
            Put(p, "structuralThreshold", key == "cockpit" ? -95f : core ? -45f : 0f);
            Put(p, "integrityThreshold", key == "cockpit" ? -165f : core ? -100f : control ? -22f : -60f);
            Put(p, "impactDamage", new ImpactDamage { threshold = (control ? 17f : core ? 35f : 24f) * 9.81f, multiplier = 1f / 9.81f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 300 ? small : medium);
            // AB-4 bomber bands instead of the fighter's durable center body.
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = 20f, pierceTolerance = 5f,
                blastArmor = engine ? 20f : control ? 30f : 60f,
                blastTolerance = engine ? 8f : control ? 3f : 6f,
                fireArmor = 0f, fireTolerance = 1f, overpressureLimit = 5f
            });
        }

        // SetComplexPhysics unparents aero bodies and resets the root mass centre.
        // SetSimplePhysics merges them again. Never write the centre of one part onto
        // a common body when native fuel or station mass changes.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "B21" || a.partLookup == null) return;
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

        internal const float WingIncidence = 1.75f, Reflex = -.80f;
        const float MaxThrust = 204000f, ThrustKnee = 247f;

        // Native AeroJob samples a chart every 2.8125 degrees. Author the two
        // profiles at those nodes in radians using its velocity-angle convention.
        // The elevon profile has no camber bias and a softer stall than
        // the swept main wing. Reverse flow joins the common separated-flow law.
        static Airfoil Polar(bool wing)
        {
            var lift = new Keyframe[129];
            var drag = new Keyframe[129];
            float slope = wing ? 5.30f : 4.6f;
            float peak = wing ? 1.34f : 1.38f;
            for (int i = 0; i < lift.Length; i++)
            {
                float a = (i - 64) * .04908734f;
                float rise = slope * a / peak;
                float attached = peak * rise / Mathf.Pow(1f + Mathf.Pow(Mathf.Abs(rise), 6), 1f / 6f);
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(
                    wing ? .245f : .365f, wing ? .43f : .59f, Mathf.Abs(a)));
                float cd = (wing ? .0145f : .015f) + .076f * attached * attached;
                lift[i] = new Keyframe(a, Mathf.Lerp(attached, .82f * Mathf.Sin(2f * a), blend));
                drag[i] = new Keyframe(a, Mathf.Lerp(cd, .018f + 1.28f * Mathf.Pow(Mathf.Sin(a), 2), blend));
            }
            return new Airfoil { name = wing ? "B21_Wing" : "B21_Control",
                                 liftCoef = new AnimationCurve(lift), dragCoef = new AnimationCurve(drag) };
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(true), Polar(false) };
            param.aircraftGLimit = G;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1780f;
            param.takeoffSpeed = 84f;
            param.approachSpeed = 80f;
            param.landingSpeed = 74f;
            param.shortLandingSpeed = 71f;
            param.turningRadius = 2200f;
            param.groundTurningRadius = 23f;
            param.cruiseThrottle = .66f;
            param.minimumRadarAlt = 265f;
            param.DefaultFuelLevel = .70f;
            param.maxSpeed = 260f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .31f);
            Put(fbw, "maxRollAngularVel", 2.45f);
            Put(fbw, "takeoffSpeed", 76f);
            Put(fbw, "rollTightness", .81f);
            Put(fbw, "rollTrimRate", .014f);
            Put(fbw, "yawTightness", 3.35f);
            Put(fbw, "yawWeathervaning", .027f);
            Put(fbw, "alphaLimiter", 13.5f);
            Put(fbw, "alphaLimiterStrength", .10f);
            Put(fbw, "pFactorFast", 7.4f);
            Put(fbw, "dFactorFast", 1.55f);
            var auto = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(auto, "bankLimit", 135f);        // 0.34.6: preventInvertedFlight, which capped the bank at the same 135 degrees
            var controller = Read<object>(auto, "forwardFlightController");
            Put(controller, "referenceAirspeed", Corner);
            Put(controller, "yawFlightPID", new PIDFactors(.026f, .002f, 0f));
            Put(controller, "rollFlightPID", new PIDFactors(.028f, .001f, .012f));
        }

        internal static void InstallAiGuard(Harmony harmony)
        {
            var method = AccessTools.DeclaredMethod(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim));
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(Flight), nameof(LimitBank)));
            AiRecovery.Install(harmony);
        }

        static void LimitBank(AutopilotPlane __instance, ref float bankAllowed)
        {
            var a = __instance.aircraft;
            if (!a || !a.definition || a.definition.jsonKey != "B21" || !a.LocalSim || a.Player != null) return;
            // The native plane autopilot can multiply its input twice by 1.2.
            // Bound the AI request before that scaling, retaining tighter limits
            // from the runway and landing states. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, 44f);
        }

        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            var intake = parts["intake_" + side];
            var engine = parts["engine_" + side];
            var outlet = parts["nozzle_" + side];
            var jet = engine.GetComponent<Turbojet>();
            var nozzle = outlet.GetComponent<JetNozzle>();
            jet.maxThrust = MaxThrust;
            Put(jet, "maxSpeed", ThrustKnee);
            Put(jet, "throttleRemap", new Vector2(0f, 1f));
            Put(jet, "spoolRate", 490f);
            Put(jet, "fuelConsumptionMin", .17f);
            Put(jet, "fuelConsumptionMax", 3.01f);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", 55f);
            Put(jet, "criticalParts", new[] { engine, outlet, intake });
            Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .75f),
                 new Keyframe(11000, .47f), new Keyframe(14000, .22f), new Keyframe(17000, .01f)));
            var thrust = Read<Transform>(nozzle, "thrustTransform");
            thrust.SetPositionAndRotation(root.TransformPoint(Point(4.2f * sign, 17.3f, .32f)), root.rotation);
            // Leave the native haze, exhaust audio and engine failure system in place.
            // No burner stage, hidden thrust boost or secondary fuel consumption.
            foreach (var burner in Read<Array>(nozzle, "afterburners"))
            {
                Read<Renderer>(burner, "nozzleGlowRenderer").forceRenderingOff = true;
                Read<Renderer>(burner, "flameRenderer").forceRenderingOff = true;
            }
            Put(nozzle, "afterburners", Array.CreateInstance(Field(nozzle, "afterburners").FieldType.GetElementType(), 0));
            var haze = Read<object>(nozzle, "heatHaze");
            foreach (var field in new[] { "sizeMin", "sizeMax", "opacityMin", "opacityMax" })
                Put(haze, field, Read<float>(haze, field) * (field.StartsWith("size") ? 1.12f : .72f));
            Put(nozzle, "heatHaze", haze);

            Transform Axis(string label, UnitPart owner, Vector3 position)
            {
                var node = Frame("B21_" + label + "_" + side, owner.transform);
                node.SetPositionAndRotation(root.TransformPoint(position), root.rotation);
                return node;
            }
            var fx = engine.gameObject.AddComponent<EngineVisuals>();
            fx.intake = intake; fx.engine = engine; fx.outlet = outlet;
            fx.jet = jet;
            fx.fan = Axis("Fan", intake, Point(4.2f * sign, 9.2f, .58f));
            fx.turbine = Axis("Turbine", outlet, Point(4.2f * sign, 15.3f, .225f));
        }
    }
}
