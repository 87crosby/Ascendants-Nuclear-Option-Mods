using System;
using UnityEngine;

namespace KC46
{
    // Fuel, airframe condition and systems. Masses are always tonnes and kilograms, as everywhere in the game.
    internal sealed partial class InstrumentPanel
    {
        static Color32 FuelTone(float level)=>level<.10f?Fire:level<.20f?Amber:Lime;
        static Color32 TankTone(float level,bool gone)=>gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;

        const float MaxMass=188200f;                        // kg, take-off limit
        const float PlanScale=12.6f;                        // pixels per metre: 50.5 m of aircraft above the balance bar
        const int PlanTop=904;                              // pixel row of the nose tip on the tall pages

        /// <summary>Fuel in one tank of the airframe, kg. share = 0..1 of its capacity. The body tank ahead of the wing is drawn as two cells.</summary>
        static float Kg(Readings r,string part,out float share,out bool gone)
        {
            share=0;gone=false;
            for(int i=0;i<r.tankCount;i++)
            {
                ref var t=ref r.tanks[i];
                // The root is called KC46(Clone) for a moment after the spawn.
                if(t.name==null || !(t.name==part || part=="KC46" && t.name.StartsWith("KC46",StringComparison.Ordinal)))continue;
                gone=t.gone;
                if(gone)return 0;
                share=t.capacity>0?Clamp(t.level/t.capacity,0,1):0;
                return t.level;
            }
            gone=true;
            return 0;
        }

        /// <summary>Capacity of one sound tank, kg.</summary>
        static float Room(Readings r,string part)
        {
            for(int i=0;i<r.tankCount;i++)if(r.tanks[i].name==part)return r.tanks[i].gone?0:r.tanks[i].capacity;
            return 0;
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
            Airplane(r,360,PlanTop,PlanScale,false,Ink,Grey);
            // Every cell sits and fills where the tank is in the airframe.
            Span<float> q=stackalloc float[8];
            foreach(var c in Cells)
            {
                bool pair=c.part[c.part.Length-1]=='_';
                for(int side=0;side<(pair?2:1);side++)
                {
                    string part=!pair?c.part:TankSide(c.part,side);
                    float kg=Kg(r,part,out float share,out bool gone);
                    for(int k=0;k<4;k++){q[2*k]=360+(pair&&side==0?-1:1)*c.xy[2*k]*PlanScale;q[2*k+1]=PlanTop-c.xy[2*k+1]*PlanScale;}
                    var tone=TankTone(share,gone);
                    Quad(q,share,Mix(tone,Ink,165),tone);
                    if(c.part=="gearbay_")continue;                     // .3 t each: the level only
                    if(c.part=="fuselage_F")kg*=.5f;                    // two cells, one tank
                    int x=Round((q[0]+q[2]+q[4]+q[6])*.25f),y=Round((q[1]+q[3]+q[5]+q[7])*.25f)-13;
                    if(c.part=="wing1_"){x=360+(side==0?-176:176);y=488;}
                    else if(c.part=="wing2_"){x=360+(side==0?-276:276);y=440;}
                    if(gone)Label(x,y,"X",2,Fire);
                    else ValueFit(x,y,Round(kg*.01f),pair&&c.part!="wingRoot_"?3:2,Green,c.part=="wingRoot_"?66:58,0,2,1);
                }
            }
            var fuelTone=FuelTone(r.fuel);
            Label(12,878,"TOTAL",2,Text,-1);Label(208,880,"T",1,Dim,1);
            ValueFit(208,816,Round(r.fuelKg*.01f),6,fuelTone,196,1,2,1);
            Meter(12,790,196,14,r.fuel,fuelTone);
            for(int j=1;j<10;j++)Box(12+Round(j*19.6f),790,2,14,Ink);
            Value(180,752,Round(r.fuel*100),3,fuelTone,1);Label(186,754,"%",2,fuelTone,-1);
            if(r.leak){Box(12,694,196,44,Fire);Label(110,703,"FUEL LEAK",2,Ink);}
            Label(512,878,"GROSS",2,Text,-1);Label(708,880,"T",1,Dim,1);
            ValueFit(708,824,Round(r.mass*.01f),5,r.mass>MaxMass?Fire:Green,196,1,2,1);
            Label(512,784,"ENDURANCE",2,Text,-1);Clock(708,736,r.endurance,4,Green);
            // Below the wing: what the engines take, and what is left for receivers.
            Label(12,372,"BURN",2,Text,-1);Label(12,344,"KG/MIN",1,Dim,-1);ValueFit(208,340,Round(r.flow*60),4,Green,96,1);
            Label(12,290,"RESERVE",2,Text,-1);ValueFit(208,286,Round(tanker.reserve*.01f),3,Green,70,1,2,1);
            Label(512,372,"CAN GIVE",2,Text,-1);Label(708,374,"T",1,Dim,1);
            ValueFit(708,316,Round(Givable(r)*.01f),5,GiveTone(r),196,1,2,1);
            Balance(r,24,76,672,166);
            Head("FUEL",r);
            Tabs(TallTabs,3,Touch.Pfd);
        }
        static readonly string[] Left={"wingRoot_L","wing1_L","wing2_L","gearbay_L"},Right={"wingRoot_R","wing1_R","wing2_R","gearbay_R"};
        static string TankSide(string part,int side)=>(side==0?Left:Right)[part=="wingRoot_"?0:part=="wing1_"?1:part=="wing2_"?2:3];
        /// <summary>kg for receivers. Without the refuelling plugin this is the fuel above the reserve.</summary>
        float Givable(Readings r)=>tanker.fitted?tanker.givable:r.offload;

