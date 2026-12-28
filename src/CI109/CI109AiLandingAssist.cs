// CI109AiLandingAssist (L89, 0.1.8): AI-only landing pattern speed discipline, taildragger wheel-touchdown transition, and low-altitude /
// rollout wings-level damping for locally simulated AI-piloted CI-109s in AIPilotLandingState.
// Cause (observed in 0.1.8 TestGame run 20261205-111314-ci109-ai-landing-clean):
//   1. Native AIPilotLandingState.JoinPattern targets cornerSpeed (130 m/s) + 0.02 * dist (~154 m/s); without airbrakes a sleek WWII fighter
//      cannot bleed 154 -> 51.5 m/s over a 2.1 km final, arriving over the threshold at ~93 m/s.
//   2. Native AIPilotLandingState.StabilizedApproach switches to Touched_Down only at radarAlt < 0.1 m; a taildragger rolling on its main
//      wheels has radarAlt 0.15..0.40 m, so native stays in Stabilized_Approach with zero brakes and pulls up (+5 m flare).
//   3. Native AutopilotPlane.AutoAim zeroes bank error while radarAlt <= 1.0 m (AutopilotPlane.cs:100-114; noted in L70), leaving the narrow-
//      track CI-109 without wings-level roll damping on landing rollout.
// Gated by the existing [Features] AiTakeoffAssist switch (AI-only, LocalSim, no player aircraft ever touched; zero new config switches).
using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace CI109Runtime
{
    public sealed class CI109AiLandingAssist : CI109Feature
    {
        // AIPilotLandingState.LandingMode enum values (Assembly-CSharp babdd626, AIPilotLandingState.cs:8-16)
        const int ModeJoiningPattern = 0;
        const int ModeTurningToFinal = 1;
        const int ModeStabilizedApproach = 2;
        const int ModeTouchedDown = 4;

        static readonly FieldInfo LandingModeField = typeof(AIPilotLandingState).GetField("landingMode", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly MethodInfo SwitchModeMethod = typeof(AIPilotLandingState).GetMethod("SwitchMode", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly AccessTools.FieldRef<AIPilotLandingState, float> AdjustedLandingSpeedField = CI109Reflect.Field<AIPilotLandingState, float>("adjustedLandingSpeed");
        static readonly object[] TouchedDownArgs = BuildTouchedDownArgs();

        static object[] BuildTouchedDownArgs()
        {
            if (LandingModeField == null || !LandingModeField.FieldType.IsEnum) return null;
            return new object[] { Enum.ToObject(LandingModeField.FieldType, ModeTouchedDown) };
        }

        public long PatternCappedSteps { get; private set; }
        public long TouchdownSwitches { get; private set; }
        public long RollAssistSteps { get; private set; }
        public float MaxAbsBankRolloutDeg { get; private set; }
        bool engageLogged;

        public CI109AiLandingAssist(CI109AircraftController owner) : base(owner, "AiLandingAssist")
        {
            CI109AiTakeoffAssist.EnsureInitialized();
        }

        public override bool Enabled => false;

        internal void OnLandingFixedUpdate(AIPilotLandingState state)
        {
            if (Failed || state == null || LandingModeField == null) return;
            var a = Aircraft;
            if (a == null || !a.LocalSim || a.Player != null) return;
            if (owner.Mode != CI109SimMode.Local) return;
            if (!CI109Plugin.On(CI109AiTakeoffAssist.Switch)) return;
            Rigidbody rb = a.rb;
            var inputs = a.GetInputs();
            if (rb == null || inputs == null) return;

            try { Step(a, rb, inputs, state); }
            catch (Exception e) { Fail(e); }
        }

        void Step(Aircraft a, Rigidbody rb, ControlInputs inputs, AIPilotLandingState state)
        {
            int mode = Convert.ToInt32(LandingModeField.GetValue(state));
            float adjSpeed = AdjustedLandingSpeedField != null ? AdjustedLandingSpeedField(state) : 52f;
            if (adjSpeed < 40f || adjSpeed > 80f || float.IsNaN(adjSpeed)) adjSpeed = 52f;

            var tf = a.transform;
            var level = NetworkSceneSingleton<LevelInfo>.i;
            Vector3 air = rb.velocity - (level != null ? level.GetWind(tf.GlobalPosition()) : Vector3.zero);
            float ias = air.magnitude;
            float radarAlt = a.radarAlt;
            if (float.IsNaN(ias) || float.IsInfinity(ias) || float.IsNaN(radarAlt) || float.IsInfinity(radarAlt)) return;

            bool onWheels = owner.PropTorqueTrim != null && owner.PropTorqueTrim.IsAnyGearOnGround();

            if (mode == ModeJoiningPattern)
            {
                // Cap downwind/base pattern speed so the clean CI-109 arrives on final near approach speed instead of 150 m/s
                float patTarget = adjSpeed + 22f;
                float tCap = Mathf.Clamp(0.32f - (ias - patTarget) * 0.06f, 0f, 0.65f);
                if (inputs.throttle > tCap)
                {
                    inputs.throttle = tCap;
                    PatternCappedSteps++;
                    if (!engageLogged)
                    {
                        engageLogged = true;
                        CI109Log.Info("AI landing assist (L89) active on " + owner.DisplayName + ": pattern target " +
                            CI109AiTakeoffAssist.F(patTarget) + " m/s (adjLanding " + CI109AiTakeoffAssist.F(adjSpeed) + " m/s).");
                    }
                }
                return;
            }

            if (mode == ModeTurningToFinal)
            {
                if (ias > adjSpeed + 14f) inputs.throttle = 0f;
                if (ias < 85f && a.gearState == LandingGear.GearState.LockedRetracted) a.SetGear(true);
                return;
            }

            if (mode == ModeStabilizedApproach)
            {
                if (a.gearState == LandingGear.GearState.LockedRetracted) a.SetGear(true);
                if (ias > adjSpeed + 6f) inputs.throttle = 0f;

                // Taildragger main-wheel touchdown transition (native checks radarAlt < 0.1 m, missing 2-point rollouts at 0.15..0.45 m)
                if (onWheels && radarAlt < 0.65f && ias < adjSpeed + 28f && SwitchModeMethod != null && TouchedDownArgs != null)
                {
                    SwitchModeMethod.Invoke(state, TouchedDownArgs);
                    TouchdownSwitches++;
                    inputs.throttle = 0f;
                    inputs.brake = Mathf.Max(inputs.brake, 0.25f);
                    mode = ModeTouchedDown;
                }
                else if (onWheels || radarAlt < 1.5f)
                {
                    ApplyWingsLevel(tf, rb, inputs);
                }
            }

            if (mode == ModeTouchedDown)
            {
                if (ias > 16f) inputs.throttle = 0f;
                // Negative pitch input = nose-up (stick aft); apply gently only below flying speed so we plant the tailwheel without ballooning.
                if (ias > 10f && ias < 35f) inputs.pitch = Mathf.Clamp(Mathf.Min(inputs.pitch, -0.25f), -1f, 1f);
                float maxBrake = ias > 38f ? 0.55f : 0.85f;
                if (inputs.brake > maxBrake) inputs.brake = maxBrake;
                if (onWheels || radarAlt < 2.0f) ApplyWingsLevel(tf, rb, inputs);
            }
        }

        void ApplyWingsLevel(Transform tf, Rigidbody rb, ControlInputs inputs)
        {
            float bank = CI109AiTakeoffLogic.BankDeg(tf.right.y, tf.up.y);
            float p = CI109AiTakeoffLogic.RollRateDeg(tf.InverseTransformDirection(rb.angularVelocity).z);
            if (float.IsNaN(bank) || float.IsNaN(p) || float.IsInfinity(p)) return;
            inputs.roll = CI109AiTakeoffLogic.Command(bank, p, CI109Config.AiTakeoffAssist.RollGainPerDeg, CI109Config.AiTakeoffAssist.RateGainPerDegS);
            RollAssistSteps++;
            float ab = Math.Abs(bank);
            if (ab > MaxAbsBankRolloutDeg) MaxAbsBankRolloutDeg = ab;
        }
    }

    [HarmonyPatch(typeof(AIPilotLandingState), nameof(AIPilotLandingState.FixedUpdateState))]
    static class CI109Patch_AiLandingAssist
    {
        static void Postfix(AIPilotLandingState __instance, Pilot pilot)
        {
            if (__instance == null || pilot == null) return;
            var a = pilot.aircraft;
            if (a == null) return;
            var def = a.definition;
            if (def == null || !string.Equals(def.jsonKey, CI109Names.DefinitionKey, StringComparison.Ordinal)) return;
            try { CI109AircraftController.Get(a)?.AiLandingAssist?.OnLandingFixedUpdate(__instance); }
            catch (Exception e) { CI109Log.WarnOnce("ailanding:fail", "AI landing assist postfix failed; native controls kept: " + e.Message); }
        }
    }
}
