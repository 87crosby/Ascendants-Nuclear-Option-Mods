using System;
using UnityEngine;

namespace BSO1
{
    // Masses are always tonnes and kilograms, as everywhere in the game.
    internal sealed partial class InstrumentPanel
    {
        static Color32 FuelTone(float level)=>level<.10f?Fire:level<.20f?Amber:Lime;
        static Color32 TankTone(float level,bool gone)=>gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;

        /// <summary>Fuel in one tank of the airframe, kg. share = 0..1 of its capacity.</summary>
        static float Kg(Readings r,string part,out float share,out bool gone)
        {
            share=0;gone=false;
            for(int i=0;i<r.tankCount;i++)
            {
                ref var t=ref r.tanks[i];
                // The root is called BSO1(Clone) for a moment after the spawn.
                if(t.name==null || !(t.name==part || part=="BSO1" && t.name.StartsWith("BSO1",StringComparison.Ordinal)))continue;
                gone=t.gone;
                if(gone)return 0;
                share=t.capacity>0?Clamp(t.level/t.capacity,0,1):0;
                return t.level;
            }
            gone=true;
            return 0;
        }

        /// <summary>The aircraft has a tank in this part. The pages show the tanks of the list and no others.</summary>
        static bool Fitted(Readings r,string part)
        {
            for(int i=0;i<r.tankCount;i++)
            {
                string n=r.tanks[i].name;
                if(n!=null && (n==part || part=="BSO1" && n.StartsWith("BSO1",StringComparison.Ordinal)))return true;
            }
            return false;
        }

        /// <summary>Name on the left, number on the right, unit behind it.</summary>
        void Line(int x,int y,int w,string name,int number,int decimals,string unit,int size,Color32 color)
        {
            Label(x,y+(caps[size]-caps[2])/2,name,2,Text,-1);
            int u=unit==null?0:Measure(unit.AsSpan(),1)+8;
            if(unit!=null)Label(x+w,y,unit,1,Dim,1);
            ValueFit(x+w-u,y,number,size,color,w-u-Measure(name.AsSpan(),2)-10,1,1+decimals,decimals);
        }
        void Line(int x,int y,int w,string name,string text,int size,Color32 color)
        {
            Label(x,y+(caps[size]-caps[2])/2,name,2,Text,-1);
            Fit(x+w,y,text,size,color,w-Measure(name.AsSpan(),2)-10,1);
        }
        void Rule(int x,int y,int w)=>Box(x,y,w,2,Rim);
        void Clock(int x,int y,float minutes,int size,Color32 color)
        {
            if(!(minutes>0) || minutes>5999){Label(x,y,"--:--",size,Dim,1);return;}
            int m=Round(minutes),step=letters[Index('0',size)].advance+1;
            Value(x,y,m%60,size,color,1,2);Label(x-2*step,y,":",size,color,1);Value(x-3*step,y,m/60,size,color,1);
        }

        // Tanks from nose to tail, left before right. The pages show the tanks that the aircraft really has.
        static readonly string[] TankRow={"fuselage_F","BSO1","wingRoot_L","wingRoot_R","wing1_L","wing1_R","wing2_L","wing2_R","fuselage_R","tail"};
        static readonly string[] TankNames={"FWD","CENTER","L INNER","R INNER","L OUTER","R OUTER","L TIP","R TIP","AFT","TRIM"};
        static readonly string[] TankShort={"FWD","CTR","LI","RI","LO","RO","LT","RT","AFT","TRIM"};
        static readonly string[] TankSides={"wingRoot_L","wingRoot_R","wing1_L","wing1_R","wing2_L","wing2_R"};
        static string TankSide(string part,int side)=>TankSides[(part=="wingRoot_"?0:part=="wing1_"?2:4)+side];

