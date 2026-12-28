// J35ScreenPages: the J-35's owned cockpit screen pages (UFD NAV, RWD SYS; Source/Art/cockpit/SCREEN-PAGES.md), Tu-160 0.6.0 Screens
// pattern (TU160ScreenPages.cs / TU160Screens.cs, read-only): pages are drawn as quads from one generated glyph atlas onto the art's
// flat content quad. Pure C# (no Unity or game type): compiled into the plugin AND the offline logic test.
//
// Layout: a monospaced character grid. Each page is Cols x Rows cells plus an inset for the smaller J-35 display
// A cell is 6 x 9 dots of a 5 x 7 dot glyph; the dot pitch is the largest
// that fits the face with square dots (pixel aspect 1:1): the 121.86 x 84.96 mm face allows 0.866 mm dots and 6.06 mm capitals.
// Every non-blank cell is one quad of its own cell, so no two quads overlap: the page material can be an
// OPAQUE lit material (the native tac-screen keyword set, no blending; black texels = dark glass) or the unlit alpha fallback.
// Colour is in the atlas (one tile per palette colour), not in vertex colours, because the lit material ignores vertex colours.
// Values: only the game's own readings, rounded as the HUD rounds them (skill cockpit-displays.md); formatting writes into the
// grid without allocating.
using System;

namespace J35Runtime
{
    /// <summary>Native readings a page draws (filled by the Unity side once per screen tick).</summary>
    public sealed class J35ScreenData
    {
        public bool Valid;
        public float BankDeg, PitchDeg, SpeedKmh, Mach, AltM, RadarAltM, ClimbMs, HeadingDeg, G, GMax, AoaDeg;
        public float FuelKg, FuelFraction, Throttle, RpmL, RpmR;
        public bool EngValidL, EngValidR, EngFailL, EngFailR;
        public int Gear;            // 0 up, 1 down and locked, 2 in transit
        public int PartsTotal, PartsDamaged, PartsCritical, PartsGone;
        public string WorstPartKey; // part key (J35Names.KeyOf), worst state first
        public int WorstPartState;  // 0 intact, 1 damaged, 2 critical, 3 gone
    }

    /// <summary>Character grid of one page; Put* write without allocating.</summary>
    public sealed class J35ScreenGrid
    {
        public const int Cols = 22, Rows = 10;
        public const float Border = .45f;
        public readonly char[] Ch = new char[Cols * Rows];
        public readonly byte[] Col = new byte[Cols * Rows];
        readonly char[] num = new char[24];

        public void Clear() { for (int i = 0; i < Ch.Length; i++) { Ch[i] = ' '; Col[i] = 0; } }

        public int Put(int row, int col, string s, int colour)
        {
            if (s == null || row < 0 || row >= Rows) return col;
            for (int i = 0; i < s.Length && col < Cols; i++, col++) if (col >= 0) { Ch[row * Cols + col] = Upper(s[i]); Col[row * Cols + col] = (byte)colour; }
            return col;
        }

        public void PutChar(int row, int col, char c, int colour)
        {
            if (row < 0 || row >= Rows || col < 0 || col >= Cols) return;
            Ch[row * Cols + col] = c; Col[row * Cols + col] = (byte)colour;
        }

        /// <summary>Right-aligned number in [col, col + width): decimals 0-2; sign forces "+"; out of range or NaN gives dashes.</summary>
        public void PutNumber(int row, int col, int width, float value, int decimals, bool sign, int colour)
        {
            int n = 0;
            if (float.IsNaN(value) || float.IsInfinity(value) || Math.Abs(value) >= 1e7f) { for (int i = 0; i < width; i++) PutChar(row, col + i, '-', colour); return; }
            double scale = decimals == 2 ? 100 : decimals == 1 ? 10 : 1;
            long v = (long)Math.Round(Math.Abs(value) * scale, MidpointRounding.AwayFromZero);
            bool neg = value < 0 && v != 0;
            int d = 0;
            do
            {
                if (decimals > 0 && d == decimals) num[n++] = '.';
                num[n++] = (char)('0' + (int)(v % 10)); v /= 10; d++;
            } while (v > 0 || d <= decimals);
            if (neg) num[n++] = '-'; else if (sign) num[n++] = '+';
            if (n > width) { for (int i = 0; i < width; i++) PutChar(row, col + i, '*', colour); return; }
            for (int i = 0; i < width; i++) PutChar(row, col + i, ' ', colour);
            for (int i = 0; i < n; i++) PutChar(row, col + width - 1 - i, num[i], colour);
        }

