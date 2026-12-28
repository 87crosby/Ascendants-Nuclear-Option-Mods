using System;
using UnityEngine;

namespace F15EX
{
    // OWS, the page special to this aircraft: up to 13 t hang on a 9 g airframe. How hard may I pull now, and what pulls back?
    internal sealed partial class InstrumentPanel
    {
        readonly float[] markX=new float[48],markY=new float[48],markH=new float[48];     // one for each entry of Readings.places; H = half height
        /// <summary>Every single round at its real place on the outline. shapes: a round with room around it is drawn in its true length, the others get
        /// a short mark. Marks that would lie on each other move outboard.</summary>
        void Rounds(Readings r,float cx,float top,float scale,bool shapes,out int left,out int all)
        {
            left=all=0;
            int count=Math.Min(r.placeCount,markX.Length);
            for(int i=0;i<count;i++)
            {
                ref var p=ref r.places[i];
                markX[i]=markY[i]=-999;markH[i]=0;
                if(!(MathF.Abs(p.x)<9) || !(p.s>-2 && p.s<24))continue;
                float x=cx+p.x*scale,y=top-p.s*scale,half=0;
                bool whole=shapes && !p.gun && !p.gone && !p.spent && p.length>.5f && p.length<9;
                if(whole)
                {
                    half=p.length*scale*.5f;
                    for(int j=0;j<count && whole;j++)
                    {
                        ref var q=ref r.places[j];
                        whole=j==i || q.gun || MathF.Abs(q.x-p.x)*scale>=9 || MathF.Abs(q.s-p.s)*scale>=half+(q.length<9?q.length*scale*.5f:0);
                    }
                }
                int d=p.x<-.05f?-1:p.x>.05f?1:0;
                if(!whole)
                {
                    half=8;
                    for(int pass=0;pass<8;pass++)
                    {
                        bool free=true;
                        for(int j=0;j<i;j++)
                        {
                            if(MathF.Abs(x-markX[j])>=8.5f || MathF.Abs(y-markY[j])>=half+markH[j])continue;
                            free=false;
                            float miss=half+markH[j]-MathF.Abs(y-markY[j]);
                            if(d==0)y=markY[j]-markH[j]-half-.5f;
                            else if(miss<5f)y+=(y<markY[j]?-1f:1f)*(miss+.5f);        // only the ends touch: a small step along the store keeps it on its place
                            else x=markX[j]+d*9;
                        }
                        if(free)break;
                    }
                    if(MathF.Abs(x-cx)>6.2f*scale)x=cx+p.x*scale;           // more than fit beside each other: they lie on one another
                }
                markX[i]=x;markY[i]=y;markH[i]=half;
                int u=Round(x),v=Round(y);
                if(p.gun){if(!p.gone)Stroke(x,y+12,x,y-8,3.2f,p.active?White:p.spent?Rim:Text);markH[i]=0;continue;}
                all++;
                if(p.gone){Stroke(x-4,y-6,x+4,y+6,2,Fire);Stroke(x-4,y+6,x+4,y-6,2,Fire);continue;}
                if(whole){left++;Round_(x,y,2*half,p.set<roundWidth.Length && roundWidth[p.set]>0?roundWidth[p.set]:5,1,p.active,3);continue;}
                Box(u-4,v-8,9,17,Ink);
                if(p.spent){Frame(u-2,v-6,5,13,1,Dim);continue;}
                left++;
                var c=p.active?White:Green;
                Box(u-2,v-6,5,11,c);Box(u-1,v+5,3,2,c);
            }
        }
        /// <summary>Cell with its unit small in the lower left corner.</summary>
        void Reading(int x,int y,int w,int h,string label,string unit,int number,Color32 tone,int places=1,int decimals=0)
        {
            Cell(x,y,w,h,label,Text,Rim);
            if(number>9999)unit=null;                       // a number as long as that needs the whole cell
            int u=unit==null?0:Measure(unit.AsSpan(),0)+6;
            if(unit!=null)Label(x+8,y+8,unit,0,Text,-1);
            ValueFit(x+w-8,y+6,number,3,tone,w-16-u,1,places,decimals);
        }

