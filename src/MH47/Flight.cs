// MH-47: masses, fuel, aerodynamic strips, joints, damage limits and handling of the 32 parts.
// The Region, Link and Tie tables are the only copy of these numbers; Source/QA/rotor_model.py reads them from this file and flies them.
// Positions are art metres: x right, station aft of the nose tip, h up (wheels on the ground = -1.56). All parts stand level but the two hubs,
// which rest with the lean of their masts (RigFrames.Lean). Reasons, checks and open points: Design/notes/flight.md.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MH47
{
    internal static partial class Flight
    {
        // Part names that the flight code uses by itself. The Region table below holds all the others.
        internal const string Root = "MH47", Nacelle = "engine_", Ramp = "ramp";

        internal const float DryKg = 12500f;
        internal const float FuelKg = 6280f;
        internal const float HoverKg = 20000f;      // normal mission; the replica hovers out of ground effect up to MaxKg
        internal const float MaxKg = 24494f;
        const string Centre = "MH47_MassFrame";

        // Roof section only, kg m^2 (pitch, yaw, roll). The other bodies bring their own tensors.
        static readonly Vector3 HubInertia = new Vector3(4500f, 4500f, 2500f);
        // The rotors hang on both ends of a 12 m chain of bodies: 96 passes hold what 48 lets open (QA/rotors.py, "seams").
        internal const int PositionPasses = 96, VelocityPasses = 8;
        // AeroPart.CreateJoints makes a sprung hinge of every link that asks for 20 passes or more. The links stay under that; the bodies get
        // PositionPasses in ApplyMass, after the links exist.
        const int LinkPasses = 19;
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
        // Strips that stand on edge and carry side force: the cabin walls, both rotor pylons and the trailing fin of the aft one.
        static bool IsSide(string key) => key == "wall_" || key == "gunbay_" || key == "pylon_F" || key == "pylon_A" || key == "fin_A";
        static bool IsFin(string key) => key == "fin_A" || key == "pylon_A" || key == "pylon_F";

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "MH47")
                throw new InvalidOperationException("MH-47 setup requires the private inactive MH47 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts[Root];
            float dry = 0, fuel = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Resources("fragments_small", parts);
            var medium = Resources("fragments_med", parts);
            // Start from a flat list of level parts; only the hubs rest with the lean of their masts, so that part.up is the shaft (RotorShaft).
            foreach (var p in parts.Values)
            {
                if (p == main) continue;
                p.transform.SetParent(root, true);
                p.transform.rotation = root.rotation * RigFrames.Lean(p.name);
            }

            void Region(string key, string support, float x, float station, float h, float kg, float tankKg,
                        float area, float drag, float liftStation)
            {
                void Build(string name, int sign)
                {
                    var p = (AeroPart)parts[name];
                    if (p.parentUnit != a || !assigned.Add(p))
                        throw new InvalidOperationException("Unexpected attachment " + name);
                    if (p.transform.lossyScale != Vector3.one)
                        throw new InvalidOperationException("Part is scaled: " + name);
                    var com = root.TransformPoint(Point(sign * x, station, h));
                    // RotorShaft takes moments about the origin of its part and pushes at the mass centre: both are the middle of the rotor head.
                    if (p != main) PlacePart(p.transform, com);
                    var centre = Frame(Centre, p.transform);
                    centre.position = com;
                    p.mass = kg;
                    dry += kg;
                    // The game takes this point for the body of the section (CreateRB) and for the common body of all sections (PartMerger);
                    // without it the origin of the part stands for the mass, .8 m off at the centre section and .75 m at the pylons.
                    Put(p, "centerOfMass", centre);
                    Put(p, "baseMass", 0f);
                    var cell = p.GetComponent<FuelTank>();
                    if ((cell != null) != (tankKg > 0))
                    {
                        if (cell) { UnityEngine.Object.DestroyImmediate(cell); cell = null; }
                        else cell = p.gameObject.AddComponent<FuelTank>();
                    }
                    if (cell)
                    {
                        Put(cell, "part", p);
                        Put(cell, "fuelCapacity", tankKg);
                        cell.fuelMass = 0;
                        SetTank(cell);
                        fuel += tankKg;
                    }
                    p.SetWingArea(area);
                    p.dragArea = drag;
                    // Separate bodies: the force acts at the mass centre and the turned offset adds the torque. One common body: the force acts at
                    // the marker plus the offset (AeroPart.ApplyJobFields). So the marker stands at the mass centre and the offset alone is the lever arm.
                    var lift = Frame("MH47_Lift", p.transform);
                    lift.position = com;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(IsSide(key) ? 90f : 0f, Vector3.forward);
                    Put(p, "airfoil", IsFin(key) ? 1 : 2);        // 1 rotor pylon (thick, blunt), 2 body
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(root.TransformPoint(Point(sign * x, liftStation, h)) - com));
                    if (support != null)
                    {
                        var parent = parts[support.EndsWith("_", StringComparison.Ordinal)
                            ? support + (sign < 0 ? "L" : "R") : support];
                        // The transform parent is the damage carrier: a lost carrier takes its children.
                        p.transform.SetParent(parent.transform, true);
                        if (key == Ramp) p.Joints = Array.Empty<PartJoint>();       // held by the hinge of CargoRamp alone
                        else
                        {
                            var link = p.Joints.Length > 0 ? p.Joints[0] : new PartJoint();
                            var sound = link.breakSound;
                            link.connectedPart = parent;
                            link.tensor = null;
                            string tie = Tie(key);
                            p.Joints = tie == null ? new[] { link } : new[] { link,
                                new PartJoint { connectedPart = (AeroPart)parts[tie], tensor = parent, breakSound = sound } };
                        }
                    }
                    SetStructure(p, key, small, medium);
                }
                if (key.EndsWith("_", StringComparison.Ordinal)) { Build(key + "L", -1); Build(key + "R", 1); }
                else Build(key, 1);         // x carries its own sign
            }

            // Owner, carrier, x, station, height, dry kg, fuel kg, m^2, drag, lift station.
            // Paired owner rows are per side. A carrier stands before what it carries.
            Region("MH47",       null,          0,  7.80f,  .95f,  900,     0,  5.00f, .300f,  7.80f);
            Region("floor",      "MH47",        0,  6.60f, -.90f,  900,     0,  3.50f, .200f,  6.60f);
            Region("wall_",      "MH47",      1.12f, 7.80f,  .20f, 220,     0,  5.00f, .050f,  7.80f);
            Region("cabin_F",    "MH47",        0,  4.15f,  .15f,  650,     0,  3.50f, .250f,  4.15f);
            Region("cockpit",    "cabin_F",     0,  2.10f, -.15f,  960,     0,  2.50f, .600f,  2.10f);
            Region("nose",       "cockpit",     0,   .75f, -.50f,  310,     0,  1.20f, .600f,   .70f);
            Region("pylon_F",    "cabin_F",     0,  2.45f, 2.00f,  700,     0,  2.60f, .450f,  2.60f);
            Region("hub_F",      "pylon_F",     0,  2.14f, 2.84f, 1000,     0,     0f, 1.150f, 2.14f);
            Region("tank_",      "wall_",     1.85f, 5.55f, -.62f, 330,  1450,     0f, .350f,  5.55f);
            Region("sponson_",   "wall_",     1.80f, 9.35f, -.62f, 400,  1690,     0f, .300f,  9.35f);
            Region("fuselage_R", "MH47",        0, 11.50f,  .95f,  650,     0,  2.80f, .200f, 11.50f);
            Region("gunbay_",    "fuselage_R", 1.12f, 11.50f, .20f, 130,    0,  2.50f, .030f, 11.50f);
            Region("floor_R",    "fuselage_R",  0, 11.50f, -.90f,  240,     0,  1.60f, .200f, 11.50f);
            Region("ramp",       "floor_R",     0, 13.70f, -.40f,  200,     0,  1.00f, .250f, 13.70f);
            Region("tail",       "fuselage_R",  0, 14.00f,  .95f,  420,     0,  1.80f, .350f, 14.00f);
            Region("pylon_A",    "tail",        0, 13.40f, 2.60f,  840,     0,  6.50f, .500f, 13.60f);
            Region("fin_A",      "pylon_A",     0, 15.15f, 2.70f,   90,     0,  3.20f, .050f, 15.15f);
            Region("hub_A",      "pylon_A",     0, 14.02f, 4.19f, 1000,     0,     0f, 1.150f, 14.02f);
            Region("engine_",    "fuselage_R", 1.29f, 12.75f, 1.93f, 480,   0,     0f, .200f, 12.75f);
            Region("intake_",    "engine_",   1.29f, 11.85f, 1.93f,  60,    0,     0f, .280f, 11.85f);
            Region("exhaust_",   "engine_",   1.29f, 14.10f, 1.93f,  70,    0,     0f, .220f, 14.10f);
            Region("stub_",      "cabin_F",   2.10f, 4.67f,  .90f,  45,     0,     0f, .010f,  4.67f);
            Region("probe",      "cabin_F",   1.50f,  1.60f, -.66f,   90,     0,     0f, .100f,  1.60f);
            Region("radar",      "cabin_F",  -1.70f,  2.95f, -.58f,   80,     0,     0f, .250f,  2.95f);

            JoinTanks(parts);
            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f)
                throw new InvalidOperationException($"MH-47 mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 0f,
                maneuverability = FlightLimits.MaxG, maxSpeed = FlightLimits.MaxSpeed * 3.6f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            RemoveDonorActuators(a);
            Gear(a, parts);                 // after the regions, whose masses and drag stand for the aircraft with its legs up
            Rotors.Install(a, parts);
            FlightLimits.Install(a);
            TornParts.Install(a, parts);
        }

        // Debris prefabs of the donor, taken from any part that has them.
        static GameObject[] Resources(string name, Dictionary<string,UnitPart> parts)
        {
            foreach (var p in parts.Values)
                foreach (var g in Read<GameObject[]>(p, "disintegrationEffects") ?? Array.Empty<GameObject>())
                    if (g && g.name == name) return new[] { g };
            throw new InvalidOperationException("The donor has no debris prefab " + name);
        }

        // breakForce (N) and breakTorque (N m) of each link. CreateJoints multiplies both by ten, so these are a tenth of the strength:
        // at least 4 times the static load of the whole branch behind the link at 3 g with both rotors pulling (QA/rotors.py, "links").
        static Vector2 Link(string key)
        {
            switch (key)
            {
                case "floor":      return new Vector2(250000f, 250000f);
                case "wall_":      return new Vector2(150000f, 150000f);
                case "cabin_F":    return new Vector2(250000f, 600000f);
                case "cockpit":    return new Vector2(200000f, 200000f);
                case "nose":       return new Vector2( 40000f,  40000f);
                case "pylon_F":    return new Vector2(200000f, 300000f);
                case "hub_F":      return new Vector2(180000f, 180000f);
                case "tank_":      return new Vector2(120000f, 120000f);
                case "sponson_":   return new Vector2(120000f, 160000f);
                case "fuselage_R": return new Vector2(250000f, 600000f);
                case "gunbay_":    return new Vector2( 50000f,  60000f);
                case "floor_R":    return new Vector2( 90000f,  90000f);
                case "tail":       return new Vector2(220000f, 420000f);
                case "pylon_A":    return new Vector2(200000f, 400000f);
                case "fin_A":      return new Vector2( 40000f,  40000f);
                case "hub_A":      return new Vector2(180000f, 180000f);
                case "engine_":    return new Vector2( 60000f,  60000f);
                case "intake_":    return new Vector2( 15000f,  12000f);
                case "exhaust_":   return new Vector2( 15000f,  12000f);
                case "stub_":      return new Vector2( 60000f,  60000f);
                case "probe":      return new Vector2( 15000f,  15000f);
                case "radar":      return new Vector2( 20000f,  20000f);
            }
            throw new KeyNotFoundException("MH-47 part without a link rating: " + key);
        }
        // Second link of a section to a neighbour that is not its carrier: the belly runs through from the forward cabin to the ramp hinge and takes half of the
        // bending between the two rotors. It goes when the carrier goes (tensor, as on the stock helicopter).
        static string Tie(string key)
        {
            switch (key)
            {
                case "cabin_F": case "floor_R": return "floor";
            }
            return null;
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
                        foreach (var j in p.Joints)
            {
                if (key == Root) break;
                var rating = Link(key);
                j.anchor = null;
                j.solverIterations = LinkPasses;
                j.breakForce = rating.x;
                j.breakTorque = rating.y;
            }
            if (key == Root) p.Joints = Array.Empty<PartJoint>();
            // No part of a stock aircraft is critical: it is lost with its pilot.
            Put(p, "criticalPart", false);
            // Joint strength falls linearly from hp 100 to zero at the structural threshold. Below the
            // integrity threshold the part itself breaks up into debris.
            Put(p, "structuralThreshold", Threshold(key));
            Put(p, "integrityThreshold", key == "cockpit" || key == Root || key == "floor" ? -1000000f : Threshold(key) - 100f);
            Put(p, "streamlining", key == "nose" ? 1.5f : key == "tail" || key == "intake_" ? .4f : 0f);     // drag of the open bulkhead, left on the carrier
            // Change of speed in one physics step, m/s2, at a touch of another material: root 40 as on the stock helicopter; engines and floor as on the VL-49 of
            // game 0.35. Everything else tears at its links.
            float crash = key == Root || key == Nacelle ? 40f : key == "floor" ? 50f : 0f;
            Put(p, "impactDamage", new ImpactDamage { threshold = crash, multiplier = crash > 0f ? 1f : 0f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 300 ? small : medium);
            // Bands of UtilityHelo1: skin 6 to 10, engines and gearboxes 15. The gearboxes and the combining gearbox stand in the pylons and in fuselage_R.
            bool drive = key == "pylon_F" || key == "pylon_A" || key == "hub_F" || key == "hub_A" || key == "fuselage_R" || key == Nacelle;
            // Blast, splinters and fire count once for every collider: these two sections have three hulls (body.py), so each takes a third.
            float hulls = key == "cabin_F" || key == "tail" ? 3f : 1f;
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = drive ? 15f : 10f, pierceTolerance = drive ? 10f : 7f, blastArmor = drive ? 50f : 70f, blastTolerance = 5f * hulls,
                fireArmor = 0f, fireTolerance = hulls, overpressureLimit = 5f
            });
        }
        // Hit points at which a link has lost all its strength: the value of the section with the same task on UtilityHelo1 (cockpit -400, hubs -300, forward body and
        // floor -200, the other body sections, tanks and engines -100, tail 0). The hubs go earlier here: one hub carries the whole nose or tail.
        internal static float Threshold(string key)
        {
            switch (key)
            {
                case "cockpit": return -400f;
                case "floor": case "cabin_F": case "floor_R": case "hub_F": case "hub_A": case "pylon_F": case "pylon_A": return -200f;
                case Root: case "wall_": case "tank_": case "sponson_": case "fuselage_R": case "gunbay_": case "ramp": case "nose": case Nacelle:
                case "intake_": case "exhaust_": return -100f;
            }
            return 0f;
        }

        // Fuel cells of the stock utility helicopter (UtilityHelo1): a leak from 60 hit points down, .2 kg/s per point. Fire when the damage of one hit,
        // times leak rate / maxLeakRate, passes a random value between Min and Max. Crash loads (G) and fire strength are those of the donor.
        static void SetTank(FuelTank cell)
        {
            Put(cell, "leakThreshold", 60f);
            Put(cell, "leakPerHP", .2f);
            Put(cell, "maxLeakRate", 40f);
            Put(cell, "ruptureGMin", 50f); Put(cell, "ruptureGMax", 500f);
            Put(cell, "ignitionGMin", 50f); Put(cell, "ignitionGMax", 500f);
            Put(cell, "ignitionPierceMin", 25f); Put(cell, "ignitionPierceMax", 300f);
            Put(cell, "ignitionBlastMin", 5f); Put(cell, "ignitionBlastMax", 50f);
            Put(cell, "fireIntensity", 1.25f);
        }

        // The two cells of one side are plumbed together. The game draws from all cells in proportion to what they hold, so the centre of the fuel stands still.
        static void JoinTanks(Dictionary<string,UnitPart> parts)
        {
            FuelTank Cell(string name) => parts[name].GetComponent<FuelTank>();
            foreach (var side in new[] { "L", "R" })
            {
                Put(Cell("sponson_" + side), "connectedTanks", new[] { Cell("tank_" + side) });
                Put(Cell("tank_" + side), "connectedTanks", Array.Empty<FuelTank>());
            }
        }

        /// <summary>Centre of gravity of what is still attached, metres aft of the nose tip, from the marks of the sections: Unit.GetCenterOfMass
        /// counts lost sections and is wrong while all sections share one body.</summary>
        internal static float Station(Aircraft a)
        {
            Vector3 sum = Vector3.zero;
            float kg = 0f;
            foreach (var p in a.partLookup)
            {
                if (!p || p.IsDetached()) continue;
                sum += (p.CenterOfMass ? p.CenterOfMass : p.transform).position * p.mass;
                kg += p.mass;
            }
            return kg > 0f ? Rig.Datum - a.transform.InverseTransformPoint(sum / kg).z : float.NaN;
        }

        /// <summary>After every Aircraft.SetComplexPhysics, which makes or resets all bodies and links: mass centre of the root (ResetCenterOfMass has just
        /// moved it), solver passes, tensors, and the strength of links of sections that were hit. While all sections share one body
        /// (computer-flown aircraft beyond 15 to 22 km of the camera, copies of other machines) the game's own sum of mass, centre and inertia stands.</summary>
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "MH47" || a.partLookup == null || !a.rb || a.simplePhysics) return;
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached()) continue;
                var t = p.transform.Find(Centre);
                if (!t) continue;
                if (!p.rb || p.rb.gameObject != p.gameObject) continue;
                p.rb.centerOfMass = t.localPosition;
                SetSolver(p.rb);
                SectionInertia.Raise(p);
                if (p.hitPoints < 100f && p is AeroPart hit) KeepDamage(hit);
            }
            foreach (var p in a.partLookup)                     // a section lost while all were one body
                if (p is AeroPart own && own && own.parentUnit == a)
                    foreach (var link in own.Joints)
                        if (link.tensor && link.joint && (!link.connectedPart || link.connectedPart.IsDetached())) link.joint.breakForce = link.joint.breakTorque = 0f;
            // The roof section alone is too compliant as the hub of eight links.
            SetSolver(a.rb);
            a.rb.inertiaTensorRotation = Quaternion.identity;
            a.rb.inertiaTensor = HubInertia;
        }

        // CreateJoints gives every link its full strength, also where the section was hit while the aircraft was one body.
        // Same rule as AeroPart.ApplyDamage: a section below its threshold leaves at once.
        static void KeepDamage(AeroPart p)
        {
            float floor = p.GetStructuralThreshold();
            float share = Mathf.Max((p.hitPoints - floor) / (100f - floor), 0f) * 10f;
            foreach (var link in p.Joints)
                if (link.joint)
                {
                    link.joint.breakForce = link.breakForce * share;
                    link.joint.breakTorque = link.breakTorque * share;
                }
        }

        // Native AeroJob samples a chart every 2.8125 degrees. The profiles are written at those nodes in radians: 0 spare (a thin wing for stores that ask for
        // it), 1 rotor pylon (thick, blunt trailing edge), 2 body.
        // slope, peak lift, attached limit, separated limit, profile drag, induced drag factor, separated lift
        static readonly float[][] Profiles =
        {
            new[] { 4.60f, 1.62f, .400f, .720f, .0100f, .050f, 1.05f },
            new[] { 2.40f,  .95f, .380f, .800f, .0200f, .130f, 1.00f },
            new[] { 1.10f,  .70f, .600f, 1.100f, .0060f, .300f,  .90f },
        };
        static readonly string[] ProfileNames = { "MH47_Wing", "MH47_Pylon", "MH47_Body" };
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

        // Native fly-by-wire of the helicopters (HeloControlsFilter): x pitch, y yaw, z roll. Direct gain, full-stick rates in rad/s, integral of the rate
        // error, derivative. The numbers of the stock machine give a tandem of this length a slow wallow in pitch and yaw (QA/verify_controls.py).
        static readonly float[] FilterDirect = { 2.0f, 2.0f, 2.0f };
        internal static readonly float[] FilterRates = { .45f, .55f, .55f };
        static readonly float[] FilterIntegral = { 2.0f, 1.0f, 1.5f };
        static readonly float[] FilterDerivative = { .02f, .02f, .02f };
        const float Weathervane = .4f, WeathervaneStart = 25f, WeathervaneFull = 45f;
        internal static float RatePitch => FilterRates[0];
        internal static float RateYaw => FilterRates[1];
        internal static float RateRoll => FilterRates[2];
        // Attitude loops of the computer pilot (AutopilotHelo, HoverController), per degree of error.
        internal static readonly float[] HoverPitch = { .040f, .004f, .5f };
        internal static readonly float[] HoverYaw = { .050f, .002f, 1.2f };
        internal static readonly float[] HoverRoll = { .030f, .002f, .4f };
        // ControlsFilter.AutoHover: attitude and altitude hold of the hover key.
        internal static readonly float[] HoverHold = { .25f, .001f, .1f };
        static readonly float[] HeightHold = { .01f, 0f, .005f };
        internal const float ClimbSense = 5f;        // climb rate of the native auto hover for each unit of the lever off the middle, m/s (stock 8: too quick for this rotor)
        internal const float HoverThrottle = .5f;    // collective stick at which the machine hovers: Rotors shapes the lever so that this is true at every weight
        // Tangent of the largest lean of the computer pilot (stock helicopter .4 = 22 degrees): a 30 m machine at 24 t does with 14.
        internal const float PilotLean = .25f;

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(0), Polar(1), Polar(2) };
            param.aircraftGLimit = FlightLimits.MaxG;
            param.verticalLanding = true;
            param.maxSpeed = FlightLimits.PilotSpeed;
            param.cornerSpeed = 50f;
            param.PIDReferenceAirspeed = 60f;
            param.takeoffDistance = 0f;
            param.takeoffSpeed = 0f;
            param.approachSpeed = 40f;
            param.landingSpeed = 15f;
            param.shortLandingSpeed = 15f;
            param.turningRadius = 500f;
            param.groundTurningRadius = 12f;
            param.cruiseThrottle = .7f;
            param.minimumRadarAlt = 50f;
            param.DefaultFuelLevel = .5f;
            param.levelBias = .15f;
            param.hoverTiltFactor = .2f;
            var filter = a.GetComponentInChildren<HeloControlsFilter>(true);
            var fbw = Read<object>(filter, "heloFlyByWire");
            Vector3 Axes(float[] v) => new Vector3(v[0], v[1], v[2]);
            PIDFactors Loop(float[] v) => new PIDFactors(v[0], v[1], v[2]);
            Put(fbw, "Enabled", true);
            Put(fbw, "gLimit", FlightLimits.CommandG);
            Put(fbw, "directControlFactor", Axes(FilterDirect));
            Put(fbw, "maxAngularVel", Axes(FilterRates));
            Put(fbw, "pFactor", Axes(FilterIntegral));
            Put(fbw, "dFactor", Axes(FilterDerivative));
            Put(fbw, "yawWeathervaneStrength", Weathervane);
            Put(fbw, "yawWeathervaneMinSpeed", WeathervaneStart);
            Put(fbw, "yawWeathervaneMaxSpeed", WeathervaneFull);
            Put(filter, "tailRotor", null);             // no tail rotor: AutopilotHelo would take a missing one for a failure
            var hold = Read<object>(filter, "autoHover");
            Put(hold, "attitudePIDFactors", Loop(HoverHold));
            Put(hold, "altitudePIDFactors", Loop(HeightHold));
            Put(hold, "hoverBaseThrottle", HoverThrottle);
            Put(hold, "climbSensitivity", ClimbSense);
            var pilot = a.GetComponentInChildren<AutopilotHelo>(true);
            Put(pilot, "maxTilt", PilotLean);
            Put(pilot, "compoundHelo", false);
            Put(pilot, "tailRotor", null);
            var hover = Read<object>(pilot, "hoverController");
            Put(hover, "pitchHoverPID", Loop(HoverPitch));
            Put(hover, "yawHoverPID", Loop(HoverYaw));
            Put(hover, "rollHoverPID", Loop(HoverRoll));
            Put(hover, "hoverThrottle", HoverThrottle);
        }

        internal static void InstallAiGuard(Harmony harmony)
        {
            Rotors.InstallHooks(harmony);
            FlightLimits.InstallHooks(harmony);
            HoverAssist.InstallHooks(harmony);
            AiApproach.InstallHooks(harmony);
        }
    }
}
