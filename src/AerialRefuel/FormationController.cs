using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AerialRefuel
{
    /// <summary>Game side of the flight laws: poses and response of an aircraft in, control inputs out.</summary>
    internal static class Airframe
    {
        sealed class FilterValues { public bool Works; public float G,Corner,Roll,RollSpeed; }
        static readonly Dictionary<string,FilterValues> filters=new Dictionary<string,FilterValues>(StringComparer.OrdinalIgnoreCase);

        public static Motion Read(Aircraft a,Quaternion rotation)
        {
            var m=new Motion{Velocity=a.rb.linearVelocity,Wind=a.GetWindVelocity(),Forward=rotation*Vector3.forward,Up=rotation*Vector3.up};
            var body=a.CockpitRB();var w=(body!=null?body:a.rb).angularVelocity;      // the stock filter controls the cockpit's rate
            m.Rates=new Vector3(Vector3.Dot(w,m.Right),Vector3.Dot(w,m.Up),Vector3.Dot(w,m.Forward));
            return m;
        }

        static float Field(object o,string name,float fallback)
        {
            var f=AccessTools.Field(o.GetType(),name);return f!=null&&f.GetValue(o) is float v&&!float.IsNaN(v)&&v>0f?v:fallback;
        }
        static FilterValues Filter(Aircraft a)
        {
            string key=a.definition!=null&&a.definition.jsonKey!=null?a.definition.jsonKey:a.name;
            if(filters.TryGetValue(key,out var v))return v;
            v=new FilterValues();
            try
            {
                var c=a.GetControlsFilter();var fly=c!=null?c.GetFlyByWire():null;
                if(fly!=null&&fly.Enabled){v.G=Field(fly,"gLimitPositive",5f);v.Corner=Field(fly,"cornerSpeed",150f);v.Roll=Field(fly,"maxRollAngularVel",3f);v.RollSpeed=Field(fly,"maxRollSpeed",1f);v.Works=true;}
            }
            catch(Exception e){AarLog.Once("control filter "+key,e);}
            return filters[key]=v;
        }

        /// <summary>First guess from the control filter (ControlsFilter.cs FlyByWire.Filter) and the engines. Not for every step: it walks all parts.</summary>
        public static Response Guess(Aircraft a)
        {
            var r=Response.Default;
            try
            {
                var f=Filter(a);float v=Mathf.Max(60f,a.speed),mass=Mathf.Max(500f,a.GetMass());
                if(f.Works)
                {
                    float q=v*v*a.airDensity/(f.Corner*f.Corner*1.225f);
                    r.PitchRate=f.G*9.81f/Mathf.Max(v,.75f*f.Corner)*(q<1f?Mathf.Clamp(q,.3f,1f):1f);
                    r.RollRate=.5f*f.Roll*Mathf.Clamp(q/f.RollSpeed,.5f,1f);
                }
                // Static thrust; about half of it is left at 180 m/s and 5,500 m.
                if(a.GetMaxThrust(out float thrust)&&thrust>0f)r.Thrust=Mathf.Clamp(.55f*thrust/mass,.6f,12f);
                r.MaxBank=(mass>60000f?30f:35f)*Mathf.Deg2Rad;
            }
            catch(Exception e){AarLog.Once("response guess",e);}
            r.PitchRate=Mathf.Clamp(r.PitchRate,.03f,1.5f);r.RollRate=Mathf.Clamp(r.RollRate,.1f,4f);
            return r;
        }

        public static bool Finite(in Stick s){float x=s.Pitch+s.Roll+s.Yaw+s.Throttle+s.Brake;return !float.IsNaN(x)&&!float.IsInfinity(x);}
        /// <summary>Writes the raw stick. The caller runs FilterInputs once afterwards, or sits in front of it.</summary>
        public static void Write(ControlInputs c,in Stick s){c.pitch=s.Pitch;c.roll=s.Roll;c.yaw=s.Yaw;c.throttle=s.Throttle;c.brake=s.Brake;}
    }

    /// <summary>Equal acceleration on every rigidbody of one aircraft (L51 station assist). The list is rebuilt once a second, and at once when the game joins the parts into one body or splits them.</summary>
    internal sealed class StationAssist
    {
        readonly List<Rigidbody> bodies=new List<Rigidbody>(48);float left;bool whole;
        public void Push(Aircraft a,Vector3 accel,float dt)
        {
            if(accel==Vector3.zero||a==null)return;
            if((left-=dt)<=0f||whole!=a.simplePhysics){left=1f;whole=a.simplePhysics;Collect(a);}
            for(int i=0;i<bodies.Count;i++){var b=bodies[i];if(b!=null&&!b.isKinematic)b.AddForce(accel,ForceMode.Acceleration);}
        }
        void Collect(Aircraft a)
        {
            bodies.Clear();if(a.rb!=null)bodies.Add(a.rb);var parts=a.GetAllParts();if(parts==null)return;
            for(int i=0;i<parts.Count;i++){var p=parts[i];if(p==null||p.IsDetached())continue;var b=p.rb;if(b!=null&&!bodies.Contains(b))bodies.Add(b);}
        }
    }

    /// <summary>Flies one receiver on the rail behind one tanker. One call per physics step; it runs the control filter itself.</summary>
    public sealed class FormationController
    {
        public readonly FormationLaw Law=new FormationLaw();
        readonly StationAssist push=new StationAssist();float refresh;bool ready;

        public void Reset(){ready=false;}

        /// <summary>false = nothing was written (someone is gone); the caller has to fly on its own.</summary>
        /// <param name="target">offset from the nominal contact point: x right, y up, z forward along the track</param>
        /// <param name="cap">rail speed, m/s</param><param name="assist">limit of the station assist, m/s2</param>
        public bool Fly(Aircraft receiver,Aircraft tanker,Vector3 contact,Vector3 receptacle,Vector3 target,float cap,float assist,float dt)
        {
            if(!Sample(receiver,tanker,contact,receptacle,out var pair))return false;
            var c=receiver.GetInputs();if(c==null)return false;
            if(!ready){Law.Reset(Airframe.Guess(receiver),c.throttle);refresh=2f;ready=true;}
            else if((refresh-=dt)<=0f){refresh=2f;Law.Inner.Refresh(Airframe.Guess(receiver));}
            var s=Law.Step(pair,target,cap,assist,dt);
            if(!Airframe.Finite(s)){ready=false;return false;}
            Airframe.Write(c,s);receiver.FilterInputs();push.Push(receiver,Law.Assist,dt);
            return true;
        }

        /// <summary>Assist alone, for a player who flies himself (PlayerAssist, off by default).</summary>
        internal void AssistOnly(RefuelSession s,float limit,float dt)
        {
            if(limit<=0f||!s.Measured||s.Station==null||s.Station.Tanker==null)return;
            var help=BoomLaw.Help(s.Error,s.ErrorRate,s.HeldOff,s.Contact,limit);
            if(help!=Vector3.zero)push.Push(s.Receiver,new BodyPose(s.Station.Tanker).Rotation*help,dt);
        }

        internal static bool Sample(Aircraft receiver,Aircraft tanker,Vector3 contact,Vector3 receptacle,out PairSample pair)
        {
            pair=default;
            if(receiver==null||tanker==null||receiver.rb==null||tanker.rb==null)return false;
            var r=new BodyPose(receiver);var t=new BodyPose(tanker);
            pair.Receiver=Airframe.Read(receiver,r.Rotation);pair.Tanker=Airframe.Read(tanker,t.Rotation);pair.Delta=t.Position-r.Position;pair.Contact=contact;pair.Receptacle=receptacle;
            return true;
        }
    }
}
