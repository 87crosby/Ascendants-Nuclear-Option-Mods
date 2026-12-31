using System;
using UnityEngine;

namespace KC46
{
    // Pages of the tanker mission: refuelling, load, receivers, cameras. Everything about the boom comes from `tanker` (InstrumentPanel.cs).
    internal sealed partial class InstrumentPanel
    {
        // ---- boom geometry, the same as BoomMath of the refuelling plugin ----
        /// <summary>Boom angles and tube length that put the nozzle on the receptacle. false = no measured receiver.</summary>
        bool Aim(out float elevation,out float azimuth,out float extension)
        {
            var k=tanker;
            elevation=k.trailElevation;azimuth=0;extension=k.trailExtension;
            if(!k.receiver)return false;
            float reach=k.retracted+k.trailExtension;
            float x=k.right,y=k.above-MathF.Sin(k.trailElevation*Rad)*reach,z=k.ahead-MathF.Cos(k.trailElevation*Rad)*reach,flat=MathF.Sqrt(x*x+z*z);
            if(!(flat<1e5f))return false;
            elevation=MathF.Atan2(-y,flat)/Rad;azimuth=MathF.Atan2(x,-z)/Rad;extension=MathF.Sqrt(flat*flat+y*y)-k.retracted;
            return true;
        }

        // ---- instruments of the boom, used by several pages ----
        /// <summary>Boom state. CONTACT stands out as a lit field, a breakaway and a fault are red.</summary>
        void BoomWord(int x,int y,int w,int size)
        {
            var k=tanker;
            string word=k.fitted?k.state:"REFUELING OFF";
            if(!k.fitted){Fit(x,y,word,size,Dim,w);return;}
            bool alarm=k.level>2 || word=="BREAKAWAY";
            if(k.contact || alarm)
            {
                while(size>0 && Measure(word.AsSpan(),size)>w-20)size--;
                Box(x,y-9,Measure(word.AsSpan(),size)+22,caps[size]+18,alarm?Fire:Green);
                Label(x+11,y,word,size,Ink,-1);
            }
            else Fit(x,y,word,size,k.level==2?Amber:k.state=="STOWED"?Dim:Green,w);
        }
        Color32 GiveTone(Readings r)=>!tanker.fitted?Dim:Givable(r)<50?Amber:Lime;
        /// <summary>One line under the state: why the boom cannot go out, why the last contact ended, or that the track is held.</summary>
        string Remark(Readings r,out Color32 color)
        {
            var k=tanker;
            color=Dim;
            if(!k.fitted)return "NO PLUGIN";
            if(r.boomLost){color=Fire;return "NO REFUELING";}
            if(k.why!=null){color=k.level>2?Fire:Amber;return k.why;}
            if(k.level>2){color=Fire;return k.state=="BREAKAWAY"?"BOOM CLEARS":"NO REFUELING";}
            if(k.contact){color=k.rate>.5f?Lime:Amber;return k.rate>.5f?"FUEL FLOWS":"NO FLOW";}
            if(k.givable<50 && r.fuelKg>0){color=Amber;return "AT RESERVE";}
            if(k.refusal!=null){color=k.wantOut?Amber:Dim;return k.refusal;}
            if(k.trackHold){color=Green;return "TRACK HOLD";}
            return k.wantOut?"BOOM ORDERED OUT":"BOOM ORDERED IN";
        }

        /// <summary>Limits of the boom in angles. Outer frame = disconnect limits, inner frame = box in which the boom plugs in.
        /// White cross = nozzle, diamond = receptacle. aft: as the operator and the camera see it, the tanker's right on the left.</summary>
        void LimitBox(Readings r,int x,int y,int w,int h,bool aft)
        {
            var k=tanker;
            const float side=26,top=15,low=45;                          // degrees shown
            float px=w/(2*side),py=h/(low-top),cx=x+w*.5f,sign=aft?-1:1;
            float X(float az)=>Clamp(cx+sign*az*px,x+3,x+w-3);
            float Y(float el)=>Clamp(y+h-(el-top)*py,y+3,y+h-3);
            Box(x,y,w,h,RedFill);
            int hx=Round(X(-k.maxAzimuth*sign)),hw=Round(X(k.maxAzimuth*sign))-hx,hy=Round(Y(k.maxElevation)),hh=Round(Y(k.minElevation))-hy;
            Box(hx,hy,hw,hh,AmberFill);
            int bx=Round(X(-k.boxSide*sign)),bw=Round(X(k.boxSide*sign))-bx,by=Round(Y(k.boxHigh)),bh=Round(Y(k.boxLow))-by;
            Box(bx,by,bw,bh,Well);
            // Grid every 10 degrees of depression and the centre line.
            for(int e=20;e<=40;e+=10)Box(x,Round(Y(e)),w,1,Edge);
            Box(Round(cx),y,1,h,Edge);
            Frame(x,y,w,h,2,Rim);
            Frame(hx,hy,hw,hh,3,Fire);Frame(bx,by,bw,bh,3,Green);
            for(int e=20;e<=40;e+=10)Value(x+w-6,Round(Y(e))+4,e,1,Dim,1);
            Label(x+8,y+8,aft?"R":"L",2,Text,-1);Label(x+w-8,y+8,aft?"L":"R",2,Text,1);
            // The trail position, where the receiver is asked to hold.
            float tx=X(0),ty=Y(k.trailElevation);
            Arc(tx,ty,9,0,360,2,Text);
            if(Aim(out float el,out float az,out _))
            {
                float ax=X(az),ay=Y(el),d=15;
                var c=k.inBox||k.contact?Green:Amber;
                Stroke(ax-d,ay,ax,ay+d,3.5f,c);Stroke(ax,ay+d,ax+d,ay,3.5f,c);Stroke(ax+d,ay,ax,ay-d,3.5f,c);Stroke(ax,ay-d,ax-d,ay,3.5f,c);
            }
            if(r.boomLost){Label(x+w/2,y+h/2-60,"NO BOOM",3,Fire);return;}
            // A stowed boom stands above the picture: a pointer at the upper edge.
            float nx=X(r.boomAzimuth),ny=Y(r.boomElevation);
            if(r.boomElevation<top)Arrow(nx,y+h-4,0,12,24,White);
            else{Stroke(nx-26,ny,nx-7,ny,4,White);Stroke(nx+7,ny,nx+26,ny,4,White);Stroke(nx,ny-26,nx,ny-7,4,White);Stroke(nx,ny+7,nx,ny+26,4,White);}
        }

