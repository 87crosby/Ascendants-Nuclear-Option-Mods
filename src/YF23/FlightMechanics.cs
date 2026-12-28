using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace YF23
{
    internal static partial class Flight
    {
        // Flap and aileron are two nodes each: the HighLiftDevice turns YF23_Droop_ with airspeed, the ControlSurface turns its child
        // YF23_Pivot_ with stick and pedal. ControlSurface.flap stays false. The leading edge follows LeadingEdge below.
        const float ElevPitch = 25f, ElevYaw = 15f, ElevServo = 75f;        // degrees, degrees, degrees per second
        const float FlapRoll = 15f, FlapYaw = 13f, AileronRoll = 25f, AileronYaw = 23f, RollServo = 90f;
        const float BrakeFlap = 16f, BrakeAileron = 28f, BrakeDrag = .10f;  // degrees; drag = BrakeDrag * density * V^2 per surface, stock total is 1
        const float FlapStrip = 14f, AileronStrip = 7f;                     // degrees of lift strip for the full droop of the metal

        /// <summary>Donor actuators that would fight the YF-23 ones for the same area, transform or drag.</summary>
        static void RemoveDonorActuators(Aircraft a, Dictionary<string,UnitPart> parts)
        {
            foreach (var c in a.GetComponentsInChildren<HighLiftDevice>(true)) UnityEngine.Object.DestroyImmediate(c);
            foreach (var c in a.GetComponentsInChildren<Airbrake>(true)) UnityEngine.Object.DestroyImmediate(c);
            foreach (var c in a.GetComponentsInChildren<ControlSurface>(true)) UnityEngine.Object.DestroyImmediate(c);
        }

        /// <summary>Every moving surface sits on its rig node, and its lift frame turns with it (L29).</summary>
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            void Control(string part, string node, float pitch, float roll, float yaw, float speed)
            {
                var owner = (AeroPart)parts[part];
                var ctrl = owner.gameObject.AddComponent<ControlSurface>();
                var output = Rigging.Node(node);
                Put(ctrl, "visibleMesh", output.gameObject);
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
            void HighLift(string key, string prefix, float extraArea, float liftDegrees)
            {
                var part = (AeroPart)parts[key + side];
                string name = prefix + key + side;
                var node = Rigging.Node(name);
                // The device writes local angles, so the strip needs a level frame of its own above it: straight below the swept hinge
                // it would snap to the hinge axes as soon as the droop moves, 37 degrees on the right and 143 on the left.
                var level = Frame("YF23_HighLiftSeat_" + key + side, part.LiftNormal.parent);
                level.rotation = root.rotation;
                var strip = Frame("YF23_HighLift_" + key + side, level);
                part.LiftNormal.SetParent(strip, true);
                var device = part.gameObject.AddComponent<HighLiftDevice>();
                Put(device, "aeroPart", part);
                Put(device, "swingWingController", null);           // HighLiftDevice.FixedUpdate tests it for null
                Put(device, "speedDeployed", FlightLimits.DroopFull);
                Put(device, "speedRetracted", FlightLimits.DroopGone);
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

            // Speed brake with closed throttle: flaps down, ailerons up, so that lift and pitch moments cancel. The native Airbrake
            // turns the hinge frame between the two nodes: the droop goes on above it, roll and yaw go on below it.
            void Brake(string part, string node, float degrees)
            {
                var owner = (AeroPart)parts[part];
                var brake = owner.gameObject.AddComponent<Airbrake>();
                Put(brake, "transforms", new[] { Rigging.Node(node).parent });
                Put(brake, "constraints", Array.CreateInstance(Field(brake, "constraints").FieldType.GetElementType(), 0));   // never null: Airbrake.cs:73
                Put(brake, "part", owner);
                Put(brake, "aircraft", owner.parentUnit);
                Put(brake, "maxAngle", degrees);
                Put(brake, "openSpeed", 1f);
                Put(brake, "dragAmount", BrakeDrag);
                owner.GetComponent<FlightControlHealth>().brake = brake;
            }

            void Watch(UnitPart part)
            {
                var health = part.GetComponent<FlightControlHealth>();
                if (!health) health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = part.GetComponent<ControlSurface>();
                health.device = part.GetComponent<HighLiftDevice>();
            }

            // A positive turn about the rig axis is trailing edge up on the tail, on the right flap and on the right aileron, and
            // trailing edge down on the left flap and aileron (Rig.g.cs). Pull is pitch -1, right roll +1, right pedal yaw +1.
            // The tail surfaces lean out by 50 degrees: right pedal lifts the right one and lowers the left one. That turns the nose
            // right and rolls the aircraft LEFT with 73 % of the yaw moment, so flaps and ailerons take a share of the pedal.
            // Source/QA/verify_controls.py turns the rig rows with these ranges and proves the moments.
            Control("elevator_" + side, "YF23_Pivot_elevator_" + side, -ElevPitch, 0f, -sign * ElevYaw, ElevServo);
            Control("flap_" + side, "YF23_Pivot_flap_" + side, 0f, FlapRoll, FlapYaw, RollServo);
            Control("aileron_" + side, "YF23_Pivot_aileron_" + side, 0f, AileronRoll, AileronYaw, RollServo);
            Brake("flap_" + side, "YF23_Pivot_flap_" + side, -sign * BrakeFlap);
            Brake("aileron_" + side, "YF23_Pivot_aileron_" + side, sign * BrakeAileron);
            LeadingEdge.Add(root.GetComponent<Aircraft>(), (AeroPart)parts["wing1_F" + side], "YF23_Pivot_wing1_F" + side, .35f);
            LeadingEdge.Add(root.GetComponent<Aircraft>(), (AeroPart)parts["wing2_F" + side], "YF23_Pivot_wing2_F" + side, .25f);
            // The lift frame hangs below both nodes, so the strip takes back what the metal turns beyond its share.
            HighLift("flap_", "YF23_Droop_", 1.6f, FlapStrip - Mathf.Abs(RigFrames.Row("YF23_Droop_flap_" + side).full));
            HighLift("aileron_", "YF23_Droop_", .6f, AileronStrip - Mathf.Abs(RigFrames.Row("YF23_Droop_aileron_" + side).full));
        }
    }

    /// <summary>
    /// Leading-edge flaps: down with angle of attack, a fixed part down at low speed, up again towards the speed of sound.
    /// The native HighLiftDevice only knows a step with alpha, so it stays disabled as the record that the displays read.
    /// </summary>
    public sealed class LeadingEdge : MonoBehaviour
    {
        // Share of the full 28 degrees. Python checks read the literals.
        const float LowSpeedShare = .40f, AlphaStart = 2f, AlphaFull = 18f, MachStart = .85f, MachGone = 1.20f, Rate = 1.2f;
        const float DeadHealth = 25f;
        public Aircraft aircraft;
        public AeroPart[] parts = Array.Empty<AeroPart>();
        public Transform[] nodes = Array.Empty<Transform>();
        public HighLiftDevice[] records = Array.Empty<HighLiftDevice>();
        public float[] angles = Array.Empty<float>(), areas = Array.Empty<float>(), extras = Array.Empty<float>();
        float[] shares;
        static readonly AccessTools.FieldRef<HighLiftDevice,float> Position = AccessTools.FieldRefAccess<HighLiftDevice,float>("position");

        internal static void Add(Aircraft a, AeroPart part, string node, float extraArea)
        {
            var edge = a.GetComponent<LeadingEdge>();
            if (!edge) { edge = a.gameObject.AddComponent<LeadingEdge>(); edge.aircraft = a; }
            var record = part.gameObject.AddComponent<HighLiftDevice>();
            record.enabled = false;
            Array.Resize(ref edge.parts, edge.parts.Length + 1); edge.parts[edge.parts.Length - 1] = part;
            Array.Resize(ref edge.nodes, edge.nodes.Length + 1); edge.nodes[edge.nodes.Length - 1] = Rigging.Node(node);
            Array.Resize(ref edge.records, edge.records.Length + 1); edge.records[edge.records.Length - 1] = record;
            Array.Resize(ref edge.angles, edge.angles.Length + 1); edge.angles[edge.angles.Length - 1] = RigFrames.Row(node).full;
            Array.Resize(ref edge.areas, edge.areas.Length + 1); edge.areas[edge.areas.Length - 1] = part.GetWingArea();
            Array.Resize(ref edge.extras, edge.extras.Length + 1); edge.extras[edge.extras.Length - 1] = extraArea;
        }
        void Awake() { shares = new float[parts.Length]; }

        /// <summary>Deflection 0 to 1 for alpha in degrees, airspeed in m/s and Mach number.</summary>
        internal static float Schedule(float alpha, float speed, float mach)
        {
            float slow = Mathf.InverseLerp(FlightLimits.DroopGone, FlightLimits.DroopFull, speed);
            float share = LowSpeedShare * slow + (speed > 25f ? Mathf.InverseLerp(AlphaStart, AlphaFull, alpha) : 0f);
            return Mathf.Clamp01(share) * Mathf.InverseLerp(MachGone, MachStart, mach);
        }
        void FixedUpdate()
        {
            if (!aircraft.rb) return;
            float speed = aircraft.speed;
            var wind = transform.InverseTransformDirection(aircraft.rb.velocity);
            float alpha = Mathf.Atan2(-wind.y, Mathf.Max(wind.z, 1f)) * Mathf.Rad2Deg;
            float mach = speed / LevelInfo.GetSpeedOfSound(transform.position.y - Datum.LocalSeaY);
            float goal = Schedule(alpha, speed, mach), step = Rate * Time.fixedDeltaTime;
            // The extra area is the low-speed part only, so the balance tables hold at every alpha.
            float slow = Mathf.InverseLerp(FlightLimits.DroopGone, FlightLimits.DroopFull, speed);
            for (int i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (!part || part.hitPoints <= DeadHealth || part.IsDetached()) continue;      // jammed where it is
                float next = Mathf.MoveTowards(shares[i], goal, step);
                if (Mathf.Abs(next - shares[i]) < .0005f) continue;
                shares[i] = next;
                nodes[i].localRotation = Quaternion.Euler(angles[i] * next, 0f, 0f);
                part.SetWingArea(areas[i] + extras[i] * Mathf.Min(slow, next / LowSpeedShare));
                Position(records[i]) = next;
            }
        }
    }

    // Native damage is the one source of state. Subscribe only on the YF-23
    // actuator. Intact surfaces need no per-frame polling, including on AI aircraft.
    public sealed class FlightControlHealth : MonoBehaviour
    {
        public UnitPart owner;
        public ControlSurface servo;
        public HighLiftDevice device;
        public Airbrake brake;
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
            if (brake) brake.enabled = false;           // stays at its angle, its drag ends
            enabled = true;
        }
        void FixedUpdate()
        {
            if (!owner || owner.IsDetached()) { enabled = false; return; }
            if (owner.hitPoints < 100f) return;
            if (servo) servo.SetLocked(false);
            if (device) device.enabled = true;
            if (brake) brake.enabled = true;
            enabled = false;
        }
        void OnDestroy()
        {
            if (owner) owner.onApplyDamage -= Damaged;
        }
    }
}
