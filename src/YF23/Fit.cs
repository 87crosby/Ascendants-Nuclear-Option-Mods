using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace YF23
{
    /// <summary>
    /// Hardpoints and presets. Set 0 gun, 1 front bay (one short-range missile a side), 2 main bay ground column, 3 main bay
    /// missile rails, 4 inner and 5 outer wing pylons. Hardpoint 0 of a pair is the left one. Every hardpoint names its real
    /// carrier. HardpointIndex is the cell of the donor's weapon panel (tacScreen_Multirole1), 0 to 8: more would throw in
    /// PylonIndicator. The wing sets take stock and Armory mounts as they are, but only those with a real counterpart on this
    /// aircraft: the lists are written again after the Armory has added its own (Plugin.AfterContent).
    /// </summary>
    internal static class Fit
    {
        internal const int Gun = 0, FrontBay = 1, MainGround = 2, MainAir = 3, Inner = 4, Outer = 5, FirstPylon = 4, Count = 6;
        const float DoorTime = 2f;
        static readonly string[] Names = { "Internal cannon", "Front bay", "Main bay - ground attack", "Main bay - missile rails", "Inner wing pylons", "Outer wing pylons" };

        const string G = GunPort.Key, W = "ARMORY_WEST_", B = "YF23_BAY_",
            Short = "YF23_FRONT_SIDEARM_X1|YF23_FRONT_IRMS2_X1", LancerRail = "YF23_RAIL_LANCER_X1|YF23_RAIL_SCYTHE_X1", JavelinRail = "YF23_RAIL_JAVELIN_X1|YF23_RAIL_SCIMITAR_X1",
            Lancers = B + "LANCER_X2|" + B + "SCYTHE_X2", Javelins = B + "JAVELIN_X2|" + B + "SCIMITAR_X2", Storm = B + "STORMBREAKER_X4|" + B + "PAB80LR_X4",
            WingAug = "bomb_penetrator1_mount", WingStorm = W + "STORMBREAKER_x4|bomb_glide1_triple";

        // Wing options by full key, in menu order. Station limits: inner 2268 kg, outer 1134 kg. The clearance of every option and
        // of every inner store beside every outer one is proven by Source/pack_payloads.py (Validation/packing-topology.json).
        static readonly string[] Both = {
            W + "LANCER", W + "LANCER_x2", W + "JAVELIN", W + "JAVELIN_x2", W + "STORMBREAKER_x4", W + "GLIDEDART_x2", W + "SHRIKE",
            WingAug, "bomb_500_single", "bomb_500_double", "bomb_500_glide_single", "bomb_250_single", "bomb_250_glide_single",
            "bomb_250_glide_double", "bomb_glide1_triple", "AShM2_single", "ARM1_single", "AAM2_single", "AAM2_double", "AAM4_single", "AAM4_double" };
        static readonly string[][] Wing = {
            Both.Concat(new[] { W + "SPECTRE", W + "SEAWRAITH" }).ToArray(), Both.Concat(new[] { W + "SIDEARM", "AAM3_single" }).ToArray() };

        // Name, fuel, then sets 0..5: full keys, first one that exists, Armory before stock; empty = nothing.
        // A preset appears only when every set that names a store can fill it. The game's own order of the list is this order.
        static readonly (string name, float fuel, string[] load)[] Rows = {
            ("Standard", .9f, new[] { G, Short, Lancers, LancerRail, "", "" }),
            ("Long Range Intercept", 1f, new[] { G, Short, Javelins, JavelinRail, "", "" }),
            ("Precision", .9f, new[] { G, Short, Storm, LancerRail, "", "" }),
            ("Strike", .9f, new[] { G, Short, B + "GPO500_X1", LancerRail, "", "" }),
            ("Light Strike", .9f, new[] { G, Short, B + "PAB250LR_X1", LancerRail, "", "" }),
            ("Glide Strike", .9f, new[] { G, Short, B + "GLIDEDART_X1|" + B + "PAB250LR_X1", LancerRail, "", "" }),
            ("Maritime", .9f, new[] { G, Short, B + "AGM99_X1", JavelinRail, "", "" }),
            ("Nuclear Strike", 1f, new[] { G, Short, B + "VALKYRIE_X1|" + B + "GPON_X1", JavelinRail, "", "" }),
            ("SEAD", .9f, new[] { G, Short, Lancers, LancerRail, W + "SHRIKE|ARM1_single", "" }),
            ("SEAD Heavy", .9f, new[] { G, Short, Storm, LancerRail, W + "SHRIKE|ARM1_single", W + "SHRIKE|ARM1_single" }),
            ("Bunker Strike", .9f, new[] { G, Short, B + "GPO500_X1", LancerRail, WingAug, WingAug }),
            ("Cruise Strike", 1f, new[] { G, Short, Storm, JavelinRail, W + "SPECTRE", "" }),
            ("Maritime Heavy", 1f, new[] { G, Short, B + "AGM99_X1", JavelinRail, W + "SEAWRAITH", "" }),
            ("Heavy Air", .9f, new[] { G, Short, Lancers, LancerRail, W + "LANCER_x2|AAM2_double", W + "LANCER_x2|AAM2_double" }),
            ("Heavy Precision", .9f, new[] { G, Short, Storm, LancerRail, WingStorm, WingStorm }),
        };
        const string Default = "Standard";
        /// <summary>Offered in the preset menu only: the AI draws from StandardLoadouts and must not fly empty.</summary>
        internal static StandardLoadout Ferry { get; private set; }

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var bays = StoreBay.Install(book, a, parts);              // clocks of the leaves and rails, StoreBay.Clock
            BayDoor[] Open(int set) => set == FrontBay ? new[] { bays[0], bays[1], bays[4], bays[5] } : set == MainGround ? new[] { bays[2], bays[3] } : new[] { bays[2], bays[3], bays[6], bays[7] };
            var pylonOptions = AccessTools.Field(typeof(Hardpoint), "pylonOptions") ?? throw new MissingFieldException("Hardpoint", "pylonOptions");
            Hardpoint Point(string name, int index, string owner, Transform carrier, Vector3 at, BayDoor[] open)
            {
                var t = new GameObject("YF23_Station_" + name).transform;
                t.SetParent(carrier ? carrier : parts[owner].transform, false);
                t.SetPositionAndRotation(a.transform.TransformPoint(at), a.transform.rotation);
                var h = new Hardpoint { part = parts[owner], transform = t, HardpointIndex = index, bayDoors = open, doorOpenDuration = DoorTime,
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
                pylonOptions.SetValue(h, Array.CreateInstance(pylonOptions.FieldType.GetElementType(), 0));
                return h;
            }
            var none = Array.Empty<BayDoor>();
            // Metres: x right, h up, s aft of the nose tip.
            Vector3 At(float x, float h, float s) => new Vector3(x, h, Rig.Datum - s);
            // A pair is released by one trigger: each side opens both leaves of its bay, as the YF-23 did.
            Hardpoint[] Pair(string name, int left, int right, string owner, string node, float x, float h, float s, BayDoor[] open) => new[] {
                Point(name + "_L", left, owner.EndsWith("_") ? owner + "L" : owner, node == null ? null : Rigging.Node(node + "L"), At(-x, h, s), Side(open, 0)),
                Point(name + "_R", right, owner.EndsWith("_") ? owner + "R" : owner, node == null ? null : Rigging.Node(node + "R"), At(x, h, s), Side(open, 1)) };
            // Two leaves, then the left and the right rail: a hardpoint lowers only its own rail.
            BayDoor[] Side(BayDoor[] open, int side) => open.Length == 4 ? new[] { open[0], open[1], open[2 + side] } : open;
            var points = new[] {
                new[] { Point("Gun", 4, "fuselage_F", null, GunPort.Station, none) },
                Pair("Front", 2, 6, "fuselage_F", "YF23_Rail_F_", PayloadCatalog.Front[0], PayloadCatalog.Front[1], PayloadCatalog.Front[2], Open(FrontBay)),
                Pair("Ground", 3, 5, "YF23", null, PayloadCatalog.Ground[0], PayloadCatalog.Ground[1], PayloadCatalog.Ground[2], Open(MainGround)),
                Pair("Rail", 3, 5, "YF23", "YF23_Rail_", PayloadCatalog.Rail[0], PayloadCatalog.Rail[1], PayloadCatalog.Rail[2], Open(MainAir)),
                Pair("Inner", 1, 7, "wing1_", null, PayloadCatalog.PylonX[0], PayloadCatalog.FootH, PayloadCatalog.PylonS[0], none),
                Pair("Outer", 0, 8, "wing2_", null, PayloadCatalog.PylonX[1], PayloadCatalog.FootH, PayloadCatalog.PylonS[1], none) };
            a.weaponManager.hardpointSets = points.Select((p, i) => new HardpointSet {
                name = Names[i], SymmetryName = Names[i], hardpoints = p.ToList(), weaponOptions = new List<WeaponMount> { null },
                precludingHardpointSets = new List<byte>() }).ToArray();

            var control = a.gameObject.AddComponent<BayController>();
            control.aircraft = a;
            control.clocks = bays;
            control.nodes = StoreBay.Clocks.Select(c => Rigging.Node(c.node)).ToArray();
            control.slides = StoreBay.Clocks.Select((c, i) => RigFrames.Slide(a.transform, control.nodes[i], c.node)).ToArray();
            control.sections = StoreBay.Owners.Select(o => parts[o]).ToArray();
            control.pylons = Enumerable.Range(0, PylonRack.Codes.Length).SelectMany(k => new[] { -1, 1 }.Select(s => PylonRack.Node(a, parts, k, s))).ToArray();

            GunPort.Install(a, StoreBay.Find(parts["fuselage_F"].transform, GunPort.Door));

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
            // Zone of the packer (0 ground column, 1 missile rail, 2 front bay) -> set.
            var zone = new[] { MainGround, MainAir, FrontBay };
            var bay = Enumerable.Range(0, Count).Select(_ => new List<string>()).ToArray();
            foreach (var spec in PayloadCatalog.Mounts) if (armory || !spec.West) bay[zone[spec.Zone]].Add(spec.Key);
            var sets = a.weaponManager.hardpointSets;
            for (int s = 0; s < Count; s++)
            {
                var keys = s == Gun ? new[] { G } : s < FirstPylon ? bay[s].ToArray() : Wing[s - FirstPylon];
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
            var first = presets.Find(r => r.Name == Default) ?? throw new InvalidOperationException("YF-23 preset " + Default + " is not available");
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
