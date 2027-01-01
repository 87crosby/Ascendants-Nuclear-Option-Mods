using System;
using System.IO;
using UnityEngine;

namespace B58
{
    // Software canvas shared by every glass page. No Unity call is made here, so pages are drawn on a worker
    // thread and by the offline page test (Source/QA/check_pages.py) with exactly the same code.
    // Units are texture pixels, origin lower left. All type sits on the baseline. The type has upper case only.
    internal sealed partial class InstrumentPanel
    {
        // 3640 pixels per metre of glass on the main displays. At the pilot's eye (.80 m, 50 degrees of view, 1080 lines) one screen pixel covers 2.6 of them.
        // Tall = one page (every portal), Strip = over the two pages of a wide display, Stby = square instrument, Bay = touch glass of the stores.
        internal const int TallW=528,TallH=736,StripW=1056,StripH=104,StbyW=384,StbyH=384,BayW=528,BayH=352,Mips=5;
        internal int Width,Height;
        internal Color32[] Pixels;                       // mip 0 first, then the smaller levels, as Unity stores them
        readonly Color32[][] sheets=new Color32[4][];
        internal static int Chain(int w,int h)
        {
            int n=0;
            for(int i=0;i<Mips;i++)n+=(w>>i)*(h>>i);
            return n;
        }
        internal void Canvas(int w,int h)
        {
            int k=w==StripW?1:w==StbyW?2:h==BayH?3:0;
            Pixels=sheets[k]??=new Color32[Chain(w,h)];
            Width=w;Height=h;zoneCount=0;
        }

        static Color32 Rgb(byte r,byte g,byte b)=>new Color32(r,g,b,255);
        // One palette for all pages, that of the game's own displays (user ruling 2026-12-21): phosphor green on black, thin frames, no
        // filled cards. Text = names, Green = values and normal state, Dim = secondary text. White = needles, pointers, the
        // airframe drawing, steering and whatever the crew has selected. Lime = fuel. Amber and red = faults and threats only.
        static readonly Color32 Ink=Rgb(0,1,1), Bed=Ink, Card=Ink, Well=Rgb(0,38,7), Rim=Rgb(0,92,14), Edge=Rgb(0,124,20),
            Dim=Rgb(8,158,30), Text=Rgb(10,184,36), Green=Rgb(24,234,48), White=Rgb(236,240,236), Grey=Rgb(120,126,120), Lime=Rgb(204,246,12),
            Amber=Rgb(255,158,10), Fire=Rgb(255,46,30), RedFill=Rgb(62,6,3), AmberFill=Rgb(52,30,0);
        const float Rad=MathF.PI/180f;
        /// <summary>int.MinValue stands for "no number": Digits prints dashes for it.</summary>
        static int Round(float n)=>n>-2e9f && n<2e9f?(int)MathF.Round(n):int.MinValue;
        static float Clamp(float v,float a,float b)=>v>b?b:v>a?v:a;     // not a number becomes the lower end
        static Color32 Mix(Color32 a,Color32 b,int t)
        {
            int u=255-t;
            return Rgb((byte)((a.r*u+b.r*t+127)/255),(byte)((a.g*u+b.g*t+127)/255),(byte)((a.b*u+b.b*t+127)/255));
        }

        // ---- touch zones: registered while the page is drawn, so a finger always hits what the eye sees ----
        internal struct Zone { internal short x,y,w,h; internal Touch touch; }
        internal readonly Zone[] zones=new Zone[MaxZones];
        internal const int MaxZones=64;                  // 14 tabs, rows of the weapon list, keys
        internal int zoneCount;
        internal Touch hover;
        internal string hint;                            // function of the frame key under the finger, for the strip or, on a display without one, the title line
        void Touchable(int x,int y,int w,int h,Touch touch)
        {
            if(touch==Touch.None)return;
            zones[zoneCount++]=new Zone{x=(short)x,y=(short)y,w=(short)w,h=(short)h,touch=touch};
        }
        internal static Touch Find(Zone[] list,int count,float x,float y)
        {
            for(int i=count-1;i>=0;i--)
                if(x>=list[i].x && x<list[i].x+list[i].w && y>=list[i].y && y<list[i].y+list[i].h)return list[i].touch;
            return Touch.None;
        }

