// SU34ScreenPages: the runtime MFD pages (layout + drawing), pure C# with no UnityEngine reference (port of Tu-160 TU160ScreenPages.cs), so
// the same file compiles into SU34.Runtime.dll (drawn by SU34Screens.cs) and into the offline logic test, which draws every page.
// Units: logical millimetres, origin bottom-left, x right, y up. MFD-class pages are laid out on a 200 x 160 block centred in a canvas of
// the face's own aspect (height 160), so a 225 x 170 MFD or the 180 x 135 pedestal face draws without stretch; the CAS strip uses a
// 34-high canvas of its face's aspect. Colours: 0xRRGGBBAA sRGB. Every primitive is clipped. No allocation after construction.
// Pages (COCKPIT.md concept C, RUNTIME.md feature 11): PFD (attitude, km/h, m, heading, Mach, n, alpha, Vy; concept B), ND (heading rose,
// bearing to the nearest friendly airbase, ground speed, drift, Mach, fuel, gear), DMG (planform from the generated design hull rectangles,
// one colour per part by health, 8 groups, engines), ENG/SYS (2 engines: RPM, EGT, oil, fuel pressure; fuel, hydraulics, gear, brake),
// CAS (8 slots, red first), PED (pedestal / concept B WSO MFD R: ENG/SYS <-> DMG cycle), STBY / STBYCAS (R2a, concept B 95 x 85 LCD standby:
// attitude, km/h, m, heading; STBYCAS = the pilot variant with the CAS band at the bottom, 2 x 2 slots, red first; STBY = the WSO variant
// without). STBY pages are laid out on a 95 x 85 block (logical mm = physical mm on the design face). Pages show the game's own rounded values only; no weapon, seeker, lock
// or RWR signal exists in this file. No part name exists in this file: the planform is numbers (SU34Names.Plan*).
using System;

namespace SU34Runtime
{
    internal sealed class ScreenData
    {
        internal const int MaxEngines = 4;
        // CAS warning order (priority: red first)
        internal const int WFire = 0, WEngFail = 1, WLowAlt = 2, WGear = 3, WAoACrit = 4, WOverG = 5, WCabinDmg = 6, WHydFail = 7,
            WFuelLow = 8, WWingDmg = 9, WTailDmg = 10, WFuseDmg = 11, WFuelLeak = 12, WEngDmg = 13, WBrake = 14, WCount = 15;
        internal static readonly string[] WarnText = { "ПОЖАР", "ОТКАЗ ДВ", "ОПАСН ВЫС", "ШАССИ", "α КРИТ", "ПЕРЕГРУЗКА", "КАБИНА",
            "ОТКАЗ ГИДР", "ТОПЛИВО 15%", "ПОВР КРЫЛА", "ПОВР ХВОСТА", "ПОВР ФЮЗЕЛ", "ТЕЧЬ ТОПЛ", "ПОВРЕЖД ДВ", "ТОРМОЗ" };
        internal static readonly bool[] WarnRed = { true, true, true, true, true, false, false, false, false, false, false, false, false, false, false };
        // displayed values (what the pages drew, for the debug log)
        internal const int SSpd = 0, SAlt = 1, SHdg = 2, SPitch = 3, SRoll = 4, SVsi = 5, SMach = 6, SG = 7, SGMax = 8, SAoA = 9, SGs = 10,
            SDrift = 11, SBrg = 12, SDist = 13, SFuel = 14, SHyd1 = 15, SHyd2 = 16, SRpm = 17, SEgt = 21, SFuelKg = 25, SCount = 26;

        internal bool Valid;
        internal float SpeedKmh, Mach, AltM, ClimbMs, Heading, Pitch, Roll, G, GMax, AoA, FuelT, FuelKg, FuelLevel, GroundKmh, Drift,
            BearingRel, AirbaseKm, Hyd1, Hyd2;
        internal bool BearingValid, Brake, LegNose, LegL, LegR;
        internal int Gear;                         // 0 up and locked, 1 down and locked, 2 moving
        internal int Engines;                      // live engine count (<= MaxEngines), left to right
        internal readonly float[] Rpm = new float[MaxEngines], Egt = new float[MaxEngines], OilP = new float[MaxEngines], OilT = new float[MaxEngines], FuelP = new float[MaxEngines];
        internal readonly bool[] EngValid = new bool[MaxEngines], EngFailed = new bool[MaxEngines], EngDamaged = new bool[MaxEngines];
        internal readonly bool[] Warn = new bool[WCount];
        // damage plan: per plan item (SU34Names.PlanCount): bound to a live part, hit points, gone
        internal readonly bool[] PartBound = new bool[SU34Names.PlanCount];
        internal readonly float[] PartHp = new float[SU34Names.PlanCount];
        internal readonly bool[] PartGone = new bool[SU34Names.PlanCount];
        // pedestal page chosen by the runtime (SU34PedCycleLogic)
        internal int PedPage;
        // outputs of the last draw
        internal readonly float[] Shown = new float[SCount];
        internal readonly int[] PartState = new int[SU34Names.PlanCount];
        internal readonly int[] CasShown = new int[8]; internal int CasCount, CasActive;
    }

