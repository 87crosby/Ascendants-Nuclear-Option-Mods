using System;
using UnityEngine;

namespace AH1Z
{
    // The main displays use 600 × 600 logical units on a 4:3 panel. Labels at the rim stand beside the key that
    // they name: six keys along the top and the bottom, six down each side. Drawing a label registers its touch area.
    internal sealed partial class InstrumentPanel
    {
        internal const float Side=600;
        const float Top=530,Foot=36;                    // room of a page between the status line and the lower labels
        internal struct Soft { internal char row; internal int n; internal float x,y,w,h; internal Touch touch; }
        internal readonly Soft[] softs=new Soft[24];
        internal int softCount;
        Touch hot;
        static readonly string[] Tabs={"FLT","PWR","MAP","TGT","WPN","SYS"};
        internal static readonly Touch[] TabTouch={Touch.Flight,Touch.Engine,Touch.Map,Touch.Target,Touch.Weapons,Touch.Systems};
        const float KeyPitch=.0300f/CabinDims.Glass*Side,SidePitch=.0175f/CabinDims.GlassHeight*Side,SideFirst=(.5f+.0525f/CabinDims.GlassHeight)*Side;

        void Tag(char row,int n,string label,Touch touch,bool on=false)
        {
            float w=Span(label.AsSpan(),1)/S-4,x,y;
            if(row=='T' || row=='B'){x=300+(n-3.5f)*KeyPitch-w*.5f;y=row=='T'?577:7;}
            else {y=SideFirst-(n-1)*SidePitch-9;x=row=='L'?5:595-w;}
            bool lit=touch!=Touch.None && touch==hot;
            if(lit)Box(x-6,y-5,w+12,27,White);
            if(on || lit)Cell(x-6,y-5,w+12,27,lit?White:Green,1.9f);
            Label(x,y,label,1,lit?Black:on?Green:Text,-1);
            if(touch==Touch.None || softCount==softs.Length)return;
            float half=row=='T' || row=='B'?KeyPitch*.5f:0;
            softs[softCount++]=half>0?new Soft{row=row,n=n,x=x+w*.5f-half,y=row=='T'?566:0,w=2*half,h=34,touch=touch}:new Soft{row=row,n=n,x=row=='L'?0:x-10,y=y-20,w=w+15,h=56,touch=touch};
        }
        internal static Touch Find(Soft[] list,int count,float x,float y)
        {
            for(int i=0;i<count;i++)if(x>=list[i].x && x<list[i].x+list[i].w && y>=list[i].y && y<list[i].y+list[i].h)return list[i].touch;
            return Touch.None;
        }
        internal static Touch Find(Soft[] list,int count,char row,int n)
        {
            for(int i=0;i<count;i++)if(list[i].row==row && list[i].n==n)return list[i].touch;
            return Touch.None;
        }

        internal void Draw(Readings a)
        {
            Clear();softCount=0;hot=a.hot;
            if(a.page==Page.Auxiliary){Auxiliary(a);return;}
            for(int i=0;i<6;i++)Tag('T',i+1,Tabs[i],TabTouch[i],(int)a.page==i);
            Tag('B',1,"DIM",Touch.Dimmer);Tag('B',2,"BRT",Touch.Brighter);
            Tag('B',6,"RST",Touch.Reset);
            if(a.page!=Page.Map && a.page!=Page.Target && a.page!=Page.Weapons)
            {
                Tag('B',3,"HVR",Touch.Hover,a.page==Page.Hover);
                Tag('B',4,"CTRL",Touch.Controls,a.page==Page.Controls);
            }
            if(a.page!=Page.Weapons)Tag('B',5,"TSS",Touch.Video,a.page==Page.Video);
            switch(a.page)
            {
                case Page.Flight:Flight(a);break;
                case Page.Engine:Engine(a);break;
                case Page.Map:Map(a);break;
                case Page.Target:Target(a);break;
                case Page.Hover:HoverPage(a);break;
                case Page.Controls:Controls(a);break;
                case Page.Weapons:Weapons(a);break;
                case Page.Systems:Systems(a);break;
                case Page.Comm:Comm(a);break;
                default:Camera(a);break;
            }
        }

        // ---- units ----
        // A value outside the range of the counters is no reading.
        static int Whole(float v)=>v>-9e6f && v<9e6f?Round(v):int.MinValue;
        static float Speed(Readings a,float v)=>a.imperial?v*1.943844f:v*3.6f;
        static float Feet(Readings a,float v)=>a.imperial?v*3.28084f:v;
        static float Mass(Readings a,float v)=>a.imperial?v*2.204623f:v;
        static string SpeedUnit(Readings a)=>a.imperial?"KT":"KM/H";
        static string HeightUnit(Readings a)=>a.imperial?"FT":"M";
        static string MassUnit(Readings a)=>a.imperial?"LB":"KG";
        static string FarUnit(Readings a)=>a.imperial?"NM":"KM";
        void Far(Readings a,float x,float y,float metres,int size,Color32 c,int align)
        {
            float v=metres/(a.imperial?1852:1000);
            if(!(v<9999))Label(x,y,"---",size,c,align);else if(v<9.95f)Value(x,y,Round(v*10),size,c,align,1,1);else Value(x,y,Round(v),size,c,align);
        }

