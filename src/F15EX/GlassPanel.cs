using System;
using UnityEngine;

namespace F15EX
{
    /// <summary>One plan-view piece, right side, metres x outboard and s aft of the nose.</summary>
    internal sealed class Outline
    {
        internal readonly string part; internal readonly float[] xy;
        internal Outline(string part,params float[] xy){this.part=part;this.xy=xy;}
    }

    /// <summary>Everything the pages may show. Filled on the main thread by Displays.cs, read by the drawing thread. Pairs are left, right.</summary>
    internal sealed class Readings
    {
        internal bool dark;                              // no power: every page is black
        internal bool imperial;                          // the player's own unit setting
        internal string clock="",alert; internal int alertLevel;
        internal int cautions; internal const int LowAltitude=8,LoadLimit=16;    // bits of Displays.Lamps
        // flight
        internal float loadLimit=9,machLimit=2.5f,gMax=1,heading,pitch,sine,cosine=1,speed,mach,msl,agl,climb,g,alpha,track,drift,ground,path;
        internal bool moving,stall;
        // load page: liftMax * v^2 = the most g that the wing gives now (v in m/s), speedLimit = placard Mach number as a speed, trail = where the aircraft was
        internal float liftMax,speedLimit=390;
        internal const int Trail=32; internal readonly float[] trailV=new float[Trail],trailG=new float[Trail]; internal int trailCount,trailNext;
        internal int crack;                              // 0 whole, 1 to 3: cracked glass
        // steering: 0 none, 1 target, 2 approach, 3 airbase
        internal int steer; internal string steerName; internal float bearing,range,bankCue,pitchCue,course,localizer,glide;
        internal bool cue,climbCue;
        internal readonly Engine[] engines=new Engine[2];
        internal float flow;                             // kg/s of both engines
        // controls: 0 in, 1 fully out
        internal float flaps,brake; internal bool wingLost;      // brake = speed brake
        internal readonly float[] surface=new float[8];   // degrees: flap, aileron, stabilator, rudder, left then right. Flap and aileron: trailing edge down = plus; stabilator: up = plus; rudder: right = plus; not a number = lost
        internal float stickPitch,stickRoll,pedal,throttle; // -1..1 as the pilot holds them (pull, right = plus), 0..1
        internal float ramp,cowl;                         // intakes: ramps 0 up to 1 down, lip in degrees nose down
        internal string gear="---"; internal bool navLights,radar,radarFitted,assist;
        internal float radarRange,radarCone; internal bool jammed;   // metres, half angle in degrees
        internal string counter="NONE"; internal int counterLeft,dimmer;
        internal float ignitionArmed; internal bool ignition,cold;
        // fuel
        internal float fuel,fuelKg,fuelMax,cg,cgFore,cgAft,mass,massMax=36741; internal bool leak;       // cg, limits: % of the wing chord
        internal readonly Tank[] tanks=new Tank[16]; internal int tankCount; internal float endurance;
        // stores, in the order of Fit.cs
        internal readonly Rack[] racks=new Rack[MaxSets]; internal int rackCount; internal const int MaxSets=24;
        internal readonly Station[] stations=new Station[16]; internal int stationCount;     // as many as Touch.Station0 to Station15
        internal readonly Place[] places=new Place[48]; internal int placeCount;             // every single round where it hangs
        internal float storesKg;
        // airframe
        internal readonly float[] health=new float[64];   // by outline index, left then right; -1 = gone, else 0..100
        internal int lost,damaged; internal readonly string[] faults=new string[8]; internal readonly int[] faultLevel=new int[8];
        internal int faultCount,faultMore;                // lines of the list, faults beyond them (the last line then says how many)
        internal const float Weak=85;                     // hit points below which a part counts as damaged
        // map
        internal readonly Mark[] marks=new Mark[192]; internal int markCount; internal float mapRange=40;
        internal readonly Target[] targets=new Target[8]; internal int targetCount,targetTotal; internal int missiles;
        internal readonly float[] threat=new float[8],threatRange=new float[8]; internal readonly string[] threatSeeker=new string[8]; internal int threats;   // missiles on the own aircraft: true bearing, metres, kind of seeker
        // warning receiver and jammer
        internal readonly Emitter[] emitters=new Emitter[12]; internal int emitterCount;
        internal bool jammerFitted; internal float ecm,charge=float.NaN; internal int flares,flaresFull;      // ecm, charge: 0..1
        internal int friends,hostiles;
        // camera: 0 none, 1 own sensor camera, 2 targeting camera, 3 landing camera
        internal int feed; internal float lookSide,lookUp,field=36; internal bool infrared,narrow,lased;

