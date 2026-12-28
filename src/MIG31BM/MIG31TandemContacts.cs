// MiG-only representative tandem contact selection. Native LandingGear owns
// the sole force, compression, damping, friction, break and visual update path.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MIG31.Runtime
{
    public static class TandemContacts
    {
        sealed class State
        {
            public LandingGear gear;public Aircraft aircraft;public AeroPart part;
            public Transform hinge,bump,fore,aft,ray;
            public int previous=2;public float travel;
        }
        public sealed class Candidate
        {
            public Vector3 origin,up,point,normal;public bool hit;public float distance;
            public int colliderId;public string colliderName;
        }
        public sealed class StepSnapshot
        {
            public float fixedTime;public int frame,gearId,partId;public string gear,reason;
            public int previousStation,selectedStation;public bool locationSwitched,nativeRayHit,nativeContact;
            public Vector3 baselineOrigin,castOrigin,castUp,nativeHitPoint,nativeHitNormal;
            public float travel,zeroDepthCandidateCompression,nativeCompression,nativeGroundDepth,nativeSpringForce,nativeDampingForce;
            public Candidate fore,aft;public int nativeColliderId;
        }
        sealed class Step
        {
            public State state;public string reason;public int before,selected;
            public Vector3 baseline,origin,up;public Candidate fore,aft;public float predicted;
        }
        public static event Action<StepSnapshot> StepObserved;

        // PolishPerf086: compiled field-offset accessors (zero reflection / zero boxing per physics step).
        static readonly AccessTools.FieldRef<LandingGear,Aircraft> AircraftRef=AccessTools.FieldRefAccess<LandingGear,Aircraft>("aircraft");
        static readonly AccessTools.FieldRef<LandingGear,AeroPart> PartRef=AccessTools.FieldRefAccess<LandingGear,AeroPart>("attachedPart");
        static readonly AccessTools.FieldRef<LandingGear,Transform> HingeRef=AccessTools.FieldRefAccess<LandingGear,Transform>("gearHinge");
        static readonly AccessTools.FieldRef<LandingGear,GameObject> BumpRef=AccessTools.FieldRefAccess<LandingGear,GameObject>("bumpStop");
        static readonly AccessTools.FieldRef<LandingGear,Transform> CastPointRef=AccessTools.FieldRefAccess<LandingGear,Transform>("castPoint");
        static readonly AccessTools.FieldRef<LandingGear,float> TravelRef=AccessTools.FieldRefAccess<LandingGear,float>("suspensionTravel");
        static readonly AccessTools.FieldRef<LandingGear,float> FoldRef=AccessTools.FieldRefAccess<LandingGear,float>("foldAmount");
        static readonly AccessTools.FieldRef<LandingGear,RaycastHit> HitRef=AccessTools.FieldRefAccess<LandingGear,RaycastHit>("hit");
        static readonly AccessTools.FieldRef<LandingGear,Collider> ContactColliderRef=AccessTools.FieldRefAccess<LandingGear,Collider>("contactCollider");
        static readonly AccessTools.FieldRef<LandingGear,float> CompressionRef=AccessTools.FieldRefAccess<LandingGear,float>("compressionDistance");
        static readonly AccessTools.FieldRef<LandingGear,float> GroundDepthRef=AccessTools.FieldRefAccess<LandingGear,float>("groundDepth");
        static readonly AccessTools.FieldRef<LandingGear,float> SpringForceRef=AccessTools.FieldRefAccess<LandingGear,float>("compressionForce");
        static readonly AccessTools.FieldRef<LandingGear,float> DampingForceRef=AccessTools.FieldRefAccess<LandingGear,float>("dampingForce");

        static readonly Dictionary<int,State> states=new Dictionary<int,State>();
        static readonly HashSet<int> ignoredGears=new HashSet<int>();
        static readonly HashSet<int> warned=new HashSet<int>();
        static int? mask;
        static bool Finite(float f)=>!float.IsNaN(f)&&!float.IsInfinity(f);
        static bool Same(Vector3 a,Vector3 b)=>a.x==b.x&&a.y==b.y&&a.z==b.z;
        static int NativeMask()
        {
            if(!mask.HasValue)mask=global::PhysicsLayers.OnlySolid;
            return mask.Value;
        }
        static bool Owned(LandingGear gear,out Aircraft aircraft,out AeroPart part)
        {
            aircraft=AircraftRef(gear);part=PartRef(gear);
            if(!gear||!aircraft||!part||!aircraft.gameObject.scene.IsValid())return false;
            if(aircraft.definition==null||aircraft.definition.jsonKey!="MIG31BM")return false;
            string n=gear.name;
            if(n!="MIG31_NativeGear_Main_L"&&n!="MIG31_NativeGear_Main_R")return false;
            return part.parentUnit==aircraft;
        }
        static State Bind(LandingGear gear,Aircraft aircraft,AeroPart part)
        {
            string stem=gear.name.Substring("MIG31_NativeGear_".Length);
            var hinge=HingeRef(gear);var bumpObject=BumpRef(gear);var bump=bumpObject?bumpObject.transform:null;
            if(!hinge||!bump||bump.parent!=hinge)return null;
            var fore=hinge.Find("MIG31_ContactFore_"+stem);var aft=hinge.Find("MIG31_ContactAft_"+stem);var ray=hinge.Find("MIG31_ContactRay_"+stem);
            if(!fore||!aft||!ray)return null;
            if(CastPointRef(gear)!=ray||fore.parent!=hinge||aft.parent!=hinge||ray.parent!=hinge)return null;
            float travel=TravelRef(gear);if(!Finite(travel)||travel<=0)return null;
            if(Quaternion.Angle(fore.localRotation,bump.localRotation)>.001f||Quaternion.Angle(aft.localRotation,bump.localRotation)>.001f)return null;
            var state=new State{gear=gear,aircraft=aircraft,part=part,hinge=hinge,bump=bump,fore=fore,aft=aft,ray=ray,travel=travel};
            states[gear.GetInstanceID()]=state;
            return state;
        }
        static bool Eligible(State s)
        {
            if(!s.gear||!s.aircraft||!s.part||!s.hinge||!s.bump||!s.fore||!s.aft||!s.ray)return false;
            if(PartRef(s.gear)!=s.part||AircraftRef(s.gear)!=s.aircraft)return false;
            if(s.part.parentUnit!=s.aircraft||!s.part.rb||s.part.IsDetached())return false;
            if(!s.aircraft.LocalSim||!s.gear.enabled)return false;
            if(s.aircraft.gearState!=LandingGear.GearState.LockedExtended||FoldRef(s.gear)!=0f)return false;
            return CastPointRef(s.gear)==s.ray;
        }
        static Candidate Probe(Transform anchor,float travel)=>Probe(anchor.position,anchor.up,travel);
        static Candidate Probe(Vector3 origin,Vector3 up,float travel)
        {
            bool hit=Physics.Linecast(origin,origin-up*travel,out RaycastHit result,NativeMask());
            return new Candidate{origin=origin,up=up,hit=hit,distance=hit?result.distance:0,
                point=hit?result.point:Vector3.zero,normal=hit?result.normal:Vector3.zero,
                colliderId=hit&&result.collider?result.collider.GetInstanceID():0,colliderName=hit&&result.collider?result.collider.name:null};
        }
        static void Reset(State s)
        {
            if(s.ray&&s.bump)s.ray.SetPositionAndRotation(s.bump.position,s.bump.rotation);
            s.previous=2;
        }
        static void Release(LandingGear gear)
        {
            if(!gear)return;
            int id=gear.GetInstanceID();
            if(states.TryGetValue(id,out var s)){Reset(s);states.Remove(id);}
            ignoredGears.Remove(id);
            warned.Remove(id);
        }
        public static void DisposeAll(){foreach(var s in states.Values)Reset(s);states.Clear();ignoredGears.Clear();warned.Clear();StepObserved=null;}
        static void Warn(LandingGear gear,Exception e)
        {
            if(gear&&warned.Add(gear.GetInstanceID()))Plugin.Log?.LogWarning("MiG-31 tandem contact kept native midpoint: "+e.Message);
        }
        static Step Before(LandingGear gear)
        {
            if(!gear)return null;
            int id=gear.GetInstanceID();
            // O(1) zero-reflection fast exit for all non-MiG aircraft and non-main MiG gears.
            if(ignoredGears.Contains(id))return null;
            State s=null;
            try
            {
                if(!states.TryGetValue(id,out s))
                {
                    if(!Owned(gear,out var aircraft,out var part))
                    {
                        // Cache non-MiG / nose gears once their aircraft definition is resolved.
                        if(aircraft&&aircraft.definition!=null)
                        {
                            if(ignoredGears.Count>4096)ignoredGears.Clear();
                            ignoredGears.Add(id);
                        }
                        return null;
                    }
                    s=Bind(gear,aircraft,part);
                    if(s==null){ignoredGears.Add(id);return null;}
                }
                if(!Eligible(s)){if(s.previous!=2)Reset(s);return null;}
                // High-altitude fast-skip when no QA subscriber is watching.
                if(StepObserved==null&&s.aircraft.radarAlt>15f){if(s.previous!=2)Reset(s);return null;}

                // Fast path when no QA subscriber: avoid allocating Candidate objects on every step.
                if(StepObserved==null)
                {
                    Vector3 fOrig=s.fore.position,fUp=s.fore.up;
                    Vector3 aOrig=s.aft.position,aUp=s.aft.up;
                    int maskVal=NativeMask();
                    bool fHit=Physics.Linecast(fOrig,fOrig-fUp*s.travel,out RaycastHit fRes,maskVal);
                    bool aHit=Physics.Linecast(aOrig,aOrig-aUp*s.travel,out RaycastHit aRes,maskVal);
                    if(!fHit&&!aHit)
                    {
                        if(s.previous!=2)Reset(s);
                        return null;
                    }
                    int sel=s.previous==0?0:1;
                    if(fHit&&!aHit)sel=0;
                    else if(aHit&&!fHit)sel=1;
                    else if(fRes.distance<aRes.distance)sel=0;
                    else if(aRes.distance<fRes.distance)sel=1;
                    else if(fRes.collider==aRes.collider&&Same(fUp,aUp)&&Same(fRes.normal,aRes.normal))
                    {
                        Vector3 mOrig=(fOrig+aOrig)*.5f;
                        if(Physics.Linecast(mOrig,mOrig-fUp*s.travel,out RaycastHit mRes,maskVal)
                            &&mRes.collider==fRes.collider&&mRes.distance==fRes.distance&&Same(mRes.normal,fRes.normal))
                        {
                            s.ray.SetPositionAndRotation(mOrig,s.bump.rotation);s.previous=2;
                            return null;
                        }
                    }
                    s.ray.SetPositionAndRotation(sel==0?fOrig:aOrig,s.bump.rotation);s.previous=sel;
                    return null;
                }

                var fore=Probe(s.fore,s.travel);var aft=Probe(s.aft,s.travel);Candidate chosen=null;
                int before=s.previous,selected;string reason;
                if(!fore.hit&&!aft.hit)
                {
                    Reset(s);selected=2;reason="both-miss-native-midpoint";
                }
                else
                {
                    selected=s.previous==0?0:1;reason="minimum-native-hit-distance";
                    if(fore.hit&&!aft.hit)selected=0;
                    else if(aft.hit&&!fore.hit)selected=1;
                    else if(fore.distance<aft.distance)selected=0;
                    else if(aft.distance<fore.distance)selected=1;
                    else
                    {
                        reason="exact-tie-previous-wheel-or-aft";
                        if(fore.colliderId==aft.colliderId&&Same(fore.up,aft.up)&&Same(fore.normal,aft.normal))
                        {
                            var middle=Probe((fore.origin+aft.origin)*.5f,fore.up,s.travel);
                            if(middle.hit&&middle.colliderId==fore.colliderId&&middle.distance==fore.distance&&Same(middle.normal,fore.normal))
                            {selected=2;chosen=middle;reason="exact-coplanar-tie-midpoint";}
                        }
                    }
                    if(chosen==null)chosen=selected==0?fore:aft;
                    s.ray.SetPositionAndRotation(chosen.origin,s.bump.rotation);s.previous=selected;
                }
                return new Step{state=s,before=before,selected=selected,reason=reason,baseline=s.bump.position,origin=s.ray.position,up=s.ray.up,fore=fore,aft=aft,predicted=chosen!=null&&chosen.hit?Mathf.Max(s.travel-chosen.distance,0):0};
            }
            catch(Exception e){if(s!=null)Reset(s);Warn(gear,e);return null;}
        }
        static void After(LandingGear gear,Step step)
        {
            var sinks=StepObserved;if(step==null||sinks==null||!gear)return;
            try
            {
                var hit=HitRef(gear);var collider=ContactColliderRef(gear);
                float compression=CompressionRef(gear);
                var row=new StepSnapshot{fixedTime=Time.fixedTime,frame=Time.frameCount,gearId=gear.GetInstanceID(),partId=step.state.part?step.state.part.GetInstanceID():0,gear=gear.name,reason=step.reason,previousStation=step.before,selectedStation=step.selected,locationSwitched=step.before!=step.selected,baselineOrigin=step.baseline,castOrigin=step.origin,castUp=step.up,travel=step.state.travel,zeroDepthCandidateCompression=step.predicted,fore=step.fore,aft=step.aft,nativeCompression=compression,nativeGroundDepth=GroundDepthRef(gear),nativeSpringForce=SpringForceRef(gear),nativeDampingForce=DampingForceRef(gear),nativeRayHit=hit.collider,nativeContact=hit.collider&&collider==hit.collider&&compression>0,nativeColliderId=hit.collider?hit.collider.GetInstanceID():0,nativeHitPoint=hit.point,nativeHitNormal=hit.normal};
                foreach(Action<StepSnapshot> sink in sinks.GetInvocationList())try{sink(row);}catch(Exception e){Warn(gear,e);}
            }
            catch(Exception e){Warn(gear,e);}
        }
        [HarmonyPatch] static class BeforeNativeStep
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(LandingGear),"FixedUpdate")??throw new MissingMethodException("LandingGear.FixedUpdate");
            [HarmonyPriority(Priority.Last)] static void Prefix(LandingGear __instance,out Step __state){__state=Before(__instance);}
            static void Postfix(LandingGear __instance,Step __state){After(__instance,__state);}
        }
        [HarmonyPatch] static class GearEvent
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(LandingGear),"LandingGear_OnSetGear")??throw new MissingMethodException("LandingGear.LandingGear_OnSetGear");
            static void Postfix(LandingGear __instance){if(__instance&&states.TryGetValue(__instance.GetInstanceID(),out var s))Reset(s);}
        }
        [HarmonyPatch] static class GearBreak
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(LandingGear),"BreakWheel")??throw new MissingMethodException("LandingGear.BreakWheel");
            static void Prefix(LandingGear __instance){Release(__instance);}
        }
        [HarmonyPatch] static class GearDestroy
        {
            static MethodBase TargetMethod()=>AccessTools.Method(typeof(LandingGear),"OnDestroy")??throw new MissingMethodException("LandingGear.OnDestroy");
            static void Prefix(LandingGear __instance){Release(__instance);}
        }
    }
}
