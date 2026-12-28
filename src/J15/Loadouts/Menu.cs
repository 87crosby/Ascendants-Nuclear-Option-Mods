using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace J15Loadouts
{
    // Aircraft-local menu references only. Armory 2 registers East in its
    // ApplyAllOps postfix, after Blueprinter has filled the native options.
    internal static class Menu
    {
        const string Swift = "ARMORY_EAST_SWIFT", Squall = "ARMORY_EAST_SQUALL",
            Vega = "ARMORY_EAST_VEGA", Heron = "ARMORY_EAST_HERON",
            Cormorant = "ARMORY_EAST_CORMORANT", Ibis = "ARMORY_EAST_IBIS",
            Pearl = "ARMORY_EAST_PEARL", Lotus = "ARMORY_EAST_LOTUS",
            Kite = "J35_Kite_single", Torrent = "J35_Torrent_single";
        static readonly string[] Light = { Swift, Kite };
        static readonly string[] Air = { Squall, Vega, Torrent };
        static readonly string[] Multi = { Squall, Vega, Torrent, Heron, Cormorant, Ibis, Pearl, Lotus };
        static readonly string[][] Rows = {
            Array.Empty<string>(), Array.Empty<string>(), Air, Multi, Multi, Air, Light
        };
        internal static ManualLogSource Log;

        internal static void Install(Harmony harmony, ManualLogSource logger)
        {
            Log = logger;
            var runner = AccessTools.TypeByName("Blueprinter.PatchRunner");
            var apply = runner == null ? null : AccessTools.Method(runner, "ApplyAllOps");
            if (apply != null)
            {
                var hook = new HarmonyMethod(typeof(Menu), nameof(AfterOps)) {
                    after = new[] { "local.armory" }, priority = Priority.Last
                };
                harmony.Patch(apply, postfix: hook);
            }
            else Log.LogWarning("J15 catalog unavailable. Keeping the bundled preset.");
            PresetPicker.Install(harmony);
        }

        static void AfterOps()
        {
            try
            {
                if (Encyclopedia.Lookup == null ||
                    !Encyclopedia.Lookup.TryGetValue("J15", out var unit) ||
                    !(unit is AircraftDefinition def) || !def.unitPrefab) return;
                var manager = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                if (!manager || !def.aircraftParameters || Encyclopedia.WeaponLookup == null) return;
                Log.LogInfo(Attach(def.aircraftParameters, manager.hardpointSets, Encyclopedia.WeaponLookup));
            }
            catch (Exception e) { Log.LogError("J15 catalog unavailable. " + e); }
        }

        internal static string Attach(AircraftParameters p, HardpointSet[] sets,
            Dictionary<string, WeaponMount> catalog)
        {
            var fallback = p.StandardLoadouts.FirstOrDefault(s => s?.Name == "Native Patrol");
            if (sets == null || sets.Length != Rows.Length || sets.Any(s => s?.weaponOptions == null) ||
                fallback?.loadout?.mounts?.Count != Rows.Length)
                throw new InvalidOperationException("Unexpected J15 aircraft menu.");

            var found = new HashSet<string>();
            for (int i = 0; i < Rows.Length; ++i)
            {
                var options = sets[i].weaponOptions;
                foreach (var id in Rows[i])
                {
                    if (!catalog.TryGetValue(id, out var row) || !row || row.jsonKey != id) continue;
                    if (!options.Contains(row)) options.Add(row);
                    found.Add(id);
                }
            }

            // Resolve complete presets only and preserve the bundled ones.
            // No empty placeholder presets if Armory is absent or incomplete.
            var presets = new List<StandardLoadout>();
            void Offer(string name, string inner, string middle, string tip)
            {
                if (!found.Contains(inner) || !found.Contains(middle) || !found.Contains(tip)) return;
                var row = new WeaponMount[] {
                    fallback.loadout.mounts[0].WeaponMount, null, null, catalog[inner], catalog[middle], null, catalog[tip]
                };
                for (int i = 0; i < sets.Length; ++i)
                    if (row[i] && !sets[i].weaponOptions.Contains(row[i])) return;    // 0.35 offers "Empty" for every set by itself
                var choice = Game035.Row(row);
                presets.Add(new StandardLoadout {
                    Name = name, FuelRatio = p.DefaultFuelLevel, loadout = choice
                });
            }
            Offer("Fleet Patrol", Squall, Squall, Swift);
            Offer("Escort", Torrent, Torrent, Kite);
            Offer("Maritime", Cormorant, Squall, Swift);
            Offer("Multirole", Heron, Vega, Swift);
            var names = new HashSet<string>(presets.Select(s => s.Name));
            presets.AddRange(p.StandardLoadouts.Where(s => s != null && !names.Contains(s.Name)));
            p.StandardLoadouts = presets.ToArray();
            p.DefaultPlayerLoadout = Game035.Row(presets[0].loadout.Weapons());
            return "J15 catalog: " + found.Count + " Armory entries, " + names.Count +
                " Armory presets, default " + presets[0].Name + ".";
        }
    }
}
