using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.SavedMission;
using UnityEngine;

namespace HC87
{
    // Three side-by-side decks on one central load path. In 0.35 the native
    // station selects each loaded hold and discharges its rearmost unit first.
    internal static class Fit
    {
        internal const float Floor = -3.1f, Crown = 2.5f, HalfLength = 22f, LaneKg = 144000f;
        static readonly Vector3 Limits = new Vector3(8.2f,5.4f,HalfLength*2);
        static readonly string[] Keys = { "C","L","R" };
        static readonly string[] Captions = { "Centre hold","Port hold","Starboard hold" };
        static readonly float[] Centers = { 0f,-8.4f,8.4f };

        static Transform Node(Transform parent, string name, Aircraft aircraft, Vector3 position)
        {
            var node=new GameObject(name).transform;
            node.gameObject.layer=parent.gameObject.layer;
            node.SetParent(parent,false);
            node.SetPositionAndRotation(aircraft.transform.TransformPoint(position),aircraft.transform.rotation);
            return node;
        }

        // Mesh vertices are authored in the closed position. Give each pair
        // of leaves a local aircraft frame so yawed donor transforms are harmless.
        internal static void Hinges(Aircraft a,Dictionary<string,UnitPart> parts)
        {
            for(int i=0;i<Keys.Length;i++)
            {
                string key=Keys[i];
                var hinge=Node(parts["tail"].transform,"HC87_Hinge_"+key,a,new Vector3(Centers[i],Floor,-HalfLength));
                var deck=Node(hinge,"HC87_Deck_"+key,a,new Vector3(Centers[i],Floor,-HalfLength));
                var lid=Node(hinge,"HC87_Lid_"+key,a,new Vector3(Centers[i],Crown,-HalfLength));
                var door=deck.gameObject.AddComponent<FreightDoor>();
                door.lid=lid;
                door.aircraft=a;
            }
        }

        internal static void RampColliders(Aircraft a,Dictionary<string,UnitPart> parts)
        {
            var carrier=parts["tail"];
            var surface=carrier.GetComponents<Collider>().First(c=>c.enabled&&!c.isTrigger).sharedMaterial;
            var contacts=a.GetComponent<HullContacts>();
            var shapes=contacts.shapes.ToList();
            var owners=contacts.owners.ToList();
            void Leaf(Transform pivot,float sign)
            {
                var node=new GameObject("HC87_RampSurface").transform;
                node.gameObject.layer=carrier.gameObject.layer;
                node.SetParent(pivot,false);
                node.localRotation=Quaternion.AngleAxis(sign*FreightDoor.Pitch,Vector3.right);
                var box=node.gameObject.AddComponent<BoxCollider>();
                // Inner face exactly on the roller plane, with a 0.16 m
                // clearance from the tapered toe to avoid runway contact.
                box.size=new Vector3(8.24f,.094f,FreightDoor.Reach-.18f);
                box.center=new Vector3(0,-sign*.047f,-.02f-box.size.z*.5f);
                box.sharedMaterial=surface;
                shapes.Add(box);
                owners.Add(carrier);
            }
            foreach(var door in carrier.GetComponentsInChildren<FreightDoor>(true))
            {
                Leaf(door.transform,1f);
                Leaf(door.lid,-1f);
            }
            contacts.shapes=shapes.ToArray();
            contacts.owners=owners.ToArray();
        }

