using System;
using UnityEngine;

namespace UH1Y
{
    /// <summary>One plan-view piece, right side, metres x outboard and s aft of the nose.</summary>
    internal sealed class Outline
    {
        internal readonly string part; internal readonly float[] xy;
        internal Outline(string part,params float[] xy){this.part=part;this.xy=xy;}
    }

    /// <summary>Everything the pages may show. Filled on the main thread by FlightDisplays.cs, read by the drawing thread. Pairs are left, right.</summary>
    internal sealed class GlassData
    {
        internal bool dark;                              // no power: every page is black
        internal bool imperial;                          // the player's own unit setting
        internal string clock="",alert; internal int alertLevel;
        internal int cautions; internal const int LowAltitude=8,LoadLimit=16;    // bits of FlightDisplays.Lamps
        // flight
        internal float loadLimit=2.3f,speedLimit=87.5f,heading,pitch,sine,cosine=1,speed,msl,agl,climb,g,alpha,track,drift,ground,path;
        internal bool moving;
        internal float ahead,right,pushAhead,pushRight;  // ground speed along and across the heading, m/s, and its change, m/s2
        internal float wind,windFrom;                    // m/s, true bearing it comes from
        internal bool hold,holdFitted;                   // hover hold of the game
        // steering: 0 none, 1 target, 2 approach, 3 airbase
        internal int steer; internal string steerName; internal float bearing,range,bankCue,pitchCue,course,localizer,glide;
        internal bool cue,climbCue;
        // Drive index 0 is the main rotor, index 1 the geared tail rotor.
        internal float governed=1,slowNow=0,fastNow=87.5f;
        internal readonly float[] span={1,1,1,1};
        internal readonly Rotor[] rotors=new Rotor[2];
        internal readonly Engine[] engines=new Engine[2];
        internal float power,powerMax=1,flow;            // kW of both engines, kg/s
        // controls: 0 in, 1 fully out
        internal float stickPitch,stickRoll,pedal,throttle; // -1..1 as the pilot holds them (pull, right = plus), 0..1
        internal bool navLights,radar,radarFitted;
        internal float radarRange,radarCone; internal bool jammed;   // metres, half angle in degrees
        internal string counter="NONE"; internal int counterLeft,dimmer;
        internal float ignitionArmed; internal bool ignition,cold;
        // fuel
        internal float fuel,fuelKg,fuelMax,mass,massMax=8390; internal bool leak;
        internal readonly Tank[] tanks=new Tank[8]; internal int tankCount; internal float endurance;
        // stores, in the order of Fit.cs
        internal readonly Rack[] racks=new Rack[8]; internal int rackCount;
        internal readonly Station[] stations=new Station[8]; internal int stationCount;
        internal readonly float[] doors=new float[2];     // left, right cabin door: 0 shut .. 1 open, -1 lost
        internal int hook; internal float hookLoad,hookLine; // 0 not fitted, 1 up, 2 down, 3 loaded; kg, metres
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

        /// <summary>gas = gas generator speed, 1 = 100 %. power in kW, share of the rating. egt is an estimate.</summary>
        internal struct Engine{internal float gas,power,share,flow,egt;internal bool gone,failed,damaged,off;}
        /// <summary>speed is a fraction of governed rpm, blades is the shortest remaining span.</summary>
        internal struct Rotor{internal float speed,rpm,blades;internal bool gone,stopped;}
        internal struct Tank{internal string name;internal float level,capacity;internal bool gone;}
        internal struct Rack{internal string name,store;internal int left,full,port,portFull;internal bool active,portGone,starGone,gone;}   // port = rounds left of the centre line
        internal struct Station{internal string name;internal int left,full;internal bool active;internal float range;}
        internal struct Target{internal string name;internal float bearing,range,height,speed,heading,closure;internal bool hostile,fresh;}
        internal enum Kind:byte{Friend,Air,Ground,Ship,Missile,Base,Field,Waypoint,Target}
        internal struct Mark{internal float x,z,heading,weapon,radar;internal Kind kind;internal bool stale,selected;internal string name;}

        internal static readonly int Pieces=GlassCanvas.Plan.Length;
        internal int Health(int outline,bool right)=>right?outline+Pieces:outline;
    }

