using System;
using UnityEngine;

namespace Ka52
{
    // One row of physical line-select keys per display. Derive the basis from the exported UV
    // corners before UploadMeshData releases the vertices. Unity clones these local-space
    // bindings with the blueprint, so hit testing follows the actual cockpit and its parent.
    public sealed class FlightDisplays : MonoBehaviour
    {
        public Renderer left, right, outerLeft, outerRight;
        public RotorShaft[] shafts;
        public TurbineEngine[] turbines;
        [SerializeField] Vector3[] origins = new Vector3[4], across = new Vector3[4], up = new Vector3[4];
        internal void Bind(string name, Renderer face, Vector3[] vertices, Vector2[] uv)
        {
            int i = "ALRB".IndexOf(name[name.Length-1]);
            switch(i)
            {
                case 0: outerLeft=face; break;
                case 1: left=face; break;
                case 2: right=face; break;
                case 3: outerRight=face; break;
                default: throw new ArgumentException(name);
            }
            Vector3 Corner(Vector2 p) => vertices[Array.FindIndex(uv, q => (q-p).sqrMagnitude < .00001f)];
            origins[i]=Corner(Vector2.zero);
            across[i]=Corner(Vector2.right)-origins[i];
            up[i]=Corner(Vector2.up)-origins[i];
        }

        const int W=960,H=608;
        public Material lettering;
        Aircraft aircraft;
        CockpitCondition condition;
        PagePress[] press;                  // one for each display: all of them can be drawn at the same time
        Renderer[] faces;
        Texture2D[] screens;
        Material[] materials;
        int[] pages;
        readonly float[] drawn=new float[4];
        // Values behind a page belong to its display until the drawing is collected.
        readonly byte[][] zones=Four<byte>(10);
        readonly string[][] alerts=Four<string>(3);
        readonly bool[][] severe=Four<bool>(3);
        static T[][] Four<T>(int n)=>new[]{new T[n],new T[n],new T[n],new T[n]};
        static readonly Action<InstrumentPanel> Dark=p=>p.Blank();
        static readonly string[] Names=InstrumentPanel.Keys;
        // Seconds a page may wait for its next drawing, attitude first.
        static readonly float[] Patience={.015f,.03f,.05f,.03f,.1f,.1f,.05f};
        // A selected target appears on the second display, beside the attitude. A page key there takes the display back.
        const int TargetSlot=1,TargetPage=6;
        readonly TargetWindow target=new TargetWindow();
        int feedWidth,feedHeight;
        bool dismissed,framed,ordered;
        bool Watching=>feedWidth>0 && !dismissed;
        int Shown(int slot)=>slot==TargetSlot && Watching?TargetPage:pages[slot];
        readonly bool[] urgent=new bool[4];
        float checkAt;
        public bool LeftOnline => condition != null && condition.LeftOnline;
        public bool RightOnline => condition != null && condition.RightOnline;
        public string Annunciation { get; private set; } = "";
        public float InstrumentBrightness { get; private set; } = 1f;

        void Start() => aircraft=GetComponent<Aircraft>();
        bool LocalCockpit() => aircraft && CameraStateManager.cameraMode==CameraMode.cockpit &&
            GameManager.GetLocalAircraft(out var local) && local==aircraft;
        void Update()
        {
            if (!LocalCockpit())
            {
                selecting=false;
                if(materials!=null) target.Hide(materials[TargetSlot],screens[TargetSlot]);
                return;
            }
            if (condition==null)
            {
                var parts=aircraft.GetAllParts();
                if (parts==null || parts.Count==0 || !outerLeft || !left || !right || !outerRight) return;
                if (turbines==null || turbines.Length==0) turbines=GetComponentsInChildren<TurbineEngine>(true);
                condition=new CockpitCondition(aircraft,parts,shafts);
                faces=new[]{outerLeft,left,right,outerRight};
                screens=new Texture2D[4]; materials=new Material[4]; pages=new[]{0,1,2,3};
                press=new PagePress[4];
                for(int i=0;i<4;i++)
                {
                    press[i]=new PagePress(new InstrumentPanel(W,H));
                    screens[i]=press[i].Sheet("Ka52_MFD_"+(i+1));
                    materials[i]=CabinScreens.Material(faces[i],screens[i],.74f);
                    Light(materials[i]);
                }
                gameObject.AddComponent<DisplayControls>().owner=this;
            }
            ReadKeys();
            for(int i=0;i<4;i++)if(press[i].Collect() && i==TargetSlot) framed=ordered;
            Watch();
            Sample();
            float now=Time.unscaledTime;
            if(now>=checkAt)
            {
                checkAt=now+.03f;
                condition.Read();
                Annunciation=condition.Count==0 ? "" : condition.Legend(0);
                Letters.Light(lettering,LeftOnline);
            }
            // Every display whose page has waited long enough starts now. A pressed or selected one does not wait.
            for(int i=0;i<4;i++)
            {
                if(!press[i].Ready || !urgent[i] && now-drawn[i]<(Powered(i)?Patience[Shown(i)]:.5f)) continue;
                urgent[i]=false;
                drawn[i]=now;
                if(i==TargetSlot) ordered=Powered(i) && Watching;
                press[i].Start(screens[i],Powered(i)?Page(i):Dark);
            }
        }