        internal static void Configure(Encyclopedia book,Aircraft a,Dictionary<string,UnitPart> parts)
        {
            var blank=AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            var mount=book.weaponMounts.Single(w=>w && w.jsonKey=="UnitCargo" && w.Cargo);
            var sets=new HardpointSet[Keys.Length];
            for(int i=0;i<Keys.Length;i++)
            {
                var key=Keys[i];
                var owner=parts["HC87"];
                var location=new Vector3(Centers[i],Floor,0);
                var at=Node(owner.transform,"HC87_Station_"+key,a,location);
                var camera=Node(owner.transform,"HC87_Editor_"+key,a,new Vector3(Centers[i],2.13f,-21.75f));
                camera.rotation=a.transform.rotation*Quaternion.Euler(12f,0,0);
                var door=parts["tail"].transform.Find("HC87_Hinge_"+key+"/HC87_Deck_"+key).GetComponent<FreightDoor>();
                var hardpoint=new Hardpoint
                {
                    part=owner,transform=at,HardpointIndex=i,editorCameraPoint=camera,
                    bayDoors=new BayDoor[]{door},doorOpenDuration=10f,
                    BuiltInWeapons=Array.Empty<Weapon>(),BuiltInTurrets=Array.Empty<Turret>()
                };
                blank.SetValue(hardpoint,Array.CreateInstance(blank.FieldType.GetElementType(),0));
                var set=sets[i]=new HardpointSet
                {
                    name=Captions[i],dimensions=Limits,massLimit=LaneKg,
                    precludingHardpointSets=new List<byte>(),weaponOptions=new List<WeaponMount>{null,mount}
                };
                set.hardpoints.Add(hardpoint);
            }
            a.weaponManager.hardpointSets=sets;
            var parameters=a.definition.aircraftParameters;
            // Register() precedes Encyclopedia.AfterLoad. At this point the static
            // lookup is empty and UnitDefinition.mass has not yet been refreshed.
            // Bind actual definitions directly, including the serialized half of
            // the loadout used by previews and cloned aircraft.
            var units=book.otherUnits.Concat<UnitDefinition>(book.vehicles).Where(u=>u).ToList();
            var rows=new List<StandardLoadout>();
            void Manifest(string title,float fuel,int repeats,params string[] keys)
            {
                var pack=new RectPacker(Limits.x,Limits.z);
                var load=new List<UnitDefinition>();
                float kg=0f;
                for(int n=0;n<repeats;n++)
                    foreach(string key in keys)
                    {
                        var u=units.FirstOrDefault(d=>d.jsonKey==key);
                        if(!u || !u.unitPrefab || !u.IsAllowed(false))
                        {
                            Debug.LogWarning("HC87 missing cargo "+key+"; omitted "+title);
                            return;
                        }
                        float one=u.unitPrefab.GetComponent<Unit>().GetPrefabMass();
                        if(one<=0f || kg+one>LaneKg || u.height>Limits.y || !pack.Insert(u.width,u.length).HasValue)
                        {
                            Debug.LogWarning($"HC87 {title} excluded at {key}, lane {kg+one} kg");
                            return;
                        }
                        load.Add(u);
                        kg+=one;
                    }
                var recipe=new Loadout();
                var inspector=Fields.Get<List<Loadout.InspectorMount>>(recipe,"_mounts");
                foreach(var lane in Keys)
                    inspector.Add(new Loadout.InspectorMount
                    {
                        WeaponMount=load.Count==0?null:mount,
                        CargoLoad=new Loadout.InspectorCargoLoad { Units=new List<UnitDefinition>(load) }
                    });
                rows.Add(new StandardLoadout{Name=title,FuelRatio=fuel,loadout=recipe});
                Debug.Log($"HC87 load {title} | {load.Count*Keys.Length} units | {kg*Keys.Length:F0} kg");
            }
            Manifest("Relief (3 fuel)",.68f,1,"FuelContainer3");
            Manifest("Heavy engineering (18 CEV)",.50f,6,"HLT-E");
            Manifest("Bulk munitions (42)",.55f,14,"MunitionsContainer1");
            Manifest("Fuel convoy (480,000 L)",.58f,16,"FuelContainer3");
            Manifest("Mechanized (21 AFV6)",.55f,1,"6x6_1_APC","6x6_1_AA","6x6_1_AT","6x6_1_IFV","6x6_1_APC","6x6_1_IFV","6x6_1_APC");
            Manifest("Armor (6 Spearheads)",.50f,2,"MBT1");
            Manifest("Ferry",1f,0);
            Manifest("Bulk fuel (549,000 L)",.50f,1,
                Enumerable.Repeat("FuelContainer2",30).Concat(Enumerable.Repeat("FuelContainer1",2)).ToArray());
            parameters.StandardLoadouts=rows.ToArray();
            parameters.DefaultPlayerLoadout=rows[0].loadout;
            parameters.DefaultFuelLevel=rows[0].FuelRatio;
            a.loadout=rows[0].loadout;
            MissionPayload.Configure(book,a,parts);
        }

