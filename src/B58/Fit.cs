using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace B58
{
    /// <summary>
    /// Hardpoint sets, weapon options and presets (Design/CONTRACT.md section 5). The long store hangs in both bays, the pod covers the doors: those sets
    /// exclude each other, and Guard keeps the AI and saved loadouts to it. Every weapon hangs on a private mount of PayloadCatalog; which set offers it is the
    /// zone of its row, so a weapon that does not fit has no row and is not offered. The pod and its loads come from BellyPod.cs and DroneSets.cs.
    /// HardpointIndex is the cell of the donor's weapon panel (FitDisplay.cs): 9 or more would throw in PylonIndicator.
    /// Source/QA/check_fit.py reads the literals of this file: keep keys, places and rows in this form.
    /// </summary>
    internal static class Fit
    {
        internal const int BayA = 0, BayB = 1, Long = 2, Pylons = 3, Pod = 4, Count = 5;
        static readonly string[] Names = { "Bay A (front)", "Bay B (rear)", "Long store, both bays", "Wing pylons", "Belly pod" };
        static readonly byte[][] Excludes = { new byte[] { Long, Pod }, new byte[] { Long, Pod }, new byte[] { BayA, BayB, Pod }, new byte[0], new byte[] { BayA, BayB, Long } };
        // Stations of the hardpoints, metres: x right, s aft of the nose tip, h above its waterline.
        const float BayAS = 13.85f, BayBS = 18.83f, LongS = 16.34f, BayH = .50f, PylonX = 1.95f, PylonS = 19.30f, PylonH = .20f;

        // Name, fuel, then Bay A, Bay B, long store, pylons, pod. "=": as Bay A. |: the next choice when the mount before it does not exist, Armory first, then
        // the stock game. Empty = nothing. A - at the end: the set may stay empty. A preset appears only when every other set that names a store can fill it.
        const string B = "B58_BAY_", L = "B58_LONG_", E = "B58_EXT_", P = "B58_POD_";
        const string Lancers = E + "LANCER_X2|" + E + "SCYTHE_X2", Javelins = E + "JAVELIN_X2|" + E + "SCIMITAR_X2";
        static readonly (string name, float fuel, string[] load)[] Rows = {
            ("Stand-off Strike", 1f, new[] { B + "SPECTRE_X4|" + B + "ALMC450_X1", "=", "", E + "SPECTRE_X2|" + E + "ALMC450_X1", "" }),
            ("Missile Raid", 1f, new[] { B + "BARRACUDA_X6|" + B + "AGM99_X6", "=", "", E + "BARRACUDA_X2|" + E + "AGM99_X2", "" }),
            ("Maritime Strike", 1f, new[] { B + "SEAWRAITH_X4|" + B + "ASHM300_X2", "=", "", E + "SEAWRAITH_X2|" + E + "ASHM300_X2", "" }),
            ("Ship Breaker", 1f, new[] { B + "QUICKSINK_X4", B + "SLAM_X4", "", E + "HARPOON_X2", "" }),
            ("SEAD", 1f, new[] { B + "SIAW_X6|" + B + "ARAD116_X4", "=", "", E + "SHRIKE_X2|" + E + "ARAD116_X2", "" }),
            ("Decoy Strike", 1f, new[] { B + "PHANTOM_X6", B + "SPECTRE_X4", "", E + "SHRIKE_X2", "" }),
            ("Heavy Penetration", .9f, new[] { B + "AUGER_X4", "=", "", E + "AUGER_X2", "" }),
            ("Bunker Buster", 1f, new[] { "", "", L + "GBU72_X2", E + "AUGER_X2", "" }),
            ("Carpet Bomb", .8f, new[] { B + "PAB250_X24", "=", "", E + "PAB250_X4", "" }),
            ("General Purpose", .9f, new[] { B + "GPO500_X4", "=", "", E + "GPO500_X2", "" }),
            ("Area Denial", .9f, new[] { B + "HAILSTORM_X6", "=", "", E + "HAILSTORM_X2", "" }),
            ("Precision Swarm", .9f, new[] { B + "STORMBREAKER_X32|" + B + "PAB80LR_X24", "=", "", E + "STORMBREAKER_X8|" + E + "PAB80LR_X4", "" }),
            ("Precision Strike", .9f, new[] { B + "PAVEWAY_X6|" + B + "GBM500LR_X4", "=", "", E + "PAVEWAY_X2|" + E + "GBM500LR_X2", "" }),
            ("Glide Strike", 1f, new[] { B + "GLIDEDART_X8|" + B + "PAB250LR_X16", "=", "", E + "GLIDEDART_X2|" + E + "PAB250LR_X2", "" }),
            ("Hypersonic Strike", 1f, new[] { B + "SCRAMJET_X3|" + B + "TUSKO_X2", B + "MAKO_X6|" + B + "TUSKO_X2", "", E + "SCRAMJET_X2|" + E + "TUSKO_X2", "" }),
            ("Rapid Response", 1f, new[] { "", "", L + "ARROWHEAD_X1|" + L + "PILEDRIVER_X1", Lancers, "" }),
            ("Bunker Raid", 1f, new[] { "", "", L + "HAMMERHEAD_X6", Lancers, "" }),
            ("Nuclear Strike", 1f, new[] { B + "VALKYRIE_X2|" + B + "GPON_X2", "=", "", Lancers, "" }),
            ("Strategic Nuclear", 1f, new[] { "", "", L + "SENTINEL_X2|" + L + "ALND4_X1", Lancers, "" }),
            ("Patrol", 1f, new[] { "", "", "", Lancers, "" }),
            ("Long Range Patrol", 1f, new[] { B + "JAVELIN_X8|" + B + "SCIMITAR_X8", "", "", Javelins, "" }),
            ("Drone Strike", 1f, new[] { "", "", "", Lancers, DroneSets.Default }),
            ("Drone SEAD", 1f, new[] { "", "", "", E + "SHRIKE_X2|" + E + "ARAD116_X2", DroneSets.Default }),
            ("Drone Stand-off", 1f, new[] { "", "", "", E + "SPECTRE_X2|" + E + "AGM99_X2", P + "STANDOFF|" + P + "GLIDE" }),
        };
        const string Default = "Stand-off Strike";
        /// <summary>Stock mounts that hang on the pylons as they are (AS_IS of Source/pack_payloads.py).</summary>
        static readonly string[] AsItIs = { "JammingPod1" };
        /// <summary>Offered in the preset menu only: the AI draws from StandardLoadouts and must not fly empty.</summary>
        internal static StandardLoadout Ferry { get; private set; }

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var pylonOptions = AccessTools.Field(typeof(Hardpoint), "pylonOptions") ?? throw new MissingFieldException("Hardpoint", "pylonOptions");
            Hardpoint Point(string name, int index, string owner, float x, float h, float s, params BayDoor[] doors)
            {
                var t = new GameObject("B58_Station_" + name).transform;
                t.SetParent(parts[owner].transform, false);
                t.SetPositionAndRotation(a.transform.TransformPoint(Flight.Point(x, s, h)), a.transform.rotation);
                // None of these may be null: the game walks through all of them at the first spawn.
                var p = new Hardpoint { part = parts[owner], transform = t, HardpointIndex = index, bayDoors = doors, doorOpenDuration = StoreBay.DoorTime,
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
                pylonOptions.SetValue(p, Array.CreateInstance(pylonOptions.FieldType.GetElementType(), 0));
                return p;
            }
            var bays = StoreBay.Install(book, a);
            // The pod set comes finished with its hardpoint, doors and loads. Without the drone an empty one of the same name stands in, so that the numbers of the sets never change.
            var pod = BellyPod.Set(a, parts["B58"]) ?? new HardpointSet { name = Names[Pod], SymmetryName = Names[Pod], hardpoints = new List<Hardpoint> { Point("Pod", FitDisplay.Pod, "B58", 0f, -.12f, LongS) }, weaponOptions = new List<WeaponMount> { null } };
            pod.precludingHardpointSets = Excludes[Pod].ToList();
            var points = new[] {
                new List<Hardpoint> { Point("BayA", FitDisplay.Front, "B58", 0f, BayH, BayAS, bays[0]) },
                new List<Hardpoint> { Point("BayB", FitDisplay.Rear, "B58", 0f, BayH, BayBS, bays[1]) },
                new List<Hardpoint> { Point("Long", FitDisplay.Middle, "B58", 0f, BayH, LongS, bays[0].Concat(bays[1]).ToArray()) },
                new List<Hardpoint> { Point("Pylon_L", FitDisplay.Left, "wing1_L", -PylonX, PylonH, PylonS), Point("Pylon_R", FitDisplay.Right, "wing1_R", PylonX, PylonH, PylonS) } };
            a.weaponManager.hardpointSets = points.Select((p, i) => new HardpointSet { name = Names[i], SymmetryName = Names[i], hardpoints = p,
                weaponOptions = new List<WeaponMount> { null }, precludingHardpointSets = Excludes[i].ToList() }).Append(pod).ToArray();
            PylonRack.Install(a);

            var ap = a.definition.aircraftParameters;
            ap.StandardLoadouts = Array.Empty<StandardLoadout>();
            Offer(book, a, ap, false);
        }

        internal static void Armory(Encyclopedia book, AircraftDefinition def) =>
            Offer(book, def.unitPrefab.GetComponent<Aircraft>(), def.aircraftParameters, PayloadBuilder.HasArmory(book));

        /// <summary>
        /// Write the options of every set and all presets. Runs once with the stock mounts and once more after the content mods: the Armory puts copies
        /// into every set that holds a mount it knows, and they go here. Rows that should exist and do not make one error in the log; with an older Armory that is
        /// all that happens, the presets take their next choice or stay away.
        /// </summary>
        static void Offer(Encyclopedia book, Aircraft a, AircraftParameters ap, bool armory)
        {
            var mounts = new Dictionary<string, WeaponMount>();
            foreach (var m in book.weaponMounts)
                if (m && m.jsonKey != null && m.jsonKey.StartsWith("B58_", StringComparison.Ordinal) && m.prefab && m.IsAllowed(false)) mounts[m.jsonKey] = m;
            var sets = a.weaponManager.hardpointSets;
            var missing = new List<string>();
            int strays = 0;
            for (int s = 0; s < Count; s++)
            {
                var offered = new List<WeaponMount> { null };
                if (s == Pod) offered.AddRange(DroneSets.PodMounts().Where(m => m && m.IsAllowed(false)));
                else
                    foreach (var spec in PayloadCatalog.Mounts)
                    {
                        if (spec.Zone != (s == BayB ? BayA : s)) continue;                  // both bays are equal and take the same mounts
                        if (mounts.TryGetValue(spec.Key, out var m)) offered.Add(m);
                        else if ((armory || !spec.West) && !missing.Contains(spec.Key)) missing.Add(spec.Key);
                    }
                if (s == Pylons)
                    foreach (string key in AsItIs)
                        if (book.weaponMounts.Find(m => m && m.jsonKey == key && m.prefab && m.IsAllowed(false)) is WeaponMount stock) offered.Add(stock); else missing.Add(key);
                strays += sets[s].weaponOptions.Count(m => m && !offered.Contains(m));
                sets[s].weaponOptions.Clear();
                sets[s].weaponOptions.AddRange(offered);
            }
            if (missing.Count > 0) Log.Error("weapon mounts missing or not allowed" + (armory ? " (is the Armory up to date?): " : ": ") + string.Join(", ", missing));
            var presets = new List<StandardLoadout>(Rows.Length);
            var left = new List<string>();
            foreach (var row in Rows)
            {
                if (row.load.Length != Count) throw new InvalidOperationException("Preset " + row.name + " needs one entry per set");
                var load = new WeaponMount[Count];
                bool full = true;
                for (int s = 0; s < Count; s++)
                {
                    var choice = (row.load[s] == "=" ? row.load[BayA] : row.load[s]).Split('|');
                    if (choice[0].Length == 0) continue;
                    load[s] = choice.Select(k => sets[s].weaponOptions.Find(m => m && m.jsonKey == k)).FirstOrDefault(m => m);
                    full &= load[s] || choice[choice.Length - 1] == "-";
                }
                if (full) presets.Add(Row(row.name, row.fuel, load)); else left.Add(row.name);
            }
            var first = presets.Find(r => r.Name == Default) ?? throw new InvalidOperationException("B-58 preset " + Default + " is not available");
            ap.StandardLoadouts = presets.ToArray();
            Ferry = Row("Ferry", 1f, new WeaponMount[Count]);
            // The game starts an aircraft without a saved loadout from entry 1.
            Game035.Default(ap, new List<Loadout> { Copy(Ferry.loadout), Copy(first.loadout) });
            a.loadout = Copy(first.loadout);
            Log.Info((armory ? "Armory" : "stock") + " loads: " + string.Join("+", sets.Select(s => s.weaponOptions.Count - 1)) + " options, " + strays + " strays removed, " +
                presets.Count + " presets: " + string.Join(", ", presets.Select(r => r.Name)) + (left.Count == 0 ? "" : "; left out: " + string.Join(", ", left)));
        }
        static StandardLoadout Row(string name, float fuel, WeaponMount[] load) =>
            new StandardLoadout { Name = name, FuelRatio = fuel, loadout = Game035.Row(load.ToList()) };
        static Loadout Copy(Loadout l) => Game035.Row(l.Weapons().ToList());

        // ---- one load under the fuselage at a time, also for the AI and for saved loadouts ----------------------------------------------------------------

        /// <summary>The menu blocks excluded sets by itself. The random AI load fills every set, and a loadout of an older save or mission can hold anything.</summary>
        internal static void Guard(Harmony harmony)
        {
            HarmonyMethod Patch(string name) => new HarmonyMethod(typeof(Fit), name);
            harmony.Patch(AccessTools.Method(typeof(WeaponManager), "SelectAIAircraftWeapons") ?? throw new MissingMethodException("WeaponManager", "SelectAIAircraftWeapons"), postfix: Patch(nameof(OneLoad)));
            harmony.Patch(AccessTools.Method(typeof(WeaponManager), "LoadHardpointSet") ?? throw new MissingMethodException("WeaponManager", "LoadHardpointSet"), prefix: Patch(nameof(NotBoth)));
            DoorHold.Install(harmony);
            RoundClearance.Install(harmony);
        }
        static bool Ours(Aircraft a) => Plugin.Definition && a && a.definition == Plugin.Definition;
        static void OneLoad(Aircraft ___aircraft, Loadout __result)
        {
            if (!Ours(___aircraft) || __result == null || __result.mounts.Count < Count) return;
            // __result was made for this call. Mostly the two bays; the long store and the pod one time in six each.
            var w = __result.mounts;
            bool bays = w[BayA].WeaponMount || w[BayB].WeaponMount;
            float dice = UnityEngine.Random.value;
            int keep = w[Pod].WeaponMount && dice < 1f / 6f ? Pod : w[Long].WeaponMount && (dice < 1f / 3f || !bays) ? Long : bays ? BayA : Pod;
            foreach (int s in Excludes[keep]) w[s] = Loadout.Mount.Empty;
        }
        static void NotBoth(Aircraft ___aircraft, HardpointSet hardpointSet, ref Loadout.Mount mount)
        {
            if (!mount.WeaponMount || !Ours(___aircraft)) return;
            // The sets are filled in their order, after all of them were emptied: the first one that asks gets the room.
            var sets = ___aircraft.weaponManager.hardpointSets;
            int own = Array.IndexOf(sets, hardpointSet);
            if (own < 0 || own >= Count) return;
            foreach (int s in Excludes[own])
                if (s < own && sets[s].mount.WeaponMount) { mount = Loadout.Mount.Empty; return; }
        }
    }
}
