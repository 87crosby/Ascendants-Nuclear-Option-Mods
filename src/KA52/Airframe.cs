using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Ka52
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

    [DefaultExecutionOrder(1000)]
    public sealed class CoaxialInflow : MonoBehaviour
    {
        public RotorShaft shaft;
        void Start()
        {
            // RotorShaft computes induced flow from its individual thrust and disk area.
            // Both shafts work over the same disk, so each accounts for half of this area.
            float area = Fields.Get<float>(shaft, "rotorDiskArea");
            Fields.Set(shaft, "rotorDiskArea", .5f * area);
        }
    }

    internal sealed class Airframe
    {
        internal const float RootHeight = 2.05f;
        readonly Aircraft aircraft;
        readonly Transform root;
        readonly Dictionary<string, Transform> anchors = new Dictionary<string, Transform>();
        readonly Dictionary<string, Transform> wheels = new Dictionary<string, Transform>();
        readonly Dictionary<string, Transform[]> segments = new Dictionary<string, Transform[]>();
        readonly Dictionary<string, UnitPart> parts;

        internal Airframe(Aircraft aircraft)
        {
            this.aircraft = aircraft;
            root = aircraft.transform;
            parts = aircraft.GetComponentsInChildren<UnitPart>(true).ToDictionary(p => p.name);
        }

        internal static Vector3 Local(Vector3 art) => art - RootHeight * Vector3.up;
        internal Vector3 World(Vector3 art) => root.TransformPoint(Local(art));

        internal Transform Owner(string owner, string name)
        {
            if (wheels.TryGetValue(owner, out var wheel) && name.IndexOf("wheel", StringComparison.OrdinalIgnoreCase) >= 0)
                return wheel;
            if (!anchors.TryGetValue(owner, out var anchor))
                throw new InvalidOperationException("Unknown mesh owner " + owner);
            return anchor;
        }

        // Native damage and fire overlap queries call TryGetComponent<IDamageable>() directly
        // on the collider's GameObject, so every convex hull must live on its UnitPart.
        internal Transform ColliderOwner(string owner)
        {
            if (owner == "Cannon2A42") return parts["turretMount"].transform;
            return Owner(owner, "Fixed");
        }

        internal Transform[] BladeSegments(string owner) => segments.TryGetValue(owner, out var s) ? s : null;

        internal static void ConfigureStatusDisplay(AircraftParameters parameters, GameObject holder)
        {
            if (!parameters || !parameters.StatusDisplay) return;
            var clone = Object.Instantiate(parameters.StatusDisplay, holder.transform, false);
            clone.name = "StatusDisplay_KA52";
            // Align HUD damage silhouette segment names 1:1 with the active Ka-52 UnitPart names.
            var renames = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["AttackHelo1"] = "KA52",
                ["shoulder_L"] = "weaponbay_L",
                ["shoulder_R"] = "weaponbay_R",
                ["tailrotor"] = "tailfin",
            };
            foreach (var tf in clone.GetComponentsInChildren<Transform>(true))
                if (renames.TryGetValue(tf.name, out var next))
                    tf.name = next;
            parameters.StatusDisplay = clone;
        }

        internal void Build(Encyclopedia encyclopedia)
        {
            // Clear only cloned donor skins. Particle renderers, crew, and colliders retain
            // their own resources. forceRenderingOff alone is not serialized into a spawned copy.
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

            // 1) Align all active native UnitParts to exact Ka-52 3D part centers & parent hierarchy
            //    BEFORE mounting rotors, gear, crew, lights, weapons, and 3D meshes.
            ConfigureDamageHierarchy();

            anchors["Body"] = root;
            foreach (var pair in new[]
            {
                ("Cabin", "cockpit_R"),
                ("Canopy", "canopyframe"),
                ("NoseBay", "cockpit_F"),
                ("Nose", "nose"),
                ("FuelBayL", "weaponbay_L"),
                ("FuelBayR", "weaponbay_R"),
                ("EngineL", "engine_L"),
                ("EngineR", "engine_R"),
                ("IntakeL", "intake_L"),
                ("IntakeR", "intake_R"),
                ("ExhaustL", "exhaust_L"),
                ("ExhaustR", "exhaust_R"),
                ("RotorMast", "rotorhub"),
                ("WingL", "wing_L"),
                ("WingR", "wing_R"),
                ("WingLTip", "wingtip_L"),
                ("WingRTip", "wingtip_R"),
                ("Tail", "tail_F"),
                ("TailAft", "tail_R"),
                ("Fin", "tailfin"),
                ("StabilizerL", "elevator_L"),
                ("StabilizerR", "elevator_R"),
            })
                anchors[pair.Item1] = parts[pair.Item2].transform;

            ConfigureRotors();
            ConfigureGear();
            ConfigureCrew();
            ConfigureLights();
            ConfigureWeapons(encyclopedia);
            ConfigureDamagePhysics();

            var art = new Model(this, aircraft);
            art.Attach();
            AnalogInstruments.Install(this, aircraft);
            RotorExposure.AddTo(aircraft, art.Glass);
            art.BindColliders();
        }

        void PlacePart(string name, Transform parent, Vector3 artPos, bool preserveWorldRotation = true)
        {
            var tf = parts[name].transform;
            var savedRot = tf.rotation;
            tf.SetParent(parent, true);
            tf.position = World(artPos);
            tf.rotation = preserveWorldRotation ? savedRot : root.rotation;
        }

        void ConfigureDamageHierarchy()
        {
            // Evacuate active children off donor phantom parts (shoulder_L/R, tailrotor, weaponbay_L/R)
            // while leaving landing gear hinges on tailrotor/shoulder_L/R until ConfigureGear() rehomes them.
            // Keep top-down parent -> child order so moving parents never drags repositioned children.
            PlacePart("cockpit_R", root, new Vector3(0f, 1.60f, 2.25f), false);
            PlacePart("canopyframe", parts["cockpit_R"].transform, new Vector3(0f, 2.38f, 2.45f), false);
            PlacePart("cockpit_F", parts["cockpit_R"].transform, new Vector3(0f, 1.60f, 3.75f), false);
            PlacePart("nose", parts["cockpit_F"].transform, new Vector3(0f, 1.56f, 4.55f), false);

            PlacePart("weaponbay_L", root, new Vector3(-0.90f, 1.48f, -0.45f), false);
            PlacePart("weaponbay_R", root, new Vector3( 0.90f, 1.48f, -0.45f), false);

            PlacePart("engine_L", root, new Vector3(-0.92f, 2.46f, -0.35f), false);
            PlacePart("intake_L", parts["engine_L"].transform, new Vector3(-0.92f, 2.48f, 1.08f), false);
            PlacePart("exhaust_L", parts["engine_L"].transform, new Vector3(-1.16f, 2.44f, -1.55f), false);

            PlacePart("engine_R", root, new Vector3( 0.92f, 2.46f, -0.35f), false);
            PlacePart("intake_R", parts["engine_R"].transform, new Vector3( 0.92f, 2.48f, 1.08f), false);
            PlacePart("exhaust_R", parts["engine_R"].transform, new Vector3( 1.16f, 2.44f, -1.55f), false);

            PlacePart("rotorhub", root, new Vector3(0f, 4.05f, 0.00f), true);

            // Stub wings attach directly to Body carry-through box (never phantom weaponbay/shoulder!)
            PlacePart("wing_L", root, new Vector3(-1.85f, 2.04f, -0.55f), true);
            PlacePart("wingtip_L", parts["wing_L"].transform, new Vector3(-3.25f, 1.98f, -0.72f), true);
            PlacePart("wing_R", root, new Vector3( 1.85f, 2.04f, -0.55f), true);
            PlacePart("wingtip_R", parts["wing_R"].transform, new Vector3( 3.25f, 1.98f, -0.72f), true);

            // Real Ka-52 empennage tree: Tail (tail_F) -> TailAft (tail_R) -> { Fin (tailfin), StabilizerL/R (elevator_L/R) }
            // Horizontal stabilizers mount forward on TailAft — losing Fin NEVER detaches them!
            PlacePart("tail_F", root, new Vector3(0f, 1.85f, -4.10f), true);
            PlacePart("tail_R", parts["tail_F"].transform, new Vector3(0f, 1.92f, -6.65f), true);
            PlacePart("tailfin", parts["tail_R"].transform, new Vector3(0f, 2.95f, -7.65f), true);
            PlacePart("elevator_L", parts["tail_R"].transform, new Vector3(-0.90f, 2.29f, -5.58f), true);
            PlacePart("elevator_R", parts["tail_R"].transform, new Vector3( 0.90f, 2.29f, -5.58f), true);
        }

        void ConfigureDamagePhysics()
        {
            var rootPart = root.GetComponent<AeroPart>();
            AudioClip metalTear = null;
            var tailJoints = ((AeroPart)parts["tail_F"]).Joints;
            if (tailJoints != null && tailJoints.Length > 0) metalTear = tailJoints[0].breakSound;

            // Harvest native Nuclear Option fragment/debris prefabs directly from donor parts
            GameObject[] smallFrags = Fields.Get<GameObject[]>(parts["engine_L"], "disintegrationEffects") ?? Array.Empty<GameObject>();
            GameObject[] medFrags = Fields.Get<GameObject[]>(parts["tail_F"], "disintegrationEffects") ?? smallFrags;

            PartJoint MakeJoint(UnitPart target, float force, UnitPart tensor = null) => new PartJoint
            {
                connectedPart = target,
                tensor = tensor,
                solverIterations = 6,
                breakForce = force,
                breakTorque = force,
                anchor = null,
                breakSound = metalTear,
            };

            void Tune(string partName, float mass, float pArmor, float bArmor, float pTol, float bTol,
                      float structThr, float streamlining, PartJoint[] joints, GameObject[] frags = null,
                      float? wingAreaOverride = null, float? dragAreaOverride = null,
                      float fireArmor = 0f, float fireTol = 1.5f)
            {
                var ap = (AeroPart)parts[partName];
                ap.mass = mass;
                Fields.Set(ap, "baseMass", 0f);
                Fields.Set(ap, "structuralThreshold", structThr);
                Fields.Set(ap, "streamlining", streamlining);
                Fields.Set(ap, "armorProperties", new ArmorProperties
                {
                    pierceArmor = pArmor,
                    blastArmor = bArmor,
                    fireArmor = fireArmor,
                    pierceTolerance = pTol,
                    blastTolerance = bTol,
                    fireTolerance = fireTol,
                    overpressureLimit = 10f,
                });
                if (joints != null) ap.Joints = joints;
                if (frags != null && frags.Length > 0) Fields.Set(ap, "disintegrationEffects", frags);
                if (wingAreaOverride.HasValue) ap.SetWingArea(wingAreaOverride.Value);
                if (dragAreaOverride.HasValue) ap.dragArea = dragAreaOverride.Value;
            }

            // 1) Center fuselage root (armored fuel/transmission core with engine firewall)
            Tune(rootPart.name, 2537f, 75f, 80f, 6.0f, 6.0f, 0f, 0f, Array.Empty<PartJoint>(),
                fireArmor: 2.5f, fireTol: 4.5f);

            // 2) Side-by-side titanium armored cockpit tub (toughest zone on Ka-52 + sealed engine firewall!)
            Tune("cockpit_R", 790f, 145f, 135f, 6.0f, 9.0f, -80f, 0.8f,
                new[] { MakeJoint(rootPart, 220000f) }, medFrags,
                fireArmor: 5.0f, fireTol: 7.0f);

            // 3) Armored flat windshield + gull-wing crew doors + skylight canopy
            Tune("canopyframe", 95f, 75f, 110f, 10.0f, 14.0f, -25f, 1.4f,
                new[] { MakeJoint(parts["cockpit_R"], 60000f) }, smallFrags,
                fireArmor: 3.5f, fireTol: 5.0f);

            // 4) Forward avionics collar + nose gear bay + Arbalet-52 radar mount
            Tune("cockpit_F", 310f, 85f, 90f, 5.5f, 7.0f, -60f, 1.2f,
                new[] { MakeJoint(parts["cockpit_R"], 95000f), MakeJoint(rootPart, 50000f, parts["cockpit_R"]) }, medFrags,
                fireArmor: 3.0f, fireTol: 5.0f);

            // 5) Dielectric composite Arbalet-52 radome cone + GOES-451 chin turret
            Tune("nose", 115f, 35f, 45f, 4.5f, 5.0f, -25f, 2.2f,
                new[] { MakeJoint(parts["cockpit_F"], 70000f) }, smallFrags);

            // 6) Starboard 2A42 30mm autocannon (FIXED: joined directly to Body, not cockpit_F!)
            Tune("turretMount", 140f, 55f, 75f, 5.0f, 5.5f, -30f, 0.25f,
                new[] { MakeJoint(rootPart, 85000f) }, smallFrags);

            // 7) Port & starboard mid-fuselage armored fuel/30mm-ammo bay fairings (FIXED donor weaponbay_R bug!)
            Tune("weaponbay_L", 450f, 65f, 80f, 5.5f, 7.0f, -35f, 0.85f,
                new[] { MakeJoint(rootPart, 65000f) }, smallFrags);
            Tune("weaponbay_R", 270f, 65f, 80f, 5.5f, 7.0f, -35f, 0.85f,
                new[] { MakeJoint(rootPart, 65000f) }, smallFrags);

            // 8) Twin VK-2500 turboshaft nacelles + PZU intakes + aft exhaust shrouds
            foreach (var side in new[] { "L", "R" })
            {
                var eng = parts["engine_" + side];
                Tune("engine_" + side, 385f, 95f, 85f, 5.5f, 8.0f, -45f, 0.9f,
                    new[] { MakeJoint(rootPart, 55000f) }, smallFrags);
                Tune("intake_" + side, 75f, 45f, 65f, 4.5f, 5.5f, -20f, 1.2f,
                    new[] { MakeJoint(eng, 32000f), MakeJoint(rootPart, 18000f, eng) }, smallFrags);
                Tune("exhaust_" + side, 105f, 45f, 65f, 4.5f, 5.5f, -20f, 0.9f,
                    new[] { MakeJoint(eng, 32000f) }, smallFrags);
            }

            // 9) Exposed coaxial rotor mast & swashplate column (joined directly to Body!)
            Tune("rotorhub", 580f, 85f, 95f, 10.0f, 10.0f, -30f, 0.5f,
                new[] { MakeJoint(rootPart, 280000f) }, medFrags);

            // 10) Stub wings & outer wingtips with UV-26 EW pods (joined directly to Body!)
            foreach (var side in new[] { "L", "R" })
            {
                var wing = parts["wing_" + side];
                Tune("wing_" + side, 200f, 45f, 75f, 8.0f, 7.0f, -35f, 0.4f,
                    new[] { MakeJoint(rootPart, 55000f) }, smallFrags);
                Tune("wingtip_" + side, 55f, 30f, 55f, 4.5f, 5.0f, -25f, 0.25f,
                    new[] { MakeJoint(wing, 24000f) }, smallFrags);
            }

            // 11) Tail boom & coaxial empennage (Fin and StabilizerL/R independently anchored on TailAft!)
            var tailF = parts["tail_F"];
            var tailR = parts["tail_R"];
            Tune("tail_F", 270f, 50f, 75f, 12.0f, 7.5f, -40f, 0.8f,
                new[] { MakeJoint(rootPart, 95000f) }, medFrags);
            Tune("tail_R", 175f, 45f, 70f, 11.0f, 7.0f, -35f, 0.6f,
                new[] { MakeJoint(tailF, 55000f), MakeJoint(rootPart, 25000f, tailF) }, medFrags);
            // Vertical fin absorbs retired tailrotor's 0.7 wingArea -> 1.35 total for crisp directional stability
            Tune("tailfin", 90f, 28f, 55f, 4.5f, 4.5f, -20f, 0.2f,
                new[] { MakeJoint(tailR, 32000f) }, smallFrags, wingAreaOverride: 1.35f);
            Tune("elevator_L", 40f, 28f, 55f, 4.5f, 4.5f, -20f, 0.15f,
                new[] { MakeJoint(tailR, 22000f) }, smallFrags);
            Tune("elevator_R", 40f, 28f, 55f, 4.5f, 4.5f, -20f, 0.15f,
                new[] { MakeJoint(tailR, 22000f) }, smallFrags);

            // 12) Retire obsolete donor phantom parts (shoulder_L/R, tailrotor) safely onto root
            foreach (var ghostName in new[] { "shoulder_L", "shoulder_R", "tailrotor" })
            {
                var ghost = (AeroPart)parts[ghostName];
                ghost.transform.SetParent(root, false);
                ghost.transform.localPosition = Vector3.zero;
                ghost.transform.localRotation = Quaternion.identity;
                ghost.mass = 1f;
                Fields.Set(ghost, "baseMass", 0f);
                ghost.SetWingArea(0f);
                ghost.dragArea = 0f;
                Fields.Set(ghost, "streamlining", 0f);
                Fields.Set(ghost, "structuralThreshold", -99999f);
                Fields.Set(ghost, "armorProperties", new ArmorProperties
                {
                    pierceArmor = 99999f,
                    blastArmor = 99999f,
                    fireArmor = 99999f,
                    pierceTolerance = 99999f,
                    blastTolerance = 99999f,
                    fireTolerance = 99999f,
                    overpressureLimit = 99999f,
                });
                ghost.Joints = new[] { MakeJoint(rootPart, 1e9f) };
                Fields.Set(ghost, "disintegrationEffects", Array.Empty<GameObject>());
            }

            // 13) Reposition TurbineEngine fire FX, IR heat sources & HeatBlur right onto Ka-52 nacelles/exhausts!
            TurbineEngine engL = null, engR = null;
            foreach (var te in aircraft.GetComponentsInChildren<TurbineEngine>(true))
            {
                bool left = te.gameObject.name == "engine_L";
                float s = left ? -1f : 1f;
                if (left) engL = te; else engR = te;
                Fields.Set(te, "criticalDamageThreshold", 35f);

                var failTf = Fields.Get<Transform>(te, "failureTransform");
                if (failTf)
                {
                    failTf.SetParent(te.transform, false);
                    failTf.position = World(new Vector3(s * 0.94f, 2.46f, -0.45f));
                    failTf.rotation = root.rotation;
                }
                var irTf = Fields.Get<Transform>(te, "IRSourceTransform");
                if (irTf)
                {
                    irTf.SetParent(te.transform, false);
                    irTf.position = World(new Vector3(s * 1.24f, 2.44f, -1.32f));
                    irTf.rotation = root.rotation * Quaternion.LookRotation(new Vector3(s * 0.72f, 0.08f, -0.68f));
                }
                var hazes = Fields.Get<ParticleSystem[]>(te, "heatHazeParticles");
                if (hazes != null)
                {
                    foreach (var ps in hazes)
                    {
                        if (!ps) continue;
                        ps.transform.SetParent(te.transform, false);
                        ps.transform.position = World(new Vector3(s * 1.26f, 2.44f, -1.34f));
                        ps.transform.rotation = root.rotation * Quaternion.LookRotation(new Vector3(s * 0.72f, 0.08f, -0.68f));
                    }
                }
            }

            // 14) Tune all three armored FuelTanks (center + port/starboard flank bays)
            foreach (var tank in aircraft.GetComponentsInChildren<FuelTank>(true))
            {
                Fields.Set(tank, "leakThreshold", 62f);
                Fields.Set(tank, "ignitionPierceMin", 35f);
                Fields.Set(tank, "ignitionBlastMin", 4f);
            }

            // 15) Rebind FlareEjector points to wingtip_L / wingtip_R so wingtip loss disables that side's UV-26!
            var flare = aircraft.GetComponentInChildren<FlareEjector>(true);
            if (flare)
            {
                var pts = Fields.Get<FlareEjector.EjectionPoint[]>(flare, "ejectionPoints");
                if (pts != null)
                {
                    foreach (var ep in pts)
                    {
                        if (ep == null || !ep.transform) continue;
                        if (ep.transform.name.EndsWith("L", StringComparison.Ordinal)) ep.part = parts["wingtip_L"];
                        else if (ep.transform.name.EndsWith("R", StringComparison.Ordinal)) ep.part = parts["wingtip_R"];
                    }
                }
            }

            // 16) Rebind TargetDetector scanner onto GOES-451 chin turret on Nose!
            var detector = aircraft.GetComponentInChildren<TargetDetector>(true);
            if (detector)
            {
                var eoScan = new GameObject("KA52_GOES451_Scanner").transform;
                eoScan.SetParent(parts["nose"].transform, false);
                eoScan.position = World(new Vector3(0f, 0.75f, 4.33f));
                eoScan.rotation = root.rotation;
                Fields.Set(detector, "scanner", eoScan);
            }

            // 17) Clean donor Canopy refs (ejection stays native on canopyframe; PartDamageVisual drives Ka-52 cracked glass!)
            var canopy = parts["canopyframe"].GetComponent<Canopy>();
            if (canopy)
            {
                canopy.attachedPart = (AeroPart)parts["canopyframe"];
                canopy.ejectionTransform = parts["canopyframe"].transform;
                Fields.Set(canopy, "glassRenderers", Array.Empty<Renderer>());
                var hingeField = Fields.Get<Array>(canopy, "canopyHinges");
                if (hingeField != null)
                    Fields.Set(canopy, "canopyHinges", Array.CreateInstance(hingeField.GetType().GetElementType(), 0));
            }

            // 18) Install Ka-52 coupled damage-to-systems controller on the prefab
            var sys = aircraft.gameObject.AddComponent<Ka52DamageSystems>();
            sys.aircraft = aircraft;
            sys.bodyPart = rootPart;
            sys.cabinPart = parts["cockpit_R"];
            sys.canopyPart = parts["canopyframe"];
            sys.noseBayPart = parts["cockpit_F"];
            sys.nosePart = parts["nose"];
            sys.cannonPart = parts["turretMount"];
            sys.fuelBayL = parts["weaponbay_L"];
            sys.fuelBayR = parts["weaponbay_R"];
            sys.enginePartL = parts["engine_L"];
            sys.enginePartR = parts["engine_R"];
            sys.intakeL = parts["intake_L"];
            sys.intakeR = parts["intake_R"];
            sys.exhaustL = parts["exhaust_L"];
            sys.exhaustR = parts["exhaust_R"];
            sys.rotorMastPart = parts["rotorhub"];
            sys.wingL = parts["wing_L"];
            sys.wingR = parts["wing_R"];
            sys.wingTipL = parts["wingtip_L"];
            sys.wingTipR = parts["wingtip_R"];
            sys.tailF = parts["tail_F"];
            sys.tailR = parts["tail_R"];
            sys.tailFin = parts["tailfin"];
            sys.stabL = parts["elevator_L"];
            sys.stabR = parts["elevator_R"];
            sys.engineL = engL;
            sys.engineR = engR;
            sys.shafts = aircraft.GetComponentsInChildren<RotorShaft>(true);
            sys.targetDetector = detector;
            sys.flareEjector = flare;
        }

        void ConfigureWeapons(Encyclopedia encyclopedia)
        {
            var mountMap = new Dictionary<string, WeaponMount>(StringComparer.Ordinal);
            if (encyclopedia != null && encyclopedia.weaponMounts != null)
                foreach (var m in encyclopedia.weaponMounts)
                    if (m && !string.IsNullOrEmpty(m.jsonKey) && !mountMap.ContainsKey(m.jsonKey))
                        mountMap[m.jsonKey] = m;

            List<WeaponMount> Options(params string[] keys)
            {
                var list = new List<WeaponMount> { null };
                foreach (var k in keys)
                    if (mountMap.TryGetValue(k, out var m)) list.Add(m);
                return list;
            }

            // Starboard NPPU-80 / 2A42 30mm autocannon (reuses donor turret & gun mechanics)
            var turretPart = parts["turretMount"];
            var turret = turretPart.GetComponentInChildren<Turret>(true);
            var gun = turretPart.GetComponentInChildren<Gun>(true);
            turretPart.transform.SetParent(root, false);
            turretPart.transform.position = World(new Vector3(1.16f, 1.38f, 0.72f));
            turretPart.transform.rotation = root.rotation;
            turret.transform.localPosition = Vector3.zero;
            turret.transform.localRotation = Quaternion.identity;
            gun.transform.localPosition = Vector3.zero;
            gun.transform.localRotation = Quaternion.identity;
            anchors["Cannon2A42"] = gun.transform;

            // Single-barrel 2A42: disable rotary barrel spin while keeping spinTransform non-null
            Fields.Set(gun, "spinRate", 0f);
            Fields.Set(gun, "fireRate", 550f);
            Fields.Set(gun, "pitch", 0.85f);
            Fields.Set(gun, "recoilTravel", 0.045f);
            Fields.Set(gun, "recoilRate", 8f);
            Fields.Set(gun, "recoilReturnRate", 3f);
            var muzzles = Fields.Get<Transform[]>(gun, "muzzles");
            if (muzzles != null && muzzles.Length > 0 && muzzles[0])
            {
                muzzles[0].localPosition = new Vector3(0f, 0f, 2.32f);
                muzzles[0].localRotation = Quaternion.identity;
            }

            Fields.Set(turret, "traverseRange", 10f);
            Fields.Set(turret, "traverseRate", 35f);
            Fields.Set(turret, "minElevation", -37f);
            Fields.Set(turret, "maxElevation", 5f);
            Fields.Set(turret, "elevationRate", 28f);
            Fields.Set(turret, "criticalParts", new[] { turretPart });
            var cones = Fields.Get<Array>(turret, "firingCones");
            if (cones != null && cones.Length > 0)
            {
                var cone = cones.GetValue(0);
                var coneTf = Fields.Get<Transform>(cone, "transform");
                if (coneTf)
                {
                    coneTf.localPosition = Vector3.zero;
                    coneTf.localRotation = Quaternion.Euler(14f, 0f, 0f);
                }
                Fields.Set(cone, "coneAngle", 45f);
                Fields.Set(cone, "exclusion", false);
                var single = Array.CreateInstance(cones.GetType().GetElementType(), 1);
                single.SetValue(cone, 0);
                Fields.Set(turret, "firingCones", single);
            }

            // Reposition donor UV-26 flare ejectors onto the wingtip countermeasure cassettes
            foreach (var side in new[] { -1, 1 })
            {
                var ejector = aircraft.GetComponentsInChildren<Transform>(true)
                    .FirstOrDefault(t => t.name == (side < 0 ? "flareEjectorL" : "flareEjectorR"));
                if (ejector)
                {
                    var tip = parts[side < 0 ? "wingtip_L" : "wingtip_R"].transform;
                    ejector.SetParent(tip, false);
                    ejector.position = World(new Vector3(side * 3.63f, 1.96f, -0.70f));
                    ejector.rotation = root.rotation * Quaternion.LookRotation(new Vector3(side * 0.92f, 0.20f, -0.34f));
                }
            }

            Hardpoint MakePylon(string name, string partKey, Vector3 artPos, int idx)
            {
                var parentPart = parts[partKey];
                var go = new GameObject(name);
                go.transform.SetParent(parentPart.transform, false);
                go.transform.position = World(artPos);
                go.transform.rotation = root.rotation;
                return new Hardpoint
                {
                    transform = go.transform,
                    part = parentPart,
                    bayDoors = Array.Empty<BayDoor>(),
                    BuiltInWeapons = Array.Empty<Weapon>(),
                    BuiltInTurrets = Array.Empty<Turret>(),
                    HardpointIndex = idx,
                };
            }

            var set0 = new HardpointSet
            {
                name = "2A42 30mm Cannon",
                weaponOptions = Options("turret_30mmHE_750"),
                hardpoints = new List<Hardpoint>
                {
                    new Hardpoint
                    {
                        transform = turretPart.transform,
                        part = turretPart,
                        bayDoors = Array.Empty<BayDoor>(),
                        BuiltInWeapons = new Weapon[] { gun },
                        BuiltInTurrets = new[] { turret },
                        HardpointIndex = 0,
                    }
                }
            };

            var set1 = new HardpointSet
            {
                name = "Inner Pylons",
                weaponOptions = Options(
                    "AGM2_6Pod", "AGM1_quad", "AGM_heavyx2", "ATGM1_quad",
                    "RocketPod1_triple", "Rocket2_4Podx3",
                    "bomb_250_single", "bomb_500_single", "Gunpod_25mm_flex"),
                hardpoints = new List<Hardpoint>
                {
                    MakePylon("KA52_pylon_inner_L", "wing_L", new Vector3(-1.90f, 1.66f, -0.58f), 1),
                    MakePylon("KA52_pylon_inner_R", "wing_R", new Vector3( 1.90f, 1.66f, -0.58f), 2),
                }
            };

            var set2 = new HardpointSet
            {
                name = "Mid Pylons",
                weaponOptions = Options(
                    "AGM2_6Pod", "AGM1_quad", "ATGM1_quad",
                    "RocketPod1_single", "Rocket2_4Pod",
                    "IRMS1_double", "IRMS1_triple", "bomb_125_quad"),
                hardpoints = new List<Hardpoint>
                {
                    MakePylon("KA52_pylon_mid_L", "wing_L", new Vector3(-2.60f, 1.64f, -0.68f), 3),
                    MakePylon("KA52_pylon_mid_R", "wing_R", new Vector3( 2.60f, 1.64f, -0.68f), 4),
                }
            };

            var set3 = new HardpointSet
            {
                name = "Outer Pylons",
                weaponOptions = Options(
                    "IRMS1_double", "AAM1_single",
                    "RocketPod1_single", "Rocket2_4Pod",
                    "AGM_scanner1_double_compact", "AGM1_double_compact"),
                hardpoints = new List<Hardpoint>
                {
                    MakePylon("KA52_pylon_outer_L", "wingtip_L", new Vector3(-3.12f, 1.62f, -0.74f), 5),
                    MakePylon("KA52_pylon_outer_R", "wingtip_R", new Vector3( 3.12f, 1.62f, -0.74f), 6),
                }
            };

            aircraft.weaponManager.hardpointSets = new[] { set0, set1, set2, set3 };
        }

        void ConfigureLights()
        {
            var manager = aircraft.GetComponentInChildren<NavLights>(true);
            var rows = Fields.Get<Array>(manager, "navLights");
            var newRows = Array.CreateInstance(rows.GetType().GetElementType(), rows.Length + 1);
            Array.Copy(rows, newRows, rows.Length);
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows.GetValue(i);
                var renderer = Fields.Get<Renderer>(row, "renderer");
                float side = renderer.name.EndsWith("_L") ? -1 : 1;
                if (renderer.name.StartsWith("navlight"))
                    PlaceLight(row, side < 0 ? "WingLTip" : "WingRTip", new Vector3(side * 3.595f, 2.00f, -.22f));
                else if (renderer.name.StartsWith("spotlight"))
                {
                    PlaceLight(row, "NoseBay", new Vector3(side * .712f, 1.35f, 4.146f));
                    foreach (var light in renderer.GetComponentsInChildren<Light>(true))
                        light.transform.rotation = root.rotation * Quaternion.LookRotation(new Vector3(side * .38f, -.22f, .90f));
                }
                else if (renderer.name == "taillight")
                {
                    PlaceLight(row, "StabilizerL", new Vector3(-1.575f, 2.34f, -5.99f));
                    var twin = Object.Instantiate(renderer.gameObject, anchors["StabilizerR"], false);
                    twin.name = "KA52_right_tail_light";
                    var other = Activator.CreateInstance(row.GetType(), true);
                    Fields.Set(other, "renderer", twin.GetComponent<Renderer>());
                    Fields.Set(other, "objects", new[] { twin.transform.GetChild(0).gameObject });
                    Fields.Set(other, "litMaterial", Fields.Get<Material>(row, "litMaterial"));
                    Fields.Set(other, "controlState", Fields.Get<object>(row, "controlState"));
                    PlaceLight(other, "StabilizerR", new Vector3(1.575f, 2.34f, -5.99f));
                    newRows.SetValue(other, rows.Length);
                }
            }
            Fields.Set(manager, "navLights", newRows);
        }

        void PlaceLight(object row, string owner, Vector3 position)
        {
            var lamp = Fields.Get<Renderer>(row, "renderer").transform;
            lamp.SetParent(anchors[owner], true);
            lamp.position = World(position);
            Fields.Set(row, "part", anchors[owner].GetComponent<UnitPart>());
        }

        void ConfigureCrew()
        {
            var cabinPart = parts["cockpit_R"];
            foreach (var pilot in aircraft.pilots)
            {
                // Both side-by-side Ka-52 crew members sit inside the armored Cabin tub (cockpit_R)
                // so detaching the forward avionics NoseBay (cockpit_F) never carries away the copilot.
                if (pilot.transform.parent != cabinPart.transform)
                {
                    pilot.transform.SetParent(cabinPart.transform, true);
                    Fields.Set(pilot, "unitPart", cabinPart);
                }
                var eye = pilot.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "helmetCamPoint");
                if (!eye) continue;
                bool primary = aircraft.cockpitViewPoint.IsChildOf(pilot.transform);
                pilot.transform.position += World(new Vector3(primary ? -.48f : .48f, 2.395014f, 2.61f)) - eye.position;
            }
        }

        void ConfigureGear()
        {
            foreach (var gear in aircraft.GetComponentsInChildren<LandingGear>(true))
            {
                var hinge = Fields.Get<Transform>(gear, "gearHinge");
                bool nose = hinge.IsChildOf(parts["tailrotor"].transform);
                bool left = hinge.IsChildOf(parts["shoulder_L"].transform);
                var key = nose ? "GearN" : left ? "GearL" : "GearR";
                float side = left ? -1 : 1;
                var parent = nose ? parts["cockpit_F"] : root.GetComponent<AeroPart>();
                hinge.SetParent(parent.transform, true);
                Fields.Set(gear, "attachedPart", parent);
                var desiredHinge = nose ? new Vector3(0, 1.08f, 3.42f) : new Vector3(side * .87f, 1.43f, -1.11f);
                var desiredAxle = nose ? new Vector3(0, .285f, 3.60f) : new Vector3(side * 1.335f, .39f, -1.32f);
                var wheel = Fields.Get<Transform[]>(gear, "wheels")[0];
                var hub = Fields.Get<GameObject>(gear, "unsprung").transform;
                hinge.position = World(desiredHinge);
                // The stock solver sets the hub relative to the bump stop every
                // fixed update. Its donor main wheel was 0.168 m outboard of
                // that hub. Give the contact ray, hub, and visual tire one axle.
                gear.transform.rotation = root.rotation;
                gear.transform.position += World(desiredAxle) - hub.position;
                hub.localRotation = Quaternion.identity;
                wheel.localPosition = Vector3.zero;
                wheel.localRotation = Quaternion.identity;
                var bump = Fields.Get<GameObject>(gear, "bumpStop").transform;
                float radius = nose ? .285f : .39f;
                Fields.Set(gear, "wheelRadius", radius);
                bump.SetPositionAndRotation(World(desiredAxle) + root.up * (Fields.Get<float>(gear, "suspensionTravel") - radius), root.rotation);
                Fields.Set(gear, "castPoint", bump);
                // Install the rolling gear into a local frame whose X axis turns the axle
                // from its deployed position into the modeled belly well.
                var closed = nose ? new Vector3(0, 1.12f, 2.606f) : new Vector3(side * .690f, 1.50f, -2.2522f);
                var openArm = desiredAxle - desiredHinge;
                var stowedArm = closed - desiredHinge;
                float travel = Vector3.Angle(openArm, stowedArm);
                var mount = new GameObject(key + "_bearing").transform;
                mount.SetParent(parent.transform, false);
                mount.position = hinge.position;
                mount.rotation = root.rotation * Quaternion.FromToRotation(Vector3.right, Vector3.Cross(openArm, stowedArm).normalized);
                var children = Enumerable.Range(0, hinge.childCount).Select(hinge.GetChild).ToArray();
                foreach (var child in children) child.SetParent(parent.transform, true);
                hinge.SetParent(mount, false);
                hinge.localPosition = Vector3.zero;
                hinge.localRotation = Quaternion.identity;
                foreach (var child in children) child.SetParent(hinge, true);
                // Each stock actuator can latch the entire aircraft. Match the
                // duration on all three so the first latch cannot snap a slower leg.
                Fields.Set(gear, "foldSpeed", travel / 3f);
                Fields.Set(gear, "foldDegrees", travel);
                Fields.Set(gear, "hingeFoldMotion", Vector3.zero);
                var visual = GearVisualStow.Install(hinge, wheel, root, key, nose ? 0f : side, travel);
                anchors.Add(key, visual.legArt);
                wheels.Add(key, visual.wheelArt);
            }
        }

        void ConfigureRotors()
        {
            var lower = aircraft.GetComponentInChildren<RotorShaft>(true);
            var lowerHub = Fields.Get<Transform>(lower, "hubRotator");
            var upperShaft = new GameObject("KA52_UpperShaft");
            upperShaft.transform.SetParent(lower.transform, false);
            var upper = upperShaft.AddComponent<RotorShaft>();
            foreach (var field in typeof(RotorShaft).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                if (field.IsPublic || field.IsDefined(typeof(SerializeField), false)) field.SetValue(upper, field.GetValue(lower));
            var upperHub = Object.Instantiate(lowerHub.gameObject, upper.transform, false).transform;
            var mask = aircraft.GetComponent<OriginalRendererMask>();
            mask.originals = mask.originals.Concat(upperHub.GetComponentsInChildren<MeshRenderer>(true)).ToArray();
            var audio = upperShaft.AddComponent<AudioSource>();
            var source = Fields.Get<AudioSource>(lower, "rotorSource");
            audio.clip = source.clip;
            audio.loop = source.loop;
            audio.playOnAwake = source.playOnAwake;
            audio.spatialBlend = source.spatialBlend;
            audio.minDistance = source.minDistance;
            audio.maxDistance = source.maxDistance;
            audio.outputAudioMixerGroup = source.outputAudioMixerGroup;
            Fields.Set(upper, "rotorSource", audio);
            lower.transform.rotation = root.rotation;
            SetRotor(lower, lowerHub, false);
            SetRotor(upper, upperHub, true);
            var fan = aircraft.GetComponentInChildren<DuctedFan>(true);
            fan.enabled = false;
            var filter = aircraft.GetComponentInChildren<HeloControlsFilter>(true);
            Fields.Set(filter, "tailRotor", null);
            var autopilot = aircraft.GetComponentInChildren<AutopilotHelo>(true);
            autopilot.tailRotor = null;
            autopilot.rotorShafts = new[] { lower, upper };
        }

        void SetRotor(RotorShaft shaft, Transform hub, bool upper)
        {
            float height = upper ? 4.95f : 3.65f;
            shaft.transform.position = World(new Vector3(0, height, 0));
            shaft.transform.rotation = root.rotation;
            hub.localPosition = Vector3.zero;
            hub.localRotation = Quaternion.identity;
            Fields.Set(shaft, "hubRotator", hub);
            Fields.Set(shaft, "turnDirection", upper ? RotorShaft.TurnDirection.clockwise : RotorShaft.TurnDirection.anticlockwise);
            Fields.Set(shaft, "phaseLag", upper ? -50f : 50f);
            Fields.Set(shaft, "yawCollective", upper ? -.18f : .18f);
            // Distribute the donor's four-blade mass, drag and nominal power across six blades and two disks.
            Fields.Set(shaft, "liftNumber", .06f);
            Fields.Set(shaft, "dragBase", .001f * 2f / 3f);
            Fields.Set(shaft, "dragExponent", .85f * 2f / 3f);
            Fields.Set(shaft, "bladeMass", 60f);
            Fields.Set(shaft, "bladeLength", 6.54f);
            Fields.Set(shaft, "nominalPower", 1600000f);
            Fields.Set(shaft, "torqueLimit", 65000f);
            Fields.Set(shaft, "shaftFriction", 1500f);
            Fields.Set(shaft, "volume", .52f);
            shaft.gameObject.AddComponent<CoaxialInflow>().shaft = shaft;
            var blades = hub.GetComponentsInChildren<SwashRotor>(true).OrderBy(b => b.name).ToArray();
            if (blades.Length != 4) throw new InvalidOperationException("Unexpected donor rotor arrangement");
            blades[3].hinge.gameObject.SetActive(false);
            Fields.Set(shaft, "rotors", blades.Take(3).ToArray());
            string prefix = upper ? "BladeU" : "BladeL";
            anchors[upper ? "RotorUpper" : "RotorLower"] = hub;
            for (int i = 0; i < 3; i++)
            {
                var blade = blades[i];
                var turn = Quaternion.AngleAxis(90 - ((upper ? 72 : 12) + 120 * i), Vector3.up);
                blade.hinge.localRotation = turn;
                blade.hinge.localPosition = turn * Vector3.forward * .71f;
                blade.transform.localRotation = Quaternion.identity;
                var chain = Enumerable.Range(1, 5).Select(k => blade.GetComponentsInChildren<Transform>(true).Single(t => t.name == "segment" + k)).ToArray();
                for (int j = 1; j < 5; j++) chain[j].localPosition = Vector3.forward * (6.54f / 5f);
                string key = prefix + (i + 1);
                anchors[key] = chain[0];
                for (int j = 0; j < chain.Length; j++) anchors[key + "." + j] = chain[j];
                segments[key] = chain;
            }
        }
    }
}
