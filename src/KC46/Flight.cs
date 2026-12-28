// KC-46: masses, fuel, aerodynamic strips, joints, damage limits and handling of the 34 donor parts and of ExtraParts.
// The Region and Link tables are the only copy of these numbers. Source/QA/verify_balance.py reads
// them from this file and proves mass, balance, trim, speeds, take-off roll and joint loads.
// Positions are art metres: x right, station aft of the nose tip, h above ground - 4.00, Unity (x, h, 22.20 - station).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace KC46
{
    internal static partial class Flight
    {
        internal const float DryKg = 82400f;
        internal const float FuelKg = 96300f;
        internal const float MaxKg = 188200f;    // empty, full fuel and 9.5 t on the cargo deck
        const float AreaM2 = 431.18f;            // all strips, high lift in: wing 283.6, tail 77.7, fin 46.1, body and nacelles 23.8
        const float G = 1.5f;                   // fly-by-wire command. The filter adds it to the 1 g of level flight, so full
                                                // stick gives 2.5 g from 150 m/s up; the structure is rated for StructureG
        const float StructureG = 2.5f;
        internal const float LoadPlacard = 2.5f;    // shown limit: what full stick reaches and the links are checked for
        const float Corner = 150f;
        const string Centre = "KC46_MassFrame";

        // Static thrust of each of the two engines. EngineRating scales it with speed, the curve below with height.
        internal const float DryThrust = 282000f;
        // Turbojet.maxSpeed at sea level. FlightLimits raises it with height.
        internal const float ThrustKnee = 185f;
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
        static readonly Vector3 HubInertia  = new Vector3(1000000f, 1400000f, 500000f);
        static readonly Vector3 RootInertia = new Vector3(60000f, 110000f, 90000f);     // wingRoot_: carries the outer wing
        static readonly Vector3 WellInertia = new Vector3(110000f, 60000f, 250000f);    // gearbay_: tyre force 1.55 m below, 1.65 m outboard
        static readonly Vector3 TailInertia = new Vector3(40000f, 40000f, 16000f);      // tail: 2 t carries fin, stabiliser and boom
        internal const int PositionPasses = 96, VelocityPasses = 8;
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
        static readonly string[] WingStrips = { "KC46", "wingRoot_", "wing1_", "wing2_", "wingtip_", "wing1_F", "wing2_F", "flap_", "aileron_" };
        // Links that close on their own carrier; every other link closes on the hub (L13: a tree, light parts on their neighbour).
        static readonly string[] LocalLinks = { "nose", "fin", "rudder", "boom", "tail_", "elevator_", "intake_", "nozzle_",
            "wing1_", "wing2_", "wingtip_", "wing1_F", "wing2_F", "flap_", "aileron_" };
        static bool OnWing(string key) => Array.IndexOf(WingStrips, key) >= 0;

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "KC46")
                throw new InvalidOperationException("KC-46 setup requires the private inactive KC46 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["KC46"];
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
                        Put(cell, "maxLeakRate", 50f);  // kg/s: the fullest wing root lasts 205 s
                        fuel += tankKg;
                    }
                    p.SetWingArea(area);
                    planArea += area;
                    p.dragArea = drag;
                    // A part with a body of its own gets the force at its mass centre and the rotated offset as torque. While the
                    // aircraft is one body the force acts at the marker plus the offset, so the marker stands on the mass centre.
                    var lift = Frame("KC46_Lift", p.transform);
                    lift.position = com;
                    // Without the extra parts the tail cone carries the whole fin.
                    bool fin = key == "fin" || key == "rudder" || key == "tail" && !ExtraParts.Enabled;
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
                        // A snapped wing comes off in one piece but sheds its slats and flaps, and a lost tail cone takes fin, tailplane and
                        // boom along. Only links that close on their own carrier may stay: one that closes on the hub (tail, engine_, cockpit)
                        // would hold its part in the air behind a carrier that is gone.
                        bool keeps = key == "wing1_" || key == "wing2_" || key == "wingtip_" || key == "fin" || key == "tail_" || key == "boom";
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
            // Compromises (Design/notes/balance.md):
            //  - flap_ lifts at 25.80, half way along the chord of its panel and ahead of its own metal: a slotted flap loads
            //    the panel in front of it. The inboard flap has no part, its lift is the high-lift row of wingRoot_;
            //  - elevator_, rudder, aileron_ and fin areas are effectiveness areas (a hinged strip turns the whole panel), not drawn metal.
            Region("KC46",       null,               0,   20.40f,    -.45f,   11180,   28000,   51.90f,    .30f,   17.41f);
            Region("fuselage_F", "KC46",             0,   13.40f,    -.05f,   10190,   13000,    8.00f,    .20f,   12.50f);
            Region("cockpit",    "fuselage_F",       0,    5.85f,     .35f,    5400,       0,    5.00f,    .14f,    5.00f);
            Region("nose",       "cockpit",          0,     .80f,     .17f,     320,       0,    1.00f,    .05f,     .75f);
            Region("fuselage_R", "KC46",             0,   30.40f,     .05f,    6610,    7600,    5.00f,    .80f,   32.50f);
            Region("wingRoot_",  "KC46",         5.35f,   21.40f,    -.52f,    4750,   13000,   54.30f,    .06f,   20.08f);
            // The leg hangs from the wing, so the bay leaves with the wing root: its carrier is the root, as for the engine. Its link still closes on
            // the hub (LocalLinks), so the ground loads go into the body and the root joint never carries the aircraft.
            Region("gearbay_",   "wingRoot_",    3.00f,   24.24f,   -1.65f,    4480,     300,    1.00f,    .05f,   24.24f);
            Region("engine_",    "wingRoot_",    7.92f,   18.70f,   -1.55f,    4900,       0,     .40f,    .10f,   18.70f);
            Region("intake_",    "engine_",      7.90f,   16.40f,   -1.65f,     500,       0,     .60f,    .10f,   16.40f);
            Region("nozzle_",    "engine_",      7.95f,   19.60f,   -1.75f,    1000,       0,     .40f,    .05f,   19.60f);
            Region("wing1_",     "wingRoot_",   13.00f,   25.40f,     .22f,    2750,    9000,   27.40f,    .05f,   24.23f);
            Region("wing2_",     "wing1_",      20.10f,   29.30f,     .91f,     800,    1550,    4.75f,    .04f,   28.45f);
            Region("wingtip_",   "wing2_",      23.10f,   31.10f,    1.20f,     180,       0,    2.69f,    .03f,   30.80f);
            Region("wing1_F",    "wing1_",      13.15f,   23.50f,     .28f,     340,       0,    5.10f,    .01f,   23.70f);
            Region("wing2_F",    "wing2_",      20.00f,   28.15f,     .91f,     230,       0,    2.60f,    .01f,   28.20f);
            Region("flap_",      "wing1_",      13.30f,   28.10f,     .08f,     650,       0,   12.50f,    .02f,   25.80f);
            Region("aileron_",   "wing2_",      20.15f,   30.88f,     .90f,     270,       0,    6.50f,    .02f,   29.45f);
            if (ExtraParts.Enabled)
            {
                Region("tail",       "fuselage_R",       0,   41.00f,    1.10f,    1950,       0,       0f,    .06f,   41.00f);
                Region("fin",        "tail",             0,   42.70f,    6.50f,    1100,       0,   17.60f,    .02f,   42.30f);
                Region("rudder",     "fin",              0,   45.20f,    6.40f,     350,       0,   28.50f,    .02f,   43.70f);
                Region("boom",       "tail",             0,   45.10f,     .06f,     900,       0,       0f,    .20f,   45.10f);
            }
            // 34-part fallback: tail carries fin, rudder strip and boom.
            else Region("tail",       "fuselage_R",       0,   42.62f,    2.70f,    4300,       0,   46.10f,    .30f,   43.17f);
            Region("tail_",      "tail",         3.75f,   43.60f,    1.48f,     900,       0,   18.85f,    .04f,   42.60f);
            Region("elevator_",  "tail_",        4.80f,   46.05f,    1.62f,     450,       0,   20.00f,    .02f,   43.60f);

            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f || Mathf.Abs(planArea - AreaM2) > .01f)
                throw new InvalidOperationException($"KC-46 mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{planArea})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                // km/h: 58.9 m/s with flaps at 140 t, M .86 at 7.6 km.
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 212f,
                // The game prints maneuverability as the load limit. G is the pull on top of level flight.
                maneuverability = LoadPlacard, maxSpeed = 960f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            RemoveDonorActuators(parts);
            FuelSystem.Install(a, parts, Centre);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Propulsion(root, sign, side, parts);
                Surfaces(root, sign, side, parts);
            }
            InstallSpoilers(a, parts);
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
                case "nose":       return new Vector2(    53000f,      53000f);
                case "cockpit":    return new Vector2(   660000f,    1300000f);
                case "fuselage_F": return new Vector2(  1500000f,    3000000f);
                case "fuselage_R": return new Vector2(  1400000f,    2800000f);
                case "tail":       return ExtraParts.Enabled ? new Vector2( 980000f, 6800000f) : new Vector2( 990000f, 2000000f);
                case "fin":        return new Vector2(  1000000f,    1000000f);
                case "rudder":     return new Vector2(  1500000f,    2300000f);
                case "boom":       return new Vector2(   150000f,     150000f);
                case "wingRoot_":  return new Vector2(  2800000f,   17000000f);
                case "gearbay_":   return new Vector2(  4400000f,   10000000f);
                case "engine_":    return new Vector2(   770000f,    1500000f);
                case "intake_":    return new Vector2(    82000f,      82000f);
                case "nozzle_":    return new Vector2(   160000f,     160000f);
                case "wing1_":     return new Vector2(  1600000f,    4100000f);
                case "wing2_":     return new Vector2(   510000f,     510000f);
                case "wingtip_":   return new Vector2(   110000f,     110000f);
                case "wing1_F":    return new Vector2(   500000f,     500000f);
                case "wing2_F":    return new Vector2(   180000f,     180000f);
                case "flap_":      return new Vector2(   790000f,    1800000f);
                case "aileron_":   return new Vector2(   410000f,     640000f);
                case "tail_":      return new Vector2(   750000f,     760000f);
                case "elevator_":  return new Vector2(   800000f,    2000000f);
            }
            throw new KeyNotFoundException("KC-46 part without a link rating: " + key);
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
            bool core = key == "KC46" || key == "fuselage_F" || key == "fuselage_R";
            bool hard = key == "gearbay_" || key == "engine_" || key == "intake_" || key == "nozzle_";
            foreach (var j in p.Joints)
            {
                if (key == "KC46") throw new InvalidOperationException("The hub carries, it is not carried");
                var rating = Link(key);
                j.anchor = null;
                j.solverIterations = RigidLink;
                j.breakForce = rating.x * .1f;
                j.breakTorque = rating.y * .1f;
            }
            if (key == "KC46") p.Joints = Array.Empty<PartJoint>();
            Put(p, "criticalPart", key == "KC46");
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
        // Damage (L32, flight.md 7.2) at 100 hit points per part: pierceArmor, blastArmor, pierceTolerance, blastTolerance,
        // structuralThreshold, integrityThreshold.
        static float[] Armour(string key)
        {
            switch (key)
            {
                case "KC46": case "fuselage_F": case "fuselage_R":      return new[] { 12f, 60f, 14f, 5f, -35f, -100f };
                case "cockpit":                                         return new[] { 15f, 60f,  8f, 5f, -60f, -165f };   // armoured seats and floor
                case "wingRoot_": case "wing1_": case "wing2_":         return new[] { 10f, 55f,  6f, 5f,   0f,  -60f };
                case "gearbay_":                                        return new[] { 10f, 55f,  6f, 5f, -35f,  -60f };   // not in flight.md: wing armour, strength of the centre body
                case "tail": case "tail_": case "fin":                  return new[] { 10f, 50f,  5f, 4f,   0f,  -60f };
                case "engine_": case "intake_": case "nozzle_":         return new[] { 12f, 20f,  5f, 5f,   0f,  -60f };
                case "nose":                                            return new[] { 10f, 35f,  3f, 2.5f, 0f,  -60f };   // radome, not in flight.md
                case "boom":                                            return new[] { 10f, 30f,  3f, 2.5f, 0f,  -22f };
                default:                                                return new[] { 10f, 35f,  3f, 2.5f, 0f,  -22f };   // slats, flap_, aileron_, wingtip_, elevator_, rudder
            }
        }

        // SetComplexPhysics gives every part a body and resets the root mass centre. As one body (AI aircraft far from the camera) the
        // game sums mass, centre and inertia from the parts itself. Never write the centre of one part onto that common body.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "KC46" || a.partLookup == null || a.simplePhysics) return;
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached() || !p.rb || p.rb.gameObject != p.gameObject) continue;
                var t = p.transform.Find(Centre);
                if (!t) continue;
                p.rb.centerOfMass = t.localPosition;
                SetSolver(p.rb);
                bool inner = p.name.StartsWith("wingRoot_", StringComparison.Ordinal);
                bool well = p.name.StartsWith("gearbay_", StringComparison.Ordinal);
                if (inner || well || p.name == "tail")
                {
                    p.rb.inertiaTensorRotation = Quaternion.identity;
                    p.rb.inertiaTensor = inner ? RootInertia : well ? WellInertia : TailInertia;
                }
            }
            if (!a.rb) return;
            // The centre-section hull alone is too compliant as a joint hub.
            SetSolver(a.rb);
            a.rb.inertiaTensorRotation = Quaternion.identity;
            a.rb.inertiaTensor = HubInertia;
        }

        // The game has no downwash. The fixed nose-down setting of the tail strips stands for its mean value; it was chosen
        // for the elevator range in trimmed flight (-18.9 to +8.4 degrees), not measured.
        internal const float WingIncidence = 2.5f, TailIncidence = -3f, Dihedral = 5.6f, TailDihedral = 8f;

        // Native AeroJob samples a chart every 2.8125 degrees. The profiles are written at those nodes in radians.
        // Past the stall the wing and tail hold a plateau like the stock large aircraft (1.0 to 1.05 from 23 to 45
        // degrees) and the body carries less, so that a stalled aircraft pitches down (verify_balance.py).
        // slope, peak lift, attached limit, separated limit, profile drag, induced drag factor, separated lift
        static readonly float[][] Profiles =
        {
            new[] { 5.00f, 1.45f, .290f, .500f, .0072f, .040f, 1.05f },    // 0 wing
            new[] { 4.60f, 1.45f, .330f, .560f, .0095f, .080f, 1.05f },    // 1 slat, flap, aileron: high induced factor = landing flap drag, L/D 10.6 on approach
            new[] { 2.50f, 1.15f, .420f, .760f, .0080f, .060f, 1.00f },    // 2 stabiliser and elevator
            new[] { 1.60f,  .60f, .500f, .850f, .0060f, .200f,  .70f },    // 3 body and nacelles
            new[] { 3.00f, 1.50f, .500f, .850f, .0075f, .090f, 1.00f },    // 4 fin and rudder: peak 1.5 because the rudder strip stands for the whole fin at 24 deg
        };
        static readonly string[] ProfileNames = { "KC46_Wing", "KC46_Trailing", "KC46_Tail", "KC46_Body", "KC46_Fin" };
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
            param.takeoffDistance = 1850f;
            param.takeoffSpeed = 80f;           // at MaxKg, scaled the same way
            param.approachSpeed = 76f;
            param.landingSpeed = 83f;           // at MaxKg; the AI scales it with sqrt(mass / maxWeight) = 71.6 at 140 t
            param.shortLandingSpeed = 80f;
            param.turningRadius = 3300f;
            param.groundTurningRadius = 32f;
            param.cruiseThrottle = .55f;
            param.minimumRadarAlt = 260f;
            param.DefaultFuelLevel = .60f;
            param.levelBias = .3f;
            param.verticalLanding = false;
            param.maxSpeed = 270f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .15f);
            // L18 asks .55 / .6-.75. Below the corner speed the filter subtracts the roll rate from half the maximum: that pair gives 4-5 deg/s.
            // This pair gives 11 deg/s at 75 m/s and 16-20 above.
            Put(fbw, "maxRollAngularVel", .90f);
            Put(fbw, "takeoffSpeed", 60f);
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

        const float AiBank = 30f;           // L18: a receiver may be on the boom
        static void LimitBank(AutopilotPlane __instance, ref float bankAllowed)
        {
            var a = __instance.aircraft;
            if (!a || !a.definition || a.definition.jsonKey != "KC46" || !a.LocalSim || a.Player != null) return;
            // Tighter limits from the runway and landing states stay. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, AiBank);
        }
    }
}
