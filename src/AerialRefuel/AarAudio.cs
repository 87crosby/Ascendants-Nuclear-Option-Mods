using System;
using UnityEngine;
using UnityEngine.Audio;

namespace AerialRefuel
{
    /// <summary>Sounds in the head of the player at this machine: contact and release clunk, disconnect and breakaway tones, flow hiss.</summary>
    public static class AarAudio
    {
        static GameObject holder; static AudioSource effects,tones,flow;
        static AudioClip contact,release,disconnect,breakaway,hiss;
        static RefuelSession heard; static bool wasContact,wasHeld; static float level,nextFault;

        public static void Tick()
        {
            float now=Time.unscaledTime; if(now<nextFault) return;
            try { Run(); } catch(Exception e) { AarLog.Once("sounds",e); nextFault=now+10f; }
        }
        static void Run()
        {
            var own=AarInput.Flown; RefuelSession s=null; BoomStation station=null;
            if(own&&Tankers.Authority) { station=Tankers.Station(own); s=station!=null?station.Session:Tankers.SessionOf(own); if(station==null&&s!=null) station=s.Station; }
            // An ended session is gone from the lists: judge the old one first.
            if(heard!=null&&(!ReferenceEquals(heard,s)||heard.Ended!=EndReason.None))
            {
                var why=heard.Ended; bool was=wasContact; heard=null; wasContact=wasHeld=false;
                if(own&&why!=EndReason.None)
                {
                    if(was) Play(false,ref release,Synth.Release,.8f);
                    if(why==EndReason.Breakaway) Play(true,ref breakaway,Synth.Breakaway,.7f); else if(was) Play(true,ref disconnect,Synth.Disconnect,.45f);
                }
            }
            if(s!=null&&s.Ended==EndReason.None)
            {
                heard=s;
                if(s.Contact&&!wasContact) Play(false,ref contact,Synth.Contact,1f);
                else if(!s.Contact&&wasContact) Play(false,ref release,Synth.Release,.8f);
                if(s.HeldOff&&!wasHeld) Play(true,ref breakaway,Synth.Breakaway,.7f);      // before contact: the session goes on
                wasContact=s.Contact; wasHeld=s.HeldOff;
            }
            float want=s!=null&&s.Contact&&station!=null&&station.Rate>.5f?Mathf.Clamp01(station.Rate/50f)*.16f*AarSettings.Volume:0f;
            if(want<=0f&&level<=0f) return;
            level=Mathf.MoveTowards(level,want,Time.unscaledDeltaTime*.15f);
            if(!Ready()) return;
            if(level>.0005f&&Time.timeScale>0f) { flow.volume=level; if(!flow.isPlaying) { flow.clip=Clip(ref hiss,Synth.Hiss,"hiss"); flow.Play(); } }
            else if(flow.isPlaying) { if(want<=0f) level=0f; flow.Stop(); }
        }
        static void Play(bool tone,ref AudioClip clip,Func<float[]> make,float volume)
        {
            if(AarSettings.Volume<=0f||!Ready()) return;
            (tone?tones:effects).PlayOneShot(Clip(ref clip,make,"sound"),volume*AarSettings.Volume);
        }
        static AudioClip Clip(ref AudioClip clip,Func<float[]> make,string name)
        {
            if(clip) return clip; var data=make(); clip=AudioClip.Create("AerialRefuel "+name,data.Length,1,Synth.Rate,false); clip.SetData(data,0); return clip;
        }
        static bool Ready()
        {
            if(holder) return true;
            var cam=SceneSingleton<CameraStateManager>.i; if(!cam) return false;
            holder=new GameObject("AerialRefuel sounds"); holder.transform.SetParent(cam.transform,false);
            // Same mixer groups as the game's own cockpit sounds, so its volume sliders and the cockpit filter apply.
            AudioMixerGroup effect=cam.cockpitRattle?cam.cockpitRattle.outputAudioMixerGroup:null,voice=null; var manager=SoundManager.i;
            if(manager) { if(!effect) effect=manager.EffectsMixer; voice=manager.InterfaceMixer; }
            effects=Source(effect); flow=Source(effect); flow.loop=true; tones=Source(voice?voice:effect); return true;
        }
        static AudioSource Source(AudioMixerGroup group) { var a=holder.AddComponent<AudioSource>(); a.playOnAwake=false; a.spatialBlend=0f; a.dopplerLevel=0f; a.bypassReverbZones=true; a.outputAudioMixerGroup=group; return a; }

        public static void Clear() { if(holder) UnityEngine.Object.Destroy(holder); holder=null; effects=tones=flow=null; heard=null; wasContact=wasHeld=false; level=0f; }
    }
}