        /// <summary>Segmented bar of width cells, filled to fraction (0..1).</summary>
        public void PutBar(int row, int col, int width, float fraction, int colour, int emptyColour)
        {
            if (float.IsNaN(fraction)) fraction = 0f;
            int full = (int)Math.Round(Math.Max(0f, Math.Min(1f, fraction)) * width, MidpointRounding.AwayFromZero);
            for (int i = 0; i < width; i++) PutChar(row, col + i, i < full ? J35ScreenFont.Block : J35ScreenFont.Dot, i < full ? colour : emptyColour);
        }

        public void PutRule(int row, int colour) { for (int c = 0; c < Cols; c++) PutChar(row, c, J35ScreenFont.Rule, colour); }

        static char Upper(char c) => c >= 'a' && c <= 'z' ? (char)(c - 32) : c;
    }

    public static class J35ScreenPages
    {
        public const int Nav = 0, Sys = 1;
        public static readonly string[] Names = { "NAV", "SYS" };
        // High and low phosphor levels on black. White is reserved for the
        // lubber lines, needles and keycaps. Keep peak sRGB channels <= 235.
        public const int Green = 0, White = 1, Cyan = 2, Amber = 3, Red = 4, Grey = 5;
        public static readonly byte[] PaletteR = { 37, 234, 82, 235, 235, 41, 2, 8, 30, 206 };
        public static readonly byte[] PaletteG = { 235, 235, 225, 181, 56, 178, 6, 76, 116, 102 };
        public static readonly byte[] PaletteB = { 69, 233, 110, 26, 42, 65, 4, 35, 211, 29 };
        public static int PaletteCount => PaletteR.Length;

