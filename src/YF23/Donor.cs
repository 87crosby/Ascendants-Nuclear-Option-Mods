using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Object=UnityEngine.Object;

namespace YF23
{
    /// <summary>
    /// Turns the inactive clone of Multirole1 (KR-67) into the bare aircraft that the other files dress. Its 34 parts already
    /// carry the names of Design/CONTRACT.md section 2; only the root gets a new one. Prepare runs once, right after
    /// Instantiate and before new Airframe(a). QA/donor_graph.py reads the tables Parts, Nodes, Kept, Removed, Dropped,
    /// Untanked and Cleared from this file and proves them on the ripped prefab: keep them as plain literals.
    /// Every step throws when the donor is not what was measured.
    /// </summary>
    internal static class Donor
    {
        internal const string Key="Multirole1",RootName="YF23";
        internal const int PartCount=34;

        // The 34 AeroParts: donor name, new name. Carriers that differ from the donor's hierarchy are set by Flight.cs.
        static readonly string[,] Parts={
            {"Multirole1","YF23"},
            {"fuselage_F","fuselage_F"},{"cockpit","cockpit"},{"nose","nose"},{"fuselage_R","fuselage_R"},{"tail","tail"},
            {"intake_L","intake_L"},{"intake_R","intake_R"},
            {"wingRoot_L","wingRoot_L"},{"wingRoot_R","wingRoot_R"},
            {"gearbay_L","gearbay_L"},{"gearbay_R","gearbay_R"},
            {"engine_L","engine_L"},{"engine_R","engine_R"},
            {"nozzle_L","nozzle_L"},{"nozzle_R","nozzle_R"},
            {"tail_L","tail_L"},{"tail_R","tail_R"},
            {"elevator_L","elevator_L"},{"elevator_R","elevator_R"},
            {"wing1_L","wing1_L"},{"wing1_R","wing1_R"},
            {"wing2_L","wing2_L"},{"wing2_R","wing2_R"},
            {"wing1_FL","wing1_FL"},{"wing1_FR","wing1_FR"},
            {"wing2_FL","wing2_FL"},{"wing2_FR","wing2_FR"},
            {"flap_L","flap_L"},{"flap_R","flap_R"},
            {"aileron_L","aileron_L"},{"aileron_R","aileron_R"},
            {"wingtip_L","wingtip_L"},{"wingtip_R","wingtip_R"},
        };
        // Other transforms with a new name, saved nodes with a new parent, whole subtrees that go: this donor needs none.
        static readonly string[,] Nodes={};
        static readonly string[,] Kept={};
        static readonly string[] Removed={};
        // Components taken off objects that stay. BayDoor: eight native bay doors; StoreBay and GunPort build ours.
        static readonly string[] Dropped={"BayDoor"};
        // Parts whose fuel cell goes: the gear bays of the YF-23 hold the wheels.
        static readonly string[] Untanked={"gearbay_L","gearbay_R"};
        // Component, field, "empty" = a list of length zero, "prune" = only the entries whose object is gone are taken out.
        static readonly string[,] Cleared={
            {"WeaponManager","hardpointSets","empty"},
            {"Turbojet","vectoringTransforms","empty"},         // the paddles of the KR-67; the troughs of the YF-23 are fixed
        };

        /// <summary>The clone of the stock prefab, still under the inactive holder. The root gets the name YF23 here.</summary>
        internal static void Prepare(GameObject prefab)
        {
            if(!prefab)throw new ArgumentNullException(nameof(prefab));
            if(prefab.activeInHierarchy)throw new InvalidOperationException("YF23 donor: the clone must be inactive, or its systems wake up");
            prefab.name=Key;
            var parts=prefab.GetComponentsInChildren<UnitPart>(true);
            if(parts.Length!=PartCount || Parts.GetLength(0)!=PartCount)
                throw new InvalidDataException($"YF23 donor: {parts.Length} parts on {Key}, {Parts.GetLength(0)} in the table, {PartCount} expected");

            Strip(prefab.transform);
            Switches(prefab);
            foreach(var row in Rows(Cleared))Clear(prefab,row[0],row[1],row[2]);
            Rename(prefab.transform,parts);
            Verify(prefab);
            Log.Info($"donor {Key}: {parts.Length} parts, native doors, weapon sets and thrust vectoring removed");
        }

        /// <summary>
        /// For the copy that Plugin.Register makes with Instantiate(stock.aircraftParameters). Never call it on a stock asset.
        /// Speeds and distances for the pilot AI belong to Flight.SetHandling, the loadouts to Fit. The HUD extras stay the donor's.
        /// </summary>
        internal static void Parameters(AircraftParameters own,Encyclopedia catalog)
        {
            if(!own || !catalog)throw new ArgumentNullException(own?nameof(catalog):nameof(own));
            if(catalog.aircraft.Any(d=>d && d.jsonKey!=RootName && d.aircraftParameters==own))
                throw new InvalidOperationException("YF23 donor: these parameters belong to a stock aircraft");
            own.verticalLanding=false;
            // The stock sets are emptied above: a loadout with a wrong number of entries breaks the menu.
            Game035.Default(own, new List<NuclearOption.SavedMission.Loadout>());
            own.StandardLoadouts=Array.Empty<StandardLoadout>();
        }

