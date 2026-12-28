using System;
using UnityEngine;

namespace F35A
{
    /// <summary>One plan-view piece, right side, metres x outboard and s aft of the nose.</summary>
    internal sealed class Outline
    {
        internal readonly string part; internal readonly float[] xy;
        internal Outline(string part,params float[] xy){this.part=part;this.xy=xy;}
    }

    /// <summary>Everything the pages may show. Filled on the main thread by Displays.cs, read by the drawing thread.</summary>
    internal sealed class Readings
    {
        internal bool dark;                              // no power: every page is black
        internal bool imperial;                          // the player's own unit setting
        internal string clock="",alert; internal int alertLevel;
        internal int cautions; internal const int LowAltitude=8,LoadLimit=16;    // bits of Displays.Lamps
        // flight
        internal float loadLimit=9,machLimit=1.06f,heading,pitch,sine,cosine=1,speed,mach,msl,agl,climb,g,alpha,track,drift,ground,path;
        internal bool moving,stall;
        // steering: 0 none, 1 target, 2 approach, 3 airbase
        internal int steer; internal string steerName; internal float bearing,range,bankCue,pitchCue,course,localizer,glide;
        internal bool cue,climbCue;
        // controls: 0 in, 1 fully out
        internal float flaps,slats; internal bool wingLost;
        internal readonly float[] surface=new float[8];   // degrees: LEF, flaperon, stabilator, rudder, left then right. Trailing edge up or right = plus, LEF down = plus; not a number = lost
        internal float stickPitch,stickRoll,pedal,throttle; // -1..1 as the pilot holds them (pull, right = plus), 0..1
        internal string gear="---"; internal bool navLights,radar,radarFitted,assist;
        internal float radarRange,radarCone; internal bool jammed;   // metres, half angle in degrees
        internal string counter="NONE"; internal int counterLeft,dimmer;
        internal float ignitionArmed; internal bool ignition,cold;
        internal readonly Engine[] engines=new Engine[1];
        internal float flow;
        // fuel
        internal float fuel,fuelKg,fuelMax,cgMac,cgFore,cgAft,mass; internal bool leak;
        internal readonly Tank[] tanks=new Tank[16]; internal int tankCount; internal float endurance;
        // stores
        internal readonly Rack[] racks=new Rack[12]; internal int rackCount;
        internal readonly Station[] stations=new Station[8]; internal int stationCount;
        internal readonly float[] doors=new float[2];     // left, right bay: 0 closed .. 1 open, -1 lost
        // airframe
        internal readonly float[] health=new float[64];   // by outline index, left then right; -1 = gone, else 0..100
        internal int lost,damaged; internal readonly string[] faults=new string[8]; internal readonly int[] faultLevel=new int[8];
        internal int faultCount,faultMore;                // lines of the list, faults beyond them (the last line then says how many)
        internal const float Weak=85;                     // hit points below which a part counts as damaged
        // map
        internal readonly Mark[] marks=new Mark[192]; internal int markCount; internal float mapRange=80;
        internal readonly Target[] targets=new Target[8]; internal int targetCount,targetTotal; internal int missiles;
        internal readonly float[] threat=new float[8],threatRange=new float[8]; internal int threats;   // missiles on the own aircraft: true bearing, metres
        internal int friends,hostiles;
        // camera: 0 none, 1 own EOTS camera, 2 targeting camera, 3 landing camera
        internal int feed; internal float lookSide,lookUp,field=36; internal bool infrared,narrow,lased;

        internal struct Engine{internal float rpm,dry,wet,total,flow,egt,nozzle;internal bool gone,fire,damaged,off;}
        internal struct Tank{internal string name;internal float level,capacity;internal bool gone;}
        internal struct Rack{internal string name,store;internal int left,full,port,portFull;internal bool active,portGone,starGone,gone;}   // port = rounds left of the centre line
        internal struct Station{internal string name;internal int left,full;internal bool active;internal float range;}
        internal struct Target{internal string name;internal float bearing,range,height,speed,heading,closure;internal bool hostile,fresh;}
        internal enum Kind:byte{Friend,Air,Ground,Ship,Missile,Base,Field,Waypoint,Target}
        internal struct Mark{internal float x,z,heading,weapon,radar;internal Kind kind;internal bool stale,selected;internal string name;}

        internal static readonly int Pieces=InstrumentPanel.Plan.Length;
        internal int Health(int outline,bool right)=>right?outline+Pieces:outline;
    }

