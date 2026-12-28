using System;

namespace XLHangar
{
    /// <summary>
    /// Two rules for heavy aircraft in taxiway corners. No Unity in here.
    /// Yaw: the AI steers in proportion, and what comes out differs from aircraft to aircraft. The HC-74 gets full steering in a corner and turns within
    /// 20 to 40 m; the C-17 and the An-225 never got more than 0.4 of it and needed 60 to 105 m, although their nose wheels turn just as far. In a corner
    /// the command is raised; above 0.4 the game itself slows down to 3 m/s.
    /// Missed: the game drops a point of the route when the aircraft passes it within 60 m. A point that was missed by more lies in the middle of the
    /// turning circle, the aircraft drives around it for good and its crew gives up after a minute (C-17 at Crosswind International). This watches the
    /// turn and says when the point ahead cannot be reached any more.
    /// </summary>
    internal sealed class WideTurn
    {
        const double Aside = .42, Settle = 8, Tightest = 20, Widest = 130;                          // Aside: 25 degrees; Settle: seconds until a turn is as tight as it gets
        double last = double.NaN, rate, best = Widest, turning; int side;

        /// <summary>The steering to use. off: angle to the point ahead in degrees, right is positive; yaw: what the game's AI gives. Never less than that, never the other way.</summary>
        internal static float Yaw(float yaw, double off, double speed)
        {
            double corner = Math.Max(0, Math.Min(1, (Math.Abs(off) - 15) / 20)), most = Math.Max(.45, Math.Min(1, 1 - (speed - 5) * .08));      // gently while it is still fast
            if (corner <= 0 || yaw * off <= 0 || Math.Abs(yaw) >= most) return yaw;
            return (float)(Math.Sign(yaw) * Math.Min(most, Math.Abs(yaw) * (1 + 1.8 * corner)));
        }

        /// <summary>True when the point lies inside the circle the aircraft drives while it turns that way as hard as it can.</summary>
        internal static bool Inside(double dx, double dz, double hx, double hz, double radius)
        {
            double ahead = dx * hx + dz * hz, aside = Math.Abs(dx * hz - dz * hx) - radius; return ahead * ahead + aside * aside < .81 * radius * radius;
        }

        /// <param name="dx">from the aircraft to the point, x</param><param name="dz">the same, z</param><param name="hx">the way the aircraft looks, x</param><param name="hz">the same, z</param>
        internal bool Missed(double dx, double dz, double hx, double hz, double speed, double dt)
        {
            double head = Math.Atan2(hx, hz), error = Math.IEEERemainder(Math.Atan2(dx, dz) - head, 2 * Math.PI);
            if (!double.IsNaN(last) && dt > 0) rate += (Math.IEEERemainder(head - last, 2 * Math.PI) / dt - rate) * Math.Min(1, dt * 2);
            last = head; int now = Math.Abs(error) > Aside && speed > 1 && Math.Abs(rate) > .015 && Math.Sign(rate) == Math.Sign(error) ? Math.Sign(error) : 0;
            if (now == 0 || now != side) { side = now; turning = 0; best = Widest; return false; }
            turning += dt; best = Math.Max(Tightest, Math.Min(best, speed / Math.Abs(rate)));
            return turning > Settle && Inside(dx, dz, hx, hz, best);
        }

        internal double Radius => best;
    }
}
