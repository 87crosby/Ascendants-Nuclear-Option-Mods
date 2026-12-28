// Decision tables without any game type: Tests/ControlTables walks every (state, event) pair.
namespace AerialRefuel
{
    /// <summary>Transit: to the track. Track: racetrack. Evade: away from a missile. Retract: straight until the boom is in.
    /// Land: the native landing state flies. Leave: no runway, flies out over the edge of the map. Down: crew out, nothing to do.</summary>
    public enum TankerMode { Transit, Track, Evade, Retract, Land, Leave, Down }
    public enum TankerEvent { OnStation, Threat, Clear, GoHome, BoomIn, Aborted, RunwayLost, RunwayFound, CrewOut }

    public sealed class TankerBrain
    {
        public TankerMode Mode { get; private set; }=TankerMode.Transit;
        /// <summary>Set once the tanker has to go home; it never goes back to work after that.</summary>
        public bool Home { get; private set; }
        public int Aborts { get; private set; }
        public bool Apply(TankerEvent ev,bool runway)
        {
            if(ev==TankerEvent.GoHome)Home=true;
            if(ev==TankerEvent.Aborted&&Mode==TankerMode.Land)Aborts++;
            var next=Next(Mode,ev,runway,Home);bool changed=next!=Mode;Mode=next;return changed;
        }
        /// <summary>Land is only reached from Retract, with the boom in and an own runway in reach: without one the native landing state ejects the crew.</summary>
        public static TankerMode Next(TankerMode mode,TankerEvent ev,bool runway,bool home)
        {
            if(mode==TankerMode.Down||ev==TankerEvent.CrewOut)return TankerMode.Down;
            TankerMode work=home?(runway?TankerMode.Retract:TankerMode.Leave):TankerMode.Transit;
            switch(ev)
            {
                case TankerEvent.Threat:return mode==TankerMode.Land?TankerMode.Land:TankerMode.Evade;
                case TankerEvent.Clear:return mode==TankerMode.Evade?work:mode;
                case TankerEvent.OnStation:return mode==TankerMode.Transit?TankerMode.Track:mode;
                case TankerEvent.GoHome:return mode==TankerMode.Land||mode==TankerMode.Evade?mode:runway?TankerMode.Retract:TankerMode.Leave;
                case TankerEvent.BoomIn:return mode!=TankerMode.Retract?mode:runway?TankerMode.Land:TankerMode.Leave;
                case TankerEvent.Aborted:return mode==TankerMode.Land?work:mode;
                case TankerEvent.RunwayLost:return mode==TankerMode.Land||mode==TankerMode.Retract?TankerMode.Leave:mode;
                case TankerEvent.RunwayFound:return mode==TankerMode.Leave&&home?TankerMode.Retract:mode;
            }
            return mode;
        }
    }

    /// <summary>What one AI tanker counts as for its side (D14).</summary>
    public enum TankerDuty { None, Serving, Returning }

    /// <summary>When a player's call may put a new tanker into the air (D14, D16).</summary>
    public static class CallRules
    {
        /// <summary>Called tankers on their way home that may still be up while a new one comes.</summary>
        public const int MaxReturning=1;
        /// <summary>A tanker that is dry, going home or landing serves nobody. One flown by a player is no tanker on call.</summary>
        public static TankerDuty Duty(bool working,bool player,bool goingHome,bool landing)=>!working||player?TankerDuty.None:goingHome||landing?TankerDuty.Returning:TankerDuty.Serving;
        /// <summary>null = a new tanker may come. serving: AI tankers of the side at work, whoever paid them. returning: called ones on the way home.</summary>
        public static string Against(int serving,int returning,float pauseLeft)=>serving>0?"serving":pauseLeft>0f?"pause":returning>MaxReturning?"returning":null;

        // ---- the caller ----
        public const string TakeOff="Take off first, then call the tanker",TooSlow="Too slow for a tanker, speed up first",Full="Tanks are full";
        /// <summary>Stands or rolls on the ground. ground: radar altitude. A fast aircraft low over the sea is no parked one.</summary>
        public static bool Down(float ground,float speed)=>ground<20f&&speed<40f;
        /// <summary>Why a player's call is no use now, null = go on. level: 0..1.</summary>
        public static string Refuse(float ground,float speed,float level)=>Down(ground,speed)?TakeOff:speed<40f?TooSlow:level>.97f?Full:null;
        /// <summary>Seconds on the ground after which a player's session ends.</summary>
        public const float ParkTime=10f;

        // ---- a tanker flown by a player ----
        /// <summary>Receivers come only to a tanker inside these limits: metres above ground and sea, m/s true.</summary>
        public const float ServiceGround=500f,ServiceHeight=2000f,ServiceFast=210f,ServiceSlack=5f;
        public const string Climb="CLIMB 2000M",Low="TOO LOW",SlowDown="SLOW DOWN",SpeedUp="SPEED UP";
        /// <summary>What the tanker's pilot has to change before a receiver comes, null = nothing.</summary>
        public static string Service(float ground,float altitude,float speed,float slowest)=>!(altitude>ServiceHeight)?Climb:!(ground>ServiceGround)?Low:!(speed<ServiceFast)?SlowDown:!(speed>slowest-ServiceSlack)?SpeedUp:null;
    }

    public enum ReceiverEvent { InTrail, SlotFree, SlotLost, Steady, OnRail, Contact, Unsteady, Ended, Threat, TankerGone, Timeout, CrewOut, Clear }

