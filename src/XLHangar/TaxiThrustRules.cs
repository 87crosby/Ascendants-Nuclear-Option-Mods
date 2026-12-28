using System;

namespace XLHangar
{
    /// <summary>Plain arithmetic of TaxiThrust and TaxiExit (no game types, unit tested).</summary>
    internal static class TaxiThrustRules
    {
        internal const float Slow = 1.5f, Enough = 2f, Rate = 0.04f, Max = 0.5f;   // m/s, m/s, throttle per second, the game's own taxi limit

        /// <summary>The throttle to use. extra = what this rule has added so far; it grows while the aircraft is asked to roll and does not,
        /// shrinks once it rolls, and is gone as soon as the game brakes or closes the throttle.</summary>
        internal static float Throttle(float native, float brake, float speed, float dt, ref float extra)
        {
            if (brake > 0.01f || native <= 0.01f) { extra = 0f; return native; }
            if (speed < Slow && native > 0.1f) extra += Rate * dt; else if (speed > Enough) extra -= Rate * dt;
            extra = Math.Max(0f, Math.Min(Max, extra));
            return Math.Max(native, Math.Min(Max, native + extra));
        }

        /// <summary>True for a route point behind the aircraft when the route itself runs forward (metres ahead of the hangar).</summary>
        internal static bool Passed(float point, float next, float here) => point < here && next > point + 1f;
    }
}