    internal sealed class ScreenCanvas
    {
        internal const int MaxVerts = 16000, MaxIdx = 32000;
        internal readonly float[] X = new float[MaxVerts], Y = new float[MaxVerts], U = new float[MaxVerts], V = new float[MaxVerts];
        internal readonly uint[] C = new uint[MaxVerts];
        internal readonly int[] I = new int[MaxIdx];
        internal int NV, NI; internal float W, H; internal bool Overflow;
        float k0x, k0y, k1x, k1y, OX, OY;
        readonly float[] ax = new float[24], ay = new float[24], au = new float[24], av = new float[24];
        readonly float[] bx = new float[24], by = new float[24], bu = new float[24], bv = new float[24];
        readonly char[] tb = new char[64];
        internal readonly char[] Nb = new char[32];
        static readonly short[] glyphOf;
        static readonly float SU, SV, AW, AH;

        static ScreenCanvas()
        {
            AW = SU34ScreenAtlas.Width; AH = SU34ScreenAtlas.Height;
            glyphOf = new short[0x500];
            for (int i = 0; i < glyphOf.Length; i++) glyphOf[i] = -1;
            var g = SU34ScreenAtlas.Glyphs;
            for (int i = 0; i * 8 < g.Length; i++) { int code = (int)g[i * 8]; if (code < glyphOf.Length) glyphOf[code] = (short)i; }
            SU = (SU34ScreenAtlas.SolidX + SU34ScreenAtlas.SolidSize * .5f) / AW; SV = 1f - (SU34ScreenAtlas.SolidY + SU34ScreenAtlas.SolidSize * .5f) / AH;
        }

        internal void Begin(float w, float h) { W = w; H = h; NV = 0; NI = 0; Overflow = false; OX = 0f; OY = 0f; ClipAll(); }
        /// <summary>Translates every later primitive and clip rectangle by (ox, oy) (a 200 x 160 layout centred in a wider canvas).</summary>
        internal void SetOrigin(float ox, float oy) { OX = ox; OY = oy; }
        internal void ClipAll() { k0x = 0f; k0y = 0f; k1x = W; k1y = H; }
        internal void Clip(float x0, float y0, float x1, float y1) { k0x = Math.Max(0f, x0 + OX); k0y = Math.Max(0f, y0 + OY); k1x = Math.Min(W, x1 + OX); k1y = Math.Min(H, y1 + OY); }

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
            x0 += OX; x1 += OX; y0 += OY; y1 += OY;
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
            if (OX != 0f || OY != 0f) for (int i = 0; i < n; i++) { ax[i] += OX; ay[i] += OY; }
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
            float k = em / SU34ScreenAtlas.Em, w = 0f; var g = SU34ScreenAtlas.Glyphs;
            for (int i = 0; i < n; i++) w += g[Glyph(s[i]) * 8 + 5] * k;
            return w;
        }

        internal float TextW(string s, float em) { int n = Copy(s); return TextW(tb, n, em); }

        int Copy(string s) { int n = Math.Min(s.Length, tb.Length); s.CopyTo(0, tb, 0, n); return n; }

        internal float Text(float x, float y, string s, float em, uint c, int align) { int n = Copy(s); return Text(x, y, tb, n, em, c, align); }

        internal float Text(float x, float y, char[] s, int n, float em, uint c, int align)
        {
            float k = em / SU34ScreenAtlas.Em, w = TextW(s, n, em);
            float pen = align < 0 ? x : align > 0 ? x - w : x - w * .5f, baseY = y - SU34ScreenAtlas.CapHeight * k * .5f;
            var g = SU34ScreenAtlas.Glyphs;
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
            float k = em / SU34ScreenAtlas.Em, w = TextW(s, n, em);
            float pen = -w * .5f, baseY = -SU34ScreenAtlas.CapHeight * k * .5f;
            var g = SU34ScreenAtlas.Glyphs;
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

    internal static class SU34ScreenPages
    {
        internal const int Pfd = 0, Nd = 1, Dmg = 2, EngSys = 3, Cas = 4, Ped = 5, Stby = 6, StbyCas = 7, Count = 8;
        internal static readonly string[] Names = { "pfd", "nd", "dmg", "engsys", "cas", "ped", "stby", "stbycas" };
        // FACE CLASSES (sync_check S6 reads this table; one row per page, w,h pairs): a face of w x h fits a page when its aspect is within
        // FaceTol of one of the page's design faces. MFD class: 225 x 170 (concept C MFD) and 200 x 150 (concept B LCD, 4:3; the 180 x 135
        // pedestal is the same 4:3 class); CAS strip 170 x 26; STBY class: the concept B 95 x 85 LCD standby (pilot + WSO).
        internal static readonly float[][] FaceSizes =
        {
            new[] { 225f, 170f, 200f, 150f },   // pfd
            new[] { 225f, 170f, 200f, 150f },   // nd
            new[] { 225f, 170f, 200f, 150f },   // dmg
            new[] { 225f, 170f, 200f, 150f },   // engsys
            new[] { 170f, 26f },                // cas
            new[] { 225f, 170f, 200f, 150f },   // ped
            new[] { 95f, 85f },                 // stby
            new[] { 95f, 85f },                 // stbycas
        };
        internal const float FaceTol = .03f;
        // designed face of each page (its first FaceSizes pair): the aspect used when a caller passes no face size
        internal static float DesignW(int page) => FaceSizes[page][0];
        internal static float DesignH(int page) => FaceSizes[page][1];
        // build every N-th tick (a tick is a frame, at most 60 a second): attitude 60 Hz, ND / ENG / PED / STBY / DMG / CAS 30 Hz
        internal static readonly int[] Every = { 1, 2, 2, 2, 2, 2, 2, 1 };
        internal const float MfdH = 160f, MfdW = 200f, CasH = 34f, StbyW = 95f, StbyH = 85f;

        internal static int PageOf(string name) { for (int i = 0; i < Count; i++) if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase)) return i; return -1; }
        internal static bool IsStby(int page) => page == Stby || page == StbyCas;
        /// <summary>Attitude pages (built first in a frame): PFD and the two standby pages.</summary>
        internal static bool Attitude(int page) => page == Pfd || IsStby(page);

