using System;
using System.Threading;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace BSO1
{
    /// <summary>
    /// One camera picture for all camera pages. Two places on the aircraft: under the nose, looking ahead and down over the runway, because the pilots
    /// cannot see it past the long nose on the approach; and between nose wheel and bay A, looking aft along the belly at bays, doors and main wheels.
    /// One small camera serves both. Its picture is read back, made green on a worker thread (InstrumentPanel.Develop) and laid into every face that
    /// shows a camera page. The picture of the game's own target camera is shown as the game draws it, without another rendering.
    /// Nothing is rendered while nobody can see a camera page.
    /// </summary>
    public sealed class VideoDisplay : MonoBehaviour, IFeed
    {
        // Aircraft frame, metres: y = height, z = Rig.Datum - station. Places from Source/QA/planform.py, which checks them against the hull.
        static readonly Vector3 NoseEye=new Vector3(0,InstrumentPanel.NoseCamH,Rig.Datum-InstrumentPanel.NoseCamS),
            BellyEye=new Vector3(0,InstrumentPanel.BellyCamH,Rig.Datum-InstrumentPanel.BellyCamS);
        // Mounts of the game's target camera, free of the hull: behind the nose camera, and far aft for targets behind.
        static readonly Vector3 Turret=NoseEye+new Vector3(0,-.15f,-1.2f),Aft=new Vector3(0,-.55f,Rig.Datum-46f);
        // Degrees. Half the field minus the droop is the upper edge of the picture: 8, half a degree under the nose.
        const float NoseField=36f,NoseDroop=10f,BellyField=62f,BellyDroop=38f;
        const float Landing=.083f,Calm=.25f;                        // seconds from picture to picture: moving near the ground, and else
        const int Wide=InstrumentPanel.FeedW,High=InstrumentPanel.FeedH;
        public TargetCam optics;
        public UnitPart nose,carrier;
        public Transform ahead,below;
        /// <summary>What the crew asks for: 0 automatic, 1 nose, 2 belly, 3 target. view = what is shown, 0 none.</summary>
        internal int mode,view;
        /// <summary>The game's own camera picture is shown.</summary>
        public bool native;
        /// <summary>Pictures laid into the pages since the camera was switched on.</summary>
        public int frames;
        /// <summary>Different brightness steps in the newest own picture. A black or empty picture has one or two.</summary>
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
        float since;
        Exception fault;
        WaitCallback develop;
        Action<AsyncGPUReadbackRequest> arrived;
        Texture2D slow;                                             // only on graphics cards without read back

        internal static void Install(Aircraft a)
        {
            var optics=a.GetComponentInChildren<TargetCam>(true);
            if(!optics)throw new InvalidOperationException("BSO-1: the native camera is missing");
            var view=a.gameObject.AddComponent<VideoDisplay>();
            view.optics=optics;
            // Awake still registers the game's start-client callback. Its player-required Update must not run before ownership.
            optics.enabled=false;
            view.nose=optics.GetComponentInParent<UnitPart>(true);
            // The donor mounts would sit inside this fuselage.
            void Seat(string field,Vector3 at,Quaternion look)=>
                Fields.Get<Transform>(optics,field).SetPositionAndRotation(a.transform.TransformPoint(at),a.transform.rotation*look);
            Seat("camMountForward",Turret,Quaternion.identity);
            Seat("camMountRear",Aft,Quaternion.Euler(0,180,0));     // from the nose the own belly would fill the picture
            Seat("camMountLanding",NoseEye,Quaternion.Euler(NoseDroop,0,0));
            Fields.Set(optics,"landingCamFoV",NoseField);
            view.carrier=Rigging.Part("cockpit");
            Transform Mount(string name,Vector3 at,Quaternion look)
            {
                var t=new GameObject(name).transform;
                t.SetParent(view.carrier.transform,false);
                t.SetPositionAndRotation(a.transform.TransformPoint(at),a.transform.rotation*look);
                return t;
            }
            view.ahead=Mount("BSO1_NoseCamera",NoseEye,Quaternion.Euler(NoseDroop,0,0));
            view.below=Mount("BSO1_BellyCamera",BellyEye,Quaternion.LookRotation(Quaternion.Euler(BellyDroop,180,0)*Vector3.forward,Vector3.up));
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            glass=GetComponent<Displays>();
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
                native=false;view=0;
                if(!glass || !glass.Seated)Release();
                return;
            }
            if(!feed && aircraft.targetCam)feed=Fields.Get<Camera>(aircraft.targetCam,"cam");
            bool own=Whole(carrier) && ahead && below;
            bool target=Whole(nose) && feed && feed.isActiveAndEnabled && feed.targetTexture && feed.targetTexture.IsCreated();
            // Automatic: the runway with the wheels down or near the ground, else a selected target, else nothing: a picture of empty sky is not worth
            // its rendering. The keys of the page show either camera at any time.
            bool low=aircraft.gearDeployed || aircraft.radarAlt<150;
            int want=mode>0?mode:low?1:aircraft.weaponManager.GetTargetList().Count>0?3:0;
            if(want==3 && !target)want=mode==3?1:0;
            if((want==1 || want==2) && !own)want=0;
            if(want==0){view=0;native=false;Blank();return;}
            if(want!=view)last=-9;
            view=want;native=want==3;
            if(stage==3)Upload();
            float apart=Time.unscaledTime-last;
            if(apart<(native || low && aircraft.speed>10?Landing:Calm))return;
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

        // ---- one picture of the own camera ----
        void Shoot(float apart)
        {
            Prepare();
            since=apart;
            var mount=view==2?below:ahead;float field=view==2?BellyField:NoseField;
            standby.CopyFrom(Camera.main);
            standby.enabled=false;
            standby.rect=new Rect(0,0,1,1);
            standby.targetTexture=picture;
            standby.aspect=(float)Wide/High;
            standby.fieldOfView=field;
            standby.nearClipPlane=.12f;
            standby.stereoTargetEye=StereoTargetEyeMask.None;
            standby.useOcclusionCulling=false;
            standby.transform.SetPositionAndRotation(mount.position,mount.rotation);
            standby.ResetWorldToCameraMatrix();
            standby.ResetProjectionMatrix();
            standby.ResetCullingMatrix();
            Look(mount,field);
            var old=RenderTexture.active;
            try{standby.Render();}
            finally{RenderTexture.active=old;}
            int mine=ticket;
            stage=1;
            if(!SystemInfo.supportsAsyncGPUReadback){ReadSlowly();return;}
            arrived??=Arrived;
            asked=mine;
            AsyncGPUReadback.Request(picture,0,TextureFormat.RGBA32,arrived);
        }
        /// <summary>Where horizon and flight path lie in this picture, pixels from its middle.</summary>
        void Look(Transform mount,float field)
        {
            var g=new InstrumentPanel.Sight{ahead=view==1,name=view==1?"NOSE":"BELLY",cosine=1};
            if(g.ahead)
            {
                float focal=High*.5f/Mathf.Tan(field*.5f*Mathf.Deg2Rad),x=mount.right.y,y=mount.up.y,h=Mathf.Sqrt(x*x+y*y);
                if(h>.05f){g.sine=x/h;g.cosine=y/h;g.horizon=-mount.forward.y/h*focal;}
                var v=aircraft.rb?mount.InverseTransformDirection(aircraft.rb.linearVelocity):Vector3.zero;
                g.path=v.z>15;
                if(g.path){g.pathX=v.x/v.z*focal;g.pathY=v.y/v.z*focal;}
            }
            sight=g;
        }
        InstrumentPanel.Sight sight;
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
            try{tube.Develop(raw,Wide,High,shots,since,sight);}
            catch(Exception e){fault=e;}
            stage=3;
        }

        void Upload()
        {
            stage=0;
            if(!developed){fault=null;return;}                      // released while the worker was busy
            if(fault!=null)
            {
                if(!reported){reported=true;Debug.LogError("[BSO-1] camera picture failed");Debug.LogException(fault);}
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
            if(first)glass.RedrawPictures();                        // the pages would else wait for their next turn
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
                    name="BSO1 camera page",useMipMap=true,autoGenerateMips=false,filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.45f,wrapMode=TextureWrapMode.Clamp
                };
                s.window=new RenderTexture(w,h,0,page.graphicsFormat){name="BSO1 camera window",wrapMode=TextureWrapMode.Clamp};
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
            var rig=new GameObject("BSO1 own camera"){hideFlags=HideFlags.HideAndDontSave};
            standby=rig.AddComponent<Camera>();
            standby.enabled=false;
            picture=new RenderTexture(Wide,High,24,RenderTextureFormat.ARGB32){name="BSO1 own view",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            developed=new Texture2D(Wide,High,TextureFormat.RGBA32,false,false){name="BSO1 own picture",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            // The worker of an older picture may still hold the old buffers.
            raw=new Color32[Wide*High];tube=new InstrumentPanel();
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
}
