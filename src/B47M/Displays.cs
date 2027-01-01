using System;
using System.Collections.Generic;
using UnityEngine;
using Zone=B47M.InstrumentPanel.Zone;

namespace B47M
{
    /// <summary>
    /// Dual local cockpit pages. Renderer and engine references are serialized
    /// with the inactive prefab so each spawned aircraft gets its own bindings.
    /// No texture or material allocations on AI or remote aircraft.
    /// </summary>
    public sealed class Displays : MonoBehaviour
    {
        public MeshRenderer primary, systems;
        public Turbojet port, starboard;
        public Turbojet[] jets;
        public UnitPart[] owners;
        static readonly string[] Slots={"nozzle_L","gearbay_L","engine_L","engine_R","gearbay_R","nozzle_R"};
        // Both faces can show the same page. Each has its own values, because one may still be drawn while the other is read.
        readonly InstrumentPanel.Engine[][] engines={new InstrumentPanel.Engine[6],new InstrumentPanel.Engine[6]};
        readonly byte[][] marks=new byte[2][];
        int face;
        /// <summary>Seconds between two drawings of a page: flight with every frame.</summary>
        static float Beat(int page)=>page==0?.015f:.03f;
        int leftPage, rightPage=1, brightness, focus=-1;
        internal bool VideoFocus=>focus==2;
        internal float Gain=>brightness==0?1f:brightness==1?.47f:.19f;
        public Vector3[] glass;
        public Quaternion rail;
        Aircraft aircraft;
        Texture2D primaryTex, systemsTex;
        Material primaryMat, systemsMat;
        readonly float[] due=new float[2];                          // when the left and the right face want their next page
        float lampAt;
        PagePress[] press;                                          // one for each face: both are drawn at the same time
        public Material lettering;
        const int W=InstrumentPanel.Width,H=InstrumentPanel.Height;
        static readonly Color32 Dead=new Color32(3,6,7,255);
        static readonly Action<InstrumentPanel> Blank=p=>Array.Fill(p.Pixels,Dead);

        internal static void Install(Aircraft a, MeshRenderer left, MeshRenderer right)
        {
            if (!left || !right) throw new InvalidOperationException("B47M requires both pilot display faces");
            var displays = a.gameObject.AddComponent<Displays>();
            displays.primary = left;
            displays.systems = right;
            displays.jets=new Turbojet[6];
            displays.owners=new UnitPart[6];
            foreach (var jet in a.GetComponentsInChildren<Turbojet>(true))
            {
                var part = jet.GetComponentInParent<UnitPart>(true);
                int i=part?Array.IndexOf(Slots,part.name):-1;
                if(i<0)continue;
                displays.jets[i]=jet;
                displays.owners[i]=part;
            }
            displays.port=displays.jets[2];
            displays.starboard=displays.jets[3];
            // Keep the authored pilot faces in cockpit space. The rear pair
            // shares their images but cannot be selected through the pilot.
            var seat=left.transform.parent;
            displays.glass=new Vector3[3];
            for(int i=0;i<3;i++)
            {
                float x=i==0?-.296298f:i==1?.296298f:0;
                displays.glass[i]=seat.InverseTransformPoint(
                    a.transform.TransformPoint(new Vector3(x,.999682f,12.37788f)));
            }
            displays.rail=Quaternion.Inverse(seat.rotation)*a.transform.rotation;
        }

        void Awake()
        {
            aircraft = GetComponent<Aircraft>();
        }

        // Right Ctrl with 1 / 2 cycles each MFD independently. 3 adjusts
        // the entire rail. Aim and middle-click is an alternative to a key.
        int Aimed()
        {
            var camera=Camera.main;
            if(!camera || !primary)return -1;
            var seat=primary.transform.parent;
            var rot=seat.rotation*rail;
            var pointer=Cursor.visible && Cursor.lockState!=CursorLockMode.Locked?
                Input.mousePosition:new Vector3(Screen.width*.5f,Screen.height*.5f);
            var ray=camera.ScreenPointToRay(pointer);
            var normal=rot*new Vector3(0,.515038f,-.857167f);
            var rise=rot*new Vector3(0,.857167f,.515038f);
            float den=Vector3.Dot(normal,ray.direction);
            if(den>=-.05f)return -1;
            for(int i=0;i<3;i++)
            {
                var origin=seat.TransformPoint(glass[i]);
                float t=Vector3.Dot(origin-ray.origin,normal)/den;
                var p=ray.GetPoint(t)-origin;
                if(t>0 && Mathf.Abs(Vector3.Dot(p,rot*Vector3.right))<(i==2?.134f:.128f)
                    && Mathf.Abs(Vector3.Dot(p,rise))<(i==2?.075f:.085f))return i;
            }
            return -1;
        }

