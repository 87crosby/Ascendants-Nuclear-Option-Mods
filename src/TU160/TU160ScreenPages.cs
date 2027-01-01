// TU160 0.6.0 glass cockpit: the screen pages (layout + drawing), pure C# with no UnityEngine reference, so the same file is
// compiled into TU160.Runtime.dll (drawn by TU160Screens.cs) and into the offline previewer (Art/_work/v060 screens lane,
// tools/screenprev), which rasterises exactly these vertices with the same atlas (TU160ScreenAtlas.g.cs).
// Units: millimetres on the screen face, origin bottom-left, x right, y up. Colours: 0xRRGGBBAA in sRGB (the runtime converts
// to linear for the vertex colours; alpha = opacity). Every primitive is clipped to the current clip rectangle (the face, a tape
// or the attitude window), so nothing draws outside its window. No allocation after construction.
// Pages: PFD (attitude, airspeed km/h, altitude m, heading, Mach, g with max-g, AoA, vertical speed), ND (heading rose, bearing to
// the nearest friendly airbase with OFF flag, ground speed, drift, fuel, sweep, gear), DMG (Tu-160 planform from the mod's own
// 0.3.0 status pictures, 41 parts coloured by health, part groups, engines), SYS (fuel, hydraulics, sweep, gear, brake), ENG
// (centre: 4 x RPM / EGT / oil pressure / oil temperature / fuel pressure, engine state, fuel), CAS (crew alerting: the 0.5.3
// warning set, red / amber). No missile, seeker, lock or RWR signal exists in this file.
using System;

namespace TU160Runtime
{
    internal sealed class ScreenData
    {
        // CAS warning order (priority: red first); W_* indices; the runtime fills Warn[] from its 0.5.3 light states
        internal const int WFire = 0, WEngFail = 1, WLowAlt = 2, WGear = 3, WAoACrit = 4, WOverG = 5, WCabinDmg = 6, WHydFail = 7,
            WFuelLow = 8, WWingDmg = 9, WTailDmg = 10, WFuseDmg = 11, WFuelLeak = 12, WEngDmg = 13, WSweeping = 14, WBrake = 15, WCount = 16;
        internal static readonly string[] WarnText = { "ПОЖАР", "ОТКАЗ ДВ", "ОПАСН ВЫС", "ШАССИ", "α КРИТ", "ПЕРЕГРУЗКА", "КАБИНА РАЗГЕРМ",
            "ОТКАЗ ГИДР", "ТОПЛИВО 15%", "ПОВРЕЖД КРЫЛА", "ПОВРЕЖД ХВОСТА", "ПОВРЕЖД ФЮЗЕЛ", "ТЕЧЬ ТОПЛИВА", "ПОВРЕЖД ДВ", "СТРЕЛОВИДН", "ТОРМОЗ" };
        internal static readonly bool[] WarnRed = { true, true, true, true, true, false, false, false, false, false, false, false, false, false, false, false };
        // displayed values (what the pages drew, for the debug log): S_* indices
        internal const int SSpd = 0, SAlt = 1, SHdg = 2, SPitch = 3, SRoll = 4, SVsi = 5, SMach = 6, SG = 7, SGMax = 8, SAoA = 9, SGs = 10,
            SDrift = 11, SBrg = 12, SDist = 13, SFuel = 14, SSweep = 15, SHyd1 = 16, SHyd2 = 17, SRpm = 18, SEgt = 22, SFuelKg = 26, SCount = 27;
        // part states (DMG page): 0 intact, 1 damaged, 2 critical, 3 gone
        internal const int PIntact = 0, PDamaged = 1, PCritical = 2, PGone = 3;

        internal bool Valid;
        internal float SpeedKmh, Mach, AltM, ClimbMs, Heading, Pitch, Roll, G, GMax, AoA, Sweep, FuelT, FuelKg, FuelLevel, GroundKmh, Drift,
            BearingRel, AirbaseKm, Hyd1, Hyd2;
        internal bool BearingValid, Sweeping, Brake, LegNose, LegL, LegR;
        internal int Gear;                         // 0 up and locked, 1 down and locked, 2 moving
        internal readonly float[] Rpm = new float[4], Egt = new float[4], OilP = new float[4], OilT = new float[4], FuelP = new float[4];
        internal readonly bool[] EngValid = new bool[4], EngFailed = new bool[4], EngDamaged = new bool[4];
        internal readonly bool[] Warn = new bool[WCount];
        internal readonly float[] PartHp = new float[TU160ScreenAtlas.PlanKeys.Length];     // index = plan item (0 = background)
        internal readonly bool[] PartGone = new bool[TU160ScreenAtlas.PlanKeys.Length];
        // outputs of the last draw
        internal readonly float[] Shown = new float[SCount];
        internal readonly int[] PartState = new int[TU160ScreenAtlas.PlanKeys.Length];
        internal readonly int[] CasShown = new int[8]; internal int CasCount, CasActive;

        internal static int PartStateOf(float hp, bool gone) => gone || hp <= 0f ? PGone : hp < 30f ? PCritical : hp < 95f ? PDamaged : PIntact;
    }

    internal sealed class ScreenCanvas
    {
        internal const int MaxVerts = 16000, MaxIdx = 32000;
        internal readonly float[] X = new float[MaxVerts], Y = new float[MaxVerts], U = new float[MaxVerts], V = new float[MaxVerts];
        internal readonly uint[] C = new uint[MaxVerts];
        internal readonly int[] I = new int[MaxIdx];
        internal int NV, NI; internal float W, H; internal bool Overflow;
        float k0x, k0y, k1x, k1y;
        readonly float[] ax = new float[24], ay = new float[24], au = new float[24], av = new float[24];
        readonly float[] bx = new float[24], by = new float[24], bu = new float[24], bv = new float[24];
        readonly char[] tb = new char[64];
        internal readonly char[] Nb = new char[32];
        static readonly short[] glyphOf;
        static readonly float SU, SV, AW, AH;

        static ScreenCanvas()
        {
            AW = TU160ScreenAtlas.Width; AH = TU160ScreenAtlas.Height;
            glyphOf = new short[0x500];
            for (int i = 0; i < glyphOf.Length; i++) glyphOf[i] = -1;
            var g = TU160ScreenAtlas.Glyphs;
            for (int i = 0; i * 8 < g.Length; i++) { int code = (int)g[i * 8]; if (code < glyphOf.Length) glyphOf[code] = (short)i; }
            SU = (TU160ScreenAtlas.SolidX + TU160ScreenAtlas.SolidSize * .5f) / AW; SV = 1f - (TU160ScreenAtlas.SolidY + TU160ScreenAtlas.SolidSize * .5f) / AH;
        }

        internal void Begin(float w, float h) { W = w; H = h; NV = 0; NI = 0; Overflow = false; ClipAll(); }
        internal void ClipAll() { k0x = 0f; k0y = 0f; k1x = W; k1y = H; }
        internal void Clip(float x0, float y0, float x1, float y1) { k0x = Math.Max(0f, x0); k0y = Math.Max(0f, y0); k1x = Math.Min(W, x1); k1y = Math.Min(H, y1); }

        // ---- primitives
        void Emit(int n, float[] px, float[] py, float[] pu, float[] pv, uint c)
        {
            if (n < 3) return;
            float sum = 0f; for (int i = 0; i < n; i++) sum += px[i] + py[i];
            if (float.IsNaN(sum)) return;
            if (NV + n > MaxVerts || NI + 3 * (n - 2) > MaxIdx) { Overflow = true; return; }
            int o = NV;
            for (int i = 0; i < n; i++) { X[NV] = px[i]; Y[NV] = py[i]; U[NV] = pu[i]; V[NV] = pv[i]; C[NV] = c; NV++; }
            for (int i = 1; i < n - 1; i++) { I[NI++] = o; I[NI++] = o + i; I[NI++] = o + i + 1; }
        }

