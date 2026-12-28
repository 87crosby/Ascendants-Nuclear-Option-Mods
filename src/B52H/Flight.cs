// B-52H — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace B52H
{
    internal static partial class Flight
    {
        internal const float DryKg = 83250f;
        internal const float FuelKg = 124500f;
        const float G = 2.5f;
        const float Corner = 152f;
        const string Centre = "B52H_MassFrame";
        static readonly Vector3 HubInertia = new Vector3(360000f, 820000f, 560000f);

        static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 21.5f - station);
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
            if (a.gameObject.activeInHierarchy || def.jsonKey != "B52H")
                throw new InvalidOperationException("B-52H setup requires the private inactive B52H prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["B52H"];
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
                    var lift = Frame("B52H_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    // A single fin and conventional fixed stabilizers replace the
                    // original splayed fins. Each elevator has its own lift frame.
                    bool fin = key == "tail";
                    bool stabilizer = key == "tail_" || key == "elevator_";
                    bool wing = key == "B52H" || key.StartsWith("wing", StringComparison.Ordinal)
                              || key == "flap_" || key == "aileron_";
                    if (wing) planArea += area;
                    float bank = fin ? 90f : stabilizer ? .08f * sign : wing ? -3.09f * sign : 0f;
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
                        // Match native parent-detach propagation to the B-52H assembly.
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
            Region("nose",       "cockpit",       0,    .99f, -.10f,   860,     0,   .31f, .096f,    .90f);
            Region("cockpit",    "fuselage_F",    0,   5.45f,  .14f,  7000,     0,   3.8f,  .24f,   5.25f);
            Region("fuselage_F", "B52H",          0,  13.30f,  .12f,  9500, 12500,   5.2f,  .23f,  13.10f);
            Region("B52H",       null,            0,  20.68f,  .85f,  9350, 18000, 17.42f,  .23f,  12.85f);
            Region("fuselage_R", "B52H",          0,  29.20f,  .18f,  7850, 13000,   4.9f,  .26f,  29.23f);
            Region("tail",       "fuselage_R",    0,  41.80f,  .70f,  2670,     0,  40.2f,  .15f,  41.70f);

            // The wing schedule integrates the outer panels between .16 and .76
            // chord separately from both edges. The center strip goes on the hub.
            Region("wingRoot_",  "B52H",      3.98f, 17.40f, 1.08f,  3740, 12000, 54.66f, .138f,  15.24f);
            Region("wing1_",     "wingRoot_",10.40f, 21.21f,  .74f,  3620, 16000, 29.07f, .089f,  20.06f);
            Region("wing2_",     "wing1_",   18.91f, 26.60f,  .28f,  2900, 11500, 36.15f, .088f,  25.74f);
            Region("wingtip_",   "wing2_",   26.45f, 31.55f, -.13f,   700,     0, 13.43f, .062f,  30.51f);
            Region("wing1_F",    "wing1_",   10.40f, 18.30f,  .74f,   380,     0,  7.75f, .032f,  17.99f);
            Region("wing2_F",    "wing2_",   18.91f, 24.40f,  .28f,   510,     0,  9.64f, .044f,  24.17f);
            Region("flap_",      "wing1_",   10.40f, 24.44f,  .74f,   430,     0, 11.63f, .046f,  23.98f);
            Region("aileron_",   "wing2_",   18.91f, 29.04f,  .28f,   630,     0, 14.46f, .049f,  28.70f);

            // Inner nacelles have three linked regions per pair. The outer pod
            // occupies the body and small fuel cell formerly named gearbay.
            Region("intake_",    "engine_", 10.33f, 13.80f, -.46f,   920,     0,   1.1f,  .29f,  13.62f);
            Region("engine_",    "wing1_",  10.33f, 15.60f, -.46f,  2470,     0,    .8f,  .17f,  15.50f);
            Region("nozzle_",    "engine_", 10.33f, 17.22f, -.46f,   620,     0,    .3f,  .09f,  17.20f);
            Region("gearbay_",   "wing2_",  18.16f, 21.35f, -.69f,  4200,  1000,   2.2f,  .55f,  21.13f);
            Region("tail_",      "tail",     3.33f, 42.13f,  .48f,  1370,     0,  20.0f,  .07f,  41.17f);
            Region("elevator_",  "tail_",    3.60f, 44.48f,  .48f,   520,     0,   8.2f,  .05f,  44.24f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg || Mathf.Abs(planArea - 371f) > .001f)
                throw new InvalidOperationException($"B-52H mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 3.68f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = 245000f, stallSpeed = 261f,
                maneuverability = G, maxSpeed = 1046f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Propulsion(root, sign, side, parts);
                Surfaces(root, sign, side, parts);
            }
            var rating = a.gameObject.AddComponent<DeparturePower>();
            rating.aircraft = a;
            rating.engines = root.GetComponentsInChildren<Turbojet>(true);
            rating.normal = MaxThrust;
            Gear(a, parts);
            PlaceTipTrails(a, parts);
        }

        static void SetStructure(AeroPart p, string key, float area, float fuel, GameObject[] small, GameObject[] medium)
        {
            // Native CreateJoints multiplies published ratings by ten. Account
            // for both polarities of acceleration, maximum fuel and the additional
            // suspended mass carried by each of the three structural wing panels.
            bool engine = key == "engine_" || key == "nozzle_" || key == "intake_" || key == "gearbay_";
            bool core = key == "B52H" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "aileron_" || key == "flap_" || key == "elevator_"
                        || key == "wing1_F" || key == "wing2_F";
            float suspended = key == "wingRoot_" ? 52000f : key == "wing1_" ? 38000f : key == "wing2_" ? 24000f : 0f;
            float inertial = (p.mass + fuel + suspended) * G * 9.81f;
            float lift = (area + ExtraLift(key)) / 371f * 245000f * G * 9.81f;
            float reaction = key == "fuselage_F" || key == "fuselage_R" ? 2450000f : key == "wing2_" ? 325000f : 0f;
            float brake = key == "aileron_" ? SplitAngle * SplitDrag * 1.225f * 275f * 275f : 0f;
            float load = Mathf.Max(inertial, lift) + reaction + (engine ? 2 * MaxThrust : 0f) + brake;
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                j.solverIterations = 48;
                j.breakForce = Mathf.Max(20000f, load * .75f);
                j.breakTorque = j.breakForce * (reaction > 0f ? 4.8f : engine ? 2.4f : 3.25f);
            }
            Put(p, "criticalPart", key == "B52H");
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
            if (!a || !a.definition || a.definition.jsonKey != "B52H" || a.partLookup == null) return;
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
                    p.rb.solverIterations = 48;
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

        internal const float WingIncidence = 6.40f, TailIncidence = .65f;
        const float MaxThrust = 75000f, ThrustKnee = 245f;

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
            return new Airfoil { name = wing ? "B52H_Wing" : "B52H_Control",
                                 liftCoef = new AnimationCurve(lift), dragCoef = new AnimationCurve(drag) };
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(true), Polar(false) };
            param.aircraftGLimit = G;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1850f;
            param.takeoffSpeed = 88f;
            param.approachSpeed = 89f;
            param.landingSpeed = 82f;
            param.shortLandingSpeed = 79f;
            param.turningRadius = 2950f;
            param.groundTurningRadius = 29f;
            param.cruiseThrottle = .66f;
            param.minimumRadarAlt = 265f;
            param.DefaultFuelLevel = .34f;
            param.maxSpeed = 290f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .26f);
            Put(fbw, "maxRollAngularVel", .78f);
            Put(fbw, "takeoffSpeed", 78f);
            Put(fbw, "rollTightness", .75f);
            Put(fbw, "rollTrimRate", .014f);
            Put(fbw, "yawTightness", 1.06f);
            Put(fbw, "alphaLimiter", 9.5f);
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
            if (!a || !a.definition || a.definition.jsonKey != "B52H" || !a.LocalSim || a.Player != null) return;
            // The native plane autopilot can multiply its input twice by 1.2.
            // Bound the AI request before that scaling, retaining tighter limits
            // from the runway and landing states. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, 44f);
        }

    }
}


