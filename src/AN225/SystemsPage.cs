using System;
using UnityEngine;

namespace AN225
{
    // Fuel, airframe condition and systems. Masses are always tonnes and kilograms, as everywhere in the game.
    internal sealed partial class InstrumentPanel
    {
        static Color32 FuelTone(float level)=>level<.10f?Fire:level<.20f?Amber:Lime;
        static Color32 TankTone(float level,bool gone)=>gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;

        const float PlanScale=7.75f;                        // pixels per metre: 88 m of span on a page of 720
        const int PlanTop=906;                              // pixel row of the nose tip on the tall pages

        /// <summary>Fuel in one tank of the airframe, kg. share = 0..1 of its capacity.</summary>
        static float Kg(Readings r,string part,out float share,out bool gone)
        {
            share=0;gone=false;
            for(int i=0;i<r.tankCount;i++)
            {
                ref var t=ref r.tanks[i];
                // The root is called AN225(Clone) for a moment after the spawn.
                if(t.name==null || !(t.name==part || part=="AN225" && t.name.StartsWith("AN225",StringComparison.Ordinal)))continue;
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
                if(n!=null && (n==part || part=="AN225" && n.StartsWith("AN225",StringComparison.Ordinal)))return true;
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

        /// <summary>Tank by tank fuel with the centre of gravity against its limits.</summary>
        internal void Fuel(Readings r)
        {
            Airplane(r,360,PlanTop,PlanScale,false,Ink,Edge);
            // Every cell sits and fills where the tank is in the airframe.
            Span<float> q=stackalloc float[8];
            foreach(var c in Cells)
            {
                bool pair=c.part[c.part.Length-1]=='_';
                for(int side=0;side<(pair?2:1);side++)
                {
                    string part=!pair?c.part:TankSide(c.part,side);
                    if(!Fitted(r,part))continue;
                    float kg=Kg(r,part,out float share,out bool gone);
                    for(int k=0;k<4;k++){q[2*k]=360+(pair&&side==0?-1:1)*c.xy[2*k]*PlanScale;q[2*k+1]=PlanTop-c.xy[2*k+1]*PlanScale;}
                    var tone=TankTone(share,gone);
                    Quad(q,share,Mix(tone,Ink,165),tone);
                    // Numbers stand behind the wing, those of the body tanks beside the body.
                    int x,y,out_=side==0?-1:1;
                    if(c.part=="wingRoot_"){x=360+out_*70;y=548;}
                    else if(c.part=="wing1_"){x=360+out_*193;y=520;}
                    else if(c.part=="wing2_"){x=360+out_*310;y=478;}
                    else
                    {
                        x=c.part=="AN225"?284:436;y=c.part=="fuselage_R"?474:752;
                        Label(x,y+31,c.part=="AN225"?"CTR":c.part=="fuselage_F"?"FWD":"AFT",1,Dim);
                    }
                    if(gone)Label(x,y,"X",2,Fire);
                    else ValueFit(x,y,Round(kg*.01f),2,Green,74,0,2,1);
                }
            }
            // The small tanks in the gear pods, both together.
            if(Fitted(r,"gearbay_L")||Fitted(r,"gearbay_R"))
            {
                float pods=Kg(r,"gearbay_L",out _,out bool a)+Kg(r,"gearbay_R",out _,out bool b);
                Label(284,505,"PODS",1,Dim);if(a&&b)Label(284,474,"X",2,Fire);else ValueFit(284,474,Round(pods*.01f),2,Green,74,0,2,1);
            }
            var fuelTone=FuelTone(r.fuel);
            Label(12,878,"TOTAL",2,Text,-1);Label(208,880,"T",1,Dim,1);
            ValueFit(208,816,Round(r.fuelKg*.01f),6,fuelTone,196,1,2,1);
            Meter(12,790,196,14,r.fuel,fuelTone);
            for(int j=1;j<10;j++)Box(12+Round(j*19.6f),790,2,14,Ink);
            Value(180,752,Round(r.fuel*100),3,fuelTone,1);Label(186,754,"%",2,fuelTone,-1);
            if(r.leak||r.burning){Box(12,694,150,44,Fire);Label(87,703,r.burning?"BURNING":"LEAK",2,Ink);}
            Label(512,878,"GROSS",2,Text,-1);Label(708,880,"T",1,Dim,1);
            ValueFit(708,824,Round(r.mass*.01f),5,r.mass>Placard.MaxKg?Fire:Green,196,1,2,1);
            Label(512,784,"ENDURANCE",2,Text,-1);Clock(708,736,r.endurance,4,Green);
            // Below the wing: what the engines take and how far the rest reaches at this speed.
            Label(12,400,"BURN",2,Text,-1);Label(208,402,"KG/MIN",1,Dim,1);ValueFit(208,348,Round(r.flow*60),4,Green,196,1);
            Label(12,300,"PER ENG",2,Text,-1);ValueFit(208,298,Round(r.flow*60/r.engines.Length),2,Green,66,1);
            Label(512,400,"RANGE",2,Text,-1);Label(708,402,RangeUnit(r),1,Dim,1);
            if(r.moving && r.endurance>0)ValueFit(708,348,Round(Range(r,r.endurance*60*r.ground)),4,Green,196,1);else Label(708,348,"---",4,Dim,1);
            Line(512,300,196,"TANKS",r.tankCount,0,null,2,Green);
            Balance(r,24,76,672,166);
            Head("FUEL",r);
            Tabs(TallTabs,3,Touch.Pfd);
        }
        static readonly string[] Left={"wingRoot_L","wing1_L","wing2_L"},Right={"wingRoot_R","wing1_R","wing2_R"};
        static string TankSide(string part,int side)=>(side==0?Left:Right)[part=="wingRoot_"?0:part=="wing1_"?1:2];

        /// <summary>CG scale in % MAC. The green band is the allowed range.</summary>
        void Balance(Readings r,int x,int y,int w,int h)
        {
            Rule(0,y+h,Width);
            const float lo=0,hi=60;                                 // the limits of the empty aircraft reach 50
            int X(float v)=>x+14+Round((Clamp(v,lo,hi)-lo)/(hi-lo)*(w-28));
            bool ok=r.cgMac>=r.cgFore && r.cgMac<=r.cgAft;
            var tone=ok?Green:Fire;
            Label(x-8,y+h-44,"CG",3,Text,-1);Label(x+44,y+h-42,"% MAC",1,Dim,-1);
            Value(x+w/2+40,y+h-50,Round(r.cgMac*10),4,tone,1,2,1);
            Fit(x+w+8,y+h-44,ok?"IN LIMITS":r.cgMac<r.cgFore?"NOSE HEAVY":"TAIL HEAVY",2,tone,190,1);
            int bar=y+44;
            Box(x+14,bar,w-28,20,Well);
            int a=X(r.cgFore),b=X(r.cgAft);
            Box(a,bar,Math.Max(2,b-a),20,Mix(Green,Ink,130));Box(a-2,bar-8,4,36,Green);Box(b-2,bar-8,4,36,Green);
            for(int v=0;v<=60;v+=5){Box(X(v)-1,bar-8,v%10==0?3:2,8,Dim);if(v%10==0)Value(X(v),bar-38,v,1,Dim);}
            Arrow(X(r.cgMac),bar+14,180,14,30,ok?White:Fire);
        }

        /// <summary>Narrow fuel window beside another page: totals, one bar for each tank, balance.</summary>
        void FuelStrip(Readings r)
        {
            var tone=FuelTone(r.fuel);
            if(r.leak||r.burning){Box(14,858,144,38,Fire);Label(86,865,r.burning?"BURNING":"LEAK",2,Ink);}else Label(20,866,"TOTAL T",2,Text,-1);
            ValueFit(336,850,Round(r.fuelKg*.01f),6,tone,178,1,2,1);
            Value(500,852,Round(r.fuel*100),5,tone,1);Label(510,856,"%",4,tone,-1);
            Meter(20,822,520,16,r.fuel,tone);for(int j=1;j<10;j++)Box(20+j*52,822,3,16,Ink);
            // Tanks as upright bars, left tip to right tip with the body tanks in the middle. A tank that is not fitted leaves no gap. Whole
            // tonnes from ten up: nine numbers share the width.
            int n=0,at=0;
            foreach(string part in Bars)if(Fitted(r,part))n++;
            for(int i=0;i<Bars.Length && n>0;i++)
            {
                if(!Fitted(r,Bars[i]))continue;
                float kg=Kg(r,Bars[i],out float share,out bool gone);
                int step=528/n,w=Math.Min(72,step-10),x=16+at*step+(step-w)/2,y=572,h=i==2||i==6?200:i==1||i==7?190:i==4?160:i==5?140:110;at++;
                var c=TankTone(share,gone);
                Box(x,y,w,Round(h*share),Mix(c,Ink,165));Frame(x,y,w,h,2,c);
                if(gone)Label(x+w/2,y+h/2-13,"X",2,Fire);
                bool whole=kg>=9950;
                ValueFit(x+w/2,y-34,Round(kg*(whole?.001f:.01f)),1,Green,step-4,0,whole?1:2,whole?0:1);
                Label(x+w/2,y-66,BarNames[i],1,Dim);
            }
            Rule(12,494,Width-20);
            Line(20,440,520,"BURN",Round(r.flow*60),0,"KG/MIN",4,Green);
            Label(20,388,"ENDURANCE",2,Text,-1);Clock(540,382,r.endurance,4,Green);
            Line(20,324,520,"GROSS",Round(r.mass*.01f),1,"T",4,r.mass>Placard.MaxKg?Fire:Green);
            bool far=r.moving && r.endurance>0;
            Line(20,266,520,"RANGE",far?Round(Range(r,r.endurance*60*r.ground)):int.MinValue,0,RangeUnit(r),4,far?Green:Dim);
            Balance(r,28,76,496,166);
            Head("FUEL",r);
            Tabs(WideTabs,6,Touch.Cam);
        }
        static readonly string[] Bars={"wing2_L","wing1_L","wingRoot_L","fuselage_F","AN225","fuselage_R","wingRoot_R","wing1_R","wing2_R"};
        static readonly string[] BarNames={"TIP","OUT","IN","FWD","CTR","AFT","IN","OUT","TIP"};

        /// <summary>Airframe condition: each piece coloured by its own hit points, and the list of faults.</summary>
        internal void Status(Readings r)
        {
            Airplane(r,360,PlanTop,PlanScale,true,Ink,Green);
            // The fins are thin lines from above, so each is shown from its own side as well.
            FinSide(r,16,266,8.4f,false,true,Ink,Green);FinSide(r,Width-17,266,8.4f,true,true,Ink,Green);
            int y=244;
            Rule(0,y+2,Width);
            int rows=Math.Min(8,r.faultCount),worst=0;
            for(int i=0;i<rows;i++)worst=Math.Max(worst,r.faultLevel[i]);
            var tone=worst>1?Fire:worst>0?Amber:Green;
            Label(512,872,"LOST",2,Text,-1);Value(708,866,r.lost,4,r.lost>0?Fire:Green,1);
            Label(512,822,"DAMAGED",2,Text,-1);Value(708,816,r.damaged,4,r.damaged>0?Amber:Green,1);
            Label(12,y-38,rows>0?"FAULTS":"AIRFRAME OK",3,tone,-1);
            if(rows>0)Value(708,y-38,rows+r.faultMore,3,tone,1);
            if(rows==0)
            {
                int run=0;for(int i=0;i<r.engines.Length;i++)if(!r.engines[i].gone&&!r.engines[i].off)run++;
                bool all=run==r.engines.Length;
                Line(12,y-80,330,"GEAR",r.gear,2,Green);
                Line(378,y-80,330,"FUEL","NO LEAK",2,Green);
                Label(12,y-118,"ENGINES",2,Text,-1);if(run==0)Label(342,y-118,"OFF",2,Dim,1);else Count(342,y-118,run,r.engines.Length,2,all?Green:Amber);
                Line(378,y-118,330,"RAMP",RampWord(r),2,RampTone(r));
                Line(12,y-156,330,"NOSE",NoseWord(r),2,NoseTone(r));
                Line(378,y-156,330,"GROSS",Round(r.mass*.01f),1,"T",2,r.mass>Placard.MaxKg?Fire:Green);
            }
            int cut=2;                                              // one size of type for the whole list
            for(int i=0;i<rows;i++)if(Measure(r.faults[i].AsSpan(),2)>326)cut=1;
            for(int i=0;i<rows;i++)
            {
                int x=i<4?12:372,v=y-76-(i%4)*32;
                Box(x,v-2,8,26,r.faultLevel[i]>1?Fire:Amber);
                Fit(x+18,v,r.faults[i],cut,Green,326,-1,cut);
            }
            Head("STATUS",r);
            Tabs(TallTabs,6,Touch.Pfd);
        }

        /// <summary>SYS side window: electrics, hydraulics, wheels, doors and high lift. The game knows none of the first two: they
        /// follow the engines and the damage (a generator and pumps on each engine, two auxiliary power units, four separate hydraulic
        /// systems of 210 bar with electric pumps as the second source).</summary>
        internal void Overview(Readings r)
        {
            bool Runs(int i)=>!r.engines[i].gone && !r.engines[i].off && r.engines[i].rpm>.15f;
            int run=0;for(int i=0;i<6;i++)if(Runs(i))run++;
            bool cold=run==0 && r.agl<2 && !r.moving,left=cold && !Lost(r,"gearbay_",false),right=cold && !Lost(r,"gearbay_",true),bus=run>0||left||right;
            var live=bus?Green:Fire;
            // Electrics: six engine generators, the auxiliary units of the gear pods between them, all buses tied.
            Label(20,874,"ELECTRICAL",3,Green,-1);
            for(int i=0;i<8;i++)
            {
                int g=i<3?i:i>4?i-2:-1,cx=41+i*68+(i>2?1:0);
                bool on=g>=0?Runs(g):i==3?left:right,fault=g>=0 && (r.moving||run>0);
                var c=on?Green:fault?Fire:Dim;
                Arc(cx,825,26,0,360,3,c);Label(cx-9,812,g>=0?"G":"A",2,c);Value(cx+9,812,g>=0?g+1:i-2,2,c);
                Box(cx-2,772,4,26,c);
                if(g>=0){Frame(cx-29,736,58,36,3,live);Label(cx,741,"AC",2,live);}
                if(i<7 && i!=3)Box(cx+(g>=0?29:31),752,g>=0&&i!=2?10:8,4,live);
            }
            Frame(41+3*68-29,736,128,36,3,live);Label(280,741,"TIE",2,live);
            Line(20,694,246,"AC",bus?115:0,0,"V",3,live);Line(296,694,246,"BAT",28,0,"V",3,Green);
            Rule(12,680,Width-20);

            Label(20,642,"HYDRAULICS",3,Green,-1);Label(542,644,"BAR",1,Dim,1);
            // Two systems on each side: the outer one from two engines, the inner one from the inner engine. A lost carrier empties its lines.
            for(int i=0;i<4;i++)
            {
                bool star=i>1,outer=i==0||i==3,gone=Lost(r,"wingRoot_",star)||outer&&Lost(r,"wing1_",star);
                bool pump=i==0?Runs(0)||Runs(1):i==1?Runs(2):i==2?Runs(3):Runs(4)||Runs(5);
                int bar=gone?0:pump?210:bus?200:0;
                var c=gone?Fire:pump?Green:bar>0?White:Amber;
                int x=20+i*134;
                Value(x,604,i+1,2,Text,-1);Value(x+120,602,bar,3,c,1);
                Box(x,578,120,16,Well);Box(x,578,bar*120/210,16,c);
                Label(x,550,gone?"EMPTY":pump?i==0?"ENG 1 2":i==1?"ENG 3":i==2?"ENG 4":"ENG 5 6":bar>0?"ELECTR":"OFF",1,gone?Fire:pump?Dim:bar>0?White:Dim,-1);
            }
            Rule(12,536,Width-20);

            // Thirty-two wheels from above, nose to the left, in their real places. Every leg turns green when the gear is down.
            Label(20,496,"GEAR",3,Green,-1);
            var gear=r.gear=="DOWN"?Green:r.gear=="UP"?Dim:White;
            Fit(542,496,r.gear,3,gear,120,1);
            int wheels=0;
            for(int side=0;side<2;side++)
            {
                bool lost=Lost(r,"gearbay_",side==1);int s=side==1?1:-1;
                for(int leg=0;leg<8;leg++)
                    for(int w=0;w<2;w++)
                    {
                        bool nose=leg==7,gone=nose?Lost(r,"cockpit",false):lost;
                        int cx=nose?146:204+leg*30,cy=476+s*(nose?w==0?5:15:w==0?18:32);
                        if(!gone)wheels++;
                        if(gone){Stroke(cx-8,cy-4,cx+8,cy+4,2,Fire);Stroke(cx-8,cy+4,cx+8,cy-4,2,Fire);}
                        else if(r.gear=="DOWN")Box(cx-10,cy-(nose?3:5),20,nose?7:10,Green);
                        else Frame(cx-10,cy-(nose?3:5),20,nose?7:10,2,gear);
                    }
            }
            Label(20,446,"WHEELS",1,Dim,-1);Count(542,446,wheels,32,2,wheels==32?Green:Fire);
            Rule(12,426,Width-20);

            Label(20,384,"DOORS",3,Green,-1);
            if(r.noseState=="LOCKED")
            {
                string why=r.noseRefusal??"FREE TO OPEN";int wide=Math.Min(300,Measure(why.AsSpan(),1));
                Fit(542,388,why,1,Dim,300,1);Label(542-wide-14,388,"NOSE",1,Dim,1);
            }
            Line(20,344,250,"NOSE",NoseWord(r),2,NoseTone(r));
            Line(292,344,250,"F RAMP",FrontWord(r),2,FrontTone(r));
            Line(20,308,250,"RAMP",RampWord(r),2,RampTone(r));
            Line(292,308,250,"AFT",DoorWord(r),2,r.aftDoor>.02f?White:Green);
            Line(20,272,250,"GEAR",r.gear=="MOVE"?"MOVING":"SHUT",2,r.gear=="MOVE"?White:Green);
            Line(292,272,250,"CREW","SHUT",2,Green);
            Rule(12,258,Width-20);
            void Bar(int y,string name,float v,string shut,string open)
            {
                Label(20,y,name,2,Text,-1);
                Box(230,y+4,190,18,Well);Box(230,y+4,Round(Clamp(v,0,1)*190),18,v>.02f?Green:Edge);
                Label(542,y,v<.02f?shut:v>.98f?open:"MOVE",2,v>.02f&&v<.98f?White:Green,1);
            }
            Bar(220,"FLAPS",r.flaps,"UP","FULL");Bar(184,"SLATS",r.slats,"IN","OUT");
            Bar(148,"SPEEDBRAKE",r.speedbrake,"IN","FULL");
            Line(20,110,250,"TRIM",Round(r.trim*10),1,"°",2,Green);
            Line(292,110,250,"RADAR",!r.radarFitted?"NONE":r.radar?"ON":"OFF",2,r.radar?Green:Dim);
            Label(20,74,"DEFENSE",2,Text,-1);Fit(470,74,r.counter,2,Green,270,1);ValueFit(542,74,r.counterLeft,2,r.counterLeft>0?Green:Amber,68,1);
            Head("SYSTEMS",r);
            Tabs(WideTabs,1,Touch.Cam);
        }
        static bool Lost(Readings r,string part,bool right)
        {
            for(int i=0;i<Plan.Length;i++)if(Plan[i].part==part)return r.health[r.Health(i,right)]<0;
            return false;
        }
    }
}