        public static int PageOf(string name)
        {
            for (int i = 0; i < Names.Length; i++) if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>Default page of a screen id (SCREEN-PAGES: UFD takes nav, RWD takes systems).</summary>
        public static int DefaultPage(string screenId) => screenId == "RWD" ? Sys : Nav;

        public static void Draw(J35ScreenGrid g, int page, string screenId, J35ScreenData d, bool imperial = false)
        {
            g.Clear();
            if (d == null || !d.Valid) return;   // dead cockpit: blank
            if (page == Sys) DrawSys(g, screenId, d); else DrawNav(g, screenId, d, imperial);
        }

        internal static void Title(J35ScreenGrid g, string page, string screenId)
        {
            g.Put(0, 0, page, Green);
            g.Put(0, 9, "J-35", Grey);
            g.Put(0, J35ScreenGrid.Cols - (screenId == null ? 0 : screenId.Length), screenId, Green);
            g.PutRule(1, Grey);
        }

        static void DrawNav(J35ScreenGrid g, string id, J35ScreenData d, bool imperial)
        {
            Title(g, "NAV", id);
            float height = imperial ? 3.28084f : 1;
            g.Put(2, 0, "HDG", Grey); g.PutNumber(2, 4, 6, J35InstrumentMath.Wrap((float)Math.Round(d.HeadingDeg), 360f), 0, false, Green);
            g.Put(2, 12, "MACH", Grey); g.PutNumber(2, 17, 5, d.Mach, 2, false, Green);
            g.Put(3, 0, "TAS", Grey); g.PutNumber(3, 4, 6, d.SpeedKmh * (imperial ? .539957f : 1), 0, false, Green);
            g.Put(3, 11, imperial ? "KT" : "KM/H", Grey);
            g.Put(4, 0, "ALT", Grey); g.PutNumber(4, 4, 6, d.AltM * height, 0, false, Green);
            g.Put(4, 11, imperial ? "FT" : "M", Grey);
            g.Put(5, 0, "AGL", Grey); g.PutNumber(5, 4, 6, d.RadarAltM * height, 0, false, d.RadarAltM < 100f && d.Gear == 0 ? Amber : Green);
            g.Put(5, 11, imperial ? "FT" : "M", Grey);
            g.Put(3, 17, "GEAR", Grey);
            g.Put(4, 17, d.Gear == 1 ? "DOWN" : d.Gear == 2 ? "TRANS" : "UP", d.Gear == 2 ? Amber : Green);
            g.Put(6, 0, "VS", Grey); g.PutNumber(6, 3, 7, d.ClimbMs * (imperial ? 196.8504f : 1), imperial ? 0 : 1, true, Green);
            g.Put(6, 11, imperial ? "FT/M" : "M/S", Grey);
            g.Put(7, 0, "G", Grey); g.PutNumber(7, 4, 6, d.G, 1, true, d.G > 9f || d.G < -3f ? Red : Green);
            g.Put(7, 12, "MAX", Grey); g.PutNumber(7, 16, 6, d.GMax, 1, false, Green);
            g.Put(8, 0, "PIT", Grey); g.PutNumber(8, 4, 6, d.PitchDeg, 1, true, Green);
            g.Put(8, 12, "BANK", Grey); g.PutNumber(8, 16, 6, d.BankDeg, 1, true, Green);
            g.Put(9, 0, "AOA", Grey); g.PutNumber(9, 4, 6, d.AoaDeg, 1, true, Green);
            g.Put(9, 12, "DEGREES", Grey);
        }

        static void DrawSys(J35ScreenGrid g, string id, J35ScreenData d)
        {
            Title(g, "SYS", id);
            int fuelColour = d.FuelFraction < .1f ? Red : d.FuelFraction < .2f ? Amber : Green;
            g.Put(2, 0, "FUEL", Grey); g.PutNumber(2, 5, 6, d.FuelKg, 0, false, fuelColour); g.Put(2, 12, "KG", Grey);
            g.PutNumber(2, 18, 3, d.FuelFraction * 100f, 0, false, fuelColour); g.Put(2, 21, "%", Grey);
            g.PutBar(3, 0, 22, d.FuelFraction, fuelColour, Grey);
            g.Put(4, 0, "RPM L", Grey); Rpm(g, 4, 6, d.EngValidL, d.EngFailL, d.RpmL);
            g.Put(4, 12, "RPM R", Grey); Rpm(g, 4, 18, d.EngValidR, d.EngFailR, d.RpmR);
            g.PutBar(5, 0, 10, d.EngValidL && !d.EngFailL ? d.RpmL : 0f, d.EngFailL ? Red : Green, Grey);
            g.PutBar(5, 12, 10, d.EngValidR && !d.EngFailR ? d.RpmR : 0f, d.EngFailR ? Red : Green, Grey);
            g.Put(6, 0, "THR", Grey); g.PutNumber(6, 6, 3, d.Throttle * 100f, 0, false, Green); g.Put(6, 9, "%", Grey);
            g.Put(6, 12, "GEAR", Grey); g.Put(6, 17, d.Gear == 1 ? "DOWN" : d.Gear == 2 ? "TRANS" : "UP", d.Gear == 2 ? Amber : Green);
            g.Put(7, 0, "HIT", Grey); g.PutNumber(7, 4, 3, d.PartsDamaged, 0, false, d.PartsDamaged > 0 ? Amber : Green);
            g.Put(7, 8, "CRT", Grey); g.PutNumber(7, 12, 3, d.PartsCritical, 0, false, d.PartsCritical > 0 ? Red : Green);
            g.Put(7, 16, "OFF", Grey); g.PutNumber(7, 19, 3, d.PartsGone, 0, false, d.PartsGone > 0 ? Red : Green);
            // cautions: engine failure latches (the game never clears it), fuel, worst part
            int row = 8;
            if (d.EngFailL) row = Caution(g, row, "ENG L FAIL", Red);
            if (d.EngFailR) row = Caution(g, row, "ENG R FAIL", Red);
            if (d.FuelFraction < .2f) row = Caution(g, row, d.FuelFraction < .1f ? "FUEL LOW" : "BINGO", d.FuelFraction < .1f ? Red : Amber);
            if (row <= 9 && d.WorstPartKey != null && d.WorstPartState > 0)
            {
                int c = g.Put(row, 0, d.WorstPartState == 3 ? "LOST " : d.WorstPartState == 2 ? "CRIT " : "HIT ", d.WorstPartState >= 2 ? Red : Amber);
                for (int i = 0; i < d.WorstPartKey.Length && c < J35ScreenGrid.Cols; i++, c++) g.PutChar(row, c, Up(d.WorstPartKey[i] == '_' ? ' ' : d.WorstPartKey[i]), d.WorstPartState >= 2 ? Red : Amber);
                row++;
            }
        }

        static void Rpm(J35ScreenGrid g, int row, int col, bool valid, bool failed, float ratio)
        {
            if (!valid || failed) { g.Put(row, col, failed ? "FAIL" : "OFF", failed ? Red : Grey); return; }
            g.PutNumber(row, col, 3, ratio * 100f, 0, false, Green); g.Put(row, col + 3, "%", Grey);
        }

        static int Caution(J35ScreenGrid g, int row, string text, int colour)
        {
            if (row > 9) return row;
            g.Put(row, 0, text, colour);
            return row + 1;
        }

        static char Up(char c) => c >= 'a' && c <= 'z' ? (char)(c - 32) : c;
    }

