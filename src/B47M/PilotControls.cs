using UnityEngine;

namespace B47M
{
    // Kinematic visual parts only. The hinges belong to the cockpit, and never
    // write control state or move colliders. Both levers follow a common axis.
    public sealed class PilotControls : MonoBehaviour
    {
        public Transform column, stick, left, right, leftPedal, rightPedal;
        public UnitPart cockpit;
        Quaternion neutral;
        Vector3 idleLeft, idleRight, slide, restLeft, restRight;
        float pitch, roll, power, targetPitch, targetRoll, targetPower, yaw, targetYaw;
        bool observed, started, retract;
        Vector3 deployed;
        float stow;
        const float Forward=.16f;
        internal void Retract() { retract=true; }

        internal static void Install(Aircraft a, UnitPart owner)
        {
            var rig = a.gameObject.AddComponent<PilotControls>();
            rig.cockpit = owner;
            Transform Pivot(string name, float x, float station, float height)
            {
                var node = new GameObject(name).transform;
                node.SetParent(owner.transform, false);
                node.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(x, height, 16f-station)), a.transform.rotation);
                return node;
            }
            rig.column = Pivot("B47Column", 0f, 4.016f, .158f);
            rig.stick = Pivot("B47Stick", 0f, 4.016f, .555f);
            rig.stick.SetParent(rig.column,true);
            rig.left  = Pivot("B47PowerL", -.452f, 4.162f, .697f);
            rig.right = Pivot("B47PowerR", -.364f, 4.162f, .697f);
            rig.leftPedal = Pivot("B47PedalL", -.157f, 3.562f, .556f);
            rig.rightPedal = Pivot("B47PedalR", .157f, 3.562f, .556f);
        }

        void Awake()
        {
            neutral = stick.localRotation;
            deployed=column.localPosition;
            var forward = column.localRotation * neutral * Vector3.forward;
            idleLeft  = left.localPosition  - .072f * forward;
            idleRight = right.localPosition - .072f * forward;
            slide = .160f * forward;
            restLeft = leftPedal.localPosition;
            restRight = rightPedal.localPosition;
        }

        internal void Observe(ControlInputs commands)
        {
            targetPitch = Mathf.Clamp(commands.pitch, -1f, 1f);
            targetRoll = Mathf.Clamp(commands.roll, -1f, 1f);
            targetPower = Mathf.Clamp01(commands.throttle);
            targetYaw = Mathf.Clamp(commands.yaw, -1f, 1f);
            observed = true;
        }

        void LateUpdate()
        {
            // The cockpit shell remains in place. Slide the grip, boot and
            // pedestal together into the footwell before the native seat moves.
            if (retract && column && stick)
            {
                stow=Mathf.Min(1f,stow+Time.deltaTime/.16f);
                float t0=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.25f,1f,stow));
                column.localPosition=deployed+column.localRotation*Vector3.forward*(Forward*t0);
                stick.localRotation=Quaternion.Slerp(stick.localRotation,neutral,Mathf.Clamp01(4f*stow));
                return;
            }
            if (!observed || !cockpit || cockpit.IsDetached() || !stick || !left || !right) return;
            float dt = Time.deltaTime;
            // A short physical throw, with separate rates for column and quadrant.
            float p = Mathf.MoveTowards(pitch, targetPitch, 8f * dt);
            float r = Mathf.MoveTowards(roll, targetRoll, 8f * dt);
            float t = started ? Mathf.MoveTowards(power, targetPower, 3.5f*dt) : targetPower;
            if (!started || p != pitch || r != roll)
                stick.localRotation = neutral * Quaternion.Euler(10f*p, 0, -9f*r);
            if (!started || t != power)
            {
                left.localPosition = idleLeft + slide*t;
                right.localPosition = idleRight + slide*t;
            }
            float y = Mathf.MoveTowards(yaw, targetYaw, 7f * dt);
            if (!started || y != yaw)
            {
                Vector3 travel = (column.localRotation * neutral * Vector3.forward) * (.035f * y);
                leftPedal.localPosition = restLeft - travel;
                rightPedal.localPosition = restRight + travel;
            }
            yaw = y;
            pitch = p;
            roll = r;
            power = t;
            started = true;
        }
    }
}
