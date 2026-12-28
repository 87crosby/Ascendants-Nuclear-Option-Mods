using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace HC87
{
    // All native cargo selections use one weapon key. Compare payload contents
    // too, and apply a fresh manifest before the selector reads the live holds.
    public sealed class HC87Menu : MonoBehaviour
    {
        const string RowName="HC87_Presets";
        const string PageName="HC87_Lanes";
        Aircraft aircraft;
        Airbase airbase;
        LoadoutSelector panel;
        TMP_Dropdown picker;
        TMP_Dropdown page;
        Slider fuel;
        List<WeaponSelector> selectors;
        StandardLoadout[] choices;
        bool applying;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(LoadoutSelector),"ShowHardpoints"),
                postfix:new HarmonyMethod(typeof(HC87Menu),nameof(Show)));
            harmony.Patch(AccessTools.Method(typeof(CargoManagerUI),"TryAddToCargo"),
                prefix:new HarmonyMethod(typeof(HC87Menu),nameof(CheckCount)));
            harmony.Patch(AccessTools.Method(typeof(CameraSelectionState),"SetPreviewAircraft"),
                postfix:new HarmonyMethod(typeof(HC87Menu),nameof(Preview)));
            harmony.Patch(AccessTools.Method(typeof(CameraSelectionState),"MoveCamera"),
                prefix:new HarmonyMethod(typeof(HC87Menu),nameof(RaiseOrbit)),
                postfix:new HarmonyMethod(typeof(HC87Menu),nameof(RestoreOrbit)));
        }

        static Transform subject;
        static void Preview(Aircraft previewAircraft,bool ___fixedTarget,bool ___manualViewMode,
            ref float ___viewDistance,ref float ___cameraDistance,ref float ___cameraSmoothingVel,ref float ___orbitalAngle)
        {
            subject=null;
            if(___fixedTarget || !Plugin.Definition || !previewAircraft || previewAircraft.definition!=Plugin.Definition)return;
            subject=previewAircraft.transform;
            // The stock orbit sits at grass height beyond the apron on this span.
            ___cameraDistance=___viewDistance=74f;
            ___cameraSmoothingVel=0;
            if(!___manualViewMode)___orbitalAngle=subject.eulerAngles.y-24f;
        }
        static void RaiseOrbit(Transform ___target,bool ___manualViewMode,ref float ___cameraHeight,out float __state)
        {
            __state=-1;
            if(___manualViewMode || !subject || ___target!=subject)return;
            __state=___cameraHeight;
            ___cameraHeight=.46f;
        }
        static void RestoreOrbit(float __state, bool ___manualViewMode,ref float ___cameraHeight)
        {
            if(__state>=0 && !___manualViewMode)___cameraHeight=__state;
        }

        // Very small optional cargo can outrun the per-hold limit used by
        // LoadoutWriters.WriteMount before the rectangles fill the deck.
        static bool CheckCount(CargoManagerUI __instance,ref bool __result)
        {
            var hold=__instance.GetUnitCargo();
            if(!hold || !Plugin.Definition || hold.GetCargoDefinitions().Count<Loadout.MAX_CARGO_UNITS)return true;
            var a=hold.GetAircraft();
            if(!a || a.definition!=Plugin.Definition)return true;
            __result=false;
            return false;
        }

        static WeaponMount[] Options(WeaponSelector row)
        {
            var items=Fields.Get<IEnumerable>(row,"dropdownOptions");
            return items.Cast<object>().Select(entry=>Fields.Get<WeaponMount>(entry,"Item2")).ToArray();
        }

        // Charge limited vehicle stocks against the whole load. Checking each
        // lane in isolation would let three holds reserve the same depot stock.
        static bool Available(Loadout load,Airbase field)
        {
            var requests=new Dictionary<VehicleDefinition,int>();
            foreach(var mount in load.mounts)
            {
                if(mount.MountType!=MountType.Cargo)continue;
                foreach(string key in mount.CargoLoad.CarriedUnits)
                {
                    if(!Encyclopedia.Lookup.TryGetValue(key,out var unit)||!unit.IsAllowed(MissionManager.AllowEventContent))
                        return false;
                    if(GameManager.gameState==GameState.Editor||!(unit is VehicleDefinition v))continue;
                    if(!field||!field.HasVehicleDepot()||!field.CurrentHQ)return false;
                    requests.TryGetValue(v,out int n);
                    requests[v]=n+1;
                }
            }
            return requests.Count==0 || field.CurrentHQ.ignoreCargoSupply ||
                   requests.All(kv=>field.CurrentHQ.CanWithdrawVehicles(kv.Key,kv.Value));
        }

        static void Show(LoadoutSelector __instance, Aircraft ___aircraft, Transform ___backgroundTransform,
                         GameObject ___hardpointSelectorPrefab, List<WeaponSelector> ___weaponSelectors,
                         Slider ___fuelLevel, Airbase ___airbase)
        {
            if(!___backgroundTransform)return;
            foreach(string id in new[]{RowName,PageName})
            {
                var old=___backgroundTransform.Find(id);
                if(!old)continue;
                old.name=id+"_retired";
                old.gameObject.SetActive(false);
                Destroy(old.gameObject);
            }
            if(!Plugin.Definition || !___aircraft || ___aircraft.definition!=Plugin.Definition ||
                ___weaponSelectors.Count<3)return;
            var available=___weaponSelectors.Select(Options).ToArray();
            var ap=Plugin.Definition.aircraftParameters;
            var presets=ap.StandardLoadouts.Where(p=>
                p!=null && !p.disabled && p.loadout?.mounts.Count==available.Length &&
                p.loadout.mounts.Select((m,i)=>available[i].Contains(m.WeaponMount)).All(ok=>ok) &&
                Available(p.loadout,___airbase)).ToArray();
            if(presets.Length==0)return;
            // Native LoadDefaults only passes weapon keys to SetValue. For a
            // first-use custom cargo mount it reads units from customization.
            if(!GameManager.aircraftCustomization.ContainsKey(Plugin.Definition) &&
                presets.Any(p=>Same(p.loadout,ap.DefaultPlayerLoadout)))
                GameManager.aircraftCustomization.Add(Plugin.Definition,
                    new AircraftCustomization(ap.DefaultPlayerLoadout.Clone(),ap.DefaultFuelLevel,0));

            TMP_Dropdown Row(string id,string caption,float flex,List<string> items,out GameObject node)
            {
                node=Instantiate(___hardpointSelectorPrefab,___backgroundTransform);
                node.name=id;
                node.transform.SetSiblingIndex(___weaponSelectors[0].transform.GetSiblingIndex());
                var shell=node.GetComponent<WeaponSelector>();
                shell.enabled=false;
                Fields.Get<TMP_Text>(shell,"hardpointName").text=caption;
                Fields.Get<Button>(shell,"symmetryButton").gameObject.SetActive(false);
                Fields.Get<Button>(shell,"cargoButton").gameObject.SetActive(false);
                var layout=node.GetComponent<LayoutElement>();
                if(layout)layout.flexibleWidth=flex;
                var drop=Fields.Get<TMP_Dropdown>(shell,"dropdown");
                drop.onValueChanged=new TMP_Dropdown.DropdownEvent();
                drop.ClearOptions();
                drop.AddOptions(items);
                drop.SetValueWithoutNotify(0);
                return drop;
            }
            var presetsRow=Row(RowName,"Preset",6,new[]{"Custom"}.Concat(presets.Select(row=>row.Name)).ToList(),out var presetNode);
            var self=presetNode.AddComponent<HC87Menu>();
            self.picker=presetsRow;
            self.panel=__instance;
            self.aircraft=___aircraft;
            self.airbase=___airbase;
            self.fuel=___fuelLevel;
            self.selectors=___weaponSelectors;
            self.choices=presets;
            self.picker.onValueChanged.AddListener(self.Select);
            if(___weaponSelectors.Count==15)
            {
                self.page=Row(PageName,"Edit",3,new List<string>{"Cargo holds","Centre rails","Port rails","Starboard rails"},out _);
                self.page.onValueChanged.AddListener(self.ShowPage);
                self.ShowPage(0);
            }
            self.panel.onLoadoutChange+=self.Sync;
        }
        // Keep all 15 native selectors in their serialization order. Only
        // the three holds or one bank of four rails needs to occupy the row.
        void ShowPage(int index)
        {
            if(!page || selectors.Count!=15)return;
            page.SetValueWithoutNotify(index);
            for(int i=0;i<selectors.Count;i++)
                selectors[i].gameObject.SetActive((i<3?0:1+(i-3)/4)==index);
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
            if(!Available(choice.loadout,airbase)){Sync();return;}
            applying=true;
            try
            {
                for(int i=0;i<selectors.Count;i++)selectors[i].SetValue(choice.loadout.mounts[i].WeaponMount);
                fuel.SetValueWithoutNotify(choice.FuelRatio);
                aircraft.Networkloadout=choice.loadout.Clone();
                aircraft.weaponManager.SpawnWeapons();
                panel.UpdateWeapons(false);
                panel.ChangeFuelLevel();
                panel.SaveDefaults();
                ShowPage(choice.loadout.mounts.Skip(3).Any(m=>m.WeaponMount)?1:0);
            }
            finally {applying=false;}
            Sync();
        }
        static bool Same(Loadout a,Loadout b)
        {
            if(a==null||b==null||a.mounts.Count!=b.mounts.Count)return false;
            for(int i=0;i<a.mounts.Count;i++)
            {
                var x=a.mounts[i];
                var y=b.mounts[i];
                if(x.WeaponMount!=y.WeaponMount||x.MountType!=y.MountType)return false;
                if(x.MountType==MountType.Cargo&&!x.CargoLoad.CarriedUnits.SequenceEqual(y.CargoLoad.CarriedUnits))return false;
            }
            return true;
        }
        void Sync()
        {
            if(applying || !panel || !picker || !fuel || choices==null)return;
            var current=panel.GenerateLoadoutFromDropdowns();
            int found=Array.FindIndex(choices,row=>Mathf.Abs(row.FuelRatio-fuel.value)<.001f &&
                Same(current,row.loadout));
            picker.SetValueWithoutNotify(found+1);
        }
    }
}
