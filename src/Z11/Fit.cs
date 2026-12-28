using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace Z11
{
    // Two pylons on the outrigger beam each side. Every weapon is an existing
    // game or Armory entry, so saves and mission restrictions resolve normally.
    internal static class Fit
    {
        // The pylons are 0.55 m apart and the airframe is light: at most 350 kg inboard and 200 kg outboard,
        // and only stores that clear each other. Source/QA/stores_fit.py reads these lists.
        internal static readonly string[] InnerStock = { "ATGM1_quad", "AGM1_double_line", "RocketPod1_single", "gunpod_20mm",
            "Gunpod12.7mm", "bomb_125_single", "bomb_250_single" };
        internal static readonly string[] OuterStock = { "ATGM1_quad", "AGM1_double_line", "RocketPod1_single", "Gunpod12.7mm",
            "IRMS1_double", "bomb_125_single", "bomb_glide1_single" };

        // Closest Armory equivalents of the stores seen on the armed version.
        const string Rockets = "KA52_B8V20_S8";              // 57 mm rocket pod
        const string AntiTank = "ARMORY_NORTH_WHORL";        // laser-guided HJ-10 class rack
        const string Light = "ARMORY_NORTH_BELLTHORN";       // TL-2, BA-7 and AG-300/M class pair
        const string StandOff = "ARMORY_NORTH_LODESTAR";     // CM-502KG
        const string AirToAir = "ARMORY_NORTH_MIDGE";        // TY-90 pair
        static readonly string[] InnerArmory = { AntiTank, Rockets, Light, StandOff };
        static readonly string[] OuterArmory = { Light, StandOff, AirToAir };

        static StandardLoadout Row(string title, float fuel, params WeaponMount[] choice) => new StandardLoadout
            { Name = title, FuelRatio = fuel, disabled = choice.All(m => !m), loadout = Carry(choice) };

        // Game 0.35 stores a load as mounts, each a weapon or a cargo load.
        static Loadout Carry(IEnumerable<WeaponMount> choice) => new Loadout(choice.Select(Loadout.Mount.FromWeaponMountSafe).ToList());

        // The game draws a computer pilot's load among the enabled rows, so rows without a weapon stay disabled.
        // The default is the armed load a new player sees and a mission uses when it saved none.
        static void Default(AircraftParameters ap, StandardLoadout row)
        {
            ap.DefaultPlayerLoadout = Carry(row == null ? Enumerable.Repeat<WeaponMount>(null, 2) : row.loadout.mounts.Select(m => m.WeaponMount));
            if (row != null) ap.DefaultFuelLevel = row.FuelRatio;
        }

        internal static void Presets(AircraftDefinition def, Func<string,WeaponMount> find)
        {
            var rows = new List<StandardLoadout> { Row("Ferry",1f,null,null), Row("Clean",.60f,null,null) };
            void Add(string title, float fuel, string inner, string outer)
            {
                WeaponMount a = find(inner), b = find(outer);
                if (a && b) rows.Add(Row(title,fuel,a,b));
            }
            Add("Light Attack",.60f,"RocketPod1_single","ATGM1_quad");
            Add("Gun Support",.60f,"gunpod_20mm","RocketPod1_single");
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
                rows.Add(Row(title,fuel,a,b));
            }
            Add("Anti-Tank",.55f,AntiTank,AirToAir);
            Add("Assault",.50f,Rockets,Light);
            Add("Armed Escort",.60f,"gunpod_20mm",AirToAir);
            Add("Hunter",.55f,Light,Light);
            Add("Stand-Off",.55f,StandOff,Light);
            Add("Rocket Support",.55f,Rockets,AirToAir);
            ap.StandardLoadouts = rows.ToArray();
            var first = rows.FirstOrDefault(r => r.Name == "Anti-Tank");
            if (first != null) Default(ap,first);
            var wanted = InnerArmory.Union(OuterArmory).ToArray();
            Debug.Log($"Z11 stores: {wanted.Count(k => Find(k))}/{wanted.Length} Armory mounts, {rows.Count(r => !r.disabled)} armed presets: "
                + string.Join(", ",rows.Where(r => !r.disabled).Select(r => r.Name)));
        }
    }
}
