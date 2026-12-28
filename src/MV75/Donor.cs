using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace MV75
{
    /// <summary>
    /// Turns the inactive clone of QuadVTOL1 (VL-49: four tilting wings, four engines, ramp) into the part tree of the MV-75: two
    /// fixed engines on the wing tips, two tilting pylons with the rotors, V-tail, twin tail wheel, no ramp. Prepare runs once,
    /// right after Instantiate and before new Airframe(a). QA/donor_graph.py reads the tables Parts, Gone, Level, Kept, Removed,
    /// Dropped, Links, Cleared, Nodes and Voices from this file and proves them on the ripped prefab: keep them as plain literals.
    /// Design/airframe.json is the same part table for the other lanes. Every step throws when the donor is not what was measured.
    /// The clone rests in HOVER attitude: the pylons keep their stock local rotation of 270 degrees about x, thrust axis up.
    /// </summary>
    internal static class Donor
    {
        internal const string Key="QuadVTOL1",RootName="MV75",VoiceKey="UtilityHelo1";
        internal const int DonorCount=43,PartCount=33,BladeCount=3;

        // The 33 AeroParts that stay: donor name, new name, carrier (new name), joint.
        // fixed = one FixedJoint to the carrier. hinge = only the HingeJoint that TiltWingController makes. root = the hub body.
        static readonly string[,] Parts={
            {"QuadVTOL1","MV75","","root"},
            {"floor_FF","cabin_F","MV75","fixed"},
            {"cockpit","cockpit","cabin_F","fixed"},
            {"nose","nose","cockpit","fixed"},
            {"roof_F","roof_F","cabin_F","fixed"},
            {"floor","floor","MV75","fixed"},
            {"wall_L","cabin_L","MV75","fixed"},{"wall_R","cabin_R","MV75","fixed"},
            {"sponson_L","sponson_L","cabin_F","fixed"},{"sponson_R","sponson_R","cabin_F","fixed"},
            {"cheek_L","stub_L","cabin_F","fixed"},{"cheek_R","stub_R","cabin_F","fixed"},
            {"gearbox_F","wingbox","MV75","fixed"},
            {"wing1_FL","wing1_L","wingbox","fixed"},{"wing1_FR","wing1_R","wingbox","fixed"},
            {"wing1_RL","wing2_L","wing1_L","fixed"},{"wing1_RR","wing2_R","wing1_R","fixed"},
            {"flap_FL","flap_L","wing1_L","fixed"},{"flap_FR","flap_R","wing1_R","fixed"},
            {"flap_RL","aileron_L","wing2_L","fixed"},{"flap_RR","aileron_R","wing2_R","fixed"},
            {"engine_FL","engine_L","wing2_L","fixed"},{"engine_FR","engine_R","wing2_R","fixed"},
            {"wing2_FL","pylon_L","engine_L","hinge"},{"wing2_FR","pylon_R","engine_R","hinge"},
            {"hub_FL","hub_L","pylon_L","fixed"},{"hub_FR","hub_R","pylon_R","fixed"},
            {"gearbox_R","fuselage_R","MV75","fixed"},
            {"tail","tail","fuselage_R","fixed"},
            {"vstab_L","fin_L","tail","fixed"},{"vstab_R","fin_R","tail","fixed"},
            {"rudder_L","rudder_L","fin_L","fixed"},{"rudder_R","rudder_R","fin_R","fixed"},
        };
        // The ten parts without a job on a two-rotor aircraft.
        static readonly string[] Gone={"ramp","hub_RL","hub_RR","engine_RL","engine_RR","wing2_RL","wing2_RR","wall_RL","wall_RR","floor _F"};
        // Parts that hung on a tilted wing and now sit on the fixed one: turned from nose-up to level.
        static readonly string[] Level={"engine_FL","engine_FR","flap_FL","flap_FR","flap_RL","flap_RR"};
        // Nodes that move to another part before anything is destroyed: node, new parent (donor names).
        static readonly string[,] Kept={
            {"gearMount_FL","tail"},                            // the steering front leg becomes the twin tail wheel
            {"WSO","floor_FF"},                                 // third seat = crew chief at the cabin window
            {"spotlight_L","sponson_L"},{"spotlight_R","sponson_R"},
            {"flareEjector_FL","sponson_L"},{"flareEjector_FR","sponson_R"},
            {"flareEjector_RL","gearbox_R"},{"flareEjector_RR","gearbox_R"},
        };
        // Whole subtrees, taken after the parts of Gone. pylon_L/R are the cheek's pylon meshes and would clash with the new parts.
        static readonly string[] Removed={
            "pylon_L","pylon_R",
            "gearMount_FR","gearDoorMount_FL","gearDoorMount_FLL","gearDoorMount_FR","gearDoorMount_FRR",
            "wingStrut_FL","wingStrut_FR","wingStrut_RL","wingStrut_RR","wingLink_FL","wingLink_FR",
            "ramp_upper_hinge","fuselageLatch","floorLauncherMount (1)","doorMount_FL","doorMount_FR",
            "blade4_FL","blade5_FL","blade6_FL","blade7_FL","blade4_FR","blade5_FR","blade6_FR","blade7_FR",
        };
        // Component, object it is taken off. Six tanks stay: sponsons, cabin walls, inner wings (Flight.cs fills them).
        static readonly string[,] Dropped={{"FuelTank","cheek_L"},{"FuelTank","cheek_R"},{"FuelTank","wing1_RL"},{"FuelTank","wing1_RR"}};
        // Single references that point somewhere else from now on: component, its object, field, target object ("" = none). Donor names
        // and donor list places. The target is taken as the type of the field: a component of the object, its transform or itself.
        static readonly string[,] Links={
            {"TiltWingController","QuadVTOL1","rotatingJoints[0].connectedParts[0]","engine_FL"},
            {"TiltWingController","QuadVTOL1","rotatingJoints[1].connectedParts[0]","engine_FR"},
            {"ConstantSpeedProp","hub_FL","oppositeCorner",""},     // null is tested in Awake and OnDestroy; see notes/donor.md
            {"ConstantSpeedProp","hub_FR","oppositeCorner",""},
            {"TurbineEngine","engine_FL","criticalParts[1]","wing2_FL"},
            {"TurbineEngine","engine_FR","criticalParts[1]","wing2_FR"},
            {"FlareEjector","QuadVTOL1","ejectionPoints[0].part","sponson_L"},
            {"FlareEjector","QuadVTOL1","ejectionPoints[1].part","sponson_R"},
            {"FlareEjector","QuadVTOL1","ejectionPoints[2].part","gearbox_R"},
            {"FlareEjector","QuadVTOL1","ejectionPoints[3].part","gearbox_R"},
            {"NavLights","QuadVTOL1","navLights[4].part","sponson_L"},
            {"NavLights","QuadVTOL1","navLights[4].gear","gear_L"},
            {"NavLights","QuadVTOL1","navLights[5].part","sponson_R"},
            {"NavLights","QuadVTOL1","navLights[5].gear","gear_R"},
            {"LandingGear","gear_F","attachedPart","tail"},
            {"Pilot","WSO","unitPart","floor_FF"},
        };
        // Component, list, "empty" = length zero, "prune" = only the entries that hold a destroyed object are taken out, how many go.
        static readonly string[,] Cleared={
            {"WeaponManager","hardpointSets","empty","7"},
            {"TiltWingController","rotatingJoints","prune","2"},
            {"Transmission","powerSources","prune","2"},            // Awake calls GetComponent on every entry of these three
            {"PowerSupply","powerSources","prune","2"},
            {"Cockpit","engineSources","prune","2"},
            {"ConstantSpeedProp","blades","prune","8"},
            {"Downwash","downwashSources","prune","2"},
            {"NavLights","navLights","prune","2"},
            {"LandingGear","gearDoors","prune","2"},
            {"Aircraft","dopplerSounds","prune","4"},
            {"Aircraft","groundEquipment","prune","1"},
            {"Aircraft","canopies","prune","1"},
            {"AeroPart","damageMaterial.renderers","prune","9"},    // UnitPart.Awake reads .material of every entry
            {"SetGlobalParticles","systems","prune","1"},           // Start reads system.main of every entry
        };
        // Names after the job, on what is left. None of the new names exists twice.
        static readonly string[,] Nodes={
            {"gearMount_FL","gearMount_T"},{"gearhinge_F","gearhinge_T"},{"gear_F","gear_T"},{"gear_unsprung_F","gear_unsprung_T"},{"wheel_F","wheel_T"},
            {"navlight_FL","navlight_L"},{"navlight_FR","navlight_R"},
            {"navlight_effects_FL","navlight_effects_L"},{"navlight_effects_FR","navlight_effects_R"},
            {"navlight_FL_light","navlight_L_light"},{"navlight_FR_light","navlight_R_light"},
            {"hub_visible_FL","hub_visible_L"},{"hub_visible_FR","hub_visible_R"},
            {"propDisc_FL","propDisc_L"},{"propDisc_FR","propDisc_R"},
            {"propDiscCollider_FL","propDiscCollider_L"},{"propDiscCollider_FR","propDiscCollider_R"},
            {"blade1_FL","blade1_L"},{"blade2_FL","blade2_L"},{"blade3_FL","blade3_L"},
            {"blade1_FR","blade1_R"},{"blade2_FR","blade2_R"},{"blade3_FR","blade3_R"},
            {"engine_FL_IRSource","engine_L_IRSource"},{"engine_FR_IRSource","engine_R_IRSource"},
            {"flapMount_FL","flapMount_L"},{"flapMount_FR","flapMount_R"},{"flapMount_RL","aileronMount_L"},{"flapMount_RR","aileronMount_R"},
            {"flapHinge_FL","flapHinge_L"},{"flapHinge_FR","flapHinge_R"},{"flapHinge_RL","aileronHinge_L"},{"flapHinge_RR","aileronHinge_R"},
            {"flap_FL_visible","flap_L_visible"},{"flap_FR_visible","flap_R_visible"},
            {"flap_RL_visible","aileron_L_visible"},{"flap_RR_visible","aileron_R_visible"},
        };
        // Engine, failure text. The stock voice says "front left"; Parameters takes the clip that VoiceKey plays with the same text.
        static readonly string[,] Voices={{"engine_FL","LEFT ENGINE FAILURE"},{"engine_FR","RIGHT ENGINE FAILURE"}};

        static TurbineEngine[] engines;                         // of the prepared clone, in the order of Voices

        /// <summary>The clone of the stock prefab, still under the inactive holder. The root gets the name MV75 here.</summary>
        internal static void Prepare(GameObject prefab)
        {
            if(!prefab)throw new ArgumentNullException(nameof(prefab));
            if(prefab.activeInHierarchy)throw new InvalidOperationException("MV75 donor: the clone must be inactive, or its systems wake up half built");
            prefab.name=Key;
            var root=prefab.transform;
            var parts=Index(prefab);

            Carry(root,parts);
            Strip(root,parts);
            foreach(var row in Rows(Links))Link(root,row[0],row[1],row[2],row[3]);
            Untie(prefab);
            foreach(var row in Rows(Cleared))Clear(prefab,row[0],row[1],row[2],int.Parse(row[3]));
            Join(parts);
            Blades(prefab);
            Lods(prefab);
            engines=Rows(Voices).Select(row=>
            {
                var engine=Need<TurbineEngine>(Only(root,row[0]));
                Fields.Set(engine,"failureMessage",row[1]);
                return engine;
            }).ToArray();
            Rename(root,parts);
            Verify(prefab);
            Log.Info($"donor {Key}: {DonorCount} parts to {PartCount}, two rotors on tilting pylons, fixed engines, no ramp, weapon sets emptied");
        }

        /// <summary>
        /// For the copy that Plugin.Register makes with Instantiate(stock.aircraftParameters), after Prepare. Never call it on a stock asset.
        /// The donor's own HUDExtras stay: their gauges read the root's IWingAngleGauge and no part names (notes/donor.md).
        /// verticalLanding stays on. Speeds for the pilot AI belong to Flight.SetHandling, the loadouts to Fit.
        /// </summary>
        internal static void Parameters(AircraftParameters own,Encyclopedia catalog)
        {
            if(!own || !catalog)throw new ArgumentNullException(own?nameof(catalog):nameof(own));
            if(engines==null)throw new InvalidOperationException("MV75 donor: Parameters before Prepare");
            if(catalog.aircraft.Any(d=>d && d.jsonKey!=RootName && d.aircraftParameters==own))
                throw new InvalidOperationException("MV75 donor: these parameters belong to a stock aircraft");
            if(!own.HUDExtras || !own.verticalLanding)throw new InvalidDataException("MV75 donor: not the parameters of "+Key);
            // Eight stock sets for seven hardpoint sets, all emptied above: a loadout with a wrong number of entries breaks the menu.
            own.DefaultPlayerLoadout=new NuclearOption.SavedMission.Loadout();
            own.StandardLoadouts=Array.Empty<StandardLoadout>();
            var voices=catalog.aircraft.Single(d=>d && d.jsonKey==VoiceKey).unitPrefab.GetComponentsInChildren<TurbineEngine>(true);
            for(int i=0;i<engines.Length;i++)
            {
                var clip=Fields.Get<AudioClip>(voices.Single(v=>Fields.Get<string>(v,"failureMessage")==Voices[i,1]),"failureMessageAudio");
                if(!clip)throw new InvalidDataException("MV75 donor: "+VoiceKey+" has no voice for "+Voices[i,1]);
                Fields.Set(engines[i],"failureMessageAudio",clip);
            }
        }

        static Dictionary<string,AeroPart> Index(GameObject prefab)
        {
            var parts=new Dictionary<string,AeroPart>();
            foreach(var p in prefab.GetComponentsInChildren<UnitPart>(true))
            {
                if(parts.ContainsKey(p.name))throw new InvalidDataException("MV75 donor: two parts named "+p.name);
                parts.Add(p.name,p as AeroPart??throw new InvalidDataException("MV75 donor: "+p.name+" is no AeroPart"));
            }
            var known=Rows(Parts).Select(r=>r[0]).Concat(Gone).ToArray();
            if(parts.Count!=DonorCount || known.Length!=DonorCount || Parts.GetLength(0)!=PartCount)
                throw new InvalidDataException($"MV75 donor: {parts.Count} parts on {Key}, {known.Length} in the tables, {DonorCount} expected");
            foreach(var name in known)
                if(!parts.ContainsKey(name))throw new InvalidDataException("MV75 donor: no part "+name);
            return parts;
        }

        /// <summary>
        /// Hangs every part that stays on its new carrier. First all of them on the root, so that no move can close a ring; levelled there,
        /// while no part hangs on another (a pylon must not turn with its engine).
        /// </summary>
        static void Carry(Transform root,Dictionary<string,AeroPart> parts)
        {
            var donor=Rows(Parts).ToDictionary(r=>r[1],r=>r[0]);
            foreach(var row in Rows(Parts))if(row[3]!="root")parts[row[0]].transform.SetParent(root,true);
            foreach(var name in Level)parts[name].transform.localRotation=Quaternion.identity;
            foreach(var row in Rows(Parts))
                if(row[3]!="root")
                {
                    if(!donor.TryGetValue(row[2],out var carrier))throw new InvalidDataException("MV75 donor: no carrier "+row[2]);
                    parts[row[0]].transform.SetParent(parts[carrier].transform,true);
                }
                else if(parts[row[0]].transform!=root)throw new InvalidDataException("MV75 donor: "+row[0]+" is not the root");
            foreach(var row in Rows(Kept))Only(root,row[0]).SetParent(parts[row[1]].transform,true);
        }

        static void Strip(Transform root,Dictionary<string,AeroPart> parts)
        {
            // Children first: a part of Gone may carry nothing but itself when its turn comes.
            foreach(var name in Gone){Destroy(parts[name].transform,1);parts.Remove(name);}
            foreach(var name in Removed)Destroy(Only(root,name),0);
            foreach(var row in Rows(Dropped))
            {
                var c=Only(root,row[1]).GetComponents<MonoBehaviour>().Single(m=>m.GetType().Name==row[0]);
                Object.DestroyImmediate(c);
            }
        }
        static void Destroy(Transform node,int own)
        {
            int carried=node.GetComponentsInChildren<UnitPart>(true).Length;
            if(carried!=own)throw new InvalidDataException($"MV75 donor: {node.name} carries {carried} structural parts, {own} expected");
            Object.DestroyImmediate(node.gameObject);
        }

        static void Link(Transform root,string type,string node,string path,string target)
        {
            var owner=Only(root,node).GetComponents<MonoBehaviour>().Single(m=>m.GetType().Name==type);
            var goal=target==""?null:Only(root,target);
            Point(owner,path.Split('.'),0,want=>
                !goal?null:
                want==typeof(GameObject)?goal.gameObject:
                want==typeof(Transform)?(Object)goal:
                goal.TryGetComponent(want,out var c)?c:throw new InvalidDataException("MV75 donor: no "+want.Name+" on "+target));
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
            var list=value as IList??throw new InvalidDataException("MV75 donor: "+step+" is not a list");
            int index=int.Parse(step.Substring(bracket+1,step.Length-bracket-2));
            if(last){list[index]=goal(Item(list.GetType()));return;}
            var entry=list[index];
            Point(entry,steps,at+1,goal);
            list[index]=entry;                  // also right if the game turns the class into a struct
        }
        static Type Item(Type list)=>list.IsArray?list.GetElementType():list.IsGenericType?list.GetGenericArguments()[0]:typeof(object);

        /// <summary>The struts of the stock wing joints are gone, and the native Animate moves every strut in this list. The pylons need none.</summary>
        static void Untie(GameObject prefab)
        {
            foreach(var row in Fields.Get<Array>(One<TiltWingController>(prefab),"rotatingJoints"))
            {
                var links=AccessTools.Field(row.GetType(),"links")??throw new MissingFieldException(row.GetType().Name,"links");
                links.SetValue(row,links.FieldType.IsArray?Array.CreateInstance(links.FieldType.GetElementType(),0):Activator.CreateInstance(links.FieldType));
            }
        }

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
                    owner=Fields.Get<object>(owner,steps[i])??throw new InvalidDataException("MV75 donor: "+type+"."+path+" is null");
                string field=steps[steps.Length-1];
                var list=Fields.Get<object>(owner,field) as IList??throw new InvalidDataException("MV75 donor: "+type+"."+path+" is not a list");
                var stay=how=="empty"?new List<object>():how=="prune"?list.Cast<object>().Where(o=>!Lost(o)).ToList()
                    :throw new InvalidDataException("MV75 donor: unknown action "+how);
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
            if(seen==0)throw new InvalidDataException("MV75 donor: no "+type+" on the clone");
            // The number is measured. Another one = the donor changed, or the test for dead objects is blind.
            if(taken!=expected)throw new InvalidDataException($"MV75 donor: {taken} entries out of {type}.{path}, {expected} expected");
        }
        static bool Lost(object entry)
        {
            var dead=new List<string>();
            Look(entry,"",dead,0);
            return dead.Count>0;
        }

        /// <summary>
        /// One joint per part, to its carrier, no tensor. The stock closures between neighbours hold a body of 11 parts together that is
        /// not there any more, and a second joint from the hub to the wing would block the tilt. Strength belongs to Flight.
        /// </summary>
        static void Join(Dictionary<string,AeroPart> parts)
        {
            var field=AccessTools.Field(typeof(AeroPart),"joints")??throw new MissingFieldException("AeroPart","joints");
            var donor=Rows(Parts).ToDictionary(r=>r[1],r=>r[0]);
            foreach(var row in Rows(Parts))
            {
                var part=parts[row[0]];
                var old=(PartJoint[])field.GetValue(part);
                if(row[3]!="fixed")
                {
                    if(old.Length>0)throw new InvalidDataException("MV75 donor: "+row[0]+" has a fixed joint, none expected");
                    continue;
                }
                if(old.Length==0)throw new InvalidDataException("MV75 donor: "+row[0]+" has no joint to reuse");
                var link=old.OrderByDescending(j=>j.breakForce).First();
                link.connectedPart=parts[donor[row[2]]];
                link.tensor=null;link.anchor=null;
                field.SetValue(part,new[]{link});
            }
        }

        /// <summary>Three of seven blades stay, 120 degrees apart about the shaft (local z of hub_visible).</summary>
        static void Blades(GameObject prefab)
        {
            var props=prefab.GetComponentsInChildren<ConstantSpeedProp>(true);
            if(props.Length!=2)throw new InvalidDataException("MV75 donor: "+props.Length+" rotors, 2 expected");
            foreach(var prop in props)
            {
                var blades=Fields.Get<List<ConstantSpeedProp.PropBlade>>(prop,"blades");
                if(blades.Count!=BladeCount)throw new InvalidDataException($"MV75 donor: {blades.Count} blades on {prop.name}, {BladeCount} expected");
                var first=Fields.Get<Transform>(blades[0],"transform");
                var rest=first.localRotation;
                for(int i=1;i<BladeCount;i++)
                {
                    var blade=Fields.Get<Transform>(blades[i],"transform");
                    blade.localPosition=first.localPosition;
                    blade.localRotation=Quaternion.AngleAxis(360f/BladeCount*i,Vector3.forward)*rest;
                }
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
            var moves=Rows(Parts).Select(row=>(t:parts[row[0]].transform,name:row[1])).ToList();
            foreach(var row in Rows(Nodes))moves.Add((Only(root,row[0]),row[1]));
            foreach(var (t,name) in moves)t.name="~"+name;
            foreach(var (t,name) in moves)t.name=name;
            // Runtime code finds nodes by name, so none of the new names may exist twice anywhere on the prefab.
            var count=root.GetComponentsInChildren<Transform>(true).GroupBy(t=>t.name).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var (_,name) in moves)
                if(count[name]!=1)throw new InvalidDataException("MV75 donor: "+count[name]+" transforms named "+name);
        }

        /// <summary>The tree is the table, every joint closes on the carrier, and no component points at something destroyed.</summary>
        static void Verify(GameObject prefab)
        {
            var root=prefab.transform;
            var parts=prefab.GetComponentsInChildren<UnitPart>(true).ToDictionary(p=>p.name);
            if(parts.Count!=PartCount)throw new InvalidDataException($"MV75 donor: {parts.Count} parts left, {PartCount} expected");
            foreach(var row in Rows(Parts))
            {
                var part=(AeroPart)parts[row[1]];
                bool tilted=row[1].StartsWith("pylon_",StringComparison.Ordinal) || row[1].StartsWith("hub_",StringComparison.Ordinal);
                var rest=tilted?Quaternion.Euler(270f,0f,0f):Quaternion.identity;
                float off=Quaternion.Angle(Quaternion.Inverse(root.rotation)*part.transform.rotation,rest);
                if(off>.1f)throw new InvalidDataException($"MV75 donor: {row[1]} rests {off:F2} degrees off");
                if(row[3]=="root")continue;
                // UnitPart.Awake looks at the direct parent only: with a plain node in between the part would become a second root.
                if(part.transform.parent!=parts[row[2]].transform)throw new InvalidDataException("MV75 donor: "+row[1]+" does not hang on "+row[2]);
                bool closed=row[3]=="hinge"?part.Joints.Length==0:part.Joints.Length==1 && part.Joints[0].connectedPart==parts[row[2]];
                if(!closed)throw new InvalidDataException("MV75 donor: the joint of "+row[1]+" does not close on "+row[2]);
            }
            var turning=Fields.Get<Array>(One<TiltWingController>(prefab),"rotatingJoints").Cast<object>().Select(r=>Fields.Get<UnitPart>(r,"part").name);
            var hinged=Rows(Parts).Where(r=>r[3]=="hinge").Select(r=>r[1]);
            if(!turning.SequenceEqual(hinged))throw new InvalidDataException("MV75 donor: the tilt drive turns "+string.Join(", ",turning));

            var dead=new List<string>();
            foreach(var c in prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(!c)throw new InvalidDataException("MV75 donor: a component without its script");
                Walk(c,c.GetType(),c.name+"."+c.GetType().Name,dead,0);
            }
            if(dead.Count>0)throw new InvalidDataException("MV75 donor: references to removed objects: "+string.Join(", ",dead));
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

        static T One<T>(GameObject prefab) where T:Component
        {
            var all=prefab.GetComponentsInChildren<T>(true);
            return all.Length==1?all[0]:throw new InvalidDataException("MV75 donor: "+all.Length+" "+typeof(T).Name+" on the clone, 1 expected");
        }
        static T Need<T>(Transform node) where T:Component=>
            node.TryGetComponent<T>(out var c)?c:throw new InvalidDataException("MV75 donor: no "+typeof(T).Name+" on "+node.name);
        static Transform Only(Transform root,string name)
        {
            Transform found=null;
            foreach(var t in root.GetComponentsInChildren<Transform>(true))
                if(t.name==name)
                    found=found?throw new InvalidDataException("MV75 donor: two transforms named "+name):t;
            return found?found:throw new InvalidDataException("MV75 donor: no transform "+name);
        }
        static IEnumerable<string[]> Rows(string[,] table)
        {
            for(int i=0;i<table.GetLength(0);i++)
                yield return Enumerable.Range(0,table.GetLength(1)).Select(k=>table[i,k]).ToArray();
        }
    }
}
