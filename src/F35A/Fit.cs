using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace F35A
{
    /// <summary>
    /// Hardpoints and presets, rulings F31: set 0 gun, 1 bay air-to-ground (stations 4, 8), 2 bay air-to-air (5, 7),
    /// 3 inner (3, 9), 4 mid (2, 10), 5 outer pylons (1, 11). Hardpoint 0 of a pair is the left one. Every hardpoint names
    /// its real carrier. HardpointIndex is the cell of the donor's weapon panel, 0 to 6: more would throw in PylonIndicator.
    /// The wing sets take stock and Armory mounts as they are, but only those with a real F-35A counterpart: the lists are
    /// written again after the Armory has added its own (Plugin.AfterContent).
    /// </summary>
    internal static class Fit
    {
        internal const int Gun = 0, FirstBay = 1, FirstPylon = 3, Count = 6;
        const float DoorTime = 2f;
        static readonly string[] Names = { "Internal cannon", "Bay air-to-ground", "Bay air-to-air", "Inner wing pylons", "Mid wing pylons", "Outer wing pylons" };

        const string G = GunPort.Key, W = "ARMORY_WEST_", Aug = "F35A_BAY_AUGER_X1", Storm = "F35A_BAY_STORMBREAKER_X4",
            LancerIn = "F35A_DOOR_LANCER_X1|F35A_DOOR_SCYTHE_X1", JavelinIn = "F35A_DOOR_JAVELIN_X1|F35A_DOOR_SCIMITAR_X1",
            Tip = W + "SIDEARM|AAM3_single", WingAug = "bomb_penetrator1_mount", WingStorm = W + "STORMBREAKER_x4|bomb_glide1_triple";

        // Wing options by full key, in menu order. Limits of the real stations: inner 2268 kg, mid 1134 kg, outer 136 kg.
        // The triple rack of 250 kg bombs is .92 m wide and would touch its neighbour .85 m away, so it is not offered.
        static readonly string[] Both = {
            W + "LANCER", W + "LANCER_x2", W + "JAVELIN", W + "JAVELIN_x2", W + "STORMBREAKER_x4", W + "GLIDEDART_x2", W + "SHRIKE",
            WingAug, "bomb_500_single", "bomb_500_double", "bomb_500_glide_single", "bomb_250_single", "bomb_250_glide_single",
            "bomb_250_glide_double", "bomb_glide1_triple", "AShM2_single", "ARM1_single", "AAM2_single", "AAM2_double", "AAM4_single", "AAM4_double" };
        static readonly string[][] Wing = {
            Both.Concat(new[] { W + "SPECTRE", W + "SEAWRAITH" }).ToArray(), Both, new[] { W + "SIDEARM", "AAM3_single" } };

        // Name, fuel, then sets 0..5: full keys, first one that exists, Armory before stock; empty = nothing.
        // A preset appears only when every set that names a store can fill it. The game's own order of the list is this order.
        static readonly (string name, float fuel, string[] load)[] Rows = {
            ("Standard", .9f, new[] { G, Aug, LancerIn, "", "", "" }),
            ("Air Superiority", .9f, new[] { G, "F35A_BAY_LANCER_X1|F35A_BAY_SCYTHE_X1", LancerIn, "", "", "" }),
            ("Sidekick", .9f, new[] { G, "F35A_BAY_LANCER_X2|F35A_BAY_SCYTHE_X2", LancerIn, "", "", "" }),
            ("Long Range Intercept", 1f, new[] { G, "F35A_BAY_JAVELIN_X1|F35A_BAY_SCIMITAR_X1", JavelinIn, "", "", "" }),
            ("Precision", .9f, new[] { G, Storm + "|F35A_BAY_PAB80LR_X4", LancerIn, "", "", "" }),
            ("Light Strike", .9f, new[] { G, "F35A_BAY_PAB250LR_X1", LancerIn, "", "", "" }),
            ("Glide Strike", .9f, new[] { G, "F35A_BAY_GLIDEDART_X1|F35A_BAY_PAB250LR_X1", LancerIn, "", "", "" }),
            ("SEAD", .9f, new[] { G, "F35A_BAY_SHRIKE_X1|F35A_BAY_ARAD116_X1", LancerIn, "", "", "" }),
            ("Maritime", .9f, new[] { G, "F35A_BAY_AGM99_X1", LancerIn, "", "", "" }),
            ("Nuclear Strike", 1f, new[] { G, "F35A_BAY_VALKYRIE_X1|F35A_BAY_GPON_X1", LancerIn, "", "", "" }),
            ("SEAD Heavy", .9f, new[] { G, "F35A_BAY_SHRIKE_X1", LancerIn, W + "SHRIKE", W + "SHRIKE", Tip }),
            ("Cruise Strike", 1f, new[] { G, Storm, JavelinIn, W + "SPECTRE", "", Tip }),
            ("Maritime Heavy", 1f, new[] { G, "F35A_BAY_AGM99_X1", JavelinIn, W + "SEAWRAITH", "", Tip }),
            ("Beast Air", .9f, new[] { G, "F35A_BAY_LANCER_X2|F35A_BAY_SCYTHE_X2", LancerIn, W + "LANCER_x2|AAM2_double", W + "LANCER_x2|AAM2_double", Tip }),
            ("Beast Strike", .9f, new[] { G, Aug, LancerIn, WingAug, WingAug, Tip }),
            ("Beast Precision", .9f, new[] { G, Storm + "|F35A_BAY_PAB80LR_X4", LancerIn, WingStorm, WingStorm, Tip }),
        };
        const string Default = "Standard";
        /// <summary>Offered in the preset menu only: the AI draws from StandardLoadouts and must not fly empty.</summary>
        internal static StandardLoadout Ferry { get; private set; }

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var doors = StoreBay.Install(book, a, parts);              // [left, right][inner, outer, rail]
            BayDoor[] Open(int bay, bool launcher) => launcher ? doors[bay] : doors[bay].Take(2).ToArray();
            var pylonOptions = AccessTools.Field(typeof(Hardpoint), "pylonOptions") ?? throw new MissingFieldException("Hardpoint", "pylonOptions");
            Hardpoint Point(string name, int index, string owner, Transform carrier, Vector3 at, BayDoor[] open)
            {
                var t = new GameObject("F35A_Station_" + name).transform;
                t.SetParent(carrier ? carrier : parts[owner].transform, false);
                t.SetPositionAndRotation(a.transform.TransformPoint(at), a.transform.rotation);
                var h = new Hardpoint { part = parts[owner], transform = t, HardpointIndex = index, bayDoors = open, doorOpenDuration = DoorTime,
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
                pylonOptions.SetValue(h, Array.CreateInstance(pylonOptions.FieldType.GetElementType(), 0));
                return h;
            }
            var none = Array.Empty<BayDoor>();
            // Metres: x right, s aft of the nose tip, h above the engine axis. F31, F36 and T4 of rulings.md.
            Vector3 At(float x, float h, float s) => new Vector3(x, h, Rig.Datum - s);
            Hardpoint[] Pair(string name, int left, int right, string owner, string node, float x, float h, float s, bool bay, bool launcher = false) => new[] {
                Point(name + "_L", left, owner + "L", node == null ? null : Rigging.Node(node + "L"), At(-x, h, s), bay ? Open(0, launcher) : none),
                Point(name + "_R", right, owner + "R", node == null ? null : Rigging.Node(node + "R"), At(x, h, s), bay ? Open(1, launcher) : none) };
            var points = new[] {
                new[] { Point("Gun", 3, "intake_L", null, At(-1.40f, .19f, 5.65f), none) },
                Pair("BayAG", 4, 2, "bay_", null, 1.075f, PayloadCatalog.BayRoofH, 8.17f, true),
                Pair("BayAA", 4, 2, "bay_", "F35A_Rail_", .61f, PayloadCatalog.RailH, 8.05f, true, true),
                Pair("Inner", 5, 1, "wing1_", null, PayloadCatalog.PylonX[0], PayloadCatalog.FootH, PayloadCatalog.PylonS[0], false),
                Pair("Mid", 6, 0, "wing2_", null, PayloadCatalog.PylonX[1], PayloadCatalog.FootH, PayloadCatalog.PylonS[1], false),
                Pair("Outer", 6, 0, "wing2_", null, PayloadCatalog.PylonX[2], PayloadCatalog.FootH, PayloadCatalog.PylonS[2], false) };
            a.weaponManager.hardpointSets = points.Select((p, i) => new HardpointSet {
                name = Names[i], SymmetryName = Names[i], hardpoints = p.ToList(), weaponOptions = new List<WeaponMount> { null },
                precludingHardpointSets = new List<byte>() }).ToArray();

            var control = a.gameObject.AddComponent<BayController>();
            control.aircraft = a;
            control.doors = doors.SelectMany(d => d.Take(2)).ToArray();
            control.launchers = doors.Select(d => d[2]).ToArray();
            control.leaves = control.doors.Select((d, i) => StoreBay.Find(parts[StoreBay.Owners[i / 2]].transform, StoreBay.Leaf(i / 2, i % 2))).ToArray();
            control.sections = StoreBay.Owners.Select(o => parts[o]).ToArray();
            control.rails = StoreBay.Codes.Select(c => Rigging.Node("F35A_Rail_" + c)).ToArray();
            control.railSlides = control.rails.Select(r => RigFrames.Slide(a.transform, r, r.name)).ToArray();
            control.pylons = Enumerable.Range(0, PylonRack.Codes.Length).SelectMany(k => new[] { -1, 1 }.Select(s => PylonRack.Node(a, parts, k, s))).ToArray();

            GunPort.Install(a, StoreBay.Find(parts["intake_L"].transform, GunPort.Door));

            var ap = a.definition.aircraftParameters;
            ap.StandardLoadouts = Array.Empty<StandardLoadout>();
            Offer(book, a, ap, false);
        }

        internal static void Armory(Encyclopedia book, AircraftDefinition def) =>
            Offer(book, def.unitPrefab.GetComponent<Aircraft>(), def.aircraftParameters, PayloadBuilder.HasArmory(book));

        /// <summary>
        /// Write the options of every set and all presets. Runs once with the stock mounts and once more after the content
        /// mods, when the Armory has put its own choice into the wing sets. A key that should exist and does not is an error in the log.
        /// </summary>
        static void Offer(Encyclopedia book, Aircraft a, AircraftParameters ap, bool armory)
        {
            var mounts = new Dictionary<string, WeaponMount>();
            foreach (var m in book.weaponMounts)
                if (m && !string.IsNullOrEmpty(m.jsonKey) && m.prefab && m.IsAllowed(false)) mounts[m.jsonKey] = m;
            WeaponMount Get(string key)
            {
                if (mounts.TryGetValue(key, out var m)) return m;
                if (armory || !key.StartsWith(W, StringComparison.Ordinal)) Log.Error("weapon mount " + key + " is missing or not allowed");
                return null;
            }
            var bay = new[] { new List<string>(), new List<string>() };
            foreach (var spec in PayloadCatalog.Mounts) if (armory || !spec.West) bay[spec.Zone].Add(spec.Key);
            var sets = a.weaponManager.hardpointSets;
            for (int s = 0; s < Count; s++)
            {
                var keys = s == Gun ? new[] { G } : s < FirstPylon ? bay[s - FirstBay].ToArray() : Wing[s - FirstPylon];
                sets[s].weaponOptions.Clear();
                sets[s].weaponOptions.Add(null);
                sets[s].weaponOptions.AddRange(keys.Select(Get).Where(m => m));
            }
            var presets = new List<StandardLoadout>(Rows.Length);
            var left = new List<string>();
            foreach (var row in Rows)
            {
                if (row.load.Length != Count) throw new InvalidOperationException("Preset " + row.name + " needs one entry per set");
                var load = new WeaponMount[Count];
                bool full = true;
                for (int s = 0; s < Count; s++)
                {
                    if (row.load[s].Length == 0) continue;
                    load[s] = row.load[s].Split('|').Select(k => sets[s].weaponOptions.Find(m => m && m.jsonKey == k)).FirstOrDefault(m => m);
                    full &= load[s];
                }
                if (full) presets.Add(Row(row.name, row.fuel, load)); else left.Add(row.name);
            }
            var first = presets.Find(r => r.Name == Default) ?? throw new InvalidOperationException("F-35A preset " + Default + " is not available");
            ap.StandardLoadouts = presets.ToArray();
            Ferry = Row("Ferry", 1, new[] { mounts[G], null, null, null, null, null });
            // The game starts an aircraft without a saved loadout from entry 1.
            Game035.Default(ap, new List<Loadout> { Copy(Ferry.loadout), Copy(first.loadout) });
            a.loadout = Copy(first.loadout);
            Log.Info((armory ? "Armory" : "stock") + " presets: " + string.Join(", ", presets.Select(r => r.Name)) + (left.Count == 0 ? "" : "; left out: " + string.Join(", ", left)));
        }
        static StandardLoadout Row(string name, float fuel, WeaponMount[] load) =>
            new StandardLoadout { Name = name, FuelRatio = fuel, loadout = Game035.Row(load.ToList()) };
        static Loadout Copy(Loadout l) => Game035.Row(l.Weapons().ToList());
    }
}