        void BoomNumbers(Readings r,int x,int y,int w)
        {
            Label(x,y+3,"EL",2,Text,-1);Label(x+w/2+14,y+3,"AZ",2,Text,-1);
            if(r.boomLost){Label(x+w/2-24,y,"---",3,Dim,1);Label(x+w,y,"---",3,Dim,1);return;}
            Value(x+w/2-24,y,Round(r.boomElevation),3,Green,1,1,0,false,true);Value(x+w,y,Round(Clamp(MathF.Abs(r.boomAzimuth),0,99)),3,Green,1,1,0,false,true);
            if(MathF.Abs(r.boomAzimuth)>=.5f)Label(x+w-84,y+3,r.boomAzimuth>0?"R":"L",2,Green);
        }

        /// <summary>Tube out of the boom. Upper end = tube in. Green = working range, amber = still inside the limits, red = disconnect.</summary>
        void Telescope(Readings r,int x,int y,int w,int h)
        {
            var k=tanker;
            float travel=k.travel>.1f?k.travel:6.4f;
            int Y(float metres)=>y+h-Round(Clamp(metres/travel,0,1)*h);
            int bar=x+w/2-22;
            Box(bar,y,18,h,Mix(Fire,Ink,130));
            Box(bar,Y(k.maxExtension),18,Y(k.minExtension)-Y(k.maxExtension),Mix(Amber,Ink,110));
            Box(bar,Y(k.boxOut),18,Y(k.boxIn)-Y(k.boxOut),Mix(Green,Ink,80));
            Frame(bar,y,18,h,2,Rim);
            for(int m=0;m<=6;m+=2){Box(bar-10,Y(m)-1,10,3,Dim);if(m<6)Value(bar-14,Y(m)-(m==0?20:11),m,1,Dim,1);}
            if(Aim(out _,out _,out float want) && want>-1 && want<travel+1){int v=Y(want);Stroke(bar+22,v,bar+36,v+11,3,Green);Stroke(bar+22,v,bar+36,v-11,3,Green);}
            if(!r.boomLost)Arrow(bar+12,Y(r.boomExtension),-90,11,28,White);
        }

        /// <summary>Repeater of the two light rows under the belly: left the way up or down, right the way forward or aft.
        /// The middle field is green, the next ones amber, the ends red, as on the aircraft.</summary>
        void DirectorLights(int x,int y,int w,int h)
        {
            var k=tanker;
            const int n=7;
            int each=(w-20)/2,step=(h-60)/n;
            for(int row=0;row<2;row++)
            {
                int cx=x+row*(each+20);
                float at=row==0?k.upDown:k.foreAft;
                int lit=k.receiver&&k.range<150?Round(3+3*Clamp(at,-1,1)):-1;
                Label(cx+each/2,y+h-27,row==0?"UP":"FWD",2,Text);Label(cx+each/2,y,row==0?"DN":"AFT",2,Text);
                for(int i=0;i<n;i++)
                {
                    int away=Math.Abs(i-3),v=y+31+i*step;
                    var c=away<2?Green:away<3?Amber:Fire;
                    if(i==lit)Box(cx+6,v,each-12,step-5,c);else Frame(cx+6,v,each-12,step-5,2,Mix(c,Ink,165));
                }
            }
        }