        // ---- type: own fixed-pitch alphabet with a slashed zero, seven cuts (Source/Fonts/build_panel.py) ----
        struct Letter
        {
            internal int left,bottom,w,h,advance;
            internal byte[] ink;
        }
        static readonly Letter[] letters=ReadFont();
        static Letter[] ReadFont()
        {
            var table=new Letter[7*60];
            using(var input=new BinaryReader(typeof(InstrumentPanel).Assembly.GetManifestResourceStream("B58.Panel")))
            {
                for(int i=0;i<table.Length;i++)
                {
                    ref var g=ref table[i];
                    g.left=input.ReadSByte();g.bottom=input.ReadSByte();
                    g.w=input.ReadByte();g.h=input.ReadByte();g.advance=input.ReadByte();
                    g.ink=input.ReadBytes(g.w*g.h);
                }
                if(input.BaseStream.Position!=input.BaseStream.Length)throw new InvalidDataException("B58 font table");
            }
            return table;
        }
        static int Index(char c,int size)
        {
            if(c>='a'&&c<='z')c=(char)(c-32);
            return size*60+(c=='°'?59:c>=' '&&c<='Z'?c-32:'-'-32);
        }
        static readonly int[] caps={19,23,26,31,38,46,53};   // cap height of each cut
        readonly char[] digits=new char[24];
        internal int overflow;                               // glyphs that left the canvas (page test)
        static int Measure(ReadOnlySpan<char> text,int size,int tracking=1)
        {
            int w=-tracking;
            foreach(char c in text)w+=letters[Index(c,size)].advance+tracking;
            return w;
        }
        /// <summary>align = -1 left, 0 centred, 1 right.</summary>
        void Label(int x,int y,string text,int size,Color32 color,int align=0,int tracking=1)=>Type(x,y,text.AsSpan(),size,color,align,tracking);
        /// <summary>Names from the game: drops to a smaller cut, then cuts the text, so it always stays inside width.</summary>
        void Fit(int x,int y,string text,int size,Color32 color,int width,int align=-1)
        {
            if(text==null)return;
            var s=text.AsSpan();
            while(size>0 && Measure(s,size)>width)size--;
            int full=s.Length;
            while(s.Length>1 && Measure(s,size)>width)s=s.Slice(0,s.Length-1);
            if(s.Length<full && text[s.Length]!=' ')
            {
                // Cut at a word when a useful part of the name is left.
                int gap=s.LastIndexOf(' ');
                if(gap>=5)s=s.Slice(0,gap);
            }
            Type(x,y,s.TrimEnd(),size,color,align,1);
        }
        /// <summary>A name at a fixed size: words at its end go before the type gets smaller. On the small bay display one long word loses letters instead.</summary>
        void Name(int x,int y,string text,int size,Color32 color,int width,int align=-1)
        {
            if(text==null)return;
            var s=text.AsSpan();
            while(Measure(s,size)>width)
            {
                int gap=s.LastIndexOf(' ');
                if(gap<3 && Height==BayH){s=s.Slice(0,s.Length-1);continue;}
                if(gap<3){Fit(x,y,text,size,color,width,align);return;}
                s=s.Slice(0,gap);
            }
            Type(x,y,s.TrimEnd(),size,color,align,1);
        }
        int Digits(int number,int places,int decimals,bool signed,bool degrees)
        {
            int p=digits.Length;
            if(number==int.MinValue)                         // what a reading that is not a number, or infinite, turns into
            {
                for(int i=0;i<Math.Max(3,places);i++)digits[--p]='-';
                return p;
            }
            if(degrees)digits[--p]='°';
            int remaining=Math.Abs(number),count=0;
            do
            {
                digits[--p]=(char)('0'+remaining%10);
                remaining/=10;
                if(++count==decimals)digits[--p]='.';
            }while(remaining>0 || count<places || count<=decimals);
            if(number<0)digits[--p]='-';
            else if(signed && number!=0)digits[--p]='+';
            return p;
        }
        void Value(int x,int y,int number,int size,Color32 color,int align=0,int places=1,int decimals=0,bool signed=false,bool degrees=false)
            =>Type(x,y,digits.AsSpan(Digits(number,places,decimals,signed,degrees)),size,color,align,1);
        /// <summary>Largest cut not above size that keeps the number inside width.</summary>
        void ValueFit(int x,int y,int number,int size,Color32 color,int width,int align=0,int places=1,int decimals=0,bool signed=false,bool degrees=false)
        {
            var s=digits.AsSpan(Digits(number,places,decimals,signed,degrees));
            while(size>0 && Measure(s,size)>width)size--;
            Type(x,y,s,size,color,align,1);
        }
        /// <summary>Page test only (PageHost.cs): the box of every line of type. Without a body the compiler drops the call.</summary>
        partial void Typed(int x,int y,int w,int h);
        void Type(int x,int y,ReadOnlySpan<char> text,int size,Color32 color,int align,int tracking)
        {
            int w=Measure(text,size,tracking);
            x-=align==1?w:align==0?w/2:0;
            if(text.Length>0)Typed(x,y,w,caps[size]);
            var px=Pixels;int W=Width;
            foreach(char c in text)
            {
                ref var g=ref letters[Index(c,size)];
                int left=x+g.left,upper=y+g.bottom+g.h-1;
                if(g.w>0 && (left<0 || left+g.w>W || upper>=Height || upper-g.h+1<0))overflow++;
                for(int iy=0;iy<g.h;iy++)
                {
                    int py=upper-iy;
                    if((uint)py>=(uint)Height)continue;
                    int dst=py*W+left,src=iy*g.w;
                    for(int ix=Math.Max(0,-left),end=Math.Min(g.w,W-left);ix<end;ix++)
                    {
                        int alpha=g.ink[src+ix];
                        if(alpha!=0)px[dst+ix]=alpha==255?color:Mix(px[dst+ix],color,alpha);
                    }
                }
                x+=g.advance+tracking;
            }
        }

