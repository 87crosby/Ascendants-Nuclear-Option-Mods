using System;
using System.Collections.Generic;
using System.Linq;
using NuclearOption.SavedMission;
using UnityEngine;

namespace FB48
{
    // Consume installed game objects by identity. Never write to a shared mount,
    // change a restriction, redistribute content or add a substitute definition.
    internal static class StoreCatalog
    {
        static readonly string[] Owners = {
            "MR35_", "STU53_", "SU35_", "SU34_", "SU57_", "MIG31BM_", "J35_", "J20_",
            "CI109_", "KA52_", "MI28_", "TU95_", "TU160_", "ARMORY_"
        };
        static readonly string[] Standard = {
            "bomb_", "AAM", "AShM", "AGM", "ARM1_", "IRMS1_", "Rocket", "ATGM", "Gunpod",
            "gunpod_", "gun_", "ECMPod", "JammingPod", "nuclearBomb", "BallisticMissile", "CruiseMissile"
        };
        static bool NativeOption(string k)
        {
            // Use the detachable game representations. Rotary drums, transport
            // pallets and integral airframe systems require different hosts.
            if(!Standard.Any(s=>k.StartsWith(s,StringComparison.Ordinal)))return false;
            if(k.Contains("rotaryx") || k.Contains("Launcher") || k.Contains("_inernal"))return false;
            if(k.Contains("_internal"))return k=="CruiseMissile1_internal" ||
                k=="CruiseMissile20kt_internalx2" || k=="bomb_demolition_internalx1";
            return !k.EndsWith("x8",StringComparison.Ordinal);
        }
        static bool LibraryOption(string k)
        {
            if(!Owners.Any(s=>k.StartsWith(s,StringComparison.Ordinal)))return false;
            if(k.EndsWith("_internal",StringComparison.Ordinal))return false;
            if(k.StartsWith("TU160_",StringComparison.Ordinal))
                return k.EndsWith("_bay1",StringComparison.Ordinal) || k=="TU160_ALCM_DCY_bay6";
            return true;
        }
        internal static void Attach(Encyclopedia book,AircraftDefinition def,bool nativeOnly=false)
        {
            var columns=def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            var rows=book.weaponMounts.Where(m=>m && m.prefab && !string.IsNullOrEmpty(m.jsonKey) &&
                    !m.Cargo && !m.Troops && !m.turret && !m.tailHook && !m.slingloadHook && !m.GunAmmo &&
                    m.IsAllowed(false) && ((!nativeOnly && LibraryOption(m.jsonKey)) || NativeOption(m.jsonKey)))
                .OrderBy(m=>m.mountName,StringComparer.OrdinalIgnoreCase).ThenBy(m=>m.jsonKey,StringComparer.Ordinal)
                .GroupBy(m=>m.jsonKey).ToDictionary(g=>g.Key,g=>g.First());
            void Show(int group,WeaponMount mount)
            {
                var list=columns[group].weaponOptions;
                if(!list.Contains(mount))list.Add(mount);
            }
            foreach(var entry in rows)
            {
                var m=entry.Value;
                Show(1,m);
                if(m.mass<=2700)Show(2,m);
                if(m.mass<=1100)Show(3,m);
                if(m.mass<=260 && m.ammo<=2)Show(4,m);
                // Single game meshes are eligible only inside the measured,
                // clear rectangular space beneath each of the four ceiling rails.
                if(m.ammo==1 && ModelFit.CanShow(m,5))Show(5,m);
            }
            var ap=def.aircraftParameters;
            if(nativeOnly){ModelFit.Consolidate(columns,ap);return;}
            var added=new List<StandardLoadout>();
            void Preset(string label, float fuel, params string[] keys)
            {
                if(ap.StandardLoadouts.Any(x=>x.Name==label))return;
                var choice=new List<WeaponMount>{ap.StandardLoadouts[0].loadout.Weapons()[0]};
                for(int i=0;i<keys.Length;i++)
                {
                    if(!rows.TryGetValue(keys[i],out var option) || !columns[i+1].weaponOptions.Contains(option))return;
                    choice.Add(option);
                }
                added.Add(new StandardLoadout{Name=label,FuelRatio=fuel,loadout=Game035.Row(choice)});
            }
            Preset("Armory Heavy",.72f,"SU34_GK1500_single","SU34_GK500_single","ARMORY_EAST_PEBBLE","ARMORY_EAST_LARK","ARMORY_EAST_COMET");
            Preset("Armory Patrol",.64f,"MIG31BM_R77M_quad","ARMORY_EAST_FINCH","ARMORY_NORTH_MIDGE","ARMORY_EAST_SWIFT","ARMORY_EAST_LARK");
            if(added.Count>0)
            {
                ap.StandardLoadouts=ap.StandardLoadouts.Concat(added).ToArray();
                
            }
            ModelFit.Consolidate(columns,ap);
            Debug.Log("FB48 integrated "+rows.Count+" portable catalog options, "+added.Count+" extra presets");
        }
    }
}
