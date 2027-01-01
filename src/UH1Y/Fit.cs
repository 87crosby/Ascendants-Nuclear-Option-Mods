using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace UH1Y
{
    // Port and starboard each have one launcher, followed by the two pintles,
    // the passenger seats and the hook. The two launchers can carry different pods.
    internal static class Fit
    {
        internal static readonly string[] RocketStock = { "RocketPod1_single" };
        internal static readonly string[] WindowStock = { Payloads.WindowGun };
        internal static readonly string[] CabinStock = { Payloads.Squad };
        internal static readonly string[] HookStock = { "CargoHook" };

        // Use the existing Armory mounts unchanged. Tracer is the APKWS analogue.
        // Ember is a high-capacity unguided pod, not an exact Hydra replica.
        const string Tracer = "ARMORY_WEST_APKWS_pod4";
        const string TracerSix = "ARMORY_WEST_APKWS_pod6";
        const string Rockets = "MI28_Ember_pod";
        internal static readonly string[] RocketArmory = { Tracer, TracerSix, Rockets };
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
            Add("Light Attack",.60f,"RocketPod1_single","RocketPod1_single",Payloads.WindowGun,null,null);
            Add("Gun Support",.60f,null,null,Payloads.WindowGun,null,null);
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
            Offer(sets[0],RocketArmory);
            Offer(sets[1],RocketArmory);
            var rows = ap.StandardLoadouts.ToList();
            void Add(string title, float fuel, string port, string starboard, string window, string cabin = null)
            {
                var keys = new[] { port, starboard, window, cabin, null };
                var mounts = keys.Select(k => k == null ? null : Find(k)).ToArray();
                if (keys.Where((k,i) => k != null && !mounts[i]).Any() || rows.Any(r => r.Name == title)) return;
                rows.Add(Row(title,fuel,true,mounts));
            }
            Add("Precision Escort",.60f,Tracer,Tracer,Payloads.WindowGun);
            Add("Armed Insertion",.60f,Tracer,Tracer,Payloads.WindowGun,Payloads.Squad);
            Add("Rocket Assault",.60f,Rockets,Rockets,Payloads.WindowGun);
            Add("Mixed Escort",.60f,Rockets,Tracer,Payloads.WindowGun);
            Add("Precision Support",.60f,TracerSix,TracerSix,Payloads.WindowGun);
            ap.StandardLoadouts = rows.ToArray();
            var first = rows.FirstOrDefault(r => r.Name == "Precision Escort") ?? rows.FirstOrDefault(r => r.Name == "Rocket Assault");
            if (first != null) Default(ap,first);
            var wanted = RocketArmory;
            Debug.Log($"UH1Y stores: {wanted.Count(k => Find(k))}/{wanted.Length} Armory mounts, {rows.Count(r => !r.disabled)} armed presets: "
                + string.Join(", ",rows.Where(r => !r.disabled).Select(r => r.Name)));
        }
    }
}