        // The game's own picture of the selected target, laid into the page once its frame is drawn.
        void Watch()
        {
            bool before=Watching;
            var feed=Powered(TargetSlot)?target.Feed(aircraft):null;
            if(!feed) dismissed=false;
            feedWidth=feed?feed.width:0;
            feedHeight=feed?feed.height:0;
            if(Watching!=before) Hurry(TargetSlot);
            if(Watching && framed) target.Show(materials[TargetSlot],screens[TargetSlot],feed,InstrumentPanel.TargetPixels(feedWidth,feedHeight,W));
            else target.Hide(materials[TargetSlot],screens[TargetSlot]);
        }

        void Light(Material m)
        {
            float b=InstrumentBrightness,paper=.28f*b;
            var tint=new Color(paper,paper,paper,1);
            if(m.HasProperty("_BaseColor")) m.SetColor("_BaseColor",tint);
            if(m.HasProperty("_Color")) m.SetColor("_Color",tint);
            if(m.HasProperty("_EmissionColor")) m.SetColor("_EmissionColor",Color.white*(.74f*b*b));
        }
        bool Powered(int slot) => slot<2 ? LeftOnline : RightOnline;
        void Hurry(int slot) => urgent[slot]=true;

        const int Samples=61;
        readonly Vector2[] trend=new Vector2[Samples];
        readonly Vector2[][] shownTrend=Four<Vector2>(Samples);
        readonly float[] stamps=new float[Samples];
        readonly float[][] shownStamps=Four<float>(Samples);
        int head=-1;
        float lastSample;
        void Sample()
        {
            if(head>=0 && Time.time-lastSample<.5f) return;
            head=(head+1)%Samples;
            stamps[head]=lastSample=Time.time;
            trend[head]=new Vector2(Mathf.Max(0,aircraft.radarAlt),aircraft.speed*3.6f);
        }

        Action<InstrumentPanel> Page(int slot)
        {
            var velocity=aircraft.rb?aircraft.rb.velocity:Vector3.zero;
            var over=Quaternion.Euler(0,-transform.eulerAngles.y,0)*velocity;
            var gear=aircraft.gearState;
            var s=new MfdState
            {
                a=new Readings { zones=zones[slot], camW=feedWidth, camH=feedHeight, tail=0 },
                page=Shown(slot),landing=target.Landing,slot=slot,head=head,now=Time.time,
                right=over.x,forward=over.z,speedOverGround=new Vector2(over.x,over.z).magnitude*3.6f,
                track=Mathf.Repeat(Mathf.Atan2(velocity.x,velocity.z)*Mathf.Rad2Deg,360f),
                gear=gear==LandingGear.GearState.LockedExtended?"DOWN":gear==LandingGear.GearState.LockedRetracted?"UP":
                     gear==LandingGear.GearState.Extending || gear==LandingGear.GearState.Retracting?"MOVE":"---",
                brightness=InstrumentBrightness,selecting=selecting,focused=slot==focus,
                dimming=Time.unscaledTime<flashUntil && last%8>=6,
                pressed=last/8==slot && last>=0 && Time.unscaledTime<flashUntil?last%8:-1,
                hot=hot>=0 && hot/8==slot?hot%8:-1,
                alerts=alerts[slot],severe=severe[slot],alertCount=condition.Count,trend=shownTrend[slot],stamps=shownStamps[slot]
            };
            CabinScreens.Read(aircraft,ref s.a);
            CabinScreens.Read(shafts,turbines,ref s.a);
            var low=shafts!=null && shafts.Length>0?shafts[0]:null;
            var high=shafts!=null && shafts.Length>1?shafts[1]:null;
            if(low) { s.lower=Mathf.Max(0,low.GetRPM()); s.lowerPart=Mathf.Max(0,low.GetRPMRatio()); }
            if(high) { s.upper=Mathf.Max(0,high.GetRPM()); s.upperPart=Mathf.Max(0,high.GetRPMRatio()); }
            condition.Survey(ref s.a);
            if(condition.Count>0)
            {
                int a=slot>=2 && condition.Count>1 ? 1+Mathf.FloorToInt(Time.unscaledTime/2.2f)%(condition.Count-1):0;
                s.a.alert=condition.Legend(a);s.a.critical=condition.Critical(a);s.a.extra=condition.Count-1;
                for(int i=0;i<Math.Min(3,condition.Count);i++) { alerts[slot][i]=condition.Legend(i); severe[slot][i]=condition.Critical(i); }
            }
            if(s.page==5) { Array.Copy(trend,shownTrend[slot],Samples); Array.Copy(stamps,shownStamps[slot],Samples); }
            return p=>p.Page(s);
        }

