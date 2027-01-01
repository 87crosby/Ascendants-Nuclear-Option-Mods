using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BSO1
{
    // Preset selector for all eight hardpoint sets and the initial fuel. Plugin.cs installs the other hooks of the weapons code (Fit.Guard, FitDisplay).
    public sealed class BSO1Menu : MonoBehaviour
    {
        const string RowName="BSO1_Presets";
        LoadoutSelector panel;
        TMP_Dropdown picker;
        Slider fuel;
        List<WeaponSelector> selectors;
        StandardLoadout[] choices;
        bool applying;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(LoadoutSelector),"ShowHardpoints"),
                postfix:new HarmonyMethod(typeof(BSO1Menu),nameof(Show)));
            harmony.Patch(AccessTools.Method(typeof(WeaponSelector),"HoverWeapon"),
                prefix:new HarmonyMethod(typeof(BSO1Menu),nameof(ResolveLabel)));
            harmony.Patch(AccessTools.Method(typeof(AircraftSelectionMenu),"UpdateReadouts"),
                postfix:new HarmonyMethod(typeof(BSO1Menu),nameof(MarkOverload)));
        }

        // The game lets a player overload an aircraft, and so do we. The two weights turn amber over the limits of the bays and of the take-off;
        // the game's own warning sign for the take-off weight stays as it is.
        static readonly Color Amber=new Color(1f,.62f,.12f);
        static readonly Dictionary<TMP_Text,Color> plain=new Dictionary<TMP_Text,Color>();
        static void MarkOverload(Aircraft ___previewAircraft,TMP_Text ___loadoutWeight,TMP_Text ___grossWeight,float ___cachedGrossWeight)
        {
            bool ours=Plugin.Definition && ___previewAircraft && ___previewAircraft.definition==Plugin.Definition;
            float inside=ours?___previewAircraft.weaponManager.hardpointSets.Take(Fit.Dorsal).Sum(s=>s.mount.WeaponMount?Fit.Weight(s.mount.WeaponMount):0f):0f;
            Tint(___loadoutWeight,inside>Fit.InternalLimit);
            Tint(___grossWeight,ours && ___cachedGrossWeight>Flight.MaxKg);
        }
        static void Tint(TMP_Text text,bool over)
        {
            if(!text)return;
            if(!plain.TryGetValue(text,out var normal))
            {
                if(!over)return;
                foreach(var gone in plain.Keys.Where(k=>!k).ToArray())plain.Remove(gone);
                plain[text]=normal=text.color;
            }
            text.color=over?Amber:normal;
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
            var presets=Plugin.Definition.aircraftParameters.StandardLoadouts.Append(Fit.Ferry).Where(p=>
                p!=null && !p.disabled && p.loadout?.Weapons()?.Count==available.Length &&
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
            var self=node.AddComponent<BSO1Menu>();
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
                for(int i=0;i<selectors.Count;i++)selectors[i].SetValue(choice.loadout.Weapons()[i]);
                fuel.SetValueWithoutNotify(choice.FuelRatio);
                panel.UpdateWeapons(true);
                panel.ChangeFuelLevel();
                panel.SaveDefaults();
            }
            finally {applying=false;}
            Sync();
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
            var map=selector.gameObject.AddComponent<BSO1RowLabels>();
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
            if(!weaponLabel || !__instance.TryGetComponent<BSO1RowLabels>(out var map) ||
                !map.panel || !map.named.TryGetValue(weaponLabel.text,out var value))return true;
            map.panel.ShowMountInfo(value);
            return false;
        }
    }

    public sealed class BSO1RowLabels : MonoBehaviour
    {
        internal LoadoutSelector panel;
        internal readonly Dictionary<string,WeaponMount> named=new Dictionary<string,WeaponMount>();
    }
}
