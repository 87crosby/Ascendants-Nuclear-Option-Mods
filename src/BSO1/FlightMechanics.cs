using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace BSO1
{
    internal static partial class Flight
    {
        // Leading edge droop goes first and comes in last, flaps follow, all by themselves with the speed. The area rows stand for the lift
        // that a flap adds to the whole panel in front of it, so they are larger than the metal that turns.
        // True airspeed in m/s, as HighLiftDevice works.
        internal const float SlatDeployed = 112f, SlatRetracted = 168f, FlapDeployed = 106f, FlapRetracted = 150f;
        // Drag area that full flap adds on each side, in the unit of AeroPart.dragArea.
        internal const float FlapDragArea = 7f;
        // One servo per side turns the whole tailplane; the elevator is geared to it and turns further by the ratio of the two rig rows.
        internal const float TailTravel = 11f, TailServo = 26f;
        const float AileronTravel = 22f, AileronServo = 50f, RudderTravel = 24f, RudderServo = 40f;
        // Trailing edge down stop of the tailplane.
        internal const float TailDown = 9f;
        // Body angle on the wheels at which the pull is gone. The inner nozzles touch first, at 9.5 degrees about the rear axle.
        internal const float GroundPitchLimit = 7f;
        internal const float RotateSpeed = 89f;      // m/s at MaxKg, less with the root of the mass: where the pilot pulls (173 kt)

        /// <summary>Donor actuators that would fight the BSO-1 ones for the same area or the same transform.</summary>
        static void RemoveDonorActuators(Dictionary<string,UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                foreach (var key in new[] { "flap_", "tail_", "elevator_" })
                    foreach (var c in parts[key + side].GetComponents<ControlSurface>()) UnityEngine.Object.DestroyImmediate(c);
                foreach (var key in new[] { "wing1_", "wing2_", "wingtip_", "wingRoot_", "aileron_" })
                    foreach (var c in parts[key + side].GetComponents<HighLiftDevice>()) UnityEngine.Object.DestroyImmediate(c);
            }
        }

        /// <summary>Every moving surface sits on its rig node, and its lift frame turns with it.</summary>
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            void Control(string part, string node, float pitch, float roll, float yaw, float speed)
            {
                var owner = (AeroPart)parts[part];
                var ctrl = owner.GetComponent<ControlSurface>();
                if (!Rigging.IsRow(node))
                {
                    // A donor actuator would still turn a transform that is gone.
                    if (ctrl) UnityEngine.Object.DestroyImmediate(ctrl);
                    Rigging.Log("the rig has no " + node + ", " + part + " stays fixed");
                    return;
                }
                if (!ctrl) ctrl = owner.gameObject.AddComponent<ControlSurface>();
                var output = Rigging.Node(node);
                // The native actuator is symmetric. For the tailplane it turns a bare servo frame, StabiliserTrim passes that on to the metal.
                bool stop = pitch != 0f;
                var servo = stop ? Frame("BSO1_Servo_" + part, output.parent) : output;
                Put(ctrl, "visibleMesh", servo.gameObject);
                Put(ctrl, "attachedSurface", owner);
                Put(ctrl, "flap", false);
                Put(ctrl, "pitchRange", pitch);
                Put(ctrl, "rollRange", roll);
                Put(ctrl, "yawRange", yaw);
                Put(ctrl, "brakeRange", 0f);
                Put(ctrl, "servoSpeed", speed);
                Put(ctrl, "maxSplit", 0f);
                Put(ctrl, "splitDrag", 0f);
                Put(ctrl, "yawSplitFactor", 0f);
                Put(ctrl, "splitUpper", null);
                Put(ctrl, "splitLower", null);
                if (stop) StabiliserTrim.Add(parts, root, side, servo);
                else owner.LiftNormal.SetParent(output, true);
                Watch(owner);
            }

            // extraArea (m^2) and liftDegrees belong to the aerodynamic strip, the rig row to the metal.
            void HighLift(string key, float deployed, float retracted, float extraArea, float liftDegrees)
            {
                var part = (AeroPart)parts[key + side];
                // The inboard flap is drawn on the wing root and has no part: its row gives that panel the lift of a flapped wing.
                string name = (key == "wingRoot_" ? "BSO1_FlapIn_" : "BSO1_Pivot_" + key) + side;
                var node = Rigging.Node(name);
                var strip = Frame("BSO1_HighLift_" + key + side, part.LiftNormal.parent);
                strip.rotation = root.rotation;
                part.LiftNormal.SetParent(strip, true);
                var device = part.GetComponent<HighLiftDevice>();
                if (!device) device = part.gameObject.AddComponent<HighLiftDevice>();
                Put(device, "aeroPart", part);
                Put(device, "swingWingController", null);
                Put(device, "speedDeployed", deployed);
                Put(device, "speedRetracted", retracted);
                Put(device, "deployedArea", extraArea);
                Put(device, "alphaMin", 0f);
                Put(device, "alphaFactor", 0f);
                var type = Field(device, "movingParts").FieldType.GetElementType();
                var rows = Array.CreateInstance(type, 2);
                object Row(Transform t, Vector3 slide, float degrees)
                {
                    var row = Activator.CreateInstance(type, true);
                    Put(row, "transform", t);
                    Put(row, "move", slide != Vector3.zero);
                    Put(row, "rotate", true);
                    Put(row, "positionRetracted", Vector3.zero);
                    Put(row, "positionDeployed", slide);
                    Put(row, "anglesRetracted", Vector3.zero);
                    Put(row, "anglesDeployed", Vector3.right * degrees);
                    return row;
                }
                rows.SetValue(Row(node, RigFrames.Slide(root, node, name), RigFrames.Row(name).full), 0);
                rows.SetValue(Row(strip, Vector3.zero, -liftDegrees), 1);
                Put(device, "movingParts", rows);
                Watch(part);
            }

            void Watch(UnitPart part)
            {
                var health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = part.GetComponent<ControlSurface>();
                health.device = part.GetComponent<HighLiftDevice>();
            }

            // Positive local X angle lowers the leading edge. Pull is pitch -1, right roll is roll +1. The hinge axes of both
            // sides point the same way, so the sign of the side makes an elevon pair move opposite.
            Control("tail_" + side, "BSO1_Pivot_tail_" + side, -TailTravel, 0f, 0f, TailServo);
            Control("aileron_" + side, "BSO1_Pivot_aileron_" + side, 0f, sign * AileronTravel, 0f, AileronServo);
            if (sign == 1) Control("rudder", "BSO1_Pivot_rudder", 0f, 0f, -RudderTravel, RudderServo);
            // All flap lift comes from these rows: the airfoils have no camber change.
            HighLift("wing1_F",   SlatDeployed, SlatRetracted, 5.0f, 1f);
            HighLift("wing2_F",   SlatDeployed, SlatRetracted, 2.5f, 1f);
            HighLift("wingRoot_", FlapDeployed, FlapRetracted, 11.0f, 6f);
            HighLift("flap_",     FlapDeployed, FlapRetracted, 12.0f, 16f);
            FlapDrag.Add((AeroPart)parts["flap_" + side]);
            CoupledSurfaces.Add(parts, side);
        }

        /// <summary>
        /// Takes the pull off as the body angle nears the ground limit, before flight assistance reads the command. Nothing of it
        /// is left once the tail is clear of the runway. Pull is pitch -1.
        /// </summary>
        internal static void LimitGroundPull(Aircraft a)
        {
            if (!a.LocalSim || !a.gearDeployed || a.radarAlt > 5f || !a.rb || a.speed < 20f) return;
            var inputs = a.GetInputs();
            if (inputs.pitch >= 0f) return;
            var t = a.transform;
            float angle = Mathf.Asin(Mathf.Clamp(t.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            float rate = -t.InverseTransformDirection(a.rb.angularVelocity).x * Mathf.Rad2Deg;
            // The origin rises .2 m by the rotation alone. The nozzles are 8 m and the end of the tail cone 22 m behind the wheels: 2 degrees
            // for every metre are safe for both.
            float limit = GroundPitchLimit + 2f * Mathf.Max(0f, a.radarAlt - .6f);
            // The control filter follows about two seconds late. In the take-off run the pull therefore ends early and turns into a light push
            // when the nose comes up too fast. The flare, with the engines back, keeps the plain limit.
            bool run = inputs.throttle > .5f;
            float left = limit - angle - (run ? RotateLead : .8f) * rate;
            inputs.pitch = Mathf.Max(inputs.pitch, -Mathf.Clamp(left / (run ? RotateBand : 3f), run ? RotatePush : 0f, 1f));
        }
        internal const float RotateLead = 1.6f, RotateBand = 4f, RotatePush = -.5f;

        /// <summary>
        /// Body angle limiter. The one of the game only takes the turn rate off the command, so a nose that comes up because the aircraft sinks runs
        /// through it (24 degrees flown with 14 set). This one eases the pull from AlphaFrom on and pushes above it. Pull is pitch -1.
        /// </summary>
        internal static void LimitAlpha(Aircraft a)
        {
            if (!a.LocalSim || !a.flightAssist || !a.rb || a.speed < 30f || a.radarAlt < 5f) return;
            var v = a.transform.InverseTransformDirection(a.rb.linearVelocity);
            float alpha = -Mathf.Atan2(v.y, v.z) * Mathf.Rad2Deg;
            float rate = -a.transform.InverseTransformDirection(a.rb.angularVelocity).x * Mathf.Rad2Deg;
            float over = (alpha + AlphaLead * rate - AlphaFrom) / AlphaBand;
            if (over <= 0f || alpha < .5f * AlphaFrom || v.z < 1f) return;
            var inputs = a.GetInputs();
            inputs.pitch = Mathf.Max(inputs.pitch, Mathf.Min(over - 1f, AlphaPush));
        }
        internal const float AlphaFrom = 12f, AlphaLead = 1.5f, AlphaBand = 2f, AlphaPush = .6f;

        /// <summary>
        /// Rudder travel limiter, as on every fast aircraft: full travel up to RudderFullSpeed (equivalent airspeed), from there on it falls with the
        /// dynamic pressure, so that the side force of the fin stays the same. Without it a crew that turns onto its target tears the fin off.
        /// </summary>
        internal static void LimitRudder(Aircraft a)
        {
            if (!a.LocalSim || a.speed < RudderFullSpeed) return;
            float share = RudderFullSpeed * RudderFullSpeed * 1.225f / Mathf.Max(1f, a.airDensity * a.speed * a.speed);
            if (share >= 1f) return;
            var inputs = a.GetInputs();
            inputs.yaw = Mathf.Clamp(inputs.yaw, -share, share);
        }
        internal const float RudderFullSpeed = 110f;

        static void InstallSpoilers(Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var root = a.transform;
            var unit = a.gameObject.AddComponent<Spoilers>();
            unit.aircraft = a;
            var rows = Rig.Rows.Where(r => r.name.StartsWith("BSO1_Spoiler_", StringComparison.Ordinal)).ToArray();
            if (rows.Length == 0 || rows.Length % 2 != 0) throw new InvalidOperationException("BSO-1 spoiler rows: " + rows.Length);
            unit.panels = rows.Select(r => RigFrames.Build(root, parts[r.owner].transform, r.name)).ToArray();
            unit.owners = rows.Select(r => (AeroPart)parts[r.owner]).ToArray();
            unit.sides = rows.Select(r => r.owner.EndsWith("L", StringComparison.Ordinal) ? -1 : 1).ToArray();
            // An open spoiler spoils the lift of its wing panel and of the flap behind it. The strip frames
            // tilt nose down with the panel angle, so the loss follows speed, density and damage by itself.
            var strips = new List<Transform>();
            foreach (var side in new[] { "L", "R" })
                foreach (var key in SpoiledStrips)
                {
                    var part = (AeroPart)parts[key + side];
                    // Flaps already have a strip frame. Put the spoiler tilt above it.
                    var inner = part.LiftNormal.parent == part.transform ? part.LiftNormal : part.LiftNormal.parent;
                    var tilt = Frame("BSO1_Spoiled_" + key + side, part.transform);
                    tilt.rotation = root.rotation;
                    inner.SetParent(tilt, true);
                    strips.Add(tilt);
                }
            unit.strips = strips.ToArray();
            unit.shares = SpoiledShare;
        }
        // Share of the tilt per strip. Both panels of a side lie on the wing root ahead of the two flaps.
        static readonly string[] SpoiledStrips = { "wingRoot_", "flap_" };
        static readonly float[] SpoiledShare = { .50f, 1f };
    }

    /// <summary>
    /// Two spoiler panels a side: they help the elevons beyond RollFrom of the command, air brake at idle, lift dump on the ground.
    /// </summary>
    public sealed class Spoilers : MonoBehaviour
    {
        // Degrees of panel angle. LiftPerDegree = strip tilt per degree of panel, for roll and lift dump.
        internal const float RollTravel = 40f, RollFrom = .4f, BrakeTravel = 30f, DumpTravel = 55f, Servo = 75f;
        internal const float LiftPerDegree = .20f;
        // The air brake is a state of its own. It runs slowly, costs a quarter of the lift of a roll spoiler and drags twice as much, so
        // that the lever at idle slows the aircraft down and does not drop it. Opens after BrakeDelay below 1 % power, shuts above BrakeShut.
        internal const float BrakeRate = 7f, BrakeLiftPerDegree = .05f, BrakeDelay = .7f, BrakeShut = .05f;
        // Drag area of one of the four panels when it stands across the air.
        const float PanelDragM2 = 2.6f, BrakeDragM2 = 5.2f;
        public Aircraft aircraft;
        public Transform[] panels, strips;
        public AeroPart[] owners;
        public int[] sides;
        public float[] shares;              // one per strip of a side, the sides stand one after the other
        /// <summary>Mean panel angle per side in degrees, for displays and QA.</summary>
        public float Left { get; private set; }
        public float Right { get; private set; }
        public bool Dumping { get; private set; }
        /// <summary>Air brake alone, degrees of panel angle.</summary>
        public float Brake { get; private set; }
        float idleFor;
        bool asked;
        ControlInputs inputs;
        void Awake() => inputs = aircraft.GetInputs();

        void FixedUpdate()
        {
            bool idle = inputs.throttle < .01f;
            idleFor = idle ? idleFor + Time.fixedDeltaTime : 0f;
            asked = asked ? inputs.throttle <= BrakeShut : idleFor >= BrakeDelay;
            bool wheels = aircraft.gearDeployed && aircraft.radarAlt < .35f;
            Dumping = idle && wheels && aircraft.speed > 12f;
            // No air brake low on the approach: it would drop the aircraft out of its flare.
            bool open = asked && !wheels && aircraft.speed > 90f && !(aircraft.gearDeployed && aircraft.radarAlt < 60f);
            Brake = Mathf.MoveTowards(Brake, open ? BrakeTravel : 0f, BrakeRate * Time.fixedDeltaTime);
            float common = Dumping ? DumpTravel : Brake;
            float roll = Mathf.Clamp(inputs.roll, -1f, 1f), step = Servo * Time.fixedDeltaTime;
            Left = Mathf.MoveTowards(Left, Side(common, -roll), step);
            Right = Mathf.MoveTowards(Right, Side(common, roll), step);
            for (int i = 0; i < panels.Length; i++)
            {
                var part = owners[i];
                if (!part || part.hitPoints <= 25f || !panels[i]) continue;
                float angle = sides[i] < 0 ? Left : Right;
                panels[i].localRotation = Quaternion.Euler(angle, 0f, 0f);
                if (angle < .5f || !aircraft.LocalSim || part.IsDetached() || !part.rb) continue;
                var v = part.rb.linearVelocity - aircraft.GetWindVelocity();
                float sine = Mathf.Sin(angle * Mathf.Deg2Rad), brake = Mathf.Sin(Mathf.Min(angle, Brake) * Mathf.Deg2Rad);
                float dragArea = PanelDragM2 * sine * sine + (BrakeDragM2 - PanelDragM2) * brake * brake;
                var force = v * (-.5f * aircraft.airDensity * v.magnitude * dragArea);
                // As one body the aircraft has a single Rigidbody, and the lever arm of the panel has to be given.
                if (aircraft.simplePhysics) part.rb.AddForceAtPosition(force, part.transform.position);
                else part.rb.AddForce(force);
            }
            float left = Tilt(Left), right = Tilt(Right);
            for (int i = 0; i < strips.Length; i++)
                if (strips[i]) strips[i].localRotation = Quaternion.Euler(shares[i % shares.Length] * (i < strips.Length / 2 ? left : right), 0f, 0f);
        }
        // The first degrees of a panel are the air brake, what stands above them is roll or lift dump.
        float Tilt(float angle) => LiftPerDegree * angle - (LiftPerDegree - BrakeLiftPerDegree) * Mathf.Min(angle, Brake);
        static float Side(float common, float command) =>
            Mathf.Clamp(command >= 0f ? common + RollTravel * Mathf.Max(0f, command - RollFrom) / (1f - RollFrom) : common * (1f + command), 0f, DumpTravel);
    }

    /// <summary>
    /// The tailplane of one side: the whole surface follows its native servo, but never further trailing edge down than TailDown, and the
    /// elevator hangs on it and turns further by the ratio of the rig rows. The lift strip of tail_ turns with the tailplane, that of elevator_
    /// by the sum of both angles. The fly-by-wire filter trims with the same servo, there is no other trim.
    /// </summary>
    public sealed class StabiliserTrim : MonoBehaviour
    {
        public UnitPart owner, elevatorPart;
        public Transform servo, tail, elevatorBase, elevator, tailStrip, elevatorStrip;
        public float gearing;
        /// <summary>Incidence of the tailplane in degrees, negative = leading edge down (pull).</summary>
        public float Degrees => -Angle;
        /// <summary>Degrees, trailing edge up positive (the sign of the rig row).</summary>
        public float Angle { get; private set; }
        /// <summary>Elevator against the tailplane, degrees, trailing edge up positive.</summary>
        public float Elevator => elevatorPart && !elevatorPart.IsDetached() ? Angle * gearing : 0f;
        internal static void Add(Dictionary<string,UnitPart> parts, Transform root, string side, Transform servo)
        {
            var part = (AeroPart)parts["tail_" + side];
            var rear = (AeroPart)parts["elevator_" + side];
            var trim = part.gameObject.AddComponent<StabiliserTrim>();
            trim.owner = part; trim.elevatorPart = rear;
            trim.servo = servo;
            trim.tail = Rigging.Node("BSO1_Pivot_tail_" + side);
            trim.elevatorBase = Rigging.Node("BSO1_Tail_elevator_" + side);
            trim.elevator = Rigging.Node("BSO1_Pivot_elevator_" + side);
            trim.gearing = RigFrames.Row(trim.elevator.name).full / RigFrames.Row(trim.tail.name).full;
            trim.tailStrip = Strip(part, "BSO1_TailStrip", root);
            trim.elevatorStrip = Strip(rear, "BSO1_ElevatorStrip", root);
        }
        static Transform Strip(AeroPart part, string name, Transform root)
        {
            var strip = new GameObject(name).transform;
            strip.SetParent(part.transform, false);
            strip.rotation = root.rotation;
            part.LiftNormal.SetParent(strip, true);
            return strip;
        }
        void FixedUpdate()
        {
            if (!owner || owner.IsDetached()) { enabled = false; return; }
            // The servo frame only ever turns about its own X, so its quaternion is (sin, 0, 0, cos) of half the angle.
            var q = servo.localRotation;
            float next = Mathf.Max(2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg, -Flight.TailDown);
            if (next == Angle) return;
            Angle = next;
            var turn = Quaternion.Euler(next, 0f, 0f);
            tail.localRotation = tailStrip.localRotation = turn;
            if (!elevatorPart || elevatorPart.IsDetached()) return;
            elevatorBase.localRotation = turn;
            elevator.localRotation = Quaternion.Euler(next * gearing, 0f, 0f);
            elevatorStrip.localRotation = Quaternion.Euler(next * (1f + gearing), 0f, 0f);
        }
    }

    /// <summary>Drag of the flaps of one side: grows with the position of the outer flap and leaves with it.</summary>
    public sealed class FlapDrag : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<HighLiftDevice,float> Extended = AccessTools.FieldRefAccess<HighLiftDevice,float>("position");
        public AeroPart part;
        public HighLiftDevice flap;
        public float clean;
        internal static void Add(AeroPart part)
        {
            var drag = part.gameObject.AddComponent<FlapDrag>();
            drag.part = part;
            drag.flap = part.GetComponent<HighLiftDevice>();
        }
        void Start() => clean = part.dragArea;
        void FixedUpdate()
        {
            if (!part || !flap || part.IsDetached()) { enabled = false; return; }
            part.dragArea = clean + Flight.FlapDragArea * Extended(flap);
        }
    }

    /// <summary>
    /// Surfaces of one side that have no part of their own: the inner leading edge follows the outer one, the middle elevon the outer one.
    /// Drawing only, their lift is in the rows of wing1_F and aileron_. The inner flap is moved by the high-lift device of the wing root.
    /// </summary>
    public sealed class CoupledSurfaces : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<HighLiftDevice,float> Extended = AccessTools.FieldRefAccess<HighLiftDevice,float>("position");
        public UnitPart root, panel, edgePart, elevonPart;
        public HighLiftDevice edge;
        public Transform edgeNode, elevon, elevonNode;
        public float full;
        float shown;
        Quaternion turned = Quaternion.identity;
        internal static void Add(Dictionary<string,UnitPart> parts, string side)
        {
            var c = parts["wingRoot_" + side].gameObject.AddComponent<CoupledSurfaces>();
            c.root = parts["wingRoot_" + side]; c.panel = parts["wing1_" + side];
            c.edgePart = parts["wing1_F" + side]; c.elevonPart = parts["aileron_" + side];
            c.edge = c.edgePart.GetComponent<HighLiftDevice>();
            c.edgeNode = Rigging.Node("BSO1_LeadIn_" + side);
            c.full = RigFrames.Row("BSO1_LeadIn_" + side).full;
            c.elevon = Rigging.Node("BSO1_Pivot_aileron_" + side);
            c.elevonNode = Rigging.Node("BSO1_ElevonMid_" + side);
        }
        void FixedUpdate()
        {
            if (!root || root.IsDetached()) { enabled = false; return; }
            // A lost outer surface leaves the inner one where it is.
            if (edge && edgePart && !edgePart.IsDetached())
            {
                float k = Extended(edge);
                if (k != shown) { shown = k; edgeNode.localRotation = Quaternion.Euler(full * k, 0f, 0f); }
            }
            if (!elevon || !panel || panel.IsDetached() || !elevonPart || elevonPart.IsDetached()) return;
            var q = elevon.localRotation;
            if (q == turned) return;
            turned = q;
            elevonNode.localRotation = q;
        }
    }

    /// <summary>
    /// What the force law of the game leaves out above Mach .85: the wave drag of the body and its lift, and the centre of lift that moves aft.
    /// The drag goes on the hub as drag area. The lift moves as wing area from the strip of the hub to that of the rear body, 15 m behind it: the
    /// sum stays the same. FuelSystem pumps fuel after it. verify_balance.py reads the tables and repeats the law.
    /// </summary>
    public sealed class CompressibleFlow : MonoBehaviour
    {
        // Wave drag of the clean aircraft as drag / dynamic pressure (m2), and the growth of drag due to lift (x lift coefficient squared).
        static readonly float[] FlowMach = { .85f, .95f, 1.00f, 1.05f, 1.10f, 1.20f, 1.40f, 1.70f, 2.00f };
        static readonly float[] WaveArea = { 0f, .55f, 1.70f, 2.80f, 3.00f, 2.75f, 2.30f, 1.95f, 1.90f };
        static readonly float[] WaveLift = { 0f, .01f, .03f, .05f, .065f, .080f, .105f, .135f, .160f };
        static readonly float[] ShiftMach = { .80f, .95f, 1.05f, 1.20f, 1.40f };
        static readonly float[] ShiftShare = { 0f, .20f, .60f, .90f, 1f };
        internal const float ShiftArea = 42f;                       // m2 that change place at full shift
        internal const float LiftSlope = 2.7f;                      // whole aircraft, per radian, for the drag due to lift
        // The radar fin is a blunt body: beyond Mach .85 its drag grows with the shift up to this factor.
        internal const float FinWave = 3f;
        public Aircraft aircraft;
        public AeroPart hub, rear;
        public float hubArea, rearArea;
        float added;
        /// <summary>Mach number of the last step, and how far the centre of lift has gone aft (0 subsonic, 1 supersonic).</summary>
        public float Mach { get; private set; }
        public float Shift { get; private set; }

        internal static void Install(Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var c = a.gameObject.AddComponent<CompressibleFlow>();
            c.aircraft = a;
            c.hub = (AeroPart)parts["BSO1"]; c.rear = (AeroPart)parts["fuselage_R"];
            c.hubArea = c.hub.GetWingArea(); c.rearArea = c.rear.GetWingArea();
        }
        internal static float ShiftAt(float mach) => FlightLimits.Table(ShiftMach, ShiftShare, mach);
        void FixedUpdate()
        {
            Mach = aircraft.speed / Mathf.Max(LevelInfo.GetSpeedOfSound(transform.GlobalPosition().y), 200f);
            Shift = ShiftAt(Mach);
            if (!aircraft.LocalSim || !aircraft.rb) return;
            float want = 0f;
            bool fin = RadarFin.Attached(aircraft);
            if (Mach > FlowMach[0])
            {
                var v = transform.InverseTransformDirection(aircraft.rb.linearVelocity - aircraft.GetWindVelocity());
                float lift = LiftSlope * (Mathf.Atan2(-v.y, Mathf.Max(v.z, 1f)) + Flight.WingIncidence * Mathf.Deg2Rad);
                want = FlightLimits.Table(FlowMach, WaveArea, Mach) + Flight.WingM2 * FlightLimits.Table(FlowMach, WaveLift, Mach) * lift * lift;
            }
            if (fin) want += RadarFin.DragArea * (1f + FinWave * Shift);
            // AeroPart.dragArea is twice the drag over the dynamic pressure. Others add to it too (doors, stores), so only the change is written.
            hub.dragArea += 2f * want - added;
            added = 2f * want;
            float moved = ShiftArea * Shift;
            if (hub.GetWingArea() != hubArea - moved) hub.SetWingArea(hubArea - moved);
            if (rear && !rear.IsDetached() && rear.GetWingArea() != rearArea + moved) rear.SetWingArea(rearArea + moved);
        }
    }

    // Native damage is the one source of state. Subscribe only on the BSO-1
    // actuator. Intact surfaces need no per-frame polling, including on AI aircraft.
    public sealed class FlightControlHealth : MonoBehaviour
    {
        public UnitPart owner;
        public ControlSurface servo;
        public HighLiftDevice device;
        void Awake()
        {
            enabled = false;
            owner.onApplyDamage += Damaged;
        }
        void Damaged(UnitPart.OnApplyDamage hit)
        {
            if (hit.hitPoints > 25f || enabled) return;
            if (servo) servo.SetLocked(true);
            if (device) device.enabled = false;
            enabled = true;
        }
        void FixedUpdate()
        {
            if (!owner || owner.IsDetached()) { enabled = false; return; }
            if (owner.hitPoints < 100f) return;
            if (servo) servo.SetLocked(false);
            if (device) device.enabled = true;
            enabled = false;
        }
        void OnDestroy()
        {
            if (owner) owner.onApplyDamage -= Damaged;
        }
    }
}