        void OnDestroy()
        {
            target.Release();
            if(screens==null) return;
            foreach(var tex in screens) if(tex) Destroy(tex);
            foreach(var mat in materials) if(mat) Destroy(mat);
        }

        bool selecting, enlarged;
        int focus, hot=-1, last=-1;
        float flashUntil;
        Vector2 cursor;
        bool Press(int slot,int key)
        {
            if(!Powered(slot) || !faces[slot] || key<0 || key>7) return false;
            focus=slot;
            if(key<6) { pages[slot]=key; if(slot==TargetSlot) dismissed=feedWidth>0; }
            else
            {
                InstrumentBrightness=Mathf.Clamp(InstrumentBrightness+(key==6?-.15f:.15f),.25f,1f);
                foreach(var mat in materials) if(mat) Light(mat);
            }
            last=slot*8+key; flashUntil=Time.unscaledTime+.18f;
            Hurry(slot);
            return true;
        }

        int Locate(Ray ray)
        {
            if(faces==null) return -1;
            for(int i=0;i<4;i++)
            {
                if(!faces[i] || !Powered(i)) continue;
                var tr=faces[i].transform;
                var x=tr.TransformVector(across[i]); var y=tr.TransformVector(up[i]);
                var normal=Vector3.Cross(y,x).normalized;
                var origin=tr.TransformPoint(origins[i]);
                float den=Vector3.Dot(normal,ray.direction);
                if(den>=-.001f) continue;
                // Key cap surface sits 6 mm proud of the glass. Also allow the lower strip
                // of on-glass labels, with its own plane to avoid parallax at the far seat.
                for(int row=0;row<2;row++)
                {
                    var start=origin+normal*(row==0?.006f:0f);
                    float t=Vector3.Dot(start-ray.origin,normal)/den;
                    if(t<=0 || t>3f) continue;
                    Vector3 d=ray.GetPoint(t)-start;
                    float u=Vector3.Dot(d,x)/x.sqrMagnitude;
                    float v=Vector3.Dot(d,y)/y.sqrMagnitude;
                    if(u<0 || u>=1 || (row==0 ? v<-.176f || v>-.039f : v<0 || v>.11f)) continue;
                    return i*8+(int)(u*8);
                }
            }
            return -1;
        }
        public bool PressAtRay(Ray ray)
        {
            if(!LocalCockpit()) return false;
            int id=Locate(ray);
            return id>=0 && Press(id/8,id%8);
        }

