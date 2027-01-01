using System;
using UnityEngine;

namespace UH1Y
{
    internal sealed partial class GlassCanvas
    {
        /// <summary>GlassKey keys. Every key maps to one native action of the player's own aircraft.</summary>
        internal void Control(GlassData r)
        {
            Clear(Ink);
            const int W=170,H=104;
            int X(int c)=>5+c*174;
            int Y(int row)=>586-row*110;
            Key(X(0),Y(0),W,H,"MAP","-",r.mapRange>10?0:-1,GlassKey.RangeDown);
            Key(X(1),Y(0),W,H,"LIGHTS",r.navLights?"ON":"OFF",r.navLights?1:0,GlassKey.NavLights);
            Key(X(2),Y(0),W,H,"MAP","+",r.mapRange<320?0:-1,GlassKey.RangeUp);
            Key(X(0),Y(1),W,H,"FLIGHT","FLT",0,GlassKey.Pfd);
            Key(X(1),Y(1),W,H,"HOVER HOLD",r.holdFitted?r.hold?"ON":"OFF":"NONE",r.holdFitted?r.hold?1:0:-1,GlassKey.Hold);
            Key(X(2),Y(1),W,H,"CAMERA","EO",0,GlassKey.Cam);

            // Weapon with a key on each side.
            Key(X(0),Y(2),64,H,"<",null,r.stationCount>1?0:-1,GlassKey.WeaponPrev);Key(459,Y(2),64,H,">",null,r.stationCount>1?0:-1,GlassKey.WeaponNext);
            string name="NONE";int left=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active){name=r.stations[i].name;left=r.stations[i].left;}
            Plate(75,Y(2),378,H,Card,Rim);
            Label(87,Y(2)+72,"WEAPON",1,Text,-1);ValueFit(441,Y(2)+67,left,3,left>0?Green:Dim,150,1);
            Fit(264,Y(2)+20,name,2,Green,354,0);

            Key(X(0),Y(3),344,H,r.counter,null,0,GlassKey.Counter);
            Label(X(0)+12,Y(3)+72,"COUNTERMEASURE",1,Hot(GlassKey.Counter)?Ink:Text,-1);
            ValueFit(X(0)+332,Y(3)+10,r.counterLeft,2,Hot(GlassKey.Counter)?Ink:r.counterLeft>0?Green:Fire,90,1);
            Key(X(2),Y(3),W,H,"PAGES","RESET",0,GlassKey.Reset);

            const int y4=82,h4=168-6;
            Key(X(0),y4,78,h4-60,"-",null,r.dimmer>0?0:-1,GlassKey.Dimmer);Key(X(0)+84,y4,80,h4-60,"+",null,r.dimmer<4?0:-1,GlassKey.Brighter);
            Label(X(0),y4+h4-52,"BRT",1,Text,-1);
            for(int i=0;i<5;i++)Box(X(0)+62+i*22,y4+h4-52,16,8+i*5,i<=r.dimmer?White:Well);
            bool armed=r.ignitionArmed>0;
            Key(X(1),y4,344,h4,armed?"PRESS TO CONFIRM":"BOTH ENGINES",armed?r.ignition?"SHUT DOWN":"START":r.ignition?"RUN":"OFF",armed?2:r.ignition?1:0,GlassKey.Ignition);
            if(armed)Meter(X(1)+20,y4+68,304,8,r.ignitionArmed/3,Amber);
            Head("CTRL",r);
            Tabs(9);
        }
        bool Hot(GlassKey t)=>hover==t;
        /// <summary>Status strip over the two pages of a wide display. The outboard ones carry warnings, weapon and clock, the inboard ones
        /// the state of the machine.</summary>
        internal void Strip(GlassData r,bool inboard)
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
                Color32 Rotor(in GlassData.Rotor o)=>o.gone||o.blades<.7f||!r.cold && r.agl>1 && o.speed<r.governed*.9f?Fire:Green;
                Label(12,70,"MAIN NR %",1,Text,-1);
                var nr=r.rotors[0];var color=Rotor(nr);
                Meter(12,32,94,18,nr.speed/1.2f,color);
                ValueFit(202,24,nr.gone?int.MinValue:Round(nr.speed*100),3,color,90,1);Rule(212);
                Pair(224,"PWR",r.engines[0].share,r.engines[1].share,Health(r.engines[0]),Health(r.engines[1]),1.25f);Rule(424);
                var fuel=FuelTone(r.fuel);
                Label(436,70,"FUEL",1,Text,-1);Label(624,70,r.imperial?"KLB":"T",1,Text,1);
                Meter(436,28,82,18,r.fuel,fuel);ValueFit(624,22,Round(Load(r,r.fuelKg)*10),3,fuel,98,1,2,1);Rule(636);
                Label(648,70,"COL %",1,Text,-1);ValueFit(760,20,Round(r.throttle*100),4,Green,108,1);Rule(772);
                Label(784,70,"TAIL %",1,Text,-1);
                ValueFit(918,20,r.rotors[1].gone?int.MinValue:Round(r.rotors[1].speed*100),4,Rotor(r.rotors[1]),108,1);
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
            Lamp(8,"ENGINE",fire,Fire);Lamp(147,"LOW ALT",(r.cautions&GlassData.LowAltitude)!=0,Amber);Lamp(286,"G LIM",(r.cautions&GlassData.LoadLimit)!=0,Amber);
            Rule(430);
            string name="NO WEAPON";int left=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active){name=r.stations[i].name;left=r.stations[i].left;}
            Label(442,70,"WPN",1,Text,-1);Fit(442,24,name,1,left>0?Green:Dim,246);ValueFit(688,64,left,3,left>0?Green:Dim,120,1);Rule(700);
            Label(712,70,"CM",1,Text,-1);Fit(712,24,r.counter,1,Green,182);ValueFit(894,64,r.counterLeft,3,r.counterLeft>0?Green:Fire,120,1);Rule(906);
            Label(982,70,r.hold?"HOLD":r.speed<25?"SLOW":"CRUISE",1,r.hold?White:Green);
            Label(1046,20,r.clock,3,Green,1);
        }
        void Lamp(int x,string text,bool on,Color32 c)
        {
            if(on)Box(x,8,134,28,c);else Frame(x,8,134,28,2,Rim);
            Label(x+67,11,text,1,on?Ink:Dim);
        }

    }
}