    /// <summary>5 x 7 dot glyphs (columns, bit 0 = top row) for ASCII 32-95 plus Block / Rule / Dot, and the atlas built from them.</summary>
    public static class J35ScreenFont
    {
        public const char Block = '\u007f', Rule = '~', Dot = '}';
        public const int GlyphCount = 67, CellDotsX = 6, CellDotsY = 9, TexelsPerDot = 4, AtlasCols = 16, AtlasRows = 5;
        public const int CellW = CellDotsX * TexelsPerDot, CellH = CellDotsY * TexelsPerDot;
        public const int TileW = AtlasCols * CellW, TileH = AtlasRows * CellH;

        // ASCII 32..95, 5 column bytes each (classic 5 x 7 LCD font, bit 0 = top)
        static readonly byte[] Cols = {
            0x00,0x00,0x00,0x00,0x00, 0x00,0x00,0x5F,0x00,0x00, 0x00,0x07,0x00,0x07,0x00, 0x14,0x7F,0x14,0x7F,0x14,
            0x24,0x2A,0x7F,0x2A,0x12, 0x23,0x13,0x08,0x64,0x62, 0x36,0x49,0x56,0x20,0x50, 0x00,0x08,0x07,0x03,0x00,
            0x00,0x1C,0x22,0x41,0x00, 0x00,0x41,0x22,0x1C,0x00, 0x2A,0x1C,0x7F,0x1C,0x2A, 0x08,0x08,0x3E,0x08,0x08,
            0x00,0x40,0x30,0x10,0x00, 0x08,0x08,0x08,0x08,0x08, 0x00,0x00,0x60,0x60,0x00, 0x20,0x10,0x08,0x04,0x02,
            0x3E,0x41,0x41,0x41,0x3E, 0x00,0x42,0x7F,0x40,0x00, 0x72,0x49,0x49,0x49,0x46, 0x21,0x41,0x49,0x4D,0x33,
            0x18,0x14,0x12,0x7F,0x10, 0x27,0x45,0x45,0x45,0x39, 0x3C,0x4A,0x49,0x49,0x31, 0x41,0x21,0x11,0x09,0x07,
            0x36,0x49,0x49,0x49,0x36, 0x46,0x49,0x49,0x29,0x1E, 0x00,0x00,0x14,0x00,0x00, 0x00,0x40,0x34,0x00,0x00,
            0x00,0x08,0x14,0x22,0x41, 0x14,0x14,0x14,0x14,0x14, 0x00,0x41,0x22,0x14,0x08, 0x02,0x01,0x59,0x09,0x06,
            0x3E,0x41,0x5D,0x59,0x4E, 0x7C,0x12,0x11,0x12,0x7C, 0x7F,0x49,0x49,0x49,0x36, 0x3E,0x41,0x41,0x41,0x22,
            0x7F,0x41,0x41,0x41,0x3E, 0x7F,0x49,0x49,0x49,0x41, 0x7F,0x09,0x09,0x09,0x01, 0x3E,0x41,0x41,0x51,0x73,
            0x7F,0x08,0x08,0x08,0x7F, 0x00,0x41,0x7F,0x41,0x00, 0x20,0x40,0x41,0x3F,0x01, 0x7F,0x08,0x14,0x22,0x41,
            0x7F,0x40,0x40,0x40,0x40, 0x7F,0x02,0x1C,0x02,0x7F, 0x7F,0x04,0x08,0x10,0x7F, 0x3E,0x41,0x41,0x41,0x3E,
            0x7F,0x09,0x09,0x09,0x06, 0x3E,0x41,0x51,0x21,0x5E, 0x7F,0x09,0x19,0x29,0x46, 0x26,0x49,0x49,0x49,0x32,
            0x03,0x01,0x7F,0x01,0x03, 0x3F,0x40,0x40,0x40,0x3F, 0x1F,0x20,0x40,0x20,0x1F, 0x3F,0x40,0x38,0x40,0x3F,
            0x63,0x14,0x08,0x14,0x63, 0x03,0x04,0x78,0x04,0x03, 0x61,0x59,0x49,0x4D,0x43, 0x00,0x7F,0x41,0x41,0x41,
            0x02,0x04,0x08,0x10,0x20, 0x00,0x41,0x41,0x41,0x7F, 0x04,0x02,0x01,0x02,0x04, 0x40,0x40,0x40,0x40,0x40,
        };

