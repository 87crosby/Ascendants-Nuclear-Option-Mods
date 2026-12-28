using UnityEngine;

// Pure: see FlightLaws.cs.
namespace AerialRefuel
{
    /// <summary>Speed, height and bank (or course) of the tanker. Bank changes slowly so that a receiver can follow.</summary>
    public sealed class TrackLaw
    {
        const float G=9.81f;
        public readonly InnerLoop Inner=new InnerLoop();
        public const float NormalBank=15f,MaxBankAttached=20f,RollIn=1.4f;   // deg, deg/s
        /// <summary>m/s up or down: 1.5 with a receiver close in, more on the way to the track.</summary>
        public float ClimbLimit=6f;
        float bank,speedGoal; bool primed;
        /// <summary>Bank asked for now, deg, right positive.</summary>
        public float Bank=>bank*Mathf.Rad2Deg;
        public void Reset(Response first,float throttle){Inner.Reset(first,throttle);Inner.RollLimit=.12f;Inner.PullLimit=.25f;primed=false;}

        /// <param name="height">height error, metres, positive = too low</param><param name="speed">wanted true airspeed</param>
        /// <param name="bankDeg">wanted bank, right positive</param>
        public Stick Step(in Motion m,float height,float speed,float bankDeg,float dt)
        {
            float air=m.Air;
            if(!primed){bank=m.Bank;speedGoal=air;primed=true;}
            float turn=RollIn*Mathf.Deg2Rad*dt,held=bank;
            bank+=Mathf.Clamp(bankDeg*Mathf.Deg2Rad-bank,-turn,turn);
            speedGoal+=Mathf.Clamp(speed-speedGoal,-.25f*dt,.25f*dt);
            // A change of height costs speed: climb gently, and not at all when slow.
            float climb=Mathf.Clamp(.12f*height,-ClimbLimit,Mathf.Clamp(.6f*(air-speedGoal)+.7f*ClimbLimit,0f,ClimbLimit));
            Vector3 flat=new Vector3(m.Velocity.x,0f,m.Velocity.z);
            return Inner.Step(m,flat/Mathf.Max(1f,flat.magnitude),climb,bank,(bank-held)/Mathf.Max(1e-4f,dt),Mathf.Clamp(.22f*(speedGoal-air),-.6f,.6f),dt);
        }

        /// <summary>Bank for a course: proportional near it, full normal bank far from it. turn: -1 left, 1 right, 0 shorter way.</summary>
        public static float BankFor(float course,float heading,int turn=0,float limit=NormalBank)
        {
            float left=Wrap(course-heading);
            if(turn!=0&&Mathf.Abs(left)>90f)return limit*turn;
            return Mathf.Clamp(1.2f*left,-limit,limit);
        }
        public static float Wrap(float a){a%=360f;return a>180f?a-360f:a<-180f?a+360f:a;}
        public static float Course(Vector3 v)=>Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg;
        /// <summary>Radius of a turn at normal bank, m.</summary>
        public static float Radius(float speed)=>speed*speed/(G*.26794919f);
        /// <summary>Track speed for a receiver type (L47). top = highest speed on its card, m/s, 0 = unknown.</summary>
        public static float SpeedFor(float top,float slowest,float normal)=>top<=0f?normal:Mathf.Clamp(.85f*top,slowest,normal);
        /// <summary>Work can start: near the track and not far under its height. No upper limit, high ground lifts the tanker over it. altitude and height above sea level.</summary>
        public static bool OnStation(float away,float altitude,float height)=>away<45000f&&altitude>height-400f;
        /// <summary>Slow receivers are met lower, where the tanker still has lift to spare.</summary>
        public static float HeightFor(float speed,float normal)=>speed<140f?Mathf.Min(3000f,normal):normal;
    }

    /// <summary>Speed and height of the track. Only the receiver that has the boom sets them (L47); one that waits takes what it finds. Once he is close in nothing changes any more.</summary>
    public sealed class TrackPace
    {
        object owner;
        public float Speed,Height;
        /// <param name="served">receiver that has the boom, null = none</param><param name="top">its highest speed</param><param name="slowest">of the tanker</param>
        /// <param name="normal">track speed</param><param name="most">highest speed that this track allows</param><param name="height">track height</param>
        public void Step(object served,bool close,float top,float slowest,float normal,float most,float height,float nowSpeed,float nowHeight)
        {
            if(!close){owner=served;Speed=Mathf.Min(most,served==null?normal:TrackLaw.SpeedFor(top,slowest,normal));Height=TrackLaw.HeightFor(Speed,height);return;}
            // Moved up from close behind: the goal still belongs to somebody else. The tanker stays as it is now.
            if(ReferenceEquals(owner,served))return;
            owner=served;Speed=Mathf.Clamp(nowSpeed,slowest,Mathf.Min(most,normal));Height=nowHeight;
        }
    }