        void Keys(bool online)
        {
            bool armed=online && Application.isFocused && Time.timeScale>0 &&
                Input.GetKey(KeyCode.RightControl) && !DynamicMap.mapMaximized && !RadialMenuMain.IsInUse();
            int aim=armed?Aimed():-1;
            if(focus!=aim){focus=aim;due[0]=due[1]=0;}
            if(!armed)return;
            int command=Input.GetKeyDown(KeyCode.Alpha1)?0:Input.GetKeyDown(KeyCode.Alpha2)?1:
                Input.GetKeyDown(KeyCode.Alpha3)?2:Input.GetMouseButtonDown(2)?focus:-1;
            if(command>=0)SelectDisplay(command);
        }

        // Shared by the key and pointer paths, also callable by the private
        // integration test without taking hardware focus away from the user.
        internal void SelectDisplay(int command)
        {
            if(command<0 || command>2)return;
            if(command==0)leftPage=(leftPage+1)%3;
            if(command==1)rightPage=(rightPage+1)%3;
            if(command==2)brightness=(brightness+1)%3;
            due[0]=due[1]=0;
        }

        void Update()
        {
            if (!aircraft || CameraStateManager.cameraMode != CameraMode.cockpit ||
                !GameManager.GetLocalAircraft(out var local) || local != aircraft) return;
            bool online = aircraft.cockpit && !aircraft.cockpit.IsDetached() && aircraft.cockpit.hitPoints > 0;
            Keys(online);
            press ??= new[]{new PagePress(),new PagePress()};
            foreach(var p in press)p.Collect();
            float now=Time.unscaledTime;
            bool left=now>=due[0] && press[0].Ready,right=now>=due[1] && press[1].Ready;
            if(!left && !right)return;
            if(now>=lampAt){lampAt=now+.033f;Letters.Light(lettering);}
            // The flight page follows every frame, the others thirty times a second. The values
            // are read here and drawn on a worker until the next collection.
            if (left && primary && !primaryMat) Connect(primary, out primaryTex, out primaryMat);
            if (right && systems && !systemsMat) Connect(systems, out systemsTex, out systemsMat);
            if (left && primary && primaryTex)Draw(0,primaryTex,primaryMat,leftPage,online,focus==0);
            if (right && systems && systemsTex)Draw(1,systemsTex,systemsMat,rightPage,online,focus==1);
        }

        void Draw(int side,Texture2D tex,Material mat,int page,bool online,bool selected)
        {
            face=side;
            Action<InstrumentPanel> draw;
            if(!online)draw=Blank;
            else if(page==0)draw=FlightPage();
            else if(page==1)draw=SystemsPage();
            else
            {
                var velocity=aircraft.rb?aircraft.rb.velocity:Vector3.zero;
                float msl=aircraft.transform.GlobalPosition().y,heading=aircraft.cockpit.transform.eulerAngles.y;
                float agl=aircraft.radarAlt;
                bool valid=aircraft.rb!=null;
                draw=p=>p.Navigation(heading,velocity.x,velocity.z,velocity.y,msl,agl,valid);
            }
            if(online && selected)
            {
                var content=draw;
                draw=p=>{content(p);p.Highlight();};
            }
            if(mat.HasProperty("_EmissionColor"))
                mat.SetColor("_EmissionColor",Color.white*(Gain*(selected?.92f:.74f)));
            due[side]=Time.unscaledTime+Beat(page);
            press[side].Start(tex,draw);
        }

        Action<InstrumentPanel> FlightPage()
        {
            var frame=aircraft.cockpit.transform;
            float sx=frame.right.y,sy=frame.up.y;
            float h=Mathf.Sqrt(sx*sx+sy*sy);
            float pitch=Mathf.Asin(Mathf.Clamp(frame.forward.y,-1,1))*Mathf.Rad2Deg;
            float msl=aircraft.transform.GlobalPosition().y;
            float heading=frame.eulerAngles.y,sine=h>.0001f?sx/h:0,cosine=h>.0001f?sy/h:1;
            float speed=aircraft.speed*3.6f,agl=aircraft.radarAlt,mach=aircraft.speed/LevelInfo.GetSpeedOfSound(msl);
            float load=Vector3.Dot(aircraft.accel+Vector3.up,frame.up),climb=aircraft.rb?aircraft.rb.velocity.y:0;
            return p=>p.Flight(heading,pitch,sine,cosine,speed,agl,mach,load,climb,msl);
        }

