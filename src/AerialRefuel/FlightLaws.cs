using UnityEngine;

// Pure flight mathematics: no game type, no native Unity call, so Tests/ControlTests runs it outside the game.
// Signs as in ControlInputs: pitch + = nose down, roll + = right wing down, yaw + = nose right.
namespace AerialRefuel
{
    /// <summary>One physics step of one aircraft. World axes, y up. Positions are never stored in here (floating origin).</summary>
    public struct Motion
    {
        public Vector3 Velocity,Wind;               // m/s
        public Vector3 Forward,Up;                  // body axes
        public Vector3 Rates;                       // body, rad/s: x nose down, y nose right, z left roll
        public Vector3 Right=>Vector3.Cross(Up,Forward);
        public Vector3 Place(Vector3 local)=>Right*local.x+Up*local.y+Forward*local.z;
        public float Air=>Mathf.Max(30f,(Velocity-Wind).magnitude);
        /// <summary>Right wing down positive, radians.</summary>
        public float Bank=>Mathf.Atan2(-Right.y,Up.y);
        public float Pitch=>Mathf.Asin(Mathf.Clamp(Forward.y,-1f,1f));
    }

    public struct Stick { public float Pitch,Roll,Yaw,Throttle,Brake; }

    /// <summary>First guess of the response of a type. Read from its control filter and engines, corrected in flight.</summary>
    public struct Response
    {
        public float PitchRate;                     // rad/s per unit of stick
        public float RollRate;                      // rad/s per unit of stick
        public float Thrust;                        // m/s2 per unit of throttle
        public float MaxBank;                       // rad
        public static Response Default=>new Response{PitchRate=.3f,RollRate=1f,Thrust=3f,MaxBank=.61f};
    }

    /// <summary>Output per input, learned from the moving parts of both signals. Stays within half and 2.5 times the first guess.</summary>
    public sealed class GainEstimate
    {
        float prior,lag,floor,inLag,inMean,outMean,cross,power; bool primed;
        public float Value { get; private set; }
        /// <param name="lag">expected delay of the response, s</param><param name="floor">input power below which the first guess rules</param>
        public GainEstimate(float lag,float floor){this.lag=lag;this.floor=floor;Prime(1f);}
        public void Prime(float guess){prior=Mathf.Max(1e-3f,guess);Value=prior;cross=power=0f;primed=false;}
        public void Guess(float guess){prior=Mathf.Max(1e-3f,guess);}
        public void Step(float input,float output,float dt)
        {
            if(!primed){inLag=inMean=input;outMean=output;primed=true;}
            inLag+=(input-inLag)*Mathf.Min(1f,dt/lag);
            float slow=dt/4f;
            inMean+=(inLag-inMean)*slow;outMean+=(output-outMean)*slow;
            float u=inLag-inMean,y=output-outMean,hold=dt/12f;
            cross+=(u*y-cross)*hold;power+=(u*u-power)*hold;
            float raw=(cross+prior*floor)/(power+floor);
            if(float.IsNaN(raw)||float.IsInfinity(raw)){Prime(prior);return;}
            raw=Mathf.Clamp(raw,.5f*prior,2.5f*prior);
            Value+=(raw-Value)*Mathf.Min(1f,dt/3f);
        }
    }

    /// <summary>Climb rate, bank and forward acceleration to stick and throttle. The stock filter turns the stick into a pitch or
    /// roll RATE, so these loops ask for rates; the slow trims carry types without that filter.</summary>
    public sealed class InnerLoop
    {
        const float G=9.81f;
        readonly GainEstimate pitchGain=new GainEstimate(.3f,.0025f),rollGain=new GainEstimate(.3f,.01f),thrustGain=new GainEstimate(1.5f,.004f);
        float alpha,pitchTrim,rollTrim,throttleTrim,accel; Vector3 last; bool primed;
        public Response First=Response.Default;
        public float PitchGain=>pitchGain.Value;
        public float RollGain=>rollGain.Value;
        public float ThrustGain=>thrustGain.Value;
        /// <summary>0 = heavy bomber, 1 = fighter, from the pitch rate per stick.</summary>
        public float Nimble=>Mathf.InverseLerp(.1f,.35f,First.PitchRate);
        /// <summary>The same for roll.</summary>
        public float Brisk=>Mathf.InverseLerp(.4f,1.2f,First.RollRate);
        /// <summary>Measured acceleration along the track, m/s2.</summary>
        public float Accel=>accel;
        public float RollLimit=.35f;                // rad/s
        public float PullLimit=.5f;                 // g, added to or taken from steady flight

