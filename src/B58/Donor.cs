using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace B58
{
    /// <summary>
    /// Turns the inactive clone of Multirole1 (KR-67: two engines, one seat, three bays) into the part tree of the B-58: 32 of the 34
    /// donor parts (ExtraParts takes the two stabilators off), each on the carrier of CONTRACT.md section 2, three crew, seven tanks,
    /// no bays, no pylons, no thrust vectoring, empty weapon sets. The donor's two engines become the inner pair; the outer pair gets its
    /// Turbojet and JetNozzle in EngineVisuals.cs. Prepare runs once, right after Instantiate and before
    /// new Airframe(a). QA/donor_graph.py reads the tables Parts, Tanks, Kept, Removed, Dropped, Links and Cleared from this file and
    /// proves them on the ripped prefab: keep them as plain literals. Every step throws when the donor is not what was measured.
    /// </summary>
    internal static class Donor
    {
        internal const string Key="Multirole1",RootName="B58",RearName="B58_NAV",ThirdName="B58_DSO";
        internal const int PartCount=ExtraParts.Count;

        // The 32 AeroParts: donor name, new name, carrier (new name, "" = the hub itself).
        static readonly string[,] Parts={
            {"Multirole1","B58",""},
            {"fuselage_F","fuselage_F","B58"},
            {"cockpit","cockpit","fuselage_F"},
            {"nose","nose","cockpit"},
            {"fuselage_R","fuselage_R","B58"},
            {"tail","tailcone","fuselage_R"},
            {"tail_L","fin","fuselage_R"},
            {"tail_R","rudder","fin"},
            {"wing1_L","wing1_L","B58"},{"wing1_R","wing1_R","B58"},
            {"gearbay_L","gearbay_L","wing1_L"},{"gearbay_R","gearbay_R","wing1_R"},
            {"wing2_L","wing2_L","wing1_L"},{"wing2_R","wing2_R","wing1_R"},
            {"wingtip_L","wing3_L","wing2_L"},{"wingtip_R","wing3_R","wing2_R"},
            {"flap_L","elevonI_L","wing1_L"},{"flap_R","elevonI_R","wing1_R"},
            {"aileron_L","elevonO_L","wing2_L"},{"aileron_R","elevonO_R","wing2_R"},
            {"engine_L","engineI_L","wing2_L"},{"engine_R","engineI_R","wing2_R"},
            {"intake_L","intakeI_L","engineI_L"},{"intake_R","intakeI_R","engineI_R"},
            {"nozzle_L","nozzleI_L","engineI_L"},{"nozzle_R","nozzleI_R","engineI_R"},
            {"wingRoot_L","engineO_L","wing3_L"},{"wingRoot_R","engineO_R","wing3_R"},
            {"wing1_FL","intakeO_L","engineO_L"},{"wing1_FR","intakeO_R","engineO_R"},
            {"wing2_FL","nozzleO_L","engineO_L"},{"wing2_FR","nozzleO_R","engineO_R"},
        };
        // The parts that hold a FuelTank afterwards, new names. Flight.Region wants a tank exactly where it has fuel.
        static readonly string[] Tanks={"B58","fuselage_F","fuselage_R","wing1_L","wing1_R","wing2_L","wing2_R"};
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
            "leadingEdgeHinge_L2","leadingEdgeHinge_R2","leadingEdgeHinge_LL2","leadingEdgeHinge_RR2",      // slats on what is now the outer nacelle
            "flareDoorMount_L","flareDoorMount_R",
        };
        // Component, object it is taken off. The four AudioSources played the bay doors, nothing else points at them.
        static readonly string[,] Dropped={
            {"FuelTank","gearbay_L"},{"FuelTank","gearbay_R"},{"FuelTank","wingRoot_L"},{"FuelTank","wingRoot_R"},
            {"HighLiftDevice","wing1_L"},{"HighLiftDevice","wing1_R"},
            {"AudioSource","fuselage_F"},{"AudioSource","fuselage_R"},{"AudioSource","gearbay_L"},{"AudioSource","gearbay_R"},
        };
        // Single references that point somewhere else from now on: component, its object, field, target object. Donor names and donor
        // list places. The target is taken as the type of the field: a component of the object, its transform or itself.
        // An engine dies with its own parts. The donor leads its air through the gear bay, ours does not; EngineVisuals.cs writes the final lists of all four.
        static readonly string[,] Links={
            {"Turbojet","engine_L","criticalParts[3]","engine_L"},
            {"Turbojet","engine_R","criticalParts[2]","engine_R"},
        };
        // Component, list, "empty" = length zero, "prune" = only the entries that hold a destroyed object are taken out, how many go.
        static readonly string[,] Cleared={
            {"WeaponManager","hardpointSets","empty","7"},
            {"Turbojet","vectoringTransforms","empty","6"},             // Turbojet.cs:371 turns every entry in each step
            {"FlareEjector","flareDoors","empty","2"},                  // FlareEjector.cs Animate writes rotator without a test
            {"LandingGear","gearDoors","prune","2"},
            {"NavLights","navLights","prune","2"},                      // formation strips of the stabilators
            {"AeroPart","damageMaterial.renderers","prune","24"},       // UnitPart.SetLivery reads .material of every entry
        };

        /// <summary>The clone of the stock prefab, still under the inactive holder. The root gets the name B58 here.</summary>
        internal static void Prepare(GameObject prefab)
        {
            if(!prefab)throw new ArgumentNullException(nameof(prefab));
            if(prefab.activeInHierarchy)throw new InvalidOperationException("B58 donor: the clone must be inactive, or its systems wake up half built");
            prefab.name=Key;
            var root=prefab.transform;
            ExtraParts.Drop(Need<Aircraft>(root));                      // the B-58 has no stabilators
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
            Log.Info($"donor {Key}: {PartCount} of {ExtraParts.DonorCount} parts on their carriers, {Tanks.Length} tanks, three crew, bays, pylons and vectoring removed");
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
                throw new InvalidOperationException("B58 donor: these parameters belong to a stock aircraft");
            if(!own.HUDExtras || !own.physicalHUDExtras || own.verticalLanding)throw new InvalidDataException("B58 donor: not the parameters of "+Key);
            // The stock sets are emptied above: a loadout with a wrong number of entries breaks the menu.
            Game035.Default(own,new List<NuclearOption.SavedMission.Loadout>());
            own.StandardLoadouts=Array.Empty<StandardLoadout>();
        }

        static Dictionary<string,AeroPart> Index(GameObject prefab)
        {
            var parts=new Dictionary<string,AeroPart>();
            foreach(var p in prefab.GetComponentsInChildren<UnitPart>(true))
            {
                if(parts.ContainsKey(p.name))throw new InvalidDataException("B58 donor: two parts named "+p.name);
                parts.Add(p.name,p as AeroPart??throw new InvalidDataException("B58 donor: "+p.name+" is no AeroPart"));
            }
            if(parts.Count!=PartCount || Parts.GetLength(0)!=PartCount)
                throw new InvalidDataException($"B58 donor: {parts.Count} parts on {Key}, {Parts.GetLength(0)} in the table, {PartCount} expected");
            foreach(var row in Rows(Parts))
                if(!parts.ContainsKey(row[0]))throw new InvalidDataException("B58 donor: no part "+row[0]);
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
                    if(!donor.TryGetValue(row[2],out var carrier))throw new InvalidDataException("B58 donor: no carrier "+row[2]);
                    parts[row[0]].transform.SetParent(parts[carrier].transform,true);
                }
                else if(parts[row[0]].transform!=root)throw new InvalidDataException("B58 donor: "+row[0]+" is not the root");
            foreach(var row in Rows(Kept))Only(root,row[0]).SetParent(parts[row[1]].transform,true);
        }

        static void Strip(Transform root)
        {
            foreach(var name in Removed)
            {
                var node=Only(root,name);
                if(node.GetComponentInChildren<UnitPart>(true))throw new InvalidDataException("B58 donor: "+name+" carries a structural part");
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
                goal.TryGetComponent(want,out var c)?c:throw new InvalidDataException("B58 donor: no "+want.Name+" on "+target));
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
            var list=value as IList??throw new InvalidDataException("B58 donor: "+step+" is not a list");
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
                    owner=Fields.Get<object>(owner,steps[i])??throw new InvalidDataException("B58 donor: "+type+"."+path+" is null");
                string field=steps[steps.Length-1];
                var list=Fields.Get<object>(owner,field) as IList??throw new InvalidDataException("B58 donor: "+type+"."+path+" is not a list");
                var stay=how=="empty"?new List<object>():how=="prune"?list.Cast<object>().Where(o=>!Lost(o)).ToList()
                    :throw new InvalidDataException("B58 donor: unknown action "+how);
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
            if(seen==0)throw new InvalidDataException("B58 donor: no "+type+" on the clone");
            // The number is measured. Another one = the donor changed, or the test for dead objects is blind.
            if(taken!=expected)throw new InvalidDataException($"B58 donor: {taken} entries out of {type}.{path}, {expected} expected");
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
                    if(part.Joints.Length>0)throw new InvalidDataException("B58 donor: the hub has a joint, none expected");
                    continue;
                }
                if(part.Joints.Length==0)throw new InvalidDataException("B58 donor: "+row[0]+" has no joint to reuse");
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
                if(count[row[1]]!=1)throw new InvalidDataException("B58 donor: "+count[row[1]]+" transforms named "+row[1]);
        }

        /// <summary>
        /// Navigator and defence officer, copies of the pilot on fuselage_F: they leave with that part, he with the cockpit. The game fires from the
        /// last to the first, so the rearmost goes first. All sit in the front seat until PilotSeat moves them.
        /// </summary>
        static void Crew(GameObject prefab)
        {
            var a=Need<Aircraft>(prefab.transform);
            var cabin=Need<AeroPart>(Only(prefab.transform,"cockpit"));
            var rear=Need<AeroPart>(Only(prefab.transform,"fuselage_F"));
            if(a.pilots.Length!=1)throw new InvalidDataException("B58 donor: "+a.pilots.Length+" pilots, 1 expected");
            var front=a.pilots[0];
            Pilot Copy(string name)
            {
                var man=Object.Instantiate(front,front.transform.position,front.transform.rotation,rear.transform);
                man.name=name;
                Fields.Set(man,"unitPart",rear);
                return man;
            }
            a.pilots=new[]{front,Copy(RearName),Copy(ThirdName)};
            foreach(var p in a.pilots)
            {
                var home=p==front?cabin:rear;
                if(p.transform.parent!=home.transform || p.aircraft!=a || p.GetUnitPart()!=home || !p.pilotCollider || p.pilotCollider.transform!=p.transform)
                    throw new InvalidDataException("B58 donor: "+p.name+" is not wired to "+home.name);
            }
            if(!a.cockpitViewPoint.IsChildOf(front.transform))throw new InvalidDataException("B58 donor: the camera is not on the front pilot");
        }

        /// <summary>The tree is the table, every joint closes on the carrier, and no component points at something destroyed.</summary>
        static void Verify(GameObject prefab)
        {
            var root=prefab.transform;
            var parts=prefab.GetComponentsInChildren<UnitPart>(true).ToDictionary(p=>p.name);
            if(parts.Count!=PartCount)throw new InvalidDataException($"B58 donor: {parts.Count} parts left, {PartCount} expected");
            foreach(var row in Rows(Parts))
            {
                var part=(AeroPart)parts[row[1]];
                float off=Quaternion.Angle(root.rotation,part.transform.rotation);
                if(off>.1f)throw new InvalidDataException($"B58 donor: {row[1]} rests {off:F2} degrees off");
                if(row[2]=="")continue;
                // UnitPart.Awake looks at the direct parent only: with a plain node in between the part would become a second root.
                if(part.transform.parent!=parts[row[2]].transform)throw new InvalidDataException("B58 donor: "+row[1]+" does not hang on "+row[2]);
                if(part.Joints.Length!=1 || part.Joints[0].connectedPart!=parts[row[2]])
                    throw new InvalidDataException("B58 donor: the joint of "+row[1]+" does not close on "+row[2]);
            }
            var cells=prefab.GetComponentsInChildren<FuelTank>(true).Select(t=>t.name).OrderBy(n=>n,StringComparer.Ordinal);
            if(!cells.SequenceEqual(Tanks.OrderBy(n=>n,StringComparer.Ordinal)))throw new InvalidDataException("B58 donor: tanks on "+string.Join(", ",cells));
            Count<Turbojet>(prefab,2);Count<JetNozzle>(prefab,2);Count<LandingGear>(prefab,3);Count<Canopy>(prefab,1);Count<Pilot>(prefab,3);
            Count<BayDoor>(prefab,0);Count<HighLiftDevice>(prefab,0);
            Count<Airbrake>(prefab,0);

            var dead=new List<string>();
            foreach(var c in prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(!c)throw new InvalidDataException("B58 donor: a component without its script");
                Walk(c,c.GetType(),c.name+"."+c.GetType().Name,dead,0);
            }
            if(dead.Count>0)throw new InvalidDataException("B58 donor: references to removed objects: "+string.Join(", ",dead));
        }
        static void Count<T>(GameObject prefab,int expected) where T:Component
        {
            int found=prefab.GetComponentsInChildren<T>(true).Length;
            if(found!=expected)throw new InvalidDataException($"B58 donor: {found} {typeof(T).Name} on the clone, {expected} expected");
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
            node.TryGetComponent<T>(out var c)?c:throw new InvalidDataException("B58 donor: no "+typeof(T).Name+" on "+node.name);
        static Transform Only(Transform root,string name)
        {
            Transform found=null;
            foreach(var t in root.GetComponentsInChildren<Transform>(true))
                if(t.name==name)
                    found=found?throw new InvalidDataException("B58 donor: two transforms named "+name):t;
            return found?found:throw new InvalidDataException("B58 donor: no transform "+name);
        }
        static IEnumerable<string[]> Rows(string[,] table)
        {
            for(int i=0;i<table.GetLength(0);i++)
                yield return Enumerable.Range(0,table.GetLength(1)).Select(k=>table[i,k]).ToArray();
        }
    }
}
