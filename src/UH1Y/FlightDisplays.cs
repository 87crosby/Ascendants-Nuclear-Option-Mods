using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace UH1Y
{
    // Split, scheduled glass from the MV-75. Bind all parts before the game separates the airframe.
    // Only the local aircraft will split its four authored faces and start its page worker.
    [DefaultExecutionOrder(10000)]
    public sealed partial class FlightDisplays : MonoBehaviour
    {
        // The first ten are the tabs of a page, in the order of the page keys (GlassCanvas.Tabs, GlassKey.Pfd to GlassKey.Ctrl).
        internal enum Page { Flight, Hover, Map, Stores, Camera, Targets, Engines, Systems, Surfaces, Control, Strip, Machine }
        const int Tabs=(int)Page.Strip;
        // Seconds between two drawings of each page while the player looks at it. The displays of the other pilot take three times as long, and
        // so does a face that he does not look at, but never longer than Idle: a glance back must not meet an old picture.
        static readonly float[] Period={.015f,.03f,.03f,.1f,.05f,.1f,.05f,.1f,.05f,.1f,.05f,.1f};       // seconds between two drawings of each page in the order of Page: flight with every frame, maps and needles fast, lists ten times a second
        // First pages of the wide displays from left to right, two for each. The pilot sits on the left.
        static readonly Page[] First={Page.Engines,Page.Flight,Page.Map,Page.Systems,Page.Flight,Page.Stores,Page.Targets,Page.Camera};
        static readonly string[] Slots={"engine_L","engine_R"};
        static readonly float[] Levels={.16f,.30f,.50f,.74f,1f};    // emission of the five brightness steps
        const float Idle=1.5f,Never=-1e6f;
        const float SeeOutside=40f;                                 // metres from which an outside camera still gets live pages
        const float StripShare=(float)GlassCanvas.StripH/(GlassCanvas.StripH+GlassCanvas.TallH);

        /// <summary>One picture: a whole face or a part of it.</summary>
        internal readonly struct Pane
        {
            internal readonly string name; internal readonly int face,slot; internal readonly Rect area; internal readonly Page first;
            internal readonly bool pages,far;
            internal Pane(string name,int face,int slot,Rect area,Page first,bool pages,bool far){this.name=name;this.face=face;this.slot=slot;this.area=area;this.first=first;this.pages=pages;this.far=far;}
        }
        internal static readonly Pane[] Panes=Divide();
        static Pane[] Divide()
        {
            var list=new List<Pane>();
            for(int i=0;i<4;i++)
            {
                string name="MFD"+(i+1);
                list.Add(new Pane(name+".top",i,0,new Rect(0,1-StripShare,1,StripShare),i==1||i==2?Page.Machine:Page.Strip,false,i>=2));
                for(int k=0;k<2;k++)list.Add(new Pane(name+(k==0?".left":".right"),i,1+k,new Rect(k*.5f,0,.5f,1-StripShare),First[2*i+k],true,i>=2));
            }
            return list.ToArray();
        }
        public Renderer left,right,crewLeft,crewRight;
        public List<Renderer> leftRepeats=new List<Renderer>(),rightRepeats=new List<Renderer>();
        public RotorShaft[] shafts;
        public TurbineEngine[] turbines;
        public DuctedFan tail;
        public Material lettering;
        public UnitPart[] owners,parts;
        public UnitPart hub,tailHub,deck,avionics;
        public Transform[] rig;
        public FuelTank[] tanks;
        public UnitPart[] tankParts;
        public NavLights lamps;
        public TurbineEngine[] engines;
        Renderer[] faces;
        readonly Vector3[] centres=new Vector3[4];
        static readonly Vector2 Size=new Vector2(Dims.ScreenWidth,Dims.ScreenHeight);
        readonly Mesh[] drawnMeshes=new Mesh[4];
        public bool LeftOnline=>Sound(deck);
        public bool RightOnline=>LeftOnline && Sound(avionics);
        public string Annunciation=>readings?.alert??"";
        static bool Sound(UnitPart part)=>part && !part.IsDetached() && part.hitPoints>30;
        bool Online(int face)=>face==0?LeftOnline:RightOnline;
        sealed class Face
        {
            internal Renderer renderer;
            internal Pane pane;
            internal Page page;
            internal bool auto_;                                    // shows the hover or the power page, or the target picture, by itself until the pilot picks one
            internal float last=Never;                              // time of the readings in the picture; Never = draw it at once
            internal float rest;                                    // a page that failed is not tried again before this time
            internal Texture2D picture;
            internal Material material;
            internal readonly GlassCanvas.Zone[] zones=new GlassCanvas.Zone[48];
            internal int zoneCount;
            internal bool dark,blank;                               // black page ordered, black page shown
            internal Page shown=Page.Strip;                       // page in the picture now
            internal float taken;                                   // time of the readings it shows
            internal int feed;                                      // GlassData.feed of the camera page in the picture. 0: it says that there is no picture
        }
        Face[] glass;
        Aircraft aircraft;
        VideoDisplay video;
        int brightness=3,aimed=-1,legend=-1;
        GlassKey finger;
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
            internal readonly GlassCanvas panel=new GlassCanvas();
            internal readonly GlassData data=new GlassData();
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
        GlassData readings;                                          // filled on the main thread, copied into the lane with every page
        volatile bool stop;
        internal long pagesDrawn;                                   // read by the in-game check

        internal void Install(Airframe frame,Aircraft a)
        {
            parts=a.GetComponentsInChildren<UnitPart>(true);
            UnitPart Part(string name)=>Array.Find(parts,p=>p && p.name==name);
            deck=Part("cockpit_R");avionics=Part("cockpit_F");hub=Part("rotorhub");tailHub=Part("tailrotor");
            owners=new[]{Part("engine_L"),Part("engine_R")};
            engines=new TurbineEngine[2];
            for(int i=0;i<2;i++)engines[i]=Array.Find(turbines,e=>e && e.GetComponentInParent<UnitPart>(true)==owners[i]);
            lamps=a.GetComponentInChildren<NavLights>(true);
            tanks=a.GetComponentsInChildren<FuelTank>(true);
            tankParts=Array.ConvertAll(tanks,t=>t.GetComponentInParent<UnitPart>(true));
            rig=ControlRig.Fit(frame,a);
            var optics=a.GetComponentInChildren<TargetCam>(true);
            if(optics)
            {
                var view=a.gameObject.AddComponent<VideoDisplay>();
                view.nose=Part("turretMount");
                view.optics=optics;
            }
        }
        /// <summary>A wide face gets one part of its mesh for each picture. The new quads lie in the plane of the old one.</summary>
        void Cut(Renderer face,Vector3 centre,Quaternion turn,Vector2 size,int index)
        {
            Vector3 right=turn*Vector3.right,up=turn*Vector3.up,into=turn*Vector3.forward;
            int n=0;
            foreach(var p in Panes)if(p.face==index)n++;
            var verts=new Vector3[4*n];var normals=new Vector3[4*n];var uv=new Vector2[4*n];
            var mesh=new Mesh{name="UH1Y_"+"MFD"+(index+1),subMeshCount=n};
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
            drawnMeshes[index]=mesh;face.GetComponent<MeshFilter>().sharedMesh=mesh;face.sharedMaterials=set;
        }

        // References are taken while the aircraft is still one hierarchy. In flight the game unparents its parts.
        void Awake()
        {
            aircraft=GetComponent<Aircraft>();
            video=GetComponent<VideoDisplay>();
            faces=new[]{left,right,crewLeft,crewRight};
        }

        bool Mine=>aircraft && GameManager.GetLocalAircraft(out var local) && local==aircraft;

        void Begin()
        {
            Bind();
            for(int i=0;i<faces.Length;i++)if(faces[i])
            {
                centres[i]=faces[i].localBounds.center;
                Cut(faces[i],centres[i],Quaternion.identity,Size,i);
            }
            glass=new Face[Panes.Length];
            for(int i=0;i<glass.Length;i++)
                glass[i]=new Face{renderer=faces[Panes[i].face],pane=Panes[i],page=Panes[i].first,auto_=Auto(Panes[i])};

            readings=new GlassData();
            readings.speedLimit=readings.fastNow=315/3.6f;
            readings.loadLimit=2.3f;readings.massMax=8390;
            lanes=new Lane[Lanes];
            for(int i=0;i<Lanes;i++)
            {
                lane=lanes[i]=new Lane();
                lane.painter=new Thread(Paint){IsBackground=true,Name="UH1Y glass "+(i+1),Priority=System.Threading.ThreadPriority.BelowNormal};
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
        internal static void Draw(GlassCanvas panel,GlassData r,Page page)
        {
            if(page==Page.Strip || page==Page.Machine)panel.Canvas(GlassCanvas.StripW,GlassCanvas.StripH);
            else panel.Canvas(GlassCanvas.TallW,GlassCanvas.TallH);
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
            }
        }

        void LateUpdate()
        {
            if(aircraft && rig!=null && Camera.main && (Camera.main.transform.position-transform.position).sqrMagnitude<900)
                ControlRig.Move(rig,aircraft.GetInputs());
            if(!Mine){Seated=false;return;}
            bool inside=CameraStateManager.cameraMode==CameraMode.cockpit;
            var eye=Eye(inside);
            if(!inside && (!eye || !faces[0] || (eye.transform.position-faces[0].transform.position).sqrMagnitude>SeeOutside*SeeOutside)){Seated=false;return;}
            if(glass==null)Begin();
            Look(eye);
            bool online=LeftOnline;
            Letters.Light(lettering,online);
            foreach(var f in glass)if(f.material && !Online(f.pane.face) && !f.blank)
            {
                f.material.SetColor(Glow,Color.black);
                Show(f,Texture2D.blackTexture);
                Now(f);
            }
            bool seated=inside && online;
            // From outside the pages are drawn six times less often. All are due on the seat; one goes to the worker and one is uploaded per
            // frame as always, so all are new after some frames and no frame carries more than usual.
            if(seated && !Seated)Refresh();
            Seated=seated;
            TrackSelection();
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
        readonly bool[] looked=new bool[4];       // by face: it stands in the field of view and shows its front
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
                float edge=Size.magnitude*.5f,far=Mathf.Max(0,at.z);
                looked[i]=at.z>-edge && Mathf.Abs(at.x)-edge<far*wide && Mathf.Abs(at.y)-edge<far*high && Vector3.Dot(body.rotation*Vector3.forward,centre-from.position)>0;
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

        Unit lead;
        int selectedCount;
        bool visiting, savedAuto;
        Page savedPage;
        // A new designation borrows only the pilot's outboard right pane.
        // A pilot override lasts until the next designation. On clear restore
        // the previous page unless the pilot has already chosen another one.
        void TrackSelection()
        {
            if(!video || !aircraft.weaponManager)return;
            var list=aircraft.weaponManager.GetTargetList();
            int count=video.Available ? list.Count : 0;
            Unit next=count>0 ? list[0] : null;
            if(next==lead && count==selectedCount)return;
            lead=next;selectedCount=count;
            var f=glass[Own(3)];
            if(count>0)
            {
                if(!visiting || !f.auto_){savedPage=f.page;savedAuto=f.auto_;}
                visiting=true;f.page=Page.Camera;f.auto_=true;
            }
            else if(visiting)
            {
                if(f.auto_){f.auto_=savedAuto;f.page=savedPage;}
                visiting=false;
            }
            Now(f);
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
                if(!f.renderer || Busy(i) || f.rest>now || !Online(f.pane.face) && f.dark || Online(f.pane.face) && !f.dark && !inside && f.material && !looked[f.pane.face])continue;
                float late=(now-f.last)/Beat(f,inside);
                if(late>=1 && late>worst){worst=late;pick=i;}
            }
            if(pick<0)return;
            var face=glass[pick];
            if(face.auto_)Choose(face);
            lane.job=pick;lane.page=face.page;lane.sent=now;
            face.last=now;
            online=Online(face.pane.face);
            face.dark=!online;
            readings.dark=!online;
            if(online)
            {
                try{Sample(face.page,now);}
                catch(Exception e)
                {
                    if(!reported[(int)face.page]){Debug.LogError("UH1Y glass reading "+face.page+": "+e);reported[(int)face.page]=true;}
                    face.rest=now+Retry;return;
                }
            }else Lamps=0;
            lane.panel.hover=pick==aimed?finger:GlassKey.None;
            lane.panel.hint=legend>=0 && !face.pane.pages && aimed>=0 && face.pane.face==glass[aimed].pane.face?Legends[legend]:null;
            lane.target=face.picture?face.picture.GetRawTextureData<Color32>():default;lane.placed=false;
            Snapshot<GlassData>.Copy(readings,lane.data);
            lane.stage=1;
            lane.go.Set();
        }
        /// <summary>Hover page below 25 m/s with the rotors up, power page on the ground and in fast flight, until the pilot picks a page.</summary>
        void Choose(Face f)
        {
            // The outer page shows the picture of the targeting or landing camera while the game runs it.
            if(f.pane.first==Page.Systems){f.page=video && video.Available && (video.HasSelection || video.Running)?Page.Camera:Page.Systems;return;}
            float speed=aircraft.speed;
            bool hover=f.page==Page.Hover;
            hover=aircraft.radarAlt>1 && shafts.Length>0 && shafts[0] && shafts[0].GetRPMRatio()>.75f && speed<(hover?35:25);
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
                    Debug.LogError("UH1Y display page "+lane.page+" failed: "+lane.fault);
                }
                lane.fault=null;face.rest=Time.unscaledTime+Retry;lane.stage=0;
                return;
            }
            if(face.renderer && (lane.data.dark || Online(face.pane.face)))
            {
                if(!face.material)Connect(face,lane.panel.Width,lane.panel.Height);
                if(!lane.placed)
                {
                    var target=face.picture.GetRawTextureData<Color32>();
                    if(target.Length!=lane.panel.Pixels.Length)throw new InvalidOperationException("UH1Y page size on "+face.pane.name);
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
                foreach(var f in glass)if(f.page==Page.Camera && f.renderer && Online(f.pane.face) && (looked[f.pane.face] || (!f.pane.far && selectedCount>0)))return true;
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
                if(!Online(f.pane.face) || f.page!=Page.Camera || f.shown!=Page.Camera || f.blank || !f.picture)continue;
                if(f.feed!=video.Feed)f.last=Never;                 // title and mode belong to another picture: draw the page again now
                if(f.feed==0)continue;                              // it was drawn as OFF and has no reticle, so it gets no picture yet
                video.Compose(f.picture);Light(f,i);
                return;                                             // a second camera face takes the same picture with its next page
            }
        }

        // Lit material with an emission map, the two-keyword variant that the player build contains for native displays.
        static void Connect(Face face,int w,int h)
        {
            string name="UH1Y_"+face.pane.name;
            var tex=new Texture2D(w,h,TextureFormat.RGBA32,GlassCanvas.Mips,false)
            {
                name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4,mipMapBias=-.45f
            };
            var set=face.renderer.sharedMaterials;
            var mat=new Material(set[face.pane.slot]){name=name};
            var tint=new Color(.28f,.28f,.28f);                     // low reflectance keeps contrast against a bright sky
            mat.color=tint;
            if(mat.HasProperty("_BaseColor"))mat.SetColor("_BaseColor",tint);
            if(mat.HasProperty("_Smoothness"))mat.SetFloat("_Smoothness",.09f);
            if(!mat.HasProperty(Emission) || !mat.HasProperty(Glow))throw new InvalidOperationException("UH1Y display material has no emission: "+mat.shader.name);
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
            foreach(var mesh in drawnMeshes)if(mesh)Destroy(mesh);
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
            var touch=GlassKey.None;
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
                if(touch!=GlassKey.None)Press(face,touch);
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
            visiting=false;lead=null;selectedCount=0;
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

        // Bezel locations match Art/interior.py display(). Top and bottom legends are the actions.
        static readonly GlassKey[] Side={GlassKey.Systems,GlassKey.Eng,GlassKey.Stores,GlassKey.Nav,GlassKey.Pfd},
            Top={GlassKey.Pfd,GlassKey.Hover,GlassKey.Eng,GlassKey.Systems,GlassKey.Cam},
            Bottom={GlassKey.Dimmer,GlassKey.Brighter,GlassKey.Nav,GlassKey.Stores,GlassKey.Reset};
        static readonly string[] Legends=Name_();
        static string[] Name_()
        {
            var names=new string[Enum.GetValues(typeof(GlassKey)).Length];
            for(int i=0;i<names.Length;i++)
            {
                var t=(GlassKey)i;
                names[i]=t>=GlassKey.Pfd && t<=GlassKey.Ctrl?"PAGE "+GlassCanvas.Tabs_[t-GlassKey.Pfd]:t==GlassKey.Dimmer?"DIM":t==GlassKey.Brighter?"BRIGHT":t==GlassKey.RangeDown?"MAP RANGE -":t==GlassKey.RangeUp?"MAP RANGE +":
                    t==GlassKey.WeaponPrev?"WEAPON <":t==GlassKey.WeaponNext?"WEAPON >":t==GlassKey.Reset?"RESET PAGES":t==GlassKey.NavLights?"LIGHTS":t==GlassKey.Counter?"NEXT CM":t==GlassKey.Hold?"HOVER HOLD":t.ToString().ToUpperInvariant();
            }
            return names;
        }
        /// <summary>Picture under the ray and the key on it. Uses the generated face table and the page as it is drawn now.
        /// frame = GlassKey number of a raised key on the frame of a display, -1 for the glass itself.</summary>
        internal int HitTest(Ray ray,out GlassKey touch,out int frame)
        {
            touch=GlassKey.None;frame=-1;
            int hit=-1;float nearest=3f;                            // metres
            for(int i=0;i<faces.Length;i++)
            {
                if(!faces[i] || !Online(i))continue;
                var body=faces[i].transform;
                var turn=body.rotation;
                var into=turn*Vector3.forward;
                float den=Vector3.Dot(into,ray.direction);
                if(den<=.05f)continue;                              // seen from behind or edge on
                Vector3 centre=body.TransformPoint(centres[i]),right=turn*Vector3.right,up=turn*Vector3.up;
                float t=Vector3.Dot(centre-ray.origin,into)/den;
                if(t<=0 || t-.0185f/den>=nearest)continue;
                var p=ray.GetPoint(t)-centre;
                var size=Size;
                float x=Vector3.Dot(p,right),y=Vector3.Dot(p,up),u=x/size.x+.5f,v=y/size.y+.5f;
                // A cap may project onto the adjacent glass at a shallow angle.
                var cap=ray.GetPoint(t-.0185f/den)-centre;
                float capX=Vector3.Dot(cap,right),capY=Vector3.Dot(cap,up);
                bool keyBox=false;
                for(int k=-2;k<=2;k++)
                    keyBox|=Mathf.Abs(Mathf.Abs(capX)-size.x*.5f-.013f)<.008f && Mathf.Abs(capY-k*.036f)<.013f ||
                            Mathf.Abs(Mathf.Abs(capY)-size.y*.5f-.013f)<.007f && Mathf.Abs(capX-k*.043f)<.015f;
                if(!keyBox && t<nearest && u>=0 && u<1 && v>=0 && v<1)
                {
                    for(int k=0;k<glass.Length;k++)
                    {
                        var f=glass[k];
                        if(f.pane.face!=i || !f.pane.area.Contains(new Vector2(u,v)))continue;
                        nearest=t;hit=k;frame=-1;
                        touch=f.picture?GlassCanvas.Find(f.zones,f.zoneCount,(u-f.pane.area.x)/f.pane.area.width*f.picture.width,(v-f.pane.area.y)/f.pane.area.height*f.picture.height):GlassKey.None;
                    }
                    continue;
                }
                // The keys project 18.5 mm from the glass. Intersect at the cap plane,
                // otherwise oblique clicks hit the row immediately underneath the one in view.
                t-=.0185f/den;
                if(t<=0 || t>=nearest)continue;
                p=ray.GetPoint(t)-centre;x=Vector3.Dot(p,right);y=Vector3.Dot(p,up);
                for(int k=0;k<5;k++)
                {
                    bool side=Mathf.Abs(Mathf.Abs(x)-size.x*.5f-.013f)<.008f && Mathf.Abs(y-(k-2)*.036f)<.013f;
                    bool row=Mathf.Abs(Mathf.Abs(y)-size.y*.5f-.013f)<.007f && Mathf.Abs(x-(k-2)*.043f)<.015f;
                    if(!side && !row)continue;
                    touch=side?Side[k]:y>0?Top[k]:Bottom[k];
                    nearest=t;hit=3*i+(x>0?2:1);frame=(int)touch;break;
                }
            }
            return hit;
        }
        internal int HitTest(Ray ray,out GlassKey touch)=>HitTest(ray,out touch,out _);


        /// <summary>One press. Every aircraft action is the native call behind the matching key of the game.</summary>
        internal void Press(int index,GlassKey touch)
        {
            var f=glass[index];if(!Online(f.pane.face))return;
            Now(f);
            if(touch>=GlassKey.Pfd && touch<=GlassKey.Ctrl){if(f.pane.pages){f.page=Page.Flight+(touch-GlassKey.Pfd);f.auto_=false;}return;}
            switch(touch)
            {
                case GlassKey.RangeUp:range=Mathf.Min(320,range*2);Refresh();return;
                case GlassKey.RangeDown:range=Mathf.Max(10,range*.5f);Refresh();return;
                case GlassKey.Zoom:if(video)video.narrow=!video.narrow;return;
                case GlassKey.Reset:Restore();return;
                case GlassKey.Dimmer:brightness=Mathf.Max(0,brightness-1);Refresh();return;
                case GlassKey.Brighter:brightness=Mathf.Min(Levels.Length-1,brightness+1);Refresh();return;
            }
            if(!GameManager.flightControlsEnabled || !Mine)return;
            Operate(touch);
        }
    }
}

namespace UH1Y
{
    // Actions and readings. Everything here runs on the main thread, only for the local player's aircraft.
    public sealed partial class FlightDisplays
    {
        const float WeakPart=GlassData.Weak;
        static readonly AccessTools.FieldRef<FuelTank,bool>
            Leaking=AccessTools.FieldRefAccess<FuelTank,bool>("isLeaking"),Burning=AccessTools.FieldRefAccess<FuelTank,bool>("onFire");
        static readonly AccessTools.FieldRef<TurbineEngine,float> FlowMax=AccessTools.FieldRefAccess<TurbineEngine,float>("maxFuelConsumption"),
            Wear=AccessTools.FieldRefAccess<TurbineEngine,float>("condition");
        static readonly AccessTools.FieldRef<TurbineEngine,bool> Working=AccessTools.FieldRefAccess<TurbineEngine,bool>("operable");
        static readonly AccessTools.FieldRef<Weapon,Hardpoint> Pylon=AccessTools.FieldRefAccess<Weapon,Hardpoint>("hardpoint");
        static readonly AccessTools.FieldRef<NavLights,bool> LampsOn=AccessTools.FieldRefAccess<NavLights,bool>("isOn");
        static readonly AccessTools.FieldRef<Radar,float> Cone=AccessTools.FieldRefAccess<Radar,float>("radarCone");   // degrees to each side

        Radar scanner;
        UnitPart[] pieces;
        SwashRotor[] blades;
        float nominalBlade;
        readonly List<Airbase> home=new List<Airbase>(),fields=new List<Airbase>();
        readonly List<MissionPosition.PositionResult> goals=new List<MissionPosition.PositionResult>();
        readonly Dictionary<UnitDefinition,float> reach=new Dictionary<UnitDefinition,float>();
        float nextHealth,nextMap,nextFuel,nextStores,nextBases,nextClock;
        int minute=-1,healthKey=-1;
        float burn,lastBurn;                                        // smoothed fuel flow, kg/s

        void Bind()
        {
            var byName=new Dictionary<string,UnitPart>();
            foreach(var part in parts)if(part)byName[part.name]=part;
            byName["UH1Y"]=GetComponent<UnitPart>();
            pieces=new UnitPart[GlassData.Pieces*2];
            for(int i=0;i<GlassData.Pieces;i++)
            {
                string name=GlassCanvas.Plan[i].part;
                bool pair=GlassCanvas.Pair(name);
                byName.TryGetValue(pair?name+"L":name,out pieces[i]);
                byName.TryGetValue(pair?name+"R":name,out pieces[i+GlassData.Pieces]);
                if(!pieces[i] || !pieces[i+GlassData.Pieces])Debug.LogWarning("UH1Y missing cockpit plan part "+name);
            }
            if(shafts.Length>0 && shafts[0])
            {
                blades=Fields.Get<SwashRotor[]>(shafts[0],"rotors");
                nominalBlade=Fields.Get<float>(shafts[0],"bladeLength");
            }
        }
        // ---- actions ----
        static readonly AccessTools.FieldRef<PilotPlayerState,bool> ThrottleUsed=AccessTools.FieldRefAccess<PilotPlayerState,bool>("hasUsedThrottle");
        static readonly AccessTools.FieldRef<PilotPlayerState,Action<bool>> FirstThrottle=AccessTools.FieldRefAccess<PilotPlayerState,Action<bool>>("OnFirstThrottleUse");
        void Operate(GlassKey touch)
        {
            var arms=aircraft.weaponManager;
            switch(touch)
            {
                case GlassKey.NavLights:aircraft.ToggleNavLights();return;
                case GlassKey.Radar:if(aircraft.radar)aircraft.CmdToggleRadar();return;
                case GlassKey.Hold:{var filter=aircraft.GetControlsFilter();if(filter)filter.ToggleAutoHover();return;}
                case GlassKey.Counter:if(aircraft.countermeasureManager.GetActiveCountermeasure())aircraft.countermeasureManager.NextCountermeasure();return;
                case GlassKey.WeaponPrev:arms.PreviousWeaponStation();return;
                case GlassKey.WeaponNext:arms.NextWeaponStation();return;
                case GlassKey.Ignition:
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
            int station=touch-GlassKey.Station0;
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
            if(now>=nextMap && (page==Page.Map || r.markCount==0)){nextMap=now+.2f;SampleMap(r,now);}
            Carry(r);
            if(first)Steer(r);
            if(now>=nextHealth){nextHealth=now+.25f;SampleHealth(r);}
            Alert(r);
        }

        float lastFlight=-1;
        void SampleFlight(GlassData r,float now)
        {
            var frame=transform;
            float sx=frame.right.y,sy=frame.up.y,h=Mathf.Sqrt(sx*sx+sy*sy);
            r.sine=h>.0001f?sx/h:0;r.cosine=h>.0001f?sy/h:1;
            r.pitch=Mathf.Asin(Mathf.Clamp(frame.forward.y,-1,1))*Mathf.Rad2Deg;
            r.heading=frame.eulerAngles.y;
            var v=aircraft.rb?aircraft.rb.linearVelocity:Vector3.zero;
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
            r.g=Vector3.Dot(aircraft.accel+Vector3.up,frame.up);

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
        void SampleDrive(GlassData r)
        {
            r.flow=r.power=0;
            if(engineStart<0)engineStart=Time.timeSinceLevelLoad;
            for(int i=0;i<Slots.Length;i++)
            {
                ref var e=ref r.engines[i];
                var turbine=engines[i];var part=owners[i];
                float old=e.egt;
                if(!turbine || !part || part.IsDetached()){e=new GlassData.Engine{gone=true};continue;}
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
            r.powerMax=2684;
            for(int i=0;i<2;i++)
            {
                ref var o=ref r.rotors[i];
                UnitPart p=i==0?hub:tailHub;
                o.gone=!p || p.IsDetached() || (i==0?shafts.Length==0 || !shafts[0]:!tail);
                o.rpm=o.gone?0:i==0?shafts[0].GetRPM():tail.GetRPM()*Airframe.TailVisualRpm/Airframe.TailRpm;
                o.speed=o.rpm/(i==0?Airframe.MainRpm:Airframe.TailVisualRpm);
                o.stopped=o.speed<.05f;o.blades=o.gone?0:1;
            }
            if(blades!=null && nominalBlade>0)
                for(int i=0;i<blades.Length && i<4;i++)
                {
                    r.span[i]=blades[i]?Mathf.Clamp01(blades[i].GetLength()/nominalBlade):0;
                    r.rotors[0].blades=Mathf.Min(r.rotors[0].blades,r.span[i]);
                }
        }

        void SampleControls(GlassData r)
        {
            for(int i=0;i<2;i++)
            {
                float hp=GlassCanvas.Part(r,"shoulder_",i==1);
                r.doors[i]=hp<0?-1:Mathf.Clamp01((80-hp)/45)*.32f;
            }
            r.navLights=lamps && LampsOn(lamps);
            r.radarFitted=aircraft.radar;r.radar=aircraft.radar && aircraft.radar.activated;
            r.radarRange=r.radarCone=0;r.jammed=false;
            if(r.radar)
            {
                if(!scanner)scanner=aircraft.radar as Radar;
                r.radarRange=aircraft.radar.GetRadarRange();
                if(scanner){r.radarCone=Cone(scanner);r.jammed=scanner.IsJammed();}
            }
            var c=aircraft.GetInputs();
            if(c!=null){r.stickPitch=-c.pitch;r.stickRoll=c.roll;r.pedal=c.yaw;r.throttle=c.throttle;}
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

        void SampleFuel(GlassData r)
        {
            r.fuelKg=r.fuelMax=0;r.leak=false;r.tankCount=tanks.Length;
            for(int i=0;i<tanks.Length;i++)
            {
                var t=tanks[i];
                bool gone=!t || !tankParts[i] || tankParts[i].IsDetached();
                r.tanks[i]=new GlassData.Tank{name=gone?r.tanks[i].name:tankParts[i].gameObject==gameObject?"UH1Y":tankParts[i].name,gone=gone,level=gone?0:t.fuelMass,capacity=gone?1:t.GetCapacity()};
                if(gone)continue;
                r.fuelKg+=t.fuelMass;r.fuelMax+=t.GetCapacity();
                r.leak|=Leaking(t)||Burning(t);
            }
            r.fuel=r.fuelMax>0?r.fuelKg/r.fuelMax:0;
            r.mass=aircraft.GetMass();
        }

        void StoreShape(int set,float length,float mass){foreach(var l in lanes)l.panel.StoreShape(set,length,mass);}
        void SampleStores(GlassData r)
        {
            var arms=aircraft.weaponManager;
            var current=arms.currentWeaponStation;
            r.stationCount=0;
            foreach(var s in aircraft.weaponStations)
            {
                if(r.stationCount==r.stations.Length)break;
                var info=s.WeaponInfo;
                r.stations[r.stationCount++]=new GlassData.Station{name=info?string.IsNullOrEmpty(info.shortName)?info.weaponName:info.shortName:"---",
                    left=s.Ammo,full=Mathf.Max(s.Ammo,s.FullAmmo),active=s==current,range=info?info.targetRequirements.maxRange:0};
            }
            var sets=arms.hardpointSets;
            r.rackCount=Mathf.Min(sets.Length,r.racks.Length);
            for(int i=0;i<r.rackCount;i++)
            {
                var k=new GlassData.Rack{name=sets[i].name,gone=sets[i].hardpoints.Count>0};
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

        void SampleTargets(GlassData r)
        {
            var hq=aircraft.NetworkHQ;
            var list=aircraft.weaponManager.GetTargetList();
            var own=aircraft.transform.GlobalPosition();
            r.targetCount=0;r.targetTotal=list.Count;r.lased=false;
            var pace=aircraft.rb?aircraft.rb.linearVelocity:Vector3.zero;
            foreach(var unit in list)
            {
                if(r.targetCount==r.targets.Length)break;
                if(!unit || !hq || !hq.TryGetKnownPosition(unit,out var spot))continue;
                var d=spot-own;
                // Speed and heading only while the data link sees the unit, as on the screen of the game.
                bool fresh=hq.IsTargetPositionAccurate(unit,20f);
                float away=Mathf.Sqrt(d.x*d.x+d.y*d.y+d.z*d.z),closure=away>1?Vector3.Dot(pace-(fresh && unit.rb?unit.rb.linearVelocity:Vector3.zero),new Vector3(d.x,d.y,d.z)/away):0;
                if(r.targetCount==0)r.lased=hq.IsTargetLased(unit);
                r.targets[r.targetCount++]=new GlassData.Target{name=unit.definition.unitName,hostile=unit.NetworkHQ!=hq,
                    bearing=Mathf.Repeat(Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg,360),range=Mathf.Sqrt(d.x*d.x+d.z*d.z),height=spot.y,speed=fresh?unit.speed:float.NaN,heading=unit.transform.eulerAngles.y,closure=closure,fresh=fresh};
            }
        }

        GlobalPosition charted;                                     // where the aircraft was when the marks were last moved
        /// <summary>Between two scans the map glides on: the marks move by the way that the aircraft has flown since.</summary>
        void Carry(GlassData r)
        {
            var own=aircraft.transform.GlobalPosition();
            float east=own.x-charted.x,north=own.z-charted.z;
            charted=own;
            for(int i=0;i<r.markCount;i++){r.marks[i].x-=east;r.marks[i].z-=north;}
        }
        void SampleMap(GlassData r,float now)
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
            foreach(var b in home)Base(r,b,own,GlassData.Kind.Base);
            foreach(var b in fields)Base(r,b,own,GlassData.Kind.Field);
            for(int i=0;i<goals.Count && i<16;i++)
            {
                var d=goals[i].Position-own;
                Mark(r,new GlassData.Mark{x=d.x,z=d.z,kind=GlassData.Kind.Waypoint});
            }
            var targets=aircraft.weaponManager.GetTargetList();
            foreach(var pair in hq.trackingDatabase)
            {
                var track=pair.Value;
                if(!track.TryGetUnit(out var unit) || !unit || unit.disabled || unit.NetworkHQ==hq || !Kind(unit,out var kind))continue;
                r.hostiles++;
                var d=track.GetPosition()-own;
                bool ground=kind!=GlassData.Kind.Air && kind!=GlassData.Kind.Missile;
                Mark(r,new GlassData.Mark{x=d.x,z=d.z,kind=kind,heading=unit.transform.eulerAngles.y,stale=!track.Observed(),selected=targets.Contains(unit),
                    weapon=ground?Reach(unit):0,radar=ground && unit.radar && unit.radar.activated?unit.radar.GetRadarRange():0});
            }
            foreach(var unit in UnitRegistry.allUnits)
            {
                if(!unit || unit.disabled || unit==aircraft || unit.NetworkHQ!=hq || !Kind(unit,out var kind))continue;
                r.friends++;
                if(kind==GlassData.Kind.Missile)continue;
                var d=unit.transform.GlobalPosition()-own;
                Mark(r,new GlassData.Mark{x=d.x,z=d.z,kind=GlassData.Kind.Friend,heading=unit.transform.eulerAngles.y});
            }
        }
        static void Mark(GlassData r,in GlassData.Mark m){if(r.markCount<r.marks.Length)r.marks[r.markCount++]=m;}
        static void Base(GlassData r,Airbase b,GlobalPosition own,GlassData.Kind kind)
        {
            if(!b)return;
            var d=b.center.GlobalPosition()-own;
            float heading=0;
            if(b.runways!=null && b.runways.Length>0 && b.runways[0].Start && b.runways[0].End)
            {
                var line=b.runways[0].End.position-b.runways[0].Start.position;
                heading=Mathf.Atan2(line.x,line.z)*Mathf.Rad2Deg;
            }
            Mark(r,new GlassData.Mark{x=d.x,z=d.z,kind=kind,heading=heading,name=b.SavedAirbase?.DisplayName});
        }
        static bool Kind(Unit unit,out GlassData.Kind kind)
        {
            kind=unit is Aircraft?GlassData.Kind.Air:unit is Missile?GlassData.Kind.Missile:unit is Ship?GlassData.Kind.Ship:GlassData.Kind.Ground;
            return kind!=GlassData.Kind.Ground || unit is GroundVehicle;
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
        void Steer(GlassData r)
        {
            r.steer=0;r.cue=r.climbCue=false;r.steerName=null;
            var own=aircraft.transform.GlobalPosition();
            float bank=Mathf.Atan2(-r.sine,r.cosine)*Mathf.Rad2Deg,turn;
            if(r.targetCount>0)
            {
                r.steer=1;r.steerName=r.targets[0].name;r.bearing=r.targets[0].bearing;r.range=r.targets[0].range;
                turn=Mathf.DeltaAngle(r.track,r.bearing);
            }
            else if(Runway(r,own))turn=Mathf.DeltaAngle(r.track,r.course)+Mathf.Clamp(r.localizer*6,-35,35);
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
        bool Runway(GlassData r,GlobalPosition own)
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
                case "UH1Y":return "FUSELAGE";case "cockpit_R":return "DECK";case "cockpit_F":return "AVIONICS";
                case "turretMount":return "SIGHT";case "canopyframe":return "CANOPY";case "weaponbay_":return "FUEL BAY";
                case "shoulder_":return "DOOR";case "wing_":return "STUB";case "wingtip_":return "RACK";case "engine_":return "ENGINE";
                case "intake_":return "INLET";case "exhaust_":return "EXHAUST";case "elevator_":return "STAB";
                case "tail_F":return "BOOM";case "tail_R":return "TAIL";case "rotorhub":return "MAST";case "tailrotor":return "TAIL ROTOR";
                default:return part.ToUpperInvariant();
            }
        }
        void SampleHealth(GlassData r)
        {
            int n=GlassData.Pieces,key=17;
            r.lost=r.damaged=0;
            for(int i=0;i<2*n;i++)
            {
                var part=pieces[i];
                float hp=!part || part.IsDetached()?-1:Mathf.Clamp(part.hitPoints,0,100);
                r.health[i]=hp;
                if(i>=n && pieces[i-n]==part && !GlassCanvas.Pair(GlassCanvas.Plan[i-n].part))continue;        // single piece on the centre line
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
                if(o.gone || o.blades<.99f)Fault(r,(i==0?"MAIN":"TAIL")+" ROTOR "+(o.gone?"LOST":"BLADES "+Mathf.FloorToInt(o.blades*100)+"%"),o.gone || o.blades<.7f?2:1);
            }
            if(r.leak)Fault(r,"FUEL LEAK",2);
            for(int pass=0;pass<2;pass++)
                for(int i=0;i<2*n;i++)
                {
                    int k=i%n;float hp=r.health[i];
                    string part=GlassCanvas.Plan[k].part;
                    bool single=!GlassCanvas.Pair(part);
                    if(i>=n && single || (pass==0?hp>=0:hp<0 || hp>=WeakPart))continue;
                    string name=(single?"":i<n?"L ":"R ")+PieceName(part);
                    Fault(r,pass==0?name+" LOST":name+" "+Mathf.CeilToInt(hp)+"%",pass==0?2:1);
                }
            if(r.faultMore>0)r.faults[r.faults.Length-1]="+ "+(r.faultMore+1)+" MORE";
        }
        static void Fault(GlassData r,string text,int level)
        {
            int last=r.faults.Length-1;
            if(r.faultCount>last){r.faultMore++;r.faultLevel[last]=Mathf.Max(r.faultLevel[last],level);return;}
            r.faults[r.faultCount]=text;r.faultLevel[r.faultCount++]=level;
        }

        void Alert(GlassData r)
        {
            bool air=r.agl>1 && !r.cold;
            bool fail=r.engines[0].gone||r.engines[1].gone||r.engines[0].failed||r.engines[1].failed;
            bool low=r.moving && r.agl<15 && r.climb<-1;
            bool limit=r.g>r.loadLimit;
            r.alertLevel=2;
            if(r.missiles>0)r.alert="MISSILE INBOUND";
            else if(r.rotors[0].gone)r.alert="MAIN ROTOR LOST";
            else if(r.rotors[1].gone)r.alert="TAIL ROTOR LOST";
            else if(fail)r.alert="ENGINE FAILURE";
            else if(air && r.rotors[0].speed<.88f)r.alert="LOW ROTOR RPM";
            else if(air && r.rotors[1].speed<.7f)r.alert="LOW TAIL RPM";
            else if(air && r.agl<24 && r.climb<-4)r.alert="SINK RATE";
            else if(r.speed>r.speedLimit)r.alert="OVERSPEED";
            else if(limit)r.alert="G LIMIT";
            else
            {
                r.alertLevel=1;
                if(r.leak)r.alert="FUEL LEAK";
                else if(r.faultCount>0)r.alert=r.faults[0];
                else if(r.fuel<.2f && r.fuelMax>0)r.alert="LOW FUEL";
                else if(low)r.alert="LOW ALTITUDE";
                else if(r.mass>r.massMax)r.alert="GROSS WEIGHT";
                else{r.alert=null;r.alertLevel=0;}
            }
            Lamps=r.cautions=(r.alertLevel==2?1:0)|(r.alertLevel==1?2:0)|(fail?4:0)|(low?GlassData.LowAltitude:0)|(limit?GlassData.LoadLimit:0);
        }
    }
}
