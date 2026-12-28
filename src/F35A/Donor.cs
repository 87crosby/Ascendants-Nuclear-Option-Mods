using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Object=UnityEngine.Object;

namespace F35A
{
    /// <summary>
    /// Turns the inactive clone of SmallFighter1 (FS-20, a lift-fan jet) into a plain conventional jet that carries the
    /// part names of Design/CONTRACT.md section 2. Prepare runs once, right after Instantiate and before new Airframe(a).
    /// QA/donor_graph.py reads the tables Parts, Nodes, Kept, Removed, Dropped and Cleared from this file and proves them
    /// on the ripped prefab: keep them as plain literals. Every step throws when the donor is not what was measured.
    /// </summary>
    internal static class Donor
    {
        internal const string Key="SmallFighter1",HudKey="Fighter1",RootName="F35A";
        internal const int PartCount=34;

        // The 34 AeroParts: donor name, new name. Two chains (fuselage_R -> fuselage_F, liftFan -> fuselage_R), so two passes.
        static readonly string[,] Parts={
            {"SmallFighter1","F35A"},
            {"fuselage_R","fuselage_F"},
            {"cockpit","cockpit"},
            {"nose","nose"},
            {"intake","belly_F"},
            {"liftFan","fuselage_R"},
            {"engine","engine"},
            {"nozzle","nozzle"},
            {"wingRoot_L","intake_L"},{"wingRoot_R","intake_R"},
            {"weaponBay_L","bay_L"},{"weaponBay_R","bay_R"},
            {"gearBay_L","gearbay_L"},{"gearBay_R","gearbay_R"},
            {"wing1a_L","wing1_L"},{"wing1a_R","wing1_R"},
            {"wing1b_L","wing2_L"},{"wing1b_R","wing2_R"},
            {"wing2a_L","wing1_FL"},{"wing2a_R","wing1_FR"},
            {"wing2b_L","wing2_FL"},{"wing2b_R","wing2_FR"},
            {"aileron_L","aileron_L"},{"aileron_R","aileron_R"},
            {"wingtip_L","wingtip_L"},{"wingtip_R","wingtip_R"},
            {"tail_L","boom_L"},{"tail_R","boom_R"},
            {"vstab_L","fin_L"},{"vstab_R","fin_R"},
            {"rudder_L","rudder_L"},{"rudder_R","rudder_R"},
            {"elevator_L","elevator_L"},{"elevator_R","elevator_R"},
        };
        // Other transforms the runtime code asks for by the spelling of the older donors.
        static readonly string[,] Nodes={
            {"slimeLights_FL","slimelight_FL"},{"slimeLights_FR","slimelight_FR"},
            {"slimeLights_RL","slimelight_RL"},{"slimeLights_RR","slimelight_RR"},
            {"navLight_L","navlight_L"},{"navLight_R","navlight_R"},
            {"flareEjector_r","flareEjector_R"},
            {"gear_F","gear_F_sprung"},
        };
        // Saved from the swivel duct before it goes: node, new parent (donor names).
        static readonly string[,] Kept={
            {"thrustTransform","nozzle"},
            {"afterburner_nozzle","nozzle"},
        };
        // Whole subtrees of the lift system and the airbrake.
        static readonly string[] Removed={
            "airbrakeHinge",
            "nozzle_retractPanel","swivelDuct1","vaneSwivel_lower","vaneSwivel_upper",
            "fanDoor_LL_mount","fanDoor_LR_mount","liftFan_blades","liftFan_door_upper_hinge","liftFan_thrustTransform",
            "rollPost_L","rollPost_R",
            "backblastEffect",
        };
        // Components taken off objects that stay. BayDoor: two gun doors and four bay doors; StoreBay and GunPort build ours.
        static readonly string[] Dropped={"SwivelDuctSystem","Airbrake","BayDoor"};
        // Component, field, "empty" = a list of length zero, "prune" = only the entries whose object is gone are taken out.
        static readonly string[,] Cleared={
            {"WeaponManager","hardpointSets","empty"},
            {"Turbojet","vectoringTransforms","empty"},
            {"Aircraft","dopplerSounds","prune"},
            {"AeroPart","damageMaterial.renderers","prune"},
            {"SetGlobalParticles","systems","prune"},           // Start reads system.main of every entry, SetGlobalParticles.cs:11-16
        };

        /// <summary>The clone of the stock prefab, still under the inactive holder. The root gets the name F35A here.</summary>
        internal static void Prepare(GameObject prefab)
        {
            if(!prefab)throw new ArgumentNullException(nameof(prefab));
            if(prefab.activeInHierarchy)throw new InvalidOperationException("F35A donor: the clone must be inactive, or the lift system wakes up");
            prefab.name=Key;
            var parts=prefab.GetComponentsInChildren<UnitPart>(true);
            if(parts.Length!=PartCount || Parts.GetLength(0)!=PartCount)
                throw new InvalidDataException($"F35A donor: {parts.Length} parts on {Key}, {Parts.GetLength(0)} in the table, {PartCount} expected");

            Strip(prefab.transform);
            Switches(prefab);
            foreach(var row in Rows(Cleared))Clear(prefab,row[0],row[1],row[2]);
            Rename(prefab.transform,parts);
            Verify(prefab);
            Log.Info($"donor {Key}: {parts.Length} parts renamed, lift system, airbrake, native doors and weapon sets removed");
        }

