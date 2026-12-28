// B-36M — local forces, damage and control surfaces. Dimensions match Design/airframe.json.
// Positions in the schedule use artist coordinates. Positive station is aft of the nose.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace B36M
{
    internal static partial class Flight
    {
        internal const float DryKg = 78000f;
        internal const float FuelKg = 86000f;
        const float G = 2.65f;
        const float Corner = 134f;
        const string Centre = "B36M_MassFrame";
        // With all 33 constraints solved against the center body, the original
        // roll inertia gave a 259:1 full-fuel outboard-to-hub ratio. A tiny
        // suspension impulse then excited alternating, divergent wing motion.
        // Keep each full-fuel Ferry axis within 36:1. Retain the mass, lever
        // arms and break forces so external damage can still detach sections.
        const int JointIterations = 48;
        static readonly Vector3 HubInertia = new Vector3(360000f, 1000000f, 760000f);

        static Vector3 Point(float x, float station, float h) => new Vector3(x, h, 22f - station);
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
            if (a.gameObject.activeInHierarchy || def.jsonKey != "B36M")
                throw new InvalidOperationException("B-36M setup requires the private inactive B36M prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["B36M"];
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
                    var lift = Frame("B36M_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    // A single fin and conventional fixed stabilizers replace the
                    // original splayed fins. Each elevator has its own lift frame.
                    bool fin = key == "tail";
                    bool stabilizer = key == "tail_" || key == "elevator_";
                    bool wing = key == "B36M" || key.StartsWith("wing", StringComparison.Ordinal)
                              || key == "flap_" || key == "aileron_";
                    float bank = fin ? 90f : stabilizer ? .57f * sign
                               : wing ? 1.05f * sign : 0f;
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
                        // Match native parent-detach propagation to the B-36M assembly.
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
            // Install supports before children. In particular, free wing1_ from
            // its original gearbay_ parent before giving it the outer pusher.
            Region("B36M",        null,             0, 21.40f,  .28f, 7190, 8700, 33.40f,.27f,19.90f);
            Region("fuselage_F", "B36M",            0, 13.60f,  .08f, 7900,16300,  5.30f,.25f,13.70f);
            Region("cockpit",    "fuselage_F",     0,  5.70f,  .50f, 8440,    0,  4.20f,.38f, 5.70f);
            Region("nose",       "cockpit",        0,   .86f, -.05f,  980,    0,   .40f,.19f,  .88f);
            Region("fuselage_R", "B36M",            0, 29.90f,  .06f, 4430, 6600,  5.60f,.25f,30.10f);
            Region("tail",       "fuselage_R",     0, 41.70f,  .61f, 2300,    0, 43.00f,.21f,43.95f);
            Region("tail_",      "tail",       4.70f,44.35f, 1.46f, 1250,    0, 27.50f,.09f,43.90f);
            Region("elevator_",  "tail_",      4.70f,46.26f, 1.46f,  435,    0, 18.50f,.05f,46.19f);
            Region("wingRoot_",  "B36M",        5.93f,21.50f,  .48f, 6450,11100, 80.80f,.21f,20.24f);
            Region("wing1_",     "wingRoot_", 16.45f,24.03f,  .67f, 3050,10500, 47.58f,.12f,22.36f);
            Region("wing2_",     "wing1_",    27.00f,25.72f, .865f, 2050, 4400, 22.58f,.09f,24.99f);
            Region("wingtip_",   "wing2_",    33.00f,26.72f,  .98f,  400,    0,  7.07f,.04f,26.46f);
            Region("wing1_F",    "wing1_",    16.45f,21.58f,  .67f,  355,    0, 12.69f,.04f,21.58f);
            Region("wing2_F",    "wing2_",    27.00f,24.14f, .865f,  195,    0,  6.02f,.03f,24.14f);
            Region("flap_",      "wing1_",    16.45f,26.90f,  .67f,  750,    0, 19.03f,.06f,26.69f);
            Region("aileron_",   "wing2_",    27.00f,27.60f, .865f,  475,    0,  9.03f,.04f,27.48f);
            // Donor part names are retained as native IDs. Each of the three
            // pusher installations on each side can separate independently.
            Region("intake_",    "wingRoot_",  7.90f,26.40f,  .47f, 1980,    0,   .80f,.18f,26.10f);
            Region("nozzle_",    "wing1_",    13.95f,26.00f,  .55f, 1890,    0,   .75f,.18f,25.92f);
            Region("gearbay_",   "wing1_",    20.00f,26.50f,  .66f, 1790, 1200,   .70f,.18f,26.40f);
            Region("engine_",    "wing2_",    25.80f,22.11f,-1.24f, 2310,    0,  1.40f,.37f,21.95f);

            if (assigned.Count != parts.Count || dry != DryKg || fuel != FuelKg)
                throw new InvalidOperationException($"B-36M mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, 3.85f, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = 340000f, stallSpeed = 202f,
                maneuverability = G, maxSpeed = 762f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Propulsion(root, sign, side, parts);
                Surfaces(root, sign, side, parts);
            }
            foreach (var gear in a.GetComponentsInChildren<LandingGear>(true)) Gear(root, gear, parts);
            TakeoffPower.Install(a,parts["engine_L"].GetComponent<Turbojet>(),
                parts["engine_R"].GetComponent<Turbojet>(),MaxThrust);
            PlaceTipTrails(a, parts);
        }

        static void SetStructure(AeroPart p, string key, float area, float fuel, GameObject[] small, GameObject[] medium)
        {
            // Native CreateJoints multiplies published ratings by ten. Account
            // for both polarities of acceleration, maximum fuel and the additional
            // suspended mass carried by each of the three structural wing panels.
            bool carrier = key == "wingRoot_" || key == "wing1_" || key == "wing2_";
            bool engine = key == "engine_" || key == "nozzle_" || key == "intake_" || key == "gearbay_";
            bool core = key == "B36M" || key.StartsWith("fuselage", StringComparison.Ordinal);
            bool control = key == "aileron_" || key == "flap_" || key == "elevator_"
                        || key == "wing1_F" || key == "wing2_F";
            float storeMass = key == "wingRoot_" ? 16000f : key == "wing1_" ? 30000f : key == "wing2_" ? 4200f : 0f;
            float inertial = (p.mass + fuel + storeMass) * G * 9.81f;
            float lift = area / 443f * 340000f * G * 9.81f;
            float reaction = key == "wingRoot_" ? 3900000f : key == "cockpit" ? 1600000f : 0f;
            float load = Mathf.Max(inertial, lift) + reaction + (engine ? 110000f : 0f);
            foreach (var j in p.Joints)
            {
                j.anchor = null;
                j.solverIterations = JointIterations;
                j.breakForce = Mathf.Max(20000f, load * .75f);
                j.breakTorque = j.breakForce * (reaction > 0f ? 4.4f : carrier || key == "tail" ? 4.2f : engine ? 2.6f : 2.1f);
            }
            Put(p, "criticalPart", key == "B36M");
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
            if (!a || !a.definition || a.definition.jsonKey != "B36M" || a.partLookup == null) return;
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
                    p.rb.solverIterations = JointIterations;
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
                a.rb.solverIterations = JointIterations;
                a.rb.inertiaTensorRotation = Quaternion.identity;
                a.rb.inertiaTensor = HubInertia;
            }
        }

        internal const float WingIncidence = 2.75f, TailIncidence = -1.30f;
        const float MaxThrust = 96000f, ThrustKnee = 209f;

        // Native AeroJob samples a chart every 2.8125 degrees. Author the two
        // profiles at those nodes in radians using its velocity-angle convention.
        // The tail/control profile has no camber bias and a softer stall than
        // the thick main wing. Reverse flow joins the common separated-flow law.
        static Airfoil Polar(bool wing)
        {
            var lift = new Keyframe[129];
            var drag = new Keyframe[129];
            float slope = wing ? 5.35f : 3.91f;
            float peak = wing ? 1.44f : 1.09f;
            for (int i = 0; i < lift.Length; i++)
            {
                float a = (i - 64) * .04908734f;
                float rise = slope * a / peak;
                float attached = peak * rise / Mathf.Pow(1f + Mathf.Pow(Mathf.Abs(rise), 6), 1f / 6f);
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(
                    wing ? .255f : .365f, wing ? .47f : .59f, Mathf.Abs(a)));
                float cd = (wing ? .014f : .012f) + .046f * attached * attached;
                lift[i] = new Keyframe(a, Mathf.Lerp(attached, .82f * Mathf.Sin(2f * a), blend));
                drag[i] = new Keyframe(a, Mathf.Lerp(cd, .018f + 1.28f * Mathf.Pow(Mathf.Sin(a), 2), blend));
            }
            return new Airfoil { name = wing ? "B36M_Wing" : "B36M_Control",
                                 liftCoef = new AnimationCurve(lift), dragCoef = new AnimationCurve(drag) };
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(true), Polar(false) };
            param.aircraftGLimit = G;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1850f;
            param.takeoffSpeed = 84f;
            param.approachSpeed = 78f;
            param.landingSpeed = 72f;
            param.shortLandingSpeed = 69f;
            param.turningRadius = 1980f;
            param.groundTurningRadius = 36f;
            param.cruiseThrottle = .68f;
            param.minimumRadarAlt = 265f;
            param.DefaultFuelLevel = .62f;
            param.maxSpeed = 212f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .26f);
            Put(fbw, "maxRollAngularVel", 2.05f);
            Put(fbw, "takeoffSpeed", 74f);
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
            if (!a || !a.definition || a.definition.jsonKey != "B36M" || !a.LocalSim || a.Player != null) return;
            // The native plane autopilot can multiply its input twice by 1.2.
            // Bound the AI request before that scaling, retaining tighter limits
            // from the runway and landing states. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, 44f);
        }

        static void Propulsion(Transform root, int sign, string side, Dictionary<string, UnitPart> parts)
        {
            // Inboard, centre and outboard pushers feed native engine telemetry
            // separately. The booster jets share a throttle spool per twin pod.
            foreach (string key in new[] { "intake_", "nozzle_", "gearbay_" })
            {
                var nacelle = parts[key + side];
                var drive = nacelle.gameObject.AddComponent<PropDrive>();
                drive.owner = nacelle;
                drive.handedness = sign;
            }
            var engine = parts["engine_" + side];
            var outlet = parts["nozzle_" + side];
            var jet = engine.GetComponent<Turbojet>();
            // The former outlet is a separate pusher now. Move the native
            // nozzle, audio and thrust node to the outboard jet pod so the jet
            // still works after the middle pusher comes off.
            var previous = outlet.GetComponent<JetNozzle>();
            var thrust = Read<Transform>(previous, "thrustTransform");
            thrust.SetParent(engine.transform, true);
            thrust.SetPositionAndRotation(root.TransformPoint(Point(25.8f * sign, 23.84f, -1.24f)), root.rotation);
            var nozzle = thrust.gameObject.AddComponent<JetNozzle>();
            foreach (var f in typeof(JetNozzle).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (f.IsPublic || f.IsDefined(typeof(SerializeField), false)) f.SetValue(nozzle, f.GetValue(previous));
            Put(nozzle, "part", engine);
            Put(jet, "nozzles", new[] { nozzle });
            UnityEngine.Object.DestroyImmediate(previous); // private inactive clone only
            // 0.35: the aircraft keeps its own list of nozzles for the engine sound
            var craft = root.GetComponent<Aircraft>();
            Put(craft, "nozzles", craft.GetComponentsInChildren<JetNozzle>(true));
            jet.maxThrust = MaxThrust;
            Put(jet, "maxSpeed", ThrustKnee);
            Put(jet, "throttleRemap", new Vector2(0f, 1f));
            Put(jet, "spoolRate", 490f);
            Put(jet, "fuelConsumptionMin", .075f);
            Put(jet, "fuelConsumptionMax", 1.59f);
            Put(jet, "thrustVectoring", Vector3.zero);
            Put(jet, "vectoringTransforms", Array.Empty<Transform>());
            Put(jet, "damageThreshold", 55f);
            Put(jet, "criticalParts", new[] { engine });
            Put(jet, "altitudeThrust", new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(6000, .75f),
                 new Keyframe(11000, .47f), new Keyframe(14000, .22f), new Keyframe(17000, .01f)));
            // Leave the native haze, exhaust audio and engine failure system in place.
            // Dry jets. TakeoffPower manages the native rating and matching fuel flow.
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

            var source = Read<ParticleSystem>(haze, "system");
            if (source)
            {
                // The paired outlets carry identical haze, but the native force
                // above is applied once, midway between the two outlets.
                source.transform.position = thrust.position - .66f * sign * root.right;
                var twin = UnityEngine.Object.Instantiate(source, thrust, true);
                twin.transform.position = thrust.position + .66f * sign * root.right;
                var pair = thrust.gameObject.AddComponent<PairedHaze>();
                pair.first = source;
                pair.second = twin;
            }
        }

        internal static float Health(UnitPart owner) =>
            owner && !owner.IsDetached() ? Mathf.Clamp01((owner.hitPoints - 20f) / 80f) : 0f;
    }

    public sealed class PairedHaze : MonoBehaviour
    {
        public ParticleSystem first, second;
        void Start() => InvokeRepeating(nameof(Sync), .07f, .1f);
        void Sync()
        {
            if (!first || !second) return;
            if (!first.isPlaying)
            {
                if (second.isPlaying) second.Stop();
                return;
            }
            var p = first.main;
            var q = second.main;
            q.startColor = p.startColor;
            q.startSize = p.startSize;
            q.startSpeed = p.startSpeed;
            q.startLifetime = p.startLifetime;
            var emission = second.emission;
            emission.rateOverTime = first.emission.rateOverTime;
            if (!second.isPlaying) second.Play();
        }
    }
}
