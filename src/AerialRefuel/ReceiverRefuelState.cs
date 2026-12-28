using System;
using UnityEngine;

namespace AerialRefuel
{
    /// <summary>AI pilot of a receiver from the call to the return into the native combat state.</summary>
    public sealed class ReceiverRefuelState : PilotBaseState
    {
        static readonly Vector3 Trail=new Vector3(0f,-25f,-150f),PreContact=new Vector3(0f,-4f,-18f),Away=new Vector3(-120f,-60f,-220f);      // out to the left: the queue waits on the right
        readonly RefuelSession session;readonly Aircraft tanker;readonly FormationController hold=new FormationController();readonly CrewDuties crew=new CrewDuties();
        ReceiverPhase phase=ReceiverPhase.Called;
        readonly JoinWatch join=new JoinWatch();
        float clock,steady,bad,trim,think,away;Vector3 goal;int tries;bool own,done,chase;
        public ReceiverPhase Phase=>phase;

        public ReceiverRefuelState(RefuelSession session){this.session=session;tanker=session.Station!=null?session.Station.Tanker:null;}

        /// <summary>The tanker must fly gently: this receiver is in the last 150 m.</summary>
        internal static bool CloseIn(RefuelSession s)=>s!=null&&s.Alive&&s.Place==0&&(s.Contact||s.Phase==ReceiverPhase.PreContact||s.Phase==ReceiverPhase.Close||s.Phase==ReceiverPhase.Contact);

        public override void EnterState(Pilot pilot)
        {
            this.pilot=pilot;Initialize(pilot);stateDisplayName="to tanker";
            aircraft.SetFlightAssist(true);
            CrewDuties.GearUp(aircraft);
            trim=.5f;controlInputs.brake=0f;Set(ReceiverPhase.Join);
        }
        public override void UpdateState(Pilot pilot){}
        public override void LeaveState()
        {
            done=true;crew.Stop(aircraft);
            if(controlInputs!=null)controlInputs.brake=0f;
            if(session.Alive)session.End(EndReason.PilotBreak);
        }

        void Set(ReceiverPhase next)
        {
            if(next==phase)return;phase=next;clock=steady=bad=0f;
            stateDisplayName=next==ReceiverPhase.Join?"to tanker":next==ReceiverPhase.Wait?"waiting for the boom":next==ReceiverPhase.Leave?"leaving the tanker":"aerial refueling";
            if(session.Alive&&next!=ReceiverPhase.None&&next!=ReceiverPhase.Contact)session.Phase=next;     // the station writes Contact itself
        }
        void Event(ReceiverEvent ev)
        {
            if(ev==ReceiverEvent.Timeout)Director.Rest(aircraft);          // it did not work out: not again at once
            Set(ReceiverRules.Next(phase,ev,session.Alive&&session.Place==0));
        }

        public override void FixedUpdateState(Pilot pilot)
        {
            if(done||aircraft==null||aircraft.disabled||aircraft.rb==null)return;
            if(phase==ReceiverPhase.None){Release();return;}
            float dt=Time.fixedDeltaTime;clock+=dt;
            try{Watch(dt);if(phase!=ReceiverPhase.None)Fly(dt);}
            catch(Exception e){AarLog.Once("receiver pilot",e);phase=ReceiverPhase.None;}      // back to the native pilot in the next step
        }

        void Watch(float dt)
        {
            if(crew.Eject(aircraft,dt)){session.End(EndReason.ReceiverLost);Event(ReceiverEvent.CrewOut);return;}
            if(CrewDuties.Threat(aircraft)){Event(ReceiverEvent.Threat);return;}
            if(tanker==null||tanker.disabled||tanker.rb==null){session.End(EndReason.TankerLost);Event(ReceiverEvent.TankerGone);return;}       // before the station's own step
            if(!session.Alive&&phase!=ReceiverPhase.Leave)Event(ReceiverEvent.Ended);
            if(phase==ReceiverPhase.Leave){if(clock>25f||hold.Law.Rail.z<-180f&&clock>4f)Event(ReceiverEvent.Clear);return;}
            if(session.Contact)Event(ReceiverEvent.Contact);
            else if(phase==ReceiverPhase.Contact)Event(ReceiverEvent.Ended);
            if(session.Place>0)Event(ReceiverEvent.SlotLost);else Event(ReceiverEvent.SlotFree);
            var law=hold.Law;float off=own?law.Error.magnitude:1e6f,rate=own?law.ErrorRate.magnitude:1e3f;
            if(phase==ReceiverPhase.Join)
            {
                if(own&&off<8f&&(law.Rail-goal).magnitude<5f)Event(ReceiverEvent.InTrail);
                if(clock>600f||join.Stalled(away,chase,dt)||(think-=dt)<=0f&&Low())Event(ReceiverEvent.Timeout);
            }
            else if(phase==ReceiverPhase.Wait){if(clock>900f)Event(ReceiverEvent.Timeout);}
            else if(phase==ReceiverPhase.PreContact)
            {
                var b=session.Station.State;bool ready=b==BoomState.Trail||b==BoomState.Track;
                steady=ready&&off<1.5f&&rate<.7f&&(law.Rail-PreContact).magnitude<.3f?steady+dt:0f;
                if(steady>3f)Event(ReceiverEvent.Steady);else if(clock>240f)Event(ReceiverEvent.Timeout);
            }
            else if(phase==ReceiverPhase.Close)
            {
                bad=off>3f||clock>90f?bad+dt:0f;
                if(bad>2f){if(++tries>=4)Event(ReceiverEvent.Timeout);else Event(ReceiverEvent.Unsteady);}
            }
            if(phase==ReceiverPhase.Leave&&session.Alive)session.End(EndReason.PilotBreak);
        }
        // Two waiting, 150 m apart to the right (L51).
        Vector3 Slot=>new Vector3(150f*Mathf.Max(1,session.Place),-15f,-70f);
        bool Low(){think=5f;CrewDuties.GearUp(aircraft);return aircraft.GetFuelLevel()<.08f;}

