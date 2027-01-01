using System;
using HarmonyLib;
using UnityEngine;

namespace YF23
{
    /// <summary>
    /// Camera picture of the centre display. While the game's own targeting or landing camera runs, its picture is shown
    /// with its target boxes. Otherwise a small camera under the nose looks ahead and a little down.
    /// Displays.cs owns the faces and asks for a picture only while the centre display shows one.
    /// </summary>
    public sealed class VideoDisplay : MonoBehaviour
    {
        // Aircraft frame, metres. The keel under s 1.6 lies .365 m below the datum line: the eye of the camera is 5 cm lower, so no skin stands
        // in the picture.
        static readonly Vector3 Turret=new Vector3(0,-.42f,Rig.Datum-1.64f),Aft=new Vector3(0,-.6f,-8f);   // Aft: from the nose the own hull hides what is astern
        const float Droop=8f,Wide=InstrumentPanel.WideField,Narrow=14f;   // degrees
        const float FeedBeat=.015f;                   // seconds between two pictures. The own camera draws the scene once more, the native feed is only copied
        static float OwnBeat=>Time.smoothDeltaTime<.019f?.015f:.03f; // with every frame while the game runs smoothly, else every second one
        public MeshRenderer screen;                                 // the camera face, read by the in-game check
        public TargetCam optics;
        public UnitPart nose;
        public bool native;
        internal bool narrow;                                       // field of view of the own camera
        public int frames;
        Aircraft aircraft;
        Displays glass;
        Camera feed,standby;
        RenderTexture picture,window,composite,source;              // source = picture shown now
        float next;
        bool ready,fresh,alive,whole;                               // alive: somebody looks and the nose is whole
        internal RenderTexture Composite=>composite && fresh?composite:null;

        internal static void Install(Aircraft a,MeshRenderer screen)
        {
            var optics=a.GetComponentInChildren<TargetCam>(true);
            if(!screen || !optics)throw new InvalidOperationException("YF23: missing camera face or native camera");
            var view=a.gameObject.AddComponent<VideoDisplay>();
            view.optics=optics;view.screen=screen;
            // Awake still registers the game's start-client callback. Its player-required Update must not run before ownership.
            optics.enabled=false;
            view.nose=optics.GetComponentInParent<UnitPart>(true);
            // The donor mounts do not fit this nose.
            void Seat(string field,Vector3 at,Quaternion look)=>
                Fields.Get<Transform>(optics,field).SetPositionAndRotation(a.transform.TransformPoint(at),a.transform.rotation*look);
            Seat("camMountForward",Turret,Quaternion.identity);
            Seat("camMountRear",Aft,Quaternion.Euler(0,180,0));
            Seat("camMountLanding",Turret,Quaternion.Euler(Droop,0,0));
            Fields.Set(optics,"landingCamFoV",56f);
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            glass=GetComponent<Displays>();
        }

        void LateUpdate()
        {
            if(!ready && optics && aircraft.Player && aircraft.Player.IsLocalPlayer &&
                GameManager.GetLocalAircraft(out var current) && current==aircraft)
            {
                // Some spawn paths give authority after the client callback. Initialize once on the owning client.
                if(!aircraft.targetCam && !Fields.Get<Camera>(optics,"cam"))optics.Initialize();
                ready=aircraft.targetCam;
            }
            // Known at all times: the centre display turns to the picture by itself when the game starts its camera.
            if(ready && !feed && aircraft.targetCam)feed=Fields.Get<Camera>(aircraft.targetCam,"cam");
            whole=nose && !nose.IsDetached() && nose.hitPoints>0;
            native=whole && feed && feed.isActiveAndEnabled && feed.targetTexture && feed.targetTexture.IsCreated();
            if(!glass || !glass.WantsVideo || !whole)
            {
                fresh=alive=false;
                if(composite && (!glass || !glass.Seated))Release();
                return;
            }
            alive=true;
            if(native)Quiet();
            if(Time.unscaledTime<next || !Camera.main)return;
            next=Time.unscaledTime+(native?FeedBeat:OwnBeat);
            if(!native)Shoot();
            glass.Recompose();
        }

