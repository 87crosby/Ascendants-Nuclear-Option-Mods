using System;
using UnityEngine;

namespace MV75
{
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Touch keys. Every key maps to one native action of the player's own aircraft.</summary>
        internal void Control(Readings r)
        {
            Clear(Ink);
            const int W=170,H=104;
            int X(int c)=>5+c*174;
            int Y(int row)=>586-row*110;
            Key(X(0),Y(0),W,H,"GEAR",r.gear,r.gear=="DOWN"?1:r.gear=="UP"?0:2,Touch.Gear);
            for(int i=0;i<3;i++)
            {
                int x=X(0)+W/2+(i-1)*24,y=Y(0)+59;
                var c=Hot(Touch.Gear)?Ink:r.gear=="DOWN"?Green:r.gear=="UP"?Dim:White;
                if(r.gear=="DOWN")Disc(x,y,6,c);else Arc(x,y,5,0,360,2,c);
            }
            Key(X(1),Y(0),W,H,"LIGHTS",r.navLights?"ON":"OFF",r.navLights?1:0,Touch.NavLights);
            Key(X(2),Y(0),W,H,"RADAR",r.radarFitted?r.radar?"ON":"OFF":"NONE",r.radarFitted?r.radar?1:0:-1,Touch.Radar);

            Schedule(X(0),Y(1),W,H,"FLAPERON",r.flaps);
            Key(X(1),Y(1),W,H,"HOVER HOLD",r.holdFitted?r.hold?"ON":"OFF":"NONE",r.holdFitted?r.hold?1:0:-1,Touch.Hold);
            Key(X(2),Y(1),W,H,"AUTO TILT",r.autoTilt?"ON":"OFF",r.autoTilt?1:0,Touch.Assist);

            // Weapon with a key on each side.
            Key(X(0),Y(2),64,H,"<",null,r.stationCount>1?0:-1,Touch.WeaponPrev);Key(459,Y(2),64,H,">",null,r.stationCount>1?0:-1,Touch.WeaponNext);
            string name="NONE";int left=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active){name=r.stations[i].name;left=r.stations[i].left;}
            Plate(75,Y(2),378,H,Card,Rim);
            Label(87,Y(2)+72,"WEAPON",1,Text,-1);ValueFit(441,Y(2)+67,left,3,left>0?Green:Dim,150,1);
            Fit(264,Y(2)+20,name,2,Green,354,0);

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
        /// <summary>Surface that the flight control system moves by itself with the speed. No key: the game has none.</summary>
        void Schedule(int x,int y,int w,int h,string name,float v)
        {
            Plate(x,y,w,h,Card,Rim);
            Fit(x+w/2,y+h-32,name,1,Text,w-12,0);
            Label(x+12,y+30,"AUTO",1,Green,-1);
            Label(x+w-10,y+30,"%",1,Text,1);ValueFit(x+w-14-Measure("%".AsSpan(),1),y+28,Round(v*100),2,Green,60,1);
            Meter(x+12,y+12,w-24,8,v,Green);
        }

