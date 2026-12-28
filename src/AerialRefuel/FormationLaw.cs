using UnityEngine;

// Pure: see FlightLaws.cs.
namespace AerialRefuel
{
    /// <summary>One step of the pair. Delta is the only position in it: tanker minus receiver, root to root.</summary>
    public struct PairSample
    {
        public Motion Tanker,Receiver;
        public Vector3 Delta;
        public Vector3 Contact;                     // nominal contact point, tanker root frame
        public Vector3 Receptacle;                  // receiver root frame
    }

    /// <summary>Holds the receptacle at an offset from the boom's nominal contact point. The offset is a moving rail in the
    /// tanker's track frame; its speed, the tanker's turn and the tanker's bank are fed forward (L51).
    /// Rail axes: x right and y up in the banked frame, z along the track, negative = behind.</summary>
    public sealed class FormationLaw
    {
        const float G=9.81f;
        public readonly InnerLoop Inner=new InnerLoop();
        public float HeightGain=.55f;                // climb rate per metre of height error, 1/s
        Vector3 rail,railRate,lever,smoothF,smoothU,integral,seat; float bankLag; bool primed;
        /// <summary>Where the rail is now, metres from the nominal contact point.</summary>
        public Vector3 Rail=>rail;
        /// <summary>Goal minus receptacle in the track frame: x right, y up, z forward.</summary>
        public Vector3 Error { get; private set; }
        public Vector3 ErrorRate { get; private set; }
        /// <summary>Speed towards the tanker along its track, m/s, positive = closing.</summary>
        public float Closure { get; private set; }
        /// <summary>Extra acceleration for the station assist, world axes, m/s2. Zero unless a limit is given.</summary>
        public Vector3 Assist { get; private set; }

        public void Reset(Response first,float throttle){Inner.Reset(first,throttle);primed=false;integral=Vector3.zero;Assist=Vector3.zero;}

