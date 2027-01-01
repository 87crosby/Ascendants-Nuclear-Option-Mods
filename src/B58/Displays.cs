using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace B58
{
    /// <summary>
    /// Drives the display faces of the local player's B-58. The main thread fills one set of readings, a worker thread draws one page at a
    /// time, the main thread uploads it one or more frames later. Face, engine and part references are serialized with the inactive prefab,
    /// so each spawned aircraft has its own. Aircraft of other players and of the AI allocate no texture, no material and no thread.
    /// The faces come from Cockpit.g.cs and are told apart by their shape: a wide display is cut into a status strip and two pages side by side
    /// (three parts of one mesh, each with its own picture), a tall one is one page, the square is the standby instrument, the small wide one the
    /// touch glass of the bays. The strips of the second and third crew member show the pictures of the pilot's: eighteen pictures in all.
    /// </summary>
    public sealed partial class Displays : MonoBehaviour
    {
        // The first fourteen are the tabs of a page, in the order of the page keys (InstrumentPanel.Tabs_, Touch.Pfd to Touch.Ctrl).
        internal enum Page { Flight, Dash, Map, Nav, Stores, Camera, Targets, Engines, Fuel, Systems, Surfaces, Warfare, Counter, Control, Strip, StripB, Bay, Standby }
        const int Tabs=(int)Page.Strip,Portals=2;
        // Seconds between two drawings of each page while the player looks at it. The displays of the other seats take three times as long, and
        // so does a face that he does not look at, but never longer than Idle: a glance back must not meet an old picture.
        static readonly float[] Period={.015f,.03f,.03f,.05f,.1f,.05f,.1f,.05f,.1f,.1f,.05f,.05f,.1f,.1f,.05f,.05f,.1f,.03f};       // seconds between two drawings of each page in the order of Page: flight with every frame, maps and needles fast, lists ten times a second
        /// <summary>First page of a display: its name in Cockpit.g.cs, number of the page on it from the left.</summary>
        static Page First(string face,int at)
        {
            switch(face)
            {
                case "ScreenLeftF":return at==0?Page.Dash:Page.Flight;
                case "ScreenRightF":return at==0?Page.Map:Page.Systems;
                case "ScreenMidF":return Page.Stores;
                case "ScreenEngF":return Page.Engines;
                case "ScreenLeftR":return at==0?Page.Map:Page.Nav;
                case "ScreenRightR":return at==0?Page.Stores:Page.Targets;
                case "ScreenLeftD":return at==0?Page.Warfare:Page.Counter;
                case "ScreenRightD":return at==0?Page.Fuel:Page.Control;
            }
            throw new InvalidOperationException("B58 displays: no page for "+face);
        }
        static readonly string[] Slots={"engineO_L","engineI_L","engineI_R","engineO_R"};       // engine 1 to 4, counted from the left
        static readonly float[] Levels={.16f,.30f,.50f,.74f,1f};    // emission of the five brightness steps
        const float Idle=1.5f,Never=-1e6f,Urgent=1000;
        const float Rest=20f;                                       // seconds between two pictures of the crew behind while the player sits in front and does not look at them
        const float SeeOutside=40f;                                 // metres from which an outside camera still gets live pages
        /// <summary>One picture: a whole face or a part of it.</summary>
        internal readonly struct Pane
        {
            internal readonly string name; internal readonly int face,slot; internal readonly Rect area; internal readonly Page first;
            internal readonly bool pages,far;
            internal Pane(string name,int face,int slot,Rect area,Page first,bool pages,bool far){this.name=name;this.face=face;this.slot=slot;this.area=area;this.first=first;this.pages=pages;this.far=far;}
        }
        internal static readonly Pane[] Panes=Divide(Cockpit.Faces);
        internal static bool Wide(CockpitFace f)=>f.size.x/f.size.y>=1.1f && f.size.x>=.2f;
        /// <summary>The seats stand one behind the other: a face belongs to the nearest eye. 0 pilot, 1 second, 2 third crew member.</summary>
        internal static int Seat(CockpitFace f)
        {
            float a=Mathf.Abs(f.centre.z-Cockpit.PilotEye.z),b=Mathf.Abs(f.centre.z-Cockpit.RearEye.z),c=Mathf.Abs(f.centre.z-Cockpit.ThirdEye.z);
            return a<=b && a<=c?0:b<=c?1:2;
        }
        static Pane[] Divide(CockpitFace[] faces)
        {
            var list=new List<Pane>();
            var full=new Rect(0,0,1,1);
            for(int i=0;i<faces.Length;i++)
            {
                var f=faces[i];
                bool far=Seat(f)>0;
                float shape=f.size.x/f.size.y;
                if(Wide(f))
                {
                    list.Add(new Pane(f.name+".top",i,0,new Rect(0,1-Cockpit.StripShare,1,Cockpit.StripShare),f.centre.x<0?Page.Strip:Page.StripB,false,far));
                    for(int k=0;k<Portals;k++)list.Add(new Pane(f.name+"."+k,i,1+k,new Rect((float)k/Portals,0,1f/Portals,1-Cockpit.StripShare),First(f.name,k),true,far));
                }
                else if(shape<.9f)list.Add(new Pane(f.name,i,0,full,First(f.name,0),true,far));
                else list.Add(new Pane(f.name,i,0,full,shape<1.1f?Page.Standby:Page.Bay,false,far));
            }
            return list.ToArray();
        }
        static bool Top(in Pane p)=>p.first==Page.Strip || p.first==Page.StripB;

        public MeshRenderer[] faces;
        public Vector3[] centres;
        public Quaternion[] turns;
        public Turbojet[] engines;
        public UnitPart[] owners;

        sealed class Face
        {
            internal MeshRenderer renderer;
            internal Pane pane;
            internal Page page;
            internal float last=Never;                              // time of the readings in the picture; Never = draw it at once
            internal float rest;                                    // a page that failed is not tried again before this time
            internal Texture2D picture;
            internal Material material;
            internal Face source;                                   // strip of the pilot with the same picture, which draws it for all three stations
            internal readonly InstrumentPanel.Zone[] zones=new InstrumentPanel.Zone[InstrumentPanel.MaxZones];
            internal int zoneCount;
            internal bool dark,blank;                               // black page ordered, black page shown
            internal bool auto_;                                    // shows the target picture by itself until the pilot picks a page
            internal Page shown=Page.Standby;                       // page in the picture now
            internal float taken;                                   // time of the readings it shows
            internal int feed;                                      // Readings.feed of the camera page in the picture. 0: it says that there is no picture
        }
        Face[] glass;
        Aircraft aircraft;
        VideoDisplay video;
        int brightness=3,aimed=-1,legend=-1;
        Touch finger;
        float range=80,ignitionUntil=-1;
        internal bool Seated {get;private set;}
        /// <summary>Lamps of the front panel, set with every sample of the readings. 0 without power.</summary>
        internal int Lamps {get;private set;}
        /// <summary>Engines on fire, bit 0 = engine 1. For the four fire lights on the glare shield. 0 without power.</summary>
        internal int Alight {get;private set;}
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

        /// <summary>First face of the camera page, named to VideoDisplay and the in-game check.</summary>
        internal static MeshRenderer CameraScreen
        {
            get
            {
                foreach(var p in Panes)if(Auto(p))return Model.Screens[Cockpit.Faces[p.face].name];
                return Model.Screens[Cockpit.Faces[0].name];
            }
        }

        internal static void Install(Aircraft a)
        {
            var d=a.gameObject.AddComponent<Displays>();
            var table=Cockpit.Faces;
            d.faces=new MeshRenderer[table.Length];d.centres=new Vector3[table.Length];d.turns=new Quaternion[table.Length];
            for(int i=0;i<table.Length;i++)
            {
                string name=table[i].name;
                if(!Model.Screens.TryGetValue(name,out var face) || !face)throw new InvalidOperationException("B58 display missing: "+name);
                // Kept in the frame of the mesh, so aiming stays exact when the cockpit part moves or is unparented.
                d.faces[i]=face;
                d.centres[i]=face.transform.InverseTransformPoint(a.transform.TransformPoint(table[i].centre));
                float apart=Vector3.Distance(d.centres[i],face.localBounds.center);
                if(apart>.02f)Log.Error($"Cockpit.g.cs is not from this art: {name} is {apart*1000:0} mm away, touch will miss");
                d.turns[i]=Quaternion.Inverse(face.transform.rotation)*a.transform.rotation*Quaternion.LookRotation(-table[i].normal,table[i].up);
                // The lit face stands a little in front of the plane of the table: aim at the mesh.
                var into=d.turns[i]*Vector3.forward;
                d.centres[i]+=into*Vector3.Dot(face.localBounds.center-d.centres[i],into);
                if(Wide(table[i]))Cut(face,d.centres[i],d.turns[i],table[i].size,i);
            }
            d.engines=new Turbojet[Slots.Length];d.owners=new UnitPart[Slots.Length];
            foreach(var e in a.GetComponentsInChildren<Turbojet>(true))
            {
                var part=e.GetComponentInParent<UnitPart>(true);
                int i=part?Array.IndexOf(Slots,part.name):-1;
                if(i<0)throw new InvalidOperationException("B58 engine display: unknown engine on "+(part?part.name:"no part"));
                if(d.engines[i])throw new InvalidOperationException("Two engines on "+part.name);
                d.engines[i]=e;d.owners[i]=part;
            }
            for(int i=0;i<Slots.Length;i++)if(!d.engines[i])throw new InvalidOperationException("B58 engine display: no engine on "+Slots[i]);
        }

        /// <summary>A wide face gets one part of its mesh for each picture. The new quads lie in the plane of the old one.</summary>
        static void Cut(MeshRenderer face,Vector3 centre,Quaternion turn,Vector2 size,int index)
        {
            Vector3 right=turn*Vector3.right,up=turn*Vector3.up,into=turn*Vector3.forward;
            int n=0;
            foreach(var p in Panes)if(p.face==index)n++;
            var verts=new Vector3[4*n];var normals=new Vector3[4*n];var uv=new Vector2[4*n];
            var mesh=new Mesh{name="B58_"+Cockpit.Faces[index].name,subMeshCount=n};
            foreach(var p in Panes)
            {
                if(p.face!=index)continue;
                for(int c=0;c<4;c++)
                {
                    float x=c==1||c==2?1:0,y=c>1?1:0;
                    verts[4*p.slot+c]=centre+right*((p.area.x+x*p.area.width-.5f)*size.x)+up*((p.area.y+y*p.area.height-.5f)*size.y);
                    normals[4*p.slot+c]=-into;uv[4*p.slot+c]=new Vector2(x,y);
                }
            }
            mesh.vertices=verts;mesh.normals=normals;mesh.uv=uv;
            for(int i=0;i<n;i++)mesh.SetTriangles(new[]{4*i,4*i+3,4*i+2,4*i,4*i+2,4*i+1},i);
            mesh.RecalculateBounds();
            var set=new Material[n];
            for(int i=0;i<n;i++)set[i]=face.sharedMaterial;
            face.GetComponent<MeshFilter>().sharedMesh=mesh;face.sharedMaterials=set;
        }

        // References are taken while the aircraft is still one hierarchy. In flight the game unparents its parts.
        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            video=GetComponent<VideoDisplay>();
            Bind();
        }

        /// <summary>The pane of the pilot with the same picture: strips of the crew behind. -1: this pane has a picture of its own.</summary>
        internal static int Twin(int index)
        {
            var p=Panes[index];
            if(!p.far || p.pages)return -1;
            return Array.FindIndex(Panes,q=>!q.far && q.first==p.first && !q.pages);
        }

        bool Mine=>aircraft && GameManager.GetLocalAircraft(out var local) && local==aircraft;

        void Begin()
        {
            glass=new Face[Panes.Length];
            for(int i=0;i<glass.Length;i++)
                glass[i]=new Face{renderer=faces[Panes[i].face],pane=Panes[i],page=Panes[i].first,auto_=Auto(Panes[i])};
            for(int i=0;i<glass.Length;i++){int twin=Twin(i);if(twin>=0)glass[i].source=glass[twin];}
            BindKeys();own=Own();
            readings=new Readings();
            readings.massMax=Flight.MaxKg;
            lanes=new Lane[Lanes];
            for(int i=0;i<Lanes;i++)
            {
                lane=lanes[i]=new Lane();
                lane.painter=new Thread(Paint){IsBackground=true,Name="B58 glass "+(i+1),Priority=System.Threading.ThreadPriority.BelowNormal};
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
            if(page==Page.Strip || page==Page.StripB)panel.Canvas(InstrumentPanel.StripW,InstrumentPanel.StripH);
            else if(page==Page.Standby)panel.Canvas(InstrumentPanel.StbyW,InstrumentPanel.StbyH);
            else if(page==Page.Bay)panel.Canvas(InstrumentPanel.BayW,InstrumentPanel.BayH);
            else panel.Canvas(InstrumentPanel.TallW,InstrumentPanel.TallH);
            if(r.dark){panel.Blank();return;}
            Page_(panel,r,page);
            if(r.crack>0)panel.Cracks(r.crack);
        }
        static void Page_(InstrumentPanel panel,Readings r,Page page)
        {
            switch(page)
            {
                case Page.Flight:panel.Flight(r);break;
                case Page.Dash:panel.Dash(r);break;
                case Page.Map:panel.Map(r);break;
                case Page.Nav:panel.Navigation(r);break;
                case Page.Engines:panel.Engines(r);break;
                case Page.Fuel:panel.Fuel(r);break;
                case Page.Systems:panel.Status(r);break;
                case Page.Surfaces:panel.Surfaces(r);break;
                case Page.Stores:panel.Stores(r);break;
                case Page.Camera:panel.Sensor(r);break;
                case Page.Targets:panel.Targets(r);break;
                case Page.Warfare:panel.Warfare(r);break;
                case Page.Counter:panel.Counter(r);break;
                case Page.Control:panel.Control(r);break;
                case Page.Strip:panel.Strip(r,false);break;
                case Page.StripB:panel.Strip(r,true);break;
                case Page.Bay:panel.Bay(r);break;
                case Page.Standby:panel.Standby(r);break;
            }
        }

        void Update()
        {
            if(!Mine){Seated=false;return;}
            // Noted here too: seen from outside the panel takes no samples, and the fire must not start when the player comes back.
            for(int i=0;i<Slots.Length;i++)if(killed[i]==0 && engines[i] && !Works(engines[i]))killed[i]=Time.timeSinceLevelLoad;
            if(!listening)Listen(true);
            HoldDoors();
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
        /// <summary>
        /// Calculated, not asked from Renderer.isVisible. That one is true only after a camera of the game has really drawn the face. In a window
        /// that Windows does not show nothing is drawn, and every page then kept its first picture for good (test flight of 2026-12-22).
        /// </summary>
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
        /// <summary>Seconds between two drawings of this picture now.</summary>
        float Beat(Face f,bool inside)
        {
            float beat=Period[(int)f.page]*(f.pane.far?3:1);
            if(!inside)return beat*6;
            // The pilot has the displays of the other two behind him. They keep a picture for a look back, nothing more.
            return looked[f.pane.face]?beat:f.pane.far?Rest:Mathf.Clamp(beat*8,.4f,Idle);
        }
        /// <summary>Age of every picture in seconds, in the order of Panes. For the in-game check.</summary>
        internal float[] Ages()
        {
            var ages=new float[Panes.Length];
            for(int i=0;i<ages.Length;i++)
            {
                var f=glass==null?null:glass[i].source??glass[i];
                ages[i]=f==null || !f.picture?float.PositiveInfinity:Time.unscaledTime-f.taken;
            }
            return ages;
        }

        /// <summary>The display between the main ones. The stores page gives way to the picture of the targeting or landing camera while the game runs it.
        /// The armed weapon stays on the strip.</summary>
        static bool Auto(in Pane p)=>p.pages && !p.far && p.first==Page.Stores;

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
                if(f.source!=null || Busy(i) || !f.renderer || f.rest>now || !online && f.dark || !inside && f.material && !looked[f.pane.face] && f.blank!=online)continue;
                float late=(now-f.last)/Beat(f,inside);
                if(f.dark==online)late=Mathf.Max(late,Urgent);      // power failed or came back: no face waits for its turn
                if(late>=1 && late>worst){worst=late;pick=i;}
            }
            if(pick<0)return;
            var face=glass[pick];
            if(face.auto_)face.page=video && video.Running?Page.Camera:face.pane.first;
            lane.job=pick;lane.page=face.page;lane.sent=now;
            face.last=now;
            face.dark=!online;
            readings.dark=!online;
            if(online)Sample(face.page,now);else Lamps=Alight=0;
            lane.panel.hover=pick==aimed?finger:Touch.None;
            // The function of the raised key under the finger stands on the strip of its display, or in the title line of a display without a strip.
            lane.panel.hint=legend>=0 && aimed>=0 && face.pane.face==glass[aimed].pane.face && (Top(face.pane) || face.pane.pages && face.pane.slot==0)?Legends[legend]:null;
            // A crack runs across the whole face, so every picture has to know its corner of it.
            var p=face.pane;bool top=Top(p),parts=top || p.pages && p.slot>0;
            lane.panel.crackSeed=p.face+1;
            lane.panel.crackW=parts?InstrumentPanel.StripW:p.first==Page.Standby?InstrumentPanel.StbyW:p.pages?InstrumentPanel.TallW:InstrumentPanel.BayW;
            lane.panel.crackH=parts?InstrumentPanel.TallH+InstrumentPanel.StripH:p.first==Page.Standby?InstrumentPanel.StbyH:p.pages?InstrumentPanel.TallH:InstrumentPanel.BayH;
            lane.panel.crackX=parts && !top?(p.slot-1)*InstrumentPanel.TallW:0;lane.panel.crackY=top?InstrumentPanel.TallH:0;
            lane.target=face.picture?face.picture.GetRawTextureData<Color32>():default;lane.placed=false;
            Snapshot<Readings>.Copy(readings,lane.data);
            lane.stage=1;
            lane.go.Set();
        }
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
                    Log.Error("display page "+lane.page+" on "+face.pane.name+" failed, trying again every "+Retry+" s",lane.fault);
                }
                lane.fault=null;face.rest=Time.unscaledTime+Retry;lane.stage=0;
                return;
            }
            if(face.renderer)
            {
                if(!face.material){Connect(face,lane.panel.Width,lane.panel.Height);Share(face);}
                if(!lane.placed)
                {
                    var target=face.picture.GetRawTextureData<Color32>();
                    if(target.Length!=lane.panel.Pixels.Length)throw new InvalidOperationException("B58 page size on "+face.pane.name);
                    target.CopyFrom(lane.panel.Pixels);
                }
                face.picture.Apply(false);
                Array.Copy(lane.panel.zones,face.zones,lane.panel.zoneCount);
                face.zoneCount=lane.panel.zoneCount;
                face.shown=lane.page;face.blank=lane.data.dark;face.taken=lane.sent;
                if(lane.page==Page.Camera)face.feed=face.blank?0:lane.data.feed;
                if(lane.page==Page.Camera && face.feed>0 && video)video.Compose(face.picture);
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
            Texture shown=face.shown==Page.Camera && !face.blank && face.feed>0 && video && video.Composite?video.Composite:face.picture;
            if(face.material.mainTexture!=shown)Show(face,shown);
            face.material.SetColor(Glow,Color.white*(Gain*(index==aimed?1.15f:1f)));
        }
        /// <summary>The camera page goes back to its own texture before the camera picture is destroyed. An empty emission map would glow white.</summary>
        internal void Forget(Texture lost)
        {
            if(glass==null)return;
            foreach(var f in glass)if(f.material && f.material.mainTexture==lost)Show(f,f.picture);
        }
        /// <summary>A face in view shows the camera page, so the camera has to run.</summary>
        internal bool WantsVideo
        {
            get
            {
                if(glass==null || !Seated)return false;
                foreach(var f in glass)if(f.page==Page.Camera && f.renderer && looked[f.pane.face])return true;
                return false;
            }
        }
        /// <summary>A new camera picture is laid into the last camera page. The page itself is drawn less often than the picture changes.</summary>
        internal void Recompose()
        {
            if(glass==null)return;
            for(int i=0;i<glass.Length;i++)
            {
                var f=glass[i];
                if(f.page!=Page.Camera || f.shown!=Page.Camera || f.blank || !f.picture)continue;
                if(f.feed!=video.Feed)f.last=Never;                 // title and mode belong to another picture: draw the page again now
                if(f.feed==0)continue;                              // it was drawn as OFF and has no reticle, so it gets no picture yet
                video.Compose(f.picture);Light(f,i);
                return;                                             // a second camera face takes the same picture with its next page
            }
        }

        // Lit material with an emission map, the two-keyword variant that the player build contains for native displays.
        static void Connect(Face face,int w,int h)
        {
            string name="B58_"+face.pane.name;
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,InstrumentPanel.Mips,false)
            {
                name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.45f
            };
            var set=face.renderer.sharedMaterials;
            var mat=new Material(set[face.pane.slot]){name=name};
            var tint=new Color(.28f,.28f,.28f);                     // low reflectance keeps contrast against a bright sky
            mat.color=tint;
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",tint);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.09f);
            if(!mat.HasProperty(Emission) || !mat.HasProperty(Glow))throw new InvalidOperationException("B58 display material has no emission: "+mat.shader.name);
            mat.EnableKeyword("_EMISSION");
            if(mat.HasProperty("_SpecularHighlights"))
            {
                mat.SetFloat("_SpecularHighlights",0);
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            }
            face.picture=tex;face.material=mat;
            Show(face,tex);
            set[face.pane.slot]=mat;
            face.renderer.sharedMaterials=set;
        }
        /// <summary>The strip of a crew display gets the very material of the pilot's, so picture, light and power are always the same.</summary>
        void Share(Face front)
        {
            foreach(var f in glass)
            {
                if(f.source!=front || !f.renderer)continue;
                var set=f.renderer.sharedMaterials;
                set[f.pane.slot]=front.material;
                f.renderer.sharedMaterials=set;
            }
        }

        void OnDestroy()
        {
            stop=true;
            if(listening)Listen(false);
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
        // Hold Right Ctrl: the point in the middle of the view (or the free mouse pointer) is the finger. The key under it lights up, the
        // middle mouse button presses it. The raised keys on the frames work in the same way; their function stands on the strip while the
        // finger is on them. Right Ctrl with 1 to 6 steps one of the pilot's six pages on, counted from the left, 7 the brightness, 0 restores all.
        void Keys(bool online)
        {
            bool armed=online && Application.isFocused && Time.timeScale>0 && Input.GetKey(KeyCode.RightControl) &&
                !DynamicMap.mapMaximized && !RadialMenuMain.IsInUse();
            int face=-1,key=-1;
            var touch=Touch.None;
            if(armed)
            {
                var eye=Eye(true);
                if(eye)
                {
                    var pointer=Cursor.visible && Cursor.lockState!=CursorLockMode.Locked?Input.mousePosition:new Vector3(Screen.width*.5f,Screen.height*.5f);
                    face=HitTest(eye.ScreenPointToRay(pointer),out touch,out key);
                }
            }
            if(face!=aimed || touch!=finger || key!=legend)
            {
                Touched(aimed);
                aimed=face;finger=touch;legend=key;
                Touched(aimed);
            }
            if(ignitionUntil>0 && Time.unscaledTime>ignitionUntil)ignitionUntil=-1;
            if(!armed)return;
            if(Input.GetMouseButtonDown(2) && face>=0)
            {
                if(touch!=Touch.None)Press(face,touch);
                else if(key<0)Step(face,1);
            }
            for(int k=0;k<own.Length;k++)if(Input.GetKeyDown(KeyCode.Alpha1+k))Step(own[k],1);
            if(Input.GetKeyDown(KeyCode.Alpha7)){brightness=(brightness+Levels.Length-1)%Levels.Length;Refresh();}
            if(Input.GetKeyDown(KeyCode.Alpha0))Restore();
        }
        /// <summary>The picture under the finger, and the strip of the same display, are drawn again at once.</summary>
        void Touched(int i)
        {
            if(i<0)return;
            foreach(var f in glass)if(f.pane.face==glass[i].pane.face)Now(f);
        }
        int[] own;
        /// <summary>The pilot's own pages from left to right.</summary>
        static int[] Own()
        {
            var list=new List<int>();
            for(int i=0;i<Panes.Length;i++)if(Panes[i].pages && !Panes[i].far)list.Add(i);
            float X(int i)=>Cockpit.Faces[Panes[i].face].centre.x+(Panes[i].area.center.x-.5f)*Cockpit.Faces[Panes[i].face].size.x;
            list.Sort((a,b)=>X(a).CompareTo(X(b)));
            if(list.Count>6)throw new InvalidOperationException("B58 displays: "+list.Count+" pages in front, six keys");
            return list.ToArray();
        }
        void Refresh(){foreach(var f in glass)Now(f);}
        static void Now(Face f){f.last=Never;f.rest=0;}
        void Restore()
        {
            foreach(var f in glass){f.page=f.pane.first;f.auto_=Auto(f.pane);}
            brightness=3;range=80;if(video)video.narrow=false;
            Refresh();
        }

        void Step(int i,int way)
        {
            if(i<0 || !glass[i].pane.pages)return;
            var f=glass[i];
            f.page=(Page)(((int)f.page+way+Tabs)%Tabs);f.auto_=false;
            Now(f);
        }

        // Raised keys on the frames of the displays, found by their names in Cockpit.Keys.
        int[] keyPane;Touch[] keyTouch;Vector2[] keyPlace;int[] keyFace;
        static readonly string[] Legends=Name_();
        static string[] Name_()
        {
            var names=new string[Enum.GetValues(typeof(Touch)).Length];
            for(int i=0;i<names.Length;i++)
            {
                var t=(Touch)i;
                names[i]=t>=Touch.Pfd && t<=Touch.Ctrl?"PAGE "+InstrumentPanel.Tabs_[t-Touch.Pfd]:t==Touch.PagePrev?"PAGE <":t==Touch.PageNext?"PAGE >":t==Touch.PageHome?"FIRST PAGE":t==Touch.Dimmer?"DIM":t==Touch.Brighter?"BRIGHT":t==Touch.RangeDown?"MAP RANGE -":t==Touch.RangeUp?"MAP RANGE +":
                    t==Touch.WeaponPrev?"WEAPON <":t==Touch.WeaponNext?"WEAPON >":t==Touch.Reset?"RESET PAGES":t==Touch.NavLights?"LIGHTS":t==Touch.Counter?"NEXT CM":t==Touch.ResetG?"RESET G":t.ToString().ToUpperInvariant();
            }
            return names;
        }
        void BindKeys()
        {
            var table=Cockpit.Keys;
            keyPane=new int[table.Length];keyTouch=new Touch[table.Length];keyPlace=new Vector2[table.Length];keyFace=new int[table.Length];
            for(int i=0;i<table.Length;i++)
            {
                var k=table[i];
                int face=Array.FindIndex(Cockpit.Faces,f=>f.name==k.face),dot=k.name.LastIndexOf('.')+1;
                keyFace[i]=face;keyPane[i]=-1;
                if(face<0 || k.name.Length<dot+2)continue;
                var f_=Cockpit.Faces[face];
                keyPlace[i]=new Vector2(Vector3.Dot(k.centre-f_.centre,f_.right),Vector3.Dot(k.centre-f_.centre,f_.up));
                keyTouch[i]=Function(k.name.Substring(dot),Wide(f_),out int slot);
                if(keyTouch[i]==Touch.None){Log.Error("no function for the key "+k.name);continue;}
                for(int p=0;p<glass.Length;p++)if(glass[p].pane.face==face && glass[p].pane.slot==slot)keyPane[i]=p;
            }
        }
        static readonly Touch[] LeftKeys={Touch.Pfd,Touch.Dash,Touch.Map,Touch.Nav,Touch.Stores,Touch.Tgt},RightKeys={Touch.Eng,Touch.Fuel,Touch.Systems,Touch.Surfaces,Touch.Ew,Touch.Ctrl};
        /// <summary>Raised keys. Wide display: B1 to B6 below it, for each page the one before, the first one, the one after; L1 to L6 and R1 to R6 beside it
        /// choose a page for the half next to them. Tall display: the page before and after, then the weapon before and after.</summary>
        internal static Touch Function(string key,bool wide,out int slot)
        {
            slot=0;
            int n=key.Length==2?key[1]-'1':-1;
            if(n<0)return Touch.None;
            if(!wide)return key[0]!='B'?Touch.None:n==0?Touch.PagePrev:n==1?Touch.PageNext:n==2?Touch.WeaponPrev:n==3?Touch.WeaponNext:Touch.None;
            if(n>=6)return Touch.None;
            if(key[0]=='B'){slot=1+n/3;return n%3==0?Touch.PagePrev:n%3==1?Touch.PageHome:Touch.PageNext;}
            slot=key[0]=='L'?1:2;
            return key[0]=='L'?LeftKeys[n]:key[0]=='R'?RightKeys[n]:Touch.None;
        }

        /// <summary>Picture under the ray and the key on it. Uses the generated face table and the page as it is drawn now.
        /// frame = Touch number of a raised key on the frame of a display, -1 for the glass itself.</summary>
        internal int HitTest(Ray ray,out Touch touch,out int frame)
        {
            touch=Touch.None;frame=-1;
            int hit=-1;float nearest=3f;                            // metres
            for(int i=0;i<faces.Length;i++)
            {
                if(!faces[i])continue;
                var body=faces[i].transform;
                var turn=body.rotation*turns[i];
                var into=turn*Vector3.forward;
                float den=Vector3.Dot(into,ray.direction);
                if(den<=.05f)continue;                              // seen from behind or edge on
                Vector3 centre=body.TransformPoint(centres[i]),right=turn*Vector3.right,up=turn*Vector3.up;
                float t=(Vector3.Dot(centre-ray.origin,into)-GlassProud)/den;
                if(t<=0 || t>=nearest)continue;
                var p=ray.GetPoint(t)-centre;
                var size=Cockpit.Faces[i].size;
                float x=Vector3.Dot(p,right),y=Vector3.Dot(p,up),u=x/size.x+.5f,v=y/size.y+.5f;
                if(u>=0 && u<1 && v>=0 && v<1)
                {
                    for(int k=0;k<glass.Length;k++)
                    {
                        var f=glass[k];
                        if(f.pane.face!=i || !f.pane.area.Contains(new Vector2(u,v)))continue;
                        nearest=t;hit=k;frame=-1;
                        touch=f.picture?InstrumentPanel.Find(f.zones,f.zoneCount,(u-f.pane.area.x)/f.pane.area.width*f.picture.width,(v-f.pane.area.y)/f.pane.area.height*f.picture.height):Touch.None;
                    }
                    continue;
                }
                if(Mathf.Abs(u-.5f)>.7f || Mathf.Abs(v-.5f)>.8f)continue;
                for(int k=0;k<keyFace.Length;k++)
                {
                    var half=Cockpit.Keys[k].size*.5f;
                    if(keyFace[k]!=i || keyPane[k]<0 || Mathf.Abs(x-keyPlace[k].x)>half.x || Mathf.Abs(y-keyPlace[k].y)>half.y)continue;
                    nearest=t;hit=keyPane[k];touch=keyTouch[k];frame=(int)touch;
                }
            }
            return hit;
        }
        internal int HitTest(Ray ray,out Touch touch)=>HitTest(ray,out touch,out _);

        // The centres are taken from the mesh, so nothing stands in front of them. Read by the in-game check.
        const float GlassProud=0f;

        /// <summary>One press. Every aircraft action is the native call behind the matching key of the game.</summary>
        internal void Press(int index,Touch touch)
        {
            var f=glass[index];
            Now(f);
            if(touch>=Touch.Pfd && touch<=Touch.Ctrl){if(f.pane.pages){f.page=Page.Flight+(touch-Touch.Pfd);f.auto_=false;}return;}
            switch(touch)
            {
                case Touch.PagePrev:Step(index,-1);return;
                case Touch.PageNext:Step(index,1);return;
                case Touch.PageHome:f.page=f.pane.first;f.auto_=Auto(f.pane);return;
                case Touch.RangeUp:range=Mathf.Min(320,range*2);Refresh();return;
                case Touch.RangeDown:range=Mathf.Max(10,range*.5f);Refresh();return;
                case Touch.Zoom:if(video)video.narrow=!video.narrow;return;
                case Touch.Reset:Restore();return;
                case Touch.ResetG:readings.gMax=readings.g;Refresh();return;
                case Touch.Dimmer:brightness=Mathf.Max(0,brightness-1);Refresh();return;
                case Touch.Brighter:brightness=Mathf.Min(Levels.Length-1,brightness+1);Refresh();return;
            }
            if(touch>=Touch.Way0 && touch<=Touch.Way7){Choose(touch-Touch.Way0);Refresh();return;}
            if(!GameManager.flightControlsEnabled || !Mine)return;
            Operate(touch);
        }
    }
}

