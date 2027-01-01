using System;
using System.Collections.Generic;
using UnityEngine;
using Zone=B36M.InstrumentPanel.Zone;

namespace B36M
{
    /// <summary>
    /// Dual local cockpit pages. Renderer and engine references are serialized
    /// with the inactive prefab so each spawned aircraft gets its own bindings.
    /// No texture or material allocations on AI or remote aircraft.
    /// </summary>
    public sealed class Displays : MonoBehaviour
    {
        public MeshRenderer primary, systems, repeatLeft, repeatRight;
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

        internal static void Install(Aircraft a, MeshRenderer left, MeshRenderer right, MeshRenderer crewL, MeshRenderer crewR)
        {
            if (!left || !right) throw new InvalidOperationException("B36M requires both pilot display faces");
            var displays = a.gameObject.AddComponent<Displays>();
            displays.power=a.GetComponents<EngineVisuals>();
            displays.primary = left;
            displays.systems = right;
            displays.repeatLeft=crewL;
            displays.repeatRight=crewR;
        }

        void Awake() => aircraft = GetComponent<Aircraft>();

        public EngineVisuals[] power;
        // Both faces can show the same page. Each has its own values, because one may still be drawn while the other is read.
        readonly InstrumentPanel.Engine[][] engines={new InstrumentPanel.Engine[8],new InstrumentPanel.Engine[8]};
        readonly byte[][] marks=new byte[2][];
        int face;
        /// <summary>Seconds between two drawings of a page: flight with every frame.</summary>
        static float Beat(int page)=>page==0?.015f:.03f;
        public int leftPage, rightPage=1;
        public bool dimmed;
        // Read the projected glass itself, even at an oblique view. Do not put
        // colliders on the rendering layer or move the user's mouse cursor.
        static bool Hit(MeshRenderer face)
        {
            if(!face || !Camera.main)return false;
            var pt=face.GetComponent<MeshFilter>().sharedMesh.vertices;
            if(pt.Length<3)return false;
            var ray=Camera.main.ScreenPointToRay(Input.mousePosition);
            var t=face.transform;
            var a=t.TransformPoint(pt[0]);
            var b=t.TransformPoint(pt[1]);
            var c=t.TransformPoint(pt[2]);
            if(!new Plane(a,b,c).Raycast(ray,out float distance))return false;
            var v=ray.GetPoint(distance)-b;
            float u=Vector3.Dot(v,a-b)/(a-b).sqrMagnitude, w=Vector3.Dot(v,c-b)/(c-b).sqrMagnitude;
            return u>=0 && u<=1 && w>=0 && w<=1;
        }
        void Keys()
        {
            if(!Input.GetKey(KeyCode.LeftControl) && !Input.GetKey(KeyCode.RightControl))return;
            bool touch=Input.GetMouseButtonDown(2);
            if(Input.GetKeyDown(KeyCode.LeftBracket) || (touch && Hit(primary))) leftPage=(leftPage+1)%3;
            if(Input.GetKeyDown(KeyCode.RightBracket) || (touch && Hit(systems))) rightPage=(rightPage+1)%3;
            if(Input.GetKeyDown(KeyCode.Backslash))dimmed=!dimmed;
            var brightness=dimmed?.21f:.74f;
            if(primaryMat)primaryMat.SetColor("_EmissionColor",new Color(brightness,brightness,brightness));
            if(systemsMat)systemsMat.SetColor("_EmissionColor",new Color(brightness,brightness,brightness));
        }
        Action<InstrumentPanel> Page(int id)
        {
            if(id==0)return FlightPage();
            if(id==1)return SystemsPage();
            var readings=ReadEngines();
            return p=>p.Power(readings);
        }

