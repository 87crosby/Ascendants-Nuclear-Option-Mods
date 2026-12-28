using System;
using NuclearOption.MissionEditorScripts;
using NuclearOption.UI;
using UnityEngine;

namespace AerialRefuel
{
    public static class AarInput
    {
        static Aircraft flown; static int frame=-1;
        /// <summary>The aircraft the local player flies now, or null (dead, ejected, spectator, menu). Looked up once per frame.</summary>
        public static Aircraft Flown
        {
            get
            {
                int now=Time.frameCount; if(frame==now) return flown;
                frame=now; flown=null;
                if(GameManager.IsHeadless||(GameManager.gameState!=GameState.SinglePlayer&&GameManager.gameState!=GameState.Multiplayer)) return null;
                if(!GameManager.GetLocalAircraft(out var a)||a.disabled||a.HasEjected()) return null;
                var pilots=a.pilots; if(pilots!=null&&pilots.Length>0&&pilots[0]&&(pilots[0].dead||pilots[0].ejected)) return null;
                return flown=a;
            }
        }
        /// <summary>True when this aircraft is flown by the player at this machine.</summary>
        public static bool IsFlown(Aircraft aircraft)=>aircraft&&ReferenceEquals(aircraft,Flown);

        static bool told;
        internal static void Clear() { flown=null; frame=-1; told=false; }

        public static void Tick()
        {
            if(!Input.anyKeyDown) return;
            bool refuel=Down(AarSettings.RefuelKey),camera=Down(AarSettings.CameraKey),hold=Down(AarSettings.TrackHoldKey);
            if(!refuel&&!camera&&!hold||!Listening()) return;
            var own=Flown; if(!own) return;
            bool tanker=Tankers.SpecOf(own)!=null;
            if(!Tankers.Authority)
            {
                if(!refuel&&!tanker||told) return;
                told=true; AarText.Show(Director.HostOnly); return;      // D12, once per mission
            }
            if(refuel) Commands.Toggle(own);
            if(hold&&tanker) Commands.TrackHold(own);
            if(camera) BoomCameraState.Toggle(own);
        }

        /// <summary>Flying and not typing: no pause menu, map, radial menu, chat or text field.</summary>
        static bool Listening()
        {
            if(!Application.isFocused||!(Time.timeScale>0f)||!GameManager.flightControlsEnabled||GameplayUI.GameIsPaused) return false;
            if(InputFieldChecker.InsideInputField||DynamicMap.mapMaximized||LeaderboardMenu.IsOpen()) return false;
            var radial=SceneSingleton<RadialMenuMain>.i; return !radial||!RadialMenuMain.IsInUse();
        }
        /// <summary>The key went down and its modifiers are held.</summary>
        static bool Down(AarKey key)
        {
            if(key.Main==KeyCode.None||!Input.GetKeyDown(key.Main)) return false;
            bool ctrl=Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl),shift=Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift),alt=Input.GetKey(KeyCode.LeftAlt)||Input.GetKey(KeyCode.RightAlt);
            return key.Fits(ctrl,shift,alt,Input.GetKey(KeyCode.RightControl));
        }
    }

    /// <summary>The game's key map (Rewired) by action name. Bound by reflection: the project has no reference to Rewired_Core.dll. Without it the actions read as idle.</summary>
    static class StockInput
    {
        static readonly System.Reflection.FieldInfo field=typeof(GameManager).GetField("playerInput");
        static object player; static Func<string,float> axis; static Func<string,bool> button,down;
        static bool Ready()
        {
            var now=field!=null?field.GetValue(null):null; if(now==null) return false; if(ReferenceEquals(now,player)) return axis!=null;
            player=now; axis=null;
            try { button=Bind<Func<string,bool>>("GetButton"); down=Bind<Func<string,bool>>("GetButtonDown"); axis=Bind<Func<string,float>>("GetAxis"); }
            catch(Exception e) { AarLog.Once("stock key map",e); }
            return axis!=null;
        }
        static T Bind<T>(string name) where T : Delegate=>(T)Delegate.CreateDelegate(typeof(T),player,name);
        internal static float Axis(string action)=>Ready()?axis(action):0f;
        internal static bool Button(string action)=>Ready()&&button(action);
        internal static bool ButtonDown(string action)=>Ready()&&down(action);
    }

    /// <summary>One plain line in the game's own aircraft report, for the player at this machine only. Safe from every lane, at any time.</summary>
    public static class AarText
    {
        static string last; static float until;
        public static void Show(string text,float seconds=6f)
        {
            if(string.IsNullOrEmpty(text)||GameManager.IsHeadless) return;
            try
            {
                float now=Time.unscaledTime; if(text==last&&now<until) return;      // the report appends lines: no repeats
                var report=SceneSingleton<AircraftActionsReport>.i; if(!report) return;
                last=text; until=now+2f; report.ReportText(text,seconds);
            }
            catch(Exception e) { AarLog.Once("player text",e); }
        }
        /// <summary>Only when the player flies this aircraft.</summary>
        public static void Show(Aircraft who,string text,float seconds=6f) { if(AarInput.IsFlown(who)) Show(text,seconds); }
        internal static void OnMessage(RefuelSession session,string text)
        {
            if(session==null) return;
            var station=session.Station;
            if(AarInput.IsFlown(session.Receiver)) { if(text!=RefuelSession.Joining) Show(text); return; }
            if(station==null||!AarInput.IsFlown(station.Tanker)) return;
            var d=session.Receiver?session.Receiver.definition:null;
            Show(RefuelSession.ForTanker(!d?null:string.IsNullOrEmpty(d.code)?d.unitName:d.code,text,session.Ended,session.Taken,session.Place==0));
        }
    }
}
