// Su-57 glass cockpit. One static sRGB atlas covers text, scale markings, tachometers and the
// attitude card. Moving symbology is cut into disjoint rectangles so it also works on the opaque
// native lit material. All per-tick drawing is allocation-free, independent of Unity, and shared
// with the offline tests. Logical coordinates start at top left, 360 x 250 for either side display.
using System;

namespace SU57Runtime
{
    /// <summary>Native readings a page draws (filled by the Unity side once per screen tick).</summary>
    public sealed class SU57ScreenData
    {
        public bool Valid;
        public float SpeedKmh, Mach, AltM, RadarAltM, ClimbMs, HeadingDeg, G, GMax, AoaDeg;
        public float FuelKg, FuelFraction, Throttle, RpmL, RpmR;
        public float PitchDeg, RollDeg; // nose up and right wing down are positive
        public float StickPitch, StickRoll, Rudder, Brake, ThrottleCmd;
        public float ThrustL = float.NaN, ThrustR = float.NaN;
        public bool EngValidL, EngValidR, EngFailL, EngFailR;
        public int Gear;            // 0 up, 1 down and locked, 2 in transit
        public int PartsTotal, PartsDamaged, PartsCritical, PartsGone;
        public string WorstPartKey; // part key (SU57Names.KeyOf), worst state first
        public int WorstPartState;  // 0 intact, 1 damaged, 2 critical, 3 gone
    }

    /// <summary>One fixed-size draw list and text transcript per monitor.</summary>
    public sealed class SU57ScreenGrid
    {
        public const int Cols = 24, Rows = 10, Border = 1;
        public readonly char[] Ch = new char[Cols * Rows];
        public readonly byte[] Col = new byte[Cols * Rows];
        readonly char[] num = new char[24];

        // The text transcript is useful for test fixtures. Motion is also part of the cache key:
        // the horizon can move even while every printed digit remains unchanged.
        internal int Count, Width;
        internal const int Height = 250;
        int cursor;
        internal struct Tile
        {
            public float Left, Top, W, H, U, V, Du, Dv, SkewX, SkewY;
            public float TL, TR, BL, BR;
            public bool Matches(Tile t) => Left == t.Left && Top == t.Top && W == t.W && H == t.H &&
                U == t.U && V == t.V && Du == t.Du && Dv == t.Dv && SkewX == t.SkewX && SkewY == t.SkewY &&
                TL == t.TL && TR == t.TR && BL == t.BL && BR == t.BR;
        }
        internal readonly Tile[] Tiles = new Tile[SU57ScreenLayout.MaxQuads];

        public bool SameAs(SU57ScreenGrid old)
        {
            if (Width != old.Width || Count != old.Count) return false;
            for (int i = 0; i < Count; i++) if (!Tiles[i].Matches(old.Tiles[i])) return false;
            return true;
        }

        public void CopyTo(SU57ScreenGrid old)
        {
            old.Width = Width;
            old.Count = Count;
            old.cursor = cursor;
            Array.Copy(Tiles, old.Tiles, Count);
            Array.Copy(Ch, old.Ch, Ch.Length);
            Array.Copy(Col, old.Col, Col.Length);
        }

        public void Clear()
        {
            Count = cursor = 0;
            for (int i = 0; i < Ch.Length; i++) { Ch[i] = ' '; Col[i] = 0; }
        }

        // Rect plus UV origin and two basis vectors. Skew terms let the attitude card rotate
        // inside its aperture without rotating either the page or the fixed reference symbol.
        internal void TileRect(float x, float y, float w, float h, float u, float v, float du, float dv,
                               float skewX = 0, float skewY = 0, float tl = 0, float tr = 0, float bl = 0, float br = 0)
        {
            if (w <= 0 || h <= 0) return;
            Tiles[Count++] = new Tile { Left = x, Top = y, W = w, H = h, U = u, V = v, Du = du, Dv = dv, SkewX = skewX, SkewY = skewY, TL=tl, TR=tr, BL=bl, BR=br };
        }

        internal void Line(float x, float y, float w, float h, int colour)
        {
            // A constant UV in the centre of a solid block never pulls in adjacent atlas cells.
            SU57ScreenFont.Uv(64, colour, out float u, out float v, out float u1, out float v1);
            TileRect(x, y, w, h, (u + u1) * .5f, (v + v1) * .5f, 0, 0);
        }

        internal void Frame(float x, float y, float w, float h, int c, float t = 2)
        {
            Line(x, y, w, t, c);
            Line(x, y+h-t, w, t, c);
            Line(x, y+t, t, h-2*t, c);
            Line(x+w-t, y+t, t, h-2*t, c);
        }

