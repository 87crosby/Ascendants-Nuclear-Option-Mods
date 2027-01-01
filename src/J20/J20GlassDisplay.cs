// J-20 port and starboard instruments. The rasterizer is independent of Unity so
// the actual page pixels can be exercised offline. Coordinates start at top left.
// One opaque texture per active face preserves the original mesh and its UVs.
using System;

namespace J20Runtime
{
    internal sealed class J20GlassDisplay
    {
        public const int Width = 576, Height = 400;
        // RGBA32 in memory on the game's little-endian Windows target.
        public readonly uint[] Pixels = new uint[Width * Height];
        readonly char[] digits = new char[16];
        static uint Ink(int r,int g,int b) => 0xff000000u | (uint)(b<<16 | g<<8 | r);
        static readonly uint
            // The game's own cockpit pages: black glass, one green phosphor in
            // three strengths, white moving parts. Amber and red mean a fault.
            Black=Ink(0,0,0), Rim=Ink(0,84,16), Mark=Ink(0,118,24), Soft=Ink(0,176,36),
            Lit=Ink(14,232,44), Needle=Ink(232,232,226), Pale=Ink(186,196,186),
            Heaven=Ink(0,42,96), Ground=Ink(98,44,4), Amber=Ink(235,169,40), Alert=Ink(235,66,46);
        static int Min(int a,int b) => a<b?a:b;
        static int Max(int a,int b) => a>b?a:b;
        static float Limit(float value,float lo,float hi) => !(value>=lo)?lo:value>hi?hi:value;
        static int Index(int x,int y) => (Height-1-y)*Width+x;
        static uint Mix(uint a,uint b,int t)
        {
            uint k = (uint)t, h = 256u-k;
            return 0xff000000u | (((a & 0xff00ff)*h+(b & 0xff00ff)*k)>>8 & 0xff00ff)
                | (((a & 0x00ff00)*h+(b & 0x00ff00)*k)>>8 & 0x00ff00);
        }
        void Fill(int x,int y,int w,int h,uint c)
        {
            int r=Min(Width,x+w), b=Min(Height,y+h);
            x=Max(0,x);
            if(r<=x)return;
            for(y=Max(0,y);y<b;y++){
                int start=Index(x,y),end=start+r-x;
                for(int i=start;i<end;i++) Pixels[i]=c;
            }
        }
        // Straight spans for broad strokes. Short diagonal strokes use distance
        // coverage at the edge, which also keeps rotated ladder marks clean.
        int x0,y0,x1=Width,y1=Height;
        void Line(float a,float b,float c,float d,float w,uint color)
        {
            float vx=c-a,vy=d-b,l=vx*vx+vy*vy;
            float r=(w+1)*.5f, inner=Math.Max(0,r-1);
            if (l>400 && vx!=0 && vy!=0) {
                float x=(c+a)*.5f,y=(d+b)*.5f;
                Line(a,b,x,y,w,color);Line(x,y,c,d,w,color);return;
            }
            int u=Max(x0,(int)(Math.Min(a,c)-r)), e=Min(x1,(int)(Math.Max(a,c)+r)+1);
            int v=Max(y0,(int)(Math.Min(b,d)-r)), f=Min(y1,(int)(Math.Max(b,d)+r)+1);
            if(u>=e || v>=f)return;
            float inv=l>0?1/l:0;
            for(int y=v;y<f;y++){
                int idx=Index(u,y);
                for(int x=u;x<e;x++,idx++){
                    float h=((x-a)*vx+(y-b)*vy)*inv;
                    h=h<0?0:h>1?1:h;
                    float dx=x-a-h*vx,dy=y-b-h*vy,s=dx*dx+dy*dy;
                    if(s>=r*r)continue;
                    if(s<=inner*inner)Pixels[idx]=color;
                    else Pixels[idx]=Mix(Pixels[idx],color,(int)((r-(float)Math.Sqrt(s))*256));
                }
            }
        }
        // Single-stroke engineering typeface on an 8 x 12 unit grid. Lifts are
        // spaces, co-ordinates are hexadecimal pairs. Numerals use tabular widths.
        static string Shape(char c)
        {
            switch(c){
                case '0':return "022060828a6c2c0a02 2963";
                case '1':return "13505c 2c8c";
                case '2':return "02206082836527090c8c";
                case '3':return "02206082846446 4666888a6c2c0a";
                case '4':return "6c600888";
                case '5':return "8000062565878a6c2c0a";
                case '6':return "826020020a2c6c8a87652506";
                case '7':return "00803c";
                case '8':return "022060828466260402 2666888a6c2c0a0826";
                case '9':return "0a2c6c8a8260200205266685";
                case 'A':return "0c052060858c 0787";
                case 'B':return "0c0060828466868a6c0c 0666";
                case 'C':return "826020020a2c6c8a";
                case 'D':return "0c0060828a6c0c";
                case 'E':return "80000c8c 0666";
                case 'F':return "0c0080 0666";
                case 'G':return "826020020a2c6c8a8747";
                case 'H':return "000c 0686 808c";
                case 'I':return "1070 404c 1c7c";
                case 'J':return "10808a6c2c0a09";
                case 'K':return "000c 8008 348c";
                case 'L':return "000c8c";
                case 'M':return "0c0047808c";
                case 'N':return "0c008c80";
                case 'O':return "022060828a6c2c0a02";
                case 'P':return "0c006082846606";
                case 'Q':return "02206082896c2c0a02 588c";
                case 'R':return "0c006082846606 468c";
                case 'S':return "82602002042666888a6c2c0a";
                case 'T':return "0080 404c";
                case 'U':return "000a2c6c8a80";
                case 'V':return "004c80";
                case 'W':return "000c458c80";
                case 'X':return "008c 800c";
                case 'Y':return "004780 474c";
                case 'Z':return "00800c8c";
                case '-':return "0686";
                case '+':return "0686 424a";
                case '/':return "0c80";
                case '.':return "4b4c";
                case '%':return "001030330300 0c80 595c8c8959";
                case ':':return "4243 494a";
                default:return "";
            }
        }
        static int Point(char a)=>a<='9'?a-'0':a-'a'+10;
        // Alpha stamps share the finite set of text sizes across seats and
        // pages. Only the first occurrence of a glyph rasterizes its strokes.
        static readonly Mask[,] masks = new Mask[36,128];
        static readonly J20GlassDisplay stencil = new J20GlassDisplay();
        sealed class Mask
        {
            public readonly int[] offsets;
            public readonly byte[] alpha;
            public Mask(char c,int h)
            {
                const int center=32;
                stencil.Fill(0,0,64,64,0xff000000u);
                stencil.Outline(c,center,center,h,0xffffffffu);
                int n=0;
                for(int y=0;y<64;y++)
                    for(int x=0;x<64;x++)if((stencil.Pixels[Index(x,y)]&255)!=0)n++;
                alpha=new byte[n];offsets=new int[n];
                for(int y=0;y<64;y++)for(int x=0;x<64;x++){
                    byte a=(byte)stencil.Pixels[Index(x,y)];
                    if(a==0)continue;
                    alpha[--n]=a;offsets[n]=Index(x,y)-Index(center,center);
                }
            }
        }
        // Two pages may meet a new letter at the same time, and they share one stencil.
        static Mask Cut(char c,int size){lock(masks)return masks[size,c]??(masks[size,c]=new Mask(c,size));}
        void Glyph(char c,float x,float y,float h,uint color)
        {
            int px=(int)(x+.5f),py=(int)(y+.5f),size=Min(35,Max(1,(int)(h+.5f)));
            if(c==' '||c>=128)return;
            if(px-size/2-2<x0||px+size/2+2>=x1||py-size*.6f-2<y0||py+size*.6f+2>=y1){
                Outline(c,x,y,h,color);return;
            }
            var mask=masks[size,c]??Cut(c,size);
            int origin=Index(px,py);
            var offsets=mask.offsets;var alpha=mask.alpha;
            for(int i=0;i<offsets.Length;i++){
                int idx=origin+offsets[i];
                int a=alpha[i];
                Pixels[idx]=a==255?color:Mix(Pixels[idx],color,a);
            }
        }
        void Outline(char c,float x,float y,float h,uint color)
        {
            string g=Shape(c);float unit=h/12f;
            float thick=Math.Max(1.7f, h*.118f);
            float u=0,v=0;bool join=false;
            for(int i=0;i<g.Length;){
                if(g[i]==' '){join=false;i++;continue;}
                float xg=x+(Point(g[i++])-4)*unit,yg=y+(Point(g[i++])-6)*unit;
                if(join)Line(u,v,xg,yg,thick,color);
                u=xg;v=yg;join=true;
            }
        }
        // One pitch for every character, as on the native pages.
        const float Pitch=.90f;
        void Label(float x,float y,float size,string text,uint color,float align=.5f,float max=1000f)
        {
            float width=text.Length*Pitch;
            if(width*size>max)size=max/width;
            x-=width*size*align;
            for(int i=0;i<text.Length;i++){
                char c=text[i];float dx=Pitch*size;
                if(c>='a'&&c<='z')c=(char)(c-32);
                Glyph(c,x+dx*.5f,y,size,color); x+=dx;
            }
        }
        void Value(float x,float y,float size,float val,uint color,int decimals=0,bool sign=false,int leading=0,float max=1000f,float align=.5f)
        {
            if(float.IsNaN(val)||float.IsInfinity(val)||Math.Abs(val)>=1e7){Label(x,y,size,"---",Soft,align,max);return;}
            int n=0,k=0,num=(int)Math.Round(Math.Abs(val)*(decimals==2?100d:decimals==1?10d:1d),MidpointRounding.AwayFromZero);
            bool neg=val<0 && num>0;
            do {
                if(decimals>0&&k==decimals)digits[n++]='.';
                digits[n++]=(char)('0'+num%10);num/=10;k++;
            }while(num>0||k<=decimals||k<leading);
            if(neg)digits[n++]='-';else if(sign)digits[n++]='+';
            float width=n*Pitch;
            if(width*size>max)size=max/width;
            x-=width*size*align;
            while(n>0){
                char c=digits[--n];float dx=Pitch*size;
                Glyph(c,x+dx*.5f,y,size,color);x+=dx;
            }
        }

