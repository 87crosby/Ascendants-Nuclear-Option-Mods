using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace MV75
{
    /// <summary>
    /// Drives the display faces of the local player's MV-75. The main thread fills one set of readings, a worker thread draws one page at a
    /// time, the main thread uploads it one or more frames later. Face, engine and part references are serialized with the inactive prefab,
    /// so each spawned aircraft has its own. Aircraft of other players and of the AI allocate no texture, no material and no thread.
    /// The faces come from Cockpit.g.cs and are told apart by their shape: a wide display is cut into a status strip and two pages side by
    /// side (three parts of one mesh, each with its own picture), a small square is the standby instrument, the small ones on the console
    /// are the fuel and stores units.
    /// </summary>
    public sealed partial class Displays : MonoBehaviour
    {
        // The first ten are the tabs of a page, in the order of the page keys (InstrumentPanel.Tabs, Touch.Pfd to Touch.Ctrl).
        internal enum Page { Flight, Hover, Map, Stores, Camera, Targets, Engines, Systems, Surfaces, Control, Strip, Machine, Standby, Fuel, Load }
        const int Tabs=(int)Page.Strip;
        // Seconds between two drawings of each page while the player looks at it. The displays of the other pilot take three times as long, and
        // so does a face that he does not look at, but never longer than Idle: a glance back must not meet an old picture.
        static readonly float[] Period={.015f,.03f,.03f,.1f,.05f,.1f,.05f,.1f,.05f,.1f,.05f,.1f,.03f,.1f,.1f};       // seconds between two drawings of each page in the order of Page: flight with every frame, maps and needles fast, lists ten times a second
        // First pages of the wide displays from left to right, two for each. The player sits on the right and has the last four.
        static readonly Page[] First={Page.Flight,Page.Map,Page.Stores,Page.Camera,Page.Engines,Page.Flight,Page.Map,Page.Systems};
        static readonly string[] Slots={"engine_L","engine_R"};
        static readonly float[] Levels={.16f,.30f,.50f,.74f,1f};    // emission of the five brightness steps
        const float Idle=1.5f,Never=-1e6f;
        const float SeeOutside=40f;                                 // metres from which an outside camera still gets live pages
        const float StripShare=(float)InstrumentPanel.StripH/(InstrumentPanel.StripH+InstrumentPanel.TallH);

        /// <summary>One picture: a whole face or a part of it.</summary>
        internal readonly struct Pane
        {
            internal readonly string name; internal readonly int face,slot; internal readonly Rect area; internal readonly Page first;
            internal readonly bool pages,far;
            internal Pane(string name,int face,int slot,Rect area,Page first,bool pages,bool far){this.name=name;this.face=face;this.slot=slot;this.area=area;this.first=first;this.pages=pages;this.far=far;}
        }
        internal static readonly Pane[] Panes=Divide(Cockpit.Faces);
        internal static bool Wide(CockpitFace f)=>f.size.x/f.size.y>=1.1f && f.size.x/f.size.y<4 && f.size.x>=.13f;
        static Pane[] Divide(CockpitFace[] faces)
        {
            var list=new List<Pane>();
            var full=new Rect(0,0,1,1);
            int next=0;
            for(int i=0;i<faces.Length;i++)
            {
                var f=faces[i];
                float shape=f.size.x/f.size.y;
                bool far=f.centre.x*Cockpit.PilotEye.x<0;
                if(Wide(f))
                {
                    bool inboard=Mathf.Abs(f.centre.x)<Mathf.Abs(Cockpit.PilotEye.x);
                    list.Add(new Pane(f.name+".top",i,0,new Rect(0,1-StripShare,1,StripShare),inboard?Page.Machine:Page.Strip,false,far));
                    for(int k=0;k<2;k++)list.Add(new Pane(f.name+(k==0?".left":".right"),i,1+k,new Rect(k*.5f,0,.5f,1-StripShare),First[next++%First.Length],true,far));
                }
                else if(shape>=4)list.Add(new Pane(f.name,i,0,full,Page.Machine,false,far));
                else if(f.size.x>=.13f || f.size.y>=.16f)list.Add(new Pane(f.name,i,0,full,First[next++%First.Length],true,far));
                else if(shape<1.15f)list.Add(new Pane(f.name,i,0,full,Page.Standby,false,false));
                else list.Add(new Pane(f.name,i,0,full,f.centre.x<0?Page.Fuel:Page.Load,false,false));
            }
            return list.ToArray();
        }

        public MeshRenderer[] faces;
        public Vector3[] centres;
        public Quaternion[] turns;
        public TurbineEngine[] engines;
        public UnitPart[] owners;
        public Rotors rotors;

        sealed class Face
        {
            internal MeshRenderer renderer;
            internal Pane pane;
            internal Page page;
            internal bool auto_;                                    // shows the hover or the power page, or the target picture, by itself until the pilot picks one
            internal float last=Never;                              // time of the readings in the picture; Never = draw it at once
            internal float rest;                                    // a page that failed is not tried again before this time
            internal Texture2D picture;
            internal Material material;
            internal readonly InstrumentPanel.Zone[] zones=new InstrumentPanel.Zone[48];
            internal int zoneCount;
            internal bool dark,blank;                               // black page ordered, black page shown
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
                foreach(var p in Panes)if(p.first==Page.Camera)return Model.Screens[Cockpit.Faces[p.face].name];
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
                if(!Model.Screens.TryGetValue(name,out var face) || !face)throw new InvalidOperationException("MV75 display missing: "+name);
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
            d.engines=new TurbineEngine[Slots.Length];d.owners=new UnitPart[Slots.Length];
            foreach(var e in a.GetComponentsInChildren<TurbineEngine>(true))
            {
                var part=e.GetComponentInParent<UnitPart>(true);
                int i=part?Array.IndexOf(Slots,part.name):-1;
                if(i<0)continue;
                if(d.engines[i])throw new InvalidOperationException("Two engines on "+part.name);
                d.engines[i]=e;d.owners[i]=part;
            }
            for(int i=0;i<Slots.Length;i++)if(!d.engines[i])throw new InvalidOperationException("MV75 engine display: no engine on "+Slots[i]);
            d.rotors=a.GetComponentInChildren<Rotors>(true);
            if(!d.rotors || d.rotors.props.Length<2 || d.rotors.hubs.Length<2)throw new InvalidOperationException("MV75 displays: no rotors");
            // The gauges of the game are an extra: the aircraft must not be lost over them.
            try{NativeGauges.Install();}catch(Exception e){Log.Error("gauges of the donor panel stay as they are",e);}
        }

        /// <summary>A wide face gets one part of its mesh for each picture. The new quads lie in the plane of the old one.</summary>
        static void Cut(MeshRenderer face,Vector3 centre,Quaternion turn,Vector2 size,int index)
        {
            Vector3 right=turn*Vector3.right,up=turn*Vector3.up,into=turn*Vector3.forward;
            int n=0;
            foreach(var p in Panes)if(p.face==index)n++;
            var verts=new Vector3[4*n];var normals=new Vector3[4*n];var uv=new Vector2[4*n];
            var mesh=new Mesh{name="MV75_"+Cockpit.Faces[index].name,subMeshCount=n};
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

        bool Mine=>aircraft && GameManager.GetLocalAircraft(out var local) && local==aircraft;

        void Begin()
        {
            glass=new Face[Panes.Length];
            for(int i=0;i<glass.Length;i++)
                glass[i]=new Face{renderer=faces[Panes[i].face],pane=Panes[i],page=Panes[i].first,auto_=Auto(Panes[i])};
            BindKeys();
            readings=new Readings();
            for(int i=0;i<Readings.Corridor;i++)
            {
                float a=Readings.CorridorAngle(i);
                readings.slowest[i]=FlightLimits.Slowest(a);readings.fastest[i]=FlightLimits.Fastest(a);
            }
            readings.speedLimit=FlightLimits.MaxSpeed;readings.massMax=Flight.MaxKg;
            lanes=new Lane[Lanes];
            for(int i=0;i<Lanes;i++)
            {
                lane=lanes[i]=new Lane();
                lane.painter=new Thread(Paint){IsBackground=true,Name="MV75 glass "+(i+1),Priority=System.Threading.ThreadPriority.BelowNormal};
                lane.painter.Start(lane);
            }
        }
        static bool Auto(in Pane p)=>p.pages && !p.far && (p.first==Page.Engines || p.first==Page.Systems);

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
            if(page==Page.Strip || page==Page.Machine)panel.Canvas(InstrumentPanel.StripW,InstrumentPanel.StripH);
            else if(page==Page.Standby)panel.Canvas(InstrumentPanel.StbyW,InstrumentPanel.StbyH);
            else if(page==Page.Fuel || page==Page.Load)panel.Canvas(InstrumentPanel.CduW,InstrumentPanel.CduH);
            else panel.Canvas(InstrumentPanel.TallW,InstrumentPanel.TallH);
            if(r.dark){panel.Blank();return;}
            switch(page)
            {
                case Page.Flight:panel.Flight(r);break;
                case Page.Hover:panel.Hover(r);break;
                case Page.Map:panel.Map(r);break;
                case Page.Engines:panel.Engines(r);break;
                case Page.Systems:panel.Systems(r);break;
                case Page.Surfaces:panel.Surfaces(r);break;
                case Page.Stores:panel.Stores(r);break;
                case Page.Camera:panel.Sensor(r);break;
                case Page.Targets:panel.Targets(r);break;
                case Page.Control:panel.Control(r);break;
                case Page.Strip:panel.Strip(r,false);break;
                case Page.Machine:panel.Strip(r,true);break;
                case Page.Standby:panel.Standby(r);break;
                case Page.Fuel:panel.ConsoleFuel(r);break;
                case Page.Load:panel.ConsoleStores(r);break;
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
            return !inside?beat*6:looked[f.pane.face]?beat:Mathf.Clamp(beat*8,.4f,Idle);
        }
        /// <summary>Age of every picture in seconds, in the order of Panes. For the in-game check.</summary>
        internal float[] Ages()
        {
            var ages=new float[Panes.Length];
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
                if(!f.renderer || Busy(i) || f.rest>now || !online && f.dark || !inside && f.material && !looked[f.pane.face])continue;
                float late=(now-f.last)/Beat(f,inside);
                if(late>=1 && late>worst){worst=late;pick=i;}
            }
            if(pick<0)return;
            var face=glass[pick];
            if(face.auto_)Choose(face);
            lane.job=pick;lane.page=face.page;lane.sent=now;
            face.last=now;
            face.dark=!online;
            readings.dark=!online;
            if(online)Sample(face.page,now);else Lamps=0;
            lane.panel.hover=pick==aimed?finger:Touch.None;
            lane.panel.hint=legend>=0 && !face.pane.pages && aimed>=0 && face.pane.face==glass[aimed].pane.face?Legends[legend]:null;
            lane.target=face.picture?face.picture.GetRawTextureData<Color32>():default;lane.placed=false;
            Snapshot<Readings>.Copy(readings,lane.data);
            lane.stage=1;
            lane.go.Set();
        }
        /// <summary>Hover page below 25 m/s with the rotors up, power page on the ground and in fast flight, until the pilot picks a page.</summary>
        void Choose(Face f)
        {
            // The outer page shows the picture of the targeting or landing camera while the game runs it.
            if(f.pane.first==Page.Systems){f.page=video && video.Running?Page.Camera:Page.Systems;return;}
            float speed=aircraft.speed,angle=rotors?rotors.Angle:90;
            bool hover=f.page==Page.Hover;
            hover=aircraft.radarAlt>1 && (hover?speed<35 && angle<55:speed<25 && angle<45);
            f.page=hover?Page.Hover:Page.Engines;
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
                if(!face.material)Connect(face,lane.panel.Width,lane.panel.Height);
                if(!lane.placed)
                {
                    var target=face.picture.GetRawTextureData<Color32>();
                    if(target.Length!=lane.panel.Pixels.Length)throw new InvalidOperationException("MV75 page size on "+face.pane.name);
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
            string name="MV75_"+face.pane.name;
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
            if(!mat.HasProperty(Emission) || !mat.HasProperty(Glow))throw new InvalidOperationException("MV75 display material has no emission: "+mat.shader.name);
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
        // Hold Right Ctrl: the point in the middle of the view (or the free mouse pointer) is the finger. The key under it lights up, the
        // middle mouse button presses it. The raised keys on the frames work in the same way; their function stands on the strip while the
        // finger is on them. Right Ctrl with 1, 2, 4, 5 steps the player's own four pages from left to right, 3 the brightness, 0 restores all.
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
                else if(key<0)Step(face);
            }
            if(Input.GetKeyDown(KeyCode.Alpha1))Step(Own(0));
            if(Input.GetKeyDown(KeyCode.Alpha2))Step(Own(1));
            if(Input.GetKeyDown(KeyCode.Alpha4))Step(Own(2));
            if(Input.GetKeyDown(KeyCode.Alpha5))Step(Own(3));
            if(Input.GetKeyDown(KeyCode.Alpha3)){brightness=(brightness+Levels.Length-1)%Levels.Length;Refresh();}
            if(Input.GetKeyDown(KeyCode.Alpha0))Restore();
        }
        /// <summary>The picture under the finger, and the strip of the same display, are drawn again at once.</summary>
        void Touched(int i)
        {
            if(i<0)return;
            foreach(var f in glass)if(f.pane.face==glass[i].pane.face)Now(f);
        }
        /// <summary>The player's own pages from left to right.</summary>
        int Own(int n)
        {
            for(int i=0;i<glass.Length;i++)if(glass[i].pane.pages && !glass[i].pane.far && n--==0)return i;
            return -1;
        }
        void Refresh(){foreach(var f in glass)Now(f);}
        static void Now(Face f){f.last=Never;f.rest=0;}
        void Restore()
        {
            foreach(var f in glass){f.page=f.pane.first;f.auto_=Auto(f.pane);}
            brightness=3;range=80;if(video)video.narrow=false;
            Refresh();
        }

        void Step(int i)
        {
            if(i<0 || !glass[i].pane.pages)return;
            var f=glass[i];
            f.page=(Page)(((int)f.page+1)%Tabs);
            f.auto_=false;Now(f);
        }

        // Raised keys on the frames of the displays, found by their names in Cockpit.Keys.
        int[] keyPane;Touch[] keyTouch;Vector2[] keyPlace;int[] keyFace;
        static readonly Touch[] Side={Touch.Pfd,Touch.Hover,Touch.Nav,Touch.Stores,Touch.Eng,Touch.Systems},Foot={Touch.Dimmer,Touch.Brighter,Touch.RangeDown,Touch.RangeUp,Touch.WeaponPrev,Touch.WeaponNext},
            UnitL={Touch.Dimmer,Touch.Brighter,Touch.Reset,Touch.NavLights},UnitR={Touch.WeaponPrev,Touch.WeaponNext,Touch.Counter,Touch.Hold};
        static readonly string[] Legends=Name_();
        static string[] Name_()
        {
            var names=new string[Enum.GetValues(typeof(Touch)).Length];
            for(int i=0;i<names.Length;i++)
            {
                var t=(Touch)i;
                names[i]=t>=Touch.Pfd && t<=Touch.Ctrl?"PAGE "+InstrumentPanel.Tabs_[t-Touch.Pfd]:t==Touch.Dimmer?"DIM":t==Touch.Brighter?"BRIGHT":t==Touch.RangeDown?"MAP RANGE -":t==Touch.RangeUp?"MAP RANGE +":
                    t==Touch.WeaponPrev?"WEAPON <":t==Touch.WeaponNext?"WEAPON >":t==Touch.Reset?"RESET PAGES":t==Touch.NavLights?"LIGHTS":t==Touch.Counter?"NEXT CM":t==Touch.Hold?"HOVER HOLD":t.ToString().ToUpperInvariant();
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
                char row=k.name[dot];int n=k.name[dot+1]-'1';
                var set=!Wide(f_)?row=='L'?UnitL:UnitR:row=='B'?Foot:Side;
                if(n<0 || n>=set.Length)continue;
                keyTouch[i]=set[n];
                // Side keys belong to the page on their side, the others to the first picture of the face.
                for(int p=0;p<glass.Length;p++)
                    if(glass[p].pane.face==face && (keyPane[i]<0 || row=='L' && glass[p].pane.slot==1 || row=='R' && glass[p].pane.slot==2))keyPane[i]=p;
            }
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
                case Touch.RangeUp:range=Mathf.Min(320,range*2);Refresh();return;
                case Touch.RangeDown:range=Mathf.Max(10,range*.5f);Refresh();return;
                case Touch.Zoom:if(video)video.narrow=!video.narrow;return;
                case Touch.Reset:Restore();return;
                case Touch.Dimmer:brightness=Mathf.Max(0,brightness-1);Refresh();return;
                case Touch.Brighter:brightness=Mathf.Min(Levels.Length-1,brightness+1);Refresh();return;
            }
            if(!GameManager.flightControlsEnabled || !Mine)return;
            Operate(touch);
        }
    }
}

