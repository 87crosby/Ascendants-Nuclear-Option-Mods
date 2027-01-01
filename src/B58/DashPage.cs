using System;
using UnityEngine;

namespace B58
{
    // DASH, the page special to this aircraft: it lives from speed and height. How fast may I go up here, where does the wing let go, and how long does the fuel last in reheat?
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Number written to the right of x. Returns the pixel after it.</summary>
        int Value_(int x,int y,int number,int size,Color32 c)
        {
            Value(x,y,number,size,c,-1);
            int n=1;
            for(int k=number;k>=10;k/=10)n++;
            return x+n*(Measure("8".AsSpan(),size)+1);
        }
        internal void Dash(Readings r)
        {
            Clear(Ink);
            bool fast=r.mach>r.machLimit+.02f,over=r.g>r.loadLimit;
            Envelope(r,fast);
            const int x=366,w=158,h=66;
            void Data(int row,string label,int number,Color32 tone,int places,int decimals)
            {
                int y=630-72*row;
                Cell(x,y,w,h,label,Text,Rim);ValueFit(x+w-8,y+6,number,3,tone,w-16,1,places,decimals);
            }
            Data(0,"MACH",Round(r.mach*100),fast?Fire:Green,3,2);
            Data(1,"LIMIT",Round(r.machLimit*100),White,3,2);
            Data(2,r.imperial?"HEIGHT FT":"HEIGHT M",Round(Height_(r,r.msl)),Green,1,0);
            float spike=0;
            foreach(var e in r.engines)spike+=e.spike;
            Data(3,"SPIKES %",Round(spike*25),spike>.02f?White:Green,1,0);
            Data(4,"RAM GAIN",Round(r.ram*100),r.ram>1.05f?White:Green,3,2);

            // Load factor now, the most of this flight, the most allowed.
            Box(0,330,Width,2,Edge);
            Cell(4,256,168,h,"G",Text,over?Fire:Rim);ValueFit(164,262,Round(r.g*10),3,over?Fire:r.g>r.loadLimit*.85f?Amber:Green,152,1,2,1);
            bool hot=Hot(Touch.ResetG);
            if(hot)Box(180,256,168,h,White);else Frame(180,256,168,h,2,Edge);
            Label(189,296,"MAX G",1,hot?Ink:Text,-1);Label(189,264,"RESET",0,hot?Ink:Dim,-1);
            ValueFit(340,262,Round(r.gMax*10),3,hot?Ink:r.gMax>r.loadLimit?Fire:Green,84,1,2,1);
            Touchable(180,256,168,h,Touch.ResetG);
            Cell(356,256,168,h,"ALLOWED",Text,Rim);ValueFit(516,262,Round(r.loadLimit*10),3,White,152,1,2,1);

            // What the fuel gives at this power, at full dry power and in full reheat.
            Label(10,220,r.imperial?"LB/MIN":"KG/MIN",0,Dim,-1);Label(258,220,"FLOW",0,Dim,1);Label(380,220,"TIME",0,Dim,1);Label(478,220,"RANGE",0,Dim,1);Label(518,220,RangeUnit(r),0,Dim,1);
            Box(4,214,Width-8,2,Rim);
            Row(0,"NOW",r.flow,Text);Row(1,"DRY",r.flowDry,Text);Row(2,"REHEAT",r.flowWet,Text);
            void Row(int at,string name,float flow,Color32 c)
            {
                int y=176-40*at;
                float min=flow>.02f?r.fuelKg/flow/60:0;
                Label(10,y+3,name,1,c,-1);
                ValueFit(258,y,Round(flow*60*(r.imperial?2.2046f:1)),2,Green,120,1);
                if(!(min>0 && min<5999))Label(380,y,"--:--",2,Dim,1);
                else{int m=Round(min);var t=m<15?Amber:Green;Value(380,y,m%60,2,t,1,2);Label(344,y,":",2,t,1);ValueFit(326,y,m/60,2,t,60,1);}
                ValueFit(518,y,min>0 && min<5999 && r.ground>20?Round(Range(r,min*60*r.ground)):int.MinValue,2,Green,120,1);
            }
            Head("DASH",r);
            Tabs(Touch.Dash);
        }

