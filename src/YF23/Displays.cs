using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace YF23
{
    /// <summary>
    /// Drives the eight display faces of the local player's YF-23. The main thread fills one set of readings, a worker thread draws one
    /// page at a time, the main thread uploads it one or more frames later: never more than one page per frame, nothing while nobody looks.
    /// Face, engine and part references are serialized with the inactive prefab, so each spawned aircraft has its own.
    /// Aircraft of other players and of the AI allocate no texture, no material and no thread.
    /// Faces: four tall portals, the up-front panel between them, the centre display below it, the standby instrument and the key panel.
    /// </summary>
    public sealed partial class Displays : MonoBehaviour
    {
        // The first eight are the tabs of a portal, in the order of the page keys (InstrumentPanel.Tabs_, Touch.Pfd to Touch.Surfaces).
        internal enum Page { Flight, Map, Stores, Targets, Engines, Fuel, Status, Surfaces, UpFront, Centre, Keys, Standby }
        const int Tabs=InstrumentPanel.TabCount;
        static readonly float[] Period={.015f,.03f,.1f,.1f,.05f,.1f,.1f,.05f,.1f,.03f,.1f,.03f};       // seconds between two drawings of each page in the order of Page: flight with every frame, maps and needles fast, lists ten times a second
        const float Idle=1.5f;                                      // a face outside the pilot's view is not older than this when he looks back
        // First page of each face, in the order of Cockpit.Faces.
        static readonly string[] Names={"ScreenA","ScreenB","ScreenC","ScreenD","ScreenTop","ScreenE","ScreenStby","ScreenK"};
        static readonly Page[] First={Page.Flight,Page.Map,Page.Stores,Page.Engines,Page.UpFront,Page.Centre,Page.Standby,Page.Keys};
        const int Portals=4,Watch=3,CentreFace=5;                   // the portals change pages, portal D shows faults by itself
        static readonly string[] Slots={"engine_L","engine_R"};
        static readonly float[] Levels={.16f,.30f,.50f,.74f,1f};    // emission of the five brightness steps
        const float SeeOutside=40f;                                 // metres from which an outside camera still gets live pages

        public MeshRenderer[] faces;
        public Vector3[] centres;
        public Quaternion[] turns;
        public Turbojet[] jets;
        public UnitPart[] owners;

        const float Never=-1000;
        sealed class Face
        {
            internal MeshRenderer renderer;
            internal CockpitFace shape;
            internal Page page;
            internal float last=Never,rest,taken;                   // last time it went to the worker, earliest next time after a fault, age of the picture
            internal Texture2D picture;
            internal Material material;
            internal readonly InstrumentPanel.Zone[] zones=new InstrumentPanel.Zone[48];
            internal int zoneCount;
            internal bool dark,blank;                               // black page ordered, black page shown
            internal Page shown=Page.Standby;                       // page in the picture now
            internal int feed;                                      // Readings.feed of the centre page in the picture. 0: it shows the horizontal situation
        }
        Face[] glass;
        Aircraft aircraft;
        VideoDisplay video;
        int brightness=3,aimed=-1;
        Touch finger;
        float range=80,near=40,ignitionUntil=-1;                    // kilometres on the map, on the centre display
        int view;                                                   // centre display: 0 automatic, 1 camera, 2 horizontal situation
        bool nav;WeaponStation left;                                // navigation mode, and the weapon that was selected when the pilot took it
        bool watching=true;                                         // portal D follows the faults until the pilot picks a page there
        internal bool Seated {get;private set;}
        /// <summary>Lamps of the front panel, set with every sample of the readings. 0 without power.</summary>
        internal int Lamps {get;private set;}
        internal float Gain=>Levels[brightness]*hour;
        float hour=1;                                               // 1 by day, Night in the dark. The game dims its own screens to a quarter there
        const float Night=.4f;
        static float Hour(float t)=>Mathf.Lerp(Night,1,Mathf.Clamp01(Mathf.Min((t-5.2f)/1.6f,(18.8f-t)/1.6f)));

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
            internal int job;internal float sent;                   // picture in work and the time of its readings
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

        /// <summary>Face of the camera picture, named to VideoDisplay and the in-game check.</summary>
        internal static MeshRenderer CameraScreen=>Model.Screens[Names[CentreFace]];

        internal static void Install(Aircraft a)
        {
            var d=a.gameObject.AddComponent<Displays>();
            var table=Cockpit.Faces;
            if(table.Length!=Names.Length)throw new InvalidOperationException("YF23 display table has "+table.Length+" faces");
            d.faces=new MeshRenderer[table.Length];d.centres=new Vector3[table.Length];d.turns=new Quaternion[table.Length];
            for(int i=0;i<table.Length;i++)
            {
                if(table[i].name!=Names[i])throw new InvalidOperationException("YF23 display order: "+table[i].name);
                if(!Model.Screens.TryGetValue(Names[i],out var face) || !face)throw new InvalidOperationException("YF23 display missing: "+Names[i]);
                // Kept in the frame of the mesh, so aiming stays exact when the cockpit part moves or is unparented.
                d.faces[i]=face;
                d.centres[i]=face.transform.InverseTransformPoint(a.transform.TransformPoint(table[i].centre));
                float apart=Vector3.Distance(d.centres[i],face.localBounds.center);
                if(apart>.02f)Log.Error($"Cockpit.g.cs is not from this art: {Names[i]} is {apart*1000:0} mm away, touch will miss");
                d.turns[i]=Quaternion.Inverse(face.transform.rotation)*a.transform.rotation*Quaternion.LookRotation(-table[i].normal,table[i].up);
                // The lit face stands some millimetres in front of the panel plane: the finger is measured on the mesh itself.
                var into=d.turns[i]*Vector3.forward;
                d.centres[i]+=into*Vector3.Dot(face.localBounds.center-d.centres[i],into);
            }
            d.jets=new Turbojet[Slots.Length];d.owners=new UnitPart[Slots.Length];
            foreach(var jet in a.GetComponentsInChildren<Turbojet>(true))
            {
                var part=jet.GetComponentInParent<UnitPart>(true);
                int i=part?Array.IndexOf(Slots,part.name):-1;
                if(i<0)continue;
                if(d.jets[i])throw new InvalidOperationException("Two engines on "+part.name);
                d.jets[i]=jet;d.owners[i]=part;
            }
            for(int i=0;i<Slots.Length;i++)if(!d.jets[i])throw new InvalidOperationException("YF23 engine display: no engine on "+Slots[i]);
        }

        // References are taken while the aircraft is still one hierarchy. In flight the game unparents its parts.
        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            video=GetComponent<VideoDisplay>();
            Bind();
        }

        bool Mine=>aircraft && GameManager.GetLocalAircraft(out var local) && local==aircraft;

        void Begin()
        {
            glass=new Face[faces.Length];
            for(int i=0;i<glass.Length;i++)glass[i]=new Face{renderer=faces[i],shape=Cockpit.Faces[i],page=First[i]};
            readings=new Readings();
            lanes=new Lane[Lanes];
            for(int i=0;i<Lanes;i++)
            {
                lane=lanes[i]=new Lane();
                lane.painter=new Thread(Paint){IsBackground=true,Name="YF23 glass "+(i+1),Priority=System.Threading.ThreadPriority.BelowNormal};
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
                    Draw(l.panel,l.data,l.page);
                    l.panel.Shrink();
                    if(l.target.IsCreated && l.target.Length==l.panel.Pixels.Length){l.target.CopyFrom(l.panel.Pixels);l.placed=true;}
                }
                catch(Exception e){l.fault=e;}                      // reported on the main thread, see Collect
                l.stage=2;
            }
        }
        internal static void Draw(InstrumentPanel panel,Readings r,Page page)
        {
            switch(page)
            {
                case Page.UpFront:panel.Canvas(InstrumentPanel.FrontW,InstrumentPanel.FrontH);break;
                case Page.Centre:panel.Canvas(InstrumentPanel.WideW,InstrumentPanel.WideH);break;
                case Page.Keys:panel.Canvas(InstrumentPanel.KeysW,InstrumentPanel.KeysH);break;
                case Page.Standby:panel.Canvas(InstrumentPanel.StbyW,InstrumentPanel.StbyH);break;
                default:panel.Canvas(InstrumentPanel.TallW,InstrumentPanel.TallH);break;
            }
            if(r.dark){panel.Blank();return;}
            switch(page)
            {
                case Page.Flight:panel.Flight(r);break;
                case Page.Map:panel.Map(r);break;
                case Page.Stores:panel.Stores(r);break;
                case Page.Targets:panel.Targets(r);break;
                case Page.Engines:panel.Engines(r);break;
                case Page.Fuel:panel.Fuel(r);break;
                case Page.Status:panel.Status(r);break;
                case Page.Surfaces:panel.Surfaces(r);break;
                case Page.UpFront:panel.UpFront(r);break;
                case Page.Centre:panel.Centre(r);break;
                case Page.Keys:panel.Keys(r);break;
                case Page.Standby:panel.Standby(r);break;
            }
        }

        void Update()
        {
            if(!Mine){Seated=false;return;}
            bool inside=CameraStateManager.cameraMode==CameraMode.cockpit;
            var eye=Eye(inside);
            if(!inside && (!eye || !faces[0] || (eye.transform.position-faces[0].transform.position).sqrMagnitude>SeeOutside*SeeOutside)){Seated=false;return;}
            if(glass==null)Begin();
            Look(eye);
            bool online=aircraft.cockpit && !aircraft.cockpit.IsDetached() && aircraft.cockpit.hitPoints>0;
            bool seated=inside && online;
            // From outside the pages are drawn six times less often. All are due on the seat; one goes to the worker and one is uploaded per
            // frame as always, so all are new after some frames and no frame carries more than usual.
            if(seated && !Seated)Refresh();
            Seated=seated;
            Keys(Seated);
            foreach(var l in lanes)if(l.stage==2){lane=l;Collect();}
            foreach(var l in lanes)if(l.stage==0){lane=l;Send(online,inside);}
        }

        /// <summary>Camera the player looks through. The cockpit is drawn by a camera of its own.</summary>
        static Camera Eye(bool inside)
        {
            var state=inside?SceneSingleton<CameraStateManager>.i:null;
            var overlay=state?state.cockpitCamRender:null;
            return overlay && overlay.isActiveAndEnabled?overlay:Camera.main;
        }
        readonly bool[] looked=new bool[Cockpit.Faces.Length];       // by face: it stands in the field of view and shows its front
        /// <summary>Calculated, not asked from Renderer.isVisible: that one is true only after a camera of the game has really drawn the face.</summary>
        void Look(Camera eye)
        {
            float high=eye?Mathf.Tan(eye.fieldOfView*.5f*Mathf.Deg2Rad):0,wide=eye?high*eye.aspect:0;
            for(int i=0;i<looked.Length;i++)
            {
                looked[i]=false;
                if(!eye || !faces[i])continue;
                var body=faces[i].transform;var from=eye.transform;
                var centre=body.TransformPoint(centres[i]);
                var at=from.InverseTransformPoint(centre);
                float edge=Cockpit.Faces[i].size.magnitude*.5f,far=Mathf.Max(0,at.z);
                looked[i]=at.z>-edge && Mathf.Abs(at.x)-edge<far*wide && Mathf.Abs(at.y)-edge<far*high && Vector3.Dot(body.rotation*turns[i]*Vector3.forward,centre-from.position)>0;
            }
        }
        /// <summary>Seconds between two drawings of this face now.</summary>
        float Beat(int i,bool inside)
        {
            float beat=Period[(int)glass[i].page];
            return !inside?beat*6:looked[i]?beat:Mathf.Clamp(beat*8,.4f,Idle);
        }
        /// <summary>Age of every picture in seconds, in the order of the faces. For the in-game check.</summary>
        internal float[] Ages()
        {
            var ages=new float[Names.Length];
            for(int i=0;i<ages.Length;i++)ages[i]=glass==null || !glass[i].picture?float.PositiveInfinity:Time.unscaledTime-glass[i].taken;
            return ages;
        }

        /// <summary>This picture is being drawn now.</summary>
        bool Busy(int face){foreach(var l in lanes)if(l.stage!=0 && l.job==face)return true;return false;}
        void Send(bool online,bool inside)
        {
            float now=Time.unscaledTime,worst=0;
            int pick=-1;
            for(int i=0;i<glass.Length;i++)
            {
                var f=glass[i];
                // The one that is the most beats behind goes first, so none can be crowded out by the fast ones. From outside a face that
                // the camera does not see keeps its picture: all are drawn again as soon as the player sits down.
                if(!f.renderer || Busy(i) || f.rest>now || !online && f.dark || !inside && f.material && !looked[i])continue;
                float late=(now-f.last)/Beat(i,inside);
                if(late>=1 && late>worst){worst=late;pick=i;}
            }
            if(pick<0)return;
            var face=glass[pick];
            lane.job=pick;lane.page=face.page;lane.sent=now;
            face.last=now;
            face.dark=!online;
            readings.dark=!online;
            if(online)Sample(face.page,now);else Lamps=0;
            // Damage or a failed engine: the engine portal turns into the systems page, and back when all is repaired.
            if(watching && online && glass[Watch].page!=(readings.faultCount>0?Page.Status:Page.Engines))Turn(Watch,readings.faultCount>0?Page.Status:Page.Engines);
            lane.panel.hover=pick==aimed?finger:Touch.None;
            lane.target=face.picture?face.picture.GetRawTextureData<Color32>():default;lane.placed=false;
            Snapshot<Readings>.Copy(readings,lane.data);
            lane.stage=1;
            lane.go.Set();
        }
        void Turn(int i,Page page){glass[i].page=page;glass[i].last=Never;}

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
                    Log.Error("display page "+lane.page+" on "+Names[lane.job]+" failed, trying again every "+Retry+" s",lane.fault);
                }
                lane.fault=null;face.rest=Time.unscaledTime+Retry;lane.stage=0;
                return;
            }
            if(face.renderer)
            {
                if(!face.material)Connect(face,lane.panel.Width,lane.panel.Height);
                if(!lane.placed)
                {
                    var target=face.picture.GetRawTextureData<Color32>();
                    if(target.Length!=lane.panel.Pixels.Length)throw new InvalidOperationException("YF23 page size on "+Names[lane.job]);
                    target.CopyFrom(lane.panel.Pixels);
                }
                face.picture.Apply(false);
                Array.Copy(lane.panel.zones,face.zones,lane.panel.zoneCount);
                face.zoneCount=lane.panel.zoneCount;
                face.shown=lane.page;face.blank=lane.data.dark;face.taken=lane.sent;
                if(lane.page==Page.Centre)
                {
                    face.feed=face.blank?0:lane.data.feed;
                    if(face.feed>0 && video)video.Compose(face.picture);
                }
                Light(face,lane.job);
                pagesDrawn++;
            }
            lane.stage=0;
        }

        static readonly int BaseMap=Shader.PropertyToID("_BaseMap"),Emission=Shader.PropertyToID("_EmissionMap"),Glow=Shader.PropertyToID("_EmissionColor");
        static void Show(Face f,Texture shown)
        {
            f.material.mainTexture=shown;
            if(f.material.HasProperty(BaseMap))f.material.SetTexture(BaseMap,shown);
            f.material.SetTexture(Emission,shown);
        }
        void Light(Face face,int index)
        {
            Texture shown=face.shown==Page.Centre && !face.blank && face.feed>0 && video && video.Composite?video.Composite:face.picture;
            if(face.material.mainTexture!=shown)Show(face,shown);
            face.material.SetColor(Glow,Color.white*(Gain*(index==aimed?1.15f:1f)));
        }
        /// <summary>The centre page goes back to its own texture before the camera picture is destroyed. An empty emission map would glow white.</summary>
        internal void Forget(Texture lost)
        {
            if(glass==null)return;
            foreach(var f in glass)if(f.material && f.material.mainTexture==lost)Show(f,f.picture);
        }
        /// <summary>The centre display is to show a picture: of the camera the pilot chose, or by itself while the game's own camera runs.</summary>
        bool Picture=>view==1 || view==0 && !nav && video && video.native;
        /// <summary>The centre display is in view and shows a picture, so the camera has to run.</summary>
        internal bool WantsVideo=>glass!=null && Seated && Picture && glass[CentreFace].renderer && looked[CentreFace];
        /// <summary>A new camera picture is laid into the last centre page. The page itself is drawn less often than the picture changes.</summary>
        internal void Recompose()
        {
            if(glass==null)return;
            var f=glass[CentreFace];
            if(f.shown!=Page.Centre || f.blank || !f.picture)return;
            if(f.feed!=video.Feed)f.last=Never;                     // title and mode belong to another picture: draw the page again now
            if(f.feed==0)return;                                    // it was drawn as horizontal situation and has no window yet
            video.Compose(f.picture);Light(f,CentreFace);
        }

        // Lit material with an emission map, the two-keyword variant that the player build contains for native displays.
        static void Connect(Face face,int w,int h)
        {
            string name="YF23_"+face.shape.name;
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,InstrumentPanel.Mips,false)
            {
                name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.45f
            };
            var mat=new Material(face.renderer.sharedMaterial){name=name};
            var tint=new Color(.28f,.28f,.28f);                     // low reflectance keeps contrast against a bright sky
            mat.color=tint;
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",tint);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.09f);
            if(!mat.HasProperty(Emission) || !mat.HasProperty(Glow))throw new InvalidOperationException("YF23 display material has no emission: "+mat.shader.name);
            mat.EnableKeyword("_EMISSION");
            if(mat.HasProperty("_SpecularHighlights"))
            {
                mat.SetFloat("_SpecularHighlights",0);
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            }
            face.picture=tex;face.material=mat;
            Show(face,tex);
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
        // Hold Right Ctrl: the point in the middle of the view (or the free mouse pointer) is the finger. The key under it
        // lights up, the middle mouse button presses it. Right Ctrl with 1, 2, 4, 5 steps the page of the four
        // portals from left to right, 3 the brightness, 6 the centre display, 0 restores all faces.
        void Keys(bool online)
        {
            bool armed=online && Application.isFocused && Time.timeScale>0 && Input.GetKey(KeyCode.RightControl) &&
                !DynamicMap.mapMaximized && !RadialMenuMain.IsInUse();
            int face=-1;
            var touch=Touch.None;
            if(armed)
            {
                var eye=Eye(true);
                if(eye)
                {
                    var pointer=Cursor.visible && Cursor.lockState!=CursorLockMode.Locked?Input.mousePosition:new Vector3(Screen.width*.5f,Screen.height*.5f);
                    face=HitTest(eye.ScreenPointToRay(pointer),out touch);
                }
            }
            if(face!=aimed || touch!=finger)
            {
                if(aimed>=0)glass[aimed].last=Never;
                aimed=face;finger=touch;
                if(face>=0)glass[face].last=Never;
            }
            if(ignitionUntil>0 && Time.unscaledTime>ignitionUntil)ignitionUntil=-1;
            if(!armed)return;
            if(Input.GetMouseButtonDown(2) && face>=0)
            {
                if(touch!=Touch.None)Press(face,touch);
                else if(face<Portals)Step(face);
            }
            if(Input.GetKeyDown(KeyCode.Alpha1))Step(0);
            if(Input.GetKeyDown(KeyCode.Alpha2))Step(1);
            if(Input.GetKeyDown(KeyCode.Alpha4))Step(2);
            if(Input.GetKeyDown(KeyCode.Alpha5))Step(3);
            if(Input.GetKeyDown(KeyCode.Alpha6)){view=(view+1)%3;glass[CentreFace].last=Never;}
            if(Input.GetKeyDown(KeyCode.Alpha3)){brightness=(brightness+Levels.Length-1)%Levels.Length;Refresh();}
            if(Input.GetKeyDown(KeyCode.Alpha0))Restore();
        }
        void Refresh(){foreach(var f in glass)f.last=Never;}
        void Restore()
        {
            for(int i=0;i<glass.Length;i++)glass[i].page=First[i];
            brightness=3;range=80;near=40;view=0;watching=true;if(video)video.narrow=false;
            Refresh();
        }

        void Step(int i)
        {
            if(i==Watch)watching=false;
            Turn(i,(Page)(((int)glass[i].page+1)%Tabs));
        }

        /// <summary>Face under the ray and the key on it. Uses the generated face table and the page as it is drawn now.</summary>
        internal int HitTest(Ray ray,out Touch touch)
        {
            touch=Touch.None;
            int hit=-1;float nearest=3f;                            // metres
            for(int i=0;i<glass.Length;i++)
            {
                var f=glass[i];
                if(!f.renderer || First[i]==Page.Standby)continue;  // the standby instrument has no keys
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
                touch=f.picture?InstrumentPanel.Find(f.zones,f.zoneCount,u*f.picture.width,v*f.picture.height):Touch.None;
            }
            return hit;
        }

        // A parked aircraft waits for its first throttle movement with the engines off (BootHandler, since 0.35). That movement toggles the ignition, so
        // it would stop engines that this key has started. The engine key of the game says that it was used; this one has to do the same.
        void EngineKeyUsed()
        {
            if(!aircraft.TryGetPilotPlayerState(out var pilot) || Fields.Get<bool>(pilot,"hasUsedThrottle"))return;
            Fields.Set(pilot,"hasUsedThrottle",true);
            Fields.Get<Action<bool>>(pilot,"OnFirstThrottleUse")?.Invoke(true);
        }

        /// <summary>One press. Every aircraft action is the native call behind the matching key of the game.</summary>
        internal void Press(int index,Touch touch)
        {
            var f=glass[index];
            f.last=Never;
            if(touch>=Touch.Pfd && touch<=Touch.Surfaces)
            {
                if(index==Watch)watching=false;
                f.page=Page.Flight+(touch-Touch.Pfd);
                return;
            }
            switch(touch)
            {
                case Touch.RangeUp:if(index==CentreFace)near=Mathf.Min(320,near*2);else range=Mathf.Min(320,range*2);return;
                case Touch.RangeDown:if(index==CentreFace)near=Mathf.Max(10,near*.5f);else range=Mathf.Max(10,range*.5f);return;
                case Touch.Zoom:if(video)video.narrow=!video.narrow;return;
                case Touch.ViewAuto:view=0;return;
                case Touch.ViewCam:view=1;return;
                case Touch.ViewMap:view=2;return;
                case Touch.Reset:Restore();return;
                case Touch.Dimmer:brightness=Mathf.Max(0,brightness-1);Refresh();return;
                case Touch.Brighter:brightness=Mathf.Min(Levels.Length-1,brightness+1);Refresh();return;
            }
            if(!GameManager.flightControlsEnabled || !Mine)return;
            Operate(touch);
        }
    }
}

