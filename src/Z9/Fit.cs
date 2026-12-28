using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Z9
{
    // One pylon at the end of each beam, as on the real aircraft, and the belly hook. Each side is chosen on its own, so
    // rockets can fly with missiles. Every weapon is an existing game or Armory entry, so saves and mission restrictions
    // resolve normally.
    internal static class Fit
    {
        // Source/QA/stores_fit.py reads these lists and measures every store against the hull, the wheels and the ground.
        // The stock AGM1_quad rail is left out: its lower rounds hang 0.28 m above the ground.
        internal static readonly string[] PylonStock = { "ATGM1_quad", "RocketPod1_single", "RocketPod1_triple", "Rocket2_4Pod",
            "Gunpod12.7mm", "Gunpod_25mm_flex", "IRMS1_double" };
        internal static readonly string[] HookStock = { "CargoHook" };

        // Closest Armory equivalents of the stores seen on the Z-9WA.
        const string Tubes = "ARMORY_NORTH_SPINDLE";         // HJ-8: command-guided missiles in launch tubes
        const string Laser = "ARMORY_NORTH_WHORL";           // AKD-9 and AKD-10: laser-guided missiles
        const string Rockets = "KA52_B8V20_S8";              // 57 and 90 mm rocket pods
        const string GuidedRockets = "MI28_Ember_pod";
        const string AirToAir = "ARMORY_NORTH_MIDGE";        // TY-90 pair
        const string AirToAirAlt = "MI28_Swift_pair";
        static readonly string[] PylonArmory = { Tubes, Laser, Rockets, GuidedRockets, AirToAir, AirToAirAlt };

        static StandardLoadout Row(string title, float fuel, params WeaponMount[] choice) => new StandardLoadout
            { Name = title, FuelRatio = fuel, disabled = choice.All(m => !m || m.slingloadHook), loadout = Carry(choice) };

        // Game 0.35 stores a load as mounts, each a weapon or a cargo load.
        static Loadout Carry(IEnumerable<WeaponMount> choice) => new Loadout(choice.Select(Loadout.Mount.FromWeaponMountSafe).ToList());

        // The game draws a computer pilot's load among the enabled rows, so rows without a weapon stay disabled.
        // The default is the armed load a new player sees and a mission uses when it saved none.
        static void Default(AircraftParameters ap, StandardLoadout row)
        {
            ap.DefaultPlayerLoadout = Carry(row == null ? Enumerable.Repeat<WeaponMount>(null, 3) : row.loadout.mounts.Select(m => m.WeaponMount));
            if (row != null) ap.DefaultFuelLevel = row.FuelRatio;
        }

        internal static void Presets(AircraftDefinition def, Func<string,WeaponMount> find)
        {
            var rows = new List<StandardLoadout> { Row("Ferry",1f,null,null,null), Row("Clean",.60f,null,null,null) };
            void Add(string title, float fuel, string left, string right, string hook)
            {
                WeaponMount a = left == null ? null : find(left), b = right == null ? null : find(right), c = hook == null ? null : find(hook);
                if (left != null && !a || right != null && !b || hook != null && !c) return;
                rows.Add(Row(title,fuel,a,b,c));
            }
            Add("Sling Lift",.45f,null,null,"CargoHook");
            Add("Light Attack",.60f,"ATGM1_quad","ATGM1_quad",null);
            Add("Gun Support",.60f,"Gunpod12.7mm","RocketPod1_single",null);
            var ap = def.aircraftParameters;
            ap.StandardLoadouts = rows.ToArray();
            Default(ap,rows.FirstOrDefault(r => !r.disabled));
        }

        // Runs after the Armory has registered its rows. Safe to repeat, and a
        // missing Armory leaves the stock selection as it was.
        internal static void Armory(Encyclopedia book, AircraftDefinition def)
        {
            var ap = def.aircraftParameters;
            var sets = def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            WeaponMount Find(string key) => book.weaponMounts.FirstOrDefault(m => m && m.jsonKey == key && m.prefab && m.IsAllowed(false));
            void Offer(HardpointSet set, string[] keys)
            {
                foreach (var mount in keys.Select(Find))
                    if (mount && !set.weaponOptions.Contains(mount)) set.weaponOptions.Add(mount);
            }
            Offer(sets[0],PylonArmory);
            Offer(sets[1],PylonArmory);
            var rows = ap.StandardLoadouts.ToList();
            void Add(string title, float fuel, string left, string right)
            {
                WeaponMount a = Find(left), b = Find(right);
                if (!a || !b || rows.Any(r => r.Name == title)) return;
                rows.Add(Row(title,fuel,a,b,null));
            }
            Add("Assault",.60f,Rockets,Laser);
            Add("Anti-Tank",.55f,Laser,Laser);
            Add("Tube Missiles",.45f,Tubes,Tubes);
            Add("Rocket Attack",.55f,Rockets,Rockets);
            Add("Guided Rockets",.55f,GuidedRockets,GuidedRockets);
            Add("Air Escort",.75f,AirToAir,AirToAir);
            ap.StandardLoadouts = rows.ToArray();
            var first = rows.FirstOrDefault(r => r.Name == "Assault");
            if (first != null) Default(ap,first);
            var wanted = PylonArmory;
            Debug.Log($"Z9 stores: {wanted.Count(k => Find(k))}/{wanted.Length} Armory mounts, {rows.Count(r => !r.disabled)} armed presets: "
                + string.Join(", ",rows.Where(r => !r.disabled).Select(r => r.Name)));
        }
    }
}
