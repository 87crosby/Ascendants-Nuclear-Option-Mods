using System;
using UnityEngine;

namespace BSO1
{
    internal sealed partial class InstrumentPanel
    {
        /// <summary>CAM side window: the picture above, the choice of camera, then what the pilots need to land with it.</summary>
        internal void Sensor(Readings r)
        {
            // With AUTO there is no picture in cruise: the page says when it comes.
            if(r.view!=0 || r.viewMode!=0)Picture(8,404,FeedW,FeedH);
            else
            {
                Frame(8,404,FeedW,FeedH,2,Rim);
                Label(8+FeedW/2,404+FeedH/2+6,"CAMERA OFF",3,Text);Label(8+FeedW/2,404+FeedH/2-32,"AUTO SHOWS THE RUNWAY WHEN LOW",1,Dim);
            }
            for(int i=0;i<4;i++)
            {
                bool on=r.viewMode==i;
                Key(12+i*136,338,128,54,ViewKeys[i],null,on?1:0,Touch.ViewAuto+i);
            }
            const int L=12,Rr=286,w=262;
            Card_(L,246,w,"KT",Text);ValueFit(L+w-12,260,Round(MathF.Max(0,r.speed*Knots)),5,Speeding(r)?Fire:Green,w-70,1);
            Radio(r,Rr,246,w,5);
            Climb(r,Rr,160,w,5);
            // Nose attitude against the angle at which the nozzles touch the runway.
            bool near=r.moving && r.gear!="UP" && r.agl<150;
            Card_(L,160,w,"PITCH",Text);ValueFit(L+w-12,174,Round(r.pitch*10),5,near&&r.pitch>TailTouch-1.5f?Fire:Green,w-116,1,2,1,true);
            Line(20,114,250,"GEAR",r.gear,2,GearTone(r));
            Label(294,114,"TAIL",2,Text,-1);Value(540,114,Round(TailTouch*10),2,near?Amber:Dim,1,2,1,false,true);
            if(r.steer>0)
            {
                Fit(20,76,r.steerName,2,White,350,-1);
                float d=Range(r,r.range);ValueFit(496,76,d<100?Round(d*10):Round(d),2,Green,100,1,d<100?2:1,d<100?1:0);Label(504,78,RangeUnit(r),1,Dim,-1);
            }
            Head(r.view==1?"NOSE CAMERA":r.view==2?"BELLY CAMERA":r.view==3?"TARGET CAMERA":"CAMERA",r);
            Tabs(WideTabs,0,Touch.Cam);
        }
        internal static readonly string[] ViewKeys={"AUTO","NOSE","BELLY","TARGET"};

        /// <summary>Size of the camera picture = its window on the page, 16:10.</summary>
        internal const int FeedW=544,FeedH=340;
        /// <summary>What is drawn over a picture of the own cameras. Pixels from its middle; horizon and path only for the camera that looks ahead.</summary>
        internal struct Sight{internal bool ahead;internal float sine,cosine,horizon,pathX,pathY;internal bool path;internal string name;}

        // ---- camera picture: made ready off the main thread, see VideoDisplay ----
        readonly byte[] tone=new byte[256];
        readonly Color32[] glow=new Color32[256+2*Grain];
        const int Grain=7;
        sbyte[] noise;
        float dark=8,bright=200;
        /// <summary>Different brightness steps in the newest picture. An empty picture has one or two.</summary>
        internal int steps;
        /// <summary>Camera picture on a green phosphor tube: brightness only, automatic gain, a little grain, then the lines over the picture.
        /// apart = seconds since the picture before.</summary>
        internal void Develop(Color32[] raw,int w,int h,int frame,float apart,in Sight sight)
        {
            if(Pixels==null || Pixels.Length!=w*h)Pixels=new Color32[w*h];
            Width=w;Height=h;
            if(noise==null)
            {
                var dice=new System.Random(17);
                noise=new sbyte[8192];
                for(int i=0;i<noise.Length;i++)noise[i]=(sbyte)Math.Round((dice.NextDouble()+dice.NextDouble()-1)*Grain);
                for(int i=0;i<glow.Length;i++)
                {
                    float v=Clamp((i-Grain)/255f,0,1);
                    glow[i]=Rgb((byte)(4+126*v*v*v),(byte)(9+225*v),(byte)(5+20*v+58*v*v*v));
                }
            }
            // Gain from the darkest and brightest two percent, followed slowly.
            Span<int> count=stackalloc int[256];
            int all=0;
            for(int i=0;i<w*h;i+=13){count[Grey8(raw[i])]++;all++;}
            int cut=all/50,sum=0,lo=0,hi=255;
            steps=0;foreach(int c in count)if(c>0)steps++;
            while(lo<250 && (sum+=count[lo])<cut)lo++;
            sum=0;while(hi>5 && (sum+=count[hi])<cut)hi--;
            float pace=frame<2?1:1-MathF.Pow(.8f,apart/.083f);      // a fifth of the way at twelve pictures a second, most of it at one
            dark+=(lo-dark)*pace;bright+=(hi-bright)*pace;
            float span=Math.Max(48,bright-dark);                    // at most five times: a black night stays dark
            for(int i=0;i<256;i++)tone[i]=(byte)(14+176*MathF.Pow(Clamp((i-dark)/span,0,1),.9f));
            var px=Pixels;var n=noise;
            int at=frame*2741;
            for(int i=0;i<w*h;i++)px[i]=glow[tone[Grey8(raw[i])]+n[(i+at+(i>>13)*37)&8191]+Grain];
            Lines(w,h,sight);
        }
        static int Grey8(Color32 c)=>(c.r*77+c.g*150+c.b*29)>>8;
        /// <summary>Corner marks, name of the camera; ahead also the horizon and the point the aircraft flies to.</summary>
        void Lines(int w,int h,in Sight sight)
        {
            const int x0=14,y0=12,arm=34;
            for(int i=0;i<4;i++)
            {
                int x=i%2==0?x0:w-x0,y=i<2?y0:h-y0,dx=i%2==0?1:-1,dy=i<2?1:-1;
                Stroke(x,y,x+dx*arm,y,2.4f,Green);Stroke(x,y,x,y+dy*arm,2.4f,Green);
            }
            Label(x0+12,h-y0-32,sight.name,1,Green,-1);
            float cx=w*.5f,cy=h*.5f;
            if(!sight.ahead)
            {
                Stroke(cx-26,cy,cx-8,cy,2,Green);Stroke(cx+8,cy,cx+26,cy,2,Green);Stroke(cx,cy-26,cx,cy-8,2,Green);Stroke(cx,cy+8,cx,cy+26,2,Green);return;
            }
            // The horizon line turns with the bank. A gap in the middle keeps the runway free.
            float x1=cx+sight.sine*sight.horizon,y1=cy+sight.cosine*sight.horizon;
            for(int side=-1;side<=1;side+=2)Stroke(x1+side*70*sight.cosine,y1-side*70*sight.sine,x1+side*200*sight.cosine,y1-side*200*sight.sine,2.2f,White);
            if(!sight.path)return;
            float px=Clamp(cx+sight.pathX,20,w-20),py=Clamp(cy+sight.pathY,20,h-20);
            Arc(px,py,9,0,360,2.6f,White);Stroke(px-22,py,px-10,py,2.6f,White);Stroke(px+10,py,px+22,py,2.6f,White);Stroke(px,py+10,px,py+19,2.6f,White);
        }
    }
}