namespace YF23
{
    // Actions and readings. Everything here runs on the main thread, only for the local player's aircraft.
    public sealed partial class Displays
    {
        const float MacNose=7.95f,MacLength=8.21f;                  // mean chord of the plain wing: leading edge (m aft of the nose), length
        const float CgFore=35.9f,CgAft=44.5f;                       // caution band, % of the mean chord: s 10.9 to 11.6, between the nose wheel load and the tip-back limit
        const float AlphaCaution=FlightLimits.CommandAlpha,AlphaLimit=FlightLimits.CommandAlpha+10;    // degrees: amber digits where the flight control system starts to push back, warning beyond its stop
        const float WeakPart=Readings.Weak;
        const float MachMargin=.02f,MachDelay=1f;                   // same margin as the red digits of the flight page; seconds

        static readonly AccessTools.FieldRef<HighLiftDevice,float> Extended=AccessTools.FieldRefAccess<HighLiftDevice,float>("position");
        static readonly AccessTools.FieldRef<FuelTank,bool>
            Leaking=AccessTools.FieldRefAccess<FuelTank,bool>("isLeaking"),Burning=AccessTools.FieldRefAccess<FuelTank,bool>("onFire");
        static readonly AccessTools.FieldRef<Turbojet,float>
            FlowMin=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMin"),FlowMax=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMax");
        static readonly AccessTools.FieldRef<Turbojet,JetNozzle[]> Outlets=AccessTools.FieldRefAccess<Turbojet,JetNozzle[]>("nozzles");

