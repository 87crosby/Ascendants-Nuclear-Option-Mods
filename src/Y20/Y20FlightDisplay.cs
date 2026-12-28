// Y-20 0.1.6 transport displays in the game's own phosphor style. Pure drawing code shared by the game and the offline
// cockpit preview. Each opaque RGBA buffer is bottom-up for Texture2D.SetPixelData.
using System;

namespace Y20Runtime
{
    internal sealed class Y20FlightHistory
    {
        internal struct Sample { internal float Time, East, North, Height; }
        readonly Sample[] samples = new Sample[121];
        int head;
        internal int Count { get; private set; }
        internal Sample Current { get; private set; }
        internal Sample Ago(int n) => samples[(head + samples.Length - n) % samples.Length];
        internal void Clear() { Count = 0; head = 0; }
        internal void Update(float t, float x, float z, float alt)
        {
            if (!Y20FlightDisplay.Finite(x) || !Y20FlightDisplay.Finite(z) || !Y20FlightDisplay.Finite(alt))
            { Clear(); return; }
            if (Count > 0 && (t < Current.Time || t - Current.Time > 3f)) Clear();
            Current = new Sample { Time = t, East = x, North = z, Height = alt };
            if (Count > 0 && t - Ago(0).Time < 1f) return;
            head = (head + 1) % samples.Length;
            samples[head] = Current;
            if (Count < samples.Length) Count++;
        }
    }

    internal sealed class Y20FlightDisplay
    {
        // Layout units and pixels per unit. Hairlines and type are cut at the
        // pixel size, the page layout is independent of it.
        const int S = 2;
        static int Wide(int page) => page==2 ? 288 : page==3 ? 208 : 248;
        static int High(int page) => page==2 ? 240 : page==3 ? 144 : 320;
        internal static int PageWidth(int page) => S*Wide(page);
        internal static int PageHeight(int page) => S*High(page);
        internal readonly int Width, Height;
        readonly int wide, high;
        internal readonly uint[] Pixels;
        readonly char[] number = new char[18];
        int x0, y0, x1, y1;
        const double Rad = Math.PI / 180;
        // Phosphor green on black, as on the game's own cockpit displays. White
        // belongs to needles, pointers and reference marks, yellow-green to fuel.
        // Amber and red only appear on a fault or an exceedance.
        // Color words are ABGR on little-endian desktop players.
        const uint Black = 0xff010100, Panel = 0xff041000, LineColor = 0xff0c5400, Frame = 0xff147c00,
            White = 0xffecf0ec, Sky = 0xff662e00, Earth = 0xff042c5e, Label = 0xff20ac08,
            Green = 0xff30ea18, Muted = 0xff1a8c06, Amber = 0xff0a9eff, Red = 0xff1e2eff,
            Fuel = 0xff0cf6cc;
        static readonly string[] Directions = { "N", "E", "S", "W" };
        static readonly string[] Tanks = { "IN", "MID", "OUT" };

