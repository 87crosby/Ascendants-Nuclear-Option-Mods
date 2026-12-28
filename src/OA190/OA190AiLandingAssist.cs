// OA190AiLandingAssist (0.1.5 / runtime 0.1.1): AI-only taildragger landing flare, main-wheel touchdown transition, anti-bounce
// pitch control, progressive braking, wings-level damping, and damped runway-centerline rollout steering for locally simulated
// AI-piloted OA-190s in AIPilotLandingState.
// Cause (observed in 0.1.4 L14a / L14b TestGame runs 20261205-085836 and 20261205-090211):
//   1. Native AIPilotLandingState.StabilizedApproach cuts throttle at touchdownTime < 2 s (radarAlt ~8.7 m) with only a +5 m
//      glideslope offset and never flares a taildragger: OA-190 strikes mains-first at -3.23 m/s (std) / -4.24 m/s (heavy) vs the
//      -3.05 m/s gear sink gate, kicking pitch up to +14.2 deg (q = +39 deg/s) and ballooning airborne for 2.43-2.48 s.
//   2. Native TouchedDown holds full brake = 1.0 within 0.5 s while still at 60+ m/s and applies undamped rudder steering,
//      inducing a taildragger ground-loop on heavy rollout (L14b cross-track 69.5 m, off runway).
//   3. Native AutopilotPlane.AutoAim zeroes bank error while radarAlt <= 1.0 m (AutopilotPlane.cs:100-114; noted in L70).
// Gated by the existing [Features] AiTakeoffAssist switch (AI-only, LocalSim, no player aircraft ever touched; zero new config switches).
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace OA190Runtime
{
    public sealed class OA190AiLandingAssist : OA190Feature
    {
        // AIPilotLandingState.LandingMode enum values (Assembly-CSharp babdd626, AIPilotLandingState.cs:8-16)
        const int ModeJoiningPattern = 0;
        const int ModeTurningToFinal = 1;
        const int ModeStabilizedApproach = 2;
        const int ModeTouchedDown = 4;
        const int ModeAbortingLanding = 5;

        static readonly FieldInfo LandingModeField = typeof(AIPilotLandingState).GetField("landingMode", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly MethodInfo SwitchModeMethod = typeof(AIPilotLandingState).GetMethod("SwitchMode", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> AdjustedLandingSpeedField = OA190Reflect.Field<AIPilotLandingState, float>("adjustedLandingSpeed");
        static readonly AccessTools.FieldRef<AIPilotLandingState, Airbase.Runway.RunwayUsage> RunwayUsageField = OA190Reflect.Field<AIPilotLandingState, Airbase.Runway.RunwayUsage>("runwayUsage");
        static readonly AccessTools.FieldRef<AIPilotLandingState, bool> ReachedFinalField = OA190Reflect.Field<AIPilotLandingState, bool>("reachedFinal");
        static readonly object[] TurnArgs = BuildModeArgs(ModeTurningToFinal);
        static readonly object[] TouchedDownArgs = BuildModeArgs(ModeTouchedDown);

        static object[] BuildModeArgs(int mode)
        {
            if (LandingModeField == null || !LandingModeField.FieldType.IsEnum) return null;
            return new object[] { Enum.ToObject(LandingModeField.FieldType, mode) };
        }

        public long PatternCappedSteps { get; private set; }
        public long PatternCaptures { get; private set; }
        public long InboundCaptures { get; private set; }
        public long HopRecoverySteps { get; private set; }
        public long FlareSteps { get; private set; }
        public long TouchdownSwitches { get; private set; }
        public long RolloutSteps { get; private set; }
        public long RollAssistSteps { get; private set; }
        public long TailwheelLockSteps { get; private set; }
        public float MaxAbsBankRolloutDeg { get; private set; }
        bool engageLogged;
        bool yawTrimSeeded;
        float yawTrim;
        bool tailwheelLocked;
        float lastLandingStepTime = -10f;
        AIPilotLandingState wheelContactState;
        float firstWheelContactTime;

        /// <summary>True only while an AI-piloted OA-190 is actively in Stabilized_Approach or high-speed Touched_Down rollout (&gt; 28 m/s);
        /// auto-expires within 0.15 s if the AI leaves AIPilotLandingState for taxi or go-around.</summary>
        internal bool IsTailwheelLocked => !Failed && tailwheelLocked && (Time.fixedTime - lastLandingStepTime <= 0.15f);

        internal void RecordTailwheelLock() => TailwheelLockSteps++;

        public OA190AiLandingAssist(OA190AircraftController owner) : base(owner, "AiLandingAssist")
        {
            OA190AiTakeoffAssist.EnsureInitialized();
        }

        public override bool Enabled => false;

        bool ActiveFor(AIPilotLandingState state)
        {
            var a = Aircraft;
            return !Failed && state != null && LandingModeField != null && a != null && a.LocalSim && a.Player == null
                && owner.Mode == OA190SimMode.Local && OA190Plugin.On(OA190AiTakeoffAssist.Switch) && a.rb != null;
        }

        // Adjust the target before the native pitch controller integrates the
        // tracking error. Both y coordinates are global, even after origin shifts.
        internal void GuideBase(AIPilotLandingState state, ref GlobalPosition waypoint)
        {
            if (!ActiveFor(state) || RunwayUsageField == null ||
                Convert.ToInt32(LandingModeField.GetValue(state)) != ModeJoiningPattern) return;
            var usage = RunwayUsageField(state);
            if (usage.Runway == null || usage.Runway.GetVelocity().sqrMagnitude > 0.01f) return;
            Vector3 axis = usage.GetDirection();
            axis.y = 0f;
            if (axis.sqrMagnitude < 1e-6f) return;
            axis.Normalize();
            var touchdown = usage.GetTouchdownPoint();
            Vector3 off = Aircraft.transform.position - touchdown.ToLocalPosition();
            Vector3 v = Aircraft.rb.velocity;
            float track = OA190AiLandingLogic.SignedHeadingErrorDeg(v.x, v.z, axis.x, axis.z);
            float next = OA190AiLandingLogic.BaseWaypointY(waypoint.y, touchdown.y,
                -Vector3.Dot(off, axis), off.x * axis.z - off.z * axis.x, track, Aircraft.speed);
            if (!(next > waypoint.y)) return;
            if (BaseWaypointsRaised++ == 0)
                OA190Log.Info("AI landing: raising base waypoint from " + OA190AiTakeoffAssist.F(waypoint.y) +
                    " to " + OA190AiTakeoffAssist.F(next) + " m on " + owner.DisplayName + ".");
            waypoint.y = next;
        }

        public long BaseWaypointsRaised { get; private set; }

        internal bool HoldGear(AIPilotLandingState state) =>
            ActiveFor(state) && Convert.ToInt32(LandingModeField.GetValue(state)) == ModeAbortingLanding &&
            OA190AiLandingLogic.HoldGoAroundGear(Aircraft.radarAlt, Aircraft.rb.velocity.y);

        // TouchedDown calls SwitchMode(Aborting_Landing) and deregisters the runway on
        // the very first frame above 1 m. Do not undo an abort after deregistration.
        // Tide over a short hop with our existing rollout controls in the postfix instead.
        internal bool RecoveringHop(AIPilotLandingState state)
        {
            if (state != wheelContactState || !ActiveFor(state) || RunwayUsageField == null ||
                Time.fixedTime - lastLandingStepTime > 0.15f || Time.fixedTime - firstWheelContactTime > 2.5f ||
                Convert.ToInt32(LandingModeField.GetValue(state)) != ModeTouchedDown) return false;
            var a = Aircraft;
            if (a.gearState != LandingGear.GearState.LockedExtended || a.GetInputs() == null) return false;
            var usage = RunwayUsageField(state);
            if (usage.Runway == null || usage.Runway.GetVelocity().sqrMagnitude > 0.01f) return false;
            Vector3 axis = usage.GetDirection();
            axis.y = 0f;
            if (axis.sqrMagnitude < 1e-6f) return false;
            axis.Normalize();
            var tf = a.transform;
            Vector3 pos = tf.position;
            if (Vector3.Dot(pos - usage.GetStart().position, axis) < 0f) return false;
            Vector3 left = usage.GetEnd().position - pos;
            Vector3 v = a.rb.velocity;
            float bank = OA190AiTakeoffLogic.BankDeg(tf.right.y, tf.up.y);
            float heading = OA190AiLandingLogic.SignedHeadingErrorDeg(tf.forward.x, tf.forward.z, axis.x, axis.z);
            if (!OA190AiLandingLogic.CanSettleHop(Time.fixedTime - firstWheelContactTime, a.radarAlt, v.y,
                Vector3.Dot(v, axis), bank, heading, left.x * axis.z - left.z * axis.x, Vector3.Dot(left, axis))) return false;
            HopRecoverySteps++;
            if (HopRecoverySteps == 1)
                OA190Log.Info("AI landing: settling brief main-wheel rebound over runway on " + owner.DisplayName + ".");
            return true;
        }

        internal void OnLandingFixedUpdate(AIPilotLandingState state)
        {
            if (Failed || state == null || LandingModeField == null) { tailwheelLocked = false; return; }
            var a = Aircraft;
            if (a == null || !a.LocalSim || a.Player != null) { tailwheelLocked = false; return; }
            if (owner.Mode != OA190SimMode.Local) { tailwheelLocked = false; return; }
            if (!OA190Plugin.On(OA190AiTakeoffAssist.Switch)) { tailwheelLocked = false; return; }
            Rigidbody rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) { tailwheelLocked = false; return; }

            try { Step(a, rb, inputs, state); }
            catch (Exception e) { tailwheelLocked = false; Fail(e); }
        }

        // Supplement the native two-second waypoint test with continuous runway-relative
        // capture. Keep the native pilot, assigned runway, traffic checks, go-arounds,
        // terrain following and gear sequencing. Never force a transition to Stabilized.
        void GuidePattern(Aircraft a, Rigidbody rb, ControlInputs inputs, AIPilotLandingState state,
            int mode, float airspeed, float reference, float bank)
        {
            if (RunwayUsageField == null || ReachedFinalField == null || SwitchModeMethod == null || TurnArgs == null) return;
            var usage = RunwayUsageField(state);
            if (usage.Runway == null || usage.Runway.GetVelocity().sqrMagnitude > 0.01f) return;
            Vector3 axis = usage.GetDirection();
            axis.y = 0f;
            if (axis.sqrMagnitude < 1e-6f) return;
            axis.Normalize();
            Vector3 right = new Vector3(axis.z, 0f, -axis.x);
            Vector3 off = a.transform.position - usage.GetTouchdownPoint().ToLocalPosition();
            float distance = -Vector3.Dot(off, axis);
            float cross = Vector3.Dot(off, right);
            Vector3 velocity = rb.velocity;
            float track = OA190AiLandingLogic.SignedHeadingErrorDeg(velocity.x, velocity.z, axis.x, axis.z);
            if (float.IsNaN(track)) return;
            if (mode == ModeTurningToFinal && ReachedFinalField(state))
            {
                inputs.throttle = OA190AiLandingLogic.InboundThrottle(inputs.throttle, airspeed, reference,
                    off.y, a.radarAlt, distance, track, velocity.y);
                return;
            }
            if (mode == ModeJoiningPattern)
            {
                bool inbound = distance > 1200f && Mathf.Abs(track) < 30f && Mathf.Abs(cross) < 0.20f * distance;
                float throttle = OA190AiLandingLogic.PatternThrottle(inputs.throttle, airspeed, reference,
                    off.magnitude, inbound, a.radarAlt, velocity.y, bank);
                if (throttle < inputs.throttle)
                {
                    inputs.throttle = throttle;
                    PatternCappedSteps++;
                }
                if (a.radarAlt < 50f || !OA190AiLandingLogic.CanJoinFinal(distance, cross, off.y, track, airspeed, reference)) return;
                SwitchModeMethod.Invoke(state, TurnArgs);
                PatternCaptures++;
            }
            if (!ReachedFinalField(state) && a.radarAlt > 35f &&
                OA190AiLandingLogic.CanTurnInbound(distance, cross, off.y, track, reference))
            {
                ReachedFinalField(state) = true;
                InboundCaptures++;
                OA190Log.Info("AI landing inbound on " + owner.DisplayName + ": distance " +
                    OA190AiTakeoffAssist.F(distance) + " m, cross " + OA190AiTakeoffAssist.F(cross) +
                    " m, track " + OA190AiTakeoffAssist.F(track) + " deg, TAS " +
                    OA190AiTakeoffAssist.F(airspeed) + " m/s, capped steps " + PatternCappedSteps + ".");
            }
        }

        void Step(Aircraft a, Rigidbody rb, ControlInputs inputs, AIPilotLandingState state)
        {
            int mode = Convert.ToInt32(LandingModeField.GetValue(state));
            if (mode != ModeTouchedDown || Time.fixedTime - lastLandingStepTime > 0.15f) wheelContactState = null;
            if (mode != ModeStabilizedApproach && mode != ModeTouchedDown)
            {
                yawTrimSeeded = false;
                yawTrim = 0f;
                tailwheelLocked = false;
                if (mode != ModeJoiningPattern && mode != ModeTurningToFinal) return;
            }
            else lastLandingStepTime = Time.fixedTime;

            float adjSpeed = AdjustedLandingSpeedField != null ? AdjustedLandingSpeedField(state) : 62f;
            if (adjSpeed < 45f || adjSpeed > 85f || float.IsNaN(adjSpeed)) adjSpeed = 62f;

            var tf = a.transform;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 air = rb.velocity - (level != null ? level.GetWind(tf.GlobalPosition()) : Vector3.zero);
            float ias = air.magnitude;
            float radarAlt = a.radarAlt;
            if (float.IsNaN(ias) || float.IsInfinity(ias) || float.IsNaN(radarAlt) || float.IsInfinity(radarAlt)) return;

            if (mode == ModeJoiningPattern || mode == ModeTurningToFinal)
            {
                float bank = OA190AiTakeoffLogic.BankDeg(tf.right.y, tf.up.y);
                float p = OA190AiTakeoffLogic.RollRateDeg(tf.InverseTransformDirection(rb.angularVelocity).z);
                inputs.roll = OA190AiLandingLogic.FinalTurnBankGuard(inputs.roll, bank, p);
                GuidePattern(a, rb, inputs, state, mode, ias, adjSpeed, bank);
                return;
            }

            bool anyMain = false, tailDown = false;
            if (owner.PropTorqueTrim != null) owner.PropTorqueTrim.GetGearContact(out anyMain, out tailDown);
            bool onWheels = anyMain || tailDown;

            float pitchDeg = OA190GroundClampLogic.AttitudeDeg(tf.forward.y);
            Vector3 localW = tf.InverseTransformDirection(rb.angularVelocity);
            float noseUpRateDegS = -localW.x * Mathf.Rad2Deg;
            float yawRateDegS = localW.y * Mathf.Rad2Deg;

            if (mode == ModeStabilizedApproach)
            {
                tailwheelLocked = true;
                if (a.gearState == LandingGear.GearState.LockedRetracted) a.SetGear(true);
                inputs.throttle = OA190AiLandingLogic.FinalThrottle(inputs.throttle, radarAlt, ias, adjSpeed);

                // Taildragger main-wheel touchdown latch (native only switches at radarAlt < 0.1 m, missing 2-point contact at 0.15..0.45 m)
                if (anyMain && radarAlt < 0.85f && ias < adjSpeed + 25f && SwitchModeMethod != null && TouchedDownArgs != null)
                {
                    yawTrim = Mathf.Clamp(inputs.yaw, -0.20f, 0.85f);
                    yawTrimSeeded = true;
                    SwitchModeMethod.Invoke(state, TouchedDownArgs);
                    TouchdownSwitches++;
                    inputs.throttle = 0f;
                    mode = ModeTouchedDown;
                }
                else
                {
                    yawTrimSeeded = false;
                    yawTrim = 0f;
                    // Smooth AI flare below 9.5 m radarAlt to arrest sink from -3.5..-4.2 m/s down to ~-1.35 m/s
                    if (!onWheels && radarAlt < 9.5f && ias > 40f)
                    {
                        inputs.pitch = OA190AiLandingLogic.FlarePitch(inputs.pitch, radarAlt, rb.velocity.y, pitchDeg, noseUpRateDegS, ias, adjSpeed);
                        FlareSteps++;
                        float thrFloor = OA190AiLandingLogic.FlareThrottleFloor(radarAlt, ias, adjSpeed);
                        if (thrFloor > inputs.throttle) inputs.throttle = thrFloor;
                        if (!engageLogged)
                        {
                            engageLogged = true;
                            OA190Log.Info("AI landing assist engaged on " + owner.DisplayName + ": flare at radarAlt " +
                                OA190AiTakeoffAssist.F(radarAlt) + " m, IAS " + OA190AiTakeoffAssist.F(ias) + " m/s (adjLanding " +
                                OA190AiTakeoffAssist.F(adjSpeed) + " m/s), vs " + OA190AiTakeoffAssist.F(rb.velocity.y) + " m/s.");
                        }
                    }
                    if (onWheels || radarAlt < 2.5f) ApplyWingsLevel(tf, rb, inputs);
                    return;
                }
            }

            if (mode == ModeTouchedDown)
            {
                if (anyMain && wheelContactState != state)
                {
                    firstWheelContactTime = Time.fixedTime;
                    wheelContactState = state;
                }
                RolloutSteps++;
                bool tailUnlocked = ias <= 28f;
                tailwheelLocked = !tailUnlocked;
                if (ias > 16f) inputs.throttle = 0f;
                // Anti-bounce wheel-landing attitude above adjLandingSpeed - 9 m/s, then firm aft stick to plant the locked tailwheel early
                inputs.pitch = OA190AiLandingLogic.RolloutPitch(inputs.pitch, pitchDeg, noseUpRateDegS, ias, adjSpeed, anyMain, tailDown,
                    OA190Config.GroundPitchClamp.MinAttitudeDeg, OA190Config.GroundPitchClamp.GainPerDeg, OA190Config.GroundPitchClamp.LookaheadSeconds);
                // Progressive braking (0 while airborne on any brief hop, 0.65 above 45 m/s, ramping to 0.95 at 25 m/s)
                inputs.brake = OA190AiLandingLogic.RolloutBrake(inputs.brake, ias, onWheels);
                if (onWheels || radarAlt < 2.5f) ApplyWingsLevel(tf, rb, inputs);

                // Damped runway centerline tracking while rolling out above taxi speed
                if (ias > 14f)
                {
                    if (!yawTrimSeeded)
                    {
                        yawTrim = Mathf.Clamp(inputs.yaw, -0.20f, 0.85f);
                        yawTrimSeeded = true;
                    }
                    bool hasRw = false;
                    float hdgErrDeg = 0f, crossErrM = 0f;
                    if (RunwayUsageField != null)
                    {
                        var usage = RunwayUsageField(state);
                        if (usage.Runway != null)
                        {
                            Vector3 rwDir = usage.GetDirection();
                            rwDir.y = 0f;
                            float rwLen = rwDir.magnitude;
                            if (rwLen > 1e-3f)
                            {
                                Vector3 rwFwd = rwDir / rwLen;
                                Vector3 rwRight = new Vector3(rwFwd.z, 0f, -rwFwd.x);
                                Vector3 nearest = usage.Runway.GetNearestPoint(tf.position, extend: false);
                                crossErrM = Vector3.Dot(tf.position - nearest, rwRight);
                                hdgErrDeg = OA190AiLandingLogic.SignedHeadingErrorDeg(tf.forward.x, tf.forward.z, rwFwd.x, rwFwd.z);
                                hasRw = !float.IsNaN(hdgErrDeg) && !float.IsNaN(crossErrM);
                            }
                        }
                    }
                    if (hasRw)
                        yawTrim = OA190AiLandingLogic.UpdateRolloutYawTrim(yawTrim, hdgErrDeg, crossErrM, ias, tailUnlocked, Time.fixedDeltaTime);
                    inputs.yaw = OA190AiLandingLogic.RolloutYaw(inputs.yaw, yawTrim, hdgErrDeg, crossErrM, yawRateDegS, ias, tailUnlocked, hasRw);
                }
            }
        }

        protected override void RestoreNative() => tailwheelLocked = false;
        protected override void ReleaseOnTeardown() => tailwheelLocked = false;

        void ApplyWingsLevel(Transform tf, Rigidbody rb, ControlInputs inputs)
        {
            float bank = OA190AiTakeoffLogic.BankDeg(tf.right.y, tf.up.y);
            float p = OA190AiTakeoffLogic.RollRateDeg(tf.InverseTransformDirection(rb.angularVelocity).z);
            if (float.IsNaN(bank) || float.IsNaN(p) || float.IsInfinity(p)) return;
            float cmd = OA190AiTakeoffLogic.Command(bank, p, OA190Config.AiTakeoffAssist.RollGainPerDeg, OA190Config.AiTakeoffAssist.RateGainPerDegS);
            inputs.roll = OA190AiTakeoffLogic.Roll(inputs.roll, cmd, 1f);
            RollAssistSteps++;
            float ab = Math.Abs(bank);
            if (ab > MaxAbsBankRolloutDeg) MaxAbsBankRolloutDeg = ab;
        }
    }

    [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState))]
    static class OA190Patch_AiLandingAssist
    {
        static bool Prefix(AIPilotLandingState __instance, Pilot pilot)
        {
            var a = pilot == null ? null : pilot.aircraft;
            if (a == null || a.radarAlt <= 1f || a.radarAlt > 2.25f || !OA190Plugin.IsOwned(a)) return true;
            try { return OA190AircraftController.Get(a)?.AiLandingAssist?.RecoveringHop(__instance) != true; }
            catch (Exception e) { OA190Log.WarnOnce("ailanding:hop", "Native bounce decision retained: " + e.Message); return true; }
        }

        static void Postfix(AIPilotLandingState __instance, Pilot pilot)
        {
            if (__instance == null || pilot == null) return;
            var a = pilot.aircraft;
            if (a == null) return;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, OA190Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { OA190AircraftController.Get(a)?.AiLandingAssist?.OnLandingFixedUpdate(__instance); }
            catch (Exception e) { OA190Log.WarnOnce("ailanding:fail", "AI landing assist postfix failed; native controls kept: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(Autopilot), nameof(Autopilot.TerrainWaypoint))]
    static class OA190Patch_AiLandingWaypoint
    {
        static void Postfix(Autopilot __instance, ref GlobalPosition __result)
        {
            var a = __instance.aircraft;
            if (a == null || !a.LocalSim || a.Player != null || !OA190Plugin.IsOwned(a)) return;
            var pilots = a.pilots;
            if (pilots == null || pilots.Length == 0 || pilots[0] == null ||
                !(pilots[0].currentState is AIPilotLandingState state)) return;
            try { OA190AircraftController.Get(a)?.AiLandingAssist?.GuideBase(state, ref __result); }
            catch (Exception e) { OA190Log.WarnOnce("ailanding:base", "Native base waypoint retained: " + e.Message); }
        }
    }

    // Native AbortingLanding calls SetGear(false) every physics step, even immediately
    // after bounce. Let the AI climb away, delaying only that explicit gear-up command.
    [HarmonyPatch(typeof(Aircraft), nameof(Aircraft.SetGear), new Type[] { typeof(bool) })]
    static class OA190Patch_AiLandingGear
    {
        static bool Prefix(Aircraft __instance, bool deployed)
        {
            if (deployed || !OA190Plugin.IsOwned(__instance) || !__instance.LocalSim || __instance.Player != null) return true;
            var pilots = __instance.pilots;
            if (pilots == null || pilots.Length == 0 || pilots[0] == null ||
                !(pilots[0].currentState is AIPilotLandingState state)) return true;
            try { return OA190AircraftController.Get(__instance)?.AiLandingAssist?.HoldGear(state) != true; }
            catch (Exception e) { OA190Log.WarnOnce("ailanding:gear", "Native gear decision retained: " + e.Message); return true; }
        }
    }

    /// <summary>AI-only landing tailwheel lock: holds the OA-190 steerable tailwheel straight (0 deg) while an AI OA-190 is in
    /// Stabilized_Approach or high-speed Touched_Down rollout (&gt; 28 m/s), eliminating touchdown tailwheel kicks and giving straight-line
    /// weathervane stability on 3-point settle without ever touching player aircraft or AI takeoff/taxi.</summary>
    [HarmonyPatch(typeof(LandingGear), "FixedUpdate")]
    static class OA190Patch_AiLandingTailwheelLock
    {
        static readonly AccessTools.FieldRef<LandingGear, bool> SteeringField = OA190Reflect.Field<LandingGear, bool>("steering");
        static readonly AccessTools.FieldRef<LandingGear, Aircraft> AircraftField = OA190Reflect.Field<LandingGear, Aircraft>("aircraft");
        static readonly AccessTools.FieldRef<LandingGear, float> SteeringAngleField = OA190Reflect.Field<LandingGear, float>("steeringAngle");
        static readonly AccessTools.FieldRef<LandingGear, GameObject> UnsprungField = OA190Reflect.Field<LandingGear, GameObject>("unsprung");

        static void Postfix(LandingGear __instance)
        {
            if (__instance == null || SteeringField == null || AircraftField == null || SteeringAngleField == null || UnsprungField == null) return;
            if (!SteeringField(__instance)) return;
            var a = AircraftField(__instance);
            if (a == null || a.Player != null || !a.LocalSim) return;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, OA190Names.DefinitionKey, StringComparison.Ordinal)) return;
            var assist = OA190AircraftController.Get(a)?.AiLandingAssist;
            if (assist == null || !assist.IsTailwheelLocked) return;
            SteeringAngleField(__instance) = 0f;
            var u = UnsprungField(__instance);
            if (u != null) u.transform.localEulerAngles = Vector3.zero;
            assist.RecordTailwheelLock();
        }
    }
}
