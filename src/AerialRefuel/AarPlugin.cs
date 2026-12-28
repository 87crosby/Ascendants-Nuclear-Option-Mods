using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AerialRefuel
{
    [BepInPlugin(AAR.Guid,"Aerial Refuel",AAR.Version)]
    [DefaultExecutionOrder(12)]
    public sealed class AarPlugin : BaseUnityPlugin
    {
        public static AarPlugin Instance { get; private set; }

        Harmony harmony; GameState state; bool stopped;

        void Awake()
        {
            Instance=this;
            AarLog.InfoSink=Logger.LogInfo; AarLog.WarnSink=Logger.LogWarning;
            try { AarConfig.Bind(Config); } catch(Exception e) { Logger.LogError("Config file not read, defaults used: "+e); }
            harmony=new Harmony(AAR.Guid); int ok=0,bad=0;
            foreach(var type in AccessTools.GetTypesFromAssembly(typeof(AarPlugin).Assembly))
            {
                if(!type.IsDefined(typeof(HarmonyPatch),false)) continue;
                try { harmony.CreateClassProcessor(type).Patch(); ok++; }
                catch(Exception e) { bad++; Logger.LogError("Patch "+type.Name+" failed, only this feature is off: "+(e.InnerException??e).Message); }
            }
            RefuelSession.Message+=AarText.OnMessage;
            SceneManager.activeSceneChanged+=Changed;
            Logger.LogInfo("Aerial Refuel "+AAR.Version+": "+ok+" patches"+(bad>0?", "+bad+" failed":"")+". Keys: refuel "+AarSettings.RefuelKey+", boom camera "+AarSettings.CameraKey+", track hold "+AarSettings.TrackHoldKey);
        }
        void OnDestroy()
        {
            stopped=true; RefuelSession.Message-=AarText.OnMessage; SceneManager.activeSceneChanged-=Changed; Clean();
        }
        void Changed(Scene from,Scene to)=>Clean();

        /// <summary>Mission end, scene change: nothing of the old mission may stay.</summary>
        static void Clean()
        {
            try { BoomCameraState.Close(); } catch(Exception e) { AarLog.Once("clear camera",e); }
            try { AarHud.Clear(); } catch(Exception e) { AarLog.Once("clear panel",e); }
            try { AarAudio.Clear(); } catch(Exception e) { AarLog.Once("clear sounds",e); }
            try { Director.Clear(); } catch(Exception e) { AarLog.Once("clear director",e); }
            try { Tankers.Clear(); } catch(Exception e) { AarLog.Once("clear tankers",e); }
            AarInput.Clear();
        }

        void FixedUpdate()
        {
            if(stopped) return;
            float dt=Time.fixedDeltaTime;
            try { Tankers.FixedTick(dt); } catch(Exception e) { AarLog.Once("fixed tick",e); }
            try { Director.Tick(dt); } catch(Exception e) { AarLog.Once("director tick",e); }
        }
        void Update()
        {
            if(stopped) return;
            var now=GameManager.gameState; if(now!=state) { state=now; Clean(); }
            if(GameManager.IsHeadless||(now!=GameState.SinglePlayer&&now!=GameState.Multiplayer)) return;
            try { AarInput.Tick(); } catch(Exception e) { AarLog.Once("keys",e); }
            try { AarAudio.Tick(); } catch(Exception e) { AarLog.Once("sounds",e); }
        }

        // Drawing must come after the camera (LateUpdate, order 2) and its origin shift. The postfix guarantees that; the own LateUpdate only steps in
        // when no camera manager runs.
        static int drawn=-10;
        void LateUpdate() { if(!stopped&&Time.frameCount-drawn>2) Late(); }
        internal static void Late()
        {
            drawn=Time.frameCount;
            if(!Tankers.Authority) return;
            float dt=Time.deltaTime;
            try { Tankers.LateTick(dt); } catch(Exception e) { AarLog.Once("late tick",e); }
            if(GameManager.IsHeadless) return;
            AarHud.Tick();
        }
    }

    [HarmonyPatch(typeof(CameraStateManager),"LateUpdate")]
    static class AfterCamera
    {
        [HarmonyPriority(Priority.Last)]
        static void Postfix() { try { AarPlugin.Late(); } catch(Exception e) { AarLog.Once("after camera",e); } }
    }

    static class AarConfig
    {
        internal static void Bind(ConfigFile file)
        {
            Number(file,"Refueling","BoxScale",1f,.6f,1.4f,"Size of the space behind the tanker in which the boom connects by itself, and of the frame on the HUD. Larger is easier. The boom limits stay.",v=>AarSettings.BoxScale=v);
            Number(file,"Refueling","FuelRateFactor",1f,.25f,4f,"Factor on the fuel flow. 1 = 40 kg/s for fighters, 60 kg/s for heavy aircraft.",v=>AarSettings.FuelRateFactor=v);
            Number(file,"Refueling","PlayerAssist",0f,0f,1.5f,"Help to hold position behind the boom, in m/s2, inside the last 30 m. 0 = no help.",v=>AarSettings.PlayerAssist=v);
            Choice(file,"Refueling","Arrival",ArrivalMode.Air,"How a called tanker comes. Air = appears in flight about 25 to 35 km away and flies towards you. Base = takes off from an own base. Off = no tanker on call, only one that is already up.",v=>AarSettings.Arrival=v);
            Flag(file,"AI","AiRefuel",true,"AI combat aircraft refuel at tankers by themselves.",v=>AarSettings.AiRefuel=v);
            Number(file,"AI","AiFuelTrigger",.45f,.1f,.9f,"Fuel level below which an AI aircraft goes to a tanker.",v=>AarSettings.AiFuelTrigger=v);
            Number(file,"AI","AiAssist",1f,0f,1.5f,"Help for AI aircraft to hold position behind the boom, in m/s2, inside the last 30 m. 0 = no help.",v=>AarSettings.AiAssist=v);
            Key(file,"RefuelKey",KeyCode.U,"Any aircraft: call a tanker. Press again to cancel the call, or to break off while refueling. In a tanker: boom out, boom in.",v=>AarSettings.RefuelKey=v);
            Key(file,"CameraKey",KeyCode.Y,"Boom camera on and off: the view of the boom operator, in the tanker and in the aircraft behind it.",v=>AarSettings.CameraKey=v);
            Key(file,"TrackHoldKey",KeyCode.J,"In a tanker: holds height and speed and flies the refueling track by itself. Move the stick or press again to end it.",v=>AarSettings.TrackHoldKey=v);
            Number(file,"Display","HudScale",1f,.6f,1.6f,"Size of the refueling panel, on top of the HUD text size of the game.",v=>AarSettings.HudScale=v);
            Number(file,"Display","HudX",0f,-1500f,400f,"Moves the refueling panel to the right. The screen is 1080 units high.",v=>AarSettings.HudX=v);
            Number(file,"Display","HudY",0f,-500f,500f,"Moves the refueling panel up.",v=>AarSettings.HudY=v);
            Flag(file,"Display","PathGuide",true,"Gates behind the tanker and a frame on the HUD in the last 300 m. Fly the cross into the frame and hold it there: the boom connects by itself.",v=>AarSettings.PathGuide=v);
            Number(file,"Sound","Volume",.6f,0f,1f,"Volume of the contact sounds.",v=>AarSettings.Volume=v);
        }
        static void Number(ConfigFile f,string section,string key,float value,float low,float high,string text,Action<float> set)
            =>Take(f.Bind(section,key,value,new ConfigDescription(text,new AcceptableValueRange<float>(low,high))),v=>set(float.IsNaN(v)?value:Mathf.Clamp(v,low,high)));
        static void Flag(ConfigFile f,string section,string key,bool value,string text,Action<bool> set)=>Take(f.Bind(section,key,value,text),set);
        static void Choice(ConfigFile f,string section,string key,ArrivalMode value,string text,Action<ArrivalMode> set)=>Take(f.Bind(section,key,value,text),set);
        static void Key(ConfigFile f,string key,KeyCode value,string text,Action<AarKey> set)
            =>Take(f.Bind("Keys",key,new KeyboardShortcut(value),text),v=>
            {
                var made=new AarKey(v.MainKey);
                foreach(var m in v.Modifiers)
                {
                    if(m==KeyCode.LeftControl||m==KeyCode.RightControl) made.Ctrl=true;
                    else if(m==KeyCode.LeftShift||m==KeyCode.RightShift) made.Shift=true;
                    else if(m==KeyCode.LeftAlt||m==KeyCode.RightAlt) made.Alt=true;
                }
                set(made); AarHud.Hints();
            });
        static void Take<T>(ConfigEntry<T> entry,Action<T> set)
        {
            set(entry.Value);
            entry.SettingChanged+=(_,__)=>{ try { set(entry.Value); } catch(Exception e) { AarLog.Once("config "+entry.Definition.Key,e); } };
        }
    }
}
