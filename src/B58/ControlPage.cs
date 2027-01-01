using System;
using UnityEngine;

namespace B58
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
            Key(X(0),Y(0),W,H,"GEAR",r.gear,r.gear=="UP"?0:1,Touch.Gear);
            for(int i=0;i<3;i++)
            {
                int x=X(0)+W/2+(i-1)*24,y=Y(0)+59;
                var c=Hot(Touch.Gear)?Ink:r.gear=="DOWN"?Green:r.gear=="UP"?Dim:White;
                if(r.gear=="DOWN")Disc(x,y,6,c);else Arc(x,y,5,0,360,2,c);
            }
            Key(X(1),Y(0),W,H,"LIGHTS",r.navLights?"ON":"OFF",r.navLights?1:0,Touch.NavLights);
            Key(X(2),Y(0),W,H,"RADAR",r.radarFitted?r.radar?"ON":"OFF":"NONE",r.radarFitted?r.radar?1:0:-1,Touch.Radar);

            Key(X(0),Y(1),W,H,"LIMITER",r.assist?"ON":"OFF",r.assist?1:0,Touch.Assist);
            if(Loaded(r,Readings.Pod))Key(X(1),Y(1),344,H,"POD DOORS",Doors(r,2),DoorState(r,2),Touch.DoorsPod);
            else{Key(X(1),Y(1),W,H,"BAY A DOORS",Doors(r,0),DoorState(r,0),Touch.DoorsA);Key(X(2),Y(1),W,H,"BAY B DOORS",Doors(r,1),DoorState(r,1),Touch.DoorsB);}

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
            Key(X(1),y4,344,h4,armed?"PRESS TO CONFIRM":"ALL FOUR ENGINES",armed?r.ignition?"SHUT DOWN":"START":r.ignition?"RUN":"OFF",armed?2:r.ignition?1:0,Touch.Ignition);
            if(armed)Meter(X(1)+20,y4+68,304,8,r.ignitionArmed/3,Amber);
            Head("CTRL",r);
            Tabs(Touch.Ctrl);
        }
        bool Hot(Touch t)=>hover==t;
        static bool Loaded(Readings r,int set)=>set<r.rackCount && r.racks[set].full>0;
        /// <summary>State of a door key: 1 open or on the way, 0 shut, -1 no such doors.</summary>
        static int DoorState(Readings r,int i)=>float.IsNaN(r.door[i])?-1:r.door[i]>.02f?1:0;

        /// <summary>Status strip over the two pages of a wide display. Left one: warnings, weapon, countermeasure, load factor, clock. Right one: engines, fuel,
        /// time left, centre of gravity, gear and bay doors.</summary>
        internal void Strip(Readings r,bool second)
        {
            Clear(Ink);
            Box(0,0,Width,2,Edge);
            void Rule(int x)=>Box(x,8,2,88,Rim);
            if(second && hint!=null){Frame(8,20,Width-16,64,2,White);Fit(Width/2,36,hint,3,White,Width-40,0);return;}
            if(second)
            {
                Label(12,70,"PWR",1,Text,-1);Label(200,70,"%",1,Text,1);
                for(int i=0;i<Readings.Jets;i++)
                {
                    ref var e=ref r.engines[i];
                    int x=12+i*26;var c=Health(e);
                    Box(x,10,20,54,e.gone?RedFill:Well);
                    if(!e.gone)Box(x,10,20,Round(Clamp(e.total,0,1)*54),e.wet>.5f && c.r<100?White:c);
                    if(e.fire||e.gone)Frame(x,10,20,54,2,Fire);
                }
                ValueFit(200,22,Round(r.Power()*100),3,Green,78,1);Rule(212);
                var fuel=FuelTone(r.fuel);
                Label(224,70,"FUEL",1,Text,-1);Label(424,70,r.imperial?"KLB":"T",1,Text,1);
                Meter(224,28,82,18,r.fuel,fuel);ValueFit(424,22,Round(Load(r,r.fuelKg)*10),3,fuel,106,1,2,1);Rule(436);
                Label(448,70,"TIME",1,Text,-1);Time(560,22,r.endurance);Rule(572);
                bool ok=r.cg>=r.cgFore && r.cg<=r.cgAft;
                Label(584,70,"CG",1,Text,-1);Label(700,70,"% MAC",0,Text,1);ValueFit(700,22,Round(r.cg*10),3,ok?Green:Amber,112,1,2,1);Rule(712);
                Label(724,70,"GEAR",1,Text,-1);
                var gear=r.gear=="DOWN"?Green:r.gear=="UP"?Dim:White;
                Label(724,24,r.gear,1,gear,-1);
                for(int i=0;i<3;i++)
                {
                    int x=806+i*24,y=i==1?48:28;                       // the wheel in the middle is the one at the nose
                    if(r.gear=="DOWN")Disc(x,y,8,gear);else Arc(x,y,7,0,360,2.2f,gear);
                }
                Rule(876);
                bool pod=Loaded(r,Readings.Pod);
                if(pod)Label(888,70,"POD",1,Text,-1);
                for(int i=pod?2:0;i<(pod?3:2);i++)
                {
                    int x=888+(pod?0:i*82);
                    if(!pod)Label(x,72,i==0?"BAY A":"BAY B",0,Text,-1,0);
                    Label(x,24,Doors(r,i),1,DoorTone(r,i),-1,0);
                }
                return;
            }
            const int mw=412;
            bool fire=false,weak=false;                                // an engine that is hurt, or stands still in flight
            foreach(var e in r.engines){fire|=e.gone||e.fire;weak|=e.damaged||e.off && r.agl>5 && r.moving;}
            if(hint!=null){Frame(8,42,mw,54,2,White);Fit(8+mw/2,54,hint,3,White,mw-16,0);}
            else if(r.alert!=null){Box(8,42,mw,54,r.alertLevel>1?Fire:Amber);Fit(8+mw/2,54,r.alert,3,Ink,mw-16,0);}
            else{Frame(8,42,mw,54,2,Rim);Label(8+mw/2,58,"NO CAUTIONS",1,Dim);}
            Lamp(8,"ENGINE",fire||weak,fire?Fire:Amber);Lamp(147,"LOW ALT",(r.cautions&Readings.LowAltitude)!=0,Amber);Lamp(286,"G LIM",(r.cautions&Readings.LoadLimit)!=0,Amber);
            Rule(430);
            string name="NO WEAPON";int left=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active){name=r.stations[i].name;left=r.stations[i].left;}
            Label(442,70,"WPN",1,Text,-1);Fit(442,24,name,1,left>0?Green:Dim,246);ValueFit(688,64,left,3,left>0?Green:Dim,120,1);Rule(700);
            Label(712,70,"CM",1,Text,-1);Fit(712,24,r.counter,1,Green,182);ValueFit(894,64,r.counterLeft,3,r.counterLeft>0?Green:Fire,120,1);Rule(906);
            Label(918,70,"G",1,Text,-1);Label(1046,70,r.clock,1,Text,1);
            ValueFit(1046,18,Round(r.g*10),4,r.g>r.loadLimit?Fire:Green,124,1,2,1);
        }
        void Lamp(int x,string text,bool on,Color32 c)
        {
            if(on)Box(x,8,134,28,c);else Frame(x,8,134,28,2,Rim);
            Label(x+67,11,text,1,on?Ink:Dim);
        }

        /// <summary>Touch glass on the right console: what hangs in the bays, under the wing and in the belly pod, and the doors. A field selects the weapon in it, the key in
        /// its corner holds the doors open. It lies flat and far down: no type below cut 2.</summary>
        internal void Bay(Readings r)
        {
            Clear(Ink);
            const int half=256,right=268,low=150,high=198,foot=140;
            bool pod=Loaded(r,Readings.Pod),load=Loaded(r,Readings.Long);
            if(pod)Field(r,4,low,Width-8,high,"BELLY POD",Readings.Pod,2,Touch.DoorsPod);
            else if(load)Field(r,4,low,Width-8,high,"LONG STORE",Readings.Long,0,Touch.DoorsA);
            else{Field(r,4,low,half,high,"BAY A",Readings.BayA,0,Touch.DoorsA);Field(r,right,low,half,high,"BAY B",Readings.BayB,1,Touch.DoorsB);}
            Field(r,4,4,half,foot,"PYLONS",Readings.Pylons,-1,Touch.None);
            Frame(right,4,half,foot,2,Rim);
            if(pod)
            {
                // The drone is on board as long as the pod still has its one round.
                ref var k=ref r.racks[Readings.Pod];
                bool here=k.left>0;
                Label(right+10,108,"DRONE Q-6",2,Text,-1);
                Label(right+half-12,62,k.gone?"LOST":here?"READY":"AWAY",4,k.gone?Fire:here?Green:White,1);
                Label(right+10,16,"BAYS COVERED",2,Dim,-1);
            }
            else
            {
                Label(right+10,108,r.imperial?"LOAD KLB":"LOAD T",2,Text,-1);
                ValueFit(right+half-12,60,Round(Load(r,r.storesKg)*10),4,Green,220,1,2,1);
                Label(right+10,16,load?r.bulkhead>.97f?"PANEL OPEN":"PANEL MOVES":"NO POD",2,load && r.bulkhead<=.97f?Amber:Dim,-1);
            }
        }
        void Field(Readings r,int x,int y,int w,int h,string name,int set,int door,Touch key)
        {
            bool known=set<r.rackCount;
            var k=known?r.racks[set]:default;
            bool full=known && k.full>0,can=full && !k.gone && k.station>=0 && k.station<r.stationCount;
            var select=can?Touch.Station0+k.station:Touch.None;
            bool hot=select!=Touch.None && hover==select;
            var line=k.gone?Fire:hot||k.active&&k.left>0?White:full?Edge:Rim;
            Frame(x,y,w,h,hot?4:2,line);
            Touchable(x,y,w,h,select);
            Label(x+10,y+h-36,name,2,k.active && k.left>0?White:Text,-1);
            if(door>=0)
            {
                // Key of the doors with a cut through them: both leaves at their real angle.
                bool there=!float.IsNaN(r.door[door]),on=there && hover==key;
                int kw=w>300?200:126,kx=x+w-kw-6,ky=y+h-86;
                if(on)Box(kx,ky,kw,80,White);else Frame(kx,ky,kw,80,2,there?r.held[door]?White:Edge:Rim);
                var c=on?Ink:!there?Fire:DoorTone(r,door);
                Fit(kx+kw/2,ky+8,there?r.held[door] && r.door[door]>.97f?"HELD":Doors(r,door):"LOST",2,c,kw-8,0);
                float turn=there?Clamp(r.door[door],0,1)*90*Rad:0;
                const float leaf=26;
                int mid=kx+kw/2,hinge=ky+66;
                for(int d=-1;d<=1;d+=2)Stroke(mid+d*(leaf+2),hinge,mid+d*(leaf+2)-d*leaf*MathF.Cos(turn),hinge-leaf*MathF.Sin(turn),4,c);
                Box(mid-34,hinge,6,8,c);Box(mid+28,hinge,6,8,c);
                Touchable(kx,ky,kw,80,there?key:Touch.None);
            }
            int foot=y+14;
            if(k.gone){Label(x+10,foot,"LOST",3,Fire,-1);return;}
            if(!full){Label(x+10,foot,"EMPTY",3,Dim,-1);return;}
            var tone=k.left==0?Dim:k.active?White:Green;
            Name(x+10,y+(h>150?62:58),k.store,2,tone,w-20);
            if(set==Readings.Pylons)
            {
                Label(x+10,foot,"L",3,Text,-1);if(k.portGone)Label(x+40,foot-4,"X",4,Fire,-1);else ValueFit(x+40,foot-4,k.port,4,tone,76,-1);
                Label(x+w-116,foot,"R",3,Text,-1);if(k.starGone)Label(x+w-14,foot-4,"X",4,Fire,1);else ValueFit(x+w-14,foot-4,k.left-k.port,4,tone,72,1);
                return;
            }
            Value(x+10,foot-4,k.left,4,tone,-1);
            Label(x+w-14,foot,k.left==0?"RELEASED":k.active?"SELECTED":"READY",2,k.left==0?Dim:k.active?White:Text,1);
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
