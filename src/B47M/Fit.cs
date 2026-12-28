using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace B47M
{
    // The wing-root pair and the single central bay.
    internal static partial class Fit
    {
        static WeaponMount LookupAllowed(Dictionary<string,WeaponMount> byKey,string key)
        {
            WeaponMount m;
            return key!=null && byKey.TryGetValue(key,out m) && m && m.prefab && m.IsAllowed(false)?m:null;
        }

        static void AddOpt(HardpointSet[] sets,int slot,WeaponMount m)
        {
            if(m && !sets[slot].weaponOptions.Contains(m)) sets[slot].weaponOptions.Add(m);
        }

        static Dictionary<string,WeaponMount> IndexMounts(Encyclopedia book)
        {
            var byKey=new Dictionary<string,WeaponMount>(StringComparer.Ordinal);
            foreach(var m in book.weaponMounts)
                if(m && !string.IsNullOrEmpty(m.jsonKey) && !byKey.ContainsKey(m.jsonKey))
                    byKey[m.jsonKey]=m;
            return byKey;
        }

        internal static void Configure(Encyclopedia book,Aircraft a,Dictionary<string,UnitPart> parts)
        {
            var blank=AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            var byKey=IndexMounts(book);
            var fallback=LookupAllowed(byKey,"bomb_500_single") ?? book.weaponMounts.First(w=>w && w.jsonKey=="bomb_500_single");
            var inside=LookupAllowed(byKey,"bomb_500_internal") ?? book.weaponMounts.First(w=>w && w.jsonKey=="bomb_500_internal");

            int id=0;
            Func<string,string,float,float,float,HardpointSet> Pair=(label,parent,x,station,y)=>
            {
                var set=new HardpointSet{name=label,precludingHardpointSets=new List<byte>(),
                    weaponOptions=new List<WeaponMount>{null}};
                foreach(int d in new[]{-1,1})
                {
                    string side=d<0?"L":"R";
                    var owner=parts[parent+side];
                    int hpId=id++;
                    var t=new GameObject("B47M_Station_"+label.Replace(" ","_")+"_"+side).transform;
                    t.SetParent(owner.transform,false);
                    t.rotation=a.transform.rotation;
                    t.position=a.transform.TransformPoint(new Vector3(d*x,y,16f-station));
                    t.gameObject.AddComponent<BayContact>();
                    var point=new Hardpoint{part=owner,transform=t,HardpointIndex=hpId,bayDoors=new BayDoor[0],
                        doorOpenDuration=0,BuiltInWeapons=new Weapon[0],BuiltInTurrets=new Turret[0]};
                    blank.SetValue(point,Array.CreateInstance(blank.FieldType.GetElementType(),0));
                    set.hardpoints.Add(point);
                }
                return set;
            };

            Func<string,string,float,float,HardpointSet> CenterBay=(label,parent,station,y)=>
            {
                var owner=parts[parent];
                var set=new HardpointSet{name=label,precludingHardpointSets=new List<byte>(),
                    weaponOptions=new List<WeaponMount>{null}};
                var t=new GameObject("B47M_Station_Bay").transform;
                t.SetParent(owner.transform,false);
                t.rotation=a.transform.rotation;
                t.position=a.transform.TransformPoint(new Vector3(0f,y,16f-station));
                t.gameObject.AddComponent<BayContact>();
                var point=new Hardpoint{part=owner,transform=t,HardpointIndex=id,bayDoors=StoreBay.Doors(owner),
                    doorOpenDuration=2.6f,BuiltInWeapons=new Weapon[0],BuiltInTurrets=new Turret[0]};
                blank.SetValue(point,Array.CreateInstance(blank.FieldType.GetElementType(),0));
                set.hardpoints.Add(point);
                return set;
            };

            var sets=new[]{
                Pair("Inboard","wingRoot_",3.48f,12.48f,.158f),
                CenterBay("Internal bay","B47M",14.45f,.45f)
            };
            a.weaponManager.hardpointSets=sets;

            // The catalog still uses the expanded layout's original bit positions.
            foreach(var spec in PayloadData.All)
            {
                if(spec.IsArmory)continue;
                var m=LookupAllowed(byKey,spec.Key);
                if(!m)continue;
                for(int s=0;s<sets.Length;s++)
                    if((spec.StationMask & (1<<Retained[s]))!=0) AddOpt(sets,s,m);
            }
            // Also keep utility pods and classic baseline single mounts available.
            foreach(string util in new[]{"JammingPod1","RocketPod1_triple","Rocket2_4Podx3","bomb_500_single"})
            {
                var u=LookupAllowed(byKey,util);
                if(!u)continue;
                for(int s=0;s<sets.Length-1;s++) AddOpt(sets,s,u);
            }
            AddOpt(sets,BaySet,inside);

            var presets=new List<StandardLoadout>();
            Action<string,float,string[]> Preset=(title,fuel,keys)=>
            {
                if(keys.Length!=sets.Length || presets.Any(r=>r.Name==title))return;
                var w=new WeaponMount[sets.Length];
                for(int i=0;i<sets.Length;i++)
                {
                    if(keys[i]==null)continue;
                    var m=LookupAllowed(byKey,keys[i]);
                    if(!m)return;
                    AddOpt(sets,i,m);
                    w[i]=m;
                }
                presets.Add(Row(title,fuel,w));
            };

            // Baseline Standard / Ferry / Internal rows (always resolved, even in minimal offline tests).
            var stdGpo6=LookupAllowed(byKey,"B47M_EXT_GPO500_x6") ?? fallback;
            var stdGpoBay=LookupAllowed(byKey,"B47M_BAY_GPO500_x17");
            var intPab250=LookupAllowed(byKey,"B47M_BAY_PAB250_x55") ?? inside;
            for(int s=0;s<sets.Length-1;s++) AddOpt(sets,s,fallback);
            presets.Add(Row("Standard",.62f,stdGpo6,stdGpoBay));
            presets.Add(Row("Ferry",1f,null,null));
            presets.Add(Row("Internal",.78f,null,intPab250));

            // Maximum-capacity stock topological showcase presets.
            Preset("Carpet Bomb",.36f,new[]{"B47M_EXT_PAB125_x32","B47M_BAY_PAB125_x144"});
            Preset("Heavy Carpet",.35f,new[]{"B47M_EXT_PAB250_x26","B47M_BAY_PAB250_x55"});
            Preset("Precision Glide",.48f,new[]{"B47M_EXT_PAB80LR_x30","B47M_BAY_PAB80LR_x79"});
            Preset("Cluster Storm",.55f,new[]{"B47M_EXT_CBO400_x12","B47M_BAY_CBO400_x19"});
            Preset("Bunker Buster",.38f,new[]{"B47M_EXT_GPO2P_x6","B47M_BAY_GPO2P_x10"});
            Preset("Grand Slam",.42f,new[]{"B47M_EXT_DEMO_BOMB_x1","B47M_BAY_GPO2P_x10"});
            Preset("Cruise Strike",.68f,new[]{"B47M_EXT_ALMC450_x2","B47M_BAY_ALMC450_x6"});
            Preset("Ballistic Strike",.60f,new[]{"B47M_EXT_PILEDRIVER_x1","B47M_BAY_ALMC450_x6"});
            Preset("Anti-Ship Max",.52f,new[]{"B47M_EXT_AGM99_x8","B47M_BAY_AGM99_x19"});
            Preset("SEAD Swarm",.64f,new[]{"B47M_EXT_ARAD116_x6","B47M_BAY_ARAD116_x8"});
            Preset("Missile Truck",.58f,new[]{"B47M_EXT_AAM36_x13","B47M_BAY_AAM36_x28"});
            Preset("Strategic Nuclear",.55f,new[]{"B47M_EXT_GPON_250_x8","B47M_BAY_GPON_250_x18"});

            var ap=a.definition.aircraftParameters;
            ap.StandardLoadouts=presets.ToArray();
            Game035.Default(ap, presets.Select(r=>Game035.Row(r.loadout.Weapons().ToList())).ToList());
            a.loadout=Game035.Row(ap.DefaultPlayerLoadout.Weapons().ToList());
        }

        const int BaySet=1;
        // Keep the catalog's original bit assignments for the two surviving sets.
        static readonly int[] Retained={0,6};

        // Legacy layouts used three wing pairs without a bay, three with a
        // final bay, or six with a final bay. Never put a wing store in the bay.
        static bool Legacy(int count) => count==3 || count==4 || count==7;
        static bool CurrentLayout(HardpointSet[] sets) => sets!=null && sets.Length==2 &&
            sets[0].name=="Inboard" && sets[BaySet].name=="Internal bay";

        internal static void Extend(Loadout row,HardpointSet[] sets)
        {
            if(row==null || !CurrentLayout(sets) || !Legacy(row.mounts.Count))return;
            var mounts=row.mounts;
            mounts[BaySet]=mounts.Count==3 ? Loadout.Mount.Empty : mounts[mounts.Count-1];
            mounts.RemoveRange(2,mounts.Count-2);
            row.DebugCopyRuntimeToInspector();
        }

        static StandardLoadout Row(string title,float fuel,params WeaponMount[] selection)
        {
            return new StandardLoadout{Name=title,FuelRatio=fuel,loadout=Game035.Row(selection.ToList())};
        }

        internal static void Armory(Encyclopedia book,AircraftDefinition def)
        {
            var ap=def.aircraftParameters;
            var stations=def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            var presets=ap.StandardLoadouts.ToList();
            var byKey=IndexMounts(book);

            // 1. Add all mathematically optimized Armory West high-density racks to their verified stations.
            foreach(var spec in PayloadData.All)
            {
                if(!spec.IsArmory)continue;
                var m=LookupAllowed(byKey,spec.Key);
                if(!m)continue;
                for(int s=0;s<stations.Length;s++)
                    if((spec.StationMask & (1<<Retained[s]))!=0) AddOpt(stations,s,m);
            }

            // 2. Also keep classic Armory West single/pair mounts selectable on compatible stations.
            foreach(string extKey in new[]{"ARMORY_WEST_SPECTRE","ARMORY_WEST_PHANTOM","ARMORY_WEST_SEAWRAITH",
                "ARMORY_WEST_SHRIKE","ARMORY_WEST_SEAWRAITH_x2","ARMORY_WEST_ARROWHEAD",
                "ARMORY_WEST_STORMBREAKER_x4","ARMORY_WEST_GLIDEDART","ARMORY_WEST_GLIDEDART_x2","ARMORY_WEST_PHANTOM_x2"})
            {
                var m=LookupAllowed(byKey,extKey);
                if(!m)continue;
                int limit=extKey=="ARMORY_WEST_ARROWHEAD"?3:5;
                for(int s=0;s<stations.Length-1 && Retained[s]<limit;s++) AddOpt(stations,s,m);
            }
            foreach(string bayKey in new[]{"ARMORY_WEST_STORMBREAKER_x4","ARMORY_WEST_VALKYRIE_bay1_internal"})
            {
                var m=LookupAllowed(byKey,bayKey);
                if(m) AddOpt(stations,BaySet,m);
            }

            Action<string,float,string[]> AddPreset=(title,fuel,keys)=>
            {
                if(keys.Length!=stations.Length || presets.Any(r=>r.Name==title))return;
                var choice=new WeaponMount[stations.Length];
                for(int i=0;i<stations.Length;i++)
                {
                    if(keys[i]==null)continue;
                    var m=LookupAllowed(byKey,keys[i]);
                    if(!m)return;
                    AddOpt(stations,i,m);
                    choice[i]=m;
                }
                presets.Add(Row(title,fuel,choice));
            };

            // Preset choices follow the same projection as saved selections.
            AddPreset("Stormbreaker Max",.46f,new[]{"B47M_EXT_WEST_STORMBREAKER_x26","B47M_BAY_WEST_STORMBREAKER_x107"});
            AddPreset("Glide-Dart Max",.58f,new[]{"B47M_EXT_WEST_GLIDEDART_x7","B47M_BAY_WEST_GLIDEDART_x60"});
            AddPreset("Spectre Max",.52f,new[]{"B47M_EXT_WEST_SPECTRE_x4","B47M_BAY_WEST_SPECTRE_x11"});
            AddPreset("Sea-Wraith Max",.64f,new[]{"B47M_EXT_WEST_SEAWRAITH_x4","B47M_BAY_WEST_SEAWRAITH_x10"});
            AddPreset("Scramjet Max",.50f,new[]{"B47M_EXT_WEST_SCRAMJET_x6","B47M_BAY_WEST_SCRAMJET_x13"});
            AddPreset("Hammerhead Max",.28f,new[]{"B47M_EXT_WEST_HAMMERHEAD_x6","B47M_BAY_WEST_HAMMERHEAD_x15"});
            AddPreset("Hailstorm Max",.48f,new[]{"B47M_EXT_WEST_HAILSTORM_x10","B47M_BAY_WEST_HAILSTORM_x24"});
            AddPreset("Phantom Swarm",.54f,new[]{"B47M_EXT_WEST_PHANTOM_x7","B47M_BAY_WEST_PHANTOM_x19"});
            AddPreset("Shrike SEAD Max",.68f,new[]{"B47M_EXT_WEST_SHRIKE_x4","B47M_BAY_WEST_SHRIKE_x9"});
            AddPreset("Arrowhead Max",.58f,new[]{"B47M_EXT_WEST_ARROWHEAD_x1","B47M_BAY_WEST_SCRAMJET_x13"});
            AddPreset("Gunslinger Truck",.55f,new[]{"B47M_EXT_WEST_GUNSLINGER_x13","B47M_BAY_WEST_GUNSLINGER_x41"});
            AddPreset("Sentinel Strategic",.40f,new[]{"B47M_EXT_WEST_SENTINEL_x4","B47M_BAY_WEST_VALKYRIE_x23"});
            AddPreset("Valkyrie Max",.48f,new[]{"B47M_EXT_WEST_VALKYRIE_x10","B47M_BAY_WEST_VALKYRIE_x23"});
            AddPreset("Internal Precision (107x Stormbreaker)",.78f,new[]{null,"B47M_BAY_WEST_STORMBREAKER_x107"});
            AddPreset("Internal Special (23x Valkyrie)",.78f,new[]{null,"B47M_BAY_WEST_VALKYRIE_x23"});
            AddPreset("Internal Spectre (11x Cruise)",.80f,new[]{null,"B47M_BAY_WEST_SPECTRE_x11"});

            // Fallback compatibility rows if custom Armory mounts were not built.
            AddPreset("Long Range",.78f,new[]{"ARMORY_WEST_SPECTRE",null});
            AddPreset("Internal Precision",.70f,new[]{null,"ARMORY_WEST_STORMBREAKER_x4"});
            AddPreset("Internal Special",.75f,new[]{null,"ARMORY_WEST_VALKYRIE_bay1_internal"});

            ap.StandardLoadouts=presets.ToArray();
            Debug.Log("B47M available presets: "+string.Join(", ",presets.Select(r=>r.Name)));
        }
    }
}
