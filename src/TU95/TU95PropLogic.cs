// TU95PropLogic: pure logic of the CI-109 prop features ported in Tu-95 R1a (FORK-REPORT s6 Runtime rows): TU95PropForcePointLogic (L64),
// TU95AiTakeoffLogic (L70), TU95ReadbackLogic (L71), TU95PropTorqueTrimLogic (L79). Copied UNCHANGED from the staged CI-109 port
// (D:/TU95-work/fork/ci109-props/Source/Runtime/TU95RuntimeLogic.cs, lines 180-239 and 395-731; CI-109 originals read-only); the
// Supercharger / GroundClamp / LoadoutGuard / SpawnPreset logic classes are not ported (Tu-95: turboprops without supercharger, tricycle
// gear, no rocket pods, PB-264 spawn preset). No Unity / game type: compiled into TU95.Runtime AND tools/logic-test.
using System;
using System.Globalization;

namespace TU95Runtime
{
    public enum TU95PropForcePointSkip
    {
        None,
        /// <summary>[Features] PropForcePoint = false.</summary>
        SwitchOff,
        /// <summary>Not simulated here: the native prop applies no force either (ConstantSpeedProp.cs:758 aircraft.LocalSim).</summary>
        NotLocalSim,
        /// <summary>ConstantSpeedProp.IsOperable() false (struck / detached prop): native force kept on the spinner.</summary>
        Inoperable,
        /// <summary>The prop's part is detached from the aircraft (UnitPart.IsDetached).</summary>
        Detached,
        /// <summary>No spinner or root Rigidbody.</summary>
        NoBody,
        /// <summary>Simple physics: the prop part's body is the merged aircraft body, the native force already acts at the CoM.</summary>
        MergedBody,
        /// <summary>Non-finite force or centre of mass (never applied).</summary>
        NonFinite,
    }

    public static class TU95PropForcePointLogic
    {
        /// <summary>The step decision, in priority order: switch, simulated here, operable, attached, bodies present, separate bodies.</summary>
        public static TU95PropForcePointSkip Decide(bool switchOn, bool localSim, bool operable, bool attached, bool bodies, bool separateBodies)
        {
            if (!switchOn) return TU95PropForcePointSkip.SwitchOff;
            if (!localSim) return TU95PropForcePointSkip.NotLocalSim;
            if (!operable) return TU95PropForcePointSkip.Inoperable;
            if (!attached) return TU95PropForcePointSkip.Detached;
            if (!bodies) return TU95PropForcePointSkip.NoBody;
            if (!separateBodies) return TU95PropForcePointSkip.MergedBody;
            return TU95PropForcePointSkip.None;
        }

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        /// <summary>In-plane (normal) part of a force F relative to the prop axis a: Fn = F - (F . a^) a^ (a normalised here). False (Fn
        /// = 0) when a is degenerate or any input is not finite.</summary>
        public static bool Normal(float fx, float fy, float fz, float ax, float ay, float az, out float nx, out float ny, out float nz)
        {
            nx = ny = nz = 0f;
            if (!Finite(fx) || !Finite(fy) || !Finite(fz) || !Finite(ax) || !Finite(ay) || !Finite(az)) return false;
            double l = Math.Sqrt((double)ax * ax + (double)ay * ay + (double)az * az);
            if (!(l > 1e-6)) return false;
            double ux = ax / l, uy = ay / l, uz = az / l;
            double d = fx * ux + fy * uy + fz * uz;
            nx = (float)(fx - d * ux); ny = (float)(fy - d * uy); nz = (float)(fz - d * uz);
            return Finite(nx) && Finite(ny) && Finite(nz);
        }

        /// <summary>The native imbalance force of a struck prop (ConstantSpeedProp.cs:735-745): |sum of the blade centripetal forces| x
        /// (world right sin(angle) + world up cos(angle)). It is a damage effect, not a blade aero force: it stays on the spinner.</summary>
        public static void ImbalanceForce(float centripetalSumMagnitude, float angle, out float x, out float y, out float z)
        {
            x = centripetalSumMagnitude * (float)Math.Sin(angle);
            y = centripetalSumMagnitude * (float)Math.Cos(angle);
            z = 0f;
        }
    }