namespace B58
{
    // Actions and readings. Everything here runs on the main thread, only for the local player's aircraft.
    public sealed partial class Displays
    {
        const float MacNose=12.30f,MacLength=11.13f;                // mean chord: leading edge (m aft of the nose tip), length. From the wing of shape.py
        const float CgFore=23.6f,CgAft=28.1f;                       // caution band, % of the mean chord: verify_balance.py finds stations 15.04 to 15.28 = 24.6 to 26.8, neutral point near 29.4
        const float AlphaCaution=18f,AlphaLimit=22f;                // degrees: amber digits, warning. The limiter settles near 17 (FlightLimits.CommandAlpha)
        const float WeakPart=Readings.Weak;
        const float MachMargin=.02f,MachDelay=1f;
        // Most lift of the whole aircraft at the limiter, as area times coefficient: from the landing rows of the flight model (51.2 t at 101 m/s and 11.5 degrees).
        // Only draws the line of the slowest level flight on the dash page.
        const float LiftArea=112f,SeaDensity=1.225f;
        const float TrailBeat=4f;                                   // seconds between two points of the trail on the dash page
        const float SlowSpeed=130f;                                 // m/s: slow, low and sinking with the gear up is a warning

        static readonly AccessTools.FieldRef<FuelTank,bool>
            Leaking=AccessTools.FieldRefAccess<FuelTank,bool>("isLeaking"),Burning=AccessTools.FieldRefAccess<FuelTank,bool>("onFire");
        static readonly AccessTools.FieldRef<Turbojet,float>
            FlowMin=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMin"),FlowMax=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMax");
        static readonly AccessTools.FieldRef<Turbojet,bool> Works=AccessTools.FieldRefAccess<Turbojet,bool>("operable");
        static readonly AccessTools.FieldRef<Turbojet,JetNozzle[]> Outlets=AccessTools.FieldRefAccess<Turbojet,JetNozzle[]>("nozzles");
        static readonly AccessTools.FieldRef<BayDoor,float> Opened=AccessTools.FieldRefAccess<BayDoor,float>("openAmount");
        static readonly AccessTools.FieldRef<Weapon,Hardpoint> Pylon=AccessTools.FieldRefAccess<Weapon,Hardpoint>("hardpoint");
        static readonly AccessTools.FieldRef<NavLights,bool> LampsOn=AccessTools.FieldRefAccess<NavLights,bool>("isOn");
        static readonly AccessTools.FieldRef<Radar,float> Cone=AccessTools.FieldRefAccess<Radar,float>("radarCone");   // degrees to each side

