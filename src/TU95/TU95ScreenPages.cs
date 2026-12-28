// TU95ScreenPages: the Tu-95's six owned cockpit screen pages of cockpit B (user ruling U13 "B glass"; R3 contract sec. 4;
// Source/Art/cockpit/SCREEN-PAGES.md): CMD / COP PFD, CMD / COP ND, ENGINE and SYS. Pattern: the Tu-160 0.6.0 / Su-34 screens
// (TU160ScreenPages.cs, SU34ScreenPages.cs, read-only): pages are drawn as quads from one generated glyph atlas onto the art's flat
// content quad. Pure C# (no Unity or game type): compiled into the plugin AND the offline logic test.
//
// Layout: a monospaced character grid PER PAGE KIND (PFD / ND 24 x 20, ENGINE 28 x 14, SYS 20 x 8; the R1 24 x 10 grid gave the
// 130 x 90 mm SYS face a 5.8 mm cap). Each page is Cols x Rows cells plus a one-cell empty border inside a 2 mm page inset. A cell is
// 6 x 9 dots of a 5 x 7 dot glyph; the dot pitch is the largest that fits the face with square dots (pixel aspect 1:1), so caps
// (7 dots) are 6.7-6.8 mm on every concept B face (>= 6 mm rule, G5b). Every non-blank cell is one quad of its own cell, so no two
// quads overlap: the page material can be an OPAQUE lit material (the native tac-screen keyword set, no blending; black texels = dark
// glass) or the unlit alpha fallback. Colour is in the atlas (one tile per palette colour), not in vertex colours.
// Values: only the game's own readings or the derivations named in SCREEN-PAGES.md, rounded as the HUD rounds them; formatting
// writes into the grid without allocating.
using System;

namespace TU95Runtime
{
    /// <summary>Native readings the pages draw (filled by the Unity side once per screen tick; TU95Cockpit.Read).</summary>
    public sealed class TU95ScreenData
    {
        public const int Engines = 4, DiscsPerEngine = 2, Discs = Engines * DiscsPerEngine, FuelGroups = 4;
        public bool Valid;
        // flight (PFD): the game's airspeed as the HUD shows it, Mach, altitude, radar altitude, vertical speed, heading, attitude, load
        public float SpeedKmh, Mach, AltM, RadarAltM, ClimbMs, HeadingDeg, PitchDeg, RollDeg, G, GMax;
        // navigation (ND): track and ground speed from the velocity; the nav target = the game's current target (WeaponManager target list)
        public float TrackDeg, GroundKmh;
        public bool NavValid;
        public float NavBearingDeg, NavRangeKm;
        // engines (ENGINE): per disc (engine i, disc j at i * 2 + j; j 0 front, 1 rear) native RPM ratio and the derived torque ratio;
        // per engine native turbine power ratio (PWR, shown in the TIT slot: the game has no turbine temperature) and the fuel flow
        // share (kg/h) of the measured total
        public readonly float[] DiscRpm = new float[Discs], DiscTorque = new float[Discs];
        public readonly bool[] DiscValid = new bool[Discs];
        public readonly float[] EngPower = new float[Engines], EngFuelFlowKgH = new float[Engines];
        public readonly bool[] EngValid = new bool[Engines], EngFail = new bool[Engines], Feathered = new bool[Engines];
        public float Throttle, FuelFlowKgH = float.NaN;
        // fuel (SYS): native total (Aircraft.GetFuelQuantity / GetFuelLevel) and the 4 tank groups (FuelTank.fuelMass by TU95Names group)
        public float FuelKg, FuelFraction;
        public bool FuelGroupsValid;
        public readonly float[] FuelGroupKg = new float[FuelGroups], FuelGroupCapKg = new float[FuelGroups];
        // gear 0 up, 1 down and locked, 2 in transit; bay doors -1 none bound, 0 shut, 1 open, 2 moving; bay rounds -1 unknown
        public int Gear, BayDoors = -1, BayRounds = -1;

