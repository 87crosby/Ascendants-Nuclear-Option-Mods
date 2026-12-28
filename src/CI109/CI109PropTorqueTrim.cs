// CI109PropTorqueTrim (lead ruling L79, build round b5, 0.1.4; amends L76 in the air): a prop torque trim for the player and the AI. A
// post-FBW roll / yaw feed-forward that cancels the native blade torque the airframe receives, so the CI-109 no longer rolls left with the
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
// Rule (CI109 only; LocalSim complex physics; player and AI; switch [Features] PropTorqueTrim, default = design
// runtime.components.PropTorqueTrim.enabled). Per physics step, from the ConstantSpeedProp.FixedUpdate postfix the L64 force point already owns
// (one hook per prop step, the same forceAndTorque FieldRef):
//   T = forceAndTorque.torque (world); cap = I_ax x spinner.maxAngularVelocity / Time.fixedDeltaTime with I_ax the spinner inertia about the
//   prop axis (CI109ReadbackLogic, as CI109PhysicsReadback computes it), read every step; Tc = T x min(1, cap / |T|);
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
// assist (CI109Patch_AiTakeoffAssist, Normal 400; at full authority it replaces the roll, its "native" roll then includes this term) and the
// D25 ground pitch clamp (Normal; pitch only). Harmony runs postfixes by descending priority, then by registration (HarmonyX 2.9 PatchSorter;
// verified on the real Aircraft.FilterInputs by tools\harmony-order). roll = clamp(roll + RollTerm, -1, 1), yaw = clamp(yaw + YawTerm, -1, 1);
// pitch, throttle, brake and the native physics are never touched.
// Logs (prefix CI109:): one line on the first application (state, torque, cap, terms, law, handover), one summary 60 s later (or at teardown /
// switch off). QA reflection: CI109AircraftController.Get(a).PropTorqueTrim (RollFf / YawFf = the applied terms, aliases roll_ff / yaw_ff;
// properties below) and the static session totals. No allocation on the per-step paths (LastSkip from an interned table; log strings only
// behind the once flags); dll-check R12 scans the IL for box / constrained.
using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace CI109Runtime
{
    public sealed class CI109PropTorqueTrim : CI109Feature
    {
        public static ConfigEntry<bool> Switch;
        static bool initialized;

        /// <summary>Props of owned CI-109s (the shared FixedUpdate postfix reads only Count for every other prop in the game).</summary>
        static readonly Dictionary<ConstantSpeedProp, CI109PropTorqueTrim> registry = new Dictionary<ConstantSpeedProp, CI109PropTorqueTrim>();
        internal static int RegistryCount => registry.Count;

        // ---- session totals (QA reads by reflection) ---------------------------------------------------------------------------------
        public static long TotalCaptureSteps { get; private set; }
        public static long TotalAppliedSteps { get; private set; }
        public static long TotalSkippedSteps { get; private set; }

        readonly ConstantSpeedProp prop;
        readonly UnitPart part;
        readonly List<LandingGear> gearScratch = new List<LandingGear>(4);
        readonly List<LandingGear> allGears = new List<LandingGear>(4);
        readonly List<UnitPart> allGearParts = new List<UnitPart>(4);
        bool gearsResolved;
        float nextGearResolve;
        bool engageLogged, summaryLogged, offLogged;
        float lastApplyTime = -1f;
        double sumRoll, sumYaw;
        readonly bool[] skipLogged = new bool[16];

        // ---- per aircraft (QA: CI109AircraftController.Get(a).PropTorqueTrim) --------------------------------------------------------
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
        /// <summary>L85 / L89: true on the last capture step while any landing gear leg had weight on wheel (LandingGear.WeightOnWheel), gating YawWeight to 0.</summary>
        public bool TailWheelOnGround { get; private set; }
        public long TailWheelGateSteps { get; private set; }
        internal bool AnyGearOnGround => TailWheelOnGround;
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
        /// <summary>The prop this feature reads (null when the bundle has no CI109Names.Prop ConstantSpeedProp).</summary>
        public ConstantSpeedProp Prop => prop;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = CI109Plugin.BindSwitch("Features", "PropTorqueTrim", CI109Config.PropTorqueTrim.DefaultOn,
                "CI-109 only (L79): after the native FBW the roll / yaw inputs get a trim that follows the prop blade torque on the airframe " +
                "(roll += clamp(Tz / (" + F(CI109Config.PropTorqueTrim.RollPowerM3) + " x qbar), +-" + F(CI109Config.PropTorqueTrim.RollClamp) +
                "), yaw += clamp(-Ty / (" + F(CI109Config.PropTorqueTrim.YawPowerM3) + " x qbar), +-" + F(CI109Config.PropTorqueTrim.YawClamp) + "), low-passed " +
                F(CI109Config.PropTorqueTrim.LowPassS) + " s), so the aircraft holds wings level with the stick neutral. Player and AI. Native physics and FBW " +
                "unchanged. Off = native (the 0.1.3 constant left roll).");
        }

        public CI109PropTorqueTrim(CI109AircraftController owner) : base(owner, "PropTorqueTrim")
        {
            EnsureInitialized();
            prop = owner.Parts.FindComponent<ConstantSpeedProp>(CI109Names.Prop);
            if (prop == null)
            {
                CI109Log.WarnOnce("ptt:noprop", "prop torque trim: no ConstantSpeedProp on " + CI109Names.Prop + "; no trim.");
                return;
            }
            part = CI109PropForcePoint.UnitPartField != null ? CI109PropForcePoint.UnitPartField(prop) : null;
            if (part == null) part = owner.Parts.Find(CI109Names.Prop);
            ResolveGears();
            registry[prop] = this;
        }

        /// <summary>L85 / L89: locate all LandingGear legs on this aircraft once (mains + tailwheel). Zero boxing / per-step alloc.</summary>
        void ResolveGears()
        {
            allGears.Clear();
            allGearParts.Clear();
            var a = Aircraft;
            if (a == null || a.partLookup == null) return;
            var parts = a.partLookup;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p == null || p.parentUnit != a) continue;
                gearScratch.Clear();
                p.GetComponentsInChildren(true, gearScratch);
                for (int j = 0; j < gearScratch.Count; j++)
                {
                    var g = gearScratch[j];
                    if (g == null) continue;
                    allGears.Add(g);
                    allGearParts.Add(p);
                }
            }
            gearScratch.Clear();
            if (allGears.Count > 0) gearsResolved = true;
        }

        internal bool IsAnyGearOnGround()
        {
            if (!gearsResolved && Time.time >= nextGearResolve)
            {
                nextGearResolve = Time.time + 1f;
                ResolveGears();
            }
            float frac = CI109Config.PropTorqueTrim.TailWheelWeightOnWheelFraction;
            for (int i = 0; i < allGears.Count; i++)
            {
                var g = allGears[i];
                var p = allGearParts[i];
                if (g != null && (p == null || !p.IsDetached()) && g.WeightOnWheel(frac))
                    return true;
            }
            return false;
        }

        /// <summary>The controller step only times the summary line; the work is in Capture (prop FixedUpdate) and Apply (FilterInputs).</summary>
        public override bool Enabled => !summaryLogged && FirstApplyTime >= 0f;

        internal static string F(float v) => float.IsNaN(v) ? "NaN" : float.IsInfinity(v) ? (v > 0 ? "inf" : "-inf") : v.ToString("0.###", CultureInfo.InvariantCulture);

        // ================================================================================================================================
        // Physics side: once per prop physics step, from the ConstantSpeedProp.FixedUpdate postfix (CI109Patch_PropForcePoint)
        // ================================================================================================================================
        internal static void After(ConstantSpeedProp p)
        {
            if (registry.TryGetValue(p, out var f)) f.CaptureNative();
        }

        internal void CaptureNative()
        {
            if (Failed) return;
            try { Capture(); }
            catch (Exception e) { Fail(e); }
        }

        void Capture()
        {
            var a = Aircraft;
            if (a == null || prop == null) return;
            float dt = Time.fixedDeltaTime;
            LastCaptureTime = Time.fixedTime;
            CaptureSteps++; TotalCaptureSteps++;
            Rigidbody spin = part != null ? part.rb : null;
            Rigidbody root = a.rb;
            bool bodies = spin != null && root != null;
            var s = CI109PropTorqueTrimLogic.Decide(CI109Plugin.On(Switch), CI109Config.PropTorqueTrim.InDesign, a.LocalSim && owner.Mode == CI109SimMode.Local,
                bodies, bodies && !ReferenceEquals(spin, root) && !a.simplePhysics, prop.IsOperable(), part != null && !part.IsDetached());
            if (s != CI109PropTorqueTrimSkip.None && !CI109PropTorqueTrimLogic.Decays(s)) { Reset(s); return; }
            if (s != CI109PropTorqueTrimSkip.None) { Decay(s, dt, a); return; }      // inoperable / detached prop: decay to 0

            // wind-corrected airspeed (the L70 assist's / AIPilotTakeoffState.cs:95), density, height: qbar and the handover inputs
            var tf = a.transform;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 v = root.velocity;
            Vector3 wind = level != null ? level.GetWind(tf.GlobalPosition()) : Vector3.zero;
            float ias = CI109PropTorqueTrimLogic.Airspeed(v.x, v.y, v.z, wind.x, wind.y, wind.z), rho = a.airDensity, radarAlt = a.radarAlt;
            var ftRef = CI109PropForcePoint.ForceField;
            if (ftRef == null) { Decay(CI109PropTorqueTrimSkip.NonFinite, dt, a); return; }
            Vector3 t = ftRef(prop).torque;
            // L71 per-step cap from the spinner body (CI109PhysicsReadback's formula, read every step)
            Vector3 axisWorld = prop.transform.forward;
            Vector3 aLocal = Quaternion.Inverse(spin.rotation * spin.inertiaTensorRotation) * axisWorld;
            Vector3 it = spin.inertiaTensor;
            float iax = CI109ReadbackLogic.AxialInertia(it.x, it.y, it.z, aLocal.x, aLocal.y, aLocal.z);
            float wmax = spin.maxAngularVelocity;
            float cap = CI109ReadbackLogic.TorqueCap(iax, wmax, dt);
            float scale = CI109PropTorqueTrimLogic.CapScale(t.x, t.y, t.z, cap);
            float tn = t.magnitude;
            Vector3 tc = t * scale;
            float tz = Vector3.Dot(tc, tf.forward), ty = Vector3.Dot(tc, tf.up);
            float q = CI109PropTorqueTrimLogic.Qbar(rho, ias);
            float rawRoll = CI109PropTorqueTrimLogic.RollFeedForward(tz, q, CI109Config.PropTorqueTrim.RollPowerM3, CI109Config.PropTorqueTrim.RollClamp,
                CI109Config.PropTorqueTrim.MinQbarPa);
            float rawYaw = CI109PropTorqueTrimLogic.YawFeedForward(ty, q, CI109Config.PropTorqueTrim.YawPowerM3, CI109Config.PropTorqueTrim.YawClamp,
                CI109Config.PropTorqueTrim.MinQbarPa);
            if (float.IsNaN(scale) || float.IsNaN(rawRoll) || float.IsNaN(rawYaw) || float.IsNaN(radarAlt) || float.IsInfinity(radarAlt))
            {
                Decay(CI109PropTorqueTrimSkip.NonFinite, dt, a);
                return;
            }
            LastSkip = CI109PropTorqueTrimLogic.SkipName(CI109PropTorqueTrimSkip.None);
            MeasuredSteps++;
            Ias = ias; RadarAlt = radarAlt; Qbar = q;
            SpinnerAxialInertia = iax; SpinnerMaxAngularVelocity = wmax; TorqueCapNm = cap; CapScale = scale; TorqueNativeNm = tn;
            TorqueAxialNm = tz; TorqueYawNm = ty;
            RollFfRaw = rawRoll; YawFfRaw = rawYaw;
            if (scale < 1f) CappedSteps++;
            if (CI109PropTorqueTrimLogic.AtClamp(rawRoll, CI109Config.PropTorqueTrim.RollClamp)) RollClampSteps++;
            if (CI109Config.PropTorqueTrim.YawClamp > 0f && CI109PropTorqueTrimLogic.AtClamp(rawYaw, CI109Config.PropTorqueTrim.YawClamp)) YawClampSteps++;
            float atz = Math.Abs(tz);
            if (atz > MaxAbsTorqueAxialNm) MaxAbsTorqueAxialNm = atz;
            if (tn > MaxTorqueNativeNm) MaxTorqueNativeNm = tn;

            // first-order low-pass of the clamped terms, seeded with the first sample after a reset (an air spawn starts trimmed)
            if (!Seeded) { RollFfFiltered = rawRoll; YawFfFiltered = rawYaw; }
            else
            {
                float alpha = CI109PropTorqueTrimLogic.LowPassAlpha(dt, CI109Config.PropTorqueTrim.LowPassS);
                RollFfFiltered = CI109PropTorqueTrimLogic.LowPass(RollFfFiltered, rawRoll, alpha);
                YawFfFiltered = CI109PropTorqueTrimLogic.LowPass(YawFfFiltered, rawYaw, alpha);
            }
            // handover weight (design handover), slew-limited after the first capture (no limit when the design gives none)
            float target = CI109PropTorqueTrimLogic.HandoverTarget(CI109Config.PropTorqueTrim.HandoverMode, ias, radarAlt,
                CI109Config.PropTorqueTrim.HandoverIasStart, CI109Config.PropTorqueTrim.HandoverIasEnd,
                CI109Config.PropTorqueTrim.HandoverRadarAltStart, CI109Config.PropTorqueTrim.HandoverRadarAltEnd);
            WeightTarget = target;
            Weight = Seeded ? CI109PropTorqueTrimLogic.Slew(Weight, target, CI109Config.PropTorqueTrim.HandoverSlewPerS, dt) : target;
            // fix-b5 B1 + L85: the yaw term's own handover weight (IAS [45, 55] AND off while the tailwheel has weight on wheel)
            bool tailDown = IsAnyGearOnGround();
            TailWheelOnGround = tailDown;
            if (tailDown) TailWheelGateSteps++;
            float ytarget = CI109PropTorqueTrimLogic.HandoverTarget(CI109Config.PropTorqueTrim.HandoverYawMode, ias, radarAlt,
                CI109Config.PropTorqueTrim.HandoverYawIasStart, CI109Config.PropTorqueTrim.HandoverYawIasEnd,
                CI109Config.PropTorqueTrim.HandoverYawRadarAltStart, CI109Config.PropTorqueTrim.HandoverYawRadarAltEnd);
            ytarget = CI109PropTorqueTrimLogic.GateTailWheel(ytarget, tailDown);
            YawWeightTarget = ytarget;
            YawWeight = Seeded ? CI109PropTorqueTrimLogic.Slew(YawWeight, ytarget, CI109Config.PropTorqueTrim.HandoverYawSlewPerS, dt) : ytarget;
            Seeded = true;
            RollFf = Weight * RollFfFiltered;
            YawFf = YawWeight * YawFfFiltered;
            Active = true;
        }

        /// <summary>Inoperable / detached prop or a non-finite value (design 1.7 scope): the measured term is 0 and the filtered term decays to 0 over
        /// the low-pass; the handover weight keeps following the airspeed (held when that is not finite). Nothing decays before a first seed.</summary>
        void Decay(CI109PropTorqueTrimSkip s, float dt, Aircraft a)
        {
            CountSkip(s);
            DecaySteps++;
            LogSkipOnce(s);
            RollFfRaw = YawFfRaw = 0f;
            if (!Seeded) { Active = false; RollFf = YawFf = 0f; return; }
            float alpha = CI109PropTorqueTrimLogic.LowPassAlpha(dt, CI109Config.PropTorqueTrim.LowPassS);
            RollFfFiltered = CI109PropTorqueTrimLogic.LowPass(RollFfFiltered, 0f, alpha);
            YawFfFiltered = CI109PropTorqueTrimLogic.LowPass(YawFfFiltered, 0f, alpha);
            Rigidbody root = a.rb;
            if (root != null)
            {
                var level = NetworkSceneSingleton<LevelInfo>.i;
                Vector3 v = root.velocity;
                Vector3 wind = level != null ? level.GetWind(a.transform.GlobalPosition()) : Vector3.zero;
                float ias = CI109PropTorqueTrimLogic.Airspeed(v.x, v.y, v.z, wind.x, wind.y, wind.z), radarAlt = a.radarAlt;
                if (!float.IsNaN(ias) && !float.IsInfinity(ias) && !float.IsNaN(radarAlt) && !float.IsInfinity(radarAlt))
                {
                    float target = CI109PropTorqueTrimLogic.HandoverTarget(CI109Config.PropTorqueTrim.HandoverMode, ias, radarAlt,
                        CI109Config.PropTorqueTrim.HandoverIasStart, CI109Config.PropTorqueTrim.HandoverIasEnd,
                        CI109Config.PropTorqueTrim.HandoverRadarAltStart, CI109Config.PropTorqueTrim.HandoverRadarAltEnd);
                    WeightTarget = target;
                    Weight = CI109PropTorqueTrimLogic.Slew(Weight, target, CI109Config.PropTorqueTrim.HandoverSlewPerS, dt);
                    bool tailDown = IsAnyGearOnGround();
                    TailWheelOnGround = tailDown;
                    if (tailDown) TailWheelGateSteps++;
                    float ytarget = CI109PropTorqueTrimLogic.HandoverTarget(CI109Config.PropTorqueTrim.HandoverYawMode, ias, radarAlt,
                        CI109Config.PropTorqueTrim.HandoverYawIasStart, CI109Config.PropTorqueTrim.HandoverYawIasEnd,
                        CI109Config.PropTorqueTrim.HandoverYawRadarAltStart, CI109Config.PropTorqueTrim.HandoverYawRadarAltEnd);
                    ytarget = CI109PropTorqueTrimLogic.GateTailWheel(ytarget, tailDown);
                    YawWeightTarget = ytarget;
                    YawWeight = CI109PropTorqueTrimLogic.Slew(YawWeight, ytarget, CI109Config.PropTorqueTrim.HandoverYawSlewPerS, dt);
                    Ias = ias; RadarAlt = radarAlt;
                }
            }
            RollFf = Weight * RollFfFiltered;
            YawFf = YawWeight * YawFfFiltered;
            Active = true;
        }

        void CountSkip(CI109PropTorqueTrimSkip s)
        {
            SkippedSteps++; TotalSkippedSteps++;
            LastSkip = CI109PropTorqueTrimLogic.SkipName(s);
        }

        /// <summary>Reset (design 1.7 scope: switch off, design absent, remote / preview, no body, merged body): nothing applied; the filter re-seeds
        /// with the first sample on recovery.</summary>
        void Reset(CI109PropTorqueTrimSkip s)
        {
            CountSkip(s);
            Active = false; Seeded = false;
            RollFf = YawFf = RollFfRaw = YawFfRaw = RollFfFiltered = YawFfFiltered = 0f;
            Weight = WeightTarget = 0f;
            YawWeight = YawWeightTarget = 0f;
            if (s == CI109PropTorqueTrimSkip.SwitchOff)
            {
                if (!offLogged) LogOff();
                return;
            }
            if (s == CI109PropTorqueTrimSkip.NotLocalSim) return;   // remote copy / preview: the network drives the inputs
            LogSkipOnce(s);
        }

        /// <summary>Once per aircraft: the switch went off (closes an open summary). Kept out of Reset so the per-step IL has no string building.</summary>
        void LogOff()
        {
            offLogged = true;
            if (engageLogged && !summaryLogged) Summary("switch off");
            CI109Log.Info("prop torque trim (L79) on " + owner.DisplayName + ": [Features] PropTorqueTrim = false: native roll / yaw inputs (no trim).");
        }

        void LogSkipOnce(CI109PropTorqueTrimSkip s)
        {
            int i = (int)s;
            if (i < 0 || i >= skipLogged.Length || skipLogged[i]) return;
            skipLogged[i] = true;
            string name = CI109PropTorqueTrimLogic.SkipName(s);
            CI109Log.Info("prop torque trim (L79) on " + owner.DisplayName + ": not measured (" + name + ") after " + MeasuredSteps + " measured steps; " +
                (CI109PropTorqueTrimLogic.Decays(s) ? "the trim term decays to 0 over the " + F(CI109Config.PropTorqueTrim.LowPassS) + " s low-pass."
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
            if (!Active || !CI109Plugin.On(Switch) || !a.LocalSim || owner.Mode != CI109SimMode.Local) return;
            float now = Time.fixedTime;
            if (now - LastCaptureTime > CI109Config.PropTorqueTrim.StaleSeconds) { StaleSkips++; return; }
            if (!(Weight > 0f) && !(YawWeight > 0f)) return;
            var inputs = a.GetInputs();
            if (inputs == null) return;
            float r0 = inputs.roll, y0 = inputs.yaw;
            float r1 = CI109PropTorqueTrimLogic.Apply(r0, RollFf);
            float y1 = CI109PropTorqueTrimLogic.Apply(y0, YawFf);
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
            CI109Log.Info("prop torque trim (L79) engaged on " + owner.DisplayName + " (" + (a.Player != null ? "player" : "AI") + "): IAS " + F(Ias) +
                " m/s (wind-corrected), qbar " + F(Qbar) + " Pa, radarAlt " + F(RadarAlt) + " m; native blade torque |T| " + F(TorqueNativeNm) +
                " N m, per-step cap " + F(TorqueCapNm) + " N m (spinner I_ax " + F(SpinnerAxialInertia) + " kg m2 x maxAngularVelocity " +
                F(SpinnerMaxAngularVelocity) + " rad/s / " + F(Time.fixedDeltaTime) + " s, scale " + F(CapScale) + ") -> Tz " + F(TorqueAxialNm) +
                " N m, Ty " + F(TorqueYawNm) + " N m; roll " + F(r0) + " -> " + F(r1) + " (term " + F(RollFf) + ", raw " + F(RollFfRaw) + "), yaw " +
                F(y0) + " -> " + F(y1) + " (term " + F(YawFf) + "), handover weight " + F(Weight) + ", yaw weight " + F(YawWeight) + "; law roll += clamp(Tz / (" +
                F(CI109Config.PropTorqueTrim.RollPowerM3) + " x qbar), +-" + F(CI109Config.PropTorqueTrim.RollClamp) + "), yaw += clamp(-Ty / (" +
                F(CI109Config.PropTorqueTrim.YawPowerM3) + " x qbar), +-" + F(CI109Config.PropTorqueTrim.YawClamp) + "), low-pass " +
                F(CI109Config.PropTorqueTrim.LowPassS) + " s, handover " + CI109Names.PropTorqueTrimHandoverMode + " (IAS " +
                F(CI109Config.PropTorqueTrim.HandoverIasStart) + "-" + F(CI109Config.PropTorqueTrim.HandoverIasEnd) + " m/s, radarAlt " +
                F(CI109Config.PropTorqueTrim.HandoverRadarAltStart) + "-" + F(CI109Config.PropTorqueTrim.HandoverRadarAltEnd) + " m, slew " +
                F(CI109Config.PropTorqueTrim.HandoverSlewPerS) + " /s), yaw handover " + CI109Names.PropTorqueTrimHandoverYawMode + " (IAS " +
                F(CI109Config.PropTorqueTrim.HandoverYawIasStart) + "-" + F(CI109Config.PropTorqueTrim.HandoverYawIasEnd) + " m/s, slew " +
                F(CI109Config.PropTorqueTrim.HandoverYawSlewPerS) + " /s; off on the loaded tailwheel); after the native FBW, before the L70 assist.");
        }

        void Summary(string why)
        {
            if (summaryLogged) return;
            summaryLogged = true;
            double n = AppliedSteps > 0 ? AppliedSteps : 1;
            CI109Log.Info("prop torque trim (L79) summary on " + owner.DisplayName + " (" + why + "): applied " + AppliedSteps + " FilterInputs calls (" +
                MultiCallSteps + " repeat calls in a step), " + CaptureSteps + " physics steps captured (measured " + MeasuredSteps + ", capped " + CappedSteps +
                ", roll at clamp " + RollClampSteps + ", yaw at clamp " + YawClampSteps + ", skipped " + SkippedSteps + " (decaying " + DecaySteps + ", last " +
                LastSkip + "), stale " + StaleSkips + "); roll term max |" + F(MaxAbsRollFf) + "| mean " + F((float)(sumRoll / n)) + ", yaw term max |" +
                F(MaxAbsYawFf) + "| mean " + F((float)(sumYaw / n)) + "; max |Tz| " + F(MaxAbsTorqueAxialNm) + " N m, max native |T| " + F(MaxTorqueNativeNm) +
                " N m, last cap " + F(TorqueCapNm) + " N m; last IAS " + F(Ias) + " m/s, weight " + F(Weight) + ", yaw weight " + F(YawWeight) + ".");
        }

        static readonly string SummaryTimedReason = "+" + F(CI109Config.PropTorqueTrim.SummaryDelay) + " s";

        protected override void FixedStep(float dt)
        {
            if (summaryLogged || FirstApplyTime < 0f || Time.time - FirstApplyTime < CI109Config.PropTorqueTrim.SummaryDelay) return;
            Summary(SummaryTimedReason);
        }

        void Unregister()
        {
            if (prop != null && registry.TryGetValue(prop, out var f) && ReferenceEquals(f, this)) registry.Remove(prop);
        }

        // Inputs are rewritten by every pilot each step: nothing native to hand back. Close the log and leave the prop postfix fast path.
        protected override void RestoreNative()
        {
            if (engageLogged) Summary("switch off / plugin unload");
            Active = false;
            allGears.Clear(); allGearParts.Clear(); gearsResolved = false; gearScratch.Clear();
            Unregister();
        }

        protected override void ReleaseOnTeardown()
        {
            if (engageLogged) Summary("aircraft destroyed");
            Active = false;
            allGears.Clear(); allGearParts.Clear(); gearsResolved = false; gearScratch.Clear();
            Unregister();
        }
    }

    /// <summary>Aircraft.FilterInputs (public): L79 prop torque trim after the native FBW and BEFORE the L70 AI take-off assist and the D25 ground
    /// pitch clamp (both Priority.Normal); same jsonKey gate and controller lookup as CI109Patch_AiTakeoffAssist.</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    static class CI109Patch_PropTorqueTrim
    {
        static bool Prepare()
        {
            CI109PropTorqueTrim.EnsureInitialized();
            return true;
        }

        // Harmony orders postfixes by descending priority, then registration index: 500 runs before the assist / clamp at 400 whatever the
        // class registration order (HarmonyX 2.9; tools\harmony-order patches the real Aircraft.FilterInputs and checks the sorted order and IL).
        [HarmonyPriority(Priority.HigherThanNormal)]
        static void Postfix(Aircraft __instance)
        {
            if (__instance == null) return;
            var def = __instance.definition;
            if (def == null || !string.Equals(def.jsonKey, CI109Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { CI109AircraftController.Get(__instance)?.PropTorqueTrim?.Apply(); }
            catch (Exception e) { CI109Log.WarnOnce("ptt:fail", "prop torque trim postfix failed; native controls kept: " + e.Message); }
        }
    }
}
