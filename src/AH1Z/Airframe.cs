using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Object = UnityEngine.Object;

namespace AH1Z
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
        void Start() => Fields.Set(GetComponent<RotorShaft>(), "rotorDiskArea", Mathf.PI * Dims.MainRadius * Dims.MainRadius);
    }

    public sealed class TailSpin : MonoBehaviour
    {
        public DuctedFan fan;
        float angle;
        void LateUpdate()
        {
            if (!fan) return;
            // The game's fan speed is a load figure. The visible blades turn at the real speed in the same ratio.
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

    // Lower depression limit near the surface. The flight director and manual
    // gunner share the stop, so neither can drive the long barrels into the pad.
    public sealed class GunClearance : MonoBehaviour
    {
        public Aircraft owner;
        public Turret sight;
        bool free;
        void FixedUpdate()
        {
            if (!owner || !sight) return;
            bool high = owner.radarAlt > (free ? 4f : 5f);
            if (high == free) return;
            free = high;
            Fields.Set(sight, "minElevation", high ? -50f : -18f);
        }
    }

    internal sealed class Airframe
    {
        internal const float RootHeight = Dims.RootHeight;
        // Modelled main tip 222 m/s, tail tip 207 m/s. TailRpm is the load figure of the native fan.
        internal const float MainRpm = 290f, TailRpm = 2800f, FanMaxRpm = 3000f, TailVisualRpm = 1330f;
        // Collective of a hover at the usual weight. The hover assist holds height for a lever within a tenth of it.
        internal const float HoverCollective = .17f;
        // Chicane menu groups that stay: chin gun, stub pylons, left tip pylon, right tip pylon. No internal bays. The two wing
        // tip stations are a fifth group of our own.
        internal static readonly int[] StockGroups = { 0, 2, 3, 4 };
        internal const int TipGroup = 4;
        internal readonly StatusPanel panel = new StatusPanel();
        readonly Aircraft aircraft;
        readonly Transform root;
        readonly Dictionary<string,Transform> anchors = new Dictionary<string,Transform>();
        readonly Dictionary<string,Transform> wheels = new Dictionary<string,Transform>();
        readonly Dictionary<string,UnitPart> parts;
        Transform barrel, receiver, hub;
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
            if (motion == "Gun" && owner == "Chin") return barrel;
            if (motion == "Receiver" && owner == "Chin") return receiver;
            if (anchors.TryGetValue(owner, out var anchor)) return anchor;
            throw new InvalidOperationException("Unknown AH-1Z mesh owner " + owner);
        }
        internal Transform ColliderOwner(string owner)
        {
            if (owner == "Chin") return parts["turretMount"].transform;
            if (owner == "RotorTail") return parts["tailrotor"].transform;
            if (owner == "RotorMain") return parts["rotorhub"].transform;
            if (owner.StartsWith("Gear",StringComparison.Ordinal))
                return root;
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

            // The engine fire keeps its stock direction although the engine frames are squared up.
            var fires = new[] { "engine_L", "engine_R" }
                .Select(n => Fields.Get<Transform>(parts[n].GetComponent<TurbineEngine>(), "failureTransform"))
                .Where(t => t).ToDictionary(t => t, t => t.rotation);
            PlaceParts();
            ConfigureRotors();
            ConfigureGear();
            ConfigureCrew();
            ConfigureSensors();
            ExteriorLights.Configure(this, aircraft);
            ConfigureStations();
            JointTable.Apply(parts);
            ConfigureAerodynamics();
            ConfigureDamagePhysics();
            foreach (var fire in fires) fire.Key.rotation = fire.Value;
            var art = new Model(this, aircraft);
            art.Attach();
            AnalogInstruments.Install(this, aircraft);
            RotorExposure.AddTo(aircraft, art.Glass);
            art.BindColliders();
            hub.localRotation = Quaternion.identity;
            var distribution = aircraft.gameObject.AddComponent<MassDistribution>();
            distribution.parts = parts.Values.ToArray();
            // Every part stands at its own mass centre except the body, whose frame is the aircraft origin, and the gun
            // mount, which also carries the magazine under the cabin floor.
            distribution.centres = distribution.parts.Select(p =>
                p.transform == root ? root.InverseTransformPoint(World(Stations.BodyMass))
                : p.name == "turretMount" ? p.transform.InverseTransformPoint(World(Stations.GunMass))
                : Vector3.zero).ToArray();
            // The game adds up mass, balance and inertia of the merged airframe itself and reads these points.
            for (int i = 0; i < distribution.parts.Length; i++)
            {
                if (distribution.centres[i] == Vector3.zero) continue;
                var node = new GameObject("AH1Z_MassCentre").transform;
                node.SetParent(distribution.parts[i].transform, false);
                node.localPosition = distribution.centres[i];
                Fields.Set(distribution.parts[i], "centerOfMass", node);
            }
        }

        void PlaceParts()
        {
            // Reparent top down. Reuse the native lift-normal frames of the tail and wings.
            void Place(string key, string part, string parent, Vector3 point, bool keep = false)
            {
                var t = parts[part].transform;
                t.SetParent(parent == null ? root : parts[parent].transform, true);
                t.position = World(point);
                if (!keep) t.rotation = root.rotation;
                anchors[key] = t;
            }
            anchors["Body"] = root;
            Place("Cabin", "cockpit_R", null, Stations.Cabin);
            Place("Canopy", "canopyframe", "cockpit_R", Stations.Canopy);
            Place("NoseBay", "cockpit_F", "cockpit_R", Stations.NoseBay);
            // The laser designator looks out of this transform, so it sits in the sensor ball.
            Place("Nose", "nose", "cockpit_F", Dims.NoseBall);
            Place("Chin", "turretMount", "cockpit_F", Dims.Chin);
            Place("RotorMast", "rotorhub", null, Dims.MainHub);
            // The mast leans forward. Lift axis, torque axis and blades all follow this part.
            parts["rotorhub"].transform.rotation = root.rotation * Quaternion.Euler(Dims.MastTilt,0f,0f);
            Place("Tail", "tail_F", null, Stations.Tail, true);
            Place("TailAft", "tail_R", "tail_F", Stations.TailAft, true);
            Place("Fin", "tailfin", "tail_R", Stations.Fin, true);
            Place("RotorTail", "tailrotor", "tailfin", Dims.TailHub);
            foreach (var side in new[] { -1f, 1f })
            {
                string s = side < 0 ? "L" : "R";
                Vector3 At(Vector3 point) => Dims.Mirror(point, side);
                Place("Shoulder"+s,"shoulder_"+s,"cockpit_R",At(Stations.Shoulder));
                Place("FuelBay"+s,"weaponbay_"+s,null,At(Stations.FuelBay));
                Place("Engine"+s,"engine_"+s,null,At(Dims.Engine));
                Place("Intake"+s,"intake_"+s,"engine_"+s,At(Dims.Intake));
                Place("Exhaust"+s,"exhaust_"+s,"engine_"+s,At(Dims.Exhaust));
                Place("Wing"+s,"wing_"+s,null,At(Stations.Wing),true);
                Place("Wing"+s+"Tip","wingtip_"+s,"wing_"+s,At(Stations.WingTip),true);
                Place("Stabilizer"+s,"elevator_"+s,"tail_F",At(Stations.Stabilizer),true);
            }
        }

        void ConfigureRotors()
        {
            var mast = parts["rotorhub"];
            var shaft = mast.GetComponent<RotorShaft>();
            hub = Fields.Get<Transform>(shaft,"hubRotator");
            hub.localPosition = Vector3.zero;
            // Head and blades are drawn flat. They are bound to a level hub, and Build then lays the hub on the leaning mast.
            hub.rotation = root.rotation;
            anchors["RotorMain"] = hub;
            Fields.Set(shaft,"bladeLength",Dims.BladeLength);
            Fields.Set(shaft,"hubRadius",Dims.MainRoot);
            Fields.Set(shaft,"bladeMass",91f);
            Fields.Set(shaft,"flapSpringUp",40000f);
            Fields.Set(shaft,"flapSpringDown",40000f);
            Fields.Set(shaft,"flapDamp",16000f);
            Fields.Set(shaft,"liftNumber",.073f);
            Fields.Set(shaft,"washout",8f);
            Fields.Set(shaft,"dragBase",.001f);
            Fields.Set(shaft,"dragExponent",.80f);
            Fields.Set(shaft,"stallAngle",13f);
            Fields.Set(shaft,"cyclicTravel",9f);
            Fields.Set(shaft,"collectiveTravel",9.0f);
            Fields.Set(shaft,"shaftFriction",2650f);
            Fields.Set(shaft,"nominalPower",2450000f);
            Fields.Set(shaft,"torqueLimit",96500f);
            Fields.Set(shaft,"nominalRPM",MainRpm);
            // The Chicane's rotor turns clockwise seen from above, this one the other way. The lead angle of the cyclic changes
            // sign with it (Z-20, flown).
            Fields.Set(shaft,"turnDirection",RotorShaft.TurnDirection.anticlockwise);
            Fields.Set(shaft,"phaseLag",50f);
            shaft.gameObject.AddComponent<DiscArea>();
            var donor = hub.GetComponentsInChildren<SwashRotor>(true).OrderBy(b => b.name).ToList();
            if (donor.Count != 4) throw new InvalidOperationException("Unexpected Chicane rotor layout");
            Fields.Set(shaft,"rotors",donor.ToArray());
            for(int i=0; i<donor.Count; i++)
            {
                var blade = donor[i];
                var orientation = Quaternion.AngleAxis(-90f*i, Vector3.up);
                blade.hinge.localRotation = orientation;
                blade.hinge.localPosition = orientation * Vector3.forward * Dims.MainRoot;
                blade.transform.localPosition = Vector3.zero;
                blade.transform.localRotation = Quaternion.identity;
                blade.transform.localScale = Vector3.one;
                var box = blade.GetComponent<BoxCollider>();
                if (box)
                {
                    box.center = Vector3.forward * (Dims.BladeLength * .5f);
                    box.size = new Vector3(Dims.BladeChord,.10f,Dims.BladeLength);
                }
                var nodes = blade.GetComponentsInChildren<Transform>(true);
                string key = "Blade"+(i+1);
                for(int j=0; j<5; j++)
                {
                    var span = nodes.Single(t => t.name == "segment"+(j+1));
                    span.localPosition = j==0 ? Vector3.zero : Vector3.forward * Dims.BladeSegment;
                    anchors[key+"."+j] = span;
                    if (j == 0) anchors[key] = span;
                }
            }

            var fanPart = parts["tailrotor"];
            var fan = fanPart.GetComponent<DuctedFan>();
            Fields.Set(fan,"gearing",TailRpm/MainRpm);
            Fields.Set(fan,"area",Mathf.PI*Dims.TailRadius*Dims.TailRadius);
            Fields.Set(fan,"nominalPower",600000f);
            Fields.Set(fan,"maxRPM",FanMaxRpm);
            // The body turns to starboard under the anticlockwise rotor, so the tail rotor pushes the tail to starboard and a
            // right pedal asks for less of it.
            Fields.Set(fan,"yawCoef",-11500f);
            Fields.Set(fan,"criticalParts",new UnitPart[] {fanPart,parts["tailfin"],parts["tail_R"],parts["tail_F"]});
            var force = Fields.Get<Transform>(fan,"thrustVector");
            force.position = fanPart.transform.position;
            force.rotation = root.rotation * Quaternion.LookRotation(Vector3.right,Vector3.up);
            var carrier = new GameObject("AH1Z_TailRotor").transform;
            carrier.SetParent(fanPart.transform,false);
            carrier.gameObject.AddComponent<TailSpin>().fan = fan;
            anchors["RotorTail"] = carrier;

            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter,"rotorShaft",shaft);
            Fields.Set(filter,"tailRotor",fan);
            // DuctedFan scales its thrust by the squared share of the top speed. The arm of the torque trim allows for that.
            Fields.Set(filter,"tailRotorDist",Mathf.Abs(Dims.TailHub.z)*(TailRpm/FanMaxRpm)*(TailRpm/FanMaxRpm));
            Fields.Set(Fields.Get<object>(filter,"autoHover"),"hoverBaseThrottle",HoverCollective);
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.rotorShafts = new[] { shaft };
            autopilot.tailRotor = fan;
            Fields.Set(Fields.Get<object>(autopilot,"hoverController"),"hoverThrottle",HoverCollective);
        }


        // Static authored stance, compression removed on the rolling meshes and
        // restored by native suspension load.
        internal static float Compression(string key) => key == "GearN" ? Dims.TailCompression : Dims.MainCompression;

        // Drag of the fixed gear. It is a permanent part of the carrying part and equals the extended drag of the native
        // component, so no gear state changes it.
        const float MainGearDrag = .55f, TailGearDrag = .00f, BodyDrag = 1.35f, AftBoomDrag = .26f;

        void ConfigureGear()
        {
            var state = aircraft.gameObject.AddComponent<FixedGear>();
            state.aircraft = aircraft;
            state.mount = root.GetComponent<AeroPart>();
            foreach (var gear in aircraft.GetComponentsInChildren<LandingGear>(true))
            {
                var hinge = Fields.Get<Transform>(gear, "gearHinge");
                bool tail = hinge.IsChildOf(parts["tailrotor"].transform);
                bool left = hinge.IsChildOf(parts["shoulder_L"].transform);
                var key = tail ? "GearN" : left ? "GearL" : "GearR";
                float side = left ? -1f : 1f;
                if (!tail)
                {
                    if (left) state.gearL = gear;
                    else state.gearR = gear;
                }
                var parent = root.GetComponent<AeroPart>();
                // The bearing is the leg's pivot at the airframe. The native code breaks a wheel when the hinge leans more
                // than ten degrees from it, so the hinge stays square on the bearing.
                var bearing = new GameObject(key+"_Bearing").transform;
                bearing.SetParent(parent.transform,false);
                bearing.SetPositionAndRotation(World(tail ? Dims.TailPivot : Dims.Mirror(Dims.MainPivot,side)),root.rotation);
                hinge.SetParent(bearing,true);
                hinge.localPosition = Vector3.zero;
                hinge.localRotation = Quaternion.identity;
                Fields.Set(gear,"attachedPart",parent);
                Fields.Set(gear,"extendedDrag",BodyDrag+MainGearDrag);

                // Align the contact point, unsprung hub and rendered tyre on the
                // same axis. The donor wheel centre sat 168 mm outside its hub.
                var axle = tail ? Dims.WheelN : left ? Dims.WheelL : Dims.WheelR;
                var extended = World(axle-Vector3.up*Compression(key));
                var wheel = Fields.Get<Transform[]>(gear,"wheels")[0];
                var hub = Fields.Get<GameObject>(gear,"unsprung").transform;
                gear.transform.rotation = root.rotation;
                gear.transform.position += extended - hub.position;
                hub.localRotation = Quaternion.identity;
                wheel.localPosition = Vector3.zero;
                wheel.localRotation = Quaternion.identity;
                float radius = tail ? Dims.WheelRadiusN : Dims.WheelRadiusL, travel = .26f;
                Fields.Set(gear,"wheelRadius",radius);
                Fields.Set(gear,"suspensionTravel",travel);
                Fields.Set(gear,"springRate",tail ? 670000f : 295000f);
                Fields.Set(gear,"dampingRate",tail ? 62000f : 27000f);
                Fields.Set(gear,"maxCompression",travel-.04f);
                Fields.Set(gear,"mass",tail ? 80f : 55f);
                var bump = Fields.Get<GameObject>(gear,"bumpStop").transform;
                bump.SetPositionAndRotation(extended + root.up*(travel-radius),root.rotation);
                Fields.Set(gear,"castPoint",bump);
                // FixedGear keeps the native folding code from running. These values make it harmless as well.
                // The aircraft waits degrees / speed + 1 seconds before a switch of the gear key is complete.
                Fields.Set(gear,"foldDegrees",1.2f);
                Fields.Set(gear,"foldSpeed",1f);
                Fields.Set(gear,"foldVolume",0f);
                Fields.Set(gear,"latchVolume",0f);
                Fields.Set(gear,"hingeFoldMotion",Vector3.zero);
                Fields.Set(gear,"strutRotation",0f);
                Fields.Get<System.Collections.IList>(gear,"gearDoors").Clear();
                Fields.Set(gear,"movingParts",Array.CreateInstance(Fields.Get<Array>(gear,"movingParts").GetType().GetElementType(),0));
                anchors.Add(key,hinge);
                wheels.Add(key,wheel);
            }
            if (!state.gearL || !state.gearR || wheels.Count != 3) throw new InvalidOperationException("Unexpected Chicane landing gear");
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
                // The rear seat is the pilot's and the player's, the front seat is the gunner's.
                pilot.transform.position += World(rear ? Dims.PilotEye : Dims.CrewEye) - eye.position;
                // Crew meshes are not part of the generated airframe. Keep the native
                // pilot and camera logic active, cull only the tiny distant renderers.
                var crew = pilot.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh && r.name == "renderer_pilot").Cast<Renderer>().ToArray();
                if (crew.Length > 0)
                {
                    var node = new GameObject("AH1Z_Crew_LOD");
                    node.transform.SetParent(pilot.transform,false);
                    var lod = node.AddComponent<LODGroup>();
                    lod.SetLODs(new[] { new LOD(.042f,crew) });
                    lod.localReferencePoint = Vector3.zero;
                    lod.size = Dims.LodSize;
                }
            }
        }

        // Target camera, landing camera and decoy launchers. The laser designator uses the nose part itself (PlaceParts).
        void ConfigureSensors()
        {
            var camera = parts["nose"].GetComponentInChildren<TargetCam>(true);
            // Awake subscribes to OnStartClient even while this behaviour is disabled.
            // Its Update would destroy it before a late local pilot can take control.
            // SetTargetCam and the landing callback enable it when needed.
            camera.enabled = false;
            void Aim(string field, Vector3 point, Quaternion direction, Transform owner)
            {
                var mount = Fields.Get<Transform>(camera, field);
                if (!mount) return;
                mount.SetParent(owner, true);
                mount.SetPositionAndRotation(World(point), root.rotation * direction);
            }
            // The native code resets the first two mounts to straight ahead and straight back of the nose.
            var nose = parts["nose"].transform;
            Aim("camMountForward", Stations.AimForward, Quaternion.identity, nose);
            Aim("camMountRear", Stations.AimRear, Quaternion.LookRotation(Vector3.back), nose);
            // The belly camera clears the aft cross tube.
            Aim("camMountLanding", Stations.AimDown, Quaternion.Euler(10f, 0f, 0f), nose);

            foreach (var ejector in aircraft.GetComponentsInChildren<FlareEjector>(true))
                foreach (var point in Fields.Get<System.Collections.IEnumerable>(ejector, "ejectionPoints"))
                {
                    var t = Fields.Get<Transform>(point, "transform");
                    float side = t.name.EndsWith("L", StringComparison.Ordinal) ? -1f : 1f;
                    string tip = side < 0f ? "wingtip_L" : "wingtip_R";          // the launchers sit in the station bodies on the wing tips
                    t.SetParent(parts[tip].transform, true);
                    t.SetPositionAndRotation(World(Dims.Mirror(Stations.Decoy, side)),
                        root.rotation * Quaternion.LookRotation(new Vector3(side, -.42f, -.30f)));
                    Fields.Set(point, "part", (AeroPart)parts[tip]);
                }
        }

        /// <summary>
        /// Five groups: chin gun, inner pair, separate outer pylons and paired tip rails. Indices 0 through 6 are gun,
        /// inner left, inner right, outer left, outer right, tip left, tip right. A store hangs from the bottom of the drawn rack.
        /// </summary>
        void ConfigureStations()
        {
            var source = aircraft.weaponManager.hardpointSets;
            if (source.Length != 5) throw new InvalidOperationException("Unexpected Chicane menu structure");
            var slots = StockGroups.Select(i => source[i]).ToArray();
            var names = new[] { "Chin Turret", "Inner Pylons", "Left Outer Pylon", "Right Outer Pylon" };
            int index = 0;
            for (int group=0; group<slots.Length; group++)
            {
                var slot = slots[group];
                slot.name = names[group];
                slot.SymmetryWithPrev = group == 3;
                slot.SymmetryName = group >= 2 ? "Outer Pylons" : "";
                // A null list here breaks the weapon menu.
                slot.precludingHardpointSets = new List<byte>();
                foreach (var point in slot.hardpoints)
                {
                    point.HardpointIndex = index++;
                    if (group == 0) continue;
                    float side = point.part.name.EndsWith("_L", StringComparison.Ordinal) ? -1f : 1f;
                    point.part = parts[(group == 1 ? "wing_" : "wingtip_") + (side < 0 ? "L" : "R")];
                    point.transform.SetParent(point.part.transform,true);
                    point.transform.SetPositionAndRotation(
                        World(Dims.Mirror(group == 1 ? Dims.PylonInner : Dims.PylonOuter,side)),root.rotation);
                }
            }
            if (index != 5) throw new InvalidOperationException("Unexpected Chicane pylon count");
            // One light launcher on each wing tip, for a single heat seeker. Its adapter is only there with a store.
            var tips = new HardpointSet
            {
                name = "Wingtip Launchers", SymmetryName = "", precludingHardpointSets = new List<byte>(),
                weaponOptions = new List<WeaponMount> { null }, hardpoints = new List<Hardpoint>()
            };
            var rails = HarmonyLib.AccessTools.Field(typeof(Hardpoint), "pylonOptions");
            foreach (var side in new[] { -1f, 1f })
            {
                var part = parts[side < 0 ? "wingtip_L" : "wingtip_R"];
                var station = new GameObject(TipRails.StationName + (side < 0 ? "L" : "R")).transform;
                station.gameObject.layer = part.gameObject.layer;
                station.SetParent(part.transform, false);
                station.SetPositionAndRotation(World(Dims.Mirror(Dims.PylonTip, side)), root.rotation);
                var rail = new GameObject(TipRails.RailName).transform;
                rail.SetParent(station, false);
                rail.gameObject.SetActive(false);
                anchors[side < 0 ? "TipRailL" : "TipRailR"] = rail;
                var point = new Hardpoint
                {
                    transform = station, part = part, HardpointIndex = index++, bayDoors = Array.Empty<BayDoor>(),
                    BuiltInWeapons = Array.Empty<Weapon>(), BuiltInTurrets = Array.Empty<Turret>()
                };
                rails.SetValue(point, Array.CreateInstance(rails.FieldType.GetElementType(), 0));
                tips.hardpoints.Add(point);
            }
            aircraft.weaponManager.hardpointSets = slots.Append(tips).ToArray();
            ConfigureGun();
        }

        // Box and ring follow the traverse (owner Chin, motion Fixed), receiver and barrel follow the elevation (motion Gun).
        // Only the three-barrel cluster spins. Native Gun drives rotation and recoil at each shot.
        void ConfigureGun()
        {
            var turret = parts["turretMount"].GetComponentInChildren<Turret>(true);
            var weapon = parts["turretMount"].GetComponentInChildren<Gun>(true);
            var muzzle = Fields.Get<Transform[]>(weapon, "muzzles")[0];
            var trunnion = new GameObject("AH1Z_GunTrunnion").transform;
            trunnion.SetParent(turret.transform, false);
            Vector3 axis = World(Stations.GunTrunnion), mouth = World(Dims.Muzzle);
            trunnion.SetPositionAndRotation(axis, Quaternion.LookRotation(mouth - axis, root.up));
            // The gun part itself slides on recoil about its parent's origin.
            weapon.transform.SetParent(trunnion, false);
            weapon.transform.localPosition = Vector3.zero;
            weapon.transform.localRotation = Quaternion.identity;
            muzzle.SetPositionAndRotation(mouth, trunnion.rotation);
            Fields.Set(turret, "elevationTransform", trunnion);
            Fields.Set(turret, "traverseRange", 100f);
            Fields.Set(turret, "maxElevation", 18f);
            Fields.Set(turret, "minElevation", -18f);
            var forward = new FiringCone();
            Fields.Set(forward, "transform", parts["turretMount"].transform);
            Fields.Set(forward, "coneAngle", 100f);
            Fields.Set(turret, "firingCones", new[] { forward });
            Fields.Set(weapon, "magazineCapacity", StoreCatalog.GunRounds);
            Fields.Set(weapon, "recoilTravel", .008f);
            Fields.Set(weapon, "recoilRate", 45f);
            Fields.Set(weapon, "recoilReturnRate", 22f);
            anchors["Chin"] = turret.transform;
            receiver = weapon.transform;
            barrel = Fields.Get<Transform>(weapon, "spinTransform");
            barrel.SetParent(receiver, false);
            barrel.localPosition = Vector3.zero;
            barrel.localRotation = Quaternion.identity;
            var limit = turret.gameObject.AddComponent<GunClearance>();
            limit.owner = aircraft;
            limit.sight = turret;
        }

        // Lifting and drag areas in square metres. Every part is listed, a missing row would keep a Chicane value.
        void ConfigureAerodynamics()
        {
            var table = new Dictionary<string,(float wing, float drag)>
            {
                ["cockpit_R"] = (0f,.05f), ["cockpit_F"] = (0f,.06f), ["canopyframe"] = (.80f,.03f), ["nose"] = (0f,.20f),
                ["turretMount"] = (0f,.06f), ["shoulder"] = (0f,.06f), ["rotorhub"] = (0f,.56f), ["engine"] = (0f,.06f),
                ["intake"] = (0f,.03f), ["exhaust"] = (0f,.04f), ["weaponbay"] = (0f,.05f), ["wing"] = (1.30f,.05f),
                ["wingtip"] = (.57f,.03f), ["tail_F"] = (1.10f,.04f), ["tail_R"] = (0f,AftBoomDrag+TailGearDrag),
                ["tailfin"] = (.99f,.04f), ["tailrotor"] = (0f,.10f), ["elevator"] = (.88f,.03f)
            };
            foreach (var pair in parts)
            {
                var part = (AeroPart)pair.Value;
                (float wing, float drag) row = (1.80f,BodyDrag+MainGearDrag);
                if (part.transform != root && !table.TryGetValue(pair.Key,out row))
                    row = table[pair.Key.Substring(0,pair.Key.Length-2)];
                part.SetWingArea(row.wing);
                part.dragArea = row.drag;
            }
        }

        void ConfigureDamagePhysics()
        {
            var body = root.GetComponent<AeroPart>();
            // Break effects by size, the rest of the part graph comes from JointTable.
            var small = Fields.Get<GameObject[]>(parts["engine_L"], "disintegrationEffects");
            var medium = Fields.Get<GameObject[]>(parts["tail_F"], "disintegrationEffects");
            foreach (var part in parts.Values)
                Fields.Set(part,"disintegrationEffects",part.mass >= 250f ? medium : small);

            foreach (var side in new[] { "L", "R" })
            {
                var engine = parts["engine_"+side].GetComponent<TurbineEngine>();
                Fields.Set(engine,"maxPower",1343000f);
                Fields.Set(engine,"maxFuelConsumption",.095f);
                float sign = side == "L" ? -1f : 1f;
                var outlet = World(Dims.Mirror(Stations.Outlet,sign));
                var jet = root.rotation * Quaternion.LookRotation(Dims.Mirror(Stations.OutletAim,sign));
                var failure = Fields.Get<Transform>(engine,"failureTransform");
                if (failure) failure.position = engine.transform.position;
                var heat = Fields.Get<Transform>(engine,"IRSourceTransform");
                if (heat) heat.position = outlet;
                foreach (var haze in Fields.Get<ParticleSystem[]>(engine,"heatHazeParticles") ?? Array.Empty<ParticleSystem>())
                    if (haze) haze.transform.SetPositionAndRotation(outlet,jet);
            }
            // Independent fuel cells. Native RecalcFuelCapacity sums these on spawn.
            foreach (var tank in aircraft.GetComponentsInChildren<FuelTank>(true))
            {
                var carrier = tank.GetComponent<UnitPart>();
                Fields.Set(tank,"part",carrier);
                float kg = carrier == body ? Dims.Fuel_root : Dims.Fuel_weaponbay;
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
            var systems = aircraft.gameObject.AddComponent<AH1ZDamageSystems>();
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

