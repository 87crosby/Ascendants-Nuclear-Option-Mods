using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MH60X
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

    public sealed class TailSpin : MonoBehaviour
    {
        public DuctedFan fan;
        float angle;
        void LateUpdate()
        {
            if (!fan) return;
            // Scale the native fan speed to the visible five-blade rotor. The hub
            // leans twenty degrees, so it spins about that inclined shaft.
            angle = Mathf.Repeat(angle - 6f * Time.deltaTime * Airframe.TailVisualRpm * fan.GetRPM() / Airframe.TailRpm, 360f);
            transform.localRotation = Quaternion.AngleAxis(angle, Airframe.TailShaft);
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
        internal const float RootHeight = 2.05f;
        // The native fan and AI expect a high geared RPM. Art and instruments use the physical gear ratio.
        internal const float MainRpm = 258f, TailRpm = 2800f, TailVisualRpm = 1190f;
        internal const float Radius = 8.18f, Hinge = 1f, Span = Radius - Hinge;
        internal const float LodSize = 16.4f;
        internal static readonly Vector3 TailShaft = new Vector3(.93969f, .34202f, 0f);
        internal static readonly Vector3 Sight = new Vector3(0f, .82f, 4.58f);
        // The view starts just under the window, so the nose never fills the picture.
        internal static readonly Vector3 SightEye = new Vector3(0f, .60f, 4.68f);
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
            throw new InvalidOperationException("Unknown MH-60X mesh owner " + owner);
        }
        internal Transform ColliderOwner(string owner)
        {
            if (owner == "Chin") return parts["turretMount"].transform;
            if (owner == "RotorTail") return parts["tailrotor"].transform;
            if (owner == "RotorMain") return parts["rotorhub"].transform;
            if (owner.StartsWith("Gear",StringComparison.Ordinal))
                return owner == "GearN" ? parts["tail_R"].transform : root;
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
            ConfigureWindows();
            ConfigureSensors();
            ConfigureDamagePhysics();
            var art = new Model(this, aircraft);
            art.Attach();
            AnalogInstruments.Install(this, aircraft);
            RotorExposure.AddTo(aircraft, art.Glass);
            art.BindColliders();
            var distribution = aircraft.gameObject.AddComponent<MassDistribution>();
            distribution.parts = parts.Values.ToArray();
            distribution.centres = distribution.parts.Select(p => p.transform == root
                ? new Vector3(0f, -.42f, .95f)
                : p == parts["rotorhub"] ? new Vector3(0f,-.62f,0f) : Vector3.zero).ToArray();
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
            Place("Cabin", "cockpit_R", null, 0f, 1.45f, 2.20f);
            Place("Canopy", "canopyframe", "cockpit_R", 0f, 1.90f, 3.50f);
            Place("NoseBay", "cockpit_F", "cockpit_R", 0f, 1.25f, 3.10f);
            Place("Nose", "nose", "cockpit_F", 0f, 1.10f, 4.30f);
            Place("Chin", "turretMount", "cockpit_F", 0f, .82f, 4.58f);
            Place("RotorMast", "rotorhub", null, 0f, 3.75f, 0f);
            Place("Tail", "tail_F", null, 0f, 1.59f, -5.0f, true);
            Place("TailAft", "tail_R", "tail_F", 0f, 1.55f, -7.0f, true);
            Place("Fin", "tailfin", "tail_R", 0f, 2.60f, -8.90f, true);
            Place("RotorTail", "tailrotor", "tailfin", .47f, 3.74f, -9.92f);
            foreach (var side in new[] { -1f, 1f })
            {
                string s = side < 0 ? "L" : "R";
                Place("FuelBay"+s,"weaponbay_"+s,null,side*.50f,1.24f,-2.88f);
                Place("Engine"+s,"engine_"+s,null,side*.86f,2.73f,-.97f);
                Place("Intake"+s,"intake_"+s,"engine_"+s,side*.86f,2.73f,.30f);
                Place("Exhaust"+s,"exhaust_"+s,"engine_"+s,side*1.00f,2.82f,-2.58f);
                Place("Wing"+s,"wing_"+s,null,side*1.75f,2.13f,1.00f,true);
                Place("Wing"+s+"Tip","wingtip_"+s,"wing_"+s,side*2.90f,2.05f,.98f,true);
                Place("Stabilizer"+s,"elevator_"+s,"tailfin",side*1.10f,1.72f,-8.95f,true);
                Place("Clam"+s,"shoulder_"+s,null,side*1.12f,1.42f,-.14f);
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
            Fields.Set(shaft,"bladeMass",92f);
            Fields.Set(shaft,"flapSpringUp",46000f);
            Fields.Set(shaft,"flapSpringDown",46000f);
            Fields.Set(shaft,"flapDamp",18500f);
            Fields.Set(shaft,"liftNumber",.0560f);
            Fields.Set(shaft,"washout",7f);
            Fields.Set(shaft,"dragBase",.00090f);
            Fields.Set(shaft,"dragExponent",.70f);
            Fields.Set(shaft,"shaftFriction",3100f);
            Fields.Set(shaft,"nominalPower",2950000f);
            Fields.Set(shaft,"torqueLimit",131000f);
            Fields.Set(shaft,"nominalRPM",MainRpm);
            // The donor turns clockwise seen from above. This rotor turns the other
            // way, and the cyclic lead angle changes sign with it.
            Fields.Set(shaft,"turnDirection",RotorShaft.TurnDirection.anticlockwise);
            Fields.Set(shaft,"phaseLag",50f);
            Fields.Set(shaft,"pitch",.92f);
            Fields.Set(shaft,"detachOnEject",false);
            shaft.gameObject.AddComponent<DiscArea>();
            var donor = hub.GetComponentsInChildren<SwashRotor>(true).OrderBy(b => b.name).ToList();
            if (donor.Count != 4) throw new InvalidOperationException("Unexpected Chicane rotor layout");
            var fifth = Object.Instantiate(donor[0].hinge.gameObject, hub, false);
            fifth.name = "hinge5";
            var extra = fifth.GetComponentInChildren<SwashRotor>(true);
            extra.name = "blade5";
            donor.Add(extra);
            var mask = aircraft.GetComponent<OriginalRendererMask>();
            mask.originals = mask.originals.Concat(fifth.GetComponentsInChildren<MeshRenderer>(true)).ToArray();
            Fields.Set(shaft,"rotors",donor.ToArray());
            for(int i=0; i<donor.Count; i++)
            {
                var blade = donor[i];
                var orientation = Quaternion.AngleAxis(36f-72f*i, Vector3.up);
                blade.hinge.localRotation = orientation;
                blade.hinge.localPosition = orientation * Vector3.forward * Hinge;
                blade.transform.localPosition = Vector3.zero;
                blade.transform.localRotation = Quaternion.identity;
                blade.transform.localScale = Vector3.one;
                var box = blade.GetComponent<BoxCollider>();
                if (box)
                {
                    box.center = Vector3.forward * (.5f * Span);
                    box.size = new Vector3(.53f,.095f,Span);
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
            Fields.Set(fan,"area",Mathf.PI*1.675f*1.675f);
            Fields.Set(fan,"nominalPower",520000f);
            Fields.Set(fan,"yawCoef",-12200f);
            Fields.Set(fan,"responseTime",0f);
            Fields.Set(fan,"criticalParts",new UnitPart[] {fanPart,parts["tailfin"],parts["tail_R"],parts["tail_F"]});
            var force = Fields.Get<Transform>(fan,"thrustVector");
            force.position = fanPart.transform.position;
            // A counterclockwise main rotor turns the nose to starboard, so the tail
            // rotor pushes to starboard and a right pedal asks for less of it.
            force.rotation = root.rotation * Quaternion.LookRotation(Vector3.right,Vector3.up);
            var carrier = new GameObject("MH60X_TailRotor").transform;
            carrier.SetParent(fanPart.transform,false);
            carrier.gameObject.AddComponent<TailSpin>().fan = fan;
            anchors["RotorTail"] = carrier;

            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter,"rotorShaft",shaft);
            Fields.Set(filter,"tailRotor",fan);
            // DuctedFan scales thrust by squared RPM ratio. Account for this in the trim lever.
            float rpmRatio = TailRpm / Fields.Get<float>(fan,"maxRPM");
            Fields.Set(filter,"tailRotorDist",9.92f * rpmRatio * rpmRatio);
            var fbw = Fields.Get<object>(filter, "heloFlyByWire");
            Fields.Set(fbw, "maxAngularVel", new Vector3(.72f,.92f,1.08f));
            Fields.Set(fbw, "gLimit", 2.8f);
            Fields.Set(Fields.Get<object>(filter,"autoHover"),"hoverBaseThrottle",.39f);
            var perf = aircraft.definition.aircraftParameters;
            Fields.Set(perf,"maxSpeed",96f);
            Fields.Set(perf,"aircraftGLimit",2.8f);
            Fields.Set(perf,"approachSpeed",55f);
            Fields.Set(perf,"landingSpeed",27f);
            perf.DefaultFuelLevel = .60f;
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.rotorShafts = new[] { shaft };
            autopilot.tailRotor = fan;
            Fields.Set(Fields.Get<object>(autopilot, "hoverController"),"hoverThrottle",.39f);
        }


        // Static authored stance, compression removed on the rolling meshes and
        // restored by native suspension load. Keep foldDegrees valid for the engine.
        internal static float Compression(string key) => key == "GearN" ? .055f : .065f;

        void ConfigureGear()
        {
            // The legs hang in the wind in every gear state, so their drag belongs to the parts that carry them.
            root.GetComponent<AeroPart>().dragArea += .52f;
            ((AeroPart)parts["tail_R"]).dragArea += .035f;
            aircraft.gameObject.AddComponent<FixedGear>().aircraft = aircraft;
            foreach (var gear in aircraft.GetComponentsInChildren<LandingGear>(true))
            {
                var hinge = Fields.Get<Transform>(gear, "gearHinge");
                bool tail = hinge.IsChildOf(parts["tailrotor"].transform);
                bool left = !tail && hinge.IsChildOf(parts["shoulder_L"].transform);
                var key = tail ? "GearN" : left ? "GearL" : "GearR";
                float side = left ? -1 : 1;
                var parent = tail ? (AeroPart)parts["tail_R"] : root.GetComponent<AeroPart>();
                // The native actuator compares the hinge with its parent. Give every
                // leg its own level bearing at the pin of the swinging arm.
                var mount = tail ? new Vector3(0f,.86f,-7.09f) : new Vector3(side*1.17f,.76f,2.42f);
                var bearing = new GameObject(key+"_Bearing").transform;
                bearing.SetParent(parent.transform,false);
                bearing.SetPositionAndRotation(World(mount),root.rotation);
                hinge.SetParent(bearing,true);
                hinge.localPosition = Vector3.zero;
                hinge.localRotation = Quaternion.identity;
                Fields.Set(gear,"attachedPart",parent);

                // Contact ray, unsprung hub and rendered tyre share one axis.
                var axle = tail ? new Vector3(0f,.20f,-7.43f) : new Vector3(side*1.35f,.33f,1.38f);
                var extended = World(axle-Vector3.up*Compression(key));
                var wheel = Fields.Get<Transform[]>(gear,"wheels")[0];
                var hub = Fields.Get<GameObject>(gear,"unsprung").transform;
                gear.transform.rotation = root.rotation;
                gear.transform.position += extended - hub.position;
                hub.localRotation = Quaternion.identity;
                wheel.localPosition = Vector3.zero;
                wheel.localRotation = Quaternion.identity;
                float radius = axle.y, travel = tail ? .34f : .48f;
                Fields.Set(gear,"wheelRadius",radius);
                Fields.Set(gear,"suspensionTravel",travel);
                Fields.Set(gear,"springRate",tail ? 160000f : 410000f);
                Fields.Set(gear,"dampingRate",tail ? 13200f : 36600f);
                Fields.Set(gear,"maxCompression",travel-.04f);
                Fields.Set(gear,"contactArea",tail ? .045f : .085f);
                Fields.Set(gear,"extendedDrag",parent.dragArea);
                var bump = Fields.Get<GameObject>(gear,"bumpStop").transform;
                bump.SetPositionAndRotation(extended + root.up*(travel-radius),root.rotation);
                Fields.Set(gear,"castPoint",bump);
                Fields.Set(gear,"hingeFoldMotion",Vector3.zero);
                Fields.Set(gear,"strutRotation",0f);
                anchors.Add(key,hinge);
                wheels.Add(key,wheel);
                GearVisuals.Bind(this,root,key,hinge,wheel);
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
                var position = new Vector3(captain ? -.50f : .50f,1.86f,3.00f);
                pilot.transform.position += World(position) - eye.position;
                // Crew meshes are not part of the generated airframe. Keep the native
                // pilot and camera logic active, cull only the tiny distant renderers.
                var crew = pilot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh && r.name == "renderer_pilot").Cast<Renderer>().ToArray();
                if (crew.Length > 0)
                {
                    var node = new GameObject("MH60X_Crew_LOD");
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
            var mesh=new Mesh {name="MH60X_LampLens",vertices=v,uv=uv,triangles=tris};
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
                    parent = anchors[side < 0 ? "WingLTip" : "WingRTip"];
                    p = new Vector3(side*3.410f,2.035f,1.09f);
                    aim = Vector3.right*side;
                    radius = .037f; depth = .056f;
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
                    p = new Vector3(0f,3.78f,-10.715f);
                    aim = Vector3.back;
                    radius = .038f; depth = .048f;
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
                var emitter = new GameObject("MH60X_Lens_"+lamp.name) {layer=parent.gameObject.layer};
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

        // The pane of each gunner's window slides forward when a gun is fitted.
        void ConfigureWindows()
        {
            foreach (var side in new[] { "L", "R" })
            {
                var pane = new GameObject("MH60X_Pane"+side).transform;
                pane.SetParent(parts["cockpit_R"].transform,false);
                pane.SetPositionAndRotation(World(new Vector3(side == "L" ? -1.2f : 1.2f,1.71f,1.765f)),root.rotation);
                links.Add("Cabin.Pane"+side,pane);
                // The arm that holds a window gun. WindowMount shows it while a gun is fitted.
                var arm = new GameObject("MH60X_GunArm"+side).transform;
                arm.SetParent(parts["cockpit_R"].transform,false);
                arm.SetPositionAndRotation(World(new Vector3(side == "L" ? -1.2f : 1.2f,1.33f,1.765f)),root.rotation);
                arm.gameObject.SetActive(false);
                links.Add("Cabin.GunArm"+side,arm);
            }
        }

        // One stabilised ball under the nose carries the camera, the laser and the
        // search sight. All three are lost with it.
        void ConfigureSensors()
        {
            var ball = parts["turretMount"];
            var yoke = new GameObject("MH60X_SightYoke").transform;
            yoke.SetParent(ball.transform,false);
            yoke.SetPositionAndRotation(World(Sight),root.rotation);
            var globe = new GameObject("MH60X_SightBall").transform;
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
                    mount.position = World(landing ? new Vector3(0f,.52f,3.45f) : 
                        name == "camMountRear" ? new Vector3(0f,.45f,-7f) : SightEye);
                    mount.localRotation = turn;
                }
            }
            foreach (var laser in aircraft.GetComponentsInChildren<LaserDesignator>(true))
                Fields.Set(laser,"unitPart",ball);
            var detector = aircraft.GetComponentInChildren<TargetDetector>(true);
            if (detector)
            {
                var scan = new GameObject("MH60X_Scanner").transform;
                scan.SetParent(ball.transform,false);
                scan.SetPositionAndRotation(World(SightEye),root.rotation);
                Fields.Set(detector,"scanner",scan);
            }
            var flares = aircraft.GetComponentInChildren<FlareEjector>(true);
            foreach (var point in flares ? Fields.Get<FlareEjector.EjectionPoint[]>(flares,"ejectionPoints") : Array.Empty<FlareEjector.EjectionPoint>())
            {
                if (point == null || !point.transform) continue;
                float side = point.transform.name.EndsWith("L",StringComparison.Ordinal) ? -1f : 1f;
                point.transform.SetParent(parts["tail_F"].transform,false);
                point.transform.SetPositionAndRotation(World(new Vector3(side*.72f,1.40f,-4.85f)),
                    root.rotation*Quaternion.LookRotation(new Vector3(side*.90f,-.18f,-.35f)));
                point.part = parts["tail_F"];
            }
        }

        // Two stores stations on each stub wing, inner on the panel and outer on
        // the detachable tip, one gun in each gunner's window, the cabin and the belly hook.
        internal void AddStations(Func<string,WeaponMount> find)
        {
            var pylons = HarmonyLib.AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            Hardpoint Point(string name, UnitPart part, Vector3 position, int index, float turn = 0f)
            {
                var node = new GameObject(name) { layer = aircraft.gameObject.layer };
                node.transform.SetParent(part.transform,false);
                node.transform.SetPositionAndRotation(World(position),root.rotation*Quaternion.Euler(0f,turn,0f));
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
                Set("Inner Pylons",Fit.InnerStock,
                    Point("MH60X_Inner_L",parts["wing_L"],new Vector3(-2.15f,1.60f,1.0f),0),
                    Point("MH60X_Inner_R",parts["wing_R"],new Vector3(2.15f,1.60f,1.0f),1)),
                Set("Outer Pylons",Fit.OuterStock,
                    Point("MH60X_Outer_L",parts["wingtip_L"],new Vector3(-2.86f,1.555f,.98f),2),
                    Point("MH60X_Outer_R",parts["wingtip_R"],new Vector3(2.86f,1.555f,.98f),3)),
                Set("Gunner Windows",Fit.WindowStock,
                    Point("MH60X_Window_L",parts["cockpit_R"],new Vector3(-Payloads.GunX,Payloads.GunUp,Payloads.GunAhead),-1,-Payloads.GunTurn),
                    Point("MH60X_Window_R",parts["cockpit_R"],new Vector3(Payloads.GunX,Payloads.GunUp,Payloads.GunAhead),-1,Payloads.GunTurn)),
                Set("Cabin",Fit.CabinStock,
                    Point("MH60X_Cabin",root.GetComponent<AeroPart>(),new Vector3(0f,Payloads.FloorUp,0f),-1)),
                Set("Sling Hook",Fit.HookStock,
                    Point("MH60X_Sling",root.GetComponent<AeroPart>(),new Vector3(0f,.56f,0f),-1))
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
            // Native rigid mass 5,140 kg. With the blades this is the 5,700 kg empty weight.
            // SwashRotor contributes a separate blade
            // weight of 5*92*1.225 = 564 kg equivalent at sea level in the sim.
            Tune(body.name,1778,null,0,-100,0f);
            Tune("cockpit_R",450,null,205000,-75,0f);
            Tune("cockpit_F",417,"cockpit_R",142000,-50,0f);
            Tune("canopyframe",90,"cockpit_R",54000,-20,0f);
            Tune("nose",95,"cockpit_F",42000,-20,0f);
            Tune("turretMount",48,"cockpit_F",23000,-15,0f);
            Tune("rotorhub",660,null,560000,-40,0f);
            Tune("tail_F",160,null,172000,-35,0f);
            Tune("tail_R",90,"tail_F",118000,-35,0f);
            Tune("tailfin",80,"tail_R",86000,-25,1.30f);
            Tune("tailrotor",60,"tailfin",52000,-15,0f);
            ((AeroPart)parts["tailrotor"]).dragArea = .055f;

            foreach (var side in new[] { "L", "R" })
            {
                Tune("elevator_"+side,24,"tailfin",27000,-12,1.72f);
                Tune("weaponbay_"+side,92,null,82000,-30,0f);
                Tune("wing_"+side,62,null,92000,-20,.74f);
                Tune("wingtip_"+side,26,"wing_"+side,47000,-15,.36f);
                Tune("engine_"+side,292,null,90000,-40,0f);
                Tune("intake_"+side,34,"engine_"+side,31000,-15,0f);
                Tune("exhaust_"+side,38,"engine_"+side,34000,-18,0f);
                Tune("shoulder_"+side,38,null,30000,-15,0f);
                ((AeroPart)parts["shoulder_"+side]).dragArea = .02f;
                ((AeroPart)parts["wing_"+side]).dragArea = .035f;
                ((AeroPart)parts["wingtip_"+side]).dragArea = .02f;
                var engine = parts["engine_"+side].GetComponent<TurbineEngine>();
                Fields.Set(engine,"maxPower",1900000f);
                Fields.Set(engine,"maxFuelConsumption",.124f);
                // The slot exhausts mix the gas with cold air before it leaves.
                Fields.Set(engine,"IRMin",Fields.Get<float>(engine,"IRMin")*.70f);
                Fields.Set(engine,"IRMax",Fields.Get<float>(engine,"IRMax")*.70f);
                var failure = Fields.Get<Transform>(engine,"failureTransform");
                if (failure) failure.position = engine.transform.position;
                // The suppressors turn the exhaust up and outboard.
                float across = side == "L" ? -1f : 1f;
                var lip = World(new Vector3(across*1.06f,2.86f,-2.60f));
                var flow = root.rotation*Quaternion.LookRotation(new Vector3(across*.80f,.53f,-.28f));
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
                float kg = carrier == body ? 520f : 430f;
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
            var systems = aircraft.gameObject.AddComponent<MH60XDamageSystems>();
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