        /// <summary>True when a face of w x h (m or mm, same unit) fits the page: the aspect within FaceTol (3 %) of a design face of that page class.</summary>
        internal static bool FaceFits(int page, float w, float h)
        {
            if (page < 0 || page >= Count || !(w > 0f) || !(h > 0f) || float.IsInfinity(w) || float.IsInfinity(h)) return false;
            float a = w / h; var f = FaceSizes[page];
            for (int k = 0; k + 1 < f.Length; k += 2) if (Math.Abs(a / (f[k] / f[k + 1]) - 1f) <= FaceTol) return true;
            return false;
        }

        // palette (sRGB, 0xRRGGBBAA)
        internal const uint BG = 0x000101FF, INK = 0x18EA30FF, TEXT = 0x08AC20FF, LINE = 0x007C14FF, DIM = 0x00540CFF, WHITE = 0xECF0ECFF, GREEN = INK,
            AMBER = 0xFF9E0AFF, RED = 0xFF2E1EFF, REDFILL = 0x3E0603FF, GONE = 0x6C746CFF, FUEL = 0xCCF60CFF, SKY = 0x002E66FF, EARTH = 0x5E2C04FF,
            SKYRIM = 0x0C76E2FF, EARTHRIM = 0xE27010FF, BLACK = 0x000000FF;
        // Phosphor green on black, as on the game's own cockpit displays. White belongs to the horizon, pointers and
        // the airframe drawing. Amber and red only appear on a fault.