        // Preserve all cargo as well as empty stations in the prefab's serialized
        // loadouts before the game's global unit lookup has been populated.
        internal static Loadout Extend(Loadout source,int count)
        {
            var result=new Loadout();
            var dst=Fields.Get<List<Loadout.InspectorMount>>(result,"_mounts");
            if(source!=null)
            {
                dst.AddRange(Fields.Get<List<Loadout.InspectorMount>>(source,"_mounts"));
                if(dst.Count!=source.mounts.Count)
                    throw new InvalidOperationException("HC87 extended load must have inspector mounts");
            }
            if(dst.Count>count)throw new ArgumentOutOfRangeException(nameof(count));
            while(dst.Count<count)dst.Add(default);
            return result;
        }

        internal static void Armory(Encyclopedia book,AircraftDefinition def) => MissionPayload.AfterContent(book,def);
    }

    // Native UnitCargo calls the BayDoor interface, which gates release on
    // IsOpen. The deck and roof move as a pair on the breakable tail section.
    public sealed class FreightDoor : BayDoor
    {
        internal const float Pitch=19.290046f, Reach=8.475848f; // rise 2.8 m, run 8 m
        public Transform lid;
        public Aircraft aircraft;
        float slope;
        protected override void Awake() { enabled=false; }

        public override void OpenDoor(float duration)
        {
            openTimer=Mathf.Max(openTimer,duration);
            enabled=true;
        }
        public override bool IsOpen() => openAmount>=.999f;

        public override void SetOpenInstant(bool open)
        {
            openTimer=0;
            enabled=false;
            openAmount=open?1f:0f;
            slope=DeploymentAngle();
            Pose();
        }

        // The floor is two metres above the apron. Sample both ramp corners
        // to accommodate gear compression without using the ramp as a jack.
        float DeploymentAngle()
        {
            if(!aircraft || !aircraft.networked || aircraft.radarAlt>5 || aircraft.speed>18)return -2f;
            float room=2.15f;
            var datum=transform.parent;
            for(int i=-1;i<=1;i++)
            {
                var probe=datum.TransformPoint(new Vector3(i*4.15f,0,-8.27f));
                if(Physics.Raycast(probe,-datum.up,out var hit,5f,PhysicsLayers.StaticsMask|PhysicsLayers.ShipsMask,QueryTriggerInteraction.Ignore))
                    room=Mathf.Min(room,hit.distance);
            }
            return -Mathf.Asin(Mathf.Clamp((room-.16f)/Reach,0,.26f))*Mathf.Rad2Deg;
        }

        void Pose()
        {
            float t=Mathf.SmoothStep(0,1,openAmount);
            transform.localRotation=Quaternion.AngleAxis((slope-Pitch)*t,Vector3.right);
            if(lid)lid.localRotation=Quaternion.AngleAxis((Pitch+10f)*t,Vector3.right);
        }

        protected override void FixedUpdate()
        {
            float dt=Time.fixedDeltaTime;
            openTimer-=dt;
            float target=DeploymentAngle();
            slope=openAmount<=0?target:Mathf.MoveTowards(slope,target,20f*dt);
            openAmount=Mathf.MoveTowards(openAmount,openTimer>0?1f:0f,dt*.62f);
            Pose();
            if(openAmount<=0)enabled=false;
        }
    }
}
