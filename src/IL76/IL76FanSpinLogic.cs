// Purely visual IL76_Fan_ frame, identity at rest. Local +Z points forward.
// The near rotor has 33 blades. Limit angular advance using the smaller pitch
// of the two rendered rotors to keep motion forward at low frame rates.
using System;

namespace IL76Runtime
{
    public static class IL76FanSpinLogic
    {
        public const int BladeCount = 33;
        public const float BladePitchDeg = 360f / BladeCount;
        /// <summary>Visual angular speed (deg/s) at full RPM ratio (1.0): 1.25 rev/s = 41.25 blades/s.</summary>
        public const float MaxDegPerSec = 450f;
        /// <summary>Per-frame anti-strobe cap as a fraction of one blade pitch (&lt; 0.5 avoids aliasing reversal).</summary>
        public const float MaxBladeStepFraction = 0.42f;
        public const float MaxStepDeg = MaxBladeStepFraction * BladePitchDeg;
        /// <summary>Sign around Unity local +Z (forward): -1 moves top blade toward +X (leading-edge-first).</summary>
        public const float Direction = -1f;
        /// <summary>Below this RPM ratio the fan is treated as stopped.</summary>
        public const float RpmRatioDeadband = 0.002f;

        /// <summary>Signed local-Z rotation step (degrees) for one visual frame, or 0 when stopped / paused.</summary>
        public static float StepDegrees(float rpmRatio, float dt)
        {
            if (dt <= 0f || float.IsNaN(dt) || float.IsInfinity(dt)) return 0f;
            if (float.IsNaN(rpmRatio) || float.IsInfinity(rpmRatio)) return 0f;
            if (rpmRatio < RpmRatioDeadband) return 0f;
            float r = rpmRatio > 1f ? 1f : rpmRatio;
            float mag = r * MaxDegPerSec * dt;
            if (mag > MaxStepDeg) mag = MaxStepDeg;
            return Direction * mag;
        }

        /// <summary>Keep accumulated spin angle bounded in (-360, 360) to preserve float precision over long flights.</summary>
        public static float WrapDegrees(float angleDeg)
        {
            if (float.IsNaN(angleDeg) || float.IsInfinity(angleDeg)) return 0f;
            float w = angleDeg % 360f;
            return w == 0f ? 0f : w;
        }
    }
}
