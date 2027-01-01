using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using Unity.Collections;
using UnityEngine;

namespace KC46
{
    // FRAME OF THE GLASS (lanes glass and pages).
    //   Page, Touch, Tanker, canvas sizes    InstrumentPanel.cs. InstrumentPanel.Draw(Page,Readings) is the only entrance to every page.
    //   Big faces 0-3                        texture 1280 x 960 = tall page 720 x 960 at the left + side window 560 x 960 at the right, each with
    //                                        its own page, keys and refresh time.
    //   Other faces                          one page of their own size: touch 480 x 408, standby 320 x 320, panorama 960 x 384, boom 928 x 576, operator 896 x 576.
    //   void Fuel/Aar/Load/Status(Readings)  tall pages.  void Sensor/Overview/Receivers(Readings), partial void FuelStrip(Readings): side windows.
    //   partial void Panorama/BoomView/ArsOffload/ArsReceivers(Readings)   operator faces.
    //   Picture(x,y,w,h)                     leaves the window of the camera picture on a page. IFeed lays the picture in.
    //   Readings r (GlassPanel.cs) and Tanker tanker (InstrumentPanel.cs) are filled here, on the main thread, while the worker is idle.

    /// <summary>Source of the camera picture, implemented by VideoDisplay.</summary>
    internal interface IFeed
    {
        /// <summary>After an upload of a face with a camera window. x, y, w, h in pixels of the whole face. Returns the texture to show, null = no picture yet.</summary>
        Texture Compose(int face,Texture2D page,int x,int y,int w,int h);
        /// <summary>The face shows no camera page any more.</summary>
        void Drop(int face);
    }

    /// <summary>
    /// Drives the thirteen display faces of the local player's KC-46. The main thread fills one set of readings, a worker thread
    /// draws one page at a time, the main thread uploads it one or more frames later: never more than one upload in a frame.
    /// Face, engine and part references are serialized with the inactive prefab, so each spawned aircraft has its own.
    /// Aircraft of other players and of the AI allocate no texture, no material and no thread.
    /// </summary>
    public sealed partial class Displays : MonoBehaviour
    {
        // Order of Cockpit.Faces. Main panel, pedestal, standby horizon, then the six faces of the boom operators.
        static readonly string[] Names={"ScreenL","ScreenLI","ScreenRI","ScreenR","ScreenCduL","ScreenCduR","ScreenSys","ScreenPan1","ScreenPan2","ScreenBoom1","ScreenBoom2","ScreenArs1","ScreenArs2"};
        static readonly Page[] First={Page.Flight,Page.Map,Page.Engines,Page.Flight,Page.Offload,Page.Control,Page.Standby,Page.Panorama,Page.Panorama,Page.BoomView,Page.BoomView,Page.ArsOffload,Page.ArsReceivers},
            FirstSide={Page.Rcvr,Page.Camera,Page.FuelStrip,Page.MapStrip};
        // Refresh period in seconds while seated, by page.
        static readonly float[] Period={.015f,.03f,.05f,.1f,.05f,.1f,.1f,.05f,.1f,.1f,.03f,.03f,.05f,.1f,.1f,.1f,.03f,.1f,.1f,.1f,.1f};       // seconds between two drawings of each page in the order of Page: flight with every frame, maps and needles fast, lists ten times a second
        internal const int Front=7;                                 // faces the pilots can touch
        const int Large=4,Operator=9;                               // the four big faces, the first boom camera face
        const float Reading=3f;                                     // metres within which the operator faces are kept up to date
        static string[] EngineSlots=>Readings.EngineSlots;
        static readonly float[] Levels={.16f,.30f,.50f,.74f,1f};    // emission of the five brightness steps
        const float SeeOutside=40f;                                 // metres from which an outside camera still gets live pages

        public MeshRenderer[] faces;
        public Vector3[] centres;
        public Quaternion[] turns;
        public Turbojet[] jets;
        public UnitPart[] owners;

        sealed class Face
        {
            internal MeshRenderer renderer;
            internal CockpitFace shape;
            internal Page page,side;                                // side only on the big faces
            internal float due,sideDue;
            internal Texture2D picture;                             // the whole face; its copy in memory keeps the window that is not redrawn
            internal Material material;
            // Keys of both windows in pixels of the face: those of the page first, those of the side window from sideFrom on.
            internal readonly InstrumentPanel.Zone[] zones=new InstrumentPanel.Zone[96];
            internal int zoneCount,sideCount;
            internal bool dark,sideDark,drawn;
            internal int viewX,viewY,viewW,viewH;                   // window of the camera picture, viewW 0 = none
            internal bool viewSide;
        }
        Face[] glass;
        Aircraft aircraft;
        VideoDisplay video;
        IFeed feed;
        int brightness=3,aimed=-1;
        Touch finger;
        float range=80,ignitionUntil=-1;
        internal bool Seated {get;private set;}
        /// <summary>Lamps of the front panel, set with every sample of the readings. 0 without power.</summary>
        internal int Lamps {get;private set;}
        internal float Gain=>Levels[brightness];

        // ---- worker ----
        /// <summary>
        /// One page in work: its own canvas, its own copy of the readings, its own worker thread. Several run side by side, so that the pages
        /// that move keep pace with the frames like the game's own screens. The worker also puts the finished page into the memory of the texture.
        /// </summary>
        sealed class Lane
        {
            internal readonly InstrumentPanel panel=new InstrumentPanel();
            internal readonly Readings data=new Readings();
            internal readonly AutoResetEvent go=new AutoResetEvent(false);
            internal Thread painter;
            internal volatile int stage;                            // 0 free, 1 drawing, 2 ready for upload
            internal volatile Exception fault;
            internal int job;                                       // picture in work
            internal bool side;internal int wide,at;                // window of a wide face: width of its texture, first column
            internal Page page;
            internal Unity.Collections.NativeArray<Color32> target; // memory of the texture, none before the first picture
            internal bool placed;                                   // the worker has filled it
        }
        const int Lanes=3;
        Lane[] lanes;
        Lane lane;                                                  // the one in hand, see Update
        Readings readings;                                          // filled on the main thread, copied into the lane with every page
        volatile bool stop;
        internal long pagesDrawn;                                   // read by the in-game check

        internal static void Install(Aircraft a)
        {
            var d=a.gameObject.AddComponent<Displays>();
            var table=Cockpit.Faces;
            if(table.Length!=Names.Length)throw new InvalidOperationException("KC46 display table has "+table.Length+" faces");
            d.faces=new MeshRenderer[table.Length];d.centres=new Vector3[table.Length];d.turns=new Quaternion[table.Length];
            for(int i=0;i<table.Length;i++)
            {
                if(table[i].name!=Names[i])throw new InvalidOperationException("KC46 display order: "+table[i].name);
                if(!Model.Screens.TryGetValue(Names[i],out var face) || !face)throw new InvalidOperationException("KC46 display missing: "+Names[i]);
                // Kept in the frame of the mesh, so aiming stays exact when the cockpit part moves or is unparented.
                d.faces[i]=face;
                d.centres[i]=face.transform.InverseTransformPoint(a.transform.TransformPoint(table[i].centre));
                float apart=Vector3.Distance(d.centres[i],face.localBounds.center);
                if(apart>.03f)Debug.LogError($"[KC46] Cockpit.g.cs is not from this art: {Names[i]} is {apart*1000:0} mm away, touch will miss");
                d.turns[i]=Quaternion.Inverse(face.transform.rotation)*a.transform.rotation*Quaternion.LookRotation(-table[i].normal,table[i].up);
            }
            d.jets=new Turbojet[EngineSlots.Length];d.owners=new UnitPart[EngineSlots.Length];
            foreach(var jet in a.GetComponentsInChildren<Turbojet>(true))
            {
                var part=jet.GetComponentInParent<UnitPart>(true);
                int i=part?Array.IndexOf(EngineSlots,part.name):-1;
                if(i<0)continue;
                if(d.jets[i])throw new InvalidOperationException("Two engines on "+part.name);
                d.jets[i]=jet;d.owners[i]=part;
            }
            for(int i=0;i<EngineSlots.Length;i++)if(!d.jets[i])throw new InvalidOperationException("KC46 engine display: no engine on "+EngineSlots[i]);
        }

        // References are taken while the aircraft is still one hierarchy. In flight the game unparents its parts.
        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            video=GetComponent<VideoDisplay>();
            feed=GetComponent<IFeed>();
            Bind();
        }