namespace MV75
{
    // Actions and readings. Everything here runs on the main thread, only for the local player's aircraft.
    public sealed partial class Displays
    {
        const float WingLead=6.00f,Chord=1.85f;                     // m aft of the nose, m: the scale of the centre of gravity (shape.py)
        const float CgFore=6.60f,CgForeHeavy=6.80f,CgAft=7.10f;     // m aft of the nose at normal weight, at the greatest weight, aft (Design/lanes/flight.md)
        const float AlphaCaution=13f,AlphaLimit=17f;                // degrees, wing-borne flight only: amber digits, warning
        const float WingBorne=75f;                                  // pylon angle from which the wing carries the aircraft
        const float WeakPart=Readings.Weak;
        const float FullTorque=Rotors.EnginePower/(Rotors.CruiseRpm*.10472f);     // N m = 100 %: take-off power of one engine at cruise speed of the rotor
        const float LowRotor=.88f,Delay=1f;                         // share of the governed speed; seconds before a limit becomes a text
        static readonly string[] DoorNodes={"MV75_Door_L","MV75_Door_R"};

        static readonly AccessTools.FieldRef<FuelTank,bool>
            Leaking=AccessTools.FieldRefAccess<FuelTank,bool>("isLeaking"),Burning=AccessTools.FieldRefAccess<FuelTank,bool>("onFire");
        static readonly AccessTools.FieldRef<TurbineEngine,float> FlowMax=AccessTools.FieldRefAccess<TurbineEngine,float>("maxFuelConsumption"),
            Wear=AccessTools.FieldRefAccess<TurbineEngine,float>("condition");
        static readonly AccessTools.FieldRef<TurbineEngine,bool> Working=AccessTools.FieldRefAccess<TurbineEngine,bool>("operable");
        static readonly AccessTools.FieldRef<ConstantSpeedProp,List<ConstantSpeedProp.PropBlade>> Blades=
            AccessTools.FieldRefAccess<ConstantSpeedProp,List<ConstantSpeedProp.PropBlade>>("blades");

