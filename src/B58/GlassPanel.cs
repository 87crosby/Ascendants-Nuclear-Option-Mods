using System;
using UnityEngine;

namespace B58
{
    /// <summary>One plan-view piece, right side, metres x outboard and s aft of the nose.</summary>
    internal sealed class Outline
    {
        internal readonly string part; internal readonly float[] xy;
        internal Outline(string part,params float[] xy){this.part=part;this.xy=xy;}
    }

    /// <summary>Everything the pages may show. Filled on the main thread by Displays.cs, read by the drawing thread. Pairs are left, right. Engines count from the left: 1 left outer, 2 left inner, 3 right inner, 4 right outer.</summary>
    internal sealed class Readings
    {
        internal const int Jets=4;
        internal bool dark;                              // no power: every page is black
        internal bool imperial;                          // the player's own unit setting
        internal string clock="",alert; internal int alertLevel;
        internal int cautions; internal const int LowAltitude=8,LoadLimit=16;    // bits of Displays.Lamps
        // flight
        internal float loadLimit=4.5f,machLimit=1.1f,gMax=1,heading,pitch,sine,cosine=1,speed,mach,msl,agl,climb,g,alpha,track,drift,ground,path;
        internal bool moving,stall;
        // dash page: envelope over height, Mach numbers every EnvelopeStep metres from the sea up; stall NaN = this weight cannot be held there. trail = where the aircraft was
        internal const int Levels=13; internal const float EnvelopeStep=1500; internal readonly float[] limitMach=new float[Levels],stallMach=new float[Levels];
        internal const int Trail=32; internal readonly float[] trailMach=new float[Trail],trailHeight=new float[Trail]; internal int trailCount,trailNext;
        internal float flowDry=4.4f,flowWet=13.6f,ram=1;  // kg/s of all four engines at full dry power and in full reheat; ram = factor on the reheat thrust now
        internal int crack;                              // 0 whole, 1 to 3: cracked glass
        // steering: 0 none, 1 target, 2 approach, 3 airbase, 4 waypoint of the mission
        internal int steer; internal string steerName; internal float bearing,range,bankCue,pitchCue,course,localizer,glide;
        internal bool cue,climbCue;
        internal readonly Way[] ways=new Way[MaxWays]; internal int wayCount; internal const int MaxWays=8; internal bool wayChosen;     // places of the navigation page, nearest first
        internal readonly Engine[] engines=new Engine[Jets];
        internal float flow;                             // kg/s of all engines
        // controls
        internal bool wingLost;
        internal readonly float[] surface=new float[5];   // degrees: elevon inner left, inner right, outer left, outer right (trailing edge up = plus), rudder (right = plus); not a number = lost
        internal float stickPitch,stickRoll,pedal,throttle; // -1..1 as the pilot holds them (pull, right = plus), 0..1
        internal string gear="---"; internal bool navLights,radar,radarFitted,assist;
        internal float radarRange,radarCone; internal bool jammed;   // metres, half angle in degrees
        internal string counter="NONE"; internal int counterLeft,dimmer;
        internal float ignitionArmed; internal bool ignition,cold;
        // fuel
        internal float fuel,fuelKg,fuelMax,cg,cgFore,cgAft,mass,massMax=80000; internal bool leak;       // cg, limits: % of the mean chord
        internal readonly Tank[] tanks=new Tank[16]; internal int tankCount; internal float endurance;
        // stores, in the order of Fit.cs: 0 bay A, 1 bay B, 2 long store, 3 wing pylons, 4 belly pod
        internal const int BayA=0,BayB=1,Long=2,Pylons=3,Pod=4;
        internal readonly Rack[] racks=new Rack[MaxSets]; internal int rackCount; internal const int MaxSets=24;
        internal readonly float[] door=new float[3];      // doors of bay A, of bay B, of the pod: 0 shut to 1 open, not a number = gone or not there
        internal readonly bool[] held=new bool[3];        // the crew holds these doors open
        internal float bulkhead;                          // panel between the bays: 0 in its place, 1 slid away for a long store
        internal readonly Station[] stations=new Station[16]; internal int stationCount;     // as many as Touch.Station0 to Station15
        internal readonly Place[] places=new Place[96]; internal int placeCount;             // every single round where it hangs: up to 32 in each bay, the rest on the pylons
        internal float storesKg;
        // airframe
        internal readonly float[] health=new float[64];   // by outline index, left then right; -1 = gone, else 0..100
        internal int lost,damaged; internal readonly string[] faults=new string[8]; internal readonly int[] faultLevel=new int[8];
        internal int faultCount,faultMore;                // lines of the list, faults beyond them (the last line then says how many)
        internal const float Weak=85;                     // hit points below which a part counts as damaged
        // map
        internal readonly Mark[] marks=new Mark[192]; internal int markCount; internal float mapRange=40;
        internal readonly Target[] targets=new Target[8]; internal int targetCount,targetTotal; internal int missiles;
        internal readonly float[] threat=new float[8],threatRange=new float[8],threatTime=new float[8]; internal readonly string[] threatSeeker=new string[8]; internal int threats;   // missiles on the own aircraft: true bearing, metres, seconds to go, kind of seeker
        // warning receiver and jammer
        internal readonly Emitter[] emitters=new Emitter[12]; internal int emitterCount;
        internal bool jammerFitted; internal float ecm,charge=float.NaN; internal int flares,flaresFull;      // ecm, charge: 0..1
        internal int friends,hostiles;
        // camera: 0 none, 1 own sensor camera, 2 targeting camera, 3 landing camera
        internal int feed; internal float lookSide,lookUp,field=36; internal bool infrared,narrow,lased;