        /// <summary>
        /// For the copy that Plugin.Register makes with Instantiate(stock.aircraftParameters). Never call it on a stock asset.
        /// The FS-20 HUD holds a nozzle gauge that throws every frame without the swivel duct; the FS-12 HUD looks nothing up by name.
        /// Speeds and distances for the pilot AI belong to Flight.SetHandling, the loadouts to Fit.
        /// </summary>
        internal static void Parameters(AircraftParameters own,Encyclopedia catalog)
        {
            if(!own || !catalog)throw new ArgumentNullException(own?nameof(catalog):nameof(own));
            if(catalog.aircraft.Any(d=>d && d.jsonKey!=RootName && d.aircraftParameters==own))
                throw new InvalidOperationException("F35A donor: these parameters belong to a stock aircraft");
            var hud=catalog.aircraft.Single(d=>d && d.jsonKey==HudKey).aircraftParameters.HUDExtras;
            if(!hud)throw new InvalidDataException("F35A donor: "+HudKey+" has no HUDExtras");
            own.HUDExtras=hud;
            own.verticalLanding=false;
            // Five stock sets, all emptied above: a loadout with a wrong number of entries breaks the menu.
            Game035.Default(own, new List<NuclearOption.SavedMission.Loadout>());
            own.StandardLoadouts=Array.Empty<StandardLoadout>();
        }

        static void Strip(Transform root)
        {
            var duct=Only(root,"thrustTransform");
            for(int i=0;i<Kept.GetLength(0);i++)Only(root,Kept[i,0]).SetParent(Only(root,Kept[i,1]),true);
            // An aim constraint held it straight: at rest .72 m behind the nozzle origin, on its axis, looking forward.
            duct.localRotation=Quaternion.identity;
            foreach(var name in Removed)
            {
                var node=Only(root,name);
                if(node.GetComponentsInChildren<UnitPart>(true).Length>0)
                    throw new InvalidDataException("F35A donor: "+name+" carries a structural part");
                Object.DestroyImmediate(node.gameObject);
            }
            foreach(var type in Dropped)
                foreach(var c in root.GetComponentsInChildren<MonoBehaviour>(true).Where(c=>c && c.GetType().Name==type).ToArray())
                    Object.DestroyImmediate(c);
        }

        static void Switches(GameObject prefab)
        {
            Disable(One<ControlsFilter>(prefab),"autoHover");
            Disable(One<AutopilotPlane>(prefab),"hoverController");
            var camera=One<TargetCam>(prefab);
            Fields.Set(camera,"vtolLandingCam",false);
            Fields.Set(camera,"landingCamFoV",90f);
            Fields.Set(One<Turbojet>(prefab),"thrustVectoring",Vector3.zero);
            // Ground dust reaches 100 m times thrust over this number. The FS-20 has 50 kN for its hover; the FS-12 and KR-67 have 150 kN.
            foreach(var source in Fields.Get<Array>(One<Downwash>(prefab),"downwashSources"))Fields.Set(source,"maxThrust",150000f);
            // The LOD group is switched off by Airframe.Build; it must not list destroyed renderers until then.
            foreach(var group in prefab.GetComponentsInChildren<LODGroup>(true))
            {
                var lods=group.GetLODs();
                for(int i=0;i<lods.Length;i++)lods[i].renderers=lods[i].renderers.Where(r=>r).ToArray();
                group.SetLODs(lods);
            }
        }
        static void Disable(object owner,string block)
        {
            var value=Fields.Get<object>(owner,block);
            Fields.Set(value,"Enabled",false);
            Fields.Set(owner,block,value);      // also right if the game turns the class into a struct
        }

        static void Clear(GameObject prefab,string type,string path,string how)
        {
            int seen=0,pruned=0;
            foreach(var c in prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(c.GetType().Name!=type)continue;
                seen++;
                object owner=c;
                var steps=path.Split('.');
                for(int i=0;i<steps.Length-1;i++)
                    owner=Fields.Get<object>(owner,steps[i])??throw new InvalidDataException("F35A donor: "+type+"."+path+" is null");
                string field=steps[steps.Length-1];
                var list=Fields.Get<object>(owner,field) as IList??throw new InvalidDataException("F35A donor: "+type+"."+path+" is not a list");
                var stay=how=="empty"?new List<object>():how=="prune"?list.Cast<object>().Where(o=>!Dead(o)).ToList()
                    :throw new InvalidDataException("F35A donor: unknown action "+how);
                pruned+=list.Count-stay.Count;
                if(list is Array)
                {
                    var next=Array.CreateInstance(list.GetType().GetElementType(),stay.Count);
                    for(int i=0;i<stay.Count;i++)next.SetValue(stay[i],i);
                    Fields.Set(owner,field,next);
                }
                else
                {
                    list.Clear();
                    foreach(var o in stay)list.Add(o);
                }
            }
            if(seen==0)throw new InvalidDataException("F35A donor: no "+type+" on the clone");
            // Every row of the table answers a reference that Strip has killed. Nothing found = the test for dead objects is blind.
            if(pruned==0)throw new InvalidDataException("F35A donor: nothing to take out of "+type+"."+path);
        }