        static readonly AccessTools.FieldRef<Weapon,Hardpoint> Pylon=AccessTools.FieldRefAccess<Weapon,Hardpoint>("hardpoint");
        static readonly AccessTools.FieldRef<NavLights,bool> LampsOn=AccessTools.FieldRefAccess<NavLights,bool>("isOn");
        static readonly AccessTools.FieldRef<Radar,float> Cone=AccessTools.FieldRefAccess<Radar,float>("radarCone");   // degrees to each side

        FlightLimits limits;
        UnitPart[] pieces;                                          // by health index of Readings
        UnitPart leftWing,rightWing;
        NavLights lamps;
        PilotControls levers;Radar scanner;
        Transform[] hinges;UnitPart[] hinged;                       // two for each surface of Readings.surface
        Transform[] doors;UnitPart[] doorOwners;float[] doorWay;
        FuelTank[] tanks;UnitPart[] tankParts;
        readonly List<Airbase> home=new List<Airbase>(),fields=new List<Airbase>();
        readonly List<MissionPosition.PositionResult> goals=new List<MissionPosition.PositionResult>();
        readonly Dictionary<UnitDefinition,float> reach=new Dictionary<UnitDefinition,float>();
        float nextHealth,nextMap,nextFuel,nextStores,nextBases,nextClock;
        int minute=-1,healthKey=-1;
        float burn,lastBurn;                                        // smoothed fuel flow, kg/s

