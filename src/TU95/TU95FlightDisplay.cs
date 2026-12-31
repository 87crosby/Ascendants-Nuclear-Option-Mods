// Tu-95 cockpit displays: green phosphor on black, like the game's own cockpit screens. Pure drawing code shared by the
// game and the offline preview; the drawing core comes from the Il-76. The opaque RGBA buffer is bottom-up for Texture2D.SetPixelData.
using System;

namespace TU95Runtime
{
    internal sealed class TU95FlightDisplay
    {
        internal static int PageWidth(int kind) => kind==TU95ScreenPages.Engine ? 288 : kind==TU95ScreenPages.Sys ? 208 : 248;
        internal static int PageHeight(int kind) => kind==TU95ScreenPages.Engine ? 240 : kind==TU95ScreenPages.Sys ? 144 : 320;
        internal readonly int Width, Height;
        internal readonly uint[] Pixels;
        readonly char[] number = new char[18];
        int x0, y0, x1, y1;
        const double Rad = Math.PI / 180;
        // Color words are ABGR on little-endian desktop players.
        // Phosphor green on black, like the game's own cockpit screens. White belongs to needles,
        // pointers and the airframe drawing, yellow to fuel and settings, amber and red to faults.
        const uint Black = 0xff010100, Panel = 0xff051e00, LineColor = 0xff147c00,
            White = 0xffecf0ec, Sky = 0xff8a5a1c, Earth = 0xff1e3c5c, Blue = 0xff26b40c,
            Green = 0xff36f020, Muted = 0xff1f9608, Amber = 0xff0a9eff, Red = 0xff1e2eff,
            Yellow = 0xff0cf6cc;
        static readonly string[] Directions = { "N", "E", "S", "W" };

