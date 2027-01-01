using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace BSO1
{
    /// <summary>
    /// Hardpoints and presets. Sets 0 to 3 are the launcher stations of the two long bays, set 4 the aft bay, sets 5 and 6 one full-length load
    /// in bay A or B, set 7 the station on the back for the radar fin. A full-length load rules out the two stations of its bay and the other way
    /// round. The menu respects that by itself; the AI picker and the spawner do not, so both are guarded here.
    /// </summary>
    internal static class Fit
    {
        internal const int Sets = 8, Aft = 4, LongA = 5, LongB = 6, Dorsal = 7;
        /// <summary>Limit for all stores and launchers inside, kg. Presets and AI loads keep to it.</summary>
        internal const float InternalLimit = 24000f;
        const float DoorTime = 2f, AiFin = .1f, AiLong = .3f;
        internal static readonly string[] Names = { "Forward bay, front", "Forward bay, rear", "Main bay, front", "Main bay, rear", "Aft missile bay",
            "Forward bay, full length", "Main bay, full length", "Dorsal station (radar fin)" };
        static readonly string[] Carriers = { "fuselage_F", "fuselage_F", "BSO1", "BSO1", "fuselage_R", "fuselage_F", "BSO1", "BSO1" };

        // Name, fuel, then the mounts of sets 0..7 without their BSO1_ prefix. check_fit.py adds up every row:
        // stores inside up to 24 t, take-off weight up to 168 t with 76 t empty and 70 t of fuel in full tanks.
        internal static readonly (string name, float fuel, string[] load)[] Rows = {
            // stock weapons only: complete without the Armory
            ("Standard",         .60f, new[] { "BAY_GBM500LR_X10", "BAY_GBM500LR_X10", "BAY_AGM99_X8", "BAY_AGM99_X8", "AFT_SCIMITAR_X14", "", "", "" }),
            ("General Purpose",  .55f, new[] { "BAY_GPO500_X8", "BAY_GPO500_X8", "BAY_GPO500_X8", "BAY_GPO500_X8", "AFT_SCIMITAR_X14", "", "", "" }),
            ("Carpet Bomb",      .55f, new[] { "BAY_PAB250_X28", "BAY_PAB250_X28", "BAY_PAB250_X28", "", "", "", "", "" }),
            ("Bunker Raid",      .55f, new[] { "BAY_GPO2P_X8", "", "BAY_GPO2P_X8", "BAY_GPO500_X8", "", "", "", "" }),
            ("Demolition",       .55f, new[] { "", "", "", "", "AFT_SCYTHE_X10", "LONG_DEMOLITION_X1", "LONG_DEMOLITION_X1", "" }),
            ("Glide Bombs",      .65f, new[] { "BAY_PAB250LR_X20", "BAY_PAB250LR_X20", "BAY_GBM500LR_X10", "", "AFT_PAB250LR_X12", "", "", "" }),
            ("Cruise Strike",    .75f, new[] { "BAY_ALMC450_X4", "BAY_ALMC450_X4", "BAY_ALMC450_X4", "BAY_ALMC450_X4", "AFT_SCIMITAR_X14", "", "", "" }),
            ("Sea Strike",       .75f, new[] { "BAY_ASHM300_X6", "BAY_ASHM300_X6", "BAY_ASHM300_X6", "BAY_TUSKO_X7", "AFT_SCIMITAR_X14", "", "", "" }),
            ("Ballistic Strike", .60f, new[] { "", "", "", "", "AFT_SCYTHE_X10", "LONG_PILEDRIVER_X4", "LONG_PILEDRIVER_X4", "" }),
            ("Radar Hunt",       .70f, new[] { "BAY_ARAD116_X8", "BAY_ARAD116_X8", "BAY_ARAD116_X8", "BAY_AGM99_X8", "AFT_SCIMITAR_X14", "", "", "" }),
            ("AWACS",            1.0f, new[] { "", "", "", "", "AFT_SCIMITAR_X14", "", "", "RADARFIN" }),
            // with the Armory
            ("Stand-off",        .70f, new[] { "BAY_SPECTRE_X8", "BAY_PHANTOM_X8", "BAY_SPECTRE_X8", "", "AFT_LANCER_X10", "", "", "" }),
            ("Maritime",         .65f, new[] { "BAY_SEAWRAITH_X8", "BAY_SEAWRAITH_X8", "BAY_SEAWRAITH_X8", "BAY_SEAWRAITH_X8", "AFT_LANCER_X10", "", "", "" }),
            ("Hypersonic Strike",.60f, new[] { "", "", "", "", "AFT_LANCER_X10", "LONG_ARROWHEAD_X4", "LONG_ARROWHEAD_X4", "" }),
            ("Rapid Response",   .65f, new[] { "BAY_SCRAMJET_X8", "BAY_SCRAMJET_X8", "BAY_THUNDERHEAD_X8", "", "AFT_JAVELIN_X14", "", "", "" }),
            ("SEAD",             .70f, new[] { "BAY_SHRIKE_X8", "BAY_SHRIKE_X8", "BAY_PHANTOM_X8", "BAY_GLIDEDART_X10", "AFT_JAVELIN_X14", "", "", "" }),
            ("Precision",        .65f, new[] { "BAY_STORMBREAKER_X32", "BAY_STORMBREAKER_X32", "BAY_GLIDEDART_X10", "BAY_GLIDEDART_X10", "AFT_STORMBREAKER_X24", "", "", "" }),
            ("Bunker Buster",    .65f, new[] { "", "", "", "", "AFT_LANCER_X10", "LONG_HAMMERHEAD_X4", "LONG_MOTHERLODE_X6", "" }),
            ("Interceptor",      .85f, new[] { "BAY_GUNSLINGER_X16", "BAY_LANCER_X16", "", "", "AFT_JAVELIN_X14", "", "LONG_HORIZON_X10", "" }),
            ("AWACS Interceptor",.90f, new[] { "", "", "", "", "AFT_GUNSLINGER_X12", "", "LONG_HORIZON_X10", "RADARFIN" }),
            ("AWACS Strike",     .75f, new[] { "BAY_SPECTRE_X8", "", "BAY_SPECTRE_X8", "", "AFT_LANCER_X10", "", "", "RADARFIN" }),
        };
        /// <summary>Offered in the preset menu only: the AI draws from StandardLoadouts and must not fly empty.</summary>
        internal static StandardLoadout Ferry { get; private set; }

        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            try { Build(book, a, parts); }
            catch { PayloadBuilder.Withdraw(book); throw; }         // Plugin.cs takes the prefabs away again
        }
        static void Build(Encyclopedia book, Aircraft a, Dictionary<string, UnitPart> parts)
        {
            var holder = Plugin.Holder;
            PayloadBuilder.RegisterStock(book, holder);
            RadarFin.Nose(a, parts["nose"]);
            try { RadarFin.Register(book, holder.transform, parts["fin"]); }
            catch (Exception ex) { Debug.LogError("[BSO-1] The radar fin is not on offer: " + ex); }        // the bays do not depend on it

            var doors = StoreBay.Install(book, a, parts);
            var hub = parts["BSO1"];
            var pylonOptions = AccessTools.Field(typeof(Hardpoint), "pylonOptions") ?? throw new MissingFieldException("Hardpoint", "pylonOptions");
            a.weaponManager.hardpointSets = Enumerable.Range(0, Sets).Select(i =>
            {
                int bay = StoreBay.OfSet[i];
                // Straight under the part: a mount with a part of its own (radar fin) looks for its carrier two steps up.
                var t = new GameObject("BSO1_Station_" + i).transform;
                t.SetParent(parts[Carriers[i]].transform, false);
                t.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(0, PayloadCatalog.StationH[i], Rig.Datum - PayloadCatalog.StationS[i])), a.transform.rotation);
                var h = new Hardpoint { part = hub, transform = t, HardpointIndex = i, bayDoors = bay < 0 ? Array.Empty<BayDoor>() : doors[bay], doorOpenDuration = DoorTime,
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
                pylonOptions.SetValue(h, Array.CreateInstance(pylonOptions.FieldType.GetElementType(), 0));
                return new HardpointSet { name = Names[i], SymmetryName = Names[i], hardpoints = new List<Hardpoint> { h },
                    weaponOptions = new List<WeaponMount> { null }, precludingHardpointSets = RuledOut(i) };
            }).ToArray();

            var control = a.gameObject.AddComponent<BayController>();
            control.aircraft = a;
            control.doors = doors.SelectMany(d => d).ToArray();
            control.sections = StoreBay.Owners.Select(o => parts[o]).ToArray();
            control.leaves = control.doors.Select((d, i) => StoreBay.Find(control.sections[i / 2].transform, "BSO1_Bay" + StoreBay.Codes[i / 2] + (i % 2 == 0 ? "_L" : "_R"))).ToArray();

            var ap = a.definition.aircraftParameters;
            ap.StandardLoadouts = Array.Empty<StandardLoadout>();
            Ferry = Row("Ferry", 1, new WeaponMount[Sets]);
            Offer(book, a.weaponManager.hardpointSets, ap, false);
            // The game starts an aircraft without a saved loadout from entry 1.
            Game035.Default(ap, new List<Loadout> { Copy(Ferry.loadout), Copy(ap.StandardLoadouts.First(r => r.Name == "Standard").loadout) });
            a.loadout = Copy(ap.DefaultPlayerLoadout);
        }
        /// <summary>Sets that must be empty when this one is loaded.</summary>
        internal static List<byte> RuledOut(int set) => set == LongA ? new List<byte> { 0, 1 } : set == LongB ? new List<byte> { 2, 3 }
            : set < 2 ? new List<byte> { LongA } : set < 4 ? new List<byte> { LongB } : new List<byte>();

        /// <summary>Armory weapons are bound late, after its own content is complete.</summary>
        internal static void LateContent(Harmony harmony)
        {
            var runner = AccessTools.TypeByName("Blueprinter.PatchRunner");
            var apply = runner == null ? null : AccessTools.Method(runner, "ApplyAllOps");
            if (apply == null) return;                              // no Blueprinter, no Armory: the stock loads are complete already
            harmony.Patch(apply, postfix: new HarmonyMethod(typeof(Fit), nameof(AfterContent)) { priority = Priority.Last, after = new[] { "local.armory" } });
        }
        static void AfterContent(Encyclopedia __0)
        {
            if (!Plugin.Definition || !__0) return;
            try
            {
                PayloadBuilder.RegisterArmory(__0, Plugin.Holder);
                var def = Plugin.Definition;
                Offer(__0, def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets, def.aircraftParameters, true);
            }
            // The stock loads are complete at this point. An error here must not stop the content of other mods.
            catch (Exception ex) { Debug.LogError("[BSO-1] The Armory loads are incomplete: " + ex); }
        }

        /// <summary>Put every built mount into its sets, then add each preset whose mounts are all there.</summary>
        internal static void Offer(Encyclopedia book, HardpointSet[] sets, AircraftParameters ap, bool west)
        {
            var mounts = new Dictionary<string, WeaponMount>();
            foreach (var m in book.weaponMounts)
                if (m && m.jsonKey != null && m.jsonKey.StartsWith("BSO1_", StringComparison.Ordinal) && m.IsAllowed(false)) mounts[m.jsonKey] = m;
            bool expected = !west || PayloadBuilder.HasArmory(book);
            foreach (var spec in PayloadCatalog.Mounts.Where(s => s.West == west))
            {
                if (!mounts.TryGetValue(spec.Key, out var m))
                {
                    if (expected) Debug.LogError("[BSO-1] Weapon mount " + spec.Key + " is missing. Presets that need it are left out.");
                    continue;
                }
                foreach (int s in Holds(spec.Zone)) if (!sets[s].weaponOptions.Contains(m)) sets[s].weaponOptions.Add(m);
            }
            if (mounts.TryGetValue("BSO1_RADARFIN", out var fin) && !sets[Dorsal].weaponOptions.Contains(fin)) sets[Dorsal].weaponOptions.Add(fin);
            var presets = ap.StandardLoadouts.ToDictionary(r => r.Name);
            foreach (var row in Rows)
            {
                if (presets.ContainsKey(row.name)) continue;
                if (row.load.All(k => k.Length == 0 || mounts.ContainsKey("BSO1_" + k)))
                    presets[row.name] = Row(row.name, row.fuel, row.load.Select(k => k.Length == 0 ? null : mounts["BSO1_" + k]).ToArray());
            }
            ap.StandardLoadouts = Rows.Where(r => presets.ContainsKey(r.name)).Select(r => presets[r.name]).ToArray();
            if (!presets.ContainsKey("Standard")) throw new InvalidOperationException("BSO-1 standard load is not available");
            if (expected) Debug.Log("[BSO-1] Presets: " + string.Join(", ", ap.StandardLoadouts.Select(r => r.Name)));
        }
        /// <summary>Hardpoint sets that take the mounts of a zone of the catalogue.</summary>
        internal static int[] Holds(int zone) => zone == 0 ? new[] { 0, 1, 2, 3 } : zone == 1 ? new[] { LongA, LongB } : new[] { Aft };
        static StandardLoadout Row(string name, float fuel, WeaponMount[] load) =>
            new StandardLoadout { Name = name, FuelRatio = fuel, loadout = Game035.Row(load.ToList()) };
        static Loadout Copy(Loadout l) => Game035.Row(l.Weapons().ToList());

        // ---- one load in one place, also for the AI and for saved loadouts --------------------------------------------
        internal static void Guard(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(WeaponManager), "SelectAIAircraftWeapons"), postfix: new HarmonyMethod(typeof(Fit), nameof(AiLoad)));
            harmony.Patch(AccessTools.Method(typeof(WeaponManager), "LoadHardpointSet"), prefix: new HarmonyMethod(typeof(Fit), nameof(NotBoth)));
        }
        static bool Ours(Aircraft a) => Plugin.Definition && a && a.definition == Plugin.Definition;
        // The game picks one mount at random for every set. This load was made for the call, so it may be changed.
        static void AiLoad(Aircraft ___aircraft, Loadout __result)
        {
            if (Ours(___aircraft) && __result != null) Sort(__result.mounts, () => UnityEngine.Random.value);
        }
        internal static void Sort(List<Loadout.Mount> load, Func<float> chance)
        {
            if (load.Count < Sets) return;
            void Clear(int set) => load[set] = Loadout.Mount.Empty;
            foreach (var (whole, front) in new[] { (LongA, 0), (LongB, 2) })
                if (load[whole].WeaponMount && chance() < AiLong) { Clear(front); Clear(front + 1); } else Clear(whole);
            if (load[Dorsal].WeaponMount && chance() >= AiFin) Clear(Dorsal);
            // Four random stations can weigh 35 t. Take the heaviest off until the load is legal.
            while (true)
            {
                var full = Enumerable.Range(0, Dorsal).Where(s => load[s].WeaponMount).ToArray();
                if (full.Sum(s => Weight(load[s].WeaponMount)) <= InternalLimit) return;
                Clear(full.OrderByDescending(s => Weight(load[s].WeaponMount)).First());
            }
        }
        internal static float Weight(WeaponMount m) => m.emptyMass + (m.info ? m.info.massPerRound * m.ammo : 0);
        // Sets are loaded in order, so the stations of a bay are known when its full-length load comes.
        static void NotBoth(Aircraft ___aircraft, HardpointSet hardpointSet, ref Loadout.Mount mount)
        {
            if (!mount.WeaponMount || !Ours(___aircraft)) return;
            var sets = ___aircraft.weaponManager.hardpointSets;
            int set = Array.IndexOf(sets, hardpointSet);
            if (set == LongA || set == LongB)
                if (RuledOut(set).Any(s => sets[s].mount.WeaponMount)) mount = Loadout.Mount.Empty;
        }
    }
}