        void Letter(float x, float y, float size, char c, int colour)
        {
            Ch[cursor] = c; Col[cursor++] = (byte)colour;
            if (c == ' ') return;
            int glyph = SU57ScreenFont.IndexOf(c);
            if (glyph == 0) return;
            SU57ScreenFont.Uv(glyph, colour, out float u, out float v, out float u1, out float v1);
            TileRect(x, y, size, 1.5f*size, u, v1, u1-u, v-v1);
        }

        internal void Text(float x, float y, float size, string text, int colour, int max = int.MaxValue)
        {
            if (text == null) return;
            for (int i = 0; i < text.Length && i < max; i++)
                Letter(x+i*size, y, size, Upper(text[i] == '_' ? ' ' : text[i]), colour);
        }

        // Right-aligned HUD rounding, written into reusable scratch storage.
        void Format(int width, float value, int decimals, bool sign)
        {
            if (!SU57InstrumentMath.Finite(value) || Math.Abs(value) >= 1e7f)
            { for (int i = 0; i < width; i++) num[i] = '-'; return; }
            double scale = decimals == 2 ? 100 : decimals == 1 ? 10 : 1;
            long v = (long)Math.Round(Math.Abs(value) * scale, MidpointRounding.AwayFromZero);
            bool neg = value < 0 && v != 0;
            int n = width, d = 0;
            do
            {
                if (decimals > 0 && d == decimals && --n >= 0) num[n] = '.';
                if (--n >= 0) num[n] = (char)('0' + (int)(v % 10));
                v /= 10; d++;
            } while (v > 0 || d <= decimals);
            if ((neg || sign) && --n >= 0) num[n] = neg ? '-' : '+';
            if (n < 0) { for (int i = 0; i < width; i++) num[i] = '*'; }
            else while (n > 0) num[--n] = ' ';
        }

        public void PutNumber(int row, int col, int width, float value, int decimals, bool sign, int colour)
        {
            Format(width, value, decimals, sign);
            for (int i = 0; i < width; i++) PutChar(row, col+i, num[i], colour);
        }

        internal void Number(float x, float y, float size, int width, float value, int colour,
                             int decimals = 0, bool sign = false, bool centred = false)
        {
            Format(width, value, decimals, sign);
            if (centred)
            {
                int i = 0;
                while (i < width && num[i] == ' ') i++;
                x -= i * size * .5f;
            }
            for (int i = 0; i < width; i++) Letter(x+i*size, y, size, num[i], colour);
        }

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

        /// <summary>Segmented bar of width cells, filled to fraction (0..1).</summary>
        public void PutBar(int row, int col, int width, float fraction, int colour, int emptyColour)
        {
            if (float.IsNaN(fraction)) fraction = 0f;
            int full = (int)Math.Round(Math.Max(0f, Math.Min(1f, fraction)) * width, MidpointRounding.AwayFromZero);
            for (int i = 0; i < width; i++) PutChar(row, col + i, i < full ? SU57ScreenFont.Block : SU57ScreenFont.Dot, i < full ? colour : emptyColour);
        }

        public void PutRule(int row, int colour) { for (int c = 0; c < Cols; c++) PutChar(row, c, SU57ScreenFont.Rule, colour); }

        internal void Heading(float x, float y, float size, int h, int colour)
        {
            Letter(x,y,size,(char)('0'+h/100),colour);
            Letter(x+size,y,size,(char)('0'+h/10%10),colour);
            Letter(x+2*size,y,size,(char)('0'+h%10),colour);
        }

        static char Upper(char c) => c >= 'a' && c <= 'z' ? (char)(c - 32) : c;
    }

    public static class SU57ScreenPages
    {
        public const int Nav = 0, Sys = 1, Flt = 2, Ctrl = 3;
        public static readonly string[] Names = { "NAV", "SYS", "FLT", "CTRL" };
        public const int Green = 0, White = 1, Label = 2, Amber = 3, Red = 4, Scale = 5, Rail = 6, Black = 7;
        // The stock glass uses a small number of brightness levels of one phosphor colour.
        // The two attitude halves and the deliberately rare warnings break from that scale.
        public static readonly byte[] PaletteR = { 9, 227,   7, 235, 235,   5,  3, 0 };
        public static readonly byte[] PaletteG = {235, 235, 183, 174,  54, 126, 74, 0 };
        public static readonly byte[] PaletteB = { 16, 222,  12,  14,  32,  10,  8, 0 };
        public static int PaletteCount => PaletteR.Length;

