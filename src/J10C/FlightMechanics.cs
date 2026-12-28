using System;
using System.Collections.Generic;
using UnityEngine;

namespace J10C
{
    internal static partial class Flight
    {
        static void Surfaces(Transform root, Dictionary<string,UnitPart> parts)
        {
            Transform Axis(string key, Vector3 start, Vector3 end)
            {
                var pivot = Frame("J10C_Axis_" + key, parts[key].transform);
                pivot.position = root.TransformPoint(start);
                pivot.rotation = root.rotation * Quaternion.FromToRotation(Vector3.right, (end - start).normalized);
                return pivot;
            }

            // Only the empty actuator rotates. The visible skin and its lift
            // transform both follow it. The damage hull stays on the rigid body.
            void Control(string key, Transform axis, float pitch, float roll, float yaw, float rate)
            {
                var part = (AeroPart)parts[key];
                var surface = part.GetComponent<ControlSurface>() ?? part.gameObject.AddComponent<ControlSurface>();
                var output = Frame("J10C_Pivot_" + key, axis);
                Put(surface, "visibleMesh", output.gameObject);
                Put(surface, "attachedSurface", part);
                Put(surface, "flap", false);
                Put(surface, "pitchRange", pitch);
                Put(surface, "rollRange", roll);
                Put(surface, "yawRange", yaw);
                Put(surface, "servoSpeed", rate);
                part.LiftNormal.SetParent(output, true);
                var health = part.gameObject.AddComponent<FlightControlHealth>();
                health.owner = part;
                health.servo = surface;
                health.device = part.GetComponent<HighLiftDevice>();
            }

            foreach (int sign in new[] { -1, 1 })
            {
                string side = sign < 0 ? "L" : "R";
                Transform Lateral(string key, float x, float station, float h)
                {
                    var start = Point(sign * x, station, h);
                    return Axis(key, start, start + Vector3.right);
                }
                string fore = "canard_" + side;
                string inner = "flap_" + side;
                string outer = "aileron_" + side;
                Control(fore, Lateral(fore, .75f, 5.95f, .21f), 26f, sign * 3f, 0f, 83f);
                Control(outer, Lateral(outer, 2.61f, 12.71f, -.515f), -22f, sign * 21f, 0f, 86f);
                // Reuse the stock speed scheduler on the inboard elevon. Droop
                // has its own parent, so it cannot overwrite the servo command.
                var axis = Lateral(inner, .93f, 12.71f, -.515f);
                var droop = Frame("J10C_Droop_" + side, axis);
                var device = parts[inner].GetComponent<HighLiftDevice>();
                Put(device, "speedDeployed", 87f);
                Put(device, "speedRetracted", 142f);
                Put(device, "deployedArea", .35f);
                var type = Field(device, "movingParts").FieldType.GetElementType();
                var commands = Array.CreateInstance(type, 1);
                var row = Activator.CreateInstance(type, true);
                Put(row, "transform", droop);
                Put(row, "rotate", true);
                Put(row, "anglesRetracted", Vector3.zero);
                Put(row, "anglesDeployed", Vector3.right * -6f);
                commands.SetValue(row, 0);
                Put(device, "movingParts", commands);
                Control(inner, droop, -24f, sign * 9f, 0f, 77f);
            }
            Control("rudder", Axis("rudder", Point(0,14.94f,1.12f), Point(0,16.33f,3.12f)), 0f, 0f, -25f, 72f);
            // Fit the native brake pair to the leading chord of the curved lids.
            var brake = root.GetComponent<Airbrake>();
            var panels = new Transform[2];
            for (int i = 0; i < panels.Length; ++i)
            {
                int sign = i * 2 - 1;
                var t = panels[i] = Frame("J10C_Brake_" + (sign < 0 ? "L" : "R"), root);
                t.localPosition = Point(.31747f * sign, 12.16f, .62797f);
                t.localRotation = Quaternion.AngleAxis(-25.88f * sign, Vector3.forward);
            }
            Put(brake, "transforms", panels);
            Put(brake, "maxAngle", 54f);
            Put(brake, "openSpeed", 1.12f);
            Put(brake, "dragAmount", .93f);
        }