    /// <summary>Axis-aligned box in one frame (the aircraft root frame for own-part contacts).</summary>

    public enum TU95AiTakeoffSkip
    {
        None,
        /// <summary>[Features] AiTakeoffAssist and [Features] AiTakeoffPowerSchedule are both false.</summary>
        SwitchOff,
        /// <summary>The design carries no runtime.components.AiTakeoffAssist (TU95Names.AiTakeoffAssistInDesign false, design &lt;= 1.5).</summary>
        DesignAbsent,
        /// <summary>Not simulated here (remote copy, preview): the network or nothing drives the inputs.</summary>
        NotLocalSim,
        /// <summary>A player owns the aircraft (Aircraft.Player != null): never assisted.</summary>
        PlayerPilot,
        /// <summary>The pilot's current state is not AIPilotTakeoffState (taxi, combat, landing, parked, no pilot).</summary>
        NotTakeoffState,
        /// <summary>radarAlt &gt;= maxRadarAlt and IAS &gt;= maxIas (assist weight 0) and the power schedule has nothing to cap: climb-out.</summary>
        OutOfEnvelope,
        /// <summary>Non-finite attitude, rate, height or speed (never written).</summary>
        NonFinite,
    }

    /// <summary>L70 AI take-off assist (design runtime.components.AiTakeoffAssist). Signs: bank = right wing down positive (deg, the QA harness
    /// Bank() = DeltaAngle(0, -eulerAngles.z)), p = right roll positive (deg/s, harness p = -localAngularVelocity.z), ControlInputs.roll &gt; 0
    /// rolls right (the FBW rate damper ControlsFilter.cs:287 / :297 answers a left roll, w_z &gt; 0, with a positive roll input).</summary>
    public static class TU95AiTakeoffLogic
    {
        const double Rad2Deg = 180.0 / Math.PI;

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        // Review b4 F2 (0.1.3 fix phase): the enum names as interned literals, indexed by value. TU95AiTakeoffAssist sets LastSkip from this table
        // on every FilterInputs call outside the assist; Enum.ToString there boxed the enum and allocated once per physics step per Tu-95. The
        // logic test checks the table against ToString for every value; dll-check R11 checks the shipped IL has no box / constrained. in the feature.
        static readonly string[] SkipNames = { "None", "SwitchOff", "DesignAbsent", "NotLocalSim", "PlayerPilot", "NotTakeoffState", "OutOfEnvelope", "NonFinite" };

        /// <summary>Number of names in the skip table (the logic test compares it with the enum's value count).</summary>
        public static int SkipNameCount => SkipNames.Length;

        /// <summary>The enum name of a skip reason, without boxing or allocation (the same string instance every call); "Unknown" out of range.</summary>
        public static string SkipName(TU95AiTakeoffSkip s)
        {
            int i = (int)s;
            return i >= 0 && i < SkipNames.Length ? SkipNames[i] : "Unknown";
        }

        /// <summary>The step decision, in priority order: switches, design entry, simulated here, AI pilot, take-off state.</summary>
        public static TU95AiTakeoffSkip Decide(bool anySwitchOn, bool designPresent, bool localSim, bool aiPilot, bool takeoffState)
        {
            if (!anySwitchOn) return TU95AiTakeoffSkip.SwitchOff;
            if (!designPresent) return TU95AiTakeoffSkip.DesignAbsent;
            if (!localSim) return TU95AiTakeoffSkip.NotLocalSim;
            if (!aiPilot) return TU95AiTakeoffSkip.PlayerPilot;
            if (!takeoffState) return TU95AiTakeoffSkip.NotTakeoffState;
            return TU95AiTakeoffSkip.None;
        }