        /// <summary>Fuel drawing: three body tanks, the centre tank and the wings on one line to the boom. Pumps and lines light up
        /// while fuel flows; the dashes run aft.</summary>
        void FuelFlow(Readings r,int x,int y)
        {
            var k=tanker;
            bool flow=k.contact && k.rate>.5f && !r.boomLost;
            var pipe=flow?Lime:Edge;
            const int th=56,wing=77;                                    // tank height, distance of the wing rows from the body row
            int mid=y+wing+th/2;
            // The line first, the tanks cover it.
            Box(x+50,mid-3,570,6,pipe);
            Box(x+438,mid-wing,6,2*wing,pipe);Box(x+180,mid-wing-3,264,6,pipe);Box(x+180,mid+wing-3,264,6,pipe);
            if(flow)
            {
                int run=Round(Clamp(k.seconds,0,60)*48)%24;
                for(int i=run;i<560;i+=24)Box(x+54+i,mid-3,9,6,Ink);
                for(int i=run;i<250;i+=24){Box(x+186+i,mid-wing-3,9,6,Ink);Box(x+186+i,mid+wing-3,9,6,Ink);}
            }
            void Cell(int cx,int cy,int w,string part,float split,string more)
            {
                float kg=Kg(r,part,out float share,out bool gone)*split;
                if(more!=null){kg+=Kg(r,more,out _,out bool g2);float room=Room(r,part)+Room(r,more);share=room>0?Clamp(kg/room,0,1):0;gone&=g2;}
                var c=TankTone(share,gone);
                Box(cx,cy,w,th,Ink);Box(cx,cy,w,Round(th*share),Mix(c,Ink,165));Frame(cx,cy,w,th,2,c);
                if(gone)Label(cx+w/2,cy+15,"X",2,Fire);
                else ValueFit(cx+w/2,cy+13,Round(kg*.01f),3,Green,w-6,0,2,1);
                bool on=flow && !gone && kg>50;
                Box(cx+w+1,cy+th/2-12,24,24,Ink);
                if(on)Disc(cx+w+13,cy+th/2,12,Lime);else Arc(cx+w+13,cy+th/2,10,0,360,3,gone?Fire:Dim);
            }
            Cell(x+4,mid-th/2,84,"fuselage_F",.5f,null);Cell(x+122,mid-th/2,84,"fuselage_F",.5f,null);
            Cell(x+242,mid-th/2,104,"KC46",1,null);Cell(x+470,mid-th/2,84,"fuselage_R",1,null);
            Cell(x+122,mid+wing-th/2,84,"wing1_L",1,"wing2_L");Cell(x+242,mid+wing-th/2,104,"wingRoot_L",1,null);
            Cell(x+122,mid-wing-th/2,84,"wing1_R",1,"wing2_R");Cell(x+242,mid-wing-th/2,104,"wingRoot_R",1,null);
            Label(x+4,mid+wing-13,"L WING",2,Text,-1);Label(x+4,mid-wing-13,"R WING",2,Text,-1);
            // Boom at the end of the line, down when it is out.
            float bx=x+620,down=r.boomElevation>5?1:-.25f;
            if(r.boomLost){Label(x+650,mid-52,"LOST",2,Fire);return;}
            Disc(bx,mid,9,pipe);
            Stroke(bx,mid,bx+52,mid-62*down,9,pipe);Stroke(bx+52,mid-62*down,bx+72,mid-86*down,4,k.contact?Lime:Text);
            if(k.contact)Arc(bx+74,mid-88*down,9,0,360,3,Lime);
            Label(x+704,mid+(down>0?22:-46),"BOOM",2,Text,1);
        }

        // ---- pages ----
        /// <summary>Refuelling page of the pilots.</summary>
        internal void Aar(Readings r)
        {
            var k=tanker;
            BoomWord(12,856,350,5);
            string remark=Remark(r,out var tint);
            Fit(12,816,remark,2,tint,330);
            if(k.receiver)
            {
                Fit(708,862,k.name,4,White,340,1);
                Fit(708,816,k.phase,2,Green,340,1);
            }
            else Label(708,866,"NO RECEIVER",3,Dim,1);
            Rule(0,802,Width);

            LimitBox(r,8,520,340,272,false);
            BoomNumbers(r,8,482,340);
            Telescope(r,360,520,100,272);
            Value(456,482,Round(Clamp(r.boomExtension,0,9.9f)*10),3,Green,1,2,1);Label(362,487,"M",1,Dim,-1);
            DirectorLights(484,566,224,226);
            // Range and closure right under the lights, they belong together.
            bool near=k.range<100;
            Label(484,526,"RNG",2,Text,-1);
            if(k.receiver)Reading(r,708,520,k.range,near?1:0,4,White);else Label(708,520,"---",4,Dim,1);
            Label(484,480,"CLOSE",2,Text,-1);
            if(k.receiver)Value(708,474,Round(k.closure*10),4,k.closure>1.5f&&near?Amber:Green,1,2,1,true);else Label(708,474,"---",4,Dim,1);
            Rule(0,464,Width);

            Label(12,428,"GIVEN T",2,Text,-1);ValueFit(344,408,Round(k.given*.01f),5,Lime,190,1,2,1);
            Label(372,436,"RATE",2,Text,-1);Label(372,408,"KG/MIN",1,Dim,-1);ValueFit(708,408,Round(k.rate*60),5,k.rate>.5f?Lime:Dim,220,1);
            Label(12,366,"CAN GIVE",2,Text,-1);ValueFit(344,358,Round(Givable(r)*.01f),4,GiveTone(r),160,1,2,1);
            Label(372,366,"QUEUE",2,Text,-1);Value(708,358,Math.Max(0,k.queued-(k.receiver?1:0)),4,k.queued>1?Green:Dim,1);
            // The whole fuel as one bar with the reserve line.
            float full=r.fuelMax>0?r.fuelMax:96300,keep=Clamp(k.reserve/full,0,1);
            Meter(12,326,696,18,r.fuelKg/full,FuelTone(r.fuel));
            for(int j=1;j<10;j++)Box(12+Round(j*69.6f),326,3,18,Ink);
            int mark=12+Round(keep*696);
            Box(mark-2,318,5,34,Amber);
            Label(mark+10,296,"RESERVE",1,Amber,-1);Value(mark+130,296,Round(k.reserve*.01f),1,Amber,-1,2,1);
            Label(560,296,"OWN T",1,Text,1);Value(708,296,Round(r.fuelKg*.01f),1,Green,1,2,1);
            Rule(0,288,Width);
            FuelFlow(r,8,68);
            Head("AIR REFUELING",r);
            Tabs(TallTabs,4,Touch.Pfd);
        }
        /// <summary>Distance in the pilot's own unit, right aligned with the unit.</summary>
        void Reading(Readings r,int x,int y,float metres,int decimals,int size,Color32 color)
        {
            float far;string unit;
            if(metres>=3000){far=Range(r,metres);unit=RangeUnit(r);decimals=1;}
            else{far=Height_(r,metres);unit=HeightUnit(r);if(r.imperial)decimals=0;}
            Label(x,y,unit,1,Dim,1);
            ValueFit(x-Measure(unit.AsSpan(),1)-8,y,Round(decimals>0?far*10:far),size,color,150,1,1+decimals,decimals);
        }

