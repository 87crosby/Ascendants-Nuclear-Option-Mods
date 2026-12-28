using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using E = Mi26.Mi26Constants.Envelope;

namespace Mi26
{
    // F2-2 envelope protection (RULINGS-F2 route 2): a Mi-26-only FBW-style protection in the control path that BOTH the
    // player and the native AI use. Player: PilotPlayerState.FixedUpdateState -> Aircraft.FilterInputs
    // (PilotPlayerState.cs:68); native AI: AutopilotHelo.AutoAim :213, AutopilotHelo.BoresightAim :91, Autopilot.Hover
    // :281, AIHeloLandingState.FixedUpdateState :186 -> Aircraft.FilterInputs (Aircraft.cs:1607-1618) ->
    // HeloControlsFilter.Filter (HeloControlsFilter.cs:78-91). This PREFIX shapes the stick (pitch / roll rate commands)
    // and caps the collective BEFORE autoHover (:86) and HeloFlyByWire.Filter (:89, pure rate command :42, no attitude or
    // speed limit), so the native FBW then holds the shaped rate; RotorShaft reads the same ControlInputs (:507-516).
    // Inside the limits (attitude minus band and lead; V + lead * a <= overspeedOnsetMs) every input passes unchanged.
    // RULINGS-F3 (design.7): F3-3 bank limit at overspeed (BankLimit) and the F3-4 high-speed protections above
    // hsProtectStartMs (NoseUpCollectiveCap, RollStickLimit); inert at V <= hsProtectStartMs and ve <= bankOverspeedStartMs.
    // RULINGS-F4 (design.8): F4-7 pull protection (PullCollectiveCap, stick-independent, inert at V <= pullProtStartMs); the
    // shared player/AI collective ceiling is SharedPathCollectiveCap (pinned F4 interface, used by Mi26AiTuning.EnvelopeAiCap).
    // The SAME equations are modelled in Source/Tools/flight_replica3.py (envelope_accel / envelope_shape) and, for the
    // design.7 / design.8 parts, the F3/F4 envelope section of Source/Tools/flight_replica4.py (the GO replica); constants
    // come from airframe.json `envelope` through gen_constants (Mi26Constants.Envelope).
    internal static class Mi26Envelope
    {
        internal sealed class State
        {
            public bool init;
            public float v, t, a;            // last speed, last Time.fixedTime, filtered dV/dt
            public bool active;
            public float lastLog = -99f;
        }

        static readonly ConditionalWeakTable<HeloControlsFilter, State> States = new ConditionalWeakTable<HeloControlsFilter, State>();
        static readonly AccessTools.FieldRef<ControlsFilter, Aircraft> AircraftRef = AccessTools.FieldRefAccess<ControlsFilter, Aircraft>("aircraft");
        static bool errorLogged;

        // envelope_accel: once per physics step (Time.fixedTime advanced) a += (dV/dt - a) * min(dt / accelFilterS, 1)
        internal static float Accel(State s, float speed, float t)
        {
            if (!s.init) { s.init = true; s.v = speed; s.t = t; s.a = 0f; return 0f; }
            float dt = t - s.t;
            if (dt > 1e-6f)
            {
                s.a += ((speed - s.v) / dt - s.a) * Mathf.Min(dt / Mathf.Max(E.AccelFilterS, 1e-3f), 1f);
                s.v = speed; s.t = t;
            }
            return s.a;
        }

        // envelope_pitch_down_limit: nose-down attitude limit (deg) at the anticipated speed ve = V + overspeedLeadS * a
        internal static float PitchDownLimit(float ve)
        {
            if (ve <= E.OverspeedOnsetMs)
                return E.PitchDownLimitDeg + (E.PitchDownAtOnsetDeg - E.PitchDownLimitDeg)
                       * Mathf.Clamp01((ve - E.PitchDownFadeStartMs) / Mathf.Max(E.OverspeedOnsetMs - E.PitchDownFadeStartMs, 1e-3f));
            return E.PitchDownAtOnsetDeg + (E.PitchDownAtFullDeg - E.PitchDownAtOnsetDeg)
                   * Mathf.Clamp01((ve - E.OverspeedOnsetMs) / Mathf.Max(E.OverspeedFullMs - E.OverspeedOnsetMs, 1e-3f));
        }

