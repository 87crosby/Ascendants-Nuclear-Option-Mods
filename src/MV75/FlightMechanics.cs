using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MV75
{
    internal static partial class Flight
    {
        // Degrees at full stick or pedal. Flaperons: droop by airspeed (HighLiftDevice turns MV75_Droop_*), roll by stick (ControlSurface turns
        // the child MV75_Pivot_*). Ruddervators: pitch and yaw mixed by the native ControlSurface, sum of both.
        internal const float FlapRoll = 8f, AileronRoll = 14f, FlaperonServo = 60f;
        internal const float RudderPitch = 25f, RudderYaw = 7.2f, RudderServo = 60f;
        internal const float DroopStrip = 22f, DroopArea = .55f;     // lift strip at full droop: degrees, extra m^2 on each of the four surfaces

        /// <summary>Donor actuators that would fight the MV-75 ones for the same area, transform or drag.</summary>
        static void RemoveDonorActuators(Aircraft a)
        {
            foreach (var c in a.GetComponentsInChildren<HighLiftDevice>(true)) UnityEngine.Object.DestroyImmediate(c);
            foreach (var c in a.GetComponentsInChildren<Airbrake>(true)) UnityEngine.Object.DestroyImmediate(c);
            foreach (var c in a.GetComponentsInChildren<ControlSurface>(true)) UnityEngine.Object.DestroyImmediate(c);
        }

        /// <summary>Every moving surface sits on its rig node, and its lift frame turns with it.</summary>
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            void Control(string part, float pitch, float roll, float yaw, float speed)
            {
                var owner = (AeroPart)parts[part + side];
                var ctrl = owner.gameObject.AddComponent<ControlSurface>();
                var output = Rigging.Node("MV75_Pivot_" + part + side);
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

            // extraArea (m^2) and liftDegrees belong to the aerodynamic strip, the rig row to the metal. The metal drops much further
            // than the strip: in hover it only clears the way for the downwash, which the game does not model.
            void Droop(string key, float extraArea, float liftDegrees)
            {
                var part = (AeroPart)parts[key + side];
                string name = "MV75_Droop_" + key + side;
                var node = Rigging.Node(name);
                var strip = Frame("MV75_HighLift_" + key + side, part.LiftNormal.parent);
                strip.rotation = root.rotation;
                part.LiftNormal.SetParent(strip, true);
                var device = part.gameObject.AddComponent<HighLiftDevice>();
                Put(device, "aeroPart", part);
                Put(device, "swingWingController", null);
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

            void Watch(UnitPart part)
            {
                var health = part.GetComponent<FlightControlHealth>();
                if (!health) health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = part.GetComponent<ControlSurface>();
                health.device = part.GetComponent<HighLiftDevice>();
            }

            // Positive local X angle lowers the leading edge = less lift. Pull is pitch -1, right roll is roll +1, right pedal is yaw +1.
            // The normals of both fins point up and inwards. rotor_model.py proves the moments (check "signs").
            Control("rudder_", -RudderPitch, 0f, -sign * RudderYaw, RudderServo);
            Control("flap_", 0f, sign * FlapRoll, 0f, FlaperonServo);
            Control("aileron_", 0f, sign * AileronRoll, 0f, FlaperonServo);
            // The lift frame hangs below both nodes, so the strip takes back what the metal turns beyond DroopStrip.
            foreach (var key in new[] { "flap_", "aileron_" })
                Droop(key, DroopArea, DroopStrip - Mathf.Abs(RigFrames.Row("MV75_Droop_" + key + side).full));
        }
    }

    // Native damage is the one source of state. Subscribe only on the MV-75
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
