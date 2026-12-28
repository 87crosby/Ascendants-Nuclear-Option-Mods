using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MH47
{
    // Preset selector for all hardpoint sets and the initial fuel, plus the hooks of the weapons code.
    public sealed class MH47Menu : MonoBehaviour
    {
        const string RowName="MH47_Presets";
        LoadoutSelector panel;
        TMP_Dropdown picker;
        Slider fuel;
        List<WeaponSelector> selectors;
        StandardLoadout[] choices;
        bool applying;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(LoadoutSelector),"ShowHardpoints"),
                postfix:new HarmonyMethod(typeof(MH47Menu),nameof(Show)));
            harmony.Patch(AccessTools.Method(typeof(WeaponSelector),"HoverWeapon"),
                prefix:new HarmonyMethod(typeof(MH47Menu),nameof(ResolveLabel)));
            harmony.Patch(AccessTools.Method(typeof(CargoManagerUI),nameof(CargoManagerUI.AllowedAndFits)),
                postfix:new HarmonyMethod(typeof(MH47Menu),nameof(Refuse)));
            FitDisplay.Install(harmony);
        }

        // The game compares the tables of a unit with the hold. Some bodies are larger than their tables (a dozer blade, a gun on the roof of a container)
        // and would stand in walls and roof. Only the hold of the MH-47 has these limits, so no other aircraft is concerned.
        static void Refuse(CargoLimits __0,UnitDefinition __2,ref bool __result)
        {
            if(__result && __0.dimensions==PayloadCatalog.HoldSize && __0.massLimit==PayloadCatalog.HoldMass && __2)
                __result=Array.IndexOf(PayloadCatalog.NotInHold,__2.jsonKey)<0;
        }

        // Preserve game filtering. Only expose a full combination when every
        // requested value actually occurs in the airbase's populated selectors.
        static WeaponMount[] Options(WeaponSelector row)
        {
            var items=Fields.Get<IEnumerable>(row,"dropdownOptions");
            return items.Cast<object>().Select(entry=>Fields.Get<WeaponMount>(entry,"Item2")).ToArray();
        }
        static void Show(LoadoutSelector __instance, Aircraft ___aircraft, Transform ___backgroundTransform,
                         GameObject ___hardpointSelectorPrefab, List<WeaponSelector> ___weaponSelectors, Slider ___fuelLevel)
        {
            if(!___backgroundTransform)return;
            var old=___backgroundTransform.Find(RowName);
            if(old)
            {
                old.name=RowName+"_retired";
                old.gameObject.SetActive(false);
                Destroy(old.gameObject);
            }
            if(!Plugin.Definition || !___aircraft || ___aircraft.definition!=Plugin.Definition ||
                ___weaponSelectors.Count!=___aircraft.weaponManager.hardpointSets.Length)return;
            var available=___weaponSelectors.Select(Options).ToArray();
            var presets=Plugin.Definition.aircraftParameters.StandardLoadouts.Concat(Fit.MenuOnly).Where(p=>
                p!=null && !p.disabled && p.loadout?.mounts.Count==available.Length &&
                p.loadout.Weapons().Select((m,i)=>available[i].Contains(m)).All(ok=>ok)).ToArray();
            if(presets.Length==0)return;
            var before=___weaponSelectors[0].transform.GetSiblingIndex();
            var node=Instantiate(___hardpointSelectorPrefab,___backgroundTransform);
            node.name=RowName;
            node.transform.SetSiblingIndex(before);
            var shell=node.GetComponent<WeaponSelector>();
            shell.enabled=false;
            var label=Fields.Get<TMP_Text>(shell,"hardpointName");
            label.text="Preset";
            var mirror=Fields.Get<Button>(shell,"symmetryButton");
            if(mirror)mirror.gameObject.SetActive(false);
            // 0.35: the row has a button that opens the cargo manager of its hardpoint set. The preset row has no set.
            var cargo=Fields.Get<Button>(shell,"cargoButton");
            if(cargo)cargo.gameObject.SetActive(false);
            var self=node.AddComponent<MH47Menu>();
            self.picker=Fields.Get<TMP_Dropdown>(shell,"dropdown");
            self.panel=__instance;
            self.fuel=___fuelLevel;
            self.selectors=___weaponSelectors;
            self.choices=presets;
            self.picker.onValueChanged=new TMP_Dropdown.DropdownEvent();
            self.picker.ClearOptions();
            self.picker.AddOptions(new[]{"Custom"}.Concat(presets.Select(row=>row.Name)).ToList());
            self.picker.SetValueWithoutNotify(0);
            self.picker.onValueChanged.AddListener(self.Select);
            self.panel.onLoadoutChange+=self.Sync;
            for(int i=0;i<available.Length;i++)
                LabelCopies(___weaponSelectors[i],available[i],__instance);
        }
        void OnDisable()
        {
            if(panel)panel.onLoadoutChange-=Sync;
        }
        void OnEnable()
        {
            if(panel){panel.onLoadoutChange-=Sync;panel.onLoadoutChange+=Sync;}
        }
        void Select(int selection)
        {
            if(applying || selection<=0 || selection>choices.Length){Sync();return;}
            var choice=choices[selection-1];
            applying=true;
            try
            {
                for(int i=0;i<selectors.Count;i++)selectors[i].SetValue(choice.loadout.mounts[i].WeaponMount);
                fuel.SetValueWithoutNotify(choice.FuelRatio);
                panel.UpdateWeapons(true);
                Stow(choice.loadout);
                panel.ChangeFuelLevel();
                panel.SaveDefaults();
            }
            finally {applying=false;}
            Sync();
        }
        // The rows of the menu know the mount only. What stands in the hold is taken by the panel from the spawned hold: fill that one first.
        void Stow(Loadout wanted)
        {
            var aircraft=Fields.Get<Aircraft>(panel,"aircraft");
            if(!aircraft || !wanted.mounts.Exists(m=>m.MountType==MountType.Cargo && m.CargoLoad.CarriedUnits.Count>0))return;
            var full=panel.GenerateLoadoutFromDropdowns();
            for(int i=0;i<full.mounts.Count;i++)
                if(wanted.mounts[i].MountType==MountType.Cargo && full.mounts[i].WeaponMount==wanted.mounts[i].WeaponMount)
                    full.mounts[i]=new Loadout.Mount(full.mounts[i].WeaponMount,new CargoLoad(new List<string>(wanted.mounts[i].CargoLoad.CarriedUnits)));
            aircraft.Networkloadout=full;
            aircraft.weaponManager.SpawnWeapons();
        }
        void Sync()
        {
            if(applying || !panel || !picker || !fuel || choices==null)return;
            var values=panel.GenerateLoadoutFromDropdowns().Weapons();
            int found=Array.FindIndex(choices,row=>Mathf.Abs(row.FuelRatio-fuel.value)<.001f &&
                values.SequenceEqual(row.loadout.Weapons()));
            picker.SetValueWithoutNotify(found+1);
        }

        // Some add-ons use identical names on different menu entries. Never
        // rename the shared ScriptableObjects or the saved keys to disambiguate.
        static void LabelCopies(WeaponSelector selector,WeaponMount[] rows,LoadoutSelector panel)
        {
            var dropdown=Fields.Get<TMP_Dropdown>(selector,"dropdown");
            if(!dropdown || dropdown.options.Count!=rows.Length)return;
            var labels=rows.Where(m=>m).GroupBy(m=>m.mountName).Where(g=>g.Count()>1).Select(g=>g.Key).ToArray();
            if(labels.Length==0)return;
            var map=selector.gameObject.AddComponent<MH47RowLabels>();
            map.panel=panel;
            for(int i=0;i<rows.Length;i++)
            {
                var m=rows[i];
                if(!m || !labels.Contains(m.mountName))continue;
                int cut=m.jsonKey.IndexOf('_');
                string source=cut>0?m.jsonKey.Substring(0,cut):"BDF";
                string text=m.mountName+" · "+source;
                if(map.named.ContainsKey(text))text+=" "+(i+1);
                map.named[text]=m;
                dropdown.options[i].text=text;
            }
            dropdown.RefreshShownValue();
        }
        static bool ResolveLabel(WeaponSelector __instance,TMP_Text weaponLabel)
        {
            if(!weaponLabel || !__instance.TryGetComponent<MH47RowLabels>(out var map) ||
                !map.panel || !map.named.TryGetValue(weaponLabel.text,out var value))return true;
            map.panel.ShowMountInfo(value);
            return false;
        }
    }

    public sealed class MH47RowLabels : MonoBehaviour
    {
        internal LoadoutSelector panel;
        internal readonly Dictionary<string,WeaponMount> named=new Dictionary<string,WeaponMount>();
    }
}
