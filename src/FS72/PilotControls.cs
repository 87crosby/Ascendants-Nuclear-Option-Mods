using UnityEngine;

namespace FS72
{
    // The six moving meshes stay attached to the cockpit in complex physics.
    // Input is observed before assistance. The lever follows the gear command,
    // while the illuminated gear indication comes from the actual locks.
    public sealed class PilotControls : MonoBehaviour
    {
        public Transform stick, left, right, pedalL, pedalR, lever;
        public UnitPart cockpit;
        Aircraft aircraft;
        Quaternion neutral;
        Vector3 idleLeft, idleRight, pedalLeft, pedalRight, forward;
        float pitch, roll, throttle, yaw, toe, gear;
        float goalPitch, goalRoll, goalPower, goalYaw, goalBrake;
        bool observed, started;

        internal static void Install(Aircraft a, UnitPart owner)
        {
            var rig = a.gameObject.AddComponent<PilotControls>();
            rig.cockpit = owner;
            Transform Pivot(string name, float x, float station, float height)
            {
                var node = new GameObject("FS72_" + name).transform;
                node.SetParent(owner.transform, false);
                node.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(x, height, 12.30f-station)), a.transform.rotation);
                return node;
            }
            rig.stick  = Pivot("Stick", .379f, 5.730f, .491f);
            rig.left   = Pivot("PowerL", -.433f, 5.730f, .540f);
            rig.right  = Pivot("PowerR", -.365f, 5.730f, .540f);
            rig.pedalL = Pivot("PedalL", -.144f, 5.230f, .068f);
            rig.pedalR = Pivot("PedalR", .144f, 5.230f, .068f);
            rig.lever  = Pivot("GearLever", -.257f, 5.562f, .503f);
        }

        void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            if (!stick || !left || !right || !pedalL || !pedalR) return;
            neutral = stick.localRotation;
            forward = neutral * Vector3.forward;
            idleLeft = left.localPosition - .072f * forward;
            idleRight = right.localPosition - .072f * forward;
            pedalLeft = pedalL.localPosition;
            pedalRight = pedalR.localPosition;
        }

        internal void Observe(ControlInputs input)
        {
            if (input == null) return;
            goalPitch = Mathf.Clamp(input.pitch, -1, 1);
            goalRoll = Mathf.Clamp(input.roll, -1, 1);
            goalPower = Mathf.Clamp01(input.throttle);
            goalYaw = Mathf.Clamp(input.yaw, -1, 1);
            goalBrake = Mathf.Clamp01(input.brake);
            observed = true;
        }

        void LateUpdate()
        {
            if (!cockpit || cockpit.IsDetached() || cockpit.hitPoints<=0 || !aircraft ||
                !stick || !left || !right || !pedalL || !pedalR || !lever) return;
            if (!observed) Observe(aircraft.GetInputs());
            if (!observed) return;
            var state=aircraft.gearState;
            bool down = state==LandingGear.GearState.LockedExtended || state==LandingGear.GearState.Extending;
            float dt = started ? Time.deltaTime : 1;
            float p = Mathf.MoveTowards(pitch, goalPitch, 8*dt);
            float r = Mathf.MoveTowards(roll, goalRoll, 8*dt);
            float t = Mathf.MoveTowards(throttle, goalPower, 3.5f*dt);
            float y = Mathf.MoveTowards(yaw, goalYaw, 7*dt);
            float b = Mathf.MoveTowards(toe, goalBrake, 6*dt);
            float g = Mathf.MoveTowards(gear, down?1:0, 4*dt);
            if (!started || p!=pitch || r!=roll)
                stick.localRotation = neutral * Quaternion.Euler(10*p, 0, -9*r);
            if (!started || t!=throttle)
            {
                left.localPosition = idleLeft + forward*(.160f*t);
                right.localPosition = idleRight + forward*(.160f*t);
            }
            if (!started || y!=yaw || b!=toe)
            {
                pedalL.localPosition = pedalLeft - forward*(.043f*y);
                pedalR.localPosition = pedalRight + forward*(.043f*y);
                pedalL.localRotation = neutral * Quaternion.Euler(13*b - 4*y, 0, 0);
                pedalR.localRotation = neutral * Quaternion.Euler(13*b + 4*y, 0, 0);
            }
            if (!started || g!=gear)
                lever.localRotation = neutral * Quaternion.Euler(22f-52f*g, 0, 0);
            pitch=p; roll=r; throttle=t; yaw=y; toe=b; gear=g; started=true;
        }
    }
}
