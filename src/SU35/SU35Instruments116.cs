// Cockpit instruments that sit beside the game's own tactical displays. Each
// sheet is drawn away from the main thread and shown on fixed panel faces.
// No secondary camera, no HUD or input changes.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SU35.Runtime
{
    internal sealed class SU35Instruments116 : MonoBehaviour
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
                Texture=press.Sheet("SU35 "+name);
                Material=Face("SU35 "+name,Texture,shader);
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

        internal static void Bind(Aircraft a)
        {
            if (!Plugin.Owned(a) || !a.cockpit || a.cockpit.GetComponent<SU35Instruments116>()) return;
            var panel = a.cockpit.transform.Find("SU35_Visual_cockpit");
            if (!panel) return;
            var r = a.cockpit.gameObject.AddComponent<SU35Instruments116>();
            r.aircraft = a;
            r.WatchEngines();
        }

        void WatchEngines()
        {
            // Match the native fan bindings. The left Turbojet is on the aircraft root
            // at x=0, while the right Turbojet is on the SU35_Engine_R UnitPart.
            foreach (var e in aircraft.engineStates)
            {
                if (!(e is Component c) || !c) continue;
                int side=c.name=="SU35_Engine_R"?1:0;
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
            var values=new float[InstrumentPanel.StandbyScales.Length];
            sheets=new[]{
                new Sheet("standby displays",InstrumentPanel.MonitorWidth,InstrumentPanel.MonitorHeight,.07f,shader,(p,s)=>p.Monitors(s)),
                new Sheet("dials",InstrumentPanel.StandbyWidth,InstrumentPanel.StandbyHeight,.1f,shader,(p,s)=>
                {
                    values[1]=s.rpmL*100;values[2]=s.rpmR*100;
                    p.Standby(values,s.hour);
                })
            };
            // All coordinates below are measured in the authored aircraft frame. The cockpit part's
            // origin is (0, .65, 5.8). Its local origin stays fixed even after the native joints flex.
            var go = new GameObject("SU35_Instruments116"){layer=14};
            go.transform.SetParent(transform.Find("SU35_Visual_cockpit"),false);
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
            Plugin.Log.LogInfo($"Su-35 secondary instruments bound, engines {engines[0]!=null}/{engines[1]!=null}, gear N/L/R {legs[0]!=null}/{legs[1]!=null}/{legs[2]!=null}.");
        }

        Material[] Materials()
        {
            var list=new List<Material>();
            foreach (var s in sheets) list.Add(s.Material);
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
                Plugin.Log.LogError("Su-35 secondary instrument display disabled: "+e);
            }
        }

        // Painted faces take their light from the day, then from the panel lamps.
        void Lamps()
        {
            var level=NetworkSceneSingleton<LevelInfo>.i;
            if (!level) return;
            float hour=level.timeOfDay;
            float dark=Mathf.Max(Mathf.InverseLerp(7f,5.5f,hour),Mathf.InverseLerp(16.5f,18.2f,hour));
            float dial=Mathf.Lerp(1f,.62f,dark);
            sheets[sheets.Length-1].Material.color=new Color(dial,dial,dial,1);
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
        // Round glass over one cell of the dial sheet.
        void Dial(int part,int cell,int cells,float radius)
        {
            const float rim=88.6f/InstrumentPanel.DialSize;
            int first=positions.Count;
            var mid=new Vector2((cell+.5f)/cells,.5f);
            V(0,0,mid,White);
            for (int i=0;i<=48;i++)
            {
                float a=i*7.5f*Mathf.Deg2Rad,s=Mathf.Sin(a),c=Mathf.Cos(a);
                V(s*radius,c*radius,mid+new Vector2(s*rim/cells,c*rim),White);
                if (i>0) parts[part].AddRange(new[]{first,first+i,first+i+1});
            }
        }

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
        static readonly Vector3 Upper=new Vector3(0,Mathf.Cos(21*Mathf.Deg2Rad),Mathf.Sin(21*Mathf.Deg2Rad));
        static readonly Vector3 Brow=new Vector3(0,.975f,.22f).normalized;
        static readonly Vector3 Pedestal=new Vector3(0,.65f,.76f).normalized;
        void Lay(Shader shader)
        {
            Plane(new Vector3(0,.715f,6.536f)+Upper*.029f,Upper,.021f);Window(0,0,0,164,34,420,0,492,102);
            Plane(new Vector3(.241f,.710f,6.530f),Upper,.030f);Window(0,0,0,87,76,420,110,261,228);
            Plane(new Vector3(-.255f,.819f,6.380f),Brow,.010f);Window(0,0,0,136,23.5f,0,InstrumentPanel.LampY,408,70.5f);
            Plane(new Vector3(.255f,.819f,6.380f),Brow,.010f);Window(0,0,0,136,23.5f,420,InstrumentPanel.LampY,408,70.5f);
            Plane(new Vector3(-.160f,.796f,6.440f),Brow,.007f);Window(0,0,0,19,15,690,110,57,45);
            Plane(new Vector3(.160f,.796f,6.440f),Brow,.007f);Window(0,0,0,19,15,752,110,57,45);
            for (int i=0;i<3;i++)
            {
                Plane(new Vector3(-.337f,.710f,6.530f)+Upper*(.018f-i*.018f),Upper,.021f);
                Window(0,0,0,10,10,690+i*40,164,30,30);
            }
            ConsolePage(0);
            Plane(new Vector3(.349f,.710f,6.530f),Upper,.0285f);Dial(1,0,3,29);
            for (int side=-1;side<=1;side+=2)
            {
                Plane(new Vector3(side*.055f,.392f,6.262f)-Pedestal*.044f,Pedestal,.014f);
                Dial(1,side<0?1:2,3,21);
            }
        }
        void BuildFaces(Shader shader)
        {
            parts=new List<int>[sheets.Length+1];
            for (int i=0;i<parts.Length;i++) parts[i]=new List<int>();
            Lay(shader);
            int used=parts[sheets.Length].Count>0?parts.Length:sheets.Length;
            mesh = new Mesh {name="SU35 live panel faces",subMeshCount=used};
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
