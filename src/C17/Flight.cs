// C-17: masses, fuel, aerodynamic strips, joints, damage limits and handling of the 42 parts (34 of the donor, 8 of ExtraParts).
// The Region and Link tables are the only copy of these numbers. Source/QA/verify_balance.py reads
// them from this file and proves mass, balance, trim, speeds, take-off roll and joint loads.
// Positions are art metres: x right, station aft of the nose tip, h above ground - 4.00, Unity (x, h, 20.60 - station).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace C17
{
    internal static partial class Flight
    {
        internal const float DryKg = 128000f;
        internal const float FuelKg = 82000f;   // all of it in the wing: centre, two inner mains, two outer mains
        internal const float MaxKg = 265350f;   // full payload of 77.5 t goes with 59.8 t of fuel
        const float AreaM2 = 533.46f;           // all strips, high lift in: wing 353.4, tail 78.5, fin 61.0, body and nacelles 40.6
        const float G = 1.5f;                   // fly-by-wire command. The filter adds it to the 1 g of level flight, so full
                                                // stick gives 2.5 g from 150 m/s up; the structure is rated for StructureG
        const float StructureG = 2.5f;
        internal const float LoadPlacard = 2.5f;    // shown limit: what full stick reaches and the links are checked for
        const float Corner = 150f;
        const string Centre = "C17_MassFrame";

        // Static thrust of each of the four F117 engines. EngineRating scales it with speed, the curve below with height.
        internal const float DryThrust = 180000f;
        // Turbojet.maxSpeed at sea level. FlightLimits raises it with height.
        internal const float ThrustKnee = 180f;
        internal static float HeightShare(float height) => FlightLimits.Table(ThrustHeights, ThrustShare, height);
        internal static AnimationCurve AltitudeThrust()
        {
            var curve = new AnimationCurve();
            for (int i = 0; i < ThrustHeights.Length; i++) curve.AddKey(new Keyframe(ThrustHeights[i], ThrustShare[i]));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }
        static readonly float[] ThrustHeights = { 0f, 3000f, 6000f, 9000f, 10700f, 12200f, 14000f, 16000f, 18000f };
        static readonly float[] ThrustShare   = { 1f, .80f, .625f, .475f, .400f, .335f, .255f, .12f, .03f };

        // Own tensors (pitch, yaw, roll) for bodies whose hull says too little about what hangs on them. verify_balance.py
        // prints the ratio of what each one carries and the sideways tyre step.
        static readonly Vector3 HubInertia  = new Vector3(1600000f, 2200000f, 900000f);
        static readonly Vector3 RootInertia = new Vector3(120000f, 200000f, 160000f);   // wingRoot_: carries the outer wing and its engine
        static readonly Vector3 WellInertia = new Vector3(150000f, 80000f, 250000f);    // gearbay_: tyre force 2.3 m below
        static readonly Vector3 TailInertia = new Vector3(260000f, 220000f, 80000f);    // tail: carries fin and tailplane
        static readonly Vector3 FinInertia  = new Vector3(60000f, 50000f, 40000f);      // fin: carries the tailplane on its tip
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
        static readonly string[] WingStrips = { "C17", "wingRoot_", "wing1_", "wing2_", "wingtip_", "wing1_F", "wing2_F", "flap_", "aileron_" };
        // Links that close on their own carrier; every other link closes on the hub (a tree, light parts on their neighbour).
        static readonly string[] LocalLinks = { "nose", "fin", "rudder", "tail_", "elevator_", "intake_", "nozzle_", "engineO_", "intakeO_", "nozzleO_",
            "wing1_", "wing2_", "wingtip_", "wing1_F", "wing2_F", "flap_", "aileron_" };
        static bool OnWing(string key) => Array.IndexOf(WingStrips, key) >= 0;

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "C17")
                throw new InvalidOperationException("C-17 setup requires the private inactive C17 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["C17"];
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
                    // The donor also has tanks in body, wheel wells and outer wing. The C-17 has none there.
                    if (cell && tankKg <= 0f) { UnityEngine.Object.DestroyImmediate(cell); cell = null; }
                    if (!cell && tankKg > 0f) throw new InvalidOperationException("No fuel cell on " + name);
                    if (cell)
                    {
                        Put(cell, "part", p);
                        Put(cell, "fuelCapacity", tankKg);
                        cell.fuelMass = 0;
                        Put(cell, "leakThreshold", 60f);
                        Put(cell, "leakPerHP", 2f);     // the stock heavy bomber; the donor fighter has .2
                        Put(cell, "maxLeakRate", 60f);  // kg/s: a full inner main lasts 400 s
                        fuel += tankKg;
                    }
                    p.SetWingArea(area);
                    planArea += area;
                    p.dragArea = drag;
                    // A part with a body of its own gets the force at its mass centre and the rotated offset as torque. While the
                    // aircraft is one body the force acts at the marker plus the offset, so the marker stands on the mass centre.
                    var lift = Frame("C17_Lift", p.transform);
                    lift.position = com;
                    bool fin = key == "fin" || key == "rudder";
                    bool wing = OnWing(key), tail = key == "tail_" || key == "elevator_";
                    bool trailing = key == "flap_" || key == "aileron_" || key == "wing1_F" || key == "wing2_F";
                    // The frame is not yawed with the leading edge: the area rows are already the effective ones.
                    float bank = fin ? 90f : wing ? Dihedral * sign : tail ? TailDihedral * sign : 0f;
                    float incidence = wing ? WingIncidence : tail ? TailIncidence : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    // 0 wing, 1 slats, flaps and ailerons, 2 stabiliser and elevator, 3 body and nacelles, 4 fin and rudder.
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
                        // A snapped wing comes off in one piece with its outer engine but sheds its slats and flaps, and a lost tail cone takes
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
            //  - all cargo hangs on the hub (Fit.cs), so the hub stands at the middle of a usual load and not at that of the wing box;
            //    its centre tank lies 2.3 m further forward than its mass point, which is .13 m of balance with full tanks;
            //  - the inboard flap has no part, its lift is the high-lift row of wingRoot_;
            //  - elevator_, rudder, aileron_ and fin areas are effectiveness areas (a hinged strip turns the whole panel), not drawn metal.
            // The tailplane rides on the fin. Inner engines hang on wingRoot_, outer ones on wing1_.
            Region("C17",        null,              0,  19.40f,  -0.30f,   17300,   12000,  68.82f,  0.80f,  15.70f);
            Region("fuselage_F", "C17",             0,  11.40f,  -0.20f,   14000,       0,  10.00f,  0.55f,  11.00f);
            Region("cockpit",    "fuselage_F",      0,   4.55f,  -0.20f,    8500,       0,   6.00f,  0.45f,   4.00f);
            Region("nose",       "cockpit",         0,   0.80f,  -0.15f,     400,       0,   1.00f,  0.05f,   0.75f);
            Region("fuselage_R", "C17",             0,  24.90f,   0.10f,    7500,       0,   8.00f,  1.10f,  26.00f);
            Region("wingRoot_",  "C17",         6.60f,  19.45f,   2.00f,    7575,   24500,  68.05f,  0.20f,  18.41f);
            Region("gearbay_",   "C17",         3.70f,  22.19f,  -1.90f,    7300,       0,   2.00f,  0.60f,  21.50f);
            Region("engine_",    "wingRoot_",   7.57f,  13.80f,   0.30f,    3700,       0,   0.60f,  0.24f,  13.80f);
            Region("intake_",    "engine_",     7.57f,  11.25f,   0.08f,     550,       0,   0.80f,  0.14f,  11.25f);
            Region("nozzle_",    "engine_",     7.57f,  15.70f,   0.08f,     650,       0,   0.50f,  0.10f,  15.70f);
            Region("wing1_",     "wingRoot_",  14.20f,  22.55f,   1.50f,    3600,   10500,  28.35f,  0.08f,  21.49f);
            Region("engineO_",   "wing1_",     14.22f,  17.80f,  -0.10f,    3700,       0,   0.60f,  0.24f,  17.80f);
            Region("intakeO_",   "engineO_",   14.22f,  15.26f,  -0.30f,     550,       0,   0.80f,  0.14f,  15.26f);
            Region("nozzleO_",   "engineO_",   14.22f,  19.71f,  -0.30f,     650,       0,   0.50f,  0.10f,  19.71f);
            Region("wing2_",     "wing1_",     20.90f,  25.20f,   1.00f,    1250,       0,  11.67f,  0.05f,  24.71f);
            Region("wingtip_",   "wing2_",     24.55f,  27.00f,   0.90f,     330,       0,   3.50f,  0.03f,  26.72f);
            Region("wing1_F",    "wing1_",     14.30f,  19.50f,   1.55f,     420,       0,   6.00f,  0.01f,  20.40f);
            Region("wing2_F",    "wing2_",     21.00f,  23.25f,   1.00f,     250,       0,   3.20f,  0.01f,  24.00f);
            Region("flap_",      "wing1_",     14.30f,  26.00f,   1.10f,    1250,       0,  13.50f,  0.03f,  23.60f);
            Region("aileron_",   "wing2_",     21.20f,  27.30f,   0.95f,     330,       0,   8.00f,  0.02f,  25.90f);
            Region("tail",       "fuselage_R",      0,  33.60f,   1.40f,    9500,       0,   4.00f,  1.20f,  34.00f);
            Region("fin",        "tail",            0,  43.40f,   7.60f,    2600,       0,  17.00f,  0.03f,  42.00f);
            Region("rudder",     "fin",             0,  48.40f,   8.00f,     550,       0,  44.00f,  0.02f,  43.10f);
            Region("tail_",      "fin",         4.40f,  49.00f,  11.53f,    1300,       0,  20.75f,  0.06f,  48.00f);
            Region("elevator_",  "tail_",       5.00f,  51.00f,  11.52f,     420,       0,  18.50f,  0.02f,  49.20f);

            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f || Mathf.Abs(planArea - AreaM2) > .01f)
                throw new InvalidOperationException($"C-17 mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{planArea})");
            // The remaining tanks must not point at the ones that went.
            foreach (var cell in a.GetComponentsInChildren<FuelTank>(true))
                Put(cell, "connectedTanks", Read<FuelTank[]>(cell, "connectedTanks").Where(t => t).ToArray());
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                // km/h: 50 m/s with flaps at 180 t, M .825 at 7.6 km.
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 180f,
                // The game prints maneuverability as the load limit. G is the pull on top of level flight.
                maneuverability = LoadPlacard, maxSpeed = 895f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            RemoveDonorActuators(parts);
            FuelSystem.Install(a, parts, Centre);
            Propulsion(root, parts);
            Surfaces(root, -1, "L", parts);
            Surfaces(root, 1, "R", parts);
            InstallSpoilers(a, parts);
            FlightLimits.Install(a);
            EngineRating.Install(a);
            Reversers.Install(a);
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
                case "nose":       return new Vector2(66000f, 66000f);
                case "cockpit":    return new Vector2(870000f, 1700000f);
                case "fuselage_F": return new Vector2(1100000f, 2300000f);
                case "fuselage_R": return new Vector2(750000f, 1500000f);
                case "tail":       return new Vector2(2200000f, 15000000f);
                case "fin":        return new Vector2(1400000f, 4200000f);
                case "rudder":     return new Vector2(3000000f, 16000000f);
                case "engineO_":   return new Vector2(570000f, 570000f);
                case "intakeO_":   return new Vector2(91000f, 91000f);
                case "nozzleO_":   return new Vector2(110000f, 110000f);
                case "wingRoot_":  return new Vector2(3200000f, 25000000f);
                case "gearbay_":   return new Vector2(6200000f, 12000000f);
                case "engine_":    return new Vector2(490000f, 980000f);
                case "intake_":    return new Vector2(91000f, 91000f);
                case "nozzle_":    return new Vector2(110000f, 110000f);
                case "wing1_":     return new Vector2(2100000f, 8700000f);
                case "wing2_":     return new Vector2(1100000f, 1100000f);
                case "wingtip_":   return new Vector2(150000f, 150000f);
                case "wing1_F":    return new Vector2(790000f, 790000f);
                case "wing2_F":    return new Vector2(310000f, 310000f);
                case "flap_":      return new Vector2(1700000f, 4100000f);
                case "aileron_":   return new Vector2(570000f, 800000f);
                case "tail_":      return new Vector2(900000f, 910000f);
                case "elevator_":  return new Vector2(800000f, 1400000f);
            }
            throw new KeyNotFoundException("C-17 part without a link rating: " + key);
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
            bool core = key == "C17" || key == "fuselage_F" || key == "fuselage_R";
            bool hard = key == "gearbay_" || Engine(key);
            foreach (var j in p.Joints)
            {
                if (key == "C17") throw new InvalidOperationException("The hub carries, it is not carried");
                var rating = Link(key);
                j.anchor = null;
                j.solverIterations = RigidLink;
                j.breakForce = rating.x * .1f;
                j.breakTorque = rating.y * .1f;
            }
            if (key == "C17") p.Joints = Array.Empty<PartJoint>();
            Put(p, "criticalPart", key == "C17");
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
                case "C17": case "fuselage_F": case "fuselage_R":      return new[] { 12f, 60f, 14f, 5f, -35f, -100f };
                case "cockpit":                                         return new[] { 15f, 60f,  8f, 5f, -60f, -165f };   // armoured seats and floor
                case "wingRoot_": case "wing1_": case "wing2_":         return new[] { 10f, 55f,  6f, 5f,   0f,  -60f };
                case "gearbay_":                                        return new[] { 10f, 55f,  6f, 5f, -35f,  -60f };   // wing armour, strength of the centre body
                case "tail": case "tail_": case "fin":                  return new[] { 10f, 50f,  5f, 4f,   0f,  -60f };
                case "engine_": case "intake_": case "nozzle_":
                case "engineO_": case "intakeO_": case "nozzleO_":      return new[] { 12f, 20f,  5f, 5f,   0f,  -60f };
                case "nose":                                            return new[] { 10f, 35f,  3f, 2.5f, 0f,  -60f };   // radome
                default:                                                return new[] { 10f, 35f,  3f, 2.5f, 0f,  -22f };   // slats, flap_, aileron_, wingtip_, elevator_, rudder
            }
        }

        // SetComplexPhysics gives every part a body and resets the root mass centre. As one body (AI aircraft far from the camera) the
        // game sums mass, centre and inertia from the parts itself. Never write the centre of one part onto that common body.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "C17" || a.partLookup == null || a.simplePhysics) return;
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

        // The game has no downwash. The fixed nose-down setting of the tail strips stands for its mean value, which is small behind a
        // T-tail; it was chosen for the elevator range in trimmed flight (verify_balance.py), not measured.
        // The drawn wing hangs down by 4.5 degrees. A high wing on a round body works like about as much dihedral, and the game does not
        // know that either, so the strips lie flat.
        internal const float WingIncidence = 3.0f, TailIncidence = -0.8f, Dihedral = 0f, TailDihedral = -2.3f;

        // Native AeroJob samples a chart every 2.8125 degrees. The profiles are written at those nodes in radians.
        // Past the stall the wing and tail hold a plateau like the stock large aircraft (1.0 to 1.05 from 23 to 45
        // degrees) and the body carries less, so that a stalled aircraft pitches down (verify_balance.py).
        // slope, peak lift, attached limit, separated limit, profile drag, induced drag factor, separated lift
        static readonly float[][] Profiles =
        {
            new[] { 5.00f, 1.50f, .300f, .510f, .0072f, .044f, 1.05f },    // 0 wing
            new[] { 4.60f, 1.60f, .360f, .600f, .0095f, .085f, 1.05f },    // 1 slat, flap, aileron: high induced factor = drag of the blown flaps
            new[] { 2.60f, 1.25f, .460f, .760f, .0080f, .060f, 1.00f },    // 2 stabiliser and elevator, slope lowered for the downwash that the game does not have
            new[] { 1.60f,  .60f, .500f, .850f, .0060f, .200f,  .70f },    // 3 body and nacelles
            new[] { 3.90f, 1.95f, .520f, .870f, .0075f, .090f, 1.00f },    // 4 fin and rudder: tailplane on top as an end plate, rudder with two hinges
        };
        static readonly string[] ProfileNames = { "C17_Wing", "C17_Trailing", "C17_Tail", "C17_Body", "C17_Fin" };
        static Airfoil Polar(int kind)
        {
            var v = Profiles[kind];
            var lift = new Keyframe[129];
            var drag = new Keyframe[129];
            for (int i = 0; i < lift.Length; i++)
            {
                float a = (i - 64) * .04908734f;
                float rise = v[0] * a / v[1];
                float attached = v[1] * rise / Mathf.Pow(1f + Mathf.Pow(Mathf.Abs(rise), 6), 1f / 6f);
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(v[2], v[3], Mathf.Abs(a)));
                float cd = v[4] + v[5] * attached * attached;
                lift[i] = new Keyframe(a, Mathf.Lerp(attached, v[6] * Mathf.Sin(2f * a), blend));
                drag[i] = new Keyframe(a, Mathf.Lerp(cd, .018f + 1.28f * Mathf.Pow(Mathf.Sin(a), 2), blend));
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
            param.takeoffDistance = 1600f;
            param.takeoffSpeed = 72f;           // at MaxKg, scaled the same way
            param.approachSpeed = 66f;
            param.landingSpeed = 70.7f;         // at MaxKg; the AI scales it with sqrt(mass / maxWeight) = 58.2 at 180 t
            param.shortLandingSpeed = 68f;
            param.turningRadius = 3300f;
            param.groundTurningRadius = 30f;
            param.cruiseThrottle = .55f;
            param.minimumRadarAlt = 260f;
            param.DefaultFuelLevel = .60f;
            param.levelBias = .3f;
            param.verticalLanding = false;
            param.maxSpeed = 255f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .15f);
            // Below the corner speed the filter subtracts the roll rate from half the maximum, so a low maximum makes the roll very slow.
            Put(fbw, "maxRollAngularVel", .90f);
            Put(fbw, "takeoffSpeed", 50f);
            Put(fbw, "rollTightness", 3.0f);
            Put(fbw, "rollTrimRate", .014f);
            Put(fbw, "yawTightness", 1.06f);
            Put(fbw, "alphaLimiter", 9.5f);     // body angle; the wing stalls at about 13
            Put(fbw, "alphaLimiterStrength", .25f);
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

        const float AiBank = 30f;
        static void LimitBank(AutopilotPlane __instance, ref float bankAllowed)
        {
            var a = __instance.aircraft;
            if (!a || !a.definition || a.definition.jsonKey != "C17" || !a.LocalSim || a.Player != null) return;
            // Tighter limits from the runway and landing states stay. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, AiBank);
        }
    }
}