        static readonly AccessTools.FieldRef<Weapon,Hardpoint> Pylon=AccessTools.FieldRefAccess<Weapon,Hardpoint>("hardpoint");
        static readonly AccessTools.FieldRef<NavLights,bool> LampsOn=AccessTools.FieldRefAccess<NavLights,bool>("isOn");
        static readonly AccessTools.FieldRef<Radar,float> Cone=AccessTools.FieldRefAccess<Radar,float>("radarCone");   // degrees to each side
        static readonly AccessTools.FieldRef<Airbrake,float> Brake=AccessTools.FieldRefAccess<Airbrake,float>("openAmount");
        static readonly AccessTools.FieldRef<MessageUI,ChatBox> Radio=AccessTools.FieldRefAccess<MessageUI,ChatBox>("chat");

        FlightLimits limits;                                        // placard values
        UnitPart[] pieces;                                          // by health index of Readings
        UnitPart leftWing,rightWing;
        NavLights lamps;
        PilotControls levers;Radar scanner;
        Transform[] hinges,roots;UnitPart[] hinged;float[] senses;  // by Readings.surface: moving end, frame of its first hinge, owner, sign
        Transform[] flapsOut=new Transform[Slots.Length];           // upper nozzle flaps, as they are drawn
        HighLiftDevice[] flaps;Airbrake[] brakes;
        MessageUI messages;
        FuelTank[] tanks;UnitPart[] tankParts;
        readonly List<Airbase> home=new List<Airbase>(),fields=new List<Airbase>();
        readonly List<MissionPosition.PositionResult> goals=new List<MissionPosition.PositionResult>();
        readonly Dictionary<UnitDefinition,float> reach=new Dictionary<UnitDefinition,float>();
        float nextHealth,nextMap,nextFuel,nextStores,nextBases,nextClock;
        int minute=-1,healthKey=-1;

