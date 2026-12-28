using UnityEngine;

namespace FB62
{
    // Visual control rig on the cockpit part. This component never writes
    // flight inputs, alters joints or moves any physical collider.
    public sealed class CabinControls : MonoBehaviour
    {
        public Transform stick, left, right, pedalL, pedalR, gear, speed, altitude, vertical;
        public UnitPart cockpit;
        Aircraft aircraft;
        Quaternion neutral;
        Vector3 pedalLeftCenter, pedalRightCenter;
        float requestedPitch, requestedRoll, requestedYaw, requestedPower, requestedBrake;
        float pitch, roll, yaw, power, brake, gearDown;
        bool observed, initialized;

        // Coordinate and scale contract with Source/Art/cabin.py. Local X is
        // the needle's 3 o'clock direction on the panel, which is raked 24°.
        static readonly Vector3 FaceNormal = Quaternion.Euler(24, 0, 0) * Vector3.back;
        internal static void Install(Aircraft a, Transform owner)
        {
            var rig = a.gameObject.AddComponent<CabinControls>();
            rig.cockpit = owner.GetComponent<UnitPart>();
            Transform Pivot(string name, Vector3 position)
            {
                var t = new GameObject("Cabin_" + name).transform;
                t.SetParent(owner, false);
                t.SetPositionAndRotation(a.transform.TransformPoint(position), a.transform.rotation);
                return t;
            }
            Vector3 Deck(float x, float depth, float height) =>
                Flight.Point(x, 4.672f, .535f) + Quaternion.Euler(24, 0, 0) * new Vector3(0, height, -depth);
            rig.stick = Pivot("Stick", Flight.Point(-.56f, 5.236f, .045f));
            rig.left = Pivot("PowerL", Flight.Point(-1.090f, 5.344f, .264f));
            rig.right = Pivot("PowerR", Flight.Point(-.996f, 5.344f, .264f));
            rig.pedalL = Pivot("PedalL", Flight.Point(-.709f, 4.909f, -.323f));
            rig.pedalR = Pivot("PedalR", Flight.Point(-.411f, 4.909f, -.323f));
            rig.gear = Pivot("Gear", Deck(.018f, .026f, -.039f));
            rig.speed = Pivot("Speed", Deck(-.726f, .024f, -.289f));
            rig.altitude = Pivot("Alt", Deck(-.56f, .024f, -.289f));
            rig.vertical = Pivot("Vertical", Deck(-.394f, .024f, -.289f));
            // VideoDisplay fits the video horizontally about its own centre.
            Pivot("Video", Flight.Point(.56f, 4.706f, .534f));
        }

        void Awake()
        {
            aircraft = GetComponent<Aircraft>();
            neutral = stick.localRotation;
            pedalLeftCenter = pedalL.localPosition;
            pedalRightCenter = pedalR.localPosition;
        }

        // Capture the unassisted commands before the native control filter.
        internal void Observe(ControlInputs input)
        {
            if (input == null) return;
            requestedPitch = Mathf.Clamp(input.pitch, -1, 1);
            requestedRoll = Mathf.Clamp(input.roll, -1, 1);
            requestedYaw = Mathf.Clamp(input.yaw, -1, 1);
            requestedPower = Mathf.Clamp01(input.throttle);
            requestedBrake = Mathf.Clamp01(input.brake);
            observed = true;
        }

        void LateUpdate()
        {
            if (!aircraft || !cockpit || cockpit.IsDetached() || cockpit.hitPoints <= 0 ||
                !stick || !left || !right || !pedalL || !pedalR ||
                !gear || !speed || !altitude || !vertical) return;
            if (!observed) Observe(aircraft.GetInputs());
            if (!observed) return;
            float step = initialized ? Time.deltaTime : 1f;
            pitch = Mathf.MoveTowards(pitch, requestedPitch, 8 * step);
            roll = Mathf.MoveTowards(roll, requestedRoll, 8 * step);
            yaw = Mathf.MoveTowards(yaw, requestedYaw, 7 * step);
            brake = Mathf.MoveTowards(brake, requestedBrake, 5 * step);
            power = Mathf.MoveTowards(power, requestedPower, 3.5f * step);
            stick.localRotation = neutral * Quaternion.Euler(12 * pitch, 0, -10 * roll);
            left.localRotation = right.localRotation = neutral * Quaternion.Euler(-31 + 62 * power, 0, 0);
            Vector3 slide = neutral * Vector3.forward * (.055f * yaw);
            pedalL.localPosition = pedalLeftCenter - slide;
            pedalR.localPosition = pedalRightCenter + slide;
            pedalL.localRotation = neutral * Quaternion.Euler(11 * brake - 5 * yaw, 0, 0);
            pedalR.localRotation = neutral * Quaternion.Euler(11 * brake + 5 * yaw, 0, 0);

            var state = aircraft.gearState;
            bool selected = state == LandingGear.GearState.LockedExtended ||
                            state == LandingGear.GearState.Extending;
            gearDown = Mathf.MoveTowards(gearDown, selected ? 1 : 0, 4 * step);
            gear.localRotation = neutral * Quaternion.Euler(-9f - 30f * gearDown, 0, 0);

            // The physical standby scales read 100 km/h, kilometres above
            // ground and signed 10 m/s divisions. No wrapping at the stops.
            Needle(speed, aircraft.speed * 3.6f / 3000f);
            Needle(altitude, aircraft.radarAlt / 6000f);
            Needle(vertical, .5f + (aircraft.rb ? aircraft.rb.velocity.y / 240f : 0));
            initialized = true;
        }

        void Needle(Transform hand, float fraction)
        {
            hand.localRotation = neutral * Quaternion.AngleAxis(-135f + 270f *
                Mathf.Clamp01(fraction), FaceNormal);
        }
    }
}