        public static int PageOf(string name)
        {
            for (int i = 0; i < Names.Length; i++) if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        public static int DefaultPage(string screenId) => screenId == "RWD" ? Sys : Nav;

        public static void Draw(SU57ScreenGrid g, int page, string screenId, SU57ScreenData d)
        {
            g.Clear();
            // Even if handed a stale center-page request, leave that face entirely to the game.
            if ((screenId != "UFD" && screenId != "RWD") || d == null || !d.Valid) return;
            g.Width = 360;
            switch (page)
            {
                case Sys: DrawSys(g, d); break;
                case Ctrl: DrawControls(g, d); break;
                default: DrawFlight(g, d, page == Flt); break;
            }
        }

        static float Clamp(float v, float low, float high) =>
            SU57InstrumentMath.Finite(v) ? Math.Max(low, Math.Min(high, v)) : 0f;

        static void Caption(SU57ScreenGrid g, float cx, float y, float size, string title, int colour = Label)
        {
            g.Text(cx-title.Length*size*.5f,y,size,title,colour);
        }

        static void Value(SU57ScreenGrid g, float cx, float y, float size, int width, float value,
                          int places=0, bool sign=false, int colour=Green)
        {
            g.Number(cx-width*size*.5f, y, size, width, value, colour, places, sign, true);
        }

        static void Gear(SU57ScreenGrid g, int state)
        {
            Caption(g, 308, 9, 10, state==2 ? "TRANS" : state==1 ? "GEAR DOWN" : "GEAR UP", state==2 ? Amber : Green);
        }

        static void Heading(SU57ScreenGrid g, float heading)
        {
            // Three digits, in the same convention as the game's compact heading strip.
            if (!SU57InstrumentMath.Finite(heading)) { Caption(g,180,3,17,"---",Amber); return; }
            heading=SU57InstrumentMath.Wrap(heading,360);
            int h=(int)Math.Round(heading)%360;
            g.Heading(150,3,17,h,Green);
            g.Text(202,3,10,"°",Green);
            int anchor=(int)Math.Floor(heading/5);
            for (int i=anchor-8;i<=anchor+8;i++)
            {
                float x=180+(5*i-heading)*4;
                if (x<12 || x>348) continue;
                bool major=(i&1)==0;
                g.Line(x-1,31,2,major ? 7 : 4,major ? Label : Scale);
            }
            g.Line(175,39,10,2,White);
            g.Line(178,41,4,2,White);
        }

        // Slim AOA and vertical speed tapes with white pointers. Moving marks are kept
        // separate from the scale so that all quads work on the opaque lit material.
        static void Ladder(SU57ScreenGrid g, int x, float value, bool mirror)
        {
            g.Line(x,68,2,88,Scale);
            for (int i=-2;i<=2;i++)
            {
                int w=(i%2==0) ? 7 : 4;
                g.Line(mirror ? x-w : x+2,111+i*22,w,2, i==0 ? Green : Scale);
            }
            if (!SU57InstrumentMath.Finite(value)) return;
            float y=112-42*Clamp(value,-1,1);
            for (int i=0;i<4;i++)
                g.Line(mirror ? x+3+2*i : x-3-2*i,y-i-1,2,2*i+2,White);
        }

        static void DrawFlight(SU57ScreenGrid g, SU57ScreenData d, bool flight)
        {
            Caption(g,48,8,11,flight ? "FLT" : "NAV",Green);
            Heading(g,d.HeadingDeg);
            Gear(g,d.Gear);

            Caption(g,48,52,11,"KM/H");
            Value(g,48,70,18,5,d.SpeedKmh);
            Caption(g,48,115,11,"MACH");
            Value(g,48,133,16,5,d.Mach,2);

            Caption(g,312,52,11,"ALT M");
            Value(g,312,70,18,5,d.AltM);
            Caption(g,312,115,11,"AGL M");
            Value(g,312,133,15,6,d.RadarAltM,colour:d.RadarAltM<100 && d.Gear!=1 ? Amber : Green);

            Caption(g,108,46,9,"AOA");
            Caption(g,252,46,9,"VSI");
            Ladder(g,102,d.AoaDeg/30f,false);
            Ladder(g,256,d.ClimbMs/100f,true);
            Horizon(g,180,112,d.PitchDeg,d.RollDeg);

            // Keep data in stable columns. FLT exposes exact attitude, NAV exposes inputs.
            Caption(g,46,172,10,"G");
            Caption(g,134,172,10,"AOA°");
            Caption(g,226,172,10,"M/S");
            Caption(g,314,172,10,"MAX G");
            Value(g,46,187,14,6,d.G,1,true,d.G>9 || d.G< -3 ? Red : Green);
            Value(g,134,187,14,6,d.AoaDeg,1,true);
            Value(g,226,187,14,6,d.ClimbMs,1,true);
            Value(g,314,187,14,6,d.GMax,1,true);

            g.Line(7,213,346,1,Rail);
            if (flight)
            {
                Caption(g,47,222,11,"PITCH");
                Value(g,127,218,15,6,d.PitchDeg,1,true);
                Caption(g,226,222,11,"BANK");
                Value(g,307,218,15,6,d.RollDeg,1,true);
            }
            else
            {
                MiniBar(g,9,"THR",d.ThrottleCmd);
                MiniBar(g,189,"BRK",d.Brake);
            }
        }

        static void MiniBar(SU57ScreenGrid g,int x,string name,float v)
        {
            g.Text(x,222,11,name,Label);
            g.Number(x+34,219,14,3,v*100,Green);
            g.Text(x+77,222,11,"%",Green);
            g.Frame(x+94,224,66,13,Scale,1.5f);
            g.Line(x+97,227,60*Clamp(v,0,1),7,Green);
        }

        // A clipped circular attitude card. Each band follows the same affine UV mapping,
        // including the corner insets, so the image rotates continuously through the seams.
        static void Horizon(SU57ScreenGrid g, int cx, int cy, float pitch, float roll)
        {
            if (!SU57InstrumentMath.Finite(pitch) || !SU57InstrumentMath.Finite(roll))
            {
                Caption(g,cx,cy-10,14,"ATT?",Amber);
                return;
            }
            double angle=roll*(Math.PI/180);
            float c=(float)Math.Cos(angle), s=(float)Math.Sin(angle);
            const float k=1f/SU57ScreenFont.Size;
            float p=Clamp(pitch,-90,90)*SU57ScreenFont.PixelsPerDegree;
            void Slice(float l, float t, float r, float bottom, float tl=0, float tr=0, float bl=0, float br=0)
            {
                float u=SU57ScreenFont.HorizonX+2*(l*c-t*s);
                float v=SU57ScreenFont.HorizonY+2*(l*s+t*c)-p;
                float w=r-l, h=bottom-t;
                g.TileRect(cx+l,cy+t,w,h,k*u,1-k*v,2*k*w*c,-2*k*h*c,-2*k*h*s,-2*k*w*s,tl,tr,bl,br);
            }
            const int radius=56;
            for (int i=0;i<11;i++)
            {
                float a=Edges[i], b=Edges[i+1];
                float wide=Widths[i], inset=wide-Widths[i+1];
                Slice(-wide,a,wide,b,0,0,inset,inset);
                Slice(-wide,-b,wide,-a,inset,inset,0,0);
            }
            // The fixed white aircraft symbol occupies slots in the moving image.
            Slice(-radius,-2,-30,2); Slice(30,-2,radius,2);
            Slice(-13,-2,-2,2); Slice(2,-2,13,2);
            g.Line(cx-30,cy-2,17,4,White);
            g.Line(cx-2,cy-2,4,4,White);
            g.Line(cx+13,cy-2,17,4,White);
        }
        static readonly float[] Edges={2,10,18,26,34,41,46,50,53,55,55.75f,56};
        static readonly float[] Widths=CircleWidths();
        static float[] CircleWidths()
        {
            float[] widths=new float[Edges.Length];
            for(int i=0;i<Edges.Length;i++) widths[i]=(float)Math.Sqrt(56*56-Edges[i]*Edges[i]);
            widths[0]=56;
            widths[widths.Length-1]=.25f; // keep both triangles valid at the poles
            return widths;
        }

        static void DrawSys(SU57ScreenGrid g, SU57ScreenData d)
        {
            // Two matched pairs of analogue indicators, with fuel and throttle at the edges.
            Caption(g,102,5,11,"ENGINE L",d.EngFailL ? Red : Green);
            Caption(g,258,5,11,"ENGINE R",d.EngFailR ? Red : Green);
            g.Line(180,6,1,122,Rail);
            g.Line(25,6,1,122,Rail);
            g.Line(334,6,1,122,Rail);
            Dial(g,64,"THRUST",d.EngValidL,d.EngFailL,d.ThrustL);
            Dial(g,140,"RPM",d.EngValidL,d.EngFailL,d.RpmL);
            Dial(g,220,"THRUST",d.EngValidR,d.EngFailR,d.ThrustR);
            Dial(g,296,"RPM",d.EngValidR,d.EngFailR,d.RpmR);
            int fuel=d.FuelFraction<.1f ? Red : d.FuelFraction<.2f ? Amber : Green;
            Column(g,6,d.FuelFraction,fuel);
            Column(g,339,d.ThrottleCmd,Green);
            g.Text(6,136,11,"FUEL",Label);
            g.Number(51,133,14,3,d.FuelFraction*100,fuel);
            g.Text(95,136,11,"%",fuel);
            Value(g,152,134,13,6,d.FuelKg);
            g.Text(193,136,11,"KG",Label);
            g.Text(238,136,11,"THR",Label);
            g.Number(277,133,14,4,d.ThrottleCmd*100,Green);
            g.Text(338,136,11,"%",Green);
            g.Line(6,161,348,1,Rail);
            Damage(g,54,"HIT",d.PartsDamaged,Amber);
            Damage(g,180,"CRIT",d.PartsCritical,Red);
            Damage(g,306,"OFF",d.PartsGone,Red);
            g.Line(6,196,348,1,Rail);

            int x=6;
            if (d.EngFailL) { g.Text(x,207,11,"ENG L FAIL",Red); x+=119; }
            if (d.EngFailR) { g.Text(x,207,11,"ENG R FAIL",Red); x+=119; }
            if (d.FuelFraction<.2f)
            {
                g.Text(x,207,11,d.FuelFraction<.1f ? "FUEL LOW" : "BINGO",fuel);
                x+=100;
            }
            if (x==6 && d.WorstPartKey!=null && d.WorstPartState>0)
            {
                int colour=d.WorstPartState>=2 ? Red : Amber;
                string state=d.WorstPartState==3 ? "LOST " : d.WorstPartState==2 ? "CRIT " : "HIT ";
                g.Text(x,207,12,state,colour);
                g.Text(x+12*state.Length,207,12,d.WorstPartKey,colour,29-state.Length);
            }
            else if (x==6)
            {
                g.Text(8,207,11,"AIRFRAME",Label);
                g.Number(94,205,13,3,d.PartsTotal-d.PartsGone-d.PartsDamaged-d.PartsCritical,Green);
                g.Text(134,206,12,"/",Label);
                g.Number(143,205,13,3,d.PartsTotal,Green);
                g.Text(219,207,11,"TOTAL",Label);
                g.Number(281,205,13,4,d.Throttle*100,Green);
                g.Text(337,207,11,"%",Green);
            }
            Caption(g,23,230,10,"SYS");
            Caption(g,296,230,10,d.Gear==2 ? "GEAR TRANS" : d.Gear==1 ? "GEAR DOWN" : "GEAR UP",d.Gear==2 ? Amber : Label);
        }

        static void Damage(SU57ScreenGrid g, int x, string label, int n, int alert)
        {
            g.Text(x-45,171,11,label,Label);
            g.Number(x+3,168,14,3,n,n>0 ? alert : Green);
        }

        static void Column(SU57ScreenGrid g, int x, float v, int colour)
        {
            g.Frame(x,7,15,121,Scale,1.5f);
            float h=115*Clamp(v,0,1);
            g.Line(x+3,125-h,9,h,colour);
        }

        static void Dial(SU57ScreenGrid g, int x, string label, bool valid, bool failed, float value)
        {
            bool ok=valid && !failed && SU57InstrumentMath.Finite(value);
            int frame=ok ? (int)Math.Round(Clamp(value,0,1)*100) : failed ? 102 : 101;
            const float k=1f/SU57ScreenFont.Size;
            int n=SU57ScreenFont.DialSize;
            int tx=SU57ScreenFont.GaugeX+(frame%7)*n, ty=(frame/7)*n;
            g.TileRect(x-31,45,62,62,(tx+1)*k,1-(ty+1)*k,(n-2)*k,-(n-2)*k);
            if (ok)
            {
                g.Number(x-28,23,14,3,value*100,Green);
                g.Text(x+15,25,12,"%",Green);
            }
            else Caption(g,x,24,13,failed ? "FAIL" : valid ? "----" : "OFF",failed ? Red : Scale);
            Caption(g,x,109,11,label);
        }

        static void DrawControls(SU57ScreenGrid g, SU57ScreenData d)
        {
            Caption(g,44,8,11,"CTRL",Green);
            Caption(g,172,8,11,"CONTROLS");
            Gear(g,d.Gear);
            g.Line(8,31,344,1,Rail);
            int centre=82, left=14;
            Caption(g,centre,36,11,"STICK");
            g.Frame(left,57,136,136,Scale,1.5f);
            for(int i=-2;i<=2;i++)
            {
                int c=i==0 ? Green : Scale;
                g.Line(centre+i*29-1,60,2,4,c);
                g.Line(centre+i*29-1,186,2,4,c);
                g.Line(left+3,124+i*29,4,2,c);
                g.Line(left+129,124+i*29,4,2,c);
            }
            if (SU57InstrumentMath.Finite(d.StickRoll) && SU57InstrumentMath.Finite(d.StickPitch))
            {
                float px=centre+54*Clamp(d.StickRoll,-1,1), py=125-54*Clamp(d.StickPitch,-1,1);
                g.Line(px-1,65,2,py-71,Scale);
                g.Line(px-1,py+6,2,179-py,Scale);
                g.Line(left+8,py-1,px-left-14,2,Scale);
                g.Line(px+6,py-1,left+122-px,2,Scale);
                g.Frame(px-6,py-6,12,12,White,2);
                g.Line(px-2,py-2,4,4,Green);
            }
            else Caption(g,centre,115,14,"----",Amber);
            Caption(g,centre,201,11,"RUDDER");
            Track(g,left,224,136,d.Rudder,true);
            g.Line(164,36,1,206,Rail);
            Control(g,36,"PITCH",d.StickPitch,true);
            Control(g,78,"ROLL",d.StickRoll,true);
            Control(g,120,"YAW",d.Rudder,true);
            Control(g,162,"THROTTLE",d.ThrottleCmd,false);
            Control(g,204,"BRAKE",d.Brake,false);
        }

        static void Control(SU57ScreenGrid g, int y, string label, float v, bool centre)
        {
            g.Text(176,y+2,11,label,Label);
            g.Number(278,y,14,4,v*100,Green,sign:centre);
            g.Text(338,y+2,11,"%",Green);
            Track(g,176,y+24,176,v,centre);
        }

        static void Track(SU57ScreenGrid g, int x, int y, int w, float v, bool centre)
        {
            if (!centre)
            {
                g.Frame(x,y,w,12,Scale,1.5f);
                g.Line(x+3,y+3,(w-6)*Clamp(v,0,1),6,Green);
                return;
            }
            g.Line(x+w*.5f-1,y-2,2,4,Green);
            g.Line(x+w*.5f-1,y+10,2,4,Green);
            if (!SU57InstrumentMath.Finite(v)) { g.Line(x,y+4,w,2,Rail); return; }
            float p=(Clamp(v,-1,1)+1)*.5f*(w-6);
            g.Line(x,y+4,p,2,Scale);
            g.Line(x+p,y+2,6,8,White);
            g.Line(x+p+6,y+4,w-6-p,2,Scale);
        }
    }


