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

namespace F15EX
{
    // Register before native indexing. Only the inactive system graph comes from
    // the installed game. No stock prefab or shared content is written to disk.
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin("local.f15ex", "F-15EX Eagle II", "0.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition, Stock;      // Stock = the donor definition (Donor.Key)
        internal static GameObject Holder;
        internal static Encyclopedia Book;                         // the one that registers now: Encyclopedia.i is not ready then
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        void Awake()
        {
            Instance=this;
            Log.source=Logger;
            var h=new Harmony("local.f15ex");
            Joints035.Install(h, "F15EX");
            Joints035.Passes(Flight.PositionPasses, "F15EX");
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
            F15EXMenu.Install(h);
            h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.Repair)),postfix:Patch(nameof(AfterRepair)));
            Flight.InstallAiGuard(h);
            // Observe the pilot command just before flight assistance transforms it.
            var observer=Patch(nameof(AnimateControls));
            observer.priority=Priority.Last;
            h.Patch(AccessTools.Method(typeof(Aircraft),"FilterInputs"),prefix:observer);
            h.Patch(AccessTools.Method(typeof(Hangar),"Awake"),prefix:Patch(nameof(HangarList)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetComplexPhysics"),postfix:Patch(nameof(Complex)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetSimplePhysics"),postfix:Patch(nameof(Simple)));
            // Runs at every simple spawn and takes part origins for mass centres (R34): put the common body right again.
            h.Patch(AccessTools.Method(typeof(Aircraft),"RecalcInertiaTensor")??throw new MissingMethodException("Aircraft","RecalcInertiaTensor"),postfix:Patch(nameof(Simple)));
            h.Patch(AccessTools.Method(typeof(Unit),"GetPrefabMass"),prefix:Patch(nameof(PrefabMass)));
            h.Patch(AccessTools.Method(typeof(LiveryBehaviour),"SetKey"),prefix:Patch(nameof(Livery)));
        }
        // Match the strength of a fully repaired F-15EX part to its recovered HP.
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
            if(__instance.aircraft.Any(d=>d && d.jsonKey=="F15EX"))return;
            GameObject holder=null;
            Book=__instance;
            try
            {
                if(!Definition)
                {
                    var stock=__instance.aircraft.Single(d=>d && d.jsonKey==Donor.Key);
                    const int hash=0x46313545;
                    if(__instance.aircraft.Any(d=>d && d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash==hash))
                        throw new InvalidDataException("F15EX content key is in use");
                    holder=new GameObject("F15EX Library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab=Instantiate(stock.unitPrefab,holder.transform,false);
                    Donor.Prepare(prefab);                                  // part names and carriers of the contract, second man, bays removed
                    prefab.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                    prefab.GetComponent<NetworkIdentity>().PrefabHash=hash;
                    var def=Instantiate(stock);
                    def.name=def.jsonKey="F15EX";
                    def.code="F-15EX";
                    def.WorkshopTag=def.unitName="F-15EX Eagle II";
                    def.bogeyName="F-15EX";
                    def.description="Two-seat multirole heavy fighter. Two F110 engines with reheat, conformal fuel tanks, a 20 mm cannon in the right shoulder and six store groups: missile rails on both sides of the wing pylons, the pylons themselves, the conformal tanks and the centre line. Fast, far-reaching and able to carry a very large load, but it shows up on radar from a long way off. Uses medium and large hangars and paved runways.";
                    def.length=19.43f;def.width=13.05f;def.height=5.76f;
                    def.value=135;                                  // KR-67 126, SmallFighter1 90, FS-12 65
                    def.radarSize=.20f;                             // KR-67 .0015: no stealth at all
                    def.spawnOffset.y=-Rig.Ground;                  // height of the origin over the ground on standing wheels
                    def.unitPrefab=prefab;
                    var ap=def.aircraftParameters=Instantiate(stock.aircraftParameters);
                    ap.name="F15EX_Parameters";
                    ap.aircraftName=def.unitName;
                    Donor.Parameters(ap,__instance);
                    HeadUp(ap,holder);
                    ap.rankRequired=4;                              // as the KR-67
                    ap.liveries=new List<AircraftParameters.Livery>{
                        new AircraftParameters.Livery{name="Eagle grey",faction=null,assetReference=stock.aircraftParameters.liveries.First().assetReference}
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
                Log.Info("F-15EX registered: two engines, crew of two."+(BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("local.armory")?"":" The Armory is not installed: stock weapons only."));
            }
            catch(Exception ex)
            {
                // No mount of ours may stay in the shared list once its prefab is gone.
                __instance.weaponMounts.RemoveAll(m=>m && m.jsonKey!=null && m.jsonKey.StartsWith("F15EX_",StringComparison.Ordinal));
                if(holder)Destroy(holder);
                Holder=null;
                Log.Error("registration failed",ex);
            }
            finally{Book=null;}
        }
        /// <summary>The head-up symbols of the donor stay (R41). A private copy: the stall angle needle of a heavy aircraft shows from a higher speed.</summary>
        static void HeadUp(AircraftParameters ap,GameObject holder)
        {
            const float AngleFrom=30f;                              // m/s, donor 10: no wild needle while taxiing
            if(!ap.physicalHUDExtras)throw new InvalidDataException("F15EX donor: no physical head-up display");
            var hud=Instantiate(ap.physicalHUDExtras,holder.transform,false);
            hud.name="F15EX_PhysicalHUDExtras";
            foreach(var angle in hud.GetComponentsInChildren<NuclearOption.PhysicalHUD.PhysicalAoADisplay>(true))Fields.Set(angle,"velocityThreshold",AngleFrom);
            ap.physicalHUDExtras=hud;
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
        static readonly string[] TooSmall={"shelter","hangar_underground_small"};
        static void HangarList(Hangar __instance,ref AircraftDefinition[] ___availableAircraft)
        {
            // Every shelter, medium and large hangar lists both fighters. Ships list only one of them, so none gets the F-15EX.
            // Too small for this aircraft (R46): the shelters, 19.5 m from door to back wall, and the small underground hangar.
            if(!Definition || ___availableAircraft==null || ___availableAircraft.Contains(Definition))return;
            foreach(var small in TooSmall)if(__instance.name.StartsWith(small,StringComparison.OrdinalIgnoreCase))return;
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
