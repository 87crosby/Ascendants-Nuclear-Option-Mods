using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UH1Y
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
            // Scale the native fan speed to the uncanted, four-blade tail rotor.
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
        internal const float MainRpm = 296f, TailRpm = 2800f, TailVisualRpm = 1460f;
        internal const float Radius = 7.315f, Hinge = 1f, Span = Radius - Hinge;
        internal const float LodSize = 14.63f;
        internal static readonly Vector3 TailShaft = Vector3.right;
        internal static readonly Vector3 Sight = Dims.Chin;
        // The camera looks out from the front of the nose gimbal.
        internal static readonly Vector3 SightEye = Sight + new Vector3(0f, -.08f, .29f);
        internal readonly StatusPanel panel = new StatusPanel();
        readonly Aircraft aircraft;
        readonly Transform root;
        readonly Dictionary<string,Transform> anchors = new Dictionary<string,Transform>();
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
            if (links.TryGetValue(owner + "." + motion, out var link)) return link;
            if (anchors.TryGetValue(owner, out var anchor)) return anchor;
            throw new InvalidOperationException("Unknown UH-1Y mesh owner " + owner);
        }
        internal Transform ColliderOwner(string owner)
        {
            if (owner == "Chin") return parts["turretMount"].transform;
            if (owner == "RotorTail") return parts["tailrotor"].transform;
            if (owner == "RotorMain") return parts["rotorhub"].transform;
            if (owner.StartsWith("Gear",StringComparison.Ordinal))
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
                ? new Vector3(0f, -.42f, .39f)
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
            Place("Nose", "nose", "cockpit_F", 0f, 1.12f, 4.25f);
            Place("Chin", "turretMount", "cockpit_F", Dims.Chin.x, Dims.Chin.y, Dims.Chin.z);
            Place("RotorMast", "rotorhub", null, 0f, 3.75f, 0f);
            Place("Tail", "tail_F", null, 0f, 1.244f, -4.37f, true);
            Place("TailAft", "tail_R", "tail_F", 0f, 1.386f, -7.025f, true);
            Place("Fin", "tailfin", "tail_R", 0f, 2.30f, -8.55f, true);
            Place("RotorTail", "tailrotor", "tailfin", -.40f, 2.96f, -8.98f);
            foreach (var side in new[] { -1f, 1f })
            {
                string s = side < 0 ? "L" : "R";
                Place("FuelBay"+s,"weaponbay_"+s,null,side*.46f,1.19f,-1.76f);
                Place("Engine"+s,"engine_"+s,null,side*Dims.Engine.x,Dims.Engine.y,Dims.Engine.z);
                Place("Intake"+s,"intake_"+s,"engine_"+s,side*Dims.Intake.x,Dims.Intake.y,Dims.Intake.z);
                Place("Exhaust"+s,"exhaust_"+s,"engine_"+s,side*.63f,2.15f,-2.70f);
                Place("Wing"+s,"wing_"+s,null,side*1.37f,1.11f,1.68f,true);
                Place("Wing"+s+"Tip","wingtip_"+s,"wing_"+s,side*1.91f,1.07f,1.68f,true);
                Place("Stabilizer"+s,"elevator_"+s,"tail_R",side*.76f,1.53f,-7.42f,true);
                Place("Clam"+s,"shoulder_"+s,null,side*1.12f,1.42f,.34f);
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
            Fields.Set(shaft,"bladeMass",80f);
            Fields.Set(shaft,"flapSpringUp",51000f);
            Fields.Set(shaft,"flapSpringDown",51000f);
            Fields.Set(shaft,"flapDamp",16500f);
            Fields.Set(shaft,"liftNumber",.060f);
            Fields.Set(shaft,"collectiveTravel",8.85f);
            Fields.Set(shaft,"washout",6.5f);
            Fields.Set(shaft,"dragBase",.00090f);
            Fields.Set(shaft,"dragExponent",.67f);
            Fields.Set(shaft,"shaftFriction",2700f);
            // Bell 2,625 shp drive rating, at 296 rpm. The transmission also feeds the tail.
            Fields.Set(shaft,"nominalPower",1957500f);
            Fields.Set(shaft,"torqueLimit",63150f);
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
            Fields.Set(shaft,"rotors",donor.ToArray());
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
                    box.size = new Vector3(.49f,.09f,Span);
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
            Fields.Set(fan,"area",Mathf.PI*1.485f*1.485f);
            Fields.Set(fan,"nominalPower",395000f);
            Fields.Set(fan,"yawCoef",-10000f);
            Fields.Set(fan,"responseTime",0f);
            Fields.Set(fan,"criticalParts",new UnitPart[] {fanPart,parts["tailfin"],parts["tail_R"],parts["tail_F"]});
            var force = Fields.Get<Transform>(fan,"thrustVector");
            force.position = fanPart.transform.position;
            // A counterclockwise main rotor turns the nose to starboard, so the tail
            // rotor pushes to starboard and a right pedal asks for less of it.
            force.rotation = root.rotation * Quaternion.LookRotation(Vector3.right,Vector3.up);
            var carrier = new GameObject("UH1Y_TailRotor").transform;
            carrier.SetParent(fanPart.transform,false);
            carrier.gameObject.AddComponent<TailSpin>().fan = fan;
            anchors["RotorTail"] = carrier;

            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter,"rotorShaft",shaft);
            Fields.Set(filter,"tailRotor",fan);
            // DuctedFan scales thrust by squared RPM ratio. Account for this in the trim lever.
            float rpmRatio = TailRpm / Fields.Get<float>(fan,"maxRPM");
            Fields.Set(filter,"tailRotorDist",8.98f * rpmRatio * rpmRatio);
            var fbw = Fields.Get<object>(filter, "heloFlyByWire");
            Fields.Set(fbw, "maxAngularVel", new Vector3(.73f,.94f,1.08f));
            Fields.Set(fbw, "gLimit", 2.3f);
            Fields.Set(Fields.Get<object>(filter,"autoHover"),"hoverBaseThrottle",.43f);
            var perf = aircraft.definition.aircraftParameters;
            Fields.Set(perf,"maxSpeed",87.46f);
            Fields.Set(perf,"aircraftGLimit",2.3f);
            Fields.Set(perf,"approachSpeed",51f);
            Fields.Set(perf,"landingSpeed",25f);
            perf.DefaultFuelLevel = .60f;
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.rotorShafts = new[] { shaft };
            autopilot.tailRotor = fan;
            Fields.Set(Fields.Get<object>(autopilot, "hoverController"),"hoverThrottle",.43f);
        }


        // Authored ground stance: every skid contact is pressed in by this much. Metres.
        internal const float Settled = .044f;

        // Two contacts on each tube and the bumper under the fin. The native gear component works as a sprung contact
        // point: the donor's main legs are the aft contacts and a copy of each is the forward one.
        void ConfigureGear()
        {
            // The legs hang in the wind in every gear state, so their drag belongs to the part that carries them.
            root.GetComponent<AeroPart>().dragArea += 1.68f;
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
                bearing.SetPositionAndRotation(World(tail ? new Vector3(0f,1.35f,-8.50f) : Dims.Mirror((Dims.LegFrontRoot + Dims.LegAftRoot) * .5f,side)),root.rotation);
                hinge.SetParent(bearing,true);
                hinge.localPosition = Vector3.zero;
                hinge.localRotation = Quaternion.identity;
                foreach (var rig in gear.GetComponentsInChildren<Behaviour>(true))
                    if (rig.GetType().Name == "Animator" || rig.GetType().Name.StartsWith("Rig",StringComparison.Ordinal)) rig.enabled = false;
                anchors.Add(key,hinge);
                if (tail)
                {
                    Seat(gear,parent,Dims.WheelN,Dims.BumperRadius,0f,.31f,95000f,8000f,5f);
                    skids.bumper = gear;
                    continue;
                }
                // The mast sits 1.00 m ahead of the aft contacts and 1.86 m behind the forward ones.
                // Split stiffness and damping 64:36 so the tubes settle level near the nominal CG.
                Seat(gear,parent,new Vector3(side*Dims.SkidX,Dims.SkidRadius,Dims.SkidAft),Dims.SkidRadius,Settled,.32f,444000f,33300f,22f);
                var copy = Object.Instantiate(bearing.gameObject,parent.transform,false);
                copy.name = key+"_Fore_Bearing";
                var fore = copy.GetComponentInChildren<LandingGear>(true);
                Seat(fore,parent,new Vector3(side*Dims.SkidX,Dims.SkidRadius,Dims.SkidFore),Dims.SkidRadius,Settled,.32f,250000f,18800f,22f);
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
                box.center = box.transform.InverseTransformPoint(World(tail ? new Vector3(0f,1.17f,-8.75f) : new Vector3(contact.x,radius,(Dims.SkidHeel+Dims.SkidToe)*.5f)));
                box.size = tail ? new Vector3(.05f,.30f,.95f) : new Vector3(2f*radius,2f*radius,Dims.SkidToe-Dims.SkidHeel);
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
                var position = captain ? Dims.PilotEye : Dims.CrewEye;
                pilot.transform.position += World(position) - eye.position;
                // Crew meshes are not part of the generated airframe. Keep the native
                // pilot and camera logic active, cull only the tiny distant renderers.
                var crew = pilot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh && r.name == "renderer_pilot").Cast<Renderer>().ToArray();
                if (crew.Length > 0)
                {
                    var node = new GameObject("UH1Y_Crew_LOD");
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
            var mesh=new Mesh {name="UH1Y_LampLens",vertices=v,uv=uv,triangles=tris};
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
                    p = Dims.Mirror(Dims.WingTip,side) + new Vector3(side*.07f,.01f,.105f);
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
                    p = new Vector3(0f,2.47f,-9.345f);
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
                var emitter = new GameObject("UH1Y_Lens_"+lamp.name) {layer=parent.gameObject.layer};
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
                var pane = new GameObject("UH1Y_Pane"+side).transform;
                pane.SetParent(parts["cockpit_R"].transform,false);
                pane.SetPositionAndRotation(World(new Vector3(side == "L" ? -1.2f : 1.2f,1.71f,1.765f)),root.rotation);
                links.Add("Cabin.Pane"+side,pane);
                // The arm that holds a window gun. WindowMount shows it while a gun is fitted.
                var arm = new GameObject("UH1Y_GunArm"+side).transform;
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
            var yoke = new GameObject("UH1Y_SightYoke").transform;
            yoke.SetParent(ball.transform,false);
            yoke.SetPositionAndRotation(World(Sight),root.rotation);
            var globe = new GameObject("UH1Y_SightBall").transform;
            globe.SetParent(yoke,false);
            links.Add("Chin.Yoke",yoke);
            links.Add("Chin.Ball",globe);
            var sight = ball.gameObject.AddComponent<SightBall>();
            sight.yoke = yoke; sight.ball = globe; sight.part = ball;

            var camera = aircraft.GetComponentInChildren<TargetCam>(true);
            if (!camera) throw new InvalidOperationException("UH-1Y requires native targeting optics");
            // Awake subscribes to the client callback. Update would otherwise destroy
            // the sensor before its local owner has been assigned at a cold spawn.
            camera.enabled = false;
            Fields.Set(camera,"attachedPart",ball);
            // Initialize rotates these mounts locally. The aircraft, never the moving
            // gimbal or a donor part, is their reference. The rear view must clear the boom.
            void Mount(string field, Vector3 location, Quaternion turn)
            {
                var anchor = new GameObject("UH1Y_" + field).transform;
                anchor.SetParent(root,false);
                anchor.position = World(location);
                anchor.localRotation = turn;
                Fields.Set(camera,field,anchor);
            }
            // The widest six-round pack intersects the edge of the native view
            // at the 135 degree crossover if the virtual eye stays on the glass.
            Mount("camMountForward", new Vector3(0f,.325f,5.35f), Quaternion.identity);
            Mount("camMountRear", new Vector3(0f,.74f,-8.55f), Quaternion.Euler(0f,180f,0f));
            var landing = Fields.Get<Transform>(camera,"camMountLanding");
            Mount("camMountLanding", SightEye, landing ? landing.localRotation : Quaternion.Euler(10f,0f,0f));
            foreach (var laser in aircraft.GetComponentsInChildren<LaserDesignator>(true))
                Fields.Set(laser,"unitPart",ball);
            var detector = aircraft.GetComponentInChildren<TargetDetector>(true);
            if (detector)
            {
                var scan = new GameObject("UH1Y_Scanner").transform;
                scan.SetParent(ball.transform,false);
                scan.SetPositionAndRotation(World(SightEye),root.rotation);
                Fields.Set(detector,"scanner",scan);
                Fields.Set(detector,"part",ball);
                sight.detector=detector;
            }
            var flares = aircraft.GetComponentInChildren<FlareEjector>(true);
            foreach (var point in flares ? Fields.Get<FlareEjector.EjectionPoint[]>(flares,"ejectionPoints") : Array.Empty<FlareEjector.EjectionPoint>())
            {
                if (point == null || !point.transform) continue;
                float side = point.transform.name.EndsWith("L",StringComparison.Ordinal) ? -1f : 1f;
                point.transform.SetParent(parts["tail_F"].transform,false);
                point.transform.SetPositionAndRotation(World(new Vector3(side*.42f,1.255f,-5.02f)),
                    root.rotation*Quaternion.LookRotation(new Vector3(side*.90f,-.18f,-.35f)));
                point.part = parts["tail_F"];
            }
        }

        // One independently selectable rocket launcher per outrigger. Both ride the detachable rack.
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
                Set("Port Rockets",Fit.RocketStock,
                    Point("UH1Y_Rocket_L",parts["wingtip_L"],Dims.Mirror(Dims.PylonInner,-1f),0)),
                Set("Starboard Rockets",Fit.RocketStock,
                    Point("UH1Y_Rocket_R",parts["wingtip_R"],Dims.PylonInner,1)),
                Set("Gunner Windows",Fit.WindowStock,
                    Point("UH1Y_Window_L",parts["cockpit_R"],new Vector3(-Payloads.GunX,Payloads.GunUp,Payloads.GunAhead),-1,-Payloads.GunTurn),
                    Point("UH1Y_Window_R",parts["cockpit_R"],new Vector3(Payloads.GunX,Payloads.GunUp,Payloads.GunAhead),-1,Payloads.GunTurn)),
                Set("Cabin",Fit.CabinStock,
                    Point("UH1Y_Cabin",root.GetComponent<AeroPart>(),new Vector3(0f,Payloads.FloorUp,0f),-1)),
                Set("Sling Hook",Fit.HookStock,
                    Point("UH1Y_Sling",root.GetComponent<AeroPart>(),Dims.Hook,-1))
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
            // 4,978 kg rigid + four 80 kg blades weighted by native sea-level density = 5,370 kg.
            Tune(body.name,1668,null,0,-100,0f);
            Tune("cockpit_R",450,null,205000,-75,0f);
            Tune("cockpit_F",417,"cockpit_R",142000,-50,0f);
            Tune("canopyframe",90,"cockpit_R",54000,-20,0f);
            Tune("nose",95,"cockpit_F",42000,-20,0f);
            Tune("turretMount",48,"cockpit_F",23000,-15,0f);
            Tune("rotorhub",660,null,560000,-40,0f);
            Tune("tail_F",160,null,172000,-35,0f);
            Tune("tail_R",90,"tail_F",118000,-35,0f);
            Tune("tailfin",80,"tail_R",86000,-25,.87f);
            Tune("tailrotor",60,"tailfin",52000,-15,0f);
            ((AeroPart)parts["tailrotor"]).dragArea = .055f;

            foreach (var side in new[] { "L", "R" })
            {
                Tune("elevator_"+side,21,"tail_R",27000,-12,.91f);
                Tune("weaponbay_"+side,92,null,82000,-30,0f);
                Tune("wing_"+side,42,null,75000,-20,.25f);
                Tune("wingtip_"+side,23,"wing_"+side,45000,-15,.18f);
                Tune("engine_"+side,292,null,90000,-40,0f);
                Tune("intake_"+side,34,"engine_"+side,31000,-15,0f);
                Tune("exhaust_"+side,38,"engine_"+side,34000,-18,0f);
                Tune("shoulder_"+side,38,null,30000,-15,0f);
                ((AeroPart)parts["shoulder_"+side]).dragArea = .02f;
                ((AeroPart)parts["wing_"+side]).dragArea = .035f;
                ((AeroPart)parts["wingtip_"+side]).dragArea = .02f;
                var engine = parts["engine_"+side].GetComponent<TurbineEngine>();
                Fields.Set(engine,"maxPower",1342000f);
                Fields.Set(engine,"maxFuelConsumption",.097f);
                var failure = Fields.Get<Transform>(engine,"failureTransform");
                if (failure) failure.position = engine.transform.position;
                // Match the outlet of each aft-facing exhaust.
                float across = side == "L" ? -1f : 1f;
                var lip = World(Dims.Mirror(Dims.Exhaust,across));
                var flow = root.rotation*Quaternion.LookRotation(new Vector3(across*.24f,0f,-.97f));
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
                float kg = carrier == body ? 700f : 236f;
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
            var systems = aircraft.gameObject.AddComponent<UH1YDamageSystems>();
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

