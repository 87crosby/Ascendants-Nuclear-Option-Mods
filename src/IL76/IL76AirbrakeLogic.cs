// IL76AirbrakeLogic: pure scaling and idempotent bookkeeping for Il-76 (ported from HC-74 0.6.0)'s native Airbrake.dragAmount (+15 % stopping power).
//
// Native law (Airbrake.cs:119-120): force = openAmount * dragAmount * airDensity * velocity.sqrMagnitude against velocity.
// HC-74 carries 6 Airbrake components (wing_inner/mid/outer L & R), each serialized at dragAmount = 0.792 (total 4.752, dCD0 0.015).
// Scaling dragAmount x 1.15 yields 0.9108 per host (total 5.4648, dCD0 0.01725): exact +15 % airbrake stopping force across all
// speeds, altitudes and deployment angles. BaseDrag is captured once per component so repeated FixedStep calls never compound and
// disabling the switch or leaving Local mode restores the exact native value.
using System;

namespace IL76Runtime
{
    public static class IL76AirbrakeLogic
    {
        /// <summary>+15 % stopping power multiplier applied to native Airbrake.dragAmount.</summary>
        public const float DragMultiplier = 1.15f;

        /// <summary>Minimum delta before writing Airbrake.dragAmount (avoids redundant writes).</summary>
        public const float WriteTolerance = 1e-5f;

        public struct Entry
        {
            public bool HasBase;
            public float BaseDrag;
            public float LastWritten;
            public bool Applied;
        }

        /// <summary>
        /// Compute the new Airbrake.dragAmount to write, or null if no write is needed.
        /// Never compounds across steps; restores BaseDrag cleanly when <paramref name="apply"/> is false.
        /// </summary>
        public static float? Step(ref Entry e, float current, bool apply, float multiplier = DragMultiplier)
        {
            if (float.IsNaN(current) || float.IsInfinity(current) || current <= 0f) return null;
            if (!e.HasBase)
            {
                e.HasBase = true;
                e.BaseDrag = current;
                e.LastWritten = current;
            }
            if (!apply)
            {
                if (!e.Applied) return null;
                e.Applied = false;
                e.LastWritten = e.BaseDrag;
                return Math.Abs(e.BaseDrag - current) > WriteTolerance ? e.BaseDrag : (float?)null;
            }
            float m = (!float.IsNaN(multiplier) && !float.IsInfinity(multiplier) && multiplier > 0f) ? multiplier : 1f;
            float target = e.BaseDrag * m;
            e.Applied = true;
            e.LastWritten = target;
            return Math.Abs(target - current) > WriteTolerance ? target : (float?)null;
        }
    }
}
