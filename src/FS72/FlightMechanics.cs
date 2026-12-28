using System;
using System.Collections.Generic;
using UnityEngine;

namespace FS72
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
                var part = parts[prefix + side];
                var basis = Frame("FS72_Axis_" + part.name, part.transform);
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
                Put(device, "speedDeployed", 100f);
                Put(device, "speedRetracted", 142f);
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
                var part = (AeroPart)parts[group + side];
                var ctrl = part.GetComponent<ControlSurface>() ?? part.gameObject.AddComponent<ControlSurface>();
                var brakeHinge = parent;
                if (rudder)
                {
                    // Use the game's yaw channel for the lateral force model.
                    // The physical wing has no upright surfaces.
                    parent = Frame("FS72_Lateral_" + side, part.transform);
                    parent.SetPositionAndRotation(brakeHinge.position, root.rotation * Quaternion.AngleAxis(90f,Vector3.forward));
                }
                var output = Frame(rudder ? "FS72_Yaw_" + side : "FS72_Pivot_" + group + side, parent);
                Put(ctrl, "visibleMesh", output.gameObject);
                Put(ctrl, "attachedSurface", part);
                Put(ctrl, "flap", false);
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
                if (!rudder) return;

                // Upper brake panels move on their own spanwise hinges. Native
                // yaw only. Airbrake supplies symmetric drag independently of lift.
                var brake = part.gameObject.AddComponent<Airbrake>();
                var panel = Frame("FS72_Pivot_rudder_" + side, brakeHinge);
                var visual = Frame("FS72_BrakeCommand_" + side, brakeHinge);
                var motion = panel.gameObject.AddComponent<DragPanel>();
                motion.command = visual;
                motion.yaw = output;
                motion.hand = sign;
                Put(brake, "transforms", new[] { visual });
                Put(brake, "constraints", Array.CreateInstance(Field(brake, "constraints").FieldType.GetElementType(), 0));
                Put(brake, "part", part);
                Put(brake, "aircraft", part.parentUnit);
                Put(brake, "dragAmount", .72f);
                Put(brake, "maxAngle", 44f);
                Put(brake, "openSpeed", 1.25f);
            }

            var elevator = Hinge("elevator_", At(2.68f,18.52f,.04f), At(4.18f,17.52f,.04f));
            var flap = Hinge("flap_", At(4.18f,17.52f,.04f), At(6.42f,17.00f,.04f));
            var aileron = Hinge("aileron_", At(6.42f,17.00f,.04f), At(8.42f,16.55f,.04f));
            var split = Hinge("tail_", At(6.42f,15.94f,.04f), At(8.42f,15.94f,.04f));
            var droop = Frame("FS72_Droop_" + side, flap);
            Control("elevator_", elevator, -29f, 5f, 0f, 85f);
            Control("flap_", droop, -9f, 12f, 0f, 82f);
            Control("aileron_", aileron, -4f, 21f, 0f, 88f);
            Control("tail_", split, 0f, 0f, -14f, 72f, true);

            void Leading(string prefix, Vector3 start, Vector3 end, float boost)
            {
                var pivot = Frame("FS72_Pivot_" + prefix + side, Hinge(prefix, start, end));
                Schedule((AeroPart)parts[prefix + side], boost, pivot, 16f);
            }
            // Native area augmentation represents leading-edge lift, independent
            // of the visual lip rotation. A lost leading section loses its own boost.
            Leading("wing1_F", At(2.68f,9.77f,.04f), At(4.18f,12.03f,.04f), 1.35f);
            Leading("wing2_F", At(4.18f,12.03f,.04f), At(8.42f,15.49f,.04f), 1.1f);
            Schedule((AeroPart)parts["wing1_" + side], 3f, null, 0f);
            Schedule((AeroPart)parts["flap_" + side], 0f, droop, -6f);
            foreach (string key in new[] { "elevator_", "flap_", "aileron_", "tail_", "wing1_F", "wing2_F", "wing1_" })
            {
                var part = parts[key + side];
                var health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = part.GetComponent<ControlSurface>();
                health.device = part.GetComponent<HighLiftDevice>();
            }
        }

    }

    public sealed class DragPanel : MonoBehaviour
    {
        public Transform command, yaw;
        public int hand;
        void LateUpdate()
        {
            if (!command || !yaw) return;
            float brake = Mathf.Abs(Mathf.DeltaAngle(0, command.localEulerAngles.x));
            float bias = Mathf.Max(0,hand * Mathf.DeltaAngle(0, yaw.localEulerAngles.x));
            transform.localRotation = Quaternion.Euler(Mathf.Clamp(brake + 1.45f*bias,0f,58f),0,0);
        }
    }

    // Native damage is the one source of state. Subscribe only on the actual Gyrfalcon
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