    public static class ReceiverRules
    {
        /// <summary>None = give the aircraft back to its native pilot state.</summary>
        public static ReceiverPhase Next(ReceiverPhase phase,ReceiverEvent ev,bool served)
        {
            if(phase==ReceiverPhase.None)return ReceiverPhase.None;
            switch(ev)
            {
                case ReceiverEvent.CrewOut:case ReceiverEvent.Threat:case ReceiverEvent.TankerGone:return ReceiverPhase.None;
                case ReceiverEvent.Ended:case ReceiverEvent.Timeout:return ReceiverPhase.Leave;
                case ReceiverEvent.Clear:return phase==ReceiverPhase.Leave?ReceiverPhase.None:phase;
            }
            if(phase==ReceiverPhase.Leave)return ReceiverPhase.Leave;
            switch(ev)
            {
                case ReceiverEvent.InTrail:return phase==ReceiverPhase.Called||phase==ReceiverPhase.Join?(served?ReceiverPhase.PreContact:ReceiverPhase.Wait):phase;
                case ReceiverEvent.SlotFree:return phase==ReceiverPhase.Wait&&served?ReceiverPhase.PreContact:phase;
                case ReceiverEvent.SlotLost:return phase==ReceiverPhase.PreContact||phase==ReceiverPhase.Close?ReceiverPhase.Wait:phase;
                case ReceiverEvent.Steady:return phase==ReceiverPhase.PreContact&&served?ReceiverPhase.Close:phase;
                case ReceiverEvent.Unsteady:return phase==ReceiverPhase.Close?ReceiverPhase.PreContact:phase;
                case ReceiverEvent.Contact:return phase==ReceiverPhase.Close||phase==ReceiverPhase.PreContact?ReceiverPhase.Contact:phase;
            }
            return phase;
        }
    }

    /// <summary>When the rail law may take a receiver over from the native autopilot, which brakes much harder than the rail does.</summary>
    public static class JoinRules
    {
        /// <summary>true = the rail can still stop at its goal. It starts with the real closure and changes its speed by .5 m/s2 at most in all directions together (FormationLaw,
        /// grip), so straight behind it needs closure squared metres; .8 leaves a fifth of the way. What goes into the way to the side is missing for the braking: the caller takes the
        /// side distance to the goal off. Below 6 m/s it always may. closure: m/s along the track, + = nearer. left: m from the receptacle to the goal along the track, less the side.</summary>
        public static bool CanStop(float closure,float left)=>closure<6f||closure*closure<.8f*left;
    }

    /// <summary>Notices a receiver on its way that comes no nearer, for example behind a player's tanker that has become too fast for it.
    /// Only the chase from behind on about the same course counts: turns of the tanker and the way round from ahead do not.</summary>
    public sealed class JoinWatch
    {
        public const float Patience=150f,Progress=200f;     // s, m
        float far,clock;                                    // farthest since the last progress: a turn of the tanker can add kilometres
        public bool Stalled(float range,bool chase,float dt)
        {
            if(!chase){far=0f;return false;}                // the time already lost still counts
            if(range>far)far=range;
            if(range<far-Progress){far=range;clock=0f;}else clock+=dt;
            return clock>Patience;
        }
    }

    /// <summary>Facts about one AI aircraft and one tanker, for the demand rule of L51.</summary>
    public struct DemandFacts
    {
        public bool Plane,Combat,Threat,Attacking,OutOfAmmo,Eligible,TankerWorks,QueueFull;
        public float Level,Trigger;                 // 0..1
        public float Distance;                      // m
        public float TopSpeed,TrackSpeed;           // m/s
        public float Room,Givable;                  // kg
        public float FuelNeeded;                    // share of capacity burnt on the way
        public float PauseLeft;                     // s since the last try
    }

    public static class DemandRules
    {
        public const float Range=80000f,LeftOver=.10f;
        /// <summary>null = go to the tanker, else the reason against it (log only).</summary>
        public static string Against(in DemandFacts f)
        {
            if(!f.Plane||!f.Eligible)return "type";
            if(!f.Combat)return "state";
            if(!(f.Level<f.Trigger))return "fuel";
            if(f.PauseLeft>0f)return "pause";
            if(f.Threat)return "missile";
            if(f.Attacking)return "attack";
            if(f.OutOfAmmo)return "no weapons left";
            if(!f.TankerWorks)return "tanker";
            if(f.QueueFull)return "queue";
            if(!(f.Distance<Range))return "distance";
            if(f.Level-f.FuelNeeded<LeftOver)return "too little fuel for the way";
            if(f.Givable<.25f*f.Room||f.Givable<100f)return "tanker fuel";
            if(f.TopSpeed>0f&&f.TopSpeed<f.TrackSpeed*1.1f)return "speed";
            return null;
        }
        /// <summary>Speed the receiver has to beat: a player's tanker does not slow down for anybody, an AI tanker does (L47).</summary>
        public static float Pace(bool player,float speed,float top,float slowest,float normal)=>player?speed:TrackLaw.SpeedFor(top,slowest,normal);
        /// <summary>Share of the tanks burnt over a distance: endurance of 35 min at full dry power, .7 of it used (refuel-game 1.6).</summary>
        public static float Trip(float distance,float speed)=>distance/(speed<100f?100f:speed)/60f/50f;
    }
}
