using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace XB70M
{
    // High-density enclosed central weapons bay (zero external pylons to preserve Mach 3 clean delta).
    // All XB70M_BAY_* mounts are constructed from certified 3D topological packing layouts and registered
    // in Encyclopedia so saves, preview menus, and mission/warhead filters resolve cleanly.
    internal static class Fit
    {
        static readonly string[] StockCodes = {
            "PAB125", "PAB125HD", "PAB80LR", "PAB250", "PAB250LR", "CBO400", "GPO500", "GBM500LR",
            "GPO2P", "DEMO", "GPON_TAC", "GPON_STRAT", "ALMC450", "ALND4", "ASHM300", "AGM99",
            "TUSKOB", "PILEDRIVER", "PILE_NUKE", "ARAD116", "AGM68"
        };
        static readonly string[] StockCompactNukes = {
            "XB70M_BAY_GPON_TAC_X4", "XB70M_BAY_GPON_STRAT_X4", "XB70M_BAY_ALND4_X2", "XB70M_BAY_PILE_NUKE_X2"
        };

        static readonly string[] ArmoryCodes = {
            "STORMBREAKER", "GLIDEDART", "HAILSTORM", "VALKYRIE", "HAMMERHEAD", "SPECTRE",
            "SEAWRAITH", "SENTINEL", "PHANTOM", "SCRAMJET", "ARROWHEAD", "SHRIKE"
        };
        static readonly string[] ArmoryCompactNukes = {
            "XB70M_BAY_VALKYRIE_X2", "XB70M_BAY_SENTINEL_X2"
        };

        static WeaponMount FindAllowed(Encyclopedia book, string key) =>
            string.IsNullOrEmpty(key) ? null
                : book.weaponMounts.FirstOrDefault(m => m && m.jsonKey == key && m.prefab && m.IsAllowed(false));

        static void AddOption(HardpointSet set, WeaponMount mount)
        {
            if (mount && !set.weaponOptions.Contains(mount))
                set.weaponOptions.Add(mount);
        }

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var blank = AccessTools.Field(typeof(Hardpoint), "pylonOptions");
            var owner = parts["XB70M"];
            var set = new HardpointSet
            {
                name = "Internal bay",
                precludingHardpointSets = new List<byte>(),
                weaponOptions = new List<WeaponMount> { null }
            };
            var doors = new[] { "L", "R" }.Select(s => owner.transform.Find("XB70M_Bay_" + s).GetComponent<BayDoor>()).ToArray();
            var t = new GameObject("XB70M_Station_0").transform;
            t.SetParent(owner.transform, false);
            t.rotation = a.transform.rotation;
            // Exact center of the certified 1.852m x 1.816m x 8.544m clear bay cavity (s = 32.400m, h = -1.442m).
            t.position = a.transform.TransformPoint(new Vector3(0f, -1.442f, 5.1f));
            var point = new Hardpoint
            {
                part = owner,
                transform = t,
                HardpointIndex = 0,
                bayDoors = doors,
                doorOpenDuration = 2.6f,
                BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>()
            };
            blank.SetValue(point, Array.CreateInstance(blank.FieldType.GetElementType(), 0));
            set.hardpoints.Add(point);
            a.weaponManager.hardpointSets = new[] { set };

            // Populate all certified stock XB70M_BAY_* mounts.
            foreach (string code in StockCodes)
                AddOption(set, FindAllowed(book, "XB70M_BAY_" + code));
            foreach (string key in StockCompactNukes)
                AddOption(set, FindAllowed(book, key));

            var stdBay = FindAllowed(book, "XB70M_BAY_GPO500") ?? FindAllowed(book, "bomb_500_single");
            if (stdBay) AddOption(set, stdBay);

            var presets = new List<StandardLoadout>
            {
                Row("Standard", .36f, stdBay),
                Row("Ferry",    1f,   (WeaponMount)null)
            };

            void AddStock(string title, float fuel, string key)
            {
                if (presets.Any(r => r.Name == title)) return;
                var m = FindAllowed(book, key);
                if (!m) return;
                AddOption(set, m);
                presets.Add(Row(title, fuel, m));
            }

            AddStock("Max Carpet Bomb", .40f, "XB70M_BAY_PAB125");
            AddStock("Max PAB-250",     .42f, "XB70M_BAY_PAB250");
            AddStock("Max Glide",       .44f, "XB70M_BAY_PAB80LR");
            AddStock("Cluster",         .46f, "XB70M_BAY_CBO400");
            AddStock("Penetrator",      .48f, "XB70M_BAY_GPO2P");
            AddStock("Demolition",      .50f, "XB70M_BAY_DEMO");
            AddStock("Cruise",          .52f, "XB70M_BAY_ALMC450");
            AddStock("Anti-Ship",       .52f, "XB70M_BAY_ASHM300");
            AddStock("Ballistic",       .48f, "XB70M_BAY_PILEDRIVER");
            AddStock("Max Nuclear",     .46f, "XB70M_BAY_GPON_STRAT");

            var ap = a.definition.aircraftParameters;
            ap.StandardLoadouts = presets.ToArray();
            Game035.Default(ap, presets.Select(r => Game035.Row(r.loadout.Weapons().ToList())).ToList());
            a.loadout = Game035.Row(ap.DefaultPlayerLoadout.Weapons().ToList());
        }

        static StandardLoadout Row(string title, float fuel, params WeaponMount[] selection) =>
            new StandardLoadout { Name = title, FuelRatio = fuel, loadout = Game035.Row(selection.ToList()) };

        internal static void Armory(Encyclopedia book, AircraftDefinition def)
        {
            var ap = def.aircraftParameters;
            var stations = def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            var set = stations[0];
            var presets = ap.StandardLoadouts.ToList();

            foreach (string code in ArmoryCodes)
                AddOption(set, FindAllowed(book, "XB70M_BAY_" + code));
            foreach (string key in ArmoryCompactNukes)
                AddOption(set, FindAllowed(book, key));

            void Add(string title, float fuel, string code)
            {
                if (presets.Any(r => r.Name == title)) return;
                var m = FindAllowed(book, "XB70M_BAY_" + code);
                if (!m) return;
                AddOption(set, m);
                presets.Add(Row(title, fuel, m));
            }

            Add("Stand-off",       .44f, "SPECTRE");
            Add("Maritime",        .46f, "SEAWRAITH");
            Add("Decoy",           .44f, "PHANTOM");
            Add("Hypersonic Pair", .46f, "ARROWHEAD");
            Add("Long Range",      .46f, "SCRAMJET");
            Add("Glide",           .46f, "GLIDEDART");
            Add("Precision",       .38f, "STORMBREAKER");
            Add("Area",            .42f, "HAILSTORM");
            Add("Bunker Buster",   .50f, "HAMMERHEAD");
            Add("SEAD",            .52f, "SHRIKE");
            Add("Strategic",       .44f, "SENTINEL");
            Add("Special",         .46f, "VALKYRIE");

            ap.StandardLoadouts = presets.ToArray();
            Debug.Log("XB70M available presets: " + string.Join(", ", presets.Select(r => r.Name)));
        }
    }
}
