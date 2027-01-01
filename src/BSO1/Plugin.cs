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

namespace BSO1
{
    // Register before native indexing. Only the inactive system graph comes from
    // the installed game. No stock prefab or shared content is written to disk.
    [BepInPlugin("local.bso1", "BSO-1", "0.1.2")]
    [BepInDependency("com.nikkorap.blueprinter", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("local.armory", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance;
        internal static AircraftDefinition Definition, Donor;
        internal static GameObject Holder;
        internal static string DirectoryPath => Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
        void Awake()
        {
            Instance=this;
            var h=new Harmony("local.bso1");
            HarmonyMethod Patch(string name)=>new HarmonyMethod(typeof(Plugin),name);
            h.Patch(AccessTools.DeclaredMethod(typeof(Encyclopedia),"AfterLoad",Type.EmptyTypes),prefix:Patch(nameof(Register)));
            Fit.LateContent(h);
            Fit.Guard(h);
            BSO1Menu.Install(h);
            FitDisplay.Install(h);
            Parking.Install(h);
            h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.Repair)),postfix:Patch(nameof(AfterRepair)));
            h.Patch(AccessTools.DeclaredMethod(typeof(AeroPart),nameof(AeroPart.CheckAttachment)),transpiler:Patch(nameof(CountTorn)));
            Flight.InstallAiGuard(h);
            RoundClearance.Install(h);
            // Observe the pilot command just before flight assistance transforms it.
            var observer=Patch(nameof(AnimateControls));
            observer.priority=Priority.Last;
            h.Patch(AccessTools.Method(typeof(Aircraft),"FilterInputs"),prefix:observer,postfix:Patch(nameof(LimitRudder)));
            h.Patch(AccessTools.Method(typeof(Hangar),"Awake"),prefix:Patch(nameof(HangarList)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetComplexPhysics"),postfix:Patch(nameof(Complex)));
            h.Patch(AccessTools.Method(typeof(Aircraft),"SetSimplePhysics"),postfix:Patch(nameof(Simple)));
            h.Patch(AccessTools.Method(typeof(Unit),"GetPrefabMass"),prefix:Patch(nameof(PrefabMass)));
            h.Patch(AccessTools.Method(typeof(LiveryBehaviour),"SetKey"),prefix:Patch(nameof(Livery)));
            h.Patch(AccessTools.DeclaredMethod(typeof(AircraftActionsReport),nameof(AircraftActionsReport.ReportText)),prefix:Patch(nameof(Report)));
        }
        // Match the strength of a fully repaired BSO-1 part to its recovered HP.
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
        // Since 0.35 the game books a part as lost only when it is more than .5 m from its place and also turned by more than 10 degrees. An engine
        // that falls away straight would count as attached for a long time, with live gauges and lamps.
        // Only the limit of 10 degrees changes. When, by whom and how a part is booked stays the code of the game. The constant stays in the code
        // and TurnLimit is put behind it, so that another aircraft mod can do the same in the same game.
        static IEnumerable<CodeInstruction> CountTorn(IEnumerable<CodeInstruction> code)
        {
            int found=0;
            foreach(var step in code)
            {
                bool turn=step.opcode==System.Reflection.Emit.OpCodes.Ldc_R4 && step.operand is float limit && limit==10f;
                yield return step;
                if(!turn)continue;
                found++;
                yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0);
                yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call,AccessTools.Method(typeof(Plugin),nameof(TurnLimit)));
            }
            if(found!=1)Instance.Logger.LogError("BSO-1: the loss check of the game has changed ("+found+" limits), torn parts may stay booked as attached.");
        }
        // Asked only for a part that is already more than .5 m away. No joint left on a BSO-1 part: any turn will do, as in 0.34.6. All others: the limit that came in.
        static float TurnLimit(float limit,AeroPart part)
        {
            if(!Definition || !part.parentUnit || part.parentUnit.definition!=Definition)return limit;
            foreach(var link in part.Joints)if(link.joint)return limit;
            return -1f;
        }
        static void AnimateControls(Aircraft __instance)
        {
            if (!Definition || __instance.definition != Definition) return;
            if (__instance.TryGetComponent<PilotControls>(out var visuals)) visuals.Observe(__instance.GetInputs());
            Flight.LimitGroundPull(__instance);Flight.LimitAlpha(__instance);
        }
        static void LimitRudder(Aircraft __instance)
        {
            if (Definition && __instance.definition == Definition) Flight.LimitRudder(__instance);
        }
        static void Register(Encyclopedia __instance)
        {
            if(__instance.aircraft.Any(d=>d && d.jsonKey=="BSO1"))return;
            GameObject holder=null;
            try
            {
                if(!Definition)
                {
                    var stock=__instance.aircraft.Single(d=>d && d.jsonKey=="Multirole1");
                    const int hash=0x42534F31;
                    if(__instance.aircraft.Any(d=>d && d.unitPrefab && d.unitPrefab.GetComponent<NetworkIdentity>()?.PrefabHash==hash))
                        throw new InvalidDataException("BSO1 content key is in use");
                    holder=new GameObject("BSO1 Library");
                    holder.SetActive(false);
                    Object.DontDestroyOnLoad(holder);
                    var prefab=Instantiate(stock.unitPrefab,holder.transform,false);
                    prefab.name="BSO1";
                    prefab.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
                    prefab.GetComponent<NetworkIdentity>().PrefabHash=hash;
                    var def=Instantiate(stock);
                    def.name=def.jsonKey="BSO1";
                    def.code="BSO-1";
                    def.WorkshopTag=def.unitName="BSO-1";
                    def.bogeyName="BSO-1";
                    def.description="BSO-1 is a four-engine supersonic arsenal aircraft. It cruises at Mach 1.7 without afterburners and carries anti-ship missiles, cruise missiles, bombs and long-range air-to-air missiles in three internal bays. A dorsal radar fin turns it into a radar picket at the price of speed. Crew of four. Slow to turn and easy to see: it depends on range, speed and distance. Uses an XL hangar or a clear paved apron and needs a long runway when it is loaded.";
                    def.length=61.26f;def.width=32.31f;def.height=10.97f;def.value=260;
                    // Not the numbers of the donor fighter: a slender aircraft of this length is seen from further off than the stock bomber (5000)
                    // and by radar about as well as a large fighter with stores.
                    def.radarSize=2.2f;def.visibleRange=5600f;
                    // Ships and ground targets first, aircraft at long range, radars. The AI of the other side sees a strategic aircraft.
                    def.roleIdentity=new RoleIdentity{antiSurface=.9f,antiAir=.4f,antiMissile=0f,antiRadar=.6f};
                    def.typeIdentity=new TypeIdentity(0f,1f,0f,.4f,1f);
                    def.unitPrefab=prefab;
                    var ap=def.aircraftParameters=Instantiate(stock.aircraftParameters);
                    ap.name="BSO1_Parameters";
                    ap.aircraftName=def.unitName;
                    ap.rankRequired=4;
                    // Without the gauges of the head-up display the aircraft still flies, so a fault there is reported and the donor's own set stays.
                    try{HeadUp.Install(__instance,ap,holder);}catch(Exception ex){Instance.Logger.LogError("BSO-1: head-up gauges, "+ex.Message);}
                    ap.liveries=new List<AircraftParameters.Livery>{
                        new AircraftParameters.Livery{name="Service grey",faction=null,assetReference=stock.aircraftParameters.liveries.First().assetReference}
                    };
                    var a=prefab.GetComponent<Aircraft>();
                    ((Unit)a).definition=def;
                    ExtraParts.Add(a);                              // before anything reads the part list
                    var frame=new Airframe(a);
                    frame.Build(def);
                    frame.panel.Install(ap,holder);
                    if(frame.panel.Icon)def.mapIcon=frame.panel.Icon;
                    Holder=holder;
                    PayloadBuilder.RegisterStock(__instance,holder);
                    Fit.Configure(__instance,a,frame.parts);a.gameObject.AddComponent<Unseen>();
                    Donor=stock;Definition=def;
                }
                __instance.aircraft.Add(Definition);
                Instance.Logger.LogInfo("BSO-1 registered: independent aircraft, "+ExtraParts.Count+" parts, four engines.");
            }
            catch(Exception ex)
            {
                // No mount of ours may stay in the shared list once its prefab is gone.
                __instance.weaponMounts.RemoveAll(m=>m && m.jsonKey!=null && m.jsonKey.StartsWith("BSO1_",StringComparison.Ordinal));
                if(holder)Destroy(holder);
                Holder=null;
                Instance.Logger.LogError("BSO1 registration failed: "+ex);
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
        // As one body too: a part that breaks off gets a body of its own inside the hulls of its neighbours.
        static void Simple(Aircraft __instance)
        {
            if(Definition && __instance && __instance.definition==Definition)__instance.GetComponent<HullContacts>()?.Bind();
        }
        static void Complex(Aircraft __instance)
        {
            if(!Definition || !__instance || __instance.definition!=Definition)return;
            Flight.ApplyMass(__instance); __instance.GetComponent<HullContacts>()?.Bind();
        }
        // After flares the game rearms the aircraft and reports the share of its weapon stations. A BSO-1 with empty bays has none, so the text would read
        // "Rearmed NaN% complete". The flare dispenser sends a line of its own.
        static bool Report(string report)
        {
            if(report==null || !Definition || !report.StartsWith("Rearmed ",StringComparison.Ordinal))return true;
            var hud=SceneSingleton<CombatHUD>.i;
            var a=hud?hud.aircraft:null;
            return !a || a.definition!=Definition || a.weaponStations.Count>0;
        }
        static bool PrefabMass(Unit __instance,ref float __result)
        {
            if(!Definition || __instance.gameObject!=Definition.unitPrefab)return true;
            __result=__instance.GetComponentsInChildren<UnitPart>(true).Sum(p=>p.GetMass());
            return false;
        }
        static void HangarList(Hangar __instance,ref AircraftDefinition[] ___availableAircraft)
        {
            // Keep the native large aircraft list available to XL Hangar. No apron lies in front of a shelter or of a hangar in a mountain.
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
