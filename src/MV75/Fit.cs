using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace MV75
{
    /// <summary>
    /// Hardpoint sets and presets. Places come from PayloadCatalog.g.cs (Source/pack_payloads.py proves that the stores clear the aircraft),
    /// HardpointIndex is the cell of the donor's own weapon panel tacScreen_QuadVTOL1, 0 to 4: more would throw in PylonIndicator, -1 has no cell.
    /// The two stub pylons are sets of their own, because the maritime load differs from side to side.
    /// The lists are written twice: with the stock mounts, and again after the Armory (Plugin.AfterContent). The second writing
    /// also takes out what the Armory's automatic attachment has added, so only mounts that passed the clearance check are offered.
    /// </summary>
    internal static class Fit
    {
        internal const int Nose = 0, StubL = 1, StubR = 2, Tubes = 3, DoorGuns = 4, Cabin = 5, Hook = 6, Count = 7;
        static readonly string[] Names = { "Nose Turret", "Left Stub Pylon", "Right Stub Pylon", "Launch Tubes", "Door Guns", "Cabin", "Slingload Hook" };
        const string PylonPair = "Stub Pylons";

        const string N = "ARMORY_NORTH_", G20 = PayloadBuilder.NoseGun, LE = PayloadBuilder.TubeRounds, Sling = "CargoHook",
            D50 = PayloadBuilder.DoorGun, D40 = PayloadBuilder.DoorGrenades, Men = PayloadBuilder.Squad,
            Hellfire = N + "SPINDLE|AGM1_double_compact", Jagm = N + "BELLTHORN|ATGM1_quad", Rockets = "MV75_HYDRA_X20|Rocket2_4Pod",
            Guided = "MV75_APKWS_X21", Stinger = N + "MIDGE|IRMS1_double", Sidewinder = "ARMORY_WEST_SIDEARM|IRMS1_double";

        static readonly string[][] Options = {
            new[] { G20 }, PayloadCatalog.Pylon, PayloadCatalog.Pylon, new[] { LE }, new[] { D50, D40 }, new[] { Men }, new[] { Sling } };

        // Name, fuel, then sets 0..6: full keys, first one that exists, Armory before stock; empty = nothing. The menu keeps this order.
        // The AI draws at random from Rows. MenuRows are for the player only, because an AI pilot has no use for an aircraft without weapons.
        static readonly (string name, float fuel, string[] load)[] Rows = {
            ("Air Assault", .8f, new[] { "", "", "", "", D50, Men, "" }),
            ("Armed Assault", .7f, new[] { G20, Hellfire, Hellfire, "", D50, Men, "" }),
            ("Escort", .8f, new[] { G20, Sidewinder, Sidewinder, LE, D50, "", "" }),
            ("Anti-Armor", .8f, new[] { G20, Hellfire, Hellfire, LE, "", "", "" }),
            ("Anti-Armor All-Weather", .8f, new[] { G20, Jagm, Jagm, LE, "", "", "" }),
            ("Close Air Support", .8f, new[] { G20, Rockets, Rockets, "", D40, "", "" }),
            ("Precision Rockets", .8f, new[] { G20, Guided, Guided, LE, "", "", "" }),
            ("Armed Scout", .9f, new[] { G20, Stinger, Hellfire, LE, D50, "", "" }),
            ("Maritime Strike", 1f, new[] { "", "MV75_CORMORANT_X1|MV75_ASHM2_X1", N + "LODESTAR|AGM_heavy_single", LE, "", "", "" }),
            ("Stand-off Strike", 1f, new[] { G20, N + "LODESTAR|AGM_heavy_single", N + "LODESTAR|AGM_heavy_single", LE, "", "", "" }),
            ("Electronic Attack", 1f, new[] { G20, "MV75_PHANTOM_X1|AGM_heavy_single", "ECMPod1", LE, "", "", "" }),
        };
        static readonly (string name, float fuel, string[] load)[] MenuRows = {
            ("Heavy Lift", .5f, new[] { "", "", "", "", "", "", Sling }),
            ("Lift and Defend", .5f, new[] { "", Stinger, Stinger, "", D50, "", Sling }),
            ("Ferry", 1f, new[] { "", "", "", "", "", "", "" }),
        };
        const string Default = "Air Assault";
        /// <summary>Offered in the preset menu only, see MV75Menu.</summary>
        internal static StandardLoadout[] MenuOnly { get; private set; } = Array.Empty<StandardLoadout>();
        internal static StandardLoadout Ferry => MenuOnly.FirstOrDefault(r => r.Name == "Ferry");

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var pylonOptions = AccessTools.Field(typeof(Hardpoint), "pylonOptions") ?? throw new MissingFieldException("Hardpoint", "pylonOptions");
            // side -1 left, 1 right, 0 middle. Hardpoint 0 of a pair is the left one.
            Hardpoint Point(Station at, int side)
            {
                string tail = side == 0 ? "" : side < 0 ? "L" : "R", owner = at.Part.EndsWith("_") ? at.Part + tail : at.Part;
                if (!parts.TryGetValue(owner, out var part)) throw new KeyNotFoundException("station " + at.Name + " needs the part " + owner);
                var t = new GameObject("MV75_Station_" + at.Name + (side == 0 ? "" : "_" + tail)).transform;
                t.SetParent(part.transform, false);
                float turn = side < 0 ? -1 : 1;                     // yaw is outward
                t.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(turn * at.X, at.H, Rig.Datum - at.S)),
                    a.transform.rotation * Quaternion.Euler(at.Pitch, turn * at.Yaw, 0));
                var h = new Hardpoint { part = part, transform = t, HardpointIndex = at.Cells[side > 0 ? 1 : 0], bayDoors = Array.Empty<BayDoor>(),
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
                pylonOptions.SetValue(h, Array.CreateInstance(pylonOptions.FieldType.GetElementType(), 0));
                return h;
            }
            Hardpoint[] All(Station at) => at.Pair ? new[] { Point(at, -1), Point(at, 1) } : new[] { Point(at, 0) };
            var points = new[] {
                All(PayloadCatalog.Nose), new[] { Point(PayloadCatalog.Stub, -1) }, new[] { Point(PayloadCatalog.Stub, 1) },
                All(PayloadCatalog.Tubes), All(PayloadCatalog.DoorGun), All(PayloadCatalog.Cabin), All(PayloadCatalog.Hook) };
            a.weaponManager.hardpointSets = points.Select((p, i) => new HardpointSet {
                name = Names[i], SymmetryName = i == StubL || i == StubR ? PylonPair : Names[i], SymmetryWithPrev = i == StubR,
                hardpoints = p.ToList(), weaponOptions = new List<WeaponMount> { null }, precludingHardpointSets = new List<byte>() }).ToArray();
            PylonRack.Install(a, parts);
            Offer(book, a, a.definition.aircraftParameters, false);
        }

        internal static void Armory(Encyclopedia book, AircraftDefinition def) =>
            Offer(book, def.unitPrefab.GetComponent<Aircraft>(), def.aircraftParameters, PayloadBuilder.HasArmory(book));

        static bool FromArmory(string key) => key.StartsWith("ARMORY_", StringComparison.Ordinal) || key.StartsWith("KA52_", StringComparison.Ordinal) ||
            Array.Exists(PayloadCatalog.Scaled, s => s.key == key && !s.stock);

        /// <summary>Whether the cockpit door of a side (0 left, 1 right) can swing open past the store on its stub pylon. If not, the crew boards through the cabin.</summary>
        internal static bool CockpitDoorClear(Aircraft a, int side)
        {
            var store = a.weaponManager.hardpointSets[StubL + side].mount.WeaponMount;
            return !store || Array.IndexOf(PayloadCatalog.BlocksCockpitDoor, store.jsonKey) < 0;
        }

        /// <summary>Write the options of every set and all presets. A key that should exist and does not is an error in the log.</summary>
        static void Offer(Encyclopedia book, Aircraft a, AircraftParameters ap, bool armory)
        {
            var mounts = new Dictionary<string, WeaponMount>();
            foreach (var m in book.weaponMounts)
                if (m && !string.IsNullOrEmpty(m.jsonKey) && m.prefab && m.IsAllowed(false)) mounts[m.jsonKey] = m;
            var missing = new HashSet<string>();
            WeaponMount Get(string key)
            {
                if (mounts.TryGetValue(key, out var m)) return m;
                if ((armory || !FromArmory(key)) && missing.Add(key)) Log.Error("weapon mount " + key + " is missing or not allowed");
                return null;
            }
            var sets = a.weaponManager.hardpointSets;
            for (int s = 0; s < Count; s++)
            {
                var rows = sets[s].weaponOptions;
                rows.Clear();
                rows.Add(null);
                rows.AddRange(Options[s].Select(Get).Where(m => m));
            }
            var left = new List<string>();
            StandardLoadout[] Build((string name, float fuel, string[] load)[] rows)
            {
                var built = new List<StandardLoadout>(rows.Length);
                foreach (var row in rows)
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
                    if (full) built.Add(new StandardLoadout { Name = row.name, FuelRatio = row.fuel, loadout = Game035.Row(load) });
                    else left.Add(row.name);
                }
                return built.ToArray();
            }
            var presets = Build(Rows);
            MenuOnly = Build(MenuRows);
            var first = Array.Find(presets, r => r.Name == Default) ?? throw new InvalidOperationException("MV-75 preset " + Default + " is not available");
            ap.StandardLoadouts = presets;
            ap.DefaultPlayerLoadout = Copy(first.loadout);
            a.loadout = Copy(first.loadout);
            Log.Info((armory ? "Armory" : "stock") + " presets: " + string.Join(", ", presets.Concat(MenuOnly).Select(r => r.Name)) + (left.Count == 0 ? "" : "; left out: " + string.Join(", ", left)));
        }
        static Loadout Copy(Loadout l) => Game035.Row(l.Weapons());
    }
}
