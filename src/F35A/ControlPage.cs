using System;
using UnityEngine;

namespace F35A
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

            Schedule(X(0),Y(1),W,H,"FLAPERON",r.flaps);Schedule(X(1),Y(1),W,H,"LEAD EDGE",r.slats);
            Key(X(2),Y(1),W,H,"LIMITER",r.assist?"ON":"OFF",r.assist?1:2,Touch.Assist);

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
            Key(X(1),y4,344,h4,armed?"PRESS TO CONFIRM":"ENGINE MASTER",armed?r.ignition?"SHUT DOWN":"START":r.ignition?"RUN":"OFF",armed?2:r.ignition?1:0,Touch.Ignition);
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

        /// <summary>Status strip over the four portals: engine, fuel, gear, bays, caution texts, weapon, countermeasure, clock.</summary>
        internal void Strip(Readings r)
        {
            Clear(Ink);
            Box(0,0,Width,2,Edge);
            void Rule(int x)=>Box(x,8,2,88,Rim);
            var e=r.engines[0];
            string state=State(e,out var tone);
            // Engine: thrust bar with the dry power mark.
            Label(14,70,"ENG",1,Text,-1);Label(250,70,state,1,tone,1);
            Meter(14,22,150,26,e.total,e.wet>.5f?White:Health(e));Box(14+Round(150*Military),16,2,38,White);
            ValueFit(250,16,Round(e.total*100),4,Health(e),78,1);
            Rule(264);
            var fuel=FuelTone(r.fuel);
            Label(278,70,"FUEL",1,Text,-1);Label(500,70,r.imperial?"KLB":"T",1,Text,1);
            Meter(278,22,116,26,r.fuel,fuel);ValueFit(500,16,Round(Load(r,r.fuelKg)*10),4,fuel,100,1,2,1);
            Rule(514);
            Label(528,70,"GEAR",1,Text,-1);
            var gear=r.gear=="DOWN"?Green:r.gear=="UP"?Dim:White;
            for(int i=0;i<3;i++)
            {
                int x=610+i*36,y=i==1?48:28;
                if(r.gear=="DOWN")Disc(x,y,11,gear);else Arc(x,y,10,0,360,2.4f,gear);
            }
            Label(528,20,r.gear,1,gear,-1);
            Rule(714);
            Label(728,70,"BAYS",1,Text,-1);
            for(int side=0;side<2;side++)
            {
                float open=r.doors[side];int x=726+side*54;
                Label(x+24,36,side==0?"L":"R",1,Text);
                Label(x+24,10,open<0?"LOST":open>.98f?"OPN":open>.02f?"MOV":"SHT",0,open<0?Fire:open>.02f?White:Dim);
            }
            // Caution field in the middle, over the seam of the inner portals.
            const int mx=836,mw=440;
            bool fire=e.fire,low=(r.cautions&Readings.LowAltitude)!=0,g=(r.cautions&Readings.LoadLimit)!=0;
            if(r.alert!=null){Box(mx,8,mw,56,r.alertLevel>1?Fire:Amber);Fit(mx+mw/2,20,r.alert,3,Ink,mw-16,0);}
            else{Frame(mx,8,mw,56,2,Rim);Label(mx+mw/2,24,"NO CAUTIONS",1,Dim);}
            Lamp(mx,"FIRE",fire,Fire);Lamp(mx+148,"LOW ALT",low,Amber);Lamp(mx+296,"G LIM",g,Amber);
            // Selected weapon.
            string name="NO WEAPON";int left=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active){name=r.stations[i].name;left=r.stations[i].left;}
            Label(1296,70,"WPN",1,Text,-1);
            Fit(1296,24,name,2,left>0?Green:Dim,290);ValueFit(1660,16,left,4,left>0?Green:Dim,76,1);
            Rule(1674);
            Label(1688,70,"CM",1,Text,-1);Fit(1688,26,r.counter,1,Green,118);
            ValueFit(1890,16,r.counterLeft,4,r.counterLeft>0?Green:Fire,78,1);
            Rule(1904);
            Label(1918,70,r.assist?"LIM ON":"LIM OFF",1,r.assist?Text:Amber,-1);
            Label(2100,70,r.radarFitted&&r.radar?"RDR":"",1,r.jammed?Amber:Text,1);
            Label(2100,16,r.clock,4,Green,1);
        }
        void Lamp(int x,string text,bool on,Color32 c)
        {
            if(on)Box(x,70,144,30,c);else Frame(x,70,144,30,2,Rim);
            Label(x+72,74,text,1,on?Ink:Dim);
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
            Label(10,330,"M",1,Text,-1);ValueFit(126,328,Round(r.mach*100),2,r.mach>r.machLimit+.02f?Fire:Green,92,1,3,2);
            Label(258,330,"G",1,Text,-1);ValueFit(376,328,Round(r.g*10),2,r.g>r.loadLimit?Fire:Green,92,1,2,1);
            Label(10,22,"V/S",1,Text,-1);ValueFit(180,20,r.imperial?Round(r.climb*19.685f)*10:Round(r.climb),2,Green,104,1,1,0,true);
            Label(204,22,"RALT",1,Text,-1);if(r.agl>3000)Label(376,20,"---",2,Dim,1);else ValueFit(376,20,Round(Height_(r,r.agl)),2,Green,100,1);
        }
    }
}