        /// <summary>Loading: mass, centre of gravity, the main deck and its door.</summary>
        internal void Load(Readings r)
        {
            // Main deck from above, nose up, from the barrier to the end wall.
            const float scale=21.5f,from=9.65f,to=37f;
            const int cx=138,top=896;
            int Y(float s)=>top-Round((s-from)*scale);
            const int wall=54;
            Box(cx-wall,Y(to),3,Y(from)-Y(to),White);Box(cx+wall-3,Y(to),3,Y(from)-Y(to),White);
            Box(cx-wall,Y(from)-3,2*wall,3,White);Box(cx-wall,Y(to),2*wall,3,White);
            int pallets=0,seats=0;
            foreach(var d in Deck)
            {
                float x=cx+d.xy[0]*scale,w=d.xy[2]*scale-3,h=d.xy[3]*scale-5;
                int bx=Round(x-w/2),by=Y(d.xy[1])-Round(h/2),bw=Round(w),bh=Round(h);
                bool cargo=d.part=="PALLET";
                Frame(bx,by,bw,bh,2,cargo?Green:Dim);
                if(cargo){pallets++;Stroke(bx+4,by+4,bx+bw-5,by+bh-5,2,Edge);Stroke(bx+4,by+bh-5,bx+bw-5,by+4,2,Edge);}
                else
                {
                    seats+=15;
                    for(int row=0;row<3;row++)for(int i=0;i<5;i++)Box(bx+5+i*(bw-8)/5,by+5+row*(bh-8)/3,7,8,Text);
                }
            }
            // Cargo door on the left, hinged at the roof: open it stands out beside the body.
            int d0=Y(13.55f),d1=Y(10.18f);
            var door=!r.doorFitted?Dim:r.door>.02f?White:Green;
            Box(cx-wall-2,d0,7,d1-d0,r.door>.02f?Ink:door);
            if(r.door>.02f){int out_=Round(6+Clamp(r.door,0,1)*50);Frame(cx-wall-out_,d0,out_,d1-d0,3,White);}
            Label(cx,Y(to)-32,"MAIN DECK",2,Text);

            const int X=246,W=462;
            Label(X,872,"GROSS T",2,Text,-1);ValueFit(X+W,842,Round(r.mass*.01f),6,r.mass>MaxMass?Fire:Green,300,1,2,1);
            Meter(X,806,W,18,r.mass/MaxMass,r.mass>MaxMass?Fire:Green);
            for(int j=1;j<10;j++)Box(X+j*W/10,806,3,18,Ink);
            Line(X,764,W,"LIMIT",Round(MaxMass*.01f),1,"T",3,Green);
            Line(X,720,W,"MARGIN",Round((MaxMass-r.mass)*.01f),1,"T",3,r.mass>MaxMass?Fire:Green);
            Rule(X,702,W);
            Line(X,654,W,"FUEL",Round(r.fuelKg*.01f),1,"T",4,FuelTone(r.fuel));
            Line(X,606,W,"WITHOUT FUEL",Round((r.mass-r.fuelKg)*.01f),1,"T",3,Green);
            Rule(X,588,W);
            Label(X,548,"ON THE MAIN DECK",2,Text,-1);
            Line(X,504,W,"PALLETS",pallets,0,null,3,Green);
            Line(X,460,W,"SEATS",seats,0,null,3,Green);
            Rule(X,442,W);
            Line(X,394,W,"CARGO DOOR",!r.doorFitted?"NONE":r.door>.98f?"OPEN":r.door>.02f?"MOVING":"SHUT",3,r.door>.02f?White:Green);
            // The door moves on the ground only.
            bool can=r.doorFitted&&r.parked;
            Key(X,290,220,84,"DOOR",r.door>.02f?"SHUT IT":"OPEN IT",can?0:-1,Touch.CargoDoor);
            Label(X+W,336,can?"PARKED":"LOCKED",2,can?Green:Dim,1);
            Label(X+W,302,can?"KEY O":"NOT PARKED",2,Dim,1);
            Balance(r,24,76,672,166);
            Head("LOAD",r);
            Tabs(TallTabs,5,Touch.Pfd);
        }

