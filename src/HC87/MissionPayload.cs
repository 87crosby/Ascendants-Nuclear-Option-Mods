using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Cysharp.Threading.Tasks;
using NuclearOption.SavedMission;

namespace HC87
{
    // Each hold and its alternative 4 extraction positions are mutually exclusive.
    // Only the Armory owns the weapon assets. All shifts apply to spawned racks.
    internal static class MissionPayload
    {
        static readonly string[] families={"ALMC450","AGM99","GBM500LR","PAB250","DEMOLITION","MATTOCK","HATCHET","CHISEL","GK1500"};
        static readonly string[] labels={"ALM-C450","AGM-99","GBM-500LR","PAB-250","Demolition Bomb","ALM-C400 Mattock","ALM-C410 Hatchet","ALM-C310 Chisel","GPO-1500GK"};
        static readonly string[] lanes={"Centre","Port","Starboard"};
        static readonly float[] offset={0,-8.4f,8.4f};
        static readonly AccessTools.FieldRef<Weapon,Hardpoint> Point=AccessTools.FieldRefAccess<Weapon,Hardpoint>("hardpoint");
        static readonly AccessTools.FieldRef<WeaponStation,int> Next=AccessTools.FieldRefAccess<WeaponStation,int>("weaponIndex");
        static bool Own(Aircraft a)=>a && a.definition && a.definition.jsonKey=="HC87";
        static bool Pallet(WeaponMount m)=>m && m.jsonKey!=null && m.jsonKey.StartsWith("HC74_",StringComparison.Ordinal) && m.jsonKey.Contains("_PalletB");
        static int Slot(int lane,int row)=>3+lane*4+row;
        internal static void Configure(Encyclopedia book, Aircraft a,Dictionary<string,UnitPart> parts)
        {
            var sets=a.weaponManager.hardpointSets.ToList();
            var pylons=AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            for(int lane=0;lane<3;lane++)
            for(int row=0;row<4;row++)
            {
                var owner=parts["HC87"];
                var hold=sets[lane].hardpoints[0];
                var t=new GameObject("HC87_Line_"+lane+"_"+row).transform;
                t.SetParent(owner.transform,false);
                t.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(offset[lane],Fit.Floor,16.5f-row*11)),a.transform.rotation);
                var hp=new Hardpoint{part=owner,transform=t,HardpointIndex=-1,editorCameraPoint=hold.editorCameraPoint,
                    bayDoors=hold.bayDoors,doorOpenDuration=10f,BuiltInWeapons=Array.Empty<Weapon>(),BuiltInTurrets=Array.Empty<Turret>()};
                pylons.SetValue(hp,Array.CreateInstance(pylons.FieldType.GetElementType(),0));
                sets[lane].precludingHardpointSets.Add((byte)Slot(lane,row));
                var set=new HardpointSet{name=lanes[lane]+" rail "+(row+1),precludingHardpointSets=new List<byte>{(byte)lane},
                    weaponOptions=new List<WeaponMount>{null}};
                set.hardpoints.Add(hp);
                sets.Add(set);
            }
            a.weaponManager.hardpointSets=sets.ToArray();
            var ap=a.definition.aircraftParameters;
            foreach(var entry in ap.StandardLoadouts)entry.loadout=Fit.Extend(entry.loadout,sets.Count);
            a.loadout=ap.DefaultPlayerLoadout=ap.StandardLoadouts[0].loadout;
        }

        internal static void AfterContent(Encyclopedia book, AircraftDefinition def)
        {
            var sets=def.unitPrefab.GetComponent<Aircraft>().weaponManager.hardpointSets;
            if(sets.Length!=15||sets[3].weaponOptions.Count>1)return;
            var ap=def.aircraftParameters;
            var rows=ap.StandardLoadouts.ToList();
            void Add(string title,Func<int,int,WeaponMount> pick)
            {
                var slots=new WeaponMount[sets.Length];
                for(int lane=0;lane<3;lane++)
                for(int r=0;r<4;r++)
                {
                    int n=Slot(lane,r);
                    var wm=pick(lane,r);
                    slots[n]=wm;
                    if(wm && !sets[n].weaponOptions.Contains(wm))sets[n].weaponOptions.Add(wm);
                }
                rows.Add(new StandardLoadout{Name=title,FuelRatio=.72f,loadout=Game035.Row(slots)});
            }
            try
            {
                var drone=Wingmen.Register(book,def.unitPrefab.transform.parent);
                Add("Wingmen (12 Q-4D A2A)",(l,r)=>drone[0]);
                Add("Wingmen (12 Q-4D A2G)",(l,r)=>drone[1]);
                // The first station registered is also the AI's initial choice.
                // Give A2A the centre and two aft outer slots. Both forward
                // A2G groups then have clear paths after the first six leave.
                Add("Wingmen (6 A2A + 6 A2G)",(l,r)=>drone[l==0 || r==3 ? 0 : 1]);
            }
            catch(Exception e){Debug.LogError("HC87 wingman registration: "+e);}
            int found=0;
            for(int j=0;j<families.Length;j++)
            {
                var racks=Enumerable.Range(1,4).Select(r=>Encyclopedia.WeaponLookup.TryGetValue("HC74_"+families[j]+"_PalletB"+r,out var wm)?wm:null).ToArray();
                if(racks.Any(x=>!x || !x.prefab || !x.IsAllowed(false)))continue;
                if(racks.Sum(x=>x.mass)>Fit.LaneKg)continue;
                int count=racks.Sum(x=>x.ammo)*3;
                Add("Rapid Dragon - "+labels[j]+" x"+count,(l,r)=>racks[r]); found++;
            }
            ap.StandardLoadouts=rows.ToArray();
            Debug.Log($"HC87 mission fits: {found}/9 Armory families; {rows.Count} presets, {sets.Length} sets.");
        }
        internal static void Install(Harmony h)
        {
            HarmonyMethod M(string name)=>new HarmonyMethod(typeof(MissionPayload),name);
            h.Patch(AccessTools.Method(typeof(Hardpoint),"SpawnMount"),postfix:M(nameof(Center)));
            h.Patch(AccessTools.DeclaredMethod(typeof(WeaponManager),"SalvoFire"),prefix:M(nameof(PalletSalvo)));
            h.Patch(AccessTools.DeclaredMethod(typeof(WeaponStation),"LaunchMount"),prefix:M(nameof(Launch)));
            h.Patch(AccessTools.DeclaredMethod(typeof(MountedMissile),"RailLaunch"),prefix:M(nameof(Intercept)));
        }
        static int Rank(Transform t)
        {
            string[] p=t.name.Split('_');
            return p.Length>=2 && int.TryParse(p[1],out int x) ? x : -1;
        }
        static void Center(Hardpoint __instance,Aircraft aircraft,Loadout.Mount mount,GameObject __result)
        {
            if(!Own(aircraft) || !__result || !Pallet(mount.WeaponMount))return;
            var parent=__instance.transform;
            // B1..B4 have unequal row offsets. Center the aggregate footprint
            // in the 11 m slot, keeping each original round on its cradle.
            float low=float.PositiveInfinity,high=float.NegativeInfinity;
            foreach(var f in __result.GetComponentsInChildren<MeshFilter>(true))
            {
                if(!f.name.StartsWith("cradle_") || !f.sharedMesh)continue;
                var bounds=f.sharedMesh.bounds;
                var t=f.transform;
                low=Mathf.Min(low,parent.InverseTransformPoint(t.TransformPoint(bounds.min)).z);
                high=Mathf.Max(high,parent.InverseTransformPoint(t.TransformPoint(bounds.max)).z);
            }
            if(!float.IsInfinity(low)) __result.transform.localPosition+=Vector3.back*((low+high)*.5f);
            var at=aircraft.transform.InverseTransformPoint(parent.position);
            int lane=at.x<-4?1:at.x>4?2:0;
            foreach(var w in __result.GetComponentsInChildren<MountedMissile>(true))
                w.priority=Rank(w.transform)*10000+lane*1000+w.priority%100;
        }
        [ThreadStatic] static bool dispatch;
        static readonly HashSet<Hardpoint> busy=new HashSet<Hardpoint>();
        // Stock salvo fire presses once per target. A pallet instead shares
        // those targets between its cells and extracts just one module.
        static bool PalletSalvo(WeaponManager __instance,Aircraft ___aircraft,List<Unit> targets,ref UniTask __result)
        {
            if(!Own(___aircraft) || ___aircraft.remoteSim)return true;
            var st=__instance.currentWeaponStation;
            if(st==null || st.Weapons.Count==0 || !(st.Weapons[0] is MountedMissile w) ||
                !Pallet(Point(w)?.mount.WeaponMount))return true;
            st.SalvoInProgress=false;
            st.LaunchMount(___aircraft,targets.FirstOrDefault(),default(GlobalPosition));
            __result=default;
            return false;
        }
        static bool Intercept(MountedMissile __instance,Unit owner,ref UniTask __result)
        {
            if(!dispatch || !(owner is Aircraft a) || !Own(a) || !Pallet(Point(__instance)?.mount.WeaponMount))return true;
            __result=default;
            return false;
        }
        static bool Launch(WeaponStation __instance,Unit owner,Unit target,GlobalPosition aimpoint)
        {
            if(dispatch || !(owner is Aircraft a) || !Own(a) || a.remoteSim)return true;
            var st=__instance; int i=Next(st);
            if(i<0||i>=st.Weapons.Count||!(st.Weapons[i] is MountedMissile first))return true;
            var hp=Point(first);
            if(hp==null||!Pallet(hp.mount.WeaponMount))return true;
            if(!hp.part || hp.part.IsDetached() || !first.IsAttached() || Wingmen.Blocked(a,first))return false;
            var door=hp.GetCargoDoor() as FreightDoor;
            if(!Wingmen.Operable(door))return false;
            var z=a.transform.InverseTransformPoint(first.transform.position).z;
            foreach(var other in a.weaponManager.hardpointSets.SelectMany(s=>s.hardpoints))
            {
                if(other.GetCargoDoor()!=door)continue;
                if(busy.Contains(other))return false;
                if(other==hp || !Pallet(other.mount.WeaponMount))continue;
                if(a.transform.InverseTransformPoint(other.transform.position).z<z-5 && other.transform.GetComponentsInChildren<MountedMissile>().Any(w=>w.ammo>0))return false;
            }
            var cradle=hp.transform.GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name=="cradle_"+Rank(first.transform));
            if(!cradle)return false;
            busy.Add(hp);
            hp.SpringOpenBayDoors();
            var targets=a.weaponManager.GetTargetList().Where(u=>u && !u.disabled).ToArray();
            Plugin.Instance.StartCoroutine(Deploy(a,st,i,hp,door,cradle,targets.Length>1 ? targets : new[]{target},aimpoint));
            return false;
        }

        // One native ammunition debit per cell. The original mount owns all
        // transforms before and after extraction, even if the aircraft is lost.
        static IEnumerator Deploy(Aircraft a,WeaponStation st,int start,Hardpoint hp,FreightDoor door,Transform cradle,Unit[] targets,GlobalPosition aim)
        {
            var saved=new List<(Transform t,Transform parent,Vector3 pos,Quaternion rot)>();
            var rounds=new List<MountedMissile>();
            GameObject module=null;
            bool ownsLane=true;
            try
            {
                for(float wait=0;wait<4 && door && !door.IsOpen();wait+=Time.deltaTime)yield return null;
                if(!a || a.disabled || !Wingmen.Operable(door) || !door.IsOpen() || !cradle || !hp.part || hp.part.IsDetached() || Next(st)!=start)yield break;
                int rank=Rank(cradle);
                module=new GameObject("HC87_Dragon");
                module.transform.SetPositionAndRotation(cradle.position,a.transform.rotation);
                void Move(Transform t){saved.Add((t,t.parent,t.localPosition,t.localRotation));t.SetParent(module.transform,true);}
                dispatch=true;
                try
                {
                    for(int i=start;i<st.Weapons.Count;i++)
                    {
                        if(!(st.Weapons[i] is MountedMissile w) || !w || Point(w)!=hp || Rank(w.transform)!=rank || !w.IsAttached())break;
                        st.LaunchMount(a,targets[rounds.Count%targets.Length],aim);
                        if(Next(st)<=i)break;
                        rounds.Add(w);Move(w.transform);
                    }
                }
                finally{dispatch=false;}
                if(rounds.Count==0)yield break;
                Move(cradle);
                module.transform.SetParent(a.transform,true);
                float speed=0;
                while(module && a && !a.disabled && Wingmen.Operable(door) && door.IsOpen() && module.transform.localPosition.z>-36)
                {
                    hp.SpringOpenBayDoors();
                    speed=Mathf.MoveTowards(speed,15f,Time.deltaTime*8f);
                    module.transform.localPosition+=Vector3.back*speed*Time.deltaTime;
                    yield return null;
                }
                if(!module || !a || a.disabled || module.transform.localPosition.z>-35.8f)yield break;
                busy.Remove(hp);
                ownsLane=false;
                module.transform.SetParent(null,true);
                var pos=module.transform.position.ToGlobalPosition();
                var vel=a.rb.GetPointVelocity(module.transform.position)-a.transform.forward*speed;
                var canopy=Chute(module.transform);
                int released=0;
                float mass=rounds.Sum(w=>w.info.massPerRound)+500f;
                for(float t=0;t<12 && a && module;t+=Time.deltaTime)
                {
                    float dt=Mathf.Min(Time.deltaTime,.06f);
                    var x=pos.ToLocalPosition();
                    float u=Mathf.SmoothStep(0,1,Mathf.Clamp01((t-.35f)/.95f));
                    canopy.localScale=new Vector3(u,u,1f);
                    var rel=vel-a.GetWindVelocity();
                    vel+=dt*(Physics.gravity-.5f*LevelInfo.GetAirDensity(x.GlobalY())*(3+54*u*u)*rel.magnitude*rel/mass);
                    pos+=vel*dt;
                    module.transform.position=pos.ToLocalPosition();
                    if(rel.sqrMagnitude>1)module.transform.rotation=Quaternion.Slerp(module.transform.rotation,Quaternion.LookRotation(rel,Vector3.up),dt*2);
                    if(Physics.Linecast(x,module.transform.position,PhysicsLayers.StaticsMask|PhysicsLayers.ShipsMask))break;
                    if(released<rounds.Count && t>1.48f+released*.155f)
                    {
                        var target=targets[released%targets.Length];
                        var round=rounds[released++];
                        if(!round)continue;
                        var info=round.info;
                        if(a.IsServer && info && info.weaponPrefab)
                        {
                            NetworkSceneSingleton<Spawner>.i.SpawnMissile(info.weaponPrefab,round.transform.position,module.transform.rotation,vel-module.transform.up*2f,target && !target.disabled ? target:null,a);
                            if(a.NetworkHQ)a.NetworkHQ.missionStatsTracker.MunitionCost(a,info.costPerRound);
                        }
                        round.gameObject.SetActive(false);
                        if(released==rounds.Count)Debug.Log($"HC87 Rapid Dragon rank {rank}: released {released} rounds");
                    }
                    yield return null;
                }
            }
            finally
            {
                if(ownsLane)busy.Remove(hp);
                foreach(var x in saved)if(x.t && x.parent)
                {
                    x.t.gameObject.SetActive(false);
                    x.t.SetParent(x.parent,false);
                    x.t.SetLocalPositionAndRotation(x.pos,x.rot);
                }
                if(module)UnityEngine.Object.Destroy(module);
            }
        }
        static Mesh canopyMesh; static Material[] cloth;
        static Transform Chute(Transform body)
        {
            var go=new GameObject("HC87 Drogue");
            go.transform.SetParent(body,false);
            if(!canopyMesh)
            {
                var v=new List<Vector3>();var fabric=new List<int>();var trim=new List<int>();
                void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,bool dark)
                {
                    // Give the inside its own normals so the two faces don't
                    // cancel each other and turn into speckles in sunlight.
                    int i=v.Count;v.AddRange(new[]{a,b,c,d,a,b,c,d});
                    (dark?trim:fabric).AddRange(new[]{i,i+1,i+2,i,i+2,i+3,i+4,i+6,i+5,i+4,i+7,i+6});
                }
                Vector3 At(int j,float t)
                {
                    float phi=j*Mathf.PI/24, r=(.32f+3.46f*Mathf.Cos(t*1.57f))*(j%2==0?.98f:1.02f);
                    return new Vector3(r*Mathf.Cos(phi),1+r*Mathf.Sin(phi),-10-3.3f*Mathf.Sin(t*1.57f));
                }
                for(int j=0;j<48;j++)
                {
                    for(int i=0;i<8;i++)Quad(At(j,i/8f),At(j+1,i/8f),At(j+1,(i+1)/8f),At(j,(i+1)/8f),i==0 || i==7 || j%12<2);
                    if(j%3==0)
                    {
                        foreach(var edge in new[]{Vector3.up*.03f,Vector3.right*.03f})
                            Quad(Vector3.zero,edge,At(j,0)+edge,At(j,0),true);
                    }
                }
                canopyMesh=new Mesh{name="Manta drogue",vertices=v.ToArray(),subMeshCount=2};
                canopyMesh.SetTriangles(fabric,0);canopyMesh.SetTriangles(trim,1);
                canopyMesh.RecalculateNormals();canopyMesh.RecalculateBounds();
                var lit=Shader.Find("Universal Render Pipeline/Lit");
                cloth=new[]{new Material(lit){color=new Color(.47f,.46f,.34f)},
                            new Material(lit){color=new Color(.105f,.14f,.12f)}};
            }
            go.AddComponent<MeshFilter>().sharedMesh=canopyMesh;
            go.AddComponent<MeshRenderer>().sharedMaterials=cloth;
            return go.transform;
        }
    }
}