        public Stick Step(in PairSample s,Vector3 target,float cap,float assist,float dt)
        {
            Vector3 vt=s.Tanker.Velocity,flat=new Vector3(vt.x,0f,vt.z);
            float speed=Mathf.Max(30f,flat.magnitude);
            Vector3 d=flat/Mathf.Max(1f,flat.magnitude),r=new Vector3(d.z,0f,-d.x),up=Vector3.up;
            if(!primed){smoothF=s.Tanker.Forward;smoothU=s.Tanker.Up;lever=s.Receiver.Place(s.Receptacle);bankLag=s.Tanker.Bank;}
            // Jointed parts tremble: the frame of the boom is smoothed over .25 s, the receiver's own lever arm over .8 s.
            float soft=Mathf.Min(1f,dt/.25f);
            smoothF=(smoothF+(s.Tanker.Forward-smoothF)*soft).normalized;
            smoothU+=(s.Tanker.Up-smoothU)*soft;smoothU=(smoothU-smoothF*Vector3.Dot(smoothU,smoothF)).normalized;
            lever+=(s.Receiver.Place(s.Receptacle)-lever)*Mathf.Min(1f,dt/.8f);
            var frame=new Motion{Forward=smoothF,Up=smoothU};
            float phi=frame.Bank,sin=Mathf.Sin(phi),cos=Mathf.Cos(phi);
            Vector3 bx=r*cos-up*sin,by=up*cos+r*sin,contact=frame.Place(s.Contact);
            // The turn reaches a point s metres behind s/v later; far behind the goal lies on the arc, not on the tangent.
            float back=Mathf.Max(0f,-rail.z);
            float bankRate=0f;Vector3 seatNow=new Vector3(Vector3.Dot(contact,r),contact.y,Vector3.Dot(contact,d)),swing=Vector3.zero;
            if(primed)
            {
                float held=bankLag;bankLag+=(s.Tanker.Bank-bankLag)*Mathf.Min(1f,dt/Mathf.Max(.1f,back/speed));
                bankRate=Mathf.Clamp((bankLag-held)/dt,-.1f,.1f);swing=Vector3.ClampMagnitude((seatNow-seat)/dt,1f);
            }
            seat=seatNow;
            float omega=G*Mathf.Tan(Mathf.Clamp(bankLag,-.8f,.8f))/speed,arc=omega/(2f*speed);
            if(!primed)
            {
                Vector3 at=lever-s.Delta-contact,rel=s.Receiver.Velocity-vt;
                rail.z=Vector3.Dot(at,d);
                float side=Vector3.Dot(at,r)-arc*rail.z*rail.z;
                rail.x=side*cos-at.y*sin;rail.y=at.y*cos+side*sin;
                railRate=new Vector3(0f,0f,Mathf.Clamp(Vector3.Dot(rel,d),-10f,40f));primed=true;
            }
            Vector3 goal=contact+bx*rail.x+by*rail.y+d*rail.z+r*(arc*rail.z*rail.z);
            Vector3 e=s.Delta+goal-lever;
            float ex=Vector3.Dot(e,r),ey=e.y,ez=Vector3.Dot(e,d);
            // Rail: speed from the distance left, waits when the aircraft is not on it.
            Vector3 left=target-rail;float dist=left.magnitude;
            float leash=4f+.12f*back,off=e.magnitude;
            float v=Mathf.Min(cap,Mathf.Min(Mathf.Sqrt(.36f*dist),.08f+.2f*dist))*Mathf.Clamp01(2f-off/leash);
            Vector3 wish=dist>1e-3f?left*(v/dist):Vector3.zero;
            float grip=(back>60f?.5f:.25f)*dt;
            railRate+=Vector3.ClampMagnitude(wish-railRate,grip);
            if(dist<.05f&&railRate.magnitude<.1f){rail=target;railRate=Vector3.zero;}
            else rail+=railRate*dt;
            Vector3 vg=vt+Vector3.Cross(new Vector3(0f,omega,0f),goal)+bx*railRate.x+by*railRate.y+d*railRate.z+r*swing.x+up*swing.y+d*swing.z;
            Vector3 ev=vg-s.Receiver.Velocity;
            float evx=Vector3.Dot(ev,r),evz=Vector3.Dot(ev,d);
            Error=new Vector3(ex,ey,ez);ErrorRate=new Vector3(evx,ev.y,evz);
            Closure=Vector3.Dot(s.Receiver.Velocity-vt,d);
            // Integral only close in, else it winds up on the way.
            bool near=off<1f&&back<30f;
            if(near)integral+=new Vector3(.04f*ex,.1f*ey,0f)*dt;
            else integral*=1f-Mathf.Min(1f,dt/6f);
            integral.x=Mathf.Clamp(integral.x,-.5f,.5f);integral.y=Mathf.Clamp(integral.y,-1f,1f);
            float wide=6f+.1f*back;
            float ax=Mathf.Lerp(.22f,.35f,Inner.Brisk)*Mathf.Clamp(ex,-wide,wide)+Mathf.Lerp(.8f,1.1f,Inner.Brisk)*evx+integral.x+G*Mathf.Tan(Mathf.Clamp(bankLag,-.8f,.8f));
            float bank=Mathf.Atan(ax/G);
            float rate=3f+.04f*back;
            float climb=vg.y+Mathf.Clamp(HeightGain*Mathf.Lerp(.9f,1f,Inner.Nimble)*ey,-rate,rate)+integral.y;
            float az=Mathf.Clamp(.09f*Mathf.Clamp(ez,-wide,wide)+.5f*evz,-2.5f,2.5f);
            Inner.RollLimit=back>100f?.5f:.35f;
            var stick=Inner.Step(s.Receiver,d,climb,bank,bankRate,az,dt);
            stick.Brake=back>40f&&stick.Throttle<=.02f&&evz<-4f?Mathf.Clamp01((-evz-4f)*.1f)*.6f:0f;
            Assist=assist>0f&&back<30f&&off<12f?Vector3.ClampMagnitude(.5f*e+1.2f*ev,assist):Vector3.zero;
            return stick;
        }
    }
}
