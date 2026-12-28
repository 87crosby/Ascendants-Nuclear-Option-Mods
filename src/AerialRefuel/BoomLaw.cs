using UnityEngine;

// State machine of one boom. Pure: plain numbers in, state and pose out, no game type. BoomStation feeds it, the tests feed it with fakes.
namespace AerialRefuel
{
    /// <summary>What the boom may know in one physics step.</summary>
    public struct BoomInput
    {
        public bool TankerAlive,BoomAlive,GearUp,Order;         // Order = boom out wanted
        public float RadarAltitude;
        public bool Served;                                     // a session holds the boom
        public bool ReceiverAlive,CrewAboard,PointAlive,Player; // PointAlive = the part that owns the receptacle is attached
        public bool MayLatch;                                   // phase of the session allows contact
        public Vector3 Point,Rate;                              // receptacle in the tanker root frame, metres and m/s
    }

    public sealed class BoomLaw
    {
        // Latch and disconnect rules (L40).
        public const float LatchTime=.5f,LatchSpeedAi=.8f,LatchSpeedPlayer=1.5f,ContactReach=.25f,MaxClosureContact=1.5f,BreakawayClosure=2f,BreakawayRange=15f,ReleaseTime=1.5f,FlashTime=4f;
        // A player who breaks away before contact keeps his session (D15): the boom is offered again from here.
        public const float RetryBehind=15f,RetryClosure=1f,RetryPoint=20f;
        const float LowerExtendFrom=12f;                        // the tube runs out only when it is clear of the tail cone
        public readonly TankerSpec Spec;
        public BoomState State { get; private set; }=BoomState.Stowed;
        public BoomPose Pose { get; private set; }
        /// <summary>Pose one step ago, for drawing between two physics steps.</summary>
        public BoomPose Before { get; private set; }
        /// <summary>deg/s, deg/s, m/s of the last step.</summary>
        public BoomPose Speed { get; private set; }
        public float BoxScale=1f;
        /// <summary>Receptacle pose seen from the hinge, valid while a session is served.</summary>
        public BoomPose Target { get; private set; }
        public bool InBox { get; private set; }
        /// <summary>Director lights flash after a breakaway.</summary>
        public bool Flash=>flash>0f||Held;
        /// <summary>The player broke away without contact and is not back behind the contact point yet: no latch until then.</summary>
        public bool Held { get; private set; }
        float latch,rest,flash;

        public BoomLaw(TankerSpec spec){ Spec=spec; Pose=Before=BoomMath.Stow(spec); }

        /// <summary>Boom out is allowed now. Order alone never brings it out near the ground (L41).</summary>
        public static bool MayDeploy(TankerSpec s,in BoomInput i)=>i.Order&&i.TankerAlive&&i.BoomAlive&&i.GearUp&&i.RadarAltitude>s.MinDeployAltitude;
        /// <summary>customAxis1: only the band .70-.80 means out. The native pilots write 0, .5, 1 and ramps between.</summary>
        public static bool AxisOut(float customAxis1)=>customAxis1>=.70f&&customAxis1<=.80f;
        public const float AxisValue=.75f;

        /// <summary>One physics step. The result is the reason to end the served session, None = go on. Fuel limits come from FuelTransfer, not from here.</summary>
        public EndReason Step(in BoomInput i,float dt)
        {
            if(!(dt>0f)) return EndReason.None;
            if(flash>0f) flash-=dt;
            Before=Pose; var end=EndReason.None;
            if(!i.BoomAlive)
            {
                InBox=false; latch=0f; Speed=default;
                State=BoomState.Broken; return !i.Served?EndReason.None:i.TankerAlive?EndReason.BoomLost:EndReason.TankerLost;
            }
            if(State==BoomState.Broken) State=BoomState.Raising;
            if(i.Served) end=Judge(i); else { InBox=Held=false; latch=0f; }
            if(end!=EndReason.None)
            {
                Release(end);
            }
            else if(!i.Served&&(State==BoomState.Contact||State==BoomState.Track)) Let();
            if(i.TankerAlive) Move(i,end,dt);                   // a dead tanker keeps the last pose until it is gone
            Speed=new BoomPose((Pose.Elevation-Before.Elevation)/dt,(Pose.Azimuth-Before.Azimuth)/dt,(Pose.Extension-Before.Extension)/dt);
            return end;
        }
        /// <summary>The station ended the session for another reason (full, reserve, key).</summary>
        public void Release(EndReason why)
        {
            bool away=why==EndReason.Breakaway; if(away) flash=FlashTime;
            if(State==BoomState.Contact||State==BoomState.Track||away&&State==BoomState.Trail) Let();
            latch=0f; Held=false;
        }
        void Let(){ State=BoomState.Release; rest=ReleaseTime; latch=0f; InBox=false; }

