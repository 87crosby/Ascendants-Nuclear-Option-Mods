using System;
using System.IO;
using UnityEngine;

namespace MIG35.Runtime
{
    // The drawing code is independent of the simulation clock and camera.
    // Pages are authored in panel units with the origin lower left, S pixels to
    // the unit. Every edge is resolved analytically at the texture resolution,
    // so a hairline survives both the seated view and full zoom.
    internal sealed partial class InstrumentPanel
    {
        internal readonly int Width,Height;
        readonly float S;
        internal readonly Color32[] Pixels;
        float Wide=>Width/S;
        float Tall=>Height/S;
        internal InstrumentPanel(int width,int height,float scale=4f/3)
        {
            Width=width;Height=height;S=scale;
            Pixels=new Color32[width*height];
        }
        static Color32 Rgb(byte r, byte g, byte b) => new Color32(r,g,b,255);

        // Phosphor green on black, as on the game's own cockpit displays. White
        // belongs to needles, pointers and the airframe drawing, yellow to fuel.
        // Amber and red only appear on a fault.
        static readonly Color32 Black=Rgb(0,1,1), Fill1=Rgb(0,30,5), Dim=Rgb(0,84,12),
            Line1=Rgb(0,124,20), Text=Rgb(8,172,32), Green=Rgb(24,234,48),
            White=Rgb(236,240,236), Key=Rgb(196,200,196), Olive=Rgb(176,172,10),
            Fuel=Rgb(204,246,12), Amber=Rgb(255,158,10), Red=Rgb(255,46,30), RedFill=Rgb(62,6,3), AmberFill=Rgb(52,30,0);
        const float Rad = MathF.PI/180f;
        static int Round(float n) => (int)MathF.Round(n);
        static Color32 Mix(Color32 a,Color32 b,int t)
        {
            int u=255-t;
            return Rgb((byte)((a.r*u+b.r*t+127)/255),(byte)((a.g*u+b.g*t+127)/255),(byte)((a.b*u+b.b*t+127)/255));
        }
        void Clear() => Array.Fill(Pixels,Black);

        // Masks of an original fixed pitch alphabet. Lookup never requests a
        // Unity font atlas at runtime.
        struct Letter
        {
            internal int left,bottom,w,h,advance;
            internal byte[] ink;
        }
        const int Sizes=6, Glyphs=96;
        static readonly Letter[] letters = ReadFont();
        static Letter[] ReadFont()
        {
            var table=new Letter[Sizes*Glyphs];
            using (var input=new BinaryReader(typeof(InstrumentPanel).Assembly.GetManifestResourceStream("MIG35.Runtime.PanelType")))
            {
                for (int i=0;i<table.Length;i++)
                {
                    ref var g=ref table[i];
                    g.left=input.ReadSByte();g.bottom=input.ReadSByte();
                    g.w=input.ReadByte();g.h=input.ReadByte();g.advance=input.ReadByte();
                    g.ink=input.ReadBytes(g.w*g.h);
                }
                if (input.BaseStream.Position!=input.BaseStream.Length) throw new InvalidDataException("MIG35.Runtime panel type");
            }
            return table;
        }
        static int Index(char c,int size) => size*Glyphs+(c=='°'?Glyphs-1:c-32);
        static int Span(ReadOnlySpan<char> text,int size)
        {
            int w=0;
            foreach(char c in text)w+=letters[Index(c,size)].advance;
            return w;
        }

