using System;
using UnityEngine;

namespace F15EX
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

            Schedule(X(0),Y(1),W,H,"FLAPS","AUTO",r.flaps);
            Key(X(1),Y(1),W,H,"LIMITER",r.assist?"ON":"OFF",r.assist?1:0,Touch.Assist);
            Schedule(X(2),Y(1),W,H,"SPEED BRAKE","IDLE",r.brake);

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
            Tabs(11);
        }
        bool Hot(Touch t)=>hover==t;
        /// <summary>Surface without a key of its own in the game. how = what moves it: flaps by the speed, the brake with the throttle at idle.</summary>
        void Schedule(int x,int y,int w,int h,string name,string how,float v)
        {
            Plate(x,y,w,h,Card,Rim);
            Fit(x+w/2,y+h-32,name,1,Text,w-12,0);
            Label(x+12,y+30,how,1,Green,-1);
            Label(x+w-10,y+30,"%",1,Text,1);ValueFit(x+w-14-Measure("%".AsSpan(),1),y+28,Round(v*100),2,Green,60,1);
            Meter(x+12,y+12,w-24,8,v,Green);
        }

        /// <summary>Status strip over the three pages of the large display: warnings, weapon and countermeasure, then engines, fuel, gear and the clock.</summary>
        internal void Strip(Readings r)
        {
            Clear(Ink);
            Box(0,0,Width,2,Edge);
            void Rule(int x)=>Box(x,8,2,88,Rim);
            const int mw=412;
            bool fire=r.engines[0].gone||r.engines[1].gone||r.engines[0].fire||r.engines[1].fire;
            bool weak=false;                                           // an engine that is hurt, or stands still in flight
            for(int i=0;i<2;i++)weak|=r.engines[i].damaged||r.engines[i].off && r.agl>5 && r.moving;
            if(hint!=null){Frame(8,42,mw,54,2,White);Fit(8+mw/2,54,hint,3,White,mw-16,0);}
            else if(r.alert!=null){Box(8,42,mw,54,r.alertLevel>1?Fire:Amber);Fit(8+mw/2,54,r.alert,3,Ink,mw-16,0);}
            else{Frame(8,42,mw,54,2,Rim);Label(8+mw/2,58,"NO CAUTIONS",1,Dim);}
            Lamp(8,"ENGINE",fire||weak,fire?Fire:Amber);Lamp(147,"LOW ALT",(r.cautions&Readings.LowAltitude)!=0,Amber);Lamp(286,"G LIM",(r.cautions&Readings.LoadLimit)!=0,Amber);
            Rule(430);
            string name="NO WEAPON";int left=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active){name=r.stations[i].name;left=r.stations[i].left;}
            Label(442,70,"WPN",1,Text,-1);Fit(442,24,name,1,left>0?Green:Dim,246);ValueFit(688,64,left,3,left>0?Green:Dim,120,1);Rule(700);
            Label(712,70,"CM",1,Text,-1);Fit(712,24,r.counter,1,Green,182);ValueFit(894,64,r.counterLeft,3,r.counterLeft>0?Green:Fire,120,1);Rule(906);
            Label(918,70,"G",1,Text,-1);ValueFit(1034,24,Round(r.g*10),4,r.g>r.loadLimit?Fire:Green,112,1,2,1);Rule(1046);
            // Both engines as a pair of bars, left over right.
            Label(1058,70,"THRUST",1,Text,-1);
            for(int i=0;i<2;i++)Meter(1058,i==0?40:16,112,18,r.engines[i].total,Health(r.engines[i]));
            ValueFit(1250,24,Round((r.engines[0].total+r.engines[1].total)*50),3,Green,74,1);Label(1250,70,"%",1,Text,1);Rule(1262);
            var fuel=FuelTone(r.fuel);
            Label(1274,70,"FUEL",1,Text,-1);Label(1424,70,r.imperial?"KLB":"T",1,Text,1);ValueFit(1424,22,Round(Load(r,r.fuelKg)*10),3,fuel,146,1,2,1);Rule(1436);
            Label(1448,70,r.clock,1,Green,-1);
            var gear=r.gear=="DOWN"?Green:r.gear=="UP"?Dim:White;
            for(int i=0;i<3;i++)
            {
                int x=1470+i*36,y=i==1?46:26;
                if(r.gear=="DOWN")Disc(x,y,8,gear);else Arc(x,y,7,0,360,2.2f,gear);
            }
        }
        void Lamp(int x,string text,bool on,Color32 c)
        {
            if(on)Box(x,8,134,28,c);else Frame(x,8,134,28,2,Rim);
            Label(x+67,11,text,1,on?Ink:Dim);
        }

        /// <summary>Small display under the large one: both engines and the fuel. It stands far from the eye: no type below cut 3.</summary>
        internal void Machine(Readings r)
        {
            Clear(Ink);
            Label(10,360,"ENG",3,White,-1);Label(300,360,"1",3,Text,1);Label(450,360,"2",3,Text,1);
            void Row(int y,string label,float a,float b,string unit)
            {
                Label(10,y+4,label,3,Text,-1);Label(520,y+4,unit,3,Text,1);
                for(int i=0;i<2;i++)ValueFit(306+i*150,y,r.engines[i].gone?int.MinValue:Round(i==0?a:b),4,Health(r.engines[i]),134,1);
            }
            Row(306,"RPM",r.engines[0].rpm*100,r.engines[1].rpm*100,"%");
            Row(258,"EGT",r.engines[0].egt,r.engines[1].egt,"°C");
            Row(210,"NOZ",r.engines[0].nozzle*100,r.engines[1].nozzle*100,"%");
            Box(0,194,Width,2,Edge);
            var tone=FuelTone(r.fuel);
            Label(10,148,"FUEL",3,White,-1);
            ValueFit(340,126,Round(Load(r,r.fuelKg)*10),6,tone,218,1,2,1);Label(352,130,r.imperial?"KLB":"T",3,Text,-1);
            ValueFit(496,130,Round(r.fuel*100),4,tone,76,1);Label(501,130,"%",3,Text,-1);
            Meter(10,88,508,16,r.fuel,tone);
            Label(10,30,"TIME",3,Text,-1);Label(520,30,"MIN",3,Text,1);
            ValueFit(430,24,r.endurance>0&&r.endurance<5999?Round(r.endurance):int.MinValue,5,r.endurance>0&&r.endurance<15?Amber:Green,200,1);
        }

        /// <summary>Standby flight display: attitude, speed, height, heading, Mach number and load, on its own. No type below cut 3, it is only 82 mm wide.</summary>
        internal void Standby(Readings r)
        {
            Clear(Ink);
            const int c=192,y0=194,low=60,high=328;const float k=6f;
            Horizon(r,c,y0,k,c,(high-low)/2,0);
            for(int j=-9;j<=9;j++)
            {
                if(j==0)continue;
                float rise=(j*10-r.pitch)*k;
                if(!(MathF.Abs(rise)<92))continue;
                float x=c+r.sine*rise,y=y0+r.cosine*rise;
                Stroke(x-30*r.cosine,y+30*r.sine,x+30*r.cosine,y-30*r.sine,3,White);
            }
            float bank=MathF.Atan2(-r.sine,r.cosine)/Rad;
            for(int a=-60;a<=60;a+=30)Radial(c,y0,a,112,a==0?128:122,3,White);
            if(MathF.Abs(bank)<=60)Arrow(c+110*MathF.Sin(-bank*Rad),y0+110*MathF.Cos(-bank*Rad),-bank,10,16,White);
            // Speed left, height right, over the horizon.
            void Scale_(int x,int w,int number)
            {
                Box(x,y0-27,w,54,Ink);Frame(x,y0-27,w,54,3,Green);ValueFit(x+w-8,y0-19,number,4,Green,w-14,1);
            }
            Scale_(0,118,Math.Max(0,Round(Speed(r,r.speed))));Scale_(240,144,Round(Height_(r,r.msl)));
            for(int pass=0;pass<2;pass++)
            {
                // Wings of the aircraft symbol between the two boxes.
                float w=pass==0?10:6;var tone=pass==0?Ink:White;
                Stroke(124,y0,158,y0,w,tone);Stroke(200,y0,234,y0,w,tone);
                Box(c-13-(pass==0?6:4),y0-(pass==0?6:4),pass==0?13:9,pass==0?13:9,tone);
            }
            Box(0,high,Width,Height-high,Ink);Box(0,high,Width,2,Edge);Box(0,0,Width,low,Ink);Box(0,low-2,Width,2,Edge);
            Label(6,340,r.imperial?"KT":"KM/H",3,Text,-1);Label(378,340,HeightUnit(r),3,Text,1);
            Value(c,337,Round(r.heading)%360,4,White,0,3,0,false,true);
            Label(6,14,"M",3,Text,-1);ValueFit(148,10,Round(r.mach*100),4,r.mach>r.machLimit+.02f?Fire:Green,112,1,3,2);
            Label(208,14,"G",3,Text,-1);ValueFit(378,10,Round(r.g*10),4,r.g>r.loadLimit?Fire:Green,136,1,2,1);
        }
    }
}