        void Bind()
        {
            var parts=new Dictionary<string,UnitPart>();
            foreach(var p in GetComponentsInChildren<UnitPart>(true))parts[p.name]=p;
            parts["YF23"]=GetComponent<UnitPart>();                  // the root is still called YF23(Clone) until Unit.OnEnable
            UnitPart Need(string n)=>parts.TryGetValue(n,out var p)?p:throw new KeyNotFoundException("YF23 displays: no part "+n);
            pieces=new UnitPart[2*Readings.Pieces];
            for(int i=0;i<Readings.Pieces;i++)
            {
                string n=InstrumentPanel.Plan[i].part;
                bool pair=InstrumentPanel.Pair(n);
                pieces[i]=Need(pair?n+"L":n);
                pieces[i+Readings.Pieces]=Need(pair?n+"R":n);
            }
            lamps=GetComponentInChildren<NavLights>(true);
            BindSurfaces(parts);
            levers=GetComponent<PilotControls>();
            leftWing=Need("wing1_L");rightWing=Need("wing1_R");
            limits=GetComponent<FlightLimits>();
            var rear=new List<HighLiftDevice>();                    // the leading edge has records of the same type, they are never enabled
            foreach(var h in GetComponentsInChildren<HighLiftDevice>(true))if(h.name.StartsWith("flap_",StringComparison.Ordinal))rear.Add(h);
            flaps=rear.ToArray();brakes=GetComponentsInChildren<Airbrake>(true);
            tanks=GetComponentsInChildren<FuelTank>(true);
            if(tanks.Length>16)throw new InvalidOperationException("YF23 displays: "+tanks.Length+" tanks");
            tankParts=new UnitPart[tanks.Length];
            for(int i=0;i<tanks.Length;i++)tankParts[i]=tanks[i].GetComponentInParent<UnitPart>(true);
        }

