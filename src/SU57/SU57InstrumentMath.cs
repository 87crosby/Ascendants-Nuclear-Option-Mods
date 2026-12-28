// SU57InstrumentMath: pure maths of the Su-57 standby dials (ASI, ADI, ALT). Pure C# (no Unity or game type): compiled into the plugin
// AND the offline logic test. Port of the MiG-31BM AnalogMath rules (MIG31AnalogInstruments.cs, read-only):
//   * needle angle = startDeg + sweepDeg * (v - min) / (max - min), clamped (wrap optional); the pivot turns by (angle - restDeg) about
//     its local Z (Z points INTO the panel, so a positive angle is anticlockwise from the pilot, the art's convention in ck_build.dials):
//     localRotation = baseRot * Euler(0, 0, angle - restDeg) = baseRot * Euler(0, 0, -deg) with deg the clockwise dial travel;
//   * ADI: Unity eulerAngles.x > 0 is nose DOWN, so a nose-down attitude moves the horizon UP: shift = Signed(pitch) / window * aperture,
//     clamped to the aperture; roll = -Signed(eulerAngles.z) about local Z (native BasicFlightInstruments rolls the horizon by -Z).
// The ADI card is rebuilt from the bundle's own rest mesh (its pivot-frame vertices): the background fan triangles (the deepest layer)
// become sky / earth = disc(aperture) split at the shifted horizon; every other triangle (horizon bar, pitch ladder) is shifted and
// clipped to the disc. UVs are interpolated, submeshes kept, the winding of the art kept. Fixed buffers: no allocation per rebuild.
using System;

namespace SU57Runtime
{
    public static class SU57InstrumentMath
    {
        public const int SourceNone = 0, SourceSpeed = 1, SourceHeight = 2, SourceAttitude = 3;

        public static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        public static float Wrap(float value, float extent) => ((value % extent) + extent) % extent;
        /// <summary>Degrees folded to [-180, 180).</summary>
        public static float Signed(float deg) => Wrap(deg + 180f, 360f) - 180f;

        public static int SourceOf(string source)
        {
            switch (source)
            {
                case "Speed": return SourceSpeed;
                case "Height": return SourceHeight;
                case "Attitude": return SourceAttitude;
                default: return SourceNone;
            }
        }

        /// <summary>The dial value of a source in the art's units (instruments[]: Speed km/h, Height km), from the game's own inputs
        /// (skill cockpit-displays.md: speed = Aircraft.speed x 3.6 as the HUD, altitude = GlobalPosition().y).</summary>
        public static float Read(int source, float speedMs, float altitudeM)
        {
            switch (source)
            {
                case SourceSpeed: return speedMs * 3.6f;
                case SourceHeight: return altitudeM / 1000f;
                default: return float.NaN;
            }
        }

        /// <summary>Needle angle (deg, art convention) of a value; NaN for an invalid value or range. over = clamped.</summary>
        public static float Needle(float value, float min, float max, float start, float sweep, bool wrap, out bool over)
        {
            over = false;
            if (!Finite(value) || !Finite(min) || !Finite(max) || !Finite(start) || !Finite(sweep) || !(max > min)) return float.NaN;
            if (wrap) value = min + Wrap(value - min, max - min);
            else { over = value < min || value > max; value = Math.Max(min, Math.Min(max, value)); }
            return start + sweep * (value - min) / (max - min);
        }

        /// <summary>Pivot turn about local Z (deg) from the rest pose for a needle angle.</summary>
        public static float PivotTurn(float angle, float rest) => angle - rest;

        /// <summary>Horizon shift (pivot-frame metres, +y up) for a native pitch (Transform.eulerAngles.x), clamped to the aperture.</summary>
        public static float Horizon(float nativePitch, float aperture, float window)
        {
            if (!Finite(nativePitch) || !(window > 0f) || !(aperture > 0f)) return 0f;
            float s = Signed(nativePitch) / window * aperture;
            return Math.Max(-aperture, Math.Min(aperture, s));
        }

        /// <summary>Card roll about local Z (deg) for a native roll (Transform.eulerAngles.z).</summary>
        public static float Roll(float nativeRoll) => Finite(nativeRoll) ? -Signed(nativeRoll) : 0f;
    }

    /// <summary>ADI card builder: rest mesh in, clipped / shifted card out (fixed buffers).</summary>
    public sealed class SU57AdiCard
    {
        public const int DiscSides = 48, MaxVerts = 4096, MaxSub = 4;
        const int Scratch = DiscSides + 8;

        // rest data
        float[] rx, ry, rz, ru, rv; int[][] rtri; int restSub;
        // classification: 0 overlay, 1 sky, 2 earth
        int[][] rcls;
        float skyZ, earthZ, skyU, skyV, earthU, earthV; int skySub = -1, earthSub = -1; bool skyCcw = true, earthCcw = true;
        public float Aperture { get; private set; }
        public int SkyTriangles { get; private set; }
        public int EarthTriangles { get; private set; }
        public int OverlayTriangles { get; private set; }
        public bool Valid { get; private set; }