        /// <summary>Glyph index of a character (0 = blank for anything unknown).</summary>
        public static int IndexOf(char c)
        {
            if (c == Block) return 64;
            if (c == Rule) return 65;
            if (c == Dot) return 66;
            if (c >= 'a' && c <= 'z') c = (char)(c - 32);
            return c >= ' ' && c <= '_' ? c - ' ' : 0;
        }

        /// <summary>Dot on/off of a glyph cell: x 0..5, y 0..8 (y 0 = top). The 5 x 7 glyph sits at x 0..4, y 1..7.</summary>
        public static bool DotOn(int glyph, int x, int y)
        {
            if (glyph == 64) return x < 5 && y >= 1 && y <= 7;                 // block: the full 5 x 7 glyph box
            if (glyph == 65) return y == 4;                                    // rule: full cell width, so adjacent cells join
            if (glyph == 66) return x == 2 && y == 4;                          // dot: empty bar segment
            if (glyph < 0 || glyph >= 64 || x > 4 || y < 1 || y > 7) return false;
            return ((Cols[glyph * 5 + x] >> (y - 1)) & 1) != 0;
        }

        public static int AtlasWidth => TileW;
        public static int AtlasHeight => TileH * J35ScreenPages.PaletteCount;

        // Rasterize continuous strokes through the original matrix nodes once
        // per atlas. Join diagonal neighbours only across an otherwise empty
        // corner, keeping the counters on 6, 8, 9 and uppercase letters open.
        static void Stroke(byte[] coverage, int x, int y, int dx, int dy)
        {
            int x0 = (x + 1) * TexelsPerDot, y0 = y * TexelsPerDot + TexelsPerDot / 2;
            int n = dx * dx + dy * dy;
            for (int v = Math.Max(0,y0-3); v < Math.Min(CellH,y0+3+dy*TexelsPerDot); v++)
                for (int u = Math.Max(0,x0-3+Math.Min(dx,0)*TexelsPerDot); u < Math.Min(CellW,x0+3+Math.Max(dx,0)*TexelsPerDot); u++)
                {
                    float a = u + .5f - x0, b = v + .5f - y0;
                    float t = n == 0 ? 0 : Math.Max(0,Math.Min(TexelsPerDot,(a*dx+b*dy)/n));
                    a -= t*dx; b -= t*dy;
                    int i = v*CellW+u;
                    double f = 2.83 - Math.Sqrt(a*a+b*b);
                    if (f > 0) coverage[i] = (byte)Math.Max(coverage[i],Math.Min(255,f*255));
                }
        }

        /// <summary>Bottom-up RGBA32 atlas. Each colour tile shares the same coverage map.</summary>
        public static byte[] BuildAtlas()
        {
            int w = AtlasWidth, h = AtlasHeight;
            var px = new byte[w*h*4];
            var mask = new byte[CellW*CellH];
            for (int gl=0; gl<GlyphCount; gl++)
            {
                Array.Clear(mask,0,mask.Length);
                if (gl >= 64)
                {
                    for (int y=0; y<CellH; y++) for (int x=0; x<CellW; x++)
                        if (DotOn(gl,x/TexelsPerDot,y/TexelsPerDot)) mask[y*CellW+x]=255;
                }
                else for (int y=1; y<=7; y++) for (int x=0; x<5; x++)
                {
                    if (!DotOn(gl,x,y)) continue;
                    Stroke(mask,x,y,0,0);
                    if (DotOn(gl,x+1,y)) Stroke(mask,x,y,1,0);
                    if (DotOn(gl,x,y+1)) Stroke(mask,x,y,0,1);
                    else for (int d=-1; d<=1; d+=2)
                        if (x+d>=0 && DotOn(gl,x+d,y+1) && !DotOn(gl,x+d,y)) Stroke(mask,x,y,d,1);
                }
                for (int y=0; y<CellH; y++) for (int x=0; x<CellW; x++)
                {
                    byte alpha=mask[y*CellW+x];
                    if (alpha==0) continue;
                    int u=(gl%AtlasCols)*CellW+x, v=(gl/AtlasCols)*CellH+y;
                    double light=Math.Sqrt(alpha/255.0);
                    for (int k=0; k<J35ScreenPages.PaletteCount; k++)
                    {
                        int i=((h-1-v-k*TileH)*w+u)*4;
                        px[i]=(byte)(J35ScreenPages.PaletteR[k]*light);
                        px[i+1]=(byte)(J35ScreenPages.PaletteG[k]*light);
                        px[i+2]=(byte)(J35ScreenPages.PaletteB[k]*light);
                        px[i+3]=alpha;
                    }
                }
            }
            return px;
        }

