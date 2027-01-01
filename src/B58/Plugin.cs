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

namespace B58
{
    // Register before native indexing. Only the inactive system graph comes from
    // the installed game. No stock prefab or shared content is written to disk.
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin("local.b58", "B-58M Hustler", "0.1.1")]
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
            var h=new Harmony("local.b58");
            Joints035.Install(h, "B58");
            Joints035.Passes(Flight.PositionPasses, "B58");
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
            B58Menu.Install(h);
            Parking.Install(h);
            h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.Repair)),postfix:Patch(nameof(AfterRepair)));
            Flight.InstallAiGuard(h);
            DroneUnit.Install(h);                              // the Q-6 of the belly pod: own unit, pod press, AI release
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
        // Match the strength of a fully repaired B-58 part to its recovered HP.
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
                DroneSets.Armory(__0,Holder);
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
            if(__instance.aircraft.Any(d=>d && d.jsonKey=="B58"))return;
            GameObject holder=null;
            Book=__instance;
            try
            {
                if(!Definition)
                {
                    var stock=__instance.aircraft.Single(d=>d && d.jsonKey==Donor.Key);
                    const int hash=0x4235384D;
                    if(__instance.aircraft.Any(d=>d && d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash==hash))
                        throw new InvalidDataException("B58 content key is in use");
                    holder=new GameObject("B58 Library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab=Instantiate(stock.unitPrefab,holder.transform,false);
                    Donor.Prepare(prefab);                                  // part names and carriers of the contract, second man, bays removed
                    prefab.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                    prefab.GetComponent<NetworkIdentity>().PrefabHash=hash;
                    var def=Instantiate(stock);
                    def.name=def.jsonKey="B58";
                    def.code="B-58";
                    def.WorkshopTag=def.unitName="B-58M Hustler";
                    def.bogeyName="B-58";
                    def.description="Mach 2 delta-wing heavy bomber, rebuilt with modern avionics and weapons. Four podded J79-class turbojets with reheat, a crew of three in tandem with a glass flight deck, two flush weapon bays in the fuselage and one pair of wing pylons. Can carry a belly pod with a Q-6 Devilray attack drone in place of the bay load. Fast on the way in, heavy on the way home: land it at 170 knots, nose high.";
                    def.length=29.5f;def.width=17.32f;def.height=9.11f;
                    def.value=190;                                  // KR-67 126, B-1B 240, F-15EX 135
                    // Near the stock fast bomber FastBomber1 (1, .7, .1, .2), not the fighter it is cloned from (.456, 1, 0, .328): computer pilots choose targets by it.
                    def.roleIdentity=new RoleIdentity{antiSurface=1f,antiAir=.5f,antiMissile=0f,antiRadar=.4f};
                    def.radarSize=.60f;                             // B-1B 1.7, F-15EX .20: small for a bomber, no stealth
                    def.spawnOffset.y=-Rig.Ground;                  // height of the origin over the ground on standing wheels
                    def.unitPrefab=prefab;
                    var ap=def.aircraftParameters=Instantiate(stock.aircraftParameters);
                    ap.name="B58_Parameters";
                    ap.aircraftName=def.unitName;
                    var book=__instance;var shelf=holder;
                    Stage.Run("donor parameters",()=>Donor.Parameters(ap,book));
                    Stage.Run("head-up display",()=>HeadUp(ap,shelf));
                    ap.rankRequired=4;                              // as the KR-67 and the B-1B
                    ap.liveries=new List<AircraftParameters.Livery>{
                        new AircraftParameters.Livery{name="Hustler grey",faction=null,assetReference=stock.aircraftParameters.liveries.First().assetReference}
                    };
                    var a=prefab.GetComponent<Aircraft>();
                    ((Unit)a).definition=def;
                    var frame=new Airframe(a);
                    frame.Build(def);
                    Stage.Run("status panel",()=>frame.panel.Install(ap,shelf));
                    if(frame.panel.Icon)def.mapIcon=frame.panel.Icon;
                    Holder=holder;
                    // Pod and drone need the finished art of the bomber; without them it simply has no pod to choose.
                    Stage.Run("drone and pod",()=>{if(DroneUnit.Register(book,shelf) && BellyPod.Install(a,frame.parts["B58"]))DroneSets.Register(book,shelf);});
                    Stage.Run("stores",()=>PayloadBuilder.RegisterStock(book,shelf));
                    Stage.Run("loads",()=>Fit.Configure(book,a,frame.parts));
                    Stock=stock;Definition=def;
                }
                __instance.aircraft.Add(Definition);
                if(Stage.Faults.Count>0)Log.Error("test copy: registered with failed stages: "+string.Join(", ",Stage.Faults));
                Log.Info("B-58 registered: four engines, crew of three."+(BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("local.armory")?"":" The Armory is not installed: stock weapons only."));
            }
            catch(Exception ex)
            {
                // No mount of ours may stay in the shared list once its prefab is gone.
                __instance.weaponMounts.RemoveAll(m=>m && m.jsonKey!=null && m.jsonKey.StartsWith("B58_",StringComparison.Ordinal));
                if(DroneUnit.Definition)__instance.aircraft.Remove(DroneUnit.Definition);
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
            if(!ap.physicalHUDExtras)throw new InvalidDataException("B58 donor: no physical head-up display");
            var hud=Instantiate(ap.physicalHUDExtras,holder.transform,false);
            hud.name="B58_PhysicalHUDExtras";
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
        static void HangarList(Hangar __instance,ref AircraftDefinition[] ___availableAircraft)
        {
            // Offered wherever the stock bombers are. No clear ground lies in front of a shelter or of a hangar in a mountain (see Parking).
            if(__instance.name.StartsWith("shelter",StringComparison.OrdinalIgnoreCase) ||
                __instance.name.StartsWith("hangar_underground",StringComparison.OrdinalIgnoreCase))return;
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