        internal Y20FlightDisplay(int page)
        {
            Width = PageWidth(page);
            Height = PageHeight(page);
            wide = Wide(page); high = High(page);
            Pixels = new uint[Width * Height];
            ResetClip();
        }
        internal static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);
        static int Round(double n) => (int)Math.Round(n);
        static double Wrap(double a) => (a % 360 + 360) % 360;
        static double Limit(double n, double min, double max) => Math.Max(min, Math.Min(max, n));
        static bool GroundTrack(Y20ScreenData d) => d.GroundKmh >= 3 && Finite(d.TrackDeg);
        void Clip(int left, int top, int right, int bottom)
        { x0 = Math.Max(0, S*left); y0 = Math.Max(0, S*top); x1 = Math.Min(Width, S*right); y1 = Math.Min(Height, S*bottom); }
        void ResetClip() => Clip(0, 0, wide, high);
        void Fill(int x, int y, int w, int h, uint c) => Block(S*x, S*y, S*w, S*h, c);
        void Rule(int x, int y, int w) => Block(S*x, S*y, S*w, 2, LineColor);
        void Block(int x, int y, int w, int h, uint c)
        {
            int xe = Math.Min(x + w, x1), ye = Math.Min(y + h, y1);
            x = Math.Max(x, x0);
            if (x >= xe) return;
            for (int j = Math.Max(y, y0); j < ye; j++)
                Array.Fill(Pixels, c, (Height - 1 - j) * Width + x, xe - x);
        }
        void Stroke(int x, int y, int w, int h, uint c)
        {
            const int t=2;
            x*=S; y*=S; w*=S; h*=S;
            Block(x,y,w,t,c); Block(x,y+h-t,w,t,c); Block(x,y,t,h,c); Block(x+w-t,y,t,h,c);
        }
        void Ink(int x, int y, uint c, int alpha)
        {
            if (x < x0 || y < y0 || x >= x1 || y >= y1 || alpha <= 0) return;
            int index = (Height - 1 - y) * Width + x;
            if (alpha >= 255) { Pixels[index] = c; return; }
            uint b = Pixels[index], s = (uint)alpha, t = 256 - s;
            const uint rb = 0xff00ff;
            Pixels[index] = 0xff000000 | ((((c & rb)*s + (b & rb)*t) >> 8) & rb)
                | ((((c & 0xff00)*s + (b & 0xff00)*t) >> 8) & 0xff00);
        }
        void Line(double ax, double ay, double bx, double by, uint color, int thickness = 2)
        {
            ax*=S; ay*=S; bx*=S; by*=S;
            thickness = thickness<3 ? thickness+1 : (thickness*17+5)/10;
            double dx = bx-ax, dy = by-ay;
            // Short history segments frequently span 1.4 px. Rounding down
            // would leave isolated blank columns across the altitude trace.
            int n = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)));
            if (n > 1800 || n < 0) return;
            if (n == 0) { Ink(Round(ax),Round(ay),color,255); return; }
            bool flat = Math.Abs(dx) >= Math.Abs(dy);
            dx /= n; dy /= n;
            for (int k = 0; k <= n; k++, ax += dx, ay += dy)
            {
                int u = (int)Math.Floor((flat ? ax : ay)+.5);
                double f = (flat ? ay : ax) - .5 * (thickness-1);
                int v = (int)Math.Floor(f);
                int frac = (int)((f-v)*255);
                for (int j = 0; j <= thickness; j++)
                    Ink(flat ? u : v+j, flat ? v+j : u, color, j == 0 ? 255-frac : j == thickness ? frac : 255);
            }
        }
        void Radial(int x, int y, double deg, double r1, double r2, uint c, int weight = 2)
        {
            double u = Math.Sin(deg*Rad), v = -Math.Cos(deg*Rad);
            Line(x+r1*u,y+r1*v,x+r2*u,y+r2*v,c,weight);
        }
        void Arc(int x, int y, int r, double a, double b, uint c, int weight = 2)
        {
            double px = x+r*Math.Sin(a*Rad), py = y-r*Math.Cos(a*Rad);
            int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(b-a)/4));
            for (int i=1; i<=n; i++)
            {
                double theta = Rad * (a+(b-a)*i/n);
                double nx=x+r*Math.Sin(theta), ny=y-r*Math.Cos(theta);
                Line(px,py,nx,ny,c,weight); px=nx; py=ny;
            }
        }

        // Original monoline lettering. Cache coverage at each text size once.
        // Coordinates are pairs on a 6 by 9 unit grid. A space lifts the pen.
        static readonly string[] Paths = {
            "105061685919080110 1851", "02303039 0959", "0110506163540969", "0050616354345465685909",
            "5059 50050666", "600004546568591908", "5010010819596865541405", "00606129",
            "105061635414030110 145465685919080514", "6354140301105061685919",
            "090420406469 0565", "0009 005061635404 045465685909", "6150100108195968",
            "0009 004061685909", "60000969 0454", "600009 0454", "61501001081959686535",
            "0009 6069 0464", "0060 3039 0969", "106068591908", "0009 6006 2469", "000969",
            "0900346069", "09006960", "105061685919080110", "09005061635404", "105061685919080110 3669",
            "09005061635404 3469", "615010010314546568591908", "0060 3039", "000819596860",
            "000429496460", "0009346960", "0069 0960", "003460 3439", "00600969"
        };
        static readonly byte[][] Faces = new byte[48][];
        static byte[] Font(int step)
        {
            if (Faces[step] != null) return Faces[step];
            int h = Cap(step);
            var alpha = new byte[42*step*h];
            double weight = Math.Max(1.9, step*.13);
            for (int i=0; i<42; i++)
            {
                string path = i < Paths.Length ? Paths[i] :
                    i==36 ? "0565" : i==37 ? "0565 3139" : i==38 ? "3839" : i==39 ? "0960" :
                    i==40 ? "3233 3738" : "0960 0020220200 4767694947";
                double px=0, py=0;
                bool down=false;
                for (int k=0; k<path.Length;)
                {
                    if (path[k]==' ') { down=false; k++; continue; }
                    double x=(path[k++]-'0')*(step*.84-weight)/6 + (step*.16+weight-1)/2;
                    double y=(path[k++]-'0')*(h-weight)/9 + (weight-1)/2;
                    if (down)
                    {
                        double dx=x-px, dy=y-py, len=Math.Max(.00001,dx*dx+dy*dy);
                        for (int row=0;row<h;row++) for (int col=0;col<step;col++)
                        {
                            double q=Limit(((col-px)*dx+(row-py)*dy)/len,0,1);
                            double ex=col-px-q*dx, ey=row-py-q*dy;
                            double a=Limit(.5+.5*weight-Math.Sqrt(ex*ex+ey*ey),0,1);
                            int p=(i*h+row)*step+col;
                            if (255*a>alpha[p]) alpha[p]=(byte)Round(255*a);
                        }
                    }
                    px=x;py=y;down=true;
                }
            }
            Faces[step]=alpha;
            return alpha;
        }
        static int Cap(int step) => (step*4+1)/3;
        void Glyph(int x,int y,char ch,int step,uint c)
        {
            int g = ch>='0'&&ch<='9' ? ch-'0' : ch>='A'&&ch<='Z' ? 10+ch-'A' :
                ch=='-' ? 36 : ch=='+' ? 37 : ch=='.' ? 38 : ch=='/' ? 39 : ch==':' ? 40 : ch=='%' ? 41 : -1;
            if (g<0) return;
            x*=S; y*=S; step*=S;
            int h=Cap(step), i=g*h*step;
            byte[] alpha=Font(step);
            for (int row=0;row<h;row++) for(int col=0;col<step;col++)
            {
                int a=alpha[i++];
                if (a>0) Ink(x+col,y+row,c,a);
            }
        }
        void Text(int x,int y,string s,int step,uint c)
        {
            x-=s.Length*step/2;
            for(int i=0;i<s.Length;i++) Glyph(x+i*step,y,s[i],step,c);
        }
        void Num(int x,int y,double n,int step,uint c,int decimals=0,bool sign=false,int pad=0)
        {
            if (!Finite(n) || Math.Abs(n)>=1000000) { Text(x,y,"---",step,Muted); return; }
            int v=Round(Math.Abs(n)*(decimals==2 ? 100 : decimals==1 ? 10 : 1));
            int start=number.Length, digits=0;
            do
            {
                if (digits>0 && digits==decimals) number[--start]='.';
                number[--start]=(char)('0'+v%10); v/=10; digits++;
            } while(v>0||digits<=decimals||digits<pad);
            if (sign || n<0) number[--start]=n<0 ? '-' : '+';
            x-=(number.Length-start)*step/2;
            for (int i=start;i<number.Length;i++,x+=step) Glyph(x,y,number[i],step,c);
        }
        void Heading(int x,int y,double deg,int step,uint c) =>
            Num(x,y,Wrap(Math.Round(deg)),step,c,0,false,3);

        internal void Draw(int page, Y20ScreenData d, Y20FlightHistory history, int headingBug, int altitudeBug, int holds=0)
        {
            Array.Fill(Pixels, Black);
            ResetClip();
            if (!d.Valid) return;
            switch (page)
            {
                case 0: case 5: Primary(d, page==5, headingBug, altitudeBug,holds); break;
                case 1: case 4: Compass(d, history, page==4, headingBug); break;
                case 2: Engines(d); break;
                case 3: Systems(d); break;
                case 6: Navigator(d, history); break;
                case 7: Profile(d, history, altitudeBug); break;
            }
            // Clamp samples at the edges of differently proportioned screens
            // must extend the bezel color, never an altitude tape or horizon.
            Fill(0,0,2,high,Black); Fill(wide-2,0,2,high,Black);
        }

        void Primary(Y20ScreenData d,bool copilot,int headingBug,int altitudeBug,int holds)
        {
            // Bank rotates the earth and pitch ladder about the fixed aircraft symbol.
            const int cx=124, cy=138;
            const double pitchScale=3.7;
            double pitch=d.PitchDeg, roll=d.RollDeg;
            bool attitude=Finite(pitch)&&Finite(roll);
            Clip(48,43,200,233);
            if (attitude)
            {
                double u=Math.Cos(roll*Rad), v=Math.Sin(roll*Rad), shift=Limit(pitch,-46,46)*pitchScale;
                for (int py=43*S;py<233*S;py++)
                {
                    double edge=shift-u*((py+.5)/S-cy);
                    int cut=Math.Abs(v)<.00001 ? (edge>=0 ? 200*S : 48*S) : Round(Limit((cx+edge/v)*S,48*S,200*S));
                    Block(48*S,py,cut-48*S,1,v<-.00001 ? Earth : Sky);
                    Block(cut,py,200*S-cut,1,v<-.00001 ? Sky : Earth);
                }
                Clip(48,80,200,225);
                for (int i=-80; i<=80; i+=5)
                {
                    double h=shift-i*pitchScale;
                    if (Math.Abs(h)>125) continue;
                    double x=cx+v*h,y=cy+u*h;
                    if (i==0) Line(x-u*138,y+v*138,x+u*138,y-v*138,White,3);
                    else
                    {
                        double r=i%10==0 ? 22 : 11;
                        Line(x-u*r,y+v*r,x+u*r,y-v*r,White);
                        if (r>15)
                        {
                            for (int side=-1;side<=1;side+=2)
                            {
                                int labelX=Round(x+side*u*34), labelY=Round(y-side*v*34);
                                if(labelY<83 || labelY>209 || labelX<59 || labelX>189 ||
                                    (labelY>120 && labelY<159)) continue;
                                Num(labelX,labelY-5,Math.Abs(i),8,White);
                            }
                        }
                    }
                }
                Clip(48,43,200,233);
                Arc(cx,124,69,-63,63,White,1);
                for (int i=-60;i<=60;i+=10)
                    Radial(cx,124,i,69,i%30==0 ? 77 : 73,White);
                Radial(cx,124,Limit(roll,-65,65),59,71,White,5);
                // The flight path cue is the actual velocity direction relative
                // to the nose. Suppress it at taxi speed or outside the window.
                if (d.GroundKmh>40 && GroundTrack(d) && Finite(d.ClimbMs) && Finite(d.HeadingDeg))
                {
                    double drift=Wrap(d.TrackDeg-d.HeadingDeg+180)-180;
                    double climb=Math.Atan2(d.ClimbMs,d.GroundKmh/3.6)/Rad;
                    double fx=cx+pitchScale*(drift*u+(pitch-climb)*v);
                    double fy=cy+pitchScale*((pitch-climb)*u-drift*v);
                    if(fx>87 && fx<161 && fy>88 && fy<201 && Math.Abs(fy-cy)>19)
                    {
                        Arc(Round(fx),Round(fy),6,0,360,Green);
                        Line(fx-12,fy,fx-6,fy,Green); Line(fx+6,fy,fx+12,fy,Green);
                        Line(fx,fy-6,fx,fy-11,Green);
                    }
                }
                // Outlined waterline remains legible over both sky and ground.
                for(int side=-1;side<=1;side+=2)
                {
                    Line(cx+side*54,cy,cx+side*21,cy,Black,8);
                    Line(cx+side*21,cy,cx+side*21,cy+10,Black,8);
                    Line(cx+side*53,cy,cx+side*21,cy,White,4);
                    Line(cx+side*21,cy,cx+side*21,cy+9,White,4);
                }
                Fill(cx-5,cy-5,11,11,Black); Fill(cx-3,cy-3,7,7,White);
            }
            else Text(cx,cy-9,"ATT",14,Red);
            ResetClip();
            Text(29,12,"KM/H",10,Label); Text(222,12,"ALT M",9,Label);
            Heading(cx,8,d.HeadingDeg,19,Green);
            Text(74,16,"HDG",8,Muted);
            if (headingBug>=0) Heading(173,15,headingBug,10,White);
            Tape(false,d.SpeedKmh,-1); Tape(true,d.AltM,altitudeBug);
            if (altitudeBug>=0)
            {
                Fill(182,213,64,20,Panel);
                Num(214,217,altitudeBug,10,White);
            }
            Rule(8,240,232);
            Text(42,250,"AGL M",9,Label); Text(124,250,"V/S M/S",9,Label);
            Text(208,250,copilot?"LOAD G":"MACH",9,Label);
            Num(42,268,d.RadarAltM>=0?d.RadarAltM:double.NaN,13,Green);
            Num(124,268,d.ClimbMs,13,Green,1,true);
            Num(208,268,copilot?d.G:d.Mach,13,Green,copilot?1:2,copilot);
            Text(49,298,d.Gear==1?"GEAR DN":d.Gear==2?"GEAR MOV":"GEAR UP",9,d.Gear==1?Green:d.Gear==2?White:Muted);
            Text(115,298,"BANK",9,Label); Num(161,298,d.RollDeg,9,Green,0,true);
            if (holds!=0)
            {
                Fill(178,294,66,19,Panel);
                Text(211,298,holds==3?"AP H+A":holds==1?"AP HDG":"AP ALT",10,Green);
            }
            else Text(215,298,copilot?"COP":"CMD",9,Muted);
        }
        void Tape(bool altitude,double value,int bug)
        {
            int left=altitude?200:0;
            Fill(left,43,48,190,Panel); Stroke(left,43,48,190,LineColor);
            Clip(left,43,left+48,233);
            int jump=altitude?100:20;
            if (Finite(value))
            {
                int first=Round(value/jump);
                for(int k=-6;k<=6;k++)
                {
                    int tick=(first+k)*jump;
                    if (!altitude && tick<0) continue;
                    int y=138+Round((value-tick)*18/jump);
                    bool major=(first+k)%2==0;
                    Fill(altitude?200:major?39:43,y,major?9:5,2,Muted);
                    if(major && y>49 && y<226 && Math.Abs(y-138)>24 && (!altitude || bug<0 || y<207))
                        Num(altitude?227:20,y-5,tick,altitude&&Math.Abs(tick)>=10000?7:8,Label);
                }
                if(altitude && bug>=0)
                {
                    int y=Round(Limit(138+(value-bug)*18/jump,45,230));
                    Fill(200,y-2,21,4,White);
                }
            }
            ResetClip();
            int x=altitude?175:4;
            Fill(x,121,69,35,Black); Stroke(x,121,69,35,Frame);
            Num(x+35,128,value,Math.Abs(value)>=9999?12:15,Green);
        }

        void Compass(Y20ScreenData d,Y20FlightHistory history,bool northUp,int headingBug)
        {
            const int x=124,y=144;
            Text(40,10,northUp?"N UP":"HDG UP",10,Label);
            Heading(x,7,d.HeadingDeg,17,Green);
            if (headingBug>=0) Heading(206,10,headingBug,11,White);
            else Text(207,10,"HDG",10,Muted);
            if (Finite(d.HeadingDeg))
            {
                double refDeg=northUp?0:d.HeadingDeg;
                Arc(x,y,104,0,360,Muted,1);
                Arc(x,y,68,0,360,LineColor,1);
                Arc(x,y,35,0,360,LineColor,1);
                for(int i=0;i<360;i+=5)
                {
                    double a=i-refDeg;
                    Radial(x,y,a,i%30==0?91:i%10==0?96:100,104,i%10==0?White:Muted,i%10==0?2:1);
                    if(i%30!=0) continue;
                    int xx=Round(x+80*Math.Sin(a*Rad)), yy=Round(y-80*Math.Cos(a*Rad));
                    if(i%90==0) Text(xx,yy-8,Directions[i/90],12,i==0?White:Green);
                    else Num(xx,yy-6,i/10,9,Muted);
                }
                if(headingBug>=0)
                {
                    Radial(x,y,headingBug-refDeg,90,111,White,5);
                    Arc(x,y,107,headingBug-refDeg-4,headingBug-refDeg+4,White,3);
                }
                if(northUp && history.Count>0)
                {
                    // Two minutes of actual ground track. Outer ring = 40 km.
                    var previous=history.Current;
                    double px=x,py=y;
                    for(int i=0;i<history.Count;i++)
                    {
                        var sample=history.Ago(i);
                        if (previous.Time-sample.Time>120) break;
                        double nx=x+(sample.East-previous.East)*.0026,ny=y-(sample.North-previous.North)*.0026;
                        if((nx-x)*(nx-x)+(ny-y)*(ny-y)>104*104) break;
                        Line(px,py,nx,ny,Green,3);
                        px=nx;py=ny;
                    }
                    Text(35,231,"40KM",9,Label);
                }
                if(GroundTrack(d))
                {
                    double a=d.TrackDeg-refDeg;
                    for(int k=21;k<88;k+=13) Radial(x,y,a,k,k+7,Green);
                    Radial(x,y,a,93,108,Green,4);
                }
                double dir=(d.HeadingDeg-refDeg)*Rad,u=Math.Cos(dir),v=Math.Sin(dir);
                Line(x-12*v,y+12*u,x+17*v,y-17*u,White,4);
                Line(x-16*u+3*v,y-16*v-3*u,x+16*u+3*v,y+16*v-3*u,White,4);
                Line(x-6*u-10*v,y-6*v+10*u,x+6*u-10*v,y+6*v+10*u,White,3);
            }
            Rule(8,257,232);
            Text(40,266,"TRK",10,Label); Text(x,266,"GS KM/H",9,Label);
            Text(208,266,"DRIFT",10,Label);
            Heading(40,285,GroundTrack(d)?d.TrackDeg:double.NaN,15,Green);
            Num(x,285,d.GroundKmh,15,Green);
            Num(208,285,GroundTrack(d)?Wrap(d.TrackDeg-d.HeadingDeg+180)-180:double.NaN,13,Green,0,true);
        }
        void Engines(Y20ScreenData d)
        {
            Text(60,10,"FAN RPM %",10,Label);
            Text(202,10,"THRUST %",10,Label);
            Rule(8,31,272);
            for(int i=0;i<4;i++)
            {
                int x=39+i*70;
                bool ok=d.EngValid[i] && !d.EngFail[i] && d.DiscValid[2*i];
                double rpm=ok?100*d.DiscRpm[2*i]:double.NaN;
                Num(x,41,i+1,10,Green);
                Arc(x,93,26,-134,134,LineColor,4);
                for(int k=0;k<=10;k++) Radial(x,93,-134+26.8*k,29,k%5==0?33:31,k==10?White:Frame,1);
                if(Finite(rpm))
                {
                    double end=-134+268*Limit(rpm/100,0,1);
                    Arc(x,93,26,-134,end,rpm>100?Amber:Green,4);
                    Radial(x,93,end,17,30,White,3);
                }
                Num(x,86,rpm,11,ok?Green:Red);
                double power=ok && Finite(d.EngPower[i]) ? Limit(d.EngPower[i],0,1) : double.NaN;
                Fill(x-24,126,48,7,LineColor);
                if (Finite(power)) Fill(x-24,126,Round(power*48),7,Green);
                Num(x,140,100*power,12,Green);
                string state=d.EngFail[i]?"FAIL":!ok||!Finite(rpm)?"---":d.Reversed[i]?"REV":rpm<1?"STOP":"RUN";
                Text(x,166,state,10,d.EngFail[i]?Red:!ok||!Finite(rpm)||rpm<1?Muted:d.Reversed[i]?White:Green);
            }
            for(int i=0;i<4;i++) Stroke(6+i*70,36,66,148,LineColor);
            Stroke(6,196,134,30,LineColor); Stroke(146,196,136,30,LineColor);
            Text(48,207,"KG/H",10,Label); Num(105,205,d.FuelFlowKgH,11,Green);
            Text(184,207,"FUEL T",9,Label); Num(243,205,d.FuelKg/1000,12,Fuel,1);
        }

        void Systems(Y20ScreenData d)
        {
            Text(33,9,"FUEL T",9,Label); Num(104,6,d.FuelKg/1000,15,Fuel,1);
            Num(161,9,d.FuelFraction*100,11,Fuel); Text(188,9,"%",10,Muted);
            Rule(9,32,190);
            // This airframe has three wing groups. The reserved fuselage group is empty.
            for (int i=1;i<=3;i++)
            {
                int y=41+(i-1)*21;
                Text(25,y,Tanks[i-1],9,Muted);
                double kg=d.FuelGroupsValid && d.FuelGroupCapKg[i]>0?d.FuelGroupKg[i]:double.NaN;
                Stroke(48,y+1,87,10,Frame);
                if(Finite(kg)) Fill(48,y+1,Round(87*Limit(kg/d.FuelGroupCapKg[i],0,1)),10,Fuel);
                Num(170,y-1,kg/1000,10,Fuel,1);
            }
            Rule(9,104,190);
            Text(34,115,d.Gear==1?"GEAR DN":d.Gear==2?"MOVING":"GEAR UP",8,d.Gear==1?Green:d.Gear==2?White:Muted);
            Text(108,115,d.BayDoors==1?"BAY OPEN":d.BayDoors==0?"BAY SHUT":d.BayDoors==2?"BAY MOV":"BAY ---",8,
                d.BayDoors>0?White:Muted);
            Text(161,115,"REV",8,Label);
            if(d.BayRounds>=0) Num(189,114,d.BayRounds,9,d.BayRounds>0?Green:White);
            else Text(189,115,"-",9,Muted);
        }

        void Navigator(Y20ScreenData d,Y20FlightHistory history)
        {
            Text(124,12,"GROUND TRACK",11,Label);
            Rule(10,39,228);
            Text(62,52,"TRK",10,Muted); Text(186,52,"GS KM/H",10,Muted);
            Heading(62,72,GroundTrack(d)?d.TrackDeg:double.NaN,19,Green);
            Num(186,72,d.GroundKmh,19,Green);
            Stroke(10,112,228,93,Frame);
            Text(124,121,"WORLD POS / KM",9,Label);
            Text(36,146,"X",12,Muted); Text(36,175,"Z",12,Muted);
            Num(135,144,history.Count>0?history.Current.East/1000:double.NaN,13,Green,2,true);
            Num(135,173,history.Count>0?history.Current.North/1000:double.NaN,13,Green,2,true);
            Text(61,221,"FUEL T",10,Label); Text(183,221,"KG/H",10,Label);
            Num(61,242,d.FuelKg/1000,14,Fuel,1);
            Num(183,242,d.FuelFlowKgH,14,Green);
            Rule(10,273,228);
            Text(58,287,"EST HRS",10,Muted);
            double endurance=d.FuelFlowKgH>1?d.FuelKg/d.FuelFlowKgH:double.NaN;
            Num(179,284,endurance<100?endurance:double.NaN,14,Green,1);
        }

        void Profile(Y20ScreenData d,Y20FlightHistory history,int altitudeBug)
        {
            Text(124,12,"VERTICAL PROFILE",10,Label);
            Text(58,45,"ALT M",10,Muted); Text(189,45,"V/S M/S",9,Muted);
            Num(58,65,d.AltM,16,Green);
            Num(189,65,d.ClimbMs,14,Green,1,true);
            Stroke(57,105,179,126,Frame);
            for(int t=0;t<5;t++) Fill(59+43*t,105,1,126,LineColor);
            for(int k=0;k<3;k++) Fill(57,111+56*k,179,1,LineColor);
            double span=250;
            for(int i=0;i<history.Count;i++) span=Math.Max(span,Math.Abs(history.Ago(i).Height-d.AltM));
            span=Math.Ceiling(span/250)*250;
            if (Finite(d.AltM))
            {
                Clip(57,105,236,231);
                if(altitudeBug>=0 && Math.Abs(altitudeBug-d.AltM)<=span)
                    Fill(12,167+Round((d.AltM-altitudeBug)*56/span),224,2,White);
                double x=231,y=167;
                for (int i=0;i<history.Count;i++)
                {
                    var entry=history.Ago(i);
                    double age=history.Current.Time-entry.Time;
                    double nx=231-(172.0/120)*age,ny=167+(d.AltM-entry.Height)*56/span;
                    Line(x,y,nx,ny,Green,3);
                    x=nx; y=ny;
                }
                Fill(226,164,9,7,White);
                ResetClip();
                Num(30,106,d.AltM+span,9,Muted);
                Num(30,161,d.AltM,9,Green);
                Num(30,217,d.AltM-span,9,Muted);
            }
            Text(59,241,"-120S",8,Muted); Text(145,241,"-60S",8,Muted); Text(219,241,"NOW",8,Label);
            Text(49,267,"AGL M",10,Label); Text(161,267,"GS KM/H",10,Label);
            Num(49,287,d.RadarAltM>=0?d.RadarAltM:double.NaN,13,Green); Num(161,287,d.GroundKmh,13,Green);
        }
    }
}
