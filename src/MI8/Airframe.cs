using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mi8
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
            // Scale the native fan speed to the visible three-blade rotor.
            angle = Mathf.Repeat(angle - 6f * Time.deltaTime * Airframe.TailVisualRpm * fan.GetRPM() / Airframe.TailRpm, 360f);
            transform.localRotation = Quaternion.AngleAxis(angle, Vector3.right);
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
        internal const float MainRpm = 192f, TailRpm = 2800f, TailVisualRpm = 1125f;
        internal const float Radius = 10.644f, Hinge = 1f, Span = Radius - Hinge;
        internal readonly StatusPanel panel = new StatusPanel();
        readonly Aircraft aircraft;
        readonly Transform root;
        readonly Dictionary<string,Transform> anchors = new Dictionary<string,Transform>();
        readonly Dictionary<string,Transform> wheels = new Dictionary<string,Transform>();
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
            if (anchors.TryGetValue(owner, out var anchor)) return anchor;
            throw new InvalidOperationException("Unknown Mi-8 mesh owner " + owner);
        }
        internal Transform ColliderOwner(string owner)
        {
            if (owner == "Chin") return parts["turretMount"].transform;
            if (owner == "RotorTail") return parts["tailrotor"].transform;
            if (owner == "RotorMain") return parts["rotorhub"].transform;
            if (owner.StartsWith("Gear",StringComparison.Ordinal))
                return owner == "GearN" ? parts["cockpit_R"].transform : root;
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
            ConfigureDamagePhysics();
            var art = new Model(this, aircraft);
            art.Attach();
            AnalogInstruments.Install(this, aircraft);
            RotorExposure.AddTo(aircraft, art.Glass);
            art.BindColliders();
            var distribution = aircraft.gameObject.AddComponent<MassDistribution>();
            distribution.parts = parts.Values.ToArray();
            distribution.centres = distribution.parts.Select(p => p.transform == root
                ? new Vector3(-.0136f, -.20f, .1492f)
                : p == parts["rotorhub"] ? new Vector3(0f,-.76f,0f) : Vector3.zero).ToArray();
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
            Place("Cabin", "cockpit_R", null, 0f, 1.89f, 3.24f);
            Place("Canopy", "canopyframe", "cockpit_R", 0f, 2.52f, 4.22f);
            Place("NoseBay", "cockpit_F", "cockpit_R", 0f, 1.68f, 4.12f);
            Place("Nose", "nose", "cockpit_F", 0f, 1.63f, 5.08f);
            Place("Chin", "turretMount", "cockpit_F", 0f, .97f, 4.885f);
            Place("RotorMast", "rotorhub", null, 0f, 4.73f, 0f);
            Place("Tail", "tail_F", null, 0f, 2.70f, -6.0f, true);
            Place("TailAft", "tail_R", "tail_F", 0f, 2.72f, -8.8f, true);
            Place("Fin", "tailfin", "tail_R", 0f, 2.96f, -11.70f, true);
            Place("RotorTail", "tailrotor", "tailfin", .54f, 3.70f, -12.646f);
            foreach (var side in new[] { -1f, 1f })
            {
                string s = side < 0 ? "L" : "R";
                Place("FuelBay"+s,"weaponbay_"+s,null,side*1.44f,1.12f,-.44f);
                Place("Engine"+s,"engine_"+s,null,side*.49f,3.45f,1.68f);
                Place("Intake"+s,"intake_"+s,"engine_"+s,side*.49f,3.45f,3.00f);
                Place("Exhaust"+s,"exhaust_"+s,"engine_"+s,side*1.29f,3.56f,.38f);
                Place("Wing"+s,"wing_"+s,null,side*1.65f,1.40f,-1.04f);
                Place("Wing"+s+"Tip","wingtip_"+s,"wing_"+s,side*2.10f,.4325f,-1.04f);
                Place("Stabilizer"+s,"elevator_"+s,"tail_R",side*.99f,2.69f,-9.86f,true);
                Place("Clam"+s,"shoulder_"+s,null,side*.71f,1.68f,-3.30f);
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
            Fields.Set(shaft,"bladeMass",120f);
            Fields.Set(shaft,"flapSpringUp",87500f);
            Fields.Set(shaft,"flapSpringDown",87500f);
            Fields.Set(shaft,"flapDamp",38600f);
            Fields.Set(shaft,"liftNumber",.056f);
            Fields.Set(shaft,"washout",7f);
            Fields.Set(shaft,"dragBase",.00077f);
            Fields.Set(shaft,"dragExponent",.655f);
            Fields.Set(shaft,"shaftFriction",3550f);
            Fields.Set(shaft,"nominalPower",2370000f);
            Fields.Set(shaft,"torqueLimit",141000f);
            Fields.Set(shaft,"nominalRPM",MainRpm);
            Fields.Set(shaft,"pitch",.54f);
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
                var orientation = Quaternion.AngleAxis(-72f*i, Vector3.up);
                blade.hinge.localRotation = orientation;
                blade.hinge.localPosition = orientation * Vector3.forward * Hinge;
                blade.transform.localPosition = Vector3.zero;
                blade.transform.localRotation = Quaternion.identity;
                blade.transform.localScale = Vector3.one;
                var box = blade.GetComponent<BoxCollider>();
                if (box)
                {
                    box.center = Vector3.forward * (.5f * Span);
                    box.size = new Vector3(.52f,.095f,Span);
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
            Fields.Set(fan,"area",Mathf.PI*1.95f*1.95f);
            Fields.Set(fan,"nominalPower",425000f);
            Fields.Set(fan,"yawCoef",11900f);
            Fields.Set(fan,"responseTime",0f);
            Fields.Set(fan,"criticalParts",new UnitPart[] {fanPart,parts["tailfin"],parts["tail_R"],parts["tail_F"]});
            var force = Fields.Get<Transform>(fan,"thrustVector");
            force.position = fanPart.transform.position;
            force.rotation = root.rotation * Quaternion.LookRotation(Vector3.left,Vector3.up);
            var carrier = new GameObject("MI8_TailRotor").transform;
            carrier.SetParent(fanPart.transform,false);
            carrier.gameObject.AddComponent<TailSpin>().fan = fan;
            anchors["RotorTail"] = carrier;

            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter,"rotorShaft",shaft);
            Fields.Set(filter,"tailRotor",fan);
            // DuctedFan scales thrust by squared RPM ratio. Account for this in the trim lever.
            float rpmRatio = TailRpm / Fields.Get<float>(fan,"maxRPM");
            Fields.Set(filter,"tailRotorDist",12.65f * rpmRatio * rpmRatio);
            var fbw = Fields.Get<object>(filter, "heloFlyByWire");
            Fields.Set(fbw, "maxAngularVel", new Vector3(.62f,.78f,.90f));
            Fields.Set(fbw, "gLimit", 2.5f);
            Fields.Set(Fields.Get<object>(filter,"autoHover"),"hoverBaseThrottle",.43f);
            var perf = aircraft.definition.aircraftParameters;
            Fields.Set(perf,"maxSpeed",69.4f);
            Fields.Set(perf,"aircraftGLimit",2.5f);
            Fields.Set(perf,"approachSpeed",44f);
            Fields.Set(perf,"landingSpeed",22f);
            perf.DefaultFuelLevel = .55f;
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.rotorShafts = new[] { shaft };
            autopilot.tailRotor = fan;
            Fields.Set(Fields.Get<object>(autopilot, "hoverController"),"hoverThrottle",.43f);
        }


        // Static authored stance, compression removed on the rolling meshes and
        // restored by native suspension load. Keep foldDegrees valid for the engine.
        internal static float Compression(string key) => key == "GearN" ? .055f : .062f;

        void ConfigureGear()
        {
            foreach (var gear in aircraft.GetComponentsInChildren<LandingGear>(true))
            {
                var hinge = Fields.Get<Transform>(gear, "gearHinge");
                bool nose = hinge.IsChildOf(parts["tailrotor"].transform);
                bool left = !nose && hinge.IsChildOf(parts["shoulder_L"].transform);
                var key = nose ? "GearN" : left ? "GearL" : "GearR";
                float side = left ? -1 : 1;
                var parent = nose ? (AeroPart)parts["cockpit_R"] : root.GetComponent<AeroPart>();
                hinge.SetParent(parent.transform, true);
                Fields.Set(gear,"attachedPart",parent);
                var mount = nose ? new Vector3(0f,.99f,3.37f) : new Vector3(side*1.13f,2.67f,-.92f);
                var axle = nose ? new Vector3(0f,.2975f,3.218f) : new Vector3(side*2.25f,.4325f,-1.04f);
                var wheel = Fields.Get<Transform[]>(gear,"wheels")[0];
                hinge.position = World(mount);
                hinge.rotation = root.rotation;
                var extended = World(axle-Vector3.up*Compression(key));
                gear.transform.position += extended - wheel.position;
                float radius = axle.y, travel = nose ? .34f : .48f;
                Fields.Set(gear,"wheelRadius",radius);
                Fields.Set(gear,"suspensionTravel",travel);
                Fields.Set(gear,"springRate",nose ? 325000f : 445000f);
                Fields.Set(gear,"dampingRate",nose ? 27600f : 38300f);
                Fields.Set(gear,"maxCompression",travel-.04f);
                Fields.Set(gear,"contactArea",nose ? .06f : .088f);
                Fields.Set(gear,"extendedDrag",parent.dragArea+(nose ? .09f : .26f));
                if(nose) Fields.Set(gear,"steeringLock",Mathf.Abs(Fields.Get<float>(gear,"steeringLock")));
                var bump = Fields.Get<GameObject>(gear,"bumpStop").transform;
                bump.position = extended + bump.up*(travel-radius);
                anchors.Add(key,hinge);
                wheels.Add(key,wheel);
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
                var position = new Vector3(captain ? -.53f : .53f,2.43f,4.02f);
                pilot.transform.position += World(position) - eye.position;
                // Crew meshes are not part of the generated airframe. Keep the native
                // pilot and camera logic active, cull only the tiny distant renderers.
                var crew = pilot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh && r.name == "renderer_pilot").Cast<Renderer>().ToArray();
                if (crew.Length > 0)
                {
                    var node = new GameObject("MI8_Crew_LOD");
                    node.transform.SetParent(pilot.transform,false);
                    var lod = node.AddComponent<LODGroup>();
                    lod.SetLODs(new[] { new LOD(.042f,crew) });
                    lod.localReferencePoint = Vector3.zero;
                    lod.size = 21.288f;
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
            var mesh=new Mesh {name="MI8_LampLens",vertices=v,uv=uv,triangles=tris};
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
                if (lamp.name.StartsWith("navlight"))
                {
                    parent = anchors[side < 0 ? "StabilizerL" : "StabilizerR"];
                    p = new Vector3(side*1.863f,2.717f,-9.687f);
                    aim = Vector3.right*side;
                    radius = .031f;
                }
                else if (lamp.name.StartsWith("spotlight"))
                {
                    parent = anchors["Chin"];
                    aim = LandingLamp.Axis(side);
                    p = LandingLamp.Origin(side) + aim*LandingLamp.Seat;
                    radius = LandingLamp.Radius;
                }
                else if (lamp.name == "taillight")
                {
                    parent = anchors["Fin"];
                    p = new Vector3(0,3.805f,-12.808f);
                    aim = Vector3.back;
                    radius = .041f;
                }
                else continue;
                lamp.SetParent(parent,true);
                lamp.position = World(p);
                lamp.rotation = Quaternion.LookRotation(root.TransformDirection(aim),root.up);
                if (parent == anchors["Chin"])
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
                var emitter = new GameObject("MI8_Lens_"+lamp.name) {layer=parent.gameObject.layer};
                emitter.transform.SetParent(parent,false);
                emitter.transform.position = lamp.position;
                emitter.transform.rotation = lamp.rotation;
                emitter.transform.localScale = Vector3.one*radius;
                emitter.AddComponent<MeshFilter>().sharedMesh=parent==anchors["Chin"]?landingLens:lens;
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
            foreach (var d in aircraft.GetComponentsInChildren<LaserDesignator>(true)) d.enabled = false;
            foreach (var door in aircraft.GetComponentsInChildren<BayDoor>(true))
            {
                var parent = door.transform.parent;
                var top = parent && parent.name.StartsWith("weaponDoorHinge",StringComparison.Ordinal) ? parent : door.transform;
                top.gameObject.SetActive(false);
            }
        }

        // Same cargo API and external-only hook indexing as the stock Ibis.
        internal void AddSling(WeaponMount hook, List<WeaponMount> external)
        {
            var obj = new GameObject("MI8_Sling") { layer = aircraft.gameObject.layer };
            obj.transform.SetParent(root, false);
            obj.transform.position = World(new Vector3(0f,.62f,0f));
            var mount = new Hardpoint
            {
                transform = obj.transform, part = root.GetComponent<AeroPart>(),
                bayDoors = Array.Empty<BayDoor>(), BuiltInWeapons = Array.Empty<Weapon>(),
                BuiltInTurrets = Array.Empty<Turret>(), HardpointIndex = -1
            };
            var pylons = HarmonyLib.AccessTools.Field(typeof(Hardpoint),"pylonOptions");
            pylons.SetValue(mount, Array.CreateInstance(pylons.FieldType.GetElementType(),0));
            var options = new List<WeaponMount> { null };
            if (hook) options.Add(hook);
            var sets = new List<HardpointSet> { new HardpointSet
            {
                name = "Sling Hook", precludingHardpointSets = new List<byte>(),
                weaponOptions = options, hardpoints = new List<Hardpoint> { mount }
            }};
            foreach (var side in new[] {-1,1})
            {
                string suffix = side < 0 ? "L" : "R";
                var parent = (AeroPart)parts["weaponbay_"+suffix];
                var socket = new GameObject("MI8_Carrier_"+suffix) {layer=aircraft.gameObject.layer};
                socket.transform.SetParent(parent.transform,false);
                socket.transform.rotation = root.rotation;
                socket.transform.position = World(new Vector3(side*2.30f,1.593f,.595f));
                var point = new Hardpoint {transform=socket.transform, part=parent, HardpointIndex=-1,
                    bayDoors=Array.Empty<BayDoor>(), BuiltInWeapons=Array.Empty<Weapon>(), BuiltInTurrets=Array.Empty<Turret>()};
                pylons.SetValue(point,Array.CreateInstance(pylons.FieldType.GetElementType(),0));
                sets.Add(new HardpointSet {name=side<0?"Left carrier":"Right carrier",
                    precludingHardpointSets=new List<byte>(),weaponOptions=new List<WeaponMount>(external),
                    hardpoints=new List<Hardpoint>{point}});
            }
            aircraft.weaponManager.hardpointSets=sets.ToArray();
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
                        solverIterations = 32
                    }};
                }
            }
            // Native rigid mass 6,485 kg. SwashRotor contributes a separate blade
            // weight of 5*120*1.225 = 735 kg equivalent at sea level in the sim.
            Tune(body.name,2584,null,0,-100,0f);
            Tune("cockpit_R",395,null,240000,-75,0f);
            Tune("cockpit_F",350,"cockpit_R",165000,-50,0f);
            Tune("canopyframe",95,"cockpit_R",62000,-20,0f);
            Tune("nose",85,"cockpit_F",47000,-20,0f);
            Tune("turretMount",22,"cockpit_F",19000,-15,0f);
            Tune("rotorhub",735,null,625000,-40,0f);
            Tune("tail_F",191,null,185000,-35,0f);
            Tune("tail_R",126,"tail_F",126000,-35,0f);
            Tune("tailfin",65,"tail_R",83000,-25,.94f);
            Tune("tailrotor",65,"tailfin",56000,-15,0f);
            ((AeroPart)parts["tailrotor"]).dragArea = .085f;

            foreach (var side in new[] { "L", "R" })
            {
                Tune("elevator_"+side,28,"tail_R",26000,-12,1.24f);
                Tune("weaponbay_"+side,115,null,88000,-30,0f);
                Tune("wing_"+side,125,null,76000,-18,0f);
                Tune("wingtip_"+side,35,"wing_"+side,24500,-15,0f);
                Tune("engine_"+side,375,null,94000,-40,0f);
                Tune("intake_"+side,55,"engine_"+side,37000,-15,0f);
                Tune("exhaust_"+side,70,"engine_"+side,39000,-18,0f);
                Tune("shoulder_"+side,83,null,46000,-15,0f);
                ((AeroPart)parts["shoulder_"+side]).dragArea = .085f;
                ((AeroPart)parts["wing_"+side]).dragArea = .055f;
                ((AeroPart)parts["wingtip_"+side]).dragArea = .02f;
                var engine = parts["engine_"+side].GetComponent<TurbineEngine>();
                Fields.Set(engine,"maxPower",1250000f);
                Fields.Set(engine,"maxFuelConsumption",.119f);
                var failure = Fields.Get<Transform>(engine,"failureTransform");
                if (failure) failure.position = engine.transform.position;
                var outlet = parts["exhaust_"+side].transform;
                foreach (var haze in Fields.Get<ParticleSystem[]>(engine,"heatHazeParticles") ?? Array.Empty<ParticleSystem>())
                    if (haze) haze.transform.position = outlet.position;
            }
            // Independent fuel cells. Native RecalcFuelCapacity sums these on spawn.
            foreach (var tank in aircraft.GetComponentsInChildren<FuelTank>(true))
            {
                var carrier = tank.GetComponent<UnitPart>();
                Fields.Set(tank,"part",carrier);
                float kg = carrier == body ? 310f : 690f;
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
            var systems = aircraft.gameObject.AddComponent<Mi8DamageSystems>();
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

