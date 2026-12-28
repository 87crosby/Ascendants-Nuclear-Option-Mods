using System;
using UnityEngine;

namespace MH47
{
    /// <summary>One plan-view piece, right side, metres x outboard and s aft of the nose.</summary>
    internal sealed class Outline
    {
        internal readonly string part; internal readonly float[] xy;
        internal Outline(string part,params float[] xy){this.part=part;this.xy=xy;}
    }

    /// <summary>Everything the pages may show. Filled on the main thread by Displays.cs, read by the drawing thread. Pairs are left, right; both rotors forward, aft.</summary>
    internal sealed class Readings
    {
        internal bool dark;                              // no power: every page is black
        internal bool imperial;                          // the player's own unit setting
        internal string clock="",alert; internal int alertLevel;
        internal int cautions; internal const int LowAltitude=8,LoadLimit=16;    // bits: 1 warning, 2 caution, 4 engine, 8 low, 16 load
        // flight
        internal float loadLimit=3,speedLimit=87.5f,heading,pitch,sine,cosine=1,speed,msl,agl,climb,g,track,drift,ground,path;
        internal bool moving;
        internal float ahead,right,pushAhead,pushRight;  // ground speed along and across the heading, m/s, and its change, m/s2
        internal float wind,windFrom;                    // m/s, true bearing it comes from
        internal bool hold,holdFitted;                   // hover hold of the game
        // steering: 0 none, 1 target, 2 approach, 3 airbase
        internal int steer; internal string steerName; internal float bearing,range,bankCue,pitchCue,course,localizer,glide;
        internal bool cue,climbCue;
        // drive. Rotor 0 = forward, 1 = aft; engine 0 = number 1 on the left, 1 = number 2 on the right
        internal readonly Rotor[] rotors=new Rotor[2];
        internal readonly Engine[] engines=new Engine[2];
        internal float power,powerMax=1,flow,torque;     // kW of both engines, kg/s, load of the gearboxes: 1 = their limit
        internal bool shaftCut;                          // the synchronising shaft no longer turns the forward rotor
        // controls
        internal float stickPitch,stickRoll,pedal,throttle; // -1..1 as the pilot holds them (pull, right = plus), 0..1
        internal bool armed;                             // the arming switch of the game: on fixed legs the gear key only does this
        internal float ramp;                             // 0 shut .. 1 on the ground, -1 lost
        internal bool navLights,radar,radarFitted;
        internal float radarRange,radarCone; internal bool jammed;   // metres, half angle in degrees
        internal string counter="NONE"; internal int counterLeft,dimmer;
        internal float ignitionArmed; internal bool ignition,cold;
        // fuel
        internal float fuel,fuelKg,fuelMax,cg,cgFore,cgAft,mass,massMax=24494; internal bool leak;       // cg, limits: cm ahead of the middle between the rotors
        internal readonly Tank[] tanks=new Tank[8]; internal int tankCount; internal float endurance;
        // stores, in the order of Fit.cs
        internal const int Racks=16; internal readonly Rack[] racks=new Rack[Racks]; internal int rackCount;
        internal readonly Station[] stations=new Station[12]; internal int stationCount;
        internal readonly Hook[] hooks=new Hook[3];       // forward, centre, aft
        internal int hook; internal float hookLoad;       // of all three: 0 not fitted, 1 up, 2 down, 3 loaded; kg
        // airframe
        internal readonly float[] health=new float[64];   // by outline index, left then right; -1 = gone, else 0..100
        internal int lost,damaged; internal readonly string[] faults=new string[8]; internal readonly int[] faultLevel=new int[8];
        internal int faultCount,faultMore;                // lines of the list, faults beyond them (the last line then says how many)
        internal const float Weak=85;                     // hit points below which a part counts as damaged
        // map
        internal readonly Mark[] marks=new Mark[192]; internal int markCount; internal float mapRange=40;
        internal readonly Target[] targets=new Target[8]; internal int targetCount,targetTotal; internal int missiles;
        internal readonly float[] threat=new float[8],threatRange=new float[8]; internal int threats;   // missiles on the own aircraft: true bearing, metres
        internal int friends,hostiles;
        // camera: 0 none, 1 own sensor camera, 2 targeting camera, 3 landing camera
        internal int feed; internal float lookSide,lookUp,field=36; internal bool infrared,narrow,lased;

