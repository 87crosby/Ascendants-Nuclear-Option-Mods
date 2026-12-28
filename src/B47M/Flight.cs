// B-47M — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace B47M
{
    internal static partial class Flight
    {
        internal const float DryKg = 38210f;
        internal const float FuelKg = 34500f;
        const float G = 3f;
        const float Corner = 162f;
        const string Centre = "B47M_MassFrame";
        // Complex physics places all 33 constraints on this body. Give the
        // centre section about 7.5% of the measured orbital moments. The
        // previous 26.5k roll value allowed the two outer engines to ring
        // against the hub at the solver frequency before power came up.
        static readonly Vector3 HubInertia = new Vector3(150000f, 320000f, 180000f);
        const int PositionPasses = 96, VelocityPasses = 8;
        static void SetSolver(Rigidbody body)
        {
            body.solverIterations = PositionPasses;
            body.solverVelocityIterations = VelocityPasses;
        }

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
            if (a.gameObject.activeInHierarchy || def.jsonKey != "B47M")
                throw new InvalidOperationException("B-47M setup requires the private inactive B47M prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["B47M"];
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
                    // AeroJob applies forces at the rigidbody mass centre and adds the
                    // rotated offset as torque. The marker itself is not the lever arm.
                    var lift = Frame("B47M_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    // A single fin and conventional fixed stabilizers replace the
                    // original splayed fins. Each elevator has its own lift frame.
                    bool fin = key == "tail";
                    bool stabilizer = key == "tail_" || key == "elevator_";
                    bool wing = key == "B47M" || key.StartsWith("wing", StringComparison.Ordinal)
                              || key == "flap_" || key == "aileron_";
                    float bank = fin ? 90f : stabilizer ? 1.146f * sign
                               : wing ? -1.89f * sign : 0f;
                    float incidence = wing ? WingIncidence : stabilizer ? TailIncidence : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    Put(p, "airfoil", wing && key != "aileron_" && key != "flap_" ? 0 : 1);
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(lift.position - com));
                    // 0.35 adds the offset to this marker for an aircraft that flies as one body (AI away from the camera),
                    // so the marker belongs to the mass centre, as on the stock aircraft. Full physics uses only the offset.
                    lift.position = com;
                    if (support != null)
                    {
                        var parent = parts[support.EndsWith("_", StringComparison.Ordinal)
                            ? support + (sign < 0 ? "L" : "R") : support];
                        // Match native parent-detach propagation to the B-47M assembly.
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
            // The virtual centre section contributes only the exposed shoulder fillets.
            // The wet panels, leading strips and trailing surfaces sum to 132.70 m².
            Region("nose",       "cockpit",         0,   1.01f, -0.19f,  640,    0,  0.3f,  .104f,  1.01f);
            Region("cockpit",    "fuselage_F",      0,   4.72f,  0.05f, 4100,    0,  2.6f,  .195f,  4.90f);
            Region("fuselage_F", "B47M",            0,   9.90f,  0.23f, 4030, 7750,  2.3f,  .128f,  9.70f);
            Region("B47M",       null,              0,  14.30f,  0.78f, 3860, 8100,  2.8f,  .152f, 12.65f);
            Region("fuselage_R", "B47M",            0,  20.50f,  0.34f, 3130, 6750,  3.2f,  .182f, 20.30f);
            Region("tail",       "fuselage_R",      0,  27.50f,  0.94f, 1350,    0, 12.8f,  .108f, 29.60f);
            Region("tail_",      "tail",        2.42f,  28.35f,  2.01f,  680,    0,  5.1f,  .033f, 28.07f);
            Region("elevator_",  "tail_",       2.42f,  29.45f,  2.01f,  290,    0,  5.8f,  .021f, 29.34f);
            Region("wingRoot_",  "B47M",        3.09f,  12.91f,  0.84f, 1600, 3050, 23.20f, .085f, 11.85f);
            Region("wing1_",     "wingRoot_",   7.74f,  15.89f,  0.68f, 1280, 1850, 12.23f, .061f, 14.97f);
            Region("wing2_",     "wing1_",     12.97f,  19.24f,  0.51f, 1050,  970,  9.86f, .047f, 18.58f);
            Region("wingtip_",   "wing2_",     16.82f,  21.71f,  0.39f,  175,    0,  3.66f, .021f, 21.27f);
            Region("wing1_F",    "wing1_",      7.74f,  14.32f,  0.68f,  150,    0,  3.37f, .016f, 14.32f);
            Region("wing2_F",    "wing2_",     12.97f,  18.11f,  0.51f,  135,    0,  2.72f, .018f, 18.11f);
            Region("flap_",      "wing1_",      7.74f,  17.67f,  0.68f,  245,    0,  5.49f, .027f, 17.38f);
            Region("aileron_",   "wing2_",     12.97f,  20.53f,  0.51f,  205,    0,  4.42f, .028f, 20.29f);
            // Detachment flows from wing panel to pylon and then to each engine.
            // Keep these after the wing definitions to avoid a temporary hierarchy cycle.
            Region("intake_",    "wing1_",      6.78f,  13.58f,  0.26f,  550,    0,  0.23f, .061f, 13.58f);
            Region("engine_",    "intake_",     6.18f,  12.15f, -0.56f, 1370,    0,  0.49f, .104f, 12.10f);
            Region("gearbay_",   "intake_",     7.38f,  12.15f, -0.56f, 1370,   80,  0.49f, .104f, 12.10f);
            Region("nozzle_",    "wing2_",     14.14f,  20.00f, -0.33f, 1450,    0,  0.56f, .137f, 19.78f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg)
                throw new InvalidOperationException($"B-47M mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 3.03f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = 125000f, stallSpeed = 270f,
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
            InstallGear(a, parts);
            PlaceTipTrails(a, parts);
        }

        static void SetStructure(AeroPart p, string key, float area, float fuel, GameObject[] small, GameObject[] medium)
        {
            // Native CreateJoints multiplies published ratings by ten. Account
            // for both polarities of acceleration, maximum fuel and the additional
            // suspended mass carried by each of the three structural wing panels.
            bool carrier = key == "wingRoot_" || key == "wing1_" || key == "wing2_";
            bool engine = key == "engine_" || key == "gearbay_" || key == "nozzle_";
            bool core = key == "B47M" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "aileron_" || key == "flap_" || key == "elevator_"
                        || key == "wing1_F" || key == "wing2_F";
            float payload = key == "wingRoot_" ? 21000f : key == "wing1_" ? 8500f
                          : key == "wing2_" ? 14000f : key == "B47M" ? 18500f : 0f;
            float inertial = (p.mass + fuel + payload) * G * 9.81f;
            float lift = area / 132.7f * 125000f * G * 9.81f;
            float reaction = key.StartsWith("fuselage_", StringComparison.Ordinal) ? 2100000f
                           : key == "intake_" ? 480000f : 0f;
            float load = Mathf.Max(inertial, lift) + reaction + (engine ? MaxThrust : 0f);
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                j.solverIterations = PositionPasses;
                j.breakForce = Mathf.Max(20000f, load * .75f);
                j.breakTorque = j.breakForce * (reaction > 0f ? 3.2f : engine ? 2.4f : 1.65f);
            }
            Put(p, "criticalPart", key == "B47M");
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
            if (!a || !a.definition || a.definition.jsonKey != "B47M" || a.partLookup == null) return;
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
                    SetSolver(p.rb);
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
                SetSolver(a.rb);
                a.rb.inertiaTensorRotation = Quaternion.identity;
                a.rb.inertiaTensor = HubInertia;
            }
        }

        internal const float WingIncidence = 3.05f, TailIncidence = 0f;
        const float MaxThrust = 73000f, ThrustKnee = 242f;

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
            return new Airfoil { name = wing ? "B47M_Wing" : "B47M_Control",
                                 liftCoef = new AnimationCurve(lift), dragCoef = new AnimationCurve(drag) };
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(true), Polar(false) };
            param.aircraftGLimit = G;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1825f;
            param.takeoffSpeed = 92f;
            param.approachSpeed = 94f;
            // AIPilotLandingState multiplies this by sqrt(actual mass / maxWeight).
            // The reference at 125 t preserves an ~87 m/s final around 64 t.
            param.landingSpeed = 122f;
            param.shortLandingSpeed = 85f;
            param.turningRadius = 2200f;
            param.groundTurningRadius = 28f;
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
            Put(fbw, "maxRollAngularVel", 1.14f);
            Put(fbw, "takeoffSpeed", 84f);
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
            Approach.Install(harmony);
        }

        static void LimitBank(AutopilotPlane __instance, ref float bankAllowed)
        {
            var a = __instance.aircraft;
            if (!a || !a.definition || a.definition.jsonKey != "B47M" || !a.LocalSim || a.Player != null) return;
            // The native plane autopilot can multiply its input twice by 1.2.
            // Bound the AI request before that scaling, retaining tighter limits
            // from the runway and landing states. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, 44f);
        }

    }
}