        // axis-aligned textured quad, clipped exactly (uv interpolated)
        internal void Quad(float x0, float y0, float x1, float y1, float u0, float v0, float u1, float v1, uint c)
        {
            if (x1 <= k0x || x0 >= k1x || y1 <= k0y || y0 >= k1y || x1 <= x0 || y1 <= y0) return;
            if (x0 < k0x) { u0 += (u1 - u0) * (k0x - x0) / (x1 - x0); x0 = k0x; }
            if (x1 > k1x) { u1 -= (u1 - u0) * (x1 - k1x) / (x1 - x0); x1 = k1x; }
            if (y0 < k0y) { v0 += (v1 - v0) * (k0y - y0) / (y1 - y0); y0 = k0y; }
            if (y1 > k1y) { v1 -= (v1 - v0) * (y1 - k1y) / (y1 - y0); y1 = k1y; }
            ax[0] = x0; ay[0] = y0; au[0] = u0; av[0] = v0; ax[1] = x1; ay[1] = y0; au[1] = u1; av[1] = v0;
            ax[2] = x1; ay[2] = y1; au[2] = u1; av[2] = v1; ax[3] = x0; ay[3] = y1; au[3] = u0; av[3] = v1;
            Emit(4, ax, ay, au, av, c);
        }

        internal void Fill(float x0, float y0, float x1, float y1, uint c) => Quad(x0, y0, x1, y1, SU, SV, SU, SV, c);

        internal void Box(float x0, float y0, float x1, float y1, float w, uint c)
        {
            Fill(x0, y0, x1, y0 + w, c); Fill(x0, y1 - w, x1, y1, c); Fill(x0, y0 + w, x0 + w, y1 - w, c); Fill(x1 - w, y0 + w, x1, y1 - w, c);
        }

        int ClipEdge(int n, float[] sx, float[] sy, float[] su, float[] sv, float[] dx, float[] dy, float[] du, float[] dv, int axis, float lim, bool keepAbove)
        {
            int m = 0; if (n == 0) return 0;
            float pxv = sx[n - 1], pyv = sy[n - 1], puv = su[n - 1], pvv = sv[n - 1];
            float pd = (axis == 0 ? pxv : pyv) - lim; if (!keepAbove) pd = -pd;
            for (int i = 0; i < n; i++)
            {
                float cx = sx[i], cy = sy[i], cu = su[i], cv = sv[i];
                float cd = (axis == 0 ? cx : cy) - lim; if (!keepAbove) cd = -cd;
                if ((pd >= 0f) != (cd >= 0f) && m < dx.Length)
                {
                    float t = pd / (pd - cd);
                    dx[m] = pxv + (cx - pxv) * t; dy[m] = pyv + (cy - pyv) * t; du[m] = puv + (cu - puv) * t; dv[m] = pvv + (cv - pvv) * t; m++;
                }
                if (cd >= 0f && m < dx.Length) { dx[m] = cx; dy[m] = cy; du[m] = cu; dv[m] = cv; m++; }
                pxv = cx; pyv = cy; puv = cu; pvv = cv; pd = cd;
            }
            return m;
        }

        // convex polygon in ax / ay / au / av (n vertices), clipped to the clip rectangle (Sutherland-Hodgman)
        void PolyA(int n, uint c)
        {
            bool inside = true; float mnx = float.MaxValue, mny = float.MaxValue, mxx = float.MinValue, mxy = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                if (ax[i] < mnx) mnx = ax[i]; if (ax[i] > mxx) mxx = ax[i]; if (ay[i] < mny) mny = ay[i]; if (ay[i] > mxy) mxy = ay[i];
            }
            if (mxx <= k0x || mnx >= k1x || mxy <= k0y || mny >= k1y) return;
            inside = mnx >= k0x && mxx <= k1x && mny >= k0y && mxy <= k1y;
            if (inside) { Emit(n, ax, ay, au, av, c); return; }
            n = ClipEdge(n, ax, ay, au, av, bx, by, bu, bv, 0, k0x, true);
            n = ClipEdge(n, bx, by, bu, bv, ax, ay, au, av, 0, k1x, false);
            n = ClipEdge(n, ax, ay, au, av, bx, by, bu, bv, 1, k0y, true);
            n = ClipEdge(n, bx, by, bu, bv, ax, ay, au, av, 1, k1y, false);
            Emit(n, ax, ay, au, av, c);
        }

        internal void Tri(float x0, float y0, float x1, float y1, float x2, float y2, uint c)
        {
            ax[0] = x0; ay[0] = y0; ax[1] = x1; ay[1] = y1; ax[2] = x2; ay[2] = y2;
            for (int i = 0; i < 3; i++) { au[i] = SU; av[i] = SV; }
            PolyA(3, c);
        }

        // solid quad given by 4 corners (convex, any orientation)
        internal void Quad4(float x0, float y0, float x1, float y1, float x2, float y2, float x3, float y3, uint c)
        {
            ax[0] = x0; ay[0] = y0; ax[1] = x1; ay[1] = y1; ax[2] = x2; ay[2] = y2; ax[3] = x3; ay[3] = y3;
            for (int i = 0; i < 4; i++) { au[i] = SU; av[i] = SV; }
            PolyA(4, c);
        }

        internal void Line(float x0, float y0, float x1, float y1, float w, uint c)
        {
            float dx = x1 - x0, dy = y1 - y0, l = (float)Math.Sqrt(dx * dx + dy * dy); if (l < 1e-5f) return;
            float nx = -dy / l * w * .5f, ny = dx / l * w * .5f;
            Quad4(x0 + nx, y0 + ny, x0 - nx, y0 - ny, x1 - nx, y1 - ny, x1 + nx, y1 + ny, c);
        }

        // rotated line about (cx, cy): points given in the unrotated frame (cos / sin of the rotation, counter-clockwise)
        internal void LineR(float cx, float cy, float co, float si, float x0, float y0, float x1, float y1, float w, uint c) =>
            Line(cx + x0 * co - y0 * si, cy + x0 * si + y0 * co, cx + x1 * co - y1 * si, cy + x1 * si + y1 * co, w, c);

        internal void Arc(float cx, float cy, float r, float a0, float a1, float w, uint c, int seg)
        {
            // angles in degrees clockwise from the top
            float px = 0f, py = 0f;
            for (int i = 0; i <= seg; i++)
            {
                double a = (a0 + (a1 - a0) * i / seg) * Math.PI / 180.0;
                float x = cx + r * (float)Math.Sin(a), y = cy + r * (float)Math.Cos(a);
                if (i > 0) Line(px, py, x, y, w, c);
                px = x; py = y;
            }
        }

        // ---- text: em = font size in mm (Arial Narrow Bold; cap height 0.71 em); y = middle of the capitals; align -1 / 0 / +1
        static int Glyph(char ch) { int i = ch < glyphOf.Length ? glyphOf[ch] : -1; return i >= 0 ? i : glyphOf['?']; }

        internal float TextW(char[] s, int n, float em)
        {
            float k = em / TU160ScreenAtlas.Em, w = 0f; var g = TU160ScreenAtlas.Glyphs;
            for (int i = 0; i < n; i++) w += g[Glyph(s[i]) * 8 + 5] * k;
            return w;
        }

        internal float TextW(string s, float em) { int n = Copy(s); return TextW(tb, n, em); }

