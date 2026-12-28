using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AN225
{
    internal static partial class Flight
    {
        // Slats go first and come in last, flaps follow. The area rows stand for the lift that a slotted flap adds to the
        // whole panel in front of it, so they are larger than the metal that slides out.
        // True airspeed in m/s, as HighLiftDevice works. Full flap up to the approach speed of 640 t.
        internal const float SlatDeployed = 96f, SlatRetracted = 138f, FlapDeployed = 92f, FlapRetracted = 138f;
        const float ElevatorTravel = 26f, ElevatorServo = 32f, AileronTravel = 22f, AileronServo = 36f, RudderTravel = 24f, RudderServo = 30f;
        // Trailing edge down stop of the elevators: more travel only stalls the tail.
        internal const float ElevatorDown = 13f;
        // Incidence that the stabiliser strip adds with full flap, and its rate in degrees per second.
        internal const float StabTrim = -3f, StabTrimRate = .5f;
        // Body angle on the wheels at which the pull is gone, before the end of the gear fairing touches (verify_balance.py).
        internal const float GroundPitchLimit = 6.8f;

        /// <summary>Donor actuators that would fight the An-225 ones for the same area or the same transform.</summary>
        static void RemoveDonorActuators(Dictionary<string,UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                foreach (var key in new[] { "flap_", "tail_" })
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
                // The native actuator is symmetric. It turns a bare servo frame, ElevatorStops passes that on to the metal.
                bool stop = pitch != 0f;
                var servo = stop ? Frame("AN225_Servo_" + part, output.parent) : output;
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
                if (stop) ElevatorStops.Add(owner, servo, output);
                else owner.LiftNormal.SetParent(output, true);
                Watch(owner);
            }

            // extraArea (m^2) and liftDegrees belong to the aerodynamic strip, the rig row to the metal.
            void HighLift(string key, float deployed, float retracted, float extraArea, float liftDegrees)
            {
                var part = (AeroPart)parts[key + side];
                // The inner flaps are drawn on the wing root and have no part: their row gives that panel the lift of a flapped wing.
                string name = (key == "wingRoot_" ? "AN225_FlapIn_" : "AN225_Pivot_" + key) + side;
                var node = Rigging.Node(name);
                var strip = Frame("AN225_HighLift_" + key + side, part.LiftNormal.parent);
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
            // sides point the same way, so the sign of the side makes an aileron pair move opposite.
            Control("elevator_" + side, "AN225_Pivot_elevator_" + side, -ElevatorTravel, 0f, 0f, ElevatorServo);
            Control("aileron_" + side, "AN225_Pivot_aileron_" + side, 0f, sign * AileronTravel, 0f, AileronServo);
            // Both rudders turn the same way. The lower one follows the upper one of its fin (Followers).
            Control("rudder_" + side, "AN225_Pivot_rudder_" + side, 0f, 0f, -RudderTravel, RudderServo);
            // All flap lift comes from these rows: the airfoils have no camber change.
            HighLift("wing1_F",   SlatDeployed, SlatRetracted, 95.0f, 3f);
            HighLift("wing2_F",   SlatDeployed, SlatRetracted, 24.0f, 3f);
            HighLift("wingRoot_", FlapDeployed, FlapRetracted, 100.0f, 3f);
            HighLift("flap_",     FlapDeployed, FlapRetracted, 125.0f, 9f);
            Followers.Add(parts, root, side);
            // Elevator, fin and rudder are parts of their own and ride on the trimmed tailplane.
            StabiliserTrim.Add(parts["tail_" + side], root, new[] { "AN225_Pivot_tail_" + side, "AN225_Trim_elevator_" + side, "AN225_Pivot_fin_" + side,
                "AN225_Trim_rudder_" + side }, new[] { parts["flap_L"], parts["flap_R"] });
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
            // The origin rises by the rotation alone. The end of the gear fairing is 11 m behind the wheels: 5 degrees for every metre.
            float limit = GroundPitchLimit + 4f * Mathf.Max(0f, a.radarAlt - .5f);
            inputs.pitch = Mathf.Max(inputs.pitch, -Mathf.Clamp01((limit - angle - .6f * rate) / 3f));
        }

        static void InstallSpoilers(Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var root = a.transform;
            var unit = a.gameObject.AddComponent<Spoilers>();
            unit.aircraft = a;
            var rows = Rig.Rows.Where(r => r.name.StartsWith("AN225_Spoiler_", StringComparison.Ordinal)).ToArray();
            if (rows.Length == 0 || rows.Length % 2 != 0) throw new InvalidOperationException("An-225 spoiler rows: " + rows.Length);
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
                    var tilt = Frame("AN225_Spoiled_" + key + side, part.transform);
                    tilt.rotation = root.rotation;
                    inner.SetParent(tilt, true);
                    strips.Add(tilt);
                }
            unit.strips = strips.ToArray();
            unit.shares = SpoiledShare;
        }
        // Share of the tilt per strip: two panels cover two thirds of the wing root, six the panel outboard of it.
        static readonly string[] SpoiledStrips = { "wingRoot_", "wing1_", "flap_" };
        static readonly float[] SpoiledShare = { .60f, 1f, 1f };
    }

    /// <summary>
    /// Spoiler panels of the rig, the same number on both sides: roll with the ailerons, air brake at idle, lift dump on the ground.
    /// </summary>
    public sealed class Spoilers : MonoBehaviour
    {
        // Degrees of panel angle. LiftPerDegree = strip tilt per degree of panel, for roll and lift dump.
        internal const float RollTravel = 50f, BrakeTravel = 24f, DumpTravel = 55f, Servo = 60f;
        internal const float LiftPerDegree = .26f;
        // The air brake is a state of its own. It runs slowly, costs a quarter of the lift of a roll spoiler and drags twice as much, so
        // that the lever at idle slows the aircraft down and does not drop it. Opens after BrakeDelay below 1 % power, shuts above BrakeShut.
        internal const float BrakeRate = 6f, BrakeLiftPerDegree = .05f, BrakeDelay = .7f, BrakeShut = .05f;
        // Drag area per panel of a set of sixteen, the number that verify_balance.py counts. Scaled to the rows of the rig.
        const float PanelDragM2 = 3.60f, BrakeDragM2 = 6.40f;
        const float PanelSet = 16f;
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
            bool open = asked && !wheels && aircraft.speed > 60f && !(aircraft.gearDeployed && aircraft.radarAlt < 60f);
            Brake = Mathf.MoveTowards(Brake, open ? BrakeTravel : 0f, BrakeRate * Time.fixedDeltaTime);
            float common = Dumping ? DumpTravel : Brake;
            float perPanel = PanelSet / panels.Length;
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
                float dragArea = perPanel * (PanelDragM2 * sine * sine + (BrakeDragM2 - PanelDragM2) * brake * brake);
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
            Mathf.Clamp(command >= 0f ? common + RollTravel * command : common * (1f + command), 0f, DumpTravel);
    }

    /// <summary>
    /// One elevator: follows its native actuator, but never further trailing edge down than the stop. The metal hangs on the
    /// trimmed stabiliser; the lift strip turns by the same angle about the untrimmed hinge, because the trim belongs to the
    /// stabiliser strip alone (verify_balance.py).
    /// </summary>
    public sealed class ElevatorStops : MonoBehaviour
    {
        public UnitPart owner;
        public Transform servo, surface, strip;
        /// <summary>Degrees, trailing edge up positive (the sign of the rig row).</summary>
        public float Angle { get; private set; }
        internal static void Add(AeroPart part, Transform servo, Transform surface)
        {
            var stop = part.gameObject.AddComponent<ElevatorStops>();
            stop.owner = part;
            stop.servo = servo;
            stop.surface = surface;
            var hinge = new GameObject("AN225_ElevatorHinge").transform;
            hinge.SetParent(part.transform, false);
            hinge.SetPositionAndRotation(surface.parent.position, surface.parent.rotation);
            stop.strip = new GameObject("AN225_ElevatorStrip").transform;
            stop.strip.SetParent(hinge, false);
            part.LiftNormal.SetParent(stop.strip, true);
        }
        void FixedUpdate()
        {
            if (!owner || owner.IsDetached()) { enabled = false; return; }
            // The servo frame only ever turns about its own X, so its quaternion is (sin, 0, 0, cos) of half the angle.
            var q = servo.localRotation;
            Angle = Mathf.Max(2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg, -Flight.ElevatorDown);
            surface.localRotation = strip.localRotation = Quaternion.Euler(Angle, 0f, 0f);
        }
    }

    /// <summary>
    /// Stabiliser trim of one side: 0 with the flaps in, StabTrim with full flap. It turns the lift strip of tail_ and the drawn
    /// stabiliser, elevator, fin and rudders. A lost flap leaves the trim to the other one, a shot-up stabiliser stays where it is.
    /// </summary>
    public sealed class StabiliserTrim : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<HighLiftDevice,float> Extended = AccessTools.FieldRefAccess<HighLiftDevice,float>("position");
        public UnitPart owner;
        public HighLiftDevice[] flaps;
        public UnitPart[] flapParts;
        public Transform[] nodes;
        /// <summary>Degrees of incidence added to the stabiliser, negative = leading edge down.</summary>
        public float Degrees { get; private set; }
        internal static void Add(UnitPart part, Transform root, string[] rows, UnitPart[] flapParts)
        {
            var trim = part.gameObject.AddComponent<StabiliserTrim>();
            trim.owner = part;
            trim.flapParts = flapParts;
            var strip = new GameObject("AN225_TrimStrip").transform;
            strip.SetParent(part.transform, false);
            strip.rotation = root.rotation;
            ((AeroPart)part).LiftNormal.SetParent(strip, true);
            var turned = new List<Transform> { strip };
            foreach (var row in rows) if (Rigging.IsRow(row)) turned.Add(Rigging.Node(row));
            trim.nodes = turned.ToArray();
        }
        void Start() => flaps = Array.ConvertAll(flapParts, p => p ? p.GetComponent<HighLiftDevice>() : null);
        void FixedUpdate()
        {
            if (!owner || owner.IsDetached()) { enabled = false; return; }
            if (owner.hitPoints <= 25f) return;
            float sum = 0f;
            int count = 0;
            for (int i = 0; i < flaps.Length; i++)
                if (flaps[i] && !flapParts[i].IsDetached()) { sum += Extended(flaps[i]); count++; }
            if (count == 0) return;
            float next = Mathf.MoveTowards(Degrees, Flight.StabTrim * sum / count, Flight.StabTrimRate * Time.fixedDeltaTime);
            if (next == Degrees) return;
            Degrees = next;
            // Positive local X lowers the leading edge.
            var turn = Quaternion.Euler(-next, 0f, 0f);
            for (int i = 0; i < nodes.Length; i++) if (nodes[i]) nodes[i].localRotation = turn;
        }
    }

    /// <summary>
    /// Metal without a part of its own. The kink flap follows the high-lift device of the wing root, the lower rudder the upper
    /// one of the same fin. Drawing only: their lift is in the tables of wingRoot_ and rudder_.
    /// </summary>
    public sealed class Followers : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<HighLiftDevice,float> Extended = AccessTools.FieldRefAccess<HighLiftDevice,float>("position");
        public UnitPart owner;
        public HighLiftDevice device;
        public Transform node, leader;              // node follows either the device or the leader
        public Vector3 slide;
        public float full;
        float shown;
        internal static void Add(Dictionary<string,UnitPart> parts, Transform root, string side)
        {
            string flap = "AN225_FlapKink_" + side, rudder = "AN225_RudderLow_" + side, lead = "AN225_Pivot_rudder_" + side;
            if (Rigging.IsRow(flap))
            {
                var c = On(parts["wingRoot_" + side], flap);
                c.device = c.owner.GetComponent<HighLiftDevice>();
                c.slide = RigFrames.Slide(root, c.node, flap);
                c.full = RigFrames.Row(flap).full;
            }
            if (Rigging.IsRow(rudder) && Rigging.IsRow(lead)) On(parts["rudder_" + side], rudder).leader = Rigging.Node(lead);
        }
        static Followers On(UnitPart part, string row)
        {
            var c = part.gameObject.AddComponent<Followers>();
            c.owner = part;
            c.node = Rigging.Node(row);
            return c;
        }
        void FixedUpdate()
        {
            if (!owner || owner.IsDetached() || !node) { enabled = false; return; }
            if (leader) node.localRotation = leader.localRotation;
            if (!device) return;
            float k = Extended(device);
            if (k == shown) return;
            shown = k;
            node.localPosition = slide * k;
            node.localRotation = Quaternion.Euler(full * k, 0f, 0f);
        }
    }

    // Native damage is the one source of state. Subscribe only on the An-225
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