        bool Mine=>aircraft && GameManager.GetLocalAircraft(out var local) && local==aircraft;

        void Begin()
        {
            glass=new Face[faces.Length];
            for(int i=0;i<glass.Length;i++)
                glass[i]=new Face{renderer=faces[i],shape=Cockpit.Faces[i],page=First[i],side=i<Large?FirstSide[i]:Page.Camera,due=Time.unscaledTime,sideDue=Time.unscaledTime};
            readings=new Readings();
            lanes=new Lane[Lanes];
            for(int i=0;i<Lanes;i++)
            {
                lane=lanes[i]=new Lane();
                lane.painter=new Thread(Paint){IsBackground=true,Name="KC46 glass "+(i+1),Priority=System.Threading.ThreadPriority.BelowNormal};
                lane.painter.Start(lane);
            }
        }

        void Paint(object work)
        {
            var l=(Lane)work;
            while(true)
            {
                l.go.WaitOne();
                if(stop)return;
                try
                {
                    l.panel.Draw(l.page,l.data);
                    l.panel.Shrink();
                    if(l.target.IsCreated){Paste(l);l.placed=true;}
                }
                catch(Exception e){l.fault=e;}                      // reported on the main thread, see Collect
                l.stage=2;
            }
        }

        // inside = cockpit view. The game ties that view to the pilot's seat, five metres from the operators' station: a player comes to
        // the station with the controlled or the free camera of the game's camera panel, so nearOperator counts in every view.
        bool inside,online,nearOperator;
        void Update()
        {
            if(!Mine){Seated=nearOperator=false;return;}
            Limit();
            inside=CameraStateManager.cameraMode==CameraMode.cockpit;
            var eye=Camera.main;
            if(!inside && (!eye || !faces[0] || (eye.transform.position-faces[0].transform.position).sqrMagnitude>SeeOutside*SeeOutside)){Seated=nearOperator=false;return;}
            nearOperator=eye && faces[Operator] && Near(eye.transform.position,Operator);
            if(glass==null)Begin();
            online=aircraft.cockpit && !aircraft.cockpit.IsDetached() && aircraft.cockpit.hitPoints>0;
            Seated=inside && online;
            Keys(Seated);
            foreach(var l in lanes)if(l.stage==2){lane=l;Collect();}
            foreach(var l in lanes)if(l.stage==0){lane=l;Send();}
        }
        // The face, not the pivot of its mesh, which is somewhere in the cockpit.
        bool Near(Vector3 eye,int face)=>(faces[face].transform.TransformPoint(centres[face])-eye).sqrMagnitude<Reading*Reading;

        /// <summary>This window of the face is being drawn now.</summary>
        bool Busy(int face,bool side){foreach(var l in lanes)if(l.stage!=0 && l.job==face && l.side==side)return true;return false;}
        void Send()
        {
            float now=Time.unscaledTime,worst=0;
            int pick=-1;bool side=false;
            for(int i=0;i<glass.Length;i++)
            {
                var f=glass[i];
                if(!f.renderer || i>=Front && f.drawn && !nearOperator && (online || f.dark))continue;
                for(int w=0;w<(i<Large?2:1);w++)
                {
                    float due=w==0?f.due:f.sideDue;
                    if(Busy(i,w==1) || due>now || !online && (w==0?f.dark:f.sideDark))continue;
                    float late=1+(now-due)/Every(i,w==0?f.page:f.side);
                    if(late>worst){worst=late;pick=i;side=w==1;}
                }
            }
            if(pick<0)return;
            var face=glass[pick];
            lane.job=pick;lane.side=side;lane.page=side?face.side:face.page;
            float next=now+Every(pick,lane.page);
            if(side){face.sideDue=next;face.sideDark=!online;}
            else{face.due=next;face.dark=!online;face.drawn=true;}
            readings.dark=!online;
            if(online)Sample(now);else Lamps=0;
            readings.nativeFeed=video && video.native;readings.targetFeed=readings.nativeFeed && video.target;
            lane.panel.hover=pick==aimed?finger:Touch.None;
            lane.target=face.picture?face.picture.GetRawTextureData<Color32>():default;lane.placed=false;
            lane.at=side?InstrumentPanel.TallW:0;lane.wide=face.picture?face.picture.width:0;
            Snapshot<Readings>.Copy(readings,lane.data);
            Snapshot<Tanker>.Copy(boomData,lane.panel.tanker);
            lane.stage=1;
            lane.go.Set();
        }
        /// <summary>Seconds between two drawings. The displays on the far side of the cockpit are redrawn half as often, those that are only
        /// seen from outside a sixth as often.</summary>
        float Every(int face,Page page)=>Period[(int)page]*(face==2||face==3?2:1)*(inside || nearOperator && face>=Front?1:6);

        const float Retry=5;
        readonly bool[] reported=new bool[Enum.GetValues(typeof(Page)).Length];
        void Collect()
        {
            var face=glass[lane.job];
            if(lane.fault!=null)
            {
                // A page error must be seen in the log, once for each page. The face keeps its last picture and is drawn again
                // after a few seconds, or at once when the pilot picks another page.
                if(!reported[(int)lane.page])
                {
                    reported[(int)lane.page]=true;
                    Debug.LogError("[KC46] display page "+lane.page+" on "+Names[lane.job]+" failed, trying again every "+Retry+" s");
                    Debug.LogException(lane.fault);
                }
                lane.fault=null;
                if(lane.side)face.sideDue=Time.unscaledTime+Retry;else face.due=Time.unscaledTime+Retry;
                lane.stage=0;
                return;
            }
            // A page that the pilot has left meanwhile is not shown any more.
            if(face.renderer && lane.page==(lane.side?face.side:face.page))
            {
                bool big=lane.job<Large;
                int w=big?InstrumentPanel.TallW+InstrumentPanel.SideW:lane.panel.Width,h=lane.panel.Height,at=lane.side?InstrumentPanel.TallW:0;
                if(!face.material)Connect(face,w,h);
                if(!lane.placed){lane.target=face.picture.GetRawTextureData<Color32>();lane.wide=w;lane.at=at;Paste(lane);}
                face.picture.Apply(false);
                Zones(face,at);
                if(lane.panel.viewW>0){face.viewX=lane.panel.viewX+at;face.viewY=lane.panel.viewY;face.viewW=lane.panel.viewW;face.viewH=lane.panel.viewH;face.viewSide=lane.side;}
                else if(face.viewW>0 && face.viewSide==lane.side){face.viewW=0;feed?.Drop(lane.job);}
                Texture shown=null;
                if(face.viewW>0 && !lane.data.dark && feed!=null)shown=feed.Compose(lane.job,face.picture,face.viewX,face.viewY,face.viewW,face.viewH);
                Light(face,lane.job,shown?shown:face.picture);
                pagesDrawn++;
            }
            lane.stage=0;
        }
        /// <summary>Copies the page with its smaller levels into the memory of the face texture. Every level of a big face is divided at the same place.</summary>
        static void Paste(Lane l)
        {
            var panel=l.panel;var target=l.target;
            if(l.wide==panel.Width)
            {
                if(target.Length!=panel.Pixels.Length)throw new InvalidOperationException("KC46 page size on "+Names[l.job]);
                target.CopyFrom(panel.Pixels);
                return;
            }
            int from=0,to=0,w=panel.Width,h=panel.Height,all=l.wide,at=l.at;
            for(int level=0;level<InstrumentPanel.Mips;level++)
            {
                for(int row=0;row<h;row++)Unity.Collections.NativeArray<Color32>.Copy(panel.Pixels,from+row*w,target,to+row*all+at,w);
                from+=w*h;to+=all*h;w>>=1;h>>=1;all>>=1;at>>=1;
            }
        }
        void Zones(Face face,int at)
        {
            int keep=lane.side?face.zoneCount-face.sideCount:0,rest=lane.side?0:face.sideCount,fresh=lane.panel.zoneCount;
            if(!lane.side && rest>0)Array.Copy(face.zones,face.zoneCount-rest,face.zones,fresh,rest);        // keys of the side window move behind the new ones
            for(int i=0;i<fresh;i++)
            {
                var z=lane.panel.zones[i];z.x+=(short)at;
                face.zones[keep+i]=z;
            }
            if(lane.side)face.sideCount=fresh;
            face.zoneCount=keep+fresh+rest;
        }