        // ---- shapes ----
        void Clear(Color32 c)=>Array.Fill(Pixels,c,0,Width*Height);
        void Box(int x,int y,int w,int h,Color32 color)
        {
            int x0=Math.Max(x,0),n=Math.Min(Width,x+w)-x0;
            if(n<=0)return;
            for(int row=Math.Max(0,y),end=Math.Min(Height,y+h);row<end;row++)Array.Fill(Pixels,color,row*Width+x0,n);
        }
        /// <summary>Translucent panel over a picture, t of 255.</summary>
        void Shade(int x,int y,int w,int h,Color32 color,int t)
        {
            int x0=Math.Max(x,0),x1=Math.Min(Width,x+w);
            var px=Pixels;
            int ar=color.r*t+127,ag=color.g*t+127,ab=color.b*t+127,u=255-t;
            for(int row=Math.Max(0,y),end=Math.Min(Height,y+h);row<end;row++)
                for(int i=row*Width+x0,last=row*Width+x1;i<last;i++)
                {
                    var p=px[i];
                    px[i]=Rgb((byte)((p.r*u+ar)/255),(byte)((p.g*u+ag)/255),(byte)((p.b*u+ab)/255));
                }
        }
        void Frame(int x,int y,int w,int h,int t,Color32 c)
        {
            Box(x,y,w,t,c);Box(x,y+h-t,w,t,c);Box(x,y,t,h,c);Box(x+w-t,y,t,h,c);
        }
        /// <summary>Card with clipped corners, the common container of all pages.</summary>
        void Plate(int x,int y,int w,int h,Color32 fill,Color32 rim)
        {
            for(int i=0;i<6;i++)
            {
                int cut=i<1?5:i<2?3:i<3?2:i<5?1:0;
                Box(x+cut,y+i,w-2*cut,1,rim);Box(x+cut,y+h-1-i,w-2*cut,1,rim);
                if(i<2)continue;
                cut=Math.Max(2,cut+1);
                Box(x+cut,y+i,w-2*cut,1,fill);Box(x+cut,y+h-1-i,w-2*cut,1,fill);
            }
            Box(x,y+6,w,h-12,rim);Box(x+2,y+6,w-4,h-12,fill);
        }
        void Dot(int x,int y,float coverage,Color32 color)
        {
            if(coverage<=0 || (uint)x>=(uint)Width || (uint)y>=(uint)Height)return;
            int i=y*Width+x;
            Pixels[i]=coverage>=1?color:Mix(Pixels[i],color,(int)(coverage*255));
        }
        void Stroke(float x,float y,float ex,float ey,float weight,Color32 color)
        {
            float a=ex-x,b=ey-y;
            bool steep=MathF.Abs(b)>MathF.Abs(a);
            if(steep){(x,y)=(y,x);(ex,ey)=(ey,ex);}
            if(ex<x){(x,ex)=(ex,x);(y,ey)=(ey,y);}
            float slope=(ey-y)/MathF.Max(.001f,ex-x);
            float edge=.5f*(1+weight*MathF.Sqrt(1+slope*slope));
            int limit=steep?Height:Width;
            for(int u=Math.Max(0,Round(x)),last=Math.Min(limit-1,Round(ex));u<=last;u++)
            {
                float mid=y+(u-x)*slope;
                for(int j=(int)MathF.Floor(mid-edge);j<=mid+edge;j++)Dot(steep?j:u,steep?u:j,edge-MathF.Abs(mid-j),color);
            }
        }
        void Radial(float x,float y,float angle,float from,float to,float weight,Color32 c)
        {
            float a=MathF.Sin(angle*Rad),b=MathF.Cos(angle*Rad);
            Stroke(x+a*from,y+b*from,x+a*to,y+b*to,weight,c);
        }
        /// <summary>Smooth ring sector. Angles clockwise from up.</summary>
        void Arc(float cx,float cy,float radius,float from,float to,float thickness,Color32 color)
        {
            float half=thickness*.5f,r1=radius+half+1,r0=MathF.Max(0,radius-half-1);
            bool full=to-from>=360f;
            for(int y=Math.Max(0,(int)(cy-r1)),ye=Math.Min(Height-1,(int)(cy+r1)+1);y<=ye;y++)
            {
                float dy=y-cy,outer=r1*r1-dy*dy;
                if(outer<=0)continue;
                float wide=MathF.Sqrt(outer),inner=r0*r0-dy*dy,gap=inner>0?MathF.Sqrt(inner):-1;
                for(int side=0;side<2;side++)
                {
                    if(side==1 && gap<0)break;
                    float a=side==0?cx-wide:cx+gap,b=side==0 && gap>=0?cx-gap:cx+wide;
                    for(int x=Math.Max(0,(int)a),xe=Math.Min(Width-1,(int)b+(side==0&&gap>=0?0:1));x<=xe;x++)
                    {
                        float dx=x-cx,d=half+.5f-MathF.Abs(MathF.Sqrt(dx*dx+dy*dy)-radius);
                        if(d<=0)continue;
                        if(!full)
                        {
                            float t=MathF.Atan2(dx,dy)/Rad;
                            while(t<from)t+=360f;
                            while(t-360f>=from)t-=360f;
                            if(t>to)continue;
                        }
                        Dot(x,y,d,color);
                    }
                }
            }
        }
        void Disc(float cx,float cy,float r,Color32 c)=>Arc(cx,cy,r*.5f,0,360,r,c);

