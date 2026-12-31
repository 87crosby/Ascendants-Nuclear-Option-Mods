using System;
using UnityEngine;

namespace AN225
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
        internal float loadLimit=2.3f,machLimit=.8f,heading,pitch,sine,cosine=1,speed,mach,msl,agl,climb,g,alpha,track,drift,ground,path;
        internal bool moving,stall;
        // steering: 0 none, 1 target, 2 approach, 3 airbase
        internal int steer; internal string steerName; internal float bearing,range,bankCue,pitchCue,course,localizer,glide;
        internal bool cue,climbCue;
        // wing and controls. trim = degrees of the stabiliser, minus = leading edge down
        internal float flaps,slats,speedbrake,trim; internal bool wingLost;
        internal string gear="---"; internal bool navLights,radar,radarFitted,assist;
        internal string counter="NONE"; internal int counterLeft,dimmer;
        internal float ignitionArmed; internal bool ignition,cold;
        // engines 1 to 6, left to right
        internal static readonly string[] EngineSlots={"engine3_L","engine2_L","engine_L","engine_R","engine2_R","engine3_R"};       // the parts that carry an engine, everywhere in this order
        internal readonly Engine[] engines=new Engine[EngineSlots.Length];
        internal float flow;
        // fuel. cg = place of the centre of gravity and its limits, metres aft of the nose, the same as cgMac in % of the mean chord
        internal float fuel,fuelKg,fuelMax,cgMac,cgFore,cgAft,mass,cgS,cgForeS,cgAftS; internal bool leak,burning;
        internal readonly Tank[] tanks=new Tank[16]; internal int tankCount; internal float endurance;
        // hold: a copy of the Hold component. load: E empty, C cargo, P missile pallets. ramp and aft door 0 shut .. 1 open
        internal bool holdFitted,holdSelected,parked; internal char load='E';
        internal readonly Item[] items=new Item[48]; internal int itemCount,itemsLeft,nextItem=-1;
        internal float cargo,cargoLimit,ramp,aftDoor; internal string rampState="SHUT",refusal;      // refusal null = a release is allowed
        // lifting nose and front ramp, 0 shut .. 1 open. noseState as NoseDoor.State; noseRefusal null = the crew switch works now
        internal float nose,noseRamp; internal string noseState="LOCKED",noseRefusal;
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
        /// <summary>Plan view of all 50 parts: 6 on the centre line, 22 on both sides (name ends with _, or a slat).</summary>
        internal static readonly Outline[] Plan=
        {
            // planform begin
            new Outline("nose",false,0f,0f,0.02f,0f,0.95f,0.55f,1.47f,1.11f,1.88f,1.66f,2.19f,2.21f,2.43f,2.77f,2.64f,3.32f,2.83f,3.87f,3f,4.43f,3.16f,4.98f,3.32f,5.53f,3.45f,6.09f,3.56f,6.64f,3.65f,7.19f,3.72f,7.75f,3.78f,8.3f,0f,8.3f),
            new Outline("cockpit",false,0f,5.05f,0.45f,5.05f,1.07f,5.51f,1.42f,5.96f,1.67f,6.42f,1.85f,6.88f,1.99f,7.34f,2.08f,7.79f,2.14f,8.25f,3.78f,8.3f,3.83f,9.25f,3.87f,10.2f,3.89f,11.15f,3.91f,12.1f,3.92f,13.05f,3.92f,14f,0f,14f),
            new Outline("fuselage_F",false,0f,14f,3.92f,14f,3.92f,17.13f,3.92f,20.27f,3.92f,23.4f,0f,23.4f),
            new Outline("AN225",false,0f,23.4f,3.92f,23.4f,3.92f,32.7f,3.92f,42f,0f,42f),
            new Outline("fuselage_R",false,0f,42f,3.92f,42f,3.92f,45.93f,3.92f,49.87f,3.89f,53.8f,0f,53.8f),
            new Outline("tail",false,0f,53.8f,3.89f,53.8f,3.87f,55.21f,3.84f,56.61f,3.8f,58.02f,3.73f,59.42f,3.65f,60.83f,3.54f,62.24f,3.4f,63.64f,3.26f,65.05f,3.09f,66.45f,2.91f,67.86f,2.71f,69.26f,2.5f,70.67f,2.3f,72.08f,2.07f,73.48f,1.82f,74.89f,1.48f,76.29f,0.35f,77.7f,0f,77.7f),
            new Outline("wingRoot_",true,3.92f,23.43f,6f,24.75f,8.17f,26.14f,11.69f,28.41f,11.75f,29.6f,12.8f,30.25f,13.9f,30.93f,13.9f,42.37f,12.8f,42.04f,11.75f,41.73f,11.69f,41.71f,8.17f,41.64f,6f,41.64f,3.92f,41.64f),
            new Outline("wing1_",true,13.9f,30.93f,17.06f,32.88f,20.21f,34.79f,23.37f,36.69f,26.53f,38.55f,29.69f,40.36f,32.84f,42.13f,36f,43.89f,36f,47.26f,32.84f,46.02f,29.69f,44.9f,26.53f,43.79f,23.37f,42.66f,20.21f,41.53f,17.06f,40.4f,13.9f,39.27f),
            new Outline("wing2_",true,36f,43.89f,37.7f,44.83f,39.4f,45.76f,41.1f,46.7f,42.8f,47.64f,42.8f,49.97f,41.1f,49.33f,39.4f,48.68f,37.7f,48.03f,36f,47.26f),
            new Outline("wingtip_",true,42.8f,47f,43.03f,47.14f,43.27f,47.34f,43.5f,47.61f,43.73f,47.97f,43.97f,48.47f,44.2f,49.69f,44.2f,51.34f,43.97f,51.31f,43.73f,51.27f,43.5f,51.22f,43.27f,51.16f,43.03f,51.09f,42.8f,51.02f),
            new Outline("wing1_F",true,11.74f,28.45f,14.77f,30.37f,17.8f,32.28f,20.84f,34.17f,23.87f,36.03f,26.9f,37.87f,29.94f,39.65f,32.97f,41.4f,36f,43.14f,36f,43.89f,32.97f,42.2f,29.94f,40.5f,26.9f,38.77f,23.87f,36.99f,20.84f,35.17f,17.8f,33.33f,14.77f,31.47f,11.74f,29.59f),
            new Outline("wing2_F",true,36f,43.14f,37.65f,44.07f,39.3f,45.01f,40.95f,45.95f,42.6f,46.88f,42.6f,47.53f,40.95f,46.62f,39.3f,45.71f,37.65f,44.8f,36f,43.89f),
            new Outline("flap_",true,13.9f,39.27f,18.32f,40.85f,22.74f,42.44f,27.16f,44.01f,31.58f,45.58f,36f,47.26f,36f,48.99f,31.58f,47.66f,27.16f,46.34f,22.74f,45.02f,18.32f,43.7f,13.9f,42.37f),
            new Outline("aileron_",true,36f,47.26f,37.7f,48.03f,39.4f,48.68f,41.1f,49.33f,42.8f,49.97f,42.8f,51.02f,41.1f,50.51f,39.4f,50f,37.7f,49.49f,36f,48.99f),
            new Outline("intake_",false,8.46f,23f,8.35f,23.34f,8.34f,23.68f,8.34f,24.01f,8.35f,24.35f,11.1f,24.35f,11.09f,24.01f,11.08f,23.68f,11.05f,23.34f,10.93f,23f),
            new Outline("engine_",false,8.35f,24.35f,8.35f,24.98f,8.37f,25.61f,8.4f,26.24f,8.45f,26.87f,11.08f,26.87f,11.11f,26.24f,11.11f,25.61f,11.11f,24.98f,11.1f,24.35f),
            new Outline("nozzle_",false,8.45f,26.87f,8.49f,27.2f,8.53f,27.54f,8.58f,27.87f,8.6f,28f,8.99f,28.01f,9.03f,28.2f,9.11f,28.53f,9.18f,28.87f,9.25f,29.2f,10.37f,29.2f,10.42f,28.87f,10.48f,28.53f,10.55f,28.2f,10.58f,28.01f,10.96f,28f,10.98f,27.87f,11.02f,27.54f,11.06f,27.2f,11.08f,26.87f),
            new Outline("intake2_",false,16.72f,27.55f,16.61f,27.89f,16.6f,28.23f,16.6f,28.56f,16.61f,28.9f,19.36f,28.9f,19.35f,28.56f,19.34f,28.23f,19.31f,27.89f,19.19f,27.55f),
            new Outline("engine2_",false,16.61f,28.9f,16.61f,29.53f,16.63f,30.16f,16.66f,30.79f,16.71f,31.42f,19.34f,31.42f,19.37f,30.79f,19.37f,30.16f,19.37f,29.53f,19.36f,28.9f),
            new Outline("nozzle2_",false,16.71f,31.42f,16.75f,31.75f,16.79f,32.09f,16.84f,32.42f,16.86f,32.55f,17.25f,32.56f,17.29f,32.75f,17.37f,33.08f,17.44f,33.42f,17.51f,33.75f,18.63f,33.75f,18.68f,33.42f,18.74f,33.08f,18.81f,32.75f,18.84f,32.56f,19.22f,32.55f,19.24f,32.42f,19.28f,32.09f,19.32f,31.75f,19.34f,31.42f),
            new Outline("intake3_",false,24.16f,31.5f,24.05f,31.84f,24.04f,32.17f,24.04f,32.51f,24.05f,32.85f,26.8f,32.85f,26.79f,32.51f,26.78f,32.17f,26.75f,31.84f,26.63f,31.5f),
            new Outline("engine3_",false,24.05f,32.85f,24.05f,33.48f,24.07f,34.11f,24.1f,34.74f,24.15f,35.37f,26.78f,35.37f,26.81f,34.74f,26.81f,34.11f,26.81f,33.48f,26.8f,32.85f),
            new Outline("nozzle3_",false,24.15f,35.37f,24.19f,35.7f,24.23f,36.04f,24.28f,36.37f,24.3f,36.5f,24.69f,36.51f,24.73f,36.7f,24.81f,37.03f,24.88f,37.37f,24.95f,37.7f,26.07f,37.7f,26.12f,37.37f,26.18f,37.03f,26.25f,36.7f,26.28f,36.51f,26.66f,36.5f,26.68f,36.37f,26.72f,36.04f,26.76f,35.7f,26.78f,35.37f),
            new Outline("tail_",false,1.75f,64.4f,2.68f,65.14f,3.62f,65.88f,4.55f,66.61f,5.48f,67.35f,6.42f,68.09f,7.35f,68.83f,8.28f,69.56f,9.22f,70.3f,10.15f,71.04f,11.08f,71.78f,12.02f,72.51f,12.95f,73.25f,13.88f,73.99f,14.82f,74.73f,15.75f,75.46f,15.75f,82.01f,14.82f,79.39f,13.88f,78.86f,12.95f,78.33f,12.02f,77.8f,11.08f,77.27f,10.15f,76.74f,9.22f,76.21f,8.28f,75.68f,7.35f,75.15f,6.42f,74.62f,5.48f,74.09f,4.55f,73.56f,3.62f,73.03f,2.68f,75.96f,1.75f,75.53f),
            new Outline("elevator_",false,2.9f,72.62f,5.37f,74.02f,7.84f,75.43f,10.31f,76.83f,12.78f,78.23f,15.25f,79.63f,15.25f,81.78f,12.78f,80.64f,10.31f,79.49f,7.84f,78.35f,5.37f,77.21f,2.9f,76.06f),
            new Outline("gearbay_",false,3.86f,29.5f,3.86f,31.45f,3.86f,33.41f,3.86f,35.36f,3.86f,37.32f,3.86f,39.27f,3.86f,41.23f,3.86f,43.18f,3.86f,45.14f,3.86f,47.09f,3.86f,49.05f,3.86f,51f,3.92f,51f,4.05f,49.05f,4.39f,47.09f,4.42f,45.14f,4.42f,43.18f,4.42f,41.23f,4.42f,39.27f,4.42f,37.32f,4.42f,35.36f,4.39f,33.41f,4.06f,31.45f,3.92f,29.5f),
            new Outline("fin_",false,15.71f,72.54f,15.47f,73.19f,15.38f,73.83f,15.32f,74.48f,15.26f,75.12f,15.21f,75.77f,15.16f,76.41f,15.1f,77.06f,15.05f,77.7f,14.99f,78.35f,14.94f,78.99f,14.89f,79.64f,14.84f,80.28f,15.41f,80.28f,15.68f,79.64f,16.32f,78.99f,16.33f,78.35f,16.32f,77.7f,16.29f,77.06f,16.27f,76.41f,16.24f,75.77f,16.22f,75.12f,16.18f,74.48f,16.13f,73.83f,16.04f,73.19f,15.8f,72.54f),
            new Outline("rudder_",false,15.42f,78.57f,15.21f,79.29f,15.03f,80.01f,14.84f,80.74f,14.85f,81.46f,14.9f,82.18f,14.94f,82.9f,14.95f,82.9f,15.43f,82.18f,15.85f,81.46f,16.15f,80.74f,16.24f,80.01f,16.3f,79.29f,16.12f,78.57f),
            // planform end
        };
        /// <summary>Left fin from the left: station aft of the nose and height above the ground.</summary>
        internal static readonly Outline[] TailSide=
        {
            // tail side begin
            new Outline("fin_",false,78.35f,6.55f,75.97f,7.6f,74.63f,8.65f,73.3f,9.7f,72.9f,10.75f,73.92f,11.8f,74.93f,12.85f,75.94f,13.9f,76.95f,14.95f,77.97f,16f,78.98f,17.05f,81.34f,18.1f,80.95f,18.1f,80.64f,17.05f,80.32f,16f,80.01f,14.95f,79.69f,13.9f,79.38f,12.85f,79.06f,11.8f,78.75f,10.75f,78.65f,9.7f,78.87f,8.65f,79.08f,7.6f,79.3f,6.55f),
            new Outline("rudder_",false,79.3f,6.55f,79.13f,7.39f,78.95f,8.24f,78.78f,9.09f,78.61f,9.93f,81.51f,9.93f,81.37f,9.09f,81.24f,8.24f,81.1f,7.39f,78.7f,6.55f),
            new Outline("rudder_",false,78.91f,11.3f,79.17f,12.15f,79.42f,13f,79.68f,13.85f,79.93f,14.7f,80.19f,15.55f,80.44f,16.4f,80.7f,17.25f,80.95f,18.1f,82.92f,18.1f,82.78f,17.25f,82.65f,16.4f,82.51f,15.55f,82.38f,14.7f,82.24f,13.85f,82.11f,13f,81.97f,12.15f,81.84f,11.3f),
            new Outline("fin_",false,77.2f,10.47f,78.05f,10.68f,78.9f,10.79f,79.75f,10.82f,80.6f,10.83f,81.45f,10.82f,82.3f,10.79f,83.15f,10.68f,84f,10.47f,84f,10.47f,83.15f,10.26f,82.3f,10.16f,81.45f,10.12f,80.6f,10.11f,79.75f,10.12f,78.9f,10.16f,78.05f,10.26f,77.2f,10.47f),
            // tail side end
        };
        /// <summary>Body from the side, station and height above the ground: lifting nose (closed ring), top line, keel to the clamshell doors, keel
        /// under these doors, tail cone.</summary>
        // body side begin
        internal static readonly float[] Visor={0f,4.76f,0.05f,5.02f,0.22f,5.31f,0.6f,5.67f,1f,5.96f,1.56f,6.33f,2.12f,6.65f,2.68f,6.95f,3.25f,7.22f,3.81f,7.48f,4.37f,7.69f,4.93f,7.92f,8.2f,7.92f,8.23f,7.23f,8.26f,6.53f,8.28f,5.84f,8.3f,5.15f,8.32f,4.45f,8.35f,3.76f,8.52f,3.07f,9.13f,2.37f,10.01f,1.68f,10.02f,1.68f,8.89f,1.79f,7.76f,1.93f,6.63f,2.12f,5.51f,2.34f,4.38f,2.56f,3.25f,2.71f,2.13f,2.85f,1f,3.3f,0.6f,3.65f,0.3f,4.05f,0.1f,4.37f};
        internal static readonly float[] Crown={4.93f,7.92f,5.54f,8.3f,6.16f,8.69f,6.77f,9.04f,7.39f,9.31f,8f,9.45f,10f,9.6f,16.25f,9.81f,22.5f,9.93f,28.75f,9.99f,35f,10f,41.25f,9.97f,47.5f,9.92f,53.75f,9.83f,60f,9.67f,62f,9.62f,63.36f,9.58f,64.73f,9.55f,66.09f,9.51f,67.45f,9.47f,68.82f,9.44f,70.18f,9.39f,71.55f,9.33f,72.91f,9.25f,74.27f,9.14f,75.64f,8.95f,77f,8.65f,77.4f,8.47f,77.7f,8.25f};
        internal static readonly float[] Belly={10.02f,1.68f,11.34f,1.58f,12.67f,1.53f,14f,1.5f,18f,1.45f,25.5f,1.42f,33f,1.42f,40.5f,1.42f,48f,1.42f,50f,1.5f,51.77f,1.66f,53.54f,1.84f,55.31f,2.09f,57.09f,2.38f,58.86f,2.68f,60.63f,3.03f,62.4f,3.44f};
        internal static readonly float[] Clam={62.4f,3.44f,63.94f,3.83f,65.49f,4.25f,67.03f,4.69f,68.57f,5.15f,70.11f,5.66f,71.66f,6.2f,73.2f,6.73f};
        internal static readonly float[] Cone={73.2f,6.73f,73.96f,6.97f,74.72f,7.21f,75.48f,7.4f,76.24f,7.54f,77f,7.71f,77.4f,7.84f,77.7f,7.98f};
        // body side end
        /// <summary>Fuel cells in plan, four corners each. They fill from corners 0 and 3 to corners 1 and 2. A cell without a tank is not drawn.</summary>
        internal static readonly Outline[] Cells=
        {
            // cells begin
            new Outline("fuselage_F",false,-2.3f,22.2f,-2.3f,16f,2.3f,16f,2.3f,22.2f),
            new Outline("AN225",false,-2.6f,33.9f,-2.6f,26.1f,2.6f,26.1f,2.6f,33.9f),
            new Outline("fuselage_R",false,-2.3f,52.6f,-2.3f,44.6f,2.3f,44.6f,2.3f,52.6f),
            new Outline("wingRoot_",false,4.42f,26.61f,13.6f,31.65f,13.6f,37.22f,4.42f,34.48f),
            new Outline("wing1_",false,14.2f,32f,35.7f,43.92f,35.7f,46.52f,14.2f,37.48f),
            new Outline("wing2_",false,36.3f,44.23f,42.5f,47.48f,42.5f,49.29f,36.3f,46.77f),
            // cells end
        };
        // Metres and degrees, heights above the ground. Hinge = station of the ramp hinge. Press = pressure door, hangs from the roof behind the
        // ramp and lifts aft. Clam = hinge line of the two clamshell doors. Nose = hinge of the lifting nose. Front = front ramp.
        // bay begin
        internal const float FloorFrom=10.2f,Hinge=53.8f,HalfFloor=3.2f,FloorHeight=2.45f,RampLength=8.5f,RampShut=9.23f,RampGround=13.75f,HalfRamp=3.1f;
        internal const float PressS=62.5f,PressH=6.96f,PressLength=3.13f,ClamS0=62.5f,ClamH0=5.7f,ClamS1=73.1f,ClamH1=7.7f,ClamTurn=100f;
        internal const float NoseS=8.05f,NoseH=8.02f,NoseUp=74f,FrontS=10.05f,FrontH=2.43f,FrontLength=7.65f,FrontFold=4.05f,HalfFront=3.05f;
        internal const float AxleS=34.3f,AxleStep=1.8f,Tyre=0.64f,NoseAxle=10.64f,NoseTyre=0.56f,FlapFull=36f;
        // bay end

        /// <summary>Engine 0..5 whose pieces this part is one of, -1 = none.</summary>
        internal static int EngineOf(string part,int side)
        {
            switch(part)
            {
                case "engine3_":case "intake3_":case "nozzle3_":return side==0?0:5;
                case "engine2_":case "intake2_":case "nozzle2_":return side==0?1:4;
                case "engine_":case "intake_":case "nozzle_":return side==0?2:3;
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
                case "gearbay_":return 0;
                case "tail_":case "elevator_":return 3;
                case "fin_":case "rudder_":return 4;
            }
            if(EngineOf(part,0)>=0)return 0;
            return 2;
        }
        /// <summary>Own aircraft from above as a line drawing, nose up.
        /// health: damaged parts are filled and outlined in amber or red.</summary>
        void Airplane(Readings r,float cx,float top,float scale,bool health,Color32 skin,Color32 rim)
        {
            // Order: nacelles and gear pods, wing, body, tailplane, the fins on its ends.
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
        /// <summary>One fin from outside: the fins hardly show from above. Left fin: nose to the left, right fin: nose to the right.
        /// x = pixel of the leading edge of its top view, y = ground.</summary>
        void FinSide(Readings r,float x,float y,float scale,bool right,bool health,Color32 skin,Color32 rim)
        {
            const float From=72.5f;
            float k=right?-scale:scale;
            foreach(var p in TailSide)
            {
                int i=0;while(Plan[i].part!=p.part)i++;
                int bad=health?Trouble(r,p.part,right?1:0,r.health[r.Health(i,right)]):0;
                Piece(p,x-From*k,y,k,scale,bad==0?skin:bad>1?RedFill:AmberFill,bad==0?rim:bad>1?Fire:Amber);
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
