using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace B1B
{
    /// <summary>
    /// The nine cells of the donor's weapon panel (tacScreen_Multirole1) shown for our hardpoints: three bays in the middle
    /// column, the pylon pairs outside. A joined forward load takes the place of bay A. Only the local B-1B is touched.
    /// </summary>
    internal static class FitDisplay
    {
        // Hardpoint index -> native cell, its box and our title. Cells 0 and 8 have no box in the panel.
        static readonly (int cell, string box, string title)[] Map = {
            (3, "Box_FBay", "BAY A"), (4, "Box_Gun", "BAY B"), (5, "Box_RBay", "BAY C"),
            (7, "Box_TipL", "FWD L"), (1, "Box_TipR", "FWD R"), (6, "Box_PylonL", "MID L"), (2, "Box_PylonR", "MID R"),
            (0, null, null), (8, null, null) };

        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PylonIndicator), "Start"), prefix: new HarmonyMethod(typeof(FitDisplay), nameof(Arrange)));

        static void Arrange(PylonIndicator __instance)
        {
            if (!Plugin.Definition || !GameManager.GetLocalAircraft(out var a) || !a || a.definition != Plugin.Definition) return;
            var native = Fields.Get<Array>(__instance, "pylonElementSets");
            var type = native.GetType().GetElementType();
            bool donorPanel = native.Length == Map.Length;
            var next = Array.CreateInstance(type, Map.Length);
            for (int i = 0; i < Map.Length; i++) next.SetValue(donorPanel ? native.GetValue(Map[i].cell) : Blank(type), i);
            var manager = a.weaponManager;
            bool joined = manager.hardpointSets.Length > Fit.Joined && manager.hardpointSets[Fit.Joined].mount.WeaponMount;
            if (joined)
            {
                var spare = next.GetValue(0);
                next.SetValue(next.GetValue(Fit.JoinedIndex), 0);
                next.SetValue(spare, Fit.JoinedIndex);
            }
            Fields.Set(__instance, "pylonElementSets", next);
            if (!donorPanel) { Debug.LogWarning("[B-1B] Weapon panel has " + native.Length + " cells, 9 expected: no store cells."); return; }
            var cells = new List<StoreCells.Cell>();
            for (int i = 0; i < Map.Length; i++)
            {
                if (Map[i].box == null) continue;
                var box = __instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == Map[i].box);
                if (!box) { Debug.LogWarning("[B-1B] Weapon panel has no " + Map[i].box); continue; }
                TMP_Text Text(string name) => box.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t.name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
                var title = Text("Title");
                if (title) title.text = joined && i == 0 ? "BAY A+B" : Map[i].title;
                cells.Add(new StoreCells.Cell { index = joined && i == 0 ? Fit.JoinedIndex : i, store = Text("WPN"), left = Text("Value") });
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