        public void Clear()
        {
            Valid = false; SpeedKmh = Mach = AltM = RadarAltM = ClimbMs = HeadingDeg = PitchDeg = RollDeg = G = GMax = TrackDeg = GroundKmh = 0f;
            NavValid = false; NavBearingDeg = NavRangeKm = 0f; Throttle = 0f; FuelFlowKgH = float.NaN; FuelKg = FuelFraction = 0f; FuelGroupsValid = false;
            Gear = 0; BayDoors = -1; BayRounds = -1;
            for (int i = 0; i < Discs; i++) { DiscRpm[i] = DiscTorque[i] = 0f; DiscValid[i] = false; }
            for (int i = 0; i < Engines; i++) { EngPower[i] = EngFuelFlowKgH[i] = 0f; EngValid[i] = EngFail[i] = Feathered[i] = false; }
            for (int i = 0; i < FuelGroups; i++) { FuelGroupKg[i] = FuelGroupCapKg[i] = 0f; }
        }
    }

    /// <summary>Character grid of one page (its own Cols x Rows); Put* write without allocating.</summary>
    public sealed class TU95ScreenGrid
    {
        public const int Border = 1;
        public readonly int Cols, Rows;
        public readonly char[] Ch;
        public readonly byte[] Col;
        readonly char[] num = new char[24];

        public TU95ScreenGrid(int cols, int rows)
        {
            Cols = Math.Max(1, cols); Rows = Math.Max(1, rows);
            Ch = new char[Cols * Rows]; Col = new byte[Cols * Rows];
            Clear();
        }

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

        public char At(int row, int col) => row < 0 || row >= Rows || col < 0 || col >= Cols ? ' ' : Ch[row * Cols + col];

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

