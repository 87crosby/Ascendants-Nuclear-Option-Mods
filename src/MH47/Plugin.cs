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

namespace MH47
{
    // Register before native indexing. Only the inactive system graph comes from
    // the installed game. No stock prefab or shared content is written to disk.
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInPlugin("local.mh47", "MH-47G Chinook", "0.1.2")]
    public sealed class Plugin : BaseUnityPlugin
    {
        const int PrefabHash=0x4D483437;                            // "MH47"
        internal static Plugin Instance;
        internal static AircraftDefinition Definition, Stock;      // Stock = the donor definition (Donor.Key)
        internal static GameObject Holder;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        void Awake()
        {
            Instance=this;
            Log.source=Logger;
            var h=new Harmony("local.mh47");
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
            MH47Menu.Install(h);
            h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.Repair)),postfix:Patch(nameof(AfterRepair)));
            Flight.InstallAiGuard(h);
            FixedGear.Patch(h);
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
        // Match the strength of a fully repaired MH-47 part to its recovered HP.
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
            if (__instance.TryGetComponent<PilotControls>(out var visuals)) visuals.Observe(__instance.GetInputs());
        }
        static void Register(Encyclopedia __instance)
        {
            if(__instance.aircraft.Any(d=>d && d.jsonKey=="MH47"))return;
            GameObject holder=null;
            try
            {
                if(!Definition)
                {
                    var stock=__instance.aircraft.Single(d=>d && d.jsonKey==Donor.Key);
                    if(__instance.aircraft.Any(d=>d && d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash==Plugin.PrefabHash))
                        throw new InvalidDataException("MH47 content key is in use");
                    holder=new GameObject("MH47 Library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab=Instantiate(stock.unitPrefab,holder.transform,false);
                    Donor.Prepare(prefab);                                  // part names, places and carriers of the contract
                    prefab.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                    prefab.GetComponent<NetworkIdentity>().PrefabHash=PrefabHash;
                    var def=Instantiate(stock);
                    def.name=def.jsonKey="MH47";
                    def.code="MH-47";
                    def.WorkshopTag=def.unitName="MH-47G Chinook";
                    def.bogeyName="MH-47";
                    def.description="Heavy special operations transport. Two rotors in tandem turned by two 3.6 MW turboshaft engines carry troops, vehicles or pallets in the hold and loads on the hook, in any wind and with the centre of the load almost anywhere. Large side tanks hold 6.3 tons of fuel. Rear ramp, door guns, countermeasures and removable stub wings for missiles. Steers with its aft wheels and lands on helicopter pads.";
                    // Length and width over the turning rotors: the game takes half of the largest one as the clear space around this aircraft (pads, other AI helicopters).
                    // The body is 15.9 m long, 4.8 m wide over the tanks and 5.75 m high.
                    def.length=30.1f;def.width=18.3f;def.height=5.75f;
                    def.value=75;                                   // UH-90 29.5, SAH-46 31, VL-49 118
                    def.radarSize=.06f;                             // the two helicopters .02 and .03, VL-49 3
                    def.captureCapacity=12;                         // squads: UH-90 2, VL-49 20
                    def.visibleRange=3600;                          // helicopters 2000 and 3000, VL-49 4500
                    def.typeIdentity=stock.typeIdentity;def.roleIdentity=stock.roleIdentity;
                    def.unitPrefab=prefab;
                    var ap=def.aircraftParameters=Instantiate(stock.aircraftParameters);
                    ap.name="MH47_Parameters";
                    ap.aircraftName=def.unitName;
                    Donor.Parameters(ap,__instance);
                    HeadUp(ap,holder);
                    ScreenLabels(prefab,holder);
                    ap.rankRequired=2;                              // UH-90 1, VL-49 2
                    ap.liveries=new List<AircraftParameters.Livery>{
                        new AircraftParameters.Livery{name="Army green",faction=null,assetReference=stock.aircraftParameters.liveries.First().assetReference}
                    };
                    var a=prefab.GetComponent<Aircraft>();
                    ((Unit)a).definition=def;
                    var frame=new Airframe(a);
                    frame.Build(def);
                    Ramp.Install(new Harmony("local.mh47.ramp"),a);
                    frame.panel.Install(ap,holder);
                    if(frame.panel.Icon)def.mapIcon=frame.panel.Icon;
                    Holder=holder;
                    PayloadBuilder.RegisterStock(__instance,holder);
                    Fit.Configure(__instance,a,frame.parts);
                    Stock=stock;Definition=def;
                }
                __instance.aircraft.Add(Definition);
                Log.Info("MH-47 registered: two engines, two rotors in tandem, two pilots."+(HasArmory?"":" The Armory is not installed: stock weapons only."));
            }
            catch(Exception ex)
            {
                // No mount of ours may stay in the shared list once its prefab is gone.
                __instance.weaponMounts.RemoveAll(m=>m && m.jsonKey!=null && m.jsonKey.StartsWith("MH47_",StringComparison.Ordinal));
                if(holder)Destroy(holder);
                Holder=null;
                Log.Error("registration failed",ex);
            }
        }
        // Both head-up displays of the donor belong to its two coaxial rotors at 270 rpm (alarm below 250), a pusher drive and 134 m/s. Private copies with our rotors, our limits and
        // without the pusher gauge; it has to go for good, because the game switches unused gauges on again (EvaluateGranularFallback). The stock helicopter keeps its own.
        static void HeadUp(AircraftParameters ap,GameObject holder)
        {
            if(!ap.HUDExtras || !ap.physicalHUDExtras)throw new InvalidDataException("the donor has no head-up display");
            T One<T>(GameObject hud) where T:Component
            {
                var all=hud.GetComponentsInChildren<T>(true);
                return all.Length==1?all[0]:throw new InvalidDataException($"{hud.name} has {all.Length} {typeof(T).Name}, 1 expected");
            }
            var hubs=new[]{"hub_F","hub_A"};
            void Hubs(object gauge)
            {
                if(Fields.Get<string[]>(gauge,"sourceNames").Length!=2)throw new InvalidDataException(gauge.GetType().Name+" does not read two rotors");
                Fields.Set(gauge,"sourceNames",hubs.ToArray());
            }
            var flat=ap.HUDExtras=Instantiate(ap.HUDExtras,holder.transform,false);
            flat.name="MH47_HUDExtras";
            var rpm=One<RPMGauge>(flat);
            Hubs(rpm);Hubs(One<VRSWarning>(flat));
            Fields.Set(rpm,"warningThreshold",FlightLimits.RpmWarning);Fields.Set(rpm,"maxRPM",FlightLimits.RpmFull);
            Fields.Set(One<SpeedGauge>(flat),"overspeedThreshold",FlightLimits.MaxSpeed);
            var pusher=One<CustomAxis1Gauge>(flat);
            var manager=One<HUDAppManager>(flat);
            Fields.Set(manager,"apps",Fields.Get<HUDApp[]>(manager,"apps").Where(x=>x && x!=pusher).ToArray());
            DestroyImmediate(pusher.gameObject);
            var solid=ap.physicalHUDExtras=Instantiate(ap.physicalHUDExtras,holder.transform,false);
            solid.name="MH47_PhysicalHUDExtras";
            var turning=One<NuclearOption.PhysicalHUD.PhysicalRPMGauge>(solid);
            Hubs(turning);
            Fields.Set(turning,"rpmWarningThreshold",FlightLimits.RpmWarning);Fields.Set(turning,"maxRpm",FlightLimits.RpmFull);
            One<NuclearOption.PhysicalHUD.PhysicalSpeedGauge>(solid).OverspeedThreshold=FlightLimits.MaxSpeed;
            var axis=One<NuclearOption.PhysicalHUD.PhysicalCustomAxis1Gauge>(solid);
            var board=One<NuclearOption.PhysicalHUD.PhysicalHUDAppManager>(solid);
            var boardApps=Fields.Get<NuclearOption.PhysicalHUD.PhysicalHUDApp[]>(board,"apps");
            if(boardApps!=null)Fields.Set(board,"apps",boardApps.Where(x=>x && x!=axis).ToArray());
            DestroyImmediate(axis.gameObject);
        }
        // The donor's cockpit screen calls its coaxial rotors lower and upper shaft. A private copy of the screen says what turns here; the part names of the two blocks
        // are given by Displays.cs when the screen starts (hub_L is the forward rotor, hub_U the aft one, as in Donor.cs).
        static void ScreenLabels(GameObject prefab,GameObject holder)
        {
            var cockpit=prefab.GetComponentsInChildren<global::Cockpit>(true).Single();
            var stock=Fields.Get<GameObject>(cockpit,"tacScreenUIPrefab");
            if(!stock)throw new InvalidDataException("the donor cockpit has no screen");
            var screen=Instantiate(stock,holder.transform,false);
            screen.name="MH47_TacScreen";
            foreach(var (part,old,text) in new[]{("hub_L","LOWER SHAFT","FWD ROTOR"),("hub_U","UPPER SHAFT","AFT ROTOR")})
            {
                var block=screen.GetComponentsInChildren<EngineTelemetry>(true).Single(x=>Fields.Get<string>(x,"engineName")==part);
                block.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Single(x=>x.text==old).text=text;
            }
            Fields.Set(cockpit,"tacScreenUIPrefab",screen);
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
            // Wherever the UH-90 or the VL-49 may stand: helipads, the deck of the destroyer, the lift on the bow of the fleet carrier, the main spot of the assault carrier.
            // Both rotors, the body and all four wheels were tried on every spot (Design/notes/donor.md). The one that is left out is the deck-edge lift of the
            // fleet carrier, which it shares with aeroplanes: its back stop would stand under the aft wheels.
            if(!Definition || ___availableAircraft==null || ___availableAircraft.Contains(Definition))return;
            if(___availableAircraft.Any(x=>x && x.jsonKey=="COIN") && ___availableAircraft.Any(x=>x && x.jsonKey==Donor.Key))return;
            if(___availableAircraft.Any(x=>x && (x.jsonKey==Donor.Key || x.jsonKey=="QuadVTOL1")))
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
