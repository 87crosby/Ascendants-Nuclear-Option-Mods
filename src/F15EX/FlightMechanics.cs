using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace F15EX
{
    internal static partial class Flight
    {
        // Flap: a native HighLiftDevice turns F15EX_Pivot_flap_ with airspeed. Aileron: a second one turns a frame above F15EX_Pivot_aileron_ by the
        // small droop, the ControlSurface turns the node itself with roll. ControlSurface.flap stays false. No leading-edge devices on this aircraft.
        const float StabPitch = 28f, StabRoll = 14f, StabServo = 70f, AileronRoll = 28f, AileronServo = 70f, RudderYaw = 25f, RudderServo = 60f;
        const float FlapStrip = 14f, FlapArea = 1.2f, AileronDroop = 4f;        // degrees of lift strip for the full 30 degrees of metal, m^2 a side, degrees

        /// <summary>Donor actuators that would fight the F-15EX ones for the same area, transform or drag.</summary>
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

            // Automatic between DroopFull and DroopGone. metal = degrees of the node, lift = degrees of the lift frame that hangs below it.
            void HighLift(string key, Transform node, float metal, float lift, float extraArea)
            {
                var part = (AeroPart)parts[key + side];
                // The device writes local angles, so the strip needs a level frame of its own above it: straight below the hinge it snaps to the
                // hinge axes as soon as the droop moves, 20.5 degrees off the nose at the aileron.
                var level = Frame("F15EX_HighLiftSeat_" + key + side, part.LiftNormal.parent);
                level.rotation = root.rotation;
                var strip = Frame("F15EX_HighLift_" + key + side, level);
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
                object Row(Transform t, float degrees)
                {
                    var row = Activator.CreateInstance(type, true);
                    Put(row, "transform", t);
                    Put(row, "move", false);
                    Put(row, "rotate", true);
                    Put(row, "anglesRetracted", Vector3.zero);
                    Put(row, "anglesDeployed", Vector3.right * degrees);
                    return row;
                }
                rows.SetValue(Row(node, metal), 0);
                rows.SetValue(Row(strip, lift - metal), 1);         // takes back what the metal turns beyond the strip
                Put(device, "movingParts", rows);
                Watch(part);
            }

            void Watch(UnitPart part)
            {
                var health = part.GetComponent<FlightControlHealth>();
                if (!health) health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = part.GetComponent<ControlSurface>();
                health.device = part.GetComponent<HighLiftDevice>();
            }

            // Positive local X angle lowers the leading edge. Pull is pitch -1, right roll is roll +1, right pedal is yaw +1.
            // Source/QA/verify_controls.py turns the rig rows with these ranges and proves the moments.
            Control("elevator_" + side, "F15EX_Pivot_elevator_" + side, -StabPitch, sign * StabRoll, 0f, StabServo);
            Control("rudder_" + side, "F15EX_Pivot_rudder_" + side, 0f, 0f, -RudderYaw, RudderServo);
            Control("aileron_" + side, "F15EX_Pivot_aileron_" + side, 0f, sign * AileronRoll, 0f, AileronServo);
            var flap = Rigging.Node("F15EX_Pivot_flap_" + side);
            parts["flap_" + side].GetComponent<AeroPart>().LiftNormal.SetParent(flap, true);
            HighLift("flap_", flap, RigFrames.Row(flap.name).full, -FlapStrip, FlapArea);
            var aileron = Rigging.Node("F15EX_Pivot_aileron_" + side);
            var droop = Frame("F15EX_Droop_aileron_" + side, aileron.parent);
            aileron.SetParent(droop, true);
            HighLift("aileron_", droop, -AileronDroop, -AileronDroop, 0f);
        }
    }

    // Native damage is the one source of state. Subscribe only on the F-15EX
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