    /// <summary>Shared glyph, gauge and attitude texture with an LCD fallback alphabet.</summary>
    public static class SU57ScreenFont
    {
        public const char Block = '\u007f', Rule = '~', Dot = '}';
        public const int GlyphCount = 68, CellDotsX = 6, CellDotsY = 9, TexelsPerDot = 4, AtlasCols = 16, AtlasRows = 5;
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
            if (c == '°') return 67;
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

        /// <summary>UV rect of a glyph in a colour tile (half-texel inset; v up).</summary>
        public static void Uv(int glyph, int colour, out float u0, out float v0, out float u1, out float v1)
        {
            float w = AtlasWidth, h = AtlasHeight;
            int cx = glyph % AtlasCols, cy = glyph / AtlasCols;
            float xTop = cx * CellW, yTop = colour * TileH + cy * CellH;
            u0 = (xTop + .5f) / w; u1 = (xTop + CellW - .5f) / w;
            v1 = 1f - (yTop + .5f) / h; v0 = 1f - (yTop + CellH - .5f) / h;
        }

        // One atlas for both screens. Each bank has room for the trilinear filter gutter.
        internal const int Size=1536, GaugeX=384, HorizonX=1312, HorizonY=768, PixelsPerDegree=5;
        public static int AtlasWidth => Size;
        public static int AtlasHeight => Size;