        FlightLimits limits;
        UnitPart[] pieces;                                          // by health index of Readings
        UnitPart leftWing,rightWing;
        NavLights lamps;
        PilotControls levers;Radar scanner;
        Transform[] hinges;UnitPart[] hinged;                       // one for each surface of Readings.surface
        IntakeSpikes spikes;Transform bulkhead;
        BayDoor[][] doors;readonly float[] doorUntil=new float[3];  // bay A, bay B, pod: next call of a door that the crew holds open
        RadarJammer jammer;FlareEjector flares;
        readonly EngineVisuals[] petals=new EngineVisuals[Slots.Length];
        FuelTank[] tanks;UnitPart[] tankParts;
        readonly List<Airbase> home=new List<Airbase>(),fields=new List<Airbase>();
        readonly List<MissionPosition.PositionResult> goals=new List<MissionPosition.PositionResult>();
        readonly Dictionary<UnitDefinition,float> reach=new Dictionary<UnitDefinition,float>();
        float nextHealth,nextMap,nextFuel,nextStores,nextBases,nextClock,nextTrail,nextLimits,nextWays;
        int minute=-1,healthKey=-1;
        float burn,lastBurn;                                        // smoothed fuel flow, kg/s

        void Bind()
        {
            var parts=new Dictionary<string,UnitPart>();
            foreach(var p in GetComponentsInChildren<UnitPart>(true))parts[p.name]=p;
            parts["B58"]=GetComponent<UnitPart>();                  // the root is still called B58(Clone) until Unit.OnEnable
            UnitPart Need(string n)=>parts.TryGetValue(n,out var p)?p:throw new KeyNotFoundException("B58 displays: no part "+n);
            pieces=new UnitPart[2*Readings.Pieces];
            for(int i=0;i<Readings.Pieces;i++)
            {
                string n=InstrumentPanel.Plan[i].part;
                bool pair=InstrumentPanel.Pair(n);
                pieces[i]=Need(pair?n+"L":n);
                pieces[i+Readings.Pieces]=Need(pair?n+"R":n);
            }
            lamps=GetComponentInChildren<NavLights>(true);
            levers=GetComponent<PilotControls>();
            leftWing=Need("wing1_L");rightWing=Need("wing1_R");
            limits=GetComponent<FlightLimits>();
            BindNodes(parts);
            spikes=GetComponent<IntakeSpikes>();
            BindDoors();
            foreach(var v in GetComponentsInChildren<EngineVisuals>(true))petals[v.number-1]=v;
            tanks=GetComponentsInChildren<FuelTank>(true);
            if(tanks.Length>16)throw new InvalidOperationException("B58 displays: "+tanks.Length+" tanks");
            tankParts=new UnitPart[tanks.Length];
            for(int i=0;i<tanks.Length;i++)tankParts[i]=tanks[i].GetComponentInParent<UnitPart>(true);
        }

