// MC36UiStores: read-only stores/door helpers shared by the station boxes and the hardpoint diagram.
//
// Native facts (rt-work/il):
//   * Weapon.GetAmmoTotal() is the remaining stock of one weapon object: MountedCargo / MountedMissile 1 until fired then 0
//     (the object is also deactivated), MissileLauncher ammo + reloading, Gun ammo including magazines. GetFullAmmo() is the
//     capacity (base 1, launcher maxAmmo, gun magazines). Both public virtual.
//   * WeaponStation fires Weapons[weaponIndex] next; weaponIndex is private (read through MC36Reflect; when missing, the
//     whole selected station is highlighted instead of only the next store).
//   * Hardpoint.GetCargoDoor() returns bayDoors[0] (public). CargoRamp.IsOpen() is public; the ramp disables itself once it
//     has latched closed and destroys itself when its part detaches. A plain BayDoor is enabled while not fully closed and
//     keeps its 0..1 travel in the protected field openAmount (reflection, optional).
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MC36Runtime
{
    internal enum MC36DoorState { None, Closed, Moving, Open, Lost }

    internal static class MC36UiStores
    {
        static readonly AccessTools.FieldRef<WeaponStation, int> StationWeaponIndex = MC36Reflect.Field<WeaponStation, int>("weaponIndex");
        static readonly AccessTools.FieldRef<BayDoor, float> DoorOpenAmount = MC36Reflect.Field<BayDoor, float>("openAmount");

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

        /// <summary>First bay door / ramp of the given sets' hardpoints (install/loadout time).</summary>
        public static BayDoor FindDoor(MC36Stations stations, int[] sets)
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

        public static MC36DoorState ReadDoor(BayDoor door, bool hadDoor, bool isRamp)
        {
            if (!hadDoor) return MC36DoorState.None;
            if (door == null) return MC36DoorState.Lost;          // destroyed (ramp part detached)
            if (isRamp)
            {
                var ramp = (CargoRamp)door;
                if (!ramp.enabled) return MC36DoorState.Closed;   // latched
                return ramp.IsOpen() ? MC36DoorState.Open : MC36DoorState.Moving;
            }
            if (!door.enabled) return MC36DoorState.Closed;
            if (DoorOpenAmount == null) return MC36DoorState.Open;
            return DoorOpenAmount(door) >= MC36Config.HudUi.DoorOpenFraction ? MC36DoorState.Open : MC36DoorState.Moving;
        }

        public static string DoorText(MC36DoorState s, bool isRamp)
        {
            switch (s)
            {
                case MC36DoorState.Closed: return isRamp ? MC36Config.HudUi.RampClosedText : MC36Config.HudUi.DoorsClosedText;
                case MC36DoorState.Moving: return isRamp ? MC36Config.HudUi.RampMovingText : MC36Config.HudUi.DoorsMovingText;
                case MC36DoorState.Open: return isRamp ? MC36Config.HudUi.RampOpenText : MC36Config.HudUi.DoorsOpenText;
                case MC36DoorState.Lost: return isRamp ? MC36Config.HudUi.RampLostText : MC36Config.HudUi.DoorsLostText;
                default: return string.Empty;
            }
        }

        public static Color DoorColor(MC36DoorState s)
        {
            switch (s)
            {
                case MC36DoorState.Open:
                case MC36DoorState.Moving: return MC36UiKit.Warning;
                case MC36DoorState.Lost: return MC36UiKit.Alert;
                default: return MC36UiKit.AllClear;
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