        // Preserve the user's camera, bindings and OS pointer lock. A relative cursor is
        // active only with Right Alt held. Both input paths dispatch to the same keys.
        void ReadKeys()
        {
            if(!Input.GetKey(KeyCode.RightAlt) || !Application.isFocused || Time.timeScale==0)
            {
                if(selecting) Hurry(focus);
                selecting=false; hot=-1; return;
            }
            if(!selecting)
            {
                cursor=new Vector2(Screen.width*.5f,Screen.height*.5f);
                selecting=true; enlarged=false; Hurry(focus);
            }
            int move=Input.GetKeyDown(KeyCode.LeftArrow)?-1:Input.GetKeyDown(KeyCode.RightArrow)?1:0;
            int zoom=Input.GetKeyDown(KeyCode.UpArrow)?1:Input.GetKeyDown(KeyCode.DownArrow)?-1:0;
            int key=-1;
            for(int n=0;n<8;n++)
                if(Input.GetKeyDown(KeyCode.Alpha1+n) || Input.GetKeyDown(KeyCode.Keypad1+n)) key=n;

            if(Cursor.lockState==CursorLockMode.Locked)
                cursor+=new Vector2(Input.GetAxisRaw("Mouse X"),Input.GetAxisRaw("Mouse Y"))*10f;
            else cursor=Input.mousePosition;
            cursor.x=Mathf.Clamp(cursor.x,0,Screen.width-1);
            cursor.y=Mathf.Clamp(cursor.y,0,Screen.height-1);
            bool accept=Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetMouseButtonDown(2);
            Dispatch(move,zoom,key,cursor,accept);
        }

        void Dispatch(int move,int zoom,int key,Vector2 point,bool accept)
        {
            if(!LocalCockpit() || screens==null) return;
            if(move!=0) { drawn[focus]=0; focus=(focus+4+move)%4; Hurry(focus); }
            if(zoom!=0) enlarged=zoom>0;
            if(key>=0) Press(focus,key);
            int hovering=-1;
            if(enlarged)
            {
                var box=ZoomBox();
                float u=(point.x-box.x)/box.width, v=(Screen.height-point.y-box.y)/box.height;
                if(Powered(focus) && u>=0 && u<1 && v>.89f && v<=1) hovering=focus*8+(int)(u*8);
                if(accept && hovering>=0) Press(focus,hovering%8);
            }
            else
            {
                var mgr=SceneSingleton<CameraStateManager>.i;
                var cam=mgr?mgr.cockpitCamRender:null;
                if(!cam) return;
                var ray=cam.ViewportPointToRay(new Vector3(point.x/Screen.width,point.y/Screen.height,0));
                hovering=Locate(ray);
                if(accept) PressAtRay(ray);
            }
            if(hot!=hovering)
            {
                if(hot>=0) drawn[hot/8]=0;
                hot=hovering;
                if(hot>=0) Hurry(hot/8);
            }
        }

        static Rect ZoomBox()
        {
            float scale=Mathf.Min(Screen.width*.78f/480f,Screen.height*.74f/304f);
            return new Rect(Screen.width*.5f-240*scale,Screen.height*.5f-152*scale,480*scale,304*scale);
        }
        static readonly Color Lit=new Color(.1f,.92f,.19f,1);
        GUIStyle help;
        internal void Controls()
        {
            if(!selecting || Event.current.type!=EventType.Repaint || !LocalCockpit()) return;
            var previous=GUI.color;
            if(enlarged)
            {
                float b=InstrumentBrightness;
                GUI.color=new Color(b,b,b,1);
                GUI.DrawTexture(ZoomBox(),materials[focus].mainTexture);
            }
            float x=cursor.x,y=Screen.height-cursor.y;
            GUI.color=hot<0?Color.white:Lit;
            GUI.DrawTexture(new Rect(x-8,y-1,16,2),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(x-1,y-8,2,16),Texture2D.whiteTexture);
            string hint="MFD "+(focus+1)+"   "+(!Powered(focus)?"OFF":Shown(focus)==TargetPage?"TGT":Names[pages[focus]])+"    |    Left/Right  display    Up/Down  zoom    1-8  key    Enter/MMB  select";
            if(hot>=0) hint+="    |    "+(hot/8+1)+"  "+Names[hot%8];
            var bar=new Rect((Screen.width-720)*.5f,Screen.height-46,720,30);
            GUI.color=new Color(0,.004f,.002f,.9f);
            GUI.DrawTexture(bar,Texture2D.whiteTexture);
            GUI.color=new Color(0,.33f,.05f,1);
            GUI.DrawTexture(new Rect(bar.x,bar.y,bar.width,1),Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(bar.x,bar.yMax-1,bar.width,1),Texture2D.whiteTexture);
            help??=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontSize=13};
            GUI.color=Lit;
            GUI.Label(bar,hint,help);
            GUI.color=previous;
        }
    }

    // Only add a GUI callback to an aircraft that has actually entered the local cockpit.
    internal sealed class DisplayControls : MonoBehaviour
    {
        internal FlightDisplays owner;
        void OnGUI() { if(owner) owner.Controls(); }
    }
}