        /// <summary>CG scale in % MAC. The green band is the allowed range.</summary>
        void Balance(Readings r,int x,int y,int w,int h)
        {
            Rule(0,y+h,Width);
            const float lo=0,hi=50;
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
            for(int v=0;v<=50;v+=5){Box(X(v)-1,bar-8,v%10==0?3:2,8,Dim);if(v%10==0)Value(X(v),bar-38,v,1,Dim);}
            Arrow(X(r.cgMac),bar+14,180,14,30,ok?White:Fire);
        }

        /// <summary>Narrow fuel window beside another page: totals, one bar for each tank, balance.</summary>
        partial void FuelStrip(Readings r)
        {
            var tone=FuelTone(r.fuel);
            if(r.leak){Box(14,858,144,38,Fire);Label(86,865,"LEAK",2,Ink);}else Label(20,866,"TOTAL T",2,Text,-1);ValueFit(328,850,Round(r.fuelKg*.01f),6,tone,170,1,2,1);
            Value(500,852,Round(r.fuel*100),5,tone,1);Label(510,856,"%",4,tone,-1);
            Meter(20,822,520,16,r.fuel,tone);for(int j=1;j<10;j++)Box(20+j*52,822,3,16,Ink);
            // The reserve is a line across the bar of the whole fuel.
            int mark=20+Round(Clamp(r.fuelMax>0?tanker.reserve/r.fuelMax:0,0,1)*520);
            Box(mark-2,814,4,32,Amber);
            // Tanks as upright bars in the order of the wing, left tip to right tip, with the body tanks in the middle.
            for(int i=0;i<Row9.Length;i++)
            {
                float kg=Kg(r,Row9[i],out float share,out bool gone);
                int x=14+i*60,y=572,h=i>=3&&i<=5?190:i==2||i==6?160:i==1||i==7?130:90;
                var c=TankTone(share,gone);
                Box(x,y,52,Round(h*share),Mix(c,Ink,165));Frame(x,y,52,h,2,c);
                if(gone)Label(x+26,y+h/2-13,"X",2,Fire);
                ValueFit(x+26,y-34,Round(kg*.01f),1,Green,58,0,2,1);
                Label(x+26,y-64,Names9[i],1,Dim);
            }
            Rule(12,494,Width-20);
            Line(20,440,520,"BURN",Round(r.flow*60),0,"KG/MIN",4,Green);
            Label(20,388,"ENDURANCE",2,Text,-1);Clock(540,382,r.endurance,4,Green);
            Line(20,324,520,"GROSS",Round(r.mass*.01f),1,"T",4,r.mass>MaxMass?Fire:Green);
            Line(20,266,520,"CAN GIVE",Round(Givable(r)*.01f),1,"T",4,GiveTone(r));
            
            Balance(r,28,76,496,166);
            Head("FUEL",r);
            Tabs(WideTabs,6,Touch.Cam);
        }
        static readonly string[] Row9={"wing2_L","wing1_L","wingRoot_L","fuselage_F","KC46","fuselage_R","wingRoot_R","wing1_R","wing2_R"};
        static readonly string[] Names9={"TIP","OUT","IN","FWD","CTR","AFT","IN","OUT","TIP"};

        /// <summary>Airframe condition: each piece coloured by its own hit points, and the list of faults.</summary>
        internal void Status(Readings r)
        {
            Airplane(r,360,PlanTop,PlanScale,true,Ink,White);
            // The fin, the rudder and the boom are thin lines from above, so the tail is shown from the side as well.
            Tail(r,62,728,11.4f,Ink,White);
            Label(12,662,"TAIL",2,Dim,-1);
            int y=250;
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
                Line(12,y-118,330,"ENGINES",all?"RUNNING":run>0?"ONE RUNS":"OFF",2,all?Green:run>0?Amber:Dim);
                Line(378,y-118,330,"BOOM",r.boomLost?"LOST":"OK",2,r.boomLost?Fire:Green);
            }
            for(int i=0;i<rows;i++)
            {
                int x=i<4?12:372,v=y-76-(i%4)*32;
                Box(x,v-2,8,26,r.faultLevel[i]>1?Fire:Amber);
                Fit(x+18,v,r.faults[i],2,Green,326);
            }
            Head("STATUS",r);
            Tabs(TallTabs,6,Touch.Pfd);
        }

