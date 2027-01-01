// Unified Armory runtime (2.2.0) — single BepInEx plugin (local.armory) combining:
//   - Core Armory preset/hardpoint restore (ArmoryTable.g.cs, 18 aircraft), ArmoryRadarLink (8 km SAM shared-radar),
//     and SkewerStageVisual (booster separation);
//   - Armory East (27 embedded meshes): vanilla/Armory naming & analog specs;
//   - Armory North (5 full playable helicopter weapons + flight rounds): Ka-52 & Mi-28N;
//   - Armory West (16 bespoke B-21 Raider, B-52, and F-15EX analogs): embedded 3D models & custom guidance;
//   - Unified Custom Flight Logic (58 weapon families: Core + East + North + West + Longbow ECCM/Loft + IRCCM);
//   - LMUR Man-in-the-Loop (MITL) guidance & live EO/TV nose camera (ArmoryMitl).
using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.SavedMission;

namespace ArmoryRuntime
{
    [BepInPlugin(Guid, "Armory", Version)]
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.HardDependency)]
    public sealed class ArmoryPlugin : BaseUnityPlugin
    {
        public const string Guid = "local.armory", Version = "2.7.3";
        internal static ManualLogSource Log;
        static ArmoryPlugin instance;
        static bool applied;
        static bool lateAttached;
        static ArmoryCatalog sharedCatalog;
        Harmony harmony;

        static readonly Dictionary<AircraftParameters, List<StandardLoadout>> hidden = new Dictionary<AircraftParameters, List<StandardLoadout>>();

        void Awake()
        {
            instance = this;
            Log = Logger;
            try
            {
                bool baseline = Environment.GetEnvironmentVariable("ARMORY_FLIGHT_BASELINE") == "1";
                ArmoryFlightSystem.EnableCoreProfiles = !baseline && Config.Bind("Flight", "CoreProfiles", true,
                    "Enable Ramrod ballistic coast, Skewer boost-glide, and Longbow BVR loft/ECCM.").Value;
                ArmoryFlightSystem.EnableEastNorthProfiles = !baseline && Config.Bind("Flight", "EastAndNorthProfiles", true,
                    "Enable tailored custom flight profiles for all Armory East and Armory North weapons.").Value;
                ArmoryFlightSystem.EnableSkewerEcm = !baseline && Config.Bind("Flight", "SkewerCountermeasures", true,
                    "Enable finite reactive radar-jammer bursts on the AGV-5 Skewer.").Value;
                ArmoryFlightSystem.EnableIrccm = !baseline && Config.Bind("Flight", "ImprovedIRCCM", true,
                    "Enable enhanced imaging/multi-band IRCCM, dazzle decay, and flare-blanking coast on Armory IR missiles.").Value;
                ArmoryFlightSystem.EnableEccm = !baseline && Config.Bind("Flight", "ImprovedECCM", true,
                    "Enable AESA burn-through, passive Home-on-Jam, Doppler chaff rejection, and jammer filtering on next-gen ARH missiles.").Value;

                var runner = AccessTools.TypeByName("Blueprinter.PatchRunner");
                var method = runner == null ? null : AccessTools.Method(runner, "ApplyAllOps");
                if (method == null)
                {
                    Log.LogError("Blueprinter.PatchRunner.ApplyAllOps not found: Armory runtime cannot hook ops.");
                    return;
                }

                harmony = new Harmony(Guid);
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(ArmoryPlugin), nameof(AfterOps)));
                harmony.Patch(method, postfix: new HarmonyMethod(typeof(ArmoryPlugin), nameof(LateAfterAllAircraft)) { priority = -200 });
                ArmoryRadarLink.Install(harmony, Log);
                ArmoryCargo.Install(harmony, s => Log.LogInfo(s), s => Log.LogError(s));
                SkewerStageVisual.Install(harmony);
                ArmoryFlightSystem.Install(harmony, Log);
                ArmoryMitl.Install(gameObject, Config, harmony, Log);
                ArmoryHud.Install(harmony, Log);

                var pick = AccessTools.Method(typeof(AircraftParameters), "GetRandomStandardLoadout");
                if (pick == null) Log.LogWarning("AircraftParameters.GetRandomStandardLoadout not found: hidden replaced presets fallback unavailable.");
                else harmony.Patch(pick, postfix: new HarmonyMethod(typeof(ArmoryPlugin), nameof(AfterRandomLoadout)));

                Log.LogInfo("Armory " + Version + " unified runtime ready (Core + East + North + West + Europe + Flight + MITL); waiting for Blueprinter ops.");
            }
            catch (Exception e) { Log.LogError("Armory patch failed: " + e); }
        }

        void OnDestroy()
        {
            ArmoryFlightSystem.Uninstall();
            harmony?.UnpatchSelf();
            if (instance == this) instance = null;
        }

        static void AfterOps(Encyclopedia __0)
        {
            if (applied) return;
            applied = true;
            try
            {
                // 1. Restore core Armory presets & hardpoint option ordering across all 18 aircraft
                Restore035.Apply(__0, s => Log.LogInfo(s));
                try { ArmoryCargo.Apply(); } catch (Exception e) { Log.LogError("Armory cargo units left as in the bundle: " + e); }
                ApplyCoreTable();

                // 2. Register unified Armory East (27+21), Armory North (5),
                //    Armory West (16+23), & Armory Europe (18)
                var book = __0;
                if (book != null && book.IndexLookup != null && book.IndexLookup.Count > 0)
                {
                    var catalog = new ArmoryCatalog(book, s => Log.LogInfo(s));
                    sharedCatalog = catalog;
                    ArmoryEast.Install(catalog);
                    ArmoryNorth.Install(catalog);
                    ArmoryWest.Install(catalog);
                    ArmoryEuro.Install(catalog);
                    ArmoryWestGap.Install(catalog);
                    ArmoryEastGap.Install(catalog);
                    ArmoryCatalog.AuditAndFixHeavyWarheads(book, catalog.Log);
                    ArmoryCatalog.ApplyAamCounterCountermeasures(book, catalog.Log);
                    ArmoryCatalogCleanup.Apply(book, instance.harmony, catalog.Log);
                }
                else
                {
                    Log.LogWarning("Encyclopedia index unavailable; runtime weapon packs skipped.");
                }

                // 3. Refresh flight-profile descriptions on core weapons
                ArmoryFlightSystem.RefreshDescriptions();
                CorePaint.Apply();
                CoreArt.Apply();
                BundleArt.Apply();
            }
            catch (Exception e) { Log.LogError("Armory unified Apply failed: " + e); }
        }

        // Runs strictly AFTER Priority.Last aircraft store hooks (AH64E, Z10, Z19, Z21, H6K, H20, B21, B52H, J10C, J36, F35A, etc.)
        // so US & Chinese gap-expansion weapons cleanly append onto every compatible airframe without being wiped.
        static void LateAfterAllAircraft(Encyclopedia __0)
        {
            if (lateAttached || sharedCatalog == null) return;
            lateAttached = true;
            try
            {
                ArmoryWestGap.LateAttach(sharedCatalog);
                ArmoryEastGap.LateAttach(sharedCatalog);
            }
            catch (Exception e) { Log.LogError("Armory late aircraft attachment failed: " + e); }
            // Racks that aircraft mods built from Armory rounds in the meantime.
            try { CoreArt.Apply(); BundleArt.Apply(); DetailArt.RequestUnwatched(); }
            catch (Exception e) { Log.LogError("Armory late weapon art failed: " + e); }
        }

        static void ApplyCoreTable()
        {
            var lookup = Encyclopedia.Lookup; var weapons = Encyclopedia.WeaponLookup;
            if (lookup == null || weapons == null) { Log.LogWarning("Encyclopedia not ready: nothing restored"); return; }
            foreach (var a in ArmoryTable.Aircraft)
            {
                if (!lookup.TryGetValue(a.Key, out var unit) || !(unit is AircraftDefinition def) || def.unitPrefab == null) { Log.LogInfo(a.Key + " is not installed"); continue; }
                int ordered = 0, presets = 0, slots = 0, failed = 0;
                var manager = def.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                if (manager != null && manager.hardpointSets != null)
                    foreach (var s in a.Sets)
                        if (s.Index < manager.hardpointSets.Length && manager.hardpointSets[s.Index] != null && Reorder(manager.hardpointSets[s.Index], s.Options)) ordered++;
                var parameters = def.aircraftParameters;
                var restored = new HashSet<string>(StringComparer.Ordinal);
                if (parameters != null)
                    foreach (var p in a.Standard)
                    {
                        var list = parameters.StandardLoadouts ?? new StandardLoadout[0];
                        var sl = p.Index < list.Length && list[p.Index] != null && list[p.Index].Name == p.Name ? list[p.Index] : list.FirstOrDefault(x => x != null && x.Name == p.Name);
                        bool added = false;
                        if (sl == null)
                        {
                            if (!p.Slots.All(s => s.Length == 0 || weapons.ContainsKey(Key(s)))) { Log.LogWarning(a.Key + ": preset '" + p.Name + "' needs a weapon that is not loaded"); failed++; continue; }
                            sl = new StandardLoadout { Name = p.Name, FuelRatio = p.Fuel, disabled = true, loadout = new Loadout() };
                            sl.loadout = Loads035.Row(p.Slots.Select(s => s.Length == 0 || Owned(s) ? null : weapons[Key(s)]));
                            parameters.StandardLoadouts = list.Concat(new[] { sl }).ToArray(); added = true;
                        }
                        if (sl.loadout == null) sl.loadout = new Loadout();
                        if (Fill(sl.loadout, p.Slots, weapons, ref slots)) { sl.disabled = p.Disabled; presets++; if (!p.Disabled) restored.Add(p.Name); if (added) Log.LogInfo(a.Key + ": preset '" + p.Name + "' was missing from the aircraft and was appended"); }
                        else { Log.LogWarning(a.Key + ": preset '" + p.Name + "' needs a weapon that is not loaded; left disabled"); failed++; }
                    }
                int replaced = 0;
                if (parameters != null && a.Replaced != null)
                    foreach (var r in a.Replaced)
                    {
                        var list = parameters.StandardLoadouts ?? new StandardLoadout[0];
                        var sl = r.Index < list.Length && list[r.Index] != null && list[r.Index].Name == r.Name ? list[r.Index] : list.FirstOrDefault(x => x != null && x.Name == r.Name);
                        if (sl == null) { Log.LogInfo(a.Key + ": replaced preset '" + r.Name + "' is not shipped; nothing to hide"); continue; }
                        if (!r.ReplacedBy.Any(restored.Contains)) { Log.LogWarning(a.Key + ": preset '" + r.Name + "' kept: none of its replacing presets was restored"); continue; }
                        if (!sl.disabled)
                        {
                            sl.disabled = true; replaced++;
                            if (!hidden.TryGetValue(parameters, out var twins)) hidden[parameters] = twins = new List<StandardLoadout>();
                            twins.Add(sl);
                        }
                    }
                if (parameters != null && parameters.DefaultPlayerLoadout != null)
                    foreach (var p in a.Fallback)
                        if (p.Index == 1 && !Fill(parameters.DefaultPlayerLoadout, p.Slots, weapons, ref slots)) failed++;      // entry 1 was the default load until 0.34.6
                if (manager != null && manager.hardpointSets != null)
                    foreach (var set in manager.hardpointSets)
                        if (set != null && set.weaponOptions != null)
                            foreach (var m in set.weaponOptions)
                                if (m != null && !string.IsNullOrEmpty(m.jsonKey) && weapons.TryGetValue(m.jsonKey, out var registered) && !ReferenceEquals(registered, m))
                                    Log.LogError(a.Key + " offers its own unregistered copy of armory weapon " + m.jsonKey + ": rebuild the aircraft without weapons (Armory README)");
                Log.LogInfo(a.Key + ": " + ordered + " hardpoint sets ordered, " + presets + " presets restored, " + slots + " slots filled, " + failed + " not restored" + (a.Replaced != null ? ", " + replaced + " replaced presets hidden" : ""));
            }
        }

        static void AfterRandomLoadout(AircraftParameters __instance, AircraftDefinition definition, FactionHQ hq, ref StandardLoadout __result)
        {
            try
            {
                if (__result != null || ReferenceEquals(hq, null) || definition == null || definition.unitPrefab == null || !hidden.TryGetValue(__instance, out var twins)) return;
                var manager = definition.unitPrefab.GetComponentInChildren<WeaponManager>(true);
                if (manager == null) return;
                var allowed = twins.Where(t => t != null && t.loadout != null && t.AllowedByHQ(manager, hq)).ToList();
                if (allowed.Count > 0) __result = allowed[UnityEngine.Random.Range(0, allowed.Count)];
            }
            catch (Exception e) { Log.LogError("Armory replaced-preset fallback failed: " + e); }
        }

        static bool Owned(string d) => d.Length > 0 && !d.StartsWith("native:", StringComparison.Ordinal);
        static string Key(string d) => d.StartsWith("native:", StringComparison.Ordinal) ? d.Substring(7) : d;

        static bool Fill(Loadout load, string[] slots, Dictionary<string, WeaponMount> weapons, ref int count)
        {
            if (load == null) return false;
            foreach (var s in slots) if (Owned(s) && (!weapons.TryGetValue(s, out var m) || m == null)) return false;
            while (load.mounts.Count < slots.Length) load.mounts.Add(Loadout.Mount.Empty);
            for (int k = 0; k < slots.Length; k++) if (Owned(slots[k])) { load.Put(k, weapons[slots[k]]); count++; }
            load.DebugCopyRuntimeToInspector();
            return true;
        }

        static bool Reorder(HardpointSet set, string[] order)
        {
            var current = set.weaponOptions; if (current == null) return false;
            var pool = new List<WeaponMount>(current); var result = new List<WeaponMount>();
            foreach (var d in order)
            {
                string key = d.StartsWith("native:", StringComparison.Ordinal) ? d.Substring(7) : d;
                int i = key.Length == 0 ? pool.FindIndex(m => m == null) : pool.FindIndex(m => m != null && (m.jsonKey == key || m.name == key));
                if (i < 0) continue;
                result.Add(pool[i]); pool.RemoveAt(i);
            }
            result.AddRange(pool);
            if (result.SequenceEqual(current)) return false;
            current.Clear(); current.AddRange(result);
            return true;
        }
    }

    static partial class ArmoryTable
    {
        internal sealed class SetRow { public int Index; public string[] Options; }
        internal sealed class PresetRow { public int Index; public string Name; public bool Disabled; public float Fuel; public string[] Slots; }
        internal sealed class ReplacedRow { public int Index; public string Name; public float Fuel; public string[] Slots, ReplacedBy; }
        internal sealed class AircraftRow { public string Key; public SetRow[] Sets; public PresetRow[] Standard, Fallback; public ReplacedRow[] Replaced; }
    }
}
