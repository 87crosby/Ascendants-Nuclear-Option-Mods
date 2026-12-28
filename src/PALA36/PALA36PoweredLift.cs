// PALA36PoweredLift: slipstream powered-lift flaps (design.json runtime.components.PALA36PoweredLiftFlap, DESIGN.md 7.4).
//
// Four devices (flap_inner_L, flap_outer_L, flap_inner_R, flap_outer_R). Each flap part carries a native HighLiftDevice
// (the fallback when this runtime is absent: speed schedule + geometric deployedArea). While this feature is active it
// disables that HighLiftDevice and becomes the single writer of the flap state:
//
//   commanded position  Auto: clamp01(1 - max(V - 83, 0) / (118 - 83))         (.schedule, design v1.1/v2.0; alphaFactor 0)
//                       Manual (local player only): ControlInputs.customAxis1 (Custom Axis 1, and Axis Modifier + Throttle,
//                       which native PilotPlayerState folds into customAxis1). Auto -> Manual when customAxis1 moves by more
//                       than 0.002 from the value this runtime last wrote and >= 1 s since the last toggle; Manual -> Auto
//                       after 20 s without a toggle or axis change and V <= 83. AI aircraft are always Auto.
//   sync                In Auto the simulating peer writes the commanded position into customAxis1 every FixedUpdate. That
//                       value is network-synced (AircraftNetworkTransform snapshot -> Aircraft.ApplySetInputs), so remote
//                       peers animate from customAxis1 and agree with the owner (fixes MC-260 B8: this controller runs after
//                       the AI pilot's input writes in the same step, see PALA36AircraftController).
//                       Requirement (visual only): every peer runs this runtime with the same PoweredLift switch. If the owner
//                       runs without it (or with PoweredLift off), customAxis1 carries the native AI's take-off/landing value or
//                       the player's raw axis, and remote peers show those flap positions (no aerodynamics run on remote copies).
//   device position     moves toward the commanded position at 1/s; a device whose flap part, owning wing panel or blowing
//                       nacelle or engine core is detached is non-functional and retracts (asymmetry flagged).
//   wing area           (simulating peer only; aero runs there; design.json 16:14 build) with
//                       r = min((Vw/V)^2 - 1, 3) x pos x (1 - reverser position), Vw = (V + sqrt(V^2 + 2T/(rho A_disc)))/2,
//                       T = max(0, GetThrust - PALA36PropReverse force) of the prop ahead of the flap (net thrust):
//                         flap part  A = A0 + pos x dS_geo + r x (0.30 x S_imm + dS_geo x f_imm)
//                         wing panel   += r x 0.70 x S_imm (delta-applied, removed on restore / flap loss)
//   drag                dragArea supplement pos x DragSupplementFull (2.0469 m2, design v2.0) per device (applied as a delta, so native writers coexist).
//   visuals             the bundle's own HighLiftDevice moving parts (rotate 35 deg + Fowler travel, and the wing-panel
//                       camber liftNormal if authored there) driven through delegates; if the HighLiftDevice does not animate
//                       the owning panel's LiftNormal the runtime applies the -2.5 deg camber rotation itself.
//
// Native facts (rt-work/il): HighLiftDevice private fields aeroPart, speedDeployed, speedRetracted, deployedArea,
// movingParts (private nested MovingPart[] with Animate(float)), partAreaRetracted (set in Start), position;
// AeroPart.GetWingArea/SetWingArea and dragArea are public; the aero job reads them each step only on the simulating peer
// (AeroPart_OnInitialize registers the job only when !remoteSim).
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace PALA36Runtime
{
    public enum PALA36FlapMode { Auto, Manual }

    /// <summary>One powered-lift flap device. Read-only for other modules.</summary>
    public sealed class PALA36FlapDevice
    {
        public int Index { get; internal set; }
        public bool IsLeft => Index < 2;
        public bool IsInner => Index == 0 || Index == 2;
        public string PartName { get; internal set; }
        public AeroPart FlapPart { get; internal set; }
        public AeroPart WingPanel { get; internal set; }
        public UnitPart Nacelle { get; internal set; }
        /// <summary>Engine core behind the flap (PALA36Names.FlapCores), null in bundles without core parts.</summary>
        public UnitPart Core { get; internal set; }
        public PALA36Engine Engine { get; internal set; }
        public HighLiftDevice NativeDevice { get; internal set; }

        /// <summary>Actual (rate-limited) position 0..1.</summary>
        public float Position { get; internal set; }
        /// <summary>Flap visual angle (deg) = position x 35.</summary>
        public float AngleDeg => Position * PALA36Config.PoweredLift.FlapVisualDeg;
        public bool Functional { get; internal set; } = true;
        /// <summary>Capped (Vw/V)^2 - 1 this step (simulating peer).</summary>
        public float SlipstreamFactor { get; internal set; }
        /// <summary>Wing area added over A0 this step (geometric + slipstream), m2 (simulating peer).</summary>
        public float AreaIncrement { get; internal set; }
        public float BaseArea { get; internal set; }

        internal float geometricArea, immersedArea, immersedFraction;
        internal float appliedDrag;
        /// <summary>Slipstream area currently added to the owning wing panel (delta-applied, removed on restore).</summary>
        internal float appliedPanelArea;
        internal float lastAnimated = -1f;
        internal Action<float>[] animators = Array.Empty<Action<float>>();
        /// <summary>The transform each animator writes (HighLiftDevice.MovingPart.transform), checked alive before a restore call.</summary>
        internal Transform[] animatorTargets = Array.Empty<Transform>();
        internal Transform camberTransform;
        internal Quaternion camberBase;
        internal bool camberByRuntime;
        internal bool tookOver;
        internal float nativePositionAtTakeover, nativeDeployedArea;
    }

    public sealed class PALA36PoweredLift : PALA36Feature
    {
        static readonly AccessTools.FieldRef<HighLiftDevice, float> HldPosition = PALA36Reflect.Field<HighLiftDevice, float>("position");
        static readonly AccessTools.FieldRef<HighLiftDevice, float> HldDeployedArea = PALA36Reflect.Field<HighLiftDevice, float>("deployedArea");
        static readonly FieldInfo HldMovingParts = AccessTools.Field(typeof(HighLiftDevice), "movingParts");
        /// <summary>HighLiftDevice.aeroPart (private serialized): the part whose wing area the native device writes. A donor clone
        /// (design.json flap_outer donor "clone:AB-4 ... flap_L (HighLiftDevice kept)") may still point at another part.</summary>
        static readonly AccessTools.FieldRef<HighLiftDevice, AeroPart> HldAeroPart = PALA36Reflect.Field<HighLiftDevice, AeroPart>("aeroPart");

        readonly PALA36FlapDevice[] devices = new PALA36FlapDevice[4];
        bool setupDone, active;
        float lastWrittenAxis = float.NaN;
        float lastToggleTime = -999f, lastAxisChangeTime = -999f;

        public PALA36PoweredLift(PALA36AircraftController owner) : base(owner, "PoweredLift") { }

        public IReadOnlyList<PALA36FlapDevice> Devices => devices;
        public PALA36FlapMode Mode { get; private set; } = PALA36FlapMode.Auto;
        /// <summary>Position the system commands this step (0..1).</summary>
        public float CommandedPosition { get; private set; }
        /// <summary>Speed-schedule position (what Auto would command).</summary>
        public float SchedulePosition { get; private set; }
        public float PositionLeft { get; private set; }
        public float PositionRight { get; private set; }
        public float AngleLeftDeg => PositionLeft * PALA36Config.PoweredLift.FlapVisualDeg;
        public float AngleRightDeg => PositionRight * PALA36Config.PoweredLift.FlapVisualDeg;
        /// <summary>Mean turbine power ratio (drives the slipstream increment through thrust).</summary>
        public float Intensity { get; private set; }
        /// <summary>A mirrored device pair differs in function, or the side positions differ by more than 0.1.</summary>
        public bool Asymmetric { get; private set; }
        /// <summary>True while this runtime owns the flaps (native HighLiftDevices disabled).</summary>
        public bool IsActive => active;
        /// <summary>Raised on the local player's aircraft when the mode toggles (HUD toast hook).</summary>
        public event Action<PALA36PoweredLift, PALA36FlapMode> ModeChanged;

        public override bool Enabled =>
            PALA36Plugin.On(PALA36Plugin.PoweredLift) && (owner.Mode == PALA36SimMode.Local || owner.Mode == PALA36SimMode.Remote);

        // ------------------------------------------------------------------------------------------------------------
        void Setup()
        {
            setupDone = true;
            var parts = owner.Parts;
            bool ok = HldPosition != null && HldDeployedArea != null && HldMovingParts != null && HldAeroPart != null;
            for (int i = 0; i < 4; i++)
            {
                var d = new PALA36FlapDevice
                {
                    Index = i,
                    PartName = PALA36Names.FlapParts[i],
                    FlapPart = parts.FindAero(PALA36Names.FlapParts[i]),
                    WingPanel = parts.FindAero(PALA36Names.FlapWingPanels[i]),
                    Nacelle = parts.Find(PALA36Names.FlapNacelles[i]),
                    Core = parts.Find(PALA36Names.FlapCores[i]),
                    Engine = owner.Propulsion?.GetEngine(PALA36Names.FlapEngineIndex[i]),
                };
                bool inner = d.IsInner;
                d.geometricArea = inner ? PALA36Config.PoweredLift.DeployedAreaInner : PALA36Config.PoweredLift.DeployedAreaOuter;
                d.immersedArea = inner ? PALA36Config.PoweredLift.ImmersedAreaInner : PALA36Config.PoweredLift.ImmersedAreaOuter;
                d.immersedFraction = inner ? PALA36Config.PoweredLift.ImmersedFractionInner : PALA36Config.PoweredLift.ImmersedFractionOuter;
                if (d.FlapPart != null) d.NativeDevice = d.FlapPart.GetComponent<HighLiftDevice>() ?? d.FlapPart.GetComponentInChildren<HighLiftDevice>(true);
                if (d.FlapPart == null || d.NativeDevice == null)
                {
                    PALA36Log.WarnOnce("flap:missing:" + i, $"flap device {PALA36Names.FlapParts[i]}: part or native HighLiftDevice not found; powered lift stays native.");
                    ok = false;
                }
                else if (HldAeroPart != null)
                {
                    // the takeover computes A0 from, and writes the area to, the flap part: the native device must write that part too
                    var target = HldAeroPart(d.NativeDevice);
                    if (target != d.FlapPart)
                    {
                        PALA36Log.WarnOnce("flap:aeropart:" + i, $"flap device {PALA36Names.FlapParts[i]}: its HighLiftDevice writes the wing area of " +
                            $"'{(target != null ? target.name : "null")}', not of the flap part; powered lift stays native. Fix the bundle (HighLiftDevice.aeroPart = the flap part).");
                        ok = false;
                    }
                }
                devices[i] = d;
            }
            if (!ok)
            {
                PALA36Log.WarnOnce("flap:native", "powered-lift runtime not taking over (missing parts or HighLiftDevice members); native HighLiftDevice schedule stays active.");
                return;
            }
            try
            {
                for (int i = 0; i < 4; i++) BuildAnimators(devices[i]);
            }
            catch (Exception e)
            {
                PALA36Log.WarnOnce("flap:animators", "HighLiftDevice moving parts not usable (" + e.Message + "); native flaps stay active.");
                return;
            }
            // take over: disable the native devices and record A0 (retracted area)
            for (int i = 0; i < 4; i++)
            {
                var d = devices[i];
                var hld = d.NativeDevice;
                d.nativePositionAtTakeover = HldPosition(hld);
                d.nativeDeployedArea = HldDeployedArea(hld);
                float a0 = d.FlapPart.GetWingArea() - d.nativePositionAtTakeover * d.nativeDeployedArea;
                d.BaseArea = a0;
                d.Position = d.nativePositionAtTakeover;
                hld.enabled = false;
                d.tookOver = true;
            }
            lastWrittenAxis = float.NaN;
            active = true;
            PALA36Log.Verbose($"{owner.DisplayName}: powered lift active (A0 {devices[0].BaseArea:F2}/{devices[1].BaseArea:F2}/{devices[2].BaseArea:F2}/{devices[3].BaseArea:F2} m2).");
        }

        void BuildAnimators(PALA36FlapDevice d)
        {
            var arr = HldMovingParts.GetValue(d.NativeDevice) as Array;
            var list = new List<Action<float>>();
            var targets = new List<Transform>();
            bool animatesCamber = false;
            Transform liftNormal = d.WingPanel != null ? d.WingPanel.LiftNormal : null;
            if (arr != null)
            {
                foreach (var mp in arr)
                {
                    if (mp == null) continue;
                    var t = mp.GetType();
                    var animate = AccessTools.Method(t, "Animate", new[] { typeof(float) });
                    if (animate == null) throw new MissingMethodException(t.Name, "Animate(float)");
                    list.Add((Action<float>)Delegate.CreateDelegate(typeof(Action<float>), mp, animate));
                    var tf = AccessTools.Field(t, "transform");
                    var target = tf != null ? tf.GetValue(mp) as Transform : null;
                    targets.Add(target);
                    if (liftNormal != null && ReferenceEquals(target, liftNormal)) animatesCamber = true;
                }
            }
            d.animators = list.ToArray();
            d.animatorTargets = targets.ToArray();
            // camber of the owning wing panel: only if the bundle's HighLiftDevice does not already drive that LiftNormal,
            // and never on a part transform itself (AeroPart uses its own transform when no LiftNormal is authored)
            if (!animatesCamber && liftNormal != null && d.WingPanel != null && liftNormal != d.WingPanel.transform && liftNormal.name == PALA36Names.LiftNormal)
            {
                d.camberTransform = liftNormal;
                d.camberBase = liftNormal.localRotation;
                d.camberByRuntime = true;
            }
        }

        // ------------------------------------------------------------------------------------------------------------
        static float Schedule(float speed)
        {
            const float vd = PALA36Config.PoweredLift.SpeedDeployed, vr = PALA36Config.PoweredLift.SpeedRetracted;
            return Mathf.Clamp01(1f - Mathf.Max(speed - vd, 0f) / (vr - vd));
        }

        protected override void FixedStep(float dt)
        {
            if (!setupDone) Setup();
            if (!active) return;
            var a = Aircraft;
            var inputs = a.GetInputs();
            bool local = owner.Mode == PALA36SimMode.Local;
            float now = Time.time;
            float speed = a.speed;
            SchedulePosition = Schedule(speed);

            // ---- command (single writer of customAxis1 on the simulating peer) ---------------------------------------
            if (local)
            {
                float axis = inputs.customAxis1;
                bool manualAllowed = PALA36Plugin.On(PALA36Plugin.PoweredLiftManualOverride) && !owner.IsAI && owner.IsLocalPlayer;
                if (!manualAllowed)
                {
                    if (Mode != PALA36FlapMode.Auto) SetMode(PALA36FlapMode.Auto, now, toast: false);
                }
                else if (!float.IsNaN(lastWrittenAxis))
                {
                    if (Mathf.Abs(axis - lastWrittenAxis) > PALA36Config.PoweredLift.ManualAxisEpsilon)
                    {
                        lastAxisChangeTime = now;
                        if (Mode == PALA36FlapMode.Auto && now - lastToggleTime >= PALA36Config.PoweredLift.ManualToggleMinInterval)
                            SetMode(PALA36FlapMode.Manual, now, toast: true);
                    }
                    if (Mode == PALA36FlapMode.Manual
                        && now - lastToggleTime >= PALA36Config.PoweredLift.AutoReturnDelay
                        && now - lastAxisChangeTime >= PALA36Config.PoweredLift.AutoReturnDelay
                        && speed <= PALA36Config.PoweredLift.SpeedDeployed)
                        SetMode(PALA36FlapMode.Auto, now, toast: true);
                }
                CommandedPosition = Mode == PALA36FlapMode.Manual ? Mathf.Clamp01(axis) : SchedulePosition;
                if (Mode == PALA36FlapMode.Auto) inputs.customAxis1 = CommandedPosition;
                lastWrittenAxis = inputs.customAxis1;
            }
            else
            {
                // remote copy: follow the owner's synced value
                CommandedPosition = Mathf.Clamp01(inputs.customAxis1);
            }

            // ---- devices ---------------------------------------------------------------------------------------------
            float rho = Mathf.Max(a.airDensity, 0.01f);
            float v = Mathf.Max(speed, PALA36Config.PoweredLift.SlipstreamMinSpeed);
            float sumL = 0f, sumR = 0f; int nL = 0, nR = 0;
            bool functionalMismatch = false;
            for (int i = 0; i < devices.Length; i++)
            {
                var d = devices[i];
                if (d == null || !d.tookOver) continue;
                bool flapGone = d.FlapPart == null || d.FlapPart.IsDetached();
                bool functional = !flapGone
                    && (d.WingPanel == null || !d.WingPanel.IsDetached())
                    && (d.Nacelle == null || !d.Nacelle.IsDetached())
                    && (d.Core == null || !d.Core.IsDetached());
                if (functional != d.Functional)
                {
                    d.Functional = functional;
                    if (!functional) PALA36Log.Verbose($"{owner.DisplayName}: flap device {d.PartName} lost a critical part -> retracted.");
                }
                if (flapGone) { if (local) RemovePanelArea(d); continue; }   // debris: leave the flap alone, take its share off the panel
                float target = d.Functional ? CommandedPosition : 0f;
                d.Position = Mathf.MoveTowards(d.Position, target, PALA36Config.PoweredLift.DeploymentRate * dt);

                if (Mathf.Abs(d.Position - d.lastAnimated) > 1e-4f)
                {
                    for (int k = 0; k < d.animators.Length; k++) d.animators[k](d.Position);
                    if (d.camberByRuntime && d.camberTransform != null)
                        d.camberTransform.localRotation = d.camberBase * Quaternion.Euler(PALA36Config.PoweredLift.WingCamberDeg * d.Position, 0f, 0f);
                    d.lastAnimated = d.Position;
                }

                if (local)
                {
                    // design.json PALA36PoweredLiftFlap.slipstream_increment (16:14 build):
                    //   T  = net thrust of this side's prop (GetThrust minus the PALA36PropReverse force),
                    //   r  = min((Vw/V)^2 - 1, 3) x position x (1 - reverser position),
                    //   panel part += r x 0.70 x S_imm, flap part += pos x dS + r x (0.30 x S_imm + dS x f_imm)
                    float slip = 0f, reverse = 0f;
                    var e = d.Engine;
                    if (d.Functional && e != null && e.Prop != null && e.PropOperable)
                    {
                        reverse = Mathf.Clamp01(e.ReversePosition);
                        float t = Mathf.Max(0f, e.Prop.GetThrust() - Mathf.Max(0f, e.ReverseForce));
                        if (t > 0f)
                        {
                            float vj = Mathf.Sqrt(v * v + 2f * t / (rho * PALA36Config.PoweredLift.PropDiscArea));
                            float vw = 0.5f * (v + vj);
                            float ratio = vw / v;
                            slip = Mathf.Min(ratio * ratio - 1f, PALA36Config.PoweredLift.SlipstreamRatioCap);
                        }
                    }
                    float r = slip * d.Position * (1f - reverse);
                    float share = PALA36Config.PoweredLift.PanelSlipstreamShare;
                    float flapInc = d.Position * d.geometricArea + r * ((1f - share) * d.immersedArea + d.geometricArea * d.immersedFraction);
                    float panelInc = d.WingPanel != null ? r * share * d.immersedArea : 0f;
                    if (d.WingPanel == null) flapInc += r * share * d.immersedArea;   // no panel: keep the total on the flap
                    d.SlipstreamFactor = slip;
                    d.AreaIncrement = flapInc + panelInc;
                    d.FlapPart.SetWingArea(d.BaseArea + flapInc);
                    if (d.WingPanel != null && !d.WingPanel.IsDetached())
                    {
                        // delta write: the panel's own area (and any other writer) is preserved
                        d.WingPanel.SetWingArea(d.WingPanel.GetWingArea() + panelInc - d.appliedPanelArea);
                        d.appliedPanelArea = panelInc;
                    }
                    float drag = d.Position * PALA36Config.PoweredLift.DragSupplementFull;
                    d.FlapPart.dragArea += drag - d.appliedDrag;
                    d.appliedDrag = drag;
                }

                if (d.IsLeft) { sumL += d.Position; nL++; } else { sumR += d.Position; nR++; }
            }
            for (int p = 0; p < 2; p++)
            {
                var l = devices[p]; var r = devices[p + 2];
                if (l != null && r != null && l.Functional != r.Functional) functionalMismatch = true;
            }
            PositionLeft = nL > 0 ? sumL / nL : 0f;
            PositionRight = nR > 0 ? sumR / nR : 0f;
            Asymmetric = functionalMismatch || Mathf.Abs(PositionLeft - PositionRight) > PALA36Config.PoweredLift.AsymmetryPositionDelta;
            Intensity = owner.Propulsion != null ? owner.Propulsion.MeanPowerRatio : 0f;
        }

        void SetMode(PALA36FlapMode mode, float now, bool toast)
        {
            if (Mode == mode) return;
            Mode = mode;
            lastToggleTime = now;
            if (mode == PALA36FlapMode.Manual) lastAxisChangeTime = now;
            if (toast && owner.IsLocalPlayer)
            {
                try
                {
                    var report = SceneSingleton<AircraftActionsReport>.i;
                    if (report != null) report.ReportText(mode == PALA36FlapMode.Manual ? "Powered lift: MANUAL" : "Powered lift: AUTO", PALA36Config.PoweredLift.ModeToastSeconds);
                }
                catch (Exception e) { PALA36Log.WarnOnce("flap:toast", "mode toast failed: " + e.Message); }
            }
            try { ModeChanged?.Invoke(this, mode); }
            catch (Exception e) { PALA36Log.WarnOnce("flap:modeevent", "a ModeChanged subscriber threw: " + e.Message); }
        }

        protected internal override void OnModeChanged(PALA36SimMode previous, PALA36SimMode current)
        {
            if (current == PALA36SimMode.Preview) { RestoreNative(); return; }
            if (!active) return;
            // simulating peer <-> remote: aero contributions only exist on the simulating peer
            if (current != PALA36SimMode.Local)
            {
                for (int i = 0; i < devices.Length; i++)
                {
                    var d = devices[i];
                    if (d == null || !d.tookOver || d.FlapPart == null) continue;
                    d.FlapPart.SetWingArea(d.BaseArea + d.Position * d.geometricArea);
                    d.FlapPart.dragArea -= d.appliedDrag; d.appliedDrag = 0f;
                    RemovePanelArea(d);
                    d.AreaIncrement = d.Position * d.geometricArea; d.SlipstreamFactor = 0f;
                }
                if (Mode != PALA36FlapMode.Auto) SetMode(PALA36FlapMode.Auto, Time.time, toast: false);
                lastWrittenAxis = float.NaN;
            }
        }

        /// <summary>
        /// Feature off / failure / plugin unload: hand the flaps back to the native HighLiftDevices.
        /// R-1 hardening (QA r1: "PoweredLift dispose failed: " with an empty message at mission unload, 2 of 13 runs, old build).
        /// Most likely cause (not proven; QA r2 saw it in none of 17 runs once teardown stopped calling this): the old despawn path ran
        /// this restore while the scene unloaded, and the HighLiftDevice moving-part animators (Transform setters, called without a
        /// Unity null check) or the HighLiftDevice.enabled setter reached objects whose native side was already destroyed - a Unity
        /// player then throws a NullReferenceException without a message. Now: aircraft teardown never calls this
        /// (PALA36Feature.Dispose(false)); application quit and an already destroyed aircraft are downgraded to teardown
        /// (PALA36AircraftController.DisposeAll); every native write below is guarded by a Unity null check; each device is restored
        /// on its own (one torn-down device never blocks the others); a failure logs the full exception once.
        /// </summary>
        protected override void RestoreNative()
        {
            if (!active) return;
            active = false;
            for (int i = 0; i < devices.Length; i++)
            {
                var d = devices[i];
                if (d == null || !d.tookOver) continue;
                d.tookOver = false;
                try { RestoreDevice(d); }
                catch (Exception e) { WarnFull("flap:restore:" + i, $"PoweredLift restore of {d.PartName} failed (other devices continue)", e); }
            }
            PALA36Log.Verbose($"{owner.DisplayName}: powered lift returned to the native HighLiftDevices.");
        }

        static void RestoreDevice(PALA36FlapDevice d)
        {
            RemovePanelArea(d);
            bool deviceAlive = d.NativeDevice != null;   // Unity null check: false once the component is destroyed
            if (d.FlapPart != null)
            {
                d.FlapPart.dragArea -= d.appliedDrag;
                d.appliedDrag = 0f;
                // native continues from its own (frozen) position: give it the matching geometric area
                float hldPos = deviceAlive && HldPosition != null ? HldPosition(d.NativeDevice) : 0f;
                d.FlapPart.SetWingArea(d.BaseArea + hldPos * d.nativeDeployedArea);
                for (int k = 0; k < d.animators.Length; k++)
                {
                    var target = k < d.animatorTargets.Length ? d.animatorTargets[k] : null;
                    if (target == null) continue;   // moving-part transform destroyed (or never set): nothing to pose
                    d.animators[k](hldPos);
                }
            }
            else d.appliedDrag = 0f;
            if (d.camberByRuntime && d.camberTransform != null) d.camberTransform.localRotation = d.camberBase;
            if (deviceAlive) d.NativeDevice.enabled = true;
        }

        /// <summary>Take the slipstream share back off the owning wing panel (delta, so other writers are preserved).</summary>
        static void RemovePanelArea(PALA36FlapDevice d)
        {
            if (d == null || d.appliedPanelArea == 0f) return;
            if (d.WingPanel != null) d.WingPanel.SetWingArea(d.WingPanel.GetWingArea() - d.appliedPanelArea);
            d.appliedPanelArea = 0f;
        }

        /// <summary>Re-evaluate the feature switch at runtime (e.g. after a config change): returns flaps to native when off.</summary>
        public void ApplySwitch()
        {
            if (!PALA36Plugin.On(PALA36Plugin.PoweredLift)) RestoreNative();
            else if (!active) setupDone = false;
        }
    }
}
