using System;
using UnityEngine;

namespace B1B
{
    internal sealed partial class InstrumentPanel
    {
        /// <summary>Glass control panel on the pedestal. Every key maps to one native action of the player's own aircraft.</summary>
        internal void Control(Readings r)
        {
            Clear(Ink);
            Box(0,Height-40,Width,40,Bed);Box(0,Height-41,Width,2,Edge);
            Label(16,Height-31,"CONTROL",1,Text,-1,2);
            if(r.alert!=null)
            {
                int w=Measure(r.alert.AsSpan(),1)+30;
                Box(Width-w-8,Height-36,w,32,r.alertLevel>1?Fire:Amber);Label(Width-w/2-8,Height-30,r.alert,1,Ink);
            }
            else Label(Width-16,Height-31,r.clock,1,Dim,1);

            // Row 1: wing sweep.
            const int y1=364,h1=126;
            bool moving=MathF.Abs(r.wing-r.wingCommand)>.6f;
            Plate(8,y1,228,h1,Card,r.wingLost?Fire:moving?White:Rim);
            // Names in the 26 px cut or larger: the panel lies on the pedestal, the furthest page from the eye.
            Label(20,y1+90,"WING",2,Text,-1);Label(224,y1+90,r.wingHeld?"HELD":r.wingAuto?"AUTO":"MAN",2,r.wingHeld||!r.wingAuto?White:Green,1);
            Label(20,y1+59,"SET",1,Text,-1);ValueFit(224,y1+59,Round(r.wingCommand*10),1,Green,120,1,2,1,false,true);
            ValueFit(224,y1+8,Round(r.wing*10),5,r.wingLost?Fire:Green,204,1,2,1,false,true);
            const int kx=244,kw=149,kg=8;
            int half=(h1-kg)/2;
            Key(kx,y1+half+kg,kw,half,"AUTO",null,r.wingAuto?1:0,Touch.SweepAuto);
            Key(kx+kw+kg,y1+half+kg,kw,half,"FWD 15",null,!r.wingAuto&&r.wingCommand<15.5f?1:0,Touch.SweepFwd);
            Key(kx+2*(kw+kg),y1+half+kg,kw+5,half,"AFT 67.5",null,!r.wingAuto&&r.wingCommand>67?1:0,Touch.SweepAft);
            Key(kx,y1,kw+79,half,"- 5",null,0,Touch.SweepLess);
            Key(kx+kw+79+kg,y1,kw+81+kg-8,half,"+ 5",null,0,Touch.SweepMore);

            // Row 2: gear, flaps, lights, radar.
            const int y2=240,h2=116,w4=170;
            Key(8,y2,w4,h2,"GEAR",r.gear,r.gear=="DOWN"?1:r.gear=="UP"?0:2,Touch.Gear);
            for(int i=0;i<3;i++)
            {
                int x=8+w4/2+(i-1)*30;
                if(r.gear=="DOWN")Disc(x,y2+66,9,touchHot(Touch.Gear)?Ink:Green);
                else Arc(x,y2+66,8,0,360,2.4f,touchHot(Touch.Gear)?Ink:r.gear=="UP"?Dim:White);
            }
            Plate(8+178,y2,w4,h2,Card,Rim);
            Label(196,y2+68,"FLAP",2,Text,-1);Meter(276,y2+72,70,18,r.flaps,r.flaps>.98f?Green:White);
            Label(196,y2+22,"SLAT",2,Text,-1);Meter(276,y2+26,70,18,r.slats,r.slats>.98f?Green:White);
            Key(8+2*178,y2,w4,h2,"LIGHTS",r.navLights?"ON":"OFF",r.navLights?1:0,Touch.NavLights);
            Key(8+3*178,y2,w4,h2,"RADAR",r.radarFitted?r.radar?"ON":"OFF":"NONE",r.radarFitted?r.radar?1:0:-1,Touch.Radar);

            // Row 3: weapon, countermeasure, flight assist.
            const int y3=116,h3=116;
            Key(8,y3,52,h3,"<",null,r.stationCount>1?0:-1,Touch.WeaponPrev);
            Plate(66,y3,226,h3,Card,Rim);
            Label(179,y3+80,"WEAPON",2,Text);
            string name="NONE";int left=0;
            for(int i=0;i<r.stationCount;i++)if(r.stations[i].active){name=r.stations[i].name;left=r.stations[i].left;}
            Fit(178,y3+47,name,2,Green,214,0);Value(178,y3+8,left,3,left>0?Green:Dim);
            Key(298,y3,52,h3,">",null,r.stationCount>1?0:-1,Touch.WeaponNext);
            Key(364,y3,w4,h3,r.counter,null,0,Touch.Counter);
            Label(364+w4/2,y3+80,"CM SEL",2,touchHot(Touch.Counter)?Ink:Text);
            Value(364+w4/2,y3+10,r.counterLeft,2,touchHot(Touch.Counter)?Ink:Green);
            Key(542,y3,w4,h3,"ASSIST",r.assist?"ON":"OFF",r.assist?1:2,Touch.Assist);

            // Row 4: brightness and ignition.
            const int y4=8,h4=100;
            Key(8,y4,96,h4,"-",null,r.dimmer>0?0:-1,Touch.Dimmer);
            Plate(110,y4,128,h4,Card,Rim);
            Label(174,y4+64,"BRIGHT",2,Text);
            for(int i=0;i<5;i++)Box(122+i*22,y4+12,16,16+i*7,i<=r.dimmer?White:Well);
            Key(244,y4,104,h4,"+",null,r.dimmer<4?0:-1,Touch.Brighter);
            bool armed=r.ignitionArmed>0;
            Key(364,y4,348,h4,armed?"PRESS TO CONFIRM":"ENGINE MASTER",armed?(r.ignition?"SHUT DOWN":"START"):r.ignition?"RUN":"OFF",
                armed?2:r.ignition?1:0,Touch.Ignition);
        }
        bool touchHot(Touch t)=>hover==t;
    }
}
