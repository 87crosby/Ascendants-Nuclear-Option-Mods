using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object=UnityEngine.Object;

namespace MH47
{
    /// <summary>Clips and effects of two stock aircraft, read once while the prefab is made. Nothing of them is copied to disk.</summary>
    internal static class StockParts
    {
        internal const string Tiltwing="QuadVTOL1",Helicopter="UtilityHelo1";
        static readonly Dictionary<string,GameObject> known=new Dictionary<string,GameObject>();
        internal static GameObject Prefab(string key)
        {
            if(known.TryGetValue(key,out var p) && p)return p;
            var def=Resources.FindObjectsOfTypeAll<AircraftDefinition>().FirstOrDefault(d=>d && d.jsonKey==key && d.unitPrefab);
            if(!def){Log.Error("stock aircraft "+key+" is not loaded: its sounds and effects are missing on the MH-47");return null;}
            return known[key]=def.unitPrefab;
        }
        /// <summary>Component number `at` of a type on a stock prefab, or null with a line in the log.</summary>
        internal static T First<T>(string key,Func<T,bool> which=null) where T:Component
        {
            var p=Prefab(key);
            if(!p)return null;
            var c=p.GetComponentsInChildren<T>(true).FirstOrDefault(x=>which==null || which(x));
            if(!c)Log.Error($"stock aircraft {key} has no matching {typeof(T).Name}");
            return c;
        }
    }

    /// <summary>
    /// What an engine shows outside: heat haze, start-up puff and damage smoke at the mouth of the real exhaust, the infra-red source and the
    /// place of the engine fire. Haze, fire and infra-red strength are switched by the native TurbineEngine, this component only drives the smoke.
    /// Everything reads the state of this aircraft (replicated ignition, own engines), so it is the same on remote aircraft.
    /// </summary>
    public sealed class EngineVisuals : MonoBehaviour
    {
        // Art metres: x outboard, station, height. NOZZLE and the infra-red suppressors in Source/Art/shape.py: the hot gas leaves the ring at the aft end.
        static readonly Vector3 Mouth=new Vector3(1.29f,14.72f,1.93f),Fire=new Vector3(1.29f,12.3f,1.93f);
        const float MouthRadius=.32f;
        const float SootFrom=.75f;                                  // engine condition below which it smokes

        public Aircraft aircraft;
        public TurbineEngine[] engines=Array.Empty<TurbineEngine>();
        public ParticleSystem[] smoke=Array.Empty<ParticleSystem>();
        static readonly AccessTools.FieldRef<TurbineEngine,float> Condition=AccessTools.FieldRefAccess<TurbineEngine,float>("condition");
        readonly int[] shown={-1,-1};
        float next;

        /// <summary>0 = left, 1 = right.</summary>
        internal static TurbineEngine[] Engines(Aircraft a)
        {
            var all=a.GetComponentsInChildren<TurbineEngine>(true);
            TurbineEngine Side(string part)=>all.SingleOrDefault(e=>e.name==part)??throw new InvalidOperationException("MH-47 has no turbine on part "+part);
            return new[]{Side("engine_L"),Side("engine_R")};
        }
        internal static Vector3 Body(Vector3 art,int side)=>new Vector3(side*art.x,art.z,Rig.Datum-art.y);
        internal static Transform Place(Transform root,Transform owner,string name,Vector3 art,int side,Quaternion facing)
        {
            var t=new GameObject(name){layer=owner.gameObject.layer}.transform;
            t.SetParent(owner,false);
            t.SetPositionAndRotation(root.TransformPoint(Body(art,side)),root.rotation*facing);
            return t;
        }

        internal static void Install(Aircraft a)
        {
            var c=a.gameObject.AddComponent<EngineVisuals>();
            c.aircraft=a;c.engines=Engines(a);c.smoke=new ParticleSystem[2];
            var haze=StockParts.First<ParticleSystem>(StockParts.Helicopter,p=>p.name=="HeatBlur_L");
            var helo=StockParts.First<TurbineEngine>(StockParts.Helicopter);
            var soot=helo?Fields.Get<GameObject>(helo,"failureEffect")?.GetComponentInChildren<ParticleSystem>(true):null;
            if(!soot)Log.Error("stock smoke not found: the engines of the MH-47 do not smoke");
            for(int i=0;i<2;i++)
            {
                var engine=c.engines[i];int side=i==0?-1:1;string k=i==0?"L":"R";
                var mouth=Place(a.transform,engine.transform,"MH47_Exhaust_"+k,Mouth,side,Quaternion.LookRotation(Vector3.back,Vector3.up));
                Fields.Set(engine,"IRSourceTransform",mouth);
                Fields.Set(engine,"failureTransform",Place(a.transform,engine.transform,"MH47_Fire_"+k,Fire,side,Quaternion.identity));
                Fields.Set(engine,"heatHazeParticles",haze?new[]{Haze(haze,mouth,k)}:Array.Empty<ParticleSystem>());
                if(soot)c.smoke[i]=Soot(soot,mouth,k);
            }
        }