        /// <summary>Tank by tank fuel in plan and numbers, consumption, and the centre of gravity against the band for each Mach number.</summary>
        internal void Fuel(Readings r)
        {
            const float scale=8.3f;const int cx=150,top=744;
            Airplane(r,cx,top,scale,false,Ink,Edge);
            // Every cell sits and fills where the tank is in the airframe.
            Span<float> q=stackalloc float[8];
            foreach(var c in Cells)
            {
                bool pair=c.part[c.part.Length-1]=='_';
                for(int side=0;side<(pair?2:1);side++)
                {
                    string part=!pair?c.part:TankSide(c.part,side);
                    if(!Fitted(r,part))continue;
                    Kg(r,part,out float share,out bool gone);
                    for(int k=0;k<4;k++){q[2*k]=cx+(pair&&side==0?-1:1)*c.xy[2*k]*scale;q[2*k+1]=top-c.xy[2*k+1]*scale;}
                    var tone=TankTone(share,gone);
                    Quad(q,share,Mix(tone,Ink,165),tone);
                }
            }
            // Totals.
            const int x=316,w=392;
            var fuelTone=FuelTone(r.fuel);
            if(r.leak||r.burning){Box(x,700,150,44,Fire);Label(x+75,709,r.burning?"BURNING":"LEAK",2,Ink);}else Label(x,712,"TOTAL",2,Text,-1);
            ValueFit(x+w-22,692,Round(r.fuelKg*.01f),6,fuelTone,210,1,2,1);Label(x+w,694,"T",1,Dim,1);
            Meter(x,668,w-88,14,r.fuel,fuelTone);
            for(int j=1;j<10;j++)Box(x+Round(j*(w-88)*.1f),668,2,14,Ink);
            Value(x+w-22,662,Round(r.fuel*100),2,fuelTone,1);Label(x+w,662,"%",2,fuelTone,1);
            // One line for each tank.
            int y=620,n=0;
            foreach(string part in TankRow)if(Fitted(r,part))n++;
            int step=n>7?30:36;
            for(int i=0;i<TankRow.Length;i++)
            {
                if(!Fitted(r,TankRow[i]))continue;
                float kg=Kg(r,TankRow[i],out float share,out bool gone);
                var c=TankTone(share,gone);
                Label(x,y,TankNames[i],2,Text,-1);
                Meter(x+140,y+5,150,16,share,Mix(c,Ink,90));Frame(x+140,y+5,150,16,1,c);
                if(gone)Label(x+w,y,"LOST",2,Fire,1);else ValueFit(x+w,y,Round(kg*.01f),2,Green,90,1,2,1);
                y-=step;
            }
            Label(x,374,"TRANSFER",2,Text,-1);
            if(MathF.Abs(r.transfer)<1)Label(x+w,374,"OFF",2,Dim,1);
            else{Label(x+178,374,r.transfer>0?"AFT":"FWD",2,White,-1);Label(x+w,376,"KG/S",1,Dim,1);ValueFit(x+w-74,374,Round(MathF.Abs(r.transfer)),2,White,70,1);}
            Rule(x,362,w);
            Trim(r,x,72,w,284);
            Rule(8,226,x-24);
            Line(12,186,282,"BURN",Round(r.flow*60),0,"KG/MIN",3,Green);
            Label(12,150,"TIME",2,Text,-1);Clock(294,148,r.endurance,3,Green);
            bool far=r.moving && r.endurance>0;
            Line(12,110,282,"RANGE",far?Round(Range(r,r.endurance*60*r.ground)):int.MinValue,0,RangeUnit(r),3,far?Green:Dim);
            Line(12,72,282,"GROSS",Round(r.mass*.01f),1,"T",3,r.mass>r.maxMass?Fire:Green);
            Head("FUEL",r);
            Tabs(TallTabs,4,Touch.Pfd);
        }

