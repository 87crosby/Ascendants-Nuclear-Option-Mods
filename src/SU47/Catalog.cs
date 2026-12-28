using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using BepInEx.Logging;
using NuclearOption.SavedMission;

namespace SU47
{
    // Optional menu extension. Resolve content after Blueprinter and Armory finish.
    internal static class Catalog
    {
        static bool Shape(GameObject model,out Bounds b)
        {
            b=new Bounds();
            bool found=false;
            var root=model.transform.worldToLocalMatrix;
            foreach(var child in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if(!child.sharedMesh || !child.TryGetComponent<MeshRenderer>(out var renderer) || !renderer.enabled)continue;
                var m=root*child.transform.localToWorldMatrix;
                var local=child.sharedMesh.bounds;
                for(int i=0;i<8;i++)
                {
                    var point=m.MultiplyPoint3x4(local.center+Vector3.Scale(local.extents,
                        new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1)));
                    if(!found){found=true;b=new Bounds(point,Vector3.zero);}
                    else b.Encapsulate(point);
                }
            }
            return found;
        }
        internal static void Extend(Encyclopedia book,AircraftDefinition d,ManualLogSource log)
        {
            var ap=d.aircraftParameters;
            if(ap.StandardLoadouts.Length!=5 || Encyclopedia.WeaponLookup==null)return;
            var sets=d.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            // Resolve the shared catalog only after the installed Armory has registered.
            // Do not serialize, clone or patch an item, or modify another aircraft.
            var offered=new Dictionary<string,WeaponMount>();
            void Offer(string key,params int[] stations)
            {
                var w=Encyclopedia.WeaponLookup.Values.FirstOrDefault(m=>m && m.jsonKey==key);
                if(!w || !w.prefab || !w.IsAllowed(false) || !Shape(w.prefab,out var box))return;
                var half=Vector3.Max(box.max,-box.min);
                foreach(var i in stations)
                {
                    bool bay=i==4;
                    if(half.x>(bay ? .433f:i==3 ? .30f:.55f) || half.z>(bay?2.105f:i==3?1.96f:2.68f)
                       || box.max.y>(bay ? .23f:.117f) || -box.min.y>(bay ? .706f:1.15f))continue;
                    if(!sets[i].weaponOptions.Contains(w))sets[i].weaponOptions.Add(w);
                    offered[key]=w;
                }
            }
            const string shortRange="SU35_R74_single", active="SU35_R771_single", compact="SU35_R77M_single",
                strike="SU34_GK500_single", multirole="SU34_ARMB_single", internalPair="SU57_GK500_bay2";
            Offer(shortRange,1,2,3,4);
            Offer(active,1,2,4);
            Offer(compact,1,2,3,4);
            Offer(strike,1,2);
            Offer(multirole,1);
            Offer(internalPair,4);
            const string builtIn="SU57_GSh301_internal";
            if(Encyclopedia.WeaponLookup.TryGetValue(builtIn,out var fixedItem) && fixedItem && fixedItem.IsAllowed(false))
            {
                if(!sets[0].weaponOptions.Contains(fixedItem))sets[0].weaponOptions.Add(fixedItem);
                offered[builtIn]=fixedItem;
            }
            var rows=ap.StandardLoadouts.ToList();
            void Add(string label,float fuel,params string[] keys)
            {
                var options=rows[1].loadout.Weapons().ToList();
                if(offered.TryGetValue(builtIn,out var cannon))options[0]=cannon;
                for(int i=0;i<keys.Length;i++)
                {
                    if(keys[i]==null)continue;
                    if(!offered.TryGetValue(keys[i],out var w) || !sets[i+1].weaponOptions.Contains(w))return;
                    options[i+1]=w;
                }
                rows.Add(new StandardLoadout{Name="Berkut "+label,FuelRatio=fuel,loadout=Game035.Row(options)});
            }
            Add("Patrol",.68f,active,compact,shortRange,compact);
            Add("Intercept",.55f,compact,active,shortRange,active);
            Add("Internal",.72f,null,null,null,compact);
            Add("Strike",.72f,strike,strike,shortRange,compact);
            Add("Mixed",.70f,multirole,compact,shortRange,internalPair);
            ap.StandardLoadouts=rows.ToArray();
            Game035.Default(ap, rows.Select(r=>Game035.Row(r.loadout.Weapons().ToList())).ToList());
            log.LogInfo($"Berkut catalog {offered.Count} optional items, {rows.Count-5} presets");
        }
    }
}
