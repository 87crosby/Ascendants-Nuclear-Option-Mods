using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace F15EX
{
    /// <summary>
    /// Hardpoints, weapon options and presets: rulings R42-R46, table T3, amendments A3, A4 and A21. Hardpoint 0 of a pair is the left one, names
    /// end in _L and _R. Every hardpoint names its real carrier, so the game itself drops the stores of a lost part. HardpointIndex is the
    /// cell of the donor's weapon panel, 1 to 7: more would throw in PylonIndicator.
    /// Source/QA/stores.py and check_fit.py read the literals of this file: keep keys, places and rows in this form.
    /// </summary>
    internal static class Fit
    {
        internal const int Gun = 0, OuterRails = 1, InnerRails = 2, WingPylons = 3, Conformal = 4, CentreLine = 5, Count = 6;
        static readonly string[] Names = { "Internal cannon", "Outer wing rails", "Inner wing rails", "Wing pylons", "Conformal tanks", "Centre line" };
        // W = Armory, stock game without a letter, T and L = private mounts of PayloadCatalog (conformal tank, centre line) that carry the same rounds.
        const string G = "gun_20mm_internal_500", W = "ARMORY_WEST_", T = "F15EX_CFT_", L = "F15EX_CL_";

        static readonly string[] Rails = { W + "SIDEARM", W + "LANCER", W + "JAVELIN", "AAM3_single", "AAM2_single", "AAM4_single" };
        // The US weapons of Armory 2.6.0 hang here with one mount each: the release flights take one per weapon and set (QA/Stores.cs).
        static readonly string[] Pylons = {
            W + "SPECTRE", W + "SEAWRAITH", W + "SHRIKE", W + "PHANTOM", W + "PHANTOM_x2", W + "GLIDEDART_x2", W + "STORMBREAKER_x4", W + "SCRAMJET",
            W + "GUNSLINGER", W + "GUNSLINGER_x2", W + "LANCER_x2", W + "JAVELIN_x2", W + "VALKYRIE",
            W + "SDB1_x4", W + "PAVEWAY_x2", W + "QUICKSINK", W + "HARPOON_light", W + "SLAM_ER", W + "MAVERICK", W + "APKWS_pod4", W + "MAKO_light",
            "bomb_penetrator1_mount", "bomb_500_single", "bomb_500_double", "bomb_500_glide_single", "bomb_250_single", "bomb_250_triple",
            "bomb_250_glide_single", "bomb_250_glide_double", "bomb_glide1_triple", "AShM2_single", "ARM1_single", "AAM2_double", "AAM4_double",
            "nuclearBomb1_external" };
        static readonly string[] Tanks = {
            T + "LANCER_X2", T + "JAVELIN_X2", T + "SPECTRE_X1", T + "GLIDEDART_X2", T + "STORMBREAKER_X8", T + "SDB1_X8", T + "VALKYRIE_X1",
            T + "SCYTHE_X2", T + "SCIMITAR_X2", T + "AUGER_X1", T + "GPO500_X2", T + "GBM500LR_X1", T + "PAB250_X6", T + "PAB250LR_X6",
            T + "PAB80LR_X8", T + "AGM99_X1", T + "GPON_X1" };
        static readonly string[] Centre = {
            L + "ARROWHEAD_X1", L + "HAMMERHEAD_X1", W + "SCRAMJET", W + "SPECTRE", W + "SEAWRAITH", W + "SHRIKE", W + "GUNSLINGER_x2", W + "LANCER_x2",
            W + "JAVELIN_x2", W + "STORMBREAKER_x4", W + "GLIDEDART", W + "VALKYRIE",
            W + "SDB1_x4", W + "PAVEWAY", W + "GBU72", W + "QUICKSINK", W + "HARPOON_light",
            "bomb_penetrator1_mount", "bomb_500_glide_single", "nuclearBomb1_external" };
        /// <summary>Options of every set in menu order.</summary>
        static readonly string[][] Options = { new[] { G }, Rails, Rails, Pylons, Tanks, Centre };

        // Name, fuel, then sets 0 to 5. | = the next choice when the key before it does not exist: Armory first, then the stock game. Empty = nothing.
        // A - at the end: the set may stay empty. A preset appears only when every other set that names a store can fill it.
        const string Sidearm = W + "SIDEARM|AAM3_single", Lancer = W + "LANCER|AAM2_single", Javelin = W + "JAVELIN|AAM4_single",
            Lancers = T + "LANCER_X2|" + T + "SCYTHE_X2", Javelins = T + "JAVELIN_X2|" + T + "SCIMITAR_X2", Auger = "bomb_penetrator1_mount";
        static readonly (string name, float fuel, string[] load)[] Rows = {
            ("Air Superiority", .8f, new[] { G, Sidearm, Lancer, "", Lancers, "" }),
            ("Missile Truck", .8f, new[] { G, Lancer, Lancer, "", Lancers, "" }),
            ("Long Range Intercept", 1f, new[] { G, Sidearm, Javelin, "", Javelins, "" }),
            ("Missile Truck 18", .9f, new[] { G, Sidearm, Lancer, W + "LANCER_x2|AAM2_double", Lancers, W + "LANCER_x2|-" }),
            ("Fleet Defence", 1f, new[] { G, Sidearm, W + "LANCER|AAM4_single", W + "GUNSLINGER_x2|AAM4_double", Lancers, "" }),
            ("Stand-off Strike", 1f, new[] { G, Sidearm, Lancer, W + "SPECTRE|AShM2_single", T + "SPECTRE_X1|" + T + "AGM99_X1", W + "SPECTRE|-" }),
            ("Maritime Strike", 1f, new[] { G, Sidearm, Lancer, W + "SEAWRAITH|AShM2_single", Lancers, W + "SEAWRAITH|-" }),
            ("Harpoon Strike", 1f, new[] { G, Sidearm, Lancer, W + "HARPOON_light", Lancers, W + "HARPOON_light" }),
            ("SEAD", .9f, new[] { G, Sidearm, Lancer, W + "SHRIKE|ARM1_single", Lancers, "" }),
            ("Decoy and SEAD", .9f, new[] { G, Sidearm, Lancer, W + "PHANTOM_x2", Lancers, W + "SHRIKE" }),
            ("Precision Swarm", .8f, new[] { G, Sidearm, Lancer, W + "STORMBREAKER_x4|bomb_glide1_triple", T + "STORMBREAKER_X8|" + T + "PAB80LR_X8", W + "STORMBREAKER_x4|-" }),
            ("Small Diameter Bombs", .8f, new[] { G, Sidearm, Lancer, W + "SDB1_x4", T + "SDB1_X8", W + "SDB1_x4" }),
            ("Heavy Strike", .8f, new[] { G, Sidearm, Lancer, Auger, T + "AUGER_X1", Auger }),
            ("Guided Bombs", .8f, new[] { G, Sidearm, Lancer, "bomb_250_glide_double", T + "PAB250LR_X6", "" }),
            ("Glide Strike", .9f, new[] { G, Sidearm, Lancer, W + "GLIDEDART_x2|bomb_500_glide_single", T + "GLIDEDART_X2|" + T + "GBM500LR_X1", W + "GLIDEDART|bomb_500_glide_single" }),
            ("Hypersonic Strike", 1f, new[] { G, Sidearm, Lancer, "", Lancers, L + "ARROWHEAD_X1" }),
            ("Scramjet Strike", 1f, new[] { G, Sidearm, Lancer, W + "SCRAMJET", Lancers, W + "SCRAMJET" }),
            ("Bunker Buster", .8f, new[] { G, Sidearm, Lancer, Auger, Lancers, W + "GBU72|" + L + "HAMMERHEAD_X1|" + Auger }),
            ("Nuclear Strike", 1f, new[] { G, Sidearm, Lancer, W + "VALKYRIE|nuclearBomb1_external", Javelins, "" }),
        };
        const string Default = "Air Superiority";
        /// <summary>Offered in the preset menu only: the AI draws from StandardLoadouts and must not fly empty.</summary>
        internal static StandardLoadout Ferry { get; private set; }

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var pylonOptions = AccessTools.Field(typeof(Hardpoint), "pylonOptions") ?? throw new MissingFieldException("Hardpoint", "pylonOptions");
            // Metres of table T3: x right, s aft of the nose tip, h above the nose-tip waterline; roll in degrees about the flight direction.
            Hardpoint Point(string name, int index, string owner, float x, float h, float s, float roll)
            {
                var t = new GameObject("F15EX_Station_" + name).transform;
                t.SetParent(parts[owner].transform, false);
                t.SetPositionAndRotation(a.transform.TransformPoint(Flight.Point(x, s, h)), a.transform.rotation * Quaternion.Euler(0f, 0f, roll));
                // None of these may be null: the game walks through all of them at the first spawn. No weapon doors: the gun only asks for an empty list.
                var p = new Hardpoint { part = parts[owner], transform = t, HardpointIndex = index, bayDoors = Array.Empty<BayDoor>(),
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
                pylonOptions.SetValue(p, Array.CreateInstance(pylonOptions.FieldType.GetElementType(), 0));
                return p;
            }
            Hardpoint[] Pair(string name, int left, int right, string owner, float x, float h, float s) => new[] {
                Point(name + "_L", left, owner + "L", -x, h, s, 0f), Point(name + "_R", right, owner + "R", x, h, s, 0f) };
            // Two rails on each pylon, one on either side. A missile hangs along -y of its hardpoint: on the side towards +x that needs a roll of +90,
            // towards -x of -90, on both wings (Fighter1 carries its wing tip missiles the same way).
            Hardpoint[] Rail(string name, string owner, float inside, float outside, float h, float s) => new[] {
                Point(name + "Out_L", 7, owner + "L", -outside, h, s, -90f), Point(name + "Out_R", 1, owner + "R", outside, h, s, 90f),
                Point(name + "In_L", 7, owner + "L", -inside, h, s, 90f), Point(name + "In_R", 1, owner + "R", inside, h, s, -90f) };
            var points = new[] {
                // The stock mount draws its flash .764 m in front of and .038 m over this point and starts the shells 3 m in front of it: that puts
                // the flash at the drawn muzzles (x 1.70, h .68, s 7.75) and the shells into free air ahead of the port, on the same line.
                new[] { Point("Gun", 4, "fuselage_F", 1.70f, .642f, 8.51f, 0f) },
                Rail("Outer", "wing2_", 4.035f, 4.165f, .20f, 11.5f),
                Rail("Inner", "wing1_", 2.755f, 2.885f, .22f, 10.3f),
                Pair("Wing", 6, 2, "wing1_", 2.82f, -.02f, 10.95f),
                Pair("Conformal", 3, 3, "cft_", 1.82f, -.72f, 11.43f),
                new[] { Point("Centre", 5, "F15EX", 0f, -.60f, 11.55f, 0f) } };
            a.weaponManager.hardpointSets = points.Select((p, i) => new HardpointSet {
                name = Names[i], SymmetryName = Names[i], hardpoints = p.ToList(), weaponOptions = new List<WeaponMount> { null },
                precludingHardpointSets = new List<byte>() }).ToArray();
            PylonRack.Install(a);

            var ap = a.definition.aircraftParameters;
            ap.StandardLoadouts = Array.Empty<StandardLoadout>();
            Offer(book, a, ap, false);
        }

        internal static void Armory(Encyclopedia book, AircraftDefinition def) =>
            Offer(book, def.unitPrefab.GetComponent<Aircraft>(), def.aircraftParameters, PayloadBuilder.HasArmory(book));

        /// <summary>
        /// Write the options of every set and all presets. Runs once with the stock mounts and once more after the content
        /// mods: the Armory puts copies into every set that holds a mount it knows, and they go here. Keys that should exist and do not make one error in the
        /// log; with an Armory older than package.py asks for that is all that happens, the presets take their next choice or stay away.
        /// </summary>
        static void Offer(Encyclopedia book, Aircraft a, AircraftParameters ap, bool armory)
        {
            var mounts = new Dictionary<string, WeaponMount>();
            foreach (var m in book.weaponMounts)
                if (m && !string.IsNullOrEmpty(m.jsonKey) && m.prefab && m.IsAllowed(false)) mounts[m.jsonKey] = m;
            var sets = a.weaponManager.hardpointSets;
            var missing = new List<string>();
            int strays = 0;
            for (int s = 0; s < Count; s++)
            {
                var offered = new List<WeaponMount>(Options[s].Length + 1) { null };
                foreach (var key in Options[s])
                    if (mounts.TryGetValue(key, out var m)) offered.Add(m);
                    else if ((armory || !FromArmory(key)) && !missing.Contains(key)) missing.Add(key);
                if (armory) strays += sets[s].weaponOptions.Count(m => m && !offered.Contains(m));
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
                    if (row.load[s].Length == 0) continue;
                    var choice = row.load[s].Split('|');
                    load[s] = choice.Select(k => sets[s].weaponOptions.Find(m => m && m.jsonKey == k)).FirstOrDefault(m => m);
                    full &= load[s] || choice[choice.Length - 1] == "-";
                }
                if (full) presets.Add(Row(row.name, row.fuel, load)); else left.Add(row.name);
            }
            var first = presets.Find(r => r.Name == Default) ?? throw new InvalidOperationException("F-15EX preset " + Default + " is not available");
            ap.StandardLoadouts = presets.ToArray();
            Ferry = Row("Ferry", 1, new[] { mounts[G], null, null, null, null, null });
            // The game starts an aircraft without a saved loadout from entry 1.
            Game035.Default(ap, new List<Loadout> { Copy(Ferry.loadout), Copy(first.loadout) });
            a.loadout = Copy(first.loadout);
            Log.Info((armory ? "Armory" : "stock") + " loads: " + string.Join("+", sets.Select(s => s.weaponOptions.Count - 1)) + " options, " + strays + " strays removed, " +
                presets.Count + " presets: " + string.Join(", ", presets.Select(r => r.Name)) + (left.Count == 0 ? "" : "; left out: " + string.Join(", ", left)));
        }
        /// <summary>Exists only while the Armory is installed.</summary>
        static bool FromArmory(string key) => key.StartsWith("ARMORY_", StringComparison.Ordinal) || PayloadCatalog.Mounts.Any(m => m.West && m.Key == key);
        static StandardLoadout Row(string name, float fuel, WeaponMount[] load) =>
            new StandardLoadout { Name = name, FuelRatio = fuel, loadout = Game035.Row(load.ToList()) };
        static Loadout Copy(Loadout l) => Game035.Row(l.Weapons().ToList());
    }
}