        // This picture is a second drawing of the whole scene, a few hundred lines high: no shadows and the models of a more distant view.
        // The switch belongs to URP, which this project does not reference, so it is set by name.
        const float Coarse=.35f;
        static void Plain(Camera eye)
        {
            var kind=AccessTools.TypeByName("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData");
            if(kind==null)return;
            var data=eye.GetComponent(kind);
            if(!data)data=eye.gameObject.AddComponent(kind);
            AccessTools.Property(kind,"renderShadows")?.SetValue(data,false);
        }
        const int HeadUpLayer=1<<9;                                 // the solid head-up display hangs in front of the pilot, not of the camera
        void Shoot()
        {
            Prepare();
            infrared=Dark() && Thermal();
            var eye=infrared?thermal:standby;
            eye.CopyFrom(Camera.main);
            eye.cullingMask&=~HeadUpLayer;
            eye.enabled=false;
            eye.rect=new Rect(0,0,1,1);
            eye.targetTexture=picture;
            eye.aspect=(float)InstrumentPanel.ViewW/InstrumentPanel.ViewH;
            eye.fieldOfView=narrow?Narrow:Wide;
            eye.nearClipPlane=.25f;
            eye.stereoTargetEye=StereoTargetEyeMask.None;
            eye.useOcclusionCulling=false;
            eye.transform.SetPositionAndRotation(transform.TransformPoint(Turret),transform.rotation*Quaternion.Euler(Droop,0,0));
            eye.ResetWorldToCameraMatrix();
            eye.ResetProjectionMatrix();
            eye.ResetCullingMatrix();
            var old=RenderTexture.active;
            bool fog=RenderSettings.fog;
            // The game's own infrared picture has no fog. Its grading lies on a layer of its own and is on for this picture only.
            float detail=QualitySettings.lodBias;
            try{if(infrared){RenderSettings.fog=false;grading.enabled=true;}QualitySettings.lodBias=detail*Coarse;eye.Render();}
            finally{QualitySettings.lodBias=detail;if(infrared){grading.enabled=false;RenderSettings.fog=fog;}RenderTexture.active=old;}
            frames++;
        }