        void Bind()
        {
            var parts=new Dictionary<string,UnitPart>();
            foreach(var p in GetComponentsInChildren<UnitPart>(true))parts[p.name]=p;
            parts["MV75"]=GetComponent<UnitPart>();                  // the root is still called MV75(Clone) until Unit.OnEnable
            UnitPart Need(string n)=>parts.TryGetValue(n,out var p)?p:throw new KeyNotFoundException("MV75 displays: no part "+n);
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
            tanks=GetComponentsInChildren<FuelTank>(true);
            if(tanks.Length>8)throw new InvalidOperationException("MV75 displays: "+tanks.Length+" tanks");
            tankParts=new UnitPart[tanks.Length];
            for(int i=0;i<tanks.Length;i++)tankParts[i]=tanks[i].GetComponentInParent<UnitPart>(true);
        }

        // Inner flaperon, outer flaperon, ruddervator, left then right: owner of the hinge rows of Rig.g.cs.
        static readonly string[] Surfaces_={"flap_L","flap_R","aileron_L","aileron_R","rudder_L","rudder_R"};
        void BindNodes(Dictionary<string,UnitPart> parts)
        {
            hinges=new Transform[2*Surfaces_.Length];hinged=new UnitPart[Surfaces_.Length];
            doors=new Transform[DoorNodes.Length];doorOwners=new UnitPart[DoorNodes.Length];doorWay=new float[DoorNodes.Length];
            for(int i=0;i<Surfaces_.Length;i++)parts.TryGetValue(Surfaces_[i],out hinged[i]);
            foreach(var t in GetComponentsInChildren<Transform>(true))
            {
                if(!t.name.StartsWith("MV75_",StringComparison.Ordinal))continue;
                int d=Array.IndexOf(DoorNodes,t.name);
                if(d>=0){doors[d]=t;var row=RigFrames.Row(t.name);parts.TryGetValue(row.owner,out doorOwners[d]);doorWay[d]=row.slide.magnitude;continue;}
                if(!Rigging.IsRow(t.name))continue;
                var r=RigFrames.Row(t.name);
                int i=Array.IndexOf(Surfaces_,r.owner);
                if(i<0 || r.control!="flaps" && r.control!="roll" && r.control!="pitch" && r.control!="yaw")continue;
                if(!hinges[2*i])hinges[2*i]=t;else hinges[2*i+1]=t;
            }
            string missing="";
            for(int i=0;i<Surfaces_.Length;i++)if(!hinges[2*i] || !hinged[i])missing+=" "+Surfaces_[i];
            for(int i=0;i<doors.Length;i++)if(!doors[i] || !doorOwners[i] || doorWay[i]<=0)missing+=" "+DoorNodes[i];
            if(missing!="")Log.Error("systems pages: no moving node for"+missing);
        }
        static float Angle(Transform t){var q=t.localRotation;return Mathf.DeltaAngle(0,2*Mathf.Atan2(q.x,q.w)*Mathf.Rad2Deg);}
        void SampleSurfaces(Readings r)
        {
            for(int i=0;i<Surfaces_.Length;i++)
            {
                float sum=!hinged[i] || hinged[i].IsDetached() || !hinges[2*i]?float.NaN:Angle(hinges[2*i])+(hinges[2*i+1]?Angle(hinges[2*i+1]):0);
                r.surface[i]=i<4?-sum:sum;                          // the flaperon hinge turns the trailing edge down with minus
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
                case Touch.Hold:{var filter=aircraft.GetControlsFilter();if(filter)filter.ToggleAutoHover();return;}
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
            if(first)SampleFlight(r,now);
            if(first)SampleDrive(r);
            if(first)SampleControls(r);
            if(now>=nextFuel){nextFuel=now+.5f;SampleFuel(r);}
            if(now>=nextStores){nextStores=now+.3f;SampleStores(r);}
            // Time left at the flow of the last seconds. One moment of high or no flow, as at the start, says nothing about it.
            burn=burn<=0?r.flow:Mathf.Lerp(burn,r.flow,1-Mathf.Exp(-(now-lastBurn)/4));lastBurn=now;
            r.endurance=burn>.02f && r.flow>.02f?r.fuelKg/burn/60:0;
            if(first)SampleTargets(r);
            if(page==Page.Surfaces)SampleSurfaces(r);
            if(video)video.Describe(r);
            if(now>=nextMap && (page==Page.Map || r.markCount==0)){nextMap=now+.2f;SampleMap(r,now);}
            Carry(r);
            if(first)Steer(r);
            if(now>=nextHealth){nextHealth=now+.25f;SampleHealth(r);}
            Alert(r);
        }

        float lastFlight=-1;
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
            r.speed=aircraft.speed;
            r.climb=v.y;r.ground=Mathf.Sqrt(v.x*v.x+v.z*v.z);
            r.moving=v.sqrMagnitude>225;
            r.track=r.moving && r.ground>1?Mathf.Repeat(Mathf.Atan2(v.x,v.z)*Mathf.Rad2Deg,360):r.heading;
            r.drift=Mathf.DeltaAngle(r.heading,r.track);
            r.path=r.moving?Mathf.Asin(Mathf.Clamp(v.y/v.magnitude,-1,1))*Mathf.Rad2Deg:0;
            var local=frame.InverseTransformDirection(v);
            r.alpha=r.moving?Mathf.Atan2(-local.y,local.z)*Mathf.Rad2Deg:0;
            r.stall=r.moving && r.agl>5 && rotors.Angle>WingBorne && r.alpha>AlphaCaution;
            r.g=Vector3.Dot(aircraft.accel+Vector3.up,frame.up);
            r.loadLimit=limits.LoadLimit;
            // Over the ground along and across the nose, and its change, smoothed over a third of a second.
            float sn=Mathf.Sin(r.heading*Mathf.Deg2Rad),cs=Mathf.Cos(r.heading*Mathf.Deg2Rad),k=lastFlight<0?1:1-Mathf.Exp(-(now-lastFlight)*3);
            lastFlight=now;
            r.ahead=v.x*sn+v.z*cs;r.right=v.x*cs-v.z*sn;
            var push=aircraft.accel*9.81f;
            r.pushAhead=Mathf.Lerp(r.pushAhead,push.x*sn+push.z*cs,k);r.pushRight=Mathf.Lerp(r.pushRight,push.x*cs-push.z*sn,k);
            if(!(Mathf.Abs(r.pushAhead)+Mathf.Abs(r.pushRight)<1000))r.pushAhead=r.pushRight=0;    // one bad step must not stay in the filter
            var wind=aircraft.GetWindVelocity();
            r.wind=Mathf.Sqrt(wind.x*wind.x+wind.z*wind.z);
            r.windFrom=r.wind>.01f?Mathf.Repeat(Mathf.Atan2(-wind.x,-wind.z)*Mathf.Rad2Deg,360):0;
            var filter=aircraft.GetControlsFilter();
            r.holdFitted=filter && filter.HasAutoHover();r.hold=r.holdFitted && filter.IsAutoHoverEnabled();
            r.pylon=rotors.Angle;r.pylonWanted=rotors.Commanded;r.governed=rotors.RotorSpeedLimit/Rotors.HoverRpm;
            r.slowNow=FlightLimits.Slowest(r.pylon);r.fastNow=FlightLimits.Fastest(r.pylon);
        }