        /// <summary>Receiver from behind the tanker: how far it is off the contact point, 12 m to each side, with the range beside it.</summary>
        void Place(int x,int y,int w,int h,bool aft)
        {
            var k=tanker;
            const float half=12;
            float px=w/(2*half),cx=x+w*.5f,cy=y+h*.5f,sign=aft?-1:1;
            Box(Round(cx),y,1,h,Edge);Box(x,Round(cy),w,1,Edge);
            Frame(x,y,w,h,2,Rim);
            for(int i=1;i<=2;i++)Arc(cx,cy,i*4*px,0,360,1.6f,Rim);
            Label(x+8,y+8,aft?"R":"L",2,Text,-1);Label(x+w-8,y+8,aft?"L":"R",2,Text,1);
            Value(Round(cx+4*px)+4,Round(cy)+5,4,1,Dim,-1);
            // Boom tip at the contact point.
            Arc(cx,cy,8,0,360,3,White);Stroke(cx,cy+8,cx,cy+34,4,White);
            if(!k.receiver)return;
            float ax=Clamp(cx+sign*k.right*px,x+34,x+w-34),ay=Clamp(cy+k.above*px,y+20,y+h-20);
            bool off=MathF.Abs(k.right)>half||MathF.Abs(k.above)*px>h*.5f;
            var c=off?Amber:k.inBox||k.contact?Green:Lime;
            // An aircraft from behind: body, wings, fin.
            Arc(ax,ay,8,0,360,4,c);Stroke(ax-32,ay-3,ax-9,ay,4,c);Stroke(ax+9,ay,ax+32,ay-3,4,c);Stroke(ax,ay+9,ax,ay+21,4,c);
        }
        /// <summary>Range to the contact point along the approach, 60 m on the scale, contact at the upper end.</summary>
        void RangeBar(int x,int y,int h)
        {
            var k=tanker;
            const float far=60;
            Box(x,y,4,h,Edge);
            for(int m=0;m<=60;m+=20){int v=y+h-m*h/60;Box(x-10,v-1,12,3,Dim);Value(x-14,Math.Min(v-11,y+h-23),m,1,Dim,1);}
            if(k.receiver){float v=y+h-Clamp(k.range/far,0,1)*h;Arrow(x+5,v,-90,11,26,k.range>far?Amber:White);}
        }

        /// <summary>RCVR side window: who is at the boom, what he has and wants, where he is, and who waits.</summary>
        internal void Receivers(Readings r)
        {
            var k=tanker;
            if(!k.fitted){Label(280,560,"REFUELING OFF",4,Dim);Label(280,520,"NO PLUGIN",2,Dim);}
            else if(k.receiver)
            {
                Fit(16,862,k.name,4,White,524);
                Fit(16,826,k.phase,2,k.contact?Lime:Green,300);
                if(k.inBox&&!k.contact)Label(542,826,"IN THE BOX",2,Green,1);
                Rule(12,812,Width-20);
                Gauge(24,540,94,250);
                float room=Math.Max(0,k.rcvrMax-k.rcvrFuel),want=k.limit>0?Math.Min(room,Math.Max(0,k.limit-k.taken)):room;
                Line(196,752,346,"HAS",Round(k.rcvrFuel*.01f),1,"T",4,FuelTone(k.rcvrMax>0?k.rcvrFuel/k.rcvrMax:0));
                Line(196,700,346,"WANTS",Round(want*.01f),1,"T",4,Green);
                Line(196,648,346,"TAKEN",Round(k.taken*.01f),1,"T",4,Lime);
                Line(196,596,346,"KG/MIN",Round(k.rate*60),0,null,4,k.rate>.5f?Lime:Dim);
                Label(196,550,"FULL IN",2,Text,-1);Clock(542,544,k.rate>.5f?want/k.rate:0,4,Green);
                Rule(12,524,Width-20);
                Place(20,268,300,240,false);
                RangeBar(386,274,230);
                Label(542,482,"RANGE",2,Text,1);Reading(r,542,438,k.range,k.range<100?1:0,4,White);
                Label(542,392,"CLOSE",2,Text,1);Value(542,348,Round(k.closure*10),4,k.closure>1.5f&&k.range<100?Amber:Green,1,2,1,true);
                Rule(12,254,Width-20);
                Label(16,218,"NEXT",2,Text,-1);
                if(k.queued<2)Label(542,218,"NOBODY WAITS",2,Dim,1);
                for(int i=1;i<Math.Min(k.queued,k.queue.Length);i++)Waiting(r,k.queue[i],i+1,212-i*50);
            }
            else
            {
                Label(16,862,"NO RECEIVER",4,Dim,-1);
                Label(16,822,k.nearCount>0?"AIRCRAFT NEAR BY":"NO AIRCRAFT NEAR BY",2,Text,-1);
                Label(300,780,"BRG",1,Dim,1);Label(424,780,"RANGE",1,Dim,1);Label(542,780,"FUEL %",1,Dim,1);
                Rule(12,770,Width-20);
                for(int i=0;i<Math.Min(6,k.nearCount);i++)
                {
                    ref var n=ref k.near[i];
                    int y=722-i*92;
                    Fit(16,y+8,n.name,3,n.able?Green:Dim,524);
                    if(!n.able)Fit(16,y-26,"CANNOT REFUEL",1,Dim,216);else Fit(16,y-26,n.phase??"",1,Dim,180);
                    if(n.able)Value(300,y-28,Round((n.bearing+360)%360)%360,2,Text,1,3);
                    Reading(r,424,y-28,n.range,0,2,Text);
                    if(n.fuel>=0)Value(542,y-28,Round(n.fuel*100),3,FuelTone(n.fuel),1);else Label(542,y-28,"---",2,Dim,1);
                    Rule(12,y-38,Width-20);
                }
                if(k.nearTotal>6)Line(16,166,526,"MORE",k.nearTotal-6,0,null,2,Dim);
                Line(16,112,526,"CAN GIVE",Round(Givable(r)*.01f),1,"T",4,GiveTone(r));
                Fit(16,74,Remark(r,out var tint),2,tint,526);
            }
            Head("RECEIVER",r);
            Tabs(WideTabs,2,Touch.Cam);
        }
        void Waiting(Readings r,in Tanker.Row n,int place,int y)
        {
            Value(16,y,place,3,Text,-1);
            Fit(52,y,n.name,3,Green,250);
            Reading(r,440,y,n.range,0,2,Text);
            if(n.fuel>=0){Value(522,y,Round(n.fuel*100),2,FuelTone(n.fuel),1);Label(542,y,"%",1,Dim,1);}
        }
        /// <summary>Upright fuel gauge of the receiver: what he brought, what he took, what is free.</summary>
        void Gauge(int x,int y,int w,int h)
        {
            var k=tanker;
            float max=k.rcvrMax>0?k.rcvrMax:1,has=Clamp(k.rcvrFuel/max,0,1),took=Clamp(k.taken/max,0,has);
            Box(x,y,w,h,Well);
            Box(x,y,w,Round(h*has),Mix(Lime,Ink,150));
            Box(x,y+Round(h*(has-took)),w,Round(h*took),Mix(Lime,Ink,40));
            Frame(x,y,w,h,3,Lime);
            for(int i=1;i<4;i++){Box(x+w,y+h*i/4-1,12,3,Dim);}
            Label(x+w+16,y+h-22,"F",2,Dim,-1);Label(x+w+16,y+2,"E",2,Dim,-1);Label(x+w+16,y+h/2-12,"H",2,Dim,-1);
            Box(x-4,y+Round(h*has)-2,w+8,5,White);
            Value(x+w/2,y+Round(h*Clamp(has-.17f,.03f,.8f)),Round(has*100),3,took>.17f?Ink:has>.17f?White:Green);
        }

