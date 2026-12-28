// PALA36UiStores: read-only stores/door helpers shared by the station boxes and the hardpoint diagram.
//
// Native facts (rt-work/il):
//   * Weapon.GetAmmoTotal() is the remaining stock of one weapon object: MountedCargo / MountedMissile 1 until fired then 0
//     (the object is also deactivated), MissileLauncher ammo + reloading, Gun ammo including magazines. GetFullAmmo() is the
//     capacity (base 1, launcher maxAmmo, gun magazines). Both public virtual.
//   * WeaponStation fires Weapons[weaponIndex] next; weaponIndex is private (read through PALA36Reflect; when missing, the
//     whole selected station is highlighted instead of only the next store).
//   * Hardpoint.GetCargoDoor() returns bayDoors[0] (public). CargoRamp.IsOpen() is public; the ramp disables itself once it
//     has latched closed and destroys itself when its part detaches. A plain BayDoor is enabled while not fully closed and
//     keeps its 0..1 travel in the protected field openAmount (reflection, optional).
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PALA36Runtime
{
    internal enum PALA36DoorState { None, Closed, Moving, Open, Lost }

    internal static class PALA36UiStores
    {
        static readonly AccessTools.FieldRef<WeaponStation, int> StationWeaponIndex = PALA36Reflect.Field<WeaponStation, int>("weaponIndex");
        static readonly AccessTools.FieldRef<BayDoor, float> DoorOpenAmount = PALA36Reflect.Field<BayDoor, float>("openAmount");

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
        public static BayDoor FindDoor(PALA36Stations stations, int[] sets)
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

        public static PALA36DoorState ReadDoor(BayDoor door, bool hadDoor, bool isRamp)
        {
            if (!hadDoor) return PALA36DoorState.None;
            if (door == null) return PALA36DoorState.Lost;          // destroyed (ramp part detached)
            if (isRamp)
            {
                var ramp = (CargoRamp)door;
                if (!ramp.enabled) return PALA36DoorState.Closed;   // latched
                return ramp.IsOpen() ? PALA36DoorState.Open : PALA36DoorState.Moving;
            }
            if (!door.enabled) return PALA36DoorState.Closed;
            if (DoorOpenAmount == null) return PALA36DoorState.Open;
            return DoorOpenAmount(door) >= PALA36Config.HudUi.DoorOpenFraction ? PALA36DoorState.Open : PALA36DoorState.Moving;
        }

        public static string DoorText(PALA36DoorState s, bool isRamp)
        {
            switch (s)
            {
                case PALA36DoorState.Closed: return isRamp ? PALA36Config.HudUi.RampClosedText : PALA36Config.HudUi.DoorsClosedText;
                case PALA36DoorState.Moving: return isRamp ? PALA36Config.HudUi.RampMovingText : PALA36Config.HudUi.DoorsMovingText;
                case PALA36DoorState.Open: return isRamp ? PALA36Config.HudUi.RampOpenText : PALA36Config.HudUi.DoorsOpenText;
                case PALA36DoorState.Lost: return isRamp ? PALA36Config.HudUi.RampLostText : PALA36Config.HudUi.DoorsLostText;
                default: return string.Empty;
            }
        }

        public static Color DoorColor(PALA36DoorState s)
        {
            switch (s)
            {
                case PALA36DoorState.Open:
                case PALA36DoorState.Moving: return PALA36UiKit.Warning;
                case PALA36DoorState.Lost: return PALA36UiKit.Alert;
                default: return PALA36UiKit.AllClear;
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
