using System;
using UnityEngine;

namespace KC46
{
    /// <summary>
    /// Main deck cargo door, so that the hold can be seen from outside (D11). The local player opens it with O while parked:
    /// gear down and slower than .5 m/s. It closes by itself as soon as power for the taxi comes on or the aircraft moves. One
    /// lamp lights the door bay while it is open or at night, three weak ones the rest of the hold while it is open, for a camera that is near. Drawn on this machine only, no loading and no effect on flight.
    /// </summary>
    public sealed class CargoDoor : MonoBehaviour
    {
        internal const KeyCode Key = KeyCode.O;
        internal const float Slow = .5f, Seconds = 14f;
        const float TaxiThrottle = .08f;            // more power than this means that the aircraft is about to roll
        const string Name = "KC46_CargoDoor";
        // Hold lamp in the door bay, on the free side beside the first pallet, aircraft frame: 1.26 m to the ceiling, 1.46 m to the deck and
        // 1.26 m to the load, so that none of them has a hot spot. A light without shadows shines through the skin: with the door shut
        // it must not reach the ground (5.7 m below on the wheels), with the door open some light on the apron is right.
        static readonly Vector3 LampPlace = new Vector3(-.90f, 1.70f, Rig.Datum - 11.90f);
        internal const float LampOpen = 14f, LampShut = 5.5f, LampSight = 60f;      // range with the door open and shut; camera nearer than this
        // Weak lamps under the ceiling further aft, seen from the open door only. Aircraft frame. The first one stands over the wing and
        // must not light it, the others end above the ground.
        static readonly Vector3[] AftPlaces = { new Vector3(0f, 1.85f, Rig.Datum - 20.00f), new Vector3(0f, 1.85f, Rig.Datum - 27.50f), new Vector3(0f, 1.85f, Rig.Datum - 33.60f) };
        static readonly string[] AftOwners = { "KC46", "fuselage_R", "fuselage_R" };
        static readonly float[] AftRange = { 4.8f, 5.5f, 5.5f };
        // Shares of lampLevel by day and at night. From the picture of the first flight, which gives both the light of the sky in the hold and
        // that of the lamp, for a lining of .115 (sRGB at that station, mean and brightest): by day 99 / 143 in the door bay, 67 to 71 / 80 at
        // the aft lamps, 56 to 60 between them, 54 without any lamp; at night 99 / 160, 45 to 54 / 73, 13 to 25.
        const float LampByDay = .40f, LampByNight = .60f, AftByDay = .14f, AftByNight = .20f;
        public Light lamp;
        public Light[] aft;
        public UnitPart[] aftOwners;
        public float lampLevel;                     // intensity of share 1
        float lookAgain;
        public Aircraft aircraft;
        public UnitPart owner;
        public Transform door;
        public float full, rest;                    // degrees about the hinge of the rig row
        public Vector3 slide;
        /// <summary>0 shut .. 1 open.</summary>
        public float Position { get; private set; }
        public bool Wanted { get; private set; }

