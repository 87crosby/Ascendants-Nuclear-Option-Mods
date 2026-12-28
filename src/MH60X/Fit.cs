using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace MH60X
{
    // Two pylons on each stub wing, a gun in each gunner's window, the cabin and the
    // belly hook. The stores on the pylons are existing game or Armory entries, so
    // saves and mission restrictions resolve normally.
    internal static class Fit
    {
        // Every pair of inner and outer store clears. The double racks AGM2_6Pod,
        // AGM_heavyx2 and ARMORY_EAST_GREBE are too wide for that.
        // Source/QA/stores_fit.py reads these lists.
        internal static readonly string[] InnerStock = { "Gunpod_25mm_flex", "Gunpod12.7mm", "RocketPod1_triple", "Rocket2_4Pod", "AGM1_quad", "ATGM1_quad",
            "AGM_heavy_single", "ECMPod1" };
        internal static readonly string[] OuterStock = { "Gunpod12.7mm", "RocketPod1_single", "Rocket2_4Pod", "AGM1_quad", "ATGM1_quad", "IRMS1_double", "AAM1_single", "ECMPod1" };
        internal static readonly string[] WindowStock = { Payloads.WindowGun };
        internal static readonly string[] CabinStock = { Payloads.Squad };
        internal static readonly string[] HookStock = { "CargoHook" };

        // Armory equivalents of the stores that the armed UH-60 carries.
        const string Rockets = "KA52_B8V20_S8";              // 70 mm Hydra pod: unguided rocket pod
        const string AntiTank = "ARMORY_NORTH_SPINDLE";      // AGM-114 Hellfire rack
        const string LaserGuided = "ARMORY_NORTH_WHORL";     // laser-homing Hellfire
        const string MultiSeeker = "ARMORY_NORTH_BELLTHORN"; // AGM-179 JAGM
        const string AirToAir = "ARMORY_NORTH_MIDGE";        // Stinger pair
        const string StandOff = "ARMORY_NORTH_LODESTAR";     // long-range precision missile
        static readonly string[] InnerArmory = { Rockets, AntiTank, LaserGuided, MultiSeeker, StandOff };
        static readonly string[] OuterArmory = { AntiTank, LaserGuided, MultiSeeker, AirToAir, StandOff, Rockets };

        // Order of the hardpoint sets: inner, outer, windows, cabin, hook.
        const int Sets = 5;

        static StandardLoadout Row(string title, float fuel, bool computer, params WeaponMount[] choice) => new StandardLoadout
            { Name = title, FuelRatio = fuel, disabled = !computer || choice.Take(2).All(m => !m), loadout = Carry(choice) };

        // Game 0.35 stores a load as mounts, each a weapon or a cargo load.
        static Loadout Carry(IEnumerable<WeaponMount> choice) => new Loadout(choice.Select(Loadout.Mount.FromWeaponMountSafe).ToList());

        // The game draws a computer pilot's load among the enabled rows, so rows without pylon weapons stay disabled.
        // The default is the armed load a new player sees and a mission uses when it saved none.
        static void Default(AircraftParameters ap, StandardLoadout row)
        {
            ap.DefaultPlayerLoadout = Carry(row == null ? Enumerable.Repeat<WeaponMount>(null, Sets) : row.loadout.mounts.Select(m => m.WeaponMount));
            if (row != null) ap.DefaultFuelLevel = row.FuelRatio;
        }

        internal static void Presets(AircraftDefinition def, Func<string,WeaponMount> find)
        {
            var rows = new List<StandardLoadout> { Row("Ferry",1f,false,null,null,null,null,null), Row("Clean",.60f,false,null,null,null,null,null) };
            void Add(string title, float fuel, params string[] keys)
            {
                var mounts = keys.Select(k => k == null ? null : find(k)).ToArray();
                if (keys.Where((k,i) => k != null && !mounts[i]).Any()) return;
                rows.Add(Row(title,fuel,true,mounts));
            }
            Add("Air Assault",.60f,null,null,Payloads.WindowGun,Payloads.Squad,null);
            Add("Sling Lift",.55f,null,null,null,null,"CargoHook");
            Add("Light Attack",.60f,"RocketPod1_triple","ATGM1_quad",Payloads.WindowGun,null,null);
            Add("Gun Support",.60f,"Gunpod_25mm_flex","RocketPod1_single",Payloads.WindowGun,null,null);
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
            Offer(sets[0],InnerArmory);
            Offer(sets[1],OuterArmory);
            var rows = ap.StandardLoadouts.ToList();
            void Add(string title, float fuel, string inner, string outer, string window = null)
            {
                WeaponMount a = Find(inner), b = Find(outer), c = window == null ? null : Find(window);
                if (!a || !b || rows.Any(r => r.Name == title)) return;
                rows.Add(Row(title,fuel,true,a,b,c,null,null));
            }
            Add("Direct Action",.60f,Rockets,AntiTank,Payloads.WindowGun);
            Add("Anti-Armor",.60f,AntiTank,AntiTank);
            Add("Armed Escort",.65f,"Gunpod_25mm_flex",AirToAir,Payloads.WindowGun);
            Add("Hunter",.60f,MultiSeeker,AirToAir);
            Add("Stand-Off",.60f,StandOff,AirToAir);
            Add("Rocket Assault",.55f,Rockets,Rockets,Payloads.WindowGun);
            ap.StandardLoadouts = rows.ToArray();
            var first = rows.FirstOrDefault(r => r.Name == "Direct Action");
            if (first != null) Default(ap,first);
            var wanted = InnerArmory.Union(OuterArmory).ToArray();
            Debug.Log($"MH60X stores: {wanted.Count(k => Find(k))}/{wanted.Length} Armory mounts, {rows.Count(r => !r.disabled)} armed presets: "
                + string.Join(", ",rows.Where(r => !r.disabled).Select(r => r.Name)));
        }
    }
}
