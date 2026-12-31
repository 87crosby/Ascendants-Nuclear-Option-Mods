using System;
using UnityEngine;

namespace C17
{
    /// <summary>One drawn piece, right side, metres x outboard and s aft of the nose. wing = drawn over the nacelles.</summary>
    internal sealed class Outline
    {
        internal readonly string part; internal readonly bool wing; internal readonly float[] xy;
        internal Outline(string part,bool wing,params float[] xy){this.part=part;this.wing=wing;this.xy=xy;}
    }

    /// <summary>Everything the pages may show. Filled on the main thread by Displays.cs, read by the drawing thread.</summary>
    internal sealed partial class Readings
    {
        internal bool dark;                              // no power: every page is black
        internal bool imperial;                          // the player's own unit setting
        internal string clock="",alert; internal int alertLevel;
        // flight
        internal float loadLimit=2.5f,machLimit=.86f,heading,pitch,sine,cosine=1,speed,mach,msl,agl,climb,g,alpha,track,drift,ground,path;
        internal bool moving,stall;
        // steering: 0 none, 1 target, 2 approach, 3 airbase
        internal int steer; internal string steerName; internal float bearing,range,bankCue,pitchCue,course,localizer,glide;
        internal bool cue,climbCue;
        // wing and controls. trim = degrees of the stabiliser, minus = leading edge down
        internal float flaps,slats,speedbrake,trim; internal bool wingLost;
        internal string gear="---"; internal bool navLights,radar,radarFitted,assist;
        internal string counter="NONE"; internal int counterLeft,dimmer;
        internal float ignitionArmed; internal bool ignition,cold;
        // engines 1 to 4, left to right
        internal static readonly string[] EngineSlots={"engineO_L","engine_L","engine_R","engineO_R"};       // the parts that carry an engine, everywhere in this order
        internal readonly Engine[] engines=new Engine[EngineSlots.Length];
        internal float flow;
        // fuel. cg = place of the centre of gravity and its limits, metres aft of the nose, the same as cgMac in % of the mean chord
        internal float fuel,fuelKg,fuelMax,cgMac,cgFore,cgAft,mass,cgS,cgForeS,cgAftS; internal bool leak,burning;
        internal readonly Tank[] tanks=new Tank[16]; internal int tankCount; internal float endurance;
        // hold: a copy of the Hold component. load: E empty, C cargo, P missile pallets. ramp and aft door 0 shut .. 1 open
        internal bool holdFitted,holdSelected,parked; internal char load='E';
        internal readonly Item[] items=new Item[24]; internal int itemCount,itemsLeft,nextItem=-1;
        internal float cargo,cargoLimit,ramp,aftDoor; internal string rampState="SHUT",refusal;      // refusal null = a release is allowed
        // airdrop: place 0 none, 1 target, 2 waypoint. along, across = from the point where the load would land now to the drop point, metres
        // along the track and to its right; pointAlong, pointAcross = from the aircraft to the drop point
        internal int dropKind; internal string dropName; internal bool dropHostile;
        internal float dropRange,along,across,pointAlong,pointAcross,releaseIn,throwRange,fallTime,nextReady,windFrom,wind;
        internal float dropFast=130,dropSlow=60,dropLow=90,dropBank=25,reachMin,reachMax;             // limits of the hold: m/s, m above ground, degrees; range of the missiles on the pallets, m
        internal const float GroundFast=2;                                                           // m/s on the wheels while unloading
        internal const float Zone=60;                                                                // metres around the drop point that count as a hit
        // airframe
        internal readonly float[] health=new float[64];   // by outline index, left then right; -1 = gone, else 0..100
        internal int lost,damaged; internal readonly string[] faults=new string[8]; internal readonly int[] faultLevel=new int[8];
        internal int faultCount,faultMore;                // lines of the list, faults beyond them (the last line then says how many)
        internal const float Weak=85;                     // hit points below which a part counts as damaged
        // map
        internal readonly Mark[] marks=new Mark[192]; internal int markCount; internal float mapRange=80;
        internal readonly Target[] targets=new Target[8]; internal int targetCount,targetTotal; internal int missiles;
        internal int friends,hostiles; internal bool nativeFeed,targetFeed;

