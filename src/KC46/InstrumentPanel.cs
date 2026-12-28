using System;
using System.IO;
using UnityEngine;

namespace KC46
{
    // Software canvas shared by every glass page. No Unity call is made here, so pages are drawn on a worker
    // thread and by the offline page test (Source/QA/check_pages.py) with exactly the same code.
    // Units are texture pixels, origin lower left. All type sits on the baseline. The type has upper case only.
    internal sealed partial class InstrumentPanel
    {
        // One canvas for each kind of page. The sizes have the proportions of the lit faces (cabin_layout.py), so nothing is stretched.
        // A big display shows two pages side by side: Tall at x 0 and Side at x TallW.
        internal const int TallW=720,TallH=960,SideW=560,SideH=960,TouchW=480,TouchH=408,SmallW=320,SmallH=320,
            PanW=960,PanH=384,BoomW=928,BoomH=576,ArsW=896,ArsH=576,Mips=5;
        internal int Width,Height;
        internal Color32[] Pixels;                       // mip 0 first, then the smaller levels, as Unity stores them
        readonly Color32[][] sheets=new Color32[7][];
        /// <summary>Kind of canvas: 0 tall, 1 side window, 2 touch, 3 standby, 4 panorama, 5 boom camera, 6 operator's touch display.</summary>
        internal static int Kind(Page p)=>p<Page.Camera?0:p<Page.Control?1:p<Page.Standby?2:p==Page.Standby?3:p==Page.Panorama?4:p==Page.BoomView?5:6;
        static readonly int[] SheetW={TallW,SideW,TouchW,SmallW,PanW,BoomW,ArsW},SheetH={TallH,SideH,TouchH,SmallH,PanH,BoomH,ArsH};
        internal static int PageW(Page p)=>SheetW[Kind(p)];
        internal static int PageH(Page p)=>SheetH[Kind(p)];
        /// <summary>Clears the canvas of the page and draws it. The only entrance for the worker and for the page test.</summary>
        internal void Draw(Page page,Readings r)
        {
            int k=Kind(page);
            Pixels=sheets[k]??=new Color32[Chain(SheetW[k],SheetH[k])];
            Width=SheetW[k];Height=SheetH[k];zoneCount=0;viewW=viewH=0;
            Clear(Ink);
            if(r.dark)return;
            switch(page)
            {
                case Page.Flight:Flight(r);break;
                case Page.Map:Map(r);break;
                case Page.Engines:Engines(r);break;
                case Page.Fuel:Fuel(r);break;
                case Page.Aar:Aar(r);break;
                case Page.Load:Load(r);break;
                case Page.Status:Status(r);break;
                case Page.Camera:Sensor(r);break;
                case Page.Systems:Overview(r);break;
                case Page.Rcvr:Receivers(r);break;
                case Page.FlightStrip:FlightStrip(r);break;
                case Page.MapStrip:MapStrip(r);break;
                case Page.EngineStrip:EngineStrip(r);break;
                case Page.FuelStrip:FuelStrip(r);break;
                case Page.Control:Control(r);break;
                case Page.Offload:Offload(r);break;
                case Page.Standby:Standby(r);break;
                case Page.Panorama:Panorama(r);break;
                case Page.BoomView:BoomView(r);break;
                case Page.ArsOffload:ArsOffload(r);break;
                case Page.ArsReceivers:ArsReceivers(r);break;
            }
            if(k==1)Box(0,0,3,Height,Edge);              // border between the two windows of a big display
        }
        // Pages of the other lane that may still be missing: a call without a body disappears.
        partial void FuelStrip(Readings r);
        partial void Panorama(Readings r);
        partial void BoomView(Readings r);
        partial void ArsOffload(Readings r);
        partial void ArsReceivers(Readings r);

        /// <summary>State of the refuelling system, filled with the readings on the main thread. Members of all pages.</summary>
        internal readonly Tanker tanker=new Tanker();
        /// <summary>Where the camera picture goes on the page that was just drawn, page pixels from the lower left. viewW 0 = none.</summary>
        internal int viewX,viewY,viewW,viewH;
        /// <summary>Leaves a window for the camera picture. The graphics card fills it over the page, cropped, never stretched.
        /// Nothing drawn inside is seen while there is a picture.</summary>
        void Picture(int x,int y,int w,int h)
        {
            viewX=x;viewY=y;viewW=w;viewH=h;
            Box(x,y,w,h,Bed);Label(x+w/2,y+h/2-13,"NO PICTURE",2,Dim);
        }
        internal static int Chain(int w,int h)
        {
            int n=0;
            for(int i=0;i<Mips;i++)n+=(w>>i)*(h>>i);
            return n;
        }

