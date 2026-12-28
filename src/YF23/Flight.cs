// YF-23: masses, fuel, aerodynamic strips, joints, damage limits and handling of the 34 parts.
// The Region and Link tables are the only copy of these numbers. The Python checks read them from this file.
// Positions are art metres: x right, station aft of the nose tip, h above the wing plane (ground -1.98).
// Sources: Design/CONTRACT.md section 2 (carriers), plan areas measured on Source/Art/shape.py, Design/notes/loads.md (results).
// Source/QA/verify_balance.py proves them against the presets, verify_controls.py proves the signs of the surfaces.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace YF23
{
    internal static partial class Flight
    {
        internal const float DryKg = 14600f;
        internal const float FuelKg = 9500f;
        internal const float MaxKg = 34000f;
        const float AreaM2 = 106.20f;            // all strips, high lift in
        const float G = FlightLimits.CommandG, StructureG = FlightLimits.MaxG;
        const float Corner = 175f;
        const string Centre = "YF23_MassFrame";

        // Two engines, numbers for each. The game adds reheat outside the altitude curve and the speed knee:
        // ReheatThrust * clamp(density, .4, 1).
        internal const float DryThrust = 105000f, ReheatThrust = 51000f;
        internal const float MaxThrust = DryThrust, Reheat = ReheatThrust;
        // Turbojet.maxSpeed at sea level. FlightLimits raises it with height.
        internal const float ThrustKnee = 340f;
        // Fuel of one engine, kg/s: idle, full dry, reheat on top. An hour at full dry power, 12 minutes in reheat (stock KR-67: 10).
        internal const float IdleFlow = .15f, DryFlow = 1.30f, ReheatFlow = 5.50f;
        internal static AnimationCurve AltitudeThrust()
        {
            var curve = new AnimationCurve();
            for (int i = 0; i < ThrustHeights.Length; i++) curve.AddKey(new Keyframe(ThrustHeights[i], ThrustShare[i]));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }
        static readonly float[] ThrustHeights = { 0f, 3000f, 6000f, 9000f, 11000f, 13000f, 15000f, 18000f, 20000f };
        static readonly float[] ThrustShare   = { 1f, .76f, .54f, .345f, .245f, .175f, .115f, .06f, .035f };

        // Hub body only, kg m^2 (pitch, yaw, roll): loads.md. The other 33 bodies bring their own tensors.
        static readonly Vector3 HubInertia = new Vector3(14000f, 20000f, 9000f);
        // Offline replay of the joint solver on the flown masses: with the floor below 96 passes leave .3 mm at 9 g, 64 leave 1.4 mm. Without it 128 passes left 8 mm (flown: 11 mm at 9 g, 17 mm at the tail on take-off).
        internal const int PositionPasses = 80, VelocityPasses = 8;
        // Least moment of inertia of three slender carriers, kg m2 about every axis. The root of a tail surface weighs 170 kg and has 9 kg m2 in roll, but holds 320 kg on an arm of 1.9 m: the solver
        // cannot hold such a pair still in any sensible number of passes. Together they add 2 % to the roll inertia of the aircraft.
        static float LeastInertia(string part) => part == "tail_L" || part == "tail_R" ? 200f : part == "wingRoot_L" || part == "wingRoot_R" ? 450f : part == "fuselage_R" ? 800f : 0f;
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
        // Strips with the wing profile.
        static bool IsWing(string key) => key == "wingRoot_" || key == "wing1_" || key == "wing2_" || key == "wingtip_" || key == "wing1_F" || key == "wing2_F"
                                       || key == "flap_" || key == "aileron_";

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "YF23")
                throw new InvalidOperationException("YF-23 setup requires the private inactive YF23 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["YF23"];
            float dry = 0, fuel = 0, planArea = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Read<GameObject[]>(parts["intake_L"], "disintegrationEffects");
            var medium = Read<GameObject[]>(parts["fuselage_R"], "disintegrationEffects");
            // The donor hangs its tail on the engine, its inner wing on the wheel bay and its wing root on the front fuselage. Start from a flat list, so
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
                    var middle = Frame(Centre, p.transform);
                    middle.position = com;
                    p.mass = kg;
                    dry += kg;
                    // The game reads this marker for the separate bodies and for the sum of an aircraft that flies as one body.
                    Put(p, "centerOfMass", middle);
                    Put(p, "baseMass", 0f);
                    var cell = p.GetComponent<FuelTank>();
                    // The donor has fuel in the wheel bays, we have none there.
                    if (cell && tankKg <= 0) { UnityEngine.Object.DestroyImmediate(cell); cell = null; }
                    if (!cell && tankKg > 0) throw new InvalidOperationException("No fuel cell in " + name);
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
                    var lift = Frame("YF23_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    // The tail surfaces lean out by Cant. Their normal points up and inboard, so one strip gives pitch and yaw.
                    // The upright flanks of the tail booms do the same with less area: they keep the nose straight when one tail surface is lost.
                    bool canted = key == "elevator_", flank = key == "tail_";
                    bool wing = IsWing(key);
                    float bank = canted ? sign * (90f - Cant) : flank ? sign * FlankLean : 0f;
                    float incidence = wing ? WingIncidence : canted ? TailIncidence : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    // 0 wing, 1 tail, flap and aileron, 2 body.
                    Put(p, "airfoil", key == "aileron_" || key == "flap_" || canted ? 1 : wing ? 0 : 2);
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
            Region("YF23",       null,               0, 10.27f,  .10f, 2000, 3100, 6.00f, .100f,  9.50f);
            Region("fuselage_F", "YF23",             0,  6.75f,  .15f, 1450, 1500, 6.40f, .080f,  6.10f);
            Region("cockpit",    "fuselage_F",       0,  3.90f,  .10f, 1100,    0, 4.20f, .070f,  3.60f);
            Region("nose",       "cockpit",          0,  1.60f,     0,  560,    0, 1.50f, .050f,  1.50f);
            Region("fuselage_R", "YF23",             0, 14.30f,  .10f,  360, 1100, 2.20f, .060f, 14.00f);
            Region("tail",       "fuselage_R",       0, 17.90f,  .05f,  160,    0, 1.80f, .060f, 17.40f);
            Region("intake_",    "YF23",         1.45f, 10.30f, -.20f,  350,    0, 2.40f, .080f,  9.40f);
            Region("wingRoot_",  "YF23",         2.10f, 11.80f, -.06f,  380,  800, 5.60f, .020f, 10.90f);
            Region("gearbay_",   "YF23",         2.06f, 12.50f, -.40f,  500,    0,     0, .040f, 12.50f);
            Region("engine_",    "fuselage_R",   1.15f, 14.40f,  .05f, 1675,    0, 2.40f, .050f, 13.90f);
            Region("nozzle_",    "engine_",      1.19f, 17.50f,  .05f,  260,    0, 1.60f, .050f, 17.40f);
            Region("tail_",      "fuselage_R",   2.15f, 17.10f,     0,  170,    0, 2.00f, .020f, 17.10f);
            Region("wing1_",     "wingRoot_",    3.20f, 11.70f,  .01f,  430,  800, 7.20f, .016f, 10.90f);
            Region("wing2_",     "wing1_",       4.89f, 11.90f,  .01f,  160,  300, 2.75f, .010f, 11.30f);
            Region("wing1_F",    "wing1_",       3.43f,  9.25f,  .01f,   45,    0, 1.10f, .004f,  9.10f);
            Region("wing2_F",    "wing2_",       5.05f, 10.50f,  .01f,   35,    0, 1.05f, .004f, 10.40f);
            Region("flap_",      "wing1_",       3.34f, 14.50f,  .01f,   70,    0, 3.30f, .006f, 13.70f);
            Region("aileron_",   "wing2_",       5.04f, 13.40f,  .01f,   55,    0, 2.95f, .006f, 12.80f);
            Region("wingtip_",   "wing2_",       6.27f, 12.12f,  .01f,   35,    0, 1.10f, .006f, 11.80f);
            Region("elevator_",  "tail_",        3.48f, 18.40f,  .85f,  320,    0, 8.60f, .012f, 17.85f);

            JoinTanks(parts);
            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f || Mathf.Abs(planArea - AreaM2) > .01f)
                throw new InvalidOperationException($"YF-23 mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{planArea})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 215f,
                maneuverability = StructureG, maxSpeed = 2200f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            RemoveDonorActuators(a, parts);
            Propulsion(root, parts);
            SetEngines(parts);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Surfaces(root, sign, side, parts);
            }
            FlightLimits.Install(a);
            Gear(a, parts);
            PlaceTipTrails(a, parts);
            PlaceEffects(a, parts);
        }

        /// <summary>The two Turbojets. Runs after Propulsion (EngineVisuals.cs), which owns nozzles, flames and sound.</summary>
        static void SetEngines(Dictionary<string,UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                var jet = parts["engine_" + side].GetComponentInChildren<Turbojet>(true);
                if (!jet) throw new InvalidOperationException("No Turbojet on engine_" + side);
                jet.maxThrust = DryThrust;
                jet.damageFactor = 1f;
                Put(jet, "minRPM", 1000f);
                Put(jet, "maxRPM", 3000f);
                Put(jet, "spoolRate", 800f);
                Put(jet, "startupRate", 200f);
                Put(jet, "maxSpeed", ThrustKnee);
                Put(jet, "throttleRemap", new Vector2(0f, .88f));       // full dry power at .88, reheat above .90
                Put(jet, "fuelConsumptionMin", IdleFlow);
                Put(jet, "fuelConsumptionMax", DryFlow);
                Put(jet, "thrustVectoring", Vector3.zero);
                Put(jet, "vectoringTransforms", Array.Empty<Transform>());
                Put(jet, "splitThrustFactor", 0f);
                Put(jet, "minDensity", .10f);
                Put(jet, "altitudeThrust", AltitudeThrust());
                Put(jet, "damageThreshold", 55f);
                Put(jet, "criticalParts", new[] { parts["engine_" + side], parts["nozzle_" + side], parts["intake_" + side] });
                Put(jet, "failureMessage", side == "L" ? "LEFT ENGINE FIRE" : "RIGHT ENGINE FIRE");
                foreach (var nozzle in Read<JetNozzle[]>(jet, "nozzles"))
                {
                    Put(nozzle, "vectorTransforms", Array.Empty<Transform>());
                    var burners = Read<Array>(nozzle, "afterburners");
                    foreach (var burner in burners)
                    {
                        Put(burner, "thrust", ReheatThrust / burners.Length);
                        Put(burner, "fuelConsumption", ReheatFlow / burners.Length);
                    }
                }
            }
        }

        // breakForce (N) and breakTorque (N m) of each link. CreateJoints multiplies both by ten (AeroPart.cs:355).
        // The KR-67 ties each section to several neighbours (84 links on 34 parts), we have one link each. So the body links carry
        // about the sum of all stock links across the same cut, never more. Wings, flaps and tips are set to the flown loads
        // instead (loads.md): in an overload the tips and flaps go first, then the outer wing, the inner wing, the body last.
        static Vector2 Link(string key)
        {
            switch (key)
            {
                case "fuselage_F": return new Vector2(900000f, 1000000f);
                case "cockpit":    return new Vector2(380000f, 380000f);
                case "nose":       return new Vector2( 60000f,  60000f);
                case "fuselage_R": return new Vector2(1900000f, 1900000f);
                case "tail":       return new Vector2(200000f, 200000f);
                case "intake_":    return new Vector2(350000f, 350000f);
                case "wingRoot_":  return new Vector2(900000f, 1150000f);
                case "gearbay_":   return new Vector2(700000f, 700000f);
                case "engine_":    return new Vector2(900000f, 900000f);
                case "nozzle_":    return new Vector2(300000f, 300000f);
                case "tail_":      return new Vector2(460000f, 460000f);
                case "wing1_":     return new Vector2(480000f, 560000f);
                case "wing2_":     return new Vector2(270000f, 205000f);
                case "wing1_F":    return new Vector2(24000f, 17000f);
                case "wing2_F":    return new Vector2(24000f, 17000f);
                case "flap_":      return new Vector2(100000f, 76000f);
                case "aileron_":   return new Vector2(105000f, 76000f);
                case "wingtip_":   return new Vector2(24000f, 16000f);
                case "elevator_":  return new Vector2(200000f, 200000f);
            }
            throw new KeyNotFoundException("YF-23 part without a link rating: " + key);
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
            foreach (var j in p.Joints)
            {
                if (key == "YF23") throw new InvalidOperationException("The hub carries, it is not carried");
                var rating = Link(key);
                j.anchor = null;
                j.solverIterations = PositionPasses;
                j.breakForce = rating.x;
                j.breakTorque = rating.y;
            }
            if (key == "YF23") p.Joints = Array.Empty<PartJoint>();
            // No part of a stock aircraft is critical: it is lost with its pilot. A critical hub ended the flight at the first hit near it.
            Put(p, "criticalPart", false);
            // Joint strength falls linearly from hp 100 to zero at the structural threshold. No section of the KR-67 breaks up into
            // debris by itself (integrity threshold far below zero): a dead section falls off in one piece.
            Put(p, "structuralThreshold", Threshold(key));
            Put(p, "integrityThreshold", -1000000f);
            // Extra drag of the open bulkhead, left on the carrier when the part goes.
            Put(p, "streamlining", key == "nose" ? 2f : key == "wing2_" ? .9f : 0f);
            // Hard blows hurt the sections that touch the ground first, the rest breaks at its links. 20 g; game 0.35 counts in m/s^2.
            bool belly = key == "YF23" || key == "fuselage_F" || key == "fuselage_R" || key == "engine_" || key == "intake_" || key == "nozzle_" || key == "gearbay_";
            Put(p, "impactDamage", belly ? new ImpactDamage { threshold = 20f * 9.81f, multiplier = 1f / 9.81f } : new ImpactDamage());
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 300 ? small : medium);
            var plate = Plate(key);
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = 15f, pierceTolerance = plate.z, blastArmor = plate.x, blastTolerance = plate.y,
                fireArmor = 0f, fireTolerance = 1f, overpressureLimit = 10f
            });
        }
        // Armour of the KR-67, section by section: against blast, tolerance to blast, tolerance to hits. 15 against hits everywhere.
        static Vector3 Plate(string key)
        {
            switch (key)
            {
                case "YF23": case "fuselage_F": case "fuselage_R": return new Vector3(70f, 7f, 10f);
                case "cockpit": return new Vector3(70f, 6f, 10f);
                case "wingRoot_": case "gearbay_": case "nozzle_": return new Vector3(70f, 5f, 10f);
                case "engine_": case "intake_": case "tail_": return new Vector3(60f, 5f, 10f);
                case "wing1_": case "wing2_": return new Vector3(60f, 5f, 5f);
                case "wing1_F": case "wing2_F": return new Vector3(50f, 5f, 10f);
                case "wingtip_": return new Vector3(50f, 3f, 10f);
                case "elevator_": return new Vector3(40f, 5f, 10f);
                case "flap_": case "aileron_": return new Vector3(40f, 4f, 10f);
                case "nose": return new Vector3(40f, 3f, 10f);
                case "tail": return new Vector3(30f, 5f, 10f);          // 10 on the KR-67: our tail end lies between the two nozzles
            }
            throw new KeyNotFoundException("YF-23 part without armour: " + key);
        }
        // Hit points at which a link has lost all its strength: zero on the KR-67, -200 on its cockpit. Our neck hangs on one link where the KR-67
        // has several, 4 m ahead of a hit in the middle: at zero it kept nose, cockpit and centre in one piece of .38 of the mass (verify_blast.py).
        internal static float Threshold(string key) => key == "cockpit" ? -200f : key == "fuselage_F" ? 35f : 0f;

        // Fuel cells as on the stock fighters: a leak from 60 hit points down (50 in the centre body), .2 kg/s per point, fire on
        // any penetrating or blast damage once it leaks. The donor's forward cell alone had weaker walls.
        static void SetTank(FuelTank cell, string key)
        {
            Put(cell, "leakThreshold", key == "YF23" ? 50f : 60f);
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
                    : pair.Key.StartsWith("wing1_", StringComparison.Ordinal) ? "wingRoot_" + side
                    : pair.Key == "YF23" ? null : "YF23";
                Put(cell, "connectedTanks", inboard == null ? Array.Empty<FuelTank>() : new[] { Cell(inboard) });
            }
        }

        /// <summary>Centre of gravity of the whole aircraft, metres aft of the nose tip, from the marker of each section.</summary>
        internal static float Station(Aircraft a)
        {
            float kg = 0f, sum = 0f;
            var root = a.transform;
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached()) continue;
                var at = p.CenterOfMass ? p.CenterOfMass : p.transform;
                float m = p.GetMass();
                kg += m; sum += m * root.InverseTransformPoint(at.position).z;
            }
            return Rig.Datum - (kg > 0f ? sum / kg : 0f);
        }

        // Separate bodies only. SetSimplePhysics merges them again, see MergedBody.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "YF23" || a.partLookup == null || !a.rb) return;
            if (a.simplePhysics) { MergedBody.Join(a); return; }
            MergedBody.Leave(a);
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached()) continue;
                var t = p.transform.Find(Centre);
                if (!t) continue;
                bool separate = p.rb && p.rb.gameObject == p.gameObject;
                if (!separate) continue;
                p.rb.centerOfMass = t.localPosition;
                float least = LeastInertia(p.name);
                if (least > 0f)
                {
                    var own = MergedBody.Turned(p.rb.inertiaTensor, p.rb.inertiaTensorRotation);
                    p.rb.inertiaTensorRotation = Quaternion.identity;
                    p.rb.inertiaTensor = Vector3.Max(own, Vector3.one * least);
                }
                SetSolver(p.rb);
                if (p.hitPoints < 100f && p is AeroPart hit) KeepDamage(hit);
            }
            // The centre-section hull alone is too compliant as a joint hub.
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

        /// <summary>
        /// The aircraft while all its sections share one Rigidbody (Aircraft.SetSimplePhysics): every AI aircraft more than 15 to
        /// 22 km from the camera. Game 0.35 gives each section the airspeed of its own place and applies its force there, so the
        /// tail and the flaps turn and damp the body as they should. What the game does not follow is the shift of the centre and
        /// the inertia when fuel and stores go: that is all this class keeps up.
        /// </summary>
        internal sealed class MergedBody : MonoBehaviour
        {
            static MergedBody last;             // sections of one aircraft follow each other in the job list
            Aircraft aircraft;
            Rigidbody body;
            bool merged;
            // By UnitPart.id: section, its mass, its mass centre in aircraft axes.
            UnitPart[] parts;
            float[] kg;
            Vector3[] at;
            Vector3 own, centre;                // tensors of the sections about their own centres, mass centre of the sum

            internal static void Join(Aircraft a)
            {
                if (!a.TryGetComponent<MergedBody>(out var m)) m = a.gameObject.AddComponent<MergedBody>();
                if (!m.merged) m.Collect(a);
                m.Refresh();
            }
            void Collect(Aircraft a)
            {
                aircraft = a; body = a.rb; merged = true;
                var root = a.transform;
                var level = Quaternion.Inverse(root.rotation);
                int size = 0;
                foreach (var p in a.partLookup) if (p) size = Mathf.Max(size, p.id.Index + 1);
                parts = new UnitPart[size]; kg = new float[size]; at = new Vector3[size];
                own = HubInertia;
                foreach (var p in a.partLookup)
                {
                    if (!p || p.parentUnit != a || p.IsDetached()) continue;
                    var t = p.transform.Find(Centre);
                    parts[p.id.Index] = p;
                    at[p.id.Index] = root.InverseTransformPoint((t ? t : p.transform).position);
                    if (p.gameObject == a.gameObject) { centre = at[p.id.Index]; continue; }
                    // The body that the section leaves exists until the end of the frame.
                    if (p.TryGetComponent<Rigidbody>(out var left))
                        own += Turned(left.inertiaTensor, level * p.transform.rotation * left.inertiaTensorRotation);
                    else own += .4f * p.mass * p.GetAverageRadius() * p.GetAverageRadius() * Vector3.one;      // spawned as one body: the rule of the game
                }
                // Rigidbody.velocity is that of the mass centre, which now moves from the hub to the centre of the sum.
                var hub = centre;
                Refresh();
                if (a.LocalSim) body.velocity += Vector3.Cross(body.angularVelocity, root.rotation * (centre - hub));
            }
            /// <summary>After SetComplexPhysics: the hub is a body of its own again and gets the speed of its own mass centre.</summary>
            internal static void Leave(Aircraft a)
            {
                if (!a.TryGetComponent<MergedBody>(out var m) || !m.merged) return;
                m.merged = false;
                var hub = a.transform.Find(Centre);
                m.body.velocity += Vector3.Cross(m.body.angularVelocity, a.transform.rotation * (hub.localPosition - m.centre));
            }

            /// <summary>The common body that carries this section, or null. Called for the sections of every aircraft in each physics
            /// step: nothing is allocated, and an aircraft in separate bodies ends at the second test.</summary>
            internal static MergedBody Of(UnitPart p)
            {
                if (!(p.parentUnit is Aircraft a) || !a.simplePhysics) return null;
                if (last is null || !ReferenceEquals(last.aircraft, a))
                {
                    if (!Plugin.Definition || a.definition != Plugin.Definition || !a.TryGetComponent<MergedBody>(out var found)) return null;
                    last = found;
                }
                return last.merged && ReferenceEquals(p.rb, last.body) && p.id.Index < last.parts.Length && ReferenceEquals(last.parts[p.id.Index], p) ? last : null;
            }
            /// <summary>Mass, centre and inertia of what is still attached.</summary>
            internal void Refresh()
            {
                for (int i = 0; i < parts.Length; i++) kg[i] = parts[i] is null || parts[i].IsDetached() ? 0f : parts[i].mass;
                Sum(kg, at, own, out float total, out var middle, out var tensor);
                if (total <= 0f) return;
                centre = middle;
                body.mass = total;
                body.centerOfMass = middle;
                body.inertiaTensorRotation = Quaternion.identity;
                body.inertiaTensor = tensor;
            }
            // The products of inertia stay out: they tilt the principal axes by 1 degree.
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
            // Diagonal of a principal tensor seen in turned axes.
            internal static Vector3 Turned(Vector3 tensor, Quaternion turn)
            {
                Vector3 x = turn * Vector3.right, y = turn * Vector3.up, z = turn * Vector3.forward;
                return tensor.x * Vector3.Scale(x, x) + tensor.y * Vector3.Scale(y, y) + tensor.z * Vector3.Scale(z, z);
            }
        }

        // The game has no downwash. The fixed nose-down setting of the tail strip stands for its mean value, so the
        // drawn surfaces fly near neutral as on the real aircraft. Cant = lean of the tail surfaces from the vertical, degrees outboard.
        internal const float WingIncidence = 1.0f, TailIncidence = -.6f, Cant = 50.1f, FlankLean = 60f;

        // Native AeroJob samples a chart every 2.8125 degrees. The three profiles are written at those
        // nodes in radians: 0 wing, 1 tail, flap and aileron, 2 body and chine.
        // slope, peak lift, attached limit, separated limit, profile drag, induced drag factor, separated lift
        static readonly float[][] Profiles =
        {
            new[] { 4.50f, 1.42f, .400f, .800f, .0070f, .185f, 1.00f },
            new[] { 3.30f, 1.20f, .420f, .800f, .0075f, .165f, 1.10f },
            new[] { 3.10f, 1.45f, .750f, 1.200f, .0060f, .300f, 1.25f },
        };
        const float SuctionStart = .15f, SuctionGone = .55f, SuctionLoss = .80f;
        static readonly string[] ProfileNames = { "YF23_Wing", "YF23_Tail", "YF23_Body" };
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
                // Suction at the leading edge fades with alpha: from there on the drag is that of the leaning lift.
                float loss = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(SuctionStart, SuctionGone, Mathf.Abs(a)));
                float cd = v[4] + Mathf.Lerp(v[5] * attached * attached, SuctionLoss * attached * Mathf.Tan(Mathf.Clamp(a, -1.2f, 1.2f)), loss);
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
            param.takeoffDistance = 1300f;
            param.takeoffSpeed = 88f;
            param.approachSpeed = 80f;
            param.landingSpeed = 100f;          // at MaxKg; the AI scales it with sqrt(mass / maxWeight)
            param.shortLandingSpeed = 92f;
            param.turningRadius = 1700f;
            param.groundTurningRadius = 15f;
            param.cruiseThrottle = .85f;
            param.minimumRadarAlt = 50f;
            param.DefaultFuelLevel = .75f;
            param.levelBias = .15f;
            param.verticalLanding = false;
            param.maxSpeed = 620f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "opacity", 1f);
            Put(fbw, "inputSmoothing", Vector3.zero);       // the game smooths yaw into the roll channel
            Put(fbw, "cornerSpeed", 148f);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .75f);
            Put(fbw, "maxRollAngularVel", 8f);
            Put(fbw, "maxRollSpeed", 300f);
            Put(fbw, "takeoffSpeed", 62f);
            Put(fbw, "postStallManeuverSpeed", 190f);
            Put(fbw, "rollTightness", .9f);
            Put(fbw, "rollTrimRate", .05f);
            Put(fbw, "rollTrimLimit", .1f);
            Put(fbw, "yawTightness", 1.5f);
            Put(fbw, "yawWeathervaning", .03f);             // pedal per degree of sideslip, nose into the wind
            Put(fbw, "alphaLimiter", FlightLimits.CommandAlpha);
            Put(fbw, "alphaLimiterStrength", .1f);
            Put(fbw, "pFactorFast", 10f);
            Put(fbw, "iFactor", 0f);
            Put(fbw, "dFactorFast", 1.2f);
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
