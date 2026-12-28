using UnityEngine;

namespace XB70M
{
    // Kinematic visual parts only. The hinges belong to the cockpit, and never
    // write control state or move colliders. Both levers follow a common axis.
    public sealed class PilotControls : MonoBehaviour
    {
        public Transform stick, left, right;
        public UnitPart cockpit;
        Quaternion neutral;
        Vector3 idleLeft, idleRight, slide;
        float pitch, roll, power, targetPitch, targetRoll, targetPower;
        bool observed, started;

        internal static void Install(Aircraft a, UnitPart owner)
        {
            var rig = a.gameObject.AddComponent<PilotControls>();
            rig.cockpit = owner;
            Transform Pivot(string name, float x, float station, float height)
            {
                var node = new GameObject(name).transform;
                node.SetParent(owner.transform, false);
                node.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(x, height, 37.5f-station)), a.transform.rotation);
                return node;
            }
            rig.stick = Pivot("XB70MStick", -.44f, 10.126f, 1.145f);
            rig.left  = Pivot("XB70MPowerL", -.044f, 10.272f, 1.287f);
            rig.right = Pivot("XB70MPowerR", .044f, 10.272f, 1.287f);
        }

        void Awake()
        {
            neutral = stick.localRotation;
            var forward = neutral * Vector3.forward;
            idleLeft  = left.localPosition  - .072f * forward;
            idleRight = right.localPosition - .072f * forward;
            slide = .160f * forward;
        }

        internal void Observe(ControlInputs commands)
        {
            targetPitch = Mathf.Clamp(commands.pitch, -1f, 1f);
            targetRoll = Mathf.Clamp(commands.roll, -1f, 1f);
            targetPower = Mathf.Clamp01(commands.throttle);
            observed = true;
        }

        void LateUpdate()
        {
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
            pitch = p;
            roll = r;
            power = t;
            started = true;
        }
    }
}