        // ---- infrared picture of the own camera ----
        // A second copy of the game's targeting camera (GameAssets.targetCam) with its grey grading, set as TargetCam.UpdateExposure sets it.
        // The grading types belong to URP, which this project does not reference, so its two numbers are written by name.
        Camera thermal;
        Behaviour grading;
        UnityEngine.Object[] graded;                                // private profile of the copy
        object exposure;
        System.Reflection.PropertyInfo exposureValue;
        float nextExposure;
        bool infrared;                                              // the picture shown now is an infrared one
        static bool noThermal;                                      // the copy could not be made: the sensor stays a daylight camera and says so
        /// <summary>Same hours and same player setting as the game's targeting camera.</summary>
        static bool Dark()
        {
            float hour=Mathf.Repeat(NetworkSceneSingleton<LevelInfo>.i.timeOfDay,24);
            return hour<6 || hour>18 || PlayerSettings.tacScreenIR;
        }
        bool Thermal()
        {
            if(noThermal)return false;
            GameObject rig=null;
            try
            {
                if(!thermal)
                {
                    rig=Instantiate(GameAssets.i.targetCam);
                    var eyes=rig.GetComponentsInChildren<Camera>(true);
                    foreach(var c in eyes)c.enabled=false;          // the second one draws the game's symbols and stays off
                    rig.name="YF23 nose camera infrared";rig.hideFlags=HideFlags.HideAndDontSave;
                    Behaviour volume=null;
                    foreach(var b in rig.GetComponentsInChildren<MonoBehaviour>(true))if(b && b.GetType().Name=="Volume")volume=b;
                    if(!volume)throw new MissingComponentException("Volume");
                    volume.enabled=false;
                    var profile=(UnityEngine.Object)AccessTools.Property(volume.GetType(),"profile").GetValue(volume);
                    UnityEngine.Object colours=null;
                    foreach(UnityEngine.Object part in (System.Collections.IEnumerable)AccessTools.Field(profile.GetType(),"components").GetValue(profile))
                        if(part && part.GetType().Name=="ColorAdjustments")colours=part;
                    if(!colours)throw new MissingComponentException("ColorAdjustments");
                    object Setting(string name)=>AccessTools.Field(colours.GetType(),name).GetValue(colours);
                    void Write(string name,float value){var s=Setting(name);AccessTools.Property(s.GetType(),"overrideState").SetValue(s,true);AccessTools.Property(s.GetType(),"value").SetValue(s,value);}
                    Write("saturation",-100f);Write("contrast",1f);Write("postExposure",0f);
                    exposure=Setting("postExposure");exposureValue=AccessTools.Property(exposure.GetType(),"value");
                    graded=new[]{colours,profile};grading=volume;nextExposure=0;
                    thermal=eyes[0];Plain(thermal);
                }
                if(Time.unscaledTime>=nextExposure)
                {
                    nextExposure=Time.unscaledTime+1;
                    exposureValue.SetValue(exposure,Mathf.Lerp(3f,-.5f,Mathf.InverseLerp(.02f,.4f,NetworkSceneSingleton<LevelInfo>.i.GetAmbientLight())));
                }
                return true;
            }
            catch(Exception e)
            {
                noThermal=true;
                Log.Warn("The nose camera has no infrared picture at night: "+e.GetType().Name+", "+e.Message);
                if(rig)Destroy(rig);else if(thermal)Destroy(thermal.transform.root.gameObject);
                thermal=null;grading=null;
                return false;
            }
        }

        // The page writes range, bearing, height and mode in its own type beside the picture. The small text blocks that the game lays
        // over this aircraft's own feed are made invisible; the boxes on the targets, the gun cross and the aiming box stay.
        static readonly AccessTools.FieldRef<TargetCam,GameObject>
            TargetSheet=AccessTools.FieldRefAccess<TargetCam,GameObject>("canvasObjectTarget"),LandingSheet=AccessTools.FieldRefAccess<TargetCam,GameObject>("canvasObjectLanding");
        static readonly AccessTools.FieldRef<TargetCam,TargetCam.CamMode> Mode=AccessTools.FieldRefAccess<TargetCam,TargetCam.CamMode>("currentMode");
        GameObject quietTarget,quietLanding;
        void Quiet()
        {
            var cam=aircraft.targetCam;
            if(!cam)return;
            Clean(TargetSheet(cam),ref quietTarget);Clean(LandingSheet(cam),ref quietLanding);
        }
        static void Clean(GameObject sheet,ref GameObject done)
        {
            if(!sheet || sheet==done)return;
            done=sheet;
            foreach(Transform t in sheet.transform)
                if(t.name.IndexOf("Panel",StringComparison.Ordinal)>=0 && t.name!="AimingPanel" && !t.GetComponent<CanvasGroup>())t.gameObject.AddComponent<CanvasGroup>().alpha=0;
        }

