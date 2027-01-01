using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using Unity.Collections;
using UnityEngine;

namespace BSO1
{
    // FRAME OF THE GLASS.
    //   Page, Touch, canvas sizes            InstrumentPanel.cs. InstrumentPanel.Draw(Page,Readings) is the only entrance to every page.
    //   Wide faces                           texture 1280 x 800 = tall page 720 x 800 at the left + side window 560 x 800 at the right, each with
    //                                        its own page, keys and refresh time: left, centre, right and the two of the mission crew.
    //   Other faces                          one page of their own size: touch display 896 x 576, standby 320 x 320.
    //   Picture(x,y,w,h)                     leaves the window of the camera picture on a page. IFeed lays the picture in.
    //   Readings r (GlassPanel.cs)           filled here, on the main thread, while the worker is idle.

    /// <summary>Source of the camera picture, implemented by VideoDisplay.</summary>
    internal interface IFeed
    {
        /// <summary>After an upload of a face with a camera window. x, y, w, h in pixels of the whole face. Returns the texture to show, null = no picture yet.</summary>
        Texture Compose(int face,Texture2D page,int x,int y,int w,int h);
        /// <summary>The face shows no camera page any more.</summary>
        void Drop(int face);
    }

    /// <summary>
    /// Drives the seven display faces of the local player's BSO-1. The main thread fills one set of readings, a worker thread
    /// draws one page at a time, the main thread uploads it one or more frames later: never more than one upload in a frame.
    /// Face, engine and part references are serialized with the inactive prefab, so each spawned aircraft has its own.
    /// Aircraft of other players and of the AI allocate no texture, no material and no thread.
    /// </summary>
    public sealed partial class Displays : MonoBehaviour
    {
        // Order of Cockpit.Faces: main panel, touch display, standby horizon, then the two faces of the mission crew.
        static readonly string[] Names={"ScreenL","ScreenC","ScreenR","ScreenCtl","ScreenSys","ScreenMisL","ScreenMisR"};
        static readonly Page[] First={Page.Flight,Page.Map,Page.Engines,Page.Control,Page.Standby,Page.Radar,Page.Stores},
            FirstSide={Page.Camera,Page.Weapons,Page.FuelStrip,Page.Camera,Page.Camera,Page.Tracks,Page.Weapons};
        // Refresh period in seconds while seated, by page.
        static readonly float[] Period={.015f,.03f,.05f,.05f,.1f,.1f,.1f,.1f,.05f,.03f,.03f,.05f,.1f,.05f,.1f,.1f,.03f};       // seconds between two drawings of each page in the order of Page: flight with every frame, maps and needles fast, lists ten times a second
        internal const int Front=5;                                 // faces the pilots can touch
        const int Touchpad=3;                                       // the touch display
        static readonly int[] Wides={0,1,2,5,6};                    // faces with two windows, in the order of the keys on the touch display
        static bool Wide(int face)=>face<3 || face>4;
        const float Reading=3f;                                     // metres within which a face is kept up to date for a camera away from the pilot's seat
        static string[] EngineSlots=>Readings.EngineSlots;
        static readonly float[] Levels={.16f,.30f,.50f,.74f,1f};    // emission of the five brightness steps
        const float Night=.6f;                                      // share of the emission that is left in the dark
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
            internal Page page,side;                                // side only on the wide faces
            internal float due,sideDue;
            internal Texture2D picture;                             // the whole face; its copy in memory keeps the window that is not redrawn
            internal Material material;
            // Keys of both windows in pixels of the face: those of the page first, those of the side window from sideFrom on.
            internal readonly InstrumentPanel.Zone[] zones=new InstrumentPanel.Zone[96];
            internal int zoneCount,sideCount;
            internal bool dark,sideDark,drawn,sideDrawn;
            internal int viewX,viewY,viewW,viewH;                   // window of the camera picture, viewW 0 = none
            internal bool viewSide;
        }
        Face[] glass;
        Aircraft aircraft;
        VideoDisplay video;
        IFeed feed;
        int brightness=3,aimed=-1;
        Touch finger;
        float range=80,ignitionUntil=-1,radarScale;                 // radarScale 0 = follows the reach of the radar, km
        int chosen;                                                 // display whose pages the touch display changes, index of Wides
        internal bool Seated {get;private set;}
        /// <summary>Lamps of the front panel, set with every sample of the readings. 0 without power.</summary>
        internal int Lamps {get;private set;}
        internal bool LampTest=>Seated && Time.unscaledTime<lampsUntil;
        internal float Gain=>Levels[brightness]*Mathf.Lerp(1,Night,Weathering.DarkNow);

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
            if(table.Length!=Names.Length)throw new InvalidOperationException("BSO-1 display table has "+table.Length+" faces");
            d.faces=new MeshRenderer[table.Length];d.centres=new Vector3[table.Length];d.turns=new Quaternion[table.Length];
            for(int i=0;i<table.Length;i++)
            {
                if(table[i].name!=Names[i])throw new InvalidOperationException("BSO-1 display order: "+table[i].name);
                if(!Model.Screens.TryGetValue(Names[i],out var face) || !face)throw new InvalidOperationException("BSO-1 display missing: "+Names[i]);
                // Kept in the frame of the mesh, so aiming stays exact when the cockpit part moves or is unparented.
                d.faces[i]=face;
                // The middle comes from the lit mesh itself, which stands a little in front of the panel plane of the table.
                d.centres[i]=face.localBounds.center;
                float apart=Vector3.Distance(d.centres[i],face.transform.InverseTransformPoint(a.transform.TransformPoint(table[i].centre)));
                if(apart>.03f)Debug.LogError($"[BSO-1] Cockpit.g.cs is not from this art: {Names[i]} is {apart*1000:0} mm away");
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
            for(int i=0;i<EngineSlots.Length;i++)if(!d.jets[i])throw new InvalidOperationException("BSO1 engine display: no engine on "+EngineSlots[i]);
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
        /// <summary>The player of this aircraft looks out of its cockpit: the only time its levers, dials and lamps have to move.</summary>
        internal static bool InView(Aircraft own)=>CameraStateManager.cameraMode==CameraMode.cockpit && own &&
            GameManager.GetLocalAircraft(out var local) && local==own;

        void Begin()
        {
            glass=new Face[faces.Length];
            for(int i=0;i<glass.Length;i++)
                glass[i]=new Face{renderer=faces[i],shape=Cockpit.Faces[i],page=First[i],side=FirstSide[i],due=Time.unscaledTime,sideDue=Time.unscaledTime};
            readings=new Readings();
            lanes=new Lane[Lanes];
            for(int i=0;i<Lanes;i++)
            {
                lane=lanes[i]=new Lane();
                lane.painter=new Thread(Paint){IsBackground=true,Name="BSO1 glass "+(i+1),Priority=System.Threading.ThreadPriority.BelowNormal};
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

        // inside = cockpit view, which the game ties to the pilot's seat. The mission displays stand behind the pilots and face aft, so they are
        // drawn for a camera in front of them only: the free camera, or one that walks through the cabin.
        bool inside,online;
        readonly bool[] near=new bool[7];
        void Update()
        {
            if(!Mine){Seated=false;return;}
            inside=CameraStateManager.cameraMode==CameraMode.cockpit;
            var eye=Camera.main;
            if(!inside && (!eye || !faces[0] || (eye.transform.position-faces[0].transform.position).sqrMagnitude>SeeOutside*SeeOutside)){Seated=false;return;}
            for(int i=0;i<near.Length;i++)near[i]=eye && faces[i] && Near(eye.transform.position,i);
            if(glass==null)Begin();
            online=aircraft.cockpit && !aircraft.cockpit.IsDetached() && aircraft.cockpit.hitPoints>0;
            Seated=inside && online;
            Keys(Seated);
            Hold();
            foreach(var l in lanes)if(l.stage==2){lane=l;Collect();}
            foreach(var l in lanes)if(l.stage==0){lane=l;Send();}
        }
        /// <summary>The camera is close to this face and on the side it shines to. The face, not the pivot of its mesh.</summary>
        bool Near(Vector3 eye,int face)
        {
            var frame=faces[face].transform;var to=eye-frame.TransformPoint(centres[face]);
            return to.sqrMagnitude<Reading*Reading && Vector3.Dot(to,frame.rotation*turns[face]*Vector3.forward)<0;
        }
        /// <summary>Somebody can read this face now. The others keep their last picture.</summary>
        bool Seen(int face)=>near[face] || inside && face<Front;

        /// <summary>This window of the face is being drawn now.</summary>
        bool Busy(int face,bool side){foreach(var l in lanes)if(l.stage!=0 && l.job==face && l.side==side)return true;return false;}
        void Send()
        {
            float now=Time.unscaledTime,worst=0;
            int pick=-1;bool side=false;
            for(int i=0;i<glass.Length;i++)
            {
                var f=glass[i];
                if(!f.renderer || f.drawn && (!Wide(i) || f.sideDrawn) && !Seen(i) && (online || f.dark && (!Wide(i) || f.sideDark)))continue;
                for(int w=0;w<(Wide(i)?2:1);w++)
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
            if(side){face.sideDue=next;face.sideDark=!online;face.sideDrawn=true;}
            else{face.due=next;face.dark=!online;face.drawn=true;}
            readings.dark=!online;
            if(online)Sample(now);else Lamps=0;
            readings.view=video?video.view:0;readings.viewMode=video?video.mode:0;
            lane.panel.hover=pick==aimed?finger:Touch.None;
            lane.target=face.picture?face.picture.GetRawTextureData<Color32>():default;lane.placed=false;
            lane.at=side?InstrumentPanel.TallW:0;lane.wide=face.picture?face.picture.width:0;
            Snapshot<Readings>.Copy(readings,lane.data);
            lane.stage=1;
            lane.go.Set();
        }
        /// <summary>Seconds between two drawings. The display on the far side of the cockpit is redrawn half as often.</summary>
        float Every(int face,Page page)=>Period[(int)page]*(face==2?2:1);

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
                    Debug.LogError("[BSO-1] display page "+lane.page+" on "+Names[lane.job]+" failed, trying again every "+Retry+" s");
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
                bool big=Wide(lane.job);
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
        /// <summary>Copies the page with its smaller levels into the memory of the face texture. Every level of a wide face is divided at the same place.</summary>
        static void Paste(Lane l)
        {
            var panel=l.panel;var target=l.target;
            if(l.wide==panel.Width)
            {
                if(target.Length!=panel.Pixels.Length)throw new InvalidOperationException("BSO1 page size on "+Names[l.job]);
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
                if(glass==null || !online)return false;
                foreach(int i in Wides)if(glass[i].side==Page.Camera && Seen(i))return true;
                return false;
            }
        }

        static Texture2D Picture(Face face,int w,int h)=>new Texture2D(w,h,TextureFormat.RGBA32,InstrumentPanel.Mips,false)
        {
            name="BSO1_"+face.shape.name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.45f
        };
        // Lit material with an emission map, the two-keyword variant that the player build contains for native displays.
        static void Connect(Face face,int w,int h)
        {
            var tex=Picture(face,w,h);
            var mat=new Material(face.renderer.sharedMaterial){name="BSO1_"+face.shape.name};
            var tint=new Color(.28f,.28f,.28f);                     // low reflectance keeps contrast against a bright sky
            mat.color=tint;
            mat.mainTexture=tex;
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",tint);
            if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",tex);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.09f);
            if(!mat.HasProperty("_EmissionMap") || !mat.HasProperty("_EmissionColor"))throw new InvalidOperationException("BSO-1 display material has no emission: "+mat.shader.name);
            mat.EnableKeyword("_EMISSION");
            if(mat.HasProperty("_SpecularHighlights"))
            {
                mat.SetFloat("_SpecularHighlights",0);
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            }
            mat.SetTexture("_EmissionMap",tex);
            // The two windows of a wide face are drawn one after the other: until then the other half is black.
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
        // the middle mouse button presses it. Right Ctrl with 1, 2, 4 steps the main pages of the three front displays from left to right,
        // with 6, 7, 8 their side windows, 3 the brightness, 0 restores all faces. The mission displays are set on the touch display.
        static readonly KeyCode[] TallKeys={KeyCode.Alpha1,KeyCode.Alpha2,KeyCode.Alpha4},SideKeys={KeyCode.Alpha6,KeyCode.Alpha7,KeyCode.Alpha8};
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
            for(int i=0;i<TallKeys.Length;i++)
            {
                if(Input.GetKeyDown(TallKeys[i]))Step(i,false);
                if(Input.GetKeyDown(SideKeys[i]))Step(i,true);
            }
            if(Input.GetKeyDown(KeyCode.Alpha3)){brightness=(brightness+Levels.Length-1)%Levels.Length;Refresh();}
            if(Input.GetKeyDown(KeyCode.Alpha0))Restore();
        }
        void Restore()
        {
            for(int i=0;i<glass.Length;i++){glass[i].page=First[i];glass[i].side=FirstSide[i];glass[i].drawn=glass[i].sideDrawn=false;}
            brightness=3;range=80;radarScale=0;chosen=0;if(video)video.mode=0;
            Refresh();
        }
        void Redraw(int i){glass[i].due=glass[i].sideDue=0;}
        /// <summary>The camera has its first picture: the pages with a window for it are drawn at once.</summary>
        internal void RedrawPictures(){foreach(var f in glass)if(f.viewW>0){if(f.viewSide)f.sideDue=0;else f.due=0;}}
        void Refresh(){for(int i=0;i<glass.Length;i++)Redraw(i);}

        /// <summary>Next page of one window of a wide display.</summary>
        void Step(int i,bool side)
        {
            if(!Wide(i))return;
            var f=glass[i];
            if(side){f.side=Page.Camera+(f.side-Page.Camera+1)%SidePages;f.sideDue=0;}
            else{f.page=(Page)(((int)f.page+1)%TallPages);f.due=0;}
            glass[Touchpad].due=0;
        }
        const int TallPages=(int)Page.Camera,SidePages=Page.Control-Page.Camera;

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
                if(t<=0 || t>=nearest)continue;
                var p=ray.GetPoint(t)-centre;
                float u=Vector3.Dot(p,right)/f.shape.size.x+.5f,v=Vector3.Dot(p,up)/f.shape.size.y+.5f;
                if(u<0 || u>=1 || v<0 || v>=1)continue;
                nearest=t;hit=i;
                side=Wide(i) && f.picture && u*f.picture.width>=InstrumentPanel.TallW;
                touch=f.picture?InstrumentPanel.Find(f.zones,f.zoneCount,u*f.picture.width,v*f.picture.height):Touch.None;
            }
            return hit;
        }
        /// <summary>One press. Every aircraft action is the native call behind the matching key of the game.</summary>
        internal void Press(int index,Touch touch)
        {
            var f=glass[index];
            Redraw(index);glass[Touchpad].due=0;                    // the touch display shows the new state
            if(touch>=Touch.Pfd && touch<=Touch.Stat){if(Wide(index))f.page=Page.Flight+(touch-Touch.Pfd);return;}
            if(touch>=Touch.Cam && touch<=Touch.WpnSide){if(Wide(index))f.side=Page.Camera+(touch-Touch.Cam);return;}
            if(touch>=Touch.Face0 && touch<=Touch.Face4){chosen=touch-Touch.Face0;return;}
            if(touch>=Touch.Show0 && touch<Touch.Station0)
            {
                var other=glass[Wides[chosen]];
                if(touch<Touch.ShowSide0)other.page=Page.Flight+(touch-Touch.Show0);else other.side=Page.Camera+(touch-Touch.ShowSide0);
                other.drawn=other.sideDrawn=false;Redraw(Wides[chosen]);return;      // a mission display changes at once, also when nobody stands before it
            }
            switch(touch)
            {
                case Touch.RangeUp:range=Mathf.Min(320,range*2);return;
                case Touch.RangeDown:range=Mathf.Max(10,range*.5f);return;
                case Touch.RadarUp:radarScale=Mathf.Min(640,Scale()*2);return;
                case Touch.RadarDown:radarScale=Mathf.Max(20,Scale()*.5f);return;
                case Touch.ViewNext:if(video)video.mode=(video.mode+1)%4;Refresh();return;
                case Touch.ViewAuto:case Touch.ViewNose:case Touch.ViewBelly:case Touch.ViewTarget:if(video)video.mode=touch-Touch.ViewAuto;return;
                case Touch.LampTest:lampsUntil=Time.unscaledTime<lampsUntil?-1:Time.unscaledTime+10;return;
                case Touch.Reset:Restore();return;
                case Touch.Dimmer:brightness=Mathf.Max(0,brightness-1);Refresh();return;
                case Touch.Brighter:brightness=Mathf.Min(Levels.Length-1,brightness+1);Refresh();return;
            }
            if(!GameManager.flightControlsEnabled || !Mine)return;
            Operate(touch);
        }
    }
}

namespace BSO1
{
    // Actions and readings. Everything here runs on the main thread, only for the local player's aircraft.
    public sealed partial class Displays
    {
        const float WeakPart=Readings.Weak;
        const float MachMargin=.02f,MachDelay=1f;                   // same margin as the red digits of the flight page; seconds
        const float FireShown=45;                                   // seconds an engine that died of damage is shown as burning

