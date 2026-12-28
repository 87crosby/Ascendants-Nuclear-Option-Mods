using System;
using UnityEngine;

namespace YF23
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
        internal int cautions; internal const int FireLeft=4,FireRight=8,LowAltitude=16,LoadLimit=32,LowFuel=64;    // bits of Displays.Lamps, 1 = warning, 2 = caution
        // flight
        internal float loadLimit=9,machLimit=1.06f,alphaLimit=30,heading,pitch,sine,cosine=1,speed,mach,msl,agl,climb,g,alpha,track,drift,ground,path,push; // push = gain of speed, m/s2
        internal bool moving,stall;
        // steering: 0 none, 1 target, 2 approach, 3 airbase
        internal int steer; internal string steerName; internal float bearing,range,bankCue,pitchCue,course,localizer,glide;
        internal bool cue,climbCue;
        // controls: 0 in, 1 fully out
        internal float flaps,brake; internal bool wingLost;
        internal readonly float[] surface=new float[8];   // degrees: leading edge flap, flap, aileron, ruddervator, left then right. Trailing edge down and leading edge down = plus; not a number = lost
        internal float stickPitch,stickRoll,pedal,throttle; // -1..1 as the pilot holds them (pull, right = plus), 0..1
        internal string gear="---"; internal bool legDoors; internal bool navLights,radar,radarFitted,assist,comm;
        internal float radarRange,radarCone; internal bool jammed;   // metres, half angle in degrees
        internal string counter="NONE"; internal int counterLeft,dimmer;
        internal int arm;                                // 0 no weapon selected, 1 held by the interlock of gear and ground, 2 armed
        internal float ignitionArmed; internal bool ignition,cold;
        internal readonly Engine[] engines=new Engine[2];
        internal float flow,military=.67f;               // kg/s, dry share of the full thrust
        // fuel
        internal float fuel,fuelKg,fuelMax,cgMac,cgFore,cgAft,mass,massMax=34000; internal bool leak;
        internal readonly Tank[] tanks=new Tank[16]; internal int tankCount; internal float endurance;
        // stores
        internal readonly Rack[] racks=new Rack[12]; internal int rackCount;
        internal readonly Station[] stations=new Station[10]; internal int stationCount;
        internal readonly float[] doors=new float[3];     // front, main left, main right: 0 closed .. 1 open, -1 lost
        // airframe
        internal readonly float[] health=new float[64];   // by outline index, left then right; -1 = gone, else 0..100
        internal int lost,damaged; internal readonly string[] faults=new string[8]; internal readonly int[] faultLevel=new int[8];
        internal int faultCount,faultMore;                // lines of the list, faults beyond them (the last line then says how many)
        internal const float Weak=85;                     // hit points below which a part counts as damaged
        // map
        internal readonly Mark[] marks=new Mark[192]; internal int markCount; internal float mapRange=80;
        internal readonly float[] trailX=new float[Trail],trailZ=new float[Trail]; internal int trail; internal const int Trail=60;   // flown route, metres from the own aircraft, oldest first
        internal float homeX,homeZ; internal bool home;    // nearest own airbase
        internal readonly Target[] targets=new Target[8]; internal int targetCount,targetTotal; internal int missiles;
        internal readonly float[] threat=new float[8],threatRange=new float[8]; internal int threats;   // missiles on the own aircraft: true bearing, metres
        internal int friends,hostiles;
        internal float signature=1; internal int seen;    // own radar echo against the clean aircraft, hostile radars that can see it now
        // camera: 0 none, 1 own nose camera, 2 targeting camera, 3 landing camera
        internal int feed; internal float lookSide,lookUp,field=36; internal bool infrared,narrow,lased;
        internal int view;                                // centre display as the pilot set it: 0 automatic, 1 camera, 2 horizontal situation
        internal int mode;                                // master mode: 0 navigation, 1 air to air, 2 air to ground, 3 gun, -1 a weapon of another kind

        internal struct Engine{internal float rpm,dry,wet,total,flow,egt,nozzle;internal bool gone,fire,damaged,off;}
        internal struct Tank{internal string name;internal float level,capacity;internal bool gone;}
        internal enum Place:byte{Gun,Front,Ground,Air,Inner,Outer,Other}
        internal struct Rack{internal Place place;internal string store;internal int left,full,port,portFull;internal bool active,portGone,starGone,gone;}   // port = rounds left of the centre line
        internal enum Use:byte{Other,Air,Ground,Gun}
        internal struct Station{internal string name;internal int left,full;internal bool active;internal float range;internal Use use;}
        internal struct Target{internal string name;internal float bearing,range,height,speed,heading,closure;internal bool hostile,fresh;}
        internal enum Kind:byte{Friend,Air,Ground,Ship,Missile,Base,Field,Waypoint,Target}
        internal struct Mark{internal float x,z,heading,weapon,radar;internal Kind kind;internal bool stale,selected;internal string name;}  // radar = metres from which its radar sees this aircraft as it is now

        internal static readonly int Pieces=InstrumentPanel.Plan.Length;
        internal int Health(int outline,bool right)=>right?outline+Pieces:outline;
    }

    internal sealed partial class InstrumentPanel
    {
        // Traced from the plan view of Source/Art/shape.py. Pieces with a trailing _ and the two leading edge flaps come in pairs.
        internal static readonly Outline[] Plan=
        {
            // planform begin
            new Outline("nose",0f,0f,0.42f,0.74f,0.58f,1.1f,0.66f,1.44f,0.74f,2.1f,0f,2.1f),
            new Outline("cockpit",0f,2.1f,0.74f,2.1f,1.07f,5.02f,0f,5.02f),
            new Outline("fuselage_F",0f,5.02f,1.07f,5.02f,1.27f,7.03f,2.43f,8.01f,2.45f,8.07f,0f,8.07f),
            new Outline("YF23",0f,8.07f,0.93f,8.07f,0.93f,12.42f,0f,12.42f),
            new Outline("fuselage_R",0f,12.42f,0.5f,12.42f,0.5f,16.95f,0f,16.95f),
            new Outline("tail",0f,16.95f,0.5f,16.95f,0.5f,20.03f,0f,20.45f),
            new Outline("intake_",0.93f,8.07f,1.72f,8.07f,1.72f,12.42f,0.93f,12.42f),
            new Outline("engine_",0.5f,12.42f,1.72f,12.42f,1.72f,14.55f,1.88f,14.55f,1.88f,16.95f,0.5f,16.95f),
            new Outline("nozzle_",0.5f,16.95f,1.88f,16.95f,1.88f,20.03f,1.19f,19.45f,0.5f,20.03f),
            new Outline("wingRoot_",1.72f,8.07f,2.45f,8.07f,2.45f,16.14f,1.88f,16.14f,1.88f,14.55f,1.72f,14.55f),
            new Outline("tail_",1.88f,16.14f,2.45f,16.14f,2.42f,19.86f,2.05f,20.17f,1.88f,20.03f),
            new Outline("wing1_",2.45f,8.03f,2.73f,8.26f,2.73f,9.12f,4.18f,10.16f,4.18f,13.55f,4.15f,13.29f,2.56f,14.47f,2.56f,16.05f,2.45f,16.14f),
            new Outline("wing2_",4.18f,10.16f,5.95f,11.43f,5.95f,13.21f,5.92f,13.23f,5.92f,12.26f,4.21f,13.53f,4.18f,13.55f),
            new Outline("wingtip_",5.95f,11.43f,6.05f,11.51f,6.05f,11.05f,6.65f,11.55f,6.65f,12.62f,5.95f,13.21f),
            new Outline("wing1_F",2.73f,8.26f,4.18f,9.48f,4.18f,10.16f,2.73f,9.12f),
            new Outline("wing2_F",4.18f,9.48f,6.05f,11.05f,6.05f,11.51f,4.18f,10.16f),
            new Outline("flap_",2.56f,14.47f,4.15f,13.29f,4.15f,14.72f,2.56f,16.05f),
            new Outline("aileron_",4.21f,13.53f,5.92f,12.26f,5.92f,13.23f,4.21f,14.67f),
            new Outline("elevator_",2.44f,16.17f,5.06f,18.42f,5.06f,19.13f,3.21f,20.59f,2.44f,19.84f),
            new Outline("gearbay_",1.8f,11.77f,2.35f,11.77f,2.35f,14.4f,1.8f,14.4f),
            // planform end
        };
        // Drawing lines without a part of their own, right side: canopy, bow, end of the upper nozzle flap, inlet.
        // marks begin
        static readonly float[] Canopy={0f,2.44f,0.09f,2.49f,0.16f,2.57f,0.27f,2.76f,0.37f,3f,0.5f,3.4f,0.55f,3.91f,0.54f,4.47f,0.49f,4.79f,0.42f,5.03f,0.34f,5.25f,0.21f,5.46f,0.11f,5.57f,0f,5.62f};
        static readonly float[] Bow={0f,3.54f,0.25f,3.52f,0.51f,3.44f};
        static readonly float[] Trough={0.75f,17.5f,1.19f,17.82f,1.63f,17.5f};
        static readonly float[] Inlet={1.62f,8.99f,2.21f,9.49f,2.45f,9.23f};
        // marks end
        /// <summary>Fault level of one piece, as in the list of the systems page: 0 none, 1 amber, 2 red. side 0 = left.</summary>
        static int Trouble(Readings r,string part,int side,float hp)
        {
            int level=hp<0?2:hp<Readings.Weak?1:0;
            if(part!="engine_" && part!="nozzle_")return level;
            ref var e=ref r.engines[side];
            return e.gone||e.fire?2:e.off&&!r.cold?Math.Max(level,1):level;
        }
        internal static bool Pair(string part)=>part[part.Length-1]=='_' || part=="wing1_F" || part=="wing2_F";
        static readonly int[] Layers=Layer();
        static int[] Layer()
        {
            var k=new int[Plan.Length];
            for(int i=0;i<k.Length;i++)
            {
                string p=Plan[i].part;
                k[i]=p=="gearbay_"?3:p=="elevator_"?2:p=="aileron_"||p=="flap_"||p.StartsWith("wing",StringComparison.Ordinal)&&p!="wingRoot_"?0:1;
            }
            return k;
        }
        /// <summary>Own aircraft from above as a line drawing, nose up. top = pixel row of the nose tip, scale = pixels per metre.
        /// health: damaged parts are filled and outlined in amber or red, lost ones are only a broken outline.</summary>
        void Airplane(Readings r,float cx,float top,float scale,bool health,Color32 skin,Color32 rim,float weight=1.5f)
        {
            // Order: wing, body, tails, then the marks of the parts inside the body. Healthy pieces first, so that no fault line is drawn over.
            for(int pass=0;pass<8;pass++)
                for(int i=0;i<Plan.Length;i++)
                {
                    if(Layers[i]!=pass%4)continue;
                    var p=Plan[i];
                    bool single=!Pair(p.part);
                    for(int side=0;side<2;side++)
                    {
                        float hp=r.health[r.Health(i,side==1 && !single)];
                        int bad=health?Trouble(r,p.part,side,hp):0;
                        if(pass>=4!=(bad>0) || Layers[i]==3 && bad==0)continue;
                        var fill=bad==0||hp<0?skin:bad>1?RedFill:AmberFill;      // a lost piece is an empty red outline
                        Piece(p.xy,cx,top,side==0?-scale:scale,scale,fill,bad==0?rim:bad>1?Fire:Amber,bad>0?weight+.5f:weight,hp<0&&bad>0);
                    }
                }
            if(scale<11)return;
            for(int side=-1;side<=1;side+=2)
            {
                Line_(Canopy,cx,top,side*scale,scale,weight,rim);Line_(Bow,cx,top,side*scale,scale,weight,rim);Line_(Trough,cx,top,side*scale,scale,weight,rim);
            }
        }
        void Piece(float[] xy,float cx,float top,float across,float scale,Color32 fill,Color32 line,float weight,bool broken)
        {
            int n=xy.Length/2;
            for(int k=0;k<n;k++)Point(cx+xy[2*k]*across,top-xy[2*k+1]*scale);
            Fill(fill);
            for(int k=0,j=n-1;k<n;j=k++)
            {
                if(xy[2*k]==0 && xy[2*j]==0)continue;           // centre line of a piece that is drawn in two halves
                float x=cx+xy[2*j]*across,y=top-xy[2*j+1]*scale,ex=cx+xy[2*k]*across,ey=top-xy[2*k+1]*scale;
                if(broken)Dashes(x,y,ex,ey,weight,6,4,line);else Stroke(x,y,ex,ey,weight,line);
            }
        }
        void Line_(float[] xy,float cx,float top,float across,float scale,float weight,Color32 c)
        {
            for(int k=2;k<xy.Length;k+=2)Stroke(cx+xy[k-2]*across,top-xy[k-1]*scale,cx+xy[k]*across,top-xy[k+1]*scale,weight,c);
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
