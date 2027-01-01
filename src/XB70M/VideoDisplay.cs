using System;
using UnityEngine;

namespace XB70M
{
    // Passive display only. The game owns the native camera, its overlays and
    // its mode changes. The local standby view is an independent chin camera.
    public sealed class VideoDisplay : MonoBehaviour
    {
        public MeshRenderer screen,mirror;
        public UnitPart chin;
        public TargetCam optics;
        public bool native;
        public int frames;
        Aircraft aircraft;
        Camera feed, standby;
        Material display, dark;
        RenderTexture picture;
        Displays instruments;
        InstrumentPanel pen;
        Texture2D legend, ink;
        Color32[] strip;
        int lastHeight = int.MinValue, lastHeading = -1;
        float next;
        internal static void Install(Aircraft a,MeshRenderer screen,MeshRenderer mirror)
        {
            var optics=a.GetComponentInChildren<TargetCam>(true);
            if(!screen || !mirror || !optics) throw new InvalidOperationException("Missing camera screen or native video source");
            var viewer=a.gameObject.AddComponent<VideoDisplay>();
            viewer.screen=screen;
            viewer.mirror=mirror;
            viewer.optics=optics;
            // Awake still registers the game's start-client callback. Do not run
            // its player-required Update during the pre-ownership spawn frame.
            optics.enabled=false;
            viewer.chin=optics.GetComponentInParent<UnitPart>(true);
            // The donor places of the target camera lie inside this hull. Under the nose and under the tail the view is clear.
            void Mount(string field,Vector3 point)
            {
                var node=new GameObject("XB70M_"+field).transform;
                node.SetParent(a.transform,false);
                node.localPosition=point;
                node.localEulerAngles=field=="camMountRear"?new Vector3(0,180,0):Vector3.zero;
                Fields.Set(optics,field,node);
            }
            Mount("camMountForward",new Vector3(0,.55f,36f));
            Mount("camMountRear",new Vector3(0,-2.3f,-17.5f));
            // Position the landing view outside the new nose skin.
            var spot=Fields.Get<Transform>(optics,"camMountLanding");
            spot.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(0,.21f,30.75f)),
                a.transform.rotation*Quaternion.Euler(12,0,0));
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            dark=screen.sharedMaterial;
            instruments=GetComponent<Displays>();
        }

        bool checkedLocal;
        void LateUpdate()
        {
            if(!checkedLocal && optics && aircraft.Player && aircraft.Player.IsLocalPlayer &&
                GameManager.GetLocalAircraft(out var current) && current==aircraft)
            {
                // Some native spawn paths assign authority after the client callback.
                // Initialize once on the owning client, never clone another camera.
                if(!aircraft.targetCam && !Fields.Get<Camera>(optics,"cam"))optics.Initialize();
                checkedLocal=aircraft.targetCam;
            }
            if(CameraStateManager.cameraMode!=CameraMode.cockpit ||
                !GameManager.GetLocalAircraft(out var local) || local!=aircraft)
            {
                if(display) Release();
                return;
            }
            if(!screen || !chin || chin.IsDetached() || chin.hitPoints<=0 ||
               !aircraft.cockpit || aircraft.cockpit.IsDetached() || aircraft.cockpit.hitPoints<=0)
            {
                if(display)Release();
                return;
            }
            if(!feed && aircraft.targetCam)feed=Fields.Get<Camera>(aircraft.targetCam,"cam");
            native=feed && feed.isActiveAndEnabled && feed.targetTexture && feed.targetTexture.IsCreated();
            if(native)
            {
                Show(feed.targetTexture);
                return;
            }
            if(Time.unscaledTime<next || !Camera.main)return;
            next=Time.unscaledTime+(Time.smoothDeltaTime<.019f?.015f:.03f);      // the scene is drawn once more for this: with every frame while there is time for it
            if(!standby)
            {
                var rig=new GameObject("XB70M chin video"){hideFlags=HideFlags.HideAndDontSave};
                standby=rig.AddComponent<Camera>();
                standby.enabled=false;
                picture=new RenderTexture(720,405,24,RenderTextureFormat.ARGB32)
                {
                    name="XB70M forward view",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
                };
                legend=new Texture2D(InstrumentPanel.LegendWidth,InstrumentPanel.LegendHeight,TextureFormat.RGBA32,false) {name="XB70M forward video legends"};
                strip=new Color32[InstrumentPanel.LegendWidth*InstrumentPanel.LegendHeight];
                ink=new Texture2D(48,48,TextureFormat.RGBA32,false) {name="XB70M forward video reticle"};
                var tone=new Color32[48*48];
                Array.Fill(tone,new Color32(24,234,48,255));
                ink.SetPixels32(tone);
                ink.Apply(false);
                picture.graphicsFormat=legend.graphicsFormat;
                picture.Create();
            }
            var source=Camera.main;
            var root=aircraft.transform;
            standby.CopyFrom(source);
            standby.enabled=false;
            standby.rect=new Rect(0,0,1,1);
            standby.targetTexture=picture;
            standby.aspect=16f/9;
            standby.fieldOfView=37;
            standby.nearClipPlane=.25f;
            standby.stereoTargetEye=StereoTargetEyeMask.None;
            standby.useOcclusionCulling=false;
            standby.transform.SetPositionAndRotation(root.TransformPoint(new Vector3(0,.21f,30.75f)),
                root.rotation*Quaternion.Euler(17,0,0));
            standby.ResetWorldToCameraMatrix();
            standby.ResetProjectionMatrix();
            standby.ResetCullingMatrix();
            var old=RenderTexture.active;
            try { standby.Render(); }
            finally { RenderTexture.active=old; }
            if(instruments)
            {
                int height=Mathf.Max(0,Mathf.RoundToInt(aircraft.radarAlt));
                int heading=Mathf.RoundToInt(aircraft.cockpit.transform.eulerAngles.y)%360;
                if(height!=lastHeight || heading!=lastHeading)
                {
                    pen ??= new InstrumentPanel();
                    pen.CameraLegend(height,heading,strip);
                    legend.SetPixels32(strip);
                    legend.Apply(false);
                    lastHeight=height;
                    lastHeading=heading;
                }
                // The status line and reticle are opaque copies. Nothing is drawn
                // over the native landing camera.
                Graphics.CopyTexture(legend,0,0,0,0,InstrumentPanel.LegendWidth,InstrumentPanel.LegendHeight,
                    picture,0,0,0,405-InstrumentPanel.LegendHeight);
                // An open cross on the optical axis and four frame corners.
                Mark(300,201,40,2);Mark(380,201,40,2);Mark(359,144,2,40);Mark(359,220,2,40);
                for(int side=0;side<2;side++)
                    for(int row=0;row<2;row++)
                    {
                        int x=side==0?48:672,y=row==0?36:333;
                        Mark(side==0?x:x-34,y,34,2);
                        Mark(side==0?x:x-2,row==0?y:y-32,2,34);
                    }
            }
            frames++;
            Show(picture);
        }

        void Mark(int x,int y,int w,int h)=>Graphics.CopyTexture(ink,0,0,0,0,w,h,picture,0,0,x,y);

        void Show(Texture t)
        {
            if(!display)
            {
                display=new Material(dark){name="XB70M video"};
                display.color=new Color(.11f,.11f,.11f);
                display.SetFloat("_Smoothness",0);
                display.EnableKeyword("_EMISSION");
                
                screen.sharedMaterial=display;
                if(mirror)mirror.sharedMaterial=display;
            }
            float gain=instruments?instruments.Gain*(instruments.VideoFocus?.88f:.63f):.63f;
            display.SetColor("_EmissionColor",Color.white*gain);
            if(display.mainTexture==t)return;
            // The camera faces straddle centerline. Scale about their centers,
            // preserving the native feed's aspect ratio and centered labels.
            float width=Mathf.Min(1f,t.width*9f/(t.height*16f));
            screen.transform.localScale=new Vector3(width,1,1);
            screen.transform.localPosition=Vector3.right*((1-width)*screen.localBounds.center.x);
            if(mirror)
            {
                mirror.transform.localScale=screen.transform.localScale;
                mirror.transform.localPosition=Vector3.right*((1-width)*mirror.localBounds.center.x);
            }
            display.mainTexture=t;
            if(display.HasProperty("_BaseMap"))display.SetTexture("_BaseMap",t);
            display.SetTexture("_EmissionMap",t);
        }

        void Release()
        {
            if(screen){screen.transform.localScale=Vector3.one;screen.transform.localPosition=Vector3.zero;}
            if(screen && screen.sharedMaterial==display)screen.sharedMaterial=dark;
            if(mirror)
            {
                mirror.transform.localScale=Vector3.one;
                mirror.transform.localPosition=Vector3.zero;
                if(mirror.sharedMaterial==display)mirror.sharedMaterial=dark;
            }
            if(standby)
            {
                standby.targetTexture=null;
                Destroy(standby.gameObject);
                standby=null;
            }
            if(legend){Destroy(legend);legend=null;strip=null;lastHeight=int.MinValue;lastHeading=-1;}
            if(ink){Destroy(ink);ink=null;}
            if(picture){picture.Release();Destroy(picture);picture=null;}
            if(display){Destroy(display);display=null;}
            native=false;
        }
        void OnDisable()=>Release();
    }
}