        /// <summary>Centre of gravity in % of the mean chord against Mach: the band that the pumps hold moves aft with speed. Dot = now.</summary>
        void Trim(Readings r,int x,int y,int w,int h)
        {
            bool ok=r.cg>=r.cgFore && r.cg<=r.cgAft;var tone=ok?Green:Fire;
            Label(x,y+h-36,"CG %",2,Text,-1);Value(x+196,y+h-42,Round(r.cg*10),4,tone,1,2,1);
            Fit(x+w,y+h-36,ok?"IN BAND":r.cg<r.cgFore?"NOSE HEAVY":"TAIL HEAVY",2,tone,196,1);
            int left=x+46,low=y+26,wide=w-54,high=h-84,last=r.curve.Length-1;
            float target=(r.cgFore+r.cgAft)*.5f,half=(r.cgAft-r.cgFore)*.5f,lo=float.MaxValue,hi=float.MinValue,maxMach=last*Readings.CurveStep;
            foreach(float c in r.curve){lo=MathF.Min(lo,c);hi=MathF.Max(hi,c);}
            lo=MathF.Floor((lo-half-2)/5)*5;hi=MathF.Ceiling((hi+half+2)/5)*5;
            if(!(hi-lo>=5 && hi-lo<200)){Label(x+w/2,y+h/2,"NO DATA",2,Dim);return;}
            float X(float m)=>left+Clamp(m/maxMach,0,1)*wide;
            float Y(float c)=>low+Clamp((c-lo)/(hi-lo),0,1)*high;
            // The band, then its middle, then the axes.
            for(int i=0;i<=last;i++)Point(X(i*Readings.CurveStep),Y(r.curve[i]+half));
            for(int i=last;i>=0;i--)Point(X(i*Readings.CurveStep),Y(r.curve[i]-half));
            Fill(Well);
            for(int i=0;i<last;i++)
                for(int side=-1;side<=1;side++)
                    Stroke(X(i*Readings.CurveStep),Y(r.curve[i]+side*half),X((i+1)*Readings.CurveStep),Y(r.curve[i+1]+side*half),side==0?1.4f:2.4f,side==0?Dim:Green);
            Box(left,low,2,high,Edge);Box(left,low,wide,2,Edge);
            int tick=hi-lo>30?10:5;
            for(int v=(int)lo;v<=hi;v+=tick){int ty=Round(Y(v));Box(left-6,ty-1,6,2,Edge);if(ty-9>low-6)Value(left-10,ty-9,v,0,Dim,1);}
            for(int k=0;k<=4;k++){int tx=Round(X(k*.5f));Box(tx-1,low-6,2,6,Edge);Value(tx,low-28,k*5,0,Dim,0,2,1);}
            Label(x+w,low+6,"MACH",0,Dim,1);
            float px=X(r.mach),py=Y(r.cg);
            for(float v=low+4;v<py-10;v+=12)Stroke(px,v,px,v+5,1.6f,ok?White:Fire);
            Disc(px,py,8,Ink);Disc(px,py,6.5f,ok?White:Fire);
        }

        /// <summary>Narrow fuel window beside another page: totals, one bar for each tank, balance.</summary>
        void FuelStrip(Readings r)
        {
            var tone=FuelTone(r.fuel);
            if(r.leak||r.burning){Box(14,702,144,38,Fire);Label(86,709,r.burning?"BURNING":"LEAK",2,Ink);}else Label(20,708,"TOTAL T",2,Text,-1);
            ValueFit(336,692,Round(r.fuelKg*.01f),6,tone,170,1,2,1);
            Value(500,696,Round(r.fuel*100),5,tone,1);Label(510,700,"%",4,tone,-1);
            Meter(20,666,520,14,r.fuel,tone);for(int j=1;j<10;j++)Box(20+j*52,666,3,14,Ink);
            // Tanks as upright bars from nose to tail. A tank that is not fitted leaves no gap.
            int n=0,at=0;
            foreach(string part in TankRow)if(Fitted(r,part))n++;
            for(int i=0;i<TankRow.Length && n>0;i++)
            {
                if(!Fitted(r,TankRow[i]))continue;
                float kg=Kg(r,TankRow[i],out float share,out bool gone);
                int step=528/n,w=Math.Min(60,step-10),x=16+at*step+(step-w)/2,y=512;const int h=134;at++;
                var c=TankTone(share,gone);
                Box(x,y,w,Round(h*share),Mix(c,Ink,165));Frame(x,y,w,h,2,c);
                if(gone)Label(x+w/2,y+h/2-13,"X",2,Fire);
                ValueFit(x+w/2,y-32,Round(kg*.01f),2,Green,step-4,0,2,1);
                Fit(x+w/2,y-58,TankShort[i],1,Dim,step-4,0);
            }
            Rule(12,440,Width-24);
            Trim(r,24,176,512,258);
            Rule(12,164,Width-24);
            Line(20,118,250,"BURN",Round(r.flow*60),0,"KG/MIN",3,Green);
            Label(294,121,"TIME",2,Text,-1);Clock(540,118,r.endurance,3,Green);
            Line(20,74,250,"GROSS",Round(r.mass*.01f),1,"T",3,r.mass>r.maxMass?Fire:Green);
            bool far=r.moving && r.endurance>0;
            Line(294,74,246,"RANGE",far?Round(Range(r,r.endurance*60*r.ground)):int.MinValue,0,RangeUnit(r),3,far?Green:Dim);
            Head("FUEL",r);
            Tabs(WideTabs,4,Touch.Cam);
        }
    }
}