        /// <summary>Linear fade: 1 at or below start, 0 at or above end, linear between (a step at end when end &lt;= start); 0 for NaN.</summary>
        public static float Fade(float x, float start, float end)
        {
            if (float.IsNaN(x) || float.IsNaN(start) || float.IsNaN(end)) return 0f;
            if (x >= end) return 0f;
            if (x <= start || !(end > start)) return 1f;
            return 1f - (x - start) / (end - start);
        }

        /// <summary>Assist weight (L70 "while radarAlt &lt; maxRadarAlt or IAS &lt; maxIas ... faded out over the two fade bands"): the OR of the
        /// two gates is the larger of the two fades, w = max(wAlt, wIas); wAlt = Fade(radarAlt, fadeRadarAlt) while radarAlt &lt; maxRadarAlt
        /// (else 0), wIas likewise. 0 for any non-finite input. w &gt; 0 exactly when radarAlt &lt; maxRadarAlt or IAS &lt; maxIas (fade ends = max).</summary>
        public static float Weight(float radarAlt, float ias, float maxRadarAlt, float altFadeStart, float altFadeEnd, float maxIas, float iasFadeStart, float iasFadeEnd)
        {
            if (!Finite(radarAlt) || !Finite(ias)) return 0f;
            float wa = radarAlt < maxRadarAlt ? Fade(radarAlt, altFadeStart, altFadeEnd) : 0f;
            float wi = ias < maxIas ? Fade(ias, iasFadeStart, iasFadeEnd) : 0f;
            return wa > wi ? wa : wi;
        }

        /// <summary>Bank angle (deg, right wing down positive) from the world y of the aircraft's right and up axes: atan2(-right.y, up.y).
        /// Identical to the harness Bank() (-eulerAngles.z of Unity's Z-X-Y Euler order) for |pitch| &lt; 90 deg.</summary>
        public static float BankDeg(float rightY, float upY)
        {
            if (!Finite(rightY) || !Finite(upY)) return float.NaN;
            return (float)(Math.Atan2(-rightY, upY) * Rad2Deg);
        }

        /// <summary>Roll rate p (deg/s, right roll positive) from the root body's local angular velocity z (rad/s): p = -w_z.</summary>
        public static float RollRateDeg(float localAngularVelocityZ) => (float)(-localAngularVelocityZ * Rad2Deg);

        /// <summary>The L70 wings-level law before the clamp: -rollGainPerDeg x bank - rateGainPerDegS x p.</summary>
        public static float Command(float bankDeg, float rollRateDeg, float rollGainPerDeg, float rateGainPerDegS) =>
            -rollGainPerDeg * bankDeg - rateGainPerDegS * rollRateDeg;

        /// <summary>True when the law saturates (|command| &gt;= 1 before the clamp).</summary>
        public static bool Saturated(float command) => !(Math.Abs(command) < 1f);

        static float Clamp1(float v) => v < -1f ? -1f : v > 1f ? 1f : v;

        /// <summary>The roll input written after the native filter: native + w x (clamp(command, -1, 1) - native), clamped to [-1, 1]
        /// (w = 1: full authority, the native post-FBW roll is replaced; w = 0: native kept). A NaN native counts as 0; a NaN command keeps
        /// the native value.</summary>
        public static float Roll(float nativeRoll, float command, float weight)
        {
            if (float.IsNaN(command)) return nativeRoll;
            float n = Finite(nativeRoll) ? nativeRoll : 0f;
            float w = float.IsNaN(weight) ? 0f : weight < 0f ? 0f : weight > 1f ? 1f : weight;
            if (w >= 1f) return Clamp1(command);                 // full authority: exactly the law
            return Clamp1(n + w * (Clamp1(command) - n));
        }

        // ---- switched-off power schedule (L70 / diag3 S3; [Features] AiTakeoffPowerSchedule, default = design powerSchedule.enabled = false) ----

        /// <summary>ConstantSpeedProp.cs:706 governor term: the prop requests (throttle + 5 (1 - rpmRatio)) x nominalPower.</summary>
        public const float GovernorGain = 5f;