        static void Pixel(byte[] px, int x, int y, int r, int g, int b, int alpha = 255)
        {
            int o = ((Size-1-y)*Size+x)*4;
            px[o] = (byte)r; px[o+1] = (byte)g; px[o+2] = (byte)b; px[o+3] = (byte)alpha;
        }

        static void Tint(byte[] px, int x, int y, int colour, int alpha = 255)
        {
            Pixel(px, x, y, SU57ScreenPages.PaletteR[colour]*alpha/255,
                  SU57ScreenPages.PaletteG[colour]*alpha/255, SU57ScreenPages.PaletteB[colour]*alpha/255, alpha);
        }

        // Monoline paths on an 8 x 12 grid (x,y pairs in hexadecimal, space lifts the pen).
        // Smooth stems remain continuous when the monitor is seen obliquely. The dot face
        // still supplies punctuation not explicitly designed for the glass displays.
        static readonly string[] Digits = {
            "305071828A7B5C3C1B0A021130 4547", "13404C 1C7C", "1320607182840C8C",
            "02206081836445 4565878A6C2C0A", "6C610989", "80000565878A6C1C0B",
            "716020020A2C6C8A87652506", "0080822C", "206082846626040220 2666878A6C2C0A0826",
            "1B3C5C7B8A8260200204266684"
        };
        static readonly string[] Letters = {
            "0C30508C 1878", "0C006082846606 66888A6C0C", "826020020A2C6C8A", "0C005083895C0C",
            "80000C8C 0666", "80000C 0666", "826020020A2C6C8A8646", "000C 808C 0686",
            "1070 404C 1C7C", "808A6C2C0A", "000C 8008 358C", "000C8C", "0C0047808C",
            "0C008C80", "305071828A7B5C3C1B0A021130", "0C006082846606", "2060828A6C2C0A0220 588C",
            "0C006082846606 468C", "82602002042666888A6C2C0A", "0181 414C", "000A2C6C8A80",
            "004C80", "000C478C80", "008C 0C80", "004680 464C", "00800C8C"
        };