        /// <summary>Source of the picture that Compose would show now: 0 none, 1 own camera, 2 targeting camera, 3 landing camera.</summary>
        internal int Feed=>native && feed && aircraft.targetCam?Mode(aircraft.targetCam)==TargetCam.CamMode.landingMode?3:2:whole && picture && frames>0?1:0;
        /// <summary>What the camera does now, for the scales and data beside the picture.</summary>
        internal void Describe(Readings r)
        {
            r.narrow=narrow;r.feed=Feed;
            if(r.feed>1)
            {
                var look=transform.InverseTransformDirection(feed.transform.forward);
                r.lookSide=Mathf.Atan2(look.x,look.z)*Mathf.Rad2Deg;r.lookUp=Mathf.Asin(Mathf.Clamp(look.y,-1,1))*Mathf.Rad2Deg;
                r.field=feed.fieldOfView;r.infrared=aircraft.targetCam.UsingIR();
                return;
            }
            r.infrared=infrared && r.feed>0;
            r.lookSide=0;r.lookUp=-Droop;r.field=narrow?Narrow:Wide;
        }

        void Prepare()
        {
            if(standby)return;
            var rig=new GameObject("YF23 nose camera"){hideFlags=HideFlags.HideAndDontSave};
            standby=rig.AddComponent<Camera>();
            // 0.35 draws the sea, the stars and its clouds only for a camera with this mark; the main camera and the targeting camera carry it.
            rig.AddComponent<NuclearOption.Effects.VolumetricClouds.VolumetricCloudCamera>();
            standby.enabled=false;Plain(standby);
            picture=new RenderTexture(InstrumentPanel.ViewW,InstrumentPanel.ViewH,24,RenderTextureFormat.ARGB32){name="YF23 nose view",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
        }

        /// <summary>Lays the newest camera picture into the page that was just uploaded. Runs on the graphics card only.</summary>
        internal void Compose(Texture2D page)
        {
            source=!alive?null:native?feed.targetTexture:picture && picture.IsCreated() && frames>0?picture:null;
            if(!source){fresh=false;return;}
            if(!composite)
            {
                composite=new RenderTexture(page.width,page.height,0,page.graphicsFormat,InstrumentPanel.Mips)
                {
                    name="YF23 centre page",useMipMap=true,autoGenerateMips=false,filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.45f,wrapMode=TextureWrapMode.Clamp
                };
                window=new RenderTexture(InstrumentPanel.ViewW,InstrumentPanel.ViewH,0,page.graphicsFormat){name="YF23 camera window",wrapMode=TextureWrapMode.Clamp};
                composite.Create();window.Create();
            }
            var old=RenderTexture.active;
            // The native feed is wider than the window: its middle is shown, not a squeezed picture.
            float have=(float)source.width/source.height,want=(float)InstrumentPanel.ViewW/InstrumentPanel.ViewH;
            var part=have>want?new Vector2(want/have,1):new Vector2(1,have/want);
            Graphics.Blit(source,window,part,(Vector2.one-part)*.5f);
            RenderTexture.active=old;
            Graphics.CopyTexture(page,0,0,composite,0,0);
            Graphics.CopyTexture(window,0,0,0,0,InstrumentPanel.ViewW,InstrumentPanel.ViewH,composite,0,0,InstrumentPanel.ViewX,InstrumentPanel.ViewY);
            var marks=InstrumentPanel.Reticle;
            for(int i=0;i<marks.Length;i+=4)
            {
                int x=InstrumentPanel.ViewX+marks[i],y=InstrumentPanel.ViewY+marks[i+1];
                Graphics.CopyTexture(page,0,0,x,y,marks[i+2],marks[i+3],composite,0,0,x,y);
            }
            composite.GenerateMips();
            fresh=true;
        }

        void Release()
        {
            fresh=false;frames=0;
            if(composite && glass)glass.Forget(composite);
            if(standby){standby.targetTexture=null;Destroy(standby.gameObject);standby=null;}
            if(thermal){thermal.targetTexture=null;Destroy(thermal.transform.root.gameObject);thermal=null;grading=null;}
            if(graded!=null){foreach(var o in graded)if(o)Destroy(o);graded=null;}
            infrared=false;
            foreach(var t in new[]{picture,window,composite})if(t){t.Release();Destroy(t);}
            picture=window=composite=source=null;
        }
        void OnDisable()=>Release();
    }
}
