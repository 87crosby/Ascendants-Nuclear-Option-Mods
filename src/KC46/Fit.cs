using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace KC46
{
    /// <summary>
    /// The tanker carries no weapons (L5): no hardpoint set, no weapon station. The native code accepts that as long as nothing
    /// is null: the menu, WeaponManager and Aircraft start from DefaultPlayerLoadout, the AI and the hangar draw one of
    /// StandardLoadouts and take its fuel, and CombatHUD has a display of its own for an aircraft without a station.
    /// Radar and flare dispenser of the donor stay as they are.
    /// </summary>
    internal static class Fit
    {
        // Fuel presets, share of full tanks. The first is the default of the menu and the load of a called tanker.
        static readonly (string name, float fuel)[] Presets = {
            ("Tanker track", .60f),
            ("Short track",  .40f),
            ("Long track",   .80f),
            ("Full tanks",  1.00f),
        };

        internal static void Configure(Aircraft a)
        {
            var arms = a.weaponManager;
            arms.hardpointSets = Array.Empty<HardpointSet>();
            a.weaponStations.Clear();
            // The eight bay doors of the donor would answer to no hardpoint and turn invisible metal.
            var doors = a.GetComponentsInChildren<BayDoor>(true);
            foreach (var door in doors) UnityEngine.Object.DestroyImmediate(door);
            // Weapons and turrets register through a hardpoint or by themselves. None may stay on a tanker.
            var guns = a.GetComponentsInChildren<Weapon>(true).Cast<Component>().Concat(a.GetComponentsInChildren<Turret>(true)).ToArray();
            foreach (var gun in guns) UnityEngine.Object.DestroyImmediate(gun);
            Rigging.Log("unarmed: removed " + doors.Length + " bay doors and " + guns.Length + " built-in weapons of the donor");

            var ap = a.definition.aircraftParameters;
            ap.StandardLoadouts = Presets.Select(p => new StandardLoadout { Name = p.name, FuelRatio = p.fuel, loadout = Empty() }).ToArray();
            ap.DefaultPlayerLoadout = Empty();
            a.loadout = Empty();
        }
        static Loadout Empty() => new Loadout(new List<Loadout.Mount>());
    }
}