        // ---- status line ----
        // One line for every page. A warning takes it over, with the count of further ones.
        bool Status(Readings a,string name)
        {
            const float y=536,h=30;
            if(a.missiles>0)
            {
                Box(2,y,596,h,RedFill);Cell(2,y,596,h,Red,2.4f);
                float x=Item(14,y+7,"MISSILE",a.missiles,null,White);
                if(a.threats>0){x=Item(x+22,y+7,"BRG",(Whole(a.threat[0])%360+360)%360,null,White,3);Label(x+20,y+7,"RNG",1,Text,-1);Far(a,x+74,y+7,a.threatRange[0],1,White,-1);Label(x+136,y+7,FarUnit(a),0,Text,-1);}
                return true;
            }
            if(a.faultCount>0)
            {
                var tone=a.severe[0]?Red:Amber;
                Box(2,y,596,h,a.severe[0]?RedFill:AmberFill);Cell(2,y,596,h,tone,2.4f);
                Label(14,y+7,a.faults[0]??"FAULT",1,White,-1);
                if(a.faultCount>1){Label(586,y+7,"MORE",1,tone,1);Value(520,y+7,a.faultCount-1,1,tone,1,1,0,true);}
                return true;
            }
            Cell(2,y,596,h,Dim);
            Label(14,y+7,name,1,Green,-1);
            if(hot!=Touch.None)
            {
                Box(211,y+2,384,h-4,White);
                Label(403,y+7,KeyTitle(hot),1,Black);
                return true;
            }
            return false;
        }
        void DriveLine(Readings a,string name)
        {
            if(Status(a,name))return;
            Item(150,543,"NR",Whole(a.nr*100),"%",RotorTone(a.nr));
            Item(262,543,"TQ",Whole(a.engines[0].torque*100),null,Tone(a.engines[0]));
            Value(348,543,Whole(a.engines[1].torque*100),1,Tone(a.engines[1]),-1);
            Item(414,543,"FUEL",Whole(Mass(a,a.fuelKg)),MassUnit(a),a.fuel<.1f?Red:a.fuel<.2f?Amber:Green);
        }
        void MissionLine(Readings a,string name)
        {
            if(Status(a,name))return;
            float x=150;
            string weapon=a.weapon??"NO WPN";int n=Math.Min(weapon.Length,10);
            Type(x,543,weapon.AsSpan(0,n),1,Text,-1);
            if(a.weapon!=null)Value(x+n*14.4f+10,543,a.weaponLeft,1,a.weaponLeft>0?Green:Amber,-1);
            for(int i=0;i<a.counterCount;i++)if(a.counters[i].active)Item(390,543,"CM",a.counters[i].left,null,a.counters[i].left>0?Green:Amber);
            Label(586,543,a.clock,1,Green,1);
        }
        float Item(float x,float y,string name,int value,string unit,Color32 tone,int places=1)
        {
            Label(x,y,name,1,Text,-1);x+=name.Length*14.4f+7;
            var n=Digits(value,places);Type(x,y,n,1,tone,-1);x+=n.Length*14.4f;
            if(unit!=null)Label(x+3,y,unit,0,Text,-1);
            return x+(unit==null?0:unit.Length*12+3);
        }
        // Name on the left, value and unit on the right of a ruled row.
        void Line_(float x0,float x1,float y,string name,int value,string unit,Color32 tone,int places=1,int decimals=0)
        {
            Box(x0,y-7,x1-x0,1.4f,Dim);
            Label(x0+6,y,name,1,Text,-1);
            float right=x1-6;
            if(unit!=null){Label(right,y+1,unit,0,Text,1);right-=unit.Length*12+5;}
            Value(right,y,value,1,tone,1,places,decimals);
        }

        // Keep geometrical instruments conformal on 8 x 6 inch glass. Reduce each four
        // horizontal samples to three by area in place, working from centre outwards.
        // The square DFD, perimeter text, key hit regions and video have their own projection.
        void MfdPlot(float centre,float radius,float bottom,float top)
        {
            int mid=Round(centre*S);
            int n=Math.Min(Math.Min(mid,Width-mid),Round(radius*S))/4;
            int low=Math.Max(0,Round(bottom*S)),high=Math.Min(Height,Round(top*S));
            for(int y=low;y<high;y++)
            {
                int c=y*Width+mid;
                for(int sign=-1;sign<=1;sign+=2)
                {
                    int src=c+(sign<0?-1:0),dst=src;
                    for(int i=0;i<n;i++,src+=sign*4,dst+=sign*3)
                    {
                        var a=Pixels[src];var b=Pixels[src+sign];var d=Pixels[src+2*sign];var e=Pixels[src+3*sign];
                        if((a.g|b.g|d.g|e.g|a.r|b.r|d.r|e.r|a.b|b.b|d.b|e.b)<=1)
                        {
                            Pixels[dst]=Pixels[dst+sign]=Pixels[dst+2*sign]=Black;
                            continue;
                        }
                        Pixels[dst]=Mix(a,b,64);
                        Pixels[dst+sign]=Mix(b,d,128);
                        Pixels[dst+2*sign]=Mix(d,e,191);
                    }
                }
                Array.Fill(Pixels,Black,c-4*n,n);Array.Fill(Pixels,Black,c+3*n,n);
            }
        }