        internal void Overload(Readings r)
        {
            Clear(Ink);
            float share=r.loadLimit>0?r.g/r.loadLimit:0;
            var tone=share>1?Fire:share>.85f?Amber:Green;
            // Aircraft from above with every round.
            Airplane(r,130,690,13.4f,false,Ink,Dim);
            Rounds(r,130,690,13.4f,false,out int left,out int all);
            Label(8,668,"ROUNDS",0,Text,-1);
            int slash=Value_(8,638,left,1,left>0?Green:Dim);Label(slash,638,"/",1,Text,-1);Value_(slash+Measure("/".AsSpan(),1)+1,638,all,1,Text);

            Cell(266,596,258,96,"G",Text,share>1?Fire:Rim);ValueFit(514,606,Round(r.g*10),6,tone,200,1,2,1);
            bool hot=Hot(Touch.ResetG);
            if(hot)Box(266,518,128,72,White);else Frame(266,518,128,72,2,Edge);
            Label(276,560,"MAX G",1,hot?Ink:Text,-1);Label(274,526,"RST",0,hot?Ink:Dim,-1);
            ValueFit(386,524,Round(r.gMax*10),3,hot?Ink:r.gMax>r.loadLimit?Fire:Green,66,1,2,1);
            Touchable(266,518,128,72,Touch.ResetG);
            Reading(398,518,126,72,"ALLOWED",null,Round(r.loadLimit*10),White,2,1);
            Reading(266,440,128,72,"WEIGHT",r.imperial?"KLB":"T",Round(Load(r,r.mass)*10),r.mass>r.massMax?Fire:Green,2,1);
            float corner=r.liftMax>0?MathF.Sqrt(r.loadLimit/r.liftMax):float.NaN;
            Reading(398,440,126,72,"CORNER",SpeedUnit(r),Round(Speed(r,corner)),Green);

            // Share of the allowed load, 60 to 120 %.
            const int bx=14,by=370,bw=388,bh=20;
            int B(float percent)=>bx+Round(Clamp((percent-60)/60,0,1)*bw);
            Label(bx,by+30,"OVERLOAD",1,Text,-1);ValueFit(498,by-6,Round(share*100),4,tone,88,1);Label(503,by-6,"%",1,Text,-1);
            Box(bx,by,bw,bh,Well);Box(B(100),by,bx+bw-B(100),bh,RedFill);
            Box(bx,by,B(share*100)-bx,bh,tone);
            Mark_(85);Mark_(92);Mark_(96);Mark_(100);
            void Mark_(int percent)
            {
                int x=B(percent);
                Box(x-1,by-6,3,bh+12,percent==100?Fire:White);
                if(percent!=96)Value(x,by-28,percent,0,Text);
            }
            Diagram(r,share>1);
            Heaviest(r);
            Head("OWS",r);
            Tabs(1);
        }
        /// <summary>Number written to the right of x. Returns the pixel after it.</summary>
        int Value_(int x,int y,int number,int size,Color32 c)
        {
            Value(x,y,number,size,c,-1);
            int n=1;
            for(int k=number;k>=10;k/=10)n++;
            return x+n*(Measure("8".AsSpan(),size)+1);
        }

