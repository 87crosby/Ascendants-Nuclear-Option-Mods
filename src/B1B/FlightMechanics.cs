using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace B1B
{
    internal static partial class Flight
    {
        // Slats go first and come in last, flaps follow. The B-1B handbook speeds are 139 m/s for slats
        // and 113 m/s for full flap. The area rows stand for the lift that a slotted flap adds to the whole
        // panel in front of it, so they are larger than the metal that slides out.
        internal const float SlatDeployed = 125f, SlatRetracted = 152f, FlapDeployed = 113f, FlapRetracted = 142f;
        const float StabPitch = 23f, StabRoll = 6.5f, StabServo = 48f, RudderYaw = 25f, RudderServo = 40f;
        // Trailing edge down stop, pitch and roll together. Beyond it the lower rudder at full travel cuts into the
        // stabilator, and above 14 degrees of alpha more travel only stalls the tail (verify_balance.py).
        internal const float StabDown = 10f;

        /// <summary>Donor actuators that would fight the B-1B ones for the same area or the same transform. Must run before
        /// InstallSweep: that one refuses a wing panel that still has a second owner of its area.</summary>
        static void RemoveDonorActuators(Dictionary<string,UnitPart> parts)
        {
            foreach (var side in new[] { "L", "R" })
            {
                foreach (var key in new[] { "flap_", "aileron_" })
                    foreach (var c in parts[key + side].GetComponents<ControlSurface>()) UnityEngine.Object.DestroyImmediate(c);
                foreach (var key in new[] { "wing1_", "wing2_", "wingtip_", "wingRoot_" })
                    foreach (var c in parts[key + side].GetComponents<HighLiftDevice>()) UnityEngine.Object.DestroyImmediate(c);
            }
        }

        /// <summary>Every moving surface sits on its rig node, and its lift frame turns with it (L29).</summary>
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            void Control(string part, string node, float pitch, float roll, float yaw, float speed)
            {
                var owner = (AeroPart)parts[part];
                var ctrl = owner.GetComponent<ControlSurface>();
                if (!ctrl) ctrl = owner.gameObject.AddComponent<ControlSurface>();
                var output = RigFrames.Build(root, owner.transform, node);
                // The native actuator is symmetric. It turns a bare servo frame, StabStops passes that on to the metal.
                bool stop = pitch != 0f;
                var servo = stop ? Frame("B1B_Servo_" + part, output.parent) : output;
                if (stop) StabStops.Add(owner, servo, output);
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
                owner.LiftNormal.SetParent(output, true);
                Watch(owner);
            }

            // extraArea (m^2) and liftDegrees belong to the aerodynamic strip, the rig row to the metal.
            void HighLift(string key, float deployed, float retracted, float extraArea, float liftDegrees)
            {
                var part = (AeroPart)parts[key + side];
                string name = "B1B_Pivot_" + key + side;
                var node = RigFrames.Build(root, part.transform, name);
                var strip = Frame("B1B_HighLift_" + key + side, part.LiftNormal.parent);
                strip.rotation = root.rotation;
                part.LiftNormal.SetParent(strip, true);
                var device = part.GetComponent<HighLiftDevice>();
                if (!device) device = part.gameObject.AddComponent<HighLiftDevice>();
                Put(device, "aeroPart", part);
                Put(device, "swingWingController", root.GetComponent<SwingWingController>());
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

            // Positive local X angle lowers the leading edge. Pull is pitch -1, right roll is roll +1.
            Control("elevator_" + side, "B1B_Pivot_elevator_" + side, -StabPitch, sign * StabRoll, 0f, StabServo);
            if (sign == 1) Control("tail_R", "B1B_Pivot_tail_R", 0f, 0f, -RudderYaw, RudderServo);
            HighLift("wing1_F",  SlatDeployed, SlatRetracted, 14.0f, 0f);
            HighLift("wing2_F",  SlatDeployed, SlatRetracted, 14.0f, 0f);
            HighLift("flap_",    FlapDeployed, FlapRetracted, 31.0f, 7f);
            HighLift("aileron_", FlapDeployed, FlapRetracted, 25.0f, 7f);
        }

        static void InstallSpoilers(Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var root = a.transform;
            var unit = a.gameObject.AddComponent<Spoilers>();
            unit.aircraft = a;
            unit.sweep = a.GetComponent<SweepGuard>();
            var rows = Rig.Rows.Where(r => r.name.StartsWith("B1B_Spoiler_", StringComparison.Ordinal)).ToArray();
            if (rows.Length != 8) throw new InvalidOperationException("B-1B needs four spoilers per side, rig has " + rows.Length);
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
                    var tilt = Frame("B1B_Spoiled_" + key + side, part.transform);
                    tilt.rotation = root.rotation;
                    inner.SetParent(tilt, true);
                    strips.Add(tilt);
                }
            unit.strips = strips.ToArray();

            var vanes = a.gameObject.AddComponent<RideVanes>();
            vanes.aircraft = a;
            vanes.owner = parts["cockpit"];
            vanes.left = RigFrames.Build(root, parts["cockpit"].transform, "B1B_Vane_L");
            vanes.right = RigFrames.Build(root, parts["cockpit"].transform, "B1B_Vane_R");
        }
        static readonly string[] SpoiledStrips = { "wing2_", "aileron_" };
    }

    /// <summary>
    /// Four spoilers per side: roll with the stabilators, air brake at idle, lift dump on the ground.
    /// They lock flush as the wing sweeps, because the inner panels then slide towards the slot.
    /// </summary>
    public sealed class Spoilers : MonoBehaviour
    {
        // Degrees of panel angle. LiftPerDegree = strip tilt per degree of panel.
        internal const float RollTravel = 40f, BrakeTravel = 24f, DumpTravel = 55f, Servo = 75f;
        internal const float LiftPerDegree = .16f, LockFrom = 42f, LockAt = 50f;
        const float PanelDragM2 = 1.05f;        // .85 m^2 of panel at a flat-plate coefficient of 1.24
        public Aircraft aircraft;
        public SweepGuard sweep;
        public Transform[] panels, strips;
        public AeroPart[] owners;
        public int[] sides;
        /// <summary>Mean panel angle per side in degrees, for displays and QA.</summary>
        public float Left { get; private set; }
        public float Right { get; private set; }
        public bool Dumping { get; private set; }
        /// <summary>0 locked flush, 1 free.</summary>
        public float Authority { get; private set; } = 1f;
        ControlInputs inputs;
        void Awake() => inputs = aircraft.GetInputs();

        void FixedUpdate()
        {
            Authority = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(LockFrom, LockAt, sweep.Angle));
            bool idle = inputs.throttle < .01f;
            bool wheels = aircraft.gearDeployed && aircraft.radarAlt < .35f;
            Dumping = idle && wheels && aircraft.speed > 12f;
            // No air brake low on the approach: the lift loss would drop the aircraft out of its flare.
            float common = Dumping ? DumpTravel
                : idle && !wheels && aircraft.speed > 60f && !(aircraft.gearDeployed && aircraft.radarAlt < 60f) ? BrakeTravel : 0f;
            float roll = Mathf.Clamp(inputs.roll, -1f, 1f), step = Servo * Time.fixedDeltaTime;
            Left = Mathf.MoveTowards(Left, Authority * Side(common, -roll), step);
            Right = Mathf.MoveTowards(Right, Authority * Side(common, roll), step);
            for (int i = 0; i < panels.Length; i++)
            {
                var part = owners[i];
                if (!part || part.hitPoints <= 25f || !panels[i]) continue;
                float angle = sides[i] < 0 ? Left : Right;
                panels[i].localRotation = Quaternion.Euler(angle, 0f, 0f);
                if (angle < .5f || !aircraft.LocalSim || part.IsDetached() || !part.rb) continue;
                var v = part.rb.velocity - aircraft.GetWindVelocity();
                float sine = Mathf.Sin(angle * Mathf.Deg2Rad);
                part.rb.AddForce(v * (-.5f * aircraft.airDensity * v.magnitude * PanelDragM2 * sine * sine));
            }
            for (int i = 0; i < strips.Length; i++)
                if (strips[i]) strips[i].localRotation = Quaternion.Euler(LiftPerDegree * (i < strips.Length / 2 ? Left : Right), 0f, 0f);
        }
        static float Side(float common, float command) =>
            Mathf.Clamp(command >= 0f ? common + RollTravel * command : common * (1f + command), 0f, DumpTravel);
    }

    /// <summary>The nose vanes of the ride control system. Small quick deflections against pitch and yaw rate.
    /// Visual only: the damping itself is part of the stock fly-by-wire filter.</summary>
    public sealed class RideVanes : MonoBehaviour
    {
        public Aircraft aircraft;
        public UnitPart owner;
        public Transform left, right;
        const float Travel = 20f, Servo = 140f;
        float pitch, yaw;
        void Update()
        {
            if (!owner || owner.IsDetached() || owner.hitPoints <= 25f || !aircraft.rb) return;
            float active = Mathf.InverseLerp(90f, 170f, aircraft.speed);
            if (active <= 0f && pitch == 0f && yaw == 0f) return;
            var rate = aircraft.transform.InverseTransformDirection(owner.rb ? owner.rb.angularVelocity : Vector3.zero);
            float step = Servo * Time.deltaTime;
            // Positive x rate is nose down. The vanes push the other way: leading edges up.
            pitch = Mathf.MoveTowards(pitch, Mathf.Clamp(-rate.x * 160f * active, -.8f * Travel, .8f * Travel), step);
            yaw = Mathf.MoveTowards(yaw, Mathf.Clamp(rate.y * 200f * active, -.6f * Travel, .6f * Travel), step);
            // The hinge axes point outboard on both sides, so the same sign is opposite pitch.
            right.localRotation = Quaternion.Euler(Mathf.Clamp(pitch + yaw, -Travel, Travel), 0f, 0f);
            left.localRotation = Quaternion.Euler(Mathf.Clamp(-pitch + yaw, -Travel, Travel), 0f, 0f);
        }
    }

    /// <summary>One stabilator half: follows its native actuator, but never further trailing edge down than the stop.</summary>
    public sealed class StabStops : MonoBehaviour
    {
        public UnitPart owner;
        public Transform servo, surface;
        /// <summary>Degrees, trailing edge up positive (the sign of the rig row).</summary>
        public float Angle { get; private set; }
        internal static void Add(UnitPart part, Transform servo, Transform surface)
        {
            var stop = part.gameObject.AddComponent<StabStops>();
            stop.owner = part;
            stop.servo = servo;
            stop.surface = surface;
        }
        void FixedUpdate()
        {
            if (!owner || owner.IsDetached()) { enabled = false; return; }
            // The servo frame only ever turns about its own X, so its quaternion is (sin, 0, 0, cos) of half the angle.
            var q = servo.localRotation;
            Angle = Mathf.Max(2f * Mathf.Atan2(q.x, q.w) * Mathf.Rad2Deg, -Flight.StabDown);
            surface.localRotation = Quaternion.Euler(Angle, 0f, 0f);
        }
    }

    // Native damage is the one source of state. Subscribe only on the B-1B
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