        // ---- flight ----
        void Flight(Readings a)
        {
            CX=266;CY=304;Ball=116;Low=186;High=422;climbX=546;reach=88;PitchScale=5.0f;
            Horizon(a.pitch,a.sine,a.cosine);Ladder(a.pitch,a.sine,a.cosine);Bank(a.sine,a.cosine);Datum();
            MfdPlot(CX,142,166,449);
            Tape(false,6,88,MathF.Max(0,Speed(a,a.speed)));
            Tape(true,424,100,MathF.Max(0,Feet(a,a.agl)));
            Climb(a.imperial?a.climb*1.9685f:a.climb,a.climb<Sink);
            Heading(a.heading,120,292,478,50);
            Label(50,434,SpeedUnit(a),1,Text);Label(476,434,a.imperial?"RALT FT":"RALT M",1,Text);
            Label(568,434,"VSI",1,Text);Label(568,164,a.imperial?"X100":"M/S",0,Text);

            Cell(4,Foot,192,122,Dim);Cell(200,Foot,200,122,Dim);Cell(404,Foot,192,122,Dim);
            Line_(8,192,134,"TQ 1",Whole(a.engines[0].torque*100),"%",Tone(a.engines[0]));
            Line_(8,192,105,"TQ 2",Whole(a.engines[1].torque*100),"%",Tone(a.engines[1]));
            Line_(8,192,76,"NR",Whole(a.nr*100),"%",RotorTone(a.nr));
            Line_(8,192,47,"LOAD",Whole(a.g*10),"G",a.g>3.2f || a.g<-.4f?Amber:Green,1,1);
            Hover(a,300,97,50);
            Line_(408,592,134,"MSL",Whole(Feet(a,a.msl)),HeightUnit(a),Green);
            Line_(408,592,105,"GS",Whole(Speed(a,a.ground)),SpeedUnit(a),Green);
            Line_(408,592,76,"TRK",(Whole(a.track)%360+360)%360,null,Green,3);
            Line_(408,592,47,"WIND",Whole(Speed(a,a.wind)),SpeedUnit(a),Green);
            DriveLine(a,"FLIGHT");
        }

        // Velocity over the ground, nose up. The ring is ten metres a second; beyond it the line stops at the rim.
        void Hover(Readings a,float x,float y,float r)
        {
            Arc(x,y,r,0,360,1.8f,Line1);Arc(x,y,r*.5f,0,360,1.6f,Dim);
            for(int i=0;i<12;i++)Radial(x,y,i*30,r-6,r,1.8f,Line1);
            Line(x-9,y,x+9,y,1.8f,White);Line(x,y-9,x,y+9,1.8f,White);
            float v=MathF.Sqrt(a.ahead*a.ahead+a.right*a.right);
            if(v>.15f && v<1e6f)
            {
                float k=MathF.Min(v,10)/10*r/v,u=x+a.right*k,w=y+a.ahead*k;
                Line(x,y,u,w,2.8f,Green);Disc(u,w,4.6f,Green);Disc(u,w,2.2f,Black);
            }
            if(a.wind>1 && a.wind<1e6f)
            {
                float w=(a.windFrom-a.heading)*Rad,s=MathF.Sin(w),c=MathF.Cos(w),q=r+13;
                Line(x+s*q,y+c*q,x+s*(r+1),y+c*(r+1),2.6f,White);
                Span<float> t=stackalloc float[]{x+s*(r-1),y+c*(r-1),x+s*(r+8)+c*5,y+c*(r+8)-s*5,x+s*(r+8)-c*5,y+c*(r+8)+s*5};Fill(t,White);
            }
            MfdPlot(x,72,39,156);
            Label(212,136,"VEL",0,Text,-1);Label(390,136,v>10?"MAX":"10 M/S",0,Text,1);
        }