        static string PathOf(char c)
        {
            if (c >= '0' && c <= '9') return Digits[c-'0'];
            if (c >= 'A' && c <= 'Z') return Letters[c-'A'];
            switch (c)
            {
                case '/': return "0C80";
                case '%': return "0C80 0020230300 69898C6C69";
                case '-': return "0686";
                case '+': return "0686 424A";
                case '.': return "3B5B5C3C3B";
                case '?': return "02206082844648 4B4C";
                default: return null;
            }
        }

        static int Digit(char c) => c > '9' ? c-'A'+10 : c-'0';

        static int Coverage(int glyph, int x, int y)
        {
            string path = glyph==67 ? "305061635434232130" : PathOf((char)(' '+glyph));
            if (path == null) return DotOn(glyph, x/4, y/4) ? 255 : 0;
            float dist = 10, ax = 0, ay = 0;
            bool drawing = false;
            for (int i = 0; i < path.Length;)
            {
                if (path[i] == ' ') { drawing = false; i++; continue; }
                float bx = 4.5f+1.875f*Digit(path[i++]), by = 5.5f+2.08f*Digit(path[i++]);
                if (drawing)
                {
                    float dx = bx-ax, dy = by-ay, tx = x+.5f-ax, ty = y+.5f-ay;
                    float t = Math.Max(0, Math.Min(1, (tx*dx+ty*dy)/(dx*dx+dy*dy)));
                    tx -= dx*t; ty -= dy*t;
                    dist = Math.Min(dist, tx*tx+ty*ty);
                }
                drawing = true; ax = bx; ay = by;
            }
            return (int)(255*Math.Max(0, Math.Min(1, 2.43-Math.Sqrt(dist))));
        }

