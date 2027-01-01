using System;
using UnityEngine;

namespace BSO1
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
        // flight. sound = speed of sound here, m/s
        internal float loadLimit=2.5f,machLimit=2.04f,alphaLimit=15,heading,pitch,sine,cosine=1,speed,mach,sound=340,msl,agl,climb,g,alpha,track,drift,ground,path;
        internal bool moving,stall;
        // steering: 0 none, 1 target, 2 approach, 3 airbase
        internal int steer; internal string steerName; internal float bearing,range,bankCue,pitchCue,course,localizer,glide;
        internal bool cue,climbCue;
        // wing and controls: shares 0..1, then every moving surface in degrees, down and to the left +, float.NaN = lost (see InstrumentPanel.Surfaces)
        internal float flaps,droop,speedbrake; internal bool wingLost;
        internal readonly float[] surfaces=new float[InstrumentPanel.Surfaces.Length];
        // legs left, nose, right: 0 down .. 1 up, -1 lost
        internal string gear="---"; internal readonly float[] legs=new float[3]; internal bool navLights,assist,lampTest,grounded;
        internal string counter="NONE"; internal int counterLeft,dimmer; internal float charge;
        internal float ignitionArmed; internal bool ignition,cold;
        // engines 1 to 4, left to right
        internal static readonly string[] EngineSlots={"engineO_L","engine_L","engine_R","engineO_R"};       // the parts that carry an engine, everywhere in this order
        internal readonly Engine[] engines=new Engine[EngineSlots.Length];
        internal float flow,thrust;
        // fuel. transfer = kg/s that the pumps move aft, minus = forward. cg = place of the centre of gravity and its band in % of the mean chord; curve = target of the pumps at Mach i * CurveStep
        internal float fuel,fuelKg,fuelMax,cg,cgFore,cgAft,mass,maxMass=float.MaxValue,transfer; internal bool leak,burning;
        internal const float CurveStep=.2f; internal readonly float[] curve=new float[12];
        internal readonly Tank[] tanks=new Tank[16]; internal int tankCount; internal float endurance;
        // weapons. doors of bay A, B, C: 0 shut .. 1 open, -1 bay lost
        internal readonly Station[] stations=new Station[12]; internal int stationCount,activeStation=-1; internal float nextReady;
        internal readonly Rack[] racks=new Rack[RackCodes.Length]; internal readonly float[] doors=new float[3]; internal readonly bool[] doorTest=new bool[3];
        internal static readonly string[] RackCodes={"A1","A2","B1","B2","C","A","B","FIN"};                    // hardpoint sets, contract section 5
        internal readonly Round[] rounds=new Round[256]; internal int roundCount;
        // radar. finState: 0 none, 1 fitted, 2 active, 3 jammed, 4 lost. radarReach = metres now against aircraft, surfaceReach against vehicles and ships (0 = the radar has no surface search), radarCone = degrees to each side
        internal int finState; internal bool radarFitted,radar,jammed; internal float radarReach,surfaceReach,radarCone=60,radarRange=320;
        internal readonly Contact[] contacts=new Contact[160]; internal int contactCount,listed,hostileAir,hostileSurface,ownTracks;
        // airframe
        internal readonly float[] health=new float[64];   // by outline index, left then right; -1 = gone, else 0..100
        internal int lost,damaged; internal readonly string[] faults=new string[8]; internal readonly int[] faultLevel=new int[8];
        internal int faultCount,faultMore;                // lines of the list, faults beyond them (the last line then says how many)
        internal const float Weak=85;                     // hit points below which a part counts as damaged
        // map
        internal readonly Mark[] marks=new Mark[192]; internal int markCount; internal float mapRange=80;
        internal readonly Target[] targets=new Target[8]; internal int targetCount,targetTotal; internal int missiles;
        internal int friends,hostiles;
        // camera: view = what is shown (0 none, 1 nose, 2 belly, 3 target), viewMode = what is asked for (0 automatic)
        internal int view,viewMode;
        // control page: the display whose pages the keys change, with its two pages
        internal int chosen; internal Page chosenPage,chosenSide;

        /// <summary>dead = the game has switched the engine off for good. fire = it died of damage a short time ago. Conditions in hit points.</summary>
        internal struct Engine{internal float rpm,thrust,total,flow,core,inlet,nozzle;internal bool gone,fire,dead,damaged,off;}
        internal struct Tank{internal string name;internal float level,capacity;internal bool gone;}
        internal struct Station{internal string name;internal int left,full;internal bool active;internal float range;}
        internal struct Rack{internal string store;internal int left,full;internal bool active,gone;}
        /// <summary>One store as it hangs in its bay. s = station of its middle; lane of lanes = place across the bay, 0 at the top of the drawing.</summary>
        internal struct Round{internal float s,length,width;internal int lane,lanes,rack;internal bool gone,next,active;}
        /// <summary>seen: 2 = by the own radar now, 1 = by the data link, 0 = old. number 0 = not in the list.</summary>
        internal struct Contact{internal float x,z,heading,speed,height,range;internal Kind kind;internal int seen,number;internal bool friend,selected;internal string name;}
        internal struct Target{internal string name;internal float bearing,range,height,speed;internal bool hostile;}
        internal enum Kind:byte{Friend,Air,Ground,Ship,Missile,Base,Field,Waypoint,Target}
        internal struct Mark{internal float x,z,heading,weapon,radar;internal Kind kind;internal bool stale,selected;internal string name;}

        internal static readonly int Pieces=InstrumentPanel.Plan.Length;
        internal int Health(int outline,bool right)=>right?outline+Pieces:outline;
    }

    internal sealed partial class InstrumentPanel
    {
        // Generated by Source/QA/planform.py from Source/Art/shape.py. Do not edit the rows.
        /// <summary>Plan view of all 42 parts: 8 on the centre line, 17 on both sides (name ends with _, or a leading edge).</summary>
        internal static readonly Outline[] Plan=
        {
            // planform begin
            new Outline("nose",false,0f,0f,0f,0f,0.15f,0.54f,0.24f,1.08f,0.31f,1.61f,0.37f,2.15f,0.43f,2.69f,0.49f,3.22f,0.54f,3.76f,0.6f,4.3f,0f,4.3f),
            new Outline("cockpit",false,0f,4.3f,0.6f,4.3f,0.76f,5.56f,0.93f,6.81f,1.09f,8.07f,1.23f,9.32f,1.34f,10.58f,1.46f,11.83f,1.59f,13.09f,1.7f,14.34f,1.8f,15.6f,0f,15.6f),
            new Outline("fuselage_F",false,0f,15.6f,1.8f,15.6f,1.89f,18.19f,1.9f,20.78f,1.88f,23.36f,1.82f,25.95f,0f,25.95f),
            new Outline("BSO1",false,0f,25.95f,1.82f,25.95f,1.74f,28.58f,1.65f,31.2f,1.54f,33.83f,1.46f,36.45f,1.4f,39.08f,1.37f,41.7f,0f,41.7f),
            new Outline("fuselage_R",false,0f,41.7f,1.37f,41.7f,1.36f,43.9f,1.35f,46.1f,1.32f,48.3f,1.22f,50.5f,0f,50.5f),
            new Outline("tail",false,0f,50.5f,1.22f,50.5f,1.17f,51.33f,1.12f,52.16f,1.06f,52.98f,0.99f,53.81f,0.92f,54.64f,0.83f,55.47f,0.74f,56.29f,0.63f,57.12f,0.51f,57.95f,0.41f,58.78f,0.3f,59.6f,0.18f,60.43f,0.01f,61.26f,0f,61.26f),
            new Outline("fin",false,0f,44.5f,0.05f,44.5f,0.07f,45.66f,0.11f,46.82f,0.14f,47.97f,0.15f,49.13f,0.17f,50.29f,0.17f,51.45f,0.16f,52.6f,0.15f,53.76f,0.13f,54.92f,0.1f,56.08f,0.05f,57.23f,0f,57.23f),
            new Outline("rudder",false,0f,56.67f,0.05f,56.67f,0.06f,57.15f,0.05f,57.64f,0.05f,58.13f,0.05f,58.61f,0f,58.61f),
            new Outline("wingRoot_",true,1.82f,21.44f,2.33f,23.06f,2.84f,24.67f,3.35f,26.2f,3.86f,27.51f,4.37f,28.6f,4.88f,29.47f,5.4f,30.31f,5.91f,31.16f,6.42f,32.01f,6.93f,32.86f,7.44f,33.72f,7.95f,34.57f,8.46f,35.42f,8.46f,44.3f,6.62f,44.3f,6.62f,45.59f,3.2f,46.61f,1.82f,47.09f),
            new Outline("wing1_",true,8.46f,36.04f,9.15f,37.2f,9.84f,38.33f,10.52f,39.42f,11.21f,40.49f,11.9f,41.54f,11.9f,47.97f,11.21f,47.66f,10.52f,47.35f,9.84f,47.04f,9.15f,46.73f,8.46f,46.42f),
            new Outline("wing2_",true,11.9f,41.54f,12.68f,42.68f,13.45f,43.8f,14.22f,44.92f,15f,46.05f,15f,48.57f,14.22f,48.05f,13.45f,47.53f,12.68f,47.02f,11.9f,46.5f),
            new Outline("wingtip_",true,15f,45.43f,15.19f,45.67f,15.38f,45.88f,15.58f,46.09f,15.77f,46.35f,15.96f,46.66f,16.16f,47f,16.16f,49.9f,15.96f,49.81f,15.77f,49.73f,15.58f,49.64f,15.38f,49.55f,15.19f,49.46f,15f,49.38f),
            new Outline("wing1_F",true,8.46f,35.42f,9.15f,36.58f,9.84f,37.71f,10.52f,38.8f,11.21f,39.87f,11.9f,40.92f,11.9f,41.54f,11.21f,40.49f,10.52f,39.42f,9.84f,38.33f,9.15f,37.2f,8.46f,36.04f),
            new Outline("wing2_F",true,11.9f,40.92f,12.68f,42.06f,13.45f,43.18f,14.22f,44.3f,15f,45.43f,15f,46.05f,14.22f,44.92f,13.45f,43.8f,12.68f,42.68f,11.9f,41.54f),
            new Outline("flap_",true,6.62f,44.3f,7.54f,44.3f,8.46f,44.3f,8.46f,46.42f,7.54f,46f,6.62f,45.59f),
            new Outline("aileron_",true,11.9f,46.5f,12.93f,47.19f,13.97f,47.88f,15f,48.57f,15f,49.38f,13.97f,48.91f,12.93f,48.44f,11.9f,47.97f),
            new Outline("intake_",false,4.81f,37.35f,4.65f,38.03f,4.56f,38.72f,4.53f,39.4f,6.65f,39.4f,6.62f,38.72f,6.53f,38.03f,6.37f,37.35f,5.77f,37.35f,5.59f,36.76f,5.41f,37.35f),
            new Outline("engine_",false,4.53f,39.4f,4.52f,41.32f,4.54f,43.25f,6.64f,43.25f,6.66f,41.32f,6.65f,39.4f),
            new Outline("nozzle_",false,4.54f,43.25f,4.56f,44.06f,4.58f,44.87f,4.61f,45.68f,4.65f,46.49f,4.69f,47.3f,5.25f,47.31f,5.36f,47.89f,5.47f,48.47f,5.58f,49.05f,5.6f,49.05f,5.71f,48.47f,5.82f,47.89f,5.93f,47.31f,6.49f,47.3f,6.53f,46.49f,6.57f,45.68f,6.6f,44.87f,6.62f,44.06f,6.64f,43.25f),
            new Outline("intakeO_",false,8.7f,38.55f,8.54f,39.23f,8.45f,39.92f,8.42f,40.6f,10.54f,40.6f,10.51f,39.92f,10.42f,39.23f,10.26f,38.55f,9.66f,38.55f,9.48f,37.96f,9.3f,38.55f),
            new Outline("engineO_",false,8.42f,40.6f,8.41f,42.52f,8.43f,44.45f,10.53f,44.45f,10.55f,42.52f,10.54f,40.6f),
            new Outline("nozzleO_",false,8.43f,44.45f,8.45f,45.26f,8.47f,46.07f,8.5f,46.88f,8.54f,47.69f,8.59f,48.5f,9.14f,48.51f,9.25f,49.09f,9.36f,49.67f,9.47f,50.25f,9.49f,50.25f,9.6f,49.67f,9.71f,49.09f,9.82f,48.51f,10.38f,48.5f,10.42f,47.69f,10.46f,46.88f,10.49f,46.07f,10.51f,45.26f,10.53f,44.45f),
            new Outline("tail_",false,1.02f,53.12f,1.52f,53.65f,2.01f,54.17f,2.51f,54.69f,3f,55.21f,3.5f,55.74f,4f,56.26f,4.49f,56.78f,4.99f,57.65f,4.99f,60.1f,4.72f,60.04f,4.72f,59.58f,1.02f,58.68f),
            new Outline("elevator_",false,1.02f,58.68f,2.87f,59.13f,4.72f,59.58f,4.72f,60.04f,2.87f,59.67f,1.02f,59.3f),
            new Outline("gearbay_",false,3.44f,37.32f,3.6f,37.16f,4.6f,37.16f,4.76f,37.32f,4.76f,40.68f,4.6f,40.84f,3.6f,40.84f,3.44f,40.68f),
            // planform end
        };
        /// <summary>Tail from the left side: station aft of the nose and height above the ground.</summary>
        internal static readonly Outline[] TailSide=
        {
            // tail side begin
            new Outline("fuselage_R",false,43.6f,6.66f,44.98f,6.64f,46.36f,6.62f,47.74f,6.6f,49.12f,6.59f,50.5f,6.56f,50.5f,3.82f,49.12f,3.67f,47.74f,3.49f,46.36f,3.36f,44.98f,3.26f,43.6f,3.21f),
            new Outline("tail",false,50.5f,6.56f,51.48f,6.53f,52.46f,6.5f,53.43f,6.45f,54.41f,6.4f,55.39f,6.32f,56.37f,6.22f,57.35f,6.12f,58.33f,5.99f,59.3f,5.83f,60.28f,5.63f,61.26f,5.32f,61.26f,5.29f,60.28f,5.02f,59.3f,4.86f,58.33f,4.74f,57.35f,4.62f,56.37f,4.5f,55.39f,4.36f,54.41f,4.23f,53.43f,4.12f,52.46f,4.02f,51.48f,3.92f,50.5f,3.82f),
            new Outline("fin",false,44.5f,6.25f,44.71f,6.61f,47.22f,6.98f,48.46f,7.34f,49.17f,7.7f,49.87f,8.07f,50.57f,8.43f,51.27f,8.79f,51.98f,9.15f,52.68f,9.52f,53.38f,9.88f,54.08f,10.24f,54.79f,10.61f,56.04f,10.97f,58.4f,10.97f,58.55f,10.89f,58.59f,10.81f,58.61f,10.74f,58.62f,10.66f,58.61f,10.58f,57.18f,10.58f,57.1f,9.92f,57.01f,9.26f,56.93f,8.6f,56.84f,7.94f,56.75f,7.28f,56.67f,6.62f,56.67f,6.19f),
            new Outline("rudder",false,56.67f,6.62f,56.75f,7.28f,56.84f,7.94f,56.93f,8.6f,57.01f,9.26f,57.1f,9.92f,57.18f,10.58f,58.61f,10.58f,58.55f,9.92f,58.48f,9.26f,58.41f,8.6f,58.35f,7.94f,58.28f,7.28f,58.22f,6.62f),
            new Outline("tail_",false,54.79f,5.18f,55.64f,5.23f,56.5f,5.26f,57.36f,5.26f,58.21f,5.24f,59.07f,5.21f,59.07f,5.15f,58.21f,5.12f,57.36f,5.1f,56.5f,5.1f,55.64f,5.13f,54.79f,5.18f),
            new Outline("elevator_",false,59.07f,5.21f,59.18f,5.2f,59.29f,5.2f,59.4f,5.19f,59.51f,5.19f,59.62f,5.18f,59.62f,5.18f,59.51f,5.17f,59.4f,5.17f,59.29f,5.16f,59.18f,5.16f,59.07f,5.15f),
            // tail side end
        };
        /// <summary>Fuel cells in plan, four corners each. They fill from corners 0 and 3 to corners 1 and 2. A cell without a tank is not drawn.</summary>
        internal static readonly Outline[] Cells=
        {
            // cells begin
            new Outline("fuselage_F",false,-1.25f,25.4f,-1.25f,16.3f,1.25f,16.3f,1.25f,25.4f),
            new Outline("BSO1",false,-1.15f,41.1f,-1.15f,26.5f,1.15f,26.5f,1.15f,41.1f),
            new Outline("fuselage_R",false,-0.95f,49.9f,-0.95f,42.2f,0.95f,42.2f,0.95f,49.9f),
            new Outline("tail",false,-0.62f,55.6f,-0.62f,50.9f,0.62f,50.9f,0.62f,55.6f),
            new Outline("wingRoot_",false,2.15f,26.35f,8.15f,36f,8.15f,43.95f,2.15f,43.95f),
            new Outline("wing1_",false,8.75f,37.01f,11.7f,41.72f,11.7f,46.02f,8.75f,43.95f),
            new Outline("wing2_",false,12.1f,42.32f,14.7f,46.11f,14.7f,48.02f,12.1f,46.28f),
            // cells end
        };
        /// <summary>Radar fin on the back, right half.</summary>
        internal static readonly Outline[] Fin=
        {
            // radar fin begin
            new Outline("radarfin",false,0f,30.1f,0.09f,30.13f,0.52f,31.17f,0.69f,32.22f,0.79f,33.26f,0.84f,34.31f,0.86f,35.35f,0.84f,36.39f,0.79f,37.44f,0.69f,38.48f,0.52f,39.53f,0.09f,40.57f,0f,40.6f),
            // radar fin end
        };
        // Measures in metres and degrees: bays, tail clearance, cameras. Heights in the aircraft frame.
        // measures begin
        internal const float BayA0=16f,BayA1=25.75f,BayB0=26.15f,BayB1=35.9f,BayC0=42.3f,BayC1=47.4f,Cell=4.75f;
        internal const float TailTouch=9.541f;                                      // degrees nose up on the wheels at which the inner nozzles touch the runway
        internal const float NoseCamS=4.42f,NoseCamH=0.56f,NoseCamClear=8.515f;              // nose camera: station, height, degrees above the axis that stay clear of the nose
        internal const float BellyCamS=15.55f,BellyCamH=-0.481f;                          // belly camera between nose well and bay A
        // measures end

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
                case "tail_":case "elevator_":return 3;
                case "fin":case "rudder":return 4;
            }
            return 2;
        }
        /// <summary>Own aircraft from above as a line drawing, nose up.
        /// health: damaged parts are filled and outlined in amber or red.</summary>
        void Airplane(Readings r,float cx,float top,float scale,bool health,Color32 skin,Color32 rim)
        {
            bool shown=r.finState>0;
            // Order: nacelles and main legs, wing, body, tailplane, fin.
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
            if(shown)for(int side=-1;side<=1;side+=2)Piece(Fin[0],cx,top,side*scale,-scale,r.finState==4?RedFill:skin,r.finState==4?Fire:rim);
        }
        /// <summary>Tail from the left side, nose to the left: fin and rudder hardly show from above. x = station TailFrom, y = ground.</summary>
        const float TailFrom=43.6f;
        void Tail(Readings r,float x,float y,float scale,bool health,Color32 skin,Color32 rim)
        {
            foreach(var p in TailSide)
            {
                int k=0;while(Plan[k].part!=p.part)k++;
                int bad=health?Trouble(r,p.part,0,r.health[r.Health(k,false)]):0;
                Piece(p,x-TailFrom*scale,y,scale,scale,bad==0?skin:bad>1?RedFill:AmberFill,bad==0?rim:bad>1?Fire:Amber);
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
        /// <summary>Every moving surface: rig node of the left or only one, full travel in degrees, name. Pairs stand one after the other, left first.</summary>
        internal readonly struct Surface{internal readonly string node,name;internal readonly float full;internal Surface(string node,float full,string name){this.node=node;this.full=full;this.name=name;}}
        internal static readonly Surface[] Surfaces=
        {
            new Surface("BSO1_Pivot_aileron_L",22,"AIL"),new Surface("BSO1_Pivot_aileron_R",22,"AIL"),
            new Surface("BSO1_ElevonMid_L",22,"MID"),new Surface("BSO1_ElevonMid_R",22,"MID"),
            new Surface("BSO1_Pivot_flap_L",24,"OUT"),new Surface("BSO1_Pivot_flap_R",24,"OUT"),
            new Surface("BSO1_FlapIn_L",24,"IN"),new Surface("BSO1_FlapIn_R",24,"IN"),
            new Surface("BSO1_Pivot_tail_L",11,"TAIL"),new Surface("BSO1_Pivot_tail_R",11,"TAIL"),
            new Surface("BSO1_Pivot_elevator_L",13,"ELEV"),new Surface("BSO1_Pivot_elevator_R",13,"ELEV"),
            new Surface("BSO1_LeadIn_L",14,"IN"),new Surface("BSO1_LeadIn_R",14,"IN"),
            new Surface("BSO1_Pivot_wing1_FL",14,"MID"),new Surface("BSO1_Pivot_wing1_FR",14,"MID"),
            new Surface("BSO1_Pivot_wing2_FL",14,"OUT"),new Surface("BSO1_Pivot_wing2_FR",14,"OUT"),
            new Surface("BSO1_Spoiler_L0",55,"SPLR"),new Surface("BSO1_Spoiler_R0",55,"SPLR"),
            new Surface("BSO1_Spoiler_L1",55,"SPLR"),new Surface("BSO1_Spoiler_R1",55,"SPLR"),
            new Surface("BSO1_Pivot_rudder",24,"RUDDER"),
        };
        internal const int Aileron=0,ElevonMid=2,FlapOut=4,FlapIn=6,TailPlane=8,Elevator=10,LeadIn=12,LeadMid=14,LeadOut=16,Spoiler=18,Rudder=22;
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