        // After an air spawn the engines get their first fuel about a second late. That is no engine failure.
        const float StartGrace=4;
        readonly bool[] ran=new bool[Slots.Length];
        float engineStart=-1;
        void SampleDrive(Readings r)
        {
            r.flow=r.power=0;
            if(engineStart<0)engineStart=Time.timeSinceLevelLoad;
            for(int i=0;i<Slots.Length;i++)
            {
                ref var e=ref r.engines[i];
                var turbine=engines[i];var part=owners[i];
                float old=e.egt;
                if(!turbine || !part || part.IsDetached()){e=new Readings.Engine{gone=true};continue;}
                bool sound=Working(turbine),running=aircraft.Ignition && turbine.IsOperable() && turbine.startedAmount>.99f;
                ran[i]|=running;
                e.gone=false;e.failed=!sound;e.damaged=part.hitPoints<WeakPart || Wear(turbine)<.85f;
                e.off=!running && (ran[i] || !aircraft.Ignition || Time.timeSinceLevelLoad>engineStart+StartGrace);
                e.gas=turbine.GetRPMRatio();
                float power=running?Mathf.Max(0,turbine.currentPower):0;
                e.power=power*.001f;e.share=turbine.maxPower>0?power/turbine.maxPower:0;
                e.flow=running?turbine.powerRatio*FlowMax(turbine):0;
                // The game has no gas temperature. Estimate from speed, power and wear, and the page says so.
                float heat=running?360+180*Mathf.Clamp01(e.gas)+350*e.share+(1-Mathf.Clamp01(Wear(turbine)))*240:15;
                e.egt=old<=0?heat:Mathf.MoveTowards(old,heat,Mathf.Max(6,Mathf.Abs(heat-old)*.12f));
                r.flow+=e.flow;r.power+=e.power;
            }
            r.powerMax=2*Rotors.EnginePower*.001f;
            for(int i=0;i<2;i++)
            {
                ref var o=ref r.rotors[i];
                var prop=rotors.props[i];var hub=rotors.hubs[i];
                if(!prop || !hub || hub.IsDetached()){o=new Readings.Rotor{gone=true};continue;}
                float rpm=Mathf.Abs(prop.RPM),power=Mathf.Max(0,prop.GetPowerAvailable());
                o.gone=false;o.stopped=rpm<12;o.speed=rpm/Rotors.HoverRpm;o.power=power*.001f;
                o.torque=rpm>20?power/(rpm*.10472f)/FullTorque:0;
                o.blade=prop.GetPitch();o.lean=rotors.Cyclic(i);
                var blades=Blades(prop);
                float whole=0;
                for(int k=0;k<blades.Count;k++)whole+=Mathf.Clamp01(blades[k].GetLengthRatio());
                o.blades=blades.Count>0?whole/blades.Count:0;
            }
        }

