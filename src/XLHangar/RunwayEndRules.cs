using System.Collections.Generic;

namespace XLHangar
{
    /// <summary>
    /// Plain arithmetic of RunwayEnd (no game types, unit tested). A taxi route is given in runway coordinates: Along = metres from the
    /// take-off threshold in the take-off direction, Across = metres from the centre line.
    /// </summary>
    internal static class RunwayEndRules
    {
        internal const float MaxBackTrack = 100f;

        internal readonly struct Point
        {
            internal readonly float Along, Across;
            internal Point(float along, float across) { Along = along; Across = across; }
        }

        /// <summary>False when the route comes onto the runway further along and then leads back to the threshold against the take-off
        /// direction: the aircraft would arrive there facing away from the runway. False also for no route at all.</summary>
        internal static bool Reaches(IReadOnlyList<Point> route, float length, float halfWidth)
        {
            if (route == null || route.Count == 0) return false;
            int join = route.Count;
            while (join > 0 && On(route[join - 1], length, halfWidth)) join--;
            return join == route.Count || route[join].Along <= MaxBackTrack;
        }

        static bool On(Point p, float length, float halfWidth) =>
            p.Along > -20f && p.Along < length + 20f && p.Across <= halfWidth + 1f && p.Across >= -halfWidth - 1f;
    }
}