        /// <summary>Shaft-power cap (W) at airspeed: capW up to capToIas, linear from capW to fullW at fullAtIas, no cap (+inf) at and above
        /// fullAtIas (also for a NaN speed or a degenerate band).</summary>
        public static float PowerCapW(float ias, float capW, float capToIas, float fullAtIas, float fullW)
        {
            if (!Finite(ias) || !(capW > 0f) || !(fullAtIas > capToIas) || ias >= fullAtIas) return float.PositiveInfinity;
            if (ias <= capToIas) return capW;
            float t = (ias - capToIas) / (fullAtIas - capToIas);
            float full = fullW > capW ? fullW : capW;
            return capW + t * (full - capW);
        }

        /// <summary>Full-throttle shaft power now (W): the native TurbineEngine.Update law (TurbineEngine.cs:287-296) at throttle 1, maxPower x
        /// RPMRatio x sigma x startedAmount (clamped 0..1), times the TU95Supercharger factor (1 when off).</summary>
        public static float FullPowerW(float maxPower, float rpmRatio, float sigma, float superchargerFactor, float startedAmount)
        {
            float s = startedAmount < 0f ? 0f : startedAmount > 1f ? 1f : startedAmount;
            float p = maxPower * rpmRatio * sigma * superchargerFactor * s;
            return Finite(p) && p > 0f ? p : 0f;
        }

        /// <summary>Throttle cap (0..1) that holds the shaft power at capW in steady state. Native chain: the prop requests (t + 5 (1 - r)) x
        /// nominalPower (ConstantSpeedProp.cs:705-707), the Transmission drives the engine throttle to request / maxPowerOutput (Transmission.cs:63,
        /// SmoothDamp 0.5 s; TurbineEngine.Throttle clamps 0..1), the engine delivers throttle x fullW (TurbineEngine.cs:287-296) and the single
        /// output receives all of it (Transmission.cs:58-61). So t_cap = capW / fullW x maxPowerOutput / nominalPower - 5 (1 - r). 1 (no cap)
        /// when the cap is not below the available power or an input is not usable.</summary>
        public static float ThrottleCap(float capW, float fullW, float maxPowerOutputW, float nominalPowerW, float propRpmRatio)
        {
            if (!(capW < float.PositiveInfinity) || !(fullW > capW) || !(maxPowerOutputW > 0f) || !(nominalPowerW > 0f) || !Finite(propRpmRatio)) return 1f;
            float t = capW / fullW * (maxPowerOutputW / nominalPowerW) - GovernorGain * (1f - propRpmRatio);
            if (float.IsNaN(t)) return 1f;
            return t < 0f ? 0f : t > 1f ? 1f : t;
        }

        /// <summary>The capped throttle input: min(throttle, cap); never raised; NaN throttle kept.</summary>
        public static float ApplyThrottleCap(float throttle, float cap) => float.IsNaN(throttle) || !(throttle > cap) ? throttle : cap;
    }

    /// <summary>L71 record: the complex-physics prop torque cap read back from the spinner body.</summary>
    public static class TU95ReadbackLogic
    {
        /// <summary>Moment of inertia (kg m2) about a unit axis given in the principal frame of a body (rb.inertiaTensor diagonal, the axis
        /// already rotated by Inverse(rb.rotation x rb.inertiaTensorRotation)): sum I_k a_k^2 / |a|^2. NaN for a degenerate axis.</summary>
        public static float AxialInertia(float ix, float iy, float iz, float ax, float ay, float az)
        {
            double n = (double)ax * ax + (double)ay * ay + (double)az * az;
            if (!(n > 1e-12) || double.IsInfinity(n)) return float.NaN;
            return (float)((ix * (double)ax * ax + iy * (double)ay * ay + iz * (double)az * az) / n);
        }

