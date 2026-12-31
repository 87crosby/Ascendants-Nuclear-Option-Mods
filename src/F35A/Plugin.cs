using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Mirage;
using NuclearOption.Jobs;
using UnityEngine;
using Object=UnityEngine.Object;

namespace F35A
{
    // Register before native indexing. Only the inactive system graph comes from
    // the installed game. No stock prefab or shared content is written to disk.
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin("local.f35a", "F-35A Lightning II", "0.2.3")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition, Stock;      // Stock = the donor definition (Donor.Key)
        internal static GameObject Holder;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        void Awake()
        {
            Instance=this;
            Log.source=Logger;
            var h=new Harmony("local.f35a");
            Joints035.Install(h, "F35A");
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
            F35AMenu.Install(h);
            h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.Repair)),postfix:Patch(nameof(AfterRepair)));
            Flight.InstallAiGuard(h);
            // Observe the pilot command just before flight assistance transforms it.
            var observer=Patch(nameof(AnimateControls));
            observer.priority=Priority.Last;
            h.Patch(AccessTools.Method(typeof(Aircraft),"FilterInputs"),prefix:observer);
            h.Patch(AccessTools.Method(typeof(Hangar),"Awake"),prefix:Patch(nameof(HangarList)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetComplexPhysics"),postfix:Patch(nameof(Complex)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetSimplePhysics"),postfix:Patch(nameof(Simple)));
            // One body for all sections: see Flight.MergedBody.
            h.Patch(AccessTools.DeclaredMethod(typeof(UnitPart),nameof(UnitPart.ModifyMass)),postfix:Patch(nameof(MergedMass)));
            h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.MergeWithParent)),prefix:Patch(nameof(StillAttached)));
            h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.CreateJoints)),prefix:Patch(nameof(StillAttached)));
            h.Patch(AccessTools.Method(typeof(Unit),"GetPrefabMass"),prefix:Patch(nameof(PrefabMass)));
            h.Patch(AccessTools.Method(typeof(LiveryBehaviour),"SetKey"),prefix:Patch(nameof(Livery)));
        }
        // Match the strength of a fully repaired F-35A part to its recovered HP.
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
            if(!Definition || !__0)return;
            try
            {
                PayloadBuilder.RegisterArmory(__0,Holder);
                Fit.Armory(__0,Definition);
            }
            catch(Exception ex)
            {
                // The stock loads are complete at this point. An error here must not stop the content of other mods.
                Log.Error("the Armory loads are incomplete",ex);
            }
        }
        static void AnimateControls(Aircraft __instance)
        {
            if (!Definition || __instance.definition != Definition) return;
            var inputs = __instance.GetInputs();
            // The duct lever of the donor. Nothing here uses it, but above .3 it gives an engine with a damaged inlet its reheat
            // back (Turbojet.cs:312), and the AI flies with 1.
            inputs.customAxis1 = 0f;
            if (__instance.TryGetComponent<PilotControls>(out var visuals)) visuals.Observe(inputs);
        }
        static void Register(Encyclopedia __instance)
        {
            if(__instance.aircraft.Any(d=>d && d.jsonKey=="F35A"))return;
            GameObject holder=null;
            try
            {
                if(!Definition)
                {
                    var stock=__instance.aircraft.Single(d=>d && d.jsonKey==Donor.Key);
                    const int hash=0x46333541;
                    if(__instance.aircraft.Any(d=>d && d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash==hash))
                        throw new InvalidDataException("F35A content key is in use");
                    holder=new GameObject("F35A Library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab=Instantiate(stock.unitPrefab,holder.transform,false);
                    Donor.Prepare(prefab);                                  // part names and carriers of the contract, VTOL parts removed
                    prefab.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                    prefab.GetComponent<NetworkIdentity>().PrefabHash=hash;
                    var def=Instantiate(stock);
                    def.name=def.jsonKey="F35A";
                    def.code="F-35A";
                    def.WorkshopTag=def.unitName="F-35A Lightning II";
                    def.bogeyName="F-35A";
                    def.description="Single-seat stealth multirole fighter. One F135 engine with reheat, two internal weapon bays, a 25 mm cannon in the left shoulder and six wing stations. Stores under the wing raise the radar signature and the drag. Uses fighter shelters and paved strips.";
                    def.length=15.67f;def.width=10.67f;def.height=4.38f;
                    def.value=90;                                   // SmallFighter1 90, KR-67 126, FS-12 65: price of the donor
                    def.radarSize=.0012f;                           // SmallFighter1 .001, KR-67 .0015
                    def.unitPrefab=prefab;
                    var ap=def.aircraftParameters=Instantiate(stock.aircraftParameters);
                    ap.name="F35A_Parameters";
                    ap.aircraftName=def.unitName;
                    Donor.Parameters(ap,__instance);
                    ap.rankRequired=3;                              // SmallFighter1 and Fighter1
                    ap.liveries=new List<AircraftParameters.Livery>{
                        new AircraftParameters.Livery{name="Have Glass grey",faction=null,assetReference=stock.aircraftParameters.liveries.First().assetReference}
                    };
                    var a=prefab.GetComponent<Aircraft>();
                    ((Unit)a).definition=def;
                    var frame=new Airframe(a);
                    frame.Build(def);
                    frame.panel.Install(ap,holder);
                    if(frame.panel.Icon)def.mapIcon=frame.panel.Icon;
                    Holder=holder;
                    PayloadBuilder.RegisterStock(__instance,holder);
                    Fit.Configure(__instance,a,frame.parts);
                    Stock=stock;Definition=def;
                }
                __instance.aircraft.Add(Definition);
                Log.Info("F-35A registered: one engine, one seat, two bays.");
            }
            catch(Exception ex)
            {
                // No mount of ours may stay in the shared list once its prefab is gone.
                __instance.weaponMounts.RemoveAll(m=>m && m.jsonKey!=null && m.jsonKey.StartsWith("F35A_",StringComparison.Ordinal));
                if(holder)Destroy(holder);
                Holder=null;
                Log.Error("registration failed",ex);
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
        // ModifyMass writes the mass of the one section onto the common body.
        static void MergedMass(UnitPart __instance)
        {
            var one=Flight.MergedBody.Of(__instance);
            if(one is object)one.Refresh();
        }
        // A section on a torn-off wing would come back into the common body, and a torn-off section would be linked to the hub
        // again, wherever it is by then.
        static bool StillAttached(AeroPart __instance)=>
            !__instance.IsDetached() || !Definition || !__instance.parentUnit || __instance.parentUnit.definition!=Definition;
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
            // Every shelter, medium and large hangar lists both fighters. Ships list only one of them, so none gets the F-35A.
            if(!Definition || ___availableAircraft==null || ___availableAircraft.Contains(Definition))return;
            bool Has(AircraftDefinition[] list,string key)=>list.Any(x=>x && x.jsonKey==key);
            if(Has(___availableAircraft,"SmallFighter1") && Has(___availableAircraft,"Multirole1"))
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