    internal sealed partial class GlassCanvas
    {
        // Schematic of the UH-1Y, mirrored about its centreline. Each row uses the live part's game key.
        internal static readonly Outline[] Plan=
        {
            new Outline("wing_",1.05f,3.12f,1.7f,3.25f,1.7f,3.65f,1.05f,3.7f),
            new Outline("wingtip_",1.7f,3.25f,2.21f,3.26f,2.21f,3.63f,1.7f,3.65f),
            new Outline("elevator_",0,11.35f,1.63f,11.62f,1.63f,12.06f,0,12.06f),
            new Outline("nose",0,0,.36f,.028f,.69f,.15f,.85f,.42f,0,.42f),
            new Outline("turretMount",0,-.12f,.22f,-.05f,.22f,.22f,0,.29f),
            new Outline("cockpit_F",0,.42f,.85f,.42f,1.06f,1.1f,0,1.1f),
            new Outline("canopyframe",0,1.1f,1.06f,1.1f,1.12f,1.55f,0,1.55f),
            new Outline("cockpit_R",0,1.55f,1.12f,1.55f,1.14f,2.98f,0,2.98f),
            new Outline("UH1Y",0,2.98f,1.14f,2.98f,1.14f,6.35f,.57f,7.84f,0,7.84f),
            new Outline("shoulder_",1.04f,3.45f,1.24f,3.45f,1.24f,5.56f,1.04f,5.56f),
            new Outline("weaponbay_",0,6.1f,1.09f,6.1f,.72f,7.34f,0,7.34f),
            new Outline("tail_F",0,7.84f,.57f,7.84f,.40f,10.11f,0,10.11f),
            new Outline("tail_R",0,10.11f,.40f,10.11f,.23f,12.8f,0,12.8f),
            new Outline("tailfin",0,12.8f,.23f,12.8f,.12f,13.82f,0,13.82f),
            new Outline("tailrotor",0,13.12f,.56f,13.12f,.56f,13.43f,0,13.43f),
            new Outline("intake_",.37f,4.18f,.71f,4.1f,1.03f,4.26f,1.03f,4.63f,.37f,4.63f),
            new Outline("engine_",.37f,4.63f,1.03f,4.63f,.93f,6.05f,.37f,6.05f),
            new Outline("exhaust_",.37f,6.05f,.93f,6.05f,.95f,6.60f,.56f,6.69f),
            new Outline("rotorhub",0,4.07f,.38f,4.22f,.38f,4.57f,0,4.73f)
        };
        internal const float AxisS=4.4f,Radius=7.315f;
        static readonly float[] Screen_={.04f,.57f,.57f,.58f,.85f,.69f,.95f,1.34f,.04f,1.35f};
        /// <summary>Fault level of one piece, as in the list of the systems page: 0 none, 1 amber, 2 red.</summary>
        static int Trouble(GlassData r,string part,float hp,int side)
        {
            int level=hp<0?2:hp<GlassData.Weak?1:0;
            if(part=="engine_"){ref var e=ref r.engines[side];return e.gone||e.failed?2:e.off&&!r.cold?Math.Max(level,1):level;}
            if(part=="rotorhub"){ref var o=ref r.rotors[0];return o.gone||o.blades<.7f?2:o.blades<.99f?Math.Max(level,1):level;}
            return level;
        }
        internal static bool Pair(string part)=>part[part.Length-1]=='_';
        enum Extent { Whole, Body }
        static bool OnBody(string part)=>part!="tail_F" && part!="tail_R" && part!="tailfin" && part!="tailrotor" && part!="elevator_";
        /// <summary>Own aircraft from above as a line drawing, nose up. top = pixel row of the nose tip, scale = pixels per metre.
        /// health: damaged parts are filled and outlined in amber or red, lost ones are only a red outline.</summary>
        void Airplane(GlassData r,float cx,float top,float scale,bool health,Color32 skin,Color32 rim,Extent extent=Extent.Whole,bool rotors=true,float weight=1.5f)
        {

            for(int i=0;i<Plan.Length;i++)
            {
                var p=Plan[i];
                if(extent==Extent.Body && !OnBody(p.part) || p.part=="floor" && !health)continue;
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
                            float x=p.xy[2*k],s=p.xy[2*k+1];
                            float px=cx+d*x*scale,py=top-s*scale;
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
            for(int d=-1;d<=1;d+=2)
            {
                for(int k=0,j=Screen_.Length-2;k<Screen_.Length;j=k,k+=2)
                    Stroke(cx+d*Screen_[j]*scale,top-Screen_[j+1]*scale,cx+d*Screen_[k]*scale,top-Screen_[k+1]*scale,1.2f,rim);
                if(!rotors || extent==Extent.Body || d<0)continue;
                ref var o=ref r.rotors[0];
                var tone=!health?rim:o.gone||o.blades<.7f?Fire:o.blades<.99f?Amber:Dim;
                float hub=top-AxisS*scale;
                Ellipse(cx,hub,Radius*scale,Radius*scale,o.stopped?1.2f:1.8f,tone,o.gone||o.stopped);
                if(health && !o.gone)for(int i=0;i<4;i++)
                {
                    float a=45+90*i;
                    Radial(cx,hub,a,6,Radius*scale*Clamp(r.span[i],.07f,1),3.5f,r.span[i]<.99f?Fire:rim);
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
        static float Speed(GlassData r,float ms)=>r.imperial?ms*1.943844f:ms*3.6f;
        static string SpeedUnit(GlassData r)=>r.imperial?"KT":"KM/H";
        static float Height_(GlassData r,float m)=>r.imperial?m*3.28084f:m;
        static string HeightUnit(GlassData r)=>r.imperial?"FT":"M";
        static float Range(GlassData r,float m)=>r.imperial?m/1852f:m*.001f;
        static string RangeUnit(GlassData r)=>r.imperial?"NM":"KM";
        /// <summary>Climb in the unit of the player: tens of feet per minute, or tenths of a metre per second.</summary>
        static int Climb(GlassData r)=>r.imperial?Round(r.climb*19.685f)*10:Round(r.climb*10);
        static int ClimbPlaces(GlassData r)=>r.imperial?0:1;
    }
}
