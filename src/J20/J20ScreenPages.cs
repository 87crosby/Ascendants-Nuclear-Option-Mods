// Page data, caution priority and rounded state key for the 10 Hz instrument tick.
// J20GlassDisplay draws the live faces. The original readable grid, font and
// layout remain pure formatting and compatibility tests, not the rendered UI.
using System;

namespace J20Runtime
{
    /// <summary>Native readings a page draws (filled by the Unity side once per screen tick).</summary>
    public sealed class J20ScreenData
    {
        public bool Valid, Imperial;
        public float BankDeg, PitchDeg, SpeedKmh, Mach, AltM, RadarAltM, ClimbMs, HeadingDeg, G, GMax, AoaDeg;
        public float FuelKg, FuelFraction, Throttle, RpmL, RpmR;
        public bool EngValidL, EngValidR, EngFailL, EngFailR;
        public int Gear;            // 0 up, 1 down and locked, 2 in transit, 3 unknown
        public int PartsTotal, PartsDamaged, PartsCritical, PartsGone;
        public string WorstPartKey; // part key (J20Names.KeyOf), worst state first
        public int WorstPartState;  // 0 intact, 1 damaged, 2 critical, 3 gone
    }

    /// <summary>Character grid of one page; Put* write without allocating.</summary>
    public sealed class J20ScreenGrid
    {
        public const int Cols = 24, Rows = 10, Border = 1;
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
            for (int i = 0; i < width; i++) PutChar(row, col + i, i < full ? J20ScreenFont.Block : J20ScreenFont.Dot, i < full ? colour : emptyColour);
        }

        public void PutRule(int row, int colour) { for (int c = 0; c < Cols; c++) PutChar(row, c, J20ScreenFont.Rule, colour); }