        /// <summary>rpm, total, nozzle, spike: 1 = 100 % (spike 0 back, 1 forward). dry and wet thrust in kN. egt is an estimate.</summary>
        internal struct Engine{internal float rpm,dry,wet,total,flow,egt,nozzle,spike;internal bool gone,fire,damaged,off;}
        internal struct Tank{internal string name;internal float level,capacity;internal bool gone;}
        /// <summary>port = rounds left of the centre line. station = entry of stations that fires this set, -1 = none.</summary>
        internal struct Rack{internal string name,store;internal float kg;internal int left,full,port,portFull,station;internal bool active,portGone,starGone,gone;}
        /// <summary>One round: metres right of the centre line and aft of the nose tip, length in metres. gun = a cannon.</summary>
        internal struct Place{internal float x,s,length;internal int set;internal bool spent,gone,active,gun;}
        /// <summary>A radar or a jammer heard in the last seconds. ratio: strength of the own echo there, 1 = the edge at which it sees this aircraft. age 0 new to 1 forgotten.</summary>
        internal struct Emitter{internal string name;internal float bearing,ratio,age;internal bool seen,target,jams,air;}
        internal struct Station{internal string name;internal int left,full;internal bool active;internal float range;}
        internal struct Target{internal string name;internal float bearing,range,height,speed,heading,closure;internal bool hostile,fresh;}
        /// <summary>Airbase of the own side or goal of the mission. base_ = airbase.</summary>
        internal struct Way{internal string name;internal float bearing,range;internal bool base_,chosen,runway;}
        internal enum Kind:byte{Friend,Air,Ground,Ship,Missile,Base,Field,Waypoint,Target}
        internal struct Mark{internal float x,z,heading,weapon,radar;internal Kind kind;internal bool stale,selected;internal string name;}

        internal static readonly int Pieces=InstrumentPanel.Plan.Length;
        internal int Health(int outline,bool right)=>right?outline+Pieces:outline;
        /// <summary>Thrust of all engines as a share of the most they can give.</summary>
        internal float Power(){float sum=0;foreach(var e in engines)sum+=e.total;return sum/Jets;}
    }

