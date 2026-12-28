using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace FB48
{
    public sealed class Fit : MonoBehaviour
    {
        public FuelTank[] cells;
        public float[] baseline;
        public MeshRenderer[] accessories;
        internal static WeaponMount Configure(Encyclopedia book, GameObject holder, Aircraft a, Dictionary<string,UnitPart> parts)
        {
            // This mount is an aircraft-specific external fuel pack. All other options
            // reference installed game assets by key. Never edit shared mount data.
            var tank=ScriptableObject.CreateInstance<WeaponMount>();
            tank.name=tank.jsonKey="FB48_RangeTank";
            tank.mountName="Skua range tank";
            tank.prefab=new GameObject("FB48_ExternalFuel");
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
                    var t=new GameObject("FB48_"+parent+side+"_"+serial++).transform;
                    t.SetParent(owner.transform,false);
                    t.rotation=a.transform.rotation;
                    t.position=a.transform.TransformPoint(new Vector3(d*x,y,12.55f-station));
                    // Secondary bay lanes and shoulders have no dedicated icon on the nine-cell page.
                    var p=new Hardpoint{part=owner,transform=t,HardpointIndex=choices[0]==tank || id>=9 ? -1 : id++,bayDoors=Array.Empty<BayDoor>(),
                        BuiltInWeapons=Array.Empty<Weapon>(),BuiltInTurrets=Array.Empty<Turret>()};
                    if(enclosed)
                    {
                        p.bayDoors=new[]{owner.transform.Find("FB48_Bay_"+side).GetComponent<BayDoor>()};
                        p.doorOpenDuration=2.4f;
                    }
                    blank.SetValue(p,Array.CreateInstance(blank.FieldType.GetElementType(),0));
                    set.hardpoints.Add(p);
                }
                return set;
            }
            var light=native["AAM3_single"];
            var medium=native["AAM1_single"];
            var heavy=native["bomb_500_double"];
            var inner=source[4].weaponOptions.Where(w=>w && w.IsAllowed(false)).Distinct().ToArray();
            var bays=new[]{light,medium,native["AAM2_single"],native["bomb_125_single"],native["bomb_250_single"]};
            var sets=new[]{gun,Pair("Shoulders / fuel","gearbay_",3.685f,12.96f,-.766f,tank,heavy,medium,light),
                Pair("Inboard pair","wing1_",5.385f,13.82f,-.486f,inner),
                Pair("Midwing pair","wing2_",6.765f,14.49f,-.506f,medium,light,native["bomb_500_single"],native["AAM2_single"]),
                Pair("Outboard pair","wing2_",7.825f,15.01f,-.534f,light,medium),
                Pair("Internal / four","fuselage_F",.292f,12.15f,.284f,bays)};
            // Preserve six saved columns, with two positions sharing each door.
            var outerLane=Pair("Outer lane","fuselage_F",.853f,12.15f,.284f,bays);
            sets[5].hardpoints.AddRange(outerLane.hardpoints);
            void Offer(int station, params string[] keys)
            {
                foreach(var key in keys)
                    if(native.TryGetValue(key,out var value) && value.IsAllowed(false)
                       && !sets[station].weaponOptions.Contains(value))sets[station].weaponOptions.Add(value);
            }
            foreach(int i in new[]{1,2,3})
                Offer(i,"bomb_125_quad","bomb_250_triple","bomb_500_double","AAM1_double","AAM1_triple","AAM2_double","AAM3_double");
            Offer(4,"AAM2_single","AAM3_double","bomb_125_single","bomb_250_single");
            a.weaponManager.hardpointSets=sets;
            var fixedGun=gun.weaponOptions.First(w=>w);
            StandardLoadout Row(string name,float fuel,params WeaponMount[] selection)
            {
                if(selection.Length!=sets.Length || selection.Where((w,i)=>w && !sets[i].weaponOptions.Contains(w)).Any())
                    throw new InvalidOperationException("Invalid fit "+name);
                return new StandardLoadout{Name=name,FuelRatio=fuel,loadout=Game035.Row(selection.ToList())};
            }
            var ap=a.definition.aircraftParameters;
            ap.StandardLoadouts=new[]{
                Row("Fighter",.55f,fixedGun,null,native["AAM1_double"],medium,light,light),
                Row("Clean",.55f,fixedGun,null,null,null,null,null),
                Row("Long Range",1f,fixedGun,tank,null,null,light,null),
                Row("Heavy Strike",.76f,fixedGun,heavy,heavy,heavy,light,native["bomb_250_single"]),
                Row("Internal",.68f,fixedGun,null,null,null,null,light),
                Row("Combat Patrol",.94f,fixedGun,tank,null,medium,light,medium),
                Row("Coastal Strike",.72f,fixedGun,tank,heavy,native["bomb_250_triple"],light,medium),
                Row("Mass Strike",.70f,fixedGun,native["bomb_125_quad"],native["bomb_125_quad"],native["bomb_125_quad"],light,native["bomb_125_single"]),
                Row("Fleet Cover",.68f,fixedGun,native["AAM1_double"],native["AAM1_double"],native["AAM1_double"],light,medium)};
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
            if(sets.Length!=6)return;
            ModelFit.SeatModels(sets,accessories.FirstOrDefault());
            bool range=sets[1].mount.WeaponMount==Plugin.RangeTank;
            foreach(var r in accessories)
            {
                if(!r)continue;
                if(r.name.Contains("_Tank_")){ r.gameObject.SetActive(range);continue; }
                int group=r.name.Contains("_RackRoot_")?1:r.name.Contains("_Rack0_")?2:r.name.Contains("_Rack1_")?3:4;
                r.gameObject.SetActive(sets[group].mount.WeaponMount!=null);
            }
            GetComponent<HullContacts>()?.RefreshEquipment();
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

