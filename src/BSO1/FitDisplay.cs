using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace BSO1
{
    /// <summary>
    /// The cells of the donor's weapon panel (tacScreen_Multirole1) shown for our eight hardpoints: the stations of the forward bay in the upper
    /// row, those of the main bay in the lower one, radar fin and aft bay in the middle. A full-length load takes the place of the front station
    /// of its bay. Only the local BSO-1 is touched.
    /// </summary>
    internal static class FitDisplay
    {
        // Hardpoint index -> native cell, its box and our title. Cells 0 and 8 have no box in the panel. Box_Gun stays unused.
        internal static readonly (int cell, string box, string title)[] Map = {
            (7, "Box_TipL", "FWD 1"), (1, "Box_TipR", "FWD 2"), (6, "Box_PylonL", "MAIN 1"), (2, "Box_PylonR", "MAIN 2"), (5, "Box_RBay", "AFT BAY"),
            (0, null, "FWD FULL"), (8, null, "MAIN FULL"), (3, "Box_FBay", "RADAR") };
        const int NativeCells = 9;

        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PylonIndicator), "Start"), prefix: new HarmonyMethod(typeof(FitDisplay), nameof(Arrange)));

        static void Arrange(PylonIndicator __instance)
        {
            if (!Plugin.Definition || !GameManager.GetLocalAircraft(out var a) || !a || a.definition != Plugin.Definition) return;
            var native = Fields.Get<Array>(__instance, "pylonElementSets");
            var type = native.GetType().GetElementType();
            bool donorPanel = native.Length == NativeCells;
            var manager = a.weaponManager;
            // Which hardpoint every box shows: its own, or the full-length load of the bay in the box of the front station.
            var shows = Enumerable.Range(0, Map.Length).ToArray();
            foreach (var (whole, front) in new[] { (Fit.LongA, 0), (Fit.LongB, 2) })
                if (manager.hardpointSets.Length > whole && manager.hardpointSets[whole].mount.WeaponMount) { shows[front] = whole; shows[whole] = front; }
            var next = Array.CreateInstance(type, Map.Length);
            for (int i = 0; i < Map.Length; i++) next.SetValue(donorPanel ? native.GetValue(Map[i].cell) : Blank(type), shows[i]);
            Fields.Set(__instance, "pylonElementSets", next);
            if (!donorPanel) { Debug.LogWarning("[BSO-1] Weapon panel has " + native.Length + " cells, " + NativeCells + " expected: no store cells."); return; }
            var cells = new List<StoreCells.Cell>();
            var boxes = __instance.GetComponentsInChildren<Transform>(true);
            var spare = boxes.FirstOrDefault(t => t.name == "Box_Gun");
            if (spare) spare.gameObject.SetActive(false);
            for (int i = 0; i < Map.Length; i++)
            {
                if (Map[i].box == null) continue;
                var box = boxes.FirstOrDefault(t => t.name == Map[i].box);
                if (!box) { Debug.LogWarning("[BSO-1] Weapon panel has no " + Map[i].box); continue; }
                TMP_Text Text(string name) => box.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t.name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
                var title = Text("Title");
                if (title) title.text = Map[shows[i]].title;
                cells.Add(new StoreCells.Cell { index = shows[i], store = Text("WPN"), left = Text("Value") });
            }
            __instance.gameObject.AddComponent<StoreCells>().Bind(manager, cells);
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
        internal struct Cell { internal int index; internal TMP_Text store, left; }
        List<Cell> cells;
        WeaponManager manager;
        Aircraft aircraft;
        internal void Bind(WeaponManager weapons, List<Cell> rows)
        {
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
                if (c.index == Fit.Dorsal)
                {
                    if (c.store) c.store.text = !RadarFin.Fitted(aircraft) ? "--" : RadarFin.Alive(aircraft) ? "AEW" : "LOST";
                    if (c.left) c.left.text = "";
                    continue;
                }
                int left = 0; string name = "";
                if (manager.HardpointsIndexes.TryGetValue(c.index, out var weapons))
                    foreach (var w in weapons)
                    {
                        if (!w) continue;
                        left += w.GetAmmoTotal();
                        if (name.Length == 0 && w.info) name = string.IsNullOrEmpty(w.info.shortName) ? w.info.weaponName : w.info.shortName;
                    }
                if (c.store) c.store.text = name.Length == 0 ? "--" : name;
                if (c.left) c.left.text = name.Length == 0 ? "" : left.ToString();
            }
        }
    }
}
