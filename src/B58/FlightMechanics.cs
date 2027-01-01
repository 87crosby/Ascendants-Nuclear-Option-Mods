using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace B58
{
    internal static partial class Flight
    {
        // No tail and no flaps: four elevons take pitch and roll on the same hinges, one rudder takes yaw. Degrees and degrees a second. The rig draws the
        // elevons 23 degrees up; more than 10 degrees down come only with the stick fully forward. The inner pair rolls less, it stands close to the axis.
        const float ElevonPitch = 14f, ElevonRoll = 9f, ElevonRollInner = 8f, ElevonServo = 45f, RudderYaw = 28f, RudderServo = 50f;

        /// <summary>Donor actuators that would fight the B-58 ones for the same area, transform or drag.</summary>
        static void RemoveDonorActuators(Aircraft a, Dictionary<string,UnitPart> parts)
        {
            foreach (var c in a.GetComponentsInChildren<HighLiftDevice>(true)) UnityEngine.Object.DestroyImmediate(c);
            foreach (var c in a.GetComponentsInChildren<Airbrake>(true)) UnityEngine.Object.DestroyImmediate(c);
            foreach (var c in a.GetComponentsInChildren<ControlSurface>(true)) UnityEngine.Object.DestroyImmediate(c);
        }

        /// <summary>Every moving surface sits on its rig node, and its lift frame turns with it.</summary>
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

            void Watch(UnitPart part)
            {
                var health = part.GetComponent<FlightControlHealth>();
                if (!health) health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = part.GetComponent<ControlSurface>();
            }

            // Positive local X angle lowers the leading edge. Pull is pitch -1, right roll is roll +1, right pedal is yaw +1.
            // Source/QA/verify_controls.py turns the rig rows with these ranges and proves the moments.
            Control("elevonI_" + side, "B58_Pivot_elevonI_" + side, -ElevonPitch, sign * ElevonRollInner, 0f, ElevonServo);
            Control("elevonO_" + side, "B58_Pivot_elevonO_" + side, -ElevonPitch, sign * ElevonRoll, 0f, ElevonServo);
            if (sign > 0) Control("rudder", "B58_Pivot_rudder", 0f, 0f, -RudderYaw, RudderServo);
        }
    }

    // Native damage is the one source of state. Subscribe only on the B-58
    // actuator. Intact surfaces need no per-frame polling, including on AI aircraft.
    public sealed class FlightControlHealth : MonoBehaviour
    {
        public UnitPart owner;
        public ControlSurface servo;
        void Awake()
        {
            enabled = false;
            owner.onApplyDamage += Damaged;
        }
        void Damaged(UnitPart.OnApplyDamage hit)
        {
            if (hit.hitPoints > 25f || enabled) return;
            if (servo) servo.SetLocked(true);
            enabled = true;
        }
        void FixedUpdate()
        {
            if (!owner || owner.IsDetached()) { enabled = false; return; }
            if (owner.hitPoints < 100f) return;
            if (servo) servo.SetLocked(false);
            enabled = false;
        }
        void OnDestroy()
        {
            if (owner) owner.onApplyDamage -= Damaged;
        }
    }
}