        static float Rad(float angle) => angle*.01745329252f;
        static float Cos(float deg) => (float)Math.Cos(Rad(deg));
        static float Sin(float deg) => (float)Math.Sin(Rad(deg));
        void Arc(float x,float y,float radius,float start,float end,float width,uint color)
        {
            if(end<=start)return;
            int steps=Max(1,(int)((end-start)*radius/310));
            float da=(end-start)/steps,ds=Sin(da),dc=Cos(da);
            float u=Cos(start)*radius,v=Sin(start)*radius;
            for(int i=0;i<steps;i++){
                float xx=u*dc-v*ds, yy=u*ds+v*dc;
                Line(x+u,y+v,x+xx,y+yy,width,color);
                u=xx;v=yy;
            }
        }
        void Tick(float x,float y,float angle,float r0,float r1,float width,uint color)
        {
            float ca=Cos(angle),sa=Sin(angle);
            Line(x+ca*r0,y+sa*r0,x+ca*r1,y+sa*r1,width,color);
        }
        void Frame(int x,int y,int w,int h,uint color)
        {
            Fill(x,y,w,h,Black);
            Fill(x,y,w,2,color);Fill(x,y+h-2,w,2,color);
            Fill(x,y,2,h,color);Fill(x+w-2,y,2,h,color);
        }
        void Gear(int x,int y,int state,bool small)
        {
            uint ink=state==1?Lit:state==2?Amber:Soft;
            Line(x-11,y+7,x-11,y+3,6,ink);Line(x+11,y+7,x+11,y+3,6,ink);
            Line(x,y-8,x,y-5,6,ink);Line(x,y-4,x,y+2,2,ink);Line(x-10,y+2,x+10,y+2,2,ink);
            Label(x+23,y,small?16:18,state==1?"DN":state==2?"TR":state==0?"UP":"--",ink,0);
        }
        /// <summary>Room for the smaller pictures of the texture, each half the size of the one before.</summary>
        public static uint[][] Levels()
        {
            int w=Width,h=Height,count=0;
            for(int side=Max(w,h);side>1;side>>=1)count++;
            var levels=new uint[count][];
            for(int i=0;i<count;i++){w=Max(1,w>>1);h=Max(1,h>>1);levels[i]=new uint[w*h];}
            return levels;
        }
        /// <summary>Fills them: the average of each two by two block, two channels at a time.</summary>
        public void Shrink(uint[][] levels)
        {
            const uint mask=0x00ff00ff,half=0x00020002;
            var from=Pixels;int w=Width,h=Height;
            foreach(var to in levels)
            {
                int nw=Max(1,w>>1),nh=Max(1,h>>1),right=w>1?1:0,up=h>1?w:0;
                for(int y=0;y<nh;y++)
                {
                    int i=2*y*w,o=y*nw;
                    for(int x=0;x<nw;x++,i+=2)
                    {
                        uint a=from[i],b=from[i+right],c=from[i+up],d=from[i+up+right];
                        uint low=(((a&mask)+(b&mask)+(c&mask)+(d&mask)+half)>>2)&mask;
                        uint high=((((a>>8)&mask)+((b>>8)&mask)+((c>>8)&mask)+((d>>8)&mask)+half)>>2)&mask;
                        to[o+x]=low|(high<<8);
                    }
                }
                from=to;w=nw;h=nh;
            }
        }
        public void Draw(int page,J20ScreenData d)
        {
            if(d==null||!d.Valid){Array.Fill(Pixels,Black);return;}
            Array.Fill(Pixels,Black);
            if(page==J20ScreenPages.Sys) Systems(d);
            else Flight(d);
        }
        void Compass(J20ScreenData d)
        {
            float heading=J20InstrumentMath.Wrap(d.HeadingDeg,360f);
            if(float.IsNaN(heading))heading=0;
            Fill(0,52,Width,2,Rim);
            Label(40,26,18,"FLT",Lit);
            Gear(510,25,d.Gear,true);
            x0=85;x1=491;
            int basis=(int)Math.Floor(heading/5);
            for(int i=basis-7;i<=basis+7;i++){
                int x=(int)Math.Round(288+(i*5-heading)*6.8f);
                bool major=(i&1)==0;
                Line(x,major?36:42,x,50,2,major?Soft:Mark);
                if(!major || x<108 || x>468 || Math.Abs(x-288)<77)continue;
                int a=(i*5+360)%360;
                if(a%90==0)Label(x,20,16,a==0?"N":a==90?"E":a==180?"S":"W",Lit);
                else Value(x,20,15,a,Soft,leading:3);
            }
            x0=0;x1=Width;
            Frame(238,2,100,46,Lit);
            Value(288,26,26,(int)Math.Round(heading),Lit,leading:3);
            for(int i=0;i<7;i++)Fill(282+i,50+i,13-i*2,1,Needle);
        }
        void Tape(bool right,float val,bool imperial)
        {
            int x=right?510:66;
            int edge=right?452:124,dir=right?1:-1;
            int step=right?(imperial?200:100):(imperial?10:20);
            Frame(x-60,60,120,254,Rim);
            Label(x,79,16,right?"ALT":"SPD",Soft);
            Label(x,296,15,right?(imperial?"FT":"M"):(imperial?"KT":"KM/H"),Soft);
            y0=99;y1=276;
            bool valid=val>-1e6 && val<1e6;
            if(valid){
                int basis=(int)Math.Floor(val/step);
                for(int i=basis-4;i<=basis+4;i++){
                    if(!right&&i<0)continue;
                    float y=187+(val/step-i)*25;
                    bool major=i%2==0;
                    Line(edge,y,edge+dir*(major?15:8),y,2,major?Soft:Mark);
                    if(major&&y>=109&&y<=266&&Math.Abs(y-187)>37)Value(x+dir*8,y,15,i*step,Soft,max:84);
                }
            }
            y0=0;y1=Height;
            Frame(x-60,162,120,50,Lit);
            for(int i=0;i<11;i++)Fill(right?edge-1-i:edge+1+i,176+i,1,23-2*i,Needle);
            Value(x,187,28,val,Lit,max:106);
        }
        void Attitude(float pitch,float bank)
        {
            // Fixed airframe cue. The world moves opposite the aircraft's
            // bank, with positive pitch lowering the horizon on the display.
            float rot=-Limit(bank,-180,180), sc=Sin(rot),cc=Cos(rot);
            float off=Limit(pitch,-90,90)*4.5f;
            const int cx=288,cy=187,radius=122;
            for(int y=cy-radius;y<=cy+radius;y++) {
                int half=(int)Math.Sqrt(radius*radius-(y-cy)*(y-cy));
                int left=cx-half,right=cx+half;
                int p=Index(left,y);float k=cc*(y-cy)-sc*(left-cx)-off;
                for(int x=left;x<=right;x++,k-=sc)Pixels[p++]=k<0?Heaven:Ground;
            }
            for(int step=-18;step<=18;step++){
                float v=off-step*22.5f;
                if(Math.Abs(v)>=radius-3)continue;
                float x=cx-sc*v,y=cy+cc*v;
                if(step==0){
                    float half=(float)Math.Sqrt(radius*radius-v*v)-1;
                    Line(x-half*cc,y-half*sc,x+half*cc,y+half*sc,2,Needle);
                    continue;
                }
                if(Math.Abs(v)>92)continue;
                bool major=step%2==0;
                for(int side=-1;side<=1;side+=2){
                    float s=side*(major?44:28),u=side*(major?19:16);
                    Line(x+u*cc,y+u*sc,x+s*cc,y+s*sc,major?2f:1.6f,Pale);
                    if(!major)continue;
                    float f=step>0?6:-6;
                    Line(x+s*cc,y+s*sc,x+s*cc-sc*f,y+s*sc+cc*f,2f,Pale);
                    float tx=x+side*62*cc,ty=y+side*62*sc;
                    if(Math.Abs(ty-cy)>18)Value(tx,ty,12,Math.Abs(step*5),Pale);
                }
            }
            Arc(cx,cy,radius,0,360,2,Rim);
            for(int a=-60;a<=60;a+=10){
                if(Math.Abs(a)==40||Math.Abs(a)==50)continue;
                Tick(cx,cy,270+a,a%30==0?107:112,120,2,Pale);
            }
            float ra=Limit(rot,-62,62)+270;
            for(int k=0;k<2;k++){
                float thickness=k==0?6:3;
                uint cue=k==0?Black:Needle;
                for(int side=-1;side<=1;side+=2){
                    Line(cx+side*78,cy,cx+side*30,cy,thickness,cue);
                    Line(cx+side*30,cy,cx+side*15,cy+14,thickness,cue);
                    Line(cx+side*15,cy+14,cx,cy,thickness,cue);
                    Line(cx+104*Cos(ra),cy+104*Sin(ra),cx+93*Cos(ra+side*4),cy+93*Sin(ra+side*4),thickness-1,cue);
                }
            }
        }
        void Readout(int x,string label,float v,int decimals,bool sign,uint color)
        {
            Label(x,341,15,label,Soft);
            Value(x,376,23,v,color,decimals,sign,max:129);
        }
        void Flight(J20ScreenData d)
        {
            bool imp=d.Imperial;
            float altFactor=imp?3.28084f:1f;
            Attitude(d.PitchDeg,d.BankDeg);
            Tape(false,imp?d.SpeedKmh/3.6f*1.94384f:d.SpeedKmh,imp);
            Tape(true,d.AltM*altFactor,imp);Compass(d);
            Fill(0,319,Width,2,Rim);
            for(int i=1;i<=3;i++)Fill(i*144-1,332,2,56,Rim);
            Readout(72,"MACH",d.Mach,2,false,Lit);
            Readout(216,"G",d.G,1,true,d.G>9||d.G< -3?Amber:Lit);
            Readout(360,imp?"V/S FPM":"V/S M/S",imp?d.ClimbMs*60f*altFactor:d.ClimbMs,!imp&&Math.Abs(d.ClimbMs)<10?1:0,true,Lit);
            Readout(504,imp?"RAD FT":"RAD M",d.RadarAltM*altFactor,!imp&&Math.Abs(d.RadarAltM)<10?1:0,false,d.RadarAltM<100?Amber:Lit);
        }

