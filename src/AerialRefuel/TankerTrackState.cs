using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace AerialRefuel
{
    /// <summary>Checks and reactions that live in the native combat state and are missing in every other one (L26).</summary>
    internal sealed class CrewDuties
    {
        float ejectClock=5f;Missile seen;bool popped;
        /// <summary>Copy of AIPilotCombatModes.EjectionCheck, plus a dry aircraft near the ground. true = the crew leaves.</summary>
        public bool Eject(Aircraft a,float dt)
        {
            if((ejectClock-=dt)>0f)return false;ejectClock=5f;
            if(a.cockpit==null||a.rb==null||a.HasEjected())return false;
            Vector3 nose=a.cockpit.xform!=null?a.cockpit.xform.forward:a.transform.forward;
            bool go=WaterManager.IsUnderWater((a.cockpit.xform!=null?a.cockpit.xform:a.cockpit.transform).position)||a.speed<1f&&a.radarAlt<1f;
            if(a.radarAlt>40f&&(Vector3.Dot(nose,a.rb.linearVelocity)<0f||a.partDamageTracker!=null&&a.partDamageTracker.GetDetachedRatio()>.12f))go=true;
            if(a.radarAlt>40f&&a.radarAlt<800f&&a.GetFuelQuantity()<=0f)go=true;
            if(go)a.StartEjectionSequence();return go;
        }
        public static bool Threat(Aircraft a){var w=a.GetMissileWarningSystem();return w!=null&&w.IsWarning();}
        /// <summary>MissileWarning.TryGetNearestIncoming throws on a missile that burst since the last clean-up of its list (every .2 s).</summary>
        public static Missile Nearest(Aircraft a)
        {
            var w=a.GetMissileWarningSystem();var l=w!=null?w.knownMissiles:null;if(l==null)return null;
            Missile best=null;float far=float.MaxValue;Vector3 here=a.transform.position;
            for(int i=0;i<l.Count;i++){var m=l[i];if(m==null||m.disabled)continue;float d=(m.transform.position-here).sqrMagnitude;if(d<far){far=d;best=m;}}
            return best;
        }
        /// <summary>A gear that was still moving when the state began stays down otherwise, and the boom with it.</summary>
        public static void GearUp(Aircraft a){if(a.gearState==LandingGear.GearState.LockedExtended&&a.radarAlt>5f)a.SetGear(false);}
        /// <summary>Flares or jammer against the nearest known missile, off again when it is gone.</summary>
        public void Defend(Aircraft a)
        {
            var cm=a.countermeasureManager;if(cm==null)return;
            var m=Nearest(a);if(m==null){if(popped){popped=false;seen=null;a.Countermeasures(false,cm.activeIndex);}return;}
            if(!ReferenceEquals(m,seen)){seen=m;popped=!string.IsNullOrEmpty(cm.ChooseCountermeasure(m));}
            if(popped&&!a.countermeasureTrigger)a.Countermeasures(true,cm.activeIndex);
        }
        public void Stop(Aircraft a){if(!popped||a==null)return;popped=false;seen=null;if(a.countermeasureManager!=null)a.Countermeasures(false,a.countermeasureManager.activeIndex);}
    }

    /// <summary>AI crew of a registered tanker. Put in by SwitchStatePatch instead of the native combat state (L49).</summary>
    public sealed class TankerTrackState : PilotBaseState
    {
        const float Idle=1800f,Retry=60f;           // s without a receiver, s between two landing attempts
        static readonly ConditionalWeakTable<Pilot,TankerTrackState> all=new ConditionalWeakTable<Pilot,TankerTrackState>();
        /// <summary>One state per pilot for the whole flight: it remembers that the tanker is on its way home.</summary>
        internal static TankerTrackState For(Pilot p)=>all.GetValue(p,_=>new TankerTrackState());

        readonly TankerBrain brain=new TankerBrain();readonly TrackHold hold=new TrackHold();readonly CrewDuties crew=new CrewDuties();readonly TrackPace pace=new TrackPace();readonly TurnCall turn=new TurnCall();
        TankerSpec spec;float think,runwayClock,idle,hush,wrong,fastest=float.MaxValue,wayOut,leaveClock;bool placed,runway,said;
        public TankerMode Mode=>brain.Mode;
        public bool GoingHome=>brain.Home;
        /// <summary>Turn that the pilot behind this tanker has to know about. None for a tanker that flies no track of its own.</summary>
        internal static TurnNotice NoticeOf(Aircraft tanker)=>tanker!=null&&tanker.pilots!=null&&tanker.pilots.Length>0&&tanker.pilots[0]!=null&&tanker.pilots[0].currentState is TankerTrackState t?t.turn.Notice:TurnNotice.None;
        /// <summary>This crew has been sent home, whatever state flies the aircraft now.</summary>
        internal static bool Homeward(Pilot p)=>p!=null&&all.TryGetValue(p,out var s)&&s.GoingHome;

        public override void EnterState(Pilot pilot)
        {
            this.pilot=pilot;Initialize(pilot);spec=Tankers.SpecOf(aircraft)??new TankerSpec();
            pilot.flightInfo.HasTakenOff=true;aircraft.SetFlightAssist(true);
            CrewDuties.GearUp(aircraft);
            controlInputs.brake=0f;hold.Reset();think=0f;runwayClock=0f;
            if(brain.Mode==TankerMode.Land){runway=Runway();brain.Apply(TankerEvent.Aborted,runway);hush=Retry;}
            Name();
        }
        public override void UpdateState(Pilot pilot){}
        public override void LeaveState()
        {
            crew.Stop(aircraft);turn.Reset();
            var st=AAR.Station(aircraft);if(st==null)return;
            st.CloseAll(EndReason.Track);st.WantOut=false;
        }
        void Name()=>stateDisplayName=brain.Mode==TankerMode.Transit?"to refueling track":brain.Mode==TankerMode.Track?"refueling track":brain.Mode==TankerMode.Evade?"evading":brain.Mode==TankerMode.Leave?"leaving, no runway":"returning to base";

        // Same query as AIPilotLandingState.LandingState_SearchAirbase, and the same second question: a base without a usable runway ejects the crew too.
        internal static bool HasRunway(Aircraft a,TankerSpec spec)
        {
            var hq=a.NetworkHQ;var p=a.GetAircraftParameters();if(hq==null||p==null||a.definition==null)return false;
            float full=a.definition.aircraftInfo!=null?a.definition.aircraftInfo.maxWeight:0f,speed=full>0f?Mathf.Sqrt(a.GetMass()/full)*p.landingSpeed:p.landingSpeed;
            var native=new RunwayQuery{RunwayType=RunwayQueryType.Landing,MinSize=p.takeoffDistance,LandingSpeed=speed,TailHook=a.weaponManager!=null&&a.weaponManager.HasTailHook()};
            var b=hq.GetNearestAirbase(a.transform.position,native);
            if(b==null||!b.RequestLanding(a,native).HasValue)return false;
            if(p.takeoffDistance>=spec.MinRunway)return true;
            // The native state takes the nearest base of its own query: that one has to be long enough.
            native.MinSize=spec.MinRunway;return b.RequestLanding(a,native).HasValue;
        }
        bool Runway()=>HasRunway(aircraft,spec);

        public override void FixedUpdateState(Pilot pilot)
        {
            float dt=Time.fixedDeltaTime;
            if(aircraft==null||aircraft.disabled||aircraft.rb==null||aircraft.NetworkHQ==null)return;
            var st=AAR.Station(aircraft);
            if((think-=dt)<=0f){think=.5f;try{Think(st,.5f);}catch(Exception e){AarLog.Once("tanker crew",e);}}      // the aircraft flies on
            if(aircraft.disabled)return;                                         // went back to the stock beyond the map
            if(brain.Mode==TankerMode.Land)
            {
                // Runway asked again in this very step: the native state ejects the crew when there is none.
                if(Runway()){Land();return;}
                runway=false;brain.Apply(TankerEvent.RunwayLost,false);Name();
            }
            if(crew.Eject(aircraft,dt)){brain.Apply(TankerEvent.CrewOut,false);st?.CloseAll(EndReason.TankerLost);}
            Fly(st,dt);
        }

        void Land()
        {
            if(pilot.AILandingState==null)pilot.AILandingState=new AIPilotLandingState();
            controlInputs.customAxis1=0f;pilot.SwitchState(pilot.AILandingState);
        }

        void Think(BoomStation st,float dt)
        {
            if((runwayClock-=dt)<=0f)
            {
                runwayClock=5f;bool now=Runway();
                if(now!=runway){runway=now;Tell(brain.Apply(now?TankerEvent.RunwayFound:TankerEvent.RunwayLost,now));}
            }
            CrewDuties.GearUp(aircraft);bool threat=CrewDuties.Threat(aircraft);
            Tell(brain.Apply(threat?TankerEvent.Threat:TankerEvent.Clear,runway));
            if(!placed)Plan();
            Vector3 off=aircraft.GlobalPosition()-hold.Centre;                   // Centre lies at sea level
            if(brain.Mode==TankerMode.Transit&&TrackLaw.OnStation(new Vector2(off.x,off.z).magnitude,off.y,hold.Height))Tell(brain.Apply(TankerEvent.OnStation,runway));
            if(st!=null)
            {
                idle=st.Sessions.Count>0?0f:idle+dt;
                bool contact=st.Session!=null&&st.Session.Contact;
                // A new station has not counted its fuel yet: the reason must stand for 3 s.
                bool leave=!contact&&st.Givable<50f||!st.BoomAlive||aircraft.partDamageTracker!=null&&aircraft.partDamageTracker.GetDetachedRatio()>.05f||idle>Idle&&runway;
                wrong=leave?wrong+dt:0f;
                if(!brain.Home&&wrong>3f)
                    Tell(brain.Apply(TankerEvent.GoHome,runway));
                bool work=brain.Mode==TankerMode.Track||brain.Mode==TankerMode.Transit;
                if(!work&&st.Sessions.Count>0)st.CloseAll(threat?EndReason.TankerBreak:EndReason.Track);
                st.WantOut=work&&brain.Mode==TankerMode.Track&&Near(st,8000f);
                if((hush-=dt)<=0f&&(st.State==BoomState.Stowed||st.State==BoomState.Broken))Tell(brain.Apply(TankerEvent.BoomIn,runway));
                Speeds(st);
            }
            else if((hush-=dt)<=0f)Tell(brain.Apply(TankerEvent.BoomIn,runway));
            if(brain.Mode==TankerMode.Leave)Leaving();
        }
        void Tell(bool changed)
        {
            if(!changed)return;Name();
            if(brain.Mode==TankerMode.Leave)
            {
                var p=aircraft.GlobalPosition();Vector2 half=TrackHold.MapHalf();wayOut=TrackPlanner.WayOut(p.x,p.z,Home(),half.x,half.y);
                if(!said){said=true;Director.Announce(aircraft,"Tanker has no runway to land on, it leaves the area");}
            }
            if(brain.Mode==TankerMode.Retract)Director.Announce(aircraft,"Tanker returns to base");
        }

        static bool Near(BoomStation st,float range)
        {
            for(int i=0;i<st.Sessions.Count;i++)
            {
                var r=st.Sessions[i].Receiver;
                if(r!=null&&FastMath.InRange(r.GlobalPosition(),st.Tanker.GlobalPosition(),range))return true;
            }
            return false;
        }

        // The receiver that has the boom sets the track speed (L47); nothing changes while it is close in.
        void Speeds(BoomStation st)
        {
            var s=st.Session;bool close=ReceiverRefuelState.CloseIn(s);
            // On the way up the boom is still in: a receiver that waits behind must not hold the climb back.
            bool climb=brain.Mode==TankerMode.Transit;hold.Law.ClimbLimit=climb?14f:close?1.5f:8f;
            pace.Step(s,close&&!climb,s!=null?Director.TopSpeed(s.Receiver,s.Spec):0f,spec.MinSpeed,spec.TrackSpeed,fastest,spec.TrackAltitude,aircraft.speed,aircraft.transform.position.GlobalY());
            hold.Speed=pace.Speed;hold.Height=pace.Height;
        }
        // Once per turn a line for the players near the boom; the panel shows the notice as long as it stands.
        void Turns(BoomStation st,float dt)
        {
            if(brain.Mode!=TankerMode.Track){turn.Reset();return;}
            var path=hold.Path;if(!turn.Step(path.Soon,path.Turning,path.Side,dt)||st==null)return;
            for(int i=0;i<st.Sessions.Count;i++)
            {
                var s=st.Sessions[i];if(!s.PlayerFlown||!s.Alive||s.Receiver==null||!FastMath.InRange(s.Receiver.GlobalPosition(),aircraft.GlobalPosition(),3000f))continue;
                AarText.Show(s.Receiver,"Tanker turns "+(path.Side<0?"left":"right")+(path.Turning?"":$" in {TurnCall.Lead:0} seconds"));
            }
        }

        // Track: given by the director for a called tanker, else 35 % of the way from the own base to the front, across that line.
        void Plan()
        {
            placed=true;GlobalPosition here=aircraft.GlobalPosition(),centre;float axis,heading=TrackLaw.Course(aircraft.rb.linearVelocity);
            if(!Director.TrackFor(aircraft,out var plan))
            {
                GlobalPosition home=here;var b=aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position);
                if(b!=null&&b.center!=null)home=b.center.GlobalPosition();
                Vector3 line=Vector3.zero;
                if(MissionPosition.TryGetClosestPosition(aircraft,out var front))line=front-home;
                line.y=0f;float far=line.magnitude;
                float step=far<1000f?0f:Mathf.Max(0f,Mathf.Min(Mathf.Min(.35f*far,far-20000f),60000f));
                centre=far<1000f?home:home+line/far*step;axis=far<1000f?heading:TrackLaw.Course(line)+90f;
                // Right turns: the inbound leg lies on the side of the own base, not two radii nearer to the front.
                Vector2 half=TrackHold.MapHalf();plan=TrackPlanner.Fit(centre.x,centre.z,axis,spec.TrackSpeed,half.x,half.y,1);
            }
            if(!plan.Fits)AarLog.Once("small map","this map is too small for a refueling track with 8 km to its edge");
            fastest=plan.Speed;hold.Speed=Mathf.Min(spec.TrackSpeed,fastest);hold.Height=TrackLaw.HeightFor(hold.Speed,spec.TrackAltitude);
            hold.Place(new GlobalPosition(plan.X,0f,plan.Z),plan.Axis,heading,aircraft,plan.Leg,plan.Side);
        }
        Vector3 Home()
        {
            var b=aircraft.NetworkHQ!=null?aircraft.NetworkHQ.GetNearestAirbase(aircraft.transform.position):null;
            return b!=null&&b.center!=null?b.center.position-aircraft.transform.position:Vector3.zero;
        }
        // The game keeps aircraft beyond the map and has no end for them. Out of everybody's sight this one goes back to the stock the way a landed one does:
        // no kill, no loss, no eject; a called tanker leaves no extra airframe behind (ReturnPatch). Out of fuel before that: CrewDuties.Eject.
        void Leaving()
        {
            if((leaveClock-=.5f)>0f)return;leaveClock=2f;
            var p=aircraft.GlobalPosition();Vector2 half=TrackHold.MapHalf();float view=float.MaxValue;Vector3 here=aircraft.transform.position;
            var cam=SceneSingleton<CameraStateManager>.i;if(cam!=null)view=(cam.transform.position-here).magnitude;
            var fly=UnitRegistry.allAircraft;for(int i=0;i<fly.Count;i++){var a=fly[i];if(a!=null&&!a.disabled&&a.Player!=null)view=Mathf.Min(view,(a.transform.position-here).magnitude);}
            if(!TrackPlanner.Gone(p.x,p.z,half.x,half.y,view))return;
            AarLog.Info("tanker without a runway left the map");aircraft.ReturnToInventory();
        }

        void Fly(BoomStation st,float dt)
        {
            bool attached=false;
            if(st!=null)for(int i=0;i<st.Sessions.Count;i++)attached|=ReceiverRefuelState.CloseIn(st.Sessions[i]);
            // Near the ground the native autopilot knows the terrain; the hold law does not.
            if(aircraft.radarAlt<900f&&aircraft.autopilot!=null)
            {
                Vector3 v=aircraft.rb.linearVelocity;v.y=0f;
                controlInputs.throttle=1f;controlInputs.brake=0f;hold.Reset();turn.Reset();
                aircraft.autopilot.AutoAim(aircraft.GlobalPosition()+v.normalized*8000f+Vector3.up*1200f,true,false,false,.5f,25f,false,0f,Vector3.zero);
                return;
            }
            float bank;
            if(brain.Mode==TankerMode.Evade)
            {
                crew.Defend(aircraft);bank=0f;
                var m=CrewDuties.Nearest(aircraft);
                if(m!=null)
                    bank=TrackLaw.BankFor(TrackLaw.Course(aircraft.transform.position-m.transform.position),TrackLaw.Course(aircraft.rb.linearVelocity),0,25f);
            }
            else
            {
                crew.Stop(aircraft);
                if(!placed)bank=0f;
                else if(brain.Mode==TankerMode.Retract||brain.Mode==TankerMode.Down)bank=0f;       // straight on until the boom is in
                else if(brain.Mode==TankerMode.Leave)bank=TrackLaw.BankFor(wayOut,TrackLaw.Course(aircraft.rb.linearVelocity));
                else if(brain.Mode==TankerMode.Transit)
                {
                    Vector3 to=hold.Centre-aircraft.GlobalPosition();to.y=0f;
                    bank=to.magnitude>20000f?TrackLaw.BankFor(TrackLaw.Course(to),TrackLaw.Course(aircraft.rb.linearVelocity)):hold.TrackBank(aircraft,false);
                }
                else bank=hold.TrackBank(aircraft,attached);
            }
            Turns(st,dt);
            if(hold.Command(aircraft,bank,dt))aircraft.FilterInputs();
        }

        /// <summary>Once a second from the director: takes the tanker out of the native landing state before its 10 s airbase search finds no runway and ejects the crew,
        /// and out of the native combat state when SwitchStatePatch did not run (another mod's prefix, a failed patch).</summary>
        internal static void Watch(Aircraft a,TankerSpec spec)
        {
            if(a==null||a.disabled||a.Player!=null||!a.LocalSim||a.radarAlt<150f||a.pilots==null||a.pilots.Length==0)return;
            var p=a.pilots[0];if(p==null||p.dead||p.ejected)return;
            if(p.currentState is AIPilotCombatModes){p.SwitchState(For(p));return;}
            if(!(p.currentState is AIPilotLandingState)||HasRunway(a,spec))return;
            var s=For(p);s.runway=false;s.brain.Apply(TankerEvent.RunwayLost,false);p.SwitchState(s);
        }
    }
}
