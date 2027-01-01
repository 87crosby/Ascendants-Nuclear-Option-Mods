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

namespace B36M
{
    // Register before native indexing. Only the inactive system graph comes from
    // the installed game. No stock prefab or shared content is written to disk.
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin("local.b36m", "B-36M", "0.4.5")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition, Donor;
        internal static Transform LibraryRoot;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        void Awake()
        {
            Instance=this;
            var h=new Harmony("local.b36m");
            Joints035.Install(h, "B36M");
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
            Escape.Hooks(h);
            B36Menu.Install(h);
            Parking.Install(h);
            LargeHangar.Install(h,m=>Debug.LogWarning(m));
            h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.Repair)),postfix:Patch(nameof(AfterRepair)));
            Flight.InstallAiGuard(h);
            h.Patch(AccessTools.DeclaredMethod(typeof(PylonIndicator),"Start"),prefix:Patch(nameof(FitDisplay)));
            // Observe the pilot command just before flight assistance transforms it.
            var observer=Patch(nameof(AnimateControls));
            observer.priority=Priority.Last;
            h.Patch(AccessTools.Method(typeof(Aircraft),"FilterInputs"),prefix:observer);
            h.Patch(AccessTools.Method(typeof(Hangar),"Awake"),prefix:Patch(nameof(HangarList)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetComplexPhysics"),postfix:Patch(nameof(Complex)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetSimplePhysics"),postfix:Patch(nameof(Simple)));
            h.Patch(AccessTools.Method(typeof(Unit),"GetPrefabMass"),prefix:Patch(nameof(PrefabMass)));
            h.Patch(AccessTools.Method(typeof(LiveryBehaviour),"SetKey"),prefix:Patch(nameof(Livery)));
        }
        // The donor HUD's element array can be shorter than the B-36M index
        // range. Keep native artwork and theme handling. An unillustrated
        // slot gets an empty view, as in a stock HUD with no associated glyph.
        static void FitDisplay(PylonIndicator __instance)
        {
            if(!Definition || !GameManager.GetLocalAircraft(out var local) || !local ||
                local.definition!=Definition || !local.weaponManager)return;
            var ids=local.weaponManager.HardpointsIndexes;
            if(ids==null || ids.Count==0)return;
            var old=Fields.Get<Array>(__instance,"pylonElementSets");
            int count=ids.Keys.Max()+1;
            if(old==null || old.Length>=count)return;
            var type=old.GetType().GetElementType();
            var next=Array.CreateInstance(type,count);
            Array.Copy(old,next,old.Length);
            for(int i=old.Length;i<count;i++)
            {
                var view=Activator.CreateInstance(type,true);
                foreach(var name in new[]{"pylonImages","pylonTexts"})
                {
                    var field=AccessTools.Field(type,name);
                    field.SetValue(view,Array.CreateInstance(field.FieldType.GetElementType(),0));
                }
                next.SetValue(view,i);
            }
            Fields.Set(__instance,"pylonElementSets",next);
        }

        // Match the strength of a fully repaired B-36M part to its recovered HP.
        // Only touch live links. Broken joints remain the game's responsibility.
        static void AfterRepair(AeroPart __instance)
        {
            if(!Definition || !__instance.parentUnit || __instance.parentUnit.definition!=Definition ||
                __instance.hitPoints<99.99f || __instance.IsDetached())return;
            Fields.Set(__instance,"wingEffectiveness",1f);
            if(__instance.Joints==null)return;
            foreach(var link in __instance.Joints)
                if(link!=null && link.joint && link.joint.connectedBody)
                {
                    link.joint.breakForce=link.breakForce*10f;
                    link.joint.breakTorque=link.breakTorque*10f;
                }
        }
        static void AfterContent(Encyclopedia __0)
        {
            if(Definition && __0)
            {
                if(LibraryRoot)RackBuilder.BuildWest(__0,LibraryRoot);
                Fit.Armory(__0,Definition);
            }
        }
        static void AnimateControls(Aircraft __instance)
        {
            if (Definition && __instance.definition == Definition &&
                __instance.TryGetComponent<PilotControls>(out var visuals))
                visuals.Observe(__instance.GetInputs());
        }
        static void Register(Encyclopedia __instance)
        {
            if(__instance.aircraft.Any(d=>d && d.jsonKey=="B36M"))return;
            GameObject holder=null;
            try
            {
                if(!Definition)
                {
                    var stock=__instance.aircraft.Single(d=>d && d.jsonKey=="Multirole1");
                    const int hash=0x4233364D;
                    if(__instance.aircraft.Any(d=>d && d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash==hash))
                        throw new InvalidDataException("B36M content key is in use");
                    holder=new GameObject("B36M Library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    LibraryRoot=holder.transform;
                    RackBuilder.BuildStock(__instance,LibraryRoot);
                    var prefab=Instantiate(stock.unitPrefab,holder.transform,false);
                    prefab.name="B36M";
                    prefab.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                    prefab.GetComponent<NetworkIdentity>().PrefabHash=hash;
                    var def=Instantiate(stock);
                    def.name=def.jsonKey="B36M";
                    def.code="B-36M";
                    def.WorkshopTag=def.unitName="B-36M";
                    def.bogeyName="B-36M";
                    def.description="Modernized heavy strategic bomber with six pusher propellers, four jets, a glass flight deck, three internal bomb bays and one pylon under each wing root. Starts from the large hangar of an air base or from a clear paved apron.";
                    def.length=49.41f;def.width=70.104f;def.height=14.26f;def.value=280;
                    def.radarSize=3.4f;
                    def.unitPrefab=prefab;
                    var ap=def.aircraftParameters=Instantiate(stock.aircraftParameters);
                    ap.name="B36M_Parameters";
                    ap.aircraftName=def.unitName;
                    ap.rankRequired=3;
                    ap.liveries=new List<AircraftParameters.Livery>{
                        new AircraftParameters.Livery{name="Peacemaker 036 • High Plains",faction=null,assetReference=stock.aircraftParameters.liveries.First().assetReference}
                    };
                    var a=prefab.GetComponent<Aircraft>();
                    ((Unit)a).definition=def;
                    var frame=new Airframe(a);
                    frame.Build(__instance,def);
                    PropAudio.Install(__instance,a);
                    PropBlur.Install(__instance,a);
                    frame.panel.Install(ap,holder);
                    if(frame.panel.Icon)def.mapIcon=frame.panel.Icon;
                    Fit.Configure(__instance,a,frame.parts);
                    Donor=stock;Definition=def;
                }
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("B36M registered with independent aircraft, native systems and heavy configurations.");
            }
            catch(Exception ex)
            {
                if(holder)Destroy(holder);
                Instance.Logger.LogError("B36M registration failed: "+ex);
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
            // Keep the native large aircraft list available to XL Hangar.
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