        /// <summary>Zero-padded integer of exactly width digits (heading 037); NaN gives dashes.</summary>
        public void PutPadded(int row, int col, int width, float value, int colour)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f) { for (int i = 0; i < width; i++) PutChar(row, col + i, '-', colour); return; }
            long v = (long)Math.Round(value, MidpointRounding.AwayFromZero);
            for (int i = width - 1; i >= 0; i--) { PutChar(row, col + i, (char)('0' + (int)(v % 10)), colour); v /= 10; }
        }

        /// <summary>Minutes as H:MM (width 5, right-aligned); NaN, negative or >= 100 h gives dashes.</summary>
        public void PutHoursMinutes(int row, int col, float minutes, int colour)
        {
            if (float.IsNaN(minutes) || float.IsInfinity(minutes) || minutes < 0f || minutes >= 6000f) { Put(row, col, "--:--", colour); return; }
            int m = (int)Math.Round(minutes, MidpointRounding.AwayFromZero), h = m / 60; m %= 60;
            PutNumber(row, col, 2, h, 0, false, colour); PutChar(row, col + 2, ':', colour);
            PutChar(row, col + 3, (char)('0' + m / 10), colour); PutChar(row, col + 4, (char)('0' + m % 10), colour);
        }

        /// <summary>Segmented bar of width cells, filled to fraction (0..1).</summary>
        public void PutBar(int row, int col, int width, float fraction, int colour, int emptyColour)
        {
            if (float.IsNaN(fraction)) fraction = 0f;
            int full = (int)Math.Round(Math.Max(0f, Math.Min(1f, fraction)) * width, MidpointRounding.AwayFromZero);
            for (int i = 0; i < width; i++) PutChar(row, col + i, i < full ? TU95ScreenFont.Block : TU95ScreenFont.Dot, i < full ? colour : emptyColour);
        }

        public void PutRule(int row, int colour) { for (int c = 0; c < Cols; c++) PutChar(row, c, TU95ScreenFont.Rule, colour); }

        static char Upper(char c) => c >= 'a' && c <= 'z' ? (char)(c - 32) : c;
    }

    public static class TU95ScreenPages
    {
        // page kinds (= the art page ids of meta.cockpit.pages, TU95CockpitData.PageId)
        public const int Pfd = 0, Nd = 1, Engine = 2, Sys = 3;
        public static readonly string[] KindNames = { "PFD", "ND", "ENGINE", "SYS" };
        public static readonly int[] KindCols = { 24, 24, 28, 20 };
        public static readonly int[] KindRows = { 20, 20, 14, 8 };
        public const int MaxCells = 24 * 20;
        // palette (sRGB, <= 0.92 of full scale: cockpit-displays.md, bloom at dusk): 0 green, 1 white, 2 cyan, 3 amber, 4 red, 5 grey
        public const int Green = 0, White = 1, Cyan = 2, Amber = 3, Red = 4, Grey = 5;
        public static readonly byte[] PaletteR = { 60, 232, 60, 235, 235, 120 };
        public static readonly byte[] PaletteG = { 232, 232, 210, 175, 60, 132 };
        public static readonly byte[] PaletteB = { 110, 232, 235, 40, 50, 138 };
        public static int PaletteCount => PaletteR.Length;
        static readonly string[] OwnerNames = { "CMD", "COP", "" };

        /// <summary>Page kind of an art page id (CMD_PFD / COP_PFD -> Pfd, CMD_ND / COP_ND -> Nd, ENGINE, SYS); -1 for anything else.</summary>
        public static int KindOf(string pageId)
        {
            if (pageId == null) return -1;
            if (pageId == "ENGINE") return Engine;
            if (pageId == "SYS") return Sys;
            if (pageId.EndsWith("_PFD", StringComparison.Ordinal)) return Pfd;
            if (pageId.EndsWith("_ND", StringComparison.Ordinal)) return Nd;
            return -1;
        }

        public static TU95ScreenGrid NewGrid(int kind) => kind >= 0 && kind < KindCols.Length ? new TU95ScreenGrid(KindCols[kind], KindRows[kind]) : null;

        /// <summary>Draws one page. A dead cockpit (d invalid) or a grid of the wrong size leaves the page blank.</summary>
        public static void Draw(TU95ScreenGrid g, int kind, int owner, TU95ScreenData d)
        {
            g.Clear();
            if (d == null || !d.Valid || kind < 0 || kind >= KindCols.Length || g.Cols != KindCols[kind] || g.Rows != KindRows[kind]) return;
            switch (kind)
            {
                case Pfd: DrawPfd(g, owner, d); break;
                case Nd: DrawNd(g, owner, d); break;
                case Engine: DrawEngine(g, d); break;
                default: DrawSys(g, d); break;
            }
        }

        static void Title(TU95ScreenGrid g, string title, string right, bool rule = true)
        {
            g.Put(0, 0, title, Green);
            if (right != null) g.Put(0, g.Cols - right.Length, right, Grey);
            if (rule) g.PutRule(1, Grey);
        }

        static string OwnerName(int owner) => owner >= 0 && owner < OwnerNames.Length ? OwnerNames[owner] : "";

        static float Heading(float deg) => TU95InstrumentMath.Wrap((float)Math.Round(TU95InstrumentMath.Wrap(deg, 360f)), 360f);

        // ------------------------------------------------------------------ PFD (24 x 20): speed left, altitude right, horizon centre
        public const int HorizonC0 = 6, HorizonC1 = 17, HorizonR0 = 4, HorizonR1 = 14;
        public const float PitchDegPerRow = 5f;

        static void DrawPfd(TU95ScreenGrid g, int owner, TU95ScreenData d)
        {
            Title(g, "PFD", OwnerName(owner));
            g.Put(2, 0, "HDG", Grey); g.PutPadded(2, 4, 3, Heading(d.HeadingDeg), White);
            g.Put(2, 15, "M", Grey); g.PutNumber(2, 17, 4, d.Mach, 2, false, White);
            // speed (left) and vertical speed
            g.Put(5, 0, "IAS", Grey); g.PutNumber(6, 0, 5, d.SpeedKmh, 0, false, White); g.Put(7, 0, "KM/H", Grey);
            g.Put(10, 0, "VS", Grey); g.PutNumber(11, 0, 5, d.ClimbMs, 1, true, d.ClimbMs < -30f ? Amber : White); g.Put(12, 0, "M/S", Grey);
            // altitude (right) and radar altitude
            g.Put(5, 21, "ALT", Grey); g.PutNumber(6, 18, 6, d.AltM, 0, false, White); g.Put(7, 23, "M", Grey);
            g.Put(10, 20, "RALT", Grey);
            g.PutNumber(11, 18, 6, d.RadarAltM, 0, false, d.RadarAltM < 100f ? Amber : Cyan); g.Put(12, 23, "M", Grey);
            Horizon(g, d.PitchDeg, d.RollDeg);
            g.Put(16, 0, "PITCH", Grey); g.PutNumber(16, 6, 5, d.PitchDeg, 1, true, White);
            g.Put(16, 13, "ROLL", Grey); g.PutNumber(16, 18, 4, d.RollDeg, 0, true, Math.Abs(d.RollDeg) > 45f ? Amber : White);
            g.Put(17, 0, "G", Grey); g.PutNumber(17, 6, 5, d.G, 1, true, d.G > 2.5f || d.G < -0.5f ? Amber : White);
            g.Put(17, 13, "MAX", Grey); g.PutNumber(17, 18, 4, d.GMax, 1, false, Cyan);
            g.Put(19, 0, "GEAR", Grey); g.Put(19, 5, GearText(d.Gear), GearColour(d.Gear));
            if (d.RadarAltM < 150f && d.Gear == 0 && d.ClimbMs < -2f) g.Put(19, 15, "GEAR UP", Red);
        }

        /// <summary>Character horizon in the PFD box: the line row of column c is centre + pitch / 5 deg per row - (c - centre) x
        /// (cell width / cell height) x tan(roll); the ground below gets sparse dots; the fixed aircraft symbol sits on the centre row.</summary>
        public static void Horizon(TU95ScreenGrid g, float pitchDeg, float rollDeg)
        {
            if (float.IsNaN(pitchDeg) || float.IsNaN(rollDeg)) return;
            float cr = (HorizonR0 + HorizonR1) * .5f, cc = (HorizonC0 + HorizonC1) * .5f;
            double r = Math.Max(-80.0, Math.Min(80.0, rollDeg)) * Math.PI / 180.0;
            float slope = (float)(Math.Tan(r) * TU95ScreenFont.CellDotsX / TU95ScreenFont.CellDotsY);
            bool inverted = Math.Abs(TU95InstrumentMath.Signed(rollDeg)) > 90f;
            for (int c = HorizonC0; c <= HorizonC1; c++)
            {
                float line = cr + pitchDeg / PitchDegPerRow - (c - cc) * slope;   // nose up: the horizon moves down the page
                int lr = (int)Math.Round(line, MidpointRounding.AwayFromZero);
                for (int row = HorizonR0; row <= HorizonR1; row++)
                {
                    if (row == lr) g.PutChar(row, c, Math.Abs(slope) < .35f ? TU95ScreenFont.Rule : slope > 0 ? '/' : '\\', inverted ? Red : Green);
                    else if (row > lr && (c + row) % 2 == 0) g.PutChar(row, c, '.', Amber);
                }
            }
            int sr = (int)Math.Round(cr, MidpointRounding.AwayFromZero), sc = (int)Math.Floor(cc);
            g.Put(sr, sc - 4, "---", White); g.PutChar(sr, sc, '\\', White); g.PutChar(sr, sc + 1, '/', White); g.Put(sr, sc + 3, "---", White);
        }

        // ------------------------------------------------------------------ ND (24 x 20): heading tape, heading-up target map, nav lines
        public const int MapR0 = 9, MapR1 = 17, MapCentreCol = 12;
        static readonly float[] RangeLadderKm = { 25f, 50f, 100f, 200f, 400f, 800f, 1600f };

        /// <summary>Map range (km) of the ND: the smallest ladder step that holds the nav target with 10 % margin (100 km without one).</summary>
        public static float MapRangeKm(bool valid, float rangeKm)
        {
            if (!valid || float.IsNaN(rangeKm)) return 100f;
            foreach (var r in RangeLadderKm) if (rangeKm * 1.1f <= r) return r;
            return RangeLadderKm[RangeLadderKm.Length - 1];
        }

        static void DrawNd(TU95ScreenGrid g, int owner, TU95ScreenData d)
        {
            Title(g, "ND", OwnerName(owner));
            float hdg = Heading(d.HeadingDeg);
            g.Put(2, 0, "HDG", Grey); g.PutPadded(2, 4, 3, hdg, White);
            g.Put(2, 13, "TRK", Grey); g.PutPadded(2, 17, 3, d.GroundKmh > 20f ? Heading(d.TrackDeg) : float.NaN, Cyan);
            g.Put(3, 0, "GS", Grey); g.PutNumber(3, 4, 4, d.GroundKmh, 0, false, White); g.Put(3, 9, "KM/H", Grey);
            // heading tape: 5 deg per column, a tick every 10 deg, labels every 30 deg (N E S W, else tens: 03 = 030), lubber line
            int m0 = (int)Math.Ceiling((hdg - 60f) / 10f) * 10;
            for (int m = m0; m <= hdg + 60f; m += 10)
            {
                int c = MapCentreCol + (int)Math.Round((m - hdg) / 5f, MidpointRounding.AwayFromZero);
                if (c < 0 || c >= g.Cols) continue;
                int bi = ((m % 360) + 360) % 360;
                g.PutChar(6, c, ':', Grey);
                if (bi % 30 != 0) continue;
                if (bi % 90 == 0) g.PutChar(5, c, bi == 0 ? 'N' : bi == 90 ? 'E' : bi == 180 ? 'S' : 'W', White);
                else { g.PutChar(5, c, (char)('0' + bi / 100), Grey); g.PutChar(5, c + 1, (char)('0' + (bi / 10) % 10), Grey); }
            }
            g.PutChar(7, MapCentreCol, '^', White);
            // map: own ship at the bottom centre, half and full range marks, the target as '*'
            float range = MapRangeKm(d.NavValid, d.NavRangeKm);
            g.Put(8, 0, "RNG", Grey); g.PutNumber(8, 4, 4, range, 0, false, Cyan);
            for (int k = 1; k <= 2; k++)
                for (int a = -60; a <= 60; a += 30)
                    MapMark(g, a, k * .5f, k == 2 ? ':' : '.', Grey);
            g.PutChar(MapR1, MapCentreCol, '^', White);
            if (d.NavValid && !float.IsNaN(d.NavRangeKm) && range > 0f)
            {
                float rel = TU95InstrumentMath.Signed(d.NavBearingDeg - hdg);
                MapMark(g, rel, Math.Min(1f, d.NavRangeKm / range), '*', d.NavRangeKm / range > 1f ? Amber : Cyan);
            }
            // nav lines (bearing + range to the game's current target, else ---)
            g.Put(18, 0, "BRG", Grey); g.Put(18, 10, "RNG", Grey); g.Put(18, 21, "KM", Grey);
            g.Put(19, 0, "TGT", Grey); g.Put(19, 10, "ETE", Grey);
            if (d.NavValid)
            {
                g.PutPadded(18, 4, 3, Heading(d.NavBearingDeg), Cyan);
                g.PutNumber(18, 14, 6, d.NavRangeKm, d.NavRangeKm < 100f ? 1 : 0, false, Cyan);
                g.Put(19, 4, "LOCK", Green);
                g.PutHoursMinutes(19, 14, TU95CockpitLogic.EnrouteMinutes(d.NavRangeKm, d.GroundKmh), White);
            }
            else { g.Put(18, 4, "---", Grey); g.Put(18, 14, "------", Grey); g.Put(19, 4, "---", Grey); g.Put(19, 14, "--:--", Grey); }
        }

        /// <summary>Map cell of a relative bearing (deg, heading-up) at a range fraction 0..1: own ship at (MapR1, MapCentreCol), the full
        /// range = MapR1 - MapR0 rows up (square dots: one row = 9 dots, one column = 6 dots). Off-map marks are skipped.</summary>
        public static bool MapCell(float relDeg, float fraction, out int row, out int col)
        {
            double a = relDeg * Math.PI / 180.0, rDots = (MapR1 - MapR0) * TU95ScreenFont.CellDotsY * fraction;
            row = MapR1 - (int)Math.Round(Math.Cos(a) * rDots / TU95ScreenFont.CellDotsY, MidpointRounding.AwayFromZero);
            col = MapCentreCol + (int)Math.Round(Math.Sin(a) * rDots / TU95ScreenFont.CellDotsX, MidpointRounding.AwayFromZero);
            return row >= MapR0 && row <= MapR1 && col >= 0 && col < TU95ScreenPages.KindCols[Nd];
        }

        static void MapMark(TU95ScreenGrid g, float relDeg, float fraction, char c, int colour)
        {
            if (MapCell(relDeg, fraction, out int row, out int col)) g.PutChar(row, col, c, colour);
        }

        // ------------------------------------------------------------------ ENGINE (28 x 14): 8 discs RPM / torque, 4 PWR / fuel flow
        public static readonly int[] EngineCols = { 7, 12, 17, 22 };

        static void DrawEngine(TU95ScreenGrid g, TU95ScreenData d)
        {
            Title(g, "ENGINE", null);
            g.Put(0, 20, "THR", Grey); g.PutNumber(0, 24, 3, d.Throttle * 100f, 0, false, White); g.PutChar(0, 27, '%', Grey);
            g.Put(2, 0, "ENG", Grey);
            for (int i = 0; i < TU95ScreenData.Engines; i++) g.PutChar(2, EngineCols[i] + 3, (char)('1' + i), White);
            g.Put(3, 0, "RPM F%", Grey); g.Put(4, 0, "RPM R%", Grey);
            g.Put(5, 0, "TQ  F%", Grey); g.Put(6, 0, "TQ  R%", Grey);
            g.Put(7, 0, "PWR  %", Grey); g.Put(8, 0, "FF T/H", Grey); g.Put(9, 0, "STATE", Grey);
            for (int i = 0; i < TU95ScreenData.Engines; i++)
            {
                int c = EngineCols[i]; bool on = d.EngValid[i] && !d.EngFail[i];
                for (int j = 0; j < TU95ScreenData.DiscsPerEngine; j++)
                {
                    int k = i * TU95ScreenData.DiscsPerEngine + j;
                    bool dv = on && d.DiscValid[k];
                    g.PutNumber(3 + j, c, 4, dv ? d.DiscRpm[k] * 100f : float.NaN, 0, false, dv && d.DiscRpm[k] > 1.05f ? Amber : White);
                    g.PutNumber(5 + j, c, 4, dv ? d.DiscTorque[k] * 100f : float.NaN, 0, false, dv && d.DiscTorque[k] > 1.1f ? Amber : Cyan);
                }
                g.PutNumber(7, c, 4, on ? d.EngPower[i] * 100f : float.NaN, 0, false, White);
                g.PutNumber(8, c, 4, on ? d.EngFuelFlowKgH[i] / 1000f : float.NaN, 1, false, Cyan);
                string st = d.EngFail[i] ? (d.Feathered[i] ? "FTHR" : "FAIL") : !d.EngValid[i] ? " OFF" : d.Feathered[i] ? "FTHR" : " RUN";
                g.Put(9, c, st, d.EngFail[i] ? Red : !d.EngValid[i] ? Grey : d.Feathered[i] ? Amber : Green);
                g.PutBar(10, c, 4, on ? d.EngPower[i] : 0f, d.EngFail[i] ? Red : Green, Grey);
            }
            g.PutRule(11, Grey);
            g.Put(12, 0, "TOT FF", Grey); g.PutNumber(12, 7, 5, d.FuelFlowKgH / 1000f, 1, false, Cyan); g.Put(12, 13, "T/H", Grey);
            g.Put(12, 18, "END", Grey); g.PutHoursMinutes(12, 22, TU95CockpitLogic.EnduranceMinutes(d.FuelKg, d.FuelFlowKgH), White);
            g.Put(13, 0, "FUEL", Grey); g.PutNumber(13, 7, 5, d.FuelKg / 1000f, 1, false, FuelColour(d.FuelFraction)); g.Put(13, 13, "T", Grey);
            for (int i = 0; i < TU95ScreenData.Engines; i++) if (d.EngFail[i]) { g.Put(13, 18, EngFailText[i], Red); break; }
        }

        // ------------------------------------------------------------------ SYS (20 x 8): fuel groups + total, gear, bay doors, drum
        static void DrawSys(TU95ScreenGrid g, TU95ScreenData d)
        {
            Title(g, "SYS", "FUEL T", false);   // 8 rows: no title rule
            for (int i = 0; i < TU95ScreenData.FuelGroups; i++)
            {
                int row = 1 + i;
                g.Put(row, 0, i < TU95Names.FuelGroupNames.Length ? TU95Names.FuelGroupNames[i] : "?", Grey);
                if (!d.FuelGroupsValid) { g.Put(row, 6, "----", Grey); continue; }
                float cap = d.FuelGroupCapKg[i], fr = cap > 0f ? d.FuelGroupKg[i] / cap : 0f;
                g.PutNumber(row, 6, 4, d.FuelGroupKg[i] / 1000f, 1, false, White);
                g.PutBar(row, 11, 9, fr, FuelColour(fr), Grey);
            }
            g.Put(5, 0, "TOT", Grey); g.PutNumber(5, 5, 5, d.FuelKg / 1000f, 1, false, FuelColour(d.FuelFraction));
            g.PutNumber(5, 12, 3, d.FuelFraction * 100f, 0, false, FuelColour(d.FuelFraction)); g.PutChar(5, 15, '%', Grey);
            g.Put(6, 0, "GEAR", Grey); g.Put(6, 5, GearText(d.Gear), GearColour(d.Gear));
            g.Put(6, 11, "BAY", Grey);
            g.Put(6, 15, d.BayDoors == 0 ? "SHUT" : d.BayDoors == 1 ? "OPEN" : d.BayDoors == 2 ? "MOVE" : "----",
                d.BayDoors == 0 ? Green : d.BayDoors == 1 ? Amber : d.BayDoors == 2 ? Amber : Grey);
            g.Put(7, 0, "DRUM", Grey);
            if (d.BayRounds >= 0) g.PutNumber(7, 5, 2, d.BayRounds, 0, false, d.BayRounds > 0 ? White : Grey); else g.Put(7, 5, "--", Grey);
            if (d.FuelFraction < .2f) g.Put(7, 11, d.FuelFraction < .1f ? "FUEL LOW" : "   BINGO", d.FuelFraction < .1f ? Red : Amber);
        }

        static int FuelColour(float fraction) => fraction < .1f ? Red : fraction < .2f ? Amber : Green;
        static string GearText(int gear) => gear == 1 ? "DOWN" : gear == 2 ? "TRAN" : "UP";
        static int GearColour(int gear) => gear == 2 ? Amber : gear == 1 ? Green : White;
        static readonly string[] EngFailText = { "ENG 1 FAIL", "ENG 2 FAIL", "ENG 3 FAIL", "ENG 4 FAIL" };
    }

    /// <summary>5 x 7 dot glyphs (columns, bit 0 = top row) for ASCII 32-95 plus Block / Rule / Dot, and the atlas built from them.</summary>
    public static class TU95ScreenFont
    {
        public const char Block = '\u007f', Rule = '~', Dot = '}';
        public const int GlyphCount = 67, CellDotsX = 6, CellDotsY = 9, TexelsPerDot = 3, AtlasCols = 16, AtlasRows = 5;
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
        public static int AtlasHeight => TileH * TU95ScreenPages.PaletteCount;

        /// <summary>RGBA32 atlas, rows BOTTOM-UP (Texture2D order): one tile per palette colour (tile 0 at the top), RGB = colour x
        /// coverage (black elsewhere, so an opaque emissive material shows only the glyphs), A = coverage. Deterministic.</summary>
        public static byte[] BuildAtlas()
        {
            int w = AtlasWidth, h = AtlasHeight;
            var px = new byte[w * h * 4];
            for (int k = 0; k < TU95ScreenPages.PaletteCount; k++)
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
                                    px[i] = TU95ScreenPages.PaletteR[k]; px[i + 1] = TU95ScreenPages.PaletteG[k]; px[i + 2] = TU95ScreenPages.PaletteB[k]; px[i + 3] = 255;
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

    /// <summary>Grid -> quads on a face of w x h metres centred on the origin (x right, y up as the pilot reads it). The grid plus its
    /// one-cell border sits inside a 2 mm page inset; square dots.</summary>
    public static class TU95ScreenLayout
    {
        public const int MaxQuads = TU95ScreenPages.MaxCells, MaxVerts = MaxQuads * 4, MaxIndices = MaxQuads * 6;
        public const float InsetM = 0.002f;

        /// <summary>Dot pitch (metres) of a face: the largest square dot that fits the grid plus its border inside the 2 mm inset.</summary>
        public static float Pitch(int cols, int rows, float w, float h)
        {
            int cx = cols + 2 * TU95ScreenGrid.Border, cy = rows + 2 * TU95ScreenGrid.Border;
            return Math.Max(0f, Math.Min((w - 2 * InsetM) / (cx * TU95ScreenFont.CellDotsX), (h - 2 * InsetM) / (cy * TU95ScreenFont.CellDotsY)));
        }

        /// <summary>Cap height (metres) of a page kind on a face: 7 dots.</summary>
        public static float Cap(int kind, float w, float h) => 7f * Pitch(TU95ScreenPages.KindCols[kind], TU95ScreenPages.KindRows[kind], w, h);

        /// <summary>Cell rect (metres, face centre origin) of grid cell (row, col).</summary>
        public static void Cell(int cols, int rows, float w, float h, int row, int col, out float x0, out float y0, out float x1, out float y1)
        {
            float p = Pitch(cols, rows, w, h), cw = p * TU95ScreenFont.CellDotsX, ch = p * TU95ScreenFont.CellDotsY;
            float left = -cols * cw * .5f, top = rows * ch * .5f;
            x0 = left + col * cw; x1 = x0 + cw; y1 = top - row * ch; y0 = y1 - ch;
        }

        /// <summary>Writes one quad per non-blank cell: xy positions (pairs), uv (pairs), indices (clockwise seen from the pilot, Unity
        /// front faces). Returns the quad count.</summary>
        public static int Build(TU95ScreenGrid g, float w, float h, float[] xy, float[] uv, int[] idx)
        {
            int q = 0, cols = g.Cols, rows = g.Rows;
            float p = Pitch(cols, rows, w, h), cw = p * TU95ScreenFont.CellDotsX, chh = p * TU95ScreenFont.CellDotsY;
            float left = -cols * cw * .5f, top = rows * chh * .5f;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    char ch = g.Ch[r * cols + c];
                    if (ch == ' ') continue;
                    int glyph = TU95ScreenFont.IndexOf(ch); if (glyph == 0) continue;
                    if (q >= MaxQuads || (q + 1) * 8 > xy.Length || (q + 1) * 6 > idx.Length) return q;
                    float x0 = left + c * cw, x1 = x0 + cw, y1 = top - r * chh, y0 = y1 - chh;
                    TU95ScreenFont.Uv(glyph, g.Col[r * cols + c] % TU95ScreenPages.PaletteCount, out float u0, out float v0, out float u1, out float v1);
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
