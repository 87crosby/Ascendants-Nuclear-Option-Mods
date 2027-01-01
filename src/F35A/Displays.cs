using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace F35A
{
    /// <summary>
    /// Drives the six display faces of the local player's F-35A. The main thread fills one set of readings,
    /// a worker thread draws one page at a time, the main thread uploads it one or more frames later.
    /// Face, engine and part references are serialized with the inactive prefab, so each spawned aircraft has its own.
    /// Aircraft of other players and of the AI allocate no texture, no material and no thread.
    /// Faces: four tall portals of the panoramic display, the status strip above them, the standby display.
    /// </summary>
    public sealed partial class Displays : MonoBehaviour
    {
        // The first ten are the tabs of a portal, in the order of the page keys (InstrumentPanel.Tabs, Touch.Pfd to Touch.Ctrl).
        internal enum Page { Flight, Map, Stores, Camera, Targets, Engines, Fuel, Status, Surfaces, Control, Strip, Standby }
        const int Tabs=(int)Page.Strip;
        static readonly float[] Period={.015f,.03f,.1f,.05f,.1f,.05f,.1f,.1f,.05f,.1f,.05f,.03f};       // seconds between two drawings of each page in the order of Page: flight with every frame, maps and needles fast, lists ten times a second
        // First page of each face, in the order of Cockpit.Faces.
        static readonly string[] Names={"ScreenA","ScreenB","ScreenC","ScreenD","ScreenTop","ScreenStby"};
        static readonly Page[] First={Page.Flight,Page.Map,Page.Stores,Page.Camera,Page.Strip,Page.Standby};
        internal const int Front=4;                                 // faces the pilot can touch
        static readonly string[] Slots={"engine"};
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
            internal Page page;
            internal float due;
            internal Texture2D picture;
            internal Material material;
            internal readonly InstrumentPanel.Zone[] zones=new InstrumentPanel.Zone[48];
            internal int zoneCount;
            internal bool dark,blank;                               // black page ordered, black page shown
            internal Page shown=Page.Standby;                       // page in the picture now
            internal int feed;                                      // Readings.feed of the camera page in the picture. 0: it says that there is no picture
        }
        Face[] glass;
        Aircraft aircraft;
        VideoDisplay video;
        int brightness=3,aimed=-1;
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
            internal int job;                                       // picture in work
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
        internal static MeshRenderer CameraScreen=>Model.Screens["ScreenD"];

        internal static void Install(Aircraft a)
        {
            var d=a.gameObject.AddComponent<Displays>();
            var table=Cockpit.Faces;
            if(table.Length!=Names.Length)throw new InvalidOperationException("F35A display table has "+table.Length+" faces");
            d.faces=new MeshRenderer[table.Length];d.centres=new Vector3[table.Length];d.turns=new Quaternion[table.Length];
            for(int i=0;i<table.Length;i++)
            {
                if(table[i].name!=Names[i])throw new InvalidOperationException("F35A display order: "+table[i].name);
                if(!Model.Screens.TryGetValue(Names[i],out var face) || !face)throw new InvalidOperationException("F35A display missing: "+Names[i]);
                // Kept in the frame of the mesh, so aiming stays exact when the cockpit part moves or is unparented.
                d.faces[i]=face;
                d.centres[i]=face.transform.InverseTransformPoint(a.transform.TransformPoint(table[i].centre));
                float apart=Vector3.Distance(d.centres[i],face.localBounds.center);
                if(apart>.02f)Log.Error($"Cockpit.g.cs is not from this art: {Names[i]} is {apart*1000:0} mm away, touch will miss");
                d.turns[i]=Quaternion.Inverse(face.transform.rotation)*a.transform.rotation*Quaternion.LookRotation(-table[i].normal,table[i].up);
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
            for(int i=0;i<Slots.Length;i++)if(!d.jets[i])throw new InvalidOperationException("F35A engine display: no engine on "+Slots[i]);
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
            for(int i=0;i<glass.Length;i++)
                glass[i]=new Face{renderer=faces[i],shape=Cockpit.Faces[i],page=First[i],due=Time.unscaledTime};
            readings=new Readings();
            lanes=new Lane[Lanes];
            for(int i=0;i<Lanes;i++)
            {
                lane=lanes[i]=new Lane();
                lane.painter=new Thread(Paint){IsBackground=true,Name="F35A glass "+(i+1),Priority=System.Threading.ThreadPriority.BelowNormal};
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
        static void Draw(InstrumentPanel panel,Readings readings,Page page)
        {
            if(page==Page.Strip)panel.Canvas(InstrumentPanel.StripW,InstrumentPanel.StripH);
            else if(page==Page.Standby)panel.Canvas(InstrumentPanel.StbyW,InstrumentPanel.StbyH);
            else panel.Canvas(InstrumentPanel.TallW,InstrumentPanel.TallH);
            if(readings.dark){panel.Blank();return;}
            switch(page)
            {
                case Page.Flight:panel.Flight(readings);break;
                case Page.Map:panel.Map(readings);break;
                case Page.Engines:panel.Engines(readings);break;
                case Page.Fuel:panel.Fuel(readings);break;
                case Page.Surfaces:panel.Surfaces(readings);break;
                case Page.Stores:panel.Stores(readings);break;
                case Page.Status:panel.Status(readings);break;
                case Page.Camera:panel.Sensor(readings);break;
                case Page.Targets:panel.Targets(readings);break;
                case Page.Control:panel.Control(readings);break;
                case Page.Strip:panel.Strip(readings);break;
                case Page.Standby:panel.Standby(readings);break;
            }
        }

        void Update()
        {
            if(!Mine){Seated=false;return;}
            bool inside=CameraStateManager.cameraMode==CameraMode.cockpit;
            float slow=1;
            if(!inside)
            {
                var eye=Camera.main;
                if(!eye || !faces[0] || (eye.transform.position-faces[0].transform.position).sqrMagnitude>SeeOutside*SeeOutside){Seated=false;return;}
                slow=6;
            }
            if(glass==null)Begin();
            bool online=aircraft.cockpit && !aircraft.cockpit.IsDetached() && aircraft.cockpit.hitPoints>0;
            bool seated=inside && online;
            // From outside the pages are drawn six times less often. All are due now; one goes to the worker and one is uploaded per
            // frame as always, so the six are new after about six frames and no frame carries more than usual.
            if(seated && !Seated)Refresh();
            Seated=seated;
            Keys(Seated);
            foreach(var l in lanes)if(l.stage==2){lane=l;Collect();}
            foreach(var l in lanes)if(l.stage==0){lane=l;Send(online,slow);}
        }

        /// <summary>This picture is being drawn now.</summary>
        bool Busy(int face){foreach(var l in lanes)if(l.stage!=0 && l.job==face)return true;return false;}
        void Send(bool online,float slow)
        {
            float now=Time.unscaledTime,worst=0;
            int pick=-1;
            for(int i=0;i<glass.Length;i++)
            {
                var f=glass[i];
                if(!f.renderer || Busy(i) || f.due>now || !online && f.dark)continue;
                float late=1+(now-f.due)/(Period[(int)f.page]*slow);
                if(late>worst){worst=late;pick=i;}
            }
            if(pick<0)return;
            var face=glass[pick];
            lane.job=pick;lane.page=face.page;
            face.due=now+Period[(int)face.page]*slow;
            face.dark=!online;
            readings.dark=!online;
            if(online)Sample(face.page,now);else Lamps=0;
            lane.panel.hover=pick==aimed?finger:Touch.None;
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
                    Log.Error("display page "+lane.page+" on "+Names[lane.job]+" failed, trying again every "+Retry+" s",lane.fault);
                }
                lane.fault=null;face.due=Time.unscaledTime+Retry;lane.stage=0;
                return;
            }
            if(face.renderer)
            {
                if(!face.material)Connect(face,lane.panel.Width,lane.panel.Height);
                if(!lane.placed)
                {
                    var target=face.picture.GetRawTextureData<Color32>();
                    if(target.Length!=lane.panel.Pixels.Length)throw new InvalidOperationException("F35A page size on "+Names[lane.job]);
                    target.CopyFrom(lane.panel.Pixels);
                }
                face.picture.Apply(false);
                Array.Copy(lane.panel.zones,face.zones,lane.panel.zoneCount);
                face.zoneCount=lane.panel.zoneCount;
                face.shown=lane.page;face.blank=lane.data.dark;
                if(lane.page==Page.Camera)face.feed=face.blank?0:lane.data.feed;
                if(lane.page==Page.Camera && face.feed>0 && video)video.Compose(face.picture);
                Light(face,lane.job);
                pagesDrawn++;
            }
            lane.stage=0;
        }

        void Light(Face face,int index)
        {
            Texture shown=face.shown==Page.Camera && !face.blank && face.feed>0 && video && video.Composite?video.Composite:face.picture;
            if(face.material.mainTexture!=shown)
            {
                face.material.mainTexture=shown;
                if(face.material.HasProperty("_BaseMap"))face.material.SetTexture("_BaseMap",shown);
                face.material.SetTexture("_EmissionMap",shown);
            }
            face.material.SetColor("_EmissionColor",Color.white*(Gain*(index==aimed?1.15f:1f)));
        }
        /// <summary>The camera page goes back to its own texture before the camera picture is destroyed. An empty emission map would glow white.</summary>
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
                if(glass==null || !Seated)return false;
                for(int i=0;i<Front;i++)if(glass[i].page==Page.Camera)return true;
                return false;
            }
        }
        /// <summary>A new camera picture is laid into the last camera page. The page itself is drawn less often than the picture changes.</summary>
        internal void Recompose()
        {
            if(glass==null)return;
            for(int i=0;i<Front;i++)
            {
                var f=glass[i];
                if(f.page!=Page.Camera || f.shown!=Page.Camera || f.blank || !f.picture)continue;
                if(f.feed!=video.Feed)f.due=0;                      // title and mode belong to another picture: draw the page again now
                if(f.feed==0)continue;                              // it was drawn as OFF and has no reticle, so it gets no picture yet
                video.Compose(f.picture);Light(f,i);
                return;                                             // a second camera face takes the same picture with its next page
            }
        }

        // Lit material with an emission map, the two-keyword variant that the player build contains for native displays.
        static void Connect(Face face,int w,int h)
        {
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,InstrumentPanel.Mips,false)
            {
                name="F35A_"+face.shape.name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.45f
            };
            var mat=new Material(face.renderer.sharedMaterial){name="F35A_"+face.shape.name};
            var tint=new Color(.28f,.28f,.28f);                     // low reflectance keeps contrast against a bright sky
            mat.color=tint;
            mat.mainTexture=tex;
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",tint);
            if(mat.HasProperty("_BaseMap"))mat.SetTexture("_BaseMap",tex);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.09f);
            if(!mat.HasProperty("_EmissionMap") || !mat.HasProperty("_EmissionColor"))throw new InvalidOperationException("F35A display material has no emission: "+mat.shader.name);
            mat.EnableKeyword("_EMISSION");
            if(mat.HasProperty("_SpecularHighlights"))
            {
                mat.SetFloat("_SpecularHighlights",0);
                mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            }
            mat.SetTexture("_EmissionMap",tex);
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
        // Hold Right Ctrl: the point in the middle of the view (or the free mouse pointer) is the finger. The key under it
        // lights up, the middle mouse button presses it. Right Ctrl with 1, 2, 4, 5 steps the page of the four
        // portals from left to right, 3 the brightness, 0 restores all faces.
        void Keys(bool online)
        {
            bool armed=online && Application.isFocused && Time.timeScale>0 && Input.GetKey(KeyCode.RightControl) &&
                !DynamicMap.mapMaximized && !RadialMenuMain.IsInUse();
            int face=-1;
            var touch=Touch.None;
            if(armed)
            {
                var state=SceneSingleton<CameraStateManager>.i;
                var overlay=state?state.cockpitCamRender:null;
                var eye=overlay && overlay.isActiveAndEnabled?overlay:Camera.main;
                if(eye)
                {
                    var pointer=Cursor.visible && Cursor.lockState!=CursorLockMode.Locked?Input.mousePosition:new Vector3(Screen.width*.5f,Screen.height*.5f);
                    face=HitTest(eye.ScreenPointToRay(pointer),out touch);
                }
            }
            if(face!=aimed || touch!=finger)
            {
                if(aimed>=0)glass[aimed].due=0;
                aimed=face;finger=touch;
                if(face>=0)glass[face].due=0;
            }
            if(ignitionUntil>0 && Time.unscaledTime>ignitionUntil)ignitionUntil=-1;
            if(!armed)return;
            if(Input.GetMouseButtonDown(2) && face>=0)
            {
                if(touch!=Touch.None)Press(face,touch);
                else Step(face);
            }
            if(Input.GetKeyDown(KeyCode.Alpha1))Step(0);
            if(Input.GetKeyDown(KeyCode.Alpha2))Step(1);
            if(Input.GetKeyDown(KeyCode.Alpha4))Step(2);
            if(Input.GetKeyDown(KeyCode.Alpha5))Step(3);
            if(Input.GetKeyDown(KeyCode.Alpha3)){brightness=(brightness+Levels.Length-1)%Levels.Length;Refresh();}
            if(Input.GetKeyDown(KeyCode.Alpha0))Restore();
        }
        void Refresh(){foreach(var f in glass)f.due=0;}
        void Restore()
        {
            for(int i=0;i<glass.Length;i++)glass[i].page=First[i];
            brightness=3;range=80;if(video)video.narrow=false;
            Refresh();
        }

        void Step(int i)
        {
            var f=glass[i];
            f.page=(Page)(((int)f.page+1)%Tabs);
            f.due=0;
        }

        /// <summary>Front face under the ray and the key on it. Uses the generated face table and the page as it is drawn now.</summary>
        internal int HitTest(Ray ray,out Touch touch)
        {
            touch=Touch.None;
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
                t-=GlassProud/den;
                if(t<=0 || t>=nearest)continue;
                var p=ray.GetPoint(t)-centre;
                float u=Vector3.Dot(p,right)/f.shape.size.x+.5f,v=Vector3.Dot(p,up)/f.shape.size.y+.5f;
                if(u<0 || u>=1 || v<0 || v>=1)continue;
                nearest=t;hit=i;
                touch=f.picture?InstrumentPanel.Find(f.zones,f.zoneCount,u*f.picture.width,v*f.picture.height):Touch.None;
            }
            return hit;
        }

        // Metres of the lit face in front of the panel plane of Cockpit.g.cs (cabin.py, display). check_glass.py compares them with the mesh.
        const float GlassProud=.004f;

        /// <summary>One press. Every aircraft action is the native call behind the matching key of the game.</summary>
        internal void Press(int index,Touch touch)
        {
            var f=glass[index];
            f.due=0;
            if(touch>=Touch.Pfd && touch<=Touch.Ctrl){f.page=Page.Flight+(touch-Touch.Pfd);return;}
            switch(touch)
            {
                case Touch.RangeUp:range=Mathf.Min(320,range*2);return;
                case Touch.RangeDown:range=Mathf.Max(10,range*.5f);return;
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

namespace F35A
{
    // Actions and readings. Everything here runs on the main thread, only for the local player's aircraft.
    public sealed partial class Displays
    {
        const float MacNose=7.82f,MacLength=4.56f;                  // mean chord of the T3 trapezoid: leading edge (m aft of the nose), length
        const float CgFore=26f,CgAft=37f;                           // caution band, % of the mean chord: loads reach 29 to 36.6 (Design/Loads.md), neutral point 38.4
        const float AlphaCaution=26f,AlphaLimit=30f;                // degrees: amber digits, warning. The flight control system stops at 30
        const float WeakPart=Readings.Weak;
        const float MachMargin=.02f,MachDelay=1f;                   // same margin as the red digits of the flight page; seconds
        static readonly string[] BayNodes={"F35A_Bay_L_Out","F35A_Bay_R_Out"},BayOwners={"bay_L","bay_R"};

        static readonly AccessTools.FieldRef<HighLiftDevice,float> Extended=AccessTools.FieldRefAccess<HighLiftDevice,float>("position");
        static readonly AccessTools.FieldRef<FuelTank,bool>
            Leaking=AccessTools.FieldRefAccess<FuelTank,bool>("isLeaking"),Burning=AccessTools.FieldRefAccess<FuelTank,bool>("onFire");
        static readonly AccessTools.FieldRef<Turbojet,float>
            FlowMin=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMin"),FlowMax=AccessTools.FieldRefAccess<Turbojet,float>("fuelConsumptionMax");
        static readonly AccessTools.FieldRef<Turbojet,JetNozzle[]> Outlets=AccessTools.FieldRefAccess<Turbojet,JetNozzle[]>("nozzles");

        static readonly AccessTools.FieldRef<Weapon,Hardpoint> Pylon=AccessTools.FieldRefAccess<Weapon,Hardpoint>("hardpoint");
        static readonly AccessTools.FieldRef<NavLights,bool> LampsOn=AccessTools.FieldRefAccess<NavLights,bool>("isOn");
        static readonly AccessTools.FieldRef<Radar,float> Cone=AccessTools.FieldRefAccess<Radar,float>("radarCone");   // degrees to each side
        internal static float Extension(HighLiftDevice d)=>Extended(d);

        FlightLimits limits;EngineVisuals[] petals;                 // placard values, drawn nozzle opening
        UnitPart[] pieces;                                          // by health index of Readings
        UnitPart leftWing,rightWing;
        NavLights lamps;
        PilotControls levers;Radar scanner;
        Transform[] hinges;UnitPart[] hinged;                       // two for each surface of Readings.surface, the second may be empty
        HighLiftDevice[] slats,flaps;
        Transform[] bays;UnitPart[] bayOwners;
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
            parts["F35A"]=GetComponent<UnitPart>();                  // the root is still called F35A(Clone) until Unit.OnEnable
            UnitPart Need(string n)=>parts.TryGetValue(n,out var p)?p:throw new KeyNotFoundException("F35A displays: no part "+n);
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
            petals=new EngineVisuals[Slots.Length];
            foreach(var v in GetComponentsInChildren<EngineVisuals>(true))petals[Array.IndexOf(jets,v.jet)]=v;
            var front=new List<HighLiftDevice>();var rear=new List<HighLiftDevice>();
            foreach(var h in GetComponentsInChildren<HighLiftDevice>(true))
                (h.name.StartsWith("wing",StringComparison.Ordinal)?front:rear).Add(h);
            slats=front.ToArray();flaps=rear.ToArray();
            bays=new Transform[BayNodes.Length];bayOwners=new UnitPart[BayNodes.Length];
            foreach(var t in GetComponentsInChildren<Transform>(true))
            {
                int i=Array.IndexOf(BayNodes,t.name);
                if(i>=0)bays[i]=t;
            }
            for(int i=0;i<bays.Length;i++)bayOwners[i]=Need(BayOwners[i]);
            tanks=GetComponentsInChildren<FuelTank>(true);
            if(tanks.Length>16)throw new InvalidOperationException("F35A displays: "+tanks.Length+" tanks");
            tankParts=new UnitPart[tanks.Length];
            for(int i=0;i<tanks.Length;i++)tankParts[i]=tanks[i].GetComponentInParent<UnitPart>(true);
        }

        // LEF, flaperon (droop and roll hinge), stabilator, rudder, left then right.
        static readonly string[] Hinges={"F35A_Pivot_wing1_FL",null,"F35A_Pivot_wing1_FR",null,"F35A_Droop_aileron_L","F35A_Pivot_aileron_L","F35A_Droop_aileron_R","F35A_Pivot_aileron_R",
            "F35A_Pivot_elevator_L",null,"F35A_Pivot_elevator_R",null,"F35A_Pivot_rudder_L",null,"F35A_Pivot_rudder_R",null};
        void BindSurfaces(Dictionary<string,UnitPart> parts)
        {
            hinges=new Transform[Hinges.Length];hinged=new UnitPart[Hinges.Length];
            foreach(var t in GetComponentsInChildren<Transform>(true))
            {
                int i=Array.IndexOf(Hinges,t.name);
                if(i<0)continue;
                hinges[i]=t;parts.TryGetValue(RigFrames.Row(t.name).owner,out hinged[i]);
            }
            string missing="";
            for(int i=0;i<Hinges.Length;i++)if(Hinges[i]!=null && (!hinges[i] || !hinged[i]))missing+=" "+Hinges[i];
            if(missing!="")Log.Error("flight control page: no hinge for"+missing);
        }
        static float Angle(Transform t){var q=t.localRotation;return Mathf.DeltaAngle(0,2*Mathf.Atan2(q.x,q.w)*Mathf.Rad2Deg);}
        void SampleSurfaces(Readings r)
        {
            for(int i=0;i<r.surface.Length;i++)
            {
                float sum=0;
                for(int k=2*i;k<2*i+2;k++)
                {
                    if(Hinges[k]==null)continue;
                    sum+=hinges[k] && hinged[k] && !hinged[k].IsDetached()?Angle(hinges[k]):float.NaN;
                }
                r.surface[i]=i>=6?-sum:sum;                         // the rudder hinge turns the trailing edge left with plus
            }
        }

        // ---- actions ----
        // A parked aircraft waits for its first throttle movement with the engine off (BootHandler, since 0.35). That movement toggles the ignition, so
        // it would stop an engine that this key has started. The engine key of the game says that it was used; this one has to do the same.
        void EngineKeyUsed()
        {
            if(!aircraft.TryGetPilotPlayerState(out var pilot) || Fields.Get<bool>(pilot,"hasUsedThrottle"))return;
            Fields.Set(pilot,"hasUsedThrottle",true);
            Fields.Get<Action<bool>>(pilot,"OnFirstThrottleUse")?.Invoke(true);
        }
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
            if(first)SampleTargets(r);
            if(page==Page.Surfaces)SampleSurfaces(r);
            if(video)video.Describe(r);
            if(now>=nextMap && (page==Page.Map || r.markCount==0)){nextMap=now+.2f;SampleMap(r,now);}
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
                if(running)flow+=Mathf.Lerp(FlowMin(jet),FlowMax(jet),jet.GetSpoolPercentage());else flow=0;
                ran[i]|=running;
                e.gone=false;e.fire=jet.engineFire;e.damaged=part.hitPoints<WeakPart;
                e.off=!running && (ran[i] || !aircraft.Ignition || Time.timeSinceLevelLoad>engineStart+StartGrace);
                e.rpm=jet.GetRPMRatio();e.dry=dry*.001f;e.wet=wet*.001f;e.total=full>0?total/full:0;e.flow=flow;
                float burn=most>0?Mathf.Clamp01(wet/most):0,spool=jet.GetSpoolPercentage();
                // The game has no gas temperature. Estimate from spool, reheat, fire and wear, and the page says so.
                float heat=running?410+500*spool+90*burn+(e.fire?260:0)+(100-Mathf.Clamp(part.hitPoints,0,100))*1.2f:15;
                e.egt=old<=0?heat:Mathf.MoveTowards(old,heat,Mathf.Max(8,Mathf.Abs(heat-old)*.12f));
                e.nozzle=petals[i]?petals[i].aperture:0;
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
            r.stationCount=0;
            foreach(var s in aircraft.weaponStations)
            {
                if(r.stationCount==r.stations.Length)break;
                var info=s.WeaponInfo;
                r.stations[r.stationCount++]=new Readings.Station{name=info?string.IsNullOrEmpty(info.shortName)?info.weaponName:info.shortName:"---",
                    left=s.Ammo,full=s.FullAmmo,active=s==current,range=info?info.targetRequirements.maxRange:0};
            }
            var sets=arms.hardpointSets;
            r.rackCount=Mathf.Min(sets.Length,r.racks.Length);
            for(int i=0;i<r.rackCount;i++)
            {
                var k=new Readings.Rack{name=sets[i].name};
                foreach(var p in sets[i].hardpoints)
                {
                    bool gone=!p.part || p.part.IsDetached();
                    k.gone|=gone;k.portGone|=gone;
                }
                r.racks[i]=k;
            }
            foreach(var s in aircraft.weaponStations)
                foreach(var w in s.Weapons)
                {
                    int i=w?Set(sets,Pylon(w)):-1;
                    if(i<0 || i>=r.rackCount)continue;
                    ref var k=ref r.racks[i];
                    int left=w.GetAmmoLoaded(),full=w.GetFullAmmo();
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
            for(int i=0;i<bays.Length;i++)
            {
                if(!bays[i] || !bayOwners[i] || bayOwners[i].IsDetached()){r.doors[i]=-1;continue;}
                var q=bays[i].localRotation;
                r.doors[i]=Mathf.Clamp01(Mathf.Abs(Mathf.DeltaAngle(0,2*Mathf.Atan2(q.x,q.w)*Mathf.Rad2Deg))/Mathf.Abs(RigFrames.Row(BayNodes[i]).full));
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

        // In the order of InstrumentPanel.Plan.
        static readonly string[] PieceNames={"NOSE","COCKPIT","FWD BODY","CTR BODY","AFT BODY","NOZZLE","INTAKE","TAIL BOOM","INNER WING","OUTER WING","WING TIP","INNER LEF","OUTER LEF","FLAPERON","STABILATOR","FIN","RUDDER","BELLY","ENGINE","WEAPON BAY","GEAR BAY"};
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
                if(e.gone || e.fire || e.off && !r.cold)Fault(r,"ENGINE"+(e.gone?" LOST":e.fire?" FIRE":" OFF"),e.gone || e.fire?2:1);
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
            bool air=r.agl>5 && r.moving;
            if(r.missiles>0)text="MISSILE INBOUND";
            else if(fire)text="ENGINE FIRE";
            else if(air && r.agl<150 && r.climb<0 && r.speed<115 && r.gear=="UP")text="GEAR UP";
            else if(r.stall && r.alpha>AlphaLimit)text="ALPHA";
            else if(r.wingLost)text="WING LOST";
            else if(r.leak)text="FUEL LEAK";
            else if(r.fuel<.10f)text="FUEL LOW";
            else
            {
                level=1;
                if(lost)text="ENGINE LOST";
                else if(air && off)text="ENGINE OUT";
                else if(r.lost+r.damaged>0)text="DAMAGE";
                else if(fast)text="MACH LIMIT";
                else if(r.fuel<.20f)text="FUEL";
                else if(air && (r.cgMac<r.cgFore-2 || r.cgMac>r.cgAft+2))text="CG LIMIT";
            }
            r.alert=text;r.alertLevel=text==null?0:level;
            // Bits: warning, caution, fire, low altitude, load limit. Order of StandbyInstruments.
            Lamps=r.cautions=(r.alertLevel==2?1:0)|(r.alertLevel==1?2:0)|(fire?4:0)|(air && r.agl<150 && r.gear=="UP"?8:0)|(r.moving && r.g>r.loadLimit*.95f?16:0);
        }
    }
}
