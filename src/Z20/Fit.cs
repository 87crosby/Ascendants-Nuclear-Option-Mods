using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Z20
{
    // Two pylons on each stub wing and the belly hook. Every weapon is an existing
    // game or Armory entry, so saves and mission restrictions resolve normally.
    internal static class Fit
    {
        // Every pair of inner and outer store clears by at least 140 mm. The double
        // racks AGM2_6Pod, AGM_heavyx2 and ARMORY_EAST_GREBE are too wide for that.
        // Source/QA/stores_fit.py reads these lists.
        internal static readonly string[] InnerStock = { "AGM1_quad", "ATGM1_quad", "AGM_heavy_single", "RocketPod1_triple", "Rocket2_4Pod",
            "Gunpod_25mm_flex", "bomb_250_single", "bomb_500_single", "ECMPod1" };
        internal static readonly string[] OuterStock = { "AGM1_quad", "ATGM1_quad", "RocketPod1_single", "Rocket2_4Pod",
            "IRMS1_double", "AAM1_single", "bomb_250_single", "ECMPod1" };
        internal static readonly string[] HookStock = { "CargoHook" };

        // Closest Armory equivalents of the stores seen on the armed version.
        const string Rockets = "KA52_B8V20_S8";              // 19-tube rocket pod
        const string AntiTank = "ARMORY_NORTH_WHORL";        // laser-guided AKD-9 and AKD-10 racks
        const string FireForget = "ARMORY_NORTH_SPINDLE";    // imaging-seeker anti-tank rack
        const string AirToAir = "ARMORY_NORTH_MIDGE";        // TY-90 pair
        const string StandOff = "ARMORY_NORTH_LODESTAR";     // AKD-21 class
        static readonly string[] InnerArmory = { Rockets, AntiTank, FireForget, "ARMORY_NORTH_BELLTHORN", StandOff };
        static readonly string[] OuterArmory = { AntiTank, FireForget, "ARMORY_NORTH_BELLTHORN", AirToAir, StandOff, Rockets };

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
            void Add(string title, float fuel, string inner, string outer, string hook)
            {
                WeaponMount a = inner == null ? null : find(inner), b = outer == null ? null : find(outer), c = hook == null ? null : find(hook);
                if (inner != null && !a || outer != null && !b || hook != null && !c) return;
                rows.Add(Row(title,fuel,a,b,c));
            }
            Add("Sling Lift",.55f,null,null,"CargoHook");
            Add("Light Attack",.60f,"RocketPod1_triple","ATGM1_quad",null);
            Add("Gun Support",.60f,"Gunpod_25mm_flex","RocketPod1_single",null);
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
            void Add(string title, float fuel, string inner, string outer)
            {
                WeaponMount a = Find(inner), b = Find(outer);
                if (!a || !b || rows.Any(r => r.Name == title)) return;
                rows.Add(Row(title,fuel,a,b,null));
            }
            Add("Assault",.60f,Rockets,AntiTank);
            Add("Anti-Tank",.60f,AntiTank,AntiTank);
            Add("Armed Escort",.65f,Rockets,AirToAir);
            Add("Hunter",.60f,FireForget,AirToAir);
            Add("Stand-Off",.60f,StandOff,AirToAir);
            Add("Rocket Assault",.55f,Rockets,Rockets);
            ap.StandardLoadouts = rows.ToArray();
            var first = rows.FirstOrDefault(r => r.Name == "Assault");
            if (first != null) Default(ap,first);
            var wanted = InnerArmory.Union(OuterArmory).ToArray();
            Debug.Log($"Z20 stores: {wanted.Count(k => Find(k))}/{wanted.Length} Armory mounts, {rows.Count(r => !r.disabled)} armed presets: "
                + string.Join(", ",rows.Where(r => !r.disabled).Select(r => r.Name)));
        }
    }
}