        // Leading edge flap, flap, aileron, ruddervator, left then right: first and last hinge of the chain. The nodes between them carry the
        // droop, the speed brake and the roll command, so the angle between both ends is what the pilot would see on the wing.
        static readonly string[] Hinges={"YF23_Pivot_wing1_FL",null,"YF23_Pivot_wing1_FR",null,"YF23_Droop_flap_L","YF23_Pivot_flap_L","YF23_Droop_flap_R","YF23_Pivot_flap_R",
            "YF23_Droop_aileron_L","YF23_Pivot_aileron_L","YF23_Droop_aileron_R","YF23_Pivot_aileron_R","YF23_Pivot_elevator_L",null,"YF23_Pivot_elevator_R",null};
        static readonly string[] NozzleFlaps={"YF23_Nozzle_L","YF23_Nozzle_R"};
        static readonly string[] LegDoors={"YF23_Door_F","YF23_Door_F_Aft","YF23_Door_L","YF23_Door_R"};
        readonly Transform[] legDoors=new Transform[LegDoors.Length];
        static readonly float[] NozzleFull=Array.ConvertAll(NozzleFlaps,n=>RigFrames.Row(n).full);
        void BindSurfaces(Dictionary<string,UnitPart> parts)
        {
            int n=Hinges.Length/2;
            hinges=new Transform[n];roots=new Transform[n];hinged=new UnitPart[n];senses=new float[n];
            foreach(var t in GetComponentsInChildren<Transform>(true))
            {
                int k=Array.IndexOf(NozzleFlaps,t.name),i=Array.IndexOf(Hinges,t.name);
                if(k>=0)flapsOut[k]=t;
                k=Array.IndexOf(LegDoors,t.name);
                if(k>=0)legDoors[k]=t;
                if(i<0)continue;
                var row=RigFrames.Row(t.name);
                if(i%2==1 || Hinges[i+1]==null)hinges[i/2]=t;
                if(i%2==1)continue;
                roots[i/2]=t.parent;parts.TryGetValue(row.owner,out hinged[i/2]);
                // Plus = moving edge down. A turn with plus about an axis to the right lowers what is ahead of it: the leading edge, but it lifts a trailing edge.
                senses[i/2]=Mathf.Sign(row.axis.x)*(i<4?1:-1);
            }
            string missing="";
            for(int i=0;i<n;i++)if(!hinges[i] || !roots[i] || !hinged[i])missing+=" "+Hinges[2*i];
            for(int i=0;i<Slots.Length;i++)if(!flapsOut[i])missing+=" "+NozzleFlaps[i];
            if(missing!="")Log.Error("flight control page: no hinge for"+missing);
        }
        static float Angle(Quaternion q)=>Mathf.DeltaAngle(0,2*Mathf.Atan2(q.x,q.w)*Mathf.Rad2Deg);
        void SampleSurfaces(Readings r)
        {
            for(int i=0;i<r.surface.Length;i++)
                r.surface[i]=hinges[i] && roots[i] && hinged[i] && !hinged[i].IsDetached()?senses[i]*Angle(Quaternion.Inverse(roots[i].rotation)*hinges[i].rotation):float.NaN;
        }

