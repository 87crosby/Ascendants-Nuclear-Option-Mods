// PB264UiStores: read-only stores/door helpers shared by the station boxes and the hardpoint diagram.
//
// Native facts (rt-work/il):
//   * Weapon.GetAmmoTotal() is the remaining stock of one weapon object: MountedCargo / MountedMissile 1 until fired then 0
//     (the object is also deactivated), MissileLauncher ammo + reloading, Gun ammo including magazines. GetFullAmmo() is the
//     capacity (base 1, launcher maxAmmo, gun magazines). Both public virtual.
//   * WeaponStation fires Weapons[weaponIndex] next; weaponIndex is private (read through PB264Reflect; when missing, the
//     whole selected station is highlighted instead of only the next store).
//   * Hardpoint.GetCargoDoor() returns bayDoors[0] (public). A BayDoor is enabled while not fully closed and keeps its 0..1
//     travel in the protected field openAmount (reflection, optional). The PB-264 bay has 4 BayDoor leaves and no CargoRamp
//     (r5 m-3: the forked ramp branch was removed).
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PB264Runtime
{
    internal enum PB264DoorState { None, Closed, Moving, Open, Lost }

    internal static class PB264UiStores
    {
        static readonly AccessTools.FieldRef<WeaponStation, int> StationWeaponIndex = PB264Reflect.Field<WeaponStation, int>("weaponIndex");
        static readonly AccessTools.FieldRef<BayDoor, float> DoorOpenAmount = PB264Reflect.Field<BayDoor, float>("openAmount");

        public static bool HasNextWeaponIndex => StationWeaponIndex != null;

        /// <summary>The store the station launches next, or null (unknown / empty).</summary>
        public static Weapon NextWeapon(WeaponStation station)
        {
            if (station?.Weapons == null || StationWeaponIndex == null) return null;
            int i = StationWeaponIndex(station);
            if (i < 0 || i >= station.Weapons.Count) return null;
            var w = station.Weapons[i];
            return w != null ? w : null;
        }

        /// <summary>The currently selected station of the aircraft (null when none).</summary>
        public static WeaponStation Selected(Aircraft aircraft)
        {
            var wm = aircraft != null ? aircraft.weaponManager : null;
            return wm != null ? wm.currentWeaponStation : null;
        }

        /// <summary>Sum of remaining stock and capacity over <paramref name="weapons"/> (fired items included as 0).</summary>
        public static void Count(List<Weapon> weapons, out int remaining, out int capacity)
        {
            remaining = 0; capacity = 0;
            for (int i = 0; i < weapons.Count; i++)
            {
                var w = weapons[i];
                if (w == null) continue;
                remaining += Mathf.Max(0, w.GetAmmoTotal());
                capacity += Mathf.Max(1, w.GetFullAmmo());
            }
        }

        /// <summary>First bay door of the given sets' hardpoints (install/loadout time).</summary>
        public static BayDoor FindDoor(PB264Stations stations, int[] sets)
        {
            if (stations == null || sets == null) return null;
            for (int s = 0; s < sets.Length; s++)
            {
                var set = stations.GetSet(sets[s]);
                if (set?.hardpoints == null) continue;
                for (int h = 0; h < set.hardpoints.Count; h++)
                {
                    var hp = set.hardpoints[h];
                    if (hp?.bayDoors == null || hp.bayDoors.Length == 0) continue;
                    var d = hp.GetCargoDoor();
                    if (d != null) return d;
                }
            }
            return null;
        }

        public static PB264DoorState ReadDoor(BayDoor door, bool hadDoor)
        {
            if (!hadDoor) return PB264DoorState.None;
            if (door == null) return PB264DoorState.Lost;          // destroyed (door part detached)
            if (!door.enabled) return PB264DoorState.Closed;
            if (DoorOpenAmount == null) return PB264DoorState.Open;
            return DoorOpenAmount(door) >= PB264Config.HudUi.DoorOpenFraction ? PB264DoorState.Open : PB264DoorState.Moving;
        }

        public static string DoorText(PB264DoorState s)
        {
            switch (s)
            {
                case PB264DoorState.Closed: return PB264Config.HudUi.DoorsClosedText;
                case PB264DoorState.Moving: return PB264Config.HudUi.DoorsMovingText;
                case PB264DoorState.Open: return PB264Config.HudUi.DoorsOpenText;
                case PB264DoorState.Lost: return PB264Config.HudUi.DoorsLostText;
                default: return string.Empty;
            }
        }

        public static Color DoorColor(PB264DoorState s)
        {
            switch (s)
            {
                case PB264DoorState.Open:
                case PB264DoorState.Moving: return PB264UiKit.Warning;
                case PB264DoorState.Lost: return PB264UiKit.Alert;
                default: return PB264UiKit.AllClear;
            }
        }

        public static bool Contains(int[] sets, int set)
        {
            if (sets == null) return false;
            for (int i = 0; i < sets.Length; i++) if (sets[i] == set) return true;
            return false;
        }
    }
}