        /// <summary>Status strip over the two pages of a wide display. The outboard ones carry warnings, weapon and clock, the inboard ones
        /// the state of the machine.</summary>
        internal void Strip(Readings r,bool inboard)
        {
            Clear(Ink);
            Box(0,0,Width,2,Edge);
            void Rule(int x)=>Box(x,8,2,88,Rim);
            if(inboard && hint!=null){Frame(8,20,Width-16,64,2,White);Fit(Width/2,36,hint,3,White,Width-40,0);return;}
            if(inboard)
            {
                // Both engines and both rotors as pairs of bars, left over right.
                void Pair(int x,string name,float a,float b,Color32 ta,Color32 tb,float full)
                {
                    Label(x,70,name,1,Text,-1);
                    Meter(x,40,112,18,a/full,ta);Meter(x,16,112,18,b/full,tb);
                    ValueFit(x+192,24,Round((a+b)*50),3,ta.r>200&&ta.g<200?ta:tb,74,1);
                }
                Color32 Rotor(in Readings.Rotor o)=>o.gone||o.blades<.7f||!r.cold && r.agl>1 && o.speed<r.governed*.9f?Fire:Green;
                Pair(12,"NR",r.rotors[0].speed,r.rotors[1].speed,Rotor(r.rotors[0]),Rotor(r.rotors[1]),1.25f);Rule(212);
                Pair(224,"PWR",r.engines[0].share,r.engines[1].share,Health(r.engines[0]),Health(r.engines[1]),1.25f);Rule(424);
                var fuel=FuelTone(r.fuel);
                Label(436,70,"FUEL",1,Text,-1);Label(624,70,r.imperial?"KLB":"T",1,Text,1);
                Meter(436,28,82,18,r.fuel,fuel);ValueFit(624,22,Round(Load(r,r.fuelKg)*10),3,fuel,98,1,2,1);Rule(636);
                Label(648,70,"PYLON",1,Text,-1);ValueFit(760,20,Round(r.pylon),4,Green,108,1,1,0,false,true);Rule(772);
                Label(784,70,"GEAR",1,Text,-1);
                var gear=r.gear=="DOWN"?Green:r.gear=="UP"?Dim:White;
                Label(784,24,r.gear,1,gear,-1);
                for(int i=0;i<3;i++)
                {
                    int x=866+i*24,y=i==1?26:46;                       // the wheel in the middle is the one at the tail
                    if(r.gear=="DOWN")Disc(x,y,8,gear);else Arc(x,y,7,0,360,2.2f,gear);
                }
                Rule(932);
                Label(944,70,"DOORS",1,Text,-1);
                for(int side=0;side<2;side++){Label(944+side*56,42,side==0?"L":"R",0,Text,-1);Label(944+side*56,16,Door(r.doors[side]),0,DoorTone(r.doors[side]),-1,0);}
                return;
            }
            const int mw=412;
            bool fire=r.engines[0].gone||r.engines[1].gone||r.engines[0].failed||r.engines[1].failed;
            if(hint!=null){Frame(8,42,mw,54,2,White);Fit(8+mw/2,54,hint,3,White,mw-16,0);}
            else if(r.alert!=null){Box(8,42,mw,54,r.alertLevel>1?Fire:Amber);Fit(8+mw/2,54,r.alert,3,Ink,mw-16,0);}
            else{Frame(8,42,mw,54,2,Rim);Label(8+mw/2,58,"NO CAUTIONS",1,Dim);}
            Lamp(8,"ENGINE",fire,Fire);Lamp(147,"LOW ALT",(r.cautions&Readings.LowAltitude)!=0,Amber);Lamp(286,"G LIM",(r.cautions&Readings.LoadLimit)!=0,Amber);
            Rule(430);
            string name="NO WEAPON";int left=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active){name=r.stations[i].name;left=r.stations[i].left;}
            Label(442,70,"WPN",1,Text,-1);Fit(442,24,name,1,left>0?Green:Dim,246);ValueFit(688,64,left,3,left>0?Green:Dim,120,1);Rule(700);
            Label(712,70,"CM",1,Text,-1);Fit(712,24,r.counter,1,Green,182);ValueFit(894,64,r.counterLeft,3,r.counterLeft>0?Green:Fire,120,1);Rule(906);
            // Who moves the pylons: the automatic, the hover hold (it keeps them up) or the pilot.
            Label(918,72,"TILT",0,Text,-1);Label(1046,70,r.hold?"HOLD":r.autoTilt?"AUTO":"MAN",1,r.autoTilt && !r.hold?Green:White,1);
            Label(1046,20,r.clock,3,Green,1);
        }
        void Lamp(int x,string text,bool on,Color32 c)
        {
            if(on)Box(x,8,134,28,c);else Frame(x,8,134,28,2,Rim);
            Label(x+67,11,text,1,on?Ink:Dim);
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
                int x=10+at*86;
                float level=t.capacity>0?t.level/t.capacity:0;
                var c=t.gone?Fire:level<.05f?Edge:level<.15f?Amber:Lime;
                Box(x+2,158,74,Round(88*Clamp(level,0,1)),Mix(c,Ink,150));Frame(x,156,78,92,2,c);
                Label(x+39,254,TankNames_[at],0,Text);
                if(t.gone)Label(x+39,190,"LEAK",1,Fire);else ValueFit(x+39,190,Round(level*100),2,White,70);
            }
            void Line(int y,string label,int number,string unit,Color32 c)
            {
                Label(10,y,label,2,Text,-1);Label(518,y,unit,2,Text,1);ValueFit(400,y-3,number,3,c,170,1);
            }
            Line(112,"FLOW",Hourly(r,r.flow),r.imperial?"LB/H":"KG/H",Green);
            Line(68,"TIME",r.endurance>0&&r.endurance<5999?Round(r.endurance):int.MinValue,"MIN",r.endurance>0&&r.endurance<15?Amber:Green);
            Line(24,"RANGE",r.endurance>0&&r.endurance<5999&&r.ground>10?Round(Range(r,r.endurance*60*r.ground)):int.MinValue,RangeUnit(r),Green);
        }
        /// <summary>Right control unit on the console: selected weapon, countermeasure, sling, weights.</summary>
        internal void ConsoleStores(Readings r)
        {
            Clear(Ink);
            Head(hint??"STORES",r);
            string name="NO WEAPON";int left=0,full=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active){name=r.stations[i].name;left=r.stations[i].left;full=r.stations[i].full;}
            void Block(int y,string label,string text,int number,Color32 c)
            {
                Frame(6,y,516,84,2,Rim);
                Label(18,y+52,label,1,Text,-1);Fit(18,y+12,text,3,c,372);
                if(number!=int.MinValue)ValueFit(510,y+20,number,5,c,110,1);
            }
            Block(268,"WEAPON",name,full>0?left:int.MinValue,full==0||left==0?Dim:Green);
            Block(180,"COUNTERMEASURE",r.counter,r.counterLeft,r.counterLeft>0?Green:Fire);
            Block(92,r.hook==3?r.imperial?"SLING LB":"SLING KG":"SLING",r.hook==3?"LOADED":r.hook==2?"HOOK DOWN":r.hook==1?"HOOK UP":"NOT FITTED",r.hook==3?Round(r.imperial?r.hookLoad*2.2046f:r.hookLoad):int.MinValue,r.hook==0?Dim:Green);
            Label(18,54,r.imperial?"GROSS KLB":"GROSS T",1,Text,-1);ValueFit(300,48,Round(Load(r,r.mass)*10),3,r.mass>r.massMax?Fire:Green,110,1,2,1);
            Label(330,54,"CG %",1,Text,-1);ValueFit(510,48,Round(r.cg*10),3,r.cg<r.cgFore||r.cg>r.cgAft?Amber:Green,110,1,2,1);
            Label(18,14,"DOORS",1,Text,-1);Label(180,14,"L",1,Text,-1);Label(204,14,Door(r.doors[0]),1,DoorTone(r.doors[0]),-1);Label(330,14,"R",1,Text,-1);Label(354,14,Door(r.doors[1]),1,DoorTone(r.doors[1]),-1);
        }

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
            Label(10,330,"PYL",1,Text,-1);ValueFit(128,328,Round(r.pylon),2,Green,60,1,1,0,false,true);
            Label(258,330,"G",1,Text,-1);ValueFit(376,328,Round(r.g*10),2,r.g>r.loadLimit?Fire:Green,92,1,2,1);
            Label(10,22,"V/S",1,Text,-1);ValueFit(180,20,Climb(r),2,Green,104,1,1+ClimbPlaces(r),ClimbPlaces(r),true);
            Label(204,22,"RALT",1,Text,-1);if(r.agl>3000)Label(376,20,"---",2,Dim,1);else ValueFit(376,20,Round(Height_(r,r.agl)),2,Green,100,1);
        }
    }
}