        /// <summary>Largest axial torque (N m) one physics step can pass into a body whose angular speed is clamped to maxAngularVelocity
        /// (rad/s): I_ax x maxAngularVelocity / fixedDeltaTime (diag3 / L71: about 7.5-8.0 kN m on the spinner). NaN for invalid input.</summary>
        public static float TorqueCap(float axialInertia, float maxAngularVelocity, float fixedDeltaTime)
        {
            if (!(axialInertia >= 0f) || !(maxAngularVelocity >= 0f) || !(fixedDeltaTime > 0f)) return float.NaN;
            return axialInertia * maxAngularVelocity / fixedDeltaTime;
        }
    }

    /// <summary>Why the L79 prop torque trim does not measure this physics step (TU95PropTorqueTrimLogic.Decide, in priority order). Design 1.7
    /// PropTorqueTrim.scope: switch off / not local / merged (and design absent / no body) reset the trim (nothing applied); an inoperable or
    /// detached prop or a non-finite value makes the measured term 0 and the filtered term decays to 0 over the low-pass (TU95PropTorqueTrimLogic.Decays).</summary>
    public enum TU95PropTorqueTrimSkip
    {
        None,
        /// <summary>[Features] PropTorqueTrim = false.</summary>
        SwitchOff,
        /// <summary>The design carries no runtime.components.PropTorqueTrim (TU95Names.PropTorqueTrimInDesign false, design &lt;= 1.6).</summary>
        DesignAbsent,
        /// <summary>Not simulated here (remote copy, preview): the network drives the inputs and the native applies no prop force.</summary>
        NotLocalSim,
        /// <summary>No spinner or root Rigidbody.</summary>
        NoBody,
        /// <summary>Simple physics (the prop part's body is the merged aircraft body; no spinner cap).</summary>
        MergedBody,
        /// <summary>ConstantSpeedProp.IsOperable() false (prop strike or prop part detached, ConstantSpeedProp.cs:511 / :594): measured term 0,
        /// the filtered term decays to 0 over the low-pass (no aileron step).</summary>
        Inoperable,
        /// <summary>The prop part is detached (UnitPart.IsDetached): decays like Inoperable.</summary>
        Detached,
        /// <summary>Non-finite torque, cap, airspeed, density or height: decays like Inoperable (never a non-finite input).</summary>
        NonFinite,
    }

    /// <summary>L79 prop torque trim (design runtime.components.PropTorqueTrim): a post-FBW roll / yaw feed-forward that cancels the native
    /// blade torque the airframe receives. Tz / Ty = the axial (aircraft forward, &gt; 0 = left-roll moment, Unity left-handed) and yaw (aircraft
    /// up, &lt; 0 = nose-left) components of the native blade torque after the L71 per-step vector cap; qbar = 0.5 rho |v_rb - wind|^2.
    /// roll += clamp(Tz / (rollPowerM3 x qbar), +-rollClamp) (ControlInputs.roll &gt; 0 rolls right); yaw += clamp(-Ty / (yawPowerM3 x qbar),
    /// +-yawClamp) (ControlInputs.yaw &gt; 0 yaws right: the FBW yaw damper ControlsFilter.cs:280 answers +w_y with a negative input).</summary>
    public static class TU95PropTorqueTrimLogic
    {
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        // The enum names as interned literals indexed by value (no Enum.ToString / boxing on the per-step path; dll-check R12 scans the IL).
        static readonly string[] SkipNames = { "None", "SwitchOff", "DesignAbsent", "NotLocalSim", "NoBody", "MergedBody", "Inoperable", "Detached", "NonFinite" };

        /// <summary>Number of names in the skip table (the logic test compares it with the enum's value count).</summary>
        public static int SkipNameCount => SkipNames.Length;

        /// <summary>The enum name of a skip reason without boxing or allocation (the same instance every call); "Unknown" out of range.</summary>
        public static string SkipName(TU95PropTorqueTrimSkip s)
        {
            int i = (int)s;
            return i >= 0 && i < SkipNames.Length ? SkipNames[i] : "Unknown";
        }