        // Window of the camera picture on the BoomView page, 16:9. The other pages crop the same picture.
        internal const int ViewX=16,ViewY=12,ViewW=896,ViewH=504;
        /// <summary>CAM side window: the boom picture above, the numbers of the boom below.</summary>
        internal void Sensor(Readings r)
        {
            var k=tanker;
            Picture(10,602,544,306);
            BoomWord(20,550,524,4);
            Fit(20,506,k.receiver?k.name:Remark(r,out _),2,k.receiver?White:Dim,524);
            Rule(12,498,Width-20);
            // The box as the camera sees it: the tanker's right is on the left.
            LimitBox(r,16,214,304,272,true);
            Telescope(r,326,214,100,272);
            int x=542;
            Label(x,460,"EL",2,Text,1);Label(x,376,"AZ",2,Text,1);Label(x,292,"TUBE M",2,Text,1);
            if(r.boomLost){Label(x,414,"---",4,Dim,1);Label(x,330,"---",4,Dim,1);Label(x,246,"---",4,Dim,1);}
            else
            {
                Value(x,414,Round(r.boomElevation),4,Green,1,1,0,false,true);Value(x,330,Round(Clamp(MathF.Abs(r.boomAzimuth),0,99)),4,Green,1,1,0,false,true);
                if(MathF.Abs(r.boomAzimuth)>=.5f)Label(446,334,r.boomAzimuth>0?"R":"L",3,Green,-1);
                Value(x,246,Round(Clamp(r.boomExtension,0,9.9f)*10),4,Green,1,2,1);
            }
            Rule(12,200,Width-20);
            Label(20,160,"RANGE",2,Text,-1);if(k.receiver)Reading(r,290,154,k.range,k.range<100?1:0,4,White);else Label(290,154,"---",4,Dim,1);
            Label(312,160,"CLOSE",2,Text,-1);if(k.receiver)Value(x,154,Round(k.closure*10),4,k.closure>1.5f&&k.range<100?Amber:Green,1,2,1,true);else Label(x,154,"---",4,Dim,1);
            Label(20,96,"GIVEN T",2,Text,-1);ValueFit(290,90,Round(k.given*.01f),4,Lime,140,1,2,1);
            Label(312,96,"KG/MIN",2,Text,-1);ValueFit(x,90,Round(k.rate*60),4,k.rate>.5f?Lime:Dim,110,1);
            Head(r.targetFeed?"TARGET CAMERA":r.nativeFeed?"NOSE CAMERA":"BOOM CAMERA",r);
            Tabs(WideTabs,0,Touch.Cam);
        }

        /// <summary>The three wide screens above the operators: the same picture, cropped.</summary>
        partial void Panorama(Readings r)=>Picture(0,0,Width,Height);

        /// <summary>Main screen of the operators. The marks inside the picture are drawn with it, see Overlay.</summary>
        partial void BoomView(Readings r)
        {
            Picture(ViewX,ViewY,ViewW,ViewH);
            Head("BOOM CAMERA",r);
        }

