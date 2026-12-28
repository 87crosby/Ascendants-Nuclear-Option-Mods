using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Z21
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
        void Start() => Fields.Set(GetComponent<RotorShaft>(), "rotorDiskArea", Mathf.PI * Layout.RotorRadius * Layout.RotorRadius);
    }

    public sealed class TailSpin : MonoBehaviour
    {
        public DuctedFan fan;
        float angle;
        void LateUpdate()
        {
            if (!fan) return;
            angle = Mathf.Repeat(angle - 6f * Time.deltaTime * Airframe.TailSpeed(fan), 360f);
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
        internal const float RootHeight = Layout.RootHeight;
        internal const float MainRpm = 245f, TailRpm = 2800f;
        // The native fan counts geared revolutions. The drawn four-blade rotor turns at 1125.
        internal const float TailRotorRpm = 1125f;
        internal static float TailSpeed(DuctedFan fan) => fan ? fan.GetRPM() * (TailRotorRpm / TailRpm) : 0f;
        const float EnginePower = 1600000f;
        static readonly Vector3 BodyMassCentre = new Vector3(0f, -.05f, .55f);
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
            if (motion == "Gun") return anchors["Chin.Gun"];
            if (anchors.TryGetValue(owner, out var anchor)) return anchor;
            throw new InvalidOperationException("Unknown Z-21 mesh owner " + owner);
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
            ConfigureFlaresAndCameras();
            ExteriorLights.Configure(this, aircraft);
            ConfigureStations();
            ConfigureDamagePhysics();
            var art = new Model(this, aircraft);
            art.Attach();
            AnalogInstruments.Install(this, aircraft);
            RotorExposure.AddTo(aircraft, art.Glass);
            TailSweep.AddTo(aircraft, art.Glass);
            art.BindColliders();
            var distribution = aircraft.gameObject.AddComponent<MassDistribution>();
            distribution.parts = parts.Values.ToArray();
            // Part origins sit at the middle of each shell. Only the centre section carries its
            // load off centre: main gearbox, both engine mounts and the main gear lie well forward.
            distribution.centres = distribution.parts.Select(p =>
                p.transform == root ? BodyMassCentre : Vector3.zero).ToArray();
        }

        void PlaceParts()
        {
            // Reparent top down. Reuse the native lift-normal frames of the tail and wings.
            void Place(string key, string part, string parent, float x, float y, float z, bool keep = false)
            {
                var t = parts[part].transform;
                t.SetParent(parent == null ? root : parts[parent].transform, true);
                t.position = World(new Vector3(x,y,z));
                if (!keep) t.rotation = root.rotation;
                anchors[key] = t;
            }
            anchors["Body"] = root;
            Place("Cabin", "cockpit_R", null, 0f, 1.80f, 1.80f);
            Place("NoseBay", "cockpit_F", "cockpit_R", 0f, 1.60f, 3.40f);
            Place("Canopy", "canopyframe", "cockpit_R", 0f, 2.62f, 2.55f);
            Place("Nose", "nose", "cockpit_F", 0f, 1.35f, 4.70f);
            // The whole gun ring lies behind the front break plane, on the rear cockpit floor.
            Place("Chin", "turretMount", "cockpit_R", Layout.Chin.x, Layout.Chin.y, Layout.Chin.z);
            Place("RotorMast", "rotorhub", null, Layout.Hub.x, Layout.Hub.y, Layout.Hub.z);
            Place("Tail", "tail_F", null, 0f, 1.75f, -4.30f, true);
            Place("TailAft", "tail_R", "tail_F", 0f, 1.62f, -6.35f, true);
            Place("Fin", "tailfin", "tail_R", 0f, 2.55f, -9.00f, true);
            Place("RotorTail", "tailrotor", "tailfin", Layout.TailRotor.x, Layout.TailRotor.y, Layout.TailRotor.z);
            foreach (var side in new[] { -1f, 1f })
            {
                string s = side < 0 ? "L" : "R";
                Place("FuelBay"+s,"weaponbay_"+s,null,side*.82f,1.22f,-.85f);
                Place("Engine"+s,"engine_"+s,null,side*Layout.Engine.x,Layout.Engine.y,Layout.Engine.z);
                Place("Intake"+s,"intake_"+s,"engine_"+s,side*.96f,2.70f,-.10f);
                Place("Exhaust"+s,"exhaust_"+s,"engine_"+s,side*1.00f,2.95f,-2.75f);
                Place("Wing"+s,"wing_"+s,null,side*1.65f,1.66f,-.55f,true);
                Place("Wing"+s+"Tip","wingtip_"+s,"wing_"+s,side*2.62f,1.51f,-.55f,true);
                // One stabilizer on each side of the fin foot, so either can go alone.
                Place("Stabilizer"+s,"elevator_"+s,"tailfin",side*1.15f,1.43f,-9.05f,true);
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
            Fields.Set(shaft,"bladeLength",Layout.BladeLength);
            Fields.Set(shaft,"hubRadius",Layout.BladeRoot);
            Fields.Set(shaft,"bladeMass",78f);
            Fields.Set(shaft,"flapSpringUp",44000f);
            Fields.Set(shaft,"flapSpringDown",44000f);
            Fields.Set(shaft,"flapDamp",16500f);
            Fields.Set(shaft,"liftNumber",.055f);
            Fields.Set(shaft,"washout",6f);
            Fields.Set(shaft,"shaftFriction",3200f);
            Fields.Set(shaft,"nominalPower",3000000f);
            Fields.Set(shaft,"torqueLimit",140000f);
            Fields.Set(shaft,"nominalRPM",MainRpm);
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
                blade.hinge.localPosition = orientation * Vector3.forward * Layout.BladeRoot;
                blade.transform.localPosition = Vector3.zero;
                blade.transform.localRotation = Quaternion.identity;
                blade.transform.localScale = Vector3.one;
                var box = blade.GetComponent<BoxCollider>();
                if (box)
                {
                    box.center = Vector3.forward * (Layout.BladeLength*.5f);
                    box.size = new Vector3(Layout.BladeChord,.09f,Layout.BladeLength);
                }
                var nodes = blade.GetComponentsInChildren<Transform>(true);
                string key = "Blade"+(i+1);
                for(int j=0; j<Layout.BladeSections; j++)
                {
                    var span = nodes.Single(t => t.name == "segment"+(j+1));
                    span.localPosition = j==0 ? Vector3.zero : Vector3.forward * (Layout.BladeLength/Layout.BladeSections);
                    anchors[key+"."+j] = span;
                    if (j == 0) anchors[key] = span;
                }
            }

            // The drive turns like the donor's, so the anti-torque force keeps its direction (to
            // port) although the rotor sits on the starboard face. It pulls air through the fin side.
            var fanPart = parts["tailrotor"];
            var fan = fanPart.GetComponent<DuctedFan>();
            Fields.Set(fan,"gearing",TailRpm/MainRpm);
            Fields.Set(fan,"area",5.6f);
            Fields.Set(fan,"criticalParts",new UnitPart[] {fanPart,parts["tailfin"],parts["tail_R"],parts["tail_F"]});
            var force = Fields.Get<Transform>(fan,"thrustVector");
            force.position = fanPart.transform.position;
            force.rotation = root.rotation * Quaternion.LookRotation(Vector3.left,Vector3.up);
            var carrier = new GameObject("Z21_CrossRotor").transform;
            carrier.SetParent(fanPart.transform,false);
            carrier.gameObject.AddComponent<TailSpin>().fan = fan;
            anchors["RotorTail"] = carrier;

            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter,"rotorShaft",shaft);
            Fields.Set(filter,"tailRotor",fan);
            Fields.Set(filter,"tailRotorDist",9.76f);
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.rotorShafts = new[] { shaft };
            autopilot.tailRotor = fan;
        }


        // The art stands on loaded legs. Native travel starts at the unloaded leg, so the wheel
        // meshes hang lower by the compression at 8.3 t: 35 kN on each main leg, 11 kN aft.
        const float MainSpring = 219000f, TailSpring = 200000f;
        internal static float Compression(string key) => key == "GearN" ? .055f : .16f;

        void ConfigureGear()
        {
            foreach (var gear in aircraft.GetComponentsInChildren<LandingGear>(true))
            {
                var hinge = Fields.Get<Transform>(gear, "gearHinge");
                bool tail = hinge.IsChildOf(parts["tailrotor"].transform);
                float side = hinge.IsChildOf(parts["shoulder_L"].transform) ? -1f : 1f;
                var key = tail ? "GearN" : side < 0 ? "GearL" : "GearR";
                // The main legs load the centre section, never the cockpit joint. The tail leg
                // hangs under the boom end, which breaks away together with the fin.
                var parent = tail ? parts["tailfin"] : root.GetComponent<AeroPart>();
                var mount = tail ? Layout.TailStrutFront : Layout.Side(Layout.MainPivot,side);
                var bearing = new GameObject(key+"_Bearing").transform;
                bearing.SetParent(parent.transform,false);
                bearing.SetPositionAndRotation(World(mount),root.rotation);
                hinge.SetParent(bearing,true);
                hinge.localPosition = Vector3.zero;
                hinge.localRotation = Quaternion.identity;
                Fields.Set(gear,"attachedPart",parent);

                // Align the contact point, unsprung hub and rendered tyre on the
                // same axis. The donor wheel centre sat 168 mm outside its hub.
                var axle = tail ? Layout.TailWheel : Layout.Side(Layout.MainWheel,side);
                var extended = World(axle-Vector3.up*Compression(key));
                var wheel = Fields.Get<Transform[]>(gear,"wheels")[0];
                var hub = Fields.Get<GameObject>(gear,"unsprung").transform;
                gear.transform.rotation = root.rotation;
                gear.transform.position += extended - hub.position;
                hub.localRotation = Quaternion.identity;
                wheel.localPosition = Vector3.zero;
                wheel.localRotation = Quaternion.identity;
                float radius = axle.y, travel = tail ? .36f : .58f;
                Fields.Set(gear,"wheelRadius",radius);
                Fields.Set(gear,"suspensionTravel",travel);
                Fields.Set(gear,"springRate",tail ? TailSpring : MainSpring);
                Fields.Set(gear,"dampingRate",tail ? 13500f : 35000f);
                Fields.Set(gear,"maxCompression",travel-.03f);
                var bump = Fields.Get<GameObject>(gear,"bumpStop").transform;
                bump.SetPositionAndRotation(extended + root.up*(travel-radius),root.rotation);
                Fields.Set(gear,"castPoint",bump);

                // Fixed legs: see FixedGear. The fold angle only has to stay a valid divisor.
                Fields.Set(gear,"foldDegrees",1f);
                Fields.Set(gear,"foldSpeed",15f);
                Fields.Set(gear,"hingeFoldMotion",Vector3.zero);
                Fields.Set(gear,"strutRotation",0f);
                Fields.Set(gear,"foldVolume",0f);
                Fields.Set(gear,"latchVolume",0f);
                var moving = Fields.Get<Array>(gear,"movingParts");
                if (moving != null) Fields.Set(gear,"movingParts",Array.CreateInstance(moving.GetType().GetElementType(),0));
                Fields.Get<IList>(gear,"gearDoors")?.Clear();
                Fields.Set(gear,"mass",tail ? 25f : 110f);
                anchors.Add(key,hinge);
                wheels.Add(key,wheel);
            }
            aircraft.gameObject.AddComponent<ArmingSwitch>().aircraft = aircraft;
        }

        // Flares leave the dispensers on the boom sides, outward and slightly down, clear of the
        // rotors. The target camera looks out of the front of the sensor ball, the landing camera
        // forward under the belly between the main wheels.
        void ConfigureFlaresAndCameras()
        {
            var boom = parts["tail_F"];
            var ejector = aircraft.GetComponentInChildren<FlareEjector>(true);
            var points = Fields.Get<Array>(ejector,"ejectionPoints");
            if (points.Length != 2) throw new InvalidOperationException("Unexpected Chicane flare dispensers");
            for (int i = 0; i < points.Length; i++)
            {
                float side = i == 0 ? -1f : 1f;
                var point = points.GetValue(i);
                var mouth = Fields.Get<Transform>(point,"transform");
                mouth.SetParent(boom.transform,true);
                mouth.position = World(Layout.Side(Layout.FlareDispenser,side) + Vector3.right * (.05f*side));
                mouth.rotation = root.rotation * Quaternion.LookRotation(new Vector3(side*.94f,-.34f,0f),Vector3.up);
                Fields.Set(point,"part",boom);
            }
            var camera = aircraft.GetComponentInChildren<TargetCam>(true);
            Fields.Get<Transform>(camera,"camMountForward").position = World(Layout.SensorBall + Vector3.forward*.28f);
            var landing = Fields.Get<Transform>(camera,"camMountLanding");
            landing.SetParent(root,true);
            landing.position = World(Layout.LandingCamera);
            landing.localRotation = Quaternion.Euler(10f,0f,0f);
        }

        void ConfigureCrew()
        {
            foreach (var pilot in aircraft.pilots)
            {
                bool rear = aircraft.cockpitViewPoint.IsChildOf(pilot.transform);
                var part = parts[rear ? "cockpit_R" : "cockpit_F"];
                pilot.transform.SetParent(part.transform,true);
                Fields.Set(pilot,"unitPart",part);
                var eye = pilot.GetComponentsInChildren<Transform>(true).First(t => t.name == "helmetCamPoint");
                var position = rear ? Layout.PilotEye : Layout.CrewEye;
                pilot.transform.position += World(position) - eye.position;
                // Crew meshes are not part of the generated airframe. Keep the native
                // pilot and camera logic active, cull only the tiny distant renderers.
                var crew = pilot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh && r.name == "renderer_pilot").Cast<Renderer>().ToArray();
                if (crew.Length > 0)
                {
                    var node = new GameObject("Z21_Crew_LOD");
                    node.transform.SetParent(pilot.transform,false);
                    var lod = node.AddComponent<LODGroup>();
                    lod.SetLODs(new[] { new LOD(.042f,crew) });
                    lod.localReferencePoint = Vector3.zero;
                    lod.size = Layout.VisualSize;
                }
            }
        }

        // Four sets: chin gun, inner pylon pair, outer pylon pair, wing end rails. The donor's
        // internal bays are dropped. Its fixed wing pylon pair and two single tips are reused.
        void ConfigureStations()
        {
            var source = aircraft.weaponManager.hardpointSets;
            if (source.Length != 5 || source[0].hardpoints.Count != 1 || source[2].hardpoints.Count != 2)
                throw new InvalidOperationException("Unexpected Chicane menu structure");
            int index = 0;
            Hardpoint Station(string name, string carrier, Vector3 face)
            {
                var part = parts[carrier];
                var t = new GameObject(name).transform;
                t.gameObject.layer = part.gameObject.layer;
                t.SetParent(part.transform,false);
                t.SetPositionAndRotation(World(face),root.rotation);
                var point = new Hardpoint
                {
                    transform = t, part = part, HardpointIndex = index++,
                    bayDoors = Array.Empty<BayDoor>(),
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>()
                };
                var rails = AccessTools.Field(typeof(Hardpoint),"pylonOptions");
                rails.SetValue(point,Array.CreateInstance(rails.FieldType.GetElementType(),0));
                return point;
            }
            HardpointSet Pair(string name, string id, string carrier, Vector3 face) => new HardpointSet
            {
                name = name, SymmetryName = "", precludingHardpointSets = new List<byte>(),
                weaponOptions = new List<WeaponMount> { null },
                // The store hangs on the piece that carries its pylon, and leaves with it.
                hardpoints = new List<Hardpoint>
                {
                    Station("Z21_"+id+"_L",carrier+"_L",Layout.Side(face,-1f)),
                    Station("Z21_"+id+"_R",carrier+"_R",face)
                }
            };
            var chin = source[0];
            chin.name = "Chin Gun";
            chin.precludingHardpointSets = new List<byte>();
            chin.hardpoints[0].HardpointIndex = index++;
            aircraft.weaponManager.hardpointSets = new[]
            {
                chin,
                Pair("Inner Wing Pylons","Pylon_Inner","wing",Layout.InnerPylon),
                Pair("Outer Wing Pylons","Pylon_Outer","wing",Layout.OuterPylon),
                Pair("Wing End Rails","Rail_Tip","wingtip",Layout.TipRail)
            };
            ConfigureGun();
        }

        // The turntable traverses the housing, the trunnion elevates the barrel group. Rounds,
        // flash and smoke leave from the muzzle of the drawn barrel.
        void ConfigureGun()
        {
            var gun = parts["turretMount"].GetComponentInChildren<Gun>(true);
            var turret = parts["turretMount"].GetComponentInChildren<Turret>(true);
            if (!gun || !turret) throw new InvalidOperationException("Unexpected Chicane chin gun");
            turret.transform.localPosition = Vector3.zero;
            turret.transform.localRotation = Quaternion.identity;
            gun.transform.localRotation = Quaternion.identity;
            gun.transform.position = World(Layout.Trunnion);
            Fields.Set(turret,"traverseRange",Layout.GunTraverse);
            var muzzles = Fields.Get<Transform[]>(gun,"muzzles");
            foreach (var muzzle in muzzles)
            {
                muzzle.position = World(Layout.Muzzle);
                muzzle.localRotation = Quaternion.identity;
            }
            anchors["Chin"] = turret.transform;
            anchors["Chin.Gun"] = gun.transform;
        }


        void ConfigureDamagePhysics()
        {
            var body = root.GetComponent<AeroPart>();
            var tail = (AeroPart)parts["tail_F"];
            var tear = tail.Joints?.FirstOrDefault()?.breakSound;
            var small = Fields.Get<GameObject[]>(parts["engine_L"], "disintegrationEffects");
            var medium = Fields.Get<GameObject[]>(tail, "disintegrationEffects");

            // Every shell keeps the donor's armour, damage channels, ignition and failure handlers.
            // Joint ratings follow the lighter airframe, in tenths of the breaking load as the game
            // multiplies them. A link with a release partner lets go when that partner breaks away.
            // Iterations are raised on every link because the boom and mast are long.
            void Tune(string name, float kg, float threshold, float wing, float drag, params (string to, float limit, string release)[] links)
            {
                var part = (AeroPart)parts[name];
                part.mass = kg;
                Fields.Set(part,"baseMass",0f);
                Fields.Set(part,"centerOfMass",null);
                Fields.Set(part,"structuralThreshold",threshold);
                Fields.Set(part,"disintegrateObjects",Array.Empty<GameObject>());
                var fragments = kg >= 140 ? medium : small;
                if (fragments != null) Fields.Set(part,"disintegrationEffects",fragments);
                if (wing >= 0f) part.SetWingArea(wing);
                part.dragArea = drag;
                part.Joints = links.Select(link => new PartJoint
                {
                    connectedPart = link.to == "root" ? body : parts[link.to],
                    tensor = link.release == null ? null : parts[link.release], anchor = null,
                    breakForce = link.limit, breakTorque = link.limit, breakSound = tear,
                    // From 20 on the game builds a sprung hinge in place of a rigid joint.
                    solverIterations = 19
                }).ToArray();
            }
            // Wing areas below zero keep the donor's value. The centre section drag includes both
            // fixed main legs, the fin's the tail leg. The sum holds a loaded aircraft to about
            // 320 km/h in level flight (Source/QA/flight_estimate.py).
            Tune(body.name,1889,0,1.8f,1.152f);
            Tune("cockpit_R",620,0,-1,.08f, ("root",170000,null));
            Tune("cockpit_F",620,-100,-1,.08f, ("cockpit_R",78000,null), ("root",34000,"cockpit_R"));
            Tune("canopyframe",90,0,-1,.016f, ("cockpit_R",44000,null), ("cockpit_F",24000,"cockpit_F"));
            Tune("nose",170,-50,-1,.032f, ("cockpit_F",62000,null));
            Tune("turretMount",150,-50,-1,.048f, ("cockpit_R",58000,null), ("cockpit_F",30000,"cockpit_F"));
            Tune("rotorhub",500,-25,-1,.192f, ("root",330000,null), ("cockpit_R",60000,"cockpit_R"));
            // The boom hangs on the centre section and the cheeks alone: losing it leaves the cabin whole.
            Tune("tail_F",150,-50,1.1f,.08f, ("root",125000,null), ("weaponbay_L",26000,"weaponbay_L"), ("weaponbay_R",26000,"weaponbay_R"));
            Tune("tail_R",100,-50,-1,.48f, ("tail_F",76000,null), ("root",23000,"tail_F"));
            Tune("tailfin",85,-50,1.5f,.144f, ("tail_R",58000,null), ("tail_F",20000,"tail_R"));
            Tune("tailrotor",60,-70,0,.144f, ("tailfin",46000,null));
            // The tail gearbox sits inside the fin head, so the fin takes the donor gearbox armour.
            Fields.Set(parts["tailfin"],"armorProperties",Fields.Get<ArmorProperties>(parts["tailrotor"],"armorProperties"));

            foreach (var side in new[] { "L", "R" })
            {
                Tune("elevator_"+side,20,-25,1.0f,.032f, ("tailfin",13000,null), ("tail_R",6000,"tailfin"));
                Tune("weaponbay_"+side,220,-100,-1,.08f, ("root",64000,null), ("engine_"+side,18000,"engine_"+side));
                Tune("wing_"+side,100,-40,1.5f,.032f, ("root",50000,null), ("weaponbay_"+side,16000,"weaponbay_"+side));
                Tune("wingtip_"+side,22,-40,.45f,.016f, ("wing_"+side,17000,null));
                Tune("engine_"+side,300,-50,-1,.08f, ("root",30000,null));
                Tune("intake_"+side,50,-25,-1,.032f, ("engine_"+side,16000,null), ("root",12000,"engine_"+side));
                Tune("exhaust_"+side,70,-25,-1,.048f, ("engine_"+side,18000,null));
                // Keep the donor's two unused network slots inert and away from the gear.
                var key = "shoulder_"+side;
                var spare = (AeroPart)parts[key];
                spare.transform.SetParent(root,false);
                spare.transform.localPosition = Vector3.zero;
                spare.transform.localRotation = Quaternion.identity;
                Tune(key,1,-99999f,0,0, ("root",1e9f,null));
                Fields.Set(spare,"disintegrationEffects",Array.Empty<GameObject>());
                var engine = parts["engine_"+side].GetComponent<TurbineEngine>();
                Fields.Set(engine,"maxPower",EnginePower);
                var failure = Fields.Get<Transform>(engine,"failureTransform");
                if (failure) failure.position = engine.transform.position;
                // The gas leaves upward and aft from the scoop, not from the middle of the shell.
                var outlet = World(Layout.Side(Layout.ExhaustLip,side == "L" ? -1f : 1f));
                foreach (var haze in Fields.Get<ParticleSystem[]>(engine,"heatHazeParticles") ?? Array.Empty<ParticleSystem>())
                {
                    if (!haze) continue;
                    // Clear of the lip and rising: the native haze falls and would smear the nacelle.
                    haze.transform.position = outlet + haze.transform.forward * .5f;
                    var plume = haze.main;
                    plume.gravityModifier = 0f;
                }
            }
            // Independent fuel cells. Native RecalcFuelCapacity sums these on spawn.
            foreach (var tank in aircraft.GetComponentsInChildren<FuelTank>(true))
            {
                var carrier = tank.GetComponent<UnitPart>();
                Fields.Set(tank,"part",carrier);
                float kg = carrier == body ? 700f : 350f;
                Fields.Set(tank,"fuelCapacity",kg);
                tank.fuelMass = kg;
            }
            var canopy = parts["canopyframe"].GetComponent<Canopy>();
            if (canopy)
            {
                canopy.attachedPart = (AeroPart)parts["canopyframe"];
                canopy.ejectionTransform = parts["canopyframe"].transform;
                Fields.Set(canopy,"glassRenderers",Array.Empty<Renderer>());
                var hinges = Fields.Get<Array>(canopy,"canopyHinges");
                if (hinges != null)
                    Fields.Set(canopy,"canopyHinges",Array.CreateInstance(hinges.GetType().GetElementType(),0));
            }
            var systems = aircraft.gameObject.AddComponent<Z21DamageSystems>();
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

