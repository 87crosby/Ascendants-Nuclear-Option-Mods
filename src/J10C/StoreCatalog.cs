using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace J10C
{
    // Menu references only. All inventory objects, including artwork, belong to
    // the game or Armory. Each group and each saved selection is a fresh list.
    internal static class StoreCatalog
    {
        static StandardLoadout Row(HardpointSet[] sets,string label,float fuel,params WeaponMount[] selections)
        {
            if(selections.Length!=sets.Length || selections.Where((m,i)=>m && !sets[i].weaponOptions.Contains(m)).Any())
                throw new InvalidOperationException("Invalid J10C preset "+label);
            return new StandardLoadout{Name=label,FuelRatio=fuel,loadout=Game035.Row(selections.ToList())};
        }
        static void Commit(AircraftParameters ap,IEnumerable<StandardLoadout> rows)
        {
            ap.StandardLoadouts=rows.ToArray();
            Game035.Default(ap, ap.StandardLoadouts.Select(r=>Game035.Row(r.loadout.Weapons().ToList())).ToList());
        }
        internal static void Configure(Encyclopedia book,Aircraft a,Dictionary<string,UnitPart> parts)
        {
            var manager=a.weaponManager;
            var fixedSlot=manager.hardpointSets.First();
            fixedSlot.precludingHardpointSets=new List<byte>();
            var baseItem=fixedSlot.weaponOptions.First(m=>m);
            var stock=book.weaponMounts.Where(m=>m && !string.IsNullOrEmpty(m.jsonKey))
                .GroupBy(m=>m.jsonKey).ToDictionary(g=>g.Key,g=>g.First());
            var light=stock["AAM3_single"];
            var standard=stock["AAM1_single"];
            var utility=stock["bomb_250_single"];
            var blank=AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            int id=0;
            foreach(var item in fixedSlot.hardpoints)item.HardpointIndex=id++;
            HardpointSet Group(string label,string part,float x,float station,float height,params WeaponMount[] choices)
            {
                var set=new HardpointSet{name=label,precludingHardpointSets=new List<byte>(),weaponOptions=new List<WeaponMount>{null}};
                set.weaponOptions.AddRange(choices);
                foreach(int d in new[]{-1,1})
                {
                    var key=part+(d<0?"L":"R");
                    var owner=parts[key];
                    var t=new GameObject("J10C_Menu_"+id).transform;
                    t.SetParent(owner.transform,false);
                    t.SetPositionAndRotation(a.transform.TransformPoint(d*x,height,9.55f-station),a.transform.rotation);
                    var point=new Hardpoint{part=owner,transform=t,HardpointIndex=id++,bayDoors=Array.Empty<BayDoor>(),
                        BuiltInWeapons=Array.Empty<Weapon>(),BuiltInTurrets=Array.Empty<Turret>()};
                    blank.SetValue(point,Array.CreateInstance(blank.FieldType.GetElementType(),0));
                    set.hardpoints.Add(point);
                }
                return set;
            }
            var sets=manager.hardpointSets=new[]{
                fixedSlot,
                Group("Fuselage","weaponbay_",.52f,7.62f,-1.059f,standard,utility),
                Group("Inner wing","wing1a_",1.80f,10.13f,-.741f,standard,utility,stock["bomb_500_single"]),
                Group("Mid wing","wing2_",2.995f,11.18f,-.71f,standard,light,utility),
                Group("Outer wing","wingtip_",4.185f,12.29f,-.655f,light)
            };
            var ap=a.definition.aircraftParameters;
            Commit(ap,new[]{
                Row(sets,"Fighter",.55f,baseItem,null,standard,standard,light),
                Row(sets,"Clean",.55f,baseItem,null,null,null,null)
            });
            a.loadout=Game035.Row(ap.DefaultPlayerLoadout.Weapons().ToList());
        }
        internal static void Attach(Encyclopedia book,AircraftDefinition def)
        {
            var sets=def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            var ap=def.aircraftParameters;
            var mounts=book.weaponMounts.Where(m=>m && m.prefab && !string.IsNullOrEmpty(m.jsonKey) && m.IsAllowed(false))
                .GroupBy(m=>m.jsonKey).ToDictionary(g=>g.Key,g=>g.First());
            string Key(string s)=>s.StartsWith("J35_",StringComparison.Ordinal)?s:"ARMORY_EAST_"+s;
            void Include(int index,params string[] keys)
            {
                var options=sets[index].weaponOptions;
                foreach(var k in keys)
                    if(mounts.TryGetValue(Key(k),out var option) && !options.Contains(option))options.Add(option);
            }
            Include(1,"PEARL","PEBBLE","FIREFLY","COMET","FINCH");
            Include(2,"VEGA","FINCH","SQUALL","COMET","LOTUS","IBIS","HERON","GREBE","PEARL","PEBBLE","J35_Torrent_single");
            Include(3,"VEGA","SQUALL","FINCH","COMET","SWIFT","LARK","PEARL","PEBBLE","FIREFLY","J35_Torrent_single");
            Include(4,"SWIFT","LARK","J35_Kite_single");
            var rows=ap.StandardLoadouts.Take(2).ToList();
            void Add(string label,float fuel,params string[] keys)
            {
                var choices=new List<WeaponMount>{rows[0].loadout.Weapons()[0]};
                foreach(var k in keys)
                {
                    if(k==null){ choices.Add(null);continue; }
                    if(!mounts.TryGetValue(Key(k),out var m) || !sets[choices.Count].weaponOptions.Contains(m))return;
                    choices.Add(m);
                }
                rows.Add(Row(sets,label,fuel,choices.ToArray()));
            }
            Add("Patrol",.76f,null,"VEGA","VEGA","SWIFT");
            Add("Multirole",.66f,"PEARL","HERON","VEGA","SWIFT");
            Add("Strike",.72f,"PEBBLE","LOTUS","PEARL","LARK");
            Add("Escort",.81f,null,"J35_Torrent_single","J35_Torrent_single","J35_Kite_single");
            Add("Interceptor",.63f,null,"SQUALL","COMET","LARK");
            Commit(ap,rows);
            Debug.Log("J10C catalog linked "+(rows.Count-2)+" Armory presets");
        }
    }
}