        /// <summary>gas = gas generator speed, 1 = 100 %. power in kW, share of the rating, torque: 1 = half of the gearbox limit. egt is an estimate.</summary>
        internal struct Engine{internal float gas,power,share,torque,flow,egt;internal bool gone,failed,damaged,off;}
        /// <summary>speed: 1 = 225 rpm. power in kW. blade = collective angle, fore and side = lean of the disc forward and to the right, degrees.
        /// blades = length of the blades left, 0..1. vortex = how deep the rotor is in its own downwash, 0..1.</summary>
        internal struct Rotor{internal float speed,power,blade,fore,side,blades,vortex;internal bool gone,stopped;}
        internal struct Hook{internal int state;internal float load,line;}      // as hook above; metres of line out
        internal struct Tank{internal string name;internal float level,capacity;internal bool gone;}
        internal struct Rack{internal string name,store;internal float x,s;internal int hook;internal int left,full,port,portFull;internal bool active,twin,cargo,portGone,starGone,gone;}   // place in metres, right and aft of the nose; hook = 1 forward, 2 centre, 3 aft hook, 0 none; twin = places on both sides, port = the rounds on the left one; cargo = goods, not men or guns
        internal struct Station{internal string name;internal int left,full;internal bool active;internal float range;}
        internal struct Target{internal string name;internal float bearing,range,height,speed,heading,closure;internal bool hostile,fresh;}
        internal enum Kind:byte{Friend,Air,Ground,Ship,Missile,Base,Field,Waypoint,Target}
        internal struct Mark{internal float x,z,heading,weapon,radar;internal Kind kind;internal bool stale,selected;internal string name;}

        internal static readonly int Pieces=InstrumentPanel.Plan.Length;
        internal int Health(int outline,bool right)=>right?outline+Pieces:outline;
    }