        int Copy(string s) { int n = Math.Min(s.Length, tb.Length); s.CopyTo(0, tb, 0, n); return n; }

        internal float Text(float x, float y, string s, float em, uint c, int align) { int n = Copy(s); return Text(x, y, tb, n, em, c, align); }

        internal float Text(float x, float y, char[] s, int n, float em, uint c, int align)
        {
            float k = em / TU160ScreenAtlas.Em, w = TextW(s, n, em);
            float pen = align < 0 ? x : align > 0 ? x - w : x - w * .5f, baseY = y - TU160ScreenAtlas.CapHeight * k * .5f;
            var g = TU160ScreenAtlas.Glyphs;
            for (int i = 0; i < n; i++)
            {
                int o = Glyph(s[i]) * 8;
                float gw = g[o + 3], gh = g[o + 4];
                if (gw > 0f)
                {
                    float x0 = pen + g[o + 6] * k, yt = baseY + g[o + 7] * k;
                    Quad(x0, yt - gh * k, x0 + gw * k, yt, g[o + 1] / AW, 1f - (g[o + 2] + gh) / AH, (g[o + 1] + gw) / AW, 1f - g[o + 2] / AH, c);
                }
                pen += g[o + 5] * k;
            }
            return w;
        }

        // text rotated counter-clockwise by (co, si) about its own centre (cx, cy)
        internal void TextRot(float cx, float cy, char[] s, int n, float em, uint c, float co, float si)
        {
            float k = em / TU160ScreenAtlas.Em, w = TextW(s, n, em);
            float pen = -w * .5f, baseY = -TU160ScreenAtlas.CapHeight * k * .5f;
            var g = TU160ScreenAtlas.Glyphs;
            for (int i = 0; i < n; i++)
            {
                int o = Glyph(s[i]) * 8;
                float gw = g[o + 3], gh = g[o + 4];
                if (gw > 0f)
                {
                    float x0 = pen + g[o + 6] * k, yt = baseY + g[o + 7] * k, x1 = x0 + gw * k, y0 = yt - gh * k;
                    float u0 = g[o + 1] / AW, u1 = (g[o + 1] + gw) / AW, v0 = 1f - (g[o + 2] + gh) / AH, v1 = 1f - g[o + 2] / AH;
                    Corner(0, cx, cy, co, si, x0, y0, u0, v0); Corner(1, cx, cy, co, si, x1, y0, u1, v0);
                    Corner(2, cx, cy, co, si, x1, yt, u1, v1); Corner(3, cx, cy, co, si, x0, yt, u0, v1);
                    PolyA(4, c);
                }
                pen += g[o + 5] * k;
            }
        }

        void Corner(int i, float cx, float cy, float co, float si, float x, float y, float u, float v)
        {
            ax[i] = cx + x * co - y * si; ay[i] = cy + x * si + y * co; au[i] = u; av[i] = v;
        }

        // the planform: status-canvas rect (px, y down) -> mm through (ox, oy, s): X = ox + px s, Y = oy - py s
        internal void Picture(int item, float ox, float oy, float s, uint c)
        {
            var r = TU160ScreenAtlas.PlanRects; int o = item * 8;
            float x0 = ox + r[o] * s, y1 = oy - r[o + 1] * s, x1 = x0 + r[o + 2] * s, y0 = y1 - r[o + 3] * s;
            Quad(x0, y0, x1, y1, r[o + 4] / AW, 1f - (r[o + 5] + r[o + 7]) / AH, (r[o + 4] + r[o + 6]) / AW, 1f - r[o + 5] / AH, c);
        }

        // ---- numbers into Nb (no allocation); returns the length
        internal int Num(float v, int dec, bool plus) => Num(v, dec, plus, 0);

        internal int Num(float v, int dec, bool plus, int zeroPad)
        {
            if (!(Math.Abs(v) < 1e7f)) { int m = Math.Max(2, zeroPad); for (int i = 0; i < m; i++) Nb[i] = '-'; return m; }
            long p10 = 1; for (int i = 0; i < dec; i++) p10 *= 10;
            long iv = (long)Math.Round(Math.Abs((double)v) * p10, MidpointRounding.AwayFromZero);
            bool neg = v < 0f && iv != 0;
            int n = 0;
            // digits reversed into the tail of Nb, then moved
            int t = Nb.Length; int digits = 0;
            do
            {
                if (dec > 0 && digits == dec) Nb[--t] = '.';
                Nb[--t] = (char)('0' + (int)(iv % 10)); iv /= 10; digits++;
            } while ((iv > 0 || digits <= dec || digits < zeroPad) && t > 2);
            if (neg) Nb[n++] = '-'; else if (plus) Nb[n++] = '+';
            for (int i = t; i < Nb.Length; i++) Nb[n++] = Nb[i];
            return n;
        }

