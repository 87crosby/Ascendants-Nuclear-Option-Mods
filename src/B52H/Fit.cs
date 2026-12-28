using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace B52H
{
    // One high-density central bomb bay and four mirrored underwing HSAB/MER pylon pairs (9 hardpoints).
    // All B52H_* mounts are constructed from verified 3D topological packing layouts and registered in
    // Encyclopedia so saves, preview menus, and mission/warhead filters resolve cleanly.
    internal static class Fit
    {
        static readonly string[] StockCodes = {
            "PAB125", "PAB125HD", "PAB80LR", "PAB250", "PAB250LR", "CBO400", "GPO500", "GBM500LR",
            "GPO2P", "DEMO", "GPON_TAC", "GPON_STRAT", "ALMC450", "ALND4", "ASHM300", "AGM99",
            "TUSKOB", "PILEDRIVER", "PILE_NUKE", "ARAD116", "AGM68"
        };
        static readonly string[] StockCompactNukes = {
            "B52H_BAY_GPON_TAC_X4", "B52H_BAY_GPON_STRAT_X4", "B52H_BAY_ALND4_X2", "B52H_BAY_PILE_NUKE_X2"
        };
        static readonly string[] StockOutboardPods = { "JammingPod1", "SpecialFlarePod" };

        static readonly string[] ArmoryCodes = {
            "STORMBREAKER", "GLIDEDART", "HAILSTORM", "VALKYRIE", "HAMMERHEAD", "SPECTRE",
            "SEAWRAITH", "SENTINEL", "PHANTOM", "SCRAMJET", "ARROWHEAD", "SHRIKE"
        };
        static readonly string[] ArmoryCompactNukes = {
            "B52H_BAY_VALKYRIE_X2", "B52H_BAY_SENTINEL_X2"
        };
        static readonly string[] StationPrefixes = { "B52H_BAY_", "B52H_W1_", "B52H_W2_", "B52H_W3_", "B52H_W4_" };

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
            var doorDur = AccessTools.Field(typeof(Hardpoint), "doorOpenDuration");
            int id = 0;
            HardpointSet Group(string label, string parent, float x, float station, float y)
            {
                var set = new HardpointSet
                {
                    name = label,
                    precludingHardpointSets = new List<byte>(),
                    weaponOptions = new List<WeaponMount> { null }
                };
                foreach (int d in x == 0f ? new[] { 0 } : new[] { -1, 1 })
                {
                    string side = d < 0 ? "L" : "R";
                    var owner = parts[d == 0 ? parent : parent + side];
                    var doors = d == 0
                        ? new[] { "L", "R" }.Select(s => owner.transform.Find("B52H_Bay_" + s).GetComponent<BayDoor>()).ToArray()
                        : Array.Empty<BayDoor>();
                    var t = new GameObject("B52H_Station_" + id).transform;
                    t.SetParent(owner.transform, false);
                    t.rotation = a.transform.rotation;
                    t.position = a.transform.TransformPoint(new Vector3(d * x, y, 21.5f - station));
                    var point = new Hardpoint
                    {
                        part = owner,
                        transform = t,
                        HardpointIndex = id++,
                        bayDoors = doors,
                        BuiltInWeapons = Array.Empty<Weapon>(),
                        BuiltInTurrets = Array.Empty<Turret>()
                    };
                    if (d == 0 && doorDur != null) doorDur.SetValue(point, 3.0f);
                    blank.SetValue(point, Array.CreateInstance(blank.FieldType.GetElementType(), 0));
                    set.hardpoints.Add(point);
                }
                return set;
            }

            var stations = new[]
            {
                Group("Fuselage bay",  "B52H",      0f,     21.025f, -0.6915f),
                Group("Inner wing",    "wingRoot_", 3.10f,  16.00f,   0.02f),
                Group("Inboard wing",  "wingRoot_", 5.76f,  17.40f,  -0.44f),
                Group("Mid-wing",      "wing1_",    13.55f, 22.40f,  -0.34f),
                Group("Outboard wing", "wing2_",    21.35f, 27.20f,  -0.50f)
            };
            a.weaponManager.hardpointSets = stations;

            // Populate all certified stock B52H_* mounts across the 5 stations.
            for (int s = 0; s < stations.Length; s++)
            {
                foreach (string code in StockCodes)
                    AddOption(stations[s], FindAllowed(book, StationPrefixes[s] + code));
            }
            foreach (string key in StockCompactNukes)
                AddOption(stations[0], FindAllowed(book, key));
            foreach (string key in StockOutboardPods)
                AddOption(stations[4], FindAllowed(book, key));

            // Keep an emergency fallback if no B52H_* mounts were registered yet.
            var stdBay = FindAllowed(book, "B52H_BAY_GPO500");
            var stdInb = FindAllowed(book, "B52H_W2_GPO500") ?? FindAllowed(book, "bomb_500_single");
            if (stdInb) AddOption(stations[2], stdInb);

            var presets = new List<StandardLoadout>
            {
                Row("Standard", .34f, stdBay, null, stdInb, null, null),
                Row("Ferry",    1f,   null,   null, null,   null, null)
            };

            void AddStock(string title, float fuel, params string[] keys)
            {
                if (presets.Any(r => r.Name == title)) return;
                var sel = new WeaponMount[stations.Length];
                for (int i = 0; i < keys.Length; i++)
                {
                    if (keys[i] == null) continue;
                    sel[i] = FindAllowed(book, keys[i]);
                    if (!sel[i]) return;
                }
                for (int i = 0; i < sel.Length; i++) AddOption(stations[i], sel[i]);
                presets.Add(Row(title, fuel, sel));
            }

            AddStock("Max Carpet Bomb", .25f, "B52H_BAY_PAB125", "B52H_W1_PAB125", "B52H_W2_PAB125", "B52H_W3_PAB125", "B52H_W4_PAB125");
            AddStock("Max PAB-250",     .22f, "B52H_BAY_PAB250", "B52H_W1_PAB250", "B52H_W2_PAB250", "B52H_W3_PAB250", "B52H_W4_PAB250");
            AddStock("Max Heavy Bomb",  .30f, "B52H_BAY_GPO500", "B52H_W1_GPO500", "B52H_W2_GPO500", "B52H_W3_GPO500", "B52H_W4_GPO500");
            AddStock("Max Glide",       .40f, "B52H_BAY_PAB80LR", "B52H_W1_PAB80LR", "B52H_W2_PAB80LR", "B52H_W3_PAB80LR", "B52H_W4_PAB80LR");
            AddStock("Demolition",      .55f, "B52H_BAY_GPO500", null, "B52H_W2_DEMO", null, null);
            AddStock("Cruise",          .55f, "B52H_BAY_ALMC450", "B52H_W1_ALMC450", "B52H_W2_ALMC450", "B52H_W3_ALMC450", "B52H_W4_ALMC450");
            AddStock("Anti-Ship",       .55f, "B52H_BAY_ASHM300", "B52H_W1_ASHM300", "B52H_W2_ASHM300", "B52H_W3_ASHM300", "B52H_W4_ASHM300");
            AddStock("Ballistic",       .50f, "B52H_BAY_PILEDRIVER", "B52H_W1_PILEDRIVER", "B52H_W2_PILEDRIVER", "B52H_W3_PILEDRIVER", null);
            AddStock("Max Nuclear",     .40f, "B52H_BAY_GPON_STRAT", "B52H_W1_GPON_STRAT", "B52H_W2_GPON_STRAT", "B52H_W3_GPON_STRAT", "B52H_W4_GPON_STRAT");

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
            var presets = ap.StandardLoadouts.ToList();

            // Expose all available certified Armory West B52H_* mounts across the 5 stations.
            for (int s = 0; s < stations.Length; s++)
            {
                foreach (string code in ArmoryCodes)
                    AddOption(stations[s], FindAllowed(book, StationPrefixes[s] + code));
            }
            foreach (string key in ArmoryCompactNukes)
                AddOption(stations[0], FindAllowed(book, key));

            void Add(string title, float fuel, params string[] codes)
            {
                if (presets.Any(r => r.Name == title)) return;
                var selected = new WeaponMount[stations.Length];
                for (int i = 0; i < codes.Length; i++)
                {
                    if (codes[i] == null) continue;
                    string key = StationPrefixes[i] + codes[i];
                    selected[i] = FindAllowed(book, key);
                    if (!selected[i]) return;
                }
                for (int i = 0; i < selected.Length; i++) AddOption(stations[i], selected[i]);
                presets.Add(Row(title, fuel, selected));
            }

            Add("Stand-off",          .50f, "SPECTRE",      "SPECTRE",      "SPECTRE",      "SPECTRE",      "SPECTRE");
            Add("Maritime",           .55f, "SEAWRAITH",    "SEAWRAITH",    "SEAWRAITH",    "SEAWRAITH",    "SEAWRAITH");
            Add("Maritime and Decoy", .45f, "SPECTRE",      "SEAWRAITH",    "SEAWRAITH",    "PHANTOM",      "PHANTOM");
            Add("Decoy",              .38f, "PHANTOM",      "PHANTOM",      "PHANTOM",      "PHANTOM",      "PHANTOM");
            Add("Hypersonic",         .50f, "ARROWHEAD",    "ARROWHEAD",    "ARROWHEAD",    "SCRAMJET",     "SCRAMJET");
            Add("Hypersonic Pair",    .50f, "ARROWHEAD",    "ARROWHEAD",    "ARROWHEAD",    "ARROWHEAD",    null);
            Add("Long Range",         .55f, "SCRAMJET",     "SCRAMJET",     "SCRAMJET",     "SCRAMJET",     "SCRAMJET");
            Add("Glide",              .48f, "GLIDEDART",    "GLIDEDART",    "GLIDEDART",    "GLIDEDART",    "GLIDEDART");
            Add("Precision",          .35f, "STORMBREAKER", "STORMBREAKER", "STORMBREAKER", "STORMBREAKER", "STORMBREAKER");
            Add("Area",               .40f, "HAILSTORM",    "HAILSTORM",    "HAILSTORM",    "HAILSTORM",    "HAILSTORM");
            Add("Bunker Buster",      .50f, "HAMMERHEAD",   "HAMMERHEAD",   "HAMMERHEAD",   "HAMMERHEAD",   "SHRIKE");
            Add("SEAD",               .62f, "SHRIKE",       "SHRIKE",       "SHRIKE",       "SHRIKE",       "SHRIKE");
            Add("Strategic",          .38f, "SENTINEL",     "SENTINEL",     "SENTINEL",     "SENTINEL",     null);
            Add("Special",            .55f, "VALKYRIE",     "VALKYRIE",     "VALKYRIE",     "VALKYRIE",     "VALKYRIE");

            ap.StandardLoadouts = presets.ToArray();
            Debug.Log("B52H available presets: " + string.Join(", ", presets.Select(r => r.Name)));
        }
    }
}
