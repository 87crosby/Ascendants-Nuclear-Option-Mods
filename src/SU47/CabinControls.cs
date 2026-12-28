using UnityEngine;

namespace SU47
{
    // Visual control rig on the cockpit part. This component never writes
    // flight inputs, alters joints or moves any physical collider.
    public sealed class CabinControls : MonoBehaviour
    {
        public Transform stick, left, right, pedalL, pedalR, gear, speed, altitude, vertical;
        public UnitPart cockpit;
        public Pilot pilot;
        public Transform chair;
        public MeshRenderer stockChair;
        public bool stockWasHidden;
        Aircraft aircraft;
        Quaternion neutral;
        Vector3 pedalLeftCenter, pedalRightCenter;
        float requestedPitch, requestedRoll, requestedYaw, requestedPower, requestedBrake;
        float pitch, roll, yaw, power, brake, gearDown;
        bool observed, initialized;

        // Coordinate and scale contract with Source/Art/cabin.py. Local X is
        // the needle's 3 o'clock direction on the panel, which is raked 31°.
        static readonly Vector3 FaceNormal = Quaternion.Euler(31, 0, 0) * Vector3.back;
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
            const float scale = .815f;
            Vector3 Seat(float x, float station, float height) =>
                Flight.Point(x * scale, 5.68f + station * scale, .99f + (height - 1.17f) * scale);
            Vector3 Deck(float x, float depth, float height) =>
                Seat(x, -.740f, .726f) + Quaternion.Euler(31, 0, 0) * new Vector3(0, height, -depth) * scale;
            rig.stick = Pivot("Stick", Seat(0, -.354f, .295f));
            rig.left = Pivot("PowerL", Seat(-.452f, -.238f, .430f));
            rig.right = Pivot("PowerR", Seat(-.365f, -.238f, .430f));
            rig.pedalL = Pivot("PedalL", Seat(-.157f, -.778f, .296f));
            rig.pedalR = Pivot("PedalR", Seat( .157f, -.778f, .296f));
            rig.gear = Pivot("Gear", Deck(.435f, .021f, -.206f));
            rig.speed = Pivot("Speed", Deck(-.435f, .028f, -.206f));
            rig.altitude = Pivot("Alt", Deck(-.271f, .028f, -.206f));
            rig.vertical = Pivot("Vertical", Deck(.271f, .028f, -.206f));
            Pivot("Video", Deck(0, .0155f, 0));
            rig.pilot = a.pilots[0];
            rig.chair = Pivot("Seat", Seat(0, 0, 0));
            var seat = rig.pilot.transform.Find("EjectionSeat");
            if (seat && seat.TryGetComponent<MeshRenderer>(out var shell))
            {
                rig.stockChair = shell;
                rig.stockWasHidden = shell.forceRenderingOff;
                shell.forceRenderingOff = true;
            }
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
            // Keep the native seat and pilot dynamics in charge after ejection.
            if (pilot && chair && chair.gameObject.activeSelf == pilot.ejected)
            {
                chair.gameObject.SetActive(!pilot.ejected);
                if (stockChair) stockChair.forceRenderingOff = !pilot.ejected || stockWasHidden;
            }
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
            Vector3 slide = neutral * Vector3.forward * (.0145f * yaw);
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
