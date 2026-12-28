using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace B1B
{
    /// <summary>
    /// Hardpoints and presets. Sets 0 to 2 are the bays A, B, C, sets 3 and 4 the pylon pairs, set 5 bays A and B as one
    /// 9.6 m bay with the bulkhead stowed. Set 5 rules out 0 and 1 and the other way round. The menu respects that by
    /// itself; the AI picker and the spawner do not, so both are guarded here.
    /// </summary>
    internal static class Fit
    {
        internal const int Joined = 5, JoinedIndex = 7;
        const float DoorTime = 2f;
        static readonly string[] Names = { "Bay A - forward", "Bay B - mid", "Bay C - aft", "Forward pylons", "Mid pylons", "Bays A+B joined" };

        // Name, fuel, then the mounts of sets 0..5 without their B1B_ prefix. "=" repeats bay A.
        // Empty 87.1 t, full fuel 88.45 t, limit 216.4 t: check_fit.ps1 adds up every row.
        // The two Max loads start at 171 t. With .80 fuel they weighed 190 and 180 t, too heavy for the 2,006 m of Maris.
        static readonly (string name, float fuel, string[] load)[] Rows = {
            ("Standard",         .50f, new[] { "BAY_GPO2P_X8", "=", "=", "", "", "" }),
            ("Carpet Bomb",      .55f, new[] { "BAY_PAB250_X28", "=", "=", "", "", "" }),
            ("General Purpose",  .55f, new[] { "BAY_GPO500_X8", "=", "=", "", "", "" }),
            ("Area Denial",      .55f, new[] { "BAY_GBM500LR_X10", "=", "=", "", "", "" }),
            ("Close Support",    .65f, new[] { "BAY_PAB250LR_X5", "BAY_GPO2P_X8", "BAY_GBM500LR_X10", "", "", "" }),
            ("Bunker Raid",      .60f, new[] { "BAY_GPO2P_X8", "=", "=", "EXT_GPO2P_X2", "EXT_GPO2P_X2", "" }),
            ("Glide Strike",     .70f, new[] { "BAY_GLIDEDART_X4", "=", "=", "", "", "" }),
            ("Precision",        .65f, new[] { "BAY_STORMBREAKER_X32", "=", "=", "", "", "" }),
            ("Stand-off",        .70f, new[] { "BAY_SPECTRE_X8", "=", "=", "", "", "" }),
            ("Stand-off Max",    .59f, new[] { "BAY_SPECTRE_X8", "=", "=", "EXT_SPECTRE_X2", "EXT_SPECTRE_X2", "" }),
            ("Maritime",         .70f, new[] { "BAY_SEAWRAITH_X8", "=", "=", "", "", "" }),
            ("Maritime Max",     .70f, new[] { "BAY_SEAWRAITH_X8", "=", "=", "EXT_SEAWRAITH_X2", "EXT_SEAWRAITH_X2", "" }),
            ("Decoy Strike",     .70f, new[] { "BAY_PHANTOM_X8", "BAY_SPECTRE_X8", "BAY_SPECTRE_X8", "", "", "" }),
            ("SEAD",             .70f, new[] { "BAY_SHRIKE_X8", "BAY_PHANTOM_X8", "BAY_SHRIKE_X8", "EXT_SHRIKE_X2", "", "" }),
            ("Hypersonic",       .75f, new[] { "BAY_SCRAMJET_X8", "=", "=", "EXT_SCRAMJET_X2", "EXT_SCRAMJET_X2", "" }),
            ("Rapid Response",   .70f, new[] { "", "", "BAY_SPECTRE_X8", "LAM_ARROWHEAD_X1", "", "FWD_ARROWHEAD_X4" }),
            ("Bunker Buster",    .65f, new[] { "", "", "BAY_GPO2P_X8", "LAM_HAMMERHEAD_X1", "", "FWD_HAMMERHEAD_X4" }),
        };
        /// <summary>Offered in the preset menu only: the AI draws from StandardLoadouts and must not fly empty.</summary>
        internal static StandardLoadout Ferry { get; private set; }

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var doors = StoreBay.Install(book, a, parts);
            var hub = parts["B1B"];
            var pylonOptions = AccessTools.Field(typeof(Hardpoint), "pylonOptions") ?? throw new MissingFieldException("Hardpoint", "pylonOptions");
            Hardpoint Point(int index, string owner, Vector3 at, BayDoor[] open)
            {
                var t = new GameObject("B1B_Station_" + index).transform;
                t.SetParent(parts[owner].transform, false);
                t.SetPositionAndRotation(a.transform.TransformPoint(at), a.transform.rotation);
                var h = new Hardpoint { part = hub, transform = t, HardpointIndex = index, bayDoors = open, doorOpenDuration = DoorTime,
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
                pylonOptions.SetValue(h, Array.CreateInstance(pylonOptions.FieldType.GetElementType(), 0));
                return h;
            }
            var none = Array.Empty<BayDoor>();
            Vector3 Bay(float s) => new Vector3(0, PayloadCatalog.DrumH, Rig.Datum - s);
            Vector3 Pylon(int k, int side) => new Vector3(side * PayloadCatalog.ExtX, PayloadCatalog.FootH, Rig.Datum - PayloadCatalog.PylonS[k]);
            var points = new[] {
                new[] { Point(0, StoreBay.Owners[0], Bay(PayloadCatalog.BayS[0]), doors[0]) },
                new[] { Point(1, StoreBay.Owners[1], Bay(PayloadCatalog.BayS[1]), doors[1]) },
                new[] { Point(2, StoreBay.Owners[2], Bay(PayloadCatalog.BayS[2]), doors[2]) },
                new[] { Point(3, "fuselage_F", Pylon(0, -1), none), Point(4, "fuselage_F", Pylon(0, 1), none) },
                new[] { Point(5, "fuselage_F", Pylon(1, -1), none), Point(6, "fuselage_F", Pylon(1, 1), none) },
                new[] { Point(JoinedIndex, "fuselage_F", Bay(PayloadCatalog.FwdMidS), doors[0].Concat(doors[1]).ToArray()) } };
            a.weaponManager.hardpointSets = points.Select((p, i) => new HardpointSet {
                name = Names[i], SymmetryName = Names[i], hardpoints = p.ToList(), weaponOptions = new List<WeaponMount> { null },
                precludingHardpointSets = i == Joined ? new List<byte> { 0, 1 } : i < 2 ? new List<byte> { Joined } : new List<byte>() }).ToArray();

            var control = a.gameObject.AddComponent<BayController>();
            control.aircraft = a;
            control.doors = doors.SelectMany(d => d).ToArray();
            control.leaves = control.doors.Select((d, i) => StoreBay.Find(parts[StoreBay.Owners[i / 2]].transform, "B1B_Bay" + StoreBay.Codes[i / 2] + (i % 2 == 0 ? "_L" : "_R"))).ToArray();
            control.zones = new[] { 0, 1, 2, 4, 4, 3 };
            control.sections = new[] { 0, 1, 2, 0, 0, 0 }.Select(b => parts[StoreBay.Owners[b]]).ToArray();
            control.bulkhead = StoreBay.Find(parts["fuselage_F"].transform, "B1B_Bulkhead");
            control.bulkheadSlide = RigFrames.Slide(a.transform, control.bulkhead, "B1B_Bulkhead");
            control.pylons = new[] { 0, 1 }.SelectMany(k => new[] { -1, 1 }.Select(s => PylonRack.Node(a, parts["fuselage_F"], k, s))).ToArray();

            var ap = a.definition.aircraftParameters;
            ap.StandardLoadouts = Array.Empty<StandardLoadout>();
            Ferry = Row("Ferry", 1, new WeaponMount[Names.Length]);
            Offer(book, a.weaponManager.hardpointSets, ap, false);
            // The game starts an aircraft without a saved loadout from entry 1.
            Game035.Default(ap, new List<Loadout> { Copy(Ferry.loadout), Copy(ap.StandardLoadouts.First(r => r.Name == "Standard").loadout) });
            a.loadout = Copy(ap.DefaultPlayerLoadout);
        }

        internal static void Armory(Encyclopedia book, AircraftDefinition def) =>
            Offer(book, def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets, def.aircraftParameters, true);

        /// <summary>Put every built mount into its sets, then add each preset whose mounts are all there.</summary>
        static void Offer(Encyclopedia book, HardpointSet[] sets, AircraftParameters ap, bool west)
        {
            var mounts = new Dictionary<string, WeaponMount>();
            foreach (var m in book.weaponMounts)
                if (m && m.jsonKey != null && m.jsonKey.StartsWith("B1B_", StringComparison.Ordinal) && m.IsAllowed(false)) mounts[m.jsonKey] = m;
            bool expected = !west || PayloadBuilder.HasArmory(book);
            foreach (var spec in PayloadCatalog.Mounts.Where(s => s.West == west))
            {
                if (!mounts.TryGetValue(spec.Key, out var m))
                {
                    if (expected) Debug.LogError("[B-1B] Weapon mount " + spec.Key + " is missing. Presets that need it are left out.");
                    continue;
                }
                var into = spec.Zone == 0 ? new[] { 0, 1, 2 } : spec.Zone == 1 ? new[] { Joined } : spec.Key.StartsWith("B1B_LAM_", StringComparison.Ordinal) ? new[] { 3 } : new[] { 3, 4 };
                foreach (int s in into) if (!sets[s].weaponOptions.Contains(m)) sets[s].weaponOptions.Add(m);
            }
            var presets = ap.StandardLoadouts.ToDictionary(r => r.Name);
            foreach (var row in Rows)
            {
                if (presets.ContainsKey(row.name)) continue;
                var keys = row.load.Select(k => k == "=" ? row.load[0] : k).ToArray();
                if (keys.All(k => k.Length == 0 || mounts.ContainsKey("B1B_" + k)))
                    presets[row.name] = Row(row.name, row.fuel, keys.Select(k => k.Length == 0 ? null : mounts["B1B_" + k]).ToArray());
            }
            ap.StandardLoadouts = Rows.Where(r => presets.ContainsKey(r.name)).Select(r => presets[r.name]).ToArray();
            if (!presets.ContainsKey("Standard")) throw new InvalidOperationException("B-1B standard load is not available");
            if (west && expected || !west) Debug.Log("[B-1B] Presets: " + string.Join(", ", ap.StandardLoadouts.Select(r => r.Name)));
        }
        static StandardLoadout Row(string name, float fuel, WeaponMount[] load) =>
            new StandardLoadout { Name = name, FuelRatio = fuel, loadout = Game035.Row(load.ToList()) };
        static Loadout Copy(Loadout l) => Game035.Row(l.Weapons().ToList());

        // ---- one forward load at a time, also for the AI and for saved loadouts --------------------------------------
        internal static void Guard(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(WeaponManager), "SelectAIAircraftWeapons"), postfix: new HarmonyMethod(typeof(Fit), nameof(OneForwardLoad)));
            harmony.Patch(AccessTools.Method(typeof(WeaponManager), "LoadHardpointSet"), prefix: new HarmonyMethod(typeof(Fit), nameof(NotBoth)));
        }
        static bool Ours(Aircraft a) => Plugin.Definition && a && a.definition == Plugin.Definition;
        static void OneForwardLoad(Aircraft ___aircraft, Loadout __result)
        {
            if (!Ours(___aircraft) || __result == null || __result.Weapons().Count <= Joined) return;
            // __result was made for this call. The joined bay is the exception, so the AI uses it one time in five.
            var w = __result.mounts;
            if (w[Joined].WeaponMount && UnityEngine.Random.value < .2f) w[0] = w[1] = Loadout.Mount.Empty; else w[Joined] = Loadout.Mount.Empty;
        }
        static void NotBoth(Aircraft ___aircraft, HardpointSet hardpointSet, ref Loadout.Mount mount)
        {
            if (!mount.WeaponMount || !Ours(___aircraft)) return;
            var sets = ___aircraft.weaponManager.hardpointSets;
            if (sets.Length > Joined && hardpointSet == sets[Joined] && (sets[0].mount.WeaponMount || sets[1].mount.WeaponMount)) mount = Loadout.Mount.Empty;
        }
    }
}
