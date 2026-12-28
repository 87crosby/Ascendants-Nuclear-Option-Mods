using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace FS72
{
    // Game-native equipment menu. Catalog objects are read only.
    internal static class Fit
    {
        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var native=book.weaponMounts.Where(x=>x).Where(x=>!string.IsNullOrEmpty(x.jsonKey)).GroupBy(x=>x.jsonKey).ToDictionary(k=>k.Key,k=>k.First());
            var source=a.weaponManager.hardpointSets;
            var gun=source[0];
            gun.precludingHardpointSets=new List<byte>();
            int id=0, serial=0;
            foreach(var point in gun.hardpoints)point.HardpointIndex=id++;
            var blank=AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            HardpointSet Pair(string label,string parent,float x,float station,float y,params WeaponMount[] choices)
            {
                var set=new HardpointSet{name=label,precludingHardpointSets=new List<byte>(),weaponOptions=new List<WeaponMount>{null}};
                set.weaponOptions.AddRange(choices);
                foreach(int d in new[]{-1,1})
                {
                    string side=d<0?"L":"R";
                    bool enclosed=parent=="fuselage_F";
                    var owner=parts[enclosed?parent:parent+side];
                    var t=new GameObject("FS72_"+parent+side+"_"+serial++).transform;
                    t.SetParent(owner.transform,false);
                    t.rotation=a.transform.rotation;
                    t.position=a.transform.TransformPoint(new Vector3(d*x,y,12.30f-station));
                    // Secondary bay lanes and shoulders have no dedicated icon on the nine-cell page.
                    var p=new Hardpoint{part=owner,transform=t,HardpointIndex=id>=9 ? -1 : id++,bayDoors=Array.Empty<BayDoor>(),
                        BuiltInWeapons=Array.Empty<Weapon>(),BuiltInTurrets=Array.Empty<Turret>()};
                    if(enclosed)
                    {
                        p.bayDoors=new[]{owner.transform.Find("FS72_Bay_"+side).GetComponent<BayDoor>()};
                        p.doorOpenDuration=2.4f;
                    }
                    blank.SetValue(p,Array.CreateInstance(blank.FieldType.GetElementType(),0));
                    set.hardpoints.Add(p);
                }
                return set;
            }
            var shortFit=native["AAM3_single"];
            var patrol=native["AAM1_single"];
            // Keep six saved columns and all legacy choices. Each of the four
            // internal game slots can now take a whole native rack.
            WeaponMount[] List(params string[] keys)=>keys.Select(k=>native[k]).ToArray();
            var inside=List("AAM1_internalx3","AAM2_double_internal","AAM3_triple_internal_flat",
                "AAM4_double_internal_compact","bomb_125_internalx2","bomb_250_internalx2","bomb_250_glide_internalx2",
                "AAM1_single","AAM2_single","AAM3_single");
            var inner=List("AAM1_single","AAM2_single","AAM3_single","AAM4_single","AAM1_double","AAM3_double",
                "AGM1_single","AGM1_double","bomb_250_single","bomb_250_glide_single","bomb_500_single","ECMPod1");
            var centre=List("AAM1_single","AAM2_single","AAM3_single","AAM4_single","AAM1_double","AAM3_double",
                "AGM1_single","AGM1_double","bomb_125_double","bomb_250_glide_single","ECMPod1");
            var outer=List("AAM3_single","AAM1_single","AAM3_double","ECMPod1");
            var sets=new[]{gun,Pair("Shoulders","wing1_",3.04f,13.34f,-.43f,inner),
                Pair("Inboard","wing1_",3.87f,13.89f,-.345f,inner),
                Pair("Centre","wing2_",5.21f,14.36f,-.29f,centre),
                Pair("Outboard","wing2_",6.77f,15.53f,-.222f,outer),
                Pair("Internal","fuselage_F",.526f,10.545f,-.358f,inside)};
            var second=Pair("Internal upper","fuselage_F",.526f,10.545f,.056f,inside);
            sets[5].hardpoints.AddRange(second.hardpoints);
            a.weaponManager.hardpointSets=sets;
            WingTrim.Install(a);
            var fixedGun=gun.weaponOptions.First(w=>w);
            StandardLoadout Row(string name,float fuel,params WeaponMount[] selection)
            {
                if(selection.Length!=sets.Length || selection.Where((w,i)=>w && !sets[i].weaponOptions.Contains(w)).Any())
                    throw new InvalidOperationException("Invalid fit "+name);
                return new StandardLoadout{Name=name,FuelRatio=fuel,loadout=Game035.Row(selection.ToList())};
            }
            var ap=a.definition.aircraftParameters;
            ap.StandardLoadouts=new[]{
                Row("Fighter",.64f,fixedGun,native["AAM2_single"],patrol,native["AAM4_single"],shortFit,inside[0]),
                Row("Clean",.55f,fixedGun,null,null,null,null,null),
                Row("Internal",.72f,fixedGun,null,null,null,null,inside[0]),
                Row("Interceptor",.69f,fixedGun,null,null,null,null,inside[1]),
                Row("Patrol",.90f,fixedGun,null,null,null,null,inside[3]),
                Row("Escort",.78f,fixedGun,native["ECMPod1"],native["AAM1_double"],native["AAM3_double"],shortFit,inside[2]),
                Row("Multirole",.67f,fixedGun,native["bomb_500_single"],native["AGM1_double"],patrol,native["AAM3_double"],inside[1]),
                Row("Strike",.71f,fixedGun,native["bomb_250_glide_single"],native["AGM1_single"],native["bomb_125_double"],shortFit,inside[5]),
                Row("Glide",.75f,fixedGun,null,null,null,null,inside[6]),
                Row("Light strike",.66f,fixedGun,null,null,null,null,inside[4])};
            Game035.Default(ap, ap.StandardLoadouts.Select(r=>Game035.Row(r.loadout.Weapons().ToList())).ToList());
            a.loadout=Game035.Row(ap.DefaultPlayerLoadout.Weapons().ToList());
        }
    }
}
