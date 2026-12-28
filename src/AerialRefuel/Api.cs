using System;
using UnityEngine;

// Public surface of AerialRefuel. Frozen by main on 2026-12-21: other files and other mods build against it.
// Frames: "root frame" = transform of the Aircraft component, x right, y up, z forward, metres.
// Boom angles in degrees: Elevation positive DOWN from straight aft, Azimuth positive to the tanker's RIGHT.
namespace AerialRefuel
{
    public enum BoomState { Stowed, Lowering, Trail, Track, Contact, Release, Raising, Broken }
    public enum EndReason { None, PilotBreak, TankerBreak, Full, Reserve, Limit, Breakaway, TankerLost, ReceiverLost, BoomLost, Leak, Track, Ineligible }
    public enum ReceiverPhase { None, Called, Join, Wait, PreContact, Close, Contact, Leave }

    /// <summary>Everything the refuelling code must know about one tanker type. KC-46 values are the defaults.</summary>
    public sealed class TankerSpec
    {
        public string Key;                                      // definition.jsonKey
        public Vector3 Pivot=new Vector3(0f,-1.00f,-17.60f);    // boom hinge, root frame
        public string BoomPart="boom",CarrierPart="tail";       // UnitPart names: both must be attached and alive
        public float Retracted=10.85f,Travel=6.40f;             // hinge to nozzle tip, telescope travel
        public float StowElevation=-11.2f,TrailElevation=30f,TrailExtension=3.66f;
        public float MinElevation=20f,MaxElevation=40f,MaxAzimuth=19f,MinExtension=1.83f,MaxExtension=6.40f;   // disconnect limits
        public float SlewRate=6f,ExtendRate=1.5f,StowRate=4f;   // deg/s, m/s, deg/s
        public float Reserve=8000f;                             // kg the tanker never gives away
        public float TrackAltitude=5500f,TrackSpeed=180f,MinSpeed=120f,MinRunway=1850f;
        public float MinDeployAltitude=300f;                    // radar altitude
    }

    /// <summary>Refuelling point of a receiver type.</summary>
    public sealed class ReceiverSpec
    {
        public string Key,Name;
        public Vector3 Point,Normal=Vector3.up;                 // root frame
        public string Part;                                     // UnitPart that owns the skin at Point; null = nearest at first use
        public string RealSystem="boom";                        // boom | probe | none (information only, D8)
        public string Confidence="good";
        public bool Refused; public string Reason;              // e.g. rotor aircraft
        public float MinSpeed,MaxSpeed;                         // m/s true, 0 = derive from AircraftParameters
    }

    /// <summary>Commands for the receiver pilot, each -1..1. UpDown: + = go up. ForeAft: + = go forward. LeftRight: + = go right.</summary>
    public struct DirectorCue
    {
        public bool Valid,InBox,Flash; public float UpDown,ForeAft,LeftRight,Range,Closure;
    }

    /// <summary>Hooks a tanker mod may implement. Called from LateUpdate, never from physics.</summary>
    public interface ITankerVisual
    {
        /// <summary>World pose of the hinge as drawn this frame (forward = tanker forward, up = tanker up).</summary>
        Transform Hinge { get; }
        /// <summary>Draw the boom. Angles as in the file header; extension in metres; finDeflect in degrees for the two boom tail hinges.</summary>
        void Draw(float elevation,float azimuth,float extension,Vector2 finDeflect,BoomState state);
        /// <summary>Pilot director lights under the belly.</summary>
        void Lights(DirectorCue cue,BoomState state);
        /// <summary>Camera mount for the boom operator picture (looks aft and down), may be null.</summary>
        Transform Camera { get; }
    }

    public static partial class AAR
    {
        public const string Guid="local.aerialrefuel",Version="0.1.0";
        /// <summary>Tanker type registration, once at plugin start. visual is called once per spawned aircraft.</summary>
        public static void RegisterTanker(TankerSpec spec,Func<Aircraft,ITankerVisual> visual)=>Tankers.Register(spec,visual);
        public static void RegisterReceiver(ReceiverSpec spec)=>ReceiverCatalog.Register(spec);
        /// <summary>Live boom station of a tanker aircraft, null when the aircraft is no registered tanker.</summary>
        public static BoomStation Station(Aircraft tanker)=>Tankers.Station(tanker);
        /// <summary>Running session in which this aircraft takes fuel, else null.</summary>
        public static RefuelSession Session(Aircraft receiver)=>Tankers.SessionOf(receiver);
        /// <summary>Player order from a cockpit button: tanker side = boom out/in, receiver side = request/break off.</summary>
        public static void PlayerCommand(Aircraft aircraft)=>Commands.Toggle(aircraft);
        public static void ToggleTrackHold(Aircraft tanker)=>Commands.TrackHold(tanker);
    }
}
