// F-35A: masses, fuel, aerodynamic strips, joints, damage limits and handling of the 34 parts.
// The Region and Link tables are the only copy of these numbers. The Python checks read them from this file.
// Positions are art metres: x right, station aft of the nose tip, h above the engine axis (H - 1.92).
// Sources: Design/notes/rulings.md section 0 and T1 (carriers), Design/notes/loads.md (final tables), F39 to F43.
// Source/QA/verify_balance.py proves them against the presets, verify_controls.py proves the signs of the surfaces.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace F35A
{
    internal static partial class Flight
    {
        internal const float DryKg = 13290f;
        internal const float FuelKg = 8278f;
        internal const float MaxKg = 31750f;
        const float AreaM2 = 78.30f;             // all strips, high lift in
        const float G = FlightLimits.CommandG, StructureG = FlightLimits.MaxG;
        const float Corner = 175f;
        const string Centre = "F35A_MassFrame";

        // Engine numbers for the systems lane. One Turbojet. The game adds reheat outside the
        // altitude curve and the speed knee: ReheatThrust * clamp(density, .4, 1).
        internal const float DryThrust = 125000f, ReheatThrust = 66000f;
        internal const float MaxThrust = DryThrust, Reheat = ReheatThrust;
        // Turbojet.maxSpeed at sea level. FlightLimits raises it with height.
        internal const float ThrustKnee = 318f;
        internal static AnimationCurve AltitudeThrust()
        {
            var curve = new AnimationCurve();
            for (int i = 0; i < ThrustHeights.Length; i++) curve.AddKey(new Keyframe(ThrustHeights[i], ThrustShare[i]));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }
        static readonly float[] ThrustHeights = { 0f, 3000f, 6000f, 9000f, 11000f, 13000f, 15000f, 18000f, 20000f };
        static readonly float[] ThrustShare   = { 1f, .80f, .60f, .40f, .29f, .215f, .15f, .07f, .02f };

        // Hub body only, kg m^2 (pitch, yaw, roll): loads.md. The other 33 bodies bring their own tensors.
        static readonly Vector3 HubInertia = new Vector3(10000f, 12000f, 4000f);
        internal const int PositionPasses = 48, VelocityPasses = 8;      // 32 let the engine section open 9 mm at 9 g with reheat, 48 about 2 mm (offline replay); the B-1B has 96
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
        static bool IsWing(string key) => key == "wing1_" || key == "wing2_" || key == "wingtip_" || key == "wing1_F" || key == "wing2_F" || key == "aileron_";

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "F35A")
                throw new InvalidOperationException("F-35A setup requires the private inactive F35A prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["F35A"];
            float dry = 0, fuel = 0, planArea = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Read<GameObject[]>(parts["intake_L"], "disintegrationEffects");
            var medium = Read<GameObject[]>(parts["fuselage_R"], "disintegrationEffects");
            // The donor hangs its tail on the engine. Start from a flat list, so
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
                        SetTank(cell, key);
                        fuel += tankKg;
                    }
                    p.SetWingArea(area);
                    planArea += area;
                    p.dragArea = drag;
                    // AeroJob applies forces at the rigidbody mass centre and adds the
                    // rotated offset as torque. The marker itself is not the lever arm.
                    var lift = Frame("F35A_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    // Fin and rudder lie in the plane that leans out by Cant. Their normal points to the left on both sides.
                    bool fin = key == "fin_" || key == "rudder_";
                    bool wing = IsWing(key);
                    float bank = fin ? 90f - sign * Cant : 0f;
                    float incidence = wing ? WingIncidence : key == "elevator_" ? TailIncidence : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    // 0 wing, 1 tail and flaperon, 2 body.
                    Put(p, "airfoil", key == "aileron_" || fin || key == "elevator_" ? 1 : wing ? 0 : 2);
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
            Region("F35A",        null,          0,  9.75f,  .20f,   1560,  3250,  5.20f, .150f,  8.50f);
            Region("fuselage_F",  "F35A",        0,  6.70f,  .35f,    960,  1700,  3.40f, .105f,  6.50f);
            Region("cockpit",     "fuselage_F",  0,  3.40f,  .30f,    880,     0,  1.40f, .110f,  3.90f);
            Region("nose",        "cockpit",     0,  1.15f, -.10f,    380,     0,   .40f, .070f,  1.70f);
            Region("belly_F",     "cockpit",     0,  3.60f, -.60f,    300,     0,   .30f, .040f,  4.00f);
            Region("fuselage_R",  "F35A",        0, 11.90f,  .30f,    640,     0,   .80f, .080f, 11.20f);
            Region("engine",      "fuselage_R",  0, 10.90f, -.05f,   2250,     0,     0f, .090f, 11.90f);
            Region("nozzle",      "engine",      0, 13.40f,    0f,    560,     0,     0f, .080f, 14.20f);
            Region("intake_",     "fuselage_F", 1.12f,  6.10f, -.05f, 290,   450,  3.40f, .100f,  6.40f);
            Region("bay_",        "F35A",        .88f,  8.80f, -.55f, 420,     0,   .40f, .050f,  8.40f);
            Region("gearbay_",    "F35A",       1.70f,  9.60f, -.25f, 520,     0,  2.00f, .070f,  9.20f);
            Region("wing1_",      "F35A",       2.56f,  9.75f,  .10f, 520,   760,  8.20f, .020f,  8.95f);
            Region("wing2_",      "wing1_",     4.13f, 10.15f,  .11f, 190,   240,  3.20f, .012f,  9.65f);
            Region("wingtip_",    "wing2_",     5.05f, 10.85f,  .12f,  50,     0,  1.30f, .008f, 10.15f);
            Region("wing1_F",     "wing1_",     3.07f,  8.68f,  .10f,  55,     0,  1.00f, .004f,  8.55f);
            Region("wing2_F",     "wing2_",     4.53f,  9.66f,  .11f,  45,     0,   .90f, .004f,  9.55f);
            Region("aileron_",    "wing1_",     3.32f, 11.65f,  .10f, 130,     0,  2.50f, .008f, 11.05f);
            Region("boom_",       "fuselage_R", 1.25f, 12.90f,  .10f, 240,   214,   .60f, .040f, 12.80f);
            Region("elevator_",   "boom_",      2.10f, 14.20f,  .12f, 200,     0,  5.80f, .014f, 13.70f);
            Region("fin_",        "boom_",      1.79f, 13.10f, 1.28f, 175,     0,  2.90f, .014f, 12.85f);
            Region("rudder_",     "fin_",       1.84f, 14.12f, 1.42f,  45,     0,  1.20f, .006f, 13.95f);

            JoinTanks(parts);
            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f || Mathf.Abs(planArea - AreaM2) > .01f)
                throw new InvalidOperationException($"F-35A mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{planArea})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 235f,
                maneuverability = StructureG, maxSpeed = 1300f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            RemoveDonorActuators(a, parts);
            Propulsion(root, parts);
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

        // breakForce (N) and breakTorque (N m) of each link. CreateJoints multiplies both by ten (AeroPart.cs:355).
        // A stock fighter ties each section to several neighbours (FS-20: 85 links on 34 parts), we have one link each. So one
        // link here carries the sum of all links that the FS-20 has across the same cut; the shock of a near blast tore living
        // sections off the old ones (3.3 x the 9 g load, loads.md). wing1_ and wing2_ stay at ruling C2 (FS-20 680 and 450 kN), the
        // leading edge flaps have no counterpart. Replay and comparison: Design/notes/flight.md section 9.
        static Vector2 Link(string key)
        {
            switch (key)
            {
                case "fuselage_F": return new Vector2(500000f, 500000f);
                case "cockpit":    return new Vector2(420000f, 420000f);
                case "belly_F":    return new Vector2(250000f, 250000f);
                case "nose":       return new Vector2( 40000f,  40000f);
                case "fuselage_R": return new Vector2(1090000f, 1090000f);
                case "engine":     return new Vector2(920000f, 920000f);
                case "nozzle":     return new Vector2(180000f, 180000f);
                case "intake_":    return new Vector2(350000f, 350000f);
                case "bay_":       return new Vector2(300000f, 300000f);
                case "gearbay_":   return new Vector2(500000f, 500000f);
                case "wing1_":     return new Vector2(302000f, 346000f);
                case "wing2_":     return new Vector2(130000f,  86000f);
                case "wingtip_":   return new Vector2(150000f, 150000f);
                case "wing1_F":    return new Vector2( 15000f,  10000f);
                case "wing2_F":    return new Vector2( 14000f,  10000f);
                case "aileron_":   return new Vector2(150000f, 150000f);
                case "boom_":      return new Vector2(390000f, 390000f);
                case "elevator_":  return new Vector2(200000f, 200000f);
                case "fin_":       return new Vector2(140000f, 140000f);
                case "rudder_":    return new Vector2( 60000f,  60000f);
            }
            throw new KeyNotFoundException("F-35A part without a link rating: " + key);
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
            bool control = key == "aileron_" || key == "elevator_" || key == "rudder_"
                        || key == "wing1_F" || key == "wing2_F" || key == "wingtip_";
            foreach (var j in p.Joints)
            {
                if (key == "F35A") throw new InvalidOperationException("The hub carries, it is not carried");
                var rating = Link(key);
                j.anchor = null;
                j.solverIterations = PositionPasses;
                j.breakForce = rating.x;
                j.breakTorque = rating.y;
            }
            if (key == "F35A") p.Joints = Array.Empty<PartJoint>();
            // No part of a stock aircraft is critical: it is lost with its pilot. A critical hub ended the flight at the first hit near it.
            Put(p, "criticalPart", false);
            // Joint strength falls linearly from hp 100 to zero at the structural threshold. Below the
            // integrity threshold the part itself breaks up into debris (15 sections of the FS-12, never its hub).
            Put(p, "structuralThreshold", Threshold(key));
            Put(p, "integrityThreshold", control || key == "cockpit" || key == "F35A" ? -1000000f : -100f);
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
            Put(cell, "leakThreshold", key == "F35A" ? 50f : 60f);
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
                    : pair.Key.StartsWith("intake_", StringComparison.Ordinal) ? "fuselage_F"
                    : pair.Key == "F35A" ? null : "F35A";
                Put(cell, "connectedTanks", inboard == null ? Array.Empty<FuelTank>() : new[] { Cell(inboard) });
            }
        }

        // SetComplexPhysics unparents aero bodies and resets the root mass centre.
        /// <summary>Centre of gravity of the whole aircraft, metres aft of the nose tip. The game counts the hub at its pivot.</summary>
        internal static float Station(Aircraft a)
        {
            var hub = a.GetComponent<UnitPart>();
            var at = a.GetCenterOfMass() + (hub.transform.Find(Centre).position - hub.transform.position) * (hub.GetMass() / Mathf.Max(a.GetMass(), 1f));
            return Rig.Datum - a.transform.InverseTransformPoint(at).z;
        }

        // Separate bodies only. SetSimplePhysics merges them again, see MergedBody.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "F35A" || a.partLookup == null || !a.rb) return;
            if (a.simplePhysics) { MergedBody.Join(a); return; }
            MergedBody.Leave(a);
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached()) continue;
                var t = p.transform.Find(Centre);
                if (!t) continue;
                bool separate = p.rb && p.rb.gameObject == p.gameObject;
                Put(p, "centerOfMass", separate ? t : null);
                if (!separate) continue;
                p.rb.centerOfMass = t.localPosition;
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
        /// tail and the flaperons turn and damp the body as they should (0.34.6 did neither; adding it here as well counted it
        /// twice until 0.2.1). What the game does not follow is the shift of the centre and the inertia when fuel and stores go:
        /// that is all this class keeps up.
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
                    Put(p, "centerOfMass", null);       // else ModifyMass writes the centre of one section onto the common body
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
        // drawn stabilator flies near neutral as on the real aircraft. Cant = lean of the fins, degrees outboard.
        internal const float WingIncidence = 1.0f, TailIncidence = -.6f, Cant = 20.2f;

        // Native AeroJob samples a chart every 2.8125 degrees. The three profiles are written at those
        // nodes in radians: 0 wing, 1 tail and flaperon, 2 body and shoulder strake.
        // slope, peak lift, attached limit, separated limit, profile drag, induced drag factor, separated lift
        static readonly float[][] Profiles =
        {
            new[] { 4.50f, 1.42f, .400f, .800f, .0070f, .132f, 1.00f },
            new[] { 3.30f, 1.20f, .420f, .800f, .0075f, .120f, 1.10f },
            new[] { 3.10f, 1.45f, .750f, 1.200f, .0060f, .185f, 1.25f },
        };
        static readonly string[] ProfileNames = { "F35A_Wing", "F35A_Tail", "F35A_Body" };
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
            param.takeoffDistance = 1350f;
            param.takeoffSpeed = 92f;
            param.approachSpeed = 85f;
            param.landingSpeed = 108f;          // at MaxKg; the AI scales it with sqrt(mass / maxWeight)
            param.shortLandingSpeed = 100f;
            param.turningRadius = 1650f;
            param.groundTurningRadius = 13f;
            param.cruiseThrottle = .85f;
            param.minimumRadarAlt = 50f;
            param.DefaultFuelLevel = .75f;
            param.levelBias = .15f;
            param.verticalLanding = false;
            param.maxSpeed = 480f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", 170f);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .75f);
            Put(fbw, "maxRollAngularVel", 6f);
            Put(fbw, "maxRollSpeed", 300f);
            Put(fbw, "takeoffSpeed", 62f);
            Put(fbw, "postStallManeuverSpeed", 190f);
            Put(fbw, "rollTightness", .55f);
            Put(fbw, "rollTrimRate", .05f);
            Put(fbw, "rollTrimLimit", .1f);
            Put(fbw, "yawTightness", 1.5f);
            Put(fbw, "alphaLimiter", FlightLimits.CommandAlpha);
            Put(fbw, "alphaLimiterStrength", .06f);
            Put(fbw, "pFactorFast", 8f);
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
