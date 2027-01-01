using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace MH47
{
    /// <summary>
    /// Drives the display faces of the local player's MH-47. The main thread fills one set of readings, a worker thread draws one page at a
    /// time, the main thread uploads it one or more frames later. Face, engine and part references are serialized with the inactive prefab,
    /// so each spawned aircraft has its own. Aircraft of other players and of the AI allocate no texture, no material and no thread.
    /// The faces come from Cockpit.g.cs and are told apart by their shape: an upright display is cut into a status strip over one page (two parts
    /// of one mesh, each with its own picture), the small squares are the instruments beside the middle display, by name, and the small ones on
    /// the console are the fuel and stores units.
    /// </summary>
    public sealed partial class Displays : MonoBehaviour
    {
        // The first ten are the tabs of a page, in the order of the page keys (InstrumentPanel.Tabs, Touch.Pfd to Touch.Ctrl).
        internal enum Page { Flight, Hover, Map, Stores, Camera, Targets, Engines, Systems, Rotors, Control, Strip, Machine, Standby, Fuel, Load, Threat, Rotor, Altimeter }
        const int Tabs=(int)Page.Strip;
        // Seconds between two drawings of each page while the player looks at it. The displays of the other pilot take three times as long, and
        // so does a face that he does not look at, but never longer than Idle: a glance back must not meet an old picture.
        static readonly float[] Period={.015f,.03f,.03f,.1f,.05f,.1f,.05f,.1f,.05f,.1f,.05f,.1f,.03f,.1f,.1f,.05f,.05f,.05f};       // seconds between two drawings of each page in the order of Page: flight with every frame, maps and needles fast, lists ten times a second
        // First pages of the upright displays from left to right: two of the left pilot, the middle one, two of the player on the right.
        static readonly Page[] First={Page.Stores,Page.Systems,Page.Engines,Page.Flight,Page.Map};
        static readonly (string face,Page page)[] Small={("ScreenStby",Page.Standby),("ScreenRwr",Page.Threat),("ScreenNr",Page.Rotor),("ScreenRalt",Page.Altimeter)};
        static readonly string[] Slots={"engine_L","engine_R"},Hubs={"hub_F","hub_A"};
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
        internal static bool Tall(CockpitFace f)=>f.size.y>=.16f && f.size.x<f.size.y;
        static Pane[] Divide(CockpitFace[] faces)
        {
            var list=new List<Pane>();
            var full=new Rect(0,0,1,1);
            int next=0;
            for(int i=0;i<faces.Length;i++)
            {
                var f=faces[i];
                bool far=f.centre.x*Cockpit.PilotEye.x<0;
                if(Tall(f))
                {
                    bool outboard=Mathf.Abs(f.centre.x)>Mathf.Abs(Cockpit.PilotEye.x);
                    list.Add(new Pane(f.name+".top",i,0,new Rect(0,1-StripShare,1,StripShare),outboard?Page.Strip:Page.Machine,false,far));
                    list.Add(new Pane(f.name+".page",i,1,new Rect(0,0,1,1-StripShare),First[next++%First.Length],true,far));
                    continue;
                }
                int at=Array.FindIndex(Small,s=>s.face==f.name);
                if(at>=0)list.Add(new Pane(f.name,i,0,full,Small[at].page,false,false));
                else list.Add(new Pane(f.name,i,0,full,f.centre.x<0?Page.Fuel:Page.Load,false,false));
            }
            return list.ToArray();
        }

        public MeshRenderer[] faces;
        public Vector3[] centres;
        public Quaternion[] turns;
        public TurbineEngine[] engines;
        public UnitPart[] owners;
        public RotorShaft[] shafts;                                 // forward, aft

        sealed class Face
        {
            internal MeshRenderer renderer;
            internal Pane pane;
            internal Page page;
            internal bool auto_;                                    // shows the target picture, the hover page or the map by itself until the pilot picks one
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
                if(!Model.Screens.TryGetValue(name,out var face) || !face)throw new InvalidOperationException("MH47 display missing: "+name);
                // Kept in the frame of the mesh, so aiming stays exact when the cockpit part moves or is unparented.
                d.faces[i]=face;
                d.centres[i]=face.transform.InverseTransformPoint(a.transform.TransformPoint(table[i].centre));
                float apart=Vector3.Distance(d.centres[i],face.localBounds.center);
                if(apart>.02f)Log.Error($"Cockpit.g.cs is not from this art: {name} is {apart*1000:0} mm away, touch will miss");
                d.turns[i]=Quaternion.Inverse(face.transform.rotation)*a.transform.rotation*Quaternion.LookRotation(-table[i].normal,table[i].up);
                // The lit face stands a little in front of the plane of the table: aim at the mesh.
                var into=d.turns[i]*Vector3.forward;
                d.centres[i]+=into*Vector3.Dot(face.localBounds.center-d.centres[i],into);
                if(Tall(table[i]))Cut(face,d.centres[i],d.turns[i],table[i].size,i);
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
            for(int i=0;i<Slots.Length;i++)if(!d.engines[i])throw new InvalidOperationException("MH47 engine display: no engine on "+Slots[i]);
            d.shafts=new RotorShaft[Hubs.Length];
            foreach(var s in a.GetComponentsInChildren<RotorShaft>(true))
            {
                var part=s.GetComponentInParent<UnitPart>(true);
                int i=part?Array.IndexOf(Hubs,part.name):-1;
                if(i>=0)d.shafts[i]=s;
            }
            for(int i=0;i<Hubs.Length;i++)if(!d.shafts[i])throw new InvalidOperationException("MH47 displays: no rotor on "+Hubs[i]);
            // The gauges of the game are an extra: the aircraft must not be lost over them.
            try{NativeGauges.Install();}catch(Exception e){Log.Error("gauges of the donor panel stay as they are",e);}
        }

        /// <summary>An upright face gets one part of its mesh for each picture. The new quads lie in the plane of the old one.</summary>
        static void Cut(MeshRenderer face,Vector3 centre,Quaternion turn,Vector2 size,int index)
        {
            Vector3 right=turn*Vector3.right,up=turn*Vector3.up,into=turn*Vector3.forward;
            int n=0;
            foreach(var p in Panes)if(p.face==index)n++;
            var verts=new Vector3[4*n];var normals=new Vector3[4*n];var uv=new Vector2[4*n];
            var mesh=new Mesh{name="MH47_"+Cockpit.Faces[index].name,subMeshCount=n};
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
            readings.loadLimit=FlightLimits.MaxG;readings.massMax=Flight.MaxKg;
            lanes=new Lane[Lanes];
            for(int i=0;i<Lanes;i++)
            {
                lane=lanes[i]=new Lane();
                lane.painter=new Thread(Paint){IsBackground=true,Name="MH47 glass "+(i+1),Priority=System.Threading.ThreadPriority.BelowNormal};
                lane.painter.Start(lane);
            }
        }
        static bool Auto(in Pane p)=>p.pages && !p.far && p.first==Page.Map;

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
            else if(page==Page.Standby || page==Page.Threat || page==Page.Rotor || page==Page.Altimeter)panel.Canvas(InstrumentPanel.StbyW,InstrumentPanel.StbyH);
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
                case Page.Rotors:panel.Rotors(r);break;
                case Page.Stores:panel.Stores(r);break;
                case Page.Camera:panel.Sensor(r);break;
                case Page.Targets:panel.Targets(r);break;
                case Page.Control:panel.Control(r);break;
                case Page.Strip:panel.Strip(r,false);break;
                case Page.Machine:panel.Strip(r,true);break;
                case Page.Standby:panel.Standby(r);break;
                case Page.Fuel:panel.ConsoleFuel(r);break;
                case Page.Load:panel.ConsoleStores(r);break;
                case Page.Threat:panel.Threat(r);break;
                case Page.Rotor:panel.Rotor(r);break;
                case Page.Altimeter:panel.Altimeter(r);break;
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
        /// <summary>Hover page below 25 m/s in the air, else the map, until the pilot picks a page.</summary>
        void Choose(Face f)
        {
            // The picture of the targeting or landing camera goes first while the game runs it.
            if(video && video.Running){f.page=Page.Camera;return;}
            bool hover=f.page==Page.Hover;
            hover=aircraft.radarAlt>1 && aircraft.speed<(hover?35:25);
            f.page=hover?Page.Hover:Page.Map;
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
                    if(target.Length!=lane.panel.Pixels.Length)throw new InvalidOperationException("MH47 page size on "+face.pane.name);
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
            string name="MH47_"+face.pane.name;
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
            if(!mat.HasProperty(Emission) || !mat.HasProperty(Glow))throw new InvalidOperationException("MH47 display material has no emission: "+mat.shader.name);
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
        // finger is on them. Right Ctrl with 1, 2, 4 steps the middle page and the player's own two from left to right, 3 the brightness, 0 restores all.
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
        static readonly Touch[] Left={Touch.Pfd,Touch.Hover,Touch.Nav,Touch.Stores,Touch.Cam,Touch.Tgt,Touch.Eng,Touch.Systems},
            Right={Touch.Rotors,Touch.Ctrl,Touch.Hold,Touch.NavLights,Touch.Counter,Touch.Radar,Touch.Zoom,Touch.Reset},
            Head={Touch.Station0,Touch.Station1,Touch.Station2,Touch.Station3,Touch.Station4,Touch.Station5},
            Foot={Touch.Dimmer,Touch.Brighter,Touch.RangeDown,Touch.RangeUp,Touch.WeaponPrev,Touch.WeaponNext},
            UnitL={Touch.Dimmer,Touch.Brighter,Touch.Reset,Touch.NavLights},UnitR={Touch.WeaponPrev,Touch.WeaponNext,Touch.Counter,Touch.Hold};
        static readonly string[] Legends=Name_();
        static string[] Name_()
        {
            var names=new string[Enum.GetValues(typeof(Touch)).Length];
            for(int i=0;i<names.Length;i++)
            {
                var t=(Touch)i;
                names[i]=t>=Touch.Pfd && t<=Touch.Ctrl?"PAGE "+InstrumentPanel.Tabs_[t-Touch.Pfd]:t==Touch.Dimmer?"DIM":t==Touch.Brighter?"BRIGHT":t==Touch.RangeDown?"MAP RANGE -":t==Touch.RangeUp?"MAP RANGE +":
                    t==Touch.WeaponPrev?"WEAPON <":t==Touch.WeaponNext?"WEAPON >":t==Touch.Reset?"RESET PAGES":t==Touch.NavLights?"LIGHTS":t==Touch.Counter?"NEXT CM":t==Touch.Hold?"HOVER HOLD":t==Touch.Zoom?"CAMERA ZOOM":t>=Touch.Station0?"WEAPON "+(t-Touch.Station0+1):t.ToString().ToUpperInvariant();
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
                var set=!Tall(f_)?row=='L'?UnitL:UnitR:row=='B'?Foot:row=='T'?Head:row=='L'?Left:Right;
                if(n<0 || n>=set.Length)continue;
                keyTouch[i]=set[n];
                // The keys of an upright display work on its page, those of a control unit on its one picture.
                for(int p=0;p<glass.Length;p++)
                    if(glass[p].pane.face==face && (keyPane[i]<0 || glass[p].pane.pages))keyPane[i]=p;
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

namespace MH47
{
    // Actions and readings. Everything here runs on the main thread, only for the local player's aircraft.
    public sealed partial class Displays
    {
        const float Middle=InstrumentPanel.Middle;                  // m aft of the nose: half way between the rotors, zero of the centre of gravity
        const float CgFore=FlightLimits.CgFore,CgForeHeavy=FlightLimits.CgForeHeavy,CgAft=FlightLimits.CgAft,CgAftHeavy=FlightLimits.CgAftHeavy;     // m ahead of the middle, at normal and at the greatest weight
        const float WeakPart=Readings.Weak;
        const float GearboxKw=5600f;                                // both engines together, at 100 % rotor speed
        const float LowRotor=.90f,HighRotor=1.08f,Delay=1f;         // share of 225 rpm; seconds before a limit becomes a text
        static readonly float[] HookLimit={7700f,10800f,7700f};     // kg: forward, centre, aft

        static readonly AccessTools.FieldRef<FuelTank,bool>
            Leaking=AccessTools.FieldRefAccess<FuelTank,bool>("isLeaking"),Burning=AccessTools.FieldRefAccess<FuelTank,bool>("onFire");
        static readonly AccessTools.FieldRef<TurbineEngine,float> FlowMax=AccessTools.FieldRefAccess<TurbineEngine,float>("maxFuelConsumption"),
            Wear=AccessTools.FieldRefAccess<TurbineEngine,float>("condition");
        static readonly AccessTools.FieldRef<TurbineEngine,bool> Working=AccessTools.FieldRefAccess<TurbineEngine,bool>("operable");
        static readonly AccessTools.FieldRef<RotorShaft,SwashRotor[]> Blades=AccessTools.FieldRefAccess<RotorShaft,SwashRotor[]>("rotors");
        static readonly AccessTools.FieldRef<RotorShaft,float> BladeLength=AccessTools.FieldRefAccess<RotorShaft,float>("bladeLength"),
            Cyclic=AccessTools.FieldRefAccess<RotorShaft,float>("cyclicTravel"),Travel=AccessTools.FieldRefAccess<RotorShaft,float>("collectiveTravel"),
            SwashPitch=AccessTools.FieldRefAccess<RotorShaft,float>("swashPlatePitch"),SwashRoll=AccessTools.FieldRefAccess<RotorShaft,float>("swashPlateRoll"),
            SwashUp=AccessTools.FieldRefAccess<RotorShaft,float>("swashPlateCollective");

        static readonly AccessTools.FieldRef<Weapon,Hardpoint> Pylon=AccessTools.FieldRefAccess<Weapon,Hardpoint>("hardpoint");
        static readonly AccessTools.FieldRef<NavLights,bool> LampsOn=AccessTools.FieldRefAccess<NavLights,bool>("isOn");
        static readonly AccessTools.FieldRef<Radar,float> Cone=AccessTools.FieldRefAccess<Radar,float>("radarCone");   // degrees to each side

        UnitPart[] pieces;                                          // by health index of Readings
        UnitPart[] hubs,line;                                       // rotor heads; parts that carry the synchronising shaft
        NavLights lamps;
        PilotControls levers;Radar scanner;
        UnitPart ramp;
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
            parts["MH47"]=GetComponent<UnitPart>();                  // the root is still called MH47(Clone) until Unit.OnEnable
            UnitPart Need(string n)=>parts.TryGetValue(n,out var p)?p:throw new KeyNotFoundException("MH47 displays: no part "+n);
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
            hubs=Array.ConvertAll(Hubs,n=>Need(n));line=Array.ConvertAll(ShaftLine,n=>Need(n));ramp=Need("ramp");
            tanks=GetComponentsInChildren<FuelTank>(true);
            if(tanks.Length>8)throw new InvalidOperationException("MH47 displays: "+tanks.Length+" tanks");
            tankParts=new UnitPart[tanks.Length];
            for(int i=0;i<tanks.Length;i++)tankParts[i]=tanks[i].GetComponentInParent<UnitPart>(true);
        }

        static readonly string[] ShaftLine={"pylon_F","cabin_F","MH47","fuselage_R","pylon_A"};

        // ---- actions ----
        static readonly AccessTools.FieldRef<PilotPlayerState,bool> ThrottleUsed=AccessTools.FieldRefAccess<PilotPlayerState,bool>("hasUsedThrottle");
        static readonly AccessTools.FieldRef<PilotPlayerState,Action<bool>> FirstThrottle=AccessTools.FieldRefAccess<PilotPlayerState,Action<bool>>("OnFirstThrottleUse");
        void Operate(Touch touch)
        {
            var arms=aircraft.weaponManager;
            switch(touch)
            {
                case Touch.NavLights:aircraft.ToggleNavLights();return;
                case Touch.Radar:if(aircraft.radar)aircraft.CmdToggleRadar();return;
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
            if(video)video.Describe(r);
            if(now>=nextMap && (page==Page.Map || page==Page.Threat || r.markCount==0)){nextMap=now+.2f;SampleMap(r,now);}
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
            r.g=Vector3.Dot(aircraft.accel+Vector3.up,frame.up);
            r.speedLimit=GlassFeed.TopSpeed!=null?GlassFeed.TopSpeed(aircraft):FlightLimits.MaxSpeed;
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
                e.torque=Torque(e.power*2);
                e.flow=running?turbine.powerRatio*FlowMax(turbine):0;
                // The game has no gas temperature. Estimate from speed, power and wear, and the page says so.
                float heat=running?360+180*Mathf.Clamp01(e.gas)+350*e.share+(1-Mathf.Clamp01(Wear(turbine)))*240:15;
                e.egt=old<=0?heat:Mathf.MoveTowards(old,heat,Mathf.Max(6,Mathf.Abs(heat-old)*.12f));
                r.flow+=e.flow;r.power+=e.power;
            }
            r.powerMax=0;
            foreach(var e in engines)if(e)r.powerMax+=e.maxPower*.001f;
            r.torque=(r.engines[0].torque+r.engines[1].torque)*.5f;
            bool whole=true;
            foreach(var p in line)whole&=p && !p.IsDetached();
            r.shaftCut=!whole || GlassFeed.ShaftCut!=null && GlassFeed.ShaftCut(aircraft);
            for(int i=0;i<2;i++)
            {
                ref var o=ref r.rotors[i];
                var shaft=shafts[i];var hub=hubs[i];
                if(!shaft || !hub || hub.IsDetached()){o=new Readings.Rotor{gone=true};continue;}
                o.gone=false;o.speed=Mathf.Abs(shaft.GetRPMRatio());o.stopped=o.speed<.05f;o.power=Mathf.Max(0,shaft.GetPower())*.001f;
                o.blade=SwashUp(shaft)*Travel(shaft);o.fore=SwashPitch(shaft)*Cyclic(shaft);o.side=SwashRoll(shaft)*Cyclic(shaft);
                o.vortex=Mathf.Clamp01(shaft.GetVRSFactor());
                var blades=Blades(shaft);float full=BladeLength(shaft),left=0;
                for(int k=0;k<blades.Length;k++)if(blades[k])left+=Mathf.Clamp01(blades[k].GetLength()/full);
                o.blades=blades.Length>0 && full>0?left/blades.Length:0;
            }
        }
        /// <summary>1 = the limit of the gearboxes at 100 % rotor speed. The same power at a slower rotor is more torque.</summary>
        float Torque(float kw)
        {
            float turn=0;
            foreach(var s in shafts)if(s)turn=Mathf.Max(turn,Mathf.Abs(s.GetRPMRatio()));
            return turn>.2f?kw/GearboxKw/turn:0;
        }

        void SampleControls(Readings r)
        {
            r.ramp=!ramp || ramp.IsDetached()?-1:Ramp.Opening(aircraft);
            r.armed=aircraft.gearState==LandingGear.GearState.LockedRetracted || aircraft.gearState==LandingGear.GearState.Retracting;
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
            r.ignition=aircraft.Ignition;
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
            float heavy=Mathf.InverseLerp(Flight.HoverKg,Flight.MaxKg,r.mass);
            r.cg=(Middle-Flight.Station(aircraft))*100;r.cgFore=Mathf.Lerp(CgFore,CgForeHeavy,heavy)*100;r.cgAft=Mathf.Lerp(CgAft,CgAftHeavy,heavy)*100;
        }

        string[] rackNames=Array.Empty<string>();
        /// <summary>Name of a station for a box of eight letters.</summary>
        static string ShortName(string name)
        {
            string s=" "+name.ToUpperInvariant()+" ";
            foreach(var (word,brief) in Briefs)s=s.Replace(" "+word+" ",brief);
            return s.Trim();
        }
        static readonly (string,string)[] Briefs={("LEFT"," L "),("RIGHT"," R "),("FORWARD"," FWD "),("(FRONT)"," FWD "),("(REAR)"," AFT "),("GUNS"," GUN "),("CREW"," "),("WINDOW"," "),("PYLON"," "),("CARGO"," "),("SLINGLOAD"," ")};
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
                if(rackNames.Length<=i || rackNames[i]==null)Array.Resize(ref rackNames,Mathf.Max(rackNames.Length,i+1));
                var k=new Readings.Rack{name=rackNames[i]??=ShortName(sets[i].name),gone=sets[i].hardpoints.Count>0};
                int places=0;bool portSide=false,starSide=false;
                foreach(var p in sets[i].hardpoints)
                {
                    // Where the set stands on the outline. A part that is gone keeps the last place.
                    if(p.transform && p.part && !p.part.IsDetached())
                    {
                        var at=transform.InverseTransformPoint(p.transform.position);
                        k.x+=sets[i].hardpoints.Count>1?Mathf.Abs(at.x):at.x;k.s+=Rig.Datum-at.z;places++;
                        portSide|=at.x<-.6f;starSide|=at.x>.6f;
                    }
                    bool gone=!p.part || p.part.IsDetached();
                    k.gone&=gone;
                    if(!gone)continue;
                    if(p.transform && transform.InverseTransformPoint(p.transform.position).x<0)k.portGone=true;else k.starGone=true;
                }
                if(places>0){k.x/=places;k.s/=places;k.twin=portSide&&starSide||k.portGone!=k.starGone&&r.racks[i].twin;}else{k.x=r.racks[i].x;k.s=r.racks[i].s;k.twin=r.racks[i].twin;}
                // A mount without a weapon of its own has no rounds and no entry in the weapon list, but it is there.
                var hung=sets[i].mount.WeaponMount;
                if(hung && !hung.info && !k.gone){k.store=hung.mountName;k.left=k.full=1;StoreShape(i,0,0);}
                r.racks[i]=k;
            }
            r.hook=0;r.hookLoad=0;
            for(int i=0;i<r.hooks.Length;i++)r.hooks[i]=default;
            foreach(var s in aircraft.weaponStations)
                foreach(var w in s.Weapons)
                {
                    int i=w?Set(sets,Pylon(w)):-1;
                    if(i<0 || i>=r.rackCount)continue;
                    ref var k=ref r.racks[i];
                    if(w is SlingloadHook sling)
                    {
                        var cargo=sling.GetSuspendedUnit();
                        float hung=Rig.Datum-transform.InverseTransformPoint(w.transform.position).z;
                        int place=hung<Middle-1.2f?0:hung>Middle+1.2f?2:1;
                        var h=new Readings.Hook{state=cargo?3:sling.deployState==SlingloadHook.DeployState.Retracted?1:2,load=cargo && cargo.rb?cargo.rb.mass:0,line=sling.GetLineLength()};
                        r.hooks[place]=h;k.hook=place+1;r.hook=Mathf.Max(r.hook,h.state);r.hookLoad+=h.load;
                        continue;
                    }
                    k.cargo|=w.info && w.info.cargo && k.s<13 && !k.twin && Mathf.Abs(k.x)<.6f;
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

        // Steering: selected target, else the runway ahead with the weapons on safe, else the nearest own airbase.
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
            else if(!r.armed && Runway(r,own))turn=Mathf.DeltaAngle(r.track,r.course)+Mathf.Clamp(r.localizer*6,-35,35);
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
                case "nose":return "NOSE";case "cockpit":return "COCKPIT";case "cabin_F":return "FWD CABIN";case "MH47":return "CTR BODY";case "fuselage_R":return "AFT BODY";
                case "tail":return "TAIL";case "wall_":return "CABIN WALL";case "gunbay_":return "AFT WALL";case "floor":return "FLOOR";case "floor_R":return "AFT FLOOR";case "ramp":return "RAMP";
                case "tank_":return "FWD TANK";case "sponson_":return "AFT TANK";case "engine_":return "ENGINE";case "intake_":return "INTAKE";case "exhaust_":return "EXHAUST";
                case "pylon_F":return "FWD PYLON";case "pylon_A":return "AFT PYLON";case "fin_A":return "PYLON FIN";case "hub_F":return "FWD HUB";case "hub_A":return "AFT HUB";
                case "stub_":return "STUB WING";case "probe":return "FUEL PROBE";case "radar":return "RADAR POD";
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
            key=key*31+(r.leak?1:0)+(r.cold?2:0)+(r.shaftCut?4:0);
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
                if(o.gone || o.blades<.99f)Fault(r,(i==0?"FWD":"AFT")+" ROTOR "+(o.gone?"LOST":"BLADES "+Mathf.FloorToInt(o.blades*100)+"%"),o.gone || o.blades<.7f?2:1);
            }
            if(r.shaftCut)Fault(r,"SYNC SHAFT CUT",2);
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

        float fastSince=-1,weakSince=-1,strainSince=-1,sinkSince=-1;
        /// <summary>True when the condition has lasted for a second. A short crossing of a limit is no fault.</summary>
        static bool Lasting(bool now,ref float since)
        {
            if(!now){since=-1;return false;}
            if(since<0)since=Time.timeSinceLevelLoad;
            return Time.timeSinceLevelLoad-since>=Delay;
        }
        void Alert(Readings r)
        {
            bool air=r.agl>3,fail=false,lost=false,off=false,rotor=false,heavy=false;
            float slowest=float.MaxValue,quickest=0,vortex=0;
            for(int i=0;i<2;i++)
            {
                ref var e=ref r.engines[i];ref var o=ref r.rotors[i];
                fail|=e.failed;lost|=e.gone;off|=e.off;rotor|=o.gone || o.blades<.7f;
                if(!o.gone){slowest=Mathf.Min(slowest,o.speed);quickest=Mathf.Max(quickest,o.speed);vortex=Mathf.Max(vortex,o.vortex);}
            }
            for(int i=0;i<r.hooks.Length;i++)heavy|=r.hooks[i].load>HookLimit[i]+50;
            bool fast=Lasting(r.agl>1 && r.speed>r.speedLimit+2,ref fastSince),weak=Lasting(air && !r.cold && slowest<LowRotor,ref weakSince),
                strain=Lasting(r.torque>1.05f,ref strainSince),sink=Lasting(air && vortex>.5f,ref sinkSince);
            string text=null;int level=2;
            if(r.missiles>0)text="MISSILE INBOUND";
            else if(rotor)text="ROTOR LOST";
            else if(r.shaftCut)text="SYNC SHAFT CUT";
            else if(weak)text="ROTOR SPEED LOW";
            else if(air && off && r.engines[0].off && r.engines[1].off)text="BOTH ENGINES OUT";
            else if(sink)text="VORTEX RING";
            else if(fast)text="OVERSPEED";
            else if(air && quickest>HighRotor)text="ROTOR SPEED HIGH";
            else if(r.leak)text="FUEL LEAK";
            else if(r.fuel<.10f && r.fuelMax>0)text="FUEL LOW";
            else
            {
                level=1;
                if(lost)text="ENGINE LOST";
                else if(fail)text="ENGINE FAILED";
                else if(air && off)text="ENGINE OUT";
                else if(strain)text="OVERTORQUE";
                else if(r.lost+r.damaged>0)text="DAMAGE";
                else if(heavy)text="HOOK OVERLOAD";
                else if(r.mass>r.massMax+50)text="TOO HEAVY";
                else if(r.fuel<.20f && r.fuelMax>0)text="FUEL";
                else if(air && (r.cg>r.cgFore+3 || r.cg<r.cgAft-3))text="CG LIMIT";
            }
            r.alert=text;r.alertLevel=text==null?0:level;
            r.cautions=(r.alertLevel==2?1:0)|(r.alertLevel==1?2:0)|(fail||lost?4:0)|(air && r.agl<30 && r.climb<-4?Readings.LowAltitude:0)|(r.agl>1 && r.g>r.loadLimit*.95f?Readings.LoadLimit:0);
            // Order of StandbyInstruments: warning, caution, the lights in both fire handles, hook down.
            int lit=r.cautions&3;
            for(int i=0;i<2;i++)if(r.engines[i].gone || r.engines[i].failed)lit|=4<<i;
            Lamps=lit|(r.hook>1?16:0);
        }
    }

    /// <summary>What another lane knows better than the displays can see. Not set: worked out here from the parts and the constants.</summary>
    internal static class GlassFeed
    {
        /// <summary>The forward rotor gets no power any more (Rotors.cs).</summary>
        internal static Func<Aircraft,bool> ShaftCut;
        /// <summary>Greatest speed at the weight and height of now, m/s (FlightLimits.cs).</summary>
        internal static Func<Aircraft,float> TopSpeed;
    }

    /// <summary>
    /// The engine blocks of the donor's own panel (tacScreen_UtilityHelo1) look up parts by their stock names: two engines, two rotors and two thrust
    /// fans. The engines keep their names, the rotors get the names of this aircraft, the blocks of the fans are switched off.
    /// </summary>
    static class NativeGauges
    {
        static bool installed;
        static readonly AccessTools.FieldRef<EngineTelemetry,string> Engine=AccessTools.FieldRefAccess<EngineTelemetry,string>("engineName");
        internal static void Install()
        {
            if(installed)return;
            installed=true;
            new Harmony("local.mh47.glass").Patch(AccessTools.Method(typeof(EngineTelemetry),"Start"),prefix:new HarmonyMethod(typeof(NativeGauges),nameof(Block)));
        }
        static bool Block(EngineTelemetry __instance)
        {
            var hud=SceneSingleton<CombatHUD>.i;
            if(!hud || !hud.aircraft || !hud.aircraft.GetComponent<Displays>())return true;
            switch(Engine(__instance))
            {
                case "hub_L":Engine(__instance)="hub_F";return true;
                case "hub_U":Engine(__instance)="hub_A";return true;
                case "hstab_L":case "hstab_R":__instance.gameObject.SetActive(false);return false;
            }
            return true;
        }
    }
}
