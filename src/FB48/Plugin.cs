using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Mirage;
using UnityEngine;
using Object=UnityEngine.Object;

namespace FB48
{
    // Register before native indexing. Only the inactive system graph comes from
    // the installed game. No stock prefab or shared content is written to disk.
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin("local.fb48.skua", "FB-48 Skua", "0.4.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition, Donor;
        internal static WeaponMount RangeTank;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        void Awake()
        {
            Instance=this;
            var h=new Harmony("local.fb48.skua");
            Joints035.Install(h, "FB48");
            HarmonyMethod Patch(string name)=>new HarmonyMethod(typeof(Plugin),name);
            h.Patch(AccessTools.DeclaredMethod(typeof(Encyclopedia),"AfterLoad",Type.EmptyTypes),prefix:Patch(nameof(Register)));
            // Blueprinter registers extra rows later than the native aircraft index.
            // Resolve optional dependencies by name, with no bundled plugin reference.
            var runner=AccessTools.TypeByName("Blueprinter.PatchRunner");
            var apply=runner==null?null:AccessTools.Method(runner,"ApplyAllOps");
            if(apply!=null)
            {
                var catalog=Patch(nameof(AfterContent));
                catalog.after=new[]{"local.armory"};
                catalog.priority=Priority.Last;
                h.Patch(apply,postfix:catalog);
            }
            SkuaMenu.Install(h);
            // Observe the pilot command just before flight assistance transforms it.
            var observer=Patch(nameof(AnimateControls));
            observer.priority=Priority.Last;
            h.Patch(AccessTools.Method(typeof(Aircraft),"FilterInputs"),prefix:observer);
            h.Patch(AccessTools.Method(typeof(Hangar),"Awake"),prefix:Patch(nameof(HangarList)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetComplexPhysics"),postfix:Patch(nameof(Complex)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetSimplePhysics"),postfix:Patch(nameof(Simple)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetFuelLevel"),prefix:Patch(nameof(PrepareFuel)));
            h.Patch(AccessTools.Method(typeof(Unit),"GetPrefabMass"),prefix:Patch(nameof(PrefabMass)));
            h.Patch(AccessTools.Method(typeof(WeaponManager),"SpawnWeapons"),postfix:Patch(nameof(RefreshFit)));
            h.Patch(AccessTools.Method(typeof(LiveryBehaviour),"SetKey"),prefix:Patch(nameof(Livery)));
        }
        static void AfterContent(Encyclopedia __0)
        {
            if(Definition && __0)StoreCatalog.Attach(__0,Definition);
        }
        static void AnimateControls(Aircraft __instance)
        {
            if (Definition && __instance.definition == Definition &&
                __instance.TryGetComponent<PilotControls>(out var visuals))
                visuals.Observe(__instance.GetInputs());
        }
        static void Register(Encyclopedia __instance)
        {
            if(__instance.aircraft.Any(d=>d && d.jsonKey=="FB48"))return;
            GameObject holder=null;
            try
            {
                if(!Definition)
                {
                    var stock=__instance.aircraft.Single(d=>d && d.jsonKey=="Multirole1");
                    const int hash=0x46423438;
                    if(__instance.aircraft.Any(d=>d && d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash==hash)
                        || __instance.weaponMounts.Any(m=>m && m.jsonKey=="FB48_RangeTank"))
                        throw new InvalidDataException("FB48 content key is in use");
                    holder=new GameObject("FB48 Library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab=Instantiate(stock.unitPrefab,holder.transform,false);
                    prefab.name="FB48";
                    prefab.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                    prefab.GetComponent<NetworkIdentity>().PrefabHash=hash;
                    var def=Instantiate(stock);
                    def.name=def.jsonKey="FB48";
                    def.code="FB-48";
                    def.WorkshopTag=def.unitName="FB-48 Skua";
                    def.bogeyName="Skua";
                    def.description="Boscali Defense Force tandem-seat heavy fighter-bomber. Two reheated engines and a broad, fixed wing support long coastal sorties. Four internal positions, four external pairs, selectable shoulder tanks and heavy multi-store configurations.";
                    def.length=21.8f;def.width=17.5f;def.height=6.31f;def.value=118;
                    def.radarSize=.72f;
                    def.unitPrefab=prefab;
                    var ap=def.aircraftParameters=Instantiate(stock.aircraftParameters);
                    ap.name="FB48_Parameters";
                    ap.aircraftName=def.unitName;
                    ap.rankRequired=3;
                    ap.liveries=new List<AircraftParameters.Livery>{
                        new AircraftParameters.Livery{name="BDF Coastal 48",faction=null,assetReference=stock.aircraftParameters.liveries.First().assetReference}
                    };
                    var a=prefab.GetComponent<Aircraft>();
                    ((Unit)a).definition=def;
                    var frame=new Airframe(a);
                    frame.Build(def);
                    frame.panel.Install(ap,holder);
                    if(frame.panel.Icon)def.mapIcon=frame.panel.Icon;
                    RangeTank=Fit.Configure(__instance,holder,a,frame.parts);
                    // Base game options are available even if the optional loader has no operations.
                    StoreCatalog.Attach(__instance,def,true);
                    Donor=stock;Definition=def;
                }
                if(!__instance.weaponMounts.Contains(RangeTank))__instance.weaponMounts.Add(RangeTank);
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("FB48 registered with independent aircraft, native systems and heavy configurations.");
            }
            catch(Exception ex)
            {
                if(holder)Destroy(holder);
                Instance.Logger.LogError("FB48 registration failed: "+ex);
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