        // ---- engines and drive ----
        static Color32 Tone(in Readings.Engine e)=>e.gone || e.failed?Red:e.off?Amber:e.damaged || e.torque>1.0f?Amber:Green;
        void Column(float x,float part,float mark,int value,Color32 tone)
        {
            const float y=262,h=212;
            Cell(x-15,y,30,h,Dim);
            float top=y+3+(h-6)*Math.Clamp(part,0f,1f);
            if(part>0){Box(x-10,y+3,20,top-y-3,Mix(Black,tone,130));Box(x-12,top-3,24,4,tone);}
            if(mark>0){float m=y+3+(h-6)*mark;Box(x-20,m,8,2,Red);Box(x+12,m,8,2,Red);}
            Value(x,y-26,value,1,tone);
        }
        void Engine(Readings a)
        {
            Label(90,506,"TORQUE %",1,Text);Label(228,506,"TGT EST",1,Text);Label(372,506,"NP NR NP",1,Text);Label(528,506,"NG %",1,Text);
            for(int i=0;i<2;i++)
            {
                var e=a.engines[i];var tone=Tone(e);
                Column(64+52*i,e.torque/1.25f,.8f,Whole(e.torque*100),tone);
                Column(200+56*i,e.tgt/1000f,.89f,Whole(e.tgt),e.tgt>890?Amber:tone);
                Column(324+96*i,e.gone || e.off || e.failed?0:a.nr/1.25f,.84f,Whole(e.gone || e.off || e.failed?0:a.nr*100),tone);
                Column(502+52*i,e.gas/1.1f,.95f,Whole(e.gas*100),tone);
                Label(64+52*i,480,i==0?"1":"2",1,Text);Label(200+56*i,480,i==0?"1":"2",1,Text);Label(324+96*i,480,i==0?"1":"2",1,Text);Label(502+52*i,480,i==0?"1":"2",1,Text);
            }
            Column(372,a.nr/1.25f,.84f,Whole(a.nr*100),RotorTone(a.nr));Label(372,480,"R",1,White);
            // Drive train: both engines through their nose gearboxes into the main transmission, the shaft to the tail rotor.
            float tail=a.tail/Airframe.TailRpm;
            bool cut=a.levels[CockpitCondition.TailRotor]>=(byte)CockpitCondition.Severity.Out || a.levels[CockpitCondition.TailBoom]==(byte)CockpitCondition.Severity.Lost;
            for(int i=0;i<2;i++)
            {
                var e=a.engines[i];var tone=Tone(e);float x=i==0?4:460,m=i==0?-1:1;
                Node(x,172,136,38,i==0?"ENG 1":"ENG 2",e.gone?"LOST":e.failed?"OUT":e.off?"OFF":null,tone);
                bool drives=!e.gone && !e.failed && !e.off;
                Line(300+m*160,191,300+m*78,191,3f,drives?Green:tone);
                if(!drives){Line(300+m*119-8,183,300+m*119+8,199,3f,Red);Line(300+m*119-8,199,300+m*119+8,183,3f,Red);}
            }
            Node(222,166,156,50,"MAIN XMSN",null,RotorTone(a.nr));
            Line(300,166,300,120,3f,cut?Red:Green);
            if(cut){Line(292,135,308,151,3f,Red);Line(292,151,308,135,3f,Red);}
            Node(202,82,196,38,"TAIL ROTOR",cut?"CUT":null,cut?Red:RotorTone(tail));
            Cell(4,Foot,186,122,Dim);
            // The game has no hydraulic or electric system. The rules follow the gearbox that drives the pumps and generators.
            Label(12,134,"HYD PSI",1,Text,-1);Label(184,135,"EST",0,Text,1);
            for(int i=0;i<2;i++){int p=Pressure(a,i);Line_(8,186,105-29*i,i==0?"PRI":"UTIL",p,null,p<2000?Amber:Green);}
            Line_(8,186,47,"ROTOR",Whole(a.main),"RPM",RotorTone(a.nr));
            Cell(410,Foot,186,122,Dim);
            Label(418,134,"FUEL FLOW",1,Text,-1);Label(592,134,"EST",0,Text,1);
            for(int i=0;i<2;i++)Line_(414,592,105-29*i,i==0?"ENG 1":"ENG 2",Whole(Mass(a,a.engines[i].flow*3600)),a.imperial?"PPH":"KG/H",Tone(a.engines[i]));
            Line_(414,592,47,"TAIL",Whole(TailRotorRpm(a.tail)),"RPM",cut?Red:RotorTone(tail));
            DriveLine(a,"ENGINE");
        }
        void Node(float x,float y,float w,float h,string name,string state,Color32 tone)
        {
            Box(x,y,w,h,tone.Equals(Green)?Fill1:tone.Equals(Red)?RedFill:AmberFill);Cell(x,y,w,h,tone,2f);
            Label(state==null?x+w*.5f:x+8,y+h*.5f-8,name,1,tone.Equals(Green)?Green:White,state==null?0:-1);
            if(state!=null)Label(x+w-4,y+h*.5f-8,state,1,tone,1);
        }
        static int Pressure(Readings a,int system)
        {
            byte own=a.levels[system==0?CockpitCondition.Structure:CockpitCondition.AftBayR];
            float speed=Math.Clamp((a.nr-.15f)/.35f,0f,1f);
            return Round(300*speed*(own>=(byte)CockpitCondition.Severity.Critical?.35f:1))*10;
        }
        // The game's fan speed is a load figure far above what blades of this length can do. The page shows the speed of the
        // drawn blades (TailSpin), which keeps the same ratio.
        internal static float TailRotorRpm(float fan)=>fan*(Airframe.TailVisualRpm/Airframe.TailRpm);