        // Seven columns of 96px indicators. Index 101 means no reading, 102 a fault.
        // Compute each angle once so power-up does not rasterise 103 circles every frame.
        internal const int DialSize=96;
        static void Gauges(byte[] px)
        {
            for (int y=0;y<DialSize;y++)
                for (int x=0;x<DialSize;x++)
                {
                    double dx=x-47.5, dy=y-47.5;
                    double r=Math.Sqrt(dx*dx+dy*dy);
                    if (r>45.5) continue;
                    double a=Math.Atan2(dx,-dy)*180/Math.PI;
                    double pct=(a+142)*100/284;
                    bool scale=pct>=-.4 && pct<=100.4;
                    bool major=scale && Math.Abs(pct-25*Math.Round(pct/25))<.8;
                    bool tick=scale && Math.Abs(pct-5*Math.Round(pct/5))<.48;
                    for (int i=0;i<=102;i++)
                    {
                        int col;
                        if (i==102 && r<32 && Math.Abs(Math.Abs(dx)-Math.Abs(dy))<2)
                            col=SU57ScreenPages.Red;
                        else if (i<=100 && (r<4.1 || (r<39 && Math.Abs(pct-i)*r<36)))
                            col=SU57ScreenPages.White;
                        else if (r>=43 || (major && r>35) || (tick && r>39))
                            col=i==102 ? SU57ScreenPages.Red : i==101 ? SU57ScreenPages.Rail :
                                major ? SU57ScreenPages.Green : SU57ScreenPages.Scale;
                        else if (scale && r>=32 && r<=36 && i<=100 && pct<=i)
                            col=SU57ScreenPages.Green;
                        else continue;
                        Tint(px,GaugeX+(i%7)*DialSize+x,(i/7)*DialSize+y,col);
                    }
                }
        }