    public enum TurnNotice { None, Left, Right, LevelOut }
    /// <summary>What the pilot behind the tanker must know: the turn from some seconds before the roll until the bank stands, and the roll back to level.</summary>
    public sealed class TurnCall
    {
        public const float Lead=10f,Roll=12f;       // s before the roll, s for the roll
        bool due,turning;float clock;
        public TurnNotice Notice { get; private set; }
        public void Reset(){due=turning=false;clock=0f;Notice=TurnNotice.None;}
        /// <summary>true once per turn, when it is first known. side: -1 left, 1 right.</summary>
        public bool Step(bool soon,bool turns,int side,float dt)
        {
            bool first=(soon||turns)&&!due;due=soon||turns;
            if(turns!=turning){turning=turns;clock=Roll;}else clock=Mathf.Max(0f,clock-dt);
            Notice=soon&&!turns||turns&&clock>0f?(side<0?TurnNotice.Left:TurnNotice.Right):clock>0f?TurnNotice.LevelOut:TurnNotice.None;
            return first;
        }
    }

    /// <summary>Racetrack in metres from the middle of its outbound leg: along the axis and to the right of it.</summary>
    public sealed class Racetrack
    {
        public const float Leg=30000f,Stretched=60000f;
        public float Axis;                          // deg, course of the outbound leg
        public float Length=Leg;                    // m, shorter on small maps
        public int Side=-1;                         // -1 = left turns, 1 = right turns
        bool inbound,turning;float named=float.MaxValue;
        public bool Turning=>turning;
        /// <summary>The next turn is near enough to be announced. It then comes there, even if a receiver gets close in meanwhile.</summary>
        public bool Soon { get; private set; }
        public bool Inbound=>inbound;
        /// <summary>Wanted bank, deg. along/right: position from the centre. stretch: a receiver is close in or in contact. edge: no room for a longer leg, turn now.
        /// notice: metres before the turn at which it is announced. edgeSoon: the edge will call for the turn within that way.</summary>
        public float Bank(float along,float right,float heading,float radius,bool stretch,bool edge=false,float notice=0f,bool edgeSoon=false)
        {
            float half=Length*.5f,end=named<float.MaxValue?named:stretch?half+Stretched-Leg:half,course=inbound?Axis+180f:Axis;
            float past=inbound?-along:along;
            if(!turning&&notice>0f&&named==float.MaxValue&&past>end-notice)end=named=Mathf.Max(end,past+notice-1f);          // a stretched leg that ends because the receiver left is announced too
            Soon=!turning&&(named<float.MaxValue||edgeSoon);
            if(!turning&&(past>end||edge)){turning=true;Soon=false;named=float.MaxValue;inbound=!inbound;course=inbound?Axis+180f:Axis;}
            float off=TrackLaw.Wrap(course-heading);
            if(turning)
            {
                if(Mathf.Abs(off)>12f)return TrackLaw.BankFor(course,heading,Side);
                turning=false;
            }
            // Outbound leg on the axis, inbound leg two radii beside it.
            float cross=inbound?-(right-2f*Side*radius):right;
            return TrackLaw.BankFor(course-Mathf.Clamp(cross*.012f,-25f,25f),heading);
        }
        public void Start(float along,float heading){inbound=Mathf.Abs(TrackLaw.Wrap(heading-Axis))>90f;turning=Soon=false;named=float.MaxValue;}
    }

    /// <summary>One order at a time on the way to the tanker.</summary>
    public enum JoinOrder { None, Left, Right, Climb, Descend, Slower, Faster, Course }