        // Filled polygon with three sub-rows per pixel row and exact ends along the row.
        readonly float[] shapeX=new float[160],shapeY=new float[160],hits=new float[32],cover=new float[StripW+2];
        int shape;
        void Point(float x,float y){shapeX[shape]=x;shapeY[shape++]=y;}
        void Fill(Color32 color)
        {
            int n=shape;shape=0;
            if(n<3)return;
            float lo=float.MaxValue,hi=float.MinValue;
            for(int i=0;i<n;i++){lo=MathF.Min(lo,shapeY[i]);hi=MathF.Max(hi,shapeY[i]);}
            for(int row=Math.Max(0,(int)lo),end=Math.Min(Height-1,(int)hi+1);row<=end;row++)
            {
                int left=Width,right=-1;
                for(int sub=0;sub<3;sub++)
                {
                    float y=row+(sub-1)/3f;
                    int k=0;
                    for(int i=0,j=n-1;i<n;j=i++)
                        if((shapeY[i]>y)!=(shapeY[j]>y) && k<hits.Length)
                            hits[k++]=shapeX[i]+(y-shapeY[i])*(shapeX[j]-shapeX[i])/(shapeY[j]-shapeY[i]);
                    for(int i=1;i<k;i++)
                    {
                        float v=hits[i];int j=i-1;
                        for(;j>=0 && hits[j]>v;j--)hits[j+1]=hits[j];
                        hits[j+1]=v;
                    }
                    for(int i=0;i+1<k;i+=2)
                    {
                        float a=MathF.Max(-.5f,hits[i]),b=MathF.Min(Width-.5f,hits[i+1]);
                        if(b<=a)continue;
                        int x0=(int)(a+.5f),x1=Math.Min(Width-1,(int)(b+.5f));
                        left=Math.Min(left,x0);right=Math.Max(right,x1);
                        for(int x=x0;x<=x1;x++)cover[x]+=(MathF.Min(b,x+.5f)-MathF.Max(a,x-.5f))/3f;
                    }
                }
                for(int x=left;x<=right;x++){Dot(x,row,cover[x]>.996f?1:cover[x],color);cover[x]=0;}
            }
        }
        /// <summary>Triangle of half width w and height h pointing along angle (clockwise from up), tip at x,y.</summary>
        void Arrow(float x,float y,float angle,float w,float h,Color32 c)
        {
            float a=MathF.Sin(angle*Rad),b=MathF.Cos(angle*Rad);
            Point(x,y);Point(x-a*h+b*w,y-b*h-a*w);Point(x-a*h-b*w,y-b*h+a*w);
            Fill(c);
        }

