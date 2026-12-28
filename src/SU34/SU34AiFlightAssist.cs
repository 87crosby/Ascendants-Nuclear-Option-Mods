// SU34AiFlightAssist (Su-34 0.1.4): AI-only takeoff rotation/tailstrike guard, landing approach/flare/touchdown transition,
// smooth rollout derotation, and low-altitude wings-level roll hold for locally simulated AI-piloted Su-34s.
//
// Strictly gated to SU34Plugin.IsOwned(a) && a.LocalSim && !a.simplePhysics && a.Player == null (player aircraft and every other
// aircraft take the exact native path untouched).
//
// Verified root causes addressed (decompiled Assembly-CSharp babdd626 + closed-loop Su-34 flight simulation):
//   1. Takeoff: native AIPilotTakeoffState rotates at 0.7 * takeoffSpeed and AutopilotPlane.cs:34 switches from nose-aim to velocity-aim
//      at radarAlt > 0.2 m WHILE still on main wheels (main gear z = -2.635 m behind root raises root by +0.33 m at +7 deg pitch),
//      causing tailstrike (> 13.2 deg) on loaded aircraft and a 22 deg climbout balloon followed by a post-handoff plunge at 75 m AGL.
//      Pre-FBW FilterInputs prefix delays rotation until energy speed vRotMin, enforces a smooth 10.2 deg ceiling below 15 m AGL and
//      14.5 deg ceiling below 75 m AGL (zero FBW integrator windup).
//   2. Landing: native AIPilotLandingState.StabilizedApproach switches to Touched_Down only at radarAlt < 0.1 m (line 251); a clean
//      flared main-wheel touchdown on the Su-34 has root radarAlt 0.22..0.36 m, so native misses touchdown, applies zero brakes, and
//      pulls up +5 m into a tailstrike or bounce abort. Pre-FBW prefix cushions steep sink rates below 16 m while capping pitch <= 10.5 deg
//      and smoothly derotates the nose after main-wheel contact; landing postfix deploys gear early, bleeds excess energy with throttle = 0
//      (opening airbrakes), transitions Stabilized_Approach -> Touched_Down on braked main-wheel contact, and ramps brakes smoothly.
//   3. Roll stability: AutopilotPlane.cs:100-114 zeroes bank error below radarAlt <= 1.0 m. Post-FBW FilterInputs postfix holds wings level
//      during low-altitude takeoff roll, final touchdown, and rollout.
//
// Zero part-name literals (S2 / D1 clean): main vs nose LandingGear are classified from LandingGear.braked / LandingGear.steering.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace SU34Runtime
{
    public sealed class SU34AiFlightAssist : SU34Feature
    {
        // AIPilotLandingState.LandingMode enum values (Assembly-CSharp babdd626, AIPilotLandingState.cs:8-16)
        const int ModeJoiningPattern = 0;
        const int ModeTurningToFinal = 1;
        const int ModeStabilizedApproach = 2;
        const int ModeTouchedDown = 4;

        public static ConfigEntry<bool> Switch;
        static bool initialized;

        static readonly AccessTools.FieldRef<LandingGear, bool> GearBrakedField = SU34Reflect.Field<LandingGear, bool>("braked");
        static readonly AccessTools.FieldRef<LandingGear, bool> GearSteeringField = SU34Reflect.Field<LandingGear, bool>("steering");
        static readonly FieldInfo LandingModeField = SU34Reflect.FieldInfo(typeof(AIPilotLandingState), "landingMode");
        static readonly MethodInfo SwitchModeMethod = AccessTools.Method(typeof(AIPilotLandingState), "SwitchMode");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> AdjLandingSpeedField = SU34Reflect.Field<AIPilotLandingState, float>("adjustedLandingSpeed");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> TouchdownTimeField = SU34Reflect.Field<AIPilotLandingState, float>("touchdownTime");
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> TimeOnGroundField = SU34Reflect.Field<AIPilotLandingState, float>("timeOnGround");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Transform> RunwayExitField = SU34Reflect.Field<AIPilotLandingState, Transform>("runwayExitPoint");
        static readonly object[] TouchedDownArgs = BuildTouchedDownArgs();

        static object[] BuildTouchedDownArgs()
        {
            if (LandingModeField == null || !LandingModeField.FieldType.IsEnum) return null;
            return new object[] { Enum.ToObject(LandingModeField.FieldType, ModeTouchedDown) };
        }

        // ---- per-aircraft diagnostics (QA reflection) ----
        public long TakeoffPitchSteps { get; private set; }
        public long ApproachPitchSteps { get; private set; }
        public long RolloutPitchSteps { get; private set; }
        public long RollAssistSteps { get; private set; }
        public long TouchdownSwitches { get; private set; }
        public long EarlyGearDeploys { get; private set; }
        public float MaxTakeoffPitchDeg { get; private set; }

        readonly List<LandingGear> mainGears = new List<LandingGear>(2);
        readonly List<LandingGear> noseGears = new List<LandingGear>(1);
        bool gearsScanned;
        bool takeoffLogged;
        bool landingLogged;

        internal static void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;
            Switch = SU34Plugin.BindSwitch("Features", "AiFlightAssist", true,
                "Su-34 AI only (0.1.4): takeoff rotation/tailstrike pitch guard, landing approach speed/flare/wheel-touchdown switch, " +
                "smooth rollout derotation, and low-altitude wings-level roll hold. Player aircraft and other types are never touched.");
        }

        public SU34AiFlightAssist(SU34AircraftController owner) : base(owner, "AiFlightAssist")
        {
            EnsureInitialized();
        }

        public override bool Enabled => false;

        bool ActiveForAi(Aircraft a) =>
            !Failed && a != null && a.LocalSim && !a.simplePhysics && a.Player == null
            && owner.Mode == SU34SimMode.Local && SU34Plugin.On(Switch);

        static PilotBaseState CurrentState(Aircraft a)
        {
            var pilots = a.pilots;
            if (pilots == null || pilots.Length == 0 || pilots[0] == null) return null;
            return pilots[0].currentState;
        }

        static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        void EnsureGears(Aircraft a)
        {
            if (gearsScanned) return;
            gearsScanned = true;
            mainGears.Clear();
            noseGears.Clear();
            var seen = new HashSet<LandingGear>();
            CollectGears(a.gameObject, seen);
            if (a.partLookup != null)
            {
                for (int i = 0; i < a.partLookup.Count; i++)
                {
                    var p = a.partLookup[i];
                    if (p != null && p.parentUnit == a) CollectGears(p.gameObject, seen);
                }
            }
        }

        void CollectGears(GameObject go, HashSet<LandingGear> seen)
        {
            if (go == null) return;
            var gears = go.GetComponentsInChildren<LandingGear>(true);
            for (int i = 0; i < gears.Length; i++)
            {
                var g = gears[i];
                if (g == null || !seen.Add(g)) continue;
                bool braked = GearBrakedField != null && GearBrakedField(g);
                bool steering = GearSteeringField != null && GearSteeringField(g);
                if (braked) mainGears.Add(g);
                else if (steering) noseGears.Add(g);
            }
        }

        void ReadWheelContact(Aircraft a, out bool mainOnGround, out bool noseOnGround)
        {
            EnsureGears(a);
            mainOnGround = false;
            noseOnGround = false;
            float thr = SU34Config.AiFlightAssist.WheelContactThreshold;
            for (int i = 0; i < mainGears.Count; i++)
            {
                var g = mainGears[i];
                if (g != null && g.enabled && g.WeightOnWheel(thr)) { mainOnGround = true; break; }
            }
            for (int i = 0; i < noseGears.Count; i++)
            {
                var g = noseGears[i];
                if (g != null && g.enabled && g.WeightOnWheel(thr)) { noseOnGround = true; break; }
            }
        }

        static float Airspeed(Aircraft a, Rigidbody rb)
        {
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 wind = level != null ? level.GetWind(a.transform.GlobalPosition()) : Vector3.zero;
            return (rb.velocity - wind).magnitude;
        }

        static float SafeAdjSpeed(AIPilotLandingState state, Aircraft a)
        {
            float adj = AdjLandingSpeedField != null ? AdjLandingSpeedField(state) : 0f;
            if (adj > 50f && adj < 200f && !float.IsNaN(adj)) return adj;
            var ap = a.GetAircraftParameters();
            return ap != null && ap.landingSpeed > 50f ? ap.landingSpeed : 108f;
        }

        /// <summary>Pre-FBW pitch guard (Aircraft.FilterInputs prefix): modifies raw stick command BEFORE FlyByWire integrates it.</summary>
        internal void OnPreFilterInputs()
        {
            var a = Aircraft;
            if (!ActiveForAi(a)) return;
            try { PreFilterStep(a); }
            catch (Exception e) { Fail(e); }
        }

        void PreFilterStep(Aircraft a)
        {
            var state = CurrentState(a);
            if (state == null) return;
            var rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) return;

            var tf = a.transform;
            float pitchDeg = SU34AiFlightLogic.PitchDeg(tf.forward.y);
            float pitchRateDeg = SU34AiFlightLogic.PitchRateDeg(tf.InverseTransformDirection(rb.angularVelocity).x);
            float radarAlt = a.radarAlt;
            float ias = Airspeed(a, rb);
            if (float.IsNaN(pitchDeg) || float.IsNaN(pitchRateDeg) || float.IsNaN(radarAlt) || float.IsNaN(ias)) return;

            if (state is AIPilotTakeoffState)
            {
                if (pitchDeg > MaxTakeoffPitchDeg) MaxTakeoffPitchDeg = pitchDeg;
                var ap = a.GetAircraftParameters();
                float toSpeed = ap != null && ap.takeoffSpeed > 40f ? ap.takeoffSpeed : 106f;
                float vRotMin = SU34AiFlightLogic.MinRotationSpeed(toSpeed, a.GetMass(),
                    SU34Config.AiFlightAssist.RefMassKg, SU34Config.AiFlightAssist.RotSpeedFactor, SU34Config.AiFlightAssist.MinRotSpeed);
                float before = inputs.pitch;
                float after = SU34AiFlightLogic.TakeoffPitch(before, radarAlt, ias, pitchDeg, pitchRateDeg,
                    vRotMin, SU34Config.AiFlightAssist.LowAltM, SU34Config.AiFlightAssist.LowPitchCapDeg,
                    SU34Config.AiFlightAssist.ClimbAltM, SU34Config.AiFlightAssist.ClimbPitchCapDeg);
                if (after != before)
                {
                    inputs.pitch = after;
                    TakeoffPitchSteps++;
                    if (!takeoffLogged)
                    {
                        takeoffLogged = true;
                        SU34Log.Info("AI flight assist active on " + owner.DisplayName + " (takeoff): vRotMin " + F(vRotMin) +
                            " m/s, pitch cap " + F(SU34Config.AiFlightAssist.LowPitchCapDeg) + "/" + F(SU34Config.AiFlightAssist.ClimbPitchCapDeg) + " deg.");
                    }
                }
                return;
            }

            if (state is AIPilotLandingState land && LandingModeField != null)
            {
                int mode = Convert.ToInt32(LandingModeField.GetValue(land));
                if (mode != ModeStabilizedApproach && mode != ModeTouchedDown) return;

                ReadWheelContact(a, out bool mainOnGround, out bool noseOnGround);
                float adjSpeed = SafeAdjSpeed(land, a);

                bool rolling = mode == ModeTouchedDown
                    || (mode == ModeStabilizedApproach && SU34AiFlightLogic.ShouldSwitchTouchedDown(mainOnGround, radarAlt, ias, adjSpeed));

                if (rolling)
                {
                    inputs.pitch = SU34AiFlightLogic.RolloutPitch(inputs.pitch, pitchDeg, pitchRateDeg, noseOnGround);
                    RolloutPitchSteps++;
                }
                else
                {
                    float before = inputs.pitch;
                    float after = SU34AiFlightLogic.ApproachPitch(before, radarAlt, rb.velocity.y, pitchDeg,
                        SU34Config.AiFlightAssist.FlareAltM, SU34Config.AiFlightAssist.MaxFlarePitchDeg);
                    if (after != before)
                    {
                        inputs.pitch = after;
                        ApproachPitchSteps++;
                    }
                }
            }
        }

        /// <summary>Post-FBW wings-level roll hold (Aircraft.FilterInputs postfix): restores bank damping where AutopilotPlane zeroes it below 1 m AGL.</summary>
        internal void OnPostFilterInputs()
        {
            var a = Aircraft;
            if (!ActiveForAi(a)) return;
            try { PostFilterStep(a); }
            catch (Exception e) { Fail(e); }
        }

        void PostFilterStep(Aircraft a)
        {
            var state = CurrentState(a);
            if (state == null) return;
            float w = 0f;
            float radarAlt = a.radarAlt;
            if (float.IsNaN(radarAlt) || float.IsInfinity(radarAlt)) return;

            if (state is AIPilotTakeoffState)
            {
                if (radarAlt < SU34Config.AiFlightAssist.RollFadeEndM)
                    w = SU34AiFlightLogic.Fade(radarAlt, SU34Config.AiFlightAssist.RollFadeStartM, SU34Config.AiFlightAssist.RollFadeEndM);
            }
            else if (state is AIPilotLandingState land && LandingModeField != null)
            {
                int mode = Convert.ToInt32(LandingModeField.GetValue(land));
                if (mode == ModeStabilizedApproach)
                {
                    ReadWheelContact(a, out bool mainOnGround, out bool noseOnGround);
                    if (mainOnGround || noseOnGround) w = 1f;
                    else if (radarAlt < SU34Config.AiFlightAssist.ApproachRollFadeEndM)
                        w = SU34AiFlightLogic.Fade(radarAlt, SU34Config.AiFlightAssist.ApproachRollFadeStartM, SU34Config.AiFlightAssist.ApproachRollFadeEndM);
                }
                else if (mode == ModeTouchedDown)
                {
                    ReadWheelContact(a, out bool mainOnGround, out bool noseOnGround);
                    if (mainOnGround || noseOnGround || radarAlt < 2.0f) w = 1f;
                }
            }

            if (!(w > 0f)) return;
            var rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) return;

            var tf = a.transform;
            float bank = SU34AiFlightLogic.BankDeg(tf.right.y, tf.up.y);
            float p = SU34AiFlightLogic.RollRateDeg(tf.InverseTransformDirection(rb.angularVelocity).z);
            if (float.IsNaN(bank) || float.IsNaN(p)) return;

            float cmd = SU34AiFlightLogic.RollCommand(bank, p, SU34Config.AiFlightAssist.RollGainPerDeg, SU34Config.AiFlightAssist.RateGainPerDegS);
            inputs.roll = SU34AiFlightLogic.BlendRoll(inputs.roll, cmd, w);
            RollAssistSteps++;
        }

        /// <summary>Landing state-machine assist (AIPilotLandingState.FixedUpdateState postfix): pattern speed discipline, early gear deploy,
        /// main-wheel touchdown mode switch, and smooth rollout braking.</summary>
        internal void OnLandingFixedUpdate(AIPilotLandingState state)
        {
            var a = Aircraft;
            if (!ActiveForAi(a) || state == null || LandingModeField == null) return;
            try { LandingStep(a, state); }
            catch (Exception e) { Fail(e); }
        }

        void LandingStep(Aircraft a, AIPilotLandingState state)
        {
            var rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) return;

            int mode = Convert.ToInt32(LandingModeField.GetValue(state));
            float ias = Airspeed(a, rb);
            float radarAlt = a.radarAlt;
            if (float.IsNaN(ias) || float.IsInfinity(ias) || float.IsNaN(radarAlt) || float.IsInfinity(radarAlt)) return;

            float adjSpeed = SafeAdjSpeed(state, a);
            var ap = a.GetAircraftParameters();
            float cruiseThr = ap != null ? ap.cruiseThrottle : 0.88f;

            if (mode == ModeJoiningPattern)
            {
                float cap = SU34AiFlightLogic.PatternThrottleCap(ias, adjSpeed, cruiseThr);
                if (inputs.throttle > cap) inputs.throttle = cap;
                return;
            }

            if (mode == ModeTurningToFinal)
            {
                if (ias > adjSpeed + SU34Config.AiFlightAssist.FinalTurnBleedExcessMs)
                    inputs.throttle = 0f;
                if (ias < SU34Config.AiFlightAssist.FinalTurnGearSpeed && a.gearState == LandingGear.GearState.LockedRetracted)
                {
                    a.SetGear(true);
                    EarlyGearDeploys++;
                }
                return;
            }

            if (mode == ModeStabilizedApproach)
            {
                if (a.gearState == LandingGear.GearState.LockedRetracted)
                {
                    a.SetGear(true);
                    EarlyGearDeploys++;
                }
                float tdTime = TouchdownTimeField != null ? TouchdownTimeField(state) : 0f;
                if (tdTime < SU34Config.AiFlightAssist.ApproachBleedWindowSec && ias > adjSpeed + SU34Config.AiFlightAssist.ApproachBleedExcessMs)
                    inputs.throttle = 0f;

                ReadWheelContact(a, out bool mainOnGround, out bool noseOnGround);
                if (SU34AiFlightLogic.ShouldSwitchTouchedDown(mainOnGround, radarAlt, ias, adjSpeed)
                    && SwitchModeMethod != null && TouchedDownArgs != null)
                {
                    SwitchModeMethod.Invoke(state, TouchedDownArgs);
                    TouchdownSwitches++;
                    inputs.throttle = 0f;
                    inputs.brake = Mathf.Max(inputs.brake, 0.25f);
                    if (!landingLogged)
                    {
                        landingLogged = true;
                        SU34Log.Info("AI flight assist active on " + owner.DisplayName + " (landing touchdown): switched to Touched_Down on main-wheel contact at radarAlt " +
                            F(radarAlt) + " m, IAS " + F(ias) + " m/s (adj " + F(adjSpeed) + " m/s).");
                    }
                    mode = ModeTouchedDown;
                }
            }

            if (mode == ModeTouchedDown)
            {
                float tog = TimeOnGroundField != null ? TimeOnGroundField(state) : 0f;
                Transform exitPt = RunwayExitField != null ? RunwayExitField(state) : null;
                // Once slowed below 25 m/s with an assigned runway exit after 2 s, let native TouchedDown taxi cleanly to the exit.
                if (exitPt != null && tog > 2f && ias < 25f) return;

                ReadWheelContact(a, out _, out bool noseOnGround);
                if (ias > 18f) inputs.throttle = 0f;
                inputs.brake = SU34AiFlightLogic.RolloutBrake(tog, noseOnGround);
            }
        }

        protected internal override void OnModeChanged(SU34SimMode previous, SU34SimMode current)
        {
            if (current == SU34SimMode.Local) gearsScanned = false;
        }

        protected override void RestoreNative() { }
    }

    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.FilterInputs))]
    static class SU34Patch_AiFlightFilterInputs
    {
        static bool Prepare() { SU34AiFlightAssist.EnsureInitialized(); SU34TakeoffStability.EnsureInitialized(); return true; }

        static void Prefix(Aircraft __instance, bool __runOriginal)
        {
            if (!__runOriginal || __instance == null) return;
            var def = __instance.definition;
            if (def == null || !string.Equals(def.jsonKey, SU34Names.DefinitionKey, StringComparison.Ordinal)) return;
            var ctrl = SU34AircraftController.Get(__instance);
            if (ctrl == null) return;
            try { ctrl.AiFlight?.OnPreFilterInputs(); }
            catch (Exception e) { SU34Log.WarnOnce("aiflight:prefilter", "AI flight assist pre-filter failed; native controls kept: " + e.Message); }
            try { ctrl.TakeoffStability?.OnPreFilterInputs(); }
            catch (Exception e) { SU34Log.WarnOnce("takeoffstab:prefilter", "Takeoff stability pre-filter failed; native controls kept: " + e.Message); }
        }

        static void Postfix(Aircraft __instance)
        {
            if (__instance == null) return;
            var def = __instance.definition;
            if (def == null || !string.Equals(def.jsonKey, SU34Names.DefinitionKey, StringComparison.Ordinal)) return;
            var ctrl = SU34AircraftController.Get(__instance);
            if (ctrl == null) return;
            try { ctrl.AiFlight?.OnPostFilterInputs(); }
            catch (Exception e) { SU34Log.WarnOnce("aiflight:postfilter", "AI flight assist post-filter failed; native controls kept: " + e.Message); }
            try { ctrl.TakeoffStability?.OnPostFilterInputs(); }
            catch (Exception e) { SU34Log.WarnOnce("takeoffstab:postfilter", "Takeoff stability post-filter failed; native controls kept: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState))]
    static class SU34Patch_AiFlightLanding
    {
        static bool Prepare() { SU34AiFlightAssist.EnsureInitialized(); return true; }

        static void Postfix(AIPilotLandingState __instance, Pilot pilot)
        {
            if (__instance == null || pilot == null) return;
            var a = pilot.aircraft;
            if (a == null) return;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, SU34Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { SU34AircraftController.Get(a)?.AiFlight?.OnLandingFixedUpdate(__instance); }
            catch (Exception e) { SU34Log.WarnOnce("aiflight:landing", "AI flight assist landing postfix failed; native controls kept: " + e.Message); }
        }
    }
}
