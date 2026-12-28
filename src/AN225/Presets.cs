using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AN225
{
    /// <summary>Ready-made loads for the menu and the AI. Every row is packed here with the packer of the game; what does not fit is dropped and logged.</summary>
    internal static class Presets
    {
        // Keys of the game's own units, in packing order: the heaviest first, they stand at the ramp end and keep the mass centre back. Checked offline by Source/QA/Packing against sizes and masses of 0.35.
        internal static readonly (string title, string[] keys)[] Cargo =
        {
            ("Relief (8 fuel, 6 munitions)",            Many(6, "MunitionsContainer1", 8, "FuelContainer3")),
            ("Fuel (12 containers)",                    Many(12, "FuelContainer3")),
            ("Munitions (12 containers)",               Many(12, "MunitionsContainer1")),
            ("Armour (2 Spearhead, 2 AFV6, 2 LCV25)",   Many(2, "MBT1", 2, "6x6_1_IFV", 1, "LightTruck1_AT", 1, "LightTruck1_AA")),
            ("Armoured group (2 Spearhead, 2 Linebreaker, AFV6 AA)", Many(2, "MBT1", 1, "Linebreaker_IFV", 1, "Linebreaker_APC", 1, "6x6_1_AA")),
            ("Mechanized (5 AFV6, 6 LCV25)",            Many(2, "6x6_1_IFV", 2, "6x6_1_APC", 1, "6x6_1_AT", 4, "LightTruck1_AT", 2, "LightTruck1_AA")),
            ("Wheeled armour (5 AFV8, 5 LCV25)",        Many(2, "AFV8_IFV", 2, "AFV8_APC", 1, "AFV8_SAM", 3, "LightTruck1_AT", 2, "LightTruck1_AA")),
            ("Air defence battery (radar, 4 R9, 3 trucks)", Many(1, "HLT-R", 1, "HLT-FC", 1, "Truck2-M", 1, "HLT-FT", 4, "Truck2-RSAM")),
            ("Front line air defence (4 SAM, Anvil)",   Many(2, "Linebreaker_SAM", 2, "AFV8_SAM", 1, "SPAAG2")),
            ("Rocket artillery (4 MLRS, 4 supply)",     Many(4, "Truck2-MLRS", 2, "Truck2-M", 1, "HLT-FT", 1, "Truck2-FT")),
            ("Engineers (4 HLT-E, 6 dozers, 2 munitions)", Many(4, "HLT-E", 6, "UGVDozer1", 2, "MunitionsContainer1")),
            ("Light column (8 MRAP, 4 LCV45)",          Many(8, "Truck2-MRAP", 4, "LCV45")),
        };

        /// <summary>The oversize loads of this mod, with their escort at the ramp end so that it is out of the way first. "" stands for the load itself.
        /// They are unloaded on the ground, which the AI never does, so these rows are for players.</summary>
        internal static readonly (string title, string load, string[] keys)[] Oversize =
        {
            ("Field depot (2 AFV6 AA, 2 LCV25)",        LoadArt.Field, Many(2, "6x6_1_AA", 2, "LightTruck1_AA")),
            ("Surveillance radar (2 AFV6 AA, 2 LCV25)", LoadArt.Radar, Many(2, "6x6_1_AA", 2, "LightTruck1_AA")),
            ("Power plant",                             LoadArt.Power, new string[0]),
        };
        /// <summary>Loads of the Armory's own cargo units. Their sizes belong to the Armory, so each row takes as many of its list as the packer of the
        /// game finds room for, and says so in its name. The heaviest first. Without the Armory there are none of them.</summary>
        internal static readonly (string title, (string key, string word, int most)[] wanted)[] Armory =
        {
            ("Air defence site", new[] { ("MC36_LRSAMLauncher_Unit", "R9", 4), ("MC36_RadarContainer1", "radar", 1), ("MC36_SAMTurret1", "RAM-45", 2), ("MC36_AAGunContainer", "AA gun", 2) }),
            ("Fire support",     new[] { ("MC36_MunitionsContainer27T_Unit", "27 t munitions", 1), ("MC36_ArtilleryTruck", "artillery", 3), ("MC36_MortarCarrier", "mortar", 4) }),
            ("Heavy munitions",  new[] { ("MC36_MunitionsContainer27T_Unit", "27 t munitions", 6) }),
        };
        const float ArmoryKg = 200000f;
        static bool armoryAdded;
        internal static readonly List<StandardLoadout> PlayerOnly = new List<StandardLoadout>();

        static string[] Many(params object[] list)
        {
            var keys = new List<string>();
            for (int i = 0; i < list.Length; i += 2) for (int k = 0; k < (int)list[i]; k++) keys.Add((string)list[i + 1]);
            return keys.ToArray();
        }

        /// <summary>Fuel for a load: 35 % at most, less when the take-off mass would go over 98 % of the limit. Steps of 5 %.</summary>
        internal static float Fuel(float kg) => Mathf.Clamp(Mathf.Floor(Mathf.Min(.35f, (Flight.MaxKg * .98f - Flight.DryKg - kg) / Flight.FuelKg) * 20f + .001f) / 20f, .15f, 1f);

        internal static Loadout Row(IEnumerable<WeaponMount> mounts)
        {
            var load = new Loadout();
            Fields.Get<List<Loadout.InspectorMount>>(load, "_mounts").AddRange(mounts.Select(m => new Loadout.InspectorMount { WeaponMount = m }));
            return load;
        }

        static Dictionary<string, UnitDefinition> Units(Encyclopedia book) =>
            book.otherUnits.Concat<UnitDefinition>(book.vehicles).Where(u => u && u.jsonKey != null).GroupBy(u => u.jsonKey).ToDictionary(g => g.Key, g => g.First());

        // The serialized half of a load is written, the only one that a cloned aircraft takes along.
        static StandardLoadout Load(string title, float fuel, WeaponMount mount, List<UnitDefinition> load)
        {
            var recipe = new Loadout();
            var list = Fields.Get<List<Loadout.InspectorMount>>(recipe, "_mounts");
            for (int i = 0; i < Fit.Sets; i++) list.Add(default);
            if (load.Count > 0) list[0] = new Loadout.InspectorMount { WeaponMount = mount, CargoLoad = new Loadout.InspectorCargoLoad { Units = load } };
            return new StandardLoadout { Name = title, FuelRatio = fuel, loadout = recipe };
        }
        // Packs a row with the packer of the game. Null with a line in the log when a unit is missing or does not fit.
        static List<UnitDefinition> Pack(string title, IEnumerable<string> keys, Dictionary<string, UnitDefinition> units, out float kg)
        {
            var pack = new RectPacker(Fit.Width, Fit.Length);
            var load = new List<UnitDefinition>();
            kg = 0f;
            foreach (string key in keys)
            {
                string bad = null;
                if (!units.TryGetValue(key, out var u) || !u.unitPrefab || !u.IsAllowed(false)) bad = key + " missing";
                else
                {
                    float one = u.unitPrefab.GetComponent<Unit>().GetPrefabMass();      // the masses in the definitions may not be filled yet
                    kg += one;
                    if (one <= 0f || kg > Fit.PayloadKg || u.height > Rig.HoldHeight || !pack.Insert(u.width, u.length).HasValue) bad = key + " does not fit, " + kg.ToString("F0") + " kg";
                }
                if (bad != null) { Rigging.Log("preset " + title + " left out: " + bad); return null; }
                load.Add(u);
            }
            Rigging.Log("preset " + title + " | " + kg.ToString("F0") + " kg | fuel " + Fuel(kg).ToString("F2"));
            return load;
        }

        // Runs before the game has filled its lookup and the masses of its units: definitions come from the lists of the book.
        internal static void Configure(Encyclopedia book, Aircraft a, WeaponMount mount)
        {
            var units = Units(book);
            var rows = new List<StandardLoadout>();
            foreach (var (title, keys) in Cargo)
            {
                var load = Pack(title, keys, units, out float kg);
                if (load != null) rows.Add(Load(title, Fuel(kg), mount, load));
            }
            rows.Add(Load("Ferry", 1f, mount, new List<UnitDefinition>()));
            var ap = a.definition.aircraftParameters;
            ap.StandardLoadouts = rows.ToArray();
            ap.DefaultPlayerLoadout = rows[0].loadout;
            ap.DefaultFuelLevel = rows[0].FuelRatio;
            a.loadout = rows[0].loadout;
        }

        /// <summary>After the Armory has made its units: its rows, behind the other cargo.</summary>
        internal static void AddArmory(Encyclopedia book, AircraftDefinition def)
        {
            if (armoryAdded) return;
            armoryAdded = true;
            var ap = def.aircraftParameters;
            var mount = def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets[0].weaponOptions.First(m => m);
            var units = Units(book);
            var rows = ap.StandardLoadouts.ToList();
            int at = rows.FindIndex(r => r.Name == "Ferry");
            foreach (var (title, wanted) in Armory)
            {
                var pack = new RectPacker(Fit.Width, Fit.Length);
                var load = new List<UnitDefinition>();
                var words = new List<string>();
                float kg = 0f;
                foreach (var (key, word, most) in wanted)
                {
                    if (!units.TryGetValue(key, out var u) || !u.unitPrefab || !u.IsAllowed(false) || u.height > Rig.HoldHeight) continue;
                    float one = u.unitPrefab.GetComponent<Unit>().GetPrefabMass();
                    int n = 0;
                    while (one > 0f && n < most && kg + one <= ArmoryKg && pack.Insert(u.width, u.length).HasValue) { load.Add(u); kg += one; n++; }
                    if (n > 0) words.Add(n + " " + word);
                    if (n < most) Rigging.Log("preset " + title + ": " + n + " of " + most + " " + key + " (" + u.length.ToString("F1") + " x " + u.width.ToString("F1") + " x " + u.height.ToString("F1") + " m, " + one.ToString("F0") + " kg)");
                }
                if (load.Count == 0) { Rigging.Log("preset " + title + " left out: no such units"); continue; }
                Rigging.Log("preset " + title + " | " + string.Join(", ", words) + " | " + kg.ToString("F0") + " kg | fuel " + Fuel(kg).ToString("F2"));
                rows.Insert(at < 0 ? rows.Count : at++, Load(title + " (" + string.Join(", ", words) + ")", Fuel(kg), mount, load));
            }
            ap.StandardLoadouts = rows.ToArray();
        }

        /// <summary>After Loads has registered its units: one row for each that is there, behind the other cargo.</summary>
        internal static void AddOversize(Encyclopedia book, AircraftDefinition def)
        {
            if (PlayerOnly.Count > 0) return;
            var ap = def.aircraftParameters;
            var mount = def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets[0].weaponOptions.First(m => m);
            var units = Units(book);
            var rows = ap.StandardLoadouts.ToList();
            int at = rows.FindIndex(r => r.Name == "Ferry");
            foreach (var (title, own, keys) in Oversize)
            {
                var load = Pack(title, keys.Append(own), units, out float kg);
                if (load == null) continue;
                var row = Load(title, Fuel(kg), mount, load);
                row.disabled = true;            // only the choice of the AI looks at this; the menu below offers the row all the same
                PlayerOnly.Add(row);
                rows.Insert(at < 0 ? rows.Count : at++, row);
            }
            ap.StandardLoadouts = rows.ToArray();
        }
    }

    /// <summary>
    /// A preset row above the native load selectors, and one page of selectors at a time: the hold or four of the twelve rails.
    /// All cargo uses one weapon key, so the units are compared too and the whole load is laid down before the native panel reads it.
    /// </summary>
    public sealed class LoadMenu : MonoBehaviour
    {
        const string RowName = "AN225_Presets", PageName = "AN225_Page";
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
            // pairs of a private type and the mount
            Fields.Get<IEnumerable>(row, "dropdownOptions").Cast<object>().Select(entry => (WeaponMount)entry.GetType().GetField("Item2").GetValue(entry)).ToArray();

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
            var presets = ap.StandardLoadouts.Where(p => p != null && (!p.disabled || Presets.PlayerOnly.Contains(p)) && p.loadout?.mounts.Count == options.Length &&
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
            self.page = Row(PageName, "Edit", 3, new List<string> { "Cargo hold", "Pallets 1-4", "Pallets 5-8", "Pallets 9-12" }, out _);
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