        void Update()
        {
            if (!aircraft) return;
            if (CameraStateManager.cameraMode != CameraMode.cockpit ||
                !GameManager.GetLocalAircraft(out var local) || local != aircraft) return;
            Keys();
            press ??= new[]{new PagePress(),new PagePress()};
            foreach(var p in press)p.Collect();
            float now=Time.unscaledTime;
            bool left=now>=due[0] && press[0].Ready,right=now>=due[1] && press[1].Ready;
            if(!left && !right)return;
            if(now>=lampAt){lampAt=now+.033f;Letters.Light(lettering);}
            // The flight page follows every frame, the others thirty times a second. The values
            // are read here and drawn on a worker until the next collection.
            if (left && primary && !primaryMat)
            {
                Connect(primary, out primaryTex, out primaryMat);
                if(repeatLeft)repeatLeft.sharedMaterial=primaryMat;
            }
            if (right && systems && !systemsMat)
            {
                Connect(systems, out systemsTex, out systemsMat);
                if(repeatRight)repeatRight.sharedMaterial=systemsMat;
            }
            bool online = aircraft.cockpit && !aircraft.cockpit.IsDetached() && aircraft.cockpit.hitPoints > 0;
            if (left && primary && primaryTex)
                {due[0]=now+Beat(leftPage);face=0;press[0].Start(primaryTex, online ? Page(leftPage) : Blank);}
            if (right && systems && systemsTex)
                {due[1]=now+Beat(rightPage);face=1;press[1].Start(systemsTex, online ? Page(rightPage) : Blank);}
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

        // Left to right: jet pair, props one to six, jet pair. Each side's bank
        // stores its three pushers from the root outward, then the pod.
        InstrumentPanel.Engine[] ReadEngines()
        {
            var readings=engines[face];
            for(int i=0;i<8;i++)readings[i]=new InstrumentPanel.Engine{gone=true};
            foreach(var bank in power)
            {
                if(!bank)continue;
                for(int i=0;i<4;i++)
                {
                    var part=bank.owners[i];
                    if(!part || part.IsDetached() || part.hitPoints<=0)continue;
                    float rpm,thrust,capacity;
                    bool fire=false;
                    if(i<3)
                    {
                        var drive=bank.drives[i];
                        if(!drive)continue;
                        rpm=drive.GetRPMRatio();thrust=drive.GetThrust();capacity=drive.GetMaxThrust();
                    }
                    else
                    {
                        if(!bank.jets)continue;
                        rpm=bank.jets.GetRPMRatio();thrust=bank.jets.GetThrust();capacity=bank.jets.GetMaxThrust();
                        fire=bank.jets.engineFire;
                    }
                    thrust=Mathf.Max(0,thrust);
                    readings[bank.hand<0?3-i:4+i]=new InstrumentPanel.Engine{fire=fire,damaged=part.hitPoints<85,
                        rpm=Mathf.Clamp01(rpm),kN=thrust*.001f,output=capacity>0?Mathf.Clamp01(thrust/capacity):0};
                }
            }
            return readings;
        }

        // The diagram groups adjacent B36 parts into fourteen zones. Its
        // centerline and separate port/starboard sections are intentionally
        // large enough for a single failed tip or control to be visible.
        Dictionary<UnitPart, Zone> zones;

        static Zone Group(string key)
        {
            switch (key)
            {
                case "nose": case "cockpit": case "fuselage_F": return Zone.Fore;
                case "engine_L": return Zone.JetL;
                case "intake_L": return Zone.L1; case "nozzle_L": return Zone.L2; case "gearbay_L": return Zone.L3;
                case "engine_R": return Zone.JetR;
                case "intake_R": return Zone.R1; case "nozzle_R": return Zone.R2; case "gearbay_R": return Zone.R3;
                case "tail_L": case "elevator_L": return Zone.TailL;
                case "tail_R": case "elevator_R": return Zone.TailR;
            }
            if (key.EndsWith("L", StringComparison.Ordinal)) return Zone.WingL;
            if (key.EndsWith("R", StringComparison.Ordinal) && key != "fuselage_R") return Zone.WingR;
            return Zone.Body;
        }

        Action<InstrumentPanel> SystemsPage()
        {
            int lost = 0, damaged = 0;
            zones ??= new Dictionary<UnitPart, Zone>(36);
            var severity = marks[face] ??= new byte[14];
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
            var readings=ReadEngines();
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
                name = "B36M_" + face.name,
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
