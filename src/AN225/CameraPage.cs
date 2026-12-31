using System;
using UnityEngine;

namespace AN225
{
    internal sealed partial class InstrumentPanel
    {
        /// <summary>CAM side window: the picture above, rear ramp and doors as they stand and the load below.</summary>
        internal void Sensor(Readings r)
        {
            Picture(10,602,544,306);
            Label(20,556,"RAMP",3,Text,-1);Fit(540,552,RampWord(r),4,RampTone(r),380,1);
            Rule(12,540,Width-20);
            Profile(r,14,356,16.4f,44.9f,77.7f);
            Rule(12,334,Width-20);
            Label(20,290,"ON BOARD",2,Text,-1);Count(540,286,r.itemsLeft,r.itemCount,4,r.itemsLeft>0?Green:Dim);
            Label(20,240,"NEXT",2,Text,-1);
            if(r.nextItem>=0 && r.nextItem<r.itemCount)Fit(540,238,r.items[r.nextItem].name,3,White,420,1);else Label(540,238,"---",3,Dim,1);
            Line(20,190,250,"DOORS",DoorWord(r),2,r.aftDoor>.02f?White:Green);
            Line(306,190,234,"HOLD",r.holdSelected?"ARMED":"SAFE",2,r.holdSelected?White:Green);
            Line(20,152,250,"SPEED",Round(r.speed*Knots),0,"KT",2,r.speed>r.dropFast&&r.holdSelected?Amber:Green);
            Line(306,152,234,"BELOW",Round(Height_(r,r.agl)),0,HeightUnit(r),2,Green);
            Cue(r,14,74,Width-28,58,4);
            Head(r.targetFeed?"TARGET CAMERA":r.nativeFeed?"NOSE CAMERA":"HOLD CAMERA",r);
            Tabs(WideTabs,0,Touch.Cam);
        }

        /// <summary>Size of the developed camera picture = window of the loadmaster's camera page, 16:9. The side window crops the same picture.</summary>
        internal const int FeedW=896,FeedH=504;
        /// <summary>Right screen of the loadmaster: the camera over the ramp.</summary>
        void LoadView(Readings r)
        {
            Picture(16,12,FeedW,FeedH);
            Head("HOLD CAMERA",r);
        }

        // ---- camera picture: made ready off the main thread, see VideoDisplay ----
        readonly byte[] tone=new byte[256];
        readonly Color32[] glow=new Color32[256+2*Grain];
        const int Grain=7;
        sbyte[] noise;
        float dark=8,bright=200;
        /// <summary>Different brightness steps in the newest picture. An empty picture has one or two.</summary>
        internal int steps;
        /// <summary>Camera picture on a green phosphor tube: brightness only, automatic gain, a little grain, then the frame lines of the camera.
        /// apart = seconds since the picture before.</summary>
        internal void Develop(Color32[] raw,int w,int h,int frame,float apart)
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
            // Gain from the darkest and brightest two percent, followed slowly like a real camera.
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
            Lines(w,h);
        }
        static int Grey8(Color32 c)=>(c.r*77+c.g*150+c.b*29)>>8;
        /// <summary>Corner marks, centre cross and the camera's name. The side window cuts both ends, so all of it stays 32 px inside its share.</summary>
        void Lines(int w,int h)
        {
            const int x0=36,y0=26,arm=44;
            for(int i=0;i<4;i++)
            {
                int x=i%2==0?x0:w-x0,y=i<2?y0:h-y0,dx=i%2==0?1:-1,dy=i<2?1:-1;
                Stroke(x,y,x+dx*arm,y,2.4f,Green);Stroke(x,y,x,y+dy*arm,2.4f,Green);
            }
            Stroke(w/2-26,h/2,w/2-8,h/2,2,Green);Stroke(w/2+8,h/2,w/2+26,h/2,2,Green);Stroke(w/2,h/2-26,w/2,h/2-8,2,Green);Stroke(w/2,h/2+8,w/2,h/2+26,2,Green);
            Label(x0+16,h-y0-34,"RAMP CAM",2,Green,-1);
        }
    }
}