        static char Upper(char c) => c >= 'a' && c <= 'z' ? (char)(c - 32) : c;
    }

    public static class J20ScreenPages
    {
        public const int Nav = 0, Sys = 1;
        public static readonly string[] Names = { "NAV", "SYS" };
        // palette (sRGB, <= 0.92 of full scale: cockpit-displays.md, bloom at dusk): 0 green, 1 white, 2 cyan, 3 amber, 4 red, 5 grey
        public const int Green = 0, White = 1, Cyan = 2, Amber = 3, Red = 4, Grey = 5;
        public static readonly byte[] PaletteR = { 60, 232, 60, 235, 235, 120 };
        public static readonly byte[] PaletteG = { 232, 232, 210, 175, 60, 132 };
        public static readonly byte[] PaletteB = { 110, 232, 235, 40, 50, 138 };
        public static int PaletteCount => PaletteR.Length;

        public static int PageOf(string name)
        {
            for (int i = 0; i < Names.Length; i++) if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>Default page of a screen id (SCREEN-PAGES: UFD takes nav, RWD takes systems).</summary>
        public static int DefaultPage(string screenId) => screenId == "RWD" ? Sys : Nav;

        public static void Draw(J20ScreenGrid g, int page, string screenId, J20ScreenData d)
        {
            g.Clear();
            if (d == null || !d.Valid) return;   // dead cockpit: blank
            if (page == Sys) DrawSys(g, screenId, d); else DrawNav(g, screenId, d);
        }

        static void Title(J20ScreenGrid g, string page, string screenId)
        {
            g.Put(0, 0, page, Green);
            g.Put(0, 10, "J-20", White);
            g.Put(0, J20ScreenGrid.Cols - (screenId == null ? 0 : screenId.Length), screenId, Grey);
            g.PutRule(1, Grey);
        }

        static void DrawNav(J20ScreenGrid g, string id, J20ScreenData d)
        {
            Title(g, "NAV", id);
            g.Put(2, 0, "HDG", Grey); g.PutNumber(2, 4, 3, J20InstrumentMath.Wrap((float)Math.Round(d.HeadingDeg), 360f), 0, false, White);
            g.Put(2, 13, "M", Grey); g.PutNumber(2, 15, 4, d.Mach, 2, false, White);
            g.Put(3, 0, "IAS", Grey); g.PutNumber(3, 4, 5, d.SpeedKmh, 0, false, White); g.Put(3, 10, "KM/H", Grey);
            g.Put(4, 0, "ALT", Grey); g.PutNumber(4, 4, 5, d.AltM, 0, false, White); g.Put(4, 10, "M", Grey);
            g.Put(4, 13, "R", Grey); g.PutNumber(4, 15, 5, d.RadarAltM, 0, false, d.RadarAltM < 100f ? Amber : Cyan); g.Put(4, 21, "M", Grey);
            g.Put(5, 0, "VS", Grey); g.PutNumber(5, 4, 5, d.ClimbMs, 1, true, White); g.Put(5, 10, "M/S", Grey);
            g.Put(6, 0, "G", Grey); g.PutNumber(6, 4, 5, d.G, 1, true, d.G > 9f || d.G < -3f ? Red : White);
            g.Put(6, 13, "MAX", Grey); g.PutNumber(6, 17, 4, d.GMax, 1, false, Cyan);
            g.Put(7, 0, "AOA", Grey); g.PutNumber(7, 4, 5, d.AoaDeg, 1, true, White);
            g.Put(8, 0, "PIT", Grey); g.PutNumber(8, 4, 6, d.PitchDeg, 1, true, White);
            g.Put(8, 12, "BANK", Grey); g.PutNumber(8, 17, 6, d.BankDeg, 1, true, Cyan);
            g.Put(9, 0, "GEAR", Grey); g.Put(9, 5, d.Gear == 1 ? "DOWN" : d.Gear == 2 ? "TRANS" : "UP", d.Gear == 2 ? Amber : d.Gear == 1 ? Green : White);
        }

        static void DrawSys(J20ScreenGrid g, string id, J20ScreenData d)
        {
            Title(g, "SYS", id);
            int fuelColour = d.FuelFraction < .1f ? Red : d.FuelFraction < .2f ? Amber : Green;
            g.Put(2, 0, "FUEL", Grey); g.PutNumber(2, 5, 6, d.FuelKg, 0, false, White); g.Put(2, 12, "KG", Grey);
            g.PutNumber(2, 17, 3, d.FuelFraction * 100f, 0, false, fuelColour); g.Put(2, 20, "%", Grey);
            g.PutChar(3, 0, '[', Grey); g.PutBar(3, 1, 22, d.FuelFraction, fuelColour, Grey); g.PutChar(3, 23, ']', Grey);
            g.Put(4, 0, "ENG L", Grey); Rpm(g, 4, 6, d.EngValidL, d.EngFailL, d.RpmL);
            g.Put(4, 12, "R", Grey); Rpm(g, 4, 14, d.EngValidR, d.EngFailR, d.RpmR);
            g.PutBar(5, 0, 10, d.EngValidL && !d.EngFailL ? d.RpmL : 0f, d.EngFailL ? Red : Green, Grey);
            g.PutBar(5, 12, 10, d.EngValidR && !d.EngFailR ? d.RpmR : 0f, d.EngFailR ? Red : Green, Grey);
            g.Put(6, 0, "THR", Grey); g.PutNumber(6, 4, 3, d.Throttle * 100f, 0, false, White); g.Put(6, 7, "%", Grey);
            g.Put(6, 12, "GEAR", Grey); g.Put(6, 17, d.Gear == 1 ? "DOWN" : d.Gear == 2 ? "TRANS" : "UP", d.Gear == 2 ? Amber : d.Gear == 1 ? Green : White);
            g.Put(7, 0, "DMG", Grey);
            g.PutNumber(7, 4, 2, d.PartsDamaged, 0, false, d.PartsDamaged > 0 ? Amber : Green); g.Put(7, 7, "HIT", Grey);
            g.PutNumber(7, 11, 2, d.PartsCritical, 0, false, d.PartsCritical > 0 ? Red : Green); g.Put(7, 14, "CRT", Grey);
            g.PutNumber(7, 18, 2, d.PartsGone, 0, false, d.PartsGone > 0 ? Red : Green); g.Put(7, 21, "OFF", Grey);
            // cautions: engine failure latches (the game never clears it), fuel, worst part
            int row = 8;
            if (d.EngFailL) row = Caution(g, row, "ENG L FAIL", Red);
            if (d.EngFailR) row = Caution(g, row, "ENG R FAIL", Red);
            if (d.FuelFraction < .2f) row = Caution(g, row, d.FuelFraction < .1f ? "FUEL LOW" : "BINGO", d.FuelFraction < .1f ? Red : Amber);
            if (row <= 9 && d.WorstPartKey != null && d.WorstPartState > 0)
            {
                int c = g.Put(row, 0, d.WorstPartState == 3 ? "LOST " : d.WorstPartState == 2 ? "CRIT " : "HIT ", d.WorstPartState >= 2 ? Red : Amber);
                for (int i = 0; i < d.WorstPartKey.Length && c < J20ScreenGrid.Cols; i++, c++) g.PutChar(row, c, Up(d.WorstPartKey[i] == '_' ? ' ' : d.WorstPartKey[i]), d.WorstPartState >= 2 ? Red : Amber);
                row++;
            }
        }

        static void Rpm(J20ScreenGrid g, int row, int col, bool valid, bool failed, float ratio)
        {
            if (!valid || failed) { g.Put(row, col, failed ? "FAIL" : "OFF", failed ? Red : Grey); return; }
            g.PutNumber(row, col, 3, ratio * 100f, 0, false, White); g.Put(row, col + 3, "%", Grey);
        }

        static int Caution(J20ScreenGrid g, int row, string text, int colour)
        {
            if (row > 9) return row;
            g.Put(row, 0, text, colour);
            return row + 1;
        }

        static char Up(char c) => c >= 'a' && c <= 'z' ? (char)(c - 32) : c;
    }

    /// <summary>5 x 7 dot glyphs (columns, bit 0 = top row) for ASCII 32-95 plus Block / Rule / Dot, and the atlas built from them.</summary>
    public static class J20ScreenFont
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
            0x3E,0x51,0x49,0x45,0x3E, 0x00,0x42,0x7F,0x40,0x00, 0x72,0x49,0x49,0x49,0x46, 0x21,0x41,0x49,0x4D,0x33,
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
        public static int AtlasHeight => TileH * J20ScreenPages.PaletteCount;

        /// <summary>RGBA32 atlas, rows BOTTOM-UP (Texture2D order): one tile per palette colour (tile 0 at the top), RGB = colour x
        /// coverage (black elsewhere, so an opaque emissive material shows only the glyphs), A = coverage. Deterministic.</summary>
        public static byte[] BuildAtlas()
        {
            int w = AtlasWidth, h = AtlasHeight;
            var px = new byte[w * h * 4];
            for (int k = 0; k < J20ScreenPages.PaletteCount; k++)
                for (int gl = 0; gl < GlyphCount; gl++)
                {
                    int cx = gl % AtlasCols, cy = gl / AtlasCols;
                    for (int dy = 0; dy < CellDotsY; dy++)
                        for (int dx = 0; dx < CellDotsX; dx++)
                        {
                            if (!DotOn(gl, dx, dy)) continue;
                            for (int ty = 0; ty < TexelsPerDot; ty++)
                                for (int tx = 0; tx < TexelsPerDot; tx++)
                                {
                                    int xTop = cx * CellW + dx * TexelsPerDot + tx;
                                    int yTop = k * TileH + cy * CellH + dy * TexelsPerDot + ty;
                                    int i = ((h - 1 - yTop) * w + xTop) * 4;
                                    px[i] = J20ScreenPages.PaletteR[k]; px[i + 1] = J20ScreenPages.PaletteG[k]; px[i + 2] = J20ScreenPages.PaletteB[k]; px[i + 3] = 255;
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
    public static class J20ScreenLayout
    {
        public const int MaxQuads = J20ScreenGrid.Cols * J20ScreenGrid.Rows, MaxVerts = MaxQuads * 4, MaxIndices = MaxQuads * 6;

        /// <summary>Dot pitch (metres) of a face: the largest square dot that fits the grid plus its border.</summary>
        public static float Pitch(float w, float h)
        {
            int cx = J20ScreenGrid.Cols + 2 * J20ScreenGrid.Border, cy = J20ScreenGrid.Rows + 2 * J20ScreenGrid.Border;
            return Math.Min(w / (cx * J20ScreenFont.CellDotsX), h / (cy * J20ScreenFont.CellDotsY));
        }

        /// <summary>Cell rect (metres, face centre origin) of grid cell (row, col).</summary>
        public static void Cell(float w, float h, int row, int col, out float x0, out float y0, out float x1, out float y1)
        {
            float p = Pitch(w, h), cw = p * J20ScreenFont.CellDotsX, ch = p * J20ScreenFont.CellDotsY;
            float left = -J20ScreenGrid.Cols * cw * .5f, top = J20ScreenGrid.Rows * ch * .5f;
            x0 = left + col * cw; x1 = x0 + cw; y1 = top - row * ch; y0 = y1 - ch;
        }

        /// <summary>Writes one quad per non-blank cell: xy positions (pairs), uv (pairs), indices (clockwise seen from the pilot, Unity
        /// front faces). Returns the quad count.</summary>
        public static int Build(J20ScreenGrid g, float w, float h, float[] xy, float[] uv, int[] idx)
        {
            int q = 0;
            for (int r = 0; r < J20ScreenGrid.Rows; r++)
                for (int c = 0; c < J20ScreenGrid.Cols; c++)
                {
                    char ch = g.Ch[r * J20ScreenGrid.Cols + c];
                    if (ch == ' ') continue;
                    int glyph = J20ScreenFont.IndexOf(ch); if (glyph == 0) continue;
                    Cell(w, h, r, c, out float x0, out float y0, out float x1, out float y1);
                    J20ScreenFont.Uv(glyph, g.Col[r * J20ScreenGrid.Cols + c] % J20ScreenPages.PaletteCount, out float u0, out float v0, out float u1, out float v1);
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