    internal sealed partial class InstrumentPanel
    {
        // From the T3 planforms of Design/notes/rulings.md. Pieces with a trailing _ and the two leading edge flaps come in pairs.
        internal static readonly Outline[] Plan=
        {
            // planform begin
            new Outline("nose",0f,0f,0.12f,0.25f,0.3f,0.65f,0.45f,1f,0.5f,1.36f,0f,1.36f),
            new Outline("cockpit",0f,1.36f,0.5f,1.36f,0.58f,2f,0.7f,3f,0.83f,4f,0.83f,4.9f,0f,4.9f),
            new Outline("fuselage_F",0f,4.9f,0.9f,4.9f,0.9f,5f,0.9f,6f,0.9f,7f,0.9f,8.4f,0f,8.4f),
            new Outline("F35A",0f,8.4f,1.75f,8.4f,1.75f,8.5f,1.75f,10f,1.7f,10.8f,0f,10.8f),
            new Outline("fuselage_R",0f,10.8f,1f,10.8f,1f,11.5f,1f,12.5f,1f,13.3f,0f,13.3f),
            new Outline("nozzle",0f,13.3f,0.6f,13.3f,0.5f,13.8f,0.35f,14.08f,0f,14.08f),
            new Outline("intake_",0.83f,4.26f,1.55f,4.26f,1.69f,5f,1.73f,6f,1.77f,7f,1.76f,7.9f,1.75f,8.4f,0.9f,8.4f,0.9f,4.9f),
            new Outline("boom_",1f,11.5f,1.65f,11.5f,1.56f,12.5f,1.5f,14f,1.05f,14f),
            new Outline("wing1_",1.77f,7.1f,2.18f,7.86f,2.36f,8.42f,3.8f,9.38f,3.8f,11.23f,1.83f,11.72f,1.77f,12.46f),
            new Outline("wing2_",3.8f,9.38f,4.82f,10.06f,4.82f,10.97f,3.8f,11.23f),
            new Outline("wingtip_",4.82f,10.06f,5.27f,10.36f,5.33f,10f,5.33f,11.57f,4.82f,11.7f),
            new Outline("wing1_F",2.36f,7.98f,3.8f,8.96f,3.8f,9.38f,2.36f,8.42f),
            new Outline("wing2_F",3.8f,8.96f,5.27f,9.96f,5.27f,10.36f,3.8f,9.38f),
            new Outline("aileron_",1.83f,11.72f,4.82f,10.97f,4.82f,11.7f,1.83f,12.45f),
            new Outline("elevator_",1.66f,12.55f,3.43f,13.75f,3.43f,15.06f,1.01f,15.66f,0.82f,14.31f,1.6f,14.11f),
            new Outline("fin_",1.4f,11.51f,2.22f,13.49f,2.22f,14.5f,1.44f,13.44f),
            new Outline("rudder_",1.44f,13.44f,2.22f,14.5f,2.22f,14.89f,1.46f,13.88f),
            new Outline("belly_F",0f,2.4f,0.28f,2.4f,0.4f,5.6f,0f,5.6f),
            new Outline("engine",0f,10.95f,0.45f,10.95f,0.45f,13.1f,0f,13.1f),
            new Outline("bay_",0.45f,6.1f,0.95f,6.1f,0.95f,10.2f,0.45f,10.2f),
            new Outline("gearbay_",1.12f,8.6f,1.45f,8.6f,1.45f,11.2f,1.12f,11.2f),
            // planform end
        };
        /// <summary>Fault level of one piece, as in the list of the status page: 0 none, 1 amber, 2 red.</summary>
        static int Trouble(Readings r,string part,float hp)
        {
            int level=hp<0?2:hp<Readings.Weak?1:0;
            if(part!="engine" && part!="nozzle")return level;
            ref var e=ref r.engines[0];
            return e.gone||e.fire?2:e.off&&!r.cold?Math.Max(level,1):level;
        }
        internal static bool Pair(string part)=>part[part.Length-1]=='_' || part=="wing1_F" || part=="wing2_F";
        static bool Inside(string part)=>part=="belly_F" || part=="engine" || part=="bay_" || part=="gearbay_";
        /// <summary>Own aircraft from above as a line drawing, nose up. top = pixel row of the nose tip, scale = pixels per metre.
        /// health: damaged parts are filled and outlined in amber or red, lost ones are only a dim outline.</summary>
        void Airplane(Readings r,float cx,float top,float scale,bool health,Color32 skin,Color32 rim)
        {
            // Order: wing and stabilator, hull, fins, then the marks of the parts inside the hull.
            for(int pass=0;pass<4;pass++)
                for(int i=0;i<Plan.Length;i++)
                {
                    var p=Plan[i];
                    int layer=Inside(p.part)?3:p.part=="fin_"||p.part=="rudder_"?2:p.part=="aileron_"||p.part=="elevator_"||p.part.StartsWith("wing",StringComparison.Ordinal)?0:1;
                    if(layer!=pass || layer==3 && !health)continue;
                    bool single=!Pair(p.part);
                    for(int side=0;side<2;side++)
                    {
                        float hp=r.health[r.Health(i,side==1 && !single)];
                        int bad=health?Trouble(r,p.part,hp):0;
                        var fill=bad==0||hp<0?skin:bad>1?RedFill:AmberFill;      // a lost piece is an empty red outline
                        var line=bad==0?rim:bad>1?Fire:Amber;
                        float d=side==0?-1:1;
                        int n=p.xy.Length/2;
                        float fx=0,fy=0,lx=0,ly=0;
                        for(int pass2=0;pass2<2;pass2++)
                        {
                            for(int k=0;k<n;k++)
                            {
                                float x=p.xy[2*k],s=p.xy[2*k+1];
                                float px=cx+d*x*scale,py=top-s*scale;
                                if(pass2==0){Point(px,py);continue;}
                                if(k>0 && !(p.xy[2*k]==0 && p.xy[2*k-2]==0))Stroke(lx,ly,px,py,1.5f,line);
                                else if(k==0){fx=px;fy=py;}
                                lx=px;ly=py;
                            }
                            if(pass2==0)Fill(fill);
                            else if(p.xy[0]!=0 || p.xy[2*n-2]!=0)Stroke(lx,ly,fx,fy,1.5f,line);
                        }
                    }
                }
        }

        // ---- units chosen by the player in the game options ----
        static float Speed(Readings r,float ms)=>r.imperial?ms*1.943844f:ms*3.6f;
        static string SpeedUnit(Readings r)=>r.imperial?"KT":"KM/H";
        static float Height_(Readings r,float m)=>r.imperial?m*3.28084f:m;
        static string HeightUnit(Readings r)=>r.imperial?"FT":"M";
        static float Range(Readings r,float m)=>r.imperial?m/1852f:m*.001f;
        static string RangeUnit(Readings r)=>r.imperial?"NM":"KM";
    }
}
