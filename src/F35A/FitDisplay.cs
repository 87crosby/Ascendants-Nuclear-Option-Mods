using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace F35A
{
    /// <summary>
    /// The seven cells of the donor's own weapon panel (tacScreen_smallFighter1). Its cell numbers are our HardpointIndex
    /// values (Fit.cs), so the native part works as it is; this only writes weapon name and rounds into the cells.
    /// </summary>
    internal static class FitDisplay
    {
        // Box in the panel, by hardpoint index. Mid and outer pylon share the tip cell of their side.
        static readonly string[] Boxes = { "Box_TipR", "Box_PylonR", "Box_Bay-R", "Box_Gun", "Box_Bay_L", "Box_PylonL", "Box_TipL" };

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
                var box = __instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == Boxes[i]);
                if (!box) { Log.Warn("weapon panel has no " + Boxes[i]); continue; }
                TMP_Text Text(string name) => box.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t.name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
                cells.Add(new StoreCells.Cell { index = i, store = Text("WPN"), left = Text("Value") });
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
        internal struct Cell { internal int index; internal TMP_Text store, left; }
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
                // A bay cell holds the bomb and the air-to-air missile of its side, a tip cell the mid and the outer pylon.
                seen.Clear(); rounds.Clear();
                if (manager.HardpointsIndexes.TryGetValue(c.index, out var weapons))
                    foreach (var w in weapons)
                    {
                        if (!w || !w.info) continue;
                        int k = seen.IndexOf(w.info);
                        if (k < 0) { k = seen.Count; seen.Add(w.info); rounds.Add(0); }
                        rounds[k] += w.GetAmmoTotal();
                    }
                if (c.store) c.store.text = seen.Count == 0 ? "--" : string.Join("\n", seen.Select(i => string.IsNullOrEmpty(i.shortName) ? i.weaponName : i.shortName));
                if (c.left) c.left.text = string.Join("\n", rounds);
            }
        }
    }
}
