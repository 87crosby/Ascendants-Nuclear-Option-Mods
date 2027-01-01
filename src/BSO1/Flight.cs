// BSO-1: masses, fuel, aerodynamic strips, joints, damage limits and handling of the 42 parts (34 of the donor, 8 of ExtraParts).
// The Region and Link tables are the only copy of these numbers. Source/QA/verify_balance.py reads
// them from this file and proves mass, balance, trim, speeds, take-off roll and joint loads.
// Positions are art metres: x right, station aft of the nose tip, h = height above ground - 4.60, Unity (x, h, 37.60 - station).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace BSO1
{
    internal static partial class Flight
    {
        internal const float DryKg = 76000f;    // with crew, gear, launchers of the bays and unusable fuel
        internal const float FuelKg = 70000f;   // wing 46 t, body cells 18 t, trim tank in the tail cone 6 t
        internal const float MaxKg = 168000f;
        const float AreaM2 = 548.50f;           // all strips, high lift in: wing 431.0, tail 40.6, fin 38.0, body and nacelles 42.3
        internal const float WingM2 = 431f;     // drawn wing, reference of the coefficients
        // Fly-by-wire command. The filter adds it to the 1 g of level flight. FlightLimits moves it with the mass: 2.5 g heavy, 3 g light.
        const float G = 1.5f;
        internal const float LightG = 2.0f, LightKg = 105000f, HeavyKg = 145000f;
        /// <summary>Command on top of 1 g at a mass.</summary>
        internal static float PullLimit(float kg) => Mathf.Lerp(LightG, G, Mathf.InverseLerp(LightKg, HeavyKg, kg));
        const float StructureG = 2.5f;          // the AI plans with this one at every weight
        const float Corner = 190f;
        const string Centre = "BSO1_MassFrame";

        // Static thrust of each of the four engines, no afterburner. EngineRating scales it with speed, the curve below with height.
        internal const float DryThrust = 178000f;
        // Turbojet.maxSpeed at sea level. FlightLimits raises it with height.
        internal const float ThrustKnee = 285f;
        internal static float HeightShare(float height) => FlightLimits.Table(ThrustHeights, ThrustShare, height);
        internal static AnimationCurve AltitudeThrust()
        {
            var curve = new AnimationCurve();
            for (int i = 0; i < ThrustHeights.Length; i++) curve.AddKey(new Keyframe(ThrustHeights[i], ThrustShare[i]));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }
        static readonly float[] ThrustHeights = { 0f, 3000f, 6000f, 9000f, 11000f, 13000f, 15000f, 18000f, 20000f, 22000f };
        static readonly float[] ThrustShare   = { 1f, .79f, .62f, .47f, .385f, .285f, .208f, .130f, .095f, .055f };

        // Own tensors (pitch, yaw, roll) for bodies whose hull says too little about what hangs on them. verify_balance.py
        // prints the ratio of what each one carries and the sideways tyre step.
        static readonly Vector3 HubInertia  = new Vector3(900000f, 1100000f, 350000f);
        static readonly Vector3 RootInertia = new Vector3(150000f, 200000f, 80000f);    // wingRoot_: carries the outer wing and its engines
        static readonly Vector3 WellInertia = new Vector3(110000f, 60000f, 175000f);    // gearbay_: tyre force 4 m below
        static readonly Vector3 TailInertia = new Vector3(70000f, 70000f, 20000f);      // tail: carries fin and tailplane
        static readonly Vector3 FinInertia  = new Vector3(14000f, 14000f, 6000f);       // fin: carries the rudder
        internal const int PositionPasses = 128, VelocityPasses = 8;
        // CreateJoints makes a rigid joint below 20 passes and a sprung hinge from there on. SetSolver gives the bodies their real number.
        const int RigidLink = 6;
        static void SetSolver(Rigidbody body)
        {
            body.solverIterations = PositionPasses;
            body.solverVelocityIterations = VelocityPasses;
        }

        internal static Vector3 Point(float x, float station, float h) => new Vector3(x, h, Rig.Datum - station);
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
        // Every strip that stands for wing: wing incidence, and dihedral on the two sides. The hub strip is the wing through the body.
        static readonly string[] WingStrips = { "BSO1", "wingRoot_", "wing1_", "wing2_", "wingtip_", "wing1_F", "wing2_F", "flap_", "aileron_" };
        // Links that close on their own carrier; every other link closes on the hub (a tree, light parts on their neighbour).
        static readonly string[] LocalLinks = { "nose", "fin", "rudder", "tail_", "elevator_", "intake_", "nozzle_", "engineO_", "intakeO_", "nozzleO_",
            "wing1_", "wing2_", "wingtip_", "wing1_F", "wing2_F", "flap_", "aileron_" };
        static bool OnWing(string key) => Array.IndexOf(WingStrips, key) >= 0;

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "BSO1")
                throw new InvalidOperationException("BSO-1 setup requires the private inactive BSO1 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["BSO1"];
            float dry = 0, fuel = 0, planArea = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Read<GameObject[]>(parts["intake_L"], "disintegrationEffects");
            var medium = Read<GameObject[]>(parts["fuselage_F"], "disintegrationEffects");
            // The donor hangs tails on engines and wings on the wheel wells. Start from a flat list, so
            // that no carrier is still a child of the part it is about to carry.
            foreach (var p in parts.Values) if (p != main) p.transform.SetParent(root, true);

            void Region(string key, string support, float x, float station, float h, float kg, float tankKg,
                        float area, float drag, float liftStation)
            {
                void Build(string name, int sign)
                {
                    var p = (AeroPart)parts[name];
                    if (p.parentUnit != a || !assigned.Add(p))
                        throw new InvalidOperationException("Unexpected attachment " + name);
                    if (p.transform.localRotation != Quaternion.identity || p.transform.lossyScale != Vector3.one)
                        throw new InvalidOperationException("Part axes are not level: " + name);
                    var com = root.TransformPoint(Point(sign * x, station, h));
                    if (p != main) PlacePart(p.transform, com);
                    // For the body of the part and for the sum of all parts while the game flies the aircraft as one body.
                    var centre = Frame(Centre, p.transform);
                    centre.position = com;
                    p.mass = kg;
                    dry += kg;
                    Put(p, "centerOfMass", centre);
                    Put(p, "baseMass", 0f);
                    var cell = p.GetComponent<FuelTank>();
                    // The donor also has tanks in the wheel wells and the outer wing, and none in its tail cone.
                    if (cell && tankKg <= 0f) { UnityEngine.Object.DestroyImmediate(cell); cell = null; }
                    if (!cell && tankKg > 0f) cell = Twin(parts["fuselage_R"].GetComponent<FuelTank>(), p.gameObject);
                    if (cell)
                    {
                        Put(cell, "part", p);
                        Put(cell, "fuelCapacity", tankKg);
                        cell.fuelMass = 0;
                        Put(cell, "leakThreshold", 60f);
                        Put(cell, "leakPerHP", 2f);     // as the stock heavy bomber; the donor fighter has .2
                        Put(cell, "maxLeakRate", 60f);  // kg/s: a full wing tank lasts five minutes
                        fuel += tankKg;
                    }
                    p.SetWingArea(area);
                    planArea += area;
                    p.dragArea = drag;
                    // A part with a body of its own gets the force at its mass centre and the rotated offset as torque. While the
                    // aircraft is one body the force acts at the marker plus the offset, so the marker stands on the mass centre.
                    var lift = Frame("BSO1_Lift", p.transform);
                    lift.position = com;
                    bool fin = key == "fin" || key == "rudder";
                    bool wing = OnWing(key) || key == "fuselage_R", tail = key == "tail_" || key == "elevator_";
                    bool trailing = key == "flap_" || key == "aileron_" || key == "wing1_F" || key == "wing2_F";
                    // The frame is not yawed with the leading edge: the area rows are already the effective ones.
                    float bank = fin ? 90f : wing ? Dihedral * sign : tail ? TailDihedral * sign : 0f;
                    float incidence = wing ? WingIncidence : tail ? TailIncidence : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    // 0 wing, 1 leading edge, flaps and elevons, 2 stabiliser and elevator, 3 body and nacelles, 4 fin and rudder.
                    Put(p, "airfoil", fin ? 4 : tail ? 2 : wing && trailing ? 1 : wing ? 0 : 3);
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(root.TransformPoint(Point(sign * x, liftStation, h)) - com));
                    if (support != null)
                    {
                        var parent = parts[support.EndsWith("_", StringComparison.Ordinal)
                            ? support + (sign < 0 ? "L" : "R") : support];
                        // The transform parent is the damage carrier: a lost carrier takes its children.
                        p.transform.SetParent(parent.transform, true);
                        if (p.Joints.Length == 0) throw new InvalidOperationException("No link on " + name);
                        var link = p.Joints[0];
                        link.connectedPart = Array.IndexOf(LocalLinks, key) >= 0 ? parent : main;
                        // A snapped wing comes off in one piece with its outer engine but sheds its leading edges and flaps, and a lost tail cone takes
                        // fin and tailplane along. Only links that close on their own carrier may stay: one that closes on the hub (tail,
                        // engine_, cockpit) would hold its part in the air behind a carrier that is gone.
                        bool keeps = key == "wing1_" || key == "wing2_" || key == "wingtip_" || key == "engineO_" || key == "fin" || key == "tail_";
                        link.tensor = keeps ? null : parent;
                        p.Joints = new[] { link };
                    }
                    SetStructure(p, key, small, medium);
                }
                if (x > 0) { Build(key + "L", -1); Build(key + "R", 1); }
                else Build(key, 0);
            }

            // Owner, carrier, x, station, height, dry kg, fuel kg, m^2, drag, lift station.
            // Paired owner rows are per side. A carrier stands before what it carries.
            // Each row belongs to the piece the art draws between the seams of shape.py; verify_balance.py compares the two.
            // Where a part holds structure and fuel at different places, its one mass point is the mean at the usual load.
            // Compromises (Design/lanes/flight.md):
            //  - every store hangs on the hub (Fit.cs), so the hub stands at the balance point and a full or empty bay does not move it;
            //  - together the wing rows lift at 0.43 of the mean chord: a slender wing carries its lift where its span grows, not at the quarter chord;
            //  - inboard flap, middle elevon and inner leading edge have no part, their lift is in the rows of wingRoot_, aileron_ and wing1_F;
            //  - elevator_, rudder and aileron_ areas are effectiveness areas (a hinged strip turns the whole panel), not drawn metal.
            // Inner engines hang on wingRoot_, outer ones on wing1_. The hub strip is the wing through the body and its long root ahead of the box.
            Region("BSO1",        null,     0, 37.10f,  0.10f,   9310,  5000, 71.40f, 0.35f, 30.40f);
            Region("fuselage_F", "BSO1",     0, 20.90f,  0.90f,   7200,  9500,  7.00f, 0.30f, 19.50f);
            Region("cockpit",    "fuselage_F",     0, 10.60f,  0.90f,   6300,     0,  6.00f, 0.25f,  9.50f);
            Region("nose",       "cockpit",     0,  2.60f,  1.30f,    450,     0,  1.50f, 0.05f,  2.50f);
            Region("fuselage_R", "BSO1",     0, 45.80f,  0.50f,   5800,  3500, 10.00f, 0.30f, 46.00f);
            Region("wingRoot_",  "BSO1", 4.40f, 36.40f, -0.30f,   5300, 18500,121.90f, 0.15f, 35.25f);
            Region("gearbay_",   "wingRoot_", 2.90f, 38.60f, -0.70f,   4700,     0,  2.00f, 0.15f, 38.50f);
            Region("engine_",    "wingRoot_", 5.59f, 41.40f, -2.40f,   2450,     0,  0.80f, 0.14f, 41.40f);
            Region("intake_",    "engine_", 5.59f, 38.50f, -2.50f,    350,     0,  0.60f, 0.08f, 38.50f);
            Region("nozzle_",    "engine_", 5.59f, 45.40f, -2.50f,    600,     0,  0.50f, 0.09f, 45.40f);
            Region("wing1_",     "wingRoot_", 10.05f, 42.40f, -0.50f,   1350,  4500, 26.80f, 0.03f, 42.00f);
            Region("engineO_",   "wing1_", 9.48f, 42.60f, -1.90f,   2450,     0,  0.80f, 0.14f, 42.60f);
            Region("intakeO_",   "engineO_", 9.48f, 39.70f, -2.00f,    350,     0,  0.60f, 0.08f, 39.70f);
            Region("nozzleO_",   "engineO_", 9.48f, 46.60f, -2.00f,    600,     0,  0.50f, 0.09f, 46.60f);
            Region("wing2_",     "wing1_", 13.20f, 45.60f, -0.63f,    620,     0,  7.00f, 0.02f, 44.40f);
            Region("wingtip_",   "wing2_", 15.50f, 47.80f, -0.74f,    160,     0,  4.00f, 0.01f, 47.70f);
            Region("wing1_F",    "wing1_", 10.18f, 38.60f, -0.48f,    220,     0,  4.00f, 0.01f, 41.30f);
            Region("wing2_F",    "wing2_",     13.40f,  43.40f,  -0.63f,     150,       0,   2.00f,  0.01f,  44.00f);
            Region("flap_",      "wingRoot_", 7.50f, 45.40f, -0.40f,    600,     0,  6.00f, 0.01f, 43.50f);
            Region("aileron_",   "wing2_", 13.45f, 47.80f, -0.62f,    230,     0,  8.00f, 0.01f, 46.80f);
            Region("tail",       "fuselage_R",     0, 54.60f,  0.80f,   3900,  6000,  3.00f, 0.30f, 55.00f);
            Region("fin",        "tail",     0, 52.60f,  3.60f,   1000,     0, 17.00f, 0.02f, 51.60f);
            Region("rudder",     "fin",     0, 57.60f,  3.90f,    300,     0, 21.00f, 0.01f, 53.60f);
            Region("tail_",      "tail", 2.60f, 56.90f,  0.58f,    560,     0,  9.30f, 0.02f, 55.60f);
            Region("elevator_",  "tail_", 2.90f, 59.00f,  0.56f,    180,     0, 11.00f, 0.01f, 56.60f);

            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f || Mathf.Abs(planArea - AreaM2) > .01f)
                throw new InvalidOperationException($"BSO-1 mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{planArea})");
            // The remaining tanks must not point at the ones that went. The trim tank is a copy of a body cell with its valves shut.
            foreach (var cell in a.GetComponentsInChildren<FuelTank>(true))
                Put(cell, "connectedTanks", Read<FuelTank[]>(cell, "connectedTanks").Where(t => t).ToArray());
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                // km/h: slowest level flight at 105 t, Mach 1.7 at 18 km.
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 225f,
                // The game prints maneuverability as the load limit. G is the pull on top of level flight.
                maneuverability = 1f + LightG, maxSpeed = 1775f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            RemoveDonorActuators(parts);
            FuelSystem.Install(a, parts, Centre);
            Propulsion(root, parts);
            Surfaces(root, -1, "L", parts);
            Surfaces(root, 1, "R", parts);
            InstallSpoilers(a, parts);
            CompressibleFlow.Install(a, parts);
            FlightLimits.Install(a);
            EngineRating.Install(a);
            Gear(a, parts);
            PlaceTipTrails(a, parts);
            PlaceEffects(a, parts);
        }

        // Break force (N) and break torque (N m) of each link in newtons. CreateJoints multiplies the
        // published fields by ten, so they are stored at a tenth. verify_balance.py holds every row to
        // 1.75 to 4 times the worst case of its load table.
        static Vector2 Link(string key)
        {
            switch (key)
            {
                case "nose":       return new Vector2(74000f, 74000f);
                case "cockpit":    return new Vector2(640000f, 3900000f);
                case "fuselage_F": return new Vector2(1100000f, 2200000f);
                case "fuselage_R": return new Vector2(730000f, 1500000f);
                case "tail":       return new Vector2(1100000f, 2500000f);
                case "fin":        return new Vector2(1350000f, 1380000f);
                case "rudder":     return new Vector2(1200000f, 4800000f);
                case "engineO_":   return new Vector2(490000f, 490000f);
                case "intakeO_":   return new Vector2(58000f, 58000f);
                case "nozzleO_":   return new Vector2(99000f, 99000f);
                case "wingRoot_":  return new Vector2(2200000f, 8200000f);
                case "gearbay_":   return new Vector2(3900000f, 9400000f);
                case "engine_":    return new Vector2(460000f, 920000f);
                case "intake_":    return new Vector2(58000f, 58000f);
                case "nozzle_":    return new Vector2(99000f, 99000f);
                case "wing1_":     return new Vector2(900000f, 3100000f);
                case "wing2_":     return new Vector2(650000f, 650000f);
                case "wingtip_":   return new Vector2(93000f, 93000f);
                case "wing1_F":    return new Vector2(270000f, 720000f);
                case "wing2_F":    return new Vector2(130000f, 130000f);
                case "flap_":      return new Vector2(490000f, 940000f);
                case "aileron_":   return new Vector2(550000f, 580000f);
                case "tail_":      return new Vector2(490000f, 640000f);
                case "elevator_":  return new Vector2(580000f, 1400000f);
            }
            throw new KeyNotFoundException("BSO-1 part without a link rating: " + key);
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
            bool core = key == "BSO1" || key == "fuselage_F" || key == "fuselage_R";
            bool hard = key == "gearbay_" || Engine(key);
            foreach (var j in p.Joints)
            {
                if (key == "BSO1") throw new InvalidOperationException("The hub carries, it is not carried");
                var rating = Link(key);
                j.anchor = null;
                j.solverIterations = RigidLink;
                j.breakForce = rating.x * .1f;
                j.breakTorque = rating.y * .1f;
            }
            if (key == "BSO1") p.Joints = Array.Empty<PartJoint>();
            Put(p, "criticalPart", key == "BSO1");
            // Joint strength falls linearly from hp 100 to zero at the structural threshold. Below the
            // integrity threshold the part itself breaks up into debris.
            var armour = Armour(key);
            Put(p, "structuralThreshold", armour[4]);
            Put(p, "integrityThreshold", armour[5]);
            // m/s2 of the contact step since 0.35, before that g: a jolt of 2 m/s ends a part. The donor has a threshold on these parts
            // only. Nose, cockpit, wings, tail and control surfaces stand at 0 there and here: a touch does not wear them, the joints decide.
            Put(p, "impactDamage", new ImpactDamage { threshold = core ? 35f : hard ? 24f : 0f, multiplier = 1f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 600 ? small : medium);
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = armour[0], blastArmor = armour[1], pierceTolerance = armour[2], blastTolerance = armour[3],
                fireArmor = 0f, fireTolerance = 1f, overpressureLimit = 5f
            });
        }
        static bool Engine(string key) => key.StartsWith("engine", StringComparison.Ordinal) || key.StartsWith("intake", StringComparison.Ordinal) || key.StartsWith("nozzle", StringComparison.Ordinal);
        // Damage at 100 hit points per part: pierceArmor, blastArmor, pierceTolerance, blastTolerance,
        // structuralThreshold, integrityThreshold.
        static float[] Armour(string key)
        {
            switch (key)
            {
                case "BSO1": case "fuselage_F": case "fuselage_R":      return new[] { 12f, 60f, 14f, 5f, -35f, -100f };
                case "cockpit":                                         return new[] { 15f, 60f,  8f, 5f, -60f, -165f };   // armoured seats and floor
                case "wingRoot_": case "wing1_": case "wing2_":         return new[] { 10f, 55f,  6f, 5f,   0f,  -60f };
                case "gearbay_":                                        return new[] { 10f, 55f,  6f, 5f, -35f,  -60f };   // wing armour, strength of the centre body
                case "tail": case "tail_": case "fin":                  return new[] { 10f, 50f,  5f, 4f,   0f,  -60f };
                case "engine_": case "intake_": case "nozzle_":
                case "engineO_": case "intakeO_": case "nozzleO_":      return new[] { 12f, 20f,  5f, 5f,   0f,  -60f };
                case "nose":                                            return new[] { 10f, 35f,  3f, 2.5f, 0f,  -60f };   // radome
                default:                                                return new[] { 10f, 35f,  3f, 2.5f, 0f,  -22f };   // wing1_F, wing2_F, flap_, aileron_, wingtip_, elevator_, rudder
            }
        }

        // SetComplexPhysics gives every part a body and resets the root mass centre. As one body (AI aircraft far from the camera) the
        // game sums mass, centre and inertia from the parts itself. Never write the centre of one part onto that common body.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "BSO1" || a.partLookup == null || a.simplePhysics) return;
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached() || !p.rb || p.rb.gameObject != p.gameObject) continue;
                var t = p.transform.Find(Centre);
                if (!t) continue;
                p.rb.centerOfMass = t.localPosition;
                SetSolver(p.rb);
                bool inner = p.name.StartsWith("wingRoot_", StringComparison.Ordinal);
                bool well = p.name.StartsWith("gearbay_", StringComparison.Ordinal);
                if (inner || well || p.name == "tail" || p.name == "fin")
                {
                    p.rb.inertiaTensorRotation = Quaternion.identity;
                    p.rb.inertiaTensor = inner ? RootInertia : well ? WellInertia : p.name == "fin" ? FinInertia : TailInertia;
                }
            }
            if (!a.rb) return;
            // The centre-section hull alone is too compliant as a joint hub.
            SetSolver(a.rb);
            a.rb.inertiaTensorRotation = Quaternion.identity;
            a.rb.inertiaTensor = HubInertia;
        }

        // The game has no downwash: the slope of the tail profile is lowered for it. Wing: mean of the drawn twist. Tailplane: set flat, the
        // servo trims it.
        internal const float WingIncidence = .5f, TailIncidence = 0f, Dihedral = 0f, TailDihedral = -2.6f;

        // Native AeroJob samples a chart every 2.8125 degrees. The profiles are written at those nodes in radians.
        // Lift of a slender wing with sharp leading edges: potential part Kp sin a cos2 a plus vortex part Kv cos a sin2 a. It has no stall
        // that a pilot would feel: the lift goes on rising to 24 degrees, the drag rises much faster.
        // Kp, Kv, peak lift, attached limit, separated limit, profile drag, drag due to lift at small and at large angle (x lift squared), separated lift
        static readonly float[][] Profiles =
        {
            new[] { 2.32f, 2.05f, 1.27f, .420f, .640f, .0044f, .165f, .235f, 1.00f },    // 0 wing
            new[] { 2.32f, 2.05f, 1.27f, .420f, .640f, .0044f, .165f, .235f, 1.00f },    // 1 leading edge, flap, elevon
            new[] { 1.75f,  .90f, 1.05f, .480f, .760f, .0055f, .200f, .260f,  .95f },    // 2 tailplane and elevator, slope lowered for the downwash
            new[] { 1.20f, 1.00f,  .70f, .500f, .850f, .0060f, .300f, .300f,  .75f },    // 3 body and nacelles
            new[] { 2.60f,  .60f, 1.20f, .520f, .870f, .0050f, .150f, .200f, 1.00f },    // 4 fin and rudder: the body below works as an end plate
        };
        static readonly string[] ProfileNames = { "BSO1_Wing", "BSO1_Trailing", "BSO1_Tail", "BSO1_Body", "BSO1_Fin" };
        const float VortexFrom = .10f, VortexFull = .24f;       // rad: the leading edge vortex takes over from the suction of the nose
        static Airfoil Polar(int kind)
        {
            var v = Profiles[kind];
            var lift = new Keyframe[129];
            var drag = new Keyframe[129];
            for (int i = 0; i < lift.Length; i++)
            {
                float a = (i - 64) * .04908734f, sin = Mathf.Sin(a), cos = Mathf.Cos(a);
                float rise = (v[0] * sin * cos * cos + v[1] * cos * sin * Mathf.Abs(sin)) / v[2];
                float attached = v[2] * rise / Mathf.Pow(1f + Mathf.Pow(Mathf.Abs(rise), 6), 1f / 6f);
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(v[3], v[4], Mathf.Abs(a)));
                float due = Mathf.Lerp(v[6], v[7], Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(VortexFrom, VortexFull, Mathf.Abs(a))));
                lift[i] = new Keyframe(a, Mathf.Lerp(attached, v[8] * Mathf.Sin(2f * a), blend));
                drag[i] = new Keyframe(a, Mathf.Lerp(v[5] + due * attached * attached, .018f + 1.28f * sin * sin, blend));
            }
            return new Airfoil { name = ProfileNames[kind],
                                 liftCoef = new AnimationCurve(lift), dragCoef = new AnimationCurve(drag) };
        }

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(0), Polar(1), Polar(2), Polar(3), Polar(4) };
            param.aircraftGLimit = StructureG;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 1950f;      // the AI and the runway overlay look for this length; most maps end at 2,000 to 2,400 m
            param.takeoffSpeed = 97f;            // at MaxKg, scaled the same way
            param.approachSpeed = 100f;
            param.landingSpeed = 100f;          // at MaxKg; the AI scales it with sqrt(mass / maxWeight) = 79 at 105 t
            param.shortLandingSpeed = 96f;
            param.turningRadius = 4200f;
            param.groundTurningRadius = 34f;
            param.cruiseThrottle = .80f;
            param.minimumRadarAlt = 260f;
            param.DefaultFuelLevel = .60f;
            param.levelBias = .3f;
            param.verticalLanding = false;
            param.maxSpeed = 493f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .20f);
            // Below the corner speed the filter subtracts the roll rate from half the maximum, so a low maximum makes the roll very slow.
            Put(fbw, "maxRollAngularVel", 1.10f);
            Put(fbw, "takeoffSpeed", 70f);
            Put(fbw, "rollTightness", 2.0f);
            Put(fbw, "rollTrimRate", .014f);
            Put(fbw, "yawTightness", 1.06f);
            Put(fbw, "alphaLimiter", 14f);      // body angle: 5 degrees over the approach, half way to the end of the vortex lift
            Put(fbw, "alphaLimiterStrength", .20f);
            Put(fbw, "pFactorFast", 10f);
            Put(fbw, "dFactorFast", 2.5f);
            var auto = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(auto, "bankLimit", 135f);       // the donor fighter may roll inverted
            var controller = Read<object>(auto, "forwardFlightController");
            Put(controller, "referenceAirspeed", Corner);
            Put(controller, "yawFlightPID", new PIDFactors(.026f, .002f, 0f));
            Put(controller, "rollFlightPID", new PIDFactors(.028f, .001f, .012f));
        }

        internal static void InstallAiGuard(Harmony harmony)
        {
            var method = AccessTools.DeclaredMethod(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim));
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(Flight), nameof(LimitBank)));
            AiApproach.Install(harmony);
        }

        const float AiBank = 40f;
        static void LimitBank(AutopilotPlane __instance, ref float bankAllowed)
        {
            var a = __instance.aircraft;
            if (!a || !a.definition || a.definition.jsonKey != "BSO1" || !a.LocalSim || a.Player != null) return;
            // Tighter limits from the runway and landing states stay. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, AiBank);
        }
    }
}