        /// <summary>Handover modes (TU95Names.PropTorqueTrimHandoverModeId): 0 none (design absent: weight 0), 1 speedGate (weight =
        /// Ramp(IAS; iasStart, iasEnd), on through the take-off roll), 2 radarAltFade (weight = min(Ramp(IAS), Ramp(radarAlt; altStart, altEnd))).</summary>
        public const int ModeNone = 0, ModeSpeedGate = 1, ModeRadarAltFade = 2;

        /// <summary>The step decision, in priority order: switch, design entry, simulated here, bodies, separate bodies (complex physics),
        /// prop operable, prop part attached.</summary>
        public static TU95PropTorqueTrimSkip Decide(bool switchOn, bool designPresent, bool localSim, bool bodies, bool separateBodies, bool operable, bool attached)
        {
            if (!switchOn) return TU95PropTorqueTrimSkip.SwitchOff;
            if (!designPresent) return TU95PropTorqueTrimSkip.DesignAbsent;
            if (!localSim) return TU95PropTorqueTrimSkip.NotLocalSim;
            if (!bodies) return TU95PropTorqueTrimSkip.NoBody;
            if (!separateBodies) return TU95PropTorqueTrimSkip.MergedBody;
            if (!operable) return TU95PropTorqueTrimSkip.Inoperable;
            if (!attached) return TU95PropTorqueTrimSkip.Detached;
            return TU95PropTorqueTrimSkip.None;
        }

        /// <summary>L71 per-step vector cap (skeptic correction): the spinner body's angular-velocity clamp limits the whole blade torque vector
        /// it can pass in one step to capNm = I_ax x maxAngularVelocity / fixedDeltaTime, so every component scales by min(1, capNm / |T|).
        /// NaN when an input is not finite or capNm is not &gt; 0.</summary>
        public static float CapScale(float tx, float ty, float tz, float capNm)
        {
            if (!Finite(tx) || !Finite(ty) || !Finite(tz) || !Finite(capNm) || !(capNm > 0f)) return float.NaN;
            double n = Math.Sqrt((double)tx * tx + (double)ty * ty + (double)tz * tz);
            return n <= capNm ? 1f : (float)(capNm / n);
        }

        /// <summary>Wind-corrected airspeed |v - wind| (m/s; the L70 assist's and AIPilotTakeoffState.cs:95's airspeed): skeptic correction, the
        /// game wind (LevelInfo.GetWind) is subtracted from the root body velocity before qbar and the handover speed gate.</summary>
        public static float Airspeed(float vx, float vy, float vz, float windX, float windY, float windZ)
        {
            double x = (double)vx - windX, y = (double)vy - windY, z = (double)vz - windZ;
            return (float)Math.Sqrt(x * x + y * y + z * z);
        }

        /// <summary>Dynamic pressure (Pa) from the air density and the wind-corrected airspeed |v_rb - wind|.</summary>
        public static float Qbar(float rho, float airspeed) => 0.5f * rho * airspeed * airspeed;

        static float Clamp(float v, float c) => v < -c ? -c : v > c ? c : v;

        /// <summary>Roll feed-forward before the low-pass: clamp(Tz / (rollPowerM3 x max(qbar, minQbar)), +-rollClamp). Tz &gt; 0 (left-roll
        /// moment) -&gt; positive (right) roll input. NaN for a non-finite input or a non-positive power.</summary>
        public static float RollFeedForward(float tzNm, float qbar, float rollPowerM3, float rollClamp, float minQbar)
        {
            if (!Finite(tzNm) || !Finite(qbar) || !(rollPowerM3 > 0f) || !(rollClamp >= 0f)) return float.NaN;
            float q = qbar > minQbar ? qbar : minQbar;
            if (!(q > 0f)) return float.NaN;
            return Clamp(tzNm / (rollPowerM3 * q), rollClamp);
        }