        void Light(Face face,int index,Texture shown)
        {
            if(face.material.mainTexture!=shown)
            {
                face.material.mainTexture=shown;
                if(face.material.HasProperty("_BaseMap"))face.material.SetTexture("_BaseMap",shown);
                face.material.SetTexture("_EmissionMap",shown);
            }
            face.material.SetColor("_EmissionColor",Color.white*(Gain*(index==aimed?1.15f:1f)));
        }
        /// <summary>Faces go back to their own texture before the camera picture is destroyed. An empty emission map would glow white.</summary>
        internal void Forget(Texture lost)
        {
            if(glass==null)return;
            foreach(var f in glass)
            {
                if(!f.material || f.material.mainTexture!=lost)continue;
                f.material.mainTexture=f.picture;
                if(f.material.HasProperty("_BaseMap"))f.material.SetTexture("_BaseMap",f.picture);
                f.material.SetTexture("_EmissionMap",f.picture);
            }
        }
        /// <summary>A face shows the camera page, so the camera has to run.</summary>
        internal bool WantsVideo
        {
            get
            {
                if(glass==null)return false;
                if(nearOperator && online)return true;              // the operators' faces count from their own room only, in every view
                if(!Seated)return false;
                for(int i=0;i<Large;i++)if(glass[i].side==Page.Camera)return true;
                return false;
            }
        }

        static Texture2D Picture(Face face,int w,int h)=>new Texture2D(w,h,TextureFormat.RGBA32,InstrumentPanel.Mips,false)
        {
            name="KC46_"+face.shape.name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.45f
        };
        // Lit material with an emission map, the two-keyword variant that the player build contains for native displays.
        static void Connect(Face face,int w,int h)
        {
            var tex=Picture(face,w,h);
            var mat=new Material(face.renderer.sharedMaterial){name="KC46_"+face.shape.name};
            var tint=new Color(.28f,.28f,.28f);                     // low reflectance keeps contrast against a bright sky
            mat.color=tint;
            mat.mainTexture=tex;
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",tint);
            if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",tex);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.09f);
            if(!mat.HasProperty("_EmissionMap") || !mat.HasProperty("_EmissionColor"))throw new InvalidOperationException("KC46 display material has no emission: "+mat.shader.name);
            mat.EnableKeyword("_EMISSION");
            if(mat.HasProperty("_SpecularHighlights"))
            {
                mat.SetFloat("_SpecularHighlights",0);
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            }
            mat.SetTexture("_EmissionMap",tex);
            // The two windows of a big face are drawn one after the other: until then the other half is black.
            var memory=tex.GetRawTextureData<Color32>();
            for(int i=0;i<memory.Length;i++)memory[i]=new Color32(0,1,1,255);
            face.picture=tex;face.material=mat;
            face.renderer.sharedMaterial=mat;
        }

        void OnDestroy()
        {
            stop=true;
            bool late=false;                                        // a page still being drawn writes into its texture: then that memory stays until the game ends
            if(lanes!=null)
            {
                foreach(var l in lanes)l.go.Set();
                foreach(var l in lanes)if(l.painter.Join(200))l.go.Dispose();else late=true;
            }
            if(glass==null)return;
            foreach(var f in glass)
            {
                if(f.picture && !late)Destroy(f.picture);
                if(f.material)Destroy(f.material);
            }
        }

        // ---- touch ----
        // Hold Right Ctrl: the point in the middle of the view (or the free mouse pointer) is the finger. The key under it lights up,
        // the middle mouse button presses it. The line keys beside the two control displays work like the line they point at.
        // Right Ctrl with 1, 2, 4, 5 steps the tall pages of the four big displays from left to right, with 6, 7, 8, 9 their side
        // windows, 3 the brightness, 0 restores all faces.
        static readonly KeyCode[] TallKeys={KeyCode.Alpha1,KeyCode.Alpha2,KeyCode.Alpha4,KeyCode.Alpha5},SideKeys={KeyCode.Alpha6,KeyCode.Alpha7,KeyCode.Alpha8,KeyCode.Alpha9};
        void Keys(bool online)
        {
            bool armed=online && Application.isFocused && Time.timeScale>0 && Input.GetKey(KeyCode.RightControl) &&
                !DynamicMap.mapMaximized && !RadialMenuMain.IsInUse();
            int face=-1;
            bool side=false;
            var touch=Touch.None;
            if(armed)
            {
                var state=SceneSingleton<CameraStateManager>.i;
                var overlay=state?state.cockpitCamRender:null;
                var eye=overlay && overlay.isActiveAndEnabled?overlay:Camera.main;
                if(eye)
                {
                    var pointer=Cursor.visible && Cursor.lockState!=CursorLockMode.Locked?Input.mousePosition:new Vector3(Screen.width*.5f,Screen.height*.5f);
                    face=Aim(eye.ScreenPointToRay(pointer),out touch,out side);
                }
            }
            if(face!=aimed || touch!=finger)
            {
                if(aimed>=0)Redraw(aimed);
                aimed=face;finger=touch;
                if(face>=0)Redraw(face);
            }
            if(ignitionUntil>0 && Time.unscaledTime>ignitionUntil)ignitionUntil=-1;
            if(!armed)return;
            if(Input.GetMouseButtonDown(2) && face>=0)
            {
                if(touch!=Touch.None)Press(face,touch);
                else Step(face,side);
            }
            for(int i=0;i<Large;i++)
            {
                if(Input.GetKeyDown(TallKeys[i]))Step(i,false);
                if(Input.GetKeyDown(SideKeys[i]))Step(i,true);
            }
            if(Input.GetKeyDown(KeyCode.Alpha3)){brightness=(brightness+Levels.Length-1)%Levels.Length;Refresh();}
            if(Input.GetKeyDown(KeyCode.Alpha0))
            {
                for(int i=0;i<glass.Length;i++){glass[i].page=First[i];if(i<Large)glass[i].side=FirstSide[i];}
                brightness=3;range=80;Refresh();
            }
        }
        void Redraw(int i){glass[i].due=glass[i].sideDue=0;}
        /// <summary>The camera has its first picture: the pages with a window for it are drawn at once.</summary>
        internal void RedrawPictures(){foreach(var f in glass)if(f.viewW>0){if(f.viewSide)f.sideDue=0;else f.due=0;}}
        void Refresh(){for(int i=0;i<glass.Length;i++)Redraw(i);}

        /// <summary>Next page of one window of a big display.</summary>
        void Step(int i,bool side)
        {
            if(i>=Large)return;
            var f=glass[i];
            if(side){f.side=Page.Camera+(f.side-Page.Camera+1)%SidePages;f.sideDue=0;}
            else{f.page=(Page)(((int)f.page+1)%TallPages);f.due=0;}
        }
        const int TallPages=(int)Page.Camera,SidePages=Page.Control-Page.Camera;

        // Lit faces in front of the panel plane of Cockpit.g.cs, metres (cabin.py, L.corners). The big displays have no keys on their frames.
        static readonly float[] GlassProud={.0068f,.0068f,.0068f,.0068f,.0075f,.0075f,.0070f};
        // Line keys beside the control displays (cabin.py, forward_deck): six on each side, metres from the middle of the face, and their
        // tops in front of the panel plane.
        const int Cdu=4;
        const float LineX=.0645f,LineTop=.0310f,LineStep=.0124f,LineHalfX=.00525f,LineHalfY=.0034f,LineProud=.0095f;
        const int Lines=6;

