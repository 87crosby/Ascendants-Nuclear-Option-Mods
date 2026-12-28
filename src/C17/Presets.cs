using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace C17
{
    /// <summary>Ready-made loads for the menu and the AI. Every row is packed here with the packer of the game; what does not fit is dropped and logged.</summary>
    internal static class Presets
    {
        // Keys of the game's own units, in packing order. Checked offline by Source/QA/Packing against sizes and masses of 0.35.
        internal static readonly (string title, string[] keys)[] Cargo =
        {
            ("Relief (2 fuel, 2 munitions)",     new[] { "FuelContainer3", "FuelContainer3", "MunitionsContainer1", "MunitionsContainer1" }),
            ("Fuel (6 containers)",              new[] { "FuelContainer3", "FuelContainer3", "FuelContainer3", "FuelContainer3", "FuelContainer3", "FuelContainer3" }),
            ("Munitions (6 containers)",         new[] { "MunitionsContainer1", "MunitionsContainer1", "MunitionsContainer1", "MunitionsContainer1", "MunitionsContainer1", "MunitionsContainer1" }),
            ("Armour (Spearhead, LCV25)",        new[] { "MBT1", "LightTruck1_AT" }),
            ("Mechanized (2 AFV6, 2 LCV25)",     new[] { "6x6_1_IFV", "6x6_1_APC", "LightTruck1_AT", "LightTruck1_AA" }),
            ("Linebreaker, AFV6, 2 LCV25",       new[] { "Linebreaker_IFV", "6x6_1_APC", "LightTruck1_AT", "LightTruck1_AA" }),
            ("Wheeled armour (2 AFV8, 3 UGV)",   new[] { "AFV8_IFV", "AFV8_APC", "UGV1_SAM", "UGV1_grenade", "UGV1_grenade" }),
            ("Air defence (2 AFV6 AA, 2 LCV25)", new[] { "6x6_1_AA", "6x6_1_AA", "LightTruck1_AA", "LightTruck1_AA" }),
            ("Engineers (2 HLT-E, 3 dozers)",    new[] { "HLT-E", "HLT-E", "UGVDozer1", "UGVDozer1", "UGVDozer1" }),
            ("Light column (4 MRAP, 2 LCV45)",   new[] { "Truck2-MRAP", "Truck2-MRAP", "Truck2-MRAP", "Truck2-MRAP", "LCV45", "LCV45" }),
            ("Mixed (AFV6, 2 LCV25, 2 containers)", new[] { "6x6_1_APC", "LightTruck1_AT", "LightTruck1_AA", "FuelContainer3", "MunitionsContainer1" }),
        };

        /// <summary>Fuel for a load: three quarters at most, less when the take-off mass would go over 98 % of the limit. Steps of 5 %.</summary>
        internal static float Fuel(float kg) => Mathf.Clamp(Mathf.Floor(Mathf.Min(.75f, (Flight.MaxKg * .98f - Flight.DryKg - kg) / Flight.FuelKg) * 20f) / 20f, .20f, 1f);

        internal static Loadout Row(IEnumerable<WeaponMount> mounts)
        {
            var load = new Loadout();
            Fields.Get<List<Loadout.InspectorMount>>(load, "_mounts").AddRange(mounts.Select(m => new Loadout.InspectorMount { WeaponMount = m }));
            return load;
        }

        // Runs before the game has filled its lookup and the masses of its units: definitions come from the lists of the book, and the
        // serialized half of the load is written, the only one that a cloned aircraft takes along.
        internal static void Configure(Encyclopedia book, Aircraft a, WeaponMount mount)
        {
            var units = book.otherUnits.Concat<UnitDefinition>(book.vehicles).Where(u => u && u.jsonKey != null).GroupBy(u => u.jsonKey).ToDictionary(g => g.Key, g => g.First());
            var rows = new List<StandardLoadout>();
            void Add(string title, float fuel, List<UnitDefinition> load)
            {
                var recipe = new Loadout();
                var list = Fields.Get<List<Loadout.InspectorMount>>(recipe, "_mounts");
                for (int i = 0; i < Fit.Sets; i++) list.Add(default);
                if (load.Count > 0) list[0] = new Loadout.InspectorMount { WeaponMount = mount, CargoLoad = new Loadout.InspectorCargoLoad { Units = load } };
                rows.Add(new StandardLoadout { Name = title, FuelRatio = fuel, loadout = recipe });
            }
            foreach (var (title, keys) in Cargo)
            {
                var pack = new RectPacker(Fit.Width, Fit.Length);
                var load = new List<UnitDefinition>();
                float kg = 0f;
                string bad = null;
                foreach (string key in keys)
                {
                    if (!units.TryGetValue(key, out var u) || !u.unitPrefab || !u.IsAllowed(false)) { bad = key + " missing"; break; }
                    float one = u.unitPrefab.GetComponent<Unit>().GetPrefabMass();
                    kg += one;
                    if (one <= 0f || kg > Fit.PayloadKg || u.height > Rig.HoldHeight || !pack.Insert(u.width, u.length).HasValue) { bad = key + " does not fit, " + kg.ToString("F0") + " kg"; break; }
                    load.Add(u);
                }
                if (bad != null) { Rigging.Log("preset " + title + " left out: " + bad); continue; }
                Add(title, Fuel(kg), load);
                Rigging.Log("preset " + title + " | " + kg.ToString("F0") + " kg | fuel " + Fuel(kg).ToString("F2"));
            }
            Add("Ferry", 1f, new List<UnitDefinition>());
            var ap = a.definition.aircraftParameters;
            ap.StandardLoadouts = rows.ToArray();
            ap.DefaultPlayerLoadout = rows[0].loadout;
            ap.DefaultFuelLevel = rows[0].FuelRatio;
            a.loadout = rows[0].loadout;
        }
    }

    /// <summary>
    /// A preset row above the native load selectors, and one page of selectors at a time: the hold or four of the eight rails.
    /// All cargo uses one weapon key, so the units are compared too and the whole load is laid down before the native panel reads it.
    /// </summary>
    public sealed class LoadMenu : MonoBehaviour
    {
        const string RowName = "C17_Presets", PageName = "C17_Page";
        Aircraft aircraft;
        Airbase airbase;
        LoadoutSelector panel;
        TMP_Dropdown picker, page;
        Slider fuel;
        List<WeaponSelector> selectors;
        StandardLoadout[] choices;
        bool applying;

        internal static void InstallPatches(Harmony h)
        {
            h.Patch(AccessTools.Method(typeof(LoadoutSelector), "ShowHardpoints"), postfix: new HarmonyMethod(typeof(LoadMenu), nameof(Show)));
            h.Patch(AccessTools.Method(typeof(CargoManagerUI), "TryAddToCargo"), prefix: new HarmonyMethod(typeof(LoadMenu), nameof(CheckCount)));
        }

        // Small containers can outrun the number of units that a load can be written with before the floor is full.
        static bool CheckCount(CargoManagerUI __instance, ref bool __result)
        {
            var hold = __instance.GetUnitCargo();
            if (!hold || hold.GetCargoDefinitions().Count < Loadout.MAX_CARGO_UNITS || !Airdrop.Own(hold.GetAircraft())) return true;
            __result = false;
            return false;
        }

        static WeaponMount[] Options(WeaponSelector row) =>
            Fields.Get<IEnumerable>(row, "dropdownOptions").Cast<object>().Select(entry => Fields.Get<WeaponMount>(entry, "Item2")).ToArray();

        // Vehicles come out of the stock of the depot: the whole load at once, not unit by unit.
        static bool Available(Loadout load, Airbase field)
        {
            var wanted = new Dictionary<VehicleDefinition, int>();
            foreach (var mount in load.mounts)
            {
                if (mount.MountType != MountType.Cargo) continue;
                foreach (string key in mount.CargoLoad.CarriedUnits)
                {
                    if (!Encyclopedia.Lookup.TryGetValue(key, out var unit) || !unit.IsAllowed(MissionManager.AllowEventContent)) return false;
                    if (GameManager.gameState == GameState.Editor || !(unit is VehicleDefinition v)) continue;
                    if (!field || !field.HasVehicleDepot() || !field.CurrentHQ) return false;
                    wanted.TryGetValue(v, out int n);
                    wanted[v] = n + 1;
                }
            }
            return wanted.Count == 0 || field.CurrentHQ.ignoreCargoSupply || wanted.All(kv => field.CurrentHQ.CanWithdrawVehicles(kv.Key, kv.Value));
        }

        static void Show(LoadoutSelector __instance, Aircraft ___aircraft, Transform ___backgroundTransform, GameObject ___hardpointSelectorPrefab,
                         List<WeaponSelector> ___weaponSelectors, Slider ___fuelLevel, Airbase ___airbase)
        {
            if (!___backgroundTransform) return;
            foreach (string id in new[] { RowName, PageName })
            {
                var old = ___backgroundTransform.Find(id);
                if (!old) continue;
                old.name = id + "_retired";
                old.gameObject.SetActive(false);
                Destroy(old.gameObject);
            }
            if (!Airdrop.Own(___aircraft) || ___weaponSelectors.Count != Fit.Sets) return;
            var options = ___weaponSelectors.Select(Options).ToArray();
            var ap = Plugin.Definition.aircraftParameters;
            var presets = ap.StandardLoadouts.Where(p => p != null && !p.disabled && p.loadout?.mounts.Count == options.Length &&
                p.loadout.mounts.Select((m, i) => !m.WeaponMount || options[i].Contains(m.WeaponMount)).All(ok => ok) && Available(p.loadout, ___airbase)).ToArray();
            if (presets.Length == 0) return;
            // The native defaults pass weapon keys only. On the first use of the aircraft the units are read from the customization.
            if (!GameManager.aircraftCustomization.ContainsKey(Plugin.Definition) && presets.Any(p => Same(p.loadout, ap.DefaultPlayerLoadout)))
                GameManager.aircraftCustomization.Add(Plugin.Definition, new AircraftCustomization(ap.DefaultPlayerLoadout.Clone(), ap.DefaultFuelLevel, 0));

            TMP_Dropdown Row(string id, string caption, float flex, List<string> items, out GameObject node)
            {
                node = Instantiate(___hardpointSelectorPrefab, ___backgroundTransform);
                node.name = id;
                node.transform.SetSiblingIndex(___weaponSelectors[0].transform.GetSiblingIndex());
                var shell = node.GetComponent<WeaponSelector>();
                shell.enabled = false;
                Fields.Get<TMP_Text>(shell, "hardpointName").text = caption;
                Fields.Get<Button>(shell, "symmetryButton").gameObject.SetActive(false);
                Fields.Get<Button>(shell, "cargoButton").gameObject.SetActive(false);
                var layout = node.GetComponent<LayoutElement>();
                if (layout) layout.flexibleWidth = flex;
                var drop = Fields.Get<TMP_Dropdown>(shell, "dropdown");
                drop.onValueChanged = new TMP_Dropdown.DropdownEvent();
                drop.ClearOptions();
                drop.AddOptions(items);
                drop.SetValueWithoutNotify(0);
                return drop;
            }
            var picker = Row(RowName, "Preset", 6, new[] { "Custom" }.Concat(presets.Select(p => p.Name)).ToList(), out var host);
            var self = host.AddComponent<LoadMenu>();
            self.picker = picker;
            self.panel = __instance;
            self.aircraft = ___aircraft;
            self.airbase = ___airbase;
            self.fuel = ___fuelLevel;
            self.selectors = ___weaponSelectors;
            self.choices = presets;
            picker.onValueChanged.AddListener(self.Select);
            self.page = Row(PageName, "Edit", 3, new List<string> { "Cargo hold", "Pallets 1-4", "Pallets 5-8" }, out _);
            self.page.onValueChanged.AddListener(self.ShowPage);
            self.ShowPage(___aircraft.loadout != null && ___aircraft.loadout.mounts.Skip(1).Any(m => m.WeaponMount) ? 1 : 0);
            __instance.onLoadoutChange += self.Sync;
            self.Sync();
        }
        // The native selectors keep their order, it is the order of the saved load. Only one page of them is shown.
        void ShowPage(int index)
        {
            if (!page) return;
            page.SetValueWithoutNotify(index);
            for (int i = 0; i < selectors.Count; i++) if (selectors[i]) selectors[i].gameObject.SetActive((i == 0 ? 0 : 1 + (i - 1) / 4) == index);
        }
        void OnDisable() { if (panel) panel.onLoadoutChange -= Sync; }
        void OnEnable() { if (panel) { panel.onLoadoutChange -= Sync; panel.onLoadoutChange += Sync; } }

        void Select(int selection)
        {
            if (applying || selection <= 0 || selection > choices.Length || !Available(choices[selection - 1].loadout, airbase)) { Sync(); return; }
            var choice = choices[selection - 1];
            applying = true;
            try
            {
                for (int i = 0; i < selectors.Count; i++) selectors[i].SetValue(choice.loadout.mounts[i].WeaponMount);
                fuel.SetValueWithoutNotify(choice.FuelRatio);
                aircraft.Networkloadout = choice.loadout.Clone();
                aircraft.weaponManager.SpawnWeapons();
                panel.UpdateWeapons(false);
                panel.ChangeFuelLevel();
                panel.SaveDefaults();
                ShowPage(choice.loadout.mounts.Skip(1).Any(m => m.WeaponMount) ? 1 : 0);
            }
            finally { applying = false; }
            Sync();
        }
        static bool Same(Loadout a, Loadout b)
        {
            if (a == null || b == null || a.mounts.Count != b.mounts.Count) return false;
            for (int i = 0; i < a.mounts.Count; i++)
            {
                var x = a.mounts[i]; var y = b.mounts[i];
                if (x.WeaponMount != y.WeaponMount || x.MountType != y.MountType) return false;
                if (x.MountType == MountType.Cargo && !x.CargoLoad.CarriedUnits.SequenceEqual(y.CargoLoad.CarriedUnits)) return false;
            }
            return true;
        }
        void Sync()
        {
            if (applying || !panel || !picker || !fuel || choices == null) return;
            var current = panel.GenerateLoadoutFromDropdowns();
            picker.SetValueWithoutNotify(Array.FindIndex(choices, p => Mathf.Abs(p.FuelRatio - fuel.value) < .001f && Same(current, p.loadout)) + 1);
        }
    }
}
