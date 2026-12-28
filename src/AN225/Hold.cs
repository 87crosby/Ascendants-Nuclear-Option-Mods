using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace AN225
{
    /// <summary>State of the hold for displays, lamps, camera and tests. Frozen API, see Design/CONTRACT.md section 5.</summary>
    public sealed class Hold : MonoBehaviour
    {
        internal enum Load { Empty, Cargo, Pallets }
        /// <summary>kind: V vehicle, C container, P missile pallet. x and station in the art frame, metres; mass in kg.</summary>
        internal struct Item { public string name; public char kind; public float x, station, width, length, mass; public bool gone; }
        internal Load Kind;
        internal const int Places = 48;
        /// <summary>The rearmost first. A load can have more units than places here: Mass and Left count all of them.</summary>
        internal readonly Item[] Items = new Item[Places];
        internal int Count, Left, Next = -1;
        internal float Mass, MassLimit = Fit.PayloadKg, Ramp, Door, Throw, Fall;
        internal string State = "SHUT", Refusal = "NO LOAD";
        internal bool Selected, Parked;

        internal const KeyCode Key = KeyCode.O;
        const float Often = .2f;            // s between two looks at load, release limits and the drop estimate
        static readonly AccessTools.FieldRef<UnitCargo, List<CarriedUnit>> Carried = AccessTools.FieldRefAccess<UnitCargo, List<CarriedUnit>>("carriedUnits");

        public Aircraft aircraft;
        public RampDoor door;
        public NoseGate nose;
        public UnitPart hub;
        public Transform hubCentre;         // mass centre of the hub, built by Flight
        public Vector3 hubRest;             // its place without a load
        internal UnitCargo Cargo { get; private set; }
        internal readonly List<PalletRack> Racks = new List<PalletRack>();
        readonly CarriedUnit[] units = new CarriedUnit[Places];
        readonly PalletRack[] rackOf = new PalletRack[Places];
        readonly int[] cradleOf = new int[Places];
        readonly GameObject[] seen = new GameObject[Fit.Sets];
        int seenUnits = -1;
        float next, lampLook, told;

        internal static Hold Of(Aircraft a) => a && a.TryGetComponent<Hold>(out var hold) ? hold : null;

        /// <summary>The key O and the RAMP key of the pages.</summary>
        internal void ToggleRamp()
        {
            if (!door || !aircraft || aircraft.disabled) return;
            string no = door.Toggle();
            if (no != null) Tell("RAMP: " + no);
        }

        internal void Tell(string text)
        {
            if (Time.unscaledTime - told < 1.5f || !GameManager.IsLocalAircraft(aircraft)) return;
            told = Time.unscaledTime;
            var report = SceneSingleton<AircraftActionsReport>.i;
            if (report) report.ReportText(text, 3f);
        }

        internal static bool Typing()
        {
            var system = UnityEngine.EventSystems.EventSystem.current;
            var chosen = system ? system.currentSelectedGameObject : null;
            return chosen && (chosen.GetComponent<TMPro.TMP_InputField>() || chosen.GetComponent<UnityEngine.UI.InputField>());
        }

        void Update()
        {
            if (!aircraft || !door) return;
            if (Input.GetKeyDown(Key) && GameManager.IsLocalAircraft(aircraft) && !DynamicMap.mapMaximized && !Typing()) ToggleRamp();
            Ramp = door.RampShare; Door = door.DoorShare;
            State = door.Lost ? "LOST" : door.Amount <= 0f ? "SHUT" : door.IsOpen() ? "OPEN" : door.Latched || door.Opening ? "OPENING" : "CLOSING";
            if (Time.unscaledTime >= lampLook) { lampLook = Time.unscaledTime + .25f; Light(); }
            if (Time.time < next) return;
            next = Time.time + Often;
            Refresh();
        }

        /// <summary>Load, limits and estimate, now. Tests and the release guard call it, displays never need to.</summary>
        internal void Refresh()
        {
            if (Changed()) Rebuild();
            Follow();
            Balance();
            Parked = aircraft.gearDeployed && !aircraft.disabled && aircraft.speed < .5f && aircraft.radarAlt < 1f && !PowerOn;
            Refusal = Check();
            if (Kind == Load.Empty || Left == 0) { Throw = Fall = 0f; return; }
            if (Kind == Load.Pallets) { Fall = Pallets.FirstRound + Pallets.Between * (Next >= 0 ? rackOf[Next].RoundsLeft(cradleOf[Next]) : 0); Throw = aircraft.speed * Fall * .6f; }
            else Airdrop.Estimate(aircraft, out Throw, out Fall);
        }

        // ---- mass centre
        // The game books a load on the hub at the mass centre of the hub, station 33.40, wherever the load stands. With 250 t that is outside of
        // what the nose gear wants. So the mass centre of the hub moves to where hub and load really are. A load is counted no further off than the
        // elevator can hold: during a drop from the front half of the hold the crew would shift the rest.
        internal const float Foremost = 33.4f, Rearmost = 39.5f;
        internal float LoadStation { get; private set; }
        float bookedMass = -1f;
        Vector3 bookedPlace;
        void Balance()
        {
            if (!hub || !hubCentre || !aircraft.LocalSim || aircraft.disabled || hub.IsDetached()) return;
            float mass = 0f, station = 0f, height = 0f;
            if (Kind == Load.Cargo && Cargo)
                foreach (var unit in Carried(Cargo))
                {
                    if (!unit) continue;
                    var def = unit.GetDefinition();
                    var at = aircraft.transform.InverseTransformPoint(unit.transform.position);
                    mass += def.mass; station += def.mass * (Rig.Datum - at.z); height += def.mass * (Rig.HoldFloor + def.height * .45f);
                }
            else if (Kind == Load.Pallets)
                for (int i = 0; i < Count; i++)
                    if (!Items[i].gone) { mass += Items[i].mass; station += Items[i].mass * Items[i].station; height += Items[i].mass * (Rig.HoldFloor + .9f); }
            LoadStation = mass > 0f ? station / mass : 0f;
            var place = hubRest;
            float whole = hub.mass;
            if (mass > 0f && whole > mass)
            {
                var load = hub.transform.InverseTransformPoint(aircraft.transform.TransformPoint(Flight.Point(0f, Mathf.Clamp(LoadStation, Foremost, Rearmost), height / mass)));
                place = Vector3.Lerp(hubRest, load, mass / whole);
            }
            if (mass == bookedMass && (place - bookedPlace).sqrMagnitude < 1e-4f && (hubCentre.localPosition - place).sqrMagnitude < 1e-4f) return;
            bookedMass = mass; bookedPlace = place;
            hubCentre.localPosition = place;
            // As one body the game sums up all parts, but only when it switches over. Else the hub has a body of its own.
            if (aircraft.simplePhysics) aircraft.RecalcInertiaTensor();
            else if (hub.rb && hub.rb.gameObject == hub.gameObject) hub.rb.centerOfMass = place;
        }
        bool PowerOn { get { var stick = aircraft.GetInputs(); return stick != null && stick.throttle > .08f && aircraft.Ignition; } }

        // ---- load

        bool Changed()
        {
            var sets = aircraft.weaponManager.hardpointSets;
            bool changed = false;
            for (int i = 0; i < seen.Length && i < sets.Length; i++)
            {
                var now = sets[i].hardpoints[0].GetSpawnedPrefab();
                if (ReferenceEquals(now, seen[i]) && (now || ReferenceEquals(now, null))) continue;
                seen[i] = now ? now : null;
                changed = true;
            }
            int count = seen[0] && Cargo ? Cargo.GetCargoDefinitions().Count : -1;
            if (count != seenUnits) changed = true;
            return changed;
        }

        void Rebuild()
        {
            Cargo = seen[0] ? seen[0].GetComponent<UnitCargo>() : null;
            seenUnits = Cargo ? Cargo.GetCargoDefinitions().Count : -1;
            Racks.Clear();
            for (int i = 1; i < seen.Length; i++) if (seen[i] && seen[i].TryGetComponent<PalletRack>(out var rack)) Racks.Add(rack);
            Array.Clear(Items, 0, Items.Length); Array.Clear(units, 0, units.Length); Array.Clear(rackOf, 0, rackOf.Length);
            Count = 0;
            var root = aircraft.transform;
            bookedMass = -1f;
            if (Racks.Count > 0)
            {
                Kind = Load.Pallets;
                var order = new List<(float z, PalletRack rack, int k)>();
                foreach (var rack in Racks) for (int k = 0; k < rack.cradles.Length; k++) order.Add((rack.cradles[k].place.z, rack, k));
                // The order of release, see Pallets.Stand: the first item is the next one out.
                foreach (var (_, rack, k) in order.OrderBy(i => Mathf.Round(i.z * 10f)).ThenBy(i => i.rack.cradles[i.k].place.x))
                {
                    if (Count == Items.Length) break;
                    var c = rack.cradles[k];
                    rackOf[Count] = rack; cradleOf[Count] = k;
                    Items[Count++] = new Item { name = rack.label, kind = 'P', x = c.place.x, station = Rig.Datum - c.place.z, width = c.width, length = c.length, mass = rack.MassOf(k) };
                }
            }
            else if (Cargo && Carried(Cargo).Count > 0)
            {
                Kind = Load.Cargo;
                // The rearmost leaves first; of two side by side the one that was loaded first, like UnitCargo.
                foreach (var unit in Carried(Cargo).OrderBy(u => u.transform.localPosition.z).ToArray())
                {
                    if (Count == Items.Length) break;
                    var def = unit.GetDefinition();
                    var at = root.InverseTransformPoint(unit.transform.position);
                    units[Count] = unit;
                    Items[Count++] = new Item { name = def.unitName, kind = def is VehicleDefinition ? 'V' : 'C', x = at.x, station = Rig.Datum - at.z, width = def.width, length = def.length, mass = def.mass };
                }
            }
            else Kind = Load.Empty;
        }

        void Follow()
        {
            Next = -1; Left = 0; Mass = 0f; Selected = false;
            var station = aircraft.weaponManager.currentWeaponStation;
            if (Kind == Load.Cargo && Cargo)
            {
                var aboard = Carried(Cargo);
                Left = aboard.Count; Mass = Cargo.currentMass;
                Selected = station != null && station.Cargo && station.Weapons.Contains(Cargo);
                for (int i = 0; i < Count; i++)
                {
                    Items[i].gone = !units[i] || !aboard.Contains(units[i]);
                    if (!Items[i].gone && Next < 0) Next = i;
                }
            }
            else if (Kind == Load.Pallets)
            {
                var first = Pallets.NextRound(station);
                Selected = first;
                for (int i = 0; i < Count; i++)
                {
                    var rack = rackOf[i];
                    if (!rack) { Items[i].gone = true; continue; }
                    rack.Follow(cradleOf[i]);
                    bool gone = rack.RoundsLeft(cradleOf[i]) == 0;
                    Items[i].gone = gone;
                    if (gone) continue;
                    Left++; Mass += Items[i].mass = rack.MassOf(cradleOf[i]);
                    if (first ? rack.Holds(cradleOf[i], first) : Next < 0) Next = i;
                }
            }
        }

        internal bool NextIsGroundOnly()
        {
            Refresh();
            return Kind == Load.Cargo && Next >= 0 && units[Next] && Airdrop.GroundOnly(units[Next].GetDefinition());
        }

        // ---- release limits for a pilot. The AI drops by the rules of the game.

        internal string Check()
        {
            if (door.Lost) return "RAMP LOST";
            if (Left == 0) return "NO LOAD";
            if (!Selected) return "NOT SELECTED";
            bool pallets = Kind == Load.Pallets;
            if (!pallets && aircraft.radarAlt < 1.5f)
            {
                if (!aircraft.gearDeployed) return "GEAR UP";
                if (aircraft.speed > Airdrop.GroundSpeed) return "MOVING";
                return Next >= 0 && Airdrop.Blocked(aircraft, door.Down, Items[Next].x, Items[Next].length, Items[Next].width) ? "RAMP BLOCKED" : null;
            }
            if (!pallets && Next >= 0 && units[Next] && Airdrop.GroundOnly(units[Next].GetDefinition())) return "GROUND ONLY";
            if (pallets && aircraft.gearState != LandingGear.GearState.LockedRetracted) return "GEAR DOWN";
            if (aircraft.radarAlt < (pallets ? Pallets.MinHeight : Airdrop.MinHeight)) return "TOO LOW";
            if (aircraft.speed > Airdrop.MaxSpeed) return "TOO FAST";
            if (aircraft.speed < Airdrop.MinSpeed) return "TOO SLOW";
            var t = aircraft.transform;
            if (t.up.y < 0f || Mathf.Abs(t.right.y) > Airdrop.MaxBankSin) return "BANK";
            float pitch = Mathf.Asin(Mathf.Clamp(t.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            return pitch < Airdrop.MinPitch || pitch > Airdrop.MaxPitch ? "PITCH" : null;
        }

        // ---- lamps under the ceiling. Without shadows a light shines through the skin, so none of them reaches the ground
        // (6.6 m below them on the wheels) or the wing.

        const float LampSight = 90f, LampByDay = .40f, LampByNight = .60f, LampRange = 6.3f;
        static readonly (string owner, float station)[] LampPlaces = { ("fuselage_F", 17f), ("AN225", 25f), ("AN225", 33f), ("AN225", 41f), ("fuselage_R", 49f) };
        public Light[] lamps;
        public UnitPart[] lampOwners;
        public float lampLevel;

        internal void HangLamps(Aircraft a)
        {
            // In proportion to the landing light: .004 of it at 1.3 m is as bright as its beam at 20 m.
            var beam = Lamps.LandingLight(a);
            lampLevel = beam ? Mathf.Clamp(beam.intensity * .004f, .5f, 12f) : 2f;
            lamps = new Light[LampPlaces.Length];
            lampOwners = new UnitPart[LampPlaces.Length];
            for (int i = 0; i < lamps.Length; i++)
            {
                var part = lampOwners[i] = Rigging.Part(LampPlaces[i].owner);
                var lamp = new GameObject("AN225_HoldLamp" + i) { layer = part.gameObject.layer }.AddComponent<Light>();
                lamp.transform.SetParent(part.transform, false);
                lamp.transform.position = a.transform.TransformPoint(Flight.Point(0f, LampPlaces[i].station, Rig.HoldFloor + Rig.HoldHeight - .20f));
                lamp.type = LightType.Point;
                lamp.range = LampRange;
                if (beam) lamp.cullingMask = beam.cullingMask;
                lamp.color = new Color(1f, .93f, .80f);
                lamp.shadows = LightShadows.None;
                lamp.enabled = false;
                lamps[i] = lamp;
            }
        }
        // Four times a second. Lit while a camera is near and the hold can be seen: ramp open, or the player's own aircraft with its hold camera.
        void Light()
        {
            float dark = Weathering.DarkNow;
            bool on = false;
            if (!aircraft.disabled && (door.Amount > .02f || nose && nose.Open > .02f || GameManager.IsLocalAircraft(aircraft)))
            {
                var view = SceneSingleton<CameraStateManager>.i;
                on = view && (view.transform.position - aircraft.transform.position).sqrMagnitude < LampSight * LampSight;
            }
            for (int i = 0; i < lamps.Length; i++)
            {
                if (!lamps[i]) continue;
                bool lit = on && lampOwners[i] && !lampOwners[i].IsDetached();
                if (lit) lamps[i].intensity = lampLevel * Mathf.Lerp(LampByDay, LampByNight, dark);
                if (lamps[i].enabled != lit) lamps[i].enabled = lit;
            }
        }
    }
}
