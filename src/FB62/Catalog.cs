using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using BepInEx.Logging;
using NuclearOption.SavedMission;

namespace FB62
{
    // Optional menu extension. Resolve content after Blueprinter and Armory finish.
    internal static class Catalog
    {
        static readonly string[] families={"ARMORY_EAST_","ARMORY_J20_","ARMORY_NORTH_","SU34_","SU35_","SU57_","MR35_","STU53_","J35_","MIG31BM_","KA52_","MI28_"};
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
            var extra=new List<WeaponMount>();
            foreach(var w in Encyclopedia.WeaponLookup.Values.Distinct())
            {
                if(!w || !w.prefab || string.IsNullOrEmpty(w.jsonKey) || !families.Any(p=>w.jsonKey.StartsWith(p,StringComparison.Ordinal))
                    || w.jsonKey.EndsWith("_internal") || !w.IsAllowed(false) || w.turret || w.GunAmmo)continue;
                bool measured=Shape(w.prefab,out var box);
                var half=Vector3.Max(box.max,-box.min);
                var accepted=new List<int>();
                void Offer(int n,float x,float below,float z,float above)
                {
                    if(!measured || half.x>x || half.z>z || -box.min.y>below || box.max.y>above)return;
                    if(!sets[n].weaponOptions.Contains(w))sets[n].weaponOptions.Add(w);
                    accepted.Add(n);
                }
                Offer(2,.76f,1.55f,4.2f,.24f);
                Offer(3,.79f,1.35f,3.55f,.23f);
                Offer(4,.53f,1.08f,2.65f,.20f);
                Offer(5,.293f,.53f,3.14f,.23f);
                Offer(6,.293f,.53f,3.14f,.23f);
                if(accepted.Count>0)extra.Add(w);
                if(Environment.GetEnvironmentVariable("FB62_QA_OUT")!=null)
                    log.LogInfo($"Fit {w.jsonKey} {box.min:F3} {box.max:F3} slots {string.Join(",",accepted)}");
            }
            var rows=ap.StandardLoadouts.ToList();
            void Add(string title,int basis,params string[] choices)
            {
                var mounts=rows[basis].loadout.Weapons().ToList();
                bool added=false;
                for(int i=0;i<choices.Length;i++)
                {
                    var w=choices[i].Split('|').Select(key=>extra.Find(m=>m.jsonKey==key && sets[i+2].weaponOptions.Contains(m))).FirstOrDefault(m=>m);
                    if(w){mounts[i+2]=w;added=true;}
                }
                if(!added || rows.Any(r=>r.loadout.Weapons().SequenceEqual(mounts)))return;
                rows.Add(new StandardLoadout{Name="Caracal "+title,FuelRatio=rows[basis].FuelRatio,loadout=Game035.Row(mounts)});
            }
            Add("Heavy",3,"SU34_GK1500_single|SU34_GK500_single|ARMORY_EAST_LOTUS","SU34_GK500_single|ARMORY_EAST_PEARL","J35_Kite_single|SU35_R74_single");
            Add("Patrol",2,"ARMORY_EAST_HERON|SU34_TSCM_single","J35_Torrent_single|ARMORY_EAST_COMET","ARMORY_EAST_SWIFT|J35_Kite_single");
            Add("Fighter",0,"SU35_R77M_dual|MIG31BM_R771_dual","J35_Tempest_single|SU35_R77M_single","SU35_R74_single|MR35_IRMS4_single","J35_Torrent_single","J35_Torrent_single");
            Add("Interdiction",3,"ARMORY_EAST_MANTA|SU34_ASCM_single","ARMORY_EAST_IBIS|SU34_ARMB_single","MR35_IRMS4_single","ARMORY_EAST_PEARL","ARMORY_EAST_PEARL");
            Add("Internal",4,"","","","ARMORY_EAST_PEARL|ARMORY_EAST_COMET|J35_Torrent_single","ARMORY_EAST_PEARL|ARMORY_EAST_COMET|J35_Torrent_single");
            ap.StandardLoadouts=rows.ToArray();
            Game035.Default(ap, rows.Select(r=>Game035.Row(r.loadout.Weapons().ToList())).ToList());
            log.LogInfo($"Caracal catalog {extra.Count} optional items, {rows.Count-5} presets");
        }
    }
}
