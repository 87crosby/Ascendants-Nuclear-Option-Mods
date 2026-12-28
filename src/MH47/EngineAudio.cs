using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// Sound of two T55 turboshafts and two slow, intermeshing three-bladed rotors, made from stock clips.
    /// Rotors: every native RotorShaft has its own loop, the stock coaxial rotor with 18.4 beats a second. It is slowed to the blade passing of this rotor (225 rpm x 3 =
    /// 11.25 a second), and the aft loop is kept half a beat behind the forward one, as the blades of the two rotors pass each other: together the 22.5 beats a second
    /// of a Chinook. The slap grows with the thrust and while the aircraft sinks or turns through its own wake.
    /// Engines: the native turbine loop with a higher note, the whine of the T55; a second, quieter one for the gearboxes that is heard inside.
    /// Reads only this aircraft. A rotor that is torn off falls silent with its own part (native).
    /// </summary>
    public sealed class EngineAudio : MonoBehaviour
    {
        const float Beat=18.4f,Rpm=225f,Blades=3f;                  // CoaxHeli_RotorExt; the rotor of this aircraft
        const float RotorPitch=Rpm*Blades/60f/Beat;                 // .61
        const float RotorVolume=.62f;                               // of the native loop: two rotors instead of one, and the slap comes on top
        const float FullThrust=130000f;                             // newtons on one rotor in a heavy hover
        const float WhinePitch=1.22f,WhineVolume=.75f,GearPitch=1.9f,GearVolume=.30f;

        public Aircraft aircraft;
        public RotorShaft[] shafts=Array.Empty<RotorShaft>();       // forward, aft
        public TurbineEngine[] engines=Array.Empty<TurbineEngine>();
        public AudioSource[] loops=Array.Empty<AudioSource>(),shot=Array.Empty<AudioSource>();
        public AudioSource gear;
        public AudioClip light,strike;

        static readonly AccessTools.FieldRef<TurbineEngine,float> Condition=AccessTools.FieldRefAccess<TurbineEngine,float>("condition");
        readonly AudioSource[] turbine=new AudioSource[2];
        readonly float[] load=new float[2];
        readonly bool[] lighting=new bool[2];
        float align;

        internal static void Install(Aircraft a)
        {
            var c=a.gameObject.AddComponent<EngineAudio>();
            c.aircraft=a;c.engines=EngineVisuals.Engines(a);
            var all=a.GetComponentsInChildren<RotorShaft>(true);
            if(all.Length!=2)throw new InvalidOperationException("MH-47 has "+all.Length+" rotor shafts");
            bool swap=a.transform.InverseTransformPoint(all[0].transform.position).z<a.transform.InverseTransformPoint(all[1].transform.position).z;
            c.shafts=swap?new[]{all[1],all[0]}:all;
            c.loops=new AudioSource[2];c.shot=new AudioSource[2];
            for(int i=0;i<2;i++)
            {
                var shaft=c.shafts[i];
                c.loops[i]=Fields.Get<AudioSource>(shaft,"rotorSource");
                Fields.Set(shaft,"pitch",RotorPitch);Fields.Set(shaft,"volume",RotorVolume);
                Fields.Set(c.engines[i],"pitch",Fields.Get<float>(c.engines[i],"pitch")*WhinePitch);
                Fields.Set(c.engines[i],"volume",WhineVolume);
            }
            c.strike=Fields.Get<AudioClip>(c.shafts[0],"rotorStrikeSound");
            var stock=StockParts.First<TurbineEngine>(StockParts.Helicopter);
            if(stock)c.light=Fields.Get<AudioSource>(stock,"startupAudio")?.clip;
            var pattern=c.loops[0];
            if(!pattern || !c.light || !c.strike){Log.Error("engine sound: a stock helicopter clip is missing, the MH-47 keeps the native loops only");return;}
            for(int i=0;i<2;i++)
            {
                c.shot[i]=Copy(pattern,c.engines[i].transform,"MH47_EngineEvents_"+(i==0?"L":"R"),c.light,false,14f,420f);
                c.shot[i].dopplerLevel=0f;
            }
            // Combining gearbox behind the cockpit: the loud whine that is heard in the hold.
            var whine=c.engines[0].GetComponent<AudioSource>();
            if(whine && whine.clip)
            {
                c.gear=Copy(pattern,Rigging.Part("cabin_F").transform,"MH47_GearWhine",whine.clip,true,3f,120f);
                c.gear.transform.position=a.transform.TransformPoint(new Vector3(0f,1.75f,Rig.Datum-3.3f));
                c.gear.dopplerLevel=0f;
            }
        }
        /// <summary>New source with mixer group, rolloff curve and filters of a stock one.</summary>
        internal static AudioSource Copy(AudioSource stock,Transform owner,string name,AudioClip clip,bool loop,float near,float far)
        {
            var go=new GameObject(name){layer=owner.gameObject.layer};go.transform.SetParent(owner,false);
            var s=go.AddComponent<AudioSource>();
            s.outputAudioMixerGroup=stock.outputAudioMixerGroup;
            s.clip=clip;s.loop=loop;s.playOnAwake=false;s.volume=0f;s.pitch=1f;
            s.spatialBlend=1f;s.dopplerLevel=stock.dopplerLevel;s.spread=stock.spread;s.priority=stock.priority;
            s.minDistance=near;s.maxDistance=far;s.rolloffMode=stock.rolloffMode;
            if(stock.rolloffMode==AudioRolloffMode.Custom)s.SetCustomCurve(AudioSourceCurveType.CustomRolloff,stock.GetCustomCurve(AudioSourceCurveType.CustomRolloff));
            s.bypassEffects=stock.bypassEffects;s.bypassListenerEffects=stock.bypassListenerEffects;s.bypassReverbZones=stock.bypassReverbZones;
            return s;
        }

        void Awake()
        {
            for(int i=0;i<2;i++)turbine[i]=engines[i]?engines[i].GetComponent<AudioSource>():null;
            if(engines.Length<2)return;
            if(engines[0])engines[0].OnEngineDisable+=StopLeft;
            if(engines[1])engines[1].OnEngineDisable+=StopRight;
        }
        void OnDestroy()
        {
            if(engines.Length<2)return;
            if(engines[0])engines[0].OnEngineDisable-=StopLeft;
            if(engines[1])engines[1].OnEngineDisable-=StopRight;
        }
        void StopLeft()=>Bang(0);
        void StopRight()=>Bang(1);
        void Bang(int i)
        {
            var s=shot[i];
            if(!s || !strike || !s.isActiveAndEnabled)return;
            lighting[i]=false;
            s.Stop();s.clip=strike;s.pitch=.62f;s.volume=.9f;s.Play();
        }

        // After Update, in which shafts and engines have written their own pitch and volume. Beyond the distance at which the game does so (displayDetail .5 and 1)
        // the sources are off or keep old values: then nothing is changed here either, or the factors would pile up.
        void LateUpdate()
        {
            float dt=Time.deltaTime;
            if(dt<=0f || !aircraft)return;
            if(aircraft.displayDetail>.5f && shafts[0] && shafts[1])
            {
                float speed=aircraft.speed,sink=aircraft.rb?-aircraft.rb.linearVelocity.y:0f;
                // Blade slap in a slow descent and in a hard turn: the aft rotor meets the vortices of the forward one.
                float wake=Mathf.Clamp01((sink-1f)/3f)*Mathf.Clamp01((14f-sink)/4f)*Mathf.Clamp01((70f-speed)/20f);
                float pull=aircraft.transform.up.y<.8f?Mathf.Clamp01((.8f-aircraft.transform.up.y)/.3f)*Mathf.Clamp01(speed/30f):0f;
                for(int i=0;i<2;i++)
                {
                    load[i]=Mathf.Lerp(load[i],Mathf.Clamp01(Mathf.Abs(shafts[i].GetThrust())/FullThrust),Mathf.Min(1f,3f*dt));
                    var s=loops[i];
                    if(s && s.enabled)s.volume=Mathf.Clamp01(s.volume*(.55f+.75f*load[i]+.45f*Mathf.Max(wake,pull)));
                }
                Mesh(dt);
            }
            for(int i=0;i<2;i++)
            {
                Light(i);
                // A damaged engine that still runs surges: its note hunts five times a second, the more the worse it is.
                var e=engines[i];
                if(!e || !turbine[i] || aircraft.displayDetail<=1f || !e.IsOperable())continue;
                float ill=1f-Condition(e);
                if(ill<=.2f)continue;
                float beat=Mathf.Sin(Time.time*(27f+4f*i));
                turbine[i].pitch*=1f+.05f*ill*beat;turbine[i].volume*=1f-.35f*ill*Mathf.Max(0f,beat);
            }
            Gearbox();
        }

        // Both loops run at one speed (the shafts are coupled). Their distance is put right once a second while both are heard: half a beat.
        void Mesh(float dt)
        {
            align-=dt;
            var f=loops[0];var a=loops[1];
            if(align>0f || !f || !a || !f.isPlaying || !a.isPlaying || f.clip!=a.clip || !f.clip || shafts[0].GetRPMRatio()<.5f)return;
            align=1f;
            float whole=f.clip.length,want=Mathf.Repeat(f.time+.5f/Beat,whole),off=Mathf.Abs(want-a.time);
            off=Mathf.Min(off,whole-off);
            if(off>.012f)a.time=Mathf.Min(want,whole-.001f);
        }
        void Gearbox()
        {
            if(!gear || !shafts[0])return;
            float turn=shafts[0].GetRPMRatio();
            bool heard=turn>.05f && aircraft.displayDetail>8f && !aircraft.disabled;
            if(!heard){if(gear.isPlaying)gear.Stop();return;}
            gear.pitch=GearPitch*turn;gear.volume=GearVolume*Mathf.Clamp01(turn)*(.6f+.4f*Mathf.Max(load[0],load[1]));
            if(!gear.isPlaying && gear.isActiveAndEnabled){gear.time=UnityEngine.Random.Range(0f,gear.clip.length*.95f);gear.Play();}
        }
        // Igniters and starter outside, next to the engine. The native start-up clip in the cockpit is only heard there.
        void Light(int i)
        {
            var s=shot[i];var e=engines[i];
            if(!s || !e || !light)return;
            bool wanted=aircraft.Ignition && e.IsOperable() && e.startedAmount>0f && e.startedAmount<1f && e.RPMRatio<.8f;
            if(wanted && !lighting[i] && e.startedAmount<.2f && e.RPMRatio<.3f)
            {
                lighting[i]=true;
                if(s.isActiveAndEnabled){s.Stop();s.clip=light;s.pitch=i==0?1f:.96f;s.volume=.55f;s.Play();}
            }
            else if(!wanted && lighting[i])
            {
                // Aborted or running: fade it out.
                s.volume=Mathf.MoveTowards(s.volume,0f,.5f*Time.deltaTime);
                if(s.volume<=0f || !s.isPlaying){s.Stop();lighting[i]=false;}
            }
        }
    }
}
