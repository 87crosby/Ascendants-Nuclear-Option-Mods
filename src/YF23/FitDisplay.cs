using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace YF23
{
    /// <summary>
    /// The nine cells of the donor's weapon panel (tacScreen_Multirole1) shown for our hardpoints: HardpointIndex of Fit.cs ->
    /// native cell. The front bay has one box in the panel, the main bay the box behind it; both list the sides together.
    /// Only the local YF-23 is touched.
    /// </summary>
    internal static class FitDisplay
    {
        // Our index -> native cell, its box and our title. Several of our indexes may share a box: 2 and 6 the front bay, 3 and 5 the main bay.
        static readonly (int[] index, int cell, string box, string title)[] Map = {
            (new[] { 2, 6 }, 3, "Box_FBay", "FRONT BAY"), (new[] { 4 }, 4, "Box_Gun", "GUN"), (new[] { 3, 5 }, 5, "Box_RBay", "MAIN BAY"),
            (new[] { 0 }, 7, "Box_TipL", "OUTER L"), (new[] { 8 }, 1, "Box_TipR", "OUTER R"), (new[] { 1 }, 6, "Box_PylonL", "INNER L"), (new[] { 7 }, 2, "Box_PylonR", "INNER R") };
        const int Cells = 9;

        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PylonIndicator), "Start"), prefix: new HarmonyMethod(typeof(FitDisplay), nameof(Arrange)));

        static void Arrange(PylonIndicator __instance)
        {
            if (!Plugin.Definition || !GameManager.GetLocalAircraft(out var a) || !a || a.definition != Plugin.Definition) return;
            // Nine cells in our order: the native part colours them, the names and counts come from StoreCells below. Another panel
            // gets empty cells, so that no index of ours can run past its end.
            var native = Fields.Get<Array>(__instance, "pylonElementSets");
            var type = native.GetType().GetElementType();
            var next = Array.CreateInstance(type, Cells);
            for (int i = 0; i < Cells; i++) next.SetValue(Blank(type), i);
            if (native.Length == Cells) { foreach (var m in Map) foreach (int i in m.index) next.SetValue(native.GetValue(m.cell), i); }
            else Log.Warn("weapon panel has " + native.Length + " cells, " + Cells + " expected: no cell colours");
            Fields.Set(__instance, "pylonElementSets", next);
            var cells = new List<StoreCells.Cell>();
            foreach (var (index, _, name, caption) in Map)
            {
                var box = __instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);
                if (!box) { Log.Warn("weapon panel has no " + name); continue; }
                TMP_Text Text(string start) => box.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t.name.StartsWith(start, StringComparison.OrdinalIgnoreCase));
                var title = Text("Title");
                if (title) title.text = caption;
                cells.Add(new StoreCells.Cell { index = index, store = Text("WPN"), left = Text("Value") });
            }
            __instance.gameObject.AddComponent<StoreCells>().Bind(a.weaponManager, cells);
        }
        static object Blank(Type type)
        {
            var view = Activator.CreateInstance(type, true);
            foreach (var name in new[] { "pylonImages", "pylonTexts" })
            {
                var field = AccessTools.Field(type, name) ?? throw new MissingFieldException(type.Name, name);
                field.SetValue(view, Array.CreateInstance(field.FieldType.GetElementType(), 0));
            }
            return view;
        }
    }

    /// <summary>Weapon name and rounds left in the cells, refreshed on the events the native panel uses.</summary>
    public sealed class StoreCells : MonoBehaviour
    {
        internal struct Cell { internal int[] index; internal TMP_Text store, left; }
        List<Cell> cells;
        readonly List<WeaponInfo> seen = new List<WeaponInfo>();
        readonly List<int> rounds = new List<int>();
        WeaponManager manager;
        Aircraft aircraft;
        internal void Bind(WeaponManager weapons, List<Cell> rows)
        {
            foreach (var c in rows)
                foreach (var t in new[] { c.store, c.left })
                    if (t) { t.enableAutoSizing = true; t.fontSizeMax = t.fontSize; t.fontSizeMin = t.fontSize * .5f; }
            manager = weapons; cells = rows; aircraft = Fields.Get<Aircraft>(weapons, "aircraft");
            manager.OnStationFired += Refresh; manager.OnWeaponsLoaded += Refresh; aircraft.OnRearmUnit += Refresh;
            Refresh();
        }
        void OnDestroy()
        {
            if (cells == null) return;
            if (manager) { manager.OnStationFired -= Refresh; manager.OnWeaponsLoaded -= Refresh; }
            if (aircraft) aircraft.OnRearmUnit -= Refresh;
        }
        void Refresh()
        {
            foreach (var c in cells)
            {
                seen.Clear(); rounds.Clear();
                foreach (int index in c.index)
                {
                    if (!manager.HardpointsIndexes.TryGetValue(index, out var weapons)) continue;
                    foreach (var w in weapons)
                    {
                        if (!w || !w.info) continue;
                        int k = seen.IndexOf(w.info);
                        if (k < 0) { k = seen.Count; seen.Add(w.info); rounds.Add(0); }
                        rounds[k] += w.GetAmmoTotal();
                    }
                }
                if (c.store) c.store.text = seen.Count == 0 ? "--" : string.Join("\n", seen.Select(i => string.IsNullOrEmpty(i.shortName) ? i.weaponName : i.shortName));
                if (c.left) c.left.text = string.Join("\n", rounds);
            }
        }
    }
}