        // ---- shared page furniture ----
        const int TabH=76,HeadH=38;
        internal static readonly string[] Tabs_={"FLT","DASH","MAP","NAV","SMS","TGP","TGT","ENG","FUEL","SYS","FCS","EW","CM","CTRL"};   // order of Displays.Page and Touch
        /// <summary>Title line with the most urgent alert of the aircraft in it.</summary>
        void Head(string title,Readings r)
        {
            int y=Height-HeadH;
            Box(0,y,Width,HeadH,Bed);Box(0,y,Width,2,Edge);
            if(hint!=null){Frame(4,y+5,Width-8,HeadH-8,2,White);Fit(Width/2,y+9,hint,1,White,Width-24,0);return;}
            Label(10,y+9,title,1,White,-1,2);
            if(r.alert==null){Label(Width-10,y+9,r.clock,1,Text,1);return;}
            int w=Math.Min(300,Measure(r.alert.AsSpan(),1)+20),x=Width-w-6;
            Box(x,y+5,w,HeadH-8,r.alertLevel>1?Fire:Amber);
            Fit(x+w/2,y+8,r.alert,1,Ink,w-8,0);
        }
        /// <summary>Page keys in two rows along the lower edge.</summary>
        void Tabs(Touch page)
        {
            const int row=TabH/2,columns=7;
            Box(0,0,Width,TabH,Bed);Box(0,TabH-1,Width,2,Edge);
            for(int i=0;i<Tabs_.Length;i++)
            {
                int c=i%columns,x=Width*c/columns,w=Width*(c+1)/columns-x,y=i<columns?row:0;
                var touch=Touch.Pfd+i;
                bool on=touch==page,hot=touch==hover;
                // As on the game's own keys: a thin green frame, white for the page that is shown.
                if(hot)Box(x+2,y+3,w-4,row-6,White);else Frame(x+2,y+3,w-4,row-6,2,on?White:Rim);
                Label(x+w/2,y+8,Tabs_[i],1,hot?Ink:on?White:Text);
                Touchable(x,y,w,row,touch);
            }
        }
        /// <summary>Glass key. state: 0 off, 1 on or on the way, 2 caution, -1 not available.</summary>
        void Key(int x,int y,int w,int h,string top,string bottom,int state,Touch touch)
        {
            bool hot=touch!=Touch.None && touch==hover;
            var tint=state==1?White:state==2?Amber:state<0?Rim:Text;
            Plate(x,y,w,h,hot?White:Card,hot?White:state==0?Edge:tint);
            if(bottom==null)Fit(x+w/2,y+(h-caps[2])/2,top,2,hot?Ink:state==0?Green:tint,w-10,0);
            else
            {
                Fit(x+w/2,y+h-32,top,1,hot?Ink:state<0?Rim:Text,w-12,0);
                Fit(x+w/2,y+14,bottom,3,hot?Ink:state==0?Green:tint,w-12,0);
            }
            if(state>=0)Touchable(x,y,w,h,touch);
        }
        /// <summary>Framed box with its name in the upper left corner. The value is written by the caller on y+4, so that 4 px stay between the two in a box of 60.</summary>
        void Cell(int x,int y,int w,int h,string label,Color32 tint,Color32 rim)
        {
            Box(x,y,w,h,Ink);Frame(x,y,w,h,2,rim);
            Label(x+9,y+h-26,label,1,tint,-1);
        }
        /// <summary>Broken line, for limits and sensor fields.</summary>
        void Dashes(float x,float y,float ex,float ey,float weight,float on,float off,Color32 c)
        {
            float dx=ex-x,dy=ey-y,len=MathF.Sqrt(dx*dx+dy*dy);
            if(!(len>1 && len<4000))return;
            dx/=len;dy/=len;
            for(float s=0;s<len;s+=on+off){float e=MathF.Min(len,s+on);Stroke(x+dx*s,y+dy*s,x+dx*e,y+dy*e,weight,c);}
        }
        /// <summary>Round gauge over 270 degrees with ten marks and a pointer. red = start of the red band, 0..1.</summary>
        void Dial(float cx,float cy,float R,float value,float red,Color32 c,bool dead)
        {
            Arc(cx,cy,R,-135,135,8,Well);
            if(red<1)Arc(cx,cy,R+8,-135+270*red,135,3,Fire);
            Arc(cx,cy,R+8,-135,red<1?-135+270*red:135,2,Edge);
            for(int i=0;i<=10;i++)Radial(cx,cy,-135+27*i,R+8,R+(i%5==0?17:13),i%5==0?3:2,Text);
            if(dead)return;
            float t=Clamp(value,0,1);
            if(t>.004f)Arc(cx,cy,R,-135,-135+270*t,8,value>red?Amber:c);
            Radial(cx,cy,-135+270*t,R-12,R+6,4,White);
        }
        void Meter(int x,int y,int w,int h,float value,Color32 c)
        {
            Box(x,y,w,h,Well);Box(x,y,Round(Clamp(value,0,1)*w),h,c);
        }

