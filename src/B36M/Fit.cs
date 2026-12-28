using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace B36M
{
    // Keep the three bays and the wing-root pair in their existing selector order.
    internal static class Fit
    {
        internal static readonly string[] StationCodes =
            { "BayF", "BayC", "BayR", "W_Inner" };

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var blank = AccessTools.Field(typeof(Hardpoint), "pylonOptions");
            int id = 0;

            Hardpoint MakePoint(UnitPart massOwner, Transform parent, Vector3 localOffset, BayDoor[] doors, float openSec)
            {
                var t = new GameObject("B36M_Station_" + id).transform;
                t.SetParent(parent, false);
                t.rotation = a.transform.rotation;
                t.position = a.transform.TransformPoint(localOffset);
                var point = new Hardpoint
                {
                    part = massOwner,
                    transform = t,
                    HardpointIndex = id++,
                    bayDoors = doors,
                    doorOpenDuration = openSec,
                    BuiltInWeapons = Array.Empty<Weapon>(),
                    BuiltInTurrets = Array.Empty<Turret>()
                };
                blank.SetValue(point, Array.CreateInstance(blank.FieldType.GetElementType(), 0));
                return point;
            }

            var bayAnchors = new Transform[3];
            HardpointSet Bay(int index, string label, string code, string ownerKey, float station)
            {
                var set = new HardpointSet
                {
                    name = label,
                    precludingHardpointSets = new List<byte>(),
                    weaponOptions = new List<WeaponMount> { null }
                };
                // Keep internal bay mass anchored on B36M so asymmetric forward/aft bay
                // loading stays centered near main gear; parent transform stays on the
                // physical fuselage section so damage detachment removes its weapons.
                var hp = MakePoint(parts["B36M"], parts[ownerKey].transform,
                    new Vector3(0f, 0f, 22f - station), StoreBay.Doors(parts, code), 1.6f);
                bayAnchors[index] = hp.transform;
                set.hardpoints.Add(hp);
                return set;
            }

            void AddPair(HardpointSet set, string parent, float x, float station, float y)
            {
                foreach (int d in new[] { -1, 1 })
                {
                    var owner = parts[parent + (d < 0 ? "L" : "R")];
                    set.hardpoints.Add(MakePoint(owner, owner.transform,
                        new Vector3(d * x, y, 22f - station), Array.Empty<BayDoor>(), 0f));
                }
            }

            HardpointSet Pair(string label, string parent, float x, float station, float y)
            {
                var set = new HardpointSet
                {
                    name = label,
                    precludingHardpointSets = new List<byte>(),
                    weaponOptions = new List<WeaponMount> { null }
                };
                AddPair(set, parent, x, station, y);
                return set;
            }

            var sets = new[]
            {
                Bay(0, "Forward Bay", "F", "fuselage_F", 14.08f),
                Bay(1, "Center Bay",  "C", "B36M",       22.15f),
                Bay(2, "Aft Bay",     "R", "fuselage_R", 31.09f),
                Pair("Inner Wing",   "wingRoot_", 4.18f, 20.90f, -1.18f),
            };
            a.weaponManager.hardpointSets = sets;
            StoreBay.AttachController(a, parts, bayAnchors);

            // Populate all topology-optimized stock B36M_* mounts onto their matching stations.
            PopulateOptions(book, sets, west: false);

            WeaponMount Find(string station, string weaponId, bool compact = false) =>
                FindMount(book, station, weaponId, compact);

            var ap = a.definition.aircraftParameters;
            var presets = new List<StandardLoadout>();
            void Preset(string title, float fuel, params WeaponMount[] picks)
            {
                if (picks.Length != sets.Length) return;
                // Ensure every non-null pick actually resolved before committing.
                presets.Add(Row(title, fuel, picks));
            }
            void Uniform(string title, float fuel, string weaponId, bool compact = false)
            {
                var picks = StationCodes.Select(sc => Find(sc, weaponId, compact)).ToArray();
                if (picks.All(m => m == null)) return;
                Preset(title, fuel, picks);
            }

            // Keep Ferry second for the default selection.
            Preset("Standard", .44f,
                Find("BayF", "GPO500"), Find("BayC", "GPO500"), Find("BayR", "GPO500"),
                Find("W_Inner", "GPO500"));
            Preset("Ferry", 1f, new WeaponMount[sets.Length]);

            Uniform("Carpet Bomb (Max PAB-125)", .38f, "PAB125");
            Uniform("Glide Swarm (Max PAB-80LR)", .48f, "PAB80LR");
            Uniform("Heavy Iron (Max PAB-250)", .35f, "PAB250");
            Uniform("Heavy Strike (Max GPO-500)", .42f, "GPO500");
            Uniform("Cluster Saturation (Max CBO-400)", .42f, "CBO400");
            Uniform("Bunker Buster (Max Auger)", .46f, "GPO2P");
            Preset("Demolition (10t + GPO-500)", .52f,
                Find("BayF", "GPO500"), Find("BayC", "DEMO10T"), Find("BayR", "GPO500"),
                Find("W_Inner", "DEMO10T"));
            Uniform("Stand-Off Cruise (Max ALM-C450)", .62f, "ALMC450");
            Uniform("Maritime Saturation (Max AShM-300)", .62f, "ASHM300");
            Uniform("SEAD Suppression (Max ARAD-116)", .60f, "ARAD116");
            Preset("Ballistic Strike (Max Piledriver)", .56f,
                Find("BayF", "AGM99"), Find("BayC", "PILEDRIVER"), Find("BayR", "PILEDRIVER"),
                Find("W_Inner", "PILEDRIVER"));
            Preset("Strategic Nuclear (Compact)", .68f,
                Find("BayF", "GPON250", compact: true), Find("BayC", "ALND4", compact: true), Find("BayR", "GPON250", compact: true),
                null);
            Uniform("Strategic Nuclear (Max GPO-N 250kt)", .48f, "GPON250");

            ap.StandardLoadouts = presets.ToArray();
            Game035.Default(ap, presets.Select(r => Game035.Row(r.loadout.Weapons().ToList())).ToList());
            a.loadout = Game035.Row(ap.DefaultPlayerLoadout.Weapons().ToList()); // Default Ferry
        }

        static void PopulateOptions(Encyclopedia book, HardpointSet[] sets, bool west)
        {
            var lookup = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            foreach (var m in book.weaponMounts)
                if (m && !string.IsNullOrEmpty(m.jsonKey) && !lookup.ContainsKey(m.jsonKey))
                    lookup[m.jsonKey] = m;

            for (int i = 0; i < StationCodes.Length && i < sets.Length; i++)
            {
                string sc = StationCodes[i];
                var opts = sets[i].weaponOptions;
                foreach (var spec in BayLayouts.All)
                {
                    if (spec.IsWest != west || spec.Station != sc) continue;
                    if (!lookup.TryGetValue(spec.Key, out var mount) || !mount || !mount.prefab) continue;
                    if (west && !mount.IsAllowed(false)) continue;
                    if (!opts.Contains(mount)) opts.Add(mount);
                }
            }
        }

        static WeaponMount FindMount(Encyclopedia book, string station, string weaponId, bool compact = false)
        {
            string prefix = $"B36M_{station}_{weaponId}_x";
            RackSpec chosen = null;
            foreach (var spec in BayLayouts.All)
            {
                if (!spec.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (chosen == null || (compact ? spec.Slots.Length < chosen.Slots.Length : spec.Slots.Length > chosen.Slots.Length))
                    chosen = spec;
            }
            if (chosen == null) return null;
            var mount = RackBuilder.Find(chosen.Key)
                ?? book.weaponMounts.FirstOrDefault(m => m && m.jsonKey == chosen.Key);
            return mount && mount.prefab ? mount : null;
        }

        static StandardLoadout Row(string title, float fuel, params WeaponMount[] selection) =>
            new StandardLoadout { Name = title, FuelRatio = fuel, loadout = Game035.Row(selection.ToList()) };

        internal static void Armory(Encyclopedia book, AircraftDefinition def)
        {
            var ap = def.aircraftParameters;
            var sets = def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            PopulateOptions(book, sets, west: true);

            var presets = ap.StandardLoadouts.ToList();
            WeaponMount Find(string station, string weaponId, bool compact = false)
            {
                var m = FindMount(book, station, weaponId, compact);
                return m && m.IsAllowed(false) ? m : null;
            }

            void AddRow(string title, float fuel, params WeaponMount[] picks)
            {
                if (presets.Any(r => r.Name == title) || picks.Length != sets.Length || picks.All(p => p == null)) return;
                for (int i = 0; i < picks.Length; i++)
                    if (picks[i] && !sets[i].weaponOptions.Contains(picks[i]))
                        sets[i].weaponOptions.Add(picks[i]);
                presets.Add(Row(title, fuel, picks));
            }

            void AddUniform(string title, float fuel, string wid, bool compact = false)
            {
                var picks = StationCodes.Select(sc => Find(sc, wid, compact)).ToArray();
                if (picks.All(p => p == null)) return;
                AddRow(title, fuel, picks);
            }

            AddUniform("West · Stormbreaker Swarm", .38f, "STORMBREAKER");
            AddUniform("West · Glide-Dart Max", .35f, "GLIDEDART");
            AddUniform("West · Hailstorm Area", .35f, "HAILSTORM");
            AddUniform("West · Spectre Stand-Off", .46f, "SPECTRE");
            AddUniform("West · Sea-Wraith Maritime", .60f, "SEAWRAITH");
            AddUniform("West · Hammerhead MOP", .32f, "HAMMERHEAD");
            AddUniform("West · Hypersonic Scramjet", .52f, "SCRAMJET");
            AddRow("West · Hypersonic Arrowhead", .55f,
                Find("BayF", "SPECTRE"), Find("BayC", "ARROWHEAD"), Find("BayR", "ARROWHEAD"),
                Find("W_Inner", "ARROWHEAD"));
            AddRow("West · SEAD & Decoy", .58f,
                Find("BayF", "SHRIKE"), Find("BayC", "SHRIKE"), Find("BayR", "PHANTOM"),
                Find("W_Inner", "SHRIKE"));
            AddRow("West · Sentinel Strategic (Compact)", .68f,
                Find("BayF", "SENTINEL", compact: true), Find("BayC", "SENTINEL", compact: true), Find("BayR", "SENTINEL", compact: true),
                null);
            AddUniform("West · Sentinel Max (150kt)", .45f, "SENTINEL");
            AddUniform("West · Valkyrie Max (50kt)", .40f, "VALKYRIE");

            ap.StandardLoadouts = presets.ToArray();
            Debug.Log("B36M available presets: " + string.Join(", ", presets.Select(r => r.Name)));
        }
    }
}
