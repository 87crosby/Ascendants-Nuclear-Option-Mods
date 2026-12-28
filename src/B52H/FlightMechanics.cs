using System;
using System.Collections.Generic;
using UnityEngine;

namespace B52H
{
    internal static partial class Flight
    {
        const float SplitAngle = 45f, SplitDrag = .026f;
        static float ExtraLift(string key) =>
            key == "wingRoot_" ? 17f : key == "wing1_" ? 12f : key == "wing2_" ? 6f : 0f;

        // Native animation modifies local X. Align an empty parent with the hinge line
        // and give the actuator an identity rest angle. This also lets high-lift droop
        // and pilot inputs coexist without writing to the same transform.
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            Vector3 At(float x, float station, float h) => root.TransformPoint(Point(x * sign, station, h));
            Transform Hinge(string prefix, Vector3 near, Vector3 far, bool rudder = false)
            {
                var part = parts[rudder ? "tail" : prefix + side];
                var basis = Frame("B52H_Axis_" + part.name, part.transform);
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
                Put(device, "speedDeployed", 96f);
                Put(device, "speedRetracted", 131f);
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
                bool outer = group == "aileron_";
                string pivot = rudder ? "B52H_Pivot_rudder" : "B52H_Pivot_" + group + side;
                var output = Frame(outer ? "B52H_Roll_" + side : pivot, parent);
                Put(ctrl, "visibleMesh", output.gameObject);
                Put(ctrl, "attachedSurface", part);
                Put(ctrl, "flap", false);
                Put(ctrl, "pitchRange", pitch);
                Put(ctrl, "rollRange", sign * roll);
                Put(ctrl, "yawRange", yaw);
                Put(ctrl, "servoSpeed", speed);
                Put(ctrl, "maxSplit", outer ? SplitAngle : 0f);
                Put(ctrl, "splitDrag", outer ? SplitDrag : 0f);
                Put(ctrl, "yawSplitFactor", 0f);
                Put(ctrl, "splitUpper", outer ? Frame("B52H_Brake_" + side, output) : null);
                Put(ctrl, "splitLower", outer ? Frame("B52H_BrakeOpposite_" + side, output) : null);
                part.LiftNormal.SetParent(output, true);
            }

            var elevator = Hinge("elevator_", At(.4f,43.75f,.48f), At(7.8f,44.31f,.49f));
            var flap = Hinge("flap_", At(7.2f,21.7075f,.9112f), At(13.8f,25.45f,.5548f));
            var aileron = Hinge("aileron_", At(13.8f,25.45f,.5548f), At(24.8f,31.6874f,-.0392f));
            var droop = Frame("B52H_Droop_" + side, flap);
            // Native differential lift is applied to the outer trailing-edge
            // aerodynamic strip. Visible outer flaps remain symmetric. The upper
            // spoiler bank responds to the same servo and idle split command.
            var outer = Frame("B52H_Pivot_aileron_" + side, aileron);
            Control("elevator_", elevator, -29f, 0f, 0f, 44f);
            Control("flap_", droop, 0f, 0f, 0f, 36f);
            Control("aileron_", outer, 0f, 16f, 0f, 47f);
            var spoiler = Hinge("wing2_", At(14.4f,24.498632f,.7876756f), At(22.3f,29.309969f,.2492827f));
            var actuator = spoiler.gameObject.AddComponent<Spoiler>();
            actuator.panel = Frame("B52H_Spoiler_" + side, spoiler);
            actuator.roll = outer.Find("B52H_Roll_" + side);
            actuator.brake = actuator.roll.Find("B52H_Brake_" + side);
            actuator.part = parts["wing2_" + side];
            foreach (var group in new[] { "wingRoot_", "wing1_", "wing2_" })
                Schedule((AeroPart)parts[group + side], ExtraLift(group), null, 0f);
            Schedule((AeroPart)parts["flap_" + side], 0f, droop, -16f);
            Schedule((AeroPart)parts["aileron_" + side], 0f, outer, -11f);

            var bay = Frame("B52H_Bay_" + side, parts["B52H"].transform);
            bay.SetPositionAndRotation(At(1f,21.025f,-1.86f), root.rotation);
            var door = bay.gameObject.AddComponent<BayDoor>();
            Put(door, "hingeAngle", sign * 100f);
            Put(door, "openSpeed", 2.35f);
            Put(door, "closeSpeed", 1.6f);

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
                var rudder = Hinge("tail", At(0,43.08f,1.84f), At(0,44.53f,8.44f), true);
                Control("tail", rudder, 0f, 0f, -15f, 32f, true);
                Watch(parts["tail"]);
            }
            foreach (string key in new[] { "elevator_", "flap_", "aileron_", "wingRoot_", "wing1_", "wing2_" })
                Watch(parts[key + side]);
        }

    }

    public sealed class Spoiler : MonoBehaviour
    {
        public UnitPart part;
        public Transform roll, brake, panel;
        void LateUpdate()
        {
            if (!roll || !brake || !part || part.IsDetached() || part.hitPoints <= 25f) return;
            float differential = Mathf.DeltaAngle(0f, roll.localEulerAngles.x) * 2.8f;
            float common = Mathf.DeltaAngle(0f, brake.localEulerAngles.x);
            panel.localRotation = Quaternion.AngleAxis(Mathf.Clamp(common + differential, 0f, 47f), Vector3.right);
        }
    }

    // Native damage is the one source of state. Subscribe only on the B-52H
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