        void Fly(float dt)
        {
            var st=session.Station;Vector3 contact=st.ContactPoint,port=session.Spec!=null?session.Spec.Point:Vector3.zero;
            Vector3 target;float cap,assist=0f;
            switch(phase)
            {
                case ReceiverPhase.Wait:target=Slot;cap=6f;break;
                case ReceiverPhase.PreContact:target=PreContact;cap=3f;assist=AarSettings.AiAssist;break;
                case ReceiverPhase.Close:case ReceiverPhase.Contact:target=Vector3.zero;cap=.8f;assist=AarSettings.AiAssist;break;
                case ReceiverPhase.Leave:target=hold.Law.Rail.z>-25f?new Vector3(0f,-12f,-30f):Away;cap=hold.Law.Rail.z>-25f?(session.Ended==EndReason.Breakaway?6f:2.5f):12f;break;
                default:target=session.Place>0?Slot:Trail;cap=40f;break;
            }
            goal=target;
            Vector3 pt=new BodyPose(tanker).Position,pr=new BodyPose(aircraft).Position;
            Vector3 vt=tanker.rb.linearVelocity,flat=new Vector3(vt.x,0f,vt.z).normalized,rel=pr-pt,vr=aircraft.rb.linearVelocity;
            float behind=-Vector3.Dot(rel,flat),range=rel.magnitude;
            float aim=Vector3.Angle(new Vector3(vr.x,0f,vr.z),flat);
            away=range;chase=behind>0f&&aim<60f&&!(own&&(hold.Law.Rail-goal).magnitude<50f);          // at its place it only has to settle
            // The rail law only takes over from behind, on about the same course, slow enough to stop at the goal; it keeps the aircraft until it is far off again.
            float left=behind+contact.z-port.z+target.z-Mathf.Abs(Vector3.Dot(rel,new Vector3(flat.z,0f,-flat.x))-target.x);
            bool take=own?range<3500f&&aim<80f:behind>120f&&range<2200f&&aim<35f&&Mathf.Abs(rel.y)<500f&&(vr-vt).magnitude<60f&&JoinRules.CanStop(Vector3.Dot(vr-vt,flat),left);
            if(phase==ReceiverPhase.Leave&&!own)take=false;
            if(take!=own){own=take;hold.Reset();}
            if(own&&hold.Fly(aircraft,tanker,contact,port,target,cap,Mathf.Clamp(assist,0f,1.5f),dt)){trim=controlInputs.throttle;return;}
            own=false;Approach(pt,vt,flat,rel,behind,range,dt);
        }

        // Far away: native autopilot to a point in trail, moved ahead by the time still to fly.
        void Approach(Vector3 pt,Vector3 vt,Vector3 flat,Vector3 rel,float behind,float range,float dt)
        {
            float speed=Mathf.Max(80f,aircraft.speed),lead=Mathf.Clamp(range/speed,4f,90f);
            // From ahead or beside it goes under the tanker's track, never through its height.
            Vector3 point=pt-flat*500f+new Vector3(flat.z,0f,-flat.x)*(150f*session.Place)+Vector3.up*(behind>120f?-60f:-250f)+vt*lead;
            float want=vt.magnitude+(range<1200f?-8f:Mathf.Min(90f,Mathf.Sqrt(.7f*(range-1200f)))),top=Director.TopSpeed(aircraft,session.Spec);
            if(top>0f)want=Mathf.Min(want,.95f*top);
            float miss=want-aircraft.speed;trim=Mathf.Clamp(trim+.01f*Mathf.Clamp(miss,-10f,10f)*dt,.05f,1f);
            controlInputs.throttle=Mathf.Clamp01(trim+.05f*miss);controlInputs.brake=miss<-15f?.5f:0f;
            if(aircraft.autopilot!=null)aircraft.autopilot.AutoAim(point.ToGlobalPosition(),true,false,false,.8f,60f,false,0f,Vector3.zero);
            else aircraft.FilterInputs();
        }

        // Back to the native pilot. A fresh state: the old one lost its missile-warning event when it was left (AIPilotCombatModes.LeaveState).
        void Release()
        {
            if(done)return;
            if(session.Alive)session.End(EndReason.PilotBreak);
            if(pilot==null||pilot.dead||pilot.ejected||aircraft.HasEjected())return;
            pilot.AICombatState=new AIPilotCombatModes(aircraft);pilot.SwitchState(pilot.AICombatState);
        }
    }
}
