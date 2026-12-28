using System;
using System.Collections.Generic;
using UnityEngine;

namespace B47M
{
    internal static partial class Flight
    {
        // Native animation modifies local X. Align an empty parent with the hinge line
        // and give the actuator an identity rest angle. This also lets high-lift droop
        // and pilot inputs coexist without writing to the same transform.
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            Vector3 At(float x, float station, float h) => root.TransformPoint(Point(x * sign, station, h));
            Transform Hinge(string prefix, Vector3 near, Vector3 far, bool rudder = false)
            {
                var part = parts[rudder ? "tail" : prefix + side];
                var basis = Frame("B47M_Axis_" + part.name, part.transform);
                basis.position = near;
                var direction = (far - near).normalized;
                if (!rudder && sign < 0) direction = -direction;
                basis.rotation = Quaternion.FromToRotation(root.right, direction) * root.rotation;
                return basis;
            }

            void Schedule(AeroPart part, float extraArea, Transform moving, float degrees)
            {
                var device = part.GetComponent<HighLiftDevice>() ?? part.gameObject.AddComponent<HighLiftDevice>();
                Put(device, "aeroPart", part);
                Put(device, "speedDeployed", 136f);
                Put(device, "speedRetracted", 170f);
                Put(device, "deployedArea", extraArea);
                Put(device, "alphaFactor", 0f);
                var type = Field(device, "movingParts").FieldType.GetElementType();
                var commands = Array.CreateInstance(type, moving ? 1 : 0);
                if (moving)
                {
                    var row = Activator.CreateInstance(type, true);
                    Put(row, "transform", moving);
                    Put(row, "rotate", true);
                    Put(row, "anglesRetracted", Vector3.zero);
                    Put(row, "anglesDeployed", Vector3.right * degrees);
                    commands.SetValue(row, 0);
                }
                Put(device, "movingParts", commands);
            }

            void Control(string group, Transform parent, float pitch, float roll, float yaw, float speed, bool rudder = false)
            {
                var part = (AeroPart)parts[rudder ? "tail" : group + side];
                var ctrl = part.GetComponent<ControlSurface>() ?? part.gameObject.AddComponent<ControlSurface>();
                var output = Frame(rudder ? "B47M_Pivot_rudder" : "B47M_Pivot_" + group + side, parent);
                Put(ctrl, "visibleMesh", output.gameObject);
                Put(ctrl, "attachedSurface", part);
                Put(ctrl, "flap", false);
                Put(ctrl, "brakeRange", 0f);
                Put(ctrl, "pitchRange", pitch);
                Put(ctrl, "rollRange", sign * roll);
                Put(ctrl, "yawRange", yaw);
                Put(ctrl, "servoSpeed", speed);
                Put(ctrl, "maxSplit", 0f);
                Put(ctrl, "splitUpper", null);
                Put(ctrl, "splitLower", null);
                Put(ctrl, "splitDrag", 0f);
                Put(ctrl, "yawSplitFactor", 0f);
                part.LiftNormal.SetParent(output, true);
            }

            var elevator = Hinge("elevator_", At(.36f,28.19204f,1.9672f), At(5.12f,30.30548f,2.0624f));
            var flap = Hinge("flap_", At(5.35f,15.746357f,.76345f), At(10.35f,18.621457f,.59845f));
            var aileron = Hinge("aileron_", At(10.35f,18.621457f,.59845f), At(16,21.87032f,.412f));
            var droop = Frame("B47M_Droop_" + side, flap);
            Control("elevator_", elevator, -28f, 0f, 0f, 50f);
            Control("flap_", droop, 0f, 0f, 0f, 36f);
            Control("aileron_", aileron, 0f, 18f, 0f, 42f);
            // The bicycle gear cannot rotate until the forward pair unloads.
            // Fowler deployment increases the area and camber of the inboard
            // panels. Rotate the local lift basis, not the physical wing skin.
            void Inboard(string key, float extraArea, float camber)
            {
                var panel = (AeroPart)parts[key + side];
                var basis = Frame("B47M_Camber_" + key + side, panel.transform);
                basis.SetPositionAndRotation(panel.LiftNormal.position, root.rotation);
                panel.LiftNormal.SetParent(basis, true);
                Schedule(panel, extraArea, basis, -camber);
            }
            Inboard("wingRoot_", 6.5f, 3.4f);
            Inboard("wing1_", 7.5f, 8.4f);
            Schedule((AeroPart)parts["flap_" + side], 1.5f, droop, -18f);

            void Watch(UnitPart part)
            {
                var health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = part.GetComponent<ControlSurface>();
                health.device = part.GetComponent<HighLiftDevice>();
            }
            if (sign == 1)
            {
                // One fin, one rudder. Its moving part is the sole yaw effector.
                var rudder = Hinge("tail", At(0,29.62f,1.27f), At(0,31.78f,5.36f), true);
                Control("tail", rudder, 0f, 0f, -13f, 34f, true);
                Watch(parts["tail"]);
            }
            foreach (string key in new[] { "elevator_", "flap_", "aileron_", "wingRoot_", "wing1_" })
                Watch(parts[key + side]);
        }

    }

    // Native damage is the one source of state. Subscribe only on the B-47M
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