        // ---- tactical situation ----
        void Symbol(float x,float y,in Readings.Mark m,float up,bool bright)
        {
            var c=m.selected?White:bright?Green:Text;
            float turn=(m.heading-up)*Rad,s=MathF.Sin(turn),k=MathF.Cos(turn);
            switch(m.kind)
            {
                case Readings.Kind.Friend:Arc(x,y,5.5f,0,360,1.8f,Line1);break;
                case Readings.Kind.Air:Line(x+s*10,y+k*10,x-s*6+k*8,y-k*6-s*8,2.6f,c);Line(x+s*10,y+k*10,x-s*6-k*8,y-k*6+s*8,2.6f,c);break;
                case Readings.Kind.Ship:{Span<float> t=stackalloc float[]{x-11,y+4,x+11,y+4,x+6,y-6,x-6,y-6};Outline(t,2.2f,c);break;}
                case Readings.Kind.Missile:Line(x-s*7,y-k*7,x+s*7,y+k*7,3f,Red);break;
                case Readings.Kind.Base:Cell(x-8,y-8,16,16,Green,2f);Line(x-s*13,y-k*13,x+s*13,y+k*13,2.6f,Green);break;
                case Readings.Kind.Field:Cell(x-8,y-8,16,16,Line1,1.8f);break;
                case Readings.Kind.Waypoint:{Span<float> t=stackalloc float[]{x,y+9,x+9,y,x,y-9,x-9,y};Outline(t,2.2f,White);break;}
                default:{Span<float> t=stackalloc float[]{x,y+9,x+9,y-6,x-9,y-6};if(m.stale)Outline(t,2f,c);else Fill(t,c);break;}
            }
            if(m.selected)Cell(x-15,y-15,30,30,White,2f);
        }
        void Map(Readings a)
        {
            const float x=300,y=176;float r=284,scale=r/a.mapRange,h=a.heading*Rad,s=MathF.Sin(h),c=MathF.Cos(h);
            Tag('B',3,"RNG-",Touch.RangeDown);Tag('B',4,"RNG+",Touch.RangeUp);
            Arc(x,y,r*.5f,0,360,1.7f,Dim);Arc(x,y,r,-90,90,2f,Line1);
            for(int i=0;i<36;i++)
            {
                float off=(i*10-a.heading)%360;if(off<-180)off+=360;if(off>180)off-=360;
                if(!(MathF.Abs(off)<76))continue;
                Radial(x,y,off,r,r+(i%3==0?12:7),i%3==0?2.4f:1.8f,i%3==0?Green:Line1);
                if(i%3!=0)continue;
                float u=x+(r+28)*MathF.Sin(off*Rad),v=y+(r+26)*MathF.Cos(off*Rad)-8;
                if(u<16 || u>584)continue;
                if(i%9==0)Label(u,v,i==0?"N":i==9?"E":i==18?"S":"W",1,White);else Value(u,v,i,1,Text,0,2);
            }
            // Optional radar sector if a radar is installed.
            if(a.radarOn){Radial(x,y,-45,20,r,1.7f,Line1);Radial(x,y,45,20,r,1.7f,Line1);}
            for(int pass=0;pass<2;pass++)
                for(int i=0;i<a.markCount;i++)
                {
                    ref var m=ref a.marks[i];
                    bool ring=pass==0;float u=x+(m.x*c-m.z*s)*scale,v=y+(m.x*s+m.z*c)*scale;
                    if(!(u>-2000 && u<2600 && v>-2000 && v<2600))continue;
                    if(ring){if(m.weapon>0 && m.weapon*scale<900)Ring(u,v,m.weapon*scale,m.selected?White:Line1);continue;}
                    if(u<14 || u>586 || v<Foot+14 || v>Top-28)continue;
                    Symbol(u,v,m,a.heading,true);
                    if(m.name!=null && m.kind==Readings.Kind.Base && a.mapRange<=20000){int n=Math.Min(10,m.name.Length);Type(Math.Clamp(u,70f,530f),v-28,m.name.AsSpan(0,n),0,Text,0);}
                }
            // Own aircraft and its track.
            Line(x,y+14,x,y+46,1.8f,White);
            Line(x,y-16,x,y+12,3.4f,White);Line(x-13,y+3,x+13,y+3,3.4f,White);Line(x-6,y-15,x+6,y-15,3f,White);
            for(int i=0;i<a.threats;i++)
            {
                float t=(a.threat[i]-a.heading)*Rad;if(!(MathF.Abs(t)<100))continue;
                Line(x+MathF.Sin(t)*24,y+MathF.Cos(t)*24,x+MathF.Sin(t)*r*.5f,y+MathF.Cos(t)*r*.5f,3f,Red);
            }
            MfdPlot(x,300,Foot,Top);
            Box(4,Foot,166,32,Black);Cell(4,Foot,166,32,Dim);Label(12,43,"RNG",1,Text,-1);Far(a,130,41,a.mapRange,2,Green,1);Label(136,44,FarUnit(a),0,Text,-1);
            Box(446,Foot,150,52,Black);Cell(446,Foot,150,52,Dim);
            Line_(450,592,66,"HOST",a.hostiles,null,Green);Line_(450,592,43,"FRND",a.friends,null,Green);
            Box(262,Top-27,76,27,Black);Cell(262,Top-27,76,27,Green,1.8f);Value(300,Top-22,(Whole(a.heading)%360+360)%360,1,Green,0,3);
            MissionLine(a,"MAP");
        }
        // Circle that may reach far outside the page.
        void Ring(float x,float y,float r,Color32 c)
        {
            int n=Math.Clamp((int)(r*.35f),16,72);float px=x,py=y+r;
            for(int i=1;i<=n;i++)
            {
                float t=i*2*MathF.PI/n,qx=x+r*MathF.Sin(t),qy=y+r*MathF.Cos(t);
                if((i&1)==0 && MathF.Min(px,qx)>4 && MathF.Max(px,qx)<596 && MathF.Min(py,qy)>Foot && MathF.Max(py,qy)<Top)Line(px,py,qx,qy,1.6f,c);
                px=qx;py=qy;
            }
        }

