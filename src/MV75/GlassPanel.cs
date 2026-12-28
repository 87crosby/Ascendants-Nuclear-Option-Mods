using System;
using UnityEngine;

namespace MV75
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
        internal float loadLimit=3.5f,speedLimit=163,heading,pitch,sine,cosine=1,speed,msl,agl,climb,g,alpha,track,drift,ground,path;
        internal bool moving,stall;
        internal float ahead,right,pushAhead,pushRight;  // ground speed along and across the heading, m/s, and its change, m/s2
        internal float wind,windFrom;                    // m/s, true bearing it comes from
        internal bool hold,holdFitted;                   // hover hold of the game
        // steering: 0 none, 1 target, 2 approach, 3 airbase
        internal int steer; internal string steerName; internal float bearing,range,bankCue,pitchCue,course,localizer,glide;
        internal bool cue,climbCue;
        // rotors and conversion. Pylon angle: 0 = rotors up, 90 = rotors forward, -5 = aft stop
        internal float pylon,pylonWanted,governed=1;     // governed = rotor speed the governor holds now, share of 100 %
        internal const int Corridor=21;                  // pylon angles -5, 0, 5 .. 85, then just before the forward stop and on it: there the fast limit jumps to the top speed
        internal static float CorridorAngle(int i)=>i<Corridor-2?i*5-5:i<Corridor-1?89.4f:90;
        internal readonly float[] slowest=new float[Corridor],fastest=new float[Corridor];      // m/s at these angles
        internal float slowNow,fastNow=163;              // the two limits at the pylon angle of now
        internal readonly Rotor[] rotors=new Rotor[2];
        internal readonly Engine[] engines=new Engine[2];
        internal float power,powerMax=1,flow;            // kW of both engines, kg/s
        // controls: 0 in, 1 fully out
        internal float flaps; internal bool wingLost;
        internal readonly float[] surface=new float[6];   // degrees: inner flaperon, outer flaperon, ruddervator, left then right. Trailing edge down = plus for the flaperons, up = plus for the ruddervators; not a number = lost
        internal float stickPitch,stickRoll,pedal,throttle; // -1..1 as the pilot holds them (pull, right = plus), 0..1
        internal string gear="---"; internal bool navLights,radar,radarFitted;
        internal bool autoTilt;                          // the pylons follow the speed by themselves. This is the switch that the game calls flight assist
        internal float radarRange,radarCone; internal bool jammed;   // metres, half angle in degrees
        internal string counter="NONE"; internal int counterLeft,dimmer;
        internal float ignitionArmed; internal bool ignition,cold;
        // fuel
        internal float fuel,fuelKg,fuelMax,cg,cgFore,cgAft,mass,massMax=17200; internal bool leak;       // cg, limits: % of the wing chord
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
        /// <summary>speed and torque: 1 = 100 %. blade = pitch angle, lean = disc forward, degrees. blades = length of the blades left, 0..1.</summary>
        internal struct Rotor{internal float speed,torque,power,blade,lean,blades;internal bool gone,stopped;}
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
        // Written by Source/QA/planform.py --write from the master shape. Pieces with a trailing _ come in pairs. Drawn in this order.
        internal static readonly Outline[] Plan=
        {
            // planform begin
            new Outline("wing1_",1.42f,6f,3.7f,6f,3.7f,7.24f,1.42f,7.24f),
            new Outline("wing2_",3.7f,6f,5.96f,6f,6f,5.97f,6.1f,5.43f,6.14f,5.4f,6.45f,5.4f,6.45f,7.24f,3.7f,7.24f),
            new Outline("flap_",1.42f,7.24f,3.2f,7.24f,3.2f,7.85f,1.42f,7.85f),
            new Outline("aileron_",3.2f,7.24f,6.38f,7.24f,6.38f,7.85f,3.2f,7.85f),
            new Outline("sponson_",1.28f,3.37f,1.72f,3.49f,2.03f,3.69f,2.17f,3.89f,2.22f,4.21f,2.16f,4.58f,1.96f,4.9f,1.68f,5.14f,1.24f,5.34f,1.21f,5.34f,1.22f,3.37f),
            new Outline("nose",0f,0f,0.07f,0f,0.23f,0.12f,0.75f,0.69f,0.99f,1.07f,1.12f,1.4f,0f,1.4f),
            new Outline("cockpit",0f,1.4f,1.12f,1.4f,1.2f,1.98f,1.22f,3.42f,0f,3.42f),
            new Outline("cabin_F",0f,3.42f,1.22f,3.42f,1.2f,5.56f,0f,5.56f),
            new Outline("MV75",0f,5.56f,1.2f,5.56f,1.16f,8.17f,1.09f,9.72f,0f,9.72f),
            new Outline("fuselage_R",0f,9.72f,1.09f,9.72f,0.98f,10.8f,0f,10.8f),
            new Outline("tail",0f,10.8f,0.98f,10.8f,0.17f,15f,0f,15f),
            new Outline("cabin_",1.2f,5.56f,1.16f,8.12f,1.09f,9.72f,0.94f,9.72f,1.02f,8.76f,1.09f,5.56f),
            new Outline("roof_F",0f,3.42f,1.1f,3.42f,1.08f,6.02f,0f,6.02f),
            new Outline("wingbox",0f,6f,1.42f,6f,1.42f,7.85f,0f,7.85f),
            new Outline("stub_",1.02f,4.26f,1.6f,4.37f,1.6f,5.1f,1.33f,5.19f,1.02f,5.24f),
            new Outline("engine_",8f,5.72f,8.51f,5.95f,8.56f,6.01f,8.6f,6.25f,8.65f,6.89f,8.65f,7.53f,8.48f,9.17f,8.48f,9.19f,8.47f,10.05f,7.59f,10.05f,7.54f,9.19f,7.46f,9.17f,7.28f,8.99f,6.93f,8.47f,6.73f,8.06f,6.6f,7.59f,6.53f,7.01f,6.53f,6.25f,6.59f,5.9f,6.73f,5.72f),
            new Outline("pylon_",7.66f,5.29f,7.71f,5.64f,7.88f,6.35f,7.92f,6.86f,6.58f,6.86f,6.57f,5.98f,6.6f,5.29f),
            new Outline("hub_",7.13f,4.12f,7.27f,4.15f,7.37f,4.21f,7.49f,4.33f,7.58f,4.47f,7.65f,4.8f,7.66f,5.26f,6.6f,5.26f,6.61f,4.8f,6.68f,4.47f,6.77f,4.33f,6.89f,4.21f,6.99f,4.15f,7.13f,4.12f),
            new Outline("fin_",0.37f,12.93f,2.38f,14.13f,2.38f,15.64f,2.31f,15.61f,2.31f,15.05f,0.57f,14.24f,0.57f,14.94f,0.37f,14.86f),
            new Outline("rudder_",0.57f,14.24f,2.31f,15.05f,2.31f,15.61f,0.57f,14.94f),
            new Outline("floor",0f,7.97f,0.42f,7.97f,0.42f,9.66f,0f,9.66f),
            // planform end
        };
        // Conversion axis and rotor of shape.py: the pylons and rotors of the drawing move with the real ones.
        internal const float AxisS=6.80f,HubX=7.13f,HubArm=1.97f,Radius=5.335f;
        static readonly float[] Screen_={.03f,1.65f,.55f,1.70f,.95f,1.80f,.945f,2.42f,.5f,2.4f,.03f,2.4f};      // windscreen pane
        /// <summary>Fault level of one piece, as in the list of the systems page: 0 none, 1 amber, 2 red.</summary>
        static int Trouble(Readings r,string part,float hp,int side)
        {
            int level=hp<0?2:hp<Readings.Weak?1:0;
            if(part=="engine_"){ref var e=ref r.engines[side];return e.gone||e.failed?2:e.off&&!r.cold?Math.Max(level,1):level;}
            if(part=="hub_"){ref var o=ref r.rotors[side];return o.gone||o.blades<.7f?2:o.blades<.99f?Math.Max(level,1):level;}
            return level;
        }
        internal static bool Pair(string part)=>part[part.Length-1]=='_';
        enum Extent { Whole, Body }
        static bool OnBody(string part)=>part=="nose"||part=="cockpit"||part=="cabin_F"||part=="roof_F"||part=="sponson_"||part=="stub_"||part=="MV75"||part=="cabin_"||part=="wingbox"||part=="floor"||part=="fuselage_R";
        /// <summary>Own aircraft from above as a line drawing, nose up. top = pixel row of the nose tip, scale = pixels per metre.
        /// health: damaged parts are filled and outlined in amber or red, lost ones are only a red outline.</summary>
        void Airplane(Readings r,float cx,float top,float scale,bool health,Color32 skin,Color32 rim,Extent extent=Extent.Whole,bool rotors=true,float weight=1.5f)
        {
            float a=Clamp(r.pylon,-5,90)*Rad,fore=MathF.Sin(a),flat=MathF.Cos(a);
            for(int i=0;i<Plan.Length;i++)
            {
                var p=Plan[i];
                if(extent==Extent.Body && !OnBody(p.part) || p.part=="floor" && !health)continue;
                bool single=!Pair(p.part),hub=p.part=="hub_",turning=hub||p.part=="pylon_";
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
                            // Seen from above a raised pylon is short: its length goes with the sine of its angle, its depth with the cosine.
                            if(turning)s=hub?AxisS-HubArm*fore+(s-4.83f)*(MathF.Abs(fore)+.8f*flat):AxisS+(s-AxisS)*fore+(s-6.07f)*.76f*flat;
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
                if(!rotors || extent==Extent.Body)continue;
                ref var o=ref r.rotors[d<0?0:1];
                var tone=!health?rim:o.gone||o.blades<.7f?Fire:o.blades<.99f?Amber:Dim;
                Ellipse(cx+d*HubX*scale,top-(AxisS-HubArm*fore)*scale,Radius*scale,Radius*scale*MathF.Max(.02f,MathF.Abs(flat)),o.stopped?1.2f:1.8f,tone,o.gone||o.stopped);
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
