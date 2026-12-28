using System;

namespace MIG31.Runtime.Longbow.Loft
{
    // Game design profile in metres, not a model of a real missile's guidance.
    // Kept independent of Unity so launch gating and the handoff can be tested.
    public sealed class LoftProfile
    {
        public const float Threshold = 50000f;
        public readonly float LaunchRange;
        public readonly bool LongRange;
        public float Progress { get; private set; }
        public bool HandedOff { get; private set; }
        public LoftProfile(float launchRange)
        {
            LaunchRange = launchRange;
            LongRange = Finite(launchRange) && launchRange > Threshold;
        }
        public float Step(float progress, float currentTargetRange)
        {
            if (!LongRange || HandedOff) return 0f;
            if (!Finite(progress) || !Finite(currentTargetRange)) { Relinquish(); return 0f; }
            Progress = Math.Max(Progress, Clamp(progress));
            // Never keep lofting into the native active-radar engagement region.
            if (Progress >= .5f || currentTargetRange <= 30000f) { Relinquish(); return 0f; }
            float t = Clamp((Progress - .2f) / .3f);
            float fade = 1f - t * t * (3f - 2f * t);
            float terminal = Clamp((currentTargetRange - 30000f) / 10000f);
            fade *= terminal * terminal * (3f - 2f * terminal);
            // Smooth strength onset above 50 km; full profile by 75 km.
            float strength = Clamp((LaunchRange - Threshold) / 25000f);
            return Math.Min(60000f, LaunchRange * .5f) * strength * fade;
        }
        public void Relinquish() { HandedOff = true; }
        private static float Clamp(float value) => Math.Max(0f, Math.Min(1f, value));
        public static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