        static readonly AccessTools.FieldRef<HighLiftDevice,float> Extended=AccessTools.FieldRefAccess<HighLiftDevice,float>("position");
        static readonly AccessTools.FieldRef<FuelTank,bool>
            Leaking=AccessTools.FieldRefAccess<FuelTank,bool>("isLeaking"),Burning=AccessTools.FieldRefAccess<FuelTank,bool>("onFire");
        static readonly AccessTools.FieldRef<Turbojet,float>
            FlowMin=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMin"),FlowMax=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMax");
        static readonly AccessTools.FieldRef<Turbojet,bool> Operable=AccessTools.FieldRefAccess<Turbojet,bool>("operable");
        static readonly AccessTools.FieldRef<NavLights,bool> LampsOn=AccessTools.FieldRefAccess<NavLights,bool>("isOn");
        internal static float Extension(HighLiftDevice d)=>Extended(d);

        FlightLimits limits;                                        // placard values
        FuelSystem fuel;
        Transform[] nodes;UnitPart[] nodeOwners;                    // moving surfaces in the order of InstrumentPanel.Surfaces
        readonly GearLeg[] legs=new GearLeg[3];                     // left, nose, right
        readonly UnitPart[] legParts=new UnitPart[3];
        readonly List<BayDoor>[] doors={new List<BayDoor>(),new List<BayDoor>(),new List<BayDoor>()};
        ControlsFilter.FlyByWire filter;
        PowerSupply power;
        UnitPart[] pieces;                                          // by health index of Readings
        UnitPart leftWing,rightWing;
        NavLights lamps;
        Spoilers spoilers;
        HighLiftDevice[] droops,flaps;
        FuelTank[] tanks;UnitPart[] tankParts;
        readonly List<Airbase> home=new List<Airbase>(),fields=new List<Airbase>();
        readonly List<MissionPosition.PositionResult> goals=new List<MissionPosition.PositionResult>();
        readonly Dictionary<UnitDefinition,float> reach=new Dictionary<UnitDefinition,float>();
        float nextHealth,nextMap,nextFuel,nextBases,nextClock,nextStores,nextRadar,nextDoor,lampsUntil=-1;
        int minute=-1,healthKey=-1;

