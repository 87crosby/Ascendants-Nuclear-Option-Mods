// IL76AiTakeoffAssist (CI-109 lead ruling L70; ported in Il-76 R1a, roll law unchanged; the CI-109 cause, prop torque on a 1.0 m half-track
// taildragger, is absent on the Il-76 (contra props, 12.56 m track), so this is a wings-level safety net for the stock AI take-off roll
// (crosswind, engine-out asymmetry); gains / fades are CI-109 values, flagged for the R1b AI take-off case. Power schedule: no supercharger
// on the Il-76 (factor 1), reads engine 2 (all four identical), default off. CI-109 text: wings-level roll authority for the stock AI during its take-off.
// Cause (diag3 takeoff, skeptic-verified; in-game 0.1.2 runs 20261125-025538 / -025643): once the wing unloads the right main (about
// 34-37 m/s in the 3-point attitude) the prop torque reaction (native blade aero torque, capped near 7.5-8.0 kN m in complex physics, L71)
// rolls the Il-76 left on its 1.0 m half-track; the stock AI zeroes its bank error while radarAlt <= 1 m (AutopilotPlane.cs:100-114), so
// only the FBW rate damper (0.2 x w_z, ControlsFilter.cs:287 / :297) answers, and the left tip drags at lift-off (-21.5 deg bank).
//
// Native facts (decompiled Assembly-CSharp babdd626, read only; file:line):
//   * Per physics step JobManager.FixedUpdateEarly (NuclearOption.Jobs/JobManager.cs:254-262) runs ScheduleJobs (the control-surface job
//     copies ControlInputs in ControlSurface.UpdateJobFields, ControlSurface.cs:161-173) and then PilotAeroInputs (:268-285) ->
//     Pilot.Pilot_OnAeroInputsApplied (Pilot.cs:435-468) -> currentState.FixedUpdateState once. The inputs written by the pilot in step N
//     reach the ailerons at the copy of step N+1.
//   * AIPilotTakeoffState.FixedUpdateState (AIPilotTakeoffState.cs:91-186) writes customAxis1 / throttle / brake and ends with
//     aircraft.autopilot.AutoAim(...) (:185); nothing after it. AutopilotPlane.AutoAim (AutopilotPlane.cs:27-149): ForwardFlightController
//     .ApplyInputs (Autopilot.cs:41-46, the 3-argument overload) OVERWRITES pitch / yaw / roll from the PIDs (no read of the previous roll),
//     then aircraft.FilterInputs() (:122), then only debug drawing. Below radarAlt 1 m the bank error is 0 (:100-114).
//   * Aircraft.FilterInputs (Aircraft.cs:1607-1618): RelaxedStabilityController (pitch) then ControlsFilter.Filter (ControlsFilter.cs:954-973:
//     auto-hover, aim assist (roll +-0.05, :836), FlyByWire.Filter :220-299, skipped below minSpeed 25 m/s or radarAlt < minAlt (Il-76 0)).
//     A Harmony postfix runs after the whole body: nothing re-limits the roll it writes (the FBW's 0.7 cap below cornerSpeed, :287 / :297,
//     acts inside Filter only). The FBW's own state (rollTrim :288-291, inputsSmoothed :231-238) integrates the PRE-filter command and w_z,
//     never the post-filter value, so the assisted output does not feed back into the FBW.
//   * The only other writers of ControlInputs.roll in the game: PilotPlayerState (player state), the helo / hover autopilot paths, and
//     Aircraft.ApplySetInputs (Aircraft.cs:1795-1803), called only from AircraftNetworkTransform.QueueNewSnapshot when !LocalSim (:446-450).
//     None runs for a LocalSim AI between this postfix and the next control-job copy.
//   * Pilot: Aircraft.pilots (public Pilot[], Aircraft.cs:355), Pilot.currentState (public PilotBaseState, Pilot.cs:42); the take-off state
//     is AIPilotTakeoffState (Pilot.AITakeoffState, entered from AIPilotTaxiState.cs:150-151). If the state has no runway usage it returns
//     before AutoAim (:123-126): no FilterInputs call, no assist (the episode summary then logs after SilentEndSeconds).
// Rule (IL76 only; LocalSim; no player; current pilot state AIPilotTakeoffState; switch [Features] AiTakeoffAssist, default = design
// runtime.components.AiTakeoffAssist.enabled):
//   bank = atan2(-right.y, up.y) (deg, right wing down +; = harness Bank()), p = -localAngularVelocity.z (deg/s, right roll +),
//   IAS = |rb.velocity - wind| (the take-off state's own airspeed, AIPilotTakeoffState.cs:95),
//   w = max(Fade(radarAlt; 5, 10) if radarAlt < 10 else 0, Fade(IAS; 65, 75) if IAS < 75 else 0)   (design fades / limits),
//   roll = native + w x (clamp(-0.15 x bank - 0.04 x p, -1, 1) - native)   (w = 1: full authority, the native post-FBW roll replaced).
//   Pitch, yaw and throttle are never written by the assist.
// Power schedule: removed in R1a (turbofans, L12); the [Features] AiTakeoffPowerSchedule switch is a no-op kept for config compatibility.
// Logs (prefix IL76:), per episode = one stint of the AI in AIPilotTakeoffState: one line when the assist first engages (state, height,
// speed, bank, rate, first native -> assisted roll), one summary when it first disengages (climb-out above both gate limits, state left,
// switch off, FilterInputs calls stopped, aircraft destroyed: active / saturated / faded steps, max |bank| and |p| while active, exit
// values, power-schedule counters); a re-engagement in the same stint is counted silently (one closing line at the state exit if any).
// QA reflection: IL76AircraftController.Get(a).AiTakeoffAssist (properties below) and the static session totals.
// Per-step cost (review b4 F2, fixed in the b4 fix phase): no allocation on the per-step paths. LastSkip (string, QA reflection) is set from the
// interned IL76AiTakeoffLogic.SkipName table, never Enum.ToString (which boxed the enum on every FilterInputs call of every Il-76 outside the
// assist); log strings are built only behind the once-per-episode flags. dll-check R11 checks the shipped IL (no box / constrained. here).
using System;
using System.Globalization;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace IL76Runtime
{
    public sealed class IL76AiTakeoffAssist : IL76Feature
    {
        public static ConfigEntry<bool> Switch;
        public static ConfigEntry<bool> PowerSwitch;
        static bool initialized;


        // ---- session totals (QA reads by reflection) ---------------------------------------------------------------------------------
        public static long TotalActiveSteps { get; private set; }
        public static long TotalSaturatedSteps { get; private set; }
        public static long TotalPowerCappedSteps { get; private set; }
        public static int TotalEpisodes { get; private set; }

        // ---- per aircraft (QA: IL76AircraftController.Get(a).AiTakeoffAssist). An episode = one stint of the AI in AIPilotTakeoffState; the
        //      step counters cover the current / last episode. Engaged = the assist (or the power cap) acts this step. ---------------------------
        public bool Engaged { get; private set; }
        /// <summary>True while the AI is in AIPilotTakeoffState with the gate open (an episode is running).</summary>
        public bool EpisodeOpen { get; private set; }
        public int Episodes { get; private set; }
        /// <summary>Times the assist engaged again in the same episode after its summary (IAS back below maxIas in the climb-out); counted silently.</summary>
        public int ReEngagements { get; private set; }
        /// <summary>Steps on which the assist wrote the roll input (weight &gt; 0).</summary>
        public long ActiveSteps { get; private set; }
        /// <summary>Active steps on which the law saturated (|command| &gt;= 1 before the clamp).</summary>
        public long SaturatedSteps { get; private set; }
        /// <summary>Active steps inside a fade band (0 &lt; weight &lt; 1).</summary>
        public long FadedSteps { get; private set; }
        public float MaxAbsBankActiveDeg { get; private set; }
        public float MaxAbsRollRateActiveDegS { get; private set; }
        public float EngageTime { get; private set; } = -1f;
        public float LastActiveTime { get; private set; } = -1f;
        public string LastSkip { get; private set; } = "NotRunYet";
        public string LastExitReason { get; private set; } = "";
        public float LastWeight { get; private set; }
        public float LastNativeRoll { get; private set; }
        public float LastRoll { get; private set; }
        public float LastCommand { get; private set; }
        public float LastBankDeg { get; private set; }
        public float LastRollRateDegS { get; private set; }
        public float LastRadarAlt { get; private set; }
        public float LastIas { get; private set; }
        // power schedule (only when [Features] AiTakeoffPowerSchedule = true)
        public long PowerCappedSteps { get; private set; }
        public float MinThrottleCap { get; private set; } = 1f;
        public float LastThrottleCap { get; private set; } = 1f;
        public float LastPowerCapW { get; private set; } = float.PositiveInfinity;
        public float LastFullPowerW { get; private set; }
        public float MaxShaftPowerCappedW { get; private set; }

        float maxBankRadarAlt, maxBankIas;
        bool engageLogged, summaryLogged;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = IL76Plugin.BindSwitch("Features", "AiTakeoffAssist", IL76Config.AiTakeoffAssist.AssistDefaultOn,
                "Il-76 AI only (L70): during the stock AI take-off (AIPilotTakeoffState) below 10 m radar altitude or 75 m/s, the roll input after the " +
                "native FBW holds the wings level: clamp(-0.15 x bank - 0.04 x roll rate, -1, 1) at full authority, faded out over 5-10 m and 65-75 m/s. " +
                "Pitch, yaw and throttle untouched; player aircraft never assisted. Off = native (stock AI zeroes its bank error below 1 m).");
            PowerSwitch = IL76Plugin.BindSwitch("Features", "AiTakeoffPowerSchedule", IL76Config.AiTakeoffAssist.PowerScheduleDefaultOn,
                "Il-76 AI only (L70 fallback, default off): during the stock AI take-off the throttle input is capped so the shaft power stays <= 1.2 MW " +
                "up to 50 m/s, rising to full power at 75 m/s (diag3 S3). Use only if the in-game ground bank with the roll assist exceeds 5 deg.");
        }

        public IL76AiTakeoffAssist(IL76AircraftController owner) : base(owner, "AiTakeoffAssist") { EnsureInitialized(); }

        /// <summary>The controller step only closes an episode whose FilterInputs calls stopped (silent end); the work is in Apply.</summary>
        public override bool Enabled => owner.Mode != IL76SimMode.Preview && owner.Mode != IL76SimMode.None;

        internal static string F(float v) => float.IsInfinity(v) ? (v > 0 ? "inf" : "-inf") : v.ToString("0.###", CultureInfo.InvariantCulture);

        static PilotBaseState CurrentState(Aircraft a)
        {
            var pilots = a.pilots;
            if (pilots == null || pilots.Length == 0 || pilots[0] == null) return null;
            return pilots[0].currentState;
        }

        static string StateName(PilotBaseState s) => s == null ? "none" : s.GetType().Name;

        /// <summary>Called from the Aircraft.FilterInputs postfix after the native filter.</summary>
        internal void Apply()
        {
            if (Failed) return;
            var a = Aircraft;
            if (a == null) return;
            try { Step(a); }
            catch (Exception e) { Fail(e); }
        }

        void Step(Aircraft a)
        {
            bool assistOn = IL76Plugin.On(Switch), powerOn = false;   // R0b: power schedule retired (turbofans)
            bool local = a.LocalSim && owner.Mode != IL76SimMode.Preview && owner.Mode != IL76SimMode.None;
            var state = CurrentState(a);
            var skip = IL76AiTakeoffLogic.Decide(assistOn || powerOn, IL76Config.AiTakeoffAssist.InDesign, local, a.Player == null,
                state is AIPilotTakeoffState);
            if (skip != IL76AiTakeoffSkip.None) { CloseEpisode(skip, state); return; }
            if (!EpisodeOpen) OpenEpisode();
            Rigidbody rb = a.rb;
            if (rb == null) { Idle(IL76AiTakeoffSkip.NonFinite, state); return; }
            var tf = a.transform;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 air = rb.linearVelocity - (level != null ? level.GetWind(tf.GlobalPosition()) : Vector3.zero);
            float ias = air.magnitude;
            float radarAlt = a.radarAlt;
            float bank = IL76AiTakeoffLogic.BankDeg(tf.right.y, tf.up.y);
            float p = IL76AiTakeoffLogic.RollRateDeg(tf.InverseTransformDirection(rb.angularVelocity).z);
            if (float.IsNaN(ias) || float.IsInfinity(ias) || float.IsNaN(radarAlt) || float.IsInfinity(radarAlt) || float.IsNaN(bank) || float.IsNaN(p) || float.IsInfinity(p))
            {
                Idle(IL76AiTakeoffSkip.NonFinite, state);
                return;
            }
            float w = assistOn ? IL76AiTakeoffLogic.Weight(radarAlt, ias, IL76Config.AiTakeoffAssist.MaxRadarAlt, IL76Config.AiTakeoffAssist.FadeRadarAltStart,
                IL76Config.AiTakeoffAssist.FadeRadarAltEnd, IL76Config.AiTakeoffAssist.MaxIas, IL76Config.AiTakeoffAssist.FadeIasStart,
                IL76Config.AiTakeoffAssist.FadeIasEnd) : 0f;
            bool powerActive = powerOn && IL76Config.AiTakeoffAssist.FullAtIas > 0f && ias < IL76Config.AiTakeoffAssist.FullAtIas;
            if (!(w > 0f) && !powerActive) { Idle(IL76AiTakeoffSkip.OutOfEnvelope, state); return; }
            var inputs = a.GetInputs();
            if (inputs == null) return;

            if (!Engaged)
            {
                Engaged = true;
                if (EngageTime < 0f) EngageTime = Time.time;
                else ReEngagements++;                         // same episode, after a climb-out exit: counted silently
            }
            LastSkip = IL76AiTakeoffLogic.SkipName(IL76AiTakeoffSkip.None);
            LastActiveTime = Time.time;
            LastRadarAlt = radarAlt; LastIas = ias; LastBankDeg = bank; LastRollRateDegS = p; LastWeight = w;
            float native = inputs.roll;
            if (w > 0f)
            {
                float cmd = IL76AiTakeoffLogic.Command(bank, p, IL76Config.AiTakeoffAssist.RollGainPerDeg, IL76Config.AiTakeoffAssist.RateGainPerDegS);
                float roll = IL76AiTakeoffLogic.Roll(native, cmd, w);
                inputs.roll = roll;
                LastNativeRoll = native; LastCommand = cmd; LastRoll = roll;
                ActiveSteps++; TotalActiveSteps++;
                if (IL76AiTakeoffLogic.Saturated(cmd)) { SaturatedSteps++; TotalSaturatedSteps++; }
                if (w < 1f) FadedSteps++;
                float ab = Math.Abs(bank), ap = Math.Abs(p);
                if (ab > MaxAbsBankActiveDeg) { MaxAbsBankActiveDeg = ab; maxBankRadarAlt = radarAlt; maxBankIas = ias; }
                if (ap > MaxAbsRollRateActiveDegS) MaxAbsRollRateActiveDegS = ap;
            }
            if (powerActive) PowerStep(a, inputs, ias);
            if (!engageLogged)
            {
                engageLogged = true;
                IL76Log.Info("AI take-off assist (L70) engaged on " + owner.DisplayName + " (episode " + Episodes + "): pilot state " + StateName(state) +
                    ", radarAlt " + F(radarAlt) + " m, IAS " + F(ias) + " m/s, bank " + F(bank) + " deg, p " + F(p) + " deg/s; roll = clamp(-" +
                    F(IL76Config.AiTakeoffAssist.RollGainPerDeg) + " x bank - " + F(IL76Config.AiTakeoffAssist.RateGainPerDegS) + " x p, -1, 1) at full authority, " +
                    "faded over radarAlt " + F(IL76Config.AiTakeoffAssist.FadeRadarAltStart) + "-" + F(IL76Config.AiTakeoffAssist.FadeRadarAltEnd) + " m and IAS " +
                    F(IL76Config.AiTakeoffAssist.FadeIasStart) + "-" + F(IL76Config.AiTakeoffAssist.FadeIasEnd) + " m/s (weight = max of the two); first step weight " +
                    F(w) + ", native roll " + F(native) + " -> " + F(inputs.roll) + "; assist " + (assistOn ? "on" : "OFF") + ", power schedule " +
                    (powerOn ? "ON (cap " + F(IL76Config.AiTakeoffAssist.ShaftPowerCapW) + " W to " + F(IL76Config.AiTakeoffAssist.CapToIas) + " m/s, full at " +
                    F(IL76Config.AiTakeoffAssist.FullAtIas) + " m/s)" : "off") + ".");
            }
        }

        /// <summary>R0b (Il-76, turbofans): the CI-109 shaft-power schedule has no turbofan meaning (no prop, no gearbox); the
        /// switch stays for config compatibility and the step is a no-op, so the throttle is always native.</summary>
        void PowerStep(Aircraft a, ControlInputs inputs, float ias) { LastThrottleCap = 1f; }

        /// <summary>A new stint of the AI in AIPilotTakeoffState with the gate open: fresh counters, one engage line and one summary to come.</summary>
        void OpenEpisode()
        {
            EpisodeOpen = true;
            Episodes++; TotalEpisodes++;
            engageLogged = summaryLogged = false;
            EngageTime = -1f;
            ReEngagements = 0;
            ActiveSteps = SaturatedSteps = FadedSteps = PowerCappedSteps = 0;
            MaxAbsBankActiveDeg = MaxAbsRollRateActiveDegS = MaxShaftPowerCappedW = 0f;
            MinThrottleCap = 1f;
            maxBankRadarAlt = maxBankIas = 0f;
        }

        /// <summary>The gate closed (state left, player, remote, switches off): disengage, end the episode.</summary>
        void CloseEpisode(IL76AiTakeoffSkip s, PilotBaseState state)
        {
            string name = IL76AiTakeoffLogic.SkipName(s);   // no boxing: runs on every FilterInputs call outside the assist (review b4 F2)
            LastSkip = name;
            if (!EpisodeOpen) return;
            End(name + " (pilot state " + StateName(state) + ")");
            EpisodeOpen = false;
            if (ReEngagements > 0)
                IL76Log.Info("AI take-off assist (L70) episode " + Episodes + " on " + owner.DisplayName + " closed (" + name + "): re-engaged " + ReEngagements +
                    " time(s) after its summary; episode totals: active steps " + ActiveSteps + ", saturated " + SaturatedSteps + ", max |bank| while active " +
                    F(MaxAbsBankActiveDeg) + " deg.");
        }

        /// <summary>In the take-off state but nothing to do this step (out of the envelope, non-finite state): disengage, the episode stays open.</summary>
        void Idle(IL76AiTakeoffSkip s, PilotBaseState state)
        {
            string name = IL76AiTakeoffLogic.SkipName(s);   // no boxing: runs on every out-of-envelope step in the take-off state (review b4 F2)
            LastSkip = name;
            if (Engaged) End(name + " (pilot state " + StateName(state) + ")");
        }

        /// <summary>Disengage; the summary line is logged once per episode (the first disengagement).</summary>
        void End(string reason)
        {
            if (!Engaged) return;
            Engaged = false;
            LastExitReason = reason;
            if (summaryLogged) return;
            summaryLogged = true;
            float dur = EngageTime >= 0f ? LastActiveTime - EngageTime : 0f;
            string pct = ActiveSteps > 0 ? (100.0 * SaturatedSteps / ActiveSteps).ToString("0.#", CultureInfo.InvariantCulture) : "0";
            IL76Log.Info("AI take-off assist (L70) disengaged on " + owner.DisplayName + " (episode " + Episodes + ", " + reason + "): active steps " +
                ActiveSteps + " over " + F(dur) + " s, saturated " + SaturatedSteps + " (" + pct + " %), faded " + FadedSteps + "; max |bank| while active " +
                F(MaxAbsBankActiveDeg) + " deg (radarAlt " + F(maxBankRadarAlt) + " m, IAS " + F(maxBankIas) + " m/s), max |p| " + F(MaxAbsRollRateActiveDegS) +
                " deg/s; last active radarAlt " + F(LastRadarAlt) + " m, IAS " + F(LastIas) + " m/s, bank " + F(LastBankDeg) + " deg, weight " + F(LastWeight) +
                "; power schedule " + (PowerCappedSteps > 0 ? "capped " + PowerCappedSteps + " steps, min throttle cap " + F(MinThrottleCap) + ", max shaft power while capped " +
                F(MaxShaftPowerCappedW) + " W (cap " + F(IL76Config.AiTakeoffAssist.ShaftPowerCapW) + " W)" : "no cap applied") + ".");
        }

        protected override void FixedStep(float dt)
        {
            if (!Engaged || LastActiveTime < 0f) return;
            float silent = Time.time - LastActiveTime;
            if (silent > IL76Config.AiTakeoffAssist.SilentEndSeconds)
                End("no assisted FilterInputs call for " + F(silent) + " s, last skip " + LastSkip);
        }

        // Stateless per step (the AI rewrites every input each step): nothing native to hand back; close an open episode's log.
        protected override void RestoreNative() { End("switch off / plugin unload"); EpisodeOpen = false; }

        protected override void ReleaseOnTeardown() { End("aircraft destroyed"); EpisodeOpen = false; }
    }

    /// <summary>Aircraft.FilterInputs (public): L70 AI take-off assist after the native filter (IL76AiTakeoffAssist); same hook and gate
    /// pattern as IL76Patch_GroundPitchClamp (independent: the clamp writes only pitch, the assist only roll / the capped throttle).</summary>
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    static class IL76Patch_AiTakeoffAssist
    {
        static bool Prepare()
        {
            IL76AiTakeoffAssist.EnsureInitialized();
            return true;
        }

        static void Postfix(Aircraft __instance)
        {
            if (__instance == null) return;
            var def = __instance.definition;
            if (def == null || !string.Equals(def.jsonKey, IL76Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { IL76AircraftController.Get(__instance)?.AiTakeoffAssist?.Apply(); }
            catch (Exception e) { IL76Log.WarnOnce("aitakeoff:fail", "AI take-off assist postfix failed; native controls kept: " + e.Message); }
        }
    }
}