        // The doors are native BayDoor components of the hardpoints (Fit.cs, BellyPod.cs). A held door gets the native open order again and again, so a
        // release in between changes nothing. The order is not sent over the network: other players see the doors move with a release only.
        void BindDoors()
        {
            doors=new BayDoor[3][];
            var sets=GetComponent<Aircraft>().weaponManager.hardpointSets;
            for(int i=0;i<doors.Length;i++)
            {
                int set=i==2?Readings.Pod:i;
                doors[i]=sets!=null && set<sets.Length && sets[set].hardpoints.Count>0?sets[set].hardpoints[0].bayDoors:null;
                if(doors[i]==null)doors[i]=Array.Empty<BayDoor>();
            }
            foreach(var t in GetComponentsInChildren<Transform>(true))if(t.name=="B58_Bulkhead")bulkhead=t;
        }
        bool Loaded(int set)
        {
            var sets=aircraft.weaponManager.hardpointSets;
            return set<sets.Length && sets[set].mount.WeaponMount;
        }
        const float HoldTime=3,HoldBeat=1;
        void HoldDoors()
        {
            for(int i=0;i<doors.Length;i++)
            {
                if(doorUntil[i]<=0 || Time.time<doorUntil[i])continue;
                if((i==2)!=Loaded(Readings.Pod)){doorUntil[i]=0;continue;}              // another load: the pod lies over the bays
                doorUntil[i]=Time.time+HoldBeat;
                foreach(var d in doors[i])if(d)d.OpenDoor(HoldTime);
            }
        }
        void ToggleDoors(int i)
        {
            if((i==2)!=Loaded(Readings.Pod))return;
            bool open=doorUntil[i]<=0,both=i<2 && Loaded(Readings.Long);                    // a long store hangs in both bays
            for(int k=both?0:i;k<=(both?1:i);k++)
            {
                doorUntil[k]=open?Time.time:0;
                if(!open)foreach(var d in doors[k])if(d)d.OpenDoor(0);
            }
            HoldDoors();
        }
        void SampleDoors(Readings r)
        {
            for(int i=0;i<doors.Length;i++)
            {
                float most=float.NaN;
                if(i<2 || Loaded(Readings.Pod))foreach(var d in doors[i])if(d)most=float.IsNaN(most)?Opened(d):Mathf.Max(most,Opened(d));
                r.door[i]=most;r.held[i]=doorUntil[i]>0;
            }
            r.bulkhead=bulkhead?Mathf.Clamp01(bulkhead.localPosition.magnitude/4.5f):0;
        }