        static void Strip(Transform root)
        {
            for(int i=0;i<Kept.GetLength(0);i++)Only(root,Kept[i,0]).SetParent(Only(root,Kept[i,1]),true);
            foreach(var name in Removed)
            {
                var node=Only(root,name);
                if(node.GetComponentsInChildren<UnitPart>(true).Length>0)
                    throw new InvalidDataException("YF23 donor: "+name+" carries a structural part");
                Object.DestroyImmediate(node.gameObject);
            }
            foreach(var type in Dropped)
                foreach(var c in root.GetComponentsInChildren<MonoBehaviour>(true).Where(c=>c && c.GetType().Name==type).ToArray())
                    Object.DestroyImmediate(c);
            foreach(var name in Untanked)
                Object.DestroyImmediate(Only(root,name).GetComponent<FuelTank>()??throw new InvalidDataException("YF23 donor: no fuel cell on "+name));
        }

        static void Switches(GameObject prefab)
        {
            var jets=prefab.GetComponentsInChildren<Turbojet>(true);
            if(jets.Length!=2)throw new InvalidDataException("YF23 donor: "+jets.Length+" engines, 2 expected");
            foreach(var jet in jets)Fields.Set(jet,"thrustVectoring",Vector3.zero);
            // The LOD group is switched off by Airframe.Build; it must not list destroyed renderers until then.
            foreach(var group in prefab.GetComponentsInChildren<LODGroup>(true))
            {
                var lods=group.GetLODs();
                for(int i=0;i<lods.Length;i++)lods[i].renderers=lods[i].renderers.Where(r=>r).ToArray();
                group.SetLODs(lods);
            }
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
                    owner=Fields.Get<object>(owner,steps[i])??throw new InvalidDataException("YF23 donor: "+type+"."+path+" is null");
                string field=steps[steps.Length-1];
                var list=Fields.Get<object>(owner,field) as IList??throw new InvalidDataException("YF23 donor: "+type+"."+path+" is not a list");
                var stay=how=="empty"?new List<object>():how=="prune"?list.Cast<object>().Where(o=>!Dead(o)).ToList()
                    :throw new InvalidDataException("YF23 donor: unknown action "+how);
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
            if(seen==0)throw new InvalidDataException("YF23 donor: no "+type+" on the clone");
            // Every row of the table answers a reference that Strip has killed. Nothing found = the test for dead objects is blind.
            if(pruned==0)throw new InvalidDataException("YF23 donor: nothing to take out of "+type+"."+path);
        }

        static void Rename(Transform root,UnitPart[] parts)
        {
            var byName=new Dictionary<string,Transform>();
            foreach(var p in parts)
                if(byName.ContainsKey(p.name))throw new InvalidDataException("YF23 donor: two parts named "+p.name);
                else byName.Add(p.name,p.transform);
            var moves=new List<(Transform t,string name)>();
            foreach(var row in Rows(Parts))
            {
                if(!byName.TryGetValue(row[0],out var t))throw new InvalidDataException("YF23 donor: no part "+row[0]);
                byName.Remove(row[0]);
                moves.Add((t,row[1]));
            }
            foreach(var row in Rows(Nodes))moves.Add((Only(root,row[0]),row[1]));
            foreach(var (t,name) in moves)t.name="~"+name;
            foreach(var (t,name) in moves)t.name=name;
            // Runtime code finds nodes by name, so none of the new names may exist twice anywhere on the prefab.
            var count=root.GetComponentsInChildren<Transform>(true).GroupBy(t=>t.name).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var (_,name) in moves)
                if(count[name]!=1)throw new InvalidDataException("YF23 donor: "+count[name]+" transforms named "+name);
        }

        /// <summary>No component of the clone may still point at something that was destroyed.</summary>
        static void Verify(GameObject prefab)
        {
            var dead=new List<string>();
            foreach(var c in prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(!c)throw new InvalidDataException("YF23 donor: a component without its script");
                Walk(c,c.GetType(),c.name+"."+c.GetType().Name,dead,0);
            }
            if(dead.Count>0)throw new InvalidDataException("YF23 donor: references to removed objects: "+string.Join(", ",dead));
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

        static Transform Only(Transform root,string name)
        {
            Transform found=null;
            foreach(var t in root.GetComponentsInChildren<Transform>(true))
                if(t.name==name)
                    found=found?throw new InvalidDataException("YF23 donor: two transforms named "+name):t;
            return found?found:throw new InvalidDataException("YF23 donor: no transform "+name);
        }
        static IEnumerable<string[]> Rows(string[,] table)
        {
            for(int i=0;i<table.GetLength(0);i++)
                yield return Enumerable.Range(0,table.GetLength(1)).Select(k=>table[i,k]).ToArray();
        }
    }
}
