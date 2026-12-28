// F-15EX: masses, fuel, aerodynamic strips, joints, damage limits and handling of the 36 parts.
// The Region and Link tables are the only copy of these numbers. The Python checks read them from this file.
// Positions are art metres: x right, station aft of the nose tip, h above the nose tip.
// Sources: Design/notes/rulings.md T1 (carriers), T2 (masses), R25 to R35, Design/notes/flight.md sections 2 to 8.
// Source/QA/verify_balance.py proves them against the presets, verify_controls.py proves the signs of the surfaces.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace F15EX
{
    internal static partial class Flight
    {
        internal const float DryKg = 18140f;
        internal const float FuelKg = 10212f;
        internal const float MaxKg = 36741f;
        const float AreaM2 = 72.56f;             // all strips
        const float G = FlightLimits.CommandG, StructureG = FlightLimits.MaxG;
        const float Corner = 180f;
        const string Centre = "F15EX_MassFrame";

        // One F110-GE-129. Two Turbojets of the donor, one on each engine_ part. The game adds reheat outside the altitude curve
        // and the speed knee: ReheatThrust * clamp(density, .4, 1). ReheatBonus (FlightLimits.cs) raises it above Mach 1.
        internal const float DryThrust = 76300f, ReheatThrust = 54700f;
        internal const float MaxThrust = DryThrust, Reheat = ReheatThrust;
        // Turbojet.maxSpeed at sea level. FlightLimits raises it with height.
        internal const float ThrustKnee = 338f;
        static readonly float[] ThrustHeights = { 0f, 3000f, 6000f, 9000f, 11000f, 13000f, 15000f, 18000f, 20000f };
        static readonly float[] ThrustShare   = { 1f, .82f, .63f, .45f, .35f, .265f, .185f, .09f, .03f };
        internal static AnimationCurve AltitudeThrust()
        {
            var curve = new AnimationCurve();
            for (int i = 0; i < ThrustHeights.Length; i++) curve.AddKey(new Keyframe(ThrustHeights[i], ThrustShare[i]));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }

        // Hub body only, kg m^2 (pitch, yaw, roll). The other 35 bodies bring their own tensors. Whole aircraft at half fuel: 370 / 452 / 94 t m^2.
        static readonly Vector3 HubInertia = new Vector3(20000f, 24000f, 8000f);
        // A boom hull is so slim that it has 16 kg m^2 in roll and carries fin, rudder and stabilator. The lift of the stabilator rolled it against the fin and the
        // solver never closed that gap: 11 mm in launch E4. With these values it stays under 1.5 mm (offline rig of 36 bodies, ruling A18), with fewer
        // passes, and the whole aircraft gains .4 % in roll. No fuel in these three parts, so the tensors are constant.
        static readonly Vector3 BoomInertia = new Vector3(340f, 345f, 200f), RearInertia = new Vector3(2000f, 2000f, 550f);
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
        // Strips with the wing profile. Flap and aileron keep the setting of the wing but have the profile of a tail.
        static bool IsWing(string key) => key == "wing1_" || key == "wing2_" || key == "wingtip_";
        static bool IsTrailing(string key) => key == "flap_" || key == "aileron_";

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "F15EX")
                throw new InvalidOperationException("F-15EX setup requires the private inactive F15EX prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["F15EX"];
            float dry = 0, fuel = 0, planArea = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Read<GameObject[]>(parts["intake_L"], "disintegrationEffects");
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
                    planArea += area;
                    p.dragArea = drag;
                    // AeroJob applies forces at the rigidbody mass centre and adds the
                    // rotated offset as torque. The marker itself is not the lever arm.
                    var lift = Frame("F15EX_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    // Fins and rudders stand upright: Cant is 0. Their normal points to the left on both sides.
                    bool fin = key == "fin_" || key == "rudder_";
                    bool wing = IsWing(key);
                    float bank = fin ? 90f - sign * Cant : 0f;
                    float incidence = wing || IsTrailing(key) ? WingIncidence : key == "elevator_" ? TailIncidence : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    // 0 wing, 1 tail and hinged surface, 2 body.
                    Put(p, "airfoil", IsTrailing(key) || fin || key == "elevator_" ? 1 : wing ? 0 : 2);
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
                        // Every link closes on the carrier (ruling C3), so its load is that of the whole branch behind it.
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
            // The lift stations are not the quarter chord: the game has no downwash, and true points would leave .8 m of margin (R27).
            Region("F15EX",       null,         0f,   10.90f,  .30f, 1630f, 1247f, 4.40f, .150f,  8.80f);
            Region("fuselage_F",  "F15EX",      0f,    7.90f,  .40f, 1450f, 1780f, 2.40f, .130f,  7.60f);
            Region("cockpit",     "fuselage_F", 0f,    4.78f,  .50f, 1950f,    0f, 1.40f, .200f,  4.97f);
            Region("nose",        "cockpit",    0f,    1.60f,  .20f,  700f,    0f, .24f, .080f,  1.60f);
            Region("fuselage_R",  "F15EX",      0f,   14.00f,  .25f,  600f,    0f, .6f, .090f, 13.80f);
            Region("beaver",      "fuselage_R", 0f,   15.60f,  .05f,  100f,    0f, .12f, .030f, 15.60f);
            Region("duct_",       "F15EX",      1.10f, 10.10f, .15f,  300f,    0f, .85f, .070f,  9.40f);
            Region("intake_",     "duct_",      1.10f,  6.90f, .10f,  400f,    0f, 1.10f, .120f,  6.90f);
            Region("gearbay_",    "F15EX",      1.15f, 11.20f, -.10f, 600f,    0f, 1.20f, .090f, 10.70f);
            Region("cft_",        "F15EX",      1.85f, 10.80f, .20f,  980f, 2130f, .9f, .070f, 10.00f);
            Region("engine_",     "fuselage_R", .705f, 14.90f, .23f, 1700f,    0f,    0f,  .085f, 14.90f);
            Region("nozzle_",     "engine_",    .705f, 17.35f, .24f,  180f,    0f,    0f,  .065f, 17.35f);
            Region("boom_",       "fuselage_R", 1.75f, 16.40f, .35f,  215f,    0f, .3f, .040f, 16.30f);
            Region("wing1_",      "F15EX",      3.00f, 11.70f, .65f,  630f,  950f,  8.60f, .020f, 10.15f);
            Region("wing2_",      "wing1_",     4.90f, 13.00f, .62f,  280f, 512.5f, 4.60f, .012f, 11.65f);
            Region("wingtip_",    "wing2_",     6.20f, 13.95f, .60f,   45f,    0f,  1.40f, .008f, 13.60f);
            Region("flap_",       "wing1_",     3.00f, 14.50f, .62f,   65f,    0f,  1.10f, .006f, 14.30f);
            Region("aileron_",    "wing2_",     4.80f, 14.75f, .60f,   45f,    0f,  1.90f, .005f, 14.55f);
            Region("fin_",        "boom_",      1.75f, 16.60f, 1.95f, 175f,    0f,  4.30f, .014f, 16.43f);
            Region("rudder_",     "fin_",       1.75f, 17.60f, 1.95f,  40f,    0f,   .95f, .006f, 17.50f);
            Region("elevator_",   "boom_",      3.05f, 17.55f, .35f,  200f,    0f,  4.50f, .014f, 17.15f);

            JoinTanks(parts);
            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f || Mathf.Abs(planArea - AreaM2) > .01f)
                throw new InvalidOperationException($"F-15EX mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{planArea})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 230f,
                maneuverability = StructureG, maxSpeed = 1400f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            RemoveDonorActuators(a, parts);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Propulsion(root, sign, side, parts);
                Surfaces(root, sign, side, parts);
            }
            FlightLimits.Install(a);                // after Propulsion: it takes the jets and the reheat stages
            AirBrake.Install(a, parts);
            IntakeRamps.Install(a, parts);
            Gear(a, parts);
            PlaceTipTrails(a, parts);
            PlaceEffects(a, parts);
        }

        // breakForce (N) and breakTorque (N m) of each link. CreateJoints multiplies both by ten (AeroPart.CreateJoints).
        // A stock fighter ties each section to several neighbours, we have one link each, so one link here carries what all links
        // of a stock fighter carry across the same cut (flight.md section 5, R35). cft_ and wing1_ hold their stores at 9 g as well.
        static Vector2 Link(string key)
        {
            switch (key)
            {
                case "fuselage_F": return new Vector2( 650000f,  650000f);
                case "cockpit":    return new Vector2( 550000f,  550000f);
                case "nose":       return new Vector2(  60000f,   60000f);
                case "fuselage_R": return new Vector2(1400000f, 1400000f);
                case "beaver":     return new Vector2(  60000f,   60000f);
                case "duct_":      return new Vector2( 350000f,  350000f);
                case "intake_":    return new Vector2( 300000f,  300000f);
                case "gearbay_":   return new Vector2( 650000f,  650000f);
                case "cft_":       return new Vector2( 400000f,  400000f);
                case "engine_":    return new Vector2( 920000f,  920000f);
                case "nozzle_":    return new Vector2( 200000f,  200000f);
                case "boom_":      return new Vector2( 600000f,  600000f);
                case "wing1_":     return new Vector2( 450000f,  520000f);
                case "wing2_":     return new Vector2( 200000f,  250000f);
                case "wingtip_":   return new Vector2( 150000f,  150000f);
                case "flap_":      return new Vector2( 100000f,  100000f);
                case "aileron_":   return new Vector2( 150000f,  150000f);
                case "fin_":       return new Vector2( 200000f,  200000f);
                case "rudder_":    return new Vector2(  60000f,   60000f);
                case "elevator_":  return new Vector2( 300000f,  300000f);
            }
            throw new KeyNotFoundException("F-15EX part without a link rating: " + key);
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
            bool control = key == "aileron_" || key == "flap_" || key == "elevator_" || key == "rudder_" || key == "wingtip_";
            foreach (var j in p.Joints)
            {
                if (key == "F15EX") throw new InvalidOperationException("The hub carries, it is not carried");
                var rating = Link(key);
                j.anchor = null;
                j.solverIterations = PositionPasses;
                j.breakForce = rating.x;
                j.breakTorque = rating.y;
            }
            if (key == "F15EX") p.Joints = Array.Empty<PartJoint>();
            // No part of a stock aircraft is critical: it is lost with its pilot. A critical hub ended the flight at the first hit near it.
            Put(p, "criticalPart", false);
            // Joint strength falls linearly from hp 100 to zero at the structural threshold. Below the
            // integrity threshold the part itself breaks up into debris (as on the FS-12, never its hub).
            Put(p, "structuralThreshold", Threshold(key));
            Put(p, "integrityThreshold", control || key == "cockpit" || key == "F15EX" ? -1000000f : -100f);
            // Extra drag of the open bulkhead, left on the carrier when the part goes (values of the FS-12).
            Put(p, "streamlining", key == "nose" ? 1.8f : key == "wing2_" ? .9f : 0f);
            Put(p, "impactDamage", new ImpactDamage { threshold = (20f) * 9.81f, multiplier = 1f / 9.81f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 300 ? small : medium);
            // Bands of the stock fighters (rulings F43).
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = 15f, pierceTolerance = 10f, blastArmor = 60f, blastTolerance = 5f,
                fireArmor = 0f, fireTolerance = 1f, overpressureLimit = 5f
            });
        }
        // Hit points at which a link has lost all its strength. Zero on every part of the FS-20. The FS-12 fuselage and the KR-67
        // cockpit have -200: the primary barrel bends later than the skin around it.
        internal static float Threshold(string key) => key == "cockpit" ? -100f : key == "fuselage_F" || key == "fuselage_R" ? -50f : 0f;

        // Fuel cells of the FS-12 and FS-20: a leak from 60 hit points down (50 in the centre body), .2 kg/s per point, fire on
        // any penetrating or blast damage once it leaks. The donor's forward cell alone had weaker walls.
        static void SetTank(FuelTank cell, string key)
        {
            Put(cell, "leakThreshold", key == "F15EX" ? 50f : 60f);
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
                    : pair.Key == "F15EX" ? null : "F15EX";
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
            if (!a || !a.definition || a.definition.jsonKey != "F15EX" || a.partLookup == null || !a.rb) return;
            if (a.simplePhysics) { MergedBody.Join(a); Tell(a); return; }
            MergedBody.Leave(a);
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached() || !p.rb || p.rb.gameObject != p.gameObject) continue;
                var t = p.transform.Find(Centre);
                if (!t) throw new InvalidOperationException("F-15EX part without a mass centre: " + p.name);
                p.rb.centerOfMass = t.localPosition;        // the game has just reset that of the hub
                SetSolver(p.rb);
                if (p.name == "boom_L" || p.name == "boom_R") Hold(p.rb, BoomInertia);
                else if (p.name == "fuselage_R") Hold(p.rb, RearInertia);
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
                    if (!t) throw new InvalidOperationException("F-15EX part without a mass centre: " + p.name);
                    parts[i] = p; at[i] = root.InverseTransformPoint(t.position);
                    if (p.gameObject == a.gameObject) hub = i;
                }
                if (hub < 0) throw new InvalidOperationException("F-15EX without its centre body");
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

        // The game has no downwash. The fixed nose-down setting of the tail strip stands for its mean value, so the
        // drawn stabilator flies near neutral as on the real aircraft. Cant = lean of the fins, degrees outboard: none on this aircraft.
        internal const float WingIncidence = .6f, TailIncidence = -.6f, Cant = 0f;

        // Native AeroJob samples a chart every 2.8125 degrees. The three profiles are written at those
        // nodes in radians: 0 wing, 1 tail and hinged surfaces, 2 body with its shoulders.
        // slope, peak lift, attached limit, separated limit, profile drag, induced drag factor, separated lift
        static readonly float[][] Profiles =
        {
            new[] { 4.70f, 1.42f, .420f, .850f, .0070f, .105f, 1.10f },
            new[] { 3.30f, 1.30f, .480f, .900f, .0075f, .120f, 1.25f },
            new[] { 5.00f, 2.20f, .700f, 1.15f, .0100f, .090f, 1.15f },
        };
        static readonly string[] ProfileNames = { "F15EX_Wing", "F15EX_Tail", "F15EX_Body" };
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
            param.takeoffDistance = 1400f;
            param.takeoffSpeed = 98f;
            param.approachSpeed = 88f;
            param.landingSpeed = 104f;          // at MaxKg; the AI scales it with sqrt(mass / maxWeight)
            param.shortLandingSpeed = 96f;
            param.turningRadius = 1800f;
            param.groundTurningRadius = 14f;
            param.cruiseThrottle = .85f;
            param.minimumRadarAlt = 50f;
            param.DefaultFuelLevel = .6f;
            param.levelBias = .15f;
            param.verticalLanding = false;
            param.maxSpeed = 750f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", 180f);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .75f);
            Put(fbw, "maxRollAngularVel", 7f);
            Put(fbw, "maxRollSpeed", 300f);
            Put(fbw, "takeoffSpeed", 75f);
            Put(fbw, "postStallManeuverSpeed", 190f);
            Put(fbw, "rollTightness", .80f);
            Put(fbw, "rollTrimRate", .01f);
            Put(fbw, "rollTrimLimit", .1f);
            Put(fbw, "yawTightness", 1.5f);
            Put(fbw, "yawWeathervaning", 0f);       // these three as on the donor; the checks count on them
            Put(fbw, "opacity", 1f);
            Put(fbw, "inputSmoothing", Vector3.zero);
            Put(fbw, "alphaLimiter", FlightLimits.CommandAlpha);
            Put(fbw, "alphaLimiterStrength", .06f);
            Put(fbw, "pFactorFast", 10f);
            Put(fbw, "iFactor", 0f);
            Put(fbw, "dFactorFast", 1f);
            var auto = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(auto, "bankLimit", 360f);
            Put(Read<object>(auto, "forwardFlightController"), "referenceAirspeed", 180f);
        }

        internal static void InstallAiGuard(Harmony harmony)
        {
            AiApproach.Install(harmony);
        }
    }
}