        /// <summary>Front face under the ray and the key on it. Uses the generated face table and the page as it is drawn now.</summary>
        internal int HitTest(Ray ray,out Touch touch)=>Aim(ray,out touch,out _);
        int Aim(Ray ray,out Touch touch,out bool side)
        {
            touch=Touch.None;side=false;
            int hit=-1;float nearest=3f;                            // metres
            for(int i=0;i<Front;i++)
            {
                var f=glass[i];
                if(!f.renderer)continue;
                var frame=f.renderer.transform;
                var turn=frame.rotation*turns[i];
                var into=turn*Vector3.forward;
                float den=Vector3.Dot(into,ray.direction);
                if(den<=.05f)continue;                              // seen from behind or edge on
                Vector3 centre=frame.TransformPoint(centres[i]),right=turn*Vector3.right,up=turn*Vector3.up;
                float t=Vector3.Dot(centre-ray.origin,into)/den;
                if(i==Cdu || i==Cdu+1)
                {
                    var q=ray.GetPoint(t-LineProud/den)-centre;
                    int line=Line(Vector3.Dot(q,right),Vector3.Dot(q,up),out bool toRight);
                    if(line>=0 && t<nearest)
                    {
                        nearest=t;hit=i;side=false;
                        touch=f.picture?InstrumentPanel.Find(f.zones,f.zoneCount,f.picture.width*(toRight?.95f:.05f),f.picture.height*(.5f+(LineTop-line*LineStep)/f.shape.size.y)):Touch.None;
                        continue;
                    }
                }
                t-=GlassProud[i]/den;
                if(t<=0 || t>=nearest)continue;
                var p=ray.GetPoint(t)-centre;
                float u=Vector3.Dot(p,right)/f.shape.size.x+.5f,v=Vector3.Dot(p,up)/f.shape.size.y+.5f;
                if(u<0 || u>=1 || v<0 || v>=1)continue;
                nearest=t;hit=i;
                side=i<Large && f.picture && u*f.picture.width>=InstrumentPanel.TallW;
                touch=f.picture?InstrumentPanel.Find(f.zones,f.zoneCount,u*f.picture.width,v*f.picture.height):Touch.None;
            }
            return hit;
        }
        /// <summary>Line key at a place in the plane of the keys, -1 = none.</summary>
        static int Line(float x,float y,out bool toRight)
        {
            toRight=x>0;
            if(Mathf.Abs(Mathf.Abs(x)-LineX)>LineHalfX+.001f)return -1;
            int line=Mathf.RoundToInt((LineTop-y)/LineStep);
            return line>=0 && line<Lines && Mathf.Abs(LineTop-line*LineStep-y)<=LineHalfY+.001f?line:-1;
        }

        /// <summary>One press. Every aircraft action is the native call behind the matching key of the game.</summary>
        internal void Press(int index,Touch touch)
        {
            var f=glass[index];
            Redraw(index);glass[Cdu].due=glass[Cdu+1].due=0;            // both control pages show the new state
            if(touch>=Touch.Pfd && touch<=Touch.Status){if(index<Large)f.page=Page.Flight+(touch-Touch.Pfd);return;}
            if(touch>=Touch.Cam && touch<=Touch.FuelSide){if(index<Large)f.side=Page.Camera+(touch-Touch.Cam);return;}
            switch(touch)
            {
                case Touch.RangeUp:range=Mathf.Min(320,range*2);return;
                case Touch.RangeDown:range=Mathf.Max(10,range*.5f);return;
                case Touch.Dimmer:brightness=Mathf.Max(0,brightness-1);Refresh();return;
                case Touch.Brighter:brightness=Mathf.Min(Levels.Length-1,brightness+1);Refresh();return;
            }
            if(!GameManager.flightControlsEnabled || !Mine)return;
            Operate(touch);
        }
    }
}

namespace KC46
{
    // Actions and readings. Everything here runs on the main thread, only for the local player's aircraft.
    public sealed partial class Displays
    {
        const float CgAhead=10f,CgBehind=5f;                        // caution band around the target of the pumps, % of the mean chord
        const float AlphaCaution=11f;                               // degrees: the limiter holds 9.5, the wing stalls at about 13
        const float WeakPart=Readings.Weak;
        const float MachMargin=.02f,MachDelay=1f;                   // same margin as the red digits of the flight page; seconds
        const float BringHome=8000;                                 // kg kept for the tanker, the default of the refuelling plugin

        static readonly AccessTools.FieldRef<HighLiftDevice,float> Extended=AccessTools.FieldRefAccess<HighLiftDevice,float>("position");
        static readonly AccessTools.FieldRef<FuelTank,bool>
            Leaking=AccessTools.FieldRefAccess<FuelTank,bool>("isLeaking"),Burning=AccessTools.FieldRefAccess<FuelTank,bool>("onFire");
        static readonly AccessTools.FieldRef<Turbojet,float>
            FlowMin=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMin"),FlowMax=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMax");
        static readonly AccessTools.FieldRef<NavLights,bool> LampsOn=AccessTools.FieldRefAccess<NavLights,bool>("isOn");
        internal static float Extension(HighLiftDevice d)=>Extended(d);

        FlightLimits limits;                                        // placard values
        FuelSystem fuel;BoomVisual boom;CargoDoor door;             // no cargo door component without its rig row
        UnitPart[] pieces;                                          // by health index of Readings
        UnitPart leftWing,rightWing;
        NavLights lamps;
        Spoilers spoilers;
        StabiliserTrim[] trims;
        HighLiftDevice[] slats,flaps;
        FuelTank[] tanks;UnitPart[] tankParts;
        readonly List<Airbase> home=new List<Airbase>(),fields=new List<Airbase>();
        readonly List<MissionPosition.PositionResult> goals=new List<MissionPosition.PositionResult>();
        readonly Dictionary<UnitDefinition,float> reach=new Dictionary<UnitDefinition,float>();
        float nextHealth,nextMap,nextFuel,nextBases,nextClock;
        int minute=-1,healthKey=-1;

        void Bind()
        {
            var parts=new Dictionary<string,UnitPart>();
            foreach(var p in GetComponentsInChildren<UnitPart>(true))parts[p.name]=p;
            parts["KC46"]=GetComponent<UnitPart>();                  // the root is still called KC46(Clone) until Unit.OnEnable
            UnitPart Need(string n)=>parts.TryGetValue(n,out var p) || parts.TryGetValue(ExtraParts.Owner(n),out p)?p:throw new KeyNotFoundException("KC46 displays: no part "+n);
            pieces=new UnitPart[2*Readings.Pieces];
            for(int i=0;i<Readings.Pieces;i++)
            {
                string n=InstrumentPanel.Plan[i].part;
                bool pair=n[n.Length-1]=='_' || n=="wing1_F" || n=="wing2_F";
                pieces[i]=Need(pair?n+"L":n);
                pieces[i+Readings.Pieces]=Need(pair?n+"R":n);
            }
            lamps=GetComponentInChildren<NavLights>(true);
            spoilers=GetComponent<Spoilers>();trims=GetComponentsInChildren<StabiliserTrim>(true);
            leftWing=Need("wing1_L");rightWing=Need("wing1_R");
            limits=GetComponent<FlightLimits>();fuel=GetComponent<FuelSystem>();
            boom=GetComponent<BoomVisual>();door=GetComponent<CargoDoor>();
            if(!limits || !fuel || !boom)throw new InvalidOperationException("KC46 displays: limits, fuel system or boom missing");
            var front=new List<HighLiftDevice>();var rear=new List<HighLiftDevice>();
            foreach(var h in GetComponentsInChildren<HighLiftDevice>(true))
                (h.name=="flap_L" || h.name=="flap_R" || h.name.StartsWith("wingRoot_",StringComparison.Ordinal)?rear:front).Add(h);     // the inner flap has no part of its own
            slats=front.ToArray();flaps=rear.ToArray();
            tanks=GetComponentsInChildren<FuelTank>(true);
            if(tanks.Length>16)throw new InvalidOperationException("KC46 displays: "+tanks.Length+" tanks");
            tankParts=new UnitPart[tanks.Length];
            for(int i=0;i<tanks.Length;i++)tankParts[i]=tanks[i].GetComponentInParent<UnitPart>(true);
        }