        /// <summary>Yaw feed-forward before the low-pass: clamp(-Ty / (yawPowerM3 x max(qbar, minQbar)), +-yawClamp). Ty &lt; 0 (nose-left hub
        /// couple) -&gt; positive (right) yaw input. NaN for a non-finite input or a non-positive power.</summary>
        public static float YawFeedForward(float tyNm, float qbar, float yawPowerM3, float yawClamp, float minQbar)
        {
            if (!Finite(tyNm) || !Finite(qbar) || !(yawPowerM3 > 0f) || !(yawClamp >= 0f)) return float.NaN;
            float q = qbar > minQbar ? qbar : minQbar;
            if (!(q > 0f)) return float.NaN;
            return Clamp(-tyNm / (yawPowerM3 * q), yawClamp);
        }

        /// <summary>True when a skip keeps the trim alive with a zero measured term, so the filtered term decays to 0 (Inoperable, Detached,
        /// NonFinite; design 1.7 scope); false for the reset reasons (state cleared, nothing applied).</summary>
        public static bool Decays(TU95PropTorqueTrimSkip s) =>
            s == TU95PropTorqueTrimSkip.Inoperable || s == TU95PropTorqueTrimSkip.Detached || s == TU95PropTorqueTrimSkip.NonFinite;

        /// <summary>True when the unclamped term reaches the clamp: |T / (power x max(qbar, minQbar))| &gt;= clamp.</summary>
        public static bool AtClamp(float ff, float clamp) => clamp >= 0f && !(Math.Abs(ff) < clamp);

        /// <summary>Exact discrete first-order low-pass gain for one step: 1 - exp(-dt / tau) (1 = no filter for tau &lt;= 0; 0 for dt &lt;= 0). The
        /// runtime filters the clamped roll / yaw terms (L79; the design take-off model and the QA twin do the same).</summary>
        public static float LowPassAlpha(float dt, float tau)
        {
            if (!(dt > 0f)) return 0f;
            if (!(tau > 0f)) return 1f;
            return (float)(1.0 - Math.Exp(-(double)dt / tau));
        }

        /// <summary>One low-pass step: prev + alpha x (x - prev).</summary>
        public static float LowPass(float prev, float x, float alpha) => prev + alpha * (x - prev);

        /// <summary>Ramp: 0 at or below start, 1 at or above end, linear between (a step at end when end &lt;= start); 0 for NaN.</summary>
        public static float Ramp(float x, float start, float end)
        {
            if (float.IsNaN(x) || float.IsNaN(start) || float.IsNaN(end)) return 0f;
            if (x >= end) return 1f;
            if (x <= start || !(end > start)) return 0f;
            return (x - start) / (end - start);
        }

        /// <summary>The handover target weight for this step (0..1): speedGate = Ramp(IAS), radarAltFade = min(Ramp(IAS), Ramp(radarAlt)), none = 0.</summary>
        public static float HandoverTarget(int mode, float ias, float radarAlt, float iasStart, float iasEnd, float altStart, float altEnd)
        {
            if (mode == ModeSpeedGate) return Ramp(ias, iasStart, iasEnd);
            if (mode == ModeRadarAltFade)
            {
                float wi = Ramp(ias, iasStart, iasEnd), wa = Ramp(radarAlt, altStart, altEnd);
                return wi < wa ? wi : wa;
            }
            return 0f;
        }

        /// <summary>Slew-limited step toward the target: |change| &lt;= ratePerS x dt (no limit when ratePerS &lt;= 0); a NaN target holds prev.</summary>
        public static float Slew(float prev, float target, float ratePerS, float dt)
        {
            if (float.IsNaN(target)) return prev;
            if (!(ratePerS > 0f) || float.IsNaN(prev)) return target;
            float d = target - prev, m = ratePerS * (dt > 0f ? dt : 0f);
            return prev + (d < -m ? -m : d > m ? m : d);
        }

        /// <summary>The input written after the native FBW: clamp(native + term, -1, 1); a NaN term keeps the native value, a NaN native counts as 0.</summary>
        public static float Apply(float native, float term)
        {
            if (!Finite(term)) return native;
            float n = Finite(native) ? native : 0f;
            float v = n + term;
            return v < -1f ? -1f : v > 1f ? 1f : v;
        }
    }
}
