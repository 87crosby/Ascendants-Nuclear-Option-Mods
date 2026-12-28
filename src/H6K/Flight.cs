// H-6K — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace H6K
{
    internal static partial class Flight
    {
        internal const float DryKg = 37230f;
        internal const float FuelKg = 30000f;
        const float G = 3f;
        const float Corner = 153f;
        const string Centre = "H6K_MassFrame";
        static readonly Vector3 HubInertia = new Vector3(68000f, 72000f, 26500f);

        static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 16f - station);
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
            if (a.gameObject.activeInHierarchy || def.jsonKey != "H6K")
                throw new InvalidOperationException("H-6K setup requires the private inactive H6K prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["H6K"];
            float dry = 0, fuel = 0;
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
                    // The offset from the mass centre to the lift point goes into centerOfLift, and the
                    // frame stays at the mass centre. Player aircraft take the offset as torque. AI aircraft
                    // fly as one body since 0.35 and add it to the frame position, so a frame at the lift
                    // point would count it twice.
                    var lift = Frame("H6K_Lift", p.transform);
                    var liftPoint = root.TransformPoint(Point(sign * x, liftStation, h));
                    lift.position = com;
                    // A single fin and conventional fixed stabilizers replace the
                    // original splayed fins. Each elevator has its own lift frame.
                    bool fin = key == "tail";
                    bool stabilizer = key == "tail_" || key == "elevator_";
                    bool wing = key == "H6K" || key.StartsWith("wing", StringComparison.Ordinal)
                              || key == "flap_" || key == "aileron_";
                    float bank = fin ? 90f : stabilizer ? -.62f * sign
                               : wing && key != "wingRoot_" ? -4.06f * sign : 0f;
                    float incidence = wing ? WingIncidence : stabilizer ? TailIncidence : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    Put(p, "airfoil", wing && key != "aileron_" && key != "flap_" ? 0 : 1);
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(liftPoint - com));
                    if (support != null)
                    {
                        var parent = parts[support.EndsWith("_", StringComparison.Ordinal)
                            ? support + (sign < 0 ? "L" : "R") : support];
                        // Match native parent-detach propagation to the H-6K assembly.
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

            // Owner, local carrier, x, station, height, dry kg, fuel kg, m², drag, lift station.
            // All positions in the aircraft frame. Paired owner rows are per side.
            Region("nose",       "cockpit",         0,   0.91f,  -0.4f,  610,    0,  0.25f,0.125f,   0.9f);
            Region("cockpit",    "fuselage_F",      0,   4.81f, -0.02f, 4040,    0,   2.6f, 0.21f,      5);
            Region("fuselage_F", "H6K",             0,  10.95f, -0.04f, 3350, 6200,  3.15f, 0.18f,  11.2f);
            Region("H6K",        null,              0,  15.84f,      0, 3850, 5200,  15.2f, 0.22f, 13.55f);
            Region("fuselage_R", "H6K",             0,  21.05f,      0, 2840, 3200,  2.75f, 0.18f,  21.5f);
            Region("tail",       "fuselage_R",      0,   29.6f,  0.36f, 1310,    0,  18.4f, 0.17f, 29.85f);
            Region("intake_",    "engine_",     2.02f,  10.21f, -0.03f,  775,    0,  1.25f,0.206f, 10.12f);
            Region("wingRoot_",  "H6K",         3.52f,  14.32f,  0.03f, 1520, 3800,     28,0.088f, 12.35f);
            Region("gearbay_",   "wingRoot_",   4.95f,  16.53f, -0.26f, 1650, 1120,  0.65f, 0.14f,  16.3f);
            Region("engine_",    "H6K",         1.93f,  14.98f, -0.23f, 2660,    0,   0.9f,0.121f,  14.7f);
            Region("nozzle_",    "engine_",     1.95f,  19.88f, -0.34f,  495,    0,  0.15f,0.074f,  19.5f);
            Region("tail_",      "tail",        2.61f,  30.72f,  2.02f,  565,    0,   7.5f,0.058f, 30.45f);
            Region("elevator_",  "tail_",       2.93f,  32.68f,  2.01f,  210,    0,   8.5f,0.045f,  32.4f);
            Region("wing1_",     "wingRoot_",   7.26f,  17.46f, -0.16f, 1075, 1860,  12.8f,0.063f, 15.92f);
            Region("wing2_",     "wing1_",     11.58f,   20.6f, -0.47f,  850,  920,  13.7f,0.061f,  19.3f);
            Region("wingtip_",   "wing2_",     15.56f,  23.01f, -0.76f,  165,    0,   3.7f,0.032f, 22.33f);
            Region("wing1_F",    "wing1_",      7.28f,   15.1f, -0.17f,  125,    0,   2.9f,0.018f,  15.1f);
            Region("wing2_F",    "wing2_",     11.64f,  18.58f, -0.49f,  165,    0,   3.8f,0.023f, 18.47f);
            Region("flap_",      "wing1_",      7.25f,  19.43f, -0.16f,  190,    0,   5.1f,0.032f, 19.16f);
            Region("aileron_",   "wing2_",     11.63f,  21.77f, -0.48f,  170,    0,   4.9f,0.028f, 21.55f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg)
                throw new InvalidOperationException($"H-6K mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 3.10f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = 79000f, stallSpeed = 252f,
                maneuverability = G, maxSpeed = 1000f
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
            // Native CreateJoints multiplies published ratings by ten. Account
            // for both polarities of acceleration, maximum fuel and the additional
            // suspended mass carried by each of the three structural wing panels.
            bool carrier = key == "wingRoot_" || key == "wing1_" || key == "wing2_";
            bool engine = key == "engine_" || key == "nozzle_";
            bool core = key == "H6K" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "aileron_" || key == "flap_" || key == "elevator_"
                        || key == "wing1_F" || key == "wing2_F";
            float inertial = (p.mass + fuel + (carrier ? 2300f : 0f)) * G * 9.81f;
            float lift = area / 165f * 79000f * G * 9.81f;
            float reaction = key == "gearbay_" ? 950000f : key == "cockpit" ? 375000f : 0f;
            float load = Mathf.Max(inertial, lift) + reaction + (engine ? 118000f : 0f);
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                j.solverIterations = 32;
                j.breakForce = Mathf.Max(20000f, load * .75f);
                j.breakTorque = j.breakForce * (reaction > 0f ? 3.2f : engine ? 2.4f : 1.65f);
            }
            Put(p, "criticalPart", key == "H6K");
            Put(p, "structuralThreshold", key == "cockpit" ? -95f : core ? -45f : 0f);
            Put(p, "integrityThreshold", key == "cockpit" ? -165f : core ? -100f : control ? -22f : -60f);
            // Limits in g. Game 0.35 compares m/s2, so both numbers are converted and the damage per g stays the same.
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
            if (!a || !a.definition || a.definition.jsonKey != "H6K" || a.partLookup == null) return;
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

        internal const float WingIncidence = 2.35f, TailIncidence = -1.10f;
        const float MaxThrust = 118000f, ThrustKnee = 255f;

        // Native AeroJob samples a chart every 2.8125 degrees. Author the two
        // profiles at those nodes in radians using its velocity-angle convention.
        // The tail/control profile has no camber bias and a softer stall than
        // the swept main wing. Reverse flow joins the common separated-flow law.
        static Airfoil Polar(bool wing)
        {
            var lift = new Keyframe[129];
            var drag = new Keyframe[129];
            float slope = wing ? 5.12f : 3.91f;
            float peak = wing ? 1.26f : 1.09f;
            for (int i = 0; i < lift.Length; i++)
            {
                float a = (i - 64) * .04908734f;
                float rise = slope * a / peak;
                float attached = peak * rise / Mathf.Pow(1f + Mathf.Pow(Mathf.Abs(rise), 6), 1f / 6f);
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(
                    wing ? .245f : .365f, wing ? .43f : .59f, Mathf.Abs(a)));
                float cd = (wing ? .014f : .012f) + .069f * attached * attached;
                lift[i] = new Keyframe(a, Mathf.Lerp(attached, .82f * Mathf.Sin(2f * a), blend));
                drag[i] = new Keyframe(a, Mathf.Lerp(cd, .018f + 1.28f * Mathf.Pow(Mathf.Sin(a), 2), blend));
            }
            return new Airfoil { name = wing ? "H6K_Wing" : "H6K_Control",
                                 liftCoef = new AnimationCurve(lift), dragCoef = new AnimationCurve(drag) };
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(true), Polar(false) };
            param.aircraftGLimit = G;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1850f;
            param.takeoffSpeed = 91f;
            param.approachSpeed = 89f;
            param.landingSpeed = 82f;
            param.shortLandingSpeed = 79f;
            param.turningRadius = 2200f;
            param.groundTurningRadius = 23f;
            param.cruiseThrottle = .66f;
            param.minimumRadarAlt = 265f;
            param.DefaultFuelLevel = .70f;
            param.maxSpeed = 278f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .31f);
            Put(fbw, "maxRollAngularVel", 2.48f);
            Put(fbw, "takeoffSpeed", 83f);
            Put(fbw, "rollTightness", .75f);
            Put(fbw, "rollTrimRate", .014f);
            Put(fbw, "yawTightness", 1.06f);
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
        }

        static void LimitBank(AutopilotPlane __instance, ref float bankAllowed)
        {
            var a = __instance.aircraft;
            if (!a || !a.definition || a.definition.jsonKey != "H6K" || !a.LocalSim || a.Player != null) return;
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
            Put(jet, "fuelConsumptionMin", .095f);
            Put(jet, "fuelConsumptionMax", 1.87f);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", 55f);
            Put(jet, "criticalParts", new[] { engine, outlet, intake });
            Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .75f),
                 new Keyframe(11000, .47f), new Keyframe(14000, .22f), new Keyframe(17000, .01f)));
            var thrust = Read<Transform>(nozzle, "thrustTransform");
            thrust.SetPositionAndRotation(root.TransformPoint(Point(1.95f * sign, 21f, -.34f)), root.rotation);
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
                var node = Frame("H6K_" + label + "_" + side, owner.transform);
                node.SetPositionAndRotation(root.TransformPoint(position), root.rotation);
                return node;
            }
            var fx = engine.gameObject.AddComponent<EngineVisuals>();
            fx.intake = intake; fx.engine = engine; fx.outlet = outlet;
            fx.jet = jet;
            fx.fan = Axis("Fan", intake, Point(2.015f * sign, 10.54f, -.045f));
            fx.turbine = Axis("Turbine", outlet, Point(1.95f * sign, 19.04f, -.34f));
        }
    }
}
