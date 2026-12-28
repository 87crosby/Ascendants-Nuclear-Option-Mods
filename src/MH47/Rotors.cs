// MH-47: the two tandem rotors. The game's own RotorShaft and SwashRotor stay the physics; this file gives them their numbers, their own controls, one
// synchronised drive line and an inflow that also holds in forward flight. Source/QA/rotor_model.py reads every constant from here and flies it.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MH47
{
    /// <summary>
    /// Index 0 = forward rotor (turns to the left, seen from above), 1 = aft rotor (turns to the right).
    /// Controls (contract 9.1): stick fore and aft = differential collective and a little common cyclic, stick sideways = common lateral cyclic, pedals = opposite
    /// lateral cyclic, lever = common collective, plus trims by airspeed. The mixer fills one ControlInputs per shaft in every physics step, on all computers.
    /// Drive (9.2): one speed and equal rotor angles, each measured from the nose in the direction of turning, as long as the drive line is whole. In the overlap the
    /// blades then pass 60 degrees apart. When the line breaks the forward rotor loses its drive, the angles drift and the blades can meet.
    /// </summary>
    public sealed partial class Rotors : MonoBehaviour
    {
        // Rotor, metres. FrontStation... repeat shape.HUBS and TILT; Install compares them with the rig.
        internal const float Radius = 9.144f, HingeRadius = .22f, Chord = .81f;
        internal const float FrontStation = 2.14f, FrontHeight = 2.84f, FrontLean = 9f, AftStation = 14.02f, AftHeight = 4.19f, AftLean = 4f;
        internal const int Blades = 3, Segments = 5;
        /// <summary>Angle of the forward rotor less that of the aft one, degrees. At 0 the blades stay 1.69 m apart, at 60 they touch (Source/QA/clearance.py).</summary>
        internal const float SyncPhase = 0f;
        internal const float RotorRpm = 225f, BladeKg = 160f;
        internal const float HoverRpm = RotorRpm, CruiseRpm = RotorRpm;

        // Blade section and flapping, in the units of SwashRotor (N per (m/s)^2 for each of three samples; degrees; N m per radian).
        internal const float LiftNumber = .079f, StallAngle = 15f, DragBase = .0065f, DragExponent = .12f, Washout = 9.5f;
        internal const float FlapStop = 6f;             // degrees below level: no blade goes lower (6 leave .19 m over the forward pylon, clearance.py). Flights reach 2.6 (verify_*.py)
        internal const float FlapSpringUp = 60000f, FlapSpringDown = 260000f, FlapDamp = 2000f;

        // Travel of the swashplates in degrees of blade pitch.
        internal const float CyclicTravel = 14f, CollectiveTravel = 20f, CollectiveMin = -.2f, PhaseLag = 68f;
        internal const float InputRate = 20f;               // of the game's swashplate; below 12 the collective runs away to its low stop, because the game subtracts CollectiveMin in every step
        // Lever 0 to 1 = CollectiveLow to CollectiveLow + CollectiveSpan. Degrees at full stick or pedal below that.
        internal const float CollectiveLow = -2f, CollectiveSpan = 17f;
        // Lever at .5 = hover out of ground effect at the present mass (kg, for the air at sea level); both halves of the travel are stretched to fit. So one lever setting
        // holds every load, for players and for the hover controllers of the game, which start from .5.
        static readonly float[] LeverMass = { 13000f, 16000f, 20000f, 24500f };
        static readonly float[] LeverHover = { .449f, .519f, .608f, .708f };
        internal const float PitchCollective = 3.5f, PitchCyclic = 1f, RollCyclic = 5.2f, YawCyclic = 5.5f;
        internal const float LateralMax = 5.5f;               // roll and pedal together, degrees
        internal const float CyclicRate = 84f;              // degrees per second: a jump of the pedals in light lift would throw the blades 6 degrees below level
        internal const float CyclicMax = 11f;               // full scale of the gauges, degrees

        // Trims by airspeed (m/s): common longitudinal cyclic (+ = disc forward), differential collective (+ = nose down), pedal and roll cyclic, degrees.
        static readonly float[] TrimSpeeds = { 0f, 20f, 40f, 60f, 75f, 90f };
        static readonly float[] TrimLean = { -1.6f, -.8f, .2f, 2.1f, 3.95f, 6.1f };
        static readonly float[] TrimSplit = { -.3f, -.45f, -.7f, -1f, -1.2f, -1.35f };
        static readonly float[] TrimPedal = { .1f, .45f, .7f, .85f, 1.05f, 1.4f };
        static readonly float[] TrimRoll = { .25f, .2f, .2f, .25f, .3f, .35f };
        // Collective above CrossFrom degrees at speed turns the nose left, rolls left and lifts the nose: fed back, degrees per degree, fully from CrossSpeed on.
        internal const float CrossFrom = 6f, CrossSpeed = 40f, CrossPedal = .18f, CrossRoll = .08f, CrossSplit = .06f;
        // Fastest change of the collective, share of the travel per second, by airspeed: a jump of the lever in fast flight would double the lift. Downwards LeverDown.
        static readonly float[] LeverSpeeds = { 10f, 25f, 45f };
        static readonly float[] LeverUp = { 1.5f, .8f, .35f };
        internal const float LeverDown = .8f;
        internal const float TrimRate = 2f;                 // degrees per second

        // Inflow by momentum theory in place of the native one, which is zero below 8 m/s and knows no forward flight.
        internal const float InducedFactor = 1.22f, InflowLag = .3f, RotorClearance = 5.1f;
        internal const float VortexThreshold = 6f, VortexStrength = 8f;

        // Two T55-GA-714A of 3.56 MW; the gearboxes pass 5.6 MW (half to each rotor). Nominal power is what the governor asks for at nominal speed.
        internal const float EnginePower = 3560000f, NominalPower = 2800000f, NominalAlone = 3240000f, TorqueLimit = 118900f, ShaftFriction = 3000f, SpoolTime = 4f, FuelFlow = .75f, GovernorSmoothing = .1f;
        static readonly float[] EngineAltitude = { 0f, 1f, 0f, 1.5f, 1f, 0f, 12f, 0f, 0f };         // km, share, slope

        // Rotor speed protection: below DroopStart of the nominal speed the blades are flattened towards FlatPitch, fully at DroopFull (DroopFullLow near the ground,
        // where the energy of the rotor has to cushion the touchdown). In autorotation this is the governor; with power it keeps the gearbox limit from slowing the rotor.
        internal const float DroopStart = .97f, DroopFull = .90f, DroopFullLow = .70f, DroopHeight = 14f, FlatPitch = 0f;

        // Most collective by airspeed, degrees: with more the retreating blades of the aft rotor stall, the tail drops and the nose goes up out of control.
        static readonly float[] StallSpeeds = { 25f, 40f, 55f, 70f, 90f };
        static readonly float[] StallPitch = { 16f, 13f, 11.5f, 11.3f, 11.8f };
        // Too fast (a flare with the lever down): the blades are given pitch, degrees for each unit of speed ratio above SpinStart.
        internal const float SpinStart = 1.04f, SpinGain = 90f, SpinMost = 10f;

        // Drive line: a section that carries a shaft or a gearbox passes no power at or below this many hit points.
        internal const float DriveHitPoints = 10f;
        internal const float BladeContact = .45f;           // closer than this the blades of the two rotors have hit each other, m
        const float StrikePause = .3f;

        static readonly AccessTools.FieldRef<RotorShaft,ControlInputs> InputsOf = AccessTools.FieldRefAccess<RotorShaft,ControlInputs>("inputs");
        static readonly AccessTools.FieldRef<RotorShaft,float> Downdraft = AccessTools.FieldRefAccess<RotorShaft,float>("downdraft"),
            Angle0 = AccessTools.FieldRefAccess<RotorShaft,float>("angularPosition"), Speed0 = AccessTools.FieldRefAccess<RotorShaft,float>("angularSpeed"),
            Drag0 = AccessTools.FieldRefAccess<RotorShaft,float>("torqueFromRotors"), Lift0 = AccessTools.FieldRefAccess<RotorShaft,float>("currentThrust");
        static readonly AccessTools.FieldRef<RotorShaft,float> Nominal0 = AccessTools.FieldRefAccess<RotorShaft,float>("nominalPower");
        static readonly AccessTools.FieldRef<RotorShaft,ForceAndTorque> Load0 = AccessTools.FieldRefAccess<RotorShaft,ForceAndTorque>("forceAndTorque");
        static readonly AccessTools.FieldRef<RotorShaft,bool> Idle0 = AccessTools.FieldRefAccess<RotorShaft,bool>("disengaged"), Gone0 = AccessTools.FieldRefAccess<RotorShaft,bool>("detached");
        static readonly Dictionary<RotorShaft,Rotors> Owned = new Dictionary<RotorShaft,Rotors>();

        public Aircraft aircraft;
        public RotorShaft[] shafts = new RotorShaft[2];
        public UnitPart[] hubs = new UnitPart[2];
        public SwashRotor[] front = Array.Empty<SwashRotor>(), aft = Array.Empty<SwashRotor>();
        public UnitPart[] frontLine = Array.Empty<UnitPart>();      // sections between the gearboxes that carry the synchronising shaft, forward pylon included
        public TurbineEngine[] engines = Array.Empty<TurbineEngine>();
        public Material blurPattern;                                // finish of the blurred stock blade, pattern for the picture of the turning rotor
        public UnitPart[] aftLine = Array.Empty<UnitPart>();        // combining gearbox and aft pylon: without them nothing turns under power

        readonly ControlInputs[] own = { new ControlInputs(), new ControlInputs() };
        readonly SwashRotor[][] blades = new SwashRotor[2][];
        readonly float[] samples = new float[2];
        float stepAt = -1f, trim, strikeAt = -10f;
        float hover = .5f, weighed = -10f, given = -1f;
        bool started, trimmed;

        /// <summary>True while both rotors turn on one drive line.</summary>
        public bool Synchronised { get; private set; } = true;
        /// <summary>False once the forward rotor has lost its drive.</summary>
        public bool ForwardDriven => !Idle0(shafts[0]) && !Gone0(shafts[0]);
        public bool AftDriven => !Idle0(shafts[1]) && !Gone0(shafts[1]);
        public float Rpm(int rotor) => shafts[rotor].GetRPM();
        public float Thrust(int rotor) => shafts[rotor].GetThrust();
        /// <summary>Lowest speed of the two rotors, share of the nominal one.</summary>
        public float SpeedRatio => Mathf.Min(shafts[0].GetRPMRatio(), shafts[1].GetRPMRatio());
        /// <summary>At least one engine has fuel and runs, and a rotor is still driven.</summary>
        public bool Powered
        {
            get
            {
                if (!AftDriven) return false;
                foreach (var e in engines) if (e && Fuelled(e) && Operable(e)) return true;
                return false;
            }
        }
        static readonly AccessTools.FieldRef<TurbineEngine,bool> Fuelled = AccessTools.FieldRefAccess<TurbineEngine,bool>("hasFuel"), Operable = AccessTools.FieldRefAccess<TurbineEngine,bool>("operable");
        /// <summary>Forward airspeed that the trims use, m/s.</summary>
        public float Airspeed { get; private set; }
        /// <summary>1 = the pilot's collective passes unchanged, 0 = the protection holds the blades flat.</summary>
        public float LeverShare { get; private set; } = 1f;
        /// <summary>Shaft power of both rotors, W.</summary>
        public float Power => shafts[0].GetTorque() * Speed0(shafts[0]) + shafts[1].GetTorque() * Speed0(shafts[1]);

        /// <summary>Forward tilt of the swashplate of this rotor, degrees of cyclic.</summary>
        public float Lean(int rotor) => own[rotor].pitch * CyclicTravel;
        /// <summary>Sideways tilt, + = to the right.</summary>
        public float Bank(int rotor) => own[rotor].roll * CyclicTravel;
        /// <summary>Collective blade angle at the tip, degrees.</summary>
        public float BladeAngle(int rotor) => (own[rotor].throttle + CollectiveMin) * CollectiveTravel;

        static FieldInfo Field(object o, string k) => AccessTools.Field(o.GetType(), k) ?? throw new MissingFieldException(o.GetType().Name, k);
        static void Put(object o, string k, object value) => Field(o, k).SetValue(o, value);
        static T Read<T>(object o, string k) => (T)Field(o, k).GetValue(o);

        // ------------------------------------------------------------------------------------------------ build

        /// <summary>Sets up rotors, engines and drive on the inactive prefab, after the parts stand in their places.</summary>
        internal static void Install(Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var own = a.gameObject.AddComponent<Rotors>();
            own.aircraft = a;
            var drive = a.GetComponentInChildren<Transmission>(true);
            Put(drive, "governorSmoothing", GovernorSmoothing);
            for (int i = 0; i < 2; i++)
            {
                var hub = parts[i == 0 ? "hub_F" : "hub_A"];
                own.hubs[i] = hub;
                var made = Rotor(a, hub, own.shafts[i] = hub.GetComponent<RotorShaft>(), i, drive);
                if (i == 0) own.front = made; else own.aft = made;
            }
            own.blurPattern = StockBlur(own.front[0]);
            foreach (var b in own.front) Blade(b, 0);
            foreach (var b in own.aft) Blade(b, 1);
            own.engines = new[] { Engine(parts[Flight.Nacelle + "L"]), Engine(parts[Flight.Nacelle + "R"]) };
            UnitPart[] Line(params string[] names) => Array.ConvertAll(names, n => parts[n]);
            own.frontLine = Line(Flight.Root, "cabin_F", "pylon_F");
            own.aftLine = Line("fuselage_R", "pylon_A");
            HoverAssist.Install(a);
        }

        static SwashRotor[] Rotor(Aircraft a, UnitPart hub, RotorShaft s, int index, Transmission drive)
        {
            var at = Flight.Point(0f, index == 0 ? FrontStation : AftStation, index == 0 ? FrontHeight : AftHeight);
            float off = (a.transform.InverseTransformPoint(hub.transform.position) - at).magnitude;
            float lean = Vector3.SignedAngle(a.transform.up, hub.transform.up, a.transform.right) - (index == 0 ? FrontLean : AftLean);
            if (off > .005f || Mathf.Abs(lean) > .05f) throw new InvalidOperationException($"MH-47 {hub.name}: {off:0.000} m and {lean:0.00} degrees beside the mast");
            float turn = index == 0 ? -1f : 1f;             // sense of the yaw angle: the forward rotor turns to the left
            Put(s, "transmission", drive);
            Put(s, "turnDirection", index == 0 ? RotorShaft.TurnDirection.anticlockwise : RotorShaft.TurnDirection.clockwise);
            Put(s, "bladeLength", Radius - HingeRadius); Put(s, "bladeMass", BladeKg);
            Put(s, "flapSpringUp", FlapSpringUp); Put(s, "flapSpringDown", FlapSpringDown); Put(s, "flapDamp", FlapDamp);
            Put(s, "liftNumber", LiftNumber); Put(s, "stallAngle", StallAngle); Put(s, "dragBase", DragBase); Put(s, "dragExponent", DragExponent);
            Put(s, "washout", Washout);
            Put(s, "cyclicTravel", CyclicTravel); Put(s, "collectiveTravel", CollectiveTravel); Put(s, "collectiveMin", CollectiveMin);
            Put(s, "phaseLag", -turn * PhaseLag); Put(s, "yawCollective", 0f); Put(s, "maxInputRate", InputRate);
            Put(s, "torqueLimit", TorqueLimit); Put(s, "shaftFriction", ShaftFriction); Put(s, "nominalPower", NominalPower); Put(s, "nominalRPM", RotorRpm);
            Put(s, "VRSThreshold", VortexThreshold); Put(s, "VRSStrength", VortexStrength);
            Put(s, "frameSamples", Samples); Put(s, "radialSamples", 3);
            // No blade is folded on this aircraft: the crew does that with tools.
            var fold = Field(s, "rotorHinges");
            fold.SetValue(s, Array.CreateInstance(fold.FieldType.GetElementType(), 0));

            var spin = Read<Transform>(s, "hubRotator");
            spin.localPosition = Vector3.zero; spin.localRotation = Quaternion.identity; spin.localScale = Vector3.one;
            var all = Read<SwashRotor[]>(s, "rotors");
            if (all.Length != Blades) throw new InvalidOperationException($"MH-47 {hub.name} has {all.Length} blades, {Blades} expected");
            for (int k = 0; k < Blades; k++) Hinge(all[k], spin, turn, k);
            return all;
        }

        static Material StockBlur(SwashRotor b)
        {
            foreach (var row in Read<Array>(b, "segments")) if (Read<Material>(row, "fastMaterial") is Material m && m) return m;
            throw new InvalidOperationException("the stock blade has no blur finish");
        }

        // The hinge looks outwards, blade k stands k thirds of a turn ahead in the direction of turning. The blade node below it is what the game flaps and pitches.
        static void Hinge(SwashRotor b, Transform spin, float turn, int k)
        {
            b.hinge.SetParent(spin, false);
            var way = Quaternion.Euler(0f, turn * k * 360f / Blades, 0f);
            b.hinge.localRotation = way; b.hinge.localPosition = way * new Vector3(0f, 0f, HingeRadius); b.hinge.localScale = Vector3.one;
            var node = b.transform;
            node.SetParent(b.hinge, false);
            node.localPosition = Vector3.zero; node.localRotation = Quaternion.identity; node.localScale = Vector3.one;
        }
        // Five segments in a chain, one mesh each (RotorModel). The game bends the chain at rest and throws off the outer ones of a broken blade.
        static void Blade(SwashRotor b, int rotor)
        {
            var node = b.transform;
            Put(b, "stiffnessMultiplier", 1f);
            b.tip = null;                                                   // Setup makes its own
            float length = Radius - HingeRadius;
            var box = b.GetComponent<BoxCollider>();                        // what bullets and blast hit
            box.center = new Vector3(0f, 0f, length * .5f + .35f); box.size = new Vector3(Chord, .16f, length - .7f);
            for (int i = node.childCount - 1; i >= 0; i--) Object.DestroyImmediate(node.GetChild(i).gameObject);

            var skin = new GameObject(RotorModel.Skin + (rotor == 0 ? "F" : "A")) { layer = node.gameObject.layer }.transform;
            skin.SetParent(node, false);
            var field = Field(b, "segments");
            var type = field.FieldType.GetElementType();
            var rows = Array.CreateInstance(type, Segments);
            var parent = skin;
            for (int i = 0; i < Segments; i++)
            {
                var go = new GameObject("segment" + (i + 1)) { layer = node.gameObject.layer };
                go.transform.SetParent(parent, false);
                go.transform.localPosition = i == 0 ? Vector3.zero : new Vector3(0f, 0f, length / Segments);
                var row = Activator.CreateInstance(type, true);
                Put(row, "transform", go.transform);
                Put(row, "meshFilter", go.AddComponent<MeshFilter>());
                Put(row, "meshRenderer", go.AddComponent<MeshRenderer>());
                rows.SetValue(row, i);
                parent = go.transform;
            }
            field.SetValue(b, rows);
        }

        static TurbineEngine Engine(UnitPart nacelle)
        {
            var e = nacelle.GetComponent<TurbineEngine>();
            if (!e) throw new InvalidOperationException("No engine on " + nacelle.name);
            e.maxPower = EnginePower;
            e.spoolUpTime = SpoolTime;
            Put(e, "maxFuelConsumption", FuelFlow);
            var keys = new Keyframe[EngineAltitude.Length / 3];
            for (int i = 0; i < keys.Length; i++) keys[i] = new Keyframe(EngineAltitude[3 * i], EngineAltitude[3 * i + 1], EngineAltitude[3 * i + 2], EngineAltitude[3 * i + 2]);
            Put(e, "powerAltitudeCurve", new AnimationCurve(keys));
            return e;
        }

        /// <summary>Last step of the build: art and rig rows were placed with both rotors at angle 0, blade 0 over the nose, all blades without pitch. The drawn blade is
        /// level at three quarters of the radius (shape.BLADE), the native angle is that of the tip: from here on the drawn one is turned by the difference.</summary>
        internal static void Park(Aircraft a)
        {
            var own = a.GetComponent<Rotors>();
            foreach (var s in own.shafts)
                if (Quaternion.Angle(Read<Transform>(s, "hubRotator").localRotation, Quaternion.identity) > .1f) throw new InvalidOperationException("MH-47 " + s.name + " is not at angle 0");
            float inner = Washout * (1f - (.75f * Radius - HingeRadius) / (Radius - HingeRadius));
            foreach (var b in own.front) b.transform.GetChild(0).localRotation = Quaternion.Euler(0f, 0f, -inner);
            foreach (var b in own.aft) b.transform.GetChild(0).localRotation = Quaternion.Euler(0f, 0f, inner);
        }

        internal const int Samples = 4;

        // ------------------------------------------------------------------------------------------------ hooks

        internal static void InstallHooks(Harmony h)
        {
            GlassFeed.ShaftCut = a => { var r = Of(a); return r && !r.ForwardDriven; };
            GlassFeed.TopSpeed = _ => FlightLimits.MaxSpeed;                  // the limiter holds this at every weight
            h.Patch(AccessTools.Method(typeof(RotorShaft), "FixedUpdate") ?? throw new MissingMethodException("RotorShaft.FixedUpdate"),
                prefix: new HarmonyMethod(typeof(Rotors), nameof(Before)), postfix: new HarmonyMethod(typeof(Rotors), nameof(After)));
            h.Patch(AccessTools.Method(typeof(SwashRotor), nameof(SwashRotor.ApplyDamage)), postfix: new HarmonyMethod(typeof(Rotors), nameof(Shortened)));
        }
        // The native blade keeps the point where its lift acts at the old tip when it is shortened: the stump would tip the aircraft over with the arm of a whole blade.
        static readonly HashSet<SwashRotor> OwnBlades = new HashSet<SwashRotor>();
        static void Shortened(SwashRotor __instance)
        {
            if (OwnBlades.Count > 0 && OwnBlades.Contains(__instance) && __instance.tip) __instance.tip.localPosition = new Vector3(0f, 0f, __instance.GetLength());
        }
        static void Before(RotorShaft __instance)
        {
            if (Owned.Count == 0 || !Owned.TryGetValue(__instance, out var r) || r.stepAt == Time.fixedTime) return;
            r.stepAt = Time.fixedTime;
            r.Step(Time.fixedDeltaTime);
        }
        static readonly AccessTools.FieldRef<SwashRotor,float> Flap0 = AccessTools.FieldRefAccess<SwashRotor,float>("flapAngle"), FlapSpeed0 = AccessTools.FieldRefAccess<SwashRotor,float>("flapAngularVelocity");
        static void After(RotorShaft __instance)
        {
            if (Owned.Count == 0 || !Owned.TryGetValue(__instance, out var r)) return;
            int own = ReferenceEquals(__instance, r.shafts[0]) ? 0 : 1;
            r.Finish(own, Time.fixedDeltaTime);
            foreach (var b in r.blades[own])
                if (b && Flap0(b) < -FlapStop * Mathf.Deg2Rad) { Flap0(b) = -FlapStop * Mathf.Deg2Rad; FlapSpeed0(b) = Mathf.Max(FlapSpeed0(b), 0f); }
        }

        static readonly Dictionary<Aircraft,Rotors> Fleet = new Dictionary<Aircraft,Rotors>();
        internal static Rotors Of(Aircraft a) => a && Fleet.TryGetValue(a, out var r) ? r : null;

        void Awake()
        {
            blades[0] = front; blades[1] = aft;
            foreach (var s in shafts) Owned[s] = this;
            if (aircraft) Fleet[aircraft] = this;
            foreach (var line in blades) OwnBlades.UnionWith(line);
        }
        void OnDestroy()
        {
            foreach (var s in shafts) if (!ReferenceEquals(s, null)) Owned.Remove(s);
            if (!ReferenceEquals(aircraft, null)) Fleet.Remove(aircraft);
            foreach (var line in blades) if (line != null) OwnBlades.ExceptWith(line);
        }

        // ------------------------------------------------------------------------------------------------ one physics step

        static Vector3 Wind(Transform at) => NetworkSceneSingleton<LevelInfo>.i != null ? NetworkSceneSingleton<LevelInfo>.i.GetWind(at.GlobalPosition()) : Vector3.zero;

        void Step(float dt)
        {
            if (!started) Begin();
            DriveLine();
            var root = aircraft.transform;
            Airspeed = aircraft.rb ? Vector3.Dot(aircraft.rb.linearVelocity - Wind(root), root.forward) : 0f;
            float want = FlightLimits.Table(TrimSpeeds, TrimLean, Airspeed);
            trim = trimmed ? Mathf.MoveTowards(trim, want, TrimRate * dt) : want;
            trimmed = true;
            if (Time.fixedTime - weighed > 1f)
            {
                weighed = Time.fixedTime;
                // The game's transmission shares the demand out over the power of both engines: with one of them dead the other would stop at 87 percent.
                int running = 0;
                foreach (var e in engines) if (e && Fuelled(e) && Operable(e)) running++;
                foreach (var s in shafts) if (s) Nominal0(s) = running == 1 ? NominalAlone : NominalPower;
                hover = FlightLimits.Table(LeverMass, LeverHover, aircraft.GetMass() * 1.225f / Mathf.Max(aircraft.airDensity, .3f));
            }
            Mix(aircraft.GetInputs());
            if (Synchronised)
            {
                float speed = (Speed0(shafts[0]) + Speed0(shafts[1])) * .5f;
                Speed0(shafts[0]) = Speed0(shafts[1]) = speed;
                Angle0(shafts[0]) = -(Angle0(shafts[1]) + SyncPhase * Mathf.Deg2Rad);
            }
            else if (!Gone0(shafts[0]) && !Gone0(shafts[1])) Intermesh(dt);
        }

        // The game spawns an aircraft in the air with 117 % rotor speed and no inflow.
        void Begin()
        {
            started = true;
            for (int i = 0; i < 2; i++)
            {
                InputsOf(shafts[i]) = own[i];
                float nominal = RotorRpm * .10472f;
                if (Speed0(shafts[i]) <= 1f) continue;
                Speed0(shafts[i]) = nominal;
                Downdraft(shafts[i]) = InducedFactor * Mathf.Sqrt(aircraft.GetMass() * 9.81f * .5f / (2f * 1.225f * Area)) * Mathf.Clamp01(13f / Mathf.Max(aircraft.speed, 13f));
            }
        }
        const float Area = Mathf.PI * Radius * Radius;

        /// <summary>Lever, stick and pedals of the aircraft into the inputs of both swashplates.</summary>
        void Mix(ControlInputs c)
        {
            float full = Mathf.Lerp(DroopFullLow, DroopFull, aircraft.radarAlt / DroopHeight);
            float ratio = Mathf.Max(shafts[0].GetRPMRatio(), shafts[1].GetRPMRatio());
            LeverShare = Synchronised ? Mathf.Clamp01((ratio - full) / (DroopStart - full)) : 1f;
            float want = Mathf.Clamp01(c.throttle), dt = Time.fixedDeltaTime;
            given = given < 0f ? want : Mathf.Clamp(want, given - LeverDown * dt, given + FlightLimits.Table(LeverSpeeds, LeverUp, Airspeed) * dt);
            float lever = given;
            lever = CollectiveLow + CollectiveSpan * (lever < .5f ? 2f * hover * lever : 1f - (1f - hover) * 2f * (1f - lever));
            if (lever > FlatPitch) lever = Mathf.Lerp(FlatPitch, lever, LeverShare);
            lever = Mathf.Min(lever, FlightLimits.Table(StallSpeeds, StallPitch, Airspeed));
            if (Synchronised) lever += Mathf.Clamp((ratio - SpinStart) * SpinGain, 0f, SpinMost);
            float cross = Mathf.Max(lever - CrossFrom, 0f) * Mathf.Clamp01(Airspeed / CrossSpeed);
            float split = c.pitch * PitchCollective + FlightLimits.Table(TrimSpeeds, TrimSplit, Airspeed) + cross * CrossSplit;
            float along = (c.pitch * PitchCyclic + trim) / CyclicTravel;
            float across = (c.roll * RollCyclic + FlightLimits.Table(TrimSpeeds, TrimRoll, Airspeed) + cross * CrossRoll) / CyclicTravel;
            float turn = (c.yaw * YawCyclic + FlightLimits.Table(TrimSpeeds, TrimPedal, Airspeed) + cross * CrossPedal) / CyclicTravel;
            for (int i = 0; i < 2; i++)
            {
                var o = own[i];
                o.pitch = Mathf.MoveTowards(o.pitch, along, CyclicRate / CyclicTravel * dt); o.yaw = 0f;
                o.roll = Mathf.MoveTowards(o.roll, Mathf.Clamp(i == 0 ? across + turn : across - turn, -LateralMax / CyclicTravel, LateralMax / CyclicTravel), CyclicRate / CyclicTravel * dt);
                o.throttle = (i == 0 ? lever - split : lever + split) / CollectiveTravel - CollectiveMin;
            }
        }

        // The shaft runs in these sections: one that is shot down to DriveHitPoints has lost it, also while the section itself still hangs on.
        static bool Broken(UnitPart[] line)
        {
            foreach (var p in line) if (!p || p.hitPoints <= DriveHitPoints || p.IsDetached()) return true;
            return false;
        }
        void DriveLine()
        {
            bool noAft = Broken(aftLine), noFront = noAft || Broken(frontLine);
            Idle0(shafts[0]) = noFront; Idle0(shafts[1]) = noAft;
            Synchronised = !noFront && !Gone0(shafts[0]) && !Gone0(shafts[1]);
        }

        /// <summary>What the game leaves out: thinner air, the inflow, the weight of the blades (they are part of the hub section already) and, while all
        /// sections share one body, the lever arm of the rotor force.</summary>
        void Finish(int i, float dt)
        {
            var s = shafts[i]; var hub = hubs[i];
            if (!hub || !hub.rb) return;
            float rho = aircraft.airDensity;
            Drag0(s) *= rho;
            var up = s.transform.up;
            float weight = 0f;
            foreach (var b in blades[i]) if (b) weight += b.GetMass();
            weight *= 9.81f * rho;
            var at = hub.transform.position;
            Inflow(s, i, up, hub.rb.GetPointVelocity(at) - Wind(hub.transform), Lift0(s) + weight * up.y, rho, dt);
            if (aircraft.remoteSim || Gone0(s)) return;
            var extra = Vector3.up * weight;
            hub.rb.AddForce(extra);
            if (aircraft.simplePhysics) hub.rb.AddTorque(Vector3.Cross(at - hub.rb.worldCenterOfMass, extra + Load0(s).force / Samples));
        }

        // Glauert: thrust = 2 rho A v |speed through the disc|, with a floor for steep descents, less in ground effect, first order lag.
        void Inflow(RotorShaft s, int i, Vector3 up, Vector3 rel, float thrust, float rho, float dt)
        {
            float through = Vector3.Dot(rel, up), across = Vector3.ProjectOnPlane(rel, up).magnitude;
            float v = Downdraft(s) / InducedFactor, disc = 2f * rho * Area;
            thrust = Mathf.Max(thrust, 0f);
            float speed = Mathf.Sqrt(across * across + (through + v) * (through + v)), still = Mathf.Sqrt(thrust / disc);
            float need = thrust / (disc * Mathf.Max(speed, .6f * still, 1f));
            float near = Radius / (4f * (Mathf.Max(aircraft.radarAlt, 0f) + RotorClearance)), run = across / Mathf.Max(v, 1f);
            need *= InducedFactor * (1f - near * near / (1f + run * run));
            Downdraft(s) += (need - Downdraft(s)) * Mathf.Min(dt / InflowLag, 1f);
        }

        // ------------------------------------------------------------------------------------------------ blades that meet

        // The game does not let blades hit blades (their layer is left out of the strike ray). With a broken drive line the two rotors run through each other:
        // the way of one physics step, up to 27 degrees, is walked in steps of 3 degrees.
        void Intermesh(float dt)
        {
            float w0 = Speed0(shafts[0]), w1 = Speed0(shafts[1]);
            if (w0 < 2f && w1 < 2f || Time.fixedTime - strikeAt < StrikePause) return;
            Vector3 upF = shafts[0].transform.up, upA = shafts[1].transform.up;
            int n = Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(w0, w1) * dt * Mathf.Rad2Deg / 3f), 1, 10);
            foreach (var f in front)
                foreach (var b in aft)
                {
                    if (!f || !b) continue;
                    Vector3 pf = f.transform.position, wf = f.transform.forward * f.GetLength(), pb = b.transform.position, wb = b.transform.forward * b.GetLength();
                    Vector3 cf = hubs[0].transform.position, cb = hubs[1].transform.position;
                    for (int k = 0; k < n; k++)
                    {
                        var qf = Quaternion.AngleAxis(-w0 * dt * Mathf.Rad2Deg * k / n, upF); var qb = Quaternion.AngleAxis(w1 * dt * Mathf.Rad2Deg * k / n, upA);
                        if (Gap(cf + qf * (pf - cf), qf * wf, cb + qb * (pb - cb), qb * wb) > BladeContact) continue;
                        strikeAt = Time.fixedTime;
                        Struck(shafts[0], f); Struck(shafts[1], b);
                        return;
                    }
                }
        }
        void Struck(RotorShaft s, SwashRotor b)
        {
            s.RotorStrike(b.GetLength() * 1000f);
            if (aircraft.LocalSim) b.TakeDamage(0f, 0f, 1f, 0f, 200f, PersistentID.None);
        }
        /// <summary>Shortest distance of the line pieces p + s u and q + t v, s and t from 0 to 1.</summary>
        internal static float Gap(Vector3 p, Vector3 u, Vector3 q, Vector3 v)
        {
            var w = p - q;
            float a = Vector3.Dot(u, u), b = Vector3.Dot(u, v), c = Vector3.Dot(v, v), d = Vector3.Dot(u, w), e = Vector3.Dot(v, w), det = a * c - b * b;
            float s = det > 1e-4f ? Mathf.Clamp01((b * e - c * d) / det) : 0f;
            float t = c > 1e-6f ? (b * s + e) / c : 0f;
            if (t < 0f || t > 1f) { t = Mathf.Clamp01(t); s = a > 1e-6f ? Mathf.Clamp01((b * t - d) / a) : 0f; }
            return (w + u * s - v * t).magnitude;
        }
    }
}
