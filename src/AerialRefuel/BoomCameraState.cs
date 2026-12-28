using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AerialRefuel
{
    /// <summary>View of the boom operator, for the tanker pilot and for the receiver pilot. The player keeps flying, as in the game's outside views.
    /// The camera is never a child of an aircraft: the tanker may be destroyed while we look through it.</summary>
    public sealed class BoomCameraState : CameraBaseState
    {
        const float MaxRange=3000f,WideFov=52f,NearFov=34f;
        static readonly BoomCameraState state=new BoomCameraState();
        static readonly OperatorModel model=new OperatorModel();
        static OperatorWidget overlay;
        BoomStation station; Aircraft own; Vector2 pan; Vector3 look; float fov,zoom,nextText; bool running;

        public static bool Active { get { var cam=SceneSingleton<CameraStateManager>.i; return cam&&ReferenceEquals(cam.currentState,state); } }

        /// <summary>On from any view of the own aircraft, off back to the cockpit.</summary>
        public static void Toggle(Aircraft aircraft)
        {
            var cam=SceneSingleton<CameraStateManager>.i; if(!cam||!aircraft) return;
            if(ReferenceEquals(cam.currentState,state)) { Return(cam); return; }
            var station=Tankers.Station(aircraft); bool tanker=station!=null;
            if(!tanker) { var s=Tankers.SessionOf(aircraft); station=s!=null?s.Station:null; }
            if(station==null||!station.Tanker) { AarText.Show(aircraft,"Boom camera: ask a tanker first ("+AarSettings.RefuelKey+")"); return; }
            if(!station.BoomAlive) { AarText.Show(aircraft,"Boom camera: the boom is lost"); return; }
            if(!tanker&&(station.Tanker.transform.position-aircraft.transform.position).sqrMagnitude>MaxRange*MaxRange) { AarText.Show(aircraft,"Boom camera works within "+UnitConverter.DistanceReading(MaxRange)+" of the tanker"); return; }
            if(cam.followingUnit!=aircraft) return;                 // the player looks at something else
            state.station=station; state.own=aircraft; cam.SwitchState(state);
        }
        /// <summary>Leaves the view if it is on.</summary>
        public static void Close()
        {
            var cam=SceneSingleton<CameraStateManager>.i; if(cam&&ReferenceEquals(cam.currentState,state)) Return(cam);
            state.Drop(); if(overlay) UnityEngine.Object.Destroy(overlay.gameObject); overlay=null;
        }
        static void Return(CameraStateManager cam)
        {
            var unit=cam.followingUnit; var a=unit as Aircraft;
            bool dead=!unit||a&&(a.pilots==null||a.pilots.Length==0||!a.pilots[0]||a.pilots[0].dead);
            if(dead) { cam.SwitchState(cam.freeState); return; }
            if(a&&!a.HasEjected()&&unit.cockpitViewPoint) { cam.SwitchState(cam.cockpitState); return; }
            if(unit.rb) cam.SwitchState(cam.orbitState); else cam.SwitchState(cam.freeState);
        }

        public override void EnterState(CameraStateManager cam)
        {
            // Pose of the mount at once: the first picture must not show the old place.
            cam.cameraPivot.SetParent(Datum.origin); cam.transform.SetParent(cam.cameraPivot); cam.transform.localPosition=Vector3.zero; cam.transform.localRotation=Quaternion.identity;
            cam.mainCamera.nearClipPlane=.4f; cam.cockpitCamRender.enabled=false; CameraStateManager.cameraMode=CameraMode.free;
            FlightHud.EnableCanvas(enable: false);
            pan=Vector2.zero; look=Vector3.zero; zoom=0f; fov=0f; nextText=0f; running=true;
            try { Aim(cam,0f); } catch(Exception e) { AarLog.Once("boom camera",e); }
        }
        // Called twice by SetFollowingUnit: only undo what is ours.
        public override void LeaveState(CameraStateManager cam)
        {
            if(running) { cam.cameraPivot.SetParent(null); cam.cameraVelocity=Vector3.zero; cam.SetDesiredFoV(PlayerSettings.defaultExternalFoV,PlayerSettings.defaultExternalFoV); }
            Drop();
        }
        /// <summary>Short press of the view key: CameraStateManager reads it and asks the current view for the next one.</summary>
        public override void ChangeState(CameraStateManager cam)=>Return(cam);
        void Drop() { running=false; station=null; own=null; if(overlay) overlay.Off(); }
        public override void FixedUpdateState(CameraStateManager cam) { }

        public override void UpdateState(CameraStateManager cam)
        {
            try
            {
                if(!running||station==null||!station.Tanker||station.Tanker.disabled||!station.BoomAlive||!own||own.disabled||cam.followingUnit!=own) { Return(cam); return; }
                if(GameManager.flightControlsEnabled)
                {
                    if(!DynamicMap.mapMaximized&&!Cursor.visible&&!RadialMenuMain.IsInUse())
                    {
                        float step=60f*PlayerSettings.viewSensitivity*Time.unscaledDeltaTime;
                        if(!PlayerSettings.virtualJoystickEnabled||StockInput.Button("Free Look")) { pan.x+=StockInput.Axis("Pan View")*step; pan.y+=StockInput.Axis("Tilt View")*step*(PlayerSettings.viewInvertPitch?-1f:1f); }
                        pan.x=Mathf.Clamp(pan.x,-35f,35f); pan.y=Mathf.Clamp(pan.y,-25f,25f);
                        zoom=Mathf.Clamp(zoom-5f*StockInput.Axis("Zoom View"),-20f,20f);
                        if(StockInput.ButtonDown("Center")) { pan=Vector2.zero; zoom=0f; }
                    }
                }
                Aim(cam,Time.unscaledDeltaTime);
            }
            catch(Exception e)
            {
                AarLog.Once("boom camera",e);
                if(ReferenceEquals(cam.currentState,this)) { if(cam.followingUnit is Aircraft a&&a&&a.pilots[0]&&!a.pilots[0].dead) cam.SwitchState(cam.cockpitState); else cam.SwitchState(cam.freeState); }
            }
        }

        // Looks at the contact point; a receiver near it draws the view and the zoom, all smoothed in the tanker frame.
        void Aim(CameraStateManager cam,float dt)
        {
            var root=station.Tanker.transform; var spec=station.Spec;
            var mount=station.Visual!=null?station.Visual.Camera:null;
            var eye=mount?root.InverseTransformPoint(mount.position):spec.Pivot+new Vector3(0f,-1.35f,.7f);
            var session=station.Session; bool live=session!=null&&session.Alive&&session.Measured; float range=live?session.Error.magnitude:1000f;
            var target=station.ContactPoint; if(live) target+=session.Error*Mathf.Clamp01((90f-range)/40f)*.6f;
            var want=(target-eye).normalized; look=look==Vector3.zero||dt<=0f?want:Vector3.Slerp(look,want,1f-Mathf.Exp(-dt*2f));
            var face=root.rotation*Quaternion.LookRotation(look,Vector3.up)*Quaternion.Euler(pan.y,pan.x,0f);
            cam.cameraPivot.SetPositionAndRotation(root.TransformPoint(eye),face); cam.transform.localPosition=Vector3.zero; cam.transform.localRotation=Quaternion.identity;
            float aim=Mathf.Clamp(Mathf.Lerp(NearFov,WideFov,Mathf.InverseLerp(6f,40f,range))+zoom,12f,75f);
            fov=fov<=0f||dt<=0f?aim:Mathf.Lerp(fov,aim,1f-Mathf.Exp(-dt*1.5f)); cam.mainCamera.fieldOfView=fov;
            var body=station.Tanker.rb; cam.cameraVelocity=body?body.linearVelocity*Time.timeScale:Vector3.zero; cam.windNoiseExternal.volume*=.35f;
        }

        // ---- overlay, after the boom is drawn ----
        /// <summary>Called by AarHud.Tick.</summary>
        internal static void DrawOverlay()
        {
            var cam=SceneSingleton<CameraStateManager>.i;
            if(!cam||!ReferenceEquals(cam.currentState,state)||state.station==null||!state.station.Tanker||GameplayUI.GameIsPaused||DynamicMap.mapMaximized||PlayerSettings.cinematicMode) { if(overlay) overlay.Off(); return; }
            if(!overlay) { overlay=OperatorWidget.Build(); if(!overlay) return; }
            state.Fill(cam.mainCamera,overlay.Size); overlay.Apply(model);
        }
        void Fill(Camera eye,Vector2 size)
        {
            var root=station.Tanker.transform; var spec=station.Spec; var m=model; m.Half=size.x*.5f; var s=station.Session; bool live=s!=null&&s.Alive&&s.Measured;
            var hard=BoomMath.Hard(spec); var box=BoomMath.Capture(spec,AarSettings.BoxScale); float reach=spec.Retracted+Mathf.Max(spec.TrailExtension,station.Extension);
            bool seen=true;
            for(int i=0;i<m.Hard.Length;i++) { seen&=Project(eye,root,spec.Pivot+OperatorView.Rim(hard,i)*reach,size,out m.Hard[i]); seen&=Project(eye,root,spec.Pivot+OperatorView.Rim(box,i)*reach,size,out m.Capture[i]); }
            m.FrameSeen=seen; m.NominalSeen=Project(eye,root,station.ContactPoint,size,out m.Nominal);
            m.TargetSeen=false; if(live&&s.Error.sqrMagnitude<400f*400f) m.TargetSeen=Project(eye,root,station.ContactPoint+s.Error,size,out m.Target);
            var cue=live?s.Cue:default; m.Contact=station.State==BoomState.Contact; m.Flash=cue.Flash; m.Travel=spec.Travel; m.Extension=station.Extension;
            m.MinExtension=hard.MinExtension; m.MaxExtension=hard.MaxExtension; m.CaptureMin=box.MinExtension; m.CaptureMax=box.MaxExtension;
            m.Text[(int)OperatorSlot.Word]=AarWords.Boom(station.State,s!=null?s.Ended:EndReason.None,out m.WordTone);
            if(Time.unscaledTime<nextText) return; nextText=Time.unscaledTime+.2f;
            m.Text[(int)OperatorSlot.Title]="BOOM CAMERA"; m.Text[(int)OperatorSlot.ExtensionLabel]="TELESCOPE"; m.Text[(int)OperatorSlot.Hint]=AarSettings.CameraKey+" COCKPIT";
            m.Text[(int)OperatorSlot.Name]=live&&s.Receiver?AarHud.Short(s.Receiver.unitName):"NO RECEIVER";
            m.Text[(int)OperatorSlot.Elevation]="DOWN  "+Mathf.RoundToInt(station.Elevation)+" DEG";
            int side=Mathf.RoundToInt(station.Azimuth); m.Text[(int)OperatorSlot.Azimuth]="SIDE  "+(side==0?"0":side>0?side+" R":-side+" L");
            float range=live?(cue.Valid?cue.Range:s.Error.magnitude):-1f;
            m.Text[(int)OperatorSlot.Range]="RANGE "+AarHud.Format(range,range>=100f?AarHud.Kind.Distance:AarHud.Kind.Length);
            m.Text[(int)OperatorSlot.Closure]="CLOSE "+AarHud.Format(live?cue.Closure:float.NaN,AarHud.Kind.Closure);
            m.Text[(int)OperatorSlot.Fuel]="GIVEN "+UnitConverter.WeightReading(station.Given);
            m.Text[(int)OperatorSlot.Extension]=UnitConverter.DimensionReading(station.Extension);
        }
        static bool Project(Camera eye,Transform root,Vector3 local,Vector2 size,out Vector2 place)
        {
            var v=eye.WorldToViewportPoint(root.TransformPoint(local)); place=new Vector2((v.x-.5f)*size.x,(v.y-.5f)*size.y); return v.z>.3f;
        }
    }

    internal sealed class OperatorWidget : MonoBehaviour
    {
        LineSheet sheet; readonly TextMeshProUGUI[] labels=new TextMeshProUGUI[(int)OperatorSlot.Count]; readonly Tone[] tones=new Tone[(int)OperatorSlot.Count]; OperatorModel model; bool off,fresh;
        RectTransform area;
        internal Vector2 Size=>area.rect.size;
        internal static OperatorWidget Build()
        {
            var hud=SceneSingleton<FlightHud>.i; if(!hud) return null; var face=AarHud.Font(hud); if(!face) return null;
            // The HUD canvas is off in outside views: own canvas with the same scaling, below the menus (order 10).
            var go=new GameObject("AerialRefuel boom camera",typeof(Canvas),typeof(CanvasScaler)); var canvas=go.GetComponent<Canvas>(); canvas.renderMode=RenderMode.ScreenSpaceOverlay; canvas.sortingOrder=0;
            canvas.additionalShaderChannels=AdditionalCanvasShaderChannels.TexCoord1|AdditionalCanvasShaderChannels.Normal|AdditionalCanvasShaderChannels.Tangent;
            var scaler=go.GetComponent<CanvasScaler>(); scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.referenceResolution=new Vector2(1920f,1080f); scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.MatchWidthOrHeight; scaler.matchWidthOrHeight=1f;
            var w=go.AddComponent<OperatorWidget>(); w.area=(RectTransform)go.transform; w.sheet=AarHud.Sheet(go.transform); w.sheet.Paint=p=>{ if(w.model!=null) OperatorView.Draw(p,w.model); };
            for(int i=0;i<w.labels.Length;i++) w.labels[i]=AarHud.Text(((OperatorSlot)i).ToString(),go.transform,new TextSpot(0f,0f,16f,0),face);
            w.fresh=true; return w;
        }
        float half=-1f;
        void Seat()
        {
            var spots=OperatorView.Spots(half);
            for(int i=0;i<labels.Length;i++) AarHud.Seat(labels[i],spots[i]);
        }
        internal void Off() { if(off) return; off=true; gameObject.SetActive(false); }
        internal void Apply(OperatorModel m)
        {
            model=m; if(off) { off=false; gameObject.SetActive(true); }
            if(m.Half!=half) { half=m.Half; Seat(); }
            sheet.SetVerticesDirty();                               // the frame moves with the picture
            for(int i=0;i<labels.Length;i++)
            {
                string text=m.Text[i]??""; var label=labels[i]; if(!ReferenceEquals(label.text,text)&&label.text!=text) label.text=text;
                var tone=OperatorView.ToneOf(m,(OperatorSlot)i); if(fresh||tones[i]!=tone) { tones[i]=tone; label.color=AarHud.ColorOf(tone); }
            }
            fresh=false;
        }
    }
}