        static InstrumentPanel.Engine Engine(Turbojet jet,UnitPart part)
        {
            if(!jet || !part || part.IsDetached())return new InstrumentPanel.Engine{gone=true};
            float capacity=jet.GetMaxThrust(),thrust=Mathf.Max(0,jet.GetThrust());
            return new InstrumentPanel.Engine{fire=jet.engineFire,damaged=part.hitPoints<85,
                rpm=Mathf.Clamp01(jet.GetRPMRatio()),kN=thrust*.001f,
                output=capacity>0?Mathf.Clamp01(thrust/capacity):0};
        }

        // The diagram groups adjacent B47 parts into eight zones. Its
        // centerline and separate port/starboard sections are intentionally
        // large enough for a single failed tip or control to be visible.
        Dictionary<UnitPart, Zone> zones;

        static Zone Group(string key)
        {
            switch (key)
            {
                case "nose": case "cockpit": case "fuselage_F": return Zone.Fore;
                case "engine_L": case "gearbay_L": case "nozzle_L": case "intake_L": return Zone.JetL;
                case "engine_R": case "gearbay_R": case "nozzle_R": case "intake_R": return Zone.JetR;
                case "tail_L": case "elevator_L": return Zone.TailL;
                case "tail_R": case "elevator_R": return Zone.TailR;
            }
            if (key.EndsWith("L", StringComparison.Ordinal)) return Zone.WingL;
            if (key.EndsWith("R", StringComparison.Ordinal) && key != "fuselage_R") return Zone.WingR;
            return Zone.Body;
        }

        Action<InstrumentPanel> SystemsPage()
        {
            var readings=engines[face];
            int lost = 0, damaged = 0;
            zones ??= new Dictionary<UnitPart, Zone>(36);
            var severity = marks[face] ??= new byte[8];
            Array.Clear(severity, 0, severity.Length);
            var parts = aircraft.GetAllParts();
            if (parts != null)
            {
                foreach (var part in parts)
                {
                    if (!part) { lost++; continue; }
                    if (!zones.TryGetValue(part, out var zone))
                        zones.Add(part, zone = Group(part.name));
                    if (part.IsDetached()) { lost++; severity[(int)zone] = 2; }
                    else if (part.hitPoints < 85)
                    {
                        damaged++;
                        if (severity[(int)zone] == 0) severity[(int)zone] = 1;
                    }
                }
            }
            var gear=aircraft.gearState;
            for(int i=0;i<6;i++)readings[i]=Engine(jets[i],owners[i]);
            float fuel=Mathf.Clamp01(aircraft.GetFuelLevel());
            int weight=Mathf.RoundToInt(aircraft.GetFuelQuantity());
            var legs=gear==LandingGear.GearState.LockedExtended?"DOWN":
                gear==LandingGear.GearState.LockedRetracted?"UP":
                gear==LandingGear.GearState.Uninitialized?"---":"MOVE";
            return p=>p.Systems(readings,severity,lost,damaged,fuel,weight,legs);
        }

        static void Connect(MeshRenderer face, out Texture2D tex, out Material mat)
        {
            tex = new Texture2D(W, H, TextureFormat.RGBA32, true)
            {
                name = "B47M_" + face.name,
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4, mipMapBias = -.45f
            };
            // The lit variant is already available in the player. Keep the
            // source asset immutable, including when switching aircraft.
            mat = new Material(face.sharedMaterial);
            // A low-reflectance base retains contrast against a bright sky.
            var baseTint = new Color(.28f, .28f, .28f);
            mat.color = baseTint;
            mat.mainTexture = tex;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseTint);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", .09f);
            if (mat.HasProperty("_EmissionMap") && mat.HasProperty("_EmissionColor"))
            {
                // Match the two-keyword player variant used by native displays.
                mat.EnableKeyword("_EMISSION");
                if (mat.HasProperty("_SpecularHighlights"))
                {
                    mat.SetFloat("_SpecularHighlights", 0);
                    mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                }
                mat.SetTexture("_EmissionMap", tex);
                mat.SetColor("_EmissionColor", new Color(.74f, .74f, .74f));
            }
            face.sharedMaterial = mat;
        }

        void OnDestroy()
        {
            if (primaryTex) Destroy(primaryTex);
            if (systemsTex) Destroy(systemsTex);
            if (primaryMat) Destroy(primaryMat);
            if (systemsMat) Destroy(systemsMat);
        }
    }
}
