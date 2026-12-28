using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace MIG35Loadouts
{
    // The shared assets belong to Armory. Only the aircraft-local option lists
    // and presets are modified here, after Blueprinter has run its operations.
    internal static class Menu
    {
        const string Cannon = "SU35_GSh301_internal", Fang = "SU35_R74_single",
            Glaive = "SU35_R771_single", GlaiveM = "SU35_R77M_single",
            Glide = "SU34_GK500_single", Bodkin = "SU34_ARMB_single",
            Gaff = "SU34_ASCM_single", Chisel = "SU34_TSCM_single";
        static readonly string[] Air = { Fang, Glaive, GlaiveM };
        static readonly string[][] Rows = {
            new[] { Cannon }, new[] { Glide },
            new[] { Fang, Glaive, GlaiveM, Glide, Bodkin, Gaff, Chisel },
            new[] { Fang, Glaive, GlaiveM, Glide, Bodkin }, Air, new[] { Fang }
        };
        static readonly Dictionary<string, string[]> Presets = new Dictionary<string, string[]> {
            { "Air Patrol",  new[] { Cannon, null, Glaive,  Glaive,  null,    Fang } },
            { "Escort",      new[] { Cannon, null, GlaiveM, GlaiveM, GlaiveM, Fang } },
            { "Multirole",   new[] { Cannon, null, Glide,   Glaive,  null,    Fang } },
            { "Maritime",    new[] { Cannon, null, Gaff,    null,    Glaive,  Fang } },
            { "Suppression", new[] { Cannon, null, Bodkin,  GlaiveM, null,    Fang } },
            { "Strike",      new[] { Cannon, null, Chisel,  null,    Glaive,  Fang } }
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
            else Log.LogWarning("MIG35 catalog unavailable. Keeping the bundled preset.");
            PresetPicker.Install(harmony);
        }

        static void AfterOps()
        {
            try
            {
                if (Encyclopedia.Lookup == null ||
                    !Encyclopedia.Lookup.TryGetValue("MIG35", out var unit) ||
                    !(unit is AircraftDefinition def) || !def.unitPrefab) return;
                var manager = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                if (!manager || !def.aircraftParameters || Encyclopedia.WeaponLookup == null) return;
                Log.LogInfo(Attach(def.aircraftParameters, manager.hardpointSets, Encyclopedia.WeaponLookup));
            }
            catch (Exception e) { Log.LogError("MIG35 catalog unavailable. " + e); }
        }

        internal static string Attach(AircraftParameters p, HardpointSet[] sets,
            Dictionary<string, WeaponMount> catalog)
        {
            var fallback = p.StandardLoadouts.FirstOrDefault(s => s?.Name == "Native Patrol");
            if (sets == null || sets.Length != Rows.Length || sets.Any(s => s?.weaponOptions == null) ||
                fallback?.loadout?.mounts?.Count != Rows.Length)
                throw new InvalidOperationException("Unexpected MIG35 aircraft menu.");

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
            foreach (var preset in Presets)
            {
                if (preset.Value.Length != Rows.Length || preset.Value.Any(id => id != null && !found.Contains(id))) continue;
                var row = preset.Value.Select(id => id == null ? null : catalog[id]).ToArray();
                if (row.Where((m,i) => m && !sets[i].weaponOptions.Contains(m)).Any()) continue;    // 0.35 offers "Empty" for every set by itself
                var choice = Game035.Row(row);
                presets.Add(new StandardLoadout {
                    Name = preset.Key, FuelRatio = p.DefaultFuelLevel, loadout = choice
                });
            }
            int count = presets.Count;
            presets.Add(fallback);
            presets.AddRange(p.StandardLoadouts.Where(s => s != null && s != fallback && !Presets.ContainsKey(s.Name ?? "")));
            p.StandardLoadouts = presets.ToArray();
            var selected = presets.FirstOrDefault(s => s.Name == "Air Patrol") ?? presets[0];
            p.DefaultPlayerLoadout = Game035.Row(selected.loadout.Weapons());
            return "MIG35 catalog: " + found.Count + " Armory entries, " + count +
                " Armory presets, default " + selected.Name + ".";
        }
    }
}