    /// <summary>What a pilot on his way to the tanker has to do next: course to fly, height, speed. Pure; the panel shows it, the edge tests fly it.</summary>
    public static class JoinGuide
    {
        public const float Behind=1000f;            // m, aim point behind the tanker while far away
        const float CloseTime=.03f,MostClosure=60f;
        /// <summary>Course to fly, deg. to = tanker minus own place. Leads the tanker by the time left, at most 45 s; close behind it simply follows.</summary>
        public static float Steer(Vector3 to,Vector3 tanker,float speed)
        {
            to.y=tanker.y=0f;float vt=tanker.magnitude;Vector3 way=vt>1f?tanker/vt:Vector3.forward;float gap=to.magnitude,back=Mathf.Clamp(.4f*gap,0f,Behind);
            Vector3 aim=to-way*back;float left=aim.magnitude/(Mathf.Max(speed,60f)+vt);aim+=tanker*Mathf.Min(left,45f);
            return TrackLaw.Course(aim);
        }
        /// <summary>True airspeed for this distance behind the tanker: closure falls with the way left, 60 m/s at 2 km and more, 6 m/s at 200 m.</summary>
        public static float Speed(float distance,float tanker)=>tanker+Mathf.Clamp(CloseTime*(distance-30f),0f,MostClosure);
        /// <summary>The next order. last: order shown now, so that it does not flicker. value: course, metres, m/s, or seconds to go.</summary>
        public static JoinOrder Next(Vector3 to,Vector3 tanker,Vector3 own,JoinOrder last,out float steer,out float value)
        {
            var flat=new Vector2(to.x,to.z);float gap=flat.magnitude,speed=Mathf.Max(1f,own.magnitude),vt=tanker.magnitude,course=TrackLaw.Course(own);
            steer=Steer(to,tanker,speed);if(steer<0f)steer+=360f;value=steer;
            float turn=TrackLaw.Wrap(steer-course),wide=last==JoinOrder.Left||last==JoinOrder.Right?5f:12f;if(gap<1500f)wide*=1.5f;
            bool same=Mathf.Abs(TrackLaw.Wrap(TrackLaw.Course(tanker)-course))<60f;
            // Too fast close behind comes before everything else.
            float want=Speed(gap,vt);bool behind=same&&Vector3.Dot(to,tanker)>0f;
            if(behind&&gap<4000f&&speed>want+(last==JoinOrder.Slower?4f:12f)){value=want;return JoinOrder.Slower;}
            if(gap>250f&&Mathf.Abs(turn)>wide)return turn<0f?JoinOrder.Left:JoinOrder.Right;
            // Trail lies 25 m under the tanker.
            float up=to.y-(gap<2500f?25f:0f),slack=(last==JoinOrder.Climb||last==JoinOrder.Descend?.5f:1f)*Mathf.Clamp(.05f*gap,40f,400f);
            if(Mathf.Abs(up)>slack){value=Mathf.Abs(up);return up>0f?JoinOrder.Climb:JoinOrder.Descend;}
            if(behind&&gap>400f&&speed<vt+(last==JoinOrder.Faster?12f:6f)){value=want;return JoinOrder.Faster;}
            float closing=gap>1f?(new Vector2(own.x,own.z).x*flat.x+own.z*flat.y-tanker.x*flat.x-tanker.z*flat.y)/gap:0f;
            value=closing>2f?gap/closing:-1f;return JoinOrder.Course;
        }
    }

    /// <summary>Place of one racetrack on the map, metres from the middle of the map. X, Z = middle of the outbound leg.</summary>
    public struct TrackPlan
    {
        public float X,Z,Axis,Leg,Speed; public int Side;
        public bool Fits;                           // false: map too small, the edge rule is not kept
        public float StartX,StartZ;                 // where a called tanker appears, flying along Axis
        public float Join;                          // s until the caller is in trail, estimate
    }

    /// <summary>Puts racetracks on the map so that no part of them comes closer than Edge to its border, and finds the one that the caller reaches first.</summary>
    public static class TrackPlanner
    {
        public const float Edge=8000f,Near=25000f;  // m from the border; m from the caller at which a called tanker appears
        const float Pad=2000f,Slowest=140f,Sight=15000f;
        static readonly float[] far={25500f,29000f,33000f},shift={0f,.5f,1f,-.5f};