        public void Reset(Response first,float throttle)
        {
            First=first;pitchGain.Prime(first.PitchRate);rollGain.Prime(first.RollRate);thrustGain.Prime(first.Thrust);
            throttleTrim=Mathf.Clamp01(throttle);pitchTrim=rollTrim=accel=0f;primed=false;
        }

        /// <summary>New first guess in flight (speed, mass); what was learned is kept.</summary>
        public void Refresh(Response first){First=first;pitchGain.Guess(first.PitchRate);rollGain.Guess(first.RollRate);thrustGain.Guess(first.Thrust);}

        /// <param name="bankRate">rate at which the wanted bank moves, rad/s</param>
        public Stick Step(in Motion m,Vector3 track,float climb,float bank,float bankRate,float forward,float dt)
        {
            var s=new Stick();
            float v=m.Air,phi=m.Bank,theta=m.Pitch,cos=Mathf.Max(.5f,Mathf.Cos(phi));
            float gamma=Mathf.Asin(Mathf.Clamp(m.Velocity.y/v,-1f,1f));
            float pull=-m.Rates.x,roll=-m.Rates.z;  // nose up, right wing down
            if(!primed){alpha=theta-gamma;last=m.Velocity;pitchTrim=0f;primed=true;}
            // Heavy types answer the stick late: softer attitude loops and more rate feedback, or the pair starts to swing.
            float nimble=Nimble,brisk=Brisk;
            // Pitch: attitude that gives the wanted path. (theta-gamma) keeps its value in a turn; its slow mean is the integral term.
            alpha+=(theta-gamma-alpha)*dt/Mathf.Lerp(3f,2.5f,nimble);
            alpha=Mathf.Clamp(alpha,-.12f,.3f);
            float path=Mathf.Clamp(climb/v,-.26f,.26f);
            float want=path+1.3f*(path-gamma)+alpha;
            float turn=G*Mathf.Tan(phi)*Mathf.Sin(phi)/v,limit=PullLimit*G/v;
            float q=Mathf.Clamp(Mathf.Lerp(2f,2.6f,nimble)*(want-theta)/cos,-limit,limit)+turn;
            float u=(q+Mathf.Lerp(1.2f,.6f,nimble)*(q-pull))/pitchGain.Value+pitchTrim;
            if(Mathf.Abs(u)<.9f)pitchTrim=Mathf.Clamp(pitchTrim+.3f*(q-pull)/pitchGain.Value*dt,-.6f,.6f);
            s.Pitch=-Mathf.Clamp(u,-1f,1f);
            // Roll
            bank=Mathf.Clamp(bank,-First.MaxBank,First.MaxBank);
            float p=Mathf.Clamp(Mathf.Lerp(1.4f,2.2f,brisk)*(bank-phi)+1.25f*bankRate,-RollLimit,RollLimit);
            float w=(p+Mathf.Lerp(.9f,.4f,brisk)*(p-roll))/rollGain.Value+rollTrim;
            if(Mathf.Abs(w)<.9f)rollTrim=Mathf.Clamp(rollTrim+.1f*(p-roll)/rollGain.Value*dt,-.25f,.25f);
            s.Roll=Mathf.Clamp(w,-1f,1f);
            // The stock filter reads yaw as a yaw rate in rad/s; zero would fight the turn.
            s.Yaw=Mathf.Clamp(G*Mathf.Sin(phi)/v,-.1f,.1f);
            // Thrust: acceleration fed back once, which halves the engine lag.
            float now=Vector3.Dot(m.Velocity-last,track)/Mathf.Max(dt,1e-4f);last=m.Velocity;
            accel+=(Mathf.Clamp(now,-15f,15f)-accel)*Mathf.Min(1f,dt/.35f);
            float t=throttleTrim+(forward+1f*(forward-accel))/thrustGain.Value;
            bool free=t>0f&&t<1f||t<=0f&&forward>accel||t>=1f&&forward<accel;
            if(free)throttleTrim=Mathf.Clamp01(throttleTrim+.35f*(forward-accel)/thrustGain.Value*dt);
            s.Throttle=Mathf.Clamp01(t);
            pitchGain.Step(-s.Pitch,pull,dt);rollGain.Step(s.Roll,roll,dt);thrustGain.Step(s.Throttle,accel,dt);
            return s;
        }
    }
}
