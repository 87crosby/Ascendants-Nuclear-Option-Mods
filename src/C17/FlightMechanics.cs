using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace C17
{
    internal static partial class Flight
    {
        // Slats go first and come in last, flaps follow. The area rows stand for the lift that a double-slotted flap in the jet of the engines
        // adds to the whole panel in front of it, so they are much larger than the metal that slides out.
        // True airspeed in m/s, as HighLiftDevice works.
        internal const float SlatDeployed = 78f, SlatRetracted = 122f, FlapDeployed = 74f, FlapRetracted = 118f;
        // Drag area that full flap adds on each side, in the unit of AeroPart.dragArea. The lift rows alone gave a lift to drag ratio of 11 with
        // everything down and an aircraft that would not slow down; blown flaps in the jet of four engines cost far more than that.
        internal const float FlapDragArea = 30f;
        const float ElevatorTravel = 27f, ElevatorServo = 45f, AileronTravel = 25f, AileronServo = 50f, RudderTravel = 28f, RudderServo = 40f;
        // Trailing edge down stop of the elevators: more travel only stalls the tail.
        internal const float ElevatorDown = 15f;
        // Incidence that the stabiliser strip adds with full flap, and its rate in degrees per second.
        internal const float StabTrim = -7f, StabTrimRate = .5f;
        // Body angle on the wheels at which the pull is gone. The rear of the wheel pods touches first.
        internal const float GroundPitchLimit = 5.7f;

        /// <summary>Donor actuators that would fight the C-17 ones for the same area or the same transform.</summary>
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
                var servo = stop ? Frame("C17_Servo_" + part, output.parent) : output;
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
                // The inboard flap is drawn on the wing root and has no part: its row gives that panel the lift of a flapped wing.
                string name = (key == "wingRoot_" ? "C17_FlapIn_" : "C17_Pivot_" + key) + side;
                var node = Rigging.Node(name);
                var strip = Frame("C17_HighLift_" + key + side, part.LiftNormal.parent);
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
            Control("elevator_" + side, "C17_Pivot_elevator_" + side, -ElevatorTravel, 0f, 0f, ElevatorServo);
            Control("aileron_" + side, "C17_Pivot_aileron_" + side, 0f, sign * AileronTravel, 0f, AileronServo);
            if (sign == 1)
            {
                Control("rudder", "C17_Pivot_rudder", 0f, 0f, -RudderTravel, RudderServo);
                RudderTail.Add(parts["rudder"]);
            }
            // All flap lift comes from these rows: the airfoils have no camber change.
            HighLift("wing1_F",   SlatDeployed, SlatRetracted, 40.0f, 4f);
            HighLift("wing2_F",   SlatDeployed, SlatRetracted, 14.0f, 4f);
            HighLift("wingRoot_", FlapDeployed, FlapRetracted, 94.0f, 4f);
            HighLift("flap_",     FlapDeployed, FlapRetracted, 86.0f, 9f);
            FlapDrag.Add((AeroPart)parts["flap_" + side]);
            InboardSurfaces.Add(parts, root, side);
            StabiliserTrim.Add(parts["tail_" + side], root, Rigging.Node("C17_Pivot_tail_" + side),
                Rigging.Node("C17_Trim_elevator_" + side), new[] { parts["flap_L"], parts["flap_R"] });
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
            // The origin rises .25 m by the rotation alone. The low point of the pods is 4 m and the end of the ramp fairing 26 m behind it: 2 degrees
            // for every metre are safe for both.
            float limit = GroundPitchLimit + 2f * Mathf.Max(0f, a.radarAlt - .6f);
            inputs.pitch = Mathf.Max(inputs.pitch, -Mathf.Clamp01((limit - angle - .6f * rate) / 3f));
        }

        static void InstallSpoilers(Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var root = a.transform;
            var unit = a.gameObject.AddComponent<Spoilers>();
            unit.aircraft = a;
            var rows = Rig.Rows.Where(r => r.name.StartsWith("C17_Spoiler_", StringComparison.Ordinal)).ToArray();
            if (rows.Length == 0 || rows.Length % 2 != 0) throw new InvalidOperationException("C-17 spoiler rows: " + rows.Length);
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
                    var tilt = Frame("C17_Spoiled_" + key + side, part.transform);
                    tilt.rotation = root.rotation;
                    inner.SetParent(tilt, true);
                    strips.Add(tilt);
                }
            unit.strips = strips.ToArray();
            unit.shares = SpoiledShare;
        }
        // Share of the tilt per strip: two panels on the wing root and two on the panel outboard of it.
        static readonly string[] SpoiledStrips = { "wingRoot_", "wing1_", "flap_" };
        static readonly float[] SpoiledShare = { .60f, 1f, 1f };
    }

    /// <summary>
    /// Spoiler panels of the rig, the same number on both sides: roll with the ailerons, air brake at idle, lift dump on the ground.
    /// </summary>
    public sealed class Spoilers : MonoBehaviour
    {
        // Degrees of panel angle. LiftPerDegree = strip tilt per degree of panel, for roll and lift dump.
        internal const float RollTravel = 40f, BrakeTravel = 24f, DumpTravel = 55f, Servo = 75f;
        internal const float LiftPerDegree = .20f;
        // The air brake is a state of its own. It runs slowly, costs a quarter of the lift of a roll spoiler and drags twice as much, so
        // that the lever at idle slows the aircraft down and does not drop it. Opens after BrakeDelay below 1 % power, shuts above BrakeShut.
        internal const float BrakeRate = 7f, BrakeLiftPerDegree = .05f, BrakeDelay = .7f, BrakeShut = .05f;
        // Drag area per panel of a set of eight, the number that verify_balance.py counts. Scaled to the rows of the rig.
        const float PanelDragM2 = 1.05f, BrakeDragM2 = 2.10f;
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
            float perPanel = 8f / panels.Length;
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
            var hinge = new GameObject("C17_ElevatorHinge").transform;
            hinge.SetParent(part.transform, false);
            hinge.SetPositionAndRotation(surface.parent.position, surface.parent.rotation);
            stop.strip = new GameObject("C17_ElevatorStrip").transform;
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
    /// Stabiliser trim of one side: 0 with the flaps in, StabTrim with full flap. It turns the lift strip of tail_ and the drawn
    /// stabiliser and elevator. A lost flap leaves the trim to the other one, a shot-up stabiliser stays where it is.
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
        internal static void Add(UnitPart part, Transform root, Transform tail, Transform elevator, UnitPart[] flapParts)
        {
            var trim = part.gameObject.AddComponent<StabiliserTrim>();
            trim.owner = part;
            trim.flapParts = flapParts;
            var strip = new GameObject("C17_TrimStrip").transform;
            strip.SetParent(part.transform, false);
            strip.rotation = root.rotation;
            ((AeroPart)part).LiftNormal.SetParent(strip, true);
            trim.nodes = new[] { strip, tail, elevator };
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
    /// Slat drawn on the inner wing panel. It has no part of its own and follows the outer one. Drawing only: its lift is in the
    /// table of wing1_F. The inner flap is moved by the high-lift device of the wing root.
    /// </summary>
    public sealed class InboardSurfaces : MonoBehaviour
    {
        static readonly AccessTools.FieldRef<HighLiftDevice,float> Extended = AccessTools.FieldRefAccess<HighLiftDevice,float>("position");
        public UnitPart owner;
        public HighLiftDevice[] devices;
        public Transform[] nodes;
        public Vector3[] slides;
        public float[] full;
        float[] shown;
        internal static void Add(Dictionary<string,UnitPart> parts, Transform root, string side)
        {
            var c = parts["wingRoot_" + side].gameObject.AddComponent<InboardSurfaces>();
            c.owner = parts["wingRoot_" + side];
            var rows = new[] { ("C17_SlatIn_" + side, "wing1_F" + side) }.Where(r => Rigging.IsRow(r.Item1)).ToArray();
            c.devices = rows.Select(r => parts[r.Item2].GetComponent<HighLiftDevice>()).ToArray();
            c.nodes = rows.Select(r => Rigging.Node(r.Item1)).ToArray();
            c.slides = rows.Select((r, i) => RigFrames.Slide(root, c.nodes[i], r.Item1)).ToArray();
            c.full = rows.Select(r => RigFrames.Row(r.Item1).full).ToArray();
        }
        void Awake() => shown = new float[nodes.Length];
        void FixedUpdate()
        {
            if (!owner || owner.IsDetached()) { enabled = false; return; }
            // A lost outer surface leaves the inner one where it is.
            for (int i = 0; i < nodes.Length; i++)
            {
                if (!devices[i] || !nodes[i]) continue;
                float k = Extended(devices[i]);
                if (k == shown[i]) continue;
                shown[i] = k;
                nodes[i].localPosition = slides[i] * k;
                nodes[i].localRotation = Quaternion.Euler(full[i] * k, 0f, 0f);
            }
        }
    }

    /// <summary>
    /// Rear half of the double-hinged rudder. It hangs on the front half and turns a further 16 degrees at full travel. Drawing only: its lift
    /// is in the area of the rudder strip.
    /// </summary>
    public sealed class RudderTail : MonoBehaviour
    {
        public UnitPart owner;
        public Transform front, rear;
        public float ratio;
        float shown;
        internal static void Add(UnitPart part)
        {
            const string ahead = "C17_Pivot_rudder", behind = "C17_RudderAft";
            if (!Rigging.IsRow(ahead) || !Rigging.IsRow(behind)) { Rigging.Log("the rig has no rear rudder"); return; }
            var tail = part.gameObject.AddComponent<RudderTail>();
            tail.owner = part;
            tail.front = Rigging.Node(ahead); tail.rear = Rigging.Node(behind);
            tail.ratio = RigFrames.Row(behind).full / RigFrames.Row(ahead).full;
        }
        void LateUpdate()
        {
            if (!owner || owner.IsDetached()) { enabled = false; return; }
            // Both nodes only ever turn about their own X, so the quaternion is (sin, 0, 0, cos) of half the angle.
            var q = front.localRotation;
            float angle = 2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg;
            if (angle == shown) return;
            shown = angle;
            rear.localRotation = Quaternion.Euler(angle * ratio, 0f, 0f);
        }
    }

    // Native damage is the one source of state. Subscribe only on the C-17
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