        EndReason Judge(in BoomInput i)
        {
            if(!i.TankerAlive) return EndReason.TankerLost;
            if(!i.ReceiverAlive||!i.CrewAboard) return EndReason.ReceiverLost;
            if(!i.PointAlive) return EndReason.Ineligible;
            if(!Finite(i.Point)||!Finite(i.Rate)) return EndReason.ReceiverLost;
            Target=BoomMath.Solve(Spec,i.Point); InBox=BoomMath.Inside(BoomMath.Capture(Spec,BoxScale),Target);
            bool contact=State==BoomState.Contact;
            if((contact||State==BoomState.Track)&&!MayDeploy(Spec,i)) return i.Order?EndReason.Track:EndReason.TankerBreak;
            // Breakaway: closing fast near the tail, or the receiver ahead of the inner telescope limit; climbing fast counts in contact only (D15). Forward is +z of the root frame.
            // On the boom the lower closure counts: every overrun passes through it first, so it must not end as a mere boom limit.
            Vector3 off=i.Point-BoomMath.Nominal(Spec);
            if(Held&&off.z<=-RetryBehind&&i.Rate.z<RetryClosure) Held=false;
            if(i.MayLatch&&off.magnitude<BreakawayRange&&(i.Rate.z>(contact?MaxClosureContact:BreakawayClosure)||contact&&i.Rate.y>BreakawayClosure||Target.Extension<Spec.MinExtension))
            {
                if(contact||!i.Player) return EndReason.Breakaway;
                if(!Held){ Held=true; flash=FlashTime; if(State==BoomState.Track||State==BoomState.Trail) Let(); }
            }
            if(Held) InBox=false;
            if(contact&&!BoomMath.Inside(BoomMath.Hard(Spec),Target)) return EndReason.Limit;
            return EndReason.None;
        }

        void Move(in BoomInput i,EndReason end,float dt)
        {
            bool may=MayDeploy(Spec,i),serve=i.Served&&end==EndReason.None; var s=Spec; var trail=BoomMath.Trail(s);
            switch(State)
            {
                case BoomState.Stowed:
                    Pose=BoomMath.Stow(s); if(may) State=BoomState.Lowering; break;
                case BoomState.Lowering:
                    if(!may){ State=BoomState.Raising; break; }
                    Pose=BoomMath.Slew(Pose,new BoomPose(trail.Elevation,0f,Pose.Elevation>=LowerExtendFrom?trail.Extension:0f),s.StowRate,s.ExtendRate,dt);
                    if(Near(Pose,trail)) State=BoomState.Trail; break;
                case BoomState.Trail:
                    if(!may){ State=BoomState.Raising; break; }
                    Pose=BoomMath.Slew(Pose,trail,s.SlewRate,s.ExtendRate,dt);
                    if(serve&&i.MayLatch&&InBox&&i.Rate.magnitude<(i.Player?LatchSpeedPlayer:LatchSpeedAi)) latch+=dt; else latch=0f;
                    if(latch>=LatchTime) State=BoomState.Track; break;
                case BoomState.Track:
                    // Not a disconnect: nobody was connected. The boom goes back to trail and tries again.
                    if(!serve||Held||!BoomMath.Inside(BoomMath.Hard(s),Target)||!i.MayLatch||i.Rate.magnitude>LatchSpeedPlayer+.5f){ State=BoomState.Trail; latch=0f; break; }
                    Pose=BoomMath.Slew(Pose,Target,s.SlewRate,s.ExtendRate,dt);
                    if((BoomMath.Tip(s,Pose)-i.Point).magnitude<ContactReach){ State=BoomState.Contact; Pose=Target; } break;
                case BoomState.Contact:
                    Pose=Target; break;
                case BoomState.Release:
                    // Tube in first, then clear upwards; the receiver leaves down and back.
                    rest-=dt; Pose=BoomMath.Slew(Pose,new BoomPose(s.TrailElevation-4f,Pose.Azimuth,0f),s.SlewRate*.5f,s.ExtendRate*2f,dt);
                    if(rest<=0f) State=may?BoomState.Trail:BoomState.Raising; break;
                case BoomState.Raising:
                    if(may){ State=BoomState.Lowering; break; }
                    var stow=BoomMath.Stow(s);
                    var next=BoomMath.Slew(Pose,new BoomPose(Pose.Extension>.3f&&Pose.Elevation<=LowerExtendFrom+2f?Pose.Elevation:stow.Elevation,0f,0f),s.StowRate,s.ExtendRate,dt);
                    // Not up into the hump of the tail before the boom stands in the middle.
                    if(next.Azimuth!=0f) next.Elevation=Mathf.Max(next.Elevation,Mathf.Min(Pose.Elevation,BoomMath.ElevationFor(s,next.Azimuth)));
                    Pose=next;
                    if(Near(Pose,stow)){ Pose=stow; State=BoomState.Stowed; } break;
            }
        }
        static bool Near(in BoomPose a,in BoomPose b)=>Mathf.Abs(a.Elevation-b.Elevation)<.05f&&Mathf.Abs(a.Azimuth-b.Azimuth)<.05f&&Mathf.Abs(a.Extension-b.Extension)<.01f;
        static bool Finite(Vector3 v)=>!float.IsNaN(v.x+v.y+v.z)&&!float.IsInfinity(v.x+v.y+v.z);

