using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FS72
{
    // A seventh UI row, never a seventh saved column. Only Gyrfalcon gets the row.
    public sealed class GyrfalconMenu : MonoBehaviour
    {
        const string RowName="FS72_Presets";
        const int SavedColumns=6;
        LoadoutSelector panel;
        TMP_Dropdown picker;
        Slider fuel;
        List<WeaponSelector> selectors;
        StandardLoadout[] choices;
        bool applying;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(LoadoutSelector),"ShowHardpoints"),
                postfix:new HarmonyMethod(typeof(GyrfalconMenu),nameof(Show)));
            harmony.Patch(AccessTools.Method(typeof(WeaponSelector),"HoverWeapon"),
                prefix:new HarmonyMethod(typeof(GyrfalconMenu),nameof(ResolveLabel)));
        }

        // Preserve game filtering. Only expose a full combination when every
        // requested value actually occurs in the airbase's populated selectors.
        sealed class Options
        {
            internal readonly WeaponMount[] items;
            internal readonly HashSet<WeaponMount> allowed=new HashSet<WeaponMount>();
            internal Options(WeaponSelector row)
            {
                var entries=Fields.Get<IEnumerable>(row,"dropdownOptions").Cast<object>().ToArray();
                items=new WeaponMount[entries.Length];
                for(int i=0;i<entries.Length;i++)
                {
                    // Match native SetValue. DifferentValues also carries null
                    // but cannot be selected as an Empty inventory entry.
                    string kind=Fields.Get<object>(entries[i],"Item1").ToString();
                    var item=Fields.Get<WeaponMount>(entries[i],"Item2");
                    if(kind=="Empty")allowed.Add(null);
                    else if(kind=="Weapon" && item)
                    {
                        items[i]=item;
                        allowed.Add(item);
                    }
                }
            }
            internal static bool Supports(Options[] rows,StandardLoadout preset)=>
                preset!=null && !preset.disabled && preset.loadout?.Weapons()?.Count==rows.Length &&
                preset.loadout.Weapons().Select((m,i)=>rows[i].allowed.Contains(m)).All(ok=>ok);
        }
        static void FitText(TMP_Text text)
        {
            if(!text)return;
            float size=text.enableAutoSizing?text.fontSizeMax:text.fontSize;
            if(size<=0)return;
            // A native template can already use a generous max and a small
            // minimum. Never enlarge that minimum when adding choices.
            float minimum=text.enableAutoSizing?Mathf.Min(text.fontSizeMin,size*.72f):size*.72f;
            text.fontSizeMax=size;
            text.fontSizeMin=minimum;
            text.enableAutoSizing=true;
            text.enableWordWrapping=false;
            text.overflowMode=TextOverflowModes.Ellipsis;
        }
        static void Show(LoadoutSelector __instance, Aircraft ___aircraft, Transform ___backgroundTransform,
                         GameObject ___hardpointSelectorPrefab, List<WeaponSelector> ___weaponSelectors, Slider ___fuelLevel)
        {
            if(!___backgroundTransform)return;
            var old=___backgroundTransform.Find(RowName);
            if(old && old.TryGetComponent<GyrfalconMenu>(out _))
            {
                old.name=RowName+"_retired";
                old.gameObject.SetActive(false);
                Destroy(old.gameObject);
            }
            if(!Plugin.Definition || !___aircraft || ___aircraft.definition!=Plugin.Definition ||
                ___weaponSelectors==null || ___weaponSelectors.Count!=SavedColumns ||
                !___fuelLevel || !___hardpointSelectorPrefab || ___weaponSelectors.Any(row=>!row))return;
            var available=___weaponSelectors.Select(row=>new Options(row)).ToArray();
            for(int i=0;i<available.Length;i++)
                LabelCopies(___weaponSelectors[i],available[i].items,__instance);
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"Custom"};
            var presets=Plugin.Definition.aircraftParameters.StandardLoadouts.Where(p=>
                Options.Supports(available,p) && !string.IsNullOrWhiteSpace(p.Name) &&
                names.Add(p.Name)).ToArray();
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
            var self=node.AddComponent<GyrfalconMenu>();
            self.picker=Fields.Get<TMP_Dropdown>(shell,"dropdown");
            self.panel=__instance;
            self.fuel=___fuelLevel;
            // The game clears and reuses its List on aircraft changes. Hold a
            // snapshot of these six widgets, not a reference to the next list.
            self.selectors=___weaponSelectors.ToList();
            self.choices=presets;
            self.picker.onValueChanged=new TMP_Dropdown.DropdownEvent();
            self.picker.ClearOptions();
            self.picker.AddOptions(new[]{"Custom"}.Concat(presets.Select(row=>row.Name)).ToList());
            FitText(self.picker.captionText);
            FitText(self.picker.itemText);
            self.picker.SetValueWithoutNotify(0);
            self.picker.onValueChanged.AddListener(self.Select);
            self.panel.onLoadoutChange+=self.Sync;
        }
        void Start()
        {
            // AssignAircraft restores defaults after ShowHardpoints returns.
            // Reflect that first restored state without changing user settings.
            Sync();
        }
        bool Current()
        {
            if(!isActiveAndEnabled || !panel || !picker || !fuel || choices==null || selectors==null)return false;
            var aircraft=Fields.Get<Aircraft>(panel,"aircraft");
            var live=Fields.Get<List<WeaponSelector>>(panel,"weaponSelectors");
            return aircraft && aircraft.definition==Plugin.Definition &&
                live!=null && live.Count==SavedColumns && selectors.SequenceEqual(live) && selectors.All(s=>s);
        }
        void OnDisable()
        {
            if(panel)panel.onLoadoutChange-=Sync;
        }
        void OnEnable()
        {
            if(panel){panel.onLoadoutChange-=Sync;panel.onLoadoutChange+=Sync;Sync();}
        }
        void Select(int selection)
        {
            if(applying || !Current())return;
            if(selection<=0 || selection>choices.Length){Sync();return;}
            var choice=choices[selection-1];
            if(!Options.Supports(selectors.Select(s=>new Options(s)).ToArray(),choice)){Sync();return;}
            applying=true;
            try
            {
                for(int i=0;i<selectors.Count;i++)selectors[i].SetValue(choice.loadout.Weapons()[i]);
                fuel.SetValueWithoutNotify(choice.FuelRatio);
                panel.UpdateWeapons(true);
                panel.ChangeFuelLevel();
                if(Current() && Matches(choice,panel.GenerateLoadoutFromDropdowns()))panel.SaveDefaults();
            }
            finally {applying=false;}
            Sync();
        }
        bool Matches(StandardLoadout row,Loadout values)=>values?.Weapons()?.Count==SavedColumns &&
            Mathf.Abs(row.FuelRatio-fuel.value)<.001f && values.Weapons().SequenceEqual(row.loadout.Weapons());
        void Sync()
        {
            if(applying || !Current())return;
            var values=panel.GenerateLoadoutFromDropdowns();
            int found=Array.FindIndex(choices,row=>Matches(row,values));
            picker.SetValueWithoutNotify(found+1);
        }

        // Some add-ons use identical names on different menu entries. Never
        // rename the shared ScriptableObjects or the saved keys to disambiguate.
        static void LabelCopies(WeaponSelector selector,WeaponMount[] rows,LoadoutSelector panel)
        {
            var dropdown=Fields.Get<TMP_Dropdown>(selector,"dropdown");
            if(!dropdown || dropdown.options.Count!=rows.Length)return;
            var labels=dropdown.options.GroupBy(o=>o.text,StringComparer.OrdinalIgnoreCase)
                .Where(g=>g.Count()>1).Select(g=>g.Key).ToArray();
            if(labels.Length==0)return;
            var map=selector.GetComponent<GyrfalconRowLabels>();
            if(!map)map=selector.gameObject.AddComponent<GyrfalconRowLabels>();
            map.panel=panel;
            map.named.Clear();
            var used=new HashSet<string>(dropdown.options.Select(o=>o.text),StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<rows.Length;i++)
            {
                var m=rows[i];
                string label=dropdown.options[i].text;
                if(!m || !labels.Contains(label,StringComparer.OrdinalIgnoreCase))continue;
                string key=m.jsonKey??"";
                int cut=key.IndexOf('_');
                string source=cut>0?key.Substring(0,Math.Min(cut,9)):"BDF";
                string stem=label+" · "+source,text=stem;
                for(int n=2;!used.Add(text);n++)text=stem+" "+n;
                map.named[text]=m;
                dropdown.options[i].text=text;
            }
            FitText(dropdown.captionText);
            FitText(dropdown.itemText);
            dropdown.RefreshShownValue();
        }
        static bool ResolveLabel(WeaponSelector __instance,TMP_Text weaponLabel)
        {
            if(__instance.TryGetComponent<GyrfalconMenu>(out _))return false;
            if(!weaponLabel || !__instance.TryGetComponent<GyrfalconRowLabels>(out var map) ||
                !map.panel || !map.named.TryGetValue(weaponLabel.text,out var value))return true;
            map.panel.ShowMountInfo(value);
            return false;
        }
    }

    public sealed class GyrfalconRowLabels : MonoBehaviour
    {
        internal LoadoutSelector panel;
        internal readonly Dictionary<string,WeaponMount> named=new Dictionary<string,WeaponMount>();
    }
}
