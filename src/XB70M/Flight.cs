// XB-70M — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace XB70M
{
    internal static partial class Flight
    {
        internal const float DryKg = 115000f;
        internal const float FuelKg = 126000f;
        const float G = 2.75f;
        const float Corner = 175f;
        const string Centre = "XB70M_MassFrame";
        // The 33 links all close against this rigid body. At full fuel, the
        // assembly's point-mass inertia about the hub is 35.44/39.57/4.74
        // million kg m^2. Keep the largest solver ratio below 27:1. At 84:1
        // an initial suspension impulse grew into alternating ground loads.
        static readonly Vector3 HubInertia = new Vector3(1350000f, 1700000f, 620000f);
        const int PositionPasses = 96, VelocityPasses = 8;
        static void SetSolver(Rigidbody body)
        {
            body.solverIterations = PositionPasses;
            body.solverVelocityIterations = VelocityPasses;
        }

        static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 37.5f - station);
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
            if (a.gameObject.activeInHierarchy || def.jsonKey != "XB70M")
                throw new InvalidOperationException("XB-70M setup requires the private inactive XB70M prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["XB70M"];
            float dry = 0, fuel = 0, planArea = 0;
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
                    var lift = Frame("XB70M_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    // The two tail_ sections are vertical. The original horizontal
                    // surface channels now carry the forward, all-moving canards.
                    bool fin = key == "tail_";
                    bool canard = key == "elevator_";
                    bool wing = key == "XB70M" || key.StartsWith("wing", StringComparison.Ordinal)
                              || key == "flap_" || key == "aileron_";
                    if (wing) planArea += area;
                    float bank = fin ? 90f : 0f;
                    float incidence = wing ? WingIncidence : canard ? CanardIncidence : 0f;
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
                        // Match native parent-detach propagation to the XB-70M assembly.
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

            // Owner, local carrier, x, station, height, dry kg, fuel kg, m^2, drag, lift station.
            // All positions in the aircraft frame. Paired owner rows are per side.
            Region("nose",       "cockpit",        0,   4.85f,  .90f,   1000,     0,   .50f, .054f,   5.00f);
            Region("cockpit",    "fuselage_F",     0,  11.60f, 1.35f,   6300,     0,  2.00f, .085f,  12.00f);
            Region("fuselage_F", "XB70M",          0,  21.00f, 1.04f,   8100, 17500,  3.00f, .092f,  21.00f);
            Region("XB70M",      null,             0,  31.50f,  .85f,  11000, 16400, 99.61f, .095f,  34.50f);
            Region("fuselage_R", "XB70M",          0,  40.70f,  .46f,  10000, 20300,  2.00f, .090f,  40.00f);
            Region("tail",       "fuselage_R",     0,  49.50f,  .20f,   3800,     0,  1.00f, .056f,  49.00f);

            // Integrated delta. The first 1.5 m of each half-span feeds
            // the centre section. Slender leading strips and each elevon
            // own their share of the planform and can detach separately.
            Region("wingRoot_",  "XB70M",       3.15f, 41.00f,     0,   5700, 11800, 92.20f, .052f,  38.30f);
            Region("wing1_",     "wingRoot_",   6.10f, 43.30f,     0,   3700, 11000, 45.20f, .036f,  41.80f);
            Region("wing2_",     "wing1_",      8.47f, 45.90f,     0,   2650,  9200, 27.40f, .031f,  44.50f);
            Region("wingtip_",   "wing2_",     11.84f, 51.20f,     0,   2550,     0, 52.40f, .037f,  49.90f);
            Region("wing1_F",    "wing1_",      6.10f, 34.90f,     0,    650,     0,  6.51f, .022f,  34.70f);
            Region("wing2_F",    "wing2_",      8.47f, 39.84f,     0,    500,     0,  4.15f, .020f,  39.74f);
            Region("flap_",      "wing1_",      6.10f, 54.75f,     0,    840,     0,  7.49f, .025f,  54.52f);
            Region("aileron_",   "wing2_",      8.47f, 54.75f,     0,    675,     0,  6.19f, .021f,  54.52f);

            // Intake and gear cells are adjacent branches. The engine bank
            // carries its exhaust frame, while each fin sits on a wing root.
            Region("intake_",    "XB70M",       2.11f, 30.60f,-1.46f,   4300,     0,  1.00f, .239f,  31.00f);
            Region("gearbay_",   "wingRoot_",   2.44f, 40.50f,-1.36f,   4200,  3900,  1.00f, .097f,  40.00f);
            Region("engine_",    "fuselage_R",  2.25f, 49.00f,-1.38f,   8100,     0,  1.00f, .095f,  49.00f);
            Region("nozzle_",    "engine_",     2.25f, 54.00f,-1.38f,   1320,     0,   .25f, .057f,  54.00f);
            Region("tail_",      "wingRoot_",   4.44f, 52.80f, 1.53f,   1520,     0, 17.30f, .057f,  52.00f);
            Region("elevator_",  "cockpit",     2.51f, 13.50f, 1.67f,    695,     0, 10.00f, .041f,  13.58f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg || Mathf.Abs(planArea - 582.69f) > .001f)
                throw new InvalidOperationException($"XB-70M mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 5.0f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = 275000f, stallSpeed = 272f,
                maneuverability = G, maxSpeed = 3132f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Propulsion(root, sign, side, parts);
                Surfaces(root, sign, side, parts);
            }
            Gear(a, parts);
            PlaceTipTrails(a, parts);
        }

        static void SetStructure(AeroPart p, string key, float area, float fuel, GameObject[] small, GameObject[] medium)
        {
            // Native CreateJoints multiplies published ratings by ten. Account
            // for both polarities of acceleration, maximum fuel and the additional
            // suspended mass carried by each of the three structural wing panels.
            bool carrier = key == "wingRoot_" || key == "wing1_" || key == "wing2_";
            bool engine = key == "engine_" || key == "nozzle_" || key == "intake_" || key == "gearbay_";
            bool core = key == "XB70M" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "aileron_" || key == "flap_" || key == "elevator_"
                        || key == "wing1_F" || key == "wing2_F";
            float inertial = (p.mass + fuel + (carrier ? 4400f : 0f)) * G * 9.81f;
            float lift = (area + ExtraLift(key)) / 582.69f * 275000f * G * 9.81f;
            float reaction = key == "fuselage_F" || key == "fuselage_R" ? 610000f : key == "gearbay_" ? 2650000f : 0f;
            // The long forward boom transmits short touchdown pulses well
            // above the airborne manoeuvre case. Preserve its native damage
            // thresholds and tensor cascade independently of that load.
            if (key == "nose" || key == "cockpit") reaction = 1.5f * inertial;
            float brake = key == "aileron_" ? SplitAngle * SplitDrag * 1.225f * 475f * 475f : 0f;
            // Control authority is greatest at the high dynamic-pressure end
            // of the envelope. Size these links for a saturated surface there.
            float limit = (control || key == "tail_") ? area * 145000f : 0f;
            float load = Mathf.Max(limit, Mathf.Max(inertial, lift)) + reaction + (engine ? 3 * (MaxThrust + Reheat) : 0f) + brake;
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                j.solverIterations = PositionPasses;
                j.breakForce = Mathf.Max(20000f, load * .75f);
                j.breakTorque = j.breakForce * (reaction > 0f ? 6.5f : engine ? 7.5f : carrier ? 7f : 3.25f);
            }
            Put(p, "criticalPart", key == "XB70M");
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
            if (!a || !a.definition || a.definition.jsonKey != "XB70M" || a.partLookup == null) return;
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

        internal const float WingIncidence = 3.40f, CanardIncidence = 6.80f;
        const float MaxThrust = 94500f, ThrustKnee = 824f;
        internal const float Reheat = 42000f;

        // Native AeroJob samples a chart every 2.8125 degrees. Author the two
        // profiles at those nodes in radians using its velocity-angle convention.
        // The tail/control profile has no camber bias and a softer stall than
        // the swept main wing. Reverse flow joins the common separated-flow law.
        static Airfoil Polar(bool wing)
        {
            var lift = new Keyframe[129];
            var drag = new Keyframe[129];
            float slope = wing ? 3.92f : 4.11f;
            float peak = wing ? 1.19f : 1.24f;
            for (int i = 0; i < lift.Length; i++)
            {
                float a = (i - 64) * .04908734f;
                float rise = slope * a / peak;
                float attached = peak * rise / Mathf.Pow(1f + Mathf.Pow(Mathf.Abs(rise), 6), 1f / 6f);
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(
                    wing ? .31f : .365f, wing ? .57f : .72f, Mathf.Abs(a)));
                float cd = (wing ? .0071f : .0090f) + .110f * attached * attached;
                lift[i] = new Keyframe(a, Mathf.Lerp(attached, .82f * Mathf.Sin(2f * a), blend));
                drag[i] = new Keyframe(a, Mathf.Lerp(cd, .018f + 1.28f * Mathf.Pow(Mathf.Sin(a), 2), blend));
            }
            return new Airfoil { name = wing ? "XB70M_Wing" : "XB70M_Control",
                                 liftCoef = new AnimationCurve(lift), dragCoef = new AnimationCurve(drag) };
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(true), Polar(false) };
            param.aircraftGLimit = G;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1950f;
            param.takeoffSpeed = 96f;
            param.approachSpeed = 95f;
            param.landingSpeed = 86f;
            param.shortLandingSpeed = 83f;
            param.turningRadius = 3150f;
            param.groundTurningRadius = 29f;
            param.cruiseThrottle = .66f;
            param.minimumRadarAlt = 265f;
            param.DefaultFuelLevel = .36f;
            param.maxSpeed = 870f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .32f);
            Put(fbw, "maxRollAngularVel", 1.14f);
            Put(fbw, "takeoffSpeed", 85f);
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
            if (!a || !a.definition || a.definition.jsonKey != "XB70M" || !a.LocalSim || a.Player != null) return;
            // The native plane autopilot can multiply its input twice by 1.2.
            // Bound the AI request before that scaling, retaining tighter limits
            // from the runway and landing states. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, 44f);
        }

    }
}