        readonly char[] digits=new char[20];
        // align = -1 left, 0 centered, 1 right. y is the baseline.
        void Label(float x,float y,string text,int size,Color32 color,int align=0)
            => Type(x,y,text.AsSpan(),size,color,align);
        void Value(float x,float y,int number,int size,Color32 color,int align=0,int places=1,
                   int decimals=0,bool signed=false,bool degrees=false)
            => Type(x,y,Digits(number,places,decimals,signed,degrees),size,color,align);
        ReadOnlySpan<char> Digits(int number,int places=1,int decimals=0,bool signed=false,bool degrees=false)
        {
            // A reading that is not a number converts to the lowest integer.
            if(number==int.MinValue)return "---".AsSpan();
            int p=digits.Length;
            if(degrees)digits[--p]='°';
            int remaining=Math.Abs(number),count=0;
            do
            {
                digits[--p]=(char)('0'+remaining%10);
                remaining/=10;
                if (++count==decimals) digits[--p]='.';
            } while(remaining>0 || count<places || count<=decimals);
            if(number<0)digits[--p]='-';
            else if(signed && number!=0)digits[--p]='+';
            return digits.AsSpan(p);
        }
        void Type(float ax,float ay,ReadOnlySpan<char> text,int size,Color32 color,int align)
        {
            int w=Span(text,size),x=Round(ax*S),y=Round(ay*S);
            // Every cell ends in a gap of about a third of its width.
            int gap=letters[Index(' ',size)].advance/3;
            x-=align==1?w-gap:align==0?(w-gap)/2:0;
            foreach(char c in text)
            {
                ref var g=ref letters[Index(c,size)];
                int left=x+g.left,upper=y+g.bottom+g.h-1;
                for(int iy=0;iy<g.h;iy++)
                {
                    int py=upper-iy;
                    if((uint)py>=Height)continue;
                    int dst=py*Width+left, src=iy*g.w;
                    for(int ix=Math.Max(0,-left),end=Math.Min(g.w,Width-left);ix<end;ix++)
                    {
                        int alpha=g.ink[src+ix];
                        if(alpha!=0)Pixels[dst+ix]=alpha==255?color:Mix(Pixels[dst+ix],color,alpha);
                    }
                }
                x+=g.advance;
            }
        }
        // Text centered on a point and turned clockwise with a moving scale.
        void Turned(float ax,float ay,ReadOnlySpan<char> text,int size,Color32 color,float sine,float cosine)
        {
            int gap=letters[Index(' ',size)].advance/3;
            float x=-(Span(text,size)-gap)*.5f, cap=letters[Index('I',size)].h*.5f;
            float cx=ax*S,cy=ay*S;
            foreach(char c in text)
            {
                ref var g=ref letters[Index(c,size)];
                if(g.w>0)
                {
                    float u0=x+g.left,v0=g.bottom-cap-letters[Index('I',size)].bottom;
                    float mu=u0+g.w*.5f,mv=v0+g.h*.5f,r=.5f*MathF.Sqrt(g.w*g.w+g.h*g.h)+1;
                    float mx=cx+mu*cosine+mv*sine,my=cy-mu*sine+mv*cosine;
                    for(int py=Math.Max(0,(int)(my-r)),yEnd=Math.Min(Height-1,(int)(my+r));py<=yEnd;py++)
                        for(int px=Math.Max(0,(int)(mx-r)),xEnd=Math.Min(Width-1,(int)(mx+r));px<=xEnd;px++)
                        {
                            float dx=px-cx,dy=py-cy;
                            float u=dx*cosine-dy*sine-u0,v=g.h-1-(dx*sine+dy*cosine-v0);
                            int iu=(int)MathF.Floor(u),iv=(int)MathF.Floor(v);
                            if(iu<-1 || iv<-1 || iu>=g.w || iv>=g.h)continue;
                            float fu=u-iu,fv=v-iv;
                            float a=(Ink(g,iu,iv)*(1-fu)+Ink(g,iu+1,iv)*fu)*(1-fv)+
                                (Ink(g,iu,iv+1)*(1-fu)+Ink(g,iu+1,iv+1)*fu)*fv;
                            if(a>1){int i=py*Width+px;Pixels[i]=Mix(Pixels[i],color,(int)a);}
                        }
                }
                x+=g.advance;
            }
        }
        static int Ink(in Letter g,int x,int y) => (uint)x<(uint)g.w && (uint)y<(uint)g.h?g.ink[y*g.w+x]:0;

