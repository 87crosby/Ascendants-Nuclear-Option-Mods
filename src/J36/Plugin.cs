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

namespace J36
{
    // Register before native indexing. Only the inactive system graph comes from
    // the installed game. No stock prefab or shared content is written to disk.
    [BepInPlugin("local.j36", "J-36", "0.3.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition, Donor;
        internal static void Log(string text)=>Instance.Logger.LogInfo(text);
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        void Awake()
        {
            Instance=this;
            var h=new Harmony("local.j36");
            Joints035.Install(h, "J36");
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
            // Observe the pilot command just before flight assistance transforms it.
            var observer=Patch(nameof(AnimateControls));
            observer.priority=Priority.Last;
            h.Patch(AccessTools.Method(typeof(Aircraft),"FilterInputs"),prefix:observer);
            h.Patch(AccessTools.Method(typeof(Hangar),"Awake"),prefix:Patch(nameof(HangarList)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetComplexPhysics"),postfix:Patch(nameof(Complex)));
            h.Patch(AccessTools.Method(typeof(AeroPart),"ApplyJobFields"),postfix:Patch(nameof(MergedTorque)));
            h.Patch(AccessTools.Method(typeof(UnitPart),"ModifyMass"),postfix:Patch(nameof(MergedMass)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetSimplePhysics"),postfix:Patch(nameof(Simple)));
            h.Patch(AccessTools.Method(typeof(Unit),"GetPrefabMass"),prefix:Patch(nameof(PrefabMass)));
            h.Patch(AccessTools.Method(typeof(WeaponManager),"SpawnWeapons"),postfix:Patch(nameof(RefreshFit)));
            h.Patch(AccessTools.Method(typeof(LiveryBehaviour),"SetKey"),prefix:Patch(nameof(Livery)));
        }
        static void AfterCatalog(Encyclopedia __0)
        {
            if(!Definition)return;
            try { Catalog.Extend(__0,Definition,Instance.Logger); }
            catch(Exception e){ Instance.Logger.LogWarning("Optional J36 catalog: "+e); }
        }
        static void AnimateControls(Aircraft __instance)
        {
            if (Definition && __instance.definition == Definition &&
                __instance.TryGetComponent<CabinControls>(out var visuals))
                visuals.Observe(__instance.GetInputs());
        }
        static void Register(Encyclopedia __instance)
        {
            if(__instance.aircraft.Any(d=>d && d.jsonKey=="J36"))return;
            GameObject holder=null;
            try
            {
                if(!Definition)
                {
                    var stock=__instance.aircraft.Single(d=>d && d.jsonKey=="Multirole1");
                    const int hash=0x4A333601;
                    if(__instance.aircraft.Any(d=>d && d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash==hash))
                        throw new InvalidDataException("J36 content key is in use");
                    holder=new GameObject("J36 Library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab=Instantiate(stock.unitPrefab,holder.transform,false);
                    prefab.name="J36";
                    prefab.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                    prefab.GetComponent<NetworkIdentity>().PrefabHash=hash;
                    var def=Instantiate(stock);
                    def.name=def.jsonKey="J36";
                    def.code="J-36";
                    def.WorkshopTag=def.unitName="J-36";
                    def.bogeyName="J36";
                    def.description="Tailless three-engine heavy fighter with a side-by-side flight deck. The pilot flies from the left seat. Internal carriage only. Armory adds optional configurations.";
                    def.length=24f;def.width=24.6f;def.height=5.0f;def.value=145;
                    def.radarSize=.34f;
                    def.unitPrefab=prefab;
                    var ap=def.aircraftParameters=Instantiate(stock.aircraftParameters);
                    ap.name="J36_Parameters";
                    ap.aircraftName=def.unitName;
                    ap.rankRequired=3;
                    ap.liveries=new List<AircraftParameters.Livery>{
                        new AircraftParameters.Livery{name="Slate 36011",faction=null,assetReference=stock.aircraftParameters.liveries.First().assetReference}
                    };
                    var a=prefab.GetComponent<Aircraft>();
                    ((Unit)a).definition=def;
                    var frame=new Airframe(a);
                    frame.Build(def);
                    frame.panel.Install(ap,holder);
                    if(frame.panel.Icon)def.mapIcon=frame.panel.Icon;
                    Fit.Configure(__instance,a,frame.parts);
                    Donor=stock;Definition=def;
                }
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("J36 registered with independent aircraft, native systems and four baseline configurations.");
            }
            catch(Exception ex)
            {
                if(holder)Destroy(holder);
                Instance.Logger.LogError("J36 registration failed: "+ex);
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
        static void RefreshFit(Aircraft ___aircraft)
        {
            if(Definition && ___aircraft && ___aircraft.definition==Definition)
                ___aircraft.GetComponent<HullContacts>()?.RefreshEquipment();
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
            // Closed fighter shelters intersect both the nose and wing tips.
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