        // output
        public readonly float[] X = new float[MaxVerts], Y = new float[MaxVerts], Z = new float[MaxVerts], U = new float[MaxVerts], V = new float[MaxVerts];
        public readonly int[][] Tri = new int[MaxSub][];
        public readonly int[] TriCount = new int[MaxSub];
        public int SubCount => restSub;
        public int VertexCount { get; private set; }

        // ping-pong clip buffers (swapped, never copied)
        float[] ax = new float[Scratch], ay = new float[Scratch], az = new float[Scratch], au = new float[Scratch], av = new float[Scratch];
        float[] bx = new float[Scratch], by = new float[Scratch], bz = new float[Scratch], bu = new float[Scratch], bv = new float[Scratch];
        readonly float[] cosT = new float[DiscSides], sinT = new float[DiscSides];
        static readonly float innerK = (float)Math.Cos(Math.PI / DiscSides);

        public SU57AdiCard() { for (int s = 0; s < MaxSub; s++) Tri[s] = new int[MaxVerts * 3]; }

        /// <summary>Bind the rest mesh (pivot-frame positions, uv0, triangles per submesh). Returns false (Valid false) when the mesh has no
        /// sky and earth background layer or is larger than the fixed buffers.</summary>
        public bool Bind(float[] x, float[] y, float[] z, float[] u, float[] v, int[][] triangles, float aperture, out string why)
        {
            Valid = false; why = null;
            if (x == null || triangles == null || triangles.Length == 0 || triangles.Length > MaxSub) { why = "no triangles or more than " + MaxSub + " submeshes"; return false; }
            if (!(aperture > 0f)) { why = "aperture <= 0"; return false; }
            int n = x.Length, total = 0;
            foreach (var t in triangles) total += t == null ? 0 : t.Length / 3;
            if (n == 0 || total == 0) { why = "empty mesh"; return false; }
            if (total * (DiscSides + 3) > MaxVerts) { why = "rest mesh too large (" + total + " triangles)"; return false; }
            rx = x; ry = y; rz = z; ru = u; rv = v; rtri = triangles; restSub = triangles.Length; Aperture = aperture;
            for (int i = 0; i < DiscSides; i++) { double a = 2 * Math.PI * i / DiscSides; cosT[i] = (float)Math.Cos(a); sinT[i] = (float)Math.Sin(a); }
            float zmax = float.NegativeInfinity;
            for (int i = 0; i < n; i++) if (z[i] > zmax) zmax = z[i];
            rcls = new int[restSub][];
            int sky = 0, earth = 0, over = 0; double su = 0, sv = 0, eu = 0, ev = 0; int sn = 0, en = 0;
            for (int s = 0; s < restSub; s++)
            {
                var t = triangles[s] ?? new int[0]; rcls[s] = new int[t.Length / 3];
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    int i0 = t[k], i1 = t[k + 1], i2 = t[k + 2];
                    bool back = Math.Abs(z[i0] - zmax) < 1e-4f && Math.Abs(z[i1] - zmax) < 1e-4f && Math.Abs(z[i2] - zmax) < 1e-4f;
                    if (!back) { over++; continue; }
                    float cy = (y[i0] + y[i1] + y[i2]) / 3f;
                    bool ccw = (x[i1] - x[i0]) * (y[i2] - y[i0]) - (y[i1] - y[i0]) * (x[i2] - x[i0]) > 0f;
                    if (cy >= 0f)
                    {
                        rcls[s][k / 3] = 1; sky++; if (skySub < 0) { skySub = s; skyZ = zmax; skyCcw = ccw; }
                        su += u[i0] + u[i1] + u[i2]; sv += v[i0] + v[i1] + v[i2]; sn += 3;
                    }
                    else
                    {
                        rcls[s][k / 3] = 2; earth++; if (earthSub < 0) { earthSub = s; earthZ = zmax; earthCcw = ccw; }
                        eu += u[i0] + u[i1] + u[i2]; ev += v[i0] + v[i1] + v[i2]; en += 3;
                    }
                }
            }
            SkyTriangles = sky; EarthTriangles = earth; OverlayTriangles = over;
            if (sky == 0 || earth == 0) { why = "no sky / earth background layer (" + sky + " / " + earth + ")"; return false; }
            skyU = (float)(su / sn); skyV = (float)(sv / sn); earthU = (float)(eu / en); earthV = (float)(ev / en);
            Valid = true;
            return true;
        }