        void Engine(int x,string side,bool valid,bool failed,float ratio)
        {
            // Open dial in the manner of the game's own engine page.
            int cx=x+42;const int cy=145,radius=66;
            const float start=270,sweep=290;
            float r=Limit(ratio,0,1), a=start+sweep*r;
            bool live=valid&&!failed&&J20InstrumentMath.Finite(ratio);
            uint color=failed?Alert:!valid?Mark:Lit;
            Frame(x-136,61,272,166,failed?Alert:Rim);
            Arc(cx,cy,radius,start,start+sweep,4,failed?Alert:Mark);
            if(live)Arc(cx,cy,radius,start,a,4,Lit);
            for(int i=0;i<=10;i++)Tick(cx,cy,start+sweep*i/10,i%5==0?54:58,radius-3,2,failed?Alert:Mark);
            Arc(cx,cy,3,0,360,4,failed?Alert:Mark);
            if(live)Tick(cx,cy,a,4,radius-4,4,Needle);
            Label(x-122,84,18,side,Lit,0);
            Label(x-122,107,13,failed?"FAIL":valid?"NOMINAL":"NO DATA",failed?Alert:Soft,0,96);
            if(live){Value(x-122,151,29,ratio*100,Lit,max:84,align:0);}
            else Label(x-122,151,24,"---",color,0);
            Label(x-122,184,15,"RPM %",Soft,0);
        }
        void Gauge(int x,int y,int w,int h,float part,uint color)
        {
            Frame(x,y,w,h,Mark);
            Fill(x+4,y+4,(int)Math.Round((w-8)*Limit(part,0,1)),h-8,color);
        }
        void Systems(J20ScreenData d)
        {
            Fill(0,52,Width,2,Rim);
            Label(22,26,18,"SYS",Lit,0);
            Label(100,26,16,"THR",Soft,0);
            Gauge(158,14,270,24,d.Throttle,Lit);
            Value(520,26,23,d.Throttle*100,Lit,max:80,align:1);
            Label(541,26,16,"%",Soft);
            Engine(144,"ENG L",d.EngValidL,d.EngFailL,d.RpmL);
            Engine(432,"ENG R",d.EngValidR,d.EngFailR,d.RpmR);
            uint fuel=d.FuelFraction<.1f?Alert:d.FuelFraction<.2f?Amber:Lit;
            Frame(8,235,560,93,Rim);
            Label(24,262,17,"FUEL",Soft,0);
            Value(258,262,24,d.FuelKg,Lit,max:146,align:1); Label(275,262,16,"KG",Soft,0);
            Value(519,262,24,d.FuelFraction*100,fuel,max:97,align:1);Label(542,262,17,"%",Soft);
            Gauge(24,284,528,30,d.FuelFraction,fuel);
            for(int i=1;i<10;i++)Fill(28+52*i,286,2,26,Black);
            Gear(36,364,d.Gear,false);Label(158,364,16,"GEAR",Soft);Fill(218,342,2,43,Rim);
            bool fail=d.EngFailL||d.EngFailR;
            string msg=fail?(d.EngFailL?(d.EngFailR?"ENG L + R FAIL":"ENG L FAIL"):"ENG R FAIL"):
                        d.FuelFraction<.2f?"LOW FUEL":null;
            if(msg!=null){
                Frame(232,340,336,48,fail?Alert:fuel);
                Label(400,364,19,msg,fail?Alert:fuel,max:310);
            }else if(d.WorstPartState>0){
                Label(400,349,14,d.WorstPartState>2?"LOST":d.WorstPartState>1?"CRITICAL":"CHECK",d.WorstPartState>1?Alert:Amber);
                Label(400,379,17,d.WorstPartKey??"AIRFRAME",Lit,max:312);
            }else if(d.PartsTotal<=0 || !d.EngValidL || !d.EngValidR){
                Label(400,364,16,"DATA UNAVAILABLE",Soft);
            }else{
                Label(252,364,16,"AIRFRAME",Soft,0);
                Label(529,364,20,"OK",Lit);
            }
        }
    }
}
