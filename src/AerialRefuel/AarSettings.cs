using System;
using System.Collections.Generic;
using UnityEngine;

// Plain values with working defaults: no BepInEx type in this file, so console tests can compile it. AarPlugin.cs binds the config file to them.
namespace AerialRefuel
{
    public enum ArrivalMode { Air, Base, Off }

    /// <summary>Key with modifiers. Compared by hand: BepInEx' KeyboardShortcut.IsDown fails while any other key is held.</summary>
    public struct AarKey
    {
        public KeyCode Main; public bool Ctrl,Shift,Alt;
        public AarKey(KeyCode main,bool ctrl=false,bool shift=false,bool alt=false) { Main=main; Ctrl=ctrl; Shift=shift; Alt=alt; }
        /// <summary>The held modifiers suit this key. Shift and left Ctrl may be held besides (stock throttle keys); Alt and right Ctrl belong to other mods.</summary>
        public bool Fits(bool ctrl,bool shift,bool alt,bool rightCtrl)=>(!Ctrl||ctrl)&&(!Shift||shift)&&Alt==alt&&(Ctrl||!rightCtrl);
        public override string ToString()=>Main==KeyCode.None?"no key":(Ctrl?"Ctrl+":"")+(Shift?"Shift+":"")+(Alt?"Alt+":"")+Main;
    }

    public static class AarSettings
    {
        /// <summary>Factor on the capture box, .6 to 1.4 (D3, L40). Hard limits clip it afterwards.</summary>
        public static float BoxScale { get; internal set; }=1f;
        /// <summary>Factor on the transfer rate, .25 to 4 (L45).</summary>
        public static float FuelRateFactor { get; internal set; }=1f;
        /// <summary>AI combat aircraft go to a tanker by themselves (L51).</summary>
        public static bool AiRefuel { get; internal set; }=true;
        /// <summary>Fuel level 0..1 below which an AI aircraft looks for a tanker (L51).</summary>
        public static float AiFuelTrigger { get; internal set; }=.45f;
        /// <summary>Station assist for AI receivers inside the last 30 m, m/s2 (L51, D9). 0 = none.</summary>
        public static float AiAssist { get; internal set; }=1f;
        /// <summary>The same for a player receiver, m/s2. 0 = none, the default.</summary>
        public static float PlayerAssist { get; internal set; }
        /// <summary>How a called tanker arrives (L50, D9).</summary>
        public static ArrivalMode Arrival { get; internal set; }=ArrivalMode.Air;
        public static AarKey RefuelKey { get; internal set; }=new AarKey(KeyCode.U);
        public static AarKey CameraKey { get; internal set; }=new AarKey(KeyCode.Y);
        public static AarKey TrackHoldKey { get; internal set; }=new AarKey(KeyCode.J);
        /// <summary>Size of the cue panel, .6 to 1.6, on top of the game's own HUD size.</summary>
        public static float HudScale { get; internal set; }=1f;
        /// <summary>Cue panel moved right / up from its place, HUD units (the screen is 1080 high).</summary>
        public static float HudX { get; internal set; }
        public static float HudY { get; internal set; }
        /// <summary>Gates and frame over the tanker's tail in the last 300 m.</summary>
        public static bool PathGuide { get; internal set; }=true;
        /// <summary>0..1.</summary>
        public static float Volume { get; internal set; }=.6f;
    }

    /// <summary>Log lines for every lane. Silent until AarPlugin sets the sinks, so pure code may call it in tests.</summary>
    public static class AarLog
    {
        internal static Action<string> InfoSink,WarnSink;
        private static readonly HashSet<string> seen=new HashSet<string>();
        public static void Info(string text)=>InfoSink?.Invoke(text);
        public static void Warn(string text)=>WarnSink?.Invoke(text);
        /// <summary>One line per key and session of the game: for faults in ticks.</summary>
        public static void Once(string key,string text) { if(seen.Count<400&&seen.Add(key)) WarnSink?.Invoke(text); }
        public static void Once(string key,Exception fault) { if(seen.Count<400&&seen.Add(key)) WarnSink?.Invoke(key+": "+fault); }
    }
}
