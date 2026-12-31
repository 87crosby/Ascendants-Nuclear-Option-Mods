using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using NuclearOption.Jobs;
using Mirage;
using UnityEngine;
using Object=UnityEngine.Object;

namespace FB62
{
    // Register before native indexing. Only the inactive system graph comes from
    // the installed game. No stock prefab or shared content is written to disk.
    [BepInPlugin("local.fb62.caracal", "FB-62 Caracal", "0.3.1")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition, Donor;
        internal static WeaponMount RangeTank;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        void Awake()
        {
            Instance=this;
            var h=new Harmony("local.fb62.caracal");
            Joints035.Install(h, "FB62");
            HarmonyMethod Patch(string name)=>new HarmonyMethod(typeof(Plugin),name);
            h.Patch(AccessTools.DeclaredMethod(typeof(Encyclopedia),"AfterLoad",Type.EmptyTypes),prefix:Patch(nameof(Register)));
            var runner=AccessTools.TypeByName("Blueprinter.PatchRunner");
            var apply=runner==null?null:AccessTools.Method(runner,"ApplyAllOps");
            if(apply!=null)
            {
                var catalog=Patch(nameof(AfterCatalog));
                catalog.priority=Priority.Last;
                catalog.after=new[]{"local.armory"};
                h.Patch(apply,postfix:catalog);
            }
            h.Patch(AccessTools.Method(typeof(BulletSim),"AddBullet"),prefix:Patch(nameof(AlignEffects)));
            // Observe the pilot command just before flight assistance transforms it.
            var observer=Patch(nameof(AnimateControls));
            observer.priority=Priority.Last;
            h.Patch(AccessTools.Method(typeof(Aircraft),"FilterInputs"),prefix:observer);
            h.Patch(AccessTools.Method(typeof(Hangar),"Awake"),prefix:Patch(nameof(HangarList)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetComplexPhysics"),postfix:Patch(nameof(Complex)));
            h.Patch(AccessTools.Method(typeof(AeroPart),"ApplyJobFields"),postfix:Patch(nameof(MergedTorque)));
            h.Patch(AccessTools.Method(typeof(UnitPart),"ModifyMass"),postfix:Patch(nameof(MergedMass)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetSimplePhysics"),postfix:Patch(nameof(Simple)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetFuelLevel"),prefix:Patch(nameof(PrepareFuel)));
            h.Patch(AccessTools.Method(typeof(Unit),"GetPrefabMass"),prefix:Patch(nameof(PrefabMass)));
            h.Patch(AccessTools.Method(typeof(WeaponManager),"SpawnWeapons"),postfix:Patch(nameof(RefreshFit)));
            h.Patch(AccessTools.Method(typeof(LiveryBehaviour),"SetKey"),prefix:Patch(nameof(Livery)));
        }
        // Complex physics reparents individual sections. Use the simulator's
        // aircraft reference, never the visual effect's current parent chain.
        // Pass a private transform only for this event. Keep stock damage and
        // every original collider and particle transform intact.
        static void AlignEffects(Unit ___owner,ref Transform __0)
        {
            if(!Definition || !___owner || ___owner.definition!=Definition || !__0)return;
            var fit=___owner.GetComponent<Fit>();
            if(!fit)return;
            if(!fit.effectAnchor)
            {
                fit.effectAnchor=new GameObject("FB62_EventOrigin").transform;
                fit.effectAnchor.SetParent(___owner.transform,false);
            }
            var pose=___owner.rb;
            var root=___owner.transform;
            var rotation=pose?pose.rotation:root.rotation;
            var position=pose?pose.position:root.position;
            var anchor=fit.effectAnchor;
            anchor.SetPositionAndRotation(position+rotation*new Vector3(-1.72f,-.34f,13.96f),__0.rotation);
            if(Environment.GetEnvironmentVariable("FB62_QA_OUT")!=null)
                Instance.Logger.LogInfo($"Caracal physics marker {__0.name} {root.InverseTransformPoint(__0.position):F2} -> {root.InverseTransformPoint(anchor.position):F2}");
            __0=anchor;
        }
        static void AfterCatalog(Encyclopedia __0)
        {
            if(!Definition)return;
            try { Catalog.Extend(__0,Definition,Instance.Logger); }
            catch(Exception e){ Instance.Logger.LogWarning("Optional Caracal catalog: "+e); }
        }
        static void AnimateControls(Aircraft __instance)
        {
            if (Definition && __instance.definition == Definition &&
                __instance.TryGetComponent<CabinControls>(out var visuals))
                visuals.Observe(__instance.GetInputs());
        }
        static void Register(Encyclopedia __instance)
        {
            if(__instance.aircraft.Any(d=>d && d.jsonKey=="FB62"))return;
            GameObject holder=null;
            try
            {
                if(!Definition)
                {
                    var stock=__instance.aircraft.Single(d=>d && d.jsonKey=="Multirole1");
                    const int hash=0x46423632;
                    if(__instance.aircraft.Any(d=>d && d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash==hash)
                        || __instance.weaponMounts.Any(m=>m && m.jsonKey=="FB62_RangeTank"))
                        throw new InvalidDataException("FB62 content key is in use");
                    holder=new GameObject("FB62 Library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab=Instantiate(stock.unitPrefab,holder.transform,false);
                    prefab.name="FB62";
                    prefab.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                    prefab.GetComponent<NetworkIdentity>().PrefabHash=hash;
                    var def=Instantiate(stock);
                    def.name=def.jsonKey="FB62";
                    def.code="FB-62";
                    def.WorkshopTag=def.unitName="FB-62 Caracal";
                    def.bogeyName="Caracal";
                    def.description="PALA heavy fighter-bomber. Two crew sit side by side ahead of a broad delta wing. Select Fighter for a lighter fit or Long Range for paired auxiliary tanks.";
                    def.length=23.0f;def.width=21.2f;def.height=7.0f;def.value=118;
                    def.radarSize=.72f;
                    def.unitPrefab=prefab;
                    var ap=def.aircraftParameters=Instantiate(stock.aircraftParameters);
                    ap.name="FB62_Parameters";
                    ap.aircraftName=def.unitName;
                    ap.rankRequired=3;
                    ap.liveries=new List<AircraftParameters.Livery>{
                        new AircraftParameters.Livery{name="PALA Sandstone 62",faction=null,assetReference=stock.aircraftParameters.liveries.First().assetReference}
                    };
                    var a=prefab.GetComponent<Aircraft>();
                    ((Unit)a).definition=def;
                    var frame=new Airframe(a);
                    frame.Build(def);
                    frame.panel.Install(ap,holder);
                    if(frame.panel.Icon)def.mapIcon=frame.panel.Icon;
                    RangeTank=Fit.Configure(__instance,holder,a,frame.parts);
                    Donor=stock;Definition=def;
                }
                if(!__instance.weaponMounts.Contains(RangeTank))__instance.weaponMounts.Add(RangeTank);
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("FB62 registered with independent aircraft, native systems and five baseline configurations.");
            }
            catch(Exception ex)
            {
                if(holder)Destroy(holder);
                Instance.Logger.LogError("FB62 registration failed: "+ex);
            }
        }
        static bool Livery(LiveryBehaviour __instance,LiveryKey key)
        {
            if(!Definition)return true;
            var ac=Fields.Get<Aircraft>(__instance,"aircraft");
            if(!ac || ac.definition!=Definition)return true;
            Fields.Set(__instance,"key",key);
            Fields.Set(__instance,"hasLoaded",true);
            return false;
        }
        static void PrepareFuel(Aircraft __instance)
        {
            // InitializeUnit fills cells before WeaponManager builds the visuals.
            // Read the already selected configuration at the native fill entry.
            if(!Definition || __instance.definition!=Definition)return;
            var chosen=__instance.loadout?.Weapons();
            __instance.GetComponent<Fit>()?.Capacity(chosen!=null && chosen.Count>1 && chosen[1]==RangeTank);
        }
        static void RefreshFit(Aircraft ___aircraft)
        {
            if(Definition && ___aircraft && ___aircraft.definition==Definition)
                ___aircraft.GetComponent<Fit>()?.Apply();
        }
        // In detailed simulation the joints transmit the torque of each force
        // about the aircraft CG. In merged simulation every part shares one body.
        // The job already handles the offset from the section CG to its lift point.
        // Restore only the missing section-to-aircraft lever, once per native force.
        static void MergedTorque(AeroPart __instance,PtrAllocation<AeroPartFields> ___JobFields)
        {
            if(!(__instance.parentUnit is Aircraft a) || !a.simplePhysics || !Definition ||
                a.definition!=Definition || !___JobFields.IsCreated || !a.rb || a.rb.isKinematic ||
                __instance.rb!=a.rb || __instance.IsDetached())return;
            ref var job=ref ___JobFields.Ref();
            if((int)job.hasForce==0)return;
            Vector3 arm=__instance.transform.position-a.rb.worldCenterOfMass;
            a.rb.AddTorque(Vector3.Cross(arm,job.force));
        }
        // ModifyMass stores the updated part mass on its Rigidbody. In distant
        // simulation that body is shared, so restore the total before integration.
        static void MergedMass(UnitPart __instance)
        {
            if (__instance.parentUnit is Aircraft a && a.simplePhysics && Definition &&
                a.definition==Definition && a.rb && __instance.rb==a.rb && !__instance.IsDetached())
                Flight.ApplyMass(a);
        }
        static void Simple(Aircraft __instance)
        {
            if(Definition && __instance && __instance.definition==Definition)Flight.ApplyMass(__instance);
        }
        static void Complex(Aircraft __instance)
        {
            if(!Definition || !__instance || __instance.definition!=Definition)return;
            Flight.ApplyMass(__instance); __instance.GetComponent<HullContacts>()?.Bind();
        }
        static bool PrefabMass(Unit __instance,ref float __result)
        {
            if(!Definition || __instance.gameObject!=Definition.unitPrefab)return true;
            __result=__instance.GetComponentsInChildren<UnitPart>(true).Sum(p=>p.GetMass());
            return false;
        }
        static void HangarList(Hangar __instance,ref AircraftDefinition[] ___availableAircraft)
        {
            // Closed fighter shelters intersect both the nose and fin tips.
            // Use only medium and larger airframe bays, never widen a shelter.
            if(__instance.name.StartsWith("shelter",StringComparison.OrdinalIgnoreCase))return;
            if(Definition && ___availableAircraft!=null && !___availableAircraft.Contains(Definition) &&
                ___availableAircraft.Any(x=>x && (x.jsonKey=="FastBomber1" || x.jsonKey=="Darkreach")))
                ___availableAircraft=___availableAircraft.Concat(new[]{Definition}).ToArray();
        }
    }
    internal static class Fields
    {
        internal static T Get<T>(object obj,string name)=>(T)Field(obj,name).GetValue(obj);
        internal static void Set(object obj,string name,object value)=>Field(obj,name).SetValue(obj,value);
        static FieldInfo Field(object obj,string name)=>AccessTools.Field(obj.GetType(),name)??throw new MissingFieldException(obj.GetType().Name,name);
    }
}
