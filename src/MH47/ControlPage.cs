using System;
using UnityEngine;

namespace MH47
{
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Touch keys. Every key maps to one native action of the player's own aircraft; plates without a key only tell a state.</summary>
        internal void Control(Readings r)
        {
            Clear(Ink);
            const int W=170,H=104;
            int X(int c)=>5+c*174;
            int Y(int row)=>586-row*110;
            Key(X(0),Y(0),W,H,"WEAPONS",r.armed?"ARMED":"SAFE",r.armed?1:0,Touch.Arm);
            Key(X(1),Y(0),W,H,"LIGHTS",r.navLights?"ON":"OFF",r.navLights?1:0,Touch.NavLights);
            Key(X(2),Y(0),W,H,"RADAR",r.radarFitted?r.radar?"ON":"OFF":"NONE",r.radarFitted?r.radar?1:0:-1,Touch.Radar);

            Key(X(0),Y(1),W,H,"HOVER HOLD",r.holdFitted?r.hold?"ON":"OFF":"NONE",r.holdFitted?r.hold?1:0:-1,Touch.Hold);
            Told(X(1),Y(1),W,H,"RAMP",RampText(r.ramp),RampTone(r.ramp));
            Told(X(2),Y(1),W,H,"HOOK",r.hook==3?"LOAD":r.hook==2?"DOWN":r.hook==1?"UP":"NONE",r.hook==0?Dim:r.hook>1?White:Green);

            // Weapon with a key on each side.
            Key(X(0),Y(2),64,H,"<",null,r.stationCount>1?0:-1,Touch.WeaponPrev);Key(459,Y(2),64,H,">",null,r.stationCount>1?0:-1,Touch.WeaponNext);
            Selected(r,out string name,out int left,out _);
            Plate(75,Y(2),378,H,Card,Rim);
            Label(87,Y(2)+72,"WEAPON",1,Text,-1);ValueFit(441,Y(2)+67,left,3,left>0?Green:Dim,150,1);
            Fit(264,Y(2)+20,name??"NONE",2,Green,354,0);

            Key(X(0),Y(3),344,H,r.counter,null,0,Touch.Counter);
            Label(X(0)+12,Y(3)+72,"COUNTERMEASURE",1,Hot(Touch.Counter)?Ink:Text,-1);
            ValueFit(X(0)+332,Y(3)+10,r.counterLeft,2,Hot(Touch.Counter)?Ink:r.counterLeft>0?Green:Fire,90,1);
            Key(X(2),Y(3),W,H,"PAGES","RESET",0,Touch.Reset);

            const int y4=82,h4=168-6;
            Key(X(0),y4,78,h4-60,"-",null,r.dimmer>0?0:-1,Touch.Dimmer);Key(X(0)+84,y4,80,h4-60,"+",null,r.dimmer<4?0:-1,Touch.Brighter);
            Label(X(0),y4+h4-52,"BRT",1,Text,-1);
            for(int i=0;i<5;i++)Box(X(0)+62+i*22,y4+h4-52,16,8+i*5,i<=r.dimmer?White:Well);
            bool armed=r.ignitionArmed>0;
            Key(X(1),y4,344,h4,armed?"PRESS TO CONFIRM":"BOTH ENGINES",armed?r.ignition?"SHUT DOWN":"START":r.ignition?"RUN":"OFF",armed?2:r.ignition?1:0,Touch.Ignition);
            if(armed)Meter(X(1)+20,y4+68,304,8,r.ignitionArmed/3,Amber);
            Head("CTRL",r);
            Tabs(9);
        }
        bool Hot(Touch t)=>hover==t;
        /// <summary>State without a key: the crew or the weapon trigger moves it.</summary>
        void Told(int x,int y,int w,int h,string name,string state,Color32 tone)
        {
            Frame(x,y,w,h,2,Rim);
            Fit(x+w/2,y+h-32,name,1,Text,w-12,0);Label(x+w/2,y+20,state,2,tone);
        }
        static void Selected(Readings r,out string name,out int left,out int full)
        {
            name=null;left=full=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active){name=r.stations[i].name;left=r.stations[i].left;full=r.stations[i].full;}
        }

        /// <summary>Status strip over the page of an upright display. The outboard ones carry warnings, weapon and countermeasures, the others
        /// the state of the machine.</summary>
        internal void Strip(Readings r,bool machine)
        {
            Clear(Ink);
            Box(0,0,Width,2,Edge);
            void Rule(int x)=>Box(x,8,2,64,Rim);
            if(hint!=null){Frame(8,12,Width-16,58,2,White);Fit(Width/2,26,hint,3,White,Width-40,0);return;}
            if(machine)
            {
                var a=RotorTone(r,r.rotors[0]);var b=RotorTone(r,r.rotors[1]);
                float turn=r.rotors[0].gone?r.rotors[1].speed:r.rotors[1].gone?r.rotors[0].speed:MathF.Min(r.rotors[0].speed,r.rotors[1].speed);
                Label(10,48,"NR",1,Text,-1);ValueFit(122,18,Round(turn*100),3,a.r>200?a:b,80,1);Rule(130);
                Label(140,48,"TQ",1,Text,-1);
                Meter(140,28,46,12,r.engines[0].torque/1.4f,Health(r.engines[0]));Meter(140,12,46,12,r.engines[1].torque/1.4f,Health(r.engines[1]));
                ValueFit(262,18,Round(r.torque*100),3,TorqueTone(r.torque),70,1);Rule(270);
                var fuel=FuelTone(r.fuel);
                Label(280,48,r.imperial?"KLB":"FUEL",1,Text,-1);Meter(280,14,40,20,r.fuel,fuel);ValueFit(404,18,Round(Load(r,r.fuelKg)*10),3,fuel,76,1,2,1);Rule(412);
                Label(420,46,"RAMP",0,Text,-1);Label(522,46,RampText(r.ramp),0,RampTone(r.ramp),1);
                Label(420,16,"HOOK",0,Text,-1);Label(522,16,r.hook==3?"LOAD":r.hook==2?"DOWN":r.hook==1?"UP":"---",0,r.hook>1?White:Dim,1);
                return;
            }
            const int mw=292;
            bool engine=r.engines[0].gone||r.engines[1].gone||r.engines[0].failed||r.engines[1].failed;
            if(r.alert!=null){Box(6,38,mw,38,r.alertLevel>1?Fire:Amber);Fit(6+mw/2,44,r.alert,2,Ink,mw-12,0);}
            else{Frame(6,38,mw,38,2,Rim);Label(6+mw/2,46,"NO CAUTIONS",1,Dim);}
            Lamp(6,"ENG",engine,Fire);Lamp(104,"LOW",(r.cautions&Readings.LowAltitude)!=0,Amber);Lamp(202,"G LIM",(r.cautions&Readings.LoadLimit)!=0,Amber);
            Rule(306);
            Selected(r,out string name,out int left,out _);
            Fit(316,46,name??"NO WEAPON",1,name==null?Dim:r.armed?White:Green,142);ValueFit(520,44,left,2,left>0?Green:Dim,56,1);
            Fit(316,12,r.counter,1,Green,142);ValueFit(520,10,r.counterLeft,2,r.counterLeft>0?Green:Fire,56,1);
        }
        void Lamp(int x,string text,bool on,Color32 c)
        {
            if(on)Box(x,6,96,28,c);else Frame(x,6,96,28,2,Rim);
            Label(x+48,9,text,1,on?Ink:Dim);
        }

        /// <summary>Left control unit on the console: fuel in every tank, flow, time and range left.</summary>
        internal void ConsoleFuel(Readings r)
        {
            Clear(Ink);
            Head(hint??"FUEL",r);
            var tone=FuelTone(r.fuel);
            ValueFit(200,304,Round(Load(r,r.fuelKg)*100),6,tone,190,1,3,2);Label(210,304,r.imperial?"KLB":"T",2,Text,-1);
            Label(400,306,"%",2,Text,-1);ValueFit(518,304,Round(r.fuel*100),5,tone,96,1);
            Meter(10,284,508,10,r.fuel,tone);
            for(int i=0;i<r.tankCount;i++)
            {
                ref var t=ref r.tanks[i];
                int at=TankPlace(t.name);
                if(at<0)continue;
                int x=10+at*129;
                float level=t.capacity>0?t.level/t.capacity:0;
                var c=t.gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;
                Box(x+2,158,117,Round(88*Clamp(level,0,1)),Mix(c,Ink,150));Frame(x,156,121,92,2,c);
                Label(x+60,254,TankNames_[at],0,Text);
                if(t.gone)Label(x+60,190,"LEAK",1,Fire);else ValueFit(x+60,188,Round(level*100),3,White,100);
            }
            void Line(int y,string label,int number,string unit,Color32 c)
            {
                Label(10,y,label,2,Text,-1);Label(518,y,unit,2,Text,1);ValueFit(400,y-3,number,3,c,170,1);
            }
            Line(112,"FLOW",Hourly(r,r.flow),r.imperial?"LB/H":"KG/H",Green);
            Line(68,"TIME",r.endurance>0&&r.endurance<5999?Round(r.endurance):int.MinValue,"MIN",r.endurance>0&&r.endurance<15?Amber:Green);
            Line(24,"RANGE",r.endurance>0&&r.endurance<5999&&r.ground>10?Round(Range(r,r.endurance*60*r.ground)):int.MinValue,RangeUnit(r),Green);
        }
        /// <summary>Right control unit on the console: selected weapon, countermeasure, hooks, weights.</summary>
        internal void ConsoleStores(Readings r)
        {
            Clear(Ink);
            Head(hint??"STORES",r);
            Selected(r,out string name,out int left,out int full);
            void Block(int y,string label,string text,int number,Color32 c)
            {
                Frame(6,y,516,84,2,Rim);
                Label(18,y+52,label,1,Text,-1);Fit(18,y+12,text,3,c,372);
                if(number!=int.MinValue)ValueFit(510,y+20,number,5,c,110,1);
            }
            Block(268,r.armed?"WEAPON ARMED":"WEAPON SAFE",name??"NO WEAPON",full>0?left:int.MinValue,full==0||left==0?Dim:Green);
            Block(180,"COUNTERMEASURE",r.counter,r.counterLeft,r.counterLeft>0?Green:Fire);
            Block(92,r.hook==3?r.imperial?"HOOK LB":"HOOK KG":"HOOK",r.hook==3?"LOADED":r.hook==2?"DOWN":r.hook==1?"UP":"NOT FITTED",r.hook==3?Round(r.imperial?r.hookLoad*2.2046f:r.hookLoad):int.MinValue,r.hook==0?Dim:Green);
            Label(18,54,r.imperial?"GROSS KLB":"GROSS T",1,Text,-1);ValueFit(300,48,Round(Load(r,r.mass)*10),3,r.mass>r.massMax?Fire:Green,110,1,2,1);
            Label(330,54,"CG CM",1,Text,-1);ValueFit(510,48,Round(r.cg),3,r.cg<r.cgAft||r.cg>r.cgFore?Amber:Green,90,1,1,0,true);
            Label(18,14,"RAMP",1,Text,-1);Label(180,14,RampText(r.ramp),1,RampTone(r.ramp),-1);
        }

        // ---- the four small instruments beside the middle display ----
        /// <summary>Standby flight display: attitude, speed, height, heading, on its own.</summary>
        internal void Standby(Readings r)
        {
            Clear(Ink);
            const int c=192,y0=184;const float k=5f;
            Horizon(r,c,y0,k,88,104,0);
            for(int j=-9;j<=9;j++)
            {
                if(j==0)continue;
                float rise=(j*10-r.pitch)*k;
                if(!(MathF.Abs(rise)<78))continue;
                float x=c+r.sine*rise,y=y0+r.cosine*rise;
                Stroke(x-26*r.cosine,y+26*r.sine,x+26*r.cosine,y-26*r.sine,2.4f,White);
            }
            Frame(c-90,y0-106,180,212,2,Edge);
            float bank=MathF.Atan2(-r.sine,r.cosine)/Rad;
            if(MathF.Abs(bank)<60)Arrow(c+96*MathF.Sin(-bank*Rad),y0+96*MathF.Cos(-bank*Rad),-bank,9,14,White);
            for(int pass=0;pass<2;pass++)
            {
                float w=pass==0?9:5;var tone=pass==0?Ink:White;
                Stroke(c-64,y0,c-26,y0,w,tone);Stroke(c+26,y0,c+64,y0,w,tone);Stroke(c-26,y0,c-26,y0-10,w,tone);Stroke(c+26,y0,c+26,y0-10,w,tone);
                Box(c-(pass==0?4:2),y0-(pass==0?4:2),pass==0?9:5,pass==0?9:5,tone);
            }
            ValueFit(94,y0-14,Math.Max(0,Round(Speed(r,r.speed))),3,Green,88,1);Label(50,y0-46,r.imperial?"KT":"KM/H",1,Text);
            ValueFit(380,y0-14,Round(Height_(r,r.msl)),3,Green,88,1);Label(336,y0-46,HeightUnit(r),1,Text);
            Plate(c-56,316,112,52,Card,White);Value(c,326,Round(r.heading)%360,3,Green,0,3,0,false,true);
            Label(10,22,"V/S",1,Text,-1);ValueFit(180,20,Climb(r),2,Green,104,1,1+ClimbPlaces(r),ClimbPlaces(r),true);
            Label(204,22,"G",1,Text,-1);ValueFit(376,20,Round(r.g*10),2,r.g>r.loadLimit?Fire:Green,100,1,2,1);
        }

        /// <summary>Threat warning: missiles on the way to this aircraft, and what the data link knows of hostile radars and aircraft around it. Nose up.</summary>
        internal void Threat(Readings r)
        {
            Clear(Ink);
            const int c=192;const float R=168,far=40000;               // metres at the rim
            Arc(c,c,R,0,360,2.6f,Edge);Arc(c,c,R*.5f,0,360,1.6f,Rim);
            for(int a=0;a<360;a+=30)Radial(c,c,a,R-(a%90==0?18:9),R,a%90==0?4:2.4f,Text);
            Stroke(c-10,c,c+10,c,3,Text);Stroke(c,c-10,c,c+10,3,Text);
            float sn=MathF.Sin(r.heading*Rad),cs=MathF.Cos(r.heading*Rad);
            bool near_=false;
            for(int i=0;i<r.markCount;i++)
            {
                ref var m=ref r.marks[i];
                bool air=m.kind==Readings.Kind.Air,ground=(m.kind==Readings.Kind.Ground||m.kind==Readings.Kind.Ship) && (m.radar>0||m.weapon>0);
                if(!air && !ground)continue;
                float d=MathF.Sqrt(m.x*m.x+m.z*m.z);
                if(!(d<far))continue;
                float x=c+(m.x*cs-m.z*sn)/far*R,y=c+(m.x*sn+m.z*cs)/far*R;
                bool near=ground && d<m.weapon;                       // inside its reach
                near_|=near;
                var tone=near?Fire:m.stale?Edge:Green;
                if(air)Arrow(x,y+13,0,12,24,tone);else{Point(x-10,y-10);Point(x+10,y-10);Point(x+10,y+10);Point(x-10,y+10);Fill(tone);}
                if(near)Arc(x,y,18,0,360,3,Fire);
            }
            for(int i=0;i<r.threats;i++)
            {
                float a=r.threat[i]-r.heading,at=Clamp(r.threatRange[i]/20000f,.12f,.9f)*R;
                Radial(c,c,a,at,R,7,Fire);Disc(c+at*MathF.Sin(a*Rad),c+at*MathF.Cos(a*Rad),10,Fire);
            }
            if(r.missiles>0){Box(c-66,16,132,46,Ink);Label(c,22,"MISSILE",1,Fire);}
            else{Label(6,352,r.imperial?"22":"40",1,Text,-1);Label(378,352,RangeUnit(r),1,Text,1);Label(6,8,"RWR",1,Text,-1);Label(378,8,near_?"RADAR":"CLEAR",1,near_?Fire:Green,1);}
        }

        /// <summary>Rotor tachometer with both pointers, torque of the gearboxes as a figure.</summary>
        internal void Rotor(Readings r)
        {
            Clear(Ink);
            const int c=192;const float R=150;
            float Angle(float v)=>-140+280*Clamp(v/1.2f,0,1);
            Arc(c,c+4,R,-140,Angle(RotorLow),6,Edge);Arc(c,c+4,R,Angle(RotorLow),Angle(RotorHigh),16,Green);Arc(c,c+4,R,Angle(RotorHigh),140,16,Fire);
            for(int i=0;i<=12;i++)
            {
                float a=Angle(i*.1f);
                Radial(c,c+4,a,R-(i%2==0?26:18),R-8,i%2==0?4:2.4f,Text);
                if(i%2==0)Value(c+Round((R-56)*MathF.Sin(a*Rad)),c+4+Round((R-56)*MathF.Cos(a*Rad))-12,i*10,1,Text);
            }
            bool bad=false;float turn=9;
            for(int i=1;i>=0;i--)
            {
                ref var o=ref r.rotors[i];
                if(o.gone){bad=true;continue;}
                bad|=RotorTone(r,o).r>200;turn=MathF.Min(turn,o.speed);
                float a=Angle(o.speed);Arrow(c+(R-8)*MathF.Sin(a*Rad),c+4+(R-8)*MathF.Cos(a*Rad),a,i==0?9:15,i==0?30:22,i==0?White:Text);
            }
            Box(c-62,c-36,124,62,Ink);ValueFit(c,c-30,turn>8?0:Round(turn*100),6,bad?Fire:Green,120);
            Label(c,c-66,"NR %",1,Text);
            Label(c-58,24,"TQ",2,Text,-1);ValueFit(c+66,18,Round(r.torque*100),4,TorqueTone(r.torque),92,1);
        }

        /// <summary>Radar altimeter. The scale is wide near the ground: half of the turn up to 50 m, or 150 ft.</summary>
        internal void Altimeter(Readings r)
        {
            Clear(Ink);
            const int c=192;const float R=158;
            float h=Height_(r,r.agl),half=r.imperial?150:50,top=r.imperial?1500:500;
            float Angle(float v)=>v<=half?-140+140*Clamp(v/half,0,1):140*Clamp((v-half)/(top-half),0,1);
            Arc(c,c+4,R,-140,140,3,Edge);
            for(int i=0;i<=5;i++)
            {
                float a=Angle(half*i/5),b=Angle(top*i/5);
                Radial(c,c+4,a,R-22,R,4,Text);
                if(i<5)Radial(c,c+4,Angle(half*(i+.5f)/5),R-12,R,2.4f,Text);
                Value(c+Round((R-46)*MathF.Sin(a*Rad)),c+4+Round((R-46)*MathF.Cos(a*Rad))-12,Round(half*i/5),1,Text);
                if(i<1)continue;
                Radial(c,c+4,b,R-22,R,4,Text);
                if(i>=3 && i%2==1)Value(c+Round((R-50)*MathF.Sin(b*Rad)),c+4+Round((R-50)*MathF.Cos(b*Rad))-12,Round(top*i/5),1,Text);
            }
            bool low=r.agl<10,off=r.agl>1500;
            if(!off)
            {
                float a=Angle(h);
                Radial(c,c+4,a,0,R-20,7,low?Amber:White);Arrow(c+(R-2)*MathF.Sin(a*Rad),c+4+(R-2)*MathF.Cos(a*Rad),a,11,26,low?Amber:White);
            }
            Box(c-76,c-38,152,64,Ink);Frame(c-76,c-38,152,64,2,low?Amber:Rim);
            if(off)Label(c,c-28,"---",5,Dim);else ValueFit(c,c-30,Round(h),6,low?Amber:Green,140);
            Label(c,58,"RALT",1,Text);Label(c,26,HeightUnit(r),1,Text);
        }
    }
}