        // ---- actions ----
        void Operate(Touch touch)
        {
            switch(touch)
            {
                case Touch.Gear:
                    if(aircraft.radarAlt<=.2f)return;               // same guard as the gear key
                    if(aircraft.gearState==LandingGear.GearState.LockedExtended)aircraft.SetGear(false);
                    else if(aircraft.gearState==LandingGear.GearState.LockedRetracted)aircraft.SetGear(true);
                    return;
                case Touch.NavLights:aircraft.ToggleNavLights();return;
                case Touch.Radar:if(aircraft.radar)aircraft.CmdToggleRadar();return;
                case Touch.Assist:aircraft.TogglePitchLimiter();return;
                case Touch.Counter:if(aircraft.countermeasureManager.GetActiveCountermeasure())aircraft.countermeasureManager.NextCountermeasure();return;
                case Touch.Limit:limitStep=(limitStep+1)%OffloadLimits.Length;return;
                case Touch.CargoDoor:if(door)door.Toggle();return;
#if AERIALREFUEL
                case Touch.Boom:AerialRefuel.AAR.PlayerCommand(aircraft);return;
                case Touch.TrackHold:AerialRefuel.AAR.ToggleTrackHold(aircraft);return;
                case Touch.BreakOff:AerialRefuel.AAR.Station(aircraft)?.Break(AerialRefuel.EndReason.TankerBreak);return;
#endif
                case Touch.Ignition:
                    if(ignitionUntil<0){ignitionUntil=Time.unscaledTime+3;return;}
                    ignitionUntil=-1;aircraft.CmdToggleIgnition();EngineKeyUsed();return;
            }
        }
        // A parked aircraft waits for its first throttle movement with the engines off (BootHandler, since 0.35). That movement toggles the ignition, so
        // it would stop engines that this key has started. The engine key of the game says that it was used; this one has to do the same.
        void EngineKeyUsed()
        {
            if(!aircraft.TryGetPilotPlayerState(out var pilot) || Fields.Get<bool>(pilot,"hasUsedThrottle"))return;
            Fields.Set(pilot,"hasUsedThrottle",true);
            Fields.Get<Action<bool>>(pilot,"OnFirstThrottleUse")?.Invoke(true);
        }
        // ---- readings ----
        int sampled=-1;
        void Sample(float now)
        {
            var r=readings;
            bool first=sampled!=Time.frameCount;sampled=Time.frameCount;      // the lanes of one frame share what all pages need
            r.imperial=PlayerSettings.unitSystem==PlayerSettings.UnitSystem.Imperial;
            r.dimmer=brightness;r.mapRange=range;
            r.ignitionArmed=ignitionUntil>0?ignitionUntil-now:0;
            if(now>=nextClock)
            {
                nextClock=now+1;
                int m=(int)(NetworkSceneSingleton<LevelInfo>.i.timeOfDay*60)%1440;
                if(m!=minute){minute=m;r.clock=(m/60).ToString("00")+":"+(m%60).ToString("00");}
            }
            if(first)SampleFlight(r);
            if(first)SampleEngines(r);
            if(first)SampleControls(r);
            if(now>=nextFuel){nextFuel=now+.5f;SampleFuel(r);}
            if(first)SampleTanker(r);
            if(first)SampleTargets(r);
            if(now>=nextMap && (lane.page==Page.Map || lane.page==Page.MapStrip || r.markCount==0)){nextMap=now+.2f;SampleMap(r,now);}
            Carry(r);
            if(first)Steer(r);
            if(now>=nextHealth){nextHealth=now+.25f;SampleHealth(r);}
            Alert(r);
        }

        void SampleFlight(Readings r)
        {
            var frame=aircraft.cockpit.transform;
            float sx=frame.right.y,sy=frame.up.y,h=Mathf.Sqrt(sx*sx+sy*sy);
            r.sine=h>.0001f?sx/h:0;r.cosine=h>.0001f?sy/h:1;
            r.pitch=Mathf.Asin(Mathf.Clamp(frame.forward.y,-1,1))*Mathf.Rad2Deg;
            r.heading=frame.eulerAngles.y;
            var v=aircraft.rb?aircraft.rb.linearVelocity:Vector3.zero;
            r.msl=aircraft.transform.GlobalPosition().y;
            r.agl=Mathf.Max(0,aircraft.radarAlt);
            r.speed=aircraft.speed;r.mach=aircraft.speed/LevelInfo.GetSpeedOfSound(r.msl);
            r.climb=v.y;r.ground=Mathf.Sqrt(v.x*v.x+v.z*v.z);
            r.moving=v.sqrMagnitude>225;
            r.track=r.moving && r.ground>1?Mathf.Repeat(Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg,360):r.heading;
            r.drift=Mathf.DeltaAngle(r.heading,r.track);
            r.path=r.moving?Mathf.Asin(Mathf.Clamp(v.y/v.magnitude,-1,1))*Mathf.Rad2Deg:0;
            var local=frame.InverseTransformDirection(v);
            r.alpha=r.moving?Mathf.Atan2(-local.y,local.z)*Mathf.Rad2Deg:0;
            r.stall=r.moving && r.agl>5 && r.alpha>AlphaCaution;
            r.g=Vector3.Dot(aircraft.accel+Vector3.up,frame.up);
            r.loadLimit=limits.LoadLimit;r.machLimit=limits.MachLimit;
        }

        // After an air spawn the engines get their first fuel about a second late. That is no engine failure.
        const float StartGrace=4;
        readonly bool[] ran=new bool[Readings.EngineSlots.Length];
        float engineStart=-1;
        void SampleEngines(Readings r)
        {
            r.flow=0;
            if(engineStart<0)engineStart=Time.timeSinceLevelLoad;
            for(int i=0;i<r.engines.Length;i++)
            {
                ref var e=ref r.engines[i];
                var jet=jets[i];var part=owners[i];
                float old=e.egt;
                if(!jet || !part || part.IsDetached()){e=new Readings.Engine{gone=true};continue;}
                float full=jet.GetMaxThrust(),total=Mathf.Max(0,jet.GetThrust());
                bool running=aircraft.Ignition && jet.GetSpoolPercentage()>.001f;
                float spool=jet.GetSpoolPercentage(),flow=running?Mathf.Lerp(FlowMin(jet),FlowMax(jet),spool):0;
                ran[i]|=running;
                e.gone=false;e.fire=jet.engineFire;e.damaged=part.hitPoints<WeakPart;
                e.off=!running && (ran[i] || !aircraft.Ignition || Time.timeSinceLevelLoad>engineStart+StartGrace);
                e.rpm=jet.GetRPMRatio();e.thrust=total*.001f;e.total=full>0?total/full:0;e.flow=flow;
                // The game has no gas temperature. Model of a PW4062: 330 C at idle, 610 C at full thrust, hotter with damage or fire.
                float heat=running?330+280*spool+(e.fire?220:0)+(100-Mathf.Clamp(part.hitPoints,0,100))*.6f:e.fire?560:15;
                e.egt=old<=0?heat:Mathf.MoveTowards(old,heat,Mathf.Max(3,Mathf.Abs(heat-old)*.05f));
                r.flow+=flow;
            }
        }

        void SampleControls(Readings r)
        {
            r.wingLost=!leftWing || leftWing.IsDetached() || !rightWing || rightWing.IsDetached();
            r.slats=Out(slats);r.flaps=Out(flaps);
            var g=aircraft.gearState;
            r.gear=g==LandingGear.GearState.LockedExtended?"DOWN":g==LandingGear.GearState.LockedRetracted?"UP":g==LandingGear.GearState.Uninitialized?"---":"MOVE";
            r.navLights=lamps && LampsOn(lamps);
            r.radarFitted=aircraft.radar;r.radar=aircraft.radar && aircraft.radar.activated;
            r.assist=aircraft.flightAssist;r.ignition=aircraft.Ignition;
            var counter=aircraft.countermeasureManager.GetActiveCountermeasure();
            r.counter=counter?counter.displayName:"NONE";r.counterLeft=counter?counter.ammo:0;
            var warning=aircraft.GetMissileWarningSystem();
            r.missiles=0;
            if(warning)foreach(var m in warning.knownMissiles)if(m && !m.disabled)r.missiles++;
        }
        static float Out(HighLiftDevice[] set)
        {
            float most=0;
            foreach(var d in set)if(d)most=Mathf.Max(most,Extended(d));
            return Mathf.Clamp01(most);
        }

        void SampleFuel(Readings r)
        {
            r.fuelKg=r.fuelMax=0;r.leak=false;r.tankCount=tanks.Length;
            for(int i=0;i<tanks.Length;i++)
            {
                var t=tanks[i];
                bool gone=!t || !tankParts[i] || tankParts[i].IsDetached();
                r.tanks[i]=new Readings.Tank{name=gone?r.tanks[i].name:tankParts[i].name,gone=gone,level=gone?0:t.fuelMass,capacity=gone?1:t.GetCapacity()};
                if(gone)continue;
                r.fuelKg+=t.fuelMass;r.fuelMax+=t.GetCapacity();
                r.leak|=Leaking(t)||Burning(t);
            }
            r.fuel=r.fuelMax>0?r.fuelKg/r.fuelMax:0;
            r.endurance=r.flow>.05f?r.fuelKg/r.flow/60:0;
            r.mass=aircraft.GetMass();
            float target=(fuel.CentreTarget-FuelSystem.MacNose)/FuelSystem.MacLength*100;
            r.cgMac=(fuel.Station()-FuelSystem.MacNose)/FuelSystem.MacLength*100;
            r.cgFore=target-CgAhead;r.cgAft=target+CgBehind;
            r.offload=Mathf.Max(0,r.fuelKg-BringHome);
        }

