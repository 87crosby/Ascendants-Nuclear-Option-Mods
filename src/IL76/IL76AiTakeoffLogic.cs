// IL76AiTakeoffLogic: pure take-off roll-assist logic (CI-109 L70 law), split out of the removed IL76PropLogic.cs in R0b (Il-76 has
// turbofans: the prop force point, prop torque trim and read-back logic were removed with their features).
using System;

namespace IL76Runtime
{
    public enum IL76AiTakeoffSkip
    {
        None,
        /// <summary>[Features] AiTakeoffAssist and [Features] AiTakeoffPowerSchedule are both false.</summary>
        SwitchOff,
        /// <summary>The design carries no runtime.components.AiTakeoffAssist (IL76Names.AiTakeoffAssistInDesign false, design &lt;= 1.5).</summary>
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
    public static class IL76AiTakeoffLogic
    {
        const double Rad2Deg = 180.0 / Math.PI;

        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        // Review b4 F2 (0.1.3 fix phase): the enum names as interned literals, indexed by value. IL76AiTakeoffAssist sets LastSkip from this table
        // on every FilterInputs call outside the assist; Enum.ToString there boxed the enum and allocated once per physics step per Il-76. The
        // logic test checks the table against ToString for every value; dll-check R11 checks the shipped IL has no box / constrained. in the feature.
        static readonly string[] SkipNames = { "None", "SwitchOff", "DesignAbsent", "NotLocalSim", "PlayerPilot", "NotTakeoffState", "OutOfEnvelope", "NonFinite" };

        /// <summary>Number of names in the skip table (the logic test compares it with the enum's value count).</summary>
        public static int SkipNameCount => SkipNames.Length;

        /// <summary>The enum name of a skip reason, without boxing or allocation (the same string instance every call); "Unknown" out of range.</summary>
        public static string SkipName(IL76AiTakeoffSkip s)
        {
            int i = (int)s;
            return i >= 0 && i < SkipNames.Length ? SkipNames[i] : "Unknown";
        }

        /// <summary>The step decision, in priority order: switches, design entry, simulated here, AI pilot, take-off state.</summary>
        public static IL76AiTakeoffSkip Decide(bool anySwitchOn, bool designPresent, bool localSim, bool aiPilot, bool takeoffState)
        {
            if (!anySwitchOn) return IL76AiTakeoffSkip.SwitchOff;
            if (!designPresent) return IL76AiTakeoffSkip.DesignAbsent;
            if (!localSim) return IL76AiTakeoffSkip.NotLocalSim;
            if (!aiPilot) return IL76AiTakeoffSkip.PlayerPilot;
            if (!takeoffState) return IL76AiTakeoffSkip.NotTakeoffState;
            return IL76AiTakeoffSkip.None;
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

        // R1a (L12 / RV5): the CI-109 shaft-power schedule helpers (prop governor, gearbox throttle cap) were removed: the Il-76 has
        // turbofans only; [Features] AiTakeoffPowerSchedule stays bound for config compatibility and does nothing.
    }
}
