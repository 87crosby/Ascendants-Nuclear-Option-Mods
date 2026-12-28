using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace MH47
{
    /// <summary>
    /// Turns the inactive clone of UtilityHelo1 (UH-90 Ibis: coaxial rotor, ramp, two engines, two tail fans, three folding legs) into the part tree of
    /// the MH-47: the lower rotor stands on the forward pylon, the upper one on the aft pylon, four fixed legs, no fans, no fins. All 32 parts are used
    /// again. Prepare runs once, right after Instantiate and before new Airframe(a). QA/donor_graph.py reads the tables of this file and proves them on
    /// the ripped prefab: keep them as plain literals. Design/airframe.json is the same part table for the other lanes. Every step throws when the donor
    /// is not what was measured. A name may be a path from any parent on ("gear_L/unsprung") when the donor uses it more than once.
    /// </summary>
    internal static class Donor
    {
        internal const string Key="UtilityHelo1",RootName="MH47";
        internal const int DonorCount=32,PartCount=32,BladeCount=3,SegmentCount=4,LegCount=4;

        // The 32 AeroParts: donor name, new name, carrier (new name), joint.
        // fixed = one FixedJoint to the carrier. made = the same, but the donor held this part by a moving joint, so a new row is made.
        // ramp = only the HingeJoint that CargoRamp makes. root = the hub body.
        static readonly string[,] Parts={
            {"UtilityHelo1","MH47","","root"},
            {"floor_F","floor","MH47","fixed"},
            {"fuselage_L","wall_L","MH47","fixed"},{"fuselage_R","wall_R","MH47","fixed"},
            {"fuelTank_F","cabin_F","MH47","fixed"},
            {"cockpit","cockpit","cabin_F","fixed"},
            {"nose","nose","cockpit","fixed"},
            {"fuselage_F","pylon_F","cabin_F","fixed"},
            {"hub_L","hub_F","pylon_F","fixed"},
            {"fuselage_FL","tank_L","wall_L","fixed"},{"fuselage_FR","tank_R","wall_R","fixed"},
            {"sponson_L","sponson_L","wall_L","fixed"},{"sponson_R","sponson_R","wall_R","fixed"},
            {"exhaust","fuselage_R","MH47","fixed"},
            {"fuselage_RL","gunbay_L","fuselage_R","fixed"},{"fuselage_RR","gunbay_R","fuselage_R","fixed"},
            {"floor_R","floor_R","fuselage_R","fixed"},
            {"ramp","ramp","floor_R","ramp"},
            {"tail","tail","fuselage_R","fixed"},
            {"vstab_L","pylon_A","tail","fixed"},
            {"rudder_L","fin_A","pylon_A","fixed"},
            {"hub_U","hub_A","pylon_A","fixed"},
            {"engine_L","engine_L","fuselage_R","fixed"},{"engine_R","engine_R","fuselage_R","fixed"},
            {"intake_L","intake_L","engine_L","fixed"},{"intake_R","intake_R","engine_R","fixed"},
            {"fuselage_RRL","exhaust_L","engine_L","fixed"},{"fuselage_RRR","exhaust_R","engine_R","fixed"},
            {"hstab_L","stub_L","cabin_F","made"},{"hstab_R","stub_R","cabin_F","made"},
            {"rudder_R","probe","cabin_F","fixed"},
            {"vstab_R","radar","cabin_F","fixed"},
        };
        // Nodes that move to another part or node before anything is destroyed: node, new parent (donor names).
        static readonly string[,] Kept={
            {"gearHinge_F","fuselage_FL"},                      // the steering nose leg becomes the forward left leg, its copy the right one
            {"gearHinge_L","sponson_L"},{"gearHinge_R","sponson_R"},
            {"wheel_L","gear_L/unsprung"},{"wheel_R","gear_R/unsprung"},      // off the trailing arm, straight under the shock
            {"IRTransform_L","fuselage_RRL"},{"IRTransform_R","fuselage_RRR"},
            {"navLight_L","fuselage_FL"},{"navLight_R","fuselage_FR"},
            {"flareEjectionPoint_L","tail"},{"flareEjectionPoint_R","tail"},
            {"strutTop_L","tail"},{"strutTop_R","tail"},        // upper ends of the ramp jacks
            {"rudder_L_liftNormal","rudder_L"},{"rudder_R_liftNormal","rudder_R"},
            {"cargoBayMount_R","floor_F"},
            {"hardpoint_pylon_L","hstab_L"},{"hardpoint_pylon_R","hstab_R"},
            {"hardpoint_window_L","fuelTank_F"},{"hardpoint_window_R","fuelTank_F"},
        };
        // Whole subtrees.
        static readonly string[] Removed={
            "gearMount_L","gearMount_R","gear_L/gearArm","gear_R/gearArm","gear_L/shockTop","gear_R/shockTop","hub/unsprung",
            "gearDoorMount_L","gearDoorMount_LL","gearDoorMount_R","gearDoorMount_RR","gearDoorMount_FL","gearDoorMount_FR",
            "fan_L_thrustTransform","fan_R_thrustTransform","hstab_L_hinge1","hstab_R_hinge1","rudder_L_hinge","rudder_R_hinge",
            "doorMount_FL","doorMount_FR","slidingDoor_L","slidingDoor_R","stairs_L","stairs_R","AGMPanel_L",
            "windowCover_L","windowCover_R","windowMount_L","windowMount_R","fuselage_FL/pylon_L","fuselage_FR/pylon_R",
            "canopyGlass","canopyGlass_int","cockpitWindowGlass","cockpitWindowGlass_int","cockpit_int_simple","cowl",
        };
        // Component, object it is taken off.
        static readonly string[,] Dropped={
            {"CompoundHeloController","UtilityHelo1"},
            {"DuctedFan","hstab_L"},{"DuctedFan","hstab_R"},{"ControlSurfacePhysics","hstab_L"},{"ControlSurfacePhysics","hstab_R"},
            {"SphereCollider","hstab_L"},{"SphereCollider","hstab_R"},{"AudioSource","hstab_L"},{"AudioSource","hstab_R"},
            {"ControlSurface","rudder_L"},{"ControlSurface","rudder_R"},
            {"FuelTank","UtilityHelo1"},{"FuelTank","fuelTank_F"},
            {"BoxCollider","tail"},
        };
        // Parts that get a tank with the leak, fire and explosion of the donor's forward tank (TankPattern) before that one goes. Capacities: Flight.cs.
        const string TankPattern="fuelTank_F";
        static readonly string[] Tanks={"fuselage_FL","fuselage_FR","sponson_L","sponson_R"};
        // Component, list, "empty" = length zero, "prune" = only the entries that hold a destroyed object are taken out, how many go.
        static readonly string[,] Cleared={
            {"WeaponManager","hardpointSets","empty","7"},
            {"LandingGear","gearDoors","prune","6"},
            {"Aircraft","dopplerSounds","prune","3"},
            {"Aircraft","groundEquipment","prune","3"},
            {"Aircraft","canopies","prune","2"},
            {"Aircraft","cockpitRenderers","prune","2"},
            {"Aircraft","exteriorRenderers","prune","3"},
            {"AeroPart","damageMaterial.renderers","prune","22"},    // UnitPart.Awake reads .material of every entry
            {"SetGlobalParticles","systems","prune","0"},           // Start reads system.main of every entry
            {"NavLights","navLights","prune","0"},
            {"Downwash","downwashSources","prune","0"},
            {"Transmission","powerSources","prune","0"},            // Awake calls GetComponent on every entry of these three
            {"PowerSupply","powerSources","prune","0"},
            {"Cockpit","engineSources","prune","0"},
        };
        // Copies of whole subtrees: node, parent of the copy. The copy keeps its name, so both are addressed with a path afterwards.
        static readonly string[,] Copied={
            {"gearHinge_F","fuselage_FR"},                      // fourth leg
            {"thrustDirection","hub_L_visible"},                // each rotor blows its own dust
        };
        // Single references that point somewhere else from now on: component, its object, field, target object. Donor names and donor list places.
        // The target is taken as the type of the field: a component of the object, its transform or itself.
        static readonly string[,] Links={
            {"LandingGear","fuselage_FL/gearHinge_F/gear_F","attachedPart","fuselage_FL"},
            {"LandingGear","fuselage_FR/gearHinge_F/gear_F","attachedPart","fuselage_FR"},
            {"Downwash","downwash","downwashSources[0].castTransform","hub_L_visible/thrustDirection"},
            {"FlareEjector","UtilityHelo1","ejectionPoints[0].part","tail"},
            {"FlareEjector","UtilityHelo1","ejectionPoints[1].part","tail"},
            {"NavLights","UtilityHelo1","navLights[0].part","fuselage_FL"},
            {"NavLights","UtilityHelo1","navLights[1].part","fuselage_FR"},
        };
        // Entries added to a list: component, its object, list, target.
        static readonly string[,] Added={
            {"SetGlobalParticles","UtilityHelo1","systems","fuselage_FR/gearHinge_F/gear_F/hub/wheel_F"},      // dust of the fourth wheel
        };
        // Numbers and switches: component, object, field, value.
        static readonly string[,] Values={
            {"AutopilotHelo","cockpit","compoundHelo","0"},     // no pusher: the computer pilot tilts the aircraft
            {"CargoRamp","ramp","hingeAngle","-41.4"},          // from shut (28.9 degrees up) to the ground (12.5 down), shape.RAMP
            {"CargoRamp","ramp","openSpeed","9"},{"CargoRamp","ramp","closeSpeed","7"},      // degrees per second
            {"CargoRamp","ramp","struts[0].maxLength","9"},{"CargoRamp","ramp","struts[1].maxLength","9"},      // hidden, the drawn jacks belong to the art
        };
        // Places of nodes that the game reads: node, "x s h" in art metres, forward axis in the same axes ("" = keeps its attitude).
        // The hubs with their rotors stand on shape.HUBS and lean with RigFrames.Lean. The legs are placed by Bogie.cs.
        static readonly string[,] Places={
            {"hub_L","0 2.14 2.84",""},{"hub_U","0 14.02 4.19",""},
            {"hub_L_visible","0 2.14 2.84",""},{"hub_U_visible","0 14.02 4.19",""},          // the donor's upper one stands 3 cm over its part
            {"IRTransform_L","-1.29 14.72 1.93",""},{"IRTransform_R","1.29 14.72 1.93",""},
            {"navLight_L","-2.40 5.25 -.05",""},{"navLight_R","2.40 5.25 -.05",""},
            {"flareEjectionPoint_L","-1.52 13.72 1.012","-.914 0 -.407"},{"flareEjectionPoint_R","1.52 13.72 1.012","0.914 0 -.407"},      // 3 cm before the face of the front box (shape.FLARES, kit.py), along its axis
            {"targetCam_F","0 .83 -.80","0 -1 0"},{"targetCam_R","0 15.30 .70","0 1 -.25"},{"landingCam","0 10.90 -1.10","0 -.87 -.50"},
            {"TacScreenAudioSource","0 1.23 .45","0 -1 0"},
            {"rampHinge1","0 12.75 -.80","1 0 0"},
            {"latch_ramp","0 14.60 .28","0 -.504 .864"},{"latch_fuselage","0 14.6075 .2671","0 -.504 .864"},       // .4 degrees before the end of the way
            {"rampSurfaceNormal","0 13.70 -.20","0 -.883 -.469"},     // looks along the ramp: IsOpen from 28 degrees on = level with the floor
            {"strut_L","-1.05 14.05 -.02",""},{"strut_R","1.05 14.05 -.02",""},{"strutTop_L","-1.05 13.55 .95",""},{"strutTop_R","1.05 13.55 .95",""},
            {"rampLight","0 15.05 .95","0 -.35 -.94"},{"interiorRampLight","0 12.95 1.15","0 0 -1"},
            {"cargoBayMount","0 7.75 -.72",""},{"cargoBayMount_F","0 5.50 -.72",""},{"cargoBayMount_R","0 10.10 -.72",""},{"slingloadMount","0 8.05 -1.03",""},
            {"hardpoint_pylon_L","-2.90 4.67 .66",""},{"hardpoint_pylon_R","2.90 4.67 .66",""},
            {"hardpoint_window_L","-1.22 3.40 .15","-1 0 0"},{"hardpoint_window_R","1.22 3.40 .12","1 0 0"},
            {"Cargo Bay Front Cam","-.90 3.30 .95","0 .97 -.24"},{"Cargo Bay Rear Cam","0 12.40 1.00","0 -.97 -.24"},
            {"contactSparks","0 8.10 3.00",""},
        };
        // Names after the job, on what is left. None of the new names exists twice.
        static readonly string[,] Nodes={
            {"hub_L_visible","hub_F_visible"},{"hub_U_visible","hub_A_visible"},
            {"hub_L_visible/thrustDirection","thrustDirection_F"},{"hub_U_visible/thrustDirection","thrustDirection_A"},
            {"fuselage_FL/gearHinge_F","gear_FL_hinge"},{"fuselage_FL/gearHinge_F/gear_F","gear_FL_native"},{"fuselage_FL/gearHinge_F/gear_F/hub","gear_FL_shock"},
            {"fuselage_FL/gearHinge_F/gear_F/hub/wheel_F","gear_FL_tyre"},{"fuselage_FL/gearHinge_F/gear_F/castPoint","gear_FL_cast"},{"fuselage_FL/gearHinge_F/gear_F/bumpStop","gear_FL_bump"},
            {"fuselage_FR/gearHinge_F","gear_FR_hinge"},{"fuselage_FR/gearHinge_F/gear_F","gear_FR_native"},{"fuselage_FR/gearHinge_F/gear_F/hub","gear_FR_shock"},
            {"fuselage_FR/gearHinge_F/gear_F/hub/wheel_F","gear_FR_tyre"},{"fuselage_FR/gearHinge_F/gear_F/castPoint","gear_FR_cast"},{"fuselage_FR/gearHinge_F/gear_F/bumpStop","gear_FR_bump"},
            {"gearHinge_L","gear_RL_hinge"},{"gear_L","gear_RL_native"},{"gear_L/unsprung","gear_RL_shock"},{"wheel_L","gear_RL_tyre"},{"gear_L/castPoint","gear_RL_cast"},{"gear_L/bumpStop","gear_RL_bump"},
            {"gearHinge_R","gear_RR_hinge"},{"gear_R","gear_RR_native"},{"gear_R/unsprung","gear_RR_shock"},{"wheel_R","gear_RR_tyre"},{"gear_R/castPoint","gear_RR_cast"},{"gear_R/bumpStop","gear_RR_bump"},
            {"cargoBayMount","mount_hold"},{"cargoBayMount_F","mount_hold_F"},{"cargoBayMount_R","mount_hold_R"},{"slingloadMount","mount_hook_C"},
            {"hardpoint_pylon_L","mount_stub_L"},{"hardpoint_pylon_R","mount_stub_R"},{"hardpoint_window_L","mount_gun_FL"},{"hardpoint_window_R","mount_gun_FR"},
        };

        /// <summary>The clone of the stock prefab, still under the inactive holder. The root gets the name MH47 here.</summary>
        internal static void Prepare(GameObject prefab)
        {
            if(!prefab)throw new ArgumentNullException(nameof(prefab));
            if(prefab.activeInHierarchy)throw new InvalidOperationException("MH47 donor: the clone must be inactive, or its systems wake up half built");
            prefab.name=Key;
            var root=prefab.transform;
            root.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);      // Places are measured from here
            var parts=Index(prefab);

            Carry(root,parts);
            foreach(var name in Tanks)Tank(Need<FuelTank>(Only(root,TankPattern)),parts[name]);
            Strip(root);
            foreach(var row in Rows(Cleared))Clear(prefab,row[0],row[1],row[2],int.Parse(row[3],CultureInfo.InvariantCulture));
            foreach(var row in Rows(Copied))Copy(Only(root,row[0]),Only(root,row[1]));
            foreach(var row in Rows(Links))Link(root,row[0],row[1],row[2],row[3]);
            foreach(var row in Rows(Added))Add(root,row[0],row[1],row[2],row[3]);
            foreach(var row in Rows(Values))Value(root,row[0],row[1],row[2],float.Parse(row[3],CultureInfo.InvariantCulture));
            Join(parts);
            Lods(prefab);
            foreach(var row in Rows(Places))Put(root,row[0],row[1],row[2]);
            Rename(root,parts);
            Verify(prefab);
            Log.Info($"donor {Key}: {PartCount} parts under new names, rotors on two pylons, {LegCount} fixed legs, no fans, weapon sets emptied");
        }

        /// <summary>
        /// For the copy that Plugin.Register makes with Instantiate(stock.aircraftParameters), after Prepare. Never call it on a stock asset.
        /// Speeds for the pilot AI belong to Flight.SetHandling, the loadouts to Fit, the head-up displays to Plugin.HeadUp.
        /// </summary>
        internal static void Parameters(AircraftParameters own,Encyclopedia catalog)
        {
            if(!own || !catalog)throw new ArgumentNullException(own?nameof(catalog):nameof(own));
            if(catalog.aircraft.Any(d=>d && d.jsonKey!=RootName && d.aircraftParameters==own))
                throw new InvalidOperationException("MH47 donor: these parameters belong to a stock aircraft");
            if(!own.HUDExtras || !own.physicalHUDExtras || !own.verticalLanding)throw new InvalidDataException("MH47 donor: not the parameters of "+Key);
            // The stock sets count seven hardpoint sets, all emptied above: a loadout with a wrong number of entries breaks the menu.
            own.DefaultPlayerLoadout=new NuclearOption.SavedMission.Loadout();
            own.StandardLoadouts=Array.Empty<StandardLoadout>();
        }

        /// <summary>Name that a part of ours had on the donor: its share of the stock content that goes by part names (damage display).</summary>
        internal static string Native(string part)=>Rows(Parts).Single(r=>r[1]==part)[0];

        static Dictionary<string,AeroPart> Index(GameObject prefab)
        {
            var parts=new Dictionary<string,AeroPart>();
            foreach(var p in prefab.GetComponentsInChildren<UnitPart>(true))
            {
                if(parts.ContainsKey(p.name))throw new InvalidDataException("MH47 donor: two parts named "+p.name);
                parts.Add(p.name,p as AeroPart??throw new InvalidDataException("MH47 donor: "+p.name+" is no AeroPart"));
            }
            if(parts.Count!=DonorCount || Parts.GetLength(0)!=PartCount)
                throw new InvalidDataException($"MH47 donor: {parts.Count} parts on {Key}, {Parts.GetLength(0)} in the table, {DonorCount} expected");
            foreach(var row in Rows(Parts))
                if(!parts.ContainsKey(row[0]))throw new InvalidDataException("MH47 donor: no part "+row[0]);
            return parts;
        }

        /// <summary>
        /// Hangs every part on its new carrier. First all of them on the root, so that no move can close a ring (the upper rotor hangs on the lower one in
        /// the donor); the two masts get their lean there, while no part hangs on another.
        /// </summary>
        static void Carry(Transform root,Dictionary<string,AeroPart> parts)
        {
            var donor=Rows(Parts).ToDictionary(r=>r[1],r=>r[0]);
            foreach(var row in Rows(Parts))if(row[3]!="root")parts[row[0]].transform.SetParent(root,true);
            foreach(var row in Rows(Parts))
                if(row[1].StartsWith("hub_",StringComparison.Ordinal))parts[row[0]].transform.rotation=root.rotation*RigFrames.Lean(row[1]);
            foreach(var row in Rows(Parts))
                if(row[3]!="root")
                {
                    if(!donor.TryGetValue(row[2],out var carrier))throw new InvalidDataException("MH47 donor: no carrier "+row[2]);
                    parts[row[0]].transform.SetParent(parts[carrier].transform,true);
                }
                else if(parts[row[0]].transform!=root)throw new InvalidDataException("MH47 donor: "+row[0]+" is not the root");
            foreach(var row in Rows(Kept))
            {
                Transform node=Only(root,row[0]),to=Only(root,row[1]);
                if(to.IsChildOf(node))throw new InvalidDataException("MH47 donor: "+row[1]+" hangs on "+row[0]);
                node.SetParent(to,true);
            }
        }

        /// <summary>A tank with the numbers and effects of the pattern. Its capacity is set by Flight.Configure.</summary>
        static void Tank(FuelTank pattern,AeroPart part)
        {
            if(!part.TryGetComponent<FuelTank>(out var tank))tank=part.gameObject.AddComponent<FuelTank>();
            foreach(var f in typeof(FuelTank).GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly))
                if(!f.IsNotSerialized && !f.IsInitOnly && (f.IsPublic || f.GetCustomAttribute<SerializeField>()!=null))f.SetValue(tank,f.GetValue(pattern));
            Fields.Set(tank,"part",part);
            Fields.Set(tank,"connectedTanks",Array.Empty<FuelTank>());
            tank.fuelMass=0f;
            foreach(var effect in new[]{"leakEffect","fireEffect","fireball"})
                if(!Fields.Get<GameObject>(tank,effect))throw new InvalidDataException("MH47 donor: the tank pattern has no "+effect);
        }

        static void Strip(Transform root)
        {
            foreach(var name in Removed)
            {
                var node=Only(root,name);
                int carried=node.GetComponentsInChildren<UnitPart>(true).Length;
                if(carried>0)throw new InvalidDataException($"MH47 donor: {name} carries {carried} structural parts");
                Object.DestroyImmediate(node.gameObject);
            }
            foreach(var row in Rows(Dropped))
            {
                var there=Only(root,row[1]).GetComponents<Component>().Where(c=>c && c.GetType().Name==row[0]).ToArray();
                if(there.Length!=1)throw new InvalidDataException($"MH47 donor: {there.Length} {row[0]} on {row[1]}, 1 expected");
                Object.DestroyImmediate(there[0]);
            }
        }

        // References inside the copy point into the copy, those that lead out of it (aircraft, part) stay as they are.
        static void Copy(Transform node,Transform parent)
        {
            var copy=Object.Instantiate(node.gameObject,parent,false).transform;
            copy.name=node.name;
            copy.SetPositionAndRotation(parent.TransformPoint(node.parent.InverseTransformPoint(node.position)),parent.rotation*Quaternion.Inverse(node.parent.rotation)*node.rotation);
        }

        static MonoBehaviour Script(Transform root,string type,string node)
        {
            var there=Only(root,node).GetComponents<MonoBehaviour>().Where(m=>m.GetType().Name==type).ToArray();
            return there.Length==1?there[0]:throw new InvalidDataException($"MH47 donor: {there.Length} {type} on {node}, 1 expected");
        }
        static object Goal(Transform goal,Type want)=>
            want==typeof(GameObject)?goal.gameObject:
            want==typeof(Transform)?(Object)goal:
            goal.TryGetComponent(want,out var c)?c:throw new InvalidDataException("MH47 donor: no "+want.Name+" on "+goal.name);
        static void Link(Transform root,string type,string node,string path,string target)
        {
            var goal=Only(root,target);
            Point(Script(root,type,node),path.Split('.'),0,want=>Goal(goal,want));
        }
        static void Add(Transform root,string type,string node,string field,string target)
        {
            var owner=Script(root,type,node);
            if(!(Fields.Get<object>(owner,field) is IList list) || list.IsFixedSize)throw new InvalidDataException("MH47 donor: "+type+"."+field+" cannot grow");
            list.Add(Goal(Only(root,target),Item(list.GetType())));
        }
        static void Value(Transform root,string type,string node,string path,float value)=>
            Point(Script(root,type,node),path.Split('.'),0,want=>want==typeof(float)?value:want==typeof(bool)?(object)(value!=0f):
                throw new InvalidDataException("MH47 donor: "+type+"."+path+" is neither a number nor a switch"));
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
            var list=value as IList??throw new InvalidDataException("MH47 donor: "+step+" is not a list");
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
                    owner=Fields.Get<object>(owner,steps[i])??throw new InvalidDataException("MH47 donor: "+type+"."+path+" is null");
                string field=steps[steps.Length-1];
                var list=Fields.Get<object>(owner,field) as IList??throw new InvalidDataException("MH47 donor: "+type+"."+path+" is not a list");
                var stay=how=="empty"?new List<object>():how=="prune"?list.Cast<object>().Where(o=>!Lost(o)).ToList()
                    :throw new InvalidDataException("MH47 donor: unknown action "+how);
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
            if(seen==0)throw new InvalidDataException("MH47 donor: no "+type+" on the clone");
            // The number is measured. Another one = the donor changed, or the test for dead objects is blind.
            if(taken!=expected)throw new InvalidDataException($"MH47 donor: {taken} entries out of {type}.{path}, {expected} expected");
        }
        static bool Lost(object entry)
        {
            var dead=new List<string>();
            Look(entry,"",dead,0);
            return dead.Count>0;
        }

        /// <summary>
        /// One joint per part, to its carrier, no tensor. The stock closures between neighbours hold a body together that is not there any more.
        /// Strength belongs to Flight. The ramp has none: CargoRamp makes its hinge.
        /// </summary>
        static void Join(Dictionary<string,AeroPart> parts)
        {
            var donor=Rows(Parts).ToDictionary(r=>r[1],r=>r[0]);
            var pattern=parts[Rows(Parts).First(r=>r[3]=="fixed")[0]].Joints[0];
            foreach(var row in Rows(Parts))
            {
                var part=parts[row[0]];
                var old=part.Joints??Array.Empty<PartJoint>();
                if(row[3]=="fixed"?old.Length==0:old.Length>0)throw new InvalidDataException($"MH47 donor: {row[0]} has {old.Length} fixed joints, kind {row[3]}");
                if(row[3]=="root" || row[3]=="ramp"){part.Joints=Array.Empty<PartJoint>();continue;}
                var link=row[3]=="fixed"?old.OrderByDescending(j=>j.breakForce).First():
                    new PartJoint{breakForce=pattern.breakForce,breakTorque=pattern.breakTorque,solverIterations=pattern.solverIterations,breakSound=pattern.breakSound};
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

        static Vector3 Numbers(string text)
        {
            var n=text.Split(' ').Select(t=>float.Parse(t,NumberStyles.Float,CultureInfo.InvariantCulture)).ToArray();
            return n.Length==3?new Vector3(n[0],n[1],n[2]):throw new InvalidDataException("MH47 donor: not three numbers: "+text);
        }
        static void Put(Transform root,string node,string at,string way)
        {
            var t=Only(root,node);var p=Numbers(at);
            t.position=root.TransformPoint(Flight.Point(p.x,p.y,p.z));
            if(way=="")return;
            var w=Numbers(way);var forward=new Vector3(w.x,w.z,-w.y);
            t.rotation=root.rotation*Quaternion.LookRotation(forward,Mathf.Abs(forward.normalized.y)>.95f?Vector3.forward:Vector3.up);
        }
        static void Rename(Transform root,Dictionary<string,AeroPart> parts)
        {
            // Two steps: the donor's fuselage_R becomes wall_R while its exhaust becomes the new fuselage_R.
            var moves=Rows(Parts).Select(row=>(t:parts[row[0]].transform,name:row[1])).ToList();
            foreach(var row in Rows(Nodes))moves.Add((Only(root,row[0]),row[1]));
            foreach(var (t,name) in moves)t.name="~"+name;
            foreach(var (t,name) in moves)t.name=name;
            // Runtime code finds nodes by name, so none of the new names may exist twice anywhere on the prefab.
            var count=root.GetComponentsInChildren<Transform>(true).GroupBy(t=>t.name).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var (_,name) in moves)
                if(count[name]!=1)throw new InvalidDataException("MH47 donor: "+count[name]+" transforms named "+name);
        }

        /// <summary>The tree is the table, every joint closes on the carrier, rotors, engines and legs are whole, and no component points at something destroyed.</summary>
        static void Verify(GameObject prefab)
        {
            var root=prefab.transform;
            var parts=prefab.GetComponentsInChildren<UnitPart>(true).ToDictionary(p=>p.name);
            if(parts.Count!=PartCount)throw new InvalidDataException($"MH47 donor: {parts.Count} parts left, {PartCount} expected");
            foreach(var row in Rows(Parts))
            {
                var part=(AeroPart)parts[row[1]];
                float off=Quaternion.Angle(Quaternion.Inverse(root.rotation)*part.transform.rotation,RigFrames.Lean(row[1]));
                if(off>.1f)throw new InvalidDataException($"MH47 donor: {row[1]} rests {off:F2} degrees off");
                if(row[3]=="root")continue;
                // UnitPart.Awake looks at the direct parent only: with a plain node in between the part would become a second root.
                if(part.transform.parent!=parts[row[2]].transform)throw new InvalidDataException("MH47 donor: "+row[1]+" does not hang on "+row[2]);
                bool closed=row[3]=="ramp"?part.Joints.Length==0:part.Joints.Length==1 && part.Joints[0].connectedPart==parts[row[2]];
                if(!closed)throw new InvalidDataException("MH47 donor: the joint of "+row[1]+" does not close on "+row[2]);
            }
            foreach(var end in new[]{"F","A"})Rotor(root,(AeroPart)parts["hub_"+end],prefab);
            var engines=prefab.GetComponentsInChildren<TurbineEngine>(true).Select(e=>e.name).OrderBy(n=>n).ToArray();
            if(!engines.SequenceEqual(new[]{"engine_L","engine_R"}))throw new InvalidDataException("MH47 donor: turbines on "+string.Join(", ",engines));
            var legs=prefab.GetComponentsInChildren<LandingGear>(true).Select(l=>Fields.Get<AeroPart>(l,"attachedPart").name).OrderBy(n=>n,StringComparer.Ordinal).ToArray();
            if(!legs.SequenceEqual(new[]{"sponson_L","sponson_R","tank_L","tank_R"}))throw new InvalidDataException("MH47 donor: landing gear on "+string.Join(", ",legs));
            var tanks=prefab.GetComponentsInChildren<FuelTank>(true).Length;
            if(tanks!=Tanks.Length)throw new InvalidDataException($"MH47 donor: {tanks} fuel tanks, {Tanks.Length} expected");

            var dead=new List<string>();
            foreach(var c in prefab.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if(!c)throw new InvalidDataException("MH47 donor: a component without its script");
                Walk(c,c.GetType(),c.name+"."+c.GetType().Name,dead,0);
            }
            if(dead.Count>0)throw new InvalidDataException("MH47 donor: references to removed objects: "+string.Join(", ",dead));
        }
        // Shaft on the part itself (the game looks for it there), hub under the part, three blades of four segments, one transmission for both.
        static void Rotor(Transform root,AeroPart hub,GameObject prefab)
        {
            var shaft=Need<RotorShaft>(hub.transform);
            var spin=Fields.Get<Transform>(shaft,"hubRotator");
            if(!spin || spin.parent!=hub.transform || Fields.Get<Object>(shaft,"transmission")!=One<Transmission>(prefab))throw new InvalidDataException("MH47 donor: the shaft of "+hub.name+" is not complete");
            var blades=Fields.Get<Array>(shaft,"rotors").Cast<SwashRotor>().ToArray();
            if(blades.Length!=BladeCount || blades.Any(b=>!b || !b.transform.IsChildOf(spin) || Fields.Get<Array>(b,"segments").Length!=SegmentCount))
                throw new InvalidDataException("MH47 donor: "+hub.name+" has not three whole blades");
            if((spin.position-hub.transform.position).magnitude>.001f)throw new InvalidDataException("MH47 donor: the hub of "+hub.name+" does not turn about its part");
            float off=(root.InverseTransformPoint(hub.transform.position)-RigFrames.Row("MH47_Spin_"+hub.name[4]).pivot).magnitude;
            if(off>.001f)throw new InvalidDataException($"MH47 donor: {hub.name} stands {off:F3} m beside its place in the rig");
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
            return all.Length==1?all[0]:throw new InvalidDataException("MH47 donor: "+all.Length+" "+typeof(T).Name+" on the clone, 1 expected");
        }
        static T Need<T>(Transform node) where T:Component=>
            node.TryGetComponent<T>(out var c)?c:throw new InvalidDataException("MH47 donor: no "+typeof(T).Name+" on "+node.name);
        /// <summary>The one transform whose name, and whose parents' names, end with this path.</summary>
        static Transform Only(Transform root,string path)
        {
            var steps=path.Split('/');
            Transform found=null;
            foreach(var t in root.GetComponentsInChildren<Transform>(true))
            {
                var at=t;int i=steps.Length-1;
                while(i>=0 && at && at.name==steps[i]){at=at==root?null:at.parent;i--;}
                if(i<0)found=found?throw new InvalidDataException("MH47 donor: two transforms "+path):t;
            }
            return found?found:throw new InvalidDataException("MH47 donor: no transform "+path);
        }
        static IEnumerable<string[]> Rows(string[,] table)
        {
            for(int i=0;i<table.GetLength(0);i++)
                yield return Enumerable.Range(0,table.GetLength(1)).Select(k=>table[i,k]).ToArray();
        }
    }
}