        readonly Tanker boomData=new Tanker();                      // state of the boom, copied into the lane with every page
        void SampleTanker(Readings r)
        {
            r.boomFitted=boom.Complete;r.boomLost=!boom.Whole;r.boomCamera=boom.CameraMount;
            r.boomElevation=boom.ElevationNow;r.boomAzimuth=boom.AzimuthNow;r.boomExtension=boom.ExtensionNow;
            r.doorFitted=door;r.door=door?door.Position:0;r.parked=door && door.Parked;
            var k=boomData;
            k.limit=OffloadLimits[limitStep];k.seconds=Mathf.Repeat(Time.unscaledTime,60);
            k.speedbrake=spoilers?Mathf.Clamp01(Mathf.Min(spoilers.Left,spoilers.Right)/Spoilers.DumpTravel):0;
            k.trim=0;foreach(var s in trims)if(s && Mathf.Abs(s.Degrees)>Mathf.Abs(k.trim))k.trim=s.Degrees;
            k.fitted=false;
#if AERIALREFUEL
            Station(k);
#endif
            if(!k.fitted)
            {
                k.state=r.boomLost?"FAULT":boom.ElevationNow<BoomVisual.StowElevation+1?"STOWED":"OUT";k.level=r.boomLost?3:0;
                k.refusal=r.boomLost?"BOOM LOST":"NO REFUELING";
#if AERIALREFUEL
                if(!r.boomLost && !AerialRefuel.Tankers.Authority)k.refusal="HOST ONLY";       // the host of a multiplayer game runs the booms
#endif
                k.receiver=k.contact=k.wantOut=k.mayDeploy=k.trackHold=false;k.queued=0;
                k.givable=r.offload;k.why=null;
            }
            r.boomState=k.state;
            if(Time.unscaledTime>=nextNear){nextNear=Time.unscaledTime+1;SampleNear(k);}
        }
        float nextNear;
        static readonly float[] OffloadLimits={0,2000,5000,10000,20000};       // kg for each receiver, 0 = until it is full
        int limitStep;
        readonly List<Aircraft> close=new List<Aircraft>();
        readonly Dictionary<UnitDefinition,bool> able=new Dictionary<UnitDefinition,bool>();
        const float NearRange=100000;                               // metres
        /// <summary>Friendly aircraft near the tanker, nearest first.</summary>
        void SampleNear(Tanker k)
        {
            var own=aircraft.transform.GlobalPosition();
            close.Clear();
            foreach(var a in UnitRegistry.allAircraft)
                if(a && a!=aircraft && !a.disabled && a.NetworkHQ==aircraft.NetworkHQ && a.definition && a.radarAlt>5 && Away(a,own)<NearRange*NearRange)close.Add(a);
            close.Sort((p,q)=>Away(p,own).CompareTo(Away(q,own)));
            k.nearTotal=close.Count;k.nearCount=Math.Min(close.Count,k.near.Length);
            for(int i=0;i<k.nearCount;i++)k.near[i]=Line(close[i],own);
        }
        static float Away(Aircraft a,GlobalPosition own)=>(a.transform.GlobalPosition()-own).sqrMagnitude;
        Tanker.Row Line(Aircraft a,GlobalPosition own)
        {
            var d=a.transform.GlobalPosition()-own;
            var row=new Tanker.Row{name=a.definition.unitName,bearing=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360),range=Mathf.Sqrt(d.x*d.x+d.z*d.z),
                height=own.y+d.y,speed=a.speed,fuel=Mathf.Clamp01(a.GetFuelLevel()),phase=""};
#if AERIALREFUEL
            if(!able.TryGetValue(a.definition,out row.able))
            {
                row.able=AerialRefuel.ReceiverCatalog.TryGet(a,out var spec);
                if(row.able || spec!=null)able.Add(a.definition,row.able);      // no answer yet: the search still runs
            }
            var session=AerialRefuel.AAR.Session(a);
            if(session!=null && session.Station!=null && session.Station.Tanker==aircraft){row.phase=Phase(session.Phase);row.contact=session.Contact;}
#endif
            return row;
        }
#if AERIALREFUEL
        static string Phase(AerialRefuel.ReceiverPhase p)
        {
            switch(p)
            {
                case AerialRefuel.ReceiverPhase.Called:return "CALLED";
                case AerialRefuel.ReceiverPhase.Join:return "JOINING";
                case AerialRefuel.ReceiverPhase.Wait:return "WAITING";
                case AerialRefuel.ReceiverPhase.PreContact:return "PRECONTACT";
                case AerialRefuel.ReceiverPhase.Close:return "CLOSING";
                case AerialRefuel.ReceiverPhase.Contact:return "CONTACT";
                case AerialRefuel.ReceiverPhase.Leave:return "LEAVING";
            }
            return "";
        }
        /// <summary>Boom, transfer and queue from the refuelling plugin. A fault there must not stop the displays.</summary>
        void Station(Tanker k)
        {
            AerialRefuel.BoomStation s=null;
            try{s=AerialRefuel.AAR.Station(aircraft);}
            catch(Exception e){if(!stationFault){stationFault=true;Debug.LogException(e);}}
            if(s==null)return;
            var spec=s.Spec;
            k.fitted=true;k.wantOut=s.WantOut;k.mayDeploy=s.MayDeploy;
            k.minElevation=spec.MinElevation;k.maxElevation=spec.MaxElevation;k.maxAzimuth=spec.MaxAzimuth;k.minExtension=spec.MinExtension;k.maxExtension=spec.MaxExtension;
            k.travel=spec.Travel;k.trailElevation=spec.TrailElevation;k.trailExtension=spec.TrailExtension;k.retracted=spec.Retracted;k.reserve=spec.Reserve;
            k.given=s.Given;k.rate=s.Rate;k.givable=s.Givable;
            var box=AerialRefuel.BoomMath.Capture(spec,AerialRefuel.AarSettings.BoxScale);
            k.boxLow=box.MinElevation;k.boxHigh=box.MaxElevation;k.boxSide=box.MaxAzimuth;k.boxIn=box.MinExtension;k.boxOut=box.MaxExtension;
            float now=Time.unscaledTime;
            if(s.Session!=lastSession)
            {
                if(lastSession!=null && lastSession.Ended!=AerialRefuel.EndReason.None)
                {
                    k.why=AerialRefuel.AarWords.Why(lastSession.Ended);whyUntil=now+10;
                    breakaway=lastSession.Ended==AerialRefuel.EndReason.Breakaway;
                }
                lastSession=s.Session;
            }
            if(now>whyUntil)k.why=null;
            k.trackHold=AerialRefuel.TrackHold.On(aircraft);
            k.refusal=!s.BoomAlive?"BOOM LOST":aircraft.gearState!=LandingGear.GearState.LockedRetracted?"GEAR DOWN":aircraft.radarAlt<spec.MinDeployAltitude?"TOO LOW":null;
            switch(s.State)
            {
                case AerialRefuel.BoomState.Stowed:k.state="STOWED";k.level=0;break;
                case AerialRefuel.BoomState.Lowering:k.state="DEPLOYING";k.level=1;break;
                case AerialRefuel.BoomState.Trail:k.state="READY";k.level=0;break;
                case AerialRefuel.BoomState.Track:k.state="TRACKING";k.level=1;break;
                case AerialRefuel.BoomState.Contact:k.state="CONTACT";k.level=1;break;
                case AerialRefuel.BoomState.Release:k.state=breakaway?"BREAKAWAY":"DISCONNECT";k.level=2;break;
                case AerialRefuel.BoomState.Raising:k.state="STOWING";k.level=1;break;
                default:k.state="FAULT";k.level=3;break;
            }
            var own=aircraft.transform.GlobalPosition();
            k.queued=0;
            var open=s.Sessions;
            for(int i=0;i<open.Count && k.queued<k.queue.Length;i++)
            {
                var a=open[i].Receiver;
                if(!a || !a.definition)continue;
                var row=Line(a,own);row.phase=Phase(open[i].Phase);row.contact=open[i].Contact;
                k.queue[k.queued++]=row;
            }
            // Nobody comes: say what keeps them away. A fresh reason for a disconnect stays in view.
            if(k.refusal==null && k.why==null && s.WantOut && k.queued==0)k.refusal=AerialRefuel.Director.ServiceBlock(s);
            var at=s.Session;
            k.receiver=at!=null && at.Receiver && at.Receiver.definition;
            if(!k.receiver){k.contact=k.inBox=k.flash=false;k.name=null;k.phase="";k.taken=0;}
            else
            {
                var cue=at.Cue;
                k.contact=at.Contact;k.inBox=cue.InBox;k.flash=cue.Flash;k.name=at.Receiver.definition.unitName;k.phase=Phase(at.Phase);
                k.range=at.Measured?at.Error.magnitude:0;k.closure=at.Measured?at.ErrorRate.z:0;
                k.upDown=cue.UpDown;k.foreAft=cue.ForeAft;k.leftRight=cue.LeftRight;
                k.right=at.Error.x;k.above=at.Error.y;k.ahead=at.Error.z;k.taken=at.Taken;
                k.rcvrFuel=at.Receiver.GetFuelQuantity();k.rcvrMax=k.rcvrFuel/Mathf.Max(.001f,at.Receiver.GetFuelLevel());
            }
            if(k.level!=shownLevel || k.contact!=shownContact)
            {
                // The operator faces are drawn seldom, but a new state is shown at once.
                shownLevel=k.level;shownContact=k.contact;
                for(int i=Front;i<glass.Length;i++)glass[i].due=0;
            }
        }
        bool stationFault,shownContact,breakaway;int shownLevel;
        float whyUntil;
        AerialRefuel.RefuelSession lastSession;