        // ---- target handoff from the data link ----
        void Target(Readings a)
        {
            const float x=300,y=92,r=350;float scale=r/a.mapRange,h=a.heading*Rad,s=MathF.Sin(h),c=MathF.Cos(h);
            Tag('B',3,"RNG-",Touch.RangeDown);Tag('B',4,"RNG+",Touch.RangeUp);
            for(int i=1;i<=4;i++)Arc(x,y,r*i/4,-45,45,i==4?2.2f:1.6f,i==4?Green:Dim);
            for(int d=-45;d<=45;d+=15)Radial(x,y,d,MathF.Abs(d)==45?6:r*.25f,r,MathF.Abs(d)==45?2.2f:1.4f,MathF.Abs(d)==45?Green:Dim);
            for(int i=1;i<=4;i++){float q=r*i/4*.7071f;Far(a,x+q+12,y+q-12,a.mapRange*i/4,1,Text,-1);}
            Label(595,y+r*.7071f+12,FarUnit(a),0,Text,1);
            int seen=0;
            for(int i=0;i<a.markCount;i++)
            {
                ref var m=ref a.marks[i];
                if(m.kind!=Readings.Kind.Air && m.kind!=Readings.Kind.Ground && m.kind!=Readings.Kind.Ship)continue;
                float u=(m.x*c-m.z*s)*scale,v=(m.x*s+m.z*c)*scale;
                if(!(v>0) || MathF.Abs(u)>v || u*u+v*v>r*r)continue;
                seen++;Symbol(x+u,y+v,m,a.heading,!m.stale);
            }
            MfdPlot(x,300,Foot,Top);
            // Next target to shoot: the first of the pilot's list.
            Cell(4,Foot,268,50,Dim);Cell(328,Foot,268,50,Dim);
            if(a.targetCount>0)
            {
                var t=a.targets[0];string n=t.name??"TARGET";
                Type(12,64,n.AsSpan(0,Math.Min(n.Length,17)),1,White,-1);
                Label(12,42,"BRG",0,Text,-1);Value(56,42,(Whole(t.bearing)%360+360)%360,1,Green,-1,3);
                Label(116,42,"RNG",0,Text,-1);Far(a,160,42,t.range,1,Green,-1);Label(266,42,t.fresh?"TRACK":"OLD",0,t.fresh?Green:Amber,1);
            }
            else Label(138,54,"NO TARGET",1,Text);
            Label(336,64,a.jammed?"JAMMED":a.radarOn?"FCR ON":a.radarFitted?"FCR STBY":"DATA LINK",1,a.jammed?Amber:Green,-1);
            Item(336,42,"SEEN",seen,null,Green);Item(476,42,"TGT",a.targetTotal,null,Green);
            Value(300,y+r+14,(Whole(a.heading)%360+360)%360,1,Green,0,3);
            MissionLine(a,"TARGET");
        }

        // ---- weapons ----
        void Weapons(Readings a)
        {
            Tag('B',3,"WPN-",Touch.WeaponPrev);Tag('B',4,"WPN+",Touch.WeaponNext);Tag('B',5,"CM",Touch.Counter);
            Planform(300,322,Whole_);MfdPlot(300,102,176,465);
            int count=a.rounds?.Length ?? 0,middle=count/2,gun=count>0?a.rounds[middle]:-1,beside=Math.Max(1,Math.Max(middle,count-1-middle));
            bool lit=count>0 && (a.selected>>middle&1)!=0;
            Box(238,464,124,64,Black);Cell(238,464,124,64,gun==-2?Red:lit?Green:Dim,lit?2.6f:1.7f);
            Label(246,504,"20 MM",1,lit?Green:Text,-1);if(gun>=0)Value(354,471,gun,2,gun==0?Amber:Green,1);else Label(354,473,gun==-2?"LOST":"---",1,gun==-2?Red:Text,1);
            float w=(246-4*(beside-1))/beside;const float y=236,h=184;
            for(int i=0;i<count;i++)
            {
                if(i==middle)continue;
                float x=i<middle?4+(beside-middle+i)*(w+4):350+(i-middle-1)*(w+4);
                int n=a.rounds[i];bool on=(a.selected>>i&1)!=0;
                Cell(x,y,w,h,n==-2?Red:on?Green:Dim,on?2.8f:1.7f);
                string name=n==-2?"LOST":n<0?"EMPTY":a.stores!=null && i<a.stores.Length && !string.IsNullOrEmpty(a.stores[i])?a.stores[i]:"STORE";
                var ink=n==-2?Red:on?White:Text;
                if(name.Length*12-4>w && name.IndexOfAny(Breaks)<0)name=Shorter(name,(int)((w+4)/12));
                // Two short lines when the column is narrow.
                int room=Math.Max(3,(int)((w-4)/12)),cut=Math.Min(name.Length,room);
                if(name.Length>room)for(int k=room-1;k>1;k--)if(name[k]=='-' || name[k]==' '){cut=k+1;break;}
                Type(x+w*.5f,y+h-22,name.AsSpan(0,cut),0,ink,0);
                if(cut<name.Length)Type(x+w*.5f,y+h-41,name.AsSpan(cut,Math.Min(room,name.Length-cut)),0,ink,0);
                if(n<0){Line(x+w*.5f-20,y+84,x+w*.5f+20,y+84,2.4f,n==-2?Red:Line1);continue;}
                Rounds(x+w*.5f,y+88,n,on?Green:Text);
                Value(x+w*.5f,y+8,n,3,n==0?Amber:Green);
            }
            // Countermeasures and the selected weapon.
            Cell(4,Foot,268,186,Dim);Label(12,198,"COUNTERMEASURE",1,Text,-1);
            for(int i=0;i<a.counterCount;i++)
            {
                var k=a.counters[i];string n=k.name??"CM";float v=168-32*i;
                if(k.active)Cell(9,v-7,258,28,Green,1.9f);
                Type(16,v,n.AsSpan(0,Math.Min(n.Length,12)),1,k.active?Green:Text,-1);Value(258,v,k.left,1,k.left>0?Green:Amber,1);
            }
            if(a.counterCount==0)Label(16,168,"NONE",1,Text,-1);
            Cell(328,Foot,268,186,Dim);Label(336,198,"SELECTED",1,Text,-1);
            string name_=a.weapon??"NONE";
            Type(336,168,name_.AsSpan(0,Math.Min(name_.Length,17)),1,White,-1);
            Line_(332,592,136,"ROUNDS",a.weaponLeft,null,a.weaponLeft>0?Green:Amber);
            Line_(332,592,107,"MAX RANGE",a.weaponRange>0?Whole(a.weaponRange/(a.imperial?185.2f:100)):int.MinValue,FarUnit(a),Green,1,1);
            if(a.targetCount>0)
            {
                float t=a.targets[0].range;bool inside=a.weaponRange>0 && t<=a.weaponRange;
                Line_(332,592,78,"TARGET",Whole(t/(a.imperial?185.2f:100)),FarUnit(a),Green,1,1);
                Label(462,48,inside?"IN RANGE":"OUT OF RANGE",1,inside?White:Text);
            }
            else Label(462,60,"NO TARGET",1,Text);
            MissionLine(a,"WEAPON");
        }
        static readonly byte[] Whole_=new byte[10];
        static readonly char[] Breaks={'-',' '};
        // Leaves out vowels from the end, as stencilled store names do.
        static string Shorter(string name,int room)
        {
            for(int i=name.Length-2;i>0 && name.Length>room;i--)if("AEIOU".IndexOf(name[i])>=0)name=name.Remove(i,1);
            return name;
        }
        // One small missile for each round, four to a row. Rockets and larger loads become a grid of tubes.
        void Rounds(float x,float y,int n,Color32 c)
        {
            if(n<=8)
            {
                for(int i=0;i<n;i++)
                {
                    float u=x+(i%4-1.5f)*18,v=y+16-(i/4)*34+(n<=4?-16:0);
                    Box(u-2.6f,v-11,5.2f,20,c);Span<float> t=stackalloc float[]{u-2.6f,v+9,u+2.6f,v+9,u,v+15};Fill(t,c);Line(u-5,v-10,u+5,v-10,2.4f,c);
                }
                return;
            }
            int shown=Math.Min(n,20);
            for(int i=0;i<shown;i++)Disc(x+(i%5-2)*15,y+22-(i/5)*15,5f,c);
        }