        /// <summary>Draws a page for a face of faceW x faceH (any unit); the canvas is logical mm (see the file header).</summary>
        internal static void Draw(ScreenCanvas c, int page, ScreenData d, float faceW, float faceH)
        {
            float aspect = faceW > 0f && faceH > 0f ? faceW / faceH : (DesignW(page) / DesignH(page));
            if (page == Cas) c.Begin(CasH * aspect, CasH); else if (IsStby(page)) c.Begin(StbyH * aspect, StbyH); else c.Begin(MfdH * aspect, MfdH);
            if (!d.Valid) return;            // screen off (the face shows its dark glass)
            c.Fill(0f, 0f, c.W, c.H, BG);
            if (IsStby(page)) c.SetOrigin((c.W - StbyW) * .5f, 0f); else if (page != Cas) c.SetOrigin((c.W - MfdW) * .5f, 0f);
            int p = page == Ped ? (d.PedPage == SU34PedCycleLogic.Dmg ? Dmg : EngSys) : page;
            switch (p)
            {
                case Pfd: DrawPfd(c, d); break;
                case Nd: DrawNd(c, d); break;
                case Dmg: DrawDmg(c, d); break;
                case EngSys: DrawEngSys(c, d); break;
                case Cas: DrawCas(c, d); break;
                case Stby: DrawStby(c, d, false); break;
                case StbyCas: DrawStby(c, d, true); break;
            }
            c.SetOrigin(0f, 0f);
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

        // ---------------------------------------------------------------- ND (200 x 160 block)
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
                    else { int n = c.Num(a / 10, 0, false, 2); c.Text(cx + r2 * s, cy + r2 * co, c.Nb, n, 5.6f, TEXT, 0); }
                }
            }
            c.Arc(cx, cy, R + .4f, 0f, 360f, .6f, LINE, 72);
            c.Tri(cx, cy + R + .5f, cx - 2.6f, cy + R + 5f, cx + 2.6f, cy + R + 5f, WHITE);
            c.Fill(cx - 13f, 131f, cx + 13f, 145f, BLACK); c.Box(cx - 13f, 131f, cx + 13f, 145f, .6f, INK);
            { float hs = Rnd(hdg); if (hs >= 360f) hs -= 360f; int n = c.Num(hs, 0, false, 3); n = c.Append(n, "°"); c.Text(cx, 138f, c.Nb, n, 8f, INK, 0); d.Shown[ScreenData.SHdg] = hs; }
            Label(c, cx, 152.5f, "КУРС", 4.8f, TEXT, 0);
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
            c.Fill(cx - .5f, cy - 7f, cx + .5f, cy + 6f, WHITE); c.Fill(cx - 7f, cy + 1f, cx + 7f, cy + 2f, WHITE); c.Fill(cx - 3f, cy - 6.5f, cx + 3f, cy - 5.6f, WHITE);
            Field(c, 4f, 141f, "ПС км/ч", c.Num(d.GroundKmh, 0, false), INK, -1); d.Shown[ScreenData.SGs] = Rnd(d.GroundKmh);
            { int n = c.Num(d.Drift, 0, true); n = c.Append(n, "°"); Field(c, 4f, 109f, "УС", n, INK, -1); d.Shown[ScreenData.SDrift] = Rnd(d.Drift); }
            Field(c, 4f, 77f, "М", c.Num(d.Mach, 2, false), INK, -1); d.Shown[ScreenData.SMach] = Rnd(d.Mach, 2);
            Field(c, 196f, 141f, "ТОПЛ т", c.Num(d.FuelT, 1, false), d.Warn[ScreenData.WFuelLow] ? AMBER : INK, 1); d.Shown[ScreenData.SFuel] = Rnd(d.FuelT, 1);
            if (d.BearingValid && !float.IsNaN(d.AirbaseKm)) { Field(c, 196f, 109f, "АЭР км", c.Num(d.AirbaseKm, 0, false), GREEN, 1); d.Shown[ScreenData.SDist] = Rnd(d.AirbaseKm); }
            else { Field(c, 196f, 109f, "АЭР км", c.Num(float.NaN, 0, false, 3), TEXT, 1); d.Shown[ScreenData.SDist] = float.NaN; }
            c.Box(156f, 71f, 196f, 90f, .45f, d.Gear == 2 ? AMBER : DIM);
            Label(c, 193.4f, 85.6f, "ШАССИ", 4.4f, TEXT, 1);
            Label(c, 193.4f, 77f, d.Gear == 1 ? "ВЫП" : d.Gear == 2 ? "ПЕРЕХ" : "УБР", 6.6f, d.Gear == 1 ? GREEN : d.Gear == 2 ? AMBER : INK, 1);
        }

        static void Field(ScreenCanvas c, float x, float y, string label, int n, uint col, int align)
        {
            float inset = align < 0 ? 2.6f : -2.6f; c.Box(align < 0 ? x : x - 40f, y - 6f, align < 0 ? x + 40f : x, y + 13f, .45f, DIM);
            c.Text(x + inset, y, c.Nb, n, 7.2f, col, align);
            c.Text(x + inset, y + 8.6f, label, 4.4f, TEXT, align);
        }

        // ---------------------------------------------------------------- DMG (200 x 160 block): design planform + 8 groups + engines
        static readonly string[] GroupName = { "КРЫЛО Л", "КРЫЛО П", "ФЮЗЕЛЯЖ", "ХВОСТ", "КАБИНА", "ДВИГ Л", "ДВИГ П", "НОС" };
        internal const int GroupCount = 8;
        static readonly uint[] StateFill = { 0x00260AFF, 0x7A4600FF, 0x8A1408FF, 0x0A0C0AFF };
        static readonly uint[] StateText = { GREEN, AMBER, RED, GONE };
        static readonly string[] StateName = { "НОРМА", "ПОВР", "КРИТ", "НЕТ" };
        // planform fit: root-frame x (right) -> screen x, z (forward) -> screen y, into x 2..132, y 2..148
        static readonly float PlanS = Math.Min(130f / Math.Max(1e-3f, SU34Planform.MaxX - SU34Planform.MinX), 146f / Math.Max(1e-3f, SU34Planform.MaxZ - SU34Planform.MinZ));
        static readonly float PlanCx = (SU34Planform.MinX + SU34Planform.MaxX) * .5f, PlanCz = (SU34Planform.MinZ + SU34Planform.MaxZ) * .5f;

        static void DrawDmg(ScreenCanvas c, ScreenData d)
        {
            Label(c, 4f, 153f, "ПОВРЕЖДЕНИЯ", 5.4f, INK, -1);
            int np = SU34Names.PlanCount;
            for (int i = 0; i < np; i++) d.PartState[i] = d.PartBound[i] ? SU34PlanLogic.StateOf(d.PartHp[i], d.PartGone[i]) : SU34PlanLogic.PGone;
            // Outlines cut from the aircraft itself. Sound parts first, so a hit part always shows its whole edge.
            var f = SU34Planform.Faces;
            for (int k = 0; k + 6 < f.Length; k += 7)
            {
                int i = (int)f[k]; if (i < 0 || i >= np) continue;
                c.Tri(67f + (f[k + 1] - PlanCx) * PlanS, 75f + (f[k + 2] - PlanCz) * PlanS, 67f + (f[k + 3] - PlanCx) * PlanS, 75f + (f[k + 4] - PlanCz) * PlanS,
                    67f + (f[k + 5] - PlanCx) * PlanS, 75f + (f[k + 6] - PlanCz) * PlanS, d.PartBound[i] ? StateFill[d.PartState[i]] : 0x0A0C0AFF);
            }
            f = SU34Planform.Edges;
            for (int pass = 0; pass < 2; pass++)
                for (int k = 0; k + 4 < f.Length; k += 5)
                {
                    int i = (int)f[k]; if (i < 0 || i >= np) continue;
                    int st = d.PartBound[i] ? d.PartState[i] : SU34PlanLogic.PGone;
                    if ((st == SU34PlanLogic.PIntact) != (pass == 0)) continue;
                    c.Line(67f + (f[k + 1] - PlanCx) * PlanS, 75f + (f[k + 2] - PlanCz) * PlanS, 67f + (f[k + 3] - PlanCx) * PlanS, 75f + (f[k + 4] - PlanCz) * PlanS, pass == 0 ? .4f : .6f, pass == 0 ? TEXT : StateText[st]);
                }
            var grp = SU34Names.PlanGroup;
            for (int g = 0; g < GroupCount; g++)
            {
                int worst = 0; float minHp = 100f; bool any = false;
                for (int i = 0; i < np; i++)
                {
                    if (grp[i] != g || !d.PartBound[i]) continue;
                    any = true;
                    int st = d.PartState[i] == SU34PlanLogic.PGone ? SU34PlanLogic.PCritical : d.PartState[i];
                    if (st > worst) worst = st;
                    float hp = d.PartGone[i] ? 0f : d.PartHp[i]; if (hp < minHp) minHp = hp;
                }
                float y = 143f - g * 12f;
                StateMark(c, 136f, y - 2.4f, 4.8f, any ? StateText[worst] : DIM);
                Label(c, 143.5f, y, GroupName[g], 4.7f, TEXT, -1);
                int n = c.Num(any ? Clamp(minHp, 0f, 100f) : float.NaN, 0, false); n = c.Append(n, "%"); c.Text(198f, y, c.Nb, n, 4.7f, any ? StateText[worst] : TEXT, 1);
            }
            Label(c, 136f, 47f, "ДВИГАТЕЛИ", 4.6f, TEXT, -1);
            int ne = Math.Max(1, Math.Min(d.Engines, ScreenData.MaxEngines));
            float ew = (62f - 2f * (ne - 1)) / ne;
            for (int e = 0; e < ne; e++)
            {
                float x0 = 136f + e * (ew + 2f); bool valid = e < d.Engines && d.EngValid[e];
                uint col = !valid ? GONE : d.EngFailed[e] ? RED : d.EngDamaged[e] ? AMBER : GREEN;
                if (!valid || d.EngFailed[e]) Alert(c, x0, 30f, x0 + ew, 41f, valid); else c.Box(x0, 30f, x0 + ew, 41f, .6f, col);
                int n = c.Num(e + 1, 0, false); c.Text(x0 + ew * .5f, 35.5f, c.Nb, n, 6.6f, !valid || d.EngFailed[e] ? WHITE : col, 0);
            }
            for (int k = 0; k < 4; k++)
            {
                float x = 136f + (k % 2) * 31f, y = 19f - (k / 2) * 9f;
                StateMark(c, x, y - 2f, 4f, StateText[k]); Label(c, x + 5.5f, y, StateName[k], 4.2f, TEXT, -1);
            }
        }

        // ---------------------------------------------------------------- ENG / SYS (200 x 160 block): 2 engines + fuel, hydraulics, gear, brake
        static void DrawEngSys(ScreenCanvas c, ScreenData d)
        {
            Label(c, 4f, 153f, "ДВИГ / СИСТ", 5.4f, INK, -1);
            int ne = Math.Max(1, Math.Min(d.Engines, 2));
            for (int e = 0; e < ne; e++)
            {
                float x0 = 4f + e * 64f, x1 = x0 + 60f;
                bool ok = e < d.Engines && d.EngValid[e];
                string st = !ok ? "ОТКЛ" : d.EngFailed[e] ? "ПОЖАР" : d.EngDamaged[e] ? "ПОВР" : "НОРМА";
                uint col = !ok || d.EngFailed[e] ? RED : d.EngDamaged[e] ? AMBER : GREEN;
                if (!ok || d.EngFailed[e]) Alert(c, x0, 132f, x1, 146f); else c.Box(x0, 132f, x1, 146f, .6f, col);
                { int n = c.Num(e + 1, 0, false); c.Text(x0 + 2.5f, 139f, "ДВ", 5f, TEXT, -1); c.Text(x0 + 11f, 139f, c.Nb, n, 7f, INK, -1); }
                c.Text(x1 - 2f, 139f, st, 5f, !ok || d.EngFailed[e] ? WHITE : col, 1);
                float r = e < d.Engines ? d.Rpm[e] : float.NaN, t = e < d.Engines ? d.Egt[e] : float.NaN;
                Row(c, x0, x1, 128f, "ОБОРОТЫ %", r, 1, ok ? Clamp(r / 110f, 0f, 1f) : 0f, !ok ? TEXT : r > 105f ? AMBER : GREEN, 100f / 110f);
                uint ec = !ok ? TEXT : t >= 880f ? RED : t >= 850f ? AMBER : GREEN;
                Row(c, x0, x1, 104f, "Т ГАЗОВ °С", ok ? (t <= 0f ? float.NaN : t) : float.NaN, 0, ok && t > 300f ? Clamp((t - 300f) / 650f, 0f, 1f) : 0f, ec, (850f - 300f) / 650f);
                Row(c, x0, x1, 80f, "ДАВЛ МАСЛА %", ok ? d.OilP[e] * 100f : float.NaN, 0, ok ? d.OilP[e] : 0f, !ok ? TEXT : d.EngDamaged[e] ? AMBER : GREEN, -1f);
                Row(c, x0, x1, 56f, "ДАВЛ ТОПЛ %", ok ? d.FuelP[e] * 100f : float.NaN, 0, ok ? d.FuelP[e] : 0f, !ok ? TEXT : GREEN, -1f);
                d.Shown[ScreenData.SRpm + e] = ok ? Rnd(r, 1) : float.NaN; d.Shown[ScreenData.SEgt + e] = ok && t > 0f ? Rnd(t) : float.NaN;
            }
            // fuel (right column)
            bool low = d.Warn[ScreenData.WFuelLow];
            Label(c, 134f, 146f, "ТОПЛИВО кг", 4.6f, TEXT, -1);
            { int n = c.Num(d.FuelKg, 0, false); c.Text(134f, 134f, c.Nb, n, 8.5f, low ? AMBER : INK, -1); d.Shown[ScreenData.SFuelKg] = Rnd(d.FuelKg); d.Shown[ScreenData.SFuel] = Rnd(d.FuelT, 1); }
            { int n = c.Num(Clamp(d.FuelLevel, 0f, 1f) * 100f, 0, false); n = c.Append(n, "%"); c.Text(196f, 134f, c.Nb, n, 6f, low ? AMBER : INK, 1); }
            Bar(c, 134f, 121f, 196f, 127f, Clamp(d.FuelLevel, 0f, 1f), low ? AMBER : FUEL);
            c.Fill(134f + 62f * .15f - .3f, 119.5f, 134f + 62f * .15f + .3f, 128.5f, AMBER);
            if (d.Warn[ScreenData.WFuelLeak]) { c.Box(134f, 106f, 196f, 115f, .6f, AMBER); Label(c, 165f, 110.5f, "ТЕЧЬ", 5.4f, AMBER, 0); }
            // hydraulics (game approximation)
            Label(c, 134f, 98f, "ГИДР кгс/см²", 4.6f, TEXT, -1);
            HydRow(c, 87f, "1", d.Hyd1); HydRow(c, 75f, "2", d.Hyd2);
            d.Shown[ScreenData.SHyd1] = Rnd(d.Hyd1); d.Shown[ScreenData.SHyd2] = Rnd(d.Hyd2);
            // brake
            if (d.Brake) { c.Fill(134f, 38f, 196f, 52f, 0x341E00FF); c.Box(134f, 38f, 196f, 52f, .6f, AMBER); Label(c, 165f, 45f, "ТОРМОЗ", 5.4f, AMBER, 0); }
            else { c.Box(134f, 38f, 196f, 52f, .5f, DIM); Label(c, 165f, 45f, "ТОРМОЗ", 5.4f, DIM, 0); }
            // gear (per leg)
            Label(c, 4f, 31.4f, "ШАССИ", 4.6f, TEXT, -1);
            GearBox(c, 4f, "ПЕР", d.Gear, d.LegNose); GearBox(c, 44f, "ЛЕВ", d.Gear, d.LegL); GearBox(c, 84f, "ПРАВ", d.Gear, d.LegR);
        }

        static void HydRow(ScreenCanvas c, float y, string sys, float v)
        {
            bool fail = !(v >= 100f);
            Label(c, 134f, y, sys, 5.4f, TEXT, -1);
            Bar(c, 140f, y - 2.5f, 178f, y + 2.5f, Clamp(v / 300f, 0f, 1f), fail ? RED : GREEN);
            c.Fill(140f + 38f / 3f - .3f, y - 4f, 140f + 38f / 3f + .3f, y + 4f, RED);
            int n = c.Num(v, 0, false); c.Text(196f, y, c.Nb, n, 5.6f, fail ? RED : INK, 1);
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

        static void Row(ScreenCanvas c, float x0, float x1, float yt, string label, float v, int dec, float frac, uint col, float mark)
        {
            c.Text(x0 + 2f, yt - 4f, label, 4.4f, TEXT, -1);
            int n = c.Num(v, dec, false); c.Text(x1 - 2f, yt - 11f, c.Nb, n, 7.5f, col == TEXT ? TEXT : INK, 1);
            Bar(c, x0 + 2f, yt - 21f, x1 - 2f, yt - 16f, frac, col);
            if (mark > 0f) { float x = x0 + 2f + (x1 - x0 - 4f) * mark; c.Fill(x - .35f, yt - 22.5f, x + .35f, yt - 14.5f, AMBER); }
        }

        // ---------------------------------------------------------------- STBY (95 x 85 LCD standby, concept B; R2a)
        // Logical mm = physical mm on the 95 x 85 design face. Values (km/h, m, heading) at em <= 8 (caps 5.7 mm; shrunk to fit their box),
        // attitude +-20 deg in the window, 10-deg ladder labels. stbycas (pilot): CAS band y 0..20 (2 rows x 2 slots, red first, "+N" in the
        // last slot when more than 4 are active); stby (WSO): no band, the heading strip at the bottom edge.
        internal const float StbyCasTop = 20f, StbyValueEm = 8f;

        static float FitEm(ScreenCanvas c, char[] s, int n, float em, float room) { float w = c.TextW(s, n, em); return w > room && w > 0f ? em * room / w : em; }
        static float FitEm(ScreenCanvas c, string s, float em, float room) { float w = c.TextW(s, em); return w > room && w > 0f ? em * room / w : em; }

        static void DrawStby(ScreenCanvas c, ScreenData d, bool cas)
        {
            float yb = 0f;
            if (cas)
            {
                StbyCasBand(c, d, 0f, StbyCasTop);
                c.Fill(1f, StbyCasTop + .2f, StbyW - 1f, StbyCasTop + .7f, DIM);
                yb = StbyCasTop + 1f;
            }
            float h0 = yb + 1f, h1 = yb + 11f;
            StbyHeading(c, d, 1f, h0, StbyW - 1f, h1);
            float y0 = h1 + 1.5f, y1 = StbyH - 1f, ty1 = y1 - 7f;
            float ax0 = 24f, ax1 = StbyW - 24f, acy = (y0 + y1) * .5f;
            StbyAttitude(c, d, ax0, y0, ax1, y1);
            // airspeed (km/h) left, altitude (m) right: compact tapes with the value box level with the aircraft symbol
            StbyTape(c, 1f, ax0 - 1.5f, y0, ty1, acy, d.SpeedKmh, .32f, 10, 50, 0f, true);
            d.Shown[ScreenData.SSpd] = Rnd(d.SpeedKmh);
            Label(c, (1f + ax0 - 1.5f) * .5f, y1 - 3f, "км/ч", 4.2f, TEXT, 0);
            StbyTape(c, ax1 + 1.5f, StbyW - 1f, y0, ty1, acy, d.AltM, .05f, 50, 200, -10000f, false);
            d.Shown[ScreenData.SAlt] = Rnd(d.AltM);
            Label(c, (ax1 + 1.5f + StbyW - 1f) * .5f, y1 - 3f, "м", 4.2f, TEXT, 0);
        }

        static void StbyAttitude(ScreenCanvas c, ScreenData d, float x0, float y0, float x1, float y1)
        {
            float cx = (x0 + x1) * .5f, cy = (y0 + y1) * .5f, hw = (x1 - x0) * .5f, hh = (y1 - y0) * .5f;
            float pitch = Clamp(d.Pitch, -90f, 90f), roll = d.Roll, rr = roll * (float)Math.PI / 180f, R = Math.Min(hw, hh) - 1.6f;
            c.Clip(x0, y0, x1, y1);
            Ball(c, cx, cy - .9f, R, R / 20f, d.Pitch, (float)Math.Cos(rr), (float)Math.Sin(rr), R / 46f);
            c.ClipAll();
            d.Shown[ScreenData.SPitch] = Rnd(pitch, 1); d.Shown[ScreenData.SRoll] = Rnd(roll, 1);
        }

        static void StbyTape(ScreenCanvas c, float x0, float x1, float y0, float y1, float cy, float v, float k, int minor, int major, float floor, bool ticksRight)
        {
            float edge = ticksRight ? x1 : x0; c.Fill(edge - .25f, y0, edge + .25f, y1, LINE);
            c.Clip(x0, y0, x1, y1);
            if (Math.Abs(v) < 1e6f)
            {
                float half = Math.Max(cy - y0, y1 - cy) / k + major;
                long a = (long)Math.Floor((v - half) / minor) * minor;
                for (long t = a; t <= v + half; t += minor)
                {
                    if (t < floor) continue;
                    float y = cy + (t - v) * k; bool big = t % major == 0; float l = big ? 2.6f : 1.5f;
                    if (ticksRight) c.Fill(x1 - l, y - .25f, x1, y + .25f, big ? INK : LINE); else c.Fill(x0, y - .25f, x0 + l, y + .25f, big ? INK : LINE);
                    if (big && Math.Abs(y - cy) > 7f && y > y0 + 2f && y < y1 - 2f) { int n = c.Num(t, 0, false); if (ticksRight) c.Text(x1 - 3.4f, y, c.Nb, n, 3.6f, TEXT, 1); else c.Text(x0 + 3.4f, y, c.Nb, n, 3.6f, TEXT, -1); }
                }
            }
            c.ClipAll();
            // value box (full tape width): the value at StbyValueEm, shrunk to fit
            c.Fill(x0, cy - 5f, x1, cy + 5f, BLACK); c.Box(x0, cy - 5f, x1, cy + 5f, .45f, INK);
            int m = c.Num(v, 0, false);
            float em = FitEm(c, c.Nb, m, StbyValueEm, x1 - x0 - 3.6f);
            c.Text(x1 - 1.6f, cy, c.Nb, m, em, INK, 1);
        }

        static void StbyHeading(ScreenCanvas c, ScreenData d, float x0, float y0, float x1, float y1)
        {
            float cx = (x0 + x1) * .5f, kx = .9f, hdg = Repeat(d.Heading, 360f);
            c.Fill(x0, y1 - .5f, x1, y1, LINE);
            c.Clip(x0, y0, x1, y1);
            if (Math.Abs(hdg) < 1e6f)
            {
                float span = (x1 - x0) * .5f / kx + 10f;
                int h0 = (int)Math.Floor((hdg - span) / 5f) * 5;
                for (int v = h0; v <= hdg + span; v += 5)
                {
                    float x = cx + (v - hdg) * kx; bool ten = v % 10 == 0;
                    c.Fill(x - .25f, ten ? y1 - 2.6f : y1 - 1.5f, x + .25f, y1, ten ? INK : LINE);
                    int dv = (int)Repeat(v, 360f);
                    if (dv % 30 != 0 || Math.Abs(x - cx) < 12f) continue;
                    if (dv % 90 == 0) Label(c, x, y0 + (y1 - y0) * .4f, dv == 0 ? "С" : dv == 90 ? "В" : dv == 180 ? "Ю" : "З", 4.2f, WHITE, 0);
                    else { int n = c.Num(dv / 10, 0, false); c.Text(x, y0 + (y1 - y0) * .4f, c.Nb, n, 3.8f, TEXT, 0); }
                }
            }
            c.ClipAll();
            c.Fill(cx - 8f, y0 + .4f, cx + 8f, y1 - .4f, BLACK); c.Box(cx - 8f, y0 + .4f, cx + 8f, y1 - .4f, .45f, INK);
            float hs = Rnd(hdg); if (hs >= 360f) hs -= 360f;
            int k = c.Num(hs, 0, false, 3);
            c.Text(cx, (y0 + y1) * .5f, c.Nb, k, FitEm(c, c.Nb, k, 7f, 14f), INK, 0);
            d.Shown[ScreenData.SHdg] = hs;
        }

        // CAS band of the pilot standby (2 rows x 2 slots, red first; the 4th slot shows "+N ЕЩЁ" when more than 4 are active)
        static void StbyCasBand(ScreenCanvas c, ScreenData d, float y0, float y1)
        {
            int active = 0; for (int w = 0; w < ScreenData.WCount; w++) if (d.Warn[w]) active++;
            d.CasActive = active; d.CasCount = 0;
            if (active == 0) { Label(c, StbyW * .5f, (y0 + y1) * .5f, "НОРМА", 5f, TEXT, 0); return; }
            float sw = StbyW * .5f, rh = (y1 - y0) * .5f; int slot = 0;
            for (int w = 0; w < ScreenData.WCount && slot < 4; w++)
            {
                if (!d.Warn[w]) continue;
                float sx0 = (slot % 2) * sw, sy1 = slot < 2 ? y1 : y1 - rh, sx1 = sx0 + sw, sy0 = sy1 - rh, mx = sx0 + sw * .5f, my = sy0 + rh * .5f;
                if (slot == 3 && active > 4)
                {
                    int n = c.Num(active - 3, 0, true); n = c.Append(n, " ЕЩЁ"); c.Text(mx, my, c.Nb, n, FitEm(c, c.Nb, n, 5f, sw - 4f), AMBER, 0);
                    slot++; break;
                }
                string t = ScreenData.WarnText[w]; float em = FitEm(c, t, 5f, sw - 4f);
                if (ScreenData.WarnRed[w]) { Alert(c, sx0 + .8f, sy0 + .8f, sx1 - .8f, sy1 - .8f); Label(c, mx, my, t, em, WHITE, 0); }
                else { c.Box(sx0 + .8f, sy0 + .8f, sx1 - .8f, sy1 - .8f, .45f, AMBER); Label(c, mx, my, t, em, AMBER, 0); }
                d.CasShown[slot] = w; slot++;
            }
            d.CasCount = slot;
        }

        // ---------------------------------------------------------------- CAS (34-high strip): 2 rows x 4 slots, red first
        static void DrawCas(ScreenCanvas c, ScreenData d)
        {
            int active = 0; for (int w = 0; w < ScreenData.WCount; w++) if (d.Warn[w]) active++;
            d.CasActive = active; d.CasCount = 0;
            if (active == 0) { Label(c, 6f, 25.5f, "НОРМА", 6f, TEXT, -1); return; }
            float sw = c.W / 4f; int slot = 0;
            for (int w = 0; w < ScreenData.WCount && slot < 8; w++)
            {
                if (!d.Warn[w]) continue;
                float x0 = (slot % 4) * sw, y1 = slot < 4 ? 34f : 17f, x1 = x0 + sw, y0 = y1 - 17f;
                if (slot == 7 && active > 8)
                {
                    int n = c.Num(active - 7, 0, true); n = c.Append(n, " ЕЩЁ"); c.Text(x0 + sw * .5f, y0 + 8.5f, c.Nb, n, 5.4f, AMBER, 0);
                    slot++; break;
                }
                if (ScreenData.WarnRed[w]) { Alert(c, x0 + 1.2f, y0 + 1.2f, x1 - 1.2f, y1 - 1.2f); Label(c, x0 + sw * .5f, y0 + 8.5f, ScreenData.WarnText[w], 5.4f, WHITE, 0); }
                else { c.Box(x0 + 1.2f, y0 + 1.2f, x1 - 1.2f, y1 - 1.2f, .6f, AMBER); Label(c, x0 + sw * .5f, y0 + 8.5f, ScreenData.WarnText[w], 5.4f, AMBER, 0); }
                d.CasShown[slot] = w; slot++;
            }
            d.CasCount = Math.Min(slot, 8);
        }
    }
}
