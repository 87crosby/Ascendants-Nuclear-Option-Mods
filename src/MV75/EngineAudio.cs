using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Audio;

namespace MV75
{
    /// <summary>
    /// Sound of two turboshafts and two three-bladed proprotors, made from stock clips.
    /// The native turbine loops stay (pitch and volume by gas generator speed and power). The native propeller loop is retuned here to the blade
    /// passing of this rotor: 21.5 Hz at 430 rpm, 18 Hz at 361 rpm in cruise. A second loop, the stock helicopter rotor, gives the blade slap in
    /// hover; it follows the disc load, grows while the aircraft sinks through its own wake and fades as the pylons go forward.
    /// Reads only this aircraft: rotor speed, thrust, pylon angle. A rotor that is torn off runs down with its own sound.
    /// </summary>
    public sealed class EngineAudio : MonoBehaviour
    {
        const float HoverRpm=430f,FullThrust=80000f;
        const float HumPitch=1.02f;                                 // Tara_PropExt has its tone at 105 Hz: fifth harmonic of the blade passing
        const float SlapPitch=1.17f;                                // CoaxHeli_RotorExt beats 18.4 times a second
        const float InnerHum=1.15f,InnerSlap=.42f;                  // the cabin clips are .8 and 2.2 times as loud as the outside ones

        public Aircraft aircraft;
        public Rotors rotors;
        public TurbineEngine[] engines=Array.Empty<TurbineEngine>();
        public ConstantSpeedProp[] props=Array.Empty<ConstantSpeedProp>();
        public AudioSource[] slap=Array.Empty<AudioSource>(),shot=Array.Empty<AudioSource>();
        public AudioClip slapOut,slapIn,light,strike;

        static readonly AccessTools.FieldRef<ConstantSpeedProp,AudioSource> PropAudio=AccessTools.FieldRefAccess<ConstantSpeedProp,AudioSource>("propAudio");
        static readonly AccessTools.FieldRef<ConstantSpeedProp,AudioClip> Inner=AccessTools.FieldRefAccess<ConstantSpeedProp,AudioClip>("interiorSound");
        static readonly AccessTools.FieldRef<TurbineEngine,float> Condition=AccessTools.FieldRefAccess<TurbineEngine,float>("condition");
        readonly AudioSource[] hum=new AudioSource[2],turbine=new AudioSource[2];
        readonly AudioClip[] cabin=new AudioClip[2];
        readonly float[] load=new float[2],struck=new float[2];
        readonly bool[] inside=new bool[2],lighting=new bool[2];

