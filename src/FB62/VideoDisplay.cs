using System;
using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;

namespace FB62
{
    // Passive display only. The game owns the native camera, its overlays and
    // its mode changes. The local standby view is an independent chin camera.
    public sealed class VideoDisplay : MonoBehaviour
    {
        public MeshRenderer screen;
        public UnitPart chin;
        public TargetCam optics;
        public bool native;
        public int frames;
        Aircraft aircraft;
        Camera feed, standby;
        Material display, dark;
        RenderTexture picture;
        InstrumentPanel pen;
        Texture2D legend, ink;
        Color32[] strip;
        int lastHeight = int.MinValue, lastHeading = -1;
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
            // Give both native video directions their own clear optical origins.
            void Mount(string field,Vector3 point)
            {
                var old=Fields.Get<Transform>(optics,field);
                var node=new GameObject("FB62_"+field).transform;
                node.SetParent(a.transform,false);
                node.localPosition=point;
                node.rotation=old?old.rotation:a.transform.rotation;
                Fields.Set(optics,field,node);
            }
            Mount("camMountForward", new Vector3(0,-1.3f,12f));
            Mount("camMountRear", new Vector3(0,-1.27f,-6.54f));
            // Position the landing view outside the new nose skin.
            var spot=new GameObject("FB62_LandingView").transform;
            spot.SetParent(a.transform,false);
            Fields.Set(optics,"camMountLanding",spot);
            spot.SetPositionAndRotation(a.transform.TransformPoint(new Vector3(0,-1.31f,12.65f)),
                a.transform.rotation*Quaternion.Euler(12,0,0));
        }

        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            dark=screen.sharedMaterial;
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
                var rig=new GameObject("Caracal chin video"){hideFlags=HideFlags.HideAndDontSave};
                standby=rig.AddComponent<Camera>();
                standby.enabled=false;
                picture=new RenderTexture(720,405,24,RenderTextureFormat.ARGB32)
                {
                    name="Caracal forward view",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
                };
                legend=new Texture2D(InstrumentPanel.LegendWidth,InstrumentPanel.LegendHeight,TextureFormat.RGBA32,false) {name="Caracal forward video legends"};
                strip=new Color32[InstrumentPanel.LegendWidth*InstrumentPanel.LegendHeight];
                ink=new Texture2D(48,48,TextureFormat.RGBA32,false) {name="Caracal forward video reticle"};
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
            standby.transform.SetPositionAndRotation(root.TransformPoint(new Vector3(0,-1.14f,11.12f)),
                root.rotation*Quaternion.Euler(17,0,0));
            standby.ResetWorldToCameraMatrix();
            standby.ResetProjectionMatrix();
            standby.ResetCullingMatrix();
            var old=RenderTexture.active;
            try { standby.Render(); }
            finally { RenderTexture.active=old; }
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
            frames++;
            Show(picture);
        }

        void Mark(int x,int y,int w,int h)=>Graphics.CopyTexture(ink,0,0,0,0,w,h,picture,0,0,x,y);

        void Show(Texture t)
        {
            if(!display)
            {
                display=new Material(dark){name="FB62 video"};
                display.color=new Color(.11f,.11f,.11f);
                display.SetFloat("_Smoothness",0);
                // Direct sun would lay a grey film over the picture. The other pages do the same.
                if(display.HasProperty("_SpecularHighlights"))
                {
                    display.SetFloat("_SpecularHighlights",0);
                    display.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                }
                display.EnableKeyword("_EMISSION");
                display.SetColor("_EmissionColor",Color.white*.63f);
                screen.sharedMaterial=display;
            }
            if(display.mainTexture==t)return;
            // The video quad is centered on its own pivot. Preserve the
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
            if(legend){Destroy(legend);legend=null;strip=null;lastHeight=int.MinValue;lastHeading=-1;}
            if(ink){Destroy(ink);ink=null;}
            if(picture){picture.Release();Destroy(picture);picture=null;}
            if(display){Destroy(display);display=null;}
            native=false;
        }
        // The camera can swivel across the belly. Suppress only our own attached
        // renderers for this optical pass, preserving prior visibility and damage.
        public int clearPasses;
        readonly List<Renderer> hidden=new List<Renderer>();
        readonly List<Renderer> batch=new List<Renderer>();
        Camera drawing;
        void Begin(Camera camera)
        {
            if(drawing || !camera || !aircraft || !aircraft.targetCam)return;
            if(!feed)feed=Fields.Get<Camera>(aircraft.targetCam,"cam");
            if(camera!=feed && camera!=standby)return;
            drawing=camera;
            foreach(var part in aircraft.GetAllParts())
            {
                if(!part || part.IsDetached())continue;
                part.GetComponentsInChildren<Renderer>(false,batch);
                foreach(var r in batch)
                {
                    if(!r || !r.enabled || r.forceRenderingOff)continue;
                    hidden.Add(r);
                    r.forceRenderingOff=true;
                }
            }
            if(hidden.Count>0)clearPasses++;
        }
        void End(Camera camera)
        {
            if(camera!=drawing)return;
            foreach(var r in hidden)if(r)r.forceRenderingOff=false;
            hidden.Clear();
            drawing=null;
        }
        void BeginSRP(ScriptableRenderContext ctx,Camera cam)=>Begin(cam);
        void EndSRP(ScriptableRenderContext ctx,Camera cam)=>End(cam);
        void OnEnable()
        {
            Camera.onPreCull+=Begin;
            Camera.onPostRender+=End;
            RenderPipelineManager.beginCameraRendering+=BeginSRP;
            RenderPipelineManager.endCameraRendering+=EndSRP;
        }
        void OnDisable()
        {
            Camera.onPreCull-=Begin;
            Camera.onPostRender-=End;
            RenderPipelineManager.beginCameraRendering-=BeginSRP;
            RenderPipelineManager.endCameraRendering-=EndSRP;
            End(drawing);
            Release();
        }
    }
}