        /// <summary>UV rect of a glyph in a colour tile (half-texel inset; v up).</summary>
        public static void Uv(int glyph, int colour, out float u0, out float v0, out float u1, out float v1)
        {
            float w = AtlasWidth, h = AtlasHeight;
            int cx = glyph % AtlasCols, cy = glyph / AtlasCols;
            float xTop = cx * CellW, yTop = colour * TileH + cy * CellH;
            u0 = (xTop + .5f) / w; u1 = (xTop + CellW - .5f) / w;
            v1 = 1f - (yTop + .5f) / h; v0 = 1f - (yTop + CellH - .5f) / h;
        }
    }

    /// <summary>Grid -> quads on a face of w x h metres centred on the origin (x right, y up as the pilot reads it).</summary>
    public static class J35ScreenLayout
    {
        public const int MaxQuads = J35ScreenGrid.Cols * J35ScreenGrid.Rows, MaxVerts = MaxQuads * 4, MaxIndices = MaxQuads * 6;

        /// <summary>Dot pitch (metres) of a face: the largest square dot that fits the grid plus its border.</summary>
        public static float Pitch(float w, float h)
        {
            float cx = J35ScreenGrid.Cols + 2 * J35ScreenGrid.Border, cy = J35ScreenGrid.Rows + 2 * J35ScreenGrid.Border;
            return Math.Min(w / (cx * J35ScreenFont.CellDotsX), h / (cy * J35ScreenFont.CellDotsY));
        }

        /// <summary>Cell rect (metres, face centre origin) of grid cell (row, col).</summary>
        public static void Cell(float w, float h, int row, int col, out float x0, out float y0, out float x1, out float y1)
        {
            float p = Pitch(w, h), cw = p * J35ScreenFont.CellDotsX, ch = p * J35ScreenFont.CellDotsY;
            float left = -J35ScreenGrid.Cols * cw * .5f, top = J35ScreenGrid.Rows * ch * .5f;
            x0 = left + col * cw; x1 = x0 + cw; y1 = top - row * ch; y0 = y1 - ch;
        }

        /// <summary>Writes one quad per non-blank cell: xy positions (pairs), uv (pairs), indices (clockwise seen from the pilot, Unity
        /// front faces). Returns the quad count.</summary>
        public static int Build(J35ScreenGrid g, float w, float h, float[] xy, float[] uv, int[] idx)
        {
            int q = 0;
            for (int r = 0; r < J35ScreenGrid.Rows; r++)
                for (int c = 0; c < J35ScreenGrid.Cols; c++)
                {
                    char ch = g.Ch[r * J35ScreenGrid.Cols + c];
                    if (ch == ' ') continue;
                    int glyph = J35ScreenFont.IndexOf(ch); if (glyph == 0) continue;
                    Cell(w, h, r, c, out float x0, out float y0, out float x1, out float y1);
                    J35ScreenFont.Uv(glyph, g.Col[r * J35ScreenGrid.Cols + c] % J35ScreenPages.PaletteCount, out float u0, out float v0, out float u1, out float v1);
                    int o = q * 4;
                    xy[o * 2] = x0; xy[o * 2 + 1] = y0; uv[o * 2] = u0; uv[o * 2 + 1] = v0;            // bottom-left
                    xy[o * 2 + 2] = x0; xy[o * 2 + 3] = y1; uv[o * 2 + 2] = u0; uv[o * 2 + 3] = v1;    // top-left
                    xy[o * 2 + 4] = x1; xy[o * 2 + 5] = y1; uv[o * 2 + 4] = u1; uv[o * 2 + 5] = v1;    // top-right
                    xy[o * 2 + 6] = x1; xy[o * 2 + 7] = y0; uv[o * 2 + 6] = u1; uv[o * 2 + 7] = v0;    // bottom-right
                    int k = q * 6;
                    idx[k] = o; idx[k + 1] = o + 1; idx[k + 2] = o + 2; idx[k + 3] = o; idx[k + 4] = o + 2; idx[k + 5] = o + 3;
                    q++;
                }
            return q;
        }
    }
}
