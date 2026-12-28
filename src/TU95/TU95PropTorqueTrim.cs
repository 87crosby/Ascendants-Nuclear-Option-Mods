// TU95PropTorqueTrim (CI-109 lead ruling L79; ported in Tu-95 R1a). Tu-95 change: the torque is the SUM over all 8 discs (each disc's
// native blade torque capped by its own prop body's angular-velocity cap, then summed per physics step; the term is computed from the
// completed sum of the previous step). With route B contra discs (opposite hands, equal halves, mirrored per side) the sum is near zero,
// so the trim is near zero by construction (task: 'contra: near-zero trim'); it stays as a safety net for an asymmetric failure (one disc
// blade-damaged) and as telemetry. Control powers are Tu-95 PROVISIONAL estimates (TU95Config.PropTorqueTrim). CI-109 text: a prop torque trim for the player and the AI. A
// post-FBW roll / yaw feed-forward that cancels the native blade torque the airframe receives, so the Tu-95 no longer rolls left with the
// stick neutral (user request 2026-11-25). Cause (b5 roll lane + skeptic, model validated against 31 in-game chunks to 0.007 aileron): the
// prop blade torque on the airframe (63-92 % with power; capped near 7.96 kN m, L71) plus the native hub couple (sideslip -> dihedral; 81-94 %
// at idle) against a native FBW roll trim limited to the COIN donor's 0.05 aileron (ControlsFilter.cs:288-298, pinned at +0.05 in every run).
//
// Native facts (decompiled Assembly-CSharp babdd626, read only; file:line):
//   * ConstantSpeedProp.FixedUpdate (ConstantSpeedProp.cs:698-763): forceAndTorque.Clear() (:724); every PropBlade.ApplyForceAndTorque adds
//     its force and the torque Cross(f, -(liftPos - hubPos) x 0.75) (ForceAndTorque.cs:9-13); the imbalance force of a struck prop adds no
//     torque (:745); engineTorque is zeroed at :749 before the apply, so the torque the native puts on the spinner body is exactly
//     forceAndTorque.torque, and only when aircraft.LocalSim (:758-761). The spinner body's angular speed is clamped by PhysX to
//     Rigidbody.maxAngularVelocity each step, so the torque the airframe can receive through the spinner joint per step is capped near
//     I_ax x maxAngularVelocity / fixedDeltaTime (L71; measured 7990-8017 N m at the joint, read back 9.475 kg m2 x 14 rad/s / (1/60 s)).
//     The skeptic's correction: the clamp acts on the angular-velocity VECTOR, so every torque component scales by min(1, cap / |T|).
//   * Aircraft.FilterInputs (Aircraft.cs:1607-1618) -> ControlsFilter.Filter (:954-973; FBW skipped below minSpeed 25 m/s) ->
//     FlyByWire.Filter (:220-299): roll output = Lerp(cmd, 0.2 x num7, remap) + rollTrim x remap (:297-298), yaw output =
//     clamp(-(yawTightness x remap x (w_y - cmd)), -1, 1) (:280-286). The FBW state integrates the PRE-filter command and w (rollTrim :288-291),
//     never the post-filter value, so a postfix term does not feed back into the FBW. Every pilot rewrites the inputs before FilterInputs
//     (PilotPlayerState.cs:65-68 PlayerAxisControls; AutopilotPlane.AutoAim :122 after ForwardFlightController.ApplyInputs), so the term is
//     added once per call and never accumulates.
// Rule (TU95 only; LocalSim complex physics; player and AI; switch [Features] PropTorqueTrim, default = design
// runtime.components.PropTorqueTrim.enabled). Per physics step, from the ConstantSpeedProp.FixedUpdate postfix the L64 force point already owns
// (one hook per prop step, the same forceAndTorque FieldRef):
//   T = forceAndTorque.torque (world); cap = I_ax x spinner.maxAngularVelocity / Time.fixedDeltaTime with I_ax the spinner inertia about the
//   prop axis (TU95ReadbackLogic, as TU95PhysicsReadback computes it), read every step; Tc = T x min(1, cap / |T|);
//   Tz = Tc . aircraft forward (> 0 = left-roll moment), Ty = Tc . aircraft up (< 0 = nose-left);
//   qbar = 0.5 x airDensity x |rb.velocity - wind|^2 (the wind-corrected airspeed of the L70 assist / AIPilotTakeoffState.cs:95), floored 1 Pa;
//   raw roll = clamp(Tz / (RollPowerM3 x qbar), +-RollClamp), raw yaw = clamp(-Ty / (YawPowerM3 x qbar), +-YawClamp);
//   filtered = first-order low-pass of the raw terms (time constant LowPassS, exact discrete gain 1 - exp(-dt / tau); L79 "roll += clamp(..)
//   ... through a first-order low-pass"; the same law as the design take-off model takeoff_roll.TorqueTrim and the QA twin prop_trim.TrimLaw),
//   seeded with the first sample (an air spawn starts trimmed); a throttle slam still gives a brief swing while the steady roll is cancelled;
//   roll term = w x filtered roll, yaw term = wy x filtered yaw; w = the roll handover weight (design handover: mode "ias" / speedGate =
//   Ramp(IAS; start, end), on through the take-off roll; radarAltFade = min(Ramp(IAS), Ramp(radarAlt)); slew-limited when the design gives one);
//   wy = the yaw handover weight (fix-b5 B1 / D71: design handover.yaw, the same law ids, ramp and slew; 'ias' [45, 55] m/s), so the yaw term
//   is off while the tailwheel carries load on the take-off roll and the landing roll-out: in this native the yaw input also steers the
//   tailwheel (LandingGear.cs:718-724, yaw x steeringLock -30) and adds clamp01(yaw x 0.3) right-main brake for 3 < groundSpeed < 30
//   (LandingGear.cs:551-553). Without handover.yaw the generator gives wy the roll handover (the 8b64c65e law).
//   The design text (PropTorqueTrim.filter) and both gate models (takeoff_roll.TorqueTrim, the QA twin prop_trim.TrimLaw) filter the clamped
//   terms, as here (review b5 m5: the earlier note about a filter before the division described a superseded design candidate).
// Skips (design 1.7 PropTorqueTrim.scope): switch off, design absent, not LocalSim, no body, merged (simple-physics) body -> reset, nothing
// applied (the filter re-seeds on recovery); prop inoperable, prop part detached, non-finite values -> the measured term is 0 and the filtered
// term decays to 0 over the low-pass (no aileron step).
// Aircraft.FilterInputs postfix at [HarmonyPriority(Priority.HigherThanNormal)] = 500: after the native FBW, BEFORE the L70 AI take-off
// assist (TU95Patch_AiTakeoffAssist, Normal 400; at full authority it replaces the roll, its "native" roll then includes this term) and the
// D25 ground pitch clamp (Normal; pitch only). Harmony runs postfixes by descending priority, then by registration (HarmonyX 2.9 PatchSorter;
// verified on the real Aircraft.FilterInputs by tools\harmony-order). roll = clamp(roll + RollTerm, -1, 1), yaw = clamp(yaw + YawTerm, -1, 1);
// pitch, throttle, brake and the native physics are never touched.
// Logs (prefix TU95:): one line on the first application (state, torque, cap, terms, law, handover), one summary 60 s later (or at teardown /
// switch off). QA reflection: TU95AircraftController.Get(a).PropTorqueTrim (RollFf / YawFf = the applied terms, aliases roll_ff / yaw_ff;
// properties below) and the static session totals. No allocation on the per-step paths (LastSkip from an interned table; log strings only
// behind the once flags); dll-check R12 scans the IL for box / constrained.
using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace TU95Runtime
{
    public sealed class TU95PropTorqueTrim : TU95Feature
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        /// <summary>Props of owned Tu-95s (the shared FixedUpdate postfix reads only Count for every other prop in the game).</summary>
        static readonly Dictionary<ConstantSpeedProp, TU95PropTorqueTrim> registry = new Dictionary<ConstantSpeedProp, TU95PropTorqueTrim>();
        internal static int RegistryCount => registry.Count;

        // ---- session totals (QA reads by reflection) ---------------------------------------------------------------------------------
        public static long TotalCaptureSteps { get; private set; }
        public static long TotalAppliedSteps { get; private set; }
        public static long TotalSkippedSteps { get; private set; }

        readonly List<ConstantSpeedProp> props = new List<ConstantSpeedProp>();
        readonly Dictionary<ConstantSpeedProp, UnitPart> partOf = new Dictionary<ConstantSpeedProp, UnitPart>();
        // per-step accumulation over the discs (finalized when the first disc of the next step arrives)
        float accTime = -1f, accTn, accCapMin = float.PositiveInfinity, accScaleMin = 1f, accIax = float.NaN, accWmax = float.NaN;
        Vector3 accT; int accDiscs, accOperable; bool accBodies = true, accSplit = true, accNonFinite;

        bool engageLogged, summaryLogged, offLogged;
        float lastApplyTime = -1f;
        double sumRoll, sumYaw;
        readonly bool[] skipLogged = new bool[16];

        // ---- per aircraft (QA: TU95AircraftController.Get(a).PropTorqueTrim) --------------------------------------------------------
        /// <summary>The last capture left a term to apply (measured, or decaying after the prop stopped); false after a reset.</summary>
        public bool Active { get; private set; }
        /// <summary>The low-pass and the handover weight hold a value (seeded by the first capture after a reset).</summary>
        public bool Seeded { get; private set; }
        /// <summary>The roll input the FilterInputs postfix adds this step: Weight x RollFfFiltered (right roll +).</summary>
        public float RollFf { get; private set; }
        /// <summary>The yaw input the FilterInputs postfix adds this step: YawWeight x YawFfFiltered (nose right +; fix-b5 B1).</summary>
        public float YawFf { get; private set; }
        /// <summary>QA alias of RollFf (L79 brief name).</summary>
        public float roll_ff => RollFf;
        /// <summary>QA alias of YawFf (L79 brief name).</summary>
        public float yaw_ff => YawFf;
        /// <summary>This step's clamped term before the low-pass (telemetry: the throttle-slam swing is RollFfRaw - RollFfFiltered).</summary>
        public float RollFfRaw { get; private set; }
        public float YawFfRaw { get; private set; }
        /// <summary>The low-passed clamped terms, before the handover weight.</summary>
        public float RollFfFiltered { get; private set; }
        public float YawFfFiltered { get; private set; }
        /// <summary>Handover weight after the slew (0..1) and its target this step.</summary>
        public float Weight { get; private set; }
        public float WeightTarget { get; private set; }
        /// <summary>fix-b5 B1 (D71): the yaw term's handover weight after the slew (0..1; design handover.yaw) and its target this step.</summary>
        public float YawWeight { get; private set; }
        public float YawWeightTarget { get; private set; }
        /// <summary>|T| of the native blade torque before the cap (N m), the per-step cap (N m), the scale min(1, cap / |T|) and its inputs.</summary>
        public float TorqueNativeNm { get; private set; }
        public float TorqueCapNm { get; private set; } = float.NaN;
        public float CapScale { get; private set; } = 1f;
        public float SpinnerAxialInertia { get; private set; } = float.NaN;
        public float SpinnerMaxAngularVelocity { get; private set; } = float.NaN;
        /// <summary>Capped torque components (N m): Tz about the aircraft forward axis (&gt; 0 = left-roll moment), Ty about the up axis (&lt; 0 = nose left).</summary>
        public float TorqueAxialNm { get; private set; }
        public float TorqueYawNm { get; private set; }
        /// <summary>Dynamic pressure (Pa) from the wind-corrected airspeed, that airspeed (m/s) and the radar altitude (m) of the last capture.</summary>
        public float Qbar { get; private set; }
        public float Ias { get; private set; }
        public float RadarAlt { get; private set; }
        public float LastCaptureTime { get; private set; } = -1f;
        public string LastSkip { get; private set; } = "NotRunYet";
        // counters
        public long CaptureSteps { get; private set; }
        public long MeasuredSteps { get; private set; }
        public long SkippedSteps { get; private set; }
        public long DecaySteps { get; private set; }
        public long CappedSteps { get; private set; }
        public long RollClampSteps { get; private set; }
        public long YawClampSteps { get; private set; }
        public long AppliedSteps { get; private set; }
        public long StaleSkips { get; private set; }
        /// <summary>FilterInputs calls in the same physics step after the first (telemetry; each call adds the term to freshly filtered inputs).</summary>
        public long MultiCallSteps { get; private set; }
        public float MaxAbsRollFf { get; private set; }
        public float MaxAbsYawFf { get; private set; }
        public float MaxAbsTorqueAxialNm { get; private set; }
        public float MaxTorqueNativeNm { get; private set; }
        public float LastRollNative { get; private set; }
        public float LastRollOut { get; private set; }
        public float LastYawNative { get; private set; }
        public float LastYawOut { get; private set; }
        public float FirstApplyTime { get; private set; } = -1f;
        public bool EngageLogged => engageLogged;
        public bool SummaryLogged => summaryLogged;
        /// <summary>Discs this feature reads (Tu-95: 8) and the discs summed in the last finalized step.</summary>
        public int DiscCount => props.Count;
        public int LastDiscsSummed { get; private set; }

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = TU95Plugin.BindSwitch("Features", "PropTorqueTrim", TU95Config.PropTorqueTrim.DefaultOn,
                "Tu-95 only (L79): after the native FBW the roll / yaw inputs get a trim that follows the prop blade torque on the airframe " +
                "(roll += clamp(Tz / (" + F(TU95Config.PropTorqueTrim.RollPowerM3) + " x qbar), +-" + F(TU95Config.PropTorqueTrim.RollClamp) +
                "), yaw += clamp(-Ty / (" + F(TU95Config.PropTorqueTrim.YawPowerM3) + " x qbar), +-" + F(TU95Config.PropTorqueTrim.YawClamp) + "), low-passed " +
                F(TU95Config.PropTorqueTrim.LowPassS) + " s), so the aircraft holds wings level with the stick neutral. Player and AI. Native physics and FBW " +
                "unchanged. Off = native (the 0.1.3 constant left roll).");
        }

        public TU95PropTorqueTrim(TU95AircraftController owner) : base(owner, "PropTorqueTrim")
        {
            EnsureInitialized();
            for (int i = 0; i < TU95Names.EngineCount; i++)
                foreach (var prop in owner.Parts.FindComponents<ConstantSpeedProp>(TU95Names.EnginePropKeys[i]))
                {
                    if (prop == null) continue;
                    var part = TU95PropForcePoint.UnitPartField != null ? TU95PropForcePoint.UnitPartField(prop) : null;
                    if (part == null) part = owner.Parts.Find(TU95Names.EnginePropKeys[i]);
                    props.Add(prop); partOf[prop] = part; registry[prop] = this;
                }
            if (props.Count == 0) TU95Log.WarnOnce("ptt:noprop", "prop torque trim: no ConstantSpeedProp on the prop parts; no trim.");
        }

        /// <summary>The controller step only times the summary line; the work is in Capture (prop FixedUpdate) and Apply (FilterInputs).</summary>
        public override bool Enabled => !summaryLogged && FirstApplyTime >= 0f;

        internal static string F(float v) => float.IsNaN(v) ? "NaN" : float.IsInfinity(v) ? (v > 0 ? "inf" : "-inf") : v.ToString("0.###", CultureInfo.InvariantCulture);

        // ================================================================================================================================
        // Physics side: once per prop physics step, from the ConstantSpeedProp.FixedUpdate postfix (TU95Patch_PropForcePoint)
        // ================================================================================================================================
        internal static void After(ConstantSpeedProp p)
        {
            if (registry.TryGetValue(p, out var f)) f.CaptureNative(p);
        }

        internal void CaptureNative(ConstantSpeedProp p)
        {
            if (Failed) return;
            try
            {
                if (accTime != Time.fixedTime)
                {
                    if (accDiscs > 0) Capture();
                    accTime = Time.fixedTime; accT = Vector3.zero; accTn = 0f; accCapMin = float.PositiveInfinity; accScaleMin = 1f;
                    accDiscs = 0; accOperable = 0; accBodies = true; accSplit = true; accNonFinite = false;
                }
                AddDisc(p);
            }
            catch (Exception e) { Fail(e); }
        }

        /// <summary>One disc's native blade torque, capped by its own prop body's per-step angular-velocity cap (L71 vector cap), into the sum.
        /// An inoperable / detached disc contributes nothing (its native torque is not applied either).</summary>
        void AddDisc(ConstantSpeedProp p)
        {
            var a = Aircraft;
            accDiscs++;
            partOf.TryGetValue(p, out var part);
            Rigidbody spin = part != null ? part.rb : null;
            Rigidbody root = a != null ? a.rb : null;
            if (spin == null || root == null) { accBodies = false; return; }
            if (ReferenceEquals(spin, root) || a.simplePhysics) { accSplit = false; return; }
            if (!p.IsOperable() || part.IsDetached()) return;
            var ftRef = TU95PropForcePoint.ForceField;
            if (ftRef == null) { accNonFinite = true; return; }
            float dt = Time.fixedDeltaTime;
            Vector3 t = ftRef(p).torque;
            Vector3 aLocal = Quaternion.Inverse(spin.rotation * spin.inertiaTensorRotation) * p.transform.forward;
            Vector3 it = spin.inertiaTensor;
            float iax = TU95ReadbackLogic.AxialInertia(it.x, it.y, it.z, aLocal.x, aLocal.y, aLocal.z);
            float wmax = spin.maxAngularVelocity;
            float cap = TU95ReadbackLogic.TorqueCap(iax, wmax, dt);
            float scale = TU95PropTorqueTrimLogic.CapScale(t.x, t.y, t.z, cap);
            if (float.IsNaN(scale)) { accNonFinite = true; return; }
            accT += t * scale; accTn += t.magnitude; accOperable++;
            if (cap < accCapMin) accCapMin = cap;
            if (scale < accScaleMin) accScaleMin = scale;
            accIax = iax; accWmax = wmax;
        }

        /// <summary>Finalizes the previous physics step's disc sum (the CI-109 single-prop Capture, fed with the summed capped torque).</summary>
        void Capture()
        {
            var a = Aircraft;
            if (a == null || props.Count == 0) return;
            float dt = Time.fixedDeltaTime;
            LastDiscsSummed = accDiscs;
            LastCaptureTime = Time.fixedTime;
            CaptureSteps++; TotalCaptureSteps++;
            Rigidbody root = a.rb;
            bool bodies = accBodies && root != null;
            var s = TU95PropTorqueTrimLogic.Decide(TU95Plugin.On(Switch), TU95Config.PropTorqueTrim.InDesign, a.LocalSim && owner.Mode == TU95SimMode.Local,
                bodies, bodies && accSplit && !a.simplePhysics, accOperable > 0, accOperable > 0);
            if (s != TU95PropTorqueTrimSkip.None && !TU95PropTorqueTrimLogic.Decays(s)) { Reset(s); return; }
            if (s != TU95PropTorqueTrimSkip.None) { Decay(s, dt, a); return; }      // inoperable / detached prop: decay to 0

            // wind-corrected airspeed (the L70 assist's / AIPilotTakeoffState.cs:95), density, height: qbar and the handover inputs
            var tf = a.transform;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 v = root.linearVelocity;
            Vector3 wind = level != null ? level.GetWind(tf.GlobalPosition()) : Vector3.zero;
            float ias = TU95PropTorqueTrimLogic.Airspeed(v.x, v.y, v.z, wind.x, wind.y, wind.z), rho = a.airDensity, radarAlt = a.radarAlt;
            if (accNonFinite) { Decay(TU95PropTorqueTrimSkip.NonFinite, dt, a); return; }
            float iax = accIax, wmax = accWmax, cap = accCapMin, scale = accScaleMin, tn = accTn;
            Vector3 tc = accT;
            float tz = Vector3.Dot(tc, tf.forward), ty = Vector3.Dot(tc, tf.up);
            float q = TU95PropTorqueTrimLogic.Qbar(rho, ias);
            float rawRoll = TU95PropTorqueTrimLogic.RollFeedForward(tz, q, TU95Config.PropTorqueTrim.RollPowerM3, TU95Config.PropTorqueTrim.RollClamp,
                TU95Config.PropTorqueTrim.MinQbarPa);
            float rawYaw = TU95PropTorqueTrimLogic.YawFeedForward(ty, q, TU95Config.PropTorqueTrim.YawPowerM3, TU95Config.PropTorqueTrim.YawClamp,
                TU95Config.PropTorqueTrim.MinQbarPa);
            if (float.IsNaN(scale) || float.IsNaN(rawRoll) || float.IsNaN(rawYaw) || float.IsNaN(radarAlt) || float.IsInfinity(radarAlt))
            {
                Decay(TU95PropTorqueTrimSkip.NonFinite, dt, a);
                return;
            }
            LastSkip = TU95PropTorqueTrimLogic.SkipName(TU95PropTorqueTrimSkip.None);
            MeasuredSteps++;
            Ias = ias; RadarAlt = radarAlt; Qbar = q;
            SpinnerAxialInertia = iax; SpinnerMaxAngularVelocity = wmax; TorqueCapNm = cap; CapScale = scale; TorqueNativeNm = tn;
            TorqueAxialNm = tz; TorqueYawNm = ty;
            RollFfRaw = rawRoll; YawFfRaw = rawYaw;
            if (scale < 1f) CappedSteps++;
            if (TU95PropTorqueTrimLogic.AtClamp(rawRoll, TU95Config.PropTorqueTrim.RollClamp)) RollClampSteps++;
            if (TU95Config.PropTorqueTrim.YawClamp > 0f && TU95PropTorqueTrimLogic.AtClamp(rawYaw, TU95Config.PropTorqueTrim.YawClamp)) YawClampSteps++;
            float atz = Math.Abs(tz);
            if (atz > MaxAbsTorqueAxialNm) MaxAbsTorqueAxialNm = atz;
            if (tn > MaxTorqueNativeNm) MaxTorqueNativeNm = tn;

            // first-order low-pass of the clamped terms, seeded with the first sample after a reset (an air spawn starts trimmed)
            if (!Seeded) { RollFfFiltered = rawRoll; YawFfFiltered = rawYaw; }
            else
            {
                float alpha = TU95PropTorqueTrimLogic.LowPassAlpha(dt, TU95Config.PropTorqueTrim.LowPassS);
                RollFfFiltered = TU95PropTorqueTrimLogic.LowPass(RollFfFiltered, rawRoll, alpha);
                YawFfFiltered = TU95PropTorqueTrimLogic.LowPass(YawFfFiltered, rawYaw, alpha);
            }
            // handover weight (design handover), slew-limited after the first capture (no limit when the design gives none)
            float target = TU95PropTorqueTrimLogic.HandoverTarget(TU95Config.PropTorqueTrim.HandoverMode, ias, radarAlt,
                TU95Config.PropTorqueTrim.HandoverIasStart, TU95Config.PropTorqueTrim.HandoverIasEnd,
                TU95Config.PropTorqueTrim.HandoverRadarAltStart, TU95Config.PropTorqueTrim.HandoverRadarAltEnd);
            WeightTarget = target;
            Weight = Seeded ? TU95PropTorqueTrimLogic.Slew(Weight, target, TU95Config.PropTorqueTrim.HandoverSlewPerS, dt) : target;
            // fix-b5 B1: the yaw term's own handover weight (off on the loaded tailwheel)
            float ytarget = TU95PropTorqueTrimLogic.HandoverTarget(TU95Config.PropTorqueTrim.HandoverYawMode, ias, radarAlt,
                TU95Config.PropTorqueTrim.HandoverYawIasStart, TU95Config.PropTorqueTrim.HandoverYawIasEnd,
                TU95Config.PropTorqueTrim.HandoverYawRadarAltStart, TU95Config.PropTorqueTrim.HandoverYawRadarAltEnd);
            YawWeightTarget = ytarget;
            YawWeight = Seeded ? TU95PropTorqueTrimLogic.Slew(YawWeight, ytarget, TU95Config.PropTorqueTrim.HandoverYawSlewPerS, dt) : ytarget;
            Seeded = true;
            RollFf = Weight * RollFfFiltered;
            YawFf = YawWeight * YawFfFiltered;
            Active = true;
        }

        /// <summary>Inoperable / detached prop or a non-finite value (design 1.7 scope): the measured term is 0 and the filtered term decays to 0 over
        /// the low-pass; the handover weight keeps following the airspeed (held when that is not finite). Nothing decays before a first seed.</summary>
        void Decay(TU95PropTorqueTrimSkip s, float dt, Aircraft a)
        {
            CountSkip(s);
            DecaySteps++;
            LogSkipOnce(s);
            RollFfRaw = YawFfRaw = 0f;
            if (!Seeded) { Active = false; RollFf = YawFf = 0f; return; }
            float alpha = TU95PropTorqueTrimLogic.LowPassAlpha(dt, TU95Config.PropTorqueTrim.LowPassS);
            RollFfFiltered = TU95PropTorqueTrimLogic.LowPass(RollFfFiltered, 0f, alpha);
            YawFfFiltered = TU95PropTorqueTrimLogic.LowPass(YawFfFiltered, 0f, alpha);
            Rigidbody root = a.rb;
            if (root != null)
            {
                var level = NetworkSceneSingleton<LevelInfo>.i;
                Vector3 v = root.linearVelocity;
                Vector3 wind = level != null ? level.GetWind(a.transform.GlobalPosition()) : Vector3.zero;
                float ias = TU95PropTorqueTrimLogic.Airspeed(v.x, v.y, v.z, wind.x, wind.y, wind.z), radarAlt = a.radarAlt;
                if (!float.IsNaN(ias) && !float.IsInfinity(ias) && !float.IsNaN(radarAlt) && !float.IsInfinity(radarAlt))
                {
                    float target = TU95PropTorqueTrimLogic.HandoverTarget(TU95Config.PropTorqueTrim.HandoverMode, ias, radarAlt,
                        TU95Config.PropTorqueTrim.HandoverIasStart, TU95Config.PropTorqueTrim.HandoverIasEnd,
                        TU95Config.PropTorqueTrim.HandoverRadarAltStart, TU95Config.PropTorqueTrim.HandoverRadarAltEnd);
                    WeightTarget = target;
                    Weight = TU95PropTorqueTrimLogic.Slew(Weight, target, TU95Config.PropTorqueTrim.HandoverSlewPerS, dt);
                    float ytarget = TU95PropTorqueTrimLogic.HandoverTarget(TU95Config.PropTorqueTrim.HandoverYawMode, ias, radarAlt,
                        TU95Config.PropTorqueTrim.HandoverYawIasStart, TU95Config.PropTorqueTrim.HandoverYawIasEnd,
                        TU95Config.PropTorqueTrim.HandoverYawRadarAltStart, TU95Config.PropTorqueTrim.HandoverYawRadarAltEnd);
                    YawWeightTarget = ytarget;
                    YawWeight = TU95PropTorqueTrimLogic.Slew(YawWeight, ytarget, TU95Config.PropTorqueTrim.HandoverYawSlewPerS, dt);
                    Ias = ias; RadarAlt = radarAlt;
                }
            }
            RollFf = Weight * RollFfFiltered;
            YawFf = YawWeight * YawFfFiltered;
            Active = true;
        }

        void CountSkip(TU95PropTorqueTrimSkip s)
        {
            SkippedSteps++; TotalSkippedSteps++;
            LastSkip = TU95PropTorqueTrimLogic.SkipName(s);
        }

        /// <summary>Reset (design 1.7 scope: switch off, design absent, remote / preview, no body, merged body): nothing applied; the filter re-seeds
        /// with the first sample on recovery.</summary>
        void Reset(TU95PropTorqueTrimSkip s)
        {
            CountSkip(s);
            Active = false; Seeded = false;
            RollFf = YawFf = RollFfRaw = YawFfRaw = RollFfFiltered = YawFfFiltered = 0f;
            Weight = WeightTarget = 0f;
            YawWeight = YawWeightTarget = 0f;
            if (s == TU95PropTorqueTrimSkip.SwitchOff)
            {
                if (!offLogged) LogOff();
                return;
            }
            if (s == TU95PropTorqueTrimSkip.NotLocalSim) return;   // remote copy / preview: the network drives the inputs
            LogSkipOnce(s);
        }

        /// <summary>Once per aircraft: the switch went off (closes an open summary). Kept out of Reset so the per-step IL has no string building.</summary>
        void LogOff()
        {
            offLogged = true;
            if (engageLogged && !summaryLogged) Summary("switch off");
            TU95Log.Info("prop torque trim (L79) on " + owner.DisplayName + ": [Features] PropTorqueTrim = false: native roll / yaw inputs (no trim).");
        }

        void LogSkipOnce(TU95PropTorqueTrimSkip s)
        {
            int i = (int)s;
            if (i < 0 || i >= skipLogged.Length || skipLogged[i]) return;
            skipLogged[i] = true;
            string name = TU95PropTorqueTrimLogic.SkipName(s);
            TU95Log.Info("prop torque trim (L79) on " + owner.DisplayName + ": not measured (" + name + ") after " + MeasuredSteps + " measured steps; " +
                (TU95PropTorqueTrimLogic.Decays(s) ? "the trim term decays to 0 over the " + F(TU95Config.PropTorqueTrim.LowPassS) + " s low-pass."
                    : "state reset, nothing applied."));
        }

        // ================================================================================================================================
        // Control side: the Aircraft.FilterInputs postfix (after the native FBW, before the L70 assist)
        // ================================================================================================================================
        internal void Apply()
        {
            if (Failed) return;
            var a = Aircraft;
            if (a == null) return;
            try { ApplyStep(a); }
            catch (Exception e) { Fail(e); }
        }

        void ApplyStep(Aircraft a)
        {
            if (!Active || !TU95Plugin.On(Switch) || !a.LocalSim || owner.Mode != TU95SimMode.Local) return;
            float now = Time.fixedTime;
            if (now - LastCaptureTime > TU95Config.PropTorqueTrim.StaleSeconds) { StaleSkips++; return; }
            if (!(Weight > 0f) && !(YawWeight > 0f)) return;
            var inputs = a.GetInputs();
            if (inputs == null) return;
            float r0 = inputs.roll, y0 = inputs.yaw;
            float r1 = TU95PropTorqueTrimLogic.Apply(r0, RollFf);
            float y1 = TU95PropTorqueTrimLogic.Apply(y0, YawFf);
            inputs.roll = r1;
            inputs.yaw = y1;
            AppliedSteps++; TotalAppliedSteps++;
            if (now == lastApplyTime) MultiCallSteps++;
            lastApplyTime = now;
            LastRollNative = r0; LastRollOut = r1; LastYawNative = y0; LastYawOut = y1;
            sumRoll += RollFf; sumYaw += YawFf;
            float ar = Math.Abs(RollFf), ay = Math.Abs(YawFf);
            if (ar > MaxAbsRollFf) MaxAbsRollFf = ar;
            if (ay > MaxAbsYawFf) MaxAbsYawFf = ay;
            if (!engageLogged) LogEngage(a, r0, r1, y0, y1);
        }

        /// <summary>Once per aircraft, on the first application (kept out of ApplyStep: no string building on the per-step path).</summary>
        void LogEngage(Aircraft a, float r0, float r1, float y0, float y1)
        {
            engageLogged = true;
            FirstApplyTime = Time.time;
            TU95Log.Info("prop torque trim (L79) engaged on " + owner.DisplayName + " (" + (a.Player != null ? "player" : "AI") + "): IAS " + F(Ias) +
                " m/s (wind-corrected), qbar " + F(Qbar) + " Pa, radarAlt " + F(RadarAlt) + " m; native blade torque |T| " + F(TorqueNativeNm) +
                " N m, per-step cap " + F(TorqueCapNm) + " N m (spinner I_ax " + F(SpinnerAxialInertia) + " kg m2 x maxAngularVelocity " +
                F(SpinnerMaxAngularVelocity) + " rad/s / " + F(Time.fixedDeltaTime) + " s, scale " + F(CapScale) + ") -> Tz " + F(TorqueAxialNm) +
                " N m, Ty " + F(TorqueYawNm) + " N m; roll " + F(r0) + " -> " + F(r1) + " (term " + F(RollFf) + ", raw " + F(RollFfRaw) + "), yaw " +
                F(y0) + " -> " + F(y1) + " (term " + F(YawFf) + "), handover weight " + F(Weight) + ", yaw weight " + F(YawWeight) + "; law roll += clamp(Tz / (" +
                F(TU95Config.PropTorqueTrim.RollPowerM3) + " x qbar), +-" + F(TU95Config.PropTorqueTrim.RollClamp) + "), yaw += clamp(-Ty / (" +
                F(TU95Config.PropTorqueTrim.YawPowerM3) + " x qbar), +-" + F(TU95Config.PropTorqueTrim.YawClamp) + "), low-pass " +
                F(TU95Config.PropTorqueTrim.LowPassS) + " s, handover " + TU95Config.PropTorqueTrim.HandoverModeName + " (IAS " +
                F(TU95Config.PropTorqueTrim.HandoverIasStart) + "-" + F(TU95Config.PropTorqueTrim.HandoverIasEnd) + " m/s, radarAlt " +
                F(TU95Config.PropTorqueTrim.HandoverRadarAltStart) + "-" + F(TU95Config.PropTorqueTrim.HandoverRadarAltEnd) + " m, slew " +
                F(TU95Config.PropTorqueTrim.HandoverSlewPerS) + " /s), yaw handover " + TU95Config.PropTorqueTrim.HandoverYawModeName + " (IAS " +
                F(TU95Config.PropTorqueTrim.HandoverYawIasStart) + "-" + F(TU95Config.PropTorqueTrim.HandoverYawIasEnd) + " m/s, slew " +
                F(TU95Config.PropTorqueTrim.HandoverYawSlewPerS) + " /s; off while the nose wheel steers); after the native FBW, before the L70 assist.");
        }

        void Summary(string why)
        {
            if (summaryLogged) return;
            summaryLogged = true;
            double n = AppliedSteps > 0 ? AppliedSteps : 1;
            TU95Log.Info("prop torque trim (L79) summary on " + owner.DisplayName + " (" + why + "): applied " + AppliedSteps + " FilterInputs calls (" +
                MultiCallSteps + " repeat calls in a step), " + CaptureSteps + " physics steps captured (measured " + MeasuredSteps + ", capped " + CappedSteps +
                ", roll at clamp " + RollClampSteps + ", yaw at clamp " + YawClampSteps + ", skipped " + SkippedSteps + " (decaying " + DecaySteps + ", last " +
                LastSkip + "), stale " + StaleSkips + "); roll term max |" + F(MaxAbsRollFf) + "| mean " + F((float)(sumRoll / n)) + ", yaw term max |" +
                F(MaxAbsYawFf) + "| mean " + F((float)(sumYaw / n)) + "; max |Tz| " + F(MaxAbsTorqueAxialNm) + " N m, max native |T| " + F(MaxTorqueNativeNm) +
                " N m, last cap " + F(TorqueCapNm) + " N m; last IAS " + F(Ias) + " m/s, weight " + F(Weight) + ", yaw weight " + F(YawWeight) + ".");
        }

        static readonly string SummaryTimedReason = "+" + F(TU95Config.PropTorqueTrim.SummaryDelay) + " s";

        protected override void FixedStep(float dt)
        {
            if (summaryLogged || FirstApplyTime < 0f || Time.time - FirstApplyTime < TU95Config.PropTorqueTrim.SummaryDelay) return;
            Summary(SummaryTimedReason);
        }

        void Unregister()
        {
            foreach (var prop in props) if (prop != null && registry.TryGetValue(prop, out var f) && ReferenceEquals(f, this)) registry.Remove(prop);
        }

        // Inputs are rewritten by every pilot each step: nothing native to hand back. Close the log and leave the prop postfix fast path.
        protected override void RestoreNative()
        {
            if (engageLogged) Summary("switch off / plugin unload");
            Active = false;
            Unregister();
        }

        protected override void ReleaseOnTeardown()
        {
            if (engageLogged) Summary("aircraft destroyed");
            Active = false;
            Unregister();
        }
    }

    /// <summary>Aircraft.FilterInputs (public): L79 prop torque trim after the native FBW and BEFORE the L70 AI take-off assist and the D25 ground
    /// pitch clamp (both Priority.Normal); same jsonKey gate and controller lookup as TU95Patch_AiTakeoffAssist.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    static class TU95Patch_PropTorqueTrim
    {
        static bool Prepare()
        {
            TU95PropTorqueTrim.EnsureInitialized();
            return true;
        }

        // Harmony orders postfixes by descending priority, then registration index: 500 runs before the assist / clamp at 400 whatever the
        // class registration order (HarmonyX 2.9; tools\harmony-order patches the real Aircraft.FilterInputs and checks the sorted order and IL).
        [HarmonyPriority(Priority.HigherThanNormal)]
        static void Postfix(Aircraft __instance)
        {
            if (__instance == null) return;
            var def = __instance.definition;
            if (def == null || !string.Equals(def.jsonKey, TU95Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { TU95AircraftController.Get(__instance)?.PropTorqueTrim?.Apply(); }
            catch (Exception e) { TU95Log.WarnOnce("ptt:fail", "prop torque trim postfix failed; native controls kept: " + e.Message); }
        }
    }
}