        internal static void Install(Aircraft a)
        {
            if (!Rigging.IsRow(Name)) { Rigging.Log("the rig has no " + Name + ", the cargo door stays shut"); return; }
            var row = RigFrames.Row(Name);
            var unit = a.gameObject.AddComponent<CargoDoor>();
            unit.aircraft = a;
            unit.owner = Rigging.Part(row.owner);
            unit.door = Rigging.Node(Name);
            unit.full = row.full; unit.rest = row.rest;
            unit.slide = RigFrames.Slide(a.transform, unit.door, Name);
            // In proportion to the landing light: .004 of it at 1.3 m is as bright as its beam at 20 m, at 2.5 m as at 40 m.
            var beam = Lamps.LandingLight(a);
            unit.lampLevel = beam ? Mathf.Clamp(beam.intensity * .004f, .5f, 12f) : 2f;
            Light Hang(string name, UnitPart part, Vector3 place, float range)
            {
                var lamp = new GameObject(name) { layer = part.gameObject.layer }.AddComponent<Light>();
                lamp.transform.SetParent(part.transform, false);
                lamp.transform.position = a.transform.TransformPoint(place);
                lamp.type = LightType.Point;
                lamp.range = range;
                lamp.intensity = unit.lampLevel * LampByDay;
                if (beam) lamp.cullingMask = beam.cullingMask;
                lamp.color = new Color(1f, .93f, .80f);
                lamp.shadows = LightShadows.None;
                lamp.enabled = false;
                return lamp;
            }
            unit.lamp = Hang("KC46_HoldLamp", unit.owner, LampPlace, LampShut);
            unit.aftOwners = Array.ConvertAll(AftOwners, Rigging.Part);
            unit.aft = new Light[AftPlaces.Length];
            for (int i = 0; i < AftPlaces.Length; i++) unit.aft[i] = Hang("KC46_HoldLamp" + (i + 1), unit.aftOwners[i], AftPlaces[i], AftRange[i]);
        }

        internal static bool Typing()
        {
            var system = UnityEngine.EventSystems.EventSystem.current;
            var chosen = system ? system.currentSelectedGameObject : null;
            return chosen && (chosen.GetComponent<TMPro.TMP_InputField>() || chosen.GetComponent<UnityEngine.UI.InputField>());
        }

        /// <summary>Gear down, at rest and engines not above idle: the only state in which the door may be open.</summary>
        internal bool Parked => aircraft && !aircraft.disabled && aircraft.gearDeployed && aircraft.speed < Slow && aircraft.radarAlt < 1f && !PowerOn;
        bool PowerOn { get { var stick = aircraft.GetInputs(); return stick != null && stick.throttle > TaxiThrottle && aircraft.Ignition; } }

        /// <summary>One press of the key O or of the key on the load page. Works while parked only.</summary>
        public void Toggle() { if (Parked) Wanted = !Wanted; }

        void Update()
        {
            if (!door || !owner || owner.IsDetached())
            {
                if (lamp) lamp.enabled = false;
                foreach (var light in aft) if (light) light.enabled = false;
                enabled = false;
                return;
            }
            if (Time.unscaledTime >= lookAgain) { lookAgain = Time.unscaledTime + .25f; Light(); }
            bool parked = Parked;
            if (!parked) Wanted = false;
            else if (Input.GetKeyDown(Key) && GameManager.IsLocalAircraft(aircraft) && !DynamicMap.mapMaximized && !Typing()) Toggle();
            float target = Wanted ? 1f : 0f;
            if (Position == target) return;
            Position = Mathf.MoveTowards(Position, target, Time.deltaTime / (parked ? Seconds : Seconds * .5f));
            float k = Mathf.SmoothStep(0f, 1f, Position);
            door.localRotation = Quaternion.Euler(rest + full * k, 0f, 0f);
            door.localPosition = slide * k;
        }
        // Four times a second. A wreck stays dark.
        void Light()
        {
            if (!lamp) return;
            bool open = Position > .02f, on = false;
            float dark = Weathering.DarkNow;
            if (!aircraft.disabled && (open || dark > .5f))
            {
                var view = SceneSingleton<CameraStateManager>.i;
                on = view && (view.transform.position - lamp.transform.position).sqrMagnitude < LampSight * LampSight;
            }
            if (on) { lamp.range = open ? LampOpen : LampShut; lamp.intensity = lampLevel * Mathf.Lerp(LampByDay, LampByNight, dark); }
            if (lamp.enabled != on) lamp.enabled = on;
            for (int i = 0; i < aft.Length; i++)
            {
                var light = aft[i];
                if (!light) continue;
                bool lit = on && open && aftOwners[i] && !aftOwners[i].IsDetached();
                if (lit) light.intensity = lampLevel * Mathf.Lerp(AftByDay, AftByNight, dark);
                if (light.enabled != lit) light.enabled = lit;
            }
        }
    }
}
