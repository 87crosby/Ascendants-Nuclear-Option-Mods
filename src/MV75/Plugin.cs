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

namespace MV75
{
    // Register before native indexing. Only the inactive system graph comes from
    // the installed game. No stock prefab or shared content is written to disk.
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin("local.mv75", "MV-75 Cheyenne II", "0.1.4")]
    public sealed class Plugin : BaseUnityPlugin
    {
        const int PrefabHash=0x4D563735;                            // "MV75"
        internal static Plugin Instance;
        internal static AircraftDefinition Definition, Stock;      // Stock = the donor definition (Donor.Key)
        internal static GameObject Holder;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        void Awake()
        {
            Instance=this;
            Log.source=Logger;
            var h=new Harmony("local.mv75");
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
            MV75Menu.Install(h);
            h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.Repair)),postfix:Patch(nameof(AfterRepair)));
            Flight.InstallAiGuard(h);
            // Observe the pilot command just before flight assistance transforms it.
            var observer=Patch(nameof(AnimateControls));
            observer.priority=Priority.Last;
            h.Patch(AccessTools.Method(typeof(Aircraft),"FilterInputs"),prefix:observer);
            h.Patch(AccessTools.Method(typeof(Hangar),"Awake"),prefix:Patch(nameof(HangarList)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetComplexPhysics"),postfix:Patch(nameof(Complex)));
            // All sections in one body (SetSimplePhysics): since game 0.35 the game itself gives that body mass, centre, inertia, the airspeed of each
            // section and the lever arm of each force, and leaves lost sections out. Nothing of ours may be added to it.
            h.Patch(AccessTools.Method(typeof(Unit),"GetPrefabMass"),prefix:Patch(nameof(PrefabMass)));
            h.Patch(AccessTools.Method(typeof(LiveryBehaviour),"SetKey"),prefix:Patch(nameof(Livery)));
        }
        // Match the strength of a fully repaired MV-75 part to its recovered HP.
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
        static bool HasArmory=>BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("local.armory");
        static void AfterContent(Encyclopedia __0)
        {
            if(!Definition || !__0 || !HasArmory)return;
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
            // customAxis1 is the pylon tilt of the native TiltWingController: 0 aft limit, 1 cruise. It is only read here.
            if (__instance.TryGetComponent<PilotControls>(out var visuals)) visuals.Observe(__instance.GetInputs());
        }
        static void Register(Encyclopedia __instance)
        {
            if(__instance.aircraft.Any(d=>d && d.jsonKey=="MV75"))return;
            GameObject holder=null;
            try
            {
                if(!Definition)
                {
                    var stock=__instance.aircraft.Single(d=>d && d.jsonKey==Donor.Key);
                    if(__instance.aircraft.Any(d=>d && d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash==Plugin.PrefabHash))
                        throw new InvalidDataException("MV75 content key is in use");
                    holder=new GameObject("MV75 Library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab=Instantiate(stock.unitPrefab,holder.transform,false);
                    Donor.Prepare(prefab);                                  // part names, places and carriers of the contract
                    prefab.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                    prefab.GetComponent<NetworkIdentity>().PrefabHash=PrefabHash;
                    var def=Instantiate(stock);
                    def.name=def.jsonKey="MV75";
                    def.code="MV-75";
                    def.WorkshopTag=def.unitName="MV-75 Cheyenne II";
                    def.bogeyName="MV-75";
                    def.description="Tiltrotor assault transport. Two 5.2 MW turboshaft engines stay level at the wing tips while the rotors tilt from hover to cruise at 280 knots. Two pilots, two crew chiefs and fourteen troops, or 4.5 tons on the hook. Removable stub wings carry missiles and rockets. Lands on helicopter pads.";
                    def.length=15.6f;def.width=24.93f;def.height=6.33f;     // rotors up: tilt axis 1.93 + 2.68 to the spinner tip + 1.72 to the ground; span over the discs
                    def.value=60;                                   // UH-90 class helicopter 29.5, SAH-46 31, VL-49 118
                    def.radarSize=.06f;                             // the two helicopters .02 and .03, VL-49 3
                    def.captureCapacity=8;                          // squads: helicopters 2, VL-49 20
                    def.visibleRange=3300;                          // helicopters 2000 and 3000, VL-49 4500
                    def.typeIdentity=stock.typeIdentity;def.roleIdentity=stock.roleIdentity;
                    def.unitPrefab=prefab;
                    var ap=def.aircraftParameters=Instantiate(stock.aircraftParameters);
                    ap.name="MV75_Parameters";
                    ap.aircraftName=def.unitName;
                    Donor.Parameters(ap,__instance);
                    HeadUp(ap,holder);
                    ap.rankRequired=2;                              // VL-49
                    ap.liveries=new List<AircraftParameters.Livery>{
                        new AircraftParameters.Livery{name="Army green",faction=null,assetReference=stock.aircraftParameters.liveries.First().assetReference}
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
                Log.Info("MV-75 registered: two engines, two tilting rotors, crew of four."+(HasArmory?"":" The Armory is not installed: stock weapons only."));
            }
            catch(Exception ex)
            {
                // No mount of ours may stay in the shared list once its prefab is gone.
                __instance.weaponMounts.RemoveAll(m=>m && m.jsonKey!=null && m.jsonKey.StartsWith("MV75_",StringComparison.Ordinal));
                if(holder)Destroy(holder);
                Holder=null;
                Log.Error("registration failed",ex);
            }
        }
        // The solid head-up display of 0.35 sounds the donor's stall horn from 10 m/s on, its flat one (F8, and the only one of 0.34.6) from 60 m/s.
        // Below that the rotors carry an MV-75, and every slow descent would be called a stall. A private copy, the VL-49 keeps its own.
        const float StallHornFrom=60f;
        static void HeadUp(AircraftParameters ap,GameObject holder)
        {
            if(!ap.physicalHUDExtras){Log.Error("the donor has no solid head-up display");return;}
            var hud=ap.physicalHUDExtras=Instantiate(ap.physicalHUDExtras,holder.transform,false);
            hud.name="MV75_PhysicalHUDExtras";
            foreach(var angle in hud.GetComponentsInChildren<NuclearOption.PhysicalHUD.PhysicalAoADisplay>(true))Fields.Set(angle,"velocityThreshold",StallHornFrom);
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
            // Wherever the VL-49 may stand: the helipads and the hangar of the assault carrier, nothing else. It needs 22.7 m, this
            // aircraft 24.9 m over the rotors.
            if(!Definition || ___availableAircraft==null || ___availableAircraft.Contains(Definition))return;
            if(___availableAircraft.Any(x=>x && x.jsonKey==Donor.Key))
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