        void Bind()
        {
            var parts=new Dictionary<string,UnitPart>();
            foreach(var p in GetComponentsInChildren<UnitPart>(true))parts[p.name]=p;
            parts["BSO1"]=GetComponent<UnitPart>();                  // the root is still called BSO1(Clone) until Unit.OnEnable
            UnitPart Need(string n)=>parts.TryGetValue(n,out var p) || parts.TryGetValue(ExtraParts.Owner(n),out p)?p:throw new KeyNotFoundException("BSO-1 displays: no part "+n);
            pieces=new UnitPart[2*Readings.Pieces];
            for(int i=0;i<Readings.Pieces;i++)
            {
                string n=InstrumentPanel.Plan[i].part;
                bool pair=n[n.Length-1]=='_' || n=="wing1_F" || n=="wing2_F";
                pieces[i]=Need(pair?n+"L":n);
                pieces[i+Readings.Pieces]=Need(pair?n+"R":n);
            }
            lamps=GetComponentInChildren<NavLights>(true);
            spoilers=GetComponent<Spoilers>();
            leftWing=Need("wing1_L");rightWing=Need("wing1_R");
            limits=GetComponent<FlightLimits>();fuel=GetComponent<FuelSystem>();
            if(!limits || !fuel)throw new InvalidOperationException("BSO-1 displays: limits or fuel system missing");
            var all=new Dictionary<string,Transform>();
            foreach(var t in GetComponentsInChildren<Transform>(true))all[t.name]=t;
            var table=InstrumentPanel.Surfaces;string missing="";
            nodes=new Transform[table.Length];nodeOwners=new UnitPart[table.Length];
            for(int i=0;i<table.Length;i++)
            {
                if(!Rigging.IsRow(table[i].node) || !all.TryGetValue(table[i].node,out nodes[i])){missing+=" "+table[i].node;continue;}
                nodeOwners[i]=Need(RigFrames.Row(table[i].node).owner);
            }
            if(missing!="")Debug.LogWarning("[BSO-1] systems page without"+missing);
            foreach(var leg in GetComponentsInChildren<GearLeg>(true))
            {
                if(!leg.gear)continue;
                float x=transform.InverseTransformPoint(leg.gear.transform.position).x;int i=Mathf.Abs(x)<.5f?1:x<0?0:2;
                legs[i]=leg;legParts[i]=Need(i==1?"cockpit":i==0?"gearbay_L":"gearbay_R");
            }
            var front=new List<HighLiftDevice>();var rear=new List<HighLiftDevice>();
            foreach(var h in GetComponentsInChildren<HighLiftDevice>(true))
                (h.name=="flap_L" || h.name=="flap_R" || h.name.StartsWith("wingRoot_",StringComparison.Ordinal)?rear:front).Add(h);     // the inner flap has no part of its own
            droops=front.ToArray();flaps=rear.ToArray();
            tanks=GetComponentsInChildren<FuelTank>(true);
            if(tanks.Length>16)throw new InvalidOperationException("BSO-1 displays: "+tanks.Length+" tanks");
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
                case Touch.WeaponNext:aircraft.weaponManager.NextWeaponStation();return;
                case Touch.BayA:case Touch.BayB:case Touch.BayC:
                    int bay=touch-Touch.BayA;readings.doorTest[bay]=!readings.doorTest[bay] && AtRest;nextDoor=0;return;
                case Touch.Ignition:
                    if(ignitionUntil<0){ignitionUntil=Time.unscaledTime+3;return;}
                    ignitionUntil=-1;aircraft.CmdToggleIgnition();EngineKeyUsed();return;
            }
            int station=touch-Touch.Station0;var all=aircraft.weaponStations;
            if(station<0 || station>=all.Count)return;
            aircraft.weaponManager.currentWeaponStation=all[station];
            aircraft.SetActiveStation((byte)station);
            var hud=SceneSingleton<CombatHUD>.i;
            if(hud)hud.ShowWeaponStation(all[station]);
        }
        bool OnGround=>aircraft.radarAlt<=.2f;
        bool AtRest=>OnGround && aircraft.speed<3f;
        /// <summary>Door test on the ground: the native doors shut by themselves, so they are asked again as long as the test runs. The doors are those of
        /// the hardpoints of a bay, so nothing is released.</summary>
        void Hold()
        {
            var on=readings.doorTest;
            if(!on[0] && !on[1] && !on[2])return;
            if(!AtRest || !online){on[0]=on[1]=on[2]=false;return;}
            if(Time.timeSinceLevelLoad<nextDoor && nextDoor>0)return;
            nextDoor=Time.timeSinceLevelLoad+.4f;
            for(int i=0;i<3;i++)
            {
                if(!on[i])continue;
                if(doors[i].Count==0)FindDoors();
                foreach(var d in doors[i])if(d)d.OpenDoor(1f);
            }
        }
        void FindDoors()
        {
            var sets=aircraft.weaponManager.hardpointSets;
            for(int i=0;i<sets.Length && i<StoreBay.OfSet.Length;i++)
            {
                int bay=StoreBay.OfSet[i];
                if(bay<0)continue;
                foreach(var p in sets[i].hardpoints)
                    if(p.bayDoors!=null)foreach(var d in p.bayDoors)if(d && !doors[bay].Contains(d))doors[bay].Add(d);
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
            r.lampTest=now<lampsUntil;r.chosen=chosen;r.chosenPage=glass[Wides[chosen]].page;r.chosenSide=glass[Wides[chosen]].side;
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
            if(first)SampleTargets(r);
            if(now>=nextStores){nextStores=now+.2f;SampleStores(r);}
            if(now>=nextRadar && (lane.page==Page.Radar || lane.page==Page.Tracks)){nextRadar=now+.15f;SampleRadar(r);}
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
            r.sound=LevelInfo.GetSpeedOfSound(r.msl);r.speed=aircraft.speed;r.mach=aircraft.speed/r.sound;
            r.climb=v.y;r.ground=Mathf.Sqrt(v.x*v.x+v.z*v.z);
            r.moving=v.sqrMagnitude>225;
            r.track=r.moving && r.ground>1?Mathf.Repeat(Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg,360):r.heading;
            r.drift=Mathf.DeltaAngle(r.heading,r.track);
            r.path=r.moving?Mathf.Asin(Mathf.Clamp(v.y/v.magnitude,-1,1))*Mathf.Rad2Deg:0;
            var local=frame.InverseTransformDirection(v);
            r.alpha=r.moving?Mathf.Atan2(-local.y,local.z)*Mathf.Rad2Deg:0;
            if(filter==null){filter=aircraft.GetControlsFilter().GetFlyByWire();r.alphaLimit=Fields.Get<float>(filter,"alphaLimiter");}
            r.stall=r.moving && r.agl>5 && r.alpha>r.alphaLimit+1;      // the limiter gives way by about a degree
            r.g=Vector3.Dot(aircraft.accel+Vector3.up,frame.up);
            r.loadLimit=limits.LoadLimit;r.machLimit=limits.MachLimit;
        }

        // After an air spawn the engines get their first fuel about a second late. That is no engine failure.
        const float StartGrace=4;
        readonly bool[] ran=new bool[Readings.EngineSlots.Length];
        readonly float[] died=new float[Readings.EngineSlots.Length];
        float engineStart=-1;
        void SampleEngines(Readings r)
        {
            r.flow=r.thrust=0;
            if(engineStart<0)engineStart=Time.timeSinceLevelLoad;
            for(int i=0;i<r.engines.Length;i++)
            {
                ref var e=ref r.engines[i];
                var jet=jets[i];var part=owners[i];
                if(!jet || !part || part.IsDetached()){e=new Readings.Engine{gone=true,core=-1,inlet=Condition(i,"intake"),nozzle=Condition(i,"nozzle")};continue;}
                float full=jet.GetMaxThrust(),total=Mathf.Max(0,jet.GetThrust());
                bool running=aircraft.Ignition && Operable(jet) && jet.GetSpoolPercentage()>.001f;
                float spool=jet.GetSpoolPercentage(),flow=running?Mathf.Lerp(FlowMin(jet),FlowMax(jet),spool):0;
                ran[i]|=running;
                // The game puts out an engine for good when it is shot up or under water. It has no fire of its own: the first while after a hit is shown as one.
                e.gone=false;e.damaged=part.hitPoints<WeakPart;
                bool dead=!Operable(jet);
                if(!dead)died[i]=0;else if(died[i]==0)died[i]=Time.timeSinceLevelLoad;
                e.dead=dead;e.fire=dead && e.damaged && Time.timeSinceLevelLoad<died[i]+FireShown;
                e.off=!running && (ran[i] || !aircraft.Ignition || Time.timeSinceLevelLoad>engineStart+StartGrace);
                e.rpm=jet.GetRPMRatio();e.thrust=total*.001f;e.total=full>0?total/full:0;e.flow=flow;
                e.core=Mathf.Clamp(part.hitPoints,0,100);e.inlet=Condition(i,"intake");e.nozzle=Condition(i,"nozzle");
                r.thrust+=e.thrust;
                r.flow+=flow;
            }
        }

        readonly UnitPart[] cowls=new UnitPart[2*Readings.EngineSlots.Length];
        /// <summary>Hit points of the inlet or the nozzle of an engine, -1 = gone.</summary>
        float Condition(int engine,string kind)
        {
            int k=2*engine+(kind=="intake"?0:1);
            var p=cowls[k];
            if(p is null)
            {
                string name=EngineSlots[engine].Replace("engine",kind);
                for(int i=0;i<pieces.Length;i++)if(pieces[i] && pieces[i].name==name)p=cowls[k]=pieces[i];
            }
            return !p || p.IsDetached()?-1:Mathf.Clamp(p.hitPoints,0,100);
        }

        void SampleControls(Readings r)
        {
            r.wingLost=!leftWing || leftWing.IsDetached() || !rightWing || rightWing.IsDetached();
            r.droop=Out(droops);r.flaps=Out(flaps);
            r.speedbrake=spoilers?Mathf.Clamp01(Mathf.Min(spoilers.Left,spoilers.Right)/Spoilers.DumpTravel):0;
            for(int i=0;i<nodes.Length;i++)
            {
                if(!nodes[i] || !nodeOwners[i] || nodeOwners[i].IsDetached()){r.surfaces[i]=float.NaN;continue;}
                var q=nodes[i].localRotation;
                float turn=Mathf.DeltaAngle(0,2*Mathf.Atan2(q.x,q.w)*Mathf.Rad2Deg);
                r.surfaces[i]=i<InstrumentPanel.LeadIn?-turn:turn;          // trailing edges count down as +
            }
            for(int i=0;i<3;i++)r.legs[i]=!legs[i] || !legs[i].gear || !legParts[i] || legParts[i].IsDetached()?-1:Mathf.Clamp01(legs[i].fraction);
            for(int i=0;i<3;i++)r.doors[i]=StoreBay.Openness(aircraft,i);
            r.grounded=OnGround;
            if(!power)power=aircraft.GetPowerSupply();
            r.charge=power?Mathf.Clamp01(power.GetCharge()):0;
            var g=aircraft.gearState;
            r.gear=g==LandingGear.GearState.LockedExtended?"DOWN":g==LandingGear.GearState.LockedRetracted?"UP":g==LandingGear.GearState.Uninitialized?"---":"MOVE";
            r.navLights=lamps && LampsOn(lamps);
            var set=aircraft.radar;
            r.radarFitted=set;r.radar=set && set.activated;var dish=set as Radar;r.jammed=dish && dish.IsJammed();
            r.finState=!RadarFin.Fitted(aircraft)?0:!RadarFin.Alive(aircraft)?4:r.jammed?3:r.radar?2:1;
            r.radarReach=r.finState>0 && r.finState<4?RadarFin.Range(aircraft):set?set.GetRadarRange():0;
            r.surfaceReach=r.finState>0 && r.finState<4?RadarFin.SurfaceRange:0;
            if(dish!=known){known=dish;cone=dish?Fields.Get<float>(dish,"radarCone"):0;}
            r.radarCone=cone>0?Mathf.Min(cone,180):180;r.radarRange=Scale();
            r.assist=aircraft.flightAssist;r.ignition=aircraft.Ignition;
            var counter=aircraft.countermeasureManager.GetActiveCountermeasure();
            r.counter=counter?counter.displayName:"NONE";r.counterLeft=counter?counter.ammo:0;
            var warning=aircraft.GetMissileWarningSystem();
            r.missiles=0;
            if(warning)foreach(var m in warning.knownMissiles)if(m && !m.disabled)r.missiles++;
        }
        Radar known;float cone;
        /// <summary>Range of the radar page in km: the pilot's own choice, else the first step beyond the reach of the radar.</summary>
        float Scale()
        {
            if(radarScale>0)return radarScale;
            float step=40;while(step<640 && step*1000<readings.radarReach)step*=2;
            return step;
        }
        static float Out(HighLiftDevice[] set)
        {
            float most=0;
            foreach(var d in set)if(d)most=Mathf.Max(most,Extended(d));
            return Mathf.Clamp01(most);
        }

        void SampleFuel(Readings r)
        {
            r.fuelKg=r.fuelMax=0;r.leak=r.burning=false;r.tankCount=tanks.Length;
            for(int i=0;i<tanks.Length;i++)
            {
                var t=tanks[i];
                bool gone=!t || !tankParts[i] || tankParts[i].IsDetached();
                r.tanks[i]=new Readings.Tank{name=gone?r.tanks[i].name:tankParts[i].name,gone=gone,level=gone?0:t.fuelMass,capacity=gone?1:t.GetCapacity()};
                if(gone)continue;
                r.fuelKg+=t.fuelMass;r.fuelMax+=t.GetCapacity();
                r.leak|=Leaking(t);r.burning|=Burning(t);
            }
            r.fuel=r.fuelMax>0?r.fuelKg/r.fuelMax:0;
            r.endurance=r.flow>.05f?r.fuelKg/r.flow/60:0;
            r.mass=fuel.Mass>0?fuel.Mass:aircraft.GetMass();r.maxMass=aircraft.definition.aircraftInfo.maxWeight;r.transfer=fuel.Transfer;
            float Share(float station)=>(station-FuelSystem.MacNose)/FuelSystem.MacLength*100;
            float target=Share(fuel.CentreTarget);
            r.cg=Share(fuel.CentreStation);r.cgFore=target-FuelSystem.LimitFore;r.cgAft=target+FuelSystem.LimitAft;
            for(int i=0;i<r.curve.Length;i++)r.curve[i]=Share(Mathf.Lerp(FuelSystem.CentreSlow,FuelSystem.CentreFast,CompressibleFlow.ShiftAt(i*Readings.CurveStep)));
        }

        // ---- stores ----
        struct Store{internal Weapon weapon;internal WeaponStation station;internal int round,count,rack;}
        readonly List<Store> stores=new List<Store>();
        readonly List<Readings.Round> laid=new List<Readings.Round>();
        readonly List<float> angles=new List<float>();
        static readonly AccessTools.FieldRef<WeaponStation,int> NextWeapon=AccessTools.FieldRefAccess<WeaponStation,int>("weaponIndex");
        int storesKey=-1;float layAgain;
        static string Called(WeaponInfo info)=>!info?"---":string.IsNullOrEmpty(info.shortName)?info.weaponName:info.shortName;
        void SampleStores(Readings r)
        {
            var arms=aircraft.weaponManager;var all=aircraft.weaponStations;var sets=arms.hardpointSets;var current=arms.currentWeaponStation;
            r.stationCount=Mathf.Min(all.Count,r.stations.Length);r.activeStation=-1;
            int key=all.Count;
            for(int i=0;i<r.stationCount;i++)
            {
                var s=all[i];bool active=s==current;
                if(active)r.activeStation=i;
                r.stations[i]=new Readings.Station{name=Called(s.WeaponInfo),left=s.Ammo,full=s.FullAmmo,active=active,range=s.WeaponInfo?s.WeaponInfo.targetRequirements.maxRange:0};
                key=key*31+s.Weapons.Count;if(s.Weapons.Count>0 && s.Weapons[0])key=key*31+s.Weapons[0].GetInstanceID();
            }
            r.nextReady=current!=null && current.WeaponInfo?Mathf.Max(0,current.WeaponInfo.fireInterval-(Time.timeSinceLevelLoad-current.LastFiredTime)):0;
            // Armory rounds get their meshes a little after the load, so the sizes are taken once more.
            if(key!=storesKey){storesKey=key;layAgain=Time.unscaledTime+2;Lay(r,all,sets);}
            else if(layAgain>0 && Time.unscaledTime>layAgain){layAgain=0;Lay(r,all,sets);}
            for(int i=0;i<r.racks.Length;i++)
            {
                bool gone=false;
                if(i<sets.Length)foreach(var p in sets[i].hardpoints)gone|=!p.part || p.part.IsDetached();
                r.racks[i].gone=gone;r.racks[i].left=0;r.racks[i].active=false;
            }
            WeaponStation counted=null;Weapon next=null;
            foreach(var q in stores)
            {
                if(q.station!=counted)
                {
                    // The station fires its weapons in order from its own index on.
                    counted=q.station;next=null;
                    if(counted==current)for(int i=Mathf.Max(0,NextWeapon(counted));i<counted.Weapons.Count && !next;i++)if(counted.Weapons[i] && counted.Weapons[i].GetAmmoLoaded()>0)next=counted.Weapons[i];
                }
                int left=q.weapon?q.weapon.GetAmmoLoaded():0;bool active=q.station==current,lost=q.rack>=0 && r.racks[q.rack].gone;
                if(lost)left=0;
                if(q.rack>=0){r.racks[q.rack].left+=left;r.racks[q.rack].active|=active;}
                for(int i=0;i<q.count;i++)
                {
                    ref var at=ref r.rounds[q.round+i];
                    int gone=q.count-Mathf.Min(q.count,left);
                    at.gone=i<gone;at.active=active;at.next=active && q.weapon && q.weapon==next && i==gone;
                }
            }
        }
        /// <summary>Place and size of every round, once for each load. The size comes from the meshes that hang there.</summary>
        void Lay(Readings r,List<WeaponStation> all,HardpointSet[] sets)
        {
            stores.Clear();laid.Clear();angles.Clear();
            for(int i=0;i<r.racks.Length;i++)r.racks[i]=default;
            foreach(var s in all)
                foreach(var w in s.Weapons)
                {
                    if(!w)continue;
                    int rack=Rack(sets,w),full=Mathf.Clamp(w.GetFullAmmo(),1,16);
                    if(rack>=r.racks.Length)rack=-1;
                    if(rack>=0){r.racks[rack].full+=w.GetFullAmmo();r.racks[rack].store??=Called(w.info);}
                    if(laid.Count+full>r.rounds.Length)continue;
                    var box=Box(w);
                    var axis=rack>=0 && sets[rack].hardpoints[0].transform?transform.InverseTransformPoint(sets[rack].hardpoints[0].transform.position):Vector3.zero;
                    stores.Add(new Store{weapon=w,station=s,round=laid.Count,count=full,rack=rack});
                    for(int i=0;i<full;i++)
                    {
                        laid.Add(new Readings.Round{s=Rig.Datum-box.center.z,length=Mathf.Clamp(box.size.z,.4f,9.6f),width=Mathf.Clamp(Mathf.Min(box.size.x,box.size.y),.12f,1.1f),rack=rack,lane=-1});
                        angles.Add(Mathf.Atan2(box.center.x-axis.x,box.center.y-axis.y)+i*.001f);
                    }
                }
            // Rounds at the same station of a bay stand side by side in the order of their place round the drum.
            for(int k=0;k<r.racks.Length;k++)
            {
                int most=0;
                for(int i=0;i<laid.Count;i++)
                {
                    if(laid[i].rack!=k)continue;
                    int lane=0,row=0;
                    for(int j=0;j<laid.Count;j++)
                    {
                        if(laid[j].rack!=k || Mathf.Abs(laid[j].s-laid[i].s)>.4f*laid[i].length)continue;
                        row++;if(angles[j]<angles[i] || angles[j]==angles[i] && j<i)lane++;
                    }
                    var q=laid[i];q.lane=lane;laid[i]=q;most=Mathf.Max(most,row);
                }
                for(int i=0;i<laid.Count;i++)if(laid[i].rack==k){var q=laid[i];q.lanes=most;laid[i]=q;}
            }
            laid.CopyTo(r.rounds);r.roundCount=laid.Count;
        }
        static readonly AccessTools.FieldRef<Weapon,Hardpoint> Pylon=AccessTools.FieldRefAccess<Weapon,Hardpoint>("hardpoint");
        static int Rack(HardpointSet[] sets,Weapon w)
        {
            var pylon=Pylon(w);
            if(pylon!=null)for(int i=0;i<sets.Length;i++)if(sets[i].hardpoints.Contains(pylon))return i;
            // Else by its place: the mount hangs under the transform of its hardpoint.
            for(int i=0;i<sets.Length;i++)
                foreach(var p in sets[i].hardpoints)if(p.transform && w.transform.IsChildOf(p.transform))return i;
            return -1;
        }
        /// <summary>Box round the meshes of one weapon in the aircraft frame.</summary>
        Bounds Box(Weapon w)
        {
            var box=new Bounds(transform.InverseTransformPoint(w.transform.position),Vector3.zero);bool first=true;
            foreach(var f in w.GetComponentsInChildren<MeshFilter>(true))
            {
                if(!f.sharedMesh)continue;
                var b=f.sharedMesh.bounds;
                for(int i=0;i<8;i++)
                {
                    var at=transform.InverseTransformPoint(f.transform.TransformPoint(b.center+Vector3.Scale(b.extents,new Vector3((i&1)*2-1,(i&2)-1,(i&4)*.5f-1))));
                    if(first){box=new Bounds(at,Vector3.zero);first=false;}else box.Encapsulate(at);
                }
            }
            return box;
        }

        // ---- radar picture ----
        readonly List<Readings.Contact> hostile=new List<Readings.Contact>(),friendly=new List<Readings.Contact>();
        readonly HashSet<Unit> byRadar=new HashSet<Unit>();
        static readonly Comparison<Readings.Contact> Nearest=(a,b)=>a.range.CompareTo(b.range);
        const int Numbered=12,MostHostile=110;
        /// <summary>What the own radar sees now, what the data link of the faction knows, and the own side. Nothing else.</summary>
        void SampleRadar(Readings r)
        {
            r.contactCount=r.listed=r.hostileAir=r.hostileSurface=r.ownTracks=0;
            var hq=aircraft.NetworkHQ;
            hostile.Clear();friendly.Clear();byRadar.Clear();
            if(!hq)return;
            var here=aircraft.transform.GlobalPosition();var set=aircraft.radar;
            if(set && set.activated)foreach(var u in set.detectedTargets)if(u)byRadar.Add(u);
            var targets=aircraft.weaponManager.GetTargetList();
            foreach(var pair in hq.trackingDatabase)
            {
                var track=pair.Value;
                if(!track.TryGetUnit(out var unit) || !unit || unit.disabled || unit.NetworkHQ==hq || !Kind(unit,out var kind))continue;
                var at=track.GetPosition();var d=at-here;
                int seen=byRadar.Contains(unit)?2:track.Observed()?1:0;
                if(kind==Readings.Kind.Air || kind==Readings.Kind.Missile)r.hostileAir++;else r.hostileSurface++;
                if(seen==2)r.ownTracks++;
                hostile.Add(new Readings.Contact{x=d.x,z=d.z,range=Mathf.Sqrt(d.x*d.x+d.z*d.z),height=at.y,heading=seen>0?unit.transform.eulerAngles.y:0,speed=seen>0?unit.speed:0,
                    kind=kind,seen=seen,name=unit.definition.unitName,selected=targets.Contains(unit)});
            }
            int friends=0;
            foreach(var unit in UnitRegistry.allUnits)
            {
                if(!unit || unit.disabled || unit==aircraft || unit.NetworkHQ!=hq || !Kind(unit,out var kind))continue;
                friends++;
                if(kind==Readings.Kind.Missile)continue;
                var at=unit.transform.GlobalPosition();var d=at-here;
                friendly.Add(new Readings.Contact{x=d.x,z=d.z,range=Mathf.Sqrt(d.x*d.x+d.z*d.z),height=at.y,heading=unit.transform.eulerAngles.y,speed=unit.speed,kind=kind,seen=1,friend=true});
            }
            r.friends=friends;
            hostile.Sort(Nearest);friendly.Sort(Nearest);
            for(int i=0;i<hostile.Count && i<MostHostile;i++)
            {
                var c=hostile[i];
                if(i<Numbered){c.number=i+1;r.listed++;}
                r.contacts[r.contactCount++]=c;
            }
            for(int i=0;i<friendly.Count && r.contactCount<r.contacts.Length;i++)r.contacts[r.contactCount++]=friendly[i];
        }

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
                case "BSO1":return "CTR BODY";
                case "fuselage_R":return "AFT BODY";
                case "tail":return "AFT CONE";
                case "wingRoot_":return "WING ROOT";
                case "wing1_":return "INNER WING";
                case "wing2_":return "OUTER WING";
                case "wingtip_":return "WING TIP";
                case "wing1_F":return "INNER DROOP";
                case "wing2_F":return "OUTER DROOP";
                case "flap_":return "FLAP";
                case "aileron_":return "ELEVON";
                case "intake_":return "INNER INLET";
                case "engine_":return "INNER ENGINE";
                case "nozzle_":return "INNER NOZZLE";
                case "intakeO_":return "OUTER INLET";
                case "engineO_":return "OUTER ENGINE";
                case "nozzleO_":return "OUTER NOZZLE";
                case "tail_":return "TAILPLANE";
                case "elevator_":return "ELEVATOR";
                case "gearbay_":return "MAIN GEAR";
            }
            return part.ToUpperInvariant();     // nose, cockpit, fin, rudder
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
            for(int i=0;i<r.engines.Length;i++)key=key*31+(r.engines[i].gone?4:r.engines[i].fire?3:r.engines[i].dead?2:r.engines[i].off?1:0);
            r.cold=!aircraft.Ignition && !r.moving;                 // engines switched off on the ground are no fault
            key=key*31+(r.leak?1:0)+(r.cold?2:0)+(r.burning?4:0)+(r.finState==4?8:0)+(r.doors[0]<0?16:0)+(r.doors[1]<0?32:0)+(r.doors[2]<0?64:0);
            if(key==healthKey)return;                               // no string work while nothing changes
            healthKey=key;r.faultCount=r.faultMore=0;
            for(int i=0;i<r.engines.Length;i++)
            {
                var e=r.engines[i];
                if(e.gone || e.dead || e.off && !r.cold)Fault(r,"ENG "+(i+1)+(e.gone?" LOST":e.fire?" FIRE":e.dead?" DEAD":" OFF"),e.gone || e.dead?2:1);
            }
            if(r.burning)Fault(r,"TANK FIRE",2);
            if(r.leak)Fault(r,"FUEL LEAK",2);
            if(r.finState==4)Fault(r,"RADAR FIN LOST",2);
            for(int i=0;i<3;i++)if(r.doors[i]<0)Fault(r,i==0?"BAY A LOST":i==1?"BAY B LOST":"BAY C LOST",2);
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
        const float ApproachSpeed=125;                              // m/s: slower than this near the ground means landing
        void Alert(Readings r)
        {
            bool fast=TooFast(r);
            string text=null;int level=2;
            bool fire=false,lost=false,off=false,failed=false;int dead=0;
            for(int i=0;i<r.engines.Length;i++){fire|=r.engines[i].fire;failed|=r.engines[i].dead;lost|=r.engines[i].gone;off|=r.engines[i].off;if(r.engines[i].gone || r.engines[i].dead)dead++;}
            bool air=r.agl>5 && r.moving;
            if(r.missiles>0)text="MISSILE INBOUND";
            else if(fire)text="ENGINE FIRE";
            else if(r.burning)text="TANK FIRE";
            else if(air && r.agl<150 && r.climb<0 && r.speed<ApproachSpeed && r.gear=="UP")text="GEAR UP";
            else if(r.moving && r.gear=="DOWN" && r.agl<8 && r.pitch>InstrumentPanel.TailTouch-1)text="TAIL CLEARANCE";
            else if(r.stall)text="ALPHA";
            else if(r.wingLost)text="WING LOST";
            else if(r.leak)text="FUEL LEAK";
            else if(r.fuel<.10f)text="FUEL LOW";
            else
            {
                level=1;
                if(dead>1){level=2;text=dead==2?"TWO ENGINES OUT":dead==3?"THREE ENGINES OUT":"NO ENGINES";}
                else if(lost)text="ENGINE LOST";
                else if(dead>0 || air && off)text="ENGINE OUT";
                else if(r.finState==4)text="RADAR FIN LOST";
                else if(r.mass>r.maxMass*1.01f)text="OVERWEIGHT";
                else if(r.lost+r.damaged>0)text="DAMAGE";
                else if(fast)text="MACH LIMIT";
                else if(r.fuel<.20f)text="FUEL";
                else if(air && (r.cg<r.cgFore || r.cg>r.cgAft))text="CG LIMIT";
                else if(!r.ignition && BootHandler.IsBooting)text="THROTTLE UP TO START";     // the game says it on its own screen, which this cockpit does not show
            }
            r.alert=text;r.alertLevel=text==null?0:level;
            // Bits: warning, caution, fire, low altitude, load limit. Order of StandbyInstruments. The fire lamp stays on for an engine that the
            // game has put out for good, also after the pages have gone from ENGINE FIRE to ENGINE OUT.
            if(r.lampTest){Lamps=31;return;}
            Lamps=(r.alertLevel==2?1:0)|(r.alertLevel==1?2:0)|(failed?4:0)|(air && r.agl<150 && r.gear=="UP"?8:0)|(r.moving && r.g>r.loadLimit*.95f?16:0);
        }
    }
}