        // ---- actions ----
        void Operate(Touch touch)
        {
            var arms=aircraft.weaponManager;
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
                case Touch.WeaponPrev:arms.PreviousWeaponStation();return;
                case Touch.WeaponNext:arms.NextWeaponStation();return;
                case Touch.Ignition:
                    if(ignitionUntil<0){ignitionUntil=Time.unscaledTime+3;return;}
                    ignitionUntil=-1;aircraft.CmdToggleIgnition();EngineKeyUsed();return;
            }
            if(touch==Touch.Comm)
            {
                // The one radio of the game is its message line. It opens under the same conditions as with its own key.
                var box=Box();
                if(box && ChatBox.ChatAllowed && !PlayerSettings.cinematicMode && !box.gameObject.activeSelf)box.Open();
                return;
            }
            if(touch==Touch.ModeNav){nav=true;left=arms.currentWeaponStation;return;}
            if(touch>=Touch.ModeAir && touch<=Touch.ModeGun)
            {
                nav=false;
                Seek(touch==Touch.ModeAir?Readings.Use.Air:touch==Touch.ModeGround?Readings.Use.Ground:Readings.Use.Gun);
                return;
            }
            int station=touch-Touch.Station0;
            if(station>=0 && station<aircraft.weaponStations.Count)Select(station);
        }
        ChatBox Box()
        {
            if(!messages)messages=SceneSingleton<MessageUI>.i;
            return messages?Radio(messages):null;
        }
        /// <summary>Next loaded weapon of one kind after the selected one, or the one that is selected already.</summary>
        void Seek(Readings.Use use)
        {
            var all=aircraft.weaponStations;
            int from=all.IndexOf(aircraft.weaponManager.currentWeaponStation);
            for(int i=1;i<=all.Count;i++)
            {
                int k=(Mathf.Max(from,-1)+i+all.Count)%all.Count;
                if(all[k].Ammo<=0 || Use(all[k].WeaponInfo)!=use)continue;
                if(k!=from)Select(k);
                return;
            }
        }
        static Readings.Use Use(WeaponInfo info)=>!info?Readings.Use.Other:info.gun?Readings.Use.Gun:
            info.effectiveness.antiAir>info.effectiveness.antiSurface?Readings.Use.Air:info.effectiveness.antiSurface>0||info.effectiveness.antiRadar>0?Readings.Use.Ground:Readings.Use.Other;
        void Select(int station)
        {
            var arms=aircraft.weaponManager;
            arms.currentWeaponStation=aircraft.weaponStations[station];
            aircraft.SetActiveStation((byte)station);
            SceneSingleton<CombatHUD>.i.ShowWeaponStation(arms.currentWeaponStation);
        }
        // ---- readings ----
        int sampled=-1;
        void Sample(Page page,float now)
        {
            var r=readings;
            bool first=sampled!=Time.frameCount;sampled=Time.frameCount;      // the lanes of one frame share what all pages need
            r.imperial=PlayerSettings.unitSystem==PlayerSettings.UnitSystem.Imperial;
            r.dimmer=brightness;r.mapRange=page==Page.Centre?near:range;r.view=view;
            r.ignitionArmed=ignitionUntil>0?ignitionUntil-now:0;
            if(now>=nextClock)
            {
                nextClock=now+1;
                float day=Mathf.Repeat(NetworkSceneSingleton<LevelInfo>.i.timeOfDay,24);
                hour=Hour(day);
                int m=(int)(day*60)%1440;
                if(m!=minute){minute=m;r.clock=(m/60).ToString("00")+":"+(m%60).ToString("00");}
            }
            if(first)SampleFlight(r,now);
            if(first)SampleEngines(r);
            if(first)SampleControls(r);
            if(now>=nextFuel){nextFuel=now+.5f;SampleFuel(r);}
            if(now>=nextStores){nextStores=now+.3f;SampleStores(r);}
            if(first)SampleTargets(r);
            if(page==Page.Surfaces)SampleSurfaces(r);
            if(video)video.Describe(r);
            if(!Picture)r.feed=0;
            Track(r);
            if(now>=nextMap && (page==Page.Map || page==Page.Centre && r.feed==0 || r.markCount==0)){nextMap=now+.2f;SampleMap(r,now);}
            Carry(r);
            if(first)Steer(r);
            if(now>=nextHealth){nextHealth=now+.25f;SampleHealth(r);}
            Alert(r);
        }

        float paceTime=-1,pace;
        void SampleFlight(Readings r,float now)
        {
            var frame=aircraft.cockpit.transform;
            float sx=frame.right.y,sy=frame.up.y,h=Mathf.Sqrt(sx*sx+sy*sy);
            r.sine=h>.0001f?sx/h:0;r.cosine=h>.0001f?sy/h:1;
            r.pitch=Mathf.Asin(Mathf.Clamp(frame.forward.y,-1,1))*Mathf.Rad2Deg;
            r.heading=frame.eulerAngles.y;
            var v=aircraft.rb?aircraft.rb.velocity:Vector3.zero;
            r.msl=aircraft.transform.GlobalPosition().y;
            r.agl=Mathf.Max(0,aircraft.radarAlt);
            r.speed=aircraft.speed;r.mach=aircraft.speed/LevelInfo.GetSpeedOfSound(r.msl);
            r.climb=v.y;
            // Gain of speed over about a second, for the trend mark of the speed tape.
            float gap=now-paceTime;
            if(paceTime<0 || gap>2){paceTime=now;pace=r.speed;r.push=0;}
            else if(gap>.25f){r.push=Mathf.Lerp(r.push,(r.speed-pace)/gap,.4f);paceTime=now;pace=r.speed;}
            r.ground=Mathf.Sqrt(v.x*v.x+v.z*v.z);
            r.moving=v.sqrMagnitude>225;
            r.track=r.moving && r.ground>1?Mathf.Repeat(Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg,360):r.heading;
            r.drift=Mathf.DeltaAngle(r.heading,r.track);
            r.path=r.moving?Mathf.Asin(Mathf.Clamp(v.y/v.magnitude,-1,1))*Mathf.Rad2Deg:0;
            var local=frame.InverseTransformDirection(v);
            r.alpha=r.moving?Mathf.Atan2(-local.y,local.z)*Mathf.Rad2Deg:0;
            r.stall=r.moving && r.agl>5 && r.alpha>AlphaCaution;
            r.g=Vector3.Dot(aircraft.accel+Vector3.up,frame.up);
            r.loadLimit=limits.LoadLimit;r.machLimit=limits.MachLimit;r.alphaLimit=AlphaCaution;
        }

        // After an air spawn the engines get their first fuel about a second late. That is no engine failure.
        const float StartGrace=4;
        readonly bool[] ran=new bool[Slots.Length];
        float engineStart=-1;
        void SampleEngines(Readings r)
        {
            r.flow=0;
            if(engineStart<0)engineStart=Time.timeSinceLevelLoad;
            for(int i=0;i<Slots.Length;i++)
            {
                ref var e=ref r.engines[i];
                var jet=jets[i];var part=owners[i];
                float old=e.egt;
                if(!jet || !part || part.IsDetached()){e=new Readings.Engine{gone=true};continue;}
                float full=jet.GetMaxThrust(),total=Mathf.Max(0,jet.GetThrust());
                float wet=0,flow=0,most=0;
                bool running=aircraft.Ignition && jet.GetSpoolPercentage()>.001f;
                foreach(var n in Outlets(jet))if(n){flow+=n.GetFuelConsumption();most+=n.GetMaxThrust();}
                float dry=Mathf.Min(total,jet.GetThrustRatio()*Mathf.Max(0,full-most));
                wet=total-dry;
                if(full>0)r.military=(full-most)/full;
                if(running)flow+=Mathf.Lerp(FlowMin(jet),FlowMax(jet),jet.GetSpoolPercentage());else flow=0;
                ran[i]|=running;
                e.gone=false;e.fire=jet.engineFire;e.damaged=part.hitPoints<WeakPart;
                e.off=!running && (ran[i] || !aircraft.Ignition || Time.timeSinceLevelLoad>engineStart+StartGrace);
                e.rpm=jet.GetRPMRatio();e.dry=dry*.001f;e.wet=wet*.001f;e.total=full>0?total/full:0;e.flow=flow;
                float burn=most>0?Mathf.Clamp01(wet/most):0,spool=jet.GetSpoolPercentage();
                // The game has no gas temperature. Estimate from spool, reheat, fire and wear, and the page says so.
                float heat=running?410+500*spool+90*burn+(e.fire?260:0)+(100-Mathf.Clamp(part.hitPoints,0,100))*1.2f:15;
                e.egt=old<=0?heat:Mathf.MoveTowards(old,heat,Mathf.Max(8,Mathf.Abs(heat-old)*.12f));
                e.nozzle=flapsOut[i]?Mathf.Clamp01(Angle(flapsOut[i].localRotation)/NozzleFull[i]):0;
                r.flow+=flow;
            }
        }

        void SampleControls(Readings r)
        {
            r.wingLost=!leftWing || leftWing.IsDetached() || !rightWing || rightWing.IsDetached();
            for(int i=0;i<r.doors.Length;i++)r.doors[i]=StoreBay.Openness(aircraft,i);
            r.flaps=Out(flaps);r.brake=0;
            foreach(var b in brakes)if(b)r.brake=Mathf.Max(r.brake,Mathf.Clamp01(Brake(b)));
            var g=aircraft.gearState;
            r.gear=g==LandingGear.GearState.LockedExtended?"DOWN":g==LandingGear.GearState.LockedRetracted?"UP":g==LandingGear.GearState.Uninitialized?"---":"MOVE";
            r.legDoors=false;
            foreach(var door in legDoors)if(door)r.legDoors|=Mathf.Abs(Angle(door.localRotation))>2;
            r.navLights=lamps && LampsOn(lamps);
            r.radarFitted=aircraft.radar;r.radar=aircraft.radar && aircraft.radar.activated;
            r.radarRange=r.radarCone=0;r.jammed=false;
            if(r.radar)
            {
                if(!scanner)scanner=aircraft.radar as Radar;
                r.radarRange=aircraft.radar.GetRadarRange();
                if(scanner){r.radarCone=Cone(scanner);r.jammed=scanner.IsJammed();}
            }
            if(levers){r.stickPitch=levers.Pull;r.stickRoll=levers.Bank;r.pedal=levers.Pedal;r.throttle=levers.Power;}
            var chat=Box();r.comm=chat && chat.gameObject.activeSelf;
            r.assist=aircraft.flightAssist;r.ignition=aircraft.Ignition;
            var counter=aircraft.countermeasureManager.GetActiveCountermeasure();
            r.counter=counter?counter.displayName:"NONE";r.counterLeft=counter?counter.ammo:0;
            var warning=aircraft.GetMissileWarningSystem();
            r.missiles=r.threats=0;
            if(!warning)return;
            var own=transform.position;
            foreach(var m in warning.knownMissiles)
            {
                if(!m || m.disabled)continue;
                r.missiles++;
                if(r.threats==r.threat.Length)continue;
                var d=m.transform.position-own;
                r.threat[r.threats]=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360);r.threatRange[r.threats++]=d.magnitude;
            }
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
            r.cgMac=(Flight.Station(aircraft)-MacNose)/MacLength*100;r.cgFore=CgFore;r.cgAft=CgAft;
        }

        void StoreShape(int set,float length,float mass){foreach(var l in lanes)l.panel.StoreShape(set,length,mass);}
        void SampleStores(Readings r)
        {
            var arms=aircraft.weaponManager;
            var current=arms.currentWeaponStation;
            if(nav && current!=left)nav=false;                      // the pilot chose another weapon with the key of the game
            r.stationCount=0;r.mode=nav?0:-1;r.arm=current==null?0:current.SafetyIsOn(aircraft)?1:2;
            foreach(var s in aircraft.weaponStations)
            {
                if(r.stationCount==r.stations.Length)break;
                var info=s.WeaponInfo;var use=Use(info);
                r.stations[r.stationCount++]=new Readings.Station{name=info?string.IsNullOrEmpty(info.shortName)?info.weaponName:info.shortName:"---",
                    left=s.Ammo,full=Mathf.Max(s.Ammo,s.FullAmmo),active=s==current,range=info?info.targetRequirements.maxRange:0,use=use};
                if(s==current && !nav)r.mode=(int)use>0?(int)use:-1;
            }
            var sets=arms.hardpointSets;
            r.rackCount=Mathf.Min(sets.Length,r.racks.Length);
            for(int i=0;i<r.rackCount;i++)
            {
                var k=new Readings.Rack{place=Where(i),gone=sets[i].hardpoints.Count>0};
                foreach(var p in sets[i].hardpoints)
                {
                    bool gone=!p.part || p.part.IsDetached();
                    k.gone&=gone;
                    if(!gone)continue;
                    if(p.transform && transform.InverseTransformPoint(p.transform.position).x<0)k.portGone=true;else k.starGone=true;
                }
                // The jamming pod is a countermeasure, not a weapon: no station carries it and it has no rounds, but it hangs on its pylon.
                var hung=sets[i].mount.WeaponMount;
                if(hung && !hung.info && !k.gone){k.store=hung.mountName;k.left=k.full=1;StoreShape(i,0,0);}
                r.racks[i]=k;
            }
            foreach(var s in aircraft.weaponStations)
                foreach(var w in s.Weapons)
                {
                    int i=w?Set(sets,Pylon(w)):-1;
                    if(i<0 || i>=r.rackCount)continue;
                    ref var k=ref r.racks[i];
                    int left=w.GetAmmoTotal(),full=Mathf.Max(left,w.GetFullAmmo());     // with the belts still to be loaded, as the station counts
                    k.left+=left;k.full+=full;
                    if(transform.InverseTransformPoint(w.transform.position).x<0){k.port+=left;k.portFull+=full;}
                    if(k.store==null && w.info)
                    {
                        k.store=string.IsNullOrEmpty(w.info.shortName)?w.info.weaponName:w.info.shortName;
                        var kind=w.info.weaponPrefab && w.info.weaponPrefab.TryGetComponent<Unit>(out var round)?round.definition:null;
                        StoreShape(i,kind?kind.length:0,w.info.massPerRound>0?w.info.massPerRound:kind?kind.mass:0);
                    }
                    k.active|=s==current;
                }
        }
        static Readings.Place Where(int set)=>set switch
        {
            Fit.Gun=>Readings.Place.Gun,Fit.FrontBay=>Readings.Place.Front,Fit.MainGround=>Readings.Place.Ground,Fit.MainAir=>Readings.Place.Air,
            Fit.Inner=>Readings.Place.Inner,Fit.Outer=>Readings.Place.Outer,_=>Readings.Place.Other
        };

        static int Set(HardpointSet[] sets,Hardpoint p)
        {
            if(p!=null)
                for(int i=0;i<sets.Length;i++)if(sets[i].hardpoints.Contains(p))return i;
            return -1;
        }

        void SampleTargets(Readings r)
        {
            var hq=aircraft.NetworkHQ;
            var list=aircraft.weaponManager.GetTargetList();
            var own=aircraft.transform.GlobalPosition();
            r.targetCount=0;r.targetTotal=list.Count;r.lased=false;
            var pace=aircraft.rb?aircraft.rb.velocity:Vector3.zero;
            foreach(var unit in list)
            {
                if(r.targetCount==r.targets.Length)break;
                if(!unit || !hq || !hq.TryGetKnownPosition(unit,out var spot))continue;
                var d=spot-own;
                // Speed and heading only while the data link sees the unit, as on the screen of the game.
                bool fresh=hq.IsTargetPositionAccurate(unit,20f);
                float away=Mathf.Sqrt(d.x*d.x+d.y*d.y+d.z*d.z),closure=away>1?Vector3.Dot(pace-(fresh && unit.rb?unit.rb.velocity:Vector3.zero),new Vector3(d.x,d.y,d.z)/away):0;
                if(r.targetCount==0)r.lased=hq.IsTargetLased(unit);
                r.targets[r.targetCount++]=new Readings.Target{name=unit.definition.unitName,hostile=unit.NetworkHQ!=hq,
                    bearing=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360),range=Mathf.Sqrt(d.x*d.x+d.z*d.z),height=spot.y,speed=fresh?unit.speed:float.NaN,heading=unit.transform.eulerAngles.y,closure=closure,fresh=fresh};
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
            r.markCount=r.friends=r.hostiles=r.seen=0;
            float clean=Mathf.Max(aircraft.definition.radarSize,1e-6f);
            r.signature=aircraft.RCS/clean;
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
                if(unit.radar && unit.radar.activated && aircraft.EstimateDetection(unit,out _))r.seen++;
                Mark(r,new Readings.Mark{x=d.x,z=d.z,kind=kind,heading=unit.transform.eulerAngles.y,stale=!track.Observed(),selected=targets.Contains(unit),
                    weapon=ground?Reach(unit):0,radar=ground?Exposure(unit):0});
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
        /// <summary>Metres from which the radar of this unit sees the own aircraft as it is now. The formula of Aircraft.EstimateDetection, solved for
        /// the distance: a larger echo makes the ring grow, the ground behind a low flying aircraft makes it shrink.</summary>
        float Exposure(Unit unit)
        {
            if(!(unit.radar is Radar set) || !set.activated)return 0;
            var p=set.RadarParameters;
            float low=Mathf.Max(aircraft.radarAlt,1),need=p.minSignal+.3f*aircraft.maxRadius*aircraft.maxRadius/(low*low);
            return need<=0 || need>=p.maxSignal?0:p.maxRange*Mathf.Pow(Mathf.Max(aircraft.RCS,0),.25f)/need;
        }
        // Flown route: a point every kilometre, in the coordinates of the map, which do not move with the origin of the scene.
        const float Stride=1000;
        readonly GlobalPosition[] passed=new GlobalPosition[Readings.Trail];
        int passedNext,passedCount;
        void Track(Readings r)
        {
            var own=aircraft.transform.GlobalPosition();
            if(r.moving)
            {
                var d=passedCount==0?default:own-passed[(passedNext+passed.Length-1)%passed.Length];
                if(passedCount==0 || d.x*d.x+d.z*d.z>Stride*Stride)
                {
                    passed[passedNext]=own;passedNext=(passedNext+1)%passed.Length;
                    passedCount=Mathf.Min(passedCount+1,passed.Length);
                }
            }
            r.trail=passedCount;
            for(int i=0;i<passedCount;i++)
            {
                var d=passed[(passedNext-passedCount+i+passed.Length)%passed.Length]-own;
                r.trailX[i]=d.x;r.trailZ[i]=d.z;
            }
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
            Airbase nearest=null;float best=float.MaxValue;r.home=false;
            foreach(var b in home)
            {
                if(!b)continue;
                var d=b.center.GlobalPosition()-own;
                float far=d.x*d.x+d.z*d.z;
                if(far<best){best=far;nearest=b;r.home=true;r.homeX=d.x;r.homeZ=d.z;}
            }
            if(r.targetCount>0 && !nav)
            {
                r.steer=1;r.steerName=r.targets[0].name;r.bearing=r.targets[0].bearing;r.range=r.targets[0].range;
                turn=Mathf.DeltaAngle(r.track,r.bearing);
            }
            else if(r.gear!="UP" && Runway(r,own))turn=Mathf.DeltaAngle(r.track,r.course)+Mathf.Clamp(r.localizer*6,-35,35);
            else
            {
                if(!nearest)return;
                r.steer=3;r.bearing=Mathf.Repeat(Mathf.Atan2(r.homeX,r.homeZ)*Mathf.Rad2Deg,360);r.steerName=nearest.SavedAirbase?.DisplayName;r.range=Mathf.Sqrt(best);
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

        // In the order of InstrumentPanel.Plan.
        static readonly string[] PieceNames={"NOSE","COCKPIT","FWD BODY","CTR BODY","AFT BODY","TAIL END","INTAKE","ENGINE","NOZZLE","WING ROOT","AFT DECK","INNER WING","OUTER WING","WING TIP","INNER LEF","OUTER LEF","FLAP","AILERON","TAIL FIN","GEAR BAY"};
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
            for(int i=0;i<Slots.Length;i++)key=key*31+(r.engines[i].gone?3:r.engines[i].fire?2:r.engines[i].off?1:0);
            r.cold=!aircraft.Ignition && !r.moving;                 // engines switched off on the ground are no fault
            key=key*31+(r.leak?1:0)+(r.cold?2:0);
            if(key==healthKey)return;                               // no string work while nothing changes
            healthKey=key;r.faultCount=r.faultMore=0;
            for(int i=0;i<Slots.Length;i++)
            {
                var e=r.engines[i];
                if(e.gone || e.fire || e.off && !r.cold)Fault(r,(i==0?"L":"R")+" ENGINE"+(e.gone?" LOST":e.fire?" FIRE":" OFF"),e.gone || e.fire?2:1);
            }
            if(r.leak)Fault(r,"FUEL LEAK",2);
            for(int pass=0;pass<2;pass++)
                for(int i=0;i<2*n;i++)
                {
                    int k=i%n;float hp=r.health[i];
                    bool single=pieces[k]==pieces[k+n];
                    if(i>=n && single || (pass==0?hp>=0:hp<0 || hp>=WeakPart))continue;
                    string name=(single?"":i<n?"L ":"R ")+PieceNames[k];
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
        /// <summary>Over the placard Mach number for a second. A short crossing is no fault.</summary>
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
            for(int i=0;i<Slots.Length;i++){fire|=r.engines[i].fire;lost|=r.engines[i].gone;off|=r.engines[i].off;}
            bool both=(r.engines[0].gone||r.engines[0].off)&&(r.engines[1].gone||r.engines[1].off);
            bool air=r.agl>5 && r.moving;
            if(r.missiles>0)text="MISSILE INBOUND";
            else if(fire)text=r.engines[0].fire?r.engines[1].fire?"ENGINE FIRE":"L ENGINE FIRE":"R ENGINE FIRE";
            else if(air && both)text="NO THRUST";
            else if(air && r.agl<150 && r.climb<0 && r.speed<115 && r.gear=="UP")text="GEAR UP";
            else if(r.stall && r.alpha>AlphaLimit)text="ALPHA";
            else if(r.wingLost)text="WING LOST";
            else if(r.leak)text="FUEL LEAK";
            else if(r.fuel<.10f)text="FUEL LOW";
            else
            {
                level=1;
                if(lost)text="ENGINE LOST";
                else if(air && off)text=r.engines[0].off?"L ENGINE OUT":"R ENGINE OUT";
                else if(r.lost+r.damaged>0)text="DAMAGE";
                else if(fast)text="MACH LIMIT";
                else if(r.fuel<.20f)text="FUEL";
                else if(air && (r.cgMac<r.cgFore-2 || r.cgMac>r.cgAft+2))text="CG LIMIT";
                else if(!r.ignition && BootHandler.IsBooting)text="THROTTLE UP TO START";     // the game says it on its own screen, which this cockpit does not show
            }
            r.alert=text;r.alertLevel=text==null?0:level;
            // Lamps of the up-front panel. The two low bits are the lamps of StandbyInstruments.
            Lamps=r.cautions=(r.alertLevel==2?1:0)|(r.alertLevel==1?2:0)|(r.engines[0].fire?Readings.FireLeft:0)|(r.engines[1].fire?Readings.FireRight:0)|
                (air && r.agl<150 && r.gear=="UP"?Readings.LowAltitude:0)|(r.moving && r.g>r.loadLimit*.95f?Readings.LoadLimit:0)|(r.fuel<.20f?Readings.LowFuel:0);
        }
    }
}