        // envelope_collective_cap: 1 up to collectiveCapStartMs, linear to collectiveCapAtOnset at onset, to collectiveCapAtFull at full
        internal static float CollectiveCap(float v)
        {
            if (v <= E.OverspeedOnsetMs)
                return 1f + (E.CollectiveCapAtOnset - 1f)
                       * Mathf.Clamp01((v - E.CollectiveCapStartMs) / Mathf.Max(E.OverspeedOnsetMs - E.CollectiveCapStartMs, 1e-3f));
            return E.CollectiveCapAtOnset + (E.CollectiveCapAtFull - E.CollectiveCapAtOnset)
                   * Mathf.Clamp01((v - E.OverspeedOnsetMs) / Mathf.Max(E.OverspeedFullMs - E.OverspeedOnsetMs, 1e-3f));
        }

        // F3-3 (RULINGS-F3, design.7) envelope_bank_limit: bankLimitDeg up to ve = bankOverspeedStartMs, linear to
        // bankAtOverspeedDeg at bankOverspeedEndMs, held (the pitch limit alone does not hold the speed in a 45 deg bank).
        internal static float BankLimit(float ve)
        {
            return E.BankLimitDeg + (E.BankAtOverspeedDeg - E.BankLimitDeg)
                   * Mathf.Clamp01((ve - E.BankOverspeedStartMs) / Mathf.Max(E.BankOverspeedEndMs - E.BankOverspeedStartMs, 1e-3f));
        }

        // F3-4 envelope_nose_up_cap: above hsProtectStartMs (speed fade s to hsProtectFullMs) the collective ceiling falls
        // with the anticipated nose-up attitude -th (th = pitch + nose down + attitudeLeadS q) from noseUpCollStartDeg (1)
        // to noseUpCollFullDeg (noseUpCollFloor), gated by the shaped nose-down stick (g = stick / noseUpCollStickGate):
        // a nose rising while the stick pushes forward is cut; that includes the end of a commanded pull-up, when the attitude hold pushes forward to stop the nose (F3R-6: collective to 0.22-0.40 at 60-80 m/s, no chatter).
        // Inert (1) at V <= hsProtectStartMs.
        internal static float NoseUpCollectiveCap(float speed, float th, float stick)
        {
            float s = Mathf.Clamp01((speed - E.HsProtectStartMs) / Mathf.Max(E.HsProtectFullMs - E.HsProtectStartMs, 1e-3f));
            float k = Mathf.Clamp01((-th - E.NoseUpCollStartDeg) / Mathf.Max(E.NoseUpCollFullDeg - E.NoseUpCollStartDeg, 1e-3f));
            float g = Mathf.Clamp01(stick / Mathf.Max(E.NoseUpCollStickGate, 1e-3f));
            return 1f - s * k * g * (1f - E.NoseUpCollFloor);
        }

        // F3-4 envelope_roll_stick_limit: |stick roll| <= 1 at hsProtectStartMs, linear to hsRollStickAtFull at hsRollFullMs
        // (the native FBW is a roll-RATE command, HeloControlsFilter.cs:42, so this scales the commanded roll rate).
        internal static float RollStickLimit(float speed)
        {
            return 1f - (1f - E.HsRollStickAtFull)
                   * Mathf.Clamp01((speed - E.HsProtectStartMs) / Mathf.Max(E.HsRollFullMs - E.HsProtectStartMs, 1e-3f));
        }

        // F4-7 (RULINGS-F4, design.8) envelope_pull_cap: whatever the stick does (no stick gate), above pullProtStartMs (speed
        // fade s to pullProtFullMs) the collective ceiling falls with the anticipated nose-up attitude u = -(pitchDn +
        // pullProtLeadS qDn) from pullProtStartDeg (1) to pullProtFullDeg (pullProtFloor). A full-aft pull at top speed with
        // the collective at 1.0 (F3R-1) no longer pitches the rotor over; quick stops and flares fly below the floor or below
        // pullProtStartMs. Inert (1) at V <= pullProtStartMs.
        public static float PullCollectiveCap(float speed, float pitchDn, float qDn)
        {
            float s = Mathf.Clamp01((speed - E.PullProtStartMs) / Mathf.Max(E.PullProtFullMs - E.PullProtStartMs, 1e-3f));
            float u = -(pitchDn + E.PullProtLeadS * qDn);
            float k = Mathf.Clamp01((u - E.PullProtStartDeg) / Mathf.Max(E.PullProtFullDeg - E.PullProtStartDeg, 1e-3f));
            return 1f - s * k * (1f - E.PullProtFloor);
        }

