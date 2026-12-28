using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// Hardpoint sets and presets. Places come from PayloadCatalog.g.cs (Source/pack_payloads.py proves that loads and lines of fire clear the aircraft),
    /// HardpointIndex is the cell of the donor's own weapon panel tacScreen_UtilityHelo1, 0 to 5: more would throw in PylonIndicator, -1 has no cell.
    /// The cabin is one hold for cargo or two halves for troops: cargo needs the way out over the ramp, so it excludes the troops and the ramp gun, as on the UH-90.
    /// The lists are written twice: with the stock mounts, and again after the Armory (Plugin.AfterContent). The second writing
    /// also takes out what the Armory's automatic attachment has added, so only mounts that passed the clearance check are offered.
    /// </summary>
    internal static class Fit
    {
        internal const int FwdGuns = 0, AftGuns = 1, RampGun = 2, Hold = 3, HoldFront = 4, HoldRear = 5, Hook = 6, StubL = 7, StubR = 8, Count = 9;
        static readonly string[] Names = { "Forward Guns", "Aft Window Guns", "Ramp Gun", "Cargo Hold", "Cargo Hold (Front)", "Cargo Hold (Rear)", "Cargo Hook", "Left Stub Pylon", "Right Stub Pylon" };
        const string PylonPair = "Stub Pylons";
        static readonly byte[][] Excludes = {
            new byte[0], new byte[0], new byte[] { Hold }, new byte[] { RampGun, HoldFront, HoldRear }, new byte[] { Hold }, new byte[] { Hold }, new byte[0], new byte[0], new byte[0] };

        const string N = "ARMORY_NORTH_", D50 = PayloadBuilder.DoorGun, D40 = PayloadBuilder.DoorGrenades, MenF = PayloadBuilder.SquadFront, MenR = PayloadBuilder.SquadRear,
            Sling = "CargoHook", Cargo = "UnitCargo",
            Hellfire = N + "SPINDLE|AGM1_quad", Jagm = N + "BELLTHORN|ATGM1_quad", Rockets = "KA52_B8V20_S8|RocketPod1_triple",
            Stinger = N + "MIDGE|IRMS1_double", G20 = PayloadBuilder.GunPod;

        static readonly string[][] Options = {
            new[] { D50, D40 }, new[] { D50, D40 }, new[] { D50, D40 }, new[] { Cargo }, new[] { MenF }, new[] { MenR }, new[] { Sling }, PayloadCatalog.Pylon, PayloadCatalog.Pylon };

        // Name, fuel, then sets 0..8: full keys, first one that exists, Armory before stock; empty = nothing. The menu keeps this order.
        // The computer pilot draws at random from Rows. MenuRows are for the player only: it has no use for a hook, and supplies need somebody who waits for them.
        // Vehicle Lift is the counterpart of the vehicle loads that the UH-90 and the VL-49 offer their computer pilots (LCV25 Mixed Cargo, Repair): it lands or drops them near the enemy.
        static readonly (string name, float fuel, string[] load)[] Rows = {
            ("Troop Assault", .7f, new[] { D50, D50, D50, "", MenF, MenR, "", "", "" }),
            ("Armed Assault", .7f, new[] { D50, D40, D50, "", MenF, MenR, "", Rockets, Rockets }),
            ("Night Insertion", .9f, new[] { D50, D50, D50, "", MenF, "", "", Stinger, Stinger }),
            ("Gunship", .8f, new[] { D40, D50, D50, "", "", "", "", G20, G20 }),
            ("Rocket Gunship", .8f, new[] { D40, D50, D50, "", "", "", "", Rockets, Rockets }),
            ("Anti-Armor", .8f, new[] { D50, D50, D50, "", "", "", "", Hellfire, Hellfire }),
            ("Anti-Armor All-Weather", .8f, new[] { D50, D50, D50, "", "", "", "", Jagm, Jagm }),
            ("Vehicle Lift", .5f, new[] { D50, D50, "", Cargo, "", "", "", "", "" }),
        };
        static readonly (string name, float fuel, string[] load)[] MenuRows = {
            ("Heavy Sling", .4f, new[] { D50, "", "", "", "", "", Sling, "", "" }),
            ("Sling and Troops", .5f, new[] { D50, D50, D50, "", MenF, "", Sling, "", "" }),
            ("Supply Run", .7f, new[] { D50, D50, "", Cargo, "", "", "", "", "" }),
            ("Heavy Container", .5f, new[] { D50, D50, "", Cargo, "", "", "", "", "" }),
            ("Ferry", 1f, new[] { "", "", "", "", "", "", "", "", "" }),
        };
        // What stands in the hold in these presets, front to back in the order the game packs it.
        static readonly (string preset, string[] units)[] HoldLoads = {
            ("Supply Run", new[] { "MunitionsPallet2", "FuelContainer1", "MunitionsPallet2", "FuelContainer1" }),
            ("Heavy Container", new[] { "MunitionsPallet1" }),
            ("Vehicle Lift", new[] { "UGV1_grenade", "UGV1_SAM" }),
        };
        const string Default = "Troop Assault";
        /// <summary>Offered in the preset menu only, see MH47Menu.</summary>
        internal static StandardLoadout[] MenuOnly { get; private set; } = Array.Empty<StandardLoadout>();
        internal static StandardLoadout Ferry => MenuOnly.FirstOrDefault(r => r.Name == "Ferry");

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var pylonOptions = AccessTools.Field(typeof(Hardpoint), "pylonOptions") ?? throw new MissingFieldException("Hardpoint", "pylonOptions");
            Hardpoint Point(Station at)
            {
                if (!parts.TryGetValue(at.Part, out var part)) throw new KeyNotFoundException("station " + at.Name + " needs the part " + at.Part);
                var t = new GameObject("MH47_Station_" + at.Name).transform;
                t.SetParent(part.transform, false);
                var place = new Vector3(at.X, at.H, Rig.Datum - at.S);
                var way = Quaternion.Euler(0, at.Yaw, 0);
                if (at.Part == "ramp")
                {
                    // Its place is that on the level ramp; the prefab is built with the ramp shut, toe up.
                    var hinge = new Vector3(0, PayloadCatalog.RampH, Rig.Datum - PayloadCatalog.RampS);
                    var shut = Quaternion.Euler(PayloadCatalog.RampShut, 0, 0);
                    place = hinge + shut * (place - hinge);
                    way = shut * way;
                }
                t.SetPositionAndRotation(a.transform.TransformPoint(place), a.transform.rotation * way);
                var h = new Hardpoint { part = part, transform = t, HardpointIndex = at.Cell, bayDoors = Array.Empty<BayDoor>(),
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
                pylonOptions.SetValue(h, Array.CreateInstance(pylonOptions.FieldType.GetElementType(), 0));
                return h;
            }
            var ramp = a.GetComponentInChildren<CargoRamp>(true);
            if (!ramp) throw new InvalidOperationException("MH-47 has no cargo ramp");
            var hold = Point(PayloadCatalog.Hold);
            hold.bayDoors = new BayDoor[] { ramp };
            hold.doorOpenDuration = 4f;
            hold.editorCameraPoint = Rigging.Find("Cargo Bay Rear Cam");
            // The ramp counts as open when it slopes as in flight, a little below level: before that a long load would touch it on its way out.
            var plane = Rigging.Find("rampSurfaceNormal");
            if (!plane) throw new InvalidOperationException("MH-47 ramp has no surface node");
            float open = (PayloadCatalog.RampShut - PayloadCatalog.RampAir - 1f) * Mathf.Deg2Rad;
            plane.rotation = a.transform.rotation * Quaternion.LookRotation(new Vector3(0, -Mathf.Sin(open), Mathf.Cos(open)), Vector3.up);
            var points = new[] {
                new[] { Point(PayloadCatalog.GunFL), Point(PayloadCatalog.GunFR) }, new[] { Point(PayloadCatalog.GunAL), Point(PayloadCatalog.GunAR) }, new[] { Point(PayloadCatalog.GunRamp) },
                new[] { hold }, new[] { Point(PayloadCatalog.HoldF) }, new[] { Point(PayloadCatalog.HoldR) }, new[] { Point(PayloadCatalog.Hook) },
                new[] { Point(PayloadCatalog.StubL) }, new[] { Point(PayloadCatalog.StubR) } };
            a.weaponManager.hardpointSets = points.Select((p, i) => new HardpointSet {
                name = Names[i], SymmetryName = i == StubL || i == StubR ? PylonPair : Names[i], SymmetryWithPrev = i == StubR,
                hardpoints = p.ToList(), weaponOptions = new List<WeaponMount> { null }, precludingHardpointSets = Excludes[i].ToList(),
                dimensions = i == Hold ? PayloadCatalog.HoldSize : Vector3.zero, massLimit = i == Hold ? PayloadCatalog.HoldMass : 0f }).ToArray();
            PylonRack.Install(a, parts);
            Offer(book, a, a.definition.aircraftParameters, false);
        }

        internal static void Armory(Encyclopedia book, AircraftDefinition def) =>
            Offer(book, def.unitPrefab.GetComponent<Aircraft>(), def.aircraftParameters, PayloadBuilder.HasArmory(book));

        static bool FromArmory(string key) => key.StartsWith("ARMORY_", StringComparison.Ordinal) || key.StartsWith("KA52_", StringComparison.Ordinal);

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
                    if (full) built.Add(new StandardLoadout { Name = row.name, FuelRatio = row.fuel, loadout = WithCargo(book, Game035.Row(load), row.name) });
                    else left.Add(row.name);
                }
                return built.ToArray();
            }
            var presets = Build(Rows);
            MenuOnly = Build(MenuRows);
            var first = Array.Find(presets, r => r.Name == Default) ?? throw new InvalidOperationException("MH-47 preset " + Default + " is not available");
            ap.StandardLoadouts = presets;
            ap.DefaultPlayerLoadout = Copy(first.loadout);
            a.loadout = Copy(first.loadout);
            Log.Info((armory ? "Armory" : "stock") + " presets: " + string.Join(", ", presets.Concat(MenuOnly).Select(r => r.Name)) + (left.Count == 0 ? "" : "; left out: " + string.Join(", ", left)));
        }
        static Loadout Copy(Loadout l) => Game035.Row(l.Weapons());
        // Encyclopedia.Lookup does not exist yet when the aircraft registers, so Loadout.DebugCopyRuntimeToInspector fails on a row that carries units:
        // the definitions come from the lists, and the serialized half is written here.
        static Loadout WithCargo(Encyclopedia book, Loadout l, string preset)
        {
            var row = Array.Find(HoldLoads, r => r.preset == preset);
            if (row.units == null) return l;
            var known = book.vehicles.Cast<UnitDefinition>().Concat(book.otherUnits).Concat(book.scenery).Concat(book.buildings).Where(d => d).ToArray();
            var units = row.units.Select(k => Array.Find(known, d => d.jsonKey == k) ?? throw new InvalidOperationException("MH-47 preset " + preset + ": no unit " + k)).ToList();
            l.mounts[Hold] = new Loadout.Mount(l.mounts[Hold].WeaponMount, new CargoLoad(units));
            var serialized = Fields.Get<List<Loadout.InspectorMount>>(l, "_mounts");
            var hold = serialized[Hold];
            hold.CargoLoad = new Loadout.InspectorCargoLoad { Units = units };
            serialized[Hold] = hold;
            return l;
        }
    }
}
