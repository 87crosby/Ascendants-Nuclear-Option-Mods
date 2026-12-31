using System;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace KC46
{
    /// <summary>
    /// One camera picture for all boom screens. A small camera in the fairing under the tail looks aft and down at the contact point.
    /// Its picture is read back, made green and marked on a worker thread (InstrumentPanel.Develop) and laid into every face that shows
    /// a camera page. While the boom is stowed and the game's own nose camera runs, the pilots see that picture as the game draws it.
    /// Nothing is rendered while nobody can see a camera page, and one picture a second while the boom rests and only the pilots look.
    /// </summary>
    public sealed class VideoDisplay : MonoBehaviour, IFeed
    {
        // Aircraft frame, metres: y = h, z = Rig.Datum - station. Mounts of the game's camera at the nose of the KC-46.
        static readonly Vector3 Chin=new Vector3(0,-.62f,22.2f), Turret=new Vector3(0,-.92f,21.4f);
        // Without the KC46_BoomCamera row: under the fairing nose, the same place as that row (station 35.45, h -2.15).
        static readonly Vector3 Aft=new Vector3(0f,-2.15f,-13.25f);
        const float Droop=14f,Field=58f,Beat=.083f,Idle=1f;         // degrees, degrees, seconds from picture to picture at work and at rest
        const int Wide=InstrumentPanel.ViewW,High=InstrumentPanel.ViewH;
        // From the window in the boom fairing the contact point lies about 20 degrees down.
        internal static readonly Quaternion AftLook=Quaternion.Euler(20f,180f,0f);
        public MeshRenderer screen;                                 // the operator's boom camera face, read by the in-game check
        public TargetCam optics;
        public UnitPart nose;
        /// <summary>The game's own camera picture is shown.</summary>
        public bool native;
        internal bool target;                                       // the picture shows the chosen target
        /// <summary>Pictures laid into the pages since the camera was switched on.</summary>
        public int frames;
        /// <summary>Different brightness steps in the newest boom picture. A black or empty picture has one or two.</summary>
        public int steps;

        /// <summary>One face with a camera page.</summary>
        sealed class Slot
        {
            internal Texture2D page;
            internal RenderTexture composite,window;
            internal int x,y,w,h;
        }
        Slot[] slots=new Slot[0];
        Aircraft aircraft;
        Displays glass;
        BoomVisual boom;
        Camera feed,standby;
        RenderTexture picture,source;                               // source = render texture of the picture shown now
        Texture2D developed;
        float last=-9;                                              // time of the newest picture, -9 = take one now
        bool ready,fresh,filled,reported;                           // fresh = there is a picture, filled = developed holds one

        // Work on one picture: 0 rest, 1 read back, 2 worker, 3 ready for the graphics card.
        volatile int stage;
        int ticket,shots;                                           // a picture of an older ticket is thrown away
        Color32[] raw;
        InstrumentPanel tube;
        InstrumentPanel.Sight sight;
        Exception fault;
        WaitCallback develop;
        Action<AsyncGPUReadbackRequest> arrived;
        Texture2D slow;                                             // only on graphics cards without read back

        internal static void Install(Aircraft a,MeshRenderer screen)
        {
            var optics=a.GetComponentInChildren<TargetCam>(true);
            if(!screen || !optics)throw new InvalidOperationException("KC46: missing camera face or native camera");
            var view=a.gameObject.AddComponent<VideoDisplay>();
            view.optics=optics;view.screen=screen;
            // Awake still registers the game's start-client callback. Its player-required Update must not run before ownership.
            optics.enabled=false;
            view.nose=optics.GetComponentInParent<UnitPart>(true);
            // The donor mounts would sit inside the longer nose of the KC-46.
            void Seat(string field,Vector3 at,Quaternion look)=>
                Fields.Get<Transform>(optics,field).SetPositionAndRotation(a.transform.TransformPoint(at),a.transform.rotation*look);
            Seat("camMountForward",Turret,Quaternion.identity);
            Seat("camMountRear",Aft,Quaternion.Euler(0,180,0));     // from the nose the own belly would fill the picture
            Seat("camMountLanding",Chin,Quaternion.Euler(Droop,0,0));
            // Half the field up minus the droop = 14 degrees, which has to stay under the nose cone.
            Fields.Set(optics,"landingCamFoV",56f);
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            glass=GetComponent<Displays>();
            boom=GetComponent<BoomVisual>();
            develop=_=>Develop();
        }

        static bool Whole(UnitPart part)=>part && !part.IsDetached() && part.hitPoints>0;

        void LateUpdate()
        {
            if(!ready && optics && aircraft.Player && aircraft.Player.IsLocalPlayer &&
                GameManager.GetLocalAircraft(out var current) && current==aircraft)
            {
                // Some spawn paths give authority after the client callback. Initialize once on the owning client.
                if(!aircraft.targetCam && !Fields.Get<Camera>(optics,"cam"))optics.Initialize();
                ready=aircraft.targetCam;
            }
            if(!glass || !glass.WantsVideo)
            {
                native=false;
                if(!glass || !glass.Seated)Release();
                return;
            }
            // The operators always look at the boom. The pilots do as soon as it leaves its rest, and no more once it has gone.
            if(!feed && aircraft.targetCam)feed=Fields.Get<Camera>(aircraft.targetCam,"cam");
            bool rear=!boom || !boom.carrier || Whole(boom.carrier);
            bool stowed=!boom || !boom.Whole || boom.ElevationNow<BoomVisual.StowElevation+1.5f;
            // A chosen target comes before every other picture.
            bool chosen=aircraft.weaponManager && aircraft.weaponManager.GetTargetList().Count>0;
            bool was=native;
            native=Whole(nose) && feed && feed.isActiveAndEnabled && feed.targetTexture && feed.targetTexture.IsCreated() && !glass.Operators && (chosen || stowed || !rear);
            target=native && chosen;
            if(!native && !rear){Blank();return;}
            if(native!=was)last=-9;
            if(stage==3)Upload();
            float apart=Time.unscaledTime-last;
            if(apart<(native || !stowed || glass.Operators?Beat:Idle))return;
            if(native)
            {
                last=Time.unscaledTime;
                Show(feed.targetTexture);
                return;
            }
            if(stage!=0 || !Camera.main)return;
            last=Time.unscaledTime;
            Shoot(apart);
        }

        // ---- one boom picture ----
        void Shoot(float apart)
        {
            Prepare();
            sight.apart=apart;
            standby.CopyFrom(Camera.main);
            standby.enabled=false;
            standby.rect=new Rect(0,0,1,1);
            standby.targetTexture=picture;
            standby.aspect=(float)Wide/High;
            standby.fieldOfView=Field;
            standby.nearClipPlane=.25f;
            standby.stereoTargetEye=StereoTargetEyeMask.None;
            standby.useOcclusionCulling=false;
            var mount=boom?boom.CameraMount:null;
            if(mount)standby.transform.SetPositionAndRotation(mount.position,mount.rotation);
            else standby.transform.SetPositionAndRotation(transform.TransformPoint(Aft),transform.rotation*AftLook);
            standby.ResetWorldToCameraMatrix();
            standby.ResetProjectionMatrix();
            standby.ResetCullingMatrix();
            var old=RenderTexture.active;
            try{standby.Render();}
            finally{RenderTexture.active=old;}
            Aim();
            int mine=ticket;
            stage=1;
            if(!SystemInfo.supportsAsyncGPUReadback){ReadSlowly();return;}
            arrived??=Arrived;
            asked=mine;
            AsyncGPUReadback.Request(picture,0,TextureFormat.RGBA32,arrived);
        }
        int asked;
        void Arrived(AsyncGPUReadbackRequest request)
        {
            // Released or destroyed meanwhile: the ticket has changed.
            if(!this || stage!=1 || asked!=ticket)return;
            if(request.hasError){stage=0;return;}
            var data=request.GetData<Color32>();
            if(data.Length!=raw.Length){stage=0;return;}
            data.CopyTo(raw);
            stage=2;
            ThreadPool.QueueUserWorkItem(develop);
        }
        void ReadSlowly()
        {
            if(!slow)slow=new Texture2D(Wide,High,TextureFormat.RGBA32,false);
            var old=RenderTexture.active;
            RenderTexture.active=picture;
            slow.ReadPixels(new Rect(0,0,Wide,High),0,0,false);
            RenderTexture.active=old;
            slow.GetRawTextureData<Color32>().CopyTo(raw);
            stage=2;
            ThreadPool.QueueUserWorkItem(develop);
        }
        /// <summary>Worker thread: no Unity call in here.</summary>
        void Develop()
        {
            try{tube.Develop(raw,Wide,High,shots,sight);}
            catch(Exception e){fault=e;}
            stage=3;
        }

        /// <summary>Places of the marks in the picture that was just taken.</summary>
        void Aim()
        {
            var from=glass.Refuel;var r=sight.now;
            tube.Follow(from);
            var frame=boom && boom.hinge?boom.hinge:null;
            void Put(float elevation,float azimuth,float reach,Vector3 shift,float[] list,int k)
            {
                float e=elevation*Mathf.Deg2Rad,a=azimuth*Mathf.Deg2Rad;
                var p=new Vector3(Mathf.Sin(a)*Mathf.Cos(e),-Mathf.Sin(e),-Mathf.Cos(a)*Mathf.Cos(e))*reach+shift;
                var v=standby.WorldToViewportPoint(frame?frame.TransformPoint(p):transform.TransformPoint(BoomVisual.Pivot+p));
                bool ahead=v.z>.3f;
                list[2*k]=ahead?v.x:float.NaN;list[2*k+1]=ahead?v.y:float.NaN;
            }
            float full=from.retracted+from.trailExtension;
            for(int k=0;k<InstrumentPanel.Sight.Around;k++)
            {
                InstrumentPanel.Corner(k,from.minElevation,from.maxElevation,from.maxAzimuth,out float e,out float a);
                Put(e,a,full,Vector3.zero,sight.limit,k);
                InstrumentPanel.Corner(k,from.boxLow,from.boxHigh,from.boxSide,out e,out a);
                Put(e,a,full,Vector3.zero,sight.box,k);
            }
            Put(from.trailElevation,0,full,Vector3.zero,sight.trail,0);
            Put(from.trailElevation,0,full,new Vector3(from.right,from.above,from.ahead),sight.target,0);
            var now=glass.Sampled;
            r.imperial=now.imperial;r.boomLost=now.boomLost;
            r.boomElevation=boom?boom.ElevationNow:now.boomElevation;r.boomAzimuth=boom?boom.AzimuthNow:now.boomAzimuth;r.boomExtension=boom?boom.ExtensionNow:now.boomExtension;
            sight.boom=true;
        }

        void Upload()
        {
            stage=0;
            if(!developed){fault=null;return;}                      // released while the worker was busy
            if(fault!=null)
            {
                if(!reported){reported=true;Debug.LogError("[KC46] boom camera picture failed");Debug.LogException(fault);}
                fault=null;return;
            }
            steps=tube.steps;shots++;
            developed.SetPixelData(tube.Pixels,0);
            developed.Apply(false);
            filled=true;
            if(native)return;
            Show(picture);
        }

        // ---- faces ----
        void Show(RenderTexture newest)
        {
            bool first=!fresh;
            source=newest;fresh=true;
            Lay();
            if(first)glass.RedrawPictures();                        // the operators' pages would else wait two seconds for their picture
        }
        /// <summary>Lays the newest picture into every page that has a window for it.</summary>
        void Lay()
        {
            foreach(var s in slots)
            {
                if(s==null || !s.composite)continue;
                Insert(s);
                s.composite.GenerateMips();
            }
            frames++;
        }
        Texture Shown=>native?source:filled?developed:null;
        void Insert(Slot s)
        {
            Texture shown=Shown;
            if(!shown)return;
            // Crop to fill: the longer side of the picture is cut evenly at both ends.
            float want=(float)s.w/s.h,have=(float)shown.width/shown.height;
            var scale=want>have?new Vector2(1,have/want):new Vector2(want/have,1);
            var old=RenderTexture.active;
            Graphics.Blit(shown,s.window,scale,(Vector2.one-scale)*.5f);
            RenderTexture.active=old;
            Graphics.CopyTexture(s.window,0,0,0,0,s.w,s.h,s.composite,0,0,s.x,s.y);
        }

        Texture IFeed.Compose(int face,Texture2D page,int x,int y,int w,int h)
        {
            if(face<0 || !page || w<=0 || h<=0 || x<0 || y<0 || x+w>page.width || y+h>page.height)return null;
            if(face>=slots.Length)Array.Resize(ref slots,face+1);
            var s=slots[face];
            if(s!=null && (s.w!=w || s.h!=h || !s.composite || s.composite.width!=page.width || s.composite.height!=page.height)){Free(s);s=null;}
            if(!fresh || !Shown)return null;
            if(s==null)
            {
                s=slots[face]=new Slot();
                s.composite=new RenderTexture(page.width,page.height,0,page.graphicsFormat,InstrumentPanel.Mips)
                {
                    name="KC46 camera page",useMipMap=true,autoGenerateMips=false,filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.45f,wrapMode=TextureWrapMode.Clamp
                };
                s.window=new RenderTexture(w,h,0,page.graphicsFormat){name="KC46 camera window",wrapMode=TextureWrapMode.Clamp};
                s.composite.Create();s.window.Create();
            }
            s.page=page;s.x=x;s.y=y;s.w=w;s.h=h;
            Graphics.CopyTexture(page,0,0,s.composite,0,0);
            Insert(s);
            s.composite.GenerateMips();
            return s.composite;
        }
        void IFeed.Drop(int face)
        {
            if(face<0 || face>=slots.Length || slots[face]==null)return;
            Free(slots[face]);
            slots[face]=null;
        }
        void Free(Slot s)
        {
            if(s.composite && glass)glass.Forget(s.composite);
            foreach(var t in new[]{s.composite,s.window})if(t){t.Release();Destroy(t);}
            s.composite=s.window=null;
        }
        /// <summary>The camera is gone: the pages say so themselves.</summary>
        void Blank()
        {
            if(!fresh && stage==0)return;
            fresh=filled=false;ticket++;
            if(stage==1)stage=0;
            for(int i=0;i<slots.Length;i++)if(slots[i]!=null){Free(slots[i]);slots[i]=null;}
        }

        void Prepare()
        {
            if(standby)return;
            var rig=new GameObject("KC46 boom camera"){hideFlags=HideFlags.HideAndDontSave};
            standby=rig.AddComponent<Camera>();
            standby.enabled=false;
            picture=new RenderTexture(Wide,High,24,RenderTextureFormat.ARGB32){name="KC46 boom view",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            developed=new Texture2D(Wide,High,TextureFormat.RGBA32,false,false){name="KC46 boom picture",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            // The worker of an older picture may still hold the old buffers.
            raw=new Color32[Wide*High];tube=new InstrumentPanel();sight=new InstrumentPanel.Sight();
        }

        void Release()
        {
            last=-9;
            if(!standby && !fresh && slots.Length==0)return;
            fresh=filled=native=false;frames=steps=shots=0;
            ticket++;
            for(int i=0;i<slots.Length;i++)if(slots[i]!=null)Free(slots[i]);
            slots=new Slot[0];
            // A worker that still runs ends with stage 3 on its own; the next picture waits for it.
            if(stage==1)stage=0;
            if(standby){standby.targetTexture=null;Destroy(standby.gameObject);standby=null;}
            if(picture){picture.Release();Destroy(picture);}
            if(developed)Destroy(developed);
            if(slow)Destroy(slow);
            picture=source=null;developed=slow=null;
        }
        void OnDisable()=>Release();
    }

    public sealed partial class Displays
    {
        // For the marks in the camera picture. Both are written on the main thread only.
        internal Readings Sampled=>readings;
        internal Tanker Refuel=>panel.tanker;
        /// <summary>The player looks from the operators' station.</summary>
        internal bool Operators=>nearOperator;
    }
}
