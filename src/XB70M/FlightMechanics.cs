using System;
using System.Collections.Generic;
using UnityEngine;

namespace XB70M
{
    internal static partial class Flight
    {
        const float SplitAngle = 40f, SplitDrag = .034f;
        static float ExtraLift(string key) =>
            key == "XB70M" ? 20f : key == "elevator_" ? 6f :
            key == "wingRoot_" ? 12f : key == "wing1_" ? 7f : key == "wing2_" ? 4f : 0f;

        // Native animation modifies local X. Align an empty parent with the hinge line
        // and give the actuator an identity rest angle. This also lets high-lift droop
        // and pilot inputs coexist without writing to the same transform.
        static void Surfaces(Transform root, int sign, string side, Dictionary<string,UnitPart> parts)
        {
            Vector3 At(float x, float station, float h) => root.TransformPoint(Point(x * sign, station, h));
            Transform Hinge(string prefix, Vector3 near, Vector3 far, bool rudder = false)
            {
                var part = parts[prefix + side];
                var basis = Frame("XB70M_Axis_" + part.name, part.transform);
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
                Put(device, "speedRetracted", 145f);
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
                bool outer = group == "aileron_";
                string pivot = rudder ? "XB70M_Rudder_" + side : "XB70M_Pivot_" + group + side;
                var output = Frame(pivot, parent);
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
                Put(ctrl, "splitUpper", outer ? Frame("XB70M_Brake_" + side, output) : null);
                Put(ctrl, "splitLower", outer ? Frame("XB70M_BrakeOpposite_" + side, output) : null);
                part.LiftNormal.SetParent(output, true);
            }

            var canard = Hinge("elevator_", At(1,13.55f,1.67f), At(4.38f,14.12f,1.67f));
            var inner = Hinge("flap_", At(4.8f,53.52f,0), At(7.4f,53.52f,0));
            var outer = Hinge("aileron_", At(7.4f,53.52f,0), At(9.55f,53.52f,0));
            var fin = Hinge("tail_", At(4.44f,53.44f,0), At(4.44f,55.5f,4.1f), true);
            var trim = Frame("XB70M_ForeplaneTrim_" + side, canard);
            var droop = Frame("XB70M_Droop_" + side, inner);
            // Trailing-edge-down deflection raises the nose on the
            // foreplane. The rear elevons supply the opposing lift change.
            Control("elevator_", trim, 12f, 0f, 0f, 46f);
            Control("flap_", droop, -21f, 9f, 0f, 50f);
            Control("aileron_", outer, -12f, 20f, 0f, 60f);
            Control("tail_", fin, 0f, 0f, -14f, 40f, true);
            foreach (var group in new[] { "wingRoot_", "wing1_", "wing2_" })
                Schedule((AeroPart)parts[group + side], ExtraLift(group), null, 0f);
            // Low-speed vortex lift is represented as a scheduled increase
            // in effective area near the foreplane, strakes and centre wing.
            if (sign == 1) Schedule((AeroPart)parts["XB70M"], ExtraLift("XB70M"), null, 0f);
            Schedule((AeroPart)parts["elevator_" + side], ExtraLift("elevator_"), trim, -1f);
            Schedule((AeroPart)parts["flap_" + side], 0f, droop, 4f);

            var tip = (AeroPart)parts["wingtip_" + side];
            var hinge = Frame("XB70M_Pivot_wingtip_" + side, tip.transform);
            hinge.SetPositionAndRotation(At(9.55f,40f,0f), root.rotation);
            tip.LiftNormal.SetParent(hinge, true);
            var fold = tip.gameObject.AddComponent<WingFold>();
            fold.hinge = hinge;
            fold.owner = tip;
            fold.aircraft = root.GetComponent<Aircraft>();
            fold.sign = sign;

            var bay = Frame("XB70M_Bay_" + side, parts["XB70M"].transform);
            bay.SetPositionAndRotation(At(1.06f,32.4f,-2.55f), root.rotation);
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
            foreach (string key in new[] { "elevator_", "flap_", "aileron_", "tail_", "wingRoot_", "wing1_", "wing2_" })
                Watch(parts[key + side]);
        }
    }

    // The display, collision surface, light, ribbon and native lift frame
    // all follow the same actuator. A damaged hinge stops where it failed.
    public sealed class WingFold : MonoBehaviour
    {
        public Transform hinge;
        public Aircraft aircraft;
        public AeroPart owner;
        public int sign;
        public float angle;
        public MeshCollider[] colliders;
        public Mesh[] poses;
        int pose;
        const float Step = 2.5f;
        const int Count = 27;

        // The game queries IDamageable on the specific collider object.
        // Keep that object on the native UnitPart, rotating the small convex
        // hull about the same hinge in 2.5 degree steps during transit.
        // Hull meshes are built once per aircraft definition, shared by clones.
        internal static void BindHulls(Aircraft aircraft)
        {
            foreach (var fold in aircraft.GetComponentsInChildren<WingFold>(true))
            {
                var selected = new List<MeshCollider>();
                foreach (var c in fold.GetComponents<MeshCollider>())
                    if (c.enabled && !c.isTrigger && c.sharedMesh) selected.Add(c);
                if (selected.Count == 0) throw new InvalidOperationException("Missing wingtip collision hull");
                fold.colliders = selected.ToArray();
                fold.poses = new Mesh[Count * selected.Count];
                var pivot = fold.hinge.localPosition;
                var axis = fold.hinge.localRotation * Vector3.forward;
                for (int i = 0; i < selected.Count; i++)
                {
                    var source = selected[i].sharedMesh;
                    var original = source.vertices;
                    var rotated = new Vector3[original.Length];
                    var indices = source.triangles;
                    fold.poses[i] = source;
                    for (int j = 1; j < Count; j++)
                    {
                        var q = Quaternion.AngleAxis(-fold.sign * Step * j, axis);
                        for (int k = 0; k < original.Length; k++)
                            rotated[k] = pivot + q * (original[k] - pivot);
                        var mesh = new Mesh { name = source.name + "_fold_" + j, vertices = rotated, triangles = indices };
                        mesh.RecalculateBounds();
                        fold.poses[j * selected.Count + i] = mesh;
                    }
                }
            }
        }

        void FixedUpdate()
        {
            if (!owner || owner.IsDetached() || !aircraft || !hinge) { enabled = false; return; }
            if (owner.hitPoints <= 25f) return;
            float mach = aircraft.speed / LevelInfo.GetSpeedOfSound(aircraft.transform.position.y - Datum.LocalSeaY);
            float target = 25f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.55f, .75f, mach))
                         + 40f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.15f, 1.45f, mach));
            if (aircraft.radarAlt < 5f) target = Mathf.Min(target, 25f);
            float next = Mathf.MoveTowards(angle, target, 7.5f * Time.fixedDeltaTime);
            if (next == angle) return;
            angle = next;
            hinge.localRotation = Quaternion.AngleAxis(-sign * angle, Vector3.forward);
            // Reduce vertical projected incidence with the projected span.
            owner.LiftNormal.localRotation = Quaternion.AngleAxis(-Flight.WingIncidence *
                Mathf.Cos(angle * Mathf.Deg2Rad), Vector3.right);
            int state = Mathf.RoundToInt(angle / Step);
            if (state == pose) return;
            pose = state;
            for (int i = 0; i < colliders.Length; i++)
                if (colliders[i]) colliders[i].sharedMesh = poses[state * colliders.Length + i];
        }
    }

    // Native damage is the one source of state. Subscribe only on the XB-70M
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