    internal sealed partial class InstrumentPanel
    {
        // Written by Source/QA/planform.py --write from the master shape. Pieces with a trailing _ come in pairs. Drawn in this order.
        internal static readonly Outline[] Plan=
        {
            // planform begin
            new Outline("nose",0f,0f,0.05f,0f,0.27f,0.06f,0.49f,0.24f,1.04f,1.2f,0f,1.2f),
            new Outline("cockpit",0f,1.2f,1.04f,1.2f,1.17f,1.55f,1.27f,1.96f,1.32f,2.45f,1.32f,2.92f,0f,2.92f),
            new Outline("cabin_F",0f,2.92f,1.32f,2.92f,1.32f,5.3f,0f,5.3f),
            new Outline("tail",0f,12.75f,1.32f,12.75f,1.3f,14.19f,1.21f,15.05f,1.12f,15.37f,1f,15.58f,0.87f,15.74f,0.66f,15.9f,0f,15.9f),
            new Outline("MH47",0f,5.3f,1.22f,5.3f,1.22f,10.3f,0f,10.3f),
            new Outline("fuselage_R",0f,10.3f,1.22f,10.3f,1.22f,12.75f,0f,12.75f),
            new Outline("wall_",1.32f,5.3f,1.32f,10.3f,1.22f,10.3f,1.22f,5.3f),
            new Outline("gunbay_",1.32f,10.3f,1.32f,12.75f,1.22f,12.75f,1.22f,10.3f),
            new Outline("floor",0f,5.55f,0.55f,5.55f,0.55f,10.05f,0f,10.05f),
            new Outline("floor_R",0f,10.55f,0.42f,10.55f,0.42f,11f,0f,11f),
            new Outline("ramp",0f,14.95f,0.62f,14.95f,0.55f,15.6f,0f,15.6f),
            new Outline("tank_",1.38f,3.86f,1.74f,3.92f,1.97f,4.05f,2.14f,4.25f,2.26f,4.51f,2.38f,5.09f,2.39f,7.04f,1.32f,7.04f,1.32f,3.86f),
            new Outline("sponson_",2.39f,7.06f,2.37f,10f,2.3f,10.13f,2.01f,10.4f,1.94f,10.67f,1.9f,12.54f,1.83f,12.95f,1.72f,13.21f,1.34f,13.61f,1.31f,13.61f,1.32f,7.06f),
            new Outline("intake_",1.34f,11.32f,1.44f,11.38f,1.49f,11.43f,1.83f,11.96f,1.84f,12.02f,1.82f,12.07f,1.73f,12.13f,0.85f,12.13f,0.76f,12.07f,0.74f,12.02f,0.75f,11.96f,1.09f,11.43f,1.14f,11.38f,1.25f,11.32f),
            new Outline("engine_",1.67f,12.13f,1.65f,12.99f,1.63f,13.21f,1.6f,13.3f,1.6f,13.44f,0.98f,13.44f,0.98f,13.3f,0.95f,13.21f,0.93f,12.99f,0.91f,12.13f),
            new Outline("exhaust_",1.68f,13.44f,1.71f,13.49f,1.73f,13.58f,1.73f,14.62f,1.71f,14.76f,0.87f,14.76f,0.85f,14.62f,0.85f,13.58f,0.87f,13.49f,0.9f,13.44f),
            new Outline("pylon_F",0f,1.55f,0.24f,1.59f,0.43f,1.73f,0.53f,1.94f,0.55f,2.18f,0.55f,2.6f,0.51f,2.84f,0.19f,3.55f,0.14f,3.84f,0.11f,3.9f,0f,3.92f),
            new Outline("pylon_A",0f,11.48f,0.15f,11.5f,0.28f,11.58f,0.41f,11.77f,0.48f,11.99f,0.51f,12.29f,0.51f,14.59f,0f,14.6f),
            new Outline("fin_A",0f,14.6f,0.51f,14.67f,0.45f,15.66f,0.38f,15.69f,0f,15.69f),
            new Outline("hub_F",0f,1.72f,0.11f,1.73f,0.21f,1.78f,0.3f,1.84f,0.36f,1.93f,0.41f,2.03f,0.42f,2.14f,0.41f,2.25f,0.36f,2.35f,0.3f,2.44f,0.21f,2.5f,0.11f,2.55f,0f,2.56f),
            new Outline("hub_A",0f,13.6f,0.11f,13.61f,0.21f,13.66f,0.3f,13.72f,0.36f,13.81f,0.41f,13.91f,0.42f,14.02f,0.41f,14.13f,0.36f,14.23f,0.3f,14.32f,0.21f,14.38f,0.11f,14.43f,0f,14.44f),
            new Outline("stub_",1.3f,4.24f,1.86f,4.28f,2.5f,4.34f,2.9f,4.38f,2.9f,4.96f,2.5f,4.99f,1.86f,5.03f,1.3f,5.06f),
            new Outline("probe",1.4f,-1.6f,1.6f,-1.6f,1.6f,4.05f,1.4f,4.05f),
            new Outline("radar",1.58f,1.35f,1.82f,1.35f,2.08f,1.75f,2.08f,4.15f,1.32f,4.15f,1.32f,1.75f),
            // planform end
        };
        // Rotors of shape.py: both hubs stand on the centre line, the discs overlap.
        internal const float FrontHub=2.14f,AftHub=14.02f,Radius=9.144f,Middle=8.08f;
        static readonly float[] Screen_={.05f,1.09f,.29f,1.10f,.70f,1.16f,1.03f,1.34f,.88f,1.55f,.50f,1.44f,.05f,1.42f};      // windscreen pane
        /// <summary>Fault level of one piece, as in the list of the systems page: 0 none, 1 amber, 2 red.</summary>
        static int Trouble(Readings r,string part,float hp,int side)
        {
            int level=hp<0?2:hp<Readings.Weak?1:0;
            if(part=="engine_"){ref var e=ref r.engines[side];return e.gone||e.failed?2:e.off&&!r.cold?Math.Max(level,1):level;}
            if(part=="hub_F"||part=="hub_A"){ref var o=ref r.rotors[part=="hub_F"?0:1];return o.gone||o.blades<.7f?2:o.blades<.99f?Math.Max(level,1):level;}
            return level;
        }
        internal static bool Pair(string part)=>part[part.Length-1]=='_';
        /// <summary>Side of a piece that exists once and off the centre line: the refuelling probe right, the radar pod left. 0 = symmetric.</summary>
        static int Lone(string part)=>part=="probe"?1:part=="radar"?-1:0;
        /// <summary>Own aircraft from above as a line drawing, nose up. top = pixel row of the nose tip, scale = pixels per metre.
        /// lying: the nose points to the left instead, top = pixel column of the nose tip and cx the row of the centre line.
        /// health: damaged parts are filled and outlined in amber or red, lost ones are only a red outline.</summary>
        void Airplane(Readings r,float cx,float top,float scale,bool health,Color32 skin,Color32 rim,bool rotors=true,bool lying=false,float weight=1.5f)
        {
            // Right of the aircraft is up when the nose points left.
            float X(float x,float s)=>lying?top+s*scale:cx+x*scale;
            float Y(float x,float s)=>lying?cx+x*scale:top-s*scale;
            for(int i=0;i<Plan.Length;i++)
            {
                var p=Plan[i];
                if(!health && (p.part=="floor"||p.part=="floor_R"||p.part=="ramp"||p.part=="wall_"||p.part=="gunbay_"))continue;     // they lie under or in the skin: shown only as damage
                bool single=!Pair(p.part);int lone=Lone(p.part);
                for(int side=0;side<2;side++)
                {
                    float d=side==0?-1:1;
                    if(lone!=0 && lone!=(int)d)continue;
                    float hp=r.health[r.Health(i,side==1 && !single)];
                    int bad=health?Trouble(r,p.part,hp,side):0;
                    if(bad==0 && (p.part=="floor"||p.part=="floor_R"))continue;
                    var fill=bad==0||hp<0?skin:bad>1?RedFill:AmberFill;
                    var line=bad==0?rim:bad>1?Fire:Amber;
                    int n=p.xy.Length/2;
                    for(int k=0;k<n;k++)Point(X(d*p.xy[2*k],p.xy[2*k+1]),Y(d*p.xy[2*k],p.xy[2*k+1]));
                    Fill(fill);
                    for(int k=0,j=n-1;k<n;j=k++)
                    {
                        float a=p.xy[2*j],b=p.xy[2*k];
                        if(a==0 && b==0)continue;                   // no line along the middle of a symmetric piece
                        Stroke(X(d*a,p.xy[2*j+1]),Y(d*a,p.xy[2*j+1]),X(d*b,p.xy[2*k+1]),Y(d*b,p.xy[2*k+1]),weight,line);
                    }
                }
            }
            for(int d=-1;d<=1;d+=2)
                for(int k=0,j=Screen_.Length-2;k<Screen_.Length;j=k,k+=2)
                    Stroke(X(d*Screen_[j],Screen_[j+1]),Y(d*Screen_[j],Screen_[j+1]),X(d*Screen_[k],Screen_[k+1]),Y(d*Screen_[k],Screen_[k+1]),1.2f,rim);
            if(!rotors)return;
            for(int i=0;i<2;i++)
            {
                ref var o=ref r.rotors[i];
                float s=i==0?FrontHub:AftHub;
                var tone=!health?rim:o.gone||o.blades<.7f?Fire:o.blades<.99f?Amber:Dim;
                Ellipse(X(0,s),Y(0,s),Radius*scale,Radius*scale,o.stopped?1.2f:1.8f,tone,o.gone||o.stopped);
            }
        }
        /// <summary>Own aircraft as a small symbol: two discs that overlap, on the line of the fuselage. size = half its length without the discs.</summary>
        void Tandem(float x,float y,float size,Color32 c)
        {
            Stroke(x,y-size,x,y+size,4.4f,c);
            Arc(x,y+size*.62f,size*.82f,0,360,2.2f,c);Arc(x,y-size*.62f,size*.82f,0,360,2.2f,c);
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