        static void Gear(Transform root, LandingGear gear, Dictionary<string,UnitPart> parts)
        {
            var carrier = Read<AeroPart>(gear, "attachedPart");
            bool nose = carrier.name == "cockpit";
            int sign = nose ? 0 : carrier.name == "wing1a_L" ? -1 : 1;
            var hinge = Read<Transform>(gear, "gearHinge");
            var unsprung = Read<GameObject>(gear, "unsprung").transform;
            var bump = Read<GameObject>(gear, "bumpStop").transform;
            var cast = Read<Transform>(gear, "castPoint");
            var axle = Read<Transform>(gear, "axle");
            var wheels = Read<Transform[]>(gear, "wheels");
            var centre = root.TransformPoint(nose ? Point(0,5.75f,-1.69f) : Point(sign*1.37f,10.68f,-1.565f));
            // The lower fork swivels on a vertical spindle. Keep the contact
            // point at the tire centre, independent of this lateral offset.
            var shaft = nose ? centre : root.TransformPoint(Point(sign*1.105f,10.70f,-1.565f));
            var mount = root.TransformPoint(nose ? Point(0,5.50f,-.805f) : Point(sign*.95f,10.35f,-.46f));
            float radius = nose ? .27f : .395f;
            float travel = nose ? .46f : .565f;
            // Static sag for the native contact cast at 75% internal fuel.
            float preload = nose ? .099f : .135f;

            if (!nose)
            {
                // The donor mirrors the right gear mount with negative scale.
                // Set a right-handed hinge frame on each side. Both use positive
                // local X rotation to avoid the native wraparound break check.
                hinge.parent.localScale = Vector3.one;
                hinge.parent.SetPositionAndRotation(mount, root.rotation * Quaternion.AngleAxis(180f - sign*20f, Vector3.up));
            }
            hinge.localRotation = Quaternion.identity;
            hinge.position = mount;
            gear.transform.SetPositionAndRotation(mount, root.rotation);
            bump.SetPositionAndRotation(shaft + root.up * (travel - radius - preload), root.rotation);
            // Fighter1 uses its bump stop itself as the front raycast origin.
            // It also uses the front unsprung transform directly for steering.
            if (cast) cast.SetPositionAndRotation(centre + root.up * (travel - radius - preload), root.rotation);
            unsprung.SetPositionAndRotation(shaft, root.rotation);
            axle.SetPositionAndRotation(centre, root.rotation);
            foreach (var wheel in wheels) wheel.SetPositionAndRotation(centre, root.rotation);
            Put(gear, "wheelRadius", radius);
            Put(gear, "suspensionTravel", travel);
            Put(gear, "maxCompression", travel - .04f);
            Put(gear, "springRate", nose ? 200000f : 341000f);
            Put(gear, "dampingRate", nose ? 20100f : 47600f);
            Put(gear, "contactArea", nose ? .041f : .056f);
            Put(gear, "frictionCoef", nose ? .60f : .65f);
            Put(gear, "response", nose ? .73f : .86f);
            Put(gear, "rollingResistance", .025f);
            Put(gear, "steeringLock", nose ? 34f : 0f);
            Put(gear, "steeringSpeed", nose ? 52f : 0f);
            Put(gear, "extendedDrag", carrier.dragArea + (nose ? .29f : .44f));
            Put(gear, "mass", nose ? 105f : 172f);
            Put(gear, "foldDegrees", 90f);
            Put(gear, "foldSpeed", 30f);
            Put(gear, "hingeFoldMotion", Vector3.zero);
            Put(gear, "strutRotationTransform", unsprung);
            Put(gear, "strutRotation", -97.5f * sign);
            Put(gear, "movingParts", Array.Empty<GearPart>());
            var box = Read<Collider>(gear, "gearCollider") as BoxCollider;
            if (box)
            {
                box.center = nose ? new Vector3(0,-.58f,-.20f) : new Vector3(.23f*sign,-.75f,-.21f);
                box.size = nose ? new Vector3(.38f,1.20f,.59f) : new Vector3(.64f,1.57f,.88f);
            }

            var doors = new List<LandingGear.GearDoor>();
            void Door(int d, string prefix, float x, float h, float angle)
            {
                var side = d < 0 ? "L" : "R";
                var owner = nose ? carrier : parts["weaponbay_" + side];
                var axis = Frame("J10C_" + prefix + side, owner.transform);
                axis.SetPositionAndRotation(root.TransformPoint(Point(d*x,nose ? 5.50f : 9.60f,h)), root.rotation);
                doors.Add(new LandingGear.GearDoor
                {
                    transform = axis,
                    closedAngle = Vector3.zero,
                    openAngle = new Vector3(0,0,angle*d)
                });
            }
            // The artist supplies the closed shapes. The aircraft's onSetGear
            // callback will open each leaf on an extended-gear spawn.
            if (nose)
            {
                Door(-1, "Door_F_", .265f, -.996f, 98f);
                Door(1, "Door_F_", .265f, -.996f, 98f);
            }
            else
            {
                Door(sign, "Door_", 1.375f, -.646f, 98f);
                Door(sign, "Inner_", .16f, -1.015f, -94f);
            }
            Put(gear, "gearDoors", doors);
        }
    }

    // Damage and repair are reported by the native game. No active polling on
    // an intact control. A disconnected surface no longer receives commands.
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