        // ---- aircraft ----
        static readonly string[] States={"NORM","DMG","CRIT","OFF","OUT","LOST"};
        void Row(float x,float w,float y,string name,byte level,string word=null)
        {
            var tone=level==0?Green:level==1?Amber:Red;
            Box(x,y-7,w,1.4f,Dim);Label(x+6,y,name,1,level==0?Text:White,-1);
            Label(x+w-6,y,word??States[Math.Min((int)level,5)],1,tone,1);
        }
        void Systems(Readings a)
        {
            Planform(104,388,a.zones);MfdPlot(104,100,250,528);Cell(4,250,200,278,Dim);
            // Each readout belongs to its native tank owner.
            var tint=a.fuel<.1f?Red:a.fuel<.2f?Amber:Fuel;
            Cell(210,410,386,118,a.fuel<.2f?tint:Dim);
            Label(220,504,"FUEL",1,Text,-1);Value(420,501,Whole(Mass(a,a.fuelKg)),2,a.fuel<.2f?tint:Green,1);Label(430,503,MassUnit(a),1,Text,-1);
            if(a.leak)Label(588,503,"LEAK",1,Red,1);
            else if(a.endurance>0 && a.endurance<600){Value(550,503,Whole(a.endurance),1,Green,1);Label(588,503,"MIN",0,Text,1);}
            for(int i=0;i<3;i++)
            {
                float x=220+124*i,w=116; bool lost=!(a.capacity[i]>0);
                var edge=lost || a.leaking[i]?Red:Line1;
                float fraction=lost?0:Math.Clamp(a.cells[i]/a.capacity[i],0f,1f);
                Cell(x,418,w,74,edge);float fill=68*fraction;Box(x+3,421,w-6,fill,Mix(Black,tint,90));
                if(fill>2)Box(x+3,421+fill-2,w-6,2.4f,tint);
                Label(x+58,465,i==0?"LEFT":i==1?"MAIN":"RIGHT",1,White);
                if(a.leaking[i])Label(x+58,431,"LEAK",1,Red);
                else Value(x+58,431,lost?int.MinValue:Whole(Mass(a,a.cells[i])),2,lost?Red:White);
            }
            Cell(210,250,386,154,Dim);
            const float L=214,W=186,R=404;
            byte Lv(int g)=>a.levels[g];
            byte Eng(int i)=>a.engines[i].gone?(byte)5:a.engines[i].failed?(byte)4:a.engines[i].damaged?(byte)1:(byte)0;
            Row(L,W,378,"ENG 1",Eng(0));Row(R,W+4,378,"ENG 2",Eng(1));
            Row(L,W,349,"ROTOR",Lv(CockpitCondition.MainRotor));Row(R,W+4,349,"TAIL R",Lv(CockpitCondition.TailRotor));
            Row(L,W,320,"BAY L",Lv(CockpitCondition.AvionicsL));Row(R,W+4,320,"BAY R",Lv(CockpitCondition.AvionicsR));
            Row(L,W,291,"BOOM",Lv(CockpitCondition.TailBoom));Row(R,W+4,291,"HULL",Lv(CockpitCondition.Structure));
            Row(L,W,262,"GUN",Lv(CockpitCondition.Gun));Row(R,W+4,262,"SENSOR",Lv(CockpitCondition.Sensors));
            Cell(4,Foot,592,208,Dim);Label(12,220,"FAULTS",1,Text,-1);
            if(a.faultCount==0)Label(300,130,"NO FAULTS",2,Green);
            for(int i=0;i<a.faultCount && i<a.faults.Length;i++)
            {
                float x=i%2==0?12:306,y=184-(i/2)*42;var tone=a.severe[i]?Red:Amber;
                Box(x,y-9,282,34,a.severe[i]?RedFill:AmberFill);Cell(x,y-9,282,34,tone);Label(x+12,y,a.faults[i]??"FAULT",1,White,-1);
            }
            DriveLine(a,"AIRCRAFT");
        }

