// SU57VaporPoints: effect emit points ride the part that carries them, bound by part KEY (Su-35 Runtime107 / MiG-31BM R083 pattern).
//
// The donor VaporEffect (Multirole1: wingtip vortices from wingtip_X/wingtipvortex_X, Design/donor/multirole1-facts.md, VERIFIED from the
// donor prefab) keeps its emitter transforms wherever the builder left them. When a wing tip is shot off, an emitter still parented to
// the root (or to another part) keeps streaming from thin air. This feature re-parents each listed point under the part whose key the
// table names, keeping its root-space position (no coordinates in the runtime: the point stays where the bundle authored it).
// Rule (owned Su-57 only, switch [Features] VaporPoints, default on; table [Effects] VaporPoints, default
// "wingtipvortex_L>WingOuter_L;wingtipvortex_R>WingOuter_R"):
//   * runs from the Aircraft.SetComplexPhysics PREFIX (parts still under the aircraft, prefab pose: a local aircraft runs it before
//     InitializeUnit) and from the Unit.InitializeUnit postfix (remote copies: SetSimplePhysics merged the parts under their attach
//     parents, still prefab pose). Parts are found through partLookup (parentUnit == aircraft) and their key (SU57Names.KeyOf).
//   * a point already under its owner part is left alone (idempotent); a point found 0 or 2+ times, or an owner key with 0 or 2+ parts,
//     is logged once and left native.
//   * SetParent(owner, worldPositionStays: true) keeps the root-space point exactly (both in prefab pose).
// Per-step cost: none (lifecycle only).
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SU57Runtime
{
    public static class SU57VaporPoints
    {
        public static ConfigEntry<bool> Switch;
        public static ConfigEntry<string> Table;
        static bool initialized;
        static readonly HashSet<int> reported = new HashSet<int>();

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = SU57Plugin.BindSwitch("Features", "VaporPoints", true,
                "Su-57 only: re-parent effect emit points (wingtip vortices) under the part that carries them, so a shot-off tip takes its vortex " +
                "with it. Off = native (points stay where the bundle put them).");
            Table = SU57Plugin.BindString("Effects", "VaporPoints", SU57Config.VaporPoints.DefaultTable,
                "';'-separated rows point>OwnerPartKey. The point is a transform name in the aircraft; the owner is the part whose key (GameObject " +
                "name minus SU57_) matches. Default wingtipvortex_L>WingOuter_L;wingtipvortex_R>WingOuter_R.");
        }

        static bool Owned(Aircraft a) => SU57Plugin.On(Switch) && SU57Plugin.IsOwned(a);

        internal static void Apply(Aircraft aircraft)
        {
            if (!Owned(aircraft)) return;
            var errors = new List<string>();
            var rows = SU57KeyRules.ParseOwnerTable(Table != null ? Table.Value : SU57Config.VaporPoints.DefaultTable, errors);
            if (rows.Count == 0) return;
            // owner parts by key, and every transform by name, over the root and every own part (parts may already be scene roots)
            var byKey = new Dictionary<string, UnitPart>(StringComparer.Ordinal);
            var dupKeys = new HashSet<string>(StringComparer.Ordinal);
            var roots = new List<Transform> { aircraft.transform };
            if (aircraft.partLookup != null)
                foreach (var p in aircraft.partLookup)
                {
                    if (p == null || p.parentUnit != aircraft) continue;
                    var k = SU57Names.KeyOf(p.name);
                    if (k != null) { if (byKey.ContainsKey(k)) dupKeys.Add(k); else byKey[k] = p; }
                    if (!roots.Contains(p.transform)) roots.Add(p.transform);
                }
            var wanted = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in rows) wanted.Add(r.Key);
            var found = new Dictionary<string, List<Transform>>(StringComparer.Ordinal);
            var seen = new HashSet<Transform>();
            var buffer = new List<Transform>(256);
            foreach (var r in roots)
            {
                buffer.Clear();
                r.GetComponentsInChildren(true, buffer);
                foreach (var t in buffer)
                {
                    if (t == null || !wanted.Contains(t.name) || !seen.Add(t)) continue;
                    if (!found.TryGetValue(t.name, out var list)) found[t.name] = list = new List<Transform>(1);
                    list.Add(t);
                }
            }
            int moved = 0, kept = 0;
            foreach (var row in rows)
            {
                found.TryGetValue(row.Key, out var pts);
                int n = pts != null ? pts.Count : 0;
                if (n != 1 || dupKeys.Contains(row.Value) || !byKey.TryGetValue(row.Value, out var owner))
                {
                    errors.Add($"{row.Key}({n}) -> {row.Value}({(dupKeys.Contains(row.Value) ? "duplicate" : byKey.ContainsKey(row.Value) ? "1" : "0")})");
                    continue;
                }
                var t = pts[0];
                if (t.GetComponentInParent<UnitPart>() == owner) { kept++; continue; }
                t.SetParent(owner.transform, true);
                moved++;
            }
            if (reported.Add(aircraft.GetInstanceID()))
            {
                if (moved > 0 || kept > 0) SU57Log.Info($"vapour points: {moved} re-parented, {kept} already on their parts.");
                if (errors.Count > 0) SU57Log.Warn("vapour points left native: " + string.Join(", ", errors));
            }
        }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetComplexPhysics))]
    static class SU57Patch_VaporPointsComplex
    {
        static bool Prepare() { SU57VaporPoints.EnsureInitialized(); return true; }
        static void Prefix(Aircraft __instance)
        {
            try { SU57VaporPoints.Apply(__instance); }
            catch (Exception e) { SU57Log.WarnOnce("vapor:complex", "vapour point setup failed; native points kept: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(Unit), nameof(Unit.InitializeUnit))]
    static class SU57Patch_VaporPointsInit
    {
        static bool Prepare() { SU57VaporPoints.EnsureInitialized(); return true; }
        static void Postfix(Unit __instance)
        {
            try { if (__instance is Aircraft a && a.simplePhysics) SU57VaporPoints.Apply(a); }
            catch (Exception e) { SU57Log.WarnOnce("vapor:init", "vapour point setup failed; native points kept: " + e.Message); }
        }
    }
}