        /// <summary>Load factor over speed: where the wing lets go, the allowed load, the placard speed, and where the aircraft was in the last five seconds.</summary>
        void Diagram(Readings r,bool over)
        {
            const int gx=38,gy=112,gw=306,gh=216;
            const float lo=-3,hi=11;
            float top=r.speedLimit>50 && r.speedLimit<2000?r.speedLimit*1.08f:500;
            float X(float v)=>gx+Clamp(v/top,0,1)*gw;
            float Y(float n)=>gy+(Clamp(n,lo,hi)-lo)/(hi-lo)*gh;
            float limit=Clamp(r.loadLimit,1,hi-1),fast=Clamp(r.speedLimit,60,top);
            for(int n=0;n<=9;n+=3)
            {
                int y=Round(Y(n));
                Box(gx,y,gw,1,n==0?Edge:Rim);Value(gx-6,y-9,n,0,Text,1);
            }
            if(r.liftMax>0 && r.liftMax<1)
            {
                float corner=MathF.Min(MathF.Sqrt(limit/r.liftMax),fast);
                const int steps=20;
                for(int pass=0;pass<2;pass++)
                {
                    float lx=X(0),ly=Y(0);
                    if(pass==0)Point(lx,ly);
                    for(int i=1;i<=steps;i++)
                    {
                        float v=corner*i/steps,x=X(v),y=Y(MathF.Min(limit,r.liftMax*v*v));
                        if(pass==0)Point(x,y);else Stroke(lx,ly,x,y,2.6f,Green);
                        lx=x;ly=y;
                    }
                    if(pass==0){Point(X(fast),Y(limit));Point(X(fast),Y(0));Fill(Well);}
                }
                Stroke(X(corner),Y(limit),X(fast),Y(limit),2.6f,over?Fire:White);
                for(int n=3;n<limit;n+=3)Box(gx,Round(Y(n)),Round(X(fast))-gx,1,Rim);
                Dashes(X(corner),Y(0),X(corner),Y(limit),1.6f,6,5,Text);
            }
            Stroke(X(fast),Y(lo),X(fast),Y(limit),2.6f,r.mach>r.machLimit+.02f?Fire:Green);
            Label(gx+8,gy+gh-27,"STALL",0,Dim,-1);Label(Round(X(fast))-6,Round(Y(lo))+10,"MACH",0,Dim,1);
            Frame(gx,gy,gw,gh,2,Rim);
            int step=200;float per=r.imperial?1.943844f:3.6f;
            while(step/per/top*gw<62)step+=step==200?300:step==500?500:step;
            for(int i=1;i*step/per<top*.97f;i++)
            {
                int x=Round(X(i*step/per));
                Box(x-1,gy,2,8,Text);Value(x,gy-26,i*step,0,Text);
            }
            for(int i=0;i+1<r.trailCount;i++)
            {
                int a=((r.trailNext-1-i)%Readings.Trail+Readings.Trail)%Readings.Trail,b=(a+Readings.Trail-1)%Readings.Trail;
                if(!(MathF.Abs(r.trailV[a]-r.trailV[b])<150) || !(MathF.Abs(r.trailG[a]-r.trailG[b])<20))continue;     // a jump or not a number
                Stroke(X(r.trailV[a]),Y(r.trailG[a]),X(r.trailV[b]),Y(r.trailG[b]),2.4f,Mix(White,Ink,40+190*i/Readings.Trail));
            }
            if(float.IsNaN(r.g) || float.IsNaN(r.speed))return;
            float px=X(r.speed),py=Y(r.g);
            Disc(px,py,10,Ink);Disc(px,py,7,over?Fire:White);
        }

        /// <summary>The three heaviest loads with their share of the weight.</summary>
        void Heaviest(Readings r)
        {
            const int x=358,w=166;
            Label(x,308,"HEAVIEST",1,Text,-1);Box(x,300,w,2,Rim);
            int used=0;
            for(int row=0;row<3;row++)
            {
                int best=-1;
                for(int i=0;i<r.rackCount;i++)
                    if((used>>i&1)==0 && r.racks[i].left>0 && r.racks[i].kg>=1 && (best<0 || r.racks[i].kg>r.racks[best].kg))best=i;
                if(best<0){if(row==0)Label(x,262,"NO LOADS",1,Dim,-1);return;}
                used|=1<<best;
                ref var k=ref r.racks[best];
                int y=240-row*62;
                Fit(x,y+28,k.store??k.name,1,k.active?White:Green,w);
                ValueFit(x+58,y+2,Round(Load(r,k.kg)*10),1,Green,58,1,2,1);Label(x+64,y+2,r.imperial?"KLB":"T",0,Text,-1);
                Label(x+w,y+2,"%",0,Text,1);ValueFit(x+w-16,y+2,r.mass>0?Round(k.kg/r.mass*100):int.MinValue,1,Green,38,1);
            }
        }
    }
}
