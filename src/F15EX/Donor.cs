using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace F15EX
{
    /// <summary>
    /// Turns the inactive clone of Multirole1 (KR-67: two engines, one seat, three bays) into the part tree of the F-15EX: 34 donor
    /// parts and the two booms of ExtraParts, each on the carrier of ruling table T1, two crew on the one cockpit part, eight tanks,
    /// no bays, no pylons, no thrust vectoring, empty weapon sets. Prepare runs once, right after Instantiate and before
    /// new Airframe(a). QA/donor_graph.py reads the tables Parts, Tanks, Kept, Removed, Dropped, Links and Cleared from this file and
    /// proves them on the ripped prefab: keep them as plain literals. Every step throws when the donor is not what was measured.
    /// </summary>
    internal static class Donor
    {
        internal const string Key="Multirole1",RootName="F15EX",RearName="F15EX_WSO";
        internal const int PartCount=ExtraParts.Count;

        // The 36 AeroParts: donor name (or clone of ExtraParts), new name, carrier (new name, "" = the hub itself).
        static readonly string[,] Parts={
            {"Multirole1","F15EX",""},
            {"fuselage_F","fuselage_F","F15EX"},
            {"cockpit","cockpit","fuselage_F"},
            {"nose","nose","cockpit"},
            {"fuselage_R","fuselage_R","F15EX"},
            {"tail","beaver","fuselage_R"},
            {"wing1_FL","duct_L","F15EX"},{"wing1_FR","duct_R","F15EX"},
            {"intake_L","intake_L","duct_L"},{"intake_R","intake_R","duct_R"},
            {"gearbay_L","gearbay_L","F15EX"},{"gearbay_R","gearbay_R","F15EX"},
            {"wingRoot_L","cft_L","F15EX"},{"wingRoot_R","cft_R","F15EX"},
            {"engine_L","engine_L","fuselage_R"},{"engine_R","engine_R","fuselage_R"},
            {"nozzle_L","nozzle_L","engine_L"},{"nozzle_R","nozzle_R","engine_R"},
            {"boom_L","boom_L","fuselage_R"},{"boom_R","boom_R","fuselage_R"},
            {"tail_L","fin_L","boom_L"},{"tail_R","fin_R","boom_R"},
            {"wing2_FL","rudder_L","fin_L"},{"wing2_FR","rudder_R","fin_R"},
            {"elevator_L","elevator_L","boom_L"},{"elevator_R","elevator_R","boom_R"},
            {"wing1_L","wing1_L","F15EX"},{"wing1_R","wing1_R","F15EX"},
            {"wing2_L","wing2_L","wing1_L"},{"wing2_R","wing2_R","wing1_R"},
            {"wingtip_L","wingtip_L","wing2_L"},{"wingtip_R","wingtip_R","wing2_R"},
            {"flap_L","flap_L","wing1_L"},{"flap_R","flap_R","wing1_R"},
            {"aileron_L","aileron_L","wing2_L"},{"aileron_R","aileron_R","wing2_R"},
        };
        // The parts that hold a FuelTank afterwards, new names (R10). Flight.Region wants a tank exactly where it has fuel.
        static readonly string[] Tanks={"F15EX","fuselage_F","cft_L","cft_R","wing1_L","wing1_R","wing2_L","wing2_R"};
        // Nodes that move to another part before anything is destroyed: node, new part (donor names).
        static readonly string[,] Kept={
            {"gear_F_armTarget","cockpit"},                     // the nose leg looks at it; in full physics fuselage_F is another body
        };
        // Whole subtrees. The eight BayDoors sit in the first eight.
        static readonly string[] Removed={
            "weaponDoor_FL_hinge1","weaponDoor_FR_hinge1","weaponDoor_RL_hinge1","weaponDoor_RR_hinge1",
            "sideBayDoor_L_hinge1","sideBayDoor_LL_hinge1","sideBayDoor_R_hinge1","sideBayDoor_RR_hinge1",
            "weaponBay_F","weaponBay_R","sideWeaponBay_L","sideWeaponBay_R",
            "gun","gunMuzzle",
            "pylon_L1","pylon_L1_plug","pylon_R1","pylon_R1_plug","pylon_L2","pylon_L2_plug","pylon_R2","pylon_R2_plug",
            "gearDoor_FRL_hinge1","gearDoor_FRR_hinge1",        // rear nose-gear doors, on fuselage_F: our well ends inside the cockpit part
            "leadingEdgeHinge_L2","leadingEdgeHinge_R2","leadingEdgeHinge_LL2","leadingEdgeHinge_RR2",      // slats on what is now duct and rudder
            "flareDoorMount_L","flareDoorMount_R",
        };
        // Component, object it is taken off. The four AudioSources played the bay doors, nothing else points at them.
        static readonly string[,] Dropped={
            {"FuelTank","fuselage_R"},{"FuelTank","gearbay_L"},{"FuelTank","gearbay_R"},
            {"HighLiftDevice","wing1_L"},{"HighLiftDevice","wing1_R"},
            {"AudioSource","fuselage_F"},{"AudioSource","fuselage_R"},{"AudioSource","gearbay_L"},{"AudioSource","gearbay_R"},
        };
        // Single references that point somewhere else from now on: component, its object, field, target object. Donor names and donor
        // list places. The target is taken as the type of the field: a component of the object, its transform or itself.
        static readonly string[,] Links={
            {"Turbojet","engine_L","criticalParts[3]","wing1_FL"},      // was the gear bay, through which the KR-67 leads its intake air
            {"Turbojet","engine_R","criticalParts[2]","wing1_FR"},
        };
        // Component, list, "empty" = length zero, "prune" = only the entries that hold a destroyed object are taken out, how many go.
        static readonly string[,] Cleared={
            {"WeaponManager","hardpointSets","empty","7"},
            {"Turbojet","vectoringTransforms","empty","6"},             // Turbojet.cs:371 turns every entry in each step
            {"FlareEjector","flareDoors","empty","2"},                  // FlareEjector.cs Animate writes rotator without a test
            {"LandingGear","gearDoors","prune","2"},
            {"AeroPart","damageMaterial.renderers","prune","24"},       // UnitPart.SetLivery reads .material of every entry
        };

        /// <summary>The clone of the stock prefab, still under the inactive holder. The root gets the name F15EX here.</summary>
        internal static void Prepare(GameObject prefab)
        {
            if(!prefab)throw new ArgumentNullException(nameof(prefab));
            if(prefab.activeInHierarchy)throw new InvalidOperationException("F15EX donor: the clone must be inactive, or its systems wake up half built");
            prefab.name=Key;
            var root=prefab.transform;
            ExtraParts.Add(Need<Aircraft>(root));                       // before wing2_F becomes the rudder
            var parts=Index(prefab);

            Carry(root,parts);
            Strip(root);
            foreach(var row in Rows(Links))Link(root,row[0],row[1],row[2],row[3]);
            foreach(var row in Rows(Cleared))Clear(prefab,row[0],row[1],row[2],int.Parse(row[3]));
            foreach(var jet in prefab.GetComponentsInChildren<Turbojet>(true))Fields.Set(jet,"thrustVectoring",Vector3.zero);
            Join(parts);
            Lods(prefab);
            Rename(root,parts);
            Crew(prefab);
            Verify(prefab);
            Log.Info($"donor {Key}: {ExtraParts.DonorCount} parts and {PartCount-ExtraParts.DonorCount} booms on their carriers, {Tanks.Length} tanks, two crew, bays, pylons and vectoring removed");
        }

        /// <summary>
        /// For the copy that Plugin.Register makes with Instantiate(stock.aircraftParameters). Never call it on a stock asset.
        /// Both head-up extras stay (R41): without the physical one the game searches Resources by the aircraft name (Aircraft.cs:1477).
        /// Speeds and distances for the pilot AI belong to Flight, the loadouts to Fit.
        /// </summary>
        internal static void Parameters(AircraftParameters own,Encyclopedia catalog)
        {
            if(!own || !catalog)throw new ArgumentNullException(own?nameof(catalog):nameof(own));
            if(catalog.aircraft.Any(d=>d && d.jsonKey!=RootName && d.aircraftParameters==own))
                throw new InvalidOperationException("F15EX donor: these parameters belong to a stock aircraft");
            if(!own.HUDExtras || !own.physicalHUDExtras || own.verticalLanding)throw new InvalidDataException("F15EX donor: not the parameters of "+Key);
            // The stock sets are emptied above: a loadout with a wrong number of entries breaks the menu.
            Game035.Default(own,new List<NuclearOption.SavedMission.Loadout>());
            own.StandardLoadouts=Array.Empty<StandardLoadout>();
        }

        static Dictionary<string,AeroPart> Index(GameObject prefab)
        {
            var parts=new Dictionary<string,AeroPart>();
            foreach(var p in prefab.GetComponentsInChildren<UnitPart>(true))
            {
                if(parts.ContainsKey(p.name))throw new InvalidDataException("F15EX donor: two parts named "+p.name);
                parts.Add(p.name,p as AeroPart??throw new InvalidDataException("F15EX donor: "+p.name+" is no AeroPart"));
            }
            if(parts.Count!=PartCount || Parts.GetLength(0)!=PartCount)
                throw new InvalidDataException($"F15EX donor: {parts.Count} parts on {Key}, {Parts.GetLength(0)} in the table, {PartCount} expected");
            foreach(var row in Rows(Parts))
                if(!parts.ContainsKey(row[0]))throw new InvalidDataException("F15EX donor: no part "+row[0]);
            return parts;
        }

        /// <summary>Hangs every part on its new carrier. First all of them on the root, so that no move can close a ring.</summary>
        static void Carry(Transform root,Dictionary<string,AeroPart> parts)
        {
            var donor=Rows(Parts).ToDictionary(r=>r[1],r=>r[0]);
            foreach(var row in Rows(Parts))if(row[2]!="")parts[row[0]].transform.SetParent(root,true);
            foreach(var row in Rows(Parts))
                if(row[2]!="")
                {
                    if(!donor.TryGetValue(row[2],out var carrier))throw new InvalidDataException("F15EX donor: no carrier "+row[2]);
                    parts[row[0]].transform.SetParent(parts[carrier].transform,true);
                }
                else if(parts[row[0]].transform!=root)throw new InvalidDataException("F15EX donor: "+row[0]+" is not the root");
            foreach(var row in Rows(Kept))Only(root,row[0]).SetParent(parts[row[1]].transform,true);
        }

        static void Strip(Transform root)
        {
            foreach(var name in Removed)
            {
                var node=Only(root,name);
                if(node.GetComponentInChildren<UnitPart>(true))throw new InvalidDataException("F15EX donor: "+name+" carries a structural part");
                Object.DestroyImmediate(node.gameObject);
            }
            foreach(var row in Rows(Dropped))
                Object.DestroyImmediate(Only(root,row[1]).GetComponents<Component>().Single(c=>c.GetType().Name==row[0]));
        }

        static void Link(Transform root,string type,string node,string path,string target)
        {
            var owner=Only(root,node).GetComponents<MonoBehaviour>().Single(m=>m.GetType().Name==type);
            var goal=Only(root,target);
            Point(owner,path.Split('.'),0,want=>
                want==typeof(GameObject)?goal.gameObject:
                want==typeof(Transform)?(Object)goal:
                goal.TryGetComponent(want,out var c)?c:throw new InvalidDataException("F15EX donor: no "+want.Name+" on "+target));
        }
        static void Point(object owner,string[] steps,int at,Func<Type,object> goal)
        {
            string step=steps[at];int bracket=step.IndexOf('[');
            var field=AccessTools.Field(owner.GetType(),bracket<0?step:step.Substring(0,bracket))??throw new MissingFieldException(owner.GetType().Name,step);
            var value=field.GetValue(owner);
            bool last=at==steps.Length-1;
            if(bracket<0)
            {
                if(last){field.SetValue(owner,goal(field.FieldType));return;}
                Point(value,steps,at+1,goal);
                field.SetValue(owner,value);
                return;
            }
            var list=value as IList??throw new InvalidDataException("F15EX donor: "+step+" is not a list");
            int index=int.Parse(step.Substring(bracket+1,step.Length-bracket-2));
            if(last){list[index]=goal(Item(list.GetType()));return;}
            var entry=list[index];
            Point(entry,steps,at+1,goal);
            list[index]=entry;                  // also right if the game turns the class into a struct
        }
        static Type Item(Type list)=>list.IsArray?list.GetElementType():list.IsGenericType?list.GetGenericArguments()[0]:typeof(object);

        static void Clear(GameObject prefab,string type,string path,string how,int expected)
        {
            int seen=0,taken=0;
            foreach(var c in prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(c.GetType().Name!=type)continue;
                seen++;
                object owner=c;
                var steps=path.Split('.');
                for(int i=0;i<steps.Length-1;i++)
                    owner=Fields.Get<object>(owner,steps[i])??throw new InvalidDataException("F15EX donor: "+type+"."+path+" is null");
                string field=steps[steps.Length-1];
                var list=Fields.Get<object>(owner,field) as IList??throw new InvalidDataException("F15EX donor: "+type+"."+path+" is not a list");
                var stay=how=="empty"?new List<object>():how=="prune"?list.Cast<object>().Where(o=>!Lost(o)).ToList()
                    :throw new InvalidDataException("F15EX donor: unknown action "+how);
                taken+=list.Count-stay.Count;
                if(list is Array)
                {
                    var next=Array.CreateInstance(Item(list.GetType()),stay.Count);
                    for(int i=0;i<stay.Count;i++)next.SetValue(stay[i],i);
                    Fields.Set(owner,field,next);
                }
                else
                {
                    list.Clear();
                    foreach(var o in stay)list.Add(o);
                }
            }
            if(seen==0)throw new InvalidDataException("F15EX donor: no "+type+" on the clone");
            // The number is measured. Another one = the donor changed, or the test for dead objects is blind.
            if(taken!=expected)throw new InvalidDataException($"F15EX donor: {taken} entries out of {type}.{path}, {expected} expected");
        }
        static bool Lost(object entry)
        {
            var dead=new List<string>();
            Look(entry,"",dead,0);
            return dead.Count>0;
        }

        /// <summary>
        /// One joint per part, to its carrier, no tensor and no anchor. The stock closures between neighbours hold another aircraft
        /// together, and four of them have their anchor on a node of the old wing. Strength belongs to Flight.
        /// </summary>
        static void Join(Dictionary<string,AeroPart> parts)
        {
            var donor=Rows(Parts).ToDictionary(r=>r[1],r=>r[0]);
            foreach(var row in Rows(Parts))
            {
                var part=parts[row[0]];
                if(row[2]=="")
                {
                    if(part.Joints.Length>0)throw new InvalidDataException("F15EX donor: the hub has a joint, none expected");
                    continue;
                }
                if(part.Joints.Length==0)throw new InvalidDataException("F15EX donor: "+row[0]+" has no joint to reuse");
                var link=part.Joints.OrderByDescending(j=>j.breakForce).First();
                link.connectedPart=parts[donor[row[2]]];
                link.tensor=null;link.anchor=null;
                part.Joints=new[]{link};
            }
        }

        /// <summary>The LOD group is switched off by Airframe.Build; it must not list destroyed renderers until then.</summary>
        static void Lods(GameObject prefab)
        {
            foreach(var group in prefab.GetComponentsInChildren<LODGroup>(true))
            {
                var lods=group.GetLODs();
                for(int i=0;i<lods.Length;i++)lods[i].renderers=lods[i].renderers.Where(r=>r).ToArray();
                group.SetLODs(lods);
            }
        }

        static void Rename(Transform root,Dictionary<string,AeroPart> parts)
        {
            foreach(var row in Rows(Parts))parts[row[0]].name="~"+row[1];
            foreach(var row in Rows(Parts))parts[row[0]].name=row[1];
            // Runtime code finds nodes by name, so none of the new names may exist twice anywhere on the prefab.
            var count=root.GetComponentsInChildren<Transform>(true).GroupBy(t=>t.name).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var row in Rows(Parts))
                if(count[row[1]]!=1)throw new InvalidDataException("F15EX donor: "+count[row[1]]+" transforms named "+row[1]);
        }

        /// <summary>
        /// The second man, a copy of the first on the same part (R7, R37). The game fires from the last to the first, so rear goes first.
        /// He sits in the front seat until PilotSeat moves both.
        /// </summary>
        static void Crew(GameObject prefab)
        {
            var a=Need<Aircraft>(prefab.transform);
            var cabin=Need<AeroPart>(Only(prefab.transform,"cockpit"));
            if(a.pilots.Length!=1)throw new InvalidDataException("F15EX donor: "+a.pilots.Length+" pilots, 1 expected");
            var front=a.pilots[0];
            var rear=Object.Instantiate(front,front.transform.parent,false);
            rear.name=RearName;
            Fields.Set(rear,"unitPart",cabin);
            foreach(var p in new[]{front,rear})
                if(p.transform.parent!=cabin.transform || p.aircraft!=a || p.GetUnitPart()!=cabin || !p.pilotCollider || p.pilotCollider.transform!=p.transform)
                    throw new InvalidDataException("F15EX donor: "+p.name+" is not wired to the cockpit part");
            if(!a.cockpitViewPoint.IsChildOf(front.transform))throw new InvalidDataException("F15EX donor: the camera is not on the front pilot");
            a.pilots=new[]{front,rear};
        }

        /// <summary>The tree is the table, every joint closes on the carrier, and no component points at something destroyed.</summary>
        static void Verify(GameObject prefab)
        {
            var root=prefab.transform;
            var parts=prefab.GetComponentsInChildren<UnitPart>(true).ToDictionary(p=>p.name);
            if(parts.Count!=PartCount)throw new InvalidDataException($"F15EX donor: {parts.Count} parts left, {PartCount} expected");
            foreach(var row in Rows(Parts))
            {
                var part=(AeroPart)parts[row[1]];
                float off=Quaternion.Angle(root.rotation,part.transform.rotation);
                if(off>.1f)throw new InvalidDataException($"F15EX donor: {row[1]} rests {off:F2} degrees off");
                if(row[2]=="")continue;
                // UnitPart.Awake looks at the direct parent only: with a plain node in between the part would become a second root.
                if(part.transform.parent!=parts[row[2]].transform)throw new InvalidDataException("F15EX donor: "+row[1]+" does not hang on "+row[2]);
                if(part.Joints.Length!=1 || part.Joints[0].connectedPart!=parts[row[2]])
                    throw new InvalidDataException("F15EX donor: the joint of "+row[1]+" does not close on "+row[2]);
            }
            var cells=prefab.GetComponentsInChildren<FuelTank>(true).Select(t=>t.name).OrderBy(n=>n,StringComparer.Ordinal);
            if(!cells.SequenceEqual(Tanks.OrderBy(n=>n,StringComparer.Ordinal)))throw new InvalidDataException("F15EX donor: tanks on "+string.Join(", ",cells));
            Count<Turbojet>(prefab,2);Count<JetNozzle>(prefab,2);Count<LandingGear>(prefab,3);Count<Canopy>(prefab,1);Count<Pilot>(prefab,2);
            Count<BayDoor>(prefab,0);Count<HighLiftDevice>(prefab,0);
            Count<Airbrake>(prefab,0);                                  // the KR-67 has none; ours is added to the hub with its panel (R23)

            var dead=new List<string>();
            foreach(var c in prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(!c)throw new InvalidDataException("F15EX donor: a component without its script");
                Walk(c,c.GetType(),c.name+"."+c.GetType().Name,dead,0);
            }
            if(dead.Count>0)throw new InvalidDataException("F15EX donor: references to removed objects: "+string.Join(", ",dead));
        }
        static void Count<T>(GameObject prefab,int expected) where T:Component
        {
            int found=prefab.GetComponentsInChildren<T>(true).Length;
            if(found!=expected)throw new InvalidDataException($"F15EX donor: {found} {typeof(T).Name} on the clone, {expected} expected");
        }
        static void Walk(object owner,Type type,string path,List<string> dead,int depth)
        {
            if(depth>6)return;                  // Unity itself stops serializing nested data at depth 10; the donor needs 4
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
                var item=Item(type);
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

        static T Need<T>(Transform node) where T:Component=>
            node.TryGetComponent<T>(out var c)?c:throw new InvalidDataException("F15EX donor: no "+typeof(T).Name+" on "+node.name);
        static Transform Only(Transform root,string name)
        {
            Transform found=null;
            foreach(var t in root.GetComponentsInChildren<Transform>(true))
                if(t.name==name)
                    found=found?throw new InvalidDataException("F15EX donor: two transforms named "+name):t;
            return found?found:throw new InvalidDataException("F15EX donor: no transform "+name);
        }
        static IEnumerable<string[]> Rows(string[,] table)
        {
            for(int i=0;i<table.GetLength(0);i++)
                yield return Enumerable.Range(0,table.GetLength(1)).Select(k=>table[i,k]).ToArray();
        }
    }
}
