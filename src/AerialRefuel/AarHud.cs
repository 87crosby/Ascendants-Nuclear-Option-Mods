using System;
using System.Collections.Generic;
using NuclearOption.UIStyleSystem;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AerialRefuel
{
    /// <summary>Cue panel and tanker marker on the game's own HUD canvas, so both go away with the HUD. Layout: AarHudLayout.cs.</summary>
    public static class AarHud
    {
        const float TextStep=.2f,Linger=4f,AskTime=20f,DialRange=250f;
        static readonly PanelModel model=new PanelModel();
        static readonly int[] keys=new int[(int)Slot.Count];
        static PanelWidget panel; static MarkerWidget marker; static GuideWidget guide; static readonly GuideModel way=new GuideModel(); static JoinOrder join; static Go go; static TurnNotice turn;
        static Aircraft owner; static RefuelSession last; static float lastEnd,nextText,nextFault;
        static bool shown;
        static string keyRefuel="",keyCamera="",keyHold="";

        /// <summary>Session of the flown aircraft, also for some seconds after its end. Null-safe.</summary>
        public static RefuelSession Watched => last;

        /// <summary>After the camera and the boom have moved.</summary>
        public static void Tick()
        {
            float now=Time.unscaledTime;
            if(now<nextFault) return;
            try { BoomCameraState.DrawOverlay(); Run(now); }
            catch(Exception e) { AarLog.Once("cue panel",e); nextFault=now+5f; Hide(); }
        }

        static void Run(float now)
        {
            var own=AarInput.Flown;
            if(!own||!Tankers.Authority) { if(shown||owner) { Hide(); owner=null; last=null; } return; }
            if(owner!=own) { owner=own; last=null; lastEnd=0f; Forget(); }
            var hud=SceneSingleton<FlightHud>.i;
            if(!hud||!hud.HMDCenter||!hud.HMDCenter.gameObject.activeInHierarchy) { shown=false; return; }   // hidden with the HUD by its parent
            var station=Tankers.Station(own);
            if(station!=null) Tanker(own,station,hud,now); else Receiver(own,hud,now);
        }

        // ---- receiver ----
        static void Receiver(Aircraft own,FlightHud hud,float now)
        {
            var live=Tankers.SessionOf(own); if(live==null&&last!=null&&Director.Pending(own)) last=null;      // asked again already
            var s=Keep(live,now,true);
            if(s==null) { if(guide) guide.Off(); Waiting(own,hud,now); return; }
            var station=s.Station; var tanker=station!=null?station.Tanker:null; bool alive=tanker&&!tanker.disabled;
            bool ended=s.Ended!=EndReason.None,again=ended&&alive&&RefuelSession.Again(s.Ended),late=ended&&now-lastEnd>Linger;      // late: the dial shows where the tanker is
            if(late&&!again) { last=null; if(guide) guide.Off(); Waiting(own,hud,now); return; }          // the tanker is gone meanwhile
            var cue=s.Cue;
            var offset=alive?tanker.transform.position-own.transform.position:Vector3.zero;
            float range=cue.Valid?cue.Range:s.Measured?s.Error.magnitude:offset.magnitude;
            bool near=s.Contact||ended&&!late||!ended&&(s.Place==0&&s.Phase>=ReceiverPhase.PreContact&&range<DialRange||cue.Valid&&s.Place==0&&range<120f);
            SetMode(near?PanelMode.Scales:PanelMode.Dial);
            model.WordTone=Tone.Normal;
            model.Text[(int)Slot.Word]=AarWords.Receiver(s.Phase,s.Contact,s.Ended,cue.Flash,s.Place,station!=null&&station.State>=BoomState.Trail&&station.State<=BoomState.Contact,out model.WordTone,s.HeldOff);
            model.Flash=(cue.Flash||s.Ended==EndReason.Breakaway)&&!late; model.Contact=s.Contact;
            if(near) Scales(s,station,!ended&&alive);
            else
            {
                float yaw=own.transform.eulerAngles.y,to=Mathf.Atan2(offset.x,offset.z)*Mathf.Rad2Deg;
                model.Dial=Mathf.Round(Mathf.DeltaAngle(yaw,to)); model.Climb=offset.y>60f?1:offset.y<-60f?-1:0;
            }
            bool gates=alive&&!ended&&s.Place==0&&s.Measured&&range<PathGuide.GatesFrom&&Way(hud,s,station,tanker,range,now);
            if(!gates&&guide) guide.Off();
            if(now>=nextText)
            {
                nextText=now+TextStep;
                float fuel=own.GetFuelLevel(); model.Fuel=Mathf.Round(fuel*50f)*.02f;
                Set(Slot.Name,s.Ended!=EndReason.None?100+(int)s.Ended:1,s,(v,_)=>v.Ended!=EndReason.None?AarWords.Why(v.Ended):NameOf(v.Station));
                if(near)
                {
                    Label(Slot.Label1,"RANGE"); Label(Slot.Label2,"CLOSURE"); Label(Slot.Label3,"FLOW");
                    Number(Slot.Value1,ended?-1f:range,Kind.Length); Number(Slot.Value2,ended?float.NaN:cue.Closure,Kind.Closure); Number(Slot.Value3,station!=null&&s.Contact?station.Rate:0f,Kind.Flow);
                    Label(Slot.FootLabel1,"TAKEN"); Number(Slot.FootValue1,s.Taken,Kind.Weight);
                }
                else
                {
                    Label(Slot.Label1,"DIST"); Label(Slot.Label2,"BEARING"); Label(Slot.Label3,"HEIGHT"); Label(Slot.Label4,"CLOSURE"); Label(Slot.FootLabel1,"SPEED");
                    Number(Slot.Value1,offset.magnitude,Kind.Distance);
                    Number(Slot.Value2,Mathf.Repeat(Mathf.Atan2(offset.x,offset.z)*Mathf.Rad2Deg,360f),Kind.Bearing);
                    Number(Slot.Value3,offset.y,Kind.Height);
                    float closing=0f; if(alive&&tanker.rb&&own.rb&&offset.sqrMagnitude>1f) closing=Vector3.Dot(own.rb.linearVelocity-tanker.rb.linearVelocity,offset.normalized);
                    Number(Slot.Value4,closing,Kind.SignedSpeed); Number(Slot.FootValue1,alive?tanker.speed:0f,Kind.Speed);
                }
                Label(Slot.FootLabel2,"FUEL"); Number(Slot.FootValue2,fuel*100f,Kind.Percent);
                model.Text[(int)Slot.Hint]=again?hintAgain:ended?null:near?hintContact:hintJoin; model.GuideTone=Tone.Normal; if(!near) model.Steer=float.NaN;
                turn=TurnNotice.None;
                if(ended||!alive) { Label(Slot.Guide,again?AarWords.AskAgain(s.Ended):null,again?-20-(int)s.Ended:1); join=JoinOrder.None; go=Go.None; }
                else if(near&&s.Measured&&station.Spec!=null)
                {
                    Close(s,station.Spec,out float metres); model.GuideTone=AarWords.ToneOf(go);
                    // A turn of the tanker is only told while there is nothing to correct.
                    if(go==Go.Good||go==Go.Hold) turn=TankerTrackState.NoticeOf(tanker);
                    if(turn!=TurnNotice.None) Label(Slot.Guide,AarWords.Of(turn),0x300000+(int)turn); else Order(Slot.Guide,metres);
                }
                else if(s.Place>0&&offset.sqrMagnitude<1500f*1500f) Label(Slot.Guide,AarWords.WaitThere,-7);
                else if(tanker.rb&&own.rb) Join(offset,tanker.rb.linearVelocity,own.rb.linearVelocity,own.transform.eulerAngles.y);
            }
            Show(hud);
            bool mark=alive&&(!ended||again)&&!s.Contact&&!gates&&offset.sqrMagnitude>60f*60f;
            if(mark) Mark(hud,tanker,offset.magnitude,now);
            else if(marker) marker.Off();
        }
        static string hintJoin="",hintContact="",hintTanker="",hintAgain="";

        /// <summary>Asked for a tanker, none has answered yet: what is on its way, how long the request stays, and where the tanker is when there is one.</summary>
        static void Waiting(Aircraft own,FlightHud hud,float now)
        {
            string what=Director.Awaited(own,out float left); if(what==null) { Hide(); return; }
            Aircraft tanker=null; float far=float.MaxValue; var all=Tankers.Active;
            for(int i=0;i<all.Count;i++) { var a=all[i].Tanker; if(a==null||a.disabled||a.Player!=null||a.NetworkHQ!=own.NetworkHQ) continue; float d=(a.transform.position-own.transform.position).sqrMagnitude; if(d<far) { far=d; tanker=a; } }
            SetMode(PanelMode.Dial); var offset=tanker?tanker.transform.position-own.transform.position:Vector3.zero; bool up=tanker&&tanker.radarAlt>100f;
            model.WordTone=model.GuideTone=Tone.Normal; model.Flash=model.Contact=false; model.Steer=float.NaN; model.Text[(int)Slot.Word]=what;
            model.Dial=tanker?Mathf.Round(Mathf.DeltaAngle(own.transform.eulerAngles.y,Mathf.Atan2(offset.x,offset.z)*Mathf.Rad2Deg)):0f; model.Climb=0;
            if(now>=nextText)
            {
                nextText=now+TextStep; float fuel=own.GetFuelLevel(); model.Fuel=Mathf.Round(fuel*50f)*.02f;
                Label(Slot.Name,tanker?Short(tanker.unitName):"",tanker?tanker.GetInstanceID():2);
                Label(Slot.Label1,"DIST"); Label(Slot.Label2,"BEARING"); Label(Slot.Label3,"HEIGHT"); Label(Slot.Label4,"OPEN FOR",3); Label(Slot.FootLabel1,"SPEED"); Label(Slot.FootLabel2,"FUEL");
                Number(Slot.Value1,tanker?offset.magnitude:float.NaN,Kind.Distance); Number(Slot.Value2,tanker?Mathf.Repeat(Mathf.Atan2(offset.x,offset.z)*Mathf.Rad2Deg,360f):float.NaN,Kind.Bearing); Number(Slot.Value3,tanker?offset.y:float.NaN,Kind.Height);
                Number(Slot.Value4,left,Kind.Clock); Number(Slot.FootValue1,tanker?tanker.speed:float.NaN,Kind.Speed); Number(Slot.FootValue2,fuel*100f,Kind.Percent);
                Label(Slot.Guide,"CARRY ON, YOU WILL BE CALLED",-8); model.Text[(int)Slot.Hint]=hintJoin;
            }
            Show(hud);
            if(up) Mark(hud,tanker,offset.magnitude,now); else if(marker) marker.Off();
        }
        static void Mark(FlightHud hud,Aircraft tanker,float distance,float now) { if(!marker||!marker.transform.parent) marker=MarkerWidget.Build(hud); if(marker) marker.Track(tanker.transform.position,distance,now); }

        static void Join(Vector3 to,Vector3 tanker,Vector3 own,float yaw)
        {
            join=JoinGuide.Next(to,tanker,own,join,out float steer,out float value); model.Steer=Mathf.Round(Mathf.DeltaAngle(yaw,steer));
            if(join==JoinOrder.Slower) model.GuideTone=Tone.Warn;
            var kind=join==JoinOrder.Left||join==JoinOrder.Right?Kind.Bearing:join==JoinOrder.Climb||join==JoinOrder.Descend?Kind.Step:join==JoinOrder.Course?Kind.Clock:Kind.Speed;
            if(kind==Kind.Step) value=Mathf.Round(value/50f)*50f; else if(kind==Kind.Speed) value=Mathf.Round(value*.36f)/.36f; else if(kind==Kind.Clock&&value>0f) value=Mathf.Ceil(value/5f)*5f;
            int key=Key(value,kind)*16+(int)join+0x200000; if(keys[(int)Slot.Guide]==key) return; keys[(int)Slot.Guide]=key;
            model.Text[(int)Slot.Guide]=AarWords.Of(join,kind==Kind.Clock&&!(value>0f&&value<3600f)?null:Format(value,kind));
        }
        /// <summary>Order near the boom, from where the receptacle is and how it moves.</summary>
        static void Close(RefuelSession s,TankerSpec spec,out float metres)
        {
            HalfBox(spec,out float up,out float side,out float fore,out float aft); go=PathGuide.Next(s.Error,s.ErrorRate,s.Cue.InBox,s.Contact,s.HeldOff,up,side,fore,aft,go,out metres);
        }
        static void Order(Slot slot,float metres)
        {
            bool figure=AarWords.Measured(go)&&metres>=1f; int key=(figure?Key(metres,Kind.Step):0)*16+(int)go+0x100000; if(keys[(int)slot]==key) return; keys[(int)slot]=key;
            model.Text[(int)slot]=figure?AarWords.Of(go)+" "+Format(metres,Kind.Step):AarWords.Of(go);
        }
        /// <summary>Gates and frame. Only from the cockpit: the picture belongs to the pilot's eye. false = not shown.</summary>
        static bool Way(FlightHud hud,RefuelSession s,BoomStation station,Aircraft tanker,float range,float now)
        {
            var cam=SceneSingleton<CameraStateManager>.i; if(!AarSettings.PathGuide||station.Spec==null||!cam||!cam.mainCamera||cam.currentState!=cam.cockpitState) return false;
            if(!guide||!guide.transform.parent) guide=GuideWidget.Build(hud); if(!guide) return false;
            HalfBox(station.Spec,out way.Rise,out way.Side,out _,out _); var eye=cam.mainCamera.transform; var t=tanker.transform;
            way.Right=eye.InverseTransformDirection(t.right); way.Up=eye.InverseTransformDirection(t.up); way.Forward=eye.InverseTransformDirection(t.forward);
            way.Error=s.Error; way.Fov=cam.mainCamera.fieldOfView; way.Contact=s.Contact; way.HeldOff=s.HeldOff; way.Order=go; way.Gates=s.Error.z<-PathGuide.FrameFrom*.5f&&Mathf.Abs(s.Error.x)<150f&&Mathf.Abs(s.Error.y)<150f;
            guide.Apply(way,go==Go.Good&&turn==TurnNotice.None?null:model.Text[(int)Slot.Guide],model.Mode==PanelMode.Scales); return true;
        }

        /// <summary>The running session, or the one that ended less than Linger seconds ago. ask: a receiver who can ask again is told so for longer.</summary>
        static RefuelSession Keep(RefuelSession live,float now,bool ask=false)
        {
            if(live!=null) { if(!ReferenceEquals(live,last)) { last=live; Forget(); } if(live.Ended==EndReason.None) lastEnd=now; }
            else if(last!=null&&(last.Ended==EndReason.None||now-lastEnd>(ask&&RefuelSession.Again(last.Ended)?AskTime:Linger))) last=null;      // dropped without a reason: mission end
            return last;
        }

        static void Scales(RefuelSession s,BoomStation station,bool live)
        {
            if(!live) { model.GoRight=model.GoUp=model.GoForward=0; return; }
            float up=2f,side=3f,fore=1.4f,aft=2.2f;
            if(station.Spec!=null) HalfBox(station.Spec,out up,out side,out fore,out aft);
            var e=s.Error; var cue=s.Cue; float high=e.y-(s.Contact?0f:PathGuide.Rail(-e.z));          // from the way in, like the arrow and the order
            model.Side=CuePanel.Place(e.x,side,side); model.Height=CuePanel.Place(high,up,up); model.Along=CuePanel.Place(e.z,aft,fore);
            model.GoRight=cue.Valid?CuePanel.Way(cue.LeftRight):0; model.GoUp=cue.Valid?CuePanel.Way(cue.UpDown):0; model.GoForward=cue.Valid?CuePanel.Way(cue.ForeAft):0;
        }
        /// <summary>Capture box in metres around the nominal contact point, from the same limits the boom uses.</summary>
        public static void HalfBox(TankerSpec spec,out float up,out float side,out float fore,out float aft)
        {
            var b=BoomMath.Capture(spec,AarSettings.BoxScale);
            float r=spec.Retracted+spec.TrailExtension,down=spec.TrailElevation;
            up=Mathf.Max(.3f,r*Mathf.Sin(Mathf.Min(b.MaxElevation-down,down-b.MinElevation)*Mathf.Deg2Rad));
            side=Mathf.Max(.3f,r*Mathf.Cos(down*Mathf.Deg2Rad)*Mathf.Sin(b.MaxAzimuth*Mathf.Deg2Rad));
            fore=Mathf.Max(.3f,spec.TrailExtension-b.MinExtension); aft=Mathf.Max(.3f,b.MaxExtension-spec.TrailExtension);
        }

        // ---- tanker ----
        static void Tanker(Aircraft own,BoomStation station,FlightHud hud,float now)
        {
            if(marker) marker.Off(); if(guide) guide.Off();
            var s=Keep(station.Session,now);
            bool hold=Commands.TrackHoldOn(own);
            if(s==null&&!hold&&!station.WantOut&&station.State==BoomState.Stowed) { Hide(); return; }
            var receiver=s!=null?s.Receiver:null; bool live=s!=null&&s.Ended==EndReason.None&&receiver&&!receiver.disabled;
            var cue=live?s.Cue:default(DirectorCue);
            float range=!live?0f:cue.Valid?cue.Range:s.Measured?s.Error.magnitude:Vector3.Distance(receiver.transform.position,own.transform.position);
            bool near=live&&(s.Contact||range<120f);
            SetMode(near?PanelMode.Scales:PanelMode.Boom);
            var why=s!=null?s.Ended:EndReason.None;
            model.WordTone=Tone.Normal;
            model.Text[(int)Slot.Word]=AarWords.Boom(station.State,why,out model.WordTone);
            model.Contact=station.State==BoomState.Contact; model.Flash=cue.Flash||why==EndReason.Breakaway||station.State==BoomState.Broken; model.Fuel=-1f;
            if(near) Scales(s,station,true);
            else { model.Dial=Mathf.Round(station.Elevation*2f)*.5f; var spec=station.Spec; model.Extension=spec!=null&&spec.Travel>0f?Mathf.Round(station.Extension/spec.Travel*50f)*.02f:0f; }
            if(now>=nextText)
            {
                nextText=now+TextStep;
                if(why!=EndReason.None) Set(Slot.Name,100+(int)why,s,(v,_)=>AarWords.Why(v.Ended));
                else if(live) Set(Slot.Name,receiver.GetInstanceID(),s,(v,_)=>Short(v.Receiver.unitName));
                else Set(Slot.Name,2,s,(v,_)=>"NO RECEIVER");
                if(near)
                {
                    Label(Slot.Label1,"RANGE"); Label(Slot.Label2,"CLOSURE"); Label(Slot.Label3,"FLOW");
                    Number(Slot.Value1,range,Kind.Length); Number(Slot.Value2,cue.Closure,Kind.Closure); Number(Slot.Value3,s.Contact?station.Rate:0f,Kind.Flow);
                }
                else
                {
                    Label(Slot.Label1,"BOOM DOWN"); Label(Slot.Label2,"EXTENDED"); Label(Slot.Label3,"RECEIVER"); Label(Slot.Label4,"TRACK HOLD");
                    Number(Slot.Value1,station.Elevation,Kind.Angle); Number(Slot.Value2,station.Extension,Kind.Length);
                    if(live) Number(Slot.Value3,range,Kind.Distance); else Label(Slot.Value3,"NONE",int.MinValue+2);
                    Label(Slot.Value4,hold?"ON":"OFF",hold?4:5);
                }
                Label(Slot.FootLabel1,"GIVEN"); Number(Slot.FootValue1,station.Given,Kind.Weight); Label(Slot.FootLabel2,"LEFT"); Number(Slot.FootValue2,station.Givable,Kind.Weight);
                model.Text[(int)Slot.Hint]=hintTanker; model.GuideTone=Tone.Normal; string block=station.WantOut&&station.Sessions.Count==0?Director.ServiceBlock(station):null;
                if(block!=null) { model.GuideTone=Tone.Warn; Label(Slot.Guide,AarWords.NobodyComes(block,Director.HeightText,Director.SlowText(station.Spec),Director.FastText),Key(block[0]+block[1]*256,Kind.Bearing)+0x400000); }
                else Label(Slot.Guide,live?AarWords.HoldYours:null,live?-9:-10);
            }
            Show(hud);
        }

        // ---- texts: built again only when the shown figure changes ----
        internal enum Kind { Length, Distance, Closure, Flow, Weight, Bearing, Height, Speed, SignedSpeed, Percent, Angle, Step, Clock }
        static void SetMode(PanelMode mode) { if(model.Mode==mode) return; model.Mode=mode; Forget(); }
        static void Forget() { nextText=0f; model.Wipe(); for(int i=0;i<keys.Length;i++) keys[i]=int.MinValue; }
        static void Label(Slot slot,string text,int key=1) { if(keys[(int)slot]==key) return; keys[(int)slot]=key; model.Text[(int)slot]=text; }
        static void Set(Slot slot,int key,RefuelSession s,Func<RefuelSession,int,string> make) { if(keys[(int)slot]==key) return; keys[(int)slot]=key; model.Text[(int)slot]=make(s,key); }
        static void Number(Slot slot,float v,Kind kind) { int key=Key(v,kind); if(keys[(int)slot]==key) return; keys[(int)slot]=key; model.Text[(int)slot]=Format(v,kind); }
        internal static int Key(float v,Kind kind)
        {
            if(float.IsNaN(v)||float.IsInfinity(v)) return int.MinValue+1;
            float q=kind==Kind.Closure||kind==Kind.Length&&v<100f?10f:kind==Kind.Angle?2f:kind==Kind.Flow?1f:kind==Kind.Distance?v>10000f?.001f:v>1000f?.01f:1f:kind==Kind.Weight?v>=2999f?.01f:.2f:kind==Kind.Height?v>1000f||v<-1000f?.02f:.1f:kind==Kind.Speed||kind==Kind.SignedSpeed?1.8f:1f;
            int unit=PlayerSettings.unitSystem==PlayerSettings.UnitSystem.Metric?0:1;
            return Mathf.RoundToInt(Mathf.Clamp(v*q,-4e7f,4e7f))*2+unit;
        }
        internal static string Format(float v,Kind kind)
        {
            if(float.IsNaN(v)||float.IsInfinity(v)) return "--";
            bool metric=PlayerSettings.unitSystem==PlayerSettings.UnitSystem.Metric;
            switch(kind)
            {
                case Kind.Length: return v<0f?"--":v<100f?UnitConverter.DimensionReading(v):UnitConverter.DistanceReading(v);
                case Kind.Distance: return UnitConverter.DistanceReading(v);
                // The game's imperial climb rate is feet per minute, of no use for closing: knots with one decimal.
                case Kind.Closure: return metric?UnitConverter.ClimbRateReading(Mathf.Abs(v)<.05f?0f:v):(v*1.94384f).ToString("+0.0;-0.0;0.0",System.Globalization.CultureInfo.InvariantCulture)+"kt";
                case Kind.Flow: return UnitConverter.WeightReading(v)+"/s";
                case Kind.Weight: return UnitConverter.WeightReading(v);
                case Kind.Bearing: return (Mathf.RoundToInt(v)%360).ToString("000");
                case Kind.Height: return (v>0f?"+":"")+UnitConverter.AltitudeReading(Mathf.Round(v*.1f)*10f);
                case Kind.Speed: return UnitConverter.SpeedReading(v);
                case Kind.SignedSpeed: return (v>.3f?"+":"")+UnitConverter.SpeedReading(v);
                case Kind.Percent: return Mathf.RoundToInt(v)+"%";
                case Kind.Step: return metric?Mathf.RoundToInt(v)+"m":Mathf.RoundToInt(v*3.28084f)+"ft";
                case Kind.Clock: int sec=Mathf.Max(0,Mathf.RoundToInt(v)); return sec/60+":"+(sec%60).ToString("00");
                default: return Mathf.RoundToInt(v)+" DEG";
            }
        }
        internal static string NameOf(BoomStation station)=>station==null||!station.Tanker?"TANKER":Short(station.Tanker.unitName);
        /// <summary>Unit name without the pilot part, upper case, for a 14 letter place.</summary>
        internal static string Short(string name)
        {
            if(string.IsNullOrEmpty(name)) return "";
            int cut=name.IndexOfAny(cuts); if(cut>2) name=name.Substring(0,cut);
            name=name.Trim(); if(name.Length>14) name=name.Substring(0,14).Trim();
            return name.ToUpperInvariant();
        }
        static readonly char[] cuts={ '[','(','\n','<' };

        static void Show(FlightHud hud)
        {
            if(!panel||!panel.transform.parent) { panel=PanelWidget.Build(hud); if(!panel) return; Hints(); }
            shown=true; panel.Apply(model);
        }
        /// <summary>Key names, read again when the panel is built or the config changes.</summary>
        internal static void Hints()
        {
            keyRefuel=AarSettings.RefuelKey.ToString(); keyCamera=AarSettings.CameraKey.ToString(); keyHold=AarSettings.TrackHoldKey.ToString();
            hintJoin=keyRefuel+" CANCEL"; hintAgain=keyRefuel+" ASK AGAIN"; hintContact=keyRefuel+" BREAK OFF   "+keyCamera+" BOOM VIEW"; hintTanker=keyRefuel+" BOOM   "+keyCamera+" BOOM VIEW   "+keyHold+" TRACK HOLD";
        }
        static void Hide() { shown=false; if(panel) panel.Off(); if(marker) marker.Off(); if(guide) guide.Off(); }

        /// <summary>Mission end or plugin stop.</summary>
        public static void Clear()
        {
            if(panel) UnityEngine.Object.Destroy(panel.gameObject);
            if(marker) UnityEngine.Object.Destroy(marker.gameObject);
            if(guide) UnityEngine.Object.Destroy(guide.gameObject);
            panel=null; marker=null; guide=null; owner=null; last=null; shown=false; Forget();
        }

        // ---- look ----
        static TMP_FontAsset font;
        internal static TMP_FontAsset Font(FlightHud hud)
        {
            if(font) return font;
            // The readings of the stock HUD use Brass Mono Regular; the first text on the canvas is the fallback.
            var canvas=hud.GetComponentInParent<Canvas>(); var found=(canvas?canvas.transform.root:hud.transform).GetComponentsInChildren<TextMeshProUGUI>(true);
            foreach(var t in found) { if(!t.font) continue; if(t.font.name=="Brass Mono Regular") return font=t.font; if(!font&&t.font.name.StartsWith("Brass",StringComparison.Ordinal)) font=t.font; }
            if(!font) foreach(var t in found) if(t.font) { font=t.font; break; }
            return font?font:font=TMP_Settings.defaultFontAsset;
        }
        internal static Color ColorOf(Tone tone)
        {
            var theme=ThemeManager.Active!=null?ThemeManager.Active.ColorTheme:null;
            Color c;
            switch(tone)
            {
                case Tone.Back: return new Color(0f,.02f,.01f,.78f);
                case Tone.Warn: c=theme?theme.Warning:new Color(1f,.75f,0f); break;
                case Tone.Alert: c=theme?theme.Alert:Color.red; break;
                default: c=theme?theme.AllClear:Color.green; break;
            }
            c.a=tone==Tone.Dim?.72f:1f;
            return c;
        }
        /// <summary>Player's HUD text size over the game's default (40), times the own setting.</summary>
        internal static float Scale=>Mathf.Clamp(PlayerSettings.hudTextSize/40f,.6f,1.6f)*AarSettings.HudScale;

        internal static RectTransform Node(string name,Transform parent)
        {
            var go=new GameObject(name,typeof(RectTransform)); go.layer=parent.gameObject.layer;
            var t=(RectTransform)go.transform; t.SetParent(parent,false); t.anchorMin=t.anchorMax=t.pivot=new Vector2(.5f,.5f); t.sizeDelta=new Vector2(10f,10f); t.localScale=Vector3.one;
            return t;
        }
        internal static TextMeshProUGUI Text(string name,Transform parent,TextSpot spot,TMP_FontAsset face)
        {
            var t=Node(name,parent);
            var label=t.gameObject.AddComponent<TextMeshProUGUI>();
            label.font=face; label.richText=false; label.raycastTarget=false; label.textWrappingMode=TextWrappingModes.NoWrap; label.overflowMode=TextOverflowModes.Overflow; label.text="";
            Seat(label,spot); return label;
        }
        internal static void Seat(TextMeshProUGUI label,TextSpot spot)
        {
            var t=label.rectTransform; t.pivot=new Vector2(spot.Align<0?0f:spot.Align>0?1f:.5f,.5f); t.sizeDelta=new Vector2(300f,spot.Size*1.3f); t.anchoredPosition=new Vector2(spot.X,spot.Y); label.fontSize=spot.Size;
            label.alignment=spot.Align<0?TextAlignmentOptions.MidlineLeft:spot.Align>0?TextAlignmentOptions.MidlineRight:TextAlignmentOptions.Midline;
        }
        internal static LineSheet Sheet(Transform parent)
        {
            var t=Node("lines",parent); var sheet=t.gameObject.AddComponent<LineSheet>(); sheet.raycastTarget=false; return sheet;
        }
    }

    /// <summary>One mesh for all lines of a widget. Rebuilt only after SetVerticesDirty.</summary>
    internal sealed class LineSheet : MaskableGraphic
    {
        internal Action<LinePen> Paint;
        readonly Pen pen=new Pen();
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear(); if(Paint==null) return;
            pen.Mesh=mesh; for(int i=0;i<pen.Colors.Length;i++) pen.Colors[i]=AarHud.ColorOf((Tone)i);
            try { Paint(pen); } catch(Exception e) { AarLog.Once("line sheet",e); }
            pen.Mesh=null;
        }
        sealed class Pen : LinePen
        {
            internal VertexHelper Mesh; internal readonly Color32[] Colors=new Color32[5];
            const float Soft=.7f;                              // faded rim: overlay canvases get no anti-aliasing
            void Corner(float x,float y,Color32 c) => Mesh.AddVert(new Vector3(x,y),c,Vector4.zero);
            public override void Line(float x0,float y0,float x1,float y1,float width,Tone tone)
            {
                float dx=x1-x0,dy=y1-y0,l=Mathf.Sqrt(dx*dx+dy*dy); if(!(l>.001f)) return;
                dx/=l; dy/=l; float h=width*.5f; Color32 c=Colors[(int)tone],n=c; n.a=0;
                x0-=dx*h; y0-=dy*h; x1+=dx*h; y1+=dy*h;       // square ends close the corners of rectangles
                int i=Mesh.currentVertCount; float a=Mathf.Max(h-Soft*.5f,.1f),b=h+Soft*.5f;
                Corner(x0-dy*b,y0+dx*b,n); Corner(x1-dy*b,y1+dx*b,n); Corner(x0-dy*a,y0+dx*a,c); Corner(x1-dy*a,y1+dx*a,c);
                Corner(x0+dy*a,y0-dx*a,c); Corner(x1+dy*a,y1-dx*a,c); Corner(x0+dy*b,y0-dx*b,n); Corner(x1+dy*b,y1-dx*b,n);
                for(int k=0;k<6;k+=2) { Mesh.AddTriangle(i+k,i+k+1,i+k+3); Mesh.AddTriangle(i+k,i+k+3,i+k+2); }
            }
            public override void Quad(float x0,float y0,float x1,float y1,Tone tone)
            {
                Color32 c=Colors[(int)tone]; int i=Mesh.currentVertCount;
                Corner(x0,y0,c); Corner(x0,y1,c); Corner(x1,y1,c); Corner(x1,y0,c); Mesh.AddTriangle(i,i+1,i+2); Mesh.AddTriangle(i,i+2,i+3);
            }
            public override void Triangle(float x0,float y0,float x1,float y1,float x2,float y2,Tone tone)
            {
                Color32 c=Colors[(int)tone]; int i=Mesh.currentVertCount;
                Corner(x0,y0,c); Corner(x1,y1,c); Corner(x2,y2,c); Mesh.AddTriangle(i,i+1,i+2);
            }
        }
    }

    internal sealed class PanelWidget : MonoBehaviour
    {
        PanelModel model; LineSheet sheet; readonly TextMeshProUGUI[] labels=new TextMeshProUGUI[(int)Slot.Count]; readonly Tone[] tones=new Tone[(int)Slot.Count];
        PanelMode mode; float side,height,along,dial,extension,fuel,steer,scale=-1f,width=-1f; Vector2 shift; int lights; Tone word; bool off;
        ColorTheme theme;

        internal static PanelWidget Build(FlightHud hud)
        {
            var face=AarHud.Font(hud); if(!face) return null;
            var root=AarHud.Node("AerialRefuel cues",hud.HMDCenter); var w=root.gameObject.AddComponent<PanelWidget>();
            w.sheet=AarHud.Sheet(root); w.sheet.Paint=p=>{ if(w.model!=null) CuePanel.Draw(p,w.model); };
            for(int i=0;i<w.labels.Length;i++) w.labels[i]=AarHud.Text(((Slot)i).ToString(),root,CuePanel.Spot(PanelMode.Scales,(Slot)i),face);
            w.mode=(PanelMode)(-1);
            return w;
        }
        internal void Off() { if(off) return; off=true; gameObject.SetActive(false); }
        internal void Apply(PanelModel m)
        {
            bool all=false;
            float lead=float.IsNaN(m.Steer)?999f:m.Steer; bool strip=!string.IsNullOrEmpty(m.Text[(int)Slot.Guide]);
            if(off||model==null) { off=false; model=m; gameObject.SetActive(true); all=true; }
            float s=AarHud.Scale,half=((RectTransform)transform.parent).rect.width*.5f;
            var canvas=sheet.canvas; if(canvas) half=((RectTransform)canvas.rootCanvas.transform).rect.width*.5f;
            var moved=new Vector2(AarSettings.HudX,AarSettings.HudY); if(s!=scale||half!=width||moved!=shift)
            {
                scale=s; width=half; shift=moved; transform.localScale=new Vector3(s,s,1f);
                ((RectTransform)transform).anchoredPosition=CuePanel.Middle(half,s,AarSettings.HudX,AarSettings.HudY);
            }
            var now=ThemeManager.Active!=null?ThemeManager.Active.ColorTheme:null; if(!ReferenceEquals(now,theme)) { theme=now; all=true; }
            if(mode!=m.Mode)
            {
                mode=m.Mode; all=true;
                for(int i=0;i<labels.Length;i++) AarHud.Seat(labels[i],CuePanel.Spot(mode,(Slot)i));
            }
            bool blink=m.Flash&&(Time.unscaledTime*3f)%1f>.6f;
            int state=(m.GoRight+1)|(m.GoUp+1)<<2|(m.GoForward+1)<<4|(m.Climb+1)<<6|(m.Contact?256:0)|(m.Flash?512:0)|(strip?1024:0);
            if(all||state!=lights||word!=m.WordTone||Far(side,m.Side)||Far(height,m.Height)||Far(along,m.Along)||dial!=m.Dial||extension!=m.Extension||fuel!=m.Fuel||steer!=lead)
            {
                lights=state; word=m.WordTone; side=m.Side; height=m.Height; along=m.Along; dial=m.Dial; extension=m.Extension; fuel=m.Fuel; steer=lead; sheet.SetVerticesDirty();
            }
            for(int i=0;i<labels.Length;i++)
            {
                var slot=(Slot)i; string text=m.Text[i]??Fixed(slot,mode); var label=labels[i];
                if(slot==Slot.Word) { bool on=!blink; if(label.enabled!=on) label.enabled=on; }
                if(!ReferenceEquals(label.text,text)&&label.text!=text) label.text=text;
                var tone=CuePanel.ToneOf(m,slot); if(all||tones[i]!=tone) { tones[i]=tone; label.color=AarHud.ColorOf(tone); }
            }
        }
        static bool Far(float a,float b)=>a-b>.004f||b-a>.004f;       // about a fifth of a pixel
        internal static string Fixed(Slot slot,PanelMode mode)
        {
            if(mode!=PanelMode.Scales) return "";
            switch(slot) { case Slot.Up: return "UP"; case Slot.Down: return "DN"; case Slot.Forward: return "FWD"; case Slot.Aft: return "AFT"; case Slot.Left: return "L"; case Slot.Right: return "R"; default: return ""; }
        }
    }

    /// <summary>Gates and frame over the whole canvas, drawn again every frame while they are up (at most 60 lines).</summary>
    internal sealed class GuideWidget : MonoBehaviour
    {
        LineSheet sheet; TextMeshProUGUI label; GuideModel model; bool off;
        internal static GuideWidget Build(FlightHud hud)
        {
            var face=AarHud.Font(hud); if(!face) return null;
            var root=AarHud.Node("AerialRefuel way in",hud.HMDCenter); root.SetAsFirstSibling(); var w=root.gameObject.AddComponent<GuideWidget>();
            w.sheet=AarHud.Sheet(root); w.sheet.Paint=p=>{ if(w.model!=null) PathGuide.Draw(p,w.model); };
            w.label=AarHud.Text("order",root,new TextSpot(0f,0f,PathGuide.LabelSize,0),face); return w;
        }
        internal void Off() { if(off) return; off=true; gameObject.SetActive(false); }
        internal void Apply(GuideModel m,string order,bool near)
        {
            if(off) { off=false; gameObject.SetActive(true); }
            var canvas=sheet.canvas; if(!canvas) return; var root=(RectTransform)canvas.rootCanvas.transform; m.Half=root.rect.size*.5f; m.Letters=near&&order!=null?order.Length:0; model=m;
            transform.position=root.TransformPoint(root.rect.center); transform.rotation=root.rotation; sheet.SetVerticesDirty();
            bool on=near&&!string.IsNullOrEmpty(order)&&PathGuide.Label(m,out var at); if(label.enabled!=on) label.enabled=on; if(!on) return;
            PathGuide.Label(m,out at); label.rectTransform.anchoredPosition=at; if(!ReferenceEquals(label.text,order)&&label.text!=order) label.text=order; var c=AarHud.ColorOf(AarWords.ToneOf(m.Order)); if(label.color!=c) label.color=c;
        }
    }

    /// <summary>Tanker marker: corner brackets on the aircraft, an arrow at the edge of the screen when it is out of view.</summary>
    internal sealed class MarkerWidget : MonoBehaviour
    {
        LineSheet sheet; TextMeshProUGUI label; bool edge,off; float nextText; int key=int.MinValue; RectTransform arrow;
        internal static MarkerWidget Build(FlightHud hud)
        {
            var face=AarHud.Font(hud); if(!face) return null;
            var root=AarHud.Node("AerialRefuel marker",hud.HMDCenter); root.SetAsFirstSibling(); var w=root.gameObject.AddComponent<MarkerWidget>();
            w.arrow=AarHud.Node("arrow",root); w.sheet=AarHud.Sheet(w.arrow); w.sheet.Paint=w.Paint;
            w.label=AarHud.Text("distance",root,MarkerShape.Label,face); w.label.color=AarHud.ColorOf(Tone.Normal);
            return w;
        }
        internal void Off() { if(off) return; off=true; gameObject.SetActive(false); }
        internal void Track(Vector3 world,float distance,float now)
        {
            if(off) { off=false; gameObject.SetActive(true); }
            var cam=SceneSingleton<CameraStateManager>.i; if(!cam||!cam.mainCamera) { Off(); return; }
            var canvas=sheet.canvas; if(!canvas) return; var root=(RectTransform)canvas.rootCanvas.transform; var eye=cam.mainCamera; float s=AarHud.Scale;
            bool outside=MarkerShape.Pin(eye.transform.InverseTransformPoint(world),eye.fieldOfView,root.rect.size*.5f,s,out var place,out float angle);
            transform.position=root.TransformPoint(root.rect.center+place); transform.localScale=new Vector3(s,s,1f);
            if(outside!=edge) { edge=outside; sheet.SetVerticesDirty(); }
            arrow.localRotation=outside?Quaternion.Euler(0f,0f,angle):Quaternion.identity;
            if(now<nextText) return; nextText=now+.2f;
            int k=AarHud.Key(distance,AarHud.Kind.Distance); if(k==key) return; key=k; label.text="TANKER "+UnitConverter.DistanceReading(distance);
        }
        void Paint(LinePen p)=>MarkerShape.Draw(p,edge);
    }
}