        /// <summary>Moves the track, then shortens the legs, then lowers the speed until it fits.</summary>
        public static TrackPlan Fit(float x,float z,float axis,float speed,float halfX,float halfZ,int side=-1)
        {
            float a=axis*Mathf.Deg2Rad,dx=Mathf.Sin(a),dz=Mathf.Cos(a),ax=Mathf.Abs(dx),az=Mathf.Abs(dz);
            var p=new TrackPlan{Axis=axis,Side=side,Speed=speed};float r,roomX,roomZ,half;
            while(true)
            {
                r=TrackLaw.Radius(p.Speed);roomX=halfX-Edge-Pad-r;roomZ=halfZ-Edge-Pad-r;
                half=Mathf.Min(Racetrack.Leg*.5f,Mathf.Min(ax>.01f?roomX/ax:1e9f,az>.01f?roomZ/az:1e9f));
                p.Fits=roomX>=0f&&roomZ>=0f&&half>=1000f;
                if(p.Fits||p.Speed<=Slowest)break;p.Speed=Mathf.Max(Slowest,p.Speed-5f);
            }
            half=Mathf.Max(500f,half);roomX=Mathf.Max(0f,roomX-half*ax);roomZ=Mathf.Max(0f,roomZ-half*az);p.Leg=2f*half;
            float inX=dz*side*r,inZ=-dx*side*r;     // from the outbound leg to the middle between both legs
            p.X=Mathf.Clamp(x+inX,-roomX,roomX)-inX;p.Z=Mathf.Clamp(z+inZ,-roomZ,roomZ)-inZ;
            p.StartX=p.X;p.StartZ=p.Z;return p;
        }

        /// <summary>Track for a called tanker: parallel to the nearest edge when one is near, the first leg towards the caller, the shortest join of all candidates.</summary>
        /// <param name="home">direction to the own base, zero = none</param><param name="top">top speed of the caller, 0 = unknown</param>
        public static TrackPlan Call(float x,float z,Vector3 velocity,Vector3 home,float top,float speed,float halfX,float halfZ)
        {
            velocity.y=home.y=0f;Vector3 v=velocity.magnitude>1f?velocity.normalized:Vector3.forward,h=home.magnitude>1f?home.normalized:Vector3.zero;
            // Inbound leg rather on the side of the own base than nearer to the front.
            float near=Edge+Pad+2f*TrackLaw.Radius(speed),pace=Mathf.Clamp(top>0f?.95f*top:230f,120f,240f);
            bool sideX=halfX-Mathf.Abs(x)<near,sideZ=halfZ-Mathf.Abs(z)<near,open=!sideX&&!sideZ;
            var best=new TrackPlan();float least=float.MaxValue;float line=TrackLaw.Course(h==Vector3.zero?v:h)+90f;
            for(int k=0;k<6;k++)
            {
                if(k<4?!open&&!(k%2==0?sideX:sideZ):!open)continue;      // 0, 180 run along the east and west edges
                float axis=k<4?90f*k:line+180f*(k-4),a=axis*Mathf.Deg2Rad;Vector3 d=new Vector3(Mathf.Sin(a),0f,Mathf.Cos(a));
                for(int side=-1;side<=1;side+=2)for(int s=0;s<shift.Length;s++)
                {
                    float move=shift[s]*Racetrack.Leg*.5f;var p=Fit(x+d.x*move,z+d.z*move,axis,speed,halfX,halfZ,side);
                    float px=x-p.X,pz=z-p.Z,abeam=px*d.x+pz*d.z,off=px*d.z-pz*d.x;
                    for(int f=0;f<far.Length;f++)
                    {
                        float back=far[f]*far[f]-off*off,at=abeam-Mathf.Sqrt(Mathf.Max(back,6.4e7f));
                        at=Mathf.Min(at,.5f*p.Leg-3000f);
                        // Not over the edge of the safe area on the way to the leg.
                        float ways=Mathf.Min(Room(p.X,d.x,halfX),Room(p.Z,d.z,halfZ));at=Mathf.Max(at,-Mathf.Max(0f,ways));
                        p.StartX=p.X+d.x*at;p.StartZ=p.Z+d.z*at;
                        Vector3 to=new Vector3(p.StartX-x,0f,p.StartZ-z);float gap=to.magnitude;to=gap>1f?to/gap:-v;
                        p.Join=Mathf.Max(JoinTime(p,at,x,z,v,pace),JoinTime(p,at,x,z,v,.8f*pace));   // two speeds: a join that only works by luck is no join
                        float cost=p.Join+.012f*Mathf.Max(0f,Near-gap)+15f*(1f+Vector3.Dot(to,v))+12f*(1f-Vector3.Dot(to,h))-15f*side*(d.z*h.x-d.x*h.z);
                        if(Vector3.Dot(to,d)>-.05f)cost+=400f;           // must come towards the caller first
                        if(cost<least){least=cost;best=p;}
                    }
                }
            }
            return best;
        }
        /// <summary>The turn must begin now, or it leaves the safe area: only for an aircraft that flies outwards.</summary>
        public static bool EdgeAhead(float x,float z,Vector3 velocity,float speed,float halfX,float halfZ,int side)
        {
            velocity.y=0f;float v=velocity.magnitude;if(v<1f)return false;velocity/=v;
            float inX=velocity.z*side,inZ=-velocity.x*side;                 // towards the middle of the turn
            return Tight(halfX-Edge,x,velocity.x,inX,speed)||Tight(halfZ-Edge,z,velocity.z,inZ,speed);
        }
        // Outward reach of the whole turn on one map axis, with about 6 s of roll-in and one second to spare.
        static bool Tight(float border,float at,float way,float inward,float speed)
        {
            if(Mathf.Abs(way)<.12f)return false;float o=way>0f?1f:-1f;
            return border-at*o<TrackLaw.Radius(speed)*(1f+inward*o)+7f*speed*way*o;
        }
        // Way back along the leg line to the border of the safe area on one map axis.
        static float Room(float from,float way,float half){float free=half-Edge-1000f;return Mathf.Abs(way)<.01f?1e9f:way>0f?(from+free)/way:(from-free)/way;}

