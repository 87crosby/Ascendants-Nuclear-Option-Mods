using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace FB62
{
    public sealed class Fit : MonoBehaviour
    {
        internal Transform effectAnchor;
        public FuelTank[] cells;
        public float[] baseline;
        public MeshRenderer[] accessories;
        internal static WeaponMount Configure(Encyclopedia book, GameObject holder, Aircraft a, Dictionary<string,UnitPart> parts)
        {
            // This mount is an aircraft-specific external fuel pack. All other options
            // reference installed game assets by key. Never edit shared mount data.
            var tank=ScriptableObject.CreateInstance<WeaponMount>();
            tank.name=tank.jsonKey="FB62_RangeTank";
            tank.mountName="Caracal range tank";
            tank.prefab=new GameObject("FB62_ExternalFuel");
            tank.prefab.transform.SetParent(holder.transform,false);
            tank.ammo=1;
            tank.emptyMass=tank.mass=148f;
            tank.emptyCost=.8f;
            tank.emptyDrag=tank.drag=.038f;
            tank.emptyRCS=tank.RCS=.2f;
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
                    bool inside=parent=="fuselage_F";
                    var owner=parts[inside?parent:parent+side];
                    var t=new GameObject("FB62_"+parent+side+"_"+id).transform;
                    t.SetParent(owner.transform,false);
                    t.rotation=a.transform.rotation;
                    t.position=a.transform.TransformPoint(new Vector3(d*x,y,13.55f-station));
                    var p=new Hardpoint{part=owner,transform=t,HardpointIndex=choices[0]==tank||id>=9?-1:id++,bayDoors=Array.Empty<BayDoor>(),
                        BuiltInWeapons=Array.Empty<Weapon>(),BuiltInTurrets=Array.Empty<Turret>()};
                    if(inside)
                    {
                        p.bayDoors=new[]{owner.transform.Find("FB62_Bay_"+side).GetComponent<BayDoor>()};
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
            var twin=native["bomb_500_double"];
            var inner=source[4].weaponOptions.Concat(new[]{twin}).Where(w=>w && w.IsAllowed(false)).Distinct().ToArray();
            if(!inner.Contains(heavy))inner=inner.Concat(new[]{heavy}).ToArray();
            var sets=new[]{gun,Pair("Range tanks","gearbay_",3.86f,14.42f,-.69f,tank),
                Pair("Inboard pair","wing1_",5.28f,15.1f,-.605f,inner),
                Pair("Midwing pair","wing2_",7.03f,16.4f,-.475f,twin,medium,light,native["bomb_500_single"],native["AAM2_single"]),
                Pair("Outboard pair","wing2_",8.82f,17.86f,-.36f,light,medium),
                Pair("Bay outer","fuselage_F",.90f,12.60f,-.24f,heavy,medium,light),
                Pair("Bay centre","fuselage_F",.30f,12.60f,-.24f,heavy,medium,light)};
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
                Row("Fighter",.55f,fixedGun,null,native["AAM1_double"],medium,light,null,null),
                Row("Clean",.55f,fixedGun,null,null,null,null,null,null),
                Row("Long Range",1f,fixedGun,tank,null,null,light,medium,null),
                Row("Heavy Strike",.75f,fixedGun,tank,twin,twin,light,heavy,heavy),
                Row("Internal",.72f,fixedGun,null,null,null,null,heavy,heavy)};
            Game035.Default(ap, ap.StandardLoadouts.Select(r=>Game035.Row(r.loadout.Weapons().ToList())).ToList());
            a.loadout=Game035.Row(ap.DefaultPlayerLoadout.Weapons().ToList());
            var fit=a.gameObject.AddComponent<Fit>();
            fit.cells=new[]{parts["gearbay_L"].GetComponent<FuelTank>(),parts["gearbay_R"].GetComponent<FuelTank>()};
            fit.baseline=fit.cells.Select(c=>c.GetCapacity()).ToArray();
            fit.accessories=a.GetComponentsInChildren<MeshRenderer>(true).Where(r=>r.name.Contains("_Tank_")||r.name.Contains("_Rack")).ToArray();
            foreach(var r in fit.accessories)r.gameObject.SetActive(false);
            return tank;
        }
        void Start()=>Apply();
        internal void Apply()
        {
            var a=GetComponent<Aircraft>();
            var sets=a.weaponManager.hardpointSets;
            if(sets.Length!=7)return;
            GetComponent<HullContacts>()?.RefreshEquipment();
            bool range=sets[1].mount.WeaponMount==Plugin.RangeTank;
            foreach(var r in accessories)
            {
                if(!r)continue;
                int group=r.name.Contains("_Tank_")?1:r.name.Contains("_Rack0_")?2:r.name.Contains("_Rack1_")?3:4;
                r.gameObject.SetActive(sets[group].mount.WeaponMount!=null);
            }
            Capacity(range);
        }
        internal void Capacity(bool range)
        {
            // The auxiliary volume feeds the adjacent simulated cells. A change of fit
            // never creates fuel. Native refuel, leak, mass and consumption still apply.
            for(int i=0;i<cells.Length;i++)
            {
                var c=cells[i]; if(!c)continue;
                float next=baseline[i]+(range?1300f:0f);
                if(c.GetCapacity()==next)continue;
                Fields.Set(c,"fuelCapacity",next);
                if(c.fuelMass>next)c.Refuel(1f);
            }
            GetComponent<Aircraft>().RecalcFuelCapacity();
        }
    }
}

