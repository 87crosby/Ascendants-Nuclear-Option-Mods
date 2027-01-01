using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace B58
{
    /// <summary>
    /// The nine cells of the donor's own weapon panel (Multirole1). Its cell numbers are our HardpointIndex values (Fit.cs, 2 to 6),
    /// so the native part works as it is; this only writes weapon name and rounds into the cells.
    /// </summary>
    internal static class FitDisplay
    {
        /// <summary>HardpointIndex of the stations = cell of the panel. The pod (8, BellyPod.cs) has no box of its own and shows in the middle cell of the long store: they exclude each other.</summary>
        internal const int Right = 2, Front = 3, Middle = 4, Rear = 5, Left = 6, Pod = 8;
        // Box in the panel, by hardpoint index. No title = a cell we never use: the donor's wing tip boxes are taken off the panel.
        static readonly string[] Boxes = { null, "Box_TipR", "Box_PylonR", "Box_FBay", "Box_Gun", "Box_RBay", "Box_PylonL", "Box_TipL", null };
        static readonly string[] Titles = { null, null, "R.PYLON", "BAY A", "LONG/POD", "BAY B", "L.PYLON", null, null };

        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PylonIndicator), "Start"), prefix: new HarmonyMethod(typeof(FitDisplay), nameof(Arrange)));

        static void Arrange(PylonIndicator __instance)
        {
            if (!Plugin.Definition || !GameManager.GetLocalAircraft(out var a) || !a || a.definition != Plugin.Definition) return;
            var native = Fields.Get<Array>(__instance, "pylonElementSets");
            if (native.Length != Boxes.Length)
            {
                // Another panel: give it empty cells, so that no index of ours can run past its end.
                Log.Warn("weapon panel has " + native.Length + " cells, " + Boxes.Length + " expected: no store cells");
                var type = native.GetType().GetElementType();
                var next = Array.CreateInstance(type, Boxes.Length);
                for (int i = 0; i < Boxes.Length; i++) next.SetValue(Blank(type), i);
                Fields.Set(__instance, "pylonElementSets", next);
                return;
            }
            var cells = new List<StoreCells.Cell>();
            for (int i = 0; i < Boxes.Length; i++)
            {
                if (Boxes[i] == null) continue;
                var box = __instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == Boxes[i]);
                if (!box) { Log.Warn("weapon panel has no " + Boxes[i]); continue; }
                if (Titles[i] == null) { box.gameObject.SetActive(false); continue; }
                TMP_Text Text(string name) => box.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t.name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
                var title = Text("Title");
                if (title) title.text = Titles[i];
                cells.Add(new StoreCells.Cell { title = title, index = i, store = Text("WPN"), left = Text("Value") });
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
        internal struct Cell { internal int index; internal TMP_Text title, store, left; }
        List<Cell> cells;
        readonly List<WeaponInfo> seen = new List<WeaponInfo>();
        readonly List<int> rounds = new List<int>();
        WeaponManager manager;
        Aircraft aircraft;
        internal void Bind(WeaponManager weapons, List<Cell> rows)
        {
            foreach (var c in rows)
                foreach (var t in new[] { c.title, c.store, c.left })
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
        static string Name(WeaponInfo i) => string.IsNullOrEmpty(i.shortName) ? i.weaponName : i.shortName;
        void Count(int index)
        {
            if (!manager.HardpointsIndexes.TryGetValue(index, out var weapons)) return;
            foreach (var w in weapons)
            {
                if (!w || !w.info) continue;
                int k = seen.IndexOf(w.info);
                if (k < 0) { k = seen.Count; seen.Add(w.info); rounds.Add(0); }
                rounds[k] += w.GetAmmoTotal();
            }
        }
        void Refresh()
        {
            foreach (var c in cells)
            {
                seen.Clear(); rounds.Clear();
                Count(c.index);
                if (c.index == FitDisplay.Middle) Count(FitDisplay.Pod);
                if (c.store) c.store.text = seen.Count == 0 ? "--" : string.Join("\n", seen.Select(Name));
                // The three middle cells have no line for the name: it goes in front of the rounds.
                if (c.left) c.left.text = c.store ? string.Join("\n", rounds) : seen.Count == 0 ? "--" : string.Join("\n", seen.Select((i, k) => Name(i) + " " + rounds[k]));
            }
        }
    }
}
