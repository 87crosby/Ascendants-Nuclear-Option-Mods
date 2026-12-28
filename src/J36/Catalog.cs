using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using UnityEngine;

namespace J36
{
    // Only add the specified aircraft menu items after Armory finishes its own
    // registration. Never copy or modify a catalog item, even for a side bay.
    internal static class Catalog
    {
        const string Nimbus = "ARMORY_EAST_NIMBUS", Vega = "ARMORY_EAST_VEGA", Squall = "ARMORY_EAST_SQUALL";
        const string Comet = "ARMORY_EAST_COMET", Heron = "ARMORY_EAST_HERON", Ibis = "ARMORY_EAST_IBIS";
        const string Pearl = "ARMORY_EAST_PEARL", Swift = "ARMORY_EAST_SWIFT", Lark = "ARMORY_EAST_LARK";
        const string Kite = "J35_Kite_single", Torrent = "J35_Torrent_single";

        static bool Fits(GameObject model, bool side)
        {
            // Every visible part in station coordinates, folded and enlarged as it will hang in the bay.
            // Recheck the envelope if a catalog update changes its rendering.
            var e = StoredShape.Of(model);
            return e != null && Math.Max(-e[0], e[3]) <= (side ? .185f : .27f) && Math.Max(-e[2], e[5]) <= (side ? 1.55f : 2.84f) &&
                e[1] >= (side ? -.52f : -.62f) && e[4] <= .065f;
        }

        internal static void Extend(Encyclopedia book, AircraftDefinition d, ManualLogSource log)
        {
            if (Encyclopedia.WeaponLookup == null) return;
            var ap = d.aircraftParameters;
            var sets = d.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            var rows = new[] {"Fighter", "Clean", "Heavy Strike", "Ferry"}
                .Select(name => ap.StandardLoadouts.FirstOrDefault(r => r.Name == name)).ToList();
            if (sets.Length != 3 || rows.Any(r => r == null)) return;
            // A catalog rebuild can replace object references. Resolve again by key.
            var offered = new Dictionary<string, WeaponMount>();
            var main = new[] {Nimbus, Vega, Squall, Comet, Heron, Ibis, Pearl, Torrent};
            var sides = new[] {Kite, Lark, Swift};
            foreach (var key in main.Concat(sides))
            {
                if (Encyclopedia.WeaponLookup.TryGetValue(key, out var w) && w && w.jsonKey == key &&
                    w.prefab && w.IsAllowed(false) && Fits(w.prefab, sides.Contains(key))) offered.Add(key, w);
            }
            void Add(string name, float fuel, string inner, string outer, string side)
            {
                if (offered.TryGetValue(inner, out var a) && offered.TryGetValue(outer, out var b) &&
                    offered.TryGetValue(side, out var c)) rows.Add(Fit.Row("J36 " + name, fuel, a, b, c));
            }
            Add("Air Superiority", .62f, Nimbus, Vega, Swift);
            Add("Long Range", .85f, Nimbus, Nimbus, Kite);
            Add("Escort", .68f, Squall, Comet, Lark);
            Add("Patrol", .92f, Vega, Torrent, Swift);
            Add("Strike", .73f, Heron, Heron, Kite);
            Add("Glide", .72f, Pearl, Pearl, Lark);
            Add("Interdiction", .75f, Ibis, Vega, Swift);
            Add("Multirole", .65f, Pearl, Squall, Kite);
            for (int i = 0; i < sets.Length; ++i)
            {
                var keys = i == 2 ? sides : main;
                var list = sets[i].weaponOptions;
                // The unified catalog adds a Western entry to every short pair.
                // This aircraft's side doors were measured only with these Eastern entries.
                list.RemoveAll(w => w && (keys.Contains(w.jsonKey) || w.jsonKey=="ARMORY_WEST_SIDEARM"));
                list.AddRange(keys.Where(offered.ContainsKey).Select(k => offered[k]));
            }
            // Keep a clean second row for the native startup path. If the optional
            // menu is present, put its first complete configuration at the top.
            if (rows.Count > 4) { var first = rows[0]; rows[0] = rows[4]; rows[4] = first; }
            Fit.Commit(d, rows.ToArray());
            log.LogInfo($"J36 catalog: {offered.Count} optional items, {rows.Count-4} optional presets");
        }
    }
}
