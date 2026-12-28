using UnityEngine;

namespace J10C
{
    // Replicate the player's commands before the flight computer mixes the
    // surfaces. This controller only moves cockpit meshes on this clone.
    public sealed class PilotControls : MonoBehaviour
    {
        public Transform stick, throttle, pedalL, pedalR, seat;
        public Pilot pilot;
        public UnitPart cockpit;
        Quaternion neutral;
        Vector3 idle, slide;
        float pitch, roll, yaw, power, targetPitch, targetRoll, targetYaw, targetPower;
        bool observed, started;
        const float Scale = .815f;

        internal static void Install(Aircraft a, UnitPart owner)
        {
            var rig = a.gameObject.AddComponent<PilotControls>();
            rig.cockpit = owner;
            rig.pilot = a.pilots[0];
            Transform Pivot(string name, float x, float station, float height)
            {
                var node = new GameObject("J10C_" + name).transform;
                node.SetParent(owner.transform, false);
                var eye = new Vector3(0, .948f, 5.53f);
                var p = eye + new Vector3(x, height - 1.17f, -station) * Scale;
                node.SetPositionAndRotation(a.transform.TransformPoint(p), a.transform.rotation);
                return node;
            }
            rig.stick = Pivot("Stick", 0, -.354f, .295f);
            rig.throttle = Pivot("Power", -.408f, -.208f, .437f);
            rig.pedalL = Pivot("PedalL", -.157f, -.778f, .296f);
            rig.pedalR = Pivot("PedalR",  .157f, -.778f, .296f);
            // Preserve the native pilot and its separate ejection sequence.
            // Only the original chair's visible shell is superseded.
            var originalSeat = rig.pilot.transform.Find("EjectionSeat");
            if (originalSeat && originalSeat.TryGetComponent<MeshRenderer>(out var shell))
                shell.forceRenderingOff = true;
            rig.seat = Pivot("Seat", 0, 0, 0);
            rig.seat.SetParent(originalSeat ? originalSeat : rig.pilot.transform, true);
        }

        void Awake()
        {
            neutral = stick.localRotation;
            Vector3 forward = neutral * Vector3.forward;
            idle = throttle.localPosition - .072f * Scale * forward;
            slide = .160f * Scale * forward;
        }

        internal void Observe(ControlInputs commands)
        {
            if (commands == null) return;
            targetPitch = Mathf.Clamp(commands.pitch, -1f, 1f);
            targetRoll = Mathf.Clamp(commands.roll, -1f, 1f);
            targetYaw = Mathf.Clamp(commands.yaw, -1f, 1f);
            targetPower = Mathf.Clamp01(commands.throttle);
            observed = true;
        }

        void LateUpdate()
        {
            if (pilot && pilot.ejected && seat && seat.gameObject.activeSelf)
                seat.gameObject.SetActive(false);
            if (!observed || !cockpit || cockpit.IsDetached() ||
                !stick || !throttle || !pedalL || !pedalR) return;
            float dt = Time.deltaTime;
            float p = Mathf.MoveTowards(pitch, targetPitch, 8f * dt);
            float r = Mathf.MoveTowards(roll, targetRoll, 8f * dt);
            float y = Mathf.MoveTowards(yaw, targetYaw, 6f * dt);
            float t = started ? Mathf.MoveTowards(power, targetPower, 3.5f*dt) : targetPower;
            if (!started || p != pitch || r != roll)
                stick.localRotation = neutral * Quaternion.Euler(10f*p, 0, -9f*r);
            if (!started || y != yaw)
            {
                pedalL.localRotation = neutral * Quaternion.Euler(7f*y, 0, 0);
                pedalR.localRotation = neutral * Quaternion.Euler(-7f*y, 0, 0);
            }
            if (!started || t != power)
                throttle.localPosition = idle + slide*t;
            pitch = p; roll = r; yaw = y; power = t;
            started = true;
        }
    }
}