        /// <summary>Operators' left touch display: boom and offload.</summary>
        partial void ArsOffload(Readings r)
        {
            var k=tanker;
            BoomWord(16,474,360,4);
            Fit(Width-16,480,Remark(r,out var tint),2,tint,420,1);
            Rule(8,460,Width-16);
            LimitBox(r,16,60,344,388,true);
            BoomNumbers(r,16,16,344);
            Telescope(r,372,60,100,388);
            Label(376,20,"M",1,Dim,-1);Value(470,16,Round(Clamp(r.boomExtension,0,9.9f)*10),3,Green,1,2,1);
            const int X=500,W=380;
            Line(X,400,W,"GIVEN",Round(k.given*.01f),1,"T",5,Lime);
            Line(X,344,W,"RATE",Round(k.rate*60),0,"KG/MIN",4,k.rate>.5f?Lime:Dim);
            Line(X,288,W,"CAN GIVE",Round(Givable(r)*.01f),1,"T",4,GiveTone(r));
            Line(X,240,W,"RESERVE",Round(k.reserve*.01f),1,"T",3,Amber);
            Line(X,196,W,"OWN FUEL",Round(r.fuelKg*.01f),1,"T",3,FuelTone(r.fuel));
            float full=r.fuelMax>0?r.fuelMax:96300;
            Meter(X,160,W,18,r.fuelKg/full,FuelTone(r.fuel));
            int mark=X+Round(Clamp(k.reserve/full,0,1)*W);
            Box(mark-2,152,5,34,Amber);
            Rule(X,140,W);
            Label(X,96,"RANGE",2,Text,-1);if(k.receiver)Reading(r,X+W,90,k.range,k.range<100?1:0,4,White);else Label(X+W,90,"---",4,Dim,1);
            Label(X,46,"CLOSE",2,Text,-1);if(k.receiver)Value(X+W,40,Round(k.closure*10),4,k.closure>1.5f&&k.range<100?Amber:Green,1,2,1,true);else Label(X+W,40,"---",4,Dim,1);
            Head("BOOM",r);
        }

        /// <summary>Operators' right touch display: receiver, queue, aircraft near by.</summary>
        partial void ArsReceivers(Readings r)
        {
            var k=tanker;
            if(!k.fitted){Label(Width/2,280,"REFUELING OFF",4,Dim);Head("RECEIVERS",r);return;}
            if(k.receiver)
            {
                Fit(16,476,k.name,4,White,560);Fit(Width-16,480,k.phase,2,k.contact?Lime:Green,280,1);
                Rule(8,460,Width-16);
                Gauge(28,196,100,244);
                float room=Math.Max(0,k.rcvrMax-k.rcvrFuel),want=k.limit>0?Math.Min(room,Math.Max(0,k.limit-k.taken)):room;
                Line(210,402,270,"HAS",Round(k.rcvrFuel*.01f),1,"T",4,FuelTone(k.rcvrMax>0?k.rcvrFuel/k.rcvrMax:0));
                Line(210,346,270,"WANTS",Round(want*.01f),1,"T",4,Green);
                Line(210,290,270,"TAKEN",Round(k.taken*.01f),1,"T",4,Lime);
                Line(210,244,270,"KG/MIN",Round(k.rate*60),0,null,3,k.rate>.5f?Lime:Dim);
                Label(210,204,"FULL IN",2,Text,-1);Clock(480,200,k.rate>.5f?want/k.rate:0,3,Green);
                Place(506,196,284,248,true);
                RangeBar(846,202,236);
            }
            else
            {
                Label(16,478,"NO RECEIVER",4,Dim,-1);
                Rule(8,460,Width-16);
                Label(560,428,"BRG",1,Dim,1);Label(720,428,"RANGE",1,Dim,1);Label(880,428,"FUEL %",1,Dim,1);
                for(int i=0;i<Math.Min(4,k.nearCount);i++)
                {
                    ref var n=ref k.near[i];
                    int y=380-i*48;
                    Fit(16,y,n.name,3,n.able?Green:Dim,460);
                    Value(560,y+2,Round((n.bearing+360)%360)%360,2,Text,1,3);Reading(r,720,y+2,n.range,0,2,Text);
                    if(n.fuel>=0)Value(880,y,Round(n.fuel*100),3,FuelTone(n.fuel),1);else Label(880,y,"---",3,Dim,1);
                }
                if(k.nearCount==0)Label(16,380,"NO AIRCRAFT NEAR BY",3,Dim,-1);
            }
            Rule(8,180,Width-16);
            Label(16,142,"QUEUE",2,Text,-1);
            int first=k.receiver?1:0;
            if(k.queued<=first)Label(Width-16,142,"NOBODY WAITS",2,Dim,1);
            for(int i=first;i<Math.Min(k.queued,k.queue.Length);i++)
            {
                ref var n=ref k.queue[i];
                int y=92-(i-first)*48;
                Value(16,y,i+1,3,Text,-1);Fit(60,y,n.name,3,Green,420);Reading(r,720,y+2,n.range,0,2,Text);
                if(n.fuel>=0){Value(858,y,Round(n.fuel*100),3,FuelTone(n.fuel),1);Label(880,y,"%",1,Dim,1);}
            }
            Head("RECEIVERS",r);
        }

        // ---- camera picture: made ready off the main thread, see VideoDisplay ----
        /// <summary>What the marks in the picture need. Filled on the main thread while the worker rests.
        /// Points are x, y from the lower left, 0..1. Not a number = behind the camera.</summary>
        internal sealed class Sight
        {
            internal const int Around=32;
            internal readonly float[] limit=new float[2*Around],box=new float[2*Around],trail=new float[2],target=new float[2];
            internal bool boom;                                     // the picture comes from the boom camera
            internal float apart=.083f;                             // seconds since the picture before
            internal readonly Readings now=new Readings();
        }
        /// <summary>Point k of the outline of an angle window: 8 on each side, from the lower left corner round.</summary>
        internal static void Corner(int k,float low,float high,float side,out float elevation,out float azimuth)
        {
            float f=(k%8)/8f;
            int edge=k/8;
            elevation=edge==0?high:edge==1?high+(low-high)*f:edge==2?low:low+(high-low)*f;
            azimuth=edge==0?-side+2*side*f:edge==1?side:edge==2?side-2*side*f:-side;
        }
        /// <summary>Copies what the marks show from the pages' data.</summary>
        internal void Follow(Tanker k)
        {
            var t=tanker;
            t.fitted=k.fitted;t.state=k.state;t.level=k.level;t.receiver=k.receiver;t.contact=k.contact;t.inBox=k.inBox;t.name=k.name;t.range=k.range;t.closure=k.closure;
            t.right=k.right;t.above=k.above;t.ahead=k.ahead;t.travel=k.travel;t.minExtension=k.minExtension;t.maxExtension=k.maxExtension;t.boxIn=k.boxIn;t.boxOut=k.boxOut;
            t.retracted=k.retracted;t.trailElevation=k.trailElevation;t.trailExtension=k.trailExtension;
        }