        static void Attitude(byte[] px)
        {
            // Blue sky and amber earth with compact half-pitch marks. The screen layer
            // clips the disc. Roll and pitch share a single sample transform.
            for(int y=0;y<Size;y++)
            {
                int dy=y-HorizonY;
                int h=Math.Abs(dy);
                for(int x=1088;x<Size;x++)
                {
                    int dx=Math.Abs(x-HorizonX);
                    if (h<2) Pixel(px,x,y,219,231,228);
                    else if (dy<0) Pixel(px,x,y,0,75,166);
                    else Pixel(px,x,y,162,74,0);
                    if (h<17 || h>456) continue;
                    int n=(h+12)/25;
                    bool major=(n&1)==0;
                    if (dx>=14 && dx<(major ? 48 : 27) && Math.Abs(h-n*25)<=1 && (dy<0 || dx%16<11))
                        Pixel(px,x,y,191,204,195);
                }
            }
        }


        public static byte[] BuildAtlas()
        {
            var px = new byte[Size*Size*4];
            for (int gl = 0; gl < GlyphCount; gl++)
                for (int y = 0; y < CellH; y++)
                    for (int x = 0; x < CellW; x++)
                    {
                        int alpha = Coverage(gl, x, y);
                        if (alpha == 0) continue;
                        for (int c = 0; c < SU57ScreenPages.PaletteCount; c++)
                            Tint(px, gl%AtlasCols*CellW+x, c*TileH+gl/AtlasCols*CellH+y, c, alpha);
                    }
            Gauges(px);
            Attitude(px);
            return px;
        }
    }

    public static class SU57ScreenLayout
    {
        public const int MaxQuads = 320, MaxVerts = (MaxQuads+1)*4, MaxIndices = (MaxQuads+1)*6;

        // Reference pitch of a primary 14-unit readout. One letter spans six horizontal dots.
        public static float Pitch(float w, float h) => Math.Min(w/360f, h/250f)*14/6;

        static void ClipCorner(float[] xy,float[] uv,int a,float inset,float scale,SU57ScreenGrid.Tile t)
        {
            xy[a]+=inset*scale;
            uv[a]+=inset*t.Du/t.W;
            uv[a+1]+=inset*t.SkewY/t.W;
        }

        public static int Build(SU57ScreenGrid g, float w, float h, float[] xy, float[] uv, int[] idx, bool backing = false)
        {
            if (g.Count == 0) return 0;
            float s = Math.Min(w/g.Width, h/SU57ScreenGrid.Height);
            float left = -.5f*g.Width*s, top = .5f*SU57ScreenGrid.Height*s;
            int offset = backing ? 1 : 0;
            if (backing)
            {
                SU57ScreenFont.Uv(64,SU57ScreenPages.Black,out float u0,out float v0,out float u1,out float v1);
                for (int i=0; i<4; i++)
                {
                    xy[i*2]=(i<2 ? -.5f : .5f)*w;
                    xy[i*2+1]=(i==1 || i==2 ? .5f : -.5f)*h;
                    uv[i*2]=(u0+u1)*.5f;
                    uv[i*2+1]=(v0+v1)*.5f;
                }
                idx[0]=0; idx[1]=1; idx[2]=2; idx[3]=0; idx[4]=2; idx[5]=3;
            }
            for (int q = offset; q < g.Count+offset; q++)
            {
                var t = g.Tiles[q-offset];
                float x0 = left+t.Left*s, y1 = top-t.Top*s;
                float x1 = left+(t.Left+t.W)*s, y0 = top-(t.Top+t.H)*s;
                int a = q*8;
                xy[a] = x0; xy[a+1] = y0; xy[a+2] = x0; xy[a+3] = y1;
                xy[a+4] = x1; xy[a+5] = y1; xy[a+6] = x1; xy[a+7] = y0;
                uv[a] = t.U+t.SkewX; uv[a+1] = t.V+t.Dv; uv[a+2] = t.U; uv[a+3] = t.V;
                uv[a+4] = t.U+t.Du; uv[a+5] = t.V+t.SkewY;
                uv[a+6] = t.U+t.Du+t.SkewX; uv[a+7] = t.V+t.Dv+t.SkewY;
                // Apply the same corner clipping in position and texture space. UVs
                // stay affine over both triangles even for a rotating and pitched card.
                if (t.TL+t.TR+t.BL+t.BR>0)
                {
                    ClipCorner(xy,uv,a,t.BL,s,t);
                    ClipCorner(xy,uv,a+2,t.TL,s,t);
                    ClipCorner(xy,uv,a+4,-t.TR,s,t);
                    ClipCorner(xy,uv,a+6,-t.BR,s,t);
                }
                int k = q*6, o = q*4;
                idx[k] = o; idx[k+1] = o+1; idx[k+2] = o+2;
                idx[k+3] = o; idx[k+4] = o+2; idx[k+5] = o+3;
            }
            return g.Count+offset;
        }
    }
}
