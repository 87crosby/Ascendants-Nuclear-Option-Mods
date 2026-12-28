// HC74FanSpinLogic: pure visual spin step for the 22-blade turbofan front fans + LP turbine shafts (Fan_<nacelle>).
// Zero UnityEngine dependency: verified by T1 offline tests. R12 (0.5.8): port of HC-77 0.3.4 HC77FanSpinLogic, values unchanged.
//
// Blade geometry (HC-74 Source/Art/mod_nacelle.py fan(), N_BLADES = 22, blade i = 0 at th = 90 deg): sdir = UD(0,1,0) = Unity -Z
// (aft), tan = UD(-1,0,0) = Unity -X at the top blade (+Y); chord d = cos55*sdir + sin55*tan, so at the top the leading edge (+Z,
// forward) sits toward +X and the trailing edge (-Z) toward -X (same twist sense as HC-77). The spin frame Fan_<part> sits on the
// nacelle centreline at the fan face with fwd +Z / up +Y (mod_nacelle.py ctx.add_frame(fan_frame, ...)). In Unity's left-handed
// frame, negative rotation around Vector3.forward (+Z) moves +Y toward +X (leading-edge-first, counter-clockwise viewed from the
// front intake).
//
// Anti-strobe cap: a 22-blade solid fan has 16.36 deg blade spacing. Clamping each frame's step to <= 42% of one blade
// pitch (6.87 deg/frame) keeps apparent motion unambiguously forward at 30, 60, 120, and 144 fps with no wagon-wheel freeze.
using System;

namespace HC74Runtime.Logic
{
    public static class HC74FanSpinLogic
    {
        public const int BladeCount = 22;
        public const float BladePitchDeg = 360f / BladeCount;
        /// <summary>Visual angular speed (deg/s) at full RPM ratio (1.0): 1.25 rev/s = 27.5 blades/s.</summary>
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