        // F4 pinned interface (RULINGS-F4 F4-7 / F4-8): the shared player/AI collective ceiling = min of every shared-path
        // collective cap (CollectiveCap, NoseUpCollectiveCap and the F4-7 PullCollectiveCap); NOT the AI governor. pitchDn /
        // qDn as in Shape (deg, deg/s, + = nose down); shapedPitch = the stick pitch after the pitch limits (+ = nose down; 0
        // if unknown). Mi26AiTuning.EnvelopeAiCap uses only this (plus the AI governor). Replica: envelope_shared_cap.
        public static float SharedPathCollectiveCap(float speed, float pitchDn, float qDn, float shapedPitch)
        {
            float th = pitchDn + E.AttitudeLeadS * qDn;
            return Mathf.Min(Mathf.Min(CollectiveCap(speed), NoseUpCollectiveCap(speed, th, shapedPitch)), PullCollectiveCap(speed, pitchDn, qDn));
        }

        // envelope_shape. pitchDn = pitch + nose down (deg), qDn its rate (deg/s, local angular velocity x);
        // bankLeft (deg, + = left), pRight = right-roll rate (deg/s, = -local angular velocity z).
        // Stick: pitch + = nose down, roll + = right (HeloControlsFilter.cs:42). ai = native AI pilot (route-3 governor).
        internal static void Shape(ControlInputs inputs, float speed, float accel, float pitchDn, float bankLeft, float qDn, float pRight, bool ai)
        {
            float band = Mathf.Max(E.AttitudeBandDeg, 1e-3f);
            float ve = speed + E.OverspeedLeadS * accel;
            float dn = PitchDownLimit(ve);
            float th = pitchDn + E.AttitudeLeadS * qDn;
            float p = Mathf.Min(inputs.pitch, Mathf.Clamp((dn - th) / band, -1f, 1f));
            inputs.pitch = Mathf.Max(p, -Mathf.Clamp((E.PitchUpLimitDeg + th) / band, -1f, 1f));
            float blim = BankLimit(ve);                                            // F3-3
            float ph = -bankLeft + E.AttitudeLeadS * pRight;
            float rc = inputs.roll;
            float kr = RollStickLimit(speed);                                      // F3-4 roll-rate protection
            if (kr < 1f) rc = Mathf.Clamp(rc, -kr, kr);
            float r = Mathf.Min(rc, Mathf.Clamp((blim - ph) / band, -1f, 1f));
            inputs.roll = Mathf.Max(r, -Mathf.Clamp((blim + ph) / band, -1f, 1f));
            float cap = SharedPathCollectiveCap(speed, pitchDn, qDn, inputs.pitch);   // F3-4 nose-up cap + F4-7 pull protection
            if (ai)
                cap = Mathf.Min(cap, Mathf.Max(1f - E.AiCollectiveCutPerMs * Mathf.Max(speed - E.AiCollectiveOnsetMs, 0f), E.AiCollectiveFloor));
            inputs.throttle = Mathf.Min(inputs.throttle, cap);
        }

        // envelope_yaw_relief: stick yaw cancels yawRelief x ramp(yawReliefStartMs..onset) of the native weathervane rate
        // demand (HeloControlsFilter.cs:46-51: GetAngleOnAxis(velocity, cockpit fwd, cockpit up) * 0.1 * strength *
        // clamp01((V - min) / (max - min))), divided by maxAngularVel.y (stick yaw -> target rate, :42).
        internal static void YawRelief(ControlInputs inputs, float speed, float angleDeg, float strength, float vMin, float vMax, float mavY)
        {
            if (strength <= 0f || speed <= vMin || mavY <= 0f) return;
            float k = E.YawRelief * Mathf.Clamp01((speed - E.YawReliefStartMs) / Mathf.Max(E.OverspeedOnsetMs - E.YawReliefStartMs, 1e-3f));
            if (k <= 0f) return;
            float wv = angleDeg * 0.1f * strength * Mathf.Clamp01((speed - vMin) / (vMax - vMin));
            inputs.yaw = Mathf.Clamp(inputs.yaw + k * wv / mavY, -1f, 1f);
        }