        /// <summary>Rebuild the card for a horizon shift (pivot-frame metres, +y up). Output in X..V / Tri / TriCount.</summary>
        public void Build(float shift)
        {
            VertexCount = 0;
            for (int s = 0; s < MaxSub; s++) TriCount[s] = 0;
            if (!Valid) return;
            float ap = Aperture;
            if (!(shift >= -ap)) shift = -ap; if (shift > ap) shift = ap;
            // sky = disc with y >= shift; earth = disc with y <= shift
            Region(skySub, skyZ, skyU, skyV, skyCcw, shift, true);
            Region(earthSub, earthZ, earthU, earthV, earthCcw, shift, false);
            for (int s = 0; s < restSub; s++)
            {
                var t = rtri[s]; if (t == null) continue;
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    if (rcls[s][k / 3] != 0) continue;
                    int m = 3;
                    for (int j = 0; j < 3; j++) { int i = t[k + j]; ax[j] = rx[i]; ay[j] = ry[i] + shift; az[j] = rz[i]; au[j] = ru[i]; av[j] = rv[i]; }
                    // fast paths: wholly inside the inscribed circle of the clip polygon -> as is; wholly beyond one side -> dropped
                    float inner = ap * innerK, r2 = inner * inner; bool allIn = true;
                    for (int j = 0; j < 3; j++) allIn &= ax[j] * ax[j] + ay[j] * ay[j] <= r2;
                    if (!allIn)
                    {
                        if ((ay[0] > ap && ay[1] > ap && ay[2] > ap) || (ay[0] < -ap && ay[1] < -ap && ay[2] < -ap)
                            || (ax[0] > ap && ax[1] > ap && ax[2] > ap) || (ax[0] < -ap && ax[1] < -ap && ax[2] < -ap)) continue;
                        m = ClipDisc(m, ap);
                    }
                    Emit(s, m, false);
                }
            }
        }

        void Region(int sub, float z, float u, float v, bool ccw, float shift, bool upper)
        {
            int m = DiscSides;
            for (int i = 0; i < m; i++) { ax[i] = Aperture * cosT[i]; ay[i] = Aperture * sinT[i]; az[i] = z; au[i] = u; av[i] = v; }
            // keep y >= shift (upper) or y <= shift: half-plane n . p >= d
            m = ClipHalf(m, 0f, upper ? 1f : -1f, upper ? shift : -shift);
            Emit(sub, m, !ccw);   // the disc is generated anticlockwise; reverse it when the art's background winding is clockwise
        }

        void Emit(int sub, int m, bool reverse)
        {
            if (m < 3 || sub < 0) return;
            int o = VertexCount;
            if (o + m > MaxVerts || TriCount[sub] + (m - 2) * 3 > Tri[sub].Length) return;
            for (int i = 0; i < m; i++) { X[o + i] = ax[i]; Y[o + i] = ay[i]; Z[o + i] = az[i]; U[o + i] = au[i]; V[o + i] = av[i]; }
            var tri = Tri[sub]; int c = TriCount[sub];
            for (int i = 1; i < m - 1; i++)
            {
                tri[c++] = o;
                tri[c++] = o + (reverse ? i + 1 : i);
                tri[c++] = o + (reverse ? i : i + 1);
            }
            TriCount[sub] = c; VertexCount = o + m;
        }

        // Sutherland-Hodgman against the regular DiscSides-gon of radius r (anticlockwise edges); a -> a
        int ClipDisc(int m, float r)
        {
            for (int e = 0; e < DiscSides && m > 0; e++)
            {
                int f = (e + 1) % DiscSides;
                float x0 = r * cosT[e], y0 = r * sinT[e], x1 = r * cosT[f], y1 = r * sinT[f];
                float nx = -(y1 - y0), ny = x1 - x0;        // inward normal of an anticlockwise edge
                m = ClipHalf(m, nx, ny, nx * x0 + ny * y0);
            }
            return m;
        }

        // keep n . p >= d; a -> b -> a
        int ClipHalf(int m, float nx, float ny, float d)
        {
            if (m == 0) return 0;
            int q = 0;
            int pi = m - 1; float dp = ax[pi] * nx + ay[pi] * ny - d;
            for (int i = 0; i < m; i++)
            {
                float di = ax[i] * nx + ay[i] * ny - d;
                bool inP = dp >= 0f, inI = di >= 0f;
                if (inP != inI && q < Scratch)
                {
                    float t = dp / (dp - di);
                    bx[q] = ax[pi] + (ax[i] - ax[pi]) * t; by[q] = ay[pi] + (ay[i] - ay[pi]) * t; bz[q] = az[pi] + (az[i] - az[pi]) * t;
                    bu[q] = au[pi] + (au[i] - au[pi]) * t; bv[q] = av[pi] + (av[i] - av[pi]) * t; q++;
                }
                if (inI && q < Scratch) { bx[q] = ax[i]; by[q] = ay[i]; bz[q] = az[i]; bu[q] = au[i]; bv[q] = av[i]; q++; }
                pi = i; dp = di;
            }
            var sw = ax; ax = bx; bx = sw; sw = ay; ay = by; by = sw; sw = az; az = bz; bz = sw; sw = au; au = bu; bu = sw; sw = av; av = bv; bv = sw;
            return q;
        }
    }
}
