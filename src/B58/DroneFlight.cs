// Q-6 Devilray: masses, fuel, aerodynamic strips, joints, engine, legs, surfaces, swinging wings and handling of the 13 parts.
// The Region rows and the constants are the only copy of these numbers: Source/QA/drone_graph.py and drone_flight.py read them from this file.
// Positions are drone art metres (drone_shape.py): x right, s aft of the nose tip, h above the chine. Wing and elevon rows are given with the wings OUT.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace B58
{
    internal static class DroneFlight
    {
        internal const float DryKg = 4300f, FuelKg = 900f, StoresKg = 500f;       // stores: middle of the sets, only for the weight on the carrier
        internal const float MaxKg = 6300f;
        const float AreaM2 = 24.6f;                                               // all strips but the fins, wings out
        internal const float GLimit = 8f, StructureG = 9f, Corner = 175f;
        const string Centre = "B58_MassFrame";
        internal const int Passes = 32;                                           // solver passes of the bodies, joints and hinge

        // One buried turbofan. The game multiplies Thrust with the value over height, the value over speed and the spool.
        internal const float Thrust = 42000f, FuelIdle = .05f, FuelFull = .40f;   // N, kg/s
        static readonly float[] ThrustHeights = { 0f, 4000f, 8000f, 12000f, 15000f };
        static readonly float[] ThrustShare = { 1f, .76f, .50f, .28f, .16f };
        static readonly float[] ThrustSpeeds = { 0f, 40f, 120f, 280f, 340f, 400f };
        static readonly float[] SpeedShare = { 1f, 1f, .93f, .88f, .50f, .20f };

        // The wings swing out after the release, then the fins rise from the deck. Seconds after the spawn in the air.
        internal const float SwingFrom = .9f, SwingFor = 1.6f, FinsAt = .60f, FinsFor = .9f, UnlockAt = 2.6f;
        internal const float FinStart = .30f;                                     // share of the fin area while folded: the body edge holds the tail behind the nose
        const float HingeSpring = 3000000f, HingeDamp = 120000f, HingeBreak = 900000f;
        // Degrees of the surfaces at full input.
        const float ElevonPitch = 14f, ElevonRoll = 22f, InnerPitch = 25f, InnerRoll = 6f, FinYaw = 14f, ElevonServo = 110f, FinServo = 80f;
        const float FinCant = 36f;                                                // degrees the raised fin leans outwards (drone_shape.FIN)

        static void Put(object o, string k, object v) => Fields.Set(o, k, v);
        static Vector3 Point(float x, float s, float h) => new Vector3(x, h, DroneRig.Datum - s);

        static AnimationCurve Curve(float[] at, float[] value)
        {
            var c = new AnimationCurve();
            for (int i = 0; i < at.Length; i++) c.AddKey(new Keyframe(at[i], value[i]));
            for (int i = 0; i < at.Length; i++)
            {
                // Straight lines between the points.
                var k = c[i];
                k.inTangent = i == 0 ? 0f : (value[i] - value[i - 1]) / (at[i] - at[i - 1]);
                k.outTangent = i == at.Length - 1 ? 0f : (value[i + 1] - value[i]) / (at[i + 1] - at[i]);
                c.MoveKey(i, k);
            }
            return c;
        }
        static Transform Frame(string name, Transform parent)
        {
            var t = new GameObject(name).transform;
            t.gameObject.layer = parent.gameObject.layer;
            t.SetParent(parent, false);
            return t;
        }
        static Transform Only(Transform root, string name)
        {
            Transform found = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) { if (found) throw new InvalidOperationException("Q-6 donor: two objects named " + name); found = t; }
            return found ? found : throw new InvalidOperationException("Q-6 donor: no object " + name);
        }
        static bool Swings(string key) => key == "wing_" || key == "aileron_";

        internal static NodeSet Configure(Aircraft a, AircraftDefinition def, Dictionary<string, UnitPart> parts, Func<string, Transform> owner)
        {
            if (a.gameObject.activeInHierarchy) throw new InvalidOperationException("Q-6 setup needs the inactive prefab");
            var root = a.transform;
            var hub = (AeroPart)parts["root"];
            var rig = new NodeSet(root, DroneRig.Rows, owner);
            float dry = 0f, fuel = 0f, area = 0f;
            var assigned = new HashSet<UnitPart>();
            // Equipment stays where it is while the parts move under it; what matters gets its new place further down.
            foreach (var p in parts.Values) if (p != hub) p.transform.SetParent(root, true);

            void Region(string key, string carrier, float x, float s, float h, float kg, float tankKg, float wing, float drag, float liftS, int profile)
            {
                void Build(string name, int sign)
                {
                    var p = (AeroPart)parts[name];
                    if (!assigned.Add(p)) throw new InvalidOperationException("Q-6: part twice " + name);
                    if (p.transform.lossyScale != Vector3.one) throw new InvalidOperationException("Q-6 donor: scaled part " + name);
                    string side = sign < 0 ? "L" : "R";
                    var hinge = Swings(key) ? rig.Row("Wing_" + side) : null;
                    Vector3 Rest(float station) { var q = Point(sign * x, station, h); return hinge == null ? q : hinge.pivot + Quaternion.AngleAxis(-hinge.full, hinge.axis) * (q - hinge.pivot); }
                    var com = root.TransformPoint(Rest(s));
                    if (p != hub)
                    {
                        // The stock drone is stored with its outer wings folded up by 90 degrees; ours lies level in every pose the prefab can have.
                        var kept = p.transform.Cast<Transform>().Select(c => (c, c.position, c.rotation)).ToArray();
                        p.transform.SetPositionAndRotation(com, root.rotation);
                        foreach (var (c, at, turn) in kept) c.SetPositionAndRotation(at, turn);
                    }
                    var centre = Frame(Centre, p.transform);
                    centre.position = com;
                    p.mass = kg + 0f; dry += kg;
                    Put(p, "centerOfMass", centre);
                    Put(p, "baseMass", 0f);
                    var cell = p.GetComponent<FuelTank>();
                    if ((bool)cell != (tankKg > 0f)) throw new InvalidOperationException("Q-6 donor: unexpected fuel cell on " + name);
                    if (cell) { Put(cell, "fuelCapacity", tankKg); cell.fuelMass = 0f; fuel += tankKg; }
                    p.SetWingArea(wing); p.dragArea = drag;
                    if (key != "vstab_") area += wing;
                    // The force acts at the mass centre plus the torque of this offset, given in the axes of the lift frame.
                    var lift = Frame("B58_Lift", p.transform);
                    lift.position = root.TransformPoint(Rest(liftS));
                    lift.rotation = root.rotation * (hinge == null ? Quaternion.identity : Quaternion.AngleAxis(-hinge.full, hinge.axis));
                    if (key == "vstab_") { lift.rotation = root.rotation * Quaternion.AngleAxis(90f - sign * FinCant, Vector3.forward); }
                    Put(p, "airfoil", profile);
                    Put(p, "liftNormal", lift);
                    Put(p, "centerOfLift", lift.InverseTransformDirection(lift.position - com));
                    lift.position = com;
                    if (carrier == null) { p.Joints = Array.Empty<PartJoint>(); return; }
                    var parent = parts[carrier.EndsWith("_", StringComparison.Ordinal) ? carrier + side : carrier];
                    p.transform.SetParent(parent.transform, true);
                    if (key == "wing_") { p.Joints = Array.Empty<PartJoint>(); return; }     // held by its hinge alone (DroneWings)
                    if (p.Joints.Length == 0) throw new InvalidOperationException("Q-6 donor: no link on " + name);
                    var link = p.Joints[0];
                    link.connectedPart = parent; link.tensor = null; link.anchor = null;
                    link.solverIterations = Passes;                                          // Joints035 keeps it a rigid joint
                    var rating = Link(key); link.breakForce = rating.x; link.breakTorque = rating.y;
                    p.Joints = new[] { link };
                }
                if (x > 0f) { Build(key + "L", -1); Build(key + "R", 1); } else Build(key, 0);
            }

            // Part, carrier, x, station, height, dry kg, fuel kg, strip m2, drag m2, station of the lift, profile. Per side for the pairs; a carrier stands before
            // what it carries. The engine weighs in with the tail. Neutral point .15 to .30 m behind the mass centre in both poses (drone_flight.py).
            Region("root",      null,        0f,    4.75f, -.04f, 1100f, 400f, 5.60f, .220f, 4.95f, 1);
            Region("nose",      "root",      0f,    1.80f, -.10f,  560f,   0f, 1.20f, .080f, 2.00f, 1);
            Region("wingRoot_", "root",      .73f,  4.88f, -.06f,  440f, 160f, 2.40f, .050f, 5.30f, 1);
            Region("tail",      "root",      0f,    8.10f, -.05f, 1120f,   0f, 1.00f, .180f, 8.20f, 1);
            Region("canard_",   "tail",      .68f,  9.39f,  .00f,   28f,   0f, 1.00f, .008f, 9.35f, 2);
            Region("vstab_",    "tail",      .92f,  8.25f,  .54f,   32f,   0f,  .63f, .012f, 8.10f, 2);
            Region("wing_",     "wingRoot_", 2.49f, 5.77f,  .4435f, 240f,  90f, 4.10f, .025f, 5.36f, 0);
            Region("aileron_",  "wing_",     3.24f, 6.71f,  .4435f,  20f,   0f,  .90f, .008f, 6.65f, 2);

            if (assigned.Count != parts.Count || Mathf.Abs(dry - DryKg) > .5f || Mathf.Abs(fuel - FuelKg) > .5f || Mathf.Abs(area - AreaM2) > .01f)
                throw new InvalidOperationException($"Q-6 schedule mismatch ({assigned.Count}/{parts.Count}, {dry}/{fuel}/{area})");
            def.mass = dry;
            Put(a, "fuelCapacity", fuel);
            def.spawnOffset = new Vector3(0f, -DroneRig.Ground, 0f);
            def.restRotation = Vector3.zero;
            def.aircraftInfo = new AircraftInfo { emptyWeight = dry, maxWeight = MaxKg, stallSpeed = 215f, maneuverability = GLimit, maxSpeed = 1080f };

            Engine(a, root, parts["tail"]);
            Legs(a, root, parts, rig);
            Surfaces(a, root, parts, rig);
            Equipment(a, root, parts, rig);
            Handling(a, def.aircraftParameters);
            return rig;
        }

        // breakForce (N) and breakTorque (N m); CreateJoints multiplies both by ten.
        static Vector2 Link(string key)
        {
            switch (key)
            {
                case "nose": return new Vector2(70000f, 90000f);
                case "wingRoot_": return new Vector2(150000f, 150000f);
                case "tail": return new Vector2(150000f, 220000f);
                case "canard_": return new Vector2(25000f, 20000f);
                case "vstab_": return new Vector2(20000f, 15000f);
                case "aileron_": return new Vector2(25000f, 20000f);
            }
            throw new KeyNotFoundException("Q-6 part without a link rating: " + key);
        }

        static void Engine(Aircraft a, Transform root, UnitPart tail)
        {
            var fan = a.GetComponentsInChildren<Turbofan>(true).Single();
            var t = fan.transform;
            t.SetParent(tail.transform, true);
            t.SetPositionAndRotation(root.TransformPoint(Point(0f, 8.02f, -.046f)), root.rotation);
            var can = t.GetComponent<CapsuleCollider>();
            can.direction = 2; can.center = Vector3.zero; can.radius = .32f; can.height = 1.40f;
            fan.staticThrust = Thrust;
            Put(fan, "altitudeThrust", Curve(ThrustHeights, ThrustShare));
            Put(fan, "speedThrust", Curve(ThrustSpeeds, SpeedShare));
            Put(fan, "fuelConsumptionMin", FuelIdle); Put(fan, "fuelConsumptionMax", FuelFull);
            var jet = Only(root, "nozzletransform_R");
            jet.SetPositionAndRotation(root.TransformPoint(DroneRig.Nozzle), root.rotation);
        }

        // Spring N/m, damper N s/m, travel m, most compression m. Static load (5.2 t): nose 6.6 kN, mains 22 kN a side.
        const float NoseSpring = 320000f, NoseDamp = 14000f, NoseTravel = .25f, NoseMost = .16f, NoseLoad = 6600f;
        const float MainSpring = 550000f, MainDamp = 22000f, MainTravel = .30f, MainMost = .22f, MainLoad = 22200f;
        const float FoldSpeed = 46f, NoseLegDrag = .45f, MainLegDrag = .70f;     // degrees/s; dragArea of the carrying part with the leg down

        static void Legs(Aircraft a, Transform root, Dictionary<string, UnitPart> parts, NodeSet rig)
        {
            foreach (var side in new[] { "F", "L", "R" })
            {
                bool nose = side == "F";
                var sprung = Only(root, "gear_" + side + "_sprung");
                var leg = sprung.GetComponent<LandingGear>();
                var unsprung = Only(root, "gear_" + side + "_unsprung");
                var axle = Only(root, "axle_" + side);
                var tyre = Only(root, "wheel_" + side);
                var hinge = rig.Node("Gear_" + side);
                float radius = nose ? DroneRig.WheelRadiusF : DroneRig.WheelRadiusM, travel = nose ? NoseTravel : MainTravel;
                float press = (nose ? NoseLoad : MainLoad) / (nose ? NoseSpring : MainSpring);
                var hub = root.TransformPoint(rig.Row("Wheel_" + side).pivot);
                void Place(Transform t, Transform parent, Vector3 at) { t.SetParent(parent, true); t.SetPositionAndRotation(at, root.rotation); t.localScale = Vector3.one; }
                Place(sprung, hinge, hub);
                Place(unsprung, sprung, hub);
                Place(axle, unsprung, hub);
                Place(tyre, axle, hub);
                var stop = Frame("Q6_BumpStop_" + side, sprung);
                stop.SetPositionAndRotation(hub + root.up * (travel - press - radius), root.rotation);
                // The drawn leg: its lower half hangs on the native unsprung node, which the game moves and steers.
                rig.Rehang((nose ? "Steer_" : "Shock_") + side, unsprung);
                Put(leg, "bumpStop", stop.gameObject); Put(leg, "castPoint", stop); Put(leg, "unsprung", unsprung.gameObject); Put(leg, "axle", axle);
                Put(leg, "wheels", new[] { rig.Node("Wheel_" + side) });
                Put(leg, "wheelRadius", radius); Put(leg, "suspensionTravel", travel);
                Put(leg, "springRate", nose ? NoseSpring : MainSpring); Put(leg, "dampingRate", nose ? NoseDamp : MainDamp); Put(leg, "maxCompression", nose ? NoseMost : MainMost);
                Put(leg, "extendedDrag", nose ? NoseLegDrag : MainLegDrag);
                Put(leg, "gearHinge", hinge); Put(leg, "hingeBaseAngles", Vector3.zero); Put(leg, "hingeFoldMotion", Vector3.zero);
                Put(leg, "foldDegrees", rig.Row(hinge.name).full); Put(leg, "foldSpeed", FoldSpeed);
                Put(leg, "steeringLock", 45f);
                Empty(leg, "joints"); Empty(leg, "movingParts");
                Put(leg, "gearDoors", (nose ? new[] { "GearDoor_FL", "GearDoor_FR" } : new[] { "GearDoor_" + side + "1", "GearDoor_" + side + "2" })
                    .Select(n => new LandingGear.GearDoor { transform = rig.Node(n), closedAngle = Vector3.zero, openAngle = Vector3.right * rig.Row(n).full }).ToList());
                var box = (BoxCollider)Fields.Get<Collider>(leg, "gearCollider");
                box.center = Vector3.up * .15f; box.size = new Vector3(.22f, radius * 2f + .3f, radius * 2f);
            }
        }
        static void Empty(object o, string field)
        {
            var type = AccessTools.Field(o.GetType(), field).FieldType;
            Put(o, field, Array.CreateInstance(type.GetElementType(), 0));
        }

        /// <summary>Positive local X angle of a node = rear edge up (leading edge down). Pull is pitch -1, right roll +1, right pedal +1.</summary>
        static void Surfaces(Aircraft a, Transform root, Dictionary<string, UnitPart> parts, NodeSet rig)
        {
            void Control(AeroPart part, Transform node, float pitch, float roll, float yaw, float servo)
            {
                var c = part.GetComponents<ControlSurface>().Single();
                Put(c, "attachedSurface", part); Put(c, "visibleMesh", node.gameObject);
                Put(c, "pitchRange", pitch); Put(c, "rollRange", roll); Put(c, "yawRange", yaw); Put(c, "brakeRange", 0f);
                Put(c, "servoSpeed", servo); Put(c, "flap", false); Put(c, "maxSplit", 0f); Put(c, "splitDrag", 0f); Put(c, "yawSplitFactor", 0f);
                Put(c, "splitUpper", null); Put(c, "splitLower", null);
                part.LiftNormal.SetParent(node, true);
            }
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Control((AeroPart)parts["aileron_" + side], rig.Node("Elevon_" + side), -ElevonPitch, sign * ElevonRoll, 0f, ElevonServo);
                Control((AeroPart)parts["canard_" + side], rig.Node("InnerElevon_" + side), -InnerPitch, sign * InnerRoll, 0f, ElevonServo);
                // The fins turn as a whole about their span axis. The game drives a servo node that stands raised for good; DroneWings adds its angle to the drawn fin.
                var fin = parts["vstab_" + side];
                var row = rig.Row("Fin_" + side);
                var servo = Frame("Q6_FinServo_" + side, fin.transform);
                // Local X up the raised fin, local Z forward: a positive angle turns the nose of the fin to the right, a tail that swings right needs the opposite.
                var span = Vector3.ProjectOnPlane(Quaternion.AngleAxis(-sign * FinCant, Vector3.forward) * Vector3.up, row.axis).normalized;
                servo.SetPositionAndRotation(root.TransformPoint(row.pivot), root.rotation * Quaternion.LookRotation(Vector3.ProjectOnPlane(Vector3.forward, span), Vector3.Cross(Vector3.forward, span)));
                Control((AeroPart)fin, servo, 0f, 0f, -FinYaw, FinServo);
            }
        }

        static void Equipment(Aircraft a, Transform root, Dictionary<string, UnitPart> parts, NodeSet rig)
        {
            void Place(string name, Vector3 at) => Only(root, name).position = root.TransformPoint(at);
            Place("cockpitViewPoint", new Vector3(0f, .30f, 3.35f));
            Place("camMountForward", DroneRig.Sensor + Vector3.down * .08f);
            Place("camMountLanding", DroneRig.Sensor + Vector3.down * .08f);
            Place("camMountRear", new Vector3(0f, .30f, DroneRig.Datum - DroneRig.Length + .35f));
            Place("droneBrain", new Vector3(0f, -.05f, 3.2f));
            Place("flareEjectionPoint", new Vector3(0f, DroneRig.Flares.y + .02f, DroneRig.Flares.z));
            Only(root, "flareEjectionPoint").rotation = root.rotation * Quaternion.LookRotation(new Vector3(0f, .8f, -.6f));
            Place("contactSparks", new Vector3(0f, -.52f, 0f));
            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                var row = rig.Row("Wing_" + side);
                var tip = Vector3.Scale(DroneRig.TipR, new Vector3(sign, 1f, 1f));
                Only(root, "navlight_" + side + "_effects").position = root.TransformPoint(row.pivot + Quaternion.AngleAxis(-row.full, row.axis) * (tip - row.pivot));
            }
            // Bays: two leaves each on their own nodes, one sound for both.
            var donor = a.GetComponentsInChildren<BayDoor>(true);
            var voice = donor[0];
            foreach (int sign in new[] { -1, 1 })
                foreach (int leaf in new[] { 1, 2 })
                {
                    var node = rig.Node("BayDoor_" + (sign < 0 ? "L" : "R") + leaf);
                    var door = node.gameObject.AddComponent<BayDoor>();
                    Put(door, "hingeAngle", rig.Row(node.name).full);
                    Put(door, "openSpeed", 5f); Put(door, "closeSpeed", 1f);
                    if (leaf == 1)
                    {
                        Put(door, "doorAudioSource", Fields.Get<AudioSource>(voice, "doorAudioSource"));
                        Put(door, "openStartSound", Fields.Get<AudioClip>(voice, "openStartSound")); Put(door, "closeStartSound", Fields.Get<AudioClip>(voice, "closeStartSound"));
                    }
                }
            foreach (var d in donor) Object.DestroyImmediate(d);
            foreach (var w in a.GetComponentsInChildren<FoldingWing>(true)) Object.DestroyImmediate(w);
            // The donor draws the old outlines of chocks; ours stands without.
            Put(a, "groundEquipment", Fields.Get<GameObject[]>(a, "groundEquipment").Take(0).ToArray());
            DroneWings.Install(a, parts, rig);
        }

        // slope 1/rad, peak lift, attached until rad, separated from rad, profile drag, induced drag factor, separated lift. 0 wing, 1 body, 2 hinged surface and fin.
        static readonly float[][] Profiles =
        {
            new[] { 4.00f, 1.25f, .330f, .650f, .0060f, .070f, 1.00f },
            new[] { 2.60f, 1.30f, .550f, 1.00f, .0070f, .110f, 1.05f },
            new[] { 3.20f, 1.20f, .420f, .800f, .0060f, .120f, 1.05f },
        };
        static readonly string[] ProfileNames = { "Q6_Wing", "Q6_Body", "Q6_Surface" };
        static Airfoil Polar(int kind)
        {
            var v = Profiles[kind];
            var lift = new Keyframe[129]; var drag = new Keyframe[129];
            for (int i = 0; i < lift.Length; i++)
            {
                float a = (i - 64) * .04908734f, rise = v[0] * a / v[1];
                float attached = v[1] * rise / Mathf.Pow(1f + Mathf.Pow(Mathf.Abs(rise), 6), 1f / 6f);
                float blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(v[2], v[3], Mathf.Abs(a)));
                float cd = v[4] + v[5] * attached * attached;
                lift[i] = new Keyframe(a, Mathf.Lerp(attached, v[6] * Mathf.Sin(2f * a), blend));
                drag[i] = new Keyframe(a, Mathf.Lerp(cd, .02f + 1.28f * Mathf.Pow(Mathf.Sin(a), 2), blend));
            }
            return new Airfoil { name = ProfileNames[kind], liftCoef = new AnimationCurve(lift), dragCoef = new AnimationCurve(drag) };
        }

        static void Handling(Aircraft a, AircraftParameters p)
        {
            p.airfoils = new[] { Polar(0), Polar(1), Polar(2) };
            p.aircraftGLimit = StructureG;
            p.cornerSpeed = Corner; p.PIDReferenceAirspeed = Corner;
            p.maxSpeed = 600f;
            p.takeoffSpeed = 85f; p.takeoffDistance = 1200f;
            p.approachSpeed = 75f; p.landingSpeed = 90f; p.shortLandingSpeed = 90f;       // landing speed at MaxKg
            p.turningRadius = 1700f; p.groundTurningRadius = 12f;
            p.cruiseThrottle = .8f; p.minimumRadarAlt = 60f; p.lowFuelThreshold = .15f;
            var filter = a.GetComponentInChildren<ControlsFilter>(true);
            var fbw = filter.GetFlyByWire();
            Put(fbw, "gLimitPositive", GLimit);
            Put(fbw, "cornerSpeed", Corner);
            Put(fbw, "postStallManeuverSpeed", Corner);
            Put(fbw, "maxPitchAngularVel", .8f);
            Put(fbw, "maxRollAngularVel", 7.0f);
            Put(fbw, "alphaLimiter", 22f);
            Put(fbw, "takeoffSpeed", 60f);
            Put(fbw, "pFactorFast", 10f); Put(fbw, "iFactor", 0f); Put(fbw, "dFactorFast", 1f);
            Put(fbw, "rollTightness", .3f);
            Put(fbw, "yawTightness", 1f); Put(fbw, "yawWeathervaning", .05f);
        }

        /// <summary>After every change of the physics mode. Full physics: the game has reset the mass centre of the hub, its passes are too few for the
        /// joints, and hulls of neighbouring parts overlap (the stowed wing lies inside the box of the deck).</summary>
        internal static void ApplyMass(Aircraft a)
        {
            if (!a || a.partLookup == null || !a.rb || a.simplePhysics) return;
            var shapes = Shapes; shapes.Clear();
            foreach (var p in a.partLookup)
            {
                if (!p || p.IsDetached() || !p.rb || p.rb.gameObject != p.gameObject) continue;
                var t = p.transform.Find(Centre);
                if (!t) throw new InvalidOperationException("Q-6 part without a mass centre: " + p.name);
                p.rb.centerOfMass = t.localPosition;
                p.rb.solverIterations = Passes;
                if (p.TryGetComponent<MeshCollider>(out var c) && c.enabled) shapes.Add(c);
            }
            for (int i = 1; i < shapes.Count; i++)
                for (int k = 0; k < i; k++) Physics.IgnoreCollision(shapes[i], shapes[k]);
        }
        static readonly List<Collider> Shapes = new List<Collider>(16);

        /// <summary>What an air launch weighs on its carrier (also Unit.GetPrefabMass of the prefab).</summary>
        internal const float CarriedKg = DryKg + FuelKg + StoresKg;

        /// <summary>Wing hinge at the angle of the swing. Must run in every step: a change to full physics takes the joint away.</summary>
        internal static void Hinge(AeroPart wing, AeroPart carrier, Transform anchor, float degrees) =>
            wing.SetHingeJoint(0, carrier, HingeSpring, HingeDamp, degrees, HingeBreak, anchor, Passes);
    }

    /// <summary>
    /// Runs on every peer: swings the wings out after an air launch, raises the fins, hands the lift over with the pose, frees the controls once the
    /// drone is out and clear, turns fan and turbine. On the ground (editor, hangar, encyclopedia) everything is out at once.
    /// </summary>
    public sealed class DroneWings : MonoBehaviour
    {
        public Aircraft aircraft;
        public Turbofan engine;
        public AeroPart[] wings, carriers, elevons, fins;
        public Transform[] anchors, folds, servos, flaps;       // flaps: whatever else moves with the fins (deck flaps, glove vanes)
        public float[] flapDegrees;
        public Transform fan, turbine;
        public float[] degrees, foldDegrees;
        public Quaternion[] rests;
        public Vector3[] spans;                                 // axis of the fin's own turn in the axes of its fold node
        public float wingArea, elevonArea, finArea;
        public Renderer[] cores = Array.Empty<Renderer>(), legs = Array.Empty<Renderer>(), bays = Array.Empty<Renderer>();
        public BayDoor[] bayDoors;

        float clock, spread = -1f, raised = -1f, nextSum;
        bool air, settled, freed, legsSeen = true, baysSeen, torn;

        /// <summary>0 stowed .. 1 out.</summary>
        internal float Spread => Mathf.Max(spread, 0f);

        internal static void Install(Aircraft a, Dictionary<string, UnitPart> parts, NodeSet rig)
        {
            var w = a.gameObject.AddComponent<DroneWings>();
            AeroPart[] Pair(string key) => new[] { (AeroPart)parts[key + "L"], (AeroPart)parts[key + "R"] };
            Transform[] Nodes(string key) => new[] { rig.Node(key + "L"), rig.Node(key + "R") };
            w.aircraft = a; w.engine = a.GetComponentInChildren<Turbofan>(true);
            w.wings = Pair("wing_"); w.carriers = Pair("wingRoot_"); w.elevons = Pair("aileron_"); w.fins = Pair("vstab_");
            foreach (var side in new[] { "L", "R" }) rig.Rehang("Wing_" + side, parts["wingRoot_" + side].transform);
            w.anchors = Nodes("Wing_"); w.folds = Nodes("Fin_");
            w.degrees = new[] { rig.Row("Wing_L").full, rig.Row("Wing_R").full };
            w.foldDegrees = new[] { rig.Row("Fin_L").full, rig.Row("Fin_R").full };
            var along = DroneRig.Rows.Where(r => r.control == "fins" && !r.name.StartsWith("Fin_", StringComparison.Ordinal)).ToArray();
            w.flaps = Array.ConvertAll(along, r => rig.Node(r.name)); w.flapDegrees = Array.ConvertAll(along, r => r.full);
            w.servos = w.fins.Select(f => f.transform.Find("Q6_FinServo_" + f.name.Substring(f.name.Length - 1))).ToArray();
            // Span axis of the raised fin (local X of the servo), turned back into the folded pose in which the node was made.
            w.spans = new Vector3[2];
            for (int i = 0; i < 2; i++)
                w.spans[i] = Quaternion.Inverse(Quaternion.Euler(w.foldDegrees[i], 0f, 0f)) * w.folds[i].parent.InverseTransformDirection(w.servos[i].right);
            w.rests = w.servos.Select(t => t.localRotation).ToArray();
            w.bayDoors = new[] { "BayDoor_L1", "BayDoor_L2", "BayDoor_R1", "BayDoor_R2" }.Select(n => rig.Node(n).GetComponent<BayDoor>()).ToArray();
            w.fan = rig.Node("Fan"); w.turbine = rig.Node("Turbine");
            w.wingArea = w.wings[0].WingArea; w.elevonArea = w.elevons[0].WingArea; w.finArea = w.fins[0].WingArea;
        }

        // The start speed is known on every peer before the first step; an aircraft from a hangar or in the editor has none.
        void Start()
        {
            air = aircraft.startingVelocity.sqrMagnitude > 60f * 60f;
            foreach (var p in aircraft.partLookup) if (p) p.OnDetach += Torn;
            if (air) Leave();
        }
        void OnDestroy() { if (aircraft && aircraft.partLookup != null) foreach (var p in aircraft.partLookup) if (p) p.OnDetach -= Torn; }
        void Torn(UnitPart part)
        {
            if (torn) return;
            torn = true;
            Show(cores, true); Show(legs, true); Show(bays, true);
        }
        static void Show(Renderer[] list, bool on) { foreach (var r in list) if (r) r.enabled = on; }

        /// <summary>On every peer, before the first step: the drone starts inside the hull of the pod, so it never touches the bomber it came from. The server
        /// notes the player of that bomber, who gets the credit for what the drone destroys.</summary>
        void Leave()
        {
            Aircraft from = null; float best = 80f * 80f;
            foreach (var a in UnitRegistry.allAircraft)
            {
                if (!a || a == aircraft || !a.GetComponent<BellyPod>()) continue;
                float d = (a.transform.position - transform.position).sqrMagnitude;
                if (d < best) { best = d; from = a; }
            }
            if (!from) return;
            var ours = new List<Collider>(); var theirs = new List<Collider>(); var found = new List<Collider>();
            void Collect(Aircraft a, List<Collider> into)
            {
                foreach (var p in a.partLookup)
                {
                    if (!p) continue;
                    p.GetComponentsInChildren(false, found);
                    foreach (var c in found) if (c.enabled && !c.isTrigger && !into.Contains(c)) into.Add(c);
                }
            }
            Collect(aircraft, ours); Collect(from, theirs);
            foreach (var a in ours) foreach (var b in theirs) Physics.IgnoreCollision(a, b);
            if (aircraft.IsServer && from.Player && UnitRegistry.TryGetPersistentUnit(aircraft.persistentID, out var entry)) entry.player = from.Player;
        }

        static float Ease(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        void FixedUpdate()
        {
            clock += Time.fixedDeltaTime;
            // The first call writes down where the wing sits on its hinge, so it must be made in the stowed pose.
            float k = spread < 0f ? 0f : air ? Ease((clock - DroneFlight.SwingFrom) / DroneFlight.SwingFor) : 1f;
            for (int i = 0; i < 2; i++)
                if (wings[i] && carriers[i] && anchors[i] && !wings[i].IsDetached()) DroneFlight.Hinge(wings[i], carriers[i], anchors[i], degrees[i] * k);
            if (settled) return;
            if (k != spread)
            {
                spread = k;
                for (int i = 0; i < 2; i++)
                {
                    // Lift grows with the pose: none along the deck, full when out.
                    if (wings[i]) wings[i].SetWingArea(wingArea * k * k);
                    if (elevons[i]) elevons[i].SetWingArea(elevonArea * k * k);
                }
            }
            float from = DroneFlight.SwingFrom + DroneFlight.SwingFor * .55f;       // the wings lie over the fins until then (spread > FinsAt)
            float up = !air ? k : k < DroneFlight.FinsAt ? 0f : Ease((clock - from) / DroneFlight.FinsFor);
            if (up != raised)
            {
                raised = up;
                for (int i = 0; i < 2; i++) if (fins[i]) fins[i].SetWingArea(finArea * Mathf.Lerp(DroneFlight.FinStart, 1f, up));
                for (int i = 0; i < flaps.Length; i++) if (flaps[i]) flaps[i].localRotation = Quaternion.Euler(flapDegrees[i] * up, 0f, 0f);
            }
            if (aircraft.LocalSim && aircraft.simplePhysics && clock > nextSum) { nextSum = clock + .4f; aircraft.RecalcInertiaTensor(); }      // the wings carry their mass outwards
            if (!freed && clock > DroneFlight.UnlockAt)
            {
                freed = true;
                // MountedUnit frees the controls 4 s after the launch, but only while the carrier still exists.
                if (aircraft.LocalSim) aircraft.GetControlsFilter().GetFlyByWire().SetControlsLocked(false);
            }
            settled = freed && spread >= 1f && raised >= 1f && clock > DroneFlight.UnlockAt + 1f;
        }

        void Update()
        {
            for (int i = 0; i < 2; i++)
                if (folds[i] && servos[i])
                    folds[i].localRotation = Quaternion.Euler(foldDegrees[i] * Mathf.Max(raised, 0f), 0f, 0f) * Quaternion.AngleAxis(Servo(i) * Mathf.Max(raised, 0f), spans[i]);
            if (!torn)
            {
                bool down = aircraft.gearState != LandingGear.GearState.LockedRetracted;
                if (down != legsSeen) { legsSeen = down; Show(legs, down); }
                bool open = false;
                foreach (var d in bayDoors) open |= d && d.enabled;             // a door works from the moment it opens until it is shut
                if (open != baysSeen) { baysSeen = open; Show(bays, open); }
            }
            // Seen blades: a quarter of the shaft speed, or they stand still in the picture.
            float turn = engine ? Mathf.Min(engine.GetRPM() * 1.5f, 2400f) * Time.deltaTime : 0f;
            if (turn > 0f && fan) { fan.Rotate(turn, 0f, 0f, Space.Self); turbine.Rotate(turn, 0f, 0f, Space.Self); }
        }
        // Angle of the servo about its own X against its rest.
        float Servo(int i)
        {
            var q = Quaternion.Inverse(rests[i]) * servos[i].localRotation;
            return 2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg;
        }
    }
}
