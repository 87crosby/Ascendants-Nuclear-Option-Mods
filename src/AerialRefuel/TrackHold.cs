using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace AerialRefuel
{
    /// <summary>Speed, height and racetrack of one tanker, for the AI state and for a player who lets go of the stick (key J).</summary>
    public sealed class TrackHold
    {
        const float Release=.15f;                   // stick of a player that ends the hold
        static readonly Dictionary<Aircraft,TrackHold> held=new Dictionary<Aircraft,TrackHold>();
        static readonly List<Aircraft> gone=new List<Aircraft>();

        public readonly TrackLaw Law=new TrackLaw();
        public readonly Racetrack Path=new Racetrack();
        public GlobalPosition Centre;
        public float Height,Speed;                  // above sea level, true airspeed
        float refresh,throttle;bool ready;

        public void Reset(){ready=false;}
        public void Place(GlobalPosition centre,float axis,float heading,Aircraft a,float leg=Racetrack.Leg,int side=-1)
        {
            Centre=centre;Path.Axis=axis;Path.Length=leg;Path.Side=side;
            Vector3 off=a.GlobalPosition()-centre;Path.Start(Along(off),heading);
        }
        Vector3 Axis(){float r=Path.Axis*Mathf.Deg2Rad;return new Vector3(Mathf.Sin(r),0f,Mathf.Cos(r));}
        float Along(Vector3 off)=>Vector3.Dot(off,Axis());

        /// <summary>Bank for the racetrack. stretch: a receiver is close in; the leg grows, but the turn comes early enough to stay clear of the edge of the map.</summary>
        public float TrackBank(Aircraft a,bool stretch)
        {
            Vector3 off=a.GlobalPosition()-Centre,d=Axis(),v=a.rb.linearVelocity;
            float speed=Mathf.Max(100f,a.speed);Vector2 half=MapHalf();var p=a.GlobalPosition();
            const float lead=TurnCall.Lead;
            return Path.Bank(Vector3.Dot(off,d),Vector3.Dot(off,new Vector3(d.z,0f,-d.x)),TrackLaw.Course(v),TrackLaw.Radius(speed),stretch,TrackPlanner.EdgeAhead(p.x,p.z,v,speed,half.x,half.y,Path.Side),
                lead*speed,TrackPlanner.EdgeAhead(p.x+lead*v.x,p.z+lead*v.z,v,speed,half.x,half.y,Path.Side));
        }
        /// <summary>Half the size of the loaded map, x and z.</summary>
        public static Vector2 MapHalf()
        {
            var l=NetworkSceneSingleton<LevelInfo>.i;var m=l!=null?l.LoadedMapSettings:null;const float usual=40960f;if(m==null)return new Vector2(usual,usual);
            return new Vector2(m.MapSize.x>10000f?.5f*m.MapSize.x:usual,m.MapSize.y>10000f?.5f*m.MapSize.y:usual);
        }

        /// <summary>Raw stick for this step. The caller runs the control filter.</summary>
        public bool Command(Aircraft a,float bank,float dt)
        {
            if(a==null||a.rb==null)return false;var c=a.GetInputs();if(c==null)return false;
            if(!ready){Law.Reset(Airframe.Guess(a),c.throttle);refresh=2f;ready=true;}
            else if((refresh-=dt)<=0f){refresh=2f;Law.Inner.Refresh(Airframe.Guess(a));}
            var body=new BodyPose(a);var p=body.Position;
            // Ground below counts more than the chosen height.
            float want=Mathf.Max(Height,p.GlobalY()+1200f-Mathf.Max(0f,a.radarAlt));
            var s=Law.Step(Airframe.Read(a,body.Rotation),want-p.GlobalY(),Speed,bank,dt);
            if(!Airframe.Finite(s)){ready=false;return false;}
            Airframe.Write(c,s);throttle=c.throttle;return true;
        }

        // ---- player ----
        public static bool On(Aircraft a)=>!ReferenceEquals(a,null)&&held.ContainsKey(a);
        public static bool Set(Aircraft a,bool on,out string text)
        {
            text=null;if(ReferenceEquals(a,null))return false;
            if(!on){if(held.Remove(a))text="Track hold off";return false;}
            var spec=Tankers.SpecOf(a);
            if(spec==null||a==null||a.rb==null||!a.LocalSim)return false;
            if(a.radarAlt<spec.MinDeployAltitude||a.gearState!=LandingGear.GearState.LockedRetracted){text="Track hold: gear up and above "+UnitConverter.AltitudeReading(spec.MinDeployAltitude);return false;}
            float speed=Mathf.Clamp(a.speed,spec.MinSpeed,240f),heading=TrackLaw.Course(a.rb.linearVelocity);
            var h=new TrackHold{Height=a.transform.position.GlobalY(),Speed=speed};h.Law.ClimbLimit=3f;
            Vector3 d=new Vector3(Mathf.Sin(heading*Mathf.Deg2Rad),0f,Mathf.Cos(heading*Mathf.Deg2Rad));
            h.Place(a.GlobalPosition()+d*(Racetrack.Leg*.5f),heading,heading,a);
            held[a]=h;text="Track hold "+UnitConverter.SpeedReading(speed)+", "+UnitConverter.AltitudeReading(h.Height)+(speed<CallRules.ServiceFast?"":". No receiver comes above "+Director.FastText);return true;
        }
        internal static void Clear()=>held.Clear();

        /// <summary>In front of the control filter: true when the hold wrote the stick.</summary>
        static void Steer(Aircraft a)
        {
            if(!held.TryGetValue(a,out var h))return;
            var c=a.GetInputs();
            if(a.disabled||a.Player==null||!a.LocalSim||c==null){held.Remove(a);return;}
            if(Mathf.Abs(c.pitch)>Release||Mathf.Abs(c.roll)>Release||Mathf.Abs(c.yaw)>Release||a.gearDeployed||a.IsAutoHoverEnabled())
            {
                held.Remove(a);AarText.Show(a,"Track hold off");return;
            }
            var st=AAR.Station(a);bool attached=false;
            if(st!=null)for(int i=0;i<st.Sessions.Count;i++)attached|=ReceiverRefuelState.CloseIn(st.Sessions[i]);
            h.Law.ClimbLimit=attached?1.5f:3f;
            if(!h.Command(a,h.TrackBank(a,attached),Time.fixedDeltaTime))held.Remove(a);
        }

        [HarmonyPatch(typeof(Aircraft),nameof(Aircraft.FilterInputs))]
        static class FilterPatch
        {
            [HarmonyPriority(Priority.Low)]
            static void Prefix(Aircraft __instance)
            {
                if(held.Count==0)return;                // runs for every aircraft in every step
                try{Steer(__instance);}catch(Exception e){AarLog.Once("track hold",e);held.Remove(__instance);}
            }
        }
        // The game writes the lever into the controls in every drawn frame. Without this the engines and the air brake could read an
        // idle lever between two physics steps of a hold that adds thrust. The lever counts again as soon as the hold ends.
        [HarmonyPatch(typeof(PilotPlayerState),nameof(PilotPlayerState.UpdateState))]
        static class LeverPatch
        {
            static void Postfix(Pilot pilot)
            {
                if(held.Count==0||pilot==null||ReferenceEquals(pilot.aircraft,null))return;
                if(held.TryGetValue(pilot.aircraft,out var h)&&h.ready&&pilot.aircraft.GetInputs() is ControlInputs c)c.throttle=h.throttle;
            }
        }
        internal static void Sweep()
        {
            if(held.Count==0)return;gone.Clear();
            foreach(var p in held)if(p.Key==null||p.Key.disabled)gone.Add(p.Key);
            for(int i=0;i<gone.Count;i++)held.Remove(gone[i]);
        }
    }
}