#endif
        /// <summary>Breaks the contact when the receiver has the fuel the crew set for it. Runs from every camera.</summary>
        void Limit()
        {
#if AERIALREFUEL
            if(limitStep==0 || Time.unscaledTime<nextLimit)return;
            nextLimit=Time.unscaledTime+.25f;
            var s=AerialRefuel.AAR.Station(aircraft);
            var at=s?.Session;
            if(at!=null && at.Contact && at.Taken>=OffloadLimits[limitStep])s.Break(AerialRefuel.EndReason.TankerBreak);
#endif
        }
        float nextLimit;

        void SampleTargets(Readings r)
        {
            var hq=aircraft.NetworkHQ;
            var list=aircraft.weaponManager.GetTargetList();
            var own=aircraft.transform.GlobalPosition();
            r.targetCount=0;r.targetTotal=list.Count;
            foreach(var unit in list)
            {
                if(r.targetCount==r.targets.Length)break;
                if(!unit || !hq || !hq.TryGetKnownPosition(unit,out var spot))continue;
                var d=spot-own;
                r.targets[r.targetCount++]=new Readings.Target{name=unit.definition.unitName,hostile=unit.NetworkHQ!=hq,
                    bearing=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360),range=Mathf.Sqrt(d.x*d.x+d.z*d.z),height=spot.y,speed=unit.speed};
            }
        }

        GlobalPosition charted;                                     // where the aircraft was when the marks were last moved
        /// <summary>Between two scans the map glides on: the marks move by the way that the aircraft has flown since.</summary>
        void Carry(Readings r)
        {
            var own=aircraft.transform.GlobalPosition();
            float east=own.x-charted.x,north=own.z-charted.z;
            charted=own;
            for(int i=0;i<r.markCount;i++){r.marks[i].x-=east;r.marks[i].z-=north;}
        }
        void SampleMap(Readings r,float now)
        {
            r.markCount=r.friends=r.hostiles=0;
            var hq=aircraft.NetworkHQ;
            if(!hq)return;
            var own=aircraft.transform.GlobalPosition();
            charted=own;
            if(now>=nextBases)
            {
                nextBases=now+10;
                home.Clear();fields.Clear();
                foreach(var b in hq.GetAirbases())if(b && b.center)home.Add(b);
                foreach(var b in FactionRegistry.airbaseLookup.Values)if(b && b.center && !home.Contains(b))fields.Add(b);
                MissionPosition.GetAllPositionsResults(hq,own,false,goals);
            }
            foreach(var b in home)Base(r,b,own,Readings.Kind.Base);
            foreach(var b in fields)Base(r,b,own,Readings.Kind.Field);
            for(int i=0;i<goals.Count && i<16;i++)
            {
                var d=goals[i].Position-own;
                Mark(r,new Readings.Mark{x=d.x,z=d.z,kind=Readings.Kind.Waypoint});
            }
            var targets=aircraft.weaponManager.GetTargetList();
            foreach(var pair in hq.trackingDatabase)
            {
                var track=pair.Value;
                if(!track.TryGetUnit(out var unit) || !unit || unit.disabled || unit.NetworkHQ==hq || !Kind(unit,out var kind))continue;
                r.hostiles++;
                var d=track.GetPosition()-own;
                bool ground=kind!=Readings.Kind.Air && kind!=Readings.Kind.Missile;
                Mark(r,new Readings.Mark{x=d.x,z=d.z,kind=kind,heading=unit.transform.eulerAngles.y,stale=!track.Observed(),selected=targets.Contains(unit),
                    weapon=ground?Reach(unit):0,radar=ground && unit.radar && unit.radar.activated?unit.radar.GetRadarRange():0});
            }
            foreach(var unit in UnitRegistry.allUnits)
            {
                if(!unit || unit.disabled || unit==aircraft || unit.NetworkHQ!=hq || !Kind(unit,out var kind))continue;
                r.friends++;
                if(kind==Readings.Kind.Missile)continue;
                var d=unit.transform.GlobalPosition()-own;
                Mark(r,new Readings.Mark{x=d.x,z=d.z,kind=Readings.Kind.Friend,heading=unit.transform.eulerAngles.y});
            }
        }
        static void Mark(Readings r,in Readings.Mark m){if(r.markCount<r.marks.Length)r.marks[r.markCount++]=m;}
        static void Base(Readings r,Airbase b,GlobalPosition own,Readings.Kind kind)
        {
            if(!b)return;
            var d=b.center.GlobalPosition()-own;
            float heading=0;
            if(b.runways!=null && b.runways.Length>0 && b.runways[0].Start && b.runways[0].End)
            {
                var line=b.runways[0].End.position-b.runways[0].Start.position;
                heading=Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg;
            }
            Mark(r,new Readings.Mark{x=d.x,z=d.z,kind=kind,heading=heading,name=b.SavedAirbase?.DisplayName});
        }
        static bool Kind(Unit unit,out Readings.Kind kind)
        {
            kind=unit is Aircraft?Readings.Kind.Air:unit is Missile?Readings.Kind.Missile:unit is Ship?Readings.Kind.Ship:Readings.Kind.Ground;
            return kind!=Readings.Kind.Ground || unit is GroundVehicle;
        }
        /// <summary>Longest anti-air weapon of this type of unit, metres. Counted once per type.</summary>
        float Reach(Unit unit)
        {
            if(reach.TryGetValue(unit.definition,out float far))return far;
            foreach(var s in unit.weaponStations)
                if(s.WeaponInfo && s.WeaponInfo.effectiveness.antiAir>.2f)far=Mathf.Max(far,s.WeaponInfo.targetRequirements.maxRange);
            if(unit.weaponStations.Count>0)reach.Add(unit.definition,far);
            return far;
        }

        // Steering: selected target, else the runway ahead with the gear down, else the nearest own airbase.
        void Steer(Readings r)
        {
            r.steer=0;r.cue=r.climbCue=false;r.steerName=null;
            var own=aircraft.transform.GlobalPosition();
            float bank=Mathf.Atan2(-r.sine,r.cosine)*Mathf.Rad2Deg,turn;
            if(r.targetCount>0)
            {
                r.steer=1;r.steerName=r.targets[0].name;r.bearing=r.targets[0].bearing;r.range=r.targets[0].range;
                turn=Mathf.DeltaAngle(r.track,r.bearing);
            }
            else if(r.gear!="UP" && Runway(r,own))turn=Mathf.DeltaAngle(r.track,r.course)+Mathf.Clamp(r.localizer*6,-35,35);
            else
            {
                Airbase nearest=null;float best=float.MaxValue;
                foreach(var b in home)
                {
                    if(!b)continue;
                    var d=b.center.GlobalPosition()-own;
                    float far=d.x*d.x+d.z*d.z;
                    if(far<best){best=far;nearest=b;r.bearing=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360);}
                }
                if(!nearest)return;
                r.steer=3;r.steerName=nearest.SavedAirbase?.DisplayName;r.range=Mathf.Sqrt(best);
                turn=Mathf.DeltaAngle(r.track,r.bearing);
            }
            if(!r.moving || r.agl<30)return;
            r.cue=true;r.bankCue=Mathf.Clamp(turn*1.5f,-30,30)-bank;
            if(r.steer!=2)return;
            r.climbCue=true;r.pitchCue=Mathf.Clamp(-3+r.glide*2.5f,-6,1)-r.path;
        }
        bool Runway(Readings r,GlobalPosition own)
        {
            float best=float.MaxValue;
            foreach(var b in home)
            {
                if(!b || b.runways==null)continue;
                foreach(var w in b.runways)
                {
                    if(!w.Landing || !w.Start || !w.End || w.Length<900)continue;
                    for(int way=0;way<(w.Reversable?2:1);way++)
                    {
                        var from=(way==0?w.Start:w.End).GlobalPosition();
                        var line=(way==0?w.End.position-w.Start.position:w.Start.position-w.End.position)/w.Length;
                        var d=own-from;
                        float before=300-(d.x*line.x+d.z*line.z),side=d.x*line.z-d.z*line.x;   // touchdown point 300 m in, side + = right of the line
                        if(before<150 || before>25000)continue;
                        float off=Mathf.Atan2(side,before+w.Length)*Mathf.Rad2Deg,course=Mathf.Repeat(Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg,360);
                        float score=Mathf.Abs(off)*2+Mathf.Abs(Mathf.DeltaAngle(r.track,course))*.5f+before*.0005f;
                        if(Mathf.Abs(off)>35 || score>=best)continue;
                        best=score;
                        r.steer=2;r.steerName=b.SavedAirbase?.DisplayName;r.course=course;r.localizer=-off;
                        r.glide=3-Mathf.Atan2(own.y-from.y,before)*Mathf.Rad2Deg;
                        r.range=Mathf.Sqrt(before*before+side*side);
                        r.bearing=Mathf.Repeat(course-Mathf.Atan2(side,before)*Mathf.Rad2Deg,360);
                    }
                }
            }
            return best<float.MaxValue;
        }

        static string PieceName(string part)
        {
            switch(part)
            {
                case "fuselage_F":return "FWD BODY";
                case "KC46":return "CTR BODY";
                case "fuselage_R":return "AFT BODY";
                case "tail":return "TAIL CONE";
                case "wingRoot_":return "WING ROOT";
                case "wing1_":return "INNER WING";
                case "wing2_":return "OUTER WING";
                case "wingtip_":return "WING TIP";
                case "wing1_F":return "INNER SLAT";
                case "wing2_F":return "OUTER SLAT";
                case "flap_":return "FLAP";
                case "aileron_":return "AILERON";
                case "intake_":return "NACELLE";
                case "engine_":return "ENGINE";
                case "nozzle_":return "NOZZLE";
                case "tail_":return "STABILIZER";
                case "elevator_":return "ELEVATOR";
                case "gearbay_":return "GEAR BAY";
            }
            return part.ToUpperInvariant();     // nose, cockpit, fin, rudder, boom
        }
        void SampleHealth(Readings r)
        {
            int n=Readings.Pieces,key=17;
            r.lost=r.damaged=0;
            for(int i=0;i<2*n;i++)
            {
                var part=pieces[i];
                float hp=!part || part.IsDetached()?-1:Mathf.Clamp(part.hitPoints,0,100);
                r.health[i]=hp;
                if(i>=n && pieces[i-n]==part)continue;              // single piece on the centre line
                if(hp<0)r.lost++;else if(hp<WeakPart)r.damaged++;
                key=key*31+Mathf.CeilToInt(hp);
            }
            for(int i=0;i<r.engines.Length;i++)key=key*31+(r.engines[i].gone?3:r.engines[i].fire?2:r.engines[i].off?1:0);
            r.cold=!aircraft.Ignition && !r.moving;                 // engines switched off on the ground are no fault
            key=key*31+(r.leak?1:0)+(r.cold?2:0);
            if(key==healthKey)return;                               // no string work while nothing changes
            healthKey=key;r.faultCount=r.faultMore=0;
            for(int i=0;i<r.engines.Length;i++)
            {
                var e=r.engines[i];
                if(e.gone || e.fire || e.off && !r.cold)Fault(r,"ENG "+(i+1)+(e.gone?" LOST":e.fire?" FIRE":" OFF"),e.gone || e.fire?2:1);
            }
            if(r.leak)Fault(r,"FUEL LEAK",2);
            for(int pass=0;pass<2;pass++)
                for(int i=0;i<2*n;i++)
                {
                    int k=i%n;float hp=r.health[i];
                    bool single=pieces[k]==pieces[k+n];
                    if(i>=n && single || (pass==0?hp>=0:hp<0 || hp>=WeakPart))continue;
                    string name=(single?"":i<n?"L ":"R ")+PieceName(InstrumentPanel.Plan[k].part);
                    Fault(r,pass==0?name+" LOST":name+" "+Mathf.CeilToInt(hp)+" %",pass==0?2:1);
                }
            if(r.faultMore>0)r.faults[r.faults.Length-1]="+ "+(r.faultMore+1)+" MORE";
        }
        static void Fault(Readings r,string text,int level)
        {
            int last=r.faults.Length-1;
            if(r.faultCount>last){r.faultMore++;r.faultLevel[last]=Mathf.Max(r.faultLevel[last],level);return;}
            r.faults[r.faultCount]=text;r.faultLevel[r.faultCount++]=level;
        }

        float fastSince=-1;
        /// <summary>Over the placard Mach number for a second. The limit follows the height, so a short crossing is no fault.</summary>
        bool TooFast(Readings r)
        {
            if(!r.moving || r.mach<=r.machLimit+MachMargin){fastSince=-1;return false;}
            if(fastSince<0)fastSince=Time.timeSinceLevelLoad;
            return Time.timeSinceLevelLoad-fastSince>=MachDelay;
        }
        void Alert(Readings r)
        {
            bool fast=TooFast(r);
            string text=null;int level=2;
            bool fire=false,lost=false,off=false;
            for(int i=0;i<r.engines.Length;i++){fire|=r.engines[i].fire;lost|=r.engines[i].gone;off|=r.engines[i].off;}
            bool air=r.agl>5 && r.moving;
            if(r.missiles>0)text="MISSILE INBOUND";
            else if(fire)text="ENGINE FIRE";
            else if(air && r.agl<150 && r.climb<0 && r.speed<95 && r.gear=="UP")text="GEAR UP";
            else if(r.stall)text="ALPHA";
            else if(r.wingLost)text="WING LOST";
            else if(boomData.state=="BREAKAWAY")text="BREAKAWAY";
            else if(r.leak)text="FUEL LEAK";
            else if(r.fuel<.10f)text="FUEL LOW";
            else
            {
                level=1;
                if(lost)text="ENGINE LOST";
                else if(air && off)text="ENGINE OUT";
                else if(r.boomLost)text="BOOM LOST";
                else if(r.moving && r.door>.02f)text="DOOR OPEN";
                else if(boomData.contact && boomData.givable<1000)text="TANKER RESERVE";
                else if(r.lost+r.damaged>0)text="DAMAGE";
                else if(fast)text="MACH LIMIT";
                else if(r.fuel<.20f)text="FUEL";
                else if(air && (r.cgMac<r.cgFore-2 || r.cgMac>r.cgAft+2))text="CG LIMIT";
                else if(!r.ignition && BootHandler.IsBooting)text="THROTTLE UP TO START";     // the game says it on its own screen, which this cockpit does not show
            }
            r.alert=text;r.alertLevel=text==null?0:level;
            // Bits: warning, caution, fire, low altitude, load limit. Order of StandbyInstruments.
            Lamps=(r.alertLevel==2?1:0)|(r.alertLevel==1?2:0)|(fire?4:0)|(air && r.agl<150 && r.gear=="UP"?8:0)|(r.moving && r.g>r.loadLimit*.95f?16:0);
        }
    }
}