        void Box(float x,float y,float w,float h,Color32 color)
        {
            int x0=Math.Max(Round(x*S),0),x1=Math.Min(Width,Round((x+w)*S));
            if(x1<=x0)return;
            for(int row=Math.Max(0,Round(y*S)),end=Math.Min(Height,Round((y+h)*S));row<end;row++)
                Array.Fill(Pixels,color,row*Width+x0,x1-x0);
        }
        // Thin rule around a group, brighter toward its corners.
        void Cell(float x,float y,float w,float h,Color32 color,float weight=1.7f)
        {
            int x0=Round(x*S),x1=Round((x+w)*S)-1,y0=Round(y*S),y1=Round((y+h)*S)-1,n=Math.Max(1,Round(weight*S));
            void Edge(int from,int to,int a,int b,bool flat)
            {
                float half=MathF.Max(1,(to-from)*.5f),mid=(from+to)*.5f;
                for(int i=Math.Max(0,from);i<=to;i++)
                {
                    float q=MathF.Abs(i-mid)/half;
                    var c=Mix(Black,color,(int)(255*(.66f+.34f*q*q*q*q)));
                    for(int k=0;k<n;k++)
                        if(flat){Pixels[(a+k)*Width+i]=c;Pixels[(b-k)*Width+i]=c;}
                        else {Pixels[i*Width+a+k]=c;Pixels[i*Width+b-k]=c;}
                }
            }
            Edge(x0,x1,y0,y1,true);Edge(y0,y1,x0,x1,false);
        }
        void Blend(int x,int y,float coverage,Color32 color)
        {
            if(coverage<=.004f || (uint)x>=Width || (uint)y>=Height)return;
            int i=y*Width+x;
            Pixels[i]=coverage>=1?color:Mix(Pixels[i],color,(int)(coverage*255));
        }
        // Square-ended line of an exact width, resolved by distance.
        void Line(float ax,float ay,float bx,float by,float weight,Color32 color)
        {
            ax*=S;ay*=S;bx*=S;by*=S;
            float dx=bx-ax,dy=by-ay,length=MathF.Sqrt(dx*dx+dy*dy);
            if(length<.01f)return;
            dx/=length;dy/=length;
            float half=weight*S*.5f,mx=(ax+bx)*.5f,my=(ay+by)*.5f,reach=length*.5f;
            float ex=MathF.Abs(dx)*reach+MathF.Abs(dy)*half+1,ey=MathF.Abs(dy)*reach+MathF.Abs(dx)*half+1;
            int y0=Math.Max(0,(int)(my-ey)),y1=Math.Min(Height-1,(int)(my+ey));
            for(int y=y0;y<=y1;y++)
            {
                float v=y+.5f-my,lo=mx-ex,hi=mx+ex;
                // Skip to the part of this row within reach of the stroke.
                if(MathF.Abs(dy)>.02f)
                {
                    float c=mx+v*dx/dy,r=(half+1)/MathF.Abs(dy);
                    lo=MathF.Max(lo,c-r);hi=MathF.Min(hi,c+r);
                }
                for(int x=Math.Max(0,(int)lo),end=Math.Min(Width-1,(int)hi);x<=end;x++)
                {
                    float u=x+.5f-mx;
                    float side=half+.5f-MathF.Abs(u*dy-v*dx),along=reach+.5f-MathF.Abs(u*dx+v*dy);
                    if(side>0 && along>0)Blend(x,y,MathF.Min(1,side)*MathF.Min(1,along),color);
                }
            }
        }
        void Radial(float x,float y,float angle,float from,float to,float weight,Color32 c)
        {
            float a=MathF.Sin(angle*Rad),b=MathF.Cos(angle*Rad);
            Line(x+a*from,y+b*from,x+a*to,y+b*to,weight,c);
        }
        // Angles run clockwise from twelve o'clock.
        void Arc(float x,float y,float radius,float from,float to,float weight,Color32 color)
        {
            x*=S;y*=S;radius*=S;
            float half=weight*S*.5f,outer=radius+half+.5f,inner=MathF.Max(0,radius-half-.5f);
            bool full=to-from>=360;
            float mid=(from+to)*.5f*Rad,limit=MathF.Cos((to-from)*.5f*Rad),mx=MathF.Sin(mid),my=MathF.Cos(mid);
            for(int py=Math.Max(0,(int)(y-outer)),end=Math.Min(Height-1,(int)(y+outer));py<=end;py++)
            {
                float v=py+.5f-y,o=outer*outer-v*v,i=inner*inner-v*v;
                if(o<=0)continue;
                o=MathF.Sqrt(o);i=i>0?MathF.Sqrt(i):0;
                for(int side=-1;side<=1;side+=2)
                {
                    float a=side<0?x-o:x+i,b=side<0?x-i:x+o;
                    for(int px=Math.Max(0,(int)a),stop=Math.Min(Width-1,(int)b);px<=stop;px++)
                    {
                        float u=px+.5f-x;
                        if((side<0)!=(u<0))continue;
                        float r=MathF.Sqrt(u*u+v*v);
                        if(!full && (u*mx+v*my)<limit*r)continue;
                        Blend(px,py,MathF.Min(1,half+.5f-MathF.Abs(r-radius)),color);
                    }
                }
            }
        }
        void Disc(float x,float y,float radius,Color32 color)
        {
            x*=S;y*=S;radius*=S;
            for(int py=(int)(y-radius)-1;py<=y+radius+1;py++)
                for(int px=(int)(x-radius)-1;px<=x+radius+1;px++)
                {
                    float u=px+.5f-x,v=py+.5f-y;
                    Blend(px,py,MathF.Min(1,radius+.5f-MathF.Sqrt(u*u+v*v)),color);
                }
        }
        // Convex outline in either winding. Used for pointers and readout tabs.
        void Fill(ReadOnlySpan<float> xy,Color32 color)
        {
            int n=xy.Length/2;
            float area=0,x0=1e9f,x1=-1e9f,y0=1e9f,y1=-1e9f;
            for(int i=0;i<n;i++)
            {
                int j=(i+1)%n;
                area+=xy[2*i]*xy[2*j+1]-xy[2*j]*xy[2*i+1];
                x0=MathF.Min(x0,xy[2*i]);x1=MathF.Max(x1,xy[2*i]);
                y0=MathF.Min(y0,xy[2*i+1]);y1=MathF.Max(y1,xy[2*i+1]);
            }
            float wind=area<0?-1:1;
            for(int py=Math.Max(0,(int)(y0*S)-1);py<=y1*S+1 && py<Height;py++)
                for(int px=Math.Max(0,(int)(x0*S)-1);px<=x1*S+1 && px<Width;px++)
                {
                    float cover=1;
                    for(int i=0;i<n && cover>0;i++)
                    {
                        int j=(i+1)%n;
                        float ex=(xy[2*j]-xy[2*i])*S,ey=(xy[2*j+1]-xy[2*i+1])*S;
                        float inv=1f/MathF.Max(.001f,MathF.Sqrt(ex*ex+ey*ey));
                        cover=MathF.Min(cover,.5f+wind*inv*(ex*(py+.5f-xy[2*i+1]*S)-ey*(px+.5f-xy[2*i]*S)));
                    }
                    if(cover>0)Blend(px,py,cover,color);
                }
        }
        void Outline(ReadOnlySpan<float> xy,float weight,Color32 color)
        {
            for(int i=0,n=xy.Length/2;i<n;i++)
            {
                int j=(i+1)%n;
                float dx=xy[2*j]-xy[2*i],dy=xy[2*j+1]-xy[2*i+1],k=weight*.5f/MathF.Max(.01f,MathF.Sqrt(dx*dx+dy*dy));
                Line(xy[2*i]-dx*k,xy[2*i+1]-dy*k,xy[2*j]+dx*k,xy[2*j+1]+dy*k,weight,color);
            }
        }
        // Soft translucent wedge between two bearings.
        void Sector(float x,float y,float radius,float from,float to,Color32 color)
        {
            x*=S;y*=S;radius*=S;
            float mid=(from+to)*.5f*Rad,limit=MathF.Cos((to-from)*.5f*Rad),mx=MathF.Sin(mid),my=MathF.Cos(mid);
            for(int py=Math.Max(0,(int)(y-radius));py<=y+radius && py<Height;py++)
                for(int px=Math.Max(0,(int)(x-radius));px<=x+radius && px<Width;px++)
                {
                    float u=px+.5f-x,v=py+.5f-y,r=MathF.Sqrt(u*u+v*v);
                    if(r<radius && u*mx+v*my>=limit*r)Blend(px,py,.16f+.34f*r/radius,color);
                }
        }
        // Open instrument arc with its reading in the clear upper quadrant.
        void Gauge(float x,float y,float r,float part,Color32 needle,bool redline)
        {
            const float low=90,high=300;
            Arc(x,y,r,low,high,2.6f,Dim);
            Radial(x,y,low,r-6,r+1,2f,Line1);Radial(x,y,high,r-7,r+4,2.4f,redline?Red:Line1);
            if(part>=0)Radial(x,y,low+(high-low)*Math.Clamp(part,0f,1f),0,r-1,2.8f,needle);
            Disc(x,y,2.8f,Line1);
        }
    }
}