        // HeloControlsFilter.heloFlyByWire (private nested class HeloFlyByWire, HeloControlsFilter.cs:7-64,67): FieldInfos cached once
        static readonly FieldInfo FbwInfo = AccessTools.Field(typeof(HeloControlsFilter), "heloFlyByWire");
        static readonly Type FbwType = AccessTools.Inner(typeof(HeloControlsFilter), "HeloFlyByWire");
        static readonly FieldInfo FbwEnabled = FbwType == null ? null : AccessTools.Field(FbwType, "Enabled");
        static readonly FieldInfo WvStrength = FbwType == null ? null : AccessTools.Field(FbwType, "yawWeathervaneStrength");
        static readonly FieldInfo WvMin = FbwType == null ? null : AccessTools.Field(FbwType, "yawWeathervaneMinSpeed");
        static readonly FieldInfo WvMax = FbwType == null ? null : AccessTools.Field(FbwType, "yawWeathervaneMaxSpeed");
        static readonly FieldInfo MaxAngVel = FbwType == null ? null : AccessTools.Field(FbwType, "maxAngularVel");

        [HarmonyPatch(typeof(HeloControlsFilter), nameof(HeloControlsFilter.Filter))]
        static class FilterPrefix
        {
            static void Prefix(HeloControlsFilter __instance, ControlInputs inputs, Rigidbody rb)
            {
                if (!E.Enabled || inputs == null || !rb) return;
                try
                {
                    var aircraft = AircraftRef(__instance);
                    if (!aircraft || !aircraft.definition || aircraft.definition.jsonKey != Mi26Constants.Identity.Key) return;
                    var s = States.GetOrCreateValue(__instance);
                    float speed = aircraft.speed;                                             // Aircraft.cs:1844 (|velocity|)
                    float a = Accel(s, speed, Time.fixedTime);
                    var tf = rb.transform;
                    Vector3 fwd = tf.forward, right = tf.right, up = tf.up;
                    float pitchDn = -Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;   // eulerAngles.x sense
                    float bankLeft = Mathf.Atan2(right.y, up.y) * Mathf.Rad2Deg;
                    Vector3 w = tf.InverseTransformDirection(rb.angularVelocity);               // as HeloControlsFilter.cs:81
                    float p0 = inputs.pitch, r0 = inputs.roll, c0 = inputs.throttle, y0 = inputs.yaw;
                    bool ai = !GameManager.IsLocalAircraft(aircraft);
                    Shape(inputs, speed, a, pitchDn, bankLeft, w.x * Mathf.Rad2Deg, -w.z * Mathf.Rad2Deg, ai);
                    var fbw = FbwInfo?.GetValue(__instance);
                    // relief only where the native weathervane term exists (heloFlyByWire.Enabled, HeloControlsFilter.cs:87)
                    if (fbw != null && FbwEnabled != null && (bool)FbwEnabled.GetValue(fbw) && WvStrength != null && WvMin != null
                        && WvMax != null && MaxAngVel != null && aircraft.cockpit != null)
                    {
                        var ck = aircraft.cockpit.xform;
                        float ang = TargetCalc.GetAngleOnAxis(aircraft.rb.linearVelocity, ck.forward, ck.up);   // as HeloControlsFilter.cs:49
                        YawRelief(inputs, speed, ang, (float)WvStrength.GetValue(fbw), (float)WvMin.GetValue(fbw), (float)WvMax.GetValue(fbw),
                            ((Vector3)MaxAngVel.GetValue(fbw)).y);
                    }
                    bool active = Mathf.Abs(inputs.pitch - p0) > 1e-4f || Mathf.Abs(inputs.roll - r0) > 1e-4f
                                  || Mathf.Abs(inputs.throttle - c0) > 1e-4f || Mathf.Abs(inputs.yaw - y0) > 1e-4f;
                    // LOGFORMAT MI26_ENV {"who","on","v","a","pitch","bank","cmd":[p,r,y,c],"out":[p,r,y,c]} on change, <= 1/s
                    if (active != s.active && Time.fixedTime - s.lastLog >= 1f)
                    {
                        s.active = active; s.lastLog = Time.fixedTime;
                        CargoLog.Line("MI26_ENV", "who", CargoContract.Who(aircraft), "on", active, "v", speed, "a", a,
                            "pitch", pitchDn, "bank", bankLeft, "cmd", new[] { p0, r0, y0, c0 }, "out", new[] { inputs.pitch, inputs.roll, inputs.yaw, inputs.throttle });
                    }
                }
                catch (Exception ex)
                {
                    if (!errorLogged) { errorLogged = true; CargoLog.Error("Mi26Envelope.FilterPrefix", ex); }
                }
            }
        }
    }
}
