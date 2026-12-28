using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace SU47
{
    public sealed class Fit : MonoBehaviour
    {
        public MeshRenderer[] accessories;
        internal static void Configure(Encyclopedia book, Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var native=book.weaponMounts.Where(x=>x).Where(x=>!string.IsNullOrEmpty(x.jsonKey)).GroupBy(x=>x.jsonKey).ToDictionary(k=>k.Key,k=>k.First());
            var source=a.weaponManager.hardpointSets;
            var gun=source[0];
            gun.precludingHardpointSets=new List<byte>();
            int id=0;
            foreach(var point in gun.hardpoints)point.HardpointIndex=id++;
            var blank=AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            HardpointSet Pair(string label,string parent,float x,float station,float y,params WeaponMount[] choices)
            {
                var set=new HardpointSet{name=label,precludingHardpointSets=new List<byte>(),weaponOptions=new List<WeaponMount>{null}};
                set.weaponOptions.AddRange(choices);
                foreach(int d in new[]{-1,1})
                {
                    string side=d<0?"L":"R";
                    bool inside=parent=="SU47";
                    var owner=parts[inside?parent:parent+side];
                    var t=new GameObject("SU47_"+parent+side+"_"+id).transform;
                    t.SetParent(owner.transform,false);
                    t.rotation=a.transform.rotation;
                    t.position=a.transform.TransformPoint(new Vector3(d*x,y,12.70f-station));
                    var p=new Hardpoint{part=owner,transform=t,HardpointIndex=id++,bayDoors=Array.Empty<BayDoor>(),
                        BuiltInWeapons=Array.Empty<Weapon>(),BuiltInTurrets=Array.Empty<Turret>()};
                    if(inside)
                    {
                        p.bayDoors=new[]{owner.transform.Find("SU47_Bay_"+side).GetComponent<BayDoor>()};
                        p.doorOpenDuration=2.4f;
                    }
                    blank.SetValue(p,Array.CreateInstance(blank.FieldType.GetElementType(),0));
                    set.hardpoints.Add(p);
                }
                return set;
            }
            var light=native["AAM3_single"];
            var medium=native["AAM1_single"];
            var heavy=native["bomb_500_single"];
            var sets=new[]{gun,Pair("Inboard","wing1_",3.87f,14.99f,-.348f,medium,light,heavy),
                Pair("Midwing","wing2_",5.92f,13.69f,-.333f,light,medium,heavy),
                Pair("Outboard","wing2_",7.19f,12.91f,-.288f,light,medium),
                Pair("Internal bay","SU47",.454f,12.45f,-.26f,medium,light)};
            a.weaponManager.hardpointSets=sets;
            var fixedGun=gun.weaponOptions.First(w=>w);
            StandardLoadout Row(string name,float fuel,params WeaponMount[] selection)
            {
                if(selection.Where((w,i)=>w && !sets[i].weaponOptions.Contains(w)).Any())
                    throw new InvalidOperationException("Invalid fit "+name);
                return new StandardLoadout{Name=name,FuelRatio=fuel,loadout=Game035.Row(selection.ToList())};
            }
            var ap=a.definition.aircraftParameters;
            ap.StandardLoadouts=new[]{
                Row("Fighter",.55f,fixedGun,medium,medium,light,null),
                Row("Clean",.55f,fixedGun,null,null,null,null),
                Row("Long Range",.92f,fixedGun,null,null,light,medium),
                Row("Heavy Strike",.70f,fixedGun,heavy,heavy,light,medium),
                Row("Internal",.72f,fixedGun,null,null,null,medium)};
            Game035.Default(ap, ap.StandardLoadouts.Select(r=>Game035.Row(r.loadout.Weapons().ToList())).ToList());
            a.loadout=Game035.Row(ap.DefaultPlayerLoadout.Weapons().ToList());
            var fit=a.gameObject.AddComponent<Fit>();
            fit.accessories=a.GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.name.Contains("_Rack")).ToArray();
            foreach(var r in fit.accessories)r.gameObject.SetActive(false);
        }
        void Start()=>Apply();
        internal void Apply()
        {
            var sets=GetComponent<Aircraft>().weaponManager.hardpointSets;
            if(sets.Length!=5)return;
            GetComponent<HullContacts>()?.RefreshEquipment();
            foreach(var r in accessories)
            {
                if(!r)continue;
                int group=r.name.Contains("_Rack0_")?1:r.name.Contains("_Rack1_")?2:3;
                r.gameObject.SetActive(sets[group].mount.WeaponMount!=null);
            }
        }
    }
}