        /// <summary>Box filtered smaller levels behind level 0, for sharp type at a distance.</summary>
        internal void Shrink()
        {
            int from=0,w=Width,h=Height;
            var px=Pixels;
            for(int level=1;level<Mips;level++)
            {
                int nw=w>>1,nh=h>>1,to=from+w*h;
                for(int y=0;y<nh;y++)
                    for(int x=0,i=from+2*y*w,o=to+y*nw;x<nw;x++,i+=2,o++)
                    {
                        Color32 a=px[i],b=px[i+1],c=px[i+w],d=px[i+w+1];
                        px[o]=Rgb((byte)((a.r+b.r+c.r+d.r+2)>>2),(byte)((a.g+b.g+c.g+d.g+2)>>2),(byte)((a.b+b.b+c.b+d.b+2)>>2));
                    }
                from=to;w=nw;h=nh;
            }
        }
        internal void Blank(){Clear(Ink);zoneCount=0;}

        // ---- broken glass ----
        internal int crackSeed,crackX,crackY,crackW,crackH;     // face, corner of this picture on the whole face, size of the face in pixels: a crack runs on from page to page
        static readonly Color32 CrackEdge=Rgb(96,112,100),CrackDark=Rgb(0,0,0);
        /// <summary>Cracks of a hit cockpit over the finished page: 1 = one star, 2 and 3 = more and longer ones. Always the same ones for a face.</summary>
        internal void Cracks(int level)
        {
            if(level<=0 || crackW<=0)return;
            uint dice=(uint)(crackSeed*7919+17);
            float Next(){dice=dice*1664525u+1013904223u;return (dice>>8)/16777216f;}
            for(int star=0;star<Math.Min(level,3);star++)
            {
                float cx=(.12f+.76f*Next())*crackW-crackX,cy=(.12f+.76f*Next())*crackH-crackY,reach=(.35f+.25f*level)*crackH;
                int rays=7+(int)(4*Next());
                float turn=360*Next();
                for(int i=0;i<rays;i++)
                {
                    float a=turn+i*360f/rays+16*(Next()-.5f),x=cx,y=cy,len=reach*(.35f+.75f*Next()),step=len/6;
                    for(int k=0;k<6;k++)
                    {
                        a+=26*(Next()-.5f);
                        float u=x+step*MathF.Sin(a*Rad),v=y+step*MathF.Cos(a*Rad),w=2.6f-.35f*k;
                        Stroke(x+1,y-1,u+1,v-1,w,CrackDark);Stroke(x,y,u,v,w*.55f,CrackEdge);
                        // Short chords between the rays near the hole.
                        if(k==0){float b=(a+300f/rays)*Rad;Stroke(u,v,cx+step*MathF.Sin(b),cy+step*MathF.Cos(b),1.2f,CrackEdge);}
                        x=u;y=v;
                    }
                }
                Disc(cx,cy,4,CrackDark);
            }
        }
    }

    internal enum Touch
    {
        None, Pfd, Dash, Map, Nav, Stores, Cam, Tgt, Eng, Fuel, Systems, Surfaces, Ew, Cm, Ctrl,      // page keys, order of Displays.Page and Tabs_
        PagePrev, PageNext, PageHome,
        RangeUp, RangeDown, Zoom, Reset,
        Gear, NavLights, Radar, Counter, Dimmer, Brighter, Assist, WeaponPrev, WeaponNext, Ignition, ResetG,
        DoorsA, DoorsB, DoorsPod,
        // One for each entry of Readings.ways.
        Way0, Way1, Way2, Way3, Way4, Way5, Way6, Way7,
        // One for each entry of Readings.stations, always last.
        Station0, Station1, Station2, Station3, Station4, Station5, Station6, Station7,
        Station8, Station9, Station10, Station11, Station12, Station13, Station14, Station15
    }
}