        void SampleControls(Readings r)
        {
            r.wingLost=!leftWing || leftWing.IsDetached() || !rightWing || rightWing.IsDetached();
            float most=0;
            for(int i=0;i<4;i++)if(hinged[i] && !hinged[i].IsDetached() && hinges[2*i])most=Mathf.Max(most,Mathf.Abs(Angle(hinges[2*i])));
            r.flaps=Mathf.Clamp01(most/55f);
            for(int i=0;i<doors.Length;i++)
                r.doors[i]=!doors[i] || !doorOwners[i] || doorOwners[i].IsDetached()?-1:Mathf.Clamp01(doors[i].localPosition.magnitude/doorWay[i]);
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
            r.autoTilt=rotors.Automatic;r.ignition=aircraft.Ignition;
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
            float fore=Mathf.Lerp(CgFore,CgForeHeavy,Mathf.InverseLerp(Flight.HoverKg,Flight.MaxKg,r.mass));
            r.cg=(Flight.Station(aircraft)-WingLead)/Chord*100;r.cgFore=(fore-WingLead)/Chord*100;r.cgAft=(CgAft-WingLead)/Chord*100;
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
                    left=s.Ammo,full=Mathf.Max(s.Ammo,s.FullAmmo),active=s==current,range=info?info.targetRequirements.maxRange:0};
            }
            var sets=arms.hardpointSets;
            r.rackCount=Mathf.Min(sets.Length,r.racks.Length);
            for(int i=0;i<r.rackCount;i++)
            {
                var k=new Readings.Rack{name=sets[i].name,gone=sets[i].hardpoints.Count>0};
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
            r.hook=0;r.hookLoad=r.hookLine=0;
            foreach(var s in aircraft.weaponStations)
                foreach(var w in s.Weapons)
                {
                    if(w is SlingloadHook sling)
                    {
                        var cargo=sling.GetSuspendedUnit();
                        r.hook=cargo?3:sling.deployState==SlingloadHook.DeployState.Retracted?1:2;
                        r.hookLoad=cargo && cargo.rb?cargo.rb.mass:sling.loadForce/9.81f;r.hookLine=sling.GetLineLength();
                    }
                    int i=w?Set(sets,Pylon(w)):-1;
                    if(i<0 || i>=r.rackCount)continue;
                    ref var k=ref r.racks[i];
                    int left=w.GetAmmoTotal(),full=Mathf.Max(left,w.GetFullAmmo());     // with the belts still to be loaded, as the station counts. A squad counts as one round when full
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
                case "nose":return "NOSE";case "cockpit":return "COCKPIT";case "cabin_F":return "FWD CABIN";case "MV75":return "CTR BODY";case "fuselage_R":return "AFT BODY";
                case "tail":return "TAIL BOOM";case "cabin_":return "CABIN WALL";case "roof_F":return "FWD ROOF";case "wingbox":return "WING BOX";case "floor":return "FLOOR";
                case "sponson_":return "SPONSON";case "stub_":return "STUB WING";case "wing1_":return "INNER WING";case "wing2_":return "OUTER WING";case "flap_":return "INNER FLAP";
                case "aileron_":return "OUTER FLAP";case "engine_":return "NACELLE";case "pylon_":return "PYLON";case "hub_":return "ROTOR HUB";case "fin_":return "TAIL FIN";case "rudder_":return "RUDDERVATOR";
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
                if(i>=n && pieces[i-n]==part && !InstrumentPanel.Pair(InstrumentPanel.Plan[i-n].part))continue;        // single piece on the centre line
                if(hp<0)r.lost++;else if(hp<WeakPart)r.damaged++;
                key=key*31+Mathf.CeilToInt(hp);
            }
            r.cold=!aircraft.Ignition && !r.moving;                 // engines switched off on the ground are no fault
            for(int i=0;i<2;i++)
            {
                ref var e=ref r.engines[i];ref var o=ref r.rotors[i];
                key=key*31+(e.gone?3:e.failed?2:e.off?1:0)+(o.gone?0:4*Mathf.CeilToInt(o.blades*20));
            }
            key=key*31+(r.leak?1:0)+(r.cold?2:0);
            if(key==healthKey)return;                               // no string work while nothing changes
            healthKey=key;r.faultCount=r.faultMore=0;
            for(int i=0;i<2;i++)
            {
                ref var e=ref r.engines[i];
                if(e.gone || e.failed || e.off && !r.cold)Fault(r,"ENGINE "+(i+1)+(e.gone?" LOST":e.failed?" FAILED":" OFF"),e.gone || e.failed?2:1);
            }
            for(int i=0;i<2;i++)
            {
                ref var o=ref r.rotors[i];
                if(o.gone || o.blades<.99f)Fault(r,(i==0?"L":"R")+" ROTOR "+(o.gone?"LOST":"BLADES "+Mathf.FloorToInt(o.blades*100)+"%"),o.gone || o.blades<.7f?2:1);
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

        float fastSince=-1,slowSince=-1,weakSince=-1;
        /// <summary>True when the condition has lasted for a second. A short crossing of a limit is no fault.</summary>
        static bool Lasting(bool now,ref float since)
        {
            if(!now){since=-1;return false;}
            if(since<0)since=Time.timeSinceLevelLoad;
            return Time.timeSinceLevelLoad-since>=Delay;
        }
        void Alert(Readings r)
        {
            bool air=r.agl>5,fail=false,lost=false,off=false,rotor=false,cut=false;
            float slowest=float.MaxValue;
            for(int i=0;i<2;i++)
            {
                ref var e=ref r.engines[i];ref var o=ref r.rotors[i];
                fail|=e.failed;lost|=e.gone;off|=e.off;rotor|=o.gone || o.blades<.7f;
                if(!o.gone)slowest=Mathf.Min(slowest,o.speed);
            }
            for(int i=0;i<2*Readings.Pieces;i++)
                if(r.health[i]<0){string p=InstrumentPanel.Plan[i%Readings.Pieces].part;cut|=p=="wing1_"||p=="wing2_"||p=="wingbox"||p=="engine_";}
            bool fast=Lasting(r.agl>1 && r.speed>r.fastNow+2,ref fastSince),slow=Lasting(air && r.speed<r.slowNow-3,ref slowSince),
                weak=Lasting(air && !r.cold && slowest<r.governed*LowRotor,ref weakSince);
            string text=null;int level=2;
            if(r.missiles>0)text="MISSILE INBOUND";
            else if(rotor)text="ROTOR LOST";
            else if(r.wingLost)text="WING LOST";
            else if(weak)text="ROTOR SPEED LOW";
            else if(air && off && r.engines[0].off && r.engines[1].off)text="BOTH ENGINES OUT";
            else if(fast)text=r.pylon>WingBorne?"OVERSPEED":"TOO FAST FOR PYLON";
            else if(r.stall && r.alpha>AlphaLimit)text="STALL";
            else if(air && r.agl<60 && r.climb<-.5f && r.speed<45 && r.gear=="UP")text="GEAR UP";
            else if(r.leak)text="FUEL LEAK";
            else if(r.fuel<.10f && r.fuelMax>0)text="FUEL LOW";
            else
            {
                level=1;
                if(lost)text="ENGINE LOST";
                else if(fail)text="ENGINE FAILED";
                else if(air && off)text="ENGINE OUT";
                else if(cut)text="CROSS SHAFT CUT";
                else if(r.lost+r.damaged>0)text="DAMAGE";
                else if(slow)text="TOO SLOW FOR PYLON";
                else if(r.gear!="UP" && r.speed>FlightLimits.GearSpeed+1)text="GEAR SPEED";
                else if(r.fuel<.20f && r.fuelMax>0)text="FUEL";
                else if(air && (r.cg<r.cgFore-2 || r.cg>r.cgAft+2))text="CG LIMIT";
            }
            r.alert=text;r.alertLevel=text==null?0:level;
            // Bits: warning, caution, engine, low altitude, load limit. Order of StandbyInstruments.
            Lamps=r.cautions=(r.alertLevel==2?1:0)|(r.alertLevel==1?2:0)|(fail||lost?4:0)|(r.moving && air && r.agl<45 && r.pylon>45 && r.gear=="UP"?Readings.LowAltitude:0)|
                (r.agl>1 && r.g>r.loadLimit*.95f?Readings.LoadLimit:0);
        }
    }

    /// <summary>
    /// The gauges of the donor's own cockpit panel (tacScreen_QuadVTOL1) look for four engines and for a rotor on each hub part. This aircraft has
    /// two engines, and its rotors stand on the gimbals of Rotors.cs: the two front blocks get these, the two rear blocks are switched off.
    /// </summary>
    static class NativeGauges
    {
        static bool installed;
        static readonly AccessTools.FieldRef<PropGauge,string> Source=AccessTools.FieldRefAccess<PropGauge,string>("sourceName");
        static readonly AccessTools.FieldRef<PropGauge,ConstantSpeedProp> Prop=AccessTools.FieldRefAccess<PropGauge,ConstantSpeedProp>("source");
        static readonly AccessTools.FieldRef<EngineTelemetry,string> Engine=AccessTools.FieldRefAccess<EngineTelemetry,string>("engineName");
        internal static void Install()
        {
            if(installed)return;
            installed=true;
            var harmony=new Harmony("local.mv75.glass");
            harmony.Patch(AccessTools.Method(typeof(PropGauge),"Initialize"),postfix:new HarmonyMethod(typeof(NativeGauges),nameof(Rotor)));
            harmony.Patch(AccessTools.Method(typeof(EngineTelemetry),"Start"),prefix:new HarmonyMethod(typeof(NativeGauges),nameof(Turbine)));
        }
        /// <summary>0 left, 1 right, 2 = a rear block that this aircraft has no use for, -1 = another name.</summary>
        static int Place(string name)=>name==null?-1:name.EndsWith("_FL",StringComparison.Ordinal)?0:name.EndsWith("_FR",StringComparison.Ordinal)?1:
            name.EndsWith("_RL",StringComparison.Ordinal)||name.EndsWith("_RR",StringComparison.Ordinal)?2:-1;
        static void Rotor(PropGauge __instance,Aircraft aircraft)
        {
            var own=aircraft?aircraft.GetComponent<Displays>():null;
            if(!own || !own.rotors)return;
            int at=Place(Source(__instance));
            if(at==0 || at==1)Prop(__instance)=own.rotors.props[at];
            else if(at==2)
            {
                var block=__instance.transform.parent;
                (block && block.GetComponent<EngineTelemetry>()?block:__instance.transform).gameObject.SetActive(false);
            }
        }
        static bool Turbine(EngineTelemetry __instance)
        {
            var hud=SceneSingleton<CombatHUD>.i;
            if(!hud || !hud.aircraft || !hud.aircraft.GetComponent<Displays>())return true;
            int at=Place(Engine(__instance));
            if(at==0 || at==1){Engine(__instance)=at==0?"engine_L":"engine_R";return true;}
            if(at!=2)return true;
            __instance.gameObject.SetActive(false);
            return false;
        }
    }
}