        /// <summary>rpm, total, nozzle: 1 = 100 %. dry and wet thrust in kN. egt is an estimate.</summary>
        internal struct Engine{internal float rpm,dry,wet,total,flow,egt,nozzle;internal bool gone,fire,damaged,off;}
        internal struct Tank{internal string name;internal float level,capacity;internal bool gone;}
        internal struct Rack{internal string name,store;internal float kg;internal int left,full,port,portFull;internal bool active,portGone,starGone,gone;}   // port = rounds left of the centre line
        /// <summary>One round: metres right of the centre line and aft of the nose tip, length in metres. gun = the cannon.</summary>
        internal struct Place{internal float x,s,length;internal int set;internal bool spent,gone,active,gun;}
        /// <summary>A radar or a jammer heard in the last seconds. ratio: strength of the own echo there, 1 = the edge at which it sees this aircraft. age 0 new to 1 forgotten.</summary>
        internal struct Emitter{internal string name;internal float bearing,ratio,age;internal bool seen,target,jams,air;}
        internal struct Station{internal string name;internal int left,full;internal bool active;internal float range;}
        internal struct Target{internal string name;internal float bearing,range,height,speed,heading,closure;internal bool hostile,fresh;}
        internal enum Kind:byte{Friend,Air,Ground,Ship,Missile,Base,Field,Waypoint,Target}
        internal struct Mark{internal float x,z,heading,weapon,radar;internal Kind kind;internal bool stale,selected;internal string name;}

        internal static readonly int Pieces=InstrumentPanel.Plan.Length;
        internal int Health(int outline,bool right)=>right?outline+Pieces:outline;
    }

