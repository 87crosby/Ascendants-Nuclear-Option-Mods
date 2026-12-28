using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace Z21
{
    // Weapon menus and presets. Every store is referenced by key and only this aircraft's own menu
    // lists are written: shared mounts, weapon data and other aircraft stay as they are.
    // Set order: 0 chin gun, 1 inner wing pair, 2 outer wing pair, 3 wing end rails.
    internal static class Stores
    {
        const string ArmoryId = "local.armory", WesternPrefix = "ARMORY_WEST_";
        const string Gun = "turret_30mmHE_750";
        const string Laser = "ARMORY_NORTH_WHORL", Optical = "MI28_Slate_pack", Eight = "ARMORY_NORTH_SPINDLE",
            Heavy = "ARMORY_NORTH_BELLTHORN", StandOff = "ARMORY_NORTH_LODESTAR",
            AirPair = "ARMORY_NORTH_MIDGE", AirPairOld = "MI28_Swift_pair", GuidedRockets = "MI28_Ember_pod", Rockets = "KA52_B8V20_S8";
        const string QuadRail = "AGM1_quad", RocketTriple = "RocketPod1_triple", RocketSingle = "RocketPod1_single",
            NativeAir = "IRMS1_single";

        // Fixed menus. Every store was measured on its real mesh: 0.70 m lie between the wing pylons,
        // 0.80 m between the outer pylon and the rail, and the cheek wall 0.46 m inboard of the inner
        // pylon (Source/QA/offline.py, gate stores). Wide pairs such as the Grebe reach 0.69 m to
        // each side and do not fit. The lower rounds of the quad rail would pass through the main
        // wheel from the inner pylon, so it hangs on the outer one only.
        static readonly string[][] Menus =
        {
            new[] { Gun },
            new[] { Laser, Optical, Eight, Heavy, StandOff, GuidedRockets, Rockets, RocketTriple, RocketSingle },
            new[] { Laser, Optical, Eight, Heavy, StandOff, GuidedRockets, Rockets, AirPair, AirPairOld, QuadRail, RocketSingle },
            new[] { AirPair, AirPairOld, NativeAir }
        };
        static readonly string[] Stock = { Gun, QuadRail, RocketTriple, RocketSingle, NativeAir };

        // First key that exists and hangs on that station wins. A row with an unresolved station is not offered at all.
        static readonly string[]
            LaserPack = { Laser, Optical, Eight, QuadRail, RocketTriple }, HeavyPack = { Heavy, Eight, Laser, QuadRail, RocketTriple },
            FarPack = { StandOff, Optical, QuadRail, RocketTriple },
            Pods = { Rockets, GuidedRockets, RocketTriple }, GuidedPods = { GuidedRockets, Rockets, RocketSingle },
            Air = { AirPair, AirPairOld, NativeAir }, Empty = { null };

        readonly struct Preset
        {
            internal readonly string Name;
            internal readonly float Fuel;
            internal readonly string[][] Wing;
            internal Preset(string name, float fuel, params string[][] wing) { Name = name; Fuel = fuel; Wing = wing; }
        }
        static readonly Preset[] Presets =
        {
            new Preset("Tank Hunter", .60f, LaserPack, LaserPack, Air),
            new Preset("Clean", .65f, Empty, Empty, Empty),
            new Preset("Heavy Anti-Armor", .55f, HeavyPack, LaserPack, Air),
            new Preset("Close Air Support", .65f, Pods, GuidedPods, Air),
            new Preset("Stand-off Strike", .75f, FarPack, FarPack, Air)
        };

        static ManualLogSource log;

        // Run last, after the content loader and Armory have registered and attached everything.
        internal static void Hook(Harmony harmony, ManualLogSource logger)
        {
            log = logger;
            var runner = AccessTools.TypeByName("Blueprinter.PatchRunner");
            var apply = runner == null ? null : AccessTools.Method(runner, "ApplyAllOps");
            if (apply == null)
            {
                log.LogInfo("Z21 stores: no Armory content loader, native stores only.");
                return;
            }
            harmony.Patch(apply, postfix: new HarmonyMethod(typeof(Stores), nameof(AfterContent))
                { after = new[] { ArmoryId }, priority = Priority.Last });
        }

        // The first argument of ApplyAllOps is the encyclopedia.
        static void AfterContent(Encyclopedia __0)
        {
            if (!Plugin.Definition) return;
            try
            {
                string source = Chainloader.PluginInfos.TryGetValue(ArmoryId, out var info)
                    ? "Armory " + info.Metadata.Version : "no Armory";
                log.LogInfo("Z21 stores: " + source + ", " + Bind(Plugin.Definition, key => Find(__0, key)));
            }
            catch (Exception ex) { log.LogError("Z21 stores unchanged, native presets stay in use. " + ex); }
        }

        // Used while the aircraft is being registered, so it also works alone.
        internal static void Native(Encyclopedia book, AircraftDefinition aircraft) =>
            Bind(aircraft, key => Stock.Contains(key) ? Find(book, key) : null);

        // The lookup is still empty while the encyclopedia loads. Fall back to its list.
        static WeaponMount Find(Encyclopedia book, string key)
        {
            if (Encyclopedia.WeaponLookup != null && Encyclopedia.WeaponLookup.TryGetValue(key, out var mount) && Usable(mount, key))
                return mount;
            return book ? book.weaponMounts.FirstOrDefault(m => Usable(m, key)) : null;
        }

        static bool Usable(WeaponMount mount, string key) =>
            mount && mount.jsonKey == key && mount.prefab && mount.info && mount.IsAllowed(false);

        // Safe to repeat. Everything is prepared first and written last, so an unexpected layout
        // or a missing gun leaves the aircraft as it was.
        static Loadout Load(IEnumerable<WeaponMount> mounts)
        {
            var load = new Loadout(mounts.Select(m => new Loadout.Mount(m)).ToList());
            // The serialized copy survives when the parameters are cloned.
            load.DebugCopyRuntimeToInspector();
            return load;
        }

        internal static string Bind(AircraftDefinition aircraft, Func<string, WeaponMount> find)
        {
            var parameters = aircraft.aircraftParameters;
            var sets = aircraft.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            if (sets == null || sets.Length != Menus.Length)
                throw new InvalidOperationException("The Z-21 has four hardpoint sets.");
            var found = new Dictionary<string, WeaponMount>();
            foreach (string key in Menus.SelectMany(m => m).Distinct())
            {
                var mount = find(key);
                if (mount) found[key] = mount;
            }
            if (!found.TryGetValue(Gun, out var gun)) throw new InvalidOperationException("Native chin gun mount not found.");

            int western = sets.Sum(s => s.weaponOptions?.Count(w => w && w.jsonKey != null &&
                w.jsonKey.StartsWith(WesternPrefix, StringComparison.Ordinal)) ?? 0);
            var menus = Menus.Select(keys => new List<WeaponMount> { null }
                .Concat(keys.Where(found.ContainsKey).Select(k => found[k])).ToList()).ToArray();

            // Each part of a load must also be in the menu of its own station.
            var ready = new List<StandardLoadout>();
            foreach (var row in Presets)
            {
                var weapons = new List<WeaponMount> { gun };
                for (int i = 0; i < row.Wing.Length; i++)
                {
                    string key = row.Wing[i].FirstOrDefault(k => k != null && found.ContainsKey(k) && Menus[i + 1].Contains(k));
                    if (key == null && row.Wing[i] != Empty) break;
                    weapons.Add(key == null ? null : found[key]);
                }
                if (weapons.Count != sets.Length) continue;
                ready.Add(new StandardLoadout
                {
                    // Computer pilots draw among the enabled rows. They must not leave unarmed.
                    Name = row.Name, FuelRatio = row.Fuel, disabled = weapons.Skip(1).All(w => !w),
                    loadout = Load(weapons)
                });
            }

            for (int i = 0; i < sets.Length; i++)
            {
                sets[i].weaponOptions = menus[i];
                // The weapon menu fails on a missing list.
                sets[i].precludingHardpointSets ??= new List<byte>();
            }
            parameters.StandardLoadouts = ready.ToArray();
            parameters.DefaultPlayerLoadout = ready.Count > 0 ? ready[0].loadout.Clone() : Load(new WeaponMount[] { gun, null, null, null });
            parameters.DefaultFuelLevel = Presets[0].Fuel;

            var armory = Menus.SelectMany(m => m).Distinct().Where(k => !Stock.Contains(k)).ToArray();
            var missing = armory.Where(k => !found.ContainsKey(k)).ToArray();
            return $"{armory.Length - missing.Length}/{armory.Length} Armory mounts, {ready.Count} presets, {western} Western rows removed" +
                (missing.Length > 0 ? ", missing " + string.Join(" ", missing) : "") + ".";
        }
    }
}
