using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MIG35Loadouts
{
    // Present a convenience selector above the original rows. The controls
    // still produce an ordinary six-entry save, with no extra network field.
    public sealed class PresetPicker : MonoBehaviour
    {
        const string RowName = "MIG35_Presets";
        LoadoutSelector panel;
        List<WeaponSelector> selectors;
        StandardLoadout[] choices;
        TMP_Dropdown dropdown;
        Slider fuel;
        bool changing;

        internal static void Install(Harmony harmony)
        {
            var show = AccessTools.Method(typeof(LoadoutSelector), "ShowHardpoints");
            if (show != null)
                harmony.Patch(show, postfix: new HarmonyMethod(typeof(PresetPicker), nameof(Display)));
        }

        // Use the game's filtered dropdowns to honor restrictions, availability
        // and player rank without duplicating any of the filtering logic.
        static HashSet<WeaponMount> Options(WeaponSelector selector)
        {
            var entries = (IEnumerable)AccessTools.Field(typeof(WeaponSelector), "dropdownOptions")
                .GetValue(selector);
            return new HashSet<WeaponMount>(entries.Cast<object>().Select(entry =>
                (WeaponMount)AccessTools.Field(entry.GetType(), "Item2").GetValue(entry)));
        }

        static void Display(LoadoutSelector __instance, Aircraft ___aircraft, Transform ___backgroundTransform,
            GameObject ___hardpointSelectorPrefab, List<WeaponSelector> ___weaponSelectors, Slider ___fuelLevel)
        {
            if (!___backgroundTransform) return;
            var old = ___backgroundTransform.Find(RowName);
            if (old)
            {
                old.gameObject.SetActive(false);
                old.name += "_retired";
                Destroy(old.gameObject);
            }
            if (!___aircraft || ___aircraft.definition?.jsonKey != "MIG35" ||
                ___weaponSelectors.Count == 0 || !___fuelLevel) return;

            GameObject row = null;
            try
            {
                var options = ___weaponSelectors.Select(Options).ToArray();
                var parameters = ___aircraft.definition.aircraftParameters;
                var clean = new StandardLoadout {
                    Name = "Clean", loadout = Game035.Row(new WeaponMount[options.Length]), FuelRatio = parameters.DefaultFuelLevel
                };
                var choices = parameters.StandardLoadouts.Concat(new[] { clean }).Where(p =>
                    p != null && !p.disabled && p.loadout?.mounts?.Count == options.Length &&
                    p.loadout.Weapons().Select((m, i) => options[i].Contains(m)).All(ok => ok)).ToArray();
                if (choices.Length == 0) return;

                row = Instantiate(___hardpointSelectorPrefab, ___backgroundTransform);
                row.name = RowName;
                row.transform.SetSiblingIndex(___weaponSelectors[0].transform.GetSiblingIndex());
                var shell = row.GetComponent<WeaponSelector>();
                shell.enabled = false;
                var label = (TMP_Text)AccessTools.Field(typeof(WeaponSelector), "hardpointName").GetValue(shell);
                label.text = "Preset";
                var mirror = (Button)AccessTools.Field(typeof(WeaponSelector), "symmetryButton").GetValue(shell);
                if (mirror) mirror.gameObject.SetActive(false);
                // New in 0.35: the row's own cargo button. Native Initialize, which hides it, never runs on this row.
                var cargo = (Button)AccessTools.Field(typeof(WeaponSelector), "cargoButton").GetValue(shell);
                if (cargo) cargo.gameObject.SetActive(false);
                var picker = row.AddComponent<PresetPicker>();
                picker.dropdown = (TMP_Dropdown)AccessTools.Field(typeof(WeaponSelector), "dropdown").GetValue(shell);
                picker.dropdown.onValueChanged = new TMP_Dropdown.DropdownEvent();
                picker.dropdown.ClearOptions();
                picker.dropdown.AddOptions(new[] { "Custom" }.Concat(choices.Select(p => p.Name)).ToList());
                picker.dropdown.SetValueWithoutNotify(0);
                picker.dropdown.onValueChanged.AddListener(picker.Select);
                picker.fuel = ___fuelLevel;
                picker.choices = choices;
                picker.selectors = ___weaponSelectors;
                picker.panel = __instance;
                if (picker.isActiveAndEnabled) picker.ObservePanel();
                Menu.Log.LogInfo("MIG35 preset menu: " + string.Join(", ", choices.Select(p => p.Name)));
            }
            catch (Exception e)
            {
                if (row) { row.SetActive(false); Destroy(row); }
                Menu.Log.LogWarning("MIG35 extra selector unavailable. Native menu retained. " + e);
            }
        }

        void OnEnable() => ObservePanel();

        void Start()
        {
            // The native row may receive Awake after our OnEnable when its
            // entire panel was inactive during ShowHardpoints.
            if (dropdown) dropdown.onValueChanged.RemoveListener(GetComponent<WeaponSelector>().DropdownChanged);
        }

        void ObservePanel()
        {
            if (!panel) return;
            dropdown.onValueChanged.RemoveListener(GetComponent<WeaponSelector>().DropdownChanged);
            panel.onLoadoutChange -= Sync;
            panel.onLoadoutChange += Sync;
            Sync();
        }

        void OnDisable()
        {
            if (panel) panel.onLoadoutChange -= Sync;
        }

        void Select(int index)
        {
            if (changing || !panel || index <= 0 || index > choices.Length) { Sync(); return; }
            var choice = choices[index - 1];
            changing = true;
            try
            {
                for (int i = 0; i < selectors.Count; ++i)
                    selectors[i].SetValue(choice.loadout.mounts[i].WeaponMount);
                fuel.SetValueWithoutNotify(choice.FuelRatio);
                panel.UpdateWeapons(true);
                panel.ChangeFuelLevel();
                panel.SaveDefaults();
            }
            finally { changing = false; Sync(); }
        }

        void Sync()
        {
            if (changing || !panel || !dropdown || !fuel || choices == null) return;
            var current = panel.GenerateLoadoutFromDropdowns().Weapons();
            int index = Array.FindIndex(choices, choice =>
                Mathf.Abs(choice.FuelRatio - fuel.value) < .001f && current.SequenceEqual(choice.loadout.Weapons()));
            dropdown.SetValueWithoutNotify(index + 1);
        }
    }
}
