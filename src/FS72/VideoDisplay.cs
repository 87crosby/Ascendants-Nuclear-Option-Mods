using System;
using UnityEngine;

namespace FS72
{
    // Auto follows the local HUD selection, not the camera's delayed shutoff.
    // Only manual Forward renders the separate, fixed chin view.
    public sealed class VideoDisplay : MonoBehaviour
    {
        public MeshRenderer screen;
        public UnitPart chin;
        public TargetCam optics;
        public bool native, radarOn;
        public int frames;
        Aircraft aircraft;
        Camera feed, standby;
        Material display, dark;
        RenderTexture picture;
        Displays instruments;
        // Radar and plot are drawn away from the main thread, one at a time.
        PagePress press;
        InstrumentPanel pen;
        InstrumentPanel.Plot history;
        Texture2D legend,ink,plot,radar;
        RadarScope scope;
        bool pending;
        float radarAt;
        bool borrowedLanding;
        float plotAt,brightness;
        Color32[] strip;
        int lastHeight = int.MinValue,lastHeading = -1;
        float next;
        internal static void Install(Aircraft a,MeshRenderer screen)
        {
            var optics=a.GetComponentInChildren<TargetCam>(true);
            if(!screen || !optics) throw new InvalidOperationException("Missing camera screen or native video source");
            var viewer=a.gameObject.AddComponent<VideoDisplay>();
            viewer.screen=screen;
            viewer.optics=optics;
            // Awake still registers the game's start-client callback. Do not run
            // its player-required Update during the pre-ownership spawn frame.
            optics.enabled=false;
            viewer.chin=optics.GetComponentInParent<UnitPart>(true);
            // The donor places of the target camera lie inside this hull. Under the nose and under the tail the view is clear.
            void Mount(string field,Vector3 point)
            {
                var node=new GameObject("FS72_"+field).transform;
                node.SetParent(a.transform,false);
                node.localPosition=point;
                node.localEulerAngles=field=="camMountRear"?new Vector3(0,180,0):Vector3.zero;
                Fields.Set(optics,field,node);
            }
            Mount("camMountForward",new Vector3(0,-.77f,11f));
            Mount("camMountRear",new Vector3(0,-.85f,-7f));
            // Position the landing view outside the new nose skin.
            var spot=Fields.Get<Transform>(optics,"camMountLanding");
            spot.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(0,-.72f,11.73f)),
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
            if(!GameManager.GetLocalAircraft(out var local) || local!=aircraft)
            {
                if(display) Release();
                return;
            }
            var hud=SceneSingleton<CombatHUD>.i;
            bool selected=hud && hud.aircraft==aircraft && hud.GetTargetList()?.Count>0;
            if(borrowedLanding && !selected)ReturnLandingCamera();
            if(CameraStateManager.cameraMode!=CameraMode.cockpit)
            {
                if(display)Release();
                return;
            }
            if(!screen || !aircraft.cockpit || aircraft.cockpit.IsDetached() || aircraft.cockpit.hitPoints<=0)
            {
                if(display)Release();
                return;
            }
            var deck=instruments?instruments.deck:null;
            native=false;
            if(deck==null || deck.page==FlightDeck.Page.Auto)
            {
                if(selected && TargetPicture())
                {
                    radarOn=false;
                    native=true;
                    Show(feed.targetTexture);
                }
                else ShowRadar(selected);
                return;
            }
            radarOn=false;
            if(deck!=null && deck.Plot)
            {
                if(!plot)plot=Sheet("FS72 Ground track");
                press ??= new PagePress(InstrumentPanel.ScopeHeight);
                press.Collect();
                if(press.Ready && (Time.unscaledTime>=plotAt || !display || display.mainTexture!=plot))
                {
                    var data=history ??= new InstrumentPanel.Plot();
                    deck.Copy(data);
                    press.Start(plot,p=>p.Navigation(data));
                    plotAt=Time.unscaledTime+.03f;
                }
                Show(plot);
                return;
            }
            if(!chin || chin.IsDetached() || chin.hitPoints<=0)
            {
                if(display)Release();
                return;
            }
            if((Time.unscaledTime<next && display && display.mainTexture==picture) || !Camera.main)return;
            next=Time.unscaledTime+(Time.smoothDeltaTime<.019f?.015f:.03f);      // the scene is drawn once more for this: with every frame while there is time for it
            if(!standby)
            {
                var rig=new GameObject("Gyrfalcon chin video"){hideFlags=HideFlags.HideAndDontSave};
                standby=rig.AddComponent<Camera>();
                standby.enabled=false;
                picture=new RenderTexture(720,405,24,RenderTextureFormat.ARGB32)
                {
                    name="Gyrfalcon forward view",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
                };
                legend=new Texture2D(InstrumentPanel.LegendWidth,InstrumentPanel.LegendHeight,TextureFormat.RGBA32,false) {name="Gyrfalcon forward video legends"};
                strip=new Color32[InstrumentPanel.LegendWidth*InstrumentPanel.LegendHeight];
                ink=new Texture2D(48,48,TextureFormat.RGBA32,false) {name="Gyrfalcon forward video reticle"};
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
            standby.transform.SetPositionAndRotation(root.TransformPoint(new Vector3(0,-.72f,11.46f)),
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

        bool TargetPicture()
        {
            if(!chin || chin.IsDetached() || chin.hitPoints<=0 || !optics ||
                aircraft.targetCam!=optics || !aircraft.Player || !aircraft.Player.IsLocalPlayer)return false;
            if(!feed)feed=Fields.Get<Camera>(optics,"cam");
            if(!feed)return false;
            // The game ignores selected units while this one camera is in
            // landing mode. Hand it back to native target mode on this local
            // instance only. Its own controller still draws the whole image.
            if(Fields.Get<TargetCam.CamMode>(optics,"currentMode")==TargetCam.CamMode.landingMode)
            {
                borrowedLanding=true;
                optics.CancelTarget();
                Fields.Set(optics,"currentMode",TargetCam.CamMode.targetForward);
                optics.SetTargetCam();
            }
            return feed.isActiveAndEnabled && feed.targetTexture && feed.targetTexture.IsCreated();
        }

        void ReturnLandingCamera()
        {
            borrowedLanding=false;
            if(!feed || !optics || aircraft.targetCam!=optics || !aircraft.Player ||
                !aircraft.Player.IsLocalPlayer || aircraft.disabled || aircraft.HasEjected() ||
                (aircraft.gearState!=LandingGear.GearState.Extending &&
                 aircraft.gearState!=LandingGear.GearState.LockedExtended) ||
                Fields.Get<TargetCam.CamMode>(optics,"currentMode")==TargetCam.CamMode.landingMode)return;
            optics.CancelTarget();
            optics.SetLandingCam();
        }

        static Texture2D Sheet(string name)
        {
            var sheet=new Texture2D(InstrumentPanel.Width,InstrumentPanel.ScopeHeight,TextureFormat.RGBA32,true)
            {
                name=name,filterMode=FilterMode.Trilinear,wrapMode=TextureWrapMode.Clamp,anisoLevel=4,mipMapBias=-.45f
            };
            // Dark until the first drawing arrives a frame or two later.
            sheet.SetPixelData(new Color32[InstrumentPanel.Width*InstrumentPanel.ScopeHeight],0);
            sheet.Apply(true);
            return sheet;
        }

        void ShowRadar(bool waiting)
        {
            if(!radar)radar=Sheet("FS72 Radar");
            press ??= new PagePress(InstrumentPanel.ScopeHeight);
            press.Collect();
            // The scope is only sampled while no drawing is reading it.
            if(press.Ready && (!radarOn || waiting!=pending || Time.unscaledTime>=radarAt))
            {
                var data=scope ??= new RadarScope();
                data.Sample(aircraft,waiting);
                pending=waiting;
                press.Start(radar,p=>p.Radar(data));
                radarAt=Time.unscaledTime+.03f;
            }
            radarOn=true;
            Show(radar);
        }

        void Mark(int x,int y,int w,int h)=>Graphics.CopyTexture(ink,0,0,0,0,w,h,picture,0,0,x,y);

        void Show(Texture t)
        {
            if(!display)
            {
                display=new Material(dark){name="FS72 video"};
                display.color=new Color(.11f,.11f,.11f);
                display.SetFloat("_Smoothness",0);
                // Direct sun would lay a grey film over the picture. The other pages do the same.
                if(display.HasProperty("_SpecularHighlights"))
                {
                    display.SetFloat("_SpecularHighlights",0);
                    display.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                }
                display.EnableKeyword("_EMISSION");
                brightness=0;
                screen.sharedMaterial=display;
            }
            float level=instruments && instruments.deck!=null?instruments.deck.brightness:1;
            if(brightness!=level)
            {
                brightness=level;
                display.SetColor("_EmissionColor",Color.white*(.63f*level));
            }
            if(display.mainTexture==t)return;
            // The center quad is on the airframe centerline. Preserve the
            // native 3:2 picture and all of its edge labels on the 16:9 panel.
            float width=Mathf.Min(1f,t.width*9f/(t.height*16f));
            screen.transform.localScale=new Vector3(width,1,1);
            display.mainTexture=t;
            if(display.HasProperty("_BaseMap"))display.SetTexture("_BaseMap",t);
            display.SetTexture("_EmissionMap",t);
        }

        void Release()
        {
            if(screen)screen.transform.localScale=Vector3.one;
            if(screen && screen.sharedMaterial==display)screen.sharedMaterial=dark;
            if(standby)
            {
                standby.targetTexture=null;
                Destroy(standby.gameObject);
                standby=null;
            }
            if(plot){Destroy(plot);plot=null;history=null;plotAt=0;}
            if(radar){Destroy(radar);radar=null;scope=null;radarAt=0;}
            if(legend){Destroy(legend);legend=null;strip=null;lastHeight=int.MinValue;lastHeading=-1;}
            if(ink){Destroy(ink);ink=null;}
            if(picture){picture.Release();Destroy(picture);picture=null;}
            if(display){Destroy(display);display=null;}
            native=radarOn=false;
        }
        void OnDisable()=>Release();
    }
}
