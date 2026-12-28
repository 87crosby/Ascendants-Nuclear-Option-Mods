using System;
using System.Collections.Generic;

namespace XLHangar
{
    /// <summary>
    /// Drives an aircraft along a taxi route on paper, the way the game's AI does it (0.35: it aims 20 m past each point, drops a point it has passed,
    /// and starts the take-off near the runway end once it looks down the runway). A heavy aircraft turns in a circle of up to 140 m; where the route
    /// turns tighter than that at the runway end it circles there for good and blocks the base. No Unity in here, so it can be tested on its own.
    /// </summary>
    internal static class Drive
    {
        internal struct Spot { internal double X, Z; internal Spot(double x, double z) { X = x; Z = z; } }
        internal sealed class Result { internal bool Arrives; internal double Length, Overshoot; internal readonly List<Spot> Track = new List<Spot>(); }
        const double Ahead = 20, Near = 60, Step = 1;

        /// <param name="start">where the aircraft stands</param><param name="fx">the way it looks, x</param><param name="fz">the way it looks, z</param>
        /// <param name="way">points of the route, the runway end last</param><param name="rx">direction of the take-off, x</param><param name="rz">direction of the take-off, z</param>
        /// <param name="radius">smallest turn of the aircraft</param><param name="reach">how near to the runway end the take-off begins: 12 m plus half the size of the aircraft</param>
        /// <param name="straight">metres without steering at the start; out of the hangar 95, see TaxiExit</param>
        internal static Result Run(Spot start, double fx, double fz, IReadOnlyList<Spot> way, double rx, double rz, double radius, double reach = 37, double straight = 10)
        {
            var r = new Result(); if (way == null || way.Count == 0) return r;
            var end = way[way.Count - 1]; double x = start.X, z = start.Z, head = Math.Atan2(fx, fz), waiting = 0, hard = 0, limit = 1500; int next = 0;
            for (int i = 1; i < way.Count; i++) limit += Far(way[i - 1], way[i]);
            limit += Far(start, way[0]);
            if (way.Count > 1 && (way[1].X - way[0].X) * (way[0].X - x) + (way[1].Z - way[0].Z) * (way[0].Z - z) < 0) next = 1;
            while (r.Length < limit)
            {
                if (((int)r.Length) % 10 == 0) r.Track.Add(new Spot(x, z));
                double hx = Math.Sin(head), hz = Math.Cos(head), left = Math.Sqrt((end.X - x) * (end.X - x) + (end.Z - z) * (end.Z - z));
                if (left < reach && hx * rx + hz * rz > 0)
                {
                    // from here the take-off run straightens it out: how far to the side does it get before it runs along the runway?
                    double side = (x - end.X) * rz - (z - end.Z) * rx, off = hx * rz - hz * rx, along = hx * rx + hz * rz;
                    double most = side + Math.Sign(off) * radius * (1 - along);
                    r.Overshoot = Math.Max(Math.Abs(side), Math.Abs(most)); r.Arrives = true; r.Track.Add(new Spot(x, z)); return r;
                }
                if (next >= way.Count) return r;
                var p = way[next]; double ax = p.X, az = p.Z, d; bool passed = (p.X - x) * hx + (p.Z - z) * hz < 0;
                double nx = 0, nz = 0, n = 0; if (next + 1 < way.Count) { nx = way[next + 1].X - p.X; nz = way[next + 1].Z - p.Z; n = Math.Sqrt(nx * nx + nz * nz); }
                double turn, speed = 8;
                if (n > .01)
                {
                    nx /= n; nz /= n; ax += nx * Ahead; az += nz * Ahead; d = Math.Sqrt((ax - x) * (ax - x) + (az - z) * (az - z)); double back = Math.Min(d * .5, Ahead); ax -= nx * back; az -= nz * back;
                    if (d < Ahead || d < Near && passed || waiting > 20) { next++; waiting = 0; }
                }
                else { d = Math.Sqrt((ax - x) * (ax - x) + (az - z) * (az - z)); if (d < 5 || d < Near && passed) next++; }
                double error = Math.IEEERemainder(Math.Atan2(ax - x, az - z) - head, 2 * Math.PI);
                turn = r.Length < straight ? 0 : Math.Max(-1 / radius, Math.Min(1 / radius, error / 12)); if (Math.Abs(turn) * radius > .4) speed = 3;
                // the same rule as WideTurn: a point inside the turning circle is left out after eight seconds of full steering
                hard = Math.Abs(error) > .42 && Math.Abs(turn) * radius > .99 ? hard + Step / speed : 0; if (hard > 8) while (next + 1 < way.Count && WideTurn.Inside(way[next].X - x, way[next].Z - z, hx, hz, radius)) next++;
                waiting = n > .01 && d < 100 ? waiting + Step / speed : 0;
                head += turn * Step; x += Math.Sin(head) * Step; z += Math.Cos(head) * Step; r.Length += Step;
            }
            return r;
        }

        static double Far(Spot a, Spot b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
    }
}