        /// <summary>SYS side window: electrics, hydraulics, gear, doors and high lift. The game knows none of the first two: they
        /// follow the engines and the damage as on the real aircraft (one generator and one pump on each engine, electric pumps).</summary>
        internal void Overview(Readings r)
        {
            bool Runs(int i)=>!r.engines[i].gone && !r.engines[i].off && r.engines[i].rpm>.15f;
            bool one=Runs(0),two=Runs(1),parked=r.agl<2 && !r.moving,apu=!one && !two && parked,bus=one||two||apu;
            var live=bus?Green:Fire;
            // Electrics: two engine generators, the tie bus between them, the auxiliary unit and the battery.
            Label(20,872,"ELECTRICAL",3,Green,-1);
            void Source(int cx,string name,bool on,bool fault)
            {
                var c=on?Green:fault?Fire:Dim;
                Arc(cx,808,34,0,360,3,c);Label(cx,796,name,2,c);
                Box(cx-2,746,4,28,c);
            }
            Source(92,"G1",one,r.moving);Source(280,"APU",apu,false);Source(468,"G2",two,r.moving);
            void Bus(int x,int w,string name,bool on)
            {
                Frame(x,706,w,40,3,on?Green:Fire);Label(x+w/2,713,name,2,on?Green:Fire);
            }
            Bus(20,148,"AC 1",one||two||apu);Bus(206,148,"TIE",bus);Bus(394,148,"AC 2",two||one||apu);
            Box(168,724,38,4,live);Box(354,724,38,4,live);
            Line(20,664,246,"AC",bus?115:0,0,"V",3,live);Line(296,664,246,"BAT",28,0,"V",3,Green);
            Rule(12,648,Width-20);

            Label(20,606,"HYDRAULICS",3,Green,-1);Label(542,608,"PSI",1,Dim,1);
            // Engine pumps on left and right, electric pumps on all three. A lost carrier empties its lines.
            for(int i=0;i<3;i++)
            {
                bool gone=i==0?Lost(r,"wingRoot_",false)||Lost(r,"wing1_",false):i==2?Lost(r,"wingRoot_",true)||Lost(r,"wing1_",true):Lost(r,"tail",false);
                bool pump=i==0?one:i==2?two:one||two;
                int psi=gone?0:pump?3000:bus?2850:0;
                var c=gone?Fire:psi>2900?Green:psi>0?White:Amber;
                int x=20+i*184;
                Label(x+4,566,i==0?"LEFT":i==1?"CTR":"RIGHT",2,Text,-1);
                Box(x+4,500,150,18,Well);Box(x+4,500,Round(psi*.05f),18,c);
                Value(x+154,526,psi,3,c,1);
                Label(x+4,470,gone?"NO FLUID":pump?"ENG PUMP":psi>0?"ELEC":"OFF",1,gone?Fire:pump?Dim:psi>0?White:Dim,-1);
            }
            Rule(12,456,Width-20);

            Label(20,414,"GEAR",3,Green,-1);
            var gear=r.gear=="DOWN"?Green:r.gear=="UP"?Dim:White;
            Fit(542,414,r.gear,3,gear,200,1);
            for(int i=0;i<3;i++)
            {
                int gx=i==0?250:i==1?212:288,gy=i==0?438:414;
                if(r.gear=="DOWN")Disc(gx,gy,11,Green);else Arc(gx,gy,10,0,360,3,gear);
            }
            Rule(12,396,Width-20);
            Label(20,354,"DOORS",3,Green,-1);
            Line(20,312,250,"CARGO",!r.doorFitted?"---":r.door>.98f?"OPEN":r.door>.02f?"MOVING":"SHUT",2,r.door>.02f?White:Green);
            Line(292,312,250,"CREW","SHUT",2,Green);
            Line(20,274,250,"GEAR",r.gear=="MOVE"?"MOVING":"SHUT",2,r.gear=="MOVE"?White:Green);
            Line(292,274,250,"BOOM",r.boomLost?"LOST":tanker.state=="STOWED"?"IN":"OUT",2,r.boomLost?Fire:tanker.state=="STOWED"?Green:White);
            Rule(12,258,Width-20);
            void Bar(int y,string name,float v,string shut,string open)
            {
                Label(20,y,name,2,Text,-1);
                Box(230,y+4,190,18,Well);Box(230,y+4,Round(Clamp(v,0,1)*190),18,v>.02f?Green:Edge);
                Label(542,y,v<.02f?shut:v>.98f?open:"MOVE",2,v>.02f&&v<.98f?White:Green,1);
            }
            Bar(218,"FLAPS",r.flaps,"UP","FULL");Bar(182,"SLATS",r.slats,"IN","OUT");
            Bar(146,"SPEEDBRAKE",tanker.speedbrake,"IN","FULL");
            Line(20,106,250,"TRIM",Round(tanker.trim*10),1,"°",2,Green);
            Line(292,106,250,"RADAR",!r.radarFitted?"NONE":r.radar?"ON":"OFF",2,r.radar?Green:Dim);
            Line(20,70,522,"FLARES",r.counterLeft,0,null,2,r.counterLeft>0?Green:Amber);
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
