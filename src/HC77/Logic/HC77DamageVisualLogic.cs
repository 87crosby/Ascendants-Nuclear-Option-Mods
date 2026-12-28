// Pure System-only logic for HC-77 0.4.0 modular damage & owned skin visual runtime rules:
//   - Aircraft-wide two-sided primer cull transitions (zero cost at 100 HP; two-sided when any part is damaged/detached)
//   - Owned vs native shader fallback decision
//   - Sticky tensor release classification & joint re-zeroing rules (HC77TensorStick)
//   - Solver iteration clamping (Physics.Solver default 40, range [1, 255])
using System;

namespace HC77Runtime.Logic
{
    public static class HC77DamageVisualLogic
    {
        public const float CullOff = 0f;
        public const float CullBack = 2f;
        public const float DefaultInnerFaceMinHp = 99.999f;
        public const float ExposedInnerFaceMinHp = 101f;
        public const int DefaultSolverIterations = 40;
        public const int MinSolverIterations = 1;
        public const int MaxSolverIterations = 255;

        /// <summary>Desired _Cull state: 0 (Off) if aircraft-wide damaged/detached or this material is below minHp, else 2 (Back).</summary>
        public static float CullFor(float hitPoints, bool aircraftDamaged, float innerFaceMinHp = DefaultInnerFaceMinHp)
        {
            if (aircraftDamaged || hitPoints < innerFaceMinHp) return CullOff;
            return CullBack;
        }

        /// <summary>Desired _InnerFaceMinHP: 101 when any part on the aircraft is damaged/detached so intact neighbor panels draw inner primer.</summary>
        public static float InnerFaceMinHpFor(bool aircraftDamaged, float defaultThreshold = DefaultInnerFaceMinHp) =>
            aircraftDamaged ? ExposedInnerFaceMinHp : defaultThreshold;

        /// <summary>Clamp configured solver iterations into PhysX valid range [1, 255]; non-positive values select fallback.</summary>
        public static int ClampSolverIterations(int configured, int fallback = DefaultSolverIterations)
        {
            int v = configured <= 0 ? fallback : configured;
            if (v < MinSolverIterations) return MinSolverIterations;
            if (v > MaxSolverIterations) return MaxSolverIterations;
            return v;
        }

        /// <summary>Classify how a tensor host released: hp (below integrityThreshold), drift (detached), or joint (own joint broke).</summary>
        public static string ClassifyTensorRelease(float tensorHp, float integrityThreshold, bool isDetached)
        {
            if (tensorHp < integrityThreshold) return "hp";
            if (isDetached) return "drift";
            return "joint";
        }

        /// <summary>True when a dependent joint was re-armed by native ApplyDamage rescale after its tensor host already released.</summary>
        public static bool ShouldRezeroJoint(bool hostInReleasedSet, float tensorHp, float integrityThreshold, float breakForce, float breakTorque)
        {
            bool released = hostInReleasedSet || tensorHp < integrityThreshold;
            if (!released) return false;
            return breakForce != 0f || breakTorque != 0f;
        }

        /// <summary>Select effective skin shader setting (env overrides config; whitespace trimmed & lowercased).</summary>
        public static string NormalizeSetting(string envValue, string configValue, string fallback)
        {
            if (!string.IsNullOrWhiteSpace(envValue)) return envValue.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(configValue)) return configValue.Trim().ToLowerInvariant();
            return fallback;
        }

        /// <summary>True when HC77SkinBind should switch owned materials to the native fallback shader.</summary>
        public static bool ShouldUseNativeFallback(bool hasOwnedBuild, string setting, bool ownedShaderSupported) =>
            hasOwnedBuild && (string.Equals(setting, "native", StringComparison.OrdinalIgnoreCase) || !ownedShaderSupported);
    }
}