        static void Rename(Transform root,UnitPart[] parts)
        {
            var byName=new Dictionary<string,Transform>();
            foreach(var p in parts)
                if(byName.ContainsKey(p.name))throw new InvalidDataException("F35A donor: two parts named "+p.name);
                else byName.Add(p.name,p.transform);
            var moves=new List<(Transform t,string name)>();
            foreach(var row in Rows(Parts))
            {
                if(!byName.TryGetValue(row[0],out var t))throw new InvalidDataException("F35A donor: no part "+row[0]);
                byName.Remove(row[0]);
                moves.Add((t,row[1]));
            }
            foreach(var row in Rows(Nodes))moves.Add((Only(root,row[0]),row[1]));
            foreach(var (t,name) in moves)t.name="~"+name;
            foreach(var (t,name) in moves)t.name=name;
            // Runtime code finds nodes by name, so none of the new names may exist twice anywhere on the prefab.
            var count=root.GetComponentsInChildren<Transform>(true).GroupBy(t=>t.name).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var (_,name) in moves)
                if(count[name]!=1)throw new InvalidDataException("F35A donor: "+count[name]+" transforms named "+name);
        }

        /// <summary>No component of the clone may still point at something that was destroyed.</summary>
        static void Verify(GameObject prefab)
        {
            var dead=new List<string>();
            foreach(var c in prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(!c)throw new InvalidDataException("F35A donor: a component without its script");
                Walk(c,c.GetType(),c.name+"."+c.GetType().Name,dead,0);
            }
            if(dead.Count>0)throw new InvalidDataException("F35A donor: references to removed objects: "+string.Join(", ",dead));
        }
        static void Walk(object owner,Type type,string path,List<string> dead,int depth)
        {
            if(depth>6)return;                  // Unity itself stops serializing nested data at depth 10; the donor needs 3
            for(var t=type;t!=null && t!=typeof(MonoBehaviour) && t!=typeof(object) && t!=typeof(ValueType);t=t.BaseType)
                foreach(var f in t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))
                {
                    if(f.IsNotSerialized || f.IsInitOnly || !f.IsPublic && f.GetCustomAttribute<SerializeField>()==null)continue;
                    Look(f.GetValue(owner),path+"."+f.Name,dead,depth);
                }
        }
        static void Look(object value,string path,List<string> dead,int depth)
        {
            if(value==null || value is string)return;
            if(value is Object){if(Dead(value))dead.Add(path);return;}
            var type=value.GetType();
            if(value is IList list)
            {
                var item=type.IsArray?type.GetElementType():type.IsGenericType?type.GetGenericArguments()[0]:typeof(object);
                if(item.IsPrimitive || item.IsEnum || item==typeof(string))return;
                for(int i=0;i<list.Count;i++)Look(list[i],path+"["+i+"]",dead,depth+1);
            }
            // Data classes of the game. Unity's own value types hold no reference to a scene object.
            else if(type.Assembly==typeof(Aircraft).Assembly && type.IsDefined(typeof(SerializableAttribute),false))
                Walk(value,type,path,dead,depth+1);
        }
        // Destroyed, not merely unassigned: an empty slot is a plain null in the player and fails the type test.
        // GetInstanceID cannot tell them apart, it returns 0 for a destroyed object.
        static bool Dead(object o)=>o is Object u && !u;

        static T One<T>(GameObject prefab) where T:Component
        {
            var all=prefab.GetComponentsInChildren<T>(true);
            return all.Length==1?all[0]:throw new InvalidDataException("F35A donor: "+all.Length+" "+typeof(T).Name+" on the clone, 1 expected");
        }
        static Transform Only(Transform root,string name)
        {
            Transform found=null;
            foreach(var t in root.GetComponentsInChildren<Transform>(true))
                if(t.name==name)
                    found=found?throw new InvalidDataException("F35A donor: two transforms named "+name):t;
            return found?found:throw new InvalidDataException("F35A donor: no transform "+name);
        }
        static IEnumerable<string[]> Rows(string[,] table)
        {
            for(int i=0;i<table.GetLength(0);i++)
                yield return Enumerable.Range(0,table.GetLength(1)).Select(k=>table[i,k]).ToArray();
        }
    }
}
