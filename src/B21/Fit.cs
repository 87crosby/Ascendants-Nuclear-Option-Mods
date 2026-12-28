using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace B21
{
    // Two independent internal sets. Use encyclopedia references so saves and mission
    // restrictions resolve through the game's existing entries.
    internal static class Fit
    {
        internal static void Configure(Encyclopedia book,Aircraft a,Dictionary<string,UnitPart> parts)
        {
            var blank=AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            var fallback=book.weaponMounts.First(w=>w && w.jsonKey=="bomb_500_single");
            int id=0;
            HardpointSet Bay(string label,string parent,float x,float station,float y)
            {
                var set=new HardpointSet{name=label,precludingHardpointSets=new List<byte>(),
                    weaponOptions=new List<WeaponMount>{null,fallback}};
                
                {
                    string side=x<0?"L":"R";
                    var owner=parts[parent];
                    var t=new GameObject("B21_Station_"+id).transform;
                    t.SetParent(owner.transform,false);
                    t.rotation=a.transform.rotation;
                    t.position=a.transform.TransformPoint(new Vector3(x,y,12f-station));
                    var point=new Hardpoint{part=owner,transform=t,HardpointIndex=id++,bayDoors=new[]{owner.transform.Find("B21_Bay_"+side).GetComponent<BayDoor>()},
                        BuiltInWeapons=Array.Empty<Weapon>(),BuiltInTurrets=Array.Empty<Turret>()};
                    blank.SetValue(point,Array.CreateInstance(blank.FieldType.GetElementType(),0));
                    set.hardpoints.Add(point);
                }
                return set;
            }
            a.weaponManager.hardpointSets=new[]{
                Bay("Left bay","B21",-1.16f,12.625f,-.205f),
                Bay("Right bay","B21",1.16f,12.625f,-.205f)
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
            void Add(string key,string title,int populated,float fuel)
            {
                var mount=book.weaponMounts.FirstOrDefault(m=>m && m.jsonKey==key && m.prefab && m.IsAllowed(false));
                if(!mount || presets.Any(row=>row.Name==title))return;
                var choice=new WeaponMount[stations.Length];
                for(int i=0;i<populated;i++)
                {
                    var list=stations[i].weaponOptions;
                    if(!list.Contains(mount))list.Add(mount);
                    choice[i]=mount;
                }
                presets.Add(Row(title,fuel,choice));
            }
            Add("ARMORY_WEST_SPECTRE_bay1_internal","Long Range",2,.78f);
            Add("ARMORY_WEST_SPECTRE_bay2_internal","Spectre Double",2,.68f);
            Add("ARMORY_WEST_SEAWRAITH","Maritime",2,.75f);
            Add("ARMORY_WEST_PHANTOM","Phantom",2,.80f);
            Add("ARMORY_WEST_SENTINEL_bay2_internal","Sentinel",2,.72f);
            Add("ARMORY_WEST_HAMMERHEAD","Heavy Pair",2,.78f);
            Add("ARMORY_WEST_VALKYRIE_bay1_internal","Valkyrie",2,.70f);
            Add("ARMORY_WEST_GLIDEDART","Glide",2,.68f);
            Add("ARMORY_WEST_STORMBREAKER_bay4_internal","Stormbreaker",2,.65f);
            Add("ARMORY_WEST_HAMMERHEAD_bay4_internal","Hammerhead",2,.66f);
            ap.StandardLoadouts=presets.ToArray();
            Debug.Log("B21 available presets: "+string.Join(", ",presets.Select(r=>r.Name)));
        }
    }
}
