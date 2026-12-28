using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace B1B
{
    // The stock swing-wing machine on the aircraft root, built by reflection from its own private rows:
    // hinge joint and spring, Mach schedule, player axis, network, HUD gauge and sound are all the game's.
    // SweepGuard adds what the stock machine lacks: interlocks, damage of the hinge itself and fuel transfer.
    internal static partial class Flight
    {
        // Hinge numbers, proven in Source/QA/verify_sweep.py. The game uses BreakStrength raw, as force and as torque.
        internal const float SweepSpring = 4.8e8f, SweepDamp = 2.35e7f, SweepBreak = 6e7f, SweepRate = 4.75f;
        internal const float SweepFrom = .62f, SweepFull = .90f;
        const float SweepDamageTolerance = 1.5f;
        // Area and drag that a panel gains from 15 to 67.5 degrees. The game turns the panel but keeps the whole
        // airspeed on it, so an uncut panel would gain 1/cos of the turn. The glove row is the vortex lift of
        // the long root that is left. It keeps the neutral point ahead, where the real one stays.
        static void SweepRows(Action<string,float,float> row)
        {
            row("wing1_",    -22.0f, -.05f);
            row("wing2_",    -18.5f, -.05f);
            row("wingtip_",   -3.7f, -.02f);
            row("wingRoot_",  24.0f,  .15f);
        }

        static void InstallSweep(Aircraft a, AircraftParameters param, Dictionary<string,UnitPart> parts)
        {
            var root = a.transform;
            var type = typeof(SwingWingController);
            var rotatorType = AccessTools.Inner(type, "RotatorInput") ?? throw new MissingMemberException("SwingWingController.RotatorInput");
            var rowType = AccessTools.Inner(rotatorType, "SweepAeroProperties") ?? throw new MissingMemberException("SweepAeroProperties");
            if (root.GetComponent<SwingWingController>()) throw new InvalidOperationException("Donor already has a swing wing");
            var ctl = root.gameObject.AddComponent<SwingWingController>();
            var guard = root.gameObject.AddComponent<SweepGuard>();
            guard.aircraft = a;
            guard.controller = ctl;
            guard.wings = new AeroPart[2];
            guard.gloves = new AeroPart[2];
            guard.axes = new Vector3[2];
            guard.leaves = new Transform[2];
            guard.jacks = new Transform[2];
            guard.screws = new Transform[2];
            guard.screwSlides = new Vector3[2];
            var rotators = Array.CreateInstance(rotatorType, 2);
            for (int i = 0; i < 2; i++)
            {
                string side = i == 0 ? "L" : "R";
                int sign = i == 0 ? -1 : 1;
                var glove = (AeroPart)parts["wingRoot_" + side];
                var wing = (AeroPart)parts["wing1_" + side];
                if (wing.transform.parent != glove.transform || wing.Joints.Length != 0)
                    throw new InvalidOperationException("The hinge must be the only link of " + wing.name);
                // Both game modes turn the wing by +angle about the anchor's forward axis: down left, up right.
                var hinge = Frame("B1B_SweepHinge_" + side, glove.transform);
                hinge.SetPositionAndRotation(root.TransformPoint(new Vector3(sign * Rig.SweepPivot.x, Rig.SweepPivot.y, Rig.SweepPivot.z)),
                    root.rotation * Quaternion.Euler(sign < 0 ? 90f : -90f, 0f, 0f));
                var anchor = Frame("B1B_SweepHinge_" + side + "b", hinge);

                var rows = new List<object>();
                SweepRows((key, area, drag) =>
                {
                    var target = (AeroPart)parts[key + side];
                    if (target.GetComponent<HighLiftDevice>()) throw new InvalidOperationException("Two owners of the wing area of " + target.name);
                    if (target.WingArea + area <= 0f || target.dragArea + drag <= 0f) throw new InvalidOperationException("Sweep row larger than " + target.name);
                    var row = Activator.CreateInstance(rowType, true);
                    Put(row, "part", target);
                    Put(row, "swingAreaChange", area);
                    Put(row, "swingDragChange", drag);
                    rows.Add(row);
                });
                var table = Array.CreateInstance(rowType, rows.Count);
                for (int k = 0; k < rows.Count; k++) table.SetValue(rows[k], k);

                var r = Activator.CreateInstance(rotatorType, true);
                Put(r, "part", wing);
                Put(r, "criticalParts", new[] { glove });
                Put(r, "connectedParts", new[] { glove });
                Put(r, "anchor", anchor);
                Put(r, "counterRotators", Array.Empty<Transform>());
                Put(r, "solverIterations", PositionPasses);
                Put(r, "minAngle", 0f);
                Put(r, "maxAngle", Rig.SweepMax - Rig.SweepMin);
                Put(r, "rotationSpeed", SweepRate);
                Put(r, "customAxis1Factor", 1f);
                Put(r, "spring", SweepSpring);
                Put(r, "damp", SweepDamp);
                Put(r, "breakStrength", SweepBreak);
                Put(r, "currentAngle", 0f);
                Put(r, "damageTolerance", SweepDamageTolerance);
                Put(r, "sweepAeroProperties", table);
                rotators.SetValue(r, i);

                guard.gloves[i] = glove;
                guard.wings[i] = wing;
                guard.axes[i] = glove.transform.InverseTransformDirection(anchor.forward);
                guard.leaves[i] = RigFrames.Build(root, glove.transform, "B1B_Fairing_" + side);
                string screw = "B1B_SweepScrew_" + side;
                guard.jacks[i] = RigFrames.Build(root, glove.transform, "B1B_SweepJack_" + side);
                guard.screws[i] = RigFrames.Build(root, guard.jacks[i], screw);
                guard.screwSlides[i] = RigFrames.Slide(root, guard.screws[i], screw);
            }
            Put(ctl, "aircraft", a);
            Put(ctl, "rotators", rotators);
            Put(ctl, "lockingControlSurfaces", Array.Empty<ControlSurface>());
            Put(ctl, "forwardMach", SweepFrom);
            Put(ctl, "sweptMach", SweepFull);
            Put(ctl, "axisRemapLower", 0f);
            Put(ctl, "axisRemapUpper", 1f);
            Put(ctl, "displayAngleMin", Rig.SweepMin);
            Put(ctl, "displayAngleMax", Rig.SweepMax);
            Put(ctl, "showHUDStatus", true);
            Put(ctl, "volumeMultiplier", 1f);
            Put(ctl, "volumePitchMinMax", new Vector2(.16f, .8f));
            guard.forward = (AeroPart)parts["fuselage_F"];
            guard.aft = (AeroPart)parts["fuselage_R"];
            guard.forwardTank = guard.forward.GetComponent<FuelTank>();
            guard.aftTank = guard.aft.GetComponent<FuelTank>();
            guard.hub = parts["B1B"];
            guard.hubCentre = guard.hub.transform.Find(Centre) ?? throw new InvalidOperationException("The hub has no mass centre");
            guard.tanks = parts.Values.Select(p => p.GetComponent<FuelTank>()).Where(t => t).ToArray();
            // No pose of leaf, jack and screw here: the art is bound to these nodes later and must find them flush.
            // Airframe.Build poses them after that.

            // Sound and HUD gauge come from the stock swing-wing bomber.
            var bomber = Resources.FindObjectsOfTypeAll<AircraftDefinition>().FirstOrDefault(d => d && d.jsonKey == "FastBomber1");
            if (!bomber || !bomber.unitPrefab) throw new InvalidOperationException("FastBomber1 is not loaded: no wing sweep gauge");
            var stock = bomber.unitPrefab.GetComponent<SwingWingController>();
            Put(ctl, "swingSound", Read<AudioClip>(stock, "swingSound"));
            var hud = UnityEngine.Object.Instantiate(bomber.aircraftParameters.HUDExtras, root.parent, false);
            hud.name = "B1B_HUDExtras";
            SweepIcon.Apply(hud.GetComponentInChildren<WingAngleGauge>(true) ?? throw new InvalidOperationException("No WingAngleGauge in the stock HUD"));
            param.HUDExtras = hud;
        }
    }

    /// <summary>
    /// Interlocks and read-back of the swing wing. Angle is measured on the bodies, not the command. How far the wing may
    /// go back depends on the equivalent airspeed: SpeedSweep and SpeedLimit.
    /// </summary>
    [DefaultExecutionOrder(-20)]
    public sealed class SweepGuard : MonoBehaviour
    {
        internal const float FlapAngle = 2f;            // slats and flaps move only within 2 degrees of full forward
        internal const float SafeMass = 150000f;
        // Furthest sweep at an equivalent airspeed (m/s at 150 t, scaled with sqrt(mass)). Each row is the speed at which
        // the wing at that angle still trims 1.3 g at 12 degrees of alpha, with 1 to 3 m/s in hand (verify_balance.py).
        static readonly float[] SpeedSweep = { 15f, 25f, 35f, 45f, 55f, 67.5f };
        static readonly float[] SpeedLimit = { 126f, 130f, 135f, 141f, 149f, 157f };
        const float SpeedHysteresis = 3f, AngleHysteresis = 1f;
        // Fuel transfer: wanted centre of gravity (station, m) for each sweep, and what the pumps can do.
        static readonly float[] TrimSweep   = { 15f, 25f, 45f, 55f, 67.5f };
        static readonly float[] TrimStation = { 23.75f, 24.38f, 25.22f, 25.34f, 25.14f };
        internal const float PumpRate = 1600f;          // kg/s
        internal const float TankReserve = .06f;        // of its capacity that a body tank keeps

        public Aircraft aircraft;
        public SwingWingController controller;
        public AeroPart[] wings, gloves;
        public Vector3[] axes;                          // hinge axis in the glove's frame
        public Transform[] leaves, jacks, screws;
        public Vector3[] screwSlides;                   // metres at full travel, in the screw's axis frame
        public AeroPart forward, aft;
        public FuelTank forwardTank, aftTank;
        public UnitPart hub;                            // carries every store, and its pivot is not its mass centre
        public Transform hubCentre;
        public FuelTank[] tanks;

        /// <summary>Leading-edge sweep in degrees, 15..67.5, measured from the wing bodies.</summary>
        public float Angle { get; private set; } = Rig.SweepMin;
        public float AngleLeft => Rig.SweepMin + turned[0];
        public float AngleRight => Rig.SweepMin + turned[1];
        /// <summary>Sweep the machine is driving to.</summary>
        public float Commanded => Mathf.Lerp(Rig.SweepMin, Rig.SweepMax, controller.GetSwingPosition());
        /// <summary>1 sound .. 0 jammed at the present angle. Wear of the worse side; both sides share one shaft.</summary>
        public float Condition { get; private set; } = 1f;
        /// <summary>Held at 15 degrees: gear not up, slats or flaps out, or too slow for a swept wing.</summary>
        public bool ForwardLock { get; private set; }
        /// <summary>Furthest sweep that the interlocks and the airspeed allow now, degrees.</summary>
        public float Allowed { get; private set; } = Rig.SweepMin;
        /// <summary>Sweep that the lever or the Mach schedule asks for, before the interlocks.</summary>
        public float Wanted => Mathf.Lerp(Rig.SweepMin, Rig.SweepMax, inputs.customAxis1);
        /// <summary>The interlocks keep the wing ahead of what was asked for.</summary>
        public bool Held => Wanted > Allowed + 1f;
        /// <summary>Slats and flaps are held in because the wing is not fully forward.</summary>
        public bool FlapLock { get; private set; }
        public bool Moving => Mathf.Abs(Commanded - Angle) > .75f && Condition > 0f;
        public bool Lost(int side) => !wings[side] || wings[side].IsDetached();
        /// <summary>0 in .. 1 out, the furthest slat or flap.</summary>
        public float HighLift { get; private set; }
        /// <summary>Strength left in the hinge, 0..1, per side (0 left, 1 right).</summary>
        public float HingeStrength(int side) => strength[side];
        /// <summary>Fuel moved aft of the even distribution, kg (negative = forward).</summary>
        public float FuelShift { get; private set; }
        /// <summary>Centre of gravity as a station in metres aft of the nose, refreshed five times a second.</summary>
        public float CentreStation { get; private set; }
        public float CentreTarget { get; private set; }

        static readonly AccessTools.FieldRef<SwingWingController,SwingWingController.SwingWingMode>
            Mode = AccessTools.FieldRefAccess<SwingWingController,SwingWingController.SwingWingMode>("swingWingMode");
        static readonly AccessTools.FieldRef<SwingWingController,float>
            Lower = AccessTools.FieldRefAccess<SwingWingController,float>("axisRemapLower"),
            Upper = AccessTools.FieldRefAccess<SwingWingController,float>("axisRemapUpper");
        static readonly AccessTools.FieldRef<HighLiftDevice,float>
            Deployed = AccessTools.FieldRefAccess<HighLiftDevice,float>("speedDeployed"),
            Retracted = AccessTools.FieldRefAccess<HighLiftDevice,float>("speedRetracted"),
            Position = AccessTools.FieldRefAccess<HighLiftDevice,float>("position");
        static readonly Type RotatorType = AccessTools.Inner(typeof(SwingWingController), "RotatorInput");
        static readonly AccessTools.FieldRef<object,float> Wear = AccessTools.FieldRefAccess<float>(RotatorType, "condition");

        readonly float[] turned = new float[2], strength = { 1f, 1f }, shown = { -99f, -99f };
        readonly HingeJoint[] joints = new HingeJoint[2];
        object[] rotators;
        HighLiftDevice[] devices;
        UnitPart[] panels;                              // the part of each device
        float[] deployed, retracted, fuelSeen;
        ControlInputs inputs;
        string reason;                                  // why the wing is held, for the message
        float axisSeen, nextWord;
        float burned;                                   // kg used since the spawn, on machines that do not simulate this aircraft
        Vector3[] rest;                                 // level direction of the glove, in the wing's frame at 15 degrees
        Vector3[] zero;                                 // the same direction in the glove's frame
        float next, massNow = SafeMass;

        void Awake()
        {
            rotators = ((Array)AccessTools.Field(typeof(SwingWingController), "rotators").GetValue(controller)).Cast<object>().ToArray();
            inputs = aircraft.GetInputs();
            devices = GetComponentsInChildren<HighLiftDevice>(true);
            panels = devices.Select(d => d.GetComponent<UnitPart>()).ToArray();
            fuelSeen = new float[tanks.Length];
            deployed = devices.Select(d => Deployed(d)).ToArray();
            retracted = devices.Select(d => Retracted(d)).ToArray();
            rest = new Vector3[2];
            zero = new Vector3[2];
            for (int i = 0; i < 2; i++)
            {
                zero[i] = gloves[i].transform.InverseTransformDirection(transform.forward);
                rest[i] = wings[i].transform.InverseTransformDirection(transform.forward);
            }
        }

        void FixedUpdate()
        {
            Measure();
            Leaves();
            Interlocks();
            if (Time.timeSinceLevelLoad < next) return;
            next = Time.timeSinceLevelLoad + .2f;
            Wearing();
            Weigh();
            if (!aircraft.LocalSim || aircraft.disabled) return;
            Pump(.2f);
            Explain();
        }

        // The speed limit of the sweep needs the mass on every machine, or other players see another wing than the pilot.
        // The game burns fuel everywhere but takes its mass off the parts only where the aircraft is simulated.
        void Weigh()
        {
            massNow = aircraft.GetMass();
            if (aircraft.LocalSim) return;
            for (int i = 0; i < tanks.Length; i++)
            {
                if (!tanks[i]) continue;
                float now = tanks[i].fuelMass;
                if (now < fuelSeen[i]) burned += fuelSeen[i] - now;
                fuelSeen[i] = now;
            }
            massNow = Mathf.Max(massNow - burned, .5f * SafeMass);
        }

        /// <summary>Mass centre of the attached parts as a station. The game's own sum takes each part's pivot, which is its
        /// mass centre except on the hub.</summary>
        internal float Station()
        {
            var centre = aircraft.GetCenterOfMass();
            if (hub && hubCentre) centre += (hubCentre.position - hub.transform.position) * (hub.GetMass() / Mathf.Max(aircraft.GetMass(), 1f));
            return Rig.Datum - transform.InverseTransformPoint(centre).z;
        }

        // The lever keeps its setting while the interlocks hold the wing. Say why, once per movement of the lever.
        void Explain()
        {
            float axis = inputs.customAxis1;
            bool moved = Mathf.Abs(axis - axisSeen) > .03f;
            if (moved) axisSeen = axis;
            if (!moved || !Held || Time.timeSinceLevelLoad < nextWord || !GameManager.IsLocalAircraft(aircraft) ||
                Mode(controller) != SwingWingController.SwingWingMode.Manual) return;
            nextWord = Time.timeSinceLevelLoad + 6f;
            SceneSingleton<AircraftActionsReport>.i.ReportText($"Wing sweep held at {Allowed:0}°: {reason}", 4f);
        }

        void Measure()
        {
            int n = 0;
            float sum = 0f;
            for (int i = 0; i < 2; i++)
            {
                if (Lost(i) || !gloves[i]) continue;
                var now = gloves[i].transform.InverseTransformDirection(wings[i].transform.TransformDirection(rest[i]));
                turned[i] = Vector3.SignedAngle(zero[i], now, axes[i]);
                sum += turned[i];
                n++;
            }
            if (n > 0) Angle = Rig.SweepMin + sum / n;
        }

        void Interlocks()
        {
            // A slat jammed out keeps the wing forward. One that was torn off is not in the way any more.
            float most = 0f;
            for (int i = 0; i < devices.Length; i++)
                if (devices[i] && panels[i] && !panels[i].IsDetached()) most = Mathf.Max(most, Position(devices[i]));
            HighLift = most;
            float equivalent = aircraft.speed * Mathf.Sqrt(Mathf.Max(aircraft.airDensity, .01f) / 1.225f) / Mathf.Sqrt(massNow / SafeMass);
            bool gear = aircraft.gearState != LandingGear.GearState.LockedRetracted, slats = most > .02f;
            ForwardLock = gear || slats || equivalent < SpeedLimit[0] + (ForwardLock ? SpeedHysteresis : 0f);
            reason = gear ? "gear not up" : slats ? "slats or flaps out" : "airspeed too low";
            float limit = ForwardLock ? Rig.SweepMin : SpeedAngle(equivalent);
            // Small steps are ignored, so that turbulence does not keep the wing motors running.
            if (Mathf.Abs(limit - Allowed) > AngleHysteresis || limit == Rig.SweepMin || limit == Rig.SweepMax) Allowed = limit;
            // The stock command is InverseLerp(lower, upper, axis). With 1 and 2 it is zero for every axis value; otherwise the
            // upper end is stretched just so far that the command ends at the allowed angle. The pilot's setting stays
            // on the axis and comes back when the limit rises.
            float share = Mathf.InverseLerp(Rig.SweepMin, Rig.SweepMax, Allowed), axis = inputs.customAxis1;
            Lower(controller) = share <= 0f ? 1f : 0f;
            Upper(controller) = share <= 0f ? 2f : axis > share ? axis / share : 1f;

            // The stock device only looks at the sweep command. On the way forward that reads zero long
            // before the wing is out of its slot.
            bool hold = Angle > Rig.SweepMin + FlapAngle;
            if (hold == FlapLock) return;
            FlapLock = hold;
            for (int i = 0; i < devices.Length; i++)
            {
                if (!devices[i]) continue;
                Deployed(devices[i]) = hold ? -2f : deployed[i];
                Retracted(devices[i]) = hold ? -1f : retracted[i];
            }
        }

        /// <summary>Furthest sweep at an equivalent airspeed already divided by sqrt(mass / 150 t).</summary>
        internal static float SpeedAngle(float speed)
        {
            for (int i = 1; i < SpeedLimit.Length; i++)
                if (speed <= SpeedLimit[i]) return Mathf.Lerp(SpeedSweep[i - 1], SpeedSweep[i], Mathf.InverseLerp(SpeedLimit[i - 1], SpeedLimit[i], speed));
            return SpeedSweep[SpeedSweep.Length - 1];
        }

        // The stock machine jams when its glove is beaten up, but its hinge never weakens. Give the joint the
        // same rule as every other link of the aircraft: strength follows the health of both ends.
        void Wearing()
        {
            float worst = 1f;
            for (int i = 0; i < 2; i++)
            {
                if (gloves[i].hitPoints >= 99.99f && wings[i].hitPoints >= 99.99f) Wear(rotators[i]) = 1f;
                worst = Mathf.Min(worst, Wear(rotators[i]));
            }
            Condition = Mathf.Clamp01(worst);
            for (int i = 0; i < 2; i++)
            {
                if (worst <= 0f) Wear(rotators[i]) = 0f;            // one cross shaft: both sides stop together
                if (!joints[i] && !Lost(i)) joints[i] = wings[i].GetComponent<HingeJoint>();
                float now = Share(wings[i], "wing1_") * Share(gloves[i], "wingRoot_");
                if (Mathf.Abs(now - strength[i]) < .001f) continue;
                strength[i] = now;
                if (!joints[i]) continue;
                joints[i].breakForce = joints[i].breakTorque = Flight.SweepBreak * now;
            }
        }
        static float Share(UnitPart part, string key)
        {
            float limit = Flight.Threshold(key);
            return Mathf.Clamp01((part.hitPoints - limit) / (100f - limit));
        }

        // The real aircraft pumps fuel between its fore and aft body tanks to follow the wing. Same here,
        // through the tanks' own meter, so mass and centre of gravity move with it.
        void Pump(float seconds)
        {
            CentreStation = Station();
            // Going forward the pumps lead the wing, going aft they follow it: never a tail-heavy aircraft.
            CentreTarget = Curve(Mathf.Min(Angle, Commanded));
            float front = forwardTank.fuelMass, back = aftTank.fuelMass;
            float share = front + back, even = share * aftTank.FuelCapacity / (forwardTank.FuelCapacity + aftTank.FuelCapacity);
            FuelShift = back - even;
            if (forward.IsDetached() || aft.IsDetached() || forward.hitPoints < 60f || aft.hitPoints < 60f) return;
            float arm = forward.transform.position == aft.transform.position ? 1f
                : Vector3.Distance(forward.transform.position, aft.transform.position);
            float error = CentreTarget - CentreStation;
            if (Mathf.Abs(error) < .02f) return;
            float kg = Mathf.Clamp(error * massNow / arm, -PumpRate * seconds, PumpRate * seconds);
            kg = kg > 0f ? Mathf.Min(kg, Mathf.Min(front - TankReserve * forwardTank.FuelCapacity * share / (forwardTank.FuelCapacity + aftTank.FuelCapacity), aftTank.FuelCapacity - back))
                         : -Mathf.Min(-kg, Mathf.Min(back - TankReserve * aftTank.FuelCapacity * share / (forwardTank.FuelCapacity + aftTank.FuelCapacity), forwardTank.FuelCapacity - front));
            if (Mathf.Abs(kg) < 1f) return;
            forwardTank.UseFuel(kg);
            aftTank.UseFuel(-kg);
        }
        /// <summary>Wanted centre of gravity (m aft of the nose) at a wing angle.</summary>
        internal static float Curve(float angle)
        {
            for (int i = 1; i < TrimSweep.Length; i++)
                if (angle <= TrimSweep[i]) return Mathf.Lerp(TrimStation[i - 1], TrimStation[i], Mathf.InverseLerp(TrimSweep[i - 1], TrimSweep[i], angle));
            return TrimStation[TrimStation.Length - 1];
        }

        // Both nodes follow the turn that the wing body has really made, by the generated tables of Rig.g.cs.
        // Leaf: art is drawn flush, a positive angle droops the outer edge over the empty rear of the slot; it rises
        // ahead of the arriving wing root. Screw: the rod slides out with the horn on the wing nose.
        internal void Leaves()
        {
            for (int i = 0; i < 2; i++)
            {
                if (Mathf.Abs(turned[i] - shown[i]) < .02f) continue;
                shown[i] = turned[i];
                float at = Rig.SweepMin + turned[i];
                if (leaves[i]) leaves[i].localRotation = Quaternion.Euler(LeafDegrees * Follow(Rig.Leaf, at), 0f, 0f);
                if (jacks[i]) jacks[i].localRotation = Quaternion.Euler(Follow(Rig.Jack, at), 0f, 0f);
                if (screws[i]) screws[i].localPosition = screwSlides[i] * Follow(Rig.Screw, at);
            }
        }
        static readonly float LeafDegrees = RigFrames.Row("B1B_Fairing_R").full;
        internal static float Follow(Vector2[] table, float at)
        {
            for (int i = 1; i < table.Length; i++)
                if (at <= table[i].x) return Mathf.Lerp(table[i - 1].y, table[i].y, Mathf.InverseLerp(table[i - 1].x, table[i].x, at));
            return table[table.Length - 1].y;
        }
    }

    /// <summary>The stock HUD gauge prints the lever setting. On the B-1B it prints the wing itself, and HELD while the
    /// interlocks keep it ahead of the lever. The pointer of the gauge still shows the lever.</summary>
    internal static class SweepLabel
    {
        static readonly AccessTools.FieldRef<WingAngleGauge,IWingAngleGauge> Source = AccessTools.FieldRefAccess<WingAngleGauge,IWingAngleGauge>("wingAngleInterface");
        static readonly AccessTools.FieldRef<WingAngleGauge,TMPro.TextMeshProUGUI> Label = AccessTools.FieldRefAccess<WingAngleGauge,TMPro.TextMeshProUGUI>("label");
        static SweepGuard guard;
        static SwingWingController known;
        static string text;
        static int shown = -1;
        internal static void Install(Harmony harmony) =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(WingAngleGauge), nameof(WingAngleGauge.Refresh)), postfix: new HarmonyMethod(typeof(SweepLabel), nameof(Refresh)));
        static void Refresh(WingAngleGauge __instance)
        {
            if (!(Source(__instance) is SwingWingController source) || !source) return;
            if (source != known) { known = source; guard = source.GetComponent<SweepGuard>(); shown = -1; }
            if (!guard) return;
            int now = Mathf.RoundToInt(guard.Angle) * 2 + (guard.Held ? 1 : 0);
            if (now != shown) { shown = now; text = $"WING {guard.Angle:0}°" + (guard.Held ? " HELD" : ""); }
            Label(__instance).text = text;
        }
    }

    /// <summary>B-1B outline for the stock HUD sweep gauge: left half of the body and the left wing.</summary>
    internal static class SweepIcon
    {
        // Half breadth of the fixed airframe (x, station). Checked against shape.py by verify_sweep.py.
        static readonly float[] Body =
        {
            0f,0f, .38f,.85f, .92f,3.4f, 1.18f,6.5f, 1.48f,10f, 1.92f,13.5f, 2.63f,16.5f, 3.69f,19.5f, 4.68f,21.3f,
            4.75f,26f, 5.15f,26f, 5.15f,31.4f, 4.9f,33.75f, 2.0f,33.75f, 1.5f,36.2f, 1.1f,37.6f, 6.5f,43.0f, 6.83f,44.2f, .8f,42.2f, 0f,43.8f
        };
        // Left wing in the pose of zero sweep: distance outboard of the pivot, distance aft of the pivot.
        static readonly float[] Wing = { -1.00f,-1.35f, 0.88f,-1.82f, 2.90f,-1.98f, 9.11f,-1.98f, 16.57f,-1.99f, 17.27f,-1.67f, 17.74f,0.09f, 10.10f,1.71f, 3.42f,3.03f, 1.41f,2.10f, -1.00f,1.30f };

        internal static void Apply(WingAngleGauge gauge)
        {
            Transform Find(string name) => gauge.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name)
                ?? throw new InvalidOperationException("Stock sweep gauge has no " + name);
            var body = (RectTransform)Find("fuselage");
            var wing = (RectTransform)Find("wingIcon");
            // The stock body image is 100 units high. Scale the B-1B's 43.8 m to the same height, then put the
            // pivot, the arc and the wing where they belong at that scale.
            float unit = 100f * body.localScale.y / 44f;
            float right = body.anchoredPosition.x + body.sizeDelta.x * body.localScale.x * .5f;
            float top = body.anchoredPosition.y + body.sizeDelta.y * body.localScale.y * .5f;
            body.GetComponent<Image>().sprite = Draw("B1B_SweepBody", Body, 88, 352, (x, s) => new Vector2(1f - x / 11f, 1f - s / 44f));
            var pivot = new Vector2(right - Rig.SweepPivot.x * unit, top - (Rig.Datum - Rig.SweepPivot.z) * unit);
            ((RectTransform)Find("pivotOffset")).anchoredPosition = pivot;
            ((RectTransform)Find("tiltArc")).anchoredPosition = pivot;
            // 20 x 5 m picture with the pivot 1.5 m from its right and 2 m from its upper edge.
            wing.sizeDelta = new Vector2(20f, 5f) * unit / (wing.localScale.x * wing.parent.localScale.x);
            wing.pivot = new Vector2(18.5f / 20f, 3f / 5f);
            wing.anchoredPosition = Vector2.zero;
            wing.GetComponent<Image>().sprite = Draw("B1B_SweepWing", Wing, 480, 120, (x, s) => new Vector2((18.5f - x) / 20f, (3f - s) / 5f));
        }

        static Sprite Draw(string name, float[] outline, int width, int height, Func<float,float,Vector2> place)
        {
            var p = new Vector2[outline.Length / 2];
            for (int i = 0; i < p.Length; i++)
            {
                var q = place(outline[2 * i], outline[2 * i + 1]);
                p[i] = new Vector2(q.x * width, q.y * height);
            }
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int hits = 0;
                    for (int k = 0; k < 4; k++)
                        if (Inside(p, x + .25f + .5f * (k & 1), y + .25f + .5f * (k >> 1))) hits++;
                    pixels[y * width + x] = new Color32(255, 255, 255, (byte)(hits * 255 / 4));
                }
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(.5f, .5f));
            sprite.name = name;
            return sprite;
        }
        static bool Inside(Vector2[] p, float x, float y)
        {
            bool inside = false;
            for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
                if (p[i].y > y != p[j].y > y && x < (p[j].x - p[i].x) * (y - p[i].y) / (p[j].y - p[i].y) + p[i].x) inside = !inside;
            return inside;
        }
    }
}
