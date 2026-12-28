// Cockpit instruments that sit beside the game's own tactical displays. Each
// sheet is drawn away from the main thread and shown on fixed panel faces.
// No secondary camera, no HUD or input changes.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MIG35.Runtime
{
    internal sealed class MIG35Instruments116 : MonoBehaviour
    {
        // One page, its picture and the values it was drawn from.
        sealed class Sheet
        {
            readonly PagePress press;
            readonly Action<InstrumentPanel> page;
            readonly float period;
            FlightState drawn;
            float due;
            internal readonly Texture2D Texture;
            internal readonly Material Material;

            internal Sheet(string name,int width,int height,float period,Shader shader,Action<InstrumentPanel,FlightState> draw)
            {
                press=new PagePress(new InstrumentPanel(width,height));
                Texture=press.Sheet("MIG35 "+name);
                Material=Face("MIG35 "+name,Texture,shader);
                this.period=period;
                page=panel=>draw(panel,drawn);
            }
            internal bool Collect()=>press.Collect();
            internal bool Waiting(float time)=>press.Ready && time>=due;
            internal void Start(in FlightState now,float time)
            {
                drawn=now;due=time+period;
                press.Start(Texture,page);
            }
            internal void Release() { UnityEngine.Object.Destroy(Texture);UnityEngine.Object.Destroy(Material); }
        }

        Aircraft aircraft;
        readonly IEngine[] engines = new IEngine[2];
        readonly UnitPart[] engineParts = new UnitPart[2];
        readonly LandingGear[] legs = new LandingGear[3]; // nose, port, starboard
        bool failedLeft=false,failedRight=false;
        MeshRenderer faces;
        Mesh mesh;
        Sheet[] sheets;
        int turn;
        float nextLight;
        Texture2D captions;
        Material captionInk;

        internal static void Bind(Aircraft a)
        {
            if (!Plugin.Owned(a) || !a.cockpit || a.cockpit.GetComponent<MIG35Instruments116>()) return;
            var panel = a.cockpit.transform.Find("MIG35_Visual_cockpit");
            if (!panel) return;
            var r = a.cockpit.gameObject.AddComponent<MIG35Instruments116>();
            r.aircraft = a;
            r.WatchEngines();
        }

        void WatchEngines()
        {
            // Match the native fan bindings. The left Turbojet is on the aircraft root
            // at x=0, while the right Turbojet is on the MIG35_Engine_R UnitPart.
            foreach (var e in aircraft.engineStates)
            {
                if (!(e is Component c) || !c) continue;
                int side=c.name=="MIG35_Engine_R"?1:0;
                engines[side]=e;
                engineParts[side]=c.GetComponentInParent<UnitPart>();
            }
            // Listen before the pilot first enters cockpit view. Show actual RPM during
            // spool-down while independently annunciating the native failure event.
            if (engines[0]!=null) engines[0].OnEngineDisable+=LeftFailed;
            if (engines[1]!=null) engines[1].OnEngineDisable+=RightFailed;
        }
        void LeftFailed(){ failedLeft=true; }
        void RightFailed(){ failedRight=true; }

        static Material Face(string name,Texture texture,Shader shader)
        {
            var m=new Material(shader){name=name,mainTexture=texture,color=Color.white};
            if (m.HasProperty("_RendererColor")) m.SetColor("_RendererColor",Color.white);
            if (m.HasProperty("_Flip")) m.SetVector("_Flip",Vector4.one);
            m.SetFloat("unity_GUIZTestMode",(float)CompareFunction.LessEqual);
            return m;
        }

        void Initialize()
        {
            var shader = Shader.Find("Sprites/Default");
            if (!shader || !shader.isSupported) shader = Shader.Find("UI/Default");
            if (!shader || !shader.isSupported) throw new InvalidOperationException("No supported display shader");
            sheets=new[]{
                new Sheet("centre display",InstrumentPanel.PrimaryWidth,InstrumentPanel.PrimaryHeight,.06f,shader,(p,s)=>p.Primary(s)),
                new Sheet("annunciators",InstrumentPanel.MonitorWidth,InstrumentPanel.MonitorHeight,.18f,shader,(p,s)=>p.Monitors(s))
            };
            // All coordinates below are measured in the authored aircraft frame. The cockpit part's
            // origin is (0, .65, 5.8). Its local origin stays fixed even after the native joints flex.
            var go = new GameObject("MIG35_Instruments116"){layer=14};
            go.transform.SetParent(transform.Find("MIG35_Visual_cockpit"),false);
            go.transform.localPosition = -new Vector3(0,.65f,5.8f);
            BuildFaces(shader);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            faces=go.AddComponent<MeshRenderer>();
            faces.enabled=false;
            faces.sharedMaterials=Materials();
            faces.shadowCastingMode=ShadowCastingMode.Off;
            faces.receiveShadows=false;
            faces.lightProbeUsage=LightProbeUsage.Off;
            faces.reflectionProbeUsage=ReflectionProbeUsage.Off;
            // Keep the N/L/R labels correct even when a missing gear can no longer
            // be located, or the aircraft was initialized with the wheels folded.
            foreach (var p in aircraft.partLookup)
                if (p && p.parentUnit==aircraft)
                    foreach (var g in p.GetComponentsInChildren<LandingGear>(true))
                        if(g) switch(g.name)
                        {
                            case "gear_F": legs[0]=g; break;
                            case "gear_L_sprung": legs[1]=g; break;
                            case "gear_R_sprung": legs[2]=g; break;
                        }
            Plugin.Log.LogInfo($"MiG-35 secondary instruments bound, engines {engines[0]!=null}/{engines[1]!=null}, gear N/L/R {legs[0]!=null}/{legs[1]!=null}/{legs[2]!=null}.");
        }

        Material[] Materials()
        {
            var list=new List<Material>();
            foreach (var s in sheets) list.Add(s.Material);
            list.Add(captionInk);
            return list.ToArray();
        }

        void OnDisable(){if (faces) faces.enabled=false;}
        void OnDestroy()
        {
            if (engines[0]!=null) engines[0].OnEngineDisable-=LeftFailed;
            if (engines[1]!=null) engines[1].OnEngineDisable-=RightFailed;
            if (faces) Destroy(faces.gameObject);
            if (mesh) Destroy(mesh);
            if (sheets!=null) foreach (var s in sheets) s?.Release();
            if (captions) Destroy(captions);
            if (captionInk) Destroy(captionInk);
        }

        void LateUpdate()
        {
            try
            {
                var cam=SceneSingleton<CameraStateManager>.i;
                if (!cam || !aircraft || cam.followingUnit!=aircraft || cam.currentState!=cam.cockpitState ||
                    !GameManager.GetLocalAircraft(out var local) || local!=aircraft || aircraft.disabled || !aircraft.cockpit ||
                    aircraft.cockpit.IsDetached() || aircraft.HasEjected() || !aircraft.CockpitRB())
                {
                    if (faces && faces.enabled) faces.enabled=false;
                    return;
                }
                if (!faces) Initialize();
                float time=Time.time;
                // One finished picture goes to the graphics card in a frame, the sheets in turn.
                for (int i=0;i<sheets.Length;i++)
                {
                    int k=(turn+i)%sheets.Length;
                    if (!sheets[k].Collect()) continue;
                    turn=k+1;
                    break;
                }
                FlightState now=default;
                bool read=false;
                foreach (var s in sheets)
                {
                    if (!s.Waiting(time)) continue;
                    if (!read) { now=Read(); read=true; }
                    s.Start(now,time);
                }
                if (time>=nextLight) { nextLight=time+1; Lamps(); }
                faces.enabled=true;
            }
            catch (Exception e)
            {
                enabled=false;
                if (faces) faces.enabled=false;
                Plugin.Log.LogError("MiG-35 secondary instrument display disabled: "+e);
            }
        }

        // Painted faces take their light from the day, then from the panel lamps.
        void Lamps()
        {
            var level=NetworkSceneSingleton<LevelInfo>.i;
            if (!level) return;
            float hour=level.timeOfDay;
            float dark=Mathf.Max(Mathf.InverseLerp(7f,5.5f,hour),Mathf.InverseLerp(16.5f,18.2f,hour));
            float ink=Mathf.Lerp(1f,.5f,dark);
            captionInk.color=new Color(ink,ink,ink,1);
        }

        readonly List<Vector3> positions = new List<Vector3>();
        readonly List<Vector2> tex = new List<Vector2>();
        readonly List<Color32> tints = new List<Color32>();
        List<int>[] parts;
        Vector3 origin,up,axisX;
        const float UnitScale=.001f; // local drawing units are mm

        void V(float x,float y,Vector2 uv,Color32 tint)
        {
            positions.Add(origin+(axisX*x+up*y)*UnitScale);tex.Add(uv);tints.Add(tint);
        }
        void Quad(int part,float x,float y,float w,float h,Rect uv,Color32 tint)
        {
            int i=positions.Count;
            V(x-w*.5f,y-h*.5f,new Vector2(uv.xMin,uv.yMin),tint);V(x+w*.5f,y-h*.5f,new Vector2(uv.xMax,uv.yMin),tint);
            V(x+w*.5f,y+h*.5f,new Vector2(uv.xMax,uv.yMax),tint);V(x-w*.5f,y+h*.5f,new Vector2(uv.xMin,uv.yMax),tint);
            parts[part].AddRange(new[]{i,i+2,i+1,i,i+3,i+2});
        }
        // A rectangle of a sheet, given in the drawing's own units.
        void Window(int part,float x,float y,float w,float h,float u,float v,float uw,float vh)
        {
            var t=sheets[part].Texture;
            float a=4f/3/t.width,b=4f/3/t.height;
            Quad(part,x,y,w,h,new Rect(u*a,v*b,uw*a,vh*b),White);
        }
        static readonly Color32 White=new Color32(255,255,255,255);

        void Plane(Vector3 center,Vector3 vertical,float depth)
        {
            up=vertical;
            axisX=Vector3.right;
            origin=center+Vector3.Cross(up,Vector3.right)*(depth+.00055f);
        }
        static readonly Vector3 ConsoleTop=new Vector3(0,-.036f,1.16f).normalized;
        void ConsolePage(int part)
        {
            Plane(new Vector3(-.465f,.627f,5.460f),ConsoleTop,.0045f);
            // Looking left, forward is the reader's right, outboard is up.
            axisX=ConsoleTop;up=Vector3.left;
            Window(part,0,0,138,126,0,0,414,378);
        }
        // Mesh space has the same authoring offset as the cockpit. Relative
        // to the cockpit the LCD plane starts at (0, -.088, .520) metres.
        static readonly Vector3 PanelCentre = new Vector3(0,.562f,6.320f);
        static readonly Vector3 PanelUp = new Vector3(0,.834251f,.551385f);
        static readonly string[] UpperRow={"HOME","NAV","SYS","FLT","ENG","STAT"};
        static readonly string[] LowerRow={"PREV","NEXT","SWAP","BOTH","DIM","BRT"};
        static readonly string[] PortRow={"NAV","SYS","FLT","ENG"};
        static readonly string[] StbdRow={"STAT","FUEL","SWAP","HOME"};
        static readonly string[] DataKeys={
            "1","2","3","N","4","5","6","E","7","8","9","S",
            "-","0","+","W","CLR",".","/","ENT"
        };
        void Lay(Shader shader)
        {
            Plane(PanelCentre,PanelUp,.0064f);Window(0,0,4,231,219,0,0,693,657);
            float lamp=InstrumentPanel.LampY,strip=InstrumentPanel.StripY;
            Plane(PanelCentre+PanelUp*.144f-Vector3.right*.235f,PanelUp,.0032f);Window(1,0,0,136,23.5f,0,lamp,408,70.5f);
            Plane(PanelCentre+PanelUp*.144f+Vector3.right*.235f,PanelUp,.0032f);Window(1,0,0,136,23.5f,420,lamp,408,70.5f);
            Plane(PanelCentre,PanelUp,.0032f);
            Window(1,-88,162,28,19.33f,0,strip+3,84,58);Window(1,88,162,28,19.33f,528,strip+3,84,58);
            Window(1,0,162,108,22,144,strip,324,66);
            ConsolePage(1);
            Captions(shader);
        }

        // Engraved captions. Dark filling on the pale caps, white on the plates.
        struct Caption { public string text; public float x,y,height,depth; public bool dark; }
        void Captions(Shader shader)
        {
            var list=new List<Caption>();
            void Add(float x,float y,float height,string text,float depth,bool dark)=>
                list.Add(new Caption{text=text,x=x,y=y,height=height,depth=depth,dark=dark});
            for(int s=-1;s<=1;s+=2)
            {
                float x=s*286;
                for(int i=0;i<6;i++)
                {
                    float px=x+190.47424f*(i/5f-.5f);
                    Add(px,73.2416f,3.5f,UpperRow[i],.0123f,true);
                    Add(px,-73.2416f,3.5f,LowerRow[i],.0123f,true);
                }
                for(int i=0;i<4;i++)
                {
                    float py=93.13024f*(.5f-i/3f);
                    Add(x-132.672f,py,2.6f,PortRow[i],.0123f,true);
                    Add(x+132.672f,py,2.6f,StbdRow[i],.0123f,true);
                }
                Add(x-132.672f,-73.2416f,5,"-",.0123f,true);
                Add(x+132.672f,-73.2416f,5,"+",.0123f,true);
            }
            for(int i=0;i<20;i++)
                Add((i%4-1.5f)*20,-147-22*(i/4),i==16||i==19?3.3f:4.6f,DataKeys[i],.0123f,true);
            Add(-365,168,3.8f,"UP",-.0019f,false);
            Add(-365,113,3.8f,"DN",-.0019f,false);
            Add(-235,165,3.6f,"CAUTION",.001f,false);
            Add(235,165,3.6f,"STATUS",.001f,false);

            var words=new string[list.Count];
            for(int i=0;i<words.Length;i++) words[i]=list[i].text;
            var places=new Rect[words.Length];
            var panel=new InstrumentPanel(InstrumentPanel.PlacardWidth,InstrumentPanel.PlacardHeight);
            panel.Placards(words,places);
            captions=new Texture2D(panel.Width,panel.Height,TextureFormat.RGBA32,true)
                {name="MIG35 panel captions",filterMode=FilterMode.Trilinear,anisoLevel=8,wrapMode=TextureWrapMode.Clamp,mipMapBias=-.6f};
            captions.SetPixels32(panel.Pixels);captions.Apply(true,true);
            captionInk=Face("MIG35 panel captions",captions,shader);
            Color32 dark=Ink(24,28,30),pale=Ink(188,189,178);
            for(int i=0;i<words.Length;i++)
            {
                var c=list[i];var p=places[i];
                float mm=c.height/InstrumentPanel.CapPixels;
                Plane(PanelCentre,PanelUp,c.depth);
                Quad(sheets.Length,c.x,c.y,p.width*mm,p.height*mm,
                    new Rect(p.x/panel.Width,p.y/panel.Height,p.width/panel.Width,p.height/panel.Height),c.dark?dark:pale);
            }
        }
        static Color32 Ink(byte r, byte g, byte b)
        {
            Color c = new Color32(r,g,b,255);
            return QualitySettings.activeColorSpace==ColorSpace.Linear?c.linear:c;
        }
        void BuildFaces(Shader shader)
        {
            parts=new List<int>[sheets.Length+1];
            for (int i=0;i<parts.Length;i++) parts[i]=new List<int>();
            Lay(shader);
            int used=parts[sheets.Length].Count>0?parts.Length:sheets.Length;
            mesh = new Mesh {name="MIG35 live panel faces",subMeshCount=used};
            mesh.SetVertices(positions);mesh.SetUVs(0,tex);mesh.SetColors(tints);
            for (int i=0;i<used;i++) mesh.SetTriangles(parts[i],i,false);
            mesh.RecalculateBounds();
            positions.Clear();tex.Clear();tints.Clear();parts=null;
        }

        float Rpm(int side)
        {
            var part=engineParts[side];
            if (!(engines[side] is Component c) || !c || (part && part.IsDetached())) return float.NaN;
            float r=engines[side].GetRPMRatio();
            return float.IsInfinity(r)?float.NaN:r;
        }
        FlightState Read()
        {
            var a=aircraft;var t=a.cockpit.transform;
            var input=a.GetInputs();
            var level=NetworkSceneSingleton<LevelInfo>.i;
            var gs=a.gearState;
            var angles=t.eulerAngles;
            return new FlightState
            {
                heading=angles.y,kmh=a.speed*3.6f,altitude=a.GlobalPosition().y,
                pitch=-Mathf.DeltaAngle(0,angles.x),bank=-Mathf.DeltaAngle(0,angles.z),climb=a.CockpitRB().linearVelocity.y,
                load=Vector3.Dot(a.accel+Vector3.up,t.up),brake=input==null?float.NaN:input.brake,
                fuel=a.GetFuelLevel(),fuelKg=a.GetFuelQuantity(),rpmL=Rpm(0),rpmR=Rpm(1),
                hour=level?level.timeOfDay:float.NaN,failL=failedLeft,failR=failedRight,
                down=gs==LandingGear.GearState.LockedExtended,up=gs==LandingGear.GearState.LockedRetracted,
                moving=gs==LandingGear.GearState.Extending || gs==LandingGear.GearState.Retracting,
                nose=legs[0],left=legs[1],right=legs[2]
            };
        }
    }
}
