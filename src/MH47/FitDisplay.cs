using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// The six cells of the donor's own weapon panel (tacScreen_UtilityHelo1). Their numbers are the HardpointIndex values of
    /// PayloadCatalog, so the native part works as it is; this only writes weapon name and rounds into the cells.
    /// The cargo hook has no cell: the native weapon list shows it.
    /// </summary>
    internal static class FitDisplay
    {
        // Box in the panel, by hardpoint index: right stub pylon, guns on the right, front of the hold, rear of the hold with whole hold and ramp gun, guns on the left, left stub pylon.
        static readonly string[] Boxes = { "Box_PylonR", "Box_DoorR", "Box_BayF", "Box_BayR", "Box_DoorL", "Box_PylonL" };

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
                cells.Add(new StoreCells.Cell { index = i, store = Text("Title"), left = Text("Value") });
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
        string Pod(int index)
        {
            foreach (var set in manager.hardpointSets)
                if (set.mount.WeaponMount is WeaponMount hung && hung && !hung.info && set.hardpoints.Any(h => h.HardpointIndex == index)) return hung.mountName;
            return "--";
        }
        void Refresh()
        {
            foreach (var c in cells)
            {
                // The guns of one side share a cell and add up, if they are of one kind.
                seen.Clear(); rounds.Clear();
                if (manager.HardpointsIndexes.TryGetValue(c.index, out var weapons))
                    foreach (var w in weapons)
                    {
                        if (!w || !w.info) continue;
                        int k = seen.IndexOf(w.info);
                        if (k < 0) { k = seen.Count; seen.Add(w.info); rounds.Add(0); }
                        rounds[k] += w.GetAmmoTotal();
                    }
                // The jamming pod is a countermeasure, not a weapon: it has no rounds and no info, but it hangs there.
                string empty = seen.Count == 0 ? Pod(c.index) : null;
                // This panel has one text in each box: name and rounds stand together unless a second text is there.
                if (c.store) c.store.text = empty ?? string.Join("\n", seen.Select((i, k) => (string.IsNullOrEmpty(i.shortName) ? i.weaponName : i.shortName) + (c.left ? "" : " " + rounds[k])));
                if (c.left) c.left.text = string.Join("\n", rounds);
            }
        }
    }
}
