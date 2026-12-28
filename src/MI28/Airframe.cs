using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mi28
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
        void Start() => Fields.Set(GetComponent<RotorShaft>(), "rotorDiskArea", Mathf.PI * 8.6f * 8.6f);
    }

    public sealed class TailSpin : MonoBehaviour
    {
        public DuctedFan fan;
        float angle;
        void LateUpdate()
        {
            if (!fan) return;
            // Game fan uses geared RPM. The visual cross follows the same RPM ratio.
            angle = Mathf.Repeat(angle - 6f * Time.deltaTime * 1125f * fan.GetRPM() / Airframe.TailRpm, 360f);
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
        internal const float MainRpm = 225f, TailRpm = 2800f;
        internal static readonly int[] StockGroups = { 0, 2, 3, 4 };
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
            throw new InvalidOperationException("Unknown Mi-28 mesh owner " + owner);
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
            ExteriorLights.Configure(this, aircraft);
            ConfigureStations();
            ConfigureDamagePhysics();
            var art = new Model(this, aircraft);
            art.Attach();
            AnalogInstruments.Install(this, aircraft);
            RotorExposure.AddTo(aircraft, art.Glass);
            art.BindColliders();
            var distribution = aircraft.gameObject.AddComponent<MassDistribution>();
            distribution.parts = parts.Values.ToArray();
            // The extended cockpit shifts the visual and collision anchors only.
            // Retain each original mass centre in both physics LODs and at all fuel loads.
            distribution.centres = distribution.parts.Select(p =>
            {
                if (p.transform == root) return new Vector3(0f, -.09f, .83f);
                switch (p.name)
                {
                    case "cockpit_R": return Vector3.back * .14f;
                    case "canopyframe": return Vector3.back * .25f;
                    case "cockpit_F":
                    case "nose":
                    case "turretMount": return Vector3.back * .50f;
                    default: return Vector3.zero;
                }
            }).ToArray();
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
            Place("Cabin", "cockpit_R", null, 0f, 2.10f, 2.24f);
            Place("Canopy", "canopyframe", "cockpit_R", 0f, 2.98f, 3.15f);
            Place("NoseBay", "cockpit_F", "cockpit_R", 0f, 1.85f, 4.15f);
            Place("Nose", "nose", "cockpit_F", 0f, 1.78f, 5.50f);
            Place("Chin", "turretMount", "cockpit_F", 0f, .93f, 4.63f);
            Place("RotorMast", "rotorhub", null, 0f, 4.28f, 0f);
            Place("Tail", "tail_F", null, 0f, 1.81f, -5.1f, true);
            Place("TailAft", "tail_R", "tail_F", 0f, 1.55f, -8.2f, true);
            Place("Fin", "tailfin", "tail_R", 0f, 1.98f, -10.8f, true);
            Place("RotorTail", "tailrotor", "tailfin", -.49f, 3.23f, -11.5f);
            foreach (var side in new[] { -1f, 1f })
            {
                string s = side < 0 ? "L" : "R";
                Place("FuelBay"+s,"weaponbay_"+s,null,side*.58f,1.18f,-1.22f);
                Place("Engine"+s,"engine_"+s,null,side*1.12f,2.6f,-.63f);
                Place("Intake"+s,"intake_"+s,"engine_"+s,side*1.12f,2.6f,.95f);
                Place("Exhaust"+s,"exhaust_"+s,"engine_"+s,side*1.18f,2.56f,-2.3f);
                Place("Wing"+s,"wing_"+s,null,side*2f,1.92f,-.63f,true);
                Place("Wing"+s+"Tip","wingtip_"+s,"wing_"+s,side*3.2f,1.86f,-.60f,true);
                Place("Stabilizer"+s,"elevator_"+s,side < 0 ? "tailfin" : "elevator_L",side < 0 ? .51f : 1.43f,3.02f,-11.44f,true);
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
            Fields.Set(shaft,"bladeLength",7.75f);
            Fields.Set(shaft,"hubRadius",.85f);
            Fields.Set(shaft,"bladeMass",95f);
            Fields.Set(shaft,"flapSpringUp",48000f);
            Fields.Set(shaft,"flapSpringDown",48000f);
            Fields.Set(shaft,"flapDamp",20000f);
            Fields.Set(shaft,"liftNumber",.065f);
            Fields.Set(shaft,"washout",6f);
            Fields.Set(shaft,"shaftFriction",3650f);
            Fields.Set(shaft,"nominalPower",3400000f);
            Fields.Set(shaft,"torqueLimit",170000f);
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
                blade.hinge.localPosition = orientation * Vector3.forward * .85f;
                blade.transform.localPosition = Vector3.zero;
                blade.transform.localRotation = Quaternion.identity;
                blade.transform.localScale = Vector3.one;
                var box = blade.GetComponent<BoxCollider>();
                if (box)
                {
                    box.center = Vector3.forward * 3.875f;
                    box.size = new Vector3(.57f,.10f,7.75f);
                }
                var nodes = blade.GetComponentsInChildren<Transform>(true);
                string key = "Blade"+(i+1);
                for(int j=0; j<5; j++)
                {
                    var span = nodes.Single(t => t.name == "segment"+(j+1));
                    span.localPosition = j==0 ? Vector3.zero : Vector3.forward * 1.55f;
                    anchors[key+"."+j] = span;
                    if (j == 0) anchors[key] = span;
                }
            }

            var fanPart = parts["tailrotor"];
            var fan = fanPart.GetComponent<DuctedFan>();
            Fields.Set(fan,"gearing",TailRpm/MainRpm);
            Fields.Set(fan,"area",5.6f);
            Fields.Set(fan,"criticalParts",new UnitPart[] {fanPart,parts["tailfin"],parts["tail_R"],parts["tail_F"]});
            var force = Fields.Get<Transform>(fan,"thrustVector");
            force.position = fanPart.transform.position;
            force.rotation = root.rotation * Quaternion.LookRotation(Vector3.left,Vector3.up);
            var carrier = new GameObject("MI28_CrossRotor").transform;
            carrier.SetParent(fanPart.transform,false);
            carrier.gameObject.AddComponent<TailSpin>().fan = fan;
            anchors["RotorTail"] = carrier;

            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter,"rotorShaft",shaft);
            Fields.Set(filter,"tailRotor",fan);
            Fields.Set(filter,"tailRotorDist",10.0f);
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.rotorShafts = new[] { shaft };
            autopilot.tailRotor = fan;
        }


        // Static authored stance, compression removed on the rolling meshes and
        // restored by native suspension load. Keep foldDegrees valid for the engine.
        internal static float Compression(string key) => key == "GearN" ? .051f : .076f;

        void ConfigureGear()
        {
            foreach (var gear in aircraft.GetComponentsInChildren<LandingGear>(true))
            {
                var hinge = Fields.Get<Transform>(gear, "gearHinge");
                bool tail = hinge.IsChildOf(parts["tailrotor"].transform);
                bool left = hinge.IsChildOf(parts["shoulder_L"].transform);
                var key = tail ? "GearN" : left ? "GearL" : "GearR";
                float side = left ? -1 : 1;
                var parent = tail ? parts["tailfin"] : root.GetComponent<AeroPart>();
                // Each gear travels about its own transverse bearing. The native
                // actuator reads the angle between this bearing and the hinge.
                // The bearing stays with the associated aircraft part on breakup.
                var mount = tail ? new Vector3(0f,.81f,-10.25f) : new Vector3(side*.56f,1.28f,1.11f);
                var bearing = new GameObject(key+"_Bearing").transform;
                bearing.SetParent(parent.transform,false);
                bearing.SetPositionAndRotation(World(mount),root.rotation);
                hinge.SetParent(bearing,true);
                hinge.localPosition = Vector3.zero;
                hinge.localRotation = Quaternion.identity;
                Fields.Set(gear,"attachedPart",parent);

                // Align the contact point, unsprung hub and rendered tyre on the
                // same axis. The donor wheel centre sat 168 mm outside its hub.
                var axle = tail ? new Vector3(0f,.26f,-10.47f) : new Vector3(side*1.38f,.39f,1.11f);
                var extended = World(axle-Vector3.up*Compression(key));
                var wheel = Fields.Get<Transform[]>(gear,"wheels")[0];
                var hub = Fields.Get<GameObject>(gear,"unsprung").transform;
                gear.transform.rotation = root.rotation;
                gear.transform.position += extended - hub.position;
                hub.localRotation = Quaternion.identity;
                wheel.localPosition = Vector3.zero;
                wheel.localRotation = Quaternion.identity;
                float radius = axle.y, travel = tail ? .38f : .52f;
                Fields.Set(gear,"wheelRadius",radius);
                Fields.Set(gear,"suspensionTravel",travel);
                Fields.Set(gear,"springRate",tail ? 195000f : 570000f);
                Fields.Set(gear,"dampingRate",tail ? 14800f : 44200f);
                Fields.Set(gear,"maxCompression",travel-.04f);
                var bump = Fields.Get<GameObject>(gear,"bumpStop").transform;
                bump.SetPositionAndRotation(extended + root.up*(travel-radius),root.rotation);
                Fields.Set(gear,"castPoint",bump);
                // The mains sweep aft beside the lower fairings. The small rear
                // wheel tucks forward under the boom. Keep the exposed tires
                // clear of the skin, with no invented enclosed wheel wells.
                // All three native actuators must finish on the same frame.
                float degrees = tail ? -56f : 73f;
                Fields.Set(gear,"foldDegrees",degrees);
                Fields.Set(gear,"foldSpeed",Mathf.Abs(degrees)/2.8f);
                // A short drop keeps the leading fork tie clear of the tail skin.
                Fields.Set(gear,"hingeFoldMotion",tail ? Vector3.down*.038f : Vector3.left*side*.09f);
                Fields.Set(gear,"strutRotation",0f);
                anchors.Add(key,hinge);
                wheels.Add(key,wheel);
            }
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
                var position = rear ? new Vector3(0,3.12f,2.14f) : new Vector3(0,2.51f,4.05f);
                pilot.transform.position += World(position) - eye.position;
                // Crew meshes are not part of the generated airframe. Keep the native
                // pilot and camera logic active, cull only the tiny distant renderers.
                var crew = pilot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh && r.name == "renderer_pilot").Cast<Renderer>().ToArray();
                if (crew.Length > 0)
                {
                    var node = new GameObject("MI28_Crew_LOD");
                    node.transform.SetParent(pilot.transform,false);
                    var lod = node.AddComponent<LODGroup>();
                    lod.SetLODs(new[] { new LOD(.042f,crew) });
                    lod.localReferencePoint = Vector3.zero;
                    lod.size = 17.2f;
                }
            }
        }

        // Use only existing game groups. Each retained mount travels with its matching mesh.
        void ConfigureStations()
        {
            var source = aircraft.weaponManager.hardpointSets;
            if (source.Length != 5) throw new InvalidOperationException("Unexpected Chicane menu structure");
            var slots = StockGroups.Select(i => source[i]).ToArray();
            int index = 0;
            for (int group=0; group<slots.Length; group++)
            {
                var slot = slots[group];
                slot.precludingHardpointSets = new List<byte>();
                foreach (var point in slot.hardpoints)
                {
                    point.HardpointIndex = (byte)index++;
                    if (group == 0) continue;
                    bool left = point.part.name.EndsWith("_L");
                    point.part = parts[left ? "wing_L" : "wing_R"];
                    var t = point.transform;
                    t.SetParent(point.part.transform,true);
                    t.position = World(new Vector3((left ? -1 : 1) * (group == 1 ? 2f : 2.67f),1.48f,-.60f));
                    t.rotation = root.rotation;
                }
            }
            aircraft.weaponManager.hardpointSets = slots;
            var chin = parts["turretMount"].GetComponentInChildren<Gun>(true);
            if (chin) anchors["Chin"] = chin.transform;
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
            Tune(body.name,2800,null,0,-100);
            Tune("cockpit_R",680,null,240000,-75);
            Tune("cockpit_F",560,"cockpit_R",165000,-50);
            Tune("canopyframe",120,"cockpit_R",62000,-20);
            Tune("nose",130,"cockpit_F",47000,-20);
            Tune("turretMount",150,"cockpit_F",63000,-25);
            Tune("rotorhub",620,null,590000,-40);
            Tune("tail_F",240,null,185000,-35);
            Tune("tail_R",160,"tail_F",126000,-35);
            Tune("tailfin",95,"tail_R",83000,-25,1.40f);
            Tune("tailrotor",90,"tailfin",56000,-15,0f);
            ((AeroPart)parts["tailrotor"]).dragArea = .085f;
            Tune("elevator_L",32,"tailfin",26000,-12,.95f);
            Tune("elevator_R",32,"elevator_L",21000,-12,.85f);

            foreach (var side in new[] { "L", "R" })
            {
                Tune("weaponbay_"+side,405,null,88000,-30);
                Tune("wing_"+side,205,null,80000,-25,1.7f);
                Tune("wingtip_"+side,40,"wing_"+side,24500,-15,.45f);
                Tune("engine_"+side,420,null,94000,-40);
                Tune("intake_"+side,80,"engine_"+side,37000,-15);
                Tune("exhaust_"+side,110,"engine_"+side,39000,-18);
                // Keep the donor's two unused network slots inert and away from the gear.
                var key = "shoulder_"+side;
                var spare = (AeroPart)parts[key];
                spare.transform.SetParent(root,false);
                spare.transform.localPosition = Vector3.zero;
                spare.transform.localRotation = Quaternion.identity;
                Tune(key,1,null,1e9f,-99999f,0f);
                spare.dragArea = 0f;
                Fields.Set(spare,"disintegrationEffects",Array.Empty<GameObject>());
                var engine = parts["engine_"+side].GetComponent<TurbineEngine>();
                Fields.Set(engine,"maxPower",1820000f);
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
                float kg = carrier == body ? 660f : 320f;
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
            var systems = aircraft.gameObject.AddComponent<Mi28DamageSystems>();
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

