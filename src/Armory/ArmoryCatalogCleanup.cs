using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace ArmoryRuntime
{
    // The original bundle still provides the old rows while Blueprinter restores
    // its tables. Retire only those two rows once their replacements exist.
    internal static class ArmoryCatalogCleanup
    {
        const string OldWhorl = "KA52_Vikhr_APU6", OldMidge = "KA52_IglaV_dual";

        static string Replacement(string key) => key switch
        {
            OldWhorl => ArmoryNorth.KeyWhorl,
            OldMidge => ArmoryNorth.KeyMidge,
            _ => null
        };

        // Resolve old mission data on read. Leave the on-disk save alone and
        // defer every other entry to the game, including empty selections.
        internal static bool ReadLegacy(SavedWeaponMount __instance, HardpointSet __0, ref Loadout.Mount __result)
        {
            string key = Replacement(__instance.Key);
            if (key == null || __0?.weaponOptions == null) return true;
            foreach (var row in __0.weaponOptions)
            {
                if (row?.jsonKey != key) continue;
                __result = Loadout.Mount.FromWeaponMountSafe(row);
                return false;
            }
            return true;
        }

        internal static void Apply(Encyclopedia book, Harmony harmony, Action<string> log)
        {
            var rows = Encyclopedia.WeaponLookup;
            var units = Encyclopedia.Lookup;
            if (!rows.ContainsKey(OldWhorl) && !rows.ContainsKey(OldMidge)) return;
            if (!rows.ContainsKey(ArmoryNorth.KeyWhorl) || !rows.ContainsKey(ArmoryNorth.KeyMidge) ||
                !units.ContainsKey(ArmoryNorth.UnitWhorl) || !units.ContainsKey(ArmoryNorth.UnitMidge))
            {
                log("Keeping legacy entries because North did not finish loading.");
                return;
            }
            var read = AccessTools.Method(typeof(SavedWeaponMount), "GetWeaponMount", new[] { typeof(HardpointSet) });
            harmony.Patch(read, prefix: new HarmonyMethod(typeof(ArmoryCatalogCleanup), nameof(ReadLegacy)));

            int selections = 0;
            // Check the registered aircraft as well as the base list. Third-party
            // aircraft can add a reference without supplying a preset table.
            foreach (var unit in units.Values)
            {
                if (!(unit is AircraftDefinition aircraft) || !aircraft.unitPrefab) continue;
                var manager = aircraft.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                selections += Migrate(manager?.hardpointSets, aircraft.aircraftParameters, rows);
                if (aircraft.jsonKey == "KA52" && !string.IsNullOrEmpty(aircraft.description))
                    aircraft.description = aircraft.description
                        .Replace("Vikhr-1 ATGMs", "AGM-127 Whorl")
                        .Replace("Igla-V air-to-air missiles", "IRM-S1V Midge");
            }

            Retire(book, rows, units);
            log("Removed two legacy Ka-52 variants. Updated " + selections + " option and preset references.");
        }

        internal static int Migrate(HardpointSet[] sets, AircraftParameters parameters, Dictionary<string, WeaponMount> rows)
        {
            int changed = 0;
            if (sets != null)
                foreach (var set in sets) changed += Replace(set?.weaponOptions, rows);
            if (parameters?.StandardLoadouts != null)
                foreach (var preset in parameters.StandardLoadouts) changed += Replace(preset?.loadout, rows);
            changed += Replace(parameters?.DefaultPlayerLoadout, rows);
            return changed;
        }

        static int Replace(Loadout load, Dictionary<string, WeaponMount> rows)
        {
            if (load == null) return 0;
            int changed = 0;
            for (int i = 0; i < load.mounts.Count; i++)
            {
                string next = Replacement(load.mounts[i].WeaponMount?.jsonKey);
                if (next == null) continue;
                load.Put(i, rows[next]);
                changed++;
            }
            if (changed > 0) load.DebugCopyRuntimeToInspector();
            return changed;
        }

        static int Replace(List<WeaponMount> list, Dictionary<string, WeaponMount> rows)
        {
            if (list == null) return 0;
            int changed = 0;
            for (int i = list.Count - 1; i >= 0; --i)
            {
                string next = Replacement(list[i]?.jsonKey);
                if (next == null) continue;
                if (list.Exists(item => item?.jsonKey == next)) list.RemoveAt(i);
                else list[i] = rows[next];
                changed++;
            }
            return changed;
        }

        internal static void Retire(Encyclopedia book, Dictionary<string, WeaponMount> rows, Dictionary<string, UnitDefinition> units)
        {
            Remove(OldWhorl, "KA52_Vikhr", ArmoryNorth.UnitWhorl);
            Remove(OldMidge, "KA52_IglaV", ArmoryNorth.UnitMidge);

            void Remove(string oldRow, string oldUnit, string newUnit)
            {
                if (rows.TryGetValue(oldRow, out var mount))
                {
                    Redirect(mount, rows[Replacement(oldRow)]);
                    book.weaponMounts.RemoveAll(x => x?.jsonKey == oldRow);
                    rows.Remove(oldRow);
                }
                if (units.TryGetValue(oldUnit, out var def))
                {
                    Redirect(def, units[newUnit]);
                    book.missiles.RemoveAll(x => x?.jsonKey == oldUnit);
                    units.Remove(oldUnit);
                }
            }

            // Numeric indices are already assigned. Preserve all unrelated indices,
            // including every later mod, and leave each new item's own index intact.
            void Redirect(INetworkDefinition oldItem, INetworkDefinition replacement)
            {
                var index = book.IndexLookup;
                for (int i = 0; i < index.Count; i++)
                    if (ReferenceEquals(index[i], oldItem)) index[i] = replacement;
            }
        }
    }
}