        // ---- data link ----
        void Comm(Readings a)
        {
            Cell(4,Foot,592,Top-Foot,Dim);
            Label(14,504,"AIRBASE",1,Text,-1);Label(420,504,"BRG",1,Text,1);Label(580,504,FarUnit(a),1,Text,1);
            int row=0;
            for(int i=0;i<a.markCount && row<8;i++)
            {
                ref var m=ref a.marks[i];if(m.kind!=Readings.Kind.Base)continue;
                float y=468-34*row++;Box(8,y+25,584,1.4f,Dim);
                string n=m.name??"BASE";Type(14,y,n.AsSpan(0,Math.Min(n.Length,20)),1,Green,-1);
                Value(420,y,(Whole(MathF.Atan2(m.x,m.z)/Rad)%360+360)%360,1,Green,1,3);Far(a,580,y,MathF.Sqrt(m.x*m.x+m.z*m.z),1,Green,1);
            }
            if(row==0)Label(300,420,"NO AIRBASE ON LINK",1,Text);
            Line_(8,292,166,"FRIENDS",a.friends,null,Green);Line_(308,592,166,"HOSTILES",a.hostiles,null,Green);
            Line_(8,292,132,"TARGETS",a.targetTotal,null,Green);Line_(308,592,132,"MISSILES",a.missiles,null,a.missiles>0?Red:Green);
            Label(14,98,"HOLD R CTRL    6 STANDBY    7 HOVER",1,Text,-1);Label(14,70,"AIM AT A KEY, MIDDLE MOUSE PRESSES IT",1,Text,-1);Label(14,44,"1 2 LEFT  4 5 RIGHT  3 LIGHT  0 RESET",1,Text,-1);
            MissionLine(a,"LINK");
        }

        // ---- sensor picture ----
        // The live picture keeps its own shape inside the room of the page.
        internal static void VideoRect(int width,int height,out float x,out float y,out float w,out float h)
        {
            const float room=580,span=Top-Foot-12;
            float aspect=Math.Max(1,width)/(float)Math.Max(1,height)*CabinDims.GlassHeight/CabinDims.Glass;
            w=MathF.Min(room,span*aspect);h=w/aspect;
            x=(Side-w)*.5f;y=Foot+6+(span-h)*.5f;
        }
        void Camera(Readings a)
        {
            if(a.camW<1 || a.camH<1)
            {
                Cell(10,Foot+6,580,Top-Foot-12,Dim);Label(300,300,"NO SENSOR PICTURE",1,Text);Label(300,270,"SELECT A TARGET",1,Text);
            }
            else
            {
                VideoRect(a.camW,a.camH,out float x,out float y,out float w,out float h);
                Cell(x-4,y-4,w+8,h+8,Dim);
                for(int i=0;i<4;i++)
                {
                    float u=(i&1)==0?x-3:x+w+3,v=i<2?y-3:y+h+3,du=(i&1)==0?18:-18,dv=i<2?18:-18;
                    Line(u,v,u+du,v,2.4f,Green);Line(u,v,u,v+dv,2.4f,Green);
                }
            }
            // Keep warnings above the picture. Only report tracks known to the
            // local headquarters. The native camera owns image geometry and zoom.
            if(a.landing || a.camW<1 || a.targetCount==0 || a.targetTotal>1)
            {
                MissionLine(a,a.landing?"LANDING":"TSS");
                return;
            }
            if(Status(a,"TSS"))return;
            var track=a.targets[0];
            string key=track.name??"CONTACT";
            Type(97,543,key.AsSpan(0,Math.Min(key.Length,13)),1,White,-1);
            var tint=track.fresh?Green:Amber;
            Item(304,543,"BRG",(Whole(track.bearing)%360+360)%360,null,tint,3);
            Far(a,454,543,track.range,1,tint,-1);Label(520,543,FarUnit(a),0,Text,-1);
            if(!track.fresh)Label(592,543,"OLD",0,Amber,1);
        }
    }
}