        /// <summary>dead = the game has switched the engine off for good. fire = it died of damage a short time ago.</summary>
        internal struct Engine{internal float rpm,thrust,total,flow,egt;internal bool gone,fire,dead,damaged,off;}
        internal struct Tank{internal string name;internal float level,capacity;internal bool gone;}
        /// <summary>kind: V vehicle, C container, P missile pallet. x and station of the middle, metres; mass in kg.</summary>
        internal struct Item{internal string name;internal char kind;internal float x,station,width,length,mass;internal bool gone;}
        internal struct Target{internal string name;internal float bearing,range,height,speed;internal bool hostile;}
        internal enum Kind:byte{Friend,Air,Ground,Ship,Missile,Base,Field,Waypoint,Target}
        internal struct Mark{internal float x,z,heading,weapon,radar;internal Kind kind;internal bool stale,selected;internal string name;}

        internal static readonly int Pieces=InstrumentPanel.Plan.Length;
        internal int Health(int outline,bool right)=>right?outline+Pieces:outline;
        /// <summary>The next load would come down in the zone if it left now.</summary>
        internal bool OnPoint=>dropKind>0 && MathF.Abs(along)<MathF.Max(Zone,ground) && MathF.Abs(across)<2*Zone;
    }

    internal sealed partial class InstrumentPanel
    {
        // Generated by Source/QA/planform.py from Source/Art/shape.py. Do not edit the rows.
        /// <summary>Plan view of all 42 parts: 8 on the centre line, 17 on both sides (name ends with _, or a slat).</summary>
        internal static readonly Outline[] Plan=
        {
            // planform begin
            new Outline("nose",false,0f,0f,0f,0f,0.6f,0.19f,0.79f,0.38f,0.9f,0.57f,1f,0.77f,1.09f,0.96f,1.18f,1.15f,0f,1.15f),
            new Outline("cockpit",false,0f,1.15f,1.18f,1.15f,1.42f,1.72f,1.62f,2.29f,1.81f,2.85f,2.05f,3.42f,2.28f,3.99f,2.49f,4.56f,2.71f,5.13f,2.91f,5.7f,3.08f,6.26f,3.22f,6.83f,3.31f,7.4f,0f,7.4f),
            new Outline("fuselage_F",false,0f,7.4f,3.31f,7.4f,3.43f,9.45f,3.43f,11.5f,3.43f,13.55f,3.43f,15.6f,0f,15.6f),
            new Outline("C17",false,0f,15.6f,3.43f,15.6f,3.43f,17.25f,3.43f,18.9f,3.43f,20.55f,3.43f,22.2f,0f,22.2f),
            new Outline("fuselage_R",false,0f,22.2f,3.43f,22.2f,3.43f,23.65f,3.43f,25.1f,3.43f,26.55f,3.43f,28f,0f,28f),
            new Outline("tail",false,0f,28f,3.43f,28f,3.46f,29.21f,3.49f,30.41f,3.49f,31.62f,3.49f,32.82f,3.49f,34.03f,3.46f,35.24f,3.42f,36.44f,3.33f,37.65f,3.15f,38.85f,2.92f,40.06f,2.65f,41.26f,2.36f,42.47f,2.03f,43.68f,1.64f,44.88f,1.22f,46.09f,0.72f,47.29f,0.05f,48.5f,0f,48.5f),
            new Outline("fin",false,0f,36.53f,0.05f,36.53f,0.37f,37.78f,0.45f,39.04f,0.46f,40.29f,0.45f,41.54f,0.44f,42.8f,0.44f,44.05f,0.43f,45.3f,0.42f,46.55f,0.43f,47.81f,0.39f,49.06f,0.3f,50.31f,0.17f,51.57f,0.05f,52.82f,0f,52.82f),
            new Outline("rudder",false,0f,48.15f,0.32f,48.15f,0.23f,49.05f,0.12f,49.95f,0.05f,50.85f,0f,50.85f),
            new Outline("wingRoot_",true,3.43f,13.98f,4.35f,14.87f,5.26f,15.42f,6.18f,15.92f,7.09f,16.42f,8.01f,16.92f,8.92f,17.42f,9.84f,17.92f,10.75f,18.42f,10.75f,25.99f,9.84f,25.8f,8.92f,25.6f,8.01f,25.41f,7.09f,25.21f,6.18f,25.02f,5.26f,24.83f,4.35f,24.63f,3.43f,24.44f),
            new Outline("wing1_",true,10.75f,19.22f,12.27f,20.02f,13.79f,20.82f,15.31f,21.61f,16.83f,22.41f,18.35f,23.21f,18.35f,26.09f,16.83f,25.43f,15.31f,25f,13.79f,24.56f,12.27f,24.12f,10.75f,23.66f),
            new Outline("wing2_",true,18.35f,23.21f,19.47f,23.8f,20.59f,24.39f,21.71f,24.97f,22.83f,25.56f,23.95f,26.15f,23.95f,27.84f,22.83f,27.52f,21.71f,27.2f,20.59f,26.88f,19.47f,26.56f,18.35f,26.09f),
            new Outline("wingtip_",true,23.95f,25.64f,24.12f,25.73f,24.29f,25.83f,24.46f,25.92f,24.64f,26.02f,24.81f,26.14f,24.98f,26.29f,25.15f,26.6f,25.15f,29.04f,24.98f,29.01f,24.81f,28.97f,24.64f,28.93f,24.46f,28.9f,24.29f,28.86f,24.12f,28.82f,23.95f,28.79f),
            new Outline("wing1_F",true,10.75f,18.42f,12.27f,19.25f,13.79f,20.08f,15.31f,20.91f,16.83f,21.75f,18.35f,22.58f,18.35f,23.21f,16.83f,22.41f,15.31f,21.61f,13.79f,20.82f,12.27f,20.02f,10.75f,19.22f),
            new Outline("wing2_F",true,18.35f,22.58f,19.47f,23.19f,20.59f,23.8f,21.71f,24.42f,22.83f,25.03f,23.95f,25.64f,23.95f,26.15f,22.83f,25.56f,21.71f,24.97f,20.59f,24.39f,19.47f,23.8f,18.35f,23.21f),
            new Outline("flap_",true,10.75f,23.66f,12.27f,24.12f,13.79f,24.56f,15.31f,25f,16.83f,25.43f,18.35f,26.09f,18.35f,27.6f,16.83f,27.28f,15.31f,26.96f,13.79f,26.63f,12.27f,26.31f,10.75f,25.99f),
            new Outline("aileron_",true,18.35f,26.09f,19.47f,26.56f,20.59f,26.88f,21.71f,27.2f,22.83f,27.52f,23.95f,27.84f,23.95f,28.79f,22.83f,28.55f,21.71f,28.31f,20.59f,28.08f,19.47f,27.84f,18.35f,27.6f),
            new Outline("intake_",false,6.45f,10.57f,6.31f,10.82f,6.26f,11.07f,6.24f,11.32f,6.23f,11.57f,8.92f,11.57f,8.9f,11.32f,8.88f,11.07f,8.83f,10.82f,8.69f,10.57f),
            new Outline("engine_",false,6.23f,11.57f,6.22f,11.92f,6.21f,12.27f,6.21f,12.62f,6.22f,12.97f,8.92f,12.97f,8.93f,12.62f,8.93f,12.27f,8.92f,11.92f,8.92f,11.57f),
            new Outline("nozzle_",false,6.22f,12.97f,6.25f,13.49f,6.31f,14.01f,6.41f,14.53f,6.54f,15.03f,6.77f,15.04f,6.77f,15.05f,6.84f,15.57f,6.96f,16.09f,7.07f,16.61f,8.07f,16.61f,8.18f,16.09f,8.3f,15.57f,8.37f,15.05f,8.37f,15.04f,8.6f,15.03f,8.73f,14.53f,8.83f,14.01f,8.89f,13.49f,8.92f,12.97f),
            new Outline("intakeO_",false,13.1f,14.58f,12.96f,14.83f,12.91f,15.08f,12.89f,15.33f,12.88f,15.58f,15.57f,15.58f,15.55f,15.33f,15.53f,15.08f,15.48f,14.83f,15.34f,14.58f),
            new Outline("engineO_",false,12.88f,15.58f,12.87f,15.93f,12.86f,16.28f,12.86f,16.63f,12.87f,16.98f,15.57f,16.98f,15.58f,16.63f,15.58f,16.28f,15.57f,15.93f,15.57f,15.58f),
            new Outline("nozzleO_",false,12.87f,16.98f,12.9f,17.5f,12.96f,18.02f,13.06f,18.54f,13.19f,19.04f,13.42f,19.05f,13.42f,19.06f,13.49f,19.58f,13.61f,20.1f,13.72f,20.62f,14.72f,20.62f,14.83f,20.1f,14.95f,19.58f,15.02f,19.06f,15.02f,19.05f,15.25f,19.04f,15.38f,18.54f,15.48f,18.02f,15.54f,17.5f,15.57f,16.98f),
            new Outline("tail_",false,0.42f,44.99f,1.05f,45.39f,1.68f,45.79f,2.32f,46.2f,2.95f,46.6f,3.58f,47f,4.21f,47.4f,4.85f,47.81f,5.48f,48.21f,6.11f,48.61f,6.74f,49.02f,7.38f,49.42f,8.01f,49.82f,8.64f,50.22f,9.27f,50.63f,9.9f,51.45f,9.9f,53.04f,9.27f,52.22f,8.64f,52f,8.01f,51.77f,7.38f,51.55f,6.74f,51.33f,6.11f,51.11f,5.48f,50.89f,4.85f,50.67f,4.21f,50.45f,3.58f,50.23f,2.95f,50.01f,2.32f,49.79f,1.68f,49.57f,1.05f,49.35f,0.42f,50.9f),
            new Outline("elevator_",false,0.95f,49.31f,2.63f,49.9f,4.31f,50.49f,5.99f,51.07f,7.67f,51.66f,9.35f,52.24f,9.35f,52.91f,7.67f,52.54f,5.99f,52.16f,4.31f,51.78f,2.63f,51.4f,0.95f,51.02f),
            new Outline("gearbay_",false,3.38f,10.9f,3.38f,12.56f,3.38f,14.23f,3.38f,15.89f,3.38f,17.55f,3.38f,19.22f,3.38f,20.88f,3.38f,22.55f,3.38f,24.21f,3.38f,25.87f,3.38f,27.54f,3.4f,29.2f,3.46f,29.2f,3.81f,27.54f,4.52f,25.87f,4.57f,24.21f,4.57f,22.55f,4.57f,20.88f,4.57f,19.22f,4.57f,17.55f,4.44f,15.89f,4.09f,14.23f,3.64f,12.56f,3.43f,10.9f),
            // planform end
        };
        /// <summary>Tail from the left side: station aft of the nose and height above the ground.</summary>
        internal static readonly Outline[] TailSide=
        {
            // tail side begin
            new Outline("tail",false,28f,7.56f,29.37f,7.66f,30.73f,7.76f,32.1f,7.87f,33.47f,7.96f,34.83f,8.02f,36.2f,8.06f,37.57f,8.09f,38.93f,8.07f,40.3f,8.01f,41.67f,7.91f,43.03f,7.78f,44.4f,7.62f,45.77f,7.45f,47.13f,7.22f,48.5f,6.85f,48.5f,6.77f,47.13f,6.32f,45.77f,5.88f,44.4f,5.42f,43.03f,5f,41.67f,4.61f,40.3f,4.19f,38.93f,3.75f,37.57f,3.32f,36.2f,2.93f,34.83f,2.54f,33.47f,2.2f,32.1f,1.9f,30.73f,1.64f,29.37f,1.42f,28f,1.19f),
            new Outline("fin",false,36.53f,8.05f,37.9f,8.84f,38.66f,9.64f,39.37f,10.43f,40.07f,11.23f,40.77f,12.02f,41.47f,12.82f,42.18f,13.61f,42.88f,14.41f,43.58f,15.2f,44.29f,16f,45.74f,16.79f,47f,16.79f,49.41f,16.5f,51.83f,16.2f,52.91f,15.91f,52.96f,15.62f,52.68f,15.33f,52.27f,15.04f,51.69f,14.74f,50.85f,14.45f,48.15f,14.45f,47.17f,13.38f,46.19f,12.32f,45.2f,11.25f,44.22f,10.18f,43.23f,9.12f,42.25f,8.05f),
            new Outline("rudder",false,42.25f,8.05f,43.23f,9.12f,44.22f,10.18f,45.2f,11.25f,46.19f,12.32f,47.17f,13.38f,48.15f,14.45f,50.85f,14.45f,49.89f,13.38f,48.93f,12.32f,47.98f,11.25f,47.02f,10.18f,46.05f,9.12f,45.09f,8.05f),
            new Outline("tail_",false,45.18f,15.68f,45.85f,15.92f,46.53f,15.99f,47.21f,16.01f,47.88f,16f,48.56f,15.97f,49.23f,15.91f,49.23f,15.43f,48.56f,15.37f,47.88f,15.34f,47.21f,15.33f,46.53f,15.35f,45.85f,15.42f,45.18f,15.66f),
            new Outline("elevator_",false,49.23f,15.91f,49.52f,15.87f,49.81f,15.84f,50.1f,15.8f,50.39f,15.76f,50.68f,15.72f,50.97f,15.68f,50.97f,15.66f,50.68f,15.62f,50.39f,15.58f,50.1f,15.54f,49.81f,15.5f,49.52f,15.47f,49.23f,15.43f),
            // tail side end
        };
        /// <summary>Fuel cells in plan, four corners each. They fill from corners 0 and 3 to corners 1 and 2. A cell without a tank is not drawn.</summary>
        internal static readonly Outline[] Cells=
        {
            // cells begin
            new Outline("C17",false,-2.5f,20.3f,-2.5f,14.8f,2.5f,14.8f,2.5f,20.3f),
            new Outline("wingRoot_",false,3.93f,16.11f,10.5f,19.51f,10.5f,22.88f,3.93f,20.53f),
            new Outline("wing1_",false,11f,19.75f,18.1f,23.26f,18.1f,25.5f,11f,23.05f),
            new Outline("wing2_",false,18.6f,23.5f,23.65f,26f,23.65f,27.42f,18.6f,25.68f),
            // cells end
        };
        // Hold floor and ramp, metres and degrees. Hinge = station of the ramp hinge. The aft door is one leaf with its hinge at the rear end.
        // bay begin
        internal const float FloorFrom=7.21f,Hinge=27.99f,HalfFloor=2.75f,FloorHeight=1.63f,RampLength=5.98f,RampShut=10.78f,RampGround=10.31f;
        internal const float DoorS=40.1f,DoorH=4.42f,DoorShutS=34.08f,DoorShutH=2.35f,DoorOpenS=33.95f,DoorOpenH=6.07f;
        // bay end

