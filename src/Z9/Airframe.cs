using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Z9
{
    [DefaultExecutionOrder(-32000)]
    public sealed class OriginalRendererMask : MonoBehaviour
    {
        public Renderer[] originals;
        void Awake()
        {
            foreach (var render in originals)
                if (render) render.forceRenderingOff = true;
        }
    }

    // Native inflow starts at the blade's hinge. Include the offset to the centre.
    [DefaultExecutionOrder(1000)]
    public sealed class DiscArea : MonoBehaviour
    {
        void Start() => Fields.Set(GetComponent<RotorShaft>(), "rotorDiskArea", Mathf.PI * Airframe.Radius * Airframe.Radius);
    }

    // Eleven blades in the fin duct. At full speed they melt into a soft disc.
    public sealed class TailSpin : MonoBehaviour
    {
        public DuctedFan fan;
        public MeshRenderer haze;
        float angle;
        void LateUpdate()
        {
            if (!fan) return;
            // Scale the native fan speed to the real one. The fan lies square across the fin.
            float rpm = fan.GetRPM() / Airframe.TailRpm;
            angle = Mathf.Repeat(angle + 6f * Time.deltaTime * Airframe.TailVisualRpm * rpm, 360f);
            transform.localRotation = Quaternion.AngleAxis(angle, Vector3.right);
            if (haze) haze.enabled = rpm * Time.timeScale > .35f;
        }

        // A ring between hub and blade tips, seen from both sides.
        internal static void AddHaze(TailSpin spin, Material glass)
        {
            const int steps = 40;
            var shade = new Texture2D(1,32,TextureFormat.RGBA32,false) { name = "Z9_FanShade", wrapMode = TextureWrapMode.Clamp };
            for (int y=0; y<32; y++)
                shade.SetPixel(0,y,new Color(.055f,.058f,.055f,.34f*Mathf.SmoothStep(0f,1f,y/5f)*Mathf.SmoothStep(0f,1f,(31-y)/3f)));
            shade.Apply(false,true);
            var material = new Material(glass) { name = "Z9_FanHaze", mainTexture = shade, color = Color.white };
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap",shade);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor",Color.white);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic",0f);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness",.1f);
            var vertices = new Vector3[2*steps+2]; var normals = new Vector3[vertices.Length]; var uv = new Vector2[vertices.Length];
            var faces = new int[12*steps];
            for (int i=0; i<=steps; i++)
            {
                float a = 2f*Mathf.PI*i/steps;
                var ray = new Vector3(0f,Mathf.Cos(a),Mathf.Sin(a));
                for (int j=0; j<2; j++)
                {
                    vertices[2*i+j] = ray*(j == 0 ? Dims.TailHubRadius : Dims.TailRadius-.012f)+Vector3.left*.05f;
                    normals[2*i+j] = Vector3.left;
                    uv[2*i+j] = new Vector2(.5f,j);
                }
                if (i < steps) new[]{2*i,2*i+1,2*i+3,2*i,2*i+3,2*i+2,2*i,2*i+3,2*i+1,2*i,2*i+2,2*i+3}.CopyTo(faces,12*i);
            }
            var mesh = new Mesh { name = "Z9_FanHaze", vertices = vertices, normals = normals, uv = uv, triangles = faces };
            mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            var node = new GameObject("Z9_FanHaze") { layer = spin.gameObject.layer };
            node.transform.SetParent(spin.transform.parent,false);
            node.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = spin.haze = node.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.enabled = false;
            var lod = node.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.03f,new Renderer[] { renderer }) });
            lod.size = Airframe.LodSize;
        }
    }

    // Mirror the same mass distribution in either physics LOD, including when the game
    // groups several parts onto a single rigidbody. Never pin detached objects.
    public sealed class MassDistribution : MonoBehaviour
    {
        public UnitPart[] parts;
        public Vector3[] centres;
        internal void Apply()
        {
            if (parts == null || centres == null) return;
            var bodies = new Dictionary<Rigidbody, (float mass, Vector3 moment)>();
            for (int i=0; i<parts.Length; i++)
            {
                var p = parts[i];
                if (!p || p.IsDetached() || !p.rb) continue;
                bodies.TryGetValue(p.rb, out var sum);
                var point = p.rb.transform.InverseTransformPoint(p.transform.TransformPoint(centres[i]));
                bodies[p.rb] = (sum.mass + p.mass, sum.moment + point * p.mass);
            }
            foreach (var b in bodies)
                if (b.Value.mass > 0f) b.Key.centerOfMass = b.Value.moment / b.Value.mass;
        }
    }

    internal sealed class Airframe
    {
        internal const float RootHeight = 1.35f;
        // The native fan and AI expect a high geared RPM. Art and instruments use the physical gear ratio.
        internal const float MainRpm = 350f, TailRpm = 2800f, TailVisualRpm = 3665f;
        internal const float Radius = 5.97f, Hinge = .72f, Span = Radius - Hinge;
        internal const float LodSize = 12.2f;
        internal readonly StatusPanel panel = new StatusPanel();
        readonly Aircraft aircraft;
        readonly Transform root;
        readonly Dictionary<string,Transform> anchors = new Dictionary<string,Transform>();
        readonly Dictionary<string,Transform> wheels = new Dictionary<string,Transform>();
        // Gear links and the sight ball move apart from the part that carries them.
        internal readonly Dictionary<string,Transform> links = new Dictionary<string,Transform>();
        readonly Dictionary<string,UnitPart> parts;
        internal Airframe(Aircraft aircraft)
        {
            this.aircraft = aircraft;
            root = aircraft.transform;
            parts = aircraft.GetComponentsInChildren<UnitPart>(true).ToDictionary(p => p.name);
        }
        // All authored points are in Unity axis order (right, up, forward), ground datum zero.
        internal Vector3 World(Vector3 art) => root.TransformPoint(art - Vector3.up * RootHeight);
        internal Transform Owner(string owner, string motion)
        {
            if (motion == "Wheel" && wheels.TryGetValue(owner, out var wheel)) return wheel;
            if (links.TryGetValue(owner + "." + motion, out var link)) return link;
            if (anchors.TryGetValue(owner, out var anchor)) return anchor;
            throw new InvalidOperationException("Unknown Z-9 mesh owner " + owner);
        }
        internal Transform ColliderOwner(string owner)
        {
            if (owner == "Chin") return parts["turretMount"].transform;
            if (owner == "RotorTail") return parts["tailrotor"].transform;
            if (owner == "RotorMain") return parts["rotorhub"].transform;
            if (owner.StartsWith("Gear",StringComparison.Ordinal))
                return owner == "GearN" ? parts["cockpit_F"].transform : root;
            return Owner(owner, "Fixed");
        }

        internal void Build()
        {
            var originals = aircraft.GetComponentsInChildren<Renderer>(true)
                .Where(r => r is MeshRenderer || r is SkinnedMeshRenderer && !r.GetComponentInParent<Pilot>(true)).ToArray();
            foreach (var render in originals)
            {
                render.enabled = false;
                if (render.TryGetComponent<MeshFilter>(out var filter)) filter.sharedMesh = null;
                if (render is SkinnedMeshRenderer skinned) skinned.sharedMesh = null;
            }
            aircraft.gameObject.AddComponent<OriginalRendererMask>().originals = originals;
            foreach (var group in aircraft.GetComponentsInChildren<LODGroup>(true)) group.enabled = false;
            Fields.Set(aircraft, "cockpitRenderers", Array.Empty<Renderer>());
            Fields.Set(aircraft, "exteriorRenderers", Array.Empty<Renderer>());

            PlaceParts();
            ConfigureRotors();
            ConfigureGear();
            ConfigureCrew();
            ConfigureLights();
            RetireDonorEquipment();
            ConfigureSensors();
            ConfigureDamagePhysics();
            var art = new Model(this, aircraft);
            art.Attach();
            AnalogInstruments.Install(this, aircraft);
            RotorExposure.AddTo(aircraft, art.Glass);
            TailSpin.AddHaze(anchors["RotorTail"].GetComponent<TailSpin>(),art.Glass);
            art.BindColliders();
            var distribution = aircraft.gameObject.AddComponent<MassDistribution>();
            distribution.parts = parts.Values.ToArray();
            distribution.centres = distribution.parts.Select(p => p.transform == root
                ? new Vector3(0f, -.10f, .36f)
                : p == parts["rotorhub"] ? new Vector3(0f,-.55f,0f) : Vector3.zero).ToArray();
        }

        void PlaceParts()
        {
            // Reparent top down. Retain the native lift axes of the fin and tailplanes.
            void Place(string key, string part, string parent, float x, float y, float z, bool keep = false)
            {
                var t = parts[part].transform;
                t.SetParent(parent == null ? root : parts[parent].transform, true);
                t.position = World(new Vector3(x,y,z));
                if (!keep) t.rotation = root.rotation;
                anchors[key] = t;
            }
            anchors["Body"] = root;
            Place("Cabin", "cockpit_R", null, 0f, 1.20f, 1.30f);
            Place("Canopy", "canopyframe", "cockpit_R", 0f, 1.70f, 2.35f);
            Place("NoseBay", "cockpit_F", "cockpit_R", 0f, 1.00f, 2.45f);
            Place("Nose", "nose", "cockpit_F", 0f, .88f, 3.75f);
            Place("Chin", "turretMount", "cockpit_F", 0f, .505f, 4.02f);
            Place("RotorMast", "rotorhub", null, 0f, 3.42f, 0f);
            Place("Tail", "tail_F", null, 0f, 1.40f, -3.15f, true);
            Place("TailAft", "tail_R", "tail_F", 0f, 1.53f, -4.90f, true);
            Place("Fin", "tailfin", "tail_R", 0f, 2.35f, -6.60f, true);
            Place("RotorTail", "tailrotor", "tailfin", 0f, 1.81f, -6.66f);
            foreach (var side in new[] { -1f, 1f })
            {
                string s = side < 0 ? "L" : "R";
                Place("FuelBay"+s,"weaponbay_"+s,null,side*.42f,.56f,.51f);
                Place("Engine"+s,"engine_"+s,null,side*.335f,2.41f,-.85f);
                Place("Intake"+s,"intake_"+s,"engine_"+s,side*.36f,2.70f,.25f);
                Place("Exhaust"+s,"exhaust_"+s,"engine_"+s,side*.40f,2.43f,-1.88f);
                Place("Wing"+s,"wing_"+s,null,side*1.16f,1.00f,-.28f,true);
                Place("Wing"+s+"Tip","wingtip_"+s,"wing_"+s,side*1.88f,1.20f,-.28f,true);
                Place("Stabilizer"+s,"elevator_"+s,"tail_R",side*.95f,1.53f,-5.15f,true);
                Place("Clam"+s,"shoulder_"+s,"cockpit_R",side*.97f,1.35f,1.21f);
            }
        }

        void ConfigureRotors()
        {
            var mast = parts["rotorhub"];
            var shaft = mast.GetComponent<RotorShaft>();
            var hub = Fields.Get<Transform>(shaft,"hubRotator");
            hub.localPosition = Vector3.zero;
            hub.localRotation = Quaternion.identity;
            anchors["RotorMain"] = hub;
            Fields.Set(shaft,"bladeLength",Span);
            Fields.Set(shaft,"hubRadius",Hinge);
            Fields.Set(shaft,"bladeMass",45f);
            Fields.Set(shaft,"flapSpringUp",21000f);
            Fields.Set(shaft,"flapSpringDown",21000f);
            Fields.Set(shaft,"flapDamp",6700f);
            Fields.Set(shaft,"liftNumber",.0200f);
            Fields.Set(shaft,"washout",8f);
            Fields.Set(shaft,"dragBase",.00100f);
            Fields.Set(shaft,"dragExponent",.20f);
            Fields.Set(shaft,"shaftFriction",800f);
            Fields.Set(shaft,"nominalPower",1250000f);
            Fields.Set(shaft,"torqueLimit",40600f);
            // Like the donor, the French rotor turns clockwise seen from above, so
            // direction and cyclic lead angle stay native.
            Fields.Set(shaft,"nominalRPM",MainRpm);
            Fields.Set(shaft,"pitch",1.12f);
            Fields.Set(shaft,"detachOnEject",false);
            shaft.gameObject.AddComponent<DiscArea>();
            var donor = hub.GetComponentsInChildren<SwashRotor>(true).OrderBy(b => b.name).ToList();
            if (donor.Count != 4) throw new InvalidOperationException("Unexpected Chicane rotor layout");
            for(int i=0; i<donor.Count; i++)
            {
                var blade = donor[i];
                var orientation = Quaternion.AngleAxis(45f-90f*i, Vector3.up);
                blade.hinge.localRotation = orientation;
                blade.hinge.localPosition = orientation * Vector3.forward * Hinge;
                blade.transform.localPosition = Vector3.zero;
                blade.transform.localRotation = Quaternion.identity;
                blade.transform.localScale = Vector3.one;
                var box = blade.GetComponent<BoxCollider>();
                if (box)
                {
                    box.center = Vector3.forward * (.5f * Span);
                    box.size = new Vector3(Dims.BladeChord,.08f,Span);
                }
                var nodes = blade.GetComponentsInChildren<Transform>(true);
                string key = "Blade"+(i+1);
                for(int j=0; j<5; j++)
                {
                    var span = nodes.Single(t => t.name == "segment"+(j+1));
                    span.localPosition = j==0 ? Vector3.zero : Vector3.forward * (Span / 5f);
                    anchors[key+"."+j] = span;
                    if (j == 0) anchors[key] = span;
                }
            }

            var fanPart = parts["tailrotor"];
            var fan = fanPart.GetComponent<DuctedFan>();
            Fields.Set(fan,"gearing",TailRpm/MainRpm);
            // The duct keeps the slipstream as wide as the fan. An open rotor needs twice this disc for the same thrust per watt.
            Fields.Set(fan,"area",2f*Mathf.PI*Dims.TailRadius*Dims.TailRadius);
            Fields.Set(fan,"nominalPower",340000f);
            Fields.Set(fan,"yawCoef",4600f);
            Fields.Set(fan,"responseTime",0f);
            Fields.Set(fan,"criticalParts",new UnitPart[] {fanPart,parts["tailfin"],parts["tail_R"],parts["tail_F"]});
            var force = Fields.Get<Transform>(fan,"thrustVector");
            force.position = fanPart.transform.position;
            // A clockwise main rotor turns the nose to port, so the fan pushes the
            // tail to port and a right pedal asks for more of it.
            force.rotation = root.rotation * Quaternion.LookRotation(Vector3.left,Vector3.up);
            var carrier = new GameObject("Z9_TailRotor").transform;
            carrier.SetParent(fanPart.transform,false);
            carrier.gameObject.AddComponent<TailSpin>().fan = fan;
            anchors["RotorTail"] = carrier;

            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter,"rotorShaft",shaft);
            Fields.Set(filter,"tailRotor",fan);
            // DuctedFan scales thrust by squared RPM ratio. Account for this in the trim lever.
            float rpmRatio = TailRpm / Fields.Get<float>(fan,"maxRPM");
            Fields.Set(filter,"tailRotorDist",6.66f * rpmRatio * rpmRatio);
            var fbw = Fields.Get<object>(filter, "heloFlyByWire");
            Fields.Set(fbw, "maxAngularVel", new Vector3(.85f,1.05f,1.35f));
            Fields.Set(fbw, "gLimit", 3f);
            Fields.Set(Fields.Get<object>(filter,"autoHover"),"hoverBaseThrottle",.55f);
            var perf = aircraft.definition.aircraftParameters;
            Fields.Set(perf,"maxSpeed",86f);
            Fields.Set(perf,"aircraftGLimit",3f);
            Fields.Set(perf,"approachSpeed",48f);
            Fields.Set(perf,"landingSpeed",24f);
            perf.DefaultFuelLevel = .60f;
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.rotorShafts = new[] { shaft };
            autopilot.tailRotor = fan;
            Fields.Set(Fields.Get<object>(autopilot, "hoverController"),"hoverThrottle",.55f);
        }


        // Suspension compression of the authored stance at normal weight.
        internal static float Compression(string key) => key == "GearN" ? .050f : .060f;

        void ConfigureGear()
        {
            var body = root.GetComponent<AeroPart>();
            body.dragArea = 1.00f;
            ((AeroPart)parts["cockpit_F"]).dragArea = .05f;
            foreach (var gear in aircraft.GetComponentsInChildren<LandingGear>(true))
            {
                var hinge = Fields.Get<Transform>(gear, "gearHinge");
                bool nose = hinge.IsChildOf(parts["tailrotor"].transform);
                bool left = !nose && hinge.IsChildOf(parts["shoulder_L"].transform);
                var key = nose ? "GearN" : left ? "GearL" : "GearR";
                float side = left ? -1 : 1;
                var parent = nose ? (AeroPart)parts["cockpit_F"] : body;
                Vector3 pin = nose ? Dims.GearNose : Dims.Mirror(Dims.GearMain,side), stowed = nose ? Dims.GearNoseStowed : Dims.Mirror(Dims.GearMainStowed,side),
                    axle = nose ? Dims.WheelN : Dims.Mirror(Dims.WheelR,side);
                var wheel = Fields.Get<Transform[]>(gear,"wheels")[0];
                var hub = Fields.Get<GameObject>(gear,"unsprung").transform;
                hinge.SetParent(parent.transform,true);
                hinge.position = World(pin);

                // Contact ray, unsprung hub and rendered tyre share one axis.
                var extended = World(axle-Vector3.up*Compression(key));
                gear.transform.rotation = root.rotation;
                gear.transform.position += extended - hub.position;
                hub.localRotation = Quaternion.identity;
                wheel.localPosition = Vector3.zero;
                wheel.localRotation = Quaternion.identity;
                float radius = axle.y, travel = nose ? .34f : .40f;
                Fields.Set(gear,"attachedPart",parent);
                Fields.Set(gear,"wheelRadius",radius);
                Fields.Set(gear,"suspensionTravel",travel);
                Fields.Set(gear,"springRate",nose ? 172000f : 232000f);
                Fields.Set(gear,"dampingRate",nose ? 13500f : 21000f);
                Fields.Set(gear,"maxCompression",travel-.03f);
                Fields.Set(gear,"contactArea",nose ? .040f : .045f);
                Fields.Set(gear,"mass",nose ? 28f : 46f);
                Fields.Set(gear,"extendedDrag",parent.dragArea+(nose ? .10f : .22f));
                var bump = Fields.Get<GameObject>(gear,"bumpStop").transform;
                bump.SetPositionAndRotation(extended + root.up*(travel-radius),root.rotation);
                Fields.Set(gear,"castPoint",bump);
                if (nose)
                {
                    // The donor steers a wheel at the tail. This one leads, so it turns the other way, and the tyre grips along
                    // the steered hub.
                    Fields.Set(gear,"steeringLock",32f);
                    Fields.Set(gear,"axle",hub);
                }

                // The native actuator turns the hinge about its own X axis. Lay that axis across the plane from the lowered to the
                // stowed leg, on a level bearing that starts at zero.
                Vector3 open = axle-pin, closed = stowed-pin;
                float swing = Vector3.Angle(open,closed);
                var bearing = new GameObject(key+"_Bearing").transform;
                bearing.SetParent(parent.transform,false);
                bearing.position = hinge.position;
                bearing.rotation = root.rotation*Quaternion.FromToRotation(Vector3.right,Vector3.Cross(open,closed).normalized);
                var children = Enumerable.Range(0,hinge.childCount).Select(hinge.GetChild).ToArray();
                foreach (var child in children) child.SetParent(parent.transform,true);
                hinge.SetParent(bearing,false);
                hinge.localPosition = Vector3.zero;
                hinge.localRotation = Quaternion.identity;
                foreach (var child in children) child.SetParent(hinge,true);
                // The first leg that locks ends the movement of all three, so they take the same time.
                Fields.Set(gear,"foldDegrees",swing);
                Fields.Set(gear,"foldSpeed",swing/3f);
                Fields.Set(gear,"hingeBaseAngles",Vector3.zero);
                Fields.Set(gear,"hingeFoldMotion",Vector3.zero);
                Fields.Set(gear,"strutRotation",0f);
                Fields.Set(gear,"gearDoors",new List<LandingGear.GearDoor>());
                Fields.Set(gear,"movingParts",Array.CreateInstance(HarmonyLib.AccessTools.Field(typeof(LandingGear),"movingParts").FieldType.GetElementType(),0));
                GearVisuals.Bind(this,root,key,hinge,hub,wheel,swing);
                anchors.Add(key,hinge);
                wheels.Add(key,hinge.GetComponent<GearVisuals>().wheel);
            }
        }

        void ConfigureCrew()
        {
            foreach (var pilot in aircraft.pilots)
            {
                bool captain = aircraft.cockpitViewPoint.IsChildOf(pilot.transform);
                var part = parts[captain ? "cockpit_R" : "cockpit_F"];
                pilot.transform.SetParent(part.transform,true);
                Fields.Set(pilot,"unitPart",part);
                var eye = pilot.GetComponentsInChildren<Transform>(true).First(t => t.name == "helmetCamPoint");
                // The commander flies from the right seat.
                var position = captain ? Dims.PilotEye : Dims.CrewEye;
                pilot.transform.position += World(position) - eye.position;
                // Crew meshes are not part of the generated airframe. Keep the native
                // pilot and camera logic active, cull only the tiny distant renderers.
                var crew = pilot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh && r.name == "renderer_pilot").Cast<Renderer>().ToArray();
                if (crew.Length > 0)
                {
                    var node = new GameObject("Z9_Crew_LOD");
                    node.transform.SetParent(pilot.transform,false);
                    var lod = node.AddComponent<LODGroup>();
                    lod.SetLODs(new[] { new LOD(.042f,crew) });
                    lod.localReferencePoint = Vector3.zero;
                    lod.size = LodSize;
                }
            }
        }

        static Mesh LampLens(bool landing=false)
        {
            // Close the landing lens into the metal trim. Its full-width shoulder
            // clears the baked reflector at every azimuth, including facet centres.
            int n=landing?32:12;
            var v=new Vector3[(landing?3:2)*n+1];
            var uv=new Vector2[v.Length];
            var tris=new int[(landing?15:9)*n];
            v[2*n]=Vector3.forward*.32f;
            uv[2*n]=Vector2.one*.5f;
            for(int i=0;i<n;i++)
            {
                float a=2f*Mathf.PI*i/n;
                var r=new Vector3(Mathf.Cos(a),Mathf.Sin(a),0);
                v[i]=landing?r+Vector3.forward*.07f:r;
                v[n+i]=r*.78f+Vector3.forward*.23f;
                uv[i]=Vector2.one*.5f+(Vector2)r*.5f;
                uv[n+i]=Vector2.one*.5f+(Vector2)r*.39f;
                int j=(i+1)%n;
                new[]{i,j,n+j,i,n+j,n+i,n+i,n+j,2*n}.CopyTo(tris,i*9);
                if (landing)
                {
                    int k=2*n+1;
                    v[k+i]=r-Vector3.forward*.055f;
                    uv[k+i]=uv[i];
                    new[]{k+i,k+j,j,k+i,j,i}.CopyTo(tris,9*n+i*6);
                }
            }
            var mesh=new Mesh {name="Z9_LampLens",vertices=v,uv=uv,triangles=tris};
            mesh.RecalculateNormals(); mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            return mesh;
        }

        void ConfigureLights()
        {
            // The stock manager switches each renderer's material on gear and
            // part events. Retarget it to an original lens renderer.
            var manager = aircraft.GetComponentInChildren<NavLights>(true);
            var lens=LampLens();
            var landingLens=LampLens(true);
            foreach (var row in Fields.Get<Array>(manager,"navLights"))
            {
                var lamp = Fields.Get<Renderer>(row,"renderer").transform;
                float side = lamp.name.EndsWith("_L") ? -1 : 1;
                Transform parent;
                Vector3 p,aim;
                float radius;
                float depth = 0f;
                if (lamp.name.StartsWith("navlight"))
                {
                    // On the outer faces of the tailplane's end fins.
                    parent = anchors[side < 0 ? "StabilizerL" : "StabilizerR"];
                    p = Dims.Mirror(Dims.NavLamp,side)+Vector3.right*(side*.0115f);
                    aim = Vector3.right*side;
                    radius = .030f; depth = .042f;
                }
                else if (lamp.name.StartsWith("spotlight"))
                {
                    parent = anchors["NoseBay"];
                    aim = LandingLamp.Axis(side);
                    p = LandingLamp.Origin(side) + aim*LandingLamp.Seat;
                    radius = LandingLamp.Radius;
                }
                else if (lamp.name == "taillight")
                {
                    parent = anchors["Fin"];
                    p = Dims.TailLamp+Vector3.back*.018f;
                    aim = Vector3.back;
                    radius = .029f; depth = .030f;
                }
                else continue;
                lamp.SetParent(parent,true);
                lamp.position = World(p);
                lamp.rotation = Quaternion.LookRotation(root.TransformDirection(aim),root.up);
                if (parent == anchors["NoseBay"])
                {
                    // Each stock beam and flare shares a transform with a model-specific
                    // offset. Keep the native switch, but seat the effects on our glass.
                    foreach (var effect in Fields.Get<GameObject[]>(row,"objects"))
                    {
                        if (!effect || effect.transform == lamp) continue;
                        effect.transform.SetParent(lamp, true);
                        effect.transform.localPosition = Vector3.zero;
                        effect.transform.localRotation = Quaternion.identity;
                    }
                }
                else
                    foreach(var light in lamp.GetComponentsInChildren<Light>(true))
                        light.transform.rotation = lamp.rotation;
                Fields.Set(row,"part",parent.GetComponent<UnitPart>());
                // Give the insert a fresh renderer without rescaling the original
                // light, flare or beam objects that are switched by the same row.
                var emitter = new GameObject("Z9_Lens_"+lamp.name) {layer=parent.gameObject.layer};
                emitter.transform.SetParent(parent,false);
                emitter.transform.position = lamp.position;
                emitter.transform.rotation = lamp.rotation;
                emitter.transform.localScale = new Vector3(radius,radius,depth > 0f ? depth/.32f : radius);
                emitter.AddComponent<MeshFilter>().sharedMesh=parent==anchors["NoseBay"]?landingLens:lens;
                var renderer = emitter.AddComponent<MeshRenderer>();
                renderer.sharedMaterial=Fields.Get<Renderer>(row,"renderer").sharedMaterial;
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                Fields.Set(row,"renderer",renderer);
                var lod=emitter.AddComponent<LODGroup>();
                lod.SetLODs(new[]{new LOD(.00035f,new Renderer[]{renderer})});
                lod.size=2f;
            }
        }

        void RetireDonorEquipment()
        {
            aircraft.weaponManager.hardpointSets = Array.Empty<HardpointSet>();
            foreach (var t in parts["turretMount"].GetComponentsInChildren<Turret>(true))
                t.gameObject.SetActive(false);
            foreach (var door in aircraft.GetComponentsInChildren<BayDoor>(true))
            {
                var parent = door.transform.parent;
                var top = parent && parent.name.StartsWith("weaponDoorHinge",StringComparison.Ordinal) ? parent : door.transform;
                top.gameObject.SetActive(false);
            }
        }

        // One stabilised ball under the nose carries the camera, the laser and the
        // search sight. All three are lost with it.
        void ConfigureSensors()
        {
            var ball = parts["turretMount"];
            var yoke = new GameObject("Z9_SightYoke").transform;
            yoke.SetParent(ball.transform,false);
            yoke.SetPositionAndRotation(World(Dims.Chin),root.rotation);
            var globe = new GameObject("Z9_SightBall").transform;
            globe.SetParent(yoke,false);
            links.Add("Chin.Yoke",yoke);
            links.Add("Chin.Ball",globe);
            var sight = ball.gameObject.AddComponent<SightBall>();
            sight.yoke = yoke; sight.ball = globe; sight.part = ball;

            var camera = aircraft.GetComponentInChildren<TargetCam>(true);
            if (camera)
            {
                Fields.Set(camera,"attachedPart",ball);
                foreach (var name in new[] { "camMountForward", "camMountRear", "camMountLanding" })
                {
                    var mount = Fields.Get<Transform>(camera,name);
                    if (!mount) continue;
                    var turn = mount.localRotation;
                    bool landing = name == "camMountLanding";
                    mount.SetParent(landing ? parts["cockpit_F"].transform : ball.transform,false);
                    // The hull hides everything astern of the nose, so the rear view starts under the tail boom.
                    mount.position = World(landing ? new Vector3(0f,.33f,2.10f) : 
                        name == "camMountRear" ? new Vector3(0f,.75f,-5.8f) : Dims.Chin);
                    mount.localRotation = turn;
                }
            }
            foreach (var laser in aircraft.GetComponentsInChildren<LaserDesignator>(true))
                Fields.Set(laser,"unitPart",ball);
            var detector = aircraft.GetComponentInChildren<TargetDetector>(true);
            if (detector)
            {
                var scan = new GameObject("Z9_Scanner").transform;
                scan.SetParent(ball.transform,false);
                scan.SetPositionAndRotation(World(Dims.Chin),root.rotation);
                Fields.Set(detector,"scanner",scan);
            }
            var flares = aircraft.GetComponentInChildren<FlareEjector>(true);
            foreach (var point in flares ? Fields.Get<FlareEjector.EjectionPoint[]>(flares,"ejectionPoints") : Array.Empty<FlareEjector.EjectionPoint>())
            {
                if (point == null || !point.transform) continue;
                float side = point.transform.name.EndsWith("L",StringComparison.Ordinal) ? -1f : 1f;
                point.transform.SetParent(parts["tail_F"].transform,false);
                point.transform.SetPositionAndRotation(World(Dims.Mirror(Dims.Dispenser,side)),
                    root.rotation*Quaternion.LookRotation(new Vector3(side*.90f,-.28f,-.25f)));
                point.part = parts["tail_F"];
            }
        }

        // One stores station on the end of each gull beam, as on the real aircraft, and the belly hook.
        internal void AddStations(Func<string,WeaponMount> find)
        {
            var pylons = HarmonyLib.AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            Hardpoint Point(string name, UnitPart part, Vector3 position, int index)
            {
                var node = new GameObject(name) { layer = aircraft.gameObject.layer };
                node.transform.SetParent(part.transform,false);
                node.transform.SetPositionAndRotation(World(position),root.rotation);
                var point = new Hardpoint { transform = node.transform, part = part, HardpointIndex = index,
                    bayDoors = Array.Empty<BayDoor>(), BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>() };
                pylons.SetValue(point,Array.CreateInstance(pylons.FieldType.GetElementType(),0));
                return point;
            }
            HardpointSet Set(string name, string[] keys, params Hardpoint[] points)
            {
                var options = new List<WeaponMount> { null };
                options.AddRange(keys.Select(find).Where(m => m));
                return new HardpointSet { name = name, precludingHardpointSets = new List<byte>(),
                    weaponOptions = options, hardpoints = points.ToList() };
            }
            aircraft.weaponManager.hardpointSets = new[]
            {
                Set("Left Pylon",Fit.PylonStock,Point("Z9_Pylon_L",parts["wingtip_L"],Dims.Mirror(Dims.Pylon,-1f),0)),
                Set("Right Pylon",Fit.PylonStock,Point("Z9_Pylon_R",parts["wingtip_R"],Dims.Mirror(Dims.Pylon,1f),1)),
                Set("Sling Hook",Fit.HookStock,
                    Point("Z9_Sling",root.GetComponent<AeroPart>(),Dims.Hook,-1))
            };
        }

        void ConfigureDamagePhysics()
        {
            var body = root.GetComponent<AeroPart>();
            var tail = (AeroPart)parts["tail_F"];
            var tear = tail.Joints?.FirstOrDefault()?.breakSound;
            var small = Fields.Get<GameObject[]>(parts["engine_L"], "disintegrationEffects");
            var medium = Fields.Get<GameObject[]>(tail, "disintegrationEffects");

            // Each visible owner has a native load path. Keep underlying stock armour,
            // damage channels, ignition and failure handlers. Solver iterations are
            // raised on the long boom and mast to limit flex at the cut planes.
            void Tune(string name, float kg, string parent, float limit, float threshold, float area = -1f)
            {
                var part = (AeroPart)parts[name];
                part.mass = kg;
                Fields.Set(part,"baseMass",0f);
                Fields.Set(part,"centerOfMass",null);
                Fields.Set(part,"structuralThreshold",threshold);
                Fields.Set(part,"disintegrateObjects",Array.Empty<GameObject>());
                var fragments = kg >= 300 ? medium : small;
                if (fragments != null) Fields.Set(part,"disintegrationEffects",fragments);
                if (area >= 0f) part.SetWingArea(area);
                if (part == body) part.Joints = Array.Empty<PartJoint>();
                else
                {
                    var carrier = parent == null ? body : parts[parent];
                    part.Joints = new[] { new PartJoint
                    {
                        connectedPart = carrier, tensor = null, anchor = null,
                        breakForce = limit, breakTorque = limit, breakSound = tear,
                        // From 20 on, game 0.35 builds a sprung hinge instead of a fixed joint. StiffenJoints raises the solver.
                        solverIterations = 6
                    }};
                }
            }
            // Native rigid mass 2,204 kg. SwashRotor contributes a separate blade
            // weight of 4*45*1.225 = 220 kg equivalent at sea level in the sim.
            Tune(body.name,560,null,0,-100,0f);
            Tune("cockpit_R",190,null,128000,-60,0f);
            Tune("cockpit_F",200,"cockpit_R",92000,-45,0f);
            Tune("canopyframe",42,"cockpit_R",35000,-20,0f);
            Tune("nose",58,"cockpit_F",27000,-20,0f);
            Tune("turretMount",40,"cockpit_F",17000,-15,0f);
            Tune("rotorhub",290,null,340000,-40,0f);
            Tune("tail_F",78,null,108000,-30,0f);
            Tune("tail_R",52,"tail_F",78000,-30,0f);
            Tune("tailfin",58,"tail_R",58000,-25,1.05f);
            Tune("tailrotor",32,"tailfin",36000,-15,0f);
            ((AeroPart)parts["tail_F"]).dragArea = .03f;
            ((AeroPart)parts["tail_R"]).dragArea = .03f;
            ((AeroPart)parts["tailfin"]).dragArea = .03f;
            ((AeroPart)parts["tailrotor"]).dragArea = .03f;

            foreach (var side in new[] { "L", "R" })
            {
                Tune("elevator_"+side,16,"tail_R",19000,-12,.70f);
                Tune("weaponbay_"+side,46,null,52000,-30,0f);
                Tune("wing_"+side,40,null,62000,-20,.10f);
                Tune("wingtip_"+side,24,"wing_"+side,36000,-15,.05f);
                Tune("engine_"+side,128,null,58000,-40,0f);
                Tune("intake_"+side,14,"engine_"+side,17000,-15,0f);
                Tune("exhaust_"+side,16,"engine_"+side,19000,-18,0f);
                Tune("shoulder_"+side,18,"cockpit_R",17000,-15,0f);
                ((AeroPart)parts["shoulder_"+side]).dragArea = .01f;
                ((AeroPart)parts["wing_"+side]).dragArea = .05f;
                ((AeroPart)parts["wingtip_"+side]).dragArea = .05f;
                var engine = parts["engine_"+side].GetComponent<TurbineEngine>();
                Fields.Set(engine,"maxPower",600000f);
                Fields.Set(engine,"maxFuelConsumption",.046f);
                var failure = Fields.Get<Transform>(engine,"failureTransform");
                if (failure) failure.position = engine.transform.position;
                // Straight pipes that end beside the spine.
                float across = side == "L" ? -1f : 1f;
                var lip = World(Dims.Mirror(Dims.Exhaust+Dims.ExhaustFlow*.08f,across));
                var flow = root.rotation*Quaternion.LookRotation(Dims.Mirror(Dims.ExhaustFlow,across));
                foreach (var haze in Fields.Get<ParticleSystem[]>(engine,"heatHazeParticles") ?? Array.Empty<ParticleSystem>())
                    if (haze) haze.transform.SetPositionAndRotation(lip,flow);
                var heat = Fields.Get<Transform>(engine,"IRSourceTransform");
                if (heat) heat.SetPositionAndRotation(lip,flow);
            }
            // Independent fuel cells. Native RecalcFuelCapacity sums these on spawn.
            foreach (var tank in aircraft.GetComponentsInChildren<FuelTank>(true))
            {
                var carrier = tank.GetComponent<UnitPart>();
                Fields.Set(tank,"part",carrier);
                float kg = carrier == body ? 330f : 290f;
                Fields.Set(tank,"fuelCapacity",kg);
                tank.fuelMass = kg;
            }
            var canopy = parts["canopyframe"].GetComponent<Canopy>();
            if (canopy)
            {
                canopy.attachedPart = (AeroPart)parts["canopyframe"];
                canopy.ejectionTransform = null;
                Fields.Set(canopy,"glassRenderers",Array.Empty<Renderer>());
                var hinges = Fields.Get<Array>(canopy,"canopyHinges");
                if (hinges != null)
                    Fields.Set(canopy,"canopyHinges",Array.CreateInstance(hinges.GetType().GetElementType(),0));
            }
            var systems = aircraft.gameObject.AddComponent<Z9DamageSystems>();
            systems.aircraft = aircraft;
            systems.mast = parts["rotorhub"];
            systems.shaft = systems.mast.GetComponent<RotorShaft>();
            systems.engineL = parts["engine_L"];
            systems.engineR = parts["engine_R"];
            systems.fuelL = parts["weaponbay_L"];
            systems.fuelR = parts["weaponbay_R"];
            systems.forward = parts["cockpit_F"];
        }
    }
}