        internal static void Install(Aircraft a,Rotors rotors)
        {
            var c=a.gameObject.AddComponent<EngineAudio>();
            c.aircraft=a;c.rotors=rotors;c.props=rotors.props;c.engines=EngineVisuals.Engines(a);
            c.slap=new AudioSource[2];c.shot=new AudioSource[2];
            var shaft=StockParts.First<RotorShaft>(StockParts.Helicopter);
            var turbine=StockParts.First<TurbineEngine>(StockParts.Helicopter);
            AudioSource pattern=null;
            if(shaft)
            {
                c.slapOut=Fields.Get<AudioClip>(shaft,"exteriorSound");c.slapIn=Fields.Get<AudioClip>(shaft,"interiorSound");
                c.strike=Fields.Get<AudioClip>(shaft,"rotorStrikeSound");pattern=Fields.Get<AudioSource>(shaft,"rotorSource");
            }
            if(turbine)c.light=Fields.Get<AudioSource>(turbine,"startupAudio")?.clip;
            if(!c.slapOut || !c.slapIn || !c.light || !c.strike || !pattern)
                Log.Error("engine sound: a stock helicopter clip is missing, the MV-75 keeps the native propeller loop only");
            var moving=Fields.Get<List<AudioSource>>(a,"dopplerSounds");
            for(int i=0;i<2;i++)
            {
                if(pattern)
                {
                    // On the gimbal: it goes with the hub when the hub is lost.
                    c.slap[i]=Copy(pattern,rotors.gimbals[i],"MV75_Slap_"+(i==0?"L":"R"),c.slapOut,true,45f,2000f);
                    moving.Add(c.slap[i]);
                    c.shot[i]=Copy(pattern,c.engines[i].transform,"MV75_EngineEvents_"+(i==0?"L":"R"),c.light,false,14f,420f);
                    c.shot[i].dopplerLevel=0f;
                }
                Fields.Set(c.engines[i],"volume",.55f);             // two of them instead of four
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
            for(int i=0;i<2;i++)
            {
                hum[i]=PropAudio(props[i]);cabin[i]=Inner(props[i]);turbine[i]=engines[i].GetComponent<AudioSource>();
            }
            engines[0].OnEngineDisable+=StopLeft;engines[1].OnEngineDisable+=StopRight;
            props[0].OnBladeDamage+=StrikeLeft;props[1].OnBladeDamage+=StrikeRight;
        }
        void OnDestroy()
        {
            if(engines.Length<2 || props.Length<2)return;
            if(engines[0])engines[0].OnEngineDisable-=StopLeft;
            if(engines[1])engines[1].OnEngineDisable-=StopRight;
            if(props[0])props[0].OnBladeDamage-=StrikeLeft;
            if(props[1])props[1].OnBladeDamage-=StrikeRight;
        }
        void StopLeft()=>Bang(0,.62f,.9f);
        void StopRight()=>Bang(1,.62f,.9f);
        void StrikeLeft()=>Strike(0);
        void StrikeRight()=>Strike(1);
        void Strike(int i)
        {
            // A blade that eats itself away on the ground reports many hits a second.
            if(Time.time<struck[i]+.18f || !props[i] || props[i].RPM<30f)return;
            struck[i]=Time.time;Bang(i,1f,.8f);
        }
        void Bang(int i,float pitch,float volume)
        {
            var s=shot[i];
            if(!s || !strike || !s.isActiveAndEnabled)return;
            lighting[i]=false;
            s.Stop();s.clip=strike;s.pitch=pitch;s.volume=volume;s.Play();
        }

        // After Update, in which the native propeller has written its own pitch and volume.
        void LateUpdate()
        {
            float dt=Time.deltaTime;
            if(dt<=0f || !aircraft)return;
            float forward=Mathf.Clamp01(rotors.Angle/90f),speed=aircraft.speed;
            float sink=aircraft.rb?-aircraft.rb.velocity.y:0f;
            // Blade slap in a slow descent: the rotor meets the tip vortices it has just shed.
            float wake=Mathf.Clamp01((sink-1f)/3f)*Mathf.Clamp01((12f-sink)/4f)*Mathf.Clamp01(speed/12f)*Mathf.Clamp01((70f-speed)/20f)*(1f-forward);
            for(int i=0;i<2;i++)
            {
                var p=props[i];
                if(!p)continue;
                float turn=p.RPM/HoverRpm;
                load[i]=Mathf.Lerp(load[i],Mathf.Clamp01(Mathf.Abs(p.GetThrust())/FullThrust),Mathf.Min(1f,3f*dt));
                float whole=Mathf.Clamp01(turn);whole*=whole;
                bool cockpit=hum[i] && hum[i].clip==cabin[i];
                if(hum[i])
                {
                    hum[i].pitch=HumPitch*turn*(.98f+.04f*load[i]);
                    hum[i].volume=whole*(.30f+.25f*load[i]+.40f*forward*Mathf.Clamp01(speed/110f))*(cockpit?InnerHum:1f);
                }
                var s=slap[i];
                if(s)
                {
                    if(cockpit!=inside[i])
                    {
                        inside[i]=cockpit;
                        bool on=s.isPlaying;
                        s.clip=cockpit?slapIn:slapOut;
                        if(on)Loop(s);
                    }
                    s.pitch=SlapPitch*turn;
                    s.volume=whole*((.25f+.60f*load[i])*Mathf.Lerp(1f,.12f,forward)+.35f*wake)*(cockpit?InnerSlap:1f);
                    if(p.RPM>6f){if(!s.isPlaying && s.isActiveAndEnabled)Loop(s);}
                    else if(p.RPM<3f && s.isPlaying)s.Stop();
                }
                Light(i);
                // A damaged engine that still runs surges: its note hunts five times a second, the more the worse it is.
                var e=engines[i];
                // Beyond 1 km the game no longer writes pitch and volume of the turbine, so factors would pile up on the old values. Exactly 1 is
                // what the targeting camera sets for a target (TargetCam), and TurbineEngine wants more than 1.
                if(e && turbine[i] && aircraft.displayDetail>1f && e.IsOperable())
                {
                    float ill=1f-Condition(e);
                    if(ill>.2f)
                    {
                        float beat=Mathf.Sin(Time.time*(27f+4f*i));
                        turbine[i].pitch*=1f+.05f*ill*beat;turbine[i].volume*=1f-.35f*ill*Mathf.Max(0f,beat);
                    }
                }
            }
        }
        static void Loop(AudioSource s){s.time=UnityEngine.Random.Range(0f,s.clip.length*.95f);s.Play();}
        // Igniters and starter outside, next to the nacelle. The native start-up clip in the cockpit is only heard there.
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