        /// <summary>Height over Mach number: placard limit, slowest level flight at this weight, and the last two minutes of the aircraft.</summary>
        void Envelope(Readings r,bool fast)
        {
            const int gx=46,gy=364,gw=306,gh=322;
            const float most=2.4f,ceiling=(Readings.Levels-1)*Readings.EnvelopeStep;
            float X(float m)=>gx+Clamp(m/most,0,1)*gw;
            float Y(float h)=>gy+Clamp(h/ceiling,0,1)*gh;
            // Room between both limits.
            int low=-1;
            for(int pass=0;pass<2;pass++)
            {
                float lx=0,ly=0;bool drawn=false;
                if(pass==0)
                {
                    for(int i=0;i<Readings.Levels;i++)if(r.stallMach[i]<r.limitMach[i]){Point(X(r.stallMach[i]),Y(i*Readings.EnvelopeStep));low=i;}
                    for(int i=low;i>=0;i--)Point(X(r.limitMach[i]),Y(i*Readings.EnvelopeStep));
                    Fill(Well);
                }
                else
                {
                    // Grid over the filled part.
                    for(int m=1;m<=4;m++)Box(Round(X(m*.5f)),gy,1,gh,Rim);
                    float step=r.imperial?3048*2:5000;
                    for(int k=1;k*step<ceiling;k++)
                    {
                        int y=Round(Y(k*step));
                        Box(gx,y,gw,1,Rim);Value(gx-6,y-9,k*(r.imperial?20:5),0,Text,1);
                    }
                    for(int i=0;i<Readings.Levels;i++)
                    {
                        float m=r.stallMach[i];
                        if(!(m<r.limitMach[i])){drawn=false;continue;}
                        float x=X(m),y=Y(i*Readings.EnvelopeStep);
                        if(drawn)Stroke(lx,ly,x,y,2.6f,Green);
                        lx=x;ly=y;drawn=true;
                    }
                    for(int i=0;i<Readings.Levels;i++)
                    {
                        float x=X(r.limitMach[i]),y=Y(i*Readings.EnvelopeStep);
                        if(i>0)Stroke(lx,ly,x,y,2.6f,fast?Fire:White);
                        lx=x;ly=y;
                    }
                }
            }
            for(int m=0;m<=4;m+=2)Value(Round(X(m*.5f)),gy-25,m*5,0,Text,0,2,1);
            Label(Round(X(1.5f)),gy-25,"MACH",0,Text);
            Label(4,gy+gh-22,r.imperial?"KFT":"KM",0,Text,-1,0);
            Label(gx+10,gy+gh-26,"SLOWEST",0,Dim,-1);Label(gx+gw-8,gy+12,"PLACARD",0,Dim,1);
            Frame(gx,gy,gw,gh,2,Edge);
            for(int i=0;i+1<r.trailCount;i++)
            {
                int a=((r.trailNext-1-i)%Readings.Trail+Readings.Trail)%Readings.Trail,b=(a+Readings.Trail-1)%Readings.Trail;
                if(!(MathF.Abs(r.trailMach[a]-r.trailMach[b])<.6f) || !(MathF.Abs(r.trailHeight[a]-r.trailHeight[b])<3000))continue;     // a jump or not a number
                Stroke(X(r.trailMach[a]),Y(r.trailHeight[a]),X(r.trailMach[b]),Y(r.trailHeight[b]),2.4f,Mix(White,Ink,40+190*i/Readings.Trail));
            }
            if(float.IsNaN(r.mach) || float.IsNaN(r.msl))return;
            float px=X(r.mach),py=Y(r.msl);
            Dashes(gx,py,px-12,py,1.4f,5,5,Text);
            Disc(px,py,10,Ink);Disc(px,py,7,fast?Fire:White);
        }
    }
}
