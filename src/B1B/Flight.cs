// B-1B: masses, fuel, aerodynamic strips, joints, damage limits and handling of the 34 parts.
// The Region and Link tables are the only copy of these numbers. Source/QA/verify_balance.py reads
// them from this file and proves mass, balance, trim, speeds, take-off roll and joint loads.
// Positions are art metres: x right, station aft of the nose tip, h above ground - 3.60.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace B1B
{
    internal static partial class Flight
    {
        internal const float DryKg = 87090f;
        internal const float FuelKg = 88450f;
        internal const float MaxKg = 216365f;
        const float AreaM2 = 303.50f;            // all strips, wing at 15 degrees, high lift in
        const float G = 2.1f;                   // fly-by-wire command. The filter adds it to the 1 g of level flight, so full
                                                // stick gives 3.0 to 3.1 g; the structure is rated for StructureG
        const float StructureG = 3f;
        const float Corner = 190f;
        const string Centre = "B1B_MassFrame";

        // Engine numbers for the systems lane. One Turbojet per nozzle. The game adds reheat outside the
        // altitude curve and the speed knee: ReheatThrust * clamp(density, .4, 1).
        internal const float DryThrust = 77400f, ReheatThrust = 59500f;
        internal const float MaxThrust = DryThrust, Reheat = ReheatThrust;
        // Turbojet.maxSpeed at sea level. FlightLimits raises it with height (see KneeHigh there).
        internal const float ThrustKnee = 281f;
        internal static AnimationCurve AltitudeThrust()
        {
            var curve = new AnimationCurve();
            for (int i = 0; i < ThrustHeights.Length; i++) curve.AddKey(new Keyframe(ThrustHeights[i], ThrustShare[i]));
            for (int i = 0; i < curve.length; i++) curve.SmoothTangents(i, 0f);
            return curve;
        }
        static readonly float[] ThrustHeights = { 0f, 3000f, 6000f, 9000f, 12000f, 15000f, 18000f, 21000f };
        static readonly float[] ThrustShare   = { 1f, .80f, .59f, .40f, .28f, .19f, .10f, .02f };

        // Point-mass inertia of the other 33 bodies about the hub, divided by this tensor, stays below 27
        // on every axis with full fuel (verify_balance.py prints the ratios).
        static readonly Vector3 HubInertia = new Vector3(1150000f, 1500000f, 420000f);
        // Two more bodies whose convex hull says far too little about them, per side (pitch, yaw, roll).
        // The glove hull is thin, yet the whole outer wing hangs on it through the hinge. The wheel-well block is a 2 m wide
        // hull that takes the tyre force 3.4 m below its centre. verify_balance.py checks both against the wing they
        // carry or the hub, ground_check.py the sideways tyre step.
        static readonly Vector3 GloveInertia = new Vector3(60000f, 110000f, 60000f);
        static readonly Vector3 WellInertia = new Vector3(130000f, 25000f, 300000f);
        internal const int PositionPasses = 96, VelocityPasses = 8;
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
        internal static bool IsSwept(string key) => Array.IndexOf(Rig.Swept, key) >= 0;

        internal static void Configure(Aircraft a, AircraftDefinition def, Dictionary<string,UnitPart> parts)
        {
            if (a.gameObject.activeInHierarchy || def.jsonKey != "B1B")
                throw new InvalidOperationException("B-1B setup requires the private inactive B1B prefab.");
            var root = a.transform;
            var main = (AeroPart)parts["B1B"];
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
                        Put(cell, "leakPerHP", 2f);     // the stock swing-wing bomber; the donor fighter has .2
                        fuel += tankKg;
                    }
                    p.SetWingArea(area);
                    planArea += area;
                    p.dragArea = drag;
                    // AeroJob applies forces at the rigidbody mass centre and adds the
                    // rotated offset as torque. The marker itself is not the lever arm.
                    var lift = Frame("B1B_Lift", p.transform);
                    lift.position = root.TransformPoint(Point(sign * x, liftStation, h));
                    bool fin = key == "tail_L" || key == "tail_R";
                    bool wing = IsSwept(key);
                    bool trailing = key == "flap_" || key == "aileron_";
                    // Wing droop is the real 3 degrees of anhedral. The frame is not yawed with the
                    // sweep line: the hinge turns it, and the area rows of the sweep take the gain back.
                    float bank = fin ? 90f : wing ? -Droop * sign : 0f;
                    float incidence = wing ? WingIncidence : key == "elevator_" ? TailIncidence : 0f;
                    lift.rotation = root.rotation * Quaternion.AngleAxis(bank, Vector3.forward)
                                                 * Quaternion.AngleAxis(-incidence, Vector3.right);
                    // 0 wing, 1 tail and high-lift surfaces, 2 body and glove.
                    Put(p, "airfoil", wing && !trailing ? 0 : trailing || fin || key == "elevator_" ? 1 : 2);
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
                        if (key == "wing1_") p.Joints = Array.Empty<PartJoint>();      // only the sweep hinge holds it
                        else
                        {
                            if (p.Joints.Length == 0) throw new InvalidOperationException("No link on " + name);
                            var link = p.Joints[0];
                            // Fixed structure closes on the heavy hub. Whatever turns with the wing closes on
                            // its own panel, never on the airframe. The rudder closes on the fin.
                            bool local = wing || key == "tail_R";
                            link.connectedPart = local ? parent : main;
                            // A snapped wing comes off in one piece but sheds its slats and flaps.
                            link.tensor = key == "wing2_" || key == "wingtip_" ? null : parent;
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
            // Hub: every store hangs on this body (Fit.cs), so its centre is also the centre of the load. It stands ahead
            // of the middle of the box (22.0 to 27.7): with stores and no fuel the margin would fall below 3 % otherwise.
            Region("B1B",        null,          0,  24.00f,  .75f,   9800, 14000,  14.0f,  .30f,  22.00f);
            Region("fuselage_F", "B1B",       0, 16.90f,   .85f,   9700, 24000, 25.00f,   .45f,  15.00f);
            Region("cockpit",    "fuselage_F",       0,  7.90f,   .75f,   9900,     0, 13.00f,   .40f,   8.20f);
            Region("nose",       "cockpit",       0,  2.30f,   .20f,   1480,     0,   1.5f,   .15f,   2.40f);
            Region("fuselage_R", "B1B",       0, 31.60f,   .75f,   7700, 20450,  4.00f,   .45f,  31.60f);
            Region("tail",       "fuselage_R",  0,  39.30f,  .45f,   3500,     0,   2.0f,  .30f,  39.30f);
            Region("wingRoot_",  "B1B",   3.10f, 22.40f,  -.05f,   3050,  4500, 28.00f,   .22f,  19.60f);
            Region("gearbay_",   "B1B",      1.98f, 25.60f, -.20f,   4250,  2000,   1.0f,  .15f,  25.60f);
            Region("intake_",    "wingRoot_",3.60f, 24.40f,-1.35f,   1200,     0,   1.0f,  .35f,  24.40f);
            Region("engine_",    "wingRoot_",2.80f, 29.40f,-1.42f,   2850,     0,    .5f,  .22f,  29.40f);
            Region("nozzle_",    "engine_",  4.37f, 29.40f,-1.42f,   2850,     0,    .5f,  .22f,  29.40f);
            Region("tail_L",     "tail",        0,  39.80f, 3.10f,   1850,     0,  17.0f,  .16f,  38.60f);
            Region("tail_R",     "tail_L",      0,  41.30f, 3.60f,    440,     0,   5.4f,  .04f,  41.20f);
            Region("elevator_",  "tail_L",   2.80f, 40.60f,  2.76f,   1050,     0, 14.50f,   .12f,  40.21f);

            // Moving wing. Slat and flap strips are taken out of the panel that carries them.
            Region("wing1_",     "wingRoot_",   7.00f, 24.10f,  -.27f,   3000,  5500, 29.00f,   .16f,  23.20f);
            Region("wing2_",     "wing1_",  14.40f, 25.45f,  -.66f,   1750,  3000, 23.50f,   .13f,  24.80f);
            Region("wingtip_",   "wing2_",  19.75f, 26.40f, -.93f,    200,     0,   4.7f,  .05f,  25.86f);
            Region("wing1_F",    "wing1_",   8.17f, 22.45f,  -.33f,    260,     0,  1.50f,   .02f,  22.29f);
            Region("wing2_F",    "wing2_",  14.59f, 24.06f,  -.67f,    270,     0,  1.60f,   .02f,  23.95f);
            Region("flap_",      "wing1_",   8.47f, 26.30f,  -.35f,    330,     0,  2.50f,   .03f,  24.90f);
            Region("aileron_",   "wing2_",  13.67f, 26.78f,  -.62f,    300,     0,  2.50f,   .03f,  25.60f);

            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f || Mathf.Abs(planArea - AreaM2) > .01f)
                throw new InvalidOperationException($"B-1B mass schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{planArea})");
            def.mass = dry;
            def.spawnOffset = new Vector3(0, -Rig.Ground, 0);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo
            {
                emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 274f,
                maneuverability = G, maxSpeed = 1280f
            };
            Put(a, "fuelCapacity", fuel);
            SetHandling(a, def.aircraftParameters);
            RemoveDonorActuators(parts);
            InstallSweep(a, def.aircraftParameters, parts);
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Propulsion(root, sign, side, parts);
                Surfaces(root, sign, side, parts);
            }
            InstallSpoilers(a, parts);
            FlightLimits.Install(a);
            Gear(a, parts);
            PlaceTipTrails(a, parts);
            PlaceEffects(a, parts);
        }

        // Break force (N) and break torque (N m) of each link in newtons. CreateJoints multiplies the
        // published fields by ten, so they are stored at a tenth. verify_balance.py holds every row to
        // at least 1.75 times the worst case of its load table: 3.1 g at 216 t spread and swept, a 15 m/s
        // gust, a 3 m/s landing at 216 t, a saturated surface at Mach .92 and full reheat.
        static Vector2 Link(string key)
        {
            switch (key)
            {
                case "nose":       return new Vector2( 300000f,   600000f);
                case "cockpit":    return new Vector2(2600000f,  5200000f);
                case "fuselage_F": return new Vector2(3600000f,  7200000f);
                case "fuselage_R": return new Vector2(3600000f,  7200000f);
                case "tail":       return new Vector2( 900000f,  1800000f);
                case "wingRoot_":  return new Vector2(9000000f, 60000000f);
                case "gearbay_":   return new Vector2(5200000f, 16000000f);
                case "intake_":    return new Vector2( 400000f,   900000f);
                case "engine_":    return new Vector2(1000000f,  2000000f);
                case "nozzle_":    return new Vector2(1000000f,  2000000f);
                case "tail_L":     return new Vector2(1800000f,  5000000f);
                case "tail_R":     return new Vector2( 700000f,  1200000f);
                case "elevator_":  return new Vector2(2400000f,  4000000f);
                case "wing2_":     return new Vector2(3600000f, 32000000f);
                case "wingtip_":   return new Vector2( 700000f,  1400000f);
                case "wing1_F":    return new Vector2( 500000f,   900000f);
                case "wing2_F":    return new Vector2( 500000f,   900000f);
                case "flap_":      return new Vector2( 800000f,  1300000f);
                case "aileron_":   return new Vector2( 800000f,  1300000f);
            }
            throw new KeyNotFoundException("B-1B part without a link rating: " + key);
        }

        static void SetStructure(AeroPart p, string key, GameObject[] small, GameObject[] medium)
        {
            bool engine = key == "engine_" || key == "nozzle_" || key == "intake_" || key == "gearbay_";
            bool core = key == "B1B" || key == "fuselage_F" || key == "fuselage_R";
            bool panel = key == "wingRoot_" || key == "wing1_" || key == "wing2_";
            bool control = key == "aileron_" || key == "flap_" || key == "elevator_" || key == "tail_R"
                        || key == "wing1_F" || key == "wing2_F" || key == "wingtip_";
            foreach (var j in p.Joints)
            {
                if (key == "B1B") throw new InvalidOperationException("The hub carries, it is not carried");
                var rating = Link(key);
                j.anchor = null;
                j.solverIterations = PositionPasses;
                j.breakForce = rating.x * .1f;
                j.breakTorque = rating.y * .1f;
            }
            if (key == "B1B") p.Joints = Array.Empty<PartJoint>();
            Put(p, "criticalPart", key == "B1B");
            // Joint strength falls linearly from hp 100 to zero at the structural threshold. Below the
            // integrity threshold the part itself breaks up into debris.
            Put(p, "structuralThreshold", Threshold(key));
            Put(p, "integrityThreshold", key == "cockpit" ? -165f : core ? -100f : control ? -22f : -60f);
            Put(p, "impactDamage", new ImpactDamage { threshold = (control ? 17f : core ? 35f : 24f) * 9.81f, multiplier = 1f / 9.81f });
            Put(p, "disintegrateObjects", Array.Empty<GameObject>());
            Put(p, "disintegrationEffects", p.mass < 600 ? small : medium);
            // AB-4 bomber bands instead of the fighter's durable centre body. The nacelles have a titanium
            // fire shroud, so blast hurts them later than the honeycomb of slats, flaps and rudder.
            Put(p, "armorProperties", new ArmorProperties
            {
                pierceArmor = key == "cockpit" ? 25f : 20f, pierceTolerance = panel || core ? 6f : 5f,
                blastArmor = engine ? 20f : control ? 30f : 60f,
                blastTolerance = engine ? 8f : control ? 3f : 6f,
                fireArmor = 0f, fireTolerance = 1f, overpressureLimit = 5f
            });
        }
        internal static float Threshold(string key) =>
            key == "cockpit" ? -95f : key == "B1B" || key == "fuselage_F" || key == "fuselage_R" ? -45f
            : key == "wingRoot_" ? -30f : 0f;

        // SetComplexPhysics unparents aero bodies and resets the root mass centre.
        // SetSimplePhysics merges them again. Never write the centre of one part onto
        // a common body when native fuel or station mass changes.
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || !a.definition || a.definition.jsonKey != "B1B" || a.partLookup == null) return;
            var moment = Vector3.zero;
            float kg = 0;
            foreach (var p in a.partLookup)
            {
                if (!p || p.parentUnit != a || p.IsDetached()) continue;
                var t = p.transform.Find(Centre);
                if (!t) continue;
                bool separate = !a.simplePhysics && p.rb && p.rb.gameObject == p.gameObject;
                Put(p, "centerOfMass", separate ? t : null);
                if (separate)
                {
                    p.rb.centerOfMass = t.localPosition;
                    SetSolver(p.rb);
                    bool glove = p.name.StartsWith("wingRoot_", StringComparison.Ordinal);
                    if (glove || p.name.StartsWith("gearbay_", StringComparison.Ordinal))
                    {
                        p.rb.inertiaTensorRotation = Quaternion.identity;
                        p.rb.inertiaTensor = glove ? GloveInertia : WellInertia;
                    }
                }
                else if (a.simplePhysics)
                {
                    moment += a.transform.InverseTransformPoint(t.position) * p.mass;
                    kg += p.mass;
                }
            }
            if (!a.rb) return;
            if (a.simplePhysics)
            {
                if (kg > 0) a.rb.centerOfMass = moment / kg;
            }
            else
            {
                // The centre-section hull alone is too compliant as a joint hub.
                SetSolver(a.rb);
                a.rb.inertiaTensorRotation = Quaternion.identity;
                a.rb.inertiaTensor = HubInertia;
            }
        }

        // The game has no downwash. The fixed nose-down setting of the tail strip stands for its mean value, so the
        // drawn stabilator flies near neutral as on the real aircraft.
        internal const float WingIncidence = 2.5f, TailIncidence = -1.5f, Droop = 2.98f;

        // Native AeroJob samples a chart every 2.8125 degrees. The three profiles are written at those
        // nodes in radians: 0 wing with its supercritical section, 1 tail and high-lift strips, 2 body and
        // glove, which lift little per degree but keep lifting to a high angle.
        // Past the stall the wing and tail hold a plateau like the stock bomber profile (1.1 to 1.2 from 23 to 45
        // degrees) and the body carries less. With a collapsing wing and a strong glove the swept aircraft pitched
        // up out of a full pull and never came back (verify_balance.py flies that pull over the whole envelope).
        // slope, peak lift, attached limit, separated limit, profile drag, induced drag factor, separated lift
        static readonly float[][] Profiles =
        {
            new[] { 4.90f, 1.30f, .250f, .480f, .0065f, .050f, 1.10f },
            new[] { 3.30f, 1.15f, .365f, .720f, .0075f, .090f, 1.10f },
            new[] { 2.10f,  .70f, .450f, .800f, .0060f, .160f,  .75f },
        };
        static readonly string[] ProfileNames = { "B1B_Wing", "B1B_Tail", "B1B_Body" };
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
            param.takeoffDistance = 1950f;
            param.takeoffSpeed = 90f;
            param.approachSpeed = 110f;
            param.landingSpeed = 110f;          // at MaxKg; the AI scales it with sqrt(mass / maxWeight)
            param.shortLandingSpeed = 104f;
            param.turningRadius = 3300f;
            param.groundTurningRadius = 27f;
            param.cruiseThrottle = .74f;
            param.minimumRadarAlt = 220f;
            param.DefaultFuelLevel = .50f;
            param.levelBias = .3f;
            param.verticalLanding = false;
            param.maxSpeed = 356f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            Put(filter, "minAlt", 0f);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "gLimitPositive", G);
            Put(fbw, "maxPitchAngularVel", .27f);
            Put(fbw, "maxRollAngularVel", 2.4f);
            Put(fbw, "takeoffSpeed", 72f);
            Put(fbw, "rollTightness", 1.35f);
            Put(fbw, "rollTrimRate", .014f);
            Put(fbw, "yawTightness", 1.06f);
            Put(fbw, "alphaLimiter", 13f);
            Put(fbw, "alphaLimiterStrength", .20f);
            // The stabilators turn this airframe a third to a quarter as hard per degree as the donor's, so the gains are
            // higher than its 10 and 2. The loop still takes more delay than the donor's before it swings.
            Put(fbw, "pFactorFast", 22f);
            Put(fbw, "dFactorFast", 4.4f);
            var auto = a.GetComponentInChildren<AutopilotPlane>(true);
            Put(auto, "bankLimit", 135f);        // 0.34.6: preventInvertedFlight, which capped the bank at the same 135 degrees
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

        static void LimitBank(AutopilotPlane __instance, ref float bankAllowed)
        {
            var a = __instance.aircraft;
            if (!a || !a.definition || a.definition.jsonKey != "B1B" || !a.LocalSim || a.Player != null) return;
            // The native plane autopilot can multiply its input twice by 1.2.
            // Bound the AI request before that scaling, retaining tighter limits
            // from the runway and landing states. Player inputs remain untouched.
            bankAllowed = Mathf.Min(bankAllowed, 44f);
        }
    }
}