        /// <summary>Seconds until a caller who turns at once and flies at pace is 1 km behind the tanker on its course. Flat, step 2 s, at most 900 s.</summary>
        static float JoinTime(in TrackPlan p,float along,float x,float z,Vector3 way,float pace)
        {
            const float dt=2f;float rate=9.81f*.268f/p.Speed*dt*Mathf.Rad2Deg,turn=9.81f*1f/pace*dt*Mathf.Rad2Deg,tx=p.StartX,tz=p.StartZ,heading=p.Axis,own=TrackLaw.Course(way),half=p.Leg*.5f,left=0f;int leg=1;
            for(float t=0f;t<900f;t+=dt)
            {
                float a=heading*Mathf.Deg2Rad,dx=Mathf.Sin(a),dz=Mathf.Cos(a);
                float gx=tx-dx*1000f-x,gz=tz-dz*1000f-z,gap=Mathf.Sqrt(gx*gx+gz*gz),off=Mathf.Abs(TrackLaw.Wrap(own-heading));
                if(gap<900f&&off<45f)return t;
                float lead=Mathf.Min(gap/(pace+p.Speed),60f)*p.Speed;gx+=dx*lead;gz+=dz*lead;
                own+=Mathf.Clamp(TrackLaw.Wrap(Mathf.Atan2(gx,gz)*Mathf.Rad2Deg-own),-turn,turn);float b=own*Mathf.Deg2Rad;
                x+=Mathf.Sin(b)*pace*dt;z+=Mathf.Cos(b)*pace*dt;tx+=dx*p.Speed*dt;tz+=dz*p.Speed*dt;
                if(left>0f){float w=Mathf.Min(rate,left);left-=w;heading+=w*p.Side;if(left<=0f)along=-half;}
                else if((along+=p.Speed*dt)>half){left=180f;leg=-leg;}
            }
            return 900f;
        }

        // ---- a tanker without a runway leaves ----
        /// <summary>Course to the border of the map: the short way out, rather towards home than over the front.</summary>
        public static float WayOut(float x,float z,Vector3 home,float halfX,float halfZ)
        {
            home.y=0f;Vector3 h=home.magnitude>1f?home.normalized:Vector3.zero;float best=0f,least=float.MaxValue;
            for(int k=0;k<4;k++)
            {
                float a=90f*k*Mathf.Deg2Rad;Vector3 d=new Vector3(Mathf.Sin(a),0f,Mathf.Cos(a));
                float cost=(k%2==0?halfZ-d.z*z:halfX-d.x*x)-20000f*Vector3.Dot(d,h);if(cost<least){least=cost;best=90f*k;}
            }
            return best;
        }
        /// <summary>The leaving tanker may go now: 10 km outside and out of the players' sight, at the latest 40 km outside.</summary>
        public static bool Gone(float x,float z,float halfX,float halfZ,float nearestView)
        {
            float outside=Mathf.Max(Mathf.Abs(x)-halfX,Mathf.Abs(z)-halfZ);return outside>40000f||outside>10000f&&nearestView>Sight;
        }
    }
}