        internal TU95FlightDisplay(int page)
        {
            Width = PageWidth(page);
            Height = PageHeight(page);
            Pixels = new uint[Width * Height];
            ResetClip();
        }
        internal static bool Finite(double n) => !double.IsNaN(n) && !double.IsInfinity(n);
        static int Round(double n) => (int)Math.Round(n);
        static double Wrap(double a) => (a % 360 + 360) % 360;
        static double Limit(double n, double min, double max) => Math.Max(min, Math.Min(max, n));
        static bool GroundTrack(TU95ScreenData d) => d.GroundKmh >= 3 && Finite(d.TrackDeg);
        void Clip(int left, int top, int right, int bottom)
        { x0 = Math.Max(0, left); y0 = Math.Max(0, top); x1 = Math.Min(Width, right); y1 = Math.Min(Height, bottom); }
        void ResetClip() => Clip(0, 0, Width, Height);
        void Fill(int x, int y, int w, int h, uint c)
        {
            int xe = Math.Min(x + w, x1), ye = Math.Min(y + h, y1);
            x = Math.Max(x, x0);
            if (x >= xe) return;
            for (int j = Math.Max(y, y0); j < ye; j++)
                Array.Fill(Pixels, c, (Height - 1 - j) * Width + x, xe - x);
        }
        void Stroke(int x, int y, int w, int h, uint c)
        {
            Fill(x,y,w,2,c); Fill(x,y+h-2,w,2,c); Fill(x,y,2,h,c); Fill(x+w-2,y,2,h,c);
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
            double dx = bx-ax, dy = by-ay;
            // Rounding down would leave isolated blank columns in short strokes.
            int n = (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)));
            if (n > 1800 || n < 0) return;
            if (n == 0) { Ink(Round(ax),Round(ay),color,255); return; }
            bool flat = Math.Abs(dx) >= Math.Abs(dy);
            dx /= n; dy /= n;
            for (int k = 0; k <= n; k++, ax += dx, ay += dy)
            {
                int u = Round(flat ? ax : ay);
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
            int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(b-a)/6));
            for (int i=1; i<=n; i++)
            {
                double theta = Rad * (a+(b-a)*i/n);
                double nx=x+r*Math.Sin(theta), ny=y-r*Math.Cos(theta);
                Line(px,py,nx,ny,c,weight); px=nx; py=ny;
            }
        }

        // Tu-95 planform in fuselage lengths, x right and y aft of the middle. One side, mirrored when drawn.
        static readonly double[][] Planform = {
            new[] { 0,-.5, .022,-.485, .030,-.44, .030,-.15, .505,.150, .505,.193, .17,.070, .030,.048, .028,.30, .014,.46, 0,.5 },
            new[] { .024,.345, .150,.425, .150,.462, .016,.440 },
            new[] { .114,-.095, .114,-.165, .142,-.165, .142,-.079 }, new[] { .243,-.015, .243,-.085, .271,-.085, .271,.003 },
            new[] { .070,-.170, .186,-.170 }, new[] { .199,-.090, .315,-.090 }
        };
        void Airframe(double x,double y,double length,double turn,uint c,int weight,int parts=6)
        {
            double u=Math.Cos(turn*Rad)*length, v=Math.Sin(turn*Rad)*length;
            for (int side=-1;side<=1;side+=2)
            for (int k=0;k<parts;k++)
            {
                double[] q=Planform[k];
                for (int i=2;i<q.Length;i+=2)
                {
                    double a=side*q[i-2], b=q[i-1], e=side*q[i], f=q[i+1];
                    Line(x+a*u-b*v, y+a*v+b*u, x+e*u-f*v, y+e*v+f*u, c, weight);
                }
            }
        }

        // Original monoline lettering. Cache coverage at each text size once.
        // Coordinates are pairs on a 6 by 9 unit grid. A space lifts the pen.
        static readonly string[] Paths = {
            "105061685919080110 1752", "02303039 0959", "0110506163540969", "0050616354345465685909",
            "5059 50050666", "600004546568591908", "5010010819596865541405", "00606129",
            "105061635414030110 145465685919080514", "6354140301105061685919",
            "090420406469 0565", "0009 005061635404 045465685909", "6150100108195968",
            "0009 004061685909", "60000969 0454", "600009 0454", "61501001081959686535",
            "0009 6069 0464", "0060 3039 0969", "106068591908", "0009 6006 2469", "000969",
            "0900346069", "09006960", "105061685919080110", "09005061635404", "105061685919080110 3669",
            "09005061635404 3469", "615010010314546568591908", "0060 3039", "000819596860",
            "000429496460", "0009346960", "0069 0960", "003460 3439", "00600969"
        };
        static readonly byte[][] Faces = new byte[24][];
        static byte[] Font(int step)
        {
            if (Faces[step] != null) return Faces[step];
            int h = Cap(step);
            var alpha = new byte[42*step*h];
            double weight = Math.Max(1.65, step*.165);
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
                    double x=(path[k++]-'0')*(step-weight-1.2)/6 + (weight-.4)/2;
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

        internal void Draw(int kind, bool copilot, TU95ScreenData d)
        {
            Array.Fill(Pixels, Black);
            ResetClip();
            if (!d.Valid) return;
            switch (kind)
            {
                case TU95ScreenPages.Pfd: Primary(d, copilot); break;
                case TU95ScreenPages.Nd: Compass(d); break;
                case TU95ScreenPages.Engine: Engines(d); break;
                case TU95ScreenPages.Sys: Systems(d); break;
            }
            // The page edge stays dark, so a clamped sample never smears a tape or the horizon over the bezel.
            Fill(0,0,2,Height,Black); Fill(Width-2,0,2,Height,Black);
        }

        void Primary(TU95ScreenData d,bool copilot)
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
                for (int y=43;y<233;y++)
                {
                    double edge=shift-u*(y-cy);
                    int cut=Math.Abs(v)<.00001 ? (edge>=0 ? 200 : 48) : Round(Limit(cx+edge/v,48,200));
                    Fill(48,y,cut-48,1,v<-.00001 ? Earth : Sky);
                    Fill(cut,y,200-cut,1,v<-.00001 ? Sky : Earth);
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
                    Line(cx+side*53,cy,cx+side*21,cy,White,3);
                    Line(cx+side*21,cy,cx+side*21,cy+9,White,3);
                }
                Fill(cx-5,cy-5,11,11,Black); Fill(cx-3,cy-3,7,7,White);
            }
            else Text(cx,cy-9,"ATT",14,Red);
            ResetClip();
            Text(29,12,"KM/H",10,Blue); Text(222,12,"ALT M",9,Blue);
            Heading(cx,8,d.HeadingDeg,19,Green);
            Text(74,16,"HDG",8,Muted);
            Tape(false,d.SpeedKmh); Tape(true,d.AltM);
            Fill(8,240,232,2,LineColor);
            Text(42,250,"AGL M",9,Blue); Text(124,250,"V/S M/S",9,Blue); Text(208,250,"MACH",9,Blue);
            Num(42,268,d.RadarAltM>=0?d.RadarAltM:double.NaN,13,d.RadarAltM<100?Amber:Green);
            Num(124,268,d.ClimbMs,13,d.ClimbMs<-30?Amber:Green,1,true);
            Num(208,268,d.Mach,13,Green,2);
            // Sinking close to the ground with the wheels up.
            if (d.Gear==0 && d.RadarAltM<150 && d.ClimbMs<-2) { Fill(12,294,74,19,Red); Text(49,298,"GEAR UP",10,Black); }
            else Text(49,298,d.Gear==1?"GEAR DN":d.Gear==2?"GEAR MOV":"GEAR UP",9,d.Gear==1?Green:d.Gear==2?Amber:Muted);
            Text(96,298,"G",9,Blue); Num(121,298,d.G,9,d.G>2.5f||d.G<-.5f?Amber:Green,1,true);
            Text(155,298,"MAX",8,Blue); Num(187,298,d.GMax,9,Muted,1);
            Text(225,298,copilot?"COP":"CMD",9,Muted);
        }
        void Tape(bool altitude,double value)
        {
            int left=altitude?200:0;
            Fill(left,43,48,190,Panel);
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
                    if(major && y>49 && y<226 && Math.Abs(y-138)>24)
                        Num(altitude?227:20,y-5,tick,altitude&&Math.Abs(tick)>=10000?7:8,Green);
                }
            }
            ResetClip();
            int x=altitude?175:4;
            Fill(x,121,69,35,Black); Stroke(x,121,69,35,Green);
            Num(x+35,128,value,Math.Abs(value)>=9999?12:15,Green);
        }

        // Heading up, own aircraft in the middle. The outer ring is the map range, picked so that the selected target fits.
        void Compass(TU95ScreenData d)
        {
            const int x=124,y=144;
            float range=TU95ScreenPages.MapRangeKm(d.NavValid,d.NavRangeKm);
            Text(36,5,"TRK",8,Blue); Heading(36,20,GroundTrack(d)?d.TrackDeg:double.NaN,12,Green);
            Heading(x,11,d.HeadingDeg,17,Green);
            Text(210,5,"GS KM/H",8,Blue); Num(210,20,d.GroundKmh,12,Green);
            if (Finite(d.HeadingDeg))
            {
                Arc(x,y,104,0,360,Muted,1);
                Arc(x,y,52,0,360,LineColor,1);
                for(int i=0;i<360;i+=5)
                {
                    double a=i-d.HeadingDeg;
                    Radial(x,y,a,i%30==0?91:i%10==0?96:100,104,i%10==0?White:Muted,i%10==0?2:1);
                    if(i%30!=0) continue;
                    int xx=Round(x+80*Math.Sin(a*Rad)), yy=Round(y-80*Math.Cos(a*Rad));
                    if(i%90==0) Text(xx,yy-8,Directions[i/90],12,i==0?White:Green);
                    else Num(xx,yy-6,i/10,9,Muted);
                }
                if(GroundTrack(d))
                {
                    double a=d.TrackDeg-d.HeadingDeg;
                    for(int k=21;k<72;k+=13) Radial(x,y,a,k,k+7,Green);
                    Radial(x,y,a,93,108,Green,4);
                }
                Airframe(x,y,38,0,White,2,2);
                if(d.NavValid && Finite(d.NavRangeKm) && Finite(d.NavBearingDeg))
                {
                    // A target beyond the largest range stays on the ring in amber.
                    double a=d.NavBearingDeg-d.HeadingDeg, r=104*Math.Min(1,d.NavRangeKm/range);
                    double tx=x+r*Math.Sin(a*Rad), ty=y-r*Math.Cos(a*Rad);
                    uint c=d.NavRangeKm>range?Amber:Yellow;
                    Radial(x,y,a,104,113,c,5);
                    Line(tx,ty-9,tx+9,ty,c); Line(tx+9,ty,tx,ty+9,c); Line(tx,ty+9,tx-9,ty,c); Line(tx-9,ty,tx,ty-9,c);
                    Fill(Round(tx)-1,Round(ty)-1,3,3,c);
                }
            }
            Num(24,226,range,9,Green); Text(24,241,"KM",8,Blue);
            Text(222,241,"HDG UP",7,Muted);
            Fill(8,257,232,2,LineColor);
            Text(40,266,"TGT BRG",9,Blue); Text(x,266,"KM",10,Blue); Text(208,266,"ETE",10,Blue);
            Heading(40,285,d.NavValid?d.NavBearingDeg:double.NaN,15,Yellow);
            Num(x,285,d.NavValid?d.NavRangeKm:double.NaN,15,Yellow,d.NavRangeKm<100?1:0);
            Clock(208,285,d.NavValid?TU95CockpitLogic.EnrouteMinutes(d.NavRangeKm,d.GroundKmh):float.NaN,15,Green);
        }
        // Hours and minutes.
        void Clock(int x,int y,float minutes,int step,uint c)
        {
            if (!Finite(minutes) || minutes<0 || minutes>=6000) { Text(x,y,"-:--",step,Muted); return; }
            int m=Round(minutes), h=m/60;
            x-=(h>9?5:4)*step/2;
            if (h>9) { Glyph(x,y,(char)('0'+h/10),step,c); x+=step; }
            Glyph(x,y,(char)('0'+h%10),step,c); Glyph(x+step,y,':',step,c);
            Glyph(x+2*step,y,(char)('0'+m%60/10),step,c); Glyph(x+3*step,y,(char)('0'+m%10),step,c);
        }
        // Each engine turns two propellers: the white needle is the front one, the green needle the rear one.
        void Engines(TU95ScreenData d)
        {
            Text(76,9,"PROP RPM %",10,Green);
            Text(216,10,"THR %",9,Blue); Num(260,8,100*d.Throttle,12,Green);
            Fill(8,30,272,2,LineColor);
            Text(17,107,"RPM",8,Blue); Text(17,136,"PWR",8,Blue); Text(17,153,"TQ",8,Blue); Text(17,170,"T/H",8,Blue);
            for(int i=0;i<4;i++)
            {
                int x=65+i*62; const int y=70;
                bool ok=d.EngValid[i] && !d.EngFail[i];
                Arc(x,y,27,-140,140,Muted,2);
                for (int k=0;k<=10;k++) Radial(x,y,-140+28*k,k%5==0?20:23,27,k==10?Red:Green,k%5==0?2:1);
                Num(x-25,38,i+1,9,Blue);
                for (int j=1;j>=0;j--)
                {
                    int k=2*i+j; bool on=ok && d.DiscValid[k];
                    double rpm=on?100*d.DiscRpm[k]:double.NaN, torque=on?100*d.DiscTorque[k]:double.NaN;
                    if(Finite(rpm)) Radial(x,y,-140+280*Limit(rpm/100,0,1.04),0,j==0?25:18,j==0?White:Green,j==0?3:4);
                    int px=x+(j==0?-15:15);
                    Num(px,106,rpm,9,rpm>105?Amber:Green);
                    Num(px,152,torque,9,torque>110?Amber:Green);
                }
                Fill(x-2,y-2,5,5,White);
                double power=ok && Finite(d.EngPower[i]) ? Limit(d.EngPower[i],0,1) : double.NaN;
                Stroke(x-26,122,52,9,Muted);
                if (Finite(power)) Fill(x-24,124,Round(power*48),5,Green);
                Num(x,135,100*power,10,Green);
                Num(x,169,ok?d.EngFuelFlowKgH[i]/1000:double.NaN,9,Green,1);
                string state=d.EngFail[i]?"FAIL":!d.EngValid[i]?"OFF":d.Feathered[i]?"FTHR":"RUN";
                Text(x,185,state,10,d.EngFail[i]?Red:!d.EngValid[i]?Muted:d.Feathered[i]?Amber:Green);
            }
            Fill(9,203,270,2,LineColor);
            Text(19,215,"T/H",9,Blue); Num(60,213,d.FuelFlowKgH/1000,11,Green,1);
            Text(116,215,"FUEL T",9,Blue); Num(170,213,d.FuelKg/1000,11,d.FuelFraction<.1f?Red:d.FuelFraction<.2f?Amber:Yellow,1);
            Text(217,215,"END",9,Blue); Clock(258,213,TU95CockpitLogic.EnduranceMinutes(d.FuelKg,d.FuelFlowKgH),11,Green);
        }

        void Systems(TU95ScreenData d)
        {
            // Group 0 lies in the fuselage, groups 1 to 3 fill their stretch of both wings, inboard to outboard.
            const int px=52, py=52, size=90;
            Text(118,9,"FUEL T",8,Blue);
            Num(176,6,d.FuelKg/1000,12,d.FuelFraction<.1f?Red:d.FuelFraction<.2f?Amber:Yellow,1);
            Fill(107,25,92,1,LineColor);
            for (int i=0;i<TU95ScreenData.FuelGroups;i++)
            {
                double kg=d.FuelGroupsValid && d.FuelGroupCapKg[i]>0?d.FuelGroupKg[i]:double.NaN;
                double part=Finite(kg)?Limit(kg/d.FuelGroupCapKg[i],0,1):0;
                uint c=part<.1?Red:part<.2?Amber:Yellow;
                if (i==0) { Fill(px-1,py-26,3,34,LineColor); int h=Round(34*part); Fill(px-1,py+8-h,3,h,c); }
                else for (int side=-1;side<=1;side+=2)
                {
                    double from=.065+.145*(i-1), reach=.125;
                    double ax=px+side*from*size, ay=py+(-.052+.445*(from-.03))*size;
                    double bx=px+side*(from+reach)*size, by=ay+.445*reach*size;
                    Line(ax,ay,bx,by,LineColor,3);
                    if (part>.02) Line(ax,ay,ax+(bx-ax)*part,ay+(by-ay)*part,c,3);
                }
                Text(125,33+i*17,TU95Names.FuelGroupNames[i],8,Blue);
                Num(178,32+i*17,kg/1000,10,Finite(kg)?c:Muted,1);
            }
            Airframe(px,py,size,0,White,1);
            Fill(9,103,190,1,LineColor);
            Text(36,110,d.Gear==1?"GEAR DN":d.Gear==2?"GEAR MOV":"GEAR UP",8,d.Gear==1?Green:d.Gear==2?Amber:Muted);
            Text(106,110,d.BayDoors==1?"BAY OPEN":d.BayDoors==0?"BAY SHUT":d.BayDoors==2?"BAY MOVE":"BAY ---",8,d.BayDoors>0?Amber:Muted);
            Text(163,110,"DRUM",8,Blue);
            if(d.BayRounds>=0) Num(191,109,d.BayRounds,9,d.BayRounds>0?Green:Muted); else Text(191,109,"-",9,Muted);
            if(d.FuelFraction<.2f) Text(104,126,d.FuelFraction<.1f?"FUEL LOW":"BINGO FUEL",9,d.FuelFraction<.1f?Red:Amber);
            else { Num(82,126,100*d.FuelFraction,9,Green); Text(122,126,"% FUEL",8,Muted); }
        }
    }
}
