// An-225: masses, fuel, aerodynamic strips, joints, damage limits and handling of all 50 parts (34 of the donor, 16 of ExtraParts).
// The Region and Link tables are the only copy of these numbers. Source/QA/verify_balance.py reads
// them from this file and proves mass, balance, trim, speeds, take-off roll and joint loads.
// Positions are art metres: x right, station aft of the nose tip, h above ground - 5.00, Unity (x, h, 37.00 - station).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AN225
{
    internal static partial class Flight
    {
        internal const float DryKg = 285000f;
        internal const float FuelKg = 300000f;
        internal const float MaxKg = 640000f;    // full fuel leaves 55 t for cargo, 250 t of cargo leave 105 t of fuel
        const float AreaM2 = 1383.18f;           // all strips: wing 905, tailplane 247, fins 140.6, body and nacelles 90.6
        const float G = 1.3f;                   // fly-by-wire command. The filter adds it to the 1 g of level flight, so full
                                                // stick gives 2.3 g from 140 m/s up; the structure is rated for StructureG
        const float StructureG = 2.3f;
        internal const float LoadPlacard = 2.3f;    // shown limit: what full stick reaches and the links are checked for
        const float Corner = 140f;
        const string Centre = "AN225_MassFrame";

        // Static thrust of each of the six engines. EngineRating scales it with speed, the curve below with height.
        internal const float DryThrust = 229500f;
        // Turbojet.maxSpeed at sea level. FlightLimits raises it with height.
        internal const float ThrustKnee = 165f;
        internal static float HeightShare(float height) => FlightLimits.Table(ThrustHeights, ThrustShare, height);
        internal static AnimationCurve AltitudeThrust()
        {
            var curve = new AnimationCurve();
            for (int i = 0; i < ThrustHeights.Length; i++) curve.AddKey(new Keyframe(ThrustHeights[i], ThrustShare[i]));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }
        static readonly float[] ThrustHeights = { 0f, 3000f, 6000f, 9000f, 10700f, 12200f, 14000f, 16000f, 18000f };
        static readonly float[] ThrustShare   = { 1f, .80f, .625f, .470f, .395f, .325f, .235f, .12f, .03f };

        // Own tensors (pitch, yaw, roll) for bodies whose hull says too little about what hangs on them. verify_balance.py
        // prints the ratio of what each one carries and the sideways tyre step.
        static readonly Vector3 HubInertia  = new Vector3(12000000f, 18000000f, 7000000f);
        static readonly Vector3 RootInertia = new Vector3(900000f, 1700000f, 1300000f);  // wingRoot_: carries the outer wing with two engines
        static readonly Vector3 WingInertia = new Vector3(500000f, 1000000f, 900000f);   // wing1_: two engines, flap and wing tip
        static readonly Vector3 WellInertia = new Vector3(400000f, 400000f, 400000f);    // gearbay_: tyre force under seven axles
        static readonly Vector3 TailInertia = new Vector3(900000f, 900000f, 500000f);    // tail: carries the tailplane with both fins
        static readonly Vector3 PlaneInertia = new Vector3(60000f, 120000f, 80000f);     // tail_: a fin stands on its end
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
        static readonly string[] WingStrips = { "AN225", "wingRoot_", "wing1_", "wing2_", "wingtip_", "wing1_F", "wing2_F", "flap_", "aileron_" };
        // Links that close on their own carrier; every other link closes on the hub: a tree, light parts on their neighbour.
        // engine2_ and engine3_ hang on wing1_: a link that closed on the hub would hold them in the air when the whole wing leaves.
        static readonly string[] LocalLinks = { "nose", "fin_", "rudder_", "tail_", "elevator_", "engine2_", "engine3_", "intake_", "nozzle_",
            "intake2_", "nozzle2_", "intake3_", "nozzle3_", "wing1_", "wing2_", "wingtip_", "wing1_F", "wing2_F", "flap_", "aileron_" };
        static bool OnWing(string key) => Array.IndexOf(WingStrips, key) >= 0;

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "AN225")
                throw new InvalidOperationException("An-225 setup requires the private inactive AN225 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["AN225"];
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
                    if ((cell != null) != (tankKg > 0))
                        throw new InvalidOperationException("Unexpected fuel cell " + name);
                    if (cell)
                    {
                        Put(cell, "part", p);
                        Put(cell, "fuelCapacity", tankKg);
                        cell.fuelMass = 0;
                        Put(cell, "leakThreshold", 60f);
                        Put(cell, "leakPerHP", 2f);     // the stock heavy bomber; the donor fighter has .2
                        Put(cell, "maxLeakRate", 50f);  // kg/s: the fullest wing root lasts 20 minutes
                        fuel += tankKg;
                    }
                    p.SetWingArea(area);
                    planArea += area;
                    p.dragArea = drag;
                    // A part with a body of its own gets the force at its mass centre and the rotated offset as torque. While the
                    // aircraft is one body the force acts at the marker plus the offset, so the marker stands on the mass centre.
                    var lift = Frame("AN225_Lift", p.transform);
                    lift.position = com;
                    bool fin = key == "fin_" || key == "rudder_";
                    bool wing = OnWing(key), tail = key == "tail_" || key == "elevator_";
                    bool trailing = key == "flap_" || key == "aileron_" || key == "wing1_F" || key == "wing2_F";
                    // The frame is not yawed with the leading edge: the area rows are already the effective ones.
                    float bank = fin ? 90f + FinLean * sign : wing ? Dihedral * sign : tail ? TailDihedral * sign : 0f;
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
                        // A snapped wing comes off in one piece but sheds its slats and flaps, and a lost tail cone takes the tailplane
                        // with its fins along. Only links that close on their own carrier may stay: one that closes on the hub (tail, engine_, cockpit)
                        // would hold its part in the air behind a carrier that is gone.
                        bool keeps = key == "wing1_" || key == "wing2_" || key == "wingtip_" || key == "fin_" || key == "tail_";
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
            // Compromises:
            //  - flap_ lifts ahead of its own metal: a slotted flap loads the panel in front of it. The inner flaps have no part,
            //    their lift is the high-lift row of wingRoot_;
            //  - elevator_, rudder_ and aileron_ areas are effectiveness areas (a hinged strip turns the whole panel), not drawn metal.
            Region("AN225",       null,              0,   33.40f,     .50f,   55000,   30000,  131.40f,    .90f,   26.92f);
            Region("fuselage_F", "AN225",            0,   18.80f,     .10f,   20300,    6000,   20.00f,    .80f,   17.50f);
            Region("cockpit",    "fuselage_F",       0,   10.20f,     .30f,   17000,       0,   13.00f,    .70f,    9.50f);
            Region("nose",       "cockpit",          0,    4.60f,    -.10f,    5000,       0,    4.00f,    .30f,    4.00f);
            Region("fuselage_R", "AN225",            0,   48.10f,     .10f,   22000,   17000,   14.00f,    .80f,   49.00f);
            Region("wingRoot_",  "AN225",         8.30f,  32.60f,    3.85f,   13500,   62000,  154.87f,    .20f,   30.11f);
            // Seven wheel pairs on a frame of the body: the bay stands on the hub and stays when a wing leaves.
            Region("gearbay_",   "AN225",         3.95f,  39.70f,   -3.10f,   13000,     500,    3.00f,    .50f,   39.70f);
            Region("engine_",    "wingRoot_",     9.76f,  26.10f,     .50f,    4300,       0,    1.40f,    .25f,   26.10f);
            Region("intake_",    "engine_",       9.71f,  23.70f,     .38f,     800,       0,    2.00f,    .25f,   23.70f);
            Region("nozzle_",    "engine_",       9.78f,  27.85f,     .27f,     900,       0,    1.20f,    .15f,   27.85f);
            Region("wing1_",     "wingRoot_",    23.40f,  38.70f,    2.65f,   12250,   56000,  118.64f,    .15f,   37.27f);
            Region("engine2_",   "wing1_",       18.02f,  30.65f,     .15f,    4300,       0,    1.40f,    .25f,   30.65f);
            Region("intake2_",   "engine2_",     17.97f,  28.25f,     .03f,     800,       0,    2.00f,    .25f,   28.25f);
            Region("nozzle2_",   "engine2_",     18.04f,  32.40f,    -.08f,     900,       0,    1.20f,    .15f,   32.40f);
            Region("engine3_",   "wing1_",       25.46f,  34.60f,    -.38f,    4300,       0,    1.40f,    .25f,   34.60f);
            Region("intake3_",   "engine3_",     25.41f,  32.20f,    -.50f,     800,       0,    2.00f,    .25f,   32.20f);
            Region("nozzle3_",   "engine3_",     25.48f,  36.35f,    -.61f,     900,       0,    1.20f,    .15f,   36.35f);
            Region("wing2_",     "wing1_",       39.20f,  46.60f,    1.68f,    2000,    5000,   10.01f,    .05f,   45.32f);
            Region("wingtip_",   "wing2_",       43.45f,  48.80f,    1.47f,     450,       0,    4.67f,    .04f,   48.55f);
            Region("wing1_F",    "wing1_",       24.00f,  36.10f,    2.55f,    1750,       0,   22.00f,    .03f,   37.00f);
            Region("wing2_F",    "wing2_",       39.20f,  45.20f,    1.55f,     500,       0,    6.60f,    .02f,   45.60f);
            Region("flap_",      "wing1_",       23.80f,  44.20f,    2.45f,    3200,       0,   54.00f,    .06f,   40.60f);
            Region("aileron_",   "wing2_",       39.20f,  49.60f,    1.65f,     750,       0,   16.00f,    .03f,   47.00f);
            Region("tail",       "fuselage_R",       0,   62.40f,    1.40f,   16000,       0,    6.00f,    .90f,   63.50f);
            Region("tail_",      "tail",          7.60f,  71.00f,    4.45f,    4600,       0,   62.00f,    .12f,   71.00f);
            Region("fin_",       "tail_",        15.54f,  78.60f,    7.10f,    2700,       0,   28.10f,    .08f,   76.60f);
            Region("rudder_",    "fin_",         15.70f,  81.60f,    6.90f,     850,       0,   42.20f,    .05f,   77.10f);
            Region("elevator_",  "tail_",         9.00f,  76.90f,    4.62f,    1300,       0,   61.50f,    .06f,   71.90f);

            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f || Mathf.Abs(planArea - AreaM2) > .01f)
                throw new InvalidOperationException($"An-225 mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{planArea})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                // km/h: 60 m/s with full flap at 490 t, M .78 at 9 km.
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 216f,
                // The game prints maneuverability as the load limit. G is the pull on top of level flight.
                maneuverability = LoadPlacard, maxSpeed = 850f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            RemoveDonorActuators(parts);
            FuelSystem.Install(a, parts, Centre);
            Propulsion(root, parts);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Surfaces(root, sign, side, parts);
            }
            InstallSpoilers(a, parts);
            Reversers.Install(a);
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
                case "nose":       return new Vector2(  390000f,    390000f);
                case "cockpit":    return new Vector2( 2200000f,   5400000f);
                case "fuselage_F": return new Vector2( 1800000f,   3500000f);
                case "fuselage_R": return new Vector2( 3200000f,   6300000f);
                case "tail":       return new Vector2( 3600000f,  30000000f);
                case "wingRoot_":  return new Vector2(10000000f, 120000000f);
                case "gearbay_":   return new Vector2(12000000f,  25000000f);
                case "wing1_":     return new Vector2( 6200000f,  22000000f);
                case "wing2_":     return new Vector2( 1200000f,   1200000f);
                case "wingtip_":   return new Vector2(  170000f,    170000f);
                case "wing1_F":    return new Vector2( 1900000f,   1900000f);
                case "wing2_F":    return new Vector2(  520000f,    520000f);
                case "flap_":      return new Vector2( 3200000f,  12000000f);
                case "aileron_":   return new Vector2(  660000f,   1900000f);
                case "engine_":    return new Vector2(  630000f,   1300000f);
                case "engine2_":   return new Vector2(  640000f,    640000f);
                case "engine3_":   return new Vector2(  660000f,    660000f);
                case "intake_":    return new Vector2(  130000f,    130000f);
                case "intake2_":   return new Vector2(  130000f,    130000f);
                case "intake3_":   return new Vector2(  130000f,    130000f);
                case "nozzle_":    return new Vector2(  150000f,    150000f);
                case "nozzle2_":   return new Vector2(  150000f,    150000f);
                case "nozzle3_":   return new Vector2(  150000f,    150000f);
                case "tail_":      return new Vector2( 1600000f,   6700000f);
                case "elevator_":  return new Vector2( 1600000f,   8100000f);
                case "fin_":       return new Vector2( 1100000f,   2100000f);
                case "rudder_":    return new Vector2( 1300000f,   6000000f);
            }
            throw new KeyNotFoundException("An-225 part without a link rating: " + key);
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
            bool core = key == "AN225" || key == "fuselage_F" || key == "fuselage_R";
            bool hard = key == "gearbay_" || IsEngine(key);
            foreach (var j in p.Joints)
            {
                if (key == "AN225") throw new InvalidOperationException("The hub carries, it is not carried");
                var rating = Link(key);
                j.anchor = null;
                j.solverIterations = RigidLink;
                j.breakForce = rating.x * .1f;
                j.breakTorque = rating.y * .1f;
            }
            if (key == "AN225") p.Joints = Array.Empty<PartJoint>();
            Put(p, "criticalPart", key == "AN225");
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
        // Damage at 100 hit points per part: pierceArmor, blastArmor, pierceTolerance, blastTolerance, structuralThreshold,
        // integrityThreshold. The HC-87 (57 m) has 14 and 14 on the body, 10 and 6 on the wing. The An-225 is half as long again:
        // the same skin, more structure behind it.
        static float[] Armour(string key)
        {
            switch (key)
            {
                case "AN225": case "fuselage_F": case "fuselage_R":      return new[] { 14f, 65f, 18f, 7f, -35f, -100f };
                case "cockpit":                                         return new[] { 15f, 60f, 11f, 6f, -60f, -165f };   // armoured seats and floor
                case "wingRoot_": case "wing1_":                        return new[] { 11f, 60f,  9f, 7f,   0f,  -60f };
                case "wing2_":                                          return new[] { 10f, 55f,  6f, 5f,   0f,  -60f };
                case "gearbay_":                                        return new[] { 14f, 60f, 12f, 7f, -35f,  -80f };
                case "tail":                                            return new[] { 11f, 55f, 10f, 6f, -20f,  -80f };
                case "tail_": case "fin_":                              return new[] { 10f, 50f,  7f, 5f,   0f,  -60f };
                case "nose":                                            return new[] { 10f, 40f,  5f, 4f,   0f,  -60f };
                case "elevator_": case "rudder_": case "flap_": case "aileron_": case "wing1_F": case "wing2_F": case "wingtip_":
                                                                        return new[] { 10f, 35f,  4f, 3f,   0f,  -22f };
            }
            if (IsEngine(key))                                          return new[] { 12f, 25f,  5f, 5f,   0f,  -60f };
            throw new KeyNotFoundException("An-225 part without armour: " + key);
        }
        // engine_, engine2_, engine3_ and their inlets and nozzles.
        static bool IsEngine(string key) => key.StartsWith("engine", StringComparison.Ordinal) || key.StartsWith("intake", StringComparison.Ordinal) ||
            key.StartsWith("nozzle", StringComparison.Ordinal);

        static bool OwnTensor(string part, out Vector3 tensor)
        {
            switch (part)
            {
                case "wingRoot_L": case "wingRoot_R": tensor = RootInertia; return true;
                case "wing1_L": case "wing1_R":       tensor = WingInertia; return true;
                case "gearbay_L": case "gearbay_R":   tensor = WellInertia; return true;
                case "tail":                          tensor = TailInertia; return true;
                case "tail_L": case "tail_R":         tensor = PlaneInertia; return true;
            }
            tensor = default;
            return false;
        }

        // SetComplexPhysics gives every part a body and resets the root mass centre. As one body (AI aircraft far from the camera) the
        // game sums mass, centre and inertia from the parts itself. Never write the centre of one part onto that common body.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "AN225" || a.partLookup == null || a.simplePhysics) return;
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached() || !p.rb || p.rb.gameObject != p.gameObject) continue;
                var t = p.transform.Find(Centre);
                if (!t) continue;
                p.rb.centerOfMass = t.localPosition;
                SetSolver(p.rb);
                if (!OwnTensor(p.name, out var tensor)) continue;
                p.rb.inertiaTensorRotation = Quaternion.identity;
                p.rb.inertiaTensor = tensor;
            }
            if (!a.rb) return;
            // The centre-section hull alone is too compliant as a joint hub.
            SetSolver(a.rb);
            a.rb.inertiaTensorRotation = Quaternion.identity;
            a.rb.inertiaTensor = HubInertia;
        }

        // The game has no downwash. The fixed nose-down setting of the tail strips stands for its mean value; it was chosen
        // for the elevator range in trimmed flight, not measured.
        // The drawn wing falls 3.6 degrees to the tips. The strips know neither sweep nor a high wing on a wide body, which
        // both roll the real aircraft out of a sideslip, so the setting stands SweepDihedral above the drawing.
        internal const float SweepDihedral = 5.1f;
        internal const float WingIncidence = 2.2f, TailIncidence = -.4f, Dihedral = 1.5f, TailDihedral = 6.8f;
        // The fins lean inboard towards the top.
        const float FinLean = 6f;

        // Native AeroJob samples a chart every 2.8125 degrees. The profiles are written at those nodes in radians.
        // Past the stall the wing and tail hold a plateau like the stock large aircraft (1.0 to 1.05 from 23 to 45
        // degrees) and the body carries less, so that a stalled aircraft pitches down (verify_balance.py).
        // slope, peak lift, attached limit, separated limit, profile drag, induced drag factor, separated lift
        static readonly float[][] Profiles =
        {
            new[] { 5.00f, 1.45f, .290f, .500f, .0072f, .040f, 1.05f },    // 0 wing
            new[] { 4.60f, 1.45f, .330f, .560f, .0095f, .080f, 1.05f },    // 1 slat, flap, aileron: high induced factor = landing flap drag, L/D 12.6 on approach
            new[] { 2.90f, 1.15f, .400f, .740f, .0080f, .060f, 1.00f },    // 2 stabiliser and elevator: the fins work as end plates
            new[] { 1.60f,  .60f, .500f, .850f, .0060f, .200f,  .70f },    // 3 body and nacelles
            new[] { 2.80f, 1.40f, .500f, .850f, .0075f, .090f, 1.00f },    // 4 fins and rudders
        };
        static readonly string[] ProfileNames = { "AN225_Wing", "AN225_Trailing", "AN225_Tail", "AN225_Body", "AN225_Fin" };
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
            // What the AI and a returning aircraft ask of a runway. The longest stock runways have 2,416 and 2,006 m; above that no
            // airfield would do. At 640 t the aircraft needs all of a 2,500 m runway, at the default load two thirds of this figure.
            param.takeoffDistance = 2000f;
            param.takeoffSpeed = 88f;           // at MaxKg, scaled the same way
            param.approachSpeed = 80f;
            param.landingSpeed = 87f;           // at MaxKg; the AI scales it with sqrt(mass / maxWeight) = 69 at 400 t
            param.shortLandingSpeed = 84f;
            param.turningRadius = 4200f;
            param.groundTurningRadius = 45f;
            param.cruiseThrottle = .62f;
            param.minimumRadarAlt = 300f;
            param.DefaultFuelLevel = .35f;
            param.levelBias = .3f;
            param.verticalLanding = false;
            param.maxSpeed = 236f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .12f);
            // Below the corner speed the filter subtracts the roll rate from half the maximum.
            Put(fbw, "maxRollAngularVel", .68f);
            Put(fbw, "takeoffSpeed", 60f);
            Put(fbw, "rollTightness", 3.0f);
            Put(fbw, "rollTrimRate", .010f);
            Put(fbw, "yawTightness", 1.06f);
            Put(fbw, "alphaLimiter", 9.5f);     // body angle; the wing stalls at about 13
            Put(fbw, "alphaLimiterStrength", .25f);
            Put(fbw, "pFactorFast", 10f);
            Put(fbw, "dFactorFast", 2.5f);
            var auto = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(auto, "bankLimit", 135f);       // the donor fighter may roll inverted
            var controller = Read<object>(auto, "forwardFlightController");
            Put(controller, "referenceAirspeed", Corner);
            Put(controller, "yawFlightPID", new PIDFactors(.025f, .002f, 0f));
            Put(controller, "rollFlightPID", new PIDFactors(.024f, .001f, .014f));
        }

        internal static void InstallAiGuard(Harmony harmony)
        {
            var method = AccessTools.DeclaredMethod(typeof(AutopilotPlane), nameof(AutopilotPlane.AutoAim));
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(Flight), nameof(LimitBank)));
            AiApproach.Install(harmony);
        }

        const float AiBank = 28f;
        static void LimitBank(AutopilotPlane __instance, ref float bankAllowed)
        {
            var a = __instance.aircraft;
            if (!a || !a.definition || a.definition.jsonKey != "AN225" || !a.LocalSim || a.Player != null) return;
            // Tighter limits from the runway and landing states stay. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, AiBank);
        }
    }
}
