using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace H20
{
    // Two internal mirrored pairs. Use encyclopedia references so saves and mission
    // restrictions resolve through the game's existing entries.
    internal static class Fit
    {
        internal static void Configure(Encyclopedia book,Aircraft a,Dictionary<string,UnitPart> parts)
        {
            var blank=AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            var fallback=book.weaponMounts.First(w=>w && w.jsonKey=="bomb_500_single");
            int id=0;
            HardpointSet Pair(string label,string parent,float x,float station,float y)
            {
                var set=new HardpointSet{name=label,precludingHardpointSets=new List<byte>(),
                    weaponOptions=new List<WeaponMount>{null,fallback}};
                foreach(int d in new[]{-1,1})
                {
                    string side=d<0?"L":"R";
                    var owner=parts[parent];
                    var t=new GameObject("H20_Station_"+id).transform;
                    t.SetParent(owner.transform,false);
                    t.rotation=a.transform.rotation;
                    t.position=a.transform.TransformPoint(new Vector3(d*x,y,12f-station));
                    var point=new Hardpoint{part=owner,transform=t,HardpointIndex=id++,bayDoors=new[]{owner.transform.Find("H20_Bay_"+side).GetComponent<BayDoor>()},
                        BuiltInWeapons=Array.Empty<Weapon>(),BuiltInTurrets=Array.Empty<Turret>()};
                    blank.SetValue(point,Array.CreateInstance(blank.FieldType.GetElementType(),0));
                    set.hardpoints.Add(point);
                }
                return set;
            }
            a.weaponManager.hardpointSets=new[]{
                Pair("Inner bay","H20",.58f,12.71f,.18f),
                Pair("Outer bay","H20",1.71f,12.71f,.18f)
            };
            var ap=a.definition.aircraftParameters;
            ap.StandardLoadouts=new[]{Row("Standard",.64f,fallback,fallback),Row("Ferry",1,null,null)};
            Game035.Default(ap, ap.StandardLoadouts.Select(r=>Game035.Row(r.loadout.Weapons().ToList())).ToList());
            a.loadout=Game035.Row(ap.DefaultPlayerLoadout.Weapons().ToList());
        }
        static StandardLoadout Row(string title,float fuel,params WeaponMount[] selection)=>
            new StandardLoadout{Name=title,FuelRatio=fuel,loadout=Game035.Row(selection.ToList())};

        internal static void Armory(Encyclopedia book,AircraftDefinition def)
        {
            var ap=def.aircraftParameters;
            var stations=def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            var presets=ap.StandardLoadouts.ToList();
            void Add(string key,string title,int pairs,float fuel)
            {
                var mount=book.weaponMounts.FirstOrDefault(m=>m && m.jsonKey==key && m.prefab && m.IsAllowed(false));
                if(!mount || presets.Any(row=>row.Name==title))return;
                var choice=new WeaponMount[stations.Length];
                for(int i=0;i<pairs;i++)
                {
                    var list=stations[i].weaponOptions;
                    if(!list.Contains(mount))list.Add(mount);
                    choice[i]=mount;
                }
                presets.Add(Row(title,fuel,choice));
            }
            Add("SU34_ALCM_single","Long Range",2,.78f);
            Add("SU34_LACM_single","Land Attack",2,.75f);
            Add("ARMORY_EAST_MANTA","Maritime",2,.78f);
            Add("ARMORY_EAST_CORMORANT","Coastal",2,.80f);
            Add("SU34_ASCM_single","Heavy Maritime",2,.72f);
            Add("SU34_ALBM_single","Heavy Pair",1,.78f);
            Add("ARMORY_EAST_HERON","Precision",2,.70f);
            Add("ARMORY_EAST_LOTUS","Glide",2,.68f);
            Add("SU34_GK1500_single","Heavy Glide",2,.65f);
            Add("ARMORY_EAST_PEBBLE","Conventional",2,.66f);
            ap.StandardLoadouts=presets.ToArray();
            Debug.Log("H20 available presets: "+string.Join(", ",presets.Select(r=>r.Name)));
        }
    }
}