    internal sealed partial class InstrumentPanel
    {
        // Cut from shape.py (wing edges, fuselage half widths, nacelle rings); Source/QA/planform.py compares it with the master shape.
        // Pieces with a trailing _ come in pairs. Drawn in this order: the engine pods hang below the wing, so they come first.
        internal static readonly Outline[] Plan=
        {
            // planform begin
            new Outline("intakeI_",4.18f,8.25f,4.24f,8.8f,4.27f,9.35f,4.29f,9.9f,3.13f,9.9f,3.15f,9.35f,3.17f,8.8f,3.24f,8.25f,3.5f,8.25f,3.71f,7.85f,3.91f,8.25f),
            new Outline("engineI_",4.29f,9.9f,4.3f,11.47f,4.28f,13.03f,4.23f,14.6f,3.19f,14.6f,3.13f,13.03f,3.12f,11.47f,3.13f,9.9f),
            new Outline("nozzleI_",4.23f,14.6f,4.2f,15.07f,4.16f,15.55f,3.25f,15.55f,3.22f,15.07f,3.19f,14.6f),
            new Outline("intakeO_",7.07f,15.3f,7.14f,15.85f,7.17f,16.4f,7.18f,16.95f,6.03f,16.95f,6.04f,16.4f,6.07f,15.85f,6.13f,15.3f,6.4f,15.3f,6.6f,14.9f,6.81f,15.3f),
            new Outline("engineO_",7.18f,16.95f,7.19f,18.52f,7.18f,20.08f,7.12f,21.65f,6.09f,21.65f,6.03f,20.08f,6.02f,18.52f,6.03f,16.95f),
            new Outline("nozzleO_",7.12f,21.65f,7.09f,22.12f,7.06f,22.6f,6.15f,22.6f,6.11f,22.12f,6.09f,21.65f),
            new Outline("wing1_",.8f,8.64f,3.1f,12.62f,3.1f,21.33f,1.44f,21.33f,1.44f,23.69f,.8f,23.81f),
            new Outline("elevonI_",1.44f,21.33f,3.1f,21.33f,3.1f,23.4f,1.44f,23.69f),
            new Outline("wing2_",3.1f,12.62f,6.05f,17.73f,6.05f,22.88f,6.02f,22.89f,6.02f,21.33f,3.1f,21.33f),
            new Outline("elevonO_",3.1f,21.33f,6.02f,21.33f,6.02f,22.89f,3.1f,23.4f),
            new Outline("wing3_",6.05f,17.73f,8.66f,22.25f,8.66f,22.42f,6.05f,22.88f),
            new Outline("nose",0f,0f,.26f,.6f,.42f,1.2f,.56f,1.8f,.66f,2.4f,.73f,3f,0f,3f),
            new Outline("cockpit",0f,3f,.73f,3f,.83f,4.45f,.85f,5.9f,.82f,7.35f,0f,7.35f),
            new Outline("fuselage_F",0f,7.35f,.82f,7.35f,.8f,8.68f,.8f,10.02f,.8f,11.35f,0f,11.35f),
            new Outline("B58",0f,11.35f,.8f,11.35f,.8f,13.85f,.8f,16.35f,.8f,18.85f,.8f,21.35f,0f,21.35f),
            new Outline("fuselage_R",0f,21.35f,.8f,21.35f,.78f,22.51f,.75f,23.68f,.67f,24.84f,.56f,26f,0f,26f),
            new Outline("tailcone",0f,26f,.56f,26f,.47f,26.65f,.36f,27.3f,.21f,27.95f,0f,27.95f),
            new Outline("fin",0f,20.8f,.1f,23f,.16f,26f,.16f,29.2f,0f,29.5f),
            new Outline("rudder",0f,26f,.16f,26.1f,.16f,29.2f,0f,29.2f),
            new Outline("gearbay_",1.4f,11.1f,2.66f,11.98f,2.66f,17.05f,1.4f,17.05f),
            // planform end
        };
        /// <summary>Index in Readings.engines of a pod part, -1 = no pod part. side 0 left, 1 right.</summary>
        internal static int Jet(string part,int side)
        {
            bool inner=part=="engineI_"||part=="nozzleI_"||part=="intakeI_",outer=part=="engineO_"||part=="nozzleO_"||part=="intakeO_";
            return inner?1+side:outer?3*side:-1;
        }
        /// <summary>Fault level of one piece, as in the list of the systems page: 0 none, 1 amber, 2 red.</summary>
        static int Trouble(Readings r,string part,float hp,int side)
        {
            int level=hp<0?2:hp<Readings.Weak?1:0,jet=Jet(part,side);
            if(jet<0)return level;
            ref var e=ref r.engines[jet];
            return e.gone||e.fire?2:e.off&&!r.cold?Math.Max(level,1):level;
        }
        internal static bool Pair(string part)=>part[part.Length-1]=='_';
        static bool Inside(string part)=>part=="gearbay_";
        /// <summary>Own aircraft from above as a line drawing, nose up. top = pixel row of the nose tip, scale = pixels per metre.
        /// health: damaged parts are filled and outlined in amber or red, lost ones are only a red outline, and what hangs below the wing is drawn over it.</summary>
        void Airplane(Readings r,float cx,float top,float scale,bool health,Color32 skin,Color32 rim,float weight=1.5f)
        {
            for(int layer=0;layer<(health?2:1);layer++)
                for(int i=0;i<Plan.Length;i++)
                {
                    var p=Plan[i];
                    bool below=Inside(p.part) || Jet(p.part,0)>=0;
                    if(Inside(p.part) && !health || layer==1 && !below)continue;
                    bool single=!Pair(p.part);
                    for(int side=0;side<2;side++)
                    {
                        float hp=r.health[r.Health(i,side==1 && !single)];
                        int bad=health?Trouble(r,p.part,hp,side):0;
                        if(layer==1 && bad==0)continue;           // whole pods stay behind the wing
                        Piece(p,cx,top,scale,side==0?-1:1,bad==0||hp<0?skin:bad>1?RedFill:AmberFill,bad==0?rim:bad>1?Fire:Amber,weight);
                    }
                }
        }
        void Piece(Outline p,float cx,float top,float scale,float d,Color32 fill,Color32 line,float weight)
        {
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
