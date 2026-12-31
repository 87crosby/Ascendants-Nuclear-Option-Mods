using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Z11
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
            // Scale the native fan speed to the visible two-blade rotor.
            angle = Mathf.Repeat(angle + 6f * Time.deltaTime * Airframe.TailVisualRpm * fan.GetRPM() / Airframe.TailRpm, 360f);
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
        internal const float RootHeight = 1.40f;
        // The native fan and AI expect a high geared RPM. Art and instruments use the physical gear ratio.
        internal const float MainRpm = 394f, TailRpm = 2800f, TailVisualRpm = 2086f;
        internal const float Radius = 5.345f, Hinge = .62f, Span = Radius - Hinge;
        internal const float LodSize = 10.9f;
        internal static readonly Vector3 TailShaft = Vector3.right;
        internal static readonly Vector3 Sight = new Vector3(-.255f, .455f, 2.63f);
        internal readonly StatusPanel panel = new StatusPanel();
        readonly Aircraft aircraft;
        readonly Transform root;
        readonly Dictionary<string,Transform> anchors = new Dictionary<string,Transform>();
        // Skid legs, skid tubes and the sight ball move apart from the part that carries them.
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
            if (links.TryGetValue(owner + "." + motion, out var link)) return link;
            if (anchors.TryGetValue(owner, out var anchor)) return anchor;
            throw new InvalidOperationException("Unknown Z-11 mesh owner " + owner);
        }
        internal Transform ColliderOwner(string owner)
        {
            if (owner == "Chin") return parts["turretMount"].transform;
            if (owner == "RotorTail") return parts["tailrotor"].transform;
            if (owner == "RotorMain") return parts["rotorhub"].transform;
            if (owner == "GearL" || owner == "GearR" || owner == "GearN")
                return owner == "GearN" ? parts["tailfin"].transform : root;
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
            TailDisc.AddTo(anchors["RotorTail"], parts["tailrotor"].GetComponent<DuctedFan>(), art.Glass);
            art.BindColliders();
            var distribution = aircraft.gameObject.AddComponent<MassDistribution>();
            distribution.parts = parts.Values.ToArray();
            distribution.centres = distribution.parts.Select(p => p.transform == root
                ? new Vector3(0f, -.30f, -.20f)
                : p == parts["rotorhub"] ? new Vector3(0f,-.60f,0f) : Vector3.zero).ToArray();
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
            Place("Cabin", "cockpit_R", null, 0f, 1.30f, .90f);
            Place("Canopy", "canopyframe", "cockpit_R", 0f, 1.70f, 2.05f);
            Place("NoseBay", "cockpit_F", "cockpit_R", 0f, 1.10f, 1.80f);
            Place("Nose", "nose", "cockpit_F", 0f, 1.10f, 2.55f);
            Place("Chin", "turretMount", "nose", -.255f, .455f, 2.63f);
            Place("RotorMast", "rotorhub", null, 0f, 2.93f, 0f);
            Place("Tail", "tail_F", null, 0f, 1.42f, -2.70f, true);
            Place("TailAft", "tail_R", "tail_F", 0f, 1.47f, -4.70f, true);
            Place("Fin", "tailfin", "tail_R", 0f, 2.00f, -6.60f, true);
            Place("RotorTail", "tailrotor", "tailfin", .447f, 1.73f, -6.00f);
            // One turbine behind the mast. The donor's second engine is the main gearbox here.
            Place("Engine", "engine_L", null, 0f, 2.125f, -.77f);
            Place("Gearbox", "engine_R", null, 0f, 2.24f, .20f);
            Place("Intake", "intake_L", "engine_L", 0f, 2.42f, -.59f);
            Place("Cooler", "intake_R", "engine_R", 0f, 2.28f, 1.05f);
            Place("Exhaust", "exhaust_L", "engine_L", 0f, 2.165f, -1.80f);
            Place("TailCowl", "exhaust_R", null, 0f, 1.84f, -1.40f);
            foreach (var side in new[] { -1f, 1f })
            {
                string s = side < 0 ? "L" : "R";
                Place("FuelBay"+s,"weaponbay_"+s,null,side*.72f,1.27f,-.34f);
                Place("Wing"+s,"wing_"+s,null,side*1.16f,.95f,.25f,true);
                Place("Wing"+s+"Tip","wingtip_"+s,"wing_"+s,side*1.75f,.95f,.25f,true);
                Place("Stabilizer"+s,"elevator_"+s,"tail_R",side*.70f,1.385f,-4.44f);
                Place("Clam"+s,"shoulder_"+s,null,side*.90f,1.32f,1.02f);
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
            Fields.Set(shaft,"bladeMass",34f);
            Fields.Set(shaft,"flapSpringUp",17000f);
            Fields.Set(shaft,"flapSpringDown",17000f);
            Fields.Set(shaft,"flapDamp",4500f);
            Fields.Set(shaft,"liftNumber",.0200f);
            Fields.Set(shaft,"washout",5f);
            Fields.Set(shaft,"dragBase",.0012f);
            Fields.Set(shaft,"dragExponent",.20f);
            Fields.Set(shaft,"shaftFriction",420f);
            Fields.Set(shaft,"nominalPower",575000f);
            Fields.Set(shaft,"torqueLimit",17000f);
            Fields.Set(shaft,"collectiveTravel",9.4f);
            Fields.Set(shaft,"nominalRPM",MainRpm);
            // Clockwise seen from above, like the donor.
            Fields.Set(shaft,"turnDirection",RotorShaft.TurnDirection.clockwise);
            Fields.Set(shaft,"phaseLag",-50f);
            Fields.Set(shaft,"pitch",1.10f);
            Fields.Set(shaft,"detachOnEject",false);
            shaft.gameObject.AddComponent<DiscArea>();
            var donor = hub.GetComponentsInChildren<SwashRotor>(true).OrderBy(b => b.name).ToList();
            if (donor.Count != 4) throw new InvalidOperationException("Unexpected Chicane rotor layout");
            Object.DestroyImmediate(donor[3].hinge.gameObject);
            donor.RemoveAt(3);
            Fields.Set(shaft,"rotors",donor.ToArray());
            for(int i=0; i<donor.Count; i++)
            {
                var blade = donor[i];
                var orientation = Quaternion.AngleAxis(120f*i, Vector3.up);
                blade.hinge.localRotation = orientation;
                blade.hinge.localPosition = orientation * Vector3.forward * Hinge;
                blade.transform.localPosition = Vector3.zero;
                blade.transform.localRotation = Quaternion.identity;
                blade.transform.localScale = Vector3.one;
                var box = blade.GetComponent<BoxCollider>();
                if (box)
                {
                    box.center = Vector3.forward * (.5f * Span);
                    box.size = new Vector3(.35f,.06f,Span);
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
            Fields.Set(fan,"area",Mathf.PI*.93f*.93f);
            Fields.Set(fan,"nominalPower",101000f);
            Fields.Set(fan,"yawCoef",2600f);
            Fields.Set(fan,"responseTime",0f);
            Fields.Set(fan,"criticalParts",new UnitPart[] {fanPart,parts["tailfin"],parts["tail_R"],parts["tail_F"]});
            var force = Fields.Get<Transform>(fan,"thrustVector");
            force.position = fanPart.transform.position;
            // A clockwise main rotor turns the nose to port, so the tail rotor
            // pushes to port and a right pedal asks for more of it.
            force.rotation = root.rotation * Quaternion.LookRotation(Vector3.left,Vector3.up);
            var carrier = new GameObject("Z11_TailRotor").transform;
            carrier.SetParent(fanPart.transform,false);
            carrier.gameObject.AddComponent<TailSpin>().fan = fan;
            anchors["RotorTail"] = carrier;

            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter,"rotorShaft",shaft);
            Fields.Set(filter,"tailRotor",fan);
            // DuctedFan scales thrust by squared RPM ratio. Account for this in the trim lever.
            float rpmRatio = TailRpm / Fields.Get<float>(fan,"maxRPM");
            Fields.Set(filter,"tailRotorDist",6.00f * rpmRatio * rpmRatio);
            var fbw = Fields.Get<object>(filter, "heloFlyByWire");
            Fields.Set(fbw, "maxAngularVel", new Vector3(.85f,1.15f,1.35f));
            Fields.Set(fbw, "gLimit", 3.0f);
            Fields.Set(Fields.Get<object>(filter,"autoHover"),"hoverBaseThrottle",.35f);
            var perf = aircraft.definition.aircraftParameters;
            Fields.Set(perf,"maxSpeed",77f);
            Fields.Set(perf,"aircraftGLimit",3.0f);
            Fields.Set(perf,"approachSpeed",42f);
            Fields.Set(perf,"landingSpeed",20f);
            perf.DefaultFuelLevel = .60f;
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.rotorShafts = new[] { shaft };
            autopilot.tailRotor = fan;
            Fields.Set(Fields.Get<object>(autopilot, "hoverController"),"hoverThrottle",.35f);
        }


        // Authored ground stance: every skid contact is pressed in by this much. Metres.
        internal const float Settled = .03f;

        // Two contacts on each tube and the bumper under the fin. The native gear component works as a sprung contact
        // point: the donor's main legs are the aft contacts and a copy of each is the forward one.
        void ConfigureGear()
        {
            // The legs hang in the wind in every gear state, so their drag belongs to the part that carries them.
            root.GetComponent<AeroPart>().dragArea += .95f;
            aircraft.gameObject.AddComponent<FixedGear>().aircraft = aircraft;
            var skids = aircraft.gameObject.AddComponent<SkidContacts>();
            foreach (var gear in aircraft.GetComponentsInChildren<LandingGear>(true))
            {
                var hinge = Fields.Get<Transform>(gear, "gearHinge");
                bool tail = hinge.IsChildOf(parts["tailrotor"].transform);
                bool left = !tail && hinge.IsChildOf(parts["shoulder_L"].transform);
                var key = tail ? "GearN" : left ? "GearL" : "GearR";
                float side = left ? -1 : 1;
                var parent = tail ? (AeroPart)parts["tailfin"] : root.GetComponent<AeroPart>();
                // The native code compares the hinge with its parent, so each contact has a level bearing.
                var bearing = new GameObject(key+"_Bearing").transform;
                bearing.SetParent(parent.transform,false);
                bearing.SetPositionAndRotation(World(tail ? new Vector3(0f,.86f,-6.50f) : new Vector3(side*.70f,.45f,.20f)),root.rotation);
                hinge.SetParent(bearing,true);
                hinge.localPosition = Vector3.zero;
                hinge.localRotation = Quaternion.identity;
                foreach (var rig in gear.GetComponentsInChildren<Behaviour>(true))
                    if (rig.GetType().Name == "Animator" || rig.GetType().Name.StartsWith("Rig",StringComparison.Ordinal)) rig.enabled = false;
                anchors.Add(key,hinge);
                if (tail)
                {
                    Seat(gear,parent,new Vector3(0f,.49f,-7.08f),.02f,0f,.30f,60000f,5200f,3f);
                    skids.bumper = gear;
                    continue;
                }
                Seat(gear,parent,new Vector3(side*Dims.SkidX,Dims.SkidRadius,Dims.SkidAft),Dims.SkidRadius,Settled,.24f,190000f,7400f,14f);
                var copy = Object.Instantiate(bearing.gameObject,parent.transform,false);
                copy.name = key+"_Fore_Bearing";
                var fore = copy.GetComponentInChildren<LandingGear>(true);
                Seat(fore,parent,new Vector3(side*Dims.SkidX,Dims.SkidRadius,Dims.SkidFore),Dims.SkidRadius,Settled,.24f,110000f,5600f,14f);
                if (left) { skids.aftL = gear; skids.foreL = fore; } else { skids.aftR = gear; skids.foreR = fore; }
                GearVisuals.Bind(this,aircraft,key,hinge,gear,fore);
            }
            var mask = aircraft.GetComponent<OriginalRendererMask>();
            mask.originals = mask.originals.Concat(new[] { skids.foreL, skids.foreR }.SelectMany(g => g.GetComponentsInChildren<Renderer>(true))
                .Where(r => r is MeshRenderer || r is SkinnedMeshRenderer)).ToArray();
        }

        // Point the native contact ray, its hub and its spring at one spot of the skid.
        void Seat(LandingGear gear, AeroPart parent, Vector3 contact, float radius, float settled, float travel, float spring, float damping, float kg)
        {
            var extended = World(contact-Vector3.up*settled);
            var wheel = Fields.Get<Transform[]>(gear,"wheels")[0];
            var hub = Fields.Get<GameObject>(gear,"unsprung").transform;
            gear.transform.rotation = root.rotation;
            gear.transform.position += extended - hub.position;
            hub.localRotation = Quaternion.identity;
            wheel.localPosition = Vector3.zero;
            wheel.localRotation = Quaternion.identity;
            Fields.Set(gear,"attachedPart",parent);
            Fields.Set(gear,"wheelRadius",radius);
            Fields.Set(gear,"suspensionTravel",travel);
            Fields.Set(gear,"springRate",spring);
            Fields.Set(gear,"dampingRate",damping);
            Fields.Set(gear,"maxCompression",travel-.04f);
            Fields.Set(gear,"contactArea",.05f);
            // Steel on tarmac or packed soil.
            Fields.Set(gear,"frictionCoef",.55f);
            Fields.Set(gear,"mass",kg);
            Fields.Set(gear,"steering",false);
            Fields.Set(gear,"braked",true);
            Fields.Set(gear,"extendedDrag",parent.dragArea);
            var bump = Fields.Get<GameObject>(gear,"bumpStop").transform;
            bump.SetPositionAndRotation(extended + root.up*(travel-radius),root.rotation);
            Fields.Set(gear,"castPoint",bump);
            Fields.Set(gear,"hingeFoldMotion",Vector3.zero);
            Fields.Set(gear,"strutRotation",0f);
            // This box turns solid when the skid breaks off. The tube runs from the heel to the toe.
            if (Fields.Get<Collider>(gear,"gearCollider") is BoxCollider box)
            {
                bool tail = parent == parts["tailfin"];
                box.center = box.transform.InverseTransformPoint(World(tail ? new Vector3(0f,.62f,-6.80f) : new Vector3(contact.x,.05f,.55f)));
                box.size = tail ? new Vector3(.05f,.30f,.60f) : new Vector3(.10f,.09f,2.40f);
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
                var position = new Vector3(captain ? .38f : -.38f,1.80f,1.55f);
                pilot.transform.position += World(position) - eye.position;
                // Crew meshes are not part of the generated airframe. Keep the native
                // pilot and camera logic active, cull only the tiny distant renderers.
                var crew = pilot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh && r.name == "renderer_pilot").Cast<Renderer>().ToArray();
                if (crew.Length > 0)
                {
                    var node = new GameObject("Z11_Crew_LOD");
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
            var mesh=new Mesh {name="Z11_LampLens",vertices=v,uv=uv,triangles=tris};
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
                    p = new Vector3(side*1.958f,.95f,.25f);
                    aim = Vector3.right*side;
                    radius = .024f; depth = .040f;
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
                    p = new Vector3(0f,1.545f,-7.1708f);
                    aim = Vector3.back;
                    radius = .024f; depth = .032f;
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
                var emitter = new GameObject("Z11_Lens_"+lamp.name) {layer=parent.gameObject.layer};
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
            var yoke = new GameObject("Z11_SightYoke").transform;
            yoke.SetParent(ball.transform,false);
            yoke.SetPositionAndRotation(World(Sight),root.rotation);
            var globe = new GameObject("Z11_SightBall").transform;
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
                    mount.position = World(landing ? new Vector3(0f,.53f,2.02f) : 
                        name == "camMountRear" ? new Vector3(0f,1f,-6f) : Sight + Vector3.down*.02f);
                    mount.localRotation = turn;
                }
            }
            foreach (var laser in aircraft.GetComponentsInChildren<LaserDesignator>(true))
                Fields.Set(laser,"unitPart",ball);
            var detector = aircraft.GetComponentInChildren<TargetDetector>(true);
            if (detector)
            {
                var scan = new GameObject("Z11_Scanner").transform;
                scan.SetParent(ball.transform,false);
                scan.SetPositionAndRotation(World(Sight),root.rotation);
                Fields.Set(detector,"scanner",scan);
            }
            var flares = aircraft.GetComponentInChildren<FlareEjector>(true);
            foreach (var point in flares ? Fields.Get<FlareEjector.EjectionPoint[]>(flares,"ejectionPoints") : Array.Empty<FlareEjector.EjectionPoint>())
            {
                if (point == null || !point.transform) continue;
                float side = point.transform.name.EndsWith("L",StringComparison.Ordinal) ? -1f : 1f;
                point.transform.SetParent(parts["tail_F"].transform,false);
                point.transform.SetPositionAndRotation(World(new Vector3(side*.42f,1.30f,-2.02f)),
                    root.rotation*Quaternion.LookRotation(new Vector3(side*.90f,-.18f,-.35f)));
                point.part = parts["tail_F"];
            }
        }

        // Two pylons on each outrigger beam, inner on the root half and outer on
        // the detachable tip.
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
                Set("Inner Pylons",Fit.InnerStock,
                    Point("Z11_Inner_L",parts["wing_L"],Dims.Mirror(Dims.PylonInner,-1f),0),
                    Point("Z11_Inner_R",parts["wing_R"],Dims.Mirror(Dims.PylonInner,1f),1)),
                Set("Outer Pylons",Fit.OuterStock,
                    Point("Z11_Outer_L",parts["wingtip_L"],Dims.Mirror(Dims.PylonOuter,-1f),2),
                    Point("Z11_Outer_R",parts["wingtip_R"],Dims.Mirror(Dims.PylonOuter,1f),3))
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
                var fragments = kg >= 100 ? medium : small;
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
            // Native rigid mass 1,358 kg with two crew. SwashRotor adds a separate blade
            // weight of 3*34*1.225 = 125 kg equivalent at sea level in the sim.
            Tune(body.name,330,null,0,-100,0f);
            Tune("cockpit_R",110,null,78000,-75,0f);
            Tune("cockpit_F",235,"cockpit_R",62000,-50,0f);
            Tune("canopyframe",28,"cockpit_R",24000,-20,0f);
            Tune("nose",50,"cockpit_F",23000,-20,0f);
            Tune("turretMount",34,"nose",12000,-15,0f);
            Tune("rotorhub",150,null,190000,-40,0f);
            Tune("engine_L",120,null,38000,-40,0f);
            Tune("engine_R",60,null,34000,-40,0f);
            Tune("intake_L",8,"engine_L",9000,-15,0f);
            Tune("intake_R",16,"engine_R",12000,-15,0f);
            Tune("exhaust_L",10,"engine_L",10000,-18,0f);
            Tune("exhaust_R",9,null,11000,-18,0f);
            Tune("tail_F",36,null,62000,-35,0f);
            Tune("tail_R",28,"tail_F",44000,-35,0f);
            Tune("tailfin",22,"tail_R",32000,-25,1.30f);
            Tune("tailrotor",14,"tailfin",20000,-15,0f);
            ((AeroPart)parts["tailrotor"]).dragArea = .04f;

            foreach (var side in new[] { "L", "R" })
            {
                Tune("elevator_"+side,6,"tail_R",10000,-12,.56f);
                Tune("weaponbay_"+side,12,null,20000,-30,0f);
                Tune("wing_"+side,14,null,42000,-20,0f);
                Tune("wingtip_"+side,8,"wing_"+side,22000,-15,0f);
                Tune("shoulder_"+side,9,null,10000,-15,0f);
                ((AeroPart)parts["shoulder_"+side]).dragArea = .01f;
                ((AeroPart)parts["wing_"+side]).dragArea = .06f;
                ((AeroPart)parts["wingtip_"+side]).dragArea = .04f;
                // The tailplane is fixed. The donor's moves with the stick.
                foreach (var surface in parts["elevator_"+side].GetComponents<ControlSurface>()) Object.DestroyImmediate(surface);
            }

            var engine = parts["engine_L"].GetComponent<TurbineEngine>();
            Fields.Set(engine,"maxPower",632000f);
            Fields.Set(engine,"maxFuelConsumption",.075f);
            Fields.Set(engine,"IRMin",.8f);
            Fields.Set(engine,"IRMax",1.7f);
            var failure = Fields.Get<Transform>(engine,"failureTransform");
            if (failure) failure.position = engine.transform.position;
            // The exhaust leaves through the pipe above the boom.
            var lip = World(new Vector3(0f,2.17f,-1.92f));
            var flow = root.rotation*Quaternion.LookRotation(new Vector3(0f,.12f,-.99f));
            foreach (var haze in Fields.Get<ParticleSystem[]>(engine,"heatHazeParticles") ?? Array.Empty<ParticleSystem>())
                if (haze) haze.transform.SetPositionAndRotation(lip,flow);
            var heat = Fields.Get<Transform>(engine,"IRSourceTransform");
            if (heat) heat.SetPositionAndRotation(lip,flow);
            RetireSecondEngine(engine);
            // Independent fuel cells. Native RecalcFuelCapacity sums these on spawn.
            foreach (var tank in aircraft.GetComponentsInChildren<FuelTank>(true))
            {
                var carrier = tank.GetComponent<UnitPart>();
                Fields.Set(tank,"part",carrier);
                float kg = carrier == body ? 223f : 100f;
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
            var systems = aircraft.gameObject.AddComponent<Z11DamageSystems>();
            systems.aircraft = aircraft;
            systems.mast = parts["rotorhub"];
            systems.shaft = systems.mast.GetComponent<RotorShaft>();
            systems.engine = parts["engine_L"];
            systems.gearbox = parts["engine_R"];
            systems.fuelL = parts["weaponbay_L"];
            systems.fuelR = parts["weaponbay_R"];
            systems.forward = parts["cockpit_F"];
        }

        // The donor's starboard engine part stays as the gearbox housing. Only its turbine goes, with every list that named it.
        void RetireSecondEngine(TurbineEngine only)
        {
            var part = parts["engine_R"];
            var retired = part.GetComponent<TurbineEngine>();
            foreach (var haze in Fields.Get<ParticleSystem[]>(retired,"heatHazeParticles") ?? Array.Empty<ParticleSystem>())
                if (haze) haze.gameObject.SetActive(false);
            Object.DestroyImmediate(retired);
            var sound = part.GetComponent<AudioSource>();
            var doppler = Fields.Get<System.Collections.IEnumerable>(aircraft,"dopplerSounds").Cast<AudioSource>().Where(s => s && s != sound);
            if (HarmonyLib.AccessTools.Field(typeof(Aircraft),"dopplerSounds").FieldType.IsArray) Fields.Set(aircraft,"dopplerSounds",doppler.ToArray());
            else Fields.Set(aircraft,"dopplerSounds",doppler.ToList());
            if (sound) Object.DestroyImmediate(sound);
            var sources = new[] { only.gameObject };
            Fields.Set(aircraft.GetComponentInChildren<Transmission>(true),"powerSources",sources);
            var supply = aircraft.GetComponentInChildren<PowerSupply>(true);
            Fields.Set(supply,"powerSources",sources);
            // One generator does the work of two.
            Fields.Set(supply,"chargePerRPM",2f*Fields.Get<float>(supply,"chargePerRPM"));
            Fields.Set(parts["cockpit_R"].GetComponent<Cockpit>(),"engineSources",sources);
        }
    }
}