        /// <summary>Pilot director commands. Before contact: the way to the contact point. In contact: the way back to the middle of the envelope, from boom angle and tube length.</summary>
        public DirectorCue Cue(in BoomInput i)
        {
            var c=new DirectorCue{Flash=Flash}; if(!i.Served) return c;
            Vector3 off=i.Point-BoomMath.Nominal(Spec); c.Valid=true; c.InBox=InBox; c.Range=off.magnitude; c.Closure=i.Rate.z;
            if(State==BoomState.Contact)
            {
                var h=BoomMath.Hard(Spec);
                c.UpDown=BoomMath.Span(Target.Elevation,h.MinElevation,Spec.TrailElevation,h.MaxElevation);
                c.ForeAft=BoomMath.Span(Target.Extension,h.MinExtension,Spec.TrailExtension,h.MaxExtension);
                c.LeftRight=-BoomMath.Span(Target.Azimuth,-h.MaxAzimuth,0f,h.MaxAzimuth);
            }
            else if(Held){ c.UpDown=Soft((off.z>-RetryBehind?-3f:0f)-off.y); c.ForeAft=Soft(-RetryPoint-off.z); c.LeftRight=Soft(-off.x); }     // down and back
            else { c.UpDown=Soft(PathGuide.Rail(-off.z)-off.y); c.ForeAft=Soft(-off.z); c.LeftRight=Soft(-off.x); }                      // up and down along the way in, as gates and order do
            return c;
        }
        /// <summary>Range from the contact point, metres, and top speed of the help for a player (PlayerAssist).</summary>
        public const float HelpRange=30f,HelpSpeed=.8f;
        /// <summary>Help for a player who flies himself, m/s2 in the tanker frame, at most limit. It steers speeds, not places, so that it never closes faster than HelpSpeed: along the way in
        /// to the contact point, and back to the retry point while he is held off.</summary>
        public static Vector3 Help(Vector3 e,Vector3 rate,bool held,bool contact,float limit)
        {
            if(!(limit>0f)||!(e.magnitude<=HelpRange)) return Vector3.zero;
            float z=(held?-RetryPoint:0f)-e.z,far=Mathf.Abs(z),high=(contact?0f:PathGuide.Rail(-e.z))-e.y;
            var want=new Vector3(Mathf.Clamp(-.5f*e.x,-HelpSpeed,HelpSpeed),Mathf.Clamp(.5f*high,-HelpSpeed,HelpSpeed),far<.3f?.3f*z:Mathf.Sign(z)*Mathf.Min(HelpSpeed,.1f+.1f*far));
            return Vector3.ClampMagnitude(want-rate,limit);
        }
        // Metres to command: 0 inside .3 m, full from 10 m, finer near the point.
        static float Soft(float metres){ float a=Mathf.Abs(metres); if(a<.3f) return 0f; return Mathf.Sign(metres)*Mathf.Clamp01(.15f+.85f*Mathf.Sqrt(Mathf.Min(1f,(a-.3f)/9.7f))); }
    }
}