        /// <summary>Engine 0..3 whose pieces this part is one of, -1 = none.</summary>
        internal static int EngineOf(string part,int side)
        {
            switch(part)
            {
                case "engineO_":case "intakeO_":case "nozzleO_":return side==0?0:3;
                case "engine_":case "intake_":case "nozzle_":return side==0?1:2;
            }
            return -1;
        }
        /// <summary>Fault level of one piece, as in the list of the status page: 0 none, 1 amber, 2 red.</summary>
        static int Trouble(Readings r,string part,int side,float hp)
        {
            int level=hp<0?2:hp<Readings.Weak?1:0,engine=EngineOf(part,side);
            if(engine<0 || part[0]=='i')return level;
            ref var e=ref r.engines[engine];
            return e.gone||e.fire||e.dead?2:e.off&&!r.cold?Math.Max(level,1):level;
        }
        static bool Single(string part)=>part[part.Length-1]!='_' && part!="wing1_F" && part!="wing2_F";
        static int Layer(string part)
        {
            switch(part)
            {
                case "engine_":case "nozzle_":case "intake_":case "engineO_":case "nozzleO_":case "intakeO_":case "gearbay_":return 0;
                case "tail_":case "elevator_":return 4;
                case "fin":case "rudder":return 3;
            }
            return 2;
        }
        /// <summary>Own aircraft from above as a line drawing, nose up.
        /// health: damaged parts are filled and outlined in amber or red.</summary>
        void Airplane(Readings r,float cx,float top,float scale,bool health,Color32 skin,Color32 rim)
        {
            // Order: nacelles and gear pods, wing, body, fin, tailplane on top of the fin.
            for(int pass=0;pass<5;pass++)
                for(int i=0;i<Plan.Length;i++)
                {
                    var p=Plan[i];
                    if((p.wing?1:Layer(p.part))!=pass)continue;
                    bool single=Single(p.part);
                    for(int side=0;side<2;side++)
                    {
                        float hp=r.health[r.Health(i,side==1 && !single)];
                        int bad=health?Trouble(r,p.part,side,hp):0;
                        var fill=bad==0?skin:bad>1?RedFill:AmberFill;
                        Piece(p,cx,top,side==0?-scale:scale,-scale,fill,bad==0?rim:bad>1?Fire:Amber);
                    }
                }
        }
        /// <summary>Tail from the left side, nose to the left: fin and rudder hardly show from above. x = station Hinge, y = ground.</summary>
        void Tail(Readings r,float x,float y,float scale,bool health,Color32 skin,Color32 rim)
        {
            foreach(var p in TailSide)
            {
                int k=0;while(Plan[k].part!=p.part)k++;
                int bad=health?Trouble(r,p.part,0,r.health[r.Health(k,false)]):0;
                Piece(p,x-Hinge*scale,y,scale,scale,bad==0?skin:bad>1?RedFill:AmberFill,bad==0?rim:bad>1?Fire:Amber);
            }
        }
        /// <summary>Fills and outlines one piece. Edges along the centre line (both ends at 0) stay open.</summary>
        void Piece(Outline p,float cx,float cy,float kx,float ky,Color32 fill,Color32 line)
        {
            var a=p.xy;int n=a.Length/2;
            for(int k=0;k<n;k++)Point(cx+a[2*k]*kx,cy+a[2*k+1]*ky);
            Fill(fill);
            for(int k=0,j=n-1;k<n;j=k++)
                if(a[2*k]!=0 || a[2*j]!=0)Stroke(cx+a[2*j]*kx,cy+a[2*j+1]*ky,cx+a[2*k]*kx,cy+a[2*k+1]*ky,1.5f,line);
        }
        /// <summary>Four-cornered cell filled up to level: from the edge 0-3 to the edge 1-2.</summary>
        void Quad(ReadOnlySpan<float> q,float level,Color32 fill,Color32 rim)
        {
            level=Clamp(level,0,1);
            Point(q[0],q[1]);Point(q[2],q[3]);Point(q[4],q[5]);Point(q[6],q[7]);Fill(Ink);
            if(level>.004f)
            {
                Point(q[0],q[1]);Point(q[0]+(q[2]-q[0])*level,q[1]+(q[3]-q[1])*level);
                Point(q[6]+(q[4]-q[6])*level,q[7]+(q[5]-q[7])*level);Point(q[6],q[7]);Fill(fill);
            }
            for(int k=0,j=3;k<4;j=k++)Stroke(q[2*j],q[2*j+1],q[2*k],q[2*k+1],2,rim);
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