        static Color32 Rgb(byte r,byte g,byte b)=>new Color32(r,g,b,255);
        // One palette for all pages, that of the game's own displays (user ruling 2026-12-21): phosphor green on black, thin frames, no
        // filled cards. Text = names, Green = values and normal state, Dim = secondary text. White = needles, pointers, the
        // airframe drawing, steering and whatever the crew has selected. Lime = fuel. Amber and red = faults and threats only.
        static readonly Color32 Ink=Rgb(0,1,1), Bed=Ink, Card=Ink, Well=Rgb(0,38,7), Rim=Rgb(0,92,14), Edge=Rgb(0,124,20),
            Dim=Rgb(6,142,26), Text=Rgb(10,184,36), Green=Rgb(24,234,48), White=Rgb(236,240,236), Grey=Rgb(120,126,120), Lime=Rgb(204,246,12),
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
        internal readonly Zone[] zones=new Zone[48];
        internal int zoneCount;
        internal Touch hover;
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
            using(var input=new BinaryReader(typeof(InstrumentPanel).Assembly.GetManifestResourceStream("KC46.Panel")))
            {
                for(int i=0;i<table.Length;i++)
                {
                    ref var g=ref table[i];
                    g.left=input.ReadSByte();g.bottom=input.ReadSByte();
                    g.w=input.ReadByte();g.h=input.ReadByte();g.advance=input.ReadByte();
                    g.ink=input.ReadBytes(g.w*g.h);
                }
                if(input.BaseStream.Position!=input.BaseStream.Length)throw new InvalidDataException("KC46 font table");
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
        /// <summary>Page test only: a box (x, y, w, h) for every line of type, so that text over text is found.</summary>
        internal int[] typed; internal int typedCount;
        void Type(int x,int y,ReadOnlySpan<char> text,int size,Color32 color,int align,int tracking)
        {
            int w=Measure(text,size,tracking);
            x-=align==1?w:align==0?w/2:0;
            if(typed!=null && text.Length>0){typed[typedCount++]=x;typed[typedCount++]=y;typed[typedCount++]=w;typed[typedCount++]=caps[size];}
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
                            float t=(MathF.Atan2(dx,dy)/Rad-from)%360f;          // no loop: a reading without end must not hang the painter
                            if(t<0)t+=360f;
                            if(t>to-from)continue;
                        }
                        Dot(x,y,d,color);
                    }
                }
            }
        }
        void Disc(float cx,float cy,float r,Color32 c)=>Arc(cx,cy,r*.5f,0,360,r,c);

        // Filled polygon with three sub-rows per pixel row and exact ends along the row.
        readonly float[] shapeX=new float[160],shapeY=new float[160],hits=new float[32],cover=new float[1280];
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
        const int TabH=60,HeadH=48;
        internal static readonly string[] TallTabs={"PFD","NAV","ENG","FUEL","AAR","LOAD","STAT"},WideTabs={"CAM","SYS","RCVR","PFD","NAV","ENG","FUEL"};
        /// <summary>Title line with the most urgent alert of the aircraft in it.</summary>
        void Head(string title,Readings r)
        {
            int y=Height-HeadH;
            Box(0,y,Width,HeadH,Bed);Box(0,y,Width,2,Edge);
            Label(16,y+11,title,2,Green,-1,2);
            if(Width==SideW)return;                      // the tall page beside it has the clock and the alert
            if(r.alert==null){Label(Width-16,y+11,r.clock,2,Text,1);return;}
            int w=Measure(r.alert.AsSpan(),2)+30,x=Width-w-10;
            Box(x,y+6,w,HeadH-10,r.alertLevel>1?Fire:Amber);
            Label(x+w/2,y+12,r.alert,2,Ink);
        }
        void Tabs(string[] names,int page,Touch first)
        {
            int n=names.Length;
            Box(0,0,Width,TabH,Bed);Box(0,TabH-2,Width,2,Edge);
            for(int i=0;i<n;i++)
            {
                int x=Width*i/n,w=Width*(i+1)/n-x;
                var touch=first+i;
                bool on=i==page,hot=touch==hover;
                // As on the game's own keys: a thin green frame, white for the page that is shown.
                if(hot)Box(x+4,7,w-8,TabH-16,White);else Frame(x+4,7,w-8,TabH-16,2,on?White:Rim);
                int cut=Width==TallW?3:2;
                Fit(x+w/2,cut==3?14:17,names[i],cut,hot?Ink:on?White:Text,w-14,0);
                Touchable(x,0,w,TabH,touch);
            }
        }
        /// <summary>Glass key. state: 0 off, 1 on, 2 in transit or caution, -1 not available.</summary>
        void Key(int x,int y,int w,int h,string top,string bottom,int state,Touch touch)
        {
            bool hot=touch!=Touch.None && touch==hover;
            var tint=state==1?White:state==2?Amber:state<0?Rim:Text;
            Plate(x,y,w,h,hot?White:Card,hot?White:state==0?Edge:tint);
            if(bottom==null)Fit(x+w/2,y+(h-caps[2])/2,top,2,hot?Ink:state==0?Green:tint,w-10,0);
            else
            {
                Fit(x+w/2,y+h-36,top,2,hot?Ink:state<0?Rim:Text,w-12,0);
                Fit(x+w/2,y+14,bottom,3,hot?Ink:state==0?Green:tint,w-12,0);
            }
            if(state>=0)Touchable(x,y,w,h,touch);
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
    }

    /// <summary>Every page of the glass. The order makes the kind of canvas, see InstrumentPanel.Kind.</summary>
    internal enum Page
    {
        Flight, Map, Engines, Fuel, Aar, Load, Status,                                          // tall, 720 x 960
        Camera, Systems, Rcvr, FlightStrip, MapStrip, EngineStrip, FuelStrip,                   // side window, 560 x 960
        Control, Offload,                                                                       // control display units, 480 x 408
        Standby, Panorama, BoomView, ArsOffload, ArsReceivers                                   // 320 x 320, 960 x 384, 928 x 576, 896 x 576 twice
    }
    /// <summary>Keys. The first two groups run parallel to the tall and the side pages.</summary>
    internal enum Touch
    {
        None, Pfd, Nav, Eng, Fuel, Aar, Load, Status, Cam, Sys, Rcvr, PfdSide, NavSide, EngSide, FuelSide,
        RangeUp, RangeDown,
        Gear, NavLights, Radar, Counter, Dimmer, Brighter, Assist, Ignition,
        Boom, BreakOff, TrackHold, Limit, CargoDoor
    }

    /// <summary>Refuelling system and flight deck state beside Readings. Filled by Displays.cs on the main thread.</summary>
    internal sealed class Tanker
    {
        internal bool fitted;                            // the refuelling plugin serves this aircraft
        // Boom state: STOWED DEPLOYING READY TRACKING CONTACT DISCONNECT BREAKAWAY STOWING FAULT. level: 0 normal, 1 at work (white), 2 caution, 3 fault.
        internal string state="STOWED"; internal int level;
        internal bool wantOut,mayDeploy; internal string refusal;        // boom order; why it cannot go out (GEAR DOWN, TOO LOW, BOOM LOST, HOST ONLY, NO REFUELING), null = it can
        internal bool trackHold;
        internal float given,rate,givable,reserve=8000,limit;    // kg given since take-off, kg/s now, kg left to give, kg never given, kg for each receiver (0 = until full)
        // aircraft at the boom
        internal bool receiver,contact,inBox,flash; internal string name,phase="";     // phase: CALLED JOIN WAIT PRECONTACT CLOSING CONTACT LEAVING
        internal float range,closure,upDown,foreAft,leftRight;   // m, m/s (+ = closing), director lights -1..1 (+ = go up, forward, right)
        internal float right,above,ahead;                        // receptacle minus contact point in the frame of the tanker, m
        internal float taken,rcvrFuel,rcvrMax;                   // kg
        // limits of the boom, degrees down, degrees each side, metres of tube
        internal float minElevation=20,maxElevation=40,maxAzimuth=19,minExtension=1.83f,maxExtension=6.4f,travel=6.4f,trailElevation=30,trailExtension=3.66f,retracted=10.85f;
        internal float boxLow=22,boxHigh=38,boxSide=12,boxIn=2.26f,boxOut=5.86f;       // where the boom may take a receiver, same units
        internal string why;                                     // reason of the last disconnect, for 10 s, else null
        internal float seconds;                                  // running clock 0..60 for moving marks
        // requests in order (0 = at the boom) and friendly aircraft near by, nearest first
        internal readonly Row[] queue=new Row[3],near=new Row[8]; internal int queued,nearCount,nearTotal;
        internal float speedbrake,trim;                          // 0..1; degrees of the stabiliser, minus = leading edge down
        internal struct Row{internal string name,phase;internal float bearing,range,height,speed,fuel;internal bool able,contact;}      // degrees, m, m, m/s, 0..1; able = can take fuel
    }
}