    internal sealed partial class InstrumentPanel
    {
        // Draft of the trunk from the part table T1 of rulings.md; Source/QA/planform.py --write replaces it once the master shape has its parts.
        // Pieces with a trailing _ come in pairs. Drawn in this order.
        internal static readonly Outline[] Plan=
        {
            // planform begin
            new Outline("nose",0f,0f,.18f,.5f,.30f,1f,.41f,1.5f,.52f,2.21f,0f,2.21f),
            new Outline("wing1_",2.05f,9.23f,3.91f,11.08f,3.91f,14.11f,2.05f,14.11f),
            new Outline("flap_",2.05f,14.11f,3.9f,14.11f,3.9f,14.91f,2.05f,14.91f),
            new Outline("wing2_",3.91f,11.08f,5.73f,12.88f,5.73f,14.8f,3.91f,14.13f),
            new Outline("aileron_",3.92f,14.13f,5.55f,14.74f,5.55f,15.28f,3.92f,14.91f),
            new Outline("wingtip_",5.73f,12.88f,6.525f,13.9f,5.73f,15.32f),
            new Outline("elevator_",1.92f,16.03f,2.69f,16.93f,2.69f,16.53f,4.24f,18.35f,4.32f,18.62f,4.15f,19.04f,3.84f,19.43f,1.8f,18.98f),
            new Outline("cockpit",0f,2.21f,.52f,2.21f,.61f,3f,.62f,5f,.62f,7.41f,0f,7.41f),
            new Outline("fuselage_F",0f,7.41f,.73f,7.41f,.73f,9.8f,0f,9.8f),
            new Outline("F15EX",0f,9.8f,1.39f,9.8f,1.39f,12.85f,0f,12.85f),
            new Outline("fuselage_R",0f,12.85f,1.33f,12.85f,1.33f,16.73f,0f,16.73f),
            new Outline("intake_",.62f,5.28f,1.42f,5.45f,1.5f,6.8f,1.6f,7.9f,.73f,7.9f,.62f,7.41f),
            new Outline("duct_",.73f,7.9f,1.5f,7.9f,1.5f,9.8f,.73f,9.8f),
            new Outline("cft_",1.5f,6.9f,1.73f,7.5f,1.94f,8.5f,2.08f,9.4f,2.08f,14.9f,1.95f,16f,1.5f,16.6f,1.42f,12f),
            new Outline("boom_",1.33f,14.17f,2.05f,14.17f,2.05f,15.02f,1.86f,16.63f,1.76f,18f,1.75f,18.85f,1.56f,18.85f,1.23f,17.6f),
            new Outline("nozzle_",.15f,16.73f,1.25f,16.73f,1.1f,17.92f,.3f,17.92f),
            new Outline("fin_",1.66f,15.2f,1.84f,15.2f,1.84f,17.3f,1.66f,17.3f),
            new Outline("rudder_",1.66f,17.3f,1.84f,17.3f,1.84f,18.1f,1.66f,18.1f),
            new Outline("beaver",0f,14.25f,.13f,14.25f,.13f,16.9f,0f,16.9f),
            new Outline("engine_",.2f,13.1f,1.2f,13.1f,1.2f,16.6f,.2f,16.6f),
            new Outline("gearbay_",.8f,9.95f,1.35f,9.95f,1.35f,12.7f,.8f,12.7f),
            // planform end
        };
        /// <summary>Fault level of one piece, as in the list of the systems page: 0 none, 1 amber, 2 red.</summary>
        static int Trouble(Readings r,string part,float hp,int side)
        {
            int level=hp<0?2:hp<Readings.Weak?1:0;
            if(part!="engine_" && part!="nozzle_")return level;
            ref var e=ref r.engines[side];
            return e.gone||e.fire?2:e.off&&!r.cold?Math.Max(level,1):level;
        }
        internal static bool Pair(string part)=>part[part.Length-1]=='_';
        static bool Inside(string part)=>part=="beaver" || part=="engine_" || part=="gearbay_";
        /// <summary>Own aircraft from above as a line drawing, nose up. top = pixel row of the nose tip, scale = pixels per metre.
        /// health: damaged parts are filled and outlined in amber or red, lost ones are only a red outline, and the parts inside the hull are drawn too.</summary>
        void Airplane(Readings r,float cx,float top,float scale,bool health,Color32 skin,Color32 rim,float weight=1.5f)
        {
            for(int i=0;i<Plan.Length;i++)
            {
                var p=Plan[i];
                if(!health && Inside(p.part))continue;
                bool single=!Pair(p.part);
                for(int side=0;side<2;side++)
                {
                    float hp=r.health[r.Health(i,side==1 && !single)];
                    int bad=health?Trouble(r,p.part,hp,side):0;
                    var fill=bad==0||hp<0?skin:bad>1?RedFill:AmberFill;
                    var line=bad==0?rim:bad>1?Fire:Amber;
                    float d=side==0?-1:1;
                    int n=p.xy.Length/2;
                    float fx=0,fy=0,lx=0,ly=0;
                    for(int pass=0;pass<2;pass++)
                    {
                        for(int k=0;k<n;k++)
                        {
                            float px=cx+d*p.xy[2*k]*scale,py=top-p.xy[2*k+1]*scale;
                            if(pass==0){Point(px,py);continue;}
                            if(k>0 && !(p.xy[2*k]==0 && p.xy[2*k-2]==0))Stroke(lx,ly,px,py,weight,line);
                            else if(k==0){fx=px;fy=py;}
                            lx=px;ly=py;
                        }
                        if(pass==0)Fill(fill);
                        else if(p.xy[0]!=0 || p.xy[2*n-2]!=0)Stroke(lx,ly,fx,fy,weight,line);
                    }
                }
            }
        }
        void Ellipse(float x,float y,float rx,float ry,float weight,Color32 c,bool broken=false)
        {
            const int n=48;
            if(!(rx>0 && rx<4000))return;
            float lx=x,ly=y+ry;
            for(int i=1;i<=n;i++)
            {
                float t=i*2*MathF.PI/n,u=x+rx*MathF.Sin(t),v=y+ry*MathF.Cos(t);
                if(!broken || (i&2)==0)Stroke(lx,ly,u,v,weight,c);
                lx=u;ly=v;
            }
        }

        // ---- units chosen by the player in the game options ----
        static float Speed(Readings r,float ms)=>r.imperial?ms*1.943844f:ms*3.6f;
        static string SpeedUnit(Readings r)=>r.imperial?"KT":"KM/H";
        static float Height_(Readings r,float m)=>r.imperial?m*3.28084f:m;
        static string HeightUnit(Readings r)=>r.imperial?"FT":"M";
        static float Range(Readings r,float m)=>r.imperial?m/1852f:m*.001f;
        static string RangeUnit(Readings r)=>r.imperial?"NM":"KM";
        /// <summary>Climb in the unit of the player: tens of feet per minute, or tenths of a metre per second.</summary>
        static int Climb(Readings r)=>r.imperial?Round(r.climb*19.685f)*10:Round(r.climb*10);
        static int ClimbPlaces(Readings r)=>r.imperial?0:1;
    }
}
