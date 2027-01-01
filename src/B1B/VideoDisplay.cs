using System;
using UnityEngine;

namespace B1B
{
    /// <summary>
    /// Camera picture for the glass. While the game's own targeting or landing camera runs, its picture is shown
    /// unchanged, with its symbology. Otherwise a small camera under the chin looks ahead and down.
    /// Displays.cs owns the faces and asks for a picture only while a camera page is open.
    /// </summary>
    public sealed class VideoDisplay : MonoBehaviour
    {
        // Aircraft frame, metres. The keel is .47 m below the axis at the chin (Design/CONTRACT.md: y = h, z = 24.4 - s).
        static readonly Vector3 Chin=new Vector3(0,-.62f,22.2f), Turret=new Vector3(0,-.92f,21.4f),Astern=new Vector3(0,-.55f,-18.5f);
        const float Droop=14f,Field=42f;                            // degrees, degrees
        public MeshRenderer screen;                                 // the camera face, read by the in-game check
        public TargetCam optics;
        public UnitPart nose;
        public bool native;
        public int frames;
        Aircraft aircraft;
        Displays glass;
        Camera feed,standby;
        RenderTexture picture,window,composite,source;              // source = picture shown now
        float next;
        bool ready,fresh;
        internal RenderTexture Composite=>composite && fresh?composite:null;

        internal static void Install(Aircraft a,MeshRenderer screen,MeshRenderer mirror)
        {
            var optics=a.GetComponentInChildren<TargetCam>(true);
            if(!screen || !optics)throw new InvalidOperationException("B1B: missing camera face or native camera");
            var view=a.gameObject.AddComponent<VideoDisplay>();
            view.optics=optics;view.screen=screen;
            // Awake still registers the game's start-client callback. Its player-required Update must not run before ownership.
            optics.enabled=false;
            view.nose=optics.GetComponentInParent<UnitPart>(true);
            // The donor mounts would sit inside the longer nose of the B-1B.
            void Seat(string field,Vector3 at,Quaternion look)=>
                Fields.Get<Transform>(optics,field).SetPositionAndRotation(a.transform.TransformPoint(at),a.transform.rotation*look);
            Seat("camMountForward",Turret,Quaternion.identity);
            Seat("camMountRear",Astern,Quaternion.Euler(0,180,0));
            Seat("camMountLanding",Chin,Quaternion.Euler(Droop,0,0));
            // The nose cone fills everything above 14.9 degrees up from here (shape.py). 28 up minus 14 down stays below it.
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
            if(!glass || !glass.WantsVideo || !nose || nose.IsDetached() || nose.hitPoints<=0)
            {
                fresh=native=false;
                if(composite && (!glass || !glass.Seated))Release();
                return;
            }
            if(!feed && aircraft.targetCam)feed=Fields.Get<Camera>(aircraft.targetCam,"cam");
            native=feed && feed.isActiveAndEnabled && feed.targetTexture && feed.targetTexture.IsCreated();
            if(native || Time.unscaledTime<next || !Camera.main)return;
            next=Time.unscaledTime+(Time.smoothDeltaTime<.019f?.015f:.03f);
            Prepare();
            standby.CopyFrom(Camera.main);
            standby.enabled=false;
            standby.rect=new Rect(0,0,1,1);
            standby.targetTexture=picture;
            standby.aspect=(float)InstrumentPanel.ViewW/InstrumentPanel.ViewH;
            standby.fieldOfView=Field;
            standby.nearClipPlane=.25f;
            standby.stereoTargetEye=StereoTargetEyeMask.None;
            standby.useOcclusionCulling=false;
            standby.transform.SetPositionAndRotation(transform.TransformPoint(Chin),transform.rotation*Quaternion.Euler(Droop,0,0));
            standby.ResetWorldToCameraMatrix();
            standby.ResetProjectionMatrix();
            standby.ResetCullingMatrix();
            var old=RenderTexture.active;
            try{standby.Render();}
            finally{RenderTexture.active=old;}
            frames++;
        }

        void Prepare()
        {
            if(standby)return;
            var rig=new GameObject("B1B chin camera"){hideFlags=HideFlags.HideAndDontSave};
            standby=rig.AddComponent<Camera>();
            standby.enabled=false;
            picture=new RenderTexture(InstrumentPanel.ViewW,InstrumentPanel.ViewH,24,RenderTextureFormat.ARGB32){name="B1B chin view",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
        }

        /// <summary>Lays the newest camera picture into the page that was just uploaded. Runs on the graphics card only.</summary>
        internal void Compose(Texture2D page)
        {
            source=native?feed.targetTexture:picture && picture.IsCreated() && frames>0?picture:null;
            if(!source){fresh=false;return;}
            if(!composite)
            {
                composite=new RenderTexture(page.width,page.height,0,page.graphicsFormat,InstrumentPanel.Mips)
                {
                    name="B1B camera page",useMipMap=true,autoGenerateMips=false,filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.45f,wrapMode=TextureWrapMode.Clamp
                };
                window=new RenderTexture(InstrumentPanel.ViewW,InstrumentPanel.ViewH,0,page.graphicsFormat){name="B1B camera window",wrapMode=TextureWrapMode.Clamp};
                composite.Create();window.Create();
            }
            var old=RenderTexture.active;
            Graphics.Blit(source,window);
            RenderTexture.active=old;
            Graphics.CopyTexture(page,0,0,composite,0,0);
            Graphics.CopyTexture(window,0,0,0,0,InstrumentPanel.ViewW,InstrumentPanel.ViewH,composite,0,0,InstrumentPanel.ViewX,InstrumentPanel.ViewY);
            composite.GenerateMips();
            fresh=true;
        }

        void Release()
        {
            fresh=native=false;frames=0;
            if(composite && glass)glass.Forget(composite);
            if(standby){standby.targetTexture=null;Destroy(standby.gameObject);standby=null;}
            foreach(var t in new[]{picture,window,composite})if(t){t.Release();Destroy(t);}
            picture=window=composite=source=null;
        }
        void OnDisable()=>Release();
    }
}