        static ParticleSystem Haze(ParticleSystem stock,Transform mouth,string k)
        {
            var p=Object.Instantiate(stock,mouth,false);
            p.name="MH47_Haze_"+k;p.gameObject.SetActive(true);
            p.transform.localPosition=Vector3.zero;p.transform.localRotation=Quaternion.identity;p.transform.localScale=Vector3.one;
            var main=p.main;main.playOnAwake=false;
            main.startSpeed=new ParticleSystem.MinMaxCurve(6f,10f);main.startLifetime=.7f;                 // the suppressor mixes the gas with cold air: a short plume
            main.startSize=new ParticleSystem.MinMaxCurve(.6f,1.2f);
            Cone(p,MouthRadius*.8f,7f);
            var e=p.emission;e.rateOverTime=20f;
            return p;
        }
        static ParticleSystem Soot(ParticleSystem stock,Transform mouth,string k)
        {
            var p=Object.Instantiate(stock,mouth,false);
            p.name="MH47_Soot_"+k;p.gameObject.SetActive(true);
            p.transform.localPosition=Vector3.zero;p.transform.localRotation=Quaternion.identity;p.transform.localScale=Vector3.one;
            var main=p.main;main.playOnAwake=false;main.loop=true;main.maxParticles=70;
            main.startSpeed=new ParticleSystem.MinMaxCurve(4f,7f);
            main.startLifetime=new ParticleSystem.MinMaxCurve(1.8f,3.4f);
            main.startSize=new ParticleSystem.MinMaxCurve(3f,5f);                    // the stock size curve starts at 12 % of it
            Cone(p,MouthRadius*.6f,9f);
            var e=p.emission;e.rateOverTime=0f;
            var v=p.inheritVelocity;v.curve=new ParticleSystem.MinMaxCurve(.25f);
            return p;
        }
        static void Cone(ParticleSystem p,float radius,float angle)
        {
            var s=p.shape;s.enabled=true;s.shapeType=ParticleSystemShapeType.Cone;
            s.radius=radius;s.angle=angle;s.position=Vector3.zero;s.rotation=Vector3.zero;s.scale=Vector3.one;
        }

        void Awake()
        {
            // As the native smoke: the particles stay with the world when the game moves its origin.
            foreach(var p in smoke)
            {
                if(!p)continue;
                var main=p.main;main.simulationSpace=ParticleSystemSimulationSpace.Custom;main.customSimulationSpace=Datum.origin;
            }
        }

        // Four looks a second are enough: 0 nothing, 1 white puff while it lights up, 2 to 5 darker with the damage.
        void Update()
        {
            if(Time.time<next)return;
            next=Time.time+.25f;
            for(int i=0;i<engines.Length;i++)
            {
                var p=smoke[i];var e=engines[i];
                if(!p || !e)continue;
                int now=0;
                if(aircraft && aircraft.Ignition && e.IsOperable() && aircraft.displayDetail>.4f)
                {
                    float left=Condition(e);
                    if(left<SootFrom && e.RPMRatio>.2f)now=2+Mathf.Clamp((int)((SootFrom-left)/SootFrom*4f),0,3);
                    else if(e.startedAmount<1f && e.RPMRatio>.03f && e.RPMRatio<.55f)now=1;
                }
                if(now==shown[i])continue;
                shown[i]=now;
                if(now==0){p.Stop(true,ParticleSystemStopBehavior.StopEmitting);continue;}
                float dark=now==1?.62f:.34f-.06f*(now-2),alpha=now==1?.10f:.16f+.06f*(now-2);
                var main=p.main;main.startColor=new ParticleSystem.MinMaxGradient(new Color(dark,dark,dark,alpha),new Color(dark+.1f,dark+.1f,dark+.1f,alpha));
                var emission=p.emission;emission.rateOverTime=now==1?7f:8f+3f*(now-2);
                if(!p.isPlaying)p.Play();
            }
        }
    }
}