        readonly byte[] tone=new byte[256];
        readonly Color32[] glow=new Color32[256+2*Grain];
        const int Grain=7;
        sbyte[] noise;
        float dark=8,bright=200;
        /// <summary>Different brightness steps in the newest picture. An empty picture has one or two.</summary>
        internal int steps;
        /// <summary>Camera picture on a green phosphor tube: brightness only, automatic gain, a little grain. Then the marks.</summary>
        internal void Develop(Color32[] raw,int w,int h,int frame,Sight sight)
        {
            if(Pixels==null || Pixels.Length!=w*h)Pixels=new Color32[w*h];
            Width=w;Height=h;
            if(noise==null)
            {
                var dice=new System.Random(46);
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
            float pace=frame<2?1:1-MathF.Pow(.8f,sight.apart/.083f);        // a fifth of the way at twelve pictures a second, most of it at one
            dark+=(lo-dark)*pace;bright+=(hi-bright)*pace;
            float span=Math.Max(48,bright-dark);                    // at most five times: a black night stays dark
            for(int i=0;i<256;i++)tone[i]=(byte)(14+176*MathF.Pow(Clamp((i-dark)/span,0,1),.9f));
            var px=Pixels;var n=noise;
            int at=frame*2741;
            for(int i=0;i<w*h;i++)px[i]=glow[tone[Grey8(raw[i])]+n[(i+at+(i>>13)*37)&8191]+Grain];
            if(sight.boom)Marks(sight);
        }
        static int Grey8(Color32 c)=>(c.r*77+c.g*150+c.b*29)>>8;

        /// <summary>Marks in the boom picture. The panorama shows rows 73 to 431 only, so everything stays between them.</summary>
        void Marks(Sight s)
        {
            var k=tanker;var r=s.now;
            void Join(float[] p,int step,int keep,float weight,Color32 c)
            {
                for(int i=0;i<Sight.Around;i++)
                {
                    if(i%step>=keep)continue;
                    int j=(i+1)%Sight.Around;
                    float ax=p[2*i]*Width,ay=p[2*i+1]*Height,bx=p[2*j]*Width,by=p[2*j+1]*Height;
                    if(!(MathF.Abs(ax)<4000&&MathF.Abs(ay)<4000&&MathF.Abs(bx)<4000&&MathF.Abs(by)<4000))continue;
                    Stroke(ax,ay,bx,by,weight+3,Ink);Stroke(ax,ay,bx,by,weight,c);
                }
            }
            bool shown=k.fitted && !r.boomLost && (r.boomElevation>5 || k.receiver);       // a stowed boom needs no marks
            if(shown)
            {
                // Disconnect limits thin, the box for the contact strong. Lit green as soon as the receiver is in it.
                Join(s.limit,1,1,2,Text);
                Join(s.box,1,1,k.contact?6:4,k.inBox||k.contact?Green:Lime);
                float x=s.trail[0]*Width,y=s.trail[1]*Height;
                if(MathF.Abs(x)<4000&&MathF.Abs(y)<4000)
                {
                    Stroke(x-15,y,x+15,y,5,Ink);Stroke(x,y-15,x,y+15,5,Ink);Stroke(x-14,y,x+14,y,2,Green);Stroke(x,y-14,x,y+14,2,Green);
                }
                x=s.target[0]*Width;y=s.target[1]*Height;
                if(k.receiver&&!k.contact&&x>20&&x<Width-20&&y>80&&y<Height-80)
                {
                    const float d=17;
                    for(int pass=0;pass<2;pass++)
                    {
                        float t=pass==0?7:4;var c=pass==0?Ink:White;
                        Stroke(x-d,y,x,y+d,t,c);Stroke(x,y+d,x+d,y,t,c);Stroke(x+d,y,x,y-d,t,c);Stroke(x,y-d,x-d,y,t,c);
                    }
                }
            }
            // State, receiver, range. Dark bands keep the type readable over a bright picture.
            Shade(8,372,258,58,Ink,150);BoomWord(16,384,242,4);
            if(!shown)return;
            Shade(Width-118,78,110,270,Ink,150);Telescope(r,Width-112,90,100,246);
            if(!k.receiver)return;
            Shade(Width-258,372,250,58,Ink,150);Fit(Width-16,386,k.name,3,White,234,1);
            Shade(8,78,258,104,Ink,150);
            Label(16,140,"RNG",3,Text,-1);Reading(r,256,136,k.range,k.range<100?1:0,4,White);
            Label(16,92,"CLOSE",3,Text,-1);Value(256,88,Round(k.closure*10),4,k.closure>1.5f&&k.range<100?Amber:Green,1,2,1,true);
        }
    }
}
