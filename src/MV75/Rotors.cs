// MV-75: the two proprotors, their drive and the conversion of the pylons.
// The constants are the only copy; Source/QA/rotor_model.py reads them from this file and proves them. Reasons: Design/notes/flight.md.
//
// What stays native: ConstantSpeedProp (thrust, torque, governor, blade strikes, differential thrust for roll), Transmission
// (cross shaft: both engines feed both rotors), TurbineEngine, HeloControlsFilter, AutopilotTiltwing.
// What this file adds:
//  1. Cyclic. Two rotors side by side have no fore-aft lever arm, and the native pitchFactor of the tilting joints acts only between
//     20 % and 70 % of the conversion. A gimbal node between hub and blades carries the ConstantSpeedProp and leans by up to CyclicMax,
//     so the native blade forces lean with it: both forward = nose down, left forward and right aft = nose right. No force is
//     added by hand. It therefore acts only where the game simulates the rotor, in both physics modes, for player and AI alike,
//     and ends with the rotor.
//  2. The tilt law. The native controller maps its axis linearly onto the joint range and calls .18 hover, which needs an aft
//     stop at -20 degrees. Here .18 is hover and 0 is the real aft stop. The corridor of FlightLimits and the ground limit are kept.
//  3. Rotor speed 100 % in hover, CruiseRpm in cruise.
//  4. Without power: coarse blades and slow rotors in the glide, pylons to LandAngle before the ground, so a run-on landing on the wing
//     is possible; rotors up, the governor keeps them turning and gives rotor speed away for lift when the collective is raised.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace MV75
{
    public sealed class Rotors : MonoBehaviour
    {
        // Geometry, art metres (x, station, h). The shaft is level in cruise and turns about the conversion axis.
        internal const float Radius = 5.335f, HubRadius = .53f, HubX = 7.13f, HubStation = 4.83f, HubHeight = 1.93f;
        internal const float AxisStation = 6.80f, AxisHeight = 1.93f;
        internal const int Blades = 3;
        // Native propeller model.
        internal const float HoverRpm = 430f, CruiseRpm = 361f;
        internal const float BladeEfficiency = .104f, BladeDrag = .024f, TargetAoA = 6.2f;
        internal const float MinPitch = -7f, MaxPitch = 62f, PitchRate = 14f;
        internal const float RotorInertia = 3600f, TorqueLimit = 170000f, HubFriction = 3000f;
        internal const float RollFactor = .40f;                 // degrees of blade angle per metre of arm at full stick
        internal const float BladeKg = 62f, BladeStrength = 15000f, StrikeTolerance = .75f;
        // Engines and drive.
        // NominalPower scales the governor of each rotor: full throttle asks for 1.36 of it in level flight, which is one engine per rotor.
        internal const float EnginePower = 5220000f, NominalPower = 3840000f;
        internal const float SpoolTime = 4f, FuelFlow = .42f, GovernorSmoothing = .5f;
        // Engine power over height, new in game 0.35 (TurbineEngine.powerAltitudeCurve; air density comes on top): km, share, slope per key.
        // Shape of the stock aircraft: full to 1.5 km, then falling to nothing at 8 km (VL-49 and the helicopters), 9 or 12 km (propeller aircraft).
        // The contract wants 6,000 m of ceiling and 280 kn at 4,500 m. The end at 8 km gives 4,500 m and 235 kn, at 12 km 275 kn, at 12.5 km both.
        static readonly float[] EngineAltitude = { 0f, 1f, -.00047058836f, 1.5f, 1f, -.0007211043f, 12.5f, 0f, -.0043122917f };
        // Cyclic: degrees of disc lean at full stick or pedal.
        internal const float CyclicPitch = 9f, CyclicYaw = 9f, CyclicMax = 11f, CyclicRate = 60f;
        internal const float CyclicFullAngle = 45f, CyclicGoneAngle = 88f;      // pylon angle where it starts to fade and where it is gone
        internal const float CyclicFullSpeed = 60f, CyclicGoneSpeed = 100f;
        internal const float RollingAngle = 20f;         // pylon angle at full forward stick on the wheels
        internal const float RollingCyclic = .25f;       // share left for forward stick while it steers the pylons on the wheels
        // Conversion.
        const float GaugeZero = -19.756f;              // only the native wing gauge reads it: hover (axis .18) then shows 0
        internal const float HoverAxis = .18f, AftStop = -5f, Forward = 90f;
        internal const float AxisRate = .08f, AxisThrottle = .1f, PylonRate = 12f;                  // share of the axis per second, degrees per second
        internal const float ConvertStart = 30f, ConvertEnd = 115f;              // airspeed at which the automatic conversion starts and ends
        // With one engine dead it ends earlier. Half-turned rotors need more power than rotors forward: with the end at 115 the aircraft hung at 92 m/s
        // and 63 degrees for ever at 13.6 t, and at 11.2 t too with 5 % less power (rotor_model.py). At 95 the wing carries: Slowest stays below the speed.
        internal const float ConvertEndOne = 95f;
        // Under the computer pilot, with both engines, the pylons lead a nose-down attitude by SlowLead per degree and SlowAhead at most (.06 of the axis = 7 degrees) up to
        // SlowSpeed; the native law (.04, 20 degrees) is back at SlowGoneSpeed (m/s). With the native lead the thrust passes behind the centre of gravity as the nose drops, the
        // pylons follow the falling nose, and the full lean of the rotors cannot hold it: 40 to 90 degrees of tilt on short hops between pads (0.1.1, seen at Trident Reach;
        // verify_hop.py). The limit of 12 degrees that 0.1.0 had was tested on long straight approaches only.
        internal const float SlowSpeed = 45f, SlowGoneSpeed = 60f, SlowAhead = .06f, SlowLead = .005f;
        // Under a player the pylons follow the nose by PlayerLead per degree (native law .04) and PlayerAhead at most (.06 = 7 degrees). With the native lead one degree of nose
        // drop brought 4.4 degrees of pylon, that pushed the nose further down, and a hover with the stick centred ended in a dive (0.1.0, reported 2026-12-23; verify_hover.py).
        internal const float PlayerLead = .005f, PlayerAhead = .06f;
        // Both engines out. The rotors of the glide turn slowly at coarse pitch, which takes a fifth of the drag away. Below 280 they stop while
        // the pylons rise, and stopped blades pitch the nose up past the power of the tail. PullRpm is the rotor speed
        // the collective may use up with the rotors up. Below LandingHeight the pylons stop at LandAngle: the blade tips clear the ground.
        internal const float WindmillAngle = 15f, CyclicDeadAngle = 35f, SlowAngle = 90f;       // pylon angles: autorotation up to the first, GlideRpm at the second
        internal const float GlideRpm = 285f, PullRpm = .30f, GlideStart = 50f, GlideEnd = 72f, LandingHeight = 60f, LandAngle = 44f;
        internal const float Spring = 20000000f, Damp = 900000f, HingeStrength = 1500000f;

        public Aircraft aircraft;
        public TiltWingController tilt;
        // Left, right.
        public AeroPart[] pylons = Array.Empty<AeroPart>(), carriers = Array.Empty<AeroPart>(), hubs = Array.Empty<AeroPart>();
        public ConstantSpeedProp[] props = Array.Empty<ConstantSpeedProp>();
        public Transform[] gimbals = Array.Empty<Transform>();

        /// <summary>Pylon angle in degrees, 0 = hover, 90 = cruise.</summary>
        public float Angle => angle;
        /// <summary>Angle the drive is moving to.</summary>
        public float Commanded { get; private set; }
        /// <summary>Lean of the rotor disc in degrees, positive forward. 0 = left, 1 = right.</summary>
        public float Cyclic(int side) => side == 0 ? leanL : leanR;
        public float RotorSpeedLimit { get; private set; } = HoverRpm;
        /// <summary>At least one engine runs and drives the rotors.</summary>
        public bool Powered { get; private set; } = true;
        /// <summary>Newtons of both rotors together.</summary>
        internal float Thrust { get { float n = 0f; foreach (var p in props) if (p) n += p.GetThrust(); return n; } }
        /// <summary>The automatic conversion is on.</summary>
        public bool Automatic => AutoTilt(tilt);

        ControlInputs inputs;
        object[] joints;
        readonly Transform[] anchors = new Transform[2];
        TurbineEngine[] engines;
        float angle, start, weighed, axis = HoverAxis, leanL, leanR;
        bool begun, failed, led;
        static readonly Dictionary<TiltWingController,Rotors> Owned = new Dictionary<TiltWingController,Rotors>();
        static readonly FieldInfo JointsField = AccessTools.Field(typeof(TiltWingController), "rotatingJoints");
        static readonly AccessTools.FieldRef<object,float> JointAngle =
            AccessTools.FieldRefAccess<float>(JointsField.FieldType.GetElementType(), "currentAngle");
        static readonly AccessTools.FieldRef<ConstantSpeedProp,float> RpmLimit = AccessTools.FieldRefAccess<ConstantSpeedProp,float>("rpmLimit");
        // The switch the native controller obeys. Aircraft.flightAssist is not it: SetFlightAssistToDefault, which the computer pilots call, raises
        // only the event and leaves that field alone.
        static readonly AccessTools.FieldRef<TiltWingController,bool> AutoTilt = AccessTools.FieldRefAccess<TiltWingController,bool>("autoTilt");

        static readonly AccessTools.FieldRef<AeroPart,List<PartJoint>> Hinges = AccessTools.FieldRefAccess<AeroPart,List<PartJoint>>("movingJoints");

        // ---- runtime ----
        void Awake()
        {
            inputs = aircraft.GetInputs();
            Owned[tilt] = this;
            var rows = (Array)JointsField.GetValue(tilt);
            joints = new object[rows.Length];
            for (int i = 0; i < rows.Length; i++) joints[i] = rows.GetValue(i);
            engines = new TurbineEngine[carriers.Length];
            for (int i = 0; i < engines.Length; i++) engines[i] = carriers[i].GetComponent<TurbineEngine>();
            // Everything below indexes these six arrays side by side.
            if (joints.Length != 2 || pylons.Length != 2 || carriers.Length != 2 || hubs.Length != 2 || props.Length != 2 || gimbals.Length != 2
                || !engines[0] || !engines[1] || !props[0] || !props[1] || !gimbals[0] || !gimbals[1])
            {
                failed = true;
                Log.Error($"Rotors: incomplete drive ({joints.Length} joints, {pylons.Length} pylons, {props.Length} rotors); the native tilt drive takes over.");
                return;
            }
            foreach (var p in pylons) p.onApplyDamage += Weaken;
        }
        void OnDestroy()
        {
            Owned.Remove(tilt);
            foreach (var p in pylons) if (p) p.onApplyDamage -= Weaken;
        }

        internal static void InstallHooks(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(TiltWingController), "FixedUpdate"), prefix: new HarmonyMethod(typeof(Rotors), nameof(Drive)));
            AiApproach.InstallHooks(harmony);
            HoverAssist.InstallHooks(harmony);
        }
        // Stock tilt-wings pay one dictionary look-up per physics step.
        static bool Drive(TiltWingController __instance)
        {
            if (!Owned.TryGetValue(__instance, out var own)) return true;
            if (own.failed) return true;
            own.Step();
            return false;
        }

        /// <summary>AutopilotTiltwing.AutoAim flies the aircraft (AiApproach.Brake calls this in every step it does). Good for the next step of the drive only, which takes it
        /// back: whoever runs first in the physics step, the mark is used once, and it is gone when a player or the hover hold takes over.</summary>
        internal void Lead() => led = true;
        /// <summary>AutoAim has the stick in this step.</summary>
        internal bool Led => led;

        void Step()
        {
            bool computer = led;
            led = false;
            if (!begun) Begin();
            float was = angle;
            // aircraft.speed is the speed over the ground or the deck: right for the wheels, wrong for the air loads.
            float dt = Time.fixedDeltaTime, height = aircraft.radarAlt;
            float speed = aircraft.LocalSim ? (aircraft.rb.velocity - aircraft.GetWindVelocity()).magnitude : aircraft.speed;
            bool rolling = height < 1f && aircraft.speed < FlightLimits.GroundSpeed;
            Powered = aircraft.Ignition && (engines[0].IsOperable() || engines[1].IsOperable());
            if (!aircraft.networked) inputs.customAxis1 = HoverAxis;                    // preview in the menus
            else if (aircraft.LocalSim && AutoTilt(tilt)) inputs.customAxis1 = AutoAxis(speed, height, rolling, computer);
            if (aircraft.IsAutoHoverEnabled()) inputs.customAxis1 = HoverAxis;
            axis = Mathf.MoveTowards(axis, inputs.customAxis1, AxisRate * dt);
            Commanded = Limited(ToAngle(axis), speed, height, Powered);
            angle = Mathf.MoveTowards(angle, Commanded, PylonRate * dt);

            float share = Mathf.InverseLerp(CyclicGoneAngle, CyclicFullAngle, angle) * Mathf.InverseLerp(CyclicGoneSpeed, CyclicFullSpeed, speed);
            // Without power the thrust of a raised rotor turns against the shaft: leaning the disc forward would then lift the nose.
            if (!Powered) share *= Mathf.InverseLerp(CyclicDeadAngle, WindmillAngle, angle);
            float stick = rolling && inputs.pitch > 0f ? inputs.pitch * RollingCyclic : inputs.pitch;
            leanL = Mathf.MoveTowards(leanL, Lean(stick, inputs.yaw, share), CyclicRate * dt);
            leanR = Mathf.MoveTowards(leanR, Lean(stick, -inputs.yaw, share), CyclicRate * dt);
            RotorSpeedLimit = SpeedLimit(angle, inputs.throttle, Powered);

            for (int i = 0; i < pylons.Length; i++)
            {
                JointAngle(joints[i]) = angle;
                // A rotor or pylon that has come off is an object of its own and is destroyed later on.
                if (props[i] && gimbals[i])
                {
                    RpmLimit(props[i]) = RotorSpeedLimit;
                    gimbals[i].localRotation = Quaternion.AngleAxis(i == 0 ? leanL : leanR, Vector3.right);
                }
                var pylon = pylons[i];
                if (!pylon || !carriers[i] || pylon.IsDetached() || !pylon.rb) continue;
                if (!anchors[i]) anchors[i] = Anchor(carriers[i], pylon, start, aircraft.simplePhysics);
                // A new joint takes the pose it finds as the angle of its first call, and the pylon still stands at the angle of the last step.
                var made = Hinges(pylon);
                bool fresh = !aircraft.simplePhysics && (made.Count == 0 || !made[0].initialized);
                pylon.SetHingeJoint(0, carriers[i], Spring, Damp, fresh ? was : angle, Strength(pylon), anchors[i], Flight.PositionPasses);     // without the last value both bodies fall back to 8 passes
            }
            // One body: the game sums mass centre and inertia at the spawn and at the merge only. The pylons and rotors move the centre by .18 m between hover and cruise.
            if (aircraft.simplePhysics && aircraft.LocalSim && Mathf.Abs(angle - weighed) > 5f) { weighed = angle; aircraft.RecalcInertiaTensor(); }
        }
        /// <summary>A node on the wing tip at the pivot whose forward axis is the conversion axis. The game writes the pylon angle into its local z and
        /// notes the pose of the pylon against it once, in the first call of SetHingeJoint: the node has to stand at the angle the pylon has now. With all sections in
        /// one body the pylon hangs under the node, and it must do so before the first call turns it.</summary>
        static Transform Anchor(AeroPart carrier, AeroPart pylon, float now, bool merged)
        {
            var frame = new GameObject("MV75_TiltFrame").transform;
            frame.SetParent(carrier.transform, false);
            frame.SetPositionAndRotation(pylon.transform.position, carrier.transform.rotation * Quaternion.LookRotation(Vector3.right, Vector3.up));
            var anchor = new GameObject("MV75_TiltAnchor").transform;
            anchor.SetParent(frame, false);
            anchor.localEulerAngles = new Vector3(0f, 0f, now);
            if (merged) pylon.xform.SetParent(anchor, true);
            return anchor;
        }
        /// <summary>Lean of one disc in degrees. Pitch goes first and yaw gets what is left up to CyclicMax: with both in one limit a full pedal took the nose-up lean of one
        /// rotor away, and with a gun in the nose the computer pilot fell to 60 to 150 degrees nose down in its first turn (verify_hop.py).</summary>
        internal static float Lean(float pitch, float yaw, float share)
        {
            float tip = Mathf.Clamp(pitch * CyclicPitch, -CyclicMax, CyclicMax), room = CyclicMax - Mathf.Abs(tip);
            return (tip + Mathf.Clamp(yaw * CyclicYaw, -room, room)) * share;
        }
        internal static float ToAngle(float axis) =>
            axis < HoverAxis ? AftStop * (1f - axis / HoverAxis) : Forward * (axis - HoverAxis) / (1f - HoverAxis);
        internal static float RollingAxis(float stick)
        {
            stick = Mathf.Clamp(stick, -1f, 1f);
            return HoverAxis + stick * (stick > 0f ? RollingAngle * (1f - HoverAxis) / Forward : HoverAxis);
        }
        internal static float SpeedLimit(float angle, float collective, bool powered)
        {
            return powered ? Mathf.Lerp(HoverRpm, CruiseRpm, Mathf.InverseLerp(60f, 90f, angle))
                : Mathf.Lerp(HoverRpm * (1f - PullRpm * Mathf.Clamp01(collective)), GlideRpm, Mathf.InverseLerp(WindmillAngle, SlowAngle, angle));
        }
        internal static float Limited(float wanted, float speed, float height, bool powered)
        {
            if (!powered && height < LandingHeight) wanted = Mathf.Min(wanted, LandAngle);
            wanted = Mathf.Max(wanted, FlightLimits.AngleFloor(speed));
            return height < FlightLimits.GroundHeight && speed < FlightLimits.GroundSpeed ? Mathf.Min(wanted, FlightLimits.GroundAngle) : wanted;
        }
        /// <summary>The native automatic law (TiltWingController.FixedUpdate) with the speeds of this aircraft: the pylons lead a nose-down
        /// attitude by 4 to 1, then follow airspeed and power.</summary>
        float AutoAxis(float speed, float height, bool rolling, bool computer)
        {
            // On the wheels the stick moves the pylons: RollingAngle forward to taxi or roll, 5 degrees aft to stop.
            if (rolling) return RollingAxis(inputs.pitch);
            if (!Powered) return Mathf.Lerp(HoverAxis, 1f, (speed - GlideStart) / (GlideEnd - GlideStart));
            float noseDown = -TargetCalc.GetAngleOnAxis(aircraft.transform.up, Vector3.up, aircraft.transform.right);
            bool both = engines[0].IsOperable() && engines[1].IsOperable();
            float fast = Mathf.InverseLerp(HoverAssist.EasySpeed, HoverAssist.EasyGoneSpeed, speed);        // the native lead comes back as HoverAssist fades out
            float gone = Mathf.InverseLerp(SlowSpeed, SlowGoneSpeed, speed);
            float slow = HoverAxis + (!computer && HoverAssist.Flies(aircraft)
                ? Mathf.Clamp(Mathf.Lerp(PlayerLead, .04f, fast) * noseDown, -HoverAxis, Mathf.Lerp(PlayerAhead, HoverAxis, fast))
                : computer && both
                ? Mathf.Clamp(Mathf.Lerp(SlowLead, .04f, gone) * noseDown, -HoverAxis, Mathf.Lerp(SlowAhead, HoverAxis, gone))
                : Mathf.Clamp(.04f * noseDown, -HoverAxis, HoverAxis));
            float end = both ? ConvertEnd : ConvertEndOne;
            float share = (speed - ConvertStart) / (end - ConvertStart)
                        + AxisThrottle * Mathf.Clamp(inputs.throttle - .8f, -.3f, .1f) / Mathf.Max(speed / FlightLimits.MaxSpeed, .3f);
            return Mathf.Lerp(slow, 1f, share);
        }

        // First step after the spawn. The prefab is parked with the rotors up. An aircraft that starts in the air at speed gets its pylons
        // turned before the hinges exist, so it does not fall through ten seconds of conversion.
        void Begin()
        {
            begun = true;
            float speed = aircraft.rb.velocity.magnitude;
            // A remote copy reads height 0 here and may not have its axis yet; nothing but the speed tells how it flies.
            if (speed < ConvertStart || (aircraft.LocalSim && aircraft.radarAlt < GroundClear)) return;
            axis = Mathf.Lerp(HoverAxis, 1f, (speed - ConvertStart) / (ConvertEnd - ConvertStart));
            if (!aircraft.LocalSim)
            {
                if (inputs.customAxis1 > HoverAxis) axis = inputs.customAxis1;
                angle = Commanded = Limited(ToAngle(axis), speed, LandingHeight, true);
                return;
            }
            inputs.customAxis1 = axis;
            angle = Commanded = Limited(ToAngle(axis), speed, aircraft.radarAlt, true);
            TurnPylons();
            SetBlades();
        }
        void TurnPylons()
        {
            for (int i = 0; i < pylons.Length; i++)
            {
                if (pylons[i].rb == aircraft.rb) return;
                if (pylons[i].TryGetComponent<HingeJoint>(out _))
                {
                    // Turning a body whose joint exists would tear it. The drive then brings the pylons forward at its own rate.
                    Log.Warn("Rotors: the hinge exists before the first step; the pylons start from rotors up.");
                    angle = Commanded = start = 0f;
                    return;
                }
                start = angle;
                var hinge = pylons[i].transform;
                Vector3 pivot = hinge.position;
                var turn = Quaternion.AngleAxis(start, hinge.right);
                Turn(hubs[i], pivot, turn);
                Turn(pylons[i], pivot, turn);
            }
        }
        // The native pitch loop starts from flat blades and moves PitchRate a second. With the shaft along the airflow flat blades are brakes: up to 10 g and
        // a third of the speed in the first two seconds. So the blades of an air start get the angle that loop would settle at: the helix angle at the
        // reference radius of ApplyForceAndTorque plus the angle of attack the throttle asks for.
        void SetBlades()
        {
            Vector3 air = aircraft.transform.InverseTransformDirection(aircraft.rb.velocity - aircraft.GetWindVelocity());
            float turned = angle * Mathf.Deg2Rad, axial = air.z * Mathf.Sin(turned) + air.y * Mathf.Cos(turned);
            for (int i = 0; i < props.Length; i++)
            {
                float round = Mathf.Max(props[i].RPM, SpeedLimit(angle, 0f, true)) * Mathf.PI / 30f * Radius * .75f;
                SetBlade(i, Mathf.Clamp(Mathf.Atan2(axial, round) * Mathf.Rad2Deg + inputs.throttle * TargetAoA, MinPitch, MaxPitch));
            }
        }
        // FixedUpdate of the rotor turns the blade transforms only by the change of PropPitch. Same signs as there. The blades are looked up once; this can run every step.
        readonly List<ConstantSpeedProp.PropBlade>[] blades = new List<ConstantSpeedProp.PropBlade>[2];
        readonly float[] ways = new float[2];
        void SetBlade(int i, float pitch)
        {
            var p = props[i];
            if (p.PropPitch == pitch) return;
            if (blades[i] == null)
            {
                blades[i] = Read<List<ConstantSpeedProp.PropBlade>>(p, "blades");
                ways[i] = Convert.ToInt32(Field(p, "turnDirection").GetValue(p)) * Convert.ToInt32(Field(p, "pitchDirection").GetValue(p));
            }
            var set = blades[i];
            for (int b = 0; b < set.Count; b++) set[b].SetPitch((pitch - p.PropPitch) * ways[i]);
            p.PropPitch = pitch;
        }
        const float GroundClear = 5f;
        static void Turn(AeroPart part, Vector3 pivot, Quaternion turn)
        {
            var t = part.transform;
            t.SetPositionAndRotation(pivot + turn * (t.position - pivot), turn * t.rotation);
            part.rb.position = t.position;
            part.rb.rotation = t.rotation;
        }

        static float Strength(AeroPart p)
        {
            float floor = p.GetStructuralThreshold();
            return HingeStrength * Mathf.Clamp01((p.hitPoints - floor) / (100f - floor));
        }
        // The hinge is no PartJoint, so AeroPart.ApplyDamage leaves its strength alone. Same rule here.
        void Weaken(UnitPart.OnApplyDamage hit)
        {
            if (!aircraft.LocalSim) return;
            foreach (var p in pylons)
            {
                if (!p || p.IsDetached() || !p.TryGetComponent<HingeJoint>(out var hinge)) continue;
                float strength = Strength(p);
                hinge.breakForce = strength;
                hinge.breakTorque = strength;
            }
        }

        // ---- prefab ----
        static FieldInfo Field(object o, string k) => AccessTools.Field(o.GetType(), k) ?? throw new MissingFieldException(o.GetType().Name, k);
        static void Put(object o, string k, object value) => Field(o, k).SetValue(o, value);
        static T Read<T>(object o, string k) => (T)Field(o, k).GetValue(o);

        /// <summary>Sets up rotors, drive and tilt on the inactive prefab. All parts are level, the shafts point forward (cruise pose).</summary>
        internal static void Install(Aircraft a, Dictionary<string,UnitPart> parts)
        {
            var own = a.gameObject.AddComponent<Rotors>();
            own.aircraft = a;
            own.tilt = a.GetComponent<TiltWingController>();
            string[] sides = { "L", "R" };
            own.pylons = new AeroPart[2]; own.carriers = new AeroPart[2]; own.hubs = new AeroPart[2];
            own.props = new ConstantSpeedProp[2]; own.gimbals = new Transform[2];
            var engines = new GameObject[2];
            var drive = a.GetComponentInChildren<Transmission>(true);
            for (int i = 0; i < 2; i++)
            {
                own.pylons[i] = (AeroPart)parts[Flight.Pylon + sides[i]];
                own.carriers[i] = (AeroPart)parts[Flight.Nacelle + sides[i]];
                own.hubs[i] = (AeroPart)parts[Flight.Hub + sides[i]];
                own.props[i] = Rotor(a, own.hubs[i], i == 0 ? -1 : 1, drive, out own.gimbals[i]);
                engines[i] = Engine(own.carriers[i]);
            }
            foreach (var p in own.props) Put(p, "oppositeCorner", null);        // a second rotor to rebalance exists only on the donor
            Put(drive, "powerSources", engines);
            Put(drive, "governorSmoothing", GovernorSmoothing);

            // Gauges read the angle and its limits from the native controller.
            var rows = Read<Array>(own.tilt, "rotatingJoints");
            var type = rows.GetType().GetElementType();
            var pair = Array.CreateInstance(type, 2);
            for (int i = 0; i < 2; i++)
            {
                var row = rows.GetValue(i);
                Put(row, "part", own.pylons[i]);
                Put(row, "connectedParts", new[] { own.carriers[i] });
                Put(row, "links", Array.CreateInstance(Field(row, "links").FieldType.GetElementType(), 0));
                Put(row, "minAngle", GaugeZero); Put(row, "maxAngle", Forward);
                Put(row, "rotationSpeed", PylonRate);
                Put(row, "yawFactor", 0f); Put(row, "pitchFactor", 0f);
                Put(row, "spring", Spring); Put(row, "damp", Damp); Put(row, "breakStrength", HingeStrength);
                Put(row, "currentAngle", 0f);
                pair.SetValue(row, i);
            }
            Put(own.tilt, "rotatingJoints", pair);
            Put(own.tilt, "tiltTransitionRate", AxisRate);
            HoverAssist.Install(a);

            // Dust and spray ask these objects for the thrust; the component now sits on the gimbals.
            var wash = Read<Array>(a.GetComponentInChildren<Downwash>(true), "downwashSources");
            if (wash.Length != 2) throw new InvalidOperationException($"{wash.Length} downwash sources, 2 expected");
            for (int i = 0; i < 2; i++)
            {
                var source = wash.GetValue(i);
                Put(source, "thrustSourceObject", own.gimbals[i].gameObject);
                Put(source, "castTransform", own.gimbals[i]);
            }
        }

        /// <summary>Call once at the very end of the build, when art and colliders are bound: turns the pylons to rotors up.</summary>
        internal static void Park(Aircraft a)
        {
            foreach (var p in a.GetComponent<Rotors>().pylons) p.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
        }

        static GameObject Engine(AeroPart nacelle)
        {
            var e = nacelle.GetComponent<TurbineEngine>();
            if (!e) throw new InvalidOperationException("No engine on " + nacelle.name);
            e.maxPower = EnginePower;
            e.spoolUpTime = SpoolTime;
            Put(e, "maxFuelConsumption", FuelFlow);
            var keys = new Keyframe[EngineAltitude.Length / 3];
            for (int i = 0; i < keys.Length; i++) keys[i] = new Keyframe(EngineAltitude[3 * i], EngineAltitude[3 * i + 1], EngineAltitude[3 * i + 2], EngineAltitude[3 * i + 2]);
            Put(e, "powerAltitudeCurve", new AnimationCurve(keys));
            Put(e, "criticalParts", new UnitPart[] { nacelle });
            return nacelle.gameObject;
        }

        // The native component moves from the hub to a gimbal node: position = rotor centre, forward = shaft.
        static ConstantSpeedProp Rotor(Aircraft a, AeroPart hub, int side, Transmission drive, out Transform gimbal)
        {
            var old = hub.GetComponentInChildren<ConstantSpeedProp>(true);
            if (!old) throw new InvalidOperationException("No rotor on " + hub.name);
            gimbal = new GameObject("MV75_Gimbal_" + (side < 0 ? "L" : "R")).transform;
            gimbal.gameObject.layer = hub.gameObject.layer;
            gimbal.SetParent(hub.transform, false);
            gimbal.SetPositionAndRotation(a.transform.TransformPoint(Flight.Point(side * HubX, HubStation, HubHeight)), a.transform.rotation);
            var p = gimbal.gameObject.AddComponent<ConstantSpeedProp>();
            foreach (var f in typeof(ConstantSpeedProp).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (f.IsPublic || f.IsDefined(typeof(SerializeField), false)) f.SetValue(p, f.GetValue(old));
            DestroyImmediate(old);

            var spin = Read<GameObject>(p, "hubVisible").transform;
            spin.SetParent(gimbal, false);
            spin.localPosition = Vector3.zero; spin.localRotation = Quaternion.identity; spin.localScale = Vector3.one;
            var disc = Read<MeshFilter>(p, "propDisc").transform;
            disc.localPosition = Vector3.zero; disc.localRotation = Quaternion.identity;
            var sweep = Read<Collider>(p, "propDiscCollider").transform;
            sweep.SetParent(gimbal, false);
            sweep.localPosition = Vector3.zero; sweep.localRotation = Quaternion.identity; sweep.localScale = Vector3.one;

            var blades = Read<List<ConstantSpeedProp.PropBlade>>(p, "blades");
            for (int i = blades.Count - 1; i >= Blades; i--)
            {
                DestroyImmediate(Read<Transform>(blades[i], "transform").gameObject);
                blades.RemoveAt(i);
            }
            for (int i = 0; i < Blades; i++)
            {
                var root = Read<Transform>(blades[i], "transform");
                var tip = Read<Transform>(blades[i], "liftTransform");
                // z = span, y = shaft. The lift frame looks along the turn at zero pitch, its y stays on the shaft.
                var span = Quaternion.AngleAxis(360f / Blades * i, Vector3.forward) * Vector3.up;
                root.SetParent(spin, false);
                root.localPosition = Vector3.zero;
                root.localRotation = Quaternion.LookRotation(span, Vector3.forward);
                root.localScale = Vector3.one;
                tip.SetParent(root, false);
                tip.localPosition = new Vector3(0f, 0f, Radius);
                tip.localRotation = Quaternion.LookRotation(Vector3.right * -side, Vector3.up);
                tip.localScale = Vector3.one;
                Put(blades[i], "mass", BladeKg);
            }
            Put(p, "unitPart", hub);
            Put(p, "transmission", drive);
            Put(p, "turnDirection", Enum.ToObject(Field(p, "turnDirection").FieldType, side));      // as the front pair of the donor: the tops turn outwards
            Put(p, "momentOfInertia", RotorInertia);
            Put(p, "bladeLength", Radius); Put(p, "hubRadius", HubRadius);
            Put(p, "bladeEfficiency", BladeEfficiency); Put(p, "bladeDrag", BladeDrag);
            Put(p, "bladeStrength", BladeStrength); Put(p, "propStrikeTolerance", StrikeTolerance);
            Put(p, "rpmLimit", HoverRpm); Put(p, "nominalPower", NominalPower);
            Put(p, "bladeMinPitch", MinPitch); Put(p, "bladeMaxPitch", MaxPitch);
            Put(p, "targetAOA", TargetAoA); Put(p, "pitchRate", PitchRate);
            Put(p, "differentialControlFactors", new Vector3(0f, 0f, RollFactor));      // x (pitch) has no arm here and would act on the offset of the pylons
            Put(p, "propTorqueLimit", TorqueLimit); Put(p, "hubFriction", HubFriction);
            Put(p, "featherIfPowerLost", false);
            return p;
        }
    }
}
