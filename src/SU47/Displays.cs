using System;
using System.Collections.Generic;
using UnityEngine;
using Zone=SU47.InstrumentPanel.Zone;

namespace SU47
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
        public UnitPart leftEngine, rightEngine;
        Aircraft aircraft;
        Texture2D primaryTex, systemsTex;
        Material primaryMat, systemsMat;
        float previousFuel, sampledAt, filteredFlow;
        readonly float[] due=new float[2];                          // when the left and the right face want their next page
        float lampAt;
        PagePress[] press;                                          // one for each face: both are drawn at the same time
        public Material lettering;
        readonly InstrumentPanel.Engine[] readings = new InstrumentPanel.Engine[2];
        const int W=InstrumentPanel.Width,H=InstrumentPanel.Height;
        static readonly Color32 Dead=new Color32(3,6,7,255);
        static readonly Action<InstrumentPanel> Blank=p=>Array.Fill(p.Pixels,Dead);

        internal static void Install(Aircraft a, MeshRenderer left, MeshRenderer right)
        {
            if (!left || !right) throw new InvalidOperationException("SU47 requires both pilot display faces");
            var displays = a.gameObject.AddComponent<Displays>();
            displays.primary = left;
            displays.systems = right;
            foreach (var jet in a.GetComponentsInChildren<Turbojet>(true))
            {
                var part = jet.GetComponentInParent<UnitPart>(true);
                if (jet.name == "engine_L") { displays.port = jet; displays.leftEngine = part; }
                if (jet.name == "engine_R") { displays.starboard = jet; displays.rightEngine = part; }
            }
        }

        void Awake() => aircraft = GetComponent<Aircraft>();

        void Update()
        {
            if (!aircraft || CameraStateManager.cameraMode != CameraMode.cockpit ||
                !GameManager.GetLocalAircraft(out var local) || local != aircraft) return;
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
            }
            if (right && systems && !systemsMat)
            {
                Connect(systems, out systemsTex, out systemsMat);
            }
            bool online = aircraft.cockpit && !aircraft.cockpit.IsDetached() && aircraft.cockpit.hitPoints > 0;
            if (left && primary && primaryTex) {due[0]=now+.015f;press[0].Start(primaryTex, online ? FlightPage() : Blank);}
            if (right && systems && systemsTex) {due[1]=now+.03f;press[1].Start(systemsTex, online ? SystemsPage() : Blank);}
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

        // The plan view colours each group of parts as one zone.
        Dictionary<UnitPart, Zone> zones;
        byte[] severity;

        static Zone Group(string key)
        {
            switch (key)
            {
                case "nose": case "cockpit": case "fuselage_F": return Zone.Fore;
                case "engine_L": case "nozzle_L": case "intake_L": return Zone.JetL;
                case "engine_R": case "nozzle_R": case "intake_R": return Zone.JetR;
                case "tail_L": return Zone.FinL;
                case "tail_R": return Zone.FinR;
                case "wingRoot_L": return Zone.ForeplaneL;
                case "wingRoot_R": return Zone.ForeplaneR;
                case "elevator_L": return Zone.PlaneL;
                case "elevator_R": return Zone.PlaneR;
            }
            if (key.EndsWith("L", StringComparison.Ordinal)) return Zone.WingL;
            if (key.EndsWith("R", StringComparison.Ordinal) && key != "fuselage_R") return Zone.WingR;
            return Zone.Body;
        }

        Action<InstrumentPanel> SystemsPage()
        {
            int lost = 0, damaged = 0;
            zones ??= new Dictionary<UnitPart, Zone>(36);
            severity ??= new byte[12];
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
            readings[0]=Engine(port,leftEngine);
            readings[1]=Engine(starboard,rightEngine);
            float fuel=Mathf.Clamp01(aircraft.GetFuelLevel());
            int weight=Mathf.RoundToInt(aircraft.GetFuelQuantity());
            var legs=gear==LandingGear.GearState.LockedExtended?"DOWN":
                gear==LandingGear.GearState.LockedRetracted?"UP":
                gear==LandingGear.GearState.Uninitialized?"---":"MOVE";
            float flow=Flow();
            return p=>p.Systems(readings,severity,lost,damaged,fuel,weight,legs,flow);
        }

        // Used fuel over the last second, smoothed, in kilograms a minute.
        float Flow()
        {
            float now=Time.time;
            if(now-sampledAt>=1f||now<sampledAt)
            {
                float current=aircraft.GetFuelQuantity(),dt=now-sampledAt,used=previousFuel-current;
                filteredFlow=sampledAt>0&&dt>0&&dt<=2&&used>=0&&used<50?Mathf.Lerp(filteredFlow,used*60/dt,.45f):0;
                previousFuel=current;
                sampledAt=now;
            }
            return filteredFlow;
        }

        static void Connect(MeshRenderer face, out Texture2D tex, out Material mat)
        {
            tex = new Texture2D(W, H, TextureFormat.RGBA32, true)
            {
                name = "SU47_" + face.name,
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