        // Owner of the hinge row of Rig.g.cs, in the order of Readings.surface.
        static readonly string[] Surfaces_={"elevonI_L","elevonI_R","elevonO_L","elevonO_R","rudder"};
        void BindNodes(Dictionary<string,UnitPart> parts)
        {
            hinges=new Transform[Surfaces_.Length];hinged=new UnitPart[Surfaces_.Length];
            const string pivot="B58_Pivot_";
            foreach(var t in GetComponentsInChildren<Transform>(true))
            {
                if(!t.name.StartsWith(pivot,StringComparison.Ordinal))continue;
                int i=Array.IndexOf(Surfaces_,t.name.Substring(pivot.Length));
                if(i>=0)hinges[i]=t;
            }
            string missing="";
            for(int i=0;i<Surfaces_.Length;i++)
            {
                parts.TryGetValue(Surfaces_[i],out hinged[i]);
                if(!hinges[i] || !hinged[i])missing+=" "+Surfaces_[i];
            }
            if(missing!="")Log.Error("systems pages: no moving node for"+missing);
        }
        static float Angle(Transform t){var q=t.localRotation;return Mathf.DeltaAngle(0,2*Mathf.Atan2(q.x,q.w)*Mathf.Rad2Deg);}
        void SampleSurfaces(Readings r)
        {
            for(int i=0;i<Surfaces_.Length;i++)
            {
                float turn=!hinged[i] || hinged[i].IsDetached() || !hinges[i]?float.NaN:Angle(hinges[i]);
                r.surface[i]=i<4?turn:-turn;                        // plus lifts the trailing edge of an elevon; the rudder turns to the left with plus, the page counts right
            }
        }

