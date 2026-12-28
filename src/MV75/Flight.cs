// MV-75: masses, fuel, aerodynamic strips, joints, damage limits and handling of the 33 parts.
// The Region and Link tables are the only copy of these numbers; Source/QA/rotor_model.py reads them from this file and flies them.
// Positions are art metres: x right, station aft of the nose tip, h up (belly line = -1.05). All parts stand level, the pylons in cruise pose.
// Reasons, checks and open points: Design/notes/flight.md.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MV75
{
    internal static partial class Flight
    {
        // Part names that the flight code uses by itself. The Region table below holds all the others.
        internal const string Root = "MV75", Pylon = "pylon_", Nacelle = "engine_", Hub = "hub_";

        internal const float DryKg = 8200f;
        internal const float FuelKg = 3000f;
        internal const float HoverKg = 13600f;      // normal vertical take-off
        internal const float MaxKg = 17200f;        // rolling take-off
        const string Centre = "MV75_MassFrame";

        // Centre body only, kg m^2 (pitch, yaw, roll). The other bodies bring their own tensors.
        static readonly Vector3 HubInertia = new Vector3(3000f, 3000f, 1200f);
        internal const int PositionPasses = 48, VelocityPasses = 8;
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
        // Strips with the wing profile.
        static bool IsWing(string key) => key == "wingbox" || key == "wing1_" || key == "wing2_" || key == "flap_" || key == "aileron_";
        static bool IsFin(string key) => key == "fin_" || key == "rudder_";

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "MV75")
                throw new InvalidOperationException("MV-75 setup requires the private inactive MV75 prefab.");
            var root = a.transform;
            var main = (AeroPart)parts[Root];
            float dry = 0, fuel = 0;
            var assigned = new HashSet<UnitPart>();
            var small = Resources("fragments_small", parts);
            var medium = Resources("fragments_med", parts);
            // Start from a flat list of level parts. The donor parks its outer wings, engines and rotors with the shafts up.
            foreach (var p in parts.Values)
            {
                if (p == main) continue;
                p.transform.SetParent(root, true);
                p.transform.rotation = root.rotation;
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
                    // The hinge of a pylon is the origin of the part (AeroPart.SetHingeJoint without an anchor).
                    var pivot = key == Pylon ? root.TransformPoint(Point(sign * x, Rotors.AxisStation, Rotors.AxisHeight)) : com;
                    if (p != main) PlacePart(p.transform, pivot);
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
                    var lift = Frame("MV75_Lift", p.transform);
                    lift.position = com;
                    // Both fins lean out by Cant from the vertical; their normals point up and inwards.
                    float bank = IsFin(key) ? sign * (90f - Cant) : 0f;
                    float incidence = IsWing(key) ? WingIncidence : IsFin(key) ? TailIncidence : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    Put(p, "airfoil", IsWing(key) ? 0 : IsFin(key) ? 1 : 2);        // 0 wing, 1 tail, 2 body
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(root.TransformPoint(Point(sign * x, liftStation, h)) - com));
                    if (support != null)
                    {
                        var parent = parts[support.EndsWith("_", StringComparison.Ordinal)
                            ? support + (sign < 0 ? "L" : "R") : support];
                        // The transform parent is the damage carrier: a lost carrier takes its children.
                        p.transform.SetParent(parent.transform, true);
                        if (key == Pylon) p.Joints = Array.Empty<PartJoint>();      // held by the conversion hinge alone, see Rotors
                        else
                        {
                            var link = p.Joints.Length > 0 ? p.Joints[0] : new PartJoint();
                            link.connectedPart = parent;
                            link.tensor = null;
                            p.Joints = new[] { link };
                        }
                    }
                    SetStructure(p, key, small, medium);
                }
                if (x > 0) { Build(key + "L", -1); Build(key + "R", 1); }
                else Build(key, 0);
            }

            // Owner, carrier, x, station, height, dry kg, fuel kg, m^2, drag, lift station.
            // Paired owner rows are per side. A carrier stands before what it carries.
            Region("MV75",       null,          0,  7.62f, -.10f,  600,     0,  3.00f, .600f,  7.30f);
            Region("cabin_F",    "MV75",        0,  4.50f, -.15f,  340,     0,  1.60f, .420f,  4.50f);
            Region("cockpit",    "cabin_F",     0,  2.45f, -.15f,  590,     0,   .80f, .350f,  2.60f);
            Region("nose",       "cockpit",     0,   .90f, -.50f,  210,     0,   .20f, .200f,  1.00f);
            Region("roof_F",     "cabin_F",     0,  4.72f,  .95f,  130,     0,     0f, .080f,  4.72f);
            Region("floor",      "MV75",        0,  6.95f, -.80f,  370,     0,     0f, .060f,  6.95f);
            Region("wingbox",    "MV75",        0,  6.90f, 1.15f,  510,     0,  5.25f, .240f,  6.46f);
            Region("sponson_",   "cabin_F",   1.70f, 4.33f, -.65f, 200,   450,     0f, .240f,  4.33f);
            Region("cabin_",     "MV75",      1.10f, 8.00f, -.05f, 150,   450,     0f, .080f,  8.00f);
            Region("wing1_",     "wingbox",   2.56f, 6.78f, 1.24f, 280,   600,  2.65f, .020f,  6.46f);
            Region("wing2_",     "wing1_",    5.08f, 6.85f, 1.25f, 200,     0,  3.35f, .020f,  6.46f);
            Region("flap_",      "wing1_",    2.31f, 7.50f, 1.19f,  45,     0,  1.30f, .006f,  6.90f);
            Region("aileron_",   "wing2_",    4.79f, 7.50f, 1.19f,  40,     0,  2.15f, .006f,  6.90f);
            Region("engine_",    "wing2_",    7.75f, 7.95f, 1.64f, 560,     0,     0f, .600f,  7.95f);
            Region("pylon_",     "engine_",   7.13f, 6.05f, 1.87f, 380,     0,     0f, .250f,  6.05f);
            Region("hub_",       "pylon_",    7.13f, 4.83f, 1.93f, 420,     0,     0f, .120f,  4.83f);
            Region("fuselage_R", "MV75",        0, 10.25f, -.05f,  240,     0,   .60f, .270f, 10.25f);
            Region("tail",       "fuselage_R",  0, 12.50f, -.10f,  370,     0,   .80f, .400f, 12.30f);
            Region("fin_",       "tail",      1.30f, 14.10f, 1.23f, 75,     0,  2.60f, .012f, 13.93f);
            Region("rudder_",    "fin_",      1.38f, 14.85f, 1.31f, 30,     0,  2.28f, .008f, 14.28f);
            Region("stub_",      "cabin_F",   1.60f, 4.71f,  .30f,  40,     0,     0f, .030f,  4.71f);

            JoinTanks(parts);
            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f)
                throw new InvalidOperationException($"MV-75 mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 0f,
                maneuverability = FlightLimits.MaxG, maxSpeed = 565f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            RemoveDonorActuators(a);
            Gear(a, parts);                 // after the regions, whose masses and drag stand for the aircraft with its legs up
            Rotors.Install(a, parts);
            Surfaces(root, -1, "L", parts);
            Surfaces(root, 1, "R", parts);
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

        // breakForce (N) and breakTorque (N m) of each link. CreateJoints multiplies both by ten (AeroPart.cs:355), so these are a tenth of
        // the strength: at least 5 times the static load of the whole branch behind the link, up to 3.5 g and full thrust (rotor_model.py, check "links").
        static Vector2 Link(string key)
        {
            switch (key)
            {
                case "cabin_F":    return new Vector2(170000f, 340000f);
                case "cockpit":    return new Vector2(120000f, 150000f);
                case "nose":       return new Vector2( 40000f,  40000f);
                case "roof_F":     return new Vector2( 60000f,  60000f);
                case "floor":      return new Vector2(250000f, 250000f);
                case "wingbox":    return new Vector2(320000f, 400000f);
                case "sponson_":   return new Vector2(180000f, 180000f);
                case "cabin_":     return new Vector2(120000f, 120000f);
                case "wing1_":     return new Vector2(150000f, 420000f);
                case "wing2_":     return new Vector2(120000f, 260000f);
                case "flap_":      return new Vector2( 50000f,  50000f);
                case "aileron_":   return new Vector2( 50000f,  50000f);
                case "engine_":    return new Vector2(130000f, 180000f);
                case "hub_":       return new Vector2(130000f, 130000f);
                case "fuselage_R": return new Vector2(140000f, 260000f);
                case "tail":       return new Vector2(120000f, 160000f);
                case "fin_":       return new Vector2( 90000f,  90000f);
                case "rudder_":    return new Vector2( 50000f,  50000f);
                case "stub_":      return new Vector2( 60000f,  60000f);
            }
            throw new KeyNotFoundException("MV-75 part without a link rating: " + key);
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
            bool control = key == "aileron_" || key == "flap_" || key == "rudder_";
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
            Put(p, "integrityThreshold", control || key == "cockpit" || key == Root || key == "floor" ? -1000000f : Threshold(key) - 100f);
            Put(p, "streamlining", key == "nose" ? 1.2f : key == "wing2_" ? .6f : 0f);     // drag of the open bulkhead, left on the carrier
            // Change of speed in one physics step, m/s2, at a touch of another material. As the VL-49 of game 0.35: only the centre body, the engines
            // and the cabin floor take crash damage by themselves, everything else tears at its links.
            float crash = key == Root || key == Nacelle ? 40f : key == "floor" ? 50f : 0f;
            Put(p, "impactDamage", new ImpactDamage { threshold = crash, multiplier = crash > 0f ? 1f : 0f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 300 ? small : medium);
            // Bands of the donor: skin 6 to 10, gearbox and engine 15 (Tarantula: walls 6, floors 10, gearbox 15).
            bool drive = key == Pylon || key == "wingbox" || key == Hub;
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = drive ? 15f : 10f, pierceTolerance = drive ? 10f : 7f, blastArmor = drive ? 50f : 70f, blastTolerance = 5f,
                fireArmor = 0f, fireTolerance = 1f, overpressureLimit = 5f
            });
        }
        // Hit points at which a link has lost all its strength: the value of the section with the same task on the VL-49. Body, sponsons, tail, inner
        // wing and engines hold down to -100, the cockpit to -300, the roof to -50; outer wing, hubs, fins, control surfaces and nose go at 0.
        internal static float Threshold(string key)
        {
            switch (key)
            {
                case "cockpit": return -300f;
                case Root: case "cabin_F": case "floor": case "cabin_": case "sponson_": case "fuselage_R": case "tail": case "wingbox": case "wing1_": case Nacelle: return -100f;
                case "roof_F": case Pylon: return -50f;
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

        // Cells of one side are plumbed together: wing to cabin side to sponson.
        static void JoinTanks(Dictionary<string,UnitPart> parts)
        {
            FuelTank Cell(string name) => parts[name].GetComponent<FuelTank>();
            foreach (var side in new[] { "L", "R" })
            {
                Put(Cell("wing1_" + side), "connectedTanks", new[] { Cell("cabin_" + side) });
                Put(Cell("sponson_" + side), "connectedTanks", new[] { Cell("cabin_" + side) });
                Put(Cell("cabin_" + side), "connectedTanks", Array.Empty<FuelTank>());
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
            if (!a || !a.definition || a.definition.jsonKey != "MV75" || a.partLookup == null || !a.rb || a.simplePhysics) return;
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

        // The game has no downwash: TailIncidence stands for its mean value. Cant = lean of the fins from the vertical.
        internal const float WingIncidence = 3.0f, TailIncidence = -3f, Cant = 45f;

        // Native AeroJob samples a chart every 2.8125 degrees. The three profiles are written at those
        // nodes in radians: 0 wing with flaperons (thick, aspect ratio 7.7), 1 V-tail, 2 body.
        // slope, peak lift, attached limit, separated limit, profile drag, induced drag factor, separated lift
        static readonly float[][] Profiles =
        {
            new[] { 4.60f, 1.62f, .400f, .720f, .0100f, .050f, 1.05f },
            new[] { 3.60f, 1.25f, .420f, .800f, .0090f, .085f, 1.10f },
            new[] { 1.60f,  .90f, .600f, 1.100f, .0060f, .300f, 1.00f },
        };
        static readonly string[] ProfileNames = { "MV75_Wing", "MV75_Tail", "MV75_Body" };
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

        // Native fly-by-wire of the helicopters and the Tarantula (HeloControlsFilter): x pitch, y yaw, z roll.
        // Direct gain, full-stick rates in rad/s, integral of the rate error, derivative.
        static readonly float[] FilterDirect = { 3f, 3f, 3f };
        // Yaw loop of the hovering computer pilot. Autopilot.Hover hands it a quarter of the heading error (game 0.35), so .08 here is .02 per degree.
        // With .02 a turn of 172 degrees takes 20 s instead of 6; with the damping of the donor (.1) it swings 71 degrees too far.
        static readonly float[] HoverYaw = { .08f, 0f, .8f };
        // Pitch loop of the same pilot. The donor's .02 is a little strong for this lighter airframe: coming down from 250 m it passed the pad by .81 m at 13.6 t,
        // the VL-49 by .72 m. With .018 it is .64 m, and it sets down .2 instead of .3 m off (rotor_model.py).
        static readonly float[] HoverPitch = { .018f, .005f, .5f };
        // ControlsFilter.AutoHover. The donor's integral of .01 learns to cancel what a computer pilot asks for: it then hangs .6 m beside its point.
        static readonly float[] HoverHold = { .25f, 0f, .1f };
        // Bank of the computer pilot in cruise. AutoAim jumps its wanted bank between 17 degrees left and right when the heading error changes sign;
        // the derivative of the donor (.01, .001, .05) makes full stick of every jump. The conversion recipe of replay.py in ten small variations of fuel and wind: most bank
        // 15 to 39 degrees with the donor's values, 7 to 11 with these.
        static readonly float[] CruiseRoll = { .004f, .001f, .005f };
        // Lean of the computer pilot on its way to a point, as on the donor (11 degrees); AiApproach adds some to brake.
        internal const float HoverLean = .2f;
        static readonly float[] FilterRates = { .60f, .70f, .90f };
        internal static float RatePitch => FilterRates[0];
        internal static float RateRoll => FilterRates[2];
        static readonly float[] FilterIntegral = { 3.0f, .6f, 1.5f };
        static readonly float[] FilterDerivative = { .03f, .02f, .01f };
        const float Weathervane = .1f;

        static void SetHandling(Aircraft a, AircraftParameters param)
        {
            param.airfoils = new[] { Polar(0), Polar(1), Polar(2) };
            param.aircraftGLimit = FlightLimits.MaxG;
            param.verticalLanding = true;
            param.maxSpeed = 157f;
            param.cornerSpeed = 105f;
            param.PIDReferenceAirspeed = 100f;
            param.takeoffDistance = 0f;
            param.takeoffSpeed = 0f;
            param.approachSpeed = 60f;
            param.landingSpeed = 30f;
            param.shortLandingSpeed = 30f;
            param.turningRadius = 700f;
            param.groundTurningRadius = 9f;
            param.cruiseThrottle = .8f;
            param.minimumRadarAlt = 60f;
            param.DefaultFuelLevel = .6f;
            param.levelBias = .15f;
            param.hoverTiltFactor = .2f;
            var filter = a.GetComponentInChildren<HeloControlsFilter>(true);
            var fbw = Read<object>(filter, "heloFlyByWire");
            Vector3 Axes(float[] v) => new Vector3(v[0], v[1], v[2]);
            Put(fbw, "Enabled", true);
            Put(fbw, "gLimit", FlightLimits.CommandG);
            Put(fbw, "directControlFactor", Axes(FilterDirect));
            Put(fbw, "maxAngularVel", Axes(FilterRates));
            Put(fbw, "pFactor", Axes(FilterIntegral));
            Put(fbw, "dFactor", Axes(FilterDerivative));
            Put(fbw, "yawWeathervaneStrength", Weathervane);
            Put(Read<object>(filter, "autoHover"), "attitudePIDFactors", new PIDFactors(HoverHold[0], HoverHold[1], HoverHold[2]));
            var pilot = a.GetComponentInChildren<AutopilotTiltwing>(true);
            Put(pilot, "maxTilt", HoverLean);
            var hover = Read<object>(pilot, "hoverController");
            Put(hover, "pitchHoverPID", new PIDFactors(HoverPitch[0], HoverPitch[1], HoverPitch[2]));
            Put(hover, "yawHoverPID", new PIDFactors(HoverYaw[0], HoverYaw[1], HoverYaw[2]));
            Put(Read<object>(pilot, "forwardFlightController"), "rollFlightPID", new PIDFactors(CruiseRoll[0], CruiseRoll[1], CruiseRoll[2]));
        }

        internal static void InstallAiGuard(Harmony harmony) => Rotors.InstallHooks(harmony);
    }
}