        internal int Append(int n, string s) { for (int i = 0; i < s.Length && n < Nb.Length; i++) Nb[n++] = s[i]; return n; }
    }

    internal static class TU160ScreenPages
    {
        internal const int Pfd = 0, Nd = 1, Dmg = 2, Sys = 3, Eng = 4, Cas = 5, Count = 6;
        internal static readonly string[] Names = { "pfd", "nd", "dmg", "sys", "eng", "cas" };
        // designed face sizes (mm), = tu160_cockpit.MFD_W / MFD_H, ENG_W / ENG_H, CAS_W / CAS_H
        internal static readonly float[] DesignW = { 200f, 200f, 200f, 200f, 460f, 440f }, DesignH = { 160f, 160f, 160f, 160f, 226f, 34f };
        // refresh period (s): attitude with every frame, the rest every second one
        internal static readonly float[] Period = { .015f, .03f, .03f, .03f, .03f, .03f };

        internal static int PageOf(string name) { for (int i = 0; i < Count; i++) if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase)) return i; return -1; }

        // palette (sRGB, 0xRRGGBBAA)
        internal const uint BG = 0x000101FF, INK = 0x18EA30FF, TEXT = 0x08AC20FF, LINE = 0x007C14FF, DIM = 0x00540CFF, WHITE = 0xECF0ECFF, GREEN = INK,
            AMBER = 0xFF9E0AFF, RED = 0xFF2E1EFF, REDFILL = 0x3E0603FF, GONE = 0x6C746CFF, FUEL = 0xCCF60CFF, SKY = 0x002E66FF, EARTH = 0x5E2C04FF,
            SKYRIM = 0x0C76E2FF, EARTHRIM = 0xE27010FF, BLACK = 0x000000FF;
        // Phosphor green on black, as on the game's own cockpit displays. White belongs to the horizon, pointers and
        // the airframe drawing. Amber and red only appear on a fault.

        internal static void Draw(ScreenCanvas c, int page, ScreenData d)
        {
            c.Begin(DesignW[page], DesignH[page]);
            if (!d.Valid) return;            // screen off (the face shows its dark glass)
            c.Fill(0f, 0f, c.W, c.H, BG);
            switch (page)
            {
                case Pfd: DrawPfd(c, d); break;
                case Nd: DrawNd(c, d); break;
                case Dmg: DrawDmg(c, d); break;
                case Sys: DrawSys(c, d); break;
                case Eng: DrawEng(c, d); break;
                case Cas: DrawCas(c, d); break;
            }
            c.ClipAll();
        }

        static float Repeat(float v, float p) { v %= p; return v < 0f ? v + p : v; }
        // the displayed rounding (ScreenCanvas.Num rounds half away from zero); Shown[] records the same value
        static float Rnd(float v, int dec = 0) => (float)Math.Round((double)v, dec, MidpointRounding.AwayFromZero);
        static float Clamp(float v, float a, float b) => v < a ? a : v > b ? b : v;

        static void Label(ScreenCanvas c, float x, float y, string s, float em, uint col, int align) => c.Text(x, y, s, em, col, align);

        // ---------------------------------------------------------------- PFD (200 x 160)
        const float AttX0 = 46f, AttX1 = 154f, AttY0 = 26f, AttY1 = 138f, AttCx = 100f, AttCy = 82f, PitchK = 2.0f;

        static void DrawPfd(ScreenCanvas c, ScreenData d)
        {
            float pitch = Clamp(d.Pitch, -90f, 90f), roll = d.Roll, rr = roll * (float)Math.PI / 180f;
            float co = (float)Math.Cos(rr), si = (float)Math.Sin(rr);
            Ball(c, AttCx, AttCy, 46f, PitchK, d.Pitch, co, si, 1f);
            d.Shown[ScreenData.SPitch] = Rnd(pitch, 1); d.Shown[ScreenData.SRoll] = Rnd(roll, 1);

            // airspeed tape (km/h)
            Tape(c, 4f, 42f, d.SpeedKmh, 0.35f, 10, 50, 0f, true, 3);
            d.Shown[ScreenData.SSpd] = Rnd(d.SpeedKmh);
            Label(c, 23f, 20f, "V км/ч", 4.6f, TEXT, 0);
            // altitude tape (m)
            Tape(c, 158f, 196f, d.AltM, 0.06f, 50, 200, -10000f, false, 5);
            d.Shown[ScreenData.SAlt] = Rnd(d.AltM);
            Label(c, 177f, 20f, "H м", 4.6f, TEXT, 0);

            // heading tape (bottom)
            c.Fill(AttX0, 21.4f, AttX1, 22f, LINE); c.Fill(AttX0, 17.5f, AttX0 + .7f, 22f, LINE); c.Fill(AttX1 - .7f, 17.5f, AttX1, 22f, LINE);
            c.Clip(AttX0, 4f, AttX1, 22f);
            float hdg = Repeat(d.Heading, 360f);
            int h0 = (int)Math.Floor((hdg - 50f) / 5f) * 5;
            for (int v = h0; v <= hdg + 50f; v += 5)
            {
                float x = AttCx + (v - hdg) * 1.2f; bool ten = v % 10 == 0;
                c.Fill(x - .3f, ten ? 17.5f : 19.5f, x + .3f, 22f, ten ? INK : LINE);
                if (!ten || Math.Abs(x - AttCx) < 17f || Math.Abs(x - AttCx) > 49f) continue;       // no label under the heading box
                int dv = (int)Repeat(v, 360f);
                if (dv % 90 == 0) Label(c, x, 12.5f, dv == 0 ? "С" : dv == 90 ? "В" : dv == 180 ? "Ю" : "З", 5.2f, WHITE, 0);
                else { int n = c.Num(dv, 0, false, 3); c.Text(x, 12.5f, c.Nb, n, 4.4f, TEXT, 0); }
            }
            c.ClipAll();
            c.Fill(AttCx - 12f, 5.5f, AttCx + 12f, 22.6f, BG); c.Box(AttCx - 11f, 5.8f, AttCx + 11f, 17.4f, .6f, INK);
            c.Tri(AttCx, 21.6f, AttCx - 2.2f, 17.9f, AttCx + 2.2f, 17.9f, WHITE);
            {
                float hs = Rnd(hdg); if (hs >= 360f) hs -= 360f;
                int n = c.Num(hs, 0, false, 3); c.Text(AttCx, 11.6f, c.Nb, n, 7f, INK, 0);
                d.Shown[ScreenData.SHdg] = hs;
            }

            // top row: Mach, load factor (max), AoA, vertical speed
            float ty0 = 150.5f;
            Label(c, 4f, ty0, "М", 5f, TEXT, -1);
            { int n = c.Num(d.Mach, 2, false); c.Text(10f, ty0, c.Nb, n, 7.5f, INK, -1); d.Shown[ScreenData.SMach] = Rnd(d.Mach, 2); }
            Label(c, 46f, ty0, "n", 5f, TEXT, -1);
            { int n = c.Num(d.G, 1, false); c.Text(51f, ty0, c.Nb, n, 7.5f, d.Warn[ScreenData.WOverG] ? AMBER : INK, -1); d.Shown[ScreenData.SG] = Rnd(d.G, 1); }
            Label(c, 68f, ty0 + 1.5f, "max", 4.2f, TEXT, -1);
            { int n = c.Num(d.GMax, 1, false); c.Text(76.5f, ty0 + 1.5f, c.Nb, n, 4.8f, TEXT, -1); d.Shown[ScreenData.SGMax] = Rnd(d.GMax, 1); }
            Label(c, 100f, ty0, "α", 5.6f, TEXT, -1);
            { int n = c.Num(d.AoA, 1, false); n = c.Append(n, "°"); c.Text(106f, ty0, c.Nb, n, 7.5f, d.Warn[ScreenData.WAoACrit] ? RED : INK, -1); d.Shown[ScreenData.SAoA] = Rnd(d.AoA, 1); }
            Label(c, 140f, ty0, "Vу", 5f, TEXT, -1);
            { int n = c.Num(d.ClimbMs, 1, true); c.Text(196f, ty0, c.Nb, n, 7.5f, INK, 1); d.Shown[ScreenData.SVsi] = Rnd(d.ClimbMs, 1); }
            c.Fill(4f, 141.5f, 196f, 142f, DIM);
        }

        // Round horizon. Sky first, the earth as a fan below the horizon chord, then the ladder, all turned with the aircraft.
        static void Ball(ScreenCanvas c, float cx, float cy, float R, float k, float pitchDeg, float co, float si, float size)
        {
            if (float.IsNaN(pitchDeg) || float.IsNaN(co)) { Label(c, cx, cy, "ОТКАЗ", 8f * size, AMBER, 0); return; }
            const int Seg = 60;
            float yh = -Clamp(pitchDeg, -90f, 90f) * k, chord = Clamp(yh / R, -1f, 1f), a0 = (float)Math.Asin(chord);
            for (int side = 0; side < 2; side++)
            {
                // Angles run counter-clockwise from the right wing in the turned frame.
                double from = side == 0 ? a0 : Math.PI - a0, sweep = side == 0 ? Math.PI - 2 * a0 : Math.PI + 2 * a0;
                if (sweep < .002) continue;
                float my = R * chord, px = 0f, py = 0f;
                for (int i = 0; i <= Seg; i++)
                {
                    double a = from + sweep * i / Seg; float x = R * (float)Math.Cos(a), y = R * (float)Math.Sin(a);
                    if (i > 0)
                    {
                        c.Tri(cx - my * si, cy + my * co, cx + px * co - py * si, cy + px * si + py * co, cx + x * co - y * si, cy + x * si + y * co, side == 0 ? SKY : EARTH);
                        c.LineR(cx, cy, co, si, px, py, x, y, .8f * size, side == 0 ? SKYRIM : EARTHRIM);
                    }
                    px = x; py = y;
                }
            }
            if (Math.Abs(yh) < R) { float w = (float)Math.Sqrt(R * R - yh * yh) - .4f * size; c.LineR(cx, cy, co, si, -w, yh, w, yh, .8f * size, WHITE); }
            for (int q = -90; q <= 90; q += 5)
            {
                if (q == 0) continue;
                bool ten = q % 10 == 0; float y = yh + q * k, a = 5f * size, b = (ten ? 15f : 9f) * size, reach = b + (ten ? 8f : 2f) * size;
                if (y * y + reach * reach > (R - 1.5f * size) * (R - 1.5f * size) || y > R - 10f * size) continue;
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    c.LineR(cx, cy, co, si, sx * a, y, sx * b, y, .55f * size, WHITE);
                    if (ten) c.LineR(cx, cy, co, si, sx * b, y, sx * b, y + (q < 0 ? 2f : -2f) * size, .55f * size, WHITE);
                    if (!ten || Math.Abs(q) > 80) continue;
                    int n = c.Num(Math.Abs(q), 0, false); float lx = sx * (b + 4.6f * size);
                    c.TextRot(cx + lx * co - y * si, cy + lx * si + y * co, c.Nb, n, 4.8f * size, WHITE, co, si);
                }
            }
            // Fixed bank scale outside the ball, white index turning with the horizon inside it.
            for (int i = 0; i < BankTicks.Length; i++)
            {
                int t = BankTicks[i]; float ar = t * (float)Math.PI / 180f, l = (t % 30 == 0 ? 5f : 3f) * size, sn = (float)Math.Sin(ar), cs = (float)Math.Cos(ar), r0 = R + 1.8f * size;
                c.Line(cx + r0 * sn, cy + r0 * cs, cx + (r0 + l) * sn, cy + (r0 + l) * cs, (t % 30 == 0 ? .7f : .55f) * size, t % 30 == 0 ? INK : LINE);
            }
            float ty = R - 1f * size, by = R - 6.4f * size, bw = 2.6f * size;
            c.Tri(cx - ty * si, cy + ty * co, cx - bw * co - by * si, cy - bw * si + by * co, cx + bw * co - by * si, cy + bw * si + by * co, WHITE);
            // Aircraft datum with a dark edge.
            for (int pass = 0; pass < 2; pass++)
            {
                float w = (pass == 0 ? 1.9f : 1f) * size, e = (pass == 0 ? .45f : 0f) * size; uint col = pass == 0 ? BLACK : WHITE;
                for (int sx = -1; sx <= 1; sx += 2)
                {
                    c.Line(cx + sx * (27f * size + e), cy, cx + sx * 12f * size, cy, w, col);
                    c.Line(cx + sx * 12.5f * size, cy + w * .5f, cx + sx * 12.5f * size, cy - 4f * size - e, w, col);
                    c.Line(cx, cy + .2f * size, cx + sx * (6f * size + e), cy - 4f * size - e * .7f, w, col);
                }
            }
        }

        static void Alert(ScreenCanvas c, float x0, float y0, float x1, float y1, bool live = true)
        {
            if (live) c.Fill(x0, y0, x1, y1, REDFILL);
            c.Box(x0, y0, x1, y1, .7f, live ? RED : GONE);
        }

        // Hollow while sound, solid once hit.
        static void StateMark(ScreenCanvas c, float x, float y, float size, uint col)
        {
            c.Box(x, y, x + size, y + size, .55f, col);
            if (col == AMBER || col == RED) c.Fill(x + 1.1f, y + 1.1f, x + size - 1.1f, y + size - 1.1f, col);
        }

        static readonly int[] BankTicks = { -60, -45, -30, -20, -10, 0, 10, 20, 30, 45, 60 };

        // vertical tape between x0 and x1 (y AttY0 .. AttY1), value v centred, k mm per unit, minor / major steps, value box
        static void Tape(ScreenCanvas c, float x0, float x1, float v, float k, int minor, int major, float floor, bool ticksRight, int digits)
        {
            float edge = ticksRight ? x1 : x0, inward = ticksRight ? -1f : 1f;
            c.Fill(edge - .35f, AttY0, edge + .35f, AttY1, LINE);
            c.Fill(Math.Min(edge, edge + inward * 5f), AttY0, Math.Max(edge, edge + inward * 5f), AttY0 + .7f, LINE); c.Fill(Math.Min(edge, edge + inward * 5f), AttY1 - .7f, Math.Max(edge, edge + inward * 5f), AttY1, LINE);
            c.Clip(x0, AttY0, x1, AttY1);
            float half = (AttY1 - AttY0) * .5f / k + major;
            if (Math.Abs(v) < 1e6f)
            {
                long a = (long)Math.Floor((v - half) / minor) * minor;
                for (long t = a; t <= v + half; t += minor)
                {
                    if (t < floor) continue;
                    float y = AttCy + (t - v) * k; bool big = t % major == 0;
                    float l = big ? 4.5f : 2.5f;
                    if (ticksRight) c.Fill(x1 - l, y - .3f, x1, y + .3f, big ? INK : LINE); else c.Fill(x0, y - .3f, x0 + l, y + .3f, big ? INK : LINE);
                    if (big && Math.Abs(y - AttCy) > 9f && y > AttY0 + 3.2f && y < AttY1 - 3.2f) { int n = c.Num(t, 0, false); if (ticksRight) c.Text(x1 - 6f, y, c.Nb, n, 4.8f, TEXT, 1); else c.Text(x0 + 6f, y, c.Nb, n, 4.8f, TEXT, -1); }
                }
            }
            c.ClipAll();
            // value box
            float bx0 = ticksRight ? x0 : x0 + 5f, bx1 = ticksRight ? x1 - 5f : x1;
            c.Fill(ticksRight ? x0 : x0 + .4f, AttCy - 6.6f, ticksRight ? x1 - .4f : x1, AttCy + 6.6f, BG);
            c.Fill(bx0, AttCy - 6f, bx1, AttCy + 6f, BLACK); c.Box(bx0, AttCy - 6f, bx1, AttCy + 6f, .6f, INK);
            if (ticksRight) c.Tri(bx1 + .3f, AttCy - 2.4f, bx1 + .3f, AttCy + 2.4f, x1 - .3f, AttCy, WHITE); else c.Tri(bx0 - .3f, AttCy - 2.4f, bx0 - .3f, AttCy + 2.4f, x0 + .3f, AttCy, WHITE);
            int m = c.Num(v, 0, false);
            c.Text(bx1 - 1.8f, AttCy, c.Nb, m, 7.6f, INK, 1);
        }

        // ---------------------------------------------------------------- ND (200 x 160)
        static void DrawNd(ScreenCanvas c, ScreenData d)
        {
            const float cx = 100f, cy = 66f, R = 54f;
            float hdg = Repeat(d.Heading, 360f);
            for (int a = 0; a < 360; a += 5)
            {
                float th = (a - hdg) * (float)Math.PI / 180f, s = (float)Math.Sin(th), co = (float)Math.Cos(th);
                float l = a % 10 == 0 ? 4f : 2f;
                c.Line(cx + R * s, cy + R * co, cx + (R - l) * s, cy + (R - l) * co, a % 10 == 0 ? .7f : .5f, a % 10 == 0 ? INK : LINE);
                if (a % 30 == 0)
                {
                    float r2 = R - 9f; string lab = a == 0 ? "С" : a == 90 ? "В" : a == 180 ? "Ю" : a == 270 ? "З" : null;
                    if (lab != null) Label(c, cx + r2 * s, cy + r2 * co, lab, 6.4f, a == 0 ? WHITE : INK, 0);
                    else { int n = c.Num(a / 10, 0, false, 2); c.Text(cx + r2 * s, cy + r2 * co, c.Nb, n, 5.6f, TEXT, 0); }     // "03" / "06": never read as З
                }
            }
            // lubber line and heading box
            c.Arc(cx, cy, R + .4f, 0f, 360f, .6f, LINE, 72);
            c.Tri(cx, cy + R + .5f, cx - 2.6f, cy + R + 5f, cx + 2.6f, cy + R + 5f, WHITE);
            c.Fill(cx - 13f, 131f, cx + 13f, 145f, BLACK); c.Box(cx - 13f, 131f, cx + 13f, 145f, .6f, INK);
            { float hs = Rnd(hdg); if (hs >= 360f) hs -= 360f; int n = c.Num(hs, 0, false, 3); n = c.Append(n, "°"); c.Text(cx, 138f, c.Nb, n, 8f, INK, 0); d.Shown[ScreenData.SHdg] = hs; }
            Label(c, cx, 152.5f, "КУРС", 4.8f, TEXT, 0);
            // bearing pointer to the nearest friendly airbase (OFF flag when there is none)
            if (d.BearingValid && !float.IsNaN(d.BearingRel))
            {
                float th = d.BearingRel * (float)Math.PI / 180f, s = (float)Math.Sin(th), co = (float)Math.Cos(th);
                c.Line(cx - (R - 8f) * s, cy - (R - 8f) * co, cx + (R - 13f) * s, cy + (R - 13f) * co, 1.1f, GREEN);
                float hx = cx + (R - 6f) * s, hy = cy + (R - 6f) * co, bx = cx + (R - 14f) * s, by = cy + (R - 14f) * co;
                c.Tri(hx, hy, bx + 3f * co, by - 3f * s, bx - 3f * co, by + 3f * s, GREEN);
                d.Shown[ScreenData.SBrg] = Rnd(d.BearingRel);
            }
            else
            {
                Alert(c, cx - 15f, cy - 30f, cx + 15f, cy - 20f); Label(c, cx, cy - 25f, "АЭР ОТКЛ", 5.4f, WHITE, 0);
                d.Shown[ScreenData.SBrg] = float.NaN;
            }
            // aircraft symbol
            c.Fill(cx - .5f, cy - 7f, cx + .5f, cy + 6f, WHITE); c.Fill(cx - 7f, cy + 1f, cx + 7f, cy + 2f, WHITE); c.Fill(cx - 3f, cy - 6.5f, cx + 3f, cy - 5.6f, WHITE);
            // left column: ground speed, drift, sweep
            Field(c, 4f, 141f, "ПС км/ч", c.Num(d.GroundKmh, 0, false), INK, -1); d.Shown[ScreenData.SGs] = Rnd(d.GroundKmh);
            { int n = c.Num(d.Drift, 0, true); n = c.Append(n, "°"); Field(c, 4f, 109f, "УС", n, INK, -1); d.Shown[ScreenData.SDrift] = Rnd(d.Drift); }
            { int n = c.Num(d.Sweep, 0, false); n = c.Append(n, "°"); Field(c, 4f, 77f, "СТР", n, d.Sweeping ? AMBER : INK, -1); d.Shown[ScreenData.SSweep] = Rnd(d.Sweep); }
            // right column: fuel, airbase distance, gear
            Field(c, 196f, 141f, "ТОПЛ т", c.Num(d.FuelT, 1, false), d.Warn[ScreenData.WFuelLow] ? AMBER : INK, 1); d.Shown[ScreenData.SFuel] = Rnd(d.FuelT, 1);
            if (d.BearingValid && !float.IsNaN(d.AirbaseKm)) { Field(c, 196f, 109f, "АЭР км", c.Num(d.AirbaseKm, 0, false), GREEN, 1); d.Shown[ScreenData.SDist] = Rnd(d.AirbaseKm); }
            else { Field(c, 196f, 109f, "АЭР км", c.Num(float.NaN, 0, false, 3), TEXT, 1); d.Shown[ScreenData.SDist] = float.NaN; }
            c.Box(156f, 71f, 196f, 90f, .45f, d.Gear == 2 ? AMBER : DIM);
            Label(c, 193.4f, 85.6f, "ШАССИ", 4.4f, TEXT, 1);
            Label(c, 193.4f, 77f, d.Gear == 1 ? "ВЫП" : d.Gear == 2 ? "ПЕРЕХ" : "УБР", 6.6f, d.Gear == 1 ? GREEN : d.Gear == 2 ? AMBER : INK, 1);
        }

        // label (small, grey) above a value (Nb, n chars)
        static void Field(ScreenCanvas c, float x, float y, string label, int n, uint col, int align)
        {
            float inset = align < 0 ? 2.6f : -2.6f; c.Box(align < 0 ? x : x - 40f, y - 6f, align < 0 ? x + 40f : x, y + 13f, .45f, DIM);
            c.Text(x + inset, y, c.Nb, n, 7.2f, col, align);         // value first (Nb is reused by the label call below only through strings)
            c.Text(x + inset, y + 8.6f, label, 4.4f, TEXT, align);
        }

        // ---------------------------------------------------------------- DMG (200 x 160): planform + groups + engines
        // groups: plan item lists built once from the atlas keys (same part sets as the 0.5.3 damage lights)
        static readonly string[] GroupName = { "КРЫЛО Л", "КРЫЛО П", "ФЮЗЕЛЯЖ", "ХВОСТ", "КАБИНА", "ГОНДОЛА Л", "ГОНДОЛА П" };
        static readonly int[][] Groups = BuildGroups();
        static readonly int[] PlanOrder = BuildPlanOrder();

        static int[][] BuildGroups()
        {
            var keys = TU160ScreenAtlas.PlanKeys; var lists = new System.Collections.Generic.List<int>[7];
            for (int g = 0; g < 7; g++) lists[g] = new System.Collections.Generic.List<int>();
            for (int i = 1; i < keys.Length; i++)
            {
                string k = keys[i]; bool L = k.EndsWith("_L", StringComparison.Ordinal), Rr = k.EndsWith("_R", StringComparison.Ordinal);
                // 0.7.0 (63 parts): the inner glove (gloveinner_X) joins its wing group; tailcone and finroot join the tail group
                // (wingmid / slat1b / slat2b, intake2 / engines2 / nozzles2 are covered by the prefixes; cheekfwd, gearbayfwd,
                // fuselage_FC / _RA stay fuselage)
                bool wing = k.StartsWith("wing", StringComparison.Ordinal) || k.StartsWith("flap", StringComparison.Ordinal) || k.StartsWith("aileron", StringComparison.Ordinal) || k.StartsWith("slat", StringComparison.Ordinal) || k.StartsWith("gloveinner", StringComparison.Ordinal);
                bool nac = k.StartsWith("intake", StringComparison.Ordinal) || k.StartsWith("engines", StringComparison.Ordinal) || k.StartsWith("nozzles", StringComparison.Ordinal);
                bool tail = k == "tail" || k == "tailcone" || k == "finroot" || k == "fin" || k == "rudder" || k.StartsWith("stab", StringComparison.Ordinal);
                int g = wing ? (L ? 0 : 1) : nac ? (L ? 5 : 6) : tail ? 3 : k == "cockpit" ? 4 : 2;
                if (wing && !L && !Rr) g = 2;
                lists[g].Add(i);
            }
            var r = new int[7][]; for (int g = 0; g < 7; g++) r[g] = lists[g].ToArray(); return r;
        }

        static int[] BuildPlanOrder()
        {
            // visible parts first, x-ray parts (intakes, engine sections, gear bays: under the glove) last so a damaged one shows
            var m = TU160ScreenAtlas.PlanModes; var l = new System.Collections.Generic.List<int>();
            for (int pass = 0; pass < 2; pass++) for (int i = 1; i < m.Length; i++) if ((m[i] == 1) == (pass == 1)) l.Add(i);
            return l.ToArray();
        }

        static readonly uint[] StateFill = { 0x0A5A18D8, 0xD87E00F0, 0xE0220EF4, 0x2A2E2AD0 };
        static readonly uint[] StateText = { GREEN, AMBER, RED, GONE };
        static readonly string[] StateName = { "НОРМА", "ПОВР", "КРИТ", "НЕТ" };

        static void DrawDmg(ScreenCanvas c, ScreenData d)
        {
            Label(c, 4f, 153f, "ПОВРЕЖДЕНИЯ", 5.4f, INK, -1);
            // planform: status-canvas drawing box x 53..969, y 22..912 px fitted into x 2..132, y 2..146
            const float s = 0.1419f; const float ox = 67f - 511f * s, oy = 74f + 467f * s;
            int np = TU160ScreenAtlas.PlanKeys.Length;
            for (int i = 1; i < np; i++) d.PartState[i] = ScreenData.PartStateOf(d.PartHp[i], d.PartGone[i]);
            foreach (int i in PlanOrder)
            {
                int st = d.PartState[i];
                if (TU160ScreenAtlas.PlanModes[i] == 1 && st == ScreenData.PIntact) continue;      // x-ray part: shown when hit
                c.Picture(i, ox, oy, s, StateFill[st]);
            }
            c.Picture(0, ox, oy, s, 0xC8D2DCB4);          // outline over the fills
            // groups
            for (int g = 0; g < 7; g++)
            {
                int worst = 0; float minHp = 100f;
                foreach (int i in Groups[g]) { int st = d.PartState[i] == ScreenData.PGone ? ScreenData.PCritical : d.PartState[i]; if (st > worst) worst = st; float hp = d.PartGone[i] ? 0f : d.PartHp[i]; if (hp < minHp) minHp = hp; }
                float y = 140f - g * 13f;
                StateMark(c, 136f, y - 2.4f, 4.8f, StateText[worst]);
                Label(c, 143.5f, y, GroupName[g], 4.7f, TEXT, -1);
                int n = c.Num(Clamp(minHp, 0f, 100f), 0, false); n = c.Append(n, "%"); c.Text(198f, y, c.Nb, n, 4.7f, StateText[worst], 1);
            }
            // engines 1-4
            Label(c, 136f, 47f, "ДВИГАТЕЛИ", 4.6f, TEXT, -1);
            for (int e = 0; e < 4; e++)
            {
                float x0 = 136f + e * 15.5f; uint col = !d.EngValid[e] ? GONE : d.EngFailed[e] ? RED : d.EngDamaged[e] ? AMBER : GREEN;
                if (d.EngFailed[e] || !d.EngValid[e]) Alert(c, x0, 30f, x0 + 13f, 41f, d.EngFailed[e]); else c.Box(x0, 30f, x0 + 13f, 41f, .6f, col);
                int n = c.Num(e + 1, 0, false); c.Text(x0 + 6.5f, 35.5f, c.Nb, n, 6.6f, d.EngFailed[e] || !d.EngValid[e] ? WHITE : col, 0);
            }
            // legend
            for (int k = 0; k < 4; k++)
            {
                float x = 136f + (k % 2) * 31f, y = 19f - (k / 2) * 9f;
                StateMark(c, x, y - 2f, 4f, StateText[k]); Label(c, x + 5.5f, y, StateName[k], 4.2f, TEXT, -1);
            }
        }

        // ---------------------------------------------------------------- SYS (200 x 160)
        static void DrawSys(ScreenCanvas c, ScreenData d)
        {
            Label(c, 4f, 153f, "СИСТЕМЫ", 5.4f, INK, -1);
            // fuel
            Label(c, 4f, 140f, "ТОПЛИВО т", 4.8f, TEXT, -1);
            bool low = d.Warn[ScreenData.WFuelLow];
            { int n = c.Num(d.FuelT, 1, false); c.Text(4f, 128f, c.Nb, n, 9f, low ? AMBER : INK, -1); d.Shown[ScreenData.SFuel] = Rnd(d.FuelT, 1); }
            { int n = c.Num(Clamp(d.FuelLevel, 0f, 1f) * 100f, 0, false); n = c.Append(n, " %"); c.Text(196f, 128f, c.Nb, n, 7f, low ? AMBER : INK, 1); }
            Bar(c, 4f, 114f, 196f, 120f, Clamp(d.FuelLevel, 0f, 1f), low ? AMBER : FUEL);
            c.Fill(4f + 192f * .15f - .3f, 112.5f, 4f + 192f * .15f + .3f, 121.5f, AMBER);
            if (d.Warn[ScreenData.WFuelLeak]) { c.Box(150f, 135f, 196f, 145f, .6f, AMBER); Label(c, 173f, 140f, "ТЕЧЬ", 5.4f, AMBER, 0); }
            // hydraulics (0.5.3 approximation)
            Label(c, 4f, 102f, "ГИДРОСИСТЕМЫ кгс/см²", 4.8f, TEXT, -1);
            HydRow(c, 90f, "1", d.Hyd1); HydRow(c, 78f, "2", d.Hyd2);
            d.Shown[ScreenData.SHyd1] = Rnd(d.Hyd1); d.Shown[ScreenData.SHyd2] = Rnd(d.Hyd2);
            // sweep 20-65
            Label(c, 4f, 64f, "СТРЕЛОВИДНОСТЬ", 4.8f, TEXT, -1);
            { int n = c.Num(d.Sweep, 0, false); n = c.Append(n, "°"); c.Text(196f, 64f, c.Nb, n, 7f, d.Sweeping ? AMBER : INK, 1); d.Shown[ScreenData.SSweep] = Rnd(d.Sweep); }
            Bar(c, 4f, 50f, 196f, 56f, Clamp((d.Sweep - 20f) / 45f, 0f, 1f), d.Sweeping ? AMBER : GREEN);
            foreach (int m in SweepMarks) { float x = 4f + 192f * (m - 20f) / 45f; c.Fill(x - .3f, 48.5f, x + .3f, 57.5f, INK); }
            // gear (per leg) and brake
            Label(c, 4f, 38f, "ШАССИ", 4.8f, TEXT, -1);
            GearBox(c, 4f, "ПЕР", d.Gear, d.LegNose); GearBox(c, 44f, "ЛЕВ", d.Gear, d.LegL); GearBox(c, 84f, "ПРАВ", d.Gear, d.LegR);
            if (d.Brake) { c.Fill(150f, 8f, 196f, 28f, 0x341E00FF); c.Box(150f, 8f, 196f, 28f, .6f, AMBER); Label(c, 173f, 18f, "ТОРМОЗ", 5.6f, AMBER, 0); }
            else { c.Box(150f, 8f, 196f, 28f, .5f, DIM); Label(c, 173f, 18f, "ТОРМОЗ", 5.6f, DIM, 0); }
        }

        static readonly int[] SweepMarks = { 20, 35, 45, 65 };

        static void HydRow(ScreenCanvas c, float y, string sys, float v)
        {
            bool fail = !(v >= 100f);
            Label(c, 4f, y, sys, 6f, TEXT, -1);
            Bar(c, 12f, y - 3f, 160f, y + 3f, Clamp(v / 300f, 0f, 1f), fail ? RED : GREEN);
            c.Fill(12f + 148f / 3f - .3f, y - 4.5f, 12f + 148f / 3f + .3f, y + 4.5f, RED);
            int n = c.Num(v, 0, false); c.Text(196f, y, c.Nb, n, 7f, fail ? RED : INK, 1);
        }

        static void GearBox(ScreenCanvas c, float x, string name, int gear, bool leg)
        {
            float x1 = x + 36f;
            if (!leg) { Alert(c, x, 8f, x1, 28f); Label(c, x + 18f, 22f, name, 4.6f, WHITE, 0); Label(c, x + 18f, 13f, "НЕТ", 5.6f, WHITE, 0); return; }
            uint col = gear == 1 ? GREEN : gear == 2 ? AMBER : TEXT;
            if (gear == 1) c.Fill(x, 8f, x1, 28f, 0x001E05FF);
            c.Box(x, 8f, x1, 28f, .6f, col);
            Label(c, x + 18f, 22f, name, 4.6f, TEXT, 0);
            Label(c, x + 18f, 13f, gear == 1 ? "ВЫП" : gear == 2 ? "ПЕРЕХ" : "УБР", 5.6f, col, 0);
        }

        static void Bar(ScreenCanvas c, float x0, float y0, float x1, float y1, float f, uint col)
        {
            c.Box(x0, y0, x1, y1, .45f, LINE);
            float a = x0 + 1f, w = x1 - x0 - 2f;
            if (f > 0f) c.Fill(a, y0 + 1f, a + w * Clamp(f, 0f, 1f), y1 - 1f, col);
            for (int i = 1; i < 4; i++) c.Fill(a + w * i / 4f - .25f, y0 + .45f, a + w * i / 4f + .25f, y1 - .45f, i / 4f < f ? BG : DIM);
        }

        // ---------------------------------------------------------------- ENG (460 x 226), centre
        static void DrawEng(ScreenCanvas c, ScreenData d)
        {
            for (int e = 0; e < 4; e++)
            {
                float x0 = 10f + e * 112f, x1 = x0 + 104f;
                bool ok = d.EngValid[e];
                string st = !ok ? "ОТКЛ" : d.EngFailed[e] ? "ПОЖАР" : d.EngDamaged[e] ? "ПОВРЕЖД" : "НОРМА";
                uint col = !ok || d.EngFailed[e] ? RED : d.EngDamaged[e] ? AMBER : GREEN;
                if (!ok || d.EngFailed[e]) Alert(c, x0, 200f, x1, 220f); else c.Box(x0, 200f, x1, 220f, .7f, col);
                { int n = c.Num(e + 1, 0, false); c.Text(x0 + 4f, 210f, "ДВ", 6.4f, TEXT, -1); c.Text(x0 + 16f, 210f, c.Nb, n, 9f, INK, -1); }
                c.Text(x1 - 3f, 210f, st, 6.6f, !ok || d.EngFailed[e] ? WHITE : col, 1);
                float r = d.Rpm[e], t = d.Egt[e];
                Row(c, x0, x1, 192f, "ОБОРОТЫ %", r, 1, ok ? Clamp(r / 110f, 0f, 1f) : 0f, !ok ? TEXT : r > 105f ? AMBER : GREEN, 100f / 110f);
                uint ec = !ok ? TEXT : t >= 880f ? RED : t >= 850f ? AMBER : GREEN;      // 0.5.3 EGT: max 840 at full thrust, 900 failed
                Row(c, x0, x1, 158f, "Т ГАЗОВ °С", ok ? (t <= 0f ? float.NaN : t) : float.NaN, 0, ok && t > 300f ? Clamp((t - 300f) / 650f, 0f, 1f) : 0f, ec, (850f - 300f) / 650f);
                Row(c, x0, x1, 124f, "ДАВЛ МАСЛА %", ok ? d.OilP[e] * 100f : float.NaN, 0, ok ? d.OilP[e] : 0f, !ok ? TEXT : d.EngDamaged[e] ? AMBER : GREEN, -1f);
                Row(c, x0, x1, 90f, "Т МАСЛА %", ok ? d.OilT[e] * 100f : float.NaN, 0, ok ? d.OilT[e] : 0f, !ok ? TEXT : GREEN, -1f);
                Row(c, x0, x1, 56f, "ДАВЛ ТОПЛ %", ok ? d.FuelP[e] * 100f : float.NaN, 0, ok ? d.FuelP[e] : 0f, !ok ? TEXT : GREEN, -1f);
                d.Shown[ScreenData.SRpm + e] = ok ? Rnd(r, 1) : float.NaN; d.Shown[ScreenData.SEgt + e] = ok && t > 0f ? Rnd(t) : float.NaN;
            }
            // fuel
            c.Fill(10f, 28.5f, 450f, 29f, DIM);
            Label(c, 10f, 15f, "ТОПЛИВО", 6.4f, TEXT, -1);
            bool low = d.Warn[ScreenData.WFuelLow];
            { int n = c.Num(d.FuelKg, 0, false); n = c.Append(n, " кг"); c.Text(62f, 15f, c.Nb, n, 9f, low ? AMBER : INK, -1); d.Shown[ScreenData.SFuelKg] = Rnd(d.FuelKg); }
            Bar(c, 160f, 11f, 400f, 19f, Clamp(d.FuelLevel, 0f, 1f), low ? AMBER : FUEL);
            { int n = c.Num(Clamp(d.FuelLevel, 0f, 1f) * 100f, 0, false); n = c.Append(n, " %"); c.Text(450f, 15f, c.Nb, n, 7.5f, low ? AMBER : INK, 1); }
        }

        static void Row(ScreenCanvas c, float x0, float x1, float yt, string label, float v, int dec, float frac, uint col, float mark)
        {
            c.Text(x0 + 2f, yt - 6f, label, 5.2f, TEXT, -1);
            int n = c.Num(v, dec, false); c.Text(x1 - 2f, yt - 8f, c.Nb, n, 10f, col == TEXT ? TEXT : INK, 1);
            Bar(c, x0 + 2f, yt - 24f, x1 - 2f, yt - 17f, frac, col);
            if (mark > 0f) { float x = x0 + 2f + (x1 - x0 - 4f) * mark; c.Fill(x - .35f, yt - 25.5f, x + .35f, yt - 15.5f, AMBER); }
        }

        // ---------------------------------------------------------------- CAS (440 x 34): 2 rows x 4 slots, red first
        static void DrawCas(ScreenCanvas c, ScreenData d)
        {
            int active = 0; for (int w = 0; w < ScreenData.WCount; w++) if (d.Warn[w]) active++;
            d.CasActive = active; d.CasCount = 0;
            if (active == 0) { Label(c, 6f, 25.5f, "НОРМА", 6f, TEXT, -1); return; }
            int slot = 0;
            for (int w = 0; w < ScreenData.WCount && slot < 8; w++)
            {
                if (!d.Warn[w]) continue;
                float x0 = (slot % 4) * 110f, y1 = slot < 4 ? 34f : 17f, x1 = x0 + 110f, y0 = y1 - 17f;
                if (slot == 7 && active > 8)
                {
                    int n = c.Num(active - 7, 0, true); n = c.Append(n, " ЕЩЁ"); c.Text(x0 + 55f, y0 + 8.5f, c.Nb, n, 6.4f, AMBER, 0);
                    slot++; break;
                }
                if (ScreenData.WarnRed[w]) { Alert(c, x0 + 1.5f, y0 + 1.5f, x1 - 1.5f, y1 - 1.5f); Label(c, x0 + 55f, y0 + 8.5f, ScreenData.WarnText[w], 6.6f, WHITE, 0); }
                else { c.Box(x0 + 1.5f, y0 + 1.5f, x1 - 1.5f, y1 - 1.5f, .6f, AMBER); Label(c, x0 + 55f, y0 + 8.5f, ScreenData.WarnText[w], 6.6f, AMBER, 0); }
                d.CasShown[slot] = w; slot++;
            }
            d.CasCount = Math.Min(slot, 8);
        }
    }
}
