using System;
using UnityEngine;

namespace F15EX
{
    // EW: who sees me, who shoots at me, and what can I answer?
    internal sealed partial class InstrumentPanel
    {
        const int RoseX=180,RoseY=510,RoseR=154;
        readonly int[] busy=new int[4*48];int busyCount;             // boxes of the rose that carry a symbol or a name already
        void Claim(int x,int y,int w,int h)
        {
            if(busyCount+4>busy.Length)return;
            busy[busyCount++]=x;busy[busyCount++]=y;busy[busyCount++]=w;busy[busyCount++]=h;
        }
        bool Free(int x,int y,int w,int h)
        {
            if(x<4 || x+w>356 || y<330 || y+h>694)return false;
            for(int i=0;i<busyCount;i+=4)
                if(x<busy[i]+busy[i+2] && busy[i]<x+w && y<busy[i+1]+busy[i+3] && busy[i+1]<y+h)return false;
            return true;
        }
        /// <summary>Short name beside a symbol, at the first free one of six places. No name when all are taken: the list below has it.</summary>
        void Tag(int x,int y,string text,Color32 c)
        {
            if(string.IsNullOrEmpty(text))return;
            var s=text.AsSpan();
            if(s.Length>10)s=s.Slice(0,10);
            s=s.TrimEnd();
            int w=Measure(s,0);
            const int h=20;
            for(int k=0;k<6;k++)
            {
                int u=k==2?x+16:k==3?x-16-w:x-w/2,v=k==0?y-34:k==1?y+16:k<4?y-10:k==4?y-56:y+38;
                if(!Free(u-2,v-1,w+4,h+2))continue;
                Type(u,v,s,0,c,-1,1);Claim(u-2,v-1,w+4,h+2);
                return;
            }
        }
        static readonly string[] Winds={"N","E","S","W"};

