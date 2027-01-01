// B-58M: masses, fuel, aerodynamic strips, joints, damage limits and handling of the 32 parts.
// The Region and Link tables are the only copy of these numbers. The Python checks read them from this file.
// Positions are art metres: x right, station aft of the nose tip, h above the nose tip.
// Source/QA/verify_balance.py proves balance, handling and links, verify_controls.py the signs of the surfaces, flightmodel.py the performance.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace B58
{
    internal static partial class Flight
    {
        internal const float DryKg = 25200f;
        internal const float FuelKg = 26000f;
        internal const float MaxKg = 80000f;
        const float AreaM2 = 143.0f;             // all strips but fin and rudder: the real reference area
        const float G = FlightLimits.CommandG, StructureG = FlightLimits.MaxG;
        const float Corner = 215f;
        const string Centre = "B58_MassFrame";

        // One J79-GE-5 of four: 46.3 kN dry, 69.4 kN with reheat. The game adds reheat outside the altitude curve and the speed knee:
        // ReheatThrust * clamp(density, .4, 1). ReheatBonus (FlightLimits.cs) raises it with speed high up.
        internal const float DryThrust = 46300f, ReheatThrust = 23100f;
        internal const float MaxThrust = DryThrust, Reheat = ReheatThrust;
        // Turbojet.maxSpeed at sea level. FlightLimits raises it with height.
        internal const float ThrustKnee = 340f;
        static readonly float[] ThrustHeights = { 0f, 3000f, 6000f, 9000f, 11000f, 13000f, 15000f, 18000f, 20000f };
        static readonly float[] ThrustShare   = { 1f, .82f, .64f, .46f, .36f, .275f, .20f, .10f, .04f };
        internal static AnimationCurve AltitudeThrust()
        {
            var curve = new AnimationCurve();
            for (int i = 0; i < ThrustHeights.Length; i++) curve.AddKey(new Keyframe(ThrustHeights[i], ThrustShare[i]));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }

        // Hub body only, kg m^2 (pitch, yaw, roll). The other 31 bodies bring their own tensors.
        static readonly Vector3 HubInertia = new Vector3(60000f, 70000f, 25000f);
        // Joints of 20 and more passes turn into hinges on game 0.35 unless Joints035 holds them (Plugin.Awake). Every pass costs 1.7 us per aircraft in full physics.
        internal const int PositionPasses = 80, VelocityPasses = 8;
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
        // Strips with the wing profile. The elevons keep the setting of the wing but have the profile of a hinged surface.
        static bool IsWing(string key) => key == "wing1_" || key == "wing2_" || key == "wing3_";
        static bool IsTrailing(string key) => key == "elevonI_" || key == "elevonO_";
        // Thin skin without a frame of its own behind it: a blast tears it off where the wing still holds.
        static bool IsLight(string key) => IsTrailing(key) || key == "tailcone" || key == "nozzleI_" || key == "nozzleO_";
        static bool IsUpright(string key) => key == "fin" || key == "rudder";

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "B58")
                throw new InvalidOperationException("B-58 setup requires the private inactive B58 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["B58"];
            float dry = 0, fuel = 0, planArea = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Read<GameObject[]>(parts["intakeI_L"], "disintegrationEffects");
            var medium = Read<GameObject[]>(parts["fuselage_R"], "disintegrationEffects");
            // Start from a flat list, so that no carrier is still a child of the part it is about to carry.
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
                    // The game reads this frame in both modes: Rigidbody of the part (CreateRB) and sum of one body (PartMerger).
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
                        SetTank(cell, key);
                        fuel += tankKg;
                    }
                    p.SetWingArea(area);
                    if (!IsUpright(key)) planArea += area;
                    p.dragArea = drag;
                    // AeroJob applies forces at the rigidbody mass centre and adds the
                    // rotated offset as torque. The marker itself is not the lever arm.
                    var lift = Frame("B58_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    // Fin and rudder stand upright on the centre line, their normal points to the left.
                    bool wing = IsWing(key);
                    float incidence = wing || IsTrailing(key) ? WingIncidence : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(IsUpright(key) ? 90f : 0f, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    // 0 wing, 1 fin and hinged surface, 2 body.
                    Put(p, "airfoil", IsTrailing(key) || IsUpright(key) ? 1 : wing ? 0 : 2);
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(lift.position - com));
                    // 0.35 adds the offset to this marker for an aircraft that flies as one body (AI away from the camera),
                    // so the marker belongs to the mass centre, as on the stock aircraft. Full physics uses only the offset.
                    lift.position = com;
                    if (support != null)
                    {
                        var parent = parts[support.EndsWith("_", StringComparison.Ordinal)
                            ? support + (sign < 0 ? "L" : "R") : support];
                        // The transform parent is the damage carrier: a lost carrier takes its children.
                        p.transform.SetParent(parent.transform, true);
                        if (p.Joints.Length == 0) throw new InvalidOperationException("No link on " + name);
                        var link = p.Joints[0];
                        // Every link closes on the carrier, so its load is that of the whole branch behind it.
                        link.connectedPart = parent;
                        // As on every stock fighter: the link to the carrier has no tensor, so a torn-off section keeps what it
                        // carries. Stock tensors sit on second links only, which ours has not.
                        link.tensor = null;
                        p.Joints = new[] { link };
                    }
                    SetStructure(p, key, small, medium);
                }
                if (x > 0) { Build(key + "L", -1); Build(key + "R", 1); }
                else Build(key, 0);
            }

            // Owner, carrier, x, station, height, dry kg, fuel kg, m^2, drag, lift station.
            // Paired owner rows are per side. A carrier stands before what it carries.
            // The mass centre of the hub is where the game hangs the stores of both bays and of the belly (Hardpoint.ModifyMass): it stands on the
            // mass centre of the aircraft, so no load moves the balance. The lift stations are not the quarter chord: the game has no downwash.
            Region("B58",        null,         0f,    15.10f,  .75f, 2840f, 6200f, 19.00f, .300f, 13.00f);
            Region("fuselage_F", "B58",        0f,     9.35f,  .70f, 1850f, 2600f,  3.00f, .180f,  9.00f);
            Region("cockpit",    "fuselage_F", 0f,     5.40f,  .60f, 1750f,    0f,  2.00f, .220f,  5.40f);
            Region("nose",       "cockpit",    0f,     1.95f,  .10f,  850f,    0f,   .50f, .100f,  2.10f);
            Region("fuselage_R", "B58",        0f,    22.90f,  .95f,  900f,  600f,  2.60f, .180f, 22.60f);
            Region("tailcone",   "fuselage_R", 0f,    26.60f, 1.25f,  250f,    0f,   .30f, .060f, 26.60f);
            Region("fin",        "fuselage_R", 0f,    25.80f, 3.60f,  500f,    0f, 11.60f, .060f, 25.10f);
            Region("rudder",     "fin",        0f,    27.60f, 3.95f,   60f,    0f,  3.90f, .015f, 27.40f);
            Region("wing1_",     "B58",        1.85f, 15.70f,  .85f, 1180f, 5900f, 24.10f, .060f, 13.15f);
            Region("gearbay_",   "wing1_",     2.03f, 15.60f,  .00f, 1250f,    0f,   .60f, .100f, 15.60f);
            Region("wing2_",     "wing1_",     4.25f, 17.80f,  .83f,  980f, 2400f, 17.30f, .050f, 15.90f);
            Region("wing3_",     "wing2_",     6.75f, 20.60f,  .79f,  540f,    0f,  6.80f, .020f, 19.30f);
            Region("elevonI_",   "wing1_",     2.25f, 22.20f,  .78f,  120f,    0f,  3.70f, .010f, 21.95f);
            Region("elevonO_",   "wing2_",     4.45f, 22.05f,  .79f,  150f,    0f,  5.30f, .012f, 21.85f);
            Region("engineI_",   "wing2_",     3.708f,12.15f, -.60f, 1480f,    0f,    0f,  .070f, 12.15f);
            Region("intakeI_",   "engineI_",   3.708f, 9.20f, -.80f,  260f,    0f,    0f,  .090f,  9.20f);
            Region("nozzleI_",   "engineI_",   3.708f,15.00f, -.55f,  200f,    0f,    0f,  .030f, 15.00f);
            Region("engineO_",   "wing3_",     6.604f,19.20f, -.25f, 1480f,    0f,    0f,  .070f, 19.20f);
            Region("intakeO_",   "engineO_",   6.604f,16.25f, -.45f,  260f,    0f,    0f,  .090f, 16.25f);
            Region("nozzleO_",   "engineO_",   6.604f,22.05f, -.20f,  200f,    0f,    0f,  .030f, 22.05f);

            JoinTanks(parts);
            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f || Mathf.Abs(planArea - AreaM2) > .01f)
                throw new InvalidOperationException($"B-58 mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{planArea})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 260f,
                maneuverability = StructureG, maxSpeed = 1340f
            };
            Put(a, "fuelCapacity", fuel);
            Stage.Run("handling", () => SetHandling(a, def.aircraftParameters));
            Stage.Run("donor actuators", () => RemoveDonorActuators(a, parts));
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Stage.Run("propulsion " + side, () => Propulsion(root, sign, side, parts));
                Stage.Run("surfaces " + side, () => Surfaces(root, sign, side, parts));
            }
            Stage.Run("generators", () => Generators(a, parts));
            Stage.Run("flight limits", () => FlightLimits.Install(a));      // after Propulsion: it takes the jets and the reheat stages
            Stage.Run("intake spikes", () => IntakeSpikes.Install(a, parts));
            Stage.Run("gear", () => Gear(a, parts));
            Stage.Run("tip trails", () => PlaceTipTrails(a, parts));
            Stage.Run("effects", () => PlaceEffects(a, parts));
        }

        // The donor lists its two engines as generators and its two nozzles for the exhaust sound. Here all four count: together they charge
        // at the rate of the donor (.002 per rpm for each of two), so a lost engine costs a quarter of it.
        static void Generators(Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var pods = new[] { "O_L", "I_L", "I_R", "O_R" };
            var supply = a.GetComponentInChildren<PowerSupply>(true);
            if (!supply) throw new InvalidOperationException("The donor has no power supply");
            float total = Read<float>(supply, "chargePerRPM") * Read<GameObject[]>(supply, "powerSources").Length;
            Put(supply, "powerSources", Array.ConvertAll(pods, p => parts["engine" + p].GetComponent<Turbojet>().gameObject));
            Put(supply, "chargePerRPM", total / pods.Length);
            Put(a, "nozzles", Array.ConvertAll(pods, p => parts["nozzle" + p].GetComponent<JetNozzle>()));
        }

        // breakForce (N) and breakTorque (N m) of each link. CreateJoints multiplies both by ten (AeroPart.CreateJoints).
        // One link a section carries what all links of a stock aircraft carry across the same cut: at least 3.3 times the worst load of
        // verify_balance.py. The wing sections hold 17 to 24 times: the shock of a warhead acts on every section in the one step before the
        // damage is counted, and at 8 to 11 times it tore both wings off after a hit over the tail (blast.py). Below 26 times a shot-up
        // wing still parts: at the worst load with 13 of its 300 points left.
        static Vector2 Link(string key)
        {
            switch (key)
            {
                case "fuselage_F": return new Vector2( 900000f, 2500000f);
                case "cockpit":    return new Vector2( 500000f, 1200000f);
                case "nose":       return new Vector2( 150000f,  250000f);
                case "fuselage_R": return new Vector2( 600000f, 1800000f);
                case "tailcone":   return new Vector2(  60000f,   80000f);
                case "fin":        return new Vector2( 350000f,  900000f);
                case "rudder":     return new Vector2( 100000f,  120000f);
                case "wing1_":     return new Vector2( 900000f, 3000000f);
                case "gearbay_":   return new Vector2(1200000f, 2000000f);
                case "wing2_":     return new Vector2( 900000f, 2400000f);
                case "wing3_":     return new Vector2( 320000f,  400000f);
                case "elevonI_":   return new Vector2( 150000f,  200000f);
                case "elevonO_":   return new Vector2( 150000f,  250000f);
                case "engineI_":   return new Vector2( 300000f,  700000f);
                case "engineO_":   return new Vector2( 300000f,  700000f);
                case "intakeI_":   return new Vector2(  90000f,  120000f);
                case "intakeO_":   return new Vector2(  90000f,  120000f);
                case "nozzleI_":   return new Vector2( 150000f,  150000f);
                case "nozzleO_":   return new Vector2( 150000f,  150000f);
            }
            throw new KeyNotFoundException("B-58 part without a link rating: " + key);
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
            bool control = IsTrailing(key) || key == "rudder";
            foreach (var j in p.Joints)
            {
                if (key == "B58") throw new InvalidOperationException("The hub carries, it is not carried");
                var rating = Link(key);
                j.anchor = null;
                j.solverIterations = PositionPasses;
                j.breakForce = rating.x;
                j.breakTorque = rating.y;
            }
            if (key == "B58") p.Joints = Array.Empty<PartJoint>();
            // No part of a stock aircraft is critical: it is lost with its pilot. A critical hub ended the flight at the first hit near it.
            Put(p, "criticalPart", false);
            // Joint strength falls linearly from hp 100 to zero at the structural threshold. Below the
            // integrity threshold the part itself breaks up into debris (as on the FS-12, never its hub).
            Put(p, "structuralThreshold", Threshold(key));
            Put(p, "integrityThreshold", control || key == "cockpit" || key == "B58" ? -1000000f : IsWing(key) ? -300f : -100f);
            // Extra drag of the open bulkhead, left on the carrier when the part goes (values of the FS-12).
            Put(p, "streamlining", key == "nose" ? 1.8f : key == "wing2_" ? .9f : 0f);
            Put(p, "impactDamage", new ImpactDamage { threshold = (20f) * 9.81f, multiplier = 1f / 9.81f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 300 ? small : medium);
            // Bands of the stock fighters. The wing takes a blast like the fuselage of the FS-20 and rounds like the FB-14: softer skin over a longer way
            // to the threshold, about 1.5 times the gunfire of the other sections. The light sections take a blast like nose and cheeks of the fighters.
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = 15f, pierceTolerance = IsWing(key) ? 5f : 10f, blastArmor = 60f, blastTolerance = IsWing(key) ? 7f : IsLight(key) ? 3.5f : 5f,
                fireArmor = 0f, fireTolerance = 1f, overpressureLimit = 5f
            });
        }
        // Hit points at which a link has lost all its strength. Zero on every part of the FS-20. The FS-12 fuselage and the KR-67
        // cockpit have -200: the primary barrel bends later than the skin around it. So does the wing: the many spars of the delta run through under
        // the body and carry engines and legs, and the whole trailing edge sees a charge over the tail (7 m, 160 to 220 points). At 0 such a hit took
        // both wings at the root, 28 of 32 sections; now tail and elevons, 8 (Source/QA/blast.py).
        internal static float Threshold(string key) => key == "cockpit" ? -100f : key == "fuselage_F" || key == "fuselage_R" ? -50f : IsWing(key) ? -200f : 0f;

        // Fuel cells of the FS-12 and FS-20: a leak from 60 hit points down (50 in the centre body), .2 kg/s per point, fire on
        // any penetrating or blast damage once it leaks. The donor's forward cell alone had weaker walls.
        static void SetTank(FuelTank cell, string key)
        {
            Put(cell, "leakThreshold", key == "B58" ? 50f : 60f);
            Put(cell, "leakPerHP", .2f);
            Put(cell, "maxLeakRate", 50f);
            Put(cell, "ruptureGMin", 50f); Put(cell, "ruptureGMax", 500f);
            Put(cell, "ignitionGMin", 50f); Put(cell, "ignitionGMax", 500f);
            Put(cell, "ignitionPierceMin", 1f); Put(cell, "ignitionPierceMax", 4f);
            Put(cell, "ignitionBlastMin", 1f); Put(cell, "ignitionBlastMax", 4f);
            Put(cell, "fireIntensity", 1.5f);
        }

        // A cell that is torn off opens the cells it was plumbed to, inboard only, as on the FS-12.
        static void JoinTanks(Dictionary<string,UnitPart> parts)
        {
            FuelTank Cell(string name) => parts[name].GetComponent<FuelTank>();
            foreach (var pair in parts)
            {
                var cell = pair.Value.GetComponent<FuelTank>();
                if (!cell) continue;
                string side = pair.Key.Substring(pair.Key.Length - 1);
                string inboard = pair.Key.StartsWith("wing2_", StringComparison.Ordinal) ? "wing1_" + side
                    : pair.Key == "B58" ? null : "B58";
                Put(cell, "connectedTanks", inboard == null ? Array.Empty<FuelTank>() : new[] { Cell(inboard) });
            }
        }

        /// <summary>Centre of gravity of the whole aircraft, metres aft of the nose tip, from the mass centres of the sections. Aircraft.GetCenterOfMass
        /// adds the centre of the shared body to every section as long as the aircraft flies as one body.</summary>
        internal static float Station(Aircraft a)
        {
            var root = a.transform;
            var origin = root.position;
            var sum = Vector3.zero;
            float kg = 0f;
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached()) continue;
                var t = p.transform.Find(Centre);
                if (!t) continue;
                sum += p.mass * (t.position - origin);
                kg += p.mass;
            }
            return Rig.Datum - (kg > 0f ? root.InverseTransformDirection(sum / kg).z : 0f);
        }

        // Read-back for the first game runs: what PhysX really holds after the change, four times for each kind of physics in a session.
        static int toldFull, toldMerged;
        static void Tell(Aircraft a)
        {
            if (a.simplePhysics ? toldMerged >= 4 : toldFull >= 4) return;
            if (a.simplePhysics) toldMerged++; else toldFull++;
            var root = a.transform;
            var bodies = new List<Rigidbody>();
            int parts = 0, links = 0, open = 0, tanks = 0, least = int.MaxValue, most = 0;
            float kg = 0f, fuel = 0f, x = 0f, y = 0f, z = 0f;
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached()) continue;
                parts++;
                if (p.rb && !bodies.Contains(p.rb)) bodies.Add(p.rb);
                if (p.TryGetComponent<FuelTank>(out var cell)) { tanks++; fuel += cell.fuelMass; }
                if (p is AeroPart q) foreach (var link in q.Joints) { if (link.joint is FixedJoint) links++; else open++; }
            }
            var middle = Vector3.zero;
            foreach (var b in bodies) { kg += b.mass; middle += b.mass * b.transform.TransformPoint(b.centerOfMass); }
            middle /= Mathf.Max(kg, 1f);
            foreach (var b in bodies)
            {
                least = Mathf.Min(least, b.solverIterations); most = Mathf.Max(most, b.solverIterations);
                var turn = Quaternion.Inverse(root.rotation) * b.transform.rotation * b.inertiaTensorRotation;
                Vector3 r = root.InverseTransformDirection(b.transform.TransformPoint(b.centerOfMass) - middle), own = b.inertiaTensor;
                Vector3 e0 = turn * Vector3.right, e1 = turn * Vector3.up, e2 = turn * Vector3.forward;
                x += own.x * e0.x * e0.x + own.y * e1.x * e1.x + own.z * e2.x * e2.x + b.mass * (r.y * r.y + r.z * r.z);
                y += own.x * e0.y * e0.y + own.y * e1.y * e1.y + own.z * e2.y * e2.y + b.mass * (r.x * r.x + r.z * r.z);
                z += own.x * e0.z * e0.z + own.y * e1.z * e1.z + own.z * e2.z * e2.z + b.mass * (r.x * r.x + r.y * r.y);
            }
            a.TryGetComponent<ReheatBonus>(out var reheat);
            Log.Info($"flight read-back, {(a.simplePhysics ? "one body" : "full physics")}{(a.LocalSim ? "" : ", remote copy")}: {parts} parts, {bodies.Count} bodies, {kg:0} kg (parts {a.GetMass():0}), " +
                $"centre s {Rig.Datum - root.InverseTransformPoint(middle).z:0.000} (Station {Station(a):0.000}), tensor {x / 1000f:0.0}/{y / 1000f:0.0}/{z / 1000f:0.0} t m2, hub body {a.rb.inertiaTensor / 1000f}, " +
                $"passes {least}-{most}, {links} fixed joints, {open} without, {tanks} tanks with {fuel:0} kg, reheat {(reheat ? string.Join("+", reheat.rated) + " N x " + reheat.Factor.ToString("0.00") : "missing")}");
        }

        static void Hold(Rigidbody body, Vector3 tensor)
        {
            body.inertiaTensorRotation = Quaternion.identity;
            body.inertiaTensor = tensor;
        }

        /// <summary>After every change between separate bodies and one body (SetComplexPhysics, SetSimplePhysics, RecalcInertiaTensor).</summary>
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "B58" || a.partLookup == null || !a.rb) return;
            if (a.simplePhysics) { MergedBody.Join(a); Tell(a); return; }
            MergedBody.Leave(a);
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached() || !p.rb || p.rb.gameObject != p.gameObject) continue;
                var t = p.transform.Find(Centre);
                if (!t) throw new InvalidOperationException("B-58 part without a mass centre: " + p.name);
                p.rb.centerOfMass = t.localPosition;        // the game has just reset that of the hub
                SetSolver(p.rb);
                if (p.hitPoints < 100f && p is AeroPart hit) KeepDamage(hit);
            }
            // The centre-section hull alone is too compliant as a joint hub.
            Hold(a.rb, HubInertia);
            Tell(a);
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

        /// <summary>
        /// The aircraft while all its sections share one Rigidbody (Aircraft.SetSimplePhysics: computer-flown aircraft far from the
        /// camera, copies of other machines). Game 0.35 gives that body mass and mass centre, gives each section its own airspeed and
        /// applies its force at its own lift point (AeroPart.UpdateJobFields, ApplyJobFields). Nothing of that may be added again here.
        /// What stays is the hub: the game counts it as a ball of its collision box, this class with HubInertia; the drift of centre
        /// and inertia while fuel burns; and the speed of the mass centre when it moves from the hub to the centre of the sum.
        /// </summary>
        internal sealed class MergedBody : MonoBehaviour
        {
            const float Beat = .5f;             // seconds between two sums; the game itself follows the mass with every change
            Aircraft aircraft;
            Rigidbody body;
            UnitPart[] parts;
            float[] kg;
            Vector3[] at;                       // mass centres of the sections in aircraft axes
            Vector3 centre;                     // mass centre of the sum
            float next;

            internal static void Join(Aircraft a)
            {
                if (!a.TryGetComponent<MergedBody>(out var m)) { m = a.gameObject.AddComponent<MergedBody>(); m.enabled = false; }
                if (!m.enabled) m.Collect(a);
                m.Refresh();
            }
            void Collect(Aircraft a)
            {
                aircraft = a; body = a.rb;
                var root = a.transform;
                int n = a.partLookup.Count, hub = -1;
                parts = new UnitPart[n]; kg = new float[n]; at = new Vector3[n];
                for (int i = 0; i < n; i++)
                {
                    var p = a.partLookup[i];
                    if (!p || p.parentUnit != a || p.IsDetached()) continue;
                    var t = p.transform.Find(Centre);
                    if (!t) throw new InvalidOperationException("B-58 part without a mass centre: " + p.name);
                    parts[i] = p; at[i] = root.InverseTransformPoint(t.position);
                    if (p.gameObject == a.gameObject) hub = i;
                }
                if (hub < 0) throw new InvalidOperationException("B-58 without its centre body");
                enabled = true;
                Refresh();
                // Rigidbody.velocity is that of the mass centre, which now moves from the hub to the centre of the sum.
                if (a.LocalSim) body.velocity += Vector3.Cross(body.angularVelocity, root.rotation * (centre - at[hub]));
            }
            /// <summary>After SetComplexPhysics: the hub is a body of its own again and gets the speed of its own mass centre.</summary>
            internal static void Leave(Aircraft a)
            {
                if (!a.TryGetComponent<MergedBody>(out var m) || !m.enabled) return;
                m.enabled = false;
                if (a.LocalSim) m.body.velocity += Vector3.Cross(m.body.angularVelocity, a.transform.rotation * (a.transform.Find(Centre).localPosition - m.centre));
            }
            void FixedUpdate()
            {
                if (Time.fixedTime < next) return;
                if (!aircraft || !body || !aircraft.simplePhysics) { enabled = false; return; }
                Refresh();
            }
            /// <summary>Mass, centre and inertia of what is still attached.</summary>
            internal void Refresh()
            {
                next = Time.fixedTime + Beat;
                var own = HubInertia;
                for (int i = 0; i < parts.Length; i++)
                {
                    var p = parts[i];
                    kg[i] = !p || p.IsDetached() ? 0f : p.mass;
                    if (kg[i] <= 0f || p.gameObject == aircraft.gameObject) continue;
                    float radius = p.GetAverageRadius();
                    own += Vector3.one * (.4f * kg[i] * radius * radius);           // the game's own rule for a section
                }
                Sum(kg, at, own, out float total, out var middle, out var tensor);
                if (total <= 0f) return;
                centre = middle;
                body.mass = total;
                body.centerOfMass = middle;
                body.inertiaTensorRotation = Quaternion.identity;
                body.inertiaTensor = tensor;
            }
            // The products of inertia stay out: they tilt the principal axes by about 1 degree.
            internal static void Sum(float[] kg, Vector3[] at, Vector3 own, out float total, out Vector3 middle, out Vector3 tensor)
            {
                total = 0f; middle = Vector3.zero; tensor = own;
                for (int i = 0; i < kg.Length; i++) { total += kg[i]; middle += at[i] * kg[i]; }
                if (total <= 0f) return;
                middle /= total;
                for (int i = 0; i < kg.Length; i++)
                {
                    var r = at[i] - middle;
                    tensor += kg[i] * (Vector3.one * r.sqrMagnitude - Vector3.Scale(r, r));
                }
            }
        }

        // The wing sits .7 degrees nose up in the parked frame (shape.wing_mid).
        internal const float WingIncidence = .7f;

        // Native AeroJob samples a chart every 2.8125 degrees. The three profiles are written at those
        // nodes in radians: 0 wing, 1 fin and hinged surfaces, 2 body with its shoulders. A thin delta of 60 degrees: low slope, no stall
        // before 30 degrees because the leading edge vortex holds, much drag with lift.
        // slope, peak lift, attached limit, separated limit, profile drag, induced drag factor, separated lift
        static readonly float[][] Profiles =
        {
            new[] { 2.60f, 1.25f, .560f, 1.05f, .0050f, .200f, 1.05f },
            new[] { 2.90f, 1.30f, .550f, 1.00f, .0060f, .180f, 1.10f },
            new[] { 2.60f, 1.40f, .700f, 1.15f, .0060f, .200f, 1.05f },
        };
        static readonly string[] ProfileNames = { "B58_Wing", "B58_Tail", "B58_Body" };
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
            param.airfoils = new[] { Polar(0), Polar(1), Polar(2) };
            param.aircraftGLimit = StructureG;
            param.cornerSpeed = Corner;
            param.PIDReferenceAirspeed = Corner;
            param.takeoffDistance = 2000f;
            param.takeoffSpeed = 110f;
            param.approachSpeed = 90f;
            param.landingSpeed = 126f;          // at MaxKg; the AI scales it with sqrt(mass / maxWeight)
            param.shortLandingSpeed = 120f;
            param.turningRadius = 3000f;
            param.groundTurningRadius = 24f;
            param.cruiseThrottle = .85f;
            param.minimumRadarAlt = 150f;
            param.DefaultFuelLevel = .6f;
            param.levelBias = .2f;
            param.verticalLanding = false;
            param.maxSpeed = 750f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .35f);
            Put(fbw, "maxRollAngularVel", 3.8f);
            Put(fbw, "maxRollSpeed", 300f);
            Put(fbw, "takeoffSpeed", 85f);
            Put(fbw, "postStallManeuverSpeed", Corner);
            Put(fbw, "rollTightness", 1.80f);
            Put(fbw, "rollTrimRate", .01f);
            Put(fbw, "rollTrimLimit", .1f);
            Put(fbw, "yawTightness", 1.5f);
            Put(fbw, "yawWeathervaning", 0f);       // these three as on the donor; the checks count on them
            Put(fbw, "opacity", 1f);
            Put(fbw, "inputSmoothing", Vector3.zero);
            Put(fbw, "alphaLimiter", FlightLimits.CommandAlpha);
            Put(fbw, "alphaLimiterStrength", .20f);
            Put(fbw, "pFactorFast", 8f);
            Put(fbw, "iFactor", 0f);
            Put(fbw, "dFactorFast", 2f);
            var auto = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(auto, "bankLimit", 85f);         // the donor fighter may roll inverted
            Put(Read<object>(auto, "forwardFlightController"), "referenceAirspeed", Corner);
        }

        internal static void InstallAiGuard(Harmony harmony)
        {
            AiApproach.Install(harmony);
        }
    }
}