        // ---- actions ----
        static readonly AccessTools.FieldRef<PilotPlayerState,bool> ThrottleUsed=AccessTools.FieldRefAccess<PilotPlayerState,bool>("hasUsedThrottle");
        static readonly AccessTools.FieldRef<PilotPlayerState,Action<bool>> FirstThrottle=AccessTools.FieldRefAccess<PilotPlayerState,Action<bool>>("OnFirstThrottleUse");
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
                case Touch.DoorsA:ToggleDoors(0);return;
                case Touch.DoorsB:ToggleDoors(1);return;
                case Touch.DoorsPod:ToggleDoors(2);return;
                case Touch.Counter:if(aircraft.countermeasureManager.GetActiveCountermeasure())aircraft.countermeasureManager.NextCountermeasure();return;
                case Touch.WeaponPrev:arms.PreviousWeaponStation();return;
                case Touch.WeaponNext:arms.NextWeaponStation();return;
                case Touch.Ignition:
                    if(ignitionUntil<0){ignitionUntil=Time.unscaledTime+3;return;}
                    ignitionUntil=-1;aircraft.CmdToggleIgnition();
                    // After a landed start the game waits for the first throttle and switches the ignition over with it. Its own key tells it that this is done; so does ours.
                    if(aircraft.TryGetPilotPlayerState(out var hands) && !ThrottleUsed(hands))
                    {
                        ThrottleUsed(hands)=true;
                        FirstThrottle(hands)?.Invoke(true);
                    }
                    return;
            }
            int station=touch-Touch.Station0;
            if(station<0 || station>=aircraft.weaponStations.Count)return;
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
            r.dimmer=brightness;r.mapRange=range;
            r.ignitionArmed=ignitionUntil>0?ignitionUntil-now:0;
            if(now>=nextClock)
            {
                nextClock=now+1;
                float day=Mathf.Repeat(NetworkSceneSingleton<LevelInfo>.i.timeOfDay,24);
                hour=Hour(day);
                int m=(int)(day*60)%1440;
                if(m!=minute){minute=m;r.clock=(m/60).ToString("00")+":"+(m%60).ToString("00");}
            }
            if(first)SampleFlight(r);
            if(first)SampleEngines(r);
            if(first)SampleControls(r);
            if(now>=nextFuel){nextFuel=now+.5f;SampleFuel(r);}
            if(now>=nextStores){nextStores=now+.3f;SampleStores(r);}
            // Time left at the flow of the last seconds. One moment of high or no flow, as at the start, says nothing about it.
            burn=burn<=0?r.flow:Mathf.Lerp(burn,r.flow,1-Mathf.Exp(-(now-lastBurn)/4));lastBurn=now;
            r.endurance=burn>.02f && r.flow>.02f?r.fuelKg/burn/60:0;
            if(first)SampleTargets(r);
            if(first)SampleWarnings(r,now);
            if(now>=nextTrail)
            {
                nextTrail=now+TrailBeat;
                r.trailMach[r.trailNext]=r.mach;r.trailHeight[r.trailNext]=r.msl;
                r.trailNext=(r.trailNext+1)%Readings.Trail;r.trailCount=Mathf.Min(r.trailCount+1,Readings.Trail);
            }
            if(now>=nextLimits && page==Page.Dash){nextLimits=now+1;SampleLimits(r);}
            float body=aircraft.cockpit.hitPoints;
            r.crack=body>=WeakPart?0:body>=55?1:body>=30?2:3;
            if(page==Page.Surfaces)SampleSurfaces(r);
            if(video)video.Describe(r);
            if(now>=nextMap && (page==Page.Map || r.markCount==0)){nextMap=now+.2f;SampleMap(r,now);}
            Carry(r);
            if(now>=nextWays && (page==Page.Nav || Chosen)){nextWays=now+.1f;SampleWays(r,now);}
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
            var v=aircraft.rb?aircraft.rb.velocity:Vector3.zero;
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
            if(r.g>r.gMax)r.gMax=r.g;
            r.ram=limits.bonus?limits.bonus.Factor:1;
        }
        /// <summary>Placard and slowest level flight at this weight for every height of the dash page.</summary>
        static void Envelope(Readings r)
        {
            float sea=LevelInfo.GetAirDensity(0);
            for(int i=0;i<Readings.Levels;i++)
            {
                float h=i*Readings.EnvelopeStep,density=sea>0?SeaDensity*LevelInfo.GetAirDensity(h)/sea:0;
                r.limitMach[i]=Mathf.Lerp(FlightLimits.SeaMach,FlightLimits.TopMach,h/FlightLimits.TopMachHeight);
                float slow=density>0?Mathf.Sqrt(r.mass*9.81f/(.5f*density*LiftArea))/LevelInfo.GetSpeedOfSound(h):float.NaN;
                r.stallMach[i]=slow<r.limitMach[i]?slow:float.NaN;
            }
        }
        static void SampleLimits(Readings r)
        {
            Envelope(r);
            r.flowDry=Slots.Length*J79.DryFlow;r.flowWet=Slots.Length*(J79.DryFlow+J79.ReheatFlow);
        }

        // After an air spawn the engines get their first fuel about a second late. That is no engine failure.
        const float StartGrace=4;
        readonly bool[] ran=new bool[Slots.Length];
        // The game never sets Turbojet.engineFire: an engine that is shot dead burns and its text says so once. The warning stays for this long, then ENGINE OUT.
        const float FireTime=20;
        readonly float[] killed=new float[Slots.Length];            // when the engine was knocked out, 0 = it works
        float engineStart=-1;
        void SampleEngines(Readings r)
        {
            r.flow=0;
            if(engineStart<0)engineStart=Time.timeSinceLevelLoad;
            for(int i=0;i<Slots.Length;i++)
            {
                ref var e=ref r.engines[i];
                var jet=engines[i];var part=owners[i];
                float old=e.egt;
                if(!jet || !part || part.IsDetached()){e=new Readings.Engine{gone=true};continue;}
                float full=jet.GetMaxThrust(),total=Mathf.Max(0,jet.GetThrust());
                float wet=0,flow=0,most=0;
                bool running=aircraft.Ignition && jet.GetSpoolPercentage()>.001f;
                foreach(var n in Outlets(jet))if(n){flow+=n.GetFuelConsumption();most+=n.GetMaxThrust();}
                float dry=Mathf.Min(total,jet.GetThrustRatio()*Mathf.Max(0,full-most));
                wet=total-dry;
                if(running)flow+=Mathf.Lerp(FlowMin(jet),FlowMax(jet),jet.GetSpoolPercentage());else flow=0;
                ran[i]|=running;
                if(Works(jet))killed[i]=0;else if(killed[i]==0)killed[i]=Time.timeSinceLevelLoad;
                e.gone=false;e.fire=killed[i]>0 && Time.timeSinceLevelLoad<killed[i]+FireTime;e.damaged=part.hitPoints<WeakPart;
                e.off=!running && (ran[i] || !aircraft.Ignition || Time.timeSinceLevelLoad>engineStart+StartGrace);
                e.rpm=jet.GetRPMRatio();e.dry=dry*.001f;e.wet=wet*.001f;e.total=full>0?total/full:0;e.flow=flow;
                float burn=most>0?Mathf.Clamp01(wet/most):0,spool=jet.GetSpoolPercentage();
                // The game has no gas temperature. Estimate from spool, reheat, fire and wear, and the page says so.
                float heat=running?410+500*spool+90*burn+(100-Mathf.Clamp(part.hitPoints,0,100))*1.2f:e.fire?900:15;
                e.egt=old<=0?heat:Mathf.MoveTowards(old,heat,Mathf.Max(8,Mathf.Abs(heat-old)*.12f));
                e.nozzle=petals[i]?petals[i].aperture:0;e.spike=spikes?spikes.Of(i+1):0;
                r.flow+=flow;
            }
        }

        void SampleControls(Readings r)
        {
            r.wingLost=!leftWing || leftWing.IsDetached() || !rightWing || rightWing.IsDetached();
            SampleDoors(r);
            var g=aircraft.gearState;
            r.gear=g==LandingGear.GearState.LockedExtended?"DOWN":g==LandingGear.GearState.LockedRetracted?"UP":g==LandingGear.GearState.Uninitialized?"---":"MOVE";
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
            r.assist=aircraft.flightAssist;r.ignition=aircraft.Ignition;
            var counter=aircraft.countermeasureManager.GetActiveCountermeasure();
            r.counter=counter?counter.displayName:"NONE";r.counterLeft=counter?counter.ammo:0;
            var warning=aircraft.GetMissileWarningSystem();
            r.missiles=r.threats=0;
            if(!warning)return;
            var own=transform.position;var pace=aircraft.rb?aircraft.rb.velocity:Vector3.zero;
            foreach(var m in warning.knownMissiles)
            {
                if(!m || m.disabled)continue;
                r.missiles++;
                var d=m.transform.position-own;
                float range=d.magnitude,closure=range>1?Vector3.Dot(pace-(m.rb?m.rb.velocity:Vector3.zero),d)/range:0,time=closure>1?range/closure:float.PositiveInfinity;
                // The most urgent one first. A missile that does not come nearer has no time.
                int at=r.threats;
                while(at>0 && !(r.threatTime[at-1]<=time))at--;
                if(at>=r.threat.Length)continue;
                if(r.threats<r.threat.Length)r.threats++;
                for(int i=r.threats-1;i>at;i--){r.threatSeeker[i]=r.threatSeeker[i-1];r.threat[i]=r.threat[i-1];r.threatRange[i]=r.threatRange[i-1];r.threatTime[i]=r.threatTime[i-1];}
                r.threatSeeker[at]=m.GetSeekerType();r.threatRange[at]=range;r.threatTime[at]=time;
                r.threat[at]=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360);
            }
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
            r.mass=aircraft.GetMass();
            r.cg=(Flight.Station(aircraft)-MacNose)/MacLength*100;r.cgFore=CgFore;r.cgAft=CgAft;
        }

        void StoreShape(int set,float length,float mass){foreach(var l in lanes)l.panel.StoreShape(set,length,mass);}
        void SampleStores(Readings r)
        {
            var arms=aircraft.weaponManager;
            var current=arms.currentWeaponStation;
            r.stationCount=0;
            foreach(var s in aircraft.weaponStations)
            {
                if(r.stationCount==r.stations.Length)break;
                var info=s.WeaponInfo;
                r.stations[r.stationCount++]=new Readings.Station{name=info?string.IsNullOrEmpty(info.shortName)?info.weaponName:info.shortName:"---",
                    left=s.Ammo,full=Mathf.Max(s.Ammo,s.FullAmmo),active=s==current,range=info && !DroneSets.IsPod(info)?info.targetRequirements.maxRange:0};   // the drone flies on its own, a weapon range says nothing about it: no number
            }
            var sets=arms.hardpointSets;
            r.rackCount=Mathf.Min(sets.Length,r.racks.Length);
            r.placeCount=0;r.storesKg=0;
            for(int i=0;i<r.rackCount;i++)
            {
                var k=new Readings.Rack{name=sets[i].name,gone=sets[i].hardpoints.Count>0,station=-1};
                // A jamming pod can be a countermeasure instead of a weapon: then no station carries it and it has no rounds, but it hangs on its pylon.
                var hung=sets[i].mount.WeaponMount;
                bool pod=hung && !hung.info;
                foreach(var p in sets[i].hardpoints)
                {
                    bool gone=!p.part || p.part.IsDetached();
                    k.gone&=gone;
                    if(!p.transform)continue;
                    var at=transform.InverseTransformPoint(p.transform.position);
                    if(gone){if(at.x<0)k.portGone=true;else k.starGone=true;}
                    else if(hung){k.kg+=hung.emptyMass;r.storesKg+=hung.emptyMass;}       // racks and rails weigh too: the sum of the hangar menu (WeaponManager.GetCurrentMass)
                    if(pod)Spot(r,new Readings.Place{x=at.x,s=Rig.Datum-at.z,length=PodLength,set=i,gone=gone});
                }
                if(pod && !k.gone){k.store=hung.mountName;k.left=k.full=1;StoreShape(i,0,0);}
                r.racks[i]=k;
            }
            for(int n=0;n<aircraft.weaponStations.Count;n++)
            {
                var s=aircraft.weaponStations[n];
                foreach(var w in s.Weapons)
                {
                    var pylon=w?Pylon(w):null;
                    int i=pylon==null?-1:Set(sets,pylon);
                    if(i<0 || i>=r.rackCount)continue;
                    ref var k=ref r.racks[i];
                    int left=w.GetAmmoTotal(),full=Mathf.Max(left,w.GetFullAmmo());     // with the belts still to be loaded, as the station counts. A squad counts as one round when full
                    k.left+=left;k.full+=full;
                    if(k.station<0 && n<r.stationCount)k.station=n;
                    // A round slides along its rail and leaves: its place is the one where it hung when it was seen first.
                    if(!spots.TryGetValue(w,out var spot))
                    {
                        if(spots.Count>400)spots.Clear();           // rearmed many times: the weapons of old loads are gone
                        spots.Add(w,spot=transform.InverseTransformPoint(w.transform.position));
                    }
                    if(spot.x<0){k.port+=left;k.portFull+=full;}
                    float length=0;
                    if(w.info)
                    {
                        if(!lengths.TryGetValue(w.info,out var shape))
                        {
                            var kind=w.info.weaponPrefab && w.info.weaponPrefab.TryGetComponent<Unit>(out var round)?round.definition:null;
                            lengths.Add(w.info,shape=new Vector2(kind?kind.length:0,w.info.massPerRound>0?w.info.massPerRound:kind?kind.mass:0));
                        }
                        length=shape.x;
                        if(pylon.part && !pylon.part.IsDetached()){k.kg+=w.info.massPerRound*left;r.storesKg+=w.info.massPerRound*left;}      // what left with a wing weighs nothing here, like its racks above
                        if(k.store==null)
                        {
                            k.store=string.IsNullOrEmpty(w.info.shortName)?w.info.weaponName:w.info.shortName;
                            StoreShape(i,shape.x,shape.y);
                        }
                    }
                    k.active|=s==current;
                    Spot(r,new Readings.Place{x=spot.x,s=Rig.Datum-spot.z,length=length,set=i,spent=left==0,active=s==current,gun=w.info && w.info.gun,gone=!pylon.part || pylon.part.IsDetached()});
                }
            }
        }
        const float PodLength=2.4f;
        readonly Dictionary<Weapon,Vector3> spots=new Dictionary<Weapon,Vector3>();       // frame of the aircraft
        readonly Dictionary<WeaponInfo,Vector2> lengths=new Dictionary<WeaponInfo,Vector2>();   // length and mass of one round
        static void Spot(Readings r,in Readings.Place p){if(r.placeCount<r.places.Length)r.places[r.placeCount++]=p;}

        // ---- warning receiver ----
        // The game tells of a radar pulse or of jamming once, in an event. The last ones are kept until the native icon would be gone.
        struct Heard{internal Unit unit;internal float time,ratio;internal bool seen,target,jams;}
        readonly Heard[] heard=new Heard[12];
        const float Memory=4f;                                      // seconds, as RadarWarning of the game
        bool listening;
        void Listen(bool on)
        {
            listening=on;
            if(!aircraft)return;
            if(on){aircraft.onRadarWarning+=Pulse;aircraft.onJam+=Jammed;}
            else{aircraft.onRadarWarning-=Pulse;aircraft.onJam-=Jammed;}
        }
        void Pulse(Aircraft.OnRadarWarning w)
        {
            if(!w.emitter)return;
            float edge=w.radar?w.radar.GetMinSignal():0;
            Hear(new Heard{unit=w.emitter,time=Time.unscaledTime,ratio=edge>0?w.power/edge:w.detected?1.5f:.5f,seen=w.detected,target=w.isTarget});
        }
        void Jammed(Unit.JamEventArgs j){if(j.jammingUnit)Hear(new Heard{unit=j.jammingUnit,time=Time.unscaledTime,ratio=3,seen=true,jams=true});}
        void Hear(Heard h)
        {
            int at=0;
            for(int i=0;i<heard.Length;i++)
            {
                if(heard[i].unit==h.unit && heard[i].jams==h.jams){at=i;break;}
                if(!heard[i].unit || heard[at].unit && heard[i].time<heard[at].time)at=i;
            }
            heard[at]=h;
        }
        void SampleWarnings(Readings r,float now)
        {
            var own=aircraft.transform.position;
            r.emitterCount=0;
            for(int i=0;i<heard.Length;i++)
            {
                ref var h=ref heard[i];
                if(!h.unit || h.unit.disabled || now-h.time>Memory){h.unit=null;continue;}
                var d=h.unit.transform.position-own;
                r.emitters[r.emitterCount++]=new Readings.Emitter{name=h.unit.definition?h.unit.definition.unitName:"---",bearing=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360),
                    ratio=h.ratio,age=(now-h.time)/Memory,seen=h.seen,target=h.target,jams=h.jams,air=h.unit is Aircraft};
            }
            var counters=aircraft.countermeasureManager;
            if(!jammer)counters.TryGetRadarJammer(out jammer);
            if(!flares)counters.TryGetFlareEjector(out flares);
            r.jammerFitted=jammer;
            float most=jammer?jammer.GetMaxJammingIntensity():0;
            r.ecm=most>0?aircraft.GetECMIntensity()/most:0;
            var supply=aircraft.GetPowerSupply();
            r.charge=supply?supply.GetCharge():float.NaN;
            r.flares=flares?flares.GetAmmo():0;r.flaresFull=flares?flares.GetMaxAmmo():0;
        }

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

        void Places(FactionHQ hq,GlobalPosition own,float now)
        {
            if(now<nextBases)return;
            nextBases=now+10;
            home.Clear();fields.Clear();
            foreach(var b in hq.GetAirbases())if(b && b.center)home.Add(b);
            foreach(var b in FactionRegistry.airbaseLookup.Values)if(b && b.center && !home.Contains(b))fields.Add(b);
            MissionPosition.GetAllPositionsResults(hq,own,false,goals);
        }
        // Navigation page: own airfields and goals of the mission, the nearest first. The one that the crew chose is kept by what it is, not by its row.
        readonly Airbase[] wayBase=new Airbase[Readings.MaxWays];readonly int[] wayGoal=new int[Readings.MaxWays];
        Airbase chosenBase;NuclearOption.SavedMission.Objective chosenGoal;GlobalPosition chosenSpot;
        bool Chosen=>chosenBase || chosenGoal!=null;
        void SampleWays(Readings r,float now)
        {
            var hq=aircraft.NetworkHQ;
            r.wayCount=0;
            if(!hq){r.wayChosen=false;return;}
            var own=aircraft.transform.GlobalPosition();
            Places(hq,own,now);
            foreach(var b in home)
                if(b)Way_(r,b.center.GlobalPosition()-own,b,-1);
            bool found=chosenBase && home.Contains(chosenBase);
            for(int i=0;i<goals.Count;i++)
            {
                Way_(r,goals[i].Position-own,null,i);
                if(chosenGoal==null || goals[i].Objective!=chosenGoal)continue;
                // A goal with several places: the one nearest to the place that was chosen.
                if(!found || Far(goals[i].Position,chosenAt)<Far(chosenSpot,chosenAt))chosenSpot=goals[i].Position;
                found=true;
            }
            if(!found){chosenBase=null;chosenGoal=null;}            // lost base, goal done
            r.wayChosen=Chosen;
            for(int i=0;i<r.wayCount;i++)
                r.ways[i].chosen=chosenBase?wayBase[i]==chosenBase:chosenGoal!=null && wayGoal[i]>=0 && goals[wayGoal[i]].Objective==chosenGoal && Far(goals[wayGoal[i]].Position,chosenSpot)<1;
        }
        GlobalPosition chosenAt;
        static float Far(GlobalPosition a,GlobalPosition b){var d=a-b;return d.x*d.x+d.z*d.z;}
        void Way_(Readings r,Vector3 d,Airbase b,int goal)
        {
            float range=Mathf.Sqrt(d.x*d.x+d.z*d.z);
            int at=r.wayCount;
            while(at>0 && r.ways[at-1].range>range)at--;
            if(at>=Readings.MaxWays)return;
            if(r.wayCount<Readings.MaxWays)r.wayCount++;
            for(int i=r.wayCount-1;i>at;i--){r.ways[i]=r.ways[i-1];wayBase[i]=wayBase[i-1];wayGoal[i]=wayGoal[i-1];}
            wayBase[at]=b;wayGoal[at]=goal;
            r.ways[at]=new Readings.Way{name=b?b.SavedAirbase?.DisplayName:goals[goal].Objective.SavedObjective.DisplayName,bearing=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360),range=range,base_=b,runway=b && b.runways!=null && b.runways.Length>0};
        }
        void Choose(int row)
        {
            if(row>=readings.wayCount)return;
            bool same=readings.ways[row].chosen;
            chosenBase=same?null:wayBase[row];chosenGoal=null;
            if(!same && !chosenBase && wayGoal[row]>=0 && wayGoal[row]<goals.Count){chosenGoal=goals[wayGoal[row]].Objective;chosenSpot=chosenAt=goals[wayGoal[row]].Position;}
            nextWays=0;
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
            Places(hq,own,now);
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

        // Steering: place chosen on the navigation page (its runway ahead with the gear down), else the selected target, else the runway ahead with the gear down, else the nearest own airbase.
        void Steer(Readings r)
        {
            r.steer=0;r.cue=r.climbCue=false;r.steerName=null;
            var own=aircraft.transform.GlobalPosition();
            float bank=Mathf.Atan2(-r.sine,r.cosine)*Mathf.Rad2Deg,turn;
            bool chosen=Chosen,land=r.gear!="UP" && (chosen || r.targetCount==0) && Runway(r,own);
            if(!land && chosen)
            {
                var d=(chosenBase?chosenBase.center.GlobalPosition():chosenSpot)-own;
                r.steer=chosenBase?3:4;r.steerName=chosenBase?chosenBase.SavedAirbase?.DisplayName:chosenGoal.SavedObjective.DisplayName;
                r.bearing=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360);r.range=Mathf.Sqrt(d.x*d.x+d.z*d.z);
                turn=Mathf.DeltaAngle(r.track,r.bearing);
            }
            else if(!land && r.targetCount>0)
            {
                r.steer=1;r.steerName=r.targets[0].name;r.bearing=r.targets[0].bearing;r.range=r.targets[0].range;
                turn=Mathf.DeltaAngle(r.track,r.bearing);
            }
            else if(land)turn=Mathf.DeltaAngle(r.track,r.course)+Mathf.Clamp(r.localizer*6,-35,35);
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
                case "nose":return "NOSE";case "cockpit":return "COCKPIT";case "fuselage_F":return "FWD BODY";case "B58":return "CTR BODY";case "fuselage_R":return "AFT BODY";case "tailcone":return "TAIL CONE";
                case "fin":return "FIN";case "rudder":return "RUDDER";case "gearbay_":return "GEAR BAY";
                case "wing1_":return "INNER WING";case "wing2_":return "MIDDLE WING";case "wing3_":return "OUTER WING";case "elevonI_":return "INNER ELEVON";case "elevonO_":return "OUTER ELEVON";
                case "intakeI_":return "INNER INTAKE";case "engineI_":return "INNER ENGINE";case "nozzleI_":return "INNER NOZZLE";case "intakeO_":return "OUTER INTAKE";case "engineO_":return "OUTER ENGINE";case "nozzleO_":return "OUTER NOZZLE";
            }
            return part.ToUpperInvariant();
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
                if(i>=n && !InstrumentPanel.Pair(InstrumentPanel.Plan[i-n].part))continue;              // single piece on the centre line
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
                if(e.gone || e.fire || e.off && !r.cold)Fault(r,"ENGINE "+(i+1)+(e.gone?" LOST":e.fire?" FIRE":" OFF"),e.gone || e.fire?2:1);
            }
            if(r.leak)Fault(r,"FUEL LEAK",2);
            for(int pass=0;pass<2;pass++)
                for(int i=0;i<2*n;i++)
                {
                    int k=i%n;float hp=r.health[i];
                    string part=InstrumentPanel.Plan[k].part;
                    bool single=!InstrumentPanel.Pair(part);
                    if(i>=n && single || (pass==0?hp>=0:hp<0 || hp>=WeakPart))continue;
                    string name=(single?"":i<n?"L ":"R ")+PieceName(part);
                    Fault(r,pass==0?name+" LOST":name+" "+Mathf.CeilToInt(hp)+"%",pass==0?2:1);
                }
            if(r.faultMore>0)r.faults[r.faults.Length-1]="+ "+(r.faultMore+1)+" MORE";
        }
        static void Fault(Readings r,string text,int level)
        {
            int last=r.faults.Length-1;
            if(r.faultCount>last){r.faultMore++;r.faultLevel[last]=Mathf.Max(r.faultLevel[last],level);return;}
            r.faults[r.faultCount]=text;r.faultLevel[r.faultCount++]=level;
        }

        const float OverG=.1f;                                      // one noisy frame at the limit is no warning
        float fastSince=-1;
        /// <summary>Over the placard Mach number for a second. A short crossing is no fault.</summary>
        bool TooFast(Readings r)
        {
            if(!r.moving || r.mach<=r.machLimit+MachMargin){fastSince=-1;return false;}
            if(fastSince<0)fastSince=Time.timeSinceLevelLoad;
            return Time.timeSinceLevelLoad-fastSince>=MachDelay;
        }
        // Texts for every combination of engines, bit 0 = engine 1. Made once: no strings are built in flight.
        static readonly string[] Fires=Names_("FIRE"),Outs=Names_("OUT"),Losses=Names_("LOST");
        static string[] Names_(string what)
        {
            var names=new string[1<<Slots.Length];
            for(int m=1;m<names.Length;m++)
            {
                string list="";int n=0;
                for(int i=0;i<Slots.Length;i++)if((m>>i&1)!=0){list+=" "+(i+1);n++;}
                names[m]=n==Slots.Length?"ALL ENGINES "+what:(n>1?"ENGINES":"ENGINE")+list+" "+what;
            }
            return names;
        }
        void Alert(Readings r)
        {
            bool fast=TooFast(r);
            string text=null;int level=2;
            int fire=0,lost=0,off=0;
            for(int i=0;i<Slots.Length;i++){ref var e=ref r.engines[i];if(e.fire)fire|=1<<i;if(e.gone)lost|=1<<i;if(e.off)off|=1<<i;}
            bool air=r.agl>5 && r.moving;
            if(r.missiles>0)text="MISSILE INBOUND";
            else if(fire!=0)text=Fires[fire];
            else if(air && (off|lost)==Outs.Length-1)text=Outs[Outs.Length-1];
            else if(air && r.agl<150 && r.climb<0 && r.speed<SlowSpeed && r.gear=="UP")text="GEAR UP";
            else if(r.stall && r.alpha>AlphaLimit)text="ALPHA";
            else if(r.moving && r.g>r.loadLimit+OverG)text="OVERLOAD";
            else if(r.wingLost)text="WING LOST";
            else if(r.leak)text="FUEL LEAK";
            else if(r.fuel<.10f)text="FUEL LOW";
            else
            {
                level=1;
                if(lost!=0)text=Losses[lost];
                else if(air && off!=0)text=Outs[off];
                else if(r.gear!="UP" && r.speed>FlightLimits.GearSpeed+1)text="GEAR SPEED";
                else if(r.lost+r.damaged>0)text="DAMAGE";
                else if(fast)text="MACH LIMIT";
                else if(r.fuel<.20f)text="FUEL";
                else if(air && (r.cg<r.cgFore-2 || r.cg>r.cgAft+2))text="CG LIMIT";
            }
            r.alert=text;r.alertLevel=text==null?0:level;Alight=fire;
            // Bits: warning, caution, fire, low altitude, load limit. Order of StandbyInstruments.
            Lamps=r.cautions=(r.alertLevel==2?1:0)|(r.alertLevel==1?2:0)|(fire!=0?4:0)|(air && r.agl<150 && r.gear=="UP"?8:0)|(r.moving && r.g>r.loadLimit*.95f?16:0);
        }
    }
}
