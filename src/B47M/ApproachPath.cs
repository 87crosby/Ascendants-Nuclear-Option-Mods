using UnityEngine;

namespace B47M
{
    // Runway coordinates are (cross, along), with heading zero down the runway.
    // Fit two tangent arcs and a straight segment once per pattern entry. Keeping
    // the path fixed avoids a moving intercept point when approaching from behind.
    internal sealed class ApproachPath
    {
        readonly Vector2 from, to;
        readonly float radius, heading;
        int first, last;
        float angle, arc, straight, length = float.PositiveInfinity, progress;

        static Vector2 Right(float h) => new Vector2(Mathf.Cos(h), -Mathf.Sin(h));
        static Vector2 Forward(float h) => new Vector2(Mathf.Sin(h), Mathf.Cos(h));
        static float Sweep(float a) => Mathf.Repeat(a, 2 * Mathf.PI);

        internal ApproachPath(Vector2 start, float track, float speed)
        {
            from = start;
            heading = track;
            // Leave room to decelerate when joining from cruise.
            to = new Vector2(0, -10800 - Mathf.Clamp((speed - 135) * 55, 0, 6500));
            radius = Mathf.Clamp(speed * speed / 6.3f, 2600, 6100);
            for (int i = -1; i <= 1; i += 2)
            for (int j = -1; j <= 1; j += 2)
            {
                var delta = to + j * radius * Vector2.right - from - i * radius * Right(track);
                float offset = (j - i) * radius;
                if (delta.magnitude < Mathf.Abs(offset) + .1f) continue;
                float mid = Mathf.Atan2(delta.x, delta.y) - Mathf.Asin(offset / delta.magnitude);
                float turnIn = radius * Sweep(i * (mid - track));
                float line = Mathf.Sqrt(delta.sqrMagnitude - offset * offset);
                float total = turnIn + line + radius * Sweep(-j * mid);
                if (total >= length) continue;
                length = total;
                first = i;
                last = j;
                angle = mid;
                arc = turnIn;
                straight = line;
            }
            if (float.IsInfinity(length))
            {
                // Already at the intercept with excess speed or height.
                first = last = 1;
                arc = length = 2 * Mathf.PI * radius;
            }
        }

        Vector2 At(float s)
        {
            if (s <= arc)
                return from + first * radius * (Right(heading) - Right(heading + first * s / radius));
            if (s < arc + straight)
                return from + first * radius * (Right(heading) - Right(angle)) + (s - arc) * Forward(angle);
            if (s < length)
                return to + last * radius * (Vector2.right - Right(last * (s - length) / radius));
            return to + Vector2.up * (s - length);
        }

        internal Vector2 Aim(Vector2 pos, float lead, out float remaining)
        {
            // Advance only through adjacent segments. A close-spaced return leg
            // must never jump to the runway just because it is nearer in space.
            for (int i = 0; i < 15 && progress < length; i++)
            {
                if ((At(progress + 40) - pos).sqrMagnitude >= (At(progress) - pos).sqrMagnitude) break;
                progress += 40;
            }
            remaining = length - progress;
            return At(progress + lead) - pos;
        }
    }
}