        internal void Warfare(Readings r)
        {
            Clear(Ink);
            busyCount=0;
            float up=float.IsNaN(r.heading) || float.IsInfinity(r.heading)?0:r.heading;
            Arc(RoseX,RoseY,RoseR,0,360,2,Edge);Arc(RoseX,RoseY,RoseR*.5f,0,360,1.4f,Rim);
            for(int a=0;a<360;a+=10)Radial(RoseX,RoseY,a-up,RoseR-(a%30==0?12:6),RoseR,a%30==0?2:1.4f,Edge);
            for(int i=0;i<4;i++)
            {
                float a=(i*90-up)*Rad;
                int x=RoseX+Round(MathF.Sin(a)*(RoseR+15)),y=RoseY+Round(MathF.Cos(a)*(RoseR+15))-9;
                Label(x,y,Winds[i],0,Text);Claim(x-8,y-2,16,23);
            }
            Claim(RoseX-9,RoseY+RoseR-12,18,16);
            Arrow(RoseX,RoseY+RoseR-1,0,6,9,White);
            Airplane(r,RoseX,RoseY+22,2.3f,false,Ink,White,1.2f);
            Claim(RoseX-16,RoseY-24,32,48);
            // Radars and jammers: strong ones stand near the middle.
            for(int i=0;i<r.emitterCount;i++)
            {
                ref var e=ref r.emitters[i];
                if(!Bearing(e.bearing,up,Strength(e.ratio),out int x,out int y))continue;
                Claim(x-14,y-14,28,28);
            }
            for(int i=0;i<r.threats;i++)if(Bearing(r.threat[i],up,Near(r.threatRange[i]),out int x,out int y))Claim(x-12,y-12,24,24);
            for(int i=0;i<r.emitterCount;i++)
            {
                ref var e=ref r.emitters[i];
                if(!Bearing(e.bearing,up,Strength(e.ratio),out int x,out int y))continue;
                var c=Mix(e.target||e.jams?Fire:e.seen?Amber:Green,Ink,(int)(150*Clamp(e.age,0,1)));
                if(e.jams){Stroke(x-9,y+9,x+2,y+1,2.4f,c);Stroke(x+2,y+1,x-3,y-2,2.4f,c);Stroke(x-3,y-2,x+9,y-10,2.4f,c);}
                else if(e.air){Stroke(x-10,y-5,x,y+8,e.seen?4:2,c);Stroke(x,y+8,x+10,y-5,e.seen?4:2,c);}
                else if(e.seen)Disc(x,y,7,c);
                else Arc(x,y,7,0,360,2,c);
                if(e.target)Frame(x-14,y-14,29,29,2,c);
                Tag(x,y,e.name,c);
            }
            for(int i=0;i<r.threats;i++)
            {
                if(!Bearing(r.threat[i],up,Near(r.threatRange[i]),out int x,out int y))continue;
                float a=r.threat[i]-up;
                Radial(RoseX,RoseY,a,26,MathF.Max(26,RoseR*Near(r.threatRange[i])-12),1.6f,Fire);
                Arrow(x-9*MathF.Sin(a*Rad),y-9*MathF.Cos(a*Rad),a+180,8,20,Fire);
                Tag(x,y,r.threatSeeker[i],Fire);
            }

            // What this aircraft can answer.
            const int bx=364,bw=160;
            void Share(int y,string label,float v,Color32 c)
            {
                Cell(bx,y,bw,66,label,Text,Rim);
                ValueFit(bx+bw-24,y+13,Round(v*100),2,c,54,1);Label(bx+bw-8,y+13,"%",0,Text,1);
                Meter(bx+10,y+5,bw-20,5,v,c);
            }
            void Word(int y,string label,string text,Color32 c){Cell(bx,y,bw,66,label,Text,Rim);Fit(bx+bw-10,y+9,text,2,c,bw-20,1);}
            bool on=r.ecm>.02f;
            Word(626,"JAMMER",!r.jammerFitted?"NONE":on?"ON":"READY",!r.jammerFitted?Dim:on?White:Green);
            Share(556,"ECM",r.jammerFitted?r.ecm:float.NaN,on?White:Green);
            Share(486,"CHARGE",r.charge,r.charge<.25f?Amber:Green);
            Cell(bx,416,bw,66,"FLARES",Text,Rim);
            ValueFit(bx+bw-62,424,r.flares,2,r.flares<=0?Fire:r.flares*4<r.flaresFull?Amber:Green,86,1);
            Label(bx+bw-54,426,"/",1,Text);ValueFit(bx+bw-8,426,r.flaresFull,1,Text,38,1);
            Word(346,"RADAR",!r.radarFitted?"LOST":!r.radar?"SILENT":r.jammed?"JAMMED":"CLEAR",!r.radarFitted?Fire:r.jammed?Amber:r.radar?Green:Text);

            // Missiles first, then radars, the nearest answer for the crew in words.
            Box(0,322,Width,2,Edge);
            int count=r.missiles+r.emitterCount;
            Label(10,292,"THREATS",1,Text,-1);
            if(count==0)Label(10,240,"NONE HEARD",2,Dim,-1);else Value(518,292,count,1,r.missiles>0?Fire:Green,1);
            int row=0;
            for(int i=0;i<r.threats && row<4;i++,row++)
            {
                Line(row,r.threatSeeker[i],"MISSILE",r.threat[i],Fire);
                float d=Range(r,r.threatRange[i]);
                ValueFit(486,260-row*31,Round(d<1000?d*10:d),1,Fire,70,1,d<1000?2:1,d<1000?1:0);Label(492,260-row*31,RangeUnit(r),0,Text,-1);
            }
            for(int pass=0;pass<3;pass++)
                for(int i=0;i<r.emitterCount && row<4;i++)
                {
                    ref var e=ref r.emitters[i];
                    int rank=e.target||e.jams?0:e.seen?1:2;
                    if(rank!=pass)continue;
                    Line(row++,e.name,e.jams?"JAMS":e.target?"LOCK":e.seen?"SEES":"SCAN",e.bearing,rank==0?Fire:rank==1?Amber:Green);
                }
            void Line(int at,string name,string kind,float bearing,Color32 c)
            {
                int y=260-at*31;
                Fit(10,y,name??"---",1,c,192);Label(214,y,kind,1,c,-1);
                Value(400,y,Round((bearing+360)%360)%360,1,c,1,3,0,false,true);
            }

            bool hot=Hot(Touch.Counter);
            if(hot)Box(4,82,346,76,White);else Frame(4,82,346,76,2,Edge);
            Label(14,130,"COUNTERMEASURE",0,hot?Ink:Text,-1);Fit(14,92,r.counter,2,hot?Ink:Green,240);
            ValueFit(340,92,r.counterLeft,3,hot?Ink:r.counterLeft>0?Green:Fire,84,1);
            Touchable(4,82,346,76,Touch.Counter);
            hot=Hot(Touch.Radar) && r.radarFitted;
            if(hot)Box(356,82,168,76,White);else Frame(356,82,168,76,2,r.radarFitted?Edge:Rim);
            Label(366,130,"RADAR",0,hot?Ink:Text,-1);Label(514,92,!r.radarFitted?"NONE":r.radar?"ON":"OFF",2,hot?Ink:r.radar?Green:Dim,1);
            if(r.radarFitted)Touchable(356,82,168,76,Touch.Radar);
            Head("EW",r);
            Tabs(10);
        }
        /// <summary>Place on the rose as a share of its radius: 1 at the edge where a radar begins to see this aircraft, near the middle at ten times that.</summary>
        static float Strength(float ratio)=>ratio>1?1-.62f*MathF.Min(1,MathF.Log10(ratio)):.95f;
        /// <summary>Missiles by distance: 1 = 30 km and more.</summary>
        static float Near(float metres)=>Clamp(metres/30000,.3f,.95f);
        static bool Bearing(float bearing,float up,float share,out int x,out int y)
        {
            float a=(bearing-up)*Rad;
            x=RoseX+Round(MathF.Sin(a)*share*RoseR);y=RoseY+Round(MathF.Cos(a)*share*RoseR);
            return MathF.Abs(bearing)<1000 && share>=0;
        }
    }
}
